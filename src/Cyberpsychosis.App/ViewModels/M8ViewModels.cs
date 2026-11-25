using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Sandevistan;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// Graphics Quality page. Binding map: tier buttons / VISUAL QUALITY slider → Global.Performance.VisualQuality;
/// adaptive checkbox → AutoQuality; Advanced Graphics overrides → RenderScale/AntiAliasing/ShaderQuality/
/// ParticleDetail/TemporalQuality/Dither. Every change → host.OnGlobalChanged() (overlay options + engine config).
/// Quality is render fidelity only — never strength, frequency, coverage or simultaneous effects.
/// </summary>
public sealed partial class GraphicsQualityViewModel : PageViewModel
{
    public GraphicsQualityViewModel(ApplicationHost host) : base(host) { }
    public override string Title => "GRAPHICS QUALITY";
    public override string Subtitle => "Rendering fidelity of every effect: resolution, anti-aliasing, grain, dithering, fragment and afterimage detail. Independent of intensity.";

    private PerformanceSettings Perf => Host.Settings.Global.Performance;

    public bool AutoQuality { get => Perf.AutoQuality; set { Perf.AutoQuality = value; Changed(); } }
    public double VisualQuality { get => Perf.VisualQuality; set { Perf.VisualQuality = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public string TierText => RenderQuality.TierName(RenderQuality.TierOf(Perf.VisualQuality));
    public RenderQuality Resolved => RenderQuality.Resolve(Perf);
    public string ResolvedText
    {
        get
        {
            var q = Resolved;
            return $"RENDER {q.RenderScale * 100:0}% · AA {(q.AaSamples > 1 ? q.AaSamples + "×" : "OFF")} · EDGE AA {(q.EdgeAa ? "ON" : "OFF")} · GRAIN {q.Grain * 100:0}% · "
                 + $"DITHER {(q.Dither ? "ON" : "OFF")} · DETAIL {q.Detail * 100:0}% · TEMPORAL {q.Temporal * 100:0}%";
        }
    }
    // Meters (0..1, as the segment meter expects) for the resolved values, so the effect of the slider is visible at a glance.
    public double MeterResolution => Resolved.RenderScale;
    public double MeterAa => Resolved.AaSamples switch { >= 8 => 1.0, >= 4 => 0.6, _ => 0.1 };
    public double MeterGrain => Resolved.Grain;
    public double MeterDetail => (Resolved.Detail - 0.4) / 0.6;
    public double MeterTemporal => (Resolved.Temporal - 0.3) / 0.7;
    public string FineLayersText => Resolved.Detail > 0.55
        ? "FINE LAYERS ON — fracture webs, slice fields and tile textures are drawn."
        : "FINE LAYERS OFF — secondary detail layers are skipped below medium detail.";

    public bool AdvancedGraphics
    {
        get => Perf.AdvancedGraphics;
        set
        {
            if (value && !Perf.AdvancedGraphics)
            {
                // Start the overrides from what the slider currently produces, so enabling changes nothing visible.
                var q = RenderQuality.FromSlider(Perf.VisualQuality);
                Perf.RenderScale = Math.Round(q.RenderScale * 20) / 20;
                Perf.AntiAliasing = (AntiAliasingMode)q.AaSamples;
                Perf.ShaderQuality = Math.Round(q.Grain * 100);
                Perf.ParticleDetail = Math.Round((q.Detail - 0.4) / 0.6 * 100);
                Perf.TemporalQuality = Math.Round((q.Temporal - 0.3) / 0.7 * 100);
                Perf.Dither = q.Dither;
            }
            Perf.AdvancedGraphics = value;
            Changed();
            foreach (var p in new[] { nameof(RenderScale), nameof(AntiAliasing), nameof(ShaderQuality), nameof(ParticleDetail), nameof(TemporalQuality), nameof(Dither) })
                OnPropertyChanged(p);
        }
    }
    public double RenderScale { get => Perf.RenderScale * 100; set { Perf.RenderScale = Math.Clamp(Math.Round(value / 5) * 5 / 100, 0.5, 1); Changed(); } }
    public IReadOnlyList<AntiAliasingMode> AntiAliasingModes { get; } = Enum.GetValues<AntiAliasingMode>();
    public AntiAliasingMode AntiAliasing { get => Perf.AntiAliasing; set { Perf.AntiAliasing = value; Changed(); } }
    public double ShaderQuality { get => Perf.ShaderQuality; set { Perf.ShaderQuality = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public double ParticleDetail { get => Perf.ParticleDetail; set { Perf.ParticleDetail = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public double TemporalQuality { get => Perf.TemporalQuality; set { Perf.TemporalQuality = Math.Clamp(Math.Round(value), 0, 100); Changed(); } }
    public bool Dither { get => Perf.Dither; set { Perf.Dither = value; Changed(); } }

    [RelayCommand] private void SetQuality(string q) => VisualQuality = double.Parse(q, System.Globalization.CultureInfo.InvariantCulture);

    public string LiveQuality
    {
        get
        {
            if (!Host.Overlay.IsRunning) return "OVERLAY OFFLINE — the requested quality applies when effects start.";
            var q = Host.Overlay.Performance.Quality;
            var t = $"RUNNING AT {RenderQuality.TierName(q.Tier)} · render {q.RenderScale * 100:0}% · AA {(q.AaSamples > 1 ? q.AaSamples + "×" : "off")}";
            if (q.AdaptiveLevel > 0) t += $" · ADAPTIVE STEP {q.AdaptiveLevel}/{RenderQuality.MaxAdaptiveLevel}";
            if (q.DensityFactor < 1) t += $" · DENSITY {q.DensityFactor * 100:0}%";
            return t;
        }
    }

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Host.OnGlobalChanged();
        OnPropertyChanged(name);
        foreach (var p in new[] { nameof(TierText), nameof(ResolvedText), nameof(MeterResolution), nameof(MeterAa), nameof(MeterGrain),
                                  nameof(MeterDetail), nameof(MeterTemporal), nameof(FineLayersText), nameof(VisualQuality) })
            OnPropertyChanged(p);
    }

    public override void Refresh() => OnPropertyChanged(nameof(LiveQuality));
}

/// <summary>
/// Sandevistan page. Binding map: ENGAGE → host.ActivateSandevistan (same path as the hotkey: cooldown, overlay start);
/// END NOW → host.DeactivateSandevistan; PREVIEW VISUAL → host.Preview("sandevistan"); hotkey enable / toggle-ends-early →
/// Global.Sandevistan + host.OnSandevistanSettingsChanged; APPLY HOTKEY → host.SetSandevistanHotkey (refuses safety
/// hotkeys); the embedded card edits the profile's Sandevistan effect settings (timing, look) like the Effects Library.
/// </summary>
public sealed partial class SandevistanViewModel : PageViewModel
{
    private readonly EffectsViewModel _effects;

    public SandevistanViewModel(ApplicationHost host, EffectsViewModel effects) : base(host)
    {
        _effects = effects;
        _candidateHotkey = host.Settings.Global.Sandevistan.Hotkey.Clone();
    }

    public override string Title => "SANDEVISTAN";
    public override string Subtitle => "Time-dilation visual + audio: engage it by hotkey or here, or let the scheduler trigger it. Timing, look and activation are saved with the profile; the hotkey is machine-wide.";

    public EffectCardViewModel? Card => _effects.Cards.FirstOrDefault(c => c.Id == SandevistanEffect.Id);

    private SandevistanSnapshot Snap => Host.Sandevistan.Snapshot;
    public string PhaseText => Snap.Phase switch
    {
        SandevistanPhase.Idle => "READY",
        SandevistanPhase.Activating => "ENGAGING",
        SandevistanPhase.Active => "ENGAGED",
        SandevistanPhase.Paused => "HELD (APP PAUSED)",
        SandevistanPhase.Deactivating => "COLLAPSING",
        SandevistanPhase.Cooldown => "RECHARGING",
        _ => Snap.Phase.ToString().ToUpperInvariant(),
    };
    public bool IsEngaged => Snap.IsEngaged;
    public double LevelValue => Snap.Level; // 0..1 (segment meter)
    public string TimeText => Snap.Phase switch
    {
        SandevistanPhase.Active or SandevistanPhase.Paused => $"{Snap.ActiveRemaining:0.0} s REMAINING",
        SandevistanPhase.Cooldown => $"{Snap.CooldownRemaining:0.0} s TO RECHARGE",
        _ => "",
    };
    public string TimeScaleText => $"OTHER EFFECTS AT {Snap.TimeScale * 100:0}% SPEED";
    public string HotkeyText => Host.Settings.Global.Sandevistan.HotkeyEnabled
        ? (Host.ActiveSandevistanHotkey?.ToString() ?? $"{Host.Settings.Global.Sandevistan.Hotkey} (UNAVAILABLE — taken by another app)")
        : "HOTKEY OFF";
    public string CardStateText => Card is { } c && !c.Enabled ? "The Sandevistan effect is disabled in this profile — enable it on the card below or engaging does nothing." : "";

    [ObservableProperty] private HotkeySettings _candidateHotkey;
    [ObservableProperty] private string _status = "";

    public bool HotkeyEnabled
    {
        get => Host.Settings.Global.Sandevistan.HotkeyEnabled;
        set { Host.Settings.Global.Sandevistan.HotkeyEnabled = value; Host.OnSandevistanSettingsChanged(); OnPropertyChanged(); OnPropertyChanged(nameof(HotkeyText)); }
    }

    public bool ToggleEndsEarly
    {
        get => Host.Settings.Global.Sandevistan.ToggleEndsEarly;
        set { Host.Settings.Global.Sandevistan.ToggleEndsEarly = value; Host.OnSandevistanSettingsChanged(); OnPropertyChanged(); }
    }

    [RelayCommand]
    private void Engage()
    {
        var before = Snap.Phase;
        Host.ActivateSandevistan();
        Status = Host.LastSandevistanMessage ?? (before == SandevistanPhase.Cooldown ? "Still recharging — try again when the cooldown ends." : "");
        Refresh();
    }

    [RelayCommand] private void EndNow() { Host.DeactivateSandevistan(); Refresh(); }
    public string AudioPreviewLabel => Host.Audio.PreviewKey == "sv-cue" ? "■ Stop Preview" : "▶ Preview Audio";
    [RelayCommand] private void PreviewAudio() => Host.Audio.PreviewCue(Host.Audio.Cues.SandevistanActivate, "sv-cue");
    [RelayCommand] private void PreviewVisual() => Host.Preview(SandevistanEffect.Id);

    [RelayCommand]
    private void ApplyHotkey()
    {
        Status = Host.SetSandevistanHotkey(CandidateHotkey)
            ? $"Sandevistan hotkey is now {CandidateHotkey}."
            : $"{CandidateHotkey} is unavailable (taken by another app, or it is the emergency/pause hotkey). The previous hotkey stays active.";
        OnPropertyChanged(nameof(HotkeyText));
    }

    public override void OnSettingsReplaced()
    {
        base.OnSettingsReplaced();
        CandidateHotkey = Host.Settings.Global.Sandevistan.Hotkey.Clone();
        OnPropertyChanged(nameof(Card));
    }

    public override void Refresh()
    {
        foreach (var p in new[] { nameof(AudioPreviewLabel), nameof(PhaseText), nameof(IsEngaged), nameof(LevelValue), nameof(TimeText), nameof(TimeScaleText), nameof(HotkeyText), nameof(CardStateText) })
            OnPropertyChanged(p);
        Card?.RefreshAll();
        RefreshAuto();
    }
}

/// <summary>
/// Gaming Mode page. Binding map: every control → Global.Gaming / Global.Display.TrackWindows, then host.OnGlobalChanged()
/// (engine rules + overlay options). Live state comes from the engine's foreground classification (bounds only).
/// </summary>
public sealed partial class GamingModeViewModel : PageViewModel
{
    public GamingModeViewModel(ApplicationHost host) : base(host) { }
    public override string Title => "GAMING MODE";
    public override string Subtitle => "Automatic adjustments while a borderless-fullscreen app (usually a game) has focus. CYBERPSYCHOSIS never reads, injects into or changes the game.";

    private GamingSettings G => Host.Settings.Global.Gaming;

    public bool AutoSwitch { get => G.AutoSwitch; set { G.AutoSwitch = value; Changed(); } }
    public double IntensityScale { get => G.IntensityScale * 100; set { G.IntensityScale = Math.Clamp(Math.Round(value) / 100, 0.1, 1); Changed(); } }
    public double FrequencyScale { get => G.FrequencyScale * 100; set { G.FrequencyScale = Math.Clamp(Math.Round(value) / 100, 0.1, 1); Changed(); } }
    public bool BlockScreenWide { get => G.BlockScreenWide; set { G.BlockScreenWide = value; Changed(); } }
    public bool OverrideFps { get => G.FpsCap > 0; set { G.FpsCap = value ? (G.FpsCap > 0 ? G.FpsCap : 30) : 0; Changed(); OnPropertyChanged(nameof(GamingFps)); } }
    public double GamingFps { get => G.FpsCap > 0 ? G.FpsCap : 30; set { if (G.FpsCap > 0) { G.FpsCap = (int)Math.Clamp(Math.Round(value), 15, 144); Changed(); } } }
    public bool QuietAudio { get => G.QuietAudio; set { G.QuietAudio = value; Changed(); } }
    public bool YieldToExclusive { get => G.YieldToExclusiveFullscreen; set { G.YieldToExclusiveFullscreen = value; Changed(); } }
    public bool TrackWindows { get => Host.Settings.Global.Display.TrackWindows; set { Host.Settings.Global.Display.TrackWindows = value; Changed(); } }

    [RelayCommand]
    private void ApplyRecommended()
    {
        G.AutoSwitch = true; G.IntensityScale = 0.6; G.FrequencyScale = 0.5; G.BlockScreenWide = true; G.FpsCap = 30; G.QuietAudio = true; G.YieldToExclusiveFullscreen = true;
        Host.Settings.Global.Display.TrackWindows = true;
        Changed();
        OnPropertyChanged(string.Empty);
        Status = "Recommended gaming rules applied: 60 % intensity, 50 % frequency, no screen-wide effects, 30 FPS overlay, quiet audio.";
    }

    [ObservableProperty] private string _status = "";

    private Effects.Engine.EngineStats S => Host.Engine.Stats;
    public string DetectionText => !Host.Settings.Global.Display.TrackWindows ? "DETECTION OFF — window tracking is disabled"
        : !Host.SessionRequested ? "IDLE — detection runs while effects are on"
        : S.Context switch
        {
            ForegroundContext.BorderlessFullscreen => "BORDERLESS FULLSCREEN APP IN FOREGROUND",
            ForegroundContext.Application => "DESKTOP APPLICATION IN FOREGROUND",
            _ => "DESKTOP",
        };
    public string RulesText => Host.GamingActive ? "GAMING RULES ACTIVE" : G.AutoSwitch ? "RULES ARMED — waiting for a borderless-fullscreen app" : "AUTO-SWITCH OFF";
    public bool RulesActive => Host.GamingActive;
    public string OverlayText => Host.Overlay.Performance.YieldingToFullscreen ? "OVERLAY PAUSED — exclusive-fullscreen app (nothing is drawn)" : "";

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Host.OnGlobalChanged();
        if (name is not null) OnPropertyChanged(name);
        OnPropertyChanged(nameof(RulesText));
        OnPropertyChanged(nameof(DetectionText));
    }

    public override void Refresh()
    {
        OnPropertyChanged(nameof(DetectionText));
        OnPropertyChanged(nameof(RulesText));
        OnPropertyChanged(nameof(RulesActive));
        OnPropertyChanged(nameof(OverlayText));
    }
}
