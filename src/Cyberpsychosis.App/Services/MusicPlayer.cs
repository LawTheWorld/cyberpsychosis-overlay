using System.IO;
using System.Text.Json;
using Cyberpsychosis.Audio.Processing;
using Cyberpsychosis.Audio.Streaming;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Music;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// The user's music player. Playlists store file <em>references</em> only: songs are opened read-only, streamed through
/// the music bus (and its real-time distortion) and never modified, copied, uploaded or sent anywhere. Missing or moved
/// files are marked and skipped. Thread-safe: UI commands, the audio control tick (<see cref="Poll"/>) and emergency stop
/// may call concurrently. Opening a file happens on a worker thread so the UI never waits on disk.
/// </summary>
public sealed class MusicPlayer : IDisposable
{
    private readonly object _gate = new();
    private readonly StreamDeck _deck;
    private readonly MusicProcessor _fx;
    private readonly Action _ensureOutput;
    private readonly PlayQueue _queue = new();
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    private PlaylistStore _store = new(PlaylistStore.DefaultDirectory);
    private MusicPlayerSettings _ps = new();
    private Playlist _playlist = new() { Name = "Default" };
    private int _generation;
    private volatile bool _playing;
    private bool _pausedByMode;
    private int _loadedIndex = -1;

    public MusicPlayer(StreamDeck deck, MusicProcessor fx, Action ensureOutput)
    {
        _deck = deck;
        _fx = fx;
        _ensureOutput = ensureOutput;
    }

    /// <summary>Raised (on any thread) when tracks, the current song or the play state change.</summary>
    public event Action? Changed;
    /// <summary>Raised when player preferences (last playlist/song, shuffle, repeat) changed and should be saved.</summary>
    public event Action? PreferencesChanged;

    public bool IsPlaying => _playing;
    public string PlaylistName { get { lock (_gate) return _playlist.Name; } }
    public IReadOnlyList<PlaylistTrack> Tracks { get { lock (_gate) return _playlist.Tracks.ToList(); } }
    public int CurrentIndex { get { lock (_gate) return _loadedIndex >= 0 ? _loadedIndex : Math.Min(_ps.LastTrackIndex, _playlist.Tracks.Count - 1); } }
    public PlaylistTrack? Current { get { lock (_gate) { var i = CurrentIndex; return i >= 0 && i < _playlist.Tracks.Count ? _playlist.Tracks[i] : null; } } }
    public bool Shuffle { get { lock (_gate) return _ps.Shuffle; } }
    public RepeatMode Repeat { get { lock (_gate) return _ps.Repeat; } }
    public double Position => _loadedIndex >= 0 ? _deck.PositionSeconds : 0;
    public double Duration => _loadedIndex >= 0 ? _deck.LengthSeconds : Current?.DurationSeconds ?? 0;
    public string? LastError { get; private set; }
    public bool IsMissing(PlaylistTrack t) { lock (_gate) return _missing.Contains(t.Path); }
    public IReadOnlyList<string> SavedPlaylists => _store.List();

    /// <summary>Restores the last playlist and song (does not start playback unless <see cref="MusicPlayerSettings.ResumeOnStartup"/>).</summary>
    public void Initialize(MusicPlayerSettings prefs, PlaylistStore? store = null)
    {
        lock (_gate)
        {
            _ps = prefs;
            if (store is not null) _store = store;
            if (_ps.LastPlaylist.Length > 0)
            {
                try { _playlist = _store.Load(_ps.LastPlaylist) ?? new Playlist { Name = _ps.LastPlaylist }; }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    LastError = $"Playlist '{_ps.LastPlaylist}' could not be read: {ex.Message}";
                    Log.Warn(LastError);
                    _playlist = new Playlist { Name = "Default" };
                }
            }
            RefreshMissing();
            _queue.Reset(_playlist.Tracks.Count, _ps.Shuffle, Math.Min(_ps.LastTrackIndex, _playlist.Tracks.Count - 1));
        }
        if (prefs.ResumeOnStartup && Tracks.Count > 0) Play(CurrentIndex);
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ playlist editing

