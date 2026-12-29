using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using EntityVerticalTaskbar.App.Interop;
using EntityVerticalTaskbar.App.Services;
using EntityVerticalTaskbar.Core;

namespace EntityVerticalTaskbar.App.Views;

/// <summary>Live DWM thumbnail of a window in a small non-activating popup beside the hovered button.</summary>
public sealed class ThumbnailPopup : Window
{
    const int MaxW = 280, MaxH = 180;
    nint _thumb;
    readonly TextBlock _title = new() { FontSize = 12, Height = 18, Margin = new Thickness(10, 8, 10, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis };
    int _w, _h;
    public string? Status { get; private set; }
    public (int W, int H) SourceSize { get; private set; }

    public ThumbnailPopup()
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        Width = 1; Height = 1;
        Content = _title;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        Glass.Panel(this);
    }

    /// <summary>Shows the popup for a source window; pixels are DWM-composited and never read by this process.</summary>
    public bool ShowFor(nint source, Edge edge, RECT button, RECT monitor, string title, double size = 1)
    {
        Hide2();
        _title.Text = title;
        if (!IsLoaded && new WindowInteropHelper(this).EnsureHandle() == 0) return false;
        var dest = new WindowInteropHelper(this).Handle;
        var hr = NativeEx.DwmRegisterThumbnail(dest, source, out _thumb);
        if (hr != 0) { Status = $"register failed 0x{hr:X8}"; _thumb = 0; return false; }
        NativeEx.DwmQueryThumbnailSourceSize(_thumb, out var sz);
        SourceSize = (sz.cx, sz.cy);
        (_w, _h) = ThumbnailMath.Fit(sz.cx, sz.cy, (int)(MaxW * size), (int)(MaxH * size));
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        int pad = (int)(8 * scale), head = (int)(26 * scale);
        var (x, y) = ThumbnailMath.Place(edge, (button.Left, button.Top, button.Right, button.Bottom), (_w + 2 * pad, _h + 2 * pad + head), (monitor.Left, monitor.Top, monitor.Right, monitor.Bottom));
        Native.SetWindowPos(dest, -1, x, y, _w + 2 * pad, _h + 2 * pad + head, 0x10 | 0x40);
        var props = new NativeEx.DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8, rcDestination = new RECT { Left = pad, Top = pad + head, Right = pad + _w, Bottom = pad + head + _h }, opacity = 255, fVisible = 1 };
        NativeEx.DwmUpdateThumbnailProperties(_thumb, ref props);
        Status = "ok";
        return true;
    }

    public void Hide2()
    {
        if (_thumb != 0) { NativeEx.DwmUnregisterThumbnail(_thumb); _thumb = 0; }
        // Shown with SetWindowPos, so WPF's IsVisible stays false and Hide() would not reach it.
        var h = new WindowInteropHelper(this).Handle;
        if (h != 0) Native.ShowWindow(h, 0);
    }

    protected override void OnClosed(EventArgs e) { Hide2(); base.OnClosed(e); }
}
