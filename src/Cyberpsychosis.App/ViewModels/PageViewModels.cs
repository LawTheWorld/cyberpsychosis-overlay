using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Instability;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Overlay;
using Cyberpsychosis.Platform.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Cyberpsychosis.App.ViewModels;

// ============================================================== DASHBOARD
public sealed partial class PresetCard : ObservableObject
{
    public PresetCard(Profile p, int tier) { Profile = p; Tier = tier; }
    public Profile Profile { get; }
    public int Tier { get; }
    public string Name => Profile.Name;
    public string Description => Profile.Description;
    public string TierText => $"Tier {Tier}";
    public string ShortSummary => $"{Profile.Experience.MasterIntensity * 100:0}% · max {Profile.Experience.MaxSimultaneousEffects}";
    public string Summary => $"MASTER {Profile.Experience.MasterIntensity * 100:0}%  ·  MAX {Profile.Experience.MaxSimultaneousEffects}  ·  EVENTS L{Profile.Experience.Events.Complexity}";
    public bool IsSignature => Profile.Name == BuiltInPresets.Cyberpsycho;
    [ObservableProperty] private bool _isActive;
}

public sealed partial class DashboardViewModel : PageViewModel
{
    public DashboardViewModel(ApplicationHost host) : base(host)
    {
        var tier = 1;
        foreach (var p in host.Profiles.GetOfficial()) Presets.Add(new PresetCard(p, tier++));
        UpdatePresetSelection();
        Duration = new SessionDurationViewModel(host);
    }

    public ObservableCollection<PresetCard> Presets { get; } = new();

    // ---- Shared view-models: the Dashboard shows the same global audio and Sandevistan state as their own pages
    // (one source of truth, so values cannot drift).
    public AudioViewModel? Audio { get; private set; }
    public SandevistanViewModel? Sandevistan { get; private set; }
    private Action<string>? _navigate;

    public void Attach(AudioViewModel audio, SandevistanViewModel sandevistan, Action<string> navigate)
    {
        Audio = audio;
        Sandevistan = sandevistan;
        _navigate = navigate;
        OnPropertyChanged(nameof(Audio));
        OnPropertyChanged(nameof(Sandevistan));
    }

    /// <summary>Opens another page (links such as "Open Audio studio").</summary>
    [RelayCommand] private void Go(string key) => _navigate?.Invoke(key);

    /// <summary>Saved state of the active profile, in words.</summary>
    public string ProfileStateText => Host.Profiles.Find(Host.Settings.ActiveProfile) is null ? "Not saved"
        : Host.Settings.ProfileModified ? "Modified"
        : Host.ActiveIsCustom ? "Saved" : "Factory preset";
    public bool ProfileIsModified => Host.Settings.ProfileModified || Host.Profiles.Find(Host.Settings.ActiveProfile) is null;

    public string SessionStateText => !Host.SessionRequested ? "Idle" : Host.IsPaused ? "Paused" : "Running";

    public string SongTitle => Host.Audio.Player.Current is { } t && t.Title.Length > 0 ? t.Title : "No song loaded";
    public string SongState
    {
        get
        {
            var a = Host.Settings.Audio;
            if (!a.Enabled) return "Audio is off";
            if (!a.Mode.HasMusic()) return "This audio mode has no music";
            var p = Host.Audio.Player;
            return p.IsPlaying ? "Playing" : p.Current is null ? "Import songs in Audio studio" : "Paused";
        }
    }
    public string ActiveEffectsSummary => ActiveEffects == 0 ? (Host.SessionRequested ? "Waiting for the next anomaly" : "Start effects to see live anomalies") : ActiveEffectNames;

    /// <summary>Session duration picker (shared logic with Settings).</summary>
    public SessionDurationViewModel Duration { get; }

    // ---- Simple Mode quick controls (each writes the same settings the detailed pages do)

    /// <summary>Every profile (official, creative, custom) for the quick profile picker.</summary>
    public IReadOnlyList<string> ProfileNames => Host.Profiles.GetAll().Select(p => p.Name).ToList();

    public string? SelectedProfileName
    {
        get => ProfileNames.FirstOrDefault(n => string.Equals(n, Host.Settings.ActiveProfile, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is null || string.Equals(value, Host.Settings.ActiveProfile, StringComparison.OrdinalIgnoreCase) && !Host.Settings.ProfileModified) return;
            if (Host.Profiles.Find(value) is not { } p) return;
            if (BuiltInPresets.IsHighIntensity(p.Experience) && !Dialogs.Confirm("High-intensity profile",
                    $"'{p.Name}' is a high-intensity profile: dense, fast, coordinated visual breakdowns. Photosensitivity limits still apply and the emergency stop ({Host.ActiveHotkey?.ToString() ?? "tray menu"}) always works. Apply it?", "APPLY", true))
            { OnPropertyChanged(); return; }
            Host.ApplyProfile(p);
            UpdatePresetSelection();
            OnPropertyChanged(string.Empty);
        }
    }

    public double VisualQuality
    {
        get => Host.Settings.Global.Performance.VisualQuality;
        set { Host.Settings.Global.Performance.VisualQuality = Math.Clamp(Math.Round(value), 0, 100); Host.OnGlobalChanged(); OnPropertyChanged(); OnPropertyChanged(nameof(Quality)); }
    }

    public bool AudioEnabled
    {
        get => Host.Settings.Audio.Enabled;
        set { Host.Settings.Audio.Enabled = value; Host.OnAudioChanged(); OnPropertyChanged(); }
    }

    public double AudioVolume
    {
        get => Host.Settings.Audio.MasterVolume * 100;
        set { Host.Settings.Audio.MasterVolume = Math.Clamp(Math.Round(value) / 100, 0, 1); Host.OnAudioChanged(); OnPropertyChanged(); }
    }

    public override void OnNavigatedTo()
    {
        Duration.OnSettingsReplaced();
        base.OnNavigatedTo();
    }

    private void UpdatePresetSelection()
    {
        foreach (var c in Presets) c.IsActive = c.Name == Host.Settings.ActiveProfile;
    }

    [RelayCommand]
    private void ApplyPreset(PresetCard? card)
    {
        if (card is null) return;
        if (BuiltInPresets.IsHighIntensity(card.Profile.Experience) && !Dialogs.Confirm("CYBERPSYCHO preset",
                $"'{card.Name}' is the most intense mode: dense, fast, coordinated visual breakdowns. Photosensitivity limits still apply and the emergency stop ({Host.ActiveHotkey?.ToString() ?? "tray menu"}) always works. Apply it?", "APPLY", true))
            return;
        Host.ApplyProfile(card.Profile);
        UpdatePresetSelection();
        OnPropertyChanged(string.Empty);
    }

    public override void OnSettingsReplaced()
    {
        base.OnSettingsReplaced();
        UpdatePresetSelection();
        Duration.OnSettingsReplaced();
    }

    public bool IsPaused => Host.IsPaused;
    public string PauseText => Host.IsPaused ? "Resume" : "Pause";
    public string PauseHint => Host.ActivePauseHotkey?.ToString() ?? "no hotkey";
    public string EmergencyHint => Host.ActiveHotkey?.ToString() ?? "tray menu";

    [RelayCommand]
    private void TogglePause() => Host.TogglePause();

    [RelayCommand]
    private void EmergencyStop() => Task.Run(() => Host.EmergencyStop("dashboard"));

