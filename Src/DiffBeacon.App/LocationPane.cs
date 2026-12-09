using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DiffBeacon.Core;

namespace DiffBeacon.App;

/// <summary>
/// 本家WinMergeのロケーションペイン（Src/LocationView.cpp）に相当する、ファイル全体の差分の見取り図。
/// 左右の縦バーに差分ブロックを本家の差分色で描き、表示中の範囲を枠で示す。クリック・ドラッグした位置へ本文を移動する。
/// 描画は差分ブロック単位で行い、行数が多いファイルでも描画回数をブロック数に抑える。
/// </summary>
internal sealed class LocationPane : Control
{
    // 本家の描画定数（LocationView.cpp の Y_OFFSET / MAX_LINEPIX / INDICATOR_MIN_HEIGHT）。
    private const double YOffset = 5;
    private const double MaxLinePixels = 4;
    private const double IndicatorMinHeight = 2;
    private const double BarMargin = 4;
    private const double BarGap = 3;

    private static readonly IBrush BarBackground = WinMergeColors.Surface;
    private static readonly IPen BarOutline = new Pen(new SolidColorBrush(Color.FromRgb(160, 160, 160)), 1);
    private static readonly IBrush ViewportFill = new SolidColorBrush(Color.FromArgb(48, 64, 96, 224));
    private static readonly IPen ViewportOutline = new Pen(new SolidColorBrush(Color.FromRgb(64, 96, 224)), 1);

    private static readonly IPen MovedPen = new Pen(WinMergeColors.MovedBlock, 1);
    private static readonly IPen SelectedMovedPen = new Pen(WinMergeColors.SelectedMovedBlock, 1);

    private IReadOnlyList<DiffRow> _rows = [];
    private IReadOnlyList<DiffBlock> _blocks = [];
    private IReadOnlyList<MovedSpan> _moved = [];
    private int _currentBlock = -1;
    private double _viewportTop, _viewportHeight;
    private double _lastPointerY;

    /// <summary>本家のクリックでカーソルを移動。既定は移動する。</summary>
    internal bool MoveCursorOnClick { get; set; } = true;
    /// <summary>右クリックした位置。メニューの「行 N に移動」が使う。</summary>
    internal double LastPointerY => _lastPointerY;
    internal int MovedSpanCount => _moved.Count;

