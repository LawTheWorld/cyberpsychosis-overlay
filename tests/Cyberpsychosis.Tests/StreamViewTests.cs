using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Xunit;

namespace Cyberpsychosis.Tests;

/// <summary>Stream View plan, exclusion lists, diagnostics levels and persistence (render-thread wiring is checked on screen).</summary>
public class StreamViewTests
{
    [Fact]
    public void StreamingModeDefaultsToEntireScreenAndPersistsAcrossProfiles()
    {
        var settings = SettingsStore.Deserialize("{}");
        Assert.Equal(StreamingMode.EntireScreen, settings.Global.Display.StreamingMode);
        Assert.Equal("", settings.Global.Display.StreamViewDisplay);
        settings.Global.Display.ShowEffectsInScreenShares = true;
        settings.Global.Display.StreamingMode = StreamingMode.StreamView;
        settings.Global.Display.StreamViewDisplay = @"\\.\DISPLAY2";
        foreach (var profile in BuiltInPresets.Create(EffectRegistry.CreateDefault()))
            settings.ApplyVisualProfile(profile.Name, profile.Experience);
        var json = SettingsStore.Serialize(settings);
        Assert.Contains("\"streamingMode\": \"StreamView\"", json);
        var loaded = SettingsStore.Deserialize(json);
        Assert.Equal(StreamingMode.StreamView, loaded.Global.Display.StreamingMode);
        Assert.Equal(@"\\.\DISPLAY2", loaded.Global.Display.StreamViewDisplay);
        Assert.True(loaded.Global.Display.ShowEffectsInScreenShares);
    }

    [Fact]
    public void CamelCaseJsonFromAnEarlierBuildLoads()
    {
        var loaded = SettingsStore.Deserialize("{\"global\":{\"display\":{\"showEffectsInScreenShares\":true,\"streamingMode\":\"StreamView\"}}}");
        Assert.True(loaded.Global.Display.ShowEffectsInScreenShares);
        Assert.Equal(StreamingMode.StreamView, loaded.Global.Display.StreamingMode);
    }

    [Fact]
    public void PlanOpensStreamViewOnlyWithTheSwitchConsentAndDisplayCapture()
    {
        var display = new DisplaySettings { StreamingMode = StreamingMode.StreamView };
        var source = new FrameSourceSettings { Mode = FrameSourceMode.Procedural, LiveConsent = true };
        Assert.Equal(new StreamingPlan(false, false, null), StreamingPlan.From(display, source, false));

        display.ShowEffectsInScreenShares = true;
        Assert.Equal(new StreamingPlan(true, true, null), StreamingPlan.From(display, source, false));

        var picked = StreamingPlan.From(display, source, true);
        Assert.False(picked.StreamView);
        Assert.Contains("Use displays", picked.StreamViewBlocker);

        source.LiveConsent = false;
        var noConsent = StreamingPlan.From(display, source, false);
        Assert.True(noConsent.ShareOverlays);
        Assert.False(noConsent.StreamView);
        Assert.Contains("permission", noConsent.StreamViewBlocker);

        display.StreamingMode = StreamingMode.EntireScreen;
        Assert.Equal(new StreamingPlan(true, false, null), StreamingPlan.From(display, source, false));
    }

    [Fact]
    public void StreamViewNeedsCaptureEvenWithoutLiveScreenEffects()
    {
        var source = new FrameSourceSettings { Mode = FrameSourceMode.Procedural, LiveConsent = true };
        Assert.Equal(LiveCaptureProtection.Inactive, LiveCapturePolicy.Resolve(source, true, false));
        Assert.Equal(LiveCaptureProtection.PreferDisplaySessionFilter, LiveCapturePolicy.Resolve(source, true, false, streamView: true));
        Assert.Equal(LiveCaptureProtection.AllCapturers, LiveCapturePolicy.Resolve(source, false, false, streamView: true));
        source.LiveConsent = false;
        Assert.Equal(LiveCaptureProtection.Inactive, LiveCapturePolicy.Resolve(source, true, false, streamView: true));
    }

    [Fact]
    public void SessionExclusionsAlwaysListTheStreamViewAndOverlaysOnlyWhenSharing()
    {
        nint[] overlays = [101, 102, 0, 101];
        Assert.Empty(LiveCapturePolicy.SessionExclusions(overlays, false, 0));
        Assert.Equal(new nint[] { 900 }, LiveCapturePolicy.SessionExclusions(overlays, false, 900));
        Assert.Equal(new nint[] { 101, 102 }, LiveCapturePolicy.SessionExclusions(overlays, true, 0));
        Assert.Equal(new nint[] { 101, 102, 900 }, LiveCapturePolicy.SessionExclusions(overlays, true, 900));
        Assert.Equal(new nint[] { 101 }, LiveCapturePolicy.SessionExclusions([101], true, 101));
    }

