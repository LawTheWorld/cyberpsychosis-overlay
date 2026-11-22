namespace Cyberpsychosis.Core.Rendering;

/// <summary>What the user is currently looking at, derived from the foreground window's bounds and style.</summary>
public enum ForegroundContext
{
    /// <summary>The desktop/shell or nothing identifiable has focus.</summary>
    Desktop,
    /// <summary>A normal, decorated application window.</summary>
    Application,
    /// <summary>A captionless window that covers its whole monitor — typically a borderless-windowed game or video.</summary>
    BorderlessFullscreen,
}

/// <summary>
/// Position of a visible top-level window. Only bounds and a few flags are recorded — never titles,
/// process names or contents.
/// </summary>
public readonly record struct TrackedWindow(long Handle, RectF Bounds, int ZOrder, bool IsForeground, bool IsMaximized);

/// <summary>Immutable snapshot of window positions, published by the window tracker to the render thread.</summary>
public sealed class WindowSnapshot
{
    public static readonly WindowSnapshot Empty = new(Array.Empty<TrackedWindow>(), ForegroundContext.Desktop, null);

    public WindowSnapshot(TrackedWindow[] windows, ForegroundContext context, RectF? foregroundBounds)
    {
        Windows = windows;
        Context = context;
        ForegroundBounds = foregroundBounds;
    }

    /// <summary>Top-level windows in z-order (front first).</summary>
    public IReadOnlyList<TrackedWindow> Windows { get; }
    public ForegroundContext Context { get; }
    public RectF? ForegroundBounds { get; }
    public int Count => Windows.Count;

    public bool TryGet(long handle, out TrackedWindow window)
    {
        var list = Windows;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Handle != handle) continue;
            window = list[i];
            return true;
        }
        window = default;
        return false;
    }

    /// <summary>True when the foreground window is a borderless-fullscreen window on <paramref name="surface"/>.</summary>
    public bool IsGameLike(DisplaySurface surface)
        => Context == ForegroundContext.BorderlessFullscreen && ForegroundBounds is { } fb && fb.Intersects(surface.Bounds);
}
