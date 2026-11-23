using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X1 — Reality Desync. A stack of duplicated geometry bands (registration lines and blocks, drawn by us)
/// slides out of register: each band accelerates sideways in its own direction, its red/cyan copies
/// separating further the further it drifts, leaving a dark vacancy where it belongs. Then everything
/// snaps back with a small overshoot and a registration-mark tick, and the next drift starts in new
/// directions. Unlike tearing (thin random strips) the bands keep their identity and visibly re-align.
/// </summary>
public sealed class RealityDesyncEffect : EffectDefinition
{
    public const string Id = "reality-desync";
    private const int MaxBands = 14;
    private const int BlocksPerBand = 5;
    private const float SnapSeconds = 0.07f, HoldSeconds = 0.14f, Overshoot = 0.2f;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X1",
        Name = "Reality Desync",
        Description = "Stacked bands of duplicated geometry drift out of register with growing red/cyan separation, then snap back into alignment with an overshoot.",
        Category = EffectCategory.ScreenDistortion,
        MinInstability = 10,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(3),
            ParameterDescriptor.DurationParam(1.8, 0.6, 5),
            ParameterDescriptor.CooldownParam(6),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Channel A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Channel B", "#29F3FF"),
            new() { Key = "bands", Label = "Bands", Min = 3, Max = MaxBands, Default = 8, Step = 1, DisplayFormat = "0", Description = "Number of stacked bands that drift independently." },
            new() { Key = "displacement", Label = "Displacement", Min = 8, Max = 160, Default = 48, Step = 1, Unit = "px", DisplayFormat = "0", Description = "How far a band drifts before it snaps back (full strength)." },
            new() { Key = "drift", Label = "Drift time", Min = 0.3, Max = 1.5, Default = 0.75, Step = 0.05, Unit = "s", DisplayFormat = "0.00", Description = "Time a band spends drifting before the snap." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _band;
        private readonly int _count;
        private readonly float[] _y = new float[MaxBands], _h = new float[MaxBands], _weight = new float[MaxBands];
        private readonly float[] _bx = new float[MaxBands * BlocksPerBand], _bw = new float[MaxBands * BlocksPerBand];
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            var w = Random.RangeF(0.4, 0.9) * b.Width;
            var h = MathF.Min(Random.RangeF(110, 380) * dpi, b.Height * 0.6f);
            _band = PlaceInside(b, w, h, Random.RangeF(0, 1), Random.RangeF(0.05, 0.95));
            _large = IsLarge(_band, ctx.Surface);
            _count = Math.Clamp((int)Math.Round(ctx.Config.Get("bands", 8) * Math.Clamp(ctx.Quality, 0.5, 1)), 3, MaxBands);

            // Random band heights that tile the region exactly.
            var total = 0f;
            for (var i = 0; i < _count; i++) { _h[i] = Random.RangeF(0.5, 1.5); total += _h[i]; }
            var y = _band.Y;
            for (var i = 0; i < _count; i++)
            {
                _h[i] = _h[i] / total * _band.Height;
                _y[i] = y;
                y += _h[i];
                _weight[i] = Random.RangeF(0.35, 1);
                for (var k = 0; k < BlocksPerBand; k++)
                {
                    _bw[i * BlocksPerBand + k] = Random.RangeF(0.03, 0.16);
                    _bx[i * BlocksPerBand + k] = Random.RangeF(0, 1);
                }
            }
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.05;
        protected override double ReleaseSeconds => 0.15;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var disp = ctx.Get("displacement", 48) * dpi * (0.3f + 0.7f * s);
            var drift = MathF.Max(0.3f, ctx.Get("drift", 0.75f));
            var cycle = drift + SnapSeconds + HoldSeconds;

            int k;
            float amount;
            var snapping = false;
            if (rm)
            {
                k = 0;
                amount = 0.35f; // static misregistration: no drift, snap or hop
            }
            else
            {
                k = (int)MathF.Floor(t / cycle);
                var u = t - k * cycle;
                if (u < drift) amount = EaseIn(u / drift);
                else if (u < drift + SnapSeconds) { amount = MathUtil.Lerp(1f, -Overshoot, EaseOut((u - drift) / SnapSeconds)); snapping = true; }
                else
                {
                    var x = u - drift - SnapSeconds;
                    amount = -Overshoot * MathF.Exp(-x * 14) * MathF.Cos(x * 38);
                    snapping = x < 0.06f;
                }
            }

            var pa = ctx.Primary;
            var pb = ctx.Secondary;
            for (var i = 0; i < _count; i++)
            {
                var dir = Hash.S(Seed, i, k);
                if (MathF.Abs(dir) < 0.25f) dir = dir < 0 ? -0.25f : 0.25f;
                var off = amount * dir * disp * _weight[i];
                var mag = MathF.Abs(off) / MathF.Max(1, disp);
                var split = MathF.Abs(off) * 0.22f + (1 + 2 * s) * dpi;
                var y = _y[i];
                var h = _h[i];

                // Vacancy where the band belongs; grain inside it once the drift is large.
                if (mag > 0.05f)
                {
                    var hole = new RectF(_band.X, y, _band.Width, h);
                    ctx.Add(Quads.Solid(hole, Shadow, 0.30f * MathF.Min(1, mag * 1.4f)));
                    if (mag > 0.45f)
                        ctx.Add(Quads.NoiseBlocks(hole, pa, pb, 0.35f * mag, 3 * dpi, 0.12f + 0.2f * s, rm ? 2 : 16, 0.5f, Seed + i, t));
                }

                // Displaced band content: torn slice data at native resolution, shifted with the band.
                if (mag > 0.15f && ctx.Quality > 0.45)
                    ctx.Add(Quads.Slices(new RectF(_band.X + off, y, _band.Width, h), pa, pb, 0.45f * MathF.Min(1, mag * 1.5f),
                                         MathF.Max(1, (3f - (float)ctx.Quality) * dpi), 0.25f + 0.25f * s, split * 1.5f, 0, Seed + 70 + i, k));

                // Registration line on top of the band and its blocks, displaced and chroma-split.
                var line = new RectF(_band.X + off, y, _band.Width, MathF.Max(1, 1.5f * dpi));
                ChromaSolid(ctx, line, split, 0.42f, pa, pb, 0.32f);
                var bh = h * 0.5f;
                var by = y + (h - bh) * 0.6f;
                for (var j = 0; j < BlocksPerBand; j++)
                {
                    var idx = i * BlocksPerBand + j;
                    var bw = _bw[idx] * _band.Width;
                    var bx = _band.X + _bx[idx] * (_band.Width - bw) + off;
                    ChromaSolid(ctx, new RectF(bx, by, bw, bh), split, 0.26f, pa, pb, 0.12f);
                }
            }

            // Registration ticks flare on the snap.
            var tickAlpha = snapping ? 0.7f : 0.25f;
            Brackets(ctx, _band.Inflate(4 * dpi, 4 * dpi), 18 * dpi, MathF.Max(1, 2 * dpi), White, tickAlpha * (0.5f + 0.5f * s));
        }
    }
}
