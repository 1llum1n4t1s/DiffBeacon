using System.Text;
using Avalonia;
using Avalonia.Input;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace DiffBeacon.App;

/// <summary>
/// 差分タブのエディターの矩形選択（Alt+ドラッグ、Alt+Shift+矢印、ルーラーのドラッグ）の文字編集。
///
/// 設計の要点:
/// - 矩形の列は AvaloniaEdit の <see cref="RectangleSelection"/>（描画位置で決まる）を使い、編集は各行の範囲を正本の位置へ直して正本を書き換える。
///   ゴースト行と折りたたんだ行は対象から外すので、ゴースト行は本物の行にならない。
/// - 削除・Backspace・文字入力・貼り付けは、一回の操作を共有の履歴の一件にして比較し直す。入力の後は同じ列の幅0の矩形を選び直し、続けて入力できる。
/// - このアプリで矩形コピー・切り取りした文字列を貼るときは、左上の列へ行ごとに差し込む（列貼り付け）。届かない行は空白で埋め、
///   文書の末尾を超える分はその文書の改行で行を足す。それ以外の文字列は、矩形の列を消して左上へそのまま貼る。
/// </summary>
public sealed partial class ComparisonPane
{
    // このアプリで最後に矩形コピー・切り取りした内容（全タブで共有）。クリップボードの文字列が同じときだけ列貼り付けにする。
    private static (string Text, string[] Rows)? s_columnClip;

    /// <summary>矩形の一行。Line は正本の行（0始まり）、Start・End は正本の位置、Padding は行末より右の列を埋める空白の数。</summary>
    private readonly record struct RectangleRow(int Line, int Start, int End, int Padding, int DisplayLine, int VisualColumn);

    /// <summary>表示の行の、指定した描画位置（X）に当たる位置。行末より右は仮想の列になる。</summary>
    internal static TextViewPosition PositionAtX(TextView textView, int line, double x)
    {
        var documentLine = textView.Document.GetLineByNumber(line);
        var visual = textView.GetOrConstructVisualLine(documentLine);
        var visualColumn = visual.GetVisualColumn(new Point(x, visual.VisualTop), allowVirtualSpace: true);
        var column = visual.FirstDocumentLine.Offset + visual.GetRelativeOffset(visualColumn) - documentLine.Offset;
        return new TextViewPosition(line, Math.Clamp(column, 0, documentLine.Length) + 1, visualColumn);
    }

    private static double ColumnX(TextView textView, int line, int visualColumn)
        => textView.GetOrConstructVisualLine(textView.Document.GetLineByNumber(line)).GetVisualPosition(visualColumn, VisualYPosition.LineTop).X;

    private static double ColumnXOfOffset(TextView textView, int offset)
    {
        var line = textView.Document.GetLineByOffset(offset);
        var visual = textView.GetOrConstructVisualLine(line);
        return ColumnX(textView, line.LineNumber, visual.GetVisualColumn(offset - visual.FirstDocumentLine.Offset));
    }

    /// <summary>正本の行（添字）を表示している行番号（1始まり）の並び。</summary>
    private static List<int> RealDisplayLines(DiffEditorSide view, string real)
    {
        var ghosts = HasGhostMarks(real) ? null : view.GhostLineNumbers();
        var result = new List<int>(view.View.Document.LineCount);
        for (var number = 1; number <= view.View.Document.LineCount; number++)
            if (ghosts?.Contains(number) != true) result.Add(number);
        return result;
    }

    /// <summary>表示の位置を、その本物の行の中の正本の位置にする（目印の文字は数えない）。</summary>
    private static int RealOffsetInLine(DiffEditorSide view, (int Start, int Length) realLine, int lineOffset, int offset, bool marksAreText)
    {
        var column = 0;
        for (var p = lineOffset; p < offset; p++) if (marksAreText || !IsGhostMark(view.View.Document.GetCharAt(p))) column++;
        return realLine.Start + Math.Min(column, realLine.Length);
    }

    private static List<RectangleRow> RectangleRows(DiffEditorSide view, string real, List<(int Start, int Length)> lines, RectangleSelection rectangle)
    {
        var textView = view.View.TextArea.TextView;
        var document = view.View.Document;
        var displays = RealDisplayLines(view, real);
        var marksAreText = HasGhostMarks(real);
        var rows = new List<RectangleRow>();
        foreach (var segment in rectangle.Segments)
        {
            var line = document.GetLineByOffset(segment.StartOffset);
            var index = displays.BinarySearch(line.LineNumber);
            if (index < 0 || index >= lines.Count) continue;
            var visual = textView.GetOrConstructVisualLine(line);
            if (visual.FirstDocumentLine != line || visual.LastDocumentLine != line) continue;
            var start = RealOffsetInLine(view, lines[index], line.Offset, segment.StartOffset, marksAreText);
            var end = RealOffsetInLine(view, lines[index], line.Offset, Math.Min(segment.EndOffset, line.EndOffset), marksAreText);
            var padding = segment.StartOffset == line.EndOffset ? Math.Max(0, segment.StartVisualColumn - visual.VisualLength) : 0;
            rows.Add(new(index, start, Math.Max(start, end), padding, line.LineNumber, segment.StartVisualColumn));
        }
        return rows;
    }

