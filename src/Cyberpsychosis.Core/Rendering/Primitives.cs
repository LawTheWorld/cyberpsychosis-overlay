using System.Numerics;
using System.Runtime.InteropServices;

namespace Cyberpsychosis.Core.Rendering;

/// <summary>Axis-aligned rectangle in physical pixels (virtual-desktop coordinates unless noted).</summary>
public readonly record struct RectF(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public float CenterX => X + Width * 0.5f;
    public float CenterY => Y + Height * 0.5f;
    public float Area => MathF.Max(0, Width) * MathF.Max(0, Height);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Intersects(in RectF o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

    public RectF Intersect(in RectF o)
    {
        var x = MathF.Max(X, o.X);
        var y = MathF.Max(Y, o.Y);
        var r = MathF.Min(Right, o.Right);
        var b = MathF.Min(Bottom, o.Bottom);
        return r > x && b > y ? new RectF(x, y, r - x, b - y) : default;
    }

    public RectF Inflate(float dx, float dy) => new(X - dx, Y - dy, Width + 2 * dx, Height + 2 * dy);
    public RectF Offset(float dx, float dy) => new(X + dx, Y + dy, Width, Height);
    public static RectF FromLTRB(float l, float t, float r, float b) => new(l, t, r - l, b - t);
}

/// <summary>A display the overlay renders to.</summary>
public sealed record DisplaySurface(int Index, string DeviceName, RectF Bounds, bool IsPrimary, float DpiScale)
{
    public float Area => Bounds.Area;
}

/// <summary>Pixel shader modes understood by shaders/overlay.hlsl. Keep in sync with the HLSL switch.</summary>
public enum ShaderMode
{
    Solid = 0,
    NoiseBlocks = 1,
    Scanlines = 2,
    SoftBand = 3,
    Ring = 4,
    Grid = 5,
    EdgeNoise = 6,
    Frame = 7,
    CodecBlocks = 8,
    Glyph = 9,
    /// <summary>Field of displaced, channel-split horizontal data slices (per-pixel detail).</summary>
    Slices = 10,
    /// <summary>Voronoi fracture: anti-aliased cracks with a growing radial reveal and tinted shard fills.</summary>
    Shards = 11,
    /// <summary>Directional chromatic motion streak with a bright head and a soft cross profile.</summary>
    Streak = 12,
    /// <summary>A copy of the frame source (live screen region, custom image or procedural skyline) with RGB split.</summary>
    FrameCopy = 13,
    RecursiveWindowEcho = 14,
    VerticalSliceConveyor = 15,
    GhostCascade = 16,
    RetinalScanFailure = 17,
    SignalInversion = 18,
    DataRainBurst = 19,
    NeuralPulseRupture = 20,
    EdgeLeakage = 21,
    TearingRift = 22,
    TimeSkip = 23,
    PhantomFocus = 24,
}

/// <summary>
/// One GPU-instanced quad. Layout mirrors the HLSL <c>Instance</c> struct (5 × float4 = 80 bytes).
/// Colors are straight alpha; the shader premultiplies.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct QuadInstance
{
    public Vector4 Rect;    // x, y, w, h in virtual-desktop pixels
    public Vector4 Color;   // primary rgba
    public Vector4 Color2;  // secondary rgba
    public Vector4 Params;  // mode-specific
    public Vector4 Params2; // x = mode, y = seed, z = additive (0..1), w = time offset

    public const int SizeInBytes = 80;

    public ShaderMode Mode
    {
        readonly get => (ShaderMode)(int)Params2.X;
        set => Params2.X = (int)value;
    }

    public float Alpha
    {
        readonly get => Color.W;
        set => Color.W = value;
    }

    public readonly float Area => MathF.Max(0, Rect.Z) * MathF.Max(0, Rect.W);
}

/// <summary>Reusable, growable array of quads for a frame. Never shrinks to avoid per-frame allocations.</summary>
public sealed class QuadBatch
{
    private QuadInstance[] _items;
    public QuadBatch(int initialCapacity = 512) { _items = new QuadInstance[Math.Max(16, initialCapacity)]; }

    public int Count { get; private set; }
    public int Capacity => _items.Length;
    /// <summary>Hard limit to protect the GPU from runaway effects.</summary>
    public int MaxQuads { get; set; } = 20000;

    public void Clear() => Count = 0;

    public bool Add(in QuadInstance q)
    {
        if (Count >= MaxQuads) return false;
        if (Count == _items.Length) Array.Resize(ref _items, Math.Min(_items.Length * 2, MaxQuads));
        _items[Count++] = q;
        return true;
    }

    public ReadOnlySpan<QuadInstance> AsSpan() => new(_items, 0, Count);
    public Span<QuadInstance> AsWritableSpan() => new(_items, 0, Count);
}