    public string EventText => Host.SessionRequested && Host.Engine.Stats.ActiveEvent is { } ev ? ev : "—";
    public string PhaseText => Host.Engine.Stats.Phase == Effects.Engine.PacingPhase.Off ? "OFF" : Host.Engine.Stats.Phase.ToString().ToUpperInvariant();
    public string ContextText
    {
        get
        {
            var st = Host.Engine.Stats;
            if (!Host.Settings.Global.Display.TrackWindows) return "WINDOW AWARENESS OFF";
            if (!Host.SessionRequested) return "IDLE";
            var ctx = st.Context switch
            {
                Core.Rendering.ForegroundContext.BorderlessFullscreen => "BORDERLESS FULLSCREEN (GAME MODE)",
                Core.Rendering.ForegroundContext.Application => "APPLICATION",
                _ => "DESKTOP",
            };
            return $"{ctx}  ·  {st.TrackedWindows} WINDOW(S) TRACKED";
        }
    }
    public override string Title => "DASHBOARD";
    public override string Subtitle => "Neural link status and master controls.";

    private ExperienceSettings E => Host.Settings.Experience;

    public double MasterIntensity
    {
        get => E.MasterIntensity * 100;
        set { E.MasterIntensity = Math.Clamp(value / 100, 0, 1); Host.OnExperienceChanged(); OnPropertyChanged(); OnPropertyChanged(nameof(MasterIntensityText)); }
    }
    public string MasterIntensityText => $"{MasterIntensity:0}%";

    public double MasterFrequency
    {
        get => E.MasterFrequency * 100;
        set { E.MasterFrequency = Math.Clamp(value / 100, 0, 2); Host.OnExperienceChanged(); OnPropertyChanged(); OnPropertyChanged(nameof(MasterFrequencyText)); }
    }
    public string MasterFrequencyText => $"{MasterFrequency:0}%";

    public double ManualLevel
    {
        get => E.Instability.Level;
        set { E.Instability.Level = Math.Clamp(value, 0, 100); Host.OnExperienceChanged(); OnPropertyChanged(); OnPropertyChanged(nameof(ManualLevelText)); }
    }
    public string ManualLevelText => $"{ManualLevel:0}";
    public bool IsManualMode => E.Instability.Mode == InstabilityMode.Manual;
    public string ModeText => E.Instability.Mode switch
    {
        InstabilityMode.Progressive => $"PROGRESSIVE  {E.Instability.ProgressiveStart:0} → {E.Instability.ProgressiveMax:0} OVER {E.Instability.ProgressiveMinutes:0} MIN",
        InstabilityMode.Randomized => $"RANDOMIZED  {E.Instability.RandomMin:0}–{E.Instability.RandomMax:0}",
        _ => "MANUAL",
    };

    public bool IsActive => Host.SessionRequested;
    public bool CanPause => Host.SessionRequested;
    public double CurrentLevel => Host.SessionRequested ? Host.Engine.Stats.InstabilityLevel : E.Instability.Mode switch
    {
        InstabilityMode.Progressive => E.Instability.ProgressiveStart,
        InstabilityMode.Randomized => (E.Instability.RandomMin + E.Instability.RandomMax) / 2,
        _ => E.Instability.Level,
    };
    public double CurrentLevelNormalized => CurrentLevel / 100.0;
    public string CurrentLevelText => $"{CurrentLevel:00}";
    public string TierText => InstabilityController.TierName(CurrentLevel);

    public int EnabledEffects => E.Effects.Count(kv => kv.Value.Enabled);
    public int TotalEffects => Host.Registry.All.Count;
    public int ActiveEffects => Host.Engine.Stats.ActiveInstances;
    public string ActiveEffectNames
    {
        get
        {
            var ids = Host.Engine.Stats.ActiveEffectIds;
            if (ids.Count == 0) return "—";
            return string.Join(" · ", ids.Select(id => Host.Registry.Find(id)?.Metadata.Name ?? id));
        }
    }
    public string SessionTime
    {
        get
        {
            var s = Host.SessionRequested ? Host.Engine.Stats.SessionSeconds : 0;
            var t = TimeSpan.FromSeconds(s);
            return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        }
    }
    public string SessionLimitText => Host.Settings.Global.Safety.SessionLimitMinutes > 0 ? $"AUTO-STOP AFTER {Host.Settings.Global.Safety.SessionLimitMinutes:0} MIN" : "NO SESSION LIMIT";
    public string TotalSpawns => Host.Engine.Stats.TotalSpawns.ToString();

    private PerformanceSnapshot P => Host.Overlay.Performance;
    public string Fps => Host.Overlay.IsRunning ? (P.Idle ? "IDLE" : $"{P.Fps:0}") : "—";
    public string FrameMs => Host.Overlay.IsRunning && !P.Idle ? $"{P.CpuFrameMs:0.00} ms" : "—";
    public string Quality => Host.Overlay.IsRunning
        ? RenderQuality.TierName(P.Quality.Tier) + (P.Quality.AdaptiveLevel > 0 ? " (ADAPTIVE)" : "")
        : RenderQuality.TierName(RenderQuality.TierOf(Host.Settings.Global.Performance.VisualQuality));
    public string Adapter => string.IsNullOrEmpty(P.Adapter) ? "GPU initialises when effects start" : P.Adapter + (P.SoftwareRenderer ? " (software)" : "");
    public string OverlayStatus => Host.Overlay.State switch
    {
        OverlayState.Running when P.YieldingToFullscreen => "PAUSED — EXCLUSIVE FULLSCREEN APP",
        OverlayState.Running => $"RUNNING ON {P.Displays} DISPLAY(S)",
        OverlayState.Starting => "STARTING",
        OverlayState.Stopping => "STOPPING",
        OverlayState.Faulted => "ERROR — " + (Host.LastOverlayError ?? "see diagnostics"),
        _ => "OFFLINE — NO OVERLAY WINDOWS EXIST",
    };

    public string ProfileText => Host.Settings.ActiveProfile + (Host.Settings.ProfileModified ? "  (modified)" : "");

    [RelayCommand]
    private void ToggleSession() => Host.ToggleEffects();

    public override void Refresh()
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(PauseText));
        OnPropertyChanged(nameof(PauseHint));
        OnPropertyChanged(nameof(EmergencyHint));
        OnPropertyChanged(nameof(EventText));
        OnPropertyChanged(nameof(PhaseText));
        OnPropertyChanged(nameof(ContextText));
        OnPropertyChanged(nameof(CurrentLevel));
        OnPropertyChanged(nameof(CurrentLevelNormalized));
        OnPropertyChanged(nameof(CurrentLevelText));
        OnPropertyChanged(nameof(TierText));
        OnPropertyChanged(nameof(ActiveEffects));
        OnPropertyChanged(nameof(ActiveEffectNames));
        OnPropertyChanged(nameof(SessionTime));
        OnPropertyChanged(nameof(TotalSpawns));
        OnPropertyChanged(nameof(Fps));
        OnPropertyChanged(nameof(FrameMs));
        OnPropertyChanged(nameof(Quality));
        OnPropertyChanged(nameof(Adapter));
        OnPropertyChanged(nameof(OverlayStatus));
        OnPropertyChanged(nameof(ProfileText));
        OnPropertyChanged(nameof(EnabledEffects));
        OnPropertyChanged(nameof(ActiveEffectsSummary));
        OnPropertyChanged(nameof(SessionStateText));
        OnPropertyChanged(nameof(ProfileStateText));
        OnPropertyChanged(nameof(ProfileIsModified));
        OnPropertyChanged(nameof(SongTitle));
        OnPropertyChanged(nameof(SongState));
        OnPropertyChanged(nameof(AudioEnabled));
        OnPropertyChanged(nameof(AudioVolume));
        Audio?.Music.Refresh();
        Sandevistan?.RefreshStatus();
        Duration.Refresh();
    }
}

