using System.Text.Json;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;

namespace Cyberpsychosis.Core.Profiles;

public sealed class Profile
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public ExperienceSettings Experience { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public bool BuiltIn { get; set; }

    public Profile Clone() => new() { Name = Name, Description = Description, Experience = Experience.Clone(), BuiltIn = BuiltIn };
}

public sealed class ProfileException(string message) : Exception(message);

/// <summary>
/// Stores user profiles as individual JSON files and exposes the built-in presets (read-only).
/// </summary>
public sealed class ProfileManager
{
    private readonly string _directory;
    private readonly Func<IReadOnlyList<Profile>> _builtIns;
    private readonly Action<ExperienceSettings>? _normalizer;
    public const int MaxNameLength = 48;

    public ProfileManager(string directory, Func<IReadOnlyList<Profile>> builtIns, Action<ExperienceSettings>? normalizer = null)
    {
        _directory = directory;
        _builtIns = builtIns;
        _normalizer = normalizer;
    }

    public IReadOnlyList<Profile> GetBuiltIns() => _builtIns().Select(p => { var c = p.Clone(); c.BuiltIn = true; return c; }).ToList();

    public IReadOnlyList<Profile> GetUserProfiles()
    {
        var list = new List<Profile>();
        if (!Directory.Exists(_directory)) return list;
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try { list.Add(ReadFile(file)); }
            catch (Exception ex) when (ex is JsonException or IOException or ProfileException)
            {
                Diagnostics.Log.Warn($"Skipping unreadable profile '{file}': {ex.Message}");
            }
        }
        return list;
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
    public Profile Save(string name, string description, ExperienceSettings experience)
    {
        var n = ValidateName(name);
        if (IsBuiltIn(n)) throw new ProfileException($"'{n}' is a built-in preset. Save under a different name.");
        var p = new Profile { Name = n, Description = description ?? "", Experience = experience.Clone() };
        Write(p);
        return p;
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
        p.BuiltIn = false;
        Write(p);
        return p;
    }

    public Profile Duplicate(string name, string? newName = null)
    {
        var src = Find(name) ?? throw new ProfileException($"Profile '{name}' does not exist.");
        var n = newName is null ? UniqueName(src.Name + " Copy") : ValidateName(newName);
        if (Find(n) is not null) throw new ProfileException($"A profile named '{n}' already exists.");
        return Save(n, src.Description, src.Experience);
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
        return Save(name, p.Description, p.Experience);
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
        var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(file), JsonDefaults.Options)
                ?? throw new ProfileException("Profile file is empty.");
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
