using System.Windows;
using System.Windows.Controls;

namespace EntityVerticalTaskbar.App.Views;

/// <summary>Message box with the app's theme and backdrop (the Win32 one cannot take them).</summary>
static class GlassDialog
{
    public static Window Create(Window? owner, string text, string title, bool cancel)
    {
        var w = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner is null,
            Owner = owner, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = !cancel, MinWidth = 90 };
        ok.Click += (_, _) => w.DialogResult = true;
        buttons.Children.Add(ok);
        if (cancel) buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) });
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(buttons);
        w.Content = panel;
        w.Loaded += (_, _) => Services.Glass.FadeIn(panel);
        return w;
    }

    /// <summary>True when OK was chosen.</summary>
    public static bool Show(Window? owner, string text, string title = "Entity Vertical Taskbar", bool cancel = false) =>
        Create(owner, text, title, cancel).ShowDialog() == true;
}
