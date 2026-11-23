using System.Text.Json.Serialization;

namespace Cyberpsychosis.Core.Timeline;

/// <summary>How the value moves from a keyframe to the next one.</summary>
public enum Interpolation
{
    /// <summary>Holds the value, then jumps at the next keyframe.</summary>
    Instant,
    Linear,
    /// <summary>Smooth ease-in-out.</summary>
    Smooth,
    /// <summary>Slow start, fast finish (exponential).</summary>
    Exponential,
    /// <summary>Four discrete steps.</summary>
    Stepped,
    /// <summary>Random jumps around the path (deterministic), converging on the next keyframe.</summary>
    Glitch,
}

public enum TrackKind
{
    /// <summary>Curve 0–100 %: replaces the profile's master intensity while the timeline plays.</summary>
    MasterIntensity,
    /// <summary>Curve 0–100 %: multiplies one effect's strength (0 = that effect is silenced).</summary>
    EffectStrength,
    /// <summary>Events: engage the Sandevistan (optional duration ends it early).</summary>
    Sandevistan,
    /// <summary>Events: start a Cyberpsychosis episode.</summary>
    Episode,
    /// <summary>Events: fire an audio cue (consumed by the audio engine).</summary>
    AudioCue,
    /// <summary>Events with a duration: stabilise everything and hold the screen calm.</summary>
    Recovery,
    /// <summary>
    /// Events: spawn one visual effect at an exact time (one lane per effect, <see cref="TimelineTrack.EffectId"/>).
    /// An event's <see cref="TimelineEvent.Target"/> may list alternatives ("id-a|id-b"); strength, count, chance and
    /// jitter add controlled random variation. Spawns go through the engine's stage path (flash guard, hard cap).
    /// </summary>
    EffectCue,
}

public sealed class Keyframe
{
    public double Time { get; set; }
    /// <summary>0–100 (%).</summary>
    public double Value { get; set; }
    /// <summary>Transition from this keyframe to the next.</summary>
    public Interpolation Interpolation { get; set; } = Interpolation.Linear;

    public Keyframe Clone() => (Keyframe)MemberwiseClone();
}

public sealed class TimelineEvent
{
    public double Time { get; set; }
    /// <summary>Seconds (Recovery hold, Sandevistan engaged time). 0 = default for the kind.</summary>
    public double Duration { get; set; }
    /// <summary>Episode id or audio cue id (unused for Sandevistan/Recovery). Effect cues: optional alternatives "a|b".</summary>
    public string Target { get; set; } = "";
    /// <summary>Effect cues: strength multiplier 0.1–1.5.</summary>
    public double Strength { get; set; } = 1;
    /// <summary>Effect cues: instances spawned (1–6).</summary>
    public int Count { get; set; } = 1;
    /// <summary>Effect cues: probability 0–1 that the cue fires in a given run (randomised variation).</summary>
    public double Chance { get; set; } = 1;
    /// <summary>Effect cues (episodes): random timing offset ± seconds (0–2).</summary>
    public double Jitter { get; set; }
    /// <summary>Effect cues: spawn on every display instead of one.</summary>
    public bool AllDisplays { get; set; }

    public TimelineEvent Clone() => (TimelineEvent)MemberwiseClone();
}

public sealed class TimelineTrack
{
    public TrackKind Kind { get; set; }
    /// <summary>Effect id for <see cref="TrackKind.EffectStrength"/>.</summary>
    public string EffectId { get; set; } = "";
    public bool Muted { get; set; }
    public List<Keyframe> Keyframes { get; set; } = new();
    public List<TimelineEvent> Events { get; set; } = new();

    [JsonIgnore] public bool IsCurve => Kind is TrackKind.MasterIntensity or TrackKind.EffectStrength;
    /// <summary>Tracks that exist once per effect (keyed by <see cref="EffectId"/>).</summary>
    [JsonIgnore] public bool IsPerEffect => Kind is TrackKind.EffectStrength or TrackKind.EffectCue;

    public TimelineTrack Clone() => new()
    {
        Kind = Kind, EffectId = EffectId, Muted = Muted,
        Keyframes = Keyframes.Select(k => k.Clone()).ToList(),
        Events = Events.Select(e => e.Clone()).ToList(),
    };

    /// <summary>Sorts by time; ties keep their relative order (stable), so evaluation is deterministic.</summary>
    public void Sort()
    {
        var k = Keyframes.Select((x, i) => (x, i)).OrderBy(p => p.x.Time).ThenBy(p => p.i).Select(p => p.x).ToList();
        Keyframes.Clear(); Keyframes.AddRange(k);
        var e = Events.Select((x, i) => (x, i)).OrderBy(p => p.x.Time).ThenBy(p => p.i).Select(p => p.x).ToList();
        Events.Clear(); Events.AddRange(e);
    }
}

/// <summary>
/// How much each engine dimension follows the timeline's master intensity (0 = ignores it, 1 = fully).
/// Each dimension uses its own response curve, so intensity is not a blind multiplier on everything.
/// </summary>
public sealed class IntensityMapping
{
    public double Strength { get; set; } = 1;
    public double Frequency { get; set; } = 0.8;
    public double Coverage { get; set; } = 0.5;
    public double MaxSimultaneous { get; set; } = 0.6;
    public double EpisodeSeverity { get; set; } = 0.7;
    public double EpisodeProbability { get; set; } = 0.8;

    public IntensityMapping Clone() => (IntensityMapping)MemberwiseClone();
}

