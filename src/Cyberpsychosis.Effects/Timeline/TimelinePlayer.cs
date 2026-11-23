using Cyberpsychosis.Core.Timeline;

namespace Cyberpsychosis.Effects.Timeline;

public enum TimelineState { Stopped, Playing, Paused }

/// <summary>Receives timeline events as the playhead crosses them (render thread).</summary>
public interface ITimelineSink
{
    void Sandevistan(double duration);
    void Episode(string id);
    void Recovery(double duration);
    void AudioCue(string id);
    /// <summary>Spawns the visual effect(s) of an effect-cue event. Optional (older sinks ignore effect lanes).</summary>
    void Effect(string effectId, TimelineEvent e) { }
}

/// <summary>
/// Timeline clock: play / pause / stop / restart / seek, loop or play-once, speed. Advances only when the host
/// lets it (session running, not paused). Fires each event exactly once per pass: events in (previous, current]
/// — plus those at exactly 0 when playback starts at 0 — including across loop wraps, never on seek.
/// Allocation-free. Render thread only.
/// </summary>
public sealed class TimelinePlayer
{
    public TimelineState State { get; private set; }
    public double Time { get; private set; }
    public long EventsFired { get; private set; }
    public int Loops { get; private set; }
    /// <summary>True when the next advance should include events at exactly <see cref="Time"/> (fresh start).</summary>
    private bool _inclusiveStart;

    public bool IsActive => State != TimelineState.Stopped;

    public void Play()
    {
        if (State == TimelineState.Stopped) { Time = 0; Loops = 0; _inclusiveStart = true; }
        State = TimelineState.Playing;
    }

    public void Pause() { if (State == TimelineState.Playing) State = TimelineState.Paused; }

    public void Stop()
    {
        State = TimelineState.Stopped;
        Time = 0;
        Loops = 0;
        _inclusiveStart = false;
    }

    public void Restart()
    {
        Time = 0;
        Loops = 0;
        _inclusiveStart = true;
        State = TimelineState.Playing;
    }

    /// <summary>Jumps without firing events in between. Events at exactly the target fire on the next advance.</summary>
    public void Seek(double time, double duration)
    {
        Time = Math.Clamp(double.IsFinite(time) ? time : 0, 0, Math.Max(0, duration));
        _inclusiveStart = true;
    }

    /// <summary>Advances by real <paramref name="dt"/> × speed and fires crossed events. Returns false when play-once finished.</summary>
    public bool Advance(double dt, IntensityTimeline tl, ITimelineSink sink)
    {
        if (State != TimelineState.Playing) return true;
        var duration = Math.Max(IntensityTimeline.MinDuration, tl.DurationSeconds);
        if (Time > duration) Time = duration; // the duration was shortened while playing
        var step = Math.Clamp(dt, 0, 0.25) * Math.Clamp(tl.Speed, 0.25, 4);
        var from = Time;
        var to = from + step;
        var inclusive = _inclusiveStart;
        _inclusiveStart = false;

        if (to < duration || (!tl.Loop && to >= duration))
        {
            var end = Math.Min(to, duration);
            Fire(tl, sink, from, end, inclusive);
            Time = end;
            if (!tl.Loop && to >= duration)
            {
                State = TimelineState.Stopped; // play once: done, the profile baseline takes over again
                return false;
            }
            return true;
        }

        // Loop wrap (at most a few times: dt is clamped and duration ≥ 1 s).
        Fire(tl, sink, from, duration, inclusive);
        var rest = to - duration;
        while (true)
        {
            Loops++;
            if (rest < duration) { Fire(tl, sink, 0, rest, true); Time = rest; return true; }
            Fire(tl, sink, 0, duration, true);
            rest -= duration;
        }
    }

    private void Fire(IntensityTimeline tl, ITimelineSink sink, double from, double to, bool inclusiveFrom)
    {
        var tracks = tl.Tracks;
        for (var ti = 0; ti < tracks.Count; ti++)
        {
            var track = tracks[ti];
            if (track.Muted || track.IsCurve) continue;
            var events = track.Events;
            for (var i = 0; i < events.Count; i++)
            {
                var e = events[i];
                var hit = inclusiveFrom ? e.Time >= from && e.Time <= to : e.Time > from && e.Time <= to;
                if (!hit) continue;
                EventsFired++;
                switch (track.Kind)
                {
                    case TrackKind.Sandevistan: sink.Sandevistan(e.Duration); break;
                    case TrackKind.Episode: if (e.Target.Length > 0) sink.Episode(e.Target); break;
                    case TrackKind.Recovery: sink.Recovery(e.Duration); break;
                    case TrackKind.AudioCue: if (e.Target.Length > 0) sink.AudioCue(e.Target); break;
                    case TrackKind.EffectCue: sink.Effect(track.EffectId, e); break;
                }
            }
        }
    }
}
