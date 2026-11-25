using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Library;
using Cyberpsychosis.Platform.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(ApplicationHost host) { Host = host; }
    protected ApplicationHost Host { get; }
    public abstract string Title { get; }
    public abstract string Subtitle { get; }

    /// <summary>Re-reads every bound property (settings may have changed elsewhere).</summary>
    public virtual void OnNavigatedTo() => OnPropertyChanged(string.Empty);
    public virtual void OnNavigatedFrom() { }
    public virtual void Refresh() { }
    public virtual void OnSettingsReplaced() => OnPropertyChanged(string.Empty);

    /// <summary>Advanced Settings toggle (UI visibility only; hidden settings keep their values).</summary>
    public bool IsAdvanced => Host.Settings.Global.General.AdvancedMode;
    public bool IsSimple => !IsAdvanced;
    public virtual void OnModeChanged() { OnPropertyChanged(nameof(IsAdvanced)); OnPropertyChanged(nameof(IsSimple)); }
}

/// <summary>One adjustable parameter of an effect. Writes go straight to the settings and the live engine.</summary>
public sealed partial class ParameterViewModel : ObservableObject
{
    private readonly EffectCardViewModel _owner;
    public ParameterViewModel(EffectCardViewModel owner, ParameterDescriptor d)
    {
        _owner = owner;
        Descriptor = d;
    }

    public ParameterDescriptor Descriptor { get; }
    public string Label => Descriptor.Label;
    public string? Description => Descriptor.Description;
    public bool IsSlider => Descriptor.Kind == ParameterKind.Slider;
    public bool IsColor => Descriptor.Kind == ParameterKind.Color;
    public bool IsChoice => Descriptor.Kind == ParameterKind.Choice;
    private EffectSettings S => _owner.Settings;

    // Slider (display units)
    public double DisplayMin => Descriptor.Min * Descriptor.DisplayScale;
    public double DisplayMax => Descriptor.Max * Descriptor.DisplayScale;
    public double DisplayStep => Descriptor.Step * Descriptor.DisplayScale;

    public double DisplayValue
    {
        get => _owner.Metadata.GetValue(S, Descriptor.Key) * Descriptor.DisplayScale;
        set
        {
            var stored = Descriptor.Clamp(value / Descriptor.DisplayScale);
            if (Math.Abs(stored - _owner.Metadata.GetValue(S, Descriptor.Key)) < 1e-9) return;
            S.Values[Descriptor.Key] = stored;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueText));
            _owner.OnParameterChanged(Descriptor.Key);
        }
    }

    public string ValueText => DisplayValue.ToString(Descriptor.DisplayFormat, CultureInfo.InvariantCulture) + (Descriptor.Unit.Length > 0 && Descriptor.Unit != "%" ? " " : "") + Descriptor.Unit;

    // Choice
    public IReadOnlyList<string> Choices => Descriptor.Choices ?? Array.Empty<string>();
    public int SelectedIndex
    {
        get => (int)_owner.Metadata.GetValue(S, Descriptor.Key);
        set
        {
            if (value < 0 || value == SelectedIndex) return;
            S.Values[Descriptor.Key] = Descriptor.Clamp(value);
            OnPropertyChanged();
            _owner.OnParameterChanged(Descriptor.Key);
        }
    }

    // Color
    public static IReadOnlyList<string> Palette { get; } =
    [
        "#FF2A4D", "#FF1E3C", "#B5122E", "#7A0018", "#FF5E7A", "#FF7A00",
        "#FFB13B", "#F2FF49", "#39FF88", "#29F3FF", "#2A8CFF", "#7B5CFF",
        "#C03BFF", "#FF3BD4", "#FFFFFF", "#9AA0AA",
    ];

    public string Hex
    {
        get => _owner.Metadata.GetColor(S, Descriptor.Key);
        set
        {
            var v = (value ?? "").Trim();
            if (!v.StartsWith('#')) v = "#" + v;
            if (!Core.Util.ColorUtil.IsValidHex(v) || string.Equals(v, Hex, StringComparison.OrdinalIgnoreCase)) return;
            S.Colors[Descriptor.Key] = v.ToUpperInvariant();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Brush));
            _owner.OnParameterChanged(Descriptor.Key);
        }
    }

    public Brush Brush
    {
        get
        {
            try { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Hex)); b.Freeze(); return b; }
            catch (FormatException) { return Brushes.White; }
        }
    }

    [RelayCommand]
    private void PickColor(string hex) => Hex = hex;

    public void NotifyAll() => OnPropertyChanged(string.Empty);
}

