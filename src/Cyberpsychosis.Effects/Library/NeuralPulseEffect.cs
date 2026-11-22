using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>B5 — a subtle red pulse that sweeps across a display or expands as a ring. Never a flash.</summary>
public sealed class NeuralPulseEffect : EffectDefinition
{
    public const string Id = "neural-pulse";
    private static readonly string[] Styles = ["Sweep", "Ring", "Random"];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "B5",
        Name = "Red Neural Pulse",
        Description = "A soft red wave that travels across the display or expands from a point. Low contrast by design.",
        Category = EffectCategory.NeuralHallucinations,
        ScreenWide = true,
        MinInstability = 10,
        Weight = 0.6,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.45),
            ParameterDescriptor.FrequencyParam(1.2),
            ParameterDescriptor.DurationParam(3.5, 1.5, 10),
            ParameterDescriptor.CooldownParam(25),
            ParameterDescriptor.OpacityParam(0.5),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Pulse", "#FF1E3C"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Core", "#7A0018"),
            new() { Key = "style", Label = "Style", Kind = ParameterKind.Choice, Choices = Styles, Default = 2, Step = 1 },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly bool _ring;
        private readonly bool _reverse;
        private readonly float _px, _py;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var style = (int)ctx.Config.Get("style", 2);
            _ring = style == 1 || (style == 2 && Random.Chance(0.45));
            _reverse = Random.Chance(0.5);
            var b = ctx.Surface.Bounds;
            _px = b.X + Random.RangeF(0.15, 0.85) * b.Width;
            _py = b.Y + Random.RangeF(0.15, 0.85) * b.Height;
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.6;
        protected override double ReleaseSeconds => 0.9;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            // Progress is driven by animation time so the speed control applies.
            var p = (float)Math.Clamp(ctx.Time / Math.Max(0.1, Duration), 0, 1.2);
            if (_ring)
            {
                var maxR = MathF.Sqrt(b.Width * b.Width + b.Height * b.Height);
                var radius = p * maxR * 0.9f;
                var thick = (50 + 110 * s) * ctx.Dpi;
                var r = new RectF(_px - maxR, _py - maxR, maxR * 2, maxR * 2);
                ctx.Add(Quads.Ring(r, ctx.Primary, ctx.Secondary, 0.22f + 0.3f * s, radius, thick, 0.35f, Seed, ctx.Time));
            }
            else
            {
                var c = -0.2f + 1.4f * p;
                if (_reverse) c = 1f - c;
                var hw = 0.06f + 0.08f * s;
                ctx.Add(Quads.SoftBand(b, ctx.Primary, ctx.Secondary, 0.22f + 0.3f * s, c, hw, true, 0.35f, Seed, ctx.Time));
                var trail = _reverse ? c + hw * 2.2f : c - hw * 2.2f;
                ctx.Add(Quads.SoftBand(b, ctx.Secondary, ctx.Secondary, 0.12f + 0.12f * s, trail, hw * 0.6f, true, 0.5f, Seed + 1, ctx.Time));
            }
        }
    }
}
