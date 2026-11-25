using System.Collections.ObjectModel;
using System.IO;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Audio;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Cyberpsychosis.App.ViewModels;

public sealed record ClipOption(string Id, string Label);
public sealed record SoundPackOption(string Id, string Label);

/// <summary>Volume row for a mixer category, with a preview of its representative cue.</summary>
public sealed partial class CategoryRow(AudioViewModel owner, AudioCategory category, string label, string previewCue, string description) : ObservableObject
{
    public AudioCategory Category { get; } = category;
    public string Label { get; } = label;
    public string Description { get; } = description;
    public double Volume
    {
        get => owner.S.CategoryVolumes.TryGetValue(Category.ToString(), out var v) ? v * 100 : 100;
        set { owner.S.CategoryVolumes[Category.ToString()] = Math.Clamp(Math.Round(value) / 100, 0, 1.5); owner.Changed(); OnPropertyChanged(); }
    }
    public string PreviewLabel => owner.LabelFor("category/" + Category);
    public void RefreshPreview() => OnPropertyChanged(nameof(PreviewLabel));
    [RelayCommand] private void Preview() => owner.Host.Audio.PreviewCue(owner.Host.Audio.Cues.Resolve(previewCue), "category/" + Category);
    public void RefreshVolume() => OnPropertyChanged(nameof(Volume));
}

/// <summary>One cue family: recipe, source (generated or an imported clip) and preview.</summary>
public sealed partial class CueRow(AudioViewModel owner, SoundFamily family) : ObservableObject
{
    public string Id => family.Id;
    public string Name => family.Name.ToUpperInvariant();
    public string Recipe => family.Recipe;
    public string Info => $"{family.Category.ToString().ToUpperInvariant()} · {family.Variations.Count} VARIATIONS{(family.Loop ? " · LOOP" : "")}"
        + (AudioCueMap.IsLibraryCue(family.Id) && !AudioCueMap.LibraryTriggered.Contains(family.Id) ? " · PREVIEW ONLY — NO TRIGGER YET" : "");
    public IReadOnlyList<ClipOption> Sources => owner.Sources;
    public ClipOption? Source
    {
        get => owner.Sources.FirstOrDefault(s => s.Id == (owner.S.CueAssignments.TryGetValue(Id, out var c) ? c : "")) ?? owner.Sources[0];
        set
        {
            if (value is null) return;
            if (value.Id.Length == 0) owner.S.CueAssignments.Remove(Id); else owner.S.CueAssignments[Id] = value.Id;
            owner.Changed();
            OnPropertyChanged();
        }
    }
    public string PreviewLabel => owner.LabelFor("cue/" + Id);
    public void RefreshPreview() => OnPropertyChanged(nameof(PreviewLabel));
    [RelayCommand] private void Preview() => owner.Host.Audio.PreviewCue(Id, "cue/" + Id);
    public void RefreshSources() { OnPropertyChanged(nameof(Sources)); OnPropertyChanged(nameof(Source)); }
}

