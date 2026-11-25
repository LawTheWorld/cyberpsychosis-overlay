namespace Cyberpsychosis.Core.Model;

public enum SoundReviewStatus { Review, Approved, Disabled }
public enum SoundMoment { Activation, Escalation, Peak, Collapse, Recovery }

/// <summary>One entry in the global, local-only sound review manifest. Approval points at a private imported copy.</summary>
public sealed record EffectSoundReview(string CandidatePath = "", string ClipId = "",
    SoundReviewStatus Status = SoundReviewStatus.Review, double Frequency = 1, SoundMoment Moment = SoundMoment.Activation);

/// <summary>Which sources the app mixes. Switchable live; independent of the master on/off switch.</summary>
public enum AudioMode
{
    /// <summary>Only the individual visual-effect sounds (the behaviour before adaptive audio existed).</summary>
    EffectsOnly,
    /// <summary>Intensity-following ambient soundtrack + effect sounds.</summary>
    AdaptiveAmbience,
    /// <summary>The user's own music + effect sounds.</summary>
    CustomMusic,
    /// <summary>User music + adaptive ambience + effect sounds, mixed with ducking.</summary>
    Hybrid,
    /// <summary>Everything silent.</summary>
    Muted,
}

/// <summary>Crossfade shape between two ambient bands.</summary>
public enum CrossfadeCurve { EqualPower, Linear, SCurve }

/// <summary>Music time-dilation flavour.</summary>
public enum TimeDilationMode
{
    /// <summary>Speed and pitch drop together (resampling, like a slowing tape).</summary>
    Tape,
    /// <summary>Tempo slows while pitch stays approximately stable (granular overlap-add stretch).</summary>
    PitchPreserving,
}

/// <summary>Real-time processors of the music-distortion engine. The original files are never modified.</summary>
public enum DistortionKind
{
    TimeDilation,
    PitchDrop,
    PitchRise,
    PitchSweep,
    MicroPitch,
    Stutter,
    Bitcrush,
    Dropout,
    StereoDesync,
    StereoSweep,
    Saturation,
    Echo,
    /// <summary>Resonant low-pass sweep (down and back up).</summary>
    FilterSweep,
    /// <summary>Short, level-limited digital crackle bursts.</summary>
    DigitalTransient,
    /// <summary>Unstable level (tremolo-like wobble with a random rate).</summary>
    VolumeInstability,
}

public static class AudioModes
{
    public static bool HasMusic(this AudioMode m) => m is AudioMode.CustomMusic or AudioMode.Hybrid;
    public static bool HasAmbience(this AudioMode m) => m is AudioMode.AdaptiveAmbience or AudioMode.Hybrid;
    public static bool HasEffects(this AudioMode m) => m != AudioMode.Muted;

    /// <summary>The mode for the Simple-mode MUSIC / AMBIENCE switches (effect sounds stay on unless the user mutes).</summary>
    public static AudioMode Compose(bool music, bool ambience) => (music, ambience) switch
    {
        (true, true) => AudioMode.Hybrid,
        (true, false) => AudioMode.CustomMusic,
        (false, true) => AudioMode.AdaptiveAmbience,
        _ => AudioMode.EffectsOnly,
    };
}

/// <summary>Bus levels of the hybrid mixer. All gain is inside the app; Windows volume is never touched.</summary>
public sealed class AudioMixSettings
{
    /// <summary>User music bus, 0..1.</summary>
    public double MusicVolume { get; set; } = 0.75;
    /// <summary>Adaptive ambience bus, 0..1.</summary>
    public double AmbientVolume { get; set; } = 0.30;
    /// <summary>Visual-effect sound bus, 0..1.5.</summary>
    public double EffectsVolume { get; set; } = 0.55;
    /// <summary>How far ambience is pushed under loud music, 0..1 (1 ≈ −12 dB at full music level).</summary>
    public double Ducking { get; set; } = 0.5;
    /// <summary>Temporary ambience lift during cyberpsychosis episodes / director events, 0..6 dB.</summary>
    public double EpisodeBoostDb { get; set; } = 3;

    public AudioMixSettings Clone() => (AudioMixSettings)MemberwiseClone();

