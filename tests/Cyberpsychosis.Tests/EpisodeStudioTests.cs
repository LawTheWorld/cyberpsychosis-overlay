using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Episodes;

namespace Cyberpsychosis.Tests;

/// <summary>M7: custom (user-authored) audiovisual episodes and timeline effect cues.</summary>
public class EpisodeStudioTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private sealed class Sink : IEpisodeSink
    {
        public bool Ready => true;
        public double Now;
        public readonly List<(double T, string Id, double Scale, double Duration)> Spawns = new();
        public readonly List<(double T, string What)> Actions = new();
        public int Stabilizes;
        public bool IsAvailable(string id) => true;
        public bool Spawn(string id, DisplaySurface s, double scale, double duration) { Spawns.Add((Now, id, scale, duration)); return true; }
        public void Stabilize() { Stabilizes++; Actions.Add((Now, "stabilize")); }
        public void Sandevistan(double d) => Actions.Add((Now, "sandevistan:" + d));
        public void AudioCue(string id) => Actions.Add((Now, "audio:" + id));
    }

    private static void Run(EpisodeScheduler sch, Sink sink, double from, double seconds)
    {
        // Enabled (a running episode is cancelled when episodes are disabled) but frequency 0: no random starts.
        var settings = new EpisodeSettings { Enabled = true, Frequency = 0, Intensity = 1 };
        const double dt = 1 / 60.0;
        for (var i = 0; i < (int)Math.Ceiling(seconds / dt); i++)
        {
            sink.Now = from + i * dt;
            sch.Update(sink.Now, dt, settings, 50, 1, TestHelpers.OneDisplay, sink);
        }
    }

    private static CustomEpisode Simple(Action<IntensityTimeline> build, double length = 10)
    {
        var e = new CustomEpisode { Id = "custom-test", Name = "Test", Timeline = new IntensityTimeline { DurationSeconds = length } };
        build(e.Timeline);
        return e.Sanitize();
    }

    [Fact]
    public void Compile_MapsEveryTrackKind()
    {
        var def = CustomEpisodeCompiler.Compile(CustomEpisode.Starter("Starter"));
        Assert.Equal("STARTER", def.Name);
        Assert.Equal(10, def.Length);
        Assert.Equal(5, def.Cues.Count);
        Assert.Contains(def.Cues, c => c.EffectIds.SequenceEqual(new[] { "reality-shatter", "frame-collapse" }));
        Assert.NotNull(def.Extras);
        Assert.Equal(5, def.Extras!.Intensity.Count);
        Assert.Contains(def.Extras.Actions, a => a.Kind == EpisodeActionKind.Sandevistan && a.Duration == 1.5);
        Assert.Contains(def.Extras.Actions, a => a.Kind == EpisodeActionKind.AudioCue && a.Target == "breakdown");
        Assert.Contains(def.Extras.Actions, a => a.Kind == EpisodeActionKind.Recovery);
    }

    [Fact]
    public void IntensityKeyframes_ScaleCueStrength_100_70_100_40_100()
    {
        var ep = Simple(tl =>
        {
            tl.GetOrAddTrack(TrackKind.MasterIntensity).Keyframes.AddRange([
                new Keyframe { Time = 0, Value = 100, Interpolation = Interpolation.Linear },
                new Keyframe { Time = 2, Value = 70, Interpolation = Interpolation.Linear },
                new Keyframe { Time = 4, Value = 100, Interpolation = Interpolation.Linear },
                new Keyframe { Time = 6, Value = 40, Interpolation = Interpolation.Linear },
                new Keyframe { Time = 8, Value = 100, Interpolation = Interpolation.Linear },
            ]);
            var cue = tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing");
            foreach (var t in new[] { 0.0, 2, 4, 6, 8 }) cue.Events.Add(new TimelineEvent { Time = t, Jitter = 0 });
        });
        var lib = CustomEpisodeCompiler.Library([ep]);
        var sch = new EpisodeScheduler(new SeededRandom(3), lib);
        var sink = new Sink();
        Assert.True(sch.Trigger(ep.Id, 0, TestHelpers.OneDisplay, sink));
        Run(sch, sink, 0, 9);
        Assert.Equal(5, sink.Spawns.Count);
        // Each cue's strength varies ±15 % per run around the keyframe value.
        var expected = new[] { 1.0, 0.7, 1.0, 0.4, 1.0 };
        for (var i = 0; i < 5; i++) Assert.InRange(sink.Spawns[i].Scale, expected[i] * 0.84, expected[i] * 1.16);
        Assert.True(sink.Spawns[3].Scale < sink.Spawns[2].Scale * 0.6, "40 % keyframe must be clearly weaker");
    }

    [Fact]
    public void EffectAutomation_ScalesOnlyThatEffect()
    {
        var ep = Simple(tl =>
        {
            tl.GetOrAddTrack(TrackKind.EffectStrength, "data-tearing").Keyframes.Add(new Keyframe { Time = 0, Value = 0 });
            tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing").Events.Add(new TimelineEvent { Time = 1 });
            tl.GetOrAddTrack(TrackKind.EffectCue, "rgb-desync").Events.Add(new TimelineEvent { Time = 1 });
        });
        var sch = new EpisodeScheduler(new SeededRandom(1), CustomEpisodeCompiler.Library([ep]));
        var sink = new Sink();
        sch.Trigger(ep.Id, 0, TestHelpers.OneDisplay, sink);
        Run(sch, sink, 0, 3);
        Assert.DoesNotContain(sink.Spawns, s => s.Id == "data-tearing"); // automated to 0 %
        Assert.Contains(sink.Spawns, s => s.Id == "rgb-desync");
    }

    [Fact]
    public void Actions_FireAtTheirTimes_AndRecoveryHoldSkipsCues()
    {
        var ep = Simple(tl =>
        {
            tl.GetOrAddTrack(TrackKind.Sandevistan).Events.Add(new TimelineEvent { Time = 1, Duration = 2 });
            tl.GetOrAddTrack(TrackKind.AudioCue).Events.Add(new TimelineEvent { Time = 1.5, Target = "glitch-burst" });
            tl.GetOrAddTrack(TrackKind.Recovery).Events.Add(new TimelineEvent { Time = 3, Duration = 2 });
            var cue = tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing");
            cue.Events.Add(new TimelineEvent { Time = 4 });   // inside the hold → skipped
            cue.Events.Add(new TimelineEvent { Time = 5.5 }); // after the hold → fires
        });
        var sch = new EpisodeScheduler(new SeededRandom(1), CustomEpisodeCompiler.Library([ep]));
        var sink = new Sink();
        sch.Trigger(ep.Id, 0, TestHelpers.OneDisplay, sink);
        Run(sch, sink, 0, 7);
        Assert.Contains(sink.Actions, a => a.What == "sandevistan:2" && Math.Abs(a.T - 1) < 0.05);
        Assert.Contains(sink.Actions, a => a.What == "audio:glitch-burst" && Math.Abs(a.T - 1.5) < 0.05);
        Assert.Contains(sink.Actions, a => a.What == "stabilize" && Math.Abs(a.T - 3) < 0.05);
        Assert.Single(sink.Spawns);
        Assert.InRange(sink.Spawns[0].T, 5.45, 5.6);
    }

    [Fact]
    public void DenseEffectTrack_NeverPushesOutActions()
    {
        var ep = Simple(tl =>
        {
            var cue = tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing");
            for (var i = 0; i < 40; i++) cue.Events.Add(new TimelineEvent { Time = 0.1 * i, Count = 6 }); // far beyond the plan size
            tl.GetOrAddTrack(TrackKind.Sandevistan).Events.Add(new TimelineEvent { Time = 2, Duration = 1 });
            tl.GetOrAddTrack(TrackKind.AudioCue).Events.Add(new TimelineEvent { Time = 3, Target = "breakdown" });
        });
        var sch = new EpisodeScheduler(new SeededRandom(1), CustomEpisodeCompiler.Library([ep]));
        var sink = new Sink();
        sch.Trigger(ep.Id, 0, TestHelpers.OneDisplay, sink);
        Run(sch, sink, 0, 6);
        Assert.Contains(sink.Actions, a => a.What == "sandevistan:1");
        Assert.Contains(sink.Actions, a => a.What == "audio:breakdown");
        Assert.InRange(sink.Spawns.Count, 1, EpisodeScheduler.MaxPlannedCues - 2);
    }

    [Fact]
    public void CuelessCustomEpisode_CanBeScheduledRandomly()
    {
        var ep = Simple(tl => tl.GetOrAddTrack(TrackKind.Sandevistan).Events.Add(new TimelineEvent { Time = 0.5 }), length: 2);
        var lib = CustomEpisodeCompiler.Library([ep]).Where(d => d.Id == ep.Id).ToList();
        var sch = new EpisodeScheduler(new SeededRandom(5), lib);
        var sink = new Sink();
        var settings = new EpisodeSettings { Enabled = true, Frequency = 3, Intensity = 1, MaxComplexity = 4, MinRecoverySeconds = 2 };
        for (var i = 0; i < 60 * 120 && sch.EpisodesStarted == 0; i++) sch.Update(i / 60.0, 1 / 60.0, settings, 100, 2, TestHelpers.OneDisplay, sink);
        Assert.True(sch.EpisodesStarted > 0);
    }

    [Fact]
    public void LibrarySwap_DuringEpisode_DoesNotDuplicateCues()
    {
        var ep = Simple(tl =>
        {
            var cue = tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing");
            cue.Events.Add(new TimelineEvent { Time = 1 });
            cue.Events.Add(new TimelineEvent { Time = 3 });
        }, length: 5);
        var sch = new EpisodeScheduler(new SeededRandom(1), CustomEpisodeCompiler.Library([ep]));
        var sink = new Sink();
        sch.Trigger(ep.Id, 0, TestHelpers.OneDisplay, sink);
        Run(sch, sink, 0, 2);
        sch.SetLibrary(CustomEpisodeCompiler.Library([ep])); // user edits while it plays
        Run(sch, sink, 2, 4);
        Assert.Equal(2, sink.Spawns.Count);
        Assert.Null(sch.Active);
    }

    [Fact]
    public void UnscheduledEpisode_IsNeverPickedRandomly_ButCanBeTriggered()
    {
        var ep = CustomEpisode.Starter();
        ep.Scheduled = false;
        var lib = CustomEpisodeCompiler.Library([ep]);
        Assert.Equal(0, lib.Single(d => d.Id == ep.Id).Weight);
        var sch = new EpisodeScheduler(new SeededRandom(5), lib.Where(d => d.Id == ep.Id).ToList());
        var sink = new Sink();
        var settings = new EpisodeSettings { Enabled = true, Frequency = 3, Intensity = 1, MaxComplexity = 4 };
        for (var i = 0; i < 60 * 60; i++) sch.Update(i / 60.0, 1 / 60.0, settings, 100, 2, TestHelpers.OneDisplay, sink);
        Assert.Equal(0, sch.EpisodesStarted);
        Assert.True(sch.Trigger(ep.Id, 100, TestHelpers.OneDisplay, sink));
    }

    [Fact]
    public void Settings_RoundTrip_AndSanitize()
    {
        var s = new AppSettings();
        s.CustomEpisodes.Add(CustomEpisode.Starter("Alpha"));
        s.CustomEpisodes.Add(new CustomEpisode { Id = s.CustomEpisodes[0].Id, Name = "", Complexity = 9, Weight = double.NaN });
        s.CustomEpisodes[1].Timeline.DurationSeconds = 5000;
        var json = SettingsStore.Serialize(s);
        var back = SettingsStore.Deserialize(json);
        Assert.Equal(2, back.CustomEpisodes.Count);
        Assert.NotEqual(back.CustomEpisodes[0].Id, back.CustomEpisodes[1].Id); // ids made unique
        Assert.Equal("UNTITLED EPISODE", back.CustomEpisodes[1].Name);
        Assert.Equal(4, back.CustomEpisodes[1].Complexity);
        Assert.Equal(1, back.CustomEpisodes[1].Weight);
        Assert.Equal(CustomEpisode.MaxLength, back.CustomEpisodes[1].Length);
        var a = back.CustomEpisodes[0].Timeline.Tracks.Single(t => t.Kind == TrackKind.EffectCue && t.EffectId == "reality-shatter").Events[0];
        Assert.Equal("reality-shatter|frame-collapse", a.Target);
    }

    [Fact]
    public void OldSettingsJson_WithoutCustomEpisodes_Loads()
    {
        var back = SettingsStore.Deserialize("{\"schemaVersion\":2,\"activeProfile\":\"LOW\"}");
        Assert.Empty(back.CustomEpisodes);
    }

    [Fact]
    public void Engine_RunsCustomEpisode_EndToEnd()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        foreach (var e in s.Experience.Effects.Values) e.Enabled = true;
        var ep = Simple(tl => tl.GetOrAddTrack(TrackKind.EffectCue, "data-tearing").Events.Add(new TimelineEvent { Time = 0.5, Count = 2 }), length: 3);
        s.CustomEpisodes.Add(ep);
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(engine, 0.1);
        var before = engine.Stats.TotalSpawns;
        engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, ep.Id));
        TestHelpers.Run(engine, 1.0);
        Assert.True(engine.SessionActive, "session");
        Assert.Contains(engine.Episodes.Library, d => d.Id == ep.Id);
        Assert.True(engine.Episodes.EpisodesStarted > 0, $"started {engine.Episodes.EpisodesStarted} director {engine.Director.ActiveEvent?.Name}");
        Assert.Equal("TEST", engine.Episodes.Active?.Name);
        Assert.True(engine.Instances.Count(i => i.Id == "data-tearing" && i.IsEventStage) >= 1);
        TestHelpers.Run(engine, 3);
        Assert.Null(engine.Episodes.Active);
        Assert.True(engine.Stats.TotalSpawns > before);
    }

    [Fact]
    public void ProfileTimeline_EffectCue_SpawnsAtExactTime()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.MasterIntensity = 1;
        s.Experience.MasterFrequency = 0; // nothing scheduled randomly
        s.Experience.Events.Enabled = false;
        s.Experience.Effects["reality-shatter"].Enabled = true;
        var tl = s.Experience.Timeline = new IntensityTimeline { Enabled = true, DurationSeconds = 10, Loop = false };
        tl.GetOrAddTrack(TrackKind.EffectCue, "reality-shatter").Events.Add(new TimelineEvent { Time = 2 });
        var engine = TestHelpers.Engine(_registry, s);
        engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        engine.Enqueue(new EngineCommand(EngineCommandKind.TimelinePlay));
        TestHelpers.Run(engine, 1.9);
        Assert.DoesNotContain(engine.Instances, i => i.Id == "reality-shatter");
        TestHelpers.Run(engine, 0.2);
        Assert.Contains(engine.Instances, i => i.Id == "reality-shatter");
    }

    [Fact]
    public void Sanitize_EffectCueFields_AndPerEffectLanes()
    {
        var tl = new IntensityTimeline { DurationSeconds = 10 };
        tl.Tracks.Add(new TimelineTrack { Kind = TrackKind.EffectCue, EffectId = "a", Events = [new TimelineEvent { Time = 1, Strength = 9, Count = 40, Chance = -1, Jitter = 7 }] });
        tl.Tracks.Add(new TimelineTrack { Kind = TrackKind.EffectCue, EffectId = "b" });
        tl.Tracks.Add(new TimelineTrack { Kind = TrackKind.EffectCue, EffectId = "a" }); // duplicate lane dropped
        tl.Sanitize();
        Assert.Equal(2, tl.Tracks.Count);
        var e = tl.Tracks[0].Events[0];
        Assert.Equal((1.5, 6, 0.0, 2.0), (e.Strength, e.Count, e.Chance, e.Jitter));
    }
}
