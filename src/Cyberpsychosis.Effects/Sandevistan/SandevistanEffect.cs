using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Sandevistan;

/// <summary>
/// S1 — the Sandevistan visual. A chromatic activation shockwave, red/cyan afterimage trails behind our own
/// speed-lines and phantom brackets, optical desync slices, edge chroma and slow scan drift, then a fast
/// inward collapse. Purely drawn geometry: nothing is captured and nothing is actually slowed down.
/// <para>
/// The card's duration / cooldown / strength are the Sandevistan's duration / cooldown / intensity
/// (see <see cref="SandevistanTiming"/>). Frequency is fixed at 0 so the scheduler never spawns it on its
/// own; it appears only when activated manually (via <see cref="SandevistanDriver"/>) or previewed.
/// </para>
/// </summary>
public sealed class SandevistanEffect : EffectDefinition
{
    public const string Id = "sandevistan";
    public const string ActivationKey = "activation";
    public const string ReleaseKey = "release";
    public const string TimeScaleKey = "timeScale";
    public const string TrailsKey = "trails";
    public const string TrailSpreadKey = "trailSpread";

    private const int LineCount = 16;
    private const int BracketCount = 4;
    private const int SliceCount = 6;
    private static readonly Vector4 White = new(0.92f, 0.97f, 1f, 1);

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "S1",
        Name = "Sandevistan",
        Description = "Manual time-dilation visual: chromatic activation pulse, red/cyan afterimage trails and optical desync, then a fast collapse. "
                    + "Activated by its hotkey, a timeline or episode event, or — only if you enable it — the automatic scheduler. Visual only — nothing is actually slowed down.",
        Category = EffectCategory.ScreenDistortion,
        ScreenWide = true,
        // Eligible by default (all effects are); official presets still choose their own set (LOW has no screen-wide effects).
        Weight = 0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.75) with { Label = "Intensity" },
            ParameterDescriptor.FrequencyParam(0, max: 0) with { Description = "Sandevistan is manual-only; it is never scheduled randomly." },
            ParameterDescriptor.DurationParam(6, SandevistanTiming.MinDuration, 20) with { Label = "Engaged time", Description = "How long Sandevistan stays fully engaged after activation." },
            ParameterDescriptor.CooldownParam(10, 120) with { Description = "Recharge time after Sandevistan ends before it can be activated again." },
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Trail A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Trail B", "#29F3FF"),
            new() { Key = ActivationKey, Label = "Activation", Min = SandevistanTiming.MinActivation, Max = SandevistanTiming.MaxActivation, Default = 0.45, Step = 0.05, Unit = "s", DisplayFormat = "0.00",
                    Description = "Length of the activation pulse." },
            new() { Key = ReleaseKey, Label = "Collapse", Min = SandevistanTiming.MinRelease, Max = SandevistanTiming.MaxRelease, Default = 0.35, Step = 0.05, Unit = "s", DisplayFormat = "0.00",
                    Description = "Length of the deactivation collapse." },
            new() { Key = TimeScaleKey, Label = "Effect slow-down", Min = SandevistanTiming.MinTimeScale, Max = 1, Default = 0.35, DisplayScale = 100, Unit = "%", DisplayFormat = "0",
                    Description = "Animation speed of other overlay effects while engaged (100% = unchanged). Only our own effects slow down." },
            new() { Key = TrailsKey, Label = "Afterimages", Min = 1, Max = 8, Default = 5, Step = 1, DisplayFormat = "0",
                    Description = "Number of red/cyan afterimages behind each element." },
            new() { Key = TrailSpreadKey, Label = "Trail spread", Min = 4, Max = 80, Default = 22, Step = 1, Unit = "px", DisplayFormat = "0",
                    Description = "Distance between afterimages." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    /// <summary>Reads controller timing from this effect's resolved settings.</summary>
    public static SandevistanTiming TimingFrom(ResolvedEffectConfig cfg) => new SandevistanTiming(
        cfg.Enabled,
        cfg.Duration,
        cfg.Cooldown,
        cfg.Get(ActivationKey, 0.45),
        cfg.Get(ReleaseKey, 0.35),
        cfg.Get(TimeScaleKey, 0.35)).Clamped();

    /// <summary>
    /// One display's Sandevistan visual. Unattached (previews) it plays a self-contained
    /// activate → engaged → collapse timeline; attached to a controller it follows the controller's phase
    /// and ends when the engagement ends (instantly on emergency stop).
    /// </summary>
    internal sealed class Instance : EffectInstance, ITimeScaleExempt
    {
        private readonly float _cx, _cy, _maxR;
        private readonly float[] _lineY = new float[LineCount], _lineX0 = new float[LineCount], _lineLen = new float[LineCount],
                                 _lineV = new float[LineCount], _lineH = new float[LineCount];
        private readonly RectF[] _brackets = new RectF[BracketCount];
        private readonly Vector2[] _bracketV = new Vector2[BracketCount];
        private readonly double _demoActivation, _demoRelease, _demoEngaged;

        private SandevistanController? _controller;
        private int _generation;
        private SandevistanSnapshot _snap;
        private double _collapseStartAge = -1;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            _cx = b.CenterX;
            _cy = b.CenterY;
            _maxR = MathF.Sqrt(b.Width * b.Width + b.Height * b.Height) * 0.55f;
            for (var i = 0; i < LineCount; i++)
            {
                _lineY[i] = b.Y + Random.RangeF(0.04, 0.96) * b.Height;
                _lineX0[i] = Random.RangeF(0, 1);
                _lineLen[i] = Random.RangeF(90, 320) * dpi;
                _lineV[i] = Random.RangeF(0.03, 0.11) * Random.Sign(); // screen widths per second: slow, "dilated"
                _lineH[i] = Random.RangeF(1, 3) * dpi;
            }
            for (var i = 0; i < BracketCount; i++)
            {
                var w = Random.RangeF(150, 400) * dpi;
                var h = Random.RangeF(80, 230) * dpi;
                _brackets[i] = new RectF(b.X + Random.RangeF(0.05, 0.95) * (b.Width - w), b.Y + Random.RangeF(0.08, 0.92) * (b.Height - h), w, h);
                _bracketV[i] = new Vector2(Random.RangeF(-26, 26), Random.RangeF(-14, 14)) * dpi;
            }
            var t = TimingFrom(ctx.Config);
            _demoActivation = t.ActivationSeconds;
            _demoRelease = t.ReleaseSeconds;
            _demoEngaged = Math.Min(t.DurationSeconds, ctx.IsPreview ? 6 : t.DurationSeconds);
            Duration = _demoActivation + _demoEngaged + _demoRelease;
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.25;
        protected override double ReleaseSeconds => 0.25;

        /// <summary>The engagement generation this visual belongs to (attached instances only).</summary>
        public int Generation => _generation;
        public bool IsAttached => _controller is not null;
        /// <summary>True once the instance ended because its engagement ended (not because the engine removed it).</summary>
        public bool EndedByController { get; private set; }

        /// <summary>Binds the visual to a live engagement. Called by <see cref="SandevistanDriver"/> right after spawning.</summary>
        internal void Attach(SandevistanController controller, int generation)
        {
            _controller = controller;
            _generation = generation;
            _snap = controller.Snapshot;
            Duration = 1e9; // lifetime now comes from the controller
        }

        protected override void OnAdvance(double dt)
        {
            if (_controller is null) return;
            _snap = _controller.Snapshot;
            if (_snap.Generation != _generation || !_snap.IsEngaged)
            {
                // Engagement over (level already faded to 0 by the collapse) or emergency stop (instant).
                EndedByController = true;
                Duration = Math.Max(0.05, Age);
                _snap = default;
                return;
            }
            if (_snap.Phase == SandevistanPhase.Deactivating && _collapseStartAge < 0) _collapseStartAge = Age;
        }

        /// <summary>Visual level 0..1 and collapse progress (-1 when not collapsing).</summary>
        private (float Level, float Collapse) Timeline()
        {
            if (_controller is not null)
            {
                var collapse = _snap.Phase == SandevistanPhase.Deactivating ? (float)_snap.PhaseProgress : -1f;
                return ((float)_snap.Level, collapse);
            }
            var age = Age;
            var up = MathUtil.SmoothStep(0, _demoActivation, age);
            var releaseStart = _demoActivation + _demoEngaged;
            if (age < releaseStart) return ((float)up, -1f);
            var q = Math.Clamp((age - releaseStart) / _demoRelease, 0, 1);
            return ((float)(1 - MathUtil.SmoothStep(0, 1, q)), (float)q);
        }

        public override void Render(EffectRenderContext ctx)
        {
            var (level, collapse) = Timeline();
            if (level <= 0.002f) return;

            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var gain = level * (0.45f + 0.55f * s);
            var trails = Math.Clamp((int)ctx.Get(TrailsKey, 5), 1, 8);
            var spread = ctx.Get(TrailSpreadKey, 22) * dpi * (0.5f + 0.5f * s);
            var red = ctx.Primary;
            var cyan = ctx.Secondary;

            // 1) Activation shockwave: offset red/cyan rings racing outward (first ~0.7 s of the instance).
            var age = (float)Age;
            var pulseLen = (float)_demoActivation + 0.3f;
            if (age < pulseLen && collapse < 0)
            {
                var p = age / pulseLen;
                var ease = 1 - (1 - p) * (1 - p);
                var radius = ease * _maxR;
                var aberr = (6 + 12 * s) * dpi * (1 - p * 0.5f);
                var thick = (14 + 26 * s) * dpi;
                var a = 0.55f * (1 - p) * (0.5f + 0.5f * s);
                var rr = new RectF(_cx - _maxR, _cy - _maxR, _maxR * 2, _maxR * 2);
                ctx.Add(Quads.Ring(rr, red, red, a, radius + aberr, thick, 0.25f, Seed, t));
                ctx.Add(Quads.Ring(rr, cyan, cyan, a, MathF.Max(0, radius - aberr), thick, 0.25f, Seed + 1, t));
                ctx.Add(Quads.Ring(rr, White, cyan, a * 0.7f, radius, thick * 0.25f, 0.1f, Seed + 2, t, 0.8f));
            }

            // 2) Collapse: rings swap sides and contract toward the centre.
            if (collapse >= 0)
            {
                var q = collapse;
                var radius = (1 - q) * (1 - q) * _maxR * 0.7f;
                var aberr = (10 + 16 * s) * dpi * (1 - q);
                var thick = (10 + 18 * s) * dpi;
                var a = 0.5f * (1 - q) * (0.5f + 0.5f * s);
                var rr = new RectF(_cx - _maxR, _cy - _maxR, _maxR * 2, _maxR * 2);
                ctx.Add(Quads.Ring(rr, cyan, cyan, a, radius + aberr, thick, 0.3f, Seed + 3, t));
                ctx.Add(Quads.Ring(rr, red, red, a, MathF.Max(0, radius - aberr), thick, 0.3f, Seed + 4, t));
            }

            // 3) Edge chroma: red on the left, cyan on the right, thin top/bottom bars, plus peripheral grain.
            var edgeW = (10 + 26 * s) * dpi;
            ctx.Add(Quads.Solid(new RectF(b.X, b.Y, edgeW, b.Height), red, 0.32f * gain, edgeW * 0.9f, 1f));
            ctx.Add(Quads.Solid(new RectF(b.Right - edgeW, b.Y, edgeW, b.Height), cyan, 0.32f * gain, edgeW * 0.9f, 1f));
            var barH = (3 + 5 * s) * dpi;
            ctx.Add(Quads.Solid(new RectF(b.X, b.Y, b.Width, barH), cyan, 0.22f * gain, barH, 1f));
            ctx.Add(Quads.Solid(new RectF(b.X, b.Bottom - barH, b.Width, barH), red, 0.22f * gain, barH, 1f));
            ctx.Add(Quads.EdgeNoise(b, red, cyan, 0.28f * gain, (70 + 90 * s) * dpi, 3 * dpi, 0.25f + 0.25f * s, rm ? 2 : 7, Seed + 5, t));

            // 4) Temporal drift: very faint scanlines crawling slowly (time feels thick).
            ctx.Add(Quads.Scanlines(b, cyan, 0.10f * gain, 4 * dpi, 1 * dpi, rm ? 0 : 6 * dpi, Seed + 6, t));

            // 5) Speed-lines with afterimage trails. Motion is slow; trails are past positions of the same line.
            var lag = 0.07f;
            for (var i = 0; i < LineCount; i++)
            {
                var len = _lineLen[i] * (0.6f + 0.4f * level);
                var h = _lineH[i];
                for (var k = trails; k >= 0; k--)
                {
                    var tk = rm ? 0 : t - k * lag;
                    var x = b.X + Wrap(_lineX0[i] + _lineV[i] * tk) * (b.Width + len) - len;
                    var dy = k == 0 ? 0 : ((k & 1) == 0 ? -1 : 1) * MathF.Min(k, 3) * dpi;
                    var dx = rm ? -MathF.Sign(_lineV[i]) * k * spread * 0.5f : 0;
                    var col = k == 0 ? White : ((k & 1) == 1 ? red : cyan);
                    var a = (k == 0 ? 0.55f : 0.42f * MathF.Pow(0.72f, k - 1)) * gain;
                    ctx.Add(Quads.Solid(new RectF(x + dx, _lineY[i] + dy, len, h), col, a, h, 1f));
                }
            }

            // 6) Phantom brackets: our own panel outlines drifting, each dragging red/cyan afterimages.
            for (var i = 0; i < BracketCount; i++)
            {
                var r0 = _brackets[i];
                var v = _bracketV[i];
                var thick = (1.5f + 1.5f * s) * dpi;
                for (var k = trails; k >= 0; k--)
                {
                    var tk = rm ? 0 : t - k * lag * 1.6f;
                    var off = v * Ping(tk * 0.25f + i * 0.31f) * 3f;
                    var extra = rm ? new Vector2(k * spread * 0.4f, 0) : Vector2.Zero;
                    if (k > 0 && !rm) extra = new Vector2(((k & 1) == 1 ? 1 : -1) * k * spread * 0.18f, 0);
                    var r = r0.Offset(off.X + extra.X, off.Y + extra.Y);
                    var col = k == 0 ? White : ((k & 1) == 1 ? red : cyan);
                    var a = (k == 0 ? 0.5f : 0.38f * MathF.Pow(0.7f, k - 1)) * gain;
                    ctx.Add(Quads.Frame(r, col, a, thick, k == 0 ? 0 : 10 * dpi, k == 0 ? 0 : 0.35f, rm ? 0 : 4, Seed + 20 + i * 8 + k, t, 0.7f));
                }
            }

            // 7) Optical desync slices: thin bands whose red and cyan copies drift out of register.
            var step = rm ? (int)(t * 1) : (int)(t * 7);
            for (var i = 0; i < SliceCount; i++)
            {
                if (Hash.F(Seed + 40, i, step) < 0.35f) continue;
                var y = b.Y + Hash.F(Seed + 41, i, step) * b.Height;
                var h = (2 + 9 * Hash.F(Seed + 42, i, step)) * dpi;
                var w = (0.18f + 0.45f * Hash.F(Seed + 43, i, step)) * b.Width;
                var x = b.X + Hash.F(Seed + 44, i, step) * (b.Width - w);
                var off = (rm ? 4 : 6 + 22 * s * Hash.F(Seed + 45, i, step)) * dpi * level;
                var slice = new RectF(x, y, w, h);
                ctx.Add(Quads.Solid(slice.Offset(off, 0), red, 0.34f * gain, 0, 1f));
                ctx.Add(Quads.Solid(slice.Offset(-off, 0), cyan, 0.34f * gain, 0, 1f));
            }
        }

        private static float Wrap(float v) => v - MathF.Floor(v);
        /// <summary>Triangle wave 0..1..0, period 1: smooth back-and-forth drift without jumps.</summary>
        private static float Ping(float v) { var f = Wrap(v); return f < 0.5f ? f * 2 : 2 - f * 2; }
    }
}
