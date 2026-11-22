using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Effects.Engine;

/// <summary>Where a stage's effects are concentrated.</summary>
public enum StageTarget
{
    /// <summary>The event's focus (a window or region chosen when the event starts).</summary>
    Focus,
    /// <summary>Anywhere on the event's display.</summary>
    Display,
}

/// <summary>One step of an event: spawn <see cref="Count"/> instances of an effect at <see cref="At"/> seconds.</summary>
public sealed record EventStage(double At, string EffectId, int Count = 1, double StrengthScale = 1, double? Duration = null,
                                StageTarget Target = StageTarget.Focus);

/// <summary>A coordinated multi-stage glitch sequence.</summary>
public sealed record EventTemplate(string Id, string Name, int Complexity, double MinInstability, double Weight,
                                   IReadOnlyList<EventStage> Stages, double StabilizeAt, double RecoverySeconds)
{
    public double Length => StabilizeAt;
}

/// <summary>Breakdown pacing phases (CYBERPSYCHO style).</summary>
public enum PacingPhase { Off, Calm, Escalating, Breakdown, Stabilized }

/// <summary>
/// Coordinates effects into staged events and paces the session. It decides <em>when</em> an event
/// starts, which template runs, where it is focused and what spawns at each stage; the engine performs
/// the spawns so every safety rule (flash guard, opacity caps, budgets) still applies. After an event the
/// director forces a short recovery so the screen "snaps back" to stable.
/// </summary>
public sealed class AnomalyDirector
{
    public static readonly IReadOnlyList<EventTemplate> Templates =
    [
        new("signal-storm", "SIGNAL STORM", 1, 0, 1.2,
        [
            new(0.0, DigitalNoiseEffect.Id, 2, 0.8, 0.9),
            new(0.25, DataTearingEffect.Id, 1, 0.9, 0.6),
            new(0.6, BlockCorruptionEffect.Id, 1, 0.8, 0.6),
            new(0.9, DigitalNoiseEffect.Id, 2, 1.0, 0.5, StageTarget.Display),
        ], 1.6, 1.5),
        new("window-desync", "WINDOW DESYNC", 1, 0, 1.2,
        [
            new(0.0, BorderInstabilityEffect.Id, 1, 0.8, 1.6),
            new(0.3, RgbDesyncEffect.Id, 1, 1.0, 0.9),
            new(0.8, GhostFramesEffect.Id, 1, 1.0, 0.8),
            new(1.2, WindowFragmentationEffect.Id, 1, 1.0, 0.6),
        ], 2.0, 2.0),
        new("neural-collapse", "NEURAL COLLAPSE", 2, 15, 1.0,
        [
            new(0.0, RgbDesyncEffect.Id, 2, 0.6, 1.2),
            new(0.6, DataTearingEffect.Id, 2, 1.0, 0.8, StageTarget.Display),
            new(1.0, HudCorruptionEffect.Id, 1, 1.0, 1.6),
            new(1.4, BlockCorruptionEffect.Id, 2, 1.0, 1.0),
            new(1.9, WindowFragmentationEffect.Id, 1, 1.1, 0.8),
            new(2.3, GhostFramesEffect.Id, 1, 1.1, 0.7),
        ], 3.2, 2.5),
        new("optical-breakdown", "OPTICAL BREAKDOWN", 3, 35, 0.9,
        [
            new(0.0, ScanlineDisruptionEffect.Id, 1, 0.8, 3.0, StageTarget.Display),
            new(0.3, RgbDesyncEffect.Id, 2, 1.0, 1.4),
            new(0.8, GhostFramesEffect.Id, 2, 1.0, 1.0),
            new(1.3, DataTearingEffect.Id, 3, 1.1, 0.7, StageTarget.Display),
            new(1.8, BlockCorruptionEffect.Id, 3, 1.1, 0.9),
            new(2.2, WarningStormEffect.Id, 1, 0.9, 1.2, StageTarget.Display),
            new(2.6, WindowFragmentationEffect.Id, 2, 1.2, 0.7),
        ], 3.5, 3.0),
        new("critical-overload", "CRITICAL OVERLOAD", 4, 55, 0.8,
        [
            new(0.0, NeuralPulseEffect.Id, 1, 0.9, 3.5, StageTarget.Display),
            new(0.2, WarningStormEffect.Id, 1, 1.0, 2.5, StageTarget.Display),
            new(0.5, RgbDesyncEffect.Id, 2, 1.1, 1.6),
            new(0.9, BlockCorruptionEffect.Id, 3, 1.2, 1.2),
            new(1.3, HudCorruptionEffect.Id, 1, 1.2, 1.8),
            new(1.6, DataTearingEffect.Id, 3, 1.2, 0.8, StageTarget.Display),
            new(2.0, WindowFragmentationEffect.Id, 2, 1.3, 0.9),
            new(2.4, GhostFramesEffect.Id, 2, 1.3, 0.8),
            new(2.8, CorruptedGridEffect.Id, 1, 1.0, 1.0, StageTarget.Display),
            new(3.1, BlockCorruptionEffect.Id, 3, 1.4, 0.6, StageTarget.Display),
        ], 3.8, 3.5),
    ];

