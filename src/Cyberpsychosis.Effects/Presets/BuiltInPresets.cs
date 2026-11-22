using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Effects.Presets;

/// <summary>The read-only presets shipped with the app. Each one differs in density, strength and progression.</summary>
public static class BuiltInPresets
{
    public const string StableChrome = "Stable Chrome";
    public const string NeuralInterference = "Neural Interference";
    public const string Edgerunner = "Edgerunner";
    public const string Cyberpsychosis = "Cyberpsychosis";
    public const string CriticalBreakdown = "Critical Breakdown";
    public const string Custom = "Custom";
    public const string Default = NeuralInterference;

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
        Make(registry, StableChrome, "Barely-there glitches. Rare noise and tearing only, no screen-wide effects.",
            master: 0.30, freq: 0.6, maxSim: 2,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 8 },
            tweak: e =>
            {
                Set(e, DigitalNoiseEffect.Id, true, 0.35, 3);
                Set(e, DataTearingEffect.Id, true, 0.30, 2);
                Set(e, ScanlineDisruptionEffect.Id, false);
                Set(e, CorruptedGridEffect.Id, false);
                Set(e, NeuralPulseEffect.Id, false);
                Set(e, PeripheralInterferenceEffect.Id, false);
            }),
        Make(registry, NeuralInterference, "The default: occasional interference with all effect types at moderate strength.",
            master: 0.50, freq: 1.0, maxSim: 4,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 25 },
            tweak: e => Set(e, NeuralPulseEffect.Id, true, 0.4, 0.8)),
        Make(registry, Edgerunner, "Starts calm and slowly builds over 30 minutes toward heavy interference.",
            master: 0.65, freq: 1.2, maxSim: 5,
            inst: new InstabilitySettings { Mode = InstabilityMode.Progressive, ProgressiveStart = 20, ProgressiveMax = 60, ProgressiveMinutes = 30 },
            tweak: e =>
            {
                Set(e, DigitalNoiseEffect.Id, true, 0.6, 7);
                Set(e, DataTearingEffect.Id, true, 0.6, 5);
                Set(e, CorruptedGridEffect.Id, true, 0.55, 2);
            }),
        Make(registry, Cyberpsychosis, "Unpredictable swings between instability 45 and 70 with frequent coordinated glitches.",
            master: 0.75, freq: 1.4, maxSim: 7,
            inst: new InstabilitySettings { Mode = InstabilityMode.Randomized, RandomMin = 45, RandomMax = 70, RandomChangeSeconds = 40 },
            tweak: e =>
            {
                Set(e, DigitalNoiseEffect.Id, true, 0.75, 9);
                Set(e, DataTearingEffect.Id, true, 0.7, 7);
                Set(e, ScanlineDisruptionEffect.Id, true, 0.5, 2);
                Set(e, CorruptedGridEffect.Id, true, 0.65, 2.5);
                Set(e, NeuralPulseEffect.Id, true, 0.55, 1.5);
                Set(e, PeripheralInterferenceEffect.Id, true, 0.6, 2);
            }),
        Make(registry, CriticalBreakdown, "Maximum permitted density within the safety limits. Builds from 60 to 100 over 15 minutes.",
            master: 0.95, freq: 1.8, maxSim: 10,
            inst: new InstabilitySettings { Mode = InstabilityMode.Progressive, ProgressiveStart = 60, ProgressiveMax = 100, ProgressiveMinutes = 15 },
            tweak: e =>
            {
                Set(e, DigitalNoiseEffect.Id, true, 0.9, 12);
                Set(e, DataTearingEffect.Id, true, 0.9, 10);
                Set(e, ScanlineDisruptionEffect.Id, true, 0.7, 3);
                Set(e, CorruptedGridEffect.Id, true, 0.85, 4);
                Set(e, NeuralPulseEffect.Id, true, 0.7, 2.5);
                Set(e, PeripheralInterferenceEffect.Id, true, 0.8, 3);
            }),
        Make(registry, Custom, "All effects at their default settings. A starting point for your own tuning.",
            master: 0.5, freq: 1.0, maxSim: 5,
            inst: new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 30 },
            tweak: _ => { }),
    ];

    public static ExperienceSettings DefaultExperience(EffectRegistry registry)
        => Create(registry).First(p => p.Name == Default).Experience.Clone();

    private static Profile Make(EffectRegistry registry, string name, string description, double master, double freq, int maxSim,
                                InstabilitySettings inst, Action<ExperienceSettings> tweak)
    {
        var e = new ExperienceSettings
        {
            MasterIntensity = master,
            MasterFrequency = freq,
            MaxSimultaneousEffects = maxSim,
            Instability = inst,
        };
        registry.NormalizeExperience(e);
        tweak(e);
        return new Profile { Name = name, Description = description, Experience = e, BuiltIn = true };
    }

    private static void Set(ExperienceSettings e, string id, bool enabled, double? strength = null, double? frequency = null)
    {
        if (!e.Effects.TryGetValue(id, out var s)) return;
        s.Enabled = enabled;
        if (strength is { } st) s.Values[ParamKeys.Strength] = st;
        if (frequency is { } f) s.Values[ParamKeys.Frequency] = f;
    }
}
