using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Effects.Presets;

/// <summary>
/// Session B's values for the four official presets (LOW, MEDIUM, HIGH, CYBERPSYCHO). Kept out of the shared
/// <c>BuiltInPresets.cs</c>: A calls <see cref="Apply"/> once per preset (see docs/INTEGRATION_SESSION_B.md).
/// Only touches Session B's effects and returns the episode settings for the tier; it never edits user
/// profiles. Unknown preset names leave everything at defaults.
/// </summary>
public static class AdvancedPresetValues
{
    public const string Low = "LOW", Medium = "MEDIUM", High = "HIGH", Cyberpsycho = "CYBERPSYCHO";
    public static readonly IReadOnlyList<string> Names = [Low, Medium, High, Cyberpsycho];

    /// <summary>Writes this tier's values for every Session B effect into <paramref name="e"/>. Returns false for an unknown name.</summary>
    public static bool Apply(string presetName, ExperienceSettings e)
    {
        switch (presetName)
        {
            case Low:
                Set(e, SandevistanEffect.Id, false, 0.55, null, 5, ("trails", 3), ("trailSpread", 14)); // LOW: no screen-wide effects (user can enable)
                Set(e, RealityDesyncEffect.Id, true, 0.3, 1.0, 1.2, ("bands", 5), ("displacement", 20), ("drift", 0.9));
                Set(e, SignalDecayEffect.Id, true, 0.3, 0.6, 2.5, ("size", 0.2), ("blockiness", 12));
                Set(e, ChromaticShockwaveEffect.Id, false);
                Set(e, FrameCollapseEffect.Id, false);
                Set(e, PixelBleedingEffect.Id, true, 0.3, 1.0, 2.0, ("blocks", 3), ("length", 70));
                Set(e, TemporalEchoEffect.Id, true, 0.3, 0.8, 1.6, ("elements", 3), ("echoes", 3));
                Set(e, DataRotEffect.Id, false);
                Set(e, PhantomDiagnosticsEffect.Id, true, 0.35, 0.6, 2.5, ("panels", 1), ("scramble", 0.15));
                Set(e, GhostSignalsEffect.Id, false, 0.25, 0.6, 4, ("waves", 2), ("amplitude", 20), ("bands", 0));
                Set(e, OpticalRecalibrationEffect.Id, true, 0.3, 0.6, 2.2, ("size", 0.18), ("misalign", 30));
                Set(e, FalseWindowEchoEffect.Id, true, 0.3, 1.0, 1.6, ("frames", 1), ("echoes", 2), ("spread", 10));
                Set(e, NeuralIntrusionEffect.Id, false);
                return true;
            case Medium:
                Set(e, SandevistanEffect.Id, true, 0.7, null, 6, ("trails", 4), ("trailSpread", 20));
                Set(e, RealityDesyncEffect.Id, true, 0.5, 2.5, 1.6, ("bands", 7), ("displacement", 40));
                Set(e, SignalDecayEffect.Id, true, 0.45, 1.2, 3.2, ("size", 0.3), ("blockiness", 18));
                Set(e, ChromaticShockwaveEffect.Id, true, 0.35, 0.5, 1.6, ("echoes", 0), ("shards", 8));
                Set(e, FrameCollapseEffect.Id, true, 0.45, 0.8, 2.2, ("tiles", 5), ("size", 0.35));
                Set(e, PixelBleedingEffect.Id, true, 0.5, 2, 2.4, ("blocks", 5), ("length", 140));
                Set(e, TemporalEchoEffect.Id, true, 0.5, 1.8, 2.2, ("elements", 4), ("echoes", 5));
                Set(e, DataRotEffect.Id, true, 0.45, 0.8, 5, ("cell", 16), ("spread", 0.55));
                Set(e, PhantomDiagnosticsEffect.Id, true, 0.5, 1.2, 3, ("panels", 2), ("scramble", 0.3));
                Set(e, GhostSignalsEffect.Id, true, 0.4, 1.2, 5, ("waves", 3), ("amplitude", 36), ("bands", 1));
                Set(e, OpticalRecalibrationEffect.Id, true, 0.45, 1.2, 2.6, ("size", 0.25), ("misalign", 60));
                Set(e, FalseWindowEchoEffect.Id, true, 0.5, 2, 2, ("frames", 2), ("echoes", 4), ("spread", 20));
                Set(e, NeuralIntrusionEffect.Id, true, 0.45, 0.6, 4.5, ("tendrils", 3), ("reach", 0.18));
                return true;
            case High:
                Set(e, SandevistanEffect.Id, true, 0.85, null, 7, ("trails", 6), ("trailSpread", 28));
                Set(e, RealityDesyncEffect.Id, true, 0.75, 5, 1.8, ("bands", 10), ("displacement", 80), ("drift", 0.6));
                Set(e, SignalDecayEffect.Id, true, 0.65, 2, 3.5, ("size", 0.4), ("blockiness", 26));
                Set(e, ChromaticShockwaveEffect.Id, true, 0.55, 1, 1.6, ("echoes", 1), ("shards", 16));
                Set(e, FrameCollapseEffect.Id, true, 0.65, 1.5, 2.2, ("tiles", 7), ("size", 0.45));
                Set(e, PixelBleedingEffect.Id, true, 0.7, 4, 2.8, ("blocks", 7), ("length", 220));
                Set(e, TemporalEchoEffect.Id, true, 0.7, 3.5, 2.4, ("elements", 6), ("echoes", 6), ("stutter", 11));
                Set(e, DataRotEffect.Id, true, 0.65, 1.5, 6, ("cell", 14), ("spread", 0.75));
                Set(e, PhantomDiagnosticsEffect.Id, true, 0.7, 2.2, 3.5, ("panels", 2), ("scramble", 0.5));
                Set(e, GhostSignalsEffect.Id, true, 0.55, 2, 6, ("waves", 3), ("amplitude", 60), ("bands", 1));
                Set(e, OpticalRecalibrationEffect.Id, true, 0.65, 2, 2.6, ("size", 0.3), ("misalign", 110));
                Set(e, FalseWindowEchoEffect.Id, true, 0.7, 3.5, 2.2, ("frames", 2), ("echoes", 5), ("spread", 32));
                Set(e, NeuralIntrusionEffect.Id, true, 0.65, 1.2, 5.5, ("tendrils", 5), ("reach", 0.26));
                return true;
            case Cyberpsycho:
                Set(e, SandevistanEffect.Id, true, 1.0, null, 8, ("trails", 8), ("trailSpread", 36));
                Set(e, RealityDesyncEffect.Id, true, 0.95, 8, 2.0, ("bands", 14), ("displacement", 140), ("drift", 0.45));
                Set(e, SignalDecayEffect.Id, true, 0.85, 3, 4, ("size", 0.5), ("blockiness", 34));
                Set(e, ChromaticShockwaveEffect.Id, true, 0.75, 2, 1.8, ("echoes", 2), ("shards", 24));
                Set(e, FrameCollapseEffect.Id, true, 0.85, 2.5, 2.4, ("tiles", 9), ("size", 0.6));
                Set(e, PixelBleedingEffect.Id, true, 0.9, 6, 3.2, ("blocks", 10), ("length", 320), ("direction", 2));
                Set(e, TemporalEchoEffect.Id, true, 0.9, 5, 2.8, ("elements", 8), ("echoes", 8), ("stutter", 8));
                Set(e, DataRotEffect.Id, true, 0.85, 2.5, 7, ("cell", 12), ("spread", 0.95));
                Set(e, PhantomDiagnosticsEffect.Id, true, 0.9, 3.5, 4, ("panels", 3), ("scramble", 0.75));
                Set(e, GhostSignalsEffect.Id, true, 0.7, 3, 7, ("waves", 4), ("amplitude", 90), ("bands", 2));
                Set(e, OpticalRecalibrationEffect.Id, true, 0.85, 3, 2.8, ("size", 0.38), ("misalign", 170));
                Set(e, FalseWindowEchoEffect.Id, true, 0.9, 5, 2.6, ("frames", 3), ("echoes", 6), ("spread", 48));
                Set(e, NeuralIntrusionEffect.Id, true, 0.85, 2, 6.5, ("tendrils", 8), ("reach", 0.36));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Episode settings for the tier. Episodes stay off on LOW. Frequencies are kept moderate because A's
    /// director events also run on these presets (the two systems never overlap; see the integration guide).
    /// </summary>
    public static EpisodeSettings EpisodesFor(string presetName) => presetName switch
    {
        Medium => new EpisodeSettings { Enabled = true, Frequency = 0.15, Intensity = 0.7, MaxComplexity = 2, MinRecoverySeconds = 20 },
        High => new EpisodeSettings { Enabled = true, Frequency = 0.35, Intensity = 0.9, MaxComplexity = 3, MinRecoverySeconds = 12 },
        Cyberpsycho => new EpisodeSettings { Enabled = true, Frequency = 0.7, Intensity = 1.2, MaxComplexity = 4, MinRecoverySeconds = 8 },
        _ => new EpisodeSettings { Enabled = false },
    };

    private static void Set(ExperienceSettings e, string id, bool enabled, double? strength = null, double? frequency = null,
                            double? duration = null, params (string Key, double Value)[] values)
    {
        if (!e.Effects.TryGetValue(id, out var s) || s is null) return;
        s.Enabled = enabled;
        if (strength is { } st) s.Values[ParamKeys.Strength] = st;
        if (frequency is { } f) s.Values[ParamKeys.Frequency] = f;
        if (duration is { } d) s.Values[ParamKeys.Duration] = d;
        foreach (var (k, v) in values) s.Values[k] = v;
    }
}