    public AudioMixSettings Sanitize()
    {
        MusicVolume = Clamp(MusicVolume, 0, 1, 0.75);
        AmbientVolume = Clamp(AmbientVolume, 0, 1, 0.30);
        EffectsVolume = Clamp(EffectsVolume, 0, 1.5, 0.55);
        Ducking = Clamp(Ducking, 0, 1, 0.5);
        EpisodeBoostDb = Clamp(EpisodeBoostDb, 0, 6, 3);
        return this;
    }

    internal static double Clamp(double v, double lo, double hi, double fb) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fb;
}

/// <summary>Adaptive ambient soundtrack behaviour (five intensity bands).</summary>
public sealed class AmbientSettings
{
    public const int Bands = 5;

    /// <summary>Crossfade length when the band changes (1..30 s).</summary>
    public double CrossfadeSeconds { get; set; } = 6;
    public CrossfadeCurve Curve { get; set; } = CrossfadeCurve.EqualPower;
    /// <summary>Intensity must pass a band boundary by this many percentage points before a change is considered (0..15).</summary>
    public double HysteresisPercent { get; set; } = 4;
    /// <summary>…and stay past it for this long (0..30 s). Prevents flapping when intensity hovers at a threshold.</summary>
    public double HoldSeconds { get; set; } = 4;
    /// <summary>Short glitch/stutter on the ambience when the band changes.</summary>
    public bool GlitchTransitions { get; set; } = true;
    /// <summary>Per-band trim, 0..1.5 (index 0 = band 1).</summary>
    public List<double> BandVolumes { get; set; } = [1, 1, 1, 1, 1];
    /// <summary>Per-band loop (true) or play once and hold silence until the band changes (false).</summary>
    public List<bool> BandLoop { get; set; } = [true, true, true, true, true];

    public AmbientSettings Clone() => new()
    {
        CrossfadeSeconds = CrossfadeSeconds, Curve = Curve, HysteresisPercent = HysteresisPercent, HoldSeconds = HoldSeconds,
        GlitchTransitions = GlitchTransitions, BandVolumes = new(BandVolumes ?? []), BandLoop = new(BandLoop ?? []),
    };

    public AmbientSettings Sanitize()
    {
        CrossfadeSeconds = AudioMixSettings.Clamp(CrossfadeSeconds, 1, 30, 6);
        HysteresisPercent = AudioMixSettings.Clamp(HysteresisPercent, 0, 15, 4);
        HoldSeconds = AudioMixSettings.Clamp(HoldSeconds, 0, 30, 4);
        if (!Enum.IsDefined(Curve)) Curve = CrossfadeCurve.EqualPower;
        BandVolumes = Fix(BandVolumes, 1).Select(v => AudioMixSettings.Clamp(v, 0, 1.5, 1)).ToList();
        BandLoop = Fix(BandLoop, true);
        return this;
    }

    private static List<T> Fix<T>(List<T>? list, T fill)
    {
        var l = (list ?? []).Take(Bands).ToList();
        while (l.Count < Bands) l.Add(fill);
        return l;
    }
}

