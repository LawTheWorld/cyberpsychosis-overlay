namespace Cyberpsychosis.Core.Episodes;

/// <summary>
/// Profile-level settings for Cyberpsychosis episodes (coordinated multi-effect sequences). Persisted by
/// the host in <c>ExperienceSettings</c> (see docs/INTEGRATION_SESSION_B.md); missing JSON → these defaults.
/// </summary>
public sealed class EpisodeSettings
{
    /// <summary>Off by default: episodes are opt-in per profile / preset.</summary>
    public bool Enabled { get; set; }
    /// <summary>Average episodes per minute at instability 50 and master frequency 100% (0..3).</summary>
    public double Frequency { get; set; } = 0.3;
    /// <summary>Strength multiplier for effects spawned by an episode (0.2..1.5).</summary>
    public double Intensity { get; set; } = 0.8;
    /// <summary>Highest episode complexity allowed (1..4).</summary>
    public int MaxComplexity { get; set; } = 2;
    /// <summary>Minimum calm time after an episode before another may start (2..120 s).</summary>
    public double MinRecoverySeconds { get; set; } = 8;

    public EpisodeSettings Clone() => (EpisodeSettings)MemberwiseClone();

    /// <summary>Clamps every value into its range (NaN → default). Returns the same instance.</summary>
    public EpisodeSettings Sanitize()
    {
        Frequency = Clamp(Frequency, 0, 3, 0.3);
        Intensity = Clamp(Intensity, 0.2, 1.5, 0.8);
        MaxComplexity = Math.Clamp(MaxComplexity, 1, 4);
        MinRecoverySeconds = Clamp(MinRecoverySeconds, 2, 120, 8);
        return this;
    }

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
}
