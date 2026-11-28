using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DiffBeacon.Core;

namespace DiffBeacon.App;

/// <summary>
/// 本家WinMergeのファイル比較画面（Src/MergeEditFrm.cpp）に合わせた「差分」タブの構成。
/// 左端にロケーションペイン、各ペインの上にファイル名の帯、中央に左右並びの本文、下段に Diff ペインを置く。
/// 本文は直接編集できる左右のエディター（ComparisonPane.DiffEditors.cs）。<see cref="DiffList"/> は表示せず、行の選択の基準として残す。
/// </summary>
public sealed partial class ComparisonPane
{
    private readonly LocationPane _locationPane = new() { Name = "location-pane" };
    private Border? _locationHost;
    private Border? _diffPaneHost;
    private GridSplitter? _diffPaneSplitter;
    private readonly TextBlock _diffPaneLeft = DiffPaneText("diff-pane-left");
    private readonly TextBlock _diffPaneRight = DiffPaneText("diff-pane-right");
    // ファイル名の帯に出すパス。見出し（左／右・読取り専用などの状態）は既存の文言のまま残し、その右にパスを並べる。
    private readonly TextBlock _leftHeaderPath = HeaderPathText("file-header-left");
    private readonly TextBlock _rightHeaderPath = HeaderPathText("file-header-right");
    private ScrollViewer? _diffListScroll;
    private int _selectedBlock = -1;

    internal LocationPane Location => _locationPane;
    /// <summary>ステータスバーが見えているか。</summary>
    internal bool StatusBarVisible => _statusBarHost?.IsVisible != false;
    /// <summary>ロケーションペインが見えているか。</summary>
    internal bool LocationPaneVisible => _locationHost?.IsVisible != false;
    /// <summary>Diff ペインと境界が見えているか。</summary>
    internal bool DiffPaneVisible => _diffPaneHost?.IsVisible != false;

    /// <summary>本家の表示メニューに合わせ、ステータスバー・ロケーションペイン・Diff ペインを出し入れする。本文は変えない。</summary>
    internal void ApplyViewChrome(bool statusBar, bool locationPane, bool diffPane)
    {
        if (_statusBarHost is not null) _statusBarHost.IsVisible = statusBar;
        if (_locationHost is not null) _locationHost.IsVisible = locationPane;
        if (_diffPaneHost is not null) _diffPaneHost.IsVisible = diffPane;
        if (_diffPaneSplitter is not null) _diffPaneSplitter.IsVisible = diffPane;
    }
    internal (TextBlock Left, TextBlock Right) DiffPaneTexts => (_diffPaneLeft, _diffPaneRight);
    internal int SelectedDifferenceBlock => _selectedBlock;
    internal (string? Left, string? Right) FileHeaderPaths => (_leftHeaderPath.Text, _rightHeaderPath.Text);

    // 差分セルの塗り分けに使う目印。行のある側か、行の無い側（本家の削除色）かを持つ。
    internal sealed record DiffCellTag(bool HasLine);

    private Border? _displayFilterBar;
    private readonly TextBox _displayFilterBox = new() { Name = "display-filter-text", PlaceholderText = "Line contains \"...\"" };

    /// <summary>表示フィルターの入力欄が見えているか。</summary>
    internal bool DisplayFilterBarVisible => _displayFilterBar?.IsVisible == true;

    /// <summary>表示フィルターの入力欄を出す、または隠す。出すときはいまの式を欄へ戻す。</summary>
    internal void SetDisplayFilterBarVisible(bool visible)
    {
        if (_displayFilterBar is null) return;
        if (visible) _displayFilterBox.Text = _displayFilter;
        _displayFilterBar.IsVisible = visible;
        if (_owner is MainWindow window) window.SyncDisplayFilterMenu(visible);
    }

    /// <summary>入力欄の式を表示フィルターにする。Line contains 以外は行を隠さない。</summary>
    internal void ApplyDisplayFilterFromBar()
    {
        _displayFilter = _displayFilterBox.Text ?? "";
        ApplyDiffContext();
        _status.Text = _displayFilter.Length == 0 ? "表示フィルターを外しました。"
            : DisplayFilterPhrases().Count == 0 ? "表示フィルターは Line contains \"...\" だけを使います。"
            : "表示フィルターを適用しました。";
    }

