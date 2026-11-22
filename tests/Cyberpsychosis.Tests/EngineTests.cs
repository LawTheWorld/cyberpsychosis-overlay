using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;
using Cyberpsychosis.Effects.Presets;

namespace Cyberpsychosis.Tests;

public class RegistryTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Fact]
    public void AllEffects_HaveUniqueIds_AndStandardControls()
    {
        Assert.Equal(_registry.All.Count, _registry.All.Select(d => d.Metadata.Id).Distinct().Count());
        foreach (var d in _registry.All)
        {
            var m = d.Metadata;
            Assert.False(string.IsNullOrWhiteSpace(m.Name));
            Assert.False(string.IsNullOrWhiteSpace(m.Description));
            foreach (var key in new[] { ParamKeys.Strength, ParamKeys.Frequency, ParamKeys.Duration, ParamKeys.Cooldown, ParamKeys.Opacity })
                Assert.NotNull(m.Find(key));
            foreach (var p in m.Parameters.Where(p => p.Kind == ParameterKind.Slider))
                Assert.InRange(p.Default, p.Min, p.Max);
        }
    }

    [Fact]
    public void Normalize_FillsMissing_RemovesUnknown_Clamps()
    {
        var e = new ExperienceSettings();
        e.Effects["bogus"] = new EffectSettings();
        e.Effects[DigitalNoiseEffect.Id] = new EffectSettings { Enabled = true, Values = { [ParamKeys.Strength] = 9, ["junk"] = 1 }, Colors = { [ParamKeys.PrimaryColor] = "nope" } };
        _registry.NormalizeExperience(e);
        Assert.False(e.Effects.ContainsKey("bogus"));
        Assert.Equal(_registry.All.Count, e.Effects.Count);
        var dn = e.Effects[DigitalNoiseEffect.Id];
        Assert.Equal(1, dn.Values[ParamKeys.Strength]);
        Assert.False(dn.Values.ContainsKey("junk"));
        Assert.Equal("#FF2A4D", dn.Colors[ParamKeys.PrimaryColor]);
    }
}

