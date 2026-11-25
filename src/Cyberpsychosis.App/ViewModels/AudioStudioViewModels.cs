using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Audio;
using Cyberpsychosis.Audio.Processing;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Music;
using Cyberpsychosis.Core.Sandevistan;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Cyberpsychosis.App.ViewModels;

public sealed record Option<T>(T Value, string Label, string Description = "");

/// <summary>One of the five adaptive-ambience bands: status, preview, level, loop, replacement.</summary>
public sealed partial class AmbientBandRow(AudioViewModel owner, int band) : ObservableObject
{
    public int Band { get; } = band;
    public string Title => $"BAND {Band + 1} · {AmbientBandSelector.BandName(Band)}";
    public string Range => AmbientBandSelector.BandRange(Band);
    private AmbientTrackInfo Info => owner.Host.Audio.Catalog.Bands[Band];
    private string Replacement => owner.Host.Settings.Audio.AmbientTracks.Replacements[Band];
    public string Soundtrack => Replacement.Length > 0 ? "YOUR FILE: " + Path.GetFileName(Replacement)
        : Info.Name.Length > 0 ? Info.Name : "—";
    public string StatusText => Replacement.Length > 0 ? (File.Exists(Replacement) ? "REPLACED (LOCAL FILE)" : "REPLACEMENT MISSING") : Info.Status;
    public bool IsApproved => Replacement.Length > 0 ? File.Exists(Replacement) : owner.Host.Audio.Catalog.ApprovedPath(Band) is not null;
    public string DurationText => Replacement.Length > 0 ? "" : Info.DurationSeconds > 0 ? $"{(int)Info.DurationSeconds / 60}:{(int)Info.DurationSeconds % 60:00}" : "";
    public bool IsLive => owner.Host.Audio.AmbientTargetBand == Band;
    public string LiveText => IsLive ? (owner.Host.Audio.PreviewBand == Band ? "▶ PREVIEW" : "◆ LIVE") : "";
    public double Volume
    {
        get => owner.S.Ambient.BandVolumes[Band] * 100;
        set { owner.S.Ambient.BandVolumes[Band] = Math.Clamp(Math.Round(value) / 100, 0, 1.5); owner.Changed(); OnPropertyChanged(); }
    }
    public bool Loop
    {
        get => owner.S.Ambient.BandLoop[Band];
        set { owner.S.Ambient.BandLoop[Band] = value; owner.Changed(); OnPropertyChanged(); }
    }

    [RelayCommand]
    private void Preview()
    {
        owner.Status = owner.Host.Audio.PreviewAmbient(Band);
    }

    [RelayCommand]
    private void Replace()
    {
        var dlg = new OpenFileDialog { Filter = "Audio (*.wav;*.mp3;*.flac;*.ogg;*.m4a)|*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.aif;*.aiff|All files (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        owner.Host.Settings.Audio.AmbientTracks.Replacements[Band] = dlg.FileName;
        owner.Host.OnAudioChanged();
        owner.Status = $"Band {Band + 1} now uses '{Path.GetFileName(dlg.FileName)}' (a reference to the file on this PC; it is not copied or uploaded).";
        RefreshAll();
    }

    [RelayCommand]
    private void ResetReplacement()
    {
        owner.Host.Settings.Audio.AmbientTracks.Replacements[Band] = "";
        owner.Host.OnAudioChanged();
        owner.Status = $"Band {Band + 1} uses the bundled soundtrack again.";
        RefreshAll();
    }

    public string PreviewLabel => owner.LabelFor($"band/{Band}");
    public void RefreshLive() { OnPropertyChanged(nameof(PreviewLabel)); OnPropertyChanged(nameof(IsLive)); OnPropertyChanged(nameof(LiveText)); }
    public void RefreshAll() => OnPropertyChanged(string.Empty);
}

/// <summary>A distortion processor: enable switch and preview.</summary>
public sealed partial class ProcessorRow(AudioViewModel owner, DistortionKind kind, string label, string description) : ObservableObject
{
    public DistortionKind Kind { get; } = kind;
    public string Label { get; } = label;
    public string Description { get; } = description;
    public bool Enabled
    {
        get => !owner.S.Distortion.Disabled.Contains(Kind);
        set
        {
            owner.S.Distortion.Disabled.Remove(Kind);
            if (!value) owner.S.Distortion.Disabled.Add(Kind);
            owner.Changed();
            OnPropertyChanged();
        }
    }
    public string PreviewLabel => owner.LabelFor($"processor/{Kind}");
    [RelayCommand] private void Preview() => owner.Status = owner.Host.Audio.PreviewDistortion(Kind);
    public void RefreshAll() => OnPropertyChanged(string.Empty);
}

/// <summary>Visual source → up to two processors.</summary>
public sealed partial class MappingRow(AudioViewModel owner, string source, string label) : ObservableObject
{
    public string Source { get; } = source;
    public string Label { get; } = label;
    public IReadOnlyList<Option<DistortionKind?>> Choices => owner.KindChoices;
    private IReadOnlyList<DistortionKind> Current => owner.Host.Audio.Coordinator.MappingFor(Source);
    public Option<DistortionKind?> First { get => Pick(0); set => Set(0, value?.Value); }
    public Option<DistortionKind?> Second { get => Pick(1); set => Set(1, value?.Value); }
    public IReadOnlyList<VolumeReaction> Reactions { get; } = Enum.GetValues<VolumeReaction>();
    public VolumeReaction Reaction
    {
        get => owner.Host.Audio.Coordinator.ReactionFor(Source);
        set { owner.S.Reactive.Reactions[Source] = value; owner.Changed(); OnPropertyChanged(); }
    }
    public bool IsCustom => owner.S.Distortion.Mappings.ContainsKey(Source);

