using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Platform.Windows;
using Cyberpsychosis.Rendering;
using Vortice.Direct3D11;
using Windows.Graphics.Capture;

namespace Cyberpsychosis.Overlay;

/// <summary>Plain-language state of the frame source, for the UI.</summary>
public sealed record FrameSourceStatus(FrameSourceMode Mode, bool Active, string Text)
{
    public static readonly FrameSourceStatus Idle = new(FrameSourceMode.Procedural, true, "Procedural (generated imagery).");
}

/// <summary>
/// Owns the frame-source GPU resources on the render thread: the custom picture texture and the live captures
/// (one per display, or one for a window/display picked in the system picker). Decides per display what a draw
/// samples. Live capture runs only with consent and only after every overlay window is excluded from capture;
/// otherwise effects fall back to procedural imagery and the status says why.
/// </summary>
internal sealed class FrameSourceRuntime : IDisposable
{
    private PictureTexture? _picture;
    private readonly Dictionary<string, ScreenCapture> _screens = new(StringComparer.Ordinal);
    private ScreenCapture? _picked;
    private GraphicsCaptureItem? _pickedItem;
    private readonly HashSet<nint> _excluded = new();
    private bool _wasIdle = true;
    private FrameSourceSettings _settings = new();
    private int _syncedTargets = -1;             // target-list version the live captures were built for
    private (string?, int, int) _liveStatusKey;  // avoids formatting a status string every frame

    public FrameSourceStatus Status { get; private set; } = FrameSourceStatus.Idle;

    // ---- Diagnostics (no pixels: counts and sizes only)
    public long FramesCopied { get; private set; }
    public long ScreenDraws { get; private set; }
    public long PictureDraws { get; private set; }
    public long ProceduralDraws { get; private set; }
    public int ExcludedWindows => _excluded.Count;
    public int CaptureWidth { get; private set; }
    public int CaptureHeight { get; private set; }

    public sealed record TargetInfo(OverlayWindow Window, DisplaySurface Display);

    /// <summary>Brings resources in line with the settings. Call once per frame before drawing.</summary>
    public void Sync(GraphicsDevice gd, IReadOnlyList<TargetInfo> targets, int targetsVersion, FrameSourceSettings settings, PictureData? picture,
                     GraphicsCaptureItem? picked, string? pictureProblem, bool drawing, double now)
    {
        _settings = settings;
        switch (settings.Mode)
        {
            case FrameSourceMode.CustomImage:
                ReleaseCaptures(targets);
                if (picture is null)
                {
                    ReleasePicture();
                    var text = pictureProblem ?? "No image chosen yet. Frame effects use procedural imagery until you choose one.";
                    if (Status.Mode != FrameSourceMode.CustomImage || Status.Active || Status.Text != text) Status = new(FrameSourceMode.CustomImage, false, text);
                    return;
                }
                if (!ReferenceEquals(_picture?.Picture, picture) || Status.Mode != FrameSourceMode.CustomImage)
                {
                    ReleasePicture();
                    try { _picture = new PictureTexture(gd, picture); }
                    catch (Exception ex)
                    {
                        Log.Warn($"Custom image texture failed: {ex.Message}");
                        Status = new(FrameSourceMode.CustomImage, false, "The image could not be loaded on the GPU. Frame effects use procedural imagery.");
                        return;
                    }
                    Status = new(FrameSourceMode.CustomImage, true, $"Custom image: {Path.GetFileName(picture.SourcePath)} ({picture.Width} × {picture.Height}).");
                }
                return;

            case FrameSourceMode.LiveScreen:
                ReleasePicture();
                SyncLive(gd, targets, targetsVersion, settings, picked, drawing, now);
                return;

            default:
                ReleasePicture();
                ReleaseCaptures(targets);
                if (!ReferenceEquals(Status, FrameSourceStatus.Idle)) Status = FrameSourceStatus.Idle;
                return;
        }
    }

    private void SetStatus(bool active, string text)
    {
        if (Status.Mode == FrameSourceMode.LiveScreen && Status.Active == active && Status.Text == text) return;
        Status = new(FrameSourceMode.LiveScreen, active, text);
    }