public class EngineTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private AppSettings Settings(Action<AppSettings>? tweak = null)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        tweak?.Invoke(s);
        return s;
    }

    [Fact]
    public void Session_SpawnsEffects_AndStopAllClearsImmediately()
    {
        var s = Settings(x => { x.Experience.Instability.Level = 70; x.Experience.MasterFrequency = 2; });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 60);
        Assert.True(engine.Stats.TotalSpawns > 5, $"spawns={engine.Stats.TotalSpawns}");
        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.Equal(0, engine.InstanceCount);
        Assert.False(engine.SessionActive);
    }

    [Fact]
    public void DisabledEffects_AreNeverScheduled()
    {
        var s = Settings(x =>
        {
            x.Experience.Instability.Level = 90;
            x.Experience.MasterFrequency = 2;
            foreach (var e in x.Experience.Effects) e.Value.Enabled = e.Key == DigitalNoiseEffect.Id;
        });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        var seen = new HashSet<string>();
        TestHelpers.Run(engine, 120, perFrame: () => { foreach (var i in engine.Instances) seen.Add(i.Id); });
        Assert.Equal(new[] { DigitalNoiseEffect.Id }, seen.ToArray());
    }

    [Fact]
    public void MaxSimultaneous_IsRespected()
    {
        var s = Settings(x =>
        {
            x.Experience.Instability.Level = 100;
            x.Experience.MasterFrequency = 2;
            x.Experience.MaxSimultaneousEffects = 2;
            x.Experience.GlobalCooldownSeconds = 0;
            foreach (var e in x.Experience.Effects.Values) { e.Values[ParamKeys.Cooldown] = 0; e.Values[ParamKeys.Frequency] = 20; }
        });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        var max = 0;
        TestHelpers.Run(engine, 60, perFrame: () => max = Math.Max(max, engine.Instances.Count(i => !i.Cancelled)));
        Assert.InRange(max, 1, 2);
    }

    [Fact]
    public void PerEffectCooldown_IsRespected()
    {
        var s = Settings(x =>
        {
            x.Experience.Instability.Level = 100;
            x.Experience.MasterFrequency = 2;
            x.Experience.GlobalCooldownSeconds = 0;
            foreach (var e in x.Experience.Effects) e.Value.Enabled = e.Key == DigitalNoiseEffect.Id;
            var dn = x.Experience.Effects[DigitalNoiseEffect.Id];
            dn.Values[ParamKeys.Cooldown] = 10;
            dn.Values[ParamKeys.Frequency] = 20;
            dn.Values[ParamKeys.Duration] = 0.3;
        });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 61);
        // 60 s window with a 10 s cooldown allows at most 7 spawns (t≈1 then every 10 s).
        Assert.InRange(engine.Stats.TotalSpawns, 1, 7);
    }

    [Fact]
    public void Preview_WorksForDisabledEffect_AndEndsAfterDuration()
    {
        var s = Settings(x =>
        {
            var c = x.Experience.Effects[CorruptedGridEffect.Id];
            c.Enabled = false;
            c.Values[ParamKeys.Duration] = 1.0;
        });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, CorruptedGridEffect.Id));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.True(engine.HasPreview);
        var batch = new QuadBatch();
        Assert.True(engine.Render(TestHelpers.Primary, batch) >= 0);
        TestHelpers.Run(engine, 1.2);
        Assert.False(engine.HasPreview);
    }

    [Fact]
    public void StopPreview_FadesOutQuickly()
    {
        var engine = TestHelpers.Engine(_registry, Settings());
        engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, ScanlineDisruptionEffect.Id));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.True(engine.HasPreview);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StopPreview));
        TestHelpers.Run(engine, 0.3);
        Assert.False(engine.HasPreview);
    }

    [Fact]
    public void Preview_TargetsRequestedDisplay()
    {
        var engine = TestHelpers.Engine(_registry, Settings());
        engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, DigitalNoiseEffect.Id, TestHelpers.Secondary.DeviceName));
        engine.Update(1 / 60.0, TestHelpers.TwoDisplays);
        Assert.Equal(TestHelpers.Secondary.DeviceName, engine.Instances.Single().Surface.DeviceName);
    }

    [Fact]
    public void MasterIntensityZero_RendersNothing()
    {
        var s = Settings(x => x.Experience.MasterIntensity = 0);
        var engine = TestHelpers.Engine(_registry, s);
        // Force a scheduled spawn of every effect directly and render.
        foreach (var def in _registry.All) engine.Spawn(def, TestHelpers.Primary);
        TestHelpers.Run(engine, 0.3);
        var batch = new QuadBatch();
        engine.Render(TestHelpers.Primary, batch);
        Assert.Equal(0, batch.Count);
    }

    [Fact]
    public void LiveConfigChange_AffectsRunningInstances()
    {
        var s = Settings(x => x.Experience.Effects[DigitalNoiseEffect.Id].Values[ParamKeys.Duration] = 4);
        var engine = TestHelpers.Engine(_registry, s);
        engine.Spawn(_registry.Find(DigitalNoiseEffect.Id)!, TestHelpers.Primary);
        TestHelpers.Run(engine, 0.5);
        var before = new QuadBatch();
        engine.Render(TestHelpers.Primary, before);
        Assert.True(before.Count > 0);
        var beforeMaxAlpha = before.AsSpan().ToArray().Max(q => q.Color.W);

        s.Experience.Effects[DigitalNoiseEffect.Id].Values[ParamKeys.Opacity] = 0.2;
        engine.Publish(EngineConfig.Build(s, _registry));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        var after = new QuadBatch();
        engine.Render(TestHelpers.Primary, after);
        var afterMaxAlpha = after.AsSpan().ToArray().Max(q => q.Color.W);
        Assert.True(afterMaxAlpha < beforeMaxAlpha * 0.5f, $"{afterMaxAlpha} vs {beforeMaxAlpha}");
    }

    [Fact]
    public void DisablingEffect_CancelsRunningInstance()
    {
        var s = Settings(x => x.Experience.Effects[DigitalNoiseEffect.Id].Values[ParamKeys.Duration] = 4);
        var engine = TestHelpers.Engine(_registry, s);
        engine.Spawn(_registry.Find(DigitalNoiseEffect.Id)!, TestHelpers.Primary);
        s.Experience.Effects[DigitalNoiseEffect.Id].Enabled = false;
        engine.Publish(EngineConfig.Build(s, _registry));
        TestHelpers.Run(engine, 0.4);
        Assert.Equal(0, engine.InstanceCount);
    }

    [Fact]
    public void ScreenWideSafetySwitch_BlocksScreenWideEffects()
    {
        var s = Settings(x =>
        {
            x.Global.Safety.AllowScreenWideEffects = false;
            x.Experience.Instability.Level = 100;
            x.Experience.MasterFrequency = 2;
        });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 120, perFrame: () =>
            Assert.DoesNotContain(engine.Instances, i => _registry.Find(i.Id)!.Metadata.ScreenWide));
    }

    [Fact]
    public void SessionLimit_StopsSession()
    {
        var s = Settings(x => x.Global.Safety.SessionLimitMinutes = 0.05); // 3 seconds
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 4);
        Assert.False(engine.SessionActive);
        Assert.True(engine.Stats.SessionLimitReached);
    }

    [Fact]
    public void Scheduling_IsDeterministicForSeed()
    {
        long Spawns(int seed)
        {
            var s = Settings(x => { x.Experience.Instability.Level = 70; });
            var e = TestHelpers.Engine(_registry, s, seed);
            e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
            var ids = new List<string>();
            TestHelpers.Run(e, 90, perFrame: () => { });
            return e.Stats.TotalSpawns;
        }
        Assert.Equal(Spawns(7), Spawns(7));
    }

    [Fact]
    public void RepeatedEffect_IsAvoided()
    {
        // With all effects equally eligible, the same effect should rarely appear three times in a row.
        var s = Settings(x =>
        {
            x.Experience.Instability.Level = 100;
            x.Experience.MasterFrequency = 2;
            x.Experience.GlobalCooldownSeconds = 0.5;
            x.Global.Safety.AllowScreenWideEffects = false;
            foreach (var e in x.Experience.Effects.Values) { e.Enabled = true; e.Values[ParamKeys.Cooldown] = 0; e.Values[ParamKeys.Frequency] = 10; e.Values[ParamKeys.Duration] = 0.3; }
        });
        var engine = TestHelpers.Engine(_registry, s, 99);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        var sequence = new List<string>();
        var last = 0L;
        TestHelpers.Run(engine, 300, perFrame: () =>
        {
            if (engine.Stats.TotalSpawns != last)
            {
                last = engine.Stats.TotalSpawns;
                var newest = engine.Instances.LastOrDefault(i => !i.IsPreview);
                if (newest is not null) sequence.Add(newest.Id);
            }
        });
        Assert.True(sequence.Count > 50);
        var triples = 0;
        for (var i = 2; i < sequence.Count; i++) if (sequence[i] == sequence[i - 1] && sequence[i] == sequence[i - 2]) triples++;
        Assert.True(triples < sequence.Count * 0.15, $"triples={triples} of {sequence.Count}");
    }
}

