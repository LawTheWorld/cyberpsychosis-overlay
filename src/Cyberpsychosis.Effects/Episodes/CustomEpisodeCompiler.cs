using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Timeline;

namespace Cyberpsychosis.Effects.Episodes;

/// <summary>Kinds of non-effect actions an episode can contain.</summary>
public enum EpisodeActionKind { Sandevistan, AudioCue, Recovery }

/// <summary>A timed non-effect action: Sandevistan trigger (duration = engaged time), audio cue (target = cue id) or a
/// recovery hold inside the episode (duration = calm seconds; cues inside the hold are skipped).</summary>
public sealed record EpisodeAction(double At, EpisodeActionKind Kind, string Target = "", double Duration = 0);

/// <summary>
/// Extra tracks of a user-authored episode: master intensity keyframes (replace the built-in strength curve), per-effect
/// strength automation and timed actions. Built-in episodes have none.
/// </summary>
public sealed record EpisodeExtras(
    IReadOnlyList<Keyframe> Intensity,
    IReadOnlyDictionary<string, IReadOnlyList<Keyframe>> Automation,
    IReadOnlyList<EpisodeAction> Actions);

/// <summary>Turns <see cref="CustomEpisode"/>s (editable data) into immutable <see cref="EpisodeDefinition"/>s the scheduler runs.</summary>
public static class CustomEpisodeCompiler
{
    public static EpisodeDefinition Compile(CustomEpisode src)
    {
        var e = src.Clone().Sanitize();
        var tl = e.Timeline;
        var cues = new List<EpisodeCue>();
        var actions = new List<EpisodeAction>();
        IReadOnlyList<Keyframe> intensity = Array.Empty<Keyframe>();
        var automation = new Dictionary<string, IReadOnlyList<Keyframe>>(StringComparer.Ordinal);

        foreach (var t in tl.Tracks)
        {
            if (t.Muted) continue;
            switch (t.Kind)
            {
                case TrackKind.MasterIntensity:
                    intensity = t.Keyframes.Select(k => k.Clone()).ToArray();
                    break;
                case TrackKind.EffectStrength when t.EffectId.Length > 0:
                    automation[t.EffectId] = t.Keyframes.Select(k => k.Clone()).ToArray();
                    break;
                case TrackKind.EffectCue:
                    foreach (var ev in t.Events)
                    {
                        var ids = ev.Target.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (ids.Length == 0) ids = t.EffectId.Length > 0 ? [t.EffectId] : [];
                        if (ids.Length == 0) continue;
                        cues.Add(new EpisodeCue(ev.Time, ids.Take(8).ToArray(), ev.Duration, ev.Strength, ev.Count, ev.Chance, ev.Jitter,
                                                ev.AllDisplays ? CueTarget.AllDisplays : CueTarget.EpisodeDisplay));
                    }
                    break;
                case TrackKind.Sandevistan:
                    actions.AddRange(t.Events.Select(ev => new EpisodeAction(ev.Time, EpisodeActionKind.Sandevistan, "", ev.Duration)));
                    break;
                case TrackKind.AudioCue:
                    actions.AddRange(t.Events.Where(ev => ev.Target.Length > 0).Select(ev => new EpisodeAction(ev.Time, EpisodeActionKind.AudioCue, ev.Target)));
                    break;
                case TrackKind.Recovery:
                    actions.AddRange(t.Events.Select(ev => new EpisodeAction(ev.Time, EpisodeActionKind.Recovery, "", ev.Duration > 0 ? ev.Duration : 1)));
                    break;
            }
        }
        cues.Sort((a, b) => a.At.CompareTo(b.At));
        actions.Sort((a, b) => a.At.CompareTo(b.At));
        return new EpisodeDefinition(e.Id, e.Name.ToUpperInvariant(), e.Complexity, e.MinInstability, e.Scheduled ? e.Weight : 0,
                                     StrengthCurve.Flat, cues, e.Length, e.RecoverySeconds)
        {
            Extras = new EpisodeExtras(intensity, automation, actions),
        };
    }

    /// <summary>Built-in episodes followed by the compiled custom ones (custom ids never collide with built-ins).</summary>
    public static IReadOnlyList<EpisodeDefinition> Library(IReadOnlyList<CustomEpisode>? custom)
    {
        if (custom is null || custom.Count == 0) return EpisodeLibrary.All;
        var list = new List<EpisodeDefinition>(EpisodeLibrary.All);
        foreach (var c in custom)
            if (c is not null && EpisodeLibrary.Find(c.Id) is null) list.Add(Compile(c));
        return list;
    }
}
