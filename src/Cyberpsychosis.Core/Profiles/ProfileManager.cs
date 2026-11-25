using System.Text.Json;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;

namespace Cyberpsychosis.Core.Profiles;

/// <summary>Official = the four immutable intensity tiers; Creative = built-in themed templates; Custom = user files.</summary>
public enum ProfileKind { Official, Creative, Custom }

public sealed class Profile
{
    /// <summary>Profile file format version. 1 = files written before the field existed.</summary>
    public const int CurrentSchemaVersion = 4; // 4: audio left the profile (v0.11; a stored "audio" section is legacy and never applied)
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Template a custom profile was created from (informational).</summary>
    public string? BasedOn { get; set; }
    public DateTime? SavedUtc { get; set; }
    public ExperienceSettings Experience { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public ProfileKind Kind { get; set; } = ProfileKind.Custom;
    /// <summary>Official or creative: a read-only factory template.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool BuiltIn => Kind != ProfileKind.Custom;

    public Profile Clone() => new()
    {
        SchemaVersion = SchemaVersion, Name = Name, Description = Description, BasedOn = BasedOn, SavedUtc = SavedUtc,
        Experience = Experience.Clone(), Kind = Kind,
    };
}

public sealed class ProfileException(string message) : Exception(message);

/// <summary>
/// Stores user (custom) profiles as individual, versioned JSON files written atomically, and exposes the
/// built-in official presets and creative templates (read-only). Unreadable files are skipped and reported in
/// <see cref="LoadErrors"/>; a user file whose name collides with a built-in is renamed on first load so it
/// stays reachable.
/// </summary>
public sealed class ProfileManager
{
    private readonly string _directory;
    private readonly Func<IReadOnlyList<Profile>> _builtIns;
    private readonly Action<ExperienceSettings>? _normalizer;
    public const int MaxNameLength = 48;
    /// <summary>Storage limits: unlimited in practice, bounded against runaway imports.</summary>
    public const int MaxUserProfiles = 500;
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>Problems found by the last <see cref="GetUserProfiles"/> (file name + reason).</summary>
    public IReadOnlyList<string> LoadErrors => _loadErrors;
    private List<string> _loadErrors = new();

    public ProfileManager(string directory, Func<IReadOnlyList<Profile>> builtIns, Action<ExperienceSettings>? normalizer = null)
    {
        _directory = directory;
        _builtIns = builtIns;
        _normalizer = normalizer;
    }

    /// <summary>Official presets and creative templates (fresh copies; never Custom).</summary>
    public IReadOnlyList<Profile> GetBuiltIns() => _builtIns().Select(p =>
    {
        var c = p.Clone();
        if (c.Kind == ProfileKind.Custom) c.Kind = ProfileKind.Official;
        return c;
    }).ToList();

    public IReadOnlyList<Profile> GetOfficial() => GetBuiltIns().Where(p => p.Kind == ProfileKind.Official).ToList();
    public IReadOnlyList<Profile> GetCreative() => GetBuiltIns().Where(p => p.Kind == ProfileKind.Creative).ToList();

    public IReadOnlyList<Profile> GetUserProfiles()
    {
        var list = new List<Profile>();
        var errors = new List<string>();
        if (!Directory.Exists(_directory)) { _loadErrors = errors; return list; }
        var builtInNames = new HashSet<string>(_builtIns().Select(b => b.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var p = ReadFile(file);
                if (builtInNames.Contains(p.Name)) p = RescueCollision(p, file, builtInNames, list);
                list.Add(p);
            }
            catch (Exception ex) when (ex is JsonException or IOException or ProfileException or UnauthorizedAccessException)
            {
                Diagnostics.Log.Warn($"Skipping unreadable profile '{file}': {ex.Message}");
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
        _loadErrors = errors;
        return list;
    }

    /// <summary>A user profile saved before a built-in of the same name existed: keep it as "name (custom)".</summary>
    private Profile RescueCollision(Profile p, string file, HashSet<string> builtInNames, List<Profile> loaded)
    {
        var baseName = p.Name.Length > MaxNameLength - 13 ? p.Name[..(MaxNameLength - 13)] : p.Name;
        var name = baseName + " (custom)";
        for (var i = 2; builtInNames.Contains(name) || loaded.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        || File.Exists(Path.Combine(_directory, name + ".json")); i++)
            name = $"{baseName} (custom {i})";
        Diagnostics.Log.Info($"User profile '{p.Name}' collides with a built-in profile; renamed to '{name}'.");
        p.Name = name;
        Write(p);
        if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(PathFor(name)), StringComparison.OrdinalIgnoreCase)) File.Delete(file);
        return p;
    }

    public IReadOnlyList<Profile> GetAll() => GetBuiltIns().Concat(GetUserProfiles()).ToList();

