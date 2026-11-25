using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Audio.Processing;

/// <summary>Source priorities: higher wins a conflict; equal or lower requests are dropped while a higher one holds.</summary>
public enum DistortionPriority { Effect = 1, Event = 2, Episode = 3, Sandevistan = 4, Preview = 5 }

/// <summary>
/// The single place where visual moments become music/ambience distortion. Called on the control side (the render
/// thread's audio sink or the UI); it only enqueues commands for the processors, so it never blocks the audio thread.
/// <list type="bullet">
/// <item>Mappings are configurable per visual source (effect id, "sandevistan", "episode", "event"); defaults below.</item>
/// <item>Time and pitch processors share one engine (<see cref="IsTimePitch"/>): only one source owns it at a time, and
/// a higher priority (Sandevistan &gt; episode &gt; director event &gt; ordinary effect) takes it over — lower requests are
/// dropped, never queued.</item>
/// <item>At most <see cref="MusicDistortionSettings.MaxConcurrent"/> processors run together; ordinary effects also obey a
/// global cooldown, so dense visual activity cannot turn the music into noise.</item>
/// <item>The ambience receives the compatible subset (no stutter or pure pitch moves) scaled by its own amount.</item>
/// <item>Every end — episode end, stabilisation, Sandevistan collapse, stop — is a coordinated temporal recovery.</item>
/// </list>
/// </summary>
public sealed class AudioCoordinator
{
    private static readonly int KindCount = Enum.GetValues<DistortionKind>().Length;

    /// <summary>Default visual → processor mapping (the brief's suggestions plus the related advanced effects).</summary>
    public static readonly IReadOnlyDictionary<string, DistortionKind[]> DefaultMappings = new Dictionary<string, DistortionKind[]>(StringComparer.Ordinal)
    {
        ["reality-desync"] = [DistortionKind.StereoDesync, DistortionKind.MicroPitch],
        ["frame-collapse"] = [DistortionKind.Stutter, DistortionKind.Dropout],
        ["neural-fracture"] = [DistortionKind.Saturation, DistortionKind.Dropout],
        ["optical-overload"] = [DistortionKind.Saturation, DistortionKind.Dropout],
        ["chromatic-shockwave"] = [DistortionKind.StereoSweep],
        ["temporal-echo"] = [DistortionKind.Echo],
        ["false-window-echo"] = [DistortionKind.Echo],
        ["signal-decay"] = [DistortionKind.Bitcrush, DistortionKind.Dropout],
        ["data-rot"] = [DistortionKind.Bitcrush],
        ["signal-cascade"] = [DistortionKind.Bitcrush, DistortionKind.Stutter],
        ["temporal-stutter"] = [DistortionKind.Stutter],
        ["frame-dislocation"] = [DistortionKind.StereoDesync],
        ["neural-static-storm"] = [DistortionKind.Saturation],
        ["perception-collapse"] = [DistortionKind.PitchDrop, DistortionKind.Saturation],
        ["reality-shatter"] = [DistortionKind.Stutter, DistortionKind.StereoDesync],
        ["cyberware-feedback"] = [DistortionKind.PitchSweep],
        ["digital-afterburn"] = [DistortionKind.Saturation],
        [SandevistanSource] = [DistortionKind.TimeDilation],
        [EpisodeSource] = [DistortionKind.Saturation, DistortionKind.Stutter, DistortionKind.Dropout, DistortionKind.MicroPitch],
        [EventSource] = [DistortionKind.Saturation, DistortionKind.Dropout],
    };

    public const string SandevistanSource = "sandevistan";
    public const string EpisodeSource = "episode";
    public const string EventSource = "event";

    /// <summary>Per-processor timing for ordinary (effect) triggers: attack, hold, release in seconds, and depth.</summary>
    private static readonly (float Attack, float Hold, float Release, float Depth)[] Shape =
    [
        (0.35f, 1.2f, 0.9f, 0.6f),  // TimeDilation
        (0.25f, 0.8f, 0.6f, 0.8f),  // PitchDrop
        (0.25f, 0.8f, 0.6f, 0.8f),  // PitchRise
        (0.3f, 2.0f, 0.8f, 0.9f),   // PitchSweep
        (0.2f, 1.5f, 0.6f, 1.0f),   // MicroPitch
        (0.01f, 0.6f, 0.15f, 1.0f), // Stutter
        (0.08f, 1.0f, 0.6f, 0.9f),  // Bitcrush
        (0.02f, 0.5f, 0.2f, 0.9f),  // Dropout
        (0.15f, 1.2f, 0.8f, 1.0f),  // StereoDesync
        (0.3f, 1.8f, 0.9f, 1.0f),   // StereoSweep
        (0.3f, 1.2f, 0.8f, 0.8f),   // Saturation
        (0.05f, 1.0f, 1.2f, 0.9f),  // Echo
    ];

