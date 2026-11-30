using System.ComponentModel;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Platform.Windows.Native;
using static Cyberpsychosis.Platform.Windows.Native.NativeMethods;

namespace Cyberpsychosis.Platform.Windows;

/// <summary>
/// A transparent, topmost, non-activating, click-through popup window covering one monitor. Its content
/// is supplied by DirectComposition (WS_EX_NOREDIRECTIONBITMAP), so the window itself never paints.
/// Click-through comes from WS_EX_LAYERED | WS_EX_TRANSPARENT: hit-testing skips the window entirely,
/// so every mouse event goes to whatever is underneath. Must be created and destroyed on one thread
/// that pumps messages.
/// </summary>
public sealed class OverlayWindow : IDisposable
{
    private const string ClassName = "CyberpsychosisOverlayWindow";
    private static readonly object ClassGate = new();
    private static int _classRefs;
    private static WndProc? _wndProc; // rooted for the lifetime of the class registration
    private static readonly Dictionary<nint, OverlayWindow> Windows = new();

    public const int ExStyle = WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOREDIRECTIONBITMAP;

    public nint Handle { get; private set; }
    public MonitorDescriptor Monitor { get; }

    /// <summary>Raised (on the window thread) when the display configuration or DPI changes.</summary>
    public event Action? DisplayChanged;

    public OverlayWindow(MonitorDescriptor monitor)
    {
        Monitor = monitor;
        EnsureClass();
        var b = monitor.Bounds;
        Handle = CreateWindowExW(ExStyle, ClassName, "CYBERPSYCHOSIS overlay", WS_POPUP,
            b.Left, b.Top, b.Width, b.Height, 0, 0, GetModuleHandleW(null), 0);
        if (Handle == 0)
        {
            var err = Marshal.GetLastWin32Error();
            ReleaseClass();
            throw new Win32Exception(err, "CreateWindowEx failed for overlay window");
        }
        lock (ClassGate) Windows[Handle] = this;
        // Layered windows need their attributes set once to become visible; 255 = per-pixel alpha from DComp only.
        SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
    }

    public void Show()
    {
        var b = Monitor.Bounds;
        SetWindowPos(Handle, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
    }

    /// <summary>Re-asserts topmost order without activating, moving or resizing.</summary>
    public void ReassertTopmost() => SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    public void Hide() { if (Handle != 0) ShowWindow(Handle, SW_HIDE); }

    /// <summary>
    /// Excludes this overlay window (ours only) from screen capture, so live frame effects never capture
    /// themselves. Needs Windows 10 2004+; returns false where unsupported (live capture is then refused).
    /// </summary>
    public bool ExcludeFromCapture()
    {
        if (Handle == 0 || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return false;
        return SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE) && GetWindowDisplayAffinity(Handle, out var a) && a == WDA_EXCLUDEFROMCAPTURE;
    }

    /// <summary>Undoes <see cref="ExcludeFromCapture"/> (screenshots and recordings include the overlay again).</summary>
    public void IncludeInCapture() { if (Handle != 0) SetWindowDisplayAffinity(Handle, 0); }

    public uint? CaptureAffinity => Handle != 0 && GetWindowDisplayAffinity(Handle, out var affinity) ? affinity : null;

    /// <summary>HMONITOR of the display this overlay covers.</summary>
    public nint MonitorHandle => Handle == 0 ? 0 : MonitorFromWindow(Handle, 2 /* MONITOR_DEFAULTTONEAREST */);

    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    /// <summary>Verifies the window cannot receive mouse input at the monitor centre.</summary>
    public bool VerifyClickThrough()
    {
        var b = Monitor.Bounds;
        var hit = WindowFromPoint(new POINT { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 });
        var ex = (int)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        return hit != Handle && (ex & WS_EX_TRANSPARENT) != 0 && (ex & WS_EX_LAYERED) != 0;
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        lock (ClassGate) Windows.Remove(Handle);
        if (!DestroyWindow(Handle)) Log.Warn($"DestroyWindow failed: {Marshal.GetLastWin32Error()}");
        Handle = 0;
        ReleaseClass();
    }

    private static nint Proc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_NCHITTEST:
                return HTTRANSPARENT;
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;
            case WM_ERASEBKGND:
                return 1;
            case WM_CLOSE:
                return 0; // only the app closes overlays
            case WM_DISPLAYCHANGE:
            case WM_DPICHANGED:
            {
                OverlayWindow? w;
                lock (ClassGate) Windows.TryGetValue(hwnd, out w);
                try { w?.DisplayChanged?.Invoke(); } catch (Exception ex) { Log.Error("DisplayChanged handler failed", ex); }
                return 0;
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void EnsureClass()
    {
        lock (ClassGate)
        {
            if (_classRefs++ > 0) return;
            _wndProc = Proc;
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = GetModuleHandleW(null),
                lpszClassName = ClassName,
            };
            if (RegisterClassExW(ref wc) == 0)
            {
                var err = Marshal.GetLastWin32Error();
                if (err != 1410 /* ERROR_CLASS_ALREADY_EXISTS */)
                {
                    _classRefs--;
                    throw new Win32Exception(err, "RegisterClassEx failed");
                }
            }
        }
    }

    private static void ReleaseClass()
    {
        lock (ClassGate)
        {
            if (--_classRefs > 0) return;
            UnregisterClassW(ClassName, GetModuleHandleW(null));
            _classRefs = 0;
        }
    }

    /// <summary>Pumps all pending messages for the current thread. Returns false if WM_QUIT was seen.</summary>
    public static bool PumpMessages()
    {
        while (PeekMessageW(out var msg, 0, 0, 0, PM_REMOVE))
        {
            if (msg.message == WM_QUIT) return false;
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        return true;
    }
}
