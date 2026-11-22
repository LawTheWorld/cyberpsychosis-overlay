using System.Text.Json;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Sandevistan;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Tests;

public class SandevistanControllerTests
{
    private static readonly SandevistanTiming Timing = new(true, DurationSeconds: 4, CooldownSeconds: 5, ActivationSeconds: 0.5, ReleaseSeconds: 0.4, TimeScale: 0.3);

    private static (SandevistanController C, ManualClock Clock) Create(SandevistanTiming? timing = null)
    {
        var clock = new ManualClock();
        return (new SandevistanController(clock, timing ?? Timing), clock);
    }

    [Fact]
    public void StartsIdle_AndActivationRunsFullLifecycle()
    {
        var (c, clock) = Create();
        Assert.Equal(SandevistanPhase.Idle, c.Phase);
        Assert.Equal(SandevistanRequestResult.Activated, c.RequestActivate());
        Assert.Equal(SandevistanPhase.Activating, c.Phase);

        clock.Advance(0.25);
        var mid = c.Snapshot;
        Assert.InRange(mid.Level, 0.01, 0.99);
        Assert.InRange(mid.TimeScale, 0.3, 0.999);

        clock.Advance(0.3); // 0.55: activation (0.5) done
        Assert.Equal(SandevistanPhase.Active, c.Phase);
        Assert.Equal(1, c.Snapshot.Level, 3);
        Assert.Equal(0.3, c.Snapshot.TimeScale, 3);

        clock.Advance(3.9); // 4.45: still inside 0.5 + 4
        Assert.Equal(SandevistanPhase.Active, c.Phase);
        clock.Advance(0.1); // 4.55
        Assert.Equal(SandevistanPhase.Deactivating, c.Phase);

        clock.Advance(0.4); // 4.95: release (0.4) done at 4.9
        Assert.Equal(SandevistanPhase.Cooldown, c.Phase);
        Assert.Equal(0, c.Snapshot.Level);
        Assert.Equal(1, c.Snapshot.TimeScale, 6);

        clock.Advance(4.9); // 9.85: cooldown ends at 9.9
        Assert.Equal(SandevistanPhase.Cooldown, c.Phase);
        clock.Advance(0.1);
        Assert.Equal(SandevistanPhase.Idle, c.Phase);
    }

