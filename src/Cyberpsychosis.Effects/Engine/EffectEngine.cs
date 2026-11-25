using System.Collections.Concurrent;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Episodes;
using Cyberpsychosis.Effects.Sandevistan;
using Cyberpsychosis.Effects.Timeline;
using Cyberpsychosis.Core.Timeline;

namespace Cyberpsychosis.Effects.Engine;

public enum EngineCommandKind { StartSession, StopSession, StopAll, Preview, StopPreview, ClearInstances, Pause, Resume, TriggerEvent, TriggerEpisode,
    TimelinePlay, TimelinePause, TimelineStop, TimelineRestart, TimelineSeek,
    /// <summary>Ends the running episode now (quick fades, 1 s recovery) without stopping the session.</summary>
    CancelEpisode,
    /// <summary>Restarts the session-duration timer (the full duration is available again). Instability progress is kept.</summary>
    ResetSessionTimer }

public readonly record struct EngineCommand(EngineCommandKind Kind, string? EffectId = null, string? SurfaceDevice = null, double Value = 0);

/// <summary>
/// Receives audio-relevant moments from the render thread, exactly when they happen (one shared clock). Calls must
/// be cheap and non-blocking; the audio front end only enqueues mixer commands.
/// </summary>
public interface IAudioEventSink
{
    void EffectStarted(string effectId, float pan, bool preview);
    SoundMoment CueMoment(string id) => SoundMoment.Activation;
    void EffectMoment(string id, SoundMoment moment, float pan, bool preview) { }
    void EffectPreviewsStopped() { }
    void EpisodeStarted(string episodeId, int complexity);
    void EpisodeEnded();
    void DirectorEventStarted(string name);
    /// <summary>Sudden stabilisation / recovery (director end, timeline recovery).</summary>
    void Stabilized();
    void SandevistanPhaseChanged(SandevistanPhase phase);
    void SandevistanPhaseChanged(SandevistanPhase phase, SandevistanSource source) => SandevistanPhaseChanged(phase);
    void TimelineCue(string cueId);
}

