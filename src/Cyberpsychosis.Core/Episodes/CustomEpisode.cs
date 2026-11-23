using System.Text.Json.Serialization;
using Cyberpsychosis.Core.Timeline;

namespace Cyberpsychosis.Core.Episodes;

/// <summary>
/// A user-authored audiovisual episode (Episode Studio). Its content is a multi-track timeline:
/// <list type="bullet">
/// <item>Effect cue lanes (<see cref="TrackKind.EffectCue"/>): which effects fire when, with strength, count,
/// chance, jitter and alternatives.</item>
/// <item>Master intensity keyframes (<see cref="TrackKind.MasterIntensity"/>): scale every cue's strength at the
/// moment it fires (e.g. 100 → 70 → 100 → 40 → 100).</item>
/// <item>Per-effect automation (<see cref="TrackKind.EffectStrength"/>): scales that effect's cues.</item>
/// <item>Sandevistan triggers, audio cues and recovery holds (event lanes).</item>
/// </list>
/// The episode length is the timeline's <see cref="IntensityTimeline.DurationSeconds"/>. Afterwards the screen
/// stabilises and stays calm for <see cref="RecoverySeconds"/>.
/// </summary>
public sealed class CustomEpisode
{
    public const int MaxEpisodes = 64;
    public const double MaxLength = 120;
    public const string IdPrefix = "custom-";

    public string Id { get; set; } = IdPrefix + Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "NEW EPISODE";
    /// <summary>1–4: compared with the profile's maximum episode complexity.</summary>
    public int Complexity { get; set; } = 2;
    /// <summary>Instability (0–100) below which the scheduler never picks this episode.</summary>
    public double MinInstability { get; set; }
    /// <summary>Relative selection weight among eligible episodes (0.1–3).</summary>
    public double Weight { get; set; } = 1;
    /// <summary>When false the episode only runs when triggered (preview, timeline event, manual).</summary>
    public bool Scheduled { get; set; } = true;
    /// <summary>Calm period after the episode (2–60 s), jittered ±20 % per run.</summary>
    public double RecoverySeconds { get; set; } = 5;
    public IntensityTimeline Timeline { get; set; } = new() { DurationSeconds = 6, Loop = false };

    [JsonIgnore] public double Length => Timeline.DurationSeconds;

    public CustomEpisode Clone() => new()
    {
        Id = Id, Name = Name, Complexity = Complexity, MinInstability = MinInstability, Weight = Weight,
        Scheduled = Scheduled, RecoverySeconds = RecoverySeconds, Timeline = (Timeline ?? new()).Clone(),
    };

    /// <summary>Clamps and repairs every field. Returns the same instance.</summary>
    public CustomEpisode Sanitize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = IdPrefix + Guid.NewGuid().ToString("N")[..8];
        if (!Id.StartsWith(IdPrefix, StringComparison.Ordinal)) Id = IdPrefix + Id;
        Id = new string(Id.Where(c => char.IsLetterOrDigit(c) || c == '-').Take(48).ToArray()).ToLowerInvariant();
        Name = string.IsNullOrWhiteSpace(Name) ? "UNTITLED EPISODE" : Name.Trim()[..Math.Min(40, Name.Trim().Length)];
        Complexity = Math.Clamp(Complexity, 1, 4);
        MinInstability = Clamp(MinInstability, 0, 100, 0);
        Weight = Clamp(Weight, 0.1, 3, 1);
        RecoverySeconds = Clamp(RecoverySeconds, 2, 60, 5);
        Timeline = (Timeline ?? new()).Sanitize();
        Timeline.DurationSeconds = Math.Min(Timeline.DurationSeconds, MaxLength);
        Timeline.Sanitize(); // re-clamp items after the length cap
        Timeline.Enabled = false;
        Timeline.Loop = false;
        Timeline.Speed = 1;
        return this;
    }

    /// <summary>Sanitises a library: drops nulls, repairs entries, makes ids unique, caps the count.</summary>
    public static List<CustomEpisode> SanitizeLibrary(List<CustomEpisode>? list)
    {
        var result = new List<CustomEpisode>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in list ?? new())
        {
            if (e is null || result.Count >= MaxEpisodes) continue;
            e.Sanitize();
            var baseId = e.Id;
            for (var n = 2; !ids.Add(e.Id); n++) e.Id = baseId + "-" + n;
            result.Add(e);
        }
        return result;
    }

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    /// <summary>A starter episode: master 100 → 70 → 100 → 40 → 100 with effect cues, a Sandevistan trigger,
    /// an audio cue and a recovery hold, so the editor never opens on an empty canvas.</summary>
    public static CustomEpisode Starter(string name = "NEW EPISODE")
    {
        var e = new CustomEpisode { Name = name, Timeline = new IntensityTimeline { DurationSeconds = 10, Loop = false } };
        var tl = e.Timeline;
        tl.GetOrAddTrack(TrackKind.MasterIntensity).Keyframes.AddRange([
            new Keyframe { Time = 0, Value = 100, Interpolation = Interpolation.Smooth },
            new Keyframe { Time = 2, Value = 70, Interpolation = Interpolation.Smooth },
            new Keyframe { Time = 4, Value = 100, Interpolation = Interpolation.Exponential },
            new Keyframe { Time = 6, Value = 40, Interpolation = Interpolation.Linear },
            new Keyframe { Time = 8, Value = 100, Interpolation = Interpolation.Instant },
        ]);
        tl.GetOrAddTrack(TrackKind.EffectCue, "rgb-desync").Events.Add(new TimelineEvent { Time = 0, Duration = 0.8 });
        tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing").Events.AddRange([
            new TimelineEvent { Time = 1.2, Count = 2, Jitter = 0.1 },
            new TimelineEvent { Time = 7.2, Count = 3, Strength = 1.2, Jitter = 0.1 },
        ]);
        tl.GetOrAddTrack(TrackKind.EffectCue, "neural-fracture").Events.Add(new TimelineEvent { Time = 3.6, Duration = 1.8, Chance = 0.8 });
        tl.GetOrAddTrack(TrackKind.EffectCue, "reality-shatter").Events.Add(new TimelineEvent { Time = 8.0, Duration = 1.8, Target = "reality-shatter|frame-collapse" });
        tl.GetOrAddTrack(TrackKind.Sandevistan).Events.Add(new TimelineEvent { Time = 4.4, Duration = 1.5 });
        tl.GetOrAddTrack(TrackKind.AudioCue).Events.Add(new TimelineEvent { Time = 6, Target = "breakdown" });
        tl.GetOrAddTrack(TrackKind.Recovery).Events.Add(new TimelineEvent { Time = 9.6, Duration = 0.4 });
        return e.Sanitize();
    }
}
