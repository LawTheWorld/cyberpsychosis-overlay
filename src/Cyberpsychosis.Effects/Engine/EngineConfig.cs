using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Effects.Engine;

/// <summary>Immutable, render-thread friendly view of one effect's current settings.</summary>
public sealed class ResolvedEffectConfig
{
    private readonly Dictionary<string, double> _values;

    public ResolvedEffectConfig(EffectMetadata meta, EffectSettings settings, double masterIntensity,
                                FrameSourceMode frameSource = FrameSourceMode.Procedural)
    {
        Metadata = meta;
        FrameSource = meta.UsesFrameSource ? frameSource : FrameSourceMode.Procedural;
        var s = meta.Normalize(settings.Clone());
        Enabled = s.Enabled;
        _values = new Dictionary<string, double>(s.Values, StringComparer.Ordinal);
        ConfiguredStrength = Get(ParamKeys.Strength, 0.5);
        EffectiveStrength = EffectMath.EffectiveStrength(Enabled, ConfiguredStrength, masterIntensity);
        Frequency = Get(ParamKeys.Frequency, 1);
        Duration = Get(ParamKeys.Duration, 1);
        Cooldown = Get(ParamKeys.Cooldown, 0);
        Opacity = Get(ParamKeys.Opacity, 1);
        Speed = Get(ParamKeys.Speed, 1);
        Primary = ColorUtil.ParseHexOr(meta.GetColor(s, ParamKeys.PrimaryColor), new Vector4(1, 0.16f, 0.3f, 1));
        Secondary = ColorUtil.ParseHexOr(meta.GetColor(s, ParamKeys.SecondaryColor), new Vector4(0.16f, 0.95f, 1, 1));
    }

    public EffectMetadata Metadata { get; }
    public bool Enabled { get; }
    public double ConfiguredStrength { get; }
    /// <summary>Configured strength × master intensity; zero when disabled.</summary>
    public double EffectiveStrength { get; }
    public double Frequency { get; }
    public double Duration { get; }
    public double Cooldown { get; }
    public double Opacity { get; }
    public double Speed { get; }
    public Vector4 Primary { get; }
    public Vector4 Secondary { get; }
    /// <summary>
    /// The frame source this effect draws from: its override or the global source (always Procedural for effects
    /// that do not use frame sources). Whether that source is actually available is decided on the render thread.
    /// </summary>
    public FrameSourceMode FrameSource { get; }

    public double Get(string key, double fallback = 0) => _values.TryGetValue(key, out var v) ? v : fallback;
}

/// <summary>Immutable snapshot published from the UI thread to the render thread whenever settings change.</summary>
public sealed class EngineConfig
{
    public required IReadOnlyDictionary<string, ResolvedEffectConfig> Effects { get; init; }
    public double MasterIntensity { get; init; }
    public double MasterFrequency { get; init; }
    public InstabilitySettings Instability { get; init; } = new();
    public int MaxSimultaneous { get; init; } = 5;
    public double GlobalCooldown { get; init; } = 1.5;
    public bool ReducedMotion { get; init; }
    public double MaxLargeAreaOpacity { get; init; } = 0.3;
    public double MaxFlashesPerSecond { get; init; } = 2;
    public bool AllowScreenWide { get; init; } = true;
    /// <summary>Gaming Mode rules (applied while the foreground is borderless fullscreen).</summary>
    public GamingSettings Gaming { get; init; } = new();
    public double SessionLimitSeconds { get; init; }
    public EventSettings Events { get; init; } = new();
    public double Coverage { get; init; } = 0.5;
    public Core.Episodes.EpisodeSettings Episodes { get; init; } = new();
    public Core.Timeline.IntensityTimeline Timeline { get; init; } = new();
    /// <summary>Automatic Sandevistan scheduling (profile).</summary>
    public Core.Sandevistan.SandevistanAutoSettings SandevistanAuto { get; init; } = new();
    /// <summary>Built-in + custom episodes (compiled on the UI thread). Swapped into the scheduler when it changes.</summary>
    public IReadOnlyList<Cyberpsychosis.Effects.Episodes.EpisodeDefinition> EpisodeLibrary { get; init; } = Cyberpsychosis.Effects.Episodes.EpisodeLibrary.All;

    /// <param name="episodeLibrary">Precompiled built-in + custom episodes (the host caches it); null = compile now.</param>
    public static EngineConfig Build(AppSettings settings, EffectRegistry registry, IReadOnlyList<Cyberpsychosis.Effects.Episodes.EpisodeDefinition>? episodeLibrary = null)
    {
        var exp = settings.Experience;
        var safety = settings.Global.Safety;
        var dict = new Dictionary<string, ResolvedEffectConfig>(StringComparer.Ordinal);
        var frameSource = settings.Global.FrameSource ?? new FrameSourceSettings();
        foreach (var def in registry.All)
        {
            exp.Effects.TryGetValue(def.Metadata.Id, out var s);
            dict[def.Metadata.Id] = new ResolvedEffectConfig(def.Metadata, s ?? def.Metadata.CreateDefaultSettings(), exp.MasterIntensity,
                                                             frameSource.Effective(def.Metadata.Id));
        }
        return new EngineConfig
        {
            Effects = dict,
            MasterIntensity = MathUtil.Clamp01(exp.MasterIntensity),
            MasterFrequency = Math.Clamp(exp.MasterFrequency, 0, 2),
            Instability = exp.Instability.Clone(),
            MaxSimultaneous = Math.Clamp(exp.MaxSimultaneousEffects, 1, 16),
            GlobalCooldown = Math.Max(0, exp.GlobalCooldownSeconds),
            ReducedMotion = safety.ReducedMotion,
            MaxLargeAreaOpacity = Math.Clamp(safety.MaxLargeAreaOpacity, 0.05, 0.5),
            MaxFlashesPerSecond = Math.Clamp(safety.MaxFlashesPerSecond, 0, FlashGuard.HardMaxPerSecond),
            AllowScreenWide = safety.AllowScreenWideEffects,
            Gaming = (settings.Global.Gaming ?? new()).Clone().Sanitize(),
            SessionLimitSeconds = Math.Max(0, safety.SessionLimitMinutes) * 60,
            Events = (exp.Events ?? new EventSettings()).Clone(),
            Coverage = Math.Clamp(exp.Coverage, 0.1, 1),
            Episodes = (exp.Episodes ?? new()).Clone().Sanitize(),
            Timeline = (exp.Timeline ?? new()).Clone().Sanitize(),
            SandevistanAuto = (exp.SandevistanAuto ?? new()).Clone().Sanitize(),
            EpisodeLibrary = episodeLibrary ?? Cyberpsychosis.Effects.Episodes.CustomEpisodeCompiler.Library(settings.CustomEpisodes),
        };
    }
}
