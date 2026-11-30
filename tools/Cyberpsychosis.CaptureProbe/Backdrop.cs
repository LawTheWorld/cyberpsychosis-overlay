using System.Drawing;
using System.Runtime.InteropServices;

namespace Cyberpsychosis.CaptureProbe;

/// <summary>A plain solid-colour window on its own message thread (no activation): the probe's known background.</summary>
internal sealed class Backdrop : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private nint _hwnd;
    private static WndProc? _proc;

    public Backdrop(Rectangle bounds, (int R, int G, int B) color)
    {
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _proc = (h, m, w, l) => DefWindowProcW(h, m, w, l);
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = GetModuleHandleW(null), hbrBackground = CreateSolidBrush((uint)(color.R | color.G << 8 | color.B << 16)),
                lpszClassName = "CyberpsychosisProbeBackdrop",
            };
            RegisterClassExW(ref wc);
            _hwnd = CreateWindowExW(0x08000000 | 0x80 /* NOACTIVATE | TOOLWINDOW */, wc.lpszClassName, "probe backdrop", unchecked((int)0x80000000) /* POPUP */,
                bounds.X, bounds.Y, bounds.Width, bounds.Height, 0, 0, wc.hInstance, 0);
            SetWindowPos(_hwnd, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040 /* NOSIZE|NOMOVE|NOACTIVATE|SHOWWINDOW */);
            _ready.Set();
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (msg.message == 0x8001) break;
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            DestroyWindow(_hwnd);
        }) { IsBackground = true };
        _thread.Start();
        _ready.Wait(3000);
    }

    /// <summary>Topmost (still below the overlay, which re-asserts topmost), so other apps' windows cannot hide it.</summary>
    public void Raise() => SetWindowPos(_hwnd, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    public bool Created => _hwnd != 0;

    public void Dispose()
    {
        PostThreadMessageW(_threadId, 0x8001, 0, 0);
        _thread.Join(1000);
    }

    private delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize; public uint style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; public uint priv; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("gdi32.dll")] private static extern nint CreateSolidBrush(uint color);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