    [Fact]
    public void Cooldown_RejectsActivation_UntilItExpires()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(5.0);
        Assert.Equal(SandevistanPhase.Cooldown, c.Phase);
        Assert.Equal(SandevistanRequestResult.RejectedCooldown, c.RequestActivate());
        Assert.InRange(c.Snapshot.CooldownRemaining, 4.8, 5.0);
        clock.Advance(5.0);
        Assert.Equal(SandevistanRequestResult.Activated, c.RequestActivate());
        Assert.Equal(2, c.Snapshot.Generation);
    }

    [Fact]
    public void ZeroCooldown_GoesStraightBackToIdle()
    {
        var (c, clock) = Create(Timing with { CooldownSeconds = 0 });
        c.RequestActivate();
        clock.Advance(5.0);
        Assert.Equal(SandevistanPhase.Idle, c.Phase);
    }

    [Fact]
    public void LongGap_CatchesUpOnEveryTransition()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(1000);
        Assert.Equal(SandevistanPhase.Idle, c.Phase);
    }

    [Fact]
    public void Toggle_EndsEarly_FromCurrentLevel()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(0.25); // mid activation
        var before = c.Snapshot.Level;
        Assert.Equal(SandevistanRequestResult.Deactivating, c.RequestActivate());
        var after = c.Snapshot;
        Assert.Equal(SandevistanPhase.Deactivating, after.Phase);
        Assert.True(after.Level <= before + 1e-9, "collapse must not jump above the current level");
        clock.Advance(0.41);
        Assert.Equal(SandevistanPhase.Cooldown, c.Phase);
    }

    [Fact]
    public void Toggle_Disabled_IgnoresSecondPress()
    {
        var (c, clock) = Create();
        c.ToggleEndsEarly = false;
        c.RequestActivate();
        clock.Advance(1);
        Assert.Equal(SandevistanRequestResult.Ignored, c.RequestActivate());
        Assert.Equal(SandevistanPhase.Active, c.Phase);
    }

    [Fact]
    public void PauseResume_FreezesRemainingTime_AndHidesVisual()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(1.5); // active for 1.0 of 4.0
        Assert.True(c.Pause());
        var paused = c.Snapshot;
        Assert.Equal(SandevistanPhase.Paused, paused.Phase);
        Assert.Equal(0, paused.Level);
        Assert.Equal(1, paused.TimeScale, 6);
        Assert.Equal(3.0, paused.ActiveRemaining, 3);

        clock.Advance(60); // long pause: nothing elapses
        Assert.Equal(SandevistanPhase.Paused, c.Phase);
        Assert.False(c.Pause());

        Assert.True(c.Resume());
        Assert.Equal(SandevistanPhase.Active, c.Phase);
        Assert.Equal(3.0, c.Snapshot.ActiveRemaining, 3);
        clock.Advance(2.9);
        Assert.Equal(SandevistanPhase.Active, c.Phase);
        clock.Advance(0.2);
        Assert.Equal(SandevistanPhase.Deactivating, c.Phase);
    }

    [Fact]
    public void PauseDuringActivation_ResumesActivation()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(0.2);
        Assert.True(c.Pause());
        clock.Advance(10);
        Assert.Equal(SandevistanRequestResult.Resumed, c.RequestActivate()); // hotkey while paused resumes
        Assert.Equal(SandevistanPhase.Activating, c.Phase);
        clock.Advance(0.31);
        Assert.Equal(SandevistanPhase.Active, c.Phase);
    }

    [Fact]
    public void OverlongPause_EndsEngagement()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(1);
        c.Pause();
        clock.Advance(SandevistanController.MaxPauseSeconds + 1);
        Assert.Equal(SandevistanPhase.Cooldown, c.Phase);
    }

    [Fact]
    public void DeactivateWhilePaused_SkipsInvisibleCollapse()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(1);
        c.Pause();
        c.RequestDeactivate();
        Assert.Equal(SandevistanPhase.Cooldown, c.Phase);
    }

    [Theory]
    [InlineData(SandevistanPhase.Activating)]
    [InlineData(SandevistanPhase.Active)]
    [InlineData(SandevistanPhase.Paused)]
    [InlineData(SandevistanPhase.Deactivating)]
    [InlineData(SandevistanPhase.Cooldown)]
    public void EmergencyStop_EndsInstantly_FromEveryPhase(SandevistanPhase phase)
    {
        var (c, clock) = Create();
        c.RequestActivate();
        switch (phase)
        {
            case SandevistanPhase.Active: clock.Advance(1); break;
            case SandevistanPhase.Paused: clock.Advance(1); c.Pause(); break;
            case SandevistanPhase.Deactivating: clock.Advance(4.6); break;
            case SandevistanPhase.Cooldown: clock.Advance(6); break;
        }
        Assert.Equal(phase, c.Phase);
        var gen = c.Snapshot.Generation;
        c.EmergencyStop();
        var s = c.Snapshot;
        Assert.Equal(SandevistanPhase.Idle, s.Phase);
        Assert.Equal(0, s.Level);
        Assert.Equal(1, s.TimeScale, 6);
        Assert.NotEqual(gen, s.Generation);
        Assert.Equal(SandevistanRequestResult.Activated, c.RequestActivate()); // no cooldown penalty
    }

    [Fact]
    public void Disabled_RejectsActivation_AndDisablingEndsEngagement()
    {
        var (c, clock) = Create(Timing with { Enabled = false });
        Assert.Equal(SandevistanRequestResult.RejectedDisabled, c.RequestActivate());
        c.Configure(Timing);
        c.RequestActivate();
        clock.Advance(1);
        c.Configure(Timing with { Enabled = false });
        Assert.Equal(SandevistanPhase.Deactivating, c.Phase);
    }

    [Fact]
    public void LiveTimingChange_AppliesToRunningEngagement()
    {
        var (c, clock) = Create();
        c.RequestActivate();
        clock.Advance(2); // 1.5 s into a 4 s active phase
        c.Configure(Timing with { DurationSeconds = 1 });
        Assert.Equal(SandevistanPhase.Deactivating, c.Phase);
    }

    [Fact]
    public void Timing_IsClamped_WithLargeAreaFadeFloor()
    {
        var t = new SandevistanTiming(true, double.NaN, -5, 0.01, 0.0, 9).Clamped();
        Assert.Equal(6, t.DurationSeconds);
        Assert.Equal(0, t.CooldownSeconds);
        Assert.True(t.ActivationSeconds >= Core.Safety.SafetyLimits.MinLargeAreaFadeSeconds);
        Assert.True(t.ReleaseSeconds >= Core.Safety.SafetyLimits.MinLargeAreaFadeSeconds);
        Assert.Equal(1, t.TimeScale);
    }

    [Fact]
    public void ConcurrentRequests_DoNotCorruptState()
    {
        var c = new SandevistanController(new StopwatchClock(), Timing with { CooldownSeconds = 0, DurationSeconds = 0.5 });
        Parallel.For(0, 2000, i =>
        {
            switch (i % 5)
            {
                case 0: c.RequestActivate(); break;
                case 1: c.Pause(); break;
                case 2: c.Resume(); break;
                case 3: _ = c.Snapshot; break;
                case 4: if (i % 97 == 0) c.EmergencyStop(); break;
            }
        });
        c.EmergencyStop();
        Assert.Equal(SandevistanPhase.Idle, c.Phase);
    }
}