// ============================================================== INSTABILITY
public sealed partial class InstabilityViewModel : PageViewModel
{
    public InstabilityViewModel(ApplicationHost host) : base(host) { }
    public override string Title => "INSTABILITY";
    public override string Subtitle => "How dense and coordinated anomalies become over a session. Strength is set by master intensity.";

    private ExperienceSettings E => Host.Settings.Experience;
    private InstabilitySettings I => E.Instability;

    private void Changed(string name) { Host.OnExperienceChanged(); OnPropertyChanged(name); OnPropertyChanged(nameof(Summary)); }

    public bool IsManual { get => I.Mode == InstabilityMode.Manual; set { if (value) SetMode(InstabilityMode.Manual); } }
    public bool IsProgressive { get => I.Mode == InstabilityMode.Progressive; set { if (value) SetMode(InstabilityMode.Progressive); } }
    public bool IsRandomized { get => I.Mode == InstabilityMode.Randomized; set { if (value) SetMode(InstabilityMode.Randomized); } }
    private void SetMode(InstabilityMode m)
    {
        if (I.Mode == m) return;
        I.Mode = m;
        Host.OnExperienceChanged();
        OnPropertyChanged(string.Empty);
    }

    public double Level { get => I.Level; set { I.Level = Math.Clamp(value, 0, 100); Changed(nameof(Level)); OnPropertyChanged(nameof(LevelTier)); } }
    public string LevelTier => InstabilityController.TierName(I.Level);
    public double ProgressiveStart { get => I.ProgressiveStart; set { I.ProgressiveStart = Math.Clamp(value, 0, 100); Changed(nameof(ProgressiveStart)); } }
    public double ProgressiveMax { get => I.ProgressiveMax; set { I.ProgressiveMax = Math.Clamp(value, 0, 100); Changed(nameof(ProgressiveMax)); } }
    public double ProgressiveMinutes { get => I.ProgressiveMinutes; set { I.ProgressiveMinutes = Math.Clamp(value, 1, 240); Changed(nameof(ProgressiveMinutes)); } }
    public double RandomMin
    {
        get => I.RandomMin;
        set { I.RandomMin = Math.Clamp(value, 0, 100); if (I.RandomMax < I.RandomMin) { I.RandomMax = I.RandomMin; OnPropertyChanged(nameof(RandomMax)); } Changed(nameof(RandomMin)); }
    }
    public double RandomMax
    {
        get => I.RandomMax;
        set { I.RandomMax = Math.Clamp(value, 0, 100); if (I.RandomMin > I.RandomMax) { I.RandomMin = I.RandomMax; OnPropertyChanged(nameof(RandomMin)); } Changed(nameof(RandomMax)); }
    }
    public double RandomChangeSeconds { get => I.RandomChangeSeconds; set { I.RandomChangeSeconds = Math.Clamp(value, 5, 600); Changed(nameof(RandomChangeSeconds)); } }
    public double TransitionSeconds { get => I.TransitionSeconds; set { I.TransitionSeconds = Math.Clamp(value, 0.5, 60); Changed(nameof(TransitionSeconds)); } }
    public double MasterFrequency { get => E.MasterFrequency * 100; set { E.MasterFrequency = Math.Clamp(value / 100, 0, 2); Changed(nameof(MasterFrequency)); } }
    public double MaxSimultaneous { get => E.MaxSimultaneousEffects; set { E.MaxSimultaneousEffects = (int)Math.Clamp(Math.Round(value), 1, 16); Changed(nameof(MaxSimultaneous)); } }
    public double GlobalCooldown { get => E.GlobalCooldownSeconds; set { E.GlobalCooldownSeconds = Math.Clamp(value, 0, 30); Changed(nameof(GlobalCooldown)); } }
    public double Coverage { get => E.Coverage * 100; set { E.Coverage = Math.Clamp(value / 100, 0.1, 1); Changed(nameof(Coverage)); } }

    // Anomaly director (coordinated events)
    private EventSettings Ev => E.Events;
    public bool EventsEnabled { get => Ev.Enabled; set { Ev.Enabled = value; Changed(nameof(EventsEnabled)); } }
    public double EventFrequency { get => Ev.Frequency; set { Ev.Frequency = Math.Clamp(Math.Round(value, 1), 0, 6); Changed(nameof(EventFrequency)); } }
    public double EventIntensity { get => Ev.Intensity * 100; set { Ev.Intensity = Math.Clamp(value / 100, 0.2, 1.5); Changed(nameof(EventIntensity)); } }
    public double EventComplexity
    {
        get => Ev.Complexity;
        set { Ev.Complexity = (int)Math.Clamp(Math.Round(value), 1, 4); Changed(nameof(EventComplexity)); OnPropertyChanged(nameof(ComplexityText)); RefreshTemplates(); }
    }
    public string ComplexityText => $"Allows: {string.Join(", ", Effects.Engine.AnomalyDirector.Templates.Where(t => t.Complexity <= Ev.Complexity).Select(t => t.Name))}";
    public bool Pacing { get => Ev.Pacing; set { Ev.Pacing = value; Changed(nameof(Pacing)); } }

    public ObservableCollection<EventTemplateItem> Templates { get; } = new();
    private void RefreshTemplates()
    {
        if (Templates.Count == 0)
            foreach (var t in Effects.Engine.AnomalyDirector.Templates) Templates.Add(new EventTemplateItem(t));
        foreach (var t in Templates) t.Allowed = t.Template.Complexity <= Ev.Complexity;
    }
    [RelayCommand]
    private void TriggerEvent(EventTemplateItem? item)
    {
        if (item is null) return;
        if (!Host.SessionRequested || Host.IsPaused) { EventStatus = "Start (or resume) effects first — events run inside a session."; return; }
        Host.TriggerEvent(item.Template.Id);
        EventStatus = $"Triggered {item.Template.Name}.";
    }
    [ObservableProperty] private string _eventStatus = "";
    public string LiveEventText => Host.SessionRequested
        ? $"EVENT  {Host.Engine.Stats.ActiveEvent ?? "—"}  ·  PACING {Host.Engine.Stats.Phase.ToString().ToUpperInvariant()}  ·  {Host.Engine.Stats.EventsStarted} EVENTS THIS SESSION"
        : "SESSION INACTIVE";

    public double LiveLevel => Host.SessionRequested ? Host.Engine.Stats.InstabilityLevel : double.NaN;
    public string LiveText => Host.SessionRequested ? $"LIVE  {Host.Engine.Stats.InstabilityLevel:0}  ·  {InstabilityController.TierName(Host.Engine.Stats.InstabilityLevel)}" : "SESSION INACTIVE";
    public double LiveNormalized => Host.SessionRequested ? Host.Engine.Stats.InstabilityLevel / 100 : 0;
    public string Summary => $"Density ×{InstabilityController.DensityFactor(I.Mode == InstabilityMode.Manual ? I.Level : I.Mode == InstabilityMode.Progressive ? I.ProgressiveMax : I.RandomMax) * E.MasterFrequency:0.00} at peak";

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        RefreshTemplates();
    }

    public override void Refresh()
    {
        OnPropertyChanged(nameof(LiveEventText));
        OnPropertyChanged(nameof(LiveText));
        OnPropertyChanged(nameof(LiveNormalized));
    }
}

