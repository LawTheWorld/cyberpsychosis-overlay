using System.Text.Json;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Episodes;

namespace Cyberpsychosis.Tests;

public class EpisodeTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    /// <summary>Records every spawn; availability follows the registry unless overridden.</summary>
    private sealed class FakeSink : IEpisodeSink
    {
        private readonly EffectRegistry _registry;
        public FakeSink(EffectRegistry registry) => _registry = registry;
        public bool Ready { get; set; } = true;
        public HashSet<string> Extra { get; } = new();
        public HashSet<string> Hidden { get; } = new();
        public List<(double Time, string Id, string Device, double Scale, double Duration)> Log { get; } = new(4096);
        public int Stabilizes { get; private set; }
        public double Now { get; set; }
        public bool IsAvailable(string id) => (_registry.Find(id) is not null || Extra.Contains(id)) && !Hidden.Contains(id);
        public bool Spawn(string id, DisplaySurface s, double scale, double duration) { Log.Add((Now, id, s.DeviceName, scale, duration)); return true; }
        public void Stabilize() => Stabilizes++;
    }

    private static EpisodeSettings On(Action<EpisodeSettings>? t = null)
    {
        var s = new EpisodeSettings { Enabled = true, Frequency = 3, Intensity = 1, MaxComplexity = 4, MinRecoverySeconds = 5 };
        t?.Invoke(s);
        return s;
    }

    private static void Run(EpisodeScheduler sch, FakeSink sink, EpisodeSettings settings, double from, double seconds,
                            IReadOnlyList<DisplaySurface>? surfaces = null, double level = 100, Action<double>? perFrame = null)
    {
        const double dt = 1 / 60.0;
        var n = (int)Math.Ceiling(seconds / dt);
        for (var i = 0; i < n; i++)
        {
            var now = from + i * dt;
            sink.Now = now;
            sch.Update(now, dt, settings, level, 1, surfaces ?? TestHelpers.OneDisplay, sink);
            perFrame?.Invoke(now);
        }
    }

    [Fact]
    public void Library_HasSixValidEpisodes()
    {
        var all = EpisodeLibrary.All;
        Assert.Equal(new[] { "TOTAL DESYNCHRONIZATION", "CHROME OVERLOAD", "GHOST PROTOCOL", "NEURAL COLLAPSE", "TERMINAL PSYCHOSIS", "SANDEVISTAN OVERDRIVE" },
                     all.Select(e => e.Name));
        Assert.Equal(all.Count, all.Select(e => e.Id).Distinct().Count());
        foreach (var e in all)
        {
            Assert.InRange(e.Complexity, 1, 4);
            Assert.True(e.Length > 0 && e.RecoverySeconds > 0);
            Assert.NotEmpty(e.Cues);
            foreach (var c in e.Cues)
            {
                Assert.NotEmpty(c.EffectIds);
                Assert.InRange(c.At, 0, e.Length);
                // Every cue can run on this build: at least one alternative is registered.
                Assert.Contains(c.EffectIds, id => _registry.Find(id) is not null);
                foreach (var id in c.EffectIds.Where(id => _registry.Find(id) is not null))
                {
                    var d = _registry.Find(id)!.Metadata.Find(ParamKeys.Duration)!;
                    Assert.InRange(c.Duration, d.Min, d.Max);
                }
            }
        }
    }

    [Theory]
    [InlineData(StrengthCurve.Flat)]
    [InlineData(StrengthCurve.RampUp)]
    [InlineData(StrengthCurve.RampDown)]
    [InlineData(StrengthCurve.Bell)]
    [InlineData(StrengthCurve.Surge)]
    public void Curves_StayInRange(StrengthCurve curve)
    {
        for (var p = -0.1; p <= 1.1; p += 0.05) Assert.InRange(EpisodeDefinition.Sample(curve, p), 0.3f, 1f);
    }

    [Fact]
    public void Scheduling_IsDeterministicForSeed_AndVariesAcrossSeeds()
    {
        List<(double, string, string, double, double)> Log(int seed)
        {
            var sink = new FakeSink(_registry);
            var sch = new EpisodeScheduler(new SeededRandom(seed));
            Run(sch, sink, On(), 0, 300, TestHelpers.TwoDisplays);
            return sink.Log;
        }
        var a = Log(7);
        Assert.True(a.Count > 20, $"cues={a.Count}");
        Assert.Equal(a, Log(7));
        Assert.NotEqual(a, Log(8));
    }

    [Fact]
    public void RecoveryPeriod_SeparatesEpisodes()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(3));
        var settings = On(s => s.MinRecoverySeconds = 9);
        var starts = new List<double>();
        var ends = new List<double>();
        var wasActive = false;
        Run(sch, sink, settings, 0, 600, perFrame: now =>
        {
            var active = sch.Active is not null;
            if (active && !wasActive) starts.Add(now);
            if (!active && wasActive)
            {
                ends.Add(now);
                Assert.True(sch.RecoveryUntil - now >= 9 - 1e-6, "recovery shorter than the minimum");
                Assert.Equal(EpisodePhase.Recovering, sch.PhaseAt(now + 0.01));
            }
            wasActive = active;
        });
        Assert.True(starts.Count >= 5, $"episodes={starts.Count}");
        for (var i = 0; i < ends.Count && i + 1 < starts.Count; i++)
            Assert.True(starts[i + 1] - ends[i] >= 9 - 1e-6, $"gap {starts[i + 1] - ends[i]:0.00}s");
        Assert.Equal(ends.Count, sink.Stabilizes); // every finished episode stabilises
    }

    [Fact]
    public void EmergencyStop_DropsPendingCuesInstantly()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(1));
        var settings = On(s => s.Frequency = 0);
        Assert.True(sch.Trigger(EpisodeLibrary.TerminalPsychosis, 0, TestHelpers.OneDisplay, sink));
        Run(sch, sink, settings, 0, 0.5);
        var fired = sink.Log.Count;
        Assert.True(fired > 0);
        sch.EmergencyStop();
        Assert.Null(sch.Active);
        Assert.Equal(EpisodePhase.Idle, sch.PhaseAt(0.5));
        Run(sch, sink, settings, 0.5, 10);
        Assert.Equal(fired, sink.Log.Count);
    }

    [Fact]
    public void Cancel_StabilizesAndStartsRecovery()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(1));
        sch.Trigger(EpisodeLibrary.ChromeOverload, 0, TestHelpers.OneDisplay, sink);
        Run(sch, sink, On(), 0, 0.4);
        sch.Cancel(0.4, sink);
        Assert.Null(sch.Active);
        Assert.Equal(1, sink.Stabilizes);
        Assert.Equal(EpisodePhase.Recovering, sch.PhaseAt(1.0));
    }

    [Fact]
    public void DisabledOrNotReady_NeverStarts_AndDisablingCancels()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(2));
        Run(sch, sink, On(s => s.Enabled = false), 0, 120);
        sink.Ready = false;
        Run(sch, sink, On(), 120, 120);
        Assert.Empty(sink.Log);
        Assert.Equal(0, sch.EpisodesStarted);

        // An explicitly triggered episode (preview, timeline, manual button) runs even with random episodes off.
        sink.Ready = true;
        sch.Trigger(EpisodeLibrary.NeuralCollapse, 240, TestHelpers.OneDisplay, sink);
        Run(sch, sink, On(s => s.Enabled = false), 240, 0.1);
        Assert.NotNull(sch.Active);
        sch.Cancel(240.2, sink, 0.1);

        // A randomly scheduled one is cancelled as soon as random episodes are switched off.
        var t = 241.0;
        while (sch.Active is null && t < 2000) { Run(sch, sink, On(), t, 1); t += 1; }
        Assert.NotNull(sch.Active);
        Run(sch, sink, On(s => s.Enabled = false), t, 0.1);
        Assert.Null(sch.Active);
    }

    [Fact]
    public void ComplexityAndInstability_LimitWhichEpisodesRun()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(4));
        var seen = new HashSet<string>();
        Run(sch, sink, On(s => s.MaxComplexity = 2), 0, 900, level: 30, perFrame: _ => { if (sch.Active is { } a) seen.Add(a.Id); });
        Assert.NotEmpty(seen);
        Assert.All(seen, id => Assert.True(EpisodeLibrary.Find(id)!.Complexity <= 2 && EpisodeLibrary.Find(id)!.MinInstability <= 30, id));
    }

    [Fact]
    public void Alternatives_UseOnlyAvailableEffects_AndPreferVariety()
    {
        var sink = new FakeSink(_registry);
        sink.Hidden.Add("rgb-desync"); // as on a build without Session A's effect
        var sch = new EpisodeScheduler(new SeededRandom(5));
        for (var i = 0; i < 30; i++)
        {
            sch.Trigger(EpisodeLibrary.TotalDesynchronization, i * 10, TestHelpers.OneDisplay, sink);
            Run(sch, sink, On(s => s.Frequency = 0), i * 10, 4);
        }
        Assert.DoesNotContain(sink.Log, l => l.Id == "rgb-desync"); // hidden: never chosen

        var withA = new FakeSink(_registry);
        withA.Extra.Add("rgb-desync");
        var sch2 = new EpisodeScheduler(new SeededRandom(5));
        for (var i = 0; i < 30; i++)
        {
            sch2.Trigger(EpisodeLibrary.TotalDesynchronization, i * 10, TestHelpers.OneDisplay, withA);
            Run(sch2, withA, On(s => s.Frequency = 0), i * 10, 4);
        }
        Assert.Contains(withA.Log, l => l.Id == "rgb-desync");
        Assert.Contains(withA.Log, l => l.Id == RealityDesyncEffect.Id);
    }

    [Fact]
    public void StrengthFollowsCurveAndIntensity()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(6));
        sch.Trigger(EpisodeLibrary.TotalDesynchronization, 0, TestHelpers.OneDisplay, sink); // RampUp
        Run(sch, sink, On(s => { s.Frequency = 0; s.Intensity = 0.5; }), 0, 4);
        Assert.True(sink.Log.Count >= 4);
        Assert.All(sink.Log, l => Assert.InRange(l.Scale, 0.5 * 0.4 * 0.8 * 0.85, 0.5 * 1.0 * 1.0 * 1.15 + 1e-9));
        Assert.True(sink.Log[^1].Scale > sink.Log[0].Scale, "ramp-up episode should end stronger than it starts");
    }

    [Fact]
    public void AllDisplaysCue_SpawnsOnEveryDisplay()
    {
        var def = new EpisodeDefinition("test", "TEST", 1, 0, 1, StrengthCurve.Flat,
            [new EpisodeCue(0, RealityDesyncEffect.Id, 1, target: CueTarget.AllDisplays, jitter: 0)], 1, 3);
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(1), [def]);
        sch.Trigger("test", 0, TestHelpers.TwoDisplays, sink);
        Run(sch, sink, On(), 0, 0.1, TestHelpers.TwoDisplays);
        Assert.Equal(2, sink.Log.Select(l => l.Device).Distinct().Count());
    }

    [Fact]
    public void Update_DoesNotAllocate()
    {
        var sink = new FakeSink(_registry);
        var sch = new EpisodeScheduler(new SeededRandom(9));
        var settings = On();
        Run(sch, sink, settings, 0, 60); // warm-up
        sink.Log.Clear();
        var from = 60.0;
        var allocated = TestHelpers.MinAllocated(() => { Run(sch, sink, settings, from, 40); from += 40; sink.Log.Clear(); });
        Assert.True(allocated < 1024, $"allocated {allocated} bytes");
    }

    [Fact]
    public void Settings_JsonWithoutKeys_LoadsSafeDefaults_AndSanitizeClamps()
    {
        var s = JsonSerializer.Deserialize<EpisodeSettings>("{}")!.Sanitize();
        Assert.False(s.Enabled);
        Assert.Equal(2, s.MaxComplexity);
        var bad = new EpisodeSettings { Frequency = double.NaN, Intensity = 9, MaxComplexity = 0, MinRecoverySeconds = -1 }.Sanitize();
        Assert.Equal(0.3, bad.Frequency);
        Assert.Equal(1.5, bad.Intensity);
        Assert.Equal(1, bad.MaxComplexity);
        Assert.Equal(2, bad.MinRecoverySeconds);
    }
}