    /// <summary>矩形の各行の本文を、その行の正本の改行で区切る。</summary>
    private static string JoinRectangleRows(string real, List<(int Start, int Length)> lines, List<RectangleRow> rows)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i > 0) builder.Append(LineEndingAt(real, lines, rows[i - 1].Start));
            builder.Append(real, rows[i].Start, rows[i].End - rows[i].Start);
        }
        return builder.ToString();
    }

    /// <summary>重ならない差し替えをまとめて当てる。</summary>
    private static string ApplyEdits(string real, List<(int Start, int End, string Insert)> edits)
    {
        var builder = new StringBuilder(real.Length);
        var position = 0;
        foreach (var (start, end, insert) in edits.OrderBy(edit => edit.Start))
        {
            builder.Append(real, position, start - position).Append(insert);
            position = end;
        }
        return builder.Append(real, position, real.Length - position).ToString();
    }

    /// <summary>矩形選択中の Delete・Backspace・Tab・Enter・Shift+Tab を組込みの処理より先に受ける。処理したら true。</summary>
    private bool HandleRectangleKey(DiffEditorSide side, KeyEventArgs args)
    {
        if (side.View.TextArea.Selection is not RectangleSelection) return false;
        // 改行と字下げの解除は、組込みの処理だとゴースト行が本物の行になるので何もしない。
        if (args.Key == Key.Enter && args.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift
            || args.Key == Key.Tab && args.KeyModifiers == KeyModifiers.Shift)
        { _status.Text = "矩形選択中は改行と字下げの解除はできません。"; return true; }
        if (args.Key is Key.Delete or Key.Back) { EditRectangle(side.SourceSide, null, backward: args.Key == Key.Back); return true; }
        if (args.Key == Key.Tab && args.KeyModifiers == KeyModifiers.None) { EditRectangle(side.SourceSide, "\t", backward: false); return true; }
        return false;
    }

    /// <summary>矩形選択中の文字入力は、全行の同じ列に入れる。処理したら true。</summary>
    private bool HandleRectangleTextInput(DiffEditorSide side, string? input)
    {
        if (side.View.TextArea.Selection is not RectangleSelection || string.IsNullOrEmpty(input)) return false;
        // 制御文字（実行環境が Backspace などと一緒に送るもの）と目印の文字は入れない。
        if (!input.Any(c => char.IsControl(c) && c != '\t' || IsGhostMark(c))) EditRectangle(side.SourceSide, input, backward: false);
        return true;
    }

    /// <summary>input があれば矩形の各行を input に置き換える。null なら削除（幅0なら backward の向きに一文字。行はつながない）。</summary>
    private void EditRectangle(int side, string? input, bool backward)
    {
        _activeLineBookmarkSide = side;
        if (!PrepareTextSearch(side, out var view, out var real)) return;
        if (view.View.TextArea.Selection is not RectangleSelection rectangle) return;
        if (!CanEditText(side, view, input is null ? "削除できません" : "入力できません")) return;
        var lines = TextSearcher.Lines(real);
        var rows = RectangleRows(view, real, lines, rectangle);
        if (rows.Count == 0) return;
        var textView = view.View.TextArea.TextView;
        var top = rows[0];
        var x = ColumnX(textView, top.DisplayLine, top.VisualColumn);
        int? anchor = null;
        var edits = new List<(int Start, int End, string Insert)>();
        if (input is not null)
        {
            foreach (var row in rows) edits.Add((row.Start, row.End, new string(' ', row.Padding) + input));
            anchor = top.Start + top.Padding + input.Length;
        }
        else if (rows.Any(row => row.End > row.Start))
        {
            foreach (var row in rows) if (row.End > row.Start) edits.Add((row.Start, row.End, ""));
        }
        else
        {
            foreach (var row in rows)
            {
                var (lineStart, length) = lines[row.Line];
                if (backward)
                {
                    if (row.Padding > 0 || row.Start <= lineStart) continue;
                    var count = row.Start - lineStart >= 2 && char.IsSurrogatePair(real[row.Start - 2], real[row.Start - 1]) ? 2 : 1;
                    edits.Add((row.Start - count, row.Start, ""));
                    if (row.Line == top.Line) anchor = row.Start - count;
                }
                else if (row.Start < lineStart + length)
                {
                    var count = row.Start + 1 < lineStart + length && char.IsSurrogatePair(real[row.Start], real[row.Start + 1]) ? 2 : 1;
                    edits.Add((row.Start, row.Start + count, ""));
                }
            }
            if (backward && top.Padding > 0) x = Math.Max(0, x - textView.WideSpaceWidth);
        }
        var text = real;
        if (edits.Count > 0)
        {
            text = ApplyEdits(real, edits);
            ApplyReplacedText(side, text);
        }
        SelectColumn(side, text, top.Line, rows[^1].Line, anchor, x);
    }

    /// <summary>正本の行の範囲で、幅0の矩形を選ぶ。anchor（先頭の行の正本の位置）があればその列、無ければ x の列。</summary>
    private void SelectColumn(int side, string real, int topLine, int bottomLine, int? anchor, double x)
    {
        var view = _diffViews[side];
        var area = view.View.TextArea;
        var lines = TextSearcher.Lines(real);
        var displays = RealDisplayLines(view, real);
        if (topLine >= displays.Count || bottomLine >= displays.Count) return;
        if (anchor is { } offset) x = ColumnXOfOffset(area.TextView, DisplayOffsetOfReal(view, real, lines, offset));
        var start = PositionAtX(area.TextView, displays[topLine], x);
        var end = PositionAtX(area.TextView, displays[bottomLine], x);
        area.Selection = new RectangleSelection(area, start, end);
        area.Caret.Position = end;
        area.Caret.BringCaretToView();
    }

    /// <summary>
    /// 列貼り付け。矩形選択があれば列を消して左上から、無ければ選択（キャレット）の位置から、rows を一行ずつ同じ列へ入れる。
    /// 折りたたんだ行へは入れられないので、その場合は null。
    /// </summary>
    private static (string Text, int Caret)? PasteColumns(DiffEditorSide view, string real, List<(int Start, int Length)> lines,
        List<RectangleRow>? box, (int Start, int End) selection, string[] rows)
    {
        var textView = view.View.TextArea.TextView;
        var document = view.View.Document;
        var displays = RealDisplayLines(view, real);
        var marksAreText = HasGhostMarks(real);
        var replaced = new Dictionary<int, (int Start, int End, int Padding)>();
        int top, next;
        double x;
        if (box is not null)
        {
            foreach (var row in box) replaced[row.Line] = (row.Start, row.End, row.Padding);
            top = box[0].Line; next = top + 1;
            x = ColumnX(textView, box[0].DisplayLine, box[0].VisualColumn);
        }
        else
        {
            top = TextSearcher.LineOf(lines, selection.Start);
            replaced[top] = (selection.Start, selection.End, 0);
            next = TextSearcher.LineOf(lines, selection.End) + 1;
            x = ColumnXOfOffset(textView, DisplayOffsetOfReal(view, real, lines, selection.Start));
        }
        var ending = LineEndingAt(real, lines, lines[^1].Start);
        var spaces = (int)Math.Round(x / textView.WideSpaceWidth);
        var edits = new List<(int Start, int End, string Insert)>();
        var appended = new StringBuilder();
        var caret = replaced[top].Start + (rows[0].Length > 0 ? replaced[top].Padding : 0);
        for (var k = 0; k < rows.Length; k++)
        {
            var line = k == 0 ? top : next + k - 1;
            var row = rows[k];
            if (replaced.Remove(line, out var range))
                edits.Add((range.Start, range.End, row.Length > 0 ? new string(' ', range.Padding) + row : ""));
            else if (line >= lines.Count)
                appended.Append(ending).Append(row.Length > 0 ? new string(' ', spaces) + row : "");
            else if (row.Length > 0)
            {
                var offset = lines[line].Start;
                var padding = spaces;
                if (line < displays.Count)
                {
                    var documentLine = document.GetLineByNumber(displays[line]);
                    var visual = textView.GetOrConstructVisualLine(documentLine);
                    if (visual.FirstDocumentLine != documentLine || visual.LastDocumentLine != documentLine) return null;
                    var position = PositionAtX(textView, documentLine.LineNumber, x);
                    var display = documentLine.Offset + position.Column - 1;
                    offset = RealOffsetInLine(view, lines[line], documentLine.Offset, display, marksAreText);
                    padding = display == documentLine.EndOffset ? Math.Max(0, position.VisualColumn - visual.VisualLength) : 0;
                }
                edits.Add((offset, offset, new string(' ', padding) + row));
            }
        }
        foreach (var range in replaced.Values) edits.Add((range.Start, range.End, ""));
        var text = ApplyEdits(real, edits) + appended;
        // 改行で終わる本文は、末尾の空の行へ貼っても改行で終わるままにする。
        if (real.Length > 0 && real[^1] is '\r' or '\n' && text.Length > 0 && text[^1] is not ('\r' or '\n')) text += ending;
        return (text, caret);
    }
}
