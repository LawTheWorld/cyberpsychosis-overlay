// Capture probe: verification level 3 ("present in an actual captured frame") for screen sharing.
// ON SCREEN for about 40 seconds, owner approval only. It runs the real OverlayManager with a static, non-flashing
// test marker (a magenta square drawn through the normal effect pipeline and safety caps), then starts a SEPARATE
// process that captures the way Discord / OBS do (DXGI Desktop Duplication, Windows Graphics Capture of the display
// without any exclusion list, GDI BitBlt, and Windows Graphics Capture of the Stream View window). The child copies
// only a few small rectangles to the CPU, compares them with the expected colours and discards them. Nothing is
// saved, uploaded or streamed. It cannot verify what a remote Discord viewer receives (level 4).
// Usage: CaptureProbe --out result.txt
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Cyberpsychosis.CaptureProbe;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Overlay;
using Cyberpsychosis.Platform.Windows;

if (args.Contains("--capture")) return Capturer.Run(args);

var outFile = ArgOf("--out") ?? "capture-probe.txt";
var report = new StringBuilder();
int pass = 0, fail = 0;
void Line(string s) { Console.WriteLine(s); report.AppendLine(s); }
void Check(string name, bool ok, string detail) { if (ok) pass++; else fail++; Line($"{(ok ? "PASS" : "FAIL")}  {name}  — {detail}"); }
void Info(string s) => Line($"INFO  {s}");

// Isolated data folder (shader cache, logs): never the owner's %APPDATA%\Cyberpsychosis.
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME")))
    Environment.SetEnvironmentVariable("CYBERPSYCHOSIS_HOME", Path.Combine(Path.GetTempPath(), "cyberpsychosis-probe-home"));
Log.Initialize(Path.Combine(Path.GetTempPath(), "cyberpsychosis-probe-logs"));
var warm = Stopwatch.StartNew();
Cyberpsychosis.Rendering.GraphicsDevice.WarmShaderCache(); // compile before anything is on screen
Info($"shader cache ready after {warm.Elapsed.TotalSeconds:0.0} s");
var primary = Monitors.Enumerate().First(m => m.IsPrimary);
Info($"Windows {Environment.OSVersion.Version}, primary {primary.DeviceName} {primary.Bounds.Width}x{primary.Bounds.Height} @ {primary.Dpi} dpi, {Monitors.Enumerate().Count} display(s)");
var marker = new Rectangle(primary.Bounds.Left + 100, primary.Bounds.Top + 100, 200, 200);
var markerArg = FormattableString.Invariant($"{marker.X},{marker.Y},{marker.Width},{marker.Height}");

var registry = EffectRegistry.CreateDefault();
registry.Register(new CaptureMarkerEffect(marker));
var settings = new AppSettings { Experience = BuiltInPresets.DefaultExperience(registry) };
var es = registry.Find(CaptureMarkerEffect.Id)!.Metadata.CreateDefaultSettings();
es.Enabled = true;
settings.Experience.Effects[CaptureMarkerEffect.Id] = es;
settings.Experience.MasterIntensity = 1;
var g = settings.Global;
g.FrameSource.Mode = FrameSourceMode.LiveScreen;
g.FrameSource.LiveConsent = true; // owner-approved run; capture stays on the GPU like the app
g.FrameSource.CaptureFps = 30;
if (g.Gaming is not null) g.Gaming.YieldToExclusiveFullscreen = false;

var engine = new EffectEngine(registry, EngineConfig.Build(settings, registry));
using var overlay = new OverlayManager(engine, Options());
OverlayOptions Options() => OverlayOptions.From(g) with { AutoStopWhenIdle = false, TrackWindows = false };
void Apply() { overlay.UpdateOptions(Options()); engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, CaptureMarkerEffect.Id, primary.DeviceName)); overlay.Wake(); }

