using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// D2 — neural warning storm. Many short-lived fictional warning tags pop in and out across the display
/// at once, each appearing instantly, glitching and vanishing within a fraction of a second.
/// </summary>
public sealed class WarningStormEffect : EffectDefinition
{
    public const string Id = "warning-storm";
    private static readonly Vector4 TagBg = new(0.03f, 0.005f, 0.012f, 1);

    private static readonly string[] Tags =
    [
        "!! NEURAL DESYNC", "ERR 0X3F", "OPTIC FAULT", "SYNC LOST", "CORTEX 99%", "FIREWALL DOWN", "!! OVERLOAD", "BUFFER OVERRUN",
        "REALITY ERR", "SIGNAL --", "TRACE: NULL", "RETRY", "!! STABILIZE", "MEM FAULT", "I/O BLOCKED", "DESYNC 47MS",
    ];

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "D2",
        Name = "Neural Warning Storm",
        Description = "A burst of short-lived fictional warning tags pops in and out across the display, each glitching for a fraction of a second.",
        Category = EffectCategory.HudCorruption,
        MinInstability = 20,
        Weight = 0.7,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(1.6, 0.4, 6),
            ParameterDescriptor.CooldownParam(12),
            ParameterDescriptor.OpacityParam(0.85),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Warning colour", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Info colour", "#29F3FF"),
            new() { Key = "tags", Label = "Tags", Min = 2, Max = 30, Default = 12, Step = 1, DisplayFormat = "0", Description = "Simultaneous warning slots at full strength." },
            new() { Key = "scale", Label = "Text size", Min = 1, Max = 4, Default = 2, Step = 1, Unit = "×", DisplayFormat = "0", Description = "Font pixel size multiplier." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;

        public Instance(SpawnContext ctx) : base(ctx) => _target = RegionTarget.Pick(ctx, Random, 0.5f, 1f, preferWindows: false);

        protected override double AttackSeconds => 0.01;
        protected override double ReleaseSeconds => 0.05;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var region = _target.Current(ctx);
            var px = MathF.Max(1, MathF.Round(ctx.Get("scale", 2) * ctx.Dpi));
            var slots = Math.Max(1, (int)MathF.Round(ctx.Get("tags", 12) * (0.3f + 0.7f * s) * (float)Math.Clamp(ctx.Quality, 0.4, 1)));
            var t = ctx.ReducedMotion ? ctx.Time * 0.3f : ctx.Time;
            for (var i = 0; i < slots; i++)
            {
                // Each slot cycles with its own period and phase; it is visible for part of each cycle.
                var period = 0.25f + 0.45f * Hash.F(Seed, i);
                var phase = Hash.F(Seed + 1, i) * period;
                var cycle = (int)((t + phase) / period);
                var local = ((t + phase) % period) / period;
                if (local > 0.35f + 0.4f * s) continue;
                var text = Tags[(int)(Hash.F(Seed + 2, i, cycle) * Tags.Length) % Tags.Length];
                var tw = HudText.Width(text.Length, px);
                var th = HudText.Height(px);
                var x = region.X + Hash.F(Seed + 3, i, cycle) * MathF.Max(1, region.Width - tw - 8 * px);
                var y = region.Y + Hash.F(Seed + 4, i, cycle) * MathF.Max(1, region.Height - th - 6 * px);
                var warn = text[0] == '!' || Hash.F(Seed + 5, i, cycle) < 0.5f;
                var color = warn ? ctx.Primary : ctx.Secondary;
                var step = (int)(t * 24);
                var box = new RectF(x - 4 * px, y - 3 * px, tw + 8 * px, th + 6 * px);
                ctx.Add(Quads.Solid(box, TagBg, 0.7f));
                Shapes.Outline(ctx, box, MathF.Max(1, px * 0.5f), color, 0.8f, 0.8f);
                ctx.Add(Quads.Solid(new RectF(box.X, box.Y, 2 * px, box.Height), color, 0.9f, 0, 0.6f));
                HudText.Draw(ctx, text, x, y, px, color, 0.95f, 0.15f + 0.4f * s * local * 2, Seed + i * 13, step, 1, warn ? ctx.Secondary : ctx.Primary);
            }
        }
    }
}
