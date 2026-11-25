using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Rendering;
using Windows.Graphics.Capture;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// Custom-image loading and live-capture consent for frame-based effects. Images are read, never modified, copied
/// or uploaded; only their path is saved. Decoding runs off the UI thread and the pixels go straight to the
/// overlay and the in-app monitor. Live capture starts only after the user allows it; the system picker is the
/// Windows-provided way to choose a specific window or display.
/// </summary>
public sealed class FrameSourceService
{
    public const string FileFilter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All files (*.*)|*.*";

    private readonly ApplicationHost _host;
    private int _loadVersion;

    public FrameSourceService(ApplicationHost host) => _host = host;

    /// <summary>The decoded image currently in use (null when none or unavailable).</summary>
    public PictureData? Picture { get; private set; }
    /// <summary>Why the chosen image is not available (null when fine or none chosen).</summary>
    public string? ImageProblem { get; private set; }
    public event Action? Changed;

    /// <summary>(Re)loads the image at the saved path and hands it to the renderers. Safe to call repeatedly.</summary>
    public async Task ReloadAsync()
    {
        var path = _host.Settings.Global.FrameSource.ImagePath;
        var version = Interlocked.Increment(ref _loadVersion);
        if (string.IsNullOrWhiteSpace(path)) { Apply(null, null, version); return; }
        var (picture, problem) = await Task.Run(() => Decode(path));
        Apply(picture, problem, version);
    }

    private void Apply(PictureData? picture, string? problem, int version)
    {
        if (version != Volatile.Read(ref _loadVersion)) return; // a newer choice superseded this load
        Picture = picture;
        ImageProblem = problem;
        _host.Overlay.SetPicture(picture, problem);
        _host.Monitor?.SetFrameSource(_host.Settings.Global.FrameSource, picture);
        Changed?.Invoke();
    }

    /// <summary>Pushes changed mapping settings (fit, crop…) to the in-app monitor. The overlay gets them via its options.</summary>
    public void SettingsChanged() => _host.Monitor?.SetFrameSource(_host.Settings.Global.FrameSource, Picture);

    /// <summary>
    /// Decodes PNG / JPEG / WebP / BMP (anything Windows Imaging Component reads) into straight-alpha BGRA, keeping
    /// transparency. Images larger than <see cref="FrameSourceSettings.MaxImageDimension"/> are downscaled to bound GPU
    /// memory. Never throws: returns a plain-language problem instead.
    /// </summary>
    public static (PictureData? Picture, string? Problem) Decode(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            if (!File.Exists(path))
                return (null, $"Image not found: {name}. It may have been moved, renamed or deleted — choose it again. Frame effects use procedural imagery meanwhile.");
            BitmapSource frame;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                frame = decoder.Frames[0];
            }
            var max = FrameSourceSettings.MaxImageDimension;
            if (frame.PixelWidth > max || frame.PixelHeight > max)
            {
                var scale = Math.Min((double)max / frame.PixelWidth, (double)max / frame.PixelHeight);
                frame = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            }
            var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0); // straight alpha, transparency kept
            var width = bgra.PixelWidth;
            var height = bgra.PixelHeight;
            if (width <= 0 || height <= 0) return (null, $"{name} has no pixels.");
            var pixels = new byte[width * height * 4];
            bgra.CopyPixels(pixels, width * 4, 0);
            return (new PictureData(width, height, pixels, path), null);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException
                                     or ArgumentException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn($"Custom image '{name}' could not be read: {ex.Message}");
            var webp = path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? " WebP needs the Windows WebP image codec (Webp Image Extensions)." : "";
            return (null, $"Could not read {name}: the file is damaged or its format is not supported.{webp} Frame effects use procedural imagery meanwhile.");
        }
    }

    // ---- Live capture

    public static bool LiveSupported => ScreenCapture.IsSupported;

    /// <summary>
    /// Asks Windows for borderless capture where the OS supports that request (Windows 11). Elsewhere Windows draws a
    /// border around captured content while capture runs, which is the expected, visible indication.
    /// </summary>
    public static async Task RequestBorderlessAsync()
    {
        try
        {
            if (Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.Graphics.Capture.GraphicsCaptureAccess"))
                await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
        }
        catch (Exception ex) { Log.Info($"Borderless capture request not available: {ex.Message}"); }
    }

    /// <summary>Shows the Windows capture picker. Returns the chosen window/display, or null if cancelled.</summary>
    public static async Task<GraphicsCaptureItem?> PickAsync(Window owner)
    {
        var picker = new GraphicsCapturePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, new WindowInteropHelper(owner).Handle);
        return await picker.PickSingleItemAsync();
    }
}
