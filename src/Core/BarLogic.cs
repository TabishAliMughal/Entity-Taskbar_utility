namespace EntityVerticalTaskbar.Core;

public enum DoubleClickAction { None = 0, ShowDesktop = 1, TaskManager = 2, Start = 3 }

public sealed record RunningApp(long Id, string? ExePath);
public sealed record LayoutEntry(string? PinnedPath, long? WindowId);

public static class PinnedLayout
{
    /// <summary>Pinned apps first in pin order (one entry per open window, or one launcher if none), then unpinned windows in their own order.</summary>
    public static List<LayoutEntry> Merge(IReadOnlyList<string> pinned, IReadOnlyList<RunningApp> running)
    {
        var result = new List<LayoutEntry>();
        var used = new HashSet<long>();
        foreach (var pin in pinned.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var matches = running.Where(r => r.ExePath is not null && string.Equals(r.ExePath, pin, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) result.Add(new(pin, null));
            foreach (var m in matches) { result.Add(new(pin, m.Id)); used.Add(m.Id); }
        }
        result.AddRange(running.Where(r => !used.Contains(r.Id)).Select(r => new LayoutEntry(null, r.Id)));
        return result;
    }
}

/// <summary>One button on the bar: a pinned launcher (no windows) or one or more windows of an app.</summary>
public sealed record BarSlot(string? PinnedPath, IReadOnlyList<long> Windows);

public static class Grouping
{
    /// <summary>Puts entries with the same app key in one slot, at the place of the first. A null key never combines.</summary>
    public static List<BarSlot> Combine(IReadOnlyList<LayoutEntry> entries, Func<long, string?> keyOf, bool combine)
    {
        var slots = new List<BarSlot>();
        var byKey = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (e.WindowId is not long id) { slots.Add(new(e.PinnedPath, [])); continue; }
            var key = combine ? keyOf(id) : null;
            if (key is not null && byKey.TryGetValue(key, out var list)) { list.Add(id); continue; }
            var windows = new List<long> { id };
            if (key is not null) byKey[key] = windows;
            slots.Add(new(e.PinnedPath, windows));
        }
        return slots;
    }

    /// <summary>The app identity of a window. Store apps all share one host process, so they stay separate.</summary>
    public static string? KeyFor(string? exePath) =>
        exePath is null || exePath.EndsWith(@"\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? null : exePath;

    /// <summary>Which window a keyboard activation goes to: the one after the active one, else the first.</summary>
    public static long Next(IReadOnlyList<long> windows, long? active)
    {
        var i = active is long a ? windows.ToList().IndexOf(a) : -1;
        return windows[(i + 1) % windows.Count];
    }
}

/// <summary>Auto-hide with a delay each way: the state changes only after the wish has held for that long.</summary>
public sealed class HideDelayer
{
    long? _since;

    public bool Next(bool hidden, bool wantHidden, long nowMs, int showDelay, int hideDelay)
    {
        if (wantHidden == hidden) { _since = null; return hidden; }
        _since ??= nowMs;
        if (nowMs - _since < (hidden ? showDelay : hideDelay)) return hidden;
        _since = null;
        return wantHidden;
    }
}

public static class NetSpeed
{
    public static string Format(long bytesPerSecond) => bytesPerSecond switch
    {
        < 1024 => "0K",
        < 1000 * 1024 => $"{bytesPerSecond / 1024}K",
        _ => (bytesPerSecond / 1048576.0).ToString(bytesPerSecond < 10 * 1048576 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + "M",
    };
}

public static class Hotkeys
{
    /// <summary>Hotkey digit 1..9 to a zero-based button index, or null when there is no such button.</summary>
    public static int? IndexFor(int digit, int buttonCount) => digit is >= 1 and <= 9 && digit <= buttonCount ? digit - 1 : null;
}

public static class BarSize
{
    /// <summary>Bar thickness (DIPs, without the floating margin) when its inner edge is dragged to the pointer (physical pixels).</summary>
    public static int FromPointer(Edge edge, (int L, int T, int R, int B) bar, (int X, int Y) pointer, double scale, int margin)
    {
        var px = edge switch { Edge.Left => pointer.X - bar.L, Edge.Right => bar.R - pointer.X, Edge.Top => pointer.Y - bar.T, _ => bar.B - pointer.Y };
        var d = FeatureTable.Get("bar.thickness");
        return Math.Clamp((int)Math.Round(px / scale) - margin * 2, d.Min, d.Max);
    }
}

public static class ThumbnailMath
{
    public static (int W, int H) Fit(int srcW, int srcH, int maxW, int maxH)
    {
        if (srcW <= 0 || srcH <= 0) return (maxW, maxH);
        var k = Math.Min((double)maxW / srcW, (double)maxH / srcH);
        k = Math.Min(k, 1.0);
        return (Math.Max(1, (int)(srcW * k)), Math.Max(1, (int)(srcH * k)));
    }

    /// <summary>Top-left of a popup placed on the inner side of the bar, centred on the button and clamped to the monitor.</summary>
    public static (int X, int Y) Place(Edge edge, (int L, int T, int R, int B) button, (int W, int H) popup, (int L, int T, int R, int B) monitor, int gap = 8)
    {
        int x, y;
        switch (edge)
        {
            case Edge.Bottom: x = (button.L + button.R - popup.W) / 2; y = button.T - popup.H - gap; break;
            case Edge.Top: x = (button.L + button.R - popup.W) / 2; y = button.B + gap; break;
            case Edge.Left: x = button.R + gap; y = (button.T + button.B - popup.H) / 2; break;
            default: x = button.L - popup.W - gap; y = (button.T + button.B - popup.H) / 2; break;
        }
        return (Math.Clamp(x, monitor.L, Math.Max(monitor.L, monitor.R - popup.W)), Math.Clamp(y, monitor.T, Math.Max(monitor.T, monitor.B - popup.H)));
    }
}
