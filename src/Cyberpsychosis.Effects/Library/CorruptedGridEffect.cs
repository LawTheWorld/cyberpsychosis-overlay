using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Library;

/// <summary>B4 — an unstable cybernetic calibration grid with corner brackets and a scanning sweep.</summary>
public sealed class CorruptedGridEffect : EffectDefinition
{
    public const string Id = "corrupted-grid";

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "B4",
        Name = "Corrupted Grid",
        Description = "A calibration grid flickers into existence with missing segments, corner brackets and a scanning sweep.",
        Category = EffectCategory.DesktopInterference,
        MinInstability = 15,
        Weight = 0.8,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(1.5),
            ParameterDescriptor.DurationParam(2.4, 0.5, 8),
            ParameterDescriptor.CooldownParam(15),
            ParameterDescriptor.OpacityParam(0.6),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Grid", "#29F3FF"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Brackets", "#FF2A4D"),
            new() { Key = "cell", Label = "Cell size", Min = 16, Max = 96, Default = 40, Step = 1, Unit = "px", DisplayFormat = "0" },
            new() { Key = "coverage", Label = "Coverage", Min = 0.15, Max = 0.8, Default = 0.35, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "Grid width as a fraction of the display." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF _region;
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            var cov = (float)ctx.Config.Get("coverage", 0.35);
            var w = b.Width * cov * Random.RangeF(0.85, 1.15);
            var h = MathF.Min(b.Height * 0.9f, w * Random.RangeF(0.45, 0.8));
            w = MathF.Min(w, b.Width * 0.95f);
            _region = new RectF(b.X + Random.RangeF(0.02, 0.98) * (b.Width - w), b.Y + Random.RangeF(0.02, 0.98) * (b.Height - h), w, h);
            _large = _region.Area / ctx.Surface.Area > Core.Safety.SafetyLimits.LargeAreaFraction;
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.18;
        protected override double ReleaseSeconds => 0.45;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var d = ctx.Dpi;
            var r = _region;
            var jitter = ctx.ReducedMotion ? 0 : Hash.S(Seed, (int)(ctx.Time * 6)) * 3 * d * s;
            var g = r.Offset(jitter, 0);
            var cell = ctx.Get("cell", 40) * d;
            ctx.Add(Quads.Grid(g, ctx.Primary, 0.35f + 0.45f * s, cell, MathF.Max(1, d), 0.45f - 0.25f * s, ctx.ReducedMotion ? 0 : 5, Seed, ctx.Time));

            // Corner brackets.
            var len = MathF.Min(r.Width, r.Height) * 0.12f;
            var t = MathF.Max(2, 2 * d);
            Bracket(ctx, r.X, r.Y, len, t, 1, 1);
            Bracket(ctx, r.Right, r.Y, len, t, -1, 1);
            Bracket(ctx, r.X, r.Bottom, len, t, 1, -1);
            Bracket(ctx, r.Right, r.Bottom, len, t, -1, -1);

            // Calibration ticks along the top edge.
            var ticks = (int)Math.Clamp(r.Width / (cell * 0.5f), 4, 64);
            for (var i = 0; i <= ticks; i++)
            {
                var x = r.X + r.Width * i / ticks;
                var th = (i % 4 == 0 ? 10 : 5) * d;
                ctx.Add(Quads.Solid(new RectF(x, r.Y - th - 3 * d, MathF.Max(1, d), th), ctx.Primary, 0.6f));
            }

            // Scanning sweep.
            var sweep = (float)((ctx.Time * 0.6) % 1.0);
            var sx = r.X + sweep * r.Width;
            ctx.Add(Quads.Solid(new RectF(sx, r.Y, MathF.Max(2, 2 * d), r.Height), ctx.Primary, 0.55f, 0, 0.8f));
            ctx.Add(Quads.Solid(new RectF(sx - 40 * d, r.Y, 40 * d, r.Height), ctx.Primary, 0.08f + 0.1f * s, 20 * d, 0.8f));
        }

        private static void Bracket(EffectRenderContext ctx, float x, float y, float len, float t, int sx, int sy)
        {
            var hx = sx > 0 ? x : x - len;
            var vy = sy > 0 ? y : y - len;
            ctx.Add(Quads.Solid(new RectF(hx, sy > 0 ? y : y - t, len, t), ctx.Secondary, 0.9f, 0, 0.3f));
            ctx.Add(Quads.Solid(new RectF(sx > 0 ? x : x - t, vy, t, len), ctx.Secondary, 0.9f, 0, 0.3f));
        }
    }
}