    private readonly IRandomSource _rng;
    private EventTemplate? _active;
    private double _activeStart;
    private int _nextStage;
    private DisplaySurface? _surface;
    private RectF? _focus;
    private long? _focusWindow;
    private double _cooldownUntil;
    private double _recoveryUntil;
    private string? _lastTemplate;
    private double _phaseUntil;
    private double _phaseStart;

    public AnomalyDirector(IRandomSource rng) => _rng = rng;

    public EventTemplate? ActiveEvent => _active;
    public PacingPhase Phase { get; private set; } = PacingPhase.Off;
    public long EventsStarted { get; private set; }
    /// <summary>True while the screen is held stable after an event or during a pacing stabilisation.</summary>
    public bool Recovering(double now) => now < _recoveryUntil || Phase == PacingPhase.Stabilized;

    /// <summary>Multiplier for the normal scheduler's density (pacing curve).</summary>
    public double DensityMultiplier(double now)
    {
        if (Phase == PacingPhase.Off) return 1;
        var span = Math.Max(0.01, _phaseUntil - _phaseStart);
        var t = Math.Clamp((now - _phaseStart) / span, 0, 1);
        return Phase switch
        {
            PacingPhase.Calm => 0.35,
            PacingPhase.Escalating => 0.6 + 1.4 * t,
            PacingPhase.Breakdown => 2.2,
            _ => 0,
        };
    }

    public void Reset(double now)
    {
        _active = null;
        _nextStage = 0;
        _cooldownUntil = now + 4;
        _recoveryUntil = 0;
        _lastTemplate = null;
        Phase = PacingPhase.Off;
    }

    /// <summary>Request a specific event now (used by previews/tests). Returns false if unknown.</summary>
    public bool Trigger(string templateId, double now, IReadOnlyList<DisplaySurface> surfaces, WindowSnapshot windows)
    {
        var t = Templates.FirstOrDefault(x => x.Id == templateId);
        if (t is null || surfaces.Count == 0) return false;
        Begin(t, now, surfaces, windows);
        return true;
    }

    /// <summary>
    /// Advances the director. <paramref name="spawn"/> is called for each stage spawn:
    /// (effect id, surface, strength scale, duration, focus rect, focus window).
    /// <paramref name="stabilize"/> cancels running scheduled instances.
    /// </summary>
    public void Update(double now, double dt, EngineConfig config, double level, IReadOnlyList<DisplaySurface> surfaces,
                       WindowSnapshot windows, Func<string, DisplaySurface, double, double?, RectF?, long?, bool> spawn, Action stabilize)
    {
        var ev = config.Events;
        UpdatePacing(now, config, surfaces, windows, stabilize);

        if (_active is { } a)
        {
            var t = now - _activeStart;
            while (_nextStage < a.Stages.Count && a.Stages[_nextStage].At <= t)
            {
                var st = a.Stages[_nextStage++];
                RunStage(st, config, spawn);
            }
            if (t >= a.StabilizeAt)
            {
                // Sudden stabilisation: everything snaps away, then a short calm.
                stabilize();
                _recoveryUntil = now + a.RecoverySeconds * (Phase == PacingPhase.Off ? 1 : 0.6);
                _cooldownUntil = now + Math.Max(6, 18 / Math.Max(0.1, ev.Frequency));
                _active = null;
                if (Phase == PacingPhase.Breakdown) EnterPhase(PacingPhase.Stabilized, now, _rng.Range(1.5, 4));
            }
            return;
        }

        if (!ev.Enabled || surfaces.Count == 0 || now < _cooldownUntil || now < _recoveryUntil) return;
        if (Phase is PacingPhase.Calm or PacingPhase.Stabilized) return;
        if (Phase == PacingPhase.Escalating) return; // pacing starts events itself at the breakdown

        var rate = ev.Frequency / 60.0 * InstabilityController.DensityFactor(level) * config.MasterFrequency;
        if (_rng.NextDouble() >= MathUtil.PoissonProbability(rate, dt)) return;
        var template = Pick(ev.Complexity, level, config);
        if (template is not null) Begin(template, now, surfaces, windows);
    }

