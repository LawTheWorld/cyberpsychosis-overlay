using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using static Cyberpsychosis.Platform.Windows.Native.NativeMethods;

namespace Cyberpsychosis.Platform.Windows;

/// <summary>
/// Registers the emergency-stop hotkey on a dedicated thread with its own message loop, so the hotkey
/// keeps working even if the UI thread or the render thread is busy or hung. The <see cref="Pressed"/>
/// event is raised on that dedicated thread.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0xC9B1;
    private const uint WM_REGISTER = WM_APP + 1;
    private const uint WM_SHUTDOWN = WM_APP + 2;
    private const uint WM_UNREGISTER = WM_APP + 3;

    /// <summary>Tried in order if the requested hotkey is already taken by another application.</summary>
    public static readonly HotkeySettings[] Fallbacks =
    [
        new() { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, Key = "F12" },
        new() { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, Key = "F11" },
        new() { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, Key = "End" },
        new() { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, Key = "Pause" },
    ];

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly ConcurrentQueue<(HotkeySettings Request, TaskCompletionSource<HotkeySettings?> Tcs)> _requests = new();
    private uint _threadId;
    private bool _registered;

    public event Action? Pressed;
    public HotkeySettings? Active { get; private set; }

    private readonly string _purpose;

    /// <param name="purpose">Name used in log messages ("Emergency", "Pause").</param>
    public GlobalHotkeyService(string purpose = "Emergency")
    {
        _purpose = purpose;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Cyberpsychosis.Hotkey." + purpose };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Registers <paramref name="preferred"/>, or the first available fallback. Returns the hotkey that is
    /// now active, or null if none could be registered.
    /// </summary>
    public HotkeySettings? Register(HotkeySettings preferred, bool allowFallbacks = true)
    {
        var active = RegisterExact(preferred);
        if (active is not null || !allowFallbacks) return active;
        foreach (var f in Fallbacks)
        {
            active = RegisterExact(f);
            if (active is not null)
            {
                Log.Warn($"{_purpose} hotkey {preferred} unavailable; using fallback {f}.");
                return active;
            }
        }
        Log.Error($"No {_purpose.ToLowerInvariant()} hotkey could be registered. Use the tray menu or dashboard instead.");
        return null;
    }

    /// <summary>Attempts to register exactly this combination (replacing the current one).</summary>
    public HotkeySettings? RegisterExact(HotkeySettings hk)
    {
        var tcs = new TaskCompletionSource<HotkeySettings?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Enqueue((hk.Clone(), tcs));
        if (!PostThreadMessageW(_threadId, WM_REGISTER, 0, 0)) return null;
        return tcs.Task.Wait(TimeSpan.FromSeconds(3)) ? tcs.Task.Result : null;
    }

    /// <summary>Releases the current hotkey (if any). Used by optional hotkeys the user switched off.</summary>
    public void Unregister()
    {
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_UNREGISTER, 0, 0);
    }

    private void Loop()
    {
        _threadId = GetCurrentThreadId();
        PeekMessageW(out _, 0, 0, 0, 0); // force creation of the thread message queue
        _ready.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            switch (msg.message)
            {
                case WM_HOTKEY when (int)msg.wParam == HotkeyId:
                    Log.Info($"{_purpose} hotkey pressed.");
                    try { Pressed?.Invoke(); } catch (Exception ex) { Log.Error("Hotkey handler failed", ex); }
                    break;
                case WM_REGISTER:
                    while (_requests.TryDequeue(out var r)) r.Tcs.TrySetResult(DoRegister(r.Request));
                    break;
                case WM_UNREGISTER:
                    if (_registered) UnregisterHotKey(0, HotkeyId);
                    _registered = false;
                    Active = null;
                    break;
                case WM_SHUTDOWN:
                    if (_registered) UnregisterHotKey(0, HotkeyId);
                    _registered = false;
                    return;
            }
        }
    }

    private HotkeySettings? DoRegister(HotkeySettings hk)
    {
        if (!KeyTable.TryGetVirtualKey(hk.Key, out var vk)) return null;
        if (_registered) { UnregisterHotKey(0, HotkeyId); _registered = false; }
        uint mods = MOD_NOREPEAT;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Alt)) mods |= MOD_ALT;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Control)) mods |= MOD_CONTROL;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Shift)) mods |= MOD_SHIFT;
        if (hk.Modifiers.HasFlag(HotkeyModifiers.Win)) mods |= MOD_WIN;
        if (RegisterHotKey(0, HotkeyId, mods, vk))
        {
            _registered = true;
            Active = hk;
            Log.Info($"{_purpose} hotkey registered: {hk}");
            return hk;
        }
        Log.Warn($"RegisterHotKey({hk}) failed with Win32 error {Marshal.GetLastWin32Error()}.");
        // Restore the previously active hotkey if the new one failed.
        if (Active is not null && KeyTable.TryGetVirtualKey(Active.Key, out var oldVk) && !ReferenceEquals(Active, hk))
        {
            uint oldMods = MOD_NOREPEAT;
            if (Active.Modifiers.HasFlag(HotkeyModifiers.Alt)) oldMods |= MOD_ALT;
            if (Active.Modifiers.HasFlag(HotkeyModifiers.Control)) oldMods |= MOD_CONTROL;
            if (Active.Modifiers.HasFlag(HotkeyModifiers.Shift)) oldMods |= MOD_SHIFT;
            if (Active.Modifiers.HasFlag(HotkeyModifiers.Win)) oldMods |= MOD_WIN;
            _registered = RegisterHotKey(0, HotkeyId, oldMods, oldVk);
        }
        return null;
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_SHUTDOWN, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
        _ready.Dispose();
    }
}

/// <summary>Maps the key names used in settings to Win32 virtual-key codes.</summary>
public static class KeyTable
{
    private static readonly Dictionary<string, uint> Keys = Build();

    public static IReadOnlyCollection<string> Names => Keys.Keys;

    public static bool TryGetVirtualKey(string? name, out uint vk)
    {
        vk = 0;
        return name is not null && Keys.TryGetValue(name.Trim(), out vk);
    }

    public static string? NameForVirtualKey(uint vk) => Keys.FirstOrDefault(kv => kv.Value == vk).Key;

    private static Dictionary<string, uint> Build()
    {
        var d = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i <= 24; i++) d[$"F{i}"] = (uint)(0x70 + i - 1);
        for (var c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c;
        for (var n = 0; n <= 9; n++) d[$"D{n}"] = (uint)('0' + n);
        d["Pause"] = 0x13; d["End"] = 0x23; d["Home"] = 0x24; d["Insert"] = 0x2D; d["Delete"] = 0x2E;
        d["PageUp"] = 0x21; d["PageDown"] = 0x22; d["Scroll"] = 0x91; d["Escape"] = 0x1B; d["Space"] = 0x20;
        d["Back"] = 0x08; d["Tab"] = 0x09;
        return d;
    }
}
