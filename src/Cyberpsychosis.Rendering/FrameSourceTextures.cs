using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Diagnostics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Cyberpsychosis.Rendering;

/// <summary>Decoded picture pixels handed to the renderer: straight-alpha BGRA, top-down, tightly packed.</summary>
public sealed record PictureData(int Width, int Height, byte[] Bgra, string SourcePath)
{
    public float Aspect => Height > 0 ? (float)Width / Height : 1;
}

/// <summary>A custom image as a one-slice texture array (same view type as the capture history). Immutable, GPU only.</summary>
public sealed class PictureTexture : IDisposable
{
    private readonly ID3D11Texture2D _texture;

    public unsafe PictureTexture(GraphicsDevice gd, PictureData picture)
    {
        Picture = picture;
        var desc = new Texture2DDescription
        {
            Width = (uint)picture.Width, Height = (uint)picture.Height, MipLevels = 1, ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Immutable, BindFlags = BindFlags.ShaderResource,
        };
        fixed (byte* p = picture.Bgra)
            _texture = gd.Device.CreateTexture2D(desc, new SubresourceData((nint)p, (uint)picture.Width * 4));
        View = gd.Device.CreateShaderResourceView(_texture, new ShaderResourceViewDescription
        {
            Format = Format.B8G8R8A8_UNorm, ViewDimension = ShaderResourceViewDimension.Texture2DArray,
            Texture2DArray = new Texture2DArrayShaderResourceView { MipLevels = 1, ArraySize = 1 },
        });
    }

    public PictureData Picture { get; }
    public ID3D11ShaderResourceView View { get; }

    public void Dispose() { View.Dispose(); _texture.Dispose(); }
}