public sealed partial class EffectCardViewModel : ObservableObject
{
    private readonly ApplicationHost _host;
    private readonly EffectsViewModel _page;

    public EffectCardViewModel(ApplicationHost host, EffectsViewModel page, EffectMetadata meta, int order)
    {
        _host = host;
        _page = page;
        Metadata = meta;
        Order = order;
        Group = EffectLibraryGroups.GroupOf(meta.Id);
        foreach (var p in meta.Parameters)
        {
            var vm = new ParameterViewModel(this, p);
            (p.Advanced ? AdvancedParameters : BasicParameters).Add(vm);
        }
        StrengthParameter = BasicParameters.Concat(AdvancedParameters).FirstOrDefault(p => p.Descriptor.Key == ParamKeys.Strength);
    }

    public EffectMetadata Metadata { get; }
    public EffectSettings Settings
    {
        get
        {
            var effects = _host.Settings.Experience.Effects;
            if (!effects.TryGetValue(Metadata.Id, out var s)) effects[Metadata.Id] = s = Metadata.CreateDefaultSettings();
            return s;
        }
    }

    public string Id => Metadata.Id;
    public string Name => Metadata.Name;
    public string Code => Metadata.Code;
    public string Description => Metadata.Description;
    public string CategoryName => Metadata.Category.DisplayName();
    /// <summary>Registry order (keeps the library stable inside a group).</summary>
    public int Order { get; }
    public EffectGroup Group { get; }
    public int GroupOrder => (int)Group;
    public string GroupName => Group.DisplayName();
    public bool ScreenWide => Metadata.ScreenWide;
    public string Tags => (Metadata.ScreenWide ? "Screen-wide · " : "") + (Metadata.MinInstability > 0 ? $"instability ≥ {Metadata.MinInstability:0}" : "any instability");
    public string MetaLine => $"{Code} · {GroupName}" + (Metadata.ScreenWide ? " · screen-wide" : "");
    public ObservableCollection<ParameterViewModel> BasicParameters { get; } = new();
    public ObservableCollection<ParameterViewModel> AdvancedParameters { get; } = new();
    public bool HasAdvancedParameters => AdvancedParameters.Count > 0;
    /// <summary>The effect's strength parameter (shown inline in the library row).</summary>
    public ParameterViewModel? StrengthParameter { get; }
    public bool HasStrength => StrengthParameter is not null;
    /// <summary>Effects that show apparent screen imagery take the global frame source (or their own override).</summary>
    public bool SupportsFrameSource => FrameSourceParameter.Supports(Metadata);

    /// <summary>Per-effect source choices (Advanced Mode). "Use global source" = no override (the default).</summary>
    public static IReadOnlyList<Option<FrameSourceMode?>> SourceChoices { get; } =
    [
        new(null, "Use global source", "Follows the Global Frame Source panel."),
        new(FrameSourceMode.LiveScreen, "Live screen", "This effect always copies the screen (needs your permission)."),
        new(FrameSourceMode.CustomImage, "Custom image", "This effect always shows the global image."),
        new(FrameSourceMode.Procedural, "Procedural", "This effect always shows generated imagery."),
    ];

    private FrameSourceSettings Fs => _host.Settings.Global.FrameSource;
    public bool HasSourceOverride => Fs.Overrides.ContainsKey(Id);

    public Option<FrameSourceMode?> SelectedSource
    {
        get => SourceChoices.First(c => c.Value == (Fs.Overrides.TryGetValue(Id, out var m) ? m : null));
        set
        {
            if (value is null || value.Value == (Fs.Overrides.TryGetValue(Id, out var cur) ? cur : null)) return;
            if (value.Value == FrameSourceMode.LiveScreen && !Fs.LiveConsent && !_host.FrameSources.AskLiveConsent())
            {
                OnPropertyChanged(); // nothing is captured without consent: the choice snaps back
                return;
            }
            Fs.SetOverride(Id, value.Value);
            _host.OnGlobalChanged();
            RefreshSource();
            _page.FrameSource.NotifyOverridesChanged();
        }
    }

    [RelayCommand]
    private void UseGlobalSource()
    {
        Fs.SetOverride(Id, null);
        _host.OnGlobalChanged();
        RefreshSource();
        _page.FrameSource.NotifyOverridesChanged();
    }

