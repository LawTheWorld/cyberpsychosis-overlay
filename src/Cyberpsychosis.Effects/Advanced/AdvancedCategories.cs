using Cyberpsychosis.Core.Effects;

namespace Cyberpsychosis.Effects.Advanced;

/// <summary>
/// Category lookups by name, so Session B's effects compile against both the baseline enum and Session A's
/// renamed one (A renamed <c>DesktopInterference</c> → <c>DigitalInterference</c> and
/// <c>HudEffects</c> → <c>HudCorruption</c> in 10b8e7e). Resolved once at type initialisation.
/// After the merge these can be replaced by the enum members directly.
/// </summary>
internal static class AdvancedCategories
{
    /// <summary>Desktop/digital interference (baseline "DesktopInterference", Session A "DigitalInterference").</summary>
    public static readonly EffectCategory Interference = Resolve("DigitalInterference", "DesktopInterference");

    /// <summary>HUD effects (baseline "HudEffects", Session A "HudCorruption").</summary>
    public static readonly EffectCategory Hud = Resolve("HudCorruption", "HudEffects");

    private static EffectCategory Resolve(params string[] names)
    {
        foreach (var n in names)
            if (Enum.TryParse<EffectCategory>(n, out var c)) return c;
        return EffectCategory.ScreenDistortion; // never expected; keeps the effect usable
    }
}
