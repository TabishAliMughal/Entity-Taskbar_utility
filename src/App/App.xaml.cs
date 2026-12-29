using System.Windows;
using System.Windows.Controls;
using EntityTaskbar.App.Interop;
using EntityTaskbar.App.Services;
using EntityTaskbar.App.Views;
using EntityTaskbar.Core;

namespace EntityTaskbar.App;

public partial class App : Application
{
    Mutex? _mutex;
    Coordinator? _coord;
    System.Windows.Forms.NotifyIcon? _tray;
    SettingsWindow? _settings;
    SettingsStore? _store;
    readonly int _showMsg = Native.RegisterWindowMessage("EntityVT.ShowSettings");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Paths.Init();
        _store = new SettingsStore(Paths.Settings);
        if (e.Args.Contains("--restore")) { Migration.FromOldName(); Coordinator.RestoreFromDisk(_store); Shutdown(); return; }

        var smoke = e.Args.Contains("--smoke") || e.Args.Contains("--smoke-ui");
        // A smoke run saves its test settings, so it needs its own data folder; it may then run beside the real app.
        if (smoke && Environment.GetEnvironmentVariable("EVT_DATA") is not { Length: > 0 }) { Shutdown(2); return; }
        // The mutex and message keep the old product name on purpose: an old copy and a new one must see each other.
        _mutex = new Mutex(true, @"Local\EntityCorporation.VerticalTaskbar" + (smoke ? ".Smoke" : ""), out var first);
        if (!first) { Native.PostMessage(0xFFFF, _showMsg, 0, 0); Shutdown(); return; }

        ThemeMode = ThemeMode.System;
        // Only now: while an old copy runs, its files are still changing.
        Migration.FromOldName();
        var state = RunState.Load();
        var settings = _store.Load();
        // Left over from a killed run: give the native bars back before planning again.
        Coordinator.ReturnNative(state, new FeatureEngine(new RegistryStore(), settings, new ThemeBroadcaster()) { Lent = state.Lent });
        if (state.Dirty) { new FeatureEngine(new RegistryStore(), settings, new ThemeBroadcaster()).Suspend(); TrayIcons.Suspend(settings); }
        if (smoke) { settings = new AppSettings { RestoreOnExit = true }; Smoke(settings); }

        AppDomain.CurrentDomain.UnhandledException += (_, _) => { try { _coord?.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { } };
        SessionEnding += (_, _) => _coord?.Dispose();
        _coord = new Coordinator(_store, settings, state);
        if (smoke) _coord.SmokeMonitor = Displays.Enumerate()[^1].Id;
        _coord.SettingsRequested += ShowSettings;
        _coord.ExitRequested += Quit;
        // Posted, so the message box never blocks inside a write (start-up, registry watcher, settings click).
        _coord.Engine.Refused += f => Dispatcher.BeginInvoke(() => GlassDialog.Show(null,
            $"Windows does not let apps change \"{f.Title}\", so it was not applied and Entity no longer manages it. Change it in Settings > Personalisation > Taskbar."));
        _coord.Start();
        BuildTray();
        var hook = new System.Windows.Interop.HwndSource(new("EntityVT.Show") { WindowStyle = unchecked((int)0x80000000) });
        hook.AddHook((nint h, int m, nint w, nint l, ref bool handled) => { if (m == _showMsg) { ShowSettings(); handled = true; } return 0; });

        if (!settings.FirstRunDone && !smoke) FirstRun(settings);
        if (e.Args.Contains("--settings") || e.Args.Contains("--smoke-ui") || (!e.Args.Contains("--tray") && !smoke)) ShowSettings();
        if (smoke) SmokeRun(e.Args);
    }

    void FirstRun(AppSettings s)
    {
        GlassDialog.Show(null, "Entity Taskbar changes Windows taskbar settings only for options you tick (Let Entity manage this). It remembers the value Windows had before, and every option has Reset. Exiting the app puts your Windows settings back unless you turn that off. Custom bars never touch other apps.", "Welcome");
        s.FirstRunDone = true; _coord!.Save();
    }

