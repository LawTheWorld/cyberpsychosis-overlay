using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Audio.Processing;

/// <summary>
/// Who wants the music/ambience to change, highest wins. A request below the current owner is dropped, never queued.
/// Emergency stop, stop and pause sit above all of these: they cancel every runtime modifier (see
/// <see cref="AudioCoordinator.Reset"/> and <see cref="AudioCoordinator.RecoverAll"/>).
/// </summary>
public enum DistortionPriority
{
    /// <summary>An ordinary visual effect (random glitch).</summary>
    Effect = 1,
    /// <summary>A coordinated director event.</summary>
    Event = 2,
    /// <summary>Automatic (or episode-driven) Sandevistan.</summary>
    Sandevistan = 3,
    /// <summary>A cyberpsychosis episode (staged breakdown).</summary>
    Episode = 4,
    /// <summary>A CYBERPSYCHO music takeover.</summary>
    Takeover = 5,
    /// <summary>An explicit user or timeline action: manual / timeline Sandevistan.</summary>
    Explicit = 6,
    /// <summary>Audio Studio previews.</summary>
    Preview = 7,
}

/// <summary>Where a takeover is in its sequence.</summary>
public enum TakeoverPhase { None, FadeOut, Spotlight, FadeIn }

/// <summary>
/// The single place where visual moments become temporary audio behaviour: music/ambience distortion, reactive music
/// volume, ambience crossfades for takeovers, and Sandevistan transitions. Called on the control side (the render thread's
/// audio sink, the UI or the 20 Hz control timer); it only enqueues commands for the processors and publishes two gain
/// modifiers, so it never blocks the audio thread.
/// <list type="bullet">
/// <item>Everything here is a <em>runtime modifier</em> layered over the saved preferences: <see cref="MusicGain"/> and
/// <see cref="AmbientGain"/> multiply the user's sliders and always return to exactly 1; no setting is ever written.</item>
/// <item>Priorities (<see cref="DistortionPriority"/>): explicit &gt; takeover &gt; episode &gt; automatic Sandevistan &gt;
/// director event &gt; ordinary effect. The time/pitch engine and each volume lane have one owner at a time.</item>
/// <item>DISTORTION FREQUENCY sets the chance per eligible effect and the gap between events; STRENGTH sets the depth;
/// the minimum cooldown, the concurrency cap and the maximum hold always apply, so 100 % is busy but never continuous.</item>
/// <item>The ambience receives the compatible subset (no stutter or pure pitch moves) scaled by its own amount.</item>
/// <item>Every end — episode end, stabilisation, Sandevistan collapse, takeover end, stop — is a smooth recovery.</item>
/// </list>
/// </summary>
public sealed class AudioCoordinator
{
    private static readonly int KindCount = Enum.GetValues<DistortionKind>().Length;

    /// <summary>Default visual → processor mapping. Every visual effect has a voice, so distortion follows the visuals.</summary>
    public static readonly IReadOnlyDictionary<string, DistortionKind[]> DefaultMappings = new Dictionary<string, DistortionKind[]>(StringComparer.Ordinal)
    {
        // advanced library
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
        ["neural-static-storm"] = [DistortionKind.Saturation, DistortionKind.VolumeInstability],
        ["perception-collapse"] = [DistortionKind.PitchDrop, DistortionKind.Saturation],
        ["reality-shatter"] = [DistortionKind.Stutter, DistortionKind.StereoDesync],
        ["cyberware-feedback"] = [DistortionKind.PitchSweep],
        ["digital-afterburn"] = [DistortionKind.Saturation],
        ["ghost-signals"] = [DistortionKind.Echo, DistortionKind.StereoSweep],
        ["neural-intrusion"] = [DistortionKind.VolumeInstability, DistortionKind.MicroPitch],
        ["optical-recalibration"] = [DistortionKind.FilterSweep],
        ["phantom-diagnostics"] = [DistortionKind.DigitalTransient],
        ["pixel-bleeding"] = [DistortionKind.Saturation, DistortionKind.FilterSweep],
        // core library (before v0.11 these had no mapping, so most sessions never distorted the music)
        ["block-corruption"] = [DistortionKind.Bitcrush, DistortionKind.Stutter],
        ["border-instability"] = [DistortionKind.VolumeInstability],
        ["corrupted-grid"] = [DistortionKind.DigitalTransient],
        ["data-tearing"] = [DistortionKind.Stutter, DistortionKind.DigitalTransient],
        ["digital-noise"] = [DistortionKind.Bitcrush, DistortionKind.DigitalTransient],
        ["ghost-frames"] = [DistortionKind.Echo],
        ["hud-corruption"] = [DistortionKind.Dropout, DistortionKind.DigitalTransient],
        ["neural-pulse"] = [DistortionKind.FilterSweep],
        ["peripheral"] = [DistortionKind.FilterSweep],
        ["rgb-desync"] = [DistortionKind.StereoDesync],
        ["scanlines"] = [DistortionKind.DigitalTransient],
        ["warning-storm"] = [DistortionKind.Dropout, DistortionKind.Saturation],
        ["window-fragmentation"] = [DistortionKind.Stutter],
        ["frame-multiplication"] = [DistortionKind.Stutter],
        ["recursive-window-echo"] = [DistortionKind.Echo],
        ["vertical-slice-conveyor"] = [DistortionKind.StereoSweep],
        ["ghost-cascade"] = [DistortionKind.Echo],
        ["retinal-scan-failure"] = [DistortionKind.FilterSweep],
        ["signal-inversion"] = [DistortionKind.StereoDesync],
        ["data-rain-burst"] = [DistortionKind.DigitalTransient],
        ["neural-pulse-rupture"] = [DistortionKind.Saturation],
        ["edge-leakage"] = [DistortionKind.FilterSweep],
        ["tearing-rift"] = [DistortionKind.Dropout],
        ["time-skip"] = [DistortionKind.Stutter],
        ["phantom-focus"] = [DistortionKind.MicroPitch],
        [SandevistanSource] = [DistortionKind.TimeDilation],
        [EpisodeSource] = [DistortionKind.Saturation, DistortionKind.Stutter, DistortionKind.Dropout, DistortionKind.MicroPitch],
        [EventSource] = [DistortionKind.Saturation, DistortionKind.Dropout],
    };

