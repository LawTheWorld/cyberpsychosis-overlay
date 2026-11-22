using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X10 — Optical Recalibration. An optic tries to re-acquire a target: four corner brackets start out of
/// alignment (scattered, red/cyan split) and converge on the target with a damped wobble while a
/// calibration line sweeps across and then down, rulers tick along the edges and a focus ring pulls in to
/// the crosshair. On lock the brackets tighten and brighten, then everything releases.
/// </summary>
public sealed class OpticalRecalibrationEffect : EffectDefinition
{
    public const string Id = "optical-recalibration";
    private const int Ticks = 12;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X10",
        Name = "Optical Recalibration",
        Description = "Misaligned focus brackets converge on a target with a damped wobble while a calibration line sweeps across, rulers tick and a focus ring pulls in to lock.",
        Category = EffectCategory.HudEffects,
        MinInstability = 0,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(2.6, 1.2, 6),
            ParameterDescriptor.CooldownParam(12),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Lock", "#29F3FF"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Misalignment", "#FF2A4D"),
            new() { Key = "size", Label = "Target size", Min = 0.1, Max = 0.45, Default = 0.25, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Width of the target region relative to the display." },
            new() { Key = "misalign", Label = "Misalignment", Min = 10, Max = 200, Default = 70, Step = 5, Unit = "px", DisplayFormat = "0", Description = "How far the brackets start from the target (full strength)." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _target;
        private readonly Vector2[] _scatter = new Vector2[4];
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var w = b.Width * (float)ctx.Config.Get("size", 0.25);
            var h = w * Random.RangeF(0.55, 0.8);
            _target = PlaceInside(b, w, h, Random.RangeF(0.1, 0.9), Random.RangeF(0.1, 0.9));
            for (var i = 0; i < 4; i++) _scatter[i] = new Vector2(Random.RangeF(-1, 1), Random.RangeF(-1, 1));
            // The focus ring's quad is about the size of the target.
            _large = IsLarge(_target.Inflate(_target.Width * 0.1f, _target.Width * 0.1f), ctx.Surface);
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.1;
        protected override double ReleaseSeconds => 0.3;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var rm = ctx.ReducedMotion;
            var p = (float)Math.Clamp(ctx.Time / Math.Max(0.1, Duration), 0, 1);
            var lockCol = ctx.Primary;
            var miss = ctx.Secondary;
            var r = _target;
            var thick = MathF.Max(1, (1.5f + 1.5f * s) * dpi);

            // Alignment 0 → 1 over the first 70%, with a damped wobble (none in reduced motion).
            var a = EaseOut(p / 0.7f);
            var wobble = rm ? 0 : MathF.Exp(-p * 7) * MathF.Sin(p * 38) * (1 - a);
            var error = (1 - a) + wobble * 0.6f;
            var locked = p > 0.72f;
            var misalign = ctx.Get("misalign", 70) * dpi * (0.4f + 0.6f * s);

            // Corner brackets: each starts scattered and converges; red/cyan split shrinks with the error.
            var len = MathF.Min(r.Width, r.Height) * 0.18f;
            var split = MathF.Abs(error) * 8 * dpi;
            for (var i = 0; i < 4; i++)
            {
                var off = _scatter[i] * misalign * error;
                var cx = (i & 1) == 0 ? r.X : r.Right;
                var cy = (i & 2) == 0 ? r.Y : r.Bottom;
                var sx = (i & 1) == 0 ? 1 : -1;
                var sy = (i & 2) == 0 ? 1 : -1;
                var x = cx + off.X;
                var y = cy + off.Y;
                var col = locked ? White : lockCol;
                var alpha = locked ? 0.85f : 0.6f;
                Corner(ctx, x, y, sx, sy, len, thick, col, alpha);
                if (split > 0.5f)
                {
                    Corner(ctx, x + split, y, sx, sy, len, thick, miss, 0.45f);
                    Corner(ctx, x - split, y, sx, sy, len, thick, lockCol, 0.35f);
                }
            }

            // Calibration sweep: across (0..0.35), then down (0.35..0.7).
            if (p < 0.7f)
            {
                if (p < 0.35f)
                {
                    var x = r.X + EaseInOut(p / 0.35f) * r.Width;
                    ctx.Add(Quads.Solid(new RectF(x - thick / 2, r.Y, thick, r.Height), lockCol, 0.55f, 0, 0.8f));
                    ctx.Add(Quads.Solid(new RectF(x - 18 * dpi, r.Y, 18 * dpi, r.Height), lockCol, 0.12f, 9 * dpi, 0.8f));
                }
                else
                {
                    var y = r.Y + EaseInOut((p - 0.35f) / 0.35f) * r.Height;
                    ctx.Add(Quads.Solid(new RectF(r.X, y - thick / 2, r.Width, thick), lockCol, 0.55f, 0, 0.8f));
                    ctx.Add(Quads.Solid(new RectF(r.X, y - 18 * dpi, r.Width, 18 * dpi), lockCol, 0.12f, 9 * dpi, 0.8f));
                }
            }

            // Rulers: ticks along the top and left edges, the major ones longer.
            for (var k = 0; k <= Ticks; k++)
            {
                var major = k % 4 == 0;
                var tl = (major ? 9 : 5) * dpi;
                var tx = r.X + k / (float)Ticks * r.Width;
                var ty = r.Y + k / (float)Ticks * r.Height;
                ctx.Add(Quads.Solid(new RectF(tx, r.Y - tl - 3 * dpi, MathF.Max(1, dpi), tl), lockCol, 0.45f, 0, 0.6f));
                ctx.Add(Quads.Solid(new RectF(r.X - tl - 3 * dpi, ty, tl, MathF.Max(1, dpi)), lockCol, 0.45f, 0, 0.6f));
            }

            // Focus ring pulling in to the crosshair, and the crosshair itself.
            var maxR = MathF.Min(r.Width, r.Height) * 0.55f;
            var minR = 10 * dpi;
            var ringR = MathUtil.Lerp(maxR, minR, a);
            var rr = new RectF(r.CenterX - maxR - 4 * dpi, r.CenterY - maxR - 4 * dpi, (maxR + 4 * dpi) * 2, (maxR + 4 * dpi) * 2);
            ctx.Add(Quads.Ring(rr, locked ? White : lockCol, miss, 0.35f + 0.35f * a, ringR, MathF.Max(1.5f, 2 * dpi), rm ? 0 : 0.15f, Seed, ctx.Time, 0.7f));
            var ch = 14 * dpi;
            ctx.Add(Quads.Solid(new RectF(r.CenterX - ch, r.CenterY - thick / 2, ch * 2, thick), lockCol, 0.6f, 0, 0.7f));
            ctx.Add(Quads.Solid(new RectF(r.CenterX - thick / 2, r.CenterY - ch, thick, ch * 2), lockCol, 0.6f, 0, 0.7f));
        }

        private static void Corner(EffectRenderContext ctx, float x, float y, int sx, int sy, float len, float thick, Vector4 col, float alpha)
        {
            ctx.Add(Quads.Solid(new RectF(sx > 0 ? x : x - len, sy > 0 ? y : y - thick, len, thick), col, alpha, 0, 0.6f));
            ctx.Add(Quads.Solid(new RectF(sx > 0 ? x : x - thick, sy > 0 ? y : y - len, thick, len), col, alpha, 0, 0.6f));
        }
    }
}
