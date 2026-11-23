using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Effects.Episodes;

/// <summary>
/// Where episode cues go. Today: <see cref="EngineEpisodeSink"/> (spawns through <c>EffectEngine</c>).
/// After the Session A merge: an adapter over the engine's <c>SpawnStage</c> / <c>AnomalyDirector</c>
/// (see docs/INTEGRATION_SESSION_B.md). All calls happen on the render thread.
/// </summary>
public interface IEpisodeSink
{
    /// <summary>False while the host cannot run episodes (no session, paused) or another director owns the screen.</summary>
    bool Ready { get; }
    /// <summary>True if <paramref name="effectId"/> is registered, enabled and above zero strength.</summary>
    bool IsAvailable(string effectId);
    /// <summary>Spawns one instance. Returns false if refused (flash guard, budget, disabled).</summary>
    bool Spawn(string effectId, DisplaySurface surface, double strengthScale, double duration);
    /// <summary>Ends everything the current episode spawned (quick cancel fade, no new onsets).</summary>
    void Stabilize();
    /// <summary>Engages the Sandevistan for <paramref name="duration"/> seconds (0 = its configured time). Optional.</summary>
    void Sandevistan(double duration) { }
    /// <summary>Plays an audio cue. Optional.</summary>
    void AudioCue(string cueId) { }
}

public enum EpisodePhase { Idle, Running, Recovering }

/// <summary>
/// Runs Cyberpsychosis episodes: decides when one starts (Poisson rate × instability density × master
/// frequency), varies it randomly (alternative effects, optional cues, timing jitter, strength ±15%, count
/// ±1), fires its cues through an <see cref="IEpisodeSink"/>, then holds a recovery period. Seeded and
/// deterministic; allocation-free after construction. Single-threaded (render thread).
/// </summary>
public sealed class EpisodeScheduler
{
    public const int MaxPlannedCues = 64;

    private IReadOnlyList<EpisodeDefinition> _library;
    private readonly IRandomSource _rng;
    private readonly PlannedCue[] _plan = new PlannedCue[MaxPlannedCues];
    private readonly string?[] _choices = new string?[8];
    private int _planCount, _next;
    private EpisodeDefinition? _active;
    private double _start;
    private double _recoveryUntil = double.NegativeInfinity;
    private DisplaySurface? _surface;
    private string? _lastId;

    private enum CueKind : byte { Effect, Sandevistan, Audio, Recovery }

    private struct PlannedCue
    {
        public double At;
        public CueKind Kind;
        public string EffectId; // effect id, or audio cue id
        public double Duration;
        public double Strength;
        public bool AllDisplays;
    }

    private double _holdUntil = double.NegativeInfinity; // recovery hold inside an episode (episode time)
    private bool _triggered; // started by Trigger (not by random scheduling)

    public EpisodeScheduler(IRandomSource rng, IReadOnlyList<EpisodeDefinition>? library = null)
    {
        _rng = rng;
        _library = library ?? EpisodeLibrary.All;
    }

    public EpisodeDefinition? Active => _active;
    public IReadOnlyList<EpisodeDefinition> Library => _library;

    /// <summary>
    /// Replaces the episode library (built-ins + custom). Render thread only. A running episode keeps its own plan,
    /// so editing an episode while it plays never duplicates or re-fires cues.
    /// </summary>
    public void SetLibrary(IReadOnlyList<EpisodeDefinition> library) => _library = library ?? EpisodeLibrary.All;
    public long EpisodesStarted { get; private set; }
    public long CuesFired { get; private set; }
    public double RecoveryUntil => _recoveryUntil;

    public EpisodePhase PhaseAt(double now)
        => _active is not null ? EpisodePhase.Running : now < _recoveryUntil ? EpisodePhase.Recovering : EpisodePhase.Idle;

    /// <summary>
    /// Advances the scheduler. Call once per render tick while a session runs.
    /// <paramref name="now"/> is engine time in seconds; <paramref name="level"/> the instability (0..100).
    /// </summary>
    public void Update(double now, double dt, EpisodeSettings settings, double level, double masterFrequency,
                       IReadOnlyList<DisplaySurface> surfaces, IEpisodeSink sink)
    {
        if (_active is not null)
        {
            // Turning random episodes off cancels a randomly scheduled one; explicitly triggered episodes (previews,
            // timeline events, manual buttons) run to the end — emergency stop / pause cancel them separately.
            if (!settings.Enabled && !_triggered) { Cancel(now, sink); return; }
            RunCues(now, settings, surfaces, sink);
            if (now - _start >= _active.Length && _next >= _planCount) Finish(now, settings, sink);
            return;
        }

        if (!settings.Enabled || !sink.Ready || surfaces.Count == 0 || now < _recoveryUntil) return;
        var rate = Math.Clamp(settings.Frequency, 0, 3) / 60.0 * InstabilityController.DensityFactor(level) * Math.Clamp(masterFrequency, 0, 2);
        if (rate <= 0 || _rng.NextDouble() >= MathUtil.PoissonProbability(rate, dt)) return;
        var def = Pick(settings, level, sink);
        if (def is not null) Begin(def, now, surfaces, sink);
    }

