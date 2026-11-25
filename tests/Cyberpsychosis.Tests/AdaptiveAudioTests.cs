using Cyberpsychosis.Audio;
using Cyberpsychosis.Audio.Processing;
using Cyberpsychosis.Audio.Streaming;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Music;
using Cyberpsychosis.Core.Settings;

namespace Cyberpsychosis.Tests;

/// <summary>Synthetic stereo source for DSP tests: sine (or constant) on both channels, optionally different on R.</summary>
internal sealed class SineInput(double hz, float amp = 0.5f, double rightHz = -1) : IStereoInput
{
    private long _n;
    public long Consumed => _n;
    public void ReadFrame(out float l, out float r)
    {
        var t = _n++ / (double)AudioFormat.SampleRate;
        l = hz <= 0 ? amp : (float)(amp * Math.Sin(2 * Math.PI * hz * t));
        var rh = rightHz < 0 ? hz : rightHz;
        r = rh <= 0 ? amp : (float)(amp * Math.Sin(2 * Math.PI * rh * t));
    }
}

/// <summary>Decoder test double: a constant value per channel for a given length.</summary>
internal sealed class ConstDecoder(float value, double seconds) : IAudioDecoder
{
    private long _pos;
    private readonly long _len = (long)(seconds * AudioFormat.SampleRate);
    public bool Disposed { get; private set; }
    public double LengthSeconds => seconds;
    public int Read(float[] buffer, int offset, int count)
    {
        var frames = (int)Math.Min(count / 2, _len - _pos);
        for (var i = 0; i < frames; i++) { buffer[offset + 2 * i] = value; buffer[offset + 2 * i + 1] = value; }
        _pos += frames;
        return frames * 2;
    }
    public void Seek(double s) => _pos = Math.Clamp((long)(s * AudioFormat.SampleRate), 0, _len);
    public void Dispose() => Disposed = true;
}

internal static class DspRun
{
    public static (float[] L, float[] R) Run(MusicProcessor p, IStereoInput input, int frames)
    {
        var l = new float[frames];
        var r = new float[frames];
        var bl = new float[1024];
        var br = new float[1024];
        for (var i = 0; i < frames; i += 1024)
        {
            var n = Math.Min(1024, frames - i);
            p.Process(input, bl, br, n);
            Array.Copy(bl, 0, l, i, n);
            Array.Copy(br, 0, r, i, n);
        }
        return (l, r);
    }

    /// <summary>Upward zero crossings per second over a window.</summary>
    public static double Frequency(float[] x, int from, int count)
    {
        var crossings = 0;
        for (var i = from + 1; i < from + count; i++) if (x[i - 1] < 0 && x[i] >= 0) crossings++;
        return crossings / (count / (double)AudioFormat.SampleRate);
    }

    public static double Rms(float[] x, int from, int count)
    {
        double s = 0;
        for (var i = from; i < from + count; i++) s += x[i] * (double)x[i];
        return Math.Sqrt(s / count);
    }
}

public class AmbientBandSelectorTests
{
    [Theory]
    [InlineData(0.0, 0)] [InlineData(0.2, 0)] [InlineData(0.21, 1)] [InlineData(0.4, 1)] [InlineData(0.41, 2)]
    [InlineData(0.6, 2)] [InlineData(0.61, 3)] [InlineData(0.8, 3)] [InlineData(0.81, 4)] [InlineData(1.0, 4)]
    public void RawBands_FollowTheFiveRanges(double intensity, int band) => Assert.Equal(band, AmbientBandSelector.RawBand(intensity));

    [Fact]
    public void FirstUpdate_SelectsImmediately()
    {
        var s = new AmbientBandSelector();
        Assert.True(s.Update(0.95, 0.05, 0.04, 4));
        Assert.Equal(4, s.Band);
    }

    [Fact]
    public void Hysteresis_HoveringAtAThreshold_NeverSwitches()
    {
        var s = new AmbientBandSelector();
        s.Update(0.39, 0.05, 0.04, 2);
        var changes = 0;
        for (var i = 0; i < 2000; i++) // 100 s of jitter ±3 points around 40 %
            if (s.Update(0.40 + 0.03 * Math.Sin(i * 0.7), 0.05, 0.04, 2)) changes++;
        Assert.Equal(0, changes);
        Assert.Equal(1, s.Band);
    }

    [Fact]
    public void Change_NeedsMarginAndHoldTime()
    {
        var s = new AmbientBandSelector();
        s.Update(0.3, 0.05, 0.04, 3);
        for (var t = 0.0; t < 2.9; t += 0.05) Assert.False(s.Update(0.5, 0.05, 0.04, 3));
        Assert.Equal(1, s.Band);
        var switched = false;
        for (var t = 0.0; t < 0.3; t += 0.05) switched |= s.Update(0.5, 0.05, 0.04, 3);
        Assert.True(switched);
        Assert.Equal(2, s.Band);
    }

    [Fact]
    public void BriefSpike_DoesNotSwitch()
    {
        var s = new AmbientBandSelector();
        s.Update(0.3, 0.05, 0.04, 3);
        for (var t = 0.0; t < 1.5; t += 0.05) s.Update(0.9, 0.05, 0.04, 3); // 1.5 s spike
        for (var t = 0.0; t < 10; t += 0.05) s.Update(0.3, 0.05, 0.04, 3);
        Assert.Equal(1, s.Band);
    }

