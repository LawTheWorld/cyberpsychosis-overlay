using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Episodes;

/// <summary>
/// Episode sink over the engine's stage API: cues spawn through <see cref="EffectEngine.SpawnStage"/>, so the
/// flash guard, opacity caps, hard instance cap and <c>StopAll</c> apply, and the per-cue strength scale and
/// duration are honoured. Not ready while the anomaly director owns the screen (event or recovery), so
/// episodes and director events never overlap. Render thread only.
/// </summary>
public sealed class EngineEpisodeSink : IEpisodeSink
{
    private readonly EffectEngine _engine;
    private readonly EffectRegistry _registry;
    private readonly List<EffectInstance> _spawned = new(EpisodeScheduler.MaxPlannedCues);

    public EngineEpisodeSink(EffectEngine engine, EffectRegistry registry)
    {
        _engine = engine;
        _registry = registry;
    }

    /// <summary>Hard cap on running instances while an episode fires (same idea as A's stage cap).</summary>
    public int InstanceCap => Math.Min(16, _engine.Config.MaxSimultaneous + 4);

    public bool Ready => _engine.SessionActive && !_engine.Paused
                         && _engine.Director.ActiveEvent is null && !_engine.Director.Recovering(_engine.Now);

    public bool IsAvailable(string effectId)
    {
        if (_registry.Find(effectId) is null) return false;
        if (!_engine.Config.Effects.TryGetValue(effectId, out var cfg)) return false;
        if (!cfg.Enabled || _engine.EffectiveStrengthOf(cfg) <= 0.001) return false;
        return !cfg.Metadata.ScreenWide || _engine.Config.AllowScreenWide;
    }

    public bool Spawn(string effectId, DisplaySurface surface, double strengthScale, double duration)
    {
        if (!IsAvailable(effectId) || strengthScale <= 0) return false;
        var running = 0;
        var list = _engine.Instances;
        for (var i = 0; i < list.Count; i++) if (!list[i].IsPreview && !list[i].Cancelled) running++;
        if (running >= InstanceCap) return false;
        var inst = _engine.SpawnStage(effectId, surface, strengthScale, duration > 0 ? duration : null, null, null);
        if (inst is null) return false;
        Prune();
        if (_spawned.Count < _spawned.Capacity) _spawned.Add(inst);
        return true;
    }

    public void Sandevistan(double duration) => _engine.EpisodeSandevistan(duration);

    public void AudioCue(string cueId) => _engine.EpisodeAudioCue(cueId);

    public void Stabilize()
    {
        foreach (var i in _spawned) i.Cancel();
        _spawned.Clear();
    }

    private void Prune()
    {
        for (var i = _spawned.Count - 1; i >= 0; i--)
            if (_spawned[i].IsFinished) _spawned.RemoveAt(i);
    }
}
