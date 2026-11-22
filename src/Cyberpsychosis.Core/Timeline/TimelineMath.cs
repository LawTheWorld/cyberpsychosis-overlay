namespace Cyberpsychosis.Core.Timeline;

/// <summary>
/// Curve evaluation shared by the engine and the editor (so the drawn curve is exactly what plays).
/// Allocation-free; keyframes must be sorted (see <see cref="TimelineTrack.Sort"/>).
/// </summary>
public static class TimelineMath
{
    /// <summary>
    /// Value (0–100) of a curve at <paramref name="time"/>, or null when the track has no keyframes. Before the
    /// first keyframe its value holds; after the last keyframe the last value holds (a looping timeline then
    /// jumps back to the start — add a keyframe at the end for a smooth wrap).
    /// </summary>
    public static double? Evaluate(IReadOnlyList<Keyframe> keys, double time)
    {
        var n = keys.Count;
        if (n == 0) return null;
        if (time <= keys[0].Time) return keys[0].Value;
        if (time >= keys[n - 1].Time) return keys[n - 1].Value;
        // Binary search for the segment [i, i+1] containing time.
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) >> 1;
            if (keys[mid].Time <= time) lo = mid; else hi = mid;
        }
        var a = keys[lo];
        var b = keys[hi];
        var len = b.Time - a.Time;
        if (len <= 1e-9) return b.Value; // coincident keyframes: the later one wins (instant jump)
        return Segment(a, b, (time - a.Time) / len, lo, time);
    }

    private static double Segment(Keyframe a, Keyframe b, double u, int segmentIndex, double time)
    {
        u = Math.Clamp(u, 0, 1);
        var k = Ease(a.Interpolation, u, segmentIndex, time);
        return Math.Clamp(a.Value + (b.Value - a.Value) * k, 0, 100);
    }

    /// <summary>Normalised progress 0..1 → eased 0..1 (may exceed for Glitch before clamping by the caller).</summary>
    public static double Ease(Interpolation mode, double u, int segmentIndex = 0, double time = 0)
    {
        switch (mode)
        {
            case Interpolation.Instant: return u >= 1 ? 1 : 0;
            case Interpolation.Linear: return u;
            case Interpolation.Smooth: return u * u * (3 - 2 * u);
            case Interpolation.Exponential: return u <= 0 ? 0 : (Math.Pow(2, 10 * u) - 1) / 1023.0;
            case Interpolation.Stepped: return Math.Min(1, Math.Floor(u * 4) / 3.0);
            case Interpolation.Glitch:
            {
                // ~12 Hz random jumps around the linear path, amplitude shrinking to zero at the end.
                var step = (long)Math.Floor(time * 12);
                var r = Hash(segmentIndex * 7919L + step) * 2 - 1;
                var amp = 0.45 * (1 - u) * (u < 0.92 ? 1 : 0);
                return u + r * amp;
            }
            default: return u;
        }
    }

    private static double Hash(long v)
    {
        unchecked
        {
            var x = (ulong)v * 0x9E3779B97F4A7C15UL;
            x ^= x >> 31; x *= 0xBF58476D1CE4E5B9UL; x ^= x >> 27; x *= 0x94D049BB133111EBUL; x ^= x >> 31;
            return (x >> 11) * (1.0 / (1UL << 53));
        }
    }

    public static double Snap(double time, double grid) => grid > 0 ? Math.Round(time / grid) * grid : time;
}

/// <summary>
/// Editing operations used by the Timeline Studio (pure functions on the model; unit-tested). All operations
/// keep tracks sorted and respect <see cref="IntensityTimeline.MaxItemsPerTrack"/> and the duration.
/// </summary>
public static class TimelineEditing
{
    public static Keyframe AddKeyframe(IntensityTimeline tl, TimelineTrack track, double time, double value, Interpolation interp = Interpolation.Linear)
    {
        if (track.Keyframes.Count >= IntensityTimeline.MaxItemsPerTrack) throw new InvalidOperationException("Too many keyframes on this track.");
        var k = new Keyframe { Time = Math.Clamp(time, 0, tl.DurationSeconds), Value = Math.Clamp(value, 0, 100), Interpolation = interp };
        track.Keyframes.Add(k);
        track.Sort();
        return k;
    }

