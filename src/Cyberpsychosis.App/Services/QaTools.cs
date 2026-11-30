using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cyberpsychosis.App.ViewModels;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// Developer QA helpers, only active with explicit command-line flags:
///   --render-pages &lt;dir&gt;   render every page of the real UI to PNG from an off-screen window
///   --selftest &lt;file&gt;      drive the real view-models and check that the engine receives every change
/// Neither starts the overlay.
/// </summary>
public static class QaTools
{
    public static async Task RenderPagesAsync(MainWindow window, MainViewModel vm, string dir, bool expandFirstCard)
    {
        Directory.CreateDirectory(dir);
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -30000;
        window.Top = -30000;
        window.Width = 1360;
        window.Height = 900;
        window.Show();
        // Both modes: Simple Mode pages are saved as "simple-NN-key.png", Advanced as "NN-key.png". The user's
        // mode preference is restored afterwards.
        var savedMode = vm.AdvancedMode;
        foreach (var advanced in new[] { false, true })
        {
        vm.AdvancedMode = advanced;
        var prefix = advanced ? "" : "simple-";
        foreach (var nav in vm.Nav.ToList())
        {
            vm.SelectedNav = nav;
            if (nav.Page is EffectsViewModel e && expandFirstCard && e.Cards.Count > 0) e.Cards[0].IsExpanded = true;
            if (nav.Page is EffectsViewModel fx) fx.Selected = fx.Cards.First(c => c.Id == "frame-multiplication"); // shows the Frame source panel
            // Show the episode editor with content — only in an isolated QA home, never in the user's real settings.
            if (nav.Page is EpisodeEditorViewModel ep && !ep.HasEpisode && Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME") is { Length: > 0 })
                ep.NewCommand.Execute(null);
            await Idle(window, 600);
            var content = (FrameworkElement)window.Content;
            Save(content, Path.Combine(dir, $"{prefix}{vm.Nav.ToList().IndexOf(nav):00}-{nav.Key}.png"));
            // Also capture the full scrollable height of the page.
            if (window.FindName("PageScroller") is System.Windows.Controls.ScrollViewer sv && sv.Content is FrameworkElement page)
            {
                page.Measure(new Size(sv.ViewportWidth, double.PositiveInfinity));
                page.Arrange(new Rect(page.DesiredSize));
                var bg = new System.Windows.Controls.Border { Background = (Brush)Application.Current.Resources["B.Bg"], Child = null };
                SaveWithBackground(page, Path.Combine(dir, $"{prefix}{vm.Nav.ToList().IndexOf(nav):00}-{nav.Key}-full.png"));
                sv.InvalidateMeasure();
            }
        }
        }
        // Every Audio studio section (Advanced Mode), full height.
        vm.AdvancedMode = true;
        vm.NavigateCommand.Execute("audio");
        var audioVm = (AudioViewModel)vm.CurrentPage;
        foreach (var section in new[] { AudioViewModel.OverviewKey, AudioViewModel.MusicKey, AudioViewModel.AmbienceKey, AudioViewModel.ReactiveKey, AudioViewModel.AdvancedKey })
        {
            audioVm.Section = section;
            await Idle(window, 300);
            if (window.FindName("PageScroller") is System.Windows.Controls.ScrollViewer asv && asv.Content is FrameworkElement apage)
            {
                apage.Measure(new Size(asv.ViewportWidth, double.PositiveInfinity));
                apage.Arrange(new Rect(apage.DesiredSize));
                SaveWithBackground(apage, Path.Combine(dir, $"audio-{section}-full.png"));
                asv.InvalidateMeasure();
            }
        }
        audioVm.Section = AudioViewModel.OverviewKey;
        // Exercise constrained logical widths without changing the desktop's DPI.
        vm.AdvancedMode = false;
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        var root = (FrameworkElement)window.Content;
        foreach (var key in new[] { "audio", "dashboard", "display" })
        {
            vm.NavigateCommand.Execute(key);
            foreach (var percent in new[] { 100, 125, 150 })
            {
                root.LayoutTransform = new ScaleTransform(percent / 100.0, percent / 100.0);
                await Idle(window, 150);
                Save(root, Path.Combine(dir, $"compact-{key}-{percent}.png"));
            }
            root.LayoutTransform = Transform.Identity;
        }
        vm.NavigateCommand.Execute("audio");
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME")))
            await CheckProfileScrolling(window, vm, dir);
        root.LayoutTransform = Transform.Identity;
        vm.AdvancedMode = savedMode;
    }

    private static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (Descendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static async Task CheckProfileScrolling(MainWindow window, MainViewModel vm, string dir)
    {
        using var report = File.CreateText(Path.Combine(dir, "profiles-scroll.txt"));
        vm.NavigateCommand.Execute("profiles");
        var profiles = (ProfilesViewModel)vm.CurrentPage;
        var root = (FrameworkElement)window.Content;
        var added = new List<ProfileItem>();
        for (var i = 0; i < 48; i++)
        {
            var p = new Core.Profiles.Profile { Name = $"Scroll QA {i:00} — custom profile with a long descriptive name", Experience = new() };
            var row = new ProfileItem(p, false, false);
            profiles.Items.Add(row);
            added.Add(row);
        }
        var outer = (System.Windows.Controls.ScrollViewer)window.FindName("PageScroller");
        foreach (var width in new[] { 1360, 1080 })
        foreach (var percent in new[] { 100, 125, 150 })
        {
            window.Width = width;
            window.Height = width == 1360 ? 900 : window.MinHeight;
            root.LayoutTransform = new ScaleTransform(percent / 100.0, percent / 100.0);
            await Idle(window, 80);
            var list = Descendant<System.Windows.Controls.ListBox>(outer)!;
            var scroll = Descendant<System.Windows.Controls.ScrollViewer>(list)!;
            scroll.ScrollToTop();
            window.UpdateLayout();
            var card = Descendant<System.Windows.Controls.ListBoxItem>(list)!;
            var selection = list.SelectedItem;
            static void Wheel(UIElement source, int delta) =>
                source.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                    Environment.TickCount, delta) { RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent });
            Wheel(card, -120);
            window.UpdateLayout();
            var down = scroll.VerticalOffset;
            var selectionKept = ReferenceEquals(list.SelectedItem, selection);
            Wheel(scroll, 120);
            window.UpdateLayout();
            var up = scroll.VerticalOffset < down;
            list.SelectedItem = added[^1];
            list.ScrollIntoView(added[^1]);
            await Idle(window, 50);
            var afterSelection = scroll.VerticalOffset;
            Wheel(scroll, 120);
            window.UpdateLayout();
            var pass = scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible && down > 0 && up && selectionKept
                && afterSelection > 0 && scroll.VerticalOffset < afterSelection && outer.ScrollableHeight == 0;
            report.WriteLine($"{(pass ? "PASS" : "FAIL")} {width} at {percent}%: card {down:0}, selected {afterSelection:0}, extent {scroll.ScrollableHeight:0}");
            Save(root, Path.Combine(dir, $"profiles-{width}-{percent}.png"));
        }
        foreach (var row in added) profiles.Items.Remove(row);
        await Idle(window, 50);
    }

