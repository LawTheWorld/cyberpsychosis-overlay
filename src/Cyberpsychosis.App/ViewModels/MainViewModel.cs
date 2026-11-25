using System.Windows.Threading;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// One navigation destination. Every destination belongs to one of the six primary sections; the first destination
/// of a section is its root and appears in the rail, the rest appear as tabs on that section's page.
/// </summary>
public sealed record NavEntry(string Key, string Label, PageViewModel Page)
{
    /// <summary>Key of the section root this destination belongs to.</summary>
    public string Section { get; init; } = Key;
    /// <summary>Label of this destination as a tab inside its section.</summary>
    public string TabLabel { get; init; } = Label;
    /// <summary>Glyph (Segoe Fluent Icons / MDL2) shown in the rail for section roots.</summary>
    public string Icon { get; init; } = "";
    /// <summary>Shown only as an "Advanced" placeholder while Simple Mode is on (its settings keep working).</summary>
    public bool AdvancedOnly { get; init; }
    /// <summary>True when Simple Mode is on and this tab is Advanced-only (drives the "ADV" tag).</summary>
    public bool ShowsAdvancedTag { get; init; }
    /// <summary>Keyboard shortcut hint for section roots (Ctrl+1…6).</summary>
    public string Shortcut { get; init; } = "";
    public bool IsSectionRoot => Section == Key;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ApplicationHost _host;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, string> _lastTab = new();

