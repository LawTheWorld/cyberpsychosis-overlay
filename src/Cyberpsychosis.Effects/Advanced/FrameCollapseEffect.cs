using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X4 — Frame Collapse. A region splits into a grid of tile frames that fold (first horizontally, then
/// vertically) and get pulled into a focal point in a distance-staggered wave, leaving dark vacancies.
/// They hold as jittering chips around a reticle, then unfold back outward-in with a slight overshoot.
/// Tiles are outlines we draw; the screen underneath is never moved.
/// </summary>
public sealed class FrameCollapseEffect : EffectDefinition
{
    public const string Id = "frame-collapse";
    private const int MaxCols = 10, MaxRows = 7, MaxTiles = MaxCols * MaxRows;
    private const float Stagger = 0.35f;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X4",
        Name = "Frame Collapse",
        Description = "A region breaks into tile frames that fold and get sucked into a focal point in a staggered wave, hold as chips, then unfold back into place.",
        Category = EffectCategory.ScreenDistortion,
        MinInstability = 25,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(1.2),
            ParameterDescriptor.DurationParam(2.2, 1, 5),
            ParameterDescriptor.CooldownParam(14),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Fringe A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Fringe B", "#29F3FF"),
            new() { Key = "tiles", Label = "Tiles across", Min = 4, Max = MaxCols, Default = 6, Step = 1, DisplayFormat = "0", Description = "Number of tile columns (rows follow the region's shape)." },
            new() { Key = "size", Label = "Region size", Min = 0.2, Max = 0.7, Default = 0.42, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Width of the collapsing region relative to the display." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _region;
        private readonly Vector2 _focus;
        private readonly int _cols, _rows;
        private readonly float[] _dist = new float[MaxTiles];
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var w = b.Width * (float)ctx.Config.Get("size", 0.42) * Random.RangeF(0.85, 1.15);
            var h = MathF.Min(w * Random.RangeF(0.5, 0.8), b.Height * 0.8f);
            _region = PlaceInside(b, w, h, Random.RangeF(0.05, 0.95), Random.RangeF(0.05, 0.95));
            _large = IsLarge(_region, ctx.Surface);
            _cols = Math.Clamp((int)ctx.Config.Get("tiles", 6), 4, MaxCols);
            _rows = Math.Clamp((int)MathF.Round(_cols * _region.Height / MathF.Max(1, _region.Width) * 1.2f), 3, MaxRows);
            _focus = new Vector2(_region.X + Random.RangeF(0.3, 0.7) * _region.Width, _region.Y + Random.RangeF(0.3, 0.7) * _region.Height);

            var max = 1f;
            for (var i = 0; i < _cols * _rows; i++)
            {
                var c = TileCenter(i);
                _dist[i] = Vector2.Distance(c, _focus);
                max = MathF.Max(max, _dist[i]);
            }
            for (var i = 0; i < _cols * _rows; i++) _dist[i] /= max;
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.1;
        protected override double ReleaseSeconds => 0.2;

        private RectF Tile(int i)
        {
            var tw = _region.Width / _cols;
            var th = _region.Height / _rows;
            return new RectF(_region.X + (i % _cols) * tw, _region.Y + (i / _cols) * th, tw, th);
        }

        private Vector2 TileCenter(int i) { var r = Tile(i); return new Vector2(r.CenterX, r.CenterY); }

        /// <summary>Collapse amount of tile i at progress p (0 = in place, 1 = fully collapsed), plus overshoot.</summary>
        private float Amount(int i, float p, out float overshoot)
        {
            overshoot = 0;
            var dn = _dist[i];
            if (p < 0.45f)
            {
                var local = (p / 0.45f - dn * Stagger) / (1 - Stagger);
                return EaseIn(local);
            }
            if (p < 0.6f) return 1;
            var b = (p - 0.6f) / 0.4f;
            var lr = Math.Clamp((b - (1 - dn) * Stagger) / (1 - Stagger), 0, 1);
            if (lr > 0.65f) overshoot = MathF.Sin((lr - 0.65f) / 0.35f * MathF.PI) * 0.06f;
            return 1 - EaseOut(lr);
        }

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var thick = MathF.Max(1, (1.2f + 1.2f * s) * dpi);
            var step = (int)(t * 18);
            var maxHold = 0f;

            for (var i = 0; i < _cols * _rows; i++)
            {
                var home = Tile(i);
                var c = Amount(i, p, out var over);
                maxHold = MathF.Max(maxHold, c);

                // Vacancy left behind.
                if (c > 0.02f) ctx.Add(Quads.Solid(home.Inflate(-dpi, -dpi), Shadow, 0.34f * c * (0.6f + 0.4f * s), 2 * dpi));

                // Fold: width first, then height; centre pulled toward the focus.
                var sx = MathF.Max(0.04f, 1 - EaseIn(MathF.Min(1, c * 1.6f))) + over;
                var sy = MathF.Max(0.04f, 1 - EaseIn(MathF.Max(0, (c - 0.3f) / 0.7f))) + over;
                var pull = EaseIn(c) * (0.85f + 0.1f * s);
                var cx = MathUtil.Lerp(home.CenterX, _focus.X, pull);
                var cy = MathUtil.Lerp(home.CenterY, _focus.Y, pull);
                if (c > 0.97f && !rm)
                {
                    cx += Hash.S(Seed + 1, i, step) * 6 * dpi;
                    cy += Hash.S(Seed + 2, i, step) * 6 * dpi;
                }
                var w = home.Width * sx;
                var h = home.Height * sy;
                var tile = new RectF(cx - w * 0.5f, cy - h * 0.5f, w, h);

                // Faint fill, white frame, and red/cyan fringes that peak mid-motion.
                ctx.Add(Quads.Solid(tile, fb, 0.07f * (1 - 0.5f * c), 0, 0.5f));
                // Decoded image chunk on the moving tile (render detail permitting): tiles read as torn picture
                // pieces rather than empty outlines.
                if (c is > 0.08f and < 0.97f && ctx.Quality > 0.5 && tile.Width > 6 && tile.Height > 6)
                    ctx.Add(Quads.CodecBlocks(tile, fa, fb, 0.3f * c * (1 - c) * 4, MathF.Max(3, 5 * dpi), 0.45f, rm ? 0 : 12, 0.35f, Seed + 50 + i, t, 0.35f));
                var split = c * (1 - c) * 4 * (3 + 7 * s) * dpi;
                if (split > 0.5f)
                {
                    ctx.Add(Quads.Frame(tile.Offset(split, 0), fa, 0.45f, thick, 0, 0, 0, Seed + 3, t, 1f));
                    ctx.Add(Quads.Frame(tile.Offset(-split, 0), fb, 0.45f, thick, 0, 0, 0, Seed + 4, t, 1f));
                }
                ctx.Add(Quads.Frame(tile, White, 0.5f, thick, 0, 0, 0, Seed + 5, t, 0.7f));
            }

            // Focal reticle, strongest while the tiles are collapsed.
            if (maxHold > 0.05f)
            {
                var rr = (14 + 10 * s) * dpi;
                var rect = new RectF(_focus.X - rr * 2, _focus.Y - rr * 2, rr * 4, rr * 4);
                ctx.Add(Quads.Ring(rect, White, fa, 0.6f * maxHold, rr, 2 * dpi, 0.1f, Seed + 6, t, 0.7f));
                Brackets(ctx, rect, 8 * dpi, MathF.Max(1, 1.5f * dpi), fa, 0.6f * maxHold);
            }
        }
    }
}