    /// <summary>Default reactive-volume reaction per effect (missing = none).</summary>
    public static readonly IReadOnlyDictionary<string, VolumeReaction> DefaultReactions = new Dictionary<string, VolumeReaction>(StringComparer.Ordinal)
    {
        ["block-corruption"] = VolumeReaction.Dip, ["data-tearing"] = VolumeReaction.Dip, ["frame-collapse"] = VolumeReaction.Dip,
        ["signal-cascade"] = VolumeReaction.Dip, ["reality-shatter"] = VolumeReaction.Dip, ["window-fragmentation"] = VolumeReaction.Dip,
        ["chromatic-shockwave"] = VolumeReaction.Dip, ["digital-afterburn"] = VolumeReaction.Dip, ["temporal-stutter"] = VolumeReaction.Dip,
        ["optical-overload"] = VolumeReaction.SuddenDip, ["optical-recalibration"] = VolumeReaction.SuddenDip,
        ["signal-decay"] = VolumeReaction.SuddenDip, ["perception-collapse"] = VolumeReaction.SuddenDip, ["warning-storm"] = VolumeReaction.SuddenDip,
        ["neural-fracture"] = VolumeReaction.Instability, ["neural-intrusion"] = VolumeReaction.Instability,
        ["neural-static-storm"] = VolumeReaction.Instability, ["neural-pulse"] = VolumeReaction.Instability,
        ["cyberware-feedback"] = VolumeReaction.Instability, ["reality-desync"] = VolumeReaction.Instability,
        ["border-instability"] = VolumeReaction.Instability,
    };

    public const string SandevistanSource = "sandevistan";
    public const string EpisodeSource = "episode";
    public const string EventSource = "event";

