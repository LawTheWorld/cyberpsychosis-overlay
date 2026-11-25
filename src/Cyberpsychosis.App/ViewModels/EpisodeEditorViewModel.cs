using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Cyberpsychosis.App.Controls;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Episodes;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Core.Timeline;
using Cyberpsychosis.Effects.Episodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Cyberpsychosis.App.ViewModels;

public sealed partial class EpisodeItem(CustomEpisode model) : ObservableObject
{
    public CustomEpisode Model { get; } = model;
    public string Name => Model.Name;
    public string Summary => $"{Model.Length:0.#} S · TIER {Model.Complexity} · {Model.Timeline.Tracks.Sum(t => t.Events.Count + t.Keyframes.Count)} ITEMS{(Model.Scheduled ? "" : " · MANUAL")}";
    public void Changed() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Summary)); }
}

/// <summary>
/// Episode Studio (M7). Edits <see cref="Core.Model.AppSettings.CustomEpisodes"/> in place on the UI thread; every edit
/// republishes the engine config (the scheduler swaps its library; a running episode keeps its own plan) and
/// debounce-saves. Binding map: list ↔ Episodes/Selected; New/Duplicate/Delete/Import/Export/From built-in →
/// library; canvas ↔ ITimelineEditorHost over the selected episode's timeline; inspector → selected keyframes or
/// event (effect-cue fields included); properties → episode metadata; PREVIEW → host.PreviewEpisode (starts
/// effects when they are off — an explicit action), LOOP PREVIEW re-triggers after each run's recovery.
/// </summary>
public sealed partial class EpisodeEditorViewModel : PageViewModel, ITimelineEditorHost
{
    private const int UndoLimit = 100;
    private readonly Stack<CustomEpisode> _undo = new();
    private readonly Stack<CustomEpisode> _redo = new();
    private readonly DispatcherTimer _loopTimer;
    private TimelineCanvas? _canvas;
    private TimelineTrack? _selTrack;
    private List<Keyframe> _selKeys = new();
    private TimelineEvent? _selEvent;
    private DateTime _previewStarted;

