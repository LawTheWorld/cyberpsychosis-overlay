using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Core.Instability;

/// <summary>
/// Tracks the current instability (0..100) for a session. The level drives effect density and which
/// effects are eligible; strength is controlled separately by the master intensity.
/// </summary>
public sealed class InstabilityController
{
    private readonly IRandomSource _rng;
    private double _nextRandomChangeAt;

    public InstabilityController(IRandomSource rng) { _rng = rng; }

    public double Current { get; private set; }
    public double Target { get; private set; }

    public void Reset(InstabilitySettings s)
    {
        Target = ComputeTarget(s, 0, forceRandom: true);
        Current = Target;
    }

    public void Update(double dt, double sessionSeconds, InstabilitySettings s)
    {
        Target = ComputeTarget(s, sessionSeconds, forceRandom: false);
        // Manual changes should feel responsive; random/progressive transitions use the configured smoothing.
        var tau = s.Mode == InstabilityMode.Manual ? Math.Min(1.0, s.TransitionSeconds) : s.TransitionSeconds;
        Current = Math.Clamp(MathUtil.Approach(Current, Target, dt, tau), 0, 100);
    }

    private double ComputeTarget(InstabilitySettings s, double t, bool forceRandom)
    {
        switch (s.Mode)
        {
            case InstabilityMode.Progressive:
            {
                var duration = Math.Max(1, s.ProgressiveMinutes) * 60;
                var p = MathUtil.SmoothStep(0, 1, t / duration);
                return Math.Clamp(MathUtil.Lerp(s.ProgressiveStart, s.ProgressiveMax, p), 0, 100);
            }
            case InstabilityMode.Randomized:
            {
                var lo = Math.Min(s.RandomMin, s.RandomMax);
                var hi = Math.Max(s.RandomMin, s.RandomMax);
                var outOfRange = Target < lo - 1e-9 || Target > hi + 1e-9;
                if (forceRandom || outOfRange || t >= _nextRandomChangeAt)
                {
                    _nextRandomChangeAt = t + Math.Max(5, s.RandomChangeSeconds) * _rng.Range(0.5, 1.5);
                    return _rng.Range(lo, hi);
                }
                return Target;
            }
            default:
                return Math.Clamp(s.Level, 0, 100);
        }
    }

    /// <summary>
    /// Density multiplier applied to effect spawn rates. 1.0 at level 50, close to zero when stable,
    /// about 2.2× at system breakdown.
    /// </summary>
    public static double DensityFactor(double level)
    {
        var x = Math.Clamp(level, 0, 100) / 100.0;
        return 0.05 + 2.15 * Math.Pow(x, 1.25) / 1.0;
    }

    public static string TierName(double level) => level switch
    {
        <= 10 => "STABLE",
        <= 30 => "MINOR INTERFERENCE",
        <= 50 => "NEURAL INSTABILITY",
        <= 70 => "CYBERPSYCHOSIS",
        <= 90 => "CRITICAL",
        _ => "SYSTEM BREAKDOWN",
    };
}
