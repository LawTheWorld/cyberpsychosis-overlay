using System.Numerics;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// Small allocation-free drawing helpers shared by Session B effects. Everything still goes through
/// <see cref="EffectRenderContext.Add"/>. (If A's <c>Shapes</c> helpers land first, these can delegate to them.)
/// </summary>
internal static class AdvancedDraw
{
    public static readonly Vector4 Shadow = new(0.015f, 0.015f, 0.03f, 1);
    public static readonly Vector4 White = new(0.92f, 0.97f, 1f, 1);

    public static float Wrap(float v) => v - MathF.Floor(v);
    public static float EaseOut(float t) { t = Math.Clamp(t, 0, 1); return 1 - (1 - t) * (1 - t); }
    public static float EaseIn(float t) { t = Math.Clamp(t, 0, 1); return t * t; }
    public static float EaseInOut(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>
    /// A chromatically split solid: red copy shifted by +<paramref name="split"/>, cyan by −split, optional
    /// neutral core in between. Copies are additive so overlaps brighten instead of covering.
    /// </summary>
    public static void ChromaSolid(EffectRenderContext ctx, in RectF r, float split, float alpha, Vector4 a, Vector4 b, float coreAlpha = 0)
    {
        ctx.Add(Quads.Solid(r.Offset(split, 0), a, alpha, 0, 1f));
        ctx.Add(Quads.Solid(r.Offset(-split, 0), b, alpha, 0, 1f));
        if (coreAlpha > 0) ctx.Add(Quads.Solid(r, White, coreAlpha, 0, 0.8f));
    }

    /// <summary>Four corner brackets (registration marks) around <paramref name="r"/>.</summary>
    public static void Brackets(EffectRenderContext ctx, in RectF r, float len, float thick, Vector4 color, float alpha)
    {
        len = MathF.Min(len, MathF.Min(r.Width, r.Height) * 0.5f);
        ctx.Add(Quads.Solid(new RectF(r.X, r.Y, len, thick), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Y, thick, len), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.Right - len, r.Y, len, thick), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.Right - thick, r.Y, thick, len), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Bottom - thick, len, thick), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.X, r.Bottom - len, thick, len), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.Right - len, r.Bottom - thick, len, thick), color, alpha, 0, 0.6f));
        ctx.Add(Quads.Solid(new RectF(r.Right - thick, r.Bottom - len, thick, len), color, alpha, 0, 0.6f));
    }

    /// <summary>True if <paramref name="r"/> covers more than the large-area fraction of the display.</summary>
    public static bool IsLarge(in RectF r, DisplaySurface s)
        => r.Area / MathF.Max(1, s.Area) > Core.Safety.SafetyLimits.LargeAreaFraction;

    /// <summary>Random rect of the given size fully inside <paramref name="b"/> (size is clamped to fit).</summary>
    public static RectF PlaceInside(in RectF b, float w, float h, float u, float v)
    {
        w = MathF.Min(w, b.Width);
        h = MathF.Min(h, b.Height);
        return new RectF(b.X + u * (b.Width - w), b.Y + v * (b.Height - h), w, h);
    }
}