/// <summary>Where the master intensity currently comes from (precedence: manual override &gt; timeline &gt; profile).</summary>
public enum MasterSource { Profile, Timeline, ManualOverride }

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
    /// <summary>Running time counted toward the session duration (excludes pauses; restartable).</summary>
    public double SessionTimerSeconds { get; init; }
    /// <summary>Configured session duration in seconds; 0 = unlimited.</summary>
    public double SessionLimitSeconds { get; init; }
    public bool Paused { get; init; }
    /// <summary>Name of the coordinated event currently running, or null.</summary>
    public string? ActiveEvent { get; init; }
    public PacingPhase Phase { get; init; }
    public long EventsStarted { get; init; }
    public ForegroundContext Context { get; init; }
    /// <summary>Name of the Cyberpsychosis episode currently running, or null.</summary>
    public string? ActiveEpisode { get; init; }
    public TimelineState TimelineState { get; init; }
    public double TimelineTime { get; init; }
    /// <summary>Master intensity actually in effect (0..1).</summary>
    public double EffectiveMaster { get; init; }
    public MasterSource MasterSource { get; init; }
    public string? LastTimelineEvent { get; init; }
    public bool Recovering { get; init; }
    /// <summary>Authoritative cyberpsychosis intensity 0..1 (timeline curve when it drives the master, else instability).</summary>
    public double NeuralIntensity { get; init; }
    /// <summary>Who started the current/last Sandevistan engagement.</summary>
    public SandevistanSource SandevistanSource { get; init; }
    public int AutoSandevistanCount { get; init; }
    /// <summary>Seconds until the scheduler's next automatic attempt (NaN = none planned / auto off).</summary>
    public double AutoSandevistanIn { get; init; } = double.NaN;
    public string AutoSandevistanDecision { get; init; } = "";
    public int TrackedWindows { get; init; }
    public bool GamingActive { get; init; }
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
    private SandevistanController? _sandevistanController;
    private readonly TimelinePlayer _timeline = new();
    private readonly TimelineSink _timelineSink;
    private readonly Dictionary<string, double> _effectMul = new(StringComparer.Ordinal);
    private readonly Core.Episodes.EpisodeSettings _episodeScratch = new();
    private double _master = 0.5, _freqFactor = 1, _coverageFactor = 1, _maxSimFactor = 1;
    private MasterSource _masterSource;
    private double _recoveryUntil = double.NegativeInfinity;
    private double _sandevistanReleaseAt = double.PositiveInfinity;
    private string? _lastTimelineEvent;
    private volatile bool _manualOverride;
    private EpisodeDefinition? _audioEpisode;
    private EventTemplate? _audioEvent;
    private SandevistanPhase _audioSvPhase;
    private readonly AutoSandevistanScheduler _autoSv;
    private SandevistanSource _svSource;
    private int _svClaimGeneration = -1;
    private SandevistanSource _svClaimSource;
    private double _neural, _timelineValue = double.NaN;
    private volatile float _liveIntensity;

    /// <summary>Audio hook (set before the render thread starts). Null = silent.</summary>
    public IAudioEventSink? Audio { get; set; }
    private volatile WindowSnapshot _windows = WindowSnapshot.Empty;
    private EngineConfig _config;
    private EngineConfig? _pendingConfig;
    private double _now;
    private double _sessionSeconds;
    private double _timerSeconds;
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
        _episodes = new EpisodeScheduler(_rng, initialConfig.EpisodeLibrary);
        _episodeSink = new EngineEpisodeSink(this, registry);
        _timelineSink = new TimelineSink(this);
        _autoSv = new AutoSandevistanScheduler(_rng);
    }

    /// <summary>Thread-safe: the authoritative cyberpsychosis intensity (0..1) for audio and UI polling.</summary>
    public double LiveIntensity => _liveIntensity;
    /// <summary>Automatic Sandevistan scheduler (render thread).</summary>
    public AutoSandevistanScheduler AutoSandevistan => _autoSv;

    /// <summary>Timeline clock (render thread).</summary>
    public TimelinePlayer Timeline => _timeline;

    /// <summary>
    /// Thread-safe: while true the timeline's master curve is ignored and the profile's master intensity applies
    /// (event tracks and per-effect curves keep running). Precedence: emergency stop &gt; pause &gt; manual override &gt; timeline &gt; profile.
    /// </summary>
    public bool ManualMasterOverride { get => _manualOverride; set => _manualOverride = value; }

    /// <summary>Audio cue fired by the timeline (render thread). The audio engine subscribes.</summary>
    public event Action<string>? AudioCue;

    private volatile float _livePlayhead, _liveMaster;
    /// <summary>Thread-safe, allocation-free playhead for UI polling (updated every frame).</summary>
    public double LivePlayhead => _livePlayhead;
    /// <summary>Thread-safe effective master (0..1) for UI polling.</summary>
    public double LiveMaster => _liveMaster;

    /// <summary>Master intensity in effect this frame (0..1).</summary>
    public double EffectiveMaster => _master;

    /// <summary>Live effective strength: configured × effective master × per-effect timeline curve; 0 when disabled.</summary>
    public double EffectiveStrengthOf(ResolvedEffectConfig cfg)
    {
        if (!cfg.Enabled) return 0;
        var mul = _effectMul.Count > 0 && _effectMul.TryGetValue(cfg.Metadata.Id, out var m) ? m : 1;
        return Math.Clamp(cfg.ConfiguredStrength * _master * mul, 0, 1);
    }

    private bool InRecovery => _now < _recoveryUntil;

    /// <summary>True while Gaming Mode rules apply (auto-switch on and the foreground is borderless fullscreen).</summary>
    public bool GamingActive { get; private set; }

    /// <summary>Screen-wide effects allowed right now (safety switch, and not blocked by Gaming Mode).</summary>
    public bool AllowScreenWideNow => _config.AllowScreenWide && !(GamingActive && _config.Gaming.BlockScreenWide);
    private IReadOnlyList<DisplaySurface> _surfacesForTimeline = Array.Empty<DisplaySurface>();

    /// <summary>Episode scheduler (render thread).</summary>
    public EpisodeScheduler Episodes => _episodes;

    /// <summary>
    /// Connects the manual Sandevistan controller. The engine then drives its visual every tick (after the
    /// scheduler), so StopAll / emergency stop also end the engagement. Call once, before the render thread starts.
    /// </summary>
    public void AttachSandevistan(SandevistanController controller)
    {
        _sandevistanController = controller;
        _sandevistan = new SandevistanDriver(controller, this, _registry);
    }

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
        _surfacesForTimeline = surfaces;

        var pending = Interlocked.Exchange(ref _pendingConfig, null);
        if (pending is not null)
        {
            _config = pending;
            _flashGuard.MaxPerSecond = pending.MaxFlashesPerSecond;
            if (!ReferenceEquals(_episodes.Library, pending.EpisodeLibrary)) _episodes.SetLibrary(pending.EpisodeLibrary);
        }

        RetryPendingPreviews(surfaces);
        while (_commands.TryDequeue(out var cmd)) Process(cmd, surfaces);

        // Timeline: advances only while the session runs unpaused; then the intensity mapping is resolved.
        if (SessionActive && !Paused) _timeline.Advance(dt, _config.Timeline, _timelineSink);
        if (_now >= _sandevistanReleaseAt) { _sandevistanReleaseAt = double.PositiveInfinity; _sandevistanController?.RequestDeactivate(); }
        // Activation mode DISABLED ends any engagement (whatever started it).
        if (_config.SandevistanAuto.Mode == Core.Sandevistan.SandevistanActivationMode.Disabled
            && _sandevistanController?.Phase is SandevistanPhase.Activating or SandevistanPhase.Active or SandevistanPhase.Paused)
            _sandevistanController.RequestDeactivate();
        ResolveModulation();
        // One authoritative intensity: a playing timeline's master curve is the explicit intensity automation; otherwise
        // the instability level (manual slider, presets, progressive and randomized modes) is.
        _neural = _masterSource == MasterSource.Timeline && double.IsFinite(_timelineValue) ? _timelineValue : _instability.Current / 100.0;
        _liveIntensity = (float)_neural;
        _livePlayhead = (float)_timeline.Time;
        _liveMaster = (float)_master;

        var speedScale = _config.ReducedMotion ? 0.5 : 1.0;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            var inst = _instances[i];
            if (Paused && !inst.IsPreview) continue; // frozen while paused
            var cfg = _config.Effects.GetValueOrDefault(inst.Id);
            // Disabling a screen-wide effect type via safety settings removes running instances as well.
            if (cfg is null || (!AllowScreenWideNow && cfg.Metadata.ScreenWide && !inst.IsPreview && !inst.Cancelled && inst.Id != SandevistanEffect.Id)
                || (!_config.AllowScreenWide && cfg.Metadata.ScreenWide && !inst.Cancelled)) inst.Cancel();
            else if (!inst.IsPreview && !cfg.Enabled && !inst.Cancelled) inst.Cancel();
            var moment = !inst.Cancelled && cfg is not null ? Audio?.CueMoment(inst.Id) ?? SoundMoment.Activation : SoundMoment.Activation;
            var pendingCue = moment != SoundMoment.Activation;
            var strength = pendingCue ? Math.Clamp((inst.IsPreview ? cfg!.ConfiguredStrength : EffectiveStrengthOf(cfg!)) * inst.StrengthScale, 0, 1) : 0;
            pendingCue = pendingCue && !inst.ReachedSoundMoment(moment, cfg!, strength);
            inst.Advance(dt, (cfg?.Speed ?? 1) * speedScale * (inst is ITimeScaleExempt ? 1 : _timeScale));
            if (pendingCue && inst.ReachedSoundMoment(moment, cfg!, strength) && SurfaceExists(surfaces, inst.Surface))
                Audio?.EffectMoment(inst.Id, moment, PanFor(inst), inst.IsPreview);
            if (inst.IsFinished || !SurfaceExists(surfaces, inst.Surface)) _instances.RemoveAt(i);
        }

        if (SessionActive && !Paused)
        {
            _sessionSeconds += dt;
            _instability.Update(dt, _sessionSeconds, _config.Instability);
            _timerSeconds += dt;
            // Duration = total running time of this session (pauses excluded). Changing it mid-session keeps the
            // time already run; a duration shorter than that ends the session now, through the normal safe stop.
            if (_config.SessionLimitSeconds > 0 && _timerSeconds >= _config.SessionLimitSeconds)
            {
                _sessionLimitReached = true;
                StopSession();
            }
            else
            {
                // Episodes and director events never overlap: the director only runs while no episode is
                // running or recovering, and the episode sink is not ready while the director owns the screen.
                // Recovery periods (timeline) hold the screen calm: no director, episodes or scheduling.
                if (!InRecovery)
                {
                    if (_episodes.PhaseAt(_now) == EpisodePhase.Idle)
                        _director.Update(_now, dt, _config, _instability.Current, surfaces, _windows, _stageSpawn, _stabilize);
                    _episodes.Update(_now, dt, ModulatedEpisodes(), _instability.Current, _config.MasterFrequency, surfaces, _episodeSink);
                    Schedule(dt, surfaces);
                }
                UpdateAutoSandevistan();
            }
        }

        _sandevistan?.Update(surfaces);
        EmitAudioTransitions();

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
            _ctx.Begin(batch, surface, inst, cfg, _config.ReducedMotion, _detail, _config.MaxLargeAreaOpacity, _windows, Coverage, _temporal,
                       inst.IsPreview ? null : EffectiveStrengthOf(cfg));
            _ctx.FrameSourceActive = _config.FrameSourceActive;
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
                _recoveryUntil = double.NegativeInfinity;
                _timeline.Stop();
                if (_config.Timeline.Enabled) _timeline.Play();
                _director.Reset(_now);
                _sessionLimitReached = false;
                _sessionSeconds = 0;
                _timerSeconds = 0;
                _cooldownUntil.Clear();
                _recent.Clear();
                _flashGuard.Reset();
                _instability.Reset(_config.Instability);
                _globalCooldownUntil = _now + 1.0; // brief calm before the first anomaly
                _autoSv.Reset(_now, _config.SandevistanAuto);
                break;
            case EngineCommandKind.StopSession:
                StopSession();
                break;
            case EngineCommandKind.ResetSessionTimer:
                _timerSeconds = 0;
                break;
            case EngineCommandKind.StopAll:
                SessionActive = false;
                Paused = false;
                _episodes.EmergencyStop();
                _timeline.Stop();
                _recoveryUntil = double.NegativeInfinity;
                _sandevistanReleaseAt = double.PositiveInfinity;
                _pendingPreviews.Clear();
                _instances.Clear();
                break;
            case EngineCommandKind.ClearInstances:
                _instances.Clear();
                break;
            case EngineCommandKind.StopPreview:
                _pendingPreviews.Clear();
                foreach (var i in _instances) if (i.IsPreview) i.Cancel();
                Audio?.EffectPreviewsStopped();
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
            case EngineCommandKind.CancelEpisode:
                if (_episodes.Active is not null) _episodes.Cancel(_now, _episodeSink, 1);
                break;
            case EngineCommandKind.TimelinePlay: _timeline.Play(); break;
            case EngineCommandKind.TimelinePause: _timeline.Pause(); break;
            case EngineCommandKind.TimelineStop: _timeline.Stop(); _recoveryUntil = double.NegativeInfinity; break;
            case EngineCommandKind.TimelineRestart: _timeline.Restart(); break;
            case EngineCommandKind.TimelineSeek: _timeline.Seek(cmd.Value, _config.Timeline.DurationSeconds); break;
        }
    }

    private void StopSession()
    {
        SessionActive = false;
        Paused = false;
        _episodes.EmergencyStop();
        _timeline.Stop();
        _recoveryUntil = double.NegativeInfinity;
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
        Audio?.EffectStarted(id, PanFor(inst), true);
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

        var budget = Math.Max(1, (int)Math.Ceiling(_config.MaxSimultaneous * Math.Clamp(Quality, 0.3, 1) * _maxSimFactor));
        var running = 0;
        foreach (var i in _instances) if (!i.IsPreview && !i.Cancelled) running++;
        if (running >= budget) return;

        var level = _instability.Current;
        var density = InstabilityController.DensityFactor(level) * _config.MasterFrequency * Math.Clamp(Quality, 0.3, 1) * _freqFactor
                      * _director.DensityMultiplier(_now);
        if (density <= 0) return;

        _candidates.Clear();
        foreach (var def in _registry.All)
        {
            var meta = def.Metadata;
            var cfg = _config.Effects.GetValueOrDefault(meta.Id);
            if (cfg is null || !cfg.Enabled || EffectiveStrengthOf(cfg) <= 0.001 || cfg.Frequency <= 0) continue;
            if (meta.ScreenWide && !AllowScreenWideNow) continue;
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
            Windows = _windows, Coverage = Coverage, EffectiveStrength = EffectiveStrengthOf(cfg),
        });
        if (inst.IsLargeArea && !_flashGuard.TryAcquire(_now)) return null;
        _instances.Add(inst);
        _totalSpawns++;
        Audio?.EffectStarted(def.Metadata.Id, PanFor(inst), false);
        _cooldownUntil[def.Metadata.Id] = _now + cfg.Cooldown;
        // Lower timeline intensity stretches the global cooldown too: it is what actually limits the spawn rate.
        _globalCooldownUntil = _now + _config.GlobalCooldown / Math.Max(0.15, _freqFactor);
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
        if (def is null || !_config.Effects.TryGetValue(id, out var cfg) || !cfg.Enabled || EffectiveStrengthOf(cfg) <= 0.001) return null;
        if (def.Metadata.ScreenWide && !AllowScreenWideNow) return null;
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
            Windows = _windows, Coverage = Coverage, EffectiveStrength = EffectiveStrengthOf(cfg),
            StrengthScale = strengthScale, DurationOverride = dur, Focus = focus, FocusWindow = focusWindow,
        });
        if (inst.IsLargeArea && !_flashGuard.TryAcquire(_now)) return null;
        inst.IsEventStage = true;
        _instances.Add(inst);
        _totalSpawns++;
        Audio?.EffectStarted(id, PanFor(inst), false);
        return inst;
    }

    private bool SpawnStageCallback(string id, DisplaySurface surface, double scale, double? duration, RectF? focus, long? window)
        => SpawnStage(id, surface, scale, duration, focus, window) is not null;

    /// <summary>Sudden stabilisation: every running scheduled instance snaps away (0.2 s cancel fade).</summary>
    private void Stabilize()
    {
        // The manual Sandevistan is user-controlled: an event's stabilisation must not end it.
        foreach (var i in _instances) if (!i.IsPreview && i.Id != SandevistanEffect.Id) i.Cancel();
        Audio?.Stabilized();
    }

    private void PublishStats()
    {
        var old = _stats;
        if (old.SessionActive == SessionActive && old.ActiveInstances == _instances.Count && old.TotalSpawns == _totalSpawns
            && Math.Abs(old.InstabilityLevel - _instability.Current) < 0.05 && Math.Abs(old.SessionSeconds - _sessionSeconds) < 0.25
            && Math.Abs(old.SessionTimerSeconds - _timerSeconds) < 0.25 && old.SessionLimitSeconds == _config.SessionLimitSeconds
            && old.SessionLimitReached == _sessionLimitReached && old.PreviewActive == HasPreview
            && old.Paused == Paused && ReferenceEquals(old.ActiveEvent, _director.ActiveEvent?.Name) && old.Phase == _director.Phase
            && old.Context == _windows.Context && old.TrackedWindows == _windows.Count && old.GamingActive == GamingActive
            && ReferenceEquals(old.ActiveEpisode, _episodes.Active?.Name)
            && old.TimelineState == _timeline.State && Math.Abs(old.TimelineTime - _timeline.Time) < 0.25
            && Math.Abs(old.EffectiveMaster - _master) < 0.02 && old.MasterSource == _masterSource
            && ReferenceEquals(old.LastTimelineEvent, _lastTimelineEvent) && old.Recovering == InRecovery
            && Math.Abs(old.NeuralIntensity - _neural) < 0.02 && old.SandevistanSource == _svSource
            && old.AutoSandevistanCount == _autoSv.SessionCount && ReferenceEquals(old.AutoSandevistanDecision, _autoSv.LastDecision)
            && SameApprox(old.AutoSandevistanIn, AutoIn()))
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
            SessionTimerSeconds = _timerSeconds,
            SessionLimitSeconds = _config.SessionLimitSeconds,
            Paused = Paused,
            ActiveEvent = _director.ActiveEvent?.Name,
            Phase = _director.Phase,
            EventsStarted = _director.EventsStarted,
            Context = _windows.Context,
            GamingActive = GamingActive,
            TrackedWindows = _windows.Count,
            ActiveEpisode = _episodes.Active?.Name,
            TimelineState = _timeline.State,
            TimelineTime = _timeline.Time,
            EffectiveMaster = _master,
            MasterSource = _masterSource,
            LastTimelineEvent = _lastTimelineEvent,
            Recovering = InRecovery,
            NeuralIntensity = _neural,
            SandevistanSource = _svSource,
            AutoSandevistanCount = _autoSv.SessionCount,
            AutoSandevistanIn = AutoIn(),
            AutoSandevistanDecision = _autoSv.LastDecision,
        };
    }

    private double AutoIn() => SessionActive && _config.SandevistanAuto.AutoAllowed && double.IsFinite(_autoSv.NextAttemptAt)
        ? Math.Max(0, _autoSv.NextAttemptAt - _now) : double.NaN;

    private static bool SameApprox(double a, double b) => double.IsNaN(a) ? double.IsNaN(b) : !double.IsNaN(b) && Math.Abs(a - b) < 0.5;

    /// <summary>Automatic Sandevistan (render thread, running unpaused session only). Same controller and lifecycle as manual.</summary>
    private void UpdateAutoSandevistan()
    {
        var s = _config.SandevistanAuto;
        if (_sandevistanController is not { } c || !s.AutoAllowed) return;
        var snap = c.Snapshot;
        var running = 0;
        foreach (var i in _instances) if (!i.IsPreview && !i.Cancelled) running++;
        var ctx = new AutoSandevistanContext(
            _now, _neural,
            SandevistanIdle: snap.Phase == SandevistanPhase.Idle,
            EpisodeOrEventActive: _episodes.Active is not null || _director.ActiveEvent is not null,
            TimelinePlaying: _timeline.IsActive,
            ExplicitSoon: ExplicitSandevistanWithin(20),
            BudgetFree: running < Math.Min(16, _config.MaxSimultaneous + 4),
            Recovering: InRecovery);
        if (!_autoSv.Update(ctx, s)) return;
        if (c.RequestActivate(allowToggle: false) != SandevistanRequestResult.Activated) return;
        Claim(c, SandevistanSource.Automatic);
        // Never longer than the card's own duration (the controller ends it then anyway).
        _sandevistanReleaseAt = _now + Math.Min(s.DurationSeconds, c.Timing.DurationSeconds);
        _lastTimelineEvent = "SANDEVISTAN AUTO-ENGAGED";
    }

    private void Claim(SandevistanController c, SandevistanSource source)
    {
        _svClaimGeneration = c.Snapshot.Generation;
        _svClaimSource = source;
    }

    /// <summary>True if a playing timeline has a Sandevistan event within the next <paramref name="seconds"/> (allocation-free).</summary>
    private bool ExplicitSandevistanWithin(double seconds)
    {
        if (!_timeline.IsActive) return false;
        var t0 = _timeline.Time;
        var tracks = _config.Timeline.Tracks;
        for (var i = 0; i < tracks.Count; i++)
        {
            var tr = tracks[i];
            if (tr.Muted || tr.Kind != TrackKind.Sandevistan) continue;
            var evs = tr.Events;
            for (var j = 0; j < evs.Count; j++)
                if (evs[j].Time >= t0 && evs[j].Time - t0 <= seconds) return true;
        }
        return false;
    }

    private void EmitAudioTransitions()
    {
        var a = Audio;
        var ep = _episodes.Active;
        if (!ReferenceEquals(ep, _audioEpisode))
        {
            if (ep is not null) a?.EpisodeStarted(ep.Id, ep.Complexity);
            else a?.EpisodeEnded();
            _audioEpisode = ep;
        }
        var ev = _director.ActiveEvent;
        if (!ReferenceEquals(ev, _audioEvent))
        {
            if (ev is not null) a?.DirectorEventStarted(ev.Name);
            _audioEvent = ev;
        }
        if (_sandevistanController is { } c)
        {
            var snap = c.Snapshot;
            var phase = snap.Phase;
            if (phase != _audioSvPhase)
            {
                if (phase == SandevistanPhase.Activating && _audioSvPhase is SandevistanPhase.Idle or SandevistanPhase.Cooldown)
                {
                    // A new engagement: claimed by the engine (auto/timeline/episode) in this generation, else manual.
                    _svSource = snap.Generation == _svClaimGeneration ? _svClaimSource : SandevistanSource.Manual;
                    _autoSv.NotifyEngaged(_now, _config.SandevistanAuto);
                }
                a?.SandevistanPhaseChanged(phase, _svSource);
                _audioSvPhase = phase;
            }
        }
    }

    private static float PanFor(EffectInstance inst) => ((inst.Seed * 2654435761u) % 1000) / 1000f * 0.8f - 0.4f;

    /// <summary>Profile coverage scaled by the timeline mapping.</summary>
    private double Coverage => Math.Clamp(_config.Coverage * _coverageFactor, 0.1, 1);

    /// <summary>
    /// Resolves this frame's intensity: master from (manual override &gt; timeline master curve &gt; profile),
    /// per-effect curves, and the mapped dimensions. Each dimension has its own response curve and weight
    /// (see <see cref="IntensityMapping"/>), so 40 % intensity means weaker, rarer and smaller effects with fewer
    /// at once — not every number multiplied by 0.4. Allocation-free.
    /// </summary>
    private void ResolveModulation()
    {
        ResolveTimelineModulation();
        // Gaming Mode scales whatever the profile/timeline produced (never above it).
        GamingActive = _config.Gaming.AutoSwitch && _windows.Context == ForegroundContext.BorderlessFullscreen;
        if (GamingActive)
        {
            _master *= _config.Gaming.IntensityScale;
            _freqFactor *= _config.Gaming.FrequencyScale;
        }
    }

    private void ResolveTimelineModulation()
    {
        var tl = _config.Timeline;
        _effectMul.Clear();
        _timelineValue = double.NaN;
        var active = _timeline.IsActive;
        var profileMaster = _config.MasterIntensity;
        _master = profileMaster;
        _masterSource = MasterSource.Profile;
        _freqFactor = _coverageFactor = _maxSimFactor = 1;
        if (!active) return;

        var tracks = tl.Tracks;
        for (var i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            if (t.Muted || t.Kind != TrackKind.EffectStrength || t.EffectId.Length == 0) continue;
            if (TimelineMath.Evaluate(t.Keyframes, _timeline.Time) is { } v) _effectMul[t.EffectId] = v / 100.0;
        }

        var master = tl.Master;
        if (master is null || master.Muted || TimelineMath.Evaluate(master.Keyframes, _timeline.Time) is not { } mv) return;
        if (_manualOverride) { _masterSource = MasterSource.ManualOverride; return; }
        var m = Math.Clamp(mv / 100.0, 0, 1);
        _timelineValue = m;
        var map = tl.Mapping;
        _masterSource = MasterSource.Timeline;
        _master = profileMaster + (m - profileMaster) * map.Strength;
        _freqFactor = Lerp(1, 0.15 + 0.85 * Math.Pow(m, 1.2), map.Frequency);   // low intensity: rarer
        _coverageFactor = Lerp(1, 0.45 + 0.55 * m, map.Coverage);              // smaller regions
        _maxSimFactor = Lerp(1, 0.35 + 0.65 * m, map.MaxSimultaneous);          // fewer at once
    }

    private Core.Episodes.EpisodeSettings ModulatedEpisodes()
    {
        var src = _config.Episodes;
        var e = _episodeScratch;
        e.Enabled = src.Enabled;
        e.MaxComplexity = src.MaxComplexity;
        e.MinRecoverySeconds = src.MinRecoverySeconds;
        e.Intensity = src.Intensity;
        e.Frequency = src.Frequency;
        if (_masterSource == MasterSource.Timeline)
        {
            var m = Math.Clamp(_master, 0, 1);
            var map = _config.Timeline.Mapping;
            e.Intensity = Math.Clamp(src.Intensity * Lerp(1, 0.4 + 0.6 * m, map.EpisodeSeverity), 0.2, 1.5);
            e.Frequency = Math.Clamp(src.Frequency * Lerp(1, Math.Pow(m, 1.5), map.EpisodeProbability), 0, 3);
        }
        return e;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);

    /// <summary>Sandevistan trigger from an episode (render thread): same rules as the timeline (cooldown, no stacking).</summary>
    internal void EpisodeSandevistan(double duration) => _timelineSink.Explicit(duration, SandevistanSource.Episode);

    /// <summary>Audio cue from an episode (render thread).</summary>
    internal void EpisodeAudioCue(string id)
    {
        Audio?.TimelineCue(id);
        try { AudioCue?.Invoke(id); } catch { /* never let a listener break the render loop */ }
    }

    /// <summary>Timeline event actions. Conflicts are skipped (and reported), never queued up.</summary>
    private sealed class TimelineSink(EffectEngine e) : ITimelineSink
    {
        public void Sandevistan(double duration) => Explicit(duration, SandevistanSource.Timeline);

        /// <summary>
        /// Explicit activation (timeline keyframe or episode). Never toggles a running engagement off. If an automatic
        /// engagement is running, the explicit event takes it over (its duration applies); a manual one is left alone.
        /// </summary>
        public void Explicit(double duration, SandevistanSource source)
        {
            if (e._sandevistanController is not { } c) { e._lastTimelineEvent = "SANDEVISTAN — not available"; return; }
            if (e._config.SandevistanAuto.Mode == Core.Sandevistan.SandevistanActivationMode.Disabled)
            {
                e._lastTimelineEvent = "SANDEVISTAN SKIPPED (activation disabled)";
                return;
            }
            var r = c.RequestActivate(allowToggle: false);
            if (r == SandevistanRequestResult.Activated)
            {
                e.Claim(c, source);
                e._sandevistanReleaseAt = duration > 0 ? e._now + duration : double.PositiveInfinity;
                e._lastTimelineEvent = "SANDEVISTAN ENGAGED";
            }
            else if (r == SandevistanRequestResult.Ignored && e._svSource == SandevistanSource.Automatic && c.Snapshot.IsEngaged)
            {
                e._svSource = source;
                e._sandevistanReleaseAt = duration > 0 ? e._now + duration : double.PositiveInfinity;
                e._lastTimelineEvent = "SANDEVISTAN — EXPLICIT TAKES OVER AUTO";
            }
            else e._lastTimelineEvent = $"SANDEVISTAN SKIPPED ({r})";
        }

        public void Episode(string id)
        {
            if (e._director.ActiveEvent is not null || e._episodes.Active is not null || e.InRecovery)
            {
                e._lastTimelineEvent = $"EPISODE {id} SKIPPED (screen busy)";
                return;
            }
            e._episodes.Trigger(id, e._now, e._surfacesForTimeline, e._episodeSink);
            e._lastTimelineEvent = e._episodes.Active is { } a ? "EPISODE " + a.Name : $"EPISODE {id} UNKNOWN";
        }

        public void Recovery(double duration)
        {
            var d = duration > 0 ? duration : 4;
            e._episodes.Cancel(e._now, e._episodeSink, d);
            e.Stabilize();
            e._recoveryUntil = Math.Max(e._recoveryUntil, e._now + d);
            e._lastTimelineEvent = $"RECOVERY {d:0.#} S";
        }

        public void Effect(string effectId, Core.Timeline.TimelineEvent ev)
        {
            // Profile timeline effect cue: exact-time spawn through the stage path (flash guard + hard cap).
            if (e.InRecovery || e._surfacesForTimeline.Count == 0) { e._lastTimelineEvent = $"EFFECT {effectId} SKIPPED (recovery)"; return; }
            if (ev.Chance < 1 && e._rng.NextDouble() >= ev.Chance) return;
            var id = effectId;
            if (ev.Target.Length > 0)
            {
                // Alternatives "a|b": pick one at random (allocation-free scan of the separators).
                var parts = 1;
                foreach (var ch in ev.Target) if (ch == '|') parts++;
                var pick = e._rng.Next(parts);
                var start = 0;
                for (var i = 0; i <= ev.Target.Length; i++)
                {
                    if (i < ev.Target.Length && ev.Target[i] != '|') continue;
                    if (pick-- == 0) { id = ev.Target[start..i].Trim(); break; }
                    start = i + 1;
                }
            }
            var spawned = 0;
            for (var k = 0; k < ev.Count; k++)
            {
                if (ev.AllDisplays)
                {
                    foreach (var s in e._surfacesForTimeline)
                        if (e.SpawnStage(id, s, ev.Strength, ev.Duration > 0 ? ev.Duration : null, null, null) is not null) spawned++;
                }
                else
                {
                    var s = e._surfacesForTimeline[e._rng.Next(e._surfacesForTimeline.Count)];
                    if (e.SpawnStage(id, s, ev.Strength, ev.Duration > 0 ? ev.Duration : null, null, null) is not null) spawned++;
                }
            }
            e._lastTimelineEvent = spawned > 0 ? "EFFECT " + id.ToUpperInvariant() : $"EFFECT {id} SKIPPED (disabled or budget)";
        }

        public void AudioCue(string id)
        {
            e._lastTimelineEvent = "AUDIO CUE " + id;
            e.Audio?.TimelineCue(id);
            try { e.AudioCue?.Invoke(id); } catch { /* never let a listener break the render loop */ }
        }
    }
}
