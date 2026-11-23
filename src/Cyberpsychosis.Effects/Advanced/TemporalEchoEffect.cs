using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X6 — Temporal Echo. Small HUD shards dash between waypoints in stuttering steps, each dragging a
/// trail of fading copies of itself taken from the past (alternating red/cyan), as if the display kept
/// old frames of our overlay. The echoes are our own elements re-drawn at earlier times — no other
/// application's pixels are ever read.
/// </summary>
public sealed class TemporalEchoEffect : EffectDefinition
{
    public const string Id = "temporal-echo";
    private const int MaxElements = 8;
    private const int MaxEchoes = 8;
    private const float Leg = 0.45f;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X6",
        Name = "Temporal Echo",
        Description = "HUD shards dash around in stuttering steps, each trailed by fading red/cyan copies of its own past positions.",
        Category = EffectCategory.NeuralHallucinations,
        MinInstability = 10,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(2),
            ParameterDescriptor.DurationParam(2.2, 0.8, 6),
            ParameterDescriptor.CooldownParam(8),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Echo A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Echo B", "#29F3FF"),
            new() { Key = "elements", Label = "Shards", Min = 2, Max = MaxElements, Default = 5, Step = 1, DisplayFormat = "0", Description = "Number of moving HUD shards." },
            new() { Key = "echoes", Label = "Echoes", Min = 1, Max = MaxEchoes, Default = 5, Step = 1, DisplayFormat = "0", Description = "Past copies trailing each shard." },
            new() { Key = "lag", Label = "Echo lag", Min = 0.02, Max = 0.2, Default = 0.06, Step = 0.01, Unit = "s", DisplayFormat = "0.00", Description = "Time between successive echoes." },
            new() { Key = "stutter", Label = "Stutter", Min = 4, Max = 30, Default = 14, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "Update rate of the shards (lower = choppier)." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _area;
        private readonly int _count;
        private readonly Vector2[] _size = new Vector2[MaxElements];
        private readonly float[] _fill = new float[MaxElements], _phase = new float[MaxElements];

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            _area = PlaceInside(b, b.Width * Random.RangeF(0.3, 0.55), b.Height * Random.RangeF(0.3, 0.55), Random.RangeF(0, 1), Random.RangeF(0, 1));
            _count = Math.Clamp((int)Math.Round(ctx.Config.Get("elements", 5) * Math.Clamp(ctx.Quality, 0.5, 1)), 2, MaxElements);
            for (var i = 0; i < _count; i++)
            {
                _size[i] = new Vector2(Random.RangeF(60, 180), Random.RangeF(12, 34)) * dpi;
                _fill[i] = Random.RangeF(0.2, 0.95);
                _phase[i] = Random.RangeF(0, Leg);
            }
        }

        protected override double AttackSeconds => 0.06;
        protected override double ReleaseSeconds => 0.25;

        /// <summary>Top-left of shard i at time t: eased dashes between hashed waypoints.</summary>
        private Vector2 Position(int i, float t)
        {
            var tt = t + _phase[i];
            var j = (int)MathF.Floor(tt / Leg);
            var u = EaseInOut((tt - j * Leg) / Leg * 1.6f); // dash in the first ~60% of the leg, then hold
            var a = Waypoint(i, j);
            var b = Waypoint(i, j + 1);
            return Vector2.Lerp(a, b, u);
        }

        private Vector2 Waypoint(int i, int j) => new(
            _area.X + Hash.F(Seed + 1, i, j) * MathF.Max(1, _area.Width - _size[i].X),
            _area.Y + Hash.F(Seed + 2, i, j) * MathF.Max(1, _area.Height - _size[i].Y));

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var rm = ctx.ReducedMotion;
            var echoes = Math.Clamp((int)ctx.Get("echoes", 5), 1, MaxEchoes);
            var lag = Math.Clamp(ctx.Get("lag", 0.06f), 0.02f, 0.2f);
            var hz = Math.Clamp(ctx.Get("stutter", 14), 4, 30);
            var thick = MathF.Max(1, (1 + s) * dpi);
            var t = ctx.Time;

            for (var i = 0; i < _count; i++)
            {
                // Motion smear from the oldest echo to the head while a shard dashes horizontally.
                if (!rm)
                {
                    var head = Position(i, MathF.Floor(t * hz) / hz);
                    var tail = Position(i, MathF.Floor((t - echoes * lag) * hz) / hz);
                    var dx = head.X - tail.X;
                    if (MathF.Abs(dx) > _size[i].X * 0.25f)
                    {
                        var sx = MathF.Min(head.X, tail.X);
                        var sr = new RectF(sx, head.Y + _size[i].Y * 0.2f, MathF.Abs(dx) + _size[i].X, _size[i].Y * 0.6f);
                        ctx.Add(Quads.Streak(sr, ctx.Primary, ctx.Secondary, 0.3f * (0.6f + 0.4f * s), dx > 0 ? Quads.StreakDir.Right : Quads.StreakDir.Left, 0.9f, 3 * dpi, 0.3f, Seed + 90 + i, t));
                    }
                }
                var size = _size[i];
                var fillW = size.X * MathUtil.Clamp01(_fill[i] + (rm ? 0 : Hash.S(Seed + 3, i, (int)(t * 6)) * 0.08f));
                for (var k = echoes; k >= 0; k--)
                {
                    Vector2 pos;
                    if (rm)
                    {
                        pos = Waypoint(i, 0) + new Vector2(k * 6, k * 4) * dpi; // static staircase of copies
                    }
                    else
                    {
                        var tk = t - k * lag;
                        tk = MathF.Floor(tk * hz) / hz; // stuck frames
                        pos = Position(i, tk);
                    }
                    var r = new RectF(pos.X, pos.Y, size.X, size.Y);
                    var col = k == 0 ? White : ((k & 1) == 1 ? ctx.Primary : ctx.Secondary);
                    var a = (k == 0 ? 0.7f : 0.5f * MathF.Pow(0.72f, k - 1)) * (0.6f + 0.4f * s);
                    ctx.Add(Quads.Frame(r, col, a, thick, 0, 0, 0, Seed + i, t, k == 0 ? 0.5f : 1f));
                    ctx.Add(Quads.Solid(new RectF(r.X + 3 * dpi, r.Y + size.Y * 0.35f, MathF.Max(1, fillW - 6 * dpi), size.Y * 0.3f),
                                        k == 0 ? ctx.Secondary : col, a * 0.8f, 0, k == 0 ? 0.4f : 1f));
                }
            }
        }
    }
}
