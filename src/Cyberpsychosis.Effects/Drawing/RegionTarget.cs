using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Drawing;

/// <summary>
/// The screen region an instance corrupts. Chosen once at spawn: an event's focus window/region, a
/// tracked window on the instance's display (front-most and foreground windows preferred), the whole
/// display when a borderless-fullscreen window (typically a game) has focus, or a synthetic region.
/// Window targets follow the window if it moves. Only bounds are used — never window contents.
/// </summary>
public sealed class RegionTarget
{
    private RectF _last;

    private RegionTarget(long handle, RectF rect, RegionKind kind)
    {
        Handle = handle;
        _last = rect;
        Kind = kind;
    }

    public enum RegionKind { Synthetic, Window, FullDisplay }

    public long Handle { get; }
    public RegionKind Kind { get; }
    public bool IsWindow => Kind == RegionKind.Window;
    /// <summary>Bounds at spawn (or the last known bounds).</summary>
    public RectF Initial => _last;

    /// <param name="minFrac">Minimum synthetic region size as a fraction of the display (at coverage 0).</param>
    /// <param name="maxFrac">Maximum synthetic region size as a fraction of the display (at coverage 1).</param>
    /// <param name="preferWindows">If false, windows are only used when an event focuses one.</param>
    public static RegionTarget Pick(SpawnContext ctx, IRandomSource rng, float minFrac = 0.2f, float maxFrac = 0.7f, bool preferWindows = true)
    {
        var surf = ctx.Surface.Bounds;
        var snap = ctx.Windows;

        if (ctx.FocusWindow is { } fh && snap.TryGet(fh, out var fw) && fw.Bounds.Intersects(surf))
            return new RegionTarget(fh, fw.Bounds, RegionKind.Window);
        if (ctx.Focus is { } focus && focus.Intersects(surf))
            return new RegionTarget(0, focus.Intersect(surf), RegionKind.Synthetic);
        if (snap.IsGameLike(ctx.Surface))
            return new RegionTarget(0, surf, RegionKind.FullDisplay);

        if (preferWindows && snap.Count > 0)
        {
            // Weighted pick among the front-most windows on this display; foreground counts triple.
            Span<int> idx = stackalloc int[6];
            Span<float> weight = stackalloc float[6];
            var n = 0;
            var total = 0f;
            for (var i = 0; i < snap.Count && n < idx.Length; i++)
            {
                var w = snap.Windows[i];
                if (!w.Bounds.Intersects(surf)) continue;
                var inter = w.Bounds.Intersect(surf);
                if (inter.Width < 120 || inter.Height < 80) continue;
                var wt = (w.IsForeground ? 3f : 1f) / (1 + n * 0.6f);
                idx[n] = i;
                weight[n] = wt;
                total += wt;
                n++;
            }
            if (n > 0)
            {
                var roll = (float)rng.NextDouble() * total;
                for (var k = 0; k < n; k++)
                {
                    roll -= weight[k];
                    if (roll > 0 && k < n - 1) continue;
                    var w = snap.Windows[idx[k]];
                    return new RegionTarget(w.Handle, w.Bounds, RegionKind.Window);
                }
            }
        }

        return new RegionTarget(0, Synthetic(surf, ctx.Coverage, rng, minFrac, maxFrac), RegionKind.Synthetic);
    }

    public static RectF Synthetic(RectF surf, double coverage, IRandomSource rng, float minFrac, float maxFrac)
    {
        var c = (float)Math.Clamp(coverage, 0.1, 1);
        var frac = minFrac + (maxFrac - minFrac) * c;
        var w = surf.Width * frac * rng.RangeF(0.7, 1.15);
        var h = surf.Height * frac * rng.RangeF(0.6, 1.1);
        w = MathF.Min(w, surf.Width);
        h = MathF.Min(h, surf.Height);
        var x = surf.X + (float)rng.NextDouble() * (surf.Width - w);
        var y = surf.Y + (float)rng.NextDouble() * (surf.Height - h);
        return new RectF(x, y, w, h);
    }

    /// <summary>Current bounds (follows a tracked window), clipped to the display.</summary>
    public RectF Current(EffectRenderContext ctx)
    {
        if (Kind == RegionKind.Window && ctx.Windows.TryGet(Handle, out var w)) _last = w.Bounds;
        else if (Kind == RegionKind.FullDisplay) _last = ctx.Surface.Bounds;
        var clipped = _last.Intersect(ctx.Surface.Bounds);
        return clipped.IsEmpty ? _last : clipped;
    }
}
