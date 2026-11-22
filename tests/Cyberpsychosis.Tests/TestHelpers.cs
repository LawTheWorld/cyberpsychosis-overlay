using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Core.Util;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Presets;

namespace Cyberpsychosis.Tests;

internal static class TestHelpers
{
    public static readonly DisplaySurface Primary = new(0, @"\\.\DISPLAY1", new RectF(0, 0, 1920, 1080), true, 1f);
    public static readonly DisplaySurface Secondary = new(1, @"\\.\DISPLAY2", new RectF(1920, 0, 2560, 1440), false, 1.25f);
    public static readonly IReadOnlyList<DisplaySurface> OneDisplay = [Primary];
    public static readonly IReadOnlyList<DisplaySurface> TwoDisplays = [Primary, Secondary];

    public static AppSettings DefaultSettings(EffectRegistry registry)
    {
        var s = new AppSettings { Experience = BuiltInPresets.DefaultExperience(registry) };
        registry.NormalizeExperience(s.Experience);
        return s;
    }

    public static EffectEngine Engine(EffectRegistry registry, AppSettings settings, int seed = 1234)
        => new(registry, EngineConfig.Build(settings, registry), new SeededRandom(seed));

    /// <summary>Runs the engine for the given simulated time at a fixed step.</summary>
    public static void Run(EffectEngine engine, double seconds, IReadOnlyList<DisplaySurface>? surfaces = null, double step = 1 / 60.0, Action? perFrame = null)
    {
        var n = (int)Math.Ceiling(seconds / step);
        for (var i = 0; i < n; i++)
        {
            engine.Update(step, surfaces ?? OneDisplay);
            perFrame?.Invoke();
        }
    }

    /// <summary>
    /// Bytes allocated on this thread by <paramref name="window"/>, as the minimum over several runs. A real
    /// per-frame allocation shows up in every window; one-off runtime allocations (tiered JIT, first-use
    /// caches) only in some, so the minimum isolates the code under test.
    /// </summary>
    public static long MinAllocated(Action window, int windows = 3)
    {
        var min = long.MaxValue;
        for (var i = 0; i < windows; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            window();
            min = Math.Min(min, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return min;
    }

    public sealed class TempDir : IDisposable
    {
        public TempDir() { Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cyberpsychosis-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path); }
        public string Path { get; }
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    }
}
