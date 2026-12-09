using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DiffBeacon.App;

/// <summary>
/// アプリアイコン（青と橙のクリスタル）に由来する外枠・部品の配色。
/// 差分の意味色は <see cref="WinMergeColors"/> のまま据え置き、ここは見出し・タブ・選択・主操作だけに使う。
/// ガラス調は不透明な面の上の淡い縦グラデーションと 1px のハイライト線で表す（全 OS で同じ描画になるようぼかしは使わない）。
/// </summary>
internal static class CrystalTheme
{
    // 先に初期化する（下のフィールドの初期化が登録先として使うため）。
    private static readonly List<Action<bool>> Themed = [];

    // 色の出どころはアイコンの青（約 0,48,176）。ここでは外枠に使う明るい側だけを持つ。
    // ペイン見出し。フォーカス中は青のガラス、それ以外は淡い青灰。文字は黒のまま十分な対比になる明るさにする。
    internal static readonly IBrush HeaderActive = Vertical(Color.FromRgb(176, 214, 246), Color.FromRgb(118, 176, 230), Color.FromRgb(58, 100, 150), Color.FromRgb(40, 72, 114));
    internal static readonly IBrush HeaderInactive = Vertical(Color.FromRgb(222, 231, 242), Color.FromRgb(196, 208, 224), Color.FromRgb(64, 70, 80), Color.FromRgb(52, 58, 68));
    // 見出しの縁。上辺の白い光沢を、半透明の白い線で表す。
    internal static readonly IBrush HeaderEdgeActive = Solid(Color.FromArgb(200, 255, 255, 255), Color.FromArgb(70, 255, 255, 255));
    internal static readonly IBrush HeaderEdgeInactive = Solid(Color.FromArgb(150, 255, 255, 255), Color.FromArgb(40, 255, 255, 255));
    internal static readonly CornerRadius HeaderCorner = new(4);

    // 選択中のタブ。白い面に青の縁を引き、非選択との差を縁で出す。
    internal static readonly IBrush TabSelectedFace = Vertical(Colors.White, Color.FromRgb(238, 244, 252), Color.FromRgb(66, 68, 72), Color.FromRgb(54, 56, 60));
    internal static readonly IBrush TabSelectedEdge = Solid(Color.FromRgb(120, 160, 220), Color.FromRgb(90, 130, 190));

    // 詳細設定などの折りたたみ見出しの面。
    internal static readonly IBrush SectionFace = Vertical(Color.FromRgb(246, 249, 253), Color.FromRgb(232, 239, 248), Color.FromRgb(46, 50, 56), Color.FromRgb(38, 42, 48));
    internal static readonly IBrush SectionEdge = Solid(Color.FromRgb(196, 208, 224), Color.FromRgb(72, 80, 92));

    // 間隔の段階（4 を基準）。部品ごとの数値の直書きを減らすための共通値。
    internal const double Gap = 4, GapWide = 8;

    /// <summary>見出しのチップへ、フォーカス中か否かに応じたガラス調の面と縁を設定する。</summary>
    internal static void ApplyHeader(Border chip, bool active)
    {
        chip.Background = active ? HeaderActive : HeaderInactive;
        chip.BorderBrush = active ? HeaderEdgeActive : HeaderEdgeInactive;
        chip.BorderThickness = new Thickness(1);
        chip.CornerRadius = HeaderCorner;
    }

    /// <summary>画像比較などの「詳細」を畳む部品。普段は見出しだけを見せ、操作の数で画面を埋めない。</summary>
    internal static Expander Section(string header, Control content)
    {
        content.Margin = new Thickness(0, Gap, 0, 0);
        var section = new Expander
        {
            Header = header,
            IsExpanded = false,
            Content = content,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, Gap),
            Padding = new Thickness(GapWide, Gap),
            Background = SectionFace,
            BorderBrush = SectionEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
        };
        // Fluent の Expander は見出しの面を自分のリソースで塗るため、ダークでも同じ面になるようここで指定する。
        foreach (var key in new[] { "ExpanderHeaderBackground", "ExpanderHeaderBackgroundPointerOver", "ExpanderHeaderBackgroundPressed" })
            section.Resources[key] = SectionFace;
        section.Resources["ExpanderHeaderBorderBrush"] = SectionEdge;
        return section;
    }

    private static LinearGradientBrush Vertical(Color top, Color bottom, Color darkTop, Color darkBottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = [new GradientStop(top, 0), new GradientStop(bottom, 1)],
        };
        Themed.Add(dark => { brush.GradientStops[0].Color = dark ? darkTop : top; brush.GradientStops[1].Color = dark ? darkBottom : bottom; });
        return brush;
    }

    private static SolidColorBrush Solid(Color light, Color dark)
    {
        var brush = new SolidColorBrush(light);
        Themed.Add(isDark => brush.Color = isDark ? dark : light);
        return brush;
    }

    /// <summary>明暗に合わせて、この外枠・部品用の色をすべて差し替える（ブラシは可変なので表示中の画面にも反映される）。</summary>
    internal static void Apply(bool dark)
    {
        foreach (var apply in Themed) apply(dark);
    }
}