    public MainViewModel(ApplicationHost host)
    {
        _host = host;
        Dashboard = new DashboardViewModel(host);
        Effects = new EffectsViewModel(host);
        Placeholder = new AdvancedPlaceholderViewModel(host, () => AdvancedMode = true);
        Graphics = new GraphicsQualityViewModel(host);
        Gaming = new GamingModeViewModel(host);
        var audio = new AudioViewModel(host);
        var settings = new SettingsViewModel(host);
        // Six sections. Roots come first in each group; the rest are that section's tabs.
        _allNav =
        [
            new("dashboard", "Dashboard", Dashboard) { TabLabel = "Overview", Icon = "" },
            new("effects", "Effects", Effects) { TabLabel = "Library", Icon = "" },
            new("profiles", "Profiles", new ProfilesViewModel(host)) { TabLabel = "Library", Icon = "" },
            new("timeline", "Studio", new TimelineViewModel(host)) { TabLabel = "Timeline", Icon = "" },
            new("episodes", "Episodes", new EpisodeEditorViewModel(host)) { Section = "timeline", AdvancedOnly = true },
            new("sandevistan", "Sandevistan", new SandevistanViewModel(host, Effects)) { Section = "timeline" },
            new("instability", "Automation", new InstabilityViewModel(host)) { Section = "timeline", AdvancedOnly = true },
            new("audio", "Audio", audio) { TabLabel = "Audio studio", Icon = "" },
            new("settings", "Settings", settings) { TabLabel = "General", Icon = "" },
            new("display", "Display", new DisplaysViewModel(host) { Gaming = Gaming }) { Section = "settings" },
            new("performance", "Performance", new PerformanceViewModel(host) { Graphics = Graphics }) { Section = "settings" },
            new("session", "Session", new SettingsFacetViewModel(host, "session", "SESSION & SAFETY",
                "How long sessions run, and the photosensitivity and motion limits that always apply.", settings)) { Section = "settings" },
            new("hotkeys", "Hotkeys", new SettingsFacetViewModel(host, "hotkeys", "HOTKEYS",
                "Global shortcuts. Registered with RegisterHotKey: they never intercept other keys.", settings)) { Section = "settings" },
            new("audiodevices", "Audio devices", new SettingsFacetViewModel(host, "audiodevices", "AUDIO DEVICES",
                "Where CYBERPSYCHOSIS plays its sound. Shared mode only; Windows volume is never changed.", audio)) { Section = "settings" },
            new("advanced", "Advanced", new SettingsFacetViewModel(host, "advanced", "ADVANCED",
                "Import, export and reset settings, legacy audio migration and the data folder.", settings)) { Section = "settings", AdvancedOnly = true },
            new("about", "About", new SettingsFacetViewModel(host, "about", "ABOUT",
                "Version, privacy and diagnostics.", settings)) { Section = "settings" },
        ];
        var sandevistan = _allNav.Select(n => n.Page).OfType<SandevistanViewModel>().Single();
        Dashboard.Attach(audio, sandevistan, key => Navigate(key));
        settings.Attach(sandevistan, key => Navigate(key));
        _nav = BuildNav();
        _selectedNav = _nav[0];
        host.SessionStateChanged += OnSessionChanged;
        host.SettingsReplaced += () => { foreach (var n in _allNav) n.Page.OnSettingsReplaced(); OnPropertyChanged(string.Empty); };
        host.OverlayStateChanged += _ => OnPropertyChanged(nameof(OverlayText));
        host.Saved += OnSaved;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), System.Windows.Application.Current.Dispatcher);
        _timer.Start();
    }

    public DashboardViewModel Dashboard { get; }
    /// <summary>Embedded in Settings › Performance.</summary>
    public GraphicsQualityViewModel Graphics { get; }
    /// <summary>Embedded in Settings › Display (game mode rules).</summary>
    public GamingModeViewModel Gaming { get; }
    public EffectsViewModel Effects { get; }
    /// <summary>Stands in for an Advanced-only tab while Simple Mode is on.</summary>
    public AdvancedPlaceholderViewModel Placeholder { get; }

    /// <summary>Destinations whose every control is available in Simple Mode (the rest show the Advanced placeholder).</summary>
    public static readonly IReadOnlySet<string> SimpleKeys = new HashSet<string>
        { "dashboard", "effects", "profiles", "timeline", "sandevistan", "audio", "settings", "display", "performance", "session", "hotkeys", "audiodevices", "about" };

    private readonly List<NavEntry> _allNav;
    private IReadOnlyList<NavEntry> _nav;

    /// <summary>Every destination (13). Navigation never hides one; Simple Mode only limits what an Advanced-only tab shows.</summary>
    public IReadOnlyList<NavEntry> Nav => _nav;
    public IReadOnlyList<NavEntry> AllNav => _allNav;
    /// <summary>The six primary sections shown in the rail.</summary>
    public IReadOnlyList<NavEntry> Sections => _nav.Where(n => n.IsSectionRoot).ToList();

    public NavEntry ActiveSection
    {
        get => Sections.First(n => n.Key == SelectedNav.Section);
        set
        {
            if (value is null || value.Key == SelectedNav.Section) return;
            var target = _lastTab.TryGetValue(value.Key, out var tab) ? tab : value.Key;
            Navigate(target);
        }
    }

    /// <summary>Tabs of the current section (both modes; Advanced-only tabs carry an "ADV" tag in Simple Mode).</summary>
    public IReadOnlyList<NavEntry> SectionPages => _nav.Where(n => n.Section == SelectedNav.Section).ToList();
    public bool HasSubpages => SectionPages.Count > 1;

    /// <summary>Selected tab, as an item of <see cref="SectionPages"/> (two-way for the tab strip).</summary>
    public NavEntry? SelectedTab
    {
        get => SelectedNav;
        set { if (value is not null && value.Key != SelectedNav.Key) Navigate(value.Key); }
    }

    private List<NavEntry> BuildNav()
    {
        var simple = !AdvancedMode;
        var section = 0;
        return _allNav.Select(n => n with
        {
            ShowsAdvancedTag = simple && n.AdvancedOnly,
            Shortcut = n.IsSectionRoot ? "Ctrl+" + (++section) : "",
        }).ToList();
    }

    /// <summary>
    /// Simple/Advanced switch. Only changes which tabs and controls are shown; every setting keeps its value and
    /// keeps working while hidden. Persisted globally.
    /// </summary>
    public bool AdvancedMode
    {
        get => _host.Settings.Global.General.AdvancedMode;
        set
        {
            if (value == AdvancedMode) return;
            _host.Settings.Global.General.AdvancedMode = value;
            _host.OnGlobalChanged();
            var key = SelectedNav.Key;
            _nav = BuildNav();
            OnPropertyChanged(nameof(Nav));
            OnPropertyChanged(nameof(Sections));
            foreach (var n in _allNav) n.Page.OnModeChanged();
            Graphics.OnModeChanged();
            Gaming.OnModeChanged();
            // Same destination, new entry (its ADV tag changed): the page switches between placeholder and real view.
            SelectedNav = _nav.First(n => n.Key == key);
            OnPropertyChanged(string.Empty);
        }
    }

    public bool SimpleMode
    {
        get => !AdvancedMode;
        set => AdvancedMode = !value;
    }

    public string ModeText => AdvancedMode ? "Every control is shown." : "Essentials only. Nothing is reset when you switch.";

    [ObservableProperty] private NavEntry _selectedNav;

    /// <summary>The page shown: the destination's own page, or the Advanced placeholder for a limited tab.</summary>
    public PageViewModel CurrentPage => SelectedNav.ShowsAdvancedTag ? Placeholder.For(SelectedNav) : SelectedNav.Page;

    partial void OnSelectedNavChanged(NavEntry? oldValue, NavEntry newValue)
    {
        oldValue?.Page.OnNavigatedFrom();
        _lastTab[newValue.Section] = newValue.Key;
        CurrentPage.OnNavigatedTo();
        OnPropertyChanged(nameof(CurrentPage));
        OnPropertyChanged(nameof(ActiveSection));
        OnPropertyChanged(nameof(SectionPages));
        OnPropertyChanged(nameof(SelectedTab));
        OnPropertyChanged(nameof(HasSubpages));
    }

    // ------------------------------------------------------------------ shell status bar

    public bool IsActive => _host.SessionRequested;
    public bool IsPaused => _host.IsPaused;
    public string StatusText => !IsActive ? "Idle" : IsPaused ? "Paused" : "Effects running";
    public string HotkeyText => _host.ActiveHotkey?.ToString() ?? "no hotkey";
    public string OverlayText => _host.Overlay.State.ToString().ToUpperInvariant();
    public string VersionText => "v" + (System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MainViewModel).Assembly)?.InformationalVersion
        ?? typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");
    public bool ReducedMotion => _host.Settings.Global.Safety.ReducedMotion;
    public string ProfileText => _host.Settings.ActiveProfile;
    public bool ProfileModified => _host.Settings.ProfileModified;
    public string SessionText => Dashboard.Duration.CompactText;
    public string FpsText => Dashboard.Fps;
    public string AudioText
    {
        get
        {
            var a = _host.Settings.Audio;
            if (!a.Enabled) return "Audio off";
            var mode = a.Mode switch
            {
                AudioMode.EffectsOnly => "Effect sounds",
                AudioMode.AdaptiveAmbience => "Ambience",
                AudioMode.CustomMusic => "Music",
                _ => "Hybrid",
            };
            return $"{mode} · {a.MasterVolume * 100:0}%" + (_host.Audio.Player.IsPlaying ? " · ♪" : "");
        }
    }
    public string PauseText => IsPaused ? "Resume" : "Pause";

    // ---- Saved-state confirmation (status bar): a short "Saved" after each settings write, an error if it failed.
    private DateTime _savedAt = DateTime.MinValue;
    private bool _saveOk = true;
    private void OnSaved(bool ok) { _savedAt = DateTime.UtcNow; _saveOk = ok; OnPropertyChanged(nameof(SaveText)); OnPropertyChanged(nameof(SaveFailed)); }
    public string SaveText => !_saveOk ? "Not saved — see About › Diagnostics" : (DateTime.UtcNow - _savedAt).TotalSeconds < 2.5 ? "Saved" : "";
    public bool SaveFailed => !_saveOk;

    public event Action? SessionChanged;

    private void OnSessionChanged()
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PauseText));
        OnPropertyChanged(nameof(HotkeyText));
        Dashboard.Refresh();
        SessionChanged?.Invoke();
    }

    private void Tick()
    {
        _host.Poll();
        CurrentPage.Refresh();
        if (CurrentPage != Dashboard && SelectedNav.Key != "effects") Effects.Refresh();
        if (CurrentPage != Dashboard) Dashboard.Duration.Refresh();
        OnPropertyChanged(nameof(OverlayText));
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(ReducedMotion));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PauseText));
        OnPropertyChanged(nameof(ProfileText));
        OnPropertyChanged(nameof(ProfileModified));
        OnPropertyChanged(nameof(SessionText));
        OnPropertyChanged(nameof(FpsText));
        OnPropertyChanged(nameof(AudioText));
        OnPropertyChanged(nameof(SaveText));
    }

    [RelayCommand] private void ToggleSession() => _host.ToggleEffects();
    [RelayCommand] private void Stop() => _host.StopEffects();
    [RelayCommand] private void TogglePause() => _host.TogglePause();
    /// <summary>Same path as the hotkey and tray item; runs off the UI thread so a stalled renderer cannot block it.</summary>
    [RelayCommand] private void EmergencyStop() => Task.Run(() => _host.EmergencyStop("shell"));

    /// <summary>Navigates by key. Never changes Simple/Advanced Mode: an Advanced-only tab shows its placeholder.</summary>
    [RelayCommand]
    private void Navigate(string key)
    {
        SelectedNav = _nav.FirstOrDefault(n => n.Key == key) ?? SelectedNav;
    }

    /// <summary>Ctrl+1…6: jump to the n-th section (the same in both modes).</summary>
    [RelayCommand]
    private void NavigateIndex(string index)
    {
        var sections = Sections;
        if (int.TryParse(index, out var i) && i >= 1 && i <= sections.Count) ActiveSection = sections[i - 1];
    }
}
