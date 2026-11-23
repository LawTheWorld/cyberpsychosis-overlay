namespace Cyberpsychosis.Audio;

/// <summary>
/// Which sound family accompanies each visual event. Effects map by id; unknown ids are silent. Kept as data so
/// the Audio Studio can show it and tests can check every registered effect.
/// </summary>
public static class AudioCueMap
{
    public static readonly IReadOnlyDictionary<string, string> Effects = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["rgb-desync"] = "temporal-desync",
        ["block-corruption"] = "glitch-burst",
        ["window-fragmentation"] = "glitch-burst",
        ["ghost-frames"] = "temporal-desync",
        ["hud-corruption"] = "cyberware-warning",
        ["border-instability"] = "electronic-pulse",
        ["warning-storm"] = "cyberware-warning",
        ["digital-noise"] = "glitch-burst",
        ["data-tearing"] = "glitch-burst",
        ["corrupted-grid"] = "electronic-pulse",
        ["neural-pulse"] = "electronic-pulse",
        ["peripheral"] = "neural-interference",
        ["reality-desync"] = "temporal-desync",
        ["chromatic-shockwave"] = "electronic-pulse",
        ["signal-decay"] = "signal-corruption",
        ["frame-collapse"] = "glitch-burst",
        ["pixel-bleeding"] = "glitch-burst",
        ["temporal-echo"] = "temporal-desync",
        ["data-rot"] = "signal-corruption",
        ["phantom-diagnostics"] = "cyberware-warning",
        ["ghost-signals"] = "neural-interference",
        ["optical-recalibration"] = "optical-recovery",
        ["false-window-echo"] = "temporal-desync",
        ["neural-intrusion"] = "neural-interference",
        ["neural-fracture"] = "glitch-burst",
        ["reality-shatter"] = "breakdown",
        ["signal-cascade"] = "signal-corruption",
        ["digital-afterburn"] = "temporal-desync",
        ["optical-overload"] = "electronic-pulse",
        ["temporal-stutter"] = "temporal-desync",
        ["cyberware-feedback"] = "cyberware-warning",
        ["neural-static-storm"] = "neural-interference",
        ["frame-dislocation"] = "glitch-burst",
        ["perception-collapse"] = "breakdown",
        // "scanlines" stays silent on purpose (long, low-key background effect); "sandevistan" has its own cues.
    };

    public const string SandevistanActivate = "sandevistan-activate";
    public const string SandevistanLoop = "sandevistan-loop";
    public const string SandevistanDeactivate = "sandevistan-deactivate";
    public const string EpisodeStart = "neural-interference";
    public const string EpisodeHeavyStart = "breakdown";
    public const string Recovery = "optical-recovery";
    public const string EventStart = "cyberware-warning";

    public static string? ForEffect(string id) => Effects.TryGetValue(id, out var c) ? c : null;
}
