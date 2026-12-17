using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Microsoft.Win32;

namespace DiffBeacon.App;

/// <summary>
/// ダイアログの共通の枠。高さ32のタイトルバー（見出しと×）、角丸の面、本文、右寄せの操作領域を持ち、背景はアクリルにする。
/// 透過が効かない環境では不透明の地色にする。色は <see cref="WinMergeColors"/> に従う。
/// ×は <see cref="Window.Close()"/> を呼ぶだけなので、戻り値と終了時の処理は標準のタイトルバーで閉じた場合と同じになる。
/// </summary>
internal static partial class DialogChrome
{
    internal const double ButtonMinWidth = 88;
    internal const double ConfirmButtonMinWidth = 100;

    /// <summary>本文と操作部品を組み終えた後、表示する前に一度だけ呼び、ウィンドウの内容を枠で囲む。</summary>
    /// <param name="largeText">メッセージを読ませるダイアログは本文を14にする。入力欄の多いダイアログは部品と同じ大きさのままにする。</param>
    internal static void Apply(Window window, Control body, Control? actions = null, double buttonMinWidth = ButtonMinWidth, bool largeText = false)
    {
        body.Margin = default;
        var bodyHost = new Decorator { Child = body, Margin = new Thickness(24, 22, 24, 20) };
        if (largeText) bodyHost.SetValue(TextElement.FontSizeProperty, 14);

        var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        panel.Children.Add(bodyHost);
        if (actions is not null)
        {
            actions.Margin = default;
            foreach (var button in actions.GetLogicalDescendants().OfType<Button>().Where(button => button is not ToggleButton))
            {
                button.Height = 34;
                button.MinWidth = Math.Max(button.MinWidth, buttonMinWidth);
                button.Padding = new Thickness(16, 0);
                button.CornerRadius = new CornerRadius(8);
                button.Margin = default;
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                button.VerticalContentAlignment = VerticalAlignment.Center;
            }
            var actionHost = new Border { Child = actions, Padding = new Thickness(24, 14) };
            Grid.SetRow(actionHost, 1);
            panel.Children.Add(actionHost);
        }

        var surface = new Border
        {
            Name = "DialogSurface", Child = panel, Margin = new Thickness(6, 0, 6, 6), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1), BorderBrush = WinMergeColors.FrameBorder, Background = WinMergeColors.Surface,
        };
        surface.SizeChanged += (_, _) => surface.Clip = new RectangleGeometry(new Rect(surface.Bounds.Size), 14, 14);
        Grid.SetRow(surface, 1);

        var chrome = new Grid { RowDefinitions = new RowDefinitions("32,*") };
        chrome.Children.Add(TitleBar(window));
        chrome.Children.Add(surface);

        window.Content = Background(window, chrome);
        window.WindowDecorations = WindowDecorations.BorderOnly;
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = 32;
    }

    private static Grid TitleBar(Window window)
    {
        var caption = new TextBlock
        {
            Name = "DialogCaption", Margin = new Thickness(16, 0, 10, 0), FontSize = 12.5, FontWeight = FontWeight.SemiBold,
            Foreground = WinMergeColors.FrameText, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
        };
        caption.Bind(TextBlock.TextProperty, window.GetObservable(Window.TitleProperty));
        var close = new Button
        {
            Name = "DialogClose", Width = 46, Height = 32, MinWidth = 0, MinHeight = 0, Padding = default, Margin = default,
            CornerRadius = default, Background = Brushes.Transparent, BorderThickness = default, Foreground = WinMergeColors.FrameText,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            IsTabStop = false, // 標準のタイトルバーと同じく、Tabの順序と初期フォーカスには入れない。
            Content = new PathIcon
            {
                Width = 10, Height = 10,
                Data = Geometry.Parse("M0,0 L1,0 L10,9 L10,10 L9,10 L0,1 Z M9,0 L10,0 L10,1 L1,10 L0,10 L0,9 Z"),
            },
        };
        close.Classes.Add("dialogClose");
        AutomationProperties.SetName(close, UiText.Phrase("Close"));
        close.Click += (_, _) => window.Close();
        Grid.SetColumn(close, 1);

        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Brushes.Transparent };
        bar.Styles.Add(new Style(selector => selector.OfType<Button>().Class("dialogClose").Class(":pointerover").Template().OfType<ContentPresenter>())
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C))),
                new Setter(ContentPresenter.ForegroundProperty, Brushes.White),
            },
        });
        bar.Children.Add(caption);
        bar.Children.Add(close);
        bar.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(window).Properties.IsLeftButtonPressed) window.BeginMoveDrag(args);
        };
        return bar;
    }

    /// <summary>アクリルと地色の膜の上へ枠を重ねる。</summary>
    private static Panel Background(Window window, Control chrome)
    {
        var material = new ExperimentalAcrylicMaterial { BackgroundSource = AcrylicBackgroundSource.Digger };
        var tint = material.Bind(ExperimentalAcrylicMaterial.TintColorProperty, WinMergeColors.FrameFace.GetObservable(SolidColorBrush.ColorProperty));
        window.Closed += (_, _) => tint.Dispose(); // 地色のブラシはアプリ全体で生き続けるため、購読を残さない。
        var acrylic = new ExperimentalAcrylicBorder { Material = material, IsHitTestVisible = false };
        var scrim = new Border { Background = WinMergeColors.FrameFace, Opacity = 0.5, IsHitTestVisible = false };
        var opaque = new Border { Name = "DialogOpaqueFallback", Background = WinMergeColors.FrameFace, IsHitTestVisible = false, IsVisible = false };

        window.TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur];
        window.Background = Brushes.Transparent;
        void Refresh()
        {
            var fallback = UseOpaqueBackground(window);
            opaque.IsVisible = fallback;
            acrylic.IsVisible = !fallback;
        }
        window.Opened += (_, _) => Refresh();
        window.Activated += (_, _) => Refresh();
        window.PropertyChanged += (_, args) =>
        {
            if (args.Property == TopLevel.ActualTransparencyLevelProperty) Refresh();
        };

        return new Panel { Children = { opaque, acrylic, scrim, chrome } };
    }

    // Windowsは透過効果OFFやリモートデスクトップでもAcrylicBlurを適用済みと報告するため、OS側の状態も見る。
    private static bool UseOpaqueBackground(Window window)
    {
        if (window.ActualTransparencyLevel != WindowTransparencyLevel.AcrylicBlur) return true;
        return OperatingSystem.IsWindows() && (GetSystemMetrics(0x1000 /* SM_REMOTESESSION */) != 0 || !TransparencyEnabled());
    }

    [SupportedOSPlatform("windows")]
    private static bool TransparencyEnabled()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1)
                is not int enabled || enabled != 0;
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return true; }
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
