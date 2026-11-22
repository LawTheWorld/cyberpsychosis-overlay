using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Tests;

public class EffectMathTests
{
    [Fact]
    public void MasterIntensity_ScalesProportionally_AndRestores()
    {
        Assert.Equal(0.35, EffectMath.EffectiveStrength(true, 0.70, 0.50), 6);
        Assert.Equal(0.70, EffectMath.EffectiveStrength(true, 0.70, 1.00), 6);
    }

    [Fact]
    public void Disabled_AlwaysZero_RegardlessOfMaster()
    {
        Assert.Equal(0, EffectMath.EffectiveStrength(false, 1.0, 1.0));
    }

    [Theory]
    [InlineData(2.0, 1.0, 1.0)]
    [InlineData(-1.0, 1.0, 0.0)]
    [InlineData(double.NaN, 1.0, 0.0)]
    public void Inputs_AreClamped(double configured, double master, double expected)
        => Assert.Equal(expected, EffectMath.EffectiveStrength(true, configured, master), 6);
}

public class ColorUtilTests
{
    [Fact]
    public void ParsesAndFormatsHex()
    {
        Assert.True(ColorUtil.TryParseHex("#FF2A4D", out var c));
        Assert.Equal(1f, c.X, 3);
        Assert.Equal("#FF2A4D", ColorUtil.ToHex(c));
        Assert.True(ColorUtil.TryParseHex("80FF0000", out var a));
        Assert.Equal(128 / 255f, a.W, 3);
        Assert.False(ColorUtil.TryParseHex("#XYZ", out _));
        Assert.False(ColorUtil.TryParseHex(null, out _));
    }
}

public class SettingsStoreTests
{
    [Fact]
    public void RoundTrip_PreservesValues()
    {
        using var dir = new TestHelpers.TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "settings.json"));
        var s = new AppSettings();
        s.Experience.MasterIntensity = 0.42;
        s.Experience.Effects["x"] = new EffectSettings { Enabled = true, Values = { ["strength"] = 0.7 }, Colors = { ["primary"] = "#112233" } };
        s.Global.EmergencyHotkey.Key = "F11";
        s.Global.Safety.ReducedMotion = true;
        store.Save(s);

        var loaded = store.Load();
        Assert.Equal(0.42, loaded.Experience.MasterIntensity);
        Assert.Equal(0.7, loaded.Experience.Effects["x"].Values["strength"]);
        Assert.Equal("#112233", loaded.Experience.Effects["x"].Colors["primary"]);
        Assert.Equal("F11", loaded.Global.EmergencyHotkey.Key);
        Assert.True(loaded.Global.Safety.ReducedMotion);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }

    [Fact]
    public void MissingFile_ReturnsDefaults_MarkedFirstRun()
    {
        using var dir = new TestHelpers.TempDir();
        var s = new SettingsStore(Path.Combine(dir.Path, "none.json")).Load();
        Assert.True(s.Global.General.FirstRun);
    }

    [Fact]
    public void CorruptFile_IsBackedUp_AndDefaultsReturned()
    {
        using var dir = new TestHelpers.TempDir();
        var path = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(path, "{ this is not json");
        var s = new SettingsStore(path).Load();
        Assert.NotNull(s.Experience);
        Assert.Single(Directory.GetFiles(dir.Path, "settings.json.corrupt-*"));
    }

    [Fact]
    public void Sanitize_ClampsUnsafeValues()
    {
        var json = """
        { "experience": { "masterIntensity": 7, "masterFrequency": -3, "maxSimultaneousEffects": 999,
          "instability": { "level": 400, "randomMin": 80, "randomMax": 20 } },
          "global": { "performance": { "fpsCap": 5000, "renderScale": 0.01 },
                      "safety": { "maxFlashesPerSecond": 50, "maxLargeAreaOpacity": 1 } } }
        """;
        var s = SettingsStore.Deserialize(json);
        Assert.Equal(1, s.Experience.MasterIntensity);
        Assert.Equal(0, s.Experience.MasterFrequency);
        Assert.Equal(16, s.Experience.MaxSimultaneousEffects);
        Assert.Equal(100, s.Experience.Instability.Level);
        Assert.True(s.Experience.Instability.RandomMin <= s.Experience.Instability.RandomMax);
        Assert.Equal(144, s.Global.Performance.FpsCap);
        Assert.Equal(0.5, s.Global.Performance.RenderScale);
        Assert.Equal(3, s.Global.Safety.MaxFlashesPerSecond);
        Assert.Equal(0.5, s.Global.Safety.MaxLargeAreaOpacity);
    }

    [Fact]
    public void Sanitize_RepairsNullSections()
    {
        var s = SettingsStore.Deserialize("""{ "experience": null, "global": { "safety": null } }""");
        Assert.NotNull(s.Experience);
        Assert.NotNull(s.Global.Safety);
    }
}

