// Overlay smoke test: renders every effect on the real overlay, verifies click-through with the
// system hit test, captures a screenshot, measures cost and verifies that stopping removes every
// overlay window. Usage: OverlaySmoke [--shot <png>] [--seconds <n>] [--session] [--effects id1,id2] [--quality 0..100] [--no-adaptive]
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Overlay;
using Cyberpsychosis.Platform.Windows;
using Cyberpsychosis.Platform.Windows.Native;

var shot = Arg("--shot");
var seconds = double.Parse(Arg("--seconds") ?? "5", System.Globalization.CultureInfo.InvariantCulture);
var session = args.Contains("--session") || args.Contains("--timeline");
// --shot-delay <s>: seconds after start-up before the screenshot (default 1.5).
var shotDelay = double.Parse(Arg("--shot-delay") ?? "1.5", System.Globalization.CultureInfo.InvariantCulture);
Log.Initialize(Path.Combine(Path.GetTempPath(), "cyberpsychosis-smoke-logs"));
Log.LineWritten += Console.WriteLine;

var registry = EffectRegistry.CreateDefault();
var settings = new AppSettings { Experience = BuiltInPresets.DefaultExperience(registry) };
settings.Experience.MasterIntensity = 1;
foreach (var (id, es) in settings.Experience.Effects)
{
    var meta = registry.Find(id)!.Metadata;
    es.Enabled = true;
    es.Values[ParamKeys.Strength] = 0.9;
    if (!session) es.Values[ParamKeys.Duration] = meta.Find(ParamKeys.Duration)!.Max;
}
if (session)
{
    settings.Experience.Instability.Level = 90;
    settings.Experience.MasterFrequency = 2;
}

// --quality <0..100>: Visual Quality slider for the run (default: settings default).
if (Arg("--quality") is { } qa) settings.Global.Performance.VisualQuality = double.Parse(qa, System.Globalization.CultureInfo.InvariantCulture);
settings.Global.Performance.AutoQuality = !args.Contains("--no-adaptive");
// --timeline: session with the example intensity timeline at 4x speed (100 -> 70 -> 100 -> 40 -> 100 % in ~9 s).
if (args.Contains("--timeline"))
{
    session = true;
    settings.Experience.Timeline = Cyberpsychosis.Core.Timeline.IntensityTimeline.Example();
    settings.Experience.Timeline.Speed = 4;
}
var engine = new EffectEngine(registry, EngineConfig.Build(settings, registry));
using var overlay = new OverlayManager(engine, OverlayOptions.From(settings.Global) with { AutoStopWhenIdle = !session });
overlay.StateChanged += s => Console.WriteLine($"[smoke] overlay state: {s}");

var proc = Process.GetCurrentProcess();
overlay.EnsureRunning();
if (session) engine.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
else
{
    // --effects id1,id2 previews only those effects (default: all).
    var only = Arg("--effects")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var def in registry.All)
        if (only is null || only.Contains(def.Metadata.Id)) engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, def.Metadata.Id));
}
overlay.Wake();

var sw = Stopwatch.StartNew();
while (overlay.State != OverlayState.Running && sw.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(20);
Console.WriteLine($"[smoke] running after {sw.ElapsedMilliseconds} ms");
Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(shotDelay, 0.2, 20)));

// Click-through: the system hit test at several points must never return an overlay window.
var bad = 0;
foreach (var m in Monitors.Enumerate())
{
    for (var fx = 0.1; fx < 1; fx += 0.2)
    for (var fy = 0.1; fy < 1; fy += 0.2)
    {
        var p = new POINT { X = m.Bounds.Left + (int)(m.Bounds.Width * fx), Y = m.Bounds.Top + (int)(m.Bounds.Height * fy) };
        var h = NativeMethods.WindowFromPoint(p);
        var cls = new StringBuilder(256);
        GetClassNameW(h, cls, cls.Capacity);
        if (cls.ToString() == "CyberpsychosisOverlayWindow") bad++;
    }
}
Console.WriteLine($"[smoke] click-through hit-test violations: {bad}");
Console.WriteLine($"[smoke] overlay windows present while running: {CountOverlayWindows()}");

if (shot is not null)
{
    var vs = SystemInformationVirtualScreen();
    using var bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size, CopyPixelOperation.SourceCopy);
    bmp.Save(shot, ImageFormat.Png);
    Console.WriteLine($"[smoke] screenshot saved: {shot}");
}

proc.Refresh();
var cpu0 = proc.TotalProcessorTime;
var t0 = sw.Elapsed;
var statsLog = Stopwatch.StartNew();
while (sw.Elapsed.TotalSeconds < seconds)
{
    Thread.Sleep(250);
    if (statsLog.ElapsedMilliseconds > 1000)
    {
        statsLog.Restart();
        var perf = overlay.Performance;
        var st = engine.Stats;
        if (st.TimelineState != Cyberpsychosis.Effects.Timeline.TimelineState.Stopped || args.Contains("--timeline"))
            Console.WriteLine($"[smoke] timeline {st.TimelineState} t={engine.LivePlayhead:0.0}s master={engine.LiveMaster * 100:0}% source={st.MasterSource} last='{st.LastTimelineEvent}'");
        Console.WriteLine($"[smoke] fps={perf.Fps:0.0} cpuFrame={perf.CpuFrameMs:0.00}ms quads={perf.QuadsLastFrame} quality={RenderQuality.TierName(perf.Quality.Tier)}/aa{perf.Quality.AaSamples}/lvl{perf.Quality.AdaptiveLevel} active={st.ActiveInstances} level={st.InstabilityLevel:0} spawns={st.TotalSpawns} adapter='{perf.Adapter}'");
    }
}
proc.Refresh();
var cpuPct = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / (sw.Elapsed - t0).TotalMilliseconds / Environment.ProcessorCount * 100;
Console.WriteLine($"[smoke] process CPU while rendering: {cpuPct:0.00}% of all cores");

var stopWatch = Stopwatch.StartNew();
engine.Enqueue(new EngineCommand(EngineCommandKind.StopAll));
var stopped = overlay.Stop(TimeSpan.FromSeconds(2));
Console.WriteLine($"[smoke] stop returned {stopped} in {stopWatch.ElapsedMilliseconds} ms; overlay windows remaining: {CountOverlayWindows()}");
Log.Shutdown();
return bad == 0 && stopped && CountOverlayWindows() == 0 ? 0 : 1;

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static int CountOverlayWindows()
{
    var n = 0;
    EnumWindows((h, _) =>
    {
        var cls = new StringBuilder(256);
        GetClassNameW(h, cls, cls.Capacity);
        if (cls.ToString() == "CyberpsychosisOverlayWindow") n++;
        return true;
    }, 0);
    return n;
}

static Rectangle SystemInformationVirtualScreen()
    => new(NativeMethods.GetSystemMetrics(76), NativeMethods.GetSystemMetrics(77), NativeMethods.GetSystemMetrics(78), NativeMethods.GetSystemMetrics(79));

[DllImport("user32.dll", CharSet = CharSet.Unicode)]
static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);

[DllImport("user32.dll")]
static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);

delegate bool EnumWindowsProc(nint hwnd, nint lParam);
