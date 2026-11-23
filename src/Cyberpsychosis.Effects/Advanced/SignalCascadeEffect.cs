using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X18 — Signal Cascade. Corruption falls down a column band by band, each band triggering the next with a
/// shrinking delay (the cascade accelerates): a bright leading edge, then torn slice data and macroblocks that
/// decay. It crashes at the bottom in a burst of noise and opposing streaks, then clears from the bottom up.
/// </summary>
public sealed class SignalCascadeEffect : EffectDefinition
{
    public const string Id = "signal-cascade";
    private const int MaxBands = 16;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X18",
        Name = "Signal Cascade",
        Description = "Corruption falls down a column band by band, accelerating as each band triggers the next, crashes at the bottom in noise and streaks, then clears from the bottom up.",
        Category = EffectCategory.DigitalInterference,
        MinInstability = 15,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.6),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(1.8, 0.8, 4),
            ParameterDescriptor.CooldownParam(10),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Signal A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Signal B", "#29F3FF"),
            new() { Key = "bands", Label = "Bands", Min = 4, Max = MaxBands, Default = 10, Step = 1, DisplayFormat = "0", Description = "Corrupted bands in the cascade." },
            new() { Key = "width", Label = "Column width", Min = 0.15, Max = 0.9, Default = 0.45, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Width of the cascading column relative to the display." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _col;
        private readonly int _bands;
        private readonly float[] _start = new float[MaxBands];

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var w = b.Width * (float)ctx.Config.Get("width", 0.45) * Random.RangeF(0.85, 1.1);
            var h = b.Height * Random.RangeF(0.5, 0.85);
            _col = PlaceInside(b, w, h, Random.RangeF(0, 1), Random.RangeF(0, 1));
            _bands = Math.Clamp((int)ctx.Config.Get("bands", 10), 4, MaxBands);
            // Bands (and the crash strip) are column-wide: large-area when one band exceeds the threshold.
            _large = _col.Width * 1.2f * MathF.Max(_col.Height / _bands, 40 * ctx.Surface.DpiScale) / MathF.Max(1, ctx.Surface.Area) > Core.Safety.SafetyLimits.LargeAreaFraction;
            // Accelerating fall: band i starts at sum of shrinking delays (normalised so the last starts at 0.55).
            var acc = 0f;
            for (var i = 0; i < _bands; i++) { _start[i] = acc; acc += MathF.Pow(0.82f, i); }
            var last = _start[_bands - 1];
            for (var i = 0; i < _bands; i++) _start[i] = _start[i] / MathF.Max(1e-3f, last) * 0.55f;
        }

        private readonly bool _large;
        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.01;
        protected override double ReleaseSeconds => 0.12;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var step = rm ? 0 : (int)(t * 22);
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var bandH = _col.Height / _bands;
            var rowPx = MathF.Max(1, (3f - (float)ctx.Quality) * dpi);
            var shift = (10 + 40 * s) * dpi;

            for (var i = 0; i < _bands; i++)
            {
                var since = p - _start[i];
                if (since < 0) break;
                // Clear bottom-up after 0.8.
                var clearAt = 0.8f + (1 - i / (float)_bands) * 0.15f;
                if (p > clearAt) continue;
                var y = _col.Y + i * bandH;
                var jx = rm ? 0 : Hash.S(Seed + 1, i, step) * shift * 0.3f;
                var band = new RectF(_col.X + jx, y, _col.Width, bandH - dpi);
                var fresh = MathF.Max(0, 1 - since / 0.06f);
                var decay = 0.55f + 0.45f * MathF.Exp(-since * 6);

                // Leading edge flash (thin line, short).
                if (fresh > 0) ctx.Add(Quads.Solid(new RectF(band.X, band.Y, band.Width, MathF.Max(1, 2 * dpi)), White, 0.8f * fresh, 0, 1f));
                ctx.Add(Quads.Solid(band, Shadow, 0.3f * decay, dpi));
                ctx.Add(Quads.Slices(band, fa, fb, 0.7f * decay, rowPx, 0.3f + 0.35f * s, shift, rm ? 0 : 18, Seed + 10 + i, step));
                if (Hash.F(Seed + 2, i) < 0.5f)
                {
                    var bw = band.Width * (0.2f + 0.4f * Hash.F(Seed + 3, i));
                    var bx = band.X + Hash.F(Seed + 4, i, step / 3) * (band.Width - bw);
                    ctx.Add(Quads.CodecBlocks(new RectF(bx, band.Y, bw, band.Height), fa, fb, 0.5f * decay, MathF.Max(3, 6 * dpi), 0.5f, rm ? 0 : 12, 0.5f, Seed + 20 + i, t));
                }
            }

            // Crash at the bottom once the last band has landed.
            var crash = p - _start[_bands - 1];
            if (crash > 0 && p < 0.9f)
            {
                var k = MathF.Exp(-crash * 5);
                var cy = _col.Bottom;
                var ch = (14 + 26 * s) * dpi;
                ctx.Add(Quads.NoiseBlocks(new RectF(_col.X - _col.Width * 0.1f, cy - ch * 0.5f, _col.Width * 1.2f, ch), fa, fb, 0.65f * k, MathF.Max(2, 3 * dpi), 0.35f + 0.3f * s, rm ? 0 : 24, 0.5f, Seed + 40, t));
                var len = _col.Width * (0.4f + 0.8f * (1 - k));
                var sh = 3 * dpi;
                ctx.Add(Quads.Streak(new RectF(_col.CenterX, cy - sh, len, sh * 2), fa, fb, 0.6f * k, Quads.StreakDir.Right, 0.97f, 3 * dpi, 0.2f, Seed + 41, t));
                ctx.Add(Quads.Streak(new RectF(_col.CenterX - len, cy - sh, len, sh * 2), fb, fa, 0.6f * k, Quads.StreakDir.Left, 0.97f, 3 * dpi, 0.2f, Seed + 42, t));
            }
        }
    }
}