    private Option<DistortionKind?> Pick(int i) => Current.Count > i ? Choices.First(c => c.Value == Current[i]) : Choices[0];

    private void Set(int i, DistortionKind? k)
    {
        var list = Current.ToList();
        if (i < list.Count) { if (k is { } v) list[i] = v; else list.RemoveAt(i); }
        else if (k is { } add) list.Add(add);
        owner.S.Distortion.Mappings[Source] = list.Take(2).Distinct().ToList();
        owner.Changed();
        RefreshAll();
    }

    public void RefreshAll() => OnPropertyChanged(string.Empty);
}

public sealed record TrackRow(int Index, string Title, string Duration, bool Missing, bool IsCurrent)
{
    public string Number => (Index + 1).ToString("00");
    public string Flag => Missing ? "MISSING" : IsCurrent ? "◆" : "";
}

/// <summary>
/// Custom music player panel. Binding map: transport → <see cref="MusicPlayer"/>; playlist list/import/remove/clear/
/// new/save-as/load/delete → the player's playlist store; shuffle/repeat → Audio.Player (saved). Music volume and
/// distortion live in the global audio settings (<see cref="AudioViewModel"/>).
/// </summary>
public sealed partial class MusicPlayerViewModel : ObservableObject
{
    private readonly AudioViewModel _owner;
    private MusicPlayer P => _owner.Host.Audio.Player;
    private double _lastPosition;

    public MusicPlayerViewModel(AudioViewModel owner)
    {
        _owner = owner;
        P.Changed += () => Application.Current?.Dispatcher.BeginInvoke(Rebuild);
        Rebuild();
    }

    public ObservableCollection<TrackRow> Tracks { get; } = new();
    public ObservableCollection<string> SavedPlaylists { get; } = new();
    [ObservableProperty] private TrackRow? _selectedTrack;
    partial void OnSelectedTrackChanged(TrackRow? value)
    {
        if (value is not null) P.SelectWhenStopped(value.Index);
    }
    [ObservableProperty] private string? _selectedPlaylist;
    [ObservableProperty] private string _newPlaylistName = "";

    public string PlaylistName => P.PlaylistName;
    public bool IsEmpty => Tracks.Count == 0;
    public string NowPlaying => P.Current is { } t ? t.Title : "No song loaded";
    public string StateText => P.IsPlaying ? "Playing" : P.PausedByMode ? "Held: the audio mode has no music" : P.Position > 0 ? "Paused" : "Stopped";
    public string PlayGlyph => P.IsPlaying ? "❚❚" : "▶";
    public string PlayName => P.IsPlaying ? "Pause" : "Play";
    public string TimeText => $"{Fmt(P.Position)} / {Fmt(P.Duration)}";
    public double Duration => Math.Max(1, P.Duration);
    public string Error => P.LastError ?? "";
    public string ModeHint => _owner.S.Mode.HasMusic() ? "" : "The current audio mode has no music. Choose Custom music or Hybrid (Overview) to hear it.";
    public double Position
    {
        get => _lastPosition = P.Position;
        set { if (Math.Abs(value - _lastPosition) > 1.0) { P.Seek(value); _lastPosition = value; } }
    }
    public bool Shuffle { get => P.Shuffle; set => P.SetShuffle(value); }
    public IReadOnlyList<Option<RepeatMode>> RepeatModes { get; } =
    [
        new(RepeatMode.Off, "Repeat off"), new(RepeatMode.Track, "Repeat track"), new(RepeatMode.Playlist, "Repeat playlist"),
    ];
    public Option<RepeatMode> Repeat { get => RepeatModes.First(r => r.Value == P.Repeat); set { if (value is not null) P.SetRepeat(value.Value); } }

