namespace Cyberpsychosis.Core.Model;

public enum LiveCaptureProtection { Inactive, AllCapturers, PreferDisplaySessionFilter }

/// <summary>How screen shares receive the effects.</summary>
public enum StreamingMode
{
    /// <summary>Share the entire display in Discord: the overlays are made eligible for display capture.</summary>
    EntireScreen,
    /// <summary>Also open the Stream View window (desktop + effects) for Discord application-window shares.</summary>
    StreamView,
}

public static class LiveCapturePolicy
{
    /// <param name="streamView">The Stream View is open: it needs a display capture even without Live Screen effects.</param>
    public static LiveCaptureProtection Resolve(FrameSourceSettings source, bool shareEffects, bool pickedSource, bool streamView = false)
    {
        var capturing = source.WantsLiveCapture || (streamView && source.LiveConsent);
        if (!capturing) return LiveCaptureProtection.Inactive;
        return shareEffects && !pickedSource
            ? LiveCaptureProtection.PreferDisplaySessionFilter
            : LiveCaptureProtection.AllCapturers;
    }

    /// <summary>
    /// Windows every internal display session must filter out. Overlays are listed only when sharing (otherwise they
    /// keep window-wide exclusion); the Stream View is always listed, since its own content must never be captured
    /// back into itself and window-wide exclusion would also hide it from Discord.
    /// </summary>
    public static IReadOnlyList<nint> SessionExclusions(IEnumerable<nint> overlays, bool shareOverlays, nint streamWindow)
    {
        var list = new List<nint>();
        if (shareOverlays) foreach (var h in overlays) if (h != 0 && !list.Contains(h)) list.Add(h);
        if (streamWindow != 0 && !list.Contains(streamWindow)) list.Add(streamWindow);
        return list;
    }
}

/// <summary>What the render thread should do for screen sharing, from the settings alone.</summary>
public sealed record StreamingPlan(bool ShareOverlays, bool StreamView, string? StreamViewBlocker)
{
    public static StreamingPlan From(DisplaySettings display, FrameSourceSettings source, bool pickedSource)
        => From(display.ShowEffectsInScreenShares, display.StreamingMode, source, pickedSource);

    public static StreamingPlan From(bool share, StreamingMode mode, FrameSourceSettings source, bool pickedSource)
    {
        if (!share) return new(false, false, null);
        if (mode != StreamingMode.StreamView) return new(true, false, null);
        if (!source.LiveConsent)
            return new(true, false, "Stream View copies your display, so it needs screen-capture permission (Effects › Frame source › Live Screen › Allow).");
        if (pickedSource)
            return new(true, false, "Stream View mirrors a whole display. Choose Use displays instead of a picked source.");
        return new(true, true, null);
    }
}

public enum CheckResult { Pass, Fail, NotChecked }

public sealed record StreamingCheck(string Level, CheckResult Result, string Detail);

/// <summary>Inputs for <see cref="StreamingDiagnostics.Evaluate"/>: counters from the running overlay, never pixels.</summary>
public sealed record StreamingSnapshot
{
    public bool SettingOn { get; init; }
    public StreamingMode Mode { get; init; }
    public bool OverlayRunning { get; init; }
    public bool DrawingEffects { get; init; }
    public int Overlays { get; init; }
    public int EligibleOverlays { get; init; }
    public int ExcludedOverlays { get; init; }
    public bool LiveCaptureActive { get; init; }
    public bool SessionsFiltered { get; init; }
    public bool PickedSource { get; init; }
    public string? StreamViewBlocker { get; init; }
    public bool StreamViewOpen { get; init; }
    public bool StreamViewFiltered { get; init; }
    public long StreamViewFrames { get; init; }
    /// <summary>Result of an owner-approved capture probe, if one ran (null = not run in this session).</summary>
    public bool? CapturedFrameHasEffects { get; init; }
}

/// <summary>
/// Turns overlay counters into the four verification levels the owner asked for. Each level is separate: a window that
/// Windows reports as capture-eligible is not proof that a capturer receives it, and nothing here can see what a
/// remote Discord viewer receives, so level 4 is never reported as passed.
/// </summary>
public static class StreamingDiagnostics
{
    public const string Local = "1. Visible locally";
    public const string Eligible = "2. Capture-eligible (Windows)";
    public const string Captured = "3. In a captured frame";
    public const string Remote = "4. Remote Discord viewer";
    public const string StreamViewLevel = "Stream View window";

