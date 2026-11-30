using System.Diagnostics;
using System.Numerics;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Platform.Windows;
using Cyberpsychosis.Platform.Windows.Native;
using Cyberpsychosis.Rendering;
using SharpGen.Runtime;

namespace Cyberpsychosis.Overlay;

public enum OverlayState { Stopped, Starting, Running, Stopping, Faulted }

public sealed record OverlayOptions
{
    public int FpsCap { get; init; } = 60;
    public IReadOnlyCollection<string> DisabledMonitors { get; init; } = Array.Empty<string>();
    public bool AutoQuality { get; init; } = true;
    /// <summary>Rendering quality requested by the user (slider / advanced overrides), before adaptive reductions.</summary>
    public RenderQuality Quality { get; init; } = RenderQuality.FromSlider(70);
    /// <summary>Stop rendering while an exclusive fullscreen D3D app or presentation mode is active.</summary>
    public bool YieldToFullscreen { get; init; } = true;
    /// <summary>Exit the render thread (destroying the overlays) after a few idle seconds with no session.</summary>
    public bool AutoStopWhenIdle { get; init; } = true;
    /// <summary>Poll visible window bounds a few times per second (read-only) for window-aware effects.</summary>
    public bool TrackWindows { get; init; } = true;
    /// <summary>Frame source for frame-based effects (a copy; the render thread never sees the live settings object).</summary>
    public FrameSourceSettings FrameSource { get; init; } = new();
    public bool ShowEffectsInScreenShares { get; init; }
    /// <summary>Advanced: also open the Stream View window (needs Show Effects in Screen Shares and capture consent).</summary>
    public StreamingMode StreamingMode { get; init; }
    /// <summary>Display the Stream View mirrors (device name; empty = primary).</summary>
    public string StreamViewDisplay { get; init; } = "";

    /// <param name="gaming">True while Gaming Mode rules apply (FPS cap override).</param>
    public static OverlayOptions From(GlobalSettings g, bool gaming = false) => new()
    {
        FpsCap = gaming && g.Gaming is { AutoSwitch: true, FpsCap: > 0 } ? Math.Clamp(g.Gaming.FpsCap, 15, 144) : Math.Clamp(g.Performance.FpsCap, 15, 144),
        YieldToFullscreen = g.Gaming?.YieldToExclusiveFullscreen ?? true,
        DisabledMonitors = g.Display.DisabledMonitors.ToArray(),
        AutoQuality = g.Performance.AutoQuality,
        Quality = RenderQuality.Resolve(g.Performance),
        TrackWindows = g.Display.TrackWindows,
        FrameSource = (g.FrameSource ?? new()).Clone(),
        ShowEffectsInScreenShares = g.Display.ShowEffectsInScreenShares,
        StreamingMode = g.Display.StreamingMode,
        StreamViewDisplay = g.Display.StreamViewDisplay ?? "",
    };
}

/// <summary>
/// Runs the overlay on a dedicated render thread: one click-through window + composition swap chain per
/// enabled monitor, all sharing one Direct3D device. Windows exist only while the thread runs, so
/// stopping (or the process dying) removes every visual immediately and leaves nothing behind.
/// </summary>
public sealed class OverlayManager : IDisposable
{
    private readonly EffectEngine _engine;
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stopRequested;
    private volatile bool _rebuildRequested;
    private volatile OverlayOptions _options;
    private volatile PerformanceSnapshot _perf = PerformanceSnapshot.Empty;
    private volatile OverlayState _state = OverlayState.Stopped;

    public OverlayManager(EffectEngine engine, OverlayOptions options)
    {
        _engine = engine;
        _options = options;
    }

    // ---- Frame source hand-offs from the UI (picture pixels decoded off the render thread, picked capture item).
    private volatile PictureData? _picture;
    private volatile string? _pictureProblem;
    private volatile Windows.Graphics.Capture.GraphicsCaptureItem? _pickedItem;
    private volatile FrameSourceStatus _frameSourceStatus = FrameSourceStatus.Idle;
    private volatile FrameSourceStatus? _pictureStatus, _liveStatus;

    /// <summary>The decoded custom image (null = none). The renderer uploads it to the GPU on its next frame.</summary>
    public void SetPicture(PictureData? picture, string? problem = null) { _picture = picture; _pictureProblem = problem; _wake.Set(); }

