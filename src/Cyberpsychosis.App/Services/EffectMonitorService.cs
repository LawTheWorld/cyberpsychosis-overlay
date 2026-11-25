using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Rendering;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// The in-app "effect monitor": a private <see cref="EffectEngine"/> rendered offscreen with the real
/// overlay shader at 1/4 of 1080p and streamed into a WriteableBitmap. It loops one effect over a
/// synthetic desktop backdrop. It runs only while visible and never draws on the real screen.
/// </summary>
public sealed class EffectMonitorService : IDisposable
{
    public const int Width = 480, Height = 270;
    private static readonly DisplaySurface Surface = new(0, "MONITOR", new RectF(0, 0, 1920, 1080), true, 1f);
    private static readonly DisplaySurface[] Surfaces = [Surface];

    private readonly Dispatcher _ui;
    private readonly EffectEngine _engine;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly byte[][] _buffers = [new byte[Width * Height * 4], new byte[Width * Height * 4]];
    private volatile bool _visible;
    private volatile bool _disposed;
    private volatile string? _effectId;
    private int _pendingFrame = -1;

    public EffectMonitorService(Dispatcher ui, EffectRegistry registry, EngineConfig config)
    {
        _ui = ui;
        _engine = new EffectEngine(registry, config);
        // The synthetic desktop's two windows, so window-aware effects attach to them in the monitor too.
        _engine.SetWindows(new WindowSnapshot(
        [
            new TrackedWindow(2, new RectF(1000, 380, 760, 520), 0, true, false),
            new TrackedWindow(1, new RectF(160, 140, 900, 560), 1, false, false),
        ], ForegroundContext.Application, new RectF(1000, 380, 760, 520)));
        Bitmap = new WriteableBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32, null);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Cyberpsychosis.Monitor", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public WriteableBitmap Bitmap { get; }
    public string? EffectId => _effectId;
    public string? Error { get; private set; }
    public event Action? StateChanged;

    public void Publish(EngineConfig config) => _engine.Publish(config);

    // ---- Frame source: the monitor shows a custom image exactly like the overlay. Live capture is not mirrored here
    // (the monitor never captures the desktop); frame effects show procedural imagery in it while Live Screen is on.
    private volatile FrameSourceSettings _frameSource = new();
    private volatile PictureData? _picture;
    public void SetFrameSource(FrameSourceSettings settings, PictureData? picture) { _frameSource = settings.Clone(); _picture = picture; _wake.Set(); }

    /// <summary>Rendering quality used by the monitor (same resolution as the overlay settings; thread-safe).</summary>
    public RenderQuality Quality { get => _quality; set => _quality = value ?? RenderQuality.FromSlider(70); }
    private volatile RenderQuality _quality = RenderQuality.FromSlider(70);