    // Smoke test: one custom bar on the last monitor, no registry writes; exits by itself.
    static void Smoke(AppSettings s)
    {
        var mons = Displays.Enumerate();
        var m = mons[^1];
        var p = s.Profile(m.Id);
        p.Features["bar.enabled"] = new() { Managed = true, Value = 1 };
        p.Features["bar.edge"] = new() { Managed = true, Value = 1 };
        p.Features["bar.thickness"] = new() { Managed = true, Value = 72 };
        foreach (var id in new[] { "bar.thumbnails", "bar.pinned", "bar.hotkeys", "bar.iconAnim" }) p.Features[id] = new() { Managed = true, Value = 1 };
        p.Features["bar.dblClick"] = new() { Managed = true, Value = 1 };
        p.Features["bar.follow"] = new() { Managed = true, Value = 160 };
        foreach (var id in new[] { "bar.divider", "bar.search", "bar.taskManager", "bar.downloads", "bar.recycle", "bar.seconds", "bar.battery", "bar.network", "bar.quickSettings", "bar.notifications", "bar.attention", "bar.allWindows", "bar.islands", "bar.netIcon", "bar.volIcon", "bar.batIcon" })
            p.Features[id] = new() { Managed = true, Value = 1 };
        if (int.TryParse(Environment.GetEnvironmentVariable("EVT_SMOKE_THEME"), out var theme)) p.Features["bar.theme"] = new() { Managed = true, Value = theme };
        p.Pinned.Add(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        s.NativePositionSupported = true;
    }

    void SmokeRun(string[] e)
    {
        var probe = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        probe.Tick += (_, _) =>
        {
            probe.Stop();
            var lines = _coord!.Bars.SelectMany(b => b.SelfTest()).ToList();
            var report = Path.Combine(Paths.Data, "smoke-report.txt");
            File.WriteAllLines(report, lines);
            // Later, because a second menu cannot open in the same pass that closed the first.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () => File.AppendAllLines(report, _coord!.Bars.Select(b => b.PickerTest()).ToList()));
        };
        probe.Start();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("EVT_SMOKE_SECONDS"), out var s) ? s : e.Contains("--smoke-ui") ? 14 : 7) };
        t.Tick += (_, _) => { t.Stop(); Quit(); };
        t.Start();
    }

    ContextMenu TrayMenu()
    {
        MenuItem Item(string header, string glyph, Action click)
        {
            var i = new MenuItem { Header = header, Icon = Glass.Symbol(glyph) };
            i.Click += (_, _) => click();
            return i;
        }
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.Items.Add(Item("Settings", "\uE713", ShowSettings));
        menu.Items.Add(Item(_coord!.Paused ? "Resume" : "Pause (restore native taskbar)", _coord.Paused ? "\uE768" : "\uE769", () => { if (_coord.Paused) _coord.Resume(); else _coord.Pause(); }));
        menu.Items.Add(Item("Exit", "\uE7E8", Quit));
        Glass.TakeFocusWhenOpen(menu);
        return menu;
    }

    void BuildTray()
    {
        _tray = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = "Entity Taskbar", Visible = true };
        _tray.MouseUp += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Right) TrayMenu().IsOpen = true; };
        _tray.DoubleClick += (_, _) => ShowSettings();
    }

    void ShowSettings()
    {
        if (_settings is { IsLoaded: true }) { _settings.Activate(); return; }
        _settings = new SettingsWindow(_coord!);
        _settings.Show(); _settings.Activate();
    }

    void Quit()
    {
        _tray?.Dispose(); _settings?.Close();
        _coord?.Dispose();
        _mutex?.ReleaseMutex();
        Shutdown();
        // All cleanup is done; a lingering native hook thread must not keep the process alive.
        Environment.Exit(0);
    }
}
