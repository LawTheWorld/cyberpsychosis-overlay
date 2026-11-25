using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Util;

namespace Cyberpsychosis.Core.Effects;

public enum EffectCategory
{
    WindowGlitches,
    ScreenDistortion,
    DigitalInterference,
    NeuralHallucinations,
    CyberpsychosisEpisodes,
    HudCorruption,
}

public static class EffectCategoryNames
{
    public static string DisplayName(this EffectCategory c) => c switch
    {
        EffectCategory.WindowGlitches => "Window Glitches",
        EffectCategory.ScreenDistortion => "Screen Distortion",
        EffectCategory.DigitalInterference => "Digital Interference",
        EffectCategory.NeuralHallucinations => "Neural Hallucinations",
        EffectCategory.CyberpsychosisEpisodes => "Cyberpsychosis Episodes",
        EffectCategory.HudCorruption => "HUD Corruption",
        _ => c.ToString(),
    };
}

public enum ParameterKind { Slider, Color, Choice }

/// <summary>Well-known parameter keys shared by most effects.</summary>
public static class ParamKeys
{
    public const string Strength = "strength";
    public const string Frequency = "frequency";
    public const string Duration = "duration";
    public const string Cooldown = "cooldown";
    public const string Opacity = "opacity";
    public const string Speed = "speed";
    public const string PrimaryColor = "primary";
    public const string SecondaryColor = "secondary";
}

/// <summary>Describes one user-adjustable control of an effect. The GUI is generated from these.</summary>
public sealed record ParameterDescriptor
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public ParameterKind Kind { get; init; } = ParameterKind.Slider;
    public double Min { get; init; }
    public double Max { get; init; } = 1;
    public double Default { get; init; }
    public double Step { get; init; } = 0.01;
    /// <summary>Display transform: shown value = stored value × DisplayScale.</summary>
    public double DisplayScale { get; init; } = 1;
    public string Unit { get; init; } = "";
    public string DisplayFormat { get; init; } = "0.##";
    public string? Description { get; init; }
    public string? DefaultColor { get; init; }
    public IReadOnlyList<string>? Choices { get; init; }
    /// <summary>Basic parameters are shown on the card; advanced ones in the expandable section.</summary>
    public bool Advanced { get; init; } = true;

    public double Clamp(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return Default;
        if (Kind == ParameterKind.Choice)
        {
            var max = (Choices?.Count ?? 1) - 1;
            return Math.Clamp(Math.Round(v), 0, Math.Max(0, max));
        }
        return Math.Clamp(v, Min, Max);
    }

    // ---- Common descriptor factories ----
    public static ParameterDescriptor StrengthParam(double def = 0.6) => new()
    {
        Key = ParamKeys.Strength, Label = "Strength", Default = def, DisplayScale = 100, Unit = "%", DisplayFormat = "0", Advanced = false,
        Description = "How pronounced the effect is. Multiplied by the master intensity.",
    };

    public static ParameterDescriptor FrequencyParam(double def, double max = 20) => new()
    {
        Key = ParamKeys.Frequency, Label = "Frequency", Min = 0, Max = max, Default = def, Step = 0.1, Unit = "/min", DisplayFormat = "0.0", Advanced = false,
        Description = "Average activations per minute at instability 50 and master frequency 100%.",
    };

    public static ParameterDescriptor DurationParam(double def, double min, double max) => new()
    {
        Key = ParamKeys.Duration, Label = "Duration", Min = min, Max = max, Default = def, Step = 0.1, Unit = "s", DisplayFormat = "0.0",
        Description = "How long one activation lasts.",
    };

    public static ParameterDescriptor CooldownParam(double def, double max = 120) => new()
    {
        Key = ParamKeys.Cooldown, Label = "Cooldown", Min = 0, Max = max, Default = def, Step = 0.5, Unit = "s", DisplayFormat = "0.0",
        Description = "Minimum delay between two activations of this effect.",
    };

    public static ParameterDescriptor OpacityParam(double def = 0.8) => new()
    {
        Key = ParamKeys.Opacity, Label = "Opacity", Default = def, DisplayScale = 100, Unit = "%", DisplayFormat = "0",
        Description = "Visibility of the effect. Large-area elements are additionally capped by the safety settings.",
    };

    public static ParameterDescriptor SpeedParam(double def = 1) => new()
    {
        Key = ParamKeys.Speed, Label = "Speed", Min = 0.1, Max = 3, Default = def, DisplayScale = 100, Unit = "%", DisplayFormat = "0",
        Description = "Animation speed multiplier.",
    };

    public static ParameterDescriptor ColorParam(string key, string label, string hex) => new()
    {
        Key = key, Label = label, Kind = ParameterKind.Color, DefaultColor = hex,
    };
}

