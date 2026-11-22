namespace Cyberpsychosis.Audio;

/// <summary>Mixer categories (each has its own volume).</summary>
public enum AudioCategory { Sandevistan, Glitch, Neural, Warning, Temporal, Signal, Breakdown, Recovery, Pulse, Atmosphere }

/// <summary>One cue family: several pre-rendered variations of an original synthesised sound.</summary>
public sealed record SoundFamily(string Id, string Name, AudioCategory Category, IReadOnlyList<float[]> Variations, bool Loop, string Recipe);

/// <summary>
/// The default "original" sound pack: every sound is synthesised here from oscillators, noise, FM, filter sweeps,
/// bit-crushing, saturation, delay and a small reverb — no samples, no third-party recordings. Rendering is
/// deterministic (seeded), so tests can check every asset; each family gets several variations to avoid
/// identical repeats. Assets are mono 48 kHz float, DC-free, faded and normalised to −3 dBFS.
/// </summary>
public static class SoundBank
{
    public const int SampleRate = AudioFormat.SampleRate;

    public static readonly IReadOnlyList<(string Id, string Name, AudioCategory Cat, int Count, bool Loop, Func<int, float[]> Render, string Recipe)> Recipes =
    [
        ("sandevistan-activate", "Sandevistan activation", AudioCategory.Sandevistan, 5, false, SandevistanActivate,
            "impulse click + rising saw/FM sweep through a resonant band-pass + filtered digital flutter + sub-bass drop, light reverb"),
        ("sandevistan-loop", "Sandevistan active loop", AudioCategory.Sandevistan, 3, true, SandevistanLoop,
            "slow-moving detuned pad with granular noise smear, band-pass drift; seamless 4 s loop"),
        ("sandevistan-deactivate", "Sandevistan deactivation", AudioCategory.Sandevistan, 4, false, SandevistanDeactivate,
            "reversed shimmer swell + fast downward sync click + soft bass tail"),
        ("glitch-burst", "Digital glitch burst", AudioCategory.Glitch, 8, false, GlitchBurst,
            "staccato band-limited grains, bit-crushed and sample-rate-reduced, random gaps"),
        ("neural-interference", "Neural interference", AudioCategory.Neural, 6, false, NeuralInterference,
            "FM wobble with slow index sweep over filtered noise bed, stereo-safe mono"),
        ("cyberware-warning", "Cyberware warning", AudioCategory.Warning, 6, false, CyberwareWarning,
            "two detuned FM blips with resonant filter ping (deliberately unlike any Windows sound)"),
        ("temporal-desync", "Temporal desynchronisation", AudioCategory.Temporal, 6, false, TemporalDesync,
            "offset chirp pairs with pitch warp and short slap delay"),
        ("signal-corruption", "Signal corruption", AudioCategory.Signal, 5, false, SignalCorruption,
            "filtered hiss with stutter gate and tapering decay"),
        ("breakdown", "Cyberpsychosis breakdown", AudioCategory.Breakdown, 4, false, Breakdown,
            "descending resonant sweep + crackle bursts + low saturated impact, reverb tail"),
        ("optical-recovery", "Optical recovery", AudioCategory.Recovery, 4, false, OpticalRecovery,
            "rising filtered shimmer resolving to a soft clean tone"),
        ("electronic-pulse", "Electronic pulse", AudioCategory.Pulse, 6, false, ElectronicPulse,
            "short resonant pulse with pitch drop and noise transient"),
        ("atmosphere", "Atmospheric cybernetic texture", AudioCategory.Atmosphere, 2, true, Atmosphere,
            "very quiet filtered drone with slow noise movement; seamless 6 s loop (off by default)"),
    ];

    /// <summary>Renders every family. ~0.5 s of CPU, ~10 MB. Call once on a background thread.</summary>
    public static IReadOnlyList<SoundFamily> RenderAll(int seed = 1)
        => Recipes.Select(r => new SoundFamily(r.Id, r.Name, r.Cat,
            Enumerable.Range(0, r.Count).Select(i => r.Render(seed * 7919 + i * 104729 + StableHash(r.Id) % 1000)).ToList(), r.Loop, r.Recipe)).ToList();

    private static int StableHash(string s) { unchecked { var h = (int)2166136261; foreach (var c in s) h = (h ^ c) * 16777619; return h & 0x7FFFFFFF; } }

    private static float[] Buf(float seconds) => new float[(int)(seconds * SampleRate)];
    private static float T(int i) => i / (float)SampleRate;

    // ------------------------------------------------------------------ recipes

