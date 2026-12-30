using System.Text.Json;

namespace EntityTaskbar.Core;

public sealed class FeatureState
{
    public bool Managed { get; set; }
    public int? Value { get; set; }
    public int? SavedOriginal { get; set; }
    public bool HasSavedOriginal { get; set; }
}

public sealed class MonitorProfile
{
    public string Name { get; set; } = "";
    public Dictionary<string, FeatureState> Features { get; set; } = new();
    public List<string> Pinned { get; set; } = new();
}

public sealed class AppSettings
{
    public const int CurrentVersion = 2;
    public int Version { get; set; } = CurrentVersion;
    public bool CustomEverywhere { get; set; }
    public bool AllWindows { get; set; }
    public bool PrimaryOnly { get; set; }
    public bool Autostart { get; set; }
    public bool RestoreOnExit { get; set; } = true;
    public bool FirstRunDone { get; set; }
    public bool? NativePositionSupported { get; set; }
    public Dictionary<string, FeatureState> Features { get; set; } = new();
    public Dictionary<string, MonitorProfile> Monitors { get; set; } = new();
    /// <summary>Custom-bar choices for all screens; a screen's own profile overrides them.</summary>
    public Dictionary<string, FeatureState> Bar { get; set; } = new();

    public FeatureState State(string id) => Features.TryGetValue(id, out var s) ? s : Features[id] = new();
    public MonitorProfile Profile(string monitorId) => Monitors.TryGetValue(monitorId, out var p) ? p : Monitors[monitorId] = new();
}

/// <summary>Carries the data of the app's former name into its new folder. The old folder is left alone.</summary>
public static class Rename
{
    public const string OldName = "EntityVerticalTaskbar", Name = "EntityTaskbar";

    /// <summary>Copies when the new folder has no settings yet, or the old app has saved since (the user went back to it for a while).</summary>
    public static void CarryOver(string oldDir, string newDir)
    {
        var from = Path.Combine(oldDir, "settings.json");
        var to = Path.Combine(newDir, "settings.json");
        if (!File.Exists(from) || (File.Exists(to) && File.GetLastWriteTimeUtc(from) <= File.GetLastWriteTimeUtc(to))) return;
        Directory.CreateDirectory(newDir);
        foreach (var file in Directory.GetFiles(oldDir)) File.Copy(file, Path.Combine(newDir, Path.GetFileName(file)), true);
    }
}

public sealed class SettingsStore(string path)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string Path { get; } = path;

    public AppSettings Load()
    {
        if (!File.Exists(Path)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path)) ?? throw new JsonException();
            return Migrate(s);
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            File.Copy(Path, Path + ".corrupt", true);
            return new();
        }
    }

    static AppSettings Migrate(AppSettings s)
    {
        if (s.Version > AppSettings.CurrentVersion) return s;
        if (s.Version < 2) ShareBarChoices(s);
        s.Version = AppSettings.CurrentVersion;
        return s;
    }

    // v1 kept every bar choice per screen. The fullest screen's choices become the ones for all screens,
    // and only what differs on another screen stays as its own.
    static void ShareBarChoices(AppSettings s)
    {
        static bool Shared(KeyValuePair<string, FeatureState> f) => f.Key.StartsWith("bar.", StringComparison.Ordinal) && f.Key != "bar.enabled" && f.Value is { Managed: true, Value: int };
        var main = s.Monitors.Values.OrderByDescending(p => p.Features.Count(Shared)).FirstOrDefault();
        if (main is null) return;
        foreach (var (id, st) in main.Features.Where(Shared)) s.Bar[id] = new() { Managed = true, Value = st.Value };
        foreach (var p in s.Monitors.Values)
            foreach (var id in p.Features.Where(Shared).Where(f => s.Bar.TryGetValue(f.Key, out var g) && g.Value == f.Value.Value).Select(f => f.Key).ToList())
                p.Features.Remove(id);
    }

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
        if (File.Exists(Path)) File.Replace(tmp, Path, null); else File.Move(tmp, Path);
    }
}
