using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Core.Sandevistan;

/// <summary>
/// Machine-level Sandevistan settings (persisted by the host in <c>GlobalSettings</c>, see
/// docs/INTEGRATION_SESSION_B.md). Timing and look (duration, cooldown, intensity, colours…) are
/// <em>not</em> here: they are the parameters of the Sandevistan effect card, so they live in profiles
/// and presets like every other effect setting.
/// </summary>
public sealed class SandevistanSettings
{
    /// <summary>Register the global activation hotkey. Activation from the UI/tray works either way.</summary>
    public bool HotkeyEnabled { get; set; } = true;

    /// <summary>Activation hotkey. Must differ from the emergency (and pause) hotkey.</summary>
    public HotkeySettings Hotkey { get; set; } = DefaultHotkey();

    /// <summary>Pressing the hotkey while engaged ends Sandevistan early (otherwise the press is ignored).</summary>
    public bool ToggleEndsEarly { get; set; } = true;

    public static HotkeySettings DefaultHotkey() => new()
    {
        Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift,
        Key = "F9",
    };

    public SandevistanSettings Clone() => new()
    {
        HotkeyEnabled = HotkeyEnabled,
        Hotkey = (Hotkey ?? DefaultHotkey()).Clone(),
        ToggleEndsEarly = ToggleEndsEarly,
    };

    /// <summary>
    /// Repairs values loaded from JSON (missing object, empty key) and guarantees the activation hotkey
    /// never shadows a safety hotkey. Returns the same instance.
    /// </summary>
    public SandevistanSettings Sanitize(params HotkeySettings?[] reserved)
    {
        Hotkey ??= DefaultHotkey();
        if (string.IsNullOrWhiteSpace(Hotkey.Key)) Hotkey = DefaultHotkey();
        if (Hotkey.Modifiers == HotkeyModifiers.None) Hotkey.Modifiers = DefaultHotkey().Modifiers; // bare keys would eat game input
        if (!Collides(Hotkey, reserved)) return this;
        foreach (var key in FallbackKeys)
        {
            var candidate = DefaultHotkey();
            candidate.Key = key;
            if (Collides(candidate, reserved)) continue;
            Hotkey = candidate;
            return this;
        }
        HotkeyEnabled = false; // every fallback is taken: never shadow a safety hotkey
        return this;
    }

    private static readonly string[] FallbackKeys = ["F9", "F8", "F7", "Insert"];

    private static bool Collides(HotkeySettings h, HotkeySettings?[] reserved)
    {
        foreach (var r in reserved) if (r is not null && SameCombination(h, r)) return true;
        return false;
    }

    public static bool SameCombination(HotkeySettings a, HotkeySettings b)
        => a.Modifiers == b.Modifiers && string.Equals(a.Key?.Trim(), b.Key?.Trim(), StringComparison.OrdinalIgnoreCase);
}