    /// <summary>本家の表示フィルターバー。既定では隠す。</summary>
    private Border BuildDisplayFilterBar()
    {
        var apply = new Button { Name = "display-filter-apply", Content = "適用(_A)", Padding = new Thickness(9, 2), Margin = new Thickness(6, 0, 0, 0) };
        apply.Click += (_, _) => ApplyDisplayFilterFromBar();
        var row = new DockPanel { Margin = new Thickness(4, 2) };
        DockPanel.SetDock(apply, Dock.Right);
        row.Children.Add(apply);
        row.Children.Add(_displayFilterBox);
        return new Border
        {
            Name = "display-filter-bar",
            IsVisible = false,
            Background = WinMergeColors.FrameFace,
            BorderBrush = WinMergeColors.FrameBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = row,
        };
    }

    private Control BuildFileCompareView()
    {
        // 本家のファイル名の帯（CEditorFilePathBar）は、ペインごとにエディターの上へ置く（ComparisonPane.DiffEditors.cs）。
        var body = new DockPanel();
        // 本文は直接編集できる左右のエディター（ComparisonPane.DiffEditors.cs）。一覧（DiffList）は表示せず、選択と移動の基準として残す。
        body.Children.Add(BuildDiffEditors());

        // 左端のロケーションペイン。本家と同じく本文の左に縦長で置く。
        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var location = _locationHost = new Border { Name = "location-pane-host", BorderBrush = WinMergeColors.FrameBorder, BorderThickness = new Thickness(0, 0, 1, 0), Child = _locationPane };
        main.Children.Add(location);
        Grid.SetColumn(body, 1); main.Children.Add(body);

        // 下段の Diff ペイン。選択行の左右を並べ、行内差分を本家の色で示す。高さは境界線で変えられる。
        var diffPane = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 2) };
        diffPane.Children.Add(DiffPaneRow(_diffPaneLeft));
        var rightRow = DiffPaneRow(_diffPaneRight); Grid.SetRow(rightRow, 1); diffPane.Children.Add(rightRow);
        var diffPaneHost = _diffPaneHost = new Border
        {
            Name = "diff-pane", BorderBrush = WinMergeColors.FrameBorder, BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new ScrollViewer { Content = diffPane, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
        ToolTip.SetTip(diffPaneHost, "Diff ペイン");

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        root.Children.Add(main);
        var splitter = _diffPaneSplitter = new GridSplitter { Name = "diff-pane-splitter", Height = 4, Background = WinMergeColors.FrameFace, ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(splitter, 1); root.Children.Add(splitter);
        Grid.SetRow(diffPaneHost, 2); root.Children.Add(diffPaneHost);

        DiffList.SelectionChanged += (_, _) => OnDiffSelectionChanged();
        DiffList.ContainerPrepared += (_, args) =>
        {
            // 行の中身はテンプレート適用後に作られるため、描画前の段階で色を合わせる。
            if (args.Container is ListBoxItem item) Dispatcher.UIThread.Post(() => ColorDiffRow(item), DispatcherPriority.Loaded);
        };
        DiffList.TemplateApplied += (_, args) =>
        {
            if (_diffListScroll is not null) _diffListScroll.ScrollChanged -= OnDiffListScrolled;
            _diffListScroll = args.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
            if (_diffListScroll is not null) _diffListScroll.ScrollChanged += OnDiffListScrolled;
        };
        // 本家は現在行を青く塗らず、選択中の差分ブロックだけを赤系で示す。一覧の選択色は淡い灰色に抑える。
        foreach (var key in new[] { "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush",
                     "SystemControlHighlightListAccentHighBrush", "SystemControlHighlightListLowBrush", "SystemControlHighlightListMediumBrush" })
            DiffList.Resources[key] = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
        _locationPane.RowRequested += ScrollDiffListToRow;
        if (_owner is MainWindow window) _locationPane.MoveCursorOnClick = window.MoveCursorOnClick;
        _locationPane.ContextMenu = BuildLocationMenu();
        var host = new DockPanel();
        _displayFilterBar = BuildDisplayFilterBar();
        DockPanel.SetDock(_displayFilterBar, Dock.Top);
        host.Children.Add(_displayFilterBar);
        host.Children.Add(root);
        return host;
    }

    /// <summary>本家のロケーションペインの右クリック（IDR_POPUP_LOCATIONBAR）。</summary>
    private ContextMenu BuildLocationMenu()
    {
        MenuItem Entry(string msgid, Action action)
        {
            var item = new MenuItem { Header = UiText.Menu(msgid), Tag = msgid };
            item.Click += (_, _) => action();
            return item;
        }
        var goToLine = Entry("G&o to Diff", () => _locationPane.RequestRowAt(_locationPane.LastPointerY));
        var goTo = Entry("&Go to...\tCtrl+G", () => _ = ExecuteFrameCommandAsync(FrameCommand.GoTo));
        var definition = Entry("Go to &Definition\tF12", () => _ = ExecuteFrameCommandAsync(FrameCommand.GoToDefinition));
        var moveCursor = new MenuItem { Header = UiText.Menu("Move Cursor on &Click"), Tag = "Move Cursor on &Click", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _locationPane.MoveCursorOnClick };
        moveCursor.Click += (_, _) => { if (_owner is MainWindow window) window.SetMoveCursorOnClick(moveCursor.IsChecked == true); };
        var none = new MenuItem { Header = UiText.Menu("&No Moved Blocks"), Tag = "&No Moved Blocks", ToggleType = MenuItemToggleType.Radio };
        var all = new MenuItem { Header = UiText.Menu("&All Moved Blocks"), Tag = "&All Moved Blocks", ToggleType = MenuItemToggleType.Radio };
        none.Click += (_, _) => { if (_owner is MainWindow window) _ = window.SetDetectMovedBlocksAsync(false); };
        all.Click += (_, _) => { if (_owner is MainWindow window) _ = window.SetDetectMovedBlocksAsync(true); };
        var menu = new ContextMenu
        {
            Items = { goToLine, goTo, definition, new Separator(), moveCursor, new Separator(), none, all },
        };
        menu.Opening += (_, _) =>
        {
            var row = _locationPane.RowAt(_locationPane.LastPointerY);
            int? line = row >= 0 && CurrentDiff is { } diff && row < diff.Rows.Count
                ? diff.Rows[row].LeftLineNumber ?? diff.Rows[row].RightLineNumber : null;
            goToLine.Header = line is int number ? UiText.Menu("G&o to Line %1").Replace("%1", number.ToString()) : UiText.Menu("G&o to Diff");
            goToLine.IsEnabled = line is not null;
            moveCursor.IsChecked = _locationPane.MoveCursorOnClick;
            var detect = (_owner as MainWindow)?.DetectMovedBlocks == true;
            none.IsChecked = !detect;
            all.IsChecked = detect;
        };
        return menu;
    }

    private static TextBlock HeaderPathText(string name) => new()
    {
        Name = name, Margin = new Thickness(0, 3, 6, 3), FontSize = 12, Foreground = WinMergeColors.FrameText,
        TextTrimming = TextTrimming.PrefixCharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    private static TextBlock DiffPaneText(string name) => new()
    {
        Name = name, FontFamily = new FontFamily("Cascadia Mono, Menlo, Consolas, monospace"), FontSize = 13, Margin = new Thickness(6, 1),
        MinHeight = 18, TextWrapping = TextWrapping.NoWrap,
    };

    private static Control DiffPaneRow(TextBlock text) => new Border { Child = text };

    // 差分結果が変わったら、ロケーションペインと Diff ペインを作り直す。
    private void OnCurrentDiffChanged()
    {
        _locationPane.SetDiff(CurrentDiff);
        RebuildDiffEditors();
        // 比較の有無で、選択画面（OpenView）に使える高さが変わる。
        UpdateComparisonToolbarHeight();
        // 帯のパスは比較した時点の入力パスを示す。編集欄だけの比較ではパスが空なので何も出さない。
        _leftHeaderPath.Text = CurrentDiff is null ? "" : LeftPath.Text ?? "";
        _rightHeaderPath.Text = CurrentDiff is null ? "" : RightPath.Text ?? "";
        _selectedBlock = -1;
        UpdateDiffPane();
        UpdateLocationViewport();
    }

    private void OnDiffSelectionChanged()
    {
        var index = DiffList.SelectedIndex;
        var block = CurrentDiff?.Blocks.FirstOrDefault(x => index >= x.RowStart && index < x.RowStart + x.RowCount);
        var selected = block?.Index ?? -1;
        if (selected != _selectedBlock)
        {
            _selectedBlock = selected;
            _locationPane.SetCurrentBlock(selected);
            foreach (var container in DiffList.GetRealizedContainers().OfType<ListBoxItem>()) ColorDiffRow(container);
            InvalidateDiffEditorHighlights();
        }
        // 一覧の選択（差分の移動・キー操作）をエディターのキャレット行へ写す。エディター側からの選択では写し返さない。
        if (!_diffViewSyncing && index >= 0) MoveDiffEditorsToRow(index, false);
        UpdateDiffPane();
    }

    /// <summary>行の左右セルを、選択中の差分ブロックなら本家の選択色、それ以外なら通常の差分色で塗る。</summary>
    private void ColorDiffRow(ListBoxItem item)
    {
        if (CurrentDiff is null) return;
        var index = DiffList.IndexFromContainer(item);
        var inSelected = _selectedBlock >= 0 && _selectedBlock < CurrentDiff.Blocks.Count
            && index >= CurrentDiff.Blocks[_selectedBlock].RowStart && index < CurrentDiff.Blocks[_selectedBlock].RowStart + CurrentDiff.Blocks[_selectedBlock].RowCount;
        foreach (var cell in item.GetVisualDescendants().OfType<Border>())
        {
            if (cell.Tag is not DiffCellTag tag) continue;
            cell.Background = tag.HasLine
                ? inSelected ? WinMergeColors.SelectedDifference : WinMergeColors.Difference
                : inSelected ? WinMergeColors.SelectedDifferenceDeleted : WinMergeColors.DifferenceDeleted;
        }
    }

    // Diff ペインには選択行の左右を表示する。未選択なら選択中の差分ブロックの先頭行を表示する。
    private void UpdateDiffPane()
    {
        var row = DiffList.SelectedItem as DiffRow;
        // 本家の Diff ペインも本文と同じ「行内差異を表示」の設定に従う。
        var spans = TextViewOptions.ViewLineDifferences;
        SetDiffPaneText(_diffPaneLeft, row?.LeftText, spans ? row?.LeftSpans ?? [] : []);
        SetDiffPaneText(_diffPaneRight, row?.RightText, spans ? row?.RightSpans ?? [] : []);
    }

    private static void SetDiffPaneText(TextBlock block, string? text, IReadOnlyList<InlineSpan> spans)
    {
        block.Inlines?.Clear();
        block.Text = null;
        if (text is null) { block.Text = ""; return; }
        if (spans.Count == 0) { block.Text = text; return; }
        var offset = 0;
        foreach (var span in spans)
        {
            block.Inlines!.Add(new Run(text[offset..span.Start]));
            block.Inlines.Add(new Run(text.Substring(span.Start, span.Length)) { Background = WinMergeColors.WordDifference });
            offset = span.Start + span.Length;
        }
        block.Inlines!.Add(new Run(text[offset..]));
    }

    private void OnDiffListScrolled(object? sender, ScrollChangedEventArgs e) => UpdateLocationViewport();

    // ロケーションペインの表示範囲枠を、一覧のスクロール位置に合わせる。
    private void UpdateLocationViewport()
    {
        if (DiffEditorViewport() is { } editor) { _locationPane.SetViewport(editor.Top, editor.Height); return; }
        if (_diffListScroll is not { } scroll || scroll.Extent.Height <= 0) { _locationPane.SetViewport(0, 1); return; }
        _locationPane.SetViewport(scroll.Offset.Y / scroll.Extent.Height, scroll.Viewport.Height / scroll.Extent.Height);
    }

    /// <summary>
    /// 差分の移動先を表示する。本家と同じく、ブロックを画面の端ではなく中央付近に置き、前後の文脈と後続の行も見えるようにする。
    /// 先に選択行を実体化してから位置を合わせ、仮想化された一覧でも確実に表示する。
    /// </summary>
    private void RevealDifference(DiffBlock block)
    {
        MoveDiffEditorsToRow(block.RowStart, false);
        ScrollDiffListToRow(block.RowStart + block.RowCount / 2);
    }

    // ロケーションペインで指定された行が本文の中央に来るようにスクロールする（本家の既定動作）。
    private void ScrollDiffListToRow(int row)
    {
        if (CurrentDiff is not { Rows.Count: > 0 } diff) return;
        // 本文はエディターなので、エディターを行の位置へスクロールする（左右は同期している）。
        _leftDiffView.View.UpdateLayout();
        if (_leftDiffView.View.TextArea.TextView.DefaultLineHeight > 0) { ScrollDiffEditorsToRow(row); UpdateLocationViewport(); return; }
        if (_diffListScroll is { Extent.Height: > 0 } scroll)
        {
            var target = (double)row / diff.Rows.Count * scroll.Extent.Height - scroll.Viewport.Height / 2;
            scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(target, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        }
        else DiffList.ScrollIntoView(row);
        UpdateLocationViewport();
    }
}
