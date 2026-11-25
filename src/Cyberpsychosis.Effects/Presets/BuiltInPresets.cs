using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Effects.Presets;

/// <summary>
/// The four official intensity presets. They are read-only: edits go into the working configuration
/// (marked "modified") or into user profiles, so the factory definitions are never overwritten.
/// Each tier changes strength, frequency, burst length, density, coverage, concurrency, event complexity,
/// shader parameters and how often neural warnings appear — not just one master slider.
/// </summary>
public static class BuiltInPresets
{
    public const string Low = "LOW";
    public const string Medium = "MEDIUM";
    public const string High = "HIGH";
    public const string Cyberpsycho = "CYBERPSYCHO";
    public const string Default = Medium;

    public static readonly IReadOnlyList<string> Names = [Low, Medium, High, Cyberpsycho];

    /// <summary>Maps preset names from earlier builds to the closest official preset.</summary>
    public static string? MigrateLegacyName(string? name) => name switch
    {
        "Stable Chrome" => Low,
        // "Custom" is no longer migrated: it is now the blank creative template.
        "Neural Interference" => Medium,
        "Edgerunner" or "Cyberpsychosis" => High,
        "Critical Breakdown" => Cyberpsycho,
        _ => null,
    };

    /// <summary>Presets that require explicit confirmation before applying (high intensity).</summary>
    public static bool IsHighIntensity(ExperienceSettings e)
        => e.MasterIntensity >= 0.85 || MaxLevel(e.Instability) > 70;

    private static double MaxLevel(InstabilitySettings i) => i.Mode switch
    {
        InstabilityMode.Progressive => Math.Max(i.ProgressiveStart, i.ProgressiveMax),
        InstabilityMode.Randomized => Math.Max(i.RandomMin, i.RandomMax),
        _ => i.Level,
    };

