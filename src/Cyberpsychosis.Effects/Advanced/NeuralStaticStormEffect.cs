using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X19 — Neural Static Storm. Display-wide: a gust front sweeps across, and static patches pop up most densely
/// near it, flicker and die; short stair-stepped discharge arcs jump between nearby patches for a frame or
/// two. Screen-wide and large-area (the gust is capped by the large-area opacity limit).
/// </summary>
public sealed class NeuralStaticStormEffect : EffectDefinition
{
    public const string Id = "neural-static-storm";
    private const int MaxPatches = 28, ArcSegments = 6;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X19",
        Name = "Neural Static Storm",
        Description = "A gust of static sweeps across the display: patches pop up densest near the front, flicker and die, with brief stair-stepped discharge arcs jumping between them.",
        Category = EffectCategory.DigitalInterference,
        ScreenWide = true,
        MinInstability = 30,
        Weight = 0.7,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(0.8),
            ParameterDescriptor.DurationParam(2.8, 1.2, 6),
            ParameterDescriptor.CooldownParam(20),
            ParameterDescriptor.OpacityParam(0.75),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Static A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Static B", "#29F3FF"),
            new() { Key = "patches", Label = "Static patches", Min = 6, Max = MaxPatches, Default = 16, Step = 1, DisplayFormat = "0", Description = "Patches alive at once at full strength (scaled by render detail)." },
            new() { Key = "arcs", Label = "Discharge arcs", Min = 0, Max = 1, Default = 0.5, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Description = "How often arcs jump between patches." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly bool _vertical;
        private readonly int _dirSign;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _vertical = Random.Chance(0.3);
            _dirSign = Random.Sign();
        }

        public override bool IsLargeArea => true;
        protected override double AttackSeconds => 0.3;
        protected override double ReleaseSeconds => 0.5;

        public override void Render(EffectRenderContext ctx)
        {
            var b = ctx.Surface.Bounds;
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var p = (float)Math.Clamp(t / Math.Max(0.1, Duration), 0, 1);
            var rm = ctx.ReducedMotion;
            var fa = ctx.Primary;
            var fb = ctx.Secondary;

            // Gust front position 0..1 across the display.
            var front = _dirSign > 0 ? EaseInOut(p) : 1 - EaseInOut(p);
            ctx.Add(Quads.SoftBand(b, fb, fa, 0.14f + 0.1f * s, front, 0.12f, !_vertical, 0.85f, Seed, t, 0.6f));

            // Patches: each slot cycles through short lives; spawn position biased toward the front.
            var n = Math.Clamp((int)MathF.Round(ctx.Get("patches", 16) * (0.4f + 0.6f * s) * (float)Math.Clamp(ctx.Quality, 0.4, 1)), 3, MaxPatches);
            Span<Vector4> live = stackalloc Vector4[MaxPatches];
            var liveCount = 0;
            for (var i = 0; i < n; i++)
            {
                var lifeLen = 0.12f + 0.25f * Hash.F(Seed + 1, i);
                var gen = (int)((t + Hash.F(Seed + 2, i) * lifeLen) / lifeLen);
                var phase = (t + Hash.F(Seed + 2, i) * lifeLen) / lifeLen - gen;
                var along = Math.Clamp(front + Hash.S(Seed + 3, i, gen) * 0.22f, 0, 1);
                var across = Hash.F(Seed + 4, i, gen);
                var w = (40 + 180 * Hash.F(Seed + 5, i, gen)) * dpi * (0.6f + 0.4f * s);
                var h = (10 + 70 * Hash.F(Seed + 6, i, gen)) * dpi;
                var cx = _vertical ? b.X + across * b.Width : b.X + along * b.Width;
                var cy = _vertical ? b.Y + along * b.Height : b.Y + across * b.Height;
                var r = new RectF(cx - w * 0.5f, cy - h * 0.5f, w, h);
                var a = MathF.Sin(phase * MathF.PI);
                ctx.Add(Quads.NoiseBlocks(r, fa, fb, 0.55f * a, MathF.Max(1, (2.5f - (float)ctx.Quality) * dpi), 0.3f + 0.35f * s, rm ? 0 : 30, 0.45f, Seed + 10 + i * 31 + gen, t, 0.6f));
                if (Hash.F(Seed + 7, i, gen) < 0.3f)
                    ctx.Add(Quads.Slices(r, fa, fb, 0.5f * a, MathF.Max(1, 2 * dpi), 0.4f, 12 * dpi, rm ? 0 : 20, Seed + 11 + i, gen));
                if (a > 0.5f && liveCount < live.Length) live[liveCount++] = new Vector4(cx, cy, w, h);
            }

            // Discharge arcs: stair-stepped lines between two live patches, visible for ~2 frames per jump.
            if (rm || liveCount < 2) return;
            var arcStep = (int)(t * 30);
            var arcs = (int)MathF.Round(ctx.Get("arcs", 0.5f) * 3 * s + 0.4f);
            for (var k = 0; k < arcs; k++)
            {
                if (Hash.F(Seed + 50, k, arcStep / 2) > 0.35f) continue;
                var i0 = (int)(Hash.F(Seed + 51, k, arcStep / 2) * liveCount) % liveCount;
                var i1 = (i0 + 1 + (int)(Hash.F(Seed + 52, k, arcStep / 2) * (liveCount - 1))) % liveCount;
                var a0 = new Vector2(live[i0].X, live[i0].Y);
                var a1 = new Vector2(live[i1].X, live[i1].Y);
                if (Vector2.Distance(a0, a1) > b.Width * 0.45f) continue;
                var prev = a0;
                for (var sgm = 1; sgm <= ArcSegments; sgm++)
                {
                    var f = sgm / (float)ArcSegments;
                    var target = Vector2.Lerp(a0, a1, f) + new Vector2(0, sgm < ArcSegments ? Hash.S(Seed + 53, k * 8 + sgm, arcStep) * 24 * dpi : 0);
                    // Horizontal run then vertical jog (axis-aligned lightning).
                    var th = MathF.Max(1, 1.5f * dpi);
                    var hx = MathF.Min(prev.X, target.X);
                    ctx.Add(Quads.Solid(new RectF(hx, prev.Y - th * 0.5f, MathF.Abs(target.X - prev.X) + th, th), White, 0.8f, 0, 1f));
                    ctx.Add(Quads.Solid(new RectF(hx, prev.Y - th * 2, MathF.Abs(target.X - prev.X) + th, th * 3), fb, 0.25f, th, 1f));
                    var vy = MathF.Min(prev.Y, target.Y);
                    ctx.Add(Quads.Solid(new RectF(target.X - th * 0.5f, vy, th, MathF.Abs(target.Y - prev.Y) + th), White, 0.8f, 0, 1f));
                    prev = target;
                }
            }
        }
    }
}