/// <summary>Per-effect volume (0 silences that effect's sound).</summary>
public sealed partial class EffectVolumeRow(AudioViewModel owner, string effectId, string name) : ObservableObject
{
    private EffectSoundReview Review => owner.S.SoundReviews.GetValueOrDefault(effectId) ?? new();
    private string DefaultPath => owner.Host.Audio.Library.DefaultPath(effectId);
    private string? _checkedPath;
    private bool _matchesDefault;
    private bool UsesDefault
    {
        get
        {
            if (DefaultPath.Length == 0 || Review.ClipId.Length > 0) return false;
            var path = Review.CandidatePath;
            if (string.IsNullOrEmpty(path)) return true;
            if (_checkedPath != path)
            {
                _checkedPath = path;
                try { _matchesDefault = owner.Host.Audio.Library.IsApprovedRecording(effectId, path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _matchesDefault = false; }
            }
            return _matchesDefault;
        }
    }
    public bool SupportsReview => owner.Host.Registry.Find(effectId)?.Metadata.SupportsSoundReview == true;
    public string Candidate => UsesDefault ? "Approved pack recording" : Path.GetFileName(Review.CandidatePath);
    public SoundReviewStatus Approval => UsesDefault && Review.Status != SoundReviewStatus.Disabled ? SoundReviewStatus.Approved : Review.Status;
    public bool HasCandidate => UsesDefault || !string.IsNullOrEmpty(Review.CandidatePath);
    public bool NeedsApproval => HasCandidate && !UsesDefault && Review.ClipId.Length == 0;
    public bool SoundEnabled
    {
        get => Review.Status != SoundReviewStatus.Disabled;
        set
        {
            if (value == SoundEnabled) return;
            owner.Host.Audio.StopAudioPreview();
            var enabledStatus = UsesDefault || Review.ClipId.Length > 0 ? SoundReviewStatus.Approved : SoundReviewStatus.Review;
            Save(Review with { Status = value ? enabledStatus : SoundReviewStatus.Disabled });
        }
    }
    public SoundMoment[] Moments { get; } = Enum.GetValues<SoundMoment>();
    public SoundMoment Moment { get => Review.Moment; set { if (value != Review.Moment) Save(Review with { Moment = value }); } }
    public double Chance { get => Review.Frequency * 100; set { if (Math.Abs(value - Chance) > 0.01) Save(Review with { Frequency = Math.Clamp(value / 100, 0, 1) }); } }
    public string PreviewLabel => owner.LabelFor("candidate/" + effectId);
    public void RefreshPreview() => OnPropertyChanged(nameof(PreviewLabel));

    private void Save(EffectSoundReview value)
    {
        owner.S.SoundReviews[effectId] = value;
        owner.Changed();
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void Replace()
    {
        var folder = AudioLibrary.ReviewDirectory;
        var picker = new OpenFileDialog { Filter = "Sound candidates|*.mp3;*.wav;*.flac;*.aiff;*.m4a",
            InitialDirectory = Directory.Exists(folder) ? folder : "", Title = "Choose a review candidate" };
        if (picker.ShowDialog() == true)
        {
            owner.Host.Audio.StopAudioPreview();
            _checkedPath = null;
            Save(Review with { CandidatePath = picker.FileName, ClipId = "", Status = SoundReviewStatus.Review });
        }
    }

    [RelayCommand] private async Task PreviewCandidate()
    {
        if (UsesDefault || Review.Status == SoundReviewStatus.Approved && Review.ClipId.Length > 0)
            owner.Host.Audio.PreviewCue(Cue, "candidate/" + effectId, effectId);
        else await owner.Host.Audio.PreviewCandidate(effectId, Review.CandidatePath);
        owner.Status = owner.Host.Audio.PreviewStatus;
    }

    [RelayCommand] private async Task Approve()
    {
        var review = Review;
        if (!NeedsApproval || review.Status == SoundReviewStatus.Approved ||
            !Dialogs.Confirm("Approve effect sound", $"Use {Candidate} for {Name} on this PC? Confirm you have the rights to this recording.", "APPROVE")) return;
        try
        {
            var clip = await Task.Run(() => owner.Host.Audio.Library.Import(review.CandidatePath, true, "Owner approved for local effect playback."));
            if (Review.CandidatePath == review.CandidatePath && Review.Status == review.Status)
                Save(Review with { ClipId = clip.Id, Status = SoundReviewStatus.Approved });
        }
        catch (Exception ex) { owner.Status = ex.Message; }
    }

    [RelayCommand] private void UseDefault()
    {
        owner.Host.Audio.StopAudioPreview();
        Save(Review with { CandidatePath = "", ClipId = "", Status = SoundEnabled ? SoundReviewStatus.Approved : SoundReviewStatus.Disabled });
    }
    public string Name { get; } = name.ToUpperInvariant();
    public string Cue => effectId == "sandevistan" ? owner.Host.Audio.Cues.SandevistanActivate.Replace("activate", "*").Replace("engage", "*") : owner.Host.Audio.Cues.ForEffect(effectId) ?? "—";
    public void RefreshCue() => OnPropertyChanged(string.Empty);
    public double Volume
    {
        get => owner.S.EffectVolumes.TryGetValue(effectId, out var v) ? v * 100 : 100;
        set { owner.S.EffectVolumes[effectId] = Math.Clamp(Math.Round(value) / 100, 0, 1.5); owner.Changed(); OnPropertyChanged(); }
    }
    public void RefreshVolume() => OnPropertyChanged(nameof(Volume));
}

/// <summary>
/// Audio Studio. Binding map: every control edits <c>Settings.Audio</c> (GLOBAL — shared by every visual profile) and
/// calls <c>host.OnAudioChanged()</c>, which re-applies the audio engine and debounce-saves without touching the profile.
/// Previews play through the real mixer and device. Imports go to <see cref="AudioLibrary"/> after an explicit
/// rights confirmation.
/// </summary>
public sealed partial class AudioViewModel : PageViewModel
{
    public AudioViewModel(ApplicationHost host) : base(host)
    {
        Categories =
        [
            new(this, AudioCategory.Sandevistan, "SANDEVISTAN", "sandevistan-activate", "Activation, active loop, deactivation"),
            new(this, AudioCategory.Breakdown, "EPISODES / BREAKDOWN", "breakdown", "Heavy episode onsets"),
            new(this, AudioCategory.Glitch, "DIGITAL GLITCHES", "glitch-burst", "Block, tearing, noise, fragmentation"),
            new(this, AudioCategory.Neural, "NEURAL INTERFERENCE", "neural-interference", "Episode onsets, peripheral, intrusion"),
            new(this, AudioCategory.Warning, "CYBERWARE WARNINGS", "cyberware-warning", "HUD, warning storm, diagnostics, director events"),
            new(this, AudioCategory.Temporal, "TEMPORAL DESYNC", "temporal-desync", "RGB desync, echoes, ghost frames"),
            new(this, AudioCategory.Signal, "SIGNAL CORRUPTION", "signal-corruption", "Signal decay, data rot"),
            new(this, AudioCategory.Recovery, "OPTICAL RECOVERY", "optical-recovery", "Stabilisation, episode end, recalibration"),
            new(this, AudioCategory.Pulse, "ELECTRONIC PULSES", "electronic-pulse", "Pulses, shockwaves, grids, borders"),
            new(this, AudioCategory.Atmosphere, "ATMOSPHERE", "atmosphere", "Optional background texture (off unless enabled)"),
        ];
        EffectVolumes = new(host.Registry.All
            .Where(d => AudioCueMap.ForEffect(d.Metadata.Id) is not null || d.Metadata.Id == "sandevistan")
            .Select(d => new EffectVolumeRow(this, d.Metadata.Id, d.Metadata.Name))
            .OrderBy(r => r.Name));
        RebuildSources();
        BuildAdaptiveRows();
    }

    public override string Title => "AUDIO STUDIO";
    public override string Subtitle => "Adaptive ambience, your own music and effect sounds as one mix that malfunctions with the visuals. Off by default; global — the same for every visual profile; never changes Windows volume.";

    internal new ApplicationHost Host => base.Host;
    internal GlobalAudioSettings S => Host.Settings.Audio;
    internal void Changed() { Host.OnAudioChanged(); OnPropertyChanged(nameof(StatusText)); }

    public bool Enabled { get => S.Enabled; set { S.Enabled = value; Changed(); OnPropertyChanged(); OnPropertyChanged(nameof(PreviewHint)); OnPropertyChanged(nameof(ModeDescription)); } }
    public double MasterVolume { get => S.MasterVolume * 100; set { S.MasterVolume = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public bool QuietMode { get => S.QuietMode; set { S.QuietMode = value; Changed(); OnPropertyChanged(); } }
    public bool Atmosphere { get => S.Atmosphere; set { S.Atmosphere = value; Changed(); OnPropertyChanged(); } }
    public double MaxVoices { get => S.MaxVoices; set { S.MaxVoices = (int)Math.Clamp(Math.Round(value), 2, 24); Changed(); OnPropertyChanged(); } }
    public double CooldownMs { get => S.CooldownMs; set { S.CooldownMs = Math.Clamp(Math.Round(value / 10) * 10, 30, 2000); Changed(); OnPropertyChanged(); } }
    public double Variation { get => S.Variation * 100; set { S.Variation = Math.Clamp(Math.Round(value) / 100, 0, 1); Changed(); OnPropertyChanged(); } }
    public IReadOnlyList<SoundPackOption> SoundPacks { get; } =
    [
        new(AudioCueMap.LibraryPack, "LIBRARY — generated sound library"),
        new(AudioCueMap.OriginalPack, "ORIGINAL — synthesised pack"),
    ];

    public SoundPackOption SelectedSoundPack
    {
        get => SoundPacks.FirstOrDefault(p => p.Id == S.SoundPack) ?? SoundPacks[1];
        set
        {
            if (value is null || value.Id == S.SoundPack) return;
            S.SoundPack = value.Id;
            Changed();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SoundPackText));
            OnPropertyChanged(nameof(CuesText));
            RebuildCues();
            foreach (var e in EffectVolumes) e.RefreshCue();
            Status = $"Sound pack: {value.Label}.";
        }
    }

    public string SoundPackText => S.SoundPack == AudioCueMap.LibraryPack
        ? (Host.Audio.Ready && !Host.Audio.LibraryAvailable
            ? "LIBRARY NOT FOUND next to the app — falling back to the synthesised pack. " + string.Join(" ", Host.Audio.LibraryProblems.Take(2))
            : "LIBRARY — original sounds generated from text descriptions with ElevenLabs Sound Effects v3, 48 kHz. Individual cues can be replaced with your own clips (Advanced Settings).")
        : "ORIGINAL — synthesised by CYBERPSYCHOSIS (no samples). Individual cues can be replaced with your own clips (Advanced Settings).";
    public string CuesText => S.SoundPack == AudioCueMap.LibraryPack
        ? "Library cues: original sounds generated from text descriptions. Cues marked PREVIEW ONLY have no in-app trigger yet. Replace any cue with a clip you have the right to use."
        : "Every cue is an original synthesised sound family. Replace any cue with a clip you have the right to use.";
    public string PreviewHint => S.Enabled ? "" : "Turn audio on to preview sounds.";

    public ObservableCollection<CategoryRow> Categories { get; }
    public ObservableCollection<CueRow> Cues { get; } = new();
    public ObservableCollection<EffectVolumeRow> EffectVolumes { get; }
    public ObservableCollection<ImportedClip> Clips { get; } = new();
    public IReadOnlyList<ClipOption> Sources { get; private set; } = [new("", "PACK SOUND (default)")];
    public string ClipPreviewLabel => LabelFor("clip");
    [RelayCommand] private void PreviewClip() => Host.Audio.PreviewSong(SelectedClip is { } clip ?
        System.IO.Path.Combine(AudioLibrary.Directory, System.IO.Path.GetFileName(clip.File)) : null, "clip");
    [ObservableProperty] private ImportedClip? _selectedClip;
    [ObservableProperty] private string _status = "";

    public string StatusText => Host.Audio.Ready ? Host.Audio.Status : "GENERATING SOUND PACK…";
    public string VoicesText => $"{Host.Audio.ActiveVoices} / {S.MaxVoices} VOICES";
    public double PeakValue => Math.Min(100, Host.Audio.Peak / AudioFormat.Ceiling * 100);
    public string LibraryProblems => string.Join("\n", Host.Audio.Library.Problems);

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog { Filter = "Audio (*.wav;*.mp3;*.flac;*.aiff;*.m4a)|*.wav;*.mp3;*.flac;*.aiff;*.aif;*.m4a|All files (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        if (!Dialogs.Confirm("Confirm you may use this recording",
                $"Import '{System.IO.Path.GetFileName(dlg.FileName)}'?\n\nOnly import audio you made yourself or have permission/licence to use. CYBERPSYCHOSIS copies it into its own folder on this PC; it is never uploaded or shared. Max 30 s, 50 MB.",
                "I HAVE THE RIGHTS — IMPORT"))
            return;
        try
        {
            var clip = Host.Audio.Library.Import(dlg.FileName, rightsConfirmed: true, licenseNote: "User confirmed rights at import");
            RebuildSources();
            Status = $"Imported '{clip.Name}' ({clip.DurationSeconds:0.0} s). Assign it to a cue below.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or FormatException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Status = "Import failed: " + ex.Message;
            Log.Warn($"Audio import failed: {ex}");
        }
    }

