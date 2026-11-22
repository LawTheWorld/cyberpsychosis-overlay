namespace Cyberpsychosis.Effects.Engine;

/// <summary>
/// Marker for instances whose animation ignores <see cref="EffectEngine.TimeScale"/> (e.g. the Sandevistan
/// visual, which is what causes the slow-down). Lifetimes are wall-clock (<see cref="EffectInstance.Age"/>)
/// for every instance, so the time scale only changes how fast effects animate, never how long they last.
/// </summary>
public interface ITimeScaleExempt { }
