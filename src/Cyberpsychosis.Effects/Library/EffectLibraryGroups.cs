namespace Cyberpsychosis.Effects.Library;

/// <summary>
/// Display groups for the Effects library (UI 2.0). This is presentation only: the engine's
/// <see cref="Core.Effects.EffectCategory"/> metadata is unchanged. Any id not listed here falls into
/// <see cref="EffectGroup.Other"/>, so a newly registered effect can never be hidden from the library.
/// </summary>
public enum EffectGroup
{
    FrameManipulation,
    TemporalDistortion,
    OpticalCorruption,
    NeuralHud,
    DigitalInterference,
    Other,
}

/// <summary>Status filter of the Effects library.</summary>
public enum EffectStatusFilter { All, Enabled, Disabled, Favorites }

public static class EffectLibraryGroups
{
    public static string DisplayName(this EffectGroup g) => g switch
    {
        EffectGroup.FrameManipulation => "Frame manipulation",
        EffectGroup.TemporalDistortion => "Temporal distortion",
        EffectGroup.OpticalCorruption => "Optical corruption",
        EffectGroup.NeuralHud => "Neural / HUD",
        EffectGroup.DigitalInterference => "Digital interference",
        _ => "Other",
    };

    private static readonly Dictionary<string, EffectGroup> Map = Build();

    private static Dictionary<string, EffectGroup> Build()
    {
        var map = new Dictionary<string, EffectGroup>(StringComparer.Ordinal);
        void Add(EffectGroup g, params string[] ids) { foreach (var id in ids) map.Add(id, g); }
        Add(EffectGroup.FrameManipulation, "window-fragmentation", "border-instability", "data-tearing", "frame-collapse", "false-window-echo",
            "frame-dislocation", "frame-multiplication", "recursive-window-echo", "vertical-slice-conveyor", "edge-leakage", "tearing-rift");
        Add(EffectGroup.TemporalDistortion, "ghost-frames", "sandevistan", "reality-desync", "temporal-echo", "digital-afterburn",
            "temporal-stutter", "ghost-cascade", "time-skip");
        Add(EffectGroup.OpticalCorruption, "rgb-desync", "chromatic-shockwave", "pixel-bleeding", "optical-recalibration", "reality-shatter",
            "optical-overload", "signal-inversion");
        Add(EffectGroup.NeuralHud, "hud-corruption", "warning-storm", "neural-pulse", "phantom-diagnostics", "neural-intrusion", "neural-fracture",
            "cyberware-feedback", "perception-collapse", "retinal-scan-failure", "neural-pulse-rupture", "phantom-focus");
        Add(EffectGroup.DigitalInterference, "block-corruption", "digital-noise", "scanlines", "corrupted-grid", "peripheral", "signal-decay",
            "data-rot", "ghost-signals", "signal-cascade", "neural-static-storm", "data-rain-burst");
        return map;
    }

    /// <summary>Ids with an explicit group (for tests).</summary>
    public static IReadOnlyCollection<string> MappedIds => Map.Keys;

    public static EffectGroup GroupOf(string id) => Map.TryGetValue(id, out var g) ? g : EffectGroup.Other;

    /// <summary>
    /// Library filter: group (null = all), status, and a case-insensitive search over name, code, description and group.
    /// </summary>
    public static bool Matches(string id, string name, string code, string description, bool enabled, bool favorite,
                               string? search, EffectGroup? group, EffectStatusFilter status)
    {
        var g = GroupOf(id);
        if (group is { } want && g != want) return false;
        switch (status)
        {
            case EffectStatusFilter.Enabled when !enabled:
            case EffectStatusFilter.Disabled when enabled:
            case EffectStatusFilter.Favorites when !favorite:
                return false;
        }
        if (string.IsNullOrWhiteSpace(search)) return true;
        var s = search.Trim();
        return name.Contains(s, StringComparison.OrdinalIgnoreCase) || code.Contains(s, StringComparison.OrdinalIgnoreCase)
            || description.Contains(s, StringComparison.OrdinalIgnoreCase) || g.DisplayName().Contains(s, StringComparison.OrdinalIgnoreCase)
            || id.Contains(s, StringComparison.OrdinalIgnoreCase);
    }
}
