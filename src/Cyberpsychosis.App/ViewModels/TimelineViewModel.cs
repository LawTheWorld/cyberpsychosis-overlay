using System.Collections.ObjectModel;
using System.Windows.Threading;
using Cyberpsychosis.App.Controls;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Episodes;
using Cyberpsychosis.Effects.Timeline;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

public sealed record TrackKindOption(TrackKind Kind, string Label);
public sealed record TargetOption(string Id, string Label);

/// <summary>
/// Timeline Studio. The edited model is the active profile's <c>Experience.Timeline</c> (edited in place on the UI
/// thread, published to the engine as an immutable clone after every edit, saved with the profile's debounce).
/// Binding map: canvas ↔ ITimelineEditorHost (edits, selection, seek, undo); transport → host.Timeline*;
/// inspector → selected keyframes/event; settings (enabled, loop, speed, duration, mapping) → model.
/// </summary>
public sealed partial class TimelineViewModel : PageViewModel, ITimelineEditorHost
{
    private const int UndoLimit = 100;
    private readonly Stack<IntensityTimeline> _undo = new();
    private readonly Stack<IntensityTimeline> _redo = new();
    private readonly DispatcherTimer _playheadTimer;
    private TimelineCanvas? _canvas;
    private TimelineTrack? _selTrack;
    private List<Keyframe> _selKeys = new();
    private TimelineEvent? _selEvent;

