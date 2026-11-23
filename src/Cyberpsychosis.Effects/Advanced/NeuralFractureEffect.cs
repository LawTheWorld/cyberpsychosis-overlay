using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X13 — Neural Fracture. An impact point splits a region with a crack network that propagates outward cell by
/// cell (coarse fractures first, then a fine secondary web), red/cyan fringes jittering on the fracture lines,
/// synapse nodes firing as the front reaches them. It holds, shimmering, then fades. All drawn geometry.
/// </summary>
public sealed class NeuralFractureEffect : EffectDefinition
{
    public const string Id = "neural-fracture";
    private const int MaxNodes = 16;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X13",
        Name = "Neural Fracture",
        Description = "An impact splits a region with a crack network that races outward, coarse fractures first and a fine web behind them, with synapse nodes firing as the front passes.",
        Category = EffectCategory.NeuralHallucinations,
        MinInstability = 20,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.6),
            ParameterDescriptor.FrequencyParam(1.0),
            ParameterDescriptor.DurationParam(1.8, 0.8, 4),
            ParameterDescriptor.CooldownParam(14),
            ParameterDescriptor.OpacityParam(0.85),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Fracture", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Fringe", "#29F3FF"),
            new() { Key = "size", Label = "Region size", Min = 0.25, Max = 0.9, Default = 0.5, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Fracture diameter relative to the display height." },
            new() { Key = "cracks", Label = "Fracture density", Min = 3, Max = 10, Default = 5, Step = 1, DisplayFormat = "0", Description = "Coarse fracture cells across the region (the fine web is 2.5× denser)." },
            new() { Key = "nodes", Label = "Synapse nodes", Min = 0, Max = MaxNodes, Default = 8, Step = 1, DisplayFormat = "0", Description = "Nodes that fire when the crack front reaches them." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _region;
        private readonly bool _large;
        private readonly Vector2[] _nodes = new Vector2[MaxNodes];
        private readonly float[] _nodeDist = new float[MaxNodes];
        private readonly int _nodeCount;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var d = b.Height * (float)ctx.Config.Get("size", 0.5) * Random.RangeF(0.85, 1.1);
            var w = MathF.Min(d * Random.RangeF(1.0, 1.5), b.Width);
            _region = PlaceInside(b, w, MathF.Min(d, b.Height), Random.RangeF(0.1, 0.9), Random.RangeF(0.1, 0.9));
            _large = IsLarge(_region, ctx.Surface);
            _nodeCount = (int)Math.Round(Math.Clamp(ctx.Config.Get("nodes", 8), 0, MaxNodes) * Math.Clamp(ctx.Quality, 0.4, 1));
            for (var i = 0; i < _nodeCount; i++)
            {
                var a = Random.RangeF(0, MathF.Tau);
                var r = MathF.Sqrt(Random.RangeF(0.02, 0.9));
                _nodes[i] = new Vector2(_region.CenterX + MathF.Cos(a) * r * _region.Width * 0.5f, _region.CenterY + MathF.Sin(a) * r * _region.Height * 0.5f);
                _nodeDist[i] = r; // elliptical distance, same metric as the shader's reveal
            }
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.02;
        protected override double ReleaseSeconds => 0.45;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var step = rm ? 0 : (int)(t * 24);
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var cells = MathF.Max(3, ctx.Get("cracks", 5));
            var cellPx = _region.Width / cells;

            // Propagation: the coarse front leads, the fine web follows ~120 ms behind.
            var reveal = EaseOut(p / 0.45f) * 1.05f;
            var revealFine = EaseOut((p - 0.08f) / 0.5f) * 0.95f;
            var crackPx = (1.6f + 2.2f * s) * dpi;

            // Fringe copies jitter while the front is moving, then settle.
            var moving = 1 - Math.Clamp((p - 0.35f) / 0.25f, 0, 1);
            var jitter = rm ? 0 : moving * (2 + 5 * s) * dpi;
            var jx = Hash.S(Seed, step) * jitter;
            var jy = Hash.S(Seed + 1, step) * jitter * 0.4f;
            if (jitter > 0.5f)
            {
                ctx.Add(Quads.Shards(_region.Offset(jx + 2 * dpi, jy), fa, fa, 0.35f, cellPx, crackPx, reveal, 0, Seed, 1f));
                ctx.Add(Quads.Shards(_region.Offset(-jx - 2 * dpi, -jy), fb, fb, 0.35f, cellPx, crackPx, reveal, 0, Seed, 1f));
            }
            // Main fractures with a faint shard tint, then the fine web (render detail permitting).
            ctx.Add(Quads.Shards(_region, fa, Shadow, 0.9f, cellPx, crackPx, reveal, 0.22f * s, Seed, 0.6f));
            if (ctx.Quality > 0.55)
                ctx.Add(Quads.Shards(_region, fa, fa, 0.5f, cellPx / 2.5f, crackPx * 0.55f, revealFine, 0, Seed + 77, 0.9f));

            // Impact core: a tight ring that contracts while the cracks leave it.
            var c = new Vector2(_region.CenterX, _region.CenterY);
            if (p < 0.4f)
            {
                var k = 1 - p / 0.4f;
                var rr = (10 + 26 * (1 - k)) * dpi;
                var ring = new RectF(c.X - rr * 2, c.Y - rr * 2, rr * 4, rr * 4);
                ctx.Add(Quads.Ring(ring, White, fa, 0.7f * k, rr, (2 + 3 * k) * dpi, 0.2f, Seed + 3, t, 0.8f));
                ctx.Add(Quads.Solid(new RectF(c.X - 3 * dpi, c.Y - 3 * dpi, 6 * dpi, 6 * dpi), White, 0.8f * k, 2 * dpi, 0.8f));
            }

            // Synapse nodes fire as the front reaches them: a burst ring, then a slow pulse.
            for (var i = 0; i < _nodeCount; i++)
            {
                var since = (reveal - _nodeDist[i]) / 1.05f * (float)Duration * 0.45f;
                if (since < 0) continue;
                var n = _nodes[i];
                var burst = MathF.Max(0, 1 - since / 0.25f);
                var pulse = rm ? 0.5f : 0.5f + 0.5f * MathF.Sin(t * 9 + i * 1.7f);
                var rr = (4 + 14 * (1 - burst)) * dpi;
                if (burst > 0)
                {
                    var ring = new RectF(n.X - rr * 2, n.Y - rr * 2, rr * 4, rr * 4);
                    ctx.Add(Quads.Ring(ring, White, fa, 0.65f * burst, rr, 2 * dpi, 0.1f, Seed + 10 + i, t, 0.8f));
                }
                var core = (2.5f + 1.5f * pulse) * dpi;
                ctx.Add(Quads.Solid(new RectF(n.X - core, n.Y - core, core * 2, core * 2), fa, 0.5f + 0.4f * pulse, core * 0.6f, 0.9f));
            }
        }
    }
}