/// <summary>Static description of an effect: identity, category and its controls.</summary>
public sealed class EffectMetadata
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required EffectCategory Category { get; init; }
    public required IReadOnlyList<ParameterDescriptor> Parameters { get; init; }
    /// <summary>
    /// Eligibility for fresh configurations. Policy: every effect is eligible by default (enabled does not mean
    /// continuously active — the scheduler decides frequency, timing and concurrency). Presets and saved profiles
    /// set their own values; a saved choice is never overwritten by this default.
    /// </summary>
    public bool DefaultEnabled { get; init; } = true;
    public bool SupportsSoundReview { get; init; }
    /// <summary>
    /// Shows apparent screen imagery and therefore takes the global frame source (live screen, custom image or
    /// procedural) or the effect's override in <c>Global.FrameSource.Overrides</c>. Procedural-only effects leave it false.
    /// </summary>
    public bool UsesFrameSource { get; init; }
    /// <summary>Covers a whole display; subject to the "allow screen-wide effects" safety switch.</summary>
    public bool ScreenWide { get; init; }
    /// <summary>The scheduler will not spawn this effect below this instability level (previews ignore it).</summary>
    public double MinInstability { get; init; }
    /// <summary>Relative selection weight when several effects are due at once.</summary>
    public double Weight { get; init; } = 1;
    /// <summary>Short code shown in the GUI, e.g. "B2".</summary>
    public string Code { get; init; } = "";

    public ParameterDescriptor? Find(string key)
    {
        foreach (var p in Parameters) if (p.Key == key) return p;
        return null;
    }

    public EffectSettings CreateDefaultSettings()
    {
        var s = new EffectSettings { Enabled = DefaultEnabled };
        foreach (var p in Parameters)
        {
            if (p.Kind == ParameterKind.Color) s.Colors[p.Key] = p.DefaultColor ?? "#FFFFFF";
            else s.Values[p.Key] = p.Default;
        }
        return s;
    }

    public double GetValue(EffectSettings? s, string key)
    {
        var p = Find(key);
        if (p is null) return 0;
        if (s is not null && s.Values.TryGetValue(key, out var v)) return p.Clamp(v);
        return p.Default;
    }

    public string GetColor(EffectSettings? s, string key)
    {
        var def = Find(key)?.DefaultColor ?? "#FFFFFF";
        if (s is not null && s.Colors.TryGetValue(key, out var hex) && ColorUtil.IsValidHex(hex)) return hex;
        return def;
    }

    /// <summary>Fills in missing keys, removes unknown keys and clamps values. Returns the same instance.</summary>
    public EffectSettings Normalize(EffectSettings s)
    {
        s.Values ??= new(StringComparer.Ordinal);
        s.Colors ??= new(StringComparer.Ordinal);
        var known = Parameters.Select(p => p.Key).ToHashSet();
        foreach (var k in s.Values.Keys.Where(k => !known.Contains(k)).ToList()) s.Values.Remove(k);
        foreach (var k in s.Colors.Keys.Where(k => !known.Contains(k)).ToList()) s.Colors.Remove(k);
        foreach (var p in Parameters)
        {
            if (p.Kind == ParameterKind.Color) s.Colors[p.Key] = GetColor(s, p.Key);
            else s.Values[p.Key] = GetValue(s, p.Key);
        }
        return s;
    }
}

public static class EffectMath
{
    /// <summary>
    /// Effective strength = configured strength × master intensity, clamped to 0..1.
    /// Disabled effects always resolve to zero.
    /// </summary>
    public static double EffectiveStrength(bool enabled, double configuredStrength, double masterIntensity)
        => enabled ? MathUtil.Clamp01(MathUtil.Clamp01(configuredStrength) * MathUtil.Clamp01(masterIntensity)) : 0;
}