/// <summary>Real-time music distortion (applied to the user's music and, scaled, to the ambience).</summary>
public sealed class MusicDistortionSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Global depth of every processor, 0..1.</summary>
    public double Strength { get; set; } = 0.6;
    /// <summary>How much of each compatible event the ambience receives, 0..1 (0 = ambience never distorted).</summary>
    public double AmbientAmount { get; set; } = 0.6;
    public TimeDilationMode TimeDilation { get; set; } = TimeDilationMode.Tape;
    /// <summary>Playback speed at full slowdown (0.35..0.95).</summary>
    public double SlowdownFactor { get; set; } = 0.55;
    /// <summary>Ramp into a time/pitch effect (0.05..3 s).</summary>
    public double TransitionSeconds { get; set; } = 0.6;
    /// <summary>Ramp back to normal (0.1..4 s).</summary>
    public double RecoverySeconds { get; set; } = 0.9;
    /// <summary>Longest any single distortion may hold (1..20 s); Sandevistan follows its own engagement up to this.</summary>
    public double MaxEffectSeconds { get; set; } = 10;
    /// <summary>Largest pitch movement in semitones (0..7).</summary>
    public double MaxPitchSemitones { get; set; } = 3;
    public double StutterLengthMs { get; set; } = 90;
    public int StutterRepeats { get; set; } = 4;
    /// <summary>Chance per stutter window that a repeat happens (0.1..1).</summary>
    public double StutterDensity { get; set; } = 0.6;
    /// <summary>Bit depth at full bitcrush (3..12).</summary>
    public double BitDepth { get; set; } = 6;
    /// <summary>Sample-and-hold factor at full bitcrush (1..16).</summary>
    public double DownsampleFactor { get; set; } = 6;
    public double DropoutMs { get; set; } = 140;
    /// <summary>Largest left/right delay in milliseconds (0..25).</summary>
    public double StereoDelayMs { get; set; } = 12;
    /// <summary>Saturation drive at full depth (0..18 dB). Output is level-compensated and limited.</summary>
    public double DriveDb { get; set; } = 9;
    /// <summary>Processors allowed at the same time (1..6). Lower-priority requests are dropped when full.</summary>
    public int MaxConcurrent { get; set; } = 3;
    /// <summary>Minimum seconds between two ordinary (non-Sandevistan, non-episode) distortion events.</summary>
    public double CooldownSeconds { get; set; } = 1.2;
    /// <summary>
    /// How often eligible visual moments distort the music, 0..1 (Simple-mode DISTORTION FREQUENCY). Drives the chance per
    /// eligible effect and the gap between events (<see cref="EffectiveChance"/>, <see cref="EffectiveCooldown"/>); the
    /// minimum cooldown above and the concurrency cap still apply, so 100 % is frequent but never continuous.
    /// </summary>
    public double Frequency { get; set; } = 0.5;
    /// <summary>Advanced: extra multiplier on the frequency-derived chance, 0..1.</summary>
    public double Probability { get; set; } = 1.0;

    /// <summary>Chance that an eligible effect produces distortion (0 at frequency 0, 1 × probability at 100 %).</summary>
    public double EffectiveChance => Frequency <= 0.001 ? 0 : Math.Clamp((0.12 + 0.88 * Frequency) * Probability, 0, 1);
    /// <summary>Seconds between two ordinary distortion events: 10 s at frequency 0 → the minimum cooldown at 100 %.</summary>
    public double EffectiveCooldown => Math.Max(CooldownSeconds, 10 - 9.2 * Math.Clamp(Frequency, 0, 1));
    /// <summary>Visual source id (effect id, "sandevistan", "episode", "event") → processors. Missing = built-in default.</summary>
    public Dictionary<string, List<DistortionKind>> Mappings { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Processors the user switched off (never used, whatever the mapping says).</summary>
    public List<DistortionKind> Disabled { get; set; } = [];

    public MusicDistortionSettings Clone() => new()
    {
        Enabled = Enabled, Strength = Strength, AmbientAmount = AmbientAmount, TimeDilation = TimeDilation, SlowdownFactor = SlowdownFactor,
        TransitionSeconds = TransitionSeconds, RecoverySeconds = RecoverySeconds, MaxEffectSeconds = MaxEffectSeconds,
        MaxPitchSemitones = MaxPitchSemitones, StutterLengthMs = StutterLengthMs, StutterRepeats = StutterRepeats, StutterDensity = StutterDensity,
        BitDepth = BitDepth, DownsampleFactor = DownsampleFactor, DropoutMs = DropoutMs, StereoDelayMs = StereoDelayMs, DriveDb = DriveDb,
        MaxConcurrent = MaxConcurrent, CooldownSeconds = CooldownSeconds, Frequency = Frequency, Probability = Probability,
        Mappings = (Mappings ?? new()).ToDictionary(kv => kv.Key, kv => new List<DistortionKind>(kv.Value ?? []), StringComparer.Ordinal),
        Disabled = new(Disabled ?? []),
    };

    public MusicDistortionSettings Sanitize()
    {
        static double C(double v, double lo, double hi, double fb) => AudioMixSettings.Clamp(v, lo, hi, fb);
        Strength = C(Strength, 0, 1, 0.6);
        AmbientAmount = C(AmbientAmount, 0, 1, 0.6);
        if (!Enum.IsDefined(TimeDilation)) TimeDilation = TimeDilationMode.Tape;
        SlowdownFactor = C(SlowdownFactor, 0.35, 0.95, 0.55);
        TransitionSeconds = C(TransitionSeconds, 0.05, 3, 0.6);
        RecoverySeconds = C(RecoverySeconds, 0.1, 4, 0.9);
        MaxEffectSeconds = C(MaxEffectSeconds, 1, 20, 10);
        MaxPitchSemitones = C(MaxPitchSemitones, 0, 7, 3);
        StutterLengthMs = C(StutterLengthMs, 20, 400, 90);
        StutterRepeats = Math.Clamp(StutterRepeats, 1, 16);
        StutterDensity = C(StutterDensity, 0.1, 1, 0.6);
        BitDepth = C(BitDepth, 3, 12, 6);
        DownsampleFactor = C(DownsampleFactor, 1, 16, 6);
        DropoutMs = C(DropoutMs, 20, 600, 140);
        StereoDelayMs = C(StereoDelayMs, 0, 25, 12);
        DriveDb = C(DriveDb, 0, 18, 9);
        MaxConcurrent = Math.Clamp(MaxConcurrent, 1, 6);
        CooldownSeconds = C(CooldownSeconds, 0.3, 30, 1.2);
        Frequency = C(Frequency, 0, 1, 0.5);
        Probability = C(Probability, 0, 1, 1);
        Mappings = (Mappings ?? new())
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key))
            .ToDictionary(kv => kv.Key, kv => (kv.Value ?? []).Where(Enum.IsDefined).Distinct().Take(4).ToList(), StringComparer.Ordinal);
        Disabled = (Disabled ?? []).Where(Enum.IsDefined).Distinct().ToList();
        return this;
    }
}

