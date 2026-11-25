using System.Collections.Concurrent;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Audio.Processing;

/// <summary>A stereo source pulled one frame at a time on the audio thread.</summary>
public interface IStereoInput
{
    void ReadFrame(out float l, out float r);
}

public enum DistortionOp : byte { Trigger, Release, RecoverAll, Kill, ResetStream }

/// <summary>Control → audio-thread message. <see cref="Depth"/> 0..1; times in seconds.</summary>
public readonly record struct DistortionCommand(DistortionOp Op, DistortionKind Kind = default, float Depth = 0,
                                                float Attack = 0.05f, float Hold = 0, float Release = 0.5f);

/// <summary>Processor parameters (written by the control thread, read once per block by the audio thread).</summary>
public sealed class DistortionParams
{
    public volatile bool PitchPreserving;
    public float SlowdownFactor = 0.55f;
    public float MaxPitchSemitones = 3;
    public float StutterLengthMs = 90;
    public int StutterRepeats = 4;
    public float StutterDensity = 0.6f;
    public float BitDepth = 6;
    public float DownsampleFactor = 6;
    public float DropoutMs = 140;
    public float StereoDelayMs = 12;
    public float DriveDb = 9;

    public void Apply(MusicDistortionSettings s)
    {
        PitchPreserving = s.TimeDilation == TimeDilationMode.PitchPreserving;
        SlowdownFactor = (float)s.SlowdownFactor;
        MaxPitchSemitones = (float)s.MaxPitchSemitones;
        StutterLengthMs = (float)s.StutterLengthMs;
        StutterRepeats = s.StutterRepeats;
        StutterDensity = (float)s.StutterDensity;
        BitDepth = (float)s.BitDepth;
        DownsampleFactor = (float)s.DownsampleFactor;
        DropoutMs = (float)s.DropoutMs;
        StereoDelayMs = (float)s.StereoDelayMs;
        DriveDb = (float)s.DriveDb;
    }
}

/// <summary>
/// Real-time, reversible music distortion. Never touches the source file: it processes the decoded stream on the audio
/// thread with fixed, pre-allocated buffers (no allocation, no locks, no IO per block).
/// <para>
/// Chain: granular time/pitch engine → stutter → bitcrush → dropout → stereo desync/sweep → saturation + filter → echo.
/// The time/pitch engine reads a 5.5 s history through two Hann-windowed grains (64 ms, 50 % overlap). An anchor moves
/// through the input at the <em>time rate</em> while grains read at the <em>pitch ratio</em>: equal rates give a coherent
/// tape-style slowdown (speed and pitch together) and are sample-exact at 1×; a time rate below 1 with pitch ratio 1 is a
/// pitch-preserving stretch, where each new grain is aligned to its predecessor by cross-correlation (WSOLA) to reduce
/// phasing. Every processor has an attack/hold/release envelope, so effects ramp in and recover smoothly.
/// </para>
/// </summary>
public sealed class MusicProcessor
{
    public const int GrainFrames = 3072;
    private const int Half = GrainFrames / 2;
    private const int HistoryFrames = 1 << 18;
    private const int HistoryMask = HistoryFrames - 1;
    private const int Lookahead = GrainFrames * 2;
    private static readonly int KindCount = Enum.GetValues<DistortionKind>().Length;

    private struct Env
    {
        public float Value, Target, Up, Down;
        public long HoldUntil;
    }

    private struct Grain
    {
        public double Pos;
        public int Age;
        public bool Active;
    }

    private readonly ConcurrentQueue<DistortionCommand> _cmds = new();
    private readonly Env[] _env = new Env[KindCount];
    private readonly float[] _hl = new float[HistoryFrames], _hr = new float[HistoryFrames];
    private readonly Grain[] _grains = new Grain[2];
    private readonly float[] _window = new float[GrainFrames];
    private readonly float[] _capL = new float[32768], _capR = new float[32768];
    private readonly float[] _dlyL = new float[2048], _dlyR = new float[2048];
    private readonly float[] _echoL = new float[48000], _echoR = new float[48000];
    private readonly float _sr = AudioFormat.SampleRate;
    private NoiseGen _rng = new(1234);
    private long _frame;
    private long _written;      // input frames in history
    private long _outSincePrime; // output frames since the time engine was (re)started
    private double _anchor;     // input position (absolute frame)
    private int _sinceSpawn;
    private bool _primed;
    private float _sweepPhase, _lfo1, _lfo2, _lfo3, _micro, _microTarget;
    private int _microTimer;
    // stutter
    private int _capW, _sliceStart, _sliceLen, _slicePos, _repeatsLeft, _stutterCooldown;
    private bool _stuttering;
    private float _stutterWet;
    // bitcrush
    private float _holdAcc, _heldL, _heldR, _quant = 32768;
    // dropout
    private int _gateRemaining;
    private bool _gateOpen = true;
    private float _gateSm = 1;
    // stereo
    private int _dlyW;
    private float _dlySm;
    // saturation filter
    private Svf _svfL, _svfR;
    // echo
    private int _echoW;
    private volatile float _activity;
    private volatile int _activeMask;

