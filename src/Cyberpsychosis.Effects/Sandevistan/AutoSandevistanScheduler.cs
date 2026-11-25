using Cyberpsychosis.Core.Sandevistan;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Effects.Sandevistan;

/// <summary>Who started the current Sandevistan engagement.</summary>
public enum SandevistanSource { None, Manual, Automatic, Timeline, Episode }

/// <summary>Conditions the engine passes to the scheduler each frame.</summary>
public readonly record struct AutoSandevistanContext(
    double Now,
    double Intensity,
    bool SandevistanIdle,
    bool EpisodeOrEventActive,
    bool TimelinePlaying,
    bool ExplicitSoon,
    bool BudgetFree,
    bool Recovering);

/// <summary>
/// Plans automatic Sandevistan engagements. After every engagement (from any source) the next attempt is planned a
/// random gap later: uniform in [min, max] cooldown, scaled by the frequency preset and the current intensity band,
/// never below the minimum. When an attempt is due, the conditions are checked (idle, not paused — the engine only calls
/// during a running session —, episode/timeline permission, no explicit activation about to happen, effect budget) and
/// the activation probability is rolled. A failed roll or a blocked attempt retries a little later, so maximum intensity
/// never means continuous activation. Deterministic for a given random source.
/// </summary>
public sealed class AutoSandevistanScheduler(IRandomSource rng)
{
    private double _nextAt = double.NaN;

    public int SessionCount { get; private set; }
    /// <summary>Engine time of the next planned attempt (NaN before the session's first plan).</summary>
    public double NextAttemptAt => _nextAt;
    public string LastDecision { get; private set; } = "";

    public void Reset(double now, SandevistanAutoSettings s)
    {
        SessionCount = 0;
        // The first attempt comes after half a normal gap: a session should not open with a Sandevistan.
        _nextAt = now + Gap(s, 2) * 0.5;
        LastDecision = "";
    }

    /// <summary>Any engagement (manual, timeline, episode, automatic) pushes the next attempt at least the minimum gap away.</summary>
    public void NotifyEngaged(double now, SandevistanAutoSettings s)
    {
        if (double.IsNaN(_nextAt) || _nextAt < now + s.MinCooldownSeconds) _nextAt = now + s.MinCooldownSeconds;
    }

    /// <returns>True when the engine should request an automatic activation now.</returns>
    public bool Update(in AutoSandevistanContext c, SandevistanAutoSettings s)
    {
        if (!s.AutoAllowed) { LastDecision = "AUTO OFF"; return false; }
        if (double.IsNaN(_nextAt)) _nextAt = c.Now + Gap(s, 2) * 0.5;
        if (s.MaxPerSession > 0 && SessionCount >= s.MaxPerSession) { LastDecision = "SESSION LIMIT REACHED"; return false; }
        if (c.Now < _nextAt) return false;

        var band = Math.Clamp(BandOf(c.Intensity), 0, 4);
        var weight = s.Frequency == SandevistanAutoFrequency.Custom ? s.BandWeights[band] : SandevistanAutoSettings.DefaultBandWeights()[band];
        string? blocked = weight <= 0.001 ? "INTENSITY TOO LOW"
            : !c.SandevistanIdle ? "ENGAGED OR RECHARGING"
            : c.Recovering ? "RECOVERY HOLD"
            : c.EpisodeOrEventActive && !s.DuringEpisodes ? "EPISODE RUNNING"
            : c.TimelinePlaying && !s.DuringTimelines ? "TIMELINE PLAYING"
            : c.ExplicitSoon ? "TIMELINE ACTIVATION AHEAD"
            : !c.BudgetFree ? "EFFECT BUDGET FULL"
            : null;
        if (blocked is not null)
        {
            LastDecision = blocked;
            _nextAt = c.Now + (weight <= 0.001 ? 10 : 3);
            return false;
        }
        var p = Math.Clamp(s.Probability * Math.Min(1.2, 0.4 + 0.6 * weight), 0, 1);
        if (rng.NextDouble() >= p)
        {
            LastDecision = "ROLL FAILED — RETRYING";
            _nextAt = c.Now + Math.Max(5, s.MinCooldownSeconds * 0.35);
            return false;
        }
        SessionCount++;
        _nextAt = c.Now + Gap(s, weight);
        LastDecision = "ENGAGED";
        return true;
    }

    private double Gap(SandevistanAutoSettings s, double weight)
    {
        var u = s.MinCooldownSeconds + (s.MaxCooldownSeconds - s.MinCooldownSeconds) * rng.NextDouble();
        var g = u * s.FrequencyGapScale / Math.Clamp(weight, 0.25, 2);
        return Math.Clamp(g, s.MinCooldownSeconds, s.MaxCooldownSeconds * Math.Max(1, s.FrequencyGapScale) * 2);
    }

    private static readonly double[] Thresholds = [0.2, 0.4, 0.6, 0.8];

    private static int BandOf(double intensity)
    {
        var b = 0;
        foreach (var t in Thresholds) if (intensity > t + 1e-9) b++;
        return b;
    }
}
