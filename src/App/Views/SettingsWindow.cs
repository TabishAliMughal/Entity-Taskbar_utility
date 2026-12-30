using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EntityTaskbar.App.Services;
using EntityTaskbar.Core;
using Microsoft.Win32;

namespace EntityTaskbar.App.Views;

public sealed class SettingsWindow : Window
{
    readonly Coordinator _c;
    readonly ListBox _nav = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    readonly TextBox _search = new() { Margin = new Thickness(0, 0, 0, 6) };
    readonly StackPanel _page = new();
    readonly TextBlock _warn = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    readonly TextBlock _heading = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
    List<MonitorInfo> _monitors = [];

    public SettingsWindow(Coordinator c)
    {
        _c = c;
        Title = "Entity Taskbar"; Width = 1000; Height = 700; MinWidth = 760;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var dock = new DockPanel();
        _warn.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        var side = Glass.Card(_nav); side.Width = 268; side.Margin = new Thickness(8, 8, 0, 8); side.Padding = new Thickness(4);
        DockPanel.SetDock(side, Dock.Left); dock.Children.Add(side);
        var right = new DockPanel { Margin = new Thickness(20, 16, 6, 8) };
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search options");
        var hint = new TextBlock { Text = "Search options", IsHitTestVisible = false, Opacity = 0.6, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var search = new Grid { Margin = new Thickness(0, 0, 14, 8) };
        search.Children.Add(_search); search.Children.Add(hint);
        foreach (var top in new UIElement[] { _heading, search, _warn }) { DockPanel.SetDock(top, Dock.Top); right.Children.Add(top); }
        _page.Margin = new Thickness(0, 0, 14, 0);
        right.Children.Add(new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dock.Children.Add(right);
        Content = dock;
        _nav.SelectionChanged += (_, _) => { Render(); Glass.FadeIn(_page); };
        _search.TextChanged += (_, _) => Render();
        c.Updated += OnUpdated;
        Closed += (_, _) => c.Updated -= OnUpdated;
        BuildNav();
    }

    void OnUpdated() { if (IsLoaded && _monitors.Count != _c.Monitors.Count) BuildNav(); }

    void BuildNav()
    {
        _monitors = _c.Monitors.Count > 0 ? _c.Monitors : Displays.Enumerate();
        var sel = _nav.SelectedIndex;
        _nav.Items.Clear();
        void Nav(string glyph, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var symbol = Glass.Symbol(glyph); symbol.VerticalAlignment = VerticalAlignment.Center; symbol.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(symbol); row.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 205 });
            var item = new ListBoxItem { Content = row, Tag = text, ToolTip = text };
            item.SetResourceReference(StyleProperty, "NavItem");
            System.Windows.Automation.AutomationProperties.SetName(item, text);
            _nav.Items.Add(item);
        }
        Nav("\uE713", "General");
        Nav("\uE90E", "Windows taskbar (all monitors)");
        Nav("\uE7E7", "System tray icons");
        Nav("\uE71D", "Start menu");
        foreach (var m in _monitors) Nav("\uE7F4", $"Monitor: {m.Name.TrimStart('\\', '.')}{(m.Primary ? " (primary)" : "")}");
        foreach (var id in _c.Settings.Monitors.Keys.Where(k => _monitors.All(m => m.Id != k)))
            Nav("\uE7F4", $"Unplugged: {_c.Settings.Monitors[id].Name}");
        _nav.SelectedIndex = sel < 0 ? 0 : Math.Min(sel, _nav.Items.Count - 1);
    }

    void Changed() { _c.Save(); _c.Apply(); }

    void Render()
    {
        _page.Children.Clear();
        _warn.Text = _c.Tools.Count == 0 ? "" :
            "Detected: " + string.Join(", ", _c.Tools.Select(t => t.Name)) + ". These tools replace or override parts of the Windows taskbar, so the native options below are blocked. Custom bars still work. Entity never changes their settings.";
        var idx = _nav.SelectedIndex;
        if (idx < 0) return;
        _heading.Text = (string)((ListBoxItem)_nav.Items[idx]).Tag;
        _warn.Visibility = _warn.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        switch (idx)
        {
            case 0: General(); break;
            case 1: AllScreens(); break;
            case 2: Tray(); break;
            case 3: Groups(FeatureTable.GStart); break;
            default:
                var i = idx - 4;
                if (i < _monitors.Count) MonitorPage(_monitors[i].Id, _monitors[i].Name);
                else _page.Children.Add(new TextBlock { Text = "This monitor is not connected. Its settings are kept and apply when it returns.", TextWrapping = TextWrapping.Wrap });
                break;
        }
    }

