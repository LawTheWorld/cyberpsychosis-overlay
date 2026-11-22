using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;
using Cyberpsychosis.Effects.Presets;

namespace Cyberpsychosis.Tests;

public class PauseTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Fact]
    public void Pause_HidesAndFreezes_ResumeContinuesSameSession()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Instability.Level = 80;
        s.Experience.MasterFrequency = 2;
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 20);
        while (engine.InstanceCount == 0) TestHelpers.Run(engine, 0.5);

        engine.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        var sessionAtPause = engine.Stats.SessionSeconds;
        var spawnsAtPause = engine.Stats.TotalSpawns;
        var instances = engine.InstanceCount;
        var ages = engine.Instances.Select(i => i.Age).ToArray();
        TestHelpers.Run(engine, 30);

        Assert.True(engine.Paused && engine.SessionActive);
        Assert.Equal(spawnsAtPause, engine.Stats.TotalSpawns);
        Assert.Equal(instances, engine.InstanceCount);
        Assert.Equal(ages, engine.Instances.Select(i => i.Age).ToArray());
        Assert.Equal(sessionAtPause, engine.Stats.SessionSeconds, 3);
        var batch = new QuadBatch();
        Assert.Equal(0, engine.Render(TestHelpers.Primary, batch));

        engine.Enqueue(new EngineCommand(EngineCommandKind.Resume));
        TestHelpers.Run(engine, 20);
        Assert.False(engine.Paused);
        Assert.True(engine.Stats.SessionSeconds > sessionAtPause + 15);
        Assert.True(engine.Stats.TotalSpawns > spawnsAtPause);
    }

    [Fact]
    public void Pause_WithoutSession_IsIgnored_AndStopAllClearsPause()
    {
        var engine = TestHelpers.Engine(_registry, TestHelpers.DefaultSettings(_registry));
        engine.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.False(engine.Paused);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        engine.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.True(engine.Paused);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.False(engine.Paused);
        Assert.False(engine.SessionActive);
        Assert.Equal(0, engine.InstanceCount);
    }

    [Fact]
    public void PreviewsStillWorkWhilePaused()
    {
        var engine = TestHelpers.Engine(_registry, TestHelpers.DefaultSettings(_registry));
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        engine.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, RgbDesyncEffect.Id));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        var batch = new QuadBatch();
        TestHelpers.Run(engine, 0.1);
        Assert.True(engine.Render(TestHelpers.Primary, batch) > 0);
    }
}