    public LocationPane()
    {
        Width = 36;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>クリック・ドラッグで指定された行（0始まりの整列行）。比較ペインが本文をその行へ移動する。</summary>
    internal event Action<int>? RowRequested;

    internal int RowCount => _rows.Count;
    internal int CurrentBlock => _currentBlock;
    internal (double Top, double Height) Viewport => (_viewportTop, _viewportHeight);

    internal void SetDiff(DiffResult? diff)
    {
        _rows = diff?.Rows ?? [];
        _blocks = diff?.Blocks ?? [];
        _moved = diff?.MovedSpans ?? [];
        _currentBlock = -1;
        InvalidateVisual();
    }

    internal void SetCurrentBlock(int block)
    {
        if (_currentBlock == block) return;
        _currentBlock = block;
        InvalidateVisual();
    }

    /// <summary>表示範囲を全体に対する割合（0〜1）で受け取る。</summary>
    internal void SetViewport(double top, double height)
    {
        top = double.IsFinite(top) ? Math.Clamp(top, 0, 1) : 0;
        height = double.IsFinite(height) ? Math.Clamp(height, 0, 1) : 1;
        if (Math.Abs(top - _viewportTop) < 1e-6 && Math.Abs(height - _viewportHeight) < 1e-6) return;
        _viewportTop = top; _viewportHeight = height;
        InvalidateVisual();
    }

    // 1行あたりの高さ。本家と同じく 4px を上限にし、短いファイルは上に詰めて描く。
    private double LinePixels => _rows.Count == 0 ? 0 : Math.Min(MaxLinePixels, Math.Max(0, Bounds.Height - 2 * YOffset) / _rows.Count);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width; var height = Bounds.Height;
        context.FillRectangle(WinMergeColors.FrameFace, new Rect(0, 0, width, height));
        var barWidth = Math.Max(4, (width - 2 * BarMargin - BarGap) / 2);
        var lineHeight = LinePixels;
        var barHeight = Math.Max(0, Math.Min(height - 2 * YOffset, _rows.Count * lineHeight));
        var bars = new[] { new Rect(BarMargin, YOffset, barWidth, barHeight), new Rect(BarMargin + barWidth + BarGap, YOffset, barWidth, barHeight) };
        foreach (var bar in bars) { context.FillRectangle(BarBackground, bar); context.DrawRectangle(BarOutline, bar); }
        foreach (var block in _blocks)
        {
            var top = YOffset + block.RowStart * lineHeight;
            var blockHeight = Math.Max(1, block.RowCount * lineHeight);
            var selected = block.Index == _currentBlock;
            for (var side = 0; side < 2; side++)
            {
                // 行のある側は差分色、行の無い側は削除色。選択中のブロックは本家の選択色にする。
                var hasLines = side == 0 ? block.LeftCount > 0 : block.RightCount > 0;
                var brush = hasLines
                    ? selected ? WinMergeColors.SelectedDifference : WinMergeColors.Difference
                    : selected ? WinMergeColors.SelectedDifferenceDeleted : WinMergeColors.DifferenceDeleted;
                context.FillRectangle(brush, new Rect(bars[side].X + 1, top, bars[side].Width - 2, blockHeight));
            }
        }
        DrawMoved(context, bars, lineHeight);
        if (_rows.Count == 0 || barHeight <= 0) return;
        var indicatorTop = YOffset + _viewportTop * barHeight;
        var indicatorHeight = Math.Max(IndicatorMinHeight, _viewportHeight * barHeight);
        var indicator = new Rect(1, indicatorTop, width - 2, Math.Min(indicatorHeight, YOffset + barHeight - indicatorTop + 1));
        context.FillRectangle(ViewportFill, indicator);
        context.DrawRectangle(ViewportOutline, indicator);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _lastPointerY = e.GetPosition(this).Y;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || !MoveCursorOnClick) return;
        e.Pointer.Capture(this);
        RequestRowAt(_lastPointerY);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _lastPointerY = e.GetPosition(this).Y;
        if (ReferenceEquals(e.Pointer.Captured, this) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && MoveCursorOnClick)
            RequestRowAt(_lastPointerY);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
    }

    /// <summary>移動行を移動色で塗り、左右の位置を曲線で結ぶ。</summary>
    private void DrawMoved(DrawingContext context, Rect[] bars, double lineHeight)
    {
        if (_moved.Count == 0 || lineHeight <= 0) return;
        foreach (var span in _moved)
        {
            var left = RowOfLine(span.LeftLine, true);
            var right = RowOfLine(span.RightLine, false);
            if (left < 0 || right < 0) continue;
            var selected = BlockOf(left) == _currentBlock || BlockOf(right) == _currentBlock;
            var brush = selected ? WinMergeColors.SelectedMovedBlock : WinMergeColors.MovedBlock;
            var pen = selected ? SelectedMovedPen : MovedPen;
            var leftTop = YOffset + left * lineHeight;
            var rightTop = YOffset + right * lineHeight;
            var height = Math.Max(1, span.Count * lineHeight);
            context.FillRectangle(brush, new Rect(bars[0].X + 1, leftTop, bars[0].Width - 2, height));
            context.FillRectangle(brush, new Rect(bars[1].X + 1, rightTop, bars[1].Width - 2, height));
            var start = new Point(bars[0].Right, leftTop + height / 2);
            var end = new Point(bars[1].Left, rightTop + height / 2);
            var middle = (start.X + end.X) / 2;
            var geometry = new StreamGeometry();
            using (var figure = geometry.Open())
            {
                figure.BeginFigure(start, false);
                figure.CubicBezierTo(new(middle, start.Y), new(middle, end.Y), end);
            }
            context.DrawGeometry(null, pen, geometry);
        }
    }

    /// <summary>1始まりの行番号が載っている整列行。</summary>
    private int RowOfLine(int line, bool left)
    {
        for (var index = 0; index < _rows.Count; index++)
            if ((left ? _rows[index].LeftLineNumber : _rows[index].RightLineNumber) == line) return index;
        return -1;
    }

    /// <summary>整列行を含む差分ブロック。無ければ -1。</summary>
    private int BlockOf(int row)
    {
        foreach (var block in _blocks)
            if (row >= block.RowStart && row < block.RowStart + block.RowCount) return block.Index;
        return -1;
    }

    /// <summary>ペイン内の Y 座標を整列行へ変換する。自己検証からも同じ変換で操作を再現する。</summary>
    internal int RowAt(double y)
    {
        var lineHeight = LinePixels;
        if (_rows.Count == 0 || lineHeight <= 0) return -1;
        return Math.Clamp((int)((y - YOffset) / lineHeight), 0, _rows.Count - 1);
    }

    internal void RequestRowAt(double y)
    {
        var row = RowAt(y);
        if (row >= 0) RowRequested?.Invoke(row);
    }
}
