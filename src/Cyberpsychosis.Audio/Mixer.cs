using System.Collections.Concurrent;
using Cyberpsychosis.Audio.Processing;

namespace Cyberpsychosis.Audio;

/// <summary>
/// Real-time mixer pulled by the audio device callback (<see cref="Read"/>). All control happens through a
/// command queue processed at the start of each block, so the callback never locks, allocates or does IO.
/// Signal chain per voice: linear-interpolated resampling (pitch variation) → fade → gain × category gain →
/// constant-power pan. Master: smoothed gain → pause ramp → soft-knee compressor → tanh ceiling, which
/// guarantees |output| ≤ <see cref="AudioFormat.Ceiling"/> no matter how many voices overlap.
/// <para>
/// Buses: effect voices (× <see cref="EffectsGain"/>), the user-music bus and the adaptive-ambience bus (each an
/// <see cref="IBusSource"/> rendered per block). Ambience is ducked under loud music by an envelope follower and can be
/// lifted during episodes. Every bus goes through the same master ramp, pause fade and limiter; buses are frozen while
/// paused and silenced by <see cref="Kill"/>.
/// </para>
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
    // buses
    private const int Chunk = 2048;
    private readonly float[] _mL = new float[Chunk], _mR = new float[Chunk], _aL = new float[Chunk], _aR = new float[Chunk];
    private volatile IBusSource? _music, _ambient;
    private volatile float _musicTarget, _ambientTarget, _effectsTarget = 1, _ducking = 0.5f, _boostTarget = 1;
    private float _musicCur, _ambientCur, _effectsCur = 1, _boostCur = 1, _duckEnv;
    // Runtime automation (reactive volume, takeovers, Sandevistan): multiplies the slider gains, smoothed (~30 ms).
    private volatile float _musicModTarget = 1, _ambientModTarget = 1;
    private float _musicModCur = 1, _ambientModCur = 1;
    private volatile float _musicPeak, _ambientPeak, _duckGain = 1;

    /// <summary>Threshold where the compressor starts (linear).</summary>
    public const float Knee = 0.6f;

    public float MasterGain { get => _masterTarget; set => _masterTarget = float.IsFinite(value) ? Math.Clamp(value, 0, 2) : 0; }
    public int MaxVoices { get => _maxVoices; set => _maxVoices = Math.Clamp(value, 1, MaxVoiceSlots); }
    public int ActiveVoices => _active;
    /// <summary>Peak of the last block after limiting (0..1), for meters.</summary>
    public float Peak => _peak;
    public bool IsPaused => _paused;

    public IBusSource? MusicBus { get => _music; set => _music = value; }
    public IBusSource? AmbientBus { get => _ambient; set => _ambient = value; }
    /// <summary>User-music bus gain 0..1 (0 = bus not rendered: the song does not advance).</summary>
    public float MusicGain { get => _musicTarget; set => _musicTarget = Finite(value, 0, 1); }
    /// <summary>Ambience bus gain 0..1.5 (0 = bus not rendered).</summary>
    public float AmbientGain { get => _ambientTarget; set => _ambientTarget = Finite(value, 0, 1.5f); }
    /// <summary>Effect-voice bus gain 0..1.5.</summary>
    public float EffectsGain { get => _effectsTarget; set => _effectsTarget = Finite(value, 0, 1.5f); }
    /// <summary>Ducking depth 0..1: at full music level the ambience drops by up to 12 dB × depth.</summary>
    public float Ducking { get => _ducking; set => _ducking = Finite(value, 0, 1); }
    /// <summary>Runtime music modifier 0..1.5 (× <see cref="MusicGain"/>). Never changes the slider; the bus keeps rendering
    /// (the song keeps advancing) even at 0, so a takeover or dip never pauses or restarts the music.</summary>
    public float MusicModifier { get => _musicModTarget; set => _musicModTarget = Finite(value, 0, 1.5f, 1); }
    /// <summary>Runtime ambience modifier 0..1 (× <see cref="AmbientGain"/>): 0 while a takeover's spotlight is on.</summary>
    public float AmbientModifier { get => _ambientModTarget; set => _ambientModTarget = Finite(value, 0, 1.5f, 1); }
    /// <summary>Smoothed modifiers actually applied (for meters/tests).</summary>
    public float MusicModifierApplied => _musicModCur;
    public float AmbientModifierApplied => _ambientModCur;
    /// <summary>Temporary ambience lift (linear, 1..2), smoothed over ~1 s.</summary>
    public float AmbientBoost { get => _boostTarget; set => _boostTarget = Finite(value, 1, 2); }
    public float MusicPeak => _musicPeak;
    public float AmbientPeak => _ambientPeak;
    /// <summary>Current ambience duck gain (1 = not ducked).</summary>
    public float DuckGain => _duckGain;

    private static float Finite(float v, float lo, float hi) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : lo;
    private static float Finite(float v, float lo, float hi, float fallback) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;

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
        var busStep = 1f / (0.05f * sr);      // 50 ms bus ramps
        var boostStep = 1f / (1.0f * sr);
        var modK = 1f - MathF.Exp(-1f / (0.03f * sr)); // one-pole, ~30 ms: control ticks (20 Hz) become smooth curves
        var release = MathF.Exp(-1f / (0.15f * sr));
        var duckAttack = 1f - MathF.Exp(-1f / (0.01f * sr));
        var duckRelease = 1f - MathF.Exp(-1f / (0.4f * sr));
        var peak = 0f;
        float musicPeak = 0, ambientPeak = 0;
        var music = _music;
        var ambient = _ambient;
        for (var c0 = 0; c0 < frames; c0 += Chunk)
        {
            var n = Math.Min(Chunk, frames - c0);
            var running = !_paused || _pauseGain > 0;
            var musicOn = running && music is not null && (_musicTarget > 0 || _musicCur > 0);
            var ambientOn = running && ambient is not null && (_ambientTarget > 0 || _ambientCur > 0);
            if (musicOn) music!.Render(_mL, _mR, n);
            if (ambientOn) ambient!.Render(_aL, _aR, n);
            for (var k = 0; k < n; k++)
            {
                var f = c0 + k;
                float l = 0, r = 0;
                if (running)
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
                _effectsCur += Math.Clamp(_effectsTarget - _effectsCur, -busStep, busStep);
                l *= _effectsCur; r *= _effectsCur;
                if (musicOn)
                {
                    _musicCur += Math.Clamp(_musicTarget - _musicCur, -busStep, busStep);
                    _musicModCur += (_musicModTarget - _musicModCur) * modK;
                    var mg = _musicCur * _musicModCur;
                    var ml = _mL[k] * mg;
                    var mr = _mR[k] * mg;
                    var mp = MathF.Max(MathF.Abs(ml), MathF.Abs(mr));
                    _duckEnv += (mp - _duckEnv) * (mp > _duckEnv ? duckAttack : duckRelease);
                    if (mp > musicPeak) musicPeak = mp;
                    l += ml; r += mr;
                }
                else { _musicCur = Math.Max(0, _musicCur - busStep); _duckEnv *= 1 - duckRelease; }
                if (ambientOn)
                {
                    _ambientCur += Math.Clamp(_ambientTarget - _ambientCur, -busStep, busStep);
                    _boostCur += Math.Clamp(_boostTarget - _boostCur, -boostStep, boostStep);
                    var duck = 1f - _ducking * 0.75f * MathF.Min(1f, _duckEnv / 0.3f);
                    _ambientModCur += (_ambientModTarget - _ambientModCur) * modK;
                    var g = _ambientCur * _boostCur * duck * _ambientModCur;
                    var al = _aL[k] * g;
                    var ar = _aR[k] * g;
                    var ap = MathF.Max(MathF.Abs(al), MathF.Abs(ar));
                    if (ap > ambientPeak) ambientPeak = ap;
                    l += al; r += ar;
                    _duckGain = duck;
                }
                else _ambientCur = Math.Max(0, _ambientCur - busStep);
                _masterCur += Math.Clamp(_masterTarget - _masterCur, -masterStep, masterStep);
                _pauseGain = Math.Clamp(_pauseGain + (_paused ? -pauseStep : pauseStep), 0, 1);
                var gm = _masterCur * _pauseGain;
                l *= gm; r *= gm;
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
                if (!float.IsFinite(l) || !float.IsFinite(r)) { l = r = 0; _env = 0; }
                buffer[offset + 2 * f] = l;
                buffer[offset + 2 * f + 1] = r;
                peak = MathF.Max(peak, MathF.Max(MathF.Abs(l), MathF.Abs(r)));
            }
        }
        var active = 0;
        for (var v = 0; v < MaxVoiceSlots; v++) if (_voices[v].Data is not null) active++;
        _active = active;
        _peak = peak;
        _musicPeak = musicPeak;
        _ambientPeak = ambientPeak;
        return count;
    }

    private void Apply(Cmd c)
    {
        var sr = (float)AudioFormat.SampleRate;
        switch (c.Kind)
        {
            case CmdKind.Kill:
                for (var i = 0; i < MaxVoiceSlots; i++) _voices[i].Data = null;
                _music?.Kill();
                _ambient?.Kill();
                _musicCur = _ambientCur = 0;
                _musicTarget = _ambientTarget = 0; // nothing resumes until the host sets the buses again
                _musicModCur = _ambientModCur = 1;
                _musicModTarget = _ambientModTarget = 1;
                _duckEnv = 0;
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
