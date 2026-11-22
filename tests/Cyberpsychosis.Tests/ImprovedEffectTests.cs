using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Tests;

/// <summary>Checks for Session B's improvements to the baseline effects (§A of the handoff).</summary>
public class ImprovedEffectTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private (EffectEngine Engine, QuadBatch Batch) Tearing(double fragmentation, bool reduced = false, int seed = 3)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        s.Global.Safety.ReducedMotion = reduced;
        var es = s.Experience.Effects[DataTearingEffect.Id];
        es.Enabled = true;
        es.Values[ParamKeys.Strength] = 1;
        es.Values[ParamKeys.Duration] = 3;
        es.Values["strips"] = 10;
        es.Values["fragmentation"] = fragmentation;
        var engine = TestHelpers.Engine(_registry, s, seed);
        engine.Spawn(_registry.Find(DataTearingEffect.Id)!, TestHelpers.Primary);
        return (engine, new QuadBatch(4096));
    }

    private static int Frames(EffectEngine e, QuadBatch b, int n, Action<QuadInstance[]>? each = null)
    {
        var total = 0;
        for (var f = 0; f < n; f++)
        {
            e.Update(1 / 60.0, TestHelpers.OneDisplay);
            b.Clear();
            total += e.Render(TestHelpers.Primary, b);
            each?.Invoke(b.AsSpan().ToArray());
        }
        return total;
    }

    [Fact]
    public void DataTearing_FragmentationBreaksStripsIntoMorePieces()
    {
        var (e0, b0) = Tearing(0);
        var (e1, b1) = Tearing(1);
        var none = Frames(e0, b0, 90);
        var full = Frames(e1, b1, 90);
        Assert.True(full > none * 1.4, $"fragmented {full} vs whole {none}");
    }

    [Fact]
    public void DataTearing_WithoutFragmentation_KeepsOneFragmentPerStrip()
    {
        var (e, b) = Tearing(0);
        // 10 strips × (shadow + two channels) + up to one noise skin per strip.
        Frames(e, b, 60, quads => Assert.InRange(quads.Length, 1, 10 * 3 + 10));
    }

    [Fact]
    public void DataTearing_ReducedMotion_IsStatic()
    {
        var (e, b) = Tearing(1, reduced: true);
        QuadInstance[]? first = null;
        Frames(e, b, 40, quads =>
        {
            var geom = quads.Select(q => q.Rect).ToArray();
            if (first is null) { first = quads; return; }
            Assert.Equal(first.Select(q => q.Rect), geom);
        });
    }

    [Fact]
    public void DataTearing_DoesNotAllocatePerFrame()
    {
        var (e, b) = Tearing(1);
        Frames(e, b, 30);
        var allocated = TestHelpers.MinAllocated(() =>
        {
            for (var f = 0; f < 60; f++) { e.Update(1 / 60.0, TestHelpers.OneDisplay); b.Clear(); e.Render(TestHelpers.Primary, b); }
        });
        Assert.True(allocated < 1024, $"allocated {allocated} bytes");
    }

    private (EffectEngine Engine, QuadBatch Batch) Scanlines(double corruption, bool reduced = false)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        s.Global.Safety.ReducedMotion = reduced;
        var es = s.Experience.Effects[ScanlineDisruptionEffect.Id];
        es.Enabled = true;
        es.Values[ParamKeys.Strength] = 1;
        es.Values[ParamKeys.Duration] = 6;
        es.Values["bands"] = 1;
        es.Values["corruption"] = corruption;
        var engine = TestHelpers.Engine(_registry, s, 8);
        engine.Spawn(_registry.Find(ScanlineDisruptionEffect.Id)!, TestHelpers.Primary);
        return (engine, new QuadBatch(4096));
    }

    [Fact]
    public void Scanlines_CorruptionZero_IsTheOriginalLook()
    {
        var (e, b) = Scanlines(0);
        Frames(e, b, 60); // past the 0.8 s fade-in (faint quads are culled while fading)
        Frames(e, b, 90, quads => Assert.Equal(3, quads.Length)); // scanlines + one band + its tracking line
    }

    [Fact]
    public void Scanlines_Corruption_AddsThinBrokenSegments_AndNoLargeNewElements()
    {
        var (e, b) = Scanlines(1);
        var extra = 0;
        Frames(e, b, 90, quads =>
        {
            extra = Math.Max(extra, quads.Length - 3);
            foreach (var q in quads.Where(q => q.Mode != ShaderMode.Scanlines && q.Mode != ShaderMode.SoftBand))
                Assert.True(q.Area / TestHelpers.Primary.Area < 0.03f, $"corruption element too large: {q.Area}");
        });
        Assert.True(extra >= 18 * 3, $"extra quads {extra}");
    }

    [Fact]
    public void Scanlines_Corruption_IsStaticInReducedMotion()
    {
        var (e, b) = Scanlines(1, reduced: true);
        Frames(e, b, 60); // past the fade-in
        RectF[]? first = null;
        Frames(e, b, 40, quads =>
        {
            var segs = quads.Where(q => q.Mode == ShaderMode.Solid && q.Rect.Z < 0.5f * 1920).Select(q => new RectF(q.Rect.X, q.Rect.Y, q.Rect.Z, q.Rect.W)).ToArray();
            first ??= segs;
            Assert.Equal(first, segs);
        });
    }

    private int NoiseQuads(double shatter, bool reduced = false)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        s.Global.Safety.ReducedMotion = reduced;
        var es = s.Experience.Effects[DigitalNoiseEffect.Id];
        es.Enabled = true;
        es.Values[ParamKeys.Strength] = 1;
        es.Values[ParamKeys.Duration] = 3;
        es.Values["cluster"] = 1;
        es.Values["shatter"] = shatter;
        var engine = TestHelpers.Engine(_registry, s, 12);
        engine.Spawn(_registry.Find(DigitalNoiseEffect.Id)!, TestHelpers.Primary);
        return Frames(engine, new QuadBatch(4096), 150);
    }

    [Fact]
    public void DigitalNoise_ShatterSplitsBlocksIntoShards_OffInReducedMotion()
    {
        var whole = NoiseQuads(0);
        var shattered = NoiseQuads(1);
        Assert.True(shattered > whole * 1.3, $"shattered {shattered} vs whole {whole}");
        Assert.Equal(NoiseQuads(0, reduced: true), NoiseQuads(1, reduced: true));
    }

    [Fact]
    public void DataTearing_OldSettingsWithoutFragmentation_GetDefault()
    {
        var meta = _registry.Find(DataTearingEffect.Id)!.Metadata;
        var old = new Core.Model.EffectSettings { Enabled = true, Values = { [ParamKeys.Strength] = 0.5, ["strips"] = 6, ["displacement"] = 36 } };
        meta.Normalize(old);
        Assert.Equal(0.5, old.Values["fragmentation"]);
    }
}
