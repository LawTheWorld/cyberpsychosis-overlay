using System.Text.Json;
using Cyberpsychosis.Core.Settings;

namespace Cyberpsychosis.Audio;

/// <summary>Review status of an ambient soundtrack (mirrors docs/AMBIENT_AUDIO_APPROVAL.md).</summary>
public static class AmbientStatus
{
    public const string NotGenerated = "NOT GENERATED";
    public const string AwaitingReview = "AWAITING REVIEW";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string NeedsRevision = "NEEDS REVISION";
}

public sealed class AmbientTrackInfo
{
    /// <summary>1..5.</summary>
    public int Band { get; set; }
    public string Name { get; set; } = "";
    /// <summary>File name inside the catalog directory (empty = none).</summary>
    public string File { get; set; } = "";
    public string Status { get; set; } = AmbientStatus.NotGenerated;
    public double DurationSeconds { get; set; }
    public string Model { get; set; } = "";
    public string License { get; set; } = "";
}

public sealed class AmbientCatalogFile
{
    public int Version { get; set; } = 1;
    public List<AmbientTrackInfo> Bands { get; set; } = new();
}

/// <summary>
/// The bundled ambient soundtrack pack (<c>audio/ambient/ambient.json</c> next to the exe). Only tracks marked
/// <see cref="AmbientStatus.Approved"/> whose file exists are ever played in a session — unapproved candidates are not
/// shipped and never auto-approved. A user replacement for a band (a local file) takes precedence.
/// </summary>
public sealed class AmbientCatalog
{
    public const string FileName = "ambient.json";
    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "audio", "ambient");

    private AmbientCatalog(string dir, IReadOnlyList<AmbientTrackInfo> bands, IReadOnlyList<string> problems)
    {
        Directory = dir;
        Bands = bands;
        Problems = problems;
    }

    public string Directory { get; }
    /// <summary>Exactly five entries, index 0 = band 1.</summary>
    public IReadOnlyList<AmbientTrackInfo> Bands { get; }
    public IReadOnlyList<string> Problems { get; }

    public static AmbientCatalog Load(string dir)
    {
        var problems = new List<string>();
        var list = new List<AmbientTrackInfo>();
        try
        {
            var path = Path.Combine(dir, FileName);
            if (File.Exists(path))
                list = JsonSerializer.Deserialize<AmbientCatalogFile>(File.ReadAllText(path), JsonDefaults.Options)?.Bands ?? new();
            else problems.Add("No ambient soundtrack pack found next to the app.");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            problems.Add("The ambient pack manifest could not be read: " + ex.Message);
        }
        var bands = new List<AmbientTrackInfo>();
        for (var b = 1; b <= 5; b++)
        {
            var e = list.FirstOrDefault(x => x?.Band == b) ?? new AmbientTrackInfo { Band = b };
            e.Status = string.IsNullOrWhiteSpace(e.Status) ? AmbientStatus.NotGenerated : e.Status.Trim().ToUpperInvariant();
            if (e.Status == AmbientStatus.Approved && (e.File.Length == 0 || !File.Exists(Path.Combine(dir, e.File))))
                problems.Add($"Band {b}: approved file '{e.File}' is missing.");
            bands.Add(e);
        }
        return new AmbientCatalog(dir, bands, problems);
    }

    /// <summary>Path of the bundled track usable in sessions (approved and present), else null.</summary>
    public string? ApprovedPath(int band)
    {
        var e = Bands[band];
        if (e.Status != AmbientStatus.Approved || e.File.Length == 0) return null;
        var p = Path.Combine(Directory, e.File);
        return File.Exists(p) ? p : null;
    }
}