    private void SyncLive(GraphicsDevice gd, IReadOnlyList<TargetInfo> targets, int targetsVersion, FrameSourceSettings s, GraphicsCaptureItem? picked, bool drawing, double now)
    {
        if (!s.LiveConsent)
        {
            ReleaseCaptures(targets);
            SetStatus(false, "Live screen is off until you allow it. Frame effects use procedural imagery.");
            return;
        }
        if (!ScreenCapture.IsSupported)
        {
            ReleaseCaptures(targets);
            SetStatus(false, "Live screen needs Windows 10 version 1903 or later with Windows Graphics Capture. Using procedural imagery.");
            return;
        }
        // Never capture ourselves: every overlay window must be excluded first, or no capture runs at all.
        foreach (var t in targets)
        {
            if (_excluded.Contains(t.Window.Handle)) continue;
            if (!t.Window.ExcludeFromCapture())
            {
                ReleaseCaptures(targets);
                SetStatus(false,
                    "Live screen is unavailable: the overlay cannot be excluded from capture on this Windows version (needs Windows 10 2004+). Using procedural imagery so the effect never captures itself.");
                return;
            }
            _excluded.Add(t.Window.Handle);
        }

        try
        {
            var rebuild = _syncedTargets != targetsVersion || !ReferenceEquals(picked, _pickedItem) || (picked is null && _screens.Count == 0) || (picked is not null && _picked is null);
            if (!rebuild) { /* captures already match the targets */ }
            else if (picked is not null)
            {
                foreach (var c in _screens.Values) c.Dispose();
                _screens.Clear();
                if (!ReferenceEquals(picked, _pickedItem) || _picked is null || _picked.Closed)
                {
                    _picked?.Dispose();
                    _picked = ScreenCapture.ForItem(gd, picked, s.HistoryFrames);
                    _pickedItem = picked;
                }
            }
            else
            {
                _picked?.Dispose(); _picked = null; _pickedItem = null;
                foreach (var t in targets)
                    if (!_screens.ContainsKey(t.Display.DeviceName))
                        _screens[t.Display.DeviceName] = ScreenCapture.ForMonitor(gd, t.Window.MonitorHandle, s.HistoryFrames);
                foreach (var stale in _screens.Keys.Where(k => targets.All(t => t.Display.DeviceName != k)).ToList())
                {
                    _screens[stale].Dispose();
                    _screens.Remove(stale);
                }
            }
            _syncedTargets = targetsVersion;
        }
        catch (Exception ex)
        {
            Log.Warn($"Live capture could not start: {ex.Message}");
            ReleaseCaptures(targets);
            _syncedTargets = targetsVersion; // no retry every frame; a source or display change retries
            SetStatus(false, "Live capture could not start on this system. Using procedural imagery.");
            return;
        }

        // Copy frames only while something is drawn; after an idle stretch, drop the history so no stale pixels show.
        if (!drawing) { _wasIdle = true; }
        else
        {
            if (_wasIdle) { _picked?.Invalidate(); foreach (var c in _screens.Values) c.Invalidate(); _wasIdle = false; }
            try
            {
                long copied = 0;
                if (_picked is not null) { _picked.Poll(now, s.CaptureFps); copied += _picked.FramesCopied; CaptureWidth = _picked.Width; CaptureHeight = _picked.Height; }
                foreach (var c in _screens.Values) { c.Poll(now, s.CaptureFps); copied += c.FramesCopied; CaptureWidth = c.Width; CaptureHeight = c.Height; }
                FramesCopied = Math.Max(FramesCopied, copied);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn($"Live capture frame failed: {ex.Message}");
            }
        }
        var key = (_picked?.Description, _screens.Count, s.CaptureFps);
        if (key == _liveStatusKey && Status.Mode == FrameSourceMode.LiveScreen && Status.Active) return;
        _liveStatusKey = key;
        SetStatus(true, _picked is not null
            ? $"Live: {(_picked.Description.Length > 0 ? _picked.Description : "picked source")} at {s.CaptureFps} fps. Overlays are excluded from capture; frames stay in GPU memory."
            : $"Live: {_screens.Count} display(s) at {s.CaptureFps} fps. Overlays are excluded from capture; frames stay in GPU memory.");
    }

    /// <summary>What a draw on <paramref name="display"/> samples (procedural when nothing usable is ready).</summary>
    public (FrameSourceConstants Constants, ID3D11ShaderResourceView? View) Resolve(DisplaySurface display)
    {
        var s = _settings;
        var resolved = ResolveCore(display, s);
        if (resolved.Constants.Kind == FrameSourceKind.Screen) ScreenDraws++;
        else if (resolved.Constants.Kind == FrameSourceKind.Picture) PictureDraws++;
        else ProceduralDraws++;
        return resolved;
    }

    private (FrameSourceConstants Constants, ID3D11ShaderResourceView? View) ResolveCore(DisplaySurface display, FrameSourceSettings s)
    {
        if (s.Mode == FrameSourceMode.CustomImage && _picture is not null)
            return (FrameSourceConstants.From(s) with { Kind = FrameSourceKind.Picture, PictureAspect = _picture.Picture.Aspect }, _picture.View);
        if (s.Mode == FrameSourceMode.LiveScreen)
        {
            if (_picked is { Filled: > 0, View: { } pv })
                return (FrameSourceConstants.From(s) with
                {
                    Kind = FrameSourceKind.Picture, PictureAspect = _picked.Aspect, HistoryHead = _picked.Head,
                    HistoryCount = _picked.Filled, HistoryIntervalMs = (float)_picked.IntervalMs,
                }, pv);
            if (_screens.TryGetValue(display.DeviceName, out var c) && c is { Filled: > 0, View: { } sv })
                return (FrameSourceConstants.From(s) with
                {
                    Kind = FrameSourceKind.Screen, HistoryHead = c.Head, HistoryCount = c.Filled, HistoryIntervalMs = (float)c.IntervalMs,
                }, sv);
        }
        return (FrameSourceConstants.Procedural, null);
    }

    public int ActiveCaptures => _screens.Count + (_picked is null ? 0 : 1);

    private void ReleasePicture() { _picture?.Dispose(); _picture = null; }

    private void ReleaseCaptures(IReadOnlyList<TargetInfo> targets)
    {
        foreach (var c in _screens.Values) c.Dispose();
        _screens.Clear();
        _picked?.Dispose(); _picked = null; _pickedItem = null;
        if (_excluded.Count == 0) return;
        foreach (var t in targets) if (_excluded.Contains(t.Window.Handle)) t.Window.IncludeInCapture(); // recordings show the overlay again
        _excluded.Clear();
        _syncedTargets = -1;
        _liveStatusKey = default;
    }

    /// <summary>Releases every GPU resource (device loss, overlay teardown). Windows are being destroyed anyway.</summary>
    public void Release()
    {
        ReleasePicture();
        foreach (var c in _screens.Values) c.Dispose();
        _screens.Clear();
        _picked?.Dispose(); _picked = null; _pickedItem = null;
        _excluded.Clear();
        _wasIdle = true;
        _syncedTargets = -1;
        _liveStatusKey = default;
    }

    public void Dispose() => Release();
}
