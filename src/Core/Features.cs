namespace EntityVerticalTaskbar.Core;

public enum Scope { Global, PerMonitor, CustomBarOnly }
public enum ValueKind { Bool, Enum, Int, Colour }
public enum Mechanism { Registry, NativeTint, CustomBar }
public enum FeatureStatus { Available, Unavailable, Blocked }

public sealed record Choice(int Value, string Label);

/// <param name="Path">Registry path under HKCU for Registry features.</param>
public sealed record FeatureDef(
    string Id, string Group, string Title, Scope Scope, ValueKind Kind, Mechanism Mechanism,
    int WindowsDefault, string? Path = null, string? Name = null, Choice[]? Choices = null,
    bool Verified = false, int Min = 0, int Max = 1, string? Note = null, bool BroadcastTheme = false);

public static class FeatureTable
{
    const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string Search = @"Software\Microsoft\Windows\CurrentVersion\Search";
    const string Pers = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string Start = Adv;

    public const string GTaskbarItems = "Taskbar items", GTray = "System tray", GBehaviour = "Taskbar behaviours",
        GColour = "Colour and transparency", GStart = "Start menu", GCustom = "Custom bar", GTint = "Native bar tint",
        GApps = "Custom bar: apps and buttons", GStatus = "Custom bar: tray items", GMotion = "Custom bar: auto-hide and motion";

    static Choice[] C(params (int, string)[] v) => v.Select(x => new Choice(x.Item1, x.Item2)).ToArray();
    static readonly Choice[] Glom = C((0, "Always combine"), (1, "When taskbar is full"), (2, "Never combine"));

    static FeatureDef B(string id, string g, string t, string path, string name, int def, bool ok = false, string? note = null, bool theme = false)
        => new(id, g, t, Scope.Global, ValueKind.Bool, Mechanism.Registry, def, path, name, null, ok, 0, 1, note, theme);
    static FeatureDef E(string id, string g, string t, string path, string name, int def, Choice[] ch, bool ok = false, string? note = null)
        => new(id, g, t, Scope.Global, ValueKind.Enum, Mechanism.Registry, def, path, name, ch, ok, Note: note);
    static FeatureDef Bar(string id, string t, ValueKind k, int def, int min = 0, int max = 1, Choice[]? ch = null, string group = GCustom)
        => new(id, group, t, Scope.CustomBarOnly, k, Mechanism.CustomBar, def, Choices: ch, Verified: true, Min: min, Max: max);

    public static readonly Choice[] Edges = C((3, "Bottom"), (1, "Top"), (0, "Left"), (2, "Right"));

