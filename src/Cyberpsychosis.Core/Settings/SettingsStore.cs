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
}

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
    public SettingsStore(string path) { FilePath = path; }
    public string FilePath { get; }

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
                return new AppSettings { Global = { General = { FirstRun = true } } };
            try
            {
                var json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options)
                        ?? throw new JsonException("Settings document was empty.");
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
        s.SchemaVersion = AppSettings.CurrentSchemaVersion;
        g.Safety.MaxLargeAreaOpacity = Clamp(g.Safety.MaxLargeAreaOpacity, 0.05, 0.5, 0.3);
        g.Safety.MaxFlashesPerSecond = Clamp(g.Safety.MaxFlashesPerSecond, 0, 3, 2);
        g.Safety.SessionLimitMinutes = Math.Round(Clamp(g.Safety.SessionLimitMinutes, 0, SafetySettings.MaxSessionMinutes, 120));
        if (string.IsNullOrWhiteSpace(g.EmergencyHotkey.Key)) g.EmergencyHotkey = new HotkeySettings();
        if (string.IsNullOrWhiteSpace(g.PauseHotkey.Key)) g.PauseHotkey = new HotkeySettings { Key = "F10" };
        g.Sandevistan = (g.Sandevistan ?? new()).Sanitize(g.EmergencyHotkey, g.PauseHotkey);
        g.Gaming = (g.Gaming ?? new()).Sanitize();
        // Schema 3 → 4 (adaptive audio): new objects default when missing; existing profiles keep EffectsOnly audio
        // and Manual Sandevistan, so nothing sounds or engages differently until the user opts in.
        g.AudioOutput = (g.AudioOutput ?? new()).Sanitize();
        g.Music = (g.Music ?? new()).Sanitize();
        g.AmbientTracks = (g.AmbientTracks ?? new()).Sanitize();
        return s;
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
        e.Audio ??= new();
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
        e.Audio.Sanitize();
        e.SandevistanAuto = (e.SandevistanAuto ?? new()).Sanitize();
        // Rebuild with an ordinal comparer in case the deserializer created a default dictionary.
        e.Effects = new Dictionary<string, EffectSettings>(
            e.Effects.Where(kv => kv.Value is not null), StringComparer.Ordinal);
    }

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);
}
