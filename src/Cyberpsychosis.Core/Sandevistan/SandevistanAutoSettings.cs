namespace Cyberpsychosis.Core.Sandevistan;

/// <summary>How the Sandevistan may be engaged.</summary>
public enum SandevistanActivationMode
{
    /// <summary>Only the GUI, tray or hotkey (plus explicit timeline/episode events).</summary>
    Manual,
    /// <summary>The scheduler engages it; the hotkey/GUI are ignored (timeline/episode events still apply).</summary>
    Automatic,
    /// <summary>Scheduler and manual activation both work.</summary>
    Hybrid,
    /// <summary>Never engages — not by hotkey, scheduler, timeline or episode.</summary>
    Disabled,
}

public enum SandevistanAutoFrequency { Rare, Normal, Frequent, Custom }

/// <summary>
/// Automatic Sandevistan scheduling, saved per profile. The scheduler only runs while a session is active and not paused,
/// never restarts an engagement, always respects the effect card's own cooldown and these minimum/maximum gaps, and gives
/// way to explicit timeline and episode activations.
/// </summary>
public sealed class SandevistanAutoSettings
{
    public SandevistanActivationMode Mode { get; set; } = SandevistanActivationMode.Manual;
    public SandevistanAutoFrequency Frequency { get; set; } = SandevistanAutoFrequency.Normal;
    /// <summary>Shortest gap between two automatic engagements (10..900 s).</summary>
    public double MinCooldownSeconds { get; set; } = 60;
    /// <summary>Longest gap the scheduler plans before trying again (≥ min, ..1800 s).</summary>
    public double MaxCooldownSeconds { get; set; } = 180;
    /// <summary>Chance that a planned attempt actually engages (0.05..1).</summary>
    public double Probability { get; set; } = 0.7;
    /// <summary>Engaged time of an automatic activation (1..30 s; never longer than the effect card's duration).</summary>
    public double DurationSeconds { get; set; } = 5;
    /// <summary>Automatic engagements per session (0 = no limit).</summary>
    public int MaxPerSession { get; set; } = 12;
    /// <summary>Allow automatic engagements while a cyberpsychosis episode or director event runs.</summary>
    public bool DuringEpisodes { get; set; } = true;
    /// <summary>Allow automatic engagements while a custom intensity timeline is playing.</summary>
    public bool DuringTimelines { get; set; } = true;
    /// <summary>Rate multiplier per intensity band (index 0 = 0–20 %). Used with <see cref="SandevistanAutoFrequency.Custom"/>.</summary>
    public List<double> BandWeights { get; set; } = DefaultBandWeights();

    public static List<double> DefaultBandWeights() => [0, 0.25, 0.5, 0.85, 1.0];

    /// <summary>Gap multiplier for the frequency presets (Rare = longer gaps).</summary>
    public double FrequencyGapScale => Frequency switch
    {
        SandevistanAutoFrequency.Rare => 2.0,
        SandevistanAutoFrequency.Frequent => 0.5,
        _ => 1.0,
    };

    public bool AutoAllowed => Mode is SandevistanActivationMode.Automatic or SandevistanActivationMode.Hybrid;
    public bool ManualAllowed => Mode is SandevistanActivationMode.Manual or SandevistanActivationMode.Hybrid;

    public SandevistanAutoSettings Clone()
    {
        var c = (SandevistanAutoSettings)MemberwiseClone();
        c.BandWeights = new(BandWeights ?? DefaultBandWeights());
        return c;
    }

    public SandevistanAutoSettings Sanitize()
    {
        static double C(double v, double lo, double hi, double fb) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fb;
        if (!Enum.IsDefined(Mode)) Mode = SandevistanActivationMode.Manual;
        if (!Enum.IsDefined(Frequency)) Frequency = SandevistanAutoFrequency.Normal;
        MinCooldownSeconds = C(MinCooldownSeconds, 10, 900, 60);
        MaxCooldownSeconds = C(MaxCooldownSeconds, MinCooldownSeconds, 1800, Math.Max(180, MinCooldownSeconds));
        Probability = C(Probability, 0.05, 1, 0.7);
        DurationSeconds = C(DurationSeconds, 1, 30, 5);
        MaxPerSession = Math.Clamp(MaxPerSession, 0, 500);
        var w = (BandWeights ?? DefaultBandWeights()).Take(5).Select(x => C(x, 0, 2, 0.5)).ToList();
        var d = DefaultBandWeights();
        while (w.Count < 5) w.Add(d[w.Count]);
        BandWeights = w;
        return this;
    }
}
