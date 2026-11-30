using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Effects.Sandevistan;
using Cyberpsychosis.Core.Sandevistan;
using Cyberpsychosis.Overlay;
using Cyberpsychosis.Platform.Windows;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// Owns the application's long-lived services and lifecycle: settings, presets, the effect engine, the
/// overlay render thread, the emergency hotkey and safe shutdown. All public methods except
/// <see cref="EmergencyStop"/> are called on the UI thread.
/// </summary>
public sealed class ApplicationHost : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly SettingsStore _store = new(AppPaths.SettingsFile, AppPaths.ProfilesDir);
    private readonly DispatcherTimer _saveTimer;
    private GlobalHotkeyService? _hotkeys;
    private GlobalHotkeyService? _pauseHotkey;
    private GlobalHotkeyService? _sandevistanHotkey;
    private int _emergencyInProgress;

    public ApplicationHost(Dispatcher ui)
    {
        _ui = ui;
        _saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => SaveNow(), ui) { IsEnabled = false };
        Registry = EffectRegistry.CreateDefault();
        Profiles = new ProfileManager(AppPaths.ProfilesDir,
            () => BuiltInPresets.Create(Registry).Concat(CreativeProfiles.Create(Registry)).ToList(), Registry.NormalizeExperience);
        Settings = new AppSettings();
        Engine = null!;
        Overlay = null!;
    }

    public EffectRegistry Registry { get; }
    public ProfileManager Profiles { get; }
    public AppSettings Settings { get; private set; }
    public EffectEngine Engine { get; private set; }
    public OverlayManager Overlay { get; private set; }
    /// <summary>Manual Sandevistan state machine (thread-safe). Driven on the render thread by the engine.</summary>
    public SandevistanController Sandevistan { get; } = new();
    /// <summary>Audio engine + device output (off unless enabled in the profile).</summary>
    public AudioService Audio { get; private set; } = null!;
    /// <summary>Custom image + live capture consent for frame-based effects (global, independent of profiles and audio).</summary>
    public FrameSourceService FrameSources { get; private set; } = null!;
    /// <summary>The in-app effect monitor (created by the Effects page); receives the custom image too.</summary>
    public EffectMonitorService? Monitor { get; set; }
    public HotkeySettings? ActiveSandevistanHotkey => _sandevistanHotkey?.Active;
    public HotkeySettings? ActiveHotkey => _hotkeys?.Active;
    public HotkeySettings? ActivePauseHotkey => _pauseHotkey?.Active;
    public bool SessionRequested { get; private set; }
    private bool _sessionConfirmed;
    /// <summary>The session is running but paused: overlays are blank, configuration and instability are preserved.</summary>
    public bool IsPaused => SessionRequested && _paused;
    private bool _paused;
    public string? LastOverlayError { get; private set; }
    public bool IsShuttingDown { get; private set; }

    /// <summary>Session started/stopped (UI thread).</summary>
    public event Action? SessionStateChanged;
    /// <summary>The whole settings object or experience was replaced (profile, import, reset) (UI thread).</summary>
    public event Action? SettingsReplaced;
    /// <summary>User-facing notification (title, message) (UI thread).</summary>
    public event Action<string, string>? Notification;
    /// <summary>Overlay state changed (UI thread).</summary>
    public event Action<OverlayState>? OverlayStateChanged;
    /// <summary>A new engine configuration was published (UI thread).</summary>
    public event Action<EngineConfig>? ConfigPublished;

    public void Initialize()
    {
        Settings = _store.Load();
        var firstRun = Settings.Global.General.FirstRun;
        if (firstRun || Settings.Experience.Effects.Count == 0)
        {
            // Fresh installs: every effect eligible (Full Spectrum = MEDIUM tuning, all effects on).
            Settings.Experience = CreativeProfiles.FreshInstall(Registry);
            Settings.ActiveProfile = CreativeProfiles.FullSpectrum;
            Settings.ProfileModified = false;
        }
        if (firstRun)
        {
            // Respect the Windows "Animation effects" accessibility preference on first launch.
            Settings.Global.Safety.ReducedMotion = !SystemPreferences.ClientAreaAnimationsEnabled();
            Log.Info($"First run. Reduced motion defaulted to {Settings.Global.Safety.ReducedMotion}.");
        }
        if (BuiltInPresets.MigrateLegacyName(Settings.ActiveProfile) is { } migrated)
        {
            // Earlier builds shipped different preset names. Keep the user's settings, relabel them.
            Log.Info($"Migrating legacy preset '{Settings.ActiveProfile}' to '{migrated}'.");
            Settings.ActiveProfile = migrated;
            Settings.ProfileModified = true;
        }
        ApplyStartupProfile();
        Registry.NormalizeExperience(Settings.Experience);
        try { Settings.Global.General.LaunchAtStartup = StartupRegistration.IsEnabled(); }
        catch (Exception ex) { Log.Warn($"Could not read startup registration: {ex.Message}"); }

        Engine = new EffectEngine(Registry, EngineConfig.Build(Settings, Registry));
        Sandevistan.ToggleEndsEarly = Settings.Global.Sandevistan.ToggleEndsEarly;
        Engine.AttachSandevistan(Sandevistan);
        Audio = new AudioService();
        Audio.IntensitySource = () => Engine.LiveIntensity; // the engine's authoritative intensity drives the ambience
        Audio.ApplyGlobal(Settings.Audio.Output, Settings.Audio.AmbientTracks);
        Audio.Apply(Settings.Audio);
        Audio.Player.PreferencesChanged += () => _ui.BeginInvoke(ScheduleSave);
        Audio.Player.Initialize(Settings.Audio.Player);
        _audioFor = Settings.Audio;
        Engine.Audio = Audio;
        ReportAudioMigration();
        Overlay = new OverlayManager(Engine, OverlayOptions.From(Settings.Global));
        Overlay.StateChanged += OnOverlayStateChanged;
        Overlay.StreamViewClosedByUser += () => _ui.BeginInvoke(() =>
        {
            // Closing the window is the off switch: the overlay stays, display shares keep working.
            if (Settings.Global.Display.StreamingMode != StreamingMode.StreamView) return;
            Settings.Global.Display.StreamingMode = StreamingMode.EntireScreen;
            OnGlobalChanged();
            Notification?.Invoke("Stream View closed", "Turn Stream View on again under Settings › Display › Streaming.");
        });
        FrameSources = new FrameSourceService(this);
        _ = FrameSources.ReloadAsync();
        SettingsReplaced += () => _ = FrameSources.ReloadAsync(); // import / reset may change the image path

        _hotkeys = new GlobalHotkeyService();
        _hotkeys.Pressed += () => EmergencyStop("hotkey");
        var active = _hotkeys.Register(Settings.Global.EmergencyHotkey);
        if (active is null)
            _ui.BeginInvoke(() => Notification?.Invoke("Emergency hotkey unavailable",
                "No emergency hotkey could be registered. Use the tray icon or the STOP button to stop effects."));
        else if (active.ToString() != Settings.Global.EmergencyHotkey.ToString())
            _ui.BeginInvoke(() => Notification?.Invoke("Emergency hotkey changed",
                $"{Settings.Global.EmergencyHotkey} is used by another application. Using {active} instead."));
        _pauseHotkey = new GlobalHotkeyService("Pause");
        _pauseHotkey.Pressed += () => _ui.BeginInvoke(TogglePause);
        if (_pauseHotkey.Register(Settings.Global.PauseHotkey, allowFallbacks: false) is null)
            Log.Warn($"Pause hotkey {Settings.Global.PauseHotkey} unavailable; pause stays available in the dashboard and tray.");
        _sandevistanHotkey = new GlobalHotkeyService("Sandevistan");
        _sandevistanHotkey.Pressed += () => _ui.BeginInvoke(ActivateSandevistan);
        RegisterSandevistanHotkey();
        SaveNow();
    }

    /// <summary>
    /// Launch behaviour: with a startup profile set, its saved state replaces the last session's settings;
    /// otherwise the last session (including unsaved edits) is restored as it was. Effects are never started here.
    /// </summary>
    private void ApplyStartupProfile()
    {
        var name = Settings.Global.General.StartupProfile;
        if (string.IsNullOrWhiteSpace(name)) return;
        var p = Profiles.Find(name);
        if (p is null)
        {
            Log.Warn($"Startup profile '{name}' not found; restoring the last session instead.");
            _ui.BeginInvoke(() => Notification?.Invoke("Startup profile missing",
                $"'{name}' no longer exists, so the last session's settings were restored. Choose a new startup profile on the Profiles page."));
            return;
        }
        Settings.ApplyVisualProfile(p.Name, p.Experience);
        Log.Info($"Applied startup profile '{p.Name}'.");
    }

    // ---------------------------------------------------------------- session control

    public void StartEffects()
    {
        if (IsShuttingDown) return;
        FrameSources?.EnsureLiveConsentForStart(); // asks first if an effect uses Live Screen; nothing is captured without it
        LastOverlayError = null;
        SessionRequested = true;
        _paused = false;
        // Engine stats are a snapshot from the last frame; after an auto-stop they still say "limit reached" until
        // the new session's first frame. Ignore them until the engine reports this session as active.
        _sessionConfirmed = false;
        Engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
        Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, GamingActive));
        Overlay.EnsureRunning();
        Audio.SessionStarted();
        Log.Info("Effects started.");
        SessionStateChanged?.Invoke();
    }

    public void StopEffects()
    {
        SessionRequested = false;
        _paused = false;
        Audio.SessionStopped();
        Engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
        if (!Overlay.Stop(TimeSpan.FromMilliseconds(1500))) Escalate("stop");
        Log.Info("Effects stopped.");
        SessionStateChanged?.Invoke();
    }

    public void ToggleEffects()
    {
        if (SessionRequested) StopEffects(); else StartEffects();
    }

    /// <summary>Hides all effects immediately and freezes the session (timers, instability, running instances).</summary>
    public void PauseEffects()
    {
        if (!SessionRequested || IsPaused) return;
        _paused = true;
        Engine.Enqueue(new EngineCommand(EngineCommandKind.Pause));
        Sandevistan.Pause();
        Audio.Pause();
        Overlay.Wake();
        Log.Info("Effects paused.");
        SessionStateChanged?.Invoke();
    }

    /// <summary>Continues the paused session where it left off.</summary>
    public void ResumeEffects()
    {
        if (!SessionRequested || !IsPaused) return;
        _paused = false;
        Engine.Enqueue(new EngineCommand(EngineCommandKind.Resume));
        Sandevistan.Resume();
        Audio.Resume();
        Overlay.EnsureRunning();
        Log.Info("Effects resumed.");
        SessionStateChanged?.Invoke();
    }

    // ---------------------------------------------------------------- Sandevistan

    /// <summary>Hotkey/UI/tray activation. Starts the overlay (like a preview) when the engagement begins.</summary>
    public void ActivateSandevistan()
    {
        if (IsShuttingDown) return;
        var mode = Settings.Experience.SandevistanAuto.Mode;
        if (mode is Core.Sandevistan.SandevistanActivationMode.Automatic or Core.Sandevistan.SandevistanActivationMode.Disabled)
        {
            LastSandevistanMessage = mode == Core.Sandevistan.SandevistanActivationMode.Disabled
                ? "Sandevistan activation is DISABLED in this profile."
                : "Activation mode is AUTOMATIC — manual engage is off. Choose HYBRID to allow both.";
            Log.Info($"Manual Sandevistan request ignored ({mode}).");
            return;
        }
        LastSandevistanMessage = null;
        var r = Sandevistan.RequestActivate();
        if (r == SandevistanRequestResult.Activated)
        {
            Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, GamingActive));
            Overlay.EnsureRunning();
        }
        Log.Info($"Sandevistan activation request: {r}.");
    }

    public void DeactivateSandevistan() => Sandevistan.RequestDeactivate();

    /// <summary>Why the last manual activation was refused by the activation mode (null = it was not).</summary>
    public string? LastSandevistanMessage { get; private set; }

    private void RegisterSandevistanHotkey()
    {
        if (_sandevistanHotkey is null) return;
        var sv = Settings.Global.Sandevistan;
        if (!sv.HotkeyEnabled) { _sandevistanHotkey.Unregister(); return; }
        if (_sandevistanHotkey.Register(sv.Hotkey, allowFallbacks: false) is null)
            Log.Warn($"Sandevistan hotkey {sv.Hotkey} unavailable; activation stays available in the app and tray.");
    }

    /// <summary>Applies Sandevistan hotkey/behaviour changes from the UI.</summary>
    public bool SetSandevistanHotkey(HotkeySettings hk)
    {
        if (_sandevistanHotkey is null) return false;
        if (SandevistanSettings.SameCombination(hk, Settings.Global.EmergencyHotkey) || SandevistanSettings.SameCombination(hk, Settings.Global.PauseHotkey))
            return false;
        if (!Settings.Global.Sandevistan.HotkeyEnabled)
        {
            // Hotkey switched off: remember the combination, register nothing (it is registered when re-enabled).
            Settings.Global.Sandevistan.Hotkey = hk.Clone();
            SaveNow();
            return true;
        }
        var ok = _sandevistanHotkey.RegisterExact(hk);
        if (ok is null) return false;
        Settings.Global.Sandevistan.Hotkey = ok;
        SaveNow();
        return true;
    }

    public void OnSandevistanSettingsChanged()
    {
        Sandevistan.ToggleEndsEarly = Settings.Global.Sandevistan.ToggleEndsEarly;
        RegisterSandevistanHotkey();
        ScheduleSave();
    }

    // ---------------------------------------------------------------- timeline playback

    /// <summary>Plays the timeline. Starts the effects session if needed (an explicit user action).</summary>
    public void TimelinePlay()
    {
        if (IsShuttingDown) return;
        if (!SessionRequested) StartEffects();
        else if (IsPaused) ResumeEffects();
        Engine.Enqueue(new EngineCommand(EngineCommandKind.TimelinePlay));
        Overlay.Wake();
    }

    public void TimelinePause() { Engine.Enqueue(new EngineCommand(EngineCommandKind.TimelinePause)); Overlay.Wake(); }
    public void TimelineStop() { Engine.Enqueue(new EngineCommand(EngineCommandKind.TimelineStop)); Overlay.Wake(); }

    public void TimelineRestart()
    {
        if (!SessionRequested) StartEffects();
        Engine.Enqueue(new EngineCommand(EngineCommandKind.TimelineRestart));
        Overlay.Wake();
    }

    public void TimelineSeek(double seconds) { Engine.Enqueue(new EngineCommand(EngineCommandKind.TimelineSeek, Value: seconds)); Overlay.Wake(); }

    /// <summary>Manual master override: the profile master applies even while the timeline plays.</summary>
    public bool ManualMasterOverride
    {
        get => Engine.ManualMasterOverride;
        set { Engine.ManualMasterOverride = value; Overlay.Wake(); }
    }

    /// <summary>Runs a Cyberpsychosis episode now (session must be active and unpaused).</summary>
    public void TriggerEpisode(string episodeId)
    {
        if (!SessionRequested || IsPaused) return;
        Engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, episodeId));
        Overlay.Wake();
    }

    // ---------------------------------------------------------------- session duration

    /// <summary>Session duration in minutes; 0 = unlimited. Saved globally and applied immediately (also mid-session).</summary>
    public double SessionDurationMinutes
    {
        get => Settings.Global.Safety.SessionLimitMinutes;
        set
        {
            var v = double.IsFinite(value) ? Math.Round(Math.Clamp(value, 0, SafetySettings.MaxSessionMinutes)) : 120;
            if (v == Settings.Global.Safety.SessionLimitMinutes) return;
            Settings.Global.Safety.SessionLimitMinutes = v;
            OnGlobalChanged();
        }
    }

    /// <summary>Remaining session time, or null when unlimited or no session is running.</summary>
    public TimeSpan? SessionRemaining
    {
        get
        {
            var st = Engine.Stats;
            if (!SessionRequested || st.SessionLimitSeconds <= 0) return null;
            return TimeSpan.FromSeconds(Math.Max(0, st.SessionLimitSeconds - st.SessionTimerSeconds));
        }
    }

    /// <summary>Restarts the session timer: the full duration is available again (effects keep running).</summary>
    public void RestartSessionTimer()
    {
        if (!SessionRequested) return;
        Engine.Enqueue(new EngineCommand(EngineCommandKind.ResetSessionTimer));
        Log.Info("Session timer restarted.");
    }

    public void TogglePause()
    {
        if (IsShuttingDown) return;
        if (!SessionRequested) return;
        if (IsPaused) ResumeEffects(); else PauseEffects();
    }

    /// <summary>Runs a coordinated event template right away (session must be active).</summary>
    public void TriggerEvent(string templateId)
    {
        if (!SessionRequested || IsPaused) return;
        Engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEvent, templateId));
        Overlay.Wake();
    }

    /// <summary>
    /// Thread-safe emergency stop (called from the hotkey thread, tray or UI). Removes every overlay
    /// immediately; if the render thread does not exit in time the process terminates itself, which
    /// destroys all overlay windows at the OS level.
    /// </summary>
    public void EmergencyStop(string source)
    {
        if (Interlocked.Exchange(ref _emergencyInProgress, 1) == 1) return;
        try
        {
            Log.Warn($"EMERGENCY STOP ({source}).");
            Audio?.EmergencyStop(); // silent from the next audio block
            Sandevistan.EmergencyStop();
            Engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
            if (!Overlay.Stop(TimeSpan.FromMilliseconds(1500))) Escalate("emergency stop");
            _ui.BeginInvoke(() =>
            {
                SessionRequested = false;
                _paused = false;
                SessionStateChanged?.Invoke();
                Notification?.Invoke("Emergency stop", "All effects were stopped and the overlay was removed.");
            });
        }
        finally
        {
            Interlocked.Exchange(ref _emergencyInProgress, 0);
        }
    }

    private static void Escalate(string what)
    {
        Log.Error($"Render thread did not respond to {what}; terminating the process so no overlay can remain.");
        Log.Shutdown();
        Process.GetCurrentProcess().Kill();
    }

    private void OnOverlayStateChanged(OverlayState s)
    {
        _ui.BeginInvoke(() =>
        {
            if (s == OverlayState.Faulted)
            {
                LastOverlayError = Overlay.LastError;
                if (SessionRequested)
                {
                    SessionRequested = false;
                    Audio.SessionStopped();
                    SessionStateChanged?.Invoke();
                }
                Notification?.Invoke("Overlay stopped after an error", LastOverlayError ?? "See diagnostics for details.");
            }
            OverlayStateChanged?.Invoke(s);
        });
    }

    /// <summary>Called periodically by the UI to reconcile session state (time limit reached etc.).</summary>
    /// <summary>True while Gaming Mode rules apply (mirrors the engine; drives the FPS override and quiet audio).</summary>
    public bool GamingActive { get; private set; }

    public void Poll()
    {
        var gaming = SessionRequested && Engine.Stats.GamingActive;
        if (gaming != GamingActive)
        {
            GamingActive = gaming;
            Log.Info(gaming ? "Gaming Mode rules active (borderless-fullscreen foreground)." : "Gaming Mode rules released.");
            Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, gaming));
            Audio?.Apply(EffectiveAudio());
        }
        if (!SessionRequested) return;
        var st = Engine.Stats;
        if (st.SessionActive) _sessionConfirmed = true;
        if (_sessionConfirmed && st.SessionLimitReached && !st.SessionActive)
        {
            SessionRequested = false;
            Audio?.SessionStopped();
            SessionStateChanged?.Invoke();
            Notification?.Invoke("Session duration reached", "Effects stopped automatically. Change the session duration on the Dashboard or under Settings.");
        }
    }

    // ---------------------------------------------------------------- previews

    public string PreviewDevice
    {
        get
        {
            var mons = Monitors.Enumerate();
            var want = Settings.Global.Display.PreviewMonitor;
            return mons.FirstOrDefault(m => m.DeviceName == want)?.DeviceName ?? mons.FirstOrDefault(m => m.IsPrimary)?.DeviceName ?? "";
        }
    }

    public void Preview(string effectId)
    {
        if (IsShuttingDown) return;
        if (Registry.Find(effectId)?.Metadata.UsesFrameSource == true) FrameSources?.EnsureLiveConsentForStart();
        Engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, effectId, PreviewDevice));
        Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, GamingActive) with { DisabledMonitors = PreviewSafeDisabledMonitors() });
        Overlay.EnsureRunning();
    }

    /// <summary>Make sure the preview display is not excluded, even if it is disabled for sessions.</summary>
    private IReadOnlyCollection<string> PreviewSafeDisabledMonitors()
    {
        var device = PreviewDevice;
        return Settings.Global.Display.DisabledMonitors.Where(d => d != device).ToArray();
    }

    public void StopPreview()
    {
        Engine.Enqueue(new EngineCommand(EngineCommandKind.StopPreview));
        Overlay.Wake();
    }

    // ---------------------------------------------------------------- settings

    /// <summary>Publishes the experience to the engine immediately and schedules a save.</summary>
    public void OnExperienceChanged(bool markModified = true)
    {
        if (markModified) Settings.ProfileModified = true;
        PublishConfig();
        ScheduleSave();
    }

    /// <summary>Custom episode library changed (Episode Studio): republish (the scheduler swaps its library) and save.
    /// Does not mark the profile modified — episodes are shared by every profile.</summary>
    public void OnEpisodesChanged()
    {
        _episodeLibrary = null;
        PublishConfig();
        ScheduleSave();
    }

    /// <summary>
    /// Runs an episode now for preview. Starts the effects session if it is off and resumes a paused one — an explicit
    /// user action, like timeline PLAY. The engine never stacks episodes: a running one is stabilised first.
    /// </summary>
    public void PreviewEpisode(string episodeId)
    {
        if (IsShuttingDown) return;
        if (!SessionRequested) StartEffects();
        else if (IsPaused) ResumeEffects();
        Engine.Enqueue(new EngineCommand(EngineCommandKind.TriggerEpisode, episodeId));
        Overlay.Wake();
    }

    /// <summary>Ends the running episode immediately (quick fades), keeping the session running.</summary>
    public void StabilizeNow()
    {
        Engine.Enqueue(new EngineCommand(EngineCommandKind.CancelEpisode));
        Overlay.Wake();
    }

    public void OnGlobalChanged()
    {
        Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, GamingActive));
        FrameSources?.SettingsChanged();
        PublishConfig();
        ScheduleSave();
    }

    /// <summary>
    /// A global audio preference changed (Audio Studio, dashboard quick audio). Re-applies the audio engine and
    /// debounce-saves. Never marks the visual profile modified and never republishes the visual engine configuration.
    /// </summary>
    public void OnAudioChanged()
    {
        SyncAudioObject();
        Audio?.ApplyGlobal(Settings.Audio.Output, Settings.Audio.AmbientTracks);
        Audio?.Apply(EffectiveAudio());
        ScheduleSave();
        AudioChanged?.Invoke();
    }

    /// <summary>Global audio settings changed (UI thread). Profile switches never raise it.</summary>
    public event Action? AudioChanged;

    private GlobalAudioSettings? _audioFor;

    /// <summary>
    /// The audio object is replaced only by an explicit settings import or a full reset — then the player is re-initialised
    /// once. Profile switches keep the same object, so the song is never reloaded or restarted by them.
    /// </summary>
    private void SyncAudioObject()
    {
        if (ReferenceEquals(_audioFor, Settings.Audio)) return;
        _audioFor = Settings.Audio;
        Audio?.Player.Initialize(Settings.Audio.Player);
    }

    /// <summary>One-time notice + report after the v5 migration moved audio out of the profiles.</summary>
    private void ReportAudioMigration()
    {
        if (_store.LastMigration is not { FromSchema: < 5 } m) return;
        var lines = new List<string>
        {
            $"CYBERPSYCHOSIS settings migration: schema {m.FromSchema} → {m.ToSchema} ({DateTime.Now:yyyy-MM-dd HH:mm}).",
            "Audio settings are now global and no longer change when a visual profile is switched.",
            $"The audio settings of the last active session ('{Settings.ActiveProfile}') became the global audio settings.",
            $"Settings backup: {m.SettingsBackup ?? "(failed — see log)"}",
            $"Profiles backup: {m.ProfilesBackup ?? "(no profile folder)"}",
            "",
        };
        var differing = 0;
        foreach (var p in Profiles.GetUserProfiles())
        {
            if (p.Experience.LegacyAudio is not { } legacy) continue;
            var diff = AudioMigration.Differences(Settings.Audio, legacy);
            if (diff.Count == 0) continue;
            differing++;
            lines.Add($"Profile '{p.Name}' stored different audio (kept in its file and in the backup, not applied):");
            lines.AddRange(diff.Select(d => "  - " + d));
        }
        if (differing == 0) lines.Add("No custom profile stored audio that differs from the global settings.");
        try
        {
            System.IO.Directory.CreateDirectory(AppPaths.BackupsDir);
            var report = System.IO.Path.Combine(AppPaths.BackupsDir, $"audio-migration-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            System.IO.File.WriteAllLines(report, lines);
            MigrationReportPath = report;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Migration report not written: {ex.Message}"); }
        foreach (var l in lines) Log.Info(l);
        _ui.BeginInvoke(() => Notification?.Invoke("Audio settings are now global",
            differing == 0
                ? "Your audio settings now apply to every visual profile. Switching profiles no longer changes them."
                : $"Your last session's audio settings now apply to every profile. {differing} profile(s) had different audio; their values are listed in the migration report (Settings → Data)."));
    }

    /// <summary>Report written by the last audio migration (null = none this run).</summary>
    public string? MigrationReportPath { get; private set; }

    /// <summary>Custom profiles that still carry pre-v0.11 audio in their file (name → settings), for "adopt" in Advanced.</summary>
    public IReadOnlyList<(string Name, GlobalAudioSettings Audio)> LegacyAudioProfiles()
        => Profiles.GetUserProfiles().Where(p => p.Experience.LegacyAudio is not null)
            .Select(p => (p.Name, p.Experience.LegacyAudio!)).ToList();

    /// <summary>Copies a legacy profile's stored audio preferences into the global audio settings (explicit user action).
    /// Output device, playlist state and ambient replacements stay as they are.</summary>
    public bool AdoptLegacyAudio(string profileName)
    {
        var src = LegacyAudioProfiles().FirstOrDefault(p => string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase)).Audio;
        if (src is null) return false;
        var a = src.Clone().Sanitize();
        a.Output = Settings.Audio.Output;
        a.Player = Settings.Audio.Player;
        a.AmbientTracks = Settings.Audio.AmbientTracks;
        a.Reactive = Settings.Audio.Reactive;
        a.Takeover = Settings.Audio.Takeover;
        a.Sandevistan = Settings.Audio.Sandevistan;
        Settings.Audio = a;
        _audioFor = a; // same player preferences object: no player re-initialisation
        OnAudioChanged();
        Log.Info($"Adopted the legacy audio settings of profile '{profileName}' as global audio settings.");
        return true;
    }

    /// <summary>The global audio settings, with quiet mode forced while Gaming Mode asks for it.</summary>
    private GlobalAudioSettings EffectiveAudio()
    {
        var a = Settings.Audio;
        if (!GamingActive || !Settings.Global.Gaming.QuietAudio || a.QuietMode) return a;
        var c = a.Clone();
        c.QuietMode = true;
        return c;
    }

    private IReadOnlyList<Effects.Episodes.EpisodeDefinition>? _episodeLibrary;
    private AppSettings? _episodeLibraryFor;

    private void PublishConfig()
    {
        // The compiled episode library is rebuilt only when episodes change or the settings object is replaced.
        if (_episodeLibrary is null || !ReferenceEquals(_episodeLibraryFor, Settings))
        {
            _episodeLibrary = Effects.Episodes.CustomEpisodeCompiler.Library(Settings.CustomEpisodes);
            _episodeLibraryFor = Settings;
        }
        var cfg = EngineConfig.Build(Settings, Registry, _episodeLibrary);
        Engine.Publish(cfg);
        // Visual configuration only. Audio is global and applied by OnAudioChanged; when the whole settings object was
        // replaced (import / reset) the new audio is applied once here.
        if (!ReferenceEquals(_audioFor, Settings.Audio) && Audio is not null) { SyncAudioObject(); Audio.ApplyGlobal(Settings.Audio.Output, Settings.Audio.AmbientTracks); Audio.Apply(EffectiveAudio()); }
        Overlay.Wake();
        ConfigPublished?.Invoke(cfg);
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Last profile auto-save problem (null when the last attempt succeeded).</summary>
    public string? ProfileSaveError { get; private set; }
    /// <summary>Raised after settings were written (true) or failed (false) (UI thread).</summary>
    public event Action<bool>? Saved;

    public void SaveNow()
    {
        _saveTimer.Stop();
        AutoSaveActiveProfile();
        try { _store.Save(Settings); Saved?.Invoke(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving settings failed", ex);
            Notification?.Invoke("Could not save settings", ex.Message);
            Saved?.Invoke(false);
        }
    }

    /// <summary>True when the active profile is a user (custom) profile that exists on disk.</summary>
    public bool ActiveIsCustom => Profiles.Find(Settings.ActiveProfile) is { BuiltIn: false };

    private void AutoSaveActiveProfile()
    {
        if (!Settings.ProfileModified || !Settings.Global.General.AutoSaveCustomProfiles) return;
        var p = Profiles.Find(Settings.ActiveProfile);
        if (p is null || p.BuiltIn) return; // built-ins stay immutable; their edits live in settings as "modified"
        try
        {
            Profiles.Save(p.Name, p.Description, Settings.Experience);
            Settings.ProfileModified = false;
            ProfileSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileException)
        {
            ProfileSaveError = ex.Message;
            Log.Warn($"Auto-saving profile '{p.Name}' failed: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- profile operations

    /// <summary>Creates a custom profile from the blank template (or a copy of the current settings) and makes it active.</summary>
    public Profile NewProfile(string? name, bool fromCurrent = false)
    {
        var n = string.IsNullOrWhiteSpace(name) ? Profiles.UniqueName("New Profile") : name;
        if (Profiles.Find(n) is not null) throw new ProfileException($"A profile named '{n}' already exists.");
        var exp = fromCurrent ? Settings.Experience.Clone() : CreativeProfiles.Blank(Registry);
        var p = Profiles.Save(n, fromCurrent ? $"Based on {Settings.ActiveProfile}" : "Custom profile", exp,
                              fromCurrent ? Settings.ActiveProfile : CreativeProfiles.Custom);
        ApplyProfile(p);
        return p;
    }

    /// <summary>Saves the working settings into the active custom profile. Built-ins cannot be overwritten.</summary>
    public Profile SaveActiveProfile()
    {
        var p = Profiles.Find(Settings.ActiveProfile) ?? throw new ProfileException($"Profile '{Settings.ActiveProfile}' does not exist. Use Save As.");
        if (p.BuiltIn) throw new ProfileException($"'{p.Name}' is a built-in profile and stays unchanged. Use Save As to keep your edits.");
        var saved = Profiles.Save(p.Name, p.Description, Settings.Experience);
        Settings.ProfileModified = false;
        SaveNow();
        return saved;
    }

    /// <summary>Saves the working settings as a new (or replaced) custom profile and makes it active.</summary>
    public Profile SaveActiveProfileAs(string name, string? description = null)
    {
        var basedOn = Settings.ActiveProfile;
        var p = Profiles.Save(name, description ?? $"Based on {basedOn}", Settings.Experience, basedOn);
        Settings.ActiveProfile = p.Name;
        Settings.ProfileModified = false;
        SaveNow();
        SettingsReplaced?.Invoke();
        return p;
    }

    /// <summary>
    /// Discards unsaved edits: built-ins return to their factory definition, custom profiles to their saved file.
    /// </summary>
    public void ResetActiveProfile()
    {
        var p = Profiles.Find(Settings.ActiveProfile) ?? throw new ProfileException($"Profile '{Settings.ActiveProfile}' does not exist.");
        ApplyProfile(p);
    }

    /// <summary>Sets (or clears, with null/empty) the profile applied at launch.</summary>
    public void SetStartupProfile(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && Profiles.Find(name) is null) throw new ProfileException($"Profile '{name}' does not exist.");
        Settings.Global.General.StartupProfile = name?.Trim() ?? "";
        SaveNow();
    }

    /// <summary>Keeps references valid after a rename/delete.</summary>
    public void OnProfileRenamed(string oldName, string newName)
    {
        if (string.Equals(Settings.ActiveProfile, oldName, StringComparison.OrdinalIgnoreCase)) Settings.ActiveProfile = newName;
        if (string.Equals(Settings.Global.General.StartupProfile, oldName, StringComparison.OrdinalIgnoreCase)) Settings.Global.General.StartupProfile = newName;
        SaveNow();
    }

    public void OnProfileDeleted(string name)
    {
        if (string.Equals(Settings.Global.General.StartupProfile, name, StringComparison.OrdinalIgnoreCase)) Settings.Global.General.StartupProfile = "";
        if (string.Equals(Settings.ActiveProfile, name, StringComparison.OrdinalIgnoreCase)) Settings.ProfileModified = true; // settings stay, file is gone
        SaveNow();
    }

    public void ApplyProfile(Profile p)
    {
        Settings.ApplyVisualProfile(p.Name, p.Experience); // visual only: global audio is never read or written here
        Registry.NormalizeExperience(Settings.Experience);
        PublishConfig();
        // Profile switch: the new profile's timeline starts from 0 (or stops if it has none enabled).
        if (SessionRequested)
        {
            Engine.Enqueue(new EngineCommand(Settings.Experience.Timeline.Enabled ? EngineCommandKind.TimelineRestart : EngineCommandKind.TimelineStop));
            Audio.EnsureSessionMusic();
        }
        SaveNow();
        Log.Info($"Applied profile '{p.Name}'.");
        SettingsReplaced?.Invoke();
    }

    public void ResetEffect(string id)
    {
        var def = Registry.Find(id);
        if (def is null) return;
        Settings.Experience.Effects[id] = def.Metadata.CreateDefaultSettings();
        OnExperienceChanged();
    }

    public void ResetAllEffects()
    {
        foreach (var def in Registry.All) Settings.Experience.Effects[def.Metadata.Id] = def.Metadata.CreateDefaultSettings();
        OnExperienceChanged();
        SettingsReplaced?.Invoke();
    }

    public void ResetEverything()
    {
        var hotkey = Settings.Global.EmergencyHotkey;
        var startup = Settings.Global.General.LaunchAtStartup;
        Settings = new AppSettings { Experience = CreativeProfiles.FreshInstall(Registry), ActiveProfile = CreativeProfiles.FullSpectrum };
        Settings.Global.EmergencyHotkey = hotkey;           // keep a working emergency stop
        Settings.Global.General.LaunchAtStartup = startup;  // reflects the registry; changed only via its toggle
        Registry.NormalizeExperience(Settings.Experience);
        Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, GamingActive));
        PublishConfig();
        SaveNow();
        SettingsReplaced?.Invoke();
    }

    public void ExportSettings(string path) => File.WriteAllText(path, SettingsStore.Serialize(Settings));

    public void ImportSettings(string path)
    {
        var imported = SettingsStore.Deserialize(File.ReadAllText(path));
        Registry.NormalizeExperience(imported.Experience);
        imported.Global.General.LaunchAtStartup = Settings.Global.General.LaunchAtStartup; // never change autostart via import
        Settings = imported;
        var hk = _hotkeys?.Register(Settings.Global.EmergencyHotkey);
        if (hk is not null) Settings.Global.EmergencyHotkey = hk;
        Overlay.UpdateOptions(OverlayOptions.From(Settings.Global, GamingActive));
        PublishConfig();
        SaveNow();
        SettingsReplaced?.Invoke();
    }

    /// <summary>Registers a new pause hotkey. Returns false (keeping the old one) if it is unavailable.</summary>
    public bool SetPauseHotkey(HotkeySettings hk)
    {
        if (_pauseHotkey is null) return false;
        var ok = _pauseHotkey.RegisterExact(hk);
        if (ok is null) return false;
        Settings.Global.PauseHotkey = ok;
        SaveNow();
        return true;
    }

    /// <summary>Registers a new emergency hotkey. Returns false (keeping the old one) if it is unavailable.</summary>
    public bool SetHotkey(HotkeySettings hk)
    {
        if (_hotkeys is null) return false;
        var ok = _hotkeys.RegisterExact(hk);
        if (ok is null) return false;
        Settings.Global.EmergencyHotkey = ok;
        SaveNow();
        return true;
    }

    public void SetLaunchAtStartup(bool enabled)
    {
        var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
        StartupRegistration.SetEnabled(enabled, exe);
        Settings.Global.General.LaunchAtStartup = StartupRegistration.IsEnabled();
        SaveNow();
    }

    // ---------------------------------------------------------------- shutdown

    public void Shutdown()
    {
        if (IsShuttingDown) return;
        IsShuttingDown = true;
        Log.Info("Shutting down.");
        try { Engine?.Enqueue(new EngineCommand(EngineCommandKind.StopAll)); } catch { }
        try { if (Overlay is not null && !Overlay.Stop(TimeSpan.FromMilliseconds(1500))) Escalate("shutdown"); } catch (Exception ex) { Log.Error("Overlay stop failed", ex); }
        SaveNow();
        _hotkeys?.Dispose();
        _hotkeys = null;
        _pauseHotkey?.Dispose();
        _pauseHotkey = null;
        _sandevistanHotkey?.Dispose();
        _sandevistanHotkey = null;
        try { Audio?.Dispose(); } catch (Exception ex) { Log.Warn($"Audio shutdown: {ex.Message}"); }
    }

    public void Dispose()
    {
        Shutdown();
        Overlay?.Dispose();
    }
}