/// <summary>Machine-level audio output preferences.</summary>
public sealed class AudioOutputSettings
{
    /// <summary>Endpoint id of the render device; empty = the Windows default device (followed when it changes).</summary>
    public string DeviceId { get; set; } = "";
    /// <summary>Shared-mode buffer latency in milliseconds (20..200).</summary>
    public int BufferMs { get; set; } = 40;

    public AudioOutputSettings Clone() => (AudioOutputSettings)MemberwiseClone();
    public AudioOutputSettings Sanitize()
    {
        DeviceId ??= "";
        BufferMs = Math.Clamp(BufferMs, 20, 200);
        return this;
    }
}

public enum RepeatMode { Off, Track, Playlist }

/// <summary>Machine-level music-player state (file references only; nothing is copied or uploaded).</summary>
public sealed class MusicPlayerSettings
{
    /// <summary>Name of the last selected playlist (file in %APPDATA%\Cyberpsychosis\playlists).</summary>
    public string LastPlaylist { get; set; } = "Default";
    public int LastTrackIndex { get; set; }
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; } = RepeatMode.Playlist;
    /// <summary>Resume the last song when the app starts. Off by default: music never starts on its own.</summary>
    public bool ResumeOnStartup { get; set; }
    public bool KeepPlayingAfterSession { get; set; }

    public MusicPlayerSettings Clone() => (MusicPlayerSettings)MemberwiseClone();
    public MusicPlayerSettings Sanitize()
    {
        LastPlaylist ??= "";
        LastTrackIndex = Math.Max(0, LastTrackIndex);
        if (!Enum.IsDefined(Repeat)) Repeat = RepeatMode.Playlist;
        return this;
    }
}

/// <summary>User replacements for the bundled ambient bands (machine level: local file references, never copied).</summary>
public sealed class AmbientTrackSettings
{
    /// <summary>Index 0 = band 1. Empty = use the bundled approved track.</summary>
    public List<string> Replacements { get; set; } = ["", "", "", "", ""];

    public AmbientTrackSettings Clone() => new() { Replacements = new(Replacements ?? []) };
    public AmbientTrackSettings Sanitize()
    {
        var l = (Replacements ?? []).Take(AmbientSettings.Bands).Select(x => x ?? "").ToList();
        while (l.Count < AmbientSettings.Bands) l.Add("");
        Replacements = l;
        return this;
    }
}

/// <summary>How a reactive volume change recovers to the user's level.</summary>
public enum RecoveryCurve
{
    /// <summary>Ease-in-out (smoothstep): no audible corner at either end.</summary>
    Smooth,
    Linear,
    /// <summary>Fast start, long tail (like a gain riding back).</summary>
    Exponential,
    /// <summary>Holds low, then returns quickly (the "sudden recovery" of a breakdown).</summary>
    Snap,
}

