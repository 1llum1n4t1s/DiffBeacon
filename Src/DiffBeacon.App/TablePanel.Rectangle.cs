using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using DiffBeacon.Core;
using System.Text;

namespace DiffBeacon.App;

// セルの行×列の範囲操作。CSV原文の文字の矩形ではなく、対象セルの原文区間だけを置換する。
// 対応先のない行（そのペインに元行が無い行）は文書に含まれないので、コピー・書込みの対象から外す。
public sealed partial class TablePanel
{
    private const long MaximumRectangleOutput = 64 * 1024 * 1024;

    internal readonly record struct CellRange(int Side, int Top, int Left, int Bottom, int Right);
    private sealed record CellPosition(int Side, int Row, int Column);
    private sealed record RectangleTarget(TableComparisonResult Comparison, CellRange Range, IReadOnlyList<(int Aligned, int SourceRow)> Rows);
    private sealed record CellValue(int SourceRow, int Column, string Value);

    // 範囲の起点は選択セル、終点はここ。-1 は起点だけの選択を表す。
    private int _rangeRow = -1, _rangeColumn = -1;

    /// <summary>検証用: 設定するとクリップボードの代わりに使う（利用者のクリップボードを置き換えない）。</summary>
    internal IEditorClipboard? ClipboardBridge { get; set; }

    internal CellRange? SelectedRange
    {
        get
        {
            if (_selectedRow < 0) return null;
            var row = _rangeRow < 0 ? _selectedRow : _rangeRow;
            var column = _rangeColumn < 0 ? _selectedColumn : _rangeColumn;
            return new(_selectedSide, Math.Min(_selectedRow, row), Math.Min(_selectedColumn, column),
                Math.Max(_selectedRow, row), Math.Max(_selectedColumn, column));
        }
    }

    private sealed class TableClipboard(IClipboard clipboard) : IEditorClipboard
    {
        public Task<string?> ReadTextAsync() => clipboard.TryGetTextAsync();
        public Task WriteTextAsync(string text) => clipboard.SetTextAsync(text);
    }

    private IEditorClipboard Clipboard() => ClipboardBridge
        ?? (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? new TableClipboard(clipboard)
            : throw new InvalidOperationException("クリップボードを利用できません。"));

    private void AddRectangleActions(Panel panel)
    {
        Button(panel, "範囲をコピー", CopyRangeAsync, "table-range-copy");
        Button(panel, "範囲を切り取り", CutRangeAsync, "table-range-cut");
        Button(panel, "左上から貼り付け", PasteRangeAsync, "table-range-paste");
        Button(panel, "範囲を削除", DeleteRangeAsync, "table-range-delete");
        _rows.Focusable = true;
        _rows.AddHandler(InputElement.KeyDownEvent, HandleRangeKey, RoutingStrategies.Tunnel);
    }

    private void HandleRangeKey(object? sender, KeyEventArgs args)
    {
        var modifiers = args.KeyModifiers;
        if (modifiers == KeyModifiers.Shift)
        {
            var (rows, columns) = args.Key switch
            {
                Key.Up => (-1, 0), Key.Down => (1, 0), Key.Left => (0, -1), Key.Right => (0, 1), _ => (0, 0)
            };
            if (rows == 0 && columns == 0 || _selectedRow < 0) return;
            args.Handled = true;
            try
            {
                ExtendRange(Math.Clamp((_rangeRow < 0 ? _selectedRow : _rangeRow) + rows, 0, Comparison.Rows.Count - 1),
                    Math.Clamp((_rangeColumn < 0 ? _selectedColumn : _rangeColumn) + columns, 0, Comparison.ColumnCount - 1));
                _rows.Focus();
            }
            catch (Exception exception) { _status.Text = exception.Message; }
            return;
        }
        Func<Task>? action = (args.Key, modifiers) switch
        {
            (Key.C, KeyModifiers.Control or KeyModifiers.Meta) => CopyRangeAsync,
            (Key.X, KeyModifiers.Control or KeyModifiers.Meta) => CutRangeAsync,
            (Key.V, KeyModifiers.Control or KeyModifiers.Meta) => PasteRangeAsync,
            (Key.Delete, KeyModifiers.None) => DeleteRangeAsync,
            _ => null
        };
        if (action is null) return;
        args.Handled = true;
        _ = RunAsync(async () => { await action(); _rows.Focus(); });
    }