public class SandevistanSettingsTests
{
    [Fact]
    public void Defaults_AreSafe()
    {
        var s = new SandevistanSettings();
        Assert.Equal("Ctrl+Alt+Shift+F9", s.Hotkey.ToString());
        Assert.False(SandevistanSettings.SameCombination(s.Hotkey, new HotkeySettings())); // emergency default
    }

    [Fact]
    public void Sanitize_NeverShadowsEmergencyOrPauseHotkey()
    {
        var emergency = new HotkeySettings();                     // Ctrl+Alt+Shift+F12
        var pause = new HotkeySettings { Key = "F9" };            // collides with our default
        var s = new SandevistanSettings { Hotkey = emergency.Clone() }.Sanitize(emergency, pause);
        Assert.False(SandevistanSettings.SameCombination(s.Hotkey, emergency));
        Assert.False(SandevistanSettings.SameCombination(s.Hotkey, pause));
        Assert.True(s.HotkeyEnabled);
    }

    [Fact]
    public void Sanitize_RepairsMissingAndBareKeys()
    {
        var s = new SandevistanSettings { Hotkey = null! }.Sanitize();
        Assert.Equal("F9", s.Hotkey.Key);
        var bare = new SandevistanSettings { Hotkey = new HotkeySettings { Modifiers = HotkeyModifiers.None, Key = "Q" } }.Sanitize();
        Assert.NotEqual(HotkeyModifiers.None, bare.Hotkey.Modifiers);
    }

    [Fact]
    public void Json_WithoutSandevistanKeys_LoadsDefaults()
    {
        var s = JsonSerializer.Deserialize<SandevistanSettings>("{}")!.Sanitize();
        Assert.True(s.HotkeyEnabled);
        Assert.Equal("F9", s.Hotkey.Key);
        var round = JsonSerializer.Deserialize<SandevistanSettings>(JsonSerializer.Serialize(new SandevistanSettings { ToggleEndsEarly = false }))!;
        Assert.False(round.ToggleEndsEarly);
    }
}