/// <summary>
/// A profile's intensity automation: curve tracks (master, per-effect strength) and event tracks
/// (Sandevistan, episodes, audio cues, recovery) over <see cref="DurationSeconds"/>.
/// </summary>
public sealed class IntensityTimeline
{
    public const double MinDuration = 1, MaxDuration = 3600;
    public const int MaxTracks = 32, MaxItemsPerTrack = 512;

    /// <summary>When true the timeline plays automatically whenever a session starts.</summary>
    public bool Enabled { get; set; }
    public double DurationSeconds { get; set; } = 35;
    public bool Loop { get; set; } = true;
    /// <summary>Playback speed multiplier (0.25–4).</summary>
    public double Speed { get; set; } = 1;
    public IntensityMapping Mapping { get; set; } = new();
    public List<TimelineTrack> Tracks { get; set; } = new();

    public IntensityTimeline Clone() => new()
    {
        Enabled = Enabled, DurationSeconds = DurationSeconds, Loop = Loop, Speed = Speed,
        Mapping = (Mapping ?? new()).Clone(), Tracks = (Tracks ?? new()).Select(t => t.Clone()).ToList(),
    };

    public TimelineTrack? Master => Tracks.FirstOrDefault(t => t.Kind == TrackKind.MasterIntensity);

    public TimelineTrack GetOrAddTrack(TrackKind kind, string effectId = "")
    {
        var perEffect = kind is TrackKind.EffectStrength or TrackKind.EffectCue;
        var t = Tracks.FirstOrDefault(x => x.Kind == kind && (!perEffect || x.EffectId == effectId));
        if (t is not null) return t;
        if (Tracks.Count >= MaxTracks) throw new InvalidOperationException($"A timeline can have at most {MaxTracks} tracks.");
        t = new TimelineTrack { Kind = kind, EffectId = effectId };
        Tracks.Add(t);
        return t;
    }

    /// <summary>Clamps and repairs everything (NaN, ranges, ordering, limits). Returns the same instance.</summary>
    public IntensityTimeline Sanitize()
    {
        DurationSeconds = Clamp(DurationSeconds, MinDuration, MaxDuration, 35);
        Speed = Clamp(Speed, 0.25, 4, 1);
        Mapping ??= new();
        Mapping.Strength = Clamp(Mapping.Strength, 0, 1, 1);
        Mapping.Frequency = Clamp(Mapping.Frequency, 0, 1, 0.8);
        Mapping.Coverage = Clamp(Mapping.Coverage, 0, 1, 0.5);
        Mapping.MaxSimultaneous = Clamp(Mapping.MaxSimultaneous, 0, 1, 0.6);
        Mapping.EpisodeSeverity = Clamp(Mapping.EpisodeSeverity, 0, 1, 0.7);
        Mapping.EpisodeProbability = Clamp(Mapping.EpisodeProbability, 0, 1, 0.8);
        Tracks = (Tracks ?? new()).Where(t => t is not null && Enum.IsDefined(t.Kind)).Take(MaxTracks).ToList();
        // One master track; effect tracks unique per effect.
        var seen = new HashSet<string>();
        Tracks = Tracks.Where(t => seen.Add(t.IsPerEffect ? t.Kind + ":" + t.EffectId : t.Kind.ToString())).ToList();
        foreach (var t in Tracks)
        {
            t.EffectId ??= "";
            t.Keyframes = (t.Keyframes ?? new()).Where(k => k is not null).Take(MaxItemsPerTrack).ToList();
            t.Events = (t.Events ?? new()).Where(e => e is not null).Take(MaxItemsPerTrack).ToList();
            foreach (var k in t.Keyframes)
            {
                k.Time = Clamp(k.Time, 0, DurationSeconds, 0);
                k.Value = Clamp(k.Value, 0, 100, 50);
                if (!Enum.IsDefined(k.Interpolation)) k.Interpolation = Interpolation.Linear;
            }
            foreach (var e in t.Events)
            {
                e.Time = Clamp(e.Time, 0, DurationSeconds, 0);
                e.Duration = Clamp(e.Duration, 0, 600, 0);
                e.Target ??= "";
                e.Strength = Clamp(e.Strength, 0.1, 1.5, 1);
                e.Count = Math.Clamp(e.Count, 1, 6);
                e.Chance = Clamp(e.Chance, 0, 1, 1);
                e.Jitter = Clamp(e.Jitter, 0, 2, 0);
            }
            t.Sort();
        }
        return this;
    }

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    /// <summary>The example from the brief: 100 → 70 → 100, Sandevistan at 15 s, 40 % at 20 s, episode at 25 s, 100 % at 30 s.</summary>
    public static IntensityTimeline Example()
    {
        var t = new IntensityTimeline { Enabled = true, DurationSeconds = 35, Loop = true };
        var m = t.GetOrAddTrack(TrackKind.MasterIntensity);
        m.Keyframes.AddRange([
            new Keyframe { Time = 0, Value = 100, Interpolation = Interpolation.Smooth },
            new Keyframe { Time = 5, Value = 70, Interpolation = Interpolation.Smooth },
            new Keyframe { Time = 10, Value = 100, Interpolation = Interpolation.Linear },
            new Keyframe { Time = 20, Value = 40, Interpolation = Interpolation.Exponential },
            new Keyframe { Time = 30, Value = 100, Interpolation = Interpolation.Linear },
        ]);
        t.GetOrAddTrack(TrackKind.Sandevistan).Events.Add(new TimelineEvent { Time = 15, Duration = 4 });
        t.GetOrAddTrack(TrackKind.Episode).Events.Add(new TimelineEvent { Time = 25, Target = "terminal-psychosis" });
        return t;
    }
}