    public Profile? Find(string name) => GetAll().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool IsBuiltIn(string name) => GetBuiltIns().Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public static string ValidateName(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) throw new ProfileException("Profile name cannot be empty.");
        if (n.Length > MaxNameLength) throw new ProfileException($"Profile name must be at most {MaxNameLength} characters.");
        if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n is "." or "..")
            throw new ProfileException("Profile name contains characters that are not allowed.");
        return n;
    }

    /// <summary>Creates or overwrites a user profile. Built-in names are protected.</summary>
    public Profile Save(string name, string description, ExperienceSettings experience, string? basedOn = null)
    {
        var n = ValidateName(name);
        if (IsBuiltIn(n)) throw new ProfileException($"'{n}' is a built-in preset. Save under a different name.");
        var path = PathFor(n);
        if (!File.Exists(path) && Directory.Exists(_directory) && Directory.EnumerateFiles(_directory, "*.json").Count() >= MaxUserProfiles)
            throw new ProfileException($"Profile limit reached ({MaxUserProfiles}). Delete unused profiles first.");
        var existing = File.Exists(path) ? TryRead(path) : null;
        var p = new Profile
        {
            SchemaVersion = Profile.CurrentSchemaVersion, Name = n, Description = description ?? "",
            BasedOn = basedOn ?? existing?.BasedOn, SavedUtc = DateTime.UtcNow, Experience = experience.Clone(),
        };
        Write(p);
        return p;
    }

    private Profile? TryRead(string path)
    {
        try { return ReadFile(path); }
        catch (Exception ex) when (ex is JsonException or IOException or ProfileException) { return null; }
    }

    public void Delete(string name)
    {
        if (IsBuiltIn(name)) throw new ProfileException("Built-in presets cannot be deleted.");
        var path = PathFor(name);
        if (!File.Exists(path)) throw new ProfileException($"Profile '{name}' does not exist.");
        File.Delete(path);
    }

    public Profile Rename(string oldName, string newName)
    {
        if (IsBuiltIn(oldName)) throw new ProfileException("Built-in presets cannot be renamed. Duplicate it instead.");
        var p = Find(oldName) ?? throw new ProfileException($"Profile '{oldName}' does not exist.");
        var n = ValidateName(newName);
        if (!string.Equals(n, oldName, StringComparison.OrdinalIgnoreCase) && Find(n) is not null)
            throw new ProfileException($"A profile named '{n}' already exists.");
        File.Delete(PathFor(oldName));
        p.Name = n;
        p.SavedUtc = DateTime.UtcNow;
        Write(p);
        return p;
    }

    public Profile Duplicate(string name, string? newName = null)
    {
        var src = Find(name) ?? throw new ProfileException($"Profile '{name}' does not exist.");
        var n = newName is null ? UniqueName(src.Name + " Copy") : ValidateName(newName);
        if (Find(n) is not null) throw new ProfileException($"A profile named '{n}' already exists.");
        return Save(n, src.Description, src.Experience, src.BuiltIn ? src.Name : src.BasedOn);
    }

    public void Export(string name, string destinationFile)
    {
        var p = Find(name) ?? throw new ProfileException($"Profile '{name}' does not exist.");
        File.WriteAllText(destinationFile, JsonSerializer.Serialize(p, JsonDefaults.Options));
    }

    public static void ExportExperience(string name, string description, ExperienceSettings experience, string destinationFile)
    {
        var p = new Profile { Name = name, Description = description, Experience = experience };
        File.WriteAllText(destinationFile, JsonSerializer.Serialize(p, JsonDefaults.Options));
    }

    /// <summary>Imports a profile file. Name collisions get a numeric suffix. Returns the stored profile.</summary>
    public Profile Import(string sourceFile)
    {
        var p = ReadFile(sourceFile);
        var baseName = string.IsNullOrWhiteSpace(p.Name) ? Path.GetFileNameWithoutExtension(sourceFile) : p.Name;
        string name;
        try { name = ValidateName(baseName); }
        catch (ProfileException) { name = "Imported"; }
        if (Find(name) is not null) name = UniqueName(name);
        return Save(name, p.Description, p.Experience, p.BasedOn);
    }

    public string UniqueName(string baseName)
    {
        var b = baseName.Length > MaxNameLength - 4 ? baseName[..(MaxNameLength - 4)] : baseName;
        if (Find(b) is null) return b;
        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{b} {i}";
            if (Find(candidate) is null) return candidate;
        }
        throw new ProfileException("Could not find a free profile name.");
    }

    private Profile ReadFile(string file)
    {
        var info = new FileInfo(file);
        if (info.Length > MaxFileBytes) throw new ProfileException($"File is too large to be a profile ({info.Length / 1024} KB).");
        var json = File.ReadAllText(file);
        // Reject arbitrary JSON: a profile document must be an object with an "experience" object.
        using (var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("experience", out var exp) || exp.ValueKind != JsonValueKind.Object)
                throw new ProfileException("Not a CYBERPSYCHOSIS profile (no 'experience' section).");
        }
        var p = JsonSerializer.Deserialize<Profile>(json, JsonDefaults.Options)
                ?? throw new ProfileException("Profile file is empty.");
        if (p.SchemaVersion > Profile.CurrentSchemaVersion)
            Diagnostics.Log.Warn($"Profile '{file}' was written by a newer version (schema {p.SchemaVersion}); unknown settings are ignored.");
        p.SchemaVersion = Profile.CurrentSchemaVersion; // v1 -> v2 -> v3 add only optional fields; sanitising fills defaults
        p.Kind = ProfileKind.Custom;
        p.Experience ??= new ExperienceSettings();
        SettingsStore.SanitizeExperience(p.Experience);
        _normalizer?.Invoke(p.Experience);
        p.Name ??= Path.GetFileNameWithoutExtension(file);
        p.Description ??= "";
        return p;
    }

    private void Write(Profile p)
    {
        Directory.CreateDirectory(_directory);
        var path = PathFor(p.Name);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(p, JsonDefaults.Options));
        File.Move(tmp, path, overwrite: true);
    }

    private string PathFor(string name) => Path.Combine(_directory, ValidateName(name) + ".json");
}
