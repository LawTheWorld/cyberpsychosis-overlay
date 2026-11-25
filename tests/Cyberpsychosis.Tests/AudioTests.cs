using Cyberpsychosis.Audio;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

public class SoundBankTests
{
    private static readonly IReadOnlyList<SoundFamily> Bank = SoundBank.RenderAll();

    [Fact]
    public void EveryAsset_IsFinite_Bounded_DcFree_AndNotSilent()
    {
        Assert.Equal(SoundBank.Recipes.Count, Bank.Count);
        foreach (var fam in Bank)
        {
            Assert.True(fam.Variations.Count >= 2, $"{fam.Id} needs variations");
            foreach (var v in fam.Variations)
            {
                Assert.True(v.Length > AudioFormat.SampleRate / 20, $"{fam.Id} too short");
                double sum = 0, sq = 0;
                var peak = 0f;
                foreach (var x in v)
                {
                    Assert.True(float.IsFinite(x), fam.Id);
                    peak = MathF.Max(peak, MathF.Abs(x));
                    sum += x; sq += x * x;
                }
                Assert.InRange(peak, fam.Category == AudioCategory.Atmosphere ? 0.05f : 0.3f, 0.71f); // normalised with headroom
                Assert.True(Math.Abs(sum / v.Length) < 0.01, $"{fam.Id} DC offset {sum / v.Length}");
                Assert.True(Math.Sqrt(sq / v.Length) > (fam.Category == AudioCategory.Atmosphere ? 0.005 : 0.02), $"{fam.Id} is nearly silent");
                if (fam.Category == AudioCategory.Atmosphere) Assert.True(Math.Sqrt(sq / v.Length) < 0.05, "atmosphere must stay quiet");
                if (!fam.Loop) Assert.True(MathF.Abs(v[0]) < 0.05f && MathF.Abs(v[^1]) < 0.02f, $"{fam.Id} has clicky ends");
            }
        }
    }

    [Fact]
    public void Rendering_IsDeterministic_AndVariationsDiffer()
    {
        var again = SoundBank.RenderAll();
        for (var f = 0; f < Bank.Count; f++)
        {
            Assert.Equal(Bank[f].Variations[0], again[f].Variations[0]);
            var a = Bank[f].Variations[0];
            var b = Bank[f].Variations[1];
            var same = a.Length == b.Length && a.AsSpan().SequenceEqual(b);
            Assert.False(same, $"{Bank[f].Id} variations are identical");
        }
    }

    [Fact]
    public void Loops_JoinWithoutAJump()
    {
        foreach (var fam in Bank.Where(f => f.Loop))
            foreach (var v in fam.Variations)
                Assert.True(MathF.Abs(v[^1] - v[0]) < 0.08f, $"{fam.Id} loop seam jump {MathF.Abs(v[^1] - v[0])}");
    }

    [Fact]
    public void CueMap_CoversEveryRegisteredEffect_ExceptDeliberateSilence()
    {
        var registry = EffectRegistry.CreateDefault();
        var ids = Bank.Select(b => b.Id).ToHashSet();
        foreach (var def in registry.All)
        {
            var id = def.Metadata.Id;
            if (id is "scanlines" or "sandevistan") continue;
            var cue = AudioCueMap.ForEffect(id);
            Assert.True(cue is not null, $"{id} has no sound");
            Assert.Contains(cue!, ids);
        }
        Assert.All(AudioCueMap.Effects.Values, c => Assert.Contains(c, ids));
    }
}

public class MixerTests
{
    private static readonly IReadOnlyList<SoundFamily> Bank = SoundBank.RenderAll();

    private static float[] Block(Mixer m, int frames = 2048)
    {
        var b = new float[frames * 2];
        m.Read(b, 0, b.Length);
        return b;
    }

    private static float Peak(float[] b) => b.Max(MathF.Abs);

    private static float[] Loud(int n = 48000) => Enumerable.Range(0, n).Select(i => i % 2 == 0 ? 1f : -1f).ToArray();

