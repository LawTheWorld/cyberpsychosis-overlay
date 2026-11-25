using System.Numerics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;
using Xunit;

namespace Cyberpsychosis.Tests;

/// <summary>Frame source: settings, persistence, the shared mapping math, placement and per-effect wiring.</summary>
public class FrameSourceTests
{
    private static readonly EffectRegistry Registry = EffectRegistry.CreateDefault();

    // ---- Settings and persistence

    [Fact]
    public void NewUsers_PreferLiveScreen_WithoutCaptureConsent()
    {
        var s = new AppSettings().Global.FrameSource;
        Assert.Equal(FrameSourceMode.LiveScreen, s.Mode);
        Assert.False(s.LiveConsent);
        Assert.False(s.WantsLiveCapture);
        Assert.Empty(s.Overrides);
        Assert.Equal("", s.ImagePath);
        Assert.Equal(ImageFit.Fill, s.Fit);
    }

    [Fact]
    public void Sanitize_ClampsEveryValue()
    {
        var s = new FrameSourceSettings
        {
            Mode = (FrameSourceMode)42, CropX = 2, CropY = double.NaN, CropWidth = 9, CropHeight = -1, ImageScale = 99, ImageOpacity = 0,
            CaptureFps = 1000, HistoryFrames = 99, Fit = (ImageFit)7, Background = (ImageBackground)9,
        }.Sanitize();
        Assert.Equal(FrameSourceMode.Procedural, s.Mode);
        Assert.InRange(s.CropX, 0, 0.95);
        Assert.Equal(0, s.CropY);
        Assert.InRange(s.CropX + s.CropWidth, 0, 1.0000001);
        Assert.InRange(s.CropHeight, 0.05, 1);
        Assert.Equal(4, s.ImageScale);
        Assert.Equal(0.1, s.ImageOpacity);
        Assert.Equal(60, s.CaptureFps);
        Assert.Equal(FrameSourceSettings.MaxHistoryFrames, s.HistoryFrames);
        Assert.Equal(ImageFit.Fill, s.Fit);
        Assert.Equal(ImageBackground.Transparent, s.Background);
    }

    [Fact]
    public void SourceSelection_PersistsThroughSaveAndLoad()
    {
        var settings = new AppSettings();
        var fs = settings.Global.FrameSource;
        fs.Mode = FrameSourceMode.CustomImage;
        fs.ImagePath = @"C:\Pictures\skyline.png";
        fs.Fit = ImageFit.Fit;
        fs.CropX = 0.25;
        fs.LiveConsent = true;
        var json = SettingsStore.Serialize(settings);
        Assert.Contains("\"frameSource\"", json);   // camelCase, global section
        var loaded = SettingsStore.Deserialize(json).Global.FrameSource;
        Assert.Equal(FrameSourceMode.CustomImage, loaded.Mode);
        Assert.Equal(@"C:\Pictures\skyline.png", loaded.ImagePath);
        Assert.Equal(ImageFit.Fit, loaded.Fit);
        Assert.Equal(0.25, loaded.CropX, 6);
        Assert.True(loaded.LiveConsent);
    }

    [Fact]
    public void OlderSettingsWithoutAFrameSource_PreferLiveScreen_ButCaptureNothing()
    {
        var loaded = SettingsStore.Deserialize("""{"schemaVersion":4,"global":{"general":{"advancedMode":true}}}""");
        Assert.Equal(FrameSourceMode.LiveScreen, loaded.Global.FrameSource.Mode);
        Assert.False(loaded.Global.FrameSource.LiveConsent);
        Assert.False(loaded.Global.FrameSource.WantsLiveCapture);
    }