    public TimelineViewModel(ApplicationHost host) : base(host)
    {
        _playheadTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => PollPlayhead(), System.Windows.Application.Current.Dispatcher);
        EffectOptions = host.Registry.All.Select(d => new TargetOption(d.Metadata.Id, d.Metadata.Name)).OrderBy(o => o.Label).ToList();
        _newTrackEffect = EffectOptions.FirstOrDefault();
        _newTrackKind = TrackKinds[0];
    }

    /// <summary>Seconds visible in the editor (for the scrollbar).</summary>
    public double VisibleSeconds => Math.Max(1, ((_canvas?.ActualWidth ?? 900) - TimelineCanvas.HeaderWidth) / PixelsPerSecond);
    public double ScrollMaximum => Math.Max(0, Timeline.DurationSeconds - VisibleSeconds + 1);
    partial void OnPixelsPerSecondChanged(double value) { OnPropertyChanged(nameof(VisibleSeconds)); OnPropertyChanged(nameof(ScrollMaximum)); }

    public override string Title => "INTENSITY TIMELINE";
    public override string Subtitle => "Automate intensity over time: master and per-effect curves, exact-time effect cues, Sandevistan, episodes, audio cues and recovery periods. Saved with the active profile.";

    public IntensityTimeline Timeline => Host.Settings.Experience.Timeline;
    [ObservableProperty] private int _revision;
    [ObservableProperty] private double _playhead;
    [ObservableProperty] private double _pixelsPerSecond = 28;
    [ObservableProperty] private double _scrollSeconds;
    [ObservableProperty] private string _status = "";

    // ------------------------------------------------------------------ timeline settings

    public bool Enabled { get => Timeline.Enabled; set { Edit(() => Timeline.Enabled = value); } }
    public bool Loop { get => Timeline.Loop; set { Edit(() => Timeline.Loop = value); } }
    public double Speed { get => Timeline.Speed * 100; set { Edit(() => Timeline.Speed = Math.Clamp(Math.Round(value / 5) * 5 / 100, 0.25, 4)); } }
    public double Duration
    {
        get => Timeline.DurationSeconds;
        set { Edit(() => TimelineEditing.SetDuration(Timeline, Math.Round(value))); OnPropertyChanged(nameof(DurationText)); OnPropertyChanged(nameof(ScrollMaximum)); }
    }
    public string DurationText => TimelineCanvas.FormatTime(Timeline.DurationSeconds);

    public IReadOnlyList<double> SnapOptions { get; } = [0, 0.1, 0.25, 0.5, 1, 2, 5];
    [ObservableProperty] private double _snapSeconds = 0.5;

    public double MapStrength { get => Timeline.Mapping.Strength * 100; set => Edit(() => Timeline.Mapping.Strength = Pct(value)); }
    public double MapFrequency { get => Timeline.Mapping.Frequency * 100; set => Edit(() => Timeline.Mapping.Frequency = Pct(value)); }
    public double MapCoverage { get => Timeline.Mapping.Coverage * 100; set => Edit(() => Timeline.Mapping.Coverage = Pct(value)); }
    public double MapMaxSimultaneous { get => Timeline.Mapping.MaxSimultaneous * 100; set => Edit(() => Timeline.Mapping.MaxSimultaneous = Pct(value)); }
    public double MapEpisodeSeverity { get => Timeline.Mapping.EpisodeSeverity * 100; set => Edit(() => Timeline.Mapping.EpisodeSeverity = Pct(value)); }
    public double MapEpisodeProbability { get => Timeline.Mapping.EpisodeProbability * 100; set => Edit(() => Timeline.Mapping.EpisodeProbability = Pct(value)); }
    private static double Pct(double v) => Math.Clamp(Math.Round(v) / 100, 0, 1);

    public bool ManualOverride
    {
        get => Host.ManualMasterOverride;
        set { Host.ManualMasterOverride = value; OnPropertyChanged(); OnPropertyChanged(nameof(SourceText)); }
    }

    // ------------------------------------------------------------------ live readouts

    private EngineStats S => Host.Engine.Stats;
    public string StateText => S.TimelineState switch
    {
        TimelineState.Playing => Host.IsPaused ? "PLAYING — HELD BY APP PAUSE" : "PLAYING",
        TimelineState.Paused => "PAUSED",
        _ => Host.SessionRequested ? "STOPPED — PROFILE BASELINE" : "STOPPED — EFFECTS OFF",
    };
    public bool IsPlaying => S.TimelineState == TimelineState.Playing;
    public string PlayheadText => $"{TimelineCanvas.FormatTime(Playhead)} / {DurationText}";
    public string IntensityText => Host.SessionRequested ? $"{Host.Engine.LiveMaster * 100:0}%" : "—";
    /// <summary>0..1 for the segment meter (it takes a fraction, not a percentage).</summary>
    public double IntensityValue => Host.SessionRequested ? Host.Engine.LiveMaster : 0;
    public string SourceText => S.MasterSource switch
    {
        MasterSource.Timeline => "SOURCE: TIMELINE MASTER CURVE",
        MasterSource.ManualOverride => "SOURCE: MANUAL OVERRIDE (profile master, timeline events still run)",
        _ => "SOURCE: PROFILE MASTER",
    };
    public string LastEventText => S.LastTimelineEvent is { } e ? "LAST EVENT: " + e : "LAST EVENT: —";
    public string PrecedenceText => "Precedence: emergency stop › pause › manual override › timeline › profile baseline.";

    // ------------------------------------------------------------------ tracks

    public IReadOnlyList<TrackKindOption> TrackKinds { get; } =
    [
        new(TrackKind.MasterIntensity, "MASTER INTENSITY (curve)"),
        new(TrackKind.EffectStrength, "EFFECT STRENGTH (curve)"),
        new(TrackKind.Sandevistan, "SANDEVISTAN (events)"),
        new(TrackKind.Episode, "EPISODES (events)"),
        new(TrackKind.AudioCue, "AUDIO CUES (events)"),
        new(TrackKind.Recovery, "RECOVERY (events)"),
        new(TrackKind.EffectCue, "EFFECT CUES (events, one lane per effect)"),
    ];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NeedsEffect))] private TrackKindOption? _newTrackKind;
    [ObservableProperty] private TargetOption? _newTrackEffect;
    public bool NeedsEffect => NewTrackKind?.Kind is TrackKind.EffectStrength or TrackKind.EffectCue;
    public IReadOnlyList<TargetOption> EffectOptions { get; }

    [RelayCommand]
    private void AddTrack()
    {
        var kind = NewTrackKind?.Kind ?? TrackKind.MasterIntensity;
        var perEffect = kind is TrackKind.EffectStrength or TrackKind.EffectCue;
        var effect = perEffect ? NewTrackEffect?.Id ?? "" : "";
        if (perEffect && effect.Length == 0) { Status = "Choose the effect for this track."; return; }
        if (Timeline.Tracks.Any(t => t.Kind == kind && (!perEffect || t.EffectId == effect)))
        {
            Status = "That track already exists.";
            return;
        }
        if (Timeline.Tracks.Count >= IntensityTimeline.MaxTracks) { Status = $"A timeline can have at most {IntensityTimeline.MaxTracks} tracks."; return; }
        Edit(() => Timeline.GetOrAddTrack(kind, effect));
        Status = "Track added. Click inside it to add " + (kind is TrackKind.MasterIntensity or TrackKind.EffectStrength ? "keyframes." : "events.");
    }

    [RelayCommand]
    private void RemoveTrack()
    {
        if (_selTrack is null) { Status = "Select a track (click its name) first."; return; }
        var label = TrackLabel(_selTrack);
        if ((_selTrack.Keyframes.Count + _selTrack.Events.Count) > 0
            && !Dialogs.Confirm("Remove track", $"Remove '{label}' and its {_selTrack.Keyframes.Count + _selTrack.Events.Count} item(s)? You can undo this.", "REMOVE"))
            return;
        var t = _selTrack;
        Edit(() => Timeline.Tracks.Remove(t));
        _canvas?.SelectTrack(null);
        Status = $"Removed '{label}'.";
    }

    // ------------------------------------------------------------------ inspector

    public bool HasKey => _selKeys.Count > 0;
    public bool HasEvent => _selEvent is not null;
    public bool HasSelection => HasKey || HasEvent;
    public string SelectionText => _selKeys.Count > 1 ? $"{_selKeys.Count} KEYFRAMES" : _selKeys.Count == 1 ? "KEYFRAME" : _selEvent is not null ? "EVENT" : _selTrack is not null ? TrackLabel(_selTrack) : "NOTHING SELECTED";
    public IReadOnlyList<Interpolation> InterpolationModes { get; } = Enum.GetValues<Interpolation>();

    public double SelTime
    {
        get => _selKeys.Count > 0 ? _selKeys[0].Time : _selEvent?.Time ?? 0;
        set
        {
            if (_selTrack is null) return;
            var t = Math.Clamp(value, 0, Timeline.DurationSeconds);
            if (_selKeys.Count > 0)
            {
                var dt = t - _selKeys[0].Time;
                Edit(() => { foreach (var k in _selKeys) k.Time = Math.Clamp(k.Time + dt, 0, Timeline.DurationSeconds); _selTrack.Sort(); });
            }
            else if (_selEvent is not null) Edit(() => TimelineEditing.Move(Timeline, _selTrack, _selEvent, t));
        }
    }

    public double SelValue
    {
        get => _selKeys.Count > 0 ? _selKeys[0].Value : 0;
        set { if (_selKeys.Count > 0) Edit(() => { foreach (var k in _selKeys) k.Value = Math.Clamp(Math.Round(value, 1), 0, 100); }); }
    }

    public Interpolation SelInterpolation
    {
        get => _selKeys.Count > 0 ? _selKeys[0].Interpolation : Interpolation.Linear;
        set { if (_selKeys.Count > 0) Edit(() => { foreach (var k in _selKeys) k.Interpolation = value; }); }
    }

    public double SelDuration
    {
        get => _selEvent?.Duration ?? 0;
        set { if (_selEvent is not null) Edit(() => _selEvent.Duration = Math.Clamp(Math.Round(value, 1), 0, 600)); }
    }

    public bool HasTarget => _selEvent is not null && _selTrack?.Kind is TrackKind.Episode or TrackKind.AudioCue;
    public bool HasDuration => _selEvent is not null && _selTrack?.Kind is TrackKind.Sandevistan or TrackKind.Recovery or TrackKind.EffectCue;
    public bool IsCue => _selEvent is not null && _selTrack?.Kind == TrackKind.EffectCue;
    public string DurationHint => _selTrack?.Kind switch
    {
        TrackKind.Sandevistan => "Engaged time in seconds (0 = the Sandevistan card's duration).",
        TrackKind.EffectCue => "Effect duration (0 = the effect's own setting; clamped to its range).",
        _ => "Calm hold in seconds (0 = 4 s).",
    };
    public IReadOnlyList<TargetOption> TargetOptions => _selTrack?.Kind == TrackKind.AudioCue ? AudioCues : EpisodeTargets;
    /// <summary>Built-in episodes followed by the user's Episode Studio episodes.</summary>
    public IReadOnlyList<TargetOption> EpisodeTargets
        => Episodes.Concat(Host.Settings.CustomEpisodes.Select(e => new TargetOption(e.Id, e.Name + " (CUSTOM)"))).ToList();
    public double SelStrength { get => (_selEvent?.Strength ?? 1) * 100; set { if (_selEvent is not null) Edit(() => _selEvent.Strength = Math.Clamp(Math.Round(value) / 100, 0.1, 1.5)); } }
    public double SelCount { get => _selEvent?.Count ?? 1; set { if (_selEvent is not null) Edit(() => _selEvent.Count = (int)Math.Clamp(Math.Round(value), 1, 6)); } }
    public double SelChance { get => (_selEvent?.Chance ?? 1) * 100; set { if (_selEvent is not null) Edit(() => _selEvent.Chance = Math.Clamp(Math.Round(value) / 100, 0, 1)); } }
    public bool SelAllDisplays { get => _selEvent?.AllDisplays ?? false; set { if (_selEvent is not null) Edit(() => _selEvent.AllDisplays = value); } }
    public TargetOption? SelTarget
    {
        get => TargetOptions.FirstOrDefault(o => o.Id == _selEvent?.Target);
        set { if (_selEvent is not null && value is not null) Edit(() => _selEvent.Target = value.Id); }
    }

    public static IReadOnlyList<TargetOption> Episodes { get; } = EpisodeLibrary.All.Select(e => new TargetOption(e.Id, e.Name)).ToList();

    /// <summary>Cue ids the audio engine (Milestone 5) maps to sound families.</summary>
    public static IReadOnlyList<TargetOption> AudioCues { get; } =
    [
        new("sandevistan-activate", "SANDEVISTAN ACTIVATION"), new("glitch-burst", "DIGITAL GLITCH BURST"),
        new("neural-interference", "NEURAL INTERFERENCE"), new("cyberware-warning", "CYBERWARE WARNING"),
        new("temporal-desync", "TEMPORAL DESYNCHRONISATION"), new("signal-corruption", "SIGNAL CORRUPTION"),
        new("breakdown", "CYBERPSYCHOSIS BREAKDOWN"), new("optical-recovery", "OPTICAL RECOVERY"),
        new("electronic-pulse", "ELECTRONIC PULSE"),
    ];

    // ------------------------------------------------------------------ transport

    [RelayCommand] private void Play() { Host.TimelinePlay(); Status = Host.SessionRequested ? "Playing. Effects are running on screen." : ""; StartPolling(); }
    [RelayCommand] private void Pause() => Host.TimelinePause();
    [RelayCommand] private void Stop() { Host.TimelineStop(); Playhead = 0; }
    [RelayCommand] private void Restart() { Host.TimelineRestart(); StartPolling(); }

    // ------------------------------------------------------------------ editing commands

    [RelayCommand] private void Undo() => ((ITimelineEditorHost)this).Undo();
    [RelayCommand] private void Redo() => ((ITimelineEditorHost)this).Redo();
    [RelayCommand] private void Delete() => _canvas?.DeleteSelection();
    [RelayCommand] private void Copy() => _canvas?.Copy();
    [RelayCommand] private void Paste() => _canvas?.Paste();
    [RelayCommand] private void Duplicate() => _canvas?.DuplicateSelection();
    [RelayCommand] private void ZoomIn() => PixelsPerSecond = Math.Clamp(PixelsPerSecond * 1.25, 2, 400);
    [RelayCommand] private void ZoomOut() => PixelsPerSecond = Math.Clamp(PixelsPerSecond * 0.8, 2, 400);

    [RelayCommand]
    private void Fit()
    {
        var width = Math.Max(200, (_canvas?.ActualWidth ?? 900) - TimelineCanvas.HeaderWidth - 24);
        PixelsPerSecond = Math.Clamp(width / Timeline.DurationSeconds, 2, 400);
        ScrollSeconds = 0;
    }

    [RelayCommand]
    private void LoadExample()
    {
        if (Timeline.Tracks.Count > 0 && !Dialogs.Confirm("Load example", "Replace this profile's timeline with the example (100 → 70 → 100 %, Sandevistan at 15 s, 40 % at 20 s, episode at 25 s, 100 % at 30 s)? You can undo this.", "REPLACE"))
            return;
        Replace(IntensityTimeline.Example());
        Status = "Example loaded and enabled. Press PLAY to run it.";
    }

    [RelayCommand]
    private void Clear()
    {
        if (!Dialogs.Confirm("Clear timeline", "Remove every track? You can undo this.", "CLEAR")) return;
        Replace(new IntensityTimeline { DurationSeconds = Timeline.DurationSeconds, Loop = Timeline.Loop, Speed = Timeline.Speed });
    }

    private void Replace(IntensityTimeline tl)
    {
        PushUndo();
        Host.Settings.Experience.Timeline = tl.Sanitize();
        Published();
        OnPropertyChanged(nameof(Timeline));
        RefreshSettings();
        Fit();
    }

    // ------------------------------------------------------------------ ITimelineEditorHost

    void ITimelineEditorHost.EditStarting() => PushUndo();
    void ITimelineEditorHost.Edited() => Published();

    void ITimelineEditorHost.SelectionChanged(TimelineTrack? track, IReadOnlyList<Keyframe> keys, TimelineEvent? evt)
    {
        _selTrack = track;
        _selKeys = keys.ToList();
        _selEvent = evt;
        RefreshInspector();
    }

    void ITimelineEditorHost.Seek(double seconds)
    {
        Host.TimelineSeek(seconds);
        Playhead = seconds;
        OnPropertyChanged(nameof(PlayheadText));
    }

    void ITimelineEditorHost.Undo()
    {
        if (_undo.Count == 0) { Status = "Nothing to undo."; return; }
        _redo.Push(Timeline.Clone());
        Host.Settings.Experience.Timeline = _undo.Pop();
        AfterHistory("Undone.");
    }

    void ITimelineEditorHost.Redo()
    {
        if (_redo.Count == 0) { Status = "Nothing to redo."; return; }
        _undo.Push(Timeline.Clone());
        Host.Settings.Experience.Timeline = _redo.Pop();
        AfterHistory("Redone.");
    }

    string ITimelineEditorHost.DefaultTarget(TrackKind kind) => kind switch
    {
        TrackKind.Episode => EpisodeLibrary.TerminalPsychosis,
        TrackKind.AudioCue => "glitch-burst",
        _ => "",
    };

    public string TrackLabel(TimelineTrack t) => t.Kind switch
    {
        TrackKind.MasterIntensity => "MASTER INTENSITY",
        TrackKind.EffectStrength => (Host.Registry.Find(t.EffectId)?.Metadata.Name.ToUpperInvariant() ?? $"MISSING EFFECT '{t.EffectId}'") + " · STRENGTH",
        TrackKind.Sandevistan => "SANDEVISTAN",
        TrackKind.Episode => "EPISODES",
        TrackKind.AudioCue => "AUDIO CUES",
        TrackKind.Recovery => "RECOVERY",
        TrackKind.EffectCue => "▸ " + (Host.Registry.Find(t.EffectId)?.Metadata.Name.ToUpperInvariant() ?? $"MISSING EFFECT '{t.EffectId}'"),
        _ => t.Kind.ToString(),
    };

    void ITimelineEditorHost.Status(string message) => Status = message;
    void ITimelineEditorHost.Attach(TimelineCanvas canvas)
    {
        _canvas = canvas;
        // Fit the whole timeline once the editor knows its width; keep the scrollbar in step with resizes.
        canvas.Loaded += (_, _) => Fit();
        canvas.SizeChanged += (_, _) => { OnPropertyChanged(nameof(VisibleSeconds)); OnPropertyChanged(nameof(ScrollMaximum)); };
    }

    // ------------------------------------------------------------------ plumbing

    private void PushUndo()
    {
        _undo.Push(Timeline.Clone());
        if (_undo.Count > UndoLimit)
        {
            var keep = _undo.Take(UndoLimit).Reverse().ToList();
            _undo.Clear();
            foreach (var k in keep) _undo.Push(k);
        }
        _redo.Clear();
    }

    private void AfterHistory(string message)
    {
        Published();
        OnPropertyChanged(nameof(Timeline));
        RefreshSettings();
        Status = message;
    }

    /// <summary>Applies a settings/inspector edit as one undo step and publishes it.</summary>
    private void Edit(Action change, [System.Runtime.CompilerServices.CallerMemberName] string? prop = null)
    {
        PushUndo();
        change();
        Published();
        if (prop is not null) OnPropertyChanged(prop);
        RefreshInspector();
    }

    private void Published()
    {
        Host.OnExperienceChanged();
        Revision++;
    }

    private void RefreshSettings()
    {
        foreach (var p in new[] { nameof(Enabled), nameof(Loop), nameof(Speed), nameof(Duration), nameof(DurationText), nameof(MapStrength), nameof(MapFrequency),
                                  nameof(MapCoverage), nameof(MapMaxSimultaneous), nameof(MapEpisodeSeverity), nameof(MapEpisodeProbability) })
            OnPropertyChanged(p);
    }

    private void RefreshInspector()
    {
        foreach (var p in new[] { nameof(HasKey), nameof(HasEvent), nameof(HasSelection), nameof(SelectionText), nameof(SelTime), nameof(SelValue), nameof(SelInterpolation),
                                  nameof(SelDuration), nameof(HasTarget), nameof(HasDuration), nameof(DurationHint), nameof(TargetOptions), nameof(SelTarget),
                                  nameof(IsCue), nameof(SelStrength), nameof(SelCount), nameof(SelChance), nameof(SelAllDisplays) })
            OnPropertyChanged(p);
    }

    private void StartPolling() { if (!_playheadTimer.IsEnabled) _playheadTimer.Start(); }

    private void PollPlayhead()
    {
        var p = Math.Round(Host.Engine.LivePlayhead, 3);
        if (Math.Abs(p - Playhead) > 1e-3) Playhead = p;
        OnPropertyChanged(nameof(PlayheadText));
        OnPropertyChanged(nameof(IntensityText));
        OnPropertyChanged(nameof(IntensityValue));
    }

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        _undo.Clear();
        _redo.Clear();
        Revision++;
        StartPolling();
    }

    public override void OnNavigatedFrom() => _playheadTimer.Stop();

    public override void OnSettingsReplaced()
    {
        // Another profile was loaded: its timeline is a different model, so the history no longer applies.
        _undo.Clear();
        _redo.Clear();
        base.OnSettingsReplaced();
        Revision++;
    }

    public override void Refresh()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(LastEventText));
    }
}
