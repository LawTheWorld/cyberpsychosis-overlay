using System.Text.Json;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Profiles;
using Cyberpsychosis.Core.Safety;
using Cyberpsychosis.Core.Settings;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;

namespace Cyberpsychosis.Tests;

/// <summary>Profile library: official vs creative templates, custom files, versioning, validation.</summary>
public class ProfileStudioTests
{
    private readonly EffectRegistry _registry = EffectRegistry.CreateDefault();

    private ProfileManager Create(string dir) => new(dir,
        () => BuiltInPresets.Create(_registry).Concat(CreativeProfiles.Create(_registry)).ToList(), _registry.NormalizeExperience);

    [Fact]
    public void Library_HasExactlyFourOfficialTiers_AndSevenCreative()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        Assert.Equal(BuiltInPresets.Names, pm.GetOfficial().Select(p => p.Name));
        Assert.Equal(CreativeProfiles.Names, pm.GetCreative().Select(p => p.Name));
        Assert.All(pm.GetBuiltIns(), p => Assert.True(p.BuiltIn));
    }

    [Fact]
    public void OfficialTiers_AreUnaffectedByCreativeProfiles()
    {
        var a = BuiltInPresets.Create(_registry);
        var b = BuiltInPresets.Create(_registry);
        CreativeProfiles.Create(_registry);
        for (var i = 0; i < a.Count; i++)
            Assert.Equal(JsonSerializer.Serialize(a[i].Experience, JsonDefaults.Options), JsonSerializer.Serialize(b[i].Experience, JsonDefaults.Options));
    }

    [Fact]
    public void CreativeProfiles_AreProtected_LikeOfficial()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        Assert.Throws<ProfileException>(() => pm.Save("Ghost Protocol", "", new ExperienceSettings()));
        Assert.Throws<ProfileException>(() => pm.Delete("custom"));
        Assert.Throws<ProfileException>(() => pm.Rename("Unstable Chrome", "X"));
    }

    [Fact]
    public void CreativeProfiles_AreDistinct_UseRegisteredEffects_AndStayWithinSafetyLimits()
    {
        var all = CreativeProfiles.Create(_registry);
        var signatures = new HashSet<string>();
        foreach (var p in all)
        {
            var enabled = p.Experience.Effects.Where(e => e.Value.Enabled).Select(e => e.Key).OrderBy(x => x).ToArray();
            Assert.All(enabled, id => Assert.NotNull(_registry.Find(id)));
            Assert.True(signatures.Add(string.Join(",", enabled) + p.Experience.Instability.Mode), $"{p.Name} duplicates another profile's mix");
            // Values were clamped into each parameter's range.
            foreach (var (id, s) in p.Experience.Effects)
                foreach (var (k, v) in s.Values)
                    if (_registry.Find(id)!.Metadata.Find(k) is { Kind: not ParameterKind.Choice } meta) Assert.True(v >= meta.Min && v <= meta.Max, $"{p.Name}/{id}/{k}={v} not in [{meta.Min},{meta.Max}]");
            var cfg = EngineConfig.Build(new AppSettings { Experience = p.Experience }, _registry);
            Assert.InRange(cfg.MaxSimultaneous, 1, 16);
            Assert.True(cfg.MaxFlashesPerSecond <= FlashGuard.HardMaxPerSecond);
        }
        Assert.Equal(all.Count, signatures.Count);
    }

    [Fact]
    public void ThemedProfiles_MatchTheirBrief()
    {
        var p = CreativeProfiles.Create(_registry).ToDictionary(x => x.Name);
        Assert.True(p[CreativeProfiles.SandevistanOverdrive].Experience.Effects["sandevistan"].Enabled);
        Assert.True(p[CreativeProfiles.NeuralBreakdown].Experience.Events.Pacing); // escalation → sudden stabilisation
        Assert.Equal(InstabilityMode.Progressive, p[CreativeProfiles.NeuralBreakdown].Experience.Instability.Mode);
        Assert.Equal(InstabilityMode.Randomized, p[CreativeProfiles.UnstableChrome].Experience.Instability.Mode);
        Assert.True(p[CreativeProfiles.UnstableChrome].Experience.Instability.RandomChangeSeconds <= 15);
        Assert.True(p[CreativeProfiles.GhostProtocol].Experience.MasterIntensity < p[CreativeProfiles.OpticalFailure].Experience.MasterIntensity);
        Assert.True(p[CreativeProfiles.BlackoutProtocol].Experience.Effects["signal-decay"].Enabled);
        var blank = p[CreativeProfiles.Custom].Experience;
        Assert.All(blank.Effects.Values, e => Assert.False(e.Enabled));
        Assert.False(blank.Events.Enabled);
        Assert.False(blank.Episodes.Enabled);
    }

    [Fact]
    public void Save_WritesVersionedFile_WithBasedOnAndTimestamp_AndRoundTrips()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        var exp = CreativeProfiles.Blank(_registry);
        exp.MasterIntensity = 0.33;
        exp.Episodes.Enabled = true;
        pm.Save("Mine", "desc", exp, CreativeProfiles.Custom);
        var json = File.ReadAllText(Path.Combine(d.Path, "Mine.json"));
        Assert.Contains($"\"schemaVersion\": {Profile.CurrentSchemaVersion}", json);
        var back = pm.Find("Mine")!;
        Assert.Equal(ProfileKind.Custom, back.Kind);
        Assert.Equal(CreativeProfiles.Custom, back.BasedOn);
        Assert.NotNull(back.SavedUtc);
        Assert.Equal(0.33, back.Experience.MasterIntensity);
        Assert.True(back.Experience.Episodes.Enabled);
        Assert.Null(back.Experience.LegacyAudio); // profiles are visual only
        Assert.DoesNotContain("\"audio\"", json);
        // Overwriting keeps BasedOn when not supplied.
        pm.Save("Mine", "desc", exp);
        Assert.Equal(CreativeProfiles.Custom, pm.Find("Mine")!.BasedOn);
    }

    [Fact]
    public void SchemaV1File_LoadsWithDefaultsForNewFields()
    {
        using var d = new TestHelpers.TempDir();
        File.WriteAllText(Path.Combine(d.Path, "Old.json"), """{"name":"Old","description":"v1","experience":{"masterIntensity":0.7}}""");
        var p = Create(d.Path).Find("Old")!;
        Assert.Equal(Profile.CurrentSchemaVersion, p.SchemaVersion);
        Assert.Equal(0.7, p.Experience.MasterIntensity);
        Assert.False(p.Experience.Episodes.Enabled);
        Assert.Equal(_registry.All.Count, p.Experience.Effects.Count); // normalised: every effect present
    }

    [Fact]
    public void Duplicate_OfBuiltIn_RecordsTemplate_AndIsEditable()
    {
        using var d = new TestHelpers.TempDir();
        var pm = Create(d.Path);
        var copy = pm.Duplicate(CreativeProfiles.GhostProtocol);
        Assert.False(copy.BuiltIn);
        Assert.Equal(CreativeProfiles.GhostProtocol, copy.BasedOn);
        pm.Rename(copy.Name, "Haunted");
        Assert.NotNull(pm.Find("Haunted"));
    }

    [Fact]
    public void UserFileNamedLikeABuiltIn_IsRescuedNotHidden()
    {
        using var d = new TestHelpers.TempDir();
        File.WriteAllText(Path.Combine(d.Path, "Ghost Protocol.json"),
            """{"name":"Ghost Protocol","description":"mine from before","experience":{"masterIntensity":0.21}}""");
        var pm = Create(d.Path);
        var users = pm.GetUserProfiles();
        var rescued = Assert.Single(users);
        Assert.Equal("Ghost Protocol (custom)", rescued.Name);
        Assert.Equal(0.21, rescued.Experience.MasterIntensity);
        Assert.True(File.Exists(Path.Combine(d.Path, "Ghost Protocol (custom).json")));
        Assert.False(File.Exists(Path.Combine(d.Path, "Ghost Protocol.json")));
        Assert.True(pm.Find("Ghost Protocol")!.BuiltIn);
    }

    [Theory]
    [InlineData("""{"foo":1}""")]
    [InlineData("""[1,2,3]""")]
    [InlineData("""{"name":"x","experience":5}""")]
    public void Import_RejectsJsonThatIsNotAProfile(string json)
    {
        using var d = new TestHelpers.TempDir();
        var src = Path.Combine(d.Path, "src");
        Directory.CreateDirectory(src);
        var f = Path.Combine(src, "x.json");
        File.WriteAllText(f, json);
        var pm = Create(Path.Combine(d.Path, "profiles"));
        Assert.Throws<ProfileException>(() => pm.Import(f));
        Assert.Empty(pm.GetUserProfiles());
    }

    [Fact]
    public void Import_RejectsOversizedFiles()
    {
        using var d = new TestHelpers.TempDir();
        var f = Path.Combine(d.Path, "big.json");
        File.WriteAllText(f, "{\"experience\":{},\"description\":\"" + new string('x', (int)ProfileManager.MaxFileBytes) + "\"}");
        var pm = Create(Path.Combine(d.Path, "profiles"));
        Assert.Throws<ProfileException>(() => pm.Import(f));
    }

    [Fact]
    public void CorruptFile_IsSkipped_ReportedAndLeftUntouched()
    {
        using var d = new TestHelpers.TempDir();
        var bad = Path.Combine(d.Path, "Broken.json");
        File.WriteAllText(bad, "{ this is not json");
        var pm = Create(d.Path);
        pm.Save("Good", "", CreativeProfiles.Blank(_registry));
        var users = pm.GetUserProfiles();
        Assert.Equal("Good", Assert.Single(users).Name);
        Assert.Contains(pm.LoadErrors, e => e.StartsWith("Broken.json"));
        Assert.Equal("{ this is not json", File.ReadAllText(bad));
    }

    [Fact]
    public void Import_NameCollisionWithBuiltIn_GetsSuffix()
    {
        using var d = new TestHelpers.TempDir();
        var f = Path.Combine(d.Path, "x.json");
        File.WriteAllText(f, """{"name":"CYBERPSYCHO","experience":{"masterIntensity":0.5}}""");
        var pm = Create(Path.Combine(d.Path, "profiles"));
        var p = pm.Import(f);
        Assert.NotEqual("CYBERPSYCHO", p.Name, StringComparer.OrdinalIgnoreCase);
        Assert.False(p.BuiltIn);
    }

    [Fact]
    public void LegacyCustomName_IsNoLongerMigratedToMedium()
    {
        Assert.Null(BuiltInPresets.MigrateLegacyName("Custom"));
        Assert.Equal(BuiltInPresets.Medium, BuiltInPresets.MigrateLegacyName("Neural Interference"));
    }

    [Fact]
    public void StartupAndAutoSaveSettings_RoundTrip_AndDefaultSafely()
    {
        var s = new AppSettings();
        Assert.Equal("", s.Global.General.StartupProfile);
        Assert.True(s.Global.General.AutoSaveCustomProfiles);
        s.Global.General.StartupProfile = "Mine";
        s.Global.General.AutoSaveCustomProfiles = false;
        var back = SettingsStore.Deserialize(SettingsStore.Serialize(s));
        Assert.Equal("Mine", back.Global.General.StartupProfile);
        Assert.False(back.Global.General.AutoSaveCustomProfiles);
        var old = SettingsStore.Deserialize("""{"schemaVersion":2,"global":{"general":{"closeToTray":true}}}""");
        Assert.Equal("", old.Global.General.StartupProfile);
        Assert.True(old.Global.General.AutoSaveCustomProfiles);
    }
}