    public static IReadOnlyList<Profile> Create(EffectRegistry registry) =>
    [
        Make(registry, Low, "Subtle background interference. Small, rare glitches and minor RGB separation; the desktop stays mostly normal.",
            master: 0.20, freq: 0.6, maxSim: 2, cooldown: 2.5, coverage: 0.25,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 10 },
            events: new EventSettings { Enabled = true, Frequency = 0.15, Intensity = 0.6, Complexity = 1 },
            tweak: e =>
            {
                Set(e, RgbDesyncEffect.Id, true, 0.35, 3, 0.4, ("displacement", 8), ("slices", 4));
                Set(e, BlockCorruptionEffect.Id, true, 0.3, 2, 0.4, ("blockSize", 10), ("clusters", 4));
                Set(e, BorderInstabilityEffect.Id, true, 0.35, 2, 0.6, ("width", 6));
                Set(e, HudCorruptionEffect.Id, true, 0.35, 0.5, 1.6, ("corruption", 0.3));
                Set(e, DigitalNoiseEffect.Id, true, 0.3, 3);
                Set(e, DataTearingEffect.Id, true, 0.3, 2, 0.35);
                Set(e, WindowFragmentationEffect.Id, false);
                Set(e, GhostFramesEffect.Id, false);
                Set(e, WarningStormEffect.Id, false);
                Set(e, ScanlineDisruptionEffect.Id, false);
                Set(e, CorruptedGridEffect.Id, false);
                Set(e, NeuralPulseEffect.Id, false);
                Set(e, PeripheralInterferenceEffect.Id, false);
            }),
        Make(registry, Medium, "Noticeable recurring instability: frequent RGB splits, localised bursts, window fragmentation and small coordinated events.",
            master: 0.48, freq: 1.0, maxSim: 4, cooldown: 1.5, coverage: 0.45,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 30 },
            events: new EventSettings { Enabled = true, Frequency = 0.5, Intensity = 0.8, Complexity = 2 },
            tweak: e =>
            {
                Set(e, RgbDesyncEffect.Id, true, 0.55, 5);
                Set(e, BlockCorruptionEffect.Id, true, 0.5, 4);
                Set(e, WindowFragmentationEffect.Id, true, 0.5, 3);
                Set(e, GhostFramesEffect.Id, true, 0.45, 2.5);
                Set(e, HudCorruptionEffect.Id, true, 0.5, 1.5);
                Set(e, BorderInstabilityEffect.Id, true, 0.5, 3);
                Set(e, WarningStormEffect.Id, true, 0.4, 0.6, null, ("tags", 6));
                Set(e, DigitalNoiseEffect.Id, true, 0.5, 5);
                Set(e, DataTearingEffect.Id, true, 0.5, 4);
                Set(e, ScanlineDisruptionEffect.Id, true, 0.4, 1.5);
                Set(e, CorruptedGridEffect.Id, true, 0.4, 1.5);
                Set(e, NeuralPulseEffect.Id, true, 0.35, 0.6);
                Set(e, PeripheralInterferenceEffect.Id, true, 0.4, 1);
            }),
        Make(registry, High, "Severe, frequent interference: strong channel displacement, large block artifacts, multiple simultaneous effects and coordinated multi-effect events.",
            master: 0.78, freq: 1.4, maxSim: 7, cooldown: 0.8, coverage: 0.7,
            inst: new InstabilitySettings { Mode = InstabilityMode.Randomized, RandomMin = 45, RandomMax = 70, RandomChangeSeconds = 35 },
            events: new EventSettings { Enabled = true, Frequency = 1.0, Intensity = 1.0, Complexity = 3 },
            tweak: e =>
            {
                Set(e, RgbDesyncEffect.Id, true, 0.75, 8, 0.9, ("displacement", 30), ("slices", 14));
                Set(e, BlockCorruptionEffect.Id, true, 0.75, 7, 1.2, ("blockSize", 20), ("clusters", 14));
                Set(e, WindowFragmentationEffect.Id, true, 0.75, 5, 1.0, ("shift", 80));
                Set(e, GhostFramesEffect.Id, true, 0.7, 4, 1.1, ("ghosts", 5));
                Set(e, HudCorruptionEffect.Id, true, 0.7, 3, null, ("corruption", 0.7));
                Set(e, BorderInstabilityEffect.Id, true, 0.7, 5);
                Set(e, WarningStormEffect.Id, true, 0.65, 1.5, null, ("tags", 14));
                Set(e, DigitalNoiseEffect.Id, true, 0.7, 8);
                Set(e, DataTearingEffect.Id, true, 0.75, 7, 0.8, ("strips", 10), ("displacement", 70));
                Set(e, ScanlineDisruptionEffect.Id, true, 0.55, 2.5);
                Set(e, CorruptedGridEffect.Id, true, 0.6, 2.5);
                Set(e, NeuralPulseEffect.Id, true, 0.55, 1.4);
                Set(e, PeripheralInterferenceEffect.Id, true, 0.6, 2);
            }),
        Make(registry, Cyberpsycho, "The signature breakdown. Directed pacing — instability, escalation, full coordinated collapse, sudden stabilisation, repeat — at maximum permitted density. Photosensitivity limits still apply.",
            master: 1.0, freq: 1.9, maxSim: 12, cooldown: 0.35, coverage: 1.0,
            inst: new InstabilitySettings { Mode = InstabilityMode.Progressive, ProgressiveStart = 70, ProgressiveMax = 100, ProgressiveMinutes = 10, TransitionSeconds = 3 },
            events: new EventSettings { Enabled = true, Frequency = 2.0, Intensity = 1.3, Complexity = 4, Pacing = true },
            tweak: e =>
            {
                Set(e, RgbDesyncEffect.Id, true, 1.0, 12, 1.2, ("displacement", 52), ("slices", 22), ("snap", 22));
                Set(e, BlockCorruptionEffect.Id, true, 0.95, 10, 1.6, ("blockSize", 24), ("clusters", 22), ("smear", 0.55), ("rate", 24));
                Set(e, WindowFragmentationEffect.Id, true, 1.0, 8, 1.2, ("bands", 16), ("shift", 140), ("rate", 20));
                Set(e, GhostFramesEffect.Id, true, 0.95, 6, 1.4, ("ghosts", 7), ("offset", 60));
                Set(e, HudCorruptionEffect.Id, true, 0.9, 5, 2.0, ("corruption", 0.9));
                Set(e, BorderInstabilityEffect.Id, true, 0.9, 8, null, ("width", 18), ("jitter", 12));
                Set(e, WarningStormEffect.Id, true, 0.9, 3, 2.5, ("tags", 26));
                Set(e, DigitalNoiseEffect.Id, true, 0.9, 12);
                Set(e, DataTearingEffect.Id, true, 0.95, 11, 1.0, ("strips", 14), ("displacement", 110));
                Set(e, ScanlineDisruptionEffect.Id, true, 0.7, 3.5);
                Set(e, CorruptedGridEffect.Id, true, 0.85, 4);
                Set(e, NeuralPulseEffect.Id, true, 0.7, 2.5);
                Set(e, PeripheralInterferenceEffect.Id, true, 0.8, 3);
            }),
    ];

    public static ExperienceSettings DefaultExperience(EffectRegistry registry)
        => Create(registry).First(p => p.Name == Default).Experience.Clone();

    private static Profile Make(EffectRegistry registry, string name, string description, double master, double freq, int maxSim,
                                double cooldown, double coverage, InstabilitySettings inst, EventSettings events, Action<ExperienceSettings> tweak)
    {
        var e = new ExperienceSettings
        {
            MasterIntensity = master,
            MasterFrequency = freq,
            MaxSimultaneousEffects = maxSim,
            GlobalCooldownSeconds = cooldown,
            Coverage = coverage,
            Instability = inst,
            Events = events,
        };
        registry.NormalizeExperience(e);
        tweak(e);
        AdvancedPresetValues.Apply(name, e);              // Sandevistan + X1–X12 per tier
        e.Episodes = AdvancedPresetValues.EpisodesFor(name);
        e.SandevistanAuto = SandevistanAutoFor(name);
        foreach (var def in registry.All) def.Metadata.Normalize(e.Effects[def.Metadata.Id]); // clamp tweaks
        return new Profile { Name = name, Description = description, Experience = e, Kind = ProfileKind.Official };
    }

    /// <summary>
    /// Automatic Sandevistan per tier. LOW stays manual (its Sandevistan card is off anyway); MEDIUM is rare, HIGH
    /// normal and CYBERPSYCHO frequent — still separated by minimum gaps and capped per session, never continuous.
    /// </summary>
    public static Core.Sandevistan.SandevistanAutoSettings SandevistanAutoFor(string tier) => tier switch
    {
        Medium => new() { Mode = Core.Sandevistan.SandevistanActivationMode.Hybrid, Frequency = Core.Sandevistan.SandevistanAutoFrequency.Rare,
                          MinCooldownSeconds = 90, MaxCooldownSeconds = 240, Probability = 0.6, DurationSeconds = 4, MaxPerSession = 8 },
        High => new() { Mode = Core.Sandevistan.SandevistanActivationMode.Hybrid, Frequency = Core.Sandevistan.SandevistanAutoFrequency.Normal,
                        MinCooldownSeconds = 60, MaxCooldownSeconds = 180, Probability = 0.7, DurationSeconds = 5, MaxPerSession = 12 },
        Cyberpsycho => new() { Mode = Core.Sandevistan.SandevistanActivationMode.Hybrid, Frequency = Core.Sandevistan.SandevistanAutoFrequency.Frequent,
                               MinCooldownSeconds = 40, MaxCooldownSeconds = 120, Probability = 0.8, DurationSeconds = 6, MaxPerSession = 20 },
        _ => new() { Mode = Core.Sandevistan.SandevistanActivationMode.Manual },
    };

    private static void Set(ExperienceSettings e, string id, bool enabled, double? strength = null, double? frequency = null,
                            double? duration = null, params (string Key, double Value)[] values)
    {
        if (!e.Effects.TryGetValue(id, out var s)) return;
        s.Enabled = enabled;
        if (strength is { } st) s.Values[ParamKeys.Strength] = st;
        if (frequency is { } f) s.Values[ParamKeys.Frequency] = f;
        if (duration is { } d) s.Values[ParamKeys.Duration] = d;
        foreach (var (k, v) in values) s.Values[k] = v;
    }
}
