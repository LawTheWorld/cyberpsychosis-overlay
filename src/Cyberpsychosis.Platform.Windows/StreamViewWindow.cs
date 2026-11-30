using System.ComponentModel;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Platform.Windows.Native;
using static Cyberpsychosis.Platform.Windows.Native.NativeMethods;

namespace Cyberpsychosis.Platform.Windows;

/// <summary>
/// The Stream View: an ordinary, user-movable top-level window (taskbar button, title, close box) that shows one
/// display's desktop with the effects composited on top. Discord and other tools can share it as an application
/// window, which can never include our separate click-through overlay popups. It is opened only while the user's
/// "Stream View" option is on and effects run, never topmost, never activated when it opens, and placed at the bottom
/// of the z-order so it does not cover the game. Window capture works while it is covered; it must not be minimised.
/// It runs its own message thread; the render thread only presents into it.
/// </summary>
public sealed class StreamViewWindow : IDisposable
{
    public const string ClassName = "CyberpsychosisStreamView";
    public const string Title = "CYBERPSYCHOSIS Stream View";
    private const int WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WM_GETMINMAXINFO = 0x0024;
    private const uint WM_SETCURSOR = 0x0020;
    private static readonly nint HWND_BOTTOM = 1;

    private static readonly object Gate = new();
    private static int _classRefs;
    private static WndProc? _wndProc;
    private static readonly Dictionary<nint, StreamViewWindow> Windows = new();

    public nint Handle { get; private set; }
    public MonitorDescriptor Monitor { get; }

    /// <summary>Set (on the render thread) when the user closes the window; the owner then turns Stream View off.</summary>
    public bool CloseRequested { get; private set; }

    private readonly Thread _thread;
    private uint _threadId;
    private readonly ManualResetEventSlim _ready = new(false);
    private Exception? _startError;
    private const uint WM_APP_DESTROY = WM_APP + 7;

    /// <summary>
    /// Creates the window on its own message thread. The render thread only presents into it, so dragging or
    /// resizing (modal loops) never stalls rendering or the emergency stop.
    /// </summary>
    public StreamViewWindow(MonitorDescriptor monitor)
    {
        Monitor = monitor;
        _thread = new Thread(MessageThread) { IsBackground = true, Name = "Cyberpsychosis.StreamView" };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(3)) || Handle == 0)
            throw _startError ?? new InvalidOperationException("The Stream View window did not start.");
    }

    private void MessageThread()
    {
        try
        {
            SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            _threadId = GetCurrentThreadId();
            EnsureClass();
            // Two thirds of the display, centred; the user can move, resize or maximise it.
            var m = Monitor.WorkArea;
            var w = Math.Max(320, m.Width * 2 / 3);
            var h = Math.Max(180, m.Height * 2 / 3);
            var hwnd = CreateWindowExW(0, ClassName, Title, WS_OVERLAPPEDWINDOW, m.Left + (m.Width - w) / 2, m.Top + (m.Height - h) / 2, w, h,
                0, 0, GetModuleHandleW(null), 0);
            if (hwnd == 0)
            {
                var err = Marshal.GetLastWin32Error();
                ReleaseClass();
                throw new Win32Exception(err, "CreateWindowEx failed for the Stream View");
            }
            lock (Gate) Windows[hwnd] = this;
            Handle = hwnd;
        }
        catch (Exception ex) { _startError = ex; _ready.Set(); return; }
        _ready.Set();

        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.message == WM_APP_DESTROY && msg.hwnd == 0) break;
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        var h0 = Handle;
        lock (Gate) Windows.Remove(h0);
        if (h0 != 0 && !DestroyWindow(h0)) Log.Warn($"Stream View DestroyWindow failed: {Marshal.GetLastWin32Error()}");
        ReleaseClass();
    }

    /// <summary>Shows the window behind every other window without activating it.</summary>
    public void ShowBehind()
    {
        SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public bool IsMinimized => Handle != 0 && IsIconic(Handle);

    /// <summary>Hides immediately, then ends the window thread (bounded wait).</summary>
    public void Dispose()
    {
        if (Handle == 0 && !_thread.IsAlive) return;
        if (Handle != 0) ShowWindow(Handle, SW_HIDE);
        PostThreadMessageW(_threadId, WM_APP_DESTROY, 0, 0);
        if (!_thread.Join(TimeSpan.FromMilliseconds(500))) Log.Warn("Stream View thread did not exit within 500 ms (window hidden).");
        Handle = 0;
        _ready.Dispose();
    }

    private static nint Proc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                return 1; // the swap chain covers the client area
            case WM_CLOSE:
            {
                StreamViewWindow? w;
                lock (Gate) Windows.TryGetValue(hwnd, out w);
                if (w is not null) w.CloseRequested = true;
                return 0; // the render thread destroys it
            }
            case WM_GETMINMAXINFO:
            {
                // Minimum 320 × 180 so the share never collapses to nothing.
                var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                info.ptMinTrackSize.X = 320;
                info.ptMinTrackSize.Y = 180;
                Marshal.StructureToPtr(info, lParam, false);
                return 0;
            }
            case WM_SETCURSOR:
                if ((lParam & 0xFFFF) == 1 /* HTCLIENT */) { SetCursor(LoadCursorW(0, 32512 /* IDC_ARROW */)); return 1; }
                break;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void EnsureClass()
    {
        lock (Gate)
        {
            if (_classRefs++ > 0) return;
            _wndProc = Proc;
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = GetModuleHandleW(null),
                hCursor = LoadCursorW(0, 32512),
                lpszClassName = ClassName,
            };
            if (RegisterClassExW(ref wc) == 0)
            {
                var err = Marshal.GetLastWin32Error();
                if (err != 1410)
                {
                    _classRefs--;
                    throw new Win32Exception(err, "RegisterClassEx failed for the Stream View");
                }
            }
        }
    }

    private static void ReleaseClass()
    {
        lock (Gate)
        {
            if (--_classRefs > 0) return;
            UnregisterClassW(ClassName, GetModuleHandleW(null));
            _classRefs = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);
}