    /// <summary>A window or display the user picked in the system capture picker (null = capture the displays).</summary>
    public void SetPickedCaptureItem(Windows.Graphics.Capture.GraphicsCaptureItem? item) { _pickedItem = item; _wake.Set(); }

    public PictureData? Picture => _picture;
    public Windows.Graphics.Capture.GraphicsCaptureItem? PickedCaptureItem => _pickedItem;

    /// <summary>What frame-based effects currently show and why (updated by the render thread).</summary>
    public FrameSourceStatus FrameSourceStatus => _frameSourceStatus;

    /// <summary>Status of one source (for per-effect overrides); null until the overlay has used that source.</summary>
    public FrameSourceStatus? FrameSourceStatusFor(FrameSourceMode mode) => mode switch
    {
        FrameSourceMode.CustomImage => _pictureStatus,
        FrameSourceMode.LiveScreen => _liveStatus,
        _ => FrameSourceStatus.Idle,
    };

    /// <summary>Frame-source counters for diagnostics and QA (no pixel data).</summary>
    public sealed record FrameSourceStats(long FramesCopied, long ScreenDraws, long PictureDraws, long ProceduralDraws, int ExcludedWindows,
                                          int CaptureWidth, int CaptureHeight, int ActiveCaptures,
                                          int EligibleWindows = 0, bool DisplaySessionsFiltered = false);
    private volatile FrameSourceStats _frameSourceStats = new(0, 0, 0, 0, 0, 0, 0, 0);
    public FrameSourceStats FrameSourceCounters => _frameSourceStats;
    private volatile string _captureVisibility = "No active overlay.";
    public string CaptureVisibility => _captureVisibility;

    private volatile StreamingSnapshot _streaming = new();
    /// <summary>Screen-sharing counters of the running overlay (affinity readback, session filters, Stream View). No pixels.</summary>
    public StreamingSnapshot Streaming => _streaming;

    /// <summary>Raised on the render thread when the user closes the Stream View window; the host turns the option off.</summary>
    public event Action? StreamViewClosedByUser;

    /// <summary>Window handle of the open Stream View (0 = none). Diagnostics and QA only.</summary>
    public nint StreamViewHandle => _streamViewHandle;
    private volatile nint _streamViewHandle;

    public OverlayState State => _state;
    public PerformanceSnapshot Performance => _perf;
    public bool IsRunning => _state is OverlayState.Running or OverlayState.Starting;
    public string? LastError { get; private set; }

    /// <summary>Raised on the render thread whenever the state changes.</summary>
    public event Action<OverlayState>? StateChanged;

    public void UpdateOptions(OverlayOptions options)
    {
        var old = _options;
        _options = options;
        if (!old.DisabledMonitors.SequenceEqual(options.DisabledMonitors))
            _rebuildRequested = true; // render-scale changes are picked up by the render loop itself
        _wake.Set();
    }

    /// <summary>Wakes the render thread so queued engine commands are processed right away.</summary>
    public void Wake() => _wake.Set();

