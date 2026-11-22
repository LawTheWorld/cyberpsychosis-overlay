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
    public string TierText => $"TIER {Tier}";
    public string Summary => $"MASTER {Profile.Experience.MasterIntensity * 100:0}%  ·  MAX {Profile.Experience.MaxSimultaneousEffects}  ·  EVENTS L{Profile.Experience.Events.Complexity}";
    public bool IsSignature => Profile.Name == BuiltInPresets.Cyberpsycho;
    [ObservableProperty] private bool _isActive;
}

public sealed partial class DashboardViewModel : PageViewModel
{
    public DashboardViewModel(ApplicationHost host) : base(host)
    {
        var tier = 1;
        foreach (var p in host.Profiles.GetBuiltIns()) Presets.Add(new PresetCard(p, tier++));
        UpdatePresetSelection();
    }

    public ObservableCollection<PresetCard> Presets { get; } = new();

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
    }

    public bool IsPaused => Host.IsPaused;
    public string PauseText => Host.IsPaused ? "RESUME" : "PAUSE";
    public string PauseHint => Host.ActivePauseHotkey?.ToString() ?? "NO HOTKEY";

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
            return string.Join("  ·  ", ids.Select(id => Host.Registry.Find(id)?.Metadata.Name.ToUpperInvariant() ?? id));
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
    public ProfileItem(Profile p, bool active)
    {
        Profile = p;
        IsActive = active;
    }
    public Profile Profile { get; }
    public string Name => Profile.Name;
    public string Description => string.IsNullOrWhiteSpace(Profile.Description) ? "User profile" : Profile.Description;
    public bool BuiltIn => Profile.BuiltIn;
    public bool IsActive { get; }
    public string Badge => BuiltIn ? "PRESET" : "USER";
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
            return $"MASTER {e.MasterIntensity * 100:0}%  ·  FREQ {e.MasterFrequency * 100:0}%  ·  {mode}  ·  {e.Effects.Count(x => x.Value.Enabled)} EFFECTS  ·  MAX {e.MaxSimultaneousEffects}";
        }
    }
    public bool HighIntensity => BuiltInPresets.IsHighIntensity(Profile.Experience);
}

public sealed partial class ProfilesViewModel : PageViewModel
{
    public ProfilesViewModel(ApplicationHost host) : base(host) { Reload(); }
    public override string Title => "PROFILES";
    public override string Subtitle => "Presets store enabled effects, strengths, timing, colours, master controls, instability and audio preferences.";

