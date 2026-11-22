using System.Text.Json.Serialization;

namespace Cyberpsychosis.Core.Model;

/// <summary>Root persisted settings document.</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Name of the profile the current experience was loaded from.</summary>
    public string ActiveProfile { get; set; } = "Neural Interference";

    /// <summary>True when the experience was changed after the profile was applied.</summary>
    public bool ProfileModified { get; set; }

    /// <summary>Everything a preset/profile captures.</summary>
    public ExperienceSettings Experience { get; set; } = new();

    /// <summary>Machine/user-level settings that presets do not override.</summary>
    public GlobalSettings Global { get; set; } = new();
}

/// <summary>The part of the configuration stored in presets.</summary>
public sealed class ExperienceSettings
{
    /// <summary>Global strength multiplier, 0..1. Effective strength = effect strength × master intensity.</summary>
    public double MasterIntensity { get; set; } = 0.5;

    /// <summary>Global frequency multiplier, 0..2 (1 = configured frequencies).</summary>
    public double MasterFrequency { get; set; } = 1.0;

    public InstabilitySettings Instability { get; set; } = new();

    public int MaxSimultaneousEffects { get; set; } = 5;

    /// <summary>Minimum seconds between any two scheduled spawns.</summary>
    public double GlobalCooldownSeconds { get; set; } = 1.5;

    public Dictionary<string, EffectSettings> Effects { get; set; } = new(StringComparer.Ordinal);

    public AudioSettings Audio { get; set; } = new();

    public ExperienceSettings Clone() => new()
    {
        MasterIntensity = MasterIntensity,
        MasterFrequency = MasterFrequency,
        Instability = Instability.Clone(),
        MaxSimultaneousEffects = MaxSimultaneousEffects,
        GlobalCooldownSeconds = GlobalCooldownSeconds,
        Effects = Effects.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal),
        Audio = Audio.Clone(),
    };
}

public enum InstabilityMode { Manual, Progressive, Randomized }

public sealed class InstabilitySettings
{
    public InstabilityMode Mode { get; set; } = InstabilityMode.Manual;
    /// <summary>Manual level, 0..100.</summary>
    public double Level { get; set; } = 25;
    public double ProgressiveStart { get; set; } = 10;
    public double ProgressiveMax { get; set; } = 60;
    public double ProgressiveMinutes { get; set; } = 30;
    public double RandomMin { get; set; } = 10;
    public double RandomMax { get; set; } = 50;
    /// <summary>Average seconds between new random targets.</summary>
    public double RandomChangeSeconds { get; set; } = 45;
    /// <summary>Smoothing time constant for level transitions.</summary>
    public double TransitionSeconds { get; set; } = 6;

    public InstabilitySettings Clone() => (InstabilitySettings)MemberwiseClone();
}

/// <summary>Per-effect configuration. Values are keyed by parameter key (see Effects.ParamKeys).</summary>
public sealed class EffectSettings
{
    public bool Enabled { get; set; }
    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Colors { get; set; } = new(StringComparer.Ordinal);

    public EffectSettings Clone() => new()
    {
        Enabled = Enabled,
        Values = new Dictionary<string, double>(Values, StringComparer.Ordinal),
        Colors = new Dictionary<string, string>(Colors, StringComparer.Ordinal),
    };
}

/// <summary>Persisted audio preferences. The audio engine itself is a Phase 8 item and is not implemented yet.</summary>
public sealed class AudioSettings
{
    public bool Enabled { get; set; }
    public double MasterVolume { get; set; } = 0.2;
    public AudioSettings Clone() => (AudioSettings)MemberwiseClone();
}

public sealed class GlobalSettings
{
    public PerformanceSettings Performance { get; set; } = new();
    public SafetySettings Safety { get; set; } = new();
    public HotkeySettings EmergencyHotkey { get; set; } = new();
    public DisplaySettings Display { get; set; } = new();
    public GeneralSettings General { get; set; } = new();
}

public enum QualityPreset { Low, Balanced, High }

public sealed class PerformanceSettings
{
    /// <summary>Frame rate cap for the overlay renderer (15..144).</summary>
    public int FpsCap { get; set; } = 60;
    /// <summary>Overlay back-buffer resolution scale (0.5..1).</summary>
    public double RenderScale { get; set; } = 1.0;
    public QualityPreset Quality { get; set; } = QualityPreset.Balanced;
    public bool AutoQuality { get; set; } = true;
}

public sealed class SafetySettings
{
    /// <summary>Disables jitter/scrolling and slows animation. Defaults to the Windows animation preference on first run.</summary>
    public bool ReducedMotion { get; set; }
    /// <summary>Opacity cap for any element covering a large part of a display (0.05..0.5).</summary>
    public double MaxLargeAreaOpacity { get; set; } = 0.30;
    /// <summary>Maximum large-area onsets per second. Hard-capped at 3 regardless of setting.</summary>
    public double MaxFlashesPerSecond { get; set; } = 2;
    /// <summary>Automatically stop effects after this many minutes. 0 = no limit.</summary>
    public double SessionLimitMinutes { get; set; } = 120;
    /// <summary>Allows effects that cover a whole display (scanlines, pulses, peripheral interference).</summary>
    public bool AllowScreenWideEffects { get; set; } = true;
}

[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Win = 8 }

public sealed class HotkeySettings
{
    public HotkeyModifiers Modifiers { get; set; } = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift;
    /// <summary>Key name from the virtual-key table (e.g. "F12", "Pause", "End").</summary>
    public string Key { get; set; } = "F12";

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(Key);
        return string.Join("+", parts);
    }

    public HotkeySettings Clone() => (HotkeySettings)MemberwiseClone();
}

public sealed class DisplaySettings
{
    /// <summary>Device names (e.g. \\.\DISPLAY2) excluded from effects. Empty = all displays.</summary>
    public List<string> DisabledMonitors { get; set; } = new();
    /// <summary>Device name of the display used for previews; empty = primary.</summary>
    public string PreviewMonitor { get; set; } = "";
}

public sealed class GeneralSettings
{
    public bool LaunchAtStartup { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    public bool ShowTrayNotifications { get; set; } = true;
    [JsonIgnore] public bool FirstRun { get; set; }
}