    [Fact]
    public void ProfileSwitch_NeverTouchesFrameSourceOrAudio()
    {
        var settings = new AppSettings();
        settings.Global.FrameSource.Mode = FrameSourceMode.LiveScreen;
        settings.Global.FrameSource.LiveConsent = true;
        settings.Audio.MasterVolume = 0.33;
        settings.ApplyVisualProfile("HIGH", Effects.Presets.BuiltInPresets.Create(Registry)[2].Experience);
        Assert.Equal(FrameSourceMode.LiveScreen, settings.Global.FrameSource.Mode);
        Assert.True(settings.Global.FrameSource.LiveConsent);
        Assert.Equal(0.33, settings.Audio.MasterVolume, 6);
    }

    // ---- Mapping math (the shader mirrors these formulas)

    private static readonly Vector4 Full = new(0, 0, 1, 1);

    [Fact]
    public void Stretch_MapsCopyCornersToPictureCorners()
    {
        var a = FrameSourceMath.PictureUv(Vector2.Zero, 2, 1, ImageFit.Stretch, Full, 1, out var inA);
        var b = FrameSourceMath.PictureUv(Vector2.One, 2, 1, ImageFit.Stretch, Full, 1, out var inB);
        Assert.Equal(Vector2.Zero, a);
        Assert.Equal(Vector2.One, b);
        Assert.True(inA && inB);
    }

    [Fact]
    public void Fit_LettersboxesAWiderCopy_AndKeepsTheWholePicture()
    {
        // Square picture in a 2:1 copy: Fit leaves empty side bands, the centre is the picture centre.
        FrameSourceMath.PictureUv(new(0.1f, 0.5f), 2, 1, ImageFit.Fit, Full, 1, out var edge);
        var centre = FrameSourceMath.PictureUv(new(0.5f, 0.5f), 2, 1, ImageFit.Fit, Full, 1, out var mid);
        Assert.False(edge);
        Assert.True(mid);
        Assert.Equal(new Vector2(0.5f, 0.5f), centre);
        FrameSourceMath.PictureUv(new(0.5f, 0.0f), 2, 1, ImageFit.Fit, Full, 1, out var top);
        Assert.True(top); // full height is shown
    }

    [Fact]
    public void Fill_CropsAWiderCopy_WithoutEmptyBands()
    {
        for (var x = 0f; x <= 1f; x += 0.25f)
        for (var y = 0f; y <= 1f; y += 0.25f)
        {
            FrameSourceMath.PictureUv(new(x, y), 2, 1, ImageFit.Fill, Full, 1, out var inside);
            Assert.True(inside);
        }
        var top = FrameSourceMath.PictureUv(new(0.5f, 0f), 2, 1, ImageFit.Fill, Full, 1, out _);
        Assert.True(top.Y > 0.2f); // top and bottom of the square picture are cropped away
    }

    [Fact]
    public void Crop_AndScale_SelectThePartOfThePicture()
    {
        var crop = new Vector4(0.5f, 0.5f, 0.5f, 0.5f); // bottom-right quarter
        var corner = FrameSourceMath.PictureUv(Vector2.Zero, 1, 1, ImageFit.Stretch, crop, 1, out _);
        Assert.Equal(new Vector2(0.5f, 0.5f), corner);
        var zoomed = FrameSourceMath.PictureUv(Vector2.Zero, 1, 1, ImageFit.Stretch, Full, 2, out var inside);
        Assert.Equal(new Vector2(0.25f, 0.25f), zoomed); // 2× zoom shows the middle half
        Assert.True(inside);
        FrameSourceMath.PictureUv(Vector2.Zero, 1, 1, ImageFit.Stretch, Full, 0.5f, out var outside);
        Assert.False(outside); // zoomed out: the corner is outside the picture (transparent or black band)
    }

    [Fact]
    public void ScreenUv_SamplesTheDisplayUnderTheSourceRect_AndClamps()
    {
        var display = new Vector2(1920, 0); // second display, to the right
        var size = new Vector2(1920, 1080);
        var source = new Vector4(1920 + 960, 540, 192, 108);
        Assert.Equal(new Vector2(0.5f, 0.5f), FrameSourceMath.ScreenUv(Vector2.Zero, source, display, size));
        var far = FrameSourceMath.ScreenUv(new(50, 50), source, display, size);
        Assert.Equal(Vector2.One, far);
    }

