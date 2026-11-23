using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X17 — Cyberware Feedback. A video-feedback tunnel: nested frames recede into a drifting spiral and flow
/// inward continuously, alternating channel colours, while a howl waveform swells beneath and a fictional gain
/// readout climbs. At the peak the loop clips (slice bursts across the tunnel) and then cuts out.
/// </summary>
public sealed class CyberwareFeedbackEffect : EffectDefinition
{
    public const string Id = "cyberware-feedback";
    private const int MaxFrames = 16, Bars = 48;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X17",
        Name = "Cyberware Feedback",
        Description = "A feedback tunnel: nested frames spiral inward and flow continuously while a howl waveform swells and the gain readout climbs until the loop clips and cuts out.",
        Category = EffectCategory.HudCorruption,
        MinInstability = 15,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(1.2),
            ParameterDescriptor.DurationParam(2.2, 1, 5),
            ParameterDescriptor.CooldownParam(12),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Loop A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Loop B", "#29F3FF"),
            new() { Key = "depth", Label = "Tunnel depth", Min = 4, Max = MaxFrames, Default = 10, Step = 1, DisplayFormat = "0", Description = "Nested frames in the tunnel (scaled by render detail)." },
            new() { Key = "size", Label = "Size", Min = 0.15, Max = 0.6, Default = 0.42, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Outer frame width relative to the display." },
            new() { Key = "twist", Label = "Spiral twist", Min = 0, Max = 1, Default = 0.5, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How far each nested frame drifts off-centre." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _outer;
        private readonly bool _large;
        private readonly float _phase0;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var w = b.Width * (float)ctx.Config.Get("size", 0.42);
            var h = MathF.Min(w * 0.62f, b.Height * 0.8f);
            _outer = PlaceInside(b, w, h, Random.RangeF(0.1, 0.9), Random.RangeF(0.15, 0.85));
            _large = IsLarge(_outer, ctx.Surface);
            _phase0 = Random.RangeF(0, MathF.Tau);
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.15;
        protected override double ReleaseSeconds => 0.08;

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
            var gain = EaseIn(p / 0.8f);
            var clipping = p > 0.72f;

            var depth = Math.Clamp((int)MathF.Round(ctx.Get("depth", 10) * (float)Math.Clamp(ctx.Quality, 0.4, 1)), 3, MaxFrames);
            var twist = ctx.Get("twist", 0.5f);
            var flow = rm ? 0 : AdvancedDraw.Wrap(t * (0.6f + 1.4f * gain));
            var k = 0.8f;
            var thick = MathF.Max(1, 2.2f * dpi);
            for (var i = depth - 1; i >= 0; i--)
            {
                var level = i + flow;
                var scale = MathF.Pow(k, level);
                var ang = _phase0 + level * (0.5f + 0.7f * twist) + (rm ? 0 : t * 0.8f);
                var drift = (1 - scale) * twist * 0.35f;
                var cx = _outer.CenterX + MathF.Cos(ang) * _outer.Width * drift;
                var cy = _outer.CenterY + MathF.Sin(ang) * _outer.Height * drift;
                var w = _outer.Width * scale;
                var h = _outer.Height * scale;
                var fr = new RectF(cx - w * 0.5f, cy - h * 0.5f, w, h);
                var fade = (1 - i / (float)depth) * MathF.Min(1, (1 - flow) + i) * (i == 0 ? flow < 0.5f ? 1 : 2 - 2 * flow : 1);
                var c = (i % 3) switch { 0 => fa, 1 => fb, _ => White };
                if (clipping && !rm) fr = fr.Offset(Hash.S(Seed + 1, i, step) * 4 * dpi, 0);
                ctx.Add(Quads.Frame(fr, c, (0.5f + 0.45f * gain) * fade, thick, i > depth / 2 ? 0 : 10 * dpi, 0.25f, rm ? 0 : 8, Seed + 2 + i, t, 1f));
            }
            // Bright core at the vanishing point.
            var vp = new Vector2(_outer.CenterX, _outer.CenterY);
            var cr = (6 + 12 * gain) * dpi;
            ctx.Add(Quads.Ring(new RectF(vp.X - cr * 2, vp.Y - cr * 2, cr * 4, cr * 4), White, fa, 0.5f * gain, cr, 2 * dpi, 0.2f, Seed + 30, t, 0.9f));

            // Clipping bursts: slice fields tear across the tunnel.
            if (clipping)
                ctx.Add(Quads.Slices(_outer, fa, fb, 0.65f, MathF.Max(1, 2.5f * dpi), 0.3f + 0.3f * s, 30 * dpi * s, rm ? 0 : 20, Seed + 40, step));

            // Howl waveform under the tunnel, amplitude rising with the gain.
            var wy = _outer.Bottom + 14 * dpi;
            var bw = _outer.Width / Bars;
            var amp = (4 + 26 * gain * (0.5f + 0.5f * s)) * dpi;
            var bars = Math.Max(12, (int)(Bars * Math.Clamp(ctx.Quality, 0.5, 1)));
            bw = _outer.Width / bars;
            for (var j = 0; j < bars; j++)
            {
                var ph = j * 0.55f + (rm ? 0 : t * 22);
                var v = MathF.Abs(MathF.Sin(ph) * (0.6f + 0.4f * MathF.Sin(ph * 0.31f + 1.3f)));
                if (clipping) v = MathF.Min(1, v * 1.6f);
                var bh = MathF.Max(dpi, v * amp);
                ctx.Add(Quads.Solid(new RectF(_outer.X + j * bw, wy + amp - bh, MathF.Max(1, bw - dpi), bh * 2), v > 0.85f && clipping ? fa : fb, 0.55f, 0, 0.7f));
            }

            // Gain readout.
            var px = MathF.Max(1, MathF.Round(1.6f * dpi));
            HudText.Draw(ctx, clipping ? "LOOP CLIP" : "FEEDBACK", _outer.X, _outer.Y - HudText.Height(px) - 6 * dpi, px, clipping ? fa : White, 0.75f, clipping ? 0.2f : 0, Seed + 50, step);
            HudText.DrawNumber(ctx, (int)(gain * 120), 3, _outer.Right - HudText.Width(5, px), _outer.Y - HudText.Height(px) - 6 * dpi, px, clipping ? fa : fb, 0.75f, 0, Seed + 51, step);
            HudText.Draw(ctx, "DB", _outer.Right - HudText.Width(2, px), _outer.Y - HudText.Height(px) - 6 * dpi, px, fb, 0.6f, 0, Seed + 52, 0);
        }
    }
}
