using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cyberpsychosis.App.ViewModels;
using Cyberpsychosis.Audio;
using Cyberpsychosis.Overlay;
using Cyberpsychosis.Platform.Windows;
using Cyberpsychosis.Platform.Windows.Native;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// <c>--release-check &lt;file&gt;</c>: end-to-end check of a built/published exe with the real overlay, renderer
/// and audio device. Only runs with an isolated <c>CYBERPSYCHOSIS_HOME</c> (never touches the user's settings).
/// Draws effects on screen for about 1.5 minutes and plays sound at 15 % volume. Sequence: start → click-through
/// hit test → pause/resume (timer frozen) → restart timer → 1-minute duration auto-stop → unlimited session →
/// emergency stop → exit. Writes a PASS/FAIL report.
/// </summary>
public static class ReleaseCheck
{
    public static async Task<string> RunAsync(ApplicationHost host, MainViewModel vm)
    {
        var lines = new List<string>();
        var failures = 0;
        void Check(string name, bool ok, string detail = "") { lines.Add($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  — " + detail : "")}"); if (!ok) failures++; }
        void Info(string text) => lines.Add("INFO  " + text);
        var proc = Process.GetCurrentProcess();

        if (Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME") is not { Length: > 0 } home)
            return "REFUSED: --release-check only runs with CYBERPSYCHOSIS_HOME set to an isolated folder.";
        Info($"exe {Environment.ProcessPath}");
        Info($"version {vm.VersionText}, .NET {Environment.Version}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}");
        Info($"isolated home {home}");
        Info($"displays {string.Join(" | ", Monitors.Enumerate().Select((m, i) => m.DisplayLabel(i)))}");
        var startup = DateTime.Now - proc.StartTime;
        Check("startup to ready", startup.TotalSeconds < 10, $"{startup.TotalMilliseconds:0} ms");
        var runKeyBefore = StartupRegistration.IsEnabled();

        // Resources
        for (var i = 0; i < 100 && !host.Audio.Ready; i++) await Task.Delay(50);
        Check("audio engine ready", host.Audio.Ready);
        Check("sound library loaded from next to the exe", host.Audio.LibraryAvailable && host.Audio.LibraryProblems.Count == 0,
            $"{host.Audio.Engine?.Families.Count(f => AudioCueMap.IsLibraryCue(f.Id))} families");
        Check("starts in Simple Mode (new install)", !vm.AdvancedMode && vm.Sections.Count == 6 && vm.Nav.Any(n => n.ShowsAdvancedTag));
        Check("fresh install: Full Spectrum with every effect eligible",
            host.Settings.ActiveProfile == Effects.Presets.CreativeProfiles.FullSpectrum && host.Settings.Experience.Effects.Values.All(s => s.Enabled)
            && host.Settings.Experience.Effects.Count == host.Registry.All.Count);
        Check("effects not auto-started", !host.SessionRequested && host.Overlay.State == OverlayState.Stopped);

        // Session setup through the same view-models the user touches.
        var d = vm.Dashboard;
        d.AudioEnabled = true;
        d.AudioVolume = 15;
        host.Settings.Audio.SoundPack = AudioCueMap.LibraryPack;
        host.OnAudioChanged();
        d.Duration.SelectedOption = d.Duration.Options.First(o => o.Key == SessionDurationViewModel.CustomKey);
        d.Duration.CustomText = "1";
        d.Duration.ApplyCustomCommand.Execute(null);
        Check("custom duration 1 min set", host.SessionDurationMinutes == 1);
        var mem0 = proc.PrivateMemorySize64;

        // 1. Start
        var sw = Stopwatch.StartNew();
        host.StartEffects();
        while (host.Overlay.State != OverlayState.Running && sw.Elapsed.TotalSeconds < 10) await Task.Delay(20);
        Check("overlay running (D3D11 + shaders)", host.Overlay.State == OverlayState.Running && host.LastOverlayError is null,
            $"{sw.ElapsedMilliseconds} ms, adapter '{host.Overlay.Performance.Adapter}'");
        await Task.Delay(1500);
        Check("overlay windows exist", CountOverlayWindows() >= 1, $"{CountOverlayWindows()} window(s)");
        Check("click-through (system hit test never hits an overlay)", HitTestViolations() == 0);
        var perf = host.Overlay.Performance;
        Info($"fps {perf.Fps:0.0}, cpu/frame {perf.CpuFrameMs:0.00} ms, quads {perf.QuadsLastFrame}, spawns {host.Engine.Stats.TotalSpawns}");
        sw.Restart();
        while (host.Engine.Stats.TotalSpawns == 0 && sw.Elapsed.TotalSeconds < 20) await Task.Delay(100); // spawning is random
        Check("effects spawned", host.Engine.Stats.TotalSpawns > 0, $"{host.Engine.Stats.TotalSpawns} after {sw.Elapsed.TotalSeconds:0.0} s more");
        Check("remaining time shown", host.SessionRemaining is { TotalSeconds: > 20 and <= 60 }, d.Duration.RemainingText);

        // 2. Pause / resume
        host.TogglePause();
        await Task.Delay(500);
        var t1 = host.Engine.Stats.SessionTimerSeconds;
        await Task.Delay(2500);
        var t2 = host.Engine.Stats.SessionTimerSeconds;
        Check("pause: engine paused, timer frozen", host.IsPaused && host.Engine.Paused && Math.Abs(t2 - t1) < 0.3, $"timer {t1:0.0} → {t2:0.0}");
        host.TogglePause();
        await Task.Delay(1500);
        Check("resume: timer runs again", !host.IsPaused && host.Engine.Stats.SessionTimerSeconds > t2 + 0.5);

        // 3. Restart timer
        await Task.Delay(3000);
        d.Duration.RestartTimerCommand.Execute(null);
        await Task.Delay(600);
        Check("restart timer", host.Engine.Stats.SessionTimerSeconds < 1.5, $"timer {host.Engine.Stats.SessionTimerSeconds:0.0} s");
        Check("audio played through the device", (host.Audio.Engine?.Triggers ?? 0) > 0, $"{host.Audio.Engine?.Triggers} triggers, {host.Audio.Status}");

        // 4. Auto-stop at the 1-minute duration
        sw.Restart();
        while (host.SessionRequested && sw.Elapsed.TotalSeconds < 75) await Task.Delay(250);
        Check("session auto-stops at the duration", !host.SessionRequested && host.Engine.Stats.SessionLimitReached, $"after {sw.Elapsed.TotalSeconds:0} s more");
        sw.Restart();
        while (CountOverlayWindows() > 0 && sw.Elapsed.TotalSeconds < 10) await Task.Delay(100);
        Check("overlay windows removed after auto-stop", CountOverlayWindows() == 0, $"{sw.ElapsedMilliseconds} ms");

        // 5. Unlimited
        d.Duration.SelectedOption = d.Duration.Options.First(o => o.Key == SessionDurationViewModel.UnlimitedKey);
        host.StartEffects();
        sw.Restart();
        while (host.Overlay.State != OverlayState.Running && sw.Elapsed.TotalSeconds < 10) await Task.Delay(20);
        await Task.Delay(5000);
        Check("unlimited session runs without auto-stop", host.SessionRequested && host.Engine.Config.SessionLimitSeconds == 0 && host.SessionRemaining is null);

        // 6. Emergency stop
        sw.Restart();
        host.EmergencyStop("release-check");
        var windowsGoneMs = sw.ElapsedMilliseconds; // EmergencyStop is synchronous for the overlay
        Check("emergency stop removes every overlay window", CountOverlayWindows() == 0, $"{windowsGoneMs} ms");
        while (host.SessionRequested && sw.Elapsed.TotalSeconds < 2) await Task.Delay(10); // UI state is posted to the dispatcher
        Check("emergency stop updates the UI state", !host.SessionRequested, $"{sw.ElapsedMilliseconds} ms");
        Check("emergency stop silences audio", host.Audio.ActiveVoices == 0);

        // 7. Resources and system
        await Task.Delay(1500);
        GC.Collect();
        proc.Refresh();
        var mem1 = proc.PrivateMemorySize64;
        Info($"private memory {mem0 / 1048576.0:0} MB before effects → {mem1 / 1048576.0:0} MB after stop; threads {proc.Threads.Count}; handles {proc.HandleCount}");
        Check("no runaway memory after the run", mem1 < mem0 + 400L * 1048576, $"+{(mem1 - mem0) / 1048576.0:0} MB");
        Check("HKCU Run (launch at startup) unchanged", StartupRegistration.IsEnabled() == runKeyBefore);
        Check("settings saved in the isolated home", File.Exists(Path.Combine(home, "settings.json")));

        lines.Add(failures == 0 ? $"ALL {lines.Count(l => !l.StartsWith("INFO"))} CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
        return string.Join(Environment.NewLine, lines);
    }

    private static int HitTestViolations()
    {
        var bad = 0;
        foreach (var m in Monitors.Enumerate())
            for (var fx = 0.1; fx < 1; fx += 0.2)
            for (var fy = 0.1; fy < 1; fy += 0.2)
            {
                var p = new POINT { X = m.Bounds.Left + (int)(m.Bounds.Width * fx), Y = m.Bounds.Top + (int)(m.Bounds.Height * fy) };
                if (ClassOf(NativeMethods.WindowFromPoint(p)) == "CyberpsychosisOverlayWindow") bad++;
            }
        return bad;
    }

    public static int CountOverlayWindows()
    {
        var n = 0;
        EnumWindows((h, _) => { if (ClassOf(h) == "CyberpsychosisOverlayWindow") n++; return true; }, 0);
        return n;
    }

    private static string ClassOf(nint h)
    {
        var cls = new StringBuilder(256);
        GetClassNameW(h, cls, cls.Capacity);
        return cls.ToString();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);
}
