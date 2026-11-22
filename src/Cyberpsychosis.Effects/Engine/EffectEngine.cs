using System.Collections.Concurrent;
using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Effects.Engine;

public enum EngineCommandKind { StartSession, StopSession, StopAll, Preview, StopPreview, ClearInstances }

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
    }

    public bool SessionActive { get; private set; }
    public int InstanceCount => _instances.Count;
    public IReadOnlyList<EffectInstance> Instances => _instances;
    public double InstabilityLevel => _instability.Current;
    public double Now => _now;
    /// <summary>Adaptive quality factor (0.3..1) set by the performance monitor; scales density.</summary>
    public double Quality { get; set; } = 1;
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
            var cfg = _config.Effects.GetValueOrDefault(inst.Id);
            // Disabling a screen-wide effect type via safety settings removes running instances as well.
            if (cfg is null || (!_config.AllowScreenWide && cfg.Metadata.ScreenWide && !inst.Cancelled)) inst.Cancel();
            else if (!inst.IsPreview && !cfg.Enabled && !inst.Cancelled) inst.Cancel();
            inst.Advance(dt, (cfg?.Speed ?? 1) * speedScale * (inst is ITimeScaleExempt ? 1 : _timeScale));
            if (inst.IsFinished || !SurfaceExists(surfaces, inst.Surface)) _instances.RemoveAt(i);
        }

        if (SessionActive)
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
                Schedule(dt, surfaces);
            }
        }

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
            var cfg = _config.Effects.GetValueOrDefault(inst.Id);
            if (cfg is null) continue;
            _ctx.ResetCounters();
            _ctx.Begin(batch, surface, inst, cfg, _config.ReducedMotion, Quality, _config.MaxLargeAreaOpacity);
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
        }
    }

    private void StopSession()
    {
        SessionActive = false;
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
            ReducedMotion = _config.ReducedMotion, Quality = Quality,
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
        if (surfaces.Count == 0 || _now < _globalCooldownUntil) return;

        var budget = Math.Max(1, (int)Math.Ceiling(_config.MaxSimultaneous * Math.Clamp(Quality, 0.3, 1)));
        var running = 0;
        foreach (var i in _instances) if (!i.IsPreview && !i.Cancelled) running++;
        if (running >= budget) return;

        var level = _instability.Current;
        var density = InstabilityController.DensityFactor(level) * _config.MasterFrequency * Math.Clamp(Quality, 0.3, 1);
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
            ReducedMotion = _config.ReducedMotion, Quality = Quality,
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

    private void PublishStats()
    {
        var old = _stats;
        if (old.SessionActive == SessionActive && old.ActiveInstances == _instances.Count && old.TotalSpawns == _totalSpawns
            && Math.Abs(old.InstabilityLevel - _instability.Current) < 0.05 && Math.Abs(old.SessionSeconds - _sessionSeconds) < 0.25
            && old.SessionLimitReached == _sessionLimitReached && old.PreviewActive == HasPreview)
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
        };
    }
}
