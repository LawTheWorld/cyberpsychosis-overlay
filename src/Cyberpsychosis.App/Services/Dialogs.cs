using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cyberpsychosis.App.Controls;

namespace Cyberpsychosis.App.Services;

/// <summary>Small themed modal dialogs (confirmations and errors).</summary>
public static class Dialogs
{
    public static bool Confirm(string title, string message, string confirmText = "Confirm", bool danger = false)
        => Show(title, message, confirmText, "Cancel", danger);

    public static void Info(string title, string message) => Show(title, message, "OK", null, false);

    /// <summary>Asks for a short text (a name). Returns the trimmed text, or null when cancelled or left empty.</summary>
    public static string? Prompt(string title, string message, string initial = "", string okText = "OK")
    {
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 12, 0, 0), MaxLength = 80 };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return Show(title, message, okText, "Cancel", false, box) && box.Text.Trim() is { Length: > 0 } text ? text : null;
    }

    private static bool Show(string title, string message, string okText, string? cancelText, bool danger, UIElement? extra = null)
    {
        var res = (ResourceDictionary)Application.Current.Resources;
        var owner = Application.Current.MainWindow is { IsVisible: true } mw ? mw : null;
        var win = new Window
        {
            Title = title,
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = owner is null,
            Topmost = owner is null,
        };
        var ok = new Button { Content = okText, Style = (Style)res[danger ? "Btn.Danger" : "Btn.Cyan"], MinWidth = 110, IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => win.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        if (cancelText is not null)
        {
            var cancel = new Button { Content = cancelText, Style = (Style)res["Btn.Ghost"], MinWidth = 90, IsCancel = true };
            buttons.Children.Add(cancel);
        }
        buttons.Children.Add(ok);
        var panel = new ChamferBorder
        {
            Style = (Style)res[danger ? "Panel.Hot" : "Panel"],
            Background = (Brush)res["B.Surface"],
            Padding = new Thickness(24, 20, 24, 20),
            Width = 460,
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = title, Style = (Style)res["T.Heading"] },
                    new TextBlock { Text = message, Style = (Style)res["T.Body"], Foreground = (Brush)res["B.Text"] },
                    extra ?? new Border(),
                    buttons,
                },
            },
        };
        panel.MouseLeftButtonDown += (_, _) => { try { win.DragMove(); } catch (InvalidOperationException) { } };
        win.Content = panel;
        return win.ShowDialog() == true;
    }
}