/// <summary>What a visual moment does to the music level (a runtime modifier; the saved slider is never touched).</summary>
public enum VolumeReaction
{
    None,
    /// <summary>Brief dip (major glitch).</summary>
    Dip,
    /// <summary>Sudden controlled dip with a fast attack (optical failure).</summary>
    SuddenDip,
    /// <summary>Unstable modulation for a few seconds (neural overload).</summary>
    Instability,
    /// <summary>Gradual reduction, then a sudden recovery (breakdown).</summary>
    Breakdown,
}

/// <summary>
/// Reactive music volume. The effective music level is <c>slider × modifier</c>, where the modifier comes from short
/// envelopes started by visual moments; it is bounded by <see cref="MinLevel"/>/<see cref="MaxLift"/> and always returns
/// to 1. Nothing here ever changes <see cref="AudioMixSettings.MusicVolume"/>.
/// </summary>
public sealed class ReactiveMusicSettings
{
    /// <summary>Simple-mode REACTIVE MUSIC VOLUME on/off.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Simple-mode strength, 0..1: scales every dip and wobble.</summary>
    public double Strength { get; set; } = 0.5;
    /// <summary>How often eligible visual moments move the level, 0..1.</summary>
    public double Frequency { get; set; } = 0.5;
    /// <summary>Deepest dip at full strength, as a fraction of the user's level (0.1..0.9).</summary>
    public double DuckDepth { get; set; } = 0.6;
    /// <summary>Attack of a dip (0.01..1 s). Even the fastest is a ramp, never a step.</summary>
    public double AttackSeconds { get; set; } = 0.08;
    /// <summary>Recovery to the user's level (0.1..6 s).</summary>
    public double ReleaseSeconds { get; set; } = 1.2;
    /// <summary>Wobble depth of <see cref="VolumeReaction.Instability"/> at full strength (0..1).</summary>
    public double FluctuationStrength { get; set; } = 0.5;
    /// <summary>Lowest effective level relative to the slider (0..0.9): automation never goes below it.</summary>
    public double MinLevel { get; set; } = 0.25;
    /// <summary>Largest lift above the slider during fluctuations (0..0.25, ≈ +2 dB). 0 = never louder than the slider.</summary>
    public double MaxLift { get; set; } = 0.06;
    public RecoveryCurve Curve { get; set; } = RecoveryCurve.Smooth;
    /// <summary>Minimum seconds between two effect-driven reactions (0.5..30).</summary>
    public double CooldownSeconds { get; set; } = 2.5;
    /// <summary>Effect id → reaction (missing = built-in default; <see cref="VolumeReaction.None"/> disables it).</summary>
    public Dictionary<string, VolumeReaction> Reactions { get; set; } = new(StringComparer.Ordinal);

    public ReactiveMusicSettings Clone() => new()
    {
        Enabled = Enabled, Strength = Strength, Frequency = Frequency, DuckDepth = DuckDepth, AttackSeconds = AttackSeconds,
        ReleaseSeconds = ReleaseSeconds, FluctuationStrength = FluctuationStrength, MinLevel = MinLevel, MaxLift = MaxLift,
        Curve = Curve, CooldownSeconds = CooldownSeconds, Reactions = new(Reactions ?? new(), StringComparer.Ordinal),
    };

