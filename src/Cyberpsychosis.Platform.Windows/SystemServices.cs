using System.ComponentModel;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Diagnostics;
using Microsoft.Win32;
using static Cyberpsychosis.Platform.Windows.Native.NativeMethods;

namespace Cyberpsychosis.Platform.Windows;

/// <summary>
/// Opt-in "launch at sign-in" via the per-user Run key (HKCU). Never written unless the user enables it;
/// disabling removes the value. No admin rights, services or scheduled tasks are used.
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Cyberpsychosis";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
        return key?.GetValue(ValueName) is string;
    }

    public static void SetEnabled(bool enabled, string executablePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled) key.SetValue(ValueName, $"\"{executablePath}\" --minimized");
        else if (key.GetValue(ValueName) is not null) key.DeleteValue(ValueName, throwOnMissingValue: false);
        Log.Info($"Launch at startup {(enabled ? "enabled" : "disabled")}.");
    }
}

public static class SystemPreferences
{
    /// <summary>False when the user turned off "Animation effects" in Windows accessibility settings.</summary>
    public static bool ClientAreaAnimationsEnabled()
        => !SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, out var v, 0) || v != 0;
}

/// <summary>Detects exclusive fullscreen / presentation states so the overlay can step aside.</summary>
public static class FullscreenDetector
{
    private const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;

    public static bool ShouldYield()
    {
        try
        {
            if (SHQueryUserNotificationState(out var state) != 0) return false;
            return state is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>
/// Frame pacing with a high-resolution waitable timer. The wait also returns early when window messages
/// arrive or the extra wake handle is signalled, so commands (like Stop) are handled immediately.
/// </summary>
public sealed class FrameTimer : IDisposable
{
    private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2;
    private const uint TIMER_ALL_ACCESS = 0x1F0003;
    private readonly nint _timer;
    private readonly nint[] _handles;

    public FrameTimer(WaitHandle wake)
    {
        _timer = CreateWaitableTimerExW(0, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (_timer == 0) _timer = CreateWaitableTimerExW(0, null, 0, TIMER_ALL_ACCESS); // pre-1803 fallback
        if (_timer == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWaitableTimerEx failed");
        _handles = [_timer, wake.SafeWaitHandle.DangerousGetHandle()];
    }

    /// <summary>Waits up to <paramref name="seconds"/>; returns early on input/messages or wake.</summary>
    public void Wait(double seconds)
    {
        if (seconds <= 0) return;
        long due = -(long)(seconds * 10_000_000); // relative, 100 ns units
        SetWaitableTimer(_timer, ref due, 0, 0, 0, false);
        MsgWaitForMultipleObjectsEx((uint)_handles.Length, _handles, (uint)Math.Ceiling(seconds * 1000) + 5, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
    }

    public void Dispose() => CloseHandle(_timer);
}