    [Fact]
    public void Limiter_NeverExceedsCeiling_WithEveryVoiceAtFullScale()
    {
        var m = new Mixer { MasterGain = 2, MaxVoices = Mixer.MaxVoiceSlots };
        for (var i = 0; i < Mixer.MaxVoiceSlots; i++) m.Play(Loud(), 1, 2, i % 2 == 0 ? -1 : 1, false, i + 1, AudioCategory.Glitch, 1);
        for (var k = 0; k < 20; k++)
        {
            var b = Block(m);
            Assert.True(Peak(b) <= AudioFormat.Ceiling, $"peak {Peak(b)}");
            Assert.All(b, x => Assert.True(float.IsFinite(x)));
        }
    }

    [Fact]
    public void VoiceCap_IsRespected_AndLowPriorityIsStolen()
    {
        var m = new Mixer { MasterGain = 1, MaxVoices = 3 };
        for (var i = 0; i < 6; i++) m.Play(Bank[3].Variations[0], 1, 1, 0, false, i + 1, AudioCategory.Glitch, 1);
        Block(m, 64);
        Assert.Equal(3, m.ActiveVoices);
    }

    [Fact]
    public void Kill_SilencesTheNextBlock()
    {
        var m = new Mixer { MasterGain = 1 };
        m.Play(Loud(), 1, 1, 0, true, 1, AudioCategory.Glitch, 1);
        Block(m, 4096);
        m.Kill();
        var b = Block(m, 256);
        Assert.Equal(0, Peak(b));
        Block(m, 256);
        Assert.Equal(0, m.ActiveVoices);
    }

    [Fact]
    public void Pause_FadesToSilence_KeepsVoices_ResumeContinues()
    {
        var m = new Mixer { MasterGain = 1 };
        m.Play(Bank[1].Variations[0], 1, 1, 0, true, 7, AudioCategory.Sandevistan, 3);
        Block(m, 24000);
        m.Pause();
        Block(m, 6000); // > 80 ms fade
        Assert.True(Peak(Block(m, 2048)) < 1e-4f);
        Assert.Equal(1, m.ActiveVoices);
        m.Resume();
        Block(m, 6000);
        Assert.True(Peak(Block(m, 4800)) > 0.01f);
    }

    [Fact]
    public void StopHandle_FadesOnlyThatVoice()
    {
        var m = new Mixer { MasterGain = 1 };
        m.Play(Bank[1].Variations[0], 1, 1, 0, true, 1, AudioCategory.Sandevistan, 3);
        m.Play(Bank[1].Variations[1], 1, 1, 0, true, 2, AudioCategory.Sandevistan, 3);
        Block(m, 512);
        m.Stop(1, 20);
        Block(m, 4800);
        Assert.Equal(1, m.ActiveVoices);
    }

    [Fact]
    public void CategoryGainZero_Silences()
    {
        var m = new Mixer { MasterGain = 1 };
        m.SetCategoryGain(AudioCategory.Glitch, 0);
        m.Play(Loud(), 1, 1, 0, false, 1, AudioCategory.Glitch, 1);
        Block(m, 4800);
        Assert.True(Peak(Block(m, 1024)) < 1e-6f);
    }

    [Fact]
    public void Read_DoesNotAllocate()
    {
        var m = new Mixer { MasterGain = 1, MaxVoices = 12 };
        for (var i = 0; i < 12; i++) m.Play(Bank[i % Bank.Count].Variations[0], 1.03f, 0.5f, 0.2f, true, i + 1, AudioCategory.Neural, 1);
        var buf = new float[1024];
        m.Read(buf, 0, buf.Length);
        var bytes = TestHelpers.MinAllocated(() => { for (var i = 0; i < 200; i++) m.Read(buf, 0, buf.Length); });
        Assert.True(bytes < 256, $"{bytes} bytes");
    }
}

public class AudioEngineTests
{
    private static readonly IReadOnlyList<SoundFamily> Bank = SoundBank.RenderAll();

