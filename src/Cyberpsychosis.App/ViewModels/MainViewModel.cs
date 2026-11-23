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
        var nav = new List<NavEntry>
        {
            new("dashboard", "DASHBOARD", Dashboard) { Group = "// CONTROL" },
            new("effects", "EFFECTS LIBRARY", Effects),
            new("sandevistan", "SANDEVISTAN", new SandevistanViewModel(host, Effects)),
            new("profiles", "PROFILES", new ProfilesViewModel(host)),
            new("timeline", "INTENSITY TIMELINE", new TimelineViewModel(host)) { Group = "// AUTHORING" },
            new("episodes", "EPISODE STUDIO", new EpisodeEditorViewModel(host)),
            new("audio", "AUDIO STUDIO", new AudioViewModel(host)),
            new("instability", "INSTABILITY", new InstabilityViewModel(host)),
            new("gaming", "GAMING MODE", new GamingModeViewModel(host)) { Group = "// SYSTEM" },
            new("graphics", "GRAPHICS QUALITY", new GraphicsQualityViewModel(host)),
            new("performance", "PERFORMANCE", new PerformanceViewModel(host)),
            new("displays", "APPEARANCE", new DisplaysViewModel(host)),
            new("settings", "SETTINGS", new SettingsViewModel(host)),
        };
        Nav = nav.Select((n, i) => i < 9 ? n with { Shortcut = "^" + (i + 1) } : n).ToList();
        _selectedNav = Nav[0];
        host.SessionStateChanged += OnSessionChanged;
        host.SettingsReplaced += () => { foreach (var n in Nav) n.Page.OnSettingsReplaced(); OnPropertyChanged(string.Empty); };
        host.OverlayStateChanged += _ => OnPropertyChanged(nameof(OverlayText));
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick(), System.Windows.Application.Current.Dispatcher);
        _timer.Start();
    }

    public DashboardViewModel Dashboard { get; }
    public EffectsViewModel Effects { get; }
    public IReadOnlyList<NavEntry> Nav { get; }

    [ObservableProperty] private NavEntry _selectedNav;
    public PageViewModel CurrentPage => SelectedNav.Page;

    partial void OnSelectedNavChanged(NavEntry? oldValue, NavEntry newValue)
    {
        oldValue?.Page.OnNavigatedFrom();
        newValue.Page.OnNavigatedTo();
        OnPropertyChanged(nameof(CurrentPage));
    }

    public bool IsActive => _host.SessionRequested;
    public string StatusText => IsActive ? "LINK ACTIVE" : "LINK IDLE";
    public string HotkeyText => _host.ActiveHotkey?.ToString() ?? "NO HOTKEY";
    public string OverlayText => _host.Overlay.State.ToString().ToUpperInvariant();
    public string VersionText => "v" + (typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0");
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
        OnPropertyChanged(nameof(OverlayText));
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(ReducedMotion));
    }

    [RelayCommand] private void ToggleSession() => _host.ToggleEffects();
    [RelayCommand] private void Stop() => _host.StopEffects();
    [RelayCommand] private void Navigate(string key) => SelectedNav = Nav.FirstOrDefault(n => n.Key == key) ?? SelectedNav;

    /// <summary>Ctrl+1…9: jump to the n-th page.</summary>
    [RelayCommand]
    private void NavigateIndex(string index)
    {
        if (int.TryParse(index, out var i) && i >= 1 && i <= Nav.Count) SelectedNav = Nav[i - 1];
    }
}
