using System.IO;
using Cyberpsychosis.Audio;
using Cyberpsychosis.Audio.Streaming;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// Streams a local audio file as 48 kHz stereo float for a <see cref="StreamDeck"/>. Opens the file read-only and never
/// writes to it. WAV via NAudio's reader, OGG Vorbis via NVorbis, everything else (MP3, FLAC, AAC/M4A, WMA, AIFF) via
/// Windows Media Foundation — whatever codecs this Windows installation provides. Only used on the feeder thread.
/// </summary>
public sealed class FileAudioDecoder : IAudioDecoder
{
    private readonly WaveStream _reader;
    private ISampleProvider _chain;

    public FileAudioDecoder(string path)
    {
        Path = path;
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        _reader = ext switch
        {
            ".wav" => OpenWav(path),
            ".ogg" => new VorbisWaveReader(path),
            ".aif" or ".aiff" => new AiffFileReader(path),
            _ => new MediaFoundationReader(path),
        };
        if (_reader.WaveFormat.Channels is < 1 or > 8) { _reader.Dispose(); throw new InvalidDataException("Unsupported channel layout."); }
        LengthSeconds = _reader.TotalTime.TotalSeconds;
        _chain = BuildChain();
    }

    /// <summary>
    /// Plain PCM / float WAV via NAudio; anything else (WAVE_FORMAT_EXTENSIBLE — e.g. most 24-bit files —, ADPCM, …)
    /// via Media Foundation, which NAudio's sample converters do not accept directly.
    /// </summary>
    private static WaveStream OpenWav(string path)
    {
        var r = new WaveFileReader(path);
        if (r.WaveFormat.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat) return r;
        r.Dispose();
        return new MediaFoundationReader(path);
    }

    public string Path { get; }
    public double LengthSeconds { get; }
    public WaveFormat SourceFormat => _reader.WaveFormat;

    private ISampleProvider BuildChain()
    {
        ISampleProvider sp = _reader.ToSampleProvider();
        sp = sp.WaveFormat.Channels switch
        {
            1 => new MonoToStereoSampleProvider(sp),
            2 => sp,
            _ => new FirstTwoChannels(sp),
        };
        if (sp.WaveFormat.SampleRate != AudioFormat.SampleRate) sp = new WdlResamplingSampleProvider(sp, AudioFormat.SampleRate);
        return sp;
    }

    public int Read(float[] buffer, int offset, int count) => _chain.Read(buffer, offset, count & ~1);

    public void Seek(double seconds)
    {
        _reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, LengthSeconds - 0.05)));
        _chain = BuildChain(); // fresh resampler state: no smear across the jump
    }

    public void Dispose() => _reader.Dispose();

    /// <summary>Duration of a file without keeping it open (0 if it cannot be read).</summary>
    public static double ProbeSeconds(string path)
    {
        try { using var d = new FileAudioDecoder(path); return d.LengthSeconds; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException
                                   or System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        { return 0; }
    }

    /// <summary>Takes channels 1 and 2 of a multichannel source (front L/R in the standard layouts).</summary>
    private sealed class FirstTwoChannels(ISampleProvider src) : ISampleProvider
    {
        private float[] _buf = Array.Empty<float>();
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, 2);
        public int Read(float[] buffer, int offset, int count)
        {
            var ch = src.WaveFormat.Channels;
            var frames = count / 2;
            if (_buf.Length < frames * ch) _buf = new float[frames * ch];
            var got = src.Read(_buf, 0, frames * ch) / ch;
            for (var i = 0; i < got; i++)
            {
                buffer[offset + 2 * i] = _buf[i * ch];
                buffer[offset + 2 * i + 1] = _buf[i * ch + 1];
            }
            return got * 2;
        }
    }
}