    private static string Fmt(double s) => s <= 0 || !double.IsFinite(s) ? "0:00" : $"{(int)s / 60}:{(int)s % 60:00}";

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Music (*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.aiff)|*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.aif;*.aiff|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog() == true) ImportFiles(dlg.FileNames);
    }

    [RelayCommand]
    private void ImportFolder()
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true) ImportFiles([dlg.FolderName]);
    }

    /// <summary>Files or folders (drag-and-drop or dialogs). Folders add their supported files (top two levels).</summary>
    public void ImportFiles(IEnumerable<string> paths)
    {
        var files = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                try
                {
                    files.AddRange(Directory.EnumerateFiles(p, "*.*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true })
                        .Where(Playlist.IsSupported).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(2000));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _owner.Status = "Folder could not be read: " + ex.Message; }
            }
            else files.Add(p);
        }
        var added = P.Import(files);
        _owner.Status = added > 0
            ? $"Added {added} song(s) to '{P.PlaylistName}'. Files stay where they are; only their location is remembered."
            : "No new supported songs found (MP3, WAV, FLAC, OGG, M4A/AAC, WMA, AIFF).";
    }

    [RelayCommand] private void ImportDropped(string[]? paths) { if (paths is { Length: > 0 }) ImportFiles(paths); }
    [RelayCommand] private void PlayPause() { if (!P.IsPlaying && SelectedTrack is { } t && t.Index != P.CurrentIndex) P.Play(t.Index); else P.TogglePlay(); }
    public string SongPreviewLabel => _owner.LabelFor("song");
    [RelayCommand] private void PreviewSong() => _owner.Host.Audio.PreviewSong(SelectedTrack is { } t ? P.Tracks.ElementAtOrDefault(t.Index)?.Path : P.Current?.Path);
    [RelayCommand] private void PlaySelected() { if (SelectedTrack is { } t) P.Play(t.Index); }
    [RelayCommand] private void Stop() => P.Stop();
    [RelayCommand] private void Next() => P.Next();
    [RelayCommand] private void Previous() => P.Previous();
    [RelayCommand] private void Remove() { if (SelectedTrack is { } t) P.Remove(t.Index); }

    [RelayCommand]
    private void Clear()
    {
        if (Tracks.Count == 0) return;
        if (!Dialogs.Confirm("Clear playlist", $"Remove every song from '{P.PlaylistName}'? The music files themselves are not touched.", "CLEAR")) return;
        P.Clear();
    }

    [RelayCommand]
    private void NewPlaylist()
    {
        var name = string.IsNullOrWhiteSpace(NewPlaylistName) ? $"Playlist {DateTime.Now:yyyy-MM-dd HH.mm}" : NewPlaylistName;
        P.NewPlaylist(name);
        NewPlaylistName = "";
        _owner.Status = $"New playlist '{P.PlaylistName}'.";
    }

    [RelayCommand]
    private void SaveAs()
    {
        if (string.IsNullOrWhiteSpace(NewPlaylistName)) { _owner.Status = "Type a name for the playlist first."; return; }
        P.SaveAs(NewPlaylistName);
        NewPlaylistName = "";
        _owner.Status = $"Saved as '{P.PlaylistName}'.";
    }

    [RelayCommand]
    private void LoadPlaylist()
    {
        if (SelectedPlaylist is not { } n) return;
        _owner.Status = P.LoadPlaylist(n) ? $"Loaded '{n}'." : P.LastError ?? $"'{n}' could not be loaded.";
    }

    [RelayCommand]
    private void DeletePlaylist()
    {
        if (SelectedPlaylist is not { } n) return;
        if (!Dialogs.Confirm("Delete playlist", $"Delete the playlist '{n}'? Only the list is deleted — your music files are not touched.", "DELETE", true)) return;
        P.DeletePlaylist(n);
        _owner.Status = $"Deleted playlist '{n}'.";
    }

    private void Rebuild()
    {
        var cur = P.CurrentIndex;
        var sel = SelectedTrack?.Index;
        Tracks.Clear();
        var list = P.Tracks;
        for (var i = 0; i < list.Count; i++)
            Tracks.Add(new TrackRow(i, list[i].Title, Fmt(list[i].DurationSeconds), P.IsMissing(list[i]), i == cur));
        SelectedTrack = sel is { } s && s < Tracks.Count ? Tracks[s] : null;
        var saved = P.SavedPlaylists;
        if (!saved.SequenceEqual(SavedPlaylists)) { SavedPlaylists.Clear(); foreach (var n in saved) SavedPlaylists.Add(n); }
        OnPropertyChanged(string.Empty);
    }

    public void Refresh()
    {
        foreach (var p in new[] { nameof(SongPreviewLabel), nameof(TimeText), nameof(Position), nameof(Duration), nameof(StateText), nameof(PlayGlyph), nameof(PlayName), nameof(NowPlaying), nameof(ModeHint), nameof(Error) })
            OnPropertyChanged(p);
    }
}

/// <summary>Audio Studio: adaptive audio additions (modes, buses, ambience, distortion, music, output).</summary>
public sealed partial class AudioViewModel
{
    private MusicPlayerViewModel? _music;
    private IReadOnlyList<OutputDeviceOption>? _devices;

    public MusicPlayerViewModel Music => _music ??= new MusicPlayerViewModel(this);
    public ObservableCollection<AmbientBandRow> AmbientBands { get; private set; } = new();
    public ObservableCollection<ProcessorRow> Processors { get; private set; } = new();
    public ObservableCollection<MappingRow> Mappings { get; private set; } = new();

    public IReadOnlyList<Option<AudioMode>> Modes { get; } =
    [
        new(AudioMode.Hybrid, "Hybrid", "Your music + adaptive ambience + effect sounds, mixed with ducking."),
        new(AudioMode.AdaptiveAmbience, "Adaptive ambience", "The intensity-following soundtrack + effect sounds."),
        new(AudioMode.CustomMusic, "Custom music", "Your music + effect sounds."),
        new(AudioMode.EffectsOnly, "Effects only", "Only the individual effect sounds."),
        new(AudioMode.Muted, "Muted", "All application audio off."),
    ];

