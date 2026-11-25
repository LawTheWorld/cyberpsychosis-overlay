using Cyberpsychosis.Audio;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

/// <summary>The bundled ElevenLabs library pack: WAV loading, pack.json integrity, cue coverage, pack switching.</summary>
public class SoundLibraryTests
{
    private static string RepoLibrary()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "audio", "library", SampleLibrary.PackFile))) d = d.Parent;
        return d is null ? throw new DirectoryNotFoundException("audio/library") : Path.Combine(d.FullName, "audio", "library");
    }

    private static readonly Lazy<IReadOnlyList<SoundFamily>> Families = new(() =>
    {
        var f = SampleLibrary.Load(RepoLibrary(), out var problems);
        Assert.Empty(problems);
        return f;
    });

    private static byte[] Wav(int channels, int bits, int rate, float[] interleaved, bool isFloat = false)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var bps = bits / 8;
        var data = interleaved.Length * bps;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)(isFloat ? 3 : 1)); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * bps); w.Write((short)(channels * bps)); w.Write((short)bits);
        w.Write("data"u8); w.Write(data);
        foreach (var v in interleaved)
        {
            if (isFloat) { w.Write(v); continue; }
            if (bits == 16) { w.Write((short)Math.Round(v * 32767)); continue; }
            var i = (int)Math.Round(v * 8388607);
            w.Write((byte)i); w.Write((byte)(i >> 8)); w.Write((byte)(i >> 16));
        }
        return ms.ToArray();
    }

    [Theory]
    [InlineData(16, false)]
    [InlineData(24, false)]
    [InlineData(32, true)]
    public void WavReader_DecodesStereoToMono(int bits, bool isFloat)
    {
        var mono = WavReader.ReadMono(Wav(2, bits, 48000, [0.5f, -0.5f, 0.25f, 0.75f, -1f, -1f], isFloat));
        Assert.Equal(3, mono.Length);
        Assert.Equal(0f, mono[0], 3);
        Assert.Equal(0.5f, mono[1], 3);
        Assert.Equal(-1f, mono[2], 3);
    }

    [Fact]
    public void WavReader_RejectsWrongRateAndGarbage()
    {
        Assert.Throws<FormatException>(() => WavReader.ReadMono(Wav(1, 16, 44100, [0.1f, 0.2f])));
        Assert.Throws<FormatException>(() => WavReader.ReadMono("not a wav file at all"u8.ToArray()));
    }

    [Fact]
    public void SampleLibrary_MissingFolder_ReportsProblem_DoesNotThrow()
    {
        var f = SampleLibrary.Load(Path.Combine(Path.GetTempPath(), "cp-no-such-library-" + Guid.NewGuid()), out var problems);
        Assert.Empty(f);
        Assert.NotEmpty(problems);
    }

    [Fact]
    public void BundledLibrary_LoadsEveryFamily_Bounded_NotSilent_WithVariations()
    {
        var pack = SampleLibrary.ReadPack(RepoLibrary());
        Assert.Equal(pack.Families.Count(f => Enum.TryParse<AudioCategory>(f.Category, out _)), Families.Value.Count);
        foreach (var fam in Families.Value)
        {
            Assert.StartsWith("sfx_", fam.Id);
            foreach (var v in fam.Variations)
            {
                var peak = v.Max(MathF.Abs);
                Assert.All(v, x => Assert.True(float.IsFinite(x)));
                Assert.InRange(peak, 0.05f, 0.9f); // normalised to ≤ −2 dBFS (stereo averaged to mono can only lower it)
                Assert.True(v.Length >= AudioFormat.SampleRate / 20, $"{fam.Id} too short");
            }
        }
    }

    [Fact]
    public void LibraryCueSet_CoversEveryRegisteredEffect_AndEveryCueExists()
    {
        var ids = Families.Value.Select(f => f.Id).ToHashSet();
        foreach (var def in EffectRegistry.CreateDefault().All)
        {
            var id = def.Metadata.Id;
            if (id is "scanlines" or "sandevistan") continue;
            var cue = AudioCueMap.Library.ForEffect(id);
            Assert.True(cue is not null, $"{id} has no library sound");
            Assert.Contains(cue!, ids);
        }
        var c = AudioCueMap.Library;
        foreach (var cue in new[] { c.SandevistanActivate, c.SandevistanLoop, c.SandevistanDeactivate, c.EpisodeStart, c.EpisodeHeavyStart,
                     c.NeuralCollapseStart, c.Recovery, c.EventStart, c.Atmosphere })
            Assert.Contains(cue, ids);
        Assert.All(c.Alias.Values, a => Assert.Contains(a, ids));
        Assert.All(SoundBank.Recipes, r => Assert.True(c.Alias.ContainsKey(r.Id), $"original cue {r.Id} has no library alias"));
        Assert.True(Families.Value.Single(f => f.Id == c.SandevistanLoop).Loop);
    }

    [Fact]
    public void ApprovedExpansionRecordingsMapPlayAndRespectMasterVolume()
    {
        var library = RepoLibrary();
        var manifest = Path.GetFullPath(Path.Combine(library, "../../audio-review/effect-candidates.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
        var entries = doc.RootElement.GetProperty("candidates").EnumerateArray().ToArray();
        Assert.Equal(12, entries.Length);
        Assert.Equal(12, entries.Select(e => e.GetProperty("generationId").GetString()).Distinct().Count());
        foreach (var entry in entries)
        {
            var id = entry.GetProperty("effect").GetString()!;
            var cue = AudioCueMap.For(new GlobalAudioSettings().SoundPack).ForEffect(id)!;
            Assert.Equal("APPROVED", entry.GetProperty("status").GetString());
            Assert.Equal(entry.GetProperty("cue").GetString(), cue);
            var wav = File.ReadAllBytes(Path.Combine(library, entry.GetProperty("wav").GetString()!));
            Assert.Equal(entry.GetProperty("wavSha256").GetString(),
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(wav)));
            var family = Families.Value.Single(f => f.Id == cue);
            Assert.Equal(WavReader.ReadMono(wav), Assert.Single(family.Variations));
            float Peak(double master, bool preview)
            {
                var engine = new AudioEngine([family], new ManualAudioClock(), 7);
                var settings = new GlobalAudioSettings { Enabled = true, MasterVolume = master, Variation = 0 };
                engine.ApplySettings(settings);
                // Let the click-free master ramp settle before measuring the sample's transient.
                engine.Mixer.Read(new float[9600], 0, 9600);
                if (preview)
                {
                    var voice = engine.PreviewCue(cue, id);
                    Assert.True(voice.Handle > 0);
                    var block = new float[48000];
                    engine.Mixer.Read(block, 0, block.Length);
                    engine.StopLoop(voice.Handle, 15);
                    engine.Mixer.Read(new float[4096], 0, 4096);
                    Assert.Equal(0, engine.Mixer.ActiveVoices);
                    return block.Max(MathF.Abs);
                }
                Assert.Equal(TriggerResult.Played, engine.Trigger(cue, id));
                var samples = new float[48000];
                engine.Mixer.Read(samples, 0, samples.Length);
                settings.SoundReviews[id] = new(Status: SoundReviewStatus.Disabled);
                engine.ApplySettings(settings);
                Assert.Equal(TriggerResult.Muted, engine.Trigger(cue, id));
                return samples.Max(MathF.Abs);
            }
            var normal = Peak(0.4, false);
            Assert.True(normal > 0.001);
            Assert.InRange(Peak(0.2, false) / normal, 0.49f, 0.51f);
            Assert.True(Peak(0.4, true) > 0.001);
            Assert.Equal(0, Peak(0, true));
        }
    }

    [Fact]
    public void Engine_PlaysLibraryCues_AndUnknownPackFallsBackToOriginal()
    {
        var engine = new AudioEngine(SoundBank.RenderAll().Concat(Families.Value).ToList(), new ManualAudioClock(), 3);
        engine.ApplySettings(new GlobalAudioSettings { Enabled = true, SoundPack = AudioCueMap.LibraryPack });
        Assert.Equal(TriggerResult.Played, engine.Trigger(AudioCueMap.Library.ForEffect("frame-collapse")!));
        Assert.Equal(TriggerResult.Played, engine.Trigger(AudioCueMap.Library.Resolve("breakdown")));
        Assert.Same(AudioCueMap.Original, AudioCueMap.For("something-else"));
        Assert.Same(AudioCueMap.Library, AudioCueMap.For(AudioCueMap.LibraryPack));
        Assert.Equal("glitch-burst", AudioCueMap.Original.Resolve("glitch-burst"));
    }
}