    [Fact]
    public void BriefExample_100_70_100_40_100_FollowsTheIntensity()
    {
        var s = new AmbientBandSelector();
        var seen = new List<int>();
        foreach (var level in new[] { 1.0, 0.7, 1.0, 0.4, 1.0 })
        {
            for (var t = 0.0; t < 8; t += 0.05) s.Update(level, 0.05, 0.04, 4);
            seen.Add(s.Band);
        }
        Assert.Equal(new[] { 4, 3, 4, 1, 4 }, seen);
    }
}

public class StreamingTests
{
    [Fact]
    public void Deck_PlaysDecodedAudio_ReportsPositionAndEnd()
    {
        using var feeder = new StreamFeeder(background: false);
        var deck = new StreamDeck("t", 4096);
        feeder.Register(deck);
        deck.Load(new ConstDecoder(0.25f, 0.1), loop: false);
        var frames = 0;
        for (var guard = 0; guard < 100 && !deck.Ended; guard++)
        {
            feeder.FeedNow();
            for (var i = 0; i < 512; i++) { deck.ReadFrame(out var l, out var r); if (l == 0.25f && r == 0.25f) frames++; }
        }
        Assert.True(deck.Ended);
        Assert.Equal(4800, frames);
        Assert.InRange(deck.PositionSeconds, 0.099, 0.101);
    }

    [Fact]
    public void Deck_Loop_RestartsWithoutEnding()
    {
        using var feeder = new StreamFeeder(background: false);
        var deck = new StreamDeck("t", 4096);
        feeder.Register(deck);
        deck.Load(new ConstDecoder(0.5f, 0.1), loop: true);
        var nonZero = 0;
        for (var k = 0; k < 40; k++)
        {
            feeder.FeedNow();
            for (var i = 0; i < 1024; i++) { deck.ReadFrame(out var l, out _); if (l != 0) nonZero++; }
        }
        Assert.False(deck.Ended);
        Assert.True(nonZero > 30000, $"looped frames {nonZero}");
    }

    [Fact]
    public void Deck_Seek_DropsStaleAudio_AndUnloadDisposesDecoder()
    {
        using var feeder = new StreamFeeder(background: false);
        var deck = new StreamDeck("t", 48000);
        feeder.Register(deck);
        var dec = new ConstDecoder(0.5f, 5);
        deck.Load(dec, loop: false);
        feeder.FeedNow();
        deck.Seek(4);
        feeder.FeedNow();
        deck.ReadFrame(out _, out _); // acknowledges the flush
        feeder.FeedNow();
        deck.ReadFrame(out _, out _);
        Assert.InRange(deck.PositionSeconds, 3.99, 4.01);
        deck.Unload();
        feeder.FeedNow();
        Assert.True(dec.Disposed);
        deck.ReadFrame(out var l, out _);
        Assert.Equal(0, l);
    }

    [Fact]
    public void AmbientMixer_CrossfadesWithEqualPower()
    {
        using var feeder = new StreamFeeder(background: false);
        var decks = Enumerable.Range(0, 5).Select(i => new StreamDeck("b" + i, 48000)).ToArray();
        foreach (var d in decks) feeder.Register(d);
        decks[0].Load(new ConstDecoder(1f, 10), true);
        decks[1].Load(new ConstDecoder(1f, 10), true);
        var mix = new AmbientBandMixer(decks);
        mix.SetTarget(0, 0.05f, CrossfadeCurve.EqualPower);
        feeder.FeedNow();
        for (var i = 0; i < 4800; i++) mix.ReadFrame(out _, out _);
        Assert.Equal(1f, mix.Level(0), 3);
        mix.SetTarget(1, 1f, CrossfadeCurve.EqualPower);
        float mid = 0;
        for (var i = 0; i < 48000; i++)
        {
            if ((i & 4095) == 0) feeder.FeedNow();
            mix.ReadFrame(out var l, out _);
            if (i == 24000) mid = l;
        }
        // Equal power: at the midpoint each gain is sin(π/4) ≈ 0.707.
        Assert.InRange(mid, 1.35f, 1.48f);
        Assert.Equal(0f, mix.Level(0), 3);
        Assert.Equal(1f, mix.Level(1), 3);
        Assert.False(mix.Active(0));
    }

    [Theory]
    [InlineData(CrossfadeCurve.EqualPower)] [InlineData(CrossfadeCurve.Linear)] [InlineData(CrossfadeCurve.SCurve)]
    public void Curves_StartAtZero_EndAtOne_AndAreMonotonic(CrossfadeCurve c)
    {
        Assert.Equal(0, AmbientBandMixer.Shape(0, c), 5);
        Assert.Equal(1, AmbientBandMixer.Shape(1, c), 5);
        for (var x = 0f; x <= 0.985f; x += 0.01f) Assert.True(AmbientBandMixer.Shape(x + 0.01f, c) >= AmbientBandMixer.Shape(x, c));
    }
}

public class MusicProcessorTests
{
    [Fact]
    public void Neutral_IsSampleExact()
    {
        var p = new MusicProcessor();
        var reference = new SineInput(440, 0.5f, 660);
        var (l, r) = DspRun.Run(p, new SineInput(440, 0.5f, 660), 48000);
        for (var i = 0; i < l.Length; i++)
        {
            reference.ReadFrame(out var el, out var er);
            Assert.True(Math.Abs(l[i] - el) < 1e-5 && Math.Abs(r[i] - er) < 1e-5, $"frame {i}: {l[i]} vs {el}");
        }
    }

