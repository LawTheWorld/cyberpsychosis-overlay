using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X20 — Frame Dislocation. A window's frame comes apart: its four edges and corner pieces slide out of joint
/// independently in stepped jolts, the title band slips sideways, and the interior splits into vertical columns
/// displaced up and down (vertical tearing, unlike the horizontal effects), each leaving a dark gap. Everything
/// snaps back into register at the end. Uses only the window's bounds.
/// </summary>
public sealed class FrameDislocationEffect : EffectDefinition
{
    public const string Id = "frame-dislocation";
    private const int MaxColumns = 24;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X20",
        Name = "Frame Dislocation",
        Description = "A window's frame comes apart: edges and corners slide out of joint in jolts, the title band slips and the interior splits into vertically displaced columns before snapping back.",
        Category = EffectCategory.WindowGlitches,
        UsesFrameSource = true,
        MinInstability = 10,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(2.5),
            ParameterDescriptor.DurationParam(1.3, 0.4, 4),
            ParameterDescriptor.CooldownParam(6),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Edge A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Edge B", "#29F3FF"),
            new() { Key = "columns", Label = "Columns", Min = 4, Max = MaxColumns, Default = 12, Step = 1, DisplayFormat = "0", Description = "Vertical columns the interior splits into (scaled by render detail)." },
            new() { Key = "dislocation", Label = "Dislocation", Min = 4, Max = 120, Default = 36, Step = 1, Unit = "px", DisplayFormat = "0", Description = "How far pieces move at full strength." },
            new() { Key = "jolt", Label = "Jolt rate", Min = 4, Max = 30, Default = 12, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "How often the pieces jump to new positions." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _target = RegionTarget.Pick(ctx, Random, 0.3f, 0.7f);
            _large = IsLarge(_target.Initial, ctx.Surface);
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.01;
        protected override double ReleaseSeconds => 0.1;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var step = rm ? 0 : (int)(t * ctx.Get("jolt", 12));
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var disp = ctx.Get("dislocation", 36) * dpi * (0.3f + 0.7f * s);
            // Out of joint quickly, held with jolts, snaps back over the last 15 %.
            var amount = p < 0.1f ? EaseOut(p / 0.1f) : p < 0.85f ? 1 : 1 - EaseIn((p - 0.85f) / 0.15f);
            var thick = MathF.Max(2, 3 * dpi);

            // Interior: vertical columns displaced up/down with a dark gap at home.
            var cols = Math.Clamp((int)MathF.Round(ctx.Get("columns", 12) * (float)Math.Clamp(ctx.Quality, 0.4, 1)), 3, MaxColumns);
            var cw = r.Width / cols;
            var inner = r.Inflate(-thick, -thick);
            for (var i = 0; i < cols; i++)
            {
                if (Hash.F(Seed + 1, i, step / 2) > 0.35f + 0.45f * s) continue;
                var dy = Hash.S(Seed + 2, i, step) * disp * amount * (0.4f + 0.6f * Hash.F(Seed + 3, i));
                if (MathF.Abs(dy) < dpi) continue;
                var segH = inner.Height * (0.25f + 0.6f * Hash.F(Seed + 4, i, step / 3));
                var segY = inner.Y + Hash.F(Seed + 5, i, step / 3) * (inner.Height - segH);
                var home = new RectF(inner.X + i * cw, segY, cw - dpi, segH);
                var moved = home.Offset(0, dy);
                ctx.Add(Quads.Solid(home, Shadow, 0.5f * amount));
                // With a custom image or live screen, the displaced column carries the content of its home position.
                if (FrameSourceParameter.ShowsSourceContent(ctx))
                    ctx.Add(FrameSourceParameter.Copy(moved, home, 0.85f * amount, MathF.Abs(dy) * 0.05f, t, Seed + 50 + i, FrameSourceParameter.ShaderFlag(ctx)));
                ctx.Add(Quads.CodecBlocks(moved, fb, fa, 0.28f * amount, MathF.Max(3, 5 * dpi), 0.45f, rm ? 0 : 12, 0.3f, Seed + 10 + i, t, 0.4f));
                var split = MathF.Abs(dy) * 0.08f + dpi;
                ctx.Add(Quads.Solid(new RectF(moved.X - split, moved.Y, MathF.Max(1, dpi), moved.Height), fa, 0.6f * amount, 0, 1f));
                ctx.Add(Quads.Solid(new RectF(moved.Right + split, moved.Y, MathF.Max(1, dpi), moved.Height), fb, 0.6f * amount, 0, 1f));
                ctx.Add(Quads.Solid(new RectF(moved.X, dy > 0 ? moved.Y : moved.Bottom - dpi, moved.Width, MathF.Max(1, dpi)), White, 0.55f * amount, 0, 1f));
            }

            // Title band slips sideways.
            var titleH = MathF.Min(MathF.Max(18 * dpi, r.Height * 0.06f), 40 * dpi);
            var tdx = Hash.S(Seed + 20, step / 2) * disp * 1.3f * amount;
            var title = new RectF(r.X, r.Y, r.Width, titleH);
            ctx.Add(Quads.Solid(title, Shadow, 0.4f * amount));
            ctx.Add(Quads.Slices(title.Offset(tdx, 0), fa, fb, 0.55f * amount, MathF.Max(1, 2 * dpi), 0.45f, 8 * dpi, 0, Seed + 21, step / 2));

            // Edges: each slides along and away from the frame on its own.
            EdgePiece(ctx, new RectF(r.X, r.Y, r.Width, thick), 0, disp * amount, step, fa, fb);
            EdgePiece(ctx, new RectF(r.X, r.Bottom - thick, r.Width, thick), 1, disp * amount, step, fa, fb);
            EdgePiece(ctx, new RectF(r.X, r.Y, thick, r.Height), 2, disp * amount, step, fa, fb);
            EdgePiece(ctx, new RectF(r.Right - thick, r.Y, thick, r.Height), 3, disp * amount, step, fa, fb);

            // Corner pieces jolt diagonally.
            var cl = MathF.Min(30 * dpi, MathF.Min(r.Width, r.Height) * 0.2f);
            for (var k = 0; k < 4; k++)
            {
                var cx = (k & 1) == 0 ? r.X : r.Right - cl;
                var cy = k < 2 ? r.Y : r.Bottom - cl;
                var o = disp * amount * 0.6f;
                var corner = new RectF(cx + Hash.S(Seed + 30, k, step) * o, cy + Hash.S(Seed + 31, k, step) * o, cl, cl);
                Brackets(ctx, corner, cl, thick, White, 0.7f * (0.3f + 0.7f * amount));
            }

            // Re-registration flash as everything snaps back.
            if (p > 0.85f)
            {
                var k = (p - 0.85f) / 0.15f;
                ctx.Add(Quads.Frame(r, White, 0.6f * k * (1 - k) * 4, MathF.Max(1, 1.5f * dpi), 0, 0, 0, Seed + 40, t, 0.8f));
            }
        }

        private void EdgePiece(EffectRenderContext ctx, RectF edge, int k, float d, int step, Vector4 fa, Vector4 fb)
        {
            var horizontal = k < 2;
            var along = Hash.S(Seed + 50, k, step) * d;
            var away = (k is 0 or 2 ? -1 : 1) * Hash.F(Seed + 51, k, step) * d * 0.6f;
            var moved = horizontal ? edge.Offset(along, away) : edge.Offset(away, along);
            var dpi = ctx.Dpi;
            ctx.Add(Quads.Solid(moved.Offset(horizontal ? 2 * dpi : 0, horizontal ? 0 : 2 * dpi), fa, 0.55f, 0, 1f));
            ctx.Add(Quads.Solid(moved.Offset(horizontal ? -2 * dpi : 0, horizontal ? 0 : -2 * dpi), fb, 0.55f, 0, 1f));
            ctx.Add(Quads.Solid(moved, White, 0.5f, 0, 0.8f));
        }
    }
}
