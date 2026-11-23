using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

/// <summary>M8 Gaming Mode: rules apply only with auto-switch on and a borderless-fullscreen foreground.</summary>
public class GamingModeTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private static readonly WindowSnapshot Game = new(
        [new TrackedWindow(42, new RectF(0, 0, 1920, 1080), 0, true, false)], ForegroundContext.BorderlessFullscreen, new RectF(0, 0, 1920, 1080));

    private EffectEngine Engine(Action<GamingSettings> g)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        g(s.Global.Gaming);
        var e = TestHelpers.Engine(_registry, s);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        return e;
    }

    [Fact]
    public void Off_ByDefault_AndNoChangeWithoutAGame()
    {
        Assert.False(new GamingSettings().AutoSwitch);
        var e = Engine(g => g.AutoSwitch = true);
        TestHelpers.Run(e, 0.1);
        Assert.False(e.GamingActive);
        Assert.Equal(1, e.EffectiveMaster, 3);
    }

    [Fact]
    public void BorderlessFullscreen_ScalesIntensity_AndBlocksScreenWide()
    {
        var e = Engine(g => { g.AutoSwitch = true; g.IntensityScale = 0.5; g.BlockScreenWide = true; });
        e.SetWindows(Game);
        TestHelpers.Run(e, 0.1);
        Assert.True(e.GamingActive);
        Assert.True(e.Stats.GamingActive);
        Assert.Equal(0.5, e.EffectiveMaster, 3);
        Assert.False(e.AllowScreenWideNow);
        // Screen-wide effects are refused while gaming; window-scale ones still spawn.
        Assert.Null(e.SpawnStage("neural-static-storm", TestHelpers.Primary, 1, null, null, null));
        Assert.NotNull(e.SpawnStage("data-tearing", TestHelpers.Primary, 1, null, null, null));
        // Leaving the game restores everything.
        e.SetWindows(WindowSnapshot.Empty);
        TestHelpers.Run(e, 0.1);
        Assert.False(e.GamingActive);
        Assert.True(e.AllowScreenWideNow);
        Assert.Equal(1, e.EffectiveMaster, 3);
    }

    [Fact]
    public void AutoSwitchOff_IgnoresGames()
    {
        var e = Engine(g => g.AutoSwitch = false);
        e.SetWindows(Game);
        TestHelpers.Run(e, 0.1);
        Assert.False(e.GamingActive);
        Assert.True(e.AllowScreenWideNow);
    }

    [Fact]
    public void Settings_SanitiseAndRoundTrip()
    {
        var s = new AppSettings();
        s.Global.Gaming = new GamingSettings { AutoSwitch = true, IntensityScale = 9, FrequencyScale = double.NaN, FpsCap = 5 };
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s));
        Assert.True(back.Global.Gaming.AutoSwitch);
        Assert.Equal(1, back.Global.Gaming.IntensityScale);
        Assert.Equal(0.6, back.Global.Gaming.FrequencyScale);
        Assert.Equal(15, back.Global.Gaming.FpsCap);
        Assert.NotNull(SettingsStore.Deserialize("{\"global\":{}}").Global.Gaming);
    }
}
