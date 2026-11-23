using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// C3 — ghost frames. Short-lived afterimage silhouettes of a window trail behind it as if the frame
/// were stuck several frames in the past. The trail updates at a stuttering rate and collapses back into
/// the real position. Outlines only — window contents are never copied.
/// </summary>
public sealed class GhostFramesEffect : EffectDefinition
{
    public const string Id = "ghost-frames";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "C3",
        Name = "Ghost Frames",
        Description = "Stuttering afterimage silhouettes of a window lag behind it and snap back, like frames stuck in a broken buffer.",
        Category = EffectCategory.WindowGlitches,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(3),
            ParameterDescriptor.DurationParam(0.9, 0.2, 3),
            ParameterDescriptor.CooldownParam(5),
            ParameterDescriptor.OpacityParam(0.75),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Ghost A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Ghost B", "#29F3FF"),
            new() { Key = "ghosts", Label = "Afterimages", Min = 1, Max = 8, Default = 4, Step = 1, DisplayFormat = "0", Description = "Number of trailing silhouettes at full strength." },
            new() { Key = "offset", Label = "Trail offset", Min = 4, Max = 120, Default = 34, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Distance between afterimages." },
            new() { Key = "stutter", Label = "Stutter", Min = 4, Max = 30, Default = 12, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "Update rate of the trail (lower = choppier)." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly Vector2 _dir;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _target = RegionTarget.Pick(ctx, Random, 0.2f, 0.55f);
            var a = Random.RangeF(0, MathF.Tau);
            // Mostly horizontal trails read best as desync.
            _dir = Vector2.Normalize(new Vector2(MathF.Cos(a), MathF.Sin(a) * 0.45f));
        }

        protected override double AttackSeconds => 0.02;
        protected override double ReleaseSeconds => 0.12;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * ctx.Get("stutter", 12));
            var ghosts = Math.Max(1, (int)MathF.Round(ctx.Get("ghosts", 4) * (0.4f + 0.6f * s) * (float)ctx.Temporal)); // afterimage samples follow temporal detail
            var spacing = ctx.Get("offset", 34) * dpi * (0.4f + 0.6f * s);
            // The trail extends, then retracts during the last 30 % ("catching up").
            var p = (float)Progress;
            var extend = p < 0.7f ? MathUtil.SmoothStep(0, 0.15, p) : 1 - (p - 0.7f) / 0.3f;
            var thick = MathF.Max(1, 1.5f * dpi);
            var titleH = MathF.Min(30 * dpi, r.Height * 0.2f);

            for (var g = ghosts; g >= 1; g--)
            {
                var jitter = new Vector2(Hash.S(Seed, g, step), Hash.S(Seed + 1, g, step)) * 4 * dpi;
                var o = _dir * spacing * g * (float)extend + jitter;
                var rr = r.Offset(o.X, o.Y);
                var fade = 1f - (g - 1f) / (ghosts + 1f);
                var color = (g & 1) == 0 ? ctx.Secondary : ctx.Primary;
                // Skip some ghosts on some steps for a dropped-frame stutter.
                if (Hash.F(Seed + 2, g, step) < 0.15f) continue;
                Shapes.DashedOutline(ctx, rr, thick, 26 * dpi, 0.15f + 0.25f * (1 - s), Seed + g * 3, step, color, 0.55f * fade, 0.9f);
                // Title-bar ghost strip.
                ctx.Add(Quads.Solid(new RectF(rr.X, rr.Y, rr.Width, titleH), color, 0.12f * fade, 0, 0.8f));
                Shapes.Brackets(ctx, rr.Inflate(3 * dpi, 3 * dpi), 18 * dpi, MathF.Max(1, 2 * dpi), color, 0.7f * fade, 0.9f);
            }
        }
    }
}
