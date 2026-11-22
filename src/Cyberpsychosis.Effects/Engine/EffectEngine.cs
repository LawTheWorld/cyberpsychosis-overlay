using System.Collections.Concurrent;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Episodes;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Effects.Engine;

public enum EngineCommandKind { StartSession, StopSession, StopAll, Preview, StopPreview, ClearInstances, Pause, Resume, TriggerEvent, TriggerEpisode }

public readonly record struct EngineCommand(EngineCommandKind Kind, string? EffectId = null, string? SurfaceDevice = null);

/// <summary>Snapshot of engine state for the dashboard. Published by the render thread.</summary>
public sealed record EngineStats
{
    public bool SessionActive { get; init; }
    public bool PreviewActive { get; init; }
    public int ActiveInstances { get; init; }
    public double InstabilityLevel { get; init; }
    public double SessionSeconds { get; init; }
    public long TotalSpawns { get; init; }
    public IReadOnlyList<string> ActiveEffectIds { get; init; } = Array.Empty<string>();
    public bool SessionLimitReached { get; init; }
    public bool Paused { get; init; }
    /// <summary>Name of the coordinated event currently running, or null.</summary>
    public string? ActiveEvent { get; init; }
    public PacingPhase Phase { get; init; }
    public long EventsStarted { get; init; }
    public ForegroundContext Context { get; init; }
    /// <summary>Name of the Cyberpsychosis episode currently running, or null.</summary>
    public string? ActiveEpisode { get; init; }
    public int TrackedWindows { get; init; }
    public static readonly EngineStats Empty = new();
}

/// <summary>
/// Owns running effect instances and decides when new ones spawn. Single-threaded: all methods except
/// <see cref="Publish"/>, <see cref="Enqueue"/> and <see cref="Stats"/> must be called from the render thread.
/// </summary>
public sealed class EffectEngine
{
    private readonly EffectRegistry _registry;
    private readonly IRandomSource _rng;
    private readonly ConcurrentQueue<EngineCommand> _commands = new();
    private readonly List<EffectInstance> _instances = new(32);
    private readonly Dictionary<string, double> _cooldownUntil = new(StringComparer.Ordinal);
    private readonly Queue<string> _recent = new();
    private readonly List<(EffectDefinition Def, double Weight)> _candidates = new(16);
    private readonly EffectRenderContext _ctx = new();
    private readonly InstabilityController _instability;
    private readonly FlashGuard _flashGuard = new();
    private readonly AnomalyDirector _director;
    private readonly Func<string, DisplaySurface, double, double?, RectF?, long?, bool> _stageSpawn;
    private readonly Action _stabilize;
    private readonly EpisodeScheduler _episodes;
    private readonly EngineEpisodeSink _episodeSink;
    private SandevistanDriver? _sandevistan;
    private volatile WindowSnapshot _windows = WindowSnapshot.Empty;
    private EngineConfig _config;
    private EngineConfig? _pendingConfig;
    private double _now;
    private double _sessionSeconds;
    private double _globalCooldownUntil;
    private long _totalSpawns;
    private bool _sessionLimitReached;
    private volatile EngineStats _stats = EngineStats.Empty;

    public EffectEngine(EffectRegistry registry, EngineConfig initialConfig, IRandomSource? rng = null)
    {
        _registry = registry;
        _rng = rng ?? new SeededRandom();
        _config = initialConfig;
        _instability = new InstabilityController(_rng);
        _flashGuard.MaxPerSecond = initialConfig.MaxFlashesPerSecond;
        _director = new AnomalyDirector(_rng);
        _stageSpawn = SpawnStageCallback;
        _stabilize = Stabilize;
        _episodes = new EpisodeScheduler(_rng);
        _episodeSink = new EngineEpisodeSink(this, registry);
    }

    /// <summary>Episode scheduler (render thread).</summary>
    public EpisodeScheduler Episodes => _episodes;

    /// <summary>
    /// Connects the manual Sandevistan controller. The engine then drives its visual every tick (after the
    /// scheduler), so StopAll / emergency stop also end the engagement. Call once, before the render thread starts.
    /// </summary>
    public void AttachSandevistan(SandevistanController controller)
        => _sandevistan = new SandevistanDriver(controller, this, _registry);

