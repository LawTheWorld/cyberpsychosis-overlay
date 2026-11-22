using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

public class RenderQualityTests
{
    [Theory]
    [InlineData(0, QualityTier.Performance)]
    [InlineData(24, QualityTier.Performance)]
    [InlineData(25, QualityTier.Balanced)]
    [InlineData(49, QualityTier.Balanced)]
    [InlineData(50, QualityTier.High)]
    [InlineData(74, QualityTier.High)]
    [InlineData(75, QualityTier.Ultra)]
    [InlineData(94, QualityTier.Ultra)]
    [InlineData(95, QualityTier.Cinematic)]
    [InlineData(100, QualityTier.Cinematic)]
    public void Tiers_MatchSpecifiedRanges(double slider, QualityTier tier) => Assert.Equal(tier, RenderQuality.TierOf(slider));

    [Fact]
    public void HigherSlider_NeverLowersAnyFidelityParameter()
    {
        var prev = RenderQuality.FromSlider(0);
        for (var q = 1; q <= 100; q++)
        {
            var r = RenderQuality.FromSlider(q);
            Assert.True(r.RenderScale >= prev.RenderScale);
            Assert.True(r.AaSamples >= prev.AaSamples);
            Assert.True(r.Grain >= prev.Grain);
            Assert.True(r.Detail >= prev.Detail);
            Assert.True(r.Temporal >= prev.Temporal);
            Assert.True(!prev.Dither || r.Dither);
            Assert.True(!prev.EdgeAa || r.EdgeAa);
            Assert.Equal(1.0, r.DensityFactor); // quality never touches intensity/density
            prev = r;
        }
    }

    [Fact]
    public void ExtremeTiers_DifferInEveryRealParameter()
    {
        var lo = RenderQuality.FromSlider(0);
        var hi = RenderQuality.FromSlider(100);
        Assert.True(lo.RenderScale < 1 && hi.RenderScale == 1);
        Assert.Equal(1, lo.AaSamples);
        Assert.Equal(8, hi.AaSamples);
        Assert.False(lo.Dither);
        Assert.True(hi.Dither);
        Assert.True(hi.Grain > lo.Grain && hi.Detail > lo.Detail && hi.Temporal > lo.Temporal);
    }

    [Fact]
    public void Adaptive_ReducesRenderingBeforeDensity()
    {
        var r = RenderQuality.FromSlider(100);
        for (var level = 1; level < RenderQuality.FirstDensityLevel; level++)
            Assert.Equal(1.0, RenderQuality.ApplyAdaptive(r, level).DensityFactor);
        Assert.Equal(1, RenderQuality.ApplyAdaptive(r, 2).AaSamples);          // sampling goes first
        Assert.True(RenderQuality.ApplyAdaptive(r, 3).RenderScale < 1);         // then resolution
        Assert.True(RenderQuality.ApplyAdaptive(r, RenderQuality.FirstDensityLevel).DensityFactor < 1);
        Assert.True(RenderQuality.ApplyAdaptive(r, RenderQuality.MaxAdaptiveLevel).DensityFactor >= 0.3);
    }

    [Fact]
    public void Adaptive_Off_IgnoresLevel()
    {
        var p = new PerformanceSettings { VisualQuality = 100, AutoQuality = false };
        Assert.Equal(RenderQuality.FromSlider(100), RenderQuality.Resolve(p, 5));
    }

    [Fact]
    public void AdvancedOverrides_ReplaceSliderValues()
    {
        var p = new PerformanceSettings
        {
            VisualQuality = 100, AdvancedGraphics = true, RenderScale = 0.75, AntiAliasing = AntiAliasingMode.Off,
            ShaderQuality = 10, ParticleDetail = 0, TemporalQuality = 0, Dither = false,
        };
        var r = RenderQuality.Resolve(p);
        Assert.Equal(0.75f, r.RenderScale);
        Assert.Equal(1, r.AaSamples);
        Assert.Equal(0.1f, r.Grain, 3);
        Assert.Equal(0.4, r.Detail, 3);
        Assert.Equal(0.3, r.Temporal, 3);
        Assert.False(r.Dither);
    }

    [Theory]
    [InlineData("Low", 20)]
    [InlineData("Balanced", 45)]
    [InlineData("High", 70)]
    public void SchemaV1_QualityPreset_MigratesToSlider(string preset, double expected)
    {
        var json = """{"schemaVersion":1,"global":{"performance":{"fpsCap":60,"renderScale":1.0,"quality":"PRESET","autoQuality":true}}}""".Replace("PRESET", preset);
        var s = SettingsStore.Deserialize(json);
        Assert.Equal(expected, s.Global.Performance.VisualQuality);
        Assert.False(s.Global.Performance.AdvancedGraphics);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.DoesNotContain("\"quality\"", SettingsStore.Serialize(s));
    }

    [Fact]
    public void SchemaV1_CustomRenderScale_IsKeptViaAdvancedGraphics()
    {
        var s = SettingsStore.Deserialize("""{"schemaVersion":1,"global":{"performance":{"renderScale":0.6,"quality":"High"}}}""");
        Assert.True(s.Global.Performance.AdvancedGraphics);
        Assert.Equal(0.6f, RenderQuality.Resolve(s.Global.Performance).RenderScale, 3);
    }

    [Fact]
    public void Schema2_NonFiniteAndOutOfRange_AreClamped()
    {
        var s = SettingsStore.Deserialize("""{"schemaVersion":2,"global":{"performance":{"visualQuality":250,"particleDetail":-5,"antiAliasing":"X8"}}}""");
        Assert.Equal(100, s.Global.Performance.VisualQuality);
        Assert.Equal(0, s.Global.Performance.ParticleDetail);
        Assert.Equal(AntiAliasingMode.X8, s.Global.Performance.AntiAliasing);
    }

    [Fact]
    public void EngineDetail_DoesNotChangeSchedulingOrStrength()
    {
        // Same seed, same settings, different render detail → identical spawn sequence (quality ≠ intensity).
        var registry = EffectRegistry.CreateDefault();
        var s = TestHelpers.DefaultSettings(registry);
        s.Experience.Instability.Level = 80;
        long Spawns(double detail)
        {
            var e = TestHelpers.Engine(registry, s, 99);
            e.Detail = detail;
            e.TemporalDetail = detail;
            e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
            TestHelpers.Run(e, 30);
            return e.Stats.TotalSpawns;
        }
        Assert.Equal(Spawns(1.0), Spawns(0.4));
    }
}
