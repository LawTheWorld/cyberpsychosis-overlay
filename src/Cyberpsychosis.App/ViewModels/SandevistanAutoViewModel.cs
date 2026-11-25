using Cyberpsychosis.Core.Sandevistan;
using Cyberpsychosis.Effects.Sandevistan;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// Sandevistan activation (profile: <c>Experience.SandevistanAuto</c>). Binding map: mode / on-off / automatic / frequency
/// and the advanced scheduling sliders write the profile and call <c>host.OnExperienceChanged()</c> (published to the
/// engine's scheduler at once). TEST ACTIVATION engages through the same controller and lifecycle as every other source.
/// </summary>
public sealed partial class SandevistanViewModel
{
    private SandevistanAutoSettings A => Host.Settings.Experience.SandevistanAuto;
    private void AutoChanged(string? name = null)
    {
        Host.OnExperienceChanged();
        if (name is not null) OnPropertyChanged(name);
        OnPropertyChanged(nameof(ModeDescription));
        OnPropertyChanged(nameof(AutoStatusText));
    }

    public IReadOnlyList<Option<SandevistanActivationMode>> ActivationModes { get; } =
    [
        new(SandevistanActivationMode.Manual, "MANUAL", "Engages only from this page, the tray or the hotkey."),
        new(SandevistanActivationMode.Automatic, "AUTOMATIC", "The scheduler engages it during a session; manual engage is off."),
        new(SandevistanActivationMode.Hybrid, "HYBRID", "Automatic scheduling and manual engage both work."),
        new(SandevistanActivationMode.Disabled, "DISABLED", "Never engages — not by hotkey, scheduler, timeline or episode."),
    ];

    public Option<SandevistanActivationMode> ActivationMode
    {
        get => ActivationModes.First(m => m.Value == A.Mode);
        set { if (value is null || value.Value == A.Mode) return; A.Mode = value.Value; AutoChanged(nameof(ActivationMode)); OnPropertyChanged(nameof(AutoEnabled)); }
    }

    public string ModeDescription => ActivationMode.Description
        + (A.Mode == SandevistanActivationMode.Disabled ? "" : " Timeline keyframes and episodes can still engage it; they take priority over automatic activations.");

    /// <summary>Simple Mode: the Sandevistan effect card's on/off switch.</summary>
    public bool SandevistanOn
    {
        get => Card?.Enabled ?? false;
        set { if (Card is { } c) { c.Enabled = value; OnPropertyChanged(); OnPropertyChanged(nameof(CardStateText)); } }
    }

    /// <summary>Simple Mode: automatic activation on/off (Hybrid ⇄ Manual, keeping Disabled/Automatic intent).</summary>
    public bool AutoEnabled
    {
        get => A.AutoAllowed;
        set
        {
            A.Mode = value ? SandevistanActivationMode.Hybrid : SandevistanActivationMode.Manual;
            AutoChanged(nameof(AutoEnabled));
            OnPropertyChanged(nameof(ActivationMode));
        }
    }

    public IReadOnlyList<Option<SandevistanAutoFrequency>> Frequencies { get; } =
    [
        new(SandevistanAutoFrequency.Rare, "RARE"), new(SandevistanAutoFrequency.Normal, "NORMAL"), new(SandevistanAutoFrequency.Frequent, "FREQUENT"),
        new(SandevistanAutoFrequency.Custom, "CUSTOM (per intensity band)"),
    ];
    public Option<SandevistanAutoFrequency> Frequency
    {
        get => Frequencies.First(f => f.Value == A.Frequency);
        set { if (value is null) return; A.Frequency = value.Value; AutoChanged(nameof(Frequency)); OnPropertyChanged(nameof(IsCustomFrequency)); }
    }
    public bool IsCustomFrequency => A.Frequency == SandevistanAutoFrequency.Custom;