    [Fact]
    public void TapeSlowdown_LowersPitchAndConsumesLessInput()
    {
        var p = new MusicProcessor();
        p.Params.SlowdownFactor = 0.5f;
        var input = new SineInput(440);
        DspRun.Run(p, input, 4800);
        p.Trigger(DistortionKind.TimeDilation, 1, 0.02f, 5, 0.5f);
        var (l, _) = DspRun.Run(p, input, 96000);
        var f = DspRun.Frequency(l, 24000, 48000);
        Assert.InRange(f, 200, 240); // ≈ 220 Hz
        Assert.True(p.LagSeconds > 0.8, $"lag {p.LagSeconds}");
    }

    [Fact]
    public void PitchPreservingStretch_KeepsPitch_WhileSlowing()
    {
        var p = new MusicProcessor();
        p.Params.SlowdownFactor = 0.5f;
        p.Params.PitchPreserving = true;
        var input = new SineInput(440);
        DspRun.Run(p, input, 4800);
        p.Trigger(DistortionKind.TimeDilation, 1, 0.02f, 5, 0.5f);
        var (l, _) = DspRun.Run(p, input, 96000);
        Assert.InRange(DspRun.Frequency(l, 24000, 48000), 420, 460);
        Assert.True(p.LagSeconds > 0.8, $"lag {p.LagSeconds}");
        Assert.InRange(DspRun.Rms(l, 24000, 48000), 0.25, 0.45); // no big level hole (0.354 = sine RMS)
    }

    [Fact]
    public void PitchRise_ShiftsByTheConfiguredSemitones()
    {
        var p = new MusicProcessor();
        p.Params.MaxPitchSemitones = 3;
        var input = new SineInput(440);
        DspRun.Run(p, input, 4800);
        p.Trigger(DistortionKind.PitchRise, 1, 0.02f, 5, 0.5f);
        var (l, _) = DspRun.Run(p, input, 72000);
        var expected = 440 * Math.Pow(2, 3 / 12.0);
        Assert.InRange(DspRun.Frequency(l, 24000, 48000), expected * 0.96, expected * 1.04);
    }

    [Theory]
    [InlineData(DistortionKind.Stutter)] [InlineData(DistortionKind.Bitcrush)] [InlineData(DistortionKind.Dropout)]
    [InlineData(DistortionKind.StereoDesync)] [InlineData(DistortionKind.StereoSweep)] [InlineData(DistortionKind.Saturation)]
    [InlineData(DistortionKind.Echo)] [InlineData(DistortionKind.PitchSweep)] [InlineData(DistortionKind.MicroPitch)]
    [InlineData(DistortionKind.PitchDrop)] [InlineData(DistortionKind.TimeDilation)]
    public void EveryProcessor_ChangesTheSound_ThenRecoversCompletely(DistortionKind kind)
    {
        var p = new MusicProcessor();
        var input = new SineInput(330, 0.5f);
        DspRun.Run(p, input, 4800);
        p.Trigger(kind, 1, 0.05f, 1.0f, 0.3f);
        var (l, r) = DspRun.Run(p, input, 48000);
        var reference = new SineInput(330, 0.5f);
        for (var i = 0; i < input.Consumed - 48000; i++) reference.ReadFrame(out _, out _);
        double diff = 0;
        for (var i = 0; i < 48000; i++) { reference.ReadFrame(out var e, out _); diff = Math.Max(diff, Math.Abs(l[i] - e) + Math.Abs(r[i] - l[i])); }
        Assert.True(diff > 0.05, $"{kind} had no audible effect ({diff})");
        Assert.All(l, x => Assert.True(float.IsFinite(x) && Math.Abs(x) < 2));

        // Temporal recovery: after the release + tails, stereo is restored and the level is back to the dry level.
        p.RecoverAll(0.3f);
        var (l2, r2) = DspRun.Run(p, input, 4 * 48000);
        var tail = 48000;
        var start = l2.Length - tail;
        for (var i = start; i < l2.Length; i++) Assert.True(Math.Abs(l2[i] - r2[i]) < 2e-3, $"{kind}: L/R differ after recovery at {i}");
        Assert.InRange(DspRun.Rms(l2, start, tail), 0.345, 0.362);
        Assert.InRange(DspRun.Frequency(l2, start, tail), 320, 340);
        Assert.Equal(0, p.ActiveMask);
    }

    [Fact]
    public void Saturation_IsBounded_EvenWithLoudInput()
    {
        var p = new MusicProcessor();
        p.Params.DriveDb = 18;
        var input = new SineInput(100, 1f);
        p.Trigger(DistortionKind.Saturation, 1, 0.01f, 2, 0.5f);
        var (l, _) = DspRun.Run(p, input, 48000);
        Assert.All(l, x => Assert.InRange(x, -1.01f, 1.01f));
    }

    [Fact]
    public void Kill_ReturnsToNeutralImmediately()
    {
        var p = new MusicProcessor();
        var input = new SineInput(330);
        DspRun.Run(p, input, 4800);
        p.Trigger(DistortionKind.Bitcrush, 1, 0.01f, 10, 1);
        p.Trigger(DistortionKind.Dropout, 1, 0.01f, 10, 1);
        DspRun.Run(p, input, 9600);
        p.Kill();
        DspRun.Run(p, input, 2048);
        Assert.Equal(0, p.ActiveMask);
        Assert.Equal(0f, p.Activity);
    }

