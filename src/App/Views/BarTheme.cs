using System.Collections;
using System.Globalization;
using System.Resources;
using System.Windows;
using System.Windows.Media;

namespace EntityVerticalTaskbar.App.Views;

/// <summary>A bar theme is one XAML file in Views/Themes; every file there is picked up by itself.</summary>
public sealed record BarTheme(int Id, string Name, ResourceDictionary Look)
{
    static IReadOnlyList<BarTheme>? _all;
    public static IReadOnlyList<BarTheme> All => _all ??= Load();

    public static BarTheme Get(int id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    /// <summary>Draws the window backdrop (blur). Without it the theme paints its own translucent fill.</summary>
    public bool Blur => (bool)Look["Theme.Blur"];
    public bool Pill => (bool)Look["Theme.Pill"];
    public double Alpha => (double)Look["Theme.Alpha"];
    public double Speed => (double)Look["Theme.Speed"];
    public double RimThickness => (double)Look["Theme.RimThickness"];
    public Brush? Sheen => Look["Theme.Sheen"] as Brush;
    public Brush? Depth => Look["Theme.Depth"] as Brush;
    public Brush? Rim => Look["Theme.Rim"] as Brush;

    static List<BarTheme> Load()
    {
        var assembly = typeof(BarTheme).Assembly;
        var name = assembly.GetName().Name;
        var resources = new ResourceManager(name + ".g", assembly).GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
        return resources.Cast<DictionaryEntry>().Select(e => (string)e.Key)
            .Where(k => k.StartsWith("views/themes/", StringComparison.Ordinal) && k.EndsWith(".baml", StringComparison.Ordinal))
            .Select(k => (ResourceDictionary)Application.LoadComponent(new Uri($"/{name};component/{k[..^5]}.xaml", UriKind.Relative)))
            .Select(d => new BarTheme((int)d["Theme.Id"], (string)d["Theme.Name"], d))
            .OrderBy(t => t.Id).ToList();
    }
}
