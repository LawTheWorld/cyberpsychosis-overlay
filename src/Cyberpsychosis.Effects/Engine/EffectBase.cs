using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Effects.Engine;

/// <summary>An effect type: metadata plus a factory for running instances.</summary>
public abstract class EffectDefinition
{
    public abstract EffectMetadata Metadata { get; }

    /// <summary>Creates a new instance targeting <paramref name="ctx"/>.Surface.</summary>
    public abstract EffectInstance CreateInstance(SpawnContext ctx);
}

public sealed class SpawnContext
{
    public required DisplaySurface Surface { get; init; }
    public required ResolvedEffectConfig Config { get; init; }
    public required IRandomSource Random { get; init; }
    public required bool IsPreview { get; init; }
    public required bool ReducedMotion { get; init; }
    /// <summary>Geometric render detail 0.4..1 from the graphics quality system (fragment/shard/particle counts). Not intensity.</summary>
    public double Quality { get; init; } = 1;
    /// <summary>Temporal detail 0.3..1 (afterimage/echo/trail samples).</summary>
    public double TemporalDetail { get; init; } = 1;
    /// <summary>Latest window positions (bounds only). Empty when window tracking is unavailable.</summary>
    public WindowSnapshot Windows { get; init; } = WindowSnapshot.Empty;
    /// <summary>Screen coverage 0.1..1 from the active profile: scales region sizes.</summary>
    public double Coverage { get; init; } = 0.5;
    /// <summary>Strength multiplier applied by the anomaly director to staged spawns (1 for normal spawns).</summary>
    public double StrengthScale { get; init; } = 1;
    /// <summary>Overrides the configured duration (event stages).</summary>
    public double? DurationOverride { get; init; }
    /// <summary>Region an event is concentrated on; effects that target a region should prefer it.</summary>
    public RectF? Focus { get; init; }
    /// <summary>Window an event is concentrated on (handle), if any.</summary>
    public long? FocusWindow { get; init; }
    /// <summary>Live effective strength from the engine (timeline master / per-effect curves). Null = the config's value.</summary>
    public double? EffectiveStrength { get; init; }
    /// <summary>Strength used for this spawn (configured strength for previews, effective strength otherwise).</summary>
    public double Strength => Math.Clamp((IsPreview ? Config.ConfiguredStrength : EffectiveStrength ?? Config.EffectiveStrength) * StrengthScale, 0, 1);
}

/// <summary>
/// A running activation of an effect. Instances are created by the engine, advanced on the render thread
/// and rendered once per display per frame. They must not allocate in <see cref="Render"/>.
/// </summary>
public abstract class EffectInstance
{
    protected EffectInstance(SpawnContext ctx)
    {
        Id = ctx.Config.Metadata.Id;
        Surface = ctx.Surface;
        IsPreview = ctx.IsPreview;
        Duration = Math.Max(0.05, ctx.DurationOverride ?? ctx.Config.Duration);
        StrengthScale = Math.Clamp(ctx.StrengthScale, 0, 2);
        Seed = ctx.Random.Next(1 << 20);
        Random = new SeededRandom(Seed);
    }

    public string Id { get; }
    public DisplaySurface Surface { get; }
    public bool IsPreview { get; }
    public int Seed { get; }
    /// <summary>Strength multiplier from the anomaly director (1 for normal spawns).</summary>
    public double StrengthScale { get; }
    /// <summary>True if this instance was spawned as part of a coordinated event.</summary>
    public bool IsEventStage { get; internal set; }
    /// <summary>Per-instance deterministic random source (seeded from the engine RNG).</summary>
    protected IRandomSource Random { get; }

    public double Duration { get; protected set; }
    /// <summary>Wall-clock seconds since spawn.</summary>
    public double Age { get; private set; }
    /// <summary>Animation time: advances with the effect's speed setting.</summary>
    public double LocalTime { get; private set; }
    /// <summary>When set, the instance fades out quickly and is then removed.</summary>
    public bool Cancelled { get; private set; }
    private double _cancelFade = 1;

    /// <summary>True if any element covers a large area of the display. Large instances need a flash token and slow fades.</summary>
    public virtual bool IsLargeArea => false;
    protected virtual double AttackSeconds => 0.12;
    protected virtual double ReleaseSeconds => 0.30;

    public bool IsFinished => Age >= Duration || (Cancelled && _cancelFade <= 0);

    public void Cancel() => Cancelled = true;

    internal void Advance(double dt, double speed)
    {
        Age += dt;
        LocalTime += dt * speed;
        if (Cancelled) _cancelFade -= dt / 0.2;
        OnAdvance(dt);
    }

    protected virtual void OnAdvance(double dt) { }

    /// <summary>Normalised progress 0..1.</summary>
    public double Progress => Math.Clamp(Age / Duration, 0, 1);

    public virtual bool ReachedSoundMoment(SoundMoment moment, ResolvedEffectConfig cfg, double strength) => moment switch
    {
        SoundMoment.Escalation => Progress >= 0.16, SoundMoment.Peak => Progress >= 0.50,
        SoundMoment.Collapse => Progress >= 0.75, SoundMoment.Recovery => Progress >= 0.92, _ => true,
    };

