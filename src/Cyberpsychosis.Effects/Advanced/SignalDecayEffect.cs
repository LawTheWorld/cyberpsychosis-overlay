using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X3 — Signal Decay. A region progressively loses its "signal": a grey desaturation veil creeps in,
/// dropout blocks grow coarser and denser, snow thickens, horizontal-hold lines roll through and a
/// fictional five-bar signal meter drains bar by bar. At total loss a small calibration plate appears,
/// then the signal snaps back. All elements are drawn; nothing behind the region is read or altered.
/// </summary>
public sealed class SignalDecayEffect : EffectDefinition
{
    public const string Id = "signal-decay";
    private const int MeterBars = 5;
    private const int HoldLines = 3;
    private static readonly Vector4 Grey = new(0.36f, 0.38f, 0.42f, 1);

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X3",
        Name = "Signal Decay",
        Description = "A region loses signal step by step: grey veil, growing dropout blocks, thickening snow, rolling hold lines and a draining signal meter, then snaps back.",
        Category = EffectCategory.DesktopInterference,
        MinInstability = 5,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(3.5, 1.5, 8),
            ParameterDescriptor.CooldownParam(12),
            ParameterDescriptor.OpacityParam(0.75),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Signal", "#29F3FF"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Fault", "#FF2A4D"),
            new() { Key = "size", Label = "Region size", Min = 0.15, Max = 0.6, Default = 0.35, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Width of the decaying region relative to the display." },
            new() { Key = "blockiness", Label = "Blockiness", Min = 4, Max = 40, Default = 22, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Size of the largest dropout blocks at total loss." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _region;
        private readonly bool _large;
        private readonly float _linePhase;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var size = (float)ctx.Config.Get("size", 0.35);
            var w = b.Width * size * Random.RangeF(0.8, 1.2);
            var h = MathF.Min(w * Random.RangeF(0.45, 0.75), b.Height * 0.7f);
            _region = PlaceInside(b, w, h, Random.RangeF(0.05, 0.95), Random.RangeF(0.08, 0.92));
            _large = IsLarge(_region, ctx.Surface);
            _linePhase = Random.RangeF(0, 1);
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.3;
        protected override double ReleaseSeconds => 0.25;

        /// <summary>Decay 0..1: creeping loss, hold at total loss, fast recovery.</summary>
        private static float Decay(float p)
        {
            if (p < 0.72f) return EaseIn(p / 0.72f);
            if (p < 0.9f) return 1;
            return 1 - EaseOut((p - 0.9f) / 0.1f);
        }

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var d = Decay(p) * (0.55f + 0.45f * s);
            var r = _region;
            var sig = ctx.Primary;
            var fault = ctx.Secondary;

            // Desaturation: a grey veil plus a darkening that deepens as the signal dies.
            ctx.Add(Quads.Solid(r, Grey, 0.06f + 0.22f * d, 14 * dpi, 0));
            ctx.Add(Quads.Solid(r, Shadow, 0.28f * d * d, 14 * dpi, 0));

            // Dropout blocks: coarser and denser with decay.
            var cell = (4 + (ctx.Get("blockiness", 22) - 4) * d) * dpi;
            ctx.Add(Quads.NoiseBlocks(r, Shadow, Grey, 0.6f * d, cell, 0.06f + 0.42f * d, rm ? 2 : 6 + 8 * d, 0.2f, Seed, t, 0));
            // Snow.
            ctx.Add(Quads.NoiseBlocks(r, White, Grey, 0.12f + 0.3f * d, 2 * dpi, 0.15f + 0.4f * d, rm ? 3 : 24, 0.5f, Seed + 1, t, 0.6f));

            // Horizontal hold lines rolling down through the region.
            for (var i = 0; i < HoldLines; i++)
            {
                var y = r.Y + Wrap((rm ? 0 : t * (0.25f + 0.2f * d)) + _linePhase + i / (float)HoldLines) * r.Height;
                var lh = (2 + 4 * Hash.F(Seed + 2, i)) * dpi;
                ChromaSolid(ctx, new RectF(r.X, y, r.Width, lh), (1 + 3 * d) * dpi, 0.25f + 0.25f * d, fault, sig, 0.18f);
            }

            // Fictional signal meter above the region's top-right corner, draining bar by bar.
            var lit = (int)MathF.Ceiling(MeterBars * (1 - Decay(p)));
            var bw = 5 * dpi;
            var gap = 3 * dpi;
            var mx = r.Right - MeterBars * (bw + gap);
            var baseY = r.Y - 6 * dpi;
            for (var i = 0; i < MeterBars; i++)
            {
                var bh = (6 + 4 * i) * dpi;
                var bar = new RectF(mx + i * (bw + gap), baseY - bh, bw, bh);
                var on = i < lit;
                var blinking = on && i == lit - 1 && lit < MeterBars && !rm && ((int)(t * 3) & 1) == 0;
                if (on && !blinking) ctx.Add(Quads.Solid(bar, lit <= 1 ? fault : sig, 0.75f, 0, 0.5f));
                else ctx.Add(Quads.Frame(bar, Grey, 0.6f, MathF.Max(1, dpi), 0, 0, 0, Seed + 3 + i, t, 0.2f));
            }

            // Calibration plate at total loss.
            if (d > 0.9f)
            {
                var pw = MathF.Min(r.Width * 0.4f, 220 * dpi);
                var ph = pw * 0.55f;
                var plate = new RectF(r.CenterX - pw * 0.5f, r.CenterY - ph * 0.5f, pw, ph);
                var pa = (d - 0.9f) / 0.1f;
                ctx.Add(Quads.Solid(plate, Shadow, 0.55f * pa));
                ctx.Add(Quads.Grid(plate, Grey, 0.6f * pa, 12 * dpi, MathF.Max(1, dpi), 0.15f, rm ? 0 : 3, Seed + 9, t));
                ctx.Add(Quads.Frame(plate, fault, 0.8f * pa, 2 * dpi, 0, 0, 0, Seed + 10, t, 0.5f));
            }

            Brackets(ctx, r.Inflate(3 * dpi, 3 * dpi), 16 * dpi, MathF.Max(1, 2 * dpi), sig, 0.45f);
        }
    }
}
