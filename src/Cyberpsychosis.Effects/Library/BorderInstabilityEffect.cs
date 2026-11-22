using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// A3 — window border instability. Aggressive local corruption crawls along a tracked window's edges:
/// jittering split-channel outlines, noise strips, corner brackets and blocks sliding along the frame.
/// </summary>
public sealed class BorderInstabilityEffect : EffectDefinition
{
    public const string Id = "border-instability";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "A3",
        Name = "Window Border Instability",
        Description = "Corruption crawls along a window's edges: split-channel outlines that jitter, noise strips and blocks sliding along the frame.",
        Category = EffectCategory.WindowGlitches,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(4),
            ParameterDescriptor.DurationParam(1.2, 0.3, 5),
            ParameterDescriptor.CooldownParam(4),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Edge colour", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Accent", "#29F3FF"),
            new() { Key = "width", Label = "Edge width", Min = 2, Max = 40, Default = 10, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Thickness of the corrupted band along the border." },
            new() { Key = "jitter", Label = "Jitter", Min = 0, Max = 20, Default = 5, Step = 1, Unit = "px", DisplayFormat = "0", Description = "How far the outline copies jump." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;

        public Instance(SpawnContext ctx) : base(ctx) => _target = RegionTarget.Pick(ctx, Random, 0.3f, 0.6f);

        protected override double AttackSeconds => 0.03;
        protected override double ReleaseSeconds => 0.15;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * 18);
            var w = ctx.Get("width", 10) * dpi * (0.4f + 0.6f * s);
            var j = ctx.Get("jitter", 5) * dpi * s;

            // Split-channel outline copies.
            var thick = MathF.Max(1, 1.5f * dpi);
            Shapes.DashedOutline(ctx, r.Offset(Hash.S(Seed, step) * j, Hash.S(Seed + 1, step) * j * 0.5f), thick, 40 * dpi, 0.25f, Seed, step, ctx.Primary, 0.8f, 1f);
            Shapes.DashedOutline(ctx, r.Offset(Hash.S(Seed + 2, step) * j, Hash.S(Seed + 3, step) * j * 0.5f), thick, 40 * dpi, 0.35f, Seed + 50, step, ctx.Secondary, 0.6f, 1f);

            // Noise strips hugging each edge (inside and outside the frame).
            var flicker = ctx.ReducedMotion ? 2f : 16f;
            var density = 0.25f + 0.5f * s;
            ctx.Add(Quads.NoiseBlocks(new RectF(r.X - w * 0.5f, r.Y - w * 0.5f, r.Width + w, w), ctx.Primary, ctx.Secondary, 0.75f, 3 * dpi, density, flicker, 0.3f, Seed + 1, ctx.Time));
            ctx.Add(Quads.NoiseBlocks(new RectF(r.X - w * 0.5f, r.Bottom - w * 0.5f, r.Width + w, w), ctx.Primary, ctx.Secondary, 0.75f, 3 * dpi, density, flicker, 0.3f, Seed + 2, ctx.Time));
            ctx.Add(Quads.NoiseBlocks(new RectF(r.X - w * 0.5f, r.Y + w * 0.5f, w, r.Height - w), ctx.Primary, ctx.Secondary, 0.75f, 3 * dpi, density, flicker, 0.3f, Seed + 3, ctx.Time));
            ctx.Add(Quads.NoiseBlocks(new RectF(r.Right - w * 0.5f, r.Y + w * 0.5f, w, r.Height - w), ctx.Primary, ctx.Secondary, 0.75f, 3 * dpi, density, flicker, 0.3f, Seed + 4, ctx.Time));

            Shapes.Brackets(ctx, r.Inflate(w, w), 28 * dpi, MathF.Max(1, 2.5f * dpi), ctx.Secondary, 0.85f, 0.9f);

            // Blocks sliding along the frame.
            var blocks = 2 + (int)(6 * s);
            var perimeter = 2 * (r.Width + r.Height);
            for (var i = 0; i < blocks; i++)
            {
                var t = (Hash.F(Seed + 5, i) + ctx.Time * (0.08f + 0.2f * Hash.F(Seed + 6, i))) % 1f;
                var d = t * perimeter;
                float x, y;
                if (d < r.Width) { x = r.X + d; y = r.Y; }
                else if (d < r.Width + r.Height) { x = r.Right; y = r.Y + d - r.Width; }
                else if (d < 2 * r.Width + r.Height) { x = r.Right - (d - r.Width - r.Height); y = r.Bottom; }
                else { x = r.X; y = r.Bottom - (d - 2 * r.Width - r.Height); }
                var bs = (10 + 22 * Hash.F(Seed + 7, i, step / 3)) * dpi;
                ctx.Add(Quads.CodecBlocks(new RectF(x - bs * 0.5f, y - bs * 0.35f, bs, bs * 0.7f), ctx.Primary, ctx.Secondary, 0.8f, 4 * dpi, 0.8f, 20, 0.3f, Seed + i, ctx.Time));
            }
        }
    }
}