    public MusicProcessor(int seed = 1234)
    {
        _rng = new NoiseGen(seed);
        for (var i = 0; i < GrainFrames; i++)
        {
            var s = MathF.Sin(MathF.PI * i / GrainFrames);
            _window[i] = s * s; // sin² windows at 50 % overlap sum to exactly 1
        }
    }

    public DistortionParams Params { get; } = new();
    /// <summary>Highest envelope value (0..1), for meters.</summary>
    public float Activity => _activity;
    /// <summary>Bit per <see cref="DistortionKind"/> whose envelope is above zero.</summary>
    public int ActiveMask => _activeMask;
    /// <summary>Input frames the time engine is behind real time (grows during slowdowns), in seconds.</summary>
    public double LagSeconds => (_outSincePrime - _anchor) / _sr;

    // ------------------------------------------------------------------ control thread

    public void Send(DistortionCommand c) => _cmds.Enqueue(c);
    public void Trigger(DistortionKind k, float depth, float attack, float hold, float release)
        => _cmds.Enqueue(new DistortionCommand(DistortionOp.Trigger, k, depth, attack, hold, release));
    public void Release(DistortionKind k, float release) => _cmds.Enqueue(new DistortionCommand(DistortionOp.Release, k, Release: release));
    /// <summary>Temporal recovery: every processor returns to neutral over <paramref name="seconds"/>.</summary>
    public void RecoverAll(float seconds) => _cmds.Enqueue(new DistortionCommand(DistortionOp.RecoverAll, Release: seconds));
    /// <summary>Immediate neutral state (no ramps), e.g. emergency stop or track change.</summary>
    public void Kill() => _cmds.Enqueue(new DistortionCommand(DistortionOp.Kill));

    // ------------------------------------------------------------------ audio thread