overlay.EnsureRunning();
Apply();
var sw = Stopwatch.StartNew();
while (overlay.State != OverlayState.Running && sw.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(50);
if (overlay.State != OverlayState.Running)
{
    Line("FAIL  overlay did not start; aborting (see %TEMP%\\cyberpsychosis-probe-logs).");
    overlay.Stop(TimeSpan.FromSeconds(5));
    File.WriteAllText(outFile, report.ToString());
    return 2;
}
Check("overlay running", overlay.State == OverlayState.Running, $"{sw.ElapsedMilliseconds} ms");
Thread.Sleep(1500);

Dictionary<string, (double Marker, double? Backdrop, string Raw)> Capture(string methods, nint hwnd = 0, Rectangle? backdrop = null)
{
    var a = $"--capture --methods {methods} --marker {markerArg} --hwnd {hwnd}";
    if (backdrop is { } b) a += FormattableString.Invariant($" --backdrop {b.X},{b.Y},{b.Width},{b.Height}");
    var psi = new ProcessStartInfo(Environment.ProcessPath!, a) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
    using var p = Process.Start(psi)!;
    var output = p.StandardOutput.ReadToEnd();
    if (!p.WaitForExit(20000)) { p.Kill(); }
    var results = new Dictionary<string, (double, double?, string)>();
    foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (!line.StartsWith("RESULT ")) continue;
        var kv = line[7..].Split(' ').Select(t => t.Split('=', 2)).Where(t => t.Length == 2).ToDictionary(t => t[0], t => t[1]);
        var m = kv["method"];
        double mk = kv.TryGetValue("marker", out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : -1;
        double? bd = kv.TryGetValue("backdrop", out var bv) && bv != "n/a" ? double.Parse(bv, CultureInfo.InvariantCulture) : null;
        results[m] = (mk, bd, line[7..]);
    }
    return results;
}

void Phase(string title, Action setup, double settleSeconds = 3)
{
    Line("");
    Line($"== {title}");
    setup();
    Apply();
    Thread.Sleep(TimeSpan.FromSeconds(settleSeconds));
    var s = overlay.Streaming;
    Info($"overlay: {overlay.CaptureVisibility} sessions filtered={s.SessionsFiltered}, captures={overlay.FrameSourceCounters.ActiveCaptures}");
}

string Fmt((double Marker, double? Backdrop, string Raw) r) => r.Raw;

// A. Live Screen, sharing OFF: the original protection. The probe must report the marker ABSENT (control).
Phase("A. Live Screen, Show Effects in Screen Shares OFF (control: expect hidden)", () => { g.Display.ShowEffectsInScreenShares = false; g.Display.StreamingMode = StreamingMode.EntireScreen; });
var a = Capture("dda,wgc,gdi");
foreach (var (m, r) in a) Check($"A {m}: overlay hidden from capture", r.Marker is >= 0 and < 0.05, Fmt(r));

// B. Live Screen, sharing ON: overlays eligible, Live Screen filters them per session.
Phase("B. Live Screen, sharing ON, entire screen", () => g.Display.ShowEffectsInScreenShares = true);
var sb = overlay.Streaming;
Check("B internal Live Screen sessions verified their exclusion list", sb.SessionsFiltered && sb.LiveCaptureActive, $"filtered={sb.SessionsFiltered}, live={sb.LiveCaptureActive}");
Check("B Windows reports every overlay eligible", sb.Overlays > 0 && sb.EligibleOverlays == sb.Overlays, $"{sb.EligibleOverlays}/{sb.Overlays}");
var b = Capture("dda,wgc,gdi");
foreach (var (m, r) in b) Check($"B {m}: effects present in a third-party display capture", r.Marker >= 0.9, Fmt(r));

// C. Procedural (no capture at all): eligible without the setting (pre-existing behaviour).
Phase("C. Procedural source, sharing OFF", () => { g.Display.ShowEffectsInScreenShares = false; g.FrameSource.Mode = FrameSourceMode.Procedural; });
foreach (var (m, r) in Capture("dda,wgc")) Check($"C {m}: effects present", r.Marker >= 0.9, Fmt(r));

// D. Stream View (Live Screen again), first covered by an opaque backdrop window, then on top of it.
g.FrameSource.Mode = FrameSourceMode.LiveScreen;
Phase("D. Stream View", () => { g.Display.ShowEffectsInScreenShares = true; g.Display.StreamingMode = StreamingMode.StreamView; }, 4);
var hwnd = overlay.StreamViewHandle;
var sd = overlay.Streaming;
Check("D Stream View opened and filtered from its own capture", hwnd != 0 && sd.StreamViewOpen && sd.StreamViewFiltered && sd.StreamViewFrames > 0,
    $"hwnd=0x{hwnd:X} open={sd.StreamViewOpen} filtered={sd.StreamViewFiltered} desktopFrames={sd.StreamViewFrames}");
Check("D overlays stay eligible for entire-screen shares", sd.Overlays > 0 && sd.EligibleOverlays == sd.Overlays, $"{sd.EligibleOverlays}/{sd.Overlays}");
if (hwnd != 0)
{
    GetWindowRect(hwnd, out var wr);
    var viewRect = Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
    // Centre of the Stream View's own screen area: what the display shows there must appear in it (never itself).
    var inner = Rectangle.Inflate(viewRect, -viewRect.Width / 4, -viewRect.Height / 4);
    using var backdrop = new Backdrop(Rectangle.Inflate(viewRect, 40, 40), Capturer.Backdrop);
    Info($"backdrop window created: {backdrop.Created}");

    backdrop.Raise();               // D1: Stream View fully covered (typical: behind the game)
    Thread.Sleep(1200);
    var d1 = Capture("window,dda", hwnd, inner);
    if (d1.TryGetValue("dda", out var r0)) Info($"D1 display capture (backdrop should cover the Stream View here): {Fmt(r0)}");
    if (d1.TryGetValue("window", out var r1))
    {
        Check("D1 covered Stream View: window capture contains the effects", r1.Marker >= 0.9, Fmt(r1));
        Check("D1 covered Stream View: window capture shows the live desktop", r1.Backdrop >= 0.9, Fmt(r1));
    }
    else Check("D1 window capture", false, "no result");

    // D2: Stream View visible on top of the backdrop (temporarily topmost for the probe only; the app never does this).
    SetWindowPos(hwnd, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    Thread.Sleep(1200);
    var d2 = Capture("window,dda", hwnd, inner);
    if (d2.TryGetValue("window", out var r2))
    {
        Check("D2 visible Stream View: effects present", r2.Marker >= 0.9, Fmt(r2));
        Check("D2 visible Stream View: no self-capture (shows what is behind it)", r2.Backdrop >= 0.9, Fmt(r2));
    }
    if (d2.TryGetValue("dda", out var r3)) Info($"D2 display capture while Stream View is visible: {Fmt(r3)}");
    SetWindowPos(hwnd, -2 /* HWND_NOTOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
}

// E. Stop: every overlay and the Stream View disappear within the bounded stop.
Line("");
var stopWatch = Stopwatch.StartNew();
engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
var stopped = overlay.Stop(TimeSpan.FromSeconds(2));
Check("E stop removes overlays and the Stream View", stopped && CountWindows("CyberpsychosisOverlayWindow") == 0 && CountWindows(StreamViewWindow.ClassName) == 0,
    $"{stopWatch.ElapsedMilliseconds} ms; overlays left {CountWindows("CyberpsychosisOverlayWindow")}, stream views left {CountWindows(StreamViewWindow.ClassName)}");

Line("");
Line(fail == 0 ? $"ALL {pass} CHECKS PASSED" : $"{fail} OF {pass + fail} CHECKS FAILED");
Line("Level 4 (what a remote Discord viewer receives) is not covered by this probe.");
File.WriteAllText(outFile, report.ToString());
Log.Shutdown();
return fail == 0 ? 0 : 1;

string? ArgOf(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static int CountWindows(string cls)
{
    var n = 0;
    EnumWindows((h, _) =>
    {
        var sb = new StringBuilder(256);
        GetClassNameW(h, sb, sb.Capacity);
        if (sb.ToString() == cls) n++;
        return true;
    }, 0);
    return n;
}


[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);
[DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);
[DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out WinRect rect);
[DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

delegate bool EnumWindowsProc(nint hwnd, nint lParam);

[StructLayout(LayoutKind.Sequential)]
struct WinRect { public int Left, Top, Right, Bottom; }

/// <summary>Static test marker: one solid magenta square, drawn through <see cref="EffectRenderContext.Add"/> (safety caps apply). QA only, never registered by the app.</summary>
sealed class CaptureMarkerEffect(Rectangle rect) : EffectDefinition
{
    public const string Id = "qa-capture-marker";
    public override EffectMetadata Metadata { get; } = new()
    {
        Id = Id, Code = "QA", Name = "Capture probe marker", Description = "Static square for the capture probe.",
        Category = EffectCategory.WindowGlitches, Weight = 0,
        Parameters =
        [
            ParameterDescriptor.StrengthParam(1),
            ParameterDescriptor.DurationParam(120, 1, 120),
            ParameterDescriptor.OpacityParam(1),
        ],
    };
    public override EffectInstance CreateInstance(SpawnContext ctx) => new Instance(ctx, rect);

    private sealed class Instance(SpawnContext ctx, Rectangle r) : EffectInstance(ctx)
    {
        protected override double AttackSeconds => 0.05;
        public override void Render(EffectRenderContext ctx)
            => ctx.Add(Quads.Solid(new RectF(r.X, r.Y, r.Width, r.Height), new System.Numerics.Vector4(1f, 0f, 200f / 255f, 1f), 1f));
    }
}
