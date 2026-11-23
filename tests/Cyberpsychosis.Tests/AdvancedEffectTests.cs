using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

/// <summary>Lifecycle, configuration, determinism and allocation checks for Session B's X-series effects.</summary>
public class AdvancedEffectTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    public static IEnumerable<object[]> AdvancedIds() => EffectRegistry.CreateDefault().All
        .Where(d => d.Metadata.Code.StartsWith('X')).Select(d => new object[] { d.Metadata.Id });

    private EffectEngine EngineFor(string id, Action<EffectSettings>? tweak = null, int seed = 1234)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        var es = s.Experience.Effects[id];
        es.Enabled = true;
        es.Values[ParamKeys.Strength] = 0.8;
        tweak?.Invoke(es);
        return TestHelpers.Engine(_registry, s, seed);
    }

    private static int RenderFrames(EffectEngine engine, int frames, QuadBatch batch)
    {
        var last = 0;
        for (var f = 0; f < frames; f++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            batch.Clear();
            last = engine.Render(TestHelpers.Primary, batch);
        }
        return last;
    }

    [Fact]
    public void AdvancedEffects_AreRegistered_WithUniqueXCodes()
    {
        var codes = _registry.All.Select(d => d.Metadata.Code).Where(c => c.StartsWith('X')).ToList();
        Assert.NotEmpty(codes);
        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(AdvancedIds))]
    public void Lifecycle_SpawnsRendersAndEndsAfterDuration(string id)
    {
        var engine = EngineFor(id, e => e.Values[ParamKeys.Duration] = _registry.Find(id)!.Metadata.Find(ParamKeys.Duration)!.Min);
        var inst = engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
        Assert.NotNull(inst);
        var batch = new QuadBatch();
        Assert.True(RenderFrames(engine, 20, batch) > 0, $"{id} drew nothing");
        TestHelpers.Run(engine, inst!.Duration + 0.2);
        Assert.Equal(0, engine.InstanceCount);
    }

    [Theory]
    [MemberData(nameof(AdvancedIds))]
    public void StopAll_RemovesInstantly(string id)
    {
        var engine = EngineFor(id);
        engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
        TestHelpers.Run(engine, 0.3);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.Equal(0, engine.InstanceCount);
        var batch = new QuadBatch();
        Assert.Equal(0, engine.Render(TestHelpers.Primary, batch));
    }

    [Theory]
    [MemberData(nameof(AdvancedIds))]
    public void Rendering_IsDeterministicForSeed(string id)
    {
        QuadInstance[] Frame(int seed)
        {
            var engine = EngineFor(id, seed: seed);
            engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
            var batch = new QuadBatch();
            RenderFrames(engine, 45, batch);
            return batch.AsSpan().ToArray();
        }
        Assert.Equal(Frame(42), Frame(42));
    }

    [Theory]
    [MemberData(nameof(AdvancedIds))]
    public void Rendering_DoesNotAllocatePerFrame(string id)
    {
        var engine = EngineFor(id, e => e.Values[ParamKeys.Duration] = _registry.Find(id)!.Metadata.Find(ParamKeys.Duration)!.Max);
        engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
        var batch = new QuadBatch(8192);
        RenderFrames(engine, 60, batch); // warm-up
        var allocated = TestHelpers.MinAllocated(() => RenderFrames(engine, 60, batch));
        Assert.True(allocated < 1024, $"{id} allocated {allocated} bytes over 60 frames");
    }

    [Theory]
    [MemberData(nameof(AdvancedIds))]
    public void QuadBudget_IsModest(string id)
    {
        var engine = EngineFor(id, e =>
        {
            e.Values[ParamKeys.Strength] = 1;
            var meta = _registry.Find(id)!.Metadata;
            foreach (var p in meta.Parameters.Where(p => p.Kind == ParameterKind.Slider && p.Key is not (ParamKeys.Duration or ParamKeys.Cooldown or ParamKeys.Frequency)))
                e.Values[p.Key] = p.Max; // densest settings
        });
        engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
        var batch = new QuadBatch(8192);
        var max = 0;
        for (var f = 0; f < 240; f++) { engine.Update(1 / 60.0, TestHelpers.OneDisplay); batch.Clear(); max = Math.Max(max, engine.Render(TestHelpers.Primary, batch)); }
        // Phantom Diagnostics draws text as solid runs (~6 quads/glyph) until it moves to A's glyph shader mode.
        Assert.InRange(max, 1, id == PhantomDiagnosticsEffect.Id ? 1200 : 600);
    }

    [Fact]
    public void PhantomDiagnostics_StaysOutOfTheCentre_AndDrawsText()
    {
        var center = new RectF(1920 * 0.35f, 1080 * 0.35f, 1920 * 0.3f, 1080 * 0.3f);
        for (var seed = 0; seed < 20; seed++)
        {
            var engine = EngineFor(PhantomDiagnosticsEffect.Id, e => e.Values["panels"] = 3, seed: seed);
            engine.Spawn(_registry.Find(PhantomDiagnosticsEffect.Id)!, TestHelpers.Primary);
            var batch = new QuadBatch(4096);
            Assert.True(RenderFrames(engine, 40, batch) > 100);
            foreach (var q in batch.AsSpan())
                Assert.False(new RectF(q.Rect.X, q.Rect.Y, q.Rect.Z, q.Rect.W).Intersects(center), $"seed {seed}: panel element in the centre");
        }
    }

    [Fact]
    public void RealityDesync_BandCountScalesGeometry()
    {
        int Quads(double bands)
        {
            var engine = EngineFor(RealityDesyncEffect.Id, e => e.Values["bands"] = bands, seed: 5);
            engine.Spawn(_registry.Find(RealityDesyncEffect.Id)!, TestHelpers.Primary);
            return RenderFrames(engine, 30, new QuadBatch(4096));
        }
        Assert.True(Quads(14) > Quads(3) * 2);
    }

    [Fact]
    public void ChromaticShockwave_IsLargeArea_AndNeedsAFlashToken()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Global.Safety.MaxFlashesPerSecond = 1;
        var engine = TestHelpers.Engine(_registry, s);
        var def = _registry.Find(ChromaticShockwaveEffect.Id)!;
        var first = engine.Spawn(def, TestHelpers.Primary);
        Assert.NotNull(first);
        Assert.True(first!.IsLargeArea);
        Assert.Null(engine.Spawn(def, TestHelpers.Primary)); // second onset within the same second is refused
    }

    [Fact]
    public void ChromaticShockwave_EchoFrontsAddRings()
    {
        int Quads(double echoes)
        {
            var engine = EngineFor(ChromaticShockwaveEffect.Id, e => { e.Values["echoes"] = echoes; e.Values["shards"] = 0; }, seed: 3);
            engine.Spawn(_registry.Find(ChromaticShockwaveEffect.Id)!, TestHelpers.Primary);
            return RenderFrames(engine, 50, new QuadBatch(4096));
        }
        Assert.Equal(Quads(0) + 6, Quads(2));
    }

    [Fact]
    public void SignalDecay_ShowsCalibrationPlateOnlyAtTotalLoss()
    {
        // Duration 4 s: decay creeps until 72%, holds at total loss until 90%, then recovers.
        var engine = EngineFor(SignalDecayEffect.Id, e => { e.Values[ParamKeys.Duration] = 4; e.Values[ParamKeys.Strength] = 1; }, seed: 9);
        engine.Spawn(_registry.Find(SignalDecayEffect.Id)!, TestHelpers.Primary);
        var batch = new QuadBatch(4096);
        var early = RenderFrames(engine, 60, batch);          // t = 1.0 s
        var lost = RenderFrames(engine, 150, batch);          // t = 3.5 s (87%)
        Assert.Equal(early + 3, lost);                        // plate: shadow + grid + frame
        Assert.Contains(batch.AsSpan().ToArray(), q => q.Mode == ShaderMode.Grid);
    }

    [Fact]
    public void PixelBleeding_SmearsGrowAndFollowDirection()
    {
        (float W, float H, int N) Smears(double direction, int frames)
        {
            var engine = EngineFor(PixelBleedingEffect.Id, e => { e.Values["direction"] = direction; e.Values[ParamKeys.Duration] = 3; }, seed: 21);
            engine.Spawn(_registry.Find(PixelBleedingEffect.Id)!, TestHelpers.Primary);
            var batch = new QuadBatch(4096);
            RenderFrames(engine, frames, batch);
            // Smear segments are feathered solids that are much longer than wide (or wide than long).
            var solids = batch.AsSpan().ToArray().Where(q => q.Mode == ShaderMode.Solid && q.Params.X > 0).ToArray();
            return (solids.Sum(q => q.Rect.Z), solids.Sum(q => q.Rect.W), solids.Length);
        }
        var downEarly = Smears(0, 10);
        var downLate = Smears(0, 120);
        Assert.True(downLate.H > downEarly.H * 2, "drips should grow");
        Assert.True(downLate.H > downLate.W, "down drips are vertical");
        var side = Smears(1, 120);
        Assert.True(side.W > side.H, "sideways smears are horizontal");
    }

    [Fact]
    public void TemporalEcho_EchoesArePastPositionsOfTheSameShard()
    {
        var engine = EngineFor(TemporalEchoEffect.Id, e => { e.Values["elements"] = 2; e.Values["echoes"] = 4; e.Values["lag"] = 0.1; e.Values[ParamKeys.Duration] = 4; }, seed: 31);
        engine.Spawn(_registry.Find(TemporalEchoEffect.Id)!, TestHelpers.Primary);
        var batch = new QuadBatch(4096);
        RenderFrames(engine, 90, batch);
        // 2 shards × (head + 4 echoes) × (frame + fill); motion smears (Streak) come on top while a shard dashes.
        Assert.Equal(2 * 5 * 2, batch.AsSpan().ToArray().Count(q => q.Mode is ShaderMode.Frame or ShaderMode.Solid));
        var frames = batch.AsSpan().ToArray().Where(q => q.Mode == ShaderMode.Frame).ToArray();
        // All copies of one shard share its size; over 0.4 s of history at least two copies are apart.
        var first = frames.Take(5).ToArray();
        Assert.All(first, q => Assert.Equal(first[0].Rect.Z, q.Rect.Z, 3));
        Assert.True(first.Select(q => (q.Rect.X, q.Rect.Y)).Distinct().Count() >= 2);
    }

    [Fact]
    public void DataRot_SpreadsThenRecedes()
    {
        var engine = EngineFor(DataRotEffect.Id, e => { e.Values[ParamKeys.Duration] = 6; e.Values[ParamKeys.Strength] = 1; e.Values["spread"] = 1; }, seed: 41);
        engine.Spawn(_registry.Find(DataRotEffect.Id)!, TestHelpers.Primary);
        var batch = new QuadBatch(4096);
        int DarkCells() => batch.AsSpan().ToArray().Count(q => q.Mode == ShaderMode.Solid && q.Color.X < 0.05f && q.Color.Z < 0.05f);
        RenderFrames(engine, 30, batch);   // 0.5 s
        var early = DarkCells();
        RenderFrames(engine, 210, batch);  // 4.0 s: full spread
        var peak = DarkCells();
        RenderFrames(engine, 90, batch);   // 5.5 s: receding
        var late = DarkCells();
        Assert.True(peak > early * 2, $"early {early}, peak {peak}");
        Assert.True(late < peak, $"late {late}, peak {peak}");
    }

    [Fact]
    public void GhostSignals_TracesDrift_AndAreStaticInReducedMotion()
    {
        float[] TraceY(bool reduced, int frames)
        {
            var s = TestHelpers.DefaultSettings(_registry);
            s.Experience.MasterIntensity = 1;
            s.Global.Safety.ReducedMotion = reduced;
            var es = s.Experience.Effects[GhostSignalsEffect.Id];
            es.Enabled = true; es.Values["waves"] = 1; es.Values["bands"] = 0; es.Values[ParamKeys.Duration] = 8;
            var engine = TestHelpers.Engine(_registry, s, 51);
            engine.Spawn(_registry.Find(GhostSignalsEffect.Id)!, TestHelpers.Primary);
            var batch = new QuadBatch(4096);
            RenderFrames(engine, frames, batch);
            return batch.AsSpan().ToArray().Select(q => q.Rect.Y).ToArray();
        }
        var a = TraceY(false, 60);
        var b = TraceY(false, 120);
        Assert.True(a.Length > 100);
        Assert.NotEqual(a.Take(100), b.Take(100));                     // moving
        var spanY = a.Max() - a.Min();
        Assert.InRange(spanY, 5, 2 * 120 + 10);                        // a wave, within the amplitude
        Assert.Equal(TraceY(true, 60).Take(100), TraceY(true, 120).Take(100)); // reduced motion: static
    }

    [Fact]
    public void OpticalRecalibration_FocusRingPullsIn()
    {
        float RingRadius(int frames)
        {
            var engine = EngineFor(OpticalRecalibrationEffect.Id, e => e.Values[ParamKeys.Duration] = 3, seed: 61);
            engine.Spawn(_registry.Find(OpticalRecalibrationEffect.Id)!, TestHelpers.Primary);
            var batch = new QuadBatch(4096);
            RenderFrames(engine, frames, batch);
            return batch.AsSpan().ToArray().Single(q => q.Mode == ShaderMode.Ring).Params.X;
        }
        var early = RingRadius(10);
        var late = RingRadius(140); // after lock (p ≈ 0.78)
        Assert.True(late < early * 0.3f, $"early {early}, late {late}");
    }

    [Fact]
    public void FalseWindowEcho_UsesOnlySmallElements_AndEchoesSlideOut()
    {
        var engine = EngineFor(FalseWindowEchoEffect.Id, e => { e.Values["frames"] = 1; e.Values["echoes"] = 6; e.Values["spread"] = 60; e.Values[ParamKeys.Duration] = 4; }, seed: 71);
        var inst = engine.Spawn(_registry.Find(FalseWindowEchoEffect.Id)!, TestHelpers.Primary)!;
        Assert.False(inst.IsLargeArea); // outlines are thin strips, never large-area quads
        var batch = new QuadBatch(4096);
        var extent = new List<float>();
        for (var f = 0; f < 120; f++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            batch.Clear();
            engine.Render(TestHelpers.Primary, batch);
            var quads = batch.AsSpan().ToArray();
            foreach (var q in quads) Assert.True(q.Area / TestHelpers.Primary.Area < SafetyLimits.LargeAreaFraction);
            // Total footprint of all outlines: grows as copies slide out, shrinks when they snap back.
            extent.Add(quads.Max(q => q.Rect.X + q.Rect.Z) - quads.Min(q => q.Rect.X) + quads.Max(q => q.Rect.Y + q.Rect.W) - quads.Min(q => q.Rect.Y));
        }
        Assert.True(extent.Max() - extent.Min() > 40, $"footprint varied by only {extent.Max() - extent.Min():0}px");
    }

    [Fact]
    public void NeuralIntrusion_GrowsFromEdges_NeverReachesCentre_AndRetracts()
    {
        var centre = new RectF(1920 * 0.4f, 1080 * 0.4f, 1920 * 0.2f, 1080 * 0.2f);
        for (var seed = 0; seed < 10; seed++)
        {
            var engine = EngineFor(NeuralIntrusionEffect.Id, e => { e.Values[ParamKeys.Duration] = 5; e.Values["tendrils"] = 8; }, seed: seed);
            engine.Spawn(_registry.Find(NeuralIntrusionEffect.Id)!, TestHelpers.Primary);
            var batch = new QuadBatch(4096);
            var counts = new List<int>();
            for (var f = 0; f < 290; f++)
            {
                engine.Update(1 / 60.0, TestHelpers.OneDisplay);
                batch.Clear();
                counts.Add(engine.Render(TestHelpers.Primary, batch));
                foreach (var q in batch.AsSpan())
                    Assert.False(new RectF(q.Rect.X, q.Rect.Y, q.Rect.Z, q.Rect.W).Intersects(centre), $"seed {seed}: vein in the centre");
            }
            var peak = counts.Max();
            Assert.True(counts[15] < peak, "veins should grow");
            Assert.True(counts[^1] < peak, "veins should retract");
        }
    }

    [Fact]
    public void FrameCollapse_TilesShrinkThenRestore_AndStaySmall()
    {
        float Area(int frames)
        {
            var engine = EngineFor(FrameCollapseEffect.Id, e => { e.Values[ParamKeys.Duration] = 2; e.Values["tiles"] = 10; e.Values["size"] = 0.7; }, seed: 11);
            engine.Spawn(_registry.Find(FrameCollapseEffect.Id)!, TestHelpers.Primary);
            var batch = new QuadBatch(4096);
            RenderFrames(engine, frames, batch);
            var frames7 = batch.AsSpan().ToArray().Where(q => q.Mode == ShaderMode.Frame).ToArray();
            // Every tile stays below the large-area threshold even at the largest settings.
            Assert.All(frames7, q => Assert.True(q.Area / TestHelpers.Primary.Area < 0.1f));
            return frames7.Sum(q => q.Area);
        }
        var start = Area(6);      // p ≈ 0.05
        var held = Area(62);      // p ≈ 0.52 (collapsed)
        var end = Area(118);      // p ≈ 0.98 (restored)
        Assert.True(held < start * 0.2f, $"held {held} vs start {start}");
        Assert.True(end > start * 0.8f, $"end {end} vs start {start}");
    }
}
