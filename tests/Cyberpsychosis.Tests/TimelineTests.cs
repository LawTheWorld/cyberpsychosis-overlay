using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Episodes;
using Cyberpsychosis.Effects.Sandevistan;
using Cyberpsychosis.Effects.Timeline;

namespace Cyberpsychosis.Tests;

public class TimelineMathTests
{
    private static List<Keyframe> Keys(params (double T, double V, Interpolation I)[] k)
        => k.Select(x => new Keyframe { Time = x.T, Value = x.V, Interpolation = x.I }).ToList();

    [Fact]
    public void Example_100_70_100_HitsExactValuesAtKeyframes()
    {
        var k = Keys((0, 100, Interpolation.Linear), (5, 70, Interpolation.Linear), (10, 100, Interpolation.Linear));
        Assert.Equal(100, TimelineMath.Evaluate(k, 0));
        Assert.Equal(70, TimelineMath.Evaluate(k, 5));
        Assert.Equal(100, TimelineMath.Evaluate(k, 10));
        Assert.Equal(85, TimelineMath.Evaluate(k, 2.5)!.Value, 6);
        Assert.Equal(100, TimelineMath.Evaluate(k, 99)); // holds after the last keyframe
        Assert.Null(TimelineMath.Evaluate(new List<Keyframe>(), 1));
    }

    [Theory]
    [InlineData(Interpolation.Instant, 0.0)]
    [InlineData(Interpolation.Linear, 0.5)]
    [InlineData(Interpolation.Smooth, 0.5)]
    [InlineData(Interpolation.Stepped, 2.0 / 3)]
    public void Ease_AtMidpoint(Interpolation mode, double expected) => Assert.Equal(expected, TimelineMath.Ease(mode, 0.5), 6);

    [Fact]
    public void Exponential_StartsSlowEndsAtTarget()
    {
        Assert.True(TimelineMath.Ease(Interpolation.Exponential, 0.5) < 0.05);
        Assert.Equal(1, TimelineMath.Ease(Interpolation.Exponential, 1), 6);
        Assert.Equal(0, TimelineMath.Ease(Interpolation.Exponential, 0), 6);
    }

    [Fact]
    public void Instant_HoldsThenJumps()
    {
        var k = Keys((0, 20, Interpolation.Instant), (4, 90, Interpolation.Linear));
        Assert.Equal(20, TimelineMath.Evaluate(k, 3.999));
        Assert.Equal(90, TimelineMath.Evaluate(k, 4));
    }

    [Fact]
    public void Glitch_IsDeterministic_BoundedAndConverges()
    {
        var k = Keys((0, 30, Interpolation.Glitch), (2, 80, Interpolation.Linear));
        var distinct = new HashSet<double>();
        for (var t = 0.0; t <= 2; t += 0.01)
        {
            var v = TimelineMath.Evaluate(k, t)!.Value;
            Assert.InRange(v, 0, 100);
            Assert.Equal(v, TimelineMath.Evaluate(k, t)!.Value); // deterministic
            distinct.Add(Math.Round(v, 2));
        }
        Assert.True(distinct.Count > 10);
        Assert.Equal(80, TimelineMath.Evaluate(k, 1.99)!.Value, 0);
    }

    [Fact]
    public void CoincidentKeyframes_LaterWins_Deterministically()
    {
        var tl = new IntensityTimeline { DurationSeconds = 10 };
        var tr = tl.GetOrAddTrack(TrackKind.MasterIntensity);
        TimelineEditing.AddKeyframe(tl, tr, 5, 10);
        TimelineEditing.AddKeyframe(tl, tr, 5, 90);
        TimelineEditing.AddKeyframe(tl, tr, 0, 50);
        Assert.Equal(new[] { 50.0, 10, 90 }, tr.Keyframes.Select(x => x.Value));
        Assert.Equal(90, TimelineMath.Evaluate(tr.Keyframes, 5));
    }

