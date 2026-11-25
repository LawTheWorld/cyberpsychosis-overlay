using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Sandevistan;
using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Tests;

public class AutoSandevistanSchedulerTests
{
    private static SandevistanAutoSettings Auto(Action<SandevistanAutoSettings>? t = null)
    {
        var s = new SandevistanAutoSettings { Mode = SandevistanActivationMode.Hybrid, MinCooldownSeconds = 30, MaxCooldownSeconds = 60, Probability = 1, MaxPerSession = 0 };
        t?.Invoke(s);
        return s.Sanitize();
    }

    private static AutoSandevistanContext Ctx(double now, double intensity = 0.9, bool idle = true, bool episode = false, bool timeline = false,
                                              bool explicitSoon = false, bool budget = true, bool recovering = false)
        => new(now, intensity, idle, episode, timeline, explicitSoon, budget, recovering);

    private static List<double> Simulate(SandevistanAutoSettings s, double seconds, Func<double, AutoSandevistanContext>? ctx = null, int seed = 3)
    {
        var sch = new AutoSandevistanScheduler(new SeededRandom(seed));
        sch.Reset(0, s);
        var hits = new List<double>();
        for (var t = 0.0; t < seconds; t += 0.1)
            if (sch.Update(ctx?.Invoke(t) ?? Ctx(t), s)) { hits.Add(t); sch.NotifyEngaged(t, s); }
        return hits;
    }

    [Fact]
    public void ManualMode_NeverSchedules()
        => Assert.Empty(Simulate(Auto(s => s.Mode = SandevistanActivationMode.Manual), 3600));

    [Fact]
    public void Activations_RespectTheMinimumGap_AndAreNotContinuous()
    {
        var hits = Simulate(Auto(s => s.Frequency = SandevistanAutoFrequency.Frequent), 1800);
        Assert.True(hits.Count >= 10, $"only {hits.Count}");
        Assert.True(hits[0] >= 10, "a session never opens with a Sandevistan");
        for (var i = 1; i < hits.Count; i++) Assert.True(hits[i] - hits[i - 1] >= 30 - 1e-6, $"gap {hits[i] - hits[i - 1]}");
        Assert.True(hits.Count < 1800 / 30.0 + 1);
    }

    [Fact]
    public void Frequency_RareIsRarerThanFrequent()
    {
        var rare = Simulate(Auto(s => s.Frequency = SandevistanAutoFrequency.Rare), 7200).Count;
        var frequent = Simulate(Auto(s => s.Frequency = SandevistanAutoFrequency.Frequent), 7200).Count;
        Assert.True(rare < frequent, $"rare {rare} frequent {frequent}");
    }

    [Fact]
    public void LowestBand_NeverActivatesByDefault_HigherBandsMoreOften()
    {
        Assert.Empty(Simulate(Auto(), 3600, t => Ctx(t, intensity: 0.1)));
        var mid = Simulate(Auto(s => s.Probability = 0.5), 7200, t => Ctx(t, intensity: 0.3), seed: 9).Count;
        var high = Simulate(Auto(s => s.Probability = 0.5), 7200, t => Ctx(t, intensity: 0.95), seed: 9).Count;
        Assert.True(high > mid, $"high {high} mid {mid}");
    }

    [Fact]
    public void SessionLimit_IsHonoured()
        => Assert.Equal(3, Simulate(Auto(s => s.MaxPerSession = 3), 3600).Count);

    [Theory]
    [InlineData("busy")] [InlineData("episode")] [InlineData("timeline")] [InlineData("explicit")] [InlineData("budget")] [InlineData("recovery")]
    public void BlockingConditions_PreventActivation(string condition)
    {
        var s = Auto(x => { x.DuringEpisodes = false; x.DuringTimelines = false; });
        var hits = Simulate(s, 600, t => condition switch
        {
            "busy" => Ctx(t, idle: false),
            "episode" => Ctx(t, episode: true),
            "timeline" => Ctx(t, timeline: true),
            "explicit" => Ctx(t, explicitSoon: true),
            "budget" => Ctx(t, budget: false),
            _ => Ctx(t, recovering: true),
        });
        Assert.Empty(hits);
    }

    [Fact]
    public void ExternalEngagement_PushesTheNextAttemptAway()
    {
        var s = Auto();
        var sch = new AutoSandevistanScheduler(new SeededRandom(1));
        sch.Reset(0, s);
        sch.NotifyEngaged(100, s); // e.g. a manual or timeline activation
        Assert.True(sch.NextAttemptAt >= 130);
    }
}

