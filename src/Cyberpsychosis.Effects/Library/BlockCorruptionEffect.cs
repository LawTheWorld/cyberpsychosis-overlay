using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// C2 — digital block corruption. A cluster of grid-aligned macroblocks erupts, spreads and collapses
/// like a broken video decoder: DCT-like patterns, mispredicted flat colour, smeared rows and displaced
/// dark holes. Synthetic imagery.
/// </summary>
public sealed class BlockCorruptionEffect : EffectDefinition
{
    public const string Id = "block-corruption";
    private static readonly Vector4 Hole = new(0.01f, 0.01f, 0.02f, 1);

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "C2",
        Name = "Digital Block Corruption",
        Description = "Grid-aligned macroblocks break out in a spreading cluster — decoder-style patterns, smeared rows and displaced dark holes — then collapse.",
        Category = EffectCategory.DigitalInterference,
        Weight = 1.2,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(4),
            ParameterDescriptor.DurationParam(0.9, 0.2, 4),
            ParameterDescriptor.CooldownParam(4),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Block colour A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Block colour B", "#29F3FF"),
            new() { Key = "blockSize", Label = "Block size", Min = 6, Max = 48, Default = 16, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Macroblock edge length." },
            new() { Key = "clusters", Label = "Clusters", Min = 2, Max = 24, Default = 9, Step = 1, DisplayFormat = "0", Description = "Rectangles per cluster at full strength." },
            new() { Key = "smear", Label = "Smear", Default = 0.35, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Share of blocks that smear horizontally." },
            new() { Key = "rate", Label = "Mutation rate", Min = 4, Max = 30, Default = 16, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "How often the cluster rearranges." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly float _cx, _cy; // cluster centre, relative 0..1 in region
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _target = RegionTarget.Pick(ctx, Random, 0.15f, 0.55f, preferWindows: Random.Chance(0.55));
            _cx = Random.RangeF(0.2, 0.8);
            _cy = Random.RangeF(0.2, 0.8);
            var r = _target.Initial;
            _large = r.Area / Math.Max(1f, ctx.Surface.Area) > 0.2f;
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.03;
        protected override double ReleaseSeconds => 0.1;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var cell = MathF.Max(4, ctx.Get("blockSize", 16) * ctx.Dpi);
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * ctx.Get("rate", 16));
            // Spread: grows quickly, holds, collapses in the final 20 %.
            var p = (float)Progress;
            var spread = p < 0.25f ? p / 0.25f : p > 0.8f ? (1 - p) / 0.2f : 1f;
            spread = 0.25f + 0.75f * spread;
            var n = Math.Max(1, (int)MathF.Round(ctx.Get("clusters", 9) * (0.35f + 0.65f * s) * (float)Math.Clamp(ctx.Quality, 0.4, 1)));
            var smear = ctx.Get("smear", 0.35);
            var cx = r.X + _cx * r.Width;
            var cy = r.Y + _cy * r.Height;
            var reachX = r.Width * 0.5f * spread;
            var reachY = r.Height * 0.5f * spread;

            for (var i = 0; i < n; i++)
            {
                var bw = Shapes.Snap((1 + Hash.F(Seed, i, step) * (3 + 9 * s)) * cell, cell) + cell;
                var bh = Shapes.Snap((1 + Hash.F(Seed + 1, i, step) * (1 + 4 * s)) * cell, cell) + cell;
                var bx = Shapes.Snap(cx + Hash.S(Seed + 2, i, step) * reachX - bw * 0.5f, cell);
                var by = Shapes.Snap(cy + Hash.S(Seed + 3, i, step) * reachY - bh * 0.5f, cell);
                var block = new RectF(bx, by, bw, bh).Intersect(r.Inflate(cell * 2, cell * 2));
                if (block.IsEmpty) continue;

                // Displaced dark hole: the "missing" data, offset by whole blocks.
                var holeOff = Shapes.Snap(Hash.S(Seed + 4, i, step) * cell * 3, cell);
                ctx.Add(Quads.Solid(block.Offset(holeOff, 0), Hole, 0.55f + 0.25f * s));
                ctx.Add(Quads.CodecBlocks(block, ctx.Primary, ctx.Secondary, 0.65f + 0.3f * s, cell * 0.5f,
                    0.55f + 0.4f * s, ctx.ReducedMotion ? 3 : 20, (float)smear, Seed + i * 7, ctx.Time));
                // Row error line along the top edge of some blocks.
                if (Hash.F(Seed + 5, i, step) < 0.3f)
                    ctx.Add(Quads.Solid(new RectF(block.X, block.Y, block.Width, MathF.Max(1, ctx.Dpi)), ctx.Secondary, 0.7f, 0, 0.8f));
            }

            // One smeared row streak across the region.
            if (Hash.F(Seed + 6, step / 2) < 0.6f + 0.3f * s)
            {
                var ry = Shapes.Snap(cy + Hash.S(Seed + 7, step / 2) * reachY, cell);
                var row = new RectF(r.X, ry, r.Width, cell).Intersect(ctx.Surface.Bounds);
                if (!row.IsEmpty) ctx.Add(Quads.CodecBlocks(row, ctx.Primary, ctx.Secondary, 0.5f + 0.3f * s, cell * 0.5f, 0.8f, 18, 1f, Seed + 99, ctx.Time));
            }
        }
    }
}