    [Theory]
    [InlineData(0, 2, 3, 33, 2)]
    [InlineData(33, 2, 3, 33, 1)]
    [InlineData(66, 2, 3, 33, 0)]
    [InlineData(500, 2, 3, 33, 0)]   // clamped to the oldest valid slice
    [InlineData(66, 0, 3, 33, 1)]    // ring wrap-around
    [InlineData(80, 0, 1, 33, 0)]    // one slice: always the newest
    public void HistorySlot_PicksOlderFramesForLaggedCopies(float lag, int head, int count, float interval, int expected)
        => Assert.Equal(expected, FrameSourceMath.HistorySlot(lag, head, count, interval));

    // ---- Frame Multiplication placement

    private static readonly RectF Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void Diagonal_IsTheDefault_AndStepsDownAndRight()
    {
        var meta = Registry.Find(FrameMultiplicationEffect.Id)!.Metadata;
        Assert.Equal(2, meta.Find("direction")!.Default); // "Diagonal"
        Span<Vector4> rects = stackalloc Vector4[5];
        var n = FrameMultiplicationEffect.Layout(rects, Screen, 2, 0.19f, 5, 0.26f, 1, 1, 0);
        Assert.Equal(5, n);
        for (var i = 1; i < n; i++)
        {
            Assert.True(rects[i].X > rects[i - 1].X, "each copy is further right");
            Assert.True(rects[i].Y > rects[i - 1].Y, "each copy is further down");
            Assert.True(rects[i].X - rects[i - 1].X < rects[i].Z, "copies overlap at the default spacing");
        }
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(3, -1, 0)]
    [InlineData(4, 0, -1)]
    public void Horizontal_AndVertical_Modes(int direction, int dx, int dy)
    {
        Span<Vector4> rects = stackalloc Vector4[3];
        FrameMultiplicationEffect.Layout(rects, Screen, direction, 0.19f, 3, 0.5f, 1, 1, 0);
        Assert.Equal(dx, Math.Sign(MathF.Round(rects[1].X - rects[0].X)));
        Assert.Equal(dy, Math.Sign(MathF.Round(rects[1].Y - rects[0].Y)));
    }

    [Fact]
    public void CopyCount_IsBounded_AndCollapseStacksCopiesOnTheSource()
    {
        Span<Vector4> rects = stackalloc Vector4[64];
        Assert.Equal(18, FrameMultiplicationEffect.Layout(rects, Screen, 2, 0.19f, 500, 0.26f, 1, 1, 0));
        Assert.Equal(1, FrameMultiplicationEffect.Layout(rects, Screen, 2, 0.19f, 0, 0.26f, 1, 1, 0));
        FrameMultiplicationEffect.Layout(rects, Screen, 2, 0.19f, 4, 0.26f, 1, 0, 0);
        Assert.Equal(rects[0].X, rects[3].X); // fully collapsed: every copy back on the source
    }

    [Fact]
    public void RandomDirection_IsSeededAndVariesPerCopy()
    {
        var a = FrameMultiplicationEffect.DirectionVector(5, 3, 1);
        var b = FrameMultiplicationEffect.DirectionVector(5, 3, 2);
        Assert.Equal(a, FrameMultiplicationEffect.DirectionVector(5, 3, 1));
        Assert.NotEqual(a, b);
        Assert.InRange(a.Length(), 0.99f, 1.01f);
    }

    // ---- Effects and engine wiring