/// <summary>
/// Windows Graphics Capture of one display or window into a small ring of GPU textures (frame history for temporal
/// delay). Frames are copied GPU-to-GPU on the render thread at a capped rate; nothing is read back to the CPU,
/// saved or sent anywhere. Created only after the user consented; disposed when the source changes or overlays stop.
/// </summary>
public sealed class ScreenCapture : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly GraphicsCaptureItem _item;
    private readonly int _historyCount;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private ID3D11Texture2D? _history;
    private Windows.Graphics.SizeInt32 _size;
    private double _lastCopy = double.NegativeInfinity;

    public static bool IsSupported
    {
        get
        {
            try { return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362) && GraphicsCaptureSession.IsSupported(); }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Capture of a display by its HMONITOR.</summary>
    public static ScreenCapture ForMonitor(GraphicsDevice gd, nint monitor, int historyCount, Windows.UI.WindowId[]? exclusions = null)
        => new(gd, CaptureInterop.ItemForMonitor(monitor), historyCount, exclusions);

    /// <summary>Capture of an item the user chose in the system picker (window or display).</summary>
    public static ScreenCapture ForItem(GraphicsDevice gd, GraphicsCaptureItem item, int historyCount) => new(gd, item, historyCount);

    public bool SessionFiltered { get; }

    private ScreenCapture(GraphicsDevice gd, GraphicsCaptureItem item, int historyCount, Windows.UI.WindowId[]? exclusions = null)
    {
        _gd = gd;
        _item = item;
        _historyCount = Math.Clamp(historyCount, 1, Core.Model.FrameSourceSettings.MaxHistoryFrames);
        _size = item.Size;
        var device = CaptureInterop.CreateWinRtDevice(gd.Device);
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
        try
        {
            _session = _pool.CreateCaptureSession(item);
            // The caller already has global exclusion on every window. If filtering fails,
            // the capture can still start safely and the caller retains global exclusion.
            if (exclusions is not null)
            {
                try { SessionFiltered = DisplaySessionExclusion.TryApply(_session, exclusions); }
                catch (Exception ex) { Log.Warn($"Display session exclusion unavailable: {ex.Message}"); }
            }
            try { _session.IsCursorCaptureEnabled = false; } catch (Exception) { /* older Windows: cursor may be captured */ }
            try { _session.IsBorderRequired = false; } catch (Exception) { /* border stays visible: Windows shows that capture is active */ }
            _session.StartCapture();
            Description = item.DisplayName;
        }
        catch { Dispose(); throw; }
    }

    public string Description { get; }
    public ID3D11ShaderResourceView? View { get; private set; }
    /// <summary>Newest valid history slice.</summary>
    public int Head { get; private set; }
    /// <summary>Valid slices (0 until the first frame arrived).</summary>
    public int Filled { get; private set; }
    public int Width => _size.Width;
    public int Height => _size.Height;
    public float Aspect => _size.Height > 0 ? (float)_size.Width / _size.Height : 1;
    public double IntervalMs { get; private set; } = 33;
    /// <summary>Frames copied into the history since creation (diagnostics).</summary>
    public long FramesCopied { get; private set; }
    public bool Closed { get; private set; }

    /// <summary>Forget the history (after an idle period) so stale pixels are never shown.</summary>
    public void Invalidate() => Filled = 0;

    /// <summary>
    /// Takes the newest frame if one is due (at most <paramref name="fps"/> per second) and copies it into the next
    /// history slice. Render thread only (it uses the immediate context).
    /// </summary>
    public void Poll(double now, int fps)
    {
        if (_pool is null || Closed) return;
        var interval = 1.0 / Math.Clamp(fps, 5, 60);
        if (now - _lastCopy < interval * 0.9) return;
        using var frame = _pool.TryGetNextFrame();
        if (frame is null) return;
        var contentSize = frame.ContentSize;
        if (contentSize.Width <= 0 || contentSize.Height <= 0) return;
        if (contentSize.Width != _size.Width || contentSize.Height != _size.Height)
        {
            // Source resized (window resize, display mode change): recreate the pool and the history at the new size.
            _size = contentSize;
            _pool.Recreate(CaptureInterop.CreateWinRtDevice(_gd.Device), DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
            ReleaseHistory();
            return;
        }
        EnsureHistory();
        using var texture = CaptureInterop.TextureOf(frame.Surface);
        var next = Filled == 0 ? 0 : (Head + 1) % _historyCount;
        _gd.Context.CopySubresourceRegion(_history!, D3D11.CalculateSubResourceIndex(0, (uint)next, 1), 0, 0, 0, texture, 0,
            new Vortice.Mathematics.Box(0, 0, 0, _size.Width, _size.Height, 1));
        Head = next;
        Filled = Math.Min(_historyCount, Filled + 1);
        FramesCopied++;
        if (!double.IsNegativeInfinity(_lastCopy)) IntervalMs = Math.Clamp((now - _lastCopy) * 1000, 5, 250);
        _lastCopy = now;
    }

    /// <summary>
    /// GPU copy of the newest frame into <paramref name="destination"/> (same format, top-left aligned, clipped to the
    /// smaller size). Returns false when no frame is ready. Nothing is read back to the CPU.
    /// </summary>
    public bool CopyLatestTo(ID3D11Texture2D destination, int destWidth, int destHeight)
    {
        if (_history is null || Filled == 0) return false;
        var w = Math.Min(destWidth, _size.Width);
        var h = Math.Min(destHeight, _size.Height);
        if (w <= 0 || h <= 0) return false;
        _gd.Context.CopySubresourceRegion(destination, 0, 0, 0, 0, _history, D3D11.CalculateSubResourceIndex(0, (uint)Head, 1),
            new Vortice.Mathematics.Box(0, 0, 0, w, h, 1));
        return true;
    }

    private void EnsureHistory()
    {
        if (_history is not null) return;
        _history = _gd.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_size.Width, Height = (uint)_size.Height, MipLevels = 1, ArraySize = (uint)_historyCount,
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default, BindFlags = BindFlags.ShaderResource,
        });
        View = _gd.Device.CreateShaderResourceView(_history, new ShaderResourceViewDescription
        {
            Format = Format.B8G8R8A8_UNorm, ViewDimension = ShaderResourceViewDimension.Texture2DArray,
            Texture2DArray = new Texture2DArrayShaderResourceView { MipLevels = 1, ArraySize = (uint)_historyCount },
        });
        Filled = 0;
    }

    private void ReleaseHistory()
    {
        View?.Dispose(); View = null;
        _history?.Dispose(); _history = null;
        Filled = 0;
    }

    public void Dispose()
    {
        Closed = true;
        try { _session?.Dispose(); } catch (Exception ex) { Log.Warn($"Capture session dispose: {ex.Message}"); }
        try { _pool?.Dispose(); } catch (Exception ex) { Log.Warn($"Capture pool dispose: {ex.Message}"); }
        _session = null;
        _pool = null;
        ReleaseHistory();
    }
}

/// <summary>COM interop for Windows Graphics Capture with an existing Direct3D 11 device.</summary>
internal static class CaptureInterop
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow([In] nint window, [In] ref Guid iid);
        nint CreateForMonitor([In] nint monitor, [In] ref Guid iid);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        nint GetInterface([In] ref Guid iid);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    private static readonly Guid CaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    public static GraphicsCaptureItem ItemForMonitor(nint monitor)
    {
        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = factory.AsInterface<IGraphicsCaptureItemInterop>();
        var iid = CaptureItemIid;
        var ptr = interop.CreateForMonitor(monitor, ref iid);
        try { return GraphicsCaptureItem.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    public static IDirect3DDevice CreateWinRtDevice(ID3D11Device device)
    {
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var ptr));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    public static ID3D11Texture2D TextureOf(IDirect3DSurface surface)
    {
        var access = surface.As<IDirect3DDxgiInterfaceAccess>();
        var iid = Texture2DIid;
        return new ID3D11Texture2D(access.GetInterface(ref iid));
    }
}
