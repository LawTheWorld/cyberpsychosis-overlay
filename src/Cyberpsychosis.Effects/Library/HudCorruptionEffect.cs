using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// D1 — HUD corruption. A fictional cyberware diagnostic panel boots up, malfunctions (glyph corruption,
/// split-channel text, slice displacement, collapsing readouts) and shuts off like a dying display.
/// All text and labels are invented for this app.
/// </summary>
public sealed class HudCorruptionEffect : EffectDefinition
{
    public const string Id = "hud-corruption";
    private static readonly Vector4 PanelBg = new(0.02f, 0.015f, 0.03f, 1);

    internal static readonly string[] Headers =
    [
        "NEURAL LINK DIAG", "OCULAR FEED", "SENSORY BUS 03", "MOTOR CORTEX I/O", "LIMBIC FIREWALL", "SYNAPSE MAP", "OPTIC RELAY 7",
    ];
    internal static readonly string[] Labels = ["SYNC", "COHERENCE", "SIGNAL", "INTEGRITY", "BUFFER", "LATENCY", "FIREWALL", "CORTEX LOAD"];
    internal static readonly string[] Warnings =
    [
        "WARNING: NEURAL DESYNC", "OPTIC FEED CORRUPTED", "CORTEX OVERLOAD", "SIGNAL INTEGRITY LOST", "CANNOT VERIFY REALITY",
        "MEMORY SECTOR FAULT", "FIREWALL BREACH", "REALITY BUFFER OVERRUN", "SENSORY MISMATCH",
    ];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "D1",
        Name = "HUD Corruption",
        Description = "A fictional cyberware diagnostic panel boots, malfunctions — corrupted glyphs, split-channel text, collapsing readouts — and dies.",
        Category = EffectCategory.HudCorruption,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(2),
            ParameterDescriptor.DurationParam(2.4, 0.8, 8),
            ParameterDescriptor.CooldownParam(8),
            ParameterDescriptor.OpacityParam(0.85),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Alert colour", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Readout colour", "#29F3FF"),
            new() { Key = "scale", Label = "Text size", Min = 1, Max = 5, Default = 2, Step = 1, Unit = "×", DisplayFormat = "0", Description = "Font pixel size multiplier." },
            new() { Key = "corruption", Label = "Corruption", Default = 0.5, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How badly the panel malfunctions at full strength." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly string _header;
        private readonly string _warning;
        private readonly int _l1, _l2, _l3;
        private readonly int _v1, _v2, _v3;
        private readonly bool _anchorRight;
        private readonly RegionTarget _target;
        private readonly float _rx, _ry;
        private readonly uint _hex;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _header = Headers[Random.Next(Headers.Length)];
            _warning = Warnings[Random.Next(Warnings.Length)];
            _l1 = Random.Next(Labels.Length);
            _l2 = (_l1 + 1 + Random.Next(Labels.Length - 1)) % Labels.Length;
            _l3 = (_l2 + 1 + Random.Next(Labels.Length - 2)) % Labels.Length;
            _v1 = 20 + Random.Next(80);
            _v2 = Random.Next(100);
            _v3 = Random.Next(100);
            _anchorRight = Random.Chance(0.5);
            _target = RegionTarget.Pick(ctx, Random, 0.3f, 0.8f);
            _rx = Random.RangeF(0, 1);
            _ry = Random.RangeF(0, 1);
            _hex = (uint)Random.Next(int.MaxValue);
        }

        protected override double AttackSeconds => 0.02;
        protected override double ReleaseSeconds => 0.05;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var px = MathF.Max(1, MathF.Round(ctx.Get("scale", 2) * ctx.Dpi));
            var lineH = (PixelFont.Rows + 4) * px;
            var panelW = HudText.Width(24, px) + 16 * px;
            var panelH = lineH * 6 + 10 * px;
            var region = _target.Current(ctx);
            var surf = ctx.Surface.Bounds;

            // Position: inside a window near a corner, or anywhere in a synthetic region; kept on screen.
            float x, y;
            if (_target.IsWindow)
            {
                x = _anchorRight ? region.Right - panelW - 12 * px : region.X + 12 * px;
                y = region.Y + 18 * px + _ry * MathF.Max(0, region.Height * 0.5f - panelH);
            }
            else
            {
                x = region.X + _rx * MathF.Max(0, region.Width - panelW);
                y = region.Y + _ry * MathF.Max(0, region.Height - panelH);
            }
            x = Math.Clamp(x, surf.X, MathF.Max(surf.X, surf.Right - panelW));
            y = Math.Clamp(y, surf.Y, MathF.Max(surf.Y, surf.Bottom - panelH));

            var p = (float)Progress;
            var step = ctx.ReducedMotion ? 0 : (int)(ctx.Time * 20);
            // Corruption builds over the lifetime with sudden spikes.
            var baseCorrupt = ctx.Get("corruption", 0.5) * (0.3f + 0.7f * s);
            var spike = Hash.F(Seed, step / 2) < 0.12f + 0.25f * s ? 0.5f : 0f;
            var corrupt = Math.Clamp(baseCorrupt * (0.2f + 1.1f * p) + spike, 0, 1);

            // Boot (scale in from a line) and shutdown (collapse to a line).
            var open = p < 0.08f ? p / 0.08f : p > 0.9f ? (1 - p) / 0.1f : 1f;
            var h = MathF.Max(2 * px, panelH * open);
            var top = y + (panelH - h) * 0.5f;
            var panel = new RectF(x, top, panelW, h);
            ctx.Add(Quads.Solid(panel, PanelBg, 0.72f));
            Shapes.Outline(ctx, panel, MathF.Max(1, px * 0.5f), ctx.Secondary, 0.55f, 0.8f);
            Shapes.Brackets(ctx, panel.Inflate(2 * px, 2 * px), 8 * px, px, ctx.Primary, 0.9f, 0.8f);
            if (open < 0.95f) return;

            var cyan = ctx.Secondary;
            var red = ctx.Primary;
            var tx = x + 8 * px;
            var ty = y + 6 * px;
            // Slice displacement: whole text rows jump sideways during spikes.
            float Row(int i) => spike > 0 && Hash.F(Seed + 9, i, step) < 0.5f ? Hash.S(Seed + 10, i, step) * 10 * px : 0;

            var reveal = Math.Clamp((p - 0.08f) / 0.12f, 0, 1);
            HudText.Draw(ctx, _header, tx + Row(0), ty, px, red, 0.95f, corrupt * 0.6f, Seed, step, reveal, cyan);
            ctx.Add(Quads.Solid(new RectF(tx, ty + lineH - 3 * px, panelW - 16 * px, MathF.Max(1, px * 0.5f)), red, 0.6f, 0, 0.8f));

            DrawReadout(ctx, Labels[_l1], _v1, 0, tx + Row(1), ty + lineH * 1.2f, px, cyan, red, corrupt, step, reveal);
            DrawReadout(ctx, Labels[_l2], _v2, 1, tx + Row(2), ty + lineH * 2.2f, px, cyan, red, corrupt, step, reveal);
            DrawReadout(ctx, Labels[_l3], _v3, 2, tx + Row(3), ty + lineH * 3.2f, px, cyan, red, corrupt, step, reveal);

            // Hex dump line.
            var hy = ty + lineH * 4.2f;
            HudText.Draw(ctx, "0X", tx + Row(4), hy, px, cyan, 0.5f, corrupt, Seed + 20, step, reveal);
            HudText.DrawHex(ctx, _hex ^ (uint)(step * 2654435761u), 8, tx + Row(4) + HudText.Width(3, px), hy, px, cyan, 0.5f, corrupt, Seed + 21, step);
            HudText.DrawHex(ctx, (uint)Hash.U((uint)(Seed + step)), 8, tx + Row(4) + HudText.Width(12, px), hy, px, cyan, 0.4f, corrupt, Seed + 22, step);

            // Warning line, blinking at ≤ 2 Hz (small area).
            var blink = ctx.ReducedMotion || ((int)(ctx.Time * 4) & 1) == 0;
            if (blink && p > 0.25f)
            {
                var wy = ty + lineH * 5.1f;
                var wx = tx + Row(5);
                if (spike > 0)
                {
                    // Split-channel ghost copies during spikes.
                    HudText.Draw(ctx, _warning, wx + 2 * px, wy, px, red, 0.4f, corrupt, Seed + 30, step);
                    HudText.Draw(ctx, _warning, wx - 2 * px, wy, px, cyan, 0.4f, corrupt, Seed + 31, step);
                }
                HudText.Draw(ctx, _warning, wx, wy, px, red, 0.95f, corrupt * 0.8f, Seed + 32, step, 1, cyan);
            }
        }

        private void DrawReadout(EffectRenderContext ctx, string label, int value, int row, float x, float y, float px,
                                 Vector4 cyan, Vector4 red, float corrupt, int step, float reveal)
        {
            HudText.Draw(ctx, label, x, y, px, cyan, 0.85f, corrupt * 0.5f, Seed + 40 + row, step, reveal);
            // The value drifts and occasionally collapses to garbage.
            var drift = (int)(Hash.S(Seed + 50 + row, step / 3) * 12 * corrupt);
            var v = Math.Clamp(value + drift - (int)(Progress * 40 * corrupt), 0, 99);
            var vx = x + HudText.Width(12, px);
            HudText.DrawNumber(ctx, v, 2, vx, y, px, v < 30 ? red : cyan, 0.9f, corrupt, Seed + 60 + row, step);
            HudText.Draw(ctx, "%", vx + HudText.Width(2, px) + px, y, px, cyan, 0.6f, 0, 0, 0);
            // Segment bar.
            var bx = vx + HudText.Width(4, px);
            var segs = 8;
            var lit = (int)MathF.Round(v / 100f * segs);
            var segW = 3 * px;
            for (var i = 0; i < segs; i++)
            {
                var on = i < lit && Hash.F(Seed + 70 + row, i, step) > corrupt * 0.3f;
                ctx.Add(Quads.Solid(new RectF(bx + i * (segW + px), y + px, segW, 5 * px), on ? (v < 30 ? red : cyan) : cyan, on ? 0.85f : 0.15f, 0, 0.6f));
            }
        }
    }
}