    internal void ExtendRange(int alignedRow, int column, bool scroll = true)
    {
        EnsureCurrent();
        if (_selectedRow < 0) throw new InvalidOperationException("範囲の起点にするセルを先に選択してください。");
        if ((uint)alignedRow >= (uint)Comparison.Rows.Count || (uint)column >= (uint)Comparison.ColumnCount)
            throw new ArgumentOutOfRangeException(nameof(column), "存在する行・列を選択してください。");
        _rangeRow = alignedRow; _rangeColumn = column;
        if (column < _firstColumn || column >= _firstColumn + ColumnsPerPage)
        { _firstColumn = column / ColumnsPerPage * ColumnsPerPage; UpdateRows(); }
        if (scroll) _rows.ScrollIntoView(alignedRow);
        RefreshRangeHighlight();
        var range = SelectedRange!.Value;
        _status.Text = UiText.Say($"範囲: {range.Bottom - range.Top + 1:N0} 行 × {range.Right - range.Left + 1:N0} 列");
    }

    // 列見出しの操作。先頭行も通常のデータ行なので範囲に含む。
    internal void SelectColumn(int side, int column)
    {
        var first = -1; var last = -1;
        for (var row = 0; row < Comparison.Rows.Count; row++)
        {
            if (Comparison.GetSourceRow(side, row) is null) continue;
            if (first < 0) first = row;
            last = row;
        }
        if (first < 0) throw new InvalidOperationException("このペインには選択できる行がありません。");
        SelectCell(side, first, column);
        ExtendRange(last, column, scroll: false);
        _rows.Focus();
    }

    private void ClearRange()
    {
        if (_rangeRow < 0 && _rangeColumn < 0) return;
        _rangeRow = -1; _rangeColumn = -1;
        RefreshRangeHighlight();
    }

    private void RefreshRangeHighlight()
    {
        foreach (var border in _rows.GetVisualDescendants().OfType<Border>())
            if (border.Tag is CellPosition position) ApplyRangeHighlight(border, position);
    }

    // 枠を太くする分だけ余白を減らし、列幅と行高を変えない。
    private void ApplyRangeHighlight(Border border, CellPosition position)
    {
        var selected = SelectedRange is { } range && (range.Top != range.Bottom || range.Left != range.Right)
            && range.Side == position.Side && position.Row >= range.Top && position.Row <= range.Bottom
            && position.Column >= range.Left && position.Column <= range.Right;
        border.BorderBrush = selected ? Brushes.DodgerBlue : Brushes.Gray;
        border.BorderThickness = new Thickness(selected ? 2 : .5);
        border.Padding = new Thickness(selected ? 4.5 : 6);
    }

    private RectangleTarget CaptureRectangle(bool write)
    {
        if (_applyingOperation) throw new InvalidOperationException("置換または範囲の操作が進行中です。");
        EnsureCurrent(); EnsureNoPendingCellEdit();
        if (SelectedRange is not { } range) throw new InvalidOperationException("操作するセルの範囲を選択してください。");
        if (_side.SelectedIndex != _selectedSide || _row.Text != (Comparison.GetSourceRow(_selectedSide, _selectedRow)?.ToString() ?? "")
            || _column.Text != (_selectedColumn + 1).ToString())
            throw new InvalidOperationException("元行・列・ペインを変更したときは先に「セルを選択」を押してください。");
        if (write && _readOnly(range.Side)) throw new InvalidOperationException("読取り専用のセルは変更できません。");
        var rows = new List<(int, int)>();
        var hasCell = false;
        for (var row = range.Top; row <= range.Bottom; row++)
        {
            if (Comparison.GetSourceRow(range.Side, row) is not { } sourceRow) continue;
            rows.Add((row, sourceRow));
            hasCell |= Comparison.GetCell(range.Side, row, range.Left) is not null;
        }
        if (!hasCell) throw new InvalidOperationException("範囲に実セルがありません。");
        return new(Comparison, range, rows);
    }

