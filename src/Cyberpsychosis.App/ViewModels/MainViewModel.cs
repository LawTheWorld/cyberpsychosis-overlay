using System.Windows.Threading;
using Cyberpsychosis.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

public sealed record NavEntry(string Key, string Label, PageViewModel Page)
{
    /// <summary>Section header shown above this entry (first entry of a group), else null.</summary>
    public string? Group { get; init; }
    public bool HasGroup => Group is not null;
    /// <summary>Keyboard shortcut hint (Ctrl+1…9), empty for the rest.</summary>
    public string Shortcut { get; init; } = "";
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ApplicationHost _host;
    private readonly DispatcherTimer _timer;

    public MainViewModel(ApplicationHost host)
    {
        _host = host;
        Dashboard = new DashboardViewModel(host);
        Effects = new EffectsViewModel(host);
        // Advanced layout: four groups. Simple Mode shows only the pages a new user needs (SimpleKeys).
        _allNav =
        [
            new("dashboard", "DASHBOARD", Dashboard) { Group = "// CONTROL" },
            new("effects", "EFFECTS", Effects),
            new("profiles", "PROFILES", new ProfilesViewModel(host)),
            new("timeline", "STUDIO", new TimelineViewModel(host)) { Group = "// STUDIO" },
            new("episodes", "EPISODE STUDIO", new EpisodeEditorViewModel(host)),
            new("sandevistan", "SANDEVISTAN", new SandevistanViewModel(host, Effects)),
            new("instability", "INSTABILITY", new InstabilityViewModel(host)),
            new("audio", "AUDIO", new AudioViewModel(host)) { Group = "// AUDIO" },
            new("settings", "SETTINGS", new SettingsViewModel(host)) { Group = "// SETTINGS" },
            new("graphics", "GRAPHICS QUALITY", new GraphicsQualityViewModel(host)),
            new("performance", "PERFORMANCE", new PerformanceViewModel(host)),
            new("gaming", "GAMING MODE", new GamingModeViewModel(host)),
            new("displays", "DISPLAYS & LOOK", new DisplaysViewModel(host)),
        ];
        _nav = BuildNav();
        _selectedNav = _nav[0];
        host.SessionStateChanged += OnSessionChanged;
        host.SettingsReplaced += () => { foreach (var n in _allNav) n.Page.OnSettingsReplaced(); OnPropertyChanged(string.Empty); };
        host.OverlayStateChanged += _ => OnPropertyChanged(nameof(OverlayText));
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), System.Windows.Application.Current.Dispatcher);
        _timer.Start();
    }

    public DashboardViewModel Dashboard { get; }
    public EffectsViewModel Effects { get; }
    public static readonly IReadOnlySet<string> SimpleKeys = new HashSet<string> { "dashboard", "effects", "profiles", "timeline", "audio", "settings" };
    private readonly List<NavEntry> _allNav;
    private IReadOnlyList<NavEntry> _nav;

    /// <summary>Visible pages: all of them in Advanced Settings, the Simple Mode subset otherwise.</summary>
    public IReadOnlyList<NavEntry> Nav => _nav;
    public IReadOnlyList<NavEntry> Sections => Nav.Where(n => SimpleKeys.Contains(n.Key)).ToList();
    private static string SectionOf(string key) => key switch
    {
        "episodes" or "sandevistan" or "instability" => "timeline",
        "graphics" or "performance" or "gaming" or "displays" => "settings",
        _ => key
    };
    public NavEntry ActiveSection
    {
        get => Sections.First(n => n.Key == SectionOf(SelectedNav.Key));
        set { if (value is not null && value.Key != SectionOf(SelectedNav.Key)) Navigate(value.Key); }
    }
    public IReadOnlyList<NavEntry> SectionPages => Nav.Where(n => SectionOf(n.Key) == SectionOf(SelectedNav.Key)).ToList();
    public bool HasSubpages => SectionPages.Count > 1;
    public IReadOnlyList<NavEntry> AllNav => _allNav;

    private List<NavEntry> BuildNav()
    {
        var visible = AdvancedMode ? _allNav : _allNav.Where(n => SimpleKeys.Contains(n.Key)).Select(n => n with { Group = null }).ToList();
        return visible.Select((n, i) => n with { Shortcut = i < 9 ? "^" + (i + 1) : "" }).ToList();
    }

    /// <summary>
    /// Advanced Settings toggle. Only changes which pages and controls are visible; every setting keeps its value
    /// and keeps working while hidden. Saved globally.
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
            SelectedNav = _nav.FirstOrDefault(n => n.Key == key) ?? _nav[0];
            OnPropertyChanged(nameof(AdvancedMode));
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(SectionPages));
            OnPropertyChanged(nameof(HasSubpages));
            foreach (var n in _allNav) n.Page.OnModeChanged();
        }
    }

    public string ModeText => AdvancedMode ? "ALL PAGES AND CONTROLS" : "SIMPLE MODE — ESSENTIALS ONLY";

    [ObservableProperty] private NavEntry _selectedNav;
    public PageViewModel CurrentPage => SelectedNav.Page;

    partial void OnSelectedNavChanged(NavEntry? oldValue, NavEntry newValue)
    {
        oldValue?.Page.OnNavigatedFrom();
        newValue.Page.OnNavigatedTo();
        OnPropertyChanged(nameof(CurrentPage));
        OnPropertyChanged(nameof(ActiveSection));
        OnPropertyChanged(nameof(SectionPages));
        OnPropertyChanged(nameof(HasSubpages));
    }

    public bool IsActive => _host.SessionRequested;
    public string StatusText => IsActive ? "LINK ACTIVE" : "LINK IDLE";
    public string HotkeyText => _host.ActiveHotkey?.ToString() ?? "NO HOTKEY";
    public string OverlayText => _host.Overlay.State.ToString().ToUpperInvariant();
    public string VersionText => "v" + (System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MainViewModel).Assembly)?.InformationalVersion
        ?? typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");
    public bool ReducedMotion => _host.Settings.Global.Safety.ReducedMotion;

    public event Action? SessionChanged;

    private void OnSessionChanged()
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(StatusText));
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
    }

    [RelayCommand] private void ToggleSession() => _host.ToggleEffects();
    [RelayCommand] private void Stop() => _host.StopEffects();
    /// <summary>Navigates by key; a page hidden in Simple Mode turns Advanced Settings on first.</summary>
    [RelayCommand]
    private void Navigate(string key)
    {
        if (!_nav.Any(n => n.Key == key) && _allNav.Any(n => n.Key == key)) AdvancedMode = true;
        SelectedNav = _nav.FirstOrDefault(n => n.Key == key) ?? SelectedNav;
    }

    /// <summary>Ctrl+1…9: jump to the n-th page.</summary>
    [RelayCommand]
    private void NavigateIndex(string index)
    {
        if (int.TryParse(index, out var i) && i >= 1 && i <= Nav.Count) SelectedNav = Nav[i - 1];
    }
}