    [Fact]
    public void Editing_CopyPasteDuplicateDeleteAndDuration()
    {
        var tl = new IntensityTimeline { DurationSeconds = 30 };
        var tr = tl.GetOrAddTrack(TrackKind.MasterIntensity);
        var a = TimelineEditing.AddKeyframe(tl, tr, 2, 40);
        var b = TimelineEditing.AddKeyframe(tl, tr, 4, 80);
        var clip = TimelineEditing.Copy([b, a]);
        Assert.Equal(new[] { 0.0, 2 }, clip.Select(k => k.Time));
        var pasted = TimelineEditing.Paste(tl, tr, clip, 10);
        Assert.Equal(new[] { 10.0, 12 }, pasted.Select(k => k.Time));
        var dup = TimelineEditing.DuplicateSection(tl, tr, [a, b], gap: 1);
        Assert.Equal(new[] { 5.0, 7 }, dup.Select(k => k.Time));
        Assert.Equal(6, tr.Keyframes.Count);
        Assert.True(tr.Keyframes.Zip(tr.Keyframes.Skip(1)).All(p => p.First.Time <= p.Second.Time));
        TimelineEditing.Paste(tl, tr, clip, 29); // second key would land at 31 > duration → dropped
        Assert.Equal(7, tr.Keyframes.Count);
        TimelineEditing.Delete(tr, pasted);
        Assert.Equal(5, tr.Keyframes.Count);
        TimelineEditing.SetDuration(tl, 6);
        Assert.All(tr.Keyframes, k => Assert.True(k.Time <= 6)); // clamped, not deleted
        Assert.Equal(5, tr.Keyframes.Count);
        TimelineEditing.Move(tl, tr, a, 99, 150);
        Assert.Equal((6.0, 100.0), (a.Time, a.Value));
    }

    [Fact]
    public void Sanitize_RepairsCorruptData()
    {
        var tl = new IntensityTimeline
        {
            DurationSeconds = double.NaN, Speed = 50,
            Tracks =
            [
                new TimelineTrack { Kind = TrackKind.MasterIntensity, Keyframes = [new Keyframe { Time = 999, Value = -5 }, new Keyframe { Time = 1, Value = double.PositiveInfinity }] },
                new TimelineTrack { Kind = TrackKind.MasterIntensity }, // duplicate master
                new TimelineTrack { Kind = (TrackKind)77 },
                null!,
            ],
        }.Sanitize();
        Assert.Equal(35, tl.DurationSeconds);
        Assert.Equal(4, tl.Speed);
        Assert.Single(tl.Tracks);
        Assert.Equal(new[] { 1.0, 35 }, tl.Tracks[0].Keyframes.Select(k => k.Time));
        Assert.All(tl.Tracks[0].Keyframes, k => Assert.InRange(k.Value, 0, 100));
    }

    [Fact]
    public void Timeline_RoundTripsThroughSettingsJson()
    {
        var s = new AppSettings { Experience = { Timeline = IntensityTimeline.Example() } };
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s)).Experience.Timeline;
        Assert.True(back.Enabled);
        Assert.Equal(5, back.Master!.Keyframes.Count);
        Assert.Equal(Interpolation.Exponential, back.Master.Keyframes[3].Interpolation);
        Assert.Equal("terminal-psychosis", back.Tracks.Single(t => t.Kind == TrackKind.Episode).Events[0].Target);
        var old = SettingsStore.Deserialize("""{"schemaVersion":2,"experience":{"masterIntensity":0.4}}""");
        Assert.False(old.Experience.Timeline.Enabled);
    }
}

public class TimelinePlayerTests
{
    private sealed class Recorder : ITimelineSink
    {
        public readonly List<string> Log = new();
        public void Sandevistan(double d) => Log.Add("S");
        public void Episode(string id) => Log.Add("E:" + id);
        public void Recovery(double d) => Log.Add("R");
        public void AudioCue(string id) => Log.Add("A:" + id);
    }

