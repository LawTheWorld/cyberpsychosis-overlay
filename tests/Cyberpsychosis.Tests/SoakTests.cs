using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;

namespace Cyberpsychosis.Tests;

/// <summary>
/// M9 long-session checks: the CYBERPSYCHO preset with a looping timeline (custom episode, effect cues, recovery) runs
/// for many simulated minutes on two displays. Instances stay bounded, nothing accumulates, steady-state allocation
/// is negligible, and emergency stop leaves nothing behind.
/// </summary>
public class SoakTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private EffectEngine Build()
    {
        var preset = BuiltInPresets.Create(_registry).First(p => p.Name == "CYBERPSYCHO");
        var s = new AppSettings { Experience = preset.Experience.Clone() };
        _registry.NormalizeExperience(s.Experience);
        s.Experience.Instability.Mode = InstabilityMode.Manual;
        s.Experience.Instability.Level = 100;
        s.Global.Safety.SessionLimitMinutes = 0;
        var ep = CustomEpisode.Starter("SOAK");
        s.CustomEpisodes.Add(ep);
        var tl = s.Experience.Timeline = IntensityTimeline.Example();
        tl.DurationSeconds = 40;
        tl.GetOrAddTrack(TrackKind.Episode).Events.Add(new TimelineEvent { Time = 8, Target = ep.Id });
        tl.GetOrAddTrack(TrackKind.EffectCue, "reality-shatter").Events.Add(new TimelineEvent { Time = 3, Count = 2 });
        tl.GetOrAddTrack(TrackKind.Recovery).Events.Add(new TimelineEvent { Time = 35, Duration = 2 });
        var e = TestHelpers.Engine(_registry, s, seed: 99);
        e.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        e.Enqueue(new EngineCommand(EngineCommandKind.TimelinePlay));
        return e;
    }

    private static void Frames(EffectEngine e, QuadBatch batch, int n, ref int maxInstances, ref int maxQuads)
    {
        for (var i = 0; i < n; i++)
        {
            e.Update(1 / 60.0, TestHelpers.TwoDisplays);
            foreach (var s in TestHelpers.TwoDisplays)
            {
                batch.Clear();
                maxQuads = Math.Max(maxQuads, e.Render(s, batch));
            }
            maxInstances = Math.Max(maxInstances, e.InstanceCount);
        }
    }

    [Fact]
    public void TenSimulatedMinutes_Bounded_NoAccumulation_AndCleanEmergencyStop()
    {
        var e = Build();
        var batch = new QuadBatch(8192);
        int maxInst = 0, maxQuads = 0;
        Frames(e, batch, 60 * 60, ref maxInst, ref maxQuads); // warm-up minute (JIT, buffers, first spawns)

        var before = GC.GetAllocatedBytesForCurrentThread();
        Frames(e, batch, 9 * 60 * 60, ref maxInst, ref maxQuads);
        var perMinute = (GC.GetAllocatedBytesForCurrentThread() - before) / 9.0;

        output.WriteLine($"spawns {e.Stats.TotalSpawns}, events {e.Stats.EventsStarted}, episodes {e.Episodes.EpisodesStarted}, " +
                         $"max instances {maxInst}, max quads/display {maxQuads}, batch capacity {batch.Capacity}, {perMinute / 1024:0} KB/min allocated");
        Assert.True(e.Stats.TotalSpawns > 100, $"spawns {e.Stats.TotalSpawns}");
        Assert.True(e.Episodes.EpisodesStarted >= 1);
        Assert.InRange(maxInst, 1, 2 * 16 + 4);               // stage cap per display + previews headroom
        Assert.True(maxQuads < batch.MaxQuads, $"max quads {maxQuads}");
        Assert.True(batch.Capacity <= batch.MaxQuads);
        // Spawning effects allocates instances (by design); per-frame rendering must not. Budget: < 2 MB / minute.
        Assert.True(perMinute < 2_000_000, $"{perMinute / 1024:0} KB allocated per simulated minute");

        e.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        e.Update(1 / 60.0, TestHelpers.TwoDisplays);
        Assert.Equal(0, e.InstanceCount);
        Assert.Null(e.Episodes.Active);
        Assert.False(e.SessionActive);
        batch.Clear();
        Assert.Equal(0, e.Render(TestHelpers.Primary, batch));
    }

    [Fact]
    public void PauseResume_FreezesEverything_ThenContinues()
    {
        var e = Build();
        var batch = new QuadBatch(8192);
        int a = 0, b = 0;
        Frames(e, batch, 30 * 60, ref a, ref b);
        e.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        e.Update(1 / 60.0, TestHelpers.TwoDisplays);
        var spawns = e.Stats.TotalSpawns;
        var playhead = e.LivePlayhead;
        Frames(e, batch, 10 * 60, ref a, ref b);
        Assert.Equal(spawns, e.Stats.TotalSpawns);          // nothing new while paused
        Assert.Equal(playhead, e.LivePlayhead, 3);          // timeline clock frozen
        Assert.Null(e.Episodes.Active);                     // pause cancels a running episode
        e.Enqueue(new EngineCommand(EngineCommandKind.Resume));
        Frames(e, batch, 20 * 60, ref a, ref b);
        Assert.True(e.Stats.TotalSpawns > spawns);
        Assert.True(e.LivePlayhead != playhead);
    }
}
