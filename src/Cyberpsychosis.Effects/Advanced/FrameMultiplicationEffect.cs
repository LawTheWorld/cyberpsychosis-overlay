using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// The screen (or the chosen frame source) duplicates: copies of one source region stack in a chain — by default
/// each slightly down and right of the previous — then retract or snap back. Every copy shows the same source
/// rectangle (Color2), so with Live Screen the first copy sits exactly over the real pixels it shows and the rest
/// read as the screen itself repeating. Copy count, texture work and history are bounded.
/// </summary>
public sealed class FrameMultiplicationEffect : EffectDefinition
{
    public const string Id = "frame-multiplication";
    internal const int MaxCopies = 18;

    /// <summary>Direction choices (index = parameter value).</summary>
    public static readonly string[] Directions = ["Right", "Down", "Diagonal", "Left", "Up", "Random"];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id, Code = "X23", Name = "Frame Multiplication", Category = EffectCategory.ScreenDistortion,
        Description = "A region of the frame source — the live screen, your image or the procedural skyline — repeats in overlapping copies that grow into a chain and collapse.",
        ScreenWide = true, SupportsSoundReview = true,
        Parameters = [
            ParameterDescriptor.StrengthParam(), ParameterDescriptor.FrequencyParam(1),
            ParameterDescriptor.DurationParam(2.6, 0.8, 8), ParameterDescriptor.CooldownParam(8),
            ParameterDescriptor.OpacityParam(), ParameterDescriptor.SpeedParam() with { Label = "Duplication speed" },
            FrameSourceParameter.Descriptor,
            new() { Key = "copies", Label = "Copy count", Min = 2, Max = MaxCopies, Default = 9, Step = 1 },
            new() { Key = "direction", Label = "Direction", Kind = ParameterKind.Choice, Default = 2, Choices = Directions },
            new() { Key = "spacing", Label = "Copy spacing", Min = 0.04, Max = 1.1, Default = 0.26, DisplayScale = 100, Unit = "%",
                    Description = "Offset between copies as a share of the copy size. Below 100 % the copies overlap." },
            new() { Key = "scale", Label = "Scale per copy", Min = 0.78, Max = 1.06, Default = 0.97, DisplayScale = 100, Unit = "%" },
            new() { Key = "region", Label = "Source region size", Min = 0.08, Max = 0.34, Default = 0.19, DisplayScale = 100, Unit = "%" },
            new() { Key = "fade", Label = "Copy fade", Min = 0, Max = 0.12, Default = 0.03, DisplayScale = 100, Unit = "%", Advanced = true,
                    Description = "Opacity lost by each further copy." },
            new() { Key = "delay", Label = "Temporal delay", Min = 0, Max = 100, Default = 16, Step = 1, Unit = "ms",
                    Description = "Each copy shows the source this much later than the previous one (live capture uses the frame history)." },
            new() { Key = "rgb", Label = "RGB separation", Min = 0, Max = 8, Default = 1.5, Unit = "px" },
            new() { Key = "jitter", Label = "Jitter", Min = 0, Max = 18, Default = 2, Unit = "px", Description = "Randomised sideways displacement of each copy." },
            new() { Key = "recovery", Label = "Recovery style", Kind = ParameterKind.Choice, Choices = ["Retract", "Snap"] },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Cascade(ctx);

    /// <summary>Unit step for a direction choice; Random picks a seeded direction per copy.</summary>
    public static Vector2 DirectionVector(int direction, float seed, int copy) => direction switch
    {
        1 => Vector2.UnitY,
        2 => new Vector2(1, 0.65f), // slightly down and right (the original look)
        3 => -Vector2.UnitX,
        4 => -Vector2.UnitY,
        5 => RandomDirection(seed, copy),
        _ => Vector2.UnitX,
    };

    private static Vector2 RandomDirection(float seed, int copy)
    {
        var a = Frac(MathF.Sin(seed * 12.9898f + copy * 78.233f) * 43758.547f) * MathF.Tau;
        return new Vector2(MathF.Cos(a), MathF.Sin(a));
    }

    private static float Frac(float v) => v - MathF.Floor(v);

    /// <summary>
    /// Places up to <paramref name="rects"/>.Length copies and returns how many fit. Copy 0 is the source region;
    /// each further copy moves by <c>direction × size × spacing × collapse</c> and is scaled by <paramref name="scale"/>.
    /// Pure, bounded by <see cref="MaxCopies"/>: the tests pin diagonal, horizontal, vertical and count limits.
    /// </summary>
    public static int Layout(Span<Vector4> rects, RectF bounds, int direction, float region, int copies, float spacing, float scale,
                             float collapse, float seed)
    {
        var count = Math.Min(Math.Clamp(copies, 1, MaxCopies), rects.Length);
        var width = bounds.Width * region;
        var height = MathF.Min(bounds.Height * 0.38f, width * 0.625f);
        var main = DirectionVector(direction == 5 ? 2 : direction, seed, 0);
        var origin = new Vector2(bounds.CenterX, bounds.CenterY) - main * new Vector2(bounds.Width - width, bounds.Height - height) * 0.42f;
        var center = origin;
        var s = 1f;
        for (var i = 0; i < count; i++)
        {
            var size = new Vector2(width, height) * s;
            rects[i] = new Vector4(center - size / 2, size.X, size.Y);
            center += DirectionVector(direction, seed, i + 1) * size * spacing * collapse;
            s *= scale;
        }
        return count;
    }

    private sealed class Cascade(SpawnContext spawn) : EffectInstance(spawn)
    {
        public override bool IsLargeArea => true;
        private readonly Vector4[] _rects = new Vector4[MaxCopies]; // per instance, reused every frame (no per-frame allocation)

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
            var count = Math.Clamp((int)ctx.Get("copies"), 2, MaxCopies);
            var motion = !ctx.ReducedMotion;
            var visible = motion ? VisibleCopies(count, ctx.Strength) : Math.Min(count, 4);
            var collapse = motion ? Math.Clamp((1f - (float)Progress) * 4, 0, 1) : 1;
            if (ctx.Get("recovery") == 1) collapse = collapse > 0.22f ? 1 : 0;
            if (collapse == 0) visible = 1;
            var spacing = ctx.Get("spacing") * (0.55f + 0.45f * ctx.Strength);
            var placed = Layout(_rects, Surface.Bounds, (int)ctx.Get("direction"), ctx.Get("region"), visible, spacing, ctx.Get("scale"), collapse, Seed);
            var jitter = motion ? ctx.Get("jitter") * ctx.Dpi : 0;
            var fade = ctx.Get("fade");
            var source = _rects[0];
            var procedural = FrameSourceParameter.ForcesProcedural(ctx);
            var delayMs = motion ? ctx.Get("delay") : 0;
            for (var i = 0; i < placed; i++)
            {
                var time = motion ? Math.Max(0, ctx.Time - i * delayMs / 1000) : 0;
                var offset = i == 0 ? 0 : jitter * MathF.Sin(i * 13 + time * 19) * collapse;
                var r = _rects[i];
                var d = DirectionVector((int)ctx.Get("direction"), Seed, i);
                var corner = new Vector2(r.X, r.Y) + new Vector2(-d.Y, d.X) * offset;
                ctx.Add(new QuadInstance
                {
                    Rect = new Vector4(corner, r.Z, r.W),
                    Color = new Vector4(1, 1, 1, MathF.Max(0.2f, 0.88f - fade * i)),
                    Color2 = source, // every copy shows the same source rectangle
                    Params = new Vector4(ctx.Get("rgb") * ctx.Dpi, (float)ctx.Quality, i * delayMs, procedural ? 2 : 0),
                    Params2 = new Vector4((int)ShaderMode.FrameCopy, Seed, 0, time),
                });
            }
        }
    }
}
