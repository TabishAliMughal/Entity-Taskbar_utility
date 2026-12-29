using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EntityVerticalTaskbar.App.Interop;
using EntityVerticalTaskbar.Core;
using Microsoft.Win32;

namespace EntityVerticalTaskbar.App.Services;

/// <summary>The Win32 and WPF half of the glass look; the rules are in <see cref="Core.Look"/>.</summary>
static class Glass
{
    /// <summary>For off-screen renders: any of "light", "dark", "glass", "opaque", "contrast", "still", "win10".</summary>
    public static string? Pretend { get; set; }

    // The registry value can be absent while effects are off, so ask Windows for the effective state.
    static readonly Windows.UI.ViewManagement.UISettings Ui = new();

    public static Look Look
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            bool On(string name) => k?.GetValue(name) is not 0;
            bool Has(string word) => Pretend?.Contains(word, StringComparison.Ordinal) == true;
            bool Light(string name) => Has("light") || (!Has("dark") && On(name));
            return new(Light("SystemUsesLightTheme"), Light("AppsUseLightTheme"), Has("glass") || (!Has("opaque") && Ui.AdvancedEffectsEnabled),
                Has("contrast") || SystemParameters.HighContrast, !Has("still") && SystemParameters.ClientAreaAnimation,
                Has("win10") ? 19045 : Environment.OSVersion.Version.Build);
        }
    }

    static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(Look.Motion ? ms : 0));
    public static Duration Fast => Ms(120);
    public static Duration Mid => Ms(220);

    public static void FadeIn(UIElement e) => e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Mid));

    public static void ExtendFrame(HwndSource src)
    {
        src.CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new NativeEx.MARGINS { L = -1, R = -1, T = -1, B = -1 };
        NativeEx.DwmExtendFrameIntoClientArea(src.Handle, ref m);
    }

    // The documented system backdrops turn solid on windows that never take focus, so bars and popups use the accent.
    public static void Acrylic(nint hwnd, uint rgb, byte alpha) =>
        Native.SetTint(hwnd, 4, ((uint)alpha << 24) | ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF));

    public static void Round(nint hwnd)
    {
        var round = 2;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
    }

    /// <summary>A small borderless window that never takes focus. Call from SourceInitialized.</summary>
    public static void Panel(Window w)
    {
        var look = Look;
        var src = HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)!; // FromVisual is still null under EnsureHandle
        var rgb = look.LightTaskbar ? 0xFFFFFFu : 0x171F35u;
        w.Foreground = look.HighContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(look.LightTaskbar ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xE8, 0xED, 0xF7));
        if (look.Glass)
        {
            w.Background = Brushes.Transparent;
            ExtendFrame(src);
            Acrylic(src.Handle, rgb, (byte)(look.LightTaskbar ? 0xB3 : 0xA8));
        }
        else w.Background = look.HighContrast ? SystemColors.WindowBrush : new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        Round(src.Handle);
    }

    public static Border Card(UIElement child)
    {
        var b = new Border { Child = child };
        Card(b);
        return b;
    }

    public static void Card(Border b)
    {
        b.CornerRadius = new CornerRadius(8); b.BorderThickness = new Thickness(1);
        b.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
    }

    public static void BarButton(Button b, Brush foreground, double zoom = 1.15, double speed = 1)
    {
        b.SetResourceReference(FrameworkElement.StyleProperty, "BarButton");
        b.Foreground = foreground;
        void Animate(double fill, double scale)
        {
            Duration time = Fast.TimeSpan / speed;
            if (b.Template?.FindName("hover", b) is UIElement h) h.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(fill, time));
            if (b.Template?.FindName("art", b) is UIElement { RenderTransform: ScaleTransform { IsFrozen: false } t })
            {
                // Animation effects off: highlight only, no zoom.
                if (!Look.Motion) scale = 1;
                // Long buttons (labels, clock) grow less, or they would leave the bar.
                else if (b.ActualWidth > b.ActualHeight * 1.6) scale = 1 + (scale - 1) / 4;
                var ease = new CubicEase();
                t.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, time) { EasingFunction = ease });
                t.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, time) { EasingFunction = ease });
            }
        }
        b.MouseEnter += (_, _) => Animate(0.09, zoom);
        b.MouseLeave += (_, _) => Animate(0, 1);
        b.PreviewMouseDown += (_, _) => Animate(0.06, zoom > 1 ? 0.95 : 1);
        b.PreviewMouseUp += (_, _) => Animate(0.09, zoom);
    }

    public static TextBlock Symbol(string glyph, double size = 16) =>
        new() { Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };

    /// <summary>Bars and the tray never hold focus, so their menu has to, or a click elsewhere would not close it.</summary>
    public static void TakeFocusWhenOpen(ContextMenu menu) =>
        menu.Opened += (_, _) => { if (PresentationSource.FromVisual(menu) is HwndSource s) Native.SetForegroundWindow(s.Handle); };
}