    bool Match(FeatureDef f) => string.IsNullOrWhiteSpace(_search.Text) || f.Title.Contains(_search.Text, StringComparison.OrdinalIgnoreCase) || f.Group.Contains(_search.Text, StringComparison.OrdinalIgnoreCase);

    void Header(string group, Action? restore)
    {
        var p = new DockPanel { Margin = new Thickness(0, 14, 0, 4) };
        if (restore is not null)
        {
            var b = new Button { Content = "Restore group", Padding = new Thickness(8, 2, 8, 2) };
            b.Click += (_, _) => { restore(); Changed(); Render(); };
            DockPanel.SetDock(b, Dock.Right); p.Children.Add(b);
        }
        p.Children.Add(new TextBlock { Text = group, FontSize = 16, FontWeight = FontWeights.SemiBold });
        _page.Children.Add(p);
    }

    static readonly string[] BarGroups = [FeatureTable.GCustom, FeatureTable.GApps, FeatureTable.GStatus, FeatureTable.GMotion];

    void AllScreens()
    {
        _page.Children.Add(new TextBlock { Text = "Everything here applies to the taskbar on every screen. To make one screen different, change it on that screen's page.", TextWrapping = TextWrapping.Wrap });
        var all = new Button { Content = "Apply to all screens (remove every screen's own values)", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        all.Click += (_, _) =>
        {
            foreach (var p in _c.Settings.Monitors.Values)
                foreach (var id in p.Features.Keys.Where(k => k.StartsWith("bar.", StringComparison.Ordinal) && k != "bar.enabled").ToList()) p.Features.Remove(id);
            Changed(); Render();
        };
        _page.Children.Add(all);
        Groups(FeatureTable.GBehaviour, FeatureTable.GTaskbarItems, FeatureTable.GColour);
        foreach (var g in BarGroups)
        {
            var feats = FeatureTable.All.Where(f => f.Group == g && f.Id != "bar.enabled" && Match(f)).ToList();
            if (feats.Count == 0) continue;
            Header(g, () => { foreach (var f in feats) _c.Settings.Bar.Remove(f.Id); });
            foreach (var f in feats) _page.Children.Add(new FeatureRow(f, new SharedSource(_c.Settings, f, Changed), Render));
        }
    }

    void Groups(params string[] groups)
    {
        foreach (var g in groups)
        {
            var feats = FeatureTable.All.Where(f => f.Group == g && f.Mechanism == Mechanism.Registry && Match(f)).ToList();
            if (feats.Count == 0) continue;
            Header(g, () => _c.Engine.RestoreGroup(g));
            foreach (var f in feats) _page.Children.Add(new FeatureRow(f, new GlobalSource(_c.Engine, _c.Settings, f, Changed), Render));
        }
    }

    void MonitorPage(string id, string name)
    {
        var profile = _c.Settings.Profile(id);
        _page.Children.Add(new TextBlock { Text = "Native taskbars share one position and alignment on every monitor. Values here are for this screen only; \"Use global\" goes back to the ones for all screens.", TextWrapping = TextWrapping.Wrap });
        var ident = new Button { Content = "Identify this monitor", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        ident.Click += (_, _) => Identify(id);
        _page.Children.Add(ident);
        foreach (var g in BarGroups.Prepend(FeatureTable.GTint))
        {
            var feats = FeatureTable.All.Where(f => f.Group == g && Match(f)).ToList();
            if (feats.Count == 0) continue;
            Header(g, () => { foreach (var f in feats) profile.Features.Remove(f.Id); });
            foreach (var f in feats) _page.Children.Add(new FeatureRow(f, new MonitorSource(_c.Settings, profile, f, () => { Changed(); if (f.Mechanism == Mechanism.NativeTint) { NativeTint.Clear(); NativeTint.Apply(_c.Monitors, _c.Settings); } }), Render));
        }
        if (string.IsNullOrWhiteSpace(_search.Text) || "pinned launchers".Contains(_search.Text, StringComparison.OrdinalIgnoreCase)) PinnedEditor(profile);
    }

    void PinnedEditor(MonitorProfile profile)
    {
        Header("Pinned launchers (shown when 'Pinned launchers' is on)", () => profile.Pinned.Clear());
        foreach (var path in profile.Pinned.ToList())
        {
            var row = new DockPanel { Margin = new Thickness(8, 2, 8, 2) };
            var rm = new Button { Content = "Remove", Padding = new Thickness(6, 1, 6, 1) };
            System.Windows.Automation.AutomationProperties.SetName(rm, $"Unpin {Path.GetFileName(path)}");
            rm.Click += (_, _) => { profile.Pinned.Remove(path); Changed(); Render(); };
            DockPanel.SetDock(rm, Dock.Right); row.Children.Add(rm); row.Children.Add(new TextBlock { Text = path, VerticalAlignment = VerticalAlignment.Center });
            _page.Children.Add(row);
        }
        var add = new Button { Content = "Pin an app...", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 6, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        add.Click += (_, _) =>
        {
            var d = new OpenFileDialog { Filter = "Programs|*.exe|All files|*.*" };
            if (d.ShowDialog(this) != true) return;
            if (!profile.Pinned.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) profile.Pinned.Add(d.FileName);
            Changed(); Render();
        };
        _page.Children.Add(add);
    }

    void Identify(string id)
    {
        var m = _monitors.First(x => x.Id == id);
        var label = new TextBlock { Text = m.Name.TrimStart('\\', '.'), FontSize = 48, Margin = new Thickness(30) };
        var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Content = label, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual };
        w.SourceInitialized += (_, _) => Glass.Panel(w);
        w.SourceInitialized += (_, _) => Interop.Native.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(w).Handle, -1, m.Bounds.Left + 60, m.Bounds.Top + 60, 0, 0, 0x1);
        w.Show();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); w.Close(); };
        t.Start();
    }

    void Tray()
    {
        Header("System tray icons", () => TrayIcons.RestoreAll(_c.Settings, false));
        var clock = FeatureTable.All.Where(f => f.Group == FeatureTable.GTray && Match(f)).ToList();
        foreach (var f in clock) _page.Children.Add(new FeatureRow(f, new GlobalSource(_c.Engine, _c.Settings, f, Changed), Render));
        foreach (var it in TrayIcons.List().Where(i => string.IsNullOrWhiteSpace(_search.Text) || i.Name.Contains(_search.Text, StringComparison.OrdinalIgnoreCase)))
        {
            var cb = new CheckBox { Content = $"Show {it.Name} in the taskbar tray", IsChecked = it.Promoted, Margin = new Thickness(8, 4, 8, 4) };
            System.Windows.Automation.AutomationProperties.SetName(cb, $"Show {it.Name} in tray");
            var key = it.Key;
            cb.Click += (_, _) =>
            {
                if (TrayIcons.Set(_c.Settings, key, cb.IsChecked == true)) _c.Save();
                else { cb.IsChecked = cb.IsChecked != true; Refused(); }
            };
            _page.Children.Add(cb);
        }
    }

    void Refused() => GlassDialog.Show(this, "Windows refused this change, so it was not applied.");

    void General()
    {
        var look = Glass.Look;
        if (!look.Glass && !look.HighContrast)
            _page.Children.Add(new TextBlock { Text = "Windows transparency effects are off, so Entity draws solid surfaces. For the glass look, turn them on in Settings > Personalisation > Colours.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        Header("Behaviour", null);
        CheckBox Opt(string text, bool v, Action<bool> set)
        {
            var cb = new CheckBox { Content = text, IsChecked = v, Margin = new Thickness(0, 4, 0, 4) };
            cb.Click += (_, _) => { set(cb.IsChecked == true); Changed(); };
            _page.Children.Add(cb); return cb;
        }
        Opt("Start with Windows", _c.Settings.Autostart, v => { if (Refusal.Try(() => Autostart.Set(v))) _c.Settings.Autostart = v; else { Refused(); Render(); } });
        Opt("Use custom bars on every monitor (hide the native taskbar)", _c.Settings.CustomEverywhere, v => _c.Settings.CustomEverywhere = v);
        Opt("Show the windows of all displays on every custom bar", _c.Settings.AllWindows, v => _c.Settings.AllWindows = v);
        Opt("Taskbar on the primary display only (it then shows all windows)", _c.Settings.PrimaryOnly, v => _c.Settings.PrimaryOnly = v);
        Opt("Put the Windows settings back when Entity exits", _c.Settings.RestoreOnExit, v => _c.Settings.RestoreOnExit = v);
        var nativeText = _c.NativeBlocked ? "Native taskbar position: blocked (see the warning above)" :
            _c.NativeSupported ? "Native taskbar position: supported" : "Native taskbar position: not confirmed. Custom bars are used until you run the test.";
        _page.Children.Add(new TextBlock { Text = nativeText, Margin = new Thickness(0, 8, 0, 4) });
        var probe = new Button { Content = "Test native taskbar position (briefly moves the taskbar, then puts it back)", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 2, 8, 2) };
        probe.Click += async (_, _) =>
        {
            if (!GlassDialog.Show(this, "The Windows taskbar will move to another edge for about two seconds and then return. Continue?", "Test native position", cancel: true)) return;
            probe.IsEnabled = false;
            var ok = await _c.ProbeNativeAsync();
            GlassDialog.Show(this, ok ? "Supported: the native taskbar position can be controlled." : "Not supported or blocked. Custom bars will be used.", "Result");
            probe.IsEnabled = true; Changed(); Render();
        };
        _page.Children.Add(probe);
        Header("Restore", null);
        Button Act(string text, Action a)
        {
            var b = new Button { Content = text, MinWidth = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(8, 2, 8, 2) };
            b.Click += (_, _) => { a(); Render(); }; _page.Children.Add(b); return b;
        }
        Act("Restore my original settings", () => _c.RestoreEverything(false));
        Act("Reset everything to Windows defaults", () =>
        {
            if (GlassDialog.Show(this, "This removes every taskbar, tray and Start value this app manages, so Windows uses its defaults.", "Reset to Windows defaults", cancel: true)) _c.RestoreEverything(true);
        });
        Act(_c.Paused ? "Resume Entity" : "Pause Entity (restore the native taskbar)", () => { if (_c.Paused) _c.Resume(); else _c.Pause(); });
        Act("Export profile...", () =>
        {
            var d = new SaveFileDialog { Filter = "JSON|*.json", FileName = "entity-taskbar-profile.json" };
            if (d.ShowDialog(this) == true) File.Copy(Paths.Settings, d.FileName, true);
        });
        Act("Import profile...", () =>
        {
            var d = new OpenFileDialog { Filter = "JSON|*.json" };
            if (d.ShowDialog(this) != true) return;
            var imported = new SettingsStore(d.FileName).Load();
            _c.Settings.Features = imported.Features; _c.Settings.Monitors = imported.Monitors; _c.Settings.Bar = imported.Bar;
            _c.Settings.CustomEverywhere = imported.CustomEverywhere;
            _c.Settings.AllWindows = imported.AllWindows; _c.Settings.PrimaryOnly = imported.PrimaryOnly;
            _c.Save(); _c.Engine.ApplyAllManaged(); _c.Apply();
        });
        Header("About", null);
        _page.Children.Add(new TextBlock { Text = $"Entity Taskbar {typeof(SettingsWindow).Assembly.GetName().Version} (MIT licence). Settings: {Paths.Settings}", TextWrapping = TextWrapping.Wrap });
        if (_c.Tools.Count > 0) foreach (var t in _c.Tools) _page.Children.Add(new TextBlock { Text = $"{t.Name} affects: {string.Join(", ", t.AffectedFeatures)}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
    }
}

public static class Autostart
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Run);
        if (on) k.SetValue("EntityTaskbar", $"\"{Environment.ProcessPath}\" --tray"); else k.DeleteValue("EntityTaskbar", false);
    }
}