    /// <summary>Shows and loops <paramref name="effectId"/> (null stops).</summary>
    public void Watch(string? effectId)
    {
        _effectId = effectId;
        _engine.Enqueue(new EngineCommand(EngineCommandKind.StopPreview));
        if (effectId is not null) _engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, effectId, Surface.DeviceName));
        _wake.Set();
        StateChanged?.Invoke();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        _wake.Set();
    }

    private void Loop()
    {
        GraphicsDevice? gd = null;
        OffscreenTarget? target = null;
        PictureTexture? pictureTexture = null;
        var batch = new QuadBatch(1024);
        var clock = Stopwatch.StartNew();
        var last = 0.0;
        var restartAt = -1.0;
        var write = 0;
        try
        {
            while (!_disposed)
            {
                if (!_visible || _effectId is null)
                {
                    _wake.WaitOne(250);
                    last = clock.Elapsed.TotalSeconds;
                    continue;
                }
                if (gd is null)
                {
                    gd = GraphicsDevice.Create();
                    target = new OffscreenTarget(gd, Width, Height);
                }
                var now = clock.Elapsed.TotalSeconds;
                var dt = now - last;
                last = now;
                _engine.Update(dt, Surfaces);

                // Loop the watched effect with a short gap between activations.
                if (!_engine.HasPreview && !_engine.HasPendingCommands && _effectId is { } id)
                {
                    if (restartAt < 0) restartAt = now + 0.7;
                    else if (now >= restartAt) { _engine.Enqueue(new EngineCommand(EngineCommandKind.Preview, id, Surface.DeviceName)); restartAt = -1; }
                }

                batch.Clear();
                DrawBackdrop(batch, (float)now);
                var q = _quality;
                _engine.Detail = q.Detail;
                _engine.TemporalDetail = q.Temporal;
                _engine.Render(Surface, batch);
                var buf = _buffers[write];
                var fs = _frameSource;
                var pic = fs.Needs(FrameSourceMode.CustomImage) ? _picture : null; // the monitor never captures the desktop
                if (!ReferenceEquals(pictureTexture?.Picture, pic))
                {
                    pictureTexture?.Dispose();
                    pictureTexture = null;
                    try { if (pic is not null) pictureTexture = new PictureTexture(gd, pic); }
                    catch (Exception ex) { Log.Warn($"Monitor image texture failed: {ex.Message}"); }
                }
                var source = pictureTexture is not null
                    ? FrameSourceConstants.From(fs) with { PictureReady = true, PictureAspect = pictureTexture.Picture.Aspect }
                    : FrameSourceConstants.Procedural;
                target!.RenderAndRead(batch.AsSpan(), Vector2.Zero, new Vector2(1920, 1080), (float)now, buf, q, (uint)(now * 60), source, null, pictureTexture?.View);
                if (Interlocked.Exchange(ref _pendingFrame, write) == -1)
                    _ui.BeginInvoke(Present, DispatcherPriority.Render);
                write ^= 1;
                var spent = clock.Elapsed.TotalSeconds - now;
                _wake.WaitOne(TimeSpan.FromSeconds(Math.Max(0.001, 1 / 30.0 - spent)));
            }
        }
        catch (Exception ex)
        {
            Error = "In-app monitor unavailable: " + ex.Message;
            Log.Error("Effect monitor failed", ex);
            _ui.BeginInvoke(() => StateChanged?.Invoke());
        }
        finally
        {
            pictureTexture?.Dispose();
            target?.Dispose();
            gd?.Dispose();
        }
    }

    private void Present()
    {
        var idx = Interlocked.Exchange(ref _pendingFrame, -1);
        if (idx < 0) return;
        Bitmap.WritePixels(new Int32Rect(0, 0, Width, Height), _buffers[idx], Width * 4, 0);
    }

    /// <summary>A synthetic desktop (wallpaper gradient + two windows) so effects have something to sit on.</summary>
    private static void DrawBackdrop(QuadBatch b, float t)
    {
        var bg = new Vector4(0.035f, 0.035f, 0.05f, 1);
        b.Add(Quads.Solid(new RectF(0, 0, 1920, 1080), bg, 1));
        b.Add(Quads.SoftBand(new RectF(0, 0, 1920, 1080), new Vector4(0.10f, 0.03f, 0.07f, 1), bg, 1, 0.75f, 0.6f, false, 0, 1, 0, 0));
        var win = new Vector4(0.09f, 0.09f, 0.12f, 1);
        var bar = new Vector4(0.13f, 0.13f, 0.17f, 1);
        var line = new Vector4(0.2f, 0.2f, 0.26f, 1);
        void Window(RectF r)
        {
            b.Add(Quads.Solid(r, win, 1));
            b.Add(Quads.Solid(r with { Height = 44 }, bar, 1));
            b.Add(Quads.Frame(r, line, 1, 2, 0, 0, 0, 0, 0, 0));
            for (var i = 0; i < 6; i++)
                b.Add(Quads.Solid(new RectF(r.X + 40, r.Y + 90 + i * 46, (r.Width - 80) * (0.45f + 0.5f * Hash.F(i, (int)r.X)), 14), line, 1));
        }
        Window(new RectF(160, 140, 900, 560));
        Window(new RectF(1000, 380, 760, 520));
        b.Add(Quads.Solid(new RectF(0, 1030, 1920, 50), new Vector4(0.06f, 0.06f, 0.08f, 1), 1));
    }

    public void Dispose()
    {
        _disposed = true;
        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(2));
        _wake.Dispose();
    }
}
