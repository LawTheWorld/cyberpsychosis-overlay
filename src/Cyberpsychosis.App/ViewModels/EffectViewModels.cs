using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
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

    public EffectCardViewModel(ApplicationHost host, EffectsViewModel page, EffectMetadata meta)
    {
        _host = host;
        _page = page;
        Metadata = meta;
        foreach (var p in meta.Parameters)
        {
            var vm = new ParameterViewModel(this, p);
            (p.Advanced ? AdvancedParameters : BasicParameters).Add(vm);
        }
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
    public bool ScreenWide => Metadata.ScreenWide;
    public string Tags => (Metadata.ScreenWide ? "SCREEN-WIDE · " : "") + (Metadata.MinInstability > 0 ? $"INSTABILITY ≥ {Metadata.MinInstability:0}" : "ANY INSTABILITY");
    public ObservableCollection<ParameterViewModel> BasicParameters { get; } = new();
    public ObservableCollection<ParameterViewModel> AdvancedParameters { get; } = new();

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

    public string EffectiveText
    {
        get
        {
            if (!Enabled) return "DISABLED — will not appear in sessions (preview still works)";
            var configured = Metadata.GetValue(Settings, ParamKeys.Strength);
            var master = _host.Settings.Experience.MasterIntensity;
            var eff = EffectMath.EffectiveStrength(true, configured, master);
            return $"EFFECTIVE {eff * 100:0}%  =  {configured * 100:0}% × MASTER {master * 100:0}%";
        }
    }

    [ObservableProperty] private bool _isPreviewing;
    [ObservableProperty] private bool _isExpanded;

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
        OnPropertyChanged(nameof(EffectiveText));
    }
}

public sealed record CategoryFilter(EffectCategory? Category, string Name, int Count)
{
    public string Label => Count >= 0 ? $"{Name.ToUpperInvariant()}  {Count}" : Name.ToUpperInvariant();
}

public sealed record MonitorChoice(string DeviceName, string Label);

public sealed partial class EffectsViewModel : PageViewModel
{
    private readonly ICollectionView _view;

    public EffectsViewModel(ApplicationHost host) : base(host)
    {
        foreach (var def in host.Registry.All) Cards.Add(new EffectCardViewModel(host, this, def.Metadata));
        _view = CollectionViewSource.GetDefaultView(Cards);
        _view.Filter = o => o is EffectCardViewModel c && Matches(c);
        Categories = BuildCategories();
        _selectedCategory = Categories[0];
        RefreshMonitors();
        Monitor = new EffectMonitorService(System.Windows.Application.Current.Dispatcher, host.Registry, host.Engine.Config);
        host.ConfigPublished += Monitor.Publish;
        Monitor.Quality = Cyberpsychosis.Core.Rendering.RenderQuality.Resolve(host.Settings.Global.Performance);
        host.ConfigPublished += _ => Monitor.Quality = Cyberpsychosis.Core.Rendering.RenderQuality.Resolve(host.Settings.Global.Performance);
        Monitor.StateChanged += () => { OnPropertyChanged(nameof(MonitorTitle)); OnPropertyChanged(nameof(MonitorError)); };
        if (Cards.Count > 0) Watch(Cards[0].Id);
    }

    public EffectMonitorService Monitor { get; }
    public System.Windows.Media.Imaging.WriteableBitmap MonitorBitmap => Monitor.Bitmap;
    public string MonitorTitle => Monitor.EffectId is { } id ? (Host.Registry.Find(id)?.Metadata.Name ?? id).ToUpperInvariant() : "—";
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

    public override string Title => "EFFECTS LIBRARY";
    public override string Subtitle => "Every effect, its strength, timing and colours. Changes apply to the running engine immediately.";

    public ObservableCollection<EffectCardViewModel> Cards { get; } = new();
    public ICollectionView View => _view;
    public IReadOnlyList<CategoryFilter> Categories { get; }
    public ObservableCollection<MonitorChoice> PreviewMonitors { get; } = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private CategoryFilter _selectedCategory;

    partial void OnSearchChanged(string value) { _view.Refresh(); OnPropertyChanged(nameof(EmptyMessage)); }
    partial void OnSelectedCategoryChanged(CategoryFilter value) { _view.Refresh(); OnPropertyChanged(nameof(EmptyMessage)); }

    public string EmptyMessage
    {
        get
        {
            if (Cards.Any(Matches)) return "";
            if (SelectedCategory.Category is not null && SelectedCategory.Count == 0)
                return $"No {SelectedCategory.Name} effects are implemented yet. They are scheduled in ROADMAP.md.";
            return "No effects match the search.";
        }
    }

    public int EnabledCount => Cards.Count(c => c.Enabled);
    public string CountsText => $"{EnabledCount} OF {Cards.Count} ENABLED";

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

    private bool Matches(EffectCardViewModel c)
    {
        if (SelectedCategory?.Category is { } cat && c.Metadata.Category != cat) return false;
        if (string.IsNullOrWhiteSpace(Search)) return true;
        var s = Search.Trim();
        return c.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || c.Description.Contains(s, StringComparison.OrdinalIgnoreCase)
               || c.Code.Contains(s, StringComparison.OrdinalIgnoreCase) || c.CategoryName.Contains(s, StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<CategoryFilter> BuildCategories()
    {
        var list = new List<CategoryFilter> { new(null, "All", Cards.Count) };
        foreach (var cat in Enum.GetValues<EffectCategory>())
            list.Add(new CategoryFilter(cat, cat.DisplayName(), Cards.Count(c => c.Metadata.Category == cat)));
        return list;
    }

    public void NotifyCountsChanged()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(CountsText));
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
    private void StopPreview() => Host.StopPreview();

    [RelayCommand]
    private void EnableAll() { foreach (var c in Cards) c.Enabled = true; }

    [RelayCommand]
    private void DisableAll() { foreach (var c in Cards) c.Enabled = false; }

    [RelayCommand]
    private void ResetAll()
    {
        if (!Dialogs.Confirm("Reset all effects", "Restore every effect to its default settings? Master intensity, instability and global settings are not changed.", "RESET ALL", true)) return;
        Host.ResetAllEffects();
    }

    public override void Refresh()
    {
        var st = Host.Engine.Stats;
        foreach (var c in Cards) c.IsPreviewing = st.PreviewActive && st.ActiveEffectIds.Contains(c.Id);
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
}