    private static StreamingSnapshot Running(int overlays = 1, int eligible = 1) => new()
    {
        SettingOn = true, OverlayRunning = true, DrawingEffects = true, Overlays = overlays,
        EligibleOverlays = eligible, ExcludedOverlays = overlays - eligible,
    };

    private static CheckResult ResultOf(IReadOnlyList<StreamingCheck> checks, string level) => checks.Single(c => c.Level == level).Result;

    [Fact]
    public void DiagnosticsKeepTheFourLevelsSeparate()
    {
        var idle = StreamingDiagnostics.Evaluate(new StreamingSnapshot { SettingOn = true });
        Assert.Equal(CheckResult.NotChecked, ResultOf(idle, StreamingDiagnostics.Local));
        Assert.Equal(CheckResult.NotChecked, ResultOf(idle, StreamingDiagnostics.Eligible));

        var ok = StreamingDiagnostics.Evaluate(Running());
        Assert.Equal(CheckResult.Pass, ResultOf(ok, StreamingDiagnostics.Local));
        Assert.Equal(CheckResult.Pass, ResultOf(ok, StreamingDiagnostics.Eligible));
        // Eligibility is not a captured frame, and nothing local can stand in for the remote viewer.
        Assert.Equal(CheckResult.NotChecked, ResultOf(ok, StreamingDiagnostics.Captured));
        Assert.Equal(CheckResult.NotChecked, ResultOf(ok, StreamingDiagnostics.Remote));

        var probed = StreamingDiagnostics.Evaluate(Running() with { CapturedFrameHasEffects = true });
        Assert.Equal(CheckResult.Pass, ResultOf(probed, StreamingDiagnostics.Captured));
        Assert.Equal(CheckResult.NotChecked, ResultOf(probed, StreamingDiagnostics.Remote));
    }

    [Theory]
    [InlineData(false, false, false, "is off")]
    [InlineData(true, true, false, "picked capture source")]
    [InlineData(true, false, true, "could not verify")]
    public void ExcludedOverlaysExplainWhy(bool settingOn, bool picked, bool liveUnfiltered, string reason)
    {
        var s = Running(2, 0) with { SettingOn = settingOn, PickedSource = picked, LiveCaptureActive = liveUnfiltered, SessionsFiltered = false };
        var check = StreamingDiagnostics.Evaluate(s).Single(c => c.Level == StreamingDiagnostics.Eligible);
        Assert.Equal(CheckResult.Fail, check.Result);
        Assert.Contains("2 of 2", check.Detail);
        Assert.Contains(reason, check.Detail);
    }

    [Fact]
    public void StreamViewLevelReportsBlockersFeedbackProtectionAndFrames()
    {
        var baseSnap = Running() with { Mode = StreamingMode.StreamView };
        StreamingCheck Level(StreamingSnapshot s) => StreamingDiagnostics.Evaluate(s).Single(c => c.Level == StreamingDiagnostics.StreamViewLevel);

        Assert.Equal(CheckResult.Fail, Level(baseSnap with { StreamViewBlocker = "needs permission" }).Result);
        Assert.Equal(CheckResult.NotChecked, Level(baseSnap).Result);
        var unfiltered = Level(baseSnap with { StreamViewOpen = true });
        Assert.Equal(CheckResult.Fail, unfiltered.Result);
        Assert.Contains("black", unfiltered.Detail);
        Assert.Equal(CheckResult.NotChecked, Level(baseSnap with { StreamViewOpen = true, StreamViewFiltered = true }).Result);
        var live = Level(baseSnap with { StreamViewOpen = true, StreamViewFiltered = true, StreamViewFrames = 42 });
        Assert.Equal(CheckResult.Pass, live.Result);
        Assert.Contains("CYBERPSYCHOSIS Stream View", live.Detail);

        Assert.DoesNotContain(StreamingDiagnostics.Evaluate(Running()), c => c.Level == StreamingDiagnostics.StreamViewLevel);
    }

    [Fact]
    public void StatusLineGivesTheShareTargetInPlainWords()
    {
        Assert.StartsWith("Off", StreamingDiagnostics.StatusLine(new StreamingSnapshot()));
        Assert.Contains("ENTIRE SCREEN", StreamingDiagnostics.StatusLine(new StreamingSnapshot { SettingOn = true }));
        Assert.Contains("Stream View window opens", StreamingDiagnostics.StatusLine(new StreamingSnapshot { SettingOn = true, Mode = StreamingMode.StreamView }));
        Assert.Contains("can include", StreamingDiagnostics.StatusLine(Running()));
        Assert.Contains("cannot include", StreamingDiagnostics.StatusLine(Running(1, 0)));
        Assert.Contains("share the window", StreamingDiagnostics.StatusLine(Running() with
        {
            Mode = StreamingMode.StreamView, StreamViewOpen = true, StreamViewFiltered = true,
        }));
        var summary = StreamingDiagnostics.Summary(StreamingDiagnostics.Evaluate(Running()));
        Assert.Contains("PASS  1. Visible locally", summary);
        Assert.Contains("—  4. Remote Discord viewer", summary);
    }
}
