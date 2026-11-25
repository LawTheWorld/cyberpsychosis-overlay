// Off-screen still renderer for visual QA. Renders effects through the real shader pipeline into an
// offscreen texture (OffscreenTarget) and composites them over a synthetic backdrop. Nothing is drawn on
// screen and nothing is captured from the desktop. Deterministic (fixed seed, fixed time steps).
//
// Usage: RenderStill --out <dir> [--effects id1,id2] [--times 0.5,1.2] [--size 1920x1080] [--dpi 1]
//                    [--seed 7] [--zoom 4] [--quality 0..100] [--combined] [--sheet name.png]
//   one PNG per effect × time (or one per time with --combined), plus a nearest-neighbour zoomed crop
//   of the busiest area (<name>_zoom.png) for pixel-level inspection.
//
//        RenderStill --bench <frames> [--size WxH] [--quality N] [--preset CYBERPSYCHO]
//   Frame source: [--image picture.png] uses that picture as the custom-image source; [--screen-backdrop] feeds the
//   synthetic backdrop through the live-screen shader path (Screen kind), showing how copies duplicate what is
//   under them. Nothing is captured from the real desktop.
//   off-screen benchmark: (1) a real session on the preset (scheduler, director, episodes) and (2) every
//   effect previewed at once. Reports quads, CPU ms (engine update + render) and GPU ms (draw + copy +
//   readback, minus the cost of reading back an empty frame). Nothing is drawn on screen.
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Cyberpsychosis.Rendering;

var inv = CultureInfo.InvariantCulture;
var outDir = Arg("--out") ?? "stills";
var size = (Arg("--size") ?? "1920x1080").Split('x').Select(int.Parse).ToArray();
var (w, h) = (size[0], size[1]);
var dpi = float.Parse(Arg("--dpi") ?? "1", inv);
var seed = int.Parse(Arg("--seed") ?? "7", inv);
var zoom = int.Parse(Arg("--zoom") ?? "4", inv);
var times = (Arg("--times") ?? "0.6,1.4").Split(',').Select(s => double.Parse(s, inv)).ToArray();
var quality = Arg("--quality") is { } q ? double.Parse(q, inv) : (double?)null;
var combined = args.Contains("--combined");
var sheetPath = Arg("--sheet");
var sheetTiles = new List<(string Name, byte[] Img)>();
Directory.CreateDirectory(outDir);

var registry = EffectRegistry.CreateDefault();
if (Arg("--bench") is { } benchArg)
{
    Bench(int.Parse(benchArg, inv), Arg("--preset") ?? "CYBERPSYCHO");
    return;
}

void Bench(int frames, string presetName)
{
    var preset = BuiltInPresets.Create(registry).First(p => p.Name == presetName);
    var bs = new AppSettings { Experience = preset.Experience.Clone() };
    registry.NormalizeExperience(bs.Experience);
    bs.Experience.Instability.Mode = InstabilityMode.Manual;
    bs.Experience.Instability.Level = 100;
    var surf = new DisplaySurface(0, @"\\.\BENCH", new RectF(0, 0, w, h), true, dpi);
    IReadOnlyList<DisplaySurface> list = [surf];
    var rq = RenderQuality.FromSlider(quality ?? 100);
    using var g = GraphicsDevice.Create();
    using var t = new OffscreenTarget(g, w, h);
    var px = new byte[w * h * 4];
    var b = new QuadBatch(8192);
    Console.WriteLine($"adapter: {g.AdapterName}{(g.IsWarp ? " (WARP)" : "")}, {w}x{h}, quality {rq.Requested:0} ({RenderQuality.TierName(rq.Tier)}), {frames} frames");

    // Readback baseline: an empty frame.
    var empty = new List<double>();
    for (var i = 0; i < 60; i++)
    {
        var sw0 = System.Diagnostics.Stopwatch.StartNew();
        t.RenderAndRead(ReadOnlySpan<QuadInstance>.Empty, Vector2.Zero, new Vector2(w, h), 0, px, rq, (uint)i);
        empty.Add(sw0.Elapsed.TotalMilliseconds);
    }
    var baseline = empty.Skip(10).OrderBy(x => x).ElementAt(empty.Count / 2 - 5);

    void Run(string label, EffectEngine e)
    {
        e.Detail = rq.Detail;
        e.TemporalDetail = rq.Temporal;
        var cpu = new List<double>(); var gpu = new List<double>(); var quads = new List<int>();
        for (var f = 0; f < frames; f++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            e.Update(1 / 60.0, list);
            b.Clear();
            var n = e.Render(surf, b);
            cpu.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart();
            t.RenderAndRead(b.AsSpan(), Vector2.Zero, new Vector2(w, h), f / 60f, px, rq, (uint)f);
            gpu.Add(Math.Max(0, sw.Elapsed.TotalMilliseconds - baseline));
            quads.Add(n);
        }
        static string P(List<double> v)
        {
            var o = v.Skip(30).OrderBy(x => x).ToList();
            var slow = v.Skip(30).Select((x, i) => (x, i: i + 30)).Where(p => p.x > 8.3).Select(p => p.i).ToList();
            return $"avg {o.Average():0.000} p95 {o[(int)(o.Count * 0.95)]:0.000} max {o[^1]:0.000} (>8.3 ms: {slow.Count} frames{(slow.Count > 0 ? " at " + string.Join(",", slow.Take(6)) : "")})";
        }
        Console.WriteLine($"{label}: quads avg {quads.Average():0} max {quads.Max()} | CPU ms {P(cpu)} | GPU ms {P(gpu)}");
    }

    var session = new EffectEngine(registry, EngineConfig.Build(bs, registry), new SeededRandom(seed));
    session.Enqueue(new EngineCommand(EngineCommandKind.StartSession));
    Run($"{presetName} session", session);
    Console.WriteLine($"  spawns {session.Stats.TotalSpawns}, events {session.Stats.EventsStarted}, episodes {session.Episodes.EpisodesStarted}");

    foreach (var es in bs.Experience.Effects.Values) es.Enabled = true;
    var stress = new EffectEngine(registry, EngineConfig.Build(bs, registry), new SeededRandom(seed));
    var t0 = 0;
    foreach (var d in registry.All) { stress.Enqueue(new EngineCommand(EngineCommandKind.Preview, d.Metadata.Id, surf.DeviceName)); t0++; }
    Run($"all {t0} effects at once (stress)", stress);
    Console.WriteLine($"  readback baseline {baseline:0.000} ms subtracted from GPU figures");
}

