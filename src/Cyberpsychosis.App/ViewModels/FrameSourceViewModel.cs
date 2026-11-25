using System.IO;
using System.Windows.Media.Imaging;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Overlay;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>One explicit per-effect source, listed in the global panel (Advanced Mode).</summary>
public sealed partial class FrameSourceOverrideRow(FrameSourceViewModel owner, string id, string name, FrameSourceMode mode)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string ModeLabel { get; } = FrameSourceViewModel.Label(mode);
    [RelayCommand] private void Clear() => owner.ClearOverride(Id);
}

/// <summary>
/// The Global Frame Source panel on the Effects page. Binding map: every control → <c>Settings.Global.FrameSource</c>
/// (machine settings: never the visual profile, never audio), then <c>host.OnGlobalChanged()</c>. Every compatible
/// effect inherits <see cref="FrameSourceSettings.Mode"/> unless it has an explicit override (Advanced Mode, set in the
/// effect's inspector). Live capture needs explicit consent first; the system picker chooses a window or display.
/// </summary>
public sealed partial class FrameSourceViewModel : ObservableObject
{
    private readonly ApplicationHost _host;
    private readonly Func<string?> _previewTarget;

    public FrameSourceViewModel(ApplicationHost host, Func<string?>? previewTarget = null)
    {
        _host = host;
        _previewTarget = previewTarget ?? (() => null);
        Compatible = host.Registry.All.Where(d => d.Metadata.UsesFrameSource).Select(d => (d.Metadata.Id, d.Metadata.Name)).ToList();
        _host.FrameSources.Changed += () => { RefreshThumbnail(); OnPropertyChanged(string.Empty); GlobalChanged?.Invoke(); };
        RefreshThumbnail();
    }

    /// <summary>Raised when the global source or an override changes (effect cards refresh their source line).</summary>
    public event Action? GlobalChanged;

    /// <summary>Effects that take the frame source (id, name), in registry order.</summary>
    public IReadOnlyList<(string Id, string Name)> Compatible { get; }
    public int CompatibleCount => Compatible.Count;
    public string ScopeText => $"Used by all {CompatibleCount} frame effects"
        + (S.Overrides.Count > 0 ? $"; {S.Overrides.Count} use their own source (Advanced)." : ". Profiles never change it.");

    private FrameSourceSettings S => _host.Settings.Global.FrameSource;
    public bool IsAdvanced => _host.Settings.Global.General.AdvancedMode;
    public void NotifyMode() => OnPropertyChanged(nameof(IsAdvanced));

