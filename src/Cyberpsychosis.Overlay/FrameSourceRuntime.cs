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
/// (one per display, or one for a window/display picked in the system picker). Each is kept only while the global
/// source or a per-effect override uses it, so both can be bound at once. Live capture runs only with consent and
/// only after every overlay window is excluded from capture; otherwise effects asking for it draw procedural
/// imagery and the status says why.
/// </summary>
internal sealed class FrameSourceRuntime : IDisposable
{
    private PictureTexture? _picture;
    private readonly DisplayCaptureSet<ScreenCapture> _screens = new();
    private ScreenCapture? _picked;
    private GraphicsCaptureItem? _pickedItem;
    private readonly HashSet<nint> _excluded = new();
    private bool _wasIdle = true;
    private bool _sessionsFiltered;
    private FrameSourceSettings _settings = new();
    private int _syncedTargets = -1;             // target-list version the live captures were built for
    private (string?, int, int) _liveStatusKey;  // avoids formatting a status string every frame
    private FrameSourceStatus _pictureStatus = new(FrameSourceMode.CustomImage, false, "No image chosen yet.");
    private FrameSourceStatus _liveStatus = new(FrameSourceMode.LiveScreen, false, "Live screen is not running.");

    /// <summary>Status of the global source (what frame effects without an override show).</summary>
    public FrameSourceStatus Status { get; private set; } = FrameSourceStatus.Idle;

    /// <summary>Status of a specific source (used for per-effect overrides).</summary>
    public FrameSourceStatus StatusFor(FrameSourceMode mode) => mode switch
    {
        FrameSourceMode.CustomImage => _pictureStatus,
        FrameSourceMode.LiveScreen => _liveStatus,
        _ => FrameSourceStatus.Idle,
    };

    // ---- Diagnostics (no pixels: counts and sizes only)
    public long FramesCopied { get; private set; }
    public long ScreenDraws { get; private set; }
    public long PictureDraws { get; private set; }
    public long ProceduralDraws { get; private set; }
    public bool DisplaySessionsFiltered => _sessionsFiltered;
    public int CaptureWidth { get; private set; }
    public int CaptureHeight { get; private set; }

    public sealed record TargetInfo(OverlayWindow Window, DisplaySurface Display);

    /// <summary>Brings resources in line with the settings. Call once per frame before drawing.</summary>
    public void Sync(GraphicsDevice gd, IReadOnlyList<TargetInfo> targets, int targetsVersion, FrameSourceSettings settings, PictureData? picture,
                     GraphicsCaptureItem? picked, string? pictureProblem, bool drawing, double now, bool shareDisplays)
    {
        _settings = settings;
        if (settings.Needs(FrameSourceMode.CustomImage)) SyncPicture(gd, picture, pictureProblem);
        else ReleasePicture();
        if (settings.Needs(FrameSourceMode.LiveScreen)) SyncLive(gd, targets, targetsVersion, settings, picked, drawing, now, shareDisplays);
        else ReleaseCaptures(targets);
        var global = StatusFor(settings.Mode);
        if (!ReferenceEquals(Status, global)) Status = global;
    }

    private void SyncPicture(GraphicsDevice gd, PictureData? picture, string? pictureProblem)
    {
        if (picture is null)
        {
            ReleasePicture();
            var text = pictureProblem ?? "No image chosen yet. Choose Global Image; until then these effects show procedural imagery.";
            if (_pictureStatus.Active || _pictureStatus.Text != text) _pictureStatus = new(FrameSourceMode.CustomImage, false, text);
            return;
        }
        if (ReferenceEquals(_picture?.Picture, picture)) return;
        ReleasePicture();
        try { _picture = new PictureTexture(gd, picture); }
        catch (Exception ex)
        {
            Log.Warn($"Custom image texture failed: {ex.Message}");
            _pictureStatus = new(FrameSourceMode.CustomImage, false, "The image could not be loaded on the GPU. These effects show procedural imagery instead.");
            return;
        }
        _pictureStatus = new(FrameSourceMode.CustomImage, true, $"Custom image: {Path.GetFileName(picture.SourcePath)} ({picture.Width} × {picture.Height}).");
    }

    private void SetStatus(bool active, string text)
    {
        if (_liveStatus.Active == active && _liveStatus.Text == text) return;
        _liveStatus = new(FrameSourceMode.LiveScreen, active, text);
    }

