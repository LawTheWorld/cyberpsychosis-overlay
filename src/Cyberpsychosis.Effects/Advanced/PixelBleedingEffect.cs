using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X5 — Pixel Bleeding. A cluster of corrupted colour blocks whose colour leaks out of their edges as
/// thin smears: streaks drip down (or smear sideways) at different speeds, fading along their length, each
/// with a brighter droplet head. Blocks and streaks are drawn by us; nothing on screen is sampled.
/// </summary>
public sealed class PixelBleedingEffect : EffectDefinition
{
    public const string Id = "pixel-bleeding";
    private const int MaxBlocks = 10;
    private const int StreaksPerBlock = 5;
    private const int Segments = 3;
    private static readonly string[] Directions = ["Down", "Sideways", "Random"];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X5",
        Name = "Pixel Bleeding",
        Description = "Corrupted colour blocks leak their colour as smears that drip down or bleed sideways, fading along their length.",
        Category = AdvancedCategories.Interference,
        MinInstability = 5,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(2.5),
            ParameterDescriptor.DurationParam(2.4, 0.8, 6),
            ParameterDescriptor.CooldownParam(6),
            ParameterDescriptor.OpacityParam(0.75),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Bleed A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Bleed B", "#29F3FF"),
            new() { Key = "blocks", Label = "Blocks", Min = 2, Max = MaxBlocks, Default = 5, Step = 1, DisplayFormat = "0", Description = "Number of bleeding source blocks." },
            new() { Key = "length", Label = "Drip length", Min = 20, Max = 400, Default = 160, Step = 5, Unit = "px", DisplayFormat = "0", Description = "Longest smear at full strength." },
            new() { Key = "direction", Label = "Direction", Kind = ParameterKind.Choice, Choices = Directions, Default = 0, Step = 1 },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF[] _blocks = new RectF[MaxBlocks];
        private readonly bool[] _useB = new bool[MaxBlocks];
        private readonly float[] _sPos = new float[MaxBlocks * StreaksPerBlock], _sW = new float[MaxBlocks * StreaksPerBlock],
                                 _sSpeed = new float[MaxBlocks * StreaksPerBlock], _sDelay = new float[MaxBlocks * StreaksPerBlock];
        private readonly int _count;
        private readonly bool _sideways;
        private readonly int _sideSign;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            var dir = (int)ctx.Config.Get("direction", 0);
            _sideways = dir == 1 || (dir == 2 && Random.Chance(0.4));
            _sideSign = Random.Sign();
            _count = Math.Clamp((int)Math.Round(ctx.Config.Get("blocks", 5) * Math.Clamp(ctx.Quality, 0.5, 1)), 2, MaxBlocks);

