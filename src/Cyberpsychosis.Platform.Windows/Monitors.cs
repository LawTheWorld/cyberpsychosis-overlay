using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Platform.Windows.Native;

namespace Cyberpsychosis.Platform.Windows;

public sealed record MonitorDescriptor(string DeviceName, RECT Bounds, RECT WorkArea, bool IsPrimary, uint Dpi)
{
    public float DpiScale => Dpi / 96f;

    public string DisplayLabel(int index) =>
        $"Display {index + 1}{(IsPrimary ? " (primary)" : "")} — {Bounds.Width}×{Bounds.Height} @ {Math.Round(DpiScale * 100)}%";

    public DisplaySurface ToSurface(int index) =>
        new(index, DeviceName, new RectF(Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height), IsPrimary, DpiScale);
}

public static class Monitors
{
    /// <summary>
    /// Enumerates monitors in physical pixels. The calling thread is temporarily switched to
    /// per-monitor-v2 DPI awareness so coordinates are never virtualised.
    /// </summary>
    public static IReadOnlyList<MonitorDescriptor> Enumerate()
    {
        var old = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            var list = new List<MonitorDescriptor>();
            NativeMethods.EnumDisplayMonitors(0, 0, (nint h, nint _, ref RECT _, nint _) =>
            {
                var info = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
                if (NativeMethods.GetMonitorInfoW(h, ref info))
                {
                    uint dpi = 96;
                    if (NativeMethods.GetDpiForMonitor(h, 0 /* MDT_EFFECTIVE_DPI */, out var dx, out _) == 0) dpi = dx;
                    list.Add(new MonitorDescriptor(info.szDevice, info.rcMonitor, info.rcWork,
                        (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0, dpi));
                }
                return true;
            }, 0);
            // Primary first, then left-to-right for stable numbering.
            return list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();
        }
        finally
        {
            if (old != 0) NativeMethods.SetThreadDpiAwarenessContext(old);
        }
    }
}