    public ReactiveMusicSettings Sanitize()
    {
        static double C(double v, double lo, double hi, double fb) => AudioMixSettings.Clamp(v, lo, hi, fb);
        Strength = C(Strength, 0, 1, 0.5);
        Frequency = C(Frequency, 0, 1, 0.5);
        DuckDepth = C(DuckDepth, 0.1, 0.9, 0.6);
        AttackSeconds = C(AttackSeconds, 0.01, 1, 0.08);
        ReleaseSeconds = C(ReleaseSeconds, 0.1, 6, 1.2);
        FluctuationStrength = C(FluctuationStrength, 0, 1, 0.5);
        MinLevel = C(MinLevel, 0, 0.9, 0.25);
        MaxLift = C(MaxLift, 0, 0.25, 0.06);
        if (!Enum.IsDefined(Curve)) Curve = RecoveryCurve.Smooth;
        CooldownSeconds = C(CooldownSeconds, 0.5, 30, 2.5);
        Reactions = new((Reactions ?? new()).Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && Enum.IsDefined(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal);
        return this;
    }
}

/// <summary>The three CYBERPSYCHO music takeover styles.</summary>
public enum TakeoverStyle
{
    /// <summary>Smooth: ambience fades away, the song leads with occasional controlled time distortion, ambience returns.</summary>
    Cinematic,
    /// <summary>Abrupt: the ambience fragments and cuts, the song glitches (pitch drops, stutters), ambience glitches back.</summary>
    GlitchCut,
    /// <summary>Most intense: unstable ambience collapses, the song is driven through a sequenced chain of distortions,
    /// drops low, then everything recovers.</summary>
    TotalBreakdown,
}

/// <summary>Per-style timing and depth. Each style keeps its own values, so switching styles never loses customisations.</summary>
public sealed class TakeoverStyleSettings
{
    /// <summary>Ambience fade-out (0.1..6 s).</summary>
    public double FadeOutSeconds { get; set; } = 1.5;
    /// <summary>How long the song leads alone (1..20 s).</summary>
    public double SpotlightSeconds { get; set; } = 3.5;
    /// <summary>Ambience fade-in (0.2..10 s).</summary>
    public double FadeInSeconds { get; set; } = 2.0;
    /// <summary>Distort the song during the spotlight.</summary>
    public bool Distortion { get; set; } = true;
    /// <summary>Depth of the takeover's distortions (0..1).</summary>
    public double DistortionStrength { get; set; } = 0.6;
    /// <summary>Music level reduction at the takeover's lowest point, relative to the slider (0..0.8).</summary>
    public double DuckDepth { get; set; } = 0.15;
    /// <summary>Music level wobble during the spotlight (0..1).</summary>
    public double VolumeFluctuation { get; set; } = 0.2;
    /// <summary>Largest pitch movement in semitones (0..7).</summary>
    public double PitchRange { get; set; } = 2;
    /// <summary>Slowest playback speed during time dilation (0.4..1; 1 = no dilation).</summary>
    public double TimeDilation { get; set; } = 0.8;
    /// <summary>Stutter density (0..1).</summary>
    public double StutterDensity { get; set; } = 0.2;
    public RecoveryCurve Recovery { get; set; } = RecoveryCurve.Smooth;
    /// <summary>Distortions this style may run at once (1..4).</summary>
    public int MaxConcurrent { get; set; } = 2;

    public double TotalSeconds => FadeOutSeconds + SpotlightSeconds + FadeInSeconds;

    public static TakeoverStyleSettings DefaultsFor(TakeoverStyle style) => style switch
    {
        TakeoverStyle.GlitchCut => new()
        {
            FadeOutSeconds = 0.35, SpotlightSeconds = 3.0, FadeInSeconds = 0.8, DistortionStrength = 0.75, DuckDepth = 0.2,
            VolumeFluctuation = 0.3, PitchRange = 3, TimeDilation = 1, StutterDensity = 0.7, Recovery = RecoveryCurve.Snap, MaxConcurrent = 2,
        },
        TakeoverStyle.TotalBreakdown => new()
        {
            FadeOutSeconds = 2.2, SpotlightSeconds = 5.0, FadeInSeconds = 3.0, DistortionStrength = 0.85, DuckDepth = 0.45,
            VolumeFluctuation = 0.55, PitchRange = 4, TimeDilation = 0.65, StutterDensity = 0.5, Recovery = RecoveryCurve.Exponential, MaxConcurrent = 3,
        },
        _ => new(),
    };

    public TakeoverStyleSettings Clone() => (TakeoverStyleSettings)MemberwiseClone();

