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
        }
    }
}
