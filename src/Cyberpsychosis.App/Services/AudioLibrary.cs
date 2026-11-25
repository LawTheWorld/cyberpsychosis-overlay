using System.IO;
using System.Text.Json;
using Cyberpsychosis.Audio;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Settings;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Cyberpsychosis.App.Services;

/// <summary>Provenance record kept for every imported clip (the file never leaves this machine).</summary>
public sealed class ImportedClip
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public string OriginalPath { get; set; } = "";
    public DateTime ImportedUtc { get; set; }
    public double DurationSeconds { get; set; }
    /// <summary>The user confirmed, at import, that they have the right to use this recording.</summary>
    public bool RightsConfirmed { get; set; }
    public string LicenseNote { get; set; } = "";
    public string Sha256 { get; set; } = "";
}

/// <summary>
/// User-imported clips in %APPDATA%\Cyberpsychosis\audio (copied, with provenance metadata in index.json).
/// Nothing is downloaded or uploaded. Clips are decoded once to mono 48 kHz float and cached. Missing files are
/// reported and the cue falls back to the generated sound.
/// </summary>
public sealed class AudioLibrary
{
    private sealed record IncomingCandidate(string Effect, string File, string Sha256, string? Wav, string? WavSha256, string? Status);
    private sealed record IncomingManifest(List<IncomingCandidate>? Candidates);
    private readonly Dictionary<string, string> _reviewPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IncomingCandidate> _defaults = new(StringComparer.Ordinal);
    public string DefaultPath(string id) => _defaults.TryGetValue(id, out var item) ? Path.Combine(SampleLibrary.DefaultDirectory, item.Wav!) : "";
    public bool IsApprovedRecording(string id, string path)
    {
        if (!_defaults.TryGetValue(id, out var item) || !File.Exists(path) || new FileInfo(path).Length > MaxFileBytes) return false;
        using var stream = File.OpenRead(path);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        return digest.Equals(item.Sha256, StringComparison.OrdinalIgnoreCase) || digest.Equals(item.WavSha256, StringComparison.OrdinalIgnoreCase);
    }
    public string ReviewPath(string effectId) => _reviewPaths.GetValueOrDefault(effectId, "");
    public static string ReviewDirectory => Path.Combine(AppPaths.Root, "sound-review");
    public const long MaxFileBytes = 50L * 1024 * 1024;
    public const double MaxSeconds = 30;
    private readonly object _gate = new();
    private readonly Dictionary<string, float[]> _cache = new(StringComparer.Ordinal);
    private List<ImportedClip> _clips = new();

    public static string Directory => Path.Combine(AppPaths.Root, "audio");
    private static string IndexFile => Path.Combine(Directory, "index.json");

    public IReadOnlyList<ImportedClip> Clips { get { lock (_gate) return _clips.ToList(); } }
    public IReadOnlyList<string> Problems { get; private set; } = Array.Empty<string>();