    /// <summary>Starts a specific episode now (previews, tests, manual triggers). Ignores frequency and recovery.</summary>
    public bool Trigger(string id, double now, IReadOnlyList<DisplaySurface> surfaces, IEpisodeSink sink)
    {
        EpisodeDefinition? def = null;
        for (var li = 0; li < _library.Count; li++) if (_library[li].Id == id) { def = _library[li]; break; }
        if (def is null || surfaces.Count == 0) return false;
        if (_active is not null) sink.Stabilize();
        Begin(def, now, surfaces, sink);
        _triggered = true;
        return true;
    }

    /// <summary>Ends the running episode immediately (its instances get the engine's quick cancel fade) and starts recovery.</summary>
    public void Cancel(double now, IEpisodeSink sink, double recoverySeconds = 4)
    {
        if (_active is null) return;
        _active = null;
        _planCount = _next = 0;
        sink.Stabilize();
        _recoveryUntil = now + recoverySeconds;
    }

    /// <summary>
    /// Emergency stop: drops every pending cue at once, no recovery bookkeeping, no sink calls (the engine's
    /// <c>StopAll</c> already removed the instances). Safe to call from the render thread at any time.
    /// </summary>
    public void EmergencyStop()
    {
        _active = null;
        _planCount = _next = 0;
        _surface = null;
        _recoveryUntil = double.NegativeInfinity;
    }

    private EpisodeDefinition? Pick(EpisodeSettings settings, double level, IEpisodeSink sink)
    {
        double total = 0;
        for (var li = 0; li < _library.Count; li++) total += Weight(_library[li], settings, level, sink);
        if (total <= 0) return null;
        var roll = _rng.NextDouble() * total;
        EpisodeDefinition? last = null;
        for (var li = 0; li < _library.Count; li++)
        {
            var e = _library[li];
            var w = Weight(e, settings, level, sink);
            if (w <= 0) continue;
            last = e;
            roll -= w;
            if (roll <= 0) return e;
        }
        return last;
    }

    private double Weight(EpisodeDefinition e, EpisodeSettings settings, double level, IEpisodeSink sink)
    {
        if (e.Complexity > settings.MaxComplexity || e.MinInstability > level) return 0;
        var available = 0;
        for (var ci = 0; ci < e.Cues.Count; ci++) if (FirstAvailable(e.Cues[ci], sink)) available++;
        var needed = e.Cues.Count == 0 && e.Extras is { Actions.Count: > 0 } ? 0 : Math.Max(1, e.Cues.Count / 2);
        if (available < needed) return 0; // most of the episode would be missing
        return e.Weight * (e.Id == _lastId ? 0.3 : 1);
    }

    private static bool FirstAvailable(EpisodeCue c, IEpisodeSink sink)
    {
        for (var i = 0; i < c.EffectIds.Count; i++) if (sink.IsAvailable(c.EffectIds[i])) return true;
        return false;
    }

    private void Begin(EpisodeDefinition def, double now, IReadOnlyList<DisplaySurface> surfaces, IEpisodeSink sink)
    {
        _active = def;
        _start = now;
        _holdUntil = double.NegativeInfinity;
        _triggered = false;
        _lastId = def.Id;
        _surface = surfaces[_rng.Next(surfaces.Count)];
        EpisodesStarted++;
        BuildPlan(def, sink);
    }