    /// <summary>Pulls input as needed and writes <paramref name="frames"/> processed frames. Audio thread only.</summary>
    public void Process(IStereoInput input, float[] outL, float[] outR, int frames)
    {
        while (_cmds.TryDequeue(out var c)) Apply(c);
        var p = Params;
        var maxSemis = p.MaxPitchSemitones;
        var slowdown = p.SlowdownFactor;
        var pitchPreserving = p.PitchPreserving;
        if (!_primed) Prime(input);

        var activity = 0f;
        var mask = 0;
        for (var f = 0; f < frames; f++)
        {
            // ---- envelopes
            for (var k = 0; k < _env.Length; k++)
            {
                ref var e = ref _env[k];
                if (e.Value <= 0 && e.Target <= 0) continue;
                if (_frame >= e.HoldUntil) e.Target = 0;
                e.Value = e.Value < e.Target ? MathF.Min(e.Target, e.Value + e.Up) : MathF.Max(e.Target, e.Value - e.Down);
                if (e.Value > activity) activity = e.Value;
                if (e.Value > 0) mask |= 1 << k;
            }
            var dTime = _env[(int)DistortionKind.TimeDilation].Value;

            // ---- time / pitch
            _sweepPhase += 2 * MathF.PI * 0.35f / _sr;
            if (_sweepPhase > 2 * MathF.PI) _sweepPhase -= 2 * MathF.PI;
            if (--_microTimer <= 0) { _microTimer = (int)(0.12f * _sr); _microTarget = _rng.Next() * 0.35f; }
            _micro += (_microTarget - _micro) * 0.0006f;
            var semis = maxSemis * (_env[(int)DistortionKind.PitchRise].Value - _env[(int)DistortionKind.PitchDrop].Value
                                    + _env[(int)DistortionKind.PitchSweep].Value * MathF.Sin(_sweepPhase)
                                    + _env[(int)DistortionKind.MicroPitch].Value * _micro);
            var timeRate = 1f - (1f - slowdown) * dTime;
            var pitch = (pitchPreserving ? 1f : timeRate) * (semis == 0 ? 1f : MathF.Pow(2f, semis / 12f));

            EnsureInput(input, _anchor + Lookahead);
            if (++_sinceSpawn >= Half) { Spawn(timeRate, pitch); _sinceSpawn = 0; }
            float l = 0, r = 0;
            for (var g = 0; g < 2; g++)
            {
                ref var gr = ref _grains[g];
                if (!gr.Active) continue;
                if (gr.Age >= GrainFrames) { gr.Active = false; continue; }
                var w = _window[gr.Age];
                l += Hermite(_hl, gr.Pos) * w;
                r += Hermite(_hr, gr.Pos) * w;
                gr.Pos += pitch;
                gr.Age++;
            }
            _anchor += timeRate;
            _outSincePrime++;

            // ---- stutter
            Stutter(ref l, ref r, _env[(int)DistortionKind.Stutter].Value, p);
            // ---- bitcrush
            var dC = _env[(int)DistortionKind.Bitcrush].Value;
            if (dC > 0.001f)
            {
                if ((_frame & 63) == 0) _quant = MathF.Pow(2f, 15f - (15f - (p.BitDepth - 1)) * dC);
                _holdAcc += 1;
                var ds = 1 + (p.DownsampleFactor - 1) * dC;
                if (_holdAcc >= ds)
                {
                    _holdAcc -= ds;
                    _heldL = MathF.Round(l * _quant) / _quant;
                    _heldR = MathF.Round(r * _quant) / _quant;
                }
                l += (_heldL - l) * dC;
                r += (_heldR - r) * dC;
            }
            // ---- dropout
            var dD = _env[(int)DistortionKind.Dropout].Value;
            if (dD > 0.001f)
            {
                if (--_gateRemaining <= 0)
                {
                    _gateOpen = !_gateOpen;
                    var ms = _gateOpen ? p.DropoutMs * (0.4f + 1.2f * _rng.Unit()) : p.DropoutMs * (0.25f + 0.75f * _rng.Unit());
                    _gateRemaining = Math.Max(48, (int)(ms * _sr / 1000));
                }
            }
            else { _gateOpen = true; _gateRemaining = 0; }
            _gateSm += ((_gateOpen ? 1f : 0f) - _gateSm) * 0.006f; // ≈4 ms: no clicks
            var gate = 1f - dD * (1f - _gateSm) * 0.97f;
            l *= gate; r *= gate;
            // ---- stereo desync / sweep
            Stereo(ref l, ref r, _env[(int)DistortionKind.StereoDesync].Value, _env[(int)DistortionKind.StereoSweep].Value, p);
            // ---- saturation + filter modulation
            var dS = _env[(int)DistortionKind.Saturation].Value;
            if (dS > 0.001f)
            {
                var g = MathF.Pow(10f, p.DriveDb * dS / 20f);
                var comp = 1f / MathF.Sqrt(g);
                var sl = MathF.Tanh(l * g) * comp;
                var sr = MathF.Tanh(r * g) * comp;
                _lfo3 += 2 * MathF.PI * 0.7f / _sr;
                if (_lfo3 > 2 * MathF.PI) _lfo3 -= 2 * MathF.PI;
                var cutoff = 9000f - 7800f * dS * (0.5f + 0.5f * MathF.Sin(_lfo3));
                _svfL.Process(sl, cutoff, 1.4f);
                _svfR.Process(sr, cutoff, 1.4f);
                sl += (_svfL.Low - sl) * 0.6f * dS;
                sr += (_svfR.Low - sr) * 0.6f * dS;
                l += (sl - l) * dS;
                r += (sr - r) * dS;
            }
            // ---- echo (short delayed fragments)
            var dE = _env[(int)DistortionKind.Echo].Value;
            var ed = (int)(0.19f * _sr);
            var ri = (_echoW - ed + _echoL.Length) % _echoL.Length;
            var el = _echoL[ri];
            var er = _echoR[ri];
            _echoL[_echoW] = l * dE + el * 0.42f;
            _echoR[_echoW] = r * dE + er * 0.42f;
            _echoW = (_echoW + 1) % _echoL.Length;
            l += el * 0.6f;
            r += er * 0.6f;

            if (!float.IsFinite(l) || !float.IsFinite(r)) { l = r = 0; ResetState(); }
            outL[f] = l;
            outR[f] = r;
            _frame++;
        }
        _activity = activity;
        _activeMask = mask;
    }

