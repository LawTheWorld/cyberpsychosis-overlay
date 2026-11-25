using Cyberpsychosis.Audio.Streaming;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Audio.Processing;

/// <summary>A stereo bus rendered by the mixer on the audio thread.</summary>
public interface IBusSource
{
    void Render(float[] left, float[] right, int frames);
    /// <summary>Emergency silence: drop buffered audio and every processing state. Audio thread.</summary>
    void Kill();
}

/// <summary>Input (a deck or the ambient band mix) → <see cref="MusicProcessor"/>.</summary>
public sealed class ProcessedBus(IStereoInput input, MusicProcessor processor, Action? onKill = null) : IBusSource
{
    public MusicProcessor Processor { get; } = processor;
    public void Render(float[] left, float[] right, int frames) => Processor.Process(input, left, right, frames);
    public void Kill() { onKill?.Invoke(); Processor.Kill(); }
}

/// <summary>
/// Five streamed ambient bands (one deck each). Exactly one band is the target at a time; the others fade out with the
/// configured curve. Decks that are silent and not targeted are not read, so their stream position is kept.
/// </summary>
public sealed class AmbientBandMixer : IStereoInput
{
    public const int Bands = AmbientSettings.Bands;
    private readonly StreamDeck[] _decks;
    private readonly float[] _x = new float[Bands];       // fade position 0..1 (audio thread)
    private readonly float[] _target = new float[Bands];  // 0 or 1 (control thread)
    private readonly float[] _step = new float[Bands];
    private readonly float[] _volume = [1, 1, 1, 1, 1];
    private volatile int _curve;

    public AmbientBandMixer(StreamDeck[] decks)
    {
        if (decks.Length != Bands) throw new ArgumentException("Five decks required.", nameof(decks));
        _decks = decks;
    }

    public StreamDeck Deck(int band) => _decks[band];
    /// <summary>Current fade level of a band (0..1), for the UI.</summary>
    public float Level(int band) => Volatile.Read(ref _x[band]);

    /// <summary>Crossfades to <paramref name="band"/> (−1 = fade everything out).</summary>
    public void SetTarget(int band, float seconds, CrossfadeCurve curve)
    {
        _curve = (int)curve;
        var step = 1f / MathF.Max(1, MathF.Max(0.05f, seconds) * AudioFormat.SampleRate);
        for (var i = 0; i < Bands; i++)
        {
            Volatile.Write(ref _step[i], step);
            Volatile.Write(ref _target[i], i == band ? 1f : 0f);
        }
    }

    public void SetVolume(int band, float v) => Volatile.Write(ref _volume[band], Math.Clamp(v, 0, 1.5f));

    /// <summary>True if a band is audible or fading in.</summary>
    public bool Active(int band) => Volatile.Read(ref _x[band]) > 0 || Volatile.Read(ref _target[band]) > 0;

    public void ReadFrame(out float l, out float r)
    {
        l = r = 0;
        var curve = (CrossfadeCurve)_curve;
        for (var i = 0; i < Bands; i++)
        {
            var t = _target[i];
            var x = _x[i];
            if (x <= 0 && t <= 0) continue;
            x = x < t ? MathF.Min(t, x + _step[i]) : MathF.Max(t, x - _step[i]);
            _x[i] = x;
            _decks[i].ReadFrame(out var dl, out var dr);
            var g = Shape(x, curve) * _volume[i];
            l += dl * g;
            r += dr * g;
        }
    }

    /// <summary>Audio thread: silence now.</summary>
    public void Kill()
    {
        for (var i = 0; i < Bands; i++) { _x[i] = 0; _target[i] = 0; _decks[i].DropBuffered(); }
    }

    /// <summary>Gain for a linear fade position. Equal-power keeps loudness constant through a crossfade of uncorrelated material.</summary>
    public static float Shape(float x, CrossfadeCurve curve) => curve switch
    {
        CrossfadeCurve.Linear => x,
        CrossfadeCurve.SCurve => x * x * (3 - 2 * x),
        _ => MathF.Sin(x * MathF.PI / 2),
    };
}

/// <summary>
/// Chooses the ambient band from the authoritative intensity (0..1). Bands: ≤20 %, &gt;20–40, &gt;40–60, &gt;60–80,
/// &gt;80 %. A change needs the intensity to pass the boundary by the hysteresis margin <em>and</em> stay there for the
/// hold time, so intensity hovering at a threshold never flips the soundtrack back and forth. Pure and deterministic.
/// </summary>
public sealed class AmbientBandSelector
{
    public static readonly double[] Thresholds = [0.2, 0.4, 0.6, 0.8];

    /// <summary>Current band 0..4, −1 before the first update.</summary>
    public int Band { get; private set; } = -1;
    public int Pending { get; private set; } = -1;
    public double PendingSeconds { get; private set; }

    public static int RawBand(double intensity)
    {
        var b = 0;
        foreach (var t in Thresholds) if (intensity > t + 1e-9) b++;
        return b;
    }

    public static string BandName(int band) => band switch
    {
        0 => "STABLE SIGNAL",
        1 => "NEURAL INTERFERENCE",
        2 => "SIGNAL INSTABILITY",
        3 => "CRITICAL NEURAL STATE",
        4 => "CYBERPSYCHO",
        _ => "—",
    };

    public static string BandRange(int band) => band switch
    {
        0 => "0–20 %",
        1 => ">20–40 %",
        2 => ">40–60 %",
        3 => ">60–80 %",
        4 => ">80–100 %",
        _ => "",
    };

    public void Reset() { Band = -1; Pending = -1; PendingSeconds = 0; }

    /// <param name="hysteresis">Margin in intensity units (0.04 = 4 percentage points).</param>
    /// <returns>True when <see cref="Band"/> changed.</returns>
    public bool Update(double intensity, double dt, double hysteresis, double holdSeconds)
    {
        intensity = double.IsFinite(intensity) ? Math.Clamp(intensity, 0, 1) : 0;
        if (Band < 0) { Band = RawBand(intensity); Pending = -1; PendingSeconds = 0; return true; }
        // Hysteresis guards the boundary next to the current band (where hovering happens); once it is clearly
        // crossed, the target is the band the intensity is actually in — so 100 % → 40 % lands in 20–40 %, not 40–60 %.
        var raw = RawBand(intensity);
        var cand = Band;
        if (raw > Band && intensity > Thresholds[Band] + hysteresis) cand = raw;
        else if (raw < Band && intensity < Thresholds[Band - 1] - hysteresis) cand = raw;
        if (cand == Band) { Pending = -1; PendingSeconds = 0; return false; }
        var sameDirection = Pending >= 0 && Math.Sign(Pending - Band) == Math.Sign(cand - Band);
        PendingSeconds = sameDirection ? PendingSeconds + dt : dt;
        Pending = cand;
        if (PendingSeconds + 1e-9 < holdSeconds) return false;
        Band = cand;
        Pending = -1;
        PendingSeconds = 0;
        return true;
    }
}
