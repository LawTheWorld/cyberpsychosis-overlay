using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X12 — Neural Intrusion. Circuit-like veins creep in from the display edges: right-angled traces that
/// grow, turn and branch, with pads at the bends, bright growing tips and signal pulses running along
/// them. They hold for a moment and then retract back to the edges. The centre is never reached at
/// default reach.
/// </summary>
public sealed class NeuralIntrusionEffect : EffectDefinition
{
    public const string Id = "neural-intrusion";
    private const int MaxSegments = 150;
    private const int MaxRoots = 8;
    private const int Pulses = 6;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X12",
        Name = "Neural Intrusion",
        Description = "Circuit-like veins creep in from the screen edges, turning and branching with glowing tips and running pulses, then retract.",
        Category = EffectCategory.NeuralHallucinations,
        MinInstability = 20,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1),
            ParameterDescriptor.DurationParam(5, 2, 12),
            ParameterDescriptor.CooldownParam(18),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Vein", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Pulse", "#29F3FF"),
            new() { Key = "tendrils", Label = "Tendrils", Min = 2, Max = MaxRoots, Default = 5, Step = 1, DisplayFormat = "0", Description = "Number of veins entering from the edges." },
            new() { Key = "reach", Label = "Reach", Min = 0.1, Max = 0.5, Default = 0.28, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How far the veins creep in, relative to the display's smaller side." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        // Axis-aligned segments: start point, direction (0 right, 1 down, 2 left, 3 up), length, distance from root.
        private readonly float[] _x = new float[MaxSegments], _y = new float[MaxSegments], _len = new float[MaxSegments], _dist = new float[MaxSegments];
        private readonly byte[] _dir = new byte[MaxSegments];
        private readonly int _count;
        private readonly float _maxDist;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            var reach = (float)ctx.Config.Get("reach", 0.28) * MathF.Min(b.Width, b.Height);
            var roots = Math.Clamp((int)Math.Round(ctx.Config.Get("tendrils", 5) * Math.Clamp(ctx.Quality, 0.5, 1)), 2, MaxRoots);

            // Iterative growth with a small fixed stack for branches (constructor only).
            var stackX = new float[32]; var stackY = new float[32]; var stackD = new float[32]; var stackDir = new int[32];
            var sp = 0;
            for (var r = 0; r < roots; r++)
            {
                var side = Random.Next(4); // 0 left edge (grow right), 1 top (down), 2 right (left), 3 bottom (up)
                stackX[sp] = side switch { 0 => b.X, 2 => b.Right, _ => b.X + Random.RangeF(0.1, 0.9) * b.Width };
                stackY[sp] = side switch { 1 => b.Y, 3 => b.Bottom, _ => b.Y + Random.RangeF(0.1, 0.9) * b.Height };
                stackD[sp] = 0;
                stackDir[sp] = side; // inward direction matches the side index
                sp++;
            }
            while (sp > 0 && _count < MaxSegments)
            {
                sp--;
                var x = stackX[sp]; var y = stackY[sp]; var d = stackD[sp]; var dir = stackDir[sp];
                var inward = dir;
                while (d < reach && _count < MaxSegments)
                {
                    var len = MathF.Min(Random.RangeF(24, 80) * dpi, reach - d + 1);
                    var (dx, dy) = Step(dir);
                    var nx = Math.Clamp(x + dx * len, b.X, b.Right);
                    var ny = Math.Clamp(y + dy * len, b.Y, b.Bottom);
                    len = MathF.Abs(nx - x) + MathF.Abs(ny - y);
                    if (len < 2) break;
                    _x[_count] = x; _y[_count] = y; _dir[_count] = (byte)dir; _len[_count] = len; _dist[_count] = d;
                    _count++;
                    x = nx; y = ny; d += len;
                    _maxDist = MathF.Max(_maxDist, d);
                    if (sp < stackX.Length && Random.Chance(0.22))
                    {
                        stackX[sp] = x; stackY[sp] = y; stackD[sp] = d; stackDir[sp] = Turn(inward, Random.Sign());
                        sp++;
                    }
                    // Turn left/right sometimes, but always come back to the inward heading eventually.
                    dir = dir != inward ? inward : Random.Chance(0.4) ? Turn(inward, Random.Sign()) : inward;
                }
            }
        }

        private static (float, float) Step(int dir) => dir switch { 0 => (1f, 0f), 1 => (0f, 1f), 2 => (-1f, 0f), _ => (0f, -1f) };
        private static int Turn(int dir, int sign) => ((dir + sign) % 4 + 4) % 4;

        protected override double AttackSeconds => 0.15;
        protected override double ReleaseSeconds => 0.3;

        private static float Reveal(float p)
        {
            if (p < 0.65f) return EaseOut(p / 0.65f);
            if (p < 0.82f) return 1;
            return 1 - EaseIn((p - 0.82f) / 0.18f);
        }

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var front = Reveal(p) * _maxDist * (0.6f + 0.4f * s);
            if (front <= 1) return;
            var vein = ctx.Primary;
            var pulse = ctx.Secondary;
            var w = MathF.Max(1, (1.2f + 1.3f * s) * dpi);

            for (var i = 0; i < _count; i++)
            {
                var d0 = _dist[i];
                if (d0 >= front) continue;
                var vis = MathF.Min(_len[i], front - d0);
                var seg = SegmentRect(i, vis, w);
                ctx.Add(Quads.Solid(seg.Inflate(w, w), vein, 0.18f, w, 1f)); // glow
                ctx.Add(Quads.Solid(seg, vein, 0.7f, 0, 0.7f));
                var pad = w * 2.2f;
                ctx.Add(Quads.Solid(new RectF(_x[i] - pad / 2, _y[i] - pad / 2, pad, pad), pulse, 0.45f, 0, 0.6f));
                if (vis < _len[i])
                {
                    // Growing tip.
                    var (dx, dy) = Step(_dir[i]);
                    var tx = _x[i] + dx * vis;
                    var ty = _y[i] + dy * vis;
                    var ts = w * 3;
                    ctx.Add(Quads.Solid(new RectF(tx - ts / 2, ty - ts / 2, ts, ts), White, 0.8f, ts * 0.4f, 0.8f));
                }
            }

            if (ctx.ReducedMotion || _count == 0) return;
            // Pulses: bright dots running along hashed segments.
            for (var k = 0; k < Pulses; k++)
            {
                var cycle = (int)(t * 1.2f + k * 0.37f);
                var i = (int)(Hash.F(Seed + 5, k, cycle) * _count) % _count;
                var u = Wrap(t * 1.2f + k * 0.37f);
                var along = u * _len[i];
                if (_dist[i] + along >= front) continue;
                var (dx, dy) = Step(_dir[i]);
                var ps = w * 2.6f;
                ctx.Add(Quads.Solid(new RectF(_x[i] + dx * along - ps / 2, _y[i] + dy * along - ps / 2, ps, ps), pulse, 0.9f, ps * 0.4f, 0.9f));
            }
        }

        private RectF SegmentRect(int i, float len, float w) => _dir[i] switch
        {
            0 => new RectF(_x[i], _y[i] - w / 2, len, w),
            1 => new RectF(_x[i] - w / 2, _y[i], w, len),
            2 => new RectF(_x[i] - len, _y[i] - w / 2, len, w),
            _ => new RectF(_x[i] - w / 2, _y[i] - len, w, len),
        };
    }
}