    public bool SessionActive { get; private set; }
    /// <summary>Session is running but hidden and frozen (instability, timers and instances preserved).</summary>
    public bool Paused { get; private set; }
    public AnomalyDirector Director => _director;
    /// <summary>True when something would be drawn (paused sessions draw nothing except previews).</summary>
    public bool HasVisibleContent => _instances.Count > 0 && (!Paused || HasPreview);
    public WindowSnapshot Windows => _windows;

    /// <summary>Thread-safe: publishes the latest window positions (bounds only).</summary>
    public void SetWindows(WindowSnapshot snapshot) => _windows = snapshot ?? WindowSnapshot.Empty;
    public int InstanceCount => _instances.Count;
    public IReadOnlyList<EffectInstance> Instances => _instances;
    public double InstabilityLevel => _instability.Current;
    public double Now => _now;
    /// <summary>
    /// Scheduling density factor (0.3..1). 1 normally; adaptive quality lowers it only as a last resort after
    /// all rendering reductions. Graphics quality itself never changes it (quality is independent of intensity).
    /// </summary>
    public double Quality { get; set; } = 1;
    /// <summary>Geometric render detail (0.4..1) from the graphics quality system; passed to effects.</summary>
    public double Detail { get => _detail; set => _detail = double.IsFinite(value) ? Math.Clamp(value, 0.4, 1) : 1; }
    private double _detail = 1;
    /// <summary>Temporal render detail (0.3..1): afterimage/echo/trail sample counts.</summary>
    public double TemporalDetail { get => _temporal; set => _temporal = double.IsFinite(value) ? Math.Clamp(value, 0.3, 1) : 1; }
    private double _temporal = 1;
    /// <summary>Animation-speed multiplier for instances (0.1..1, render thread). Set by the Sandevistan driver; visual only.</summary>
    public double TimeScale { get => _timeScale; set => _timeScale = double.IsFinite(value) ? Math.Clamp(value, 0.1, 1) : 1; }
    private double _timeScale = 1;
    public EngineStats Stats => _stats;
    public EngineConfig Config => _config;
    public bool HasPreview => _instances.Exists(i => i.IsPreview);
    /// <summary>Thread-safe: true while commands are queued but not yet processed.</summary>
    public bool HasPendingCommands => !_commands.IsEmpty || _pendingPreviews.Count > 0;

    /// <summary>Thread-safe: replaces the configuration at the start of the next update.</summary>
    public void Publish(EngineConfig config) => Volatile.Write(ref _pendingConfig, config);

    /// <summary>Thread-safe: queues a command processed at the start of the next update.</summary>
    public void Enqueue(EngineCommand cmd) => _commands.Enqueue(cmd);

    /// <summary>Advances time, processes commands, ages instances and schedules new ones.</summary>
    public void Update(double dt, IReadOnlyList<DisplaySurface> surfaces)
    {
        dt = Math.Clamp(dt, 0, 0.25); // avoid huge jumps after sleep/resume
        _now += dt;

        var pending = Interlocked.Exchange(ref _pendingConfig, null);
        if (pending is not null)
        {
            _config = pending;
            _flashGuard.MaxPerSecond = pending.MaxFlashesPerSecond;
        }

        RetryPendingPreviews(surfaces);
        while (_commands.TryDequeue(out var cmd)) Process(cmd, surfaces);

        var speedScale = _config.ReducedMotion ? 0.5 : 1.0;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            var inst = _instances[i];
            if (Paused && !inst.IsPreview) continue; // frozen while paused
            var cfg = _config.Effects.GetValueOrDefault(inst.Id);
            // Disabling a screen-wide effect type via safety settings removes running instances as well.
            if (cfg is null || (!_config.AllowScreenWide && cfg.Metadata.ScreenWide && !inst.Cancelled)) inst.Cancel();
            else if (!inst.IsPreview && !cfg.Enabled && !inst.Cancelled) inst.Cancel();
            inst.Advance(dt, (cfg?.Speed ?? 1) * speedScale * (inst is ITimeScaleExempt ? 1 : _timeScale));
            if (inst.IsFinished || !SurfaceExists(surfaces, inst.Surface)) _instances.RemoveAt(i);
        }

