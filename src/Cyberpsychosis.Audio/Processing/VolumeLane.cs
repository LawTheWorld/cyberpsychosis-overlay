using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Audio.Processing;

/// <summary>
/// A runtime gain modifier for one bus (music or ambience). The bus's effective level is <c>slider × <see cref="Gain"/></c>;
/// the saved slider is never touched. Envelopes are attack → hold → release shapes with an optional wobble; all of them
/// return exactly to 1, and the value is continuous (no steps), so the mixer's short smoothing is enough to avoid clicks.
/// <para>
/// Priority rule: a request below the highest active priority is dropped (never queued); an equal or higher request starts
/// and releases every lower envelope over its own attack, so there is a smooth hand-over and never two owners fighting.
/// Envelopes of the same priority multiply (a dip with a wobble on top). Fixed capacity, no allocation after construction.
/// </para>
/// </summary>
public sealed class VolumeLane
{
    public const int Capacity = 16;

    private struct Envelope
    {
        public bool Used;
        public int Priority;
        public int Tag;
        public double Start, Attack, HoldUntil, Release, ReleaseAt;
        public double Depth, Wobble, WobbleRate, Lift;
        public RecoveryCurve Curve;
    }

    private readonly Envelope[] _e = new Envelope[Capacity];

    /// <summary>Lowest gain automation may produce (relative to the slider).</summary>
    public double Floor { get; set; }
    /// <summary>Highest gain automation may produce (1 + lift).</summary>
    public double Ceiling { get; set; } = 1;

    /// <summary>Gain computed by the last <see cref="Update"/> (1 = the user's level).</summary>
    public double Gain { get; private set; } = 1;

    public int HighestPriority(double now)
    {
        var p = 0;
        for (var i = 0; i < Capacity; i++) if (_e[i].Used && !Finished(_e[i], now) && _e[i].Priority > p) p = _e[i].Priority;
        return p;
    }

    public bool AnyActive(double now, int tag = 0)
    {
        for (var i = 0; i < Capacity; i++)
            if (_e[i].Used && !Finished(_e[i], now) && (tag == 0 || _e[i].Tag == tag)) return true;
        return false;
    }

    /// <summary>
    /// Starts an envelope. <paramref name="hold"/> = <see cref="double.PositiveInfinity"/> holds until <see cref="ReleaseTag"/>.
    /// Returns false when a higher-priority envelope owns the lane.
    /// </summary>
    public bool Add(double now, int priority, double depth, double attack, double hold, double release,
                    RecoveryCurve curve = RecoveryCurve.Smooth, double wobble = 0, double wobbleRate = 0, double lift = 0, int tag = 0, double delay = 0)
    {
        if (HighestPriority(now) > priority) return false;
        var start = now + Math.Max(0, delay);
        attack = Math.Max(0.01, attack);
        for (var i = 0; i < Capacity; i++)
            if (_e[i].Used && _e[i].Priority < priority && !Finished(_e[i], now)) BeginRelease(ref _e[i], now, attack);
        var slot = FreeSlot(now);
        _e[slot] = new Envelope
        {
            Used = true, Priority = priority, Tag = tag, Start = start, Attack = attack,
            HoldUntil = double.IsPositiveInfinity(hold) ? double.PositiveInfinity : start + attack + Math.Max(0, hold),
            Release = Math.Max(0.02, release), ReleaseAt = double.NaN,
            Depth = Math.Clamp(depth, -0.5, 1), Wobble = Math.Clamp(wobble, 0, 1), WobbleRate = Math.Max(0, wobbleRate), Lift = Math.Clamp(lift, 0, 0.5),
            Curve = curve,
        };
        return true;
    }

    /// <summary>Releases every envelope with this tag over <paramref name="seconds"/> (null = its own release time).</summary>
    public void ReleaseTag(double now, int tag, double? seconds = null)
    {
        for (var i = 0; i < Capacity; i++)
            if (_e[i].Used && _e[i].Tag == tag && !Finished(_e[i], now)) BeginRelease(ref _e[i], now, seconds ?? _e[i].Release);
    }

