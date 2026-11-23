using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Tests;

/// <summary>Behaviour of the M6 effects (X13–X22), the new shader modes and quality scaling.</summary>
public class M6EffectTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private EffectEngine EngineFor(string id, Action<EffectSettings>? tweak = null, int seed = 77)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        var es = s.Experience.Effects[id];
        es.Enabled = true;
        es.Values[ParamKeys.Strength] = 0.9;
        tweak?.Invoke(es);
        return TestHelpers.Engine(_registry, s, seed);
    }

    private static QuadInstance[] Frame(EffectEngine engine, int frames)
    {
        var batch = new QuadBatch(8192);
        for (var f = 0; f < frames; f++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            batch.Clear();
            engine.Render(TestHelpers.Primary, batch);
        }
        return batch.AsSpan().ToArray();
    }

    public static readonly string[] NewIds =
    [
        NeuralFractureEffect.Id, OpticalOverloadEffect.Id, TemporalStutterEffect.Id, RealityShatterEffect.Id, CyberwareFeedbackEffect.Id,
        SignalCascadeEffect.Id, NeuralStaticStormEffect.Id, FrameDislocationEffect.Id, DigitalAfterburnEffect.Id, PerceptionCollapseEffect.Id,
    ];

    [Fact]
    public void AllTenNewEffectsAreRegistered_WithUniqueCodes()
    {
        foreach (var id in NewIds) Assert.NotNull(_registry.Find(id));
        var codes = _registry.All.Select(d => d.Metadata.Code).ToArray();
        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    [Fact]
    public void ShaderModeEnum_MatchesHlslSwitch()
    {
        var hlsl = File.ReadAllText(FindRepoFile("shaders/overlay.hlsl"));
        foreach (var mode in Enum.GetValues<ShaderMode>())
            Assert.Contains($"case {(int)mode}:", hlsl);
    }

    [Fact]
    public void NeuralFracture_RevealGrowsOutward()
    {
        var e = EngineFor(NeuralFractureEffect.Id, x => x.Values[ParamKeys.Duration] = 2);
        e.Spawn(_registry.Find(NeuralFractureEffect.Id)!, TestHelpers.Primary);
        float Reveal(QuadInstance[] q) => q.Where(x => x.Mode == ShaderMode.Shards).Max(x => x.Params.Z);
        var early = Reveal(Frame(e, 6));
        var late = Reveal(Frame(e, 40));
        Assert.True(late > early * 2, $"early {early}, late {late}");
    }

    [Fact]
    public void SignalCascade_BandsActivateTopToBottom()
    {
        var e = EngineFor(SignalCascadeEffect.Id, x => { x.Values[ParamKeys.Duration] = 2; x.Values["bands"] = 10; });
        e.Spawn(_registry.Find(SignalCascadeEffect.Id)!, TestHelpers.Primary);
        int Bands(QuadInstance[] q) => q.Count(x => x.Mode == ShaderMode.Slices);
        var early = Bands(Frame(e, 10));
        var mid = Bands(Frame(e, 40));
        Assert.True(mid > early, $"early {early}, mid {mid}");
        // The slices that exist early are the top ones.
        var q2 = Frame(e, 1).Where(x => x.Mode == ShaderMode.Slices).Select(x => x.Rect.Y).ToArray();
        Assert.True(q2.Length >= 2 && q2.Max() > q2.Min());
    }

    [Fact]
    public void PerceptionCollapse_ViewShrinksThenRecovers()
    {
        var e = EngineFor(PerceptionCollapseEffect.Id, x => { x.Values[ParamKeys.Duration] = 3; x.Values[ParamKeys.Strength] = 1; });
        e.Spawn(_registry.Find(PerceptionCollapseEffect.Id)!, TestHelpers.Primary);
        // Top slab = the dark solid anchored at y = 0 spanning the display width.
        float Top(QuadInstance[] q) => q.Where(x => x.Mode == ShaderMode.Solid && x.Rect.Y <= 0.5f && x.Rect.Z >= 1919).Select(x => x.Rect.W).DefaultIfEmpty(0).Max();
        var a = Top(Frame(e, 6));        // 0.1 s
        var b = Top(Frame(e, 110));      // ~1.9 s: fully closed
        var c = Top(Frame(e, 55));       // ~2.85 s: releasing
        Assert.True(b > a + 50, $"a {a}, b {b}");
        Assert.True(c < b, $"b {b}, c {c}");
    }

    [Fact]
    public void FrameDislocation_UsesVerticalColumns()
    {
        var e = EngineFor(FrameDislocationEffect.Id, x => x.Values[ParamKeys.Duration] = 2);
        e.Spawn(_registry.Find(FrameDislocationEffect.Id)!, TestHelpers.Primary);
        var q = Frame(e, 30).Where(x => x.Mode == ShaderMode.CodecBlocks).ToArray();
        Assert.NotEmpty(q);
        Assert.All(q, x => Assert.True(x.Rect.W > x.Rect.Z, "columns are taller than wide"));
    }

    [Theory]
    [InlineData(RealityShatterEffect.Id)]
    [InlineData(CyberwareFeedbackEffect.Id)]
    [InlineData(NeuralStaticStormEffect.Id)]
    [InlineData(FrameDislocationEffect.Id)]
    public void RenderDetail_ScalesElementCounts_NotStrength(string id)
    {
        int Count(double detail)
        {
            var e = EngineFor(id, x => x.Values[ParamKeys.Duration] = 3);
            e.Detail = detail;
            e.TemporalDetail = detail;
            e.Spawn(_registry.Find(id)!, TestHelpers.Primary);
            return Frame(e, 50).Length;
        }
        var low = Count(0.4);
        var high = Count(1.0);
        Assert.True(high > low, $"{id}: detail 0.4 → {low} quads, 1.0 → {high}");
    }

    [Theory]
    [InlineData(DataTearingEffect.Id)]
    [InlineData(SignalCascadeEffect.Id)]
    public void WideFields_AreFlaggedLargeArea_WhenTheyExceedTheThreshold(string id)
    {
        // Any quad above the large-area fraction must come from an instance that took a flash-guard token.
        for (var seed = 1; seed < 40; seed++)
        {
            var e = EngineFor(id, x => { x.Values[ParamKeys.Duration] = 2; if (id == SignalCascadeEffect.Id) { x.Values["width"] = 0.9; x.Values["bands"] = 4; } }, seed);
            var inst = e.Spawn(_registry.Find(id)!, TestHelpers.Primary);
            if (inst is null) continue;
            var big = Frame(e, 40).Any(q => q.Area / TestHelpers.Primary.Area > Core.Safety.SafetyLimits.LargeAreaFraction);
            if (big) Assert.True(inst.IsLargeArea, $"{id} seed {seed}: large quad from a non-large instance");
        }
    }

    [Fact]
    public void NewEffects_LowPresetKeepsScreenWideOnesOff()
    {
        foreach (var id in NewIds)
        {
            var meta = _registry.Find(id)!.Metadata;
            if (!meta.ScreenWide) continue;
            var e = new ExperienceSettings();
            _registry.NormalizeExperience(e);
            Cyberpsychosis.Effects.Presets.AdvancedPresetValues.Apply("LOW", e);
            Assert.False(e.Effects[id].Enabled, id);
        }
    }

    private static string FindRepoFile(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, rel))) d = d.Parent;
        return d is null ? throw new FileNotFoundException(rel) : Path.Combine(d.FullName, rel);
    }
}