    public Option<AudioMode> SelectedMode
    {
        get => Modes.First(m => m.Value == S.Mode);
        set
        {
            if (value is null || value.Value == S.Mode) return;
            S.Mode = value.Value;
            Changed();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ModeDescription));
            OnPropertyChanged(nameof(MusicOn));
            OnPropertyChanged(nameof(AmbientOn));
            Music.Refresh();
            Status = $"Audio mode: {value.Label}.";
        }
    }

    public string ModeDescription => SelectedMode.Description + (S.Enabled ? "" : " (Audio is off — turn it on above.)");

    public double MusicVolume { get => S.Mix.MusicVolume * 100; set { S.Mix.MusicVolume = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public double AmbientVolume { get => S.Mix.AmbientVolume * 100; set { S.Mix.AmbientVolume = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public double EffectsVolume { get => S.Mix.EffectsVolume * 100; set { S.Mix.EffectsVolume = Math.Clamp(Math.Round(value) / 100, 0, 1.5); Changed(); OnPropertyChanged(); } }
    public double Ducking { get => S.Mix.Ducking * 100; set { S.Mix.Ducking = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public double EpisodeBoostDb { get => S.Mix.EpisodeBoostDb; set { S.Mix.EpisodeBoostDb = Math.Clamp(Math.Round(value * 2) / 2, 0, 6); Changed(); OnPropertyChanged(); } }

    // ---- live readouts
    public string IntensityText => $"{Host.Engine.LiveIntensity * 100:0} %";
    public double IntensityValue => Host.Engine.LiveIntensity * 100;
    public string BandText => Host.Audio.AmbientStatus;
    public string ProfileText => Host.Settings.ActiveProfile + (Host.Settings.ProfileModified ? " · MODIFIED" : "");
    public double MusicMeter => Math.Min(100, (Host.Audio.Engine?.Mixer.MusicPeak ?? 0) / AudioFormat.Ceiling * 100);
    public double AmbientMeter => Math.Min(100, (Host.Audio.Engine?.Mixer.AmbientPeak ?? 0) / AudioFormat.Ceiling * 100);
    public string DistortionLive
    {
        get
        {
            var mask = Host.Audio.MusicFx.ActiveMask | Host.Audio.AmbientFx.ActiveMask;
            if (mask == 0) return "NEUTRAL";
            var names = Enum.GetValues<DistortionKind>().Where(k => (mask & (1 << (int)k)) != 0).Select(k => k.ToString().ToUpperInvariant());
            return string.Join(" · ", names);
        }
    }
    public string CoordinatorText => Host.Audio.Coordinator.LastEvent;

    // ---- ambience
    public double CrossfadeSeconds { get => S.Ambient.CrossfadeSeconds; set { S.Ambient.CrossfadeSeconds = Math.Clamp(Math.Round(value * 2) / 2, 1, 30); Changed(); OnPropertyChanged(); } }
    public double HysteresisPercent { get => S.Ambient.HysteresisPercent; set { S.Ambient.HysteresisPercent = Math.Clamp(Math.Round(value), 0, 15); Changed(); OnPropertyChanged(); } }
    public double HoldSeconds { get => S.Ambient.HoldSeconds; set { S.Ambient.HoldSeconds = Math.Clamp(Math.Round(value * 2) / 2, 0, 30); Changed(); OnPropertyChanged(); } }
    public bool GlitchTransitions { get => S.Ambient.GlitchTransitions; set { S.Ambient.GlitchTransitions = value; Changed(); OnPropertyChanged(); } }
    public IReadOnlyList<Option<CrossfadeCurve>> Curves { get; } =
    [
        new(CrossfadeCurve.EqualPower, "Equal power (constant loudness)"), new(CrossfadeCurve.SCurve, "S-curve"), new(CrossfadeCurve.Linear, "Linear"),
    ];
    public Option<CrossfadeCurve> Curve { get => Curves.First(c => c.Value == S.Ambient.Curve); set { if (value is null) return; S.Ambient.Curve = value.Value; Changed(); OnPropertyChanged(); } }
    public string AmbientPackText
    {
        get
        {
            var approved = Host.Audio.Catalog.Bands.Count(b => b.Status == AmbientStatus.Approved);
            return approved == 5 ? "All five bands use approved original soundtracks."
                : $"{approved} of 5 bands have an approved soundtrack. Bands without one stay silent (or use a file you choose with REPLACE).";
        }
    }

    public bool MusicOn { get => S.MusicOn; set => SelectedMode = Modes.First(m => m.Value == AudioModes.Compose(value, S.AmbientOn)); }
    public bool AmbientOn { get => S.AmbientOn; set => SelectedMode = Modes.First(m => m.Value == AudioModes.Compose(S.MusicOn, value)); }
    private DominanceSettings Dominance => S.Takeover.Dominance;
    public IReadOnlyList<MixingFocus> FocusOptions { get; } = Enum.GetValues<MixingFocus>();
    public MixingFocus MixFocus { get => Dominance.Focus; set { Dominance.Focus = value; Changed(); OnPropertyChanged(); } }
    public RecoveryCurve MixCurve { get => Dominance.Curve; set { Dominance.Curve = value; Changed(); OnPropertyChanged(); } }
    public IReadOnlyList<string> MixEvents { get; } = ["Cinematic", "GlitchCut", "TotalBreakdown", "terminal-psychosis", "neural-collapse-episode", "optical-overload", "breakdown", "sandevistan"];
    private string _mixEvent = "terminal-psychosis";
    public string MixEvent { get => _mixEvent; set { if (value == null) return; _mixEvent = value; OnPropertyChanged(); OnPropertyChanged(nameof(EventFocus)); } }
    public MixingFocus EventFocus { get => Dominance.Overrides.GetValueOrDefault(MixEvent, MixFocus); set { Dominance.Overrides[MixEvent] = value; Changed(); OnPropertyChanged(); } }
    [RelayCommand] private void ClearMixOverride() { Dominance.Overrides.Remove(MixEvent); Changed(); OnPropertyChanged(nameof(EventFocus)); }
    public double MixShift { get => Dominance.Shift * 100; set { Dominance.Shift = value / 100; Changed(); OnPropertyChanged(); } }
    public double MixDuck { get => Dominance.Duck * 100; set { Dominance.Duck = value / 100; Changed(); OnPropertyChanged(); } }
    public double MixBoost { get => Dominance.Boost * 100; set { Dominance.Boost = value / 100; Changed(); OnPropertyChanged(); } }
    public double MixMusicOut { get => Dominance.MusicOut * 1; set { Dominance.MusicOut = value / 1; Changed(); OnPropertyChanged(); } }
    public double MixMusicIn { get => Dominance.MusicIn * 1; set { Dominance.MusicIn = value / 1; Changed(); OnPropertyChanged(); } }
    public double MixAmbientOut { get => Dominance.AmbientOut * 1; set { Dominance.AmbientOut = value / 1; Changed(); OnPropertyChanged(); } }
    public double MixAmbientIn { get => Dominance.AmbientIn * 1; set { Dominance.AmbientIn = value / 1; Changed(); OnPropertyChanged(); } }
    public double MixHold { get => Dominance.Hold * 1; set { Dominance.Hold = value / 1; Changed(); OnPropertyChanged(); } }
    public double MixMinimumMusic { get => Dominance.MinimumMusic * 100; set { Dominance.MinimumMusic = value / 100; Changed(); OnPropertyChanged(); } }
    public double MixMaximumAmbient { get => Dominance.MaximumAmbient * 100; set { Dominance.MaximumAmbient = value / 100; Changed(); OnPropertyChanged(); } }
    internal string LabelFor(string key, string idle = "▶ Preview Audio") => Host.Audio.PreviewKey == key ? "■ Stop Preview" : idle;
    public string TakeoverLabel => LabelFor("takeover", "▶ Preview Takeover");
    public string BreakdownLabel => LabelFor("breakdown", "▶ Preview Breakdown");
    public double PreviewPercent => 100 * Host.Audio.PreviewProgress;
    public string PreviewState => Host.Audio.PreviewStatus.Length > 0 ? Host.Audio.PreviewStatus : Host.Audio.PreviewKey switch
    {
        "takeover" or "breakdown" => Host.Audio.Coordinator.Phase.ToString(),
        null => "",
        _ => "Preview playing"
    };
    [RelayCommand] private void PreviewBreakdown() => Status = Host.Audio.PreviewTakeover(TakeoverStyle.TotalBreakdown, true);
    private string? _lastPreview;
    public bool KeepPlayingAfterSession { get => S.Player.KeepPlayingAfterSession; set { S.Player.KeepPlayingAfterSession = value; Changed(); OnPropertyChanged(); } }
    public bool ReactiveEnabled { get => S.Reactive.Enabled; set { S.Reactive.Enabled = value; Changed(); OnPropertyChanged(); } }
    public bool TakeoverEnabled { get => S.Takeover.Enabled; set { S.Takeover.Enabled = value; Changed(); OnPropertyChanged(); } }
    public IReadOnlyList<TakeoverStyle> Styles { get; } = Enum.GetValues<TakeoverStyle>();
    public TakeoverStyle Style
    {
        get => S.Takeover.Style;
        set { if (value == S.Takeover.Style) return; S.Takeover.Style = value; Changed(); OnPropertyChanged(string.Empty); }
    }
    public string LiveMusicLevel => Host.Audio.Player.IsPlaying && S.Enabled && S.MusicOn
        ? $"Music {MusicVolume:0}% · Now {MusicVolume * (Host.Audio.Engine?.Mixer.MusicModifierApplied ?? 1):0}%" : "Music idle";
    [RelayCommand] private void PreviewTakeover() => Status = Host.Audio.PreviewTakeover();
    public double ReactiveStrength { get => S.Reactive.Strength * 100; set { S.Reactive.Strength = value / 100; Changed(); OnPropertyChanged(); } }
    public double TakeoverFrequency { get => S.Takeover.Frequency * 100; set { S.Takeover.Frequency = value / 100; Changed(); OnPropertyChanged(); } }
    public double FadeOut { get => S.Takeover.For(S.Takeover.Style).FadeOutSeconds; set { S.Takeover.For(S.Takeover.Style).FadeOutSeconds = value; Changed(); OnPropertyChanged(); } }
    public double Spotlight { get => S.Takeover.For(S.Takeover.Style).SpotlightSeconds; set { S.Takeover.For(S.Takeover.Style).SpotlightSeconds = value; Changed(); OnPropertyChanged(); } }
    public double FadeIn { get => S.Takeover.For(S.Takeover.Style).FadeInSeconds; set { S.Takeover.For(S.Takeover.Style).FadeInSeconds = value; Changed(); OnPropertyChanged(); } }
    public double StyleDepth { get => S.Takeover.For(S.Takeover.Style).DistortionStrength * 100; set { S.Takeover.For(S.Takeover.Style).DistortionStrength = value / 100; Changed(); OnPropertyChanged(); } }
    public double ReactiveAttack { get => S.Reactive.AttackSeconds; set { S.Reactive.AttackSeconds = value; Changed(); OnPropertyChanged(); } }
    public double ReactiveRelease { get => S.Reactive.ReleaseSeconds; set { S.Reactive.ReleaseSeconds = value; Changed(); OnPropertyChanged(); } }
    public double ReactionFrequency { get => S.Reactive.Frequency * 100; set { S.Reactive.Frequency = value / 100; Changed(); OnPropertyChanged(); } }
    public double DuckDepth { get => S.Reactive.DuckDepth * 100; set { S.Reactive.DuckDepth = value / 100; Changed(); OnPropertyChanged(); } }
    public double TakeoverCooldown { get => S.Takeover.CooldownSeconds; set { S.Takeover.CooldownSeconds = value; Changed(); OnPropertyChanged(); } }

    public double MinMusic { get => S.Reactive.MinLevel * 100; set { S.Reactive.MinLevel = value / 100; Changed(); OnPropertyChanged(); } }
    public double MaxLift { get => S.Reactive.MaxLift * 100; set { S.Reactive.MaxLift = value / 100; Changed(); OnPropertyChanged(); } }
    public double Fluctuation { get => S.Reactive.FluctuationStrength * 100; set { S.Reactive.FluctuationStrength = value / 100; Changed(); OnPropertyChanged(); } }
    public double SvMusic { get => S.Sandevistan.MusicLevel * 100; set { S.Sandevistan.MusicLevel = value / 100; Changed(); OnPropertyChanged(); } }
    public double SvAmbient { get => S.Sandevistan.AmbientLevel * 100; set { S.Sandevistan.AmbientLevel = value / 100; Changed(); OnPropertyChanged(); } }
    public double SvTransition { get => S.Sandevistan.TransitionSeconds; set { S.Sandevistan.TransitionSeconds = value; Changed(); OnPropertyChanged(); } }
    public double EpisodeThreshold { get => S.Takeover.MinEpisodeComplexity; set { S.Takeover.MinEpisodeComplexity = (int)Math.Round(value); Changed(); OnPropertyChanged(); } }
    public double StyleConcurrency { get => S.Takeover.Current.MaxConcurrent; set { S.Takeover.Current.MaxConcurrent = (int)Math.Round(value); Changed(); OnPropertyChanged(); } }
    public double StyleFluctuation { get => S.Takeover.Current.VolumeFluctuation * 100; set { S.Takeover.Current.VolumeFluctuation = value / 100; Changed(); OnPropertyChanged(); } }
    public double StylePitch { get => S.Takeover.Current.PitchRange; set { S.Takeover.Current.PitchRange = value; Changed(); OnPropertyChanged(); } }
    public bool SvTime { get => S.Sandevistan.TimeDilation; set { S.Sandevistan.TimeDilation = value; Changed(); OnPropertyChanged(); } }
    public bool MajorEpisodes { get => S.Takeover.TriggerOnMajorEpisodes; set { S.Takeover.TriggerOnMajorEpisodes = value; Changed(); OnPropertyChanged(); } }
    public bool HighBand { get => S.Takeover.TriggerOnCyberpsychoBand; set { S.Takeover.TriggerOnCyberpsychoBand = value; Changed(); OnPropertyChanged(); } }
    public bool RequireSong { get => S.Takeover.RequireMusic; set { S.Takeover.RequireMusic = value; Changed(); OnPropertyChanged(); } }
    public bool StyleDistortion { get => S.Takeover.Current.Distortion; set { S.Takeover.Current.Distortion = value; Changed(); OnPropertyChanged(); } }
    public IReadOnlyList<RecoveryCurve> RecoveryCurves { get; } = Enum.GetValues<RecoveryCurve>();
    public RecoveryCurve ReactionCurve { get => S.Reactive.Curve; set { S.Reactive.Curve = value; Changed(); OnPropertyChanged(); } }
    // ---- distortion
    public bool DistortionEnabled { get => S.Distortion.Enabled; set { S.Distortion.Enabled = value; Changed(); OnPropertyChanged(); } }
    public double DistortionStrength { get => S.Distortion.Strength * 100; set { S.Distortion.Strength = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    /// <summary>Simple-mode DISTORTION FREQUENCY: how often eligible visual moments distort the music (0–100 %).</summary>
    public double DistortionFrequency { get => S.Distortion.Frequency * 100; set { S.Distortion.Frequency = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public double DistortionProbability { get => S.Distortion.Probability * 100; set { S.Distortion.Probability = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public double AmbientDistortion { get => S.Distortion.AmbientAmount * 100; set { S.Distortion.AmbientAmount = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public IReadOnlyList<Option<TimeDilationMode>> DilationModes { get; } =
    [
        new(TimeDilationMode.Tape, "Tape slowdown — speed and pitch drop together"),
        new(TimeDilationMode.PitchPreserving, "Time stretch — tempo slows, pitch held"),
    ];
    public Option<TimeDilationMode> DilationMode { get => DilationModes.First(m => m.Value == S.Distortion.TimeDilation); set { if (value is null) return; S.Distortion.TimeDilation = value.Value; Changed(); OnPropertyChanged(); } }
    public double SlowdownPercent { get => S.Distortion.SlowdownFactor * 100; set { S.Distortion.SlowdownFactor = Math.Clamp(Math.Round(value) / 100, 0.35, 0.95); Changed(); OnPropertyChanged(); } }
    public double TransitionSeconds { get => S.Distortion.TransitionSeconds; set { S.Distortion.TransitionSeconds = Math.Clamp(Math.Round(value * 20) / 20, 0.05, 3); Changed(); OnPropertyChanged(); } }
    public double RecoverySeconds { get => S.Distortion.RecoverySeconds; set { S.Distortion.RecoverySeconds = Math.Clamp(Math.Round(value * 20) / 20, 0.1, 4); Changed(); OnPropertyChanged(); } }
    public double MaxEffectSeconds { get => S.Distortion.MaxEffectSeconds; set { S.Distortion.MaxEffectSeconds = Math.Clamp(Math.Round(value), 1, 20); Changed(); OnPropertyChanged(); } }
    public double MaxPitch { get => S.Distortion.MaxPitchSemitones; set { S.Distortion.MaxPitchSemitones = Math.Clamp(Math.Round(value * 2) / 2, 0, 7); Changed(); OnPropertyChanged(); } }
    public double StutterLength { get => S.Distortion.StutterLengthMs; set { S.Distortion.StutterLengthMs = Math.Clamp(Math.Round(value / 5) * 5, 20, 400); Changed(); OnPropertyChanged(); } }
    public double StutterRepeats { get => S.Distortion.StutterRepeats; set { S.Distortion.StutterRepeats = (int)Math.Clamp(Math.Round(value), 1, 16); Changed(); OnPropertyChanged(); } }
    public double StutterDensity { get => S.Distortion.StutterDensity * 100; set { S.Distortion.StutterDensity = Math.Clamp(Math.Round(value) / 100, 0.1, 1); Changed(); OnPropertyChanged(); } }
    public double BitDepth { get => S.Distortion.BitDepth; set { S.Distortion.BitDepth = Math.Clamp(Math.Round(value), 3, 12); Changed(); OnPropertyChanged(); } }
    public double Downsample { get => S.Distortion.DownsampleFactor; set { S.Distortion.DownsampleFactor = Math.Clamp(Math.Round(value), 1, 16); Changed(); OnPropertyChanged(); } }
    public double DropoutMs { get => S.Distortion.DropoutMs; set { S.Distortion.DropoutMs = Math.Clamp(Math.Round(value / 5) * 5, 20, 600); Changed(); OnPropertyChanged(); } }
    public double StereoDelayMs { get => S.Distortion.StereoDelayMs; set { S.Distortion.StereoDelayMs = Math.Clamp(Math.Round(value), 0, 25); Changed(); OnPropertyChanged(); } }
    public double DriveDb { get => S.Distortion.DriveDb; set { S.Distortion.DriveDb = Math.Clamp(Math.Round(value), 0, 18); Changed(); OnPropertyChanged(); } }
    public double MaxConcurrent { get => S.Distortion.MaxConcurrent; set { S.Distortion.MaxConcurrent = (int)Math.Clamp(Math.Round(value), 1, 6); Changed(); OnPropertyChanged(); } }
    public double DistortionCooldown { get => S.Distortion.CooldownSeconds; set { S.Distortion.CooldownSeconds = Math.Clamp(Math.Round(value * 10) / 10, 0, 30); Changed(); OnPropertyChanged(); } }

    internal IReadOnlyList<Option<DistortionKind?>> KindChoices { get; } =
        new Option<DistortionKind?>[] { new(null, "— NONE —") }.Concat(Enum.GetValues<DistortionKind>().Select(k => new Option<DistortionKind?>(k, k.ToString().ToUpperInvariant()))).ToList();

    [RelayCommand]
    private void ResetMappings()
    {
        S.Distortion.Mappings.Clear();
        Changed();
        foreach (var m in Mappings) m.RefreshAll();
        Status = "Effect-to-audio mappings reset to the defaults.";
    }

    // ---- output (machine)
    public IReadOnlyList<OutputDeviceOption> Devices => _devices ??= Host.Audio.ListOutputDevices();
    public OutputDeviceOption? SelectedDevice
    {
        get => Devices.FirstOrDefault(d => d.Id == Host.Settings.Audio.Output.DeviceId) ?? Devices[0];
        set
        {
            if (value is null || value.Id == Host.Settings.Audio.Output.DeviceId) return;
            Host.Settings.Audio.Output.DeviceId = value.Id;
            Host.OnAudioChanged();
            OnPropertyChanged();
            Status = $"Output: {value.Name}.";
        }
    }
    public double BufferMs
    {
        get => Host.Settings.Audio.Output.BufferMs;
        set { Host.Settings.Audio.Output.BufferMs = (int)Math.Clamp(Math.Round(value / 10) * 10, 20, 200); Host.OnAudioChanged(); OnPropertyChanged(); }
    }
    [RelayCommand] private void RefreshDevices() { _devices = null; OnPropertyChanged(nameof(Devices)); OnPropertyChanged(nameof(SelectedDevice)); }

    private void BuildAdaptiveRows()
    {
        AmbientBands = new(Enumerable.Range(0, AmbientSettings.Bands).Select(i => new AmbientBandRow(this, i)));
        Processors = new(
        [
            new(this, DistortionKind.TimeDilation, "TIME DILATION", "Slow-down (tape or pitch-preserving stretch)"),
            new(this, DistortionKind.PitchDrop, "PITCH DROP", "Temporary pitch fall"),
            new(this, DistortionKind.PitchRise, "PITCH RISE", "Temporary pitch rise"),
            new(this, DistortionKind.PitchSweep, "PITCH SWEEP", "Slow swing down and up"),
            new(this, DistortionKind.MicroPitch, "MICRO-INSTABILITY", "Small random pitch drift"),
            new(this, DistortionKind.Stutter, "GLITCH STUTTER", "Repeats short slices with soft edges"),
            new(this, DistortionKind.Bitcrush, "BITCRUSH", "Bit-depth and sample-rate reduction"),
            new(this, DistortionKind.Dropout, "SIGNAL DROPOUT", "Fragmented interruptions"),
            new(this, DistortionKind.StereoDesync, "STEREO DESYNC", "Channel delay and width change"),
            new(this, DistortionKind.StereoSweep, "STEREO SWEEP", "Directional movement"),
            new(this, DistortionKind.Saturation, "DIGITAL DISTORTION", "Saturation + filter modulation (level-compensated)"),
            new(this, DistortionKind.Echo, "TEMPORAL ECHO", "Short delayed fragments"),
            new(this, DistortionKind.FilterSweep, "FILTER SWEEP", "Resonant low-pass sweep down and back"),
            new(this, DistortionKind.DigitalTransient, "DIGITAL TRANSIENTS", "Short, level-limited digital crackle"),
            new(this, DistortionKind.VolumeInstability, "VOLUME INSTABILITY", "Unstable level wobble"),
        ]);
        Mappings = new(
        [
            new(this, AudioCoordinator.SandevistanSource, "SANDEVISTAN"),
            new(this, AudioCoordinator.EpisodeSource, "CYBERPSYCHO EPISODES (staged)"),
            new(this, AudioCoordinator.EventSource, "DIRECTOR EVENTS"),
            new(this, "reality-desync", "REALITY DESYNC"),
            new(this, "frame-collapse", "FRAME COLLAPSE"),
            new(this, "neural-fracture", "NEURAL FRACTURE / OVERLOAD"),
            new(this, "optical-overload", "OPTICAL OVERLOAD"),
            new(this, "chromatic-shockwave", "CHROMATIC SHOCKWAVE"),
            new(this, "temporal-echo", "TEMPORAL ECHO"),
            new(this, "signal-decay", "SIGNAL DECAY"),
            new(this, "data-rot", "DATA ROT"),
            new(this, "signal-cascade", "SIGNAL CASCADE"),
            new(this, "temporal-stutter", "TEMPORAL STUTTER"),
            new(this, "perception-collapse", "PERCEPTION COLLAPSE"),
            new(this, "reality-shatter", "REALITY SHATTER"),
            new(this, "frame-dislocation", "FRAME DISLOCATION"),
            new(this, "neural-static-storm", "NEURAL STATIC STORM"),
            new(this, "cyberware-feedback", "CYBERWARE FEEDBACK"),
            new(this, "digital-afterburn", "DIGITAL AFTERBURN"),
            new(this, "false-window-echo", "FALSE WINDOW ECHO"),
        ]);
        foreach (var key in AudioCoordinator.DefaultMappings.Keys.Where(key => Mappings.All(row => row.Source != key)))
            Mappings.Add(new(this, key, key.Replace('-', ' ').ToUpperInvariant()));
    }

    private void RefreshAdaptive()
    {
        foreach (var p in new[] { nameof(IntensityText), nameof(IntensityValue), nameof(BandText), nameof(MusicMeter), nameof(AmbientMeter),
                                  nameof(LiveMusicLevel), nameof(DistortionLive), nameof(CoordinatorText), nameof(ProfileText) })
            OnPropertyChanged(p);
        OnPropertyChanged(nameof(PreviewPercent));
        OnPropertyChanged(nameof(PreviewState));
        if (_lastPreview != Host.Audio.PreviewKey)
        {
            _lastPreview = Host.Audio.PreviewKey;
            OnPropertyChanged(nameof(ClipPreviewLabel));
            OnPropertyChanged(nameof(TakeoverLabel));
            OnPropertyChanged(nameof(BreakdownLabel));
            foreach (var row in Categories) row.RefreshPreview();
            foreach (var row in EffectVolumes) row.RefreshPreview();
            foreach (var row in Cues) row.RefreshPreview();
            foreach (var row in Processors) row.RefreshAll();
        }
        foreach (var b in AmbientBands) b.RefreshLive();
        Music.Refresh();
    }

    private void RefreshAdaptiveAll()
    {
        foreach (var b in AmbientBands) b.RefreshAll();
        foreach (var p in Processors) p.RefreshAll();
        foreach (var m in Mappings) m.RefreshAll();
    }
}