    private static IntensityTimeline WithEvents(bool loop)
    {
        var tl = new IntensityTimeline { DurationSeconds = 10, Loop = loop };
        tl.GetOrAddTrack(TrackKind.AudioCue).Events.AddRange([new TimelineEvent { Time = 0, Target = "zero" }, new TimelineEvent { Time = 5, Target = "five" }, new TimelineEvent { Time = 10, Target = "end" }]);
        return tl;
    }

    private static void Run(TimelinePlayer p, IntensityTimeline tl, ITimelineSink s, double seconds, double step = 1 / 60.0)
    {
        for (var t = 0.0; t < seconds - 1e-9; t += step) p.Advance(step, tl, s);
    }

    [Fact]
    public void EventsFireOncePerPass_IncludingStartAndEnd_AcrossLoops()
    {
        var tl = WithEvents(loop: true);
        var p = new TimelinePlayer();
        var r = new Recorder();
        p.Play();
        Run(p, tl, r, 25);
        Assert.Equal(new[] { "A:zero", "A:five", "A:end", "A:zero", "A:five", "A:end", "A:zero", "A:five" }, r.Log);
        Assert.Equal(2, p.Loops);
        Assert.InRange(p.Time, 4.9, 5.1);
    }

    [Fact]
    public void PlayOnce_StopsAtEnd()
    {
        var tl = WithEvents(loop: false);
        var p = new TimelinePlayer();
        var r = new Recorder();
        p.Play();
        Run(p, tl, r, 15);
        Assert.Equal(TimelineState.Stopped, p.State);
        Assert.Equal(new[] { "A:zero", "A:five", "A:end" }, r.Log);
    }

    [Fact]
    public void PauseFreezes_SeekDoesNotFireSkippedEvents_SpeedScales()
    {
        var tl = WithEvents(loop: true);
        var p = new TimelinePlayer();
        var r = new Recorder();
        p.Play();
        Run(p, tl, r, 1);
        p.Pause();
        Run(p, tl, r, 10);
        Assert.InRange(p.Time, 0.98, 1.02);
        p.Seek(7, tl.DurationSeconds);
        p.Play();
        Run(p, tl, r, 1);
        Assert.Equal(new[] { "A:zero" }, r.Log); // "five" was jumped over, not fired
        tl.Speed = 2;
        Run(p, tl, r, 1);
        Assert.InRange(p.Time, 9.9, 10.1);
    }

    [Fact]
    public void LargeDtIsClamped_AndShorterDurationWhilePlayingIsSafe()
    {
        var tl = WithEvents(loop: true);
        var p = new TimelinePlayer();
        var r = new Recorder();
        p.Play();
        p.Advance(100, tl, r); // clamped to 0.25 s
        Assert.InRange(p.Time, 0.24, 0.26);
        p.Seek(9, 10);
        tl.DurationSeconds = 3;
        p.Advance(0.1, tl, r);
        Assert.InRange(p.Time, 0, 3);
    }
}