    private void SyncLive(GraphicsDevice gd, IReadOnlyList<TargetInfo> targets, int targetsVersion, FrameSourceSettings s, GraphicsCaptureItem? picked, bool drawing, double now, bool shareDisplays)
    {
        if (!s.LiveConsent)
        {
            ReleaseCaptures(targets);
            SetStatus(false, "Live screen is waiting for your permission (Effects › Frame source). Until you allow it, these effects show procedural imagery.");
            return;
        }
        if (!ScreenCapture.IsSupported)
        {
            ReleaseCaptures(targets);
            SetStatus(false, "Live screen needs Windows 10 version 1903 or later with Windows Graphics Capture. These effects show procedural imagery; choose Custom image or Procedural.");
            return;
        }
        // Never capture ourselves: every overlay window must be excluded first, or no capture runs at all.
        foreach (var t in targets)
        {
            if (_sessionsFiltered || _excluded.Contains(t.Window.Handle)) continue;
            if (!t.Window.ExcludeFromCapture())
            {
                ReleaseCaptures(targets);
                SetStatus(false,
                    "Live screen is unavailable: the overlay cannot be excluded from capture on this Windows version (needs Windows 10 2004+). These effects show procedural imagery so they never capture themselves.");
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
                _screens.Dispose();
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
                _sessionsFiltered = RebuildDisplaySessions(gd, targets, s.HistoryFrames, shareDisplays);
                if (_sessionsFiltered)
                {
                    foreach (var t in targets) t.Window.IncludeInCapture();
                    _excluded.Clear();
                }
            }
            _syncedTargets = targetsVersion;
        }
        catch (Exception ex)
        {
            Log.Warn($"Live capture could not start: {ex.Message}");
            ReleaseCaptures(targets);
            _syncedTargets = targetsVersion; // no retry every frame; a source or display change retries
            SetStatus(false, "Live capture could not start on this system. These effects show procedural imagery; choose Custom image or Procedural.");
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
        if (key == _liveStatusKey && _liveStatus.Active) return;
        _liveStatusKey = key;
        SetStatus(true, _picked is not null
            ? $"Live: {(_picked.Description.Length > 0 ? _picked.Description : "picked source")} at {s.CaptureFps} fps. Overlays are excluded from capture; frames stay in GPU memory."
            : $"Live: {_screens.Count} display(s) at {s.CaptureFps} fps. " + (_sessionsFiltered
                ? "Overlay windows are filtered inside each Live Screen session."
                : "Overlays are excluded from capture; frames stay in GPU memory."));
    }

    /// <summary>
    /// What a draw on <paramref name="display"/> can sample: the live capture and/or the custom image. A view is null
    /// when that source is not ready; effects asking for it then draw procedural imagery.
    /// </summary>
    public (FrameSourceConstants Constants, ID3D11ShaderResourceView? Live, ID3D11ShaderResourceView? Picture) Resolve(DisplaySurface display)
    {
        var c = FrameSourceConstants.From(_settings);
        ID3D11ShaderResourceView? live = null, pictureView = null;
        if (_picture is not null)
        {
            c = c with { PictureReady = true, PictureAspect = _picture.Picture.Aspect };
            pictureView = _picture.View;
        }
        if (_picked is { Filled: > 0, View: { } pv })
        {
            c = c with
            {
                Live = FrameSourceKind.Picture, LiveAspect = _picked.Aspect, HistoryHead = _picked.Head,
                HistoryCount = _picked.Filled, HistoryIntervalMs = (float)_picked.IntervalMs,
            };
            live = pv;
        }
        else if (_screens.TryGetValue(display.DeviceName, out var cap) && cap is { Filled: > 0, View: { } sv })
        {
            c = c with { Live = FrameSourceKind.Screen, HistoryHead = cap.Head, HistoryCount = cap.Filled, HistoryIntervalMs = (float)cap.IntervalMs };
            live = sv;
        }
        if (live is not null) ScreenDraws++;
        if (pictureView is not null) PictureDraws++;
        if (live is null && pictureView is null) ProceduralDraws++;
        return (c, live, pictureView);
    }

    public int ActiveCaptures => _screens.Count + (_picked is null ? 0 : 1);

    private bool RebuildDisplaySessions(GraphicsDevice gd, IReadOnlyList<TargetInfo> targets, int history, bool share)
    {
        var exclusions = share ? targets.Select(t => new Windows.UI.WindowId((ulong)t.Window.Handle)).ToArray() : null;
        return _screens.Rebuild(targets, t => t.Display.DeviceName,
            t => ScreenCapture.ForMonitor(gd, t.Window.MonitorHandle, history, exclusions), c => c.SessionFiltered);
    }

    private void ReleasePicture() { _picture?.Dispose(); _picture = null; }

    private void ReleaseCaptures(IReadOnlyList<TargetInfo> targets)
    {
        _screens.Dispose();
        _picked?.Dispose(); _picked = null; _pickedItem = null;
        _sessionsFiltered = false;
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
        _screens.Dispose();
        _picked?.Dispose(); _picked = null; _pickedItem = null;
        _excluded.Clear();
        _wasIdle = true;
        _sessionsFiltered = false;
        _syncedTargets = -1;
        _liveStatusKey = default;
    }

    public void Dispose() => Release();
}