    /// <summary>Which source this effect uses and whether it is available right now (plain language).</summary>
    public string SourceSummary
    {
        get
        {
            if (!SupportsFrameSource) return "";
            var mode = Fs.Effective(Id);
            var head = HasSourceOverride
                ? $"Own source: {FrameSourceViewModel.Label(mode)} (overrides the global {FrameSourceViewModel.Label(Fs.Mode)})."
                : $"Uses the global source: {FrameSourceViewModel.Label(mode)}.";
            return _page.FrameSource.IsUnavailable(mode) ? head + " " + _page.FrameSource.StatusFor(mode) : head;
        }
    }
    public bool SourceIsWarning => SupportsFrameSource && _page.FrameSource.IsUnavailable(Fs.Effective(Id));

    public void RefreshSource()
    {
        if (!SupportsFrameSource) return;
        OnPropertyChanged(nameof(SelectedSource));
        OnPropertyChanged(nameof(HasSourceOverride));
        OnPropertyChanged(nameof(SourceSummary));
        OnPropertyChanged(nameof(SourceIsWarning));
    }
    /// <summary>Simple Mode shows strength only; Advanced Mode every parameter (visibility only).</summary>
    public bool IsAdvanced => _host.Settings.Global.General.AdvancedMode;
    public void NotifyModeChanged() => OnPropertyChanged(nameof(IsAdvanced));

    public bool Enabled
    {
        get => Settings.Enabled;
        set
        {
            if (Settings.Enabled == value) return;
            Settings.Enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EffectiveText));
            _host.OnExperienceChanged();
            _page.NotifyCountsChanged();
        }
    }

    /// <summary>Favourite effects are a UI preference (global, not part of the visual profile).</summary>
    public bool IsFavorite
    {
        get => _host.Settings.Global.General.FavoriteEffects.Contains(Id);
        set
        {
            var list = _host.Settings.Global.General.FavoriteEffects;
            if (value == list.Contains(Id)) return;
            if (value) list.Add(Id); else list.RemoveAll(i => i == Id);
            _host.OnGlobalChanged();
            OnPropertyChanged();
            _page.NotifyCountsChanged();
        }
    }

    public string EffectiveText
    {
        get
        {
            if (!Enabled) return "Disabled — does not appear in sessions (preview still works)";
            var configured = Metadata.GetValue(Settings, ParamKeys.Strength);
            var master = _host.Settings.Experience.MasterIntensity;
            var eff = EffectMath.EffectiveStrength(true, configured, master);
            return $"On screen {eff * 100:0}%  =  {configured * 100:0}% strength × {master * 100:0}% intensity";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewLabel), nameof(PreviewGlyph))]
    private bool _isPreviewing;
    [ObservableProperty] private bool _isExpanded;

    public string PreviewLabel => IsPreviewing ? "Stop preview" : "Preview";
    public string PreviewGlyph => IsPreviewing ? "" : "";

    internal void OnParameterChanged(string key)
    {
        _host.OnExperienceChanged();
        if (key == ParamKeys.Strength) OnPropertyChanged(nameof(EffectiveText));
    }

    [RelayCommand]
    private void Preview()
    {
        _host.Preview(Id);
        _page.Watch(Id);
    }

    /// <summary>Preview ↔ Stop preview on one button.</summary>
    [RelayCommand]
    private void TogglePreview()
    {
        if (IsPreviewing) { _host.StopPreview(); IsPreviewing = false; }
        else { Preview(); IsPreviewing = true; }
    }

    [RelayCommand]
    private void Watch() => _page.Watch(Id);

    [ObservableProperty] private bool _isWatched;

    [RelayCommand]
    private void StopPreview() => _host.StopPreview();

    [RelayCommand]
    private void Reset()
    {
        _host.ResetEffect(Id);
        RefreshAll();
    }

    public void RefreshAll()
    {
        foreach (var p in BasicParameters) p.NotifyAll();
        foreach (var p in AdvancedParameters) p.NotifyAll();
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(EffectiveText));
    }
}

public sealed record GroupFilter(EffectGroup? Group, string Name, int Count)
{
    public string Label => $"{Name}  {Count}";
}

public sealed record StatusChoice(EffectStatusFilter Value, string Label);

public sealed record MonitorChoice(string DeviceName, string Label);

public sealed partial class EffectsViewModel : PageViewModel
{
    private readonly ListCollectionView _view;

