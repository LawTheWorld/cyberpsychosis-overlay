using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Tests;

/// <summary>Simple/Advanced mode persistence, schema 3 migration and the configurable session duration.</summary>
public class ReleasePrepTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Fact]
    public void NewInstall_DefaultsToSimpleMode_AndTwoHourDuration()
    {
        var s = SettingsStore.Sanitize(new AppSettings());
        Assert.False(s.Global.General.AdvancedMode);
        Assert.Equal(120, s.Global.Safety.SessionLimitMinutes);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
    }

    [Fact]
    public void Schema2File_MigratesToAdvancedMode_AndKeepsUserValues()
    {
        var old = new AppSettings { SchemaVersion = 2 };
        old.Global.Safety.SessionLimitMinutes = 45;
        old.Global.Performance.VisualQuality = 33;
        old.Experience.MasterIntensity = 0.61;
        old.ActiveProfile = "HIGH";
        var json = SettingsStore.Serialize(old);
        var s = SettingsStore.Deserialize(json);
        Assert.True(s.Global.General.AdvancedMode, "existing installs keep the full interface");
        Assert.Equal(45, s.Global.Safety.SessionLimitMinutes);
        Assert.Equal(33, s.Global.Performance.VisualQuality);
        Assert.Equal(0.61, s.Experience.MasterIntensity, 6);
        Assert.Equal("HIGH", s.ActiveProfile);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
    }

    [Fact]
    public void Schema3File_KeepsSimpleModeChoice()
    {
        var cur = new AppSettings();
        cur.Global.General.AdvancedMode = false;
        Assert.False(SettingsStore.Deserialize(SettingsStore.Serialize(cur)).Global.General.AdvancedMode);
        cur.Global.General.AdvancedMode = true;
        Assert.True(SettingsStore.Deserialize(SettingsStore.Serialize(cur)).Global.General.AdvancedMode);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(37.4, 37)]
    [InlineData(5000, 1440)]
    [InlineData(double.NaN, 120)]
    public void SessionDuration_IsClampedAndRounded(double input, double expected)
    {
        var s = new AppSettings();
        s.Global.Safety.SessionLimitMinutes = input;
        Assert.Equal(expected, SettingsStore.Sanitize(s).Global.Safety.SessionLimitMinutes);
    }

    private EffectEngine SessionEngine(double minutes)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Global.Safety.SessionLimitMinutes = minutes;
        var e = TestHelpers.Engine(_registry, s);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        e.Update(0.01, TestHelpers.OneDisplay);
        return e;
    }

    private static void Run(EffectEngine e, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.25) e.Update(0.25, TestHelpers.OneDisplay); // engine caps dt at 0.25 s
    }

    [Fact]
    public void Session_StopsWhenDurationIsReached()
    {
        var e = SessionEngine(1);
        Run(e, 59);
        Assert.True(e.SessionActive);
        Run(e, 2);
        Assert.False(e.SessionActive);
        Assert.True(e.Stats.SessionLimitReached);
    }

    [Fact]
    public void Unlimited_NeverAutoStops()
    {
        var e = SessionEngine(0);
        Run(e, 3 * 3600);
        Assert.True(e.SessionActive);
        Assert.Equal(0, e.Stats.SessionLimitSeconds);
    }

    [Fact]
    public void PausedTime_DoesNotCount()
    {
        var e = SessionEngine(1);
        Run(e, 30);
        e.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        Run(e, 120);
        Assert.True(e.SessionActive);
        e.Enqueue(new EngineCommand(EngineCommandKind.Resume));
        Run(e, 20);
        Assert.True(e.SessionActive);
        Assert.InRange(e.Stats.SessionTimerSeconds, 49, 52);
    }

    [Fact]
    public void RestartTimer_GivesTheFullDurationAgain_WithoutResettingSessionTime()
    {
        var e = SessionEngine(1);
        Run(e, 50);
        e.Enqueue(new EngineCommand(EngineCommandKind.ResetSessionTimer));
        Run(e, 50);
        Assert.True(e.SessionActive);
        Assert.InRange(e.Stats.SessionSeconds, 99, 102); // instability progression keeps running
        Assert.InRange(e.Stats.SessionTimerSeconds, 49, 51);
    }

    [Fact]
    public void ChangingDurationMidSession_CountsTotalRunningTime()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Global.Safety.SessionLimitMinutes = 10;
        var e = TestHelpers.Engine(_registry, s);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(e, 90);
        // Shorter than 10 min: the session still counts the 90 s already run.
        s.Global.Safety.SessionLimitMinutes = 2;
        e.Publish(EngineConfig.Build(s, _registry));
        Run(e, 20);
        Assert.True(e.SessionActive);
        Run(e, 15);
        Assert.False(e.SessionActive); // 2 min of total running time reached
    }
}