public class DirectorTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private static readonly TrackedWindow Window = new(0x1234, new RectF(300, 200, 900, 600), 0, true, false);
    private static WindowSnapshot OneWindow() => new([Window], ForegroundContext.Application, Window.Bounds);

    private EffectEngine Start(Action<AppSettings>? tweak = null, int seed = 7)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Instability.Level = 60;
        foreach (var e in s.Experience.Effects.Values) e.Enabled = true;
        tweak?.Invoke(s);
        var engine = TestHelpers.Engine(_registry, s, seed);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        return engine;
    }

    [Fact]
    public void Templates_ReferenceRegisteredEffects_AndAreOrdered()
    {
        foreach (var t in AnomalyDirector.Templates)
        {
            Assert.InRange(t.Complexity, 1, 4);
            Assert.NotEmpty(t.Stages);
            foreach (var st in t.Stages) Assert.NotNull(_registry.Find(st.EffectId));
            Assert.Equal(t.Stages.OrderBy(x => x.At).Select(x => x.At), t.Stages.Select(x => x.At));
            Assert.True(t.StabilizeAt > t.Stages[^1].At, $"{t.Id} stabilises before its last stage");
        }
        Assert.Equal(AnomalyDirector.Templates.Count, AnomalyDirector.Templates.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void TriggeredEvent_RunsStagesInOrder_FocusesForegroundWindow_ThenStabilises()
    {
        var engine = Start(s => { s.Experience.MaxSimultaneousEffects = 12; s.Global.Safety.MaxFlashesPerSecond = 3; });
        engine.SetWindows(OneWindow());
        engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEvent, "neural-collapse"));
        var order = new List<string>();
        var seen = new HashSet<EffectInstance>();
        var t = AnomalyDirector.Templates.First(x => x.Id == "neural-collapse");
        var steps = (int)((t.StabilizeAt - 0.05) * 60);
        var batch = new QuadBatch();
        var midEventQuads = 0;
        for (var f = 0; f < steps; f++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            foreach (var i in engine.Instances)
                if (i.IsEventStage && seen.Add(i)) order.Add(i.Id);
            if (f == 120)
            {
                batch.Clear();
                midEventQuads = engine.Render(TestHelpers.Primary, batch);
            }
        }
        Assert.Equal("NEURAL COLLAPSE", engine.Stats.ActiveEvent);
        var expected = t.Stages.Select(st => st.EffectId).Distinct().ToList();
        Assert.Equal(expected, order.Distinct().ToList());
        Assert.True(midEventQuads > 0);

        TestHelpers.Run(engine, 0.5);
        Assert.Null(engine.Stats.ActiveEvent);
        Assert.All(engine.Instances, i => Assert.True(i.Cancelled || !i.IsEventStage || i.Age < 0.5));
        Assert.True(engine.Director.Recovering(engine.Now), "a recovery period follows the event");
    }

    [Fact]
    public void Events_RespectHardInstanceCap_AndFlashGuard()
    {
        var engine = Start(s =>
        {
            s.Experience.MaxSimultaneousEffects = 3;
            s.Experience.Events.Frequency = 6;
            s.Experience.Events.Complexity = 4;
            s.Experience.Instability.Level = 100;
            s.Global.Safety.MaxFlashesPerSecond = 1;
        });
        var max = 0;
        var largeOnsets = new List<double>();
        var seen = new HashSet<EffectInstance>();
        TestHelpers.Run(engine, 90, perFrame: () =>
        {
            max = Math.Max(max, engine.Instances.Count(i => !i.Cancelled));
            foreach (var i in engine.Instances)
                if (i.IsLargeArea && seen.Add(i)) largeOnsets.Add(engine.Now);
        });
        Assert.True(engine.Director.EventsStarted > 0);
        Assert.InRange(max, 1, 3 + 4);
        for (var i = 1; i < largeOnsets.Count; i++)
            Assert.True(largeOnsets[i] - largeOnsets[i - 1] >= 1.0 - 1e-6, "large-area onsets exceed the flash limit");
    }

    [Fact]
    public void DisabledEffects_AreNeverSpawnedByEvents()
    {
        var engine = Start(s =>
        {
            foreach (var e in s.Experience.Effects) e.Value.Enabled = e.Key is DataTearingEffect.Id or DigitalNoiseEffect.Id;
            s.Experience.Events.Frequency = 6;
        });
        var seen = new HashSet<string>();
        TestHelpers.Run(engine, 120, perFrame: () => { foreach (var i in engine.Instances) seen.Add(i.Id); });
        Assert.True(engine.Director.EventsStarted > 0);
        Assert.Subset(new HashSet<string> { DataTearingEffect.Id, DigitalNoiseEffect.Id }, seen);
    }

    [Fact]
    public void EventsDisabled_MeansNoEvents()
    {
        var engine = Start(s => s.Experience.Events.Enabled = false);
        TestHelpers.Run(engine, 120);
        Assert.Equal(0, engine.Director.EventsStarted);
    }

    [Fact]
    public void ComplexityLimitsTemplates()
    {
        var engine = Start(s => { s.Experience.Events.Complexity = 1; s.Experience.Events.Frequency = 6; s.Experience.Instability.Level = 100; });
        var names = new HashSet<string>();
        TestHelpers.Run(engine, 180, perFrame: () => { if (engine.Stats.ActiveEvent is { } n) names.Add(n); });
        Assert.NotEmpty(names);
        var allowed = AnomalyDirector.Templates.Where(t => t.Complexity <= 1).Select(t => t.Name).ToHashSet();
        Assert.Subset(allowed, names);
    }

    [Fact]
    public void CyberpsychoPacing_CyclesThroughBreakdownAndStabilisation()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience = BuiltInPresets.Create(_registry).First(p => p.Name == BuiltInPresets.Cyberpsycho).Experience.Clone();
        var engine = TestHelpers.Engine(_registry, s, 99);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        var phases = new List<PacingPhase>();
        var stableFramesWithContent = 0;
        TestHelpers.Run(engine, 120, perFrame: () =>
        {
            var p = engine.Director.Phase;
            if (phases.Count == 0 || phases[^1] != p) phases.Add(p);
            // During stabilisation nothing new is scheduled (existing instances are fading out).
            if (p == PacingPhase.Stabilized && engine.Instances.Any(i => !i.Cancelled && i.Age < 0.02)) stableFramesWithContent++;
        });
        Assert.Contains(PacingPhase.Calm, phases);
        Assert.Contains(PacingPhase.Escalating, phases);
        Assert.Contains(PacingPhase.Breakdown, phases);
        Assert.Contains(PacingPhase.Stabilized, phases);
        Assert.True(phases.Count >= 8, $"expected repeated cycles, got {string.Join(",", phases)}");
        Assert.Equal(0, stableFramesWithContent);
    }
}

