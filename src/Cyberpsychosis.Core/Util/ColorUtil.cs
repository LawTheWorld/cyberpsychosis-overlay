using System.Globalization;
using System.Numerics;

namespace Cyberpsychosis.Core.Util;

public static class ColorUtil
{
    /// <summary>Parses #RRGGBB or #AARRGGBB into straight (non-premultiplied) RGBA.</summary>
    public static bool TryParseHex(string? hex, out Vector4 color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim().TrimStart('#');
        if (s.Length != 6 && s.Length != 8) return false;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        float a = 1f;
        if (s.Length == 8) a = ((v >> 24) & 0xFF) / 255f;
        color = new Vector4(((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, a);
        return true;
    }

    public static Vector4 ParseHexOr(string? hex, Vector4 fallback) => TryParseHex(hex, out var c) ? c : fallback;

    public static string ToHex(Vector4 c)
    {
        static int B(float f) => (int)Math.Round(Math.Clamp(f, 0f, 1f) * 255);
        return $"#{B(c.X):X2}{B(c.Y):X2}{B(c.Z):X2}";
    }

    public static bool IsValidHex(string? hex) => TryParseHex(hex, out _);

    public static Vector4 WithAlpha(this Vector4 c, float a) => new(c.X, c.Y, c.Z, a);
}
