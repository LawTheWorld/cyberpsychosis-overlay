using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;
using Xunit;

namespace Cyberpsychosis.Tests;

/// <summary>
/// Global frame source: Live Screen as the preferred default, upgrades that keep saved choices, inheritance, explicit
/// per-effect overrides, Apply to All, persistence and independence from visual profiles.
/// </summary>
public class GlobalFrameSourceTests
{
    private static readonly EffectRegistry Registry = EffectRegistry.CreateDefault();

    /// <summary>Every effect registered as using frame sources (the Apply to All set).</summary>
    private static readonly string[] FrameEffects = Registry.All.Where(d => d.Metadata.UsesFrameSource).Select(d => d.Metadata.Id).ToArray();

    private static readonly string[] ExpectedFrameEffects =
    [
        "frame-multiplication", "recursive-window-echo", "vertical-slice-conveyor", "signal-inversion", "edge-leakage",
        "tearing-rift", "time-skip", "phantom-focus", "temporal-stutter", "frame-dislocation",
    ];

    // ---- 1, 2: defaults and authorization

    [Fact]
    public void FreshSettings_PreferLiveScreen_ForEveryFrameEffect()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        var cfg = EngineConfig.Build(settings, Registry);
        Assert.Equal(FrameSourceMode.LiveScreen, settings.Global.FrameSource.Mode);
        Assert.All(FrameEffects, id => Assert.Equal(FrameSourceMode.LiveScreen, cfg.Effects[id].FrameSource));
    }

    [Fact]
    public void LiveScreenPreference_AloneNeverAllowsCapture()
    {
        var fs = new FrameSourceSettings();
        Assert.True(fs.Needs(FrameSourceMode.LiveScreen));
        Assert.False(fs.WantsLiveCapture);              // no consent: the runtime starts no capture
        fs.LiveConsent = true;
        Assert.True(fs.WantsLiveCapture);
        fs.Mode = FrameSourceMode.Procedural;
        Assert.False(fs.WantsLiveCapture);              // consent alone does not capture either: nothing uses it
        fs.SetOverride("time-skip", FrameSourceMode.LiveScreen);
        Assert.True(fs.WantsLiveCapture);               // an override is enough
    }

    [Fact]
    public void FreshInstallProfile_DoesNotGrantCaptureConsent()
    {
        var settings = new AppSettings { Experience = CreativeProfiles.FreshInstall(Registry) };
        Assert.False(settings.Global.FrameSource.LiveConsent);
        Assert.False(settings.Global.FrameSource.WantsLiveCapture);
    }

    // ---- 3: upgrades keep saved choices

    [Theory]
    [InlineData("Procedural")]
    [InlineData("CustomImage")]
    [InlineData("LiveScreen")]
    public void SavedSourceModes_SurviveTheUpgrade(string mode)
    {
        var json = """{"schemaVersion":5,"global":{"frameSource":{"mode":"MODE","imagePath":"C:\\Pictures\\mine.png","fit":"Fit","imageOpacity":0.5,"liveConsent":false}}}""".Replace("MODE", mode);
        var fs = SettingsStore.Deserialize(json).Global.FrameSource;
        Assert.Equal(Enum.Parse<FrameSourceMode>(mode), fs.Mode);
        Assert.Equal(@"C:\Pictures\mine.png", fs.ImagePath);   // the user's image is never overwritten
        Assert.Equal(ImageFit.Fit, fs.Fit);
        Assert.Equal(0.5, fs.ImageOpacity, 6);
        Assert.False(fs.LiveConsent);
    }

    [Fact]
    public void LegacyPerEffectProcedural_BecomesAGlobalOverride()
    {
        var json = """
        {"schemaVersion":5,
         "experience":{"effects":{
            "time-skip":{"enabled":true,"values":{"strength":0.5,"source":1}},
            "frame-multiplication":{"enabled":true,"values":{"strength":0.5,"source":0}}}},
         "global":{"frameSource":{"mode":"CustomImage","imagePath":"C:\\a.png"}}}
        """;
        var s = SettingsStore.Deserialize(json);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.Equal(FrameSourceMode.Procedural, s.Global.FrameSource.Overrides["time-skip"]);
        Assert.False(s.Global.FrameSource.Overrides.ContainsKey("frame-multiplication")); // 0 = followed the shared source
        Assert.False(s.Experience.Effects["time-skip"].Values.ContainsKey(SettingsStore.LegacySourceKey));
        Assert.Equal(FrameSourceMode.CustomImage, s.Global.FrameSource.Mode);
    }

    [Fact]
    public void CurrentSchema_DoesNotRerunTheLegacyMigration()
    {
        var json = """{"schemaVersion":SCHEMA,"experience":{"effects":{"time-skip":{"enabled":true,"values":{"source":1}}}}}""".Replace("SCHEMA", AppSettings.CurrentSchemaVersion.ToString());
        Assert.Empty(SettingsStore.Deserialize(json).Global.FrameSource.Overrides);
    }

    // ---- 4, 12: global image reaches every compatible effect, with its settings

    [Fact]
    public void GlobalCustomImage_FlagsEveryCompatibleEffect()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
        var cfg = EngineConfig.Build(settings, Registry);
        Assert.All(FrameEffects, id => Assert.Equal(FrameSourceMode.CustomImage, cfg.Effects[id].FrameSource));
        var quads = Render(settings, FrameMultiplicationEffect.Id);
        Assert.NotEmpty(quads);
        Assert.All(quads, q => Assert.Equal(FrameSourceParameter.PictureFlag, q.Params.W));
    }

    [Fact]
    public void RegionFrameEffects_CarryTheSourceFlag()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
        var quads = Render(settings, "time-skip");
        Assert.NotEmpty(quads);
        Assert.All(quads.Where(q => FrameSourceMath.Color2IsSourceRect(q.Params2.X)), q => Assert.Equal(FrameSourceParameter.PictureFlag, q.Params.W));
    }

    [Fact]
    public void GlobalImageSettings_AreOneSetSharedByEveryEffect()
    {
        // Image mapping lives only in Global.FrameSource (one copy, read by the renderer for every draw); effects carry
        // no image parameters of their own, so a change applies to all of them at once.
        var fs = new FrameSourceSettings { Fit = ImageFit.Fit, MaintainAspect = true, ImageScale = 1.5, ImageOpacity = 0.6, CropX = 0.1, CropWidth = 0.8 }.Sanitize();
        Assert.Equal(ImageFit.Fit, fs.EffectiveFit);
        fs.MaintainAspect = false;
        Assert.Equal(ImageFit.Stretch, fs.EffectiveFit);
        string[] imageKeys = ["fit", "imageScale", "imageOpacity", "crop", "background", "imagePath"];
        Assert.All(FrameEffects, id => Assert.DoesNotContain(Registry.Find(id)!.Metadata.Parameters, p => imageKeys.Contains(p.Key)));
    }

    // ---- 5, 6, 7, 8: Apply to All, procedural-only effects, overrides and inheritance

    [Fact]
    public void ApplyToAll_CoversEveryCompatibleEffect_AndReplacesOverrides()
    {
        Assert.Equal(ExpectedFrameEffects.Order(), FrameEffects.Order());
        var settings = TestHelpers.DefaultSettings(Registry);
        var fs = settings.Global.FrameSource;
        fs.Mode = FrameSourceMode.CustomImage;
        fs.SetOverride("time-skip", FrameSourceMode.Procedural);
        fs.SetOverride("edge-leakage", FrameSourceMode.LiveScreen);
        Assert.Equal(2, fs.ApplyGlobalToAll());
        var cfg = EngineConfig.Build(settings, Registry);
        Assert.All(FrameEffects, id => Assert.Equal(FrameSourceMode.CustomImage, cfg.Effects[id].FrameSource));
    }

    [Fact]
    public void ProceduralOnlyEffects_IgnoreTheFrameSource()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
        settings.Global.FrameSource.SetOverride("hud-corruption", FrameSourceMode.LiveScreen); // a stray entry is ignored
        var cfg = EngineConfig.Build(settings, Registry);
        var others = Registry.All.Where(d => !d.Metadata.UsesFrameSource).Select(d => d.Metadata.Id).ToList();
        Assert.True(others.Count > 20);
        Assert.All(others, id => Assert.Equal(FrameSourceMode.Procedural, cfg.Effects[id].FrameSource));
        Assert.All(others, id => Assert.False(FrameSourceParameter.Supports(Registry.Find(id)!.Metadata)));
    }

    [Fact]
    public void ExplicitOverride_WinsOverTheGlobalSource()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.Mode = FrameSourceMode.LiveScreen;
        settings.Global.FrameSource.SetOverride(FrameMultiplicationEffect.Id, FrameSourceMode.CustomImage);
        var cfg = EngineConfig.Build(settings, Registry);
        Assert.Equal(FrameSourceMode.CustomImage, cfg.Effects[FrameMultiplicationEffect.Id].FrameSource);
        Assert.Equal(FrameSourceMode.LiveScreen, cfg.Effects["time-skip"].FrameSource);
        Assert.All(Render(settings, FrameMultiplicationEffect.Id), q => Assert.Equal(FrameSourceParameter.PictureFlag, q.Params.W));
        Assert.True(settings.Global.FrameSource.Needs(FrameSourceMode.CustomImage)); // the runtime keeps both sources
        Assert.True(settings.Global.FrameSource.Needs(FrameSourceMode.LiveScreen));
    }

    [Fact]
    public void EffectsWithoutOverride_FollowGlobalChanges()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        foreach (var mode in Enum.GetValues<FrameSourceMode>())
        {
            settings.Global.FrameSource.Mode = mode;
            var cfg = EngineConfig.Build(settings, Registry);
            Assert.All(FrameEffects, id => Assert.Equal(mode, cfg.Effects[id].FrameSource));
        }
        settings.Global.FrameSource.SetOverride("time-skip", FrameSourceMode.Procedural);
        settings.Global.FrameSource.SetOverride("time-skip", null);  // "Use global source"
        Assert.Equal(settings.Global.FrameSource.Mode, EngineConfig.Build(settings, Registry).Effects["time-skip"].FrameSource);
    }

    [Fact]
    public void ProceduralOverride_DrawsNoSourceContent()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
        settings.Global.FrameSource.SetOverride("temporal-stutter", FrameSourceMode.Procedural);
        var copies = 0;
        for (var t = 0.2; t < 1.2; t += 0.1) copies += Render(settings, "temporal-stutter", t).Count(q => (int)q.Params2.X == (int)ShaderMode.FrameCopy);
        Assert.Equal(0, copies);
    }

    // ---- 9, 11: persistence and profile independence

    [Fact]
    public void GlobalSource_ImageAndOverrides_PersistThroughSaveAndLoad()
    {
        var settings = new AppSettings();
        var fs = settings.Global.FrameSource;
        fs.Mode = FrameSourceMode.CustomImage;
        fs.ImagePath = @"D:\Art\glitch.webp";
        fs.ImageScale = 1.25;
        fs.SetOverride("phantom-focus", FrameSourceMode.Procedural);
        fs.SetOverride("time-skip", FrameSourceMode.LiveScreen);
        var json = SettingsStore.Serialize(settings);
        Assert.Contains("\"overrides\"", json);
        var loaded = SettingsStore.Deserialize(json).Global.FrameSource;
        Assert.Equal(FrameSourceMode.CustomImage, loaded.Mode);
        Assert.Equal(@"D:\Art\glitch.webp", loaded.ImagePath);
        Assert.Equal(1.25, loaded.ImageScale, 6);
        Assert.Equal(FrameSourceMode.Procedural, loaded.Overrides["phantom-focus"]);
        Assert.Equal(FrameSourceMode.LiveScreen, loaded.Overrides["time-skip"]);
    }

    [Fact]
    public void Sanitize_DropsInvalidOverrides()
    {
        var fs = new FrameSourceSettings();
        fs.Overrides["time-skip"] = (FrameSourceMode)99;
        fs.Overrides[" "] = FrameSourceMode.Procedural;
        fs.Overrides["edge-leakage"] = FrameSourceMode.CustomImage;
        fs.Sanitize();
        Assert.Equal(["edge-leakage"], fs.Overrides.Keys);
    }

    [Fact]
    public void Clone_CopiesOverridesIndependently()
    {
        var fs = new FrameSourceSettings();
        fs.SetOverride("time-skip", FrameSourceMode.Procedural);
        var c = fs.Clone();
        c.SetOverride("time-skip", null);
        Assert.True(fs.Overrides.ContainsKey("time-skip"));
    }

    [Fact]
    public void EveryProfileSwitch_KeepsTheGlobalFrameSource()
    {
        var settings = new AppSettings();
        var fs = settings.Global.FrameSource;
        fs.Mode = FrameSourceMode.CustomImage;
        fs.ImagePath = @"C:\Pictures\mine.png";
        fs.Fit = ImageFit.Fit;
        fs.SetOverride("time-skip", FrameSourceMode.Procedural);
        var profiles = BuiltInPresets.Create(Registry).Concat(CreativeProfiles.Create(Registry)).ToList();
        Assert.Contains(profiles, p => p.Name == CreativeProfiles.FullSpectrum);
        foreach (var p in profiles)
        {
            settings.ApplyVisualProfile(p.Name, p.Experience);
            Assert.Equal(FrameSourceMode.CustomImage, settings.Global.FrameSource.Mode);
            Assert.Equal(@"C:\Pictures\mine.png", settings.Global.FrameSource.ImagePath);
            Assert.Equal(ImageFit.Fit, settings.Global.FrameSource.Fit);
            Assert.Equal(FrameSourceMode.Procedural, settings.Global.FrameSource.Overrides["time-skip"]);
        }
    }

    private static QuadInstance[] Render(AppSettings settings, string id, double seconds = 0.5)
    {
        var engine = TestHelpers.Engine(Registry, settings);
        engine.Enqueue(new(EngineCommandKind.Preview, id, TestHelpers.Primary.DeviceName));
        var batch = new QuadBatch();
        for (var t = 0.0; t < seconds; t += 1 / 60.0) engine.Update(1 / 60.0, TestHelpers.TwoDisplays);
        engine.Render(TestHelpers.Primary, batch);
        return batch.AsSpan().ToArray();
    }
}