    public static TimelineEvent AddEvent(IntensityTimeline tl, TimelineTrack track, double time, string target = "", double duration = 0)
    {
        if (track.Events.Count >= IntensityTimeline.MaxItemsPerTrack) throw new InvalidOperationException("Too many events on this track.");
        var e = new TimelineEvent { Time = Math.Clamp(time, 0, tl.DurationSeconds), Target = target ?? "", Duration = Math.Max(0, duration) };
        track.Events.Add(e);
        track.Sort();
        return e;
    }

    public static void Move(IntensityTimeline tl, TimelineTrack track, Keyframe k, double time, double value)
    {
        k.Time = Math.Clamp(time, 0, tl.DurationSeconds);
        k.Value = Math.Clamp(value, 0, 100);
        track.Sort();
    }

    public static void Move(IntensityTimeline tl, TimelineTrack track, TimelineEvent e, double time)
    {
        e.Time = Math.Clamp(time, 0, tl.DurationSeconds);
        track.Sort();
    }

    /// <summary>Copies keyframes as offsets relative to the earliest one (for paste at any time).</summary>
    public static List<Keyframe> Copy(IEnumerable<Keyframe> selection)
    {
        var list = selection.OrderBy(k => k.Time).Select(k => k.Clone()).ToList();
        if (list.Count == 0) return list;
        var t0 = list[0].Time;
        foreach (var k in list) k.Time -= t0;
        return list;
    }

    /// <summary>Pastes a clipboard (relative times) at <paramref name="at"/>. Keys past the end are dropped. Returns the pasted keys.</summary>
    public static List<Keyframe> Paste(IntensityTimeline tl, TimelineTrack track, IReadOnlyList<Keyframe> clipboard, double at)
    {
        var pasted = new List<Keyframe>();
        foreach (var c in clipboard)
        {
            var t = at + c.Time;
            if (t > tl.DurationSeconds + 1e-9 || track.Keyframes.Count >= IntensityTimeline.MaxItemsPerTrack) break;
            var k = c.Clone();
            k.Time = Math.Clamp(t, 0, tl.DurationSeconds);
            track.Keyframes.Add(k);
            pasted.Add(k);
        }
        track.Sort();
        return pasted;
    }

    /// <summary>Duplicates a section: copies the selected keys and places them right after the selection (span + gap).</summary>
    public static List<Keyframe> DuplicateSection(IntensityTimeline tl, TimelineTrack track, IReadOnlyCollection<Keyframe> selection, double gap = 1)
    {
        if (selection.Count == 0) return new();
        var end = selection.Max(k => k.Time);
        return Paste(tl, track, Copy(selection), end + Math.Max(gap, 0.01));
    }

    public static void Delete(TimelineTrack track, IEnumerable<Keyframe> selection)
    {
        var set = selection.ToHashSet();
        track.Keyframes.RemoveAll(set.Contains);
    }

    public static void Delete(TimelineTrack track, IEnumerable<TimelineEvent> selection)
    {
        var set = selection.ToHashSet();
        track.Events.RemoveAll(set.Contains);
    }

    /// <summary>Changes the duration; items beyond the new end are clamped onto it (never silently deleted).</summary>
    public static void SetDuration(IntensityTimeline tl, double seconds)
    {
        tl.DurationSeconds = Math.Clamp(seconds, IntensityTimeline.MinDuration, IntensityTimeline.MaxDuration);
        foreach (var t in tl.Tracks)
        {
            foreach (var k in t.Keyframes) k.Time = Math.Min(k.Time, tl.DurationSeconds);
            foreach (var e in t.Events) e.Time = Math.Min(e.Time, tl.DurationSeconds);
            t.Sort();
        }
    }
}
