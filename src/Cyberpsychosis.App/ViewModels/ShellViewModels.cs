using Cyberpsychosis.App.Services;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// Shown in place of an Advanced-only tab while Simple Mode is on. It explains what the tab holds and offers the
/// switch; it never changes the mode by itself and never touches the hidden page's settings (they keep working).
/// </summary>
public sealed partial class AdvancedPlaceholderViewModel(ApplicationHost host, Action enableAdvanced) : PageViewModel(host)
{
    private NavEntry? _entry;

    public AdvancedPlaceholderViewModel For(NavEntry entry)
    {
        if (!ReferenceEquals(_entry, entry)) { _entry = entry; OnPropertyChanged(string.Empty); }
        return this;
    }

    public string Key => _entry?.Key ?? "";
    public override string Title => _entry?.Page.Title ?? "";
    public override string Subtitle => _entry?.Page.Subtitle ?? "";
    public string TabName => _entry?.TabLabel ?? "";

    public string Explanation => Key switch
    {
        "episodes" => "Author your own cyberpsychosis episodes: staged effect sequences with keyframes, audio cues and scheduling rules.",
        "instability" => "Fine-tune how anomalies build up over a session: instability modes, scheduling limits and coordinated director events.",
        "performance" => "Frame-rate cap, motion and live renderer metrics.",
        "gaming" => "Automatic adjustments while a borderless-fullscreen game has focus.",
        "displays" => "Choose which displays receive effects and how effects follow windows.",
        "advanced" => "Import, export and reset settings, adopt audio from old profiles and open the data folder.",
        _ => "Detailed controls for this area.",
    };

    public string Reassurance => "These settings stay active in Simple Mode. Switching modes only changes what is shown; nothing is reset.";

    [RelayCommand] private void EnableAdvanced() => enableAdvanced();
}

/// <summary>
/// One Settings category that reuses another page's view-model (UI 2.0 Settings: Session, Hotkeys, Audio devices,
/// Advanced, About). The facet only chooses which part of <see cref="Owner"/> is shown; every control binds to the
/// owner's existing properties, so persistence and validation are unchanged.
/// </summary>
public sealed class SettingsFacetViewModel(ApplicationHost host, string kind, string title, string subtitle, PageViewModel owner) : PageViewModel(host)
{
    public string Kind { get; } = kind;
    public PageViewModel Owner { get; } = owner;
    public override string Title { get; } = title;
    public override string Subtitle { get; } = subtitle;
    public override void OnNavigatedTo() { Owner.OnNavigatedTo(); base.OnNavigatedTo(); }
    public override void OnNavigatedFrom() => Owner.OnNavigatedFrom();
    public override void Refresh() => Owner.Refresh();
}
