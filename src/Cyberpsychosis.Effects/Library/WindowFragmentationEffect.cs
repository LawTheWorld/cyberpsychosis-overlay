using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// A2 — window fragmentation (synthetic). A window appears sliced into horizontal bands that jump
/// sideways: each displaced band gets a dark gap where it "left", a bright offset edge where it "arrived"
/// and decoder blocks along the seam. The real window is untouched; only overlay geometry is drawn.
/// </summary>
public sealed class WindowFragmentationEffect : EffectDefinition
{
    public const string Id = "window-fragmentation";
    private static readonly Vector4 Gap = new(0.008f, 0.008f, 0.015f, 1);

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "A2",
        Name = "Window Fragmentation",
        Description = "Windows appear to split into bands that jump sideways, leaving dark gaps and broken seams. Drawn on top of the window; the window itself is not modified.",
        Category = EffectCategory.WindowGlitches,
        Weight = 1.1,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(3),
            ParameterDescriptor.DurationParam(0.8, 0.2, 3),
            ParameterDescriptor.CooldownParam(5),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Edge A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Edge B", "#29F3FF"),
            new() { Key = "bands", Label = "Bands", Min = 3, Max = 20, Default = 9, Step = 1, DisplayFormat = "0", Description = "Number of slices the window is cut into." },
            new() { Key = "shift", Label = "Shift", Min = 4, Max = 160, Default = 48, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Maximum sideways jump of a band at full strength." },
            new() { Key = "rate", Label = "Jump rate", Min = 3, Max = 30, Default = 12, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "How often bands jump to new offsets." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _target = RegionTarget.Pick(ctx, Random, 0.3f, 0.7f);
            _large = _target.Initial.Area / Math.Max(1f, ctx.Surface.Area) > 0.2f;
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.03;
        protected override double ReleaseSeconds => 0.1;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * ctx.Get("rate", 12));
            var bands = Math.Max(3, (int)MathF.Round(ctx.Get("bands", 9) * (float)Math.Clamp(ctx.Quality, 0.5, 1))); // slice detail follows render detail
            var maxShift = ctx.Get("shift", 48) * dpi * (0.3f + 0.7f * s);
            var edge = MathF.Max(1, 1.5f * dpi);

            // Band boundaries from a deterministic partition of the height (re-cut every few steps).
            var cut = step / 4;
            var total = 0f;
            for (var i = 0; i < bands; i++) total += 0.4f + Hash.F(Seed, i, cut);
            var y = r.Y;
            for (var i = 0; i < bands; i++)
            {
                var h = r.Height * (0.4f + Hash.F(Seed, i, cut)) / total;
                var band = new RectF(r.X, y, r.Width, h);
                y += h;
                // Only some bands are displaced on a given step; the share grows with strength.
                if (Hash.F(Seed + 1, i, step) > 0.2f + 0.6f * s) continue;
                var off = Hash.S(Seed + 2, i, step) * maxShift;
                if (MathF.Abs(off) < 2) continue;
                var moved = band.Offset(off, 0);
                var color = off > 0 ? ctx.Primary : ctx.Secondary;

                // Dark gap where the band "left" (at the trailing edge).
                var gap = off > 0 ? new RectF(band.X, band.Y, off, band.Height) : new RectF(band.Right + off, band.Y, -off, band.Height);
                ctx.Add(Quads.Solid(gap, Gap, 0.7f + 0.2f * s));
                // Slight darkening of the band body suggests it is a displaced copy.
                ctx.Add(Quads.Solid(moved, Gap, 0.12f + 0.1f * s));
                // Bright edges: leading vertical edge + seams.
                var lead = off > 0 ? new RectF(moved.Right - edge, moved.Y, edge, moved.Height) : new RectF(moved.X, moved.Y, edge, moved.Height);
                ctx.Add(Quads.Solid(lead, color, 0.85f, 0, 0.9f));
                ctx.Add(Quads.Solid(new RectF(moved.X, moved.Y, moved.Width, edge), color, 0.6f, 0, 0.9f));
                ctx.Add(Quads.Solid(new RectF(moved.X, moved.Bottom - edge, moved.Width, edge), color, 0.35f, 0, 0.9f));
                // Decoder blocks along the seam.
                if (Hash.F(Seed + 3, i, step) < 0.5f)
                {
                    var seamW = MathF.Min(r.Width * 0.4f, MathF.Abs(off) * 3 + 40 * dpi);
                    var sx = r.X + Hash.F(Seed + 4, i, step) * (r.Width - seamW);
                    ctx.Add(Quads.CodecBlocks(new RectF(sx, band.Y - 4 * dpi, seamW, 8 * dpi), ctx.Primary, ctx.Secondary, 0.75f, 4 * dpi, 0.7f, 20, 0.5f, Seed + i, ctx.Time));
                }
            }
        }
    }
}
