using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EntityTaskbar.App.Interop;
using EntityTaskbar.App.Services;

namespace EntityTaskbar.App.Views;

/// <summary>
/// Opening from the bar. Windows lets only its own taskbar say where a window's minimise animation starts, so the bar
/// draws its own on top: the window's live picture grows from the icon, then the window is restored underneath.
/// </summary>
public static class OpenAnimation
{
    const int Grow = 220, Cover = 300;

    public static RECT ScreenRect(FrameworkElement e)
    {
        var dpi = VisualTreeHelper.GetDpi(e);
        var tl = e.PointToScreen(new Point(0, 0));
        return new RECT { Left = (int)tl.X, Top = (int)tl.Y, Right = (int)(tl.X + e.ActualWidth * dpi.DpiScaleX), Bottom = (int)(tl.Y + e.ActualHeight * dpi.DpiScaleY) };
    }

    /// <summary>Where the window is, or where it would return to when minimised.</summary>
    public static bool RestoredRect(nint h, out RECT at)
    {
        if (!Native.IsIconic(h)) return Native.GetWindowRect(h, out at);
        var monitor = Native.MonitorOf(Native.MonitorFromWindow(h, 2));
        var placement = new Native.WINDOWPLACEMENT { length = Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
        at = default;
        if (!Native.GetWindowPlacement(h, ref placement)) return false;
        if ((placement.flags & 2 /*WPF_RESTORETOMAXIMIZED*/) != 0) { at = monitor.work; return true; }
        // The saved rectangle is in work-area coordinates.
        at = placement.normal;
        var (dx, dy) = (monitor.work.Left - monitor.bounds.Left, monitor.work.Top - monitor.bounds.Top);
        at.Left += dx; at.Right += dx; at.Top += dy; at.Bottom += dy;
        return true;
    }

    /// <summary>Restores a minimised window out of <paramref name="from"/>; anything else is just activated.</summary>
    public static void Activate(TrackedWindow w, RECT from)
    {
        if (!w.Minimized || !Glass.Look.Motion || !RestoredRect(w.Hwnd, out var to)) { WindowTracker.Activate(w); return; }
        var area = Union(from, to);
        var overlay = Overlay(area);
        var dest = new WindowInteropHelper(overlay).Handle;
        if (NativeEx.DwmRegisterThumbnail(dest, w.Hwnd, out var thumb) != 0) { overlay.Close(); WindowTracker.Activate(w); return; }
        var clock = Stopwatch.StartNew();
        var restored = false;
        void Frame(object? sender, EventArgs e)
        {
            var k = Math.Min(1, clock.ElapsedMilliseconds / (double)Grow);
            var eased = 1 - Math.Pow(1 - k, 3);
            int Mix(int a, int b) => (int)Math.Round(a + (b - a) * eased);
            var props = new NativeEx.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = 0x1 | 0x4 | 0x8, fVisible = 1, opacity = (byte)(120 + 135 * eased),
                rcDestination = new RECT { Left = Mix(from.Left, to.Left) - area.Left, Top = Mix(from.Top, to.Top) - area.Top, Right = Mix(from.Right, to.Right) - area.Left, Bottom = Mix(from.Bottom, to.Bottom) - area.Top },
            };
            NativeEx.DwmUpdateThumbnailProperties(thumb, ref props);
            if (k < 1 || restored) return;
            restored = true;
            CompositionTarget.Rendering -= Frame;
            WindowTracker.Activate(w);
            // Stays on top while Windows plays its own restore underneath.
            After(Cover, () => { NativeEx.DwmUnregisterThumbnail(thumb); overlay.Close(); });
        }
        CompositionTarget.Rendering += Frame;
    }

    /// <summary>A launcher has no window yet: its icon swells out of the button and fades while the app starts.</summary>
    public static void Launch(ImageSource? icon, RECT from, RECT monitor)
    {
        if (icon is null || !Glass.Look.Motion) return;
        var size = Math.Max(from.Width, from.Height);
        var overlay = Overlay(new RECT { Left = from.Left - size, Top = from.Top - size, Right = from.Right + size, Bottom = from.Bottom + size });
        var scale = new ScaleTransform(0.8, 0.8);
        var image = new Image { Source = icon, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5), Margin = new Thickness(size / VisualTreeHelper.GetDpi(overlay).DpiScaleX) };
        overlay.Content = image;
        var time = TimeSpan.FromMilliseconds(450);
        var grow = new DoubleAnimation(0.8, 2.6, time) { EasingFunction = new CubicEase() };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        image.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, time));
        After(500, overlay.Close);
    }

    static RECT Union(RECT a, RECT b) => new() { Left = Math.Min(a.Left, b.Left), Top = Math.Min(a.Top, b.Top), Right = Math.Max(a.Right, b.Right), Bottom = Math.Max(a.Bottom, b.Bottom) };

    static Window Overlay(RECT at)
    {
        var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false, AllowsTransparency = true, Background = Brushes.Transparent, Width = 1, Height = 1 };
        var h = new WindowInteropHelper(w).EnsureHandle();
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20 /*click-through*/);
        w.Show();
        Native.SetWindowPos(h, -1, at.Left, at.Top, at.Width, at.Height, 0x10);
        return w;
    }

    static void After(int ms, Action a)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); a(); };
        t.Start();
    }
}
