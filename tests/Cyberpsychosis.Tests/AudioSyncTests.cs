using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Episodes;
using Cyberpsychosis.Effects.Sandevistan;

namespace Cyberpsychosis.Tests;

/// <summary>The engine reports audio moments on the render thread exactly when they happen.</summary>
public class AudioSyncTests
{
    private sealed class Recorder : IAudioEventSink
    {
        public readonly List<string> Log = new();
        public void EffectStarted(string effectId, float pan, bool preview) { Log.Add($"effect:{effectId}:{(preview ? "preview" : "live")}"); Assert.InRange(pan, -1, 1); }
        public void EpisodeStarted(string episodeId, int complexity) => Log.Add("episode-start:" + episodeId);
        public void EpisodeEnded() => Log.Add("episode-end");
        public void DirectorEventStarted(string name) => Log.Add("event:" + name);
        public void Stabilized() => Log.Add("stabilized");
        public void SandevistanPhaseChanged(SandevistanPhase phase) => Log.Add("sv:" + phase);
        public void TimelineCue(string cueId) => Log.Add("cue:" + cueId);
    }

    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    [Fact]
    public void Spawns_Previews_AndEpisodes_AreReported()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Events.Enabled = false;
        s.Experience.Episodes.Enabled = true;
        var e = TestHelpers.Engine(_registry, s);
        var r = new Recorder();
        e.Audio = r;
        e.Enqueue(new EngineCommand(EngineCommandKind.Preview, "data-tearing", TestHelpers.Primary.DeviceName));
        TestHelpers.Run(e, 0.1);
        Assert.Contains("effect:data-tearing:preview", r.Log);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 0.2);
        e.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, EpisodeLibrary.TotalDesynchronization));
        TestHelpers.Run(e, 30);
        Assert.Contains("episode-start:" + EpisodeLibrary.TotalDesynchronization, r.Log);
        Assert.Contains(r.Log, x => x.StartsWith("effect:") && x.EndsWith(":live"));
        Assert.Contains("episode-end", r.Log);
        Assert.True(r.Log.IndexOf("episode-start:" + EpisodeLibrary.TotalDesynchronization) < r.Log.IndexOf("episode-end"));
    }

    [Fact]
    public void DirectorEvent_AndStabilisation_AreReported()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Episodes.Enabled = false;
        var e = TestHelpers.Engine(_registry, s);
        var r = new Recorder();
        e.Audio = r;
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 0.1);
        e.Enqueue(new EngineCommand(EngineCommandKind.TriggerEvent, AnomalyDirector.Templates[0].Id));
        TestHelpers.Run(e, 15);
        Assert.Contains("event:" + AnomalyDirector.Templates[0].Name, r.Log);
        Assert.Contains("stabilized", r.Log);
    }

    [Fact]
    public void SandevistanPhases_AndTimelineCues_AreReported()
    {
        var s = TestHelpers.DefaultSettings(_registry);
        s.Experience.Effects["sandevistan"].Enabled = true;
        var tl = new IntensityTimeline { Enabled = true, DurationSeconds = 10 };
        tl.GetOrAddTrack(TrackKind.AudioCue).Events.Add(new TimelineEvent { Time = 0.5, Target = "electronic-pulse" });
        s.Experience.Timeline = tl.Sanitize();
        var e = TestHelpers.Engine(_registry, s);
        var c = new SandevistanController();
        e.AttachSandevistan(c);
        var r = new Recorder();
        e.Audio = r;
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        TestHelpers.Run(e, 1);
        Assert.Contains("cue:electronic-pulse", r.Log);
        c.RequestActivate();
        TestHelpers.Run(e, 0.2);
        Assert.Contains("sv:Activating", r.Log);
        e.Enqueue(new EngineCommand(EngineCommandKind.StopAll)); // emergency path
        TestHelpers.Run(e, 0.2);
        Assert.Contains(r.Log, x => x is "sv:Idle" or "sv:Cooldown");
    }
}
