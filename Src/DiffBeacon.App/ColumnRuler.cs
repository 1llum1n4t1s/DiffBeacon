using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Editing;

namespace DiffBeacon.App;

/// <summary>
/// 本家 Crystal Edit の上マージン。横スクロールに合わせて、10桁ごとに数字、5桁ごとに長い目盛りを描く。
/// 目盛りは本文の左端にそろえる。左ボタンで押してドラッグすると、全行の同じ列を矩形選択する（本家の列選択）。
/// </summary>
internal sealed class ColumnRuler : Control
{
    private readonly TextEditor _editor;
    private int? _anchor;
    private int _column;

    internal ColumnRuler(TextEditor editor)
    {
        _editor = editor;
        IsVisible = false;
        Height = 0;
        // 行番号の欄の幅が変わると本文の左端が動く。
        editor.TextArea.TextView.VisualLinesChanged += (_, _) => { if (IsVisible) InvalidateVisual(); };
    }

    /// <summary>表示の切替。隠すときは高さを 0 にして本文の位置を変えない。</summary>
    internal void SetShown(bool shown)
    {
        IsVisible = shown;
        Height = shown ? Math.Max(14, _editor.FontSize + 4) : 0;
        InvalidateVisual();
    }

    private double CharWidth => _editor.TextArea.TextView.WideSpaceWidth is var width and >= 1 ? width : 8;

    private double TextLeft => _editor.TextArea.TextView.TranslatePoint(default, this)?.X ?? 0;

    private int ColumnAt(double x) => Math.Max(0, (int)Math.Round((x - TextLeft + _editor.TextArea.TextView.ScrollOffset.X) / CharWidth));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _anchor = _column = ColumnAt(e.GetPosition(this).X);
        e.Pointer.Capture(this);
        _editor.TextArea.Focus();
        SelectColumns(_column, _column);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_anchor is not { } anchor) return;
        var column = ColumnAt(e.GetPosition(this).X);
        // 全行の選択の作り直しは重いので、列が変わったときだけ行う。
        if (column == _column) return;
        _column = column;
        SelectColumns(anchor, column);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_anchor is null) return;
        _anchor = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _anchor = null;
    }

    private void SelectColumns(int from, int to)
    {
        var area = _editor.TextArea;
        var document = _editor.Document;
        // 末尾の改行の後の空の行は含めない（入力で行が増えないように）。
        var last = document.LineCount;
        if (last > 1 && document.GetLineByNumber(last).TotalLength == 0) last--;
        var start = ComparisonPane.PositionAtX(area.TextView, 1, from * CharWidth);
        var end = ComparisonPane.PositionAtX(area.TextView, last, to * CharWidth);
        area.Selection = new RectangleSelection(area, start, end);
        area.Caret.Position = end;
    }

    public override void Render(DrawingContext context)
    {
        if (!IsVisible || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        context.FillRectangle(WinMergeColors.FrameFace, new Rect(Bounds.Size));
        var charWidth = CharWidth;
        var scroll = _editor.TextArea.TextView.ScrollOffset.X;
        var left = TextLeft;
        var first = (int)Math.Ceiling(scroll / charWidth);
        var height = Bounds.Height;
        var pen = new Pen(Brushes.DimGray, 1);
        var face = new Typeface(_editor.FontFamily);
        var fontSize = Math.Max(9, _editor.FontSize * 0.75);
        for (var column = first; ; column++)
        {
            var x = left + column * charWidth - scroll;
            if (x > Bounds.Width) break;
            var scale = column % 10 == 0 ? 0.6 : column % 5 == 0 ? 0.4 : 0.2;
            context.DrawLine(pen, new Point(x, height * (1 - scale)), new Point(x, height - 1));
            if (column % 10 == 0)
            {
                var label = new FormattedText(column.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, face, fontSize, WinMergeColors.FrameText);
                context.DrawText(label, new Point(x + 1, 0));
            }
        }
        context.DrawLine(pen, new Point(0, height - 1), new Point(Bounds.Width, height - 1));
    }
}
