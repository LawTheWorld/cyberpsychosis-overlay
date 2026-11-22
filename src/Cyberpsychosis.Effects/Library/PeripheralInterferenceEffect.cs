using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>B8 — corrupted signal concentrated at the display edges, keeping the centre readable.</summary>
public sealed class PeripheralInterferenceEffect : EffectDefinition
{
    public const string Id = "peripheral";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "B8",
        Name = "Peripheral Interference",
        Description = "Noise and signal corruption that creeps in from the display edges while the centre stays readable.",
        Category = EffectCategory.DesktopInterference,
        ScreenWide = true,
        MinInstability = 5,
        Weight = 0.7,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.45),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(4, 1, 15),
            ParameterDescriptor.CooldownParam(18),
            ParameterDescriptor.OpacityParam(0.6),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Primary", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Secondary", "#29F3FF"),
            new() { Key = "edge", Label = "Edge depth", Min = 0.03, Max = 0.25, Default = 0.09, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How far the interference reaches inward." },
            new() { Key = "cell", Label = "Noise grain", Min = 2, Max = 12, Default = 5, Step = 1, Unit = "px", DisplayFormat = "0" },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance(SpawnContext ctx) : EffectInstance(ctx)
    {
        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.7;
        protected override double ReleaseSeconds => 1.0;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            // Edge depth breathes slowly with the envelope so the interference appears to creep in.
            var depth = ctx.Get("edge", 0.09) * MathF.Min(b.Width, b.Height) * (0.5f + 0.5f * (float)Envelope) * (0.6f + 0.6f * s);
            ctx.Add(Quads.EdgeNoise(b, ctx.Primary, ctx.Secondary, 0.5f + 0.4f * s, depth, ctx.Get("cell", 5) * ctx.Dpi,
                0.35f + 0.45f * s, ctx.ReducedMotion ? 1.5f : 9f, Seed, ctx.Time));
        }
    }
}