    public EpisodeEditorViewModel(ApplicationHost host) : base(host)
    {
        EffectOptions = host.Registry.All.Where(d => d.Metadata.Id != "sandevistan")
            .Select(d => new TargetOption(d.Metadata.Id, $"{d.Metadata.Code} {d.Metadata.Name}")).OrderBy(o => o.Label).ToList();
        BuiltIns = EpisodeLibrary.All.Select(e => new TargetOption(e.Id, e.Name)).ToList();
        _newTrackKind = TrackKinds[0];
        _newTrackEffect = EffectOptions.FirstOrDefault(o => o.Id == "data-tearing") ?? EffectOptions.FirstOrDefault();
        _templateBuiltIn = BuiltIns.FirstOrDefault();
        _loopTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => LoopTick(), System.Windows.Application.Current.Dispatcher);
        Reload();
    }

    public override string Title => "EPISODE STUDIO";
    public override string Subtitle => "Author audiovisual episodes: effect cues, master intensity keyframes, per-effect automation, Sandevistan triggers, audio cues and recovery holds. Shared by every profile.";

    // ------------------------------------------------------------------ library

    public ObservableCollection<EpisodeItem> Episodes { get; } = new();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasEpisode), nameof(Timeline))] private EpisodeItem? _selected;
    public bool HasEpisode => Selected is not null;
    public IntensityTimeline? Timeline => Selected?.Model.Timeline;
    public IReadOnlyList<TargetOption> BuiltIns { get; }
    [ObservableProperty] private TargetOption? _templateBuiltIn;
    [ObservableProperty] private int _revision;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private double _pixelsPerSecond = 60;
    [ObservableProperty] private double _scrollSeconds;
    public IReadOnlyList<double> SnapOptions { get; } = [0, 0.05, 0.1, 0.25, 0.5, 1];
    [ObservableProperty] private double _snapSeconds = 0.1;
    public double VisibleSeconds => Math.Max(1, ((_canvas?.ActualWidth ?? 900) - TimelineCanvas.HeaderWidth) / PixelsPerSecond);
    public double ScrollMaximum => Math.Max(0, (Timeline?.DurationSeconds ?? 0) - VisibleSeconds + 1);
    partial void OnPixelsPerSecondChanged(double value) { OnPropertyChanged(nameof(VisibleSeconds)); OnPropertyChanged(nameof(ScrollMaximum)); }

    private List<CustomEpisode> Library => Host.Settings.CustomEpisodes;

    partial void OnSelectedChanged(EpisodeItem? value)
    {
        _undo.Clear();
        _redo.Clear();
        _canvas?.SelectTrack(null);
        _selTrack = null; _selKeys = new(); _selEvent = null;
        LoopPreview = false;
        RefreshAll();
        Fit();
    }

    private void Reload(string? selectId = null)
    {
        Episodes.Clear();
        foreach (var e in Library) Episodes.Add(new EpisodeItem(e));
        Selected = Episodes.FirstOrDefault(i => i.Model.Id == selectId) ?? Episodes.FirstOrDefault();
    }

    [RelayCommand]
    private void New()
    {
        if (!CanAdd()) return;
        var e = CustomEpisode.Starter(UniqueName("NEW EPISODE"));
        Library.Add(e);
        Saved($"Created '{e.Name}' from the starter template (100 → 70 → 100 → 40 → 100 %). Edit it, then PREVIEW.");
        Reload(e.Id);
    }

    [RelayCommand]
    private void NewBlank()
    {
        if (!CanAdd()) return;
        var e = new CustomEpisode { Name = UniqueName("BLANK EPISODE") }.Sanitize();
        e.Timeline.GetOrAddTrack(TrackKind.MasterIntensity);
        Library.Add(e);
        Saved($"Created '{e.Name}'. Add tracks with + ADD TRACK.");
        Reload(e.Id);
    }

    [RelayCommand]
    private void FromBuiltIn()
    {
        if (!CanAdd() || TemplateBuiltIn is null) return;
        var def = EpisodeLibrary.Find(TemplateBuiltIn.Id);
        if (def is null) return;
        var e = FromDefinition(def, UniqueName(def.Name + " (EDIT)"));
        Library.Add(e);
        Saved($"Copied built-in '{def.Name}' into an editable episode. The built-in stays unchanged.");
        Reload(e.Id);
    }

    [RelayCommand]
    private void Duplicate()
    {
        if (Selected is null || !CanAdd()) return;
        var c = Selected.Model.Clone();
        c.Id = CustomEpisode.IdPrefix + Guid.NewGuid().ToString("N")[..8];
        c.Name = UniqueName(Selected.Model.Name + " COPY");
        Library.Add(c.Sanitize());
        Saved($"Duplicated as '{c.Name}'.");
        Reload(c.Id);
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;
        var refs = ReferencesIn(Selected.Model.Id);
        var msg = $"Delete '{Selected.Name}'? This cannot be undone." + (refs > 0 ? $" The active profile's timeline refers to it {refs} time(s); those events will be skipped." : "");
        if (!Dialogs.Confirm("Delete episode", msg, "DELETE", danger: true)) return;
        Library.Remove(Selected.Model);
        Saved("Episode deleted.");
        Reload();
    }

    [RelayCommand]
    private void Export()
    {
        if (Selected is null) return;
        var dlg = new SaveFileDialog { FileName = Sanitize(Selected.Name) + ".cyberepisode.json", Filter = "CYBERPSYCHOSIS episode (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(Selected.Model, JsonDefaults.Options));
            Status = $"Exported to {dlg.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = "Export failed: " + ex.Message; }
    }

    [RelayCommand]
    private void Import()
    {
        if (!CanAdd()) return;
        var dlg = new OpenFileDialog { Filter = "CYBERPSYCHOSIS episode (*.json)|*.json|All files (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > 2_000_000) { Status = "Import failed: the file is larger than 2 MB."; return; }
            var e = JsonSerializer.Deserialize<CustomEpisode>(File.ReadAllText(dlg.FileName), JsonDefaults.Options)
                    ?? throw new JsonException("Empty document.");
            e.Sanitize();
            if (Library.Any(x => x.Id == e.Id)) e.Id = CustomEpisode.IdPrefix + Guid.NewGuid().ToString("N")[..8];
            e.Name = UniqueName(e.Name);
            Library.Add(e);
            var missing = e.Timeline.Tracks.Where(t => t.IsPerEffect && Host.Registry.Find(t.EffectId) is null).Select(t => t.EffectId).Distinct().ToList();
            Saved($"Imported '{e.Name}'." + (missing.Count > 0 ? $" Unknown effects (skipped when it runs): {string.Join(", ", missing)}." : ""));
            Reload(e.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Status = "Import failed: " + ex.Message;
        }
    }

    private bool CanAdd()
    {
        if (Library.Count < CustomEpisode.MaxEpisodes) return true;
        Status = $"The library holds at most {CustomEpisode.MaxEpisodes} episodes. Delete one first.";
        return false;
    }

    private string UniqueName(string name)
    {
        name = name.Trim().ToUpperInvariant();
        if (name.Length > 36) name = name[..36];
        var n = name;
        for (var i = 2; Library.Any(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); i++) n = $"{name} {i}";
        return n;
    }

    private int ReferencesIn(string id)
        => Host.Settings.Experience.Timeline.Tracks.Where(t => t.Kind == TrackKind.Episode).Sum(t => t.Events.Count(e => e.Target == id));

    private static string Sanitize(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')).Trim('-');

    /// <summary>Editable copy of a built-in episode: cues → effect lanes, its strength curve → master keyframes.</summary>
    internal static CustomEpisode FromDefinition(EpisodeDefinition def, string name)
    {
        var e = new CustomEpisode
        {
            Name = name, Complexity = def.Complexity, MinInstability = def.MinInstability, Weight = Math.Max(0.1, def.Weight),
            RecoverySeconds = def.RecoverySeconds, Timeline = new IntensityTimeline { DurationSeconds = Math.Max(1, Math.Ceiling(def.Length * 10) / 10) },
        };
        var master = e.Timeline.GetOrAddTrack(TrackKind.MasterIntensity);
        for (var i = 0; i <= 4; i++)
            master.Keyframes.Add(new Keyframe { Time = def.Length * i / 4, Value = Math.Round(EpisodeDefinition.Sample(def.Curve, i / 4.0) * 100), Interpolation = Interpolation.Smooth });
        foreach (var c in def.Cues)
        {
            var lane = c.EffectIds[0];
            if (e.Timeline.Tracks.Count >= IntensityTimeline.MaxTracks && e.Timeline.Tracks.All(t => t.EffectId != lane)) continue;
            e.Timeline.GetOrAddTrack(TrackKind.EffectCue, lane).Events.Add(new TimelineEvent
            {
                Time = c.At, Duration = c.Duration, Strength = c.Strength, Count = c.Count, Chance = c.Chance, Jitter = c.Jitter,
                AllDisplays = c.Target == CueTarget.AllDisplays, Target = c.EffectIds.Count > 1 ? string.Join('|', c.EffectIds) : "",
            });
        }
        return e.Sanitize();
    }

    // ------------------------------------------------------------------ episode properties

    private CustomEpisode? M => Selected?.Model;
    public string EpName { get => M?.Name ?? ""; set { if (M is not null && !string.IsNullOrWhiteSpace(value)) EditMeta(() => M.Name = value.Trim().ToUpperInvariant()[..Math.Min(40, value.Trim().Length)]); } }
    public double EpLength
    {
        get => M?.Length ?? 0;
        set { if (M is not null) EditMeta(() => TimelineEditing.SetDuration(M.Timeline, Math.Clamp(Math.Round(value * 2) / 2, 1, CustomEpisode.MaxLength))); OnPropertyChanged(nameof(ScrollMaximum)); }
    }
    public double EpRecovery { get => M?.RecoverySeconds ?? 0; set { if (M is not null) EditMeta(() => M.RecoverySeconds = Math.Clamp(Math.Round(value, 1), 2, 60)); } }
    public double EpComplexity { get => M?.Complexity ?? 1; set { if (M is not null) EditMeta(() => M.Complexity = (int)Math.Clamp(Math.Round(value), 1, 4)); } }
    public double EpMinInstability { get => M?.MinInstability ?? 0; set { if (M is not null) EditMeta(() => M.MinInstability = Math.Clamp(Math.Round(value), 0, 100)); } }
    public double EpWeight { get => (M?.Weight ?? 1) * 100; set { if (M is not null) EditMeta(() => M.Weight = Math.Clamp(Math.Round(value) / 100, 0.1, 3)); } }
    public bool EpScheduled { get => M?.Scheduled ?? false; set { if (M is not null) EditMeta(() => M.Scheduled = value); } }

    private void EditMeta(Action change, [System.Runtime.CompilerServices.CallerMemberName] string? prop = null)
    {
        PushUndo();
        change();
        Published();
        if (prop is not null) OnPropertyChanged(prop);
    }

    // ------------------------------------------------------------------ tracks

    public IReadOnlyList<TrackKindOption> TrackKinds { get; } =
    [
        new(TrackKind.EffectCue, "EFFECT CUE LANE (events)"),
        new(TrackKind.MasterIntensity, "MASTER INTENSITY (keyframes)"),
        new(TrackKind.EffectStrength, "EFFECT AUTOMATION (keyframes)"),
        new(TrackKind.Sandevistan, "SANDEVISTAN TRIGGERS"),
        new(TrackKind.AudioCue, "AUDIO CUES"),
        new(TrackKind.Recovery, "RECOVERY HOLDS"),
    ];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NeedsEffect))] private TrackKindOption? _newTrackKind;
    [ObservableProperty] private TargetOption? _newTrackEffect;
    public bool NeedsEffect => NewTrackKind?.Kind is TrackKind.EffectStrength or TrackKind.EffectCue;
    public IReadOnlyList<TargetOption> EffectOptions { get; }

    [RelayCommand]
    private void AddTrack()
    {
        if (Timeline is null) { Status = "Create or select an episode first."; return; }
        var kind = NewTrackKind?.Kind ?? TrackKind.EffectCue;
        var perEffect = kind is TrackKind.EffectStrength or TrackKind.EffectCue;
        var effect = perEffect ? NewTrackEffect?.Id ?? "" : "";
        if (perEffect && effect.Length == 0) { Status = "Choose the effect for this lane."; return; }
        if (Timeline.Tracks.Any(t => t.Kind == kind && (!perEffect || t.EffectId == effect))) { Status = "That lane already exists."; return; }
        if (Timeline.Tracks.Count >= IntensityTimeline.MaxTracks) { Status = $"An episode can have at most {IntensityTimeline.MaxTracks} lanes."; return; }
        Edit(() => Timeline.GetOrAddTrack(kind, effect));
        Status = "Lane added. Click inside it to add " + (kind is TrackKind.MasterIntensity or TrackKind.EffectStrength ? "keyframes." : "events.");
    }

    [RelayCommand]
    private void RemoveTrack()
    {
        if (Timeline is null || _selTrack is null) { Status = "Select a lane (click its name) first."; return; }
        var t = _selTrack;
        Edit(() => Timeline.Tracks.Remove(t));
        _canvas?.SelectTrack(null);
        Status = $"Removed '{TrackLabel(t)}'. Undo with Ctrl+Z.";
    }

    // ------------------------------------------------------------------ inspector

    public bool HasKey => _selKeys.Count > 0;
    public bool HasEvent => _selEvent is not null;
    public bool HasSelection => HasKey || HasEvent;
    public bool IsCue => _selEvent is not null && _selTrack?.Kind == TrackKind.EffectCue;
    public bool HasDuration => _selEvent is not null && _selTrack?.Kind is TrackKind.Sandevistan or TrackKind.Recovery or TrackKind.EffectCue;
    public bool HasAudioTarget => _selEvent is not null && _selTrack?.Kind == TrackKind.AudioCue;
    public string SelectionText => _selKeys.Count > 1 ? $"{_selKeys.Count} KEYFRAMES" : _selKeys.Count == 1 ? "KEYFRAME" : _selEvent is not null ? (_selTrack is { } t ? TrackLabel(t) : "EVENT") : _selTrack is not null ? TrackLabel(_selTrack) : "NOTHING SELECTED";
    public string DurationHint => _selTrack?.Kind switch
    {
        TrackKind.Sandevistan => "Engaged time (0 = the Sandevistan card's duration).",
        TrackKind.Recovery => "Calm hold: stabilises everything; cues inside the hold are skipped.",
        _ => "Effect duration (0 = the effect's own duration setting; clamped to its range).",
    };
    public IReadOnlyList<Interpolation> InterpolationModes { get; } = Enum.GetValues<Interpolation>();

    public double SelTime
    {
        get => _selKeys.Count > 0 ? _selKeys[0].Time : _selEvent?.Time ?? 0;
        set
        {
            if (_selTrack is null || Timeline is null) return;
            var t = Math.Clamp(value, 0, Timeline.DurationSeconds);
            if (_selKeys.Count > 0)
            {
                var dt = t - _selKeys[0].Time;
                Edit(() => { foreach (var k in _selKeys) k.Time = Math.Clamp(k.Time + dt, 0, Timeline.DurationSeconds); _selTrack.Sort(); });
            }
            else if (_selEvent is not null) Edit(() => TimelineEditing.Move(Timeline, _selTrack, _selEvent, t));
        }
    }
    public double SelValue { get => _selKeys.Count > 0 ? _selKeys[0].Value : 0; set { if (_selKeys.Count > 0) Edit(() => { foreach (var k in _selKeys) k.Value = Math.Clamp(Math.Round(value, 1), 0, 100); }); } }
    public Interpolation SelInterpolation { get => _selKeys.Count > 0 ? _selKeys[0].Interpolation : Interpolation.Linear; set { if (_selKeys.Count > 0) Edit(() => { foreach (var k in _selKeys) k.Interpolation = value; }); } }
    public double SelDuration { get => _selEvent?.Duration ?? 0; set { if (_selEvent is not null) Edit(() => _selEvent.Duration = Math.Clamp(Math.Round(value, 2), 0, 60)); } }
    public double SelStrength { get => (_selEvent?.Strength ?? 1) * 100; set { if (_selEvent is not null) Edit(() => _selEvent.Strength = Math.Clamp(Math.Round(value) / 100, 0.1, 1.5)); } }
    public double SelCount { get => _selEvent?.Count ?? 1; set { if (_selEvent is not null) Edit(() => _selEvent.Count = (int)Math.Clamp(Math.Round(value), 1, 6)); } }
    public double SelChance { get => (_selEvent?.Chance ?? 1) * 100; set { if (_selEvent is not null) Edit(() => _selEvent.Chance = Math.Clamp(Math.Round(value) / 100, 0, 1)); } }
    public double SelJitter { get => _selEvent?.Jitter ?? 0; set { if (_selEvent is not null) Edit(() => _selEvent.Jitter = Math.Clamp(Math.Round(value, 2), 0, 2)); } }
    public bool SelAllDisplays { get => _selEvent?.AllDisplays ?? false; set { if (_selEvent is not null) Edit(() => _selEvent.AllDisplays = value); } }
    /// <summary>Alternative effect for a cue: one is picked at random each run (randomised variation).</summary>
    public TargetOption? SelAlternative
    {
        get
        {
            if (_selEvent is null) return null;
            var parts = _selEvent.Target.Split('|', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 ? EffectOptions.FirstOrDefault(o => o.Id == parts[1]) : null;
        }
        set
        {
            if (_selEvent is null || _selTrack is null) return;
            Edit(() => _selEvent.Target = value is null || value.Id == _selTrack.EffectId ? "" : _selTrack.EffectId + "|" + value.Id);
        }
    }
    [RelayCommand] private void ClearAlternative() { if (_selEvent is not null) Edit(() => _selEvent.Target = ""); }
    public IReadOnlyList<TargetOption> AudioCues => TimelineViewModel.AudioCues;
    public TargetOption? SelAudio
    {
        get => AudioCues.FirstOrDefault(o => o.Id == _selEvent?.Target);
        set { if (_selEvent is not null && value is not null) Edit(() => _selEvent.Target = value.Id); }
    }

    // ------------------------------------------------------------------ preview

    [ObservableProperty] private bool _loopPreview;
    public string PreviewStateText => Host.Engine.Stats.ActiveEpisode is { } a
        ? $"RUNNING: {a}" : Host.Engine.Stats.Recovering ? "RECOVERING" : Host.SessionRequested ? "READY" : "EFFECTS OFF — PREVIEW STARTS THEM";

    [RelayCommand]
    private void Preview()
    {
        if (Selected is null) return;
        _previewStarted = DateTime.UtcNow;
        Host.PreviewEpisode(Selected.Model.Id);
        Status = $"Previewing '{Selected.Name}' on screen. Emergency stop: {Host.ActiveHotkey?.ToString() ?? "tray menu"}.";
        if (!_loopTimer.IsEnabled) _loopTimer.Start();
    }

    [RelayCommand]
    private void StopPreview()
    {
        LoopPreview = false;
        Host.StabilizeNow();
        Status = "Preview stopped (screen stabilised). Effects keep running; use STOP EFFECTS to end the session.";
    }

    partial void OnLoopPreviewChanged(bool value) { if (value && !_loopTimer.IsEnabled) _loopTimer.Start(); }

    private void LoopTick()
    {
        OnPropertyChanged(nameof(PreviewStateText));
        if (!LoopPreview || Selected is null || !Host.SessionRequested || Host.IsPaused) return;
        var s = Host.Engine.Stats;
        // Re-trigger only once the previous run and its recovery are over (never stacks or duplicates).
        if (s.ActiveEpisode is null && !s.Recovering && (DateTime.UtcNow - _previewStarted).TotalSeconds > 1.0)
        {
            _previewStarted = DateTime.UtcNow;
            Host.PreviewEpisode(Selected.Model.Id);
        }
    }

    // ------------------------------------------------------------------ editing commands

    [RelayCommand] private void Undo() => ((ITimelineEditorHost)this).Undo();
    [RelayCommand] private void Redo() => ((ITimelineEditorHost)this).Redo();
    [RelayCommand] private void DeleteSelection() => _canvas?.DeleteSelection();
    [RelayCommand] private void Copy() => _canvas?.Copy();
    [RelayCommand] private void Paste() => _canvas?.Paste();
    [RelayCommand] private void DuplicateSection() => _canvas?.DuplicateSelection();
    [RelayCommand] private void ZoomIn() => PixelsPerSecond = Math.Clamp(PixelsPerSecond * 1.25, 4, 600);
    [RelayCommand] private void ZoomOut() => PixelsPerSecond = Math.Clamp(PixelsPerSecond * 0.8, 4, 600);

    [RelayCommand]
    private void Fit()
    {
        if (Timeline is null) return;
        var width = Math.Max(200, (_canvas?.ActualWidth ?? 900) - TimelineCanvas.HeaderWidth - 24);
        PixelsPerSecond = Math.Clamp(width / Timeline.DurationSeconds, 4, 600);
        ScrollSeconds = 0;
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

    void ITimelineEditorHost.Seek(double seconds) { /* episodes preview as a whole; the ruler only positions paste */ }

    void ITimelineEditorHost.Undo()
    {
        if (M is null || _undo.Count == 0) { Status = "Nothing to undo."; return; }
        _redo.Push(M.Clone());
        Restore(_undo.Pop());
        Status = "Undone.";
    }

    void ITimelineEditorHost.Redo()
    {
        if (M is null || _redo.Count == 0) { Status = "Nothing to redo."; return; }
        _undo.Push(M.Clone());
        Restore(_redo.Pop());
        Status = "Redone.";
    }

    string ITimelineEditorHost.DefaultTarget(TrackKind kind) => kind == TrackKind.AudioCue ? "glitch-burst" : "";

    public string TrackLabel(TimelineTrack t) => t.Kind switch
    {
        TrackKind.MasterIntensity => "MASTER INTENSITY",
        TrackKind.EffectStrength => (Host.Registry.Find(t.EffectId)?.Metadata.Name.ToUpperInvariant() ?? $"MISSING '{t.EffectId}'") + " · AUTO",
        TrackKind.EffectCue => "▸ " + (Host.Registry.Find(t.EffectId)?.Metadata.Name.ToUpperInvariant() ?? $"MISSING '{t.EffectId}'"),
        TrackKind.Sandevistan => "SANDEVISTAN",
        TrackKind.AudioCue => "AUDIO CUES",
        TrackKind.Recovery => "RECOVERY",
        _ => t.Kind.ToString().ToUpperInvariant(),
    };

    void ITimelineEditorHost.Status(string message) => Status = message;

    void ITimelineEditorHost.Attach(TimelineCanvas canvas)
    {
        _canvas = canvas;
        canvas.Loaded += (_, _) => Fit();
        canvas.SizeChanged += (_, _) => { OnPropertyChanged(nameof(VisibleSeconds)); OnPropertyChanged(nameof(ScrollMaximum)); };
    }

    // ------------------------------------------------------------------ plumbing

    private void PushUndo()
    {
        if (M is null) return;
        _undo.Push(M.Clone());
        if (_undo.Count > UndoLimit)
        {
            var keep = _undo.Take(UndoLimit).Reverse().ToList();
            _undo.Clear();
            foreach (var k in keep) _undo.Push(k);
        }
        _redo.Clear();
    }

    /// <summary>Copies a snapshot back into the live model object (the list keeps its reference).</summary>
    private void Restore(CustomEpisode snap)
    {
        if (M is null) return;
        M.Name = snap.Name; M.Complexity = snap.Complexity; M.MinInstability = snap.MinInstability; M.Weight = snap.Weight;
        M.Scheduled = snap.Scheduled; M.RecoverySeconds = snap.RecoverySeconds; M.Timeline = snap.Timeline;
        _canvas?.SelectTrack(null);
        Published();
        RefreshAll();
    }

    private void Edit(Action change)
    {
        PushUndo();
        change();
        Published();
        RefreshInspector();
    }

    private void Published()
    {
        // No full Sanitize here: it would replace the lists the canvas is editing mid-drag. The compiler sanitises a
        // clone for the engine, and the settings store sanitises on load; only the length cap matters live.
        if (M is not null) M.Timeline.DurationSeconds = Math.Min(M.Timeline.DurationSeconds, CustomEpisode.MaxLength);
        Host.OnEpisodesChanged();
        Selected?.Changed();
        Revision++;
    }

    private void Saved(string message)
    {
        Host.OnEpisodesChanged();
        Status = message;
    }

    private void RefreshAll()
    {
        OnPropertyChanged(nameof(Timeline));
        foreach (var p in new[] { nameof(EpName), nameof(EpLength), nameof(EpRecovery), nameof(EpComplexity), nameof(EpMinInstability), nameof(EpWeight), nameof(EpScheduled), nameof(ScrollMaximum) })
            OnPropertyChanged(p);
        RefreshInspector();
        Revision++;
    }

    private void RefreshInspector()
    {
        foreach (var p in new[] { nameof(HasKey), nameof(HasEvent), nameof(HasSelection), nameof(IsCue), nameof(HasDuration), nameof(HasAudioTarget), nameof(SelectionText),
                                  nameof(DurationHint), nameof(SelTime), nameof(SelValue), nameof(SelInterpolation), nameof(SelDuration), nameof(SelStrength), nameof(SelCount),
                                  nameof(SelChance), nameof(SelJitter), nameof(SelAllDisplays), nameof(SelAlternative), nameof(SelAudio) })
            OnPropertyChanged(p);
    }

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        if (!ReferenceEquals(Selected?.Model, Library.FirstOrDefault(e => e.Id == Selected?.Model.Id))) Reload(Selected?.Model.Id);
        Revision++;
        _loopTimer.Start();
    }

    public override void OnNavigatedFrom()
    {
        LoopPreview = false;
        _loopTimer.Stop();
    }

    public override void OnSettingsReplaced()
    {
        base.OnSettingsReplaced();
        Reload(Selected?.Model.Id);
        RefreshProfileEpisodes();
    }

    public override void Refresh() => OnPropertyChanged(nameof(PreviewStateText));
}