    private static (AudioEngine E, ManualAudioClock C) Create(Action<GlobalAudioSettings>? tweak = null)
    {
        var c = new ManualAudioClock();
        var e = new AudioEngine(Bank, c, seed: 3);
        var s = new GlobalAudioSettings { Enabled = true, MasterVolume = 0.5 };
        tweak?.Invoke(s);
        e.ApplySettings(s);
        return (e, c);
    }

    [Fact]
    public void DisabledByDefault_AndConservativeVolume()
    {
        var s = new GlobalAudioSettings();
        Assert.False(s.Enabled);
        Assert.InRange(s.MasterVolume, 0.05, 0.3);
        Assert.False(s.Atmosphere);
        var e = new AudioEngine(Bank);
        Assert.Equal(TriggerResult.Disabled, e.Trigger("glitch-burst"));
        Assert.Equal(0, e.Mixer.MasterGain);
    }

    [Fact]
    public void Cooldown_AndCategoryRateLimit_DropBursts()
    {
        var (e, c) = Create(s => s.CooldownMs = 100);
        Assert.Equal(TriggerResult.Played, e.Trigger("glitch-burst"));
        Assert.Equal(TriggerResult.Cooldown, e.Trigger("glitch-burst"));
        c.Now += 0.15;
        Assert.Equal(TriggerResult.Played, e.Trigger("glitch-burst"));
        var played = 2;
        for (var i = 0; i < 20; i++) { c.Now += 0.11; if (e.Trigger("glitch-burst") == TriggerResult.Played) played++; }
        // ~2.3 s of attempts every 110 ms: the 6/s category limit caps it.
        Assert.InRange(played, 10, 16);
        Assert.Equal(TriggerResult.UnknownCue, e.Trigger("no-such-cue"));
    }

    [Fact]
    public void EffectVolumeZero_Mutes_QuietModeLowersEverything()
    {
        var (e, _) = Create(s => s.EffectVolumes["data-tearing"] = 0);
        Assert.Equal(TriggerResult.Muted, e.Trigger("glitch-burst", "data-tearing"));
        var (q, _) = Create(s => s.QuietMode = true);
        Assert.Equal(0.125f, q.Mixer.MasterGain, 3);
        Assert.True(q.Mixer.MaxVoices <= 4);
    }

    [Fact]
    public void PauseIgnoresTriggers_EmergencyStopSilences()
    {
        var (e, _) = Create();
        e.Trigger("breakdown");
        e.Pause();
        Assert.Equal(TriggerResult.Paused, e.Trigger("glitch-burst"));
        e.Resume();
        e.EmergencyStop();
        var buf = new float[512];
        e.Mixer.Read(buf, 0, buf.Length);
        Assert.All(buf, x => Assert.Equal(0, x));
    }

    [Fact]
    public void ImportedClip_ReplacesCue_MissingClipFallsBack()
    {
        var clip = Enumerable.Repeat(0.25f, 4800).ToArray();
        var (e, _) = Create(s => s.CueAssignments["glitch-burst"] = "clip-1");
        e.ApplySettings(new GlobalAudioSettings { Enabled = true, MasterVolume = 1, CueAssignments = { ["glitch-burst"] = "clip-1", ["breakdown"] = "missing" } },
                        id => id == "clip-1" ? clip : null);
        Assert.Equal(TriggerResult.Played, e.Trigger("glitch-burst"));
        Assert.Equal(TriggerResult.Played, e.Trigger("breakdown")); // missing → generated sound
        var buf = new float[960];
        e.Mixer.Read(buf, 0, buf.Length);
        Assert.Contains(buf, x => x != 0);
    }

    [Fact]
    public void Variation_NeverRepeatsTheSameAssetTwiceInARow()
    {
        var (e, c) = Create(s => s.CooldownMs = 30);
        var fam = Bank.First(f => f.Id == "electronic-pulse");
        var picks = new List<int>();
        for (var i = 0; i < 30; i++)
        {
            c.Now += 0.5;
            Assert.Equal(TriggerResult.Played, e.Trigger("electronic-pulse"));
            picks.Add(e.LastVariation("electronic-pulse"));
        }
        Assert.True(picks.Zip(picks.Skip(1)).All(p => p.First != p.Second));
        Assert.True(picks.Distinct().Count() >= Math.Min(3, fam.Variations.Count));
    }

