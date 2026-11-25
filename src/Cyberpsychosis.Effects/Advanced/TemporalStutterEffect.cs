using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X15 — Temporal Stutter. A window (or region) loses frames: it alternates between frozen holds and bursts of
/// rapid skips, where stroboscopic copies of its frame snap through fixed positions, a held slab of slice data
/// freezes then jumps, dropped-frame ticks light up along the bottom edge and a fictional timecode jumps
/// backwards and forwards. Only the window's bounds are used.
/// </summary>
public sealed class TemporalStutterEffect : EffectDefinition
{
    public const string Id = "temporal-stutter";
    private const int MaxCopies = 6;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X15",
        Name = "Temporal Stutter",
        Description = "A window drops frames: frozen holds alternate with bursts of stroboscopic copies snapping through fixed positions, a held data slab, dropped-frame ticks and a skipping timecode.",
        Category = EffectCategory.ScreenDistortion,
        UsesFrameSource = true,
        MinInstability = 10,
        Weight = 1.0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.55),
            ParameterDescriptor.FrequencyParam(2.5),
            ParameterDescriptor.DurationParam(1.4, 0.5, 4),
            ParameterDescriptor.CooldownParam(7),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Copy A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Copy B", "#29F3FF"),
            new() { Key = "copies", Label = "Strobe copies", Min = 2, Max = MaxCopies, Default = 4, Step = 1, DisplayFormat = "0", Description = "Stroboscopic frame copies during a skip burst (scaled by temporal detail)." },
            new() { Key = "skip", Label = "Skip distance", Min = 4, Max = 120, Default = 34, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Offset between stutter positions at full strength." },
            new() { Key = "rate", Label = "Skip rate", Min = 8, Max = 40, Default = 24, Step = 1, Unit = "Hz", DisplayFormat = "0", Description = "Snap rate inside a skip burst." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly Vector2 _dir;
        private readonly bool _large;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            _target = RegionTarget.Pick(ctx, Random, 0.3f, 0.7f);
            _dir = Random.Chance(0.7) ? new Vector2(Random.Sign(), 0) : new Vector2(Random.Sign() * 0.6f, Random.Sign() * 0.8f);
            _large = IsLarge(_target.Initial, ctx.Surface);
        }

        public override bool IsLargeArea => _large;
        protected override double AttackSeconds => 0.01;
        protected override double ReleaseSeconds => 0.1;

        public override void Render(EffectRenderContext ctx)
        {
            var r = _target.Current(ctx);
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var t = ctx.Time;
            var rm = ctx.ReducedMotion;
            var fa = ctx.Primary;
            var fb = ctx.Secondary;
            var rate = ctx.Get("rate", 24);
            var skip = ctx.Get("skip", 34) * dpi * (0.35f + 0.65f * s);
            var thick = MathF.Max(1, 1.6f * dpi);

            // Rhythm: 0.25 s cycles; each cycle holds frozen for a random share, then bursts.
            var cycle = (int)(t / 0.25f);
            var inCycle = t - cycle * 0.25f;
            var holdShare = 0.25f + 0.45f * Hash.F(Seed, cycle);
            var burst = !rm && inCycle > 0.25f * holdShare;
            var snap = burst ? (int)(inCycle * rate) : 0;
            // Positions cycle 0 → 1 → 2 → 1 → 0 … (a stuck loop), advancing by one each new cycle.
            var pos = burst ? (snap % 4 == 3 ? 1 : snap % 4) + (cycle & 1) : (cycle & 1);
            var off = _dir * skip * pos;

            // With a custom image or live screen, the frame's own content strobes along with the outlines: every copy
            // shows the region at its home position, so the window itself appears to skip.
            if (FrameSourceParameter.ShowsSourceContent(ctx))
            {
                var stutterCopies = Math.Clamp((int)MathF.Round(ctx.Get("copies", 4) * (float)ctx.Temporal), 1, MaxCopies);
                for (var k = stutterCopies; k >= 1 && burst; k--)
                {
                    var f = k / (float)stutterCopies;
                    ctx.Add(FrameSourceParameter.Copy(r.Offset(off.X - _dir.X * skip * k * 0.5f, off.Y - _dir.Y * skip * k * 0.5f), r,
                        0.45f * (1 - f) + 0.1f, 0, t, Seed + 60 + k, FrameSourceParameter.ShaderFlag(ctx), k * 1000f / MathF.Max(rate, 1)));
                }
                if (pos != 0) ctx.Add(FrameSourceParameter.Copy(r.Offset(off.X, off.Y), r, 0.9f, burst ? (2 + 4 * s) * dpi : 0, t, Seed + 70, FrameSourceParameter.ShaderFlag(ctx)));
            }

            // Held data slab: frozen during the hold, re-rolled at every snap.
            var slabH = MathF.Min(r.Height * (0.18f + 0.2f * s), 140 * dpi);
            var slabY = r.Y + Hash.F(Seed + 1, cycle) * MathF.Max(1, r.Height - slabH);
            var slab = new RectF(r.X, slabY, r.Width, slabH).Offset(off.X * 0.5f, 0);
            ctx.Add(Quads.Solid(slab, Shadow, 0.35f, 2 * dpi));
            ctx.Add(Quads.Slices(slab, fa, fb, 0.6f, MathF.Max(1, (3f - (float)ctx.Quality) * dpi), 0.35f + 0.3f * s, skip * 0.6f, 0, Seed + 100 + cycle * 7 + snap, 0));

            // Stroboscopic copies of the frame at fixed steps behind the current position.
            var copies = Math.Clamp((int)MathF.Round(ctx.Get("copies", 4) * (float)ctx.Temporal), 1, MaxCopies);
            for (var k = copies; k >= 1; k--)
            {
                if (!burst && k > 1) continue;
                var f = k / (float)copies;
                var cr = r.Offset(off.X - _dir.X * skip * k * 0.5f, off.Y - _dir.Y * skip * k * 0.5f);
                ctx.Add(Quads.Frame(cr, (k & 1) == 0 ? fa : fb, 0.5f * (1 - f) + 0.1f, thick, 0, 0, 0, Seed + 10 + k, t, 1f));
            }
            // Current frame: white outline, red/cyan fringes proportional to the jump.
            var cur = r.Offset(off.X, off.Y);
            var split = burst ? (2 + 4 * s) * dpi : 0;
            if (split > 0)
            {
                ctx.Add(Quads.Frame(cur.Offset(split, 0), fa, 0.55f, thick, 0, 0, 0, Seed + 20, t, 1f));
                ctx.Add(Quads.Frame(cur.Offset(-split, 0), fb, 0.55f, thick, 0, 0, 0, Seed + 21, t, 1f));
            }
            ctx.Add(Quads.Frame(cur, White, burst ? 0.6f : 0.35f, thick, 0, 0, 0, Seed + 22, t, 0.7f));

            // Dropped-frame ticks along the bottom edge.
            var ticks = Math.Clamp((int)(r.Width / (14 * dpi)), 4, 48);
            var tw = r.Width / ticks;
            for (var k = 0; k < ticks; k++)
            {
                var dropped = Hash.F(Seed + 30, k, cycle * 8 + snap / 2) < (burst ? 0.35f + 0.3f * s : 0.08f);
                ctx.Add(Quads.Solid(new RectF(r.X + k * tw + dpi, r.Bottom - 6 * dpi, tw - 2 * dpi, 3 * dpi), dropped ? fa : White, dropped ? 0.8f : 0.15f, 0, 0.6f));
            }

            // Timecode: frame number jumps backward/forward on every snap.
            var px = MathF.Max(1, MathF.Round(1.8f * dpi));
            var frame = 1000 + cycle * 6 + (burst ? (int)(Hash.S(Seed + 40, snap, cycle) * 9) : 0);
            HudText.Draw(ctx, "T+", r.X + 8 * dpi, r.Y + 8 * dpi, px, burst ? fa : White, 0.75f, 0, Seed, 0);
            HudText.DrawNumber(ctx, frame, 6, r.X + 8 * dpi + HudText.Width(3, px), r.Y + 8 * dpi, px, burst ? fa : White, 0.75f, burst ? 0.15f : 0, Seed + 41, snap);
            if (burst) HudText.Draw(ctx, "FRAME DROP", r.X + 8 * dpi, r.Y + 8 * dpi + HudText.Height(px) + 4 * dpi, px, fb, 0.6f, 0.1f, Seed + 42, snap);
        }
    }
}
