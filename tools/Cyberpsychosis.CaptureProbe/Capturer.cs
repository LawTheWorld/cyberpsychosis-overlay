using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Cyberpsychosis.CaptureProbe;

/// <summary>
/// Child-process role: captures like a third-party app (Discord, OBS) would and reports what fraction of a few small
/// rectangles match an expected colour. Only those rectangles are copied to the CPU; they are compared and discarded.
/// Nothing is saved. Methods: dda (DXGI Desktop Duplication), wgc (Windows Graphics Capture of the display, no
/// exclusion list), gdi (BitBlt with CAPTUREBLT), window (Windows Graphics Capture of one window by handle).
/// </summary>
internal static class Capturer
{
    // Expected marker colour (straight RGB) and the Stream View test backdrop.
    public static readonly (int R, int G, int B) Marker = (255, 0, 200);
    public static readonly (int R, int G, int B) Backdrop = (40, 90, 40);

    private static string LastMean = "n/a";

    public static int Run(string[] args)
    {
        var methods = Arg(args, "--methods")!.Split(',');
        var marker = Rect(Arg(args, "--marker")!);
        var hwnd = (nint)long.Parse(Arg(args, "--hwnd") ?? "0", CultureInfo.InvariantCulture);
        var backdrop = Arg(args, "--backdrop") is { } b ? Rect(b) : (Rectangle?)null;
        foreach (var m in methods)
        {
            try
            {
                var (mk, bd, size) = m switch
                {
                    "dda" => Dda(marker, backdrop),
                    "wgc" => Wgc(CreateForMonitor(MonitorFromPoint(marker.X, marker.Y)), marker, backdrop, MonitorOrigin(marker)),
                    "gdi" => Gdi(marker, backdrop),
                    "window" => WindowCapture(hwnd, marker, backdrop),
                    _ => throw new ArgumentException($"unknown method {m}"),
                };
                Console.WriteLine(FormattableString.Invariant($"RESULT method={m} marker={mk:0.000} backdrop={(bd is null ? "n/a" : bd.Value.ToString("0.000", CultureInfo.InvariantCulture))} size={size} backdropMean={LastMean}"));
                LastMean = "n/a";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"RESULT method={m} error={ex.GetType().Name}: {ex.Message.Replace('\n', ' ')}");
            }
        }
        return 0;
    }

    private static bool Near((int R, int G, int B) want, byte r, byte g, byte b, int tol = 28)
        => Math.Abs(r - want.R) <= tol && Math.Abs(g - want.G) <= tol && Math.Abs(b - want.B) <= tol;

    // ---------------------------------------------------------------- DXGI Desktop Duplication

    private static (double, double?, string) Dda(Rectangle marker, Rectangle? backdrop)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
        using (adapter)
        {
            for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
            using (output)
            {
                var d = output.Description.DesktopCoordinates;
                if (marker.X < d.Left || marker.X >= d.Right || marker.Y < d.Top || marker.Y >= d.Bottom) continue;
                D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, null, out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
                using var _d = device!;
                using var _c = ctx!;
                using var output1 = output.QueryInterface<IDXGIOutput1>();
                using var dup = output1.DuplicateOutput(device);
                var origin = new Point(d.Left, d.Top);
                var deadline = DateTime.UtcNow.AddSeconds(3);
                var frames = 0;
                while (DateTime.UtcNow < deadline)
                {
                    var hr = dup.AcquireNextFrame(250, out var info, out var resource);
                    if (hr.Failure) continue;
                    try
                    {
                        // The first frames after DuplicateOutput can predate the newest present; take the third.
                        if (++frames < 3 && info.LastPresentTime == 0 && DateTime.UtcNow < deadline.AddSeconds(-1)) continue;
                        using var tex = resource!.QueryInterface<ID3D11Texture2D>();
                        var mk = Fraction(device, ctx!, tex, Offset(marker, origin), Marker);
                        double? bd = backdrop is { } br ? Fraction(device, ctx!, tex, Offset(br, origin), Backdrop) : null;
                        return (mk, bd, $"{tex.Description.Width}x{tex.Description.Height}");
                    }
                    finally { resource?.Dispose(); dup.ReleaseFrame(); }
                }
                throw new TimeoutException("no duplication frame within 3 s");
            }
        }
        throw new InvalidOperationException("no output contains the marker");
    }

    // ---------------------------------------------------------------- Windows Graphics Capture

    private static (double, double?, string) Wgc(GraphicsCaptureItem item, Rectangle marker, Rectangle? backdrop, Point origin,
                                                  Func<Rectangle, Rectangle>? map = null)
    {
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, null, out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
        using var _d = device!;
        using var _c = ctx!;
        var winrt = CreateWinRtDevice(device!);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrt, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        using var session = pool.CreateCaptureSession(item);
        try { session.IsCursorCaptureEnabled = false; } catch (Exception) { }
        try { session.IsBorderRequired = false; } catch (Exception) { }
        session.StartCapture();
        var start = DateTime.UtcNow;
        Direct3D11CaptureFrame? last = null;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(3))
        {
            var f = pool.TryGetNextFrame();
            if (f is not null) { last?.Dispose(); last = f; }
            if (last is not null && DateTime.UtcNow - start > TimeSpan.FromMilliseconds(600)) break;
            Thread.Sleep(15);
        }
        if (last is null) throw new TimeoutException("no capture frame within 3 s (a minimised window delivers none)");
        using (last)
        {
            using var tex = TextureOf(last.Surface);
            var m = map ?? (r => Offset(r, origin));
            var mk = Fraction(device!, ctx!, tex, m(marker), Marker);
            double? bd = backdrop is { } br ? Fraction(device!, ctx!, tex, m(br), Backdrop) : null;
            return (mk, bd, $"{last.ContentSize.Width}x{last.ContentSize.Height}");
        }
    }

    /// <summary>Window capture: maps display coordinates into the window frame (client offset + stretch to client size).</summary>
    private static (double, double?, string) WindowCapture(nint hwnd, Rectangle marker, Rectangle? backdrop)
    {
        if (hwnd == 0) throw new ArgumentException("no window handle");
        var mon = MonitorBounds(MonitorFromPoint(marker.X, marker.Y));
        DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT frame, Marshal.SizeOf<RECT>());
        GetClientRect(hwnd, out var client);
        var tl = new POINT();
        ClientToScreen(hwnd, ref tl);
        var sx = (double)client.Right / mon.Width;
        var sy = (double)client.Bottom / mon.Height;
        Rectangle Map(Rectangle r) => new(
            tl.X - frame.Left + (int)Math.Round((r.X - mon.X) * sx), tl.Y - frame.Top + (int)Math.Round((r.Y - mon.Y) * sy),
            Math.Max(1, (int)Math.Round(r.Width * sx)), Math.Max(1, (int)Math.Round(r.Height * sy)));
        return Wgc(CreateForWindow(hwnd), marker, backdrop, Point.Empty, Map);
    }

    // ---------------------------------------------------------------- GDI

    private static (double, double?, string) Gdi(Rectangle marker, Rectangle? backdrop)
    {
        double Grab(Rectangle r, (int, int, int) want)
        {
            var screen = GetDC(0);
            var mem = CreateCompatibleDC(screen);
            var hbm = CreateCompatibleBitmap(screen, r.Width, r.Height);
            var old = SelectObject(mem, hbm);
            BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, 0x00CC0020 | 0x40000000 /* SRCCOPY | CAPTUREBLT */);
            SelectObject(mem, old);
            using var bmp = Image.FromHbitmap(hbm);
            DeleteObject(hbm); DeleteDC(mem); ReleaseDC(0, screen);
            int hit = 0, n = 0;
            for (var y = 0; y < r.Height; y += 4)
            for (var x = 0; x < r.Width; x += 4)
            {
                var c = bmp.GetPixel(x, y);
                n++;
                if (Near(want, c.R, c.G, c.B)) hit++;
            }
            return n == 0 ? 0 : (double)hit / n;
        }
        return (Grab(marker, Marker), backdrop is { } b ? Grab(b, Backdrop) : null, "screen");
    }

    // ---------------------------------------------------------------- helpers

    private static Rectangle Offset(Rectangle r, Point origin) => new(r.X - origin.X, r.Y - origin.Y, r.Width, r.Height);

    /// <summary>Copies one small rectangle to a staging texture and returns the fraction of pixels near <paramref name="want"/>.</summary>
    private static unsafe double Fraction(ID3D11Device device, ID3D11DeviceContext ctx, ID3D11Texture2D src, Rectangle r, (int R, int G, int B) want)
    {
        var sd = src.Description;
        var x0 = Math.Clamp(r.X, 0, (int)sd.Width - 1);
        var y0 = Math.Clamp(r.Y, 0, (int)sd.Height - 1);
        var x1 = Math.Clamp(r.Right, x0 + 1, (int)sd.Width);
        var y1 = Math.Clamp(r.Bottom, y0 + 1, (int)sd.Height);
        int w = x1 - x0, h = y1 - y0;
        using var staging = device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = sd.Format,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
        });
        ctx.CopySubresourceRegion(staging, 0, 0, 0, 0, src, 0, new Vortice.Mathematics.Box(x0, y0, 0, x1, y1, 1));
        var map = ctx.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            int hit = 0, n = 0;
            long sr = 0, sg = 0, sb = 0;
            for (var y = 0; y < h; y += 2)
            {
                var row = (byte*)map.DataPointer + (long)y * map.RowPitch;
                for (var x = 0; x < w; x += 2)
                {
                    var p = row + x * 4; // BGRA
                    n++;
                    sr += p[2]; sg += p[1]; sb += p[0];
                    if (Near(want, p[2], p[1], p[0])) hit++;
                }
            }
            // Mean colour of the backdrop rectangle only (a diagnostic number, not an image).
            if (want == Backdrop && n > 0) LastMean = $"{sr / n},{sg / n},{sb / n}";
            return n == 0 ? 0 : (double)hit / n;
        }
        finally { ctx.Unmap(staging, 0); }
    }

    private static Point MonitorOrigin(Rectangle marker)
    {
        var b = MonitorBounds(MonitorFromPoint(marker.X, marker.Y));
        return new Point(b.X, b.Y);
    }

    private static Rectangle MonitorBounds(nint monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(monitor, ref info);
        return new Rectangle(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top);
    }

    private static Rectangle Rect(string s)
    {
        var p = s.Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        return new Rectangle(p[0], p[1], p[2], p[3]);
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // ---- WGC interop
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow([In] nint window, [In] ref Guid iid);
        nint CreateForMonitor([In] nint monitor, [In] ref Guid iid);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess { nint GetInterface([In] ref Guid iid); }

    private static readonly Guid ItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    private static GraphicsCaptureItem CreateForMonitor(nint monitor)
    {
        var interop = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem").AsInterface<IGraphicsCaptureItemInterop>();
        var iid = ItemIid;
        var ptr = interop.CreateForMonitor(monitor, ref iid);
        try { return GraphicsCaptureItem.FromAbi(ptr); } finally { Marshal.Release(ptr); }
    }

    private static GraphicsCaptureItem CreateForWindow(nint hwnd)
    {
        var interop = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem").AsInterface<IGraphicsCaptureItemInterop>();
        var iid = ItemIid;
        var ptr = interop.CreateForWindow(hwnd, ref iid);
        try { return GraphicsCaptureItem.FromAbi(ptr); } finally { Marshal.Release(ptr); }
    }

    private static IDirect3DDevice CreateWinRtDevice(ID3D11Device device)
    {
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var ptr));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(ptr); } finally { Marshal.Release(ptr); }
    }

    private static ID3D11Texture2D TextureOf(IDirect3DSurface surface)
    {
        var access = surface.As<IDirect3DDxgiInterfaceAccess>();
        var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        return new ID3D11Texture2D(access.GetInterface(ref iid));
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINT pt, uint flags);
    private static nint MonitorFromPoint(int x, int y) => MonitorFromPoint(new POINT { X = x, Y = y }, 2);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref POINT pt);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out RECT value, int size);
}
