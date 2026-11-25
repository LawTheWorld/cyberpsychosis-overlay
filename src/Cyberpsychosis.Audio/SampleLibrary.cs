using System.Text.Json;

namespace Cyberpsychosis.Audio;

/// <summary>One family entry of the bundled library's <c>pack.json</c>.</summary>
public sealed class LibraryFamilyInfo
{
    public string Id { get; set; } = "";
    public string ManifestId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public bool Loop { get; set; }
    public string Prompt { get; set; } = "";
    public string Model { get; set; } = "";
    public List<string> Files { get; set; } = new();
}

public sealed class LibraryPackInfo
{
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public List<LibraryFamilyInfo> Families { get; set; } = new();
}

/// <summary>
/// The "library" sound pack: original sounds generated with ElevenLabs Sound Effects v3 from text descriptions,
/// processed to 48 kHz WAV and shipped in <c>audio/library</c> next to the executable. <c>pack.json</c> lists each
/// family (cue id, mixer category, loop flag, variation files). Families whose category is not a mixer category
/// (e.g. interface sounds that have no hook yet) are skipped. Missing or broken files are reported, never fatal.
/// </summary>
public static class SampleLibrary
{
    public const string PackId = "library";
    public const string PackFile = "pack.json";

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "audio", "library");

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static LibraryPackInfo ReadPack(string dir)
        => JsonSerializer.Deserialize<LibraryPackInfo>(File.ReadAllText(Path.Combine(dir, PackFile)), Json) ?? new LibraryPackInfo();

    /// <summary>Loads every family it can. <paramref name="problems"/> lists files or families that were skipped.</summary>
    public static IReadOnlyList<SoundFamily> Load(string dir, out List<string> problems)
    {
        problems = new List<string>();
        var result = new List<SoundFamily>();
        if (!File.Exists(Path.Combine(dir, PackFile))) { problems.Add($"Sound library not found ({dir})."); return result; }
        LibraryPackInfo pack;
        try { pack = ReadPack(dir); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { problems.Add($"pack.json unreadable: {ex.Message}"); return result; }

        foreach (var f in pack.Families)
        {
            if (string.IsNullOrWhiteSpace(f.Id) || !Enum.TryParse<AudioCategory>(f.Category, out var cat)) continue;
            var vars = new List<float[]>();
            foreach (var file in f.Files)
            {
                try
                {
                    var s = WavReader.ReadMono(Path.Combine(dir, Path.GetFileName(file)));
                    if (s.Length > 16) vars.Add(s);
                }
                catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { problems.Add($"{file}: {ex.Message}"); }
            }
            if (vars.Count == 0) { problems.Add($"{f.Id}: no playable files."); continue; }
            var name = string.IsNullOrWhiteSpace(f.Name) ? f.Id : f.Name;
            var model = string.IsNullOrEmpty(f.Model) ? pack.Model : f.Model;
            result.Add(new SoundFamily(f.Id, name, cat, vars, f.Loop, $"{f.ManifestId} · {model}: \"{f.Prompt}\""));
        }
        return result;
    }
}