    /// <summary>Releases everything at or below <paramref name="maxPriority"/> over <paramref name="seconds"/>.</summary>
    public void ReleaseAll(double now, double seconds, int maxPriority = int.MaxValue)
    {
        for (var i = 0; i < Capacity; i++)
            if (_e[i].Used && _e[i].Priority <= maxPriority && !Finished(_e[i], now)) BeginRelease(ref _e[i], now, seconds);
    }

    /// <summary>Emergency: back to exactly 1 now.</summary>
    public void ClearTag(int tag)
    {
        for (var i = 0; i < Capacity; i++)
            if (_e[i].Tag == tag) _e[i].Used = false;
    }

    public void Clear()
    {
        Array.Clear(_e);
        Gain = 1;
    }

    public double Update(double now)
    {
        var g = 1.0;
        for (var i = 0; i < Capacity; i++)
        {
            ref var e = ref _e[i];
            if (!e.Used) continue;
            if (Finished(e, now)) { e.Used = false; continue; }
            g *= GainOf(e, now);
        }
        Gain = Math.Clamp(g, Floor, Math.Max(1, Ceiling));
        if (!double.IsFinite(Gain)) Gain = 1;
        return Gain;
    }

    // ------------------------------------------------------------------ shape

    private static double Shape(double x, RecoveryCurve curve)
    {
        x = Math.Clamp(x, 0, 1);
        return curve switch
        {
            RecoveryCurve.Linear => x,
            RecoveryCurve.Exponential => 1 - Math.Pow(1 - x, 3),
            RecoveryCurve.Snap => x < 0.6 ? 0.15 * x / 0.6 : 0.15 + 0.85 * SmoothStep((x - 0.6) / 0.4),
            _ => SmoothStep(x),
        };
    }

    private static double SmoothStep(double x) => x * x * (3 - 2 * x);

    /// <summary>Envelope level 0..1 at time t (attack eases in, release follows the recovery curve).</summary>
    private static double Level(in Envelope e, double t)
    {
        if (t < e.Start) return 0;
        var releaseStart = double.IsNaN(e.ReleaseAt) ? e.HoldUntil : Math.Min(e.ReleaseAt, e.HoldUntil);
        if (t < releaseStart) return t < e.Start + e.Attack ? SmoothStep((t - e.Start) / e.Attack) : 1;
        var at = releaseStart < e.Start + e.Attack ? SmoothStep(Math.Max(0, releaseStart - e.Start) / e.Attack) : 1;
        if (releaseStart < e.Start) at = 0;
        return at * (1 - Shape((t - releaseStart) / e.Release, e.Curve));
    }

    private static double GainOf(in Envelope e, double t)
    {
        var x = Level(e, t);
        if (x <= 0) return 1;
        var g = 1 - e.Depth * x;
        if (e.Wobble > 0 && e.WobbleRate > 0)
        {
            var ph = 2 * Math.PI * e.WobbleRate * (t - e.Start);
            // Two incommensurate sines: irregular, never a mechanical tremolo.
            var w = 0.65 * Math.Sin(ph) + 0.35 * Math.Sin(ph * 2.37 + 1.3);
            g -= e.Wobble * x * 0.5 * (1 - w);              // dips up to the wobble depth …
            if (e.Lift > 0) g += e.Lift * x * Math.Max(0, w); // … and small lifts above the slider
        }
        return Math.Max(0, g);
    }

    private static bool Finished(in Envelope e, double now)
    {
        var releaseStart = double.IsNaN(e.ReleaseAt) ? e.HoldUntil : Math.Min(e.ReleaseAt, e.HoldUntil);
        return now >= releaseStart + e.Release;
    }

    private static void BeginRelease(ref Envelope e, double now, double seconds)
    {
        if (!double.IsNaN(e.ReleaseAt) && e.ReleaseAt <= now) return;
        if (e.HoldUntil <= now) return; // already releasing on its own schedule
        e.ReleaseAt = now;
        e.Release = Math.Max(0.02, seconds);
    }

    private int FreeSlot(double now)
    {
        for (var i = 0; i < Capacity; i++) if (!_e[i].Used || Finished(_e[i], now)) return i;
        // Full: replace the lowest-priority, oldest envelope.
        var v = 0;
        for (var i = 1; i < Capacity; i++)
            if (_e[i].Priority < _e[v].Priority || (_e[i].Priority == _e[v].Priority && _e[i].Start < _e[v].Start)) v = i;
        return v;
    }
}
