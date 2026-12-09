using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace DiffBeacon.App;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _packagingOperation;
    private bool _packaging;
    private string? _temporaryPackageDirectory;
    private bool _temporaryPackagesClosed;

    /// <summary>このウィンドウの一時ZIPの置き場所。一度も作っていなければnull。</summary>
    internal string? TemporaryPackageDirectory => _temporaryPackageDirectory;

    private Button PackagingButton()
    {
        var button = new Button { Content = "比較を包装…", Margin = new Thickness(8, 0), Name = "package-comparisons" };
        button.Click += async (_, _) => await CreatePackagingDialog().ShowDialog(this);
        Closed += (_, _) => { _temporaryPackagesClosed = true; _packagingOperation?.Cancel(); DeleteTemporaryPackages(); };
        return button;
    }

    // 異常終了で残った分は起動時にも清掃しない。このウィンドウが作ったフォルダーだけを消す。
    private void DeleteTemporaryPackages()
    {
        if (_temporaryPackageDirectory is not { } directory) return;
        try { Directory.Delete(directory, recursive: true); }
        catch (DirectoryNotFoundException) { }
        // 他processが開いている間は消せない。包装中なら、その完了時にもう一度試す。
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    public Window CreatePackagingDialog()
    {
        var panes = SessionPanes.ToArray();
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        content.Children.Add(new TextBlock { Text = "包装する比較を選択してください。未保存の編集は先に保存してください。", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var choices = new StackPanel { Spacing = 6 };
        for (var i = 0; i < panes.Length; i++)
        {
            var project = panes[i].CaptureProject();
            choices.Children.Add(new CheckBox { Name = "package-entry-" + i, Content = ProjectTitle(project), IsChecked = ReferenceEquals(panes[i], ActivePane), Tag = panes[i] });
        }
        content.Children.Add(new ScrollViewer { Content = choices, MaxHeight = 220 });
        foreach (var (name, label, value) in new[] { ("documents", "比較元の文書", true), ("report", UiText.Phrase("Include &report"), false), ("patch", UiText.Phrase("Include &patch"), false), ("project", UiText.Phrase("Include pro&ject"), true), ("clipboard", "保存したアーカイブをクリップボードへコピー", false) })
            content.Children.Add(new CheckBox { Name = "package-" + name, Content = label, IsChecked = value });
        var status = new TextBlock { Name = "package-status", TextWrapping = Avalonia.Media.TextWrapping.Wrap }; content.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var save = new Button { Content = "包装して保存", Name = "package-save" }; var cancel = new Button { Content = UiText.Phrase("Close") };
        var temporary = new Button { Content = "一時ZIPを作成してクリップボードへコピー", Name = "package-temp-clipboard" };
        ToolTip.SetTip(temporary, "作成した一時ZIPは、このウィンドウを閉じると削除します。");
        actions.Children.Add(temporary); actions.Children.Add(save); actions.Children.Add(cancel); content.Children.Add(actions);
        var dialog = new Window { Title = UiText.Phrase("Archive Generator"), Width = 650, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = content };
        save.Click += async (_, _) =>
        {
            if (_packaging) return;
            var file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions { Title = "比較文書の包装先", SuggestedFileName = "comparison.zip", FileTypeChoices = ArchivePickers.FileTypes, ShowOverwritePrompt = true });
            var path = file?.TryGetLocalPath();
            if (path is null) return;
            await RunAsync(async () => { await PackageFromDialogAsync(dialog, path); return $"保存しました: {path}"; });
        };
        temporary.Click += async (_, _) =>
        {
            if (_packaging) return;
            await RunAsync(async () => $"一時ZIPをクリップボードへコピーしました（ウィンドウを閉じると削除します）: {await PackageToTemporaryClipboardAsync(dialog)}");
        };
        async Task RunAsync(Func<Task<string>> package)
        {
            save.IsEnabled = temporary.IsEnabled = false; cancel.Content = UiText.Phrase("&Abort"); status.Text = "比較文書を包装しています…";
            try { status.Text = await package(); }
            catch (Exception ex) { status.Text = ex is OperationCanceledException ? "包装を中止しました。" : ex.Message; }
            finally { save.IsEnabled = temporary.IsEnabled = true; cancel.Content = UiText.Phrase("Close"); }
        }
        cancel.Click += (_, _) => { if (_packaging) CancelPackaging(); else dialog.Close(); };
        dialog.Closing += (_, e) => { if (_packaging) { e.Cancel = true; CancelPackaging(); } };
        return dialog;
    }

    public async Task PackageFromDialogAsync(Window dialog, string output, CancellationToken token = default)
    {
        var (selected, options, copy) = ReadPackagingDialog(dialog);
        await PackageWorkspaceAsync(output, selected, options, token);
        if (copy) await CopyPackageToClipboardAsync(output);
    }

    /// <summary>一時ZIPへ包装してファイルとしてクリップボードへ置く。ZIPはウィンドウを閉じるまで残す。</summary>
    internal async Task<string> PackageToTemporaryClipboardAsync(Window dialog, CancellationToken token = default)
    {
        var (selected, options, _) = ReadPackagingDialog(dialog);
        ObjectDisposedException.ThrowIf(_temporaryPackagesClosed, this);
        _temporaryPackageDirectory ??= Path.Join(PhysicalTemporaryRoot(), "DiffBeacon-package-" + Guid.NewGuid().ToString("N"));
        // 外部で消されても使い続けられるよう毎回作る。既にあれば何もしない。
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_temporaryPackageDirectory);
        else Directory.CreateDirectory(_temporaryPackageDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Path.Join(_temporaryPackageDirectory, $"DiffBeacon-comparison-{DateTime.Now:yyyyMMdd-HHmmss-fff}.zip");
        try
        {
            await PackageWorkspaceAsync(path, selected, options, token);
            if (_temporaryPackagesClosed) throw new OperationCanceledException("ウィンドウを閉じたため包装を破棄しました。");
            await CopyPackageToClipboardAsync(path);
            return path;
        }
        finally { if (_temporaryPackagesClosed) DeleteTemporaryPackages(); }
    }

    // 包装はリンクを含むパスを拒否するが、macOSのOS一時置き場は/var→/private/varのリンクを経るため、実体のパスを使う。
    private static string PhysicalTemporaryRoot()
    {
        var full = Path.GetFullPath(Path.GetTempPath());
        var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = new DirectoryInfo(Path.Join(current, part));
            current = next.LinkTarget is null ? next.FullName : next.ResolveLinkTarget(returnFinalTarget: true)!.FullName;
        }
        return current;
    }

    private (int[] Selected, ComparisonPackageOptions Options, bool CopyToClipboard) ReadPackagingDialog(Window dialog)
    {
        var controls = dialog.GetVisualDescendants().OfType<CheckBox>().ToArray();
        bool Checked(string name) => controls.Single(control => control.Name == "package-" + name).IsChecked == true;
        var selected = controls.Where(control => control.Name?.StartsWith("package-entry-", StringComparison.Ordinal) == true && control.IsChecked == true)
            .Select(control => Array.IndexOf(SessionPanes.ToArray(), (ComparisonPane)control.Tag!)).ToArray();
        return (selected, new(Checked("documents"), Checked("report"), Checked("patch"), Checked("project")), Checked("clipboard"));
    }

    public async Task PackageWorkspaceAsync(string output, IReadOnlyList<int>? selectedIndices = null,
        ComparisonPackageOptions? options = null, CancellationToken token = default)
    {
        if (_packaging) throw new InvalidOperationException("別の包装を実行しています。");
        var panes = SessionPanes.ToArray(); var indices = selectedIndices?.ToArray() ?? Enumerable.Range(0, panes.Length).ToArray();
        if (indices.Length == 0 || indices.Distinct().Count() != indices.Length || indices.Any(index => index < 0 || index >= panes.Length))
            throw new ArgumentException("包装する比較を選択してください。");
        foreach (var pane in panes) pane.EnsureProjectOutputWritable(output);
        if (indices.Any(index => panes[index].HasUnsavedChanges)) throw new InvalidOperationException("未保存の文書があります。編集内容を保存してから包装してください。");
        foreach (var index in indices) panes[index].EnsureComparedForPackaging();
        var workspace = new ComparisonWorkspace { Entries = panes.Select(pane => pane.CaptureProject()).ToArray(), ActiveEntryIndex = Array.IndexOf(panes, ActivePane) };
        var sourceProject = WorkspaceSourcePath;
        var outputPublisher = CaptureOutputPublisher();
        var packageOptions = options ?? new();
        var displays = (packageOptions.IncludeReport ? indices : []).Select(index => (Index: index, Display: panes[index].CapturePackagingImageDisplay()))
            .Where(item => item.Display is not null).ToDictionary(item => item.Index, item => item.Display!);
        _packaging = true;
        _packagingOperation = CancellationTokenSource.CreateLinkedTokenSource(token);
        try { await ComparisonPackage.CreateWithImageDisplaysAsync(workspace, output, packageOptions, indices, _packagingOperation.Token, sourceProject, displays, outputPublisher: outputPublisher); }
        finally { _packagingOperation.Dispose(); _packagingOperation = null; _packaging = false; }
    }

    public void CancelPackaging() => _packagingOperation?.Cancel();

    public async Task CopyPackageToClipboardAsync(string path)
    {
        if (Clipboard is not { } clipboard) throw new InvalidOperationException("クリップボードを利用できません。アーカイブは保存済みです。");
        var file = await StorageProvider.TryGetFileFromPathAsync(Path.GetFullPath(path))
            ?? throw new FileNotFoundException("保存したアーカイブがありません。", path);
        await clipboard.SetFileAsync(file);
        await clipboard.FlushAsync();
    }
}

