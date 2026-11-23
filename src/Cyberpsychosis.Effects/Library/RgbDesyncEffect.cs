using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// C1 — RGB desynchronisation (synthetic). Red and cyan channel copies of a window's (or region's)
/// silhouette snap apart and back together, with chromatic fringe slices across the region. Draws over
/// the screen; no pixels are sampled, so the "channels" are drawn edges and bands, not the real image.
/// </summary>
public sealed class RgbDesyncEffect : EffectDefinition
{
    public const string Id = "rgb-desync";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "C1",
        Name = "RGB Desynchronization",
        Description = "Red and cyan channel copies of a window's outline snap apart with fringe slices across it. Synthetic overlay: edges and bands are drawn, screen pixels are not shifted.",
        Category = EffectCategory.ScreenDistortion,
        Weight = 1.3,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(5),
            ParameterDescriptor.DurationParam(0.7, 0.15, 3),
            ParameterDescriptor.CooldownParam(3),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Red channel", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Cyan channel", "#29F3FF"),
            new() { Key = "displacement", Label = "Displacement", Min = 2, Max = 60, Default = 18, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Maximum channel separation at full strength." },
            new() { Key = "slices", Label = "Fringe slices", Min = 0, Max = 24, Default = 9, Step = 1, DisplayFormat = "0", Description = "Number of chromatic bands drawn across the region." },
            new() { Key = "snap", Label = "Snap rate", Min = 2, Max = 30, Default = 14, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "How often the separation jumps to a new value." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly float _dirY;
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _target = RegionTarget.Pick(ctx, Random, 0.25f, 0.75f);
            _dirY = Random.Chance(0.3) ? Random.RangeF(-0.35, 0.35) : 0;
            _large = _target.Initial.Area / MathF.Max(1, ctx.Surface.Area) > Core.Safety.SafetyLimits.LargeAreaFraction;
        }

        public override bool IsLargeArea => _large;

        protected override double AttackSeconds => 0.02;
        protected override double ReleaseSeconds => 0.08;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * ctx.Get("snap", 14));
            // Separation snaps between values; some steps fall back to (almost) aligned for a stutter.
            var h = Hash.F(Seed, step);
            var max = ctx.Get("displacement", 18) * dpi * (0.25f + 0.75f * s);
            var d = h < 0.18f ? max * 0.08f : max * (0.35f + 0.65f * Hash.F(Seed + 1, step));
            var dy = d * _dirY;
            var thick = MathF.Max(1, (1.5f + 1.5f * s) * dpi);

            var red = ctx.Primary;
            var cyan = ctx.Secondary;
            Shapes.Outline(ctx, r.Offset(d, dy), thick, red, 0.75f, 1f);
            Shapes.Outline(ctx, r.Offset(-d, -dy), thick, cyan, 0.75f, 1f);
            // Inner echo for depth at high strength.
            if (s > 0.5f) Shapes.Outline(ctx, r.Offset(d * 1.8f, dy * 1.8f), thick * 0.6f, red, 0.3f, 1f);

            // Dense channel-split micro-slices across the whole region (Slices shader, per-pixel detail), re-rolled on
            // every snap: the window looks like its scanlines are out of register, not just its outline.
            ctx.Add(Quads.Slices(r, red, cyan, 0.5f + 0.25f * s, MathF.Max(1, (3f - (float)ctx.Quality) * dpi),
                                 0.12f + 0.25f * s, d * 1.2f, 0, Seed + 30, step));

            // Chromatic fringe slices across the region.
            var slices = (int)MathF.Round(ctx.Get("slices", 9) * (0.4f + 0.6f * s) * (float)Math.Clamp(ctx.Quality, 0.4, 1));
            for (var i = 0; i < slices; i++)
            {
                var sh = (1.5f + 9f * Hash.F(Seed + 2, i, step / 2)) * dpi;
                var sy = r.Y + Hash.F(Seed + 3, i, step / 2) * MathF.Max(1, r.Height - sh);
                var sw = r.Width * (0.3f + 0.7f * Hash.F(Seed + 4, i, step / 3));
                var sx = r.X + Hash.F(Seed + 5, i, step / 3) * (r.Width - sw);
                var off = d * (0.6f + 1.4f * Hash.F(Seed + 6, i, step));
                var band = new RectF(sx, sy, sw, sh);
                ctx.Add(Quads.Solid(band.Offset(off, 0), red, 0.22f + 0.2f * s, 0, 1f));
                ctx.Add(Quads.Solid(band.Offset(-off, 0), cyan, 0.22f + 0.2f * s, 0, 1f));
                // Occasional hard white-ish core where channels overlap (kept dim).
                if (Hash.F(Seed + 7, i, step) < 0.15f)
                    ctx.Add(Quads.Solid(new RectF(sx, sy + sh * 0.4f, sw, MathF.Max(1, sh * 0.2f)), new Vector4(0.9f, 0.95f, 1f, 1), 0.18f, 0, 1f));
            }
        }
    }
}
