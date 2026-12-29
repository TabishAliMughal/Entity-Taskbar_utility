using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EntityVerticalTaskbar.App.Interop;
using EntityVerticalTaskbar.App.Services;
using EntityVerticalTaskbar.Core;

namespace EntityVerticalTaskbar.App.Views;

/// <summary>
/// Live previews of one app's windows beside its button. Resting on a preview shows that window full size where it
/// lives, drawn by DWM in an overlay: the window itself is never moved, so there is nothing to put back.
/// Pixels are composited by DWM and never read by this process.
/// </summary>
public sealed class ThumbnailPopup : Window
{
    const int MaxW = 240, MaxH = 150, Pad = 8, Head = 24;
    readonly List<nint> _thumbs = [];
    readonly Canvas _cards = new();
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer _peekTimer = new();
    Window? _peek;
    nint _peekThumb;
    RECT _anchor, _bounds;
    TrackedWindow? _peekTarget;
    int _outside;

    public string? Status { get; private set; }
    public (int W, int H) SourceSize { get; private set; }
    public bool IsOpen { get; private set; }

    public ThumbnailPopup()
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false; Focusable = false;
        Width = 1; Height = 1;
        Content = _cards;
        _watch.Tick += (_, _) => Watch();
        _peekTimer.Tick += (_, _) => { _peekTimer.Stop(); if (_peekTarget is not null) Peek(_peekTarget); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(h)!.AddHook((nint _, int msg, nint _, nint _, ref bool handled) =>
        {
            if (msg != Native.WM_MOUSEACTIVATE) return 0;
            handled = true; return 3; // MA_NOACTIVATE: clicks arrive, focus stays
        });
        Glass.Panel(this);
    }