public class WindowTargetTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Theory]
    [InlineData(RgbDesyncEffect.Id)]
    [InlineData(WindowFragmentationEffect.Id)]
    [InlineData(GhostFramesEffect.Id)]
    [InlineData(BorderInstabilityEffect.Id)]
    public void WindowEffects_DrawAroundTheTrackedWindow(string id)
    {
        var win = new TrackedWindow(42, new RectF(600, 300, 700, 400), 0, true, false);
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        var engine = TestHelpers.Engine(_registry, s);
        engine.SetWindows(new WindowSnapshot([win], ForegroundContext.Application, win.Bounds));
        engine.Spawn(_registry.Find(id)!, TestHelpers.Primary);
        var batch = new QuadBatch();
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        TestHelpers.Run(engine, 0.15);
        engine.Render(TestHelpers.Primary, batch);
        Assert.True(batch.Count > 0);
        // Every quad stays near the window (allowing for displacement/trails).
        var zone = win.Bounds.Inflate(500, 300);
        foreach (var q in batch.AsSpan())
            Assert.True(new RectF(q.Rect.X, q.Rect.Y, q.Rect.Z, q.Rect.W).Intersects(zone), $"{id} drew far from the window");
    }

    [Fact]
    public void WindowTarget_FollowsTheWindowWhenItMoves()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        var engine = TestHelpers.Engine(_registry, s);
        var a = new TrackedWindow(5, new RectF(100, 100, 400, 300), 0, true, false);
        engine.SetWindows(new WindowSnapshot([a], ForegroundContext.Application, a.Bounds));
        engine.Spawn(_registry.Find(BorderInstabilityEffect.Id)!, TestHelpers.Primary);
        TestHelpers.Run(engine, 0.2);
        var moved = a with { Bounds = new RectF(1200, 600, 400, 300) };
        engine.SetWindows(new WindowSnapshot([moved], ForegroundContext.Application, moved.Bounds));
        TestHelpers.Run(engine, 0.05);
        var batch = new QuadBatch();
        engine.Render(TestHelpers.Primary, batch);
        Assert.True(batch.Count > 0);
        Assert.All(batch.AsSpan().ToArray(), q => Assert.True(q.Rect.X > 1000));
    }

    [Fact]
    public void BorderlessFullscreenForeground_TargetsWholeDisplay()
    {
        var game = new TrackedWindow(9, TestHelpers.Primary.Bounds, 0, true, false);
        var snap = new WindowSnapshot([game], ForegroundContext.BorderlessFullscreen, game.Bounds);
        Assert.True(snap.IsGameLike(TestHelpers.Primary));
        Assert.False(snap.IsGameLike(TestHelpers.Secondary));
        var ctx = new SpawnContext
        {
            Surface = TestHelpers.Primary,
            Config = EngineConfig.Build(TestHelpers.DefaultSettings(_registry), _registry).Effects[RgbDesyncEffect.Id],
            Random = new Core.Util.SeededRandom(1), IsPreview = false, ReducedMotion = false, Windows = snap,
        };
        var t = RegionTarget.Pick(ctx, ctx.Random);
        Assert.Equal(RegionTarget.RegionKind.FullDisplay, t.Kind);
        Assert.Equal(TestHelpers.Primary.Bounds, t.Initial);
    }
}

public class PixelFontTests
{
    [Fact]
    public void EveryHudString_IsFullyCovered()
    {
        var strings = HudCorruptionEffect.Headers.Concat(HudCorruptionEffect.Labels).Concat(HudCorruptionEffect.Warnings)
            .Append(PixelFont.Noise).Append("0123456789ABCDEF0X%");
        foreach (var str in strings)
            foreach (var c in str)
                Assert.True(PixelFont.Has(c), $"glyph missing for '{c}' in \"{str}\"");
    }

    [Fact]
    public void GlyphBits_FitInFloatMantissa_AndRenderExpectedShape()
    {
        for (var c = (char)32; c < 128; c++)
        {
            var (a, b) = PixelFont.Get(c);
            Assert.InRange(a, 0, (1 << 20) - 1);
            Assert.InRange(b, 0, (1 << 15) - 1);
            Assert.Equal(a, (int)(float)a);
        }
        // 'T': full top row, centre column below.
        for (var col = 0; col < 5; col++) Assert.True(PixelFont.Pixel('T', col, 0));
        for (var row = 1; row < 7; row++) Assert.True(PixelFont.Pixel('T', 2, row) && !PixelFont.Pixel('T', 0, row));
        Assert.Equal(PixelFont.Get('a'), PixelFont.Get('A'));
    }
}

public class EventSettingsPersistenceTests
{
    [Fact]
    public void EventsCoverageAndPauseHotkey_RoundTrip_AndAreSanitised()
    {
        var s = new AppSettings();
        s.Experience.Events = new EventSettings { Enabled = false, Frequency = 99, Intensity = -3, Complexity = 9, Pacing = true };
        s.Experience.Coverage = 7;
        s.Global.PauseHotkey = new HotkeySettings { Key = "" };
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s));
        Assert.False(back.Experience.Events.Enabled);
        Assert.True(back.Experience.Events.Pacing);
        Assert.Equal(6, back.Experience.Events.Frequency);
        Assert.Equal(0.2, back.Experience.Events.Intensity);
        Assert.Equal(4, back.Experience.Events.Complexity);
        Assert.Equal(1, back.Experience.Coverage);
        Assert.Equal("F10", back.Global.PauseHotkey.Key);
    }

    [Fact]
    public void OldSettingsFileWithoutNewFields_LoadsWithDefaults()
    {
        const string json = """{ "schemaVersion": 1, "activeProfile": "Edgerunner", "experience": { "masterIntensity": 0.6 } }""";
        var s = SettingsStore.Deserialize(json);
        Assert.NotNull(s.Experience.Events);
        Assert.True(s.Experience.Events.Enabled);
        Assert.Equal(0.5, s.Experience.Coverage);
        Assert.Equal("HIGH", BuiltInPresets.MigrateLegacyName(s.ActiveProfile));
    }
}