    public EffectsViewModel(ApplicationHost host) : base(host)
    {
        var order = 0;
        foreach (var def in host.Registry.All) Cards.Add(new EffectCardViewModel(host, this, def.Metadata, order++));
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(Cards);
        _view.Filter = o => o is EffectCardViewModel c && Matches(c);
        _view.SortDescriptions.Add(new SortDescription(nameof(EffectCardViewModel.GroupOrder), ListSortDirection.Ascending));
        _view.SortDescriptions.Add(new SortDescription(nameof(EffectCardViewModel.Order), ListSortDirection.Ascending));
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EffectCardViewModel.GroupName)));
        Groups = BuildGroups();
        _selectedGroup = Groups[0];
        _selectedStatus = StatusOptions[0];
        RefreshMonitors();
        Monitor = new EffectMonitorService(System.Windows.Application.Current.Dispatcher, host.Registry, host.Engine.Config);
        host.Monitor = Monitor;
        Monitor.SetFrameSource(host.Settings.Global.FrameSource, host.FrameSources?.Picture);
        FrameSource = new FrameSourceViewModel(host, () => Selected?.Id);
        FrameSource.GlobalChanged += () => { foreach (var c in Cards) c.RefreshSource(); };
        host.ConfigPublished += Monitor.Publish;
        Monitor.Quality = Cyberpsychosis.Core.Rendering.RenderQuality.Resolve(host.Settings.Global.Performance);
        host.ConfigPublished += _ => Monitor.Quality = Cyberpsychosis.Core.Rendering.RenderQuality.Resolve(host.Settings.Global.Performance);
        Monitor.StateChanged += () => { OnPropertyChanged(nameof(MonitorTitle)); OnPropertyChanged(nameof(MonitorError)); };
        _selected = _view.Cast<EffectCardViewModel>().FirstOrDefault();
        if (_selected is not null) Watch(_selected.Id);
    }

    public EffectMonitorService Monitor { get; }
    /// <summary>The Global Frame Source panel (global settings shared by every frame effect).</summary>
    public FrameSourceViewModel FrameSource { get; }
    public System.Windows.Media.Imaging.WriteableBitmap MonitorBitmap => Monitor.Bitmap;
    public string MonitorTitle => Monitor.EffectId is { } id ? (Host.Registry.Find(id)?.Metadata.Name ?? id) : "—";
    public string? MonitorError => Monitor.Error;
    private bool _pageVisible;
    private bool _windowVisible = true;

    public void Watch(string id)
    {
        foreach (var c in Cards) c.IsWatched = c.Id == id;
        Monitor.Watch(id);
    }

    public void SetWindowVisible(bool visible)
    {
        _windowVisible = visible;
        Monitor.SetVisible(_pageVisible && _windowVisible);
    }

    public override void OnNavigatedFrom()
    {
        _pageVisible = false;
        Monitor.SetVisible(false);
    }

    public override string Title => "EFFECTS";
    public override string Subtitle => "Every visual effect in one library. Pick one to preview it in the monitor and tune it; changes apply to the running engine immediately.";

    public ObservableCollection<EffectCardViewModel> Cards { get; } = new();
    public ICollectionView View => _view;
    public IReadOnlyList<GroupFilter> Groups { get; }
    public IReadOnlyList<StatusChoice> StatusOptions { get; } =
    [
        new(EffectStatusFilter.All, "All"),
        new(EffectStatusFilter.Enabled, "Enabled"),
        new(EffectStatusFilter.Disabled, "Disabled"),
        new(EffectStatusFilter.Favorites, "Favourites"),
    ];
    public ObservableCollection<MonitorChoice> PreviewMonitors { get; } = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private GroupFilter _selectedGroup;
    [ObservableProperty] private StatusChoice _selectedStatus;
    [ObservableProperty] private EffectCardViewModel? _selected;

    partial void OnSearchChanged(string value) => RefreshFilter();
    partial void OnSelectedGroupChanged(GroupFilter value) => RefreshFilter();
    partial void OnSelectedStatusChanged(StatusChoice value) => RefreshFilter();
    partial void OnSelectedChanged(EffectCardViewModel? value) { if (value is not null) Watch(value.Id); OnPropertyChanged(nameof(HasSelection)); }
    public bool HasSelection => Selected is not null;

    private void RefreshFilter()
    {
        _view.Refresh();
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(CountsText));
    }

    public string EmptyMessage
    {
        get
        {
            if (Cards.Any(Matches)) return "";
            if (SelectedStatus.Value == EffectStatusFilter.Favorites && Cards.All(c => !c.IsFavorite))
                return "No favourites yet. Click the star on any effect to pin it here.";
            return "No effects match. Clear the search or choose another group or filter.";
        }
    }

    public int EnabledCount => Cards.Count(c => c.Enabled);
    public int ShownCount => Cards.Count(Matches);
    public string CountsText => $"{EnabledCount} of {Cards.Count} enabled · {ShownCount} shown";
    public string SearchHint => $"Search {Cards.Count} effects by name, code or description";

    public MonitorChoice? SelectedPreviewMonitor
    {
        get => PreviewMonitors.FirstOrDefault(m => m.DeviceName == Host.PreviewDevice);
        set
        {
            if (value is null) return;
            Host.Settings.Global.Display.PreviewMonitor = value.DeviceName;
            Host.OnGlobalChanged();
            OnPropertyChanged();
        }
    }

    private bool Matches(EffectCardViewModel c) =>
        EffectLibraryGroups.Matches(c.Id, c.Name, c.Code, c.Description, c.Enabled, c.IsFavorite, Search, SelectedGroup?.Group, SelectedStatus?.Value ?? EffectStatusFilter.All);

    private IReadOnlyList<GroupFilter> BuildGroups()
    {
        var list = new List<GroupFilter> { new(null, "All", Cards.Count) };
        foreach (var g in Enum.GetValues<EffectGroup>())
        {
            var count = Cards.Count(c => c.Group == g);
            if (g != EffectGroup.Other || count > 0) list.Add(new GroupFilter(g, g.DisplayName(), count));
        }
        return list;
    }

    public void NotifyCountsChanged()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(CountsText));
        // A status filter depends on enabled/favourite, so membership may have changed.
        if (SelectedStatus.Value != EffectStatusFilter.All) RefreshFilter();
    }

    // ---- Colour palettes (they rewrite every effect's colours in the visual profile)
    public IReadOnlyList<PaletteOption> Palettes { get; } = DisplaysViewModel.PaletteOptions;
    [ObservableProperty] private string _status = "";

    [RelayCommand]
    private void ApplyPalette(PaletteOption? p)
    {
        if (p is null) return;
        DisplaysViewModel.ApplyPaletteTo(Host, p);
        foreach (var c in Cards) c.RefreshAll();
        Status = $"Applied the {p.Name} palette to every effect in this profile.";
    }

    [RelayCommand]
    private void RefreshMonitors()
    {
        PreviewMonitors.Clear();
        var mons = Monitors.Enumerate();
        for (var i = 0; i < mons.Count; i++) PreviewMonitors.Add(new MonitorChoice(mons[i].DeviceName, mons[i].DisplayLabel(i)));
        OnPropertyChanged(nameof(SelectedPreviewMonitor));
    }

    [RelayCommand]
    private void StopPreview()
    {
        Host.StopPreview();
        foreach (var c in Cards) c.IsPreviewing = false;
    }

    [RelayCommand]
    private void EnableAll() { foreach (var c in Cards) c.Enabled = true; Status = "Every effect is enabled in this profile."; }

    [RelayCommand]
    private void DisableAll() { foreach (var c in Cards) c.Enabled = false; Status = "Every effect is disabled in this profile."; }

    [RelayCommand]
    private void ResetAll()
    {
        if (!Dialogs.Confirm("Reset all effects", "Restore every effect to its default settings? Master intensity, instability and global settings are not changed.", "Reset all", true)) return;
        Host.ResetAllEffects();
        foreach (var c in Cards) c.RefreshAll();
        Status = "Every effect is back to its default settings.";
    }

    public override void Refresh()
    {
        var st = Host.Engine.Stats;
        foreach (var c in Cards) c.IsPreviewing = st.PreviewActive && st.ActiveEffectIds.Contains(c.Id);
        FrameSource.Refresh();
        Selected?.RefreshSource();
    }

    public override void OnNavigatedTo()
    {
        foreach (var c in Cards) c.RefreshAll();
        NotifyCountsChanged();
        RefreshMonitors();
        _pageVisible = true;
        Monitor.SetVisible(_windowVisible);
    }

    public override void OnSettingsReplaced()
    {
        foreach (var c in Cards) c.RefreshAll();
        NotifyCountsChanged();
    }

    public override void OnModeChanged()
    {
        base.OnModeChanged();
        foreach (var c in Cards) c.NotifyModeChanged();
        FrameSource.NotifyMode();
    }
}