    public static readonly IReadOnlyList<FeatureDef> All = new[]
    {
        E("search", GTaskbarItems, "Search", Search, "SearchboxTaskbarMode", 1, C((0, "Hide"), (1, "Icon only"), (2, "Search box"), (3, "Icon and label"))),
        B("taskview", GTaskbarItems, "Task view button", Adv, "ShowTaskViewButton", 1),
        B("widgets", GTaskbarItems, "Widgets button", Adv, "TaskbarDa", 1, note: "Windows 11 usually blocks apps from changing this; use Settings > Personalisation > Taskbar."),
        B("copilot", GTaskbarItems, "Copilot button", Adv, "ShowCopilotButton", 1),
        B("chat", GTaskbarItems, "Chat / Teams button", Adv, "TaskbarMn", 0),

        B("clock-nc", GTray, "Show clock in Notification Center", Adv, "ShowClockInNotificationCenter", 1),
        B("clock-seconds", GTray, "Seconds in the tray clock", Adv, "ShowSecondsInSystemClock", 0),

        new("position", GBehaviour, "Taskbar position", Scope.Global, ValueKind.Enum, Mechanism.Registry, 3, Adv, "TaskbarLocation", Edges, true, Note: "One value for every native taskbar. Per-monitor edges use custom bars."),
        E("alignment", GBehaviour, "Icon alignment", Adv, "TaskbarAl", 1, C((1, "Centre"), (0, "Left")), true, "Global on native bars. Per-monitor alignment is custom-bar only."),
        E("size", GBehaviour, "Taskbar size", Adv, "TaskbarSi", 1, C((0, "Small"), (1, "Default"), (2, "Large"))),
        B("badges", GBehaviour, "Show badges on taskbar apps", Adv, "TaskbarBadges", 1),
        new("multi-display", GBehaviour, "Show my taskbar on all displays", Scope.Global, ValueKind.Bool, Mechanism.Registry, 0, Adv, "MMTaskbarEnabled", null, true),
        E("apps-on", GBehaviour, "Show taskbar apps on", Adv, "MMTaskbarMode", 0, C((0, "All taskbars"), (1, "Main and where window is open"), (2, "Where window is open"))),
        B("far-corner", GBehaviour, "Far corner shows the desktop", Adv, "TaskbarSd", 0),
        E("combine-main", GBehaviour, "Combine buttons (main taskbar)", Adv, "TaskbarGlomLevel", 0, Glom),
        E("combine-other", GBehaviour, "Combine buttons (other taskbars)", Adv, "MMTaskbarGlomLevel", 0, Glom),
        B("small-icons", GBehaviour, "Smaller app icons", Adv, "TaskbarSmallIcons", 0),
        B("end-task", GBehaviour, "End task in the context menu", Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 0),
        B("animations", GBehaviour, "Taskbar animations", Adv, "TaskbarAnimations", 1),
        B("tablet-autohide", GBehaviour, "Auto-hide in tablet mode", Adv, "TaskbarAutoHideInTabletMode", 0),

        new("accent-taskbar", GColour, "Accent colour on Start and taskbar", Scope.Global, ValueKind.Bool, Mechanism.Registry, 0, Pers, "ColorPrevalence", null, true, BroadcastTheme: true),
        new("transparency", GColour, "Transparency effects", Scope.Global, ValueKind.Bool, Mechanism.Registry, 1, Pers, "EnableTransparency", null, true, BroadcastTheme: true),
        new("light-taskbar", GColour, "Light taskbar and Start", Scope.Global, ValueKind.Bool, Mechanism.Registry, 1, Pers, "SystemUsesLightTheme", null, true, BroadcastTheme: true),
        new("light-apps", GColour, "Light app mode", Scope.Global, ValueKind.Bool, Mechanism.Registry, 1, Pers, "AppsUseLightTheme", null, true, BroadcastTheme: true),

        new("native-tint", GTint, "Tint this monitor's native taskbar", Scope.PerMonitor, ValueKind.Bool, Mechanism.NativeTint, 0, Verified: true, Note: "Dark tint only (undocumented API, re-applied by a watcher)."),
        new("native-tint-colour", GTint, "Tint colour", Scope.PerMonitor, ValueKind.Colour, Mechanism.NativeTint, unchecked((int)0xCC202020), Verified: true),

        E("start-layout", GStart, "Start layout", Start, "Start_Layout", 0, C((0, "Default"), (1, "More pins"), (2, "More recommendations"))),
        B("start-recent-apps", GStart, "Show recently added apps", Start, "Start_TrackProgs", 1),
        B("start-recent-docs", GStart, "Show recent files", Start, "Start_TrackDocs", 1),
        B("start-recommend", GStart, "Show recommendations", Start, "Start_IrisRecommendations", 1),
        B("start-account", GStart, "Account notifications in Start", Start, "Start_AccountNotifications", 1),

        Bar("bar.enabled", "Use a custom bar on this monitor", ValueKind.Bool, 0),
        new("bar.edge", GCustom, "Custom bar edge", Scope.CustomBarOnly, ValueKind.Enum, Mechanism.CustomBar, 3, Choices: Edges, Verified: true),
        Bar("bar.thickness", "Thickness (px at 100%)", ValueKind.Int, 52, 24, 160),
        Bar("bar.alignment", "Button alignment", ValueKind.Enum, 1, ch: C((0, "Start edge"), (1, "Centre"), (2, "Start at edge, buttons centred"))),
        Bar("bar.smallIcons", "Small icons", ValueKind.Bool, 0),
        Bar("bar.iconSize", "Icon size", ValueKind.Int, 28, 12, 64),
        Bar("bar.spacing", "Button spacing", ValueKind.Int, 6, 0, 24),
        Bar("bar.labels", "Show labels", ValueKind.Bool, 0),
        Bar("bar.autoHide", "Auto-hide", ValueKind.Bool, 0),
        Bar("bar.backdrop", "Backdrop", ValueKind.Enum, 3, ch: C((0, "Solid"), (1, "Transparent"), (2, "Mica"), (3, "Acrylic"))),
        Bar("bar.colour", "Colour", ValueKind.Colour, unchecked((int)0xFF202020)),
        Bar("bar.opacity", "Opacity (%)", ValueKind.Int, 100, 10, 100),
        Bar("bar.maxColour", "Colour while a window is maximised here", ValueKind.Colour, unchecked((int)0xFF202020)),
        Bar("bar.useMaxColour", "Use the maximised-window colour", ValueKind.Bool, 0),
        Bar("bar.corner", "Corner radius", ValueKind.Int, 8, 0, 24),
        Bar("bar.margin", "Floating margin", ValueKind.Int, 8, 0, 24),
        Bar("bar.allWindows", "Show windows from all monitors", ValueKind.Bool, 0),
        Bar("bar.start", "Start button", ValueKind.Bool, 1),
        Bar("bar.scroll", "Mouse wheel switches windows", ValueKind.Bool, 0),
        Bar("bar.middleClose", "Middle-click closes a window", ValueKind.Bool, 0),
        Bar("bar.hideFullscreen", "Hide over full-screen windows", ValueKind.Bool, 1),
        Bar("bar.thumbnails", "Hover previews of an app's windows", ValueKind.Bool, 0),
        Bar("bar.previewDelay", "Delay before a preview opens (ms)", ValueKind.Int, 400, 0, 1500),
        Bar("bar.peek", "Hovering a preview shows the window full size", ValueKind.Bool, 1),
        Bar("bar.peekDelay", "Delay before the full-size view (ms)", ValueKind.Int, 500, 0, 2000),
        Bar("bar.pinned", "Pinned launchers", ValueKind.Bool, 0),
        Bar("bar.hotkeys", "Ctrl+Alt+1 to 9 activate buttons", ValueKind.Bool, 0),
        Bar("bar.dblClick", "Double-click empty space", ValueKind.Enum, 0, ch: C((0, "Nothing"), (1, "Show desktop"), (2, "Task Manager"), (3, "Open Start"))),
        Bar("bar.iconAnim", "Animate icons (slide and fade in)", ValueKind.Bool, 0),
        Bar("bar.moveButtons", "Move-to-monitor in the button menu", ValueKind.Bool, 1),
        Bar("bar.theme", "Theme", ValueKind.Int, 0, 0, 99),
        Bar("bar.islands", "Separate islands for Start, apps and tray", ValueKind.Bool, 0),
        Bar("bar.reserve", "Keep maximised windows clear of the bar", ValueKind.Bool, 1),

        Bar("bar.group", "Combine windows of the same app", ValueKind.Bool, 1, group: GApps),
        Bar("bar.divider", "Line between pinned and other apps", ValueKind.Bool, 0, group: GApps),
        Bar("bar.labelSize", "Label text size", ValueKind.Int, 12, 9, 18, group: GApps),


        Bar("bar.netIcon", "Network / Wi-Fi icon", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.volIcon", "Volume icon", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.batIcon", "Battery icon", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.battery", "Battery percentage", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.network", "Network speed", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.clock", "Clock (time)", ValueKind.Bool, 1, group: GStatus),
        Bar("bar.date", "Date", ValueKind.Bool, 1, group: GStatus),
        Bar("bar.seconds", "Seconds in the clock", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.quickSettings", "Quick settings button", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.notifications", "Notifications button", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.search", "Search button", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.taskManager", "Task Manager button", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.downloads", "Downloads button", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.recycle", "Recycle Bin button", ValueKind.Bool, 0, group: GStatus),
        Bar("bar.showDesktop", "Show-desktop strip", ValueKind.Bool, 1, group: GStatus),
        Bar("bar.wheelVolume", "Mouse wheel over the clock changes volume", ValueKind.Bool, 0, group: GStatus),

        Bar("bar.hideCovered", "Auto-hide only when a window covers the bar", ValueKind.Bool, 0, group: GMotion),
        Bar("bar.showDelay", "Delay before the hidden bar appears (ms)", ValueKind.Int, 0, 0, 1000, group: GMotion),
        Bar("bar.hideDelay", "Delay before the bar hides (ms)", ValueKind.Int, 0, 0, 3000, group: GMotion),
        Bar("bar.follow", "Magnify icons as the pointer moves along the bar", ValueKind.Enum, 0, ch: C((0, "Off"), (130, "Small"), (160, "Medium"), (200, "Large")), group: GMotion),
        Bar("bar.magnify", "Zoom under the pointer", ValueKind.Enum, 1, ch: C((0, "Off"), (1, "Subtle"), (2, "Strong")), group: GMotion),
        Bar("bar.animSpeed", "Animation speed (%)", ValueKind.Int, 100, 25, 200, group: GMotion),
        Bar("bar.attention", "Bounce an app that wants attention", ValueKind.Bool, 0, group: GMotion),
        Bar("bar.previewSize", "Hover thumbnail size (%)", ValueKind.Int, 100, 60, 200, group: GMotion),
    };

    public static FeatureDef Get(string id) => All.First(f => f.Id == id);
}