    /// <summary>Adds files (unsupported types ignored). Durations are probed in the background. Returns the number added.</summary>
    public int Import(IEnumerable<string> paths)
    {
        int added;
        List<PlaylistTrack> fresh;
        lock (_gate)
        {
            var before = _playlist.Tracks.Count;
            added = _playlist.AddFiles(paths);
            fresh = _playlist.Tracks.Skip(before).ToList();
            _queue.Reset(_playlist.Tracks.Count, _ps.Shuffle, CurrentIndex);
            SaveLocked();
        }
        if (added > 0)
        {
            Task.Run(() =>
            {
                foreach (var t in fresh) t.DurationSeconds = Math.Round(FileAudioDecoder.ProbeSeconds(t.Path), 1);
                lock (_gate) SaveLocked();
                Changed?.Invoke();
            });
        }
        Changed?.Invoke();
        return added;
    }

    public void Remove(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _playlist.Tracks.Count) return;
            if (index == _loadedIndex) StopLocked();
            else if (index < _loadedIndex) _loadedIndex--;
            _playlist.Tracks.RemoveAt(index);
            _queue.Reset(_playlist.Tracks.Count, _ps.Shuffle, _loadedIndex);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            StopLocked();
            _playlist.Tracks.Clear();
            _queue.Reset(0, _ps.Shuffle);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Starts a new empty playlist (the current one stays saved).</summary>
    public void NewPlaylist(string name)
    {
        lock (_gate)
        {
            StopLocked();
            _playlist = new Playlist { Name = PlaylistStore.SafeName(name) };
            _queue.Reset(0, _ps.Shuffle);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Saves the current tracks under a (new) name and makes it the current playlist.</summary>
    public void SaveAs(string name)
    {
        lock (_gate)
        {
            _playlist = _playlist.Clone();
            _playlist.Name = PlaylistStore.SafeName(name);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    public bool LoadPlaylist(string name)
    {
        Playlist? p;
        try { p = _store.Load(name); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LastError = $"Playlist '{name}' could not be read: {ex.Message}";
            Changed?.Invoke();
            return false;
        }
        if (p is null) return false;
        lock (_gate)
        {
            StopLocked();
            _playlist = p;
            _ps.LastPlaylist = p.Name;
            _ps.LastTrackIndex = 0;
            RefreshMissing();
            _queue.Reset(p.Tracks.Count, _ps.Shuffle, 0);
        }
        PreferencesChanged?.Invoke();
        Changed?.Invoke();
        return true;
    }

    public void DeletePlaylist(string name)
    {
        try { _store.Delete(name); } catch (IOException ex) { LastError = ex.Message; }
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ transport

    /// <summary>Plays a track (null = the current/last one). Missing or undecodable files are skipped.</summary>
    public void Play(int? index = null)
    {
        int target;
        lock (_gate)
        {
            if (_playlist.Tracks.Count == 0) { LastError = "The playlist is empty — import songs first."; Changed?.Invoke(); return; }
            if (index is null && _loadedIndex >= 0 && !_deck.Ended)
            {
                _playing = true; // resume
                _pausedByMode = false;
                _ensureOutput();
                Changed?.Invoke();
                return;
            }
            target = Math.Clamp(index ?? Math.Max(0, CurrentIndex), 0, _playlist.Tracks.Count - 1);
            _queue.Select(target);
        }
        Open(target, attemptsLeft: Tracks.Count);
    }

    public void Pause()
    {
        _playing = false;
        Changed?.Invoke();
    }

    public void TogglePlay() { if (_playing) Pause(); else Play(); }

    public void Stop()
    {
        lock (_gate) StopLocked();
        Changed?.Invoke();
    }

    public void Next() => Advance(userRequested: true);

    public void Previous()
    {
        // Like most players: after 3 s, "previous" restarts the song.
        if (_loadedIndex >= 0 && Position > 3) { Seek(0); return; }
        int i;
        lock (_gate) i = _queue.Previous();
        if (i >= 0) Open(i, Tracks.Count);
    }

    public void Seek(double seconds)
    {
        if (_loadedIndex < 0) return;
        _deck.Seek(Math.Clamp(seconds, 0, Math.Max(0, _deck.LengthSeconds - 0.1)));
        _fx.ResetStream();
        Changed?.Invoke();
    }

    public void SelectWhenStopped(int index)
    {
        lock (_gate)
        {
            if (_playing || _loadedIndex >= 0 || index < 0 || index >= _playlist.Tracks.Count || _ps.LastTrackIndex == index) return;
            _ps.LastTrackIndex = index;
            _queue.Select(index);
        }
        PreferencesChanged?.Invoke();
    }

    public void SetShuffle(bool on)
    {
        lock (_gate)
        {
            _ps.Shuffle = on;
            _queue.Reset(_playlist.Tracks.Count, on, CurrentIndex);
        }
        PreferencesChanged?.Invoke();
        Changed?.Invoke();
    }

    public void SetRepeat(RepeatMode mode)
    {
        lock (_gate) _ps.Repeat = mode;
        PreferencesChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>The audio mode no longer includes music (or audio was switched off): hold the song where it is.</summary>
    public void PauseForMode()
    {
        if (!_playing) return;
        _playing = false;
        _pausedByMode = true;
        Changed?.Invoke();
    }

    public bool PausedByMode => _pausedByMode;

    /// <summary>Emergency stop: silent immediately (the mixer kills the bus); the song is unloaded. Non-blocking.</summary>
    public void EmergencyStop()
    {
        _playing = false;
        _pausedByMode = false;
        _deck.Unload();
        _loadedIndex = -1;
        Changed?.Invoke();
    }

    /// <summary>Audio control tick (~20 Hz): advances at the end of a song, reports decoder errors.</summary>
    public void Poll()
    {
        if (!_playing || _loadedIndex < 0) return;
        if (_deck.Error is { } err)
        {
            Log.Warn($"Music playback error: {err}");
            LastError = "Playback error: " + err;
            lock (_gate) if (Current is { } c) _missing.Add(c.Path);
            Advance(userRequested: false);
            return;
        }
        if (_deck.Ended) Advance(userRequested: false);
    }

    private void Advance(bool userRequested)
    {
        int next;
        lock (_gate) next = _queue.Next(_ps.Repeat, userRequested);
        if (next < 0) { lock (_gate) StopLocked(); Changed?.Invoke(); return; }
        Open(next, Tracks.Count);
    }

    private void Open(int index, int attemptsLeft)
    {
        PlaylistTrack track;
        int gen;
        lock (_gate)
        {
            if (index < 0 || index >= _playlist.Tracks.Count) return;
            track = _playlist.Tracks[index];
            gen = ++_generation;
            _playing = true;
            _pausedByMode = false;
        }
        Task.Run(() =>
        {
            FileAudioDecoder? decoder = null;
            string? error = null;
            if (!File.Exists(track.Path)) error = $"'{track.Title}' was moved or deleted — skipped.";
            else
            {
                try { decoder = new FileAudioDecoder(track.Path); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException
                                           or System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
                { error = $"'{track.Title}' could not be decoded ({ex.Message}) — skipped."; }
            }
            lock (_gate)
            {
                if (gen != _generation) { decoder?.Dispose(); return; } // a newer request won
                if (decoder is null)
                {
                    _missing.Add(track.Path);
                    LastError = error;
                    Log.Warn(error ?? "Music file unavailable.");
                }
                else
                {
                    _missing.Remove(track.Path);
                    if (track.DurationSeconds <= 0) track.DurationSeconds = Math.Round(decoder.LengthSeconds, 1);
                    _deck.Load(decoder, loop: false);
                    _fx.ResetStream();
                    _loadedIndex = index;
                    _ps.LastTrackIndex = index;
                    _ps.LastPlaylist = _playlist.Name;
                    LastError = null;
                    Log.Info($"Music: playing track {index + 1} of '{_playlist.Name}'.");
                }
            }
            if (decoder is null)
            {
                if (attemptsLeft > 1)
                {
                    int next;
                    lock (_gate) next = _queue.Next(RepeatMode.Playlist, userRequested: true);
                    if (next >= 0) { Open(next, attemptsLeft - 1); return; }
                }
                _playing = false;
                Changed?.Invoke();
                return;
            }
            _ensureOutput();
            PreferencesChanged?.Invoke();
            Changed?.Invoke();
        });
    }

    private void StopLocked()
    {
        _generation++;
        _playing = false;
        _pausedByMode = false;
        if (_loadedIndex >= 0) _ps.LastTrackIndex = _loadedIndex;
        _loadedIndex = -1;
        _deck.Unload();
    }

    private void SaveLocked()
    {
        try
        {
            _store.Save(_playlist);
            if (_ps.LastPlaylist != _playlist.Name) { _ps.LastPlaylist = _playlist.Name; PreferencesChanged?.Invoke(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = "Playlist could not be saved: " + ex.Message;
            Log.Warn(LastError);
        }
    }

    private void RefreshMissing()
    {
        _missing.Clear();
        foreach (var t in _playlist.Tracks) if (!File.Exists(t.Path)) _missing.Add(t.Path);
    }

    public void Dispose()
    {
        _playing = false;
        _deck.Unload();
    }
}
