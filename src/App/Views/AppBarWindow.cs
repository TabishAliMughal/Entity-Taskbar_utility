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
using EntityVerticalTaskbar.App.Interop;
using EntityVerticalTaskbar.App.Services;
using EntityVerticalTaskbar.Core;

namespace EntityVerticalTaskbar.App.Views;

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
    readonly SolidColorBrush _fg = new(), _line = new();
    readonly TextBlock _clock = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 };
    readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    HwndSource? _src;
    readonly ThumbnailPopup _pop = new();
    readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly HashSet<nint> _seen = [];
    readonly Dictionary<string, ImageSource?> _pinIcons = new(StringComparer.OrdinalIgnoreCase);
    List<LayoutEntry> _slots = [];
    TrackedWindow? _hoverWin; FrameworkElement? _hoverBtn;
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
        var solid = _look.Backdrop(cfg) is 0 or 1;
        AllowsTransparency = solid;
        Background = Brushes.Transparent;
        Title = "Entity Vertical Taskbar bar";
        UseLayoutRounding = true; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        AutomationProperties.SetName(this, $"Taskbar on {mon.Name}");

        _buttons = new StackPanel { Orientation = cfg.Vertical ? Orientation.Vertical : Orientation.Horizontal };
        Content = _root;
        SetForeground(false);
        _clock.Foreground = _fg;
        BuildContent();
        _hoverTimer.Tick += (_, _) => ShowHover();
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
        if (_cfg.Clock)
        {
            _clock.TextAlignment = vertical ? TextAlignment.Center : TextAlignment.Right;
            if (vertical) _clock.FontSize = 11; else _clock.Margin = new Thickness(10, 0, 10, 0);
            var cb = Tile(_clock, "Clock", vertical ? Math.Max(_cfg.Thickness - 6, 20) : double.NaN);
            cb.ToolTip = "Calendar";
            cb.Click += (_, _) => Key(0x5B, 0x44 /*D*/, 0xA4);
            end.Children.Insert(0, cb);
            UpdateClock(); _clockTimer.Tick += (_, _) => UpdateClock(); _clockTimer.Start();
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
        // A light sheen from the top edge gives the surface depth, with or without the blur behind it.
        if (!_look.HighContrast) grid.Children.Add(new Border { CornerRadius = _root.CornerRadius, IsHitTestVisible = false, Background = new LinearGradientBrush(Color.FromArgb(0x1F, 255, 255, 255), Color.FromArgb(0x03, 255, 255, 255), 90) });
        grid.Children.Add(dock); grid.Children.Add(Grip());
        _root.Child = grid;
        _root.ContextMenu = BarMenu();
        MouseWheel += (_, e) => { if (_cfg.Scroll) CycleWindows(e.Delta < 0 ? 1 : -1); };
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
        var a = max && _look.Backdrop(_cfg) is 2 or 3 ? (byte)(0xCC * _cfg.Opacity / 100) : _look.BarAlpha(_cfg);
        return Color.FromArgb(a, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    Brush Fill(bool maximised)
    {
        // Behind DWM glass the window draws nothing, except the maximised-window colour.
        if (_look.Backdrop(_cfg) is 2 or 3 && !(maximised && _cfg.UseMaxColour)) return Brushes.Transparent;
        var b = new SolidColorBrush(FillColour(maximised)); b.Freeze(); return b;
    }

    // One shared brush, so every label and hover highlight follows the surface behind it.
    void SetForeground(bool maximised)
    {
        var c = FillColour(maximised);
        // Mica ignores the colour and follows the app theme.
        var light = _look.Backdrop(_cfg) == 2 ? _look.LightApps : Look.IsLight((uint)((c.R << 16) | (c.G << 8) | c.B));
        _fg.Color = _look.HighContrast ? SystemColors.WindowTextColor : light ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xE8, 0xED, 0xF7);
        // The border token: a light rim on dark glass, a near-white one on light glass.
        _line.Color = Color.FromArgb(light ? (byte)0xBF : (byte)0x2E, 255, 255, 255);
    }

    bool FloatsByWindow => _look.Backdrop(_cfg) is 2 or 3;

    Brush Accent => _look.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(_fg.Color.R > 128 ? SystemColors.AccentColorLight2 : SystemColors.AccentColorDark1);

    double Cell => Math.Max(Math.Min(_cfg.IconSize + 14, _cfg.Thickness - 8), 16);

    Button Tile(object content, string name, double? width = null)
    {
        var gap = _cfg.Spacing / 2.0;
        var b = new Button { Content = content, Width = width ?? Cell, Height = Cell, Focusable = false, Margin = _cfg.Vertical ? new Thickness(0, gap, 0, gap) : new Thickness(gap, 0, gap, 0) };
        Glass.BarButton(b, _fg);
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
        if (label is not null) row.Children.Add(new TextBlock { Text = label, FontSize = 12, MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = _fg, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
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

    void UpdateClock() => _clock.Text = _cfg.Vertical ? DateTime.Now.ToString("HH:mm") + "\n" + DateTime.Now.ToString("d/M") : DateTime.Now.ToString("t") + "\n" + DateTime.Now.ToString("d");

    IEnumerable<TrackedWindow> Mine => _tracker.Windows.Where(w => _cfg.AllWindows || w.Monitor == _mon.Handle);

    void Rebuild()
    {
        var mine = Mine.ToList();
        var maximised = _tracker.Windows.Any(w => w.Monitor == _mon.Handle && !w.Minimized && Native.IsZoomed(w.Hwnd));
        _root.Background = Fill(maximised);
        SetForeground(maximised);
        _slots = _cfg.PinnedPaths.Count > 0
            ? PinnedLayout.Merge(_cfg.PinnedPaths, mine.Select(w => new RunningApp(w.Hwnd, w.ExePath)).ToList())
            : mine.Select(w => new LayoutEntry(null, w.Hwnd)).ToList();
        _buttons.Children.Clear();
        foreach (var e in _slots)
        {
            var w = e.WindowId is long id ? mine.First(x => x.Hwnd == (nint)id) : null;
            _buttons.Children.Add(w is not null ? MakeButton(w) : MakeLauncher(e.PinnedPath!));
        }
        _seen.Clear(); foreach (var w in mine) _seen.Add(w.Hwnd);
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

    UIElement MakeLauncher(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var b = Tile(Art(PinIcon(path), null, 0, null), $"Launch {name}");
        b.ToolTip = $"Launch {name}";
        b.Click += (_, _) => Launch(path);
        return b;
    }

    static void Launch(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { }
    }

    UIElement MakeButton(TrackedWindow w)
    {
        var label = _cfg.Labels && !_cfg.Vertical ? w.Title : null;
        var mark = w.Active ? Accent : new SolidColorBrush(Color.FromArgb((byte)(w.Minimized ? 0x50 : 0x90), _fg.Color.R, _fg.Color.G, _fg.Color.B));
        var b = Tile(Art(w.Icon, label, w.Active ? 16 : 6, mark), w.Title, label is null ? Cell : double.NaN);
        // With previews on, the preview carries the title.
        b.ToolTip = _cfg.Thumbnails ? null : w.Title;
        if (w.Flashing) b.Background = _look.HighContrast ? SystemColors.HighlightBrush : Brushes.DarkOrange;
        else if (w.Active)
        {
            b.Background = new SolidColorBrush(Color.FromArgb(0x1C, _fg.Color.R, _fg.Color.G, _fg.Color.B));
            b.BorderBrush = _line; b.BorderThickness = new Thickness(1);
        }
        b.Click += (_, _) => WindowTracker.Activate(w);
        b.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && _cfg.MiddleClose) WindowTracker.Close(w); };
        var menu = NewMenu();
        menu.Items.Add(Item("Restore / activate", () => WindowTracker.Activate(w), "\uE923"));
        menu.Items.Add(Item("Close window", () => WindowTracker.Close(w), "\uE8BB"));
        if (_cfg.MoveButtons)
            foreach (var m in _all.Where(m => m.Handle != _mon.Handle))
            {
                var mv = new MenuItem { Header = $"Move to {m.Name.TrimStart('\\', '.')}" };
                mv.Click += (_, _) => MoveTo(w, m);
                menu.Items.Add(mv);
            }
        b.ContextMenu = menu;
        b.MouseEnter += (_, _) => { if (_cfg.Thumbnails) { _hoverWin = w; _hoverBtn = b; _hoverTimer.Stop(); _hoverTimer.Start(); } };
        b.MouseLeave += (_, _) => { _hoverTimer.Stop(); _pop.Hide2(); };
        if (_cfg.IconAnim && !_seen.Contains(w.Hwnd)) Animate(b);
        return b;
    }

    void Animate(FrameworkElement b)
    {
        var slide = _cfg.Edge switch { Edge.Bottom => (0.0, 14.0), Edge.Top => (0.0, -14.0), Edge.Left => (-14.0, 0.0), _ => (14.0, 0.0) };
        var t = new TranslateTransform(slide.Item1, slide.Item2);
        b.RenderTransform = t; b.Opacity = 0;
        var d = Glass.Mid;
        b.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slide.Item1, 0, d) { EasingFunction = new CubicEase() });
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slide.Item2, 0, d) { EasingFunction = new CubicEase() });
    }

    void ShowHover()
    {
        _hoverTimer.Stop();
        if (_hoverWin is null || _hoverBtn is null || !_hoverBtn.IsMouseOver) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var tl = _hoverBtn.PointToScreen(new Point(0, 0));
        var r = new RECT { Left = (int)tl.X, Top = (int)tl.Y, Right = (int)(tl.X + _hoverBtn.ActualWidth * dpi.DpiScaleX), Bottom = (int)(tl.Y + _hoverBtn.ActualHeight * dpi.DpiScaleY) };
        // Measured from the bar, so the preview floats clear of it.
        Native.GetWindowRect(_src!.Handle, out var bar);
        if (_cfg.Vertical) { r.Left = bar.Left; r.Right = bar.Right; } else { r.Top = bar.Top; r.Bottom = bar.Bottom; }
        _pop.ShowFor(_hoverWin.Hwnd, _cfg.Edge, r, _mon.Bounds, _hoverWin.Title);
    }

    void ActivateSlot(int index)
    {
        if (index >= _slots.Count) return;
        var e = _slots[index];
        if (e.WindowId is long id) { var w = _tracker.Windows.FirstOrDefault(x => x.Hwnd == (nint)id); if (w is not null) WindowTracker.Activate(w); }
        else Launch(e.PinnedPath!);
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
        yield return $"pinned slots={_slots.Count(s => s.PinnedPath is not null)} icons={_cfg.PinnedPaths.Count(p => PinIcon(p) is not null)}/{_cfg.PinnedPaths.Count}";
        yield return $"doubleclick={_cfg.DoubleClick} iconAnim={_cfg.IconAnim}";
        Native.GetWindowRect(_src!.Handle, out var wr);
        yield return $"thickness={_cfg.Thickness} window={wr.Width}x{wr.Height} scale={_mon.Scale}";
        _root.ContextMenu!.PlacementTarget = _root; _root.ContextMenu.IsOpen = true;
        yield return $"menu={(_root.ContextMenu.IsOpen ? "opens" : "closed")} items={_root.ContextMenu.Items.Count}";
        _root.ContextMenu.IsOpen = false;
        var w = Mine.FirstOrDefault();
        if (!_cfg.Thumbnails || w is null) { yield return "thumbnail=skipped"; yield break; }
        var ok = _pop.ShowFor(w.Hwnd, _cfg.Edge, _shown, _mon.Bounds, w.Title);
        yield return $"thumbnail={(ok ? "ok" : _pop.Status)} source={_pop.SourceSize.W}x{_pop.SourceSize.H}";
        _pop.Hide2();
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
        foreach (var k in keys) Native.keybd_event(k, 0, 0, 0);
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
        var backdrop = _look.Backdrop(_cfg);
        if (backdrop is 2 or 3)
        {
            Glass.ExtendFrame(_src!);
            if (backdrop == 2 && _look.Build >= 22621) { var v = 2; Native.DwmSetWindowAttribute(h, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref v, 4); }
            else Glass.Acrylic(h, _look.BarColour(_cfg), _look.BarAlpha(_cfg));
        }
        if (_cfg.Corner > 0) Glass.Round(h);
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
        if (!_autoHide)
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
    }

    void CheckHover()
    {
        if (_menus > 0 || _dragThickness is not null) return;
        var p = System.Windows.Forms.Control.MousePosition;
        var inside = p.X >= _shown.Left && p.X < _shown.Right && p.Y >= _shown.Top && p.Y < _shown.Bottom;
        if (inside == !_hidden) return;
        _hidden = !inside; SetPos();
    }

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
            }
        }
        else if (msg == NativeEx.WM_HOTKEY) { var d = (int)w - 100; if (Hotkeys.IndexFor(d, _slots.Count) is int i) ActivateSlot(i); handled = true; }
        else if (msg == Native.WM_DPICHANGED || msg == Native.WM_DISPLAYCHANGE) SetPos();
        return 0;
    }

    public void Unregister()
    {
        _clockTimer.Stop(); _hideTimer.Stop(); _hoverTimer.Stop(); _pop.Close();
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