    [Fact]
    public void FrameEffects_ExposeTheSourceChoice_HudEffectsDoNot()
    {
        string[] frame = ["frame-multiplication", "recursive-window-echo", "vertical-slice-conveyor", "signal-inversion", "edge-leakage",
                          "tearing-rift", "time-skip", "phantom-focus", "temporal-stutter", "frame-dislocation"];
        string[] own = ["retinal-scan-failure", "data-rain-burst", "neural-pulse-rupture", "ghost-cascade", "hud-corruption", "rgb-desync"];
        Assert.All(frame, id => Assert.True(FrameSourceParameter.Supports(Registry.Find(id)!.Metadata), id));
        Assert.All(own, id => Assert.False(FrameSourceParameter.Supports(Registry.Find(id)!.Metadata), id));
    }

    [Fact]
    public void EngineConfig_ResolvesTheGlobalSourceForFrameEffectsOnly()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
        var cfg = EngineConfig.Build(settings, Registry);
        Assert.Equal(FrameSourceMode.CustomImage, cfg.Effects[FrameMultiplicationEffect.Id].FrameSource);
        Assert.Equal(FrameSourceMode.Procedural, cfg.Effects["hud-corruption"].FrameSource);
    }

    private static QuadInstance[] RenderPreview(AppSettings settings, string id, double seconds)
    {
        var engine = TestHelpers.Engine(Registry, settings);
        engine.Enqueue(new(EngineCommandKind.Preview, id, TestHelpers.Primary.DeviceName));
        var batch = new QuadBatch();
        for (var t = 0.0; t < seconds; t += 1 / 60.0) engine.Update(1 / 60.0, TestHelpers.TwoDisplays);
        engine.Render(TestHelpers.Primary, batch);
        return batch.AsSpan().ToArray();
    }

    [Fact]
    public void FrameMultiplication_CopiesShareOneSourceRect_AndLagIncreases()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        var values = settings.Experience.Effects[FrameMultiplicationEffect.Id].Values;
        values["copies"] = 6;
        values["delay"] = 20;
        var quads = RenderPreview(settings, FrameMultiplicationEffect.Id, 0.6);
        Assert.True(quads.Length >= 2);
        Assert.All(quads, q => Assert.Equal(quads[0].Color2, q.Color2));
        Assert.Equal(quads[0].Rect, quads[0].Color2);           // copy 0 sits exactly on its source
        Assert.All(quads, q => Assert.Equal(FrameSourceParameter.LiveFlag, q.Params.W)); // the global source (Live Screen by default)
        for (var i = 1; i < quads.Length; i++) Assert.True(quads[i].Params.Z > quads[i - 1].Params.Z);
    }

    [Fact]
    public void PerEffectProcedural_FlagsTheQuads()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        settings.Global.FrameSource.SetOverride(FrameMultiplicationEffect.Id, FrameSourceMode.Procedural);
        var quads = RenderPreview(settings, FrameMultiplicationEffect.Id, 0.4);
        Assert.All(quads, q => Assert.Equal(FrameSourceParameter.ProceduralFlag, q.Params.W));
    }

    [Fact]
    public void RegionFrameEffects_SampleTheScreenUnderThemselves()
    {
        var settings = TestHelpers.DefaultSettings(Registry);
        var quads = RenderPreview(settings, "time-skip", 0.5);
        Assert.NotEmpty(quads);
        Assert.All(quads, q => Assert.Equal(q.Rect, q.Color2));
    }

    [Fact]
    public void TemporalStutter_AddsSourceCopiesOnlyWithANonProceduralSource()
    {
        int FrameCopies(AppSettings s)
        {
            var total = 0;
            for (var t = 0.2; t < 1.2; t += 0.1) total += RenderPreview(s, "temporal-stutter", t).Count(q => (int)q.Params2.X == (int)ShaderMode.FrameCopy);
            return total;
        }
        var procedural = TestHelpers.DefaultSettings(Registry);
        procedural.Global.FrameSource.Mode = FrameSourceMode.Procedural;
        Assert.Equal(0, FrameCopies(procedural));
        var image = TestHelpers.DefaultSettings(Registry);
        image.Global.FrameSource.Mode = FrameSourceMode.CustomImage;
        Assert.True(FrameCopies(image) > 0);
    }
}