    public ObservableCollection<ProfileItem> Items { get; } = new();
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(RenameCommand), nameof(OverwriteCommand))] private ProfileItem? _selected;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _status = "";

    public string ActiveText => Host.Settings.ActiveProfile + (Host.Settings.ProfileModified ? " (modified — save it to keep the changes as a profile)" : "");

    private void Reload(string? select = null)
    {
        var keep = select ?? Selected?.Name;
        Items.Clear();
        foreach (var p in Host.Profiles.GetAll()) Items.Add(new ProfileItem(p, p.Name == Host.Settings.ActiveProfile));
        Selected = Items.FirstOrDefault(i => i.Name == keep) ?? Items.FirstOrDefault(i => i.IsActive) ?? Items.FirstOrDefault();
        OnPropertyChanged(nameof(ActiveText));
    }

    private bool HasUserSelection => Selected is { BuiltIn: false };

    [RelayCommand]
    private void Apply()
    {
        if (Selected is null) return;
        if (Selected.HighIntensity && !Dialogs.Confirm("High-intensity preset",
                $"'{Selected.Name}' produces dense, strong visual disruption. Photosensitivity safety limits still apply. Apply it?", "APPLY", true))
            return;
        Host.ApplyProfile(Selected.Profile);
        Status = $"Applied '{Selected.Name}'.";
        Reload(Selected.Name);
    }

    [RelayCommand]
    private void SaveCurrentAs()
    {
        try
        {
            var name = string.IsNullOrWhiteSpace(NewName) ? Host.Profiles.UniqueName("My Profile") : NewName;
            if (Host.Profiles.Find(name) is { BuiltIn: false } &&
                !Dialogs.Confirm("Overwrite profile", $"A profile named '{name}' exists. Overwrite it with the current settings?", "OVERWRITE"))
                return;
            var p = Host.Profiles.Save(name, "Saved " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Host.Settings.Experience);
            Host.Settings.ActiveProfile = p.Name;
            Host.Settings.ProfileModified = false;
            Host.SaveNow();
            Status = $"Saved current settings as '{p.Name}'.";
            NewName = "";
            Reload(p.Name);
        }
        catch (ProfileException ex) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasUserSelection))]
    private void Overwrite()
    {
        if (Selected is null || Selected.BuiltIn) return;
        if (!Dialogs.Confirm("Update profile", $"Replace '{Selected.Name}' with the current settings?", "UPDATE")) return;
        try
        {
            Host.Profiles.Save(Selected.Name, Selected.Profile.Description, Host.Settings.Experience);
            Host.Settings.ActiveProfile = Selected.Name;
            Host.Settings.ProfileModified = false;
            Host.SaveNow();
            Status = $"Updated '{Selected.Name}'.";
            Reload(Selected.Name);
        }
        catch (ProfileException ex) { Status = ex.Message; }
    }

    [RelayCommand]
    private void Duplicate()
    {
        if (Selected is null) return;
        try
        {
            var p = Host.Profiles.Duplicate(Selected.Name, string.IsNullOrWhiteSpace(NewName) ? null : NewName);
            Status = $"Duplicated as '{p.Name}'.";
            NewName = "";
            Reload(p.Name);
        }
        catch (ProfileException ex) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasUserSelection))]
    private void Rename()
    {
        if (Selected is null) return;
        try
        {
            var old = Selected.Name;
            var p = Host.Profiles.Rename(old, NewName);
            if (Host.Settings.ActiveProfile == old) { Host.Settings.ActiveProfile = p.Name; Host.SaveNow(); }
            Status = $"Renamed '{old}' to '{p.Name}'.";
            NewName = "";
            Reload(p.Name);
        }
        catch (ProfileException ex) { Status = ex.Message; }
    }

    [RelayCommand(CanExecute = nameof(HasUserSelection))]
    private void Delete()
    {
        if (Selected is null) return;
        if (!Dialogs.Confirm("Delete profile", $"Delete the profile '{Selected.Name}'? Its file is removed and this cannot be undone.", "DELETE", true)) return;
        try
        {
            Host.Profiles.Delete(Selected.Name);
            Status = $"Deleted '{Selected.Name}'.";
            Reload();
        }
        catch (Exception ex) when (ex is ProfileException or IOException) { Status = ex.Message; }
    }

    [RelayCommand]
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
            Status = $"Imported '{p.Name}'. Select it and press APPLY to use it.";
            Reload(p.Name);
        }
        catch (Exception ex) { Status = "Import failed: " + ex.Message; Log.Warn($"Profile import failed: {ex}"); }
    }

    public override void OnNavigatedTo() => Reload();
    public override void OnSettingsReplaced() => Reload();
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
    public override string Title => "APPEARANCE & DISPLAYS";
    public override string Subtitle => "Which displays receive effects, and the colour language of every effect.";

    public ObservableCollection<MonitorItem> Monitors { get; } = new();

    public bool TrackWindows
    {
        get => Host.Settings.Global.Display.TrackWindows;
        set { Host.Settings.Global.Display.TrackWindows = value; Host.OnGlobalChanged(); OnPropertyChanged(); }
    }

    public IReadOnlyList<PaletteOption> Palettes { get; } =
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
        foreach (var (id, s) in Host.Settings.Experience.Effects)
        {
            var meta = Host.Registry.Find(id)?.Metadata;
            if (meta?.Find(ParamKeys.PrimaryColor) is not null) s.Colors[ParamKeys.PrimaryColor] = p.Primary;
            if (meta?.Find(ParamKeys.SecondaryColor) is not null) s.Colors[ParamKeys.SecondaryColor] = p.Secondary;
        }
        Host.OnExperienceChanged();
        Status = $"Applied '{p.Name}' to all effects. Individual colours can still be changed in the Effects Library.";
    }

    public override void OnNavigatedTo() { RefreshMonitors(); base.OnNavigatedTo(); }
}

// ============================================================== PERFORMANCE
public sealed partial class PerformanceViewModel : PageViewModel
{
    public PerformanceViewModel(ApplicationHost host) : base(host) { }
    public override string Title => "GRAPHICS & PERFORMANCE";
    public override string Subtitle => "Visual quality (rendering fidelity — independent of intensity), frame rate and adaptive quality.";

    private PerformanceSettings Perf => Host.Settings.Global.Performance;

    public double FpsCap { get => Perf.FpsCap; set { Perf.FpsCap = (int)Math.Clamp(Math.Round(value), 15, 144); Changed(); } }
    public bool AutoQuality { get => Perf.AutoQuality; set { Perf.AutoQuality = value; Changed(); } }