var settings = new AppSettings { Experience = BuiltInPresets.DefaultExperience(registry) };
settings.Experience.MasterIntensity = 1;
foreach (var (id, es) in settings.Experience.Effects)
{
    var meta = registry.Find(id)!.Metadata;
    es.Enabled = true;
    es.Values[ParamKeys.Strength] = 0.9;
    es.Values[ParamKeys.Duration] = Math.Max(meta.Find(ParamKeys.Duration)?.Min ?? 1, Math.Min(meta.Find(ParamKeys.Duration)?.Max ?? 4, times.Max() + 1.5));
}
var only = Arg("--effects")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var ids = registry.All.Select(d => d.Metadata.Id).Where(id => only is null || only.Contains(id)).ToArray();

var surface = new DisplaySurface(0, @"\\.\STILL", new RectF(0, 0, w, h), true, dpi);
IReadOnlyList<DisplaySurface> surfaces = [surface];
using var gd = GraphicsDevice.Create();
using var target = new OffscreenTarget(gd, w, h);
var pixels = new byte[w * h * 4];
var backdrop = Backdrop(w, h);
var batch = new QuadBatch(4096);

// Frame source for stills (see the usage above).
var sourceConstants = FrameSourceConstants.Procedural;
PictureTexture? sourceTexture = null;
var pictureMode = false;
if (Arg("--image") is { } imagePath)
{
    using var bmp = new Bitmap(imagePath);
    var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    var bytes = new byte[bmp.Width * bmp.Height * 4];
    for (var y = 0; y < bmp.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bmp.Width * 4, bmp.Width * 4);
    bmp.UnlockBits(data);
    var picture = new PictureData(bmp.Width, bmp.Height, bytes, imagePath);
    sourceTexture = new PictureTexture(gd, picture);
    sourceConstants = FrameSourceConstants.From(new FrameSourceSettings()) with { PictureReady = true, PictureAspect = picture.Aspect };
    pictureMode = true;
    settings.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
}
else if (args.Contains("--screen-backdrop"))
{
    sourceTexture = new PictureTexture(gd, new PictureData(w, h, backdrop, "backdrop"));
    sourceConstants = FrameSourceConstants.From(new FrameSourceSettings()) with { Live = FrameSourceKind.Screen };
    settings.Global.FrameSource.Mode = FrameSourceMode.LiveScreen;
}

var groups = combined ? [ids] : ids.Select(i => new[] { i }).ToArray();
foreach (var group in groups)
{
    var engine = new EffectEngine(registry, EngineConfig.Build(settings, registry), new SeededRandom(seed));
    // Detail must be set before spawning: instances size their element counts at spawn time.
    var rq = RenderQuality.FromSlider(quality ?? 70);
    engine.Detail = rq.Detail;
    engine.TemporalDetail = rq.Temporal;
    foreach (var id in group) engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, id, surface.DeviceName));
    var t = 0.0;
    const double step = 1 / 60.0;
    foreach (var at in times.OrderBy(x => x))
    {
        while (t < at) { engine.Update(step, surfaces); t += step; }
        batch.Clear();
        var quads = engine.Render(surface, batch);
        // Stills always render at native resolution (render scale is not simulated here).
        target.RenderAndRead(batch.AsSpan(), Vector2.Zero, new Vector2(w, h), (float)t, pixels, rq, (uint)(t * 60), sourceConstants,
            pictureMode ? null : sourceTexture?.View, pictureMode ? sourceTexture?.View : null);
        var name = $"{(combined ? "combined" : group[0])}_t{at.ToString("0.00", inv)}";
        var img = Composite(backdrop, pixels, w, h);
        Save(img, w, h, Path.Combine(outDir, name + ".png"));
        if (sheetPath is not null) sheetTiles.Add((name, Half(img, w, h)));
        SaveZoom(img, pixels, w, h, zoom, Path.Combine(outDir, name + "_zoom.png"));
        Console.WriteLine($"{name}: {quads} quads");
    }
}

