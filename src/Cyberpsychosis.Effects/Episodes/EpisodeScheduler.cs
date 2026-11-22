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

    private readonly IReadOnlyList<EpisodeDefinition> _library;
    private readonly IRandomSource _rng;
    private readonly PlannedCue[] _plan = new PlannedCue[MaxPlannedCues];
    private readonly string?[] _choices = new string?[8];
    private int _planCount, _next;
    private EpisodeDefinition? _active;
    private double _start;
    private double _recoveryUntil = double.NegativeInfinity;
    private DisplaySurface? _surface;
    private string? _lastId;

    private struct PlannedCue
    {
        public double At;
        public string EffectId;
        public double Duration;
        public double Strength;
        public bool AllDisplays;
    }

    public EpisodeScheduler(IRandomSource rng, IReadOnlyList<EpisodeDefinition>? library = null)
    {
        _rng = rng;
        _library = library ?? EpisodeLibrary.All;
    }

    public EpisodeDefinition? Active => _active;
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
            if (!settings.Enabled) { Cancel(now, sink); return; }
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
        if (available < Math.Max(1, e.Cues.Count / 2)) return 0; // most of the episode would be missing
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
        _lastId = def.Id;
        _surface = surfaces[_rng.Next(surfaces.Count)];
        EpisodesStarted++;
        BuildPlan(def, sink);
    }

    /// <summary>Resolves this run's random variation into a sorted cue plan (fixed buffer, no allocation).</summary>
    private void BuildPlan(EpisodeDefinition def, IEpisodeSink sink)
    {
        _planCount = _next = 0;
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
            for (var k = 0; k < count && _planCount < MaxPlannedCues; k++)
                _plan[_planCount++] = new PlannedCue
                {
                    At = at + k * 0.06, EffectId = effect, Duration = cue.Duration, Strength = strength,
                    AllDisplays = cue.Target == CueTarget.AllDisplays,
                };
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
            var scale = c.Strength * EpisodeDefinition.Sample(def.Curve, c.At / Math.Max(0.1, def.Length)) * intensity;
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
