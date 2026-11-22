using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Episodes;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Tests;

/// <summary>Engine/host wiring of Sandevistan and episodes after the Session A + B merge.</summary>
public class IntegrationWiringTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private AppSettings EnabledSandevistan()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Effects[SandevistanEffect.Id].Enabled = true;
        s.Experience.MasterIntensity = 1;
        return s;
    }

    private static void RunUntil(EffectEngine engine, Func<bool> condition, double maxSeconds = 10)
    {
        for (var t = 0.0; t < maxSeconds && !condition(); t += 1 / 60.0) engine.Update(1 / 60.0, TestHelpers.OneDisplay);
    }

    [Fact]
    public void AttachedSandevistan_SpawnsVisual_AndStopAllEmergencyStopsController()
    {
        var engine = TestHelpers.Engine(_registry, EnabledSandevistan());
        var controller = new SandevistanController();
        engine.AttachSandevistan(controller);
        Assert.Equal(SandevistanRequestResult.Activated, controller.RequestActivate());
        RunUntil(engine, () => engine.Instances.Any(i => i.Id == SandevistanEffect.Id));
        Assert.Contains(engine.Instances, i => i.Id == SandevistanEffect.Id);

        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        TestHelpers.Run(engine, 0.1);
        Assert.Empty(engine.Instances);
        Assert.False(controller.Snapshot.IsEngaged);
        Assert.Equal(1.0, engine.TimeScale);
    }

    [Fact]
    public void DirectorStabilisation_DoesNotEndSandevistan()
    {
        var s = EnabledSandevistan();
        s.Experience.Episodes.Enabled = false;
        s.Experience.Effects[SandevistanEffect.Id].Values[Core.Effects.ParamKeys.Duration] = 30; // outlives the event
        var engine = TestHelpers.Engine(_registry, s);
        var controller = new SandevistanController();
        engine.AttachSandevistan(controller);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        controller.RequestActivate();
        RunUntil(engine, () => engine.Instances.Any(i => i.Id == SandevistanEffect.Id));
        engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEvent, AnomalyDirector.Templates[0].Id));
        // Run long enough for the event to finish and stabilise (the visual's engaged time is longer).
        RunUntil(engine, () => engine.Director.EventsStarted > 0 && engine.Director.ActiveEvent is null, 8);
        var sv = engine.Instances.FirstOrDefault(i => i.Id == SandevistanEffect.Id);
        Assert.True(engine.Director.EventsStarted > 0);
        Assert.True(controller.Snapshot.IsEngaged);
        Assert.True(sv is { Cancelled: false });
    }

    [Fact]
    public void TriggerEpisode_RunsEpisode_AndPauseCancelsIt()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Events.Enabled = false;
        s.Experience.Episodes.Enabled = true;
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 0.1);
        engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, EpisodeLibrary.TotalDesynchronization));
        TestHelpers.Run(engine, 0.5);
        Assert.NotNull(engine.Episodes.Active);
        Assert.Equal(engine.Episodes.Active!.Name, engine.Stats.ActiveEpisode);

        engine.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        TestHelpers.Run(engine, 0.1);
        Assert.Null(engine.Episodes.Active);
    }

    [Fact]
    public void EpisodeRunning_BlocksDirectorAndScheduler()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Episodes.Enabled = true;
        s.Experience.Events.Enabled = true;
        s.Experience.Events.Frequency = 6;
        s.Experience.Instability.Level = 100;
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 0.1);
        engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, EpisodeLibrary.TerminalPsychosis));
        var overlap = false;
        TestHelpers.Run(engine, 6, perFrame: () =>
        {
            if (engine.Episodes.Active is not null && engine.Director.ActiveEvent is not null) overlap = true;
        });
        Assert.False(overlap);
    }

    [Fact]
    public void StopAll_DropsPendingEpisodeCues()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Episodes.Enabled = true;
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 0.1);
        engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, EpisodeLibrary.ChromeOverload));
        TestHelpers.Run(engine, 0.2);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        TestHelpers.Run(engine, 3);
        Assert.Null(engine.Episodes.Active);
        Assert.Empty(engine.Instances);
    }

    [Fact]
    public void Presets_CarryEpisodeSettings_LowHasNone()
    {
        var presets = BuiltInPresets.Create(_registry);
        Assert.Equal(4, presets.Count);
        Assert.False(presets.Single(p => p.Name == BuiltInPresets.Low).Experience.Episodes.Enabled);
        Assert.True(presets.Single(p => p.Name == BuiltInPresets.Cyberpsycho).Experience.Episodes.Enabled);
    }

    [Fact]
    public void Settings_RoundTripEpisodesAndSandevistan_AndOldJsonGetsDefaults()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Episodes.Enabled = true;
        s.Experience.Episodes.Frequency = 1.5;
        s.Global.Sandevistan.ToggleEndsEarly = false;
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s));
        Assert.True(back.Experience.Episodes.Enabled);
        Assert.Equal(1.5, back.Experience.Episodes.Frequency);
        Assert.False(back.Global.Sandevistan.ToggleEndsEarly);

        var old = SettingsStore.Deserialize("""{"schemaVersion":1,"experience":{"masterIntensity":0.4},"global":{}}""");
        Assert.False(old.Experience.Episodes.Enabled);
        Assert.True(old.Global.Sandevistan.HotkeyEnabled);
    }

    [Fact]
    public void SandevistanHotkey_NeverEqualsSafetyHotkeys_AfterSanitize()
    {
        var s = new AppSettings();
        s.Global.Sandevistan.Hotkey = s.Global.EmergencyHotkey.Clone();
        var clean = SettingsStore.Sanitize(s);
        Assert.False(Core.Sandevistan.SandevistanSettings.SameCombination(clean.Global.Sandevistan.Hotkey, clean.Global.EmergencyHotkey));
    }
}
