using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Library;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Effects.Episodes;

/// <summary>
/// The six built-in Cyberpsychosis episodes. Cues name alternatives: Session A's effects first where they
/// fit (they resolve after the branches merge), then effects that exist on every build.
/// </summary>
public static class EpisodeLibrary
{
    // Session A's effect ids (not on this branch yet; skipped by the sink until they exist).
    private const string RgbDesync = "rgb-desync";
    private const string GhostFrames = "ghost-frames";
    private const string BlockCorruption = "block-corruption";
    private const string WarningStorm = "warning-storm";

    public const string TotalDesynchronization = "total-desynchronization";
    public const string ChromeOverload = "chrome-overload";
    public const string GhostProtocol = "ghost-protocol";
    public const string NeuralCollapse = "neural-collapse-episode";
    public const string TerminalPsychosis = "terminal-psychosis";
    public const string SandevistanOverdrive = "sandevistan-overdrive";

    public static readonly IReadOnlyList<EpisodeDefinition> All =
    [
        new(TotalDesynchronization, "TOTAL DESYNCHRONIZATION", 2, 20, 1.1, StrengthCurve.RampUp,
        [
            new(0.0, RealityDesyncEffect.Id, 1.4, 0.8),
            new(0.35, Alt(RgbDesync, RealityDesyncEffect.Id), 1.0, 0.9),
            new(0.8, DataTearingEffect.Id, 0.6, 1.0, count: 2),
            new(1.3, Alt(FrameMultiplicationEffect.Id, RealityDesyncEffect.Id), 1.2, 1.0, chance: 0.7),
            new(1.5, FalseWindowEchoEffect.Id, 1.4, 1.0, chance: 0.8),
            new(1.9, FrameCollapseEffect.Id, 1.4, 1.0, jitter: 0.05),
        ], 3.4, 4),

        new(ChromeOverload, "CHROME OVERLOAD", 3, 35, 1.0, StrengthCurve.Surge,
        [
            new(0.0, ChromaticShockwaveEffect.Id, 1.4, 0.8),
            new(0.3, DigitalNoiseEffect.Id, 0.8, 0.9, count: 3),
            new(0.7, Alt(BlockCorruption, DigitalNoiseEffect.Id), 0.8, 1.0, count: 2),
            new(1.1, SignalDecayEffect.Id, 2.0, 1.0),
            new(1.5, Alt("edge-leakage", PixelBleedingEffect.Id), 1.6, 1.0, chance: 0.8),
            new(2.3, ChromaticShockwaveEffect.Id, 1.2, 1.0, chance: 0.8),
            new(2.4, DataTearingEffect.Id, 0.5, 1.1, count: 2),
        ], 3.2, 5),

        new(GhostProtocol, "GHOST PROTOCOL", 2, 15, 0.9, StrengthCurve.Bell,
        [
            new(0.0, PeripheralInterferenceEffect.Id, 3.5, 0.6),
            new(0.2, GhostSignalsEffect.Id, 3.5, 0.7),
            new(0.4, Alt(GhostFrames, TemporalEchoEffect.Id, RealityDesyncEffect.Id), 1.4, 0.7),
            new(1.0, SignalDecayEffect.Id, 2.4, 0.6),
            new(1.6, Alt("ghost-cascade", GhostFrames, TemporalEchoEffect.Id, RealityDesyncEffect.Id), 1.2, 0.8, chance: 0.75),
            new(2.2, ScanlineDisruptionEffect.Id, 2.0, 0.6, chance: 0.6),
        ], 3.8, 5),

        new(NeuralCollapse, "NEURAL COLLAPSE", 3, 40, 0.9, StrengthCurve.RampUp,
        [
            new(0.0, NeuralPulseEffect.Id, 3.0, 0.8),
            new(0.3, NeuralIntrusionEffect.Id, 3.2, 0.9),
            new(0.5, CorruptedGridEffect.Id, 1.8, 0.9),
            new(1.1, RealityDesyncEffect.Id, 1.2, 1.0),
            new(1.6, FrameCollapseEffect.Id, 1.6, 1.0),
            new(2.2, DataTearingEffect.Id, 0.6, 1.1, count: 3),
        ], 3.6, 6),

        new(TerminalPsychosis, "TERMINAL PSYCHOSIS", 4, 60, 0.7, StrengthCurve.Surge,
        [
            new(0.0, PeripheralInterferenceEffect.Id, 5.0, 0.8),
            new(0.2, DigitalNoiseEffect.Id, 0.9, 0.9, count: 3),
            new(0.4, NeuralIntrusionEffect.Id, 4.5, 1.0),
            new(0.6, Alt(RgbDesync, RealityDesyncEffect.Id), 1.2, 1.0, count: 2),
            new(1.2, SignalDecayEffect.Id, 3.0, 1.0),
            new(1.4, DataRotEffect.Id, 4.0, 1.0),
            new(1.8, Alt(WarningStorm, PhantomDiagnosticsEffect.Id, CorruptedGridEffect.Id), 1.6, 1.0),
            new(2.4, FrameCollapseEffect.Id, 1.6, 1.1),
            new(3.0, DataTearingEffect.Id, 0.6, 1.2, count: 3),
            new(3.4, ChromaticShockwaveEffect.Id, 1.4, 1.2),
            new(3.8, RealityDesyncEffect.Id, 1.0, 1.2, count: 2),
        ], 5.0, 8),

        new(SandevistanOverdrive, "SANDEVISTAN OVERDRIVE", 3, 30, 0.8, StrengthCurve.RampDown,
        [
            new(0.0, ChromaticShockwaveEffect.Id, 1.2, 1.0),
            new(0.1, SandevistanEffect.Id, 2.5, 1.0, jitter: 0),
            new(0.6, RealityDesyncEffect.Id, 1.2, 0.9, count: 2),
            new(0.9, TemporalEchoEffect.Id, 1.8, 1.0),
            new(1.4, Alt(GhostFrames, TemporalEchoEffect.Id, RealityDesyncEffect.Id), 1.0, 0.8, chance: 0.7),
            new(2.4, DataTearingEffect.Id, 0.5, 1.0, count: 2),
            new(2.0, OpticalRecalibrationEffect.Id, 1.4, 0.9),
        ], 3.2, 6),
    ];

    private static string[] Alt(params string[] ids) => ids;

    public static EpisodeDefinition? Find(string id)
    {
        foreach (var e in All) if (e.Id == id) return e;
        return null;
    }
}