    // Volume-lane tags.
    private const int TagReactive = 1, TagEpisode = 2, TagSandevistan = 3, TagTakeover = 4, TagEvent = 5, TagPreview = 6;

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
        (0.2f, 1.6f, 0.8f, 0.9f),   // FilterSweep
        (0.02f, 0.9f, 0.3f, 1.0f),  // DigitalTransient
        (0.2f, 1.6f, 0.7f, 0.9f),   // VolumeInstability
    ];

    private enum Bus : byte { Both, Music, Ambient }

    private readonly record struct Stage(double At, DistortionKind Kind, float Depth, float Attack, float Hold, float Release, DistortionPriority Priority, Bus Bus);

    private readonly IAudioClock _clock;
    private readonly Action<DistortionCommand> _music;
    private readonly Action<DistortionCommand> _ambient;
    private readonly Func<double> _random;
    private readonly object _gate = new();
    private readonly double[] _busyUntil = new double[KindCount];
    private readonly DistortionPriority[] _busyPriority = new DistortionPriority[KindCount];
    private readonly List<Stage> _staged = new(32);
    private readonly VolumeLane _musicLane = new() { Floor = 0.25, Ceiling = 1.06 };
    private readonly VolumeLane _ambientLane = new() { Floor = 0, Ceiling = 1 };
    private MusicDistortionSettings _s = new();
    private ReactiveMusicSettings _r = new() { Enabled = false };
    private MusicTakeoverSettings _t = new() { Enabled = false };
    private SandevistanAudioSettings _sv = new();
    private AudioMode _mode = AudioMode.EffectsOnly;
    private double _lastEffectAt = double.NegativeInfinity, _lastReactAt = double.NegativeInfinity, _lastTakeoverAt = double.NegativeInfinity;
    private double _boostUntil;
    private bool _sandevistan, _episode;
    private DistortionPriority _svPriority = DistortionPriority.Sandevistan;
    // takeover
    private double _toStart = double.NaN;
    private TakeoverStyleSettings _toStyle = new();
    private TakeoverStyle _toKind;
    private MixingFocus _focus;
    private bool _manualTakeover;
    private DistortionPriority _takeoverPriority;
    private int _takeoverAmbientMask;
    private bool _svPreempted;

    /// <param name="random">Uniform [0,1) source for frequency rolls (tests pass a deterministic one).</param>
    public AudioCoordinator(IAudioClock clock, Action<DistortionCommand> music, Action<DistortionCommand> ambient, Func<double>? random = null)
    {
        _clock = clock;
        _music = music;
        _ambient = ambient;
        _random = random ?? Random.Shared.NextDouble;
    }

    public bool SandevistanActive { get { lock (_gate) return _sandevistan; } }
    public bool EpisodeActive { get { lock (_gate) return _episode; } }
    public string LastEvent { get; private set; } = "";
    public long Triggered { get; private set; }
    public long Dropped { get; private set; }
    /// <summary>Distortion events produced by ordinary effects (for the frequency read-out and tests).</summary>
    public long EffectEvents { get; private set; }
    public long ReactiveEvents { get; private set; }
    public long Takeovers { get; private set; }
    /// <summary>True while a song is playing (set by the host every control tick). Takeovers need it unless configured otherwise.</summary>
    public bool MusicPlaying { get; set; }

    /// <summary>Runtime music gain (× the music slider). Updated by <see cref="Tick"/>; 1 = the user's level.</summary>
    public float MusicGain { get; private set; } = 1;
    /// <summary>Runtime ambience gain (× the ambience slider). 0 during a takeover's spotlight.</summary>
    public float AmbientGain { get; private set; } = 1;

    public TakeoverPhase Phase { get { lock (_gate) return PhaseAt(_clock.Now); } }
    public TakeoverStyle? ActiveTakeoverStyle { get { lock (_gate) return PhaseAt(_clock.Now) == TakeoverPhase.None ? null : _toKind; } }

    /// <summary>Linear ambience lift wanted right now (episodes / director events), 1 = none.</summary>
    public float AmbientBoost(double episodeBoostDb)
    {
        lock (_gate) return PhaseAt(_clock.Now) == TakeoverPhase.None && (_episode || _clock.Now < _boostUntil) ? MathF.Pow(10, (float)episodeBoostDb / 20f) : 1f;
    }

    public void Apply(MusicDistortionSettings settings, AudioMode mode)
    {
        lock (_gate)
        {
            var hadTakeover = PhaseAt(_clock.Now) != TakeoverPhase.None;
            _s = settings.Clone().Sanitize();
            _mode = mode;
            if (hadTakeover && !(mode.HasMusic() && mode.HasAmbience())) CancelTakeoverLocked(0.6);
        }
    }

    /// <summary>Reactive volume, takeover and Sandevistan audio preferences (global audio settings).</summary>
    public void ApplyAutomation(ReactiveMusicSettings reactive, MusicTakeoverSettings takeover, SandevistanAudioSettings sandevistan)
    {
        lock (_gate)
        {
            _r = reactive.Clone().Sanitize();
            _t = takeover.Clone().Sanitize();
            _sv = sandevistan.Clone().Sanitize();
            _musicLane.Floor = _r.MinLevel;
            _ambientLane.Ceiling = _t.Dominance.MaximumAmbient;
            _musicLane.Ceiling = 1 + _r.MaxLift;
            if (!_t.Enabled && PhaseAt(_clock.Now) != TakeoverPhase.None) CancelTakeoverLocked(0.8);
        }
    }

    public static bool IsTimePitch(DistortionKind k) => k is DistortionKind.TimeDilation or DistortionKind.PitchDrop or DistortionKind.PitchRise
        or DistortionKind.PitchSweep or DistortionKind.MicroPitch;

    /// <summary>Kinds the ambience may receive (time stretch, texture and space — not stutter or pure pitch moves).</summary>
    public static bool AmbientCompatible(DistortionKind k) => k is DistortionKind.TimeDilation or DistortionKind.Bitcrush or DistortionKind.Dropout
        or DistortionKind.StereoDesync or DistortionKind.StereoSweep or DistortionKind.Saturation or DistortionKind.Echo
        or DistortionKind.FilterSweep or DistortionKind.VolumeInstability;

    /// <summary>The processors mapped to a visual source (user mapping, else default, else none).</summary>
    public IReadOnlyList<DistortionKind> MappingFor(string source)
    {
        lock (_gate) return Mapping(source);
    }

    private IReadOnlyList<DistortionKind> Mapping(string source)
        => _s.Mappings.TryGetValue(source, out var m) ? m : DefaultMappings.TryGetValue(source, out var d) ? d : Array.Empty<DistortionKind>();

    public VolumeReaction ReactionFor(string effectId)
    {
        lock (_gate) return Reaction(effectId);
    }

    private VolumeReaction Reaction(string effectId)
        => _r.Reactions.TryGetValue(effectId, out var v) ? v : DefaultReactions.TryGetValue(effectId, out var d) ? d : VolumeReaction.None;

    // ------------------------------------------------------------------ visual moments

    /// <summary>An effect started (render thread). Returns true if it produced any distortion.</summary>
    public bool OnEffect(string effectId)
    {
        lock (_gate)
        {
            var now = _clock.Now;
            if (effectId == "optical-overload" && _t.TriggerOnMajorEpisodes)
                TryStartTakeoverLocked(now, false, TakeoverStyle.GlitchCut, effectId);
            React(effectId, now);
            if (!Active) return false;
            if (now - _lastEffectAt < _s.EffectiveCooldown) return false;
            var map = Mapping(effectId);
            if (map.Count == 0) return false;
            // A failed roll does not start the cooldown, so frequency (not visual density) sets the pace.
            if (_random() >= _s.EffectiveChance) return false;
            var any = false;
            foreach (var k in map) any |= Fire(k, 1f, null, DistortionPriority.Effect, now);
            if (any) { _lastEffectAt = now; EffectEvents++; LastEvent = effectId.ToUpperInvariant(); }
            return any;
        }
    }

    /// <summary>Reactive music volume for an ordinary effect (independent frequency and cooldown).</summary>
    private void React(string effectId, double now)
    {
        if (!_r.Enabled || _r.Strength <= 0.001 || !_mode.HasMusic()) return;
        var reaction = Reaction(effectId);
        if (reaction == VolumeReaction.None) return;
        var cooldown = Math.Max(_r.CooldownSeconds, 12 - 11 * _r.Frequency);
        if (now - _lastReactAt < cooldown) return;
        var chance = _r.Frequency <= 0.001 ? 0 : 0.1 + 0.9 * _r.Frequency;
        if (_random() >= chance) return;
        if (StartReaction(reaction, now, DistortionPriority.Effect, TagReactive)) { _lastReactAt = now; ReactiveEvents++; }
    }

    private bool StartReaction(VolumeReaction reaction, double now, DistortionPriority priority, int tag)
    {
        var depth = _r.DuckDepth * _r.Strength;
        var a = _r.AttackSeconds;
        var rel = _r.ReleaseSeconds;
        return reaction switch
        {
            VolumeReaction.Dip => _musicLane.Add(now, (int)priority, depth * 0.7, a, 0.35, rel, _r.Curve, tag: tag),
            VolumeReaction.SuddenDip => _musicLane.Add(now, (int)priority, depth, Math.Min(a, 0.03), 0.25, rel * 0.8, _r.Curve, tag: tag),
            VolumeReaction.Instability => _musicLane.Add(now, (int)priority, depth * 0.15, 0.25, 2.2, rel, _r.Curve,
                wobble: _r.FluctuationStrength * _r.Strength * 0.8, wobbleRate: 2.5 + 4 * _random(), lift: _r.MaxLift, tag: tag),
            VolumeReaction.Breakdown => _musicLane.Add(now, (int)priority, depth * 0.85, 2.2, double.PositiveInfinity, 0.35, RecoveryCurve.Smooth, tag: tag),
            _ => false,
        };
    }

    /// <summary>A cyberpsychosis episode started: a staged breakdown (one stage every ~1.4 s), ambience lifted until it ends.
    /// Major episodes may become a music takeover.</summary>
    public void OnEpisodeStarted(int complexity, string? episodeId = null)
    {
        lock (_gate)
        {
            _episode = true;
            var now = _clock.Now;
            if (_r.Enabled && _r.Strength > 0.001 && _mode.HasMusic()) StartReaction(VolumeReaction.Breakdown, now, DistortionPriority.Episode, TagEpisode);
            if (_t.TriggerOnMajorEpisodes && complexity >= _t.MinEpisodeComplexity && TryStartTakeoverLocked(now, preview: false, null, episodeId)) return;
            if (!Active) return;
            var map = Mapping(EpisodeSource);
            var severity = Math.Clamp(0.55f + 0.15f * complexity, 0.5f, 1f);
            for (var i = 0; i < map.Count; i++)
            {
                var k = map[i];
                // The first stage holds for the whole episode (released by the recovery at its end); later stages are bursts.
                float? hold = i == 0 ? (float)_s.MaxEffectSeconds : null;
                _staged.Add(new(now + i * 1.4, k, severity, Shape[(int)k].Attack * (i == 0 ? 3 : 1), hold ?? Shape[(int)k].Hold, Shape[(int)k].Release, DistortionPriority.Episode, Bus.Both));
            }
            LastEvent = "EPISODE BREAKDOWN";
            TickLocked(now);
        }
    }

    public void OnEpisodeEnded()
    {
        lock (_gate)
        {
            if (!_episode) return;
            _episode = false;
            var now = _clock.Now;
            _staged.RemoveAll(s => s.Priority == DistortionPriority.Episode);
            _musicLane.ReleaseTag(now, TagEpisode);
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
            if (_r.Enabled && _r.Strength > 0.001 && _mode.HasMusic()) StartReaction(VolumeReaction.Dip, now, DistortionPriority.Event, TagEvent);
            if (!Active) return;
            var map = Mapping(EventSource);
            for (var i = 0; i < map.Count; i++)
            {
                var k = map[i];
                _staged.Add(new(now + i * 0.8, k, 0.8f, Shape[(int)k].Attack, Shape[(int)k].Hold, Shape[(int)k].Release, DistortionPriority.Event, Bus.Both));
            }
            LastEvent = "DIRECTOR EVENT";
            TickLocked(now);
        }
    }

    /// <summary>The live intensity entered the CYBERPSYCHO band (&gt; 80 %): a takeover may start.</summary>
    public bool OnCyberpsychoBand()
    {
        lock (_gate) return _t.TriggerOnCyberpsychoBand && TryStartTakeoverLocked(_clock.Now, preview: false, null);
    }

    /// <summary>Sudden stabilisation / timeline recovery: everything below Sandevistan returns to normal.</summary>
    public void OnStabilized()
    {
        lock (_gate)
        {
            var now = _clock.Now;
            _staged.RemoveAll(s => s.Priority is DistortionPriority.Effect or DistortionPriority.Event or DistortionPriority.Episode);
            _musicLane.ReleaseTag(now, TagReactive, 0.5);
            _musicLane.ReleaseTag(now, TagEvent, 0.5);
            _musicLane.ReleaseTag(now, TagEpisode, 0.4);
            RecoverLocked((float)_s.RecoverySeconds * 0.7f, DistortionPriority.Event);
            LastEvent = "STABILISED";
        }
    }

    /// <summary>Sandevistan engaged (automatic, episode or timeline-driven, or manual — <paramref name="explicitUser"/>):
    /// music time dilation and level transitions held until <see cref="OnSandevistanReleased"/>.</summary>
    public void OnSandevistanEngaged(bool explicitUser = false)
    {
        lock (_gate)
        {
            if (_sandevistan) return;
            _sandevistan = true;
            _svPriority = explicitUser ? DistortionPriority.Explicit : DistortionPriority.Sandevistan;
            var now = _clock.Now;
            if (PhaseAt(now) != TakeoverPhase.None)
            {
                if (_manualTakeover || _svPriority <= DistortionPriority.Takeover) { _svPreempted = true; LastEvent = "SANDEVISTAN (WAITING FOR TAKEOVER)"; return; }
                CancelTakeoverLocked(_sv.TransitionSeconds); // an explicit engagement outranks the takeover
            }
            EngageSandevistanLocked(now);
        }
    }

    private void EngageSandevistanLocked(double now)
    {
        var p = (int)_svPriority;
        var t = _sv.TransitionSeconds;
        var musicDepth = 1 - _sv.MusicLevel;
        var ambientDepth = 1 - _sv.AmbientLevel;
        if (_mode == AudioMode.Hybrid)
        {
            var d = _t.Dominance;
            var focus = d.Overrides.GetValueOrDefault("sandevistan", d.Focus);
            if (focus == MixingFocus.MusicFocus) musicDepth = 0;
            if (focus is MixingFocus.AmbientFocus or MixingFocus.Custom)
            {
                musicDepth = Math.Min(d.Duck, 1 - d.MinimumMusic);
                ambientDepth = -Math.Min(d.Boost, d.MaximumAmbient - 1);
            }
            musicDepth *= d.Shift;
            ambientDepth *= d.Shift;
        }
        if (_mode.HasMusic()) _musicLane.Add(now, p, musicDepth, t, double.PositiveInfinity, t, RecoveryCurve.Smooth, tag: TagSandevistan);
        if (_mode.HasAmbience()) _ambientLane.Add(now, p, ambientDepth, t, double.PositiveInfinity, t, RecoveryCurve.Smooth, tag: TagSandevistan);
        if (!Active) return;
        foreach (var k in Mapping(SandevistanSource))
        {
            if (k == DistortionKind.TimeDilation && !_sv.TimeDilation) continue;
            Fire(k, 1f, (float)_s.MaxEffectSeconds, _svPriority, now, attack: (float)_s.TransitionSeconds, release: (float)_s.RecoverySeconds);
        }
        if (_sv.TimeDilation && !_s.Disabled.Contains(DistortionKind.PitchDrop) && _s.TimeDilation == TimeDilationMode.PitchPreserving
            && Mapping(SandevistanSource).Contains(DistortionKind.TimeDilation))
            Fire(DistortionKind.PitchDrop, 0.35f, (float)_s.MaxEffectSeconds, _svPriority, now, attack: (float)_s.TransitionSeconds, release: (float)_s.RecoverySeconds);
        LastEvent = "SANDEVISTAN — TIME DILATION";
    }

    public void OnSandevistanReleased()
    {
        lock (_gate)
        {
            if (!_sandevistan) return;
            _sandevistan = false;
            _svPreempted = false;
            var now = _clock.Now;
            _musicLane.ReleaseTag(now, TagSandevistan, _sv.TransitionSeconds);
            _ambientLane.ReleaseTag(now, TagSandevistan, _sv.TransitionSeconds);
            RecoverLocked((float)_s.RecoverySeconds, _svPriority);
            LastEvent = "SANDEVISTAN — TEMPORAL RECOVERY";
        }
    }

    // ------------------------------------------------------------------ takeover

    /// <summary>Plays the takeover now (Audio Studio PREVIEW): ignores frequency, cooldown and triggers, not the safety rules.</summary>
    public string PreviewTakeover(TakeoverStyle? style = null, string? eventId = null)
    {
        lock (_gate)
        {
            if (!(_mode.HasMusic() && _mode.HasAmbience())) return "Takeover needs HYBRID mode (music + ambience).";
            if (_t.RequireMusic && !MusicPlaying) return "Play a song first — the takeover lets your music lead.";
            return TryStartTakeoverLocked(_clock.Now, preview: true, style, eventId) ? $"Previewing {(style ?? _t.Style).ToString().ToUpperInvariant()} takeover." : "A higher-priority audio event is running.";
        }
    }

    public void StopProcessorPreview(DistortionKind kind)
    {
        lock (_gate)
        {
            if (_busyPriority[(int)kind] != DistortionPriority.Preview) return;
            var stop = new DistortionCommand(DistortionOp.Release, kind, Release: 0.025f);
            _music(stop);
            _ambient(stop);
            _busyUntil[(int)kind] = _clock.Now;
        }
    }

    public bool ManualPreviewActive { get { lock (_gate) return _manualTakeover && PhaseAt(_clock.Now) != TakeoverPhase.None; } }
    public void CancelTakeover() { lock (_gate) CancelTakeoverLocked(0.025); }
    public void OnTimelineBreakdown()
    {
        lock (_gate) TryStartTakeoverLocked(_clock.Now, false, TakeoverStyle.TotalBreakdown, "breakdown", timeline: true);
    }

    private TakeoverPhase PhaseAt(double now)
    {
        if (double.IsNaN(_toStart)) return TakeoverPhase.None;
        var t = now - _toStart;
        if (t < 0) return TakeoverPhase.None;
        if (t < _toStyle.FadeOutSeconds) return TakeoverPhase.FadeOut;
        if (t < _toStyle.FadeOutSeconds + _toStyle.SpotlightSeconds) return TakeoverPhase.Spotlight;
        if (t < _toStyle.TotalSeconds) return TakeoverPhase.FadeIn;
        return TakeoverPhase.None;
    }

    private bool TryStartTakeoverLocked(double now, bool preview, TakeoverStyle? styleOverride, string? eventId = null, bool timeline = false)
    {
        if (timeline && !_t.Enabled) return false;
        if (!preview && !timeline)
        {
            if (!_t.Enabled) return false;
            if (now - _lastTakeoverAt < _t.CooldownSeconds) return false;
            if (_random() >= _t.Frequency) return false;
        }
        if (!(_mode.HasMusic() && _mode.HasAmbience())) return false;           // Hybrid only
        if (_t.RequireMusic && !MusicPlaying) return false;                       // never create silence by surprise
        var priority = preview ? DistortionPriority.Preview : timeline ? DistortionPriority.Explicit : DistortionPriority.Takeover;
        if (PhaseAt(now) != TakeoverPhase.None)
        {
            if (priority <= _takeoverPriority) return false;
            CancelTakeoverLocked(0.025);
        }
        var p = (int)priority;
        if (_musicLane.HighestPriority(now) > p || _ambientLane.HighestPriority(now) > p) { Dropped++; return false; }

        _toKind = styleOverride ?? _t.Style;
        _toStyle = _t.For(_toKind).Clone().Sanitize(_toKind);
        _focus = _t.Dominance.Overrides.GetValueOrDefault(eventId ?? _toKind.ToString(), _t.Dominance.Focus);
        if (_focus == MixingFocus.Dynamic && eventId is "terminal-psychosis" or "neural-collapse-episode" or "neural-collapse" or "breakdown") _focus = MixingFocus.AmbientFocus;
        if (_focus == MixingFocus.Custom)
        {
            var d = _t.Dominance;
            _toStyle.FadeOutSeconds = Math.Max(d.MusicOut, d.AmbientIn);
            _toStyle.SpotlightSeconds = d.Hold;
            _toStyle.FadeInSeconds = Math.Max(d.MusicIn, d.AmbientOut);
        }
        _takeoverPriority = priority;
        _takeoverAmbientMask = 0;
        _manualTakeover = preview;
        _toStart = now;
        _lastTakeoverAt = now;
        Takeovers++;
        if (_sandevistan) _svPreempted = true;
        // The takeover replaces the episode's own staged breakdown (one coordinated sequence, not two).
        _staged.RemoveAll(s => s.Priority < DistortionPriority.Takeover);
        ScheduleTakeoverLocked(now);
        LastEvent = $"TAKEOVER — {_toKind.ToString().ToUpperInvariant()}{(preview ? " (PREVIEW)" : "")}";
        return true;
    }

    public double TakeoverDuration { get { lock (_gate) return _toStyle.TotalSeconds; } }

    private void ScheduleDominance(double now)
    {
        var d = _t.Dominance;
        var shift = d.Shift;
        var st = _toStyle;
        var attack = st.FadeOutSeconds;
        var hold = st.SpotlightSeconds;
        var release = st.FadeInSeconds;
        var curve = st.Recovery;
        var priority = (int)_takeoverPriority;
        void Lane(VolumeLane lane, double depth, double a, double h, double r, double delay = 0, double wobble = 0) =>
            lane.Add(now, priority, depth * shift, a, h, r, curve, wobble: wobble * shift, wobbleRate: 3, tag: TagTakeover, delay: delay);

        if (_focus == MixingFocus.MusicFocus || (_focus == MixingFocus.Dynamic && _toKind == TakeoverStyle.Cinematic))
        {
            Lane(_ambientLane, 1, attack, hold, release);
            Lane(_musicLane, -0.05, attack, hold, release, wobble: st.VolumeFluctuation * 0.05);
            return;
        }
        if (_focus == MixingFocus.Dynamic && _toKind == TakeoverStyle.GlitchCut)
        {
            Lane(_ambientLane, 1, attack, hold * 0.45, 0.08);
            var cut = attack + hold * 0.55;
            Lane(_musicLane, 0.8 + 0.2 * st.DuckDepth, 0.08, hold * 0.3, release, cut, st.VolumeFluctuation * 0.2);
            Lane(_ambientLane, -0.45, 0.08, hold * 0.3, release, cut);
            return;
        }
        var custom = _focus == MixingFocus.Custom;
        if (custom) curve = d.Curve;
        var musicAttack = custom ? d.MusicOut : attack;
        var ambientAttack = custom ? d.AmbientIn : attack;
        Lane(_musicLane, Math.Min(d.Duck, 1 - d.MinimumMusic), musicAttack, attack - musicAttack + hold,
            custom ? d.MusicIn : release, wobble: _toKind == TakeoverStyle.TotalBreakdown ? st.VolumeFluctuation * 0.1 : 0);
        Lane(_ambientLane, -Math.Min(d.Boost, d.MaximumAmbient - 1), ambientAttack, attack - ambientAttack + hold, custom ? d.AmbientOut : release);
        if (_toKind == TakeoverStyle.TotalBreakdown)
            Lane(_ambientLane, 0.85, 0.12, 0.1, Math.Min(0.5, release), attack + hold * 0.82);
    }

    private void ScheduleTakeoverLocked(double now)
    {
        var st = _toStyle;
        double F = st.FadeOutSeconds, S = st.SpotlightSeconds, I = st.FadeInSeconds;
        var d = (float)st.DistortionStrength;
        var spot = now + F;
        var end = spot + S;
        // Time dilation depth that reaches the style's speed with the user's slowdown factor; pitch depth for its range.
        var dil = d * (float)Math.Clamp((1 - st.TimeDilation) / Math.Max(0.05, 1 - _s.SlowdownFactor), 0, 1);
        var pitch = d * (float)Math.Clamp(st.PitchRange / Math.Max(0.5, _s.MaxPitchSemitones), 0, 1);
        void Stage(double at, DistortionKind k, float depth, float attack, float hold, float release, Bus bus = Bus.Music)
        {
            if (depth > 0.001f && at < now + st.TotalSeconds)
                _staged.Add(new(at, k, depth, attack, hold, release, DistortionPriority.Takeover, bus));
        }

        ScheduleDominance(now);
        switch (_toKind)
        {
            case TakeoverStyle.GlitchCut:
                Stage(now, DistortionKind.Stutter, 0.9f, 0.01f, (float)F, 0.08f, Bus.Ambient);
                Stage(now, DistortionKind.Dropout, 0.9f, 0.01f, (float)F, 0.08f, Bus.Ambient);
                Stage(end, DistortionKind.Bitcrush, 0.7f, 0.02f, (float)I * 0.8f, 0.2f, Bus.Ambient);
                Stage(end, DistortionKind.Dropout, 0.6f, 0.02f, (float)I * 0.6f, 0.15f, Bus.Ambient);
                if (st.Distortion)
                {
                    Stage(spot, DistortionKind.Stutter, d * (0.6f + 0.4f * (float)st.StutterDensity), 0.01f, 0.7f, 0.12f);
                    Stage(spot + 0.7, DistortionKind.PitchDrop, pitch, 0.05f, 0.35f, 0.25f);
                    Stage(spot + 1.3, DistortionKind.Bitcrush, d, 0.03f, 0.8f, 0.3f);
                    Stage(spot + 1.3, DistortionKind.DigitalTransient, d, 0.02f, 0.9f, 0.3f);
                    Stage(spot + S * 0.72, DistortionKind.Stutter, d * (float)st.StutterDensity, 0.01f, 0.5f, 0.1f);
                    Stage(spot + S * 0.72, DistortionKind.Dropout, d * 0.8f, 0.02f, 0.4f, 0.15f);
                }
                break;

            case TakeoverStyle.TotalBreakdown:
                // The ambience becomes unstable, then collapses.
                Stage(now, DistortionKind.VolumeInstability, 0.9f, 0.1f, (float)F, 0.2f, Bus.Ambient);
                Stage(now, DistortionKind.Saturation, 0.6f, 0.2f, (float)F, 0.3f, Bus.Ambient);
                Stage(end, DistortionKind.FilterSweep, 0.6f, 0.1f, (float)I * 0.7f, (float)I * 0.3f, Bus.Ambient);
                // The song: strong instability, a sequenced chain, then a drop to a lower level and the recovery.
                if (st.Distortion)
                {
                    Stage(now + F * 0.5, DistortionKind.Saturation, d * 0.8f, 0.3f, (float)(S * 0.5), 0.6f);
                    Stage(spot, DistortionKind.Stutter, d * (0.5f + 0.5f * (float)st.StutterDensity), 0.01f, 0.8f, 0.15f);
                    Stage(spot + 1.0, DistortionKind.TimeDilation, dil, 0.6f, 1.6f, 1.2f);
                    Stage(spot + 1.0, DistortionKind.PitchDrop, pitch * 0.6f, 0.6f, 1.6f, 1.2f);
                    Stage(spot + 2.4, DistortionKind.Bitcrush, d, 0.05f, 0.9f, 0.4f);
                    Stage(spot + 2.4, DistortionKind.Dropout, d * 0.8f, 0.02f, 0.7f, 0.2f);
                    Stage(spot + Math.Min(3.4, S * 0.75), DistortionKind.FilterSweep, d, 0.2f, (float)Math.Max(0.5, S * 0.2), (float)I * 0.5f);
                    Stage(spot + Math.Min(3.4, S * 0.75), DistortionKind.StereoDesync, d, 0.2f, (float)Math.Max(0.5, S * 0.2), (float)I * 0.5f);
                }
                break;

            default: // Cinematic
                Stage(now, DistortionKind.FilterSweep, 0.7f, (float)F, (float)S, (float)I, Bus.Ambient);
                if (st.Distortion)
                {
                    Stage(spot + 0.4, DistortionKind.TimeDilation, dil, 0.8f, (float)(S * 0.35), 1.0f);
                    Stage(spot + S * 0.55, DistortionKind.PitchDrop, pitch * 0.5f, 0.5f, 0.8f, 0.8f);
                    if (st.StutterDensity > 0.15) Stage(spot + S * 0.8, DistortionKind.Stutter, d * 0.5f * (float)st.StutterDensity, 0.01f, 0.4f, 0.12f);
                    Stage(spot + S * 0.3, DistortionKind.Saturation, d * 0.35f, 0.6f, (float)(S * 0.4), 0.8f);
                }
                break;
        }
        TickLocked(now);
    }

    private void CancelTakeoverLocked(double seconds)
    {
        if (double.IsNaN(_toStart)) return;
        var now = _clock.Now;
        _toStart = double.NaN;
        _staged.RemoveAll(s => s.Priority == DistortionPriority.Takeover);
        if (seconds <= 0.025)
        {
            _musicLane.ClearTag(TagTakeover);
            _ambientLane.ClearTag(TagTakeover);
        }
        _musicLane.ReleaseTag(now, TagTakeover, seconds);
        _ambientLane.ReleaseTag(now, TagTakeover, seconds);
        for (var i = 0; i < KindCount; i++)
        {
            var stop = new DistortionCommand(DistortionOp.Release, (DistortionKind)i, Release: (float)seconds);
            if ((_takeoverAmbientMask & (1 << i)) != 0) _ambient(stop);
            if (_busyPriority[i] != _takeoverPriority || _busyUntil[i] <= now) continue;
            _music(stop);
            _busyUntil[i] = now;
        }
        if (_sandevistan && _svPreempted) { _svPreempted = false; EngageSandevistanLocked(now); }
        LastEvent = "TAKEOVER CANCELLED";
    }

    // ------------------------------------------------------------------ previews

    /// <summary>Audio Studio preview: one processor at full configured depth, ignoring cooldowns and the mode's bus choice.</summary>
    public double Preview(DistortionKind k)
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
            return attack + hold + release;
        }
    }

    /// <summary>Audio Studio preview of a reactive-volume reaction on the playing song.</summary>
    public void PreviewReaction(VolumeReaction reaction)
    {
        lock (_gate)
        {
            var now = _clock.Now;
            if (reaction == VolumeReaction.Breakdown)
            {
                _musicLane.Add(now, (int)DistortionPriority.Preview, _r.DuckDepth * Math.Max(0.4, _r.Strength) * 0.85, 2.2, 1.0, 0.35, RecoveryCurve.Smooth, tag: TagPreview);
                return;
            }
            var saved = _r.Strength;
            _r.Strength = Math.Max(0.4, saved);
            StartReaction(reaction, now, DistortionPriority.Preview, TagPreview);
            _r.Strength = saved;
            LastEvent = "PREVIEW " + reaction.ToString().ToUpperInvariant();
        }
    }

    // ------------------------------------------------------------------ control tick

    /// <summary>Runs staged stages that are due and updates the gain modifiers. Call often (the host ticks it ~20×/s).</summary>
    public void Tick()
    {
        lock (_gate) TickLocked(_clock.Now);
    }

    private void TickLocked(double now)
    {
        var phase = PhaseAt(now);
        if (!double.IsNaN(_toStart))
        {
            if (phase != TakeoverPhase.None && _t.RequireMusic && !MusicPlaying && phase != TakeoverPhase.FadeIn)
                CancelTakeoverLocked(Math.Max(0.6, _toStyle.FadeInSeconds)); // the song stopped: bring the ambience back
            else if (phase == TakeoverPhase.None && now - _toStart >= _toStyle.TotalSeconds)
            {
                _toStart = double.NaN;
                _staged.RemoveAll(stage => stage.Priority == DistortionPriority.Takeover);
                LastEvent = "TAKEOVER — AMBIENCE RESTORED";
                if (_sandevistan && _svPreempted) { _svPreempted = false; EngageSandevistanLocked(now); }
            }
        }
        if (_staged.Count > 0)
        {
            var running = 0;
            for (var i = 0; i < _staged.Count; i++)
            {
                var s = _staged[i];
                if (s.At > now) continue;
                _staged.RemoveAt(i--);
                if (s.Priority == DistortionPriority.Takeover)
                {
                    if (!Active) continue;
                    if (running == 0) for (var j = 0; j < KindCount; j++) if (_busyUntil[j] > now && _busyPriority[j] == _takeoverPriority) running++;
                    if (s.Bus != Bus.Ambient && running >= _toStyle.MaxConcurrent && _busyUntil[(int)s.Kind] <= now) { Dropped++; continue; }
                    if (FireTo(s.Kind, s.Depth * (float)_s.Strength, s.Attack, Math.Min(s.Hold, (float)_s.MaxEffectSeconds), s.Release, _takeoverPriority, now, s.Bus))
                    {
                        if (s.Bus == Bus.Ambient) _takeoverAmbientMask |= 1 << (int)s.Kind;
                        else running++;
                    }
                }
                else if (Active) Fire(s.Kind, s.Depth, s.Hold, s.Priority, now, s.Attack, s.Release);
            }
        }
        _musicLane.Floor = phase != TakeoverPhase.None ? _t.Dominance.MinimumMusic : _r.MinLevel;
        MusicGain = (float)_musicLane.Update(now);
        AmbientGain = (float)_ambientLane.Update(now);
    }

    /// <summary>Session stop / pause / mode change: return everything to neutral over <paramref name="seconds"/>.</summary>
    public void RecoverAll(float seconds)
    {
        lock (_gate)
        {
            var now = _clock.Now;
            _staged.Clear();
            _episode = false;
            _sandevistan = false;
            _svPreempted = false;
            _toStart = double.NaN;
            _musicLane.ReleaseAll(now, seconds);
            _ambientLane.ReleaseAll(now, seconds);
            RecoverLocked(seconds, DistortionPriority.Preview);
        }
    }

    /// <summary>Emergency: forget every state and return both gains to exactly 1 now; the processors are killed by the mixer.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _staged.Clear();
            _episode = false;
            _sandevistan = false;
            _svPreempted = false;
            _toStart = double.NaN;
            _boostUntil = 0;
            Array.Clear(_busyUntil);
            Array.Clear(_busyPriority);
            _musicLane.Clear();
            _ambientLane.Clear();
            MusicGain = 1;
            AmbientGain = 1;
        }
    }

    // ------------------------------------------------------------------ internals

    private bool Active => _s.Enabled && _s.Strength > 0.001 && (_mode.HasMusic() || _mode.HasAmbience());

    private bool Fire(DistortionKind k, float depthScale, float? hold, DistortionPriority priority, double now, float? attack = null, float? release = null)
    {
        var idx = (int)k;
        var sh = Shape[idx];
        var depth = (float)(sh.Depth * depthScale * _s.Strength);
        return FireTo(k, depth, attack ?? sh.Attack, Math.Min(hold ?? sh.Hold, (float)_s.MaxEffectSeconds), release ?? sh.Release, priority, now, Bus.Both);
    }

    private bool FireTo(DistortionKind k, float depth, float a, float h, float r, DistortionPriority priority, double now, Bus bus)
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
        if (depth <= 0.001f) return false;
        var sent = false;
        if (bus != Bus.Ambient && _mode.HasMusic()) { _music(new DistortionCommand(DistortionOp.Trigger, k, depth, a, h, r)); sent = true; }
        if (bus != Bus.Music && _mode.HasAmbience() && (bus == Bus.Ambient || AmbientCompatible(k)))
        {
            var amount = bus == Bus.Ambient ? 1.0 : _s.AmbientAmount;
            if (amount > 0.001) { _ambient(new DistortionCommand(DistortionOp.Trigger, k, depth * (float)amount, a, h, r)); sent = true; }
        }
        if (!sent) return false;
        if (bus != Bus.Ambient || IsTimePitch(k))
        {
            _busyUntil[idx] = Math.Max(_busyUntil[idx], now + a + h + r);
            _busyPriority[idx] = priority;
        }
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