    /// <summary>Visual Quality slider 0–100. Changes rendering fidelity only; never effect strength or frequency.</summary>
    public double VisualQuality { get => Perf.VisualQuality; set { Perf.VisualQuality = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public string TierText => RenderQuality.TierName(RenderQuality.TierOf(Perf.VisualQuality));
    public string ResolvedText
    {
        get
        {
            var q = RenderQuality.Resolve(Perf);
            return $"RENDER {q.RenderScale * 100:0}% · AA {(q.AaSamples > 1 ? q.AaSamples + "×" : "OFF")} · EDGE AA {(q.EdgeAa ? "ON" : "OFF")} · GRAIN {q.Grain * 100:0}% · "
                 + $"DITHER {(q.Dither ? "ON" : "OFF")} · DETAIL {q.Detail * 100:0}% · TEMPORAL {q.Temporal * 100:0}%";
        }
    }

    // ---- Advanced graphics (replace the values derived from the slider)
    public bool AdvancedGraphics
    {
        get => Perf.AdvancedGraphics;
        set
        {
            if (value && !Perf.AdvancedGraphics)
            {
                // Start the overrides from what the slider currently produces, so enabling changes nothing visible.
                var q = RenderQuality.FromSlider(Perf.VisualQuality);
                Perf.RenderScale = Math.Round(q.RenderScale * 20) / 20;
                Perf.AntiAliasing = (AntiAliasingMode)q.AaSamples;
                Perf.ShaderQuality = Math.Round(q.Grain * 100);
                Perf.ParticleDetail = Math.Round((q.Detail - 0.4) / 0.6 * 100);
                Perf.TemporalQuality = Math.Round((q.Temporal - 0.3) / 0.7 * 100);
                Perf.Dither = q.Dither;
            }
            Perf.AdvancedGraphics = value;
            Changed();
            OnPropertyChanged(nameof(RenderScale)); OnPropertyChanged(nameof(AntiAliasing)); OnPropertyChanged(nameof(ShaderQuality));
            OnPropertyChanged(nameof(ParticleDetail)); OnPropertyChanged(nameof(TemporalQuality)); OnPropertyChanged(nameof(Dither));
        }
    }
    public double RenderScale { get => Perf.RenderScale * 100; set { Perf.RenderScale = Math.Clamp(Math.Round(value / 5) * 5 / 100, 0.5, 1); Changed(); } }
    public IReadOnlyList<AntiAliasingMode> AntiAliasingModes { get; } = Enum.GetValues<AntiAliasingMode>();
    public AntiAliasingMode AntiAliasing { get => Perf.AntiAliasing; set { Perf.AntiAliasing = value; Changed(); } }
    public double ShaderQuality { get => Perf.ShaderQuality; set { Perf.ShaderQuality = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public double ParticleDetail { get => Perf.ParticleDetail; set { Perf.ParticleDetail = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public double TemporalQuality { get => Perf.TemporalQuality; set { Perf.TemporalQuality = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public bool Dither { get => Perf.Dither; set { Perf.Dither = value; Changed(); } }

    [RelayCommand] private void SetQuality(string q) => VisualQuality = double.Parse(q, System.Globalization.CultureInfo.InvariantCulture);

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Host.OnGlobalChanged();
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(TierText));
        OnPropertyChanged(nameof(ResolvedText));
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
    }
}

// ============================================================== AUDIO (not implemented yet)
public sealed class AudioViewModel(ApplicationHost host) : PageViewModel(host)
{
    public override string Title => "AUDIO";
    public override string Subtitle => "Optional original sound design — scheduled for Phase 8.";
}

// ============================================================== SETTINGS
public sealed partial class SettingsViewModel : PageViewModel
{
    public SettingsViewModel(ApplicationHost host) : base(host)
    {
        _candidateHotkey = host.Settings.Global.EmergencyHotkey.Clone();
        _candidatePauseHotkey = host.Settings.Global.PauseHotkey.Clone();
    }
    public override string Title => "SETTINGS";
    public override string Subtitle => "Startup, emergency stop, safety and accessibility, data and diagnostics.";

    private GlobalSettings G => Host.Settings.Global;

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
    public double SessionLimitMinutes { get => G.Safety.SessionLimitMinutes; set { G.Safety.SessionLimitMinutes = Math.Clamp(Math.Round(value / 5) * 5, 0, 480); Host.OnGlobalChanged(); OnPropertyChanged(); OnPropertyChanged(nameof(SessionLimitText)); } }
    public string SessionLimitText => G.Safety.SessionLimitMinutes <= 0 ? "OFF" : $"{G.Safety.SessionLimitMinutes:0} MIN";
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
        base.OnNavigatedTo();
    }
}
