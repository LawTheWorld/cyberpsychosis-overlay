using System.Text.Json.Serialization;
using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Sandevistan;

namespace Cyberpsychosis.Core.Model;

/// <summary>Root persisted settings document.</summary>
public sealed class AppSettings
{
    /// <summary>5: audio moved out of the visual profile into <see cref="Audio"/> (v0.11).</summary>
    public const int CurrentSchemaVersion = 6;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Name of the profile the current experience was loaded from.</summary>
    public string ActiveProfile { get; set; } = "MEDIUM";

    /// <summary>True when the experience was changed after the profile was applied.</summary>
    public bool ProfileModified { get; set; }

    /// <summary>The visual profile: everything a preset/profile captures (visual behaviour only — never audio).</summary>
    public ExperienceSettings Experience { get; set; } = new();

    /// <summary>
    /// Global audio preferences. Independent of visual profiles: applying, resetting, saving or importing a profile never
    /// reads or writes this object. Temporary audio automation is a runtime modifier and never mutates it.
    /// Null only while reading a pre-v5 file (migrated by <see cref="Settings.SettingsStore.Sanitize"/>).
    /// </summary>
    public GlobalAudioSettings Audio { get; set; } = new();

    /// <summary>Machine/user-level settings that presets do not override.</summary>
    public GlobalSettings Global { get; set; } = new();

    /// <summary>
    /// User-authored episodes (Episode Studio). Shared by every profile: a profile's timeline or its episode
    /// scheduling can use any of them by id. Missing in old JSON → empty.
    /// </summary>
    public List<CustomEpisode> CustomEpisodes { get; set; } = new();

    /// <summary>
    /// Switches the visual profile: only <see cref="Experience"/> (and the profile bookkeeping) change. <see cref="Audio"/>,
    /// <see cref="Global"/> and the episode library are untouched — the same object instances stay in place, so nothing
    /// that listens to them (the music player, the audio engine) reloads or restarts.
    /// </summary>
    public void ApplyVisualProfile(string name, ExperienceSettings experience)
    {
        Experience = experience.Clone(); // Clone drops any legacy audio a pre-v0.11 profile file still carries
        ActiveProfile = name;
        ProfileModified = false;
    }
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

    /// <summary>
    /// Legacy only (profiles and settings written before v0.11 stored audio here). Read for migration, never applied when a
    /// profile is switched, and never written back (<see cref="Clone"/> drops it, null is omitted from JSON).
    /// </summary>
    [JsonPropertyName("audio")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GlobalAudioSettings? LegacyAudio { get; set; }

    /// <summary>Coordinated multi-stage events run by the anomaly director.</summary>
    public EventSettings Events { get; set; } = new();

    /// <summary>Screen coverage, 0.1..1: scales the size of regions that effects corrupt.</summary>
    public double Coverage { get; set; } = 0.5;

    /// <summary>Cyberpsychosis episodes (data-driven multi-effect sequences). Missing in old JSON → disabled.</summary>
    public EpisodeSettings Episodes { get; set; } = new();

    /// <summary>Intensity automation (master / per-effect curves, Sandevistan, episodes, audio cues, recovery).</summary>
    public Timeline.IntensityTimeline Timeline { get; set; } = new();

    /// <summary>Automatic Sandevistan scheduling (activation mode, frequency, cooldowns). Missing in old JSON → Manual.</summary>
    public SandevistanAutoSettings SandevistanAuto { get; set; } = new();

    public ExperienceSettings Clone() => new()
    {
        MasterIntensity = MasterIntensity,
        MasterFrequency = MasterFrequency,
        Instability = Instability.Clone(),
        MaxSimultaneousEffects = MaxSimultaneousEffects,
        GlobalCooldownSeconds = GlobalCooldownSeconds,
        Effects = Effects.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal),
        Events = Events.Clone(),
        Coverage = Coverage,
        Episodes = (Episodes ?? new EpisodeSettings()).Clone(),
        Timeline = (Timeline ?? new Timeline.IntensityTimeline()).Clone(),
        SandevistanAuto = (SandevistanAuto ?? new()).Clone(),
    };
}