    /// <summary>Fade envelope (0..1) with a minimum fade time for large-area instances.</summary>
    public double Envelope
    {
        get
        {
            var minFade = IsLargeArea ? SafetyLimits.MinLargeAreaFadeSeconds : 0.0;
            var attack = Math.Min(Math.Max(AttackSeconds, minFade), Duration * 0.45);
            var release = Math.Min(Math.Max(ReleaseSeconds, minFade), Duration * 0.5);
            var a = attack <= 0 ? 1 : MathUtil.SmoothStep(0, attack, Age);
            var r = release <= 0 ? 1 : MathUtil.SmoothStep(Duration, Duration - release, Age);
            var c = Cancelled ? Math.Clamp(_cancelFade, 0, 1) : 1;
            return Math.Min(a, r) * c;
        }
    }

    public abstract void Render(EffectRenderContext ctx);
}

/// <summary>
/// Per-frame drawing context handed to instances. All quads go through <see cref="Add"/>, which applies
/// the envelope, opacity, strength gate and the photosensitivity caps — effects cannot bypass them.
/// </summary>
public sealed class EffectRenderContext
{
    private QuadBatch _batch = null!;

    public DisplaySurface Surface { get; private set; } = null!;
    public ResolvedEffectConfig Config { get; private set; } = null!;
    public EffectInstance Instance { get; private set; } = null!;
    /// <summary>Strength used for drawing (0..1). Previews use the configured strength; sessions the effective one.</summary>
    public float Strength { get; private set; }
    public float Time { get; private set; }
    public bool ReducedMotion { get; private set; }
    /// <summary>Geometric render detail 0.4..1 (graphics quality). Scale fragment/particle counts with it, never strength.</summary>
    public double Quality { get; private set; } = 1;
    /// <summary>Temporal detail 0.3..1 (graphics quality): afterimage/echo/trail sample counts.</summary>
    public double Temporal { get; private set; } = 1;
    public double MaxLargeAreaOpacity { get; private set; } = 0.3;
    public Vector4 Primary => Config.Primary;
    public Vector4 Secondary => Config.Secondary;
    public float Dpi => Surface.DpiScale;
    public int QuadsAdded { get; private set; }
    /// <summary>Latest window positions (bounds only).</summary>
    public WindowSnapshot Windows { get; private set; } = WindowSnapshot.Empty;
    /// <summary>Screen coverage 0.1..1.</summary>
    public float Coverage { get; private set; } = 0.5f;
    /// <summary>A non-procedural frame source (custom image or live screen) is selected.</summary>
    public bool FrameSourceActive { get; internal set; }

    private float _alphaScale;

    internal void Begin(QuadBatch batch, DisplaySurface surface, EffectInstance inst, ResolvedEffectConfig cfg,
                        bool reducedMotion, double quality, double maxLargeAreaOpacity,
                        WindowSnapshot? windows = null, double coverage = 0.5, double temporal = 1, double? effectiveStrength = null)
    {
        Temporal = Math.Clamp(temporal, 0.3, 1);
        Windows = windows ?? WindowSnapshot.Empty;
        Coverage = (float)Math.Clamp(coverage, 0.1, 1);
        _batch = batch;
        Surface = surface;
        Instance = inst;
        Config = cfg;
        ReducedMotion = reducedMotion;
        Quality = quality;
        MaxLargeAreaOpacity = maxLargeAreaOpacity;
        var strength = Math.Clamp((inst.IsPreview ? cfg.ConfiguredStrength : effectiveStrength ?? cfg.EffectiveStrength) * inst.StrengthScale, 0, 1);
        Strength = (float)strength;
        Time = (float)inst.LocalTime;
        // Strength gate: an effect at 0% strength (or disabled, or master at 0%) renders nothing.
        var gate = MathUtil.SmoothStep(0.0, 0.12, strength);
        var motion = reducedMotion ? SafetyLimits.ReducedMotionOpacityScale : 1.0;
        _alphaScale = (float)(inst.Envelope * cfg.Opacity * gate * motion);
    }

    public float Get(string key, double fallback = 0) => (float)Config.Get(key, fallback);

    /// <summary>Adds a quad after applying envelope, opacity and safety caps. Returns false if it was culled.</summary>
    public bool Add(QuadInstance q)
    {
        var alpha = q.Color.W * _alphaScale;
        var surfaceArea = Math.Max(1f, Surface.Area);
        if (q.Area / surfaceArea > SafetyLimits.LargeAreaFraction)
            alpha = MathF.Min(alpha, (float)MaxLargeAreaOpacity);
        alpha = MathF.Min(alpha, (float)SafetyLimits.AbsoluteMaxOpacity);
        if (alpha < 0.002f) return false;
        q.Color.W = alpha;
        // Secondary colour alpha is used as a blend weight by some modes; scale it the same way. Frame modes keep a
        // source rectangle in Color2 (not a colour, never an opacity), so it passes through unchanged.
        if (!FrameSourceMath.Color2IsSourceRect(q.Params2.X)) q.Color2.W = MathF.Min(q.Color2.W, 1f);
        if (!_batch.Add(q)) return false;
        QuadsAdded++;
        return true;
    }

    internal void ResetCounters() => QuadsAdded = 0;
}
