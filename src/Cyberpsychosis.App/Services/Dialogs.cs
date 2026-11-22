using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cyberpsychosis.App.Controls;

namespace Cyberpsychosis.App.Services;

/// <summary>Small themed modal dialogs (confirmations and errors).</summary>
public static class Dialogs
{
    public static bool Confirm(string title, string message, string confirmText = "CONFIRM", bool danger = false)
        => Show(title, message, confirmText, "CANCEL", danger);

    public static void Info(string title, string message) => Show(title, message, "OK", null, false);

    private static bool Show(string title, string message, string okText, string? cancelText, bool danger)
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
        var ok = new Button { Content = okText, Style = (Style)res[danger ? "Btn.Primary" : "Btn.Cyan"], MinWidth = 110, IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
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
            Width = 440,
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = title.ToUpperInvariant(), Style = (Style)res["T.Section"] },
                    new TextBlock { Text = message, Style = (Style)res["T.Body"], Foreground = (Brush)res["B.Text"] },
                    buttons,
                },
            },
        };
        panel.MouseLeftButtonDown += (_, _) => { try { win.DragMove(); } catch (InvalidOperationException) { } };
        win.Content = panel;
        return win.ShowDialog() == true;
    }
}
