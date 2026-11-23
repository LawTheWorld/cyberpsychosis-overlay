using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X16 — Reality Shatter. A large region cracks like glass from an impact point, then breaks: fragments fly
/// outward (nearest first) leaving dark vacancies, hang jittering with chromatic edges, and implode back into
/// place with an overshoot as the cracks heal. Fragments are drawn panels; nothing on screen is moved.
/// </summary>
public sealed class RealityShatterEffect : EffectDefinition
{
    public const string Id = "reality-shatter";
    private const int MaxFragments = 28;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X16",
        Name = "Reality Shatter",
        Description = "A large region cracks like glass, then breaks apart: fragments fly outward leaving dark vacancies, hang with chromatic edges and implode back into place.",
        Category = EffectCategory.ScreenDistortion,
        MinInstability = 35,
        Weight = 0.6,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.6),
            ParameterDescriptor.FrequencyParam(0.6),
            ParameterDescriptor.DurationParam(2.4, 1.2, 5),
            ParameterDescriptor.CooldownParam(25),
            ParameterDescriptor.OpacityParam(0.85),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Edge A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Edge B / glass", "#29F3FF"),
            new() { Key = "size", Label = "Region size", Min = 0.35, Max = 0.95, Default = 0.65, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Width of the shattering region relative to the display." },
            new() { Key = "fragments", Label = "Fragments", Min = 6, Max = MaxFragments, Default = 16, Step = 1, DisplayFormat = "0", Description = "Number of flying fragments (scaled by render detail)." },
            new() { Key = "throw", Label = "Throw distance", Min = 10, Max = 260, Default = 90, Step = 5, Unit = "px", DisplayFormat = "0", Description = "How far fragments fly at full strength." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _region;
        private readonly Vector2 _impact;
        private readonly RectF[] _frag = new RectF[MaxFragments];
        private readonly Vector2[] _dir = new Vector2[MaxFragments];
        private readonly float[] _delay = new float[MaxFragments];
        private readonly int _count;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var w = b.Width * (float)ctx.Config.Get("size", 0.65) * Random.RangeF(0.9, 1.05);
            var h = MathF.Min(w * Random.RangeF(0.5, 0.7), b.Height * 0.9f);
            _region = PlaceInside(b, w, h, Random.RangeF(0.1, 0.9), Random.RangeF(0.1, 0.9));
            _impact = new Vector2(_region.X + Random.RangeF(0.3, 0.7) * _region.Width, _region.Y + Random.RangeF(0.3, 0.7) * _region.Height);
            _count = Math.Clamp((int)Math.Round(ctx.Config.Get("fragments", 16) * Math.Clamp(ctx.Quality, 0.4, 1)), 4, MaxFragments);
            var maxD = 1f;
            for (var i = 0; i < _count; i++)
            {
                var fw = _region.Width * Random.RangeF(0.07, 0.2);
                var fh = _region.Height * Random.RangeF(0.08, 0.24);
                _frag[i] = PlaceInside(_region, fw, fh, Random.RangeF(0, 1), Random.RangeF(0, 1));
                var c = new Vector2(_frag[i].CenterX, _frag[i].CenterY);
                var d = c - _impact;
                var len = d.Length();
                _dir[i] = len > 1 ? d / len : new Vector2(1, 0);
                _delay[i] = len;
                maxD = MathF.Max(maxD, len);
            }
            for (var i = 0; i < _count; i++) _delay[i] = _delay[i] / maxD * 0.12f;
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.02;
        protected override double ReleaseSeconds => 0.3;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var step = rm ? 0 : (int)(t * 20);
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var throwPx = ctx.Get("throw", 90) * dpi * (0.35f + 0.65f * s);
            var cellPx = _region.Width / 6f;

            // Glass cracks: snap open in the first 10 %, heal during the implosion.
            var crackReveal = EaseOut(p / 0.1f) * 1.25f;
            var heal = 1 - Math.Clamp((p - 0.8f) / 0.2f, 0, 1);
            ctx.Add(Quads.Shards(_region, White, fb, 0.75f * heal, cellPx, (1.2f + 1.6f * s) * dpi, crackReveal, 0.18f * s, Seed, 0.7f));
            if (ctx.Quality > 0.55)
                ctx.Add(Quads.Shards(_region, fb, fb, 0.45f * heal, cellPx / 2.2f, 0.9f * dpi, crackReveal * 0.95f, 0, Seed + 41, 0.9f));

            // Impact shock ring.
            if (p < 0.3f)
            {
                var k = p / 0.3f;
                var rr = (16 + 140 * EaseOut(k)) * dpi;
                var ring = new RectF(_impact.X - rr * 1.3f, _impact.Y - rr * 1.3f, rr * 2.6f, rr * 2.6f);
                ctx.Add(Quads.Ring(ring, White, fa, 0.6f * (1 - k), rr, (3 + 6 * (1 - k)) * dpi, 0.25f, Seed + 2, t, 0.8f));
            }

            for (var i = 0; i < _count; i++)
            {
                // 0.1–0.45 fly out (staggered), 0.45–0.72 hang, 0.72–1 implode with overshoot.
                float off;
                if (p < 0.1f + _delay[i]) off = 0;
                else if (p < 0.45f) off = EaseOut((p - 0.1f - _delay[i]) / (0.35f - _delay[i]));
                else if (p < 0.72f) off = 1;
                else
                {
                    var k = (p - 0.72f) / 0.28f;
                    off = 1 - EaseIn(k) - MathF.Sin(Math.Clamp((k - 0.75f) / 0.25f, 0, 1) * MathF.PI) * 0.08f;
                }
                if (off <= 0.001f && p < 0.5f) continue;
                var home = _frag[i];
                var dist = throwPx * (0.6f + 0.4f * Hash.F(Seed + 5, i));
                var dx = _dir[i].X * dist * off;
                var dy = _dir[i].Y * dist * off;
                if (off >= 0.999f && !rm)
                {
                    dx += Hash.S(Seed + 6, i, step) * 3 * dpi;
                    dy += Hash.S(Seed + 7, i, step) * 3 * dpi;
                }
                var scale = 1 + 0.08f * off * Hash.S(Seed + 8, i);
                var fw = home.Width * scale;
                var fh = home.Height * scale;
                var frag = new RectF(home.CenterX + dx - fw * 0.5f, home.CenterY + dy - fh * 0.5f, fw, fh);
                var o = Math.Clamp(off, 0, 1);

                // Vacancy left behind, then the flying panel: decoded-texture face, chromatic edge split, white rim.
                ctx.Add(Quads.Solid(home, Shadow, 0.55f * o, 1.5f * dpi));
                ctx.Add(Quads.CodecBlocks(frag, fb, fa, 0.32f * (0.5f + 0.5f * o), MathF.Max(4, 7 * dpi), 0.55f, rm ? 0 : 10, 0.4f, Seed + 20 + i, t, 0.4f));
                var split = (1.5f + 5 * s) * dpi * o;
                if (split > 0.5f)
                {
                    ctx.Add(Quads.Frame(frag.Offset(split, 0), fa, 0.55f, MathF.Max(1, 1.5f * dpi), 0, 0, 0, Seed + 30 + i, t, 1f));
                    ctx.Add(Quads.Frame(frag.Offset(-split, 0), fb, 0.55f, MathF.Max(1, 1.5f * dpi), 0, 0, 0, Seed + 31 + i, t, 1f));
                }
                ctx.Add(Quads.Frame(frag, White, 0.55f, MathF.Max(1, 1.2f * dpi), 0, 0, 0, Seed + 32 + i, t, 0.7f));
                // Motion streak behind fast-moving fragments.
                if (p > 0.1f && p < 0.45f && MathF.Abs(_dir[i].X) > 0.5f)
                {
                    var len = MathF.Abs(dx) * 0.8f;
                    var sr = _dir[i].X > 0 ? new RectF(frag.X - len, frag.Y, len, frag.Height) : new RectF(frag.Right, frag.Y, len, frag.Height);
                    ctx.Add(Quads.Streak(sr, fa, fb, 0.35f, _dir[i].X > 0 ? Quads.StreakDir.Right : Quads.StreakDir.Left, 0.98f, 3 * dpi, 0.3f, Seed + 40 + i, t));
                }
            }
        }
    }
}
