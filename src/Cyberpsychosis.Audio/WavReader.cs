using System.Buffers.Binary;

namespace Cyberpsychosis.Audio;

/// <summary>
/// Minimal RIFF/WAVE reader for the bundled sound library: PCM 16/24/32-bit or IEEE float 32-bit, mono or stereo,
/// at <see cref="AudioFormat.SampleRate"/>. Returns mono float samples (stereo is averaged, because the mixer pans
/// mono voices by on-screen position). No resampling: library files are produced at 48 kHz by the asset pipeline.
/// </summary>
public static class WavReader
{
    public static float[] ReadMono(string path) => ReadMono(File.ReadAllBytes(path));

    public static float[] ReadMono(ReadOnlySpan<byte> d)
    {
        if (d.Length < 12 || !d[..4].SequenceEqual("RIFF"u8) || !d.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new FormatException("Not a RIFF/WAVE file.");
        int format = 0, channels = 0, rate = 0, bits = 0;
        var pos = 12;
        ReadOnlySpan<byte> data = default;
        var haveData = false;
        while (pos + 8 <= d.Length)
        {
            var id = d.Slice(pos, 4);
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(d.Slice(pos + 4, 4)), (uint)(d.Length - pos - 8));
            var body = d.Slice(pos + 8, size);
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == 0xFFFE && size >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]); // WAVE_FORMAT_EXTENSIBLE sub-format
            }
            else if (id.SequenceEqual("data"u8)) { data = body; haveData = true; }
            pos += 8 + size + (size & 1);
        }
        if (!haveData || channels == 0) throw new FormatException("Missing fmt or data chunk.");
        if (channels is < 1 or > 2) throw new FormatException($"{channels} channels are not supported (mono or stereo only).");
        if (rate != AudioFormat.SampleRate) throw new FormatException($"Sample rate {rate} Hz; the library must be {AudioFormat.SampleRate} Hz.");
        var isFloat = format == 3;
        if (!(format == 1 && bits is 16 or 24 or 32) && !(isFloat && bits == 32))
            throw new FormatException($"Unsupported encoding (format {format}, {bits}-bit).");

        var bps = bits / 8;
        var frames = data.Length / (bps * channels);
        var o = new float[frames];
        for (var f = 0; f < frames; f++)
        {
            float sum = 0;
            for (var c = 0; c < channels; c++)
            {
                var s = data.Slice((f * channels + c) * bps, bps);
                sum += isFloat ? BinaryPrimitives.ReadSingleLittleEndian(s)
                    : bits switch
                    {
                        16 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                        24 => ((s[0] | (s[1] << 8) | (s[2] << 16)) << 8 >> 8) / 8388608f,
                        _ => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                    };
            }
            var v = sum / channels;
            o[f] = float.IsFinite(v) ? Math.Clamp(v, -1f, 1f) : 0f;
        }
        return o;
    }
}