    /// <summary>Writes a small PNG (BGRA, straight alpha) for the frame-source checks. Test data only, in the QA folder.</summary>
    private static string WriteTestPng(string dir, string name, int width, int height, Func<int, int, (byte B, byte G, byte R, byte A)> pixel)
    {
        Directory.CreateDirectory(dir);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (b, g, r, a) = pixel(x, y);
                var i = (y * width + x) * 4;
                pixels[i] = b; pixels[i + 1] = g; pixels[i + 2] = r; pixels[i + 3] = a;
            }
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var path = Path.Combine(dir, name);
        using var fs = File.Create(path);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(fs);
        return path;
    }

    private static void CheckFrameSource(ApplicationHost host, MainViewModel vm, Action<string, bool> Check)
    {
        var qa = Path.Combine(Core.Settings.AppPaths.Root, "qa-frame-source");
        var imagesBefore = Directory.Exists(Core.Settings.AppPaths.Root)
            ? Directory.EnumerateFiles(Core.Settings.AppPaths.Root, "*.*", SearchOption.TopDirectoryOnly).Count(f => f.EndsWith(".png") || f.EndsWith(".jpg") || f.EndsWith(".bmp"))
            : 0;

        // Decoding: transparency kept, straight alpha, failures reported in plain language, size bounded.
        var alphaPng = WriteTestPng(qa, "alpha.png", 4, 2, (x, _) => x < 2 ? ((byte)0, (byte)0, (byte)255, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)0));
        var (pic, problem) = FrameSourceService.Decode(alphaPng);
        Check("frame source: PNG decodes with its transparency", pic is { Width: 4, Height: 2 } && problem is null && pic.Bgra[3] == 255 && pic.Bgra[2] == 255 && pic.Bgra[11] == 0);
        var (missing, missingProblem) = FrameSourceService.Decode(Path.Combine(qa, "moved-or-deleted.png"));
        Check("frame source: a missing image is reported, not replaced silently", missing is null && missingProblem?.Contains("not found") == true);
        var corrupt = Path.Combine(qa, "damaged.png");
        File.WriteAllBytes(corrupt, [1, 2, 3, 4, 5, 6, 7, 8]);
        var (bad, badProblem) = FrameSourceService.Decode(corrupt);
        Check("frame source: a damaged image is reported", bad is null && badProblem?.Contains("Could not read") == true);
        var wide = WriteTestPng(qa, "wide.png", 5000, 2, (_, _) => (10, 20, 30, 255));
        var (big, _) = FrameSourceService.Decode(wide);
        Check("frame source: oversized images are bounded for GPU memory", big is not null && big.Width <= Core.Model.FrameSourceSettings.MaxImageDimension);
        var originalBytes = File.ReadAllBytes(alphaPng);

        // The source is global: switching it never touches audio or the visual profile.
        var fs = host.Settings.Global.FrameSource;
        var savedSource = fs.Clone();
        var audioBefore = Core.Settings.SettingsStore.Serialize(new Core.Model.AppSettings { Audio = host.Settings.Audio });
        var modifiedBefore = host.Settings.ProfileModified;
        var effects = vm.Effects;
        var panel = effects.FrameSource;
        fs.ImagePath = alphaPng;                  // set first so selecting Custom image opens no file dialog
        panel.IsImage = true;
        panel.ImageOpacity = 80;
        panel.IsProcedural = true;
        Check("frame source: switching source keeps every audio setting and the profile",
            Core.Settings.SettingsStore.Serialize(new Core.Model.AppSettings { Audio = host.Settings.Audio }) == audioBefore && host.Settings.ProfileModified == modifiedBefore);
        var fmCard = effects.Cards.First(c => c.Id == "frame-multiplication");
        var hudCard = effects.Cards.First(c => c.Id == "hud-corruption");
        Check("frame source: one global panel; only frame effects show a source line",
            fmCard.SupportsFrameSource && !hudCard.SupportsFrameSource && hudCard.SourceSummary.Length == 0
            && effects.Cards.Count(c => c.SupportsFrameSource) == panel.CompatibleCount && panel.CompatibleCount == 10);

        // Global inheritance and explicit per-effect overrides (Advanced Mode), stored globally, never in the profile.
        fs.ApplyGlobalToAll();
        panel.IsProcedural = true;
        Check("frame source: effects inherit the global source by default",
            fmCard.SelectedSource.Value is null && !fmCard.HasSourceOverride && fmCard.SourceSummary.StartsWith("Uses the global source: Procedural"));
        var modifiedBeforeOverride = host.Settings.ProfileModified;
        fmCard.SelectedSource = EffectCardViewModel.SourceChoices.First(c => c.Value == Core.Model.FrameSourceMode.CustomImage);
        Check("frame source: an explicit override applies to that effect only",
            fmCard.HasSourceOverride && fs.Effective("frame-multiplication") == Core.Model.FrameSourceMode.CustomImage
            && fs.Effective("time-skip") == Core.Model.FrameSourceMode.Procedural && panel.HasOverrides
            && Effects.Engine.EngineConfig.Build(host.Settings, host.Registry).Effects["frame-multiplication"].FrameSource == Core.Model.FrameSourceMode.CustomImage
            && host.Settings.ProfileModified == modifiedBeforeOverride);
        fmCard.UseGlobalSourceCommand.Execute(null);
        Check("frame source: Use global removes the override", !fmCard.HasSourceOverride && !panel.HasOverrides);
        panel.ApplyToAllCommand.Execute(null);   // no overrides: applies without asking
        Check("frame source: Apply to All reports every frame effect", panel.ActionText.Contains("10 frame effects")
            && effects.Cards.Where(c => c.SupportsFrameSource).All(c => !c.HasSourceOverride));

        // Live capture never starts without consent; the status says so and offers the permission and other sources.
        fs.Mode = Core.Model.FrameSourceMode.LiveScreen;
        fs.LiveConsent = false;
        host.OnGlobalChanged();
        panel.Refresh();
        Check("frame source: live screen waits for explicit permission",
            panel.StatusText.Contains("permission") && panel.StatusIsWarning && panel.NeedsLivePermission && !fs.WantsLiveCapture
            && fmCard.SourceIsWarning && fmCard.SourceSummary.Contains("permission"));
        Check("frame source: automated runs never show the consent dialog", !host.FrameSources.PromptForConsent);
        fs.Mode = savedSource.Mode; fs.LiveConsent = savedSource.LiveConsent; fs.ImagePath = savedSource.ImagePath; fs.ImageOpacity = savedSource.ImageOpacity;
        fs.Overrides = new(savedSource.Overrides, StringComparer.Ordinal);
        host.OnGlobalChanged();
        panel.NotifyOverridesChanged();

        // Overlay exclusion: on a window that is never shown (nothing is drawn on the desktop).
        try
        {
            var primary = Platform.Windows.Monitors.Enumerate().First(m => m.IsPrimary);
            using var probe = new Platform.Windows.OverlayWindow(primary);
            var excluded = probe.ExcludeFromCapture();
            probe.IncludeInCapture();
            Check("frame source: overlay windows can be excluded from capture (no self-capture)", excluded || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041));
        }
        catch (Exception ex) { Check("frame source: overlay exclusion probe ran — " + ex.Message, false); }

        // GPU path, offscreen: Frame Multiplication copies must show the custom image (red), procedural must not.
        try
        {
            var redPng = WriteTestPng(qa, "red.png", 16, 16, (_, _) => (0, 0, 255, 255));
            var (red, _) = FrameSourceService.Decode(redPng);
            using var gd = Rendering.GraphicsDevice.Create();
            using var target = new Rendering.OffscreenTarget(gd, 480, 270);
            using var texture = new Rendering.PictureTexture(gd, red!);
            var surface = new Core.Rendering.DisplaySurface(0, "QA", new Core.Rendering.RectF(0, 0, 1920, 1080), true, 1f);
            var settings = new Core.Model.AppSettings { Experience = Effects.Presets.CreativeProfiles.FreshInstall(host.Registry) };
            settings.Experience.Effects["frame-multiplication"].Values["copies"] = 6;
            settings.Global.FrameSource.Mode = Core.Model.FrameSourceMode.CustomImage;
            var engine = new Effects.Engine.EffectEngine(host.Registry, Effects.Engine.EngineConfig.Build(settings, host.Registry));
            engine.Enqueue(new Effects.Engine.EngineCommand(Effects.Engine.EngineCommandKind.Preview, "frame-multiplication", "QA"));
            for (var i = 0; i < 40; i++) engine.Update(1 / 60.0, [surface]);
            var batch = new Core.Rendering.QuadBatch();
            engine.Render(surface, batch);
            var buf = new byte[480 * 270 * 4];
            int RedPixels(Rendering.FrameSourceConstants c, Vortice.Direct3D11.ID3D11ShaderResourceView? v, int quality)
            {
                target.RenderAndRead(batch.AsSpan(), System.Numerics.Vector2.Zero, new System.Numerics.Vector2(1920, 1080), 1, buf,
                    Core.Rendering.RenderQuality.FromSlider(quality), 1, c, null, v);
                var n = 0;
                for (var i = 0; i < buf.Length; i += 4) if (buf[i + 2] > 120 && buf[i + 1] < 40 && buf[i] < 40 && buf[i + 3] > 120) n++;
                return n;
            }
            var picture = Rendering.FrameSourceConstants.From(new Core.Model.FrameSourceSettings()) with { PictureReady = true, PictureAspect = 1 };
            var withImage = RedPixels(picture, texture.View, 70);
            var lowQuality = RedPixels(picture, texture.View, 10);
            var procedural = RedPixels(Rendering.FrameSourceConstants.Procedural, null, 70);
            Check($"frame source: GPU frame copies show the custom image ({withImage} image pixels, procedural {procedural})", withImage > 2000 && procedural < withImage / 10);
            Check("frame source: the image still renders at low visual quality", lowQuality > 1000);
        }
        catch (Exception ex) { Check("frame source: offscreen GPU check ran — " + ex.Message, false); }

        Check("frame source: the test image file was never modified", File.ReadAllBytes(alphaPng).AsSpan().SequenceEqual(originalBytes));
        var imagesAfter = Directory.EnumerateFiles(Core.Settings.AppPaths.Root, "*.*", SearchOption.TopDirectoryOnly).Count(f => f.EndsWith(".png") || f.EndsWith(".jpg") || f.EndsWith(".bmp"));
        Check("frame source: nothing captured or rendered is stored in the data folder", imagesAfter == imagesBefore);
        try { Directory.Delete(qa, true); } catch (IOException) { }
    }

    public static string RunSelfTest(ApplicationHost host, MainViewModel vm)
    {
        var results = new List<string>();
        var failures = 0;
        void Check(string name, bool ok) { results.Add($"{(ok ? "PASS" : "FAIL")}  {name}"); if (!ok) failures++; }
        void Pump() => host.Engine.Update(0.001, Array.Empty<Core.Rendering.DisplaySurface>());

        // ---- Simple / Advanced mode (UI visibility only)
        var savedAdvanced = vm.AdvancedMode;
        vm.AdvancedMode = false;
        Check("simple mode: every destination stays reachable", vm.Nav.Count == vm.AllNav.Count && vm.Sections.Count == 6);
        Check("simple mode: only Advanced-only tabs carry the ADV tag",
            vm.Nav.Where(n => n.ShowsAdvancedTag).Select(n => n.Key).OrderBy(k => k).SequenceEqual(vm.AllNav.Select(n => n.Key).Where(k => !MainViewModel.SimpleKeys.Contains(k)).OrderBy(k => k)));
        Check("simple mode: dashboard reports simple", vm.Dashboard.IsSimple && !vm.Dashboard.IsAdvanced);
        var strengthBefore = host.Settings.Experience.MasterIntensity;
        vm.AdvancedMode = true;
        Check("advanced mode: every page shows its own controls", vm.Nav.Count == vm.AllNav.Count && vm.Nav.All(n => !n.ShowsAdvancedTag));
        vm.AdvancedMode = false;
        Check("mode toggle keeps settings", host.Settings.Experience.MasterIntensity == strengthBefore && host.Settings.Global.General.AdvancedMode == false);
        vm.NavigateCommand.Execute("episodes");
        Check("simple mode: opening Episodes keeps Simple Mode and shows the Advanced placeholder",
            !vm.AdvancedMode && vm.SelectedNav.Key == "episodes" && vm.ActiveSection.Key == "timeline" && vm.CurrentPage is AdvancedPlaceholderViewModel);
        vm.Placeholder.EnableAdvancedCommand.Execute(null);
        Check("placeholder: Switch to Advanced shows the real page in place", vm.AdvancedMode && vm.SelectedNav.Key == "episodes" && vm.CurrentPage is EpisodeEditorViewModel
            && host.Settings.Experience.MasterIntensity == strengthBefore);
        vm.AdvancedMode = false;
        vm.NavigateIndexCommand.Execute("1");
        vm.NavigateIndexCommand.Execute("4");
        Check("navigation: returning to a section reopens its last tab", vm.SelectedNav.Key == "episodes");
        vm.AdvancedMode = true; // the rest of the self-test drives every page

        // ---- Session duration
        var dur = vm.Dashboard.Duration;
        var savedDuration = host.SessionDurationMinutes;
        dur.SelectedOption = dur.Options.First(o => o.Key == "30");
        Pump();
        Check("duration: 30 min preset reaches the engine", Math.Abs(host.Engine.Config.SessionLimitSeconds - 1800) < 1e-6);
        dur.SelectedOption = dur.Options.First(o => o.Key == SessionDurationViewModel.UnlimitedKey);
        Pump();
        Check("duration: unlimited = no auto-stop", host.Engine.Config.SessionLimitSeconds == 0 && dur.IsUnlimited);
        dur.SelectedOption = dur.Options.First(o => o.Key == SessionDurationViewModel.CustomKey);
        dur.CustomText = "1:45";
        dur.ApplyCustomCommand.Execute(null);
        Check("duration: custom 1:45 = 105 min", host.SessionDurationMinutes == 105 && dur.IsCustom && dur.CustomError == "");
        dur.CustomText = "0";
        dur.ApplyCustomCommand.Execute(null);
        Check("duration: invalid custom value rejected, previous kept", host.SessionDurationMinutes == 105 && dur.CustomError.Length > 0);
        host.SessionDurationMinutes = savedDuration;
        dur.OnSettingsReplaced();

        var effects = vm.Effects;
        Check("every registered effect has a card", effects.Cards.Count == host.Registry.All.Count);
        foreach (var card in effects.Cards)
        {
            Check($"{card.Id}: has strength control", card.BasicParameters.Any(p => p.Descriptor.Key == ParamKeys.Strength));
            Check($"{card.Id}: has frequency control", card.BasicParameters.Any(p => p.Descriptor.Key == ParamKeys.Frequency));
            foreach (var key in new[] { ParamKeys.Duration, ParamKeys.Cooldown, ParamKeys.Opacity, ParamKeys.Speed })
                Check($"{card.Id}: has {key} control", card.AdvancedParameters.Any(p => p.Descriptor.Key == key));
        }

        // Strength slider -> engine (live).
        var noise = effects.Cards.First(c => c.Id == DigitalNoiseEffect.Id);
        var strength = noise.BasicParameters.First(p => p.Descriptor.Key == ParamKeys.Strength);
        strength.DisplayValue = 70;
        vm.Dashboard.MasterIntensity = 50;
        Pump();
        var cfg = host.Engine.Config.Effects[DigitalNoiseEffect.Id];
        Check("strength 70% x master 50% = effective 35%", Math.Abs(cfg.EffectiveStrength - 0.35) < 1e-6);
        vm.Dashboard.MasterIntensity = 100;
        Pump();
        Check("master back to 100% restores 70%", Math.Abs(host.Engine.Config.Effects[DigitalNoiseEffect.Id].EffectiveStrength - 0.70) < 1e-6);

        noise.Enabled = false;
        Pump();
        Check("disable toggle overrides master (effective 0)", host.Engine.Config.Effects[DigitalNoiseEffect.Id].EffectiveStrength == 0);
        noise.Enabled = true;
        Pump();

        // Advanced controls -> engine.
        var opacity = noise.AdvancedParameters.First(p => p.Descriptor.Key == ParamKeys.Opacity);
        opacity.DisplayValue = 33;
        var duration = noise.AdvancedParameters.First(p => p.Descriptor.Key == ParamKeys.Duration);
        duration.DisplayValue = 2.5;
        var cooldown = noise.AdvancedParameters.First(p => p.Descriptor.Key == ParamKeys.Cooldown);
        cooldown.DisplayValue = 12;
        var speed = noise.AdvancedParameters.First(p => p.Descriptor.Key == ParamKeys.Speed);
        speed.DisplayValue = 150;
        var color = noise.AdvancedParameters.First(p => p.Descriptor.Key == ParamKeys.PrimaryColor);
        color.Hex = "#39FF88";
        Pump();
        cfg = host.Engine.Config.Effects[DigitalNoiseEffect.Id];
        Check("opacity control reaches engine", Math.Abs(cfg.Opacity - 0.33) < 1e-6);
        Check("duration control reaches engine", Math.Abs(cfg.Duration - 2.5) < 1e-6);
        Check("cooldown control reaches engine", Math.Abs(cfg.Cooldown - 12) < 1e-6);
        Check("speed control reaches engine", Math.Abs(cfg.Speed - 1.5) < 1e-6);
        Check("colour control reaches engine", Math.Abs(cfg.Primary.Y - 1f) < 0.01 && cfg.Primary.X < 0.3f);

        var pulse = effects.Cards.First(c => c.Id == NeuralPulseEffect.Id);
        var style = pulse.AdvancedParameters.First(p => p.Descriptor.Key == "style");
        style.SelectedIndex = 1;
        Pump();
        Check("choice control reaches engine", host.Engine.Config.Effects[NeuralPulseEffect.Id].Get("style") == 1);

        // Reset.
        noise.ResetCommand.Execute(null);
        Pump();
        Check("reset restores defaults", Math.Abs(host.Engine.Config.Effects[DigitalNoiseEffect.Id].Opacity - 0.8) < 1e-6);

        // Instability + safety + performance controls.
        var inst = (InstabilityViewModel)vm.Nav.First(n => n.Key == "instability").Page;
        inst.IsProgressive = true;
        inst.ProgressiveMax = 77;
        inst.MaxSimultaneous = 3;
        Pump();
        Check("instability mode reaches engine", host.Engine.Config.Instability.Mode == Core.Model.InstabilityMode.Progressive);
        Check("progressive max reaches engine", host.Engine.Config.Instability.ProgressiveMax == 77);
        Check("max simultaneous reaches engine", host.Engine.Config.MaxSimultaneous == 3);
        inst.IsManual = true;

        var settings = (SettingsViewModel)vm.Nav.First(n => n.Key == "settings").Page;
        settings.ReducedMotion = true;
        settings.MaxLargeAreaOpacity = 20;
        settings.AllowScreenWide = false;
        Pump();
        Check("reduced motion reaches engine", host.Engine.Config.ReducedMotion);
        Check("large-area cap reaches engine", Math.Abs(host.Engine.Config.MaxLargeAreaOpacity - 0.2) < 1e-6);
        Check("screen-wide switch reaches engine", !host.Engine.Config.AllowScreenWide);
        settings.ReducedMotion = false;
        settings.AllowScreenWide = true;
        settings.MaxLargeAreaOpacity = 30;

        // Search & category filter.
        var allCards = effects.View.Cast<object>().Count();
        effects.Search = "pulse";
        var hits = effects.View.Cast<object>().Count();
        Check("search filters cards", hits >= 1 && hits < allCards);
        effects.Search = "";
        effects.SelectedGroup = effects.Groups.First(g => g.Group == EffectGroup.TemporalDistortion);
        Check("group filter works", effects.View.Cast<EffectCardViewModel>().Any() && effects.View.Cast<EffectCardViewModel>().All(c => c.Group == EffectGroup.TemporalDistortion));
        effects.SelectedGroup = effects.Groups[0];
        Check("five display groups + all exposed, every effect listed once", effects.Groups.Count == 6 && effects.Groups.Skip(1).Sum(g => g.Count) == effects.Cards.Count);
        var favCard = effects.Cards.First(c => c.Id == "sandevistan");
        var favBefore = favCard.IsFavorite;
        favCard.IsFavorite = true;
        effects.SelectedStatus = effects.StatusOptions.First(s => s.Value == EffectStatusFilter.Favorites);
        Check("favourites filter shows pinned effects and stores them globally",
            effects.View.Cast<EffectCardViewModel>().Contains(favCard) && host.Settings.Global.General.FavoriteEffects.Contains("sandevistan"));
        effects.SelectedStatus = effects.StatusOptions.First(s => s.Value == EffectStatusFilter.Disabled);
        Check("disabled filter shows only disabled effects", effects.View.Cast<EffectCardViewModel>().All(c => !c.Enabled));
        effects.SelectedStatus = effects.StatusOptions[0];
        favCard.IsFavorite = favBefore;
        Check("every effect exposes an inline strength control", effects.Cards.All(c => c.HasStrength));
        effects.Selected = effects.Cards.First(c => c.Id == "rgb-desync");
        Check("selecting an effect shows it in the in-app monitor", effects.Monitor.EffectId == "rgb-desync");

        // Presets: apply a built-in, then save/reload a user profile.
        var profiles = (ProfilesViewModel)vm.Nav.First(n => n.Key == "profiles").Page;
        var cyberpsycho = host.Profiles.Find("CYBERPSYCHO")!;
        host.ApplyProfile(cyberpsycho);
        Pump();
        Check("applying a preset updates the engine", Math.Abs(host.Engine.Config.MasterIntensity - cyberpsycho.Experience.MasterIntensity) < 1e-6
                                                     && host.Engine.Config.Instability.Mode == Core.Model.InstabilityMode.Progressive
                                                     && host.Engine.Config.Events.Pacing);
        Check("exactly four official presets", host.Profiles.GetOfficial().Select(p => p.Name).SequenceEqual(new[] { "LOW", "MEDIUM", "HIGH", "CYBERPSYCHO" }));
        vm.Dashboard.MasterIntensity = 42;
        profiles.NewName = "QA Selftest";
        profiles.SaveAsCommand.Execute(null);
        var saved = host.Profiles.Find("QA Selftest");
        Check("save current as profile", saved is not null && Math.Abs(saved.Experience.MasterIntensity - 0.42) < 1e-6);
        Check("save as makes the new profile active", host.Settings.ActiveProfile == "QA Selftest" && !host.Settings.ProfileModified);
        host.ApplyProfile(host.Profiles.Find("LOW")!);
        host.ApplyProfile(host.Profiles.Find("QA Selftest")!);
        Pump();
        Check("saved profile reloads", Math.Abs(host.Engine.Config.MasterIntensity - 0.42) < 1e-6);

        // Auto-save: edits to an active custom profile reach its file; built-ins never change.
        vm.Dashboard.MasterIntensity = 37;
        host.SaveNow();
        Check("edits auto-save into the active custom profile", Math.Abs(host.Profiles.Find("QA Selftest")!.Experience.MasterIntensity - 0.37) < 1e-6
                                                                && !host.Settings.ProfileModified);
        host.ApplyProfile(host.Profiles.Find("HIGH")!);
        var factoryHigh = host.Profiles.Find("HIGH")!.Experience.MasterIntensity;
        vm.Dashboard.MasterIntensity = 11;
        host.SaveNow();
        Check("built-in profile stays unchanged after edits", Math.Abs(host.Profiles.Find("HIGH")!.Experience.MasterIntensity - factoryHigh) < 1e-6
                                                              && host.Settings.ProfileModified);
        host.ResetActiveProfile();
        Pump();
        Check("reset restores factory values", Math.Abs(host.Settings.Experience.MasterIntensity - factoryHigh) < 1e-6 && !host.Settings.ProfileModified);

        // Creative profiles and New Profile.
        Check("creative profiles present", host.Profiles.GetCreative().Select(p => p.Name).SequenceEqual(Effects.Presets.CreativeProfiles.Names));
        profiles.NewName = "QA Blank";
        profiles.NewCommand.Execute(null);
        Check("new profile is blank and active", host.Settings.ActiveProfile == "QA Blank" && host.Settings.Experience.Effects.Values.All(e => !e.Enabled)
                                                 && host.Profiles.Find("QA Blank") is { BuiltIn: false });

        // Startup profile, rename and delete keep references consistent.
        profiles.Selected = profiles.Items.First(i => i.Name == "QA Blank");
        profiles.StartupCommand.Execute(null);
        Check("startup profile set", host.Settings.Global.General.StartupProfile == "QA Blank");
        profiles.Selected = profiles.Items.First(i => i.Name == "QA Blank");
        profiles.NewName = "QA Blank 2";
        profiles.RenameCommand.Execute(null);
        Check("rename updates active and startup references", host.Settings.ActiveProfile == "QA Blank 2" && host.Settings.Global.General.StartupProfile == "QA Blank 2");
        profiles.Selected = profiles.Items.First(i => i.Name == "LOW");
        Check("built-in cannot be renamed or deleted", !profiles.RenameCommand.CanExecute(null) && !profiles.DeleteCommand.CanExecute(null));
        try { host.Profiles.Delete("QA Blank 2"); host.OnProfileDeleted("QA Blank 2"); } catch (Exception ex) { Log.Warn(ex.Message); }
        Check("deleting the startup profile clears it", host.Settings.Global.General.StartupProfile == "");
        host.ApplyProfile(host.Profiles.Find("QA Selftest")!);
        vm.Dashboard.MasterIntensity = 42;
        host.SaveNow();
        try { host.Profiles.Delete("QA Selftest"); } catch (Exception ex) { Log.Warn(ex.Message); }

        // Timeline Studio (no session is started: nothing is drawn on screen).
        var savedExp = host.Settings.Experience.Clone();
        var savedName = host.Settings.ActiveProfile;
        var tlvm = (TimelineViewModel)vm.Nav.First(n => n.Key == "timeline").Page;
        vm.SelectedNav = vm.Nav.First(n => n.Key == "timeline");
        Pump();
        host.Settings.Experience.Timeline = new Core.Timeline.IntensityTimeline();
        tlvm.LoadExampleCommand.Execute(null);
        Pump();
        Check("timeline example reaches the engine", host.Engine.Config.Timeline.Enabled && host.Engine.Config.Timeline.Master?.Keyframes.Count == 5);
        var editor = (Controls.ITimelineEditorHost)tlvm;
        var master = host.Settings.Experience.Timeline.Master!;
        editor.SelectionChanged(master, [master.Keyframes[1]], null);
        tlvm.SelValue = 55;
        tlvm.SelInterpolation = Core.Timeline.Interpolation.Glitch;
        Pump();
        Check("inspector edits keyframes live", host.Engine.Config.Timeline.Master!.Keyframes[1].Value == 55
                                               && host.Engine.Config.Timeline.Master.Keyframes[1].Interpolation == Core.Timeline.Interpolation.Glitch);
        editor.Undo();
        editor.Undo();
        Pump();
        Check("undo restores the previous keyframe", host.Engine.Config.Timeline.Master!.Keyframes[1].Value == 70);
        editor.Redo();
        Pump();
        Check("redo reapplies", host.Engine.Config.Timeline.Master!.Keyframes[1].Value == 55);
        tlvm.NewTrackKind = tlvm.TrackKinds.First(k => k.Kind == Core.Timeline.TrackKind.Recovery);
        tlvm.AddTrackCommand.Execute(null);
        Check("add track", host.Settings.Experience.Timeline.Tracks.Any(t => t.Kind == Core.Timeline.TrackKind.Recovery));
        tlvm.Duration = 12;
        Check("shorter duration clamps items", host.Settings.Experience.Timeline.Tracks.SelectMany(t => t.Keyframes).All(k => k.Time <= 12)
                                              && host.Settings.Experience.Timeline.Master!.Keyframes.Count == 5);
        profiles.NewName = "QA Timeline";
        profiles.SaveAsCommand.Execute(null);
        host.ApplyProfile(host.Profiles.Find("LOW")!);
        Check("loading another profile replaces the timeline", !host.Settings.Experience.Timeline.Enabled);
        host.ApplyProfile(host.Profiles.Find("QA Timeline")!);
        Check("timeline saved with the profile", host.Settings.Experience.Timeline.Master?.Keyframes.Count == 5
                                                && host.Settings.Experience.Timeline.DurationSeconds == 12);
        Check("timeline stays stopped without a session", host.Engine.Stats.TimelineState == Effects.Timeline.TimelineState.Stopped);
        try { host.Profiles.Delete("QA Timeline"); } catch (Exception ex) { Log.Warn(ex.Message); }
        host.Settings.Experience = savedExp;
        host.Settings.ActiveProfile = savedName;
        host.OnExperienceChanged();
        vm.SelectedNav = vm.Nav[0];

        // Audio Studio (no preview, no session: nothing is played).
        var audio = (AudioViewModel)vm.Nav.First(n => n.Key == "audio").Page;
        for (var i = 0; i < 60 && !host.Audio.Ready; i++) { Pump(); Thread.Sleep(50); }
        var synthCount = host.Audio.Engine?.Families.Count(f => !Audio.AudioCueMap.IsLibraryCue(f.Id)) ?? 0;
        var libCount = host.Audio.Engine?.Families.Count(f => Audio.AudioCueMap.IsLibraryCue(f.Id)) ?? 0;
        Check("sound pack generated", host.Audio.Ready && synthCount == Audio.SoundBank.Recipes.Count);
        Check("bundled sound library loaded", host.Audio.LibraryAvailable && libCount >= 35 && host.Audio.LibraryProblems.Count == 0);
        Check("audio is off by default (new install)", !new Core.Model.AppSettings().Audio.Enabled);
        Check("fresh global audio selects Hybrid", new Core.Model.AppSettings().Audio.Mode == Core.Model.AudioMode.Hybrid);
        Check("all twelve expansion effects have review controls", audio.EffectVolumes.Count(row => row.SupportsReview) == 12);
        Check("all twelve expansion sounds are available without a local review folder",
            host.Registry.All.Where(d => d.Metadata.SupportsSoundReview).All(d => File.Exists(host.Audio.Library.DefaultPath(d.Metadata.Id))));
        foreach (var definition in host.Registry.All.Where(d => d.Metadata.SupportsSoundReview))
        {
            var path = host.Audio.Library.ReviewPath(definition.Metadata.Id);
            if (path.Length == 0) continue;
            var pcm = AudioLibrary.Decode(path, out var seconds);
            Check($"local sound candidate decodes: {definition.Metadata.Name}",
                seconds > 0 && seconds <= AudioLibrary.MaxSeconds && pcm.Length > 4 && pcm.All(float.IsFinite));
        }
        Check("built-in profiles carry no audio", host.Profiles.GetBuiltIns().All(p => p.Experience.LegacyAudio is null));
        audio.OnNavigatedTo();
        var savedPack = audio.S.SoundPack;
        audio.SelectedSoundPack = audio.SoundPacks.First(p => p.Id == Audio.AudioCueMap.OriginalPack);
        Check("cue list populated (original pack)", audio.Cues.Count == Audio.SoundBank.Recipes.Count);
        Check("original pack maps effects to synthesised cues", host.Audio.Cues.ForEffect("frame-collapse") == "glitch-burst");
        audio.SelectedSoundPack = audio.SoundPacks.First(p => p.Id == Audio.AudioCueMap.LibraryPack);
        Check("cue list populated (library pack)", audio.Cues.Count == libCount && audio.Cues.All(c => c.Id.StartsWith("sfx_")));
        Check("library pack maps effects to library cues", host.Audio.Cues.ForEffect("frame-collapse") == "sfx_corrupt_frame_collapse"
            && audio.EffectVolumes.Any(e => e.Cue.StartsWith("sfx_")));
        audio.SelectedSoundPack = audio.SoundPacks.First(p => p.Id == savedPack);
        audio.Enabled = true;
        audio.MasterVolume = 30;
        Check("enabling audio reaches the engine", host.Audio.Engine!.Enabled && Math.Abs(host.Audio.Engine.Mixer.MasterGain - 0.3f) < 1e-4);
        audio.QuietMode = true;
        Check("quiet mode lowers the mix", Math.Abs(host.Audio.Engine.Mixer.MasterGain - 0.075f) < 1e-4);
        audio.QuietMode = false;
        audio.Categories.First(c => c.Category == Audio.AudioCategory.Glitch).Volume = 40;
        Check("category volume is stored in the global audio settings", Math.Abs(host.Settings.Audio.CategoryVolumes["Glitch"] - 0.4) < 1e-9);
        audio.Enabled = false;
        Check("disabling audio silences the engine", !host.Audio.Engine.Enabled && host.Audio.Engine.Mixer.MasterGain == 0);
        audio.ResetLevelsCommand.Execute(null);
        Check("reset levels", host.Settings.Audio.CategoryVolumes.Count == 0);

        // Adaptive audio: modes, buses, ambience, distortion, mappings (no session, no song, no preview: nothing plays).
        var savedAudio = host.Settings.Audio.Clone();
        audio.Enabled = true;
        audio.SelectedMode = audio.Modes.First(m => m.Value == Core.Model.AudioMode.Muted);
        Check("MUTED mode silences the master", host.Audio.Engine.Mixer.MasterGain == 0);
        audio.SelectedMode = audio.Modes.First(m => m.Value == Core.Model.AudioMode.Hybrid);
        Check("HYBRID mode reaches the engine", host.Audio.Engine.Mixer.MasterGain > 0 && host.Settings.Audio.Mode == Core.Model.AudioMode.Hybrid);
        audio.EffectsVolume = 50;
        Check("effect-sound bus volume reaches the mixer", Math.Abs(host.Audio.Engine.Mixer.EffectsGain - 0.5f) < 1e-4);
        audio.MusicVolume = 40;
        audio.AmbientVolume = 30;
        Check("music and ambience volumes are independent", host.Settings.Audio.Mix.MusicVolume == 0.4 && host.Settings.Audio.Mix.AmbientVolume == 0.3);
        Check("five ambient bands and every processor listed", audio.AmbientBands.Count == 5 && audio.Processors.Count == Enum.GetValues<Core.Model.DistortionKind>().Length);

        // RELEASE-CRITICAL: switching visual profiles never changes global audio (through the real host and view-models).
        audio.MusicVolume = 70; audio.AmbientVolume = 35; audio.DistortionFrequency = 60;
        var playerPrefs = host.Settings.Audio.Player;
        var (qaProfName, qaProfExp, qaProfModified) = (host.Settings.ActiveProfile, host.Settings.Experience.Clone(), host.Settings.ProfileModified);
        var profileOk = true;
        var player = host.Audio.Player;
        var testSong = Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_QA_SONG");
        var checkPlayback = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CYBERPSYCHOSIS_HOME")) && File.Exists(testSong);
        if (checkPlayback)
        {
            audio.MasterVolume = 0;
            player.NewPlaylist("Profile continuity QA");
            player.Import([testSong!]);
            // Start the audio session independently of the overlay and silence the device during this QA run.
            audio.MasterVolume = 1;
            host.Audio.Engine!.Mixer.MasterGain = 0;
            host.Audio.SessionStarted();
            Check("session starts selected music", player.IsPlaying);
            audio.MasterVolume = 0;
            Check("imported song decoder feeds playback", SpinWait.SpinUntil(() => player.Position > 0, 5000));
            player.Seek(30);
            Check("music transport reached the seek point", SpinWait.SpinUntil(() => player.Position >= 30, 3000));
        }
        var audioBefore = System.Text.Json.JsonSerializer.Serialize(host.Settings.Audio);
        var originalTrack = player.Current;
        var position = player.Position;
        foreach (var name in new[] { "LOW", "MEDIUM", "HIGH", "CYBERPSYCHO", "Custom", "LOW" })
        {
            host.ApplyProfile(host.Profiles.Find(name)!);
            Pump();
            if (checkPlayback)
            {
                Thread.Sleep(100);
                profileOk &= player.IsPlaying && ReferenceEquals(originalTrack, player.Current) && player.Position >= position && position >= 29;
                position = player.Position;
            }
            profileOk &= System.Text.Json.JsonSerializer.Serialize(host.Settings.Audio) == audioBefore;
            profileOk &= host.Settings.Audio.Enabled && host.Settings.Audio.Mode == Core.Model.AudioMode.Hybrid
                && Math.Abs(host.Settings.Audio.Mix.MusicVolume - 0.70) < 1e-9 && Math.Abs(host.Settings.Audio.Mix.AmbientVolume - 0.35) < 1e-9
                && Math.Abs(host.Settings.Audio.Distortion.Frequency - 0.60) < 1e-9 && ReferenceEquals(playerPrefs, host.Settings.Audio.Player)
                && audio.MusicVolume == 70 && audio.SelectedMode.Value == Core.Model.AudioMode.Hybrid;
        }
        Check("LOW → MEDIUM → HIGH → CYBERPSYCHO → Custom → LOW keeps music 70 %, ambience 35 %, distortion frequency 60 %, HYBRID, player state", profileOk);
        if (checkPlayback)
        {
            Check("imported song advanced across all profile switches", player.Position > 30 && profileOk);
            host.Audio.ReopenAsync().GetAwaiter().GetResult();
            var reopenPosition = player.Position;
            Check("audio output reopens and continues the same song", player.IsPlaying && ReferenceEquals(originalTrack, player.Current)
                && SpinWait.SpinUntil(() => player.Position > reopenPosition, 3000));
            foreach (var previewStyle in Enum.GetValues<Core.Model.TakeoverStyle>())
            {
                host.Audio.PreviewTakeover(previewStyle);
                Check($"{previewStyle} preview owns the mix", host.Audio.PreviewKey == "takeover" && host.Audio.Coordinator.ManualPreviewActive);
                host.Audio.PreviewTakeover(previewStyle);
                Check($"{previewStyle} toggle cancels and keeps song", host.Audio.PreviewKey == null && player.IsPlaying && ReferenceEquals(originalTrack, player.Current));
            }
            host.Audio.PreviewAmbient(0);
            host.Audio.PreviewCue(host.Audio.Cues.SandevistanActivate, "qa-sv");
            Check("cue preview replaces ambience", host.Audio.PreviewKey == "qa-sv" && host.Audio.PreviewBand == -1);
            Check("cue completes naturally", SpinWait.SpinUntil(() => host.Audio.PreviewKey == null, 12000));
            host.Audio.PreviewSong(testSong);
            host.Audio.PreviewSong(testSong);
            Check("rapid preview cancellation leaves the original song running", host.Audio.PreviewKey == null && player.IsPlaying);
            host.Audio.PreviewSong(Path.Combine(Core.Settings.AppPaths.Root, "missing-song.wav"));
            Check("missing audition file reports an error", host.Audio.PreviewKey == null && host.Audio.PreviewStatus.Length > 0);
            host.Audio.Pause();
            Thread.Sleep(200);
            var frozen = player.Position;
            Thread.Sleep(120);
            Check("pause holds song position", player.Position == frozen);
            host.Audio.Resume();
            Check("resume advances same song", SpinWait.SpinUntil(() => player.Position > frozen, 1500));
            host.Audio.SessionStopped();
            Check("session stop holds music", !player.IsPlaying && player.Position > 0);
            player.Stop();
        }
        Check("audio edits never mark the visual profile modified", !host.Settings.ProfileModified);
        host.Settings.ApplyVisualProfile(qaProfName, qaProfExp);   // back to the selftest's own profile state
        host.OnExperienceChanged(markModified: qaProfModified);
        audio.Processors.First(x => x.Kind == Core.Model.DistortionKind.Stutter).Enabled = false;
        Check("a processor can be switched off", host.Settings.Audio.Distortion.Disabled.Contains(Core.Model.DistortionKind.Stutter));
        audio.Processors.First(x => x.Kind == Core.Model.DistortionKind.Stutter).Enabled = true;
        var fc = audio.Mappings.First(m => m.Source == "frame-collapse");
        fc.First = fc.Choices.First(c => c.Value == Core.Model.DistortionKind.Echo);
        Check("effect-to-audio mapping reaches the coordinator", host.Audio.Coordinator.MappingFor("frame-collapse")[0] == Core.Model.DistortionKind.Echo);
        audio.ResetMappingsCommand.Execute(null);
        Check("mappings reset to defaults", host.Audio.Coordinator.MappingFor("frame-collapse")[0] == Core.Model.DistortionKind.Stutter);
        // Session stop is consumed by the audio control timer.
        Check("no ambience without a session or preview",
            SpinWait.SpinUntil(() => host.Audio.AmbientTargetBand == -1, 1000));
        var approvedBands = Enumerable.Range(0, 5).Where(b => host.Audio.Catalog.ApprovedPath(b) is not null).ToList();
        var decodable = approvedBands.All(b =>
        {
            try { using var d = new FileAudioDecoder(host.Audio.Catalog.ApprovedPath(b)!); var buf = new float[4096]; return d.LengthSeconds > 10 && d.Read(buf, 0, buf.Length) > 0; }
            catch (Exception ex) { Log.Warn($"Ambient band {b + 1}: {ex.Message}"); return false; }
        });
        Check($"approved ambient tracks bundled and decodable ({approvedBands.Count}/5)", approvedBands.Count > 0 && decodable && host.Audio.Catalog.Problems.Count == 0);
        if (approvedBands.Count > 0)
        {
            // Streams a real bundled band through the production deck path (no device, nothing audible).
            using var feeder = new Audio.Streaming.StreamFeeder(background: false);
            var deck = new Audio.Streaming.StreamDeck("qa", 48000);
            feeder.Register(deck);
            deck.Load(new FileAudioDecoder(host.Audio.Catalog.ApprovedPath(approvedBands[^1])!), loop: true);
            feeder.FeedNow();
            deck.ReadFrame(out _, out _); // the audio thread acknowledges the load …
            feeder.FeedNow();             // … then the feeder fills the ring
            var underrunsBefore = deck.Underruns;
            double energy = 0;
            for (var k = 0; k < 10; k++)
            {
                feeder.FeedNow();
                for (var i = 0; i < 4800; i++) { deck.ReadFrame(out var l, out var r); energy += l * l + r * r; }
            }
            deck.Unload();
            feeder.FeedNow();
            Check("a bundled ambient band streams through the deck (1 s, not silent, no underruns)", energy > 1 && deck.Underruns == underrunsBefore);
        }
        Check("music player idle at start-up", !host.Audio.Player.IsPlaying);
        host.Settings.Audio = savedAudio;
        host.OnAudioChanged();

        // Sandevistan activation modes (no session: nothing engages).
        var svPage = vm.Nav.Select(n => n.Page).OfType<SandevistanViewModel>().Single();
        var savedAuto = host.Settings.Experience.SandevistanAuto.Clone();
        svPage.AutoEnabled = true;
        svPage.Frequency = svPage.Frequencies.First(f => f.Value == Core.Sandevistan.SandevistanAutoFrequency.Frequent);
        var builtCfg = Effects.Engine.EngineConfig.Build(host.Settings, host.Registry);
        Check("automatic Sandevistan reaches the engine config", builtCfg.SandevistanAuto.AutoAllowed && builtCfg.SandevistanAuto.Frequency == Core.Sandevistan.SandevistanAutoFrequency.Frequent);
        svPage.ActivationMode = svPage.ActivationModes.First(m => m.Value == Core.Sandevistan.SandevistanActivationMode.Automatic);
        host.ActivateSandevistan();
        Check("AUTOMATIC mode refuses manual engage", host.LastSandevistanMessage is not null && host.Sandevistan.Snapshot.Phase == Effects.Sandevistan.SandevistanPhase.Idle);
        host.Settings.Experience.SandevistanAuto = savedAuto;
        host.OnExperienceChanged();

        // Episode Studio: create → engine library → lane → delete. (No episode is run; nothing is drawn.)
        var studio = vm.Nav.Select(n => n.Page).OfType<EpisodeEditorViewModel>().Single();
        var before = host.Settings.CustomEpisodes.Count;
        studio.NewCommand.Execute(null);
        var created = studio.Selected?.Model;
        Check("episode studio: NEW adds an episode", created is not null && host.Settings.CustomEpisodes.Count == before + 1);
        Pump();
        Check("episode studio: engine library gets the new episode", created is not null && host.Engine.Episodes.Library.Any(d => d.Id == created.Id));
        studio.NewTrackKind = studio.TrackKinds.First(k => k.Kind == Core.Timeline.TrackKind.EffectCue);
        studio.NewTrackEffect = studio.EffectOptions.First(o => o.Id == "signal-cascade");
        studio.AddTrackCommand.Execute(null);
        Check("episode studio: ADD LANE adds an effect cue lane", created!.Timeline.Tracks.Any(t => t.Kind == Core.Timeline.TrackKind.EffectCue && t.EffectId == "signal-cascade"));
        studio.EpLength = 14;
        Check("episode studio: length edits the episode", Math.Abs(created.Length - 14) < 1e-9);
        studio.EpScheduled = false;
        Pump();
        Check("episode studio: unscheduled episode has zero weight in the engine", host.Engine.Episodes.Library.First(d => d.Id == created.Id).Weight == 0);
        studio.UndoCommand.Execute(null);
        Check("episode studio: undo restores the previous state", created.Scheduled);
        host.Settings.CustomEpisodes.Remove(created);
        host.OnEpisodesChanged();
        Pump();
        Check("episode studio: deleting removes it from the engine", host.Engine.Episodes.Library.All(d => d.Id != created.Id));

        // M8 pages: Gaming Mode, Graphics Quality, Sandevistan (settings reach the engine / overlay options; nothing drawn).
        var gaming = vm.Gaming;
        gaming.AutoSwitch = true;
        gaming.IntensityScale = 50;
        gaming.OverrideFps = true;
        gaming.GamingFps = 30;
        Pump();
        Check("gaming mode: rules reach the engine config", host.Engine.Config.Gaming.AutoSwitch && Math.Abs(host.Engine.Config.Gaming.IntensityScale - 0.5) < 1e-9);
        Check("gaming mode: FPS override applies only while gaming",
              Overlay.OverlayOptions.From(host.Settings.Global, gaming: true).FpsCap == 30 && Overlay.OverlayOptions.From(host.Settings.Global).FpsCap == host.Settings.Global.Performance.FpsCap);
        gaming.YieldToExclusive = false;
        Check("gaming mode: exclusive-fullscreen yield is configurable", !Overlay.OverlayOptions.From(host.Settings.Global).YieldToFullscreen);
        gaming.YieldToExclusive = true;
        gaming.AutoSwitch = false;
        gaming.OverrideFps = false;
        var gfx = vm.Graphics;
        gfx.SetQualityCommand.Execute("15");
        Check("graphics quality: PERFORMANCE tier lowers render scale and detail",
              Core.Rendering.RenderQuality.Resolve(host.Settings.Global.Performance) is { RenderScale: < 1f, AaSamples: 1 } q1 && q1.Detail < 0.7);
        gfx.SetQualityCommand.Execute("100");
        Check("graphics quality: CINEMATIC tier uses native resolution, 8x AA and full detail",
              Core.Rendering.RenderQuality.Resolve(host.Settings.Global.Performance) is { RenderScale: 1f, AaSamples: 8 } q2 && q2.Detail > 0.99);
        Check("graphics quality: meters follow the slider", gfx.MeterDetail > 0.99 && gfx.MeterResolution > 0.99);
        gfx.VisualQuality = 70;
        var sv = vm.Nav.Select(n => n.Page).OfType<SandevistanViewModel>().Single();
        Check("sandevistan page: embeds the profile's Sandevistan card", sv.Card?.Id == "sandevistan");
        var hk = sv.HotkeyEnabled;
        sv.ToggleEndsEarly = !sv.ToggleEndsEarly;
        Check("sandevistan page: toggle-ends-early reaches the controller", host.Sandevistan.ToggleEndsEarly == host.Settings.Global.Sandevistan.ToggleEndsEarly);
        sv.ToggleEndsEarly = !sv.ToggleEndsEarly;
        Check("navigation: six primary sections, sixteen destinations, Ctrl+1..6 on the sections",
            vm.Sections.Count == 6 && vm.Nav.Count == 16 && vm.Sections.Select(n => n.Shortcut).SequenceEqual(Enumerable.Range(1, 6).Select(i => "Ctrl+" + i)));
        Check("slider value box: typed numbers parse with a unit or a comma decimal",
            Controls.SliderRow.TryParse("42 %", out var p1) && p1 == 42 && Controls.SliderRow.TryParse("1,5", out var p2) && p2 == 1.5
            && Controls.SliderRow.TryParse("-3dB", out var p3) && p3 == -3 && !Controls.SliderRow.TryParse("abc", out _) && !Controls.SliderRow.TryParse("", out _));
        // ---- Dashboard (UI 2.0): shared view-models, global audio, links, responsive grid
        var dash = vm.Dashboard;
        Check("dashboard: audio and Sandevistan cards share the pages' view-models",
            ReferenceEquals(dash.Audio, vm.AllNav.First(n => n.Key == "audio").Page) && ReferenceEquals(dash.Sandevistan, vm.AllNav.First(n => n.Key == "sandevistan").Page));
        var modifiedBefore = host.Settings.ProfileModified;
        var volBefore = host.Settings.Audio.MasterVolume;
        dash.AudioVolume = 37;
        Check("dashboard: master volume writes global audio and leaves the profile unmodified",
            Math.Abs(host.Settings.Audio.MasterVolume - 0.37) < 1e-9 && host.Settings.ProfileModified == modifiedBefore);
        host.Settings.Audio.MasterVolume = volBefore; host.OnAudioChanged();
        dash.GoCommand.Execute("audio");
        Check("dashboard: 'Audio studio' link opens the Audio section", vm.SelectedNav.Key == "audio");
        dash.GoCommand.Execute("sandevistan");
        Check("dashboard: 'Sandevistan settings' link opens the Studio tab", vm.SelectedNav.Key == "sandevistan" && vm.ActiveSection.Key == "timeline");
        vm.NavigateIndexCommand.Execute("1");
        Check("dashboard: preset tiles list the four official presets", dash.Presets.Select(p => p.Name).SequenceEqual(["LOW", "MEDIUM", "HIGH", "CYBERPSYCHO"]));
        Check("dashboard: plain-language states", dash.SessionStateText is "Idle" or "Running" or "Paused" && dash.ProfileStateText.Length > 0 && dash.SongState.Length > 0);
        Check("adaptive grid: wide, compact and stacked column choices",
            Controls.AdaptiveGrid.Resolve(1100, 5, 140, 16, "5,1") == 5 && Controls.AdaptiveGrid.Resolve(700, 5, 140, 16, "5,1") == 1
            && Controls.AdaptiveGrid.Resolve(1100, 3, 280, 16, "") == 3 && Controls.AdaptiveGrid.Resolve(764, 3, 280, 16, "") == 2
            && Controls.AdaptiveGrid.Resolve(300, 4, 112, 8, "4,2") == 2);
        // ---- Episodes: profile scheduling (UI 2.0 exposes Experience.Episodes)
        var episodesPage = vm.AllNav.Select(n => n.Page).OfType<EpisodeEditorViewModel>().Single();
        var epBefore = host.Settings.Experience.Episodes.Clone();
        episodesPage.ProfileEpisodesEnabled = true;
        episodesPage.ProfileEpisodeFrequency = 9;      // clamped to 3
        episodesPage.ProfileEpisodeComplexity = 3;
        Check("episodes: profile scheduling writes the visual profile (clamped)",
            host.Settings.Experience.Episodes is { Enabled: true, Frequency: 3, MaxComplexity: 3 } && host.Settings.ProfileModified);
        Check("episodes: profile scheduling reaches the engine config", Effects.Engine.EngineConfig.Build(host.Settings, host.Registry).Episodes.Enabled);
        host.Settings.Experience.Episodes = epBefore; host.OnExperienceChanged();

        // ---- Frame source (custom image, live capture consent, offscreen GPU path)
        CheckFrameSource(host, vm, Check);

        // ---- Audio studio sections (UI 2.0)
        var audioPage = (AudioViewModel)vm.AllNav.First(n => n.Key == "audio").Page;
        var modeBeforeSections = vm.AdvancedMode;
        vm.AdvancedMode = true;
        audioPage.Section = AudioViewModel.AdvancedKey;
        Check("audio: Advanced section opens in Advanced Mode", audioPage.IsAdvancedSection && !audioPage.IsOverview);
        vm.AdvancedMode = false;
        Check("audio: Simple Mode falls back to Overview without touching audio settings", audioPage.IsOverview && !audioPage.IsAdvancedSection);
        audioPage.IsReactive = true;
        Check("audio: section switch is visibility only", audioPage.Section == AudioViewModel.ReactiveKey);
        audioPage.Section = AudioViewModel.OverviewKey;
        vm.AdvancedMode = modeBeforeSections;
        Check("audio: mode labels are plain language", audioPage.Modes.Select(m => m.Label).SequenceEqual(["Hybrid", "Adaptive ambience", "Custom music", "Effects only", "Muted"]));
        Check("navigation: section order", vm.Sections.Select(n => n.Label).SequenceEqual(["Dashboard", "Effects", "Profiles", "Studio", "Audio", "Settings"]));
        vm.NavigateCommand.Execute("performance");
        Check("navigation: a tab belongs to its section", vm.ActiveSection.Key == "settings" && vm.SectionPages.Count == 8 && vm.HasSubpages);
        Check("settings: eight categories in order", vm.SectionPages.Select(n => n.TabLabel).SequenceEqual(["General", "Display", "Performance", "Session", "Hotkeys", "Audio devices", "Advanced", "About"]));
        Check("settings: performance embeds graphics quality and display embeds game mode",
            ((PerformanceViewModel)vm.AllNav.First(n => n.Key == "performance").Page).Graphics == vm.Graphics
            && ((DisplaysViewModel)vm.AllNav.First(n => n.Key == "display").Page).Gaming == vm.Gaming);
        Check("settings: facets reuse the owning view-models",
            vm.AllNav.Where(n => n.Page is SettingsFacetViewModel).All(n => ((SettingsFacetViewModel)n.Page).Owner is SettingsViewModel or AudioViewModel));
        vm.NavigateIndexCommand.Execute("3");
        Check("navigation: Ctrl+3 opens Profiles", vm.SelectedNav.Key == "profiles");
        vm.NavigateIndexCommand.Execute("1");

        // Persistence across launches: save and load the settings file.
        host.SaveNow();
        var reloaded = new Core.Settings.SettingsStore(Core.Settings.AppPaths.SettingsFile).Load();
        Check("settings persist to disk", Math.Abs(reloaded.Experience.MasterIntensity - 0.42) < 1e-6 && reloaded.ActiveProfile == "QA Selftest");

        vm.AdvancedMode = savedAdvanced;
        results.Add(failures == 0 ? $"ALL {results.Count} CHECKS PASSED" : $"{failures} OF {results.Count} CHECKS FAILED");
        return string.Join(Environment.NewLine, results);
    }

    private static async Task Idle(Window w, int ms)
    {
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(ms);
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Save(FrameworkElement el, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(el);
        var bounds = el.LayoutTransform.TransformBounds(new Rect(el.RenderSize));
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * dpi.DpiScaleX), (int)Math.Ceiling(bounds.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(el);
        Write(bmp, path);
    }

    private static void SaveWithBackground(FrameworkElement el, string path)
    {
        var w = Math.Max(1, el.ActualWidth);
        var h = Math.Max(1, el.ActualHeight);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle((Brush)Application.Current.Resources["B.Bg"], null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(el), null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        Write(bmp, path);
    }

    private static void Write(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