public class SafetyRenderTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    public static IEnumerable<object[]> EffectIds() => EffectRegistry.CreateDefault().All.Select(d => new object[] { d.Metadata.Id });

    [Theory]
    [MemberData(nameof(EffectIds))]
    public void EveryEffect_RespectsLargeAreaOpacityCap_AtMaxSettings(string id)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        s.Global.Safety.MaxLargeAreaOpacity = 0.2;
        var es = s.Experience.Effects[id];
        es.Enabled = true;
        es.Values[ParamKeys.Strength] = 1;
        es.Values[ParamKeys.Opacity] = 1;
        es.Values[ParamKeys.Duration] = _registry.Find(id)!.Metadata.Find(ParamKeys.Duration)!.Max;
        var engine = TestHelpers.Engine(_registry, s);
        foreach (var surface in TestHelpers.TwoDisplays) engine.Spawn(_registry.Find(id)!, surface);
        var batch = new QuadBatch();
        for (var f = 0; f < 600; f++)
        {
            engine.Update(1 / 60.0, TestHelpers.TwoDisplays);
            foreach (var surface in TestHelpers.TwoDisplays)
            {
                batch.Clear();
                engine.Render(surface, batch);
                foreach (var q in batch.AsSpan())
                {
                    Assert.True(float.IsFinite(q.Rect.X) && float.IsFinite(q.Rect.Z) && float.IsFinite(q.Color.W));
                    Assert.InRange(q.Color.W, 0, (float)SafetyLimits.AbsoluteMaxOpacity + 1e-4f);
                    if (q.Area / surface.Area > SafetyLimits.LargeAreaFraction)
                        Assert.True(q.Color.W <= 0.2f + 1e-4f, $"{id}: large quad alpha {q.Color.W}");
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(EffectIds))]
    public void EveryEffect_RendersInReducedMotion_AndAtZeroAndFullStrength(string id)
    {
        foreach (var reduced in new[] { false, true })
        foreach (var strength in new[] { 0.0, 0.5, 1.0 })
        {
            var s = TestHelpers.DefaultSettings(_registry);
            s.Global.Safety.ReducedMotion = reduced;
            s.Experience.MasterIntensity = 1;
            s.Experience.Effects[id].Values[ParamKeys.Strength] = strength;
            var engine = TestHelpers.Engine(_registry, s);
            engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, id));
            var batch = new QuadBatch();
            var total = 0;
            for (var f = 0; f < 90; f++)
            {
                engine.Update(1 / 60.0, TestHelpers.OneDisplay);
                batch.Clear();
                total += engine.Render(TestHelpers.Primary, batch);
            }
            if (strength == 0) Assert.Equal(0, total);
            else Assert.True(total > 0, $"{id} reduced={reduced} strength={strength} drew nothing");
        }
    }

    [Fact]
    public void LargeAreaPreviews_AreQueued_NotDropped()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Global.Safety.MaxFlashesPerSecond = 1;
        var engine = TestHelpers.Engine(_registry, s);
        var ids = new[] { ScanlineDisruptionEffect.Id, NeuralPulseEffect.Id, PeripheralInterferenceEffect.Id };
        foreach (var id in ids) engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, id));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.Single(engine.Instances);
        Assert.True(engine.HasPendingCommands);
        var seen = new HashSet<string>();
        TestHelpers.Run(engine, 3, perFrame: () => { foreach (var i in engine.Instances) seen.Add(i.Id); });
        Assert.Equal(ids.OrderBy(x => x), seen.OrderBy(x => x));
    }

    [Fact]
    public void LargeAreaOnsets_AreRateLimited()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Global.Safety.MaxFlashesPerSecond = 1;
        var engine = TestHelpers.Engine(_registry, s);
        var accepted = 0;
        foreach (var id in new[] { ScanlineDisruptionEffect.Id, NeuralPulseEffect.Id, PeripheralInterferenceEffect.Id })
            if (engine.Spawn(_registry.Find(id)!, TestHelpers.Primary) is not null) accepted++;
        Assert.Equal(1, accepted);
    }
}