if (sheetPath is not null && sheetTiles.Count > 0)
{
    // Contact sheet: every still at half size, one row per effect (columns = times), labelled.
    var cols = combined ? Math.Min(sheetTiles.Count, 4) : times.Length;
    var rows = (sheetTiles.Count + cols - 1) / cols;
    int tw = w / 2, th = h / 2;
    using var sheet = new Bitmap(cols * tw, rows * th, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(sheet))
    using (var font = new Font("Consolas", 12f))
    {
        g.Clear(Color.Black);
        for (var i = 0; i < sheetTiles.Count; i++)
        {
            using var tile = ToBitmap(sheetTiles[i].Img, tw, th);
            int x = i % cols * tw, y = i / cols * th;
            g.DrawImageUnscaled(tile, x, y);
            g.FillRectangle(Brushes.Black, x, y, TextRenderer(sheetTiles[i].Name), 18);
            g.DrawString(sheetTiles[i].Name, font, Brushes.Yellow, x + 2, y + 1);
            g.DrawRectangle(Pens.DimGray, x, y, tw - 1, th - 1);
        }
    }
    sheet.Save(Path.Combine(outDir, sheetPath), ImageFormat.Png);
    Console.WriteLine($"sheet: {Path.Combine(outDir, sheetPath)}");
}

static int TextRenderer(string s) => 8 * s.Length + 6;

static byte[] Half(byte[] img, int w, int h)
{
    int hw = w / 2, hh = h / 2;
    var o = new byte[hw * hh * 4];
    for (var y = 0; y < hh; y++)
    for (var x = 0; x < hw; x++)
    for (var c = 0; c < 4; c++)
    {
        var i0 = ((2 * y) * w + 2 * x) * 4 + c;
        var i1 = ((2 * y + 1) * w + 2 * x) * 4 + c;
        o[(y * hw + x) * 4 + c] = (byte)((img[i0] + img[i0 + 4] + img[i1] + img[i1 + 4] + 2) / 4);
    }
    return o;
}

static Bitmap ToBitmap(byte[] bgra, int w, int h)
{
    var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
    for (var y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
    bmp.UnlockBits(data);
    return bmp;
}

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

// Dark desktop-like gradient with a mid-grey "window" and text-like stripes, so blending is visible.
static byte[] Backdrop(int w, int h)
{
    var b = new byte[w * h * 4];
    for (var y = 0; y < h; y++)
    for (var x = 0; x < w; x++)
    {
        var i = (y * w + x) * 4;
        var g = 18 + 22 * y / (float)h + 10 * x / (float)w;
        float r = g, gg = g + 2, bb = g + 8;
        var inWin = x > w * 0.18 && x < w * 0.62 && y > h * 0.16 && y < h * 0.7;
        if (inWin)
        {
            r = gg = bb = 52;
            if (y < h * 0.16 + 28) { r = 38; gg = 40; bb = 46; }
            else if ((y / 14) % 2 == 0 && (x / 7) % 9 != 0 && x < w * 0.5) { r = gg = bb = 150; }
        }
        b[i] = (byte)bb; b[i + 1] = (byte)gg; b[i + 2] = (byte)r; b[i + 3] = 255;
    }
    return b;
}

static byte[] Composite(byte[] bg, byte[] fg, int w, int h)
{
    var o = new byte[bg.Length];
    for (var i = 0; i < bg.Length; i += 4)
    {
        var a = fg[i + 3] / 255f;
        for (var c = 0; c < 3; c++) o[i + c] = (byte)Math.Min(255, fg[i + c] + bg[i + c] * (1 - a));
        o[i + 3] = 255;
    }
    return o;
}

static void Save(byte[] bgra, int w, int h, string path)
{
    using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
    for (var y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
    bmp.UnlockBits(data);
    bmp.Save(path, ImageFormat.Png);
}

// Zoomed crop (nearest neighbour, so real pixels stay visible) around the densest overlay content.
static void SaveZoom(byte[] img, byte[] fg, int w, int h, int zoom, string path)
{
    int cw = 240, ch = 135, best = -1, bx = 0, by = 0;
    for (var y = 0; y + ch <= h; y += ch / 2)
    for (var x = 0; x + cw <= w; x += cw / 2)
    {
        var s = 0;
        for (var yy = y; yy < y + ch; yy += 3)
        for (var xx = x; xx < x + cw; xx += 3) if (fg[(yy * w + xx) * 4 + 3] > 8) s++;
        if (s > best) { best = s; bx = x; by = y; }
    }
    var zw = cw * zoom; var zh = ch * zoom;
    var z = new byte[zw * zh * 4];
    for (var y = 0; y < zh; y++)
    for (var x = 0; x < zw; x++)
        Buffer.BlockCopy(img, ((by + y / zoom) * w + bx + x / zoom) * 4, z, (y * zw + x) * 4, 4);
    Save(z, zw, zh, path);
}

