namespace Cyberpsychosis.Core.Util;

/// <summary>Abstract random source so scheduling and effects can be made deterministic in tests.</summary>
public interface IRandomSource
{
    double NextDouble();
    int Next(int maxExclusive);
}

public sealed class SeededRandom : IRandomSource
{
    private readonly Random _random;
    public SeededRandom(int seed) { Seed = seed; _random = new Random(seed); }
    public SeededRandom() : this(Environment.TickCount ^ Guid.NewGuid().GetHashCode()) { }
    public int Seed { get; }
    public double NextDouble() => _random.NextDouble();
    public int Next(int maxExclusive) => maxExclusive <= 0 ? 0 : _random.Next(maxExclusive);
}

public static class RandomExtensions
{
    public static double Range(this IRandomSource r, double min, double max) => min + (max - min) * r.NextDouble();
    public static float RangeF(this IRandomSource r, double min, double max) => (float)r.Range(min, max);
    public static bool Chance(this IRandomSource r, double p) => r.NextDouble() < p;
    public static int Sign(this IRandomSource r) => r.NextDouble() < 0.5 ? -1 : 1;
    public static T Pick<T>(this IRandomSource r, IReadOnlyList<T> items) => items[r.Next(items.Count)];
}
