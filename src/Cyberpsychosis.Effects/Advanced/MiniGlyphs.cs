using System.Numerics;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Core.Rendering;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// Tiny private 3×5 bitmap font drawn with solid quads (each row's lit run = one quad, ~5 quads/char).
/// Original glyph shapes. Exists only because Session A's <c>PixelFont</c>/<c>HudText</c> (glyph shader mode)
/// is not on this branch: after merge, Phantom Diagnostics should switch to A's renderer (one quad per
/// glyph) and this file can be deleted. See docs/INTEGRATION_SESSION_B.md.
/// </summary>
internal static class MiniGlyphs
{
    public const int Width = 3, Height = 5, Advance = 4;

    // 15 bits per glyph: row 0 in bits 14..12 (left = high bit), row 4 in bits 2..0.
    private static readonly ushort[] Table = new ushort[128];
    private static readonly char[] Scramble = "0123456789ABCDEFX#%/".ToCharArray();

    static MiniGlyphs()
    {
        void G(char c, string rows)
        {
            var v = 0;
            foreach (var ch in rows) if (ch is '0' or '1') v = (v << 1) | (ch - '0');
            Table[c] = (ushort)v;
        }
        G('A', "010 101 111 101 101"); G('B', "110 101 110 101 110"); G('C', "011 100 100 100 011");
        G('D', "110 101 101 101 110"); G('E', "111 100 110 100 111"); G('F', "111 100 110 100 100");
        G('G', "011 100 101 101 011"); G('H', "101 101 111 101 101"); G('I', "111 010 010 010 111");
        G('J', "001 001 001 101 010"); G('K', "101 101 110 101 101"); G('L', "100 100 100 100 111");
        G('M', "101 111 111 101 101"); G('N', "110 101 101 101 101"); G('O', "010 101 101 101 010");
        G('P', "110 101 110 100 100"); G('Q', "010 101 101 110 011"); G('R', "110 101 110 101 101");
        G('S', "011 100 010 001 110"); G('T', "111 010 010 010 010"); G('U', "101 101 101 101 111");
        G('V', "101 101 101 101 010"); G('W', "101 101 111 111 101"); G('X', "101 101 010 101 101");
        G('Y', "101 101 010 010 010"); G('Z', "111 001 010 100 111");
        G('0', "111 101 101 101 111"); G('1', "010 110 010 010 111"); G('2', "110 001 010 100 111");
        G('3', "110 001 010 001 110"); G('4', "101 101 111 001 001"); G('5', "111 100 110 001 110");
        G('6', "011 100 111 101 111"); G('7', "111 001 010 010 010"); G('8', "111 101 111 101 111");
        G('9', "111 101 111 001 110");
        G('%', "101 001 010 100 101"); G('.', "000 000 000 000 010"); G(':', "000 010 000 010 000");
        G('-', "000 000 111 000 000"); G('/', "001 001 010 100 100"); G('>', "100 010 001 010 100");
        G('#', "101 111 101 111 101"); G('[', "110 100 100 100 110"); G(']', "011 001 001 001 011");
    }

    /// <summary>Draws one glyph with its top-left at (x, y); <paramref name="px"/> is the size of one font pixel.</summary>
    public static void Glyph(EffectRenderContext ctx, char c, float x, float y, float px, Vector4 color, float alpha, float additive)
    {
        var bits = c < 128 ? Table[c] : (ushort)0;
        if (bits == 0) return;
        for (var row = 0; row < Height; row++)
        {
            var r = (bits >> ((Height - 1 - row) * Width)) & 0b111;
            var col = 0;
            while (col < Width)
            {
                if ((r & (1 << (Width - 1 - col))) == 0) { col++; continue; }
                var start = col;
                while (col < Width && (r & (1 << (Width - 1 - col))) != 0) col++;
                ctx.Add(Quads.Solid(new RectF(x + start * px, y + row * px, (col - start) * px, px), color, alpha, 0, additive));
            }
        }
    }

    /// <summary>
    /// Draws <paramref name="text"/> (upper-case). Each character is replaced by a random symbol with
    /// probability <paramref name="scramble"/>, re-rolled every <paramref name="step"/>. Returns the width drawn.
    /// </summary>
    public static float Text(EffectRenderContext ctx, string text, float x, float y, float px, Vector4 color, float alpha,
                             float additive, int seed, int step, float scramble)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (scramble > 0 && c != ' ' && Hash.F(seed, i, step) < scramble)
                c = Scramble[(int)(Hash.F(seed + 1, i, step) * Scramble.Length) % Scramble.Length];
            Glyph(ctx, c, x + i * Advance * px, y, px, color, alpha, additive);
        }
        return text.Length * Advance * px;
    }

    /// <summary>Draws a non-negative integer right-aligned in <paramref name="digits"/> cells, without allocating.</summary>
    public static float Number(EffectRenderContext ctx, int value, int digits, float x, float y, float px, Vector4 color, float alpha, float additive)
    {
        value = Math.Max(0, value);
        for (var d = digits - 1; d >= 0; d--)
        {
            Glyph(ctx, (char)('0' + value % 10), x + d * Advance * px, y, px, color, alpha, additive);
            value /= 10;
            if (value == 0) break;
        }
        return digits * Advance * px;
    }
}