    public double MinCooldown { get => A.MinCooldownSeconds; set { A.MinCooldownSeconds = Math.Clamp(Math.Round(value / 5) * 5, 10, 900); if (A.MaxCooldownSeconds < A.MinCooldownSeconds) A.MaxCooldownSeconds = A.MinCooldownSeconds; AutoChanged(nameof(MinCooldown)); OnPropertyChanged(nameof(MaxCooldown)); } }
    public double MaxCooldown { get => A.MaxCooldownSeconds; set { A.MaxCooldownSeconds = Math.Clamp(Math.Round(value / 5) * 5, A.MinCooldownSeconds, 1800); AutoChanged(nameof(MaxCooldown)); } }
    public double Probability { get => A.Probability * 100; set { A.Probability = Math.Clamp(Math.Round(value) / 100, 0.05, 1); AutoChanged(nameof(Probability)); } }
    public double AutoDuration { get => A.DurationSeconds; set { A.DurationSeconds = Math.Clamp(Math.Round(value * 2) / 2, 1, 30); AutoChanged(nameof(AutoDuration)); } }
    public double MaxPerSession { get => A.MaxPerSession; set { A.MaxPerSession = (int)Math.Clamp(Math.Round(value), 0, 500); AutoChanged(nameof(MaxPerSession)); } }
    public bool DuringEpisodes { get => A.DuringEpisodes; set { A.DuringEpisodes = value; AutoChanged(nameof(DuringEpisodes)); } }
    public bool DuringTimelines { get => A.DuringTimelines; set { A.DuringTimelines = value; AutoChanged(nameof(DuringTimelines)); } }
    public double Weight1 { get => A.BandWeights[0] * 100; set => SetWeight(0, value, nameof(Weight1)); }
    public double Weight2 { get => A.BandWeights[1] * 100; set => SetWeight(1, value, nameof(Weight2)); }
    public double Weight3 { get => A.BandWeights[2] * 100; set => SetWeight(2, value, nameof(Weight3)); }
    public double Weight4 { get => A.BandWeights[3] * 100; set => SetWeight(3, value, nameof(Weight4)); }
    public double Weight5 { get => A.BandWeights[4] * 100; set => SetWeight(4, value, nameof(Weight5)); }
    private void SetWeight(int i, double v, string name) { A.BandWeights[i] = Math.Clamp(Math.Round(v) / 100, 0, 2); AutoChanged(name); }

    public string AutoStatusText
    {
        get
        {
            var st = Host.Engine.Stats;
            if (!A.AutoAllowed) return "AUTOMATIC ACTIVATION OFF";
            if (!st.SessionActive) return "WAITS FOR A RUNNING SESSION (never while paused or stopped)";
            var next = double.IsNaN(st.AutoSandevistanIn) ? "—" : $"{st.AutoSandevistanIn:0} s";
            var limit = A.MaxPerSession > 0 ? $" / {A.MaxPerSession}" : "";
            return $"NEXT ATTEMPT IN {next} · {st.AutoSandevistanCount}{limit} THIS SESSION"
                   + (st.AutoSandevistanDecision.Length > 0 ? $" · LAST: {st.AutoSandevistanDecision}" : "");
        }
    }

    public string SourceText => Snap.IsEngaged ? "STARTED BY " + Host.Engine.Stats.SandevistanSource.ToString().ToUpperInvariant() : "";

    /// <summary>Engages once through the real lifecycle (visual, sound cue, music time dilation, recovery), whatever the mode.</summary>
    [RelayCommand]
    private void TestActivation()
    {
        if (A.Mode == SandevistanActivationMode.Disabled) { Status = "Activation mode is DISABLED."; return; }
        var before = A.Mode;
        A.Mode = SandevistanActivationMode.Hybrid; // a deliberate user test always counts as manual
        Host.ActivateSandevistan();
        A.Mode = before;
        Status = Snap.Phase == SandevistanPhase.Cooldown ? "Still recharging — try again when the cooldown ends." : "Test activation: full Sandevistan lifecycle incl. audio.";
        Refresh();
    }

    /// <summary>Automatic activation in a few words (Dashboard summary).</summary>
    public string AutoSummary => !A.AutoAllowed ? "Automatic activation off" : $"Automatic · {Frequency?.Label.ToLowerInvariant()}";

    /// <summary>Light refresh for the Dashboard summary: phase and automation only, not the card parameters.</summary>
    public void RefreshStatus()
    {
        foreach (var p in new[] { nameof(PhaseText), nameof(IsEngaged), nameof(LevelValue), nameof(TimeText), nameof(HotkeyText), nameof(AutoEnabled), nameof(AutoSummary) })
            OnPropertyChanged(p);
        RefreshAuto();
    }

    private void RefreshAuto()
    {
        OnPropertyChanged(nameof(AutoStatusText));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(SandevistanOn));
    }
}
