namespace Cyberpsychosis.Core.Safety;

/// <summary>
/// Photosensitivity guard. Every effect onset that covers a large part of a display must acquire a
/// token here first. At most <see cref="MaxPerSecond"/> onsets are allowed in any sliding one-second
/// window, and the value is hard-capped at 3 per second (WCAG 2.3.1 general flash threshold).
/// </summary>
public sealed class FlashGuard
{
    public const double HardMaxPerSecond = 3;
    private readonly Queue<double> _onsets = new();
    private double _maxPerSecond = 2;

    public double MaxPerSecond
    {
        get => _maxPerSecond;
        set => _maxPerSecond = Math.Clamp(double.IsNaN(value) ? 0 : value, 0, HardMaxPerSecond);
    }

    public bool TryAcquire(double nowSeconds)
    {
        while (_onsets.Count > 0 && nowSeconds - _onsets.Peek() >= 1.0) _onsets.Dequeue();
        if (_onsets.Count + 1 > Math.Floor(_maxPerSecond)) return false;
        _onsets.Enqueue(nowSeconds);
        return true;
    }

    public void Reset() => _onsets.Clear();
}

/// <summary>Central constants for photosensitivity-conscious rendering.</summary>
public static class SafetyLimits
{
    /// <summary>Elements covering more than this fraction of a display are "large area".</summary>
    public const double LargeAreaFraction = 0.10;
    /// <summary>Minimum fade-in/out time for large-area elements, so they never pop in as a flash.</summary>
    public const double MinLargeAreaFadeSeconds = 0.25;
    /// <summary>Absolute ceiling for any single overlay element's opacity.</summary>
    public const double AbsoluteMaxOpacity = 0.95;
    /// <summary>Opacity multiplier applied to all effects in reduced-motion mode.</summary>
    public const double ReducedMotionOpacityScale = 0.7;
}
