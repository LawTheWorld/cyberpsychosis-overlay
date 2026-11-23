namespace Cyberpsychosis.Effects.Episodes;

/// <summary>Episode-level strength envelope, sampled when each cue fires (progress 0..1 through the episode).</summary>
public enum StrengthCurve
{
    Flat,
    /// <summary>Builds from 40% to 100%.</summary>
    RampUp,
    /// <summary>Starts at full strength and decays to 40%.</summary>
    RampDown,
    /// <summary>Peaks in the middle.</summary>
    Bell,
    /// <summary>Stays low, then spikes near the end.</summary>
    Surge,
}

/// <summary>Where a cue's effects appear.</summary>
public enum CueTarget
{
    /// <summary>The display the episode picked when it started.</summary>
    EpisodeDisplay,
    /// <summary>Every display (each gets its own instance).</summary>
    AllDisplays,
}

/// <summary>
/// One entry of an episode timeline. <see cref="EffectIds"/> lists alternatives in preference order; the
/// scheduler picks randomly among those the sink can currently spawn, so an episode can name Session A's
/// effects (e.g. <c>rgb-desync</c>) and still run on builds that do not have them.
/// </summary>
public sealed record EpisodeCue(
    double At,
    IReadOnlyList<string> EffectIds,
    double Duration,
    double Strength = 1,
    int Count = 1,
    double Chance = 1,
    double Jitter = 0.1,
    CueTarget Target = CueTarget.EpisodeDisplay)
{
    public EpisodeCue(double at, string effectId, double duration, double strength = 1, int count = 1, double chance = 1,
                      double jitter = 0.1, CueTarget target = CueTarget.EpisodeDisplay)
        : this(at, [effectId], duration, strength, count, chance, jitter, target) { }

    public EpisodeCue(double at, string[] effectIds, double duration, double strength = 1, int count = 1, double chance = 1,
                      double jitter = 0.1, CueTarget target = CueTarget.EpisodeDisplay)
        : this(at, (IReadOnlyList<string>)effectIds, duration, strength, count, chance, jitter, target) { }
}

/// <summary>A data-driven, coordinated multi-effect sequence followed by a recovery period.</summary>
public sealed record EpisodeDefinition(
    string Id,
    string Name,
    int Complexity,
    double MinInstability,
    double Weight,
    StrengthCurve Curve,
    IReadOnlyList<EpisodeCue> Cues,
    double Length,
    double RecoverySeconds)
{
    /// <summary>Intensity keyframes, per-effect automation and actions of a user-authored episode (null for built-ins).</summary>
    public EpisodeExtras? Extras { get; init; }

    public static float Sample(StrengthCurve curve, double progress)
    {
        var p = (float)Math.Clamp(progress, 0, 1);
        return curve switch
        {
            StrengthCurve.RampUp => 0.4f + 0.6f * p,
            StrengthCurve.RampDown => 1f - 0.6f * p,
            StrengthCurve.Bell => 0.4f + 0.6f * MathF.Sin(p * MathF.PI),
            StrengthCurve.Surge => p < 0.7f ? 0.45f : 0.45f + 0.55f * ((p - 0.7f) / 0.3f),
            _ => 1f,
        };
    }
}
