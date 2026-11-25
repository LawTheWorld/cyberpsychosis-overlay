namespace Cyberpsychosis.Audio;

/// <summary>
/// The cues one sound pack uses for each engine moment. <see cref="Alias"/> translates the original pack's cue
/// ids (which timeline and episode audio lanes store) to this pack's equivalents.
/// </summary>
public sealed record CueSet(
    string Pack,
    IReadOnlyDictionary<string, string> Effects,
    string SandevistanActivate,
    string SandevistanLoop,
    string SandevistanDeactivate,
    string EpisodeStart,
    string EpisodeHeavyStart,
    string NeuralCollapseStart,
    string Recovery,
    string EventStart,
    string Atmosphere,
    IReadOnlyDictionary<string, string> Alias)
{
    public string? ForEffect(string id) => Effects.TryGetValue(id, out var c) ? c : null;
    public string Resolve(string cue) => Alias.TryGetValue(cue, out var a) ? a : cue;
}

/// <summary>
/// Which sound family accompanies each visual event, per sound pack. Effects map by id; unknown ids are silent.
/// Kept as data so the Audio Studio can show it and tests can check every registered effect.
/// </summary>
public static class AudioCueMap
{
    public const string OriginalPack = "original";
    public const string LibraryPack = SampleLibrary.PackId;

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
        ["frame-multiplication"] = "temporal-desync",
        ["recursive-window-echo"] = "temporal-desync",
        ["vertical-slice-conveyor"] = "glitch-burst",
        ["ghost-cascade"] = "temporal-desync",
        ["retinal-scan-failure"] = "cyberware-warning",
        ["signal-inversion"] = "signal-corruption",
        ["data-rain-burst"] = "glitch-burst",
        ["neural-pulse-rupture"] = "electronic-pulse",
        ["edge-leakage"] = "glitch-burst",
        ["tearing-rift"] = "glitch-burst",
        ["time-skip"] = "temporal-desync",
        ["phantom-focus"] = "optical-recovery",
        // "scanlines" stays silent on purpose (long, low-key background effect); "sandevistan" has its own cues.
    };

    /// <summary>Library pack: effect → manifest cue (docs/AUDIO_ASSET_MANIFEST.md coverage check).</summary>
    public static readonly IReadOnlyDictionary<string, string> LibraryEffects = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["rgb-desync"] = "sfx_corrupt_tear",                 // DC-01
        ["block-corruption"] = "sfx_corrupt_blocks",         // DC-02
        ["window-fragmentation"] = "sfx_corrupt_frame_collapse", // DC-03
        ["ghost-frames"] = "sfx_optical_desync",             // OD-03
        ["hud-corruption"] = "sfx_hud_panel_boot",           // HD-01
        ["border-instability"] = "sfx_hud_border",           // HD-03
        ["warning-storm"] = "sfx_hud_warning_tag",           // HD-02
        ["digital-noise"] = "sfx_corrupt_blocks",            // DC-02
        ["data-tearing"] = "sfx_corrupt_tear",               // DC-01
        ["corrupted-grid"] = "sfx_hud_border",               // HD-03
        ["neural-pulse"] = "sfx_neural_pulse",               // NI-04
        ["peripheral"] = "sfx_neural_peripheral",            // NI-05
        ["reality-desync"] = "sfx_optical_desync",           // OD-03
        ["chromatic-shockwave"] = "sfx_optical_shockwave",   // OD-01
        ["signal-decay"] = "sfx_optical_signal_decay",       // OD-05
        ["frame-collapse"] = "sfx_corrupt_frame_collapse",   // DC-03
        ["pixel-bleeding"] = "sfx_corrupt_bleed",            // DC-05
        ["temporal-echo"] = "sfx_optical_desync",            // OD-03
        ["data-rot"] = "sfx_corrupt_rot",                    // DC-06
        ["phantom-diagnostics"] = "sfx_hud_panel_boot",      // HD-01
        ["ghost-signals"] = "sfx_neural_peripheral",         // NI-05
        ["optical-recalibration"] = "sfx_recovery_optical_sync", // RC-01
        ["false-window-echo"] = "sfx_optical_desync",        // OD-03
        ["neural-intrusion"] = "sfx_neural_intrusion",       // NI-03
        ["neural-fracture"] = "sfx_neural_fracture",         // NI-02
        ["reality-shatter"] = "sfx_corrupt_shatter",         // DC-04
        ["signal-cascade"] = "sfx_corrupt_cascade",          // DC-07
        ["digital-afterburn"] = "sfx_neural_afterburn",      // NI-07
        ["optical-overload"] = "sfx_optical_overload",       // OD-02
        ["temporal-stutter"] = "sfx_corrupt_stutter",        // DC-09
        ["cyberware-feedback"] = "sfx_episode_feedback",     // EP-04
        ["neural-static-storm"] = "sfx_neural_static_storm", // NI-06
        ["frame-dislocation"] = "sfx_corrupt_dislocate",     // DC-08
        ["perception-collapse"] = "sfx_episode_breakdown",   // EP-02
        ["frame-multiplication"] = "sfx_frame_multiplication",
        ["recursive-window-echo"] = "sfx_recursive_window_echo",
        ["vertical-slice-conveyor"] = "sfx_vertical_slice_conveyor",
        ["ghost-cascade"] = "sfx_ghost_cascade",
        ["retinal-scan-failure"] = "sfx_retinal_scan_failure",
        ["signal-inversion"] = "sfx_signal_inversion",
        ["data-rain-burst"] = "sfx_data_rain_burst",
        ["neural-pulse-rupture"] = "sfx_neural_pulse_rupture",
        ["edge-leakage"] = "sfx_edge_leakage",
        ["tearing-rift"] = "sfx_tearing_rift",
        ["time-skip"] = "sfx_time_skip",
        ["phantom-focus"] = "sfx_phantom_focus",
    };

    /// <summary>Original cue id → library equivalent (for audio lanes authored against the original pack).</summary>
    public static readonly IReadOnlyDictionary<string, string> LibraryAlias = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["sandevistan-activate"] = "sfx_sandevistan_engage",
        ["sandevistan-loop"] = "sfx_sandevistan_active_loop",
        ["sandevistan-deactivate"] = "sfx_sandevistan_collapse",
        ["glitch-burst"] = "sfx_corrupt_tear",
        ["neural-interference"] = "sfx_episode_onset",
        ["cyberware-warning"] = "sfx_event_director_onset",
        ["temporal-desync"] = "sfx_optical_desync",
        ["signal-corruption"] = "sfx_optical_signal_decay",
        ["breakdown"] = "sfx_episode_breakdown",
        ["optical-recovery"] = "sfx_recovery_optical_sync",
        ["electronic-pulse"] = "sfx_neural_pulse",
        ["atmosphere"] = "sfx_ambient_cyberware_loop",
    };

    public const string SandevistanActivate = "sandevistan-activate";
    public const string SandevistanLoop = "sandevistan-loop";
    public const string SandevistanDeactivate = "sandevistan-deactivate";
    public const string EpisodeStart = "neural-interference";
    public const string EpisodeHeavyStart = "breakdown";
    public const string Recovery = "optical-recovery";
    public const string EventStart = "cyberware-warning";

    public static readonly CueSet Original = new(OriginalPack, Effects, SandevistanActivate, SandevistanLoop, SandevistanDeactivate,
        EpisodeStart, EpisodeHeavyStart, EpisodeHeavyStart, Recovery, EventStart, "atmosphere", new Dictionary<string, string>());

    public static readonly CueSet Library = new(LibraryPack, LibraryEffects, "sfx_sandevistan_engage", "sfx_sandevistan_active_loop",
        "sfx_sandevistan_collapse", "sfx_episode_onset", "sfx_episode_breakdown", "sfx_neural_overload", "sfx_recovery_optical_sync",
        "sfx_event_director_onset", "sfx_ambient_cyberware_loop", LibraryAlias);

    /// <summary>Library cues the app actually triggers (effects, Sandevistan, episodes, events, recovery, atmosphere).</summary>
    public static readonly IReadOnlySet<string> LibraryTriggered = new HashSet<string>(
        LibraryEffects.Values.Concat(LibraryAlias.Values).Concat(new[] { "sfx_neural_overload" }), StringComparer.Ordinal);

    /// <summary>The cue set for a pack id; unknown ids use the original pack.</summary>
    public static CueSet For(string? pack) => pack == LibraryPack ? Library : Original;

    /// <summary>True for cue ids that belong to the bundled library (as opposed to the synthesised pack).</summary>
    public static bool IsLibraryCue(string id) => id.StartsWith("sfx_", StringComparison.Ordinal);

    public static string? ForEffect(string id) => Effects.TryGetValue(id, out var c) ? c : null;
}