public class PresetTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Fact]
    public void SixPresets_WithRequiredNames_AndMeaningfulDifferences()
    {
        var presets = BuiltInPresets.Create(_registry);
        Assert.Equal(new[] { "Stable Chrome", "Neural Interference", "Edgerunner", "Cyberpsychosis", "Critical Breakdown", "Custom" }, presets.Select(p => p.Name));
        Assert.Equal(presets.Count, presets.Select(p => (p.Experience.MasterIntensity, p.Experience.Instability.Mode, p.Experience.MaxSimultaneousEffects)).Distinct().Count());
        foreach (var p in presets) Assert.Equal(_registry.All.Count, p.Experience.Effects.Count);
    }

    [Fact]
    public void HighIntensityDetection()
    {
        var presets = BuiltInPresets.Create(_registry).ToDictionary(p => p.Name);
        Assert.True(BuiltInPresets.IsHighIntensity(presets["Critical Breakdown"].Experience));
        Assert.False(BuiltInPresets.IsHighIntensity(presets["Stable Chrome"].Experience));
        Assert.False(BuiltInPresets.IsHighIntensity(presets["Neural Interference"].Experience));
    }
}

public class ProfileManagerTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private ProfileManager Create(string dir) => new(dir, () => BuiltInPresets.Create(_registry), _registry.NormalizeExperience);

    [Fact]
    public void BuiltIns_AreProtected()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        Assert.Throws<ProfileException>(() => pm.Save("Edgerunner", "", new ExperienceSettings()));
        Assert.Throws<ProfileException>(() => pm.Delete("Edgerunner"));
        Assert.Throws<ProfileException>(() => pm.Rename("Edgerunner", "X"));
    }

    [Fact]
    public void Save_Rename_Duplicate_Delete_Lifecycle()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        var exp = BuiltInPresets.DefaultExperience(_registry);
        exp.MasterIntensity = 0.77;
        pm.Save("Mine", "desc", exp);
        Assert.Equal(0.77, pm.Find("Mine")!.Experience.MasterIntensity);

        pm.Rename("Mine", "Renamed");
        Assert.Null(pm.Find("Mine"));
        Assert.NotNull(pm.Find("Renamed"));

        var dup = pm.Duplicate("Renamed");
        Assert.Equal("Renamed Copy", dup.Name);
        var dup2 = pm.Duplicate("Renamed");
        Assert.Equal("Renamed Copy 2", dup2.Name);

        pm.Delete("Renamed");
        Assert.Null(pm.Find("Renamed"));
        Assert.Equal(2, pm.GetUserProfiles().Count);
    }

    [Fact]
    public void Export_Import_RoundTrip_WithCollisionSuffix()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(Path.Combine(d.Path, "profiles"));
        var exp = BuiltInPresets.DefaultExperience(_registry);
        exp.Effects[DigitalNoiseEffect.Id].Values[ParamKeys.Strength] = 0.91;
        exp.Effects[DigitalNoiseEffect.Id].Colors[ParamKeys.PrimaryColor] = "#00FF00";
        pm.Save("Shared", "", exp);
        var file = Path.Combine(d.Path, "shared.json");
        pm.Export("Shared", file);
        var imported = pm.Import(file);
        Assert.Equal("Shared 2", imported.Name);
        Assert.Equal(0.91, imported.Experience.Effects[DigitalNoiseEffect.Id].Values[ParamKeys.Strength]);
        Assert.Equal("#00FF00", imported.Experience.Effects[DigitalNoiseEffect.Id].Colors[ParamKeys.PrimaryColor]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad/name")]
    [InlineData("bad:name")]
    public void InvalidNames_AreRejected(string name)
    {
        Assert.Throws<ProfileException>(() => ProfileManager.ValidateName(name));
    }

    [Fact]
    public void Import_RejectsGarbage()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        var f = Path.Combine(d.Path, "garbage.json");
        File.WriteAllText(f, "not json at all");
        Assert.ThrowsAny<Exception>(() => pm.Import(f));
    }
}
