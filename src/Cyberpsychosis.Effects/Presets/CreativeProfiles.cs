using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Presets;

/// <summary>
/// Built-in creative profiles: themed, read-only templates that sit beside (not inside) the four official
/// intensity tiers. Each starts from a blank experience (every effect off) and enables a distinct effect mix,
/// instability behaviour, pacing and episode settings. Applying one and editing it marks it "modified";
/// saving creates a custom profile, so the factory definitions never change.
/// </summary>
public static class CreativeProfiles
{
    public const string NeuralBreakdown = "Neural Breakdown";
    public const string SandevistanOverdrive = "Sandevistan Overdrive";
    public const string OpticalFailure = "Optical Failure";
    public const string GhostProtocol = "Ghost Protocol";
    public const string BlackoutProtocol = "Blackout Protocol";
    public const string UnstableChrome = "Unstable Chrome";
    public const string Custom = "Custom";
    /// <summary>Fresh-install starting point: MEDIUM's tuning with every registered effect eligible.</summary>
    public const string FullSpectrum = "Full Spectrum";

    public static readonly IReadOnlyList<string> Names =
        [FullSpectrum, NeuralBreakdown, SandevistanOverdrive, OpticalFailure, GhostProtocol, BlackoutProtocol, UnstableChrome, Custom];

    /// <summary>
    /// The experience a fresh install (and "Reset everything") starts from: the official MEDIUM preset's strength,
    /// frequency, timing and concurrency, with every registered effect enabled. MEDIUM itself is unchanged.
    /// </summary>
    public static ExperienceSettings FreshInstall(EffectRegistry registry)
    {
        var e = BuiltInPresets.DefaultExperience(registry);
        foreach (var s in e.Effects.Values) s.Enabled = true;
        return e;
    }

