using System.Numerics;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Drawing;

/// <summary>
/// Composite shapes built from thin quads. Outlines are drawn as separate edge strips (not one big
/// framed quad) so they keep their brightness instead of falling under the large-area opacity cap.
/// </summary>
public static class Shapes
{
    public static void Outline(EffectRenderContext ctx, in RectF r, float thick, Vector4 color, float alpha, float additive = 0.6f)
    {
        if (r.IsEmpty) return;
        thick = MathF.Max(1, MathF.Min(thick, MathF.Min(r.Width, r.Height) * 0.5f));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Y, r.Width, thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Bottom - thick, r.Width, thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Y + thick, thick, r.Height - 2 * thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.Right - thick, r.Y + thick, thick, r.Height - 2 * thick), color, alpha, 0, additive));
    }

    /// <summary>Outline made of dashes; each dash drops out with probability <paramref name="dropout"/> per step.</summary>
    public static void DashedOutline(EffectRenderContext ctx, in RectF r, float thick, float dash, float dropout, int seed, int step,
                                     Vector4 color, float alpha, float additive = 0.6f)
    {
        if (r.IsEmpty) return;
        dash = MathF.Max(4, dash);
        for (var side = 0; side < 4; side++)
        {
            var horizontal = side < 2;
            var len = horizontal ? r.Width : r.Height;
            var n = Math.Clamp((int)(len / dash), 1, 64);
            var seg = len / n;
            for (var i = 0; i < n; i++)
            {
                if (Hash.F(seed + side, i, step) < dropout) continue;
                var a = i * seg;
                var l = seg * (0.55f + 0.45f * Hash.F(seed + side + 9, i, step));
                RectF q = side switch
                {
                    0 => new RectF(r.X + a, r.Y, l, thick),
                    1 => new RectF(r.X + a, r.Bottom - thick, l, thick),
                    2 => new RectF(r.X, r.Y + a, thick, l),
                    _ => new RectF(r.Right - thick, r.Y + a, thick, l),
                };
                ctx.Add(Quads.Solid(q, color, alpha, 0, additive));
            }
        }
    }

    /// <summary>Corner brackets of length <paramref name="len"/>.</summary>
    public static void Brackets(EffectRenderContext ctx, in RectF r, float len, float thick, Vector4 color, float alpha, float additive = 0.6f)
    {
        if (r.IsEmpty) return;
        len = MathF.Min(len, MathF.Min(r.Width, r.Height) * 0.5f);
        ctx.Add(Quads.Solid(new RectF(r.X, r.Y, len, thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Y, thick, len), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.Right - len, r.Y, len, thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.Right - thick, r.Y, thick, len), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Bottom - thick, len, thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Bottom - len, thick, len), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.Right - len, r.Bottom - thick, len, thick), color, alpha, 0, additive));
        ctx.Add(Quads.Solid(new RectF(r.Right - thick, r.Bottom - len, thick, len), color, alpha, 0, additive));
    }

    /// <summary>Snaps <paramref name="v"/> to a grid of <paramref name="cell"/> pixels.</summary>
    public static float Snap(float v, float cell) => cell <= 0 ? v : MathF.Floor(v / cell) * cell;
}