    public void Load()
    {
        lock (_gate)
        {
            _clips = new();
            var problems = new List<string>();
            try
            {
                if (File.Exists(IndexFile))
                    _clips = JsonSerializer.Deserialize<List<ImportedClip>>(File.ReadAllText(IndexFile), JsonDefaults.Options) ?? new();
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                problems.Add("The imported-audio index could not be read: " + ex.Message);
            }
            foreach (var c in _clips.Where(c => !File.Exists(Path.Combine(Directory, c.File))))
                problems.Add($"'{c.Name}' is missing its file; its cue uses the generated sound.");
            _reviewPaths.Clear();
            _defaults.Clear();
            var manifestPath = Path.Combine(ReviewDirectory, "effect-candidates.json");
            try
            {
                var bundled = Path.Combine(SampleLibrary.DefaultDirectory, "approved-effects.json");
                if (File.Exists(bundled))
                {
                    var manifest = JsonSerializer.Deserialize<IncomingManifest>(File.ReadAllText(bundled), JsonDefaults.Options);
                    foreach (var item in manifest?.Candidates ?? [])
                        if (item is { Status: "APPROVED", Wav.Length: > 0 } && item.Wav == Path.GetFileName(item.Wav))
                            _defaults[item.Effect] = item;
                }
                if (File.Exists(manifestPath))
                {
                    var manifest = JsonSerializer.Deserialize<IncomingManifest>(File.ReadAllText(manifestPath), JsonDefaults.Options);
                    foreach (var item in manifest?.Candidates ?? [])
                    {
                        if (item is null || string.IsNullOrWhiteSpace(item.Effect) || string.IsNullOrWhiteSpace(item.File)
                            || Path.GetFileName(item.File) != item.File) continue;
                        var path = Path.Combine(ReviewDirectory, item.File);
                        if (!File.Exists(path) || new FileInfo(path).Length > MaxFileBytes) continue;
                        using var stream = File.OpenRead(path);
                        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
                            _reviewPaths[item.Effect] = path;
                        else problems.Add($"Review candidate '{item.File}' differs from its manifest.");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
            {
                problems.Add($"Could not read the sound review folder: {ex.Message}");
            }
            Problems = problems;
        }
    }

    /// <summary>Decodes and copies a clip. The caller must have obtained the user's rights confirmation.</summary>
    public ImportedClip Import(string sourcePath, bool rightsConfirmed, string licenseNote)
    {
        if (!rightsConfirmed) throw new InvalidOperationException("Import requires confirming you have the right to use this recording.");
        var info = new FileInfo(sourcePath);
        if (!info.Exists) throw new FileNotFoundException("File not found.", sourcePath);
        if (info.Length > MaxFileBytes) throw new InvalidOperationException($"File is larger than {MaxFileBytes / 1024 / 1024} MB.");
        System.IO.Directory.CreateDirectory(Directory);
        var id = Guid.NewGuid().ToString("N")[..12];
        var file = id + info.Extension.ToLowerInvariant();
        var path = Path.Combine(Directory, file);
        File.Copy(sourcePath, path);
        try
        {
            using var importedFile = File.OpenRead(path);
            var samples = Decode(path, out var seconds);
            var clip = new ImportedClip
            {
                Id = id, Name = Path.GetFileNameWithoutExtension(sourcePath), File = file, OriginalPath = sourcePath,
                ImportedUtc = DateTime.UtcNow, DurationSeconds = Math.Round(seconds, 2), RightsConfirmed = true, LicenseNote = licenseNote ?? "",
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(importedFile)),
            };
            lock (_gate)
            {
                _clips.Add(clip);
                try { SaveIndex(); }
                catch { _clips.Remove(clip); throw; }
                _cache[id] = samples;
            }
            return clip;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            var c = _clips.FirstOrDefault(x => x.Id == id);
            if (c is null) return;
            _clips.Remove(c);
            _cache.Remove(id);
            try { File.Delete(Path.Combine(Directory, c.File)); } catch (IOException ex) { Log.Warn($"Could not delete clip file: {ex.Message}"); }
            SaveIndex();
        }
    }

    /// <summary>Mono 48 kHz samples for a clip id, or null (unknown, missing or undecodable → generated fallback).</summary>
    public float[]? Resolve(string id)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(id, out var s)) return s;
            var c = _clips.FirstOrDefault(x => x.Id == id);
            if (c is null) return null;
            try
            {
                var path = Path.Combine(Directory, c.File);
                if (!string.IsNullOrEmpty(c.Sha256))
                {
                    using var input = File.OpenRead(path);
                    if (!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).Equals(c.Sha256, StringComparison.OrdinalIgnoreCase))
                        return null;
                }
                s = Decode(path, out _);
                _cache[id] = s;
                return s;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or System.Runtime.InteropServices.COMException)
            {
                Log.Warn($"Imported clip '{c.Name}' could not be decoded: {ex.Message}");
                return null;
            }
        }
    }

    private void SaveIndex()
    {
        var tmp = IndexFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_clips, JsonDefaults.Options));
        File.Move(tmp, IndexFile, overwrite: true);
    }

    /// <summary>WAV via WaveFileReader, other formats via Media Foundation; resampled to 48 kHz mono; peak capped at −3 dBFS.</summary>
    internal static float[] Decode(string path, out double seconds)
    {
        if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidDataException("Candidate exceeds the clip size limit.");
        using WaveStream reader = Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)
            ? new WaveFileReader(path) : new MediaFoundationReader(path);
        seconds = reader.TotalTime.TotalSeconds;
        if (seconds > MaxSeconds) throw new InvalidOperationException($"Clips can be at most {MaxSeconds:0} s long (this one is {seconds:0.0} s).");
        ISampleProvider sp = reader.ToSampleProvider();
        if (sp.WaveFormat.Channels > 2) throw new InvalidOperationException("Only mono or stereo clips are supported.");
        if (sp.WaveFormat.Channels == 2) sp = sp.ToMono();
        if (sp.WaveFormat.SampleRate != AudioFormat.SampleRate) sp = new WdlResamplingSampleProvider(sp, AudioFormat.SampleRate);
        var list = new List<float>((int)(seconds * AudioFormat.SampleRate) + 1024);
        var buf = new float[8192];
        int n;
        while ((n = sp.Read(buf, 0, buf.Length)) > 0)
        {
            if (list.Count + n > (MaxSeconds + 0.1) * AudioFormat.SampleRate)
                throw new InvalidDataException("Decoded clip exceeds the duration limit.");
            for (var i = 0; i < n; i++) list.Add(buf[i]);
        }
        var s = list.ToArray();
        var peak = 0f;
        foreach (var x in s) peak = MathF.Max(peak, MathF.Abs(x));
        if (peak > 0.707f) for (var i = 0; i < s.Length; i++) s[i] *= 0.707f / peak; // only ever turns loud clips down
        return s;
    }
}