            // Cluster the blocks around a point in the upper part of the display so drips have room.
            var cx = b.X + Random.RangeF(0.15, 0.85) * b.Width;
            var cy = b.Y + Random.RangeF(0.12, _sideways ? 0.85 : 0.55) * b.Height;
            for (var i = 0; i < _count; i++)
            {
                var w = Random.RangeF(24, 120) * dpi;
                var h = Random.RangeF(10, 48) * dpi;
                var x = Math.Clamp(cx + Random.RangeF(-170, 170) * dpi - w / 2, b.X, b.Right - w);
                var y = Math.Clamp(cy + Random.RangeF(-70, 70) * dpi - h / 2, b.Y, b.Bottom - h);
                _blocks[i] = new RectF(x, y, w, h);
                _useB[i] = Random.Chance(0.4);
                for (var k = 0; k < StreaksPerBlock; k++)
                {
                    var idx = i * StreaksPerBlock + k;
                    _sPos[idx] = Random.RangeF(0.03, 0.97);
                    _sW[idx] = Random.RangeF(1.5, 7) * dpi;
                    _sSpeed[idx] = Random.RangeF(0.35, 1);
                    _sDelay[idx] = Random.RangeF(0, 0.35);
                }
            }
        }

        protected override double AttackSeconds => 0.08;
        protected override double ReleaseSeconds => 0.4;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var maxLen = ctx.Get("length", 160) * dpi * (0.35f + 0.65f * s);
            var step = ctx.ReducedMotion ? 0 : (int)(t * 12);

            for (var i = 0; i < _count; i++)
            {
                var blk = _blocks[i];
                var col = _useB[i] ? ctx.Secondary : ctx.Primary;
                var other = _useB[i] ? ctx.Primary : ctx.Secondary;

                // Source block: solid colour, darker core, a flickering noise skin and a thin chroma edge.
                ctx.Add(Quads.Solid(blk, col, 0.55f, 0, 0.3f));
                ctx.Add(Quads.Solid(blk.Inflate(-2 * dpi, -2 * dpi), Shadow, 0.25f));
                ctx.Add(Quads.NoiseBlocks(blk, col, other, 0.5f, 3 * dpi, 0.3f + 0.3f * s, ctx.ReducedMotion ? 2 : 10, 0.25f, Seed + i, t));
                var jitter = Hash.S(Seed + 7, i, step) * 2 * dpi;
                ctx.Add(Quads.Solid(new RectF(blk.X + jitter - 2 * dpi, blk.Y, 2 * dpi, blk.Height), other, 0.5f, 0, 1f));

                for (var k = 0; k < StreaksPerBlock; k++)
                {
                    var idx = i * StreaksPerBlock + k;
                    var grow = EaseOut((p - _sDelay[idx]) / (0.9f - _sDelay[idx]) * _sSpeed[idx] * 1.4f);
                    var len = grow * maxLen * _sSpeed[idx];
                    if (len < 2 * dpi) continue;
                    var w = _sW[idx];
                    // Fade along the smear: Segments pieces with decreasing alpha, then a droplet head.
                    var seg = len / Segments;
                    for (var g = 0; g < Segments; g++)
                    {
                        var a = 0.5f * (1 - g / (float)Segments) * (0.6f + 0.4f * s);
                        var r = _sideways
                            ? new RectF(_sideSign > 0 ? blk.Right + g * seg : blk.X - (g + 1) * seg, blk.Y + _sPos[idx] * (blk.Height - w), seg + 1, w)
                            : new RectF(blk.X + _sPos[idx] * (blk.Width - w), blk.Bottom + g * seg, w, seg + 1);
                        ctx.Add(Quads.Solid(r, col, a, w * 0.4f, 0.6f));
                    }
                    // Continuous gradient tail over the segments (Streak shader): smooth falloff into the droplet head.
                    var tail = _sideways
                        ? new RectF(_sideSign > 0 ? blk.Right : blk.X - len, blk.Y + _sPos[idx] * (blk.Height - w) - w * 0.5f, len, w * 2)
                        : new RectF(blk.X + _sPos[idx] * (blk.Width - w) - w * 0.5f, blk.Bottom, w * 2, len);
                    var dir = _sideways ? (_sideSign > 0 ? Quads.StreakDir.Right : Quads.StreakDir.Left) : Quads.StreakDir.Down;
                    ctx.Add(Quads.Streak(tail, col, other, 0.45f * (0.6f + 0.4f * s), dir, 0.97f, 1.5f * dpi, 0.25f, Seed + 60 + idx, t));
                    var hs = w * 1.4f;
                    var head = _sideways
                        ? new RectF(_sideSign > 0 ? blk.Right + len - hs : blk.X - len, blk.Y + _sPos[idx] * (blk.Height - w) - (hs - w) / 2, hs, hs)
                        : new RectF(blk.X + _sPos[idx] * (blk.Width - w) - (hs - w) / 2, blk.Bottom + len - hs, hs, hs);
                    ctx.Add(Quads.Solid(head, s > 0.5f ? White : col, 0.45f, hs * 0.5f, 0.8f));
                }
            }
        }
    }
}
