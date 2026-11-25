using System.Diagnostics;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Effects.Sandevistan;

/// <summary>Phases of the Sandevistan time-dilation visual mode.</summary>
public enum SandevistanPhase
{
    Idle,
    /// <summary>Activation pulse; visual level ramps up.</summary>
    Activating,
    /// <summary>Fully engaged for the configured duration.</summary>
    Active,
    /// <summary>Engagement frozen (visuals hidden, remaining time kept).</summary>
    Paused,
    /// <summary>Fast collapse; visual level ramps down.</summary>
    Deactivating,
    /// <summary>Recharging; activation requests are rejected.</summary>
    Cooldown,
}

public enum SandevistanRequestResult
{
    Activated,
    /// <summary>The request ended an engagement early (toggle).</summary>
    Deactivating,
    Resumed,
    /// <summary>Already engaged and toggling is off, or already deactivating.</summary>
    Ignored,
    RejectedCooldown,
    RejectedDisabled,
}

/// <summary>Seconds-based time source. Injected so the state machine is deterministic in tests.</summary>
public interface ISandevistanClock
{
    double Now { get; }
}

/// <summary>Wall-clock time (monotonic). Keeps counting while the render thread is idle.</summary>
public sealed class StopwatchClock : ISandevistanClock
{
    private readonly long _start = Stopwatch.GetTimestamp();
    public double Now => (Stopwatch.GetTimestamp() - _start) / (double)Stopwatch.Frequency;
}

/// <summary>Manually advanced clock for tests, previews and tools.</summary>
public sealed class ManualClock : ISandevistanClock
{
    public double Now { get; set; }
    public void Advance(double seconds) => Now += Math.Max(0, seconds);
}

/// <summary>Timing inputs of the state machine. Comes from the Sandevistan effect card (see <see cref="SandevistanEffect"/>).</summary>
public readonly record struct SandevistanTiming(
    bool Enabled,
    double DurationSeconds,
    double CooldownSeconds,
    double ActivationSeconds,
    double ReleaseSeconds,
    double TimeScale)
{
    public const double MinActivation = 0.25, MaxActivation = 1.5;
    public const double MinRelease = 0.25, MaxRelease = 1.0;
    public const double MinDuration = 0.5, MaxDuration = 60;
    public const double MaxCooldown = 300;
    public const double MinTimeScale = 0.1;

    public static SandevistanTiming Default => new(true, 6, 10, 0.45, 0.35, 0.35);

    /// <summary>
    /// Clamps every value into its safe range. Activation and release never go below 0.25 s because the
    /// visual contains large-area elements (SafetyLimits.MinLargeAreaFadeSeconds).
    /// </summary>
    public SandevistanTiming Clamped() => new(
        Enabled,
        Clamp(DurationSeconds, MinDuration, MaxDuration, 6),
        Clamp(CooldownSeconds, 0, MaxCooldown, 10),
        Clamp(ActivationSeconds, MinActivation, MaxActivation, 0.45),
        Clamp(ReleaseSeconds, MinRelease, MaxRelease, 0.35),
        Clamp(TimeScale, MinTimeScale, 1, 0.35));

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
}

/// <summary>Immutable view of the controller for UI polling and for the visual. Allocation-free.</summary>
public readonly record struct SandevistanSnapshot(
    SandevistanPhase Phase,
    double PhaseElapsed,
    double PhaseProgress,
    double ActiveRemaining,
    double CooldownRemaining,
    double Level,
    double TimeScale,
    int Generation)
{
    /// <summary>True from activation until the collapse has finished (cooldown excluded).</summary>
    public bool IsEngaged => Phase is SandevistanPhase.Activating or SandevistanPhase.Active
                                  or SandevistanPhase.Paused or SandevistanPhase.Deactivating;
}

/// <summary>Host-facing control surface. Implemented by <see cref="SandevistanController"/>; all members are thread-safe.</summary>
public interface ISandevistanControl
{
    SandevistanRequestResult RequestActivate();
    void RequestDeactivate();
    bool Pause();
    bool Resume();
    /// <summary>Ends Sandevistan instantly: no collapse animation, no cooldown.</summary>
    void EmergencyStop();
    SandevistanSnapshot Snapshot { get; }
}

