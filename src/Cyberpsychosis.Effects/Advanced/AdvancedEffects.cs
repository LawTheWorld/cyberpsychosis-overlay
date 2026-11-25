using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// Session B's effects (Sandevistan visual + advanced effects). Kept in one place so the shared
/// <see cref="EffectRegistry.CreateDefault"/> needs a single line to include them.
/// </summary>
public static class AdvancedEffects
{
    public static void RegisterAll(EffectRegistry r)
    {
        r.Register(new SandevistanEffect());
        r.Register(new RealityDesyncEffect());
        r.Register(new ChromaticShockwaveEffect());
        r.Register(new SignalDecayEffect());
        r.Register(new FrameCollapseEffect());
        r.Register(new PixelBleedingEffect());
        r.Register(new TemporalEchoEffect());
        r.Register(new DataRotEffect());
        r.Register(new PhantomDiagnosticsEffect());
        r.Register(new GhostSignalsEffect());
        r.Register(new OpticalRecalibrationEffect());
        r.Register(new FalseWindowEchoEffect());
        r.Register(new NeuralIntrusionEffect());
        // M6 additions (X13–X22).
        r.Register(new NeuralFractureEffect());
        r.Register(new RealityShatterEffect());
        r.Register(new DigitalAfterburnEffect());
        r.Register(new OpticalOverloadEffect());
        r.Register(new TemporalStutterEffect());
        r.Register(new CyberwareFeedbackEffect());
        r.Register(new SignalCascadeEffect());
        r.Register(new NeuralStaticStormEffect());
        r.Register(new FrameDislocationEffect());
        r.Register(new PerceptionCollapseEffect());
        r.Register(new FrameMultiplicationEffect());
        foreach (var effect in RegionSignalEffect.All) r.Register(effect);
    }
}
