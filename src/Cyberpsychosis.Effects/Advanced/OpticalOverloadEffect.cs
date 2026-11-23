using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X14 — Optical Overload. A synthetic optic saturates around a point: anamorphic red/cyan streaks stretch out
/// horizontally, lens-ghost rings line up along the optical axis, aperture brackets close in steps, the sensor
/// core breaks into hot pixels and an exposure gauge climbs into the red, then the iris snaps shut. Luminance
/// is kept moderate: streaks are thin and additive, large rings are capped like every large element.
/// </summary>
public sealed class OpticalOverloadEffect : EffectDefinition
{
    public const string Id = "optical-overload";
    private const int MaxStreaks = 9, MaxGhosts = 8;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X14",
        Name = "Optical Overload",
        Description = "A synthetic optic saturates: anamorphic streaks stretch out, lens-ghost rings line up, aperture brackets close in steps and the exposure gauge climbs before the iris snaps shut.",
        Category = EffectCategory.ScreenDistortion,
        MinInstability = 20,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.6),
            ParameterDescriptor.FrequencyParam(1.0),
            ParameterDescriptor.DurationParam(1.8, 0.8, 4),
            ParameterDescriptor.CooldownParam(15),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Streak A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Streak B", "#29F3FF"),
            new() { Key = "streaks", Label = "Streaks", Min = 1, Max = MaxStreaks, Default = 5, Step = 1, DisplayFormat = "0", Description = "Anamorphic streak lines through the optic." },
            new() { Key = "ghosts", Label = "Lens ghosts", Min = 0, Max = MaxGhosts, Default = 5, Step = 1, DisplayFormat = "0", Description = "Rings strung along the optical axis." },
            new() { Key = "reach", Label = "Streak reach", Min = 0.2, Max = 1, Default = 0.6, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Streak length relative to the display width." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly Vector2 _c;
        private readonly Vector2 _axis;
        private readonly float[] _streakY = new float[MaxStreaks];
        private readonly float[] _ghostT = new float[MaxGhosts];

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _c = new Vector2(b.X + b.Width * Random.RangeF(0.25, 0.75), b.Y + b.Height * Random.RangeF(0.25, 0.75));
            _axis = new Vector2(b.CenterX, b.CenterY) - _c; // ghosts line up through the display centre
            for (var i = 0; i < MaxStreaks; i++) _streakY[i] = (i == 0 ? 0 : Random.RangeF(-1, 1)) * ctx.Surface.DpiScale;
            for (var i = 0; i < MaxGhosts; i++) _ghostT[i] = Random.RangeF(-0.6, 1.8);
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.05;
        protected override double ReleaseSeconds => 0.25;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var step = rm ? 0 : (int)(t * 20);
            var fa = ctx.Primary;
            var fb = ctx.Secondary;

            // Overload ramps up to 0.6, peaks (with jitter) to 0.78, then the iris snaps shut.
            var ramp = p < 0.6f ? 0.35f + 0.65f * EaseOut(p / 0.6f) : p < 0.78f ? 1 : 1 - EaseOut((p - 0.78f) / 0.22f);
            var peak = p is >= 0.6f and < 0.78f;
            var shake = peak && !rm ? Hash.S(Seed, step) * 2 * dpi : 0;
            var cx = _c.X + shake;
            var cy = _c.Y;

            // Anamorphic streaks: two half-streaks per line, bright at the centre.
            var streaks = Math.Max(1, (int)MathF.Round(ctx.Get("streaks", 5) * (float)Math.Clamp(ctx.Quality, 0.5, 1)));
            var reach = b.Width * ctx.Get("reach", 0.6f) * 0.5f * ramp * (0.6f + 0.4f * s);
            for (var i = 0; i < streaks && reach > 4; i++)
            {
                var spread = i == 0 ? 0 : (i + 1) / 2 * (i % 2 == 0 ? 1 : -1) * (5 + 4 * s) * dpi;
                var y = cy + spread + _streakY[i] * 4;
                var h = (i == 0 ? 5 + 8 * s : 2f + 3 * s) * dpi;
                var len = reach * (i == 0 ? 1 : 0.45f + 0.5f * Hash.F(Seed + 2, i));
                var a = (i == 0 ? 0.95f : 0.6f) * ramp;
                if (i == 0)
                {
                    // Soft glow around the main streak (wide, dim).
                    var gh = h * 5;
                    ctx.Add(Quads.Streak(new RectF(cx - len, y - gh * 0.5f, len, gh), fa, fb, 0.25f * ramp, Quads.StreakDir.Right, 0.995f, 6 * dpi, 0, Seed + 30, t));
                    ctx.Add(Quads.Streak(new RectF(cx, y - gh * 0.5f, len, gh), fb, fa, 0.25f * ramp, Quads.StreakDir.Left, 0.995f, 6 * dpi, 0, Seed + 31, t));
                }
                ctx.Add(Quads.Streak(new RectF(cx - len, y - h * 0.5f, len, h), fa, fb, a, Quads.StreakDir.Right, 0.995f, 3 * dpi, 0.15f, Seed + 3 + i, t));
                ctx.Add(Quads.Streak(new RectF(cx, y - h * 0.5f, len, h), fb, fa, a, Quads.StreakDir.Left, 0.995f, 3 * dpi, 0.15f, Seed + 13 + i, t));
            }

            // Lens ghosts along the axis through the display centre, alternating channel colours.
            var ghosts = (int)MathF.Round(ctx.Get("ghosts", 5) * (float)Math.Clamp(ctx.Quality, 0.4, 1));
            for (var i = 0; i < ghosts; i++)
            {
                var g = _c + _axis * _ghostT[i];
                var rr = (14 + 60 * Hash.F(Seed + 4, i)) * dpi * (0.6f + 0.6f * ramp);
                var ring = new RectF(g.X - rr * 1.3f, g.Y - rr * 1.3f, rr * 2.6f, rr * 2.6f);
                ctx.Add(Quads.Ring(ring, (i & 1) == 0 ? fa : fb, White, 0.35f * ramp, rr, (2 + 5 * Hash.F(Seed + 5, i)) * dpi, 0.15f, Seed + 20 + i, t, 0.9f));
                if (Hash.F(Seed + 6, i) < 0.4f)
                    ctx.Add(Quads.Solid(new RectF(g.X - rr * 0.35f, g.Y - rr * 0.35f, rr * 0.7f, rr * 0.7f), (i & 1) == 0 ? fb : fa, 0.12f * ramp, rr * 0.3f, 1f));
            }

            // Aperture brackets closing in quantised steps.
            var ap = (180 - 120 * MathF.Floor(ramp * 5) / 5) * dpi * (0.7f + 0.3f * s);
            var apRect = new RectF(cx - ap, cy - ap * 0.62f, ap * 2, ap * 1.24f);
            Brackets(ctx, apRect, 22 * dpi, MathF.Max(1, 2 * dpi), White, 0.55f * (0.3f + 0.7f * ramp));
            Brackets(ctx, apRect.Offset(3 * dpi, 0), 22 * dpi, MathF.Max(1, 1.5f * dpi), fa, 0.35f * ramp);

            // Sensor core: saturated hot-pixel cluster.
            var core = (18 + 34 * ramp) * dpi;
            ctx.Add(Quads.NoiseBlocks(new RectF(cx - core * 0.6f, cy - core * 0.35f, core * 1.2f, core * 0.7f), White, fa, 0.5f * ramp,
                                      MathF.Max(1, 1.5f * dpi), 0.2f + 0.3f * ramp, rm ? 0 : 24, 0.35f, Seed + 7, t, 0.8f));
            ctx.Add(Quads.Ring(new RectF(cx - core * 1.6f, cy - core * 1.6f, core * 3.2f, core * 3.2f), White, fb, 0.45f * ramp, core * 0.9f, 2.5f * dpi, 0.3f, Seed + 8, t, 0.9f));

            // Exposure gauge: 12 segments beside the optic, filling with the overload; top segments turn red.
            var gx = MathF.Min(cx + ap + 18 * dpi, b.Right - 30 * dpi);
            var segH = 6 * dpi;
            var lit = (int)MathF.Round(ramp * 12);
            for (var k = 0; k < 12; k++)
            {
                var y = cy + 6 * segH * 1.4f - k * segH * 1.4f;
                var on = k < lit;
                ctx.Add(Quads.Solid(new RectF(gx, y, 14 * dpi, segH), on ? (k >= 9 ? fa : fb) : White, on ? 0.75f : 0.12f, 0, 0.6f));
            }
            HudText.Draw(ctx, peak ? "OVERLOAD" : "EXPOSURE", gx - 2 * dpi, cy + 8 * segH * 1.4f, MathF.Max(1, MathF.Round(1.6f * dpi)), peak ? fa : White, 0.7f, peak ? 0.25f : 0, Seed + 9, step);
        }
    }
}