    [RelayCommand]
    private void DeleteClip()
    {
        if (SelectedClip is not { } c) return;
        if (!Dialogs.Confirm("Delete clip", $"Delete the imported clip '{c.Name}'? Cues using it fall back to the generated sound.", "DELETE", true)) return;
        Host.Audio.Library.Delete(c.Id);
        foreach (var k in S.CueAssignments.Where(kv => kv.Value == c.Id).Select(kv => kv.Key).ToList()) S.CueAssignments.Remove(k);
        Changed();
        RebuildSources();
        Status = $"Deleted '{c.Name}'.";
    }

    [RelayCommand]
    private void ResetLevels()
    {
        S.CategoryVolumes.Clear();
        S.EffectVolumes.Clear();
        Changed();
        foreach (var c in Categories) c.RefreshVolume();
        foreach (var e in EffectVolumes) e.RefreshVolume();
        Status = "Category and effect volumes reset to 100 %.";
    }

    private void RebuildSources()
    {
        Clips.Clear();
        foreach (var c in Host.Audio.Library.Clips) Clips.Add(c);
        Sources = new[] { new ClipOption("", "PACK SOUND (default)") }
            .Concat(Host.Audio.Library.Clips.Select(c => new ClipOption(c.Id, "IMPORTED: " + c.Name))).ToList();
        OnPropertyChanged(nameof(Sources));
        foreach (var r in Cues) r.RefreshSources();
        OnPropertyChanged(nameof(LibraryProblems));
    }