    private readonly IAudioClock _clock;
    private readonly Action<DistortionCommand> _music;
    private readonly Action<DistortionCommand> _ambient;
    private readonly object _gate = new();
    private readonly double[] _busyUntil = new double[KindCount];
    private readonly DistortionPriority[] _busyPriority = new DistortionPriority[KindCount];
    private readonly List<(double At, DistortionKind Kind, float Depth, float Attack, float Hold, float Release, DistortionPriority Priority)> _staged = new();
    private MusicDistortionSettings _s = new();
    private AudioMode _mode = AudioMode.EffectsOnly;
    private double _lastEffectAt = double.NegativeInfinity;
    private double _boostUntil;
    private bool _sandevistan, _episode;

    public AudioCoordinator(IAudioClock clock, Action<DistortionCommand> music, Action<DistortionCommand> ambient)
    {
        _clock = clock;
        _music = music;
        _ambient = ambient;
    }

    public bool SandevistanActive { get { lock (_gate) return _sandevistan; } }
    public bool EpisodeActive { get { lock (_gate) return _episode; } }
    public string LastEvent { get; private set; } = "";
    public long Triggered { get; private set; }
    public long Dropped { get; private set; }

    /// <summary>Linear ambience lift wanted right now (episodes / director events), 1 = none.</summary>
    public float AmbientBoost(double episodeBoostDb)
    {
        lock (_gate) return _episode || _clock.Now < _boostUntil ? MathF.Pow(10, (float)episodeBoostDb / 20f) : 1f;
    }

    public void Apply(MusicDistortionSettings settings, AudioMode mode)
    {
        lock (_gate)
        {
            _s = settings.Clone().Sanitize();
            _mode = mode;
        }
    }

    public static bool IsTimePitch(DistortionKind k) => k is DistortionKind.TimeDilation or DistortionKind.PitchDrop or DistortionKind.PitchRise
        or DistortionKind.PitchSweep or DistortionKind.MicroPitch;

    /// <summary>Kinds the ambience may receive (time stretch, texture and space — not stutter or pure pitch moves).</summary>
    public static bool AmbientCompatible(DistortionKind k) => k is DistortionKind.TimeDilation or DistortionKind.Bitcrush or DistortionKind.Dropout
        or DistortionKind.StereoDesync or DistortionKind.StereoSweep or DistortionKind.Saturation or DistortionKind.Echo;

    /// <summary>The processors mapped to a visual source (user mapping, else default, else none).</summary>
    public IReadOnlyList<DistortionKind> MappingFor(string source)
    {
        lock (_gate) return Mapping(source);
    }

    private IReadOnlyList<DistortionKind> Mapping(string source)
        => _s.Mappings.TryGetValue(source, out var m) ? m : DefaultMappings.TryGetValue(source, out var d) ? d : Array.Empty<DistortionKind>();

    // ------------------------------------------------------------------ visual moments

    /// <summary>An effect started (render thread). Returns true if it produced any distortion.</summary>
    public bool OnEffect(string effectId)
    {
        lock (_gate)
        {
            if (!Active) return false;
            var now = _clock.Now;
            if (now - _lastEffectAt < _s.CooldownSeconds) return false;
            var map = Mapping(effectId);
            if (map.Count == 0) return false;
            var any = false;
            foreach (var k in map) any |= Fire(k, 1f, null, DistortionPriority.Effect, now);
            if (any) { _lastEffectAt = now; LastEvent = effectId.ToUpperInvariant(); }
            return any;
        }
    }

