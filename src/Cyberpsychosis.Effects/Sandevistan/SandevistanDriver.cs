using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Sandevistan;

/// <summary>
/// Render-thread glue between <see cref="SandevistanController"/> and <see cref="EffectEngine"/>.
/// Call <see cref="Update"/> once per render tick, right after <c>engine.Update</c>, on the render thread.
/// <list type="bullet">
/// <item>Feeds the controller the timing from the Sandevistan effect card (live edits apply).</item>
/// <item>On a new engagement, spawns one visual per display through the engine, so the flash guard,
/// opacity caps, strength gate and <c>StopAll</c> apply exactly as for every other effect. Onsets the flash
/// guard defers are retried while the engagement is still activating/active.</item>
/// <item>If the engine removes a visual outright (emergency stop / <c>StopAll</c>), the controller is
/// emergency-stopped too, so nothing is ever respawned after a stop. If a visual is cancelled (session stop,
/// card disabled, screen-wide effects disabled) the engagement ends gracefully.</item>
/// </list>
/// Allocation-free per tick after warm-up.
/// </summary>
public sealed class SandevistanDriver
{
    private readonly SandevistanController _controller;
    private readonly EffectEngine _engine;
    private readonly SandevistanEffect _definition;
    private readonly List<SandevistanEffect.Instance> _live = new(8);
    private readonly List<string> _pending = new(8);
    private int _spawnedGeneration = -1;

    public SandevistanDriver(SandevistanController controller, EffectEngine engine, EffectRegistry registry)
    {
        _controller = controller;
        _engine = engine;
        _definition = registry.Find(SandevistanEffect.Id) as SandevistanEffect
                      ?? throw new InvalidOperationException("The Sandevistan effect is not registered.");
    }

    /// <summary>Number of visuals currently alive (one per display while engaged).</summary>
    public int LiveVisuals => _live.Count;
    /// <summary>Displays whose visual is waiting for the flash guard.</summary>
    public int PendingVisuals => _pending.Count;

    public void Update(IReadOnlyList<DisplaySurface> surfaces)
    {
        var config = _engine.Config;
        if (config.Effects.TryGetValue(SandevistanEffect.Id, out var cfg))
        {
            var timing = SandevistanEffect.TimingFrom(cfg);
            // A screen-wide effect is unavailable while screen-wide effects are disabled for safety.
            if (!config.AllowScreenWide) timing = timing with { Enabled = false };
            _controller.Configure(timing);
        }

        ReapVanished(surfaces);

        var snap = _controller.Snapshot;
        // Other effects animate slower while engaged (purely visual; 1 when idle, paused or after a stop).
        _engine.TimeScale = snap.TimeScale;
        if (!snap.IsEngaged)
        {
            _pending.Clear();
            return;
        }

        if (snap.Generation != _spawnedGeneration)
        {
            _spawnedGeneration = snap.Generation;
            _pending.Clear();
            if (snap.Phase is SandevistanPhase.Activating or SandevistanPhase.Active)
                for (var i = 0; i < surfaces.Count; i++) _pending.Add(surfaces[i].DeviceName);
        }

        if (_pending.Count == 0) return;
        if (snap.Phase is not (SandevistanPhase.Activating or SandevistanPhase.Active))
        {
            _pending.Clear(); // too late to start a visual (paused or collapsing)
            return;
        }

        for (var p = _pending.Count - 1; p >= 0; p--)
        {
            var surface = Find(surfaces, _pending[p]);
            if (surface is null) { _pending.RemoveAt(p); continue; }
            if (_engine.Spawn(_definition, surface) is not SandevistanEffect.Instance inst) continue; // flash guard: retry next tick
            inst.Attach(_controller, snap.Generation);
            _live.Add(inst);
            _pending.RemoveAt(p);
        }
    }

    private void ReapVanished(IReadOnlyList<DisplaySurface> surfaces)
    {
        for (var i = _live.Count - 1; i >= 0; i--)
        {
            var inst = _live[i];
            var stillRunning = Contains(_engine.Instances, inst);
            if (stillRunning && !inst.Cancelled) continue;
            if (!stillRunning) _live.RemoveAt(i);
            if (inst.EndedByController) continue;                             // normal end of engagement
            if (inst.Generation != _controller.Snapshot.Generation) continue; // stale
            if (Find(surfaces, inst.Surface.DeviceName) is null) continue;    // display went away
            // Cancelled by the engine (session stop, card disabled, screen-wide switch): it is already fading
            // out on its own, so end the engagement without a second collapse animation.
            if (inst.Cancelled) _controller.EndWithoutCollapse();
            else _controller.EmergencyStop();                                 // removed outright: StopAll / emergency stop
        }
    }

    private static bool Contains(IReadOnlyList<EffectInstance> list, EffectInstance inst)
    {
        for (var i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], inst)) return true;
        return false;
    }

    private static DisplaySurface? Find(IReadOnlyList<DisplaySurface> surfaces, string device)
    {
        for (var i = 0; i < surfaces.Count; i++) if (surfaces[i].DeviceName == device) return surfaces[i];
        return null;
    }
}