    private void EnsureCues()
    {
        if (Cues.Count > 0 || Host.Audio.Engine is null) return;
        RebuildCues();
    }

    /// <summary>Lists the families of the active pack only.</summary>
    private void RebuildCues()
    {
        Cues.Clear();
        if (Host.Audio.Engine is not { } e) return;
        var library = Host.Audio.Cues.Pack == AudioCueMap.LibraryPack;
        foreach (var f in e.Families.Where(f => AudioCueMap.IsLibraryCue(f.Id) == library).OrderBy(f => f.Category).ThenBy(f => f.Name))
            Cues.Add(new CueRow(this, f));
    }

    public override void OnNavigatedTo() { EnsureCues(); OnPropertyChanged(nameof(SoundPackText)); base.OnNavigatedTo(); }
    public override void OnSettingsReplaced()
    {
        base.OnSettingsReplaced();
        OnPropertyChanged(nameof(SelectedSoundPack));
        OnPropertyChanged(nameof(SoundPackText));
        OnPropertyChanged(nameof(CuesText));
        RebuildCues();
        foreach (var e in EffectVolumes) e.RefreshCue();
        RefreshAdaptiveAll();
    }

    public override void Refresh()
    {
        EnsureCues();
        RefreshAdaptive();
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(VoicesText));
        OnPropertyChanged(nameof(PeakValue));
    }
}
