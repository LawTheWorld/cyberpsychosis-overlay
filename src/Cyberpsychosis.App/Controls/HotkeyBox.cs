using System.Windows.Controls;
using System.Windows.Input;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Platform.Windows;

namespace Cyberpsychosis.App.Controls;

/// <summary>Read-only text box that captures a key combination when focused.</summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly System.Windows.DependencyProperty HotkeyProperty = System.Windows.DependencyProperty.Register(
        nameof(Hotkey), typeof(HotkeySettings), typeof(HotkeyBox),
        new System.Windows.FrameworkPropertyMetadata(null, System.Windows.FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((HotkeyBox)d).Text = e.NewValue?.ToString() ?? ""));

    public HotkeySettings? Hotkey { get => (HotkeySettings?)GetValue(HotkeyProperty); set => SetValue(HotkeyProperty, value); }

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Cursor = Cursors.Hand;
        ToolTip = "Click, then press the new combination (at least one of Ctrl/Alt/Shift/Win plus a key).";
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        var name = KeyTable.NameForVirtualKey(vk);
        if (name is null || mods == HotkeyModifiers.None)
        {
            Text = "Use Ctrl/Alt/Shift/Win + a key";
            return;
        }
        Hotkey = new HotkeySettings { Modifiers = mods, Key = name };
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Text = Hotkey?.ToString() ?? "";
    }
}