    private void EnsureRectangleUnchanged(RectangleTarget target, bool write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); EnsureCurrent(); EnsureNoPendingCellEdit();
        if (!ReferenceEquals(Comparison, target.Comparison) || SelectedRange != target.Range || write && _readOnly(target.Range.Side))
            throw new InvalidOperationException("操作中に本文・設定・範囲が変更されました。原文は更新していません。");
    }

    // 区切り文字で列を連結し、必要なセルだけを引用する。行の区切りはその文書の改行を使う。
    private static string RectangleText(RectangleTarget target, CancellationToken token)
    {
        var range = target.Range; var document = target.Comparison.Documents[range.Side]; var syntax = document.Syntax;
        var ending = document.Rows.FirstOrDefault(row => row.Ending.Length != 0)?.Ending ?? "\r\n";
        var text = new StringBuilder();
        for (var index = 0; index < target.Rows.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (index != 0) text.Append(ending);
            var cells = document.Rows[target.Rows[index].SourceRow - 1].Cells;
            for (var column = range.Left; column <= range.Right; column++)
            {
                if (column != range.Left) text.Append(syntax.Delimiter);
                var value = column < cells.Count ? cells[column].Value : "";
                // 最後の行が空の一セルだけだと、読み戻したときに行が消える。
                var quoted = value.Length == 0 && range.Left == range.Right && index == target.Rows.Count - 1
                    || value.AsSpan().IndexOfAny(syntax.Delimiter, syntax.Quote) >= 0 || value.AsSpan().IndexOfAny('\r', '\n') >= 0;
                if (quoted) text.Append(syntax.Quote).Append(value.Replace(new string(syntax.Quote, 1), new string(syntax.Quote, 2))).Append(syntax.Quote);
                else text.Append(value);
                if (text.Length > MaximumRectangleOutput) throw new InvalidOperationException("コピーする範囲が 67,108,864 文字を超えます。");
            }
        }
        return text.ToString();
    }

    private static List<CellValue> EmptyValues(RectangleTarget target)
    {
        var values = new List<CellValue>();
        foreach (var (aligned, sourceRow) in target.Rows)
            for (var column = target.Range.Left; column <= target.Range.Right; column++)
            {
                if (target.Comparison.GetCell(target.Range.Side, aligned, column) is null)
                    throw new InvalidOperationException($"元行 {sourceRow} / 列 {column + 1} に実セルがないため、範囲を変更できません。");
                values.Add(new(sourceRow, column + 1, ""));
            }
        return values;
    }

    // 一つの文書から全セルの置換区間を作り、昇順・重なりなしを確かめて連結する。
    private static string RectanglePlan(TableDocument document, IReadOnlyList<CellValue> values, CancellationToken token)
    {
        var text = new StringBuilder();
        var sourceStart = 0;
        long outputLength = document.SourceText.Length;
        foreach (var value in values)
        {
            token.ThrowIfCancellationRequested();
            // 値が同じセルは元の引用表記を保つ。
            if (document.Rows[value.SourceRow - 1].Cells[value.Column - 1].Value == value.Value) continue;
            var edit = StructuredComparer.ReplaceCell(document, value.SourceRow, value.Column, value.Value, token);
            if (edit.Start < sourceStart) throw new InvalidOperationException("置換する原文区間が不正または重複しています。");
            outputLength += (long)edit.Replacement.Length - edit.Length;
            if (outputLength > MaximumRectangleOutput) throw new InvalidOperationException("変更後の表が 67,108,864 文字を超えます。");
            text.Append(document.SourceText, sourceStart, edit.Start - sourceStart).Append(edit.Replacement);
            sourceStart = edit.Start + edit.Length;
        }
        return text.Append(document.SourceText, sourceStart, document.SourceText.Length - sourceStart).ToString();
    }

    // 書込み・再比較・Undo は範囲全体で一回にする。
    private async Task ApplyRectangleAsync(int side, string before, string after)
    {
        if (after == before) return;
        var scope = CaptureScope();
        await WriteAndRefreshAsync(side, after);
        _undo.Push(new(side, before, after, scope)); _redo.Clear(); TrimHistory();
    }

    internal async Task CopyRangeAsync()
    {
        var target = CaptureRectangle(write: false);
        var text = RectangleText(target, _cancellation());
        await Clipboard().WriteTextAsync(text);
        _status.Text = UiText.Say($"{target.Rows.Count:N0} 行 × {target.Range.Right - target.Range.Left + 1:N0} 列をコピーしました。");
    }

    internal Task CutRangeAsync() => ClearCellsAsync(cut: true);
    internal Task DeleteRangeAsync() => ClearCellsAsync(cut: false);

    private async Task ClearCellsAsync(bool cut)
    {
        var target = CaptureRectangle(write: true);
        var token = _cancellation(); var side = target.Range.Side; var document = target.Comparison.Documents[side];
        var values = EmptyValues(target);
        // 拒否される操作でクリップボードを置き換えないよう、変更後の原文を先に作る。
        var after = RectanglePlan(document, values, token);
        var clipboardText = cut ? RectangleText(target, token) : null;
        try
        {
            _applyingOperation = true;
            if (clipboardText is not null) await Clipboard().WriteTextAsync(clipboardText);
            EnsureRectangleUnchanged(target, true, token);
            await ApplyRectangleAsync(side, document.SourceText, after);
        }
        finally { _applyingOperation = false; }
        _status.Text = UiText.Say($"{values.Count:N0} セルを{(cut ? "切り取りました" : "削除しました")}。");
    }

    internal async Task PasteRangeAsync()
    {
        var target = CaptureRectangle(write: true);
        var token = _cancellation(); var side = target.Range.Side; var document = target.Comparison.Documents[side];
        var written = 0; var truncated = 0;
        try
        {
            _applyingOperation = true;
            var clipboardText = await Clipboard().ReadTextAsync();
            EnsureRectangleUnchanged(target, true, token);
            if (string.IsNullOrEmpty(clipboardText)) throw new InvalidOperationException("貼り付ける文字列がありません。");
            // 引用内改行の可否は書込み先の設定で判定する。
            var source = StructuredComparer.ParseTable(clipboardText, document.Syntax with { AllowNewlinesInQuotes = true }, token);
            var values = new List<CellValue>();
            var aligned = target.Rows[0].Aligned;
            foreach (var row in source.Rows)
            {
                token.ThrowIfCancellationRequested();
                while (aligned < Comparison.Rows.Count && Comparison.GetSourceRow(side, aligned) is null) aligned++;
                if (aligned >= Comparison.Rows.Count) { truncated += row.Cells.Count; continue; }
                var sourceRow = Comparison.GetSourceRow(side, aligned)!.Value;
                for (var index = 0; index < row.Cells.Count; index++)
                {
                    var column = target.Range.Left + index;
                    if (column >= Comparison.ColumnCount) { truncated++; continue; }
                    if (Comparison.GetCell(side, aligned, column) is null)
                        throw new InvalidOperationException($"元行 {sourceRow} / 列 {column + 1} に実セルがないため、貼り付けできません。");
                    values.Add(new(sourceRow, column + 1, row.Cells[index].Value));
                }
                aligned++;
            }
            written = values.Count;
            await ApplyRectangleAsync(side, document.SourceText, RectanglePlan(document, values, token));
        }
        finally { _applyingOperation = false; }
        _status.Text = UiText.Say($"{written:N0} セルへ貼り付けました。" + (truncated == 0 ? "" : $"表の端を超えた {truncated:N0} セルは切り捨てました。"));
    }
}