/// <summary>Settings for the anomaly director's coordinated events.</summary>
public sealed class EventSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Average events per minute at instability 50 and master frequency 100%.</summary>
    public double Frequency { get; set; } = 0.6;
    /// <summary>Strength multiplier (0.2..1.5) for effects spawned by an event.</summary>
    public double Intensity { get; set; } = 0.8;
    /// <summary>Highest template complexity allowed (1..4). Higher tiers run more stages and effects.</summary>
    public int Complexity { get; set; } = 2;
    /// <summary>Breakdown pacing: calm → escalation → breakdown → sudden stabilisation, repeating.</summary>
    public bool Pacing { get; set; }

    public EventSettings Clone() => (EventSettings)MemberwiseClone();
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

/// <summary>
/// Global audio preferences (one set for the whole app, shared by every visual profile). Off by default; conservative
/// volume; a limiter keeps output below −1 dBFS. Windows' own volume is never changed — all gain is applied inside the
/// app's mixer. Runtime automation (ducking, takeovers, Sandevistan) is layered on top and never written here.
/// </summary>
public sealed class GlobalAudioSettings : IJsonOnDeserializing
{
    public bool Enabled { get; set; }
    /// <summary>0..1 (linear gain of the app's mix).</summary>
    public double MasterVolume { get; set; } = 0.2;
    /// <summary>Quiet mode: −12 dB, fewer voices, longer cooldowns.</summary>
    public bool QuietMode { get; set; }
    /// <summary>Maximum simultaneous voices (2..24).</summary>
    public int MaxVoices { get; set; } = 10;
    /// <summary>Minimum time between two sounds of the same cue (ms, 30..2000).</summary>
    public double CooldownMs { get; set; } = 120;
    /// <summary>Random pitch/level variation 0..1 (0 = always identical playback rate and level).</summary>
    public double Variation { get; set; } = 0.5;
    /// <summary>Optional quiet background texture (off by default; never forced in games).</summary>
    public bool Atmosphere { get; set; }
    /// <summary>Sound pack id: "library" (bundled ElevenLabs-generated library, default for new profiles) or "original"
    /// (synthesised pack). Saved profiles keep their stored value; the app falls back to "original" if the library is missing.</summary>
    public string SoundPack { get; set; } = "library";
    /// <summary>Category name → volume 0..1.5 (missing = 1).</summary>
    public Dictionary<string, double> CategoryVolumes { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Effect id → volume 0..1.5 (missing = 1; 0 silences that effect's sound).</summary>
    public Dictionary<string, double> EffectVolumes { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, EffectSoundReview> SoundReviews { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Cue id → imported clip id (replaces the generated sound for that cue).</summary>
    public Dictionary<string, string> CueAssignments { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Which sources play (effects only / adaptive ambience / custom music / hybrid / muted).</summary>
    public AudioMode Mode { get; set; } = AudioMode.Hybrid;
    // Settings written before audio modes existed played only effect sounds.
    void IJsonOnDeserializing.OnDeserializing() => Mode = AudioMode.EffectsOnly;
    /// <summary>Bus levels and ducking for the hybrid mixer.</summary>
    public AudioMixSettings Mix { get; set; } = new();
    /// <summary>Adaptive ambient soundtrack behaviour.</summary>
    public AmbientSettings Ambient { get; set; } = new();
    /// <summary>Real-time music distortion synchronised with the visuals.</summary>
    public MusicDistortionSettings Distortion { get; set; } = new();
    /// <summary>Reactive music volume: dips and instability that follow the visuals (runtime modifier over the music slider).</summary>
    public ReactiveMusicSettings Reactive { get; set; } = new();
    /// <summary>CYBERPSYCHO music takeover: ambience steps aside so the user's song leads during major breakdowns.</summary>
    public MusicTakeoverSettings Takeover { get; set; } = new();
    /// <summary>How music and ambience follow a Sandevistan engagement (manual or automatic).</summary>
    public SandevistanAudioSettings Sandevistan { get; set; } = new();
    /// <summary>Output device and buffer.</summary>
    public AudioOutputSettings Output { get; set; } = new();
    /// <summary>Music player state: playlist, last song, shuffle, repeat (file references only).</summary>
    public MusicPlayerSettings Player { get; set; } = new();
    /// <summary>Per-band ambient soundtrack replacements (local file references, never copied).</summary>
    public AmbientTrackSettings AmbientTracks { get; set; } = new();

    public GlobalAudioSettings Clone() => new()
    {
        Enabled = Enabled, MasterVolume = MasterVolume, QuietMode = QuietMode, MaxVoices = MaxVoices, CooldownMs = CooldownMs,
        Variation = Variation, Atmosphere = Atmosphere, SoundPack = SoundPack, Mode = Mode,
        Mix = (Mix ?? new()).Clone(), Ambient = (Ambient ?? new()).Clone(), Distortion = (Distortion ?? new()).Clone(),
        Reactive = (Reactive ?? new()).Clone(), Takeover = (Takeover ?? new()).Clone(), Sandevistan = (Sandevistan ?? new()).Clone(),
        Output = (Output ?? new()).Clone(), Player = (Player ?? new()).Clone(), AmbientTracks = (AmbientTracks ?? new()).Clone(),
        CategoryVolumes = new(CategoryVolumes ?? new(), StringComparer.Ordinal),
        EffectVolumes = new(EffectVolumes ?? new(), StringComparer.Ordinal),
        SoundReviews = new(SoundReviews ?? new(), StringComparer.Ordinal),
        CueAssignments = new(CueAssignments ?? new(), StringComparer.Ordinal),
    };

    public GlobalAudioSettings Sanitize()
    {
        static double C(double v, double lo, double hi, double fb) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fb;
        MasterVolume = C(MasterVolume, 0, 1, 0.2);
        MaxVoices = Math.Clamp(MaxVoices, 2, 24);
        CooldownMs = C(CooldownMs, 30, 2000, 120);
        Variation = C(Variation, 0, 1, 0.5);
        SoundPack = string.IsNullOrWhiteSpace(SoundPack) ? "original" : SoundPack;
        CategoryVolumes = new((CategoryVolumes ?? new()).Where(kv => kv.Key is not null).ToDictionary(kv => kv.Key, kv => C(kv.Value, 0, 1.5, 1)), StringComparer.Ordinal);
        EffectVolumes = new((EffectVolumes ?? new()).Where(kv => kv.Key is not null).ToDictionary(kv => kv.Key, kv => C(kv.Value, 0, 1.5, 1)), StringComparer.Ordinal);
        SoundReviews = (SoundReviews ?? new()).Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key,
            kv => kv.Value with { Frequency = C(kv.Value.Frequency, 0, 1, 1) }, StringComparer.Ordinal);
        CueAssignments = new((CueAssignments ?? new()).Where(kv => kv.Key is not null && !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal);
        if (!Enum.IsDefined(Mode)) Mode = AudioMode.EffectsOnly;
        Mix = (Mix ?? new()).Sanitize();
        Ambient = (Ambient ?? new()).Sanitize();
        Distortion = (Distortion ?? new()).Sanitize();
        Reactive = (Reactive ?? new()).Sanitize();
        Takeover = (Takeover ?? new()).Sanitize();
        Sandevistan = (Sandevistan ?? new()).Sanitize();
        Output = (Output ?? new()).Sanitize();
        Player = (Player ?? new()).Sanitize();
        AmbientTracks = (AmbientTracks ?? new()).Sanitize();
        return this;
    }

    /// <summary>Simple-mode switch: is the user's music part of the mix? Derived from <see cref="Mode"/> (one source of truth).</summary>
    [JsonIgnore]
    public bool MusicOn
    {
        get => Mode.HasMusic();
        set => Mode = AudioModes.Compose(value, AmbientOn);
    }

    /// <summary>Simple-mode switch: is the adaptive ambience part of the mix? Derived from <see cref="Mode"/>.</summary>
    [JsonIgnore]
    public bool AmbientOn
    {
        get => Mode.HasAmbience();
        set => Mode = AudioModes.Compose(MusicOn, value);
    }
}

public sealed class GlobalSettings
{
    public PerformanceSettings Performance { get; set; } = new();
    public SafetySettings Safety { get; set; } = new();
    public HotkeySettings EmergencyHotkey { get; set; } = new();
    /// <summary>Global pause/resume hotkey. Optional: if it is taken by another app, pausing stays available in the UI and tray.</summary>
    public HotkeySettings PauseHotkey { get; set; } = new() { Key = "F10" };
    public DisplaySettings Display { get; set; } = new();
    public GeneralSettings General { get; set; } = new();
    /// <summary>Sandevistan activation hotkey and behaviour (timing/look live in the effect card).</summary>
    public SandevistanSettings Sandevistan { get; set; } = new();
    /// <summary>Gaming Mode: automatic adjustments while a borderless-fullscreen app (typically a game) has focus.</summary>
    public GamingSettings Gaming { get; set; } = new();
    /// <summary>Frame source for frame-based effects (procedural, custom image or consented live capture). Global, never part of a profile.</summary>
    public FrameSourceSettings FrameSource { get; set; } = new();
    // Schema <= 4 kept these three here; v5 moved them into AppSettings.Audio. Read for migration, never written.
    [JsonPropertyName("audioOutput"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioOutputSettings? LegacyAudioOutput { get; set; }
    [JsonPropertyName("music"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MusicPlayerSettings? LegacyMusic { get; set; }
    [JsonPropertyName("ambientTracks"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AmbientTrackSettings? LegacyAmbientTracks { get; set; }
}

/// <summary>
/// Gaming Mode. Detection uses only the foreground window's bounds (window tracking must be on). Nothing about the game
/// is read, injected or changed: these rules only change what CYBERPSYCHOSIS itself draws and plays.
/// </summary>
public sealed class GamingSettings
{
    /// <summary>Apply the adjustments below while a borderless-fullscreen app is in the foreground. Off by default.</summary>
    public bool AutoSwitch { get; set; }
    /// <summary>Master intensity multiplier while gaming (0.1–1).</summary>
    public double IntensityScale { get; set; } = 0.7;
    /// <summary>Spawn frequency multiplier while gaming (0.1–1).</summary>
    public double FrequencyScale { get; set; } = 0.6;
    /// <summary>Suppress effects that cover a whole display while gaming (the manual Sandevistan is exempt).</summary>
    public bool BlockScreenWide { get; set; } = true;
    /// <summary>Overlay frame-rate cap while gaming (15–144); 0 = keep the normal cap.</summary>
    public int FpsCap { get; set; }
    /// <summary>Force the audio engine's quiet mode while gaming.</summary>
    public bool QuietAudio { get; set; } = true;
    /// <summary>Stop drawing entirely while an exclusive-fullscreen D3D app or presentation mode is active.</summary>
    public bool YieldToExclusiveFullscreen { get; set; } = true;

    public GamingSettings Clone() => (GamingSettings)MemberwiseClone();

    public GamingSettings Sanitize()
    {
        IntensityScale = double.IsFinite(IntensityScale) ? Math.Clamp(IntensityScale, 0.1, 1) : 0.7;
        FrequencyScale = double.IsFinite(FrequencyScale) ? Math.Clamp(FrequencyScale, 0.1, 1) : 0.6;
        FpsCap = FpsCap <= 0 ? 0 : Math.Clamp(FpsCap, 15, 144);
        return this;
    }
}

/// <summary>Legacy (schema 1) quality preset; migrated to <see cref="PerformanceSettings.VisualQuality"/>.</summary>
public enum QualityPreset { Low, Balanced, High }

/// <summary>Machine-level rendering settings. Independent of profiles and of effect intensity.</summary>
public sealed class PerformanceSettings
{
    /// <summary>Frame rate cap for the overlay renderer (15..144).</summary>
    public int FpsCap { get; set; } = 60;
    /// <summary>Visual Quality slider, 0–100 (PERFORMANCE / BALANCED / HIGH / ULTRA / CINEMATIC). Controls fidelity only.</summary>
    public double VisualQuality { get; set; } = 70;
    /// <summary>Adaptive quality: lower rendering fidelity (and, as a last resort, density) when frames get expensive.</summary>
    public bool AutoQuality { get; set; } = true;

    /// <summary>When true the values below replace the ones derived from <see cref="VisualQuality"/>.</summary>
    public bool AdvancedGraphics { get; set; }
    /// <summary>Overlay back-buffer resolution scale (0.5..1). Used only with <see cref="AdvancedGraphics"/>.</summary>
    public double RenderScale { get; set; } = 1.0;
    public Rendering.AntiAliasingMode AntiAliasing { get; set; } = Rendering.AntiAliasingMode.X4;
    /// <summary>Grain/noise fidelity of smooth effects, 0–100.</summary>
    public double ShaderQuality { get; set; } = 70;
    /// <summary>Fragments, shards, slices and particles per effect, 0–100.</summary>
    public double ParticleDetail { get; set; } = 80;
    /// <summary>Afterimage / echo / trail samples (Sandevistan, temporal effects), 0–100.</summary>
    public double TemporalQuality { get; set; } = 80;
    public bool Dither { get; set; } = true;

    /// <summary>Schema 1 only; read for migration, never written back.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public QualityPreset? Quality { get; set; }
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
    /// <summary>Longest selectable session (24 h). 0 = unlimited.</summary>
    public const double MaxSessionMinutes = 24 * 60;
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
    /// <summary>Master switch: let Discord / screen shares show the effects (see docs/SCREEN_SHARING.md).</summary>
    public bool ShowEffectsInScreenShares { get; set; }
    /// <summary>How shares receive the effects (Advanced). EntireScreen: overlays become eligible for display capture.
    /// StreamView: additionally opens a window showing desktop + effects, for application-window shares.</summary>
    public StreamingMode StreamingMode { get; set; } = StreamingMode.EntireScreen;
    /// <summary>Device name of the display the Stream View mirrors; empty = primary.</summary>
    public string StreamViewDisplay { get; set; } = "";
    /// <summary>Device names (e.g. \\.\DISPLAY2) excluded from effects. Empty = all displays.</summary>
    public List<string> DisabledMonitors { get; set; } = new();
    /// <summary>Device name of the display used for previews; empty = primary.</summary>
    public string PreviewMonitor { get; set; } = "";
    /// <summary>Read visible window positions (bounds only) so effects can attach to windows and detect borderless-fullscreen apps.</summary>
    public bool TrackWindows { get; set; } = true;
}

public sealed class GeneralSettings
{
    public bool LaunchAtStartup { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    public bool ShowTrayNotifications { get; set; } = true;
    /// <summary>Profile applied at launch. Empty = restore the last session's settings (including unsaved edits).</summary>
    public string StartupProfile { get; set; } = "";
    /// <summary>Write edits straight into the active custom profile (debounced). Built-in profiles are never modified.</summary>
    public bool AutoSaveCustomProfiles { get; set; } = true;
    /// <summary>
    /// UI only: show every page and detailed control (true) or the Simple Mode subset (false, default for new
    /// installs). Never changes the configuration itself — hidden settings keep their values and keep working.
    /// </summary>
    public bool AdvancedMode { get; set; }
    /// <summary>UI only: effect ids pinned as favourites in the Effects library (global, not part of a profile).</summary>
    public List<string> FavoriteEffects { get; set; } = new();
    [JsonIgnore] public bool FirstRun { get; set; }
}
