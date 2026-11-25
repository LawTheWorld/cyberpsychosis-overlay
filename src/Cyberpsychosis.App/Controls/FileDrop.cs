using System.Windows;
using System.Windows.Input;

namespace Cyberpsychosis.App.Controls;

/// <summary>
/// Attached drag-and-drop for files/folders from Explorer: <c>c:FileDrop.Command="{Binding ImportDroppedCommand}"</c>.
/// The command receives the dropped paths (string[]). Only reads paths; nothing is copied by the behaviour itself.
/// </summary>
public static class FileDrop
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(FileDrop), new PropertyMetadata(null, OnChanged));

    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, ICommand? v) => d.SetValue(CommandProperty, v);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        el.AllowDrop = e.NewValue is not null;
        el.DragOver -= OnDragOver;
        el.Drop -= OnDrop;
        if (e.NewValue is null) return;
        el.DragOver += OnDragOver;
        el.Drop += OnDrop;
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        if (sender is not DependencyObject d || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var cmd = GetCommand(d);
        if (cmd?.CanExecute(files) == true) cmd.Execute(files);
        e.Handled = true;
    }
}