    private static float[] SandevistanActivate(int seed)
    {
        var rng = new NoiseGen(seed);
        var len = 1.3f + 0.3f * rng.Unit();
        var s = Buf(len);
        var svf = new Svf();
        var flutterSvf = new Svf();
        var rev = new Reverb(0.8f) { Feedback = 0.7f };
        var startHz = 90 + 60 * rng.Unit();
        var endHz = 900 + 700 * rng.Unit();
        var sweepT = 0.35f + 0.25f * rng.Unit();
        double ph = 0, ph2 = 0, sub = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            var u = MathF.Min(1, t / sweepT);
            var hz = startHz * MathF.Pow(endHz / startHz, u * u);
            ph += hz / SampleRate; ph2 += hz * 2.01 / SampleRate;
            var saw = (float)(2 * (ph - Math.Floor(ph)) - 1);
            var fm = MathF.Sin((float)(2 * Math.PI * ph2) + 2.5f * (1 - u) * MathF.Sin((float)(2 * Math.PI * ph * 0.5)));
            svf.Process(saw * 0.6f + fm * 0.4f, hz * 2.5f, 6);
            var sweep = svf.Band * Dsp.Env(t, 0.01f, sweepT * 1.4f);
            // Digital flutter: gated noise at an accelerating rate.
            var gate = MathF.Sin(2 * MathF.PI * (12 + 40 * u) * t) > 0.2f ? 1f : 0f;
            flutterSvf.Process(rng.Next(), 2500 + 2500 * u, 3);
            var flutter = flutterSvf.Band * gate * 0.35f * Dsp.Env(t, 0.05f, 0.4f);
            // Impulse click at onset + sub drop at the end of the sweep.
            var click = t < 0.004f ? (1 - t / 0.004f) * (rng.Next() * 0.5f + 0.8f) : 0;
            var st = t - sweepT;
            var subAmp = st > 0 ? Dsp.Env(st, 0.005f, 0.25f) : 0;
            sub += (55 * MathF.Pow(0.6f, MathF.Max(0, st) * 4)) / SampleRate;
            var subS = MathF.Sin((float)(2 * Math.PI * sub)) * subAmp * 0.9f;
            var dry = sweep * 1.2f + flutter + click + subS;
            s[i] = Dsp.Saturate(dry + rev.Process(dry) * 0.25f, 1.6f);
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] SandevistanLoop(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(4.6f);
        var svf = new Svf();
        var grainSvf = new Svf();
        var baseHz = 110 + 30 * rng.Unit();
        double p1 = 0, p2 = 0, p3 = 0;
        var grainPhase = 0f;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            p1 += baseHz / SampleRate; p2 += baseHz * 1.503 / SampleRate; p3 += baseHz * 2.996 / SampleRate;
            var pad = MathF.Sin((float)(2 * Math.PI * p1)) * 0.5f + MathF.Sin((float)(2 * Math.PI * p2)) * 0.3f + MathF.Sin((float)(2 * Math.PI * p3)) * 0.15f;
            svf.Process(pad, 500 + 350 * MathF.Sin(2 * MathF.PI * 0.21f * t), 2);
            // Granular smear: short windowed noise grains at ~30 Hz.
            grainPhase += 30f / SampleRate;
            if (grainPhase >= 1) grainPhase -= 1;
            var win = MathF.Sin(MathF.PI * grainPhase);
            grainSvf.Process(rng.Next(), 1800 + 900 * MathF.Sin(2 * MathF.PI * 0.13f * t), 4);
            s[i] = svf.Low * 0.7f + grainSvf.Band * win * win * 0.25f;
        }
        var loop = Dsp.MakeLoop(s, 0.6f);
        Dsp.Finish(loop, 0.5f, 0, 0);
        return loop;
    }

    private static float[] SandevistanDeactivate(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(1.1f);
        var svf = new Svf();
        var rev = new Reverb(0.7f);
        double ph = 0, bass = 0;
        var swell = 0.45f + 0.15f * rng.Unit();
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            // Reversed shimmer: amplitude rises exponentially into the snap.
            var rise = t < swell ? MathF.Pow(t / swell, 3) : 0;
            svf.Process(rng.Next(), 3000 + 4000 * (t / swell), 5);
            var shimmer = svf.Band * rise * 0.6f;
            // Downward sync click at the snap.
            var st = t - swell;
            var hz = st > 0 ? 1800 * MathF.Exp(-st * 30) + 60 : 0;
            ph += hz / SampleRate;
            var sync = st > 0 ? MathF.Sign(MathF.Sin((float)(2 * Math.PI * ph))) * Dsp.Env(st, 0.001f, 0.03f) * 0.5f : 0;
            bass += 48.0 / SampleRate;
            var tail = st > 0 ? MathF.Sin((float)(2 * Math.PI * bass)) * Dsp.Env(st, 0.01f, 0.3f) * 0.7f : 0;
            var dry = shimmer + sync + tail;
            s[i] = dry + rev.Process(shimmer) * 0.3f;
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] GlitchBurst(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(0.18f + 0.22f * rng.Unit());
        var svf = new Svf();
        var bits = 3 + 4 * rng.Unit();
        var hold = 2 + (int)(rng.Unit() * 14); // sample-rate reduction factor
        var held = 0f;
        var grainLen = (int)((0.008f + 0.02f * rng.Unit()) * SampleRate);
        var center = 900 + 3000 * rng.Unit();
        var on = true;
        var tone = 200 + 1200 * rng.Unit();
        double ph = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (i % grainLen == 0) { on = rng.Unit() > 0.3f; center = 600 + 4500 * rng.Unit(); tone = 150 + 1500 * rng.Unit(); }
            ph += tone / SampleRate;
            var src = rng.Next() * 0.6f + MathF.Sign(MathF.Sin((float)(2 * Math.PI * ph))) * 0.4f;
            svf.Process(src, center, 3);
            if (i % hold == 0) held = Dsp.Crush(svf.Band, bits);
            var gw = (i % grainLen) / (float)grainLen;
            var w = MathF.Min(1, MathF.Min(gw, 1 - gw) * 12); // tiny ramps: no clicks between grains
            s[i] = on ? held * w : 0;
        }
        Dsp.Finish(s, 0.707f, 0.5f, 8);
        return s;
    }

    private static float[] NeuralInterference(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(0.9f + 0.5f * rng.Unit());
        var svf = new Svf();
        var carrier = 180 + 160 * rng.Unit();
        var ratio = 1.41f + 0.6f * rng.Unit();
        double pc = 0, pm = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            pm += carrier * ratio / SampleRate;
            var index = 3 + 5 * MathF.Sin(2 * MathF.PI * (1.3f + rng.Unit() * 0.01f) * t);
            pc += (carrier + carrier * 0.03f * MathF.Sin(2 * MathF.PI * 6 * t)) / SampleRate;
            var fm = MathF.Sin((float)(2 * Math.PI * pc) + index * MathF.Sin((float)(2 * Math.PI * pm)));
            svf.Process(rng.Next(), 700 + 500 * MathF.Sin(2 * MathF.PI * 0.8f * t), 2);
            var env = Dsp.Env(t, 0.06f, 0.5f);
            s[i] = Dsp.Saturate((fm * 0.55f + svf.Band * 0.6f) * env, 1.4f);
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] CyberwareWarning(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(0.55f);
        var svf = new Svf();
        var f1 = 620 + 200 * rng.Unit();
        var f2 = f1 * (rng.Unit() > 0.5f ? 0.75f : 1.26f);
        double p = 0, pm = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            var second = t > 0.16f;
            var lt = second ? t - 0.16f : t;
            var f = second ? f2 : f1;
            p += f / SampleRate; pm += f * 2.0 / SampleRate;
            var blip = MathF.Sin((float)(2 * Math.PI * p) + 1.2f * MathF.Sin((float)(2 * Math.PI * pm)) * Dsp.Env(lt, 0.002f, 0.05f));
            blip += 0.3f * MathF.Sin((float)(2 * Math.PI * p * 1.007)); // slight detune shimmer
            svf.Process(blip, f * 3, 8);
            s[i] = (svf.Band * 0.6f + blip * 0.3f) * Dsp.Env(lt, 0.003f, 0.11f);
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] TemporalDesync(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(0.5f);
        var delay = new float[(int)(0.045f * SampleRate)];
        var di = 0;
        var gap = 0.05f + 0.06f * rng.Unit();
        var up = rng.Unit() > 0.5f;
        double p = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            float chirp = 0;
            for (var k = 0; k < 2; k++)
            {
                var lt = t - k * gap;
                if (lt < 0 || lt > 0.09f) continue;
                var u = lt / 0.09f;
                var hz = up ? 400 + 2600 * u * u : 3000 - 2600 * u;
                p += hz / SampleRate;
                chirp += MathF.Sin((float)(2 * Math.PI * p * (k == 0 ? 1 : 1.059))) * MathF.Sin(MathF.PI * u);
            }
            var dly = delay[di];
            delay[di] = chirp + dly * 0.35f;
            di = (di + 1) % delay.Length;
            s[i] = chirp * 0.7f + dly * 0.4f;
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] SignalCorruption(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(1.0f + 0.6f * rng.Unit());
        var svf = new Svf();
        var rate = 8 + 14 * rng.Unit();
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            svf.Process(rng.Next(), 2500 - 1800 * MathF.Min(1, t / 1.2f), 1.2f);
            var stutterPhase = (t * (rate + 10 * t)) % 1f;
            var gate = stutterPhase < 0.65f ? 1f : 0.15f;
            var smooth = 0.5f + 0.5f * MathF.Cos(MathF.PI * MathF.Min(1, MathF.Abs(stutterPhase - 0.32f) / 0.33f));
            s[i] = (svf.Low * 0.6f + svf.Band * 0.5f) * gate * (0.6f + 0.4f * smooth) * Dsp.Env(t, 0.04f, 0.55f);
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] Breakdown(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(2.2f);
        var svf = new Svf();
        var rev = new Reverb(1.1f) { Feedback = 0.82f };
        double p = 0, pi = 0;
        var startHz = 900 + 400 * rng.Unit();
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            var hz = startHz * MathF.Exp(-t * 1.6f) + 40;
            p += hz / SampleRate;
            var saw = (float)(2 * (p - Math.Floor(p)) - 1);
            svf.Process(saw, hz * 3, 9);
            var reso = svf.Band * Dsp.Env(t, 0.02f, 0.9f) * 0.6f;
            var crackle = rng.Unit() > 0.9965f - 0.002f * MathF.Min(1, t) ? rng.Next() * 1.5f : 0;
            var it = t - 0.55f;
            pi += 42.0 * MathF.Pow(0.5f, MathF.Max(0, it) * 3) / SampleRate;
            var impact = it > 0 ? Dsp.Saturate(MathF.Sin((float)(2 * Math.PI * pi)) * Dsp.Env(it, 0.003f, 0.35f) * 1.4f, 2.5f) : 0;
            var dry = reso + crackle * Dsp.Env(t, 0.01f, 1.0f) + impact;
            s[i] = dry + rev.Process(dry) * 0.35f;
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] OpticalRecovery(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(1.2f);
        var svf = new Svf();
        var rev = new Reverb(0.9f);
        var target = 520 + 180 * rng.Unit();
        double p = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            svf.Process(rng.Next(), 800 + 5000 * MathF.Min(1, t / 0.5f), 7);
            var shimmer = svf.Band * MathF.Min(1, t / 0.4f) * Dsp.Env(MathF.Max(0, t - 0.4f), 0, 0.15f) * 0.5f;
            p += target / SampleRate;
            var toneEnv = t > 0.35f ? Dsp.Env(t - 0.35f, 0.04f, 0.45f) : 0;
            var tone = (MathF.Sin((float)(2 * Math.PI * p)) + 0.25f * MathF.Sin((float)(4 * Math.PI * p))) * toneEnv * 0.5f;
            var dry = shimmer + tone;
            s[i] = dry + rev.Process(dry) * 0.3f;
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] ElectronicPulse(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(0.35f);
        var svf = new Svf();
        var f0 = 160 + 140 * rng.Unit();
        double p = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            var hz = f0 * (1 + 1.5f * MathF.Exp(-t * 40));
            p += hz / SampleRate;
            var sq = MathF.Sin((float)(2 * Math.PI * p)) > 0 ? 1f : -1f;
            svf.Process(sq, hz * 4, 5);
            var trans = t < 0.006f ? rng.Next() * (1 - t / 0.006f) : 0;
            s[i] = (svf.Low * 0.6f + svf.Band * 0.3f) * Dsp.Env(t, 0.002f, 0.08f) + trans * 0.5f;
        }
        Dsp.Finish(s);
        return s;
    }

    private static float[] Atmosphere(int seed)
    {
        var rng = new NoiseGen(seed);
        var s = Buf(6.8f);
        var svf = new Svf();
        var nSvf = new Svf();
        var hz = 55 + 10 * rng.Unit();
        double p1 = 0, p2 = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = T(i);
            p1 += hz / SampleRate; p2 += hz * 1.498 / SampleRate;
            var drone = MathF.Sin((float)(2 * Math.PI * p1)) * 0.6f + MathF.Sin((float)(2 * Math.PI * p2)) * 0.3f;
            svf.Process(drone, 300, 1);
            nSvf.Process(rng.Next(), 900 + 400 * MathF.Sin(2 * MathF.PI * 0.07f * t), 3);
            s[i] = svf.Low * 0.7f + nSvf.Band * 0.12f;
        }
        var loop = Dsp.MakeLoop(s, 0.8f);
        Dsp.Finish(loop, 0.1f, 0, 0); // −20 dBFS peak: a background bed must sit well under every cue
        return loop;
    }
}