    [Fact]
    public void Atmosphere_OnlyPlaysDuringASession()
    {
        var (e, _) = Create(s => { s.Mode = AudioMode.EffectsOnly; s.Atmosphere = true; });
        var buf = new float[4800];
        e.Mixer.Read(buf, 0, buf.Length);
        Assert.Equal(0, e.Mixer.ActiveVoices);
        e.SessionStarted();
        e.Mixer.Read(buf, 0, buf.Length);
        Assert.Equal(1, e.Mixer.ActiveVoices);
        e.Stop();
        for (var i = 0; i < 20; i++) e.Mixer.Read(buf, 0, buf.Length);
        Assert.Equal(0, e.Mixer.ActiveVoices);
    }

    [Fact]
    public void CandidateApprovalIsPerEffectAndAReviewFileIsNeverResolvedForPlayback()
    {
        const string id = "frame-multiplication";
        const string cue = "temporal-desync";
        var engine = new AudioEngine(Bank, new ManualAudioClock(), 7);
        var settings = new GlobalAudioSettings { Enabled = true };
        var review = new EffectSoundReview("candidate.mp3", "private-clip", Moment: SoundMoment.Peak);
        settings.SoundReviews[id] = review;
        var resolves = 0;
        float[]? Resolve(string clip)
        {
            Assert.Equal("private-clip", clip);
            resolves++;
            return new float[48000];
        }
        engine.ApplySettings(settings, Resolve);
        Assert.Equal(0, resolves);
        Assert.Equal(TriggerResult.Muted, engine.Trigger(cue, id));
        settings.SoundReviews[id] = review with { Status = SoundReviewStatus.Approved };
        engine.ApplySettings(settings, Resolve);
        Assert.Equal(1, resolves);
        Assert.Equal(TriggerResult.Played, engine.Trigger(cue, id, moment: SoundMoment.Peak));
        Assert.Equal(TriggerResult.Cooldown, engine.Trigger(cue, id, moment: SoundMoment.Peak));
        Assert.Equal(1, resolves); // no file lookup from an effect callback
        settings.SoundReviews[id] = review with { Status = SoundReviewStatus.Disabled };
        engine.ApplySettings(settings, Resolve);
        Assert.Equal(TriggerResult.Muted, engine.Trigger(cue, id, preview: true, moment: SoundMoment.Peak));
        Assert.Equal(TriggerResult.Played, engine.Trigger(cue, "temporal-echo", preview: true));
        engine.EmergencyStop();
        var block = new float[1024];
        engine.Mixer.Read(block, 0, block.Length);
        Assert.All(block, x => Assert.Equal(0, x));
    }

    [Fact]
    public void AudioSettings_RoundTrip_AndSanitize()
    {
        var s = new AppSettings();
        s.Audio = new GlobalAudioSettings { Enabled = true, MasterVolume = 7, MaxVoices = 99, CooldownMs = double.NaN, CategoryVolumes = { ["Glitch"] = 0.4 }, CueAssignments = { ["breakdown"] = "abc" } };
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s)).Audio;
        Assert.True(back.Enabled);
        Assert.Equal(1, back.MasterVolume);
        Assert.Equal(24, back.MaxVoices);
        Assert.Equal(120, back.CooldownMs);
        Assert.Equal(0.4, back.CategoryVolumes["Glitch"]);
        Assert.Equal("abc", back.CueAssignments["breakdown"]);
        var old = SettingsStore.Deserialize("""{"schemaVersion":2,"experience":{"audio":{"enabled":false,"masterVolume":0.3}}}""").Audio;
        Assert.Equal(10, old.MaxVoices);
        Assert.Empty(old.CueAssignments);
    }
}