    public static IReadOnlyList<Profile> Create(EffectRegistry registry) =>
    [
        new Profile
        {
            SchemaVersion = Profile.CurrentSchemaVersion, Name = FullSpectrum, Kind = ProfileKind.Creative, Experience = FreshInstall(registry),
            Description = "Every effect in the library is eligible, tuned like MEDIUM: noticeable, recurring instability. The scheduler still decides how often and how many appear. The starting point for new installs.",
        },
        Make(registry, NeuralBreakdown,
            "Escalating interference that builds over minutes into full neural collapse, then snaps back to a calm, stable screen and starts again.",
            master: 0.85, freq: 1.4, maxSim: 9, coverage: 0.75,
            inst: new InstabilitySettings { Mode = InstabilityMode.Progressive, ProgressiveStart = 15, ProgressiveMax = 95, ProgressiveMinutes = 8, TransitionSeconds = 4 },
            events: new EventSettings { Enabled = true, Frequency = 1.2, Intensity = 1.1, Complexity = 3, Pacing = true },
            episodes: new EpisodeSettings { Enabled = true, Frequency = 0.5, Intensity = 1.0, MaxComplexity = 3, MinRecoverySeconds = 12 },
            e =>
            {
                On(e, "neural-pulse", 0.65, 1.6);
                On(e, "neural-pulse-rupture", 0.72, 1.0);
                On(e, "data-rain-burst", 0.65, 1.0);
                On(e, "neural-intrusion", 0.8, 2.2);
                On(e, "digital-noise", 0.7, 6);
                On(e, "data-tearing", 0.75, 5);
                On(e, "rgb-desync", 0.8, 6);
                On(e, "hud-corruption", 0.8, 2.5);
                On(e, "block-corruption", 0.75, 4);
                On(e, "signal-decay", 0.7, 1.5);
                On(e, "frame-collapse", 0.8, 1.2);
                On(e, "warning-storm", 0.6, 1.2);
            }),
        Make(registry, SandevistanOverdrive,
            "High-speed optics: Sandevistan ready on its hotkey, temporal echoes, chromatic motion trails, desynchronised afterimages and shockwaves.",
            master: 0.9, freq: 1.2, maxSim: 8, coverage: 0.7,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 60, TransitionSeconds = 3 },
            events: new EventSettings { Enabled = false },
            episodes: new EpisodeSettings { Enabled = true, Frequency = 0.6, Intensity = 1.1, MaxComplexity = 4, MinRecoverySeconds = 10 },
            e =>
            {
                On(e, "sandevistan", 1.0, null, null, ("duration", 8));
                On(e, "temporal-echo", 0.9, 5);
                On(e, "time-skip", 0.75, 1.5);
                On(e, "frame-multiplication", 0.8, 1.3);
                On(e, "ghost-frames", 0.85, 4);
                On(e, "rgb-desync", 0.85, 6);
                On(e, "reality-desync", 0.8, 3);
                On(e, "chromatic-shockwave", 0.75, 1.2);
                On(e, "false-window-echo", 0.7, 2.5);
                On(e, "data-tearing", 0.6, 3);
            }),
        Make(registry, OpticalFailure,
            "Your optics are failing: heavy tearing, channel separation, image desynchronisation and collapsing frames, with recalibration attempts.",
            master: 0.9, freq: 1.5, maxSim: 10, coverage: 0.85,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 75, TransitionSeconds = 3 },
            events: new EventSettings { Enabled = true, Frequency = 1.0, Intensity = 1.1, Complexity = 3 },
            episodes: new EpisodeSettings { Enabled = true, Frequency = 0.35, Intensity = 1.0, MaxComplexity = 3, MinRecoverySeconds = 15 },
            e =>
            {
                On(e, "data-tearing", 0.95, 9, null, ("strips", 12), ("displacement", 100));
                On(e, "rgb-desync", 0.95, 9, null, ("displacement", 44));
                On(e, "reality-desync", 0.9, 4);
                On(e, "frame-collapse", 0.85, 2);
                On(e, "window-fragmentation", 0.85, 5);
                On(e, "scanlines", 0.6, 2.5);
                On(e, "chromatic-shockwave", 0.7, 1.2);
                On(e, "optical-recalibration", 0.75, 2);
                On(e, "phantom-focus", 0.75, 1.3);
                On(e, "retinal-scan-failure", 0.7, 1.1);
                On(e, "tearing-rift", 0.75, 1);
                On(e, "vertical-slice-conveyor", 0.8, 1.2);
                On(e, "pixel-bleeding", 0.6, 2);
            }),
        Make(registry, GhostProtocol,
            "Something is in the signal: temporal afterimages, phantom windows, fragmented diagnostic holograms and faint interference. Quiet, unsettling, never loud.",
            master: 0.6, freq: 0.8, maxSim: 5, coverage: 0.55,
            inst: new InstabilitySettings { Mode = InstabilityMode.Randomized, RandomMin = 20, RandomMax = 55, RandomChangeSeconds = 40, TransitionSeconds = 8 },
            events: new EventSettings { Enabled = false },
            episodes: new EpisodeSettings { Enabled = true, Frequency = 0.25, Intensity = 0.8, MaxComplexity = 2, MinRecoverySeconds = 25 },
            e =>
            {
                On(e, "ghost-frames", 0.75, 3);
                On(e, "temporal-echo", 0.7, 3);
                On(e, "false-window-echo", 0.75, 3);
                On(e, "ghost-signals", 0.6, 1.5);
                On(e, "ghost-cascade", 0.65, 1);
                On(e, "recursive-window-echo", 0.66, 1);
                On(e, "phantom-diagnostics", 0.7, 1.5);
                On(e, "scanlines", 0.45, 1.5);
                On(e, "peripheral", 0.5, 1.2);
                Colors(e, "#C25A7A", "#9FE8F0", "ghost-frames", "temporal-echo", "false-window-echo", "ghost-signals", "phantom-diagnostics");
            }),
        Make(registry, BlackoutProtocol,
            "Signal loss: regions drop into darkness, rot and decay, dead blocks spread — then the picture snaps back abruptly. Dark, muted colours.",
            master: 0.8, freq: 1.1, maxSim: 7, coverage: 0.8,
            inst: new InstabilitySettings { Mode = InstabilityMode.Randomized, RandomMin = 35, RandomMax = 85, RandomChangeSeconds = 25, TransitionSeconds = 2 },
            events: new EventSettings { Enabled = true, Frequency = 0.8, Intensity = 1.0, Complexity = 2, Pacing = true },
            episodes: new EpisodeSettings { Enabled = false },
            e =>
            {
                On(e, "signal-decay", 0.9, 2.5);
                On(e, "data-rot", 0.85, 2);
                On(e, "signal-inversion", 0.65, 1);
                On(e, "edge-leakage", 0.68, 1.3);
                On(e, "block-corruption", 0.8, 4, null, ("smear", 0.6));
                On(e, "peripheral", 0.7, 2);
                On(e, "scanlines", 0.5, 2);
                On(e, "frame-collapse", 0.7, 1.2);
                On(e, "digital-noise", 0.6, 4);
                Colors(e, "#8E1B2B", "#3A6E78", "signal-decay", "data-rot", "block-corruption", "peripheral", "scanlines", "frame-collapse", "digital-noise");
            }),
        Make(registry, UnstableChrome,
            "Nothing holds still: instability lurches between calm and severe every few seconds, and almost every effect is in play. Unpredictable by design.",
            master: 0.85, freq: 1.4, maxSim: 10, coverage: 0.8,
            inst: new InstabilitySettings { Mode = InstabilityMode.Randomized, RandomMin = 5, RandomMax = 95, RandomChangeSeconds = 10, TransitionSeconds = 1.5 },
            events: new EventSettings { Enabled = true, Frequency = 1.4, Intensity = 1.1, Complexity = 3 },
            episodes: new EpisodeSettings { Enabled = true, Frequency = 0.5, Intensity = 1.0, MaxComplexity = 3, MinRecoverySeconds = 8 },
            e =>
            {
                foreach (var id in e.Effects.Keys.ToList())
                    if (id != "sandevistan") On(e, id, 0.8, null);
            }),
        Make(registry, Custom,
            "A blank profile: every effect off, events and episodes off, master 50 %. Enable and tune exactly what you want, then save it under your own name.",
            master: 0.5, freq: 1.0, maxSim: 5, coverage: 0.5,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 25 },
            events: new EventSettings { Enabled = false },
            episodes: new EpisodeSettings { Enabled = false },
            _ => { }),
    ];

    /// <summary>A fresh blank experience (the "Custom" template) for New Profile.</summary>
    public static ExperienceSettings Blank(EffectRegistry registry)
        => Create(registry).First(p => p.Name == Custom).Experience.Clone();

    private static Profile Make(EffectRegistry registry, string name, string description, double master, double freq, int maxSim, double coverage,
                                InstabilitySettings inst, EventSettings events, EpisodeSettings episodes, Action<ExperienceSettings> tweak)
    {
        var e = new ExperienceSettings
        {
            MasterIntensity = master, MasterFrequency = freq, MaxSimultaneousEffects = maxSim, Coverage = coverage,
            GlobalCooldownSeconds = 0.8, Instability = inst, Events = events, Episodes = episodes.Sanitize(),
        };
        registry.NormalizeExperience(e);
        foreach (var s in e.Effects.Values) s.Enabled = false; // blank slate: only what the theme enables
        tweak(e);
        foreach (var def in registry.All) def.Metadata.Normalize(e.Effects[def.Metadata.Id]); // clamp into ranges
        return new Profile { SchemaVersion = Profile.CurrentSchemaVersion, Name = name, Description = description, Experience = e, Kind = ProfileKind.Creative };
    }

    private static void On(ExperienceSettings e, string id, double strength, double? frequency, double? duration = null, params (string Key, double Value)[] values)
    {
        if (!e.Effects.TryGetValue(id, out var s)) return;
        s.Enabled = true;
        s.Values[ParamKeys.Strength] = strength;
        if (frequency is { } f) s.Values[ParamKeys.Frequency] = f;
        if (duration is { } d) s.Values[ParamKeys.Duration] = d;
        foreach (var (k, v) in values) s.Values[k] = v;
    }

    private static void Colors(ExperienceSettings e, string primary, string secondary, params string[] ids)
    {
        foreach (var id in ids)
        {
            if (!e.Effects.TryGetValue(id, out var s)) continue;
            s.Colors[ParamKeys.PrimaryColor] = primary;
            s.Colors[ParamKeys.SecondaryColor] = secondary;
        }
    }
}