    /// <summary>A cyberpsychosis episode started: a staged breakdown (one stage every ~1.4 s), ambience lifted until it ends.</summary>
    public void OnEpisodeStarted(int complexity)
    {
        lock (_gate)
        {
            _episode = true;
            if (!Active) return;
            var now = _clock.Now;
            var map = Mapping(EpisodeSource);
            var severity = Math.Clamp(0.55f + 0.15f * complexity, 0.5f, 1f);
            for (var i = 0; i < map.Count; i++)
            {
                var k = map[i];
                // The first stage holds for the whole episode (released by the recovery at its end); later stages are bursts.
                float? hold = i == 0 ? (float)_s.MaxEffectSeconds : null;
                _staged.Add((now + i * 1.4, k, severity, Shape[(int)k].Attack * (i == 0 ? 3 : 1), hold ?? Shape[(int)k].Hold, Shape[(int)k].Release, DistortionPriority.Episode));
            }
            LastEvent = "EPISODE BREAKDOWN";
            Tick();
        }
    }

    public void OnEpisodeEnded()
    {
        lock (_gate)
        {
            if (!_episode) return;
            _episode = false;
            _staged.RemoveAll(s => s.Priority == DistortionPriority.Episode);
            RecoverLocked((float)_s.RecoverySeconds, DistortionPriority.Episode);
            LastEvent = "EPISODE RECOVERY";
        }
    }

    public void OnDirectorEvent()
    {
        lock (_gate)
        {
            var now = _clock.Now;
            _boostUntil = now + 6;
            if (!Active) return;
            var map = Mapping(EventSource);
            for (var i = 0; i < map.Count; i++)
            {
                var k = map[i];
                _staged.Add((now + i * 0.8, k, 0.8f, Shape[(int)k].Attack, Shape[(int)k].Hold, Shape[(int)k].Release, DistortionPriority.Event));
            }
            LastEvent = "DIRECTOR EVENT";
            Tick();
        }
    }

    /// <summary>Sudden stabilisation / timeline recovery: everything below Sandevistan returns to normal.</summary>
    public void OnStabilized()
    {
        lock (_gate)
        {
            _staged.RemoveAll(s => s.Priority < DistortionPriority.Sandevistan);
            RecoverLocked((float)_s.RecoverySeconds * 0.7f, DistortionPriority.Episode);
            LastEvent = "STABILISED";
        }
    }

    /// <summary>Sandevistan engaged: time dilation (and its mapped processors) held until <see cref="OnSandevistanReleased"/>.</summary>
    public void OnSandevistanEngaged()
    {
        lock (_gate)
        {
            if (_sandevistan) return;
            _sandevistan = true;
            if (!Active) return;
            var now = _clock.Now;
            foreach (var k in Mapping(SandevistanSource))
                Fire(k, 1f, (float)_s.MaxEffectSeconds, DistortionPriority.Sandevistan, now, attack: (float)_s.TransitionSeconds, release: (float)_s.RecoverySeconds);
            if (!_s.Disabled.Contains(DistortionKind.PitchDrop) && _s.TimeDilation == TimeDilationMode.PitchPreserving
                && Mapping(SandevistanSource).Contains(DistortionKind.TimeDilation))
                Fire(DistortionKind.PitchDrop, 0.35f, (float)_s.MaxEffectSeconds, DistortionPriority.Sandevistan, now, attack: (float)_s.TransitionSeconds, release: (float)_s.RecoverySeconds);
            LastEvent = "SANDEVISTAN — TIME DILATION";
        }
    }

    public void OnSandevistanReleased()
    {
        lock (_gate)
        {
            if (!_sandevistan) return;
            _sandevistan = false;
            RecoverLocked((float)_s.RecoverySeconds, DistortionPriority.Sandevistan);
            LastEvent = "SANDEVISTAN — TEMPORAL RECOVERY";
        }
    }

    /// <summary>Audio Studio preview: one processor at full configured depth, ignoring cooldowns and the mode's bus choice.</summary>
    public void Preview(DistortionKind k)
    {
        lock (_gate)
        {
            var now = _clock.Now;
            var sh = Shape[(int)k];
            var depth = (float)(sh.Depth * Math.Max(0.25, _s.Strength));
            var hold = k == DistortionKind.TimeDilation ? 2.5f : sh.Hold * 1.5f;
            var attack = IsTimePitch(k) ? (float)_s.TransitionSeconds : sh.Attack;
            var release = IsTimePitch(k) ? (float)_s.RecoverySeconds : sh.Release;
            _music(new DistortionCommand(DistortionOp.Trigger, k, depth, attack, hold, release));
            if (AmbientCompatible(k)) _ambient(new DistortionCommand(DistortionOp.Trigger, k, depth * (float)Math.Max(0.5, _s.AmbientAmount), attack, hold, release));
            _busyUntil[(int)k] = now + attack + hold + release;
            _busyPriority[(int)k] = DistortionPriority.Preview;
            LastEvent = "PREVIEW " + k.ToString().ToUpperInvariant();
        }
    }

