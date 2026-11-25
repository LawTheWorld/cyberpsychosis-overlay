using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Xunit;

namespace Cyberpsychosis.Tests;

/// <summary>
/// Policy: every registered effect is eligible (enabled) in fresh configurations; saved user choices, profiles and
/// the official presets are never overwritten by that default.
/// </summary>
public class DefaultEligibilityTests
{
    private static readonly EffectRegistry Registry = EffectRegistry.CreateDefault();

    [Fact]
    public void EveryRegisteredEffect_IsEligibleByDefault()
    {
        Assert.All(Registry.All, d =>
        {
            Assert.True(d.Metadata.DefaultEnabled, $"{d.Metadata.Id} must default to enabled");
            Assert.True(d.Metadata.CreateDefaultSettings().Enabled);
        });
    }

    [Fact]
    public void FreshInstall_EnablesEveryEffect_WithMediumTuning()
    {
        var fresh = CreativeProfiles.FreshInstall(Registry);
        var medium = BuiltInPresets.Create(Registry).Single(p => p.Name == BuiltInPresets.Medium).Experience;
        Assert.Equal(Registry.All.Count, fresh.Effects.Count);
        Assert.All(fresh.Effects.Values, s => Assert.True(s.Enabled));
        Assert.Equal(medium.MasterIntensity, fresh.MasterIntensity);
        Assert.Equal(medium.MasterFrequency, fresh.MasterFrequency);
        Assert.Equal(medium.MaxSimultaneousEffects, fresh.MaxSimultaneousEffects);
        foreach (var (id, s) in medium.Effects)
            Assert.Equal(s.Values.OrderBy(v => v.Key), fresh.Effects[id].Values.OrderBy(v => v.Key)); // strength, frequency… unchanged
    }

    [Fact]
    public void FullSpectrum_IsACreativeProfile_NotAFifthOfficialPreset()
    {
        var official = BuiltInPresets.Create(Registry);
        Assert.Equal(4, official.Count);
        var full = CreativeProfiles.Create(Registry).Single(p => p.Name == CreativeProfiles.FullSpectrum);
        Assert.Equal(ProfileKind.Creative, full.Kind);
        Assert.All(full.Experience.Effects.Values, s => Assert.True(s.Enabled));
    }

    [Fact]
    public void OfficialPresets_KeepTheirOwnEffectSelection()
    {
        var low = BuiltInPresets.Create(Registry).Single(p => p.Name == BuiltInPresets.Low).Experience;
        // LOW still has no screen-wide effects and keeps the frame expansion off, exactly as before the policy change.
        Assert.False(low.Effects["sandevistan"].Enabled);
        Assert.False(low.Effects["chromatic-shockwave"].Enabled);
        Assert.False(low.Effects["frame-multiplication"].Enabled);
        Assert.False(low.Effects["scanlines"].Enabled);
        Assert.True(low.Effects["rgb-desync"].Enabled);
        Assert.True(low.Effects.Values.Count(s => !s.Enabled) > 10);
    }

    [Fact]
    public void Normalize_KeepsUserDisabledEffects_AndAddsMissingEffectsAsEnabled()
    {
        var e = CreativeProfiles.FreshInstall(Registry);
        e.Effects["rgb-desync"].Enabled = false;            // the user's choice
        e.Effects.Remove("time-skip");                       // an effect this saved configuration has never seen
        Registry.NormalizeExperience(e);
        Assert.False(e.Effects["rgb-desync"].Enabled);
        Assert.True(e.Effects["time-skip"].Enabled);
    }

    [Fact]
    public void SavedChoices_SurviveRestart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cp-eligibility-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "settings.json");
            var settings = new AppSettings { Experience = CreativeProfiles.FreshInstall(Registry), ActiveProfile = CreativeProfiles.FullSpectrum };
            settings.Experience.Effects["frame-multiplication"].Enabled = false;
            settings.Audio.MasterVolume = 0.42;
            new SettingsStore(file).Save(settings);

            var loaded = new SettingsStore(file).Load();
            Registry.NormalizeExperience(loaded.Experience);
            Assert.False(loaded.Experience.Effects["frame-multiplication"].Enabled);
            Assert.True(loaded.Experience.Effects["time-skip"].Enabled);
            Assert.Equal(0.42, loaded.Audio.MasterVolume, 6);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void CustomProfiles_KeepTheirSavedEffectChoices()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cp-eligibility-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pm = new ProfileManager(dir, () => BuiltInPresets.Create(Registry).Concat(CreativeProfiles.Create(Registry)).ToList(), Registry.NormalizeExperience);
            var e = CreativeProfiles.FreshInstall(Registry);
            e.Effects["ghost-cascade"].Enabled = false;
            pm.Save("Mine", "", e);
            var reloaded = new ProfileManager(dir, () => BuiltInPresets.Create(Registry).ToList(), Registry.NormalizeExperience).Find("Mine")!;
            Assert.False(reloaded.Experience.Effects["ghost-cascade"].Enabled);
            Assert.True(reloaded.Experience.Effects["ghost-signals"].Enabled);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
