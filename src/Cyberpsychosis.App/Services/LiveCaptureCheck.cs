using System.IO;
using System.Runtime.InteropServices;
using Cyberpsychosis.App.ViewModels;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Overlay;
using Cyberpsychosis.Platform.Windows;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// <c>--live-check &lt;file&gt;</c>: on-screen verification of the Live screen frame source with the real overlay and
/// Windows Graphics Capture. Owner-approved, about 20 seconds, isolated <c>CYBERPSYCHOSIS_HOME</c> only.
/// Compares global and session exclusion during live previews, switches to Procedural and exercises
/// emergency stop. Records counters and affinity only. Nothing captured is saved.
/// </summary>
public static class LiveCaptureCheck
{
    public static async Task<string> RunAsync(ApplicationHost host, MainViewModel vm)
    {
        var lines = new List<string>();
        var failures = 0;
        void Check(string name, bool ok, string detail = "") { lines.Add($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  — " + detail : "")}"); if (!ok) failures++; }
        void Info(string text) => lines.Add("INFO  " + text);

        if (Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME") is not { Length: > 0 } home)
            return "REFUSED: --live-check only runs with CYBERPSYCHOSIS_HOME set to an isolated folder.";
        Info($"version {vm.VersionText}, {RuntimeInformation.OSDescription}");
        Info($"isolated home {home}");
        var monitors = Monitors.Enumerate();
        Info($"displays {string.Join(" | ", monitors.Select((m, i) => m.DisplayLabel(i)))}");
        Check("Windows Graphics Capture supported", FrameSourceService.LiveSupported);

        // Live screen with consent (isolated test home; the owner approved this on-screen test).
        var fs = host.Settings.Global.FrameSource;
        host.Settings.Global.Display.ShowEffectsInScreenShares = false;
        fs.Mode = FrameSourceMode.LiveScreen;
        fs.LiveConsent = true;
        fs.CaptureFps = 30;
        fs.HistoryFrames = 3;
        host.Settings.Experience.Effects["frame-multiplication"].Enabled = true;
        host.OnGlobalChanged();
        await FrameSourceService.RequestBorderlessAsync();

        // Compile the shaders first (a cold cache under load can take a minute), then wait for the overlay to run,
        // so the timed capture window measures capture, not shader compilation.
        var compile = System.Diagnostics.Stopwatch.StartNew();
        await Task.Run(Rendering.GraphicsDevice.WarmShaderCache);
        Info($"shader cache ready after {compile.Elapsed.TotalSeconds:0.0} s");
        host.Preview("frame-multiplication");
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (host.Overlay.State != OverlayState.Running && wait.Elapsed.TotalSeconds < 60) await Task.Delay(100);
        Check("overlay running before the capture window", host.Overlay.State == OverlayState.Running, $"{wait.ElapsedMilliseconds} ms");

        var fpsSamples = new List<double>();
        var cpuSamples = new List<double>();
        OverlayManager.FrameSourceStats? first = null, last = null;
        string? liveStatus = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var nextPreview = 0.0;
        string[] previews = ["frame-multiplication", "recursive-window-echo", "frame-dislocation", "temporal-stutter"];
        var previewIndex = 0;
        bool sharing = false;
        while (clock.Elapsed.TotalSeconds < 16)
        {
            if (!sharing && clock.Elapsed.TotalSeconds >= 5)
            {
                var normal = host.Overlay.FrameSourceCounters;
                Check("normal Live Screen verifies global exclusion", normal.ActiveCaptures > 0 &&
                    normal.ExcludedWindows == normal.ActiveCaptures, host.Overlay.CaptureVisibility);
                host.Settings.Global.Display.ShowEffectsInScreenShares = true;
                host.OnGlobalChanged();
                sharing = true;
            }
            if (clock.Elapsed.TotalSeconds >= nextPreview)
            {
                host.Preview(previews[previewIndex++ % previews.Length]);
                nextPreview += 2.5;
            }
            await Task.Delay(250);
            var st = host.Overlay.FrameSourceCounters;
            if (st.FramesCopied > 0) first ??= st;
            last = st;
            if (host.Overlay.FrameSourceStatus is { Mode: FrameSourceMode.LiveScreen } s) liveStatus = s.Text;
            var perf = host.Overlay.Performance;
            if (!perf.Idle && perf.Fps > 0) { fpsSamples.Add(perf.Fps); cpuSamples.Add(perf.CpuFrameMs); }
        }

        Info($"status: {liveStatus ?? "(none)"}");
        Check("live capture became active", host.Overlay.FrameSourceStatus is { Mode: FrameSourceMode.LiveScreen, Active: true }, liveStatus ?? "");
        var frames = last?.FramesCopied ?? 0;
        Check("frames received from Windows Graphics Capture", frames > 60, $"{frames} frames in ~16 s (cap 30 fps)");
        var growth = (last?.FramesCopied ?? 0) - (first?.FramesCopied ?? 0);
        Check("capture keeps delivering new frames", growth > 30, $"+{growth}");
        var size = last is null ? "—" : $"{last.CaptureWidth}×{last.CaptureHeight}";
        Check("captured texture matches a display at native resolution",
            last is not null && monitors.Any(m => m.Bounds.Width == last.CaptureWidth && m.Bounds.Height == last.CaptureHeight), size);
        Check("frame copies sampled the live screen", (last?.ScreenDraws ?? 0) > 50,
            $"{last?.ScreenDraws} live draws, {last?.ProceduralDraws} procedural (only before the first frame), {last?.PictureDraws} picture");
        Check("sharing uses verified session filters or retains global exclusion",
            last is { ActiveCaptures: > 0 } && (last.DisplaySessionsFiltered
                ? last.EligibleWindows == last.ActiveCaptures
                : last.ExcludedWindows == last.ActiveCaptures),
            $"Session filters: {last?.DisplaySessionsFiltered}. {host.Overlay.CaptureVisibility}");
        if (fpsSamples.Count > 0)
            Info($"overlay while capturing: {fpsSamples.Average():0} fps average, CPU {cpuSamples.Average():0.00} ms/frame (max {cpuSamples.Max():0.00})");
        Check("renderer stays responsive while capturing", cpuSamples.Count > 0 && cpuSamples.Average() < 8, cpuSamples.Count > 0 ? $"{cpuSamples.Average():0.00} ms" : "no samples");

        // Switching away releases the capture and lifts the exclusion (recordings show the overlay again).
        fs.Mode = FrameSourceMode.Procedural;
        host.OnGlobalChanged();
        host.Preview("frame-multiplication");
        await Task.Delay(1200);
        var after = host.Overlay.FrameSourceCounters;
        Check("switching to Procedural releases the capture", after.ActiveCaptures == 0 && after.ExcludedWindows == 0,
            $"{after.ActiveCaptures} capture(s), {after.ExcludedWindows} excluded window(s)");

        // Emergency stop with live capture running.
        fs.Mode = FrameSourceMode.LiveScreen;
        host.OnGlobalChanged();
        host.Preview("frame-multiplication");
        await Task.Delay(1500);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        host.EmergencyStop("live-check");
        while (host.Overlay.State != OverlayState.Stopped && sw.ElapsedMilliseconds < 3000) await Task.Delay(10);
        Check("emergency stop ends capture and removes overlays", host.Overlay.State == OverlayState.Stopped && host.Overlay.FrameSourceStatus.Mode == FrameSourceMode.Procedural,
            $"{sw.ElapsedMilliseconds} ms");

        var imagesWritten = Directory.EnumerateFiles(home, "*.*", SearchOption.AllDirectories)
            .Count(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase));
        Check("no captured frame was written to disk", imagesWritten == 0, $"{imagesWritten} image files in the test home");

        lines.Add(failures == 0 ? $"ALL {lines.Count(l => l.StartsWith("PASS"))} CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
        return string.Join(Environment.NewLine, lines);
    }
}