    [Fact]
    public void Processing_IsAllocationFree()
    {
        var p = new MusicProcessor();
        var input = new SineInput(220);
        var bl = new float[1024];
        var br = new float[1024];
        p.Process(input, bl, br, 1024);
        foreach (var k in Enum.GetValues<DistortionKind>()) p.Trigger(k, 0.8f, 0.05f, 1, 0.5f);
        p.Process(input, bl, br, 1024);
        var bytes = TestHelpers.MinAllocated(() => { for (var i = 0; i < 50; i++) p.Process(input, bl, br, 1024); });
        Assert.True(bytes < 256, $"allocated {bytes} B");
    }
}

public class HybridMixerTests
{
    private sealed class ConstBus(float v) : IBusSource
    {
        public bool Killed;
        public void Render(float[] left, float[] right, int frames) { for (var i = 0; i < frames; i++) { left[i] = v; right[i] = v; } }
        public void Kill() => Killed = true;
    }

    private static float[] Render(Mixer m, int frames)
    {
        var buf = new float[frames * 2];
        m.Read(buf, 0, buf.Length);
        return buf;
    }

    [Fact]
    public void MusicAndAmbience_HaveIndependentVolumes()
    {
        var m = new Mixer { MasterGain = 1, MusicBus = new ConstBus(0.1f), AmbientBus = new ConstBus(0.05f), Ducking = 0 };
        m.MusicGain = 1; m.AmbientGain = 0;
        var a = Render(m, 9600);
        Assert.Equal(0.1f, a[^1], 3);
        m.MusicGain = 0; m.AmbientGain = 1;
        var b = Render(m, 9600);
        Assert.Equal(0.05f, b[^1], 3);
        m.MusicGain = 0.5f; m.AmbientGain = 1;
        var c = Render(m, 9600);
        Assert.Equal(0.1f, c[^1], 3);
    }

    [Fact]
    public void LoudMusic_DucksTheAmbience()
    {
        var m = new Mixer { MasterGain = 1, MusicBus = new ConstBus(0.3f), AmbientBus = new ConstBus(0.2f), MusicGain = 1, AmbientGain = 1, Ducking = 1 };
        var a = Render(m, 48000);
        // ambience at full duck: 0.2 × 0.25 = 0.05; plus 0.3 music = 0.35, then the tanh ceiling.
        var expected = AudioFormat.Ceiling * MathF.Tanh(0.35f / AudioFormat.Ceiling);
        Assert.InRange(a[^1], expected - 0.005f, expected + 0.005f);
        Assert.InRange(m.DuckGain, 0.24f, 0.26f);
    }

    [Fact]
    public void AllBusesAtMaximum_StayUnderTheCeiling()
    {
        var m = new Mixer { MasterGain = 2, MusicBus = new ConstBus(1f), AmbientBus = new ConstBus(1f), MusicGain = 1, AmbientGain = 1.5f, AmbientBoost = 2, Ducking = 0 };
        var a = Render(m, 48000);
        Assert.All(a, x => Assert.True(Math.Abs(x) <= AudioFormat.Ceiling + 1e-6));
    }

    [Fact]
    public void Kill_SilencesTheNextBlock_AndKillsTheBuses()
    {
        var music = new ConstBus(0.2f);
        var ambient = new ConstBus(0.2f);
        var m = new Mixer { MasterGain = 1, MusicBus = music, AmbientBus = ambient, MusicGain = 1, AmbientGain = 1 };
        Render(m, 4800);
        m.Kill();
        var a = Render(m, 1024);
        Assert.All(a, x => Assert.Equal(0f, x));
        Render(m, 16);
        Assert.True(music.Killed && ambient.Killed);
    }

    [Fact]
    public void ZeroGain_BusIsNotRendered_SoTheSongDoesNotAdvance()
    {
        var input = new SineInput(220);
        var bus = new ProcessedBus(input, new MusicProcessor());
        var m = new Mixer { MasterGain = 1, MusicBus = bus, MusicGain = 0 };
        Render(m, 4800);
        Assert.Equal(0, input.Consumed);
    }

    [Fact]
    public void Pause_FreezesTheBuses()
    {
        var input = new SineInput(220);
        var m = new Mixer { MasterGain = 1, MusicBus = new ProcessedBus(input, new MusicProcessor()), MusicGain = 1 };
        Render(m, 4800);
        m.Pause();
        Render(m, 9600); // 80 ms fade, then frozen
        var before = input.Consumed;
        Render(m, 48000);
        Assert.Equal(before, input.Consumed);
        m.Resume();
        Render(m, 4800);
        Assert.True(input.Consumed > before);
    }
}

public class AudioCoordinatorTests
{
    private readonly ManualAudioClock _clock = new();
    private readonly List<DistortionCommand> _music = new();
    private readonly List<DistortionCommand> _ambient = new();

    private AudioCoordinator Create(AudioMode mode = AudioMode.Hybrid, Action<MusicDistortionSettings>? tweak = null)
    {
        var c = new AudioCoordinator(_clock, _music.Add, _ambient.Add, random: () => 0);
        c.ApplyAutomation(new() { Enabled = false }, new() { Enabled = false }, new());
        var s = new MusicDistortionSettings { Frequency = 1 };
        tweak?.Invoke(s);
        c.Apply(s, mode);
        return c;
    }

