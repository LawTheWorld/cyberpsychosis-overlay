using System.Numerics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;

namespace Cyberpsychosis.Rendering;

/// <summary>Resolved frame-source state for one draw (which kind, how to map it, which history slice is newest).</summary>
public readonly record struct FrameSourceConstants
{
    public FrameSourceKind Kind { get; init; }
    public ImageFit Fit { get; init; }
    public float PictureAspect { get; init; }
    public float Opacity { get; init; }
    public Vector4 Crop { get; init; }
    public float Scale { get; init; }
    public bool BlackBackground { get; init; }
    public int HistoryHead { get; init; }
    public int HistoryCount { get; init; }
    public float HistoryIntervalMs { get; init; }
    public bool FixedRegion { get; init; }

    public static FrameSourceConstants Procedural => default;

    /// <summary>Mapping fields from the user's settings; the caller sets Kind, aspect and history.</summary>
    public static FrameSourceConstants From(FrameSourceSettings s) => new()
    {
        Fit = s.EffectiveFit,
        Opacity = (float)s.ImageOpacity,
        Crop = new Vector4((float)s.CropX, (float)s.CropY, (float)s.CropWidth, (float)s.CropHeight),
        Scale = (float)s.ImageScale,
        BlackBackground = s.Background == ImageBackground.Black,
        FixedRegion = s.LiveRegion == LiveRegion.FixedRegion,
        HistoryCount = 1,
        PictureAspect = 1,
    };
}