public class InstabilityControllerTests
{
    [Fact]
    public void Manual_ConvergesToLevel()
    {
        var c = new InstabilityController(new SeededRandom(1));
        var s = new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 10 };
        c.Reset(s);
        s.Level = 80;
        for (var i = 0; i < 600; i++) c.Update(1 / 60.0, i / 60.0, s);
        Assert.InRange(c.Current, 79, 80.01);
    }

    [Fact]
    public void Progressive_RisesMonotonically_ToMax()
    {
        var c = new InstabilityController(new SeededRandom(1));
        var s = new InstabilitySettings { Mode = InstabilityMode.Progressive, ProgressiveStart = 10, ProgressiveMax = 70, ProgressiveMinutes = 1, TransitionSeconds = 0.5 };
        c.Reset(s);
        Assert.Equal(10, c.Current, 3);
        var last = c.Current;
        for (var t = 0.0; t < 90; t += 0.1)
        {
            c.Update(0.1, t, s);
            Assert.True(c.Current >= last - 1e-9);
            last = c.Current;
        }
        Assert.InRange(c.Current, 69, 70.001);
    }

    [Fact]
    public void Randomized_StaysWithinRange_AndChanges()
    {
        var c = new InstabilityController(new SeededRandom(42));
        var s = new InstabilitySettings { Mode = InstabilityMode.Randomized, RandomMin = 30, RandomMax = 60, RandomChangeSeconds = 5, TransitionSeconds = 1 };
        c.Reset(s);
        var targets = new HashSet<double>();
        for (var t = 0.0; t < 120; t += 0.1)
        {
            c.Update(0.1, t, s);
            Assert.InRange(c.Current, 30 - 1e-6, 60 + 1e-6);
            targets.Add(Math.Round(c.Target, 3));
        }
        Assert.True(targets.Count >= 5);
    }

    [Fact]
    public void DensityFactor_IsMonotonic_AndNearOneAtFifty()
    {
        Assert.InRange(InstabilityController.DensityFactor(50), 0.85, 1.1);
        Assert.True(InstabilityController.DensityFactor(0) < 0.1);
        for (var l = 1; l <= 100; l++)
            Assert.True(InstabilityController.DensityFactor(l) > InstabilityController.DensityFactor(l - 1));
    }

    [Theory]
    [InlineData(5, "STABLE")]
    [InlineData(25, "MINOR INTERFERENCE")]
    [InlineData(45, "NEURAL INSTABILITY")]
    [InlineData(60, "CYBERPSYCHOSIS")]
    [InlineData(80, "CRITICAL")]
    [InlineData(95, "SYSTEM BREAKDOWN")]
    public void TierNames(double level, string tier) => Assert.Equal(tier, InstabilityController.TierName(level));
}

public class FlashGuardTests
{
    [Fact]
    public void LimitsOnsetsPerSlidingSecond()
    {
        var g = new FlashGuard { MaxPerSecond = 2 };
        Assert.True(g.TryAcquire(0.0));
        Assert.True(g.TryAcquire(0.1));
        Assert.False(g.TryAcquire(0.5));
        Assert.True(g.TryAcquire(1.05));
    }

    [Fact]
    public void HardCapOfThree_CannotBeExceeded()
    {
        var g = new FlashGuard { MaxPerSecond = 100 };
        Assert.Equal(3, g.MaxPerSecond);
        var granted = 0;
        for (var i = 0; i < 100; i++) if (g.TryAcquire(i * 0.005)) granted++;
        Assert.Equal(3, granted);
    }

    [Fact]
    public void ZeroDisablesLargeAreaOnsets()
    {
        var g = new FlashGuard { MaxPerSecond = 0 };
        Assert.False(g.TryAcquire(0));
    }
}
