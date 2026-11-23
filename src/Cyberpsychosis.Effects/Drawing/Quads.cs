using System.Numerics;
using Cyberpsychosis.Core.Rendering;

namespace Cyberpsychosis.Effects.Drawing;

/// <summary>Factory helpers that build <see cref="QuadInstance"/>s for each shader mode.</summary>
public static class Quads
{
    private static QuadInstance Make(ShaderMode mode, in RectF r, Vector4 c1, Vector4 c2, Vector4 p, float seed, float time, float additive)
        => new()
        {
            Rect = new Vector4(r.X, r.Y, r.Width, r.Height),
            Color = c1,
            Color2 = c2,
            Params = p,
            Params2 = new Vector4((int)mode, seed, additive, time),
        };

    public static QuadInstance Solid(in RectF r, Vector4 color, float alpha, float featherPx = 0, float additive = 0)
        => Make(ShaderMode.Solid, r, color with { W = alpha }, default, new Vector4(featherPx, 0, 0, 0), 0, 0, additive);

    /// <param name="cellPx">Noise cell size in pixels.</param>
    /// <param name="density">Fraction of lit cells (0..1).</param>
    /// <param name="flickerHz">How often the noise pattern changes.</param>
    /// <param name="secondaryMix">Fraction of cells drawn in the secondary colour.</param>
    public static QuadInstance NoiseBlocks(in RectF r, Vector4 c1, Vector4 c2, float alpha, float cellPx, float density, float flickerHz, float secondaryMix, float seed, float time, float additive = 0.25f)
        => Make(ShaderMode.NoiseBlocks, r, c1 with { W = alpha }, c2 with { W = 1 }, new Vector4(MathF.Max(1, cellPx), density, flickerHz, secondaryMix), seed, time, additive);

    public static QuadInstance Scanlines(in RectF r, Vector4 color, float alpha, float spacingPx, float thicknessPx, float scrollPxPerSec, float seed, float time)
        => Make(ShaderMode.Scanlines, r, color with { W = alpha }, default, new Vector4(MathF.Max(2, spacingPx), MathF.Max(0.5f, thicknessPx), scrollPxPerSec, 0), seed, time, 0);

    /// <param name="center">Band centre along the axis (0..1 of the rect).</param>
    /// <param name="halfWidth">Band half width (0..1 of the rect).</param>
    /// <param name="alongX">False: horizontal band moving in Y. True: vertical band moving in X.</param>
    public static QuadInstance SoftBand(in RectF r, Vector4 c1, Vector4 c2, float alpha, float center, float halfWidth, bool alongX, float noise, float seed, float time, float additive = 0.4f)
        => Make(ShaderMode.SoftBand, r, c1 with { W = alpha }, c2 with { W = 1 }, new Vector4(center, MathF.Max(1e-4f, halfWidth), alongX ? 1 : 0, noise), seed, time, additive);

    /// <summary>Ring centred in the rect.</summary>
    public static QuadInstance Ring(in RectF r, Vector4 c1, Vector4 c2, float alpha, float radiusPx, float thicknessPx, float noise, float seed, float time, float additive = 0.4f)
        => Make(ShaderMode.Ring, r, c1 with { W = alpha }, c2 with { W = 1 }, new Vector4(radiusPx, MathF.Max(1, thicknessPx), noise, 0), seed, time, additive);

    public static QuadInstance Grid(in RectF r, Vector4 color, float alpha, float cellPx, float linePx, float dropout, float flickerHz, float seed, float time)
        => Make(ShaderMode.Grid, r, color with { W = alpha }, default, new Vector4(MathF.Max(4, cellPx), MathF.Max(0.5f, linePx), dropout, flickerHz), seed, time, 0.3f);

    public static QuadInstance EdgeNoise(in RectF r, Vector4 c1, Vector4 c2, float alpha, float edgePx, float cellPx, float density, float flickerHz, float seed, float time)
        => Make(ShaderMode.EdgeNoise, r, c1 with { W = alpha }, c2 with { W = 1 }, new Vector4(MathF.Max(1, edgePx), MathF.Max(1, cellPx), density, flickerHz), seed, time, 0.25f);

    public static QuadInstance Frame(in RectF r, Vector4 color, float alpha, float thicknessPx, float dashPx, float dropout, float flickerHz, float seed, float time, float additive = 0.3f)
        => Make(ShaderMode.Frame, r, color with { W = alpha }, default, new Vector4(MathF.Max(0.5f, thicknessPx), dashPx, dropout, flickerHz), seed, time, additive);

    /// <summary>Broken macroblock decoding (DCT-like patterns, mispredicted colour, smears).</summary>
    public static QuadInstance CodecBlocks(in RectF r, Vector4 c1, Vector4 c2, float alpha, float cellPx, float density, float flickerHz, float smear, float seed, float time, float additive = 0.15f)
        => Make(ShaderMode.CodecBlocks, r, c1 with { W = alpha }, c2 with { W = 1 }, new Vector4(MathF.Max(2, cellPx), density, flickerHz, Math.Clamp(smear, 0, 1)), seed, time, additive);

    /// <summary>
    /// Field of thin horizontal data slices, each shifted sideways by up to <paramref name="shiftPx"/> and split into
    /// channel A (+) and channel B (−) copies with a bright overlap core. Detail is per device pixel.
    /// </summary>
    public static QuadInstance Slices(in RectF r, Vector4 a, Vector4 b, float alpha, float rowPx, float density, float shiftPx, float flickerHz, float seed, float time, float additive = 0.85f)
        => Make(ShaderMode.Slices, r, a with { W = alpha }, b with { W = 1 }, new Vector4(MathF.Max(1, rowPx), Math.Clamp(density, 0, 1), shiftPx, flickerHz), seed, time, additive);

    /// <summary>Voronoi crack network revealed outward from the rect centre (<paramref name="reveal"/>: 1 = inscribed ellipse, 1.5 = whole rect) with optional shard fills.</summary>
    public static QuadInstance Shards(in RectF r, Vector4 crack, Vector4 fill, float alpha, float cellPx, float crackPx, float reveal, float fillAmount, float seed, float additive = 0.7f)
        => Make(ShaderMode.Shards, r, crack with { W = alpha }, fill with { W = 1 }, new Vector4(MathF.Max(4, cellPx), MathF.Max(0.5f, crackPx), reveal, Math.Clamp(fillAmount, 0, 1)), seed, 0, additive);

    public enum StreakDir { Right = 0, Left = 1, Down = 2, Up = 3 }

    /// <summary>Motion streak: faint tail building to a bright head at <paramref name="head"/> (0..1 along the direction), channel A leading.</summary>
    public static QuadInstance Streak(in RectF r, Vector4 a, Vector4 b, float alpha, StreakDir dir, float head, float chromaPx, float breakup, float seed, float time, float additive = 0.9f)
        => Make(ShaderMode.Streak, r, a with { W = alpha }, b with { W = 1 }, new Vector4((int)dir, Math.Clamp(head, 0.02f, 1f), chromaPx, Math.Clamp(breakup, 0, 1)), seed, time, additive);

    /// <summary>One 5×7 bitmap glyph filling <paramref name="r"/>. Bits come from <see cref="PixelFont"/>.</summary>
    public static QuadInstance Glyph(in RectF r, Vector4 color, float alpha, int bitsA, int bitsB, float scanDim = 0.25f, float additive = 0.35f)
        => Make(ShaderMode.Glyph, r, color with { W = alpha }, default, new Vector4(bitsA, bitsB, scanDim, 0), 0, 0, additive);
}
