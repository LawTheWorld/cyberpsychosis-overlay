using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Advanced;

public sealed class FrameMultiplicationEffect : EffectDefinition
{
    public const string Id = "frame-multiplication";
    internal const int MaxCopies = 18;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id, Code = "X23", Name = "Frame Multiplication", Category = EffectCategory.ScreenDistortion,
        Description = "A generated skyline repeats in overlapping snapshots that grow into a chain and collapse.",
        ScreenWide = true, DefaultEnabled = false, SupportsSoundReview = true,
        Parameters = [
            ParameterDescriptor.StrengthParam(), ParameterDescriptor.FrequencyParam(1),
            ParameterDescriptor.DurationParam(2.6, 0.8, 8), ParameterDescriptor.CooldownParam(8),
            ParameterDescriptor.OpacityParam(), ParameterDescriptor.SpeedParam() with { Label = "Duplication speed" },
            new() { Key = "copies", Label = "Copy count", Min = 2, Max = MaxCopies, Default = 9, Step = 1 },
            new() { Key = "direction", Label = "Direction", Kind = ParameterKind.Choice, Default = 2, Choices = ["Right", "Down", "Diagonal", "Left", "Up"] },
            new() { Key = "spacing", Label = "Copy spacing", Min = 0.04, Max = 1.1, Default = 0.26, DisplayScale = 100, Unit = "%" },
            new() { Key = "scale", Label = "Scale per copy", Min = 0.78, Max = 1.06, Default = 0.97, DisplayScale = 100, Unit = "%" },
            new() { Key = "region", Label = "Source region size", Min = 0.08, Max = 0.34, Default = 0.19, DisplayScale = 100, Unit = "%" },
            new() { Key = "delay", Label = "Temporal delay", Min = 0, Max = 100, Default = 16, Step = 1, Unit = "ms" },
            new() { Key = "rgb", Label = "RGB separation", Min = 0, Max = 8, Default = 1.5, Unit = "px" },
            new() { Key = "jitter", Label = "Jitter", Min = 0, Max = 18, Default = 2, Unit = "px" },
            new() { Key = "recovery", Label = "Recovery style", Kind = ParameterKind.Choice, Choices = ["Retract", "Snap"] },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Cascade(ctx);

    private sealed class Cascade(SpawnContext spawn) : EffectInstance(spawn)
    {
        public override bool IsLargeArea => true;

        private int VisibleCopies(int limit, double strength) => Math.Min(limit, 1 + (int)(LocalTime * (8 + 18 * strength)));

        public override bool ReachedSoundMoment(SoundMoment moment, ResolvedEffectConfig cfg, double strength)
        {
            var limit = Math.Clamp((int)cfg.Get("copies"), 2, MaxCopies);
            return moment switch
            {
                SoundMoment.Escalation => VisibleCopies(limit, strength) >= 2,
                SoundMoment.Peak => VisibleCopies(limit, strength) == limit,
                _ => base.ReachedSoundMoment(moment, cfg, strength),
            };
        }

        public override void Render(EffectRenderContext ctx)
        {
            var b = Surface.Bounds;
            var direction = (int)ctx.Get("direction") switch
            {
                1 => Vector2.UnitY, 2 => new Vector2(1, 0.65f), 3 => -Vector2.UnitX,
                4 => -Vector2.UnitY, _ => Vector2.UnitX,
            };
            var width = b.Width * ctx.Get("region");
            var height = MathF.Min(b.Height * 0.38f, width * 0.625f);
            var origin = new Vector2(b.CenterX, b.CenterY) -
                direction * new Vector2(b.Width - width, b.Height - height) * 0.42f;
            var count = Math.Clamp((int)ctx.Get("copies"), 2, MaxCopies);
            var motion = !ctx.ReducedMotion;
            var visible = motion ? VisibleCopies(count, ctx.Strength) : Math.Min(count, 4);
            var collapse = motion ? Math.Clamp((1f - (float)Progress) * 4, 0, 1) : 1;
            if (ctx.Get("recovery") == 1) collapse = collapse > 0.22f ? 1 : 0;
            var spacing = ctx.Get("spacing") * (0.55f + 0.45f * ctx.Strength);
            var jitter = motion ? ctx.Get("jitter") * ctx.Dpi : 0;
            var scale = 1f;
            var center = origin;
            for (var i = 0; i < visible; i++)
            {
                var time = motion ? Math.Max(0, ctx.Time - i * ctx.Get("delay") / 1000) : 0;
                var offset = i == 0 ? 0 : jitter * MathF.Sin(i * 13 + time * 19) * collapse;
                var size = new Vector2(width, height) * scale;
                var corner = center - size / 2 + new Vector2(-direction.Y, direction.X) * offset;
                ctx.Add(new QuadInstance
                {
                    Rect = new Vector4(corner, size.X, size.Y),
                    Color = new Vector4(1, 1, 1, 0.88f),
                    Params = new Vector4(ctx.Get("rgb") * ctx.Dpi, (float)ctx.Quality, 0, 0),
                    Params2 = new Vector4((int)ShaderMode.SyntheticFrame, Seed, 0, time),
                });
                center += direction * size * spacing * collapse;
                scale *= ctx.Get("scale");
                if (collapse == 0) break;
            }
        }
    }
}
