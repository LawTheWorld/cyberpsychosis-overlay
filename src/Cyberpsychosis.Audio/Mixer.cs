using System.Collections.Concurrent;

namespace Cyberpsychosis.Audio;

/// <summary>
/// Real-time mixer pulled by the audio device callback (<see cref="Read"/>). All control happens through a
/// command queue processed at the start of each block, so the callback never locks, allocates or does IO.
/// Signal chain per voice: linear-interpolated resampling (pitch variation) → fade → gain × category gain →
/// constant-power pan. Master: smoothed gain → pause ramp → soft-knee compressor → tanh ceiling, which
/// guarantees |output| ≤ <see cref="AudioFormat.Ceiling"/> no matter how many voices overlap.
/// </summary>
public sealed class Mixer
{
    public const int MaxVoiceSlots = 24;

    private struct Voice
    {
        public float[]? Data;
        public double Pos;
        public float Rate, Gain, PanL, PanR, Fade, FadeStep;
        public bool Loop;
        public int Handle, Priority;
        public long Order;
        public AudioCategory Category;
    }

    private enum CmdKind { Play, StopHandle, StopAll, Kill, Pause, Resume }

    private readonly record struct Cmd(CmdKind Kind, float[]? Data = null, float Rate = 1, float Gain = 1, float Pan = 0, bool Loop = false,
                                       int Handle = 0, AudioCategory Category = AudioCategory.Glitch, int Priority = 0, float FadeMs = 0);

    private readonly Voice[] _voices = new Voice[MaxVoiceSlots];
    private readonly ConcurrentQueue<Cmd> _cmds = new();
    private readonly float[] _categoryGain = Enumerable.Repeat(1f, Enum.GetValues<AudioCategory>().Length).ToArray();
    private long _order;
    private float _masterCur;
    private volatile float _masterTarget;
    private float _pauseGain = 1;
    private bool _paused;
    private float _env;
    private volatile int _maxVoices = 10;
    private volatile int _active;
    private volatile float _peak;
    private volatile bool _killed;

    /// <summary>Threshold where the compressor starts (linear).</summary>
    public const float Knee = 0.6f;

    public float MasterGain { get => _masterTarget; set => _masterTarget = float.IsFinite(value) ? Math.Clamp(value, 0, 2) : 0; }
    public int MaxVoices { get => _maxVoices; set => _maxVoices = Math.Clamp(value, 1, MaxVoiceSlots); }
    public int ActiveVoices => _active;
    /// <summary>Peak of the last block after limiting (0..1), for meters.</summary>
    public float Peak => _peak;
    public bool IsPaused => _paused;

    public void SetCategoryGain(AudioCategory c, float gain) => Volatile.Write(ref _categoryGain[(int)c], float.IsFinite(gain) ? Math.Clamp(gain, 0, 2) : 1);

    public void Play(float[] data, float rate, float gain, float pan, bool loop, int handle, AudioCategory category, int priority)
        => _cmds.Enqueue(new Cmd(CmdKind.Play, data, rate, gain, pan, loop, handle, category, priority));
    public void Stop(int handle, float fadeMs = 60) => _cmds.Enqueue(new Cmd(CmdKind.StopHandle, Handle: handle, FadeMs: fadeMs));
    public void StopAll(float fadeMs = 40) => _cmds.Enqueue(new Cmd(CmdKind.StopAll, FadeMs: fadeMs));
    public void Pause() => _cmds.Enqueue(new Cmd(CmdKind.Pause));
    public void Resume() => _cmds.Enqueue(new Cmd(CmdKind.Resume));

    /// <summary>Emergency silence: the very next block is silent and every voice is gone. Thread-safe.</summary>
    public void Kill()
    {
        _killed = true;
        while (_cmds.TryDequeue(out _)) { }
        _cmds.Enqueue(new Cmd(CmdKind.Kill));
    }