    private void Apply(DistortionCommand c)
    {
        switch (c.Op)
        {
            case DistortionOp.Kill:
                ResetState();
                break;
            case DistortionOp.ResetStream:
                _primed = false;
                break;
            case DistortionOp.RecoverAll:
                for (var k = 0; k < _env.Length; k++) BeginRelease(ref _env[k], c.Release);
                break;
            case DistortionOp.Release:
                BeginRelease(ref _env[(int)c.Kind], c.Release);
                break;
            case DistortionOp.Trigger:
            {
                ref var e = ref _env[(int)c.Kind];
                var depth = Math.Clamp(c.Depth, 0, 1);
                e.Target = MathF.Max(depth, e.Target);
                e.Up = MathF.Max(1e-6f, MathF.Max(0, e.Target - e.Value) / MathF.Max(1, Math.Max(0.003f, c.Attack) * _sr));
                e.Down = MathF.Max(1e-6f, MathF.Max(e.Target, e.Value) / MathF.Max(1, Math.Max(0.01f, c.Release) * _sr));
                e.HoldUntil = Math.Max(e.HoldUntil, _frame + (long)((Math.Max(0.003f, c.Attack) + Math.Max(0, c.Hold)) * _sr));
                break;
            }
        }
    }

    private void BeginRelease(ref Env e, float seconds)
    {
        if (e.Value <= 0 && e.Target <= 0) return;
        e.Target = 0;
        e.HoldUntil = _frame;
        e.Down = MathF.Max(1e-6f, e.Value / MathF.Max(1, Math.Max(0.01f, seconds) * _sr));
    }

    private void ResetState()
    {
        for (var k = 0; k < _env.Length; k++) _env[k] = default;
        _stuttering = false;
        _stutterWet = 0;
        _gateOpen = true;
        _gateSm = 1;
        _dlySm = 0;
        Array.Clear(_echoL); Array.Clear(_echoR);
        Array.Clear(_dlyL); Array.Clear(_dlyR);
        _svfL = default; _svfR = default;
        _activity = 0;
        _activeMask = 0;
        _primed = false; // the next block restarts the time engine on fresh input (no stale history, no lag)
    }

    /// <summary>Drops the history and restarts the time engine on new input (track change, seek, emergency).</summary>
    public void ResetStream() => _cmds.Enqueue(new DistortionCommand(DistortionOp.ResetStream));

    private void Prime(IStereoInput input)
    {
        _written = 0;
        _anchor = 0;
        _outSincePrime = 0;
        EnsureInput(input, Lookahead);
        _grains[0] = new Grain { Pos = 0, Age = Half, Active = true };
        _grains[1] = default;
        _sinceSpawn = Half - 1;
        _primed = true;
    }

    private void EnsureInput(IStereoInput input, double needed)
    {
        while (_written < needed)
        {
            input.ReadFrame(out var l, out var r);
            var i = (int)(_written & HistoryMask);
            _hl[i] = l;
            _hr[i] = r;
            _written++;
        }
    }

    private void Spawn(float timeRate, float pitch)
    {
        var slot = _grains[0].Active && _grains[0].Age < GrainFrames ? 1 : 0;
        if (_grains[slot].Active && _grains[slot].Age < GrainFrames) slot = _grains[0].Age >= _grains[1].Age ? 0 : 1;
        var other = 1 - slot;
        var start = _anchor + (timeRate - pitch) * Half;
        if (MathF.Abs(timeRate - pitch) > 0.02f && _grains[other].Active) start += Align(start, _grains[other].Pos, pitch);
        // Keep the grain inside the history that exists (it must not read the future or overwritten past).
        var maxStart = _written - 4 - pitch * GrainFrames;
        var minStart = _written - HistoryFrames + 8;
        start = Math.Clamp(start, minStart, Math.Max(minStart, maxStart));
        _grains[slot] = new Grain { Pos = start, Age = 0, Active = true };
    }