public sealed partial class ComparisonPane
{
    private (string Left, string Base, string Right, int Mode, string? Provider)? _lastPackageComparison;
    internal ImageReportDisplayCapture? CapturePackagingImageDisplay()
    {
        var report = (_specialTab.Content as SpecializedViews.ImagePanel)?.CaptureReport();
        return report?.DisplayCapture;
    }
    public void EnsureComparedForPackaging()
    {
        EnsureNoPendingTableEdit();
        var project = CaptureProject();
        if (ProjectInputs.HasArchives(project))
        {
            var physical = (LeftPath.Text ?? "", BasePath.Text ?? "", RightPath.Text ?? "", _mode.SelectedIndex, _provider.SelectedItem as string);
            if (!ProjectInputs.HasArchives(_projectMetadata) && _specialTab.Content is ArchivePanel && _lastPackageComparison == physical && CompareButton.IsEnabled) return;
            if (_lastArchiveComparison != ArchiveComparisonIdentity(project) || !CompareButton.IsEnabled)
                throw new InvalidOperationException("包装・レポートの前に現在の内包入力で比較してください。");
            return;
        }
        var current = (LeftPath.Text ?? "", BasePath.Text ?? "", RightPath.Text ?? "", _mode.SelectedIndex, _provider.SelectedItem as string);
        if (_lastPackageComparison != current || !CompareButton.IsEnabled)
            throw new InvalidOperationException("包装前に現在のパスと形式で比較してください。");
    }
}
