using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X7 — Data Rot. Corruption spreads slowly from one to three seed cells across a grid with a ragged,
/// organic front. Rotted cells turn dark and show a shifting hex-digit-like texture (segment bars);
/// cells on the advancing front glow. Near the end the rot recedes and the cells heal.
/// </summary>
public sealed class DataRotEffect : EffectDefinition
{
    public const string Id = "data-rot";
    private const int MaxCols = 16, MaxRows = 10, MaxSeeds = 3;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X7",
        Name = "Data Rot",
        Description = "Corrupted cells with a shifting hex-like texture spread slowly from a few seed points with a glowing ragged front, then recede.",
        Category = EffectCategory.DesktopInterference,
        MinInstability = 15,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1.2),
            ParameterDescriptor.DurationParam(6, 3, 12),
            ParameterDescriptor.CooldownParam(15),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Front", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Texture", "#29F3FF"),
            new() { Key = "cell", Label = "Cell size", Min = 10, Max = 28, Default = 16, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Size of one rotting cell." },
            new() { Key = "spread", Label = "Spread", Min = 0.3, Max = 1, Default = 0.7, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How much of the grid the rot reaches at full strength." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly float _x, _y, _cell;
        private readonly int _cols, _rows, _seeds;
        private readonly float[] _seedX = new float[MaxSeeds], _seedY = new float[MaxSeeds];
        private readonly float[] _dist = new float[MaxCols * MaxRows];
        private readonly float _maxDist;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _cell = (float)ctx.Config.Get("cell", 16) * ctx.Surface.DpiScale;
            _cols = Math.Clamp((int)(b.Width * 0.3f / _cell), 6, MaxCols);
            _rows = Math.Clamp((int)(_cols * Random.RangeF(0.45, 0.65)), 4, MaxRows);
            var area = PlaceInside(b, _cols * _cell, _rows * _cell, Random.RangeF(0.03, 0.97), Random.RangeF(0.05, 0.95));
            _x = area.X;
            _y = area.Y;
            _seeds = 1 + Random.Next(MaxSeeds);
            for (var i = 0; i < _seeds; i++)
            {
                _seedX[i] = Random.RangeF(0.15, 0.85) * _cols;
                _seedY[i] = Random.RangeF(0.15, 0.85) * _rows;
            }
            // Distance (in cells) from each cell to its nearest seed, roughened per cell for a ragged front.
            for (var r = 0; r < _rows; r++)
            for (var c = 0; c < _cols; c++)
            {
                var d = float.MaxValue;
                for (var i = 0; i < _seeds; i++)
                {
                    var dx = c + 0.5f - _seedX[i];
                    var dy = r + 0.5f - _seedY[i];
                    d = MathF.Min(d, MathF.Sqrt(dx * dx + dy * dy));
                }
                d += Random.RangeF(0, 2.5);
                _dist[r * _cols + c] = d;
                _maxDist = MathF.Max(_maxDist, d);
            }
        }

        protected override double AttackSeconds => 0.2;
        protected override double ReleaseSeconds => 0.3;

        /// <summary>Rot radius in cells: slow spread, short hold, recede.</summary>
        private float Radius(float p, float reach)
        {
            float k;
            if (p < 0.7f) k = EaseOut(p / 0.7f);
            else if (p < 0.8f) k = 1;
            else k = 1 - EaseIn((p - 0.8f) / 0.2f);
            return k * reach;
        }

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var reach = _maxDist * MathUtil.Clamp01(ctx.Get("spread", 0.7f) * (0.5f + 0.5f * s));
            var radius = Radius(p, reach);
            if (radius <= 0.05f) return;
            var step = ctx.ReducedMotion ? 0 : (int)(t * 3);
            var seg = MathF.Max(1, 1.5f * dpi);
            var inset = _cell * 0.22f;

            for (var r = 0; r < _rows; r++)
            for (var c = 0; c < _cols; c++)
            {
                var i = r * _cols + c;
                var d = _dist[i];
                if (d >= radius) continue;
                var cell = new RectF(_x + c * _cell, _y + r * _cell, _cell - dpi, _cell - dpi);
                var front = radius - d < 0.9f;
                ctx.Add(Quads.Solid(cell, Shadow, 0.5f + 0.15f * s));

                // Hex-digit-like texture: up to two segment bars picked by a slowly changing hash.
                var bits = (int)(Hash.F(Seed, i, step + (int)d) * 64);
                var inner = cell.Inflate(-inset, -inset);
                var tex = ctx.Secondary;
                var drawn = 0;
                for (var k = 0; k < 5 && drawn < (front ? 1 : 2); k++)
                {
                    if ((bits & (1 << k)) == 0) continue;
                    var bar = k switch
                    {
                        0 => new RectF(inner.X, inner.Y, inner.Width, seg),
                        1 => new RectF(inner.X, inner.CenterY - seg / 2, inner.Width, seg),
                        2 => new RectF(inner.X, inner.Bottom - seg, inner.Width, seg),
                        3 => new RectF(inner.X, inner.Y, seg, inner.Height),
                        _ => new RectF(inner.Right - seg, inner.Y, seg, inner.Height),
                    };
                    ctx.Add(Quads.Solid(bar, tex, 0.45f + 0.25f * s, 0, 0.6f));
                    drawn++;
                }
                if (front) ctx.Add(Quads.Frame(cell, ctx.Primary, 0.75f, MathF.Max(1, dpi), 0, 0, 0, Seed + i, t, 0.8f));
            }

            Brackets(ctx, new RectF(_x, _y, _cols * _cell, _rows * _cell).Inflate(3 * dpi, 3 * dpi), 10 * dpi, MathF.Max(1, 1.5f * dpi), ctx.Primary, 0.35f);
        }
    }
}
