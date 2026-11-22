using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>B2 — faint moving scanlines across a display with slow rolling interference bands.</summary>
public sealed class ScanlineDisruptionEffect : EffectDefinition
{
    public const string Id = "scanlines";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "B2",
        Name = "Scanline Disruption",
        Description = "Faint scrolling scanlines over a display, crossed by slow rolling interference bands.",
        Category = EffectCategory.DigitalInterference,
        ScreenWide = true,
        Weight = 0.7,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.4),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(7, 2, 30),
            ParameterDescriptor.CooldownParam(20),
            ParameterDescriptor.OpacityParam(0.5),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Lines", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Bands", "#29F3FF"),
            new() { Key = "spacing", Label = "Line spacing", Min = 2, Max = 12, Default = 4, Step = 1, Unit = "px", DisplayFormat = "0" },
            new() { Key = "bands", Label = "Interference bands", Min = 0, Max = 3, Default = 1, Step = 1, DisplayFormat = "0" },
            new() { Key = "corruption", Label = "Line corruption", Min = 0, Max = 1, Default = 0.4, DisplayScale = 100, Unit = "%", DisplayFormat = "0",
                    Description = "Broken, chroma-split scanline segments and thin hold slips where the line pattern jumps out of phase." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly float[] _bandPhase = new float[3];
        private readonly float[] _bandSize = new float[3];

        public Instance(SpawnContext ctx) : base(ctx)
        {
            for (var i = 0; i < 3; i++)
            {
                _bandPhase[i] = Random.RangeF(0, 1);
                _bandSize[i] = Random.RangeF(0.05, 0.12);
            }
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.8;
        protected override double ReleaseSeconds => 1.2;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var spacing = ctx.Get("spacing", 4) * ctx.Dpi;
            var scroll = ctx.ReducedMotion ? 0 : 18f * ctx.Dpi;
            ctx.Add(Quads.Scanlines(b, ctx.Primary, 0.10f + 0.25f * s, spacing, MathF.Max(1, ctx.Dpi), scroll, Seed, ctx.Time));

            var bands = (int)ctx.Get("bands", 1);
            for (var i = 0; i < bands; i++)
            {
                // Bands roll slowly downward and wrap.
                var center = (_bandPhase[i] + ctx.Time * (0.05f + 0.03f * i)) % 1.2f - 0.1f;
                ctx.Add(Quads.SoftBand(b, ctx.Secondary, ctx.Primary, 0.08f + 0.18f * s, center, _bandSize[i], false, 0.55f, Seed + i, ctx.Time));
                // A thin bright tracking line riding inside the band (small area, so not capped).
                var y = b.Y + center * b.Height;
                ctx.Add(Quads.Solid(new RectF(b.X, y, b.Width, MathF.Max(1, 1.5f * ctx.Dpi)), ctx.Secondary, 0.25f + 0.3f * s, 0, 0.7f));
            }

            RenderCorruption(ctx, b, s, spacing);
        }

        private static readonly System.Numerics.Vector4 Gap = new(0.02f, 0.02f, 0.035f, 1);
        private const int MaxSegments = 18;

        /// <summary>
        /// Corrupted scanlines (Session B, §A): short broken line segments with a dark gap and red/cyan copies
        /// that re-roll ~12×/s, plus thin "hold slips" where the scanline pattern is out of phase. Every element
        /// is a thin strip (small area), so fast changes stay within the small-scale flicker rule.
        /// </summary>
        private void RenderCorruption(EffectRenderContext ctx, in RectF b, float s, float spacing)
        {
            var corruption = MathUtil.Clamp01(ctx.Get("corruption", 0.4f));
            if (corruption <= 0) return;
            var rm = ctx.ReducedMotion;
            var dpi = ctx.Dpi;
            var step = rm ? 0 : (int)(ctx.Time * 12);
            var count = Math.Min(MaxSegments, (int)MathF.Round((3 + 15 * corruption) * (0.4f + 0.6f * s)));
            for (var i = 0; i < count; i++)
            {
                var y = b.Y + Hash.F(Seed + 20, i, step) * b.Height;
                y -= (y - b.Y) % MathF.Max(1, spacing); // snap to the scanline grid
                var w = (0.03f + 0.22f * Hash.F(Seed + 21, i, step)) * b.Width;
                var x = b.X + Hash.F(Seed + 22, i, step) * (b.Width - w);
                var h = MathF.Max(1, (1 + Hash.F(Seed + 23, i, step)) * dpi);
                var split = (2 + 6 * corruption * Hash.F(Seed + 24, i, step)) * dpi;
                // A dropout gap splits the segment in two.
                var gapAt = 0.3f + 0.4f * Hash.F(Seed + 25, i, step);
                var gapW = w * 0.08f;
                var left = new RectF(x, y, w * gapAt, h);
                var right = new RectF(x + w * gapAt + gapW, y, w * (1 - gapAt) - gapW, h);
                ctx.Add(Quads.Solid(new RectF(x, y - h, w, h * 3), Gap, 0.35f));
                ctx.Add(Quads.Solid(left.Offset(split, 0), ctx.Primary, 0.5f, 0, 1f));
                ctx.Add(Quads.Solid(right.Offset(-split, 0), ctx.Secondary, 0.5f, 0, 1f));
            }

            if (rm || Hash.F(Seed + 30, step / 3) > 0.25f + 0.5f * corruption) return;
            // Hold slip: a thin full-width strip whose scanlines run out of phase with the rest.
            var sh = (6 + 14 * Hash.F(Seed + 31, step / 3)) * dpi;
            var sy = b.Y + Hash.F(Seed + 32, step / 3) * (b.Height - sh);
            var slip = new RectF(b.X, sy, b.Width, sh);
            ctx.Add(Quads.Solid(slip, Gap, 0.3f));
            ctx.Add(Quads.Scanlines(slip, ctx.Secondary, 0.35f + 0.3f * s, spacing, MathF.Max(1, dpi), 140 * dpi, Seed + 33, ctx.Time + spacing * 0.5f));
        }
    }
}
