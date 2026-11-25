namespace Cyberpsychosis.Core.Model;

/// <summary>Where frame-based effects (Frame Multiplication, Recursive Window Echo, Time Skip…) take their imagery from.</summary>
public enum FrameSourceMode
{
    /// <summary>The generated skyline. Clearly procedural; never presented as the screen.</summary>
    Procedural,
    /// <summary>A picture the user imported (file reference only; the file is never changed or copied).</summary>
    CustomImage,
    /// <summary>Windows Graphics Capture of a display (or a window picked by the user), after explicit consent.</summary>
    LiveScreen,
}

public enum ImageFit { Fit, Fill, Stretch }

/// <summary>What fills the empty bands of a Fit image (or transparent pixels never get a colour of their own).</summary>
public enum ImageBackground { Transparent, Black }

/// <summary>Which part of a captured display a copy shows.</summary>
public enum LiveRegion
{
    /// <summary>The screen directly under the effect (the screen itself appears to duplicate).</summary>
    UnderEffect,
    /// <summary>The fixed source region (crop rectangle) of the display.</summary>
    FixedRegion,
}

/// <summary>
/// Global frame-source settings (machine-level, not part of a visual profile, never touched by profile switches).
/// <see cref="Mode"/> is the global source every compatible effect inherits; <see cref="Overrides"/> holds the
/// explicit per-effect choices (Advanced Mode). Live capture needs <see cref="LiveConsent"/>: a Live Screen preference
/// alone never captures anything. Captured frames stay in GPU memory and are never saved or uploaded.
/// </summary>
public sealed class FrameSourceSettings
{
    /// <summary>
    /// The global (preferred) source. New configurations prefer Live Screen; capture still waits for
    /// <see cref="LiveConsent"/>, and until then effects show procedural imagery with a status explaining why.
    /// A saved choice is never changed by this default.
    /// </summary>
    public FrameSourceMode Mode { get; set; } = FrameSourceMode.LiveScreen;

    /// <summary>
    /// Explicit per-effect sources (effect id → mode). An effect without an entry uses the global <see cref="Mode"/>.
    /// Only frame-based effects read this; entries for other effects are ignored.
    /// </summary>
    public Dictionary<string, FrameSourceMode> Overrides { get; set; } = new(StringComparer.Ordinal);
    public const int MaxOverrides = 64;

    /// <summary>The source an effect uses: its override, else the global mode.</summary>
    public FrameSourceMode Effective(string effectId) => Overrides.TryGetValue(effectId, out var m) ? m : Mode;

    /// <summary>True when the global source or any override uses <paramref name="mode"/>.</summary>
    public bool Needs(FrameSourceMode mode)
    {
        if (Mode == mode) return true;
        foreach (var m in Overrides.Values) if (m == mode) return true;
        return false;
    }

    /// <summary>Live capture may run: something uses Live Screen and the user allowed capture.</summary>
    public bool WantsLiveCapture => LiveConsent && Needs(FrameSourceMode.LiveScreen);

    /// <summary>Sets (or, with null, clears) an effect's explicit source.</summary>
    public void SetOverride(string effectId, FrameSourceMode? mode)
    {
        if (mode is { } m) Overrides[effectId] = m;
        else Overrides.Remove(effectId);
    }

    /// <summary>"Apply to all": every effect inherits the global source again. Returns how many overrides were replaced.</summary>
    public int ApplyGlobalToAll()
    {
        var n = Overrides.Count;
        Overrides.Clear();
        return n;
    }

    // ---- Custom image
    /// <summary>Absolute path of the user's image. Referenced only; empty = none.</summary>
    public string ImagePath { get; set; } = "";
    public ImageFit Fit { get; set; } = ImageFit.Fill;
    /// <summary>False = stretch to the copy regardless of <see cref="Fit"/>.</summary>
    public bool MaintainAspect { get; set; } = true;
    /// <summary>Crop / source region in normalised image (or display) coordinates.</summary>
    public double CropX { get; set; }
    public double CropY { get; set; }
    public double CropWidth { get; set; } = 1;
    public double CropHeight { get; set; } = 1;
    /// <summary>Zoom inside each copy (1 = as fitted).</summary>
    public double ImageScale { get; set; } = 1;
    public double ImageOpacity { get; set; } = 1;
    public ImageBackground Background { get; set; } = ImageBackground.Transparent;

    // ---- Live screen
    /// <summary>The user explicitly allowed live screen capture in this app (revocable at any time).</summary>
    public bool LiveConsent { get; set; }
    public LiveRegion LiveRegion { get; set; } = LiveRegion.UnderEffect;
    /// <summary>Capture sampling rate (frames per second, 5..60).</summary>
    public int CaptureFps { get; set; } = 30;
    /// <summary>Frames of history kept for temporal delay (1..4 native-resolution textures per captured source).</summary>
    public int HistoryFrames { get; set; } = 3;

    public const int MaxHistoryFrames = 4;
    public const int MaxImageDimension = 4096;

    public FrameSourceSettings Clone()
    {
        var c = (FrameSourceSettings)MemberwiseClone();
        c.Overrides = new Dictionary<string, FrameSourceMode>(Overrides ?? new(), StringComparer.Ordinal);
        return c;
    }

    /// <summary>Clamps every value into range (NaN → default). Returns the same instance.</summary>
    public FrameSourceSettings Sanitize()
    {
        if (!Enum.IsDefined(Mode)) Mode = FrameSourceMode.Procedural;
        var overrides = new Dictionary<string, FrameSourceMode>(StringComparer.Ordinal);
        foreach (var (id, m) in Overrides ?? new())
            if (!string.IsNullOrWhiteSpace(id) && Enum.IsDefined(m) && overrides.Count < MaxOverrides) overrides[id] = m;
        Overrides = overrides;
        if (!Enum.IsDefined(Fit)) Fit = ImageFit.Fill;
        if (!Enum.IsDefined(Background)) Background = ImageBackground.Transparent;
        if (!Enum.IsDefined(LiveRegion)) LiveRegion = LiveRegion.UnderEffect;
        ImagePath ??= "";
        CropX = C(CropX, 0, 0.95, 0);
        CropY = C(CropY, 0, 0.95, 0);
        CropWidth = C(CropWidth, 0.05, 1 - CropX, 1);
        CropHeight = C(CropHeight, 0.05, 1 - CropY, 1);
        ImageScale = C(ImageScale, 0.25, 4, 1);
        ImageOpacity = C(ImageOpacity, 0.1, 1, 1);
        CaptureFps = Math.Clamp(CaptureFps, 5, 60);
        HistoryFrames = Math.Clamp(HistoryFrames, 1, MaxHistoryFrames);
        return this;
    }

    /// <summary>The fit actually applied (Stretch when aspect is not maintained).</summary>
    public ImageFit EffectiveFit => MaintainAspect ? Fit : ImageFit.Stretch;

    private static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, Math.Max(min, max)) : fallback;
}