    public static IReadOnlyList<StreamingCheck> Evaluate(StreamingSnapshot s)
    {
        var list = new List<StreamingCheck>();
        if (!s.OverlayRunning || s.Overlays == 0)
        {
            list.Add(new(Local, CheckResult.NotChecked, "No overlay is running. Start effects (or a preview), then test again."));
        }
        else
        {
            list.Add(new(Local, s.DrawingEffects ? CheckResult.Pass : CheckResult.NotChecked,
                s.DrawingEffects ? $"{s.Overlays} overlay(s) drawing effects." : $"{s.Overlays} overlay(s) running, nothing drawn right now."));
        }

        if (s.Overlays == 0) list.Add(new(Eligible, CheckResult.NotChecked, "Needs a running overlay."));
        else if (s.EligibleOverlays == s.Overlays)
            list.Add(new(Eligible, CheckResult.Pass, s.LiveCaptureActive
                ? "Every overlay is eligible; Live Screen filters them inside its own capture sessions."
                : "Every overlay is eligible for display capture."));
        else
        {
            string why;
            if (!s.SettingOn) why = "Show Effects in Screen Shares is off, and Live Screen hides the overlay from every capture.";
            else if (s.PickedSource) why = "A picked capture source keeps window-wide exclusion. Choose Use displays.";
            else if (s.LiveCaptureActive && !s.SessionsFiltered)
                why = "This Windows build could not verify per-session filtering, so Live Screen keeps the overlay hidden. Use Custom Image or Procedural to share.";
            else why = "Windows reports the overlay as excluded.";
            list.Add(new(Eligible, CheckResult.Fail, $"{s.ExcludedOverlays} of {s.Overlays} overlay(s) excluded. {why}"));
        }

        if (s.SettingOn && s.Mode == StreamingMode.StreamView)
        {
            if (s.StreamViewBlocker is not null) list.Add(new(StreamViewLevel, CheckResult.Fail, s.StreamViewBlocker));
            else if (!s.StreamViewOpen) list.Add(new(StreamViewLevel, CheckResult.NotChecked, "Opens while effects run."));
            else if (!s.StreamViewFiltered)
                list.Add(new(StreamViewLevel, CheckResult.Fail, "Windows could not filter the Stream View out of its own capture, so it shows only effects on black (no desktop) to avoid a feedback loop."));
            else if (s.StreamViewFrames == 0) list.Add(new(StreamViewLevel, CheckResult.NotChecked, "Open, waiting for the first desktop frame."));
            else list.Add(new(StreamViewLevel, CheckResult.Pass, $"Open and mirroring the desktop with effects ({s.StreamViewFrames} frames). Share the window \"CYBERPSYCHOSIS Stream View\" in Discord."));
        }

        list.Add(s.CapturedFrameHasEffects switch
        {
            true => new(Captured, CheckResult.Pass, "An independent capture contained the effects."),
            false => new(Captured, CheckResult.Fail, "An independent capture did not contain the effects."),
            null => new(Captured, CheckResult.NotChecked, "The app does not read your screen back to check this. The owner-approved capture probe (docs/SCREEN_SHARING.md) verifies it."),
        });
        list.Add(new(Remote, CheckResult.NotChecked, "Only a second Discord client or a friend watching your stream can confirm this."));
        return list;
    }

    /// <summary>One or two plain sentences for the Streaming Status line.</summary>
    public static string StatusLine(StreamingSnapshot s)
    {
        if (!s.SettingOn) return "Off. Turn it on so people watching your Discord stream can see the effects.";
        var stream = s.Mode == StreamingMode.StreamView;
        if (!s.OverlayRunning)
            return s.StreamViewBlocker ?? (stream
                ? "On. Start effects: the Stream View window opens behind your other windows. In Discord, share that window (or your entire screen)."
                : "On. Start effects, then share your ENTIRE SCREEN in Discord. Sharing only a game window cannot include the effects (use Stream View in Advanced Mode for that).");
        var display = s.Overlays > 0 && s.EligibleOverlays == s.Overlays
            ? $"Entire-screen shares can include the effects ({s.EligibleOverlays}/{s.Overlays} overlays eligible)."
            : $"Entire-screen shares cannot include the effects right now ({s.ExcludedOverlays}/{s.Overlays} overlays excluded; run the test for the reason).";
        if (!stream) return display + " A game-window share never includes them.";
        if (s.StreamViewBlocker is not null) return display + " Stream View: " + s.StreamViewBlocker;
        if (!s.StreamViewOpen) return display + " Stream View is not open.";
        return display + (s.StreamViewFiltered
            ? " Stream View is open: share the window \"CYBERPSYCHOSIS Stream View\" in Discord."
            : " Stream View is open but Windows cannot filter it from capture, so it shows effects on black.");
    }

    public static string Summary(IReadOnlyList<StreamingCheck> checks)
        => string.Join("\n", checks.Select(c => $"{(c.Result switch { CheckResult.Pass => "PASS", CheckResult.Fail => "FAIL", _ => "—" })}  {c.Level}: {c.Detail}"));
}
