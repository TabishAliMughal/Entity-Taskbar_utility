using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EntityTaskbar.App.Services;
using EntityTaskbar.Core;

namespace EntityTaskbar.App.Views;

public interface IFeatureSource
{
    int Value { get; }
    FeatureStatus Status { get; }
    string? StatusText { get; }
    string ResetText { get; }
    bool CanReset { get; }
    void Set(int value);
    void Reset();
}

/// <summary>A Windows taskbar setting. Untouched, it shows what Windows has now.</summary>
public sealed class GlobalSource(FeatureEngine engine, AppSettings s, FeatureDef f, Action changed) : IFeatureSource
{
    public int Value => s.Features.TryGetValue(f.Id, out var st) && st is { Managed: true, Value: int v } ? v : engine.Effective(f);
    public FeatureStatus Status => engine.Status(f);
    public string? StatusText => Status switch
    {
        FeatureStatus.Blocked => "Blocked by another taskbar tool",
        FeatureStatus.Unavailable => "Windows refused the change. Set it in Windows Settings",
        _ => f.Verified ? null : "Unverified on this build",
    };
    public string ResetText => "Reset";
    public bool CanReset => s.Features.TryGetValue(f.Id, out var st) && st.Managed;
    public void Set(int value)
    {
        engine.Apply(f, value);
        // The latest choice wins: what the custom bars took from here before no longer stands in front of it.
        foreach (var (bar, native) in BarConfig.Follows) if (native == f.Id) s.Bar.Remove(bar);
        changed();
    }
    public void Reset() { engine.RestoreOriginal(f); changed(); }
}

/// <summary>A custom-bar setting for all screens.</summary>
public sealed class SharedSource(AppSettings s, FeatureDef f, Action changed) : IFeatureSource
{
    public int Value => BarConfig.Value(s, null, f.Id);
    public FeatureStatus Status => FeatureStatus.Available;
    public string? StatusText
    {
        get
        {
            var own = s.Monitors.Values.Where(p => p.Features.TryGetValue(f.Id, out var st) && st.Managed).Select(p => p.Name.TrimStart('\\', '.')).ToList();
            return own.Count == 0 ? null : $"{string.Join(", ", own)} has its own value";
        }
    }
    public string ResetText => "Reset";
    public bool CanReset => s.Bar.ContainsKey(f.Id);
    public void Set(int value) { s.Bar[f.Id] = new() { Managed = true, Value = value }; changed(); }
    public void Reset() { s.Bar.Remove(f.Id); changed(); }
}

/// <summary>A setting of one screen; without a choice of its own it follows the one for all screens.</summary>
public sealed class MonitorSource(AppSettings s, MonitorProfile p, FeatureDef f, Action changed) : IFeatureSource
{
    bool Own => p.Features.TryGetValue(f.Id, out var st) && st.Managed;
    public int Value => BarConfig.Value(s, p, f.Id);
    public FeatureStatus Status => FeatureStatus.Available;
    public string? StatusText => !Shared ? null : Own ? "Set for this screen" : "Same as all screens";
    bool Shared => f.Mechanism == Mechanism.CustomBar && f.Id != "bar.enabled";
    public string ResetText => Shared ? "Use global" : "Reset";
    public bool CanReset => Own;
    public void Set(int value) { p.Features[f.Id] = new() { Managed = true, Value = value }; changed(); }
    public void Reset() { p.Features.Remove(f.Id); changed(); }
}

public sealed class FeatureRow : Border
{
    public FeatureDef Def { get; }

