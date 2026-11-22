namespace Cyberpsychosis.Audio;

/// <summary>Fixed output format: 48 kHz float. Assets are mono and panned at playback.</summary>
public static class AudioFormat
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const float Ceiling = 0.891f; // −1 dBFS: the limiter never lets output exceed this
}

/// <summary>Deterministic xorshift noise (seeded, allocation-free).</summary>
public struct NoiseGen
{
    private uint _s;
    public NoiseGen(int seed) { _s = (uint)seed * 2654435761u | 1u; }
    public float Next()
    {
        _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
        return (_s & 0xFFFFFF) / 8388608f - 1f; // [-1, 1)
    }
    public float Unit() => (Next() + 1) * 0.5f;
}

/// <summary>Chamberlin state-variable filter (LP/BP/HP outputs), stable for cutoff up to ~fs/6 with 2× oversampling.</summary>
public struct Svf
{
    private float _low, _band;
    public float Low, Band, High;
    public void Process(float x, float cutoffHz, float q)
    {
        var f = 2f * MathF.Sin(MathF.PI * Math.Clamp(cutoffHz, 20f, 9000f) / (AudioFormat.SampleRate * 2f));
        var damp = 1f / Math.Clamp(q, 0.5f, 20f);
        for (var i = 0; i < 2; i++) // 2× oversampled for stability at high cutoffs
        {
            _low += f * _band;
            var high = x - _low - damp * _band;
            _band += f * high;
            High = high;
        }
        Low = _low; Band = _band;
    }
}

/// <summary>Small Schroeder reverb (4 combs + 2 allpasses). Allocates once.</summary>
public sealed class Reverb
{
    private readonly float[][] _comb;
    private readonly int[] _ci;
    private readonly float[][] _ap;
    private readonly int[] _ai;
    private readonly float[] _combLp = new float[4];
    public float Feedback = 0.78f, Damp = 0.35f;

    public Reverb(float sizeScale = 1f)
    {
        int[] combs = [1116, 1188, 1277, 1356];
        int[] aps = [556, 441];
        _comb = combs.Select(c => new float[(int)(c * sizeScale)]).ToArray();
        _ap = aps.Select(a => new float[(int)(a * sizeScale)]).ToArray();
        _ci = new int[4]; _ai = new int[2];
    }

    public float Process(float x)
    {
        var y = 0f;
        for (var i = 0; i < 4; i++)
        {
            var buf = _comb[i];
            var o = buf[_ci[i]];
            _combLp[i] = o * (1 - Damp) + _combLp[i] * Damp;
            buf[_ci[i]] = x + _combLp[i] * Feedback;
            _ci[i] = (_ci[i] + 1) % buf.Length;
            y += o;
        }
        y *= 0.25f;
        for (var i = 0; i < 2; i++)
        {
            var buf = _ap[i];
            var o = buf[_ai[i]];
            buf[_ai[i]] = y + o * 0.5f;
            y = o - y * 0.5f;
            _ai[i] = (_ai[i] + 1) % buf.Length;
        }
        return y;
    }
}

/// <summary>Offline rendering helpers for building sound assets.</summary>
public static class Dsp
{
    public static float Saturate(float x, float drive) => MathF.Tanh(x * drive) / MathF.Tanh(drive);

    public static float Crush(float x, float bits) { var q = MathF.Pow(2, bits); return MathF.Round(x * q) / q; }

    /// <summary>Exponential decay envelope with a short linear attack.</summary>
    public static float Env(float t, float attack, float decay)
        => t < attack ? t / MathF.Max(attack, 1e-5f) : MathF.Exp(-(t - attack) / MathF.Max(decay, 1e-4f));

    /// <summary>Removes DC (one-pole high-pass at ~20 Hz), fades the ends and normalises to <paramref name="peak"/>.</summary>
    public static void Finish(float[] s, float peak = 0.707f, float fadeInMs = 1.5f, float fadeOutMs = 25f)
    {
        float prevIn = 0, prevOut = 0;
        const float r = 0.9974f;
        for (var i = 0; i < s.Length; i++)
        {
            var y = s[i] - prevIn + r * prevOut;
            prevIn = s[i]; prevOut = y; s[i] = y;
        }
        var mean = 0.0;
        for (var i = 0; i < s.Length; i++) mean += s[i];
        mean /= Math.Max(1, s.Length);
        for (var i = 0; i < s.Length; i++) s[i] -= (float)mean;
        var fi = (int)(fadeInMs * AudioFormat.SampleRate / 1000);
        var fo = (int)(fadeOutMs * AudioFormat.SampleRate / 1000);
        for (var i = 0; i < Math.Min(fi, s.Length); i++) s[i] *= i / (float)fi;
        for (var i = 0; i < Math.Min(fo, s.Length); i++) s[s.Length - 1 - i] *= i / (float)fo;
        var max = 0f;
        foreach (var v in s) max = MathF.Max(max, MathF.Abs(v));
        if (max < 1e-6f) return;
        var g = peak / max;
        for (var i = 0; i < s.Length; i++) s[i] *= g;
    }

    /// <summary>Makes a buffer loop seamlessly by crossfading its tail into its head (equal power).</summary>
    public static float[] MakeLoop(float[] s, float crossfadeSeconds)
    {
        var xf = Math.Min((int)(crossfadeSeconds * AudioFormat.SampleRate), s.Length / 3);
        var outLen = s.Length - xf;
        var o = new float[outLen];
        Array.Copy(s, o, outLen);
        for (var i = 0; i < xf; i++)
        {
            var t = i / (float)xf;
            o[i] = s[i] * MathF.Sin(t * MathF.PI / 2) + s[outLen + i] * MathF.Cos(t * MathF.PI / 2);
        }
        return o;
    }
}