    private IEnumerable<DistortionKind> Triggered(List<DistortionCommand> l) => l.Where(x => x.Op == DistortionOp.Trigger).Select(x => x.Kind);

    [Fact]
    public void VisualEffects_MapToTheirProcessors()
    {
        var c = Create();
        Assert.True(c.OnEffect("frame-collapse"));
        Assert.Equal(new[] { DistortionKind.Stutter, DistortionKind.Dropout }, Triggered(_music));
        Assert.DoesNotContain(DistortionKind.Stutter, Triggered(_ambient)); // ambience gets the compatible subset
        Assert.Contains(DistortionKind.Dropout, Triggered(_ambient));
    }

    [Fact]
    public void UnmappedEffect_DoesNothing_AndCooldownLimitsBursts()
    {
        var c = Create();
        Assert.False(c.OnEffect("unknown-effect"));
        Assert.True(c.OnEffect("signal-decay"));
        _clock.Now += 0.2;
        Assert.False(c.OnEffect("data-rot")); // global cooldown 1.2 s
        _clock.Now += 1.5;
        Assert.True(c.OnEffect("data-rot"));
    }

    [Fact]
    public void EffectsOnlyMode_NeverDistorts_AndDisabledProcessorsAreSkipped()
    {
        var c = Create(AudioMode.EffectsOnly);
        Assert.False(c.OnEffect("frame-collapse"));
        c.OnSandevistanEngaged();
        Assert.Empty(_music);
        var d = Create(AudioMode.CustomMusic, s => s.Disabled.Add(DistortionKind.Stutter));
        d.OnEffect("frame-collapse");
        Assert.Equal(new[] { DistortionKind.Dropout }, Triggered(_music));
        Assert.Empty(_ambient); // custom music mode: no ambience bus
    }

    [Fact]
    public void Sandevistan_OwnsTimeAndPitch_EffectsCannotFightIt()
    {
        var c = Create();
        c.OnSandevistanEngaged();
        Assert.Contains(DistortionKind.TimeDilation, Triggered(_music));
        _music.Clear();
        _clock.Now += 2;
        c.OnEffect("perception-collapse"); // PitchDrop + Saturation
        Assert.DoesNotContain(DistortionKind.PitchDrop, Triggered(_music));
        Assert.Contains(DistortionKind.Saturation, Triggered(_music));
        Assert.True(c.Dropped >= 1);
        c.OnSandevistanReleased();
        Assert.Contains(_music, x => x.Op == DistortionOp.Release && x.Kind == DistortionKind.TimeDilation);
    }

    [Fact]
    public void Episode_IsAStagedBreakdown_ThenRecovers()
    {
        var c = Create();
        c.OnEpisodeStarted(3);
        Assert.Single(Triggered(_music));
        for (var i = 0; i < 60; i++) { _clock.Now += 0.1; c.Tick(); }
        Assert.Equal(new[] { DistortionKind.Saturation, DistortionKind.Stutter, DistortionKind.Dropout, DistortionKind.MicroPitch }, Triggered(_music));
        Assert.True(c.AmbientBoost(3) > 1.3f);
        c.OnEpisodeEnded();
        Assert.Contains(_music, x => x.Op == DistortionOp.Release);
        Assert.Equal(1f, c.AmbientBoost(3));
    }

    [Fact]
    public void CustomMapping_OverridesTheDefault()
    {
        var c = Create(tweak: s => s.Mappings["frame-collapse"] = [DistortionKind.Echo]);
        c.OnEffect("frame-collapse");
        Assert.Equal(new[] { DistortionKind.Echo }, Triggered(_music));
    }

