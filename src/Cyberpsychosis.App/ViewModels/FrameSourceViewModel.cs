using System.IO;
using System.Windows.Media.Imaging;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Overlay;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// The shared frame source shown in the Effects inspector for frame-based effects. Binding map: every control →
/// <c>Settings.Global.FrameSource</c>, then <c>host.OnGlobalChanged()</c> (machine settings: never the visual profile,
/// never audio). Live capture needs explicit consent first; the system picker chooses a window or display.
/// </summary>
public sealed partial class FrameSourceViewModel : ObservableObject
{
    private readonly ApplicationHost _host;

    public FrameSourceViewModel(ApplicationHost host)
    {
        _host = host;
        _host.FrameSources.Changed += () => { RefreshThumbnail(); OnPropertyChanged(string.Empty); };
        RefreshThumbnail();
    }

    private FrameSourceSettings S => _host.Settings.Global.FrameSource;
    public bool IsAdvanced => _host.Settings.Global.General.AdvancedMode;
    public void NotifyMode() => OnPropertyChanged(nameof(IsAdvanced));

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        S.Sanitize();
        _host.OnGlobalChanged();
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIsWarning));
    }

    // ---- Mode (Simple Mode)

    public bool IsProcedural { get => S.Mode == FrameSourceMode.Procedural; set { if (value) SetMode(FrameSourceMode.Procedural); } }
    public bool IsImage { get => S.Mode == FrameSourceMode.CustomImage; set { if (value) SetMode(FrameSourceMode.CustomImage); } }
    public bool IsLive { get => S.Mode == FrameSourceMode.LiveScreen; set { if (value) SetMode(FrameSourceMode.LiveScreen); } }

    private void SetMode(FrameSourceMode mode)
    {
        if (S.Mode == mode) return;
        if (mode == FrameSourceMode.LiveScreen && !S.LiveConsent && !AskLiveConsent())
        {
            OnPropertyChanged(nameof(IsLive)); // the segment snaps back: nothing is captured without consent
            OnPropertyChanged(nameof(IsProcedural));
            OnPropertyChanged(nameof(IsImage));
            return;
        }
        S.Mode = mode;
        Changed(nameof(S.Mode));
        OnPropertyChanged(nameof(IsProcedural));
        OnPropertyChanged(nameof(IsImage));
        OnPropertyChanged(nameof(IsLive));
        if (mode == FrameSourceMode.CustomImage && string.IsNullOrEmpty(S.ImagePath)) ChooseImage();
    }

    /// <summary>
    /// Explicit, informed consent for live capture. Returns true when the user allows it. The decision is saved
    /// (revocable with "Turn off live capture"); Windows' own capture indicators still apply.
    /// </summary>
    private bool AskLiveConsent()
    {
        if (!FrameSourceService.LiveSupported)
        {
            Dialogs.Info("Live screen unavailable", "This version of Windows does not support Windows Graphics Capture (needs Windows 10 1903 or later). Use Custom image or Procedural instead.");
            return false;
        }
        var ok = Dialogs.Confirm("Allow live screen capture?",
            "Frame effects will copy what is on your displays, so the screen itself appears to duplicate and glitch.\n\n"
            + "• Capture runs only while effects or a preview are on screen.\n"
            + "• Frames stay in GPU memory: nothing is saved, recorded or uploaded.\n"
            + "• CYBERPSYCHOSIS's own overlays are excluded from capture (and therefore also from your screenshots and recordings while Live screen is on).\n"
            + "• Protected content stays protected; Windows may show a border around captured content.\n\n"
            + "You can switch back to Procedural or turn the permission off at any time.", "Allow");
        if (!ok) return false;
        S.LiveConsent = true;
        Changed(nameof(S.LiveConsent));
        _ = FrameSourceService.RequestBorderlessAsync();
        return true;
    }

    [RelayCommand]
    private void RevokeLive()
    {
        S.LiveConsent = false;
        if (S.Mode == FrameSourceMode.LiveScreen) S.Mode = FrameSourceMode.Procedural;
        _host.Overlay.SetPickedCaptureItem(null);
        Changed(nameof(S.LiveConsent));
        OnPropertyChanged(string.Empty);
    }

    public bool LiveConsent => S.LiveConsent;

    // ---- Custom image

    public string ImagePath => S.ImagePath;
    public bool HasImagePath => !string.IsNullOrEmpty(S.ImagePath);
    public string ImageName => HasImagePath ? Path.GetFileName(S.ImagePath) : "No image chosen";
    [ObservableProperty] private BitmapImage? _thumbnail;

    [RelayCommand]
    private void ChooseImage()
    {
        var dlg = new OpenFileDialog { Filter = FrameSourceService.FileFilter, Title = "Choose an image for frame effects" };
        if (HasImagePath && Directory.Exists(Path.GetDirectoryName(S.ImagePath))) dlg.InitialDirectory = Path.GetDirectoryName(S.ImagePath);
        if (dlg.ShowDialog() != true) return;
        S.ImagePath = dlg.FileName;               // a reference only: the file is never changed or copied
        if (S.Mode != FrameSourceMode.CustomImage) { S.Mode = FrameSourceMode.CustomImage; OnPropertyChanged(nameof(IsImage)); OnPropertyChanged(nameof(IsProcedural)); OnPropertyChanged(nameof(IsLive)); }
        Changed(nameof(ImagePath));
        OnPropertyChanged(nameof(HasImagePath));
        OnPropertyChanged(nameof(ImageName));
        _ = _host.FrameSources.ReloadAsync();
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

    public bool HasPickedSource => _host.Overlay.PickedCaptureItem is not null;
    public string CaptureSourceText => _host.Overlay.PickedCaptureItem is { } item
        ? $"Picked: {(item.DisplayName.Length > 0 ? item.DisplayName : "window or display")} (this session)"
        : "Each display, under the effects";

    [RelayCommand]
    private async Task PickSource()
    {
        if (!S.LiveConsent && !AskLiveConsent()) return;
        try
        {
            var owner = System.Windows.Application.Current.MainWindow;
            var item = owner is null ? null : await FrameSourceService.PickAsync(owner);
            if (item is null) return; // cancelled in the Windows picker
            _host.Overlay.SetPickedCaptureItem(item);
            if (S.Mode != FrameSourceMode.LiveScreen) { S.Mode = FrameSourceMode.LiveScreen; Changed(nameof(S.Mode)); }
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

    /// <summary>What frame effects show right now and why, in plain language.</summary>
    public string StatusText
    {
        get
        {
            if (_host.Overlay.IsRunning && _host.Overlay.FrameSourceStatus.Mode == S.Mode) return _host.Overlay.FrameSourceStatus.Text;
            return S.Mode switch
            {
                FrameSourceMode.CustomImage when _host.FrameSources.ImageProblem is { } problem => problem,
                FrameSourceMode.CustomImage when _host.FrameSources.Picture is { } pic => $"Custom image: {Path.GetFileName(pic.SourcePath)} ({pic.Width} × {pic.Height}).",
                FrameSourceMode.CustomImage => "Choose an image. Until then frame effects use procedural imagery.",
                FrameSourceMode.LiveScreen when !S.LiveConsent => "Live screen is off until you allow it.",
                FrameSourceMode.LiveScreen when !FrameSourceService.LiveSupported => "Live screen is not supported on this version of Windows.",
                FrameSourceMode.LiveScreen => "Live screen starts with effects or a preview. The in-app monitor shows procedural imagery (it never captures your desktop).",
                _ => "Procedural: frame effects show generated imagery, not your screen.",
            };
        }
    }

    public bool StatusIsWarning => S.Mode switch
    {
        FrameSourceMode.CustomImage => _host.FrameSources.Picture is null,
        FrameSourceMode.LiveScreen => !S.LiveConsent || (_host.Overlay.IsRunning && _host.Overlay.FrameSourceStatus is { Mode: FrameSourceMode.LiveScreen, Active: false }),
        _ => false,
    };

    public void Refresh()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIsWarning));
    }
}