    public TakeoverStyleSettings Sanitize(TakeoverStyle style)
    {
        var d = DefaultsFor(style);
        static double C(double v, double lo, double hi, double fb) => AudioMixSettings.Clamp(v, lo, hi, fb);
        FadeOutSeconds = C(FadeOutSeconds, 0.1, 6, d.FadeOutSeconds);
        SpotlightSeconds = C(SpotlightSeconds, 1, 20, d.SpotlightSeconds);
        FadeInSeconds = C(FadeInSeconds, 0.2, 10, d.FadeInSeconds);
        DistortionStrength = C(DistortionStrength, 0, 1, d.DistortionStrength);
        DuckDepth = C(DuckDepth, 0, 0.8, d.DuckDepth);
        VolumeFluctuation = C(VolumeFluctuation, 0, 1, d.VolumeFluctuation);
        PitchRange = C(PitchRange, 0, 7, d.PitchRange);
        TimeDilation = C(TimeDilation, 0.4, 1, d.TimeDilation);
        StutterDensity = C(StutterDensity, 0, 1, d.StutterDensity);
        if (!Enum.IsDefined(Recovery)) Recovery = d.Recovery;
        MaxConcurrent = Math.Clamp(MaxConcurrent, 1, 4);
        return this;
    }
}

/// <summary>
/// CYBERPSYCHO music takeover. During a major breakdown the ambience steps aside so the user's song leads, then returns.
/// Only runs in HYBRID mode while a song is actually playing (unless <see cref="RequireMusic"/> is off), never restarts or
/// seeks the song, and is cancelled by pause, stop and emergency stop.
/// </summary>
public enum MixingFocus { Dynamic, MusicFocus, AmbientFocus, Custom }

public sealed class DominanceSettings
{
    public double Shift { get; set; } = 0.8;
    public MixingFocus Focus { get; set; } = MixingFocus.Dynamic;
    public double Duck { get; set; } = 0.95;
    public double Boost { get; set; } = 0.45;
    public double MusicOut { get; set; } = 1.5;
    public double MusicIn { get; set; } = 2;
    public double AmbientOut { get; set; } = 2;
    public double AmbientIn { get; set; } = 1.5;
    public double Hold { get; set; } = 3;
    public double MinimumMusic { get; set; } = 0.08;
    public double MaximumAmbient { get; set; } = 1.5;
    public RecoveryCurve Curve { get; set; } = RecoveryCurve.Smooth;
    public Dictionary<string, MixingFocus> Overrides { get; set; } = new();

    public DominanceSettings Clone()
    {
        var copy = (DominanceSettings)MemberwiseClone();
        copy.Overrides = new(Overrides ?? new());
        return copy;
    }

    public DominanceSettings Sanitize()
    {
        static double Clamp(double value, double min, double max, double fallback) =>
            AudioMixSettings.Clamp(value, min, max, fallback);
        Shift = Clamp(Shift, 0, 1, 0.8);
        Duck = Clamp(Duck, 0, 1, 0.95);
        Boost = Clamp(Boost, 0, 0.5, 0.45);
        MusicOut = Clamp(MusicOut, 0.1, 10, 1.5);
        MusicIn = Clamp(MusicIn, 0.1, 10, 2);
        AmbientOut = Clamp(AmbientOut, 0.1, 10, 2);
        AmbientIn = Clamp(AmbientIn, 0.1, 10, 1.5);
        Hold = Clamp(Hold, 0.2, 20, 3);
        MinimumMusic = Clamp(MinimumMusic, 0, 1, 0.08);
        MaximumAmbient = Clamp(MaximumAmbient, 1, 1.5, 1.5);
        if (!Enum.IsDefined(Focus)) Focus = MixingFocus.Dynamic;
        if (!Enum.IsDefined(Curve)) Curve = RecoveryCurve.Smooth;
        Overrides ??= new();
        return this;
    }
}

public sealed class MusicTakeoverSettings
{
    public bool Enabled { get; set; } = true;
    public DominanceSettings Dominance { get; set; } = new();
    public TakeoverStyle Style { get; set; } = TakeoverStyle.Cinematic;
    public TakeoverStyleSettings Cinematic { get; set; } = TakeoverStyleSettings.DefaultsFor(TakeoverStyle.Cinematic);
    public TakeoverStyleSettings GlitchCut { get; set; } = TakeoverStyleSettings.DefaultsFor(TakeoverStyle.GlitchCut);
    public TakeoverStyleSettings TotalBreakdown { get; set; } = TakeoverStyleSettings.DefaultsFor(TakeoverStyle.TotalBreakdown);
    /// <summary>Chance that an eligible breakdown becomes a takeover (0..1).</summary>
    public double Frequency { get; set; } = 0.7;
    /// <summary>Minimum seconds between two takeovers (10..600).</summary>
    public double CooldownSeconds { get; set; } = 45;
    /// <summary>Trigger when a major cyberpsychosis episode starts.</summary>
    public bool TriggerOnMajorEpisodes { get; set; } = true;
    /// <summary>Episode complexity that counts as "major" (2..4).</summary>
    public int MinEpisodeComplexity { get; set; } = 3;
    /// <summary>Trigger when the live intensity enters the CYBERPSYCHO band (&gt; 80 %).</summary>
    public bool TriggerOnCyberpsychoBand { get; set; } = true;
    /// <summary>Only take over while a song is playing (default). Off = the ambience may also step aside into silence.</summary>
    public bool RequireMusic { get; set; } = true;