public class AutoSandevistanEngineTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private sealed class PhaseLog : IAudioEventSink
    {
        public readonly List<(double T, SandevistanPhase P)> Phases = new();
        public Func<double> Now = () => 0;
        public void EffectStarted(string effectId, float pan, bool preview) { }
        public void EpisodeStarted(string episodeId, int complexity) { }
        public void EpisodeEnded() { }
        public void DirectorEventStarted(string name) { }
        public void Stabilized() { }
        public void SandevistanPhaseChanged(SandevistanPhase phase) => Phases.Add((Now(), phase));
        public void TimelineCue(string cueId) { }
        public int Engagements => Phases.Count(p => p.P == SandevistanPhase.Activating);
    }

    private (EffectEngine E, ManualClock Clock, PhaseLog Log, AppSettings S) Create(Action<AppSettings>? tweak = null)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        foreach (var e in s.Experience.Effects.Values) e.Enabled = false; // only the Sandevistan matters here
        s.Experience.Events.Enabled = false;
        s.Experience.Episodes.Enabled = false;
        var sv = s.Experience.Effects[SandevistanEffect.Id];
        sv.Enabled = true;
        sv.Values[ParamKeys.Duration] = 3;
        sv.Values[ParamKeys.Cooldown] = 2;
        s.Experience.Instability = new InstabilitySettings { Mode = InstabilityMode.Manual, Level = 90 };
        s.Experience.SandevistanAuto = new SandevistanAutoSettings
        {
            Mode = SandevistanActivationMode.Hybrid, MinCooldownSeconds = 10, MaxCooldownSeconds = 10, Probability = 1, DurationSeconds = 2, MaxPerSession = 0,
        };
        tweak?.Invoke(s);
        var engine = TestHelpers.Engine(_registry, s);
        var clock = new ManualClock();
        engine.AttachSandevistan(new SandevistanController(clock));
        var log = new PhaseLog { Now = () => engine.Now };
        engine.Audio = log;
        return (engine, clock, log, s);
    }

    private static void Run(EffectEngine e, ManualClock clock, double seconds)
        => TestHelpers.Run(e, seconds, perFrame: () => clock.Advance(1 / 60.0));

    [Fact]
    public void Hybrid_ActivatesAutomatically_ThroughTheSameLifecycle()
    {
        var (e, clock, log, _) = Create();
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(e, clock, 60);
        Assert.InRange(log.Engagements, 3, 7);
        Assert.Equal(SandevistanSource.Automatic, e.Stats.SandevistanSource);
        Assert.True(e.Stats.AutoSandevistanCount >= 3);
        // Every automatic engagement collapses and recharges like a manual one.
        Assert.Contains(log.Phases, p => p.P == SandevistanPhase.Deactivating);
        Assert.Contains(log.Phases, p => p.P == SandevistanPhase.Cooldown);
        var starts = log.Phases.Where(p => p.P == SandevistanPhase.Activating).Select(p => p.T).ToList();
        for (var i = 1; i < starts.Count; i++) Assert.True(starts[i] - starts[i - 1] >= 10 - 0.05);
    }

    [Fact]
    public void Manual_NeverActivatesAutomatically()
    {
        var (e, clock, log, _) = Create(s => s.Experience.SandevistanAuto.Mode = SandevistanActivationMode.Manual);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(e, clock, 60);
        Assert.Equal(0, log.Engagements);
    }

    [Fact]
    public void NoAutomaticActivation_WhilePausedOrStopped()
    {
        var (e, clock, log, _) = Create();
        Run(e, clock, 30); // no session
        Assert.Equal(0, log.Engagements);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        e.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        Run(e, clock, 60);
        Assert.Equal(0, log.Engagements);
    }

    [Fact]
    public void TimelineKeyframe_TakesPrecedenceOverAutomatic()
    {
        var (e, clock, log, _) = Create(s =>
        {
            var tl = IntensityTimeline.Example(); // Sandevistan event at 15 s
            tl.Enabled = true;
            s.Experience.Timeline = tl;
        });
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(e, clock, 14.5);
        Assert.Equal(0, log.Engagements); // the automatic attempt at 5 s stepped aside: an explicit activation was ahead
        Run(e, clock, 1.5);
        Assert.Equal(1, log.Engagements);
        Assert.Equal(SandevistanSource.Timeline, e.Stats.SandevistanSource);
    }

    [Fact]
    public void DisabledMode_BlocksTimelineActivations()
    {
        var (e, clock, log, _) = Create(s =>
        {
            var tl = IntensityTimeline.Example();
            tl.Enabled = true;
            s.Experience.Timeline = tl;
            s.Experience.SandevistanAuto.Mode = SandevistanActivationMode.Disabled;
        });
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(e, clock, 20);
        Assert.Equal(0, log.Engagements);
    }

    [Fact]
    public void LiveIntensity_IsInstabilityWithoutTimeline_AndTheTimelineCurveWithOne()
    {
        var (e, clock, _, _) = Create(s => s.Experience.SandevistanAuto.Mode = SandevistanActivationMode.Manual);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(e, clock, 2);
        Assert.InRange(e.LiveIntensity, 0.88, 0.92);
        var (t, clock2, _, _) = Create(s =>
        {
            s.Experience.SandevistanAuto.Mode = SandevistanActivationMode.Manual;
            s.Experience.Instability.Level = 10;
            var tl = IntensityTimeline.Example();
            tl.Enabled = true;
            s.Experience.Timeline = tl;
        });
        t.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Run(t, clock2, 0.5);
        Assert.True(t.LiveIntensity > 0.9, $"timeline intensity {t.LiveIntensity}");
        Assert.Equal(t.LiveIntensity, t.Stats.NeuralIntensity, 1);
    }
}
