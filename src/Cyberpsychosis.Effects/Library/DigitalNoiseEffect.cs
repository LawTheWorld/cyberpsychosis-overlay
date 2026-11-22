using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>B1 — a short-lived cluster of corrupted signal blocks with hopping fragments and glitch bars.</summary>
public sealed class DigitalNoiseEffect : EffectDefinition
{
    public const string Id = "digital-noise";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "B1",
        Name = "Digital Noise",
        Description = "Clusters of corrupted signal blocks that flicker, hop sideways and dissolve.",
        Category = EffectCategory.DigitalInterference,
        Weight = 1.2,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(6),
            ParameterDescriptor.DurationParam(0.9, 0.2, 4),
            ParameterDescriptor.CooldownParam(3),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Primary", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Secondary", "#29F3FF"),
            new() { Key = "cluster", Label = "Cluster size", Min = 0.2, Max = 1, Default = 0.5, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Spread and number of blocks in a cluster." },
            new() { Key = "cell", Label = "Noise grain", Min = 2, Max = 16, Default = 4, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Size of individual noise cells." },
            new() { Key = "shatter", Label = "Shatter", Min = 0, Max = 1, Default = 0.4, DisplayScale = 100, Unit = "%", DisplayFormat = "0",
                    Description = "How often blocks split into scattered shards that snap back together (0 = original behaviour)." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly Block[] _blocks;
        private readonly float _cx, _cy;

        private struct Block { public float Dx, Dy, W, H; public bool Bar; }

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var s = (float)ctx.Strength;
            var cluster = (float)ctx.Config.Get("cluster", 0.5);
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            _cx = b.X + Random.RangeF(0.08, 0.92) * b.Width;
            _cy = b.Y + Random.RangeF(0.08, 0.92) * b.Height;
            var count = Math.Clamp((int)MathF.Round((3 + 9 * cluster) * (0.6f + 0.6f * s) * (float)Math.Clamp(ctx.Quality, 0.4, 1)), 2, 14);
            var spread = (50 + 260 * cluster) * dpi * (0.6f + 0.6f * s);
            _blocks = new Block[count];
            for (var i = 0; i < count; i++)
            {
                var bar = Random.Chance(0.25);
                _blocks[i] = new Block
                {
                    Dx = Random.RangeF(-1, 1) * spread,
                    Dy = Random.RangeF(-0.5, 0.5) * spread,
                    W = (bar ? Random.RangeF(60, 340) : Random.RangeF(24, 200)) * dpi * (0.6f + 0.5f * s),
                    H = (bar ? Random.RangeF(1, 3) : Random.RangeF(4, 34)) * dpi,
                    Bar = bar,
                };
            }
        }

        protected override double AttackSeconds => 0.04;
        protected override double ReleaseSeconds => 0.18;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var cell = ctx.Get("cell", 4) * ctx.Dpi;
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * 9);
            var flicker = ctx.ReducedMotion ? 2f : 12f;
            var shatter = MathUtil.Clamp01(ctx.Get("shatter", 0.4f));
            for (var i = 0; i < _blocks.Length; i++)
            {
                ref readonly var bl = ref _blocks[i];
                // Some blocks blink out on a given step; hops are quantised for a "digital" feel.
                if (!ctx.ReducedMotion && Hash.F(Seed, i, step) < 0.18f) continue;
                var hop = ctx.ReducedMotion ? 0 : Hash.S(Seed + 7, i, step) * 22f * ctx.Dpi * s;
                var r = new RectF(_cx + bl.Dx + hop - bl.W * 0.5f, _cy + bl.Dy - bl.H * 0.5f, bl.W, bl.H);
                if (bl.Bar)
                {
                    var c = Hash.F(Seed, i) < 0.6f ? ctx.Primary : ctx.Secondary;
                    ctx.Add(Quads.Solid(r, c, 0.75f, 0, 0.5f));
                }
                else if (!ctx.ReducedMotion && Hash.F(Seed + 11, i, step / 2) < shatter * 0.6f)
                {
                    // Pixel fragmentation (Session B, §A): the block splits into shards that scatter by quantised
                    // offsets and snap back on the next step pair. Same colours and alpha as the whole block.
                    var cols = 2 + (int)(Hash.F(Seed + 12, i, step / 2) * 1.999f);
                    var rows = r.Height > 12 * ctx.Dpi ? 2 : 1;
                    var sw = r.Width / cols;
                    var sh = r.Height / rows;
                    var scatter = (4 + 10 * s) * ctx.Dpi;
                    for (var k = 0; k < cols * rows; k++)
                    {
                        var dx = MathF.Round(Hash.S(Seed + 13, i * 8 + k, step) * scatter / cell) * cell;
                        var dy = MathF.Round(Hash.S(Seed + 14, i * 8 + k, step) * scatter * 0.5f / cell) * cell;
                        var shard = new RectF(r.X + (k % cols) * sw + dx, r.Y + (k / cols) * sh + dy, sw - ctx.Dpi, sh - ctx.Dpi);
                        ctx.Add(Quads.NoiseBlocks(shard, ctx.Primary, ctx.Secondary, 0.9f, cell, 0.35f + 0.4f * s, flicker, 0.28f, Seed + i * 13 + k, ctx.Time));
                    }
                }
                else
                {
                    ctx.Add(Quads.NoiseBlocks(r, ctx.Primary, ctx.Secondary, 0.9f, cell, 0.35f + 0.4f * s, flicker, 0.28f, Seed + i * 13, ctx.Time));
                    // Thin chromatic edge under the block to suggest a displaced scanline.
                    if (Hash.F(Seed + 3, i) < 0.5f)
                        ctx.Add(Quads.Solid(r with { Y = r.Bottom, Height = MathF.Max(1, ctx.Dpi) }, ctx.Secondary, 0.6f, 0, 0.6f));
                }
            }
        }
    }
}