    public static string Label(FrameSourceMode mode) => mode switch
    {
        FrameSourceMode.LiveScreen => "Live screen",
        FrameSourceMode.CustomImage => "Custom image",
        _ => "Procedural",
    };
    public string GlobalLabel => Label(S.Mode);

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        S.Sanitize();
        _host.OnGlobalChanged();
        OnPropertyChanged(name);
        Refresh();
    }

    // ---- Global mode

    public bool IsProcedural { get => S.Mode == FrameSourceMode.Procedural; set { if (value) SetMode(FrameSourceMode.Procedural); } }
    public bool IsImage { get => S.Mode == FrameSourceMode.CustomImage; set { if (value) SetMode(FrameSourceMode.CustomImage); } }
    public bool IsLive { get => S.Mode == FrameSourceMode.LiveScreen; set { if (value) SetMode(FrameSourceMode.LiveScreen); } }

    private void SetMode(FrameSourceMode mode)
    {
        if (S.Mode == mode) return;
        if (mode == FrameSourceMode.LiveScreen && !S.LiveConsent && !_host.FrameSources.AskLiveConsent())
        {
            NotifyModes(); // the segment snaps back: nothing is captured without consent
            return;
        }
        S.Mode = mode;
        ActionText = "";
        Changed(nameof(S.Mode));
        NotifyModes();
        GlobalChanged?.Invoke();
        if (mode == FrameSourceMode.CustomImage && string.IsNullOrEmpty(S.ImagePath)) _ = ChooseGlobalImage();
    }

    private void NotifyModes()
    {
        OnPropertyChanged(nameof(IsProcedural));
        OnPropertyChanged(nameof(IsImage));
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(GlobalLabel));
        OnPropertyChanged(nameof(NeedsLivePermission));
    }

    /// <summary>Live Screen is selected (globally or by an override) but capture has not been allowed yet.</summary>
    public bool NeedsLivePermission => S.Needs(FrameSourceMode.LiveScreen) && !S.LiveConsent && FrameSourceService.LiveSupported;

    [RelayCommand] private void AllowLive() { if (_host.FrameSources.AskLiveConsent()) OnPropertyChanged(string.Empty); }

    [RelayCommand]
    private void RevokeLive()
    {
        _host.FrameSources.RevokeLiveConsent();
        OnPropertyChanged(string.Empty);
    }

    public bool LiveConsent => S.LiveConsent;

    // ---- Apply to all / overrides

    /// <summary>Plain-language result of the last action (Apply to All, Choose Global Image).</summary>
    [ObservableProperty] private string _actionText = "";
    [ObservableProperty] private bool _actionIsWarning;

    public IReadOnlyList<FrameSourceOverrideRow> Overrides => S.Overrides
        .Select(kv => (kv, Compatible.FirstOrDefault(c => c.Id == kv.Key).Name))
        .Where(x => x.Name is not null)
        .Select(x => new FrameSourceOverrideRow(this, x.kv.Key, x.Name, x.kv.Value)).ToList();
    public bool HasOverrides => Overrides.Count > 0;

    /// <summary>
    /// Apply to All Frame Effects: every compatible effect uses the global source. Explicit per-effect overrides are
    /// replaced after a confirmation that names them; procedural-only effects are never touched.
    /// </summary>
    [RelayCommand]
    private void ApplyToAll()
    {
        var rows = Overrides;
        if (rows.Count > 0)
        {
            var list = string.Join("\n", rows.Select(r => $"• {r.Name}: {r.ModeLabel}"));
            if (!Dialogs.Confirm("Apply to all frame effects",
                    $"Use {GlobalLabel} for all {CompatibleCount} frame effects?\n\nThis replaces the own source of {rows.Count} effect(s):\n{list}\n\n"
                    + "They will follow the global source again. Effects without frame imagery are not changed.", "Apply to all")) return;
        }
        var replaced = S.ApplyGlobalToAll();
        Changed(nameof(Overrides));
        OnPropertyChanged(string.Empty);
        GlobalChanged?.Invoke();
        ActionIsWarning = false;
        ActionText = replaced > 0
            ? $"{GlobalLabel} now applies to all {CompatibleCount} frame effects ({replaced} override(s) replaced)."
            : $"All {CompatibleCount} frame effects use the global source ({GlobalLabel}).";
    }

    internal void ClearOverride(string id)
    {
        S.SetOverride(id, null);
        Changed(nameof(Overrides));
        OnPropertyChanged(string.Empty);
        GlobalChanged?.Invoke();
    }

    /// <summary>Called by effect cards after changing an override.</summary>
    public void NotifyOverridesChanged()
    {
        OnPropertyChanged(nameof(Overrides));
        OnPropertyChanged(nameof(HasOverrides));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(NeedsLivePermission));
        Refresh();
    }

    /// <summary>Preview: shows the selected frame effect (or Frame Multiplication) with the current source.</summary>
    [RelayCommand]
    private void Preview()
    {
        var id = _previewTarget() is { } sel && Compatible.Any(c => c.Id == sel) ? sel : "frame-multiplication";
        _host.Preview(id);
    }

    // ---- Global image

    public string ImagePath => S.ImagePath;
    public bool HasImagePath => !string.IsNullOrEmpty(S.ImagePath);
    public string ImageName => HasImagePath ? Path.GetFileName(S.ImagePath) : "No image chosen";
    public bool ShowsImage => IsImage || S.Needs(FrameSourceMode.CustomImage);
    [ObservableProperty] private BitmapImage? _thumbnail;

    /// <summary>
    /// Choose Global Image: file picker → validation → preview → Custom image becomes the global source for every
    /// compatible effect (overrides stay, and the result says so). The file itself is never changed or copied.
    /// </summary>
    [RelayCommand]
    private async Task ChooseGlobalImage()
    {
        var problem = await _host.FrameSources.ChooseGlobalImageAsync(System.Windows.Application.Current?.MainWindow);
        if (problem == "") { NotifyModes(); return; } // cancelled: nothing changed
        if (problem is not null)
        {
            ActionIsWarning = true;
            ActionText = problem;
            Dialogs.Info("Image not usable", problem + "\n\nYour frame source was not changed.");
            NotifyModes();
            return;
        }
        OnPropertyChanged(string.Empty);
        GlobalChanged?.Invoke();
        var own = S.Overrides.Count(kv => kv.Value != FrameSourceMode.CustomImage && Compatible.Any(c => c.Id == kv.Key));
        ActionIsWarning = false;
        ActionText = own == 0
            ? $"{ImageName} now applies to all {CompatibleCount} frame effects."
            : $"{ImageName} applies to {CompatibleCount - own} of {CompatibleCount} frame effects; {own} keep their own source (Apply to All replaces them).";
    }

    [RelayCommand]
    private void RemoveImage()
    {
        S.ImagePath = "";
        Changed(nameof(ImagePath));
        OnPropertyChanged(nameof(HasImagePath));
        OnPropertyChanged(nameof(ImageName));
        _ = _host.FrameSources.ReloadAsync();
    }

    private void RefreshThumbnail()
    {
        Thumbnail = null;
        if (_host.FrameSources.Picture is not { } pic || !File.Exists(pic.SourcePath)) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // file is closed right away, never locked
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = 220;
            bmp.UriSource = new Uri(pic.SourcePath);
            bmp.EndInit();
            bmp.Freeze();
            Thumbnail = bmp;
        }
        catch (Exception) { Thumbnail = null; }
    }

    public IReadOnlyList<Option<ImageFit>> Fits { get; } =
    [
        new(ImageFit.Fill, "Fill", "Covers each copy; the edges of the image may be cropped."),
        new(ImageFit.Fit, "Fit", "Shows the whole image; empty bands use the background setting."),
        new(ImageFit.Stretch, "Stretch", "Fills each copy exactly, ignoring the image's proportions."),
    ];
    public Option<ImageFit> Fit { get => Fits.First(f => f.Value == S.Fit); set { if (value is null) return; S.Fit = value.Value; Changed(); } }
    public bool MaintainAspect { get => S.MaintainAspect; set { S.MaintainAspect = value; Changed(); } }
    public double ImageScale { get => S.ImageScale * 100; set { S.ImageScale = value / 100; Changed(); } }
    public double ImageOpacity { get => S.ImageOpacity * 100; set { S.ImageOpacity = value / 100; Changed(); } }
    public double CropX { get => S.CropX * 100; set { S.CropX = value / 100; Changed(); OnPropertyChanged(nameof(CropWidth)); } }
    public double CropY { get => S.CropY * 100; set { S.CropY = value / 100; Changed(); OnPropertyChanged(nameof(CropHeight)); } }
    public double CropWidth { get => S.CropWidth * 100; set { S.CropWidth = value / 100; Changed(); } }
    public double CropHeight { get => S.CropHeight * 100; set { S.CropHeight = value / 100; Changed(); } }
    public IReadOnlyList<Option<ImageBackground>> Backgrounds { get; } =
    [
        new(ImageBackground.Transparent, "Transparent (keeps image transparency)"),
        new(ImageBackground.Black, "Black bands"),
    ];
    public Option<ImageBackground> Background { get => Backgrounds.First(b => b.Value == S.Background); set { if (value is null) return; S.Background = value.Value; Changed(); } }

    [RelayCommand]
    private void ResetImageSettings()
    {
        var d = new FrameSourceSettings();
        S.Fit = d.Fit; S.MaintainAspect = d.MaintainAspect; S.ImageScale = d.ImageScale; S.ImageOpacity = d.ImageOpacity; S.Background = d.Background;
        S.CropX = d.CropX; S.CropY = d.CropY; S.CropWidth = d.CropWidth; S.CropHeight = d.CropHeight;
        Changed();
        OnPropertyChanged(string.Empty);
    }

    // ---- Live screen (Advanced)

    public IReadOnlyList<Option<LiveRegion>> Regions { get; } =
    [
        new(LiveRegion.UnderEffect, "Under the effect", "Each copy shows the screen directly under the effect."),
        new(LiveRegion.FixedRegion, "Fixed region", "Each copy shows the region set by the crop sliders."),
    ];
    public Option<LiveRegion> Region { get => Regions.First(r => r.Value == S.LiveRegion); set { if (value is null) return; S.LiveRegion = value.Value; Changed(); } }
    public double CaptureFps { get => S.CaptureFps; set { S.CaptureFps = (int)Math.Round(value); Changed(); } }
    public double HistoryFrames { get => S.HistoryFrames; set { S.HistoryFrames = (int)Math.Round(value); Changed(); } }
    public bool ShowsLive => IsLive || S.Needs(FrameSourceMode.LiveScreen);

    public bool HasPickedSource => _host.Overlay.PickedCaptureItem is not null;
    public string CaptureSourceText => _host.Overlay.PickedCaptureItem is { } item
        ? $"Picked: {(item.DisplayName.Length > 0 ? item.DisplayName : "window or display")} (this session)"
        : "Each display, under the effects";

    [RelayCommand]
    private async Task PickSource()
    {
        if (!S.LiveConsent && !_host.FrameSources.AskLiveConsent()) return;
        try
        {
            var owner = System.Windows.Application.Current.MainWindow;
            var item = owner is null ? null : await FrameSourceService.PickAsync(owner);
            if (item is null) return; // cancelled in the Windows picker
            _host.Overlay.SetPickedCaptureItem(item);
            OnPropertyChanged(string.Empty);
        }
        catch (Exception ex)
        {
            Dialogs.Info("Capture picker unavailable", "Windows could not open the capture picker: " + ex.Message);
        }
    }

    [RelayCommand]
    private void UseDisplays() { _host.Overlay.SetPickedCaptureItem(null); OnPropertyChanged(string.Empty); }

    // ---- Status

    /// <summary>What a source shows right now and why, in plain language (never silently procedural).</summary>
    public string StatusFor(FrameSourceMode mode)
    {
        if (_host.Overlay.IsRunning && _host.Overlay.FrameSourceStatusFor(mode) is { } live && mode != FrameSourceMode.Procedural) return live.Text;
        return mode switch
        {
            FrameSourceMode.CustomImage when _host.FrameSources.ImageProblem is { } problem => problem,
            FrameSourceMode.CustomImage when _host.FrameSources.Picture is { } pic => $"Custom image: {Path.GetFileName(pic.SourcePath)} ({pic.Width} × {pic.Height}).",
            FrameSourceMode.CustomImage => "No image chosen yet. Choose Global Image; until then these effects show procedural imagery.",
            FrameSourceMode.LiveScreen when !FrameSourceService.LiveSupported => "Live screen is not supported on this version of Windows. Frame effects show procedural imagery; choose Custom image or Procedural.",
            FrameSourceMode.LiveScreen when !S.LiveConsent && _host.FrameSources.LiveDeclined => "You declined live capture, so frame effects show procedural imagery. Allow it, or choose Custom image or Procedural.",
            FrameSourceMode.LiveScreen when !S.LiveConsent => "Live screen needs your permission before anything is captured. Until then frame effects show procedural imagery.",
            FrameSourceMode.LiveScreen => "Live screen starts with effects or a preview. The in-app monitor shows procedural imagery (it never captures your desktop).",
            _ => "Procedural: frame effects show generated imagery, not your screen.",
        };
    }

    public bool IsUnavailable(FrameSourceMode mode) => mode switch
    {
        FrameSourceMode.CustomImage => _host.FrameSources.Picture is null,
        FrameSourceMode.LiveScreen => !S.LiveConsent || !FrameSourceService.LiveSupported
            || (_host.Overlay.IsRunning && _host.Overlay.FrameSourceStatusFor(FrameSourceMode.LiveScreen) is { Active: false }),
        _ => false,
    };

    public string StatusText => StatusFor(S.Mode);
    public bool StatusIsWarning => IsUnavailable(S.Mode);

    public void Refresh()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIsWarning));
        OnPropertyChanged(nameof(NeedsLivePermission));
        OnPropertyChanged(nameof(ShowsImage));
        OnPropertyChanged(nameof(ShowsLive));
        OnPropertyChanged(nameof(ScopeText));
    }
}
