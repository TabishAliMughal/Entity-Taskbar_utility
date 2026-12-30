namespace EntityTaskbar.Core;

public sealed record BarConfig(
    Edge Edge, int Thickness, int Alignment, bool SmallIcons, int IconSize, int Spacing, bool Labels, bool AutoHide,
    int Backdrop, uint Colour, int Opacity, uint MaxColour, bool UseMaxColour, int Corner, int Margin, bool AllWindows,
    bool Start, bool Clock, bool ShowDesktop, bool Scroll, bool MiddleClose, bool HideFullscreen, bool MoveButtons,
    bool Thumbnails, bool PinnedOn, string Pinned, bool Hotkeys, DoubleClickAction DoubleClick, bool IconAnim)
{
    /// <summary>A bar setting for one screen: its own choice, else the one for all screens, else what the matching Windows taskbar setting says, else the default.</summary>
    public static int Value(AppSettings? app, MonitorProfile? p, string id) =>
        Chosen(p?.Features, id) ?? Chosen(app?.Bar, id) ?? FromWindows(app, id) ?? FeatureTable.Get(id).WindowsDefault;

    static int? Chosen(Dictionary<string, FeatureState>? d, string id) => d is not null && d.TryGetValue(id, out var s) && s is { Managed: true, Value: int v } ? v : null;

    /// <summary>The Windows taskbar setting that each custom-bar setting follows.</summary>
    public static readonly IReadOnlyDictionary<string, string> Follows = new Dictionary<string, string>
    {
        ["bar.edge"] = "position", ["bar.alignment"] = "alignment", ["bar.thickness"] = "size", ["bar.group"] = "combine-main",
        ["bar.smallIcons"] = "small-icons", ["bar.showDesktop"] = "far-corner", ["bar.seconds"] = "clock-seconds",
    };

    static int? FromWindows(AppSettings? app, string id) =>
        !Follows.TryGetValue(id, out var native) || Chosen(app?.Features, native) is not int v ? null : id switch
        {
            "bar.thickness" => v switch { 0 => 40, 2 => 64, _ => null },
            "bar.group" => v == 2 ? 0 : 1,
            _ => v,
        };

    /// <summary>Builds the bar config for one screen.</summary>
    public static BarConfig From(MonitorProfile? p, Edge? edgeOverride = null, AppSettings? app = null)
    {
        int V(string id) => Value(app, p, id);
        bool Bo(string id) => V(id) != 0;
        var icon = Bo("bar.smallIcons") ? Math.Min(V("bar.iconSize"), 16) : V("bar.iconSize");
        return new BarConfig((Edge)(edgeOverride is { } e ? (int)e : V("bar.edge")), V("bar.thickness"), V("bar.alignment"), Bo("bar.smallIcons"), icon,
            V("bar.spacing"), Bo("bar.labels"), Bo("bar.autoHide"), V("bar.backdrop"), (uint)V("bar.colour"), V("bar.opacity"),
            (uint)V("bar.maxColour"), Bo("bar.useMaxColour"), V("bar.corner"), V("bar.margin"), Bo("bar.allWindows"),
            Bo("bar.start"), Bo("bar.clock"), Bo("bar.showDesktop"), Bo("bar.scroll"), Bo("bar.middleClose"), Bo("bar.hideFullscreen"), Bo("bar.moveButtons"),
            Bo("bar.thumbnails"), Bo("bar.pinned"), p is null ? "" : string.Join("|", p.Pinned), Bo("bar.hotkeys"), (DoubleClickAction)V("bar.dblClick"), Bo("bar.iconAnim"))
        {
            ColourSet = (Chosen(p?.Features, "bar.colour") ?? Chosen(app?.Bar, "bar.colour")) is not null,
            Theme = V("bar.theme"), PreviewDelay = V("bar.previewDelay"), Peek = Bo("bar.peek"), PeekDelay = V("bar.peekDelay"), Follow = V("bar.follow"), Islands = Bo("bar.islands"), NetIcon = Bo("bar.netIcon"), VolIcon = Bo("bar.volIcon"), BatIcon = Bo("bar.batIcon"), Date = Bo("bar.date"),
            Reserve = Bo("bar.reserve"), Group = Bo("bar.group"), Divider = Bo("bar.divider"), LabelSize = V("bar.labelSize"),
            Search = Bo("bar.search"), TaskManager = Bo("bar.taskManager"), Downloads = Bo("bar.downloads"), RecycleBin = Bo("bar.recycle"),
            Seconds = Bo("bar.seconds"), Battery = Bo("bar.battery"), Network = Bo("bar.network"),
            QuickSettings = Bo("bar.quickSettings"), Notifications = Bo("bar.notifications"), WheelVolume = Bo("bar.wheelVolume"),
            HideCovered = Bo("bar.hideCovered"), ShowDelay = V("bar.showDelay"), HideDelay = V("bar.hideDelay"),
            AnimSpeed = V("bar.animSpeed"), Attention = Bo("bar.attention"), PreviewSize = V("bar.previewSize"),
        };
    }

    public bool Islands { get; init; }
    public int Theme { get; init; }
    public int PreviewDelay { get; init; }
    public bool Peek { get; init; }
    public int PeekDelay { get; init; }
    /// <summary>Largest magnification in percent while the pointer is over the icons; 0 is off.</summary>
    public int Follow { get; init; }
    public bool NetIcon { get; init; }
    public bool VolIcon { get; init; }
    public bool BatIcon { get; init; }
    public bool Date { get; init; }
    public bool StatusIcons => NetIcon || VolIcon || BatIcon;
    public bool Reserve { get; init; }
    public bool Group { get; init; }
    public bool Divider { get; init; }
    public int LabelSize { get; init; }
    public bool Search { get; init; }
    public bool TaskManager { get; init; }
    public bool Downloads { get; init; }
    public bool RecycleBin { get; init; }
    public bool Seconds { get; init; }
    public bool Battery { get; init; }
    public bool Network { get; init; }
    public bool QuickSettings { get; init; }
    public bool Notifications { get; init; }
    public bool WheelVolume { get; init; }
    public bool HideCovered { get; init; }
    public int ShowDelay { get; init; }
    public int HideDelay { get; init; }
    public int AnimSpeed { get; init; }
    public bool Attention { get; init; }
    public int PreviewSize { get; init; }

    /// <summary>False while the colour follows the Windows theme.</summary>
    public bool ColourSet { get; init; }

    public IReadOnlyList<string> PinnedPaths => PinnedOn ? Pinned.Split('|', StringSplitOptions.RemoveEmptyEntries) : [];

    public bool Vertical => Edge is Edge.Left or Edge.Right;
}