public sealed partial class EventTemplateItem : ObservableObject
{
    public EventTemplateItem(Effects.Engine.EventTemplate t) => Template = t;
    public Effects.Engine.EventTemplate Template { get; }
    public string Name => Template.Name;
    public string Detail => $"L{Template.Complexity}  ·  {Template.Stages.Count} STAGES  ·  {Template.StabilizeAt:0.0}s  ·  MIN INSTABILITY {Template.MinInstability:0}";
    [ObservableProperty] private bool _allowed = true;
}

// ============================================================== PROFILES
public sealed partial class ProfileItem : ObservableObject
{
    public ProfileItem(Profile p, bool active, bool startup)
    {
        Profile = p;
        IsActive = active;
        IsStartup = startup;
    }
    public Profile Profile { get; private set; }
    public void RefreshProfile(Profile profile)
    {
        if (ReferenceEquals(Profile, profile)) return;
        Profile = profile;
        OnPropertyChanged(string.Empty);
    }
    public string Name => Profile.Name;
    public string Description => string.IsNullOrWhiteSpace(Profile.Description) ? "Custom profile" : Profile.Description;
    public bool BuiltIn => Profile.BuiltIn;
    public ProfileKind Kind => Profile.Kind;
    public bool IsActive { get; }
    public bool IsStartup { get; }
    public string Badge => Kind switch { ProfileKind.Official => "OFFICIAL", ProfileKind.Creative => "CREATIVE", _ => "CUSTOM" };
    public string KindText => Kind switch
    {
        ProfileKind.Official => "Official preset · factory, read-only",
        ProfileKind.Creative => "Creative profile · factory template, read-only",
        _ => "Your profile · editable",
    };
    public string GroupName => Kind switch
    {
        ProfileKind.Official => "Official presets",
        ProfileKind.Creative => "Creative profiles",
        _ => "Your profiles",
    };
    public bool IsCustom => Kind == ProfileKind.Custom;
    public bool IsSignatureName => Profile.Name == BuiltInPresets.Cyberpsycho;

    // Detail read-outs (shown for the selected profile only, not on every card).
    public string IntensityText => $"{Profile.Experience.MasterIntensity * 100:0}%";
    public string FrequencyText => $"{Profile.Experience.MasterFrequency * 100:0}%";
    public string InstabilityText => Profile.Experience.Instability.Mode switch
    {
        InstabilityMode.Progressive => $"Progressive {Profile.Experience.Instability.ProgressiveStart:0} → {Profile.Experience.Instability.ProgressiveMax:0}",
        InstabilityMode.Randomized => $"Randomized {Profile.Experience.Instability.RandomMin:0}–{Profile.Experience.Instability.RandomMax:0}",
        _ => $"Manual {Profile.Experience.Instability.Level:0}",
    };
    public string EffectsText => $"{Profile.Experience.Effects.Count(x => x.Value.Enabled)} enabled · up to {Profile.Experience.MaxSimultaneousEffects} at once";
    public string AutomationText => $"Events {(Profile.Experience.Events.Enabled ? "on" : "off")} · episodes {(Profile.Experience.Episodes.Enabled ? "on" : "off")} · "
        + $"auto Sandevistan {((Profile.Experience.SandevistanAuto?.AutoAllowed ?? false) ? "on" : "off")} · timeline {((Profile.Experience.Timeline?.Enabled ?? false) ? "on" : "off")}";
    public string Origin => Profile.Kind != ProfileKind.Custom ? "" :
        (Profile.BasedOn is { Length: > 0 } b ? $"BASED ON {b}" : "") +
        (Profile.SavedUtc is { } t ? $"{(Profile.BasedOn is { Length: > 0 } ? "  ·  " : "")}SAVED {t.ToLocalTime():yyyy-MM-dd HH:mm}" : "");
    public string Summary
    {
        get
        {
            var e = Profile.Experience;
            var mode = e.Instability.Mode switch
            {
                InstabilityMode.Progressive => $"PROG {e.Instability.ProgressiveStart:0}→{e.Instability.ProgressiveMax:0}",
                InstabilityMode.Randomized => $"RAND {e.Instability.RandomMin:0}–{e.Instability.RandomMax:0}",
                _ => $"MANUAL {e.Instability.Level:0}",
            };
            return $"MASTER {e.MasterIntensity * 100:0}%  ·  FREQ {e.MasterFrequency * 100:0}%  ·  {mode}  ·  {e.Effects.Count(x => x.Value.Enabled)} EFFECTS  ·  MAX {e.MaxSimultaneousEffects}"
                 + $"  ·  EVENTS {(e.Events.Enabled ? "ON" : "OFF")}  ·  EPISODES {(e.Episodes.Enabled ? "ON" : "OFF")}";
        }
    }
    public bool HighIntensity => BuiltInPresets.IsHighIntensity(Profile.Experience);
}

