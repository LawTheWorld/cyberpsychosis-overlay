using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Effects.Advanced;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Tests;

public class CategoryCompatTests
{
    [Fact]
    public void SessionBCategories_ResolveToRealInterferenceAndHudCategories()
    {
        // Works on the baseline enum and on Session A's renamed enum (DigitalInterference / HudCorruption).
        var registry = EffectRegistry.CreateDefault();
        var interference = registry.Find(SignalDecayEffect.Id)!.Metadata.Category.ToString();
        var hud = registry.Find(PhantomDiagnosticsEffect.Id)!.Metadata.Category.ToString();
        Assert.Contains(interference, new[] { "DesktopInterference", "DigitalInterference" });
        Assert.Contains(hud, new[] { "HudEffects", "HudCorruption" });
        Assert.Contains(interference, Enum.GetNames<EffectCategory>());
    }
}
