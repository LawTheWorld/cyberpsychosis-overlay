using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X2 — Chromatic Shockwave. A pressure front races out from a point: a red ring leading, a cyan ring
/// trailing, a thin bright core between them, with the red/cyan separation (dispersion) widening as the
/// front expands. One or two weaker echo fronts follow, and small chromatic shards ride the wavefront.
/// Large-area: needs a flash token, fades in/out over at least 0.25 s and is opacity-capped.
/// </summary>
public sealed class ChromaticShockwaveEffect : EffectDefinition
{
    public const string Id = "chromatic-shockwave";
    private const int MaxShards = 28;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X2",
        Name = "Chromatic Shockwave",
        Description = "An expanding red/cyan pressure front with widening dispersion, echo fronts and chromatic shards riding the wave.",
        Category = EffectCategory.ScreenDistortion,
        ScreenWide = true,
        // Eligible by default (all effects are); official presets still choose their own set (LOW has no screen-wide effects).
        MinInstability = 20,
        Weight = 0.6,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1),
            ParameterDescriptor.DurationParam(1.6, 0.8, 4),
            ParameterDescriptor.CooldownParam(20),
            ParameterDescriptor.OpacityParam(0.7),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Leading edge", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Trailing edge", "#29F3FF"),
            new() { Key = "echoes", Label = "Echo fronts", Min = 0, Max = 2, Default = 1, Step = 1, DisplayFormat = "0", Description = "Weaker fronts following the main wave." },
            new() { Key = "dispersion", Label = "Dispersion", Min = 2, Max = 40, Default = 16, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Red/cyan separation at full radius (full strength)." },
            new() { Key = "shards", Label = "Shards", Min = 0, Max = MaxShards, Default = 14, Step = 1, DisplayFormat = "0", Description = "Chromatic fragments carried by the wavefront." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly float _ox, _oy, _maxR;
        private readonly float[] _angle = new float[MaxShards], _lag = new float[MaxShards], _size = new float[MaxShards];

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _ox = b.X + Random.RangeF(0.2, 0.8) * b.Width;
            _oy = b.Y + Random.RangeF(0.2, 0.8) * b.Height;
            // Reach the farthest corner so the front leaves the display before it fades.
            var dx = MathF.Max(_ox - b.X, b.Right - _ox);
            var dy = MathF.Max(_oy - b.Y, b.Bottom - _oy);
            _maxR = MathF.Sqrt(dx * dx + dy * dy);
            for (var i = 0; i < MaxShards; i++)
            {
                _angle[i] = Random.RangeF(0, MathF.Tau);
                _lag[i] = Random.RangeF(-0.04, 0.06);
                _size[i] = Random.RangeF(4, 14) * ctx.Surface.DpiScale;
            }
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.25;
        protected override double ReleaseSeconds => 0.5;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var echoes = Math.Clamp((int)ctx.Get("echoes", 1), 0, 2);
            var disp = ctx.Get("dispersion", 16) * dpi * (0.4f + 0.6f * s);
            var shards = Math.Clamp((int)(ctx.Get("shards", 14) * Math.Clamp(ctx.Quality, 0.5, 1)), 0, MaxShards);
            var rect = new RectF(_ox - _maxR, _oy - _maxR, _maxR * 2, _maxR * 2);
            var red = ctx.Primary;
            var cyan = ctx.Secondary;

            for (var e = 0; e <= echoes; e++)
            {
                var pe = p - e * 0.17f;
                if (pe <= 0) continue;
                var r = EaseOut(pe) * _maxR;
                var fade = (1 - pe) * (e == 0 ? 1f : 0.5f / e);
                var split = disp * (0.25f + 0.75f * pe);
                var thick = (10 + 22 * s) * dpi * (1 - 0.4f * pe);
                var a = 0.5f * fade * (0.5f + 0.5f * s);
                var noise = rm ? 0.1f : 0.3f;
                ctx.Add(Quads.Ring(rect, red, red, a, r + split, thick, noise, Seed + e * 3, t));
                ctx.Add(Quads.Ring(rect, cyan, cyan, a, MathF.Max(0, r - split), thick, noise, Seed + e * 3 + 1, t));
                ctx.Add(Quads.Ring(rect, White, cyan, a * 0.8f, r, MathF.Max(1, thick * 0.18f), 0.05f, Seed + e * 3 + 2, t, 0.8f));
                if (e == 0)
                {
                    // Rarefaction behind the front: a dim dark ring gives the wave depth (darkens, never brightens),
                    // then a train of thin ripples that lag and decay, so it reads as a pressure wave, not one circle.
                    ctx.Add(Quads.Ring(rect, Shadow, Shadow, 0.35f * fade, MathF.Max(0, r - thick * 1.4f - split), thick * 1.2f, 0.2f, Seed + 40, t, 0f));
                    var ripples = ctx.Quality > 0.7 ? 3 : 2;
                    for (var k = 1; k <= ripples; k++)
                    {
                        var rr = r - k * (thick * 1.1f + 14 * dpi);
                        if (rr <= 4 * dpi) break;
                        ctx.Add(Quads.Ring(rect, (k & 1) == 1 ? cyan : red, White, a * 0.55f / k, rr, MathF.Max(1, 2.2f * dpi), noise, Seed + 41 + k, t, 0.9f));
                    }
                }
            }

            // Origin flare: a small contracting ring that sells the "impact".
            if (p < 0.3f)
            {
                var q = p / 0.3f;
                var fr = (40 + 50 * s) * dpi;
                var frect = new RectF(_ox - fr * 1.5f, _oy - fr * 1.5f, fr * 3, fr * 3);
                ctx.Add(Quads.Ring(frect, White, red, 0.55f * (1 - q), fr * (1 - q * 0.8f), 6 * dpi, 0.2f, Seed + 9, t, 0.8f));
            }

            // Shards riding the main front, split into red/cyan copies along the radius.
            var r0 = EaseOut(p) * _maxR;
            for (var i = 0; i < shards; i++)
            {
                var ri = r0 * (1 + _lag[i]);
                if (ri < 8 * dpi) continue;
                var (sin, cos) = MathF.SinCos(_angle[i]);
                var cx = _ox + cos * ri;
                var cy = _oy + sin * ri;
                var sz = _size[i] * (0.6f + 0.6f * s);
                var w = sz * (1.5f + Hash.F(Seed + 20, i) * 2);
                var shard = new RectF(cx - w * 0.5f, cy - sz * 0.5f, w, sz);
                var sp = disp * 0.35f * p;
                ctx.Add(Quads.Solid(shard.Offset(cos * sp, sin * sp), red, 0.5f * (1 - p), 0, 1f));
                ctx.Add(Quads.Solid(shard.Offset(-cos * sp, -sin * sp), cyan, 0.5f * (1 - p), 0, 1f));
            }
        }
    }
}
