using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using static Cyberpsychosis.Effects.Advanced.AdvancedDraw;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// X11 — False Window Echo. Outlines of invented, window-sized frames (each with a thin header line) appear,
/// and ghost copies of each outline slide out of it in a stutter, alternating red/cyan and fading, then
/// snap back into the frame and slide out again. The frames are made up by this effect: no real window is
/// read, moved or outlined. (After the Session A merge, its read-only window bounds could be used instead;
/// see docs/INTEGRATION_SESSION_B.md.)
/// </summary>
public sealed class FalseWindowEchoEffect : EffectDefinition
{
    public const string Id = "false-window-echo";
    private const int MaxFrames = 3;
    private const int MaxEchoes = 6;
    private const float Cycle = 0.9f;

    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id,
        Code = "X11",
        Name = "False Window Echo",
        Description = "Invented window-sized outlines shed stuttering red/cyan ghost copies that slide out and snap back. No real window is read or touched.",
        Category = EffectCategory.WindowGlitches,
        MinInstability = 10,
        Weight = 0.9,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(0.5),
            ParameterDescriptor.FrequencyParam(2),
            ParameterDescriptor.DurationParam(2, 0.8, 5),
            ParameterDescriptor.CooldownParam(8),
            ParameterDescriptor.OpacityParam(0.8),
            ParameterDescriptor.SpeedParam(),
            ParameterDescriptor.ColorParam(ParamKeys.PrimaryColor, "Echo A", "#FF2A4D"),
            ParameterDescriptor.ColorParam(ParamKeys.SecondaryColor, "Echo B", "#29F3FF"),
            new() { Key = "frames", Label = "Frames", Min = 1, Max = MaxFrames, Default = 2, Step = 1, DisplayFormat = "0", Description = "Number of invented window frames." },
            new() { Key = "echoes", Label = "Echoes", Min = 1, Max = MaxEchoes, Default = 4, Step = 1, DisplayFormat = "0", Description = "Ghost copies per frame." },
            new() { Key = "spread", Label = "Spread", Min = 4, Max = 60, Default = 22, Step = 1, Unit = "px", DisplayFormat = "0", Description = "Offset between ghost copies (full strength)." },
        ],
    };

    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx);

    private sealed class Instance : EffectInstance
    {
        private readonly RectF[] _frames = new RectF[MaxFrames];
        private readonly Vector2[] _dir = new Vector2[MaxFrames];
        private readonly int _count;

        public Instance(SpawnContext ctx) : base(ctx)
        {
            var b = ctx.Surface.Bounds;
            _count = Math.Clamp((int)ctx.Config.Get("frames", 2), 1, MaxFrames);
            for (var i = 0; i < _count; i++)
            {
                var w = b.Width * Random.RangeF(0.22, 0.42);
                var h = b.Height * Random.RangeF(0.28, 0.5);
                _frames[i] = PlaceInside(b, w, h, Random.RangeF(0, 1), Random.RangeF(0, 1));
                var a = Random.RangeF(0, MathF.Tau);
                _dir[i] = new Vector2(MathF.Cos(a), MathF.Sin(a) * 0.6f);
            }
        }

        protected override double AttackSeconds => 0.06;
        protected override double ReleaseSeconds => 0.2;

        public override void Render(EffectRenderContext ctx)
        {
            var s = ctx.Strength;
            var dpi = ctx.Dpi;
            var rm = ctx.ReducedMotion;
            var t = ctx.Time;
            var echoes = Math.Clamp((int)MathF.Round(ctx.Get("echoes", 4) * (float)ctx.Temporal), 1, MaxEchoes); // echo samples follow temporal detail
            var spread = ctx.Get("spread", 22) * dpi * (0.4f + 0.6f * s);
            var thick = MathF.Max(1, (1 + s) * dpi);

            // Slide out (eased), snap back; positions stutter at ~12 Hz.
            float amount;
            if (rm) amount = 0.6f;
            else
            {
                var tq = MathF.Floor(t * 12) / 12;
                var u = Wrap(tq / Cycle);
                amount = u < 0.8f ? EaseOut(u / 0.8f) : 0;
            }

            for (var i = 0; i < _count; i++)
            {
                var f = _frames[i];
                Outline(ctx, f, thick, White, 0.3f);
                for (var k = 1; k <= echoes; k++)
                {
                    var jitter = rm ? Vector2.Zero : new Vector2(Hash.S(Seed + 1, i * 8 + k, (int)(t * 12)), Hash.S(Seed + 2, i * 8 + k, (int)(t * 12))) * 2 * dpi;
                    var off = _dir[i] * (k * spread * amount) + jitter;
                    var col = (k & 1) == 1 ? ctx.Primary : ctx.Secondary;
                    var a = 0.55f * MathF.Pow(0.75f, k - 1) * (0.5f + 0.5f * amount);
                    Outline(ctx, f.Offset(off.X, off.Y), thick, col, a);
                }
            }
        }

        /// <summary>Four thin strips plus a header line (strips keep every element small: no large-area quads).</summary>
        private static void Outline(EffectRenderContext ctx, in RectF r, float thick, Vector4 col, float alpha)
        {
            ctx.Add(Quads.Solid(new RectF(r.X, r.Y, r.Width, thick), col, alpha, 0, 0.7f));
            ctx.Add(Quads.Solid(new RectF(r.X, r.Bottom - thick, r.Width, thick), col, alpha, 0, 0.7f));
            ctx.Add(Quads.Solid(new RectF(r.X, r.Y, thick, r.Height), col, alpha, 0, 0.7f));
            ctx.Add(Quads.Solid(new RectF(r.Right - thick, r.Y, thick, r.Height), col, alpha, 0, 0.7f));
            var header = MathF.Min(26 * ctx.Dpi, r.Height * 0.2f);
            ctx.Add(Quads.Solid(new RectF(r.X, r.Y + header, r.Width, MathF.Max(1, thick * 0.7f)), col, alpha * 0.7f, 0, 0.7f));
        }
    }
}
