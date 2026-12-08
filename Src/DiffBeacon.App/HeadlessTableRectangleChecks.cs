using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DiffBeacon.App;

// 実際の比較ペインでセル範囲を操作し、原文・履歴・クリップボード・保存バイト列を確かめる。
internal static class HeadlessTableRectangleChecks
{
    private sealed class MemoryClipboard : IEditorClipboard
    {
        internal string? Text;
        internal int Writes;
        public Task<string?> ReadTextAsync() => Task.FromResult(Text);
        public Task WriteTextAsync(string text) { Text = text; Writes++; return Task.CompletedTask; }
    }

    internal static void Run(MainWindow window, ComparisonPane pane, string output, Action<string, bool, string> check,
        Action<string> screenshot, Action<Task> pump)
    {
        var directory = Path.Combine(output, "table-rectangle"); Directory.CreateDirectory(directory);
        var encoding = new UTF8Encoding(true);
        var clipboard = new MemoryClipboard();
        var leftPath = "";
        void Verify(string name, bool passed, string detail = "") => check("table rectangle " + name, passed, detail);
        TablePanel Load(string name, string left, string? right = null, string? ancestor = null, bool leftReadOnly = false, bool allowNewlines = true)
        {
            pane.DiscardChanges();
            leftPath = Path.Combine(directory, name + "-left.csv");
            var rightPath = Path.Combine(directory, name + "-right.csv");
            var basePath = ancestor is null ? "" : Path.Combine(directory, name + "-base.csv");
            File.WriteAllText(leftPath, left, encoding); File.WriteAllText(rightPath, right ?? left, encoding);
            if (ancestor is not null) File.WriteAllText(basePath, ancestor, encoding);
            pane.ApplyProject(new ComparisonProject { LeftPath = leftPath, RightPath = rightPath, BasePath = basePath, Mode = "Table",
                TableDelimiter = ';', TableQuote = '\'', TableAllowNewlinesInQuotes = allowNewlines, LeftReadOnly = leftReadOnly });
            pane.DiscardChanges(); pump(pane.CompareProjectAsync()); Dispatcher.UIThread.RunJobs();
            var panel = pane.GetVisualDescendants().OfType<TablePanel>().Single();
            panel.ClipboardBridge = clipboard; clipboard.Text = "unchanged"; clipboard.Writes = 0;
            return panel;
        }
        void Settle(TablePanel panel)
        {
            if (panel.PendingOperation is { } operation) pump(operation);
            Dispatcher.UIThread.RunJobs();
        }
        void Click(TablePanel panel, string label)
        {
            panel.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle(panel);
        }
        void Pointer(Control control, RawInputModifiers modifiers = RawInputModifiers.None, double? top = null)
        {
            Dispatcher.UIThread.RunJobs();
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, top ?? control.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left, modifiers); window.MouseUp(point, MouseButton.Left, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
        Border Cell(TablePanel panel, int side, int row, int column)
        {
            Dispatcher.UIThread.RunJobs();
            return panel.GetVisualDescendants().OfType<Grid>().Single(grid => grid.Name == $"table-row-cells-{side}-{row}")
                .Children.OfType<Border>().Single(border => Grid.GetColumn(border) == column % 32 + 1);
        }
        void Key_(TablePanel panel, Key key, PhysicalKey physical, RawInputModifiers modifiers)
        {
            window.KeyPress(key, modifiers, physical, null); window.KeyRelease(key, modifiers, physical, null);
            Settle(panel);
        }
        void Range(TablePanel panel, int top, int left, int bottom, int right, int side = 0)
        { panel.SelectCell(side, top, left); panel.ExtendRange(bottom, right); }
        bool Selected(TablePanel panel, int top, int left, int bottom, int right)
            => panel.SelectedRange == new TablePanel.CellRange(0, top, left, bottom, right);
        bool Refused(Func<Task> operation)
        {
            try { pump(operation()); return false; }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FormatException) { return true; }
        }

        const string source = "id;name;note\r\n1;'a;b';x\r\n2;bob;'q''uote'\r\n3;carol;z\r\n";
        const string inserted = "id;name;note\r\nextra;extra;extra\r\n1;'a;b';x\r\n2;bob;'q''uote'\r\n3;carol;z\r\n";
        var panel = Load("ghost", source, inserted);
        Verify("fixture has an unmatched left row", panel.Comparison.Rows.Count == 5 && panel.Comparison.GetSourceRow(0, 1) is null);

        Pointer(Cell(panel, 0, 0, 1));
        Pointer(Cell(panel, 0, 3, 2), RawInputModifiers.Shift);
        Verify("shift click extends from selected cell", Selected(panel, 0, 1, 3, 2) && panel.CellEditor.Text == "name", panel.SearchStatus);
        Verify("range is highlighted on realized cells", Cell(panel, 0, 2, 1).BorderThickness.Left == 2 && Cell(panel, 0, 2, 0).BorderThickness.Left < 1);
        screenshot("table-rectangle-selection.png");
        Key_(panel, Key.C, PhysicalKey.C, RawInputModifiers.Control);
        Verify("copy skips unmatched rows and requotes cells", clipboard.Text == "name;note\r\n'a;b';x\r\nbob;'q''uote'", clipboard.Text ?? "");
        Key_(panel, Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Key_(panel, Key.Left, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Verify("shift arrows move the range end", Selected(panel, 0, 1, 4, 1), panel.SelectedRange.ToString() ?? "");

        var writes = 0;
        EventHandler<AvaloniaPropertyChangedEventArgs> count = (_, args) => { if (args.Property == TextBox.TextProperty) writes++; };
        pane.LeftEditor.PropertyChanged += count;
        Range(panel, 2, 1, 3, 2); Click(panel, "範囲を切り取り");
        pane.LeftEditor.PropertyChanged -= count;
        const string cleared = "id;name;note\r\n1;'';\r\n2;;''\r\n3;carol;z\r\n";
        Verify("cut writes clipboard once", clipboard.Text == "'a;b';x\r\nbob;'q''uote'", clipboard.Text ?? "");
        Verify("cut empties only target cells in one write", pane.LeftEditor.Text == cleared && pane.RightEditor.Text == inserted && writes == 1,
            $"writes={writes}; {pane.LeftEditor.Text}");
        Verify("cut recompares changed cells", panel.Comparison.Documents[0].SourceText == cleared &&
            Enumerable.Range(0, panel.Comparison.Rows.Count).Count(row => panel.Comparison.GetSourceRow(0, row) is not null &&
                panel.Comparison.GetKind(0, row, 1) != DiffBeacon.Core.DiffKind.Equal) == 2);
        pump(pane.SaveAsync(false));
        Verify("save keeps BOM and line endings", File.ReadAllBytes(leftPath).SequenceEqual(encoding.GetPreamble().Concat(encoding.GetBytes(cleared))));
        Click(panel, "セル編集を戻す");
        Verify("one undo restores exact source", pane.LeftEditor.Text == source);
        Click(panel, "セル編集をやり直す");
        Verify("one redo restores the cut", pane.LeftEditor.Text == cleared);
        Click(panel, "セル編集を戻す");

        Range(panel, 2, 1, 3, 1); clipboard.Text = "unchanged";
        Cell(panel, 0, 2, 1).FindAncestorOfType<ListBoxItem>()!.Focus();
        Key_(panel, Key.Delete, PhysicalKey.Delete, RawInputModifiers.None);
        Verify("delete key empties range without touching clipboard", pane.LeftEditor.Text == "id;name;note\r\n1;'';x\r\n2;;'q''uote'\r\n3;carol;z\r\n" && clipboard.Text == "unchanged", pane.LeftEditor.Text ?? "");
        pump(panel.UndoAsync());
        Verify("delete is one undo", pane.LeftEditor.Text == source);

        panel.SelectCell(0, 3, 1); clipboard.Text = "P;Q;R\r\nS;T;U\r\nV;W;X";
        Click(panel, "左上から貼り付け");
        Verify("paste fills from top left and truncates both edges", pane.LeftEditor.Text == "id;name;note\r\n1;'a;b';x\r\n2;P;'Q'\r\n3;S;T\r\n" && panel.SearchStatus.Contains("5 セルは切り捨て", StringComparison.Ordinal),
            panel.SearchStatus + " / " + pane.LeftEditor.Text);
        pump(panel.UndoAsync());
        Verify("paste is one undo", pane.LeftEditor.Text == source);
        panel.SelectCell(0, 0, 0); clipboard.Text = "A\r\n'B;'\r\n";
        pump(panel.PasteRangeAsync());
        Verify("paste skips unmatched rows", pane.LeftEditor.Text == "A;name;note\r\n'B;';'a;b';x\r\n2;bob;'q''uote'\r\n3;carol;z\r\n", pane.LeftEditor.Text ?? "");
        pump(panel.UndoAsync());

        panel.SelectCell(0, 1, 0);
        Verify("unmatched row alone is refused", Refused(panel.DeleteRangeAsync) && Refused(panel.PasteRangeAsync) && pane.LeftEditor.Text == source);
        Range(panel, 2, 1, 3, 1); panel.CellEditor.Text = "draft";
        Verify("pending cell draft is refused", Refused(panel.CopyRangeAsync) && Refused(panel.CutRangeAsync) && Refused(panel.DeleteRangeAsync) && Refused(panel.PasteRangeAsync)
            && pane.LeftEditor.Text == source && panel.CellEditor.Text == "draft");
        panel.DiscardCellDraft(); pane.LeftEditor.Text = source + "4;new;n\r\n"; clipboard.Writes = 0;
        Verify("stale coordinates are refused", Refused(panel.CutRangeAsync) && Refused(panel.DeleteRangeAsync) && clipboard.Writes == 0 && pane.LeftEditor.Text == source + "4;new;n\r\n");

        panel = Load("readonly", source, source, leftReadOnly: true);
        Range(panel, 1, 0, 2, 1);
        Verify("readonly pane refuses changes and keeps clipboard", Refused(panel.CutRangeAsync) && Refused(panel.DeleteRangeAsync) && Refused(panel.PasteRangeAsync) && clipboard.Writes == 0 && pane.LeftEditor.Text == source);
        pump(panel.CopyRangeAsync());
        Verify("readonly pane can copy", clipboard.Text == "1;'a;b'\r\n2;bob", clipboard.Text ?? "");

        panel = Load("ancestor", source, source, source);
        Range(panel, 1, 0, 2, 1, side: 1);
        Verify("ancestor refuses changes", Refused(panel.CutRangeAsync) && Refused(panel.DeleteRangeAsync) && Refused(panel.PasteRangeAsync) && clipboard.Writes == 0
            && panel.Comparison.Documents[1].SourceText == source);

        panel = Load("ragged", "a;b\r\nc\r\n");
        Range(panel, 0, 1, 1, 1); clipboard.Text = "1\r\n2";
        Verify("missing cell refuses the whole change", Refused(panel.DeleteRangeAsync) && Refused(panel.PasteRangeAsync) && pane.LeftEditor.Text == "a;b\r\nc\r\n");
        pump(panel.CopyRangeAsync());
        Verify("copy keeps a final empty single cell", clipboard.Text == "b\r\n''", clipboard.Text ?? "");

        panel = Load("newline", "a;b\r\n", allowNewlines: false);
        panel.SelectCell(0, 0, 0); clipboard.Text = "ok;'two\r\nlines'";
        Verify("forbidden quoted newline refuses the whole paste", Refused(panel.PasteRangeAsync) && pane.LeftEditor.Text == "a;b\r\n");

        panel = Load("columns", source, inserted);
        var headers = panel.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Name == "table-use-first-row-as-headers");
        headers.IsChecked = true; Dispatcher.UIThread.RunJobs();
        Pointer(panel.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "table-column-header-0-1"));
        Verify("column header selects the whole column", Selected(panel, 0, 1, 4, 1), panel.SelectedRange.ToString() ?? "");
        Key_(panel, Key.C, PhysicalKey.C, RawInputModifiers.Control);
        Verify("column copy includes the first row", clipboard.Text == "name\r\n'a;b'\r\nbob\r\ncarol", clipboard.Text ?? "");
        headers.IsChecked = false;

        var wide = string.Join(';', Enumerable.Range(1, 40)) + "\r\n";
        panel = Load("paged", wide);
        // ページ末尾の列はウィンドウの外にあるので、横へスクロールしてから押す。
        Cell(panel, 0, 0, 31).BringIntoView();
        // 1行だけの表では行の横スクロールバーがセル中央に重なるので、上端寄りを押す。
        Pointer(Cell(panel, 0, 0, 31), top: 3);
        Verify("last column of a page can be clicked", Selected(panel, 0, 31, 0, 31), panel.SelectedRange.ToString() ?? "");
        Key_(panel, Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Verify("range extends across column pages", Selected(panel, 0, 31, 0, 32) && Cell(panel, 0, 0, 32).BorderThickness.Left == 2, panel.SelectedRange.ToString() ?? "");
        Key_(panel, Key.C, PhysicalKey.C, RawInputModifiers.Control);
        Verify("cross page copy uses source columns", clipboard.Text == "32;33", clipboard.Text ?? "");
        pane.DiscardChanges();
    }
}