    /// <param name="redraw">Called after a reset, so every row shows what now applies.</param>
    public FeatureRow(FeatureDef def, IFeatureSource src, Action redraw)
    {
        Def = def;
        Padding = new Thickness(16, 10, 12, 10); Margin = new Thickness(0, 0, 0, 4); MinHeight = 64;
        Glass.Card(this);
        var g = new Grid();
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(180), GridLength.Auto })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var title = new TextBlock { Text = def.Title, TextWrapping = TextWrapping.Wrap, ToolTip = def.Note ?? def.Title };
        var value = ValueControl(def, src);
        System.Windows.Automation.AutomationProperties.SetName(value, def.Title);
        value.HorizontalAlignment = HorizontalAlignment.Right; value.VerticalAlignment = VerticalAlignment.Center;
        var chip = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var reset = new Button { Content = src.ResetText, MinWidth = 90, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(reset, $"{src.ResetText}: {def.Title}");
        value.IsEnabled = src.Status == FeatureStatus.Available;
        void Show()
        {
            chip.Text = src.StatusText ?? "";
            chip.SetResourceReference(TextBlock.ForegroundProperty, src.Status == FeatureStatus.Available ? "TextFillColorSecondaryBrush" : "SystemFillColorCautionBrush");
            reset.IsEnabled = src.CanReset;
        }
        Show();
        reset.Click += (_, _) => { src.Reset(); redraw(); };
        Wire(value, def, () =>
        {
            var v = Read(value, def);
            // A text box also reports losing focus; that alone is not a choice.
            if (value is TextBox && v == src.Value) return;
            src.Set(v);
            Show();
            value.IsEnabled = src.Status == FeatureStatus.Available;
        });
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        about.Children.Add(title);
        about.Children.Add(chip);
        Grid.SetColumn(value, 1); Grid.SetColumn(reset, 2);
        g.Children.Add(about); g.Children.Add(value); g.Children.Add(reset);
        Child = g;
    }

    static FrameworkElement ValueControl(FeatureDef d, IFeatureSource src)
    {
        var v = src.Value;
        if (d.Id == "bar.theme")
        {
            var themes = new ComboBox { ItemsSource = BarTheme.All, DisplayMemberPath = nameof(BarTheme.Name), Width = 160 };
            themes.SelectedItem = BarTheme.Get(v);
            return themes;
        }
        switch (d.Kind)
        {
            case ValueKind.Bool: return new CheckBox { Content = "On", IsChecked = v != 0, MinWidth = 0 };
            case ValueKind.Enum:
            {
                var cb = new ComboBox { ItemsSource = d.Choices, DisplayMemberPath = nameof(Choice.Label), Width = 160 };
                cb.SelectedItem = d.Choices!.FirstOrDefault(c => c.Value == v) ?? d.Choices![0];
                return cb;
            }
            case ValueKind.Int:
            {
                var s = new Slider { Minimum = d.Min, Maximum = d.Max, Value = Math.Clamp(v, d.Min, d.Max), Width = 150, IsSnapToTickEnabled = true, TickFrequency = 1, AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
                System.Windows.Automation.AutomationProperties.SetName(s, d.Title);
                return s;
            }
            default:
                return new TextBox { Text = "#" + ((uint)v).ToString("X8", CultureInfo.InvariantCulture), Width = 110, ToolTip = "#AARRGGBB" };
        }
    }

    static void Wire(FrameworkElement c, FeatureDef d, Action push)
    {
        switch (c)
        {
            case CheckBox cb: cb.Checked += (_, _) => push(); cb.Unchecked += (_, _) => push(); break;
            case ComboBox co: co.SelectionChanged += (_, _) => push(); break;
            case Slider s: s.ValueChanged += (_, _) => push(); break;
            case TextBox t: t.LostFocus += (_, _) => push(); break;
        }
    }

    static int Read(FrameworkElement c, FeatureDef d) => c switch
    {
        CheckBox cb => cb.IsChecked == true ? 1 : 0,
        ComboBox co => co.SelectedItem is BarTheme t ? t.Id : ((Choice)co.SelectedItem).Value,
        Slider s => (int)s.Value,
        TextBox t => uint.TryParse(t.Text.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u) ? (int)u : d.WindowsDefault,
        _ => d.WindowsDefault,
    };
}