/// <summary>
/// Profile library and management. Binding map: ApplyCommand → host.ApplyProfile (load); SaveCommand →
/// host.SaveActiveProfile; SaveAsCommand → host.SaveActiveProfileAs(NewName); NewCommand / NewFromCurrentCommand →
/// host.NewProfile; ResetCommand → host.ResetActiveProfile; Rename/Duplicate/Delete/Import/Export → ProfileManager;
/// StartupCommand → host.SetStartupProfile; AutoSave → GeneralSettings.AutoSaveCustomProfiles.
/// </summary>
public sealed partial class ProfilesViewModel : PageViewModel
{
    public ProfilesViewModel(ApplicationHost host) : base(host)
    {
        View = System.Windows.Data.CollectionViewSource.GetDefaultView(Items);
        View.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ProfileItem.GroupName)));
        host.Saved += _ => { if (Host.Settings.ProfileModified != _lastModified) Reload(); };
        Reload();
    }
    public override string Title => "PROFILES";
    public override string Subtitle => "Choose how the visuals behave. Profiles control visual effects only; your audio settings are global and never change with them.";

    public ObservableCollection<ProfileItem> Items { get; } = new();
    public System.ComponentModel.ICollectionView View { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(RenameCommand), nameof(ApplyCommand), nameof(DuplicateCommand), nameof(ExportCommand), nameof(StartupCommand))]
    [NotifyPropertyChangedFor(nameof(StartupButtonText), nameof(CustomOnlyHint))]
    private ProfileItem? _selected;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _status = "";
    private bool _lastModified;

    public string ActiveName => Host.Settings.ActiveProfile;
    public string ActiveState
    {
        get
        {
            var custom = Host.ActiveIsCustom;
            if (Host.Profiles.Find(Host.Settings.ActiveProfile) is null)
                return "Not saved: no profile with this name exists any more. Use Save as new to keep these settings.";
            if (!Host.Settings.ProfileModified) return custom ? "Saved: matches the profile file." : "Unchanged factory values.";
            if (custom && Host.Settings.Global.General.AutoSaveCustomProfiles)
                return Host.ProfileSaveError is { } err ? "Auto-save failed: " + err : "Modified · auto-saving…";
            return custom ? "Modified: press Save to write the changes to this profile."
                          : "Modified: built-in profiles never change. Save as new keeps your edits as a custom profile; Reset discards them.";
        }
    }
    public bool CanSaveActive => Host.ActiveIsCustom;
    public string SaveHint => CanSaveActive ? "Write the current settings into this custom profile."
                                            : "The active profile is a built-in template and cannot be overwritten. Use Save as new.";
    public bool AutoSave
    {
        get => Host.Settings.Global.General.AutoSaveCustomProfiles;
        set { Host.Settings.Global.General.AutoSaveCustomProfiles = value; Host.SaveNow(); OnPropertyChanged(); OnPropertyChanged(nameof(ActiveState)); }
    }
    public string StartupText => string.IsNullOrWhiteSpace(Host.Settings.Global.General.StartupProfile)
        ? "At launch the last session's settings are restored, including unsaved edits."
        : $"At launch '{Host.Settings.Global.General.StartupProfile}' is loaded.";
    public string StartupButtonText => Selected is { IsStartup: true } ? "Clear startup profile" : "Load at launch";
    public string CustomOnlyHint => Selected is { BuiltIn: true } ? "Built-in profiles cannot be renamed or deleted. Duplicate it to get an editable copy." : "";
    public string LoadErrorsText => Host.Profiles.LoadErrors.Count == 0 ? ""
        : $"{Host.Profiles.LoadErrors.Count} profile file(s) could not be read and were skipped (the files were not changed):\n" + string.Join("\n", Host.Profiles.LoadErrors.Take(5));

    private void Reload(string? select = null)
    {
        var keep = select ?? Selected?.Name;
        var startup = Host.Settings.Global.General.StartupProfile;
        var index = 0;
        foreach (var p in Host.Profiles.GetAll())
        {
            var row = new ProfileItem(p, p.Name == Host.Settings.ActiveProfile, string.Equals(p.Name, startup, StringComparison.OrdinalIgnoreCase));
            if (index == Items.Count) Items.Add(row);
            else if (Items[index].Name != row.Name || Items[index].IsActive != row.IsActive || Items[index].IsStartup != row.IsStartup
                || Items[index].Kind != row.Kind) Items[index] = row;
            else Items[index].RefreshProfile(p);
            index++;
        }
        while (Items.Count > index) Items.RemoveAt(Items.Count - 1);
        Selected = Items.FirstOrDefault(i => i.Name == keep) ?? Items.FirstOrDefault(i => i.IsActive) ?? Items.FirstOrDefault();
        _lastModified = Host.Settings.ProfileModified;
        OnPropertyChanged(nameof(ActiveName));
        OnPropertyChanged(nameof(ActiveState));
        OnPropertyChanged(nameof(CanSaveActive));
        OnPropertyChanged(nameof(SaveHint));
        OnPropertyChanged(nameof(StartupText));
        OnPropertyChanged(nameof(StartupButtonText));
        OnPropertyChanged(nameof(LoadErrorsText));
    }

    private bool HasSelection => Selected is not null;

    /// <summary>
    /// A name for Save as / New / Duplicate / Rename: the NAME field when it is filled (scripted QA), otherwise a
    /// prompt. Null = cancelled.
    /// </summary>
    private string? AskName(string title, string message, string suggestion)
    {
        if (!string.IsNullOrWhiteSpace(NewName)) return NewName.Trim();
        return Dialogs.Prompt(title, message, suggestion, "Save");
    }
    private bool HasUserSelection => Selected is { BuiltIn: false };

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Apply()
    {
        if (Selected is null) return;
        if (Selected.HighIntensity && !Dialogs.Confirm("High-intensity profile",
                $"'{Selected.Name}' produces dense, strong visual disruption. Photosensitivity safety limits still apply and the emergency stop ({Host.ActiveHotkey?.ToString() ?? "tray menu"}) always works. Load it?", "LOAD", true))
            return;
        if (Host.Settings.ProfileModified && !Host.ActiveIsCustom && !Dialogs.Confirm("Discard edits",
                $"'{Host.Settings.ActiveProfile}' has unsaved edits. Loading '{Selected.Name}' discards them (use SAVE AS first to keep them). Continue?", "LOAD"))
            return;
        Host.ApplyProfile(Selected.Profile);
        Status = $"Loaded '{Selected.Name}'. Effects are not started automatically.";
        Reload(Selected.Name);
    }

    [RelayCommand]
    private void Save()
    {
        try { var p = Host.SaveActiveProfile(); Status = $"Saved '{p.Name}'."; Reload(p.Name); }
        catch (Exception ex) when (ex is ProfileException or IOException or UnauthorizedAccessException) { Status = ex.Message; }
    }

    [RelayCommand]
    private void SaveAs()
    {
        try
        {
            if (AskName("Save as a new profile", "Save the current visual settings as a custom profile. It becomes the active profile.",
                    Host.Profiles.UniqueName(Host.Settings.ActiveProfile + " Custom")) is not { } name) return;
            var existing = Host.Profiles.Find(name);
            if (existing is { BuiltIn: true }) { Status = $"'{name}' is a built-in profile name. Choose another name."; return; }
            if (existing is not null && !Dialogs.Confirm("Overwrite profile", $"A custom profile named '{name}' exists. Replace it with the current settings?", "REPLACE"))
                return;
            var p = Host.SaveActiveProfileAs(name);
            Status = $"Saved the current settings as '{p.Name}' (now active).";
            NewName = "";
            Reload(p.Name);
        }
        catch (Exception ex) when (ex is ProfileException or IOException or UnauthorizedAccessException) { Status = ex.Message; }
    }

    [RelayCommand] private void New() => CreateNew(false);
    [RelayCommand] private void NewFromCurrent() => CreateNew(true);

    private void CreateNew(bool fromCurrent)
    {
        if (!fromCurrent && Host.Settings.ProfileModified && !Host.ActiveIsCustom && !Dialogs.Confirm("Discard edits",
                $"'{Host.Settings.ActiveProfile}' has unsaved edits. A new blank profile replaces the current settings. Continue?", "CREATE"))
            return;
        var name = AskName(fromCurrent ? "Create profile from current settings" : "Create blank profile",
            fromCurrent ? "A new custom profile starts from the current visual settings and becomes active." : "A new custom profile starts with every effect off and becomes active.",
            Host.Profiles.UniqueName(fromCurrent ? Host.Settings.ActiveProfile + " Custom" : "New Profile"));
        if (name is null) return;
        try
        {
            var p = Host.NewProfile(name, fromCurrent);
            Status = fromCurrent ? $"Created '{p.Name}' from the current settings." : $"Created blank profile '{p.Name}': every effect is off — enable what you want on the Effects page.";
            NewName = "";
            Reload(p.Name);
        }
        catch (Exception ex) when (ex is ProfileException or IOException or UnauthorizedAccessException) { Status = ex.Message; }
    }

    [RelayCommand]
    private void Reset()
    {
        var builtIn = !Host.ActiveIsCustom;
        if (!Dialogs.Confirm("Reset to defaults",
                builtIn ? $"Restore '{Host.Settings.ActiveProfile}' to its factory values? Unsaved edits are discarded."
                        : $"Discard unsaved edits and reload '{Host.Settings.ActiveProfile}' from its saved file?", "RESET"))
            return;
        try { Host.ResetActiveProfile(); Status = $"'{Host.Settings.ActiveProfile}' reset to its {(builtIn ? "factory" : "saved")} values."; Reload(); }
        catch (ProfileException ex) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Duplicate()
    {
        if (Selected is null) return;
        try
        {
            if (AskName("Duplicate profile", $"Make an editable copy of '{Selected.Name}'.", Host.Profiles.UniqueName(Selected.Name + " Copy")) is not { } copyName) return;
            var p = Host.Profiles.Duplicate(Selected.Name, copyName);
            Status = $"Duplicated as '{p.Name}' (custom, editable). Load it to use it.";
            NewName = "";
            Reload(p.Name);
        }
        catch (Exception ex) when (ex is ProfileException or IOException) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasUserSelection))]
    private void Rename()
    {
        if (Selected is null) return;
        if (AskName("Rename profile", $"New name for '{Selected.Name}'.", Selected.Name) is not { } newName || newName == Selected.Name) return;
        try
        {
            var old = Selected.Name;
            var p = Host.Profiles.Rename(old, newName);
            Host.OnProfileRenamed(old, p.Name);
            Status = $"Renamed '{old}' to '{p.Name}'.";
            NewName = "";
            Reload(p.Name);
        }
        catch (Exception ex) when (ex is ProfileException or IOException) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasUserSelection))]
    private void Delete()
    {
        if (Selected is null) return;
        if (!Dialogs.Confirm("Delete profile", $"Delete the custom profile '{Selected.Name}'? Its file is removed and this cannot be undone.", "DELETE", true)) return;
        try
        {
            var name = Selected.Name;
            Host.Profiles.Delete(name);
            Host.OnProfileDeleted(name);
            Status = $"Deleted '{name}'." + (name == Host.Settings.ActiveProfile ? " Its settings stay active until you load another profile." : "");
            Reload();
        }
        catch (Exception ex) when (ex is ProfileException or IOException) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Startup()
    {
        if (Selected is null) return;
        try
        {
            var clear = Selected.IsStartup;
            Host.SetStartupProfile(clear ? null : Selected.Name);
            Status = clear ? "Startup profile cleared: the last session is restored at launch." : $"'{Selected.Name}' loads at launch (effects still never start automatically).";
            Reload(Selected.Name);
        }
        catch (ProfileException ex) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Export()
    {
        if (Selected is null) return;
        var dlg = new SaveFileDialog { FileName = Selected.Name + ".cyberprofile.json", Filter = "CYBERPSYCHOSIS profile (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try { Host.Profiles.Export(Selected.Name, dlg.FileName); Status = $"Exported to {dlg.FileName}."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileException) { Status = ex.Message; }
    }

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog { Filter = "CYBERPSYCHOSIS profile (*.json)|*.json|All files (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var p = Host.Profiles.Import(dlg.FileName);
            Status = $"Imported '{p.Name}' as a custom profile. Select it and press LOAD to use it.";
            Reload(p.Name);
        }
        catch (Exception ex) when (ex is ProfileException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Status = "Import failed: " + ex.Message;
            Log.Warn($"Profile import failed: {ex}");
        }
    }

    public override void OnNavigatedTo() => Reload();
    public override void OnSettingsReplaced() => Reload();
    public override void Refresh()
    {
        if (Host.Settings.ProfileModified != _lastModified) { _lastModified = Host.Settings.ProfileModified; OnPropertyChanged(nameof(ActiveState)); }
    }
}

// ============================================================== DISPLAYS & APPEARANCE
public sealed partial class MonitorItem : ObservableObject
{
    private readonly ApplicationHost _host;
    public MonitorItem(ApplicationHost host, MonitorDescriptor m, int index) { _host = host; Monitor = m; Index = index; }
    public MonitorDescriptor Monitor { get; }
    public int Index { get; }
    public string Label => Monitor.DisplayLabel(Index);
    public string Detail => $"{Monitor.DeviceName}   ORIGIN {Monitor.Bounds.Left},{Monitor.Bounds.Top}   DPI {Monitor.Dpi}";
    public bool Enabled
    {
        get => !_host.Settings.Global.Display.DisabledMonitors.Contains(Monitor.DeviceName);
        set
        {
            var list = _host.Settings.Global.Display.DisabledMonitors;
            list.RemoveAll(d => d == Monitor.DeviceName);
            if (!value) list.Add(Monitor.DeviceName);
            _host.OnGlobalChanged();
            OnPropertyChanged();
        }
    }
}

public sealed record PaletteOption(string Name, string Primary, string Secondary);

public sealed partial class DisplaysViewModel : PageViewModel
{
    public DisplaysViewModel(ApplicationHost host) : base(host) { RefreshMonitors(); }
    public override string Title => "DISPLAY";
    public override string Subtitle => "Which displays receive effects, how effects follow windows, and game mode.";
    /// <summary>Game mode rules, shown on this page in Advanced Mode.</summary>
    public GamingModeViewModel? Gaming { get; init; }
    public override void Refresh()
    {
        base.Refresh();
        Gaming?.Refresh();
        OnPropertyChanged(nameof(CaptureVisibility));
        OnPropertyChanged(nameof(StreamingStatus));
        OnPropertyChanged(nameof(StreamViewEnabled)); // closing the Stream View window turns it off
    }

    // ---- Streaming (docs/SCREEN_SHARING.md). Simple Mode: the switch, the status and the test. Advanced: Stream View.
    public string CaptureVisibility => Host.Overlay.CaptureVisibility;
    public string StreamingStatus => StreamingDiagnostics.StatusLine(StreamingSnapshotNow());

    public bool ShowEffectsInScreenShares
    {
        get => Host.Settings.Global.Display.ShowEffectsInScreenShares;
        set
        {
            Host.Settings.Global.Display.ShowEffectsInScreenShares = value;
            Host.OnGlobalChanged();
            OnPropertyChanged();
            OnPropertyChanged(nameof(StreamViewEnabled));
            OnPropertyChanged(nameof(StreamingStatus));
        }
    }

    /// <summary>Advanced "capture compatibility mode": also open the Stream View window for application-window shares.</summary>
    public bool StreamViewEnabled
    {
        get => Host.Settings.Global.Display is { ShowEffectsInScreenShares: true, StreamingMode: StreamingMode.StreamView };
        set
        {
            var d = Host.Settings.Global.Display;
            // The Stream View copies a display, so it uses the same explicit capture permission as Live Screen.
            if (value && !Host.Settings.Global.FrameSource.LiveConsent && Host.FrameSources?.AskLiveConsent() != true)
            {
                OnPropertyChanged();
                return;
            }
            d.StreamingMode = value ? StreamingMode.StreamView : StreamingMode.EntireScreen;
            if (value) d.ShowEffectsInScreenShares = true;
            Host.OnGlobalChanged();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowEffectsInScreenShares));
            OnPropertyChanged(nameof(StreamingStatus));
        }
    }

    public IReadOnlyList<KeyValuePair<string, string>> StreamViewDisplays
    {
        get
        {
            var list = new List<KeyValuePair<string, string>> { new("", "Primary display") };
            var mons = Platform.Windows.Monitors.Enumerate();
            for (var i = 0; i < mons.Count; i++) list.Add(new(mons[i].DeviceName, mons[i].DisplayLabel(i)));
            return list;
        }
    }

    public string StreamViewDisplay
    {
        get => Host.Settings.Global.Display.StreamViewDisplay;
        set { Host.Settings.Global.Display.StreamViewDisplay = value ?? ""; Host.OnGlobalChanged(); OnPropertyChanged(); }
    }

    [ObservableProperty] private string? _streamingTestResult;

    /// <summary>Counters from the running overlay, or the settings-only view when nothing runs.</summary>
    private StreamingSnapshot StreamingSnapshotNow()
    {
        var live = Host.Overlay.Streaming;
        if (live.OverlayRunning) return live;
        var g = Host.Settings.Global;
        var plan = StreamingPlan.From(g.Display, g.FrameSource, Host.Overlay.PickedCaptureItem is not null);
        return new StreamingSnapshot { SettingOn = g.Display.ShowEffectsInScreenShares, Mode = g.Display.StreamingMode, StreamViewBlocker = plan.StreamViewBlocker };
    }

    /// <summary>
    /// Test Streaming Compatibility: reports each verification level separately from the running overlay's counters.
    /// It never reads the screen; levels 3 and 4 need the capture probe and a real Discord viewer.
    /// </summary>
    [RelayCommand]
    private void TestStreaming()
    {
        var checks = StreamingDiagnostics.Evaluate(StreamingSnapshotNow());
        StreamingTestResult = StreamingDiagnostics.Summary(checks)
            + "\n\nTo confirm level 4: start effects, share in Discord, and ask a viewer (or a second Discord account on another device) whether the glitches appear.";
        Log.Info("Streaming test:\n" + StreamingTestResult);
    }

    public ObservableCollection<MonitorItem> Monitors { get; } = new();

    public bool TrackWindows
    {
        get => Host.Settings.Global.Display.TrackWindows;
        set { Host.Settings.Global.Display.TrackWindows = value; Host.OnGlobalChanged(); OnPropertyChanged(); }
    }

    public IReadOnlyList<PaletteOption> Palettes => PaletteOptions;

    /// <summary>Colour palettes shared by the Effects library (where they are applied) and this page.</summary>
    public static IReadOnlyList<PaletteOption> PaletteOptions { get; } =
    [
        new("Crimson / Cyan (default)", "#FF2A4D", "#29F3FF"),
        new("Arterial", "#FF1E3C", "#7A0018"),
        new("Ice Signal", "#29F3FF", "#2A8CFF"),
        new("Toxic", "#39FF88", "#F2FF49"),
        new("Violet Static", "#C03BFF", "#29F3FF"),
        new("Amber Terminal", "#FFB13B", "#FF2A4D"),
        new("Monochrome", "#FFFFFF", "#9AA0AA"),
    ];

    [ObservableProperty] private string _status = "";

    [RelayCommand]
    private void RefreshMonitors()
    {
        Monitors.Clear();
        var list = Platform.Windows.Monitors.Enumerate();
        for (var i = 0; i < list.Count; i++) Monitors.Add(new MonitorItem(Host, list[i], i));
    }

    [RelayCommand]
    private void ApplyPalette(PaletteOption p)
    {
        ApplyPaletteTo(Host, p);
        Status = $"Applied '{p.Name}' to all effects. Individual colours can still be changed in the Effects library.";
    }

    /// <summary>Writes a palette into the primary/secondary colours of every effect in the visual profile.</summary>
    public static void ApplyPaletteTo(ApplicationHost host, PaletteOption p)
    {
        foreach (var (id, s) in host.Settings.Experience.Effects)
        {
            var meta = host.Registry.Find(id)?.Metadata;
            if (meta?.Find(ParamKeys.PrimaryColor) is not null) s.Colors[ParamKeys.PrimaryColor] = p.Primary;
            if (meta?.Find(ParamKeys.SecondaryColor) is not null) s.Colors[ParamKeys.SecondaryColor] = p.Secondary;
        }
        host.OnExperienceChanged();
    }

    public override void OnNavigatedTo() { RefreshMonitors(); base.OnNavigatedTo(); }
}

