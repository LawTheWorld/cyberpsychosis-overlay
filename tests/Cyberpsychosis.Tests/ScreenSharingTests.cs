using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Xunit;

namespace Cyberpsychosis.Tests;

public class ScreenSharingTests
{
    [Fact]
    public void PreferenceIsGlobalAndDefaultsOffForExistingSettings()
    {
        var settings = SettingsStore.Deserialize("{}");
        Assert.False(settings.Global.Display.ShowEffectsInScreenShares);
        settings.Global.Display.ShowEffectsInScreenShares = true;
        foreach (var profile in BuiltInPresets.Create(EffectRegistry.CreateDefault()))
            settings.ApplyVisualProfile(profile.Name, profile.Experience);
        var loaded = SettingsStore.Deserialize(SettingsStore.Serialize(settings));
        Assert.True(loaded.Global.Display.ShowEffectsInScreenShares);
        Assert.False(loaded.Global.FrameSource.LiveConsent);
    }

    [Fact]
    public void SharingTransitionsRespectOverridesConsentAndPickedSources()
    {
        var source = new FrameSourceSettings { Mode = FrameSourceMode.CustomImage, LiveConsent = true };
        Assert.Equal(LiveCaptureProtection.Inactive, LiveCapturePolicy.Resolve(source, true, false));
        source.SetOverride("frame-multiplication", FrameSourceMode.LiveScreen);
        Assert.Equal(LiveCaptureProtection.AllCapturers, LiveCapturePolicy.Resolve(source, false, false));
        Assert.Equal(LiveCaptureProtection.PreferDisplaySessionFilter, LiveCapturePolicy.Resolve(source, true, false));
        Assert.Equal(LiveCaptureProtection.AllCapturers, LiveCapturePolicy.Resolve(source, true, true));
        source.LiveConsent = false;
        Assert.Equal(LiveCaptureProtection.Inactive, LiveCapturePolicy.Resolve(source, true, false));
    }

    private sealed class Session(bool verified) : IDisposable
    {
        public bool Verified => verified;
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void EveryMonitorMustVerifyBeforeLiftingAffinity(bool secondVerified, bool expected)
    {
        using var set = new DisplayCaptureSet<Session>();
        var sessions = new[] { new Session(true), new Session(secondVerified) };
        Assert.Equal(expected, set.Rebuild(new[] { 0, 1 }, i => i.ToString(), i => sessions[i], s => s.Verified));
        Assert.Equal(2, set.Count); // both continue with global protection if filtering failed
        Assert.False(set.Rebuild(Array.Empty<int>(), i => i.ToString(), i => sessions[i], s => s.Verified));
        Assert.All(sessions, s => Assert.Equal(1, s.Disposals));
    }

    [Fact]
    public void FailedDeviceRebuildDropsOldAndPartialHistoriesAndAllowsRecovery()
    {
        using var set = new DisplayCaptureSet<Session>();
        var old = new Session(true);
        var partial = new Session(true);
        set.Rebuild(new[] { "old" }, s => s, _ => old, s => s.Verified);
        Assert.Throws<InvalidOperationException>(() => set.Rebuild(new[] { "a", "b" }, s => s,
            s => s == "a" ? partial : throw new InvalidOperationException("Simulated device loss"), s => s.Verified));
        Assert.Equal(0, set.Count);
        Assert.Equal(1, old.Disposals);
        Assert.Equal(1, partial.Disposals);
        var recovered = new Session(true);
        Assert.True(set.Rebuild(new[] { "a" }, s => s, _ => recovered, s => s.Verified));
        set.Dispose(); // emergency teardown followed by application shutdown
        set.Dispose();
        Assert.Equal(1, recovered.Disposals);
        Assert.False(set.TryGetValue("a", out _));
    }
}