/// <summary>Timeline → engine: master curve, mapping, events, emergency stop.</summary>
public class TimelineEngineTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private EffectEngine Engine(IntensityTimeline tl, Action<AppSettings>? tweak = null)
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 0.5;
        s.Experience.Timeline = tl.Sanitize();
        tweak?.Invoke(s);
        return TestHelpers.Engine(_registry, s);
    }

    private static IntensityTimeline Master(params (double T, double V)[] keys)
    {
        var tl = new IntensityTimeline { Enabled = true, DurationSeconds = 30, Loop = true };
        var m = tl.GetOrAddTrack(TrackKind.MasterIntensity);
        foreach (var (t, v) in keys) m.Keyframes.Add(new Keyframe { Time = t, Value = v, Interpolation = Interpolation.Linear });
        return tl;
    }

    [Fact]
    public void MasterCurve_ReplacesProfileMaster_100_70_100()
    {
        var e = Engine(Master((0, 100), (5, 70), (10, 100)));
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 0.05);
        Assert.Equal(MasterSource.Timeline, e.Stats.MasterSource);
        Assert.InRange(e.EffectiveMaster, 0.99, 1.0);
        TestHelpers.Run(e, 4.95);
        Assert.InRange(e.EffectiveMaster, 0.69, 0.71);
        TestHelpers.Run(e, 5);
        Assert.InRange(e.EffectiveMaster, 0.99, 1.0);
        var cfg = e.Config.Effects["rgb-desync"];
        Assert.Equal(cfg.ConfiguredStrength * e.EffectiveMaster, e.EffectiveStrengthOf(cfg), 6);
    }

    [Fact]
    public void LowIntensity_MeansFewerSpawns_NotJustWeaker()
    {
        long Spawns(double level)
        {
            var e = Engine(Master((0, level)), s => { s.Experience.Instability.Level = 80; s.Experience.Episodes.Enabled = false; s.Experience.Events.Enabled = false; });
            e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
            TestHelpers.Run(e, 60);
            return e.Stats.TotalSpawns;
        }
        var high = Spawns(100);
        var low = Spawns(20);
        Assert.True(low < high * 0.6, $"low {low} vs high {high}");
    }

    [Fact]
    public void ManualOverride_KeepsProfileMaster()
    {
        var e = Engine(Master((0, 100)));
        e.ManualMasterOverride = true;
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 0.2);
        Assert.Equal(MasterSource.ManualOverride, e.Stats.MasterSource);
        Assert.Equal(0.5, e.EffectiveMaster, 6);
    }

    [Fact]
    public void Disabled_Or_Stopped_Timeline_UsesProfile()
    {
        var tl = Master((0, 100));
        tl.Enabled = false;
        var e = Engine(tl);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 0.2);
        Assert.Equal(MasterSource.Profile, e.Stats.MasterSource);
        e.Enqueue(new EngineCommand(EngineCommandKind.TimelinePlay));
        TestHelpers.Run(e, 0.2);
        Assert.Equal(MasterSource.Timeline, e.Stats.MasterSource);
        e.Enqueue(new EngineCommand(EngineCommandKind.TimelineStop));
        TestHelpers.Run(e, 0.1);
        Assert.Equal(0.5, e.EffectiveMaster, 6);
    }

    [Fact]
    public void EffectTrack_SilencesOneEffect()
    {
        var tl = Master((0, 100));
        tl.GetOrAddTrack(TrackKind.EffectStrength, "rgb-desync").Keyframes.Add(new Keyframe { Time = 0, Value = 0 });
        var e = Engine(tl);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 0.1);
        Assert.Equal(0, e.EffectiveStrengthOf(e.Config.Effects["rgb-desync"]));
        Assert.True(e.EffectiveStrengthOf(e.Config.Effects["data-tearing"]) > 0.3);
    }

    [Fact]
    public void PauseFreezesTimeline_EmergencyStopResetsIt()
    {
        var e = Engine(Master((0, 100), (30, 0)));
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 2);
        e.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        TestHelpers.Run(e, 5);
        Assert.InRange(e.Timeline.Time, 1.9, 2.1);
        e.Enqueue(new EngineCommand(EngineCommandKind.Resume));
        TestHelpers.Run(e, 1);
        Assert.InRange(e.Timeline.Time, 2.9, 3.1);
        e.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        TestHelpers.Run(e, 0.1);
        Assert.Equal(TimelineState.Stopped, e.Timeline.State);
        Assert.Equal(0, e.Timeline.Time);
        Assert.Empty(e.Instances);
    }

    [Fact]
    public void SandevistanEvent_Engages_AndDurationReleases()
    {
        var tl = Master((0, 100));
        tl.GetOrAddTrack(TrackKind.Sandevistan).Events.Add(new TimelineEvent { Time = 1, Duration = 2 });
        var e = Engine(tl, s => s.Experience.Effects["sandevistan"].Enabled = true);
        var c = new SandevistanController();
        e.AttachSandevistan(c);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 1.5);
        Assert.True(c.Snapshot.IsEngaged);
        Assert.Equal("SANDEVISTAN ENGAGED", e.Stats.LastTimelineEvent);
        TestHelpers.Run(e, 3);
        Assert.NotEqual(SandevistanPhase.Active, c.Snapshot.Phase);
    }

    [Fact]
    public void EpisodeEvent_Triggers_AndConflictsAreSkipped()
    {
        var tl = Master((0, 100));
        tl.GetOrAddTrack(TrackKind.Episode).Events.AddRange([
            new TimelineEvent { Time = 1, Target = EpisodeLibrary.TerminalPsychosis },
            new TimelineEvent { Time = 1.5, Target = EpisodeLibrary.ChromeOverload }]);
        var e = Engine(tl, s => { s.Experience.Events.Enabled = false; s.Experience.Episodes.Enabled = true; });
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 1.2);
        var first = e.Episodes.Active?.Name;
        Assert.NotNull(first);
        TestHelpers.Run(e, 0.5);
        Assert.Equal(first, e.Episodes.Active?.Name); // second one skipped, not stacked
        Assert.Contains("SKIPPED", e.Stats.LastTimelineEvent);
    }

    [Fact]
    public void RecoveryEvent_StabilisesAndHoldsCalm()
    {
        var tl = Master((0, 100));
        tl.GetOrAddTrack(TrackKind.Recovery).Events.Add(new TimelineEvent { Time = 5, Duration = 6 });
        var e = Engine(tl, s => { s.Experience.Instability.Level = 100; s.Experience.MasterFrequency = 2; s.Experience.GlobalCooldownSeconds = 0; });
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 5.1);
        Assert.True(e.Stats.Recovering);
        var spawns = e.Stats.TotalSpawns;
        TestHelpers.Run(e, 5);
        Assert.Equal(spawns, e.Stats.TotalSpawns);
        Assert.All(e.Instances, i => Assert.True(i.Cancelled || i.IsPreview));
        TestHelpers.Run(e, 2);
        Assert.False(e.Stats.Recovering);
    }

    [Fact]
    public void AudioCueEvent_IsRaised()
    {
        var tl = Master((0, 100));
        tl.GetOrAddTrack(TrackKind.AudioCue).Events.Add(new TimelineEvent { Time = 0.5, Target = "glitch-burst" });
        var e = Engine(tl);
        var cues = new List<string>();
        e.AudioCue += cues.Add;
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 1);
        Assert.Equal(new[] { "glitch-burst" }, cues);
    }

    [Fact]
    public void MissingEffectIds_AreIgnored()
    {
        var tl = Master((0, 100));
        tl.GetOrAddTrack(TrackKind.EffectStrength, "no-such-effect").Keyframes.Add(new Keyframe { Time = 0, Value = 0 });
        tl.GetOrAddTrack(TrackKind.Episode).Events.Add(new TimelineEvent { Time = 0.2, Target = "no-such-episode" });
        var e = Engine(tl);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 1);
        Assert.Null(e.Episodes.Active);
    }

    [Fact]
    public void TimelinePlayback_IsAllocationFree()
    {
        var tl = IntensityTimeline.Example();
        tl.GetOrAddTrack(TrackKind.EffectStrength, "rgb-desync").Keyframes.Add(new Keyframe { Time = 0, Value = 50 });
        long Measure(IntensityTimeline t)
        {
            var e = Engine(t, s => { s.Experience.Effects.Values.ToList().ForEach(x => x.Enabled = false); s.Experience.Events.Enabled = false; s.Experience.Episodes.Enabled = false; });
            e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
            TestHelpers.Run(e, 1);
            return TestHelpers.MinAllocated(() => TestHelpers.Run(e, 2));
        }
        var without = Measure(new IntensityTimeline());
        var with = Measure(tl);
        // The timeline adds no per-frame allocations (stats snapshots are throttled the same way as session time).
        Assert.True(with <= without + 512, $"with timeline {with} B, without {without} B");
    }
}
