using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using System.Numerics;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// A4 (overlay mode) — synthetic horizontal data tearing: thin displaced strips with red/cyan channel
/// copies inside a horizontal band. Uses synthetic elements only; no screen content is sampled.
/// </summary>
public sealed class DataTearingEffect : EffectDefinition
{
    public const string Id = "data-tearing";
    private static readonly Vector4 Shadow = new(0.02f, 0.02f, 0.035f, 1);
    private static readonly Vector4 White = new(0.92f, 0.97f, 1f, 1);

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "A4",
        Name = "Horizontal Data Tearing",
        Description = "Thin horizontal strips that break into separately displaced fragments, shear and occasionally snap in hard tear frames, with asymmetric red and cyan channels. Synthetic overlay (no screen capture).",
        Category = EffectCategory.ScreenDistortion,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(4),
            ParameterDescriptor.DurationParam(0.6, 0.15, 3),
            ParameterDescriptor.CooldownParam(4),
            ParameterDescriptor.OpacityParam(0.75),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Channel A", "#29F3FF"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Channel B", "#FF2A4D"),
            new() { Key = "strips", Label = "Strips", Min = 2, Max = 16, Default = 6, Step = 1, DisplayFormat = "0", Description = "Number of torn strips." },
            new() { Key = "displacement", Label = "Displacement", Min = 4, Max = 120, Default = 36, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Maximum horizontal offset of a strip at full strength." },
            new() { Key = "fragmentation", Label = "Fragmentation", Min = 0, Max = 1, Default = 0.5, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How much strips break into separately displaced fragments, with shear and hard tear frames." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly float _bandY, _bandH;
        private readonly int _strips;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _bandH = Random.RangeF(50, 220) * ctx.Surface.DpiScale;
            _bandY = b.Y + Random.RangeF(0.05, 0.95) * (b.Height - _bandH);
            _strips = (int)Math.Round(ctx.Config.Get("strips", 6) * Math.Clamp(ctx.Quality, 0.5, 1));
            // The micro-tear field spans the display width: large-area when the band is tall enough.
            _large = b.Width * _bandH / MathF.Max(1, ctx.Surface.Area) > Core.Safety.SafetyLimits.LargeAreaFraction;
        }

        private readonly bool _large;
        public override bool IsLargeArea => _large;

        protected override double AttackSeconds => 0.03;
        protected override double ReleaseSeconds => 0.12;

        private const int MaxFragments = 3;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var rm = ctx.ReducedMotion;
            var disp = ctx.Get("displacement", 36) * ctx.Dpi * (0.3f + 0.7f * s);
            var frag = MathUtil.Clamp01(ctx.Get("fragmentation", 0.5f));
            // Faster, less regular stepping at higher strength (15 → 27 Hz); no stepping in reduced motion.
            var step = rm ? 0 : (int)(ctx.Time * (15 + 12 * s));

            // Band-wide modes per step: shear (offset ramps across the band) and rare hard tear frames where
            // every fragment snaps to one large common offset. Both only change geometry, never brightness.
            var shear = !rm && Hash.F(Seed + 10, step / 4) < 0.35f * frag ? Hash.S(Seed + 11, step / 4) : 0f;
            var hard = !rm && Hash.F(Seed + 12, step) < 0.06f + 0.1f * frag * s;
            var hardOff = Hash.S(Seed + 13, step) * disp * 1.6f;

            // Dense micro-tear field across the band: dozens of sub-strips per frame drawn by the Slices shader at
            // native resolution (fine data texture, per-row offsets, channel split). It re-rolls at the step rate,
            // so the band reads as fast, high-detail tearing rather than a few big bars. Detail follows quality.
            var fieldH = _bandH * (0.55f + 0.45f * s);
            var field = new RectF(b.X, _bandY + (_bandH - fieldH) * 0.5f + (hard ? hardOff * 0.05f : 0), b.Width, fieldH);
            var rowPx = MathF.Max(1, (3.5f - 1.5f * (float)ctx.Quality) * ctx.Dpi);
            ctx.Add(Quads.Slices(field, ctx.Primary, ctx.Secondary, 0.55f + 0.3f * s, rowPx, 0.18f + 0.32f * s * (0.5f + 0.5f * frag),
                                 disp * (hard ? 1.6f : 1f), rm ? 0 : 15 + 12 * s, Seed + 20, step));
            if (hard)
            {
                // Hard tear frame: bright seam lines at the band's edges for that one step.
                ctx.Add(Quads.Solid(new RectF(b.X, field.Y, b.Width, MathF.Max(1, ctx.Dpi)), White, 0.35f, 0, 1f));
                ctx.Add(Quads.Solid(new RectF(b.X, field.Bottom - ctx.Dpi, b.Width, MathF.Max(1, ctx.Dpi)), White, 0.35f, 0, 1f));
            }

            for (var i = 0; i < _strips; i++)
            {
                var h = (2 + 12 * Hash.F(Seed, i, step / 3)) * ctx.Dpi;
                var y = _bandY + Hash.F(Seed + 1, i, step / 2) * (_bandH - h);
                var w = (0.12f + 0.5f * Hash.F(Seed + 2, i, step / 4)) * b.Width;
                var x = b.X + Hash.F(Seed + 3, i, step / 4) * (b.Width - w);
                var rel = _bandH > 0 ? (y - _bandY) / _bandH : 0;

                // Break the strip into 1..3 fragments, each displaced on its own.
                var pieces = 1 + (int)(Hash.F(Seed + 6, i, step / 2) * (1 + 2 * frag) * 0.999f);
                pieces = Math.Clamp(pieces, 1, MaxFragments);
                var pw = w / pieces;
                for (var k = 0; k < pieces; k++)
                {
                    var off = hard ? hardOff
                        : Hash.S(Seed + 4, i * 4 + k, step) * disp * (k == 0 ? 1f : 0.5f + 0.5f * frag) + shear * disp * (rel * 2 - 1);
                    var frx = x + k * pw + (k > 0 ? Hash.S(Seed + 7, i * 4 + k, step / 2) * 3 * ctx.Dpi : 0);
                    var strip = new RectF(frx + off, y, pw - (pieces > 1 ? ctx.Dpi : 0), h);
                    // Asymmetric channel split: red and cyan drift by different amounts and grow with the offset.
                    var splitA = disp * (0.08f + 0.1f * Hash.F(Seed + 8, i * 4 + k, step / 2)) + MathF.Abs(off) * 0.06f;
                    var splitB = disp * (0.06f + 0.12f * Hash.F(Seed + 9, i * 4 + k, step / 2)) + MathF.Abs(off) * 0.04f;
                    ctx.Add(Quads.Solid(strip, Shadow, 0.45f));
                    ctx.Add(Quads.Solid(strip.Offset(splitA, 0), ctx.Secondary, 0.38f, 0, 1f));
                    ctx.Add(Quads.Solid(strip.Offset(-splitB, 0), ctx.Primary, 0.38f, 0, 1f));
                    if (k == 0 && Hash.F(Seed + 5, i) < 0.5f)
                        ctx.Add(Quads.NoiseBlocks(strip, ctx.Primary, ctx.Secondary, 0.8f, 3 * ctx.Dpi, 0.3f + 0.3f * s, rm ? 2 : 14, 0.5f, Seed + i, ctx.Time));
                }
            }
        }
    }
}