    public TakeoverStyleSettings For(TakeoverStyle style) => style switch
    {
        TakeoverStyle.GlitchCut => GlitchCut,
        TakeoverStyle.TotalBreakdown => TotalBreakdown,
        _ => Cinematic,
    };

    public TakeoverStyleSettings Current => For(Style);

    public MusicTakeoverSettings Clone() => new()
    {
        Enabled = Enabled, Dominance = (Dominance ?? new()).Clone(), Style = Style, Cinematic = (Cinematic ?? new()).Clone(), GlitchCut = (GlitchCut ?? new()).Clone(),
        TotalBreakdown = (TotalBreakdown ?? new()).Clone(), Frequency = Frequency, CooldownSeconds = CooldownSeconds,
        TriggerOnMajorEpisodes = TriggerOnMajorEpisodes, MinEpisodeComplexity = MinEpisodeComplexity,
        TriggerOnCyberpsychoBand = TriggerOnCyberpsychoBand, RequireMusic = RequireMusic,
    };

    public MusicTakeoverSettings Sanitize()
    {
        Dominance = (Dominance ?? new()).Sanitize();
        if (!Enum.IsDefined(Style)) Style = TakeoverStyle.Cinematic;
        Cinematic = (Cinematic ?? TakeoverStyleSettings.DefaultsFor(TakeoverStyle.Cinematic)).Sanitize(TakeoverStyle.Cinematic);
        GlitchCut = (GlitchCut ?? TakeoverStyleSettings.DefaultsFor(TakeoverStyle.GlitchCut)).Sanitize(TakeoverStyle.GlitchCut);
        TotalBreakdown = (TotalBreakdown ?? TakeoverStyleSettings.DefaultsFor(TakeoverStyle.TotalBreakdown)).Sanitize(TakeoverStyle.TotalBreakdown);
        Frequency = AudioMixSettings.Clamp(Frequency, 0, 1, 0.7);
        CooldownSeconds = AudioMixSettings.Clamp(CooldownSeconds, 10, 600, 45);
        MinEpisodeComplexity = Math.Clamp(MinEpisodeComplexity, 2, 4);
        return this;
    }
}

/// <summary>How the music and ambience follow a Sandevistan engagement. Global: the same for every visual profile.</summary>
public sealed class SandevistanAudioSettings
{
    /// <summary>Slow the music/ambience while engaged (style and speed: the distortion's time-dilation settings).</summary>
    public bool TimeDilation { get; set; } = true;
    /// <summary>Music level while engaged, relative to the slider (0.3..1).</summary>
    public double MusicLevel { get; set; } = 0.85;
    /// <summary>Ambience level while engaged, relative to its slider (0..1).</summary>
    public double AmbientLevel { get; set; } = 0.6;
    /// <summary>Level transition in/out (0.1..3 s).</summary>
    public double TransitionSeconds { get; set; } = 0.6;

    public SandevistanAudioSettings Clone() => (SandevistanAudioSettings)MemberwiseClone();
    public SandevistanAudioSettings Sanitize()
    {
        MusicLevel = AudioMixSettings.Clamp(MusicLevel, 0.3, 1, 0.85);
        AmbientLevel = AudioMixSettings.Clamp(AmbientLevel, 0, 1, 0.6);
        TransitionSeconds = AudioMixSettings.Clamp(TransitionSeconds, 0.1, 3, 0.6);
        return this;
    }
}
