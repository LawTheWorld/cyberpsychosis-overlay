using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Effects.Library;

namespace Cyberpsychosis.Effects.Engine;

/// <summary>Holds every registered effect definition. The GUI and presets are generated from this list.</summary>
public sealed class EffectRegistry
{
    private readonly List<EffectDefinition> _all = new();
    private readonly Dictionary<string, EffectDefinition> _byId = new(StringComparer.Ordinal);

    public IReadOnlyList<EffectDefinition> All => _all;

    public void Register(EffectDefinition def)
    {
        if (!_byId.TryAdd(def.Metadata.Id, def))
            throw new InvalidOperationException($"Duplicate effect id '{def.Metadata.Id}'.");
        _all.Add(def);
    }

    public EffectDefinition? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Ensures every registered effect has a complete, clamped settings entry; drops unknown ids.</summary>
    public void NormalizeExperience(ExperienceSettings exp)
    {
        foreach (var unknown in exp.Effects.Keys.Where(k => !_byId.ContainsKey(k)).ToList())
            exp.Effects.Remove(unknown);
        foreach (var def in _all)
        {
            if (!exp.Effects.TryGetValue(def.Metadata.Id, out var s) || s is null)
                exp.Effects[def.Metadata.Id] = def.Metadata.CreateDefaultSettings();
            else
                def.Metadata.Normalize(s);
        }
    }

    /// <summary>Registry with every implemented effect.</summary>
    public static EffectRegistry CreateDefault()
    {
        var r = new EffectRegistry();
        // Phase 3 core glitches first (they lead the Effects Library).
        r.Register(new RgbDesyncEffect());
        r.Register(new BlockCorruptionEffect());
        r.Register(new WindowFragmentationEffect());
        r.Register(new GhostFramesEffect());
        r.Register(new HudCorruptionEffect());
        r.Register(new BorderInstabilityEffect());
        r.Register(new WarningStormEffect());
        r.Register(new DigitalNoiseEffect());
        r.Register(new DataTearingEffect());
        r.Register(new ScanlineDisruptionEffect());
        r.Register(new CorruptedGridEffect());
        r.Register(new NeuralPulseEffect());
        r.Register(new PeripheralInterferenceEffect());
        Advanced.AdvancedEffects.RegisterAll(r); // Session B: Sandevistan + advanced effects
        return r;
    }
}
