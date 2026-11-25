using System.Text.Json;
using System.Text.Json.Serialization;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Core.Settings;

public static class AppPaths
{
    /// <summary>Set CYBERPSYCHOSIS_HOME to relocate all data (portable mode / tests).</summary>
    public static string Root
    {
        get
        {
            var overrideDir = Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME");
            return string.IsNullOrWhiteSpace(overrideDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cyberpsychosis")
                : overrideDir;
        }
    }

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string ProfilesDir => Path.Combine(Root, "profiles");
    public static string LogsDir => Path.Combine(Root, "logs");
    public static string ShaderCacheDir => Path.Combine(Root, "shadercache");
    /// <summary>Copies of settings/profiles taken before a schema migration.</summary>
    public static string BackupsDir => Path.Combine(Root, "backups");
}

/// <summary>What the last <see cref="SettingsStore.Load"/> migrated (null = the file was current or absent).</summary>
public sealed record SettingsMigration(int FromSchema, int ToSchema, string? SettingsBackup, string? ProfilesBackup);

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }
}

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON. Writes are atomic (temp file + rename) and a
/// corrupt file is backed up and replaced by defaults instead of crashing the app.
/// </summary>
public sealed class SettingsStore
{
    private readonly object _gate = new();
    private readonly string? _profilesDir;

