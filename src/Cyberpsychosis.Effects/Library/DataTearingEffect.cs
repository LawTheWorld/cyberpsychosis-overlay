using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using System.Numerics;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// A4 (overlay mode) — synthetic horizontal data tearing: thin displaced strips with red/cyan channel
/// copies inside a horizontal band. Uses synthetic elements only; no screen content is sampled.
/// </summary>
public sealed class DataTearingEffect : EffectDefinition
{
    public const string Id = "data-tearing";
    private static readonly Vector4 Shadow = new(0.02f, 0.02f, 0.035f, 1);

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "A4",
        Name = "Horizontal Data Tearing",
        Description = "Thin horizontal strips that appear displaced, with separated red and cyan channels. Synthetic overlay version (no screen capture).",
        Category = EffectCategory.ScreenDistortion,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(4),
            ParameterDescriptor.DurationParam(0.6, 0.15, 3),
            ParameterDescriptor.CooldownParam(4),
            ParameterDescriptor.OpacityParam(0.75),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Channel A", "#29F3FF"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Channel B", "#FF2A4D"),
            new() { Key = "strips", Label = "Strips", Min = 2, Max = 16, Default = 6, Step = 1, DisplayFormat = "0", Description = "Number of torn strips." },
            new() { Key = "displacement", Label = "Displacement", Min = 4, Max = 120, Default = 36, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Maximum horizontal offset of a strip at full strength." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly float _bandY, _bandH;
        private readonly int _strips;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _bandH = Random.RangeF(50, 220) * ctx.Surface.DpiScale;
            _bandY = b.Y + Random.RangeF(0.05, 0.95) * (b.Height - _bandH);
            _strips = (int)Math.Round(ctx.Config.Get("strips", 6) * Math.Clamp(ctx.Quality, 0.5, 1));
        }

        protected override double AttackSeconds => 0.03;
        protected override double ReleaseSeconds => 0.12;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var disp = ctx.Get("displacement", 36) * ctx.Dpi * (0.3f + 0.7f * s);
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * 15);
            for (var i = 0; i < _strips; i++)
            {
                var h = (2 + 12 * Hash.F(Seed, i, step / 3)) * ctx.Dpi;
                var y = _bandY + Hash.F(Seed + 1, i, step / 2) * (_bandH - h);
                var w = (0.12f + 0.5f * Hash.F(Seed + 2, i, step / 4)) * b.Width;
                var x = b.X + Hash.F(Seed + 3, i, step / 4) * (b.Width - w);
                var off = Hash.S(Seed + 4, i, step) * disp;
                var strip = new RectF(x + off, y, w, h);
                ctx.Add(Quads.Solid(strip, Shadow, 0.45f));
                ctx.Add(Quads.Solid(strip.Offset(disp * 0.12f, 0), ctx.Secondary, 0.38f, 0, 1f));
                ctx.Add(Quads.Solid(strip.Offset(-disp * 0.12f, 0), ctx.Primary, 0.38f, 0, 1f));
                if (Hash.F(Seed + 5, i) < 0.5f)
                    ctx.Add(Quads.NoiseBlocks(strip, ctx.Primary, ctx.Secondary, 0.8f, 3 * ctx.Dpi, 0.3f + 0.3f * s, ctx.ReducedMotion ? 2 : 14, 0.5f, Seed + i, ctx.Time));
            }
        }
    }
}
