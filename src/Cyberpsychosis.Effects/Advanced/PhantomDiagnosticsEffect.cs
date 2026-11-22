using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X8 — Phantom Diagnostics. Fictional cyberware diagnostic panels scan in near the display edges: a
/// scrambling title, three meters whose readings drift and spike, and a blinking status word. All wording
/// is invented for this app; nothing imitates a real operating-system or product UI.
/// </summary>
public sealed class PhantomDiagnosticsEffect : EffectDefinition
{
    public const string Id = "phantom-diagnostics";
    private const int MaxPanels = 3;
    private const int Rows = 3;

    // Original, fictional wording only.
    private static readonly string[] Titles = ["NEURAL SYNC", "OPTIC BUS", "CORTEX LOAD", "LIMBIC DRIFT", "SYNAPSE MAP", "CHROME TEMP", "REFLEX LAG", "SIGNAL INTEG"];
    private static readonly string[] Labels = ["NRV", "VIS", "MEM", "REF", "DRF", "LAT", "SYN", "CTX"];
    private static readonly string[] Status = ["FAULT", "RECAL", "DESYNC", "DRIFT", "NOMINAL", "PURGE"];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X8",
        Name = "Phantom Diagnostics",
        Description = "Fictional cyberware diagnostic panels scan in near the edges with scrambling titles, drifting and spiking meters and blinking status words.",
        Category = EffectCategory.HudEffects,
        MinInstability = 10,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(3, 1.5, 8),
            ParameterDescriptor.CooldownParam(10),
            ParameterDescriptor.OpacityParam(0.85),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Alert", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Readout", "#29F3FF"),
            new() { Key = "panels", Label = "Panels", Min = 1, Max = MaxPanels, Default = 2, Step = 1, DisplayFormat = "0", Description = "Number of diagnostic panels." },
            new() { Key = "scramble", Label = "Scramble", Min = 0, Max = 1, Default = 0.35, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How often characters glitch into random symbols (full strength)." },
            new() { Key = "textSize", Label = "Text size", Min = 1, Max = 4, Default = 2, Step = 0.5, Unit = "px", DisplayFormat = "0.0", Description = "Size of one font pixel." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly int _count;
        private readonly Vector2[] _pos = new Vector2[MaxPanels];
        private readonly int[] _title = new int[MaxPanels], _status = new int[MaxPanels];
        private readonly int[] _label = new int[MaxPanels * Rows];
        private readonly float[] _base = new float[MaxPanels * Rows], _rate = new float[MaxPanels * Rows];
        private readonly float _px;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _px = (float)ctx.Config.Get("textSize", 2) * ctx.Surface.DpiScale;
            _count = Math.Clamp((int)ctx.Config.Get("panels", 2), 1, MaxPanels);
            var (w, h) = PanelSize(_px);
            var corner = Random.Next(4);
            for (var i = 0; i < _count; i++)
            {
                // Spread panels over different corners/edges so the centre stays readable.
                var c = (corner + i) % 4;
                var u = (c & 1) == 0 ? Random.RangeF(0.02, 0.25) : Random.RangeF(0.75, 0.98);
                var v = (c & 2) == 0 ? Random.RangeF(0.04, 0.3) : Random.RangeF(0.7, 0.96);
                var r = PlaceInside(b, w, h, u, v);
                _pos[i] = new Vector2(r.X, r.Y);
                _title[i] = Random.Next(Titles.Length);
                _status[i] = Random.Next(Status.Length);
                for (var k = 0; k < Rows; k++)
                {
                    _label[i * Rows + k] = Random.Next(Labels.Length);
                    _base[i * Rows + k] = Random.RangeF(20, 92);
                    _rate[i * Rows + k] = Random.RangeF(0.6, 2.2);
                }
            }
        }

        private static (float W, float H) PanelSize(float px)
            => ((12 * MiniGlyphs.Advance + 4) * px, (8 + Rows * 8 + 8) * px);

        protected override double AttackSeconds => 0.05;
        protected override double ReleaseSeconds => 0.2;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var px = _px;
            var (w, h) = PanelSize(px);
            var scramble = MathUtil.Clamp01(ctx.Get("scramble", 0.35f) * (0.2f + 0.8f * s));
            var step = rm ? 0 : (int)(t * 10);
            var alert = ctx.Primary;
            var read = ctx.Secondary;
            var reveal = rm ? 1 : EaseOut((float)Age / 0.22f); // scan-in

            for (var i = 0; i < _count; i++)
            {
                var x = _pos[i].X;
                var y = _pos[i].Y;
                var visibleH = h * reveal;
                var panel = new RectF(x, y, w, visibleH);
                var hop = rm ? 0 : (Hash.F(Seed + 9, i, step / 3) < 0.08f * s ? Hash.S(Seed + 10, i, step) * 6 * px : 0); // rare sideways glitch
                panel = panel.Offset(hop, 0);
                x += hop;

                ctx.Add(Quads.Solid(panel, Shadow, 0.5f));
                ctx.Add(Quads.Frame(panel, read, 0.6f, MathF.Max(1, px * 0.5f), 0, 0, 0, Seed + i, t, 0.5f));
                if (visibleH < 8 * px) continue;

                // Header: alert bar + scrambling title.
                ctx.Add(Quads.Solid(new RectF(x, y, w, 7 * px), alert, 0.3f, 0, 0.4f));
                MiniGlyphs.Text(ctx, Titles[_title[i]], x + 2 * px, y + px, px, White, 0.85f, 0.5f, Seed + 20 + i, step, scramble);

                // Meters.
                for (var k = 0; k < Rows; k++)
                {
                    var ry = y + (9 + k * 8) * px;
                    if (ry + 6 * px > y + visibleH) break;
                    var idx = i * Rows + k;
                    var value = _base[idx] + (rm ? 0 : MathF.Sin(t * _rate[idx] + idx) * 9);
                    if (!rm && Hash.F(Seed + 30, idx, step / 2) < 0.06f + 0.12f * s) value = Hash.F(Seed + 31, idx, step) < 0.5f ? 99 : 3; // spike
                    value = Math.Clamp(value, 0, 99);
                    var hot = value > 85;
                    MiniGlyphs.Text(ctx, Labels[_label[idx]], x + 2 * px, ry, px, read, 0.8f, 0.5f, Seed + 40 + idx, step, scramble * 0.5f);
                    var barX = x + 15 * px;
                    var barW = w - 33 * px;
                    var bar = new RectF(barX, ry + px, barW, 3 * px);
                    ctx.Add(Quads.Frame(bar, read, 0.45f, MathF.Max(1, px * 0.5f), 0, 0, 0, Seed + 50 + idx, t, 0.4f));
                    ctx.Add(Quads.Solid(new RectF(barX, ry + px, barW * value / 100f, 3 * px), hot ? alert : read, 0.65f, 0, 0.5f));
                    var nx = barX + barW + 2 * px;
                    MiniGlyphs.Number(ctx, (int)value, 2, nx, ry, px, hot ? alert : White, 0.85f, 0.5f);
                    MiniGlyphs.Glyph(ctx, '%', nx + 2 * MiniGlyphs.Advance * px, ry, px, read, 0.7f, 0.5f);
                }

                // Status word, blinking unless reduced motion.
                var sy = y + (9 + Rows * 8) * px;
                if (sy + 5 * px <= y + visibleH && (rm || ((int)(t * 2.5f) & 1) == 0))
                    MiniGlyphs.Text(ctx, Status[_status[i]], x + 2 * px, sy, px, Status[_status[i]] == "NOMINAL" ? read : alert, 0.85f, 0.5f, Seed + 60 + i, step, scramble * 0.5f);
            }
        }
    }
}
