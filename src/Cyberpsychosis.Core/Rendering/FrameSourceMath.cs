using System.Numerics;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Core.Rendering;

/// <summary>
/// What the live-capture binding holds, as seen by the shader (cbuffer <c>SourceKind</c>). The custom image has its
/// own binding (<c>PictureReady</c>), so both can be available in one draw.
/// </summary>
public enum FrameSourceKind
{
    /// <summary>No live capture bound.</summary>
    Procedural = 0,
    /// <summary>A picked window or display, fitted into each copy like a picture.</summary>
    Picture = 1,
    /// <summary>A captured display sampled at the screen position of each copy's source rectangle.</summary>
    Screen = 2,
}

/// <summary>
/// Reference implementation of the frame-source mapping. The pixel shader (FrameSource in overlay.hlsl) applies the
/// same formulas; keep them in sync. Pure and allocation-free so tests can pin the behaviour.
/// </summary>
public static class FrameSourceMath
{
    /// <summary>
    /// Shader modes whose <c>Color2</c> holds the source rectangle (x, y, w, h in virtual-desktop px) instead of a
    /// colour. The render context must not treat Color2.W as a blend weight for these.
    /// </summary>
    public static bool Color2IsSourceRect(float mode) => mode is (float)ShaderMode.FrameCopy or (float)ShaderMode.RecursiveWindowEcho
        or (float)ShaderMode.VerticalSliceConveyor or (float)ShaderMode.SignalInversion or (float)ShaderMode.EdgeLeakage
        or (float)ShaderMode.TearingRift or (float)ShaderMode.TimeSkip or (float)ShaderMode.PhantomFocus;

    /// <summary>
    /// Maps a copy-local UV (0..1 across the copy) to picture UV for Fit / Fill / Stretch, crop and zoom.
    /// <paramref name="inside"/> is false where a Fit picture leaves an empty band (transparent or black background).
    /// </summary>
    public static Vector2 PictureUv(Vector2 uv, float copyAspect, float pictureAspect, ImageFit fit, Vector4 crop, float scale, out bool inside)
    {
        var p = uv;
        var cropAspect = pictureAspect * crop.Z / MathF.Max(crop.W, 1e-4f);
        var ratio = copyAspect / MathF.Max(cropAspect, 1e-4f);
        switch (fit)
        {
            case ImageFit.Fit:
                if (ratio > 1) p.X = (p.X - 0.5f) * ratio + 0.5f;
                else p.Y = (p.Y - 0.5f) / ratio + 0.5f;
                break;
            case ImageFit.Fill:
                if (ratio > 1) p.Y = (p.Y - 0.5f) / ratio + 0.5f;
                else p.X = (p.X - 0.5f) * ratio + 0.5f;
                break;
        }
        p = (p - new Vector2(0.5f)) / MathF.Max(scale, 0.01f) + new Vector2(0.5f);
        inside = p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1;
        return new Vector2(crop.X, crop.Y) + p * new Vector2(crop.Z, crop.W);
    }

    /// <summary>
    /// Maps a copy-local UV to captured-display UV. <paramref name="source"/> is the screen rectangle the copy shows
    /// (virtual-desktop px); <paramref name="displayOrigin"/>/<paramref name="displaySize"/> describe the captured display.
    /// </summary>
    public static Vector2 ScreenUv(Vector2 uv, Vector4 source, Vector2 displayOrigin, Vector2 displaySize)
    {
        var px = new Vector2(source.X, source.Y) + uv * new Vector2(source.Z, source.W);
        return Vector2.Clamp((px - displayOrigin) / Vector2.Max(displaySize, Vector2.One), Vector2.Zero, Vector2.One);
    }

    /// <summary>History slot for a copy delayed by <paramref name="lagMs"/>, given the newest slot and capture interval.</summary>
    public static int HistorySlot(float lagMs, int head, int count, float intervalMs)
    {
        if (count <= 1) return Math.Max(0, head);
        var back = Math.Clamp((int)MathF.Round(lagMs / MathF.Max(intervalMs, 1)), 0, count - 1);
        return ((head - back) % count + count) % count;
    }
}
