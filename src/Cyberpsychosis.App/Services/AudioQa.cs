using System.IO;
using System.Text;
using Cyberpsychosis.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Cyberpsychosis.App.Services;

/// <summary>Command-line audio QA: a silent device check and a WAV export of the sound pack for listening tests.</summary>
public static class AudioQa
{
    /// <summary>
    /// Opens the default render device exactly like <see cref="AudioService"/> (shared mode, 40 ms) and streams
    /// <b>silence</b> (master gain 0) for 1.5 s. Reports whether the device accepted the stream and pulled audio.
    /// Nothing is audible and no volume is touched.
    /// </summary>
    public static string DeviceCheck()
    {
        var sb = new StringBuilder();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            sb.AppendLine($"Default render device: {device.FriendlyName}");
            sb.AppendLine($"Device mix format: {device.AudioClient.MixFormat}");
            var mixer = new Mixer { MasterGain = 0 };
            var counter = new CountingProvider(mixer);
            using var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
            output.Init(counter);
            output.Play();
            Thread.Sleep(1500);
            output.Stop();
            var seconds = counter.Samples / 2.0 / AudioFormat.SampleRate;
            sb.AppendLine($"Stream pulled {counter.Calls} buffers = {seconds:0.00} s of audio in 1.5 s (silent).");
            sb.AppendLine(seconds > 1.0 ? "PASS  audio output works (shared mode, no exclusive access, no volume change)"
                                        : "FAIL  the device did not pull enough audio");
        }
        catch (Exception ex)
        {
            sb.AppendLine("FAIL  could not open the audio device: " + ex.Message);
        }
        return sb.ToString();
    }

    /// <summary>Writes every variation of every sound family as 48 kHz float WAV, plus a summary with peak/RMS levels.</summary>
    public static string ExportSounds(string dir)
    {
        Directory.CreateDirectory(dir);
        var sb = new StringBuilder("family,variation,seconds,peak_dbfs,rms_dbfs,file\n");
        foreach (var fam in SoundBank.RenderAll())
        {
            for (var i = 0; i < fam.Variations.Count; i++)
            {
                var v = fam.Variations[i];
                var file = Path.Combine(dir, $"{fam.Id}_{i + 1}.wav");
                using (var w = new WaveFileWriter(file, WaveFormat.CreateIeeeFloatWaveFormat(AudioFormat.SampleRate, 1)))
                    w.WriteSamples(v, 0, v.Length);
                double sq = 0;
                var peak = 0f;
                foreach (var x in v) { sq += x * x; peak = MathF.Max(peak, MathF.Abs(x)); }
                var rms = Math.Sqrt(sq / v.Length);
                sb.AppendLine($"{fam.Id},{i + 1},{v.Length / (double)AudioFormat.SampleRate:0.00},{20 * Math.Log10(peak):0.0},{20 * Math.Log10(rms):0.0},{Path.GetFileName(file)}");
            }
        }
        File.WriteAllText(Path.Combine(dir, "levels.csv"), sb.ToString());
        return sb.ToString();
    }

    private sealed class CountingProvider(Mixer mixer) : ISampleProvider
    {
        public long Samples, Calls;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioFormat.SampleRate, AudioFormat.Channels);
        public int Read(float[] buffer, int offset, int count)
        {
            Interlocked.Increment(ref Calls);
            Interlocked.Add(ref Samples, count);
            return mixer.Read(buffer, offset, count);
        }
    }
}
