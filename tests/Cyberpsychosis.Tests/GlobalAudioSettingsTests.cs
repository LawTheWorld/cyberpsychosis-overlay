using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;

namespace Cyberpsychosis.Tests;

/// <summary>
/// v0.11 global audio settings. RELEASE-CRITICAL: switching visual profiles (official, creative or custom) must never
/// change, reset or reload any audio preference, in memory or after a save/load round trip.
/// </summary>
public class GlobalAudioSettingsTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private ProfileManager Profiles(string dir) => new(dir,
        () => BuiltInPresets.Create(_registry).Concat(CreativeProfiles.Create(_registry)).ToList(), _registry.NormalizeExperience);

    private static AppSettings WithUserAudio()
    {
        var s = new AppSettings();
        var a = s.Audio;
        a.Enabled = true;
        a.Mode = AudioMode.Hybrid;
        a.MasterVolume = 0.42;
        a.Mix.MusicVolume = 0.70;
        a.Mix.AmbientVolume = 0.35;
        a.Mix.EffectsVolume = 0.5;
        a.Distortion.Enabled = true;
        a.Distortion.Frequency = 0.60;
        a.Distortion.Strength = 0.8;
        a.Distortion.TimeDilation = TimeDilationMode.PitchPreserving;
        a.Reactive.Strength = 0.9;
        a.Takeover.Style = TakeoverStyle.TotalBreakdown;
        a.Takeover.TotalBreakdown.SpotlightSeconds = 7;
        a.Sandevistan.AmbientLevel = 0.2;
        a.Output.DeviceId = "{device}";
        a.Output.BufferMs = 80;
        a.Player.LastPlaylist = "Night Drive";
        a.Player.LastTrackIndex = 1;
        a.Player.Shuffle = true;
        a.AmbientTracks.Replacements[2] = @"C:\music\band3.mp3";
        return s;
    }

    private static string AudioJson(AppSettings s) => System.Text.Json.JsonSerializer.Serialize(s.Audio, JsonDefaults.Options);

    [Fact]
    public void SwitchingOfficialProfiles_NeverChangesAudio_LowHighCyberpsychoMedium()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Profiles(Path.Combine(d.Path, "profiles"));
        var store = new SettingsStore(Path.Combine(d.Path, "settings.json"));
        var s = WithUserAudio();
        var audioObject = s.Audio;
        var player = s.Audio.Player;
        var before = AudioJson(s);
        foreach (var name in new[] { "LOW", "HIGH", "CYBERPSYCHO", "MEDIUM" })
        {
            var p = pm.Find(name)!;
            s.ApplyVisualProfile(p.Name, p.Experience);
            _registry.NormalizeExperience(s.Experience);
            Assert.Equal(name, s.ActiveProfile);
            Assert.Same(audioObject, s.Audio);       // not replaced → the player/engine are not re-initialised
            Assert.Same(player, s.Audio.Player);
            Assert.Equal(0.70, s.Audio.Mix.MusicVolume);
            Assert.Equal(0.35, s.Audio.Mix.AmbientVolume);
            Assert.Equal(0.60, s.Audio.Distortion.Frequency);
            Assert.Equal(before, AudioJson(s));
            // …and the same after the debounced save and a restart.
            store.Save(s);
            s = store.Load();
            audioObject = s.Audio;
            player = s.Audio.Player;
            Assert.Equal(before, AudioJson(s));
        }
        Assert.True(s.Audio.Enabled);
        Assert.Equal(AudioMode.Hybrid, s.Audio.Mode);
        Assert.True(s.Audio.MusicOn);
        Assert.Equal("Night Drive", s.Audio.Player.LastPlaylist);
        Assert.Equal("{device}", s.Audio.Output.DeviceId);
    }

    [Fact]
    public void SwitchingEveryBuiltInAndCustomProfile_NeverChangesAudio()
    {
        using var d = new TestHelpers.TempDir();
        var dir = Path.Combine(d.Path, "profiles");
        var pm = Profiles(dir);
        pm.Save("Mine", "", CreativeProfiles.Blank(_registry));
        // A profile file written by v0.10 still carries its own (different) audio section.
        File.WriteAllText(Path.Combine(dir, "Legacy.json"), """
            { "schemaVersion": 3, "name": "Legacy", "experience": { "masterIntensity": 0.9,
              "audio": { "enabled": false, "mode": "EffectsOnly", "masterVolume": 0.05, "mix": { "musicVolume": 0.1, "ambientVolume": 0.9 } } } }
            """);
        var s = WithUserAudio();
        var before = AudioJson(s);
        foreach (var p in pm.GetAll())
        {
            s.ApplyVisualProfile(p.Name, p.Experience);
            Assert.Equal(before, AudioJson(s));
            Assert.Null(s.Experience.LegacyAudio);
        }
        Assert.Equal(0.9, pm.Find("Legacy")!.Experience.MasterIntensity); // the visual part of the old file still applies
        var legacy = pm.Find("Legacy")!;
        s.ApplyVisualProfile(legacy.Name, legacy.Experience);
        Assert.Equal(0.9, s.Experience.MasterIntensity);
        Assert.Equal(before, AudioJson(s));
    }

    [Fact]
    public void UserAdjustedVolumes_SurviveProfileChanges_85And20()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Profiles(d.Path);
        var s = new AppSettings();
        s.Audio.Mix.MusicVolume = 0.85;
        s.Audio.Mix.AmbientVolume = 0.20;
        foreach (var p in pm.GetBuiltIns()) s.ApplyVisualProfile(p.Name, p.Experience);
        Assert.Equal(0.85, s.Audio.Mix.MusicVolume);
        Assert.Equal(0.20, s.Audio.Mix.AmbientVolume);
    }

    [Fact]
    public void SavedProfiles_ContainNoAudio_AndCloneDropsLegacyAudio()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Profiles(d.Path);
        var e = CreativeProfiles.Blank(_registry);
        e.LegacyAudio = new GlobalAudioSettings { Enabled = true };
        Assert.Null(e.Clone().LegacyAudio);
        pm.Save("Visual", "", e);
        var json = File.ReadAllText(Path.Combine(d.Path, "Visual.json"));
        Assert.DoesNotContain("\"audio\"", json);
        Assert.DoesNotContain("musicVolume", json);
        var settingsJson = SettingsStore.Serialize(new AppSettings());
        Assert.DoesNotContain("\"music\":", settingsJson.Replace(" ", ""));   // player state lives under audio.player now
        Assert.Contains("\"audio\"", settingsJson);
    }

    [Fact]
    public void Migration_Schema4_MovesActiveAudioToGlobal_AndBacksUpFirst()
    {
        using var d = new TestHelpers.TempDir();
        var profilesDir = Path.Combine(d.Path, "profiles");
        Directory.CreateDirectory(profilesDir);
        File.WriteAllText(Path.Combine(profilesDir, "Old.json"), """{ "schemaVersion": 3, "name": "Old", "experience": { "audio": { "enabled": false } } }""");
        var path = Path.Combine(d.Path, "settings.json");
        var v4 = """
            { "schemaVersion": 4, "activeProfile": "HIGH",
              "experience": { "masterIntensity": 0.7, "audio": { "enabled": true, "mode": "Hybrid", "masterVolume": 0.33,
                  "mix": { "musicVolume": 0.8, "ambientVolume": 0.25, "effectsVolume": 0.9 },
                  "distortion": { "enabled": true, "strength": 0.7, "timeDilation": "PitchPreserving" } } },
              "global": { "audioOutput": { "deviceId": "dev-1", "bufferMs": 60 },
                          "music": { "lastPlaylist": "Gym", "lastTrackIndex": 3, "shuffle": true },
                          "ambientTracks": { "replacements": ["", "x.mp3", "", "", ""] } } }
            """;
        File.WriteAllText(path, v4);
        var store = new SettingsStore(path, profilesDir);
        var s = store.Load();

        Assert.NotNull(store.LastMigration);
        Assert.Equal(4, store.LastMigration!.FromSchema);
        Assert.Equal(v4, File.ReadAllText(store.LastMigration.SettingsBackup!));          // exact copy before anything changed
        Assert.True(File.Exists(Path.Combine(store.LastMigration.ProfilesBackup!, "Old.json")));
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.True(s.Audio.Enabled);
        Assert.Equal(AudioMode.Hybrid, s.Audio.Mode);
        Assert.Equal(0.33, s.Audio.MasterVolume);
        Assert.Equal(0.8, s.Audio.Mix.MusicVolume);
        Assert.Equal(0.25, s.Audio.Mix.AmbientVolume);
        Assert.Equal(0.9, s.Audio.Mix.EffectsVolume);                                    // stored values win over new defaults
        Assert.Equal(TimeDilationMode.PitchPreserving, s.Audio.Distortion.TimeDilation);
        Assert.Equal(0.5, s.Audio.Distortion.Frequency);                                 // new field → default
        Assert.Equal("dev-1", s.Audio.Output.DeviceId);
        Assert.Equal(60, s.Audio.Output.BufferMs);
        Assert.Equal("Gym", s.Audio.Player.LastPlaylist);
        Assert.Equal(3, s.Audio.Player.LastTrackIndex);
        Assert.Equal("x.mp3", s.Audio.AmbientTracks.Replacements[1]);
        Assert.Equal(0.7, s.Experience.MasterIntensity);
        Assert.Null(s.Experience.LegacyAudio);

        store.Save(s);
        var written = File.ReadAllText(path);
        Assert.DoesNotContain("audioOutput", written);
        Assert.DoesNotContain("\"music\": {", written);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(written, "\"ambientTracks\""));     // only under audio
        var again = new SettingsStore(path, profilesDir);
        var s2 = again.Load();
        Assert.Null(again.LastMigration);                                                // current file: no second migration
        Assert.Equal(0.8, s2.Audio.Mix.MusicVolume);
        Assert.Equal("Gym", s2.Audio.Player.LastPlaylist);
    }

    [Fact]
    public void Migration_Schema1File_GetsGlobalAudioFromItsExperience()
    {
        var s = SettingsStore.Deserialize("""{ "schemaVersion": 1, "experience": { "audio": { "enabled": true, "masterVolume": 0.6 } } }""");
        Assert.True(s.Audio.Enabled);
        Assert.Equal(0.6, s.Audio.MasterVolume);
        Assert.Equal(AudioMode.EffectsOnly, s.Audio.Mode);
    }

    [Fact]
    public void V5File_StrayExperienceAudio_IsIgnored()
    {
        var s = SettingsStore.Deserialize("""
            { "schemaVersion": 5, "audio": { "enabled": true, "mix": { "musicVolume": 0.66 } },
              "experience": { "audio": { "enabled": false, "mix": { "musicVolume": 0.1 } } } }
            """);
        Assert.True(s.Audio.Enabled);
        Assert.Equal(0.66, s.Audio.Mix.MusicVolume);
        Assert.Null(s.Experience.LegacyAudio);
    }

    [Fact]
    public void CorruptSettings_AreBackedUp_AndDefaultsLoad()
    {
        using var d = new TestHelpers.TempDir();
        var path = Path.Combine(d.Path, "settings.json");
        File.WriteAllText(path, "{ \"audio\": { \"enabled\": tru");
        var s = new SettingsStore(path).Load();
        Assert.False(s.Audio.Enabled);
        Assert.Single(Directory.GetFiles(d.Path, "settings.json.corrupt-*"));
    }

    [Fact]
    public void AudioMigrationReport_ListsDifferences()
    {
        var g = new GlobalAudioSettings { Enabled = true, Mode = AudioMode.Hybrid };
        var legacy = new GlobalAudioSettings { Enabled = false, Mode = AudioMode.Hybrid };
        legacy.Mix.MusicVolume = 0.2;
        var diff = AudioMigration.Differences(g, legacy);
        Assert.Contains(diff, x => x.StartsWith("audio enabled"));
        Assert.Contains(diff, x => x.StartsWith("music volume"));
        Assert.DoesNotContain(diff, x => x.StartsWith("mode"));
        Assert.Empty(AudioMigration.Differences(g, g.Clone()));
    }

    [Fact]
    public void Defaults_CustomMusicLeads_AmbienceUnderneath()
    {
        var a = new GlobalAudioSettings();
        Assert.Equal(0.75, a.Mix.MusicVolume);
        Assert.Equal(0.30, a.Mix.AmbientVolume);
        Assert.Equal(0.55, a.Mix.EffectsVolume);
        Assert.True(a.Mix.MusicVolume > a.Mix.AmbientVolume * 2);
        Assert.False(a.Enabled); // still off until the user opts in
    }

    [Fact]
    public void SimpleSwitches_ComposeTheMode()
    {
        var a = new GlobalAudioSettings { Mode = AudioMode.EffectsOnly };
        a.MusicOn = true;
        Assert.Equal(AudioMode.CustomMusic, a.Mode);
        a.AmbientOn = true;
        Assert.Equal(AudioMode.Hybrid, a.Mode);
        a.MusicOn = false;
        Assert.Equal(AudioMode.AdaptiveAmbience, a.Mode);
        a.AmbientOn = false;
        Assert.Equal(AudioMode.EffectsOnly, a.Mode);
    }

    [Fact]
    public void TakeoverStyles_KeepTheirOwnValues_WhenSwitchingStyles()
    {
        var t = new MusicTakeoverSettings();
        t.Cinematic.SpotlightSeconds = 6;
        t.Style = TakeoverStyle.GlitchCut;
        t.Current.FadeOutSeconds = 0.2;
        t.Style = TakeoverStyle.Cinematic;
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(new AppSettings { Audio = new GlobalAudioSettings { Takeover = t } })).Audio.Takeover;
        Assert.Equal(6, back.Cinematic.SpotlightSeconds);
        Assert.Equal(0.2, back.GlitchCut.FadeOutSeconds);
        Assert.Equal(TakeoverStyle.Cinematic, back.Style);
        Assert.NotEqual(back.Cinematic.TotalSeconds, back.TotalBreakdown.TotalSeconds);
    }
}
