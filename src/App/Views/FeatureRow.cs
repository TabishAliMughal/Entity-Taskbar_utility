using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EntityVerticalTaskbar.App.Services;
using EntityVerticalTaskbar.Core;

namespace EntityVerticalTaskbar.App.Views;

public interface IFeatureSource
{
    bool Managed { get; }
    int Value { get; }
    FeatureStatus Status { get; }
    string? StatusText { get; }
    void Set(bool managed, int value);
    void Reset();
}

public sealed class GlobalSource(FeatureEngine engine, AppSettings s, FeatureDef f, Action changed) : IFeatureSource
{
    public bool Managed => s.Features.TryGetValue(f.Id, out var st) && st.Managed;
    public int Value => Managed && s.Features[f.Id].Value is int v ? v : engine.Effective(f);
    public FeatureStatus Status => engine.Status(f);
    public string? StatusText => Status switch
    {
        FeatureStatus.Blocked => "Blocked by another taskbar tool",
        FeatureStatus.Unavailable => "Windows refused the change. Set it in Windows Settings",
        _ => f.Verified ? null : "Unverified on this build",
    };
    public void Set(bool managed, int value)
    {
        if (managed) engine.Apply(f, value); else engine.RestoreOriginal(f);
        changed();
    }
    public void Reset() { engine.RestoreOriginal(f); changed(); }
}

public sealed class MonitorSource(MonitorProfile p, FeatureDef f, Action changed) : IFeatureSource
{
    public bool Managed => p.Features.TryGetValue(f.Id, out var st) && st.Managed;
    public int Value => p.Features.TryGetValue(f.Id, out var st) && st is { Managed: true, Value: int v } ? v : f.WindowsDefault;
    public FeatureStatus Status => FeatureStatus.Available;
    public string? StatusText => null;
    public void Set(bool managed, int value)
    {
        var st = p.Features.TryGetValue(f.Id, out var x) ? x : p.Features[f.Id] = new();
        st.Managed = managed; st.Value = managed ? value : null;
        changed();
    }
    public void Reset() { p.Features.Remove(f.Id); changed(); }
}

public sealed class FeatureRow : Border
{
    public FeatureDef Def { get; }
    bool _loading;

    public FeatureRow(FeatureDef def, IFeatureSource src)
    {
        Def = def;
        Padding = new Thickness(16, 10, 12, 10); Margin = new Thickness(0, 0, 0, 4); MinHeight = 64;
        Glass.Card(this);
        var g = new Grid();
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(180), GridLength.Auto, GridLength.Auto })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var managed = new CheckBox { Content = "Let Entity manage this", VerticalAlignment = VerticalAlignment.Center, IsChecked = src.Managed, Margin = new Thickness(12, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(managed, $"Let Entity manage {def.Title}");
        var title = new TextBlock { Text = def.Title, TextWrapping = TextWrapping.Wrap, ToolTip = def.Note ?? def.Title };
        var value = ValueControl(def, src, () => _loading);
        value.HorizontalAlignment = HorizontalAlignment.Right; value.VerticalAlignment = VerticalAlignment.Center;
        var chip = new TextBlock { Text = src.StatusText ?? "", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        chip.SetResourceReference(TextBlock.ForegroundProperty, src.Status == FeatureStatus.Available ? "TextFillColorSecondaryBrush" : "SystemFillColorCautionBrush");
        var reset = new Button { Content = "Reset", VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(reset, $"Reset {def.Title}");
        var available = src.Status == FeatureStatus.Available;
        managed.IsEnabled = available; value.IsEnabled = available && src.Managed;
        managed.Checked += (_, _) => { value.IsEnabled = true; Push(); };
        managed.Unchecked += (_, _) => { value.IsEnabled = false; if (!_loading) src.Set(false, 0); };
        reset.Click += (_, _) => { src.Reset(); _loading = true; managed.IsChecked = false; _loading = false; value.IsEnabled = false; };
        void Push()
        {
            if (_loading || managed.IsChecked != true) return;
            src.Set(true, Read(value, def));
            if (src.Status == FeatureStatus.Available) return;
            _loading = true; managed.IsChecked = false; _loading = false;
            managed.IsEnabled = value.IsEnabled = false;
            chip.Text = src.StatusText; chip.Foreground = Brushes.OrangeRed;
        }
        Wire(value, def, Push);
        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        about.Children.Add(title);
        about.Children.Add(new TextBlock { Text = def.Scope switch { Scope.Global => "All monitors", Scope.PerMonitor => "This monitor", _ => "Custom bar, this monitor" }, FontSize = 12, Opacity = 0.65 });
        about.Children.Add(chip);
        Grid.SetColumn(value, 1); Grid.SetColumn(managed, 2); Grid.SetColumn(reset, 3);
        g.Children.Add(about); g.Children.Add(value); g.Children.Add(managed); g.Children.Add(reset);
        Child = g;
    }

    static FrameworkElement ValueControl(FeatureDef d, IFeatureSource src, Func<bool> _)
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
