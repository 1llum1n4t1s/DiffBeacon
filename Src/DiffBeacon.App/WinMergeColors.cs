using Avalonia.Media;

namespace DiffBeacon.App;

/// <summary>
/// 本家WinMergeの既定配色。値は旧ソースの Options::DiffColors::Init（Src/OptionsDiffColors.cpp）と
/// Options::DirColors（Src/OptionsDirColors.cpp）の既定値をそのまま写したもの。
/// 本家は文字色を黒に固定し、背景色だけで差分の種類を表す。
/// ダークテーマでは同じ色相のまま暗くした値に切り替え、文字色も明るくする。ブラシは可変で、<see cref="Apply"/> が色だけを差し替える
/// （ブラシの参照は変わらないので、既存の比較や保持はそのまま動く）。
/// </summary>
internal static class WinMergeColors
{
    // 先に初期化する（下のフィールドの初期化が Themed を通って登録するため）。
    private static readonly List<(SolidColorBrush Brush, Color Light, Color Dark)> Palette = [];

    // 差分ブロック（OPT_CLR_DIFF）と、片側に行が無い側（OPT_CLR_DIFF_DELETED）。
    internal static readonly SolidColorBrush Difference = Themed(239, 203, 5, 104, 88, 10);
    internal static readonly SolidColorBrush DifferenceDeleted = Themed(192, 192, 192, 62, 62, 62);
    // 選択中の差分ブロック（OPT_CLR_SELECTED_DIFF / _DELETED）。
    internal static readonly SolidColorBrush SelectedDifference = Themed(239, 119, 116, 128, 56, 54);
    internal static readonly SolidColorBrush SelectedDifferenceDeleted = Themed(240, 192, 192, 84, 52, 52);
    // 無視した差分（OPT_CLR_TRIVIAL_DIFF）。
    internal static readonly SolidColorBrush TrivialDifference = Themed(251, 242, 191, 70, 66, 40);
    // 行内差分（OPT_CLR_WORDDIFF / _DELETED）。
    internal static readonly SolidColorBrush WordDifference = Themed(241, 226, 173, 122, 106, 30);
    internal static readonly SolidColorBrush WordDifferenceDeleted = Themed(255, 170, 130, 130, 74, 48);
    // 移動ブロック（OPT_CLR_MOVEDBLOCK / _DELETED / 選択中）。
    internal static readonly SolidColorBrush MovedBlock = Themed(228, 155, 82, 130, 84, 36);
    internal static readonly SolidColorBrush MovedBlockDeleted = Themed(192, 192, 192, 62, 62, 62);
    internal static readonly SolidColorBrush SelectedMovedBlock = Themed(248, 112, 78, 142, 64, 40);
    internal static readonly SolidColorBrush SelectedMovedBlockDeleted = Themed(252, 181, 163, 96, 60, 50);
    // 本家の差分文字色（OPT_CLR_DIFF_TEXT）。テーマに関係なく黒で、黄色背景の上でも読める。
    internal static readonly SolidColorBrush DifferenceText = Themed(0, 0, 0, 230, 230, 230);
    // フォルダー比較の行色（OPT_CLR_DIRCMP_DIFF / _MISSING / _FILTERED）。
    internal static readonly SolidColorBrush FolderDifference = Themed(240, 222, 125, 84, 74, 30);
    internal static readonly SolidColorBrush FolderMissing = Themed(221, 221, 221, 52, 52, 52);
    internal static readonly SolidColorBrush FolderFiltered = Themed(250, 245, 215, 60, 58, 40);
    // 外枠（メニュー・ツールバー・ステータスバー）の地色。Windows のクラシックな 3D 面の色に合わせる。
    internal static readonly SolidColorBrush FrameFace = Themed(240, 240, 240, 43, 43, 43);
    internal static readonly SolidColorBrush FrameBorder = Themed(204, 204, 204, 70, 70, 70);
    internal static readonly SolidColorBrush FrameText = Themed(0, 0, 0, 230, 230, 230);
    // 一覧・エディターなど、内容を載せる面。明るい配色では本家どおり白。
    internal static readonly SolidColorBrush Surface = Themed(255, 255, 255, 30, 30, 30);
    // 一覧の選択色（淡い青）と、差分一覧の薄い選択色。行の状態色の上でも選択が分かるよう不透明にする。
    internal static readonly SolidColorBrush SelectionLow = Themed(204, 232, 255, 38, 79, 120);
    internal static readonly SolidColorBrush SelectionMedium = Themed(184, 220, 252, 44, 92, 140);
    internal static readonly SolidColorBrush SelectionHigh = Themed(164, 208, 250, 52, 104, 160);
    internal static readonly SolidColorBrush SelectionHover = Themed(229, 243, 255, 36, 60, 90);
    internal static readonly SolidColorBrush ListSelectionTint = Themed(0, 0, 0, 255, 255, 255, 40, 40);

    private static SolidColorBrush Themed(byte r, byte g, byte b, byte dr, byte dg, byte db, byte lightAlpha = 255, byte darkAlpha = 255)
    {
        var light = Color.FromArgb(lightAlpha, r, g, b);
        var brush = new SolidColorBrush(light);
        Palette.Add((brush, light, Color.FromArgb(darkAlpha, dr, dg, db)));
        return brush;
    }

    /// <summary>テーマに合わせて全ブラシの色を差し替える。UI スレッドから呼ぶ。</summary>
    internal static void Apply(bool dark)
    {
        foreach (var (brush, light, darkColor) in Palette) brush.Color = dark ? darkColor : light;
    }
}
