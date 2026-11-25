using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// Audio studio sections (UI 2.0). The page shows one section at a time: Overview, Music, Ambience, Reactive (with
/// takeovers) and, in Advanced Mode, Advanced. Switching sections only changes what is shown.
/// </summary>
public sealed partial class AudioViewModel
{
    public const string OverviewKey = "overview", MusicKey = "music", AmbienceKey = "ambience", ReactiveKey = "reactive", AdvancedKey = "advanced";
    private string _section = OverviewKey;

    /// <summary>Current section key. Advanced falls back to Overview while Simple Mode is on.</summary>
    public string Section
    {
        get => _section == AdvancedKey && !IsAdvanced ? OverviewKey : _section;
        set
        {
            if (value is not (OverviewKey or MusicKey or AmbienceKey or ReactiveKey or AdvancedKey) || value == _section) return;
            _section = value;
            NotifySections();
        }
    }

    public bool IsOverview { get => Section == OverviewKey; set { if (value) Section = OverviewKey; } }
    public bool IsMusic { get => Section == MusicKey; set { if (value) Section = MusicKey; } }
    public bool IsAmbience { get => Section == AmbienceKey; set { if (value) Section = AmbienceKey; } }
    public bool IsReactive { get => Section == ReactiveKey; set { if (value) Section = ReactiveKey; } }
    public bool IsAdvancedSection { get => Section == AdvancedKey; set { if (value) Section = AdvancedKey; } }

    [RelayCommand] private void ShowSection(string key) => Section = key;

    private void NotifySections()
    {
        foreach (var p in new[] { nameof(Section), nameof(IsOverview), nameof(IsMusic), nameof(IsAmbience), nameof(IsReactive), nameof(IsAdvancedSection) })
            OnPropertyChanged(p);
    }

    public override void OnModeChanged()
    {
        base.OnModeChanged();
        NotifySections();
    }
}
