using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Tests;

public class AdvancedPresetTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private static readonly string[] SessionBIds =
        [SandevistanEffect.Id, RealityDesyncEffect.Id, ChromaticShockwaveEffect.Id, SignalDecayEffect.Id, FrameCollapseEffect.Id,
         PixelBleedingEffect.Id, TemporalEchoEffect.Id, DataRotEffect.Id, PhantomDiagnosticsEffect.Id,
         GhostSignalsEffect.Id, OpticalRecalibrationEffect.Id, FalseWindowEchoEffect.Id, NeuralIntrusionEffect.Id,
         NeuralFractureEffect.Id, OpticalOverloadEffect.Id, TemporalStutterEffect.Id, RealityShatterEffect.Id, CyberwareFeedbackEffect.Id,
         SignalCascadeEffect.Id, NeuralStaticStormEffect.Id, FrameDislocationEffect.Id, DigitalAfterburnEffect.Id, PerceptionCollapseEffect.Id,
         FrameMultiplicationEffect.Id, "recursive-window-echo", "vertical-slice-conveyor", "ghost-cascade", "retinal-scan-failure",
         "signal-inversion", "data-rain-burst", "neural-pulse-rupture", "edge-leakage", "tearing-rift", "time-skip", "phantom-focus"];

    [Fact]
    public void EveryRegisteredSessionBEffect_HasPresetValues()
    {
        var sessionB = EffectRegistry.CreateDefault().All.Select(d => d.Metadata)
            .Where(m => m.Code.StartsWith('X') || m.Code.StartsWith('S')).Select(m => m.Id);
        Assert.Equal(sessionB.OrderBy(x => x), SessionBIds.OrderBy(x => x));
    }

    private ExperienceSettings Preset(string name)
    {
        var e = new ExperienceSettings();
        _registry.NormalizeExperience(e);
        Assert.True(AdvancedPresetValues.Apply(name, e));
        return e;
    }

    public static IEnumerable<object[]> Names() => AdvancedPresetValues.Names.Select(n => new object[] { n });

    [Fact]
    public void ExactlyTheFourOfficialPresets()
        => Assert.Equal(new[] { "LOW", "MEDIUM", "HIGH", "CYBERPSYCHO" }, AdvancedPresetValues.Names);

    [Theory]
    [MemberData(nameof(Names))]
    public void PresetValues_AreAlreadyInRange_ForEveryNewEffect(string name)
    {
        var e = Preset(name);
        foreach (var id in SessionBIds)
        {
            var before = e.Effects[id].Clone();
            _registry.Find(id)!.Metadata.Normalize(e.Effects[id]);
            Assert.Equal(before.Values.OrderBy(kv => kv.Key), e.Effects[id].Values.OrderBy(kv => kv.Key));
        }
    }

    [Fact]
    public void Tiers_Escalate()
    {
        double Strength(ExperienceSettings e, string id) => e.Effects[id].Enabled ? e.Effects[id].Values[ParamKeys.Strength] : 0;
        var tiers = AdvancedPresetValues.Names.Select(Preset).ToArray();
        foreach (var id in SessionBIds)
            for (var i = 1; i < tiers.Length; i++)
                Assert.True(Strength(tiers[i], id) >= Strength(tiers[i - 1], id), $"{id} weaker in {AdvancedPresetValues.Names[i]}");
        Assert.False(tiers[0].Effects[ChromaticShockwaveEffect.Id].Enabled); // LOW: no screen-wide shockwave
        Assert.True(tiers[3].Effects[RealityDesyncEffect.Id].Values["displacement"] > tiers[0].Effects[RealityDesyncEffect.Id].Values["displacement"] * 4);
        Assert.All(tiers.Skip(1), t => Assert.True(t.Effects[SandevistanEffect.Id].Enabled)); // manual mode on MEDIUM+
        var registry = EffectRegistry.CreateDefault();
        foreach (var id in SessionBIds.Where(id => registry.Find(id)!.Metadata.ScreenWide))
            Assert.False(tiers[0].Effects[id].Enabled, $"LOW must not enable screen-wide {id}");
    }

    [Fact]
    public void Apply_TouchesOnlySessionBEffects_AndUnknownNameIsNoOp()
    {
        var baseline = new ExperienceSettings();
        _registry.NormalizeExperience(baseline);
        var e = baseline.Clone();
        AdvancedPresetValues.Apply("CYBERPSYCHO", e);
        foreach (var (id, s) in baseline.Effects.Where(kv => !SessionBIds.Contains(kv.Key)))
        {
            Assert.Equal(s.Enabled, e.Effects[id].Enabled);
            Assert.Equal(s.Values.OrderBy(kv => kv.Key), e.Effects[id].Values.OrderBy(kv => kv.Key));
        }
        var untouched = baseline.Clone();
        Assert.False(AdvancedPresetValues.Apply("Edgerunner", untouched));
        Assert.Equal(baseline.Effects[RealityDesyncEffect.Id].Values.OrderBy(kv => kv.Key), untouched.Effects[RealityDesyncEffect.Id].Values.OrderBy(kv => kv.Key));
    }

    [Fact]
    public void EpisodeSettings_PerTier()
    {
        var eps = AdvancedPresetValues.Names.Select(AdvancedPresetValues.EpisodesFor).ToArray();
        Assert.False(eps[0].Enabled);
        Assert.All(eps.Skip(1), x => Assert.True(x.Enabled));
        for (var i = 2; i < eps.Length; i++)
        {
            Assert.True(eps[i].Frequency > eps[i - 1].Frequency);
            Assert.True(eps[i].MaxComplexity >= eps[i - 1].MaxComplexity);
        }
        foreach (var x in eps)
        {
            var c = x.Clone().Sanitize();
            Assert.Equal((x.Frequency, x.Intensity, x.MaxComplexity, x.MinRecoverySeconds), (c.Frequency, c.Intensity, c.MaxComplexity, c.MinRecoverySeconds));
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void PresetValues_RespectSafetyCaps(string name)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience = Preset(name);
        s.Experience.MasterIntensity = 1;
        s.Global.Safety.MaxLargeAreaOpacity = 0.2;
        s.Global.Safety.MaxFlashesPerSecond = 3;
        var engine = TestHelpers.Engine(_registry, s);
        foreach (var id in SessionBIds) engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
        var batch = new QuadBatch(8192);
        for (var f = 0; f < 240; f++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            batch.Clear();
            engine.Render(TestHelpers.Primary, batch);
            foreach (var q in batch.AsSpan())
            {
                Assert.InRange(q.Color.W, 0, (float)SafetyLimits.AbsoluteMaxOpacity + 1e-4f);
                if (q.Area / TestHelpers.Primary.Area > SafetyLimits.LargeAreaFraction) Assert.True(q.Color.W <= 0.2f + 1e-4f);
            }
        }
    }

    [Fact]
    public void OldSettingsJson_WithoutNewEffects_StillLoads_AndGetsDefaults()
    {
        // Settings written by the baseline build: only the six original effects, no Session B keys at all.
        const string json = """
        {
          "schemaVersion": 1,
          "activeProfile": "Neural Interference",
          "experience": {
            "masterIntensity": 0.6,
            "effects": {
              "digital-noise": { "enabled": true, "values": { "strength": 0.42 }, "colors": {} }
            }
          },
          "global": { "emergencyHotkey": { "modifiers": "Control, Alt, Shift", "key": "F12" } }
        }
        """;
        var s = SettingsStore.Deserialize(json);
        _registry.NormalizeExperience(s.Experience);
        Assert.Equal(0.42, s.Experience.Effects[DigitalNoiseEffect.Id].Values[ParamKeys.Strength]);
        foreach (var id in SessionBIds)
        {
            Assert.True(s.Experience.Effects.ContainsKey(id), id);
            Assert.Equal(_registry.Find(id)!.Metadata.Find(ParamKeys.Strength)!.Default, s.Experience.Effects[id].Values[ParamKeys.Strength]);
        }
        var config = EngineConfig.Build(s, _registry); // and the engine accepts it
        Assert.Equal(0, config.Effects[SandevistanEffect.Id].Frequency);
    }
}
