using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X9 — Ghost Signals. Faint oscilloscope-like traces drift across a display: dotted waveforms whose
/// amplitude beats in and out against each other, over one or two very soft interference bands rolling
/// slowly. Low contrast by design; the bands are large-area (flash token, slow fades, opacity cap).
/// </summary>
public sealed class GhostSignalsEffect : EffectDefinition
{
    public const string Id = "ghost-signals";
    private const int MaxWaves = 4;
    private const int Points = 120;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X9",
        Name = "Ghost Signals",
        Description = "Faint dotted waveforms drift across the display, beating in and out against each other over soft rolling interference bands.",
        Category = AdvancedCategories.Interference,
        ScreenWide = true,
        // Eligible by default (all effects are); official presets still choose their own set (LOW has no screen-wide effects).
        MinInstability = 0,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.4),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(5, 2, 12),
            ParameterDescriptor.CooldownParam(15),
            ParameterDescriptor.OpacityParam(0.6),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Trace A", "#29F3FF"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Trace B", "#FF2A4D"),
            new() { Key = "waves", Label = "Waveforms", Min = 1, Max = MaxWaves, Default = 3, Step = 1, DisplayFormat = "0", Description = "Number of interfering traces." },
            new() { Key = "amplitude", Label = "Amplitude", Min = 5, Max = 120, Default = 40, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Peak height of the traces (full strength)." },
            new() { Key = "bands", Label = "Bands", Min = 0, Max = 2, Default = 1, Step = 1, DisplayFormat = "0", Description = "Soft interference bands behind the traces." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly float[] _baseY = new float[MaxWaves], _k = new float[MaxWaves], _v = new float[MaxWaves],
                                 _beat = new float[MaxWaves], _phase = new float[MaxWaves];
        private readonly float[] _bandC = new float[2], _bandV = new float[2];

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var centre = Random.RangeF(0.25, 0.75);
            for (var i = 0; i < MaxWaves; i++)
            {
                _baseY[i] = b.Y + (centre + Random.RangeF(-0.12, 0.12)) * b.Height;
                _k[i] = MathF.Tau / (Random.RangeF(180, 520) * ctx.Surface.DpiScale);
                _v[i] = Random.RangeF(0.6, 2.2) * Random.Sign();
                _beat[i] = Random.RangeF(0.25, 0.9);
                _phase[i] = Random.RangeF(0, MathF.Tau);
            }
            for (var i = 0; i < 2; i++)
            {
                _bandC[i] = Random.RangeF(0.1, 0.9);
                _bandV[i] = Random.RangeF(0.02, 0.06) * Random.Sign();
            }
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.8;
        protected override double ReleaseSeconds => 1.0;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var rm = ctx.ReducedMotion;
            var t = rm ? 0 : ctx.Time;
            var waves = Math.Clamp((int)ctx.Get("waves", 3), 1, MaxWaves);
            var bands = Math.Clamp((int)ctx.Get("bands", 1), 0, 2);
            var amp = ctx.Get("amplitude", 40) * dpi * (0.4f + 0.6f * s);

            for (var i = 0; i < bands; i++)
            {
                var c = Wrap(_bandC[i] + _bandV[i] * t);
                ctx.Add(Quads.SoftBand(b, ctx.Primary, ctx.Secondary, 0.12f + 0.12f * s, c, 0.05f + 0.04f * s, false, 0.5f, Seed + i, ctx.Time, 0.5f));
            }

            var dot = MathF.Max(1.5f, 2.2f * dpi);
            var spacing = b.Width / Points;
            for (var w = 0; w < waves; w++)
            {
                var col = (w & 1) == 0 ? ctx.Primary : ctx.Secondary;
                var beat = 0.35f + 0.65f * MathF.Abs(MathF.Sin(t * _beat[w] + _phase[w]));
                for (var j = 0; j < Points; j++)
                {
                    var x = b.X + (j + 0.5f) * spacing;
                    // Two incommensurate sines: the trace never repeats exactly.
                    var y = _baseY[w] + amp * beat * (MathF.Sin(x * _k[w] + t * _v[w] + _phase[w]) * 0.75f
                                                      + MathF.Sin(x * _k[w] * 2.7f - t * _v[w] * 1.3f) * 0.25f);
                    // Fade the trace out toward both screen edges.
                    var edge = MathF.Min(1, MathF.Min(j, Points - 1 - j) / 12f);
                    ctx.Add(Quads.Solid(new RectF(x - dot / 2, y - dot / 2, dot, dot), col, (0.35f + 0.3f * s) * edge, 0, 0.8f));
                }
            }
        }
    }
}