    /// <summary>Fills <paramref name="count"/> interleaved stereo floats. Audio thread only.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        while (_cmds.TryDequeue(out var c)) Apply(c);
        var frames = count / 2;
        if (_killed)
        {
            Array.Clear(buffer, offset, count);
            _peak = 0;
            return count;
        }
        var sr = (float)AudioFormat.SampleRate;
        var masterStep = 1f / (0.03f * sr);   // 30 ms master ramp: no zipper noise
        var pauseStep = 1f / (0.08f * sr);    // 80 ms pause fade
        var release = MathF.Exp(-1f / (0.15f * sr));
        var peak = 0f;
        var active = 0;
        for (var f = 0; f < frames; f++)
        {
            float l = 0, r = 0;
            if (!_paused || _pauseGain > 0)
            {
                for (var v = 0; v < MaxVoiceSlots; v++)
                {
                    ref var vo = ref _voices[v];
                    var d = vo.Data;
                    if (d is null) continue;
                    var i0 = (int)vo.Pos;
                    if (i0 >= d.Length - 1)
                    {
                        if (vo.Loop && d.Length > 2) { vo.Pos -= d.Length - 1; i0 = (int)vo.Pos; }
                        else { vo.Data = null; continue; }
                    }
                    var frac = (float)(vo.Pos - i0);
                    var s = d[i0] + (d[i0 + 1] - d[i0]) * frac;
                    vo.Fade = Math.Clamp(vo.Fade + vo.FadeStep, 0, 1);
                    if (vo.FadeStep < 0 && vo.Fade <= 0) { vo.Data = null; continue; }
                    s *= vo.Gain * vo.Fade * _categoryGain[(int)vo.Category];
                    l += s * vo.PanL;
                    r += s * vo.PanR;
                    if (!_paused) vo.Pos += vo.Rate;
                }
            }
            _masterCur += Math.Clamp(_masterTarget - _masterCur, -masterStep, masterStep);
            _pauseGain = Math.Clamp(_pauseGain + (_paused ? -pauseStep : pauseStep), 0, 1);
            var g = _masterCur * _pauseGain;
            l *= g; r *= g;
            // Soft-knee compressor (instant attack, 150 ms release) …
            var p = MathF.Max(MathF.Abs(l), MathF.Abs(r));
            _env = p > _env ? p : _env * release + p * (1 - release);
            if (_env > Knee)
            {
                var target = Knee + (_env - Knee) * 0.25f;
                var cg = target / _env;
                l *= cg; r *= cg;
            }
            // … then a tanh ceiling: |out| ≤ Ceiling always (float tanh saturates at exactly 1).
            l = AudioFormat.Ceiling * MathF.Tanh(l / AudioFormat.Ceiling);
            r = AudioFormat.Ceiling * MathF.Tanh(r / AudioFormat.Ceiling);
            buffer[offset + 2 * f] = l;
            buffer[offset + 2 * f + 1] = r;
            peak = MathF.Max(peak, MathF.Max(MathF.Abs(l), MathF.Abs(r)));
        }
        for (var v = 0; v < MaxVoiceSlots; v++) if (_voices[v].Data is not null) active++;
        _active = active;
        _peak = peak;
        return count;
    }

    private void Apply(Cmd c)
    {
        var sr = (float)AudioFormat.SampleRate;
        switch (c.Kind)
        {
            case CmdKind.Kill:
                for (var i = 0; i < MaxVoiceSlots; i++) _voices[i].Data = null;
                _killed = false; // later commands may play again (after an explicit restart)
                _env = 0;
                break;
            case CmdKind.Pause: _paused = true; break;
            case CmdKind.Resume: _paused = false; break;
            case CmdKind.StopAll:
                for (var i = 0; i < MaxVoiceSlots; i++)
                    if (_voices[i].Data is not null) _voices[i].FadeStep = -1f / MathF.Max(1, c.FadeMs * sr / 1000f);
                break;
            case CmdKind.StopHandle:
                for (var i = 0; i < MaxVoiceSlots; i++)
                    if (_voices[i].Data is not null && _voices[i].Handle == c.Handle) _voices[i].FadeStep = -1f / MathF.Max(1, c.FadeMs * sr / 1000f);
                break;
            case CmdKind.Play:
            {
                if (c.Data is null || c.Data.Length < 4) break;
                var slot = PickSlot(c.Priority);
                if (slot < 0) break; // every voice is busy with higher-priority sounds: drop, never queue
                var pan = Math.Clamp(c.Pan, -1, 1);
                var a = (pan + 1) * MathF.PI / 4;
                _voices[slot] = new Voice
                {
                    Data = c.Data, Pos = 0, Rate = Math.Clamp(c.Rate, 0.25f, 4f), Gain = c.Gain,
                    PanL = MathF.Cos(a), PanR = MathF.Sin(a), Fade = c.Loop ? 0 : 1, FadeStep = c.Loop ? 1f / (0.25f * sr) : 0,
                    Loop = c.Loop, Handle = c.Handle, Priority = c.Priority, Order = ++_order, Category = c.Category,
                };
                break;
            }
        }
    }

    /// <summary>Free slot within the voice cap, else steal the oldest voice of the lowest priority (≤ the new one).</summary>
    private int PickSlot(int priority)
    {
        var used = 0;
        var free = -1;
        for (var i = 0; i < MaxVoiceSlots; i++)
        {
            if (_voices[i].Data is not null) used++;
            else if (free < 0) free = i;
        }
        if (used < _maxVoices && free >= 0) return free;
        var victim = -1;
        for (var i = 0; i < MaxVoiceSlots; i++)
        {
            ref var v = ref _voices[i];
            if (v.Data is null || v.Loop || v.Priority > priority) continue;
            if (victim < 0 || v.Priority < _voices[victim].Priority || (v.Priority == _voices[victim].Priority && v.Order < _voices[victim].Order)) victim = i;
        }
        return victim;
    }
}
