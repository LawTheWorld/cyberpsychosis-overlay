using Cyberpsychosis.Core.Rendering;

namespace Cyberpsychosis.Overlay;

public sealed record PerformanceSnapshot
{
    public double Fps { get; init; }
    public double CpuFrameMs { get; init; }
    /// <summary>Effective rendering quality (after adaptive reductions).</summary>
    public RenderQuality Quality { get; init; } = new();
    public int QuadsLastFrame { get; init; }
    public int Displays { get; init; }
    public string Adapter { get; init; } = "";
    public bool SoftwareRenderer { get; init; }
    public bool YieldingToFullscreen { get; init; }
    public bool Idle { get; init; }
    public static readonly PerformanceSnapshot Empty = new();
}

/// <summary>
/// Measures frame cost and maintains the adaptive pressure level (0..<see cref="RenderQuality.MaxAdaptiveLevel"/>).
/// The level rises one step after ~1.5 s over ~80 % of the frame budget and falls one step after ~6 s with
/// lots of headroom. <see cref="RenderQuality.ApplyAdaptive"/> turns the level into concrete reductions.
/// </summary>
public sealed class PerformanceMonitor
{
    private double _emaMs;
    private double _overBudgetSeconds;
    private double _underBudgetSeconds;
    private int _framesThisSecond;
    private double _secondTimer;

    public double Fps { get; private set; }
    public double CpuFrameMs => _emaMs;
    public int AdaptiveLevel { get; private set; }

    /// <summary>Records one rendered frame.</summary>
    public void RecordFrame(double cpuMs, double dt, int fpsCap, bool autoQuality)
    {
        _emaMs = _emaMs <= 0 ? cpuMs : _emaMs + (cpuMs - _emaMs) * 0.1;
        var budget = 1000.0 / Math.Max(15, fpsCap);
        if (autoQuality)
        {
            if (_emaMs > budget * 0.8) { _overBudgetSeconds += dt; _underBudgetSeconds = 0; }
            else if (_emaMs < budget * 0.35) { _underBudgetSeconds += dt; _overBudgetSeconds = 0; }
            else { _overBudgetSeconds = 0; _underBudgetSeconds = 0; }

            if (_overBudgetSeconds > 1.5) { AdaptiveLevel = Math.Min(RenderQuality.MaxAdaptiveLevel, AdaptiveLevel + 1); _overBudgetSeconds = 0; }
            if (_underBudgetSeconds > 6) { AdaptiveLevel = Math.Max(0, AdaptiveLevel - 1); _underBudgetSeconds = 0; }
        }
        else
        {
            AdaptiveLevel = 0;
        }
        _framesThisSecond++;
        Tick(dt);
    }

    /// <summary>Advances the FPS window when no frame was rendered (idle).</summary>
    public void Tick(double dt)
    {
        _secondTimer += dt;
        if (_secondTimer >= 1.0)
        {
            Fps = _framesThisSecond / _secondTimer;
            _framesThisSecond = 0;
            _secondTimer = 0;
        }
    }
}