    /// <summary>Resolves this run's random variation into a sorted cue plan (fixed buffer, no allocation).</summary>
    private void BuildPlan(EpisodeDefinition def, IEpisodeSink sink)
    {
        _planCount = _next = 0;
        // Actions (Sandevistan, audio, recovery) are few but structural: reserve their slots so a dense effect
        // track can never push them out of the fixed plan.
        var effectCap = MaxPlannedCues - Math.Min(def.Extras?.Actions.Count ?? 0, MaxPlannedCues / 2);
        for (var ci = 0; ci < def.Cues.Count; ci++)
        {
            var cue = def.Cues[ci];
            if (cue.Chance < 1 && _rng.NextDouble() >= cue.Chance) continue;
            var n = 0;
            for (var ii = 0; ii < cue.EffectIds.Count; ii++)
                if (n < _choices.Length && sink.IsAvailable(cue.EffectIds[ii])) _choices[n++] = cue.EffectIds[ii];
            if (n == 0) continue;
            var effect = _choices[_rng.Next(n)]!;
            var count = cue.Count > 1 ? Math.Max(1, cue.Count + _rng.Next(3) - 1) : 1;
            var at = Math.Max(0, cue.At + (_rng.NextDouble() * 2 - 1) * cue.Jitter);
            var strength = cue.Strength * (0.85 + 0.3 * _rng.NextDouble());
            for (var k = 0; k < count && _planCount < effectCap; k++)
                _plan[_planCount++] = new PlannedCue
                {
                    At = at + k * 0.06, Kind = CueKind.Effect, EffectId = effect, Duration = cue.Duration, Strength = strength,
                    AllDisplays = cue.Target == CueTarget.AllDisplays,
                };
        }
        if (def.Extras is { } extras)
        {
            for (var ai = 0; ai < extras.Actions.Count && _planCount < MaxPlannedCues; ai++)
            {
                var a = extras.Actions[ai];
                _plan[_planCount++] = new PlannedCue
                {
                    At = a.At, Duration = a.Duration, EffectId = a.Target, Strength = 1,
                    Kind = a.Kind switch { EpisodeActionKind.Sandevistan => CueKind.Sandevistan, EpisodeActionKind.AudioCue => CueKind.Audio, _ => CueKind.Recovery },
                };
            }
        }
        // Insertion sort by time (small n, no allocation).
        for (var i = 1; i < _planCount; i++)
        {
            var x = _plan[i];
            var j = i - 1;
            while (j >= 0 && _plan[j].At > x.At) { _plan[j + 1] = _plan[j]; j--; }
            _plan[j + 1] = x;
        }
    }

    private void RunCues(double now, EpisodeSettings settings, IReadOnlyList<DisplaySurface> surfaces, IEpisodeSink sink)
    {
        var def = _active!;
        var t = now - _start;
        var intensity = Math.Clamp(settings.Intensity, 0.2, 1.5);
        while (_next < _planCount && _plan[_next].At <= t)
        {
            ref var c = ref _plan[_next++];
            switch (c.Kind)
            {
                case CueKind.Sandevistan: sink.Sandevistan(c.Duration); CuesFired++; continue;
                case CueKind.Audio: if (c.EffectId.Length > 0) { sink.AudioCue(c.EffectId); CuesFired++; } continue;
                case CueKind.Recovery:
                    // Recovery inside the episode: stabilise now and skip effect cues during the hold.
                    sink.Stabilize();
                    _holdUntil = Math.Max(_holdUntil, c.At + Math.Max(0.1, c.Duration));
                    CuesFired++;
                    continue;
            }
            if (c.At < _holdUntil) continue;
            var scale = c.Strength * StrengthAt(def, c.EffectId, c.At) * intensity;
            if (scale <= 0.001) continue;
            if (c.AllDisplays)
            {
                for (var i = 0; i < surfaces.Count; i++) Fire(sink, c.EffectId, surfaces[i], scale, c.Duration);
            }
            else
            {
                var surface = FindSurface(surfaces, _surface) ?? surfaces[0];
                Fire(sink, c.EffectId, surface, scale, c.Duration);
            }
        }
    }

    /// <summary>
    /// Episode-level strength at episode time <paramref name="at"/>: the custom master keyframes (0–100 %) if the
    /// episode has them, else the built-in curve; times the effect's own automation curve if present.
    /// </summary>
    private static double StrengthAt(EpisodeDefinition def, string effectId, double at)
    {
        double s;
        if (def.Extras is { } x && x.Intensity.Count > 0 && Core.Timeline.TimelineMath.Evaluate(x.Intensity, at) is { } m)
            s = m / 100.0;
        else
            s = EpisodeDefinition.Sample(def.Curve, at / Math.Max(0.1, def.Length));
        if (def.Extras is { } y && y.Automation.TryGetValue(effectId, out var keys) && keys.Count > 0
            && Core.Timeline.TimelineMath.Evaluate(keys, at) is { } a)
            s *= a / 100.0;
        return s;
    }

    private void Fire(IEpisodeSink sink, string id, DisplaySurface surface, double scale, double duration)
    {
        if (sink.Spawn(id, surface, scale, duration)) CuesFired++;
    }

    private void Finish(double now, EpisodeSettings settings, IEpisodeSink sink)
    {
        var def = _active!;
        _active = null;
        _planCount = _next = 0;
        // Sudden stabilisation, then calm.
        sink.Stabilize();
        var recovery = Math.Max(settings.MinRecoverySeconds, def.RecoverySeconds * (0.8 + 0.4 * _rng.NextDouble()));
        _recoveryUntil = now + recovery;
    }

    private static DisplaySurface? FindSurface(IReadOnlyList<DisplaySurface> surfaces, DisplaySurface? wanted)
    {
        if (wanted is null) return null;
        for (var i = 0; i < surfaces.Count; i++) if (surfaces[i].DeviceName == wanted.DeviceName) return surfaces[i];
        return null;
    }
}