public class SandevistanDriverTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private (EffectEngine Engine, SandevistanController Controller, SandevistanDriver Driver, ManualClock Clock, AppSettings Settings) Create(Action<AppSettings>? tweak = null)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        var es = s.Experience.Effects[SandevistanEffect.Id];
        es.Enabled = true;
        es.Values[ParamKeys.Duration] = 2;
        es.Values[ParamKeys.Cooldown] = 3;
        tweak?.Invoke(s);
        var engine = TestHelpers.Engine(_registry, s);
        var clock = new ManualClock();
        var controller = new SandevistanController(clock);
        var driver = new SandevistanDriver(controller, engine, _registry);
        return (engine, controller, driver, clock, s);
    }

    private static void Tick(EffectEngine e, SandevistanDriver d, ManualClock clock, IReadOnlyList<DisplaySurface> surfaces, double seconds)
    {
        const double step = 1 / 60.0;
        for (var t = 0.0; t < seconds; t += step)
        {
            clock.Advance(step);
            e.Update(step, surfaces);
            d.Update(surfaces);
        }
    }

    private static int Visuals(EffectEngine e) => e.Instances.Count(i => i.Id == SandevistanEffect.Id);

    [Fact]
    public void NeverSpawnsWithoutActivation()
    {
        var (engine, _, driver, clock, s) = Create(x => { x.Experience.Instability.Level = 100; x.Experience.MasterFrequency = 2; });
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 60);
        Assert.Equal(0, driver.LiveVisuals);
        Assert.Equal(0, Visuals(engine));
    }

    [Fact]
    public void Activation_SpawnsVisual_TimingComesFromCard_AndItEnds()
    {
        var (engine, controller, driver, clock, _) = Create();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 0.1); // driver pushes card timing
        Assert.Equal(2, controller.Timing.DurationSeconds);
        Assert.Equal(3, controller.Timing.CooldownSeconds);

        Assert.Equal(SandevistanRequestResult.Activated, controller.RequestActivate());
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 0.1);
        Assert.Equal(1, Visuals(engine));

        var batch = new QuadBatch();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1.0);
        engine.Render(TestHelpers.Primary, batch);
        Assert.True(batch.Count > 20, $"quads={batch.Count}");

        Tick(engine, driver, clock, TestHelpers.OneDisplay, 2.5); // 0.45 + 2 + 0.35 elapsed
        Assert.Equal(SandevistanPhase.Cooldown, controller.Phase);
        Assert.Equal(0, Visuals(engine));
        Assert.Equal(0, driver.LiveVisuals);
    }

    [Fact]
    public void EmergencyStopAll_KillsVisualInstantly_AndNeverRespawns()
    {
        var (engine, controller, driver, clock, _) = Create();
        controller.RequestActivate();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 0.5);
        Assert.Equal(1, Visuals(engine));

        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1 / 60.0);
        Assert.Equal(0, engine.InstanceCount);
        Assert.Equal(SandevistanPhase.Idle, controller.Phase);

        Tick(engine, driver, clock, TestHelpers.OneDisplay, 2);
        Assert.Equal(0, Visuals(engine));
    }

    [Fact]
    public void ControllerEmergencyStop_EndsVisualWithoutCollapse()
    {
        var (engine, controller, driver, clock, _) = Create();
        controller.RequestActivate();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1);
        controller.EmergencyStop();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 2 / 60.0);
        Assert.Equal(0, Visuals(engine));
    }

    [Fact]
    public void SessionStop_EndsEngagementGracefully()
    {
        var (engine, controller, driver, clock, _) = Create();
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        controller.RequestActivate();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StopSession));
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 0.5);
        Assert.Equal(0, Visuals(engine));
        Assert.Equal(SandevistanPhase.Cooldown, controller.Phase);
    }

    [Fact]
    public void FlashGuard_DefersExtraDisplays_ThenSpawnsAll()
    {
        var three = new List<DisplaySurface>(TestHelpers.TwoDisplays)
        {
            new(2, @"\\.\DISPLAY3", new RectF(-1920, 0, 1920, 1080), false, 1f),
        };
        var (engine, controller, driver, clock, _) = Create(x => x.Global.Safety.MaxFlashesPerSecond = 1);
        controller.RequestActivate();
        Tick(engine, driver, clock, three, 1 / 60.0);
        Assert.Equal(1, Visuals(engine));
        Assert.Equal(2, driver.PendingVisuals);
        Tick(engine, driver, clock, three, 2.2);
        Assert.Equal(3, three.Select(d => d.DeviceName).Intersect(engine.Instances.Where(i => i.Id == SandevistanEffect.Id).Select(i => i.Surface.DeviceName)).Count());
    }

    [Fact]
    public void ScreenWideSafetySwitch_DisablesSandevistan()
    {
        var (engine, controller, driver, clock, _) = Create(x => x.Global.Safety.AllowScreenWideEffects = false);
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 0.1);
        Assert.Equal(SandevistanRequestResult.RejectedDisabled, controller.RequestActivate());
    }

    [Fact]
    public void DisabledCard_RejectsActivation()
    {
        var (engine, controller, driver, clock, _) = Create(x => x.Experience.Effects[SandevistanEffect.Id].Enabled = false);
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 0.1);
        Assert.Equal(SandevistanRequestResult.RejectedDisabled, controller.RequestActivate());
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1);
        Assert.Equal(0, Visuals(engine));
    }

    [Fact]
    public void Engaged_SlowsOtherEffectsAnimation_NotTheirLifetime_AndStopRestoresIt()
    {
        var (engine, controller, driver, clock, s) = Create(x =>
        {
            x.Experience.Effects[SandevistanEffect.Id].Values[ParamKeys.Duration] = 10;
            x.Experience.Effects[SandevistanEffect.Id].Values[SandevistanEffect.TimeScaleKey] = 0.3;
            x.Experience.Effects[Effects.Library.DigitalNoiseEffect.Id].Values[ParamKeys.Duration] = 5;
        });
        controller.RequestActivate();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1.0); // fully active
        Assert.Equal(0.3, engine.TimeScale, 3);

        var other = engine.Spawn(_registry.Find(Effects.Library.DigitalNoiseEffect.Id)!, TestHelpers.Primary)!;
        var visual = engine.Instances.First(i => i.Id == SandevistanEffect.Id);
        var (t0, v0) = (other.LocalTime, visual.LocalTime);
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1.0);
        Assert.InRange(other.LocalTime - t0, 0.27, 0.33);   // slowed
        Assert.InRange(visual.LocalTime - v0, 0.97, 1.03);  // the Sandevistan visual itself is exempt
        Assert.InRange(other.Age, 0.97, 1.03);              // lifetime stays wall-clock

        controller.EmergencyStop();
        Tick(engine, driver, clock, TestHelpers.OneDisplay, 1 / 60.0);
        Assert.Equal(1, engine.TimeScale);
    }

    [Fact]
    public void EngineTimeScale_IsClamped()
    {
        var engine = TestHelpers.Engine(_registry, TestHelpers.DefaultSettings(_registry));
        engine.TimeScale = 0;
        Assert.Equal(0.1, engine.TimeScale);
        engine.TimeScale = double.NaN;
        Assert.Equal(1, engine.TimeScale);
        engine.TimeScale = 5;
        Assert.Equal(1, engine.TimeScale);
    }

    [Fact]
    public void Visual_DoesNotAllocatePerFrame()
    {
        var (engine, controller, driver, clock, _) = Create(x => x.Experience.Effects[SandevistanEffect.Id].Values[ParamKeys.Duration] = 20);
        controller.RequestActivate();
        var batch = new QuadBatch(4096);
        void Frame()
        {
            clock.Advance(1 / 60.0);
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            driver.Update(TestHelpers.OneDisplay);
            batch.Clear();
            engine.Render(TestHelpers.Primary, batch);
        }
        for (var i = 0; i < 120; i++) Frame(); // warm-up (stats snapshot, JIT)
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 300; i++) Frame();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 4096, $"allocated {allocated} bytes over 300 frames");
    }
}
