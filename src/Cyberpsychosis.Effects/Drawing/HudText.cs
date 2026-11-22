using System.Numerics;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Drawing;

/// <summary>
/// Allocation-free text drawing with <see cref="PixelFont"/>. Corruption flips pixels, swaps glyphs for
/// noise characters and jitters individual characters — all deterministic per (seed, step).
/// </summary>
public static class HudText
{
    /// <summary>Width in pixels of <paramref name="length"/> characters at <paramref name="px"/> pixels per glyph cell.</summary>
    public static float Width(int length, float px) => length <= 0 ? 0 : (length * PixelFont.Advance - 1) * px;
    public static float Height(float px) => PixelFont.Rows * px;

    /// <param name="px">Size of one font pixel in screen pixels.</param>
    /// <param name="corruption">0..1: chance per character of being substituted, jittered or bit-flipped.</param>
    /// <param name="step">Animation step; corruption changes whenever it changes.</param>
    /// <param name="reveal">0..1 fraction of characters shown (typing-on effect).</param>
    public static void Draw(EffectRenderContext ctx, ReadOnlySpan<char> text, float x, float y, float px, Vector4 color, float alpha,
                            float corruption, int seed, int step, float reveal = 1, Vector4? glitchColor = null)
    {
        var shown = (int)MathF.Ceiling(text.Length * Math.Clamp(reveal, 0, 1));
        var gc = glitchColor ?? color;
        var cellW = PixelFont.Columns * px;
        var cellH = PixelFont.Rows * px;
        for (var i = 0; i < shown; i++)
        {
            var c = text[i];
            if (c == ' ') continue;
            var (a, b) = PixelFont.Get(c);
            var cx = x + i * PixelFont.Advance * px;
            var cy = y;
            var col = color;
            if (corruption > 0)
            {
                var h = Hash.F(seed, i, step);
                if (h < corruption * 0.35f)
                {
                    var n = PixelFont.Noise[(int)(Hash.F(seed + 7, i, step) * PixelFont.Noise.Length) % PixelFont.Noise.Length];
                    (a, b) = PixelFont.Get(n);
                    col = gc;
                }
                else if (h < corruption * 0.5f)
                {
                    (a, b) = PixelFont.Get(PixelFont.Block);
                    col = gc;
                }
                if (Hash.F(seed + 3, i, step) < corruption * 0.4f)
                {
                    cx += Hash.S(seed + 4, i, step) * 2.5f * px;
                    cy += Hash.S(seed + 5, i, step) * 1.5f * px;
                }
                if (Hash.F(seed + 6, i, step) < corruption * 0.5f)
                {
                    // Flip a few random pixels.
                    a ^= (int)(Hash.U((uint)(seed * 31 + i * 7 + step)) & 0xFFFFF) & (int)(Hash.U((uint)(seed + i + step * 13)) & 0xFFFFF);
                }
            }
            ctx.Add(Quads.Glyph(new RectF(cx, cy, cellW, cellH), col, alpha, a, b));
        }
    }

    /// <summary>Draws a non-negative integer right-aligned to <paramref name="digits"/> characters, zero padded.</summary>
    public static void DrawNumber(EffectRenderContext ctx, int value, int digits, float x, float y, float px, Vector4 color, float alpha,
                                  float corruption, int seed, int step)
    {
        Span<char> buf = stackalloc char[10];
        digits = Math.Clamp(digits, 1, buf.Length);
        value = Math.Max(0, value);
        for (var i = digits - 1; i >= 0; i--)
        {
            buf[i] = (char)('0' + value % 10);
            value /= 10;
        }
        Draw(ctx, buf[..digits], x, y, px, color, alpha, corruption, seed, step);
    }

    /// <summary>Draws a hexadecimal value as <paramref name="digits"/> characters.</summary>
    public static void DrawHex(EffectRenderContext ctx, uint value, int digits, float x, float y, float px, Vector4 color, float alpha,
                               float corruption, int seed, int step)
    {
        Span<char> buf = stackalloc char[8];
        digits = Math.Clamp(digits, 1, buf.Length);
        for (var i = digits - 1; i >= 0; i--)
        {
            var d = (int)(value & 0xF);
            buf[i] = (char)(d < 10 ? '0' + d : 'A' + d - 10);
            value >>= 4;
        }
        Draw(ctx, buf[..digits], x, y, px, color, alpha, corruption, seed, step);
    }
}
