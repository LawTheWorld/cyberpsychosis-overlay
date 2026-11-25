namespace Cyberpsychosis.Core.Model;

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
}

public static class AudioModes
{
    public static bool HasMusic(this AudioMode m) => m is AudioMode.CustomMusic or AudioMode.Hybrid;
    public static bool HasAmbience(this AudioMode m) => m is AudioMode.AdaptiveAmbience or AudioMode.Hybrid;
    public static bool HasEffects(this AudioMode m) => m != AudioMode.Muted;
}

/// <summary>Bus levels of the hybrid mixer. All gain is inside the app; Windows volume is never touched.</summary>
public sealed class AudioMixSettings
{
    /// <summary>User music bus, 0..1.</summary>
    public double MusicVolume { get; set; } = 0.7;
    /// <summary>Adaptive ambience bus, 0..1.</summary>
    public double AmbientVolume { get; set; } = 0.45;
    /// <summary>Visual-effect sound bus, 0..1.5.</summary>
    public double EffectsVolume { get; set; } = 1.0;
    /// <summary>How far ambience is pushed under loud music, 0..1 (1 ≈ −12 dB at full music level).</summary>
    public double Ducking { get; set; } = 0.5;
    /// <summary>Temporary ambience lift during cyberpsychosis episodes / director events, 0..6 dB.</summary>
    public double EpisodeBoostDb { get; set; } = 3;

    public AudioMixSettings Clone() => (AudioMixSettings)MemberwiseClone();

    public AudioMixSettings Sanitize()
    {
        MusicVolume = Clamp(MusicVolume, 0, 1, 0.7);
        AmbientVolume = Clamp(AmbientVolume, 0, 1, 0.45);
        EffectsVolume = Clamp(EffectsVolume, 0, 1.5, 1);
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
        MaxConcurrent = MaxConcurrent, CooldownSeconds = CooldownSeconds,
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
        CooldownSeconds = C(CooldownSeconds, 0, 30, 1.2);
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
    public string LastPlaylist { get; set; } = "";
    public int LastTrackIndex { get; set; }
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; } = RepeatMode.Playlist;
    /// <summary>Resume the last song when the app starts. Off by default: music never starts on its own.</summary>
    public bool ResumeOnStartup { get; set; }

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