    /// <param name="profilesDir">Profile folder to back up together with the settings before a migration (optional).</param>
    public SettingsStore(string path, string? profilesDir = null) { FilePath = path; _profilesDir = profilesDir; }
    public string FilePath { get; }
    /// <summary>Set by <see cref="Load"/> when an older file was migrated (backups are taken first).</summary>
    public SettingsMigration? LastMigration { get; private set; }

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
                return new AppSettings { Global = { General = { FirstRun = true } } };
            LastMigration = null;
            try
            {
                var json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options)
                        ?? throw new JsonException("Settings document was empty.");
                var from = s.SchemaVersion;
                if (from < AppSettings.CurrentSchemaVersion) LastMigration = Backup(from);
                return Sanitize(s);
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or InvalidOperationException)
            {
                var backup = FilePath + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
                try { File.Copy(FilePath, backup, overwrite: true); } catch (IOException) { }
                Log.Warn($"Settings file was unreadable ({ex.Message}); backed up to {backup} and reset to defaults.");
                return new AppSettings();
            }
        }
    }

    /// <summary>
    /// Copies the settings file (and the profile folder) into <c>backups</c> before an older schema is migrated, so no stored
    /// value is lost even if the user later wants the old layout back. Failures are logged; migration still proceeds.
    /// </summary>
    private SettingsMigration Backup(int fromSchema)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FilePath))!, "backups");
        string? settingsCopy = null, profilesCopy = null;
        try
        {
            Directory.CreateDirectory(dir);
            settingsCopy = Path.Combine(dir, $"settings-schema{fromSchema}-{stamp}.json");
            File.Copy(FilePath, settingsCopy, overwrite: false);
            if (_profilesDir is not null && Directory.Exists(_profilesDir))
            {
                profilesCopy = Path.Combine(dir, $"profiles-schema{fromSchema}-{stamp}");
                Directory.CreateDirectory(profilesCopy);
                foreach (var f in Directory.EnumerateFiles(_profilesDir, "*.json"))
                    File.Copy(f, Path.Combine(profilesCopy, Path.GetFileName(f)), overwrite: false);
            }
            Log.Info($"Settings schema {fromSchema} → {AppSettings.CurrentSchemaVersion}: backed up to {settingsCopy}" +
                     (profilesCopy is null ? "." : $" and {profilesCopy}."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Settings backup before migration failed ({ex.Message}); migrating anyway (the original file is only replaced atomically).");
        }
        return new SettingsMigration(fromSchema, AppSettings.CurrentSchemaVersion, settingsCopy, profilesCopy);
    }

    public void Save(AppSettings settings)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonDefaults.Options));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }

    public static string Serialize(AppSettings s) => JsonSerializer.Serialize(s, JsonDefaults.Options);

    public static AppSettings Deserialize(string json)
        => Sanitize(JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options) ?? throw new JsonException("Empty settings document."));

    /// <summary>Repairs null sub-objects and clamps global numeric settings into safe ranges.</summary>
    public static AppSettings Sanitize(AppSettings s)
    {
        s.Experience ??= new ExperienceSettings();
        s.Global ??= new GlobalSettings();
        s.ActiveProfile ??= "MEDIUM";
        MigrateAudio(s);
        SanitizeExperience(s.Experience);
        s.CustomEpisodes = Episodes.CustomEpisode.SanitizeLibrary(s.CustomEpisodes);

        var g = s.Global;
        g.Performance ??= new();
        g.Safety ??= new();
        g.EmergencyHotkey ??= new();
        g.PauseHotkey ??= new() { Key = "F10" };
        g.Display ??= new();
        g.General ??= new();
        g.Display.DisabledMonitors ??= new();
        g.Display.PreviewMonitor ??= "";
        g.Performance.FpsCap = Math.Clamp(g.Performance.FpsCap, 15, 144);
        g.Performance.RenderScale = Clamp(g.Performance.RenderScale, 0.5, 1.0, 1.0);
        MigratePerformance(s.SchemaVersion, g.Performance);
        // Schema 2 → 3: Simple Mode is the default for new installs only; existing installs keep the full interface.
        if (s.SchemaVersion < 3) g.General.AdvancedMode = true;
        g.Performance.VisualQuality = Clamp(g.Performance.VisualQuality, 0, 100, 70);
        g.Performance.ShaderQuality = Clamp(g.Performance.ShaderQuality, 0, 100, 70);
        g.Performance.ParticleDetail = Clamp(g.Performance.ParticleDetail, 0, 100, 80);
        g.Performance.TemporalQuality = Clamp(g.Performance.TemporalQuality, 0, 100, 80);
        if (!Enum.IsDefined(g.Performance.AntiAliasing)) g.Performance.AntiAliasing = Rendering.AntiAliasingMode.X4;
        g.FrameSource ??= new();
        if (s.SchemaVersion < 6) MigrateFrameSourceOverrides(s);
        s.SchemaVersion = AppSettings.CurrentSchemaVersion;
        g.Safety.MaxLargeAreaOpacity = Clamp(g.Safety.MaxLargeAreaOpacity, 0.05, 0.5, 0.3);
        g.Safety.MaxFlashesPerSecond = Clamp(g.Safety.MaxFlashesPerSecond, 0, 3, 2);
        g.Safety.SessionLimitMinutes = Math.Round(Clamp(g.Safety.SessionLimitMinutes, 0, SafetySettings.MaxSessionMinutes, 120));
        if (string.IsNullOrWhiteSpace(g.EmergencyHotkey.Key)) g.EmergencyHotkey = new HotkeySettings();
        if (string.IsNullOrWhiteSpace(g.PauseHotkey.Key)) g.PauseHotkey = new HotkeySettings { Key = "F10" };
        g.Sandevistan = (g.Sandevistan ?? new()).Sanitize(g.EmergencyHotkey, g.PauseHotkey);
        g.Gaming = (g.Gaming ?? new()).Sanitize();
        g.FrameSource = (g.FrameSource ?? new()).Sanitize();
        // Schema 3 → 4 (adaptive audio): new objects default when missing; Manual Sandevistan stays the default.
        s.Audio.Sanitize();
        return s;
    }

    /// <summary>
    /// Schema ≤ 4 → 5: audio leaves the visual profile. The audio of the experience that was active when the app last ran
    /// (the user's most recent audio preferences) becomes the global audio settings; output, player state and ambient
    /// replacements move from <c>global</c> into it. Older profile files keep their stored audio on disk (and in the
    /// pre-migration backup) but it is never applied by a profile switch; <see cref="AudioMigration"/> reports differences.
    /// A v5 document always keeps its own <c>audio</c> section; a stray legacy section in it is ignored.
    /// </summary>
    private static void MigrateFrameSourceOverrides(AppSettings s)
    {
        // Schema ≤ 5 → 6: the per-effect "source" parameter (0 = shared source, 1 = Procedural) was saved in the visual
        // profile. It becomes a global per-effect override, so profile switches no longer change it. The global mode,
        // image path and image settings are kept exactly as saved. Saved profile files keep the old value but it is
        // no longer read (the parameter no longer exists).
        foreach (var (id, effect) in s.Experience.Effects)
        {
            if (effect?.Values is null || !effect.Values.Remove(LegacySourceKey, out var v)) continue;
            if (v >= 0.5) s.Global.FrameSource.Overrides.TryAdd(id, FrameSourceMode.Procedural);
        }
    }

    /// <summary>The pre-schema-6 per-effect frame-source parameter key.</summary>
    public const string LegacySourceKey = "source";

    private static void MigrateAudio(AppSettings s)
    {
        var g = s.Global;
        if (s.SchemaVersion < 5)
        {
            if (s.Experience.LegacyAudio is { } legacy) s.Audio = legacy.Clone();
            else if (s.SchemaVersion < 4) s.Audio = new GlobalAudioSettings { Mode = AudioMode.EffectsOnly };
            s.Audio ??= new GlobalAudioSettings();
            if (g.LegacyAudioOutput is { } o) s.Audio.Output = o.Clone();
            if (g.LegacyMusic is { } m) s.Audio.Player = m.Clone();
            if (g.LegacyAmbientTracks is { } t) s.Audio.AmbientTracks = t.Clone();
        }
        s.Audio ??= new GlobalAudioSettings();
        s.Experience.LegacyAudio = null;
        g.LegacyAudioOutput = null;
        g.LegacyMusic = null;
        g.LegacyAmbientTracks = null;
    }

    /// <summary>
    /// Schema 1 → 2: the three-step quality preset becomes the 0–100 Visual Quality slider. A custom render
    /// scale below 1 is kept by switching to Advanced Graphics so the user's choice survives.
    /// </summary>
    private static void MigratePerformance(int schemaVersion, PerformanceSettings p)
    {
        if (schemaVersion >= 2) { p.Quality = null; return; }
        p.VisualQuality = (p.Quality ?? QualityPreset.Balanced) switch
        {
            QualityPreset.Low => 20,
            QualityPreset.High => 70,
            _ => 45,
        };
        if (p.RenderScale < 0.999)
        {
            var baseline = Rendering.RenderQuality.FromSlider(p.VisualQuality);
            p.AdvancedGraphics = true;
            p.AntiAliasing = (Rendering.AntiAliasingMode)baseline.AaSamples;
            p.ShaderQuality = p.VisualQuality;
        }
        p.Quality = null;
    }

    public static void SanitizeExperience(ExperienceSettings e)
    {
        e.Instability ??= new();
        e.Effects ??= new(StringComparer.Ordinal);
        e.Events ??= new();
        e.Episodes = (e.Episodes ?? new()).Sanitize();
        e.Timeline = (e.Timeline ?? new()).Sanitize();
        e.Coverage = Clamp(e.Coverage, 0.1, 1, 0.5);
        e.Events.Frequency = Clamp(e.Events.Frequency, 0, 6, 0.6);
        e.Events.Intensity = Clamp(e.Events.Intensity, 0.2, 1.5, 0.8);
        e.Events.Complexity = Math.Clamp(e.Events.Complexity, 1, 4);
        e.MasterIntensity = Clamp(e.MasterIntensity, 0, 1, 0.5);
        e.MasterFrequency = Clamp(e.MasterFrequency, 0, 2, 1);
        e.MaxSimultaneousEffects = Math.Clamp(e.MaxSimultaneousEffects, 1, 16);
        e.GlobalCooldownSeconds = Clamp(e.GlobalCooldownSeconds, 0, 60, 1.5);
        var i = e.Instability;
        i.Level = Clamp(i.Level, 0, 100, 25);
        i.ProgressiveStart = Clamp(i.ProgressiveStart, 0, 100, 10);
        i.ProgressiveMax = Clamp(i.ProgressiveMax, 0, 100, 60);
        i.ProgressiveMinutes = Clamp(i.ProgressiveMinutes, 1, 600, 30);
        i.RandomMin = Clamp(i.RandomMin, 0, 100, 10);
        i.RandomMax = Clamp(i.RandomMax, 0, 100, 50);
        if (i.RandomMax < i.RandomMin) (i.RandomMin, i.RandomMax) = (i.RandomMax, i.RandomMin);
        i.RandomChangeSeconds = Clamp(i.RandomChangeSeconds, 5, 3600, 45);
        i.TransitionSeconds = Clamp(i.TransitionSeconds, 0.5, 120, 6);
        e.LegacyAudio?.Sanitize();
        e.SandevistanAuto = (e.SandevistanAuto ?? new()).Sanitize();
        // Rebuild with an ordinal comparer in case the deserializer created a default dictionary.
        e.Effects = new Dictionary<string, EffectSettings>(
            e.Effects.Where(kv => kv.Value is not null), StringComparer.Ordinal);
    }

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);
}