    /// <summary>Starts the render thread if it is not running. Safe to call repeatedly.</summary>
    public void EnsureRunning()
    {
        lock (_gate)
        {
            if (_thread is { IsAlive: true } && !_stopRequested) { _wake.Set(); return; }
            if (_thread is { IsAlive: true }) _thread.Join(TimeSpan.FromSeconds(2));
            _stopRequested = false;
            SetState(OverlayState.Starting);
            _thread = new Thread(RenderThread) { IsBackground = true, Name = "Cyberpsychosis.Render" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    /// <summary>
    /// Stops rendering and destroys all overlay windows. Returns false if the render thread did not
    /// exit within the timeout (the caller should then escalate, e.g. terminate the process).
    /// </summary>
    public bool Stop(TimeSpan timeout)
    {
        Thread? t;
        lock (_gate)
        {
            t = _thread;
            if (t is null || !t.IsAlive) { SetState(OverlayState.Stopped); return true; }
            _stopRequested = true;
            SetState(OverlayState.Stopping);
        }
        _wake.Set();
        var ok = t.Join(timeout);
        if (!ok) Log.Error($"Render thread did not stop within {timeout.TotalMilliseconds} ms.");
        return ok;
    }

    private void SetState(OverlayState s)
    {
        if (_state == s) return;
        _state = s;
        try { StateChanged?.Invoke(s); } catch (Exception ex) { Log.Error("StateChanged handler failed", ex); }
    }

    private sealed class Target(OverlayWindow window, CompositionSurface surface, DisplaySurface display) : IDisposable
    {
        public OverlayWindow Window { get; } = window;
        public CompositionSurface Surface { get; } = surface;
        public DisplaySurface Display { get; } = display;
        public void Dispose() { Surface.Dispose(); Window.Dispose(); }
    }

    private void RenderThread()
    {
        NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        var targets = new List<Target>();
        var surfaces = new List<DisplaySurface>();
        var sourceTargets = new List<FrameSourceRuntime.TargetInfo>();
        var frameSource = new FrameSourceRuntime();
        var targetsVersion = 0;
        GraphicsDevice? gd = null;
        var batch = new QuadBatch(2048);
        var perf = new PerformanceMonitor();
        var deviceLossTimes = new Queue<double>();
        var clock = Stopwatch.StartNew();
        var exitReason = "stop requested";
        try
        {
            using var timer = new FrameTimer(_wake);
            gd = GraphicsDevice.Create();
            Build(gd, targets, surfaces);
            RefreshSourceTargets(targets, sourceTargets, ref targetsVersion);
            SetState(OverlayState.Running);
            Log.Info($"Overlay running on {targets.Count} display(s).");

            var last = clock.Elapsed.TotalSeconds;
            var topmostTimer = 0.0;
            var fullscreenTimer = 1.0;
            var yielding = false;
            var idleSeconds = 0.0;
            var windowTimer = 1.0;
            var statsTimer = 0.0;
            var tracker = new WindowTracker();
            var needsClear = true;
            var consecutiveErrors = 0;
            uint frameIndex = 0;
            LiveCaptureProtection? previousProtection = null;
            StreamViewWindow? streamWindow = null;
            WindowSurface? streamSurface = null;
            OverlayOptions? streamClosedFor = null; // options in force when the user closed the Stream View (do not reopen)
            OverlayOptions? streamFailedFor = null; // options in force when the Stream View failed to open (no retry each frame)
            var plan = new StreamingPlan(false, false, null);
            OverlayOptions? planFor = null;
            Windows.Graphics.Capture.GraphicsCaptureItem? planPicked = null;
            void CloseStream()
            {
                try { streamSurface?.Dispose(); } catch (Exception ex) { Log.Warn($"Stream View surface dispose: {ex.Message}"); }
                streamSurface = null;
                try { streamWindow?.Dispose(); } catch (Exception ex) { Log.Warn($"Stream View dispose: {ex.Message}"); }
                streamWindow = null;
                _streamViewHandle = 0;
            }
            _streamCleanup = CloseStream;

            while (!_stopRequested)
            {
                if (!OverlayWindow.PumpMessages()) { exitReason = "WM_QUIT"; break; }
                var opts = _options;
                var picked = _pickedItem;
                // Recomputed only when the options or the picked source change (no per-frame allocation).
                if (!ReferenceEquals(opts, planFor) || !ReferenceEquals(picked, planPicked))
                {
                    plan = StreamingPlan.From(opts.ShowEffectsInScreenShares, opts.StreamingMode, opts.FrameSource, picked is not null);
                    planFor = opts;
                    planPicked = picked;
                }
                var protection = LiveCapturePolicy.Resolve(opts.FrameSource, opts.ShowEffectsInScreenShares, picked is not null, plan.StreamView);
                // Recreate windows as well as captures: never expose a previously presented
                // frame from a picked source when transitioning to shareable surfaces.
                if (previousProtection.HasValue && previousProtection != protection) _rebuildRequested = true;
                previousProtection = protection;

                // Effective quality: the user's request reduced by the adaptive pressure level.
                var quality = RenderQuality.ApplyAdaptive(opts.Quality, opts.AutoQuality ? perf.AdaptiveLevel : 0);
                if (Math.Abs(quality.RenderScale - _builtScale) > 0.001f) _rebuildRequested = true;

                if (_rebuildRequested)
                {
                    _rebuildRequested = false;
                    frameSource.Release();
                    Teardown(targets, surfaces);
                    Build(gd, targets, surfaces);
                    RefreshSourceTargets(targets, sourceTargets, ref targetsVersion);
                    needsClear = true;
                }

                // ---- Stream View lifecycle. The window survives overlay rebuilds (render scale, policy changes) so a
                // Discord share of it keeps working; only its swap chain follows the device.
                if (streamWindow is { CloseRequested: true })
                {
                    Log.Info("Stream View closed by the user.");
                    CloseStream();
                    streamClosedFor = opts;
                    try { StreamViewClosedByUser?.Invoke(); } catch (Exception ex) { Log.Error("StreamViewClosedByUser handler failed", ex); }
                }
                var streamTarget = plan.StreamView ? PickStreamTarget(targets, opts.StreamViewDisplay) : null;
                if (streamWindow is not null && (streamTarget is null || streamWindow.Monitor.DeviceName != streamTarget.Display.DeviceName)) CloseStream();
                if (streamWindow is null && streamTarget is not null && !ReferenceEquals(opts, streamClosedFor) && !ReferenceEquals(opts, streamFailedFor))
                {
                    try
                    {
                        var monitor = Monitors.Enumerate().First(m => m.DeviceName == streamTarget.Display.DeviceName);
                        streamWindow = new StreamViewWindow(monitor);
                        streamSurface = new WindowSurface(gd, streamWindow.Handle, monitor.Bounds.Width, monitor.Bounds.Height);
                        streamWindow.ShowBehind();
                        _streamViewHandle = streamWindow.Handle;
                        Log.Info($"Stream View opened for {monitor.DeviceName} ({monitor.Bounds.Width}x{monitor.Bounds.Height}), behind other windows.");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Stream View could not open: {ex.Message}");
                        CloseStream();
                        streamFailedFor = opts;
                    }
                }
                if (streamWindow is not null && streamSurface is null)
                {
                    try { streamSurface = new WindowSurface(gd, streamWindow.Handle, streamWindow.Monitor.Bounds.Width, streamWindow.Monitor.Bounds.Height); }
                    catch (Exception ex) { Log.Warn($"Stream View surface failed: {ex.Message}"); CloseStream(); streamFailedFor = opts; }
                }

                var now = clock.Elapsed.TotalSeconds;
                var dt = now - last;
                last = now;

                fullscreenTimer += dt;
                if (opts.YieldToFullscreen && fullscreenTimer >= 1.0)
                {
                    fullscreenTimer = 0;
                    var y = FullscreenDetector.ShouldYield();
                    if (y != yielding) Log.Info(y ? "Exclusive fullscreen detected: pausing overlay." : "Fullscreen ended: resuming overlay.");
                    yielding = y;
                }

                // Window bounds: ~4 Hz while something can use them; cleared when tracking is off.
                windowTimer += dt;
                if (windowTimer >= 0.25)
                {
                    windowTimer = 0;
                    if (!opts.TrackWindows) { if (_engine.Windows.Count > 0) _engine.SetWindows(WindowSnapshot.Empty); }
                    else if ((_engine.SessionActive && !_engine.Paused) || _engine.HasPreview)
                    {
                        try { _engine.SetWindows(tracker.Capture()); }
                        catch (Exception ex) { Log.Warn($"Window tracking failed: {ex.Message}"); _engine.SetWindows(WindowSnapshot.Empty); }
                    }
                }

                _engine.Quality = quality.DensityFactor; // scheduling density: < 1 only as a last adaptive resort
                _engine.Detail = quality.Detail;
                _engine.TemporalDetail = quality.Temporal;
                _effective = quality;
                _engine.Update(dt, surfaces);
                var hasContent = _engine.HasVisibleContent && !yielding;
                try
                {
                    frameSource.Sync(gd, sourceTargets, targetsVersion, opts.FrameSource, _picture, picked, _pictureProblem, hasContent, now,
                        protection == LiveCaptureProtection.PreferDisplaySessionFilter, streamWindow?.Handle ?? 0);
                }
                catch (Exception ex) when (ex is not DeviceLostException)
                {
                    Log.Warn($"Frame source failed; using procedural imagery: {ex.Message}");
                    frameSource.Release();
                }
                if (!ReferenceEquals(_frameSourceStatus, frameSource.Status)) _frameSourceStatus = frameSource.Status;
                if (!ReferenceEquals(_pictureStatus, frameSource.StatusFor(FrameSourceMode.CustomImage))) _pictureStatus = frameSource.StatusFor(FrameSourceMode.CustomImage);
                if (!ReferenceEquals(_liveStatus, frameSource.StatusFor(FrameSourceMode.LiveScreen))) _liveStatus = frameSource.StatusFor(FrameSourceMode.LiveScreen);
                statsTimer += dt;
                if (statsTimer >= 0.5)
                {
                    statsTimer = 0;
                    int excluded = 0, eligible = 0;
                    foreach (var t in targets)
                    {
                        switch (t.Window.CaptureAffinity)
                        {
                            case 0: eligible++; break;
                            case 0x11: excluded++; break;
                        }
                    }
                    _captureVisibility = $"Windows affinity: {eligible} eligible, {excluded} excluded, {targets.Count - eligible - excluded} other or unknown."
                        + (frameSource.DisplaySessionsFiltered ? " Live Screen filters its own capture sessions."
                            : opts.ShowEffectsInScreenShares && excluded > 0
                                ? (picked is null ? " Live Screen protection takes priority on this system." : " The picked source requires global exclusion.")
                                : "");
                    _streaming = new StreamingSnapshot
                    {
                        SettingOn = opts.ShowEffectsInScreenShares,
                        Mode = opts.StreamingMode,
                        OverlayRunning = true,
                        DrawingEffects = hasContent,
                        Overlays = targets.Count,
                        EligibleOverlays = eligible,
                        ExcludedOverlays = excluded,
                        LiveCaptureActive = frameSource.ActiveCaptures > 0,
                        SessionsFiltered = frameSource.DisplaySessionsFiltered,
                        PickedSource = picked is not null,
                        StreamViewBlocker = plan.StreamViewBlocker ?? (streamWindow is { IsMinimized: true }
                            ? "The Stream View is minimised, so Windows cannot capture it. Restore it; it can stay behind other windows." : null),
                        StreamViewOpen = streamWindow is not null,
                        StreamViewFiltered = frameSource.StreamViewFiltered,
                        StreamViewFrames = streamSurface?.DesktopFrames ?? 0,
                    };
                    _frameSourceStats = new FrameSourceStats(frameSource.FramesCopied, frameSource.ScreenDraws, frameSource.PictureDraws, frameSource.ProceduralDraws,
                        excluded, frameSource.CaptureWidth, frameSource.CaptureHeight, frameSource.ActiveCaptures,
                        eligible, frameSource.DisplaySessionsFiltered);
                }

                var renderStream = streamSurface is not null && streamWindow is { IsMinimized: false };
                if (hasContent || needsClear || renderStream)
                {
                    var frameStart = clock.Elapsed.TotalMilliseconds;
                    var quads = 0;
                    frameIndex++;
                    try
                    {
                        var presentOverlays = hasContent || needsClear;
                        foreach (var t in targets)
                        {
                            var isStream = renderStream && t.Display.DeviceName == streamWindow!.Monitor.DeviceName;
                            if (!presentOverlays && !isStream) continue;
                            batch.Clear();
                            if (hasContent) quads += _engine.Render(t.Display, batch);
                            var (sourceConstants, liveView, pictureView) = frameSource.Resolve(t.Display);
                            var origin = new Vector2(t.Display.Bounds.X, t.Display.Bounds.Y);
                            if (presentOverlays)
                            {
                                var r = t.Surface.RenderAndPresent(batch.AsSpan(), origin, (float)now, quality, frameIndex, 1f, sourceConstants, liveView, pictureView);
                                if (r.Failure)
                                {
                                    if (GraphicsDevice.IsDeviceLost(r)) throw new DeviceLostException(r);
                                    Log.Warn($"Present returned 0x{r.Code:X8}.");
                                }
                            }
                            if (isStream)
                            {
                                // Same quads as the overlay, composited over the filtered desktop copy of this display.
                                var r = streamSurface!.RenderAndPresent(frameSource.StreamDesktop(t.Display.DeviceName), batch.AsSpan(), origin,
                                    (int)t.Display.Bounds.Width, (int)t.Display.Bounds.Height, (float)now, quality, frameIndex, sourceConstants, liveView, pictureView);
                                if (r.Failure && GraphicsDevice.IsDeviceLost(r)) throw new DeviceLostException(r);
                            }
                        }
                        consecutiveErrors = 0;
                        needsClear = hasContent; // render one final transparent frame after content ends
                    }
                    catch (Exception ex) when (ex is DeviceLostException or SharpGenException)
                    {
                        var reason = ex is DeviceLostException dl ? dl.Result : gd.DeviceRemovedReason;
                        Log.Warn($"Graphics device lost or failed (0x{reason.Code:X8}); recovering.");
                        deviceLossTimes.Enqueue(now);
                        while (deviceLossTimes.Count > 0 && now - deviceLossTimes.Peek() > 60) deviceLossTimes.Dequeue();
                        if (deviceLossTimes.Count > 3) throw new InvalidOperationException("Graphics device lost repeatedly; stopping overlay safely.", ex);
                        frameSource.Release(); // captures and the picture belong to the lost device
                        try { streamSurface?.Dispose(); } catch (Exception) { /* lost device */ }
                        streamSurface = null;  // the window stays; its swap chain is recreated on the new device
                        Teardown(targets, surfaces);
                        gd.Dispose();
                        gd = null;
                        Thread.Sleep(250);
                        gd = GraphicsDevice.Create();
                        Build(gd, targets, surfaces);
                        RefreshSourceTargets(targets, sourceTargets, ref targetsVersion);
                        _engine.Enqueue(new EngineCommand(EngineCommandKind.ClearInstances));
                        needsClear = true;
                        continue;
                    }
                    catch (Exception ex)
                    {
                        if (++consecutiveErrors > 5) throw;
                        Log.Error("Render frame failed", ex);
                    }
                    perf.RecordFrame(clock.Elapsed.TotalMilliseconds - frameStart, dt, opts.FpsCap, opts.AutoQuality);
                    _lastAdaptiveLevel = perf.AdaptiveLevel;
                    if (quads > 0 || hasContent) PublishPerf(perf, quads, targets.Count, gd, yielding, false);
                }
                else
                {
                    perf.Tick(dt);
                    PublishPerf(perf, 0, targets.Count, gd, yielding, true);
                }

                topmostTimer += dt;
                if (topmostTimer > 2.0)
                {
                    topmostTimer = 0;
                    foreach (var t in targets) t.Window.ReassertTopmost();
                }

                // Self-stop when idle (no session, no preview) so no windows linger.
                if (opts.AutoStopWhenIdle && !_engine.SessionActive && _engine.InstanceCount == 0) idleSeconds += dt;
                else idleSeconds = 0;
                if (idleSeconds > 2.5)
                {
                    lock (_gate)
                    {
                        // Re-check under the lock so a racing EnsureRunning() is not lost.
                        if (!_engine.SessionActive && _engine.InstanceCount == 0 && !_engine.HasPendingCommands)
                        {
                            _stopRequested = true;
                            exitReason = "idle";
                            break;
                        }
                    }
                }

                var frameBudget = 1.0 / Math.Max(15, opts.FpsCap);
                var spent = clock.Elapsed.TotalSeconds - now;
                timer.Wait(hasContent || renderStream ? frameBudget - spent : 0.1);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log.Error("Overlay render thread failed; overlays removed", ex);
            exitReason = "error";
        }
        finally
        {
            try { _streamCleanup?.Invoke(); } catch (Exception ex) { Log.Warn($"Stream View cleanup failed: {ex.Message}"); }
            _streamCleanup = null;
            _streamViewHandle = 0;
            _streaming = new StreamingSnapshot();
            try { frameSource.Release(); } catch (Exception ex) { Log.Warn($"Frame source release failed: {ex.Message}"); }
            _frameSourceStatus = FrameSourceStatus.Idle;
            _pictureStatus = null;
            _liveStatus = null;
            _captureVisibility = "No active overlay.";
            _frameSourceStats = new(0, 0, 0, 0, 0, 0, 0, 0);
            Teardown(targets, surfaces);
            try { gd?.Dispose(); } catch (Exception ex) { Log.Warn($"Device dispose failed: {ex.Message}"); }
            _perf = PerformanceSnapshot.Empty;
            Log.Info($"Overlay stopped ({exitReason}).");
            lock (_gate)
            {
                SetState(exitReason == "error" ? OverlayState.Faulted : OverlayState.Stopped);
            }
        }
    }

    private void PublishPerf(PerformanceMonitor perf, int quads, int displays, GraphicsDevice? gd, bool yielding, bool idle)
    {
        var old = _perf;
        if (Math.Abs(old.Fps - perf.Fps) < 0.5 && Math.Abs(old.CpuFrameMs - perf.CpuFrameMs) < 0.05 && old.QuadsLastFrame == quads
            && old.Displays == displays && old.YieldingToFullscreen == yielding && old.Idle == idle && Equals(old.Quality, _effective))
            return;
        _perf = new PerformanceSnapshot
        {
            Fps = perf.Fps,
            CpuFrameMs = perf.CpuFrameMs,
            Quality = _effective,
            QuadsLastFrame = quads,
            Displays = displays,
            Adapter = gd?.AdapterName ?? "",
            SoftwareRenderer = gd?.IsWarp ?? false,
            YieldingToFullscreen = yielding,
            Idle = idle,
        };
    }

    private Action? _streamCleanup;

    /// <summary>The overlay target the Stream View mirrors: the chosen display, else the primary, else the first.</summary>
    private static Target? PickStreamTarget(List<Target> targets, string device)
    {
        if (targets.Count == 0) return null;
        foreach (var t in targets) if (device.Length > 0 && t.Display.DeviceName == device) return t;
        foreach (var t in targets) if (t.Display.IsPrimary) return t;
        return targets[0];
    }

    private float _builtScale = -1;
    private int _lastAdaptiveLevel;
    private volatile RenderQuality _effective = RenderQuality.FromSlider(70);

    private void Build(GraphicsDevice gd, List<Target> targets, List<DisplaySurface> surfaces)
    {
        var opts = _options;
        var scale = RenderQuality.ApplyAdaptive(opts.Quality, opts.AutoQuality ? _lastAdaptiveLevel : 0).RenderScale;
        _builtScale = scale;
        var monitors = Monitors.Enumerate();
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            if (opts.DisabledMonitors.Contains(m.DeviceName)) continue;
            OverlayWindow? w = null;
            try
            {
                w = new OverlayWindow(m);
                w.DisplayChanged += () => _rebuildRequested = true;
                var cs = new CompositionSurface(gd, w.Handle, m.Bounds.Width, m.Bounds.Height, scale);
                w.Show();
                var display = m.ToSurface(i);
                targets.Add(new Target(w, cs, display));
                surfaces.Add(display);
                if (!w.VerifyClickThrough()) Log.Warn($"Click-through verification failed on {m.DeviceName}.");
                Log.Info($"Overlay on {m.DeviceName}: {m.Bounds.Width}x{m.Bounds.Height} at ({m.Bounds.Left},{m.Bounds.Top}), DPI {m.Dpi}, render scale {scale:0.00}.");
            }
            catch (Exception ex)
            {
                w?.Dispose();
                Log.Error($"Could not create overlay on {m.DeviceName}; skipping that display", ex);
            }
        }
    }

    private static void RefreshSourceTargets(List<Target> targets, List<FrameSourceRuntime.TargetInfo> sourceTargets, ref int version)
    {
        sourceTargets.Clear();
        foreach (var t in targets) sourceTargets.Add(new FrameSourceRuntime.TargetInfo(t.Window, t.Display));
        version++;
    }

    private static void Teardown(List<Target> targets, List<DisplaySurface> surfaces)
    {
        foreach (var t in targets)
        {
            try { t.Window.Hide(); t.Dispose(); }
            catch (Exception ex) { Log.Warn($"Overlay teardown error: {ex.Message}"); }
        }
        targets.Clear();
        surfaces.Clear();
    }

    public void Dispose()
    {
        Stop(TimeSpan.FromSeconds(2));
        _wake.Dispose();
    }

    private sealed class DeviceLostException(Result result) : Exception($"Device lost: 0x{result.Code:X8}")
    {
        public Result Result { get; } = result;
    }
}
