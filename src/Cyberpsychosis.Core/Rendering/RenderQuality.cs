using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Core.Rendering;

public enum QualityTier { Performance, Balanced, High, Ultra, Cinematic }

public enum AntiAliasingMode { Off = 1, X4 = 4, X8 = 8 }

/// <summary>
/// Concrete rendering parameters resolved from the Visual Quality slider (0–100), the optional Advanced
/// Graphics overrides and the adaptive pressure level. Quality controls fidelity only; it never changes
/// effect strength, frequency, coverage or simultaneous-effect limits — except <see cref="DensityFactor"/>,
/// which adaptive quality lowers only as a last resort (and which is reported in the UI).
/// </summary>
public sealed record RenderQuality
{
    /// <summary>User slider value (0–100) before adaptive reductions.</summary>
    public double Requested { get; init; } = 70;
    /// <summary>Tier of the effective (post-adaptive) settings.</summary>
    public QualityTier Tier { get; init; } = QualityTier.High;
    /// <summary>Back-buffer scale (0.5–1). Below 1 DirectComposition upscales bilinearly (soft, not blocky).</summary>
    public float RenderScale { get; init; } = 1f;
    /// <summary>Supersampling taps for hard-edged procedural patterns (1, 4, 8).</summary>
    public int AaSamples { get; init; } = 4;
    /// <summary>Noise/grain fidelity 0..1 (coarse 4 px cells → fine interpolated grain).</summary>
    public float Grain { get; init; } = 0.7f;
    /// <summary>Dither soft gradients against 8-bit banding.</summary>
    public bool Dither { get; init; } = true;
    /// <summary>Analytic anti-aliased quad edges.</summary>
    public bool EdgeAa { get; init; } = true;
    /// <summary>Geometric detail of effects (fragments, shards, slices, particles), 0.4..1.</summary>
    public double Detail { get; init; } = 1;
    /// <summary>Temporal detail (afterimage/echo/trail sample counts), 0.3..1.</summary>
    public double Temporal { get; init; } = 1;
    /// <summary>Scheduling density factor. 1 unless adaptive quality had to go beyond rendering reductions.</summary>
    public double DensityFactor { get; init; } = 1;
    /// <summary>Adaptive pressure level that produced this (0 = none).</summary>
    public int AdaptiveLevel { get; init; }

    /// <summary>Highest adaptive level: 6 rendering reductions, then 3 density reductions.</summary>
    public const int MaxAdaptiveLevel = 9;
    public const int FirstDensityLevel = 7;

    public static QualityTier TierOf(double slider) => slider switch
    {
        < 25 => QualityTier.Performance,
        < 50 => QualityTier.Balanced,
        < 75 => QualityTier.High,
        < 95 => QualityTier.Ultra,
        _ => QualityTier.Cinematic,
    };

    public static string TierName(QualityTier t) => t.ToString().ToUpperInvariant();

    /// <summary>Parameters for a slider value, without overrides or adaptive reductions.</summary>
    public static RenderQuality FromSlider(double slider)
    {
        var q = double.IsFinite(slider) ? Math.Clamp(slider, 0, 100) : 70;
        var tier = TierOf(q);
        return new RenderQuality
        {
            Requested = q,
            Tier = tier,
            // Native resolution from BALANCED up; PERFORMANCE renders at 70–85 %.
            RenderScale = tier == QualityTier.Performance ? (float)(0.70 + 0.15 * q / 24.0) : 1f,
            AaSamples = tier switch { QualityTier.Performance => 1, QualityTier.Balanced or QualityTier.High => 4, _ => 8 },
            Grain = (float)(q / 100.0),
            Dither = q >= 50,
            EdgeAa = q >= 25,
            Detail = 0.55 + 0.45 * Smooth(q / 100.0),
            Temporal = 0.4 + 0.6 * Smooth(q / 100.0),
        };
    }

    /// <summary>Resolves settings: slider (or Advanced overrides) followed by the adaptive pressure level.</summary>
    public static RenderQuality Resolve(PerformanceSettings p, int adaptiveLevel = 0)
    {
        var r = FromSlider(p.VisualQuality);
        if (p.AdvancedGraphics)
        {
            r = r with
            {
                RenderScale = (float)Math.Clamp(p.RenderScale, 0.5, 1.0),
                AaSamples = (int)p.AntiAliasing,
                Grain = (float)Math.Clamp(p.ShaderQuality / 100.0, 0, 1),
                Dither = p.Dither,
                EdgeAa = p.AntiAliasing != AntiAliasingMode.Off || p.ShaderQuality >= 25,
                Detail = 0.4 + 0.6 * Math.Clamp(p.ParticleDetail / 100.0, 0, 1),
                Temporal = 0.3 + 0.7 * Math.Clamp(p.TemporalQuality / 100.0, 0, 1),
            };
        }
        return ApplyAdaptive(r, p.AutoQuality ? adaptiveLevel : 0);
    }

    /// <summary>
    /// Adaptive reductions, in order: expensive sampling, buffer resolution, temporal processing, particle
    /// detail, shader complexity — and only then scheduling density (levels 7–9).
    /// </summary>
    public static RenderQuality ApplyAdaptive(RenderQuality r, int level)
    {
        level = Math.Clamp(level, 0, MaxAdaptiveLevel);
        if (level == 0) return r;
        var aa = r.AaSamples;
        var scale = r.RenderScale;
        var temporal = r.Temporal;
        var detail = r.Detail;
        var grain = r.Grain;
        var dither = r.Dither;
        if (level >= 1) aa = Math.Min(aa, 4);
        if (level >= 2) aa = 1;
        if (level >= 3) scale = MathF.Min(scale, 0.85f);
        if (level >= 4) temporal = Math.Min(temporal, 0.5);
        if (level >= 5) detail = Math.Min(detail, 0.6);
        if (level >= 6) { grain = MathF.Min(grain, 0.2f); dither = false; scale = MathF.Min(scale, 0.7f); }
        var density = level >= FirstDensityLevel ? 1.0 - 0.2 * (level - FirstDensityLevel + 1) : 1.0;
        var effectiveSlider = Math.Min(r.Requested, 100 - level * 12);
        return r with
        {
            AaSamples = aa, RenderScale = scale, Temporal = temporal, Detail = detail, Grain = grain, Dither = dither,
            DensityFactor = density, AdaptiveLevel = level, Tier = TierOf(effectiveSlider),
        };
    }

    private static double Smooth(double x) => x * x * (3 - 2 * x);
}