    [Theory]
    [InlineData(TakeoverStyle.Cinematic)]
    [InlineData(TakeoverStyle.GlitchCut)]
    [InlineData(TakeoverStyle.TotalBreakdown)]
    public void TakeoverKeepsMusicRunningAndRestoresBothGains(TakeoverStyle style)
    {
        var c = Create();
        var settings = new MusicTakeoverSettings { Style = style, Dominance = new() { Focus = MixingFocus.MusicFocus, Shift = 1 } };
        c.ApplyAutomation(new(), settings, new());
        c.PreviewTakeover();
        Assert.Equal(0, c.Takeovers);
        c.MusicPlaying = true;
        c.PreviewTakeover();
        c.PreviewTakeover();
        Assert.Equal(1, c.Takeovers);
        var timing = settings.For(style);
        for (var i = 0; i <= Math.Ceiling((timing.TotalSeconds + 2) * 20); i++)
        {
            _clock.Now = i / 20.0;
            c.Tick();
            Assert.InRange(c.MusicGain, 0.01f, 1.5f);
            if (c.Phase == TakeoverPhase.Spotlight) Assert.Equal(0f, c.AmbientGain, 4);
        }
        Assert.Equal(1f, c.AmbientGain);
        Assert.Equal(1f, c.MusicGain);
        Assert.NotEmpty(Triggered(_music));
        if (style == TakeoverStyle.GlitchCut) Assert.Contains(DistortionKind.Stutter, Triggered(_ambient));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SandevistanDuringTakeoverHonorsActivationSource(bool manual)
    {
        var c = Create();
        c.MusicPlaying = true;
        c.ApplyAutomation(new(), new(), new());
        Assert.True(c.OnCyberpsychoBand());
        _music.Clear();
        c.OnSandevistanEngaged(manual);
        Assert.Equal(manual, c.Phase == TakeoverPhase.None);
        Assert.Equal(manual, Triggered(_music).Contains(DistortionKind.TimeDilation));
        if (!manual)
        {
            _clock.Now = 20;
            c.Tick();
            Assert.Contains(DistortionKind.TimeDilation, Triggered(_music));
        }
        c.OnSandevistanReleased();
        _clock.Now += 5;
        c.Tick();
        Assert.Equal(1f, c.MusicGain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoppingTakeoverClearsScheduledStages(bool emergency)
    {
        var c = Create();
        c.ApplyAutomation(new(), new(), new());
        c.MusicPlaying = true;
        c.PreviewTakeover(TakeoverStyle.TotalBreakdown);
        _clock.Now = 1;
        c.Tick();
        Assert.True(c.AmbientGain > 1);
        if (emergency) c.Reset(); else c.RecoverAll(0.2f);
        if (emergency) Assert.Equal(1f, c.AmbientGain);
        _music.Clear();
        for (var i = 0; i < 200; i++) { _clock.Now += 0.05; c.Tick(); }
        Assert.Empty(Triggered(_music));
        Assert.Equal(TakeoverPhase.None, c.Phase);
        Assert.Equal(1f, c.MusicGain);
        Assert.Equal(1f, c.AmbientGain);
    }

    [Fact]
    public void ReactiveDipRecoversWithoutChangingSavedVolume()
    {
        var c = Create();
        var settings = new GlobalAudioSettings();
        settings.Mix.MusicVolume = 0.8;
        settings.Reactive.Strength = 1;
        settings.Reactive.DuckDepth = 0.45;
        settings.Reactive.Frequency = 1;
        settings.Reactive.Reactions["scanlines"] = VolumeReaction.Dip;
        c.ApplyAutomation(settings.Reactive, settings.Takeover, settings.Sandevistan);
        c.OnEffect("scanlines");
        _clock.Now += settings.Reactive.AttackSeconds;
        c.Tick();
        Assert.InRange(c.MusicGain * settings.Mix.MusicVolume, 0.4, 0.55);
        _clock.Now += 10;
        c.Tick();
        Assert.Equal(1f, c.MusicGain);
        Assert.Equal(0.8, settings.Mix.MusicVolume);
    }

    [Theory]
    [InlineData(0.0, 1.0, 1.0)]
    [InlineData(0.25, 0.7625, 1.1125)]
    [InlineData(0.8, 0.24, 1.36)]
    [InlineData(1.0, 0.05, 1.45)]
    public void DominanceScalesBothBusesAndRecovers(double shift, double music, double ambient)
    {
        var c = Create();
        c.MusicPlaying = true;
        var settings = new MusicTakeoverSettings { Dominance = new() { Shift = shift, Focus = MixingFocus.AmbientFocus, MinimumMusic = 0 } };
        var saved = System.Text.Json.JsonSerializer.Serialize(settings);
        c.ApplyAutomation(new(), settings, new());
        c.PreviewTakeover();
        _clock.Now = settings.Cinematic.FadeOutSeconds + 0.2;
        c.Tick();
        Assert.Equal(music, c.MusicGain, 4);
        Assert.Equal(ambient, c.AmbientGain, 4);
        if (shift >= 0.8) Assert.True(0.3 * c.AmbientGain > 0.75 * c.MusicGain);
        c.CancelTakeover();
        _clock.Now += 0.1;
        c.Tick();
        Assert.Equal(1f, c.MusicGain);
        Assert.Equal(1f, c.AmbientGain);
        Assert.Equal(saved, System.Text.Json.JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void ManualPreviewReplacesAutomaticSequenceAndDefersTimelineAndSandevistan()
    {
        var c = Create();
        c.MusicPlaying = true;
        c.ApplyAutomation(new(), new(), new());
        Assert.True(c.OnCyberpsychoBand());
        c.PreviewTakeover(TakeoverStyle.GlitchCut);
        Assert.True(c.ManualPreviewActive);
        c.OnTimelineBreakdown();
        c.OnSandevistanEngaged(true);
        Assert.Equal(TakeoverStyle.GlitchCut, c.ActiveTakeoverStyle);
        c.CancelTakeover();
        Assert.Contains(DistortionKind.TimeDilation, Triggered(_music));
    }

    [Fact]
    public void DynamicGlitchCutReversesTheSpotlightDuringItsSecondHalf()
    {
        var c = Create();
        c.MusicPlaying = true;
        var t = new MusicTakeoverSettings { Dominance = new() { Shift = 1 } };
        c.ApplyAutomation(new(), t, new());
        c.PreviewTakeover(TakeoverStyle.GlitchCut);
        _clock.Now = t.GlitchCut.FadeOutSeconds + 0.1;
        c.Tick();
        Assert.Equal(0f, c.AmbientGain);
        _clock.Now += t.GlitchCut.SpotlightSeconds * 0.7;
        c.Tick();
        Assert.True(c.MusicGain * 0.75 < c.AmbientGain * 0.30);
    }

    [Fact]
    public void FourHourSessionRecoversAfterRepeatedEpisodesAndTakeovers()
    {
        var rng = new Random(27);
        var c = new AudioCoordinator(_clock, _ => { }, _ => { }, rng.NextDouble);
        c.Apply(new(), AudioMode.Hybrid);
        c.ApplyAutomation(new(), new(), new());
        c.MusicPlaying = true;
        for (var tick = 0; tick < 4 * 3600 * 20; tick++)
        {
            _clock.Now = tick * 0.05;
            if (tick % 1200 == 0) c.OnEpisodeStarted(4);
            if (tick % 1200 == 180) c.OnEpisodeEnded();
            if (tick % 17 == 0) c.OnEffect("scanlines");
            c.Tick();
            Assert.InRange(c.AmbientGain, 0f, 1.5f);
            Assert.InRange(c.MusicGain, 0.24f, 1.07f);
        }
        Assert.True(c.Takeovers > 100);
        Assert.True(c.EffectEvents > 100);
        c.RecoverAll(0.5f);
        _clock.Now += 10;
        c.Tick();
        Assert.Equal(1f, c.AmbientGain);
        Assert.Equal(1f, c.MusicGain);
    }

    [Fact]
    public void FrequencyChangesEventCountForTheSameEventStream()
    {
        int Count(double frequency)
        {
            var random = new Random(45);
            var clock = new ManualAudioClock();
            var c = new AudioCoordinator(clock, _ => { }, _ => { }, random.NextDouble);
            c.Apply(new() { Frequency = frequency }, AudioMode.CustomMusic);
            c.ApplyAutomation(new() { Enabled = false }, new(), new());
            for (var i = 0; i < 12000; i++)
            {
                clock.Now = i / 20.0;
                c.OnEffect("frame-collapse");
                c.Tick();
            }
            return (int)c.EffectEvents;
        }
        Assert.Equal(0, Count(0));
        Assert.InRange(Count(0.2), 40, 80);
        Assert.InRange(Count(1), 450, 501);
    }

    [Fact]
    public void VisualTriggerChangesRenderedMusicInProportionToStrength()
    {
        double Error(double strength)
        {
            var fx = new MusicProcessor();
            var c = new AudioCoordinator(_clock, fx.Send, _ => { }, () => 0);
            c.Apply(new() { Strength = strength, Frequency = 1 }, AudioMode.CustomMusic);
            c.OnEffect("frame-collapse");
            var input = new SineInput(440);
            var clean = DspRun.Run(new MusicProcessor(), new SineInput(440), 24000).L;
            var output = DspRun.Run(fx, input, clean.Length).L;
            return clean.Zip(output, (a, b) => Math.Abs(a - b)).Average();
        }
        Assert.Equal(0, Error(0));
        var mild = Error(0.25);
        Assert.True(mild > 0);
        Assert.True(Error(1) > mild);
    }

    [Fact]
    public void Concurrency_IsCapped()
    {
        var c = Create(tweak: s => { s.MaxConcurrent = 1; s.CooldownSeconds = 0; });
        c.OnEffect("signal-decay");    // Bitcrush (+ Dropout dropped: cap 1)
        c.OnEffect("temporal-echo");   // dropped: cap reached
        Assert.Equal(new[] { DistortionKind.Bitcrush }, Triggered(_music));
    }
}

public class AdaptiveSettingsTests
{
    [Fact]
    public void Schema3File_GetsSafeDefaults()
    {
        var json = """{ "schemaVersion": 3, "experience": { "audio": { "enabled": true, "masterVolume": 0.3 } }, "global": {} }""";
        var s = SettingsStore.Deserialize(json);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.Equal(AudioMode.EffectsOnly, s.Audio.Mode); // nothing new sounds until the user opts in
        Assert.Equal(Core.Sandevistan.SandevistanActivationMode.Manual, s.Experience.SandevistanAuto.Mode);
        Assert.Equal(0.3, s.Audio.MasterVolume, 6);
        Assert.True(s.Audio.Enabled);
        Assert.Equal(5, s.Audio.Ambient.BandVolumes.Count);
        Assert.False(s.Audio.Player.ResumeOnStartup);
        Assert.Equal(5, s.Audio.AmbientTracks.Replacements.Count);
        Assert.Null(s.Experience.LegacyAudio);
    }

    [Fact]
    public void NewAudioSettings_RoundTrip_AndClamp()
    {
        var s = new AppSettings();
        var a = s.Audio;
        a.Mode = AudioMode.Hybrid;
        a.Mix.MusicVolume = 5;
        a.Ambient.CrossfadeSeconds = 12;
        a.Ambient.BandVolumes = [0.5];
        a.Distortion.TimeDilation = TimeDilationMode.PitchPreserving;
        a.Distortion.MaxPitchSemitones = 40;
        a.Distortion.Mappings["frame-collapse"] = [DistortionKind.Echo, DistortionKind.Bitcrush];
        s.Experience.SandevistanAuto.Mode = Core.Sandevistan.SandevistanActivationMode.Automatic;
        s.Experience.SandevistanAuto.MinCooldownSeconds = 100;
        s.Experience.SandevistanAuto.MaxCooldownSeconds = 50;
        s.Audio.Output.BufferMs = 5;
        s.Audio.Player.LastPlaylist = "Night";
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s));
        var b = back.Audio;
        Assert.Equal(AudioMode.Hybrid, b.Mode);
        Assert.Equal(1, b.Mix.MusicVolume);
        Assert.Equal(12, b.Ambient.CrossfadeSeconds);
        Assert.Equal(new[] { 0.5, 1, 1, 1, 1 }, b.Ambient.BandVolumes);
        Assert.Equal(TimeDilationMode.PitchPreserving, b.Distortion.TimeDilation);
        Assert.Equal(7, b.Distortion.MaxPitchSemitones);
        Assert.Equal(new[] { DistortionKind.Echo, DistortionKind.Bitcrush }, b.Distortion.Mappings["frame-collapse"]);
        Assert.Equal(Core.Sandevistan.SandevistanActivationMode.Automatic, back.Experience.SandevistanAuto.Mode);
        Assert.Equal(100, back.Experience.SandevistanAuto.MaxCooldownSeconds); // max never below min
        Assert.Equal(20, back.Audio.Output.BufferMs);
        Assert.Equal("Night", back.Audio.Player.LastPlaylist);
    }

    [Fact]
    public void ProfileClone_CopiesTheNewObjectsDeeply()
    {
        var e = new ExperienceSettings();
        var c = e.Clone();
        c.SandevistanAuto.BandWeights[0] = 2;
        Assert.Equal(0, e.SandevistanAuto.BandWeights[0]);
        var a = new GlobalAudioSettings();
        var ac = a.Clone();
        ac.Ambient.BandVolumes[0] = 0.1;
        ac.Distortion.Disabled.Add(DistortionKind.Echo);
        ac.Takeover.Cinematic.SpotlightSeconds = 9;
        ac.Reactive.Reactions["data-rot"] = VolumeReaction.None;
        ac.Player.LastPlaylist = "x";
        Assert.Equal(1, a.Ambient.BandVolumes[0]);
        Assert.Empty(a.Distortion.Disabled);
        Assert.Equal(3.5, a.Takeover.Cinematic.SpotlightSeconds);
        Assert.Empty(a.Reactive.Reactions);
        Assert.Equal("Default", a.Player.LastPlaylist);
    }

    [Fact]
    public void AmbientCatalog_PlaysOnlyApprovedTracksThatExist()
    {
        using var tmp = new TestHelpers.TempDir();
        File.WriteAllText(Path.Combine(tmp.Path, "a1.wav"), "x");
        File.WriteAllText(Path.Combine(tmp.Path, "a2.wav"), "x");
        File.WriteAllText(Path.Combine(tmp.Path, AmbientCatalog.FileName), """
            { "bands": [
              { "band": 1, "file": "a1.wav", "status": "APPROVED" },
              { "band": 2, "file": "a2.wav", "status": "AWAITING REVIEW" },
              { "band": 3, "file": "gone.wav", "status": "APPROVED" } ] }
            """);
        var cat = AmbientCatalog.Load(tmp.Path);
        Assert.NotNull(cat.ApprovedPath(0));
        Assert.Null(cat.ApprovedPath(1)); // candidates are never auto-approved
        Assert.Null(cat.ApprovedPath(2));
        Assert.Null(cat.ApprovedPath(4));
        Assert.Equal(AmbientStatus.NotGenerated, cat.Bands[4].Status);
        Assert.Contains(cat.Problems, p => p.Contains("Band 3"));
    }
}

public class PlaylistTests
{
    [Fact]
    public void AddFiles_KeepsReferencesOnly_SkipsUnsupportedAndDuplicates()
    {
        var p = new Playlist { Name = "x" };
        var added = p.AddFiles([@"C:\music\a.mp3", @"C:\music\A.MP3", @"C:\music\b.flac", @"C:\music\notes.txt", @"C:\music\c.ogg"]);
        Assert.Equal(3, added);
        Assert.Equal(new[] { "a", "b", "c" }, p.Tracks.Select(t => t.Title));
    }

    [Fact]
    public void Store_RoundTrips_WithoutTouchingTheSongs()
    {
        using var tmp = new TestHelpers.TempDir();
        var song = Path.Combine(tmp.Path, "song.wav");
        File.WriteAllBytes(song, [1, 2, 3, 4]);
        var stamp = File.GetLastWriteTimeUtc(song);
        var store = new PlaylistStore(Path.Combine(tmp.Path, "pl"));
        var p = new Playlist { Name = "Night: Drive?" };
        p.AddFiles([song]);
        store.Save(p);
        var back = store.Load("Night: Drive?")!;
        Assert.Equal(song, back.Tracks.Single().Path);
        Assert.Contains("Night_ Drive_", store.List());
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(song));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(song));
        Assert.Null(store.Load("missing"));
    }

    [Fact]
    public void Queue_ShuffleCoversEverySong_RepeatModesBehave()
    {
        var q = new PlayQueue(7);
        q.Reset(10, shuffle: true, current: 3);
        Assert.Equal(3, q.Current);
        var seen = new HashSet<int> { q.Current };
        for (var i = 0; i < 9; i++) seen.Add(q.Next(RepeatMode.Off, false));
        Assert.Equal(10, seen.Count);
        Assert.Equal(-1, q.Next(RepeatMode.Off, false)); // finished
        Assert.NotEqual(-1, q.Next(RepeatMode.Playlist, false));
        var cur = q.Current;
        Assert.Equal(cur, q.Next(RepeatMode.Track, false));
        Assert.NotEqual(-1, q.Next(RepeatMode.Track, true)); // the user's NEXT still moves on
    }

    [Fact]
    public void Queue_Previous_WrapsAround()
    {
        var q = new PlayQueue(1);
        q.Reset(3, shuffle: false, current: 0);
        Assert.Equal(2, q.Previous());
        Assert.Equal(1, q.Previous());
    }
}