// ============================================================== PERFORMANCE
public sealed partial class PerformanceViewModel : PageViewModel
{
    public PerformanceViewModel(ApplicationHost host) : base(host) { }
    public override string Title => "PERFORMANCE";
    public override string Subtitle => "Rendering quality, frame rate and live renderer metrics. Quality never changes intensity.";
    /// <summary>Graphics quality, shown at the top of this page.</summary>
    public GraphicsQualityViewModel? Graphics { get; init; }
    public override void OnNavigatedTo() { Graphics?.OnNavigatedTo(); base.OnNavigatedTo(); }

    private PerformanceSettings Perf => Host.Settings.Global.Performance;

    public double FpsCap { get => Perf.FpsCap; set { Perf.FpsCap = (int)Math.Clamp(Math.Round(value), 15, 144); Changed(); } }
    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Host.OnGlobalChanged();
        OnPropertyChanged(name);
    }
    public bool ReducedMotion
    {
        get => Host.Settings.Global.Safety.ReducedMotion;
        set { Host.Settings.Global.Safety.ReducedMotion = value; Host.OnGlobalChanged(); OnPropertyChanged(); }
    }

    [RelayCommand] private void SetFps(string fps) => FpsCap = double.Parse(fps, System.Globalization.CultureInfo.InvariantCulture);

    private PerformanceSnapshot P => Host.Overlay.Performance;
    public string Fps => Host.Overlay.IsRunning ? (P.Idle ? "IDLE (0 frames — nothing to draw)" : $"{P.Fps:0.0}") : "OVERLAY OFFLINE";
    public string FrameMs => Host.Overlay.IsRunning && !P.Idle ? $"{P.CpuFrameMs:0.000} ms" : "—";
    public string QualityNow
    {
        get
        {
            if (!Host.Overlay.IsRunning) return "—";
            var q = P.Quality;
            var text = $"{RenderQuality.TierName(q.Tier)}  ·  render {q.RenderScale * 100:0}%  ·  AA {(q.AaSamples > 1 ? q.AaSamples + "×" : "off")}";
            if (q.AdaptiveLevel == 0) return text;
            text += $"  ·  ADAPTIVE STEP {q.AdaptiveLevel}/{RenderQuality.MaxAdaptiveLevel}";
            return q.DensityFactor < 1 ? text + $"  ·  EFFECT DENSITY REDUCED TO {q.DensityFactor * 100:0}%" : text;
        }
    }
    public string Quads => Host.Overlay.IsRunning ? P.QuadsLastFrame.ToString() : "—";
    public string Adapter => string.IsNullOrEmpty(P.Adapter) ? "Not initialised (starts with effects)" : P.Adapter + (P.SoftwareRenderer ? "  — WARP software fallback" : "");

    public override void Refresh()
    {
        OnPropertyChanged(nameof(Fps));
        OnPropertyChanged(nameof(FrameMs));
        OnPropertyChanged(nameof(QualityNow));
        OnPropertyChanged(nameof(Quads));
        OnPropertyChanged(nameof(Adapter));
        Graphics?.Refresh();
    }
}