    public bool ShowFor(IReadOnlyList<TrackedWindow> windows, Edge edge, RECT button, RECT monitor, BarConfig cfg)
    {
        Hide2();
        var dest = new WindowInteropHelper(this).EnsureHandle();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int Px(double v) => (int)Math.Round(v * scale);
        var found = new List<(TrackedWindow Window, nint Thumb, (int, int) Size)>();
        foreach (var w in windows)
        {
            var hr = NativeEx.DwmRegisterThumbnail(dest, w.Hwnd, out var thumb);
            if (hr != 0) { Status = $"register failed 0x{hr:X8}"; continue; }
            _thumbs.Add(thumb);
            NativeEx.DwmQueryThumbnailSourceSize(thumb, out var sz);
            SourceSize = (sz.cx, sz.cy);
            found.Add((w, thumb, (sz.cx, sz.cy)));
        }
        if (found.Count == 0) return false;
        var stacked = edge is Edge.Left or Edge.Right;
        var size = cfg.PreviewSize / 100.0;
        var sizes = PreviewLayout.Fit(found.Select(f => f.Size).ToList(), Px(MaxW * size), Px(MaxH * size), stacked,
            Px(stacked ? Head + 2 * Pad : 2 * Pad), stacked ? monitor.Height : monitor.Width);
        int x = 0, y = 0, width = 0, height = 0;
        _cards.Children.Clear();
        for (var i = 0; i < found.Count; i++)
        {
            var (w, thumb, _) = found[i];
            var (tw, th) = sizes[i];
            int cw = Math.Max(tw, Px(120)) + Px(2 * Pad), ch = th + Px(Head + 2 * Pad);
            var card = Card(w, cfg);
            card.Width = cw / scale; card.Height = ch / scale;
            Canvas.SetLeft(card, x / scale); Canvas.SetTop(card, y / scale);
            _cards.Children.Add(card);
            var left = x + (cw - tw) / 2;
            var props = new NativeEx.DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8, rcDestination = new RECT { Left = left, Top = y + Px(Head + Pad), Right = left + tw, Bottom = y + Px(Head + Pad) + th }, opacity = 255, fVisible = 1 };
            NativeEx.DwmUpdateThumbnailProperties(thumb, ref props);
            width = Math.Max(width, x + cw); height = Math.Max(height, y + ch);
            if (stacked) y += ch; else x += cw;
        }
        var (px, py) = ThumbnailMath.Place(edge, (button.Left, button.Top, button.Right, button.Bottom), (width, height), (monitor.Left, monitor.Top, monitor.Right, monitor.Bottom));
        // Shown through WPF first, or it never renders the titles nor takes the mouse.
        Show();
        Native.SetWindowPos(dest, -1, px, py, width, height, 0x10 | 0x40);
        _anchor = button; _bounds = new RECT { Left = px, Top = py, Right = px + width, Bottom = py + height };
        _outside = 0; _watch.Start();
        Status = "ok"; IsOpen = true;
        return true;
    }

    Border Card(TrackedWindow w, BarConfig cfg)
    {
        var card = new Border
        {
            Background = Brushes.Transparent, CornerRadius = new CornerRadius(8),
            Child = new TextBlock { Text = w.Title, FontSize = 12, Margin = new Thickness(Pad, 6, Pad, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        AutomationProperties.SetName(card, $"Preview of {w.Title}");
        card.MouseEnter += (_, _) =>
        {
            card.Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
            if (!cfg.Peek) return;
            _peekTarget = w;
            // Once one window is shown, moving to the next one switches at once.
            _peekTimer.Interval = TimeSpan.FromMilliseconds(_peekThumb != 0 ? 1 : Math.Max(1, cfg.PeekDelay));
            _peekTimer.Stop(); _peekTimer.Start();
        };
        card.MouseLeave += (_, _) => { card.Background = Brushes.Transparent; _peekTimer.Stop(); EndPeek(); };
        card.MouseLeftButtonUp += (_, _) =>
        {
            Hide2();
            if (!w.Active || w.Minimized) WindowTracker.Activate(w);
        };
        card.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && cfg.MiddleClose) { Hide2(); WindowTracker.Close(w); } };
        return card;
    }

    /// <summary>Draws the window full size at the place it has (or would return to) on its monitor.</summary>
    public bool Peek(TrackedWindow w)
    {
        EndPeek();
        var monitor = Native.MonitorOf(Native.MonitorFromWindow(w.Hwnd, 2));
        var placement = new Native.WINDOWPLACEMENT { length = Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
        RECT at;
        if (!Native.IsIconic(w.Hwnd)) Native.GetWindowRect(w.Hwnd, out at);
        else if (!Native.GetWindowPlacement(w.Hwnd, ref placement)) return false;
        else if ((placement.flags & 2 /*WPF_RESTORETOMAXIMIZED*/) != 0) at = monitor.work;
        else
        {
            // The saved rectangle is in work-area coordinates.
            at = placement.normal;
            var (dx, dy) = (monitor.work.Left - monitor.bounds.Left, monitor.work.Top - monitor.bounds.Top);
            at.Left += dx; at.Right += dx; at.Top += dy; at.Bottom += dy;
        }
        _peek ??= PeekWindow();
        var dest = new WindowInteropHelper(_peek).Handle;
        var b = monitor.bounds;
        Native.SetWindowPos(dest, new WindowInteropHelper(this).Handle, b.Left, b.Top, b.Width, b.Height, 0x10 | 0x40);
        if (NativeEx.DwmRegisterThumbnail(dest, w.Hwnd, out _peekThumb) != 0) { _peekThumb = 0; EndPeek(); return false; }
        var props = new NativeEx.DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8, rcDestination = new RECT { Left = at.Left - b.Left, Top = at.Top - b.Top, Right = at.Right - b.Left, Bottom = at.Bottom - b.Top }, opacity = 255, fVisible = 1 };
        NativeEx.DwmUpdateThumbnailProperties(_peekThumb, ref props);
        return true;
    }

    static Window PeekWindow()
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false,
            AllowsTransparency = true, Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), Width = 1, Height = 1,
        };
        var h = new WindowInteropHelper(w).EnsureHandle();
        // Click-through, so it never gets between the pointer and anything.
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20);
        w.Show();
        return w;
    }

    void EndPeek()
    {
        if (_peekThumb != 0) { NativeEx.DwmUnregisterThumbnail(_peekThumb); _peekThumb = 0; }
        if (_peek is not null) Native.ShowWindow(new WindowInteropHelper(_peek).Handle, 0);
    }

    // Stays while the pointer is on the button, the previews or the strip between them.
    void Watch()
    {
        var p = System.Windows.Forms.Control.MousePosition;
        var inside = In(_anchor) || In(_bounds) || In(new RECT { Left = Math.Min(_anchor.Left, _bounds.Right), Top = Math.Min(_anchor.Top, _bounds.Bottom), Right = Math.Max(_anchor.Right, _bounds.Left), Bottom = Math.Max(_anchor.Bottom, _bounds.Top) });
        _outside = inside ? 0 : _outside + 1;
        if (_outside >= 3) Hide2();
        bool In(RECT r) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    public void Hide2()
    {
        _watch.Stop(); _peekTimer.Stop(); EndPeek();
        foreach (var t in _thumbs) NativeEx.DwmUnregisterThumbnail(t);
        _thumbs.Clear();
        if (IsVisible) Hide();
        IsOpen = false;
    }

    protected override void OnClosed(EventArgs e) { Hide2(); _peek?.Close(); _peek = null; base.OnClosed(e); }
}