/// <summary>Helpers for the v5 audio migration report (profiles whose stored legacy audio differs from the global settings).</summary>
public static class AudioMigration
{
    /// <summary>Readable names of the preferences that differ (empty = equivalent for the user).</summary>
    public static IReadOnlyList<string> Differences(GlobalAudioSettings global, GlobalAudioSettings legacy)
    {
        var d = new List<string>();
        void Cmp<T>(string name, T a, T b) { if (!EqualityComparer<T>.Default.Equals(a, b)) d.Add($"{name}: {b} (global keeps {a})"); }
        Cmp("audio enabled", global.Enabled, legacy.Enabled);
        Cmp("mode", global.Mode, legacy.Mode);
        Cmp("master volume", global.MasterVolume, legacy.MasterVolume);
        Cmp("music volume", global.Mix.MusicVolume, legacy.Mix.MusicVolume);
        Cmp("ambience volume", global.Mix.AmbientVolume, legacy.Mix.AmbientVolume);
        Cmp("effects volume", global.Mix.EffectsVolume, legacy.Mix.EffectsVolume);
        Cmp("music distortion", global.Distortion.Enabled, legacy.Distortion.Enabled);
        Cmp("distortion strength", global.Distortion.Strength, legacy.Distortion.Strength);
        Cmp("time dilation", global.Distortion.TimeDilation, legacy.Distortion.TimeDilation);
        Cmp("sound pack", global.SoundPack, legacy.SoundPack);
        Cmp("quiet mode", global.QuietMode, legacy.QuietMode);
        return d;
    }
}