    /// <summary>Runs staged episode/event stages that are due. Call often (the host ticks it ~20×/s).</summary>
    public void Tick()
    {
        lock (_gate)
        {
            if (_staged.Count == 0) return;
            var now = _clock.Now;
            for (var i = 0; i < _staged.Count; i++)
            {
                var s = _staged[i];
                if (s.At > now) continue;
                _staged.RemoveAt(i--);
                if (Active) Fire(s.Kind, s.Depth, s.Hold, s.Priority, now, s.Attack, s.Release);
            }
        }
    }

    /// <summary>Session stop / pause / mode change: return everything to neutral over <paramref name="seconds"/>.</summary>
    public void RecoverAll(float seconds)
    {
        lock (_gate)
        {
            _staged.Clear();
            _episode = false;
            _sandevistan = false;
            RecoverLocked(seconds, DistortionPriority.Preview);
        }
    }

    /// <summary>Emergency: forget every state; the processors are killed by the mixer.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _staged.Clear();
            _episode = false;
            _sandevistan = false;
            _boostUntil = 0;
            Array.Clear(_busyUntil);
            Array.Clear(_busyPriority);
        }
    }

    // ------------------------------------------------------------------ internals

    private bool Active => _s.Enabled && _s.Strength > 0.001 && (_mode.HasMusic() || _mode.HasAmbience());

    private bool Fire(DistortionKind k, float depthScale, float? hold, DistortionPriority priority, double now, float? attack = null, float? release = null)
    {
        if (_s.Disabled.Contains(k)) return false;
        var idx = (int)k;
        // Conflict rules: the time/pitch engine has one owner; any processor busy with a higher priority keeps it.
        if (IsTimePitch(k))
        {
            for (var j = 0; j < KindCount; j++)
                if (IsTimePitch((DistortionKind)j) && _busyUntil[j] > now && _busyPriority[j] > priority) { Dropped++; return false; }
        }
        else if (_busyUntil[idx] > now && _busyPriority[idx] > priority) { Dropped++; return false; }
        if (priority <= DistortionPriority.Event && _busyUntil[idx] <= now)
        {
            var running = 0;
            for (var j = 0; j < KindCount; j++) if (_busyUntil[j] > now) running++;
            if (running >= _s.MaxConcurrent) { Dropped++; return false; }
        }
        var sh = Shape[idx];
        var a = attack ?? sh.Attack;
        var h = Math.Min(hold ?? sh.Hold, (float)_s.MaxEffectSeconds);
        var r = release ?? sh.Release;
        var depth = (float)(sh.Depth * depthScale * _s.Strength);
        if (depth <= 0.001f) return false;
        if (_mode.HasMusic()) _music(new DistortionCommand(DistortionOp.Trigger, k, depth, a, h, r));
        if (_mode.HasAmbience() && AmbientCompatible(k) && _s.AmbientAmount > 0.001)
            _ambient(new DistortionCommand(DistortionOp.Trigger, k, depth * (float)_s.AmbientAmount, a, h, r));
        _busyUntil[idx] = now + a + h + r;
        _busyPriority[idx] = priority;
        Triggered++;
        return true;
    }

    /// <summary>Releases every processor owned at or below <paramref name="upTo"/> (a lower source never ends a higher one).</summary>
    private void RecoverLocked(float seconds, DistortionPriority upTo)
    {
        var now = _clock.Now;
        var all = upTo >= DistortionPriority.Preview;
        if (all)
        {
            _music(new DistortionCommand(DistortionOp.RecoverAll, Release: seconds));
            _ambient(new DistortionCommand(DistortionOp.RecoverAll, Release: seconds));
        }
        for (var j = 0; j < KindCount; j++)
        {
            if (_busyUntil[j] <= now || _busyPriority[j] > upTo) continue;
            if (!all)
            {
                _music(new DistortionCommand(DistortionOp.Release, (DistortionKind)j, Release: seconds));
                _ambient(new DistortionCommand(DistortionOp.Release, (DistortionKind)j, Release: seconds));
            }
            _busyUntil[j] = now + seconds;
            _busyPriority[j] = DistortionPriority.Effect;
        }
    }
}
