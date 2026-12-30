using System.Windows.Automation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EntityTaskbar.App.Interop;
using EntityTaskbar.App.Services;
using EntityTaskbar.Core;

namespace EntityTaskbar.App.Views;

/// <summary>A custom taskbar: an appbar registered with SHAppBarMessage on one monitor edge.</summary>
public sealed class AppBarWindow : Window
{
    readonly MonitorInfo _mon;
    readonly BarConfig _cfg;
    readonly WindowTracker _tracker;
    readonly IReadOnlyList<MonitorInfo> _all;
    readonly uint _callback = (uint)Native.RegisterWindowMessage("EntityVT.AppBar");
    readonly Panel _buttons;
    readonly Border _root = new();
    readonly Look _look = Glass.Look;
    readonly BarTheme _theme;
    readonly SolidColorBrush _fg = new(), _line = new();
    readonly TextBlock _clock = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 };
    readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    HwndSource? _src;
    readonly ThumbnailPopup _pop = new();
    readonly DispatcherTimer _hoverTimer = new();
    readonly HashSet<nint> _seen = [];
    readonly Dictionary<string, ImageSource?> _pinIcons = new(StringComparer.OrdinalIgnoreCase);
    List<BarSlot> _slots = [];
    readonly HideDelayer _delayer = new();
    readonly TextBlock _status = new() { FontSize = 11, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    long _netBytes = -1;
    readonly List<Border> _islands = [];
    readonly TextBlock _netGlyph = Glass.Symbol("\uE701", 15), _volGlyph = Glass.Symbol("\uE767", 15), _batGlyph = Glass.Symbol("\uE850", 15);
    Button? _statusButton;
    Border? _appIsland;
    readonly List<Window> _plates = [];
    string _plateKey = "";
    Point? _pointer;
    int _hotkeyCount;
    bool _registered, _autoHide, _hidden, _fullscreen;
    RECT _shown;
    int _menus;
    int? _dragThickness;

    public Action<int>? ThicknessChosen { get; init; }
    public Action? SettingsRequested { get; init; }
    public Action? PauseRequested { get; init; }
    public Action? ExitRequested { get; init; }

    public Edge Edge => _cfg.Edge;
    public RECT Reserved => _shown;

    public AppBarWindow(MonitorInfo mon, BarConfig cfg, WindowTracker tracker, IReadOnlyList<MonitorInfo> all)
    {
        _mon = mon; _cfg = cfg; _tracker = tracker; _all = all;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        ShowActivated = false; Focusable = false;
        // High contrast keeps the plain theme whatever was picked.
        _theme = BarTheme.Get(_look.HighContrast ? 0 : cfg.Theme);
        Resources.MergedDictionaries.Add(_theme.Look);
        var solid = !FloatsByWindow;
        // Islands need real gaps (click-through), so the window itself draws no backdrop.
        AllowsTransparency = solid || cfg.Islands;
        Background = Brushes.Transparent;
        Title = "Entity Taskbar bar";
        UseLayoutRounding = true; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        AutomationProperties.SetName(this, $"Taskbar on {mon.Name}");

        _buttons = new StackPanel { Orientation = cfg.Vertical ? Orientation.Vertical : Orientation.Horizontal };
        Content = _root;
        SetForeground(false);
        _clock.Foreground = _fg;
        _status.Foreground = _fg;
        BuildContent();
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, cfg.PreviewDelay));
        _hoverTimer.Tick += (_, _) => ShowHover();
        if (cfg.Follow > 0 && _look.Motion)
        {
            _root.MouseMove += (_, e) => { _pointer = e.GetPosition(_buttons); Magnify(false); };
            _root.MouseLeave += (_, _) => { _pointer = null; Magnify(true); };
        }
        _root.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && !OnButton(e.OriginalSource as DependencyObject)) DoubleClick(); };
        _tracker.Changed += Rebuild;
        Loaded += (_, _) => { Rebuild(); Glass.FadeIn(_root); };
    }

    void BuildContent()
    {
        var vertical = _cfg.Vertical;
        _root.Background = Fill(false);
        var floating = _cfg.Margin > 0;
        // DWM draws one radius (8) on the glass window itself, so the content follows it.
        _root.CornerRadius = new CornerRadius(FloatsByWindow && _cfg.Corner > 0 ? 8 : _cfg.Corner);
        // A glass edge all round when it floats; docked flush, a hairline on the desktop side.
        _root.BorderBrush = _look.HighContrast ? _fg : _line;
        _root.BorderThickness = floating || _look.HighContrast ? new Thickness(1) : _cfg.Edge switch
        {
            Edge.Left => new Thickness(0, 0, 1, 0),
            Edge.Right => new Thickness(1, 0, 0, 0),
            Edge.Top => new Thickness(0, 0, 0, 1),
            _ => new Thickness(0, 1, 0, 0),
        };
        var dock = new DockPanel { LastChildFill = true, Margin = vertical ? new Thickness(0, 4, 0, 4) : new Thickness(4, 0, 4, 0) };
        var logo = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0H8.5V8.5H0Z M9.5,0H18V8.5H9.5Z M0,9.5H8.5V18H0Z M9.5,9.5H18V18H9.5Z"), Fill = Accent };
        var start = Tile(logo, "Start");
        start.ToolTip = "Start";
        start.Click += (_, _) => Key(0x5B);
        var end = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
        DockPanel.SetDock(end, vertical ? Dock.Bottom : Dock.Right);
        if (_cfg.ShowDesktop)
        {
            // The thin strip at the far end, as on the Windows taskbar.
            var mark = new Border { Width = vertical ? 16 : 1, Height = vertical ? 1 : 16, Background = _fg, Opacity = 0.35 };
            var sd = Tile(mark, "Show desktop");
            if (vertical) sd.Height = 12; else sd.Width = 12;
            sd.ToolTip = "Show desktop";
            sd.Click += (_, _) => { Key(0x5B, 0x44); };
            end.Children.Add(sd);
        }
        if (_cfg.Clock || _cfg.Date)
        {
            _clock.TextAlignment = vertical ? TextAlignment.Center : TextAlignment.Right;
            if (vertical) _clock.FontSize = 11; else _clock.Margin = new Thickness(10, 0, 10, 0);
            var cb = Tile(_clock, "Clock", vertical ? Math.Max(_cfg.Thickness - 6, 20) : double.NaN);
            cb.ToolTip = "Calendar and notifications";
            cb.Click += (_, _) => Key(0x5B, 0x4E);
            cb.MouseWheel += (_, e) => { if (_cfg.WheelVolume) { Key(e.Delta > 0 ? (byte)0xAF : (byte)0xAE); e.Handled = true; } };
            end.Children.Insert(0, cb);
            if (_cfg.Seconds) _clockTimer.Interval = TimeSpan.FromSeconds(1);
            UpdateClock(); _clockTimer.Tick += (_, _) => UpdateClock(); _clockTimer.Start();
        }
        if (_cfg.StatusIcons)
        {
            var icons = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
            foreach (var (g, on) in new[] { (_netGlyph, _cfg.NetIcon), (_volGlyph, _cfg.VolIcon), (_batGlyph, _cfg.BatIcon) })
            {
                if (!on) continue;
                g.Foreground = _fg; g.Margin = vertical ? new Thickness(0, 3, 0, 3) : new Thickness(5, 0, 5, 0);
                icons.Children.Add(g);
            }
            _statusButton = Tile(icons, "Network, volume and battery", vertical ? Math.Max(_cfg.Thickness - 8, 20) : double.NaN);
            if (vertical) _statusButton.Height = double.NaN; else _statusButton.Width = double.NaN;
            _statusButton.MinWidth = Cell * 0.7;
            _statusButton.Padding = new Thickness(0, 2, 0, 2);
            _statusButton.Click += (_, _) => Key(0x5B, 0x41);
            end.Children.Insert(0, _statusButton);
        }
        var at = 0;
        void Extra(bool on, string glyph, string name, Action click)
        {
            if (!on) return;
            var symbol = Glass.Symbol(glyph, Math.Min(18, Cell * 0.5));
            symbol.Foreground = _fg;
            var t = Tile(symbol, name);
            t.ToolTip = name;
            t.Click += (_, _) => click();
            end.Children.Insert(at++, t);
        }
        Extra(_cfg.Search, "\uE721", "Search", () => Key(0x5B, 0x53));
        Extra(_cfg.TaskManager, "\uE9D9", "Task Manager", () => Key(0x11, 0x10, 0x1B));
        Extra(_cfg.Downloads, "\uE896", "Downloads", () => Launch("explorer.exe", "shell:Downloads"));
        Extra(_cfg.RecycleBin, "\uE74D", "Recycle Bin", () => Launch("explorer.exe", "shell:RecycleBinFolder"));
        Extra(_cfg.QuickSettings, "\uE9E9", "Quick settings", () => Key(0x5B, 0x41));
        Extra(_cfg.Notifications, "\uEA8F", "Notifications", () => Key(0x5B, 0x4E));
        if (_cfg.Battery || _cfg.Network || _cfg.StatusIcons)
        {
            _status.Margin = vertical ? new Thickness(0, 4, 0, 4) : new Thickness(6, 0, 6, 0);
            if (_cfg.Battery || _cfg.Network) end.Children.Insert(at, _status);
            UpdateStatus(); _statusTimer.Tick += (_, _) => UpdateStatus(); _statusTimer.Start();
        }
        if (_cfg.Islands)
        {
            Islands(start, end);
            return;
        }
        dock.Children.Add(end);
        FrameworkElement tasks = _buttons;
        var align = _cfg.Alignment;
        if (align == 1)
        {
            var group = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
            if (_cfg.Start) group.Children.Add(start);
            group.Children.Add(_buttons);
            Center(group, vertical); dock.Children.Add(group);
        }
        else
        {
            if (_cfg.Start) { DockPanel.SetDock(start, vertical ? Dock.Top : Dock.Left); dock.Children.Add(start); }
            if (align == 2) Center(tasks, vertical); else tasks.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(tasks);
        }
        var grid = new Grid();
        grid.Children.Add(dock); grid.Children.Add(Grip());
        if (_theme.Pill) dock.Margin = vertical ? new Thickness(0, 14, 0, 14) : new Thickness(14, 0, 14, 0);
        Finish(grid);
        Dress(_root);
    }

    // The theme's layers go behind the content: depth, then the light on the surface, inside its rim.
    void Dress(Border panel)
    {
        if (_look.HighContrast) return;
        var child = panel.Child;
        panel.Child = null;
        // The padding moves inwards, or the layers would draw a second, smaller shape inside it.
        var content = new Border { Child = child, Padding = panel.Padding };
        panel.Padding = new Thickness(0);
        var layers = new Grid();
        var surfaces = new List<Border> { panel };
        foreach (var brush in new[] { _theme.Depth, _theme.Sheen })
        {
            if (brush is null) continue;
            var layer = new Border { Background = brush, IsHitTestVisible = false, CornerRadius = panel.CornerRadius };
            surfaces.Add(layer); layers.Children.Add(layer);
        }
        layers.Children.Add(content);
        panel.Child = layers;
        if (_theme.Rim is { } rim) { panel.BorderBrush = rim; panel.BorderThickness = new Thickness(_theme.RimThickness); }
        if (_theme.Pill)
            panel.SizeChanged += (_, e) =>
            {
                var radius = Math.Min(e.NewSize.Width, e.NewSize.Height) / 2;
                // The layers sit inside the rim, so their curve is that much tighter.
                foreach (var s in surfaces) s.CornerRadius = new CornerRadius(s == panel ? radius : Math.Max(0, radius - panel.BorderThickness.Left));
            };
    }

    void Finish(Grid content)
    {
        _root.Child = content;
        _root.ContextMenu = BarMenu();
        MouseWheel += (_, e) => { if (_cfg.Scroll) CycleWindows(e.Delta < 0 ? 1 : -1); };
    }

    // Start, apps and tray as separate panels; the desktop shows between them.
    void Islands(Button start, StackPanel end)
    {
        var vertical = _cfg.Vertical;
        _root.Background = null; _root.BorderThickness = new Thickness(0);
        Border Island(UIElement child)
        {
            var b = new Border
            {
                Child = child, CornerRadius = _root.CornerRadius, BorderThickness = new Thickness(1), BorderBrush = _look.HighContrast ? _fg : _line,
                Background = IslandFill(false), Padding = vertical ? new Thickness(0, 3, 0, 3) : new Thickness(3, 0, 3, 0),
            };
            if (_theme.Pill) b.Padding = vertical ? new Thickness(0, 10, 0, 10) : new Thickness(10, 0, 10, 0);
            Dress(b);
            _islands.Add(b);
            return b;
        }
        var dock = new DockPanel { LastChildFill = true };
        var near = vertical ? Dock.Top : Dock.Left;
        if (_cfg.Start)
        {
            var s = Island(start);
            s.Margin = vertical ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(s, near); dock.Children.Add(s);
        }
        if (end.Children.Count > 0)
        {
            var t = Island(end);
            t.Margin = vertical ? new Thickness(0, 8, 0, 0) : new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(t, vertical ? Dock.Bottom : Dock.Right); dock.Children.Add(t);
        }
        _appIsland = Island(_buttons);
        if (_cfg.Alignment == 0) { if (vertical) _appIsland.VerticalAlignment = VerticalAlignment.Top; else _appIsland.HorizontalAlignment = HorizontalAlignment.Left; }
        else Center(_appIsland, vertical);
        dock.Children.Add(_appIsland);
        var grid = new Grid();
        grid.Children.Add(dock); grid.Children.Add(Grip());
        Finish(grid);
        if (FloatsByWindow) _root.LayoutUpdated += (_, _) => PlacePlates();
    }

    // Blur cannot be cut out of one window, so each island gets its own glass window directly under the bar.
    void PlacePlates()
    {
        if (_src is null) return;
        var shown = IsVisibleNative && !(_hidden && _autoHide);
        Native.GetWindowRect(_src.Handle, out var bar);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var rects = _islands.Select(i =>
        {
            if (!shown || !i.IsVisible || i.ActualWidth <= 0 || i.ActualHeight <= 0) return default;
            var o = i.TranslatePoint(default, _root);
            return new RECT { Left = bar.Left + (int)Math.Round(o.X * scale), Top = bar.Top + (int)Math.Round(o.Y * scale), Right = bar.Left + (int)Math.Round((o.X + i.ActualWidth) * scale), Bottom = bar.Top + (int)Math.Round((o.Y + i.ActualHeight) * scale) };
        }).ToList();
        var key = string.Join(";", rects.Select(r => $"{r.Left},{r.Top},{r.Right},{r.Bottom}"));
        if (key == _plateKey) return;
        _plateKey = key;
        while (_plates.Count < rects.Count) _plates.Add(Plate());
        for (var n = 0; n < rects.Count; n++)
        {
            var h = new WindowInteropHelper(_plates[n]).Handle;
            if (rects[n].Width <= 0) Native.ShowWindow(h, 0);
            else Native.SetWindowPos(h, _src.Handle, rects[n].Left, rects[n].Top, rects[n].Width, rects[n].Height, 0x10 | 0x40);
        }
    }

    bool IsVisibleNative => !_fullscreen;

    Window Plate()
    {
        var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false, Width = 1, Height = 1 };
        w.SourceInitialized += (_, _) =>
        {
            var src = (HwndSource)PresentationSource.FromVisual(w) ?? HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)!;
            Native.SetWindowLongPtr(src.Handle, Native.GWL_EXSTYLE, Native.GetWindowLongPtr(src.Handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            w.Background = Brushes.Transparent;
            Glass.ExtendFrame(src);
            Glass.Acrylic(src.Handle, _look.BarColour(_cfg), _look.BarAlpha(_cfg));
            if (_cfg.Corner > 0) Glass.Round(src.Handle);
        };
        new WindowInteropHelper(w).EnsureHandle();
        return w;
    }

    void UpdateStatusIcons()
    {
        var up = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
        var wifi = up.Any(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211);
        _netGlyph.Text = up.Count == 0 ? "\uEB55" : wifi ? "\uE701" : "\uE839";
        var names = new List<string> { up.Count == 0 ? "No network" : wifi ? "Wi-Fi connected" : "Network connected" };
        var volume = Audio.Volume();
        _volGlyph.Text = volume is not { Muted: false } v ? "\uE74F" : v.Level <= 0 ? "\uE992" : v.Level < 0.34f ? "\uE993" : v.Level < 0.67f ? "\uE994" : "\uE995";
        names.Add(volume is not { } a ? "no sound output" : a.Muted ? "muted" : $"volume {a.Level:P0}");
        var power = System.Windows.Forms.SystemInformation.PowerStatus;
        var battery = !power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) && power.BatteryLifePercent <= 1;
        _batGlyph.Visibility = battery && _cfg.BatIcon ? Visibility.Visible : Visibility.Collapsed;
        if (battery)
        {
            var charging = power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            var level = (int)(power.BatteryLifePercent * 10);
            _batGlyph.Text = ((char)(charging ? (level >= 9 ? 0xE83E : 0xE85A + level) : level >= 10 ? 0xE83F : 0xE850 + level)).ToString();
            names.Add($"battery {power.BatteryLifePercent:P0}{(charging ? " charging" : "")}");
        }
        _statusButton!.ToolTip = string.Join(", ", names);
    }

    ContextMenu NewMenu()
    {
        var menu = new ContextMenu();
        // The bar never takes focus, so the menu has to, or a click elsewhere would not close it.
        menu.Opened += (_, _) => _menus++;
        Glass.TakeFocusWhenOpen(menu);
        menu.Closed += (_, _) => _menus--;
        return menu;
    }

    static MenuItem Item(string header, Action click, string? glyph = null)
    {
        var i = new MenuItem { Header = header, Icon = glyph is null ? null : Glass.Symbol(glyph) };
        i.Click += (_, _) => click();
        return i;
    }

    ContextMenu BarMenu()
    {
        var menu = NewMenu();
        var size = new MenuItem { Header = _cfg.Vertical ? "Width" : "Height" };
        foreach (var px in new[] { 40, 48, 64, 80, 96, 128, 160 })
        {
            var i = Item($"{px} px", () => Later(() => ThicknessChosen?.Invoke(px)));
            i.IsChecked = px == _cfg.Thickness;
            size.Items.Add(i);
        }
        menu.Items.Add(size);
        menu.Items.Add(Item("Taskbar settings", () => SettingsRequested?.Invoke(), "\uE713"));
        menu.Items.Add(Item("Task Manager", () => Key(0x11, 0x10, 0x1B), "\uE9D9"));
        menu.Items.Add(Item("Show desktop", () => Key(0x5B, 0x44), "\uE7F4"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Pause (restore Windows taskbar)", () => Later(() => PauseRequested?.Invoke()), "\uE769"));
        menu.Items.Add(Item("Exit", () => Later(() => ExitRequested?.Invoke()), "\uE7E8"));
        return menu;
    }

    // These actions close this window, so they run after the menu's own click handling.
    void Later(Action a) => Dispatcher.BeginInvoke(a);

    Thumb Grip()
    {
        var area = new FrameworkElementFactory(typeof(Border));
        area.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var grip = new Thumb { Template = new ControlTemplate(typeof(Thumb)) { VisualTree = area }, Cursor = _cfg.Vertical ? Cursors.SizeWE : Cursors.SizeNS };
        AutomationProperties.SetName(grip, _cfg.Vertical ? "Drag to change width" : "Drag to change height");
        if (_cfg.Vertical) { grip.Width = 5; grip.HorizontalAlignment = _cfg.Edge == Edge.Left ? HorizontalAlignment.Right : HorizontalAlignment.Left; }
        else { grip.Height = 5; grip.VerticalAlignment = _cfg.Edge == Edge.Top ? VerticalAlignment.Bottom : VerticalAlignment.Top; }
        grip.DragDelta += (_, _) =>
        {
            var p = System.Windows.Forms.Control.MousePosition;
            _dragThickness = BarSize.FromPointer(_cfg.Edge, (_shown.Left, _shown.Top, _shown.Right, _shown.Bottom), (p.X, p.Y), _mon.Scale, _cfg.Margin);
            Place(Sized(_shown, Pixels(_dragThickness.Value)));
        };
        grip.DragCompleted += (_, _) =>
        {
            var t = _dragThickness; _dragThickness = null;
            if (t is int v && v != _cfg.Thickness) Later(() => ThicknessChosen?.Invoke(v));
        };
        return grip;
    }

    static void Center(FrameworkElement e, bool vertical)
    {
        if (vertical) e.VerticalAlignment = VerticalAlignment.Center; else e.HorizontalAlignment = HorizontalAlignment.Center;
    }

    Color FillColour(bool maximised)
    {
        if (_look.HighContrast) return SystemColors.WindowColor;
        var max = maximised && _cfg.UseMaxColour;
        var argb = max ? _cfg.MaxColour : _look.BarColour(_cfg);
        var a = max && Backdrop is 2 or 3 ? (byte)(0xCC * _cfg.Opacity / 100) : _look.BarAlpha(_cfg);
        // A theme without blur thins its own fill, unless Windows asks for solid surfaces.
        if (!_theme.Blur) a = _look.Glass ? (byte)(255 * _theme.Alpha * _cfg.Opacity / 100) : (byte)255;
        return Color.FromArgb(a, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    // A fully clear pixel of a layered window passes clicks to the glass underneath, so keep a trace of alpha.
    Brush IslandFill(bool maximised) => Fill(maximised) is var f && f == Brushes.Transparent ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : f;

    Brush Fill(bool maximised)
    {
        // Behind DWM glass the window draws nothing, except the maximised-window colour.
        if (Backdrop is 2 or 3 && !(maximised && _cfg.UseMaxColour)) return Brushes.Transparent;
        var b = new SolidColorBrush(FillColour(maximised)); b.Freeze(); return b;
    }

    // One shared brush, so every label and hover highlight follows the surface behind it.
    void SetForeground(bool maximised)
    {
        var c = FillColour(maximised);
        // Mica ignores the colour and follows the app theme.
        var light = Backdrop == 2 ? _look.LightApps : Look.IsLight((uint)((c.R << 16) | (c.G << 8) | c.B));
        _fg.Color = _look.HighContrast ? SystemColors.WindowTextColor : light ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xE8, 0xED, 0xF7);
        // The border token: a light rim on dark glass, a near-white one on light glass.
        _line.Color = Color.FromArgb(light ? (byte)0xBF : (byte)0x2E, 255, 255, 255);
    }

    bool FloatsByWindow => Backdrop is 2 or 3;

    int Backdrop => _theme.Blur ? _look.Backdrop(_cfg) : 0;

    double Speed => _cfg.AnimSpeed / 100.0 * _theme.Speed;

    Brush Accent => _look.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(_fg.Color.R > 128 ? SystemColors.AccentColorLight2 : SystemColors.AccentColorDark1);

    double Cell => Math.Max(Math.Min(_cfg.IconSize + 14, _cfg.Thickness - 8), 16);

    Button Tile(object content, string name, double? width = null)
    {
        var gap = _cfg.Spacing / 2.0;
        var b = new Button { Content = content, Width = width ?? Cell, Height = Cell, Focusable = false, Margin = _cfg.Vertical ? new Thickness(0, gap, 0, gap) : new Thickness(gap, 0, gap, 0) };
        Glass.BarButton(b, _fg, 1, Speed);
        AutomationProperties.SetName(b, name);
        return b;
    }

    // Icon (and label) with the running-window pill on the screen-edge side.
    Grid Art(ImageSource? icon, string? label, double pill, Brush? colour)
    {
        var image = new Image { Source = icon, Width = Math.Min(_cfg.IconSize, Cell), Height = Math.Min(_cfg.IconSize, Cell) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(image);
        if (label is not null) row.Children.Add(new TextBlock { Text = label, FontSize = _cfg.LabelSize, MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = _fg, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var g = new Grid { Height = Cell, MinWidth = Cell };
        if (label is null) g.Width = Cell; else row.Margin = new Thickness(10, 0, 10, 0);
        g.Children.Add(row);
        if (colour is not null)
            g.Children.Add(new Border
            {
                Background = colour, CornerRadius = new CornerRadius(1.5),
                Width = _cfg.Vertical ? 3 : pill, Height = _cfg.Vertical ? pill : 3,
                HorizontalAlignment = _cfg.Edge switch { Edge.Left => HorizontalAlignment.Left, Edge.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center },
                VerticalAlignment = _cfg.Edge switch { Edge.Top => VerticalAlignment.Top, Edge.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Center },
            });
        return g;
    }

    void UpdateClock()
    {
        var now = DateTime.Now;
        // A narrow vertical bar has no room for seconds beside the minutes, so they get their own line.
        var time = !_cfg.Clock ? null : !_cfg.Vertical ? now.ToString(_cfg.Seconds ? "T" : "t") : now.ToString("HH:mm") + (_cfg.Seconds ? "\n" + now.ToString(":ss") : "");
        var date = !_cfg.Date ? null : now.ToString(_cfg.Vertical ? "d/M" : "d");
        _clock.Text = string.Join("\n", new[] { time, date }.OfType<string>());
    }

    void UpdateStatus()
    {
        if (_cfg.StatusIcons) UpdateStatusIcons();
        var lines = new List<string>();
        if (_cfg.Battery)
        {
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            if (!power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) && power.BatteryLifePercent <= 1)
                lines.Add($"{power.BatteryLifePercent:P0}{(power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "+" : "")}");
        }
        if (_cfg.Network)
        {
            var total = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPStatistics()).Sum(s => s.BytesReceived + s.BytesSent);
            lines.Add(NetSpeed.Format(_netBytes < 0 ? 0 : Math.Max(0, total - _netBytes) / 2));
            _netBytes = total;
        }
        _status.Text = string.Join("\n", lines);
        System.Windows.Automation.AutomationProperties.SetName(_status, "Status " + string.Join(", ", lines));
    }

    IEnumerable<TrackedWindow> Mine => _tracker.Windows.Where(w => _cfg.AllWindows || w.Monitor == _mon.Handle);

    void Rebuild()
    {
        var mine = Mine.ToList();
        var maximised = _tracker.Windows.Any(w => w.Monitor == _mon.Handle && !w.Minimized && Native.IsZoomed(w.Hwnd));
        if (_cfg.Islands) foreach (var i in _islands) i.Background = IslandFill(maximised);
        else _root.Background = Fill(maximised);
        SetForeground(maximised);
        var entries = PinnedLayout.Merge(_cfg.PinnedPaths, mine.Select(w => new RunningApp(w.Hwnd, w.ExePath)).ToList());
        _slots = Grouping.Combine(entries, id => Grouping.KeyFor(mine.First(x => x.Hwnd == (nint)id).ExePath), _cfg.Group);
        _buttons.Children.Clear();
        var pinned = false;
        foreach (var s in _slots)
        {
            if (_cfg.Divider && pinned && s.PinnedPath is null)
                _buttons.Children.Add(new Border { Background = _fg, Opacity = 0.3, Width = _cfg.Vertical ? 20 : 1, Height = _cfg.Vertical ? 1 : 20, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            pinned = s.PinnedPath is not null;
            var windows = s.Windows.Select(id => mine.First(x => x.Hwnd == (nint)id)).ToList();
            _buttons.Children.Add(new Grid { Children = { windows.Count > 0 ? MakeButton(windows) : MakeLauncher(s.PinnedPath!) } });
        }
        _pop.Sync(_tracker.Windows);
        _seen.Clear(); foreach (var w in mine) _seen.Add(w.Hwnd);
        if (_pointer is not null) { _buttons.UpdateLayout(); Magnify(false); }
        if (_appIsland is not null) _appIsland.Visibility = _buttons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    ImageSource? PinIcon(string path)
    {
        if (_pinIcons.TryGetValue(path, out var c)) return c;
        ImageSource? src = null;
        try
        {
            using var ic = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ic is not null) { var bs = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); bs.Freeze(); src = bs; }
        }
        catch (Exception e) when (e is ArgumentException or IOException) { }
        return _pinIcons[path] = src;
    }

    Button MakeLauncher(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var b = Tile(Art(PinIcon(path), null, 0, null), $"Launch {name}");
        b.ToolTip = $"Launch {name}";
        b.Click += (_, _) =>
        {
            OpenAnimation.Launch(PinIcon(path), OpenAnimation.ScreenRect(b), _mon.Bounds);
            if (_look.Motion) Bounce(b);
            Launch(path);
        };
        return b;
    }

    static void Launch(string path, string arguments = "")
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, arguments) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { }
    }

    Button MakeButton(IReadOnlyList<TrackedWindow> windows)
    {
        var w = windows.FirstOrDefault(x => x.Active) ?? windows[0];
        var count = windows.Count;
        var active = w.Active;
        var label = _cfg.Labels && !_cfg.Vertical ? w.Title : null;
        var mark = active ? Accent : new SolidColorBrush(Color.FromArgb((byte)(windows.All(x => x.Minimized) ? 0x50 : 0x90), _fg.Color.R, _fg.Color.G, _fg.Color.B));
        var art = Art(w.Icon, label, active ? 16 : count > 1 ? 12 : 6, mark);
        if (count > 1) art.Children.Add(Badge(count));
        var titles = string.Join("\n", windows.Select(x => x.Title));
        var b = Tile(art, count > 1 ? $"{AppName(w)}, {count} windows" : w.Title, label is null ? Cell : double.NaN);
        // With previews on, the preview carries the titles.
        b.ToolTip = _cfg.Thumbnails ? null : count > 1 ? titles : w.Title;
        b.Tag = windows;
        if (windows.Any(x => x.Flashing))
        {
            b.Background = _look.HighContrast ? SystemColors.HighlightBrush : Brushes.DarkOrange;
            if (_cfg.Attention && _look.Motion) Bounce(b);
        }
        else if (active)
        {
            b.Background = new SolidColorBrush(Color.FromArgb(0x1C, _fg.Color.R, _fg.Color.G, _fg.Color.B));
            b.BorderBrush = _line; b.BorderThickness = new Thickness(1);
        }
        b.Click += (_, _) =>
        {
            _hoverTimer.Stop(); _pop.Hide2();
            if (count > 1) Pick(windows, OpenAnimation.ScreenRect(b));
            else if (!w.Active || w.Minimized) OpenAnimation.Activate(w, OpenAnimation.ScreenRect(b));
            else WindowTracker.Activate(w);
        };
        b.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && _cfg.MiddleClose) WindowTracker.Close(w); };
        var menu = NewMenu();
        if (count > 1)
        {
            foreach (var x in windows) menu.Items.Add(WindowItem(x, menu, default));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item($"Close all {count} windows", () => { foreach (var x in windows) WindowTracker.Close(x); }, "\uE8BB"));
        }
        else
        {
            menu.Items.Add(Item("Restore / activate", () => WindowTracker.Activate(w), "\uE923"));
            menu.Items.Add(Item("Close window", () => WindowTracker.Close(w), "\uE8BB"));
        }
        if (_cfg.MoveButtons)
            foreach (var m in _all.Where(m => m.Handle != _mon.Handle))
            {
                var mv = new MenuItem { Header = $"Move to {m.Name.TrimStart('\\', '.')}" };
                mv.Click += (_, _) => { foreach (var x in windows) MoveTo(x, m); };
                menu.Items.Add(mv);
            }
        b.ContextMenu = menu;
        // A running timer is left alone: buttons are replaced whenever a title changes, which re-enters them.
        b.MouseEnter += (_, _) => { if (_cfg.Thumbnails) _hoverTimer.Start(); };
        if (_cfg.IconAnim && windows.All(x => !_seen.Contains(x.Hwnd))) Animate(b);
        return b;
    }

    static string AppName(TrackedWindow w) => w.ExePath is null ? w.Title : Path.GetFileNameWithoutExtension(w.ExePath);

    Border Badge(int count) => new()
    {
        Background = _look.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(SystemColors.AccentColorDark1),
        CornerRadius = new CornerRadius(7), MinWidth = 14, Height = 14, Padding = new Thickness(3, 0, 3, 0),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        Child = new TextBlock { Text = count.ToString(), FontSize = 9, Foreground = _look.HighContrast ? SystemColors.HighlightTextBrush : Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    MenuItem WindowItem(TrackedWindow w, ContextMenu menu, RECT from)
    {
        // A header given as text would read "_" as an access key.
        var row = new DockPanel();
        var item = new MenuItem { Header = row, Icon = new Image { Source = w.Icon, Width = 16, Height = 16 }, IsChecked = w.Active };
        System.Windows.Automation.AutomationProperties.SetName(item, w.Title);
        void CloseOne()
        {
            WindowTracker.Close(w);
            menu.Items.Remove(item);
            if (!menu.Items.OfType<MenuItem>().Any()) menu.IsOpen = false;
        }
        var close = ThumbnailPopup.CloseButton(w.Title, CloseOne);
        close.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        row.Children.Add(new TextBlock { Text = w.Title, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        item.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Delete) { e.Handled = true; CloseOne(); } };
        item.Click += (_, _) =>
        {
            if (w.Active && !w.Minimized) return;
            if (from.Width > 0) OpenAnimation.Activate(w, from); else WindowTracker.Activate(w);
        };
        return item;
    }

    ContextMenu Pick(IReadOnlyList<TrackedWindow> windows, RECT from)
    {
        var menu = NewMenu();
        foreach (var w in windows) menu.Items.Add(WindowItem(w, menu, from));
        // At the pointer, not against the button: the bar replaces its buttons whenever a title changes.
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
        return menu;
    }

    void Bounce(FrameworkElement b)
    {
        var t = new TranslateTransform();
        b.RenderTransform = t;
        var away = _cfg.Edge is Edge.Left or Edge.Top ? 6 : -6;
        var hop = new DoubleAnimation(0, away, TimeSpan.FromMilliseconds(220 / Speed)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(3), EasingFunction = new SineEase() };
        t.BeginAnimation(_cfg.Vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty, hop);
    }

    void Animate(FrameworkElement b)
    {
        var slide = _cfg.Edge switch { Edge.Bottom => (0.0, 14.0), Edge.Top => (0.0, -14.0), Edge.Left => (-14.0, 0.0), _ => (14.0, 0.0) };
        var t = new TranslateTransform(slide.Item1, slide.Item2);
        b.RenderTransform = t; b.Opacity = 0;
        Duration d = Glass.Mid.TimeSpan * (1 / Speed);
        b.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slide.Item1, 0, d) { EasingFunction = new CubicEase() });
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slide.Item2, 0, d) { EasingFunction = new CubicEase() });
    }

    IEnumerable<Button> Buttons => _buttons.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Button>());

    void ShowHover()
    {
        _hoverTimer.Stop();
        var button = Buttons.FirstOrDefault(b => b.IsMouseOver && b.Tag is IReadOnlyList<TrackedWindow>);
        if (button is null) return;
        var r = OpenAnimation.ScreenRect(button);
        // Measured from the bar, so the preview floats clear of it.
        Native.GetWindowRect(_src!.Handle, out var bar);
        if (_cfg.Vertical) { r.Left = bar.Left; r.Right = bar.Right; } else { r.Top = bar.Top; r.Bottom = bar.Bottom; }
        _pop.ShowFor((IReadOnlyList<TrackedWindow>)button.Tag, _cfg.Edge, r, _mon.Bounds, _cfg);
    }

    void Magnify(bool settle)
    {
        var hosts = _buttons.Children.OfType<Grid>().ToList();
        if (hosts.Count == 0) return;
        var vertical = _cfg.Vertical;
        var items = hosts.Select(h =>
        {
            var at = VisualTreeHelper.GetOffset(h);
            return vertical ? (at.Y, h.ActualHeight) : (at.X, h.ActualWidth);
        }).ToList();
        // Never larger than the bar is thick, or the window would clip the icon.
        var max = Math.Max(1, Math.Min(_cfg.Follow / 100.0, (_cfg.Thickness - 4.0) / Math.Min(_cfg.IconSize, Cell)));
        var result = _pointer is { } p ? Magnifier.Apply(items, vertical ? p.Y : p.X, max, Cell * 2.5) : items.Select(_ => (Scale: 1.0, Shift: 0.0)).ToArray();
        // The island stretches with its icons. Margin makes the room; the counter-move keeps the icons where they rest.
        if (_appIsland is not null)
        {
            var total = items.Select((x, n) => x.Item2 * (result[n].Scale - 1)).Sum();
            // How far the first icon reaches back past where it rests.
            var near = Math.Max(0, items[0].Item2 * (result[0].Scale - 1) / 2 - result[0].Shift);
            var centred = _cfg.Alignment != 0;
            _buttons.Margin = vertical ? new Thickness(0, near, 0, Math.Max(0, total - near)) : new Thickness(near, 0, Math.Max(0, total - near), 0);
            var back = centred ? total / 2 - near : -near;
            _appIsland.RenderTransform = vertical ? new TranslateTransform(0, back) : new TranslateTransform(back, 0);
        }
        for (var i = 0; i < hosts.Count; i++)
        {
            if (hosts[i].RenderTransform is not TransformGroup group)
            {
                hosts[i].RenderTransformOrigin = new Point(0.5, 0.5);
                hosts[i].RenderTransform = group = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
            }
            var (scale, shift) = result[i];
            var time = TimeSpan.FromMilliseconds(settle ? 160 : 60);
            group.Children[0].BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, time));
            group.Children[0].BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, time));
            group.Children[1].BeginAnimation(vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty, new DoubleAnimation(shift, time));
        }
    }

    void ActivateSlot(int index)
    {
        if (index >= _slots.Count) return;
        var s = _slots[index];
        if (s.Windows.Count == 0) { Launch(s.PinnedPath!); return; }
        var active = _tracker.Windows.FirstOrDefault(x => x.Active);
        var id = Grouping.Next(s.Windows, active is null ? null : (long)active.Hwnd);
        var w = _tracker.Windows.FirstOrDefault(x => x.Hwnd == (nint)id);
        if (w is not null) WindowTracker.Activate(w);
    }

    void RegisterHotkeys(nint h)
    {
        if (!_cfg.Hotkeys) return;
        for (var d = 1; d <= 9; d++) if (NativeEx.RegisterHotKey(h, 100 + d, 0x1 | 0x2 | 0x4000, (uint)(0x30 + d))) _hotkeyCount++;
    }

    static bool OnButton(DependencyObject? o)
    {
        for (; o is not null; o = o is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o)) if (o is System.Windows.Controls.Primitives.ButtonBase) return true;
        return false;
    }

    void DoubleClick()
    {
        switch (_cfg.DoubleClick)
        {
            case DoubleClickAction.ShowDesktop: Key(0x5B, 0x44); break;
            case DoubleClickAction.TaskManager: Key(0x11, 0x10, 0x1B); break;
            case DoubleClickAction.Start: Key(0x5B); break;
        }
    }

    /// <summary>Smoke-test probe: reports what each optional feature did on this bar.</summary>
    public IEnumerable<string> SelfTest()
    {
        yield return $"hotkeys={_hotkeyCount}/9 (enabled={_cfg.Hotkeys})";
        yield return $"buttons={_slots.Count} windows={_slots.Sum(s => s.Windows.Count)} combined={_slots.Count(s => s.Windows.Count > 1)} status='{_status.Text.ReplaceLineEndings(" ")}'";
        yield return $"pinned slots={_slots.Count(s => s.PinnedPath is not null)} icons={_cfg.PinnedPaths.Count(p => PinIcon(p) is not null)}/{_cfg.PinnedPaths.Count}";
        yield return $"doubleclick={_cfg.DoubleClick} iconAnim={_cfg.IconAnim}";
        Native.GetWindowRect(_src!.Handle, out var wr);
        yield return $"thickness={_cfg.Thickness} window={wr.Width}x{wr.Height} scale={_mon.Scale}";
        _root.ContextMenu!.PlacementTarget = _root; _root.ContextMenu.IsOpen = true;
        yield return $"menu={(_root.ContextMenu.IsOpen ? "opens" : "closed")} items={_root.ContextMenu.Items.Count}";
        _root.ContextMenu.IsOpen = false;
        var w = Mine.FirstOrDefault();
        if (!_cfg.Thumbnails || w is null) { yield return "thumbnail=skipped"; yield break; }
        var ok = _pop.ShowFor([w], _cfg.Edge, _shown, _mon.Bounds, _cfg);
        yield return $"thumbnail={(ok ? "ok" : _pop.Status)} source={_pop.SourceSize.W}x{_pop.SourceSize.H} peek={_pop.Peek(w)}";
        _pop.Hide2();
    }

    /// <summary>Smoke-test probe: opens the window list of the first combined button and leaves it open.</summary>
    public string PickerTest()
    {
        var group = Buttons.FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b).EndsWith(" windows", StringComparison.Ordinal));
        if (group is null) return "picker=no combined button";
        var slot = _slots.First(s => s.Windows.Count > 1);
        var picker = Pick(slot.Windows.Select(id => _tracker.Windows.First(x => x.Hwnd == (nint)id)).ToList(), default);
        // Closed again shortly: an open menu would swallow the pointer for anything tried after it.
        var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        close.Tick += (_, _) => { close.Stop(); picker.IsOpen = false; };
        close.Start();
        return $"picker={(picker.IsOpen ? "opens" : "closed")} items={picker.Items.Count}";
    }

    static void MoveTo(TrackedWindow w, MonitorInfo m)
    {
        if (Native.IsZoomed(w.Hwnd)) Native.ShowWindowAsync(w.Hwnd, 9);
        Native.GetWindowRect(w.Hwnd, out var r);
        Native.SetWindowPos(w.Hwnd, 0, m.Work.Left + 40, m.Work.Top + 40, Math.Min(r.Width, m.Work.Width - 80), Math.Min(r.Height, m.Work.Height - 80), 0x4014);
    }

    void CycleWindows(int dir)
    {
        var l = Mine.ToList(); if (l.Count == 0) return;
        var i = l.FindIndex(w => w.Active);
        WindowTracker.Activate(l[((i < 0 ? 0 : i) + dir + l.Count) % l.Count]);
    }

    static void Key(params byte[] keys)
    {
        foreach (var k in keys) { Native.keybd_event(k, 0, 0, 0); Thread.Sleep(30); }
        foreach (var k in keys.Reverse()) Native.keybd_event(k, 0, 2, 0);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _src = (HwndSource)PresentationSource.FromVisual(this)!;
        var h = _src.Handle;
        var ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        _src.AddHook(Hook);
        ApplyBackdrop(h);
        Register(h);
        RegisterHotkeys(h);
    }

    void ApplyBackdrop(nint h)
    {
        if (_cfg.Islands) return;
        var backdrop = Backdrop;
        if (backdrop is 2 or 3)
        {
            Glass.ExtendFrame(_src!);
            if (backdrop == 2 && _look.Build >= 22621) { var v = 2; Native.DwmSetWindowAttribute(h, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref v, 4); }
            else Glass.Acrylic(h, _look.BarColour(_cfg), _look.BarAlpha(_cfg));
        }
        if (_cfg.Corner > 0 && !_theme.Pill) Glass.Round(h);
    }

    APPBARDATA Data(nint h) => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = h, uCallbackMessage = _callback, uEdge = (uint)_cfg.Edge };

    void Register(nint h)
    {
        var abd = Data(h);
        Native.SHAppBarMessage(Native.ABM_NEW, ref abd);
        _registered = true;
        if (_cfg.AutoHide)
        {
            abd.rc = _mon.Bounds; abd.lParam = 1;
            _autoHide = Native.SHAppBarMessage(Native.ABM_SETAUTOHIDEBAREX, ref abd) != 0;
            if (_autoHide) { _hideTimer.Tick += (_, _) => CheckHover(); _hideTimer.Start(); }
        }
        SetPos();
    }

    int Thickness => Pixels(_cfg.Thickness);

    int Pixels(int thickness) => (int)Math.Round(thickness * _mon.Scale) + (int)Math.Round(_cfg.Margin * 2 * _mon.Scale);

    RECT Sized(RECT r, int t)
    {
        switch (_cfg.Edge)
        {
            case Edge.Left: r.Right = r.Left + t; break;
            case Edge.Right: r.Left = r.Right - t; break;
            case Edge.Top: r.Bottom = r.Top + t; break;
            default: r.Top = r.Bottom - t; break;
        }
        return r;
    }

    void SetPos()
    {
        if (_src is null) return;
        var h = _src.Handle;
        var abd = Data(h);
        abd.rc = _mon.Bounds;
        abd.rc = Sized(abd.rc, Thickness);
        if (!_autoHide && _cfg.Reserve)
        {
            Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref abd);
            abd.rc = Sized(abd.rc, Thickness);
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref abd);
        }
        _shown = abd.rc;
        Place(_hidden && _autoHide ? Collapsed(abd.rc) : abd.rc);
    }

    RECT Collapsed(RECT r) => Sized(r, 2);

    void Place(RECT r)
    {
        // The reserved strip includes the gap, and the window floats inside it (acrylic would fill the whole window).
        var m = !(_hidden && _autoHide) ? (int)Math.Round(_cfg.Margin * _mon.Scale) : 0;
        Native.SetWindowPos(_src!.Handle, -1, r.Left + m, r.Top + m, r.Width - 2 * m, r.Height - 2 * m, 0x10);
        if (_plates.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PlacePlates);
    }

    void CheckHover()
    {
        if (_menus > 0 || _dragThickness is not null || _pop.IsOpen) return;
        var p = System.Windows.Forms.Control.MousePosition;
        var inside = p.X >= _shown.Left && p.X < _shown.Right && p.Y >= _shown.Top && p.Y < _shown.Bottom;
        var want = !inside && (!_cfg.HideCovered || Covered());
        var next = _delayer.Next(_hidden, want, Environment.TickCount64, _cfg.ShowDelay, _cfg.HideDelay);
        if (next == _hidden) return;
        _hidden = next; SetPos();
    }

    bool Covered() => _tracker.Windows.Any(w =>
    {
        if (w.Monitor != _mon.Handle || Native.IsIconic(w.Hwnd)) return false;
        Native.GetWindowRect(w.Hwnd, out var r);
        return r.Left < _shown.Right && r.Right > _shown.Left && r.Top < _shown.Bottom && r.Bottom > _shown.Top;
    });

    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == Native.WM_MOUSEACTIVATE) { handled = true; return 3; }
        if (msg == _callback)
        {
            if ((uint)w == Native.ABN_POSCHANGED) SetPos();
            else if ((uint)w == Native.ABN_FULLSCREENAPP && _cfg.HideFullscreen)
            {
                _fullscreen = l != 0;
                Native.SetWindowPos(hwnd, _fullscreen ? 1 : -1, 0, 0, 0, 0, 0x13);
                if (_fullscreen) Native.ShowWindow(hwnd, 0); else Native.ShowWindow(hwnd, 4);
                if (_plates.Count > 0) PlacePlates();
            }
        }
        else if (msg == NativeEx.WM_HOTKEY) { var d = (int)w - 100; if (Hotkeys.IndexFor(d, _slots.Count) is int i) ActivateSlot(i); handled = true; }
        else if (msg == Native.WM_DPICHANGED || msg == Native.WM_DISPLAYCHANGE) SetPos();
        return 0;
    }

    public void Unregister()
    {
        _clockTimer.Stop(); _statusTimer.Stop(); _hideTimer.Stop(); _hoverTimer.Stop(); _pop.Close();
        foreach (var plate in _plates) plate.Close();
        _plates.Clear(); _islands.Clear();
        if (_src is not null) for (var d = 1; d <= 9; d++) NativeEx.UnregisterHotKey(_src.Handle, 100 + d);
        _tracker.Changed -= Rebuild;
        if (_registered && _src is not null)
        {
            var abd = Data(_src.Handle);
            if (_autoHide) { abd.rc = _mon.Bounds; abd.lParam = 0; Native.SHAppBarMessage(Native.ABM_SETAUTOHIDEBAREX, ref abd); abd = Data(_src.Handle); }
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref abd);
            _registered = false;
        }
    }

    protected override void OnClosed(EventArgs e) { Unregister(); base.OnClosed(e); }
}
