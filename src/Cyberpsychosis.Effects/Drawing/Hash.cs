namespace Cyberpsychosis.Effects.Drawing;

/// <summary>Allocation-free deterministic hashing for per-frame randomness (same input → same output).</summary>
public static class Hash
{
    public static uint U(uint v)
    {
        // PCG-style integer hash (matches the HLSL helper in overlay.hlsl).
        var state = v * 747796405u + 2891336453u;
        var word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
        return (word >> 22) ^ word;
    }

    public static float F(int a) => U((uint)a) / (float)uint.MaxValue;
    public static float F(int a, int b) => U((uint)a * 1973u + U((uint)b)) / (float)uint.MaxValue;
    public static float F(int a, int b, int c) => U((uint)a * 1973u + U((uint)b * 9277u + U((uint)c))) / (float)uint.MaxValue;

    /// <summary>Signed value in -1..1.</summary>
    public static float S(int a, int b) => F(a, b) * 2f - 1f;
    public static float S(int a, int b, int c) => F(a, b, c) * 2f - 1f;
}
