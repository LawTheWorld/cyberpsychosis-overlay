namespace Cyberpsychosis.Core.Rendering;

/// <summary>Owns the captures for one generation of display targets. A partial rebuild
/// releases everything before the caller can lift window-wide protection.</summary>
public sealed class DisplayCaptureSet<T> : IDisposable where T : class, IDisposable
{
    private readonly Dictionary<string, T> _captures = new(StringComparer.Ordinal);
    public int Count => _captures.Count;
    public Dictionary<string, T>.ValueCollection Values => _captures.Values;
    public bool TryGetValue(string display, out T? capture) => _captures.TryGetValue(display, out capture);

    public bool Rebuild<TTarget>(IReadOnlyList<TTarget> targets, Func<TTarget, string> name,
        Func<TTarget, T> create, Func<T, bool> hasVerifiedFilter)
    {
        Dispose();
        try
        {
            foreach (var target in targets)
            {
                var key = name(target);
                if (_captures.ContainsKey(key)) throw new InvalidOperationException("Duplicate display target.");
                _captures.Add(key, create(target));
            }
            return Count > 0 && Values.All(hasVerifiedFilter);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        foreach (var capture in Values) capture.Dispose();
        _captures.Clear();
    }
}