        if (SessionActive && !Paused)
        {
            _sessionSeconds += dt;
            _instability.Update(dt, _sessionSeconds, _config.Instability);
            if (_config.SessionLimitSeconds > 0 && _sessionSeconds >= _config.SessionLimitSeconds)
            {
                _sessionLimitReached = true;
                StopSession();
            }
            else
            {
                // Episodes and director events never overlap: the director only runs while no episode is
                // running or recovering, and the episode sink is not ready while the director owns the screen.
                if (_episodes.PhaseAt(_now) == EpisodePhase.Idle)
                    _director.Update(_now, dt, _config, _instability.Current, surfaces, _windows, _stageSpawn, _stabilize);
                _episodes.Update(_now, dt, _config.Episodes, _instability.Current, _config.MasterFrequency, surfaces, _episodeSink);
                Schedule(dt, surfaces);
            }
        }

        _sandevistan?.Update(surfaces);

        PublishStats();
    }

    /// <summary>Renders all instances belonging to <paramref name="surface"/> into <paramref name="batch"/>.</summary>
    public int Render(DisplaySurface surface, QuadBatch batch)
    {
        var added = 0;
        for (var i = 0; i < _instances.Count; i++)
        {
            var inst = _instances[i];
            if (inst.Surface.DeviceName != surface.DeviceName) continue;
            if (Paused && !inst.IsPreview) continue;
            var cfg = _config.Effects.GetValueOrDefault(inst.Id);
            if (cfg is null) continue;
            _ctx.ResetCounters();
            _ctx.Begin(batch, surface, inst, cfg, _config.ReducedMotion, _detail, _config.MaxLargeAreaOpacity, _windows, _config.Coverage, _temporal);
            inst.Render(_ctx);
            added += _ctx.QuadsAdded;
        }
        return added;
    }

    private static bool SurfaceExists(IReadOnlyList<DisplaySurface> surfaces, DisplaySurface s)
    {
        for (var i = 0; i < surfaces.Count; i++) if (surfaces[i].DeviceName == s.DeviceName) return true;
        return false;
    }

    private void Process(EngineCommand cmd, IReadOnlyList<DisplaySurface> surfaces)
    {
        switch (cmd.Kind)
        {
            case EngineCommandKind.StartSession:
                SessionActive = true;
                Paused = false;
                _director.Reset(_now);
                _sessionLimitReached = false;
                _sessionSeconds = 0;
                _cooldownUntil.Clear();
                _recent.Clear();
                _flashGuard.Reset();
                _instability.Reset(_config.Instability);
                _globalCooldownUntil = _now + 1.0; // brief calm before the first anomaly
                break;
            case EngineCommandKind.StopSession:
                StopSession();
                break;
            case EngineCommandKind.StopAll:
                SessionActive = false;
                Paused = false;
                _episodes.EmergencyStop();
                _pendingPreviews.Clear();
                _instances.Clear();
                break;
            case EngineCommandKind.ClearInstances:
                _instances.Clear();
                break;
            case EngineCommandKind.StopPreview:
                _pendingPreviews.Clear();
                foreach (var i in _instances) if (i.IsPreview) i.Cancel();
                break;
            case EngineCommandKind.Preview:
                StartPreview(cmd.EffectId, cmd.SurfaceDevice, surfaces);
                break;
            case EngineCommandKind.Pause:
                if (SessionActive) Paused = true;
                // Cue times are engine time, which keeps running while paused: end the episode so its
                // remaining cues cannot all fire at once on resume.
                if (Paused) _episodes.Cancel(_now, _episodeSink);
                break;
            case EngineCommandKind.Resume:
                Paused = false;
                break;
            case EngineCommandKind.TriggerEvent:
                if (cmd.EffectId is not null && SessionActive && !Paused)
                    _director.Trigger(cmd.EffectId, _now, surfaces, _windows);
                break;
            case EngineCommandKind.TriggerEpisode:
                if (cmd.EffectId is not null && SessionActive && !Paused && _director.ActiveEvent is null)
                    _episodes.Trigger(cmd.EffectId, _now, surfaces, _episodeSink);
                break;
        }
    }

    private void StopSession()
    {
        SessionActive = false;
        Paused = false;
        _episodes.EmergencyStop();
        foreach (var i in _instances) if (!i.IsPreview) i.Cancel();
    }

    private void StartPreview(string? id, string? device, IReadOnlyList<DisplaySurface> surfaces, double? since = null)
    {
        if (id is null || surfaces.Count == 0) return;
        var def = _registry.Find(id);
        var cfg = _config.Effects.GetValueOrDefault(id);
        if (def is null || cfg is null) return;
        var surface = surfaces.FirstOrDefault(s => s.DeviceName == device)
                      ?? surfaces.FirstOrDefault(s => s.IsPrimary) ?? surfaces[0];
        foreach (var i in _instances) if (i.IsPreview && i.Id == id) i.Cancel();
        var inst = def.CreateInstance(new SpawnContext
        {
            Surface = surface, Config = cfg, Random = _rng, IsPreview = true,
            ReducedMotion = _config.ReducedMotion, Quality = _detail, TemporalDetail = _temporal,
            Windows = _windows, Coverage = _config.Coverage,
        });
        if (inst.IsLargeArea && !_flashGuard.TryAcquire(_now))
        {
            // Never drop a preview: retry when the photosensitivity guard allows another large onset.
            _pendingPreviews.RemoveAll(p => p.Id == id);
            _pendingPreviews.Add((id, surface.DeviceName, since ?? _now));
            return;
        }
        _instances.Add(inst);
        _totalSpawns++;
    }

    private readonly List<(string Id, string Device, double Since)> _pendingPreviews = new();

    private void RetryPendingPreviews(IReadOnlyList<DisplaySurface> surfaces)
    {
        if (_pendingPreviews.Count == 0) return;
        var pending = _pendingPreviews.ToArray();
        _pendingPreviews.Clear();
        foreach (var p in pending)
            if (_now - p.Since < 5) StartPreview(p.Id, p.Device, surfaces, p.Since);
    }

    private void Schedule(double dt, IReadOnlyList<DisplaySurface> surfaces)
    {
        // While an event runs it owns the screen; afterwards the recovery period holds it stable.
        if (surfaces.Count == 0 || _now < _globalCooldownUntil || _director.ActiveEvent is not null || _director.Recovering(_now)
            || _episodes.PhaseAt(_now) != EpisodePhase.Idle) return;

        var budget = Math.Max(1, (int)Math.Ceiling(_config.MaxSimultaneous * Math.Clamp(Quality, 0.3, 1)));
        var running = 0;
        foreach (var i in _instances) if (!i.IsPreview && !i.Cancelled) running++;
        if (running >= budget) return;

        var level = _instability.Current;
        var density = InstabilityController.DensityFactor(level) * _config.MasterFrequency * Math.Clamp(Quality, 0.3, 1)
                      * _director.DensityMultiplier(_now);
        if (density <= 0) return;

        _candidates.Clear();
        foreach (var def in _registry.All)
        {
            var meta = def.Metadata;
            var cfg = _config.Effects.GetValueOrDefault(meta.Id);
            if (cfg is null || !cfg.Enabled || cfg.EffectiveStrength <= 0.001 || cfg.Frequency <= 0) continue;
            if (meta.ScreenWide && !_config.AllowScreenWide) continue;
            if (level < meta.MinInstability) continue;
            if (_cooldownUntil.TryGetValue(meta.Id, out var until) && _now < until) continue;
            if (meta.ScreenWide && IsRunning(meta.Id)) continue;

            var p = MathUtil.PoissonProbability(cfg.Frequency / 60.0 * density, dt);
            if (_recent.Contains(meta.Id)) p *= 0.4; // repetition avoidance
            if (_rng.NextDouble() < p) _candidates.Add((def, Math.Max(0.01, meta.Weight)));
        }
        if (_candidates.Count == 0) return;

        var chosen = PickWeighted(_candidates);
        var surface = surfaces[_rng.Next(surfaces.Count)];
        Spawn(chosen, surface);
    }

    private EffectDefinition PickWeighted(List<(EffectDefinition Def, double Weight)> list)
    {
        if (list.Count == 1) return list[0].Def;
        var total = 0.0;
        foreach (var c in list) total += c.Weight;
        var roll = _rng.NextDouble() * total;
        foreach (var c in list)
        {
            roll -= c.Weight;
            if (roll <= 0) return c.Def;
        }
        return list[^1].Def;
    }

    private bool IsRunning(string id)
    {
        foreach (var i in _instances) if (i.Id == id && !i.Cancelled) return true;
        return false;
    }

    /// <summary>Spawns a scheduled (non-preview) instance. Returns null if blocked by the flash guard.</summary>
    internal EffectInstance? Spawn(EffectDefinition def, DisplaySurface surface)
    {
        var cfg = _config.Effects[def.Metadata.Id];
        var inst = def.CreateInstance(new SpawnContext
        {
            Surface = surface, Config = cfg, Random = _rng, IsPreview = false,
            ReducedMotion = _config.ReducedMotion, Quality = _detail, TemporalDetail = _temporal,
            Windows = _windows, Coverage = _config.Coverage,
        });
        if (inst.IsLargeArea && !_flashGuard.TryAcquire(_now)) return null;
        _instances.Add(inst);
        _totalSpawns++;
        _cooldownUntil[def.Metadata.Id] = _now + cfg.Cooldown;
        _globalCooldownUntil = _now + _config.GlobalCooldown;
        _recent.Enqueue(def.Metadata.Id);
        while (_recent.Count > 2) _recent.Dequeue();
        return inst;
    }

    /// <summary>
    /// Spawns one stage of a coordinated event. Stages skip the global/per-effect cooldowns but still obey
    /// the flash guard and a hard instance cap. Returns null if the effect is unknown, disabled or blocked.
    /// </summary>
    internal EffectInstance? SpawnStage(string id, DisplaySurface surface, double strengthScale, double? duration, RectF? focus, long? focusWindow)
    {
        var def = _registry.Find(id);
        if (def is null || !_config.Effects.TryGetValue(id, out var cfg) || !cfg.Enabled || cfg.EffectiveStrength <= 0.001) return null;
        if (def.Metadata.ScreenWide && !_config.AllowScreenWide) return null;
        var cap = Math.Min(16, _config.MaxSimultaneous + 4);
        var running = 0;
        foreach (var i in _instances) if (!i.IsPreview && !i.Cancelled) running++;
        if (running >= cap) return null;
        var dmeta = def.Metadata.Find(ParamKeys.Duration);
        var dur = duration is { } d && dmeta is not null ? Math.Clamp(d, dmeta.Min, dmeta.Max) : duration;
        var inst = def.CreateInstance(new SpawnContext
        {
            Surface = surface, Config = cfg, Random = _rng, IsPreview = false,
            ReducedMotion = _config.ReducedMotion, Quality = _detail, TemporalDetail = _temporal,
            Windows = _windows, Coverage = _config.Coverage,
            StrengthScale = strengthScale, DurationOverride = dur, Focus = focus, FocusWindow = focusWindow,
        });
        if (inst.IsLargeArea && !_flashGuard.TryAcquire(_now)) return null;
        inst.IsEventStage = true;
        _instances.Add(inst);
        _totalSpawns++;
        return inst;
    }

    private bool SpawnStageCallback(string id, DisplaySurface surface, double scale, double? duration, RectF? focus, long? window)
        => SpawnStage(id, surface, scale, duration, focus, window) is not null;

    /// <summary>Sudden stabilisation: every running scheduled instance snaps away (0.2 s cancel fade).</summary>
    private void Stabilize()
    {
        // The manual Sandevistan is user-controlled: an event's stabilisation must not end it.
        foreach (var i in _instances) if (!i.IsPreview && i.Id != SandevistanEffect.Id) i.Cancel();
    }

    private void PublishStats()
    {
        var old = _stats;
        if (old.SessionActive == SessionActive && old.ActiveInstances == _instances.Count && old.TotalSpawns == _totalSpawns
            && Math.Abs(old.InstabilityLevel - _instability.Current) < 0.05 && Math.Abs(old.SessionSeconds - _sessionSeconds) < 0.25
            && old.SessionLimitReached == _sessionLimitReached && old.PreviewActive == HasPreview
            && old.Paused == Paused && ReferenceEquals(old.ActiveEvent, _director.ActiveEvent?.Name) && old.Phase == _director.Phase
            && old.Context == _windows.Context && old.TrackedWindows == _windows.Count
            && ReferenceEquals(old.ActiveEpisode, _episodes.Active?.Name))
            return; // avoid allocating a new snapshot every frame
        var ids = _instances.Count == 0 ? Array.Empty<string>() : _instances.Select(i => i.Id).Distinct().ToArray();
        _stats = new EngineStats
        {
            SessionActive = SessionActive,
            PreviewActive = HasPreview,
            ActiveInstances = _instances.Count,
            InstabilityLevel = _instability.Current,
            SessionSeconds = _sessionSeconds,
            TotalSpawns = _totalSpawns,
            ActiveEffectIds = ids,
            SessionLimitReached = _sessionLimitReached,
            Paused = Paused,
            ActiveEvent = _director.ActiveEvent?.Name,
            Phase = _director.Phase,
            EventsStarted = _director.EventsStarted,
            Context = _windows.Context,
            TrackedWindows = _windows.Count,
            ActiveEpisode = _episodes.Active?.Name,
        };
    }
}