/// <summary>
/// Pure Sandevistan state machine:
/// <c>Idle → Activating → Active ⇄ Paused → Deactivating → Cooldown → Idle</c>.
/// Time comes from an injected <see cref="ISandevistanClock"/>, so transitions happen on whatever thread
/// asks next (UI poll, render tick, hotkey). Thread-safe through a private lock; never allocates after
/// construction. This is a visual mode only: it never slows Windows, timers, games or input.
/// </summary>
public sealed class SandevistanController : ISandevistanControl
{
    /// <summary>A pause longer than this ends the engagement (it never stays armed indefinitely).</summary>
    public const double MaxPauseSeconds = 300;

    private readonly object _gate = new();
    private readonly ISandevistanClock _clock;
    private SandevistanTiming _timing;
    private SandevistanPhase _phase = SandevistanPhase.Idle;
    private double _phaseStart;
    private SandevistanPhase _pausedFrom;
    private double _pausedElapsed;
    private double _releaseFromLevel = 1;
    private int _generation;

    public SandevistanController(ISandevistanClock? clock = null, SandevistanTiming? timing = null)
    {
        _clock = clock ?? new StopwatchClock();
        _timing = (timing ?? SandevistanTiming.Default).Clamped();
    }

    /// <summary>Pressing activate while engaged ends early (true) or is ignored (false).</summary>
    public bool ToggleEndsEarly { get; set; } = true;

    public SandevistanTiming Timing { get { lock (_gate) return _timing; } }

    public SandevistanPhase Phase { get { lock (_gate) { Step(); return _phase; } } }

    public SandevistanSnapshot Snapshot { get { lock (_gate) { Step(); return Build(); } } }

    /// <summary>Applies new timing (live: a running engagement uses the new lengths). Disabling ends an engagement.</summary>
    public void Configure(SandevistanTiming timing)
    {
        lock (_gate)
        {
            Step();
            _timing = timing.Clamped();
            if (!_timing.Enabled && _phase is SandevistanPhase.Activating or SandevistanPhase.Active or SandevistanPhase.Paused)
                BeginRelease();
            else if (_phase == SandevistanPhase.Active && Now >= _phaseStart + _timing.DurationSeconds)
                BeginRelease(); // shortened below the time already engaged: collapse now, not in the past
            Step();
        }
    }

    /// <summary>Advances time-driven transitions. Optional: every getter and request does this too.</summary>
    public void Update()
    {
        lock (_gate) Step();
    }

    public SandevistanRequestResult RequestActivate() => RequestActivate(allowToggle: true);

    /// <summary>
    /// <paramref name="allowToggle"/> false = an engaged Sandevistan is never ended by this request (used by the
    /// scheduler, timeline and episodes: an explicit or automatic trigger must not toggle off a running engagement).
    /// </summary>
    public SandevistanRequestResult RequestActivate(bool allowToggle)
    {
        lock (_gate)
        {
            Step();
            switch (_phase)
            {
                case SandevistanPhase.Idle:
                    if (!_timing.Enabled) return SandevistanRequestResult.RejectedDisabled;
                    _generation++;
                    Enter(SandevistanPhase.Activating, Now);
                    return SandevistanRequestResult.Activated;
                case SandevistanPhase.Cooldown:
                    return SandevistanRequestResult.RejectedCooldown;
                case SandevistanPhase.Paused:
                    ResumeLocked();
                    return SandevistanRequestResult.Resumed;
                case SandevistanPhase.Activating:
                case SandevistanPhase.Active:
                    if (!ToggleEndsEarly || !allowToggle) return SandevistanRequestResult.Ignored;
                    BeginRelease();
                    return SandevistanRequestResult.Deactivating;
                default:
                    return SandevistanRequestResult.Ignored;
            }
        }
    }

    public void RequestDeactivate()
    {
        lock (_gate)
        {
            Step();
            if (_phase is SandevistanPhase.Activating or SandevistanPhase.Active or SandevistanPhase.Paused) BeginRelease();
        }
    }

    public bool Pause()
    {
        lock (_gate)
        {
            Step();
            if (_phase is not (SandevistanPhase.Activating or SandevistanPhase.Active)) return false;
            _pausedFrom = _phase;
            _pausedElapsed = Now - _phaseStart;
            Enter(SandevistanPhase.Paused, Now);
            return true;
        }
    }

    public bool Resume()
    {
        lock (_gate)
        {
            Step();
            if (_phase != SandevistanPhase.Paused) return false;
            ResumeLocked();
            return true;
        }
    }