// ============================================================== SETTINGS
public sealed partial class SettingsViewModel : PageViewModel
{
    public SettingsViewModel(ApplicationHost host) : base(host)
    {
        _candidateHotkey = host.Settings.Global.EmergencyHotkey.Clone();
        _candidatePauseHotkey = host.Settings.Global.PauseHotkey.Clone();
        Duration = new SessionDurationViewModel(host);
    }
    public override string Title => "SETTINGS";
    public override string Subtitle => "General preferences: startup, tray and the interface mode.";

    // ---- Links to other pages (Hotkeys shows the Sandevistan hotkey, which lives with its controls)
    private SandevistanViewModel? _sandevistan;
    private Action<string>? _navigate;
    public void Attach(SandevistanViewModel sandevistan, Action<string> navigate) { _sandevistan = sandevistan; _navigate = navigate; }
    public string SandevistanHotkeyText => _sandevistan?.HotkeyText ?? "—";
    [RelayCommand] private void Go(string key) => _navigate?.Invoke(key);

    public string VersionText => "Version " + (System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(SettingsViewModel).Assembly)?.InformationalVersion ?? "?");
    public string StartupProfileText => string.IsNullOrWhiteSpace(G.General.StartupProfile)
        ? "At launch the last session's settings are restored. Choose a launch profile on the Profiles page."
        : $"At launch '{G.General.StartupProfile}' is loaded (Profiles page). Effects never start automatically.";

    public SessionDurationViewModel Duration { get; }
    public override void Refresh() { base.Refresh(); Duration.Refresh(); }

    private GlobalSettings G => Host.Settings.Global;

    public IReadOnlyList<string> LegacyAudioNames => Host.LegacyAudioProfiles().Select(p => p.Name).ToArray();
    [ObservableProperty] private string? _selectedLegacyAudio;
    [RelayCommand] private void AdoptAudio()
    {
        if (SelectedLegacyAudio is { } name && Host.AdoptLegacyAudio(name)) Status = $"Global audio now uses the preferences from {name}.";
    }
    public string? MigrationReport => Host.MigrationReportPath;
    [RelayCommand] private void OpenMigrationReport()
    {
        if (MigrationReport is { } path && System.IO.File.Exists(path))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }

    public bool LaunchAtStartup
    {
        get => G.General.LaunchAtStartup;
        set
        {
            try { Host.SetLaunchAtStartup(value); Status = value ? "CYBERPSYCHOSIS will start (minimised, effects off) when you sign in." : "Launch at startup disabled."; }
            catch (Exception ex) { Status = "Could not change startup registration: " + ex.Message; }
            OnPropertyChanged();
        }
    }
    public bool CloseToTray { get => G.General.CloseToTray; set { G.General.CloseToTray = value; Host.OnGlobalChanged(); OnPropertyChanged(); } }
    public bool StartMinimized { get => G.General.StartMinimized; set { G.General.StartMinimized = value; Host.OnGlobalChanged(); OnPropertyChanged(); } }
    public bool ShowTrayNotifications { get => G.General.ShowTrayNotifications; set { G.General.ShowTrayNotifications = value; Host.OnGlobalChanged(); OnPropertyChanged(); } }

    // Emergency hotkey
    [ObservableProperty] private HotkeySettings _candidateHotkey;
    public string ActiveHotkey => Host.ActiveHotkey?.ToString() ?? "NONE REGISTERED";
    [RelayCommand]
    private void ApplyHotkey()
    {
        if (Host.SetHotkey(CandidateHotkey)) HotkeyStatus = $"Emergency stop is now {CandidateHotkey}.";
        else HotkeyStatus = $"{CandidateHotkey} is unavailable (used by another app or reserved). The previous hotkey stays active.";
        OnPropertyChanged(nameof(ActiveHotkey));
    }
    [RelayCommand]
    private void RestoreDefaultHotkey()
    {
        CandidateHotkey = new HotkeySettings();
        ApplyHotkey();
    }
    [ObservableProperty] private string _hotkeyStatus = "";

    // Pause hotkey
    [ObservableProperty] private HotkeySettings _candidatePauseHotkey;
    public string ActivePauseHotkey => Host.ActivePauseHotkey?.ToString() ?? "NONE REGISTERED";
    [RelayCommand]
    private void ApplyPauseHotkey()
    {
        if (CandidatePauseHotkey.ToString() == (Host.ActiveHotkey?.ToString() ?? ""))
            PauseHotkeyStatus = "That combination is the emergency stop. Choose a different one.";
        else if (Host.SetPauseHotkey(CandidatePauseHotkey)) PauseHotkeyStatus = $"Pause/resume is now {CandidatePauseHotkey}.";
        else PauseHotkeyStatus = $"{CandidatePauseHotkey} is unavailable. The previous pause hotkey stays active.";
        OnPropertyChanged(nameof(ActivePauseHotkey));
    }
    [ObservableProperty] private string _pauseHotkeyStatus = "";

    // Safety
    public bool ReducedMotion { get => G.Safety.ReducedMotion; set { G.Safety.ReducedMotion = value; Host.OnGlobalChanged(); OnPropertyChanged(); } }
    public double MaxLargeAreaOpacity { get => G.Safety.MaxLargeAreaOpacity * 100; set { G.Safety.MaxLargeAreaOpacity = Math.Clamp(value / 100, 0.05, 0.5); Host.OnGlobalChanged(); OnPropertyChanged(); } }
    public double MaxFlashesPerSecond { get => G.Safety.MaxFlashesPerSecond; set { G.Safety.MaxFlashesPerSecond = Math.Clamp(Math.Round(value), 0, 3); Host.OnGlobalChanged(); OnPropertyChanged(); } }
    public bool AllowScreenWide { get => G.Safety.AllowScreenWideEffects; set { G.Safety.AllowScreenWideEffects = value; Host.OnGlobalChanged(); OnPropertyChanged(); } }

    // Data
    [ObservableProperty] private string _status = "";
    public string DataFolder => AppPaths.Root;
    [RelayCommand]
    private void ExportSettings()
    {
        var dlg = new SaveFileDialog { FileName = "cyberpsychosis-settings.json", Filter = "Settings (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try { Host.ExportSettings(dlg.FileName); Status = "Settings exported."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = ex.Message; }
    }
    [RelayCommand]
    private void ImportSettings()
    {
        var dlg = new OpenFileDialog { Filter = "Settings (*.json)|*.json|All files (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try { Host.ImportSettings(dlg.FileName); Status = "Settings imported and applied."; CandidateHotkey = G.EmergencyHotkey.Clone(); OnPropertyChanged(string.Empty); }
        catch (Exception ex) { Status = "Import failed: " + ex.Message; }
    }
    [RelayCommand]
    private void ResetAllEffects()
    {
        if (!Dialogs.Confirm("Reset all effects", "Restore every effect to its default settings?", "RESET", true)) return;
        Host.ResetAllEffects();
        Status = "All effects reset to defaults.";
    }
    [RelayCommand]
    private void ResetEverything()
    {
        if (!Dialogs.Confirm("Reset everything", "Restore all settings to defaults (the emergency hotkey and startup choice are kept)? Saved profiles are not deleted.", "RESET EVERYTHING", true)) return;
        Host.ResetEverything();
        Status = "All settings reset.";
        OnPropertyChanged(string.Empty);
    }
    [RelayCommand]
    private void OpenDataFolder()
    {
        Directory.CreateDirectory(AppPaths.Root);
        Process.Start(new ProcessStartInfo { FileName = AppPaths.Root, UseShellExecute = true });
    }

    // Diagnostics
    public string LogFile => Log.CurrentFile ?? "(in-memory only)";
    public string RecentLog => string.Join(Environment.NewLine, Log.GetRecent().TakeLast(80));
    [RelayCommand]
    private void CopyDiagnostics()
    {
        var p = Host.Overlay.Performance;
        var text = $"CYBERPSYCHOSIS {typeof(SettingsViewModel).Assembly.GetName().Version}\n" +
                   $"OS: {Environment.OSVersion}\n.NET: {Environment.Version}\n" +
                   $"Overlay: {Host.Overlay.State} on {p.Displays} display(s), adapter '{p.Adapter}', software={p.SoftwareRenderer}\n" +
                   $"Hotkey: {ActiveHotkey}\nDisplays: {string.Join("; ", Platform.Windows.Monitors.Enumerate().Select((m, i) => m.DisplayLabel(i)))}\n\n" + RecentLog;
        System.Windows.Clipboard.SetText(text);
        Status = "Diagnostics copied to the clipboard (no screen content or personal data included).";
    }

    public override void OnNavigatedTo()
    {
        CandidateHotkey = G.EmergencyHotkey.Clone();
        Duration.OnSettingsReplaced();
        base.OnNavigatedTo();
    }
}