public class EngineEpisodeSinkTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Fact]
    public void Episode_SpawnsThroughEngine_AndStopAllPlusEmergencyStopEndsIt()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        foreach (var e in s.Experience.Effects.Values) { e.Enabled = true; e.Values[ParamKeys.Frequency] = 0; } // only the episode spawns
        var engine = TestHelpers.Engine(_registry, s);
        var sink = new EngineEpisodeSink(engine, _registry);
        var sch = new EpisodeScheduler(new SeededRandom(1));
        var settings = new EpisodeSettings { Enabled = true, Frequency = 0 };

        Assert.False(sink.Ready);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        engine.Update(1 / 60.0, TestHelpers.OneDisplay);
        Assert.True(sink.Ready);

        Assert.True(sch.Trigger(EpisodeLibrary.TotalDesynchronization, engine.Now, TestHelpers.OneDisplay, sink));
        var seen = new HashSet<string>();
        for (var i = 0; i < 90; i++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            sch.Update(engine.Now, 1 / 60.0, settings, 50, 1, TestHelpers.OneDisplay, sink);
            foreach (var inst in engine.Instances) seen.Add(inst.Id);
        }
        Assert.Contains(RealityDesyncEffect.Id, seen);
        Assert.True(engine.InstanceCount <= sink.InstanceCap);

        engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        sch.EmergencyStop();
        for (var i = 0; i < 300; i++)
        {
            engine.Update(1 / 60.0, TestHelpers.OneDisplay);
            sch.Update(engine.Now, 1 / 60.0, settings, 50, 1, TestHelpers.OneDisplay, sink);
        }
        Assert.Equal(0, engine.InstanceCount);
        Assert.False(sink.Ready);
    }

    [Fact]
    public void Stabilize_CancelsEpisodeInstances()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        var engine = TestHelpers.Engine(_registry, s);
        var sink = new EngineEpisodeSink(engine, _registry);
        Assert.True(sink.Spawn(RealityDesyncEffect.Id, TestHelpers.Primary, 1, 1));
        sink.Stabilize();
        TestHelpers.Run(engine, 0.3);
        Assert.Equal(0, engine.InstanceCount);
    }

    [Fact]
    public void DisabledOrScreenWideBlocked_IsUnavailable()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Effects[RealityDesyncEffect.Id].Enabled = false;
        s.Global.Safety.AllowScreenWideEffects = false;
        var engine = TestHelpers.Engine(_registry, s);
        var sink = new EngineEpisodeSink(engine, _registry);
        Assert.False(sink.IsAvailable(RealityDesyncEffect.Id));
        Assert.False(sink.IsAvailable(ChromaticShockwaveEffect.Id)); // screen-wide
        Assert.False(sink.IsAvailable("no-such-effect"));             // not registered
        Assert.True(sink.IsAvailable(SignalDecayEffect.Id));
    }
}
