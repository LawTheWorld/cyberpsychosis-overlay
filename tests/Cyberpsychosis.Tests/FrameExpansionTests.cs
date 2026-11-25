using Cyberpsychosis.Audio;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Sandevistan;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

public class FrameExpansionTests
{
    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(2, 1, 1)]
    [InlineData(3, -1, 0)]
    [InlineData(4, 0, -1)]
    public void SyntheticCopiesShareSourceAndRespectPlacementOnSelectedDisplay(int direction, int dx, int dy)
    {
        const string id = FrameMultiplicationEffect.Id;
        var registry = EffectRegistry.CreateDefault();
        var settings = TestHelpers.DefaultSettings(registry);
        var values = settings.Experience.Effects[id].Values;
        values["direction"] = direction;
        values["copies"] = 5;
        values["scale"] = 1;
        values["delay"] = 0;
        values["jitter"] = 0;
        var engine = TestHelpers.Engine(registry, settings);
        var sink = new PeakSink();
        engine.Audio = sink;
        var target = TestHelpers.Secondary;
        engine.Enqueue(new(EngineCommandKind.Preview, id, target.DeviceName));
        var batch = new QuadBatch();
        var previous = 0;
        for (var i = 0; i < 50; i++)
        {
            engine.Update(1 / 60.0, TestHelpers.TwoDisplays);
            batch.Clear();
            var count = engine.Render(target, batch);
            Assert.InRange(count, previous, 5);
            previous = count;
            Assert.Equal(count == 5 ? 1 : 0, sink.Peaks);
        }
        Assert.Equal(5, previous);
        var quads = batch.AsSpan().ToArray();
        foreach (var q in quads)
        {
            Assert.Equal((int)ShaderMode.SyntheticFrame, q.Params2.X);
            Assert.Equal(quads[0].Params2, q.Params2);
            Assert.Equal(quads[0].Rect.Z, q.Rect.Z);
            Assert.True(q.Rect.X >= target.Bounds.X);
        }
        Assert.Equal(dx, Math.Sign(quads[1].Rect.X - quads[0].Rect.X));
        Assert.Equal(dy, Math.Sign(quads[1].Rect.Y - quads[0].Rect.Y));
        batch.Clear();
        Assert.Equal(0, engine.Render(TestHelpers.Primary, batch));
        engine.Enqueue(new(EngineCommandKind.StopPreview));
        TestHelpers.Run(engine, 0.25, TestHelpers.TwoDisplays);
        Assert.Empty(engine.Instances);
        Assert.Equal(1, sink.Stops);
    }

    private sealed class PeakSink : IAudioEventSink
    {
        public int Peaks, Stops;
        public SoundMoment CueMoment(string id) => SoundMoment.Peak;
        public void EffectMoment(string id, SoundMoment moment, float pan, bool preview)
        {
            Assert.Equal(SoundMoment.Peak, moment);
            Assert.True(preview);
            Peaks++;
        }
        public void EffectPreviewsStopped() => Stops++;
        public void EffectStarted(string effectId, float pan, bool preview) { }
        public void EpisodeStarted(string episodeId, int complexity) { }
        public void EpisodeEnded() { }
        public void DirectorEventStarted(string name) { }
        public void Stabilized() { }
        public void SandevistanPhaseChanged(SandevistanPhase phase) { }
        public void TimelineCue(string cueId) { }
    }

    [Fact]
    public void HybridIsFreshDefaultAndReviewManifestSurvivesVisualProfileSwitch()
    {
        var settings = new AppSettings();
        Assert.Equal(AudioMode.Hybrid, settings.Audio.Mode);
        const string id = FrameMultiplicationEffect.Id;
        var review = new EffectSoundReview("test.mp3", "approved-copy", SoundReviewStatus.Approved, 0.35, SoundMoment.Peak);
        settings.Audio.SoundReviews[id] = review;
        settings.ApplyVisualProfile("custom", new ExperienceSettings());
        var saved = SettingsStore.Deserialize(SettingsStore.Serialize(settings));
        Assert.Equal(review, saved.Audio.SoundReviews[id]);
        Assert.Empty(new AppSettings().Audio.SoundReviews);
        Assert.Equal(AudioMode.EffectsOnly, SettingsStore.Deserialize("""{"schemaVersion":2}""").Audio.Mode);
    }
}