    /// <summary>
    /// Ends the engagement without a collapse animation but with the normal cooldown. Used when the visual
    /// was already removed (e.g. the session was stopped), so there is nothing left to animate.
    /// </summary>
    public void EndWithoutCollapse()
    {
        lock (_gate)
        {
            Step();
            if (_phase is SandevistanPhase.Activating or SandevistanPhase.Active or SandevistanPhase.Paused or SandevistanPhase.Deactivating)
                EnterCooldownOrIdle(Now);
        }
    }

    public void EmergencyStop()
    {
        lock (_gate)
        {
            _generation++; // invalidates every visual bound to the old engagement
            Enter(SandevistanPhase.Idle, Now);
        }
    }

    // ---- internals (call with _gate held) ----

    private double Now => _clock.Now;

    private void Enter(SandevistanPhase phase, double at)
    {
        _phase = phase;
        _phaseStart = at;
    }

    private void ResumeLocked()
    {
        var now = Now;
        _phase = _pausedFrom;
        _phaseStart = now - _pausedElapsed;
        Step();
    }

    private void BeginRelease()
    {
        _releaseFromLevel = _phase == SandevistanPhase.Paused ? 0 : CurrentLevel(Now);
        if (_releaseFromLevel <= 0.001) EnterCooldownOrIdle(Now); // nothing visible to collapse
        else Enter(SandevistanPhase.Deactivating, Now);
    }

    private void EnterCooldownOrIdle(double at)
    {
        if (_timing.CooldownSeconds > 0) Enter(SandevistanPhase.Cooldown, at);
        else Enter(SandevistanPhase.Idle, at);
    }

    private double PhaseLength(SandevistanPhase p) => p switch
    {
        SandevistanPhase.Activating => _timing.ActivationSeconds,
        SandevistanPhase.Active => _timing.DurationSeconds,
        SandevistanPhase.Deactivating => _timing.ReleaseSeconds,
        SandevistanPhase.Cooldown => _timing.CooldownSeconds,
        SandevistanPhase.Paused => MaxPauseSeconds,
        _ => double.PositiveInfinity,
    };

    /// <summary>Catches up on every transition that is due (several can be due after a long gap).</summary>
    private void Step()
    {
        var now = Now;
        for (var guard = 0; guard < 8; guard++)
        {
            var end = _phaseStart + PhaseLength(_phase);
            if (now < end) return;
            switch (_phase)
            {
                case SandevistanPhase.Activating: Enter(SandevistanPhase.Active, end); break;
                case SandevistanPhase.Active: _releaseFromLevel = 1; Enter(SandevistanPhase.Deactivating, end); break;
                case SandevistanPhase.Deactivating: EnterCooldownOrIdle(end); break;
                case SandevistanPhase.Cooldown: Enter(SandevistanPhase.Idle, end); break;
                case SandevistanPhase.Paused: EnterCooldownOrIdle(end); break; // paused too long: visuals already hidden
                default: return;
            }
        }
    }

    private double CurrentLevel(double now)
    {
        var e = now - _phaseStart;
        return _phase switch
        {
            SandevistanPhase.Activating => MathUtil.SmoothStep(0, _timing.ActivationSeconds, e),
            SandevistanPhase.Active => 1,
            SandevistanPhase.Deactivating => _releaseFromLevel * (1 - MathUtil.SmoothStep(0, _timing.ReleaseSeconds, e)),
            _ => 0,
        };
    }

    private SandevistanSnapshot Build()
    {
        var now = Now;
        var elapsed = Math.Max(0, now - _phaseStart);
        var len = PhaseLength(_phase);
        var progress = double.IsInfinity(len) || len <= 0 ? 0 : Math.Clamp(elapsed / len, 0, 1);
        var activeRemaining = _phase switch
        {
            SandevistanPhase.Activating => _timing.DurationSeconds,
            SandevistanPhase.Active => Math.Max(0, _timing.DurationSeconds - elapsed),
            SandevistanPhase.Paused => _pausedFrom == SandevistanPhase.Active
                ? Math.Max(0, _timing.DurationSeconds - _pausedElapsed) : _timing.DurationSeconds,
            _ => 0,
        };
        var cooldownRemaining = _phase switch
        {
            SandevistanPhase.Cooldown => Math.Max(0, _timing.CooldownSeconds - elapsed),
            SandevistanPhase.Deactivating => _timing.CooldownSeconds,
            _ => 0,
        };
        var level = CurrentLevel(now);
        var timeScale = 1 + (_timing.TimeScale - 1) * level;
        return new SandevistanSnapshot(_phase, elapsed, progress, activeRemaining, cooldownRemaining, level, timeScale, _generation);
    }
}
