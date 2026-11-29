using Avalonia.Controls;
using Avalonia.Layout;
using DiffBeacon.Core;

namespace DiffBeacon.App;

public sealed partial class ComparisonPane
{
    /// <summary>自己検証が、比較統計のダイアログが出たときに読む。</summary>
    internal Action<Window>? FolderStatisticsShown { get; set; }

    /// <summary>フォルダー比較の統計。ファイルはテキストとバイナリを分ける。</summary>
    internal static IReadOnlyList<(string Label, int Folders, int Files, int BinaryFiles)> CountFolderStatistics(DirectoryComparisonResult model)
    {
        int Of(DirectoryEntryKind kind, bool? binary, params DirectoryDifferenceKind[] statuses) => model.AllEntries.Count(entry =>
            entry.EntryKind == kind && !entry.IsFiltered && entry.Error is null && statuses.Contains(entry.Status) && (binary is null || entry.IsBinary == binary));
        int Skipped(DirectoryEntryKind kind, bool binary) => model.AllEntries.Count(entry => entry.IsFiltered && entry.EntryKind == kind && entry.IsBinary == binary);
        return
        [
            (UiText.Menu("Identical"), Of(DirectoryEntryKind.Directory, null, DirectoryDifferenceKind.Equal), Of(DirectoryEntryKind.File, false, DirectoryDifferenceKind.Equal), Of(DirectoryEntryKind.File, true, DirectoryDifferenceKind.Equal)),
            (UiText.Menu("Different"), Of(DirectoryEntryKind.Directory, null, DirectoryDifferenceKind.Modified, DirectoryDifferenceKind.TypeConflict), Of(DirectoryEntryKind.File, false, DirectoryDifferenceKind.Modified, DirectoryDifferenceKind.TypeConflict), Of(DirectoryEntryKind.File, true, DirectoryDifferenceKind.Modified, DirectoryDifferenceKind.TypeConflict)),
            (UiText.Menu("Left only"), Of(DirectoryEntryKind.Directory, null, DirectoryDifferenceKind.LeftOnly), Of(DirectoryEntryKind.File, false, DirectoryDifferenceKind.LeftOnly), Of(DirectoryEntryKind.File, true, DirectoryDifferenceKind.LeftOnly)),
            (UiText.Menu("Middle only"), Of(DirectoryEntryKind.Directory, null, DirectoryDifferenceKind.MiddleOnly), Of(DirectoryEntryKind.File, false, DirectoryDifferenceKind.MiddleOnly), Of(DirectoryEntryKind.File, true, DirectoryDifferenceKind.MiddleOnly)),
            (UiText.Menu("Right only"), Of(DirectoryEntryKind.Directory, null, DirectoryDifferenceKind.RightOnly), Of(DirectoryEntryKind.File, false, DirectoryDifferenceKind.RightOnly), Of(DirectoryEntryKind.File, true, DirectoryDifferenceKind.RightOnly)),
            (UiText.Menu("Skipped"), Skipped(DirectoryEntryKind.Directory, false) + Skipped(DirectoryEntryKind.Directory, true), Skipped(DirectoryEntryKind.File, false), Skipped(DirectoryEntryKind.File, true)),
        ];
    }

    /// <summary>比較統計を出す。フォルダー比較が無いときは状態欄に理由を出す。</summary>
    internal async Task ShowFolderStatisticsAsync()
    {
        if (_directoryComparison is not { } model) { _status.Text = "フォルダー比較がありません。"; return; }
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var lines = CountFolderStatistics(model).Select(row => row.Label + "  " + UiText.Menu("Folders:") + " " + row.Folders + "  " + UiText.Menu("Files:") + " " + row.Files + "  " + UiText.Menu("Binary:") + " " + row.BinaryFiles);
        var text = new TextBlock { Name = "folder-statistics", Text = string.Join("\n", lines), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var dialog = new Window
        {
            Name = "folder-statistics-dialog", Title = UiText.Menu("Compare Statistics"), Width = 420, Height = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false,
        };
        var ok = new Button { Name = "folder-statistics-ok", Content = UiText.Menu("&Ok"), IsDefault = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => dialog.Close();
        var body = new StackPanel { Margin = new Avalonia.Thickness(12), Spacing = 12, Children = { text, ok } };
        dialog.Content = body;
        var closing = dialog.ShowDialog(owner);
        FolderStatisticsShown?.Invoke(dialog);
        await closing;
    }
}
