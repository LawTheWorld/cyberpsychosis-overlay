using Cyberpsychosis.Core.Episodes;

namespace Cyberpsychosis.App.ViewModels;

/// <summary>
/// "This profile" episode scheduling (UI 2.0): exposes <see cref="Core.Model.ExperienceSettings.Episodes"/>, which
/// previously had no GUI. These values belong to the visual profile, so edits go through OnExperienceChanged.
/// </summary>
public sealed partial class EpisodeEditorViewModel
{
    private EpisodeSettings PE => Host.Settings.Experience.Episodes ??= new EpisodeSettings();

    private void ProfileEpisodesChanged(string name)
    {
        PE.Sanitize();
        Host.OnExperienceChanged();
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(ProfileEpisodesSummary));
    }

    public bool ProfileEpisodesEnabled { get => PE.Enabled; set { PE.Enabled = value; ProfileEpisodesChanged(nameof(ProfileEpisodesEnabled)); } }
    /// <summary>Episodes per minute at instability 50 and master frequency 100 % (0–3).</summary>
    public double ProfileEpisodeFrequency { get => PE.Frequency; set { PE.Frequency = Math.Round(value, 2); ProfileEpisodesChanged(nameof(ProfileEpisodeFrequency)); } }
    /// <summary>Strength multiplier for episode effects, shown as 20–150 %.</summary>
    public double ProfileEpisodeIntensity { get => PE.Intensity * 100; set { PE.Intensity = Math.Round(value) / 100; ProfileEpisodesChanged(nameof(ProfileEpisodeIntensity)); } }
    public double ProfileEpisodeComplexity { get => PE.MaxComplexity; set { PE.MaxComplexity = (int)Math.Round(value); ProfileEpisodesChanged(nameof(ProfileEpisodeComplexity)); } }
    public double ProfileEpisodeRecovery { get => PE.MinRecoverySeconds; set { PE.MinRecoverySeconds = Math.Round(value * 2) / 2; ProfileEpisodesChanged(nameof(ProfileEpisodeRecovery)); } }

    public string ProfileEpisodesSummary => !PE.Enabled
        ? $"Episodes are off in '{Host.Settings.ActiveProfile}'. They still run from Preview, timeline events and manual triggers."
        : $"'{Host.Settings.ActiveProfile}' schedules about {PE.Frequency:0.##} episodes per minute (at instability 50), up to complexity {PE.MaxComplexity}.";

    private void RefreshProfileEpisodes()
    {
        foreach (var p in new[] { nameof(ProfileEpisodesEnabled), nameof(ProfileEpisodeFrequency), nameof(ProfileEpisodeIntensity),
                                  nameof(ProfileEpisodeComplexity), nameof(ProfileEpisodeRecovery), nameof(ProfileEpisodesSummary) })
            OnPropertyChanged(p);
    }
}
