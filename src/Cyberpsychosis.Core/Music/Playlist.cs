using System.Text.Json;
using Cyberpsychosis.Core.Settings;

namespace Cyberpsychosis.Core.Music;

/// <summary>A reference to a song on this PC. The file itself is never copied, modified or uploaded.</summary>
public sealed class PlaylistTrack
{
    public string Path { get; set; } = "";
    public string Title { get; set; } = "";
    public double DurationSeconds { get; set; }

    public PlaylistTrack Clone() => (PlaylistTrack)MemberwiseClone();
}

public sealed class Playlist
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public string Name { get; set; } = "";
    public List<PlaylistTrack> Tracks { get; set; } = new();

    public static readonly string[] SupportedExtensions = [".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".wma", ".aiff", ".aif"];

    public static bool IsSupported(string path)
        => SupportedExtensions.Contains(System.IO.Path.GetExtension(path ?? "").ToLowerInvariant());

    /// <summary>Adds supported files not already in the list. Returns how many were added.</summary>
    public int AddFiles(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || !IsSupported(p)) continue;
            var full = System.IO.Path.GetFullPath(p);
            if (Tracks.Any(t => string.Equals(t.Path, full, StringComparison.OrdinalIgnoreCase))) continue;
            Tracks.Add(new PlaylistTrack { Path = full, Title = System.IO.Path.GetFileNameWithoutExtension(full) });
            added++;
        }
        return added;
    }

    public Playlist Clone() => new() { Version = Version, Name = Name, Tracks = Tracks.Select(t => t.Clone()).ToList() };
}

/// <summary>Playlists as small JSON files in %APPDATA%\Cyberpsychosis\playlists (atomic writes; unreadable files reported).</summary>
public sealed class PlaylistStore(string directory)
{
    public static string DefaultDirectory => System.IO.Path.Combine(AppPaths.Root, "playlists");
    public string Directory { get; } = directory;

    public static string SafeName(string name)
    {
        var n = (name ?? "").Trim();
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return n.Length == 0 ? "Playlist" : n.Length > 60 ? n[..60] : n;
    }

    private string FileFor(string name) => System.IO.Path.Combine(Directory, SafeName(name) + ".json");

    public IReadOnlyList<string> List()
    {
        if (!System.IO.Directory.Exists(Directory)) return Array.Empty<string>();
        return System.IO.Directory.EnumerateFiles(Directory, "*.json").Select(f => System.IO.Path.GetFileNameWithoutExtension(f)!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Save(Playlist p)
    {
        System.IO.Directory.CreateDirectory(Directory);
        p.Name = SafeName(p.Name);
        var file = FileFor(p.Name);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(p, JsonDefaults.Options));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Loads a playlist; null if it does not exist. Throws <see cref="JsonException"/>/<see cref="IOException"/> on a broken file.</summary>
    public Playlist? Load(string name)
    {
        var file = FileFor(name);
        if (!File.Exists(file)) return null;
        var p = JsonSerializer.Deserialize<Playlist>(File.ReadAllText(file), JsonDefaults.Options) ?? new Playlist();
        p.Name = SafeName(string.IsNullOrWhiteSpace(p.Name) ? name : p.Name);
        p.Tracks = (p.Tracks ?? new()).Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Path)).ToList();
        foreach (var t in p.Tracks) t.Title = string.IsNullOrWhiteSpace(t.Title) ? System.IO.Path.GetFileNameWithoutExtension(t.Path) : t.Title;
        return p;
    }

    public void Delete(string name)
    {
        var file = FileFor(name);
        if (File.Exists(file)) File.Delete(file);
    }
}

/// <summary>Play order with shuffle and repeat. Pure logic (no IO), so it is unit-tested.</summary>
public sealed class PlayQueue
{
    private readonly Random _rng;
    private List<int> _order = new();
    private int _pos = -1;

    public PlayQueue(int? seed = null) { _rng = seed is { } s ? new Random(s) : new Random(); }

    public int Count => _order.Count;
    /// <summary>Index into the playlist of the current track, −1 if none.</summary>
    public int Current => _pos >= 0 && _pos < _order.Count ? _order[_pos] : -1;
    public bool Shuffle { get; private set; }

    /// <summary>Rebuilds the order for <paramref name="count"/> tracks, keeping <paramref name="current"/> as the current track.</summary>
    public void Reset(int count, bool shuffle, int current = -1)
    {
        Shuffle = shuffle;
        _order = Enumerable.Range(0, Math.Max(0, count)).ToList();
        if (shuffle)
        {
            for (var i = _order.Count - 1; i > 0; i--) { var j = _rng.Next(i + 1); (_order[i], _order[j]) = (_order[j], _order[i]); }
            if (current >= 0 && current < count) { _order.Remove(current); _order.Insert(0, current); }
        }
        _pos = current >= 0 && current < count ? _order.IndexOf(current) : count > 0 ? 0 : -1;
    }

    public void Select(int index) { var p = _order.IndexOf(index); if (p >= 0) _pos = p; }

    /// <summary>Next track index per repeat mode; −1 when the playlist is finished (repeat off).</summary>
    public int Next(Model.RepeatMode repeat, bool userRequested)
    {
        if (_order.Count == 0) return -1;
        if (repeat == Model.RepeatMode.Track && !userRequested) return Current;
        if (_pos + 1 < _order.Count) return _order[++_pos];
        if (repeat == Model.RepeatMode.Off && !userRequested) return -1;
        if (Shuffle) Reset(_order.Count, true);
        _pos = 0;
        return _order[0];
    }

    public int Previous()
    {
        if (_order.Count == 0) return -1;
        _pos = _pos > 0 ? _pos - 1 : _order.Count - 1;
        return _order[_pos];
    }
}
