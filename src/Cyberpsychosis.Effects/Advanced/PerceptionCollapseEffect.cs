using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X22 — Perception Collapse. Tunnel vision: dark slabs crush in from all four display edges in quantised
/// steps, their inner faces tearing with decoded blocks and red/cyan seams, until only a window of perception
/// survives around a reticle with a draining perception readout. Then the slabs release with an overshoot.
/// The slabs are dim (large-area cap) — the screen is darkened, never flashed.
/// </summary>
public sealed class PerceptionCollapseEffect : EffectDefinition
{
    public const string Id = "perception-collapse";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X22",
        Name = "Perception Collapse",
        Description = "Tunnel vision: dark slabs crush in from the display edges in steps, inner faces tearing, until only a small window of perception survives around a reticle; then they release.",
        Category = EffectCategory.CyberpsychosisEpisodes,
        ScreenWide = true,
        MinInstability = 40,
        Weight = 0.5,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.6),
            ParameterDescriptor.FrequencyParam(0.5),
            ParameterDescriptor.DurationParam(3.0, 1.5, 6),
            ParameterDescriptor.CooldownParam(30),
            ParameterDescriptor.OpacityParam(0.85),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Seam A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Seam B", "#29F3FF"),
            new() { Key = "survive", Label = "Surviving view", Min = 0.2, Max = 0.7, Default = 0.4, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Size of the window that remains at full collapse (smaller = more extreme)." },
            new() { Key = "steps", Label = "Crush steps", Min = 2, Max = 10, Default = 5, Step = 1, DisplayFormat = "0", Description = "Number of jolts the slabs take to close in." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly Vector2 _focus;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _focus = new Vector2(b.X + b.Width * Random.RangeF(0.4, 0.6), b.Y + b.Height * Random.RangeF(0.4, 0.6));
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.25;
        protected override double ReleaseSeconds => 0.4;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var step = rm ? 0 : (int)(t * 16);
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var steps = Math.Max(2, (int)ctx.Get("steps", 5));

            // Close in steps over 0..0.55, hold to 0.8, release with overshoot to 1.
            float close;
            if (p < 0.55f)
            {
                var q = p / 0.55f * steps;
                var whole = MathF.Floor(q);
                close = (whole + EaseOut(MathF.Min(1, (q - whole) * 4))) / steps; // fast jolt, then a pause
            }
            else if (p < 0.8f) close = 1;
            else
            {
                var k = (p - 0.8f) / 0.2f;
                close = 1 - EaseOut(k) + MathF.Sin(k * MathF.PI) * 0.05f;
            }
            close = Math.Clamp(close, 0, 1.05f) * (0.55f + 0.45f * s);

            var survive = ctx.Get("survive", 0.4f);
            var vw = b.Width * (1 - (1 - survive) * close);
            var vh = b.Height * (1 - (1 - survive) * close);
            var vx = MathUtil.Lerp(b.X, _focus.X - vw * 0.5f, close);
            var vy = MathUtil.Lerp(b.Y, _focus.Y - vh * 0.5f, close);
            vx = Math.Clamp(vx, b.X, b.Right - vw);
            vy = Math.Clamp(vy, b.Y, b.Bottom - vh);
            var view = new RectF(vx, vy, vw, vh);
            var jitter = !rm && p < 0.8f ? Hash.S(Seed, step) * 2 * dpi : 0;

            // Four slabs (dark; large quads are capped by the safety limit).
            var top = new RectF(b.X, b.Y, b.Width, MathF.Max(0, view.Y - b.Y + jitter));
            var bottom = new RectF(b.X, view.Bottom + jitter, b.Width, MathF.Max(0, b.Bottom - view.Bottom - jitter));
            var left = new RectF(b.X, view.Y, view.X - b.X, view.Height);
            var right = new RectF(view.Right, view.Y, b.Right - view.Right, view.Height);
            ctx.Add(Quads.Solid(top, Shadow, 0.85f));
            ctx.Add(Quads.Solid(bottom, Shadow, 0.85f));
            ctx.Add(Quads.Solid(left, Shadow, 0.85f));
            ctx.Add(Quads.Solid(right, Shadow, 0.85f));

            // Tearing inner faces: decoded blocks + slices on a strip along each inner edge, plus seams.
            var face = (10 + 22 * s) * dpi;
            if (close > 0.02f)
            {
                var a = 0.6f * MathF.Min(1, close * 3);
                var rowPx = MathF.Max(1, (3f - (float)ctx.Quality) * dpi);
                Face(ctx, new RectF(b.X, view.Y - face, b.Width, face), a, rowPx, 0, step);
                Face(ctx, new RectF(b.X, view.Bottom, b.Width, face), a, rowPx, 1, step);
                Face(ctx, new RectF(view.X - face, view.Y, face, view.Height), a, rowPx, 2, step);
                Face(ctx, new RectF(view.Right, view.Y, face, view.Height), a, rowPx, 3, step);
                var th = MathF.Max(1, 1.5f * dpi);
                ctx.Add(Quads.Solid(new RectF(view.X, view.Y - th, view.Width, th), fa, a, 0, 1f));
                ctx.Add(Quads.Solid(new RectF(view.X, view.Bottom, view.Width, th), fb, a, 0, 1f));
                ctx.Add(Quads.Solid(new RectF(view.X - th, view.Y, th, view.Height), fb, a, 0, 1f));
                ctx.Add(Quads.Solid(new RectF(view.Right, view.Y, th, view.Height), fa, a, 0, 1f));
                // Peripheral noise hugging the surviving view.
                ctx.Add(Quads.EdgeNoise(view, fa, fb, 0.5f * a, 18 * dpi, MathF.Max(1, 2 * dpi), 0.45f, rm ? 0 : 16, Seed + 5, t));
            }

            // Reticle + perception readout inside the view.
            var rr = (12 + 8 * s) * dpi;
            var c = new Vector2(view.CenterX, view.CenterY);
            var ringRect = new RectF(c.X - rr * 2, c.Y - rr * 2, rr * 4, rr * 4);
            ctx.Add(Quads.Ring(ringRect, White, fa, 0.55f * close, rr, 1.5f * dpi, 0.1f, Seed + 6, t, 0.8f));
            Brackets(ctx, ringRect.Inflate(rr, rr), 10 * dpi, MathF.Max(1, 1.5f * dpi), fa, 0.6f * close);
            var px = MathF.Max(1, MathF.Round(1.8f * dpi));
            var pct = (int)MathF.Round(100 - 100 * (1 - survive) * MathF.Min(1, close));
            var ty = view.Bottom - HudText.Height(px) - 10 * dpi;
            HudText.Draw(ctx, "PERCEPTION", view.X + 10 * dpi, ty, px, close > 0.9f ? fa : White, 0.75f * MathF.Min(1, close * 2), close > 0.9f ? 0.2f : 0, Seed + 7, step);
            HudText.DrawNumber(ctx, pct, 3, view.X + 10 * dpi + HudText.Width(11, px), ty, px, fa, 0.75f * MathF.Min(1, close * 2), 0, Seed + 8, step);
        }

        private void Face(EffectRenderContext ctx, in RectF r, float a, float rowPx, int k, int step)
        {
            if (r.Width <= 1 || r.Height <= 1) return;
            var rm = ctx.ReducedMotion;
            ctx.Add(Quads.CodecBlocks(r, ctx.Primary, ctx.Secondary, 0.45f * a, MathF.Max(3, 6 * ctx.Dpi), 0.4f, rm ? 0 : 10, 0.5f, Seed + 20 + k, ctx.Time, 0.3f));
            if (k < 2) ctx.Add(Quads.Slices(r, ctx.Primary, ctx.Secondary, 0.6f * a, rowPx, 0.35f, 18 * ctx.Dpi, rm ? 0 : 16, Seed + 30 + k, step));
        }
    }
}
