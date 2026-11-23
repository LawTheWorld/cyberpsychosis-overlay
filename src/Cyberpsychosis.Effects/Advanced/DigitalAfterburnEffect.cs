using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X21 — Digital Afterburn. Small shapes (frames, brackets, bars, fictional tags) flash briefly and leave a
/// burned-in afterimage in the complementary channel that lingers, drifts, smears into a motion streak and
/// decays. Flashes are small and short; the burn-in is dim — a retinal ghost, not a strobe.
/// </summary>
public sealed class DigitalAfterburnEffect : EffectDefinition
{
    public const string Id = "digital-afterburn";
    private const int MaxSpots = 10;
    private static readonly string[] Tags = ["SYNC", "LINK", "ERR", "0XFF", "NULL", "CORE", "BURN", "RECAL"];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X21",
        Name = "Digital Afterburn",
        Description = "Small shapes flash and leave burned-in afterimages in the opposite channel that linger, drift and smear into streaks before decaying.",
        Category = EffectCategory.NeuralHallucinations,
        MinInstability = 10,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(2),
            ParameterDescriptor.DurationParam(2.6, 1, 6),
            ParameterDescriptor.CooldownParam(8),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Burn A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Burn B", "#29F3FF"),
            new() { Key = "spots", Label = "Burn spots", Min = 1, Max = MaxSpots, Default = 5, Step = 1, DisplayFormat = "0", Description = "Number of shapes that flash and burn in." },
            new() { Key = "smear", Label = "Smear length", Min = 0, Max = 400, Default = 140, Step = 10, Unit = "px", DisplayFormat = "0", Description = "How far the afterimage smears while it decays." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF[] _spot = new RectF[MaxSpots];
        private readonly float[] _at = new float[MaxSpots];
        private readonly byte[] _kind = new byte[MaxSpots];
        private readonly byte[] _dir = new byte[MaxSpots];
        private readonly int _count;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var dpi = ctx.Surface.DpiScale;
            _count = Math.Clamp((int)ctx.Config.Get("spots", 5), 1, MaxSpots);
            for (var i = 0; i < _count; i++)
            {
                _kind[i] = (byte)Random.Next(4);
                var w = (_kind[i] == 3 ? Random.RangeF(90, 160) : Random.RangeF(50, 220)) * dpi;
                var h = (_kind[i] == 2 ? Random.RangeF(6, 14) : _kind[i] == 3 ? 21 : Random.RangeF(30, 120)) * dpi;
                _spot[i] = PlaceInside(b, w, h, Random.RangeF(0.05, 0.95), Random.RangeF(0.05, 0.95));
                _at[i] = i == 0 ? 0 : Random.RangeF(0, 0.35);
                _dir[i] = (byte)Random.Next(4);
            }
        }

        protected override double AttackSeconds => 0.01;
        protected override double ReleaseSeconds => 0.6;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var dur = (float)Duration;
            var rm = ctx.ReducedMotion;
            var smear = ctx.Get("smear", 140) * dpi * (0.4f + 0.6f * s);
            var echoes = Math.Max(1, (int)MathF.Round(4 * (float)ctx.Temporal));

            for (var i = 0; i < _count; i++)
            {
                var age = t - _at[i] * dur;
                if (age < 0) continue;
                var r = _spot[i];
                var flashColor = (i & 1) == 0 ? ctx.Primary : ctx.Secondary;
                var burnColor = (i & 1) == 0 ? ctx.Secondary : ctx.Primary;

                // Flash: 60 ms, small area, bright core + channel colour.
                if (age < 0.06f)
                {
                    var k = 1 - age / 0.06f;
                    DrawShape(ctx, _kind[i], r, White, 0.75f * k, i, 0.8f);
                    DrawShape(ctx, _kind[i], r.Inflate(2 * dpi, 2 * dpi), flashColor, 0.5f * k, i, 1f);
                    continue;
                }

                // Burn-in: complementary ghost decaying exponentially, drifting and smearing.
                var life = age - 0.06f;
                var decay = MathF.Exp(-life * (1.1f - 0.5f * s));
                var drift = rm ? 0 : EaseOut(life / (dur * 0.8f));
                var len = smear * drift;
                Vector2 d = _dir[i] switch { 0 => new(1, 0), 1 => new(-1, 0), 2 => new(0, 1), _ => new(0, -1) };
                var ghost = r.Offset(d.X * len * 0.35f, d.Y * len * 0.35f);
                var jitter = rm ? 0 : Hash.S(Seed + i, (int)(t * 18)) * 1.5f * dpi;
                DrawShape(ctx, _kind[i], ghost.Offset(jitter, 0), burnColor, 0.7f * decay, i, 1f);

                // Smear: a streak trailing the ghost, plus stepped echo copies (temporal detail).
                if (len > 2)
                {
                    var sr = _dir[i] switch
                    {
                        0 => new RectF(ghost.X - len, ghost.Y, len + ghost.Width * 0.3f, ghost.Height),
                        1 => new RectF(ghost.Right - ghost.Width * 0.3f, ghost.Y, len + ghost.Width * 0.3f, ghost.Height),
                        2 => new RectF(ghost.X, ghost.Y - len, ghost.Width, len + ghost.Height * 0.3f),
                        _ => new RectF(ghost.X, ghost.Bottom - ghost.Height * 0.3f, ghost.Width, len + ghost.Height * 0.3f),
                    };
                    ctx.Add(Quads.Streak(sr, burnColor, flashColor, 0.4f * decay, (Quads.StreakDir)_dir[i], 0.92f, 2.5f * dpi, 0.35f, Seed + 50 + i, t));
                    for (var e = 1; e <= echoes; e++)
                    {
                        var f = e / (float)(echoes + 1);
                        DrawShape(ctx, _kind[i], ghost.Offset(-d.X * len * f, -d.Y * len * f), burnColor, 0.22f * decay * (1 - f), i, 1f);
                    }
                }
            }
        }

        private void DrawShape(EffectRenderContext ctx, int kind, in RectF r, Vector4 c, float a, int i, float additive)
        {
            var dpi = ctx.Dpi;
            switch (kind)
            {
                case 0: ctx.Add(Quads.Frame(r, c, a, MathF.Max(1, 2 * dpi), 0, 0, 0, Seed + i, 0, additive)); break;
                case 1: Brackets(ctx, r, MathF.Min(r.Width, r.Height) * 0.35f, MathF.Max(1, 2 * dpi), c, a); break;
                case 2: ctx.Add(Quads.Solid(r, c, a * 0.8f, 1.5f * dpi, additive)); break;
                default:
                    var tag = Tags[(Seed + i) % Tags.Length];
                    var px = MathF.Max(1, MathF.Floor(r.Height / 7f));
                    HudText.Draw(ctx, tag, r.X, r.Y, px, c, a, 0, Seed + i, 0);
                    break;
            }
        }
    }
}