    private void UpdatePacing(double now, EngineConfig config, IReadOnlyList<DisplaySurface> surfaces, WindowSnapshot windows, Action stabilize)
    {
        var ev = config.Events;
        if (!ev.Pacing || !ev.Enabled)
        {
            Phase = PacingPhase.Off;
            return;
        }
        if (Phase == PacingPhase.Off) { EnterPhase(PacingPhase.Calm, now, _rng.Range(3, 7)); return; }
        if (now < _phaseUntil) return;
        switch (Phase)
        {
            case PacingPhase.Calm:
                EnterPhase(PacingPhase.Escalating, now, _rng.Range(5, 11));
                break;
            case PacingPhase.Escalating:
                EnterPhase(PacingPhase.Breakdown, now, 30); // ends when the breakdown event stabilises
                var t = Pick(ev.Complexity, 100, config);
                if (t is not null && surfaces.Count > 0 && _active is null) Begin(t, now, surfaces, windows);
                break;
            case PacingPhase.Breakdown:
                stabilize();
                EnterPhase(PacingPhase.Stabilized, now, _rng.Range(1.5, 4));
                break;
            case PacingPhase.Stabilized:
                EnterPhase(PacingPhase.Calm, now, _rng.Range(3, 8));
                break;
        }
    }

    private void EnterPhase(PacingPhase p, double now, double seconds)
    {
        Phase = p;
        _phaseStart = now;
        _phaseUntil = now + seconds;
    }

    private EventTemplate? Pick(int complexity, double level, EngineConfig? config)
    {
        double total = 0;
        Span<int> ok = stackalloc int[Templates.Count];
        var n = 0;
        for (var i = 0; i < Templates.Count; i++)
        {
            var t = Templates[i];
            if (t.Complexity > complexity || t.MinInstability > level) continue;
            if (config is not null && !AnyStageEnabled(t, config)) continue;
            ok[n++] = i;
            total += Weight(t);
        }
        if (n == 0) return null;
        var roll = _rng.NextDouble() * total;
        for (var k = 0; k < n; k++)
        {
            var t = Templates[ok[k]];
            roll -= Weight(t);
            if (roll <= 0) return t;
        }
        return Templates[ok[n - 1]];

        double Weight(EventTemplate t) => t.Weight * (t.Id == _lastTemplate ? 0.3 : 1) * (1 + 0.25 * t.Complexity * (level / 100));
    }

    private static bool AnyStageEnabled(EventTemplate t, EngineConfig config)
    {
        foreach (var s in t.Stages)
            if (config.Effects.TryGetValue(s.EffectId, out var c) && c.Enabled && c.EffectiveStrength > 0.001) return true;
        return false;
    }

    private void Begin(EventTemplate t, double now, IReadOnlyList<DisplaySurface> surfaces, WindowSnapshot windows)
    {
        _active = t;
        _activeStart = now;
        _nextStage = 0;
        _lastTemplate = t.Id;
        EventsStarted++;
        _surface = surfaces[_rng.Next(surfaces.Count)];
        _focusWindow = null;
        _focus = null;
        // Focus the foreground window when it is on this display (and not a fullscreen game), else a region.
        var surf = _surface.Bounds;
        if (!windows.IsGameLike(_surface))
        {
            for (var i = 0; i < windows.Count; i++)
            {
                var w = windows.Windows[i];
                if (!w.Bounds.Intersects(surf)) continue;
                if (w.IsForeground || i == 0) { _focusWindow = w.Handle; break; }
            }
        }
        if (_focusWindow is null)
        {
            var fw = surf.Width * _rng.RangeF(0.35, 0.7);
            var fh = surf.Height * _rng.RangeF(0.35, 0.7);
            _focus = new RectF(surf.X + _rng.RangeF(0, 1) * (surf.Width - fw), surf.Y + _rng.RangeF(0, 1) * (surf.Height - fh), fw, fh);
        }
    }

    private void RunStage(EventStage st, EngineConfig config, Func<string, DisplaySurface, double, double?, RectF?, long?, bool> spawn)
    {
        if (_surface is null) return;
        if (!config.Effects.TryGetValue(st.EffectId, out var cfg) || !cfg.Enabled) return;
        var scale = st.StrengthScale * Math.Clamp(config.Events.Intensity, 0.2, 1.5);
        for (var i = 0; i < st.Count; i++)
        {
            var focused = st.Target == StageTarget.Focus;
            spawn(st.EffectId, _surface, scale, st.Duration, focused ? _focus : null, focused ? _focusWindow : null);
        }
    }
}
