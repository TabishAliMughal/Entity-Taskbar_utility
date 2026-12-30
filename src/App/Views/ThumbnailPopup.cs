using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EntityTaskbar.App.Interop;
using EntityTaskbar.App.Services;
using EntityTaskbar.Core;

namespace EntityTaskbar.App.Views;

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
    RECT _anchor, _bounds, _previous;
    IReadOnlyList<TrackedWindow> _windows = [];
    Action _refresh = () => { };
    Edge _edge;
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
        _windows = windows; _edge = edge; _previous = default;
        _refresh = () => ShowFor(_windows, _edge, button, monitor, cfg);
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
            var card = Card(w, cfg, new RECT { Left = x + (cw - tw) / 2, Top = y + Px(Head + Pad), Right = x + (cw + tw) / 2, Bottom = y + Px(Head + Pad) + th });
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

    /// <summary>Drops the previews of windows that have gone.</summary>
    public void Sync(IReadOnlyCollection<TrackedWindow> live)
    {
        if (!IsOpen) return;
        var left = _windows.Where(live.Contains).ToList();
        if (left.Count == _windows.Count) return;
        if (left.Count == 0) { Hide2(); return; }
        var old = _bounds;
        _windows = left;
        _refresh();
        // The pointer may still be where the closed card was.
        _previous = old;
    }

    Border Card(TrackedWindow w, BarConfig cfg, RECT picture)
    {
        var close = CloseButton(w.Title, () => WindowTracker.Close(w));
        close.Opacity = 0;
        var head = new DockPanel { Height = 22, Margin = new Thickness(Pad, 3, 4, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = w.Title, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var card = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Child = head };
        AutomationProperties.SetName(card, $"Preview of {w.Title}");
        card.MouseEnter += (_, _) =>
        {
            close.Opacity = 1;
            card.Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
            if (!cfg.Peek) return;
            _peekTarget = w;
            // Once one window is shown, moving to the next one switches at once.
            _peekTimer.Interval = TimeSpan.FromMilliseconds(_peekThumb != 0 ? 1 : Math.Max(1, cfg.PeekDelay));
            _peekTimer.Stop(); _peekTimer.Start();
        };
        card.MouseLeave += (_, _) => { close.Opacity = 0; card.Background = Brushes.Transparent; _peekTimer.Stop(); EndPeek(); };
        card.MouseLeftButtonUp += (_, _) =>
        {
            // From the preview's own picture, which is where the eye is.
            var from = new RECT { Left = _bounds.Left + picture.Left, Top = _bounds.Top + picture.Top, Right = _bounds.Left + picture.Right, Bottom = _bounds.Top + picture.Bottom };
            Hide2();
            if (!w.Active || w.Minimized) OpenAnimation.Activate(w, from);
        };
        card.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) WindowTracker.Close(w); };
        return card;
    }

    public static Button CloseButton(string title, Action close)
    {
        var b = new Button { Content = Glass.Symbol("\uE8BB", 9), Width = 22, Height = 22, Padding = new Thickness(0), Focusable = false, ToolTip = "Close" };
        AutomationProperties.SetName(b, $"Close {title}");
        b.Click += (_, e) => { e.Handled = true; close(); };
        // Or the card or menu item underneath would take the release as a click on itself.
        b.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return b;
    }

    /// <summary>Draws the window full size at the place it has (or would return to) on its monitor.</summary>
    public bool Peek(TrackedWindow w)
    {
        EndPeek();
        if (!OpenAnimation.RestoredRect(w.Hwnd, out var at)) return false;
        var monitor = Native.MonitorOf(Native.MonitorFromWindow(w.Hwnd, 2));
        _peek ??= PeekWindow();
        var dest = new WindowInteropHelper(_peek).Handle;
        // A window covering the whole screen counts as full screen, and the bar would hide from it.
        var area = monitor.work;
        if (area.Height >= monitor.bounds.Height) area.Bottom -= 1;
        // Above every ordinary window, below the bar and the previews: onto the topmost layer and straight off it.
        Native.SetWindowPos(dest, -1, area.Left, area.Top, area.Width, area.Height, 0x10 | 0x40);
        Native.SetWindowPos(dest, -2, 0, 0, 0, 0, 0x13);
        if (NativeEx.DwmRegisterThumbnail(dest, w.Hwnd, out _peekThumb) != 0) { _peekThumb = 0; EndPeek(); return false; }
        var props = new NativeEx.DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8, rcDestination = new RECT { Left = at.Left - area.Left, Top = at.Top - area.Top, Right = at.Right - area.Left, Bottom = at.Bottom - area.Top }, opacity = 255, fVisible = 1 };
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
        var inside = In(_anchor) || In(_bounds) || In(_previous) || In(new RECT { Left = Math.Min(_anchor.Left, _bounds.Right), Top = Math.Min(_anchor.Top, _bounds.Bottom), Right = Math.Max(_anchor.Right, _bounds.Left), Bottom = Math.Max(_anchor.Bottom, _bounds.Top) });
        if (In(_bounds)) _previous = default;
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
