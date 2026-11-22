using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Rendering;

namespace Cyberpsychosis.Platform.Windows;

/// <summary>
/// Read-only enumeration of visible top-level window <em>positions</em> using documented APIs
/// (EnumWindows, IsWindowVisible, IsIconic, DWM extended frame bounds and cloak state, GetForegroundWindow).
/// It never reads titles, process names or window contents, never sends messages to other windows and
/// never changes them. Our own process's windows are excluded so effects never target the control panel.
/// </summary>
public sealed class WindowTracker
{
    private const int MaxWindows = 24;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_MAXIMIZE = 0x01000000, WS_CHILD = 0x40000000;
    private const long WS_EX_TOOLWINDOW = 0x00000080, WS_EX_APPWINDOW = 0x00040000, WS_EX_TRANSPARENT = 0x00000020, WS_EX_LAYERED = 0x00080000, WS_EX_NOACTIVATE = 0x08000000;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
    private const uint MONITOR_DEFAULTTONULL = 0;

    private readonly EnumWindowsProc _callback;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly List<TrackedWindow> _found = new(MaxWindows);
    private readonly char[] _classBuf = new char[64];
    private nint _foreground;
    private int _z;

    public WindowTracker() => _callback = OnWindow;

    /// <summary>Captures the current window layout. Safe to call a few times per second.</summary>
    public WindowSnapshot Capture()
    {
        _found.Clear();
        _z = 0;
        _foreground = GetForegroundWindow();
        try { EnumWindows(_callback, 0); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return WindowSnapshot.Empty; }

        var context = ForegroundContext.Desktop;
        RectF? fgBounds = null;
        foreach (var w in _found)
        {
            if (!w.IsForeground) continue;
            fgBounds = w.Bounds;
            context = IsBorderlessFullscreen(_foreground, w.Bounds) ? ForegroundContext.BorderlessFullscreen : ForegroundContext.Application;
            break;
        }
        return new WindowSnapshot(_found.ToArray(), context, fgBounds);
    }

    private bool OnWindow(nint hwnd, nint _)
    {
        if (_found.Count >= MaxWindows) return false;
        var z = _z++;
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == _ownPid) return true;

        var style = (long)GetWindowLongPtrW(hwnd, GWL_STYLE);
        var ex = (long)GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
        if ((style & WS_CHILD) != 0) return true;
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
        // Other click-through overlays (layered + transparent) and non-activatable popups are not "windows" to the user.
        if ((ex & WS_EX_TRANSPARENT) != 0 && (ex & WS_EX_LAYERED) != 0) return true;
        if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
        if (IsShellWindow(hwnd)) return true;

        RECT r;
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(hwnd, out r))
            return true;
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        if (w < 120 || h < 80) return true;

        _found.Add(new TrackedWindow(hwnd, new RectF(r.Left, r.Top, w, h), z, hwnd == _foreground, (style & WS_MAXIMIZE) != 0));
        return true;
    }

    private bool IsShellWindow(nint hwnd)
    {
        var n = GetClassNameW(hwnd, _classBuf, _classBuf.Length);
        if (n <= 0) return false;
        var name = new ReadOnlySpan<char>(_classBuf, 0, n);
        return name.SequenceEqual("Progman") || name.SequenceEqual("WorkerW") || name.SequenceEqual("Shell_TrayWnd")
               || name.SequenceEqual("Shell_SecondaryTrayWnd") || name.SequenceEqual("Windows.UI.Core.CoreWindow");
    }

    /// <summary>A captionless, non-resizable foreground window that covers its whole monitor (typical borderless game/video).</summary>
    private static bool IsBorderlessFullscreen(nint hwnd, RectF bounds)
    {
        var style = (long)GetWindowLongPtrW(hwnd, GWL_STYLE);
        if ((style & WS_CAPTION) == WS_CAPTION || (style & WS_THICKFRAME) != 0) return false;
        var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL);
        if (mon == 0) return false;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(mon, ref info)) return false;
        var m = info.rcMonitor;
        return bounds.X <= m.Left + 1 && bounds.Y <= m.Top + 1 && bounds.Right >= m.Right - 1 && bounds.Bottom >= m.Bottom - 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, char[] buf, int max);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint mon, ref MONITORINFO info);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out int value, int size);
}