    /// <summary>WSOLA: offset (±8 ms) that best continues the waveform the other grain is about to play.</summary>
    private double Align(double candidate, double reference, float speed)
    {
        const int search = 384, step = 4, len = 256, lenStep = 2;
        var best = 0;
        var bestScore = float.NegativeInfinity;
        for (var d = -search; d <= search; d += step)
        {
            float dot = 0, energy = 1e-6f;
            for (var i = 0; i < len; i += lenStep)
            {
                var a = Mono(candidate + d + speed * i);
                var b = Mono(reference + speed * i);
                dot += a * b;
                energy += a * a;
            }
            var score = dot / MathF.Sqrt(energy);
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return best;
    }

    private float Mono(double pos)
    {
        var i = (int)((long)Math.Floor(pos) & HistoryMask);
        return _hl[i] + _hr[i];
    }

    private static float Hermite(float[] h, double pos)
    {
        var fl = Math.Floor(pos);
        var i = (long)fl;
        var t = (float)(pos - fl);
        var y1 = h[i & HistoryMask];
        if (t == 0) return y1;
        var y0 = h[(i - 1) & HistoryMask];
        var y2 = h[(i + 1) & HistoryMask];
        var y3 = h[(i + 2) & HistoryMask];
        var c1 = 0.5f * (y2 - y0);
        var c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3;
        var c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
        return ((c3 * t + c2) * t + c1) * t + y1;
    }

    private void Stutter(ref float l, ref float r, float depth, DistortionParams p)
    {
        if (!_stuttering)
        {
            _capL[_capW] = l;
            _capR[_capW] = r;
            _capW = (_capW + 1) & (_capL.Length - 1);
            if (_stutterCooldown > 0) _stutterCooldown--;
            else if (depth > 0.05f)
            {
                var window = (int)(p.StutterLengthMs * _sr / 1000);
                if (_rng.Unit() < p.StutterDensity)
                {
                    var variation = _rng.Unit();
                    _sliceLen = Math.Clamp((int)(window * (variation < 0.33f ? 0.5f : variation < 0.66f ? 0.75f : 1f)), 256, _capL.Length / 2);
                    _sliceStart = (_capW - _sliceLen) & (_capL.Length - 1);
                    _slicePos = 0;
                    _repeatsLeft = Math.Max(1, p.StutterRepeats);
                    _stuttering = true;
                }
                else _stutterCooldown = window;
            }
        }
        var wetTarget = _stuttering ? depth : 0f;
        _stutterWet += (wetTarget - _stutterWet) * 0.005f;
        if (!_stuttering) { if (_stutterWet < 1e-4f) return; }
        float sl = 0, sr = 0;
        if (_stuttering)
        {
            var i = (_sliceStart + _slicePos) & (_capL.Length - 1);
            const int ramp = 120; // 2.5 ms edges: no clicks at slice boundaries
            var edge = Math.Min(1f, Math.Min(_slicePos, _sliceLen - 1 - _slicePos) / (float)ramp);
            sl = _capL[i] * edge;
            sr = _capR[i] * edge;
            if (++_slicePos >= _sliceLen)
            {
                _slicePos = 0;
                if (--_repeatsLeft <= 0 || depth < 0.02f)
                {
                    _stuttering = false;
                    _stutterCooldown = _sliceLen * 2;
                }
            }
        }
        l += (sl - l) * _stutterWet;
        r += (sr - r) * _stutterWet;
    }

    private void Stereo(ref float l, ref float r, float desync, float sweep, DistortionParams p)
    {
        var target = desync * p.StereoDelayMs * _sr / 1000f;
        _dlySm += (target - _dlySm) * 0.0008f; // slow glide: no pitch-warble zipper
        _dlyL[_dlyW] = l;
        _dlyR[_dlyW] = r;
        if (_dlySm > 0.05f)
        {
            var pos = _dlyW - _dlySm;
            var fl = MathF.Floor(pos);
            var t = pos - fl;
            var i0 = ((int)fl + _dlyR.Length) & (_dlyR.Length - 1);
            var i1 = (i0 + 1) & (_dlyR.Length - 1);
            r = _dlyR[i0] + (_dlyR[i1] - _dlyR[i0]) * t;
        }
        _dlyW = (_dlyW + 1) & (_dlyL.Length - 1);
        if (desync > 0.001f)
        {
            _lfo1 += 2 * MathF.PI * 0.23f / _sr;
            if (_lfo1 > 2 * MathF.PI) _lfo1 -= 2 * MathF.PI;
            var m = (l + r) * 0.5f;
            var s = (l - r) * 0.5f * (1 + 0.5f * desync * MathF.Sin(_lfo1));
            l = m + s;
            r = m - s;
        }
        if (sweep > 0.001f)
        {
            _lfo2 += 2 * MathF.PI * 0.5f / _sr;
            if (_lfo2 > 2 * MathF.PI) _lfo2 -= 2 * MathF.PI;
            var pan = sweep * 0.7f * MathF.Sin(_lfo2);
            var a = (pan + 1) * MathF.PI / 4;
            l *= MathF.Cos(a) * 1.41421356f;
            r *= MathF.Sin(a) * 1.41421356f;
        }
    }
}
