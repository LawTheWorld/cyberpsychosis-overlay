using System.Collections.Concurrent;
using System.Text;

namespace Cyberpsychosis.Core.Diagnostics;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>
/// Minimal thread-safe logger. Writes to a daily file under the logs directory (local only, never uploaded)
/// and keeps a ring buffer of recent lines for the diagnostics page.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly ConcurrentQueue<string> Recent = new();
    private static StreamWriter? _writer;
    private const int RecentCapacity = 300;

    public static event Action<string>? LineWritten;
    public static string? CurrentFile { get; private set; }

    public static void Initialize(string directory)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                CurrentFile = Path.Combine(directory, $"cyberpsychosis-{DateTime.Now:yyyyMMdd}.log");
                _writer?.Dispose();
                _writer = new StreamWriter(new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), Encoding.UTF8)
                { AutoFlush = true };
                foreach (var old in new DirectoryInfo(directory).GetFiles("cyberpsychosis-*.log")
                             .OrderByDescending(f => f.Name).Skip(7))
                {
                    try { old.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _writer = null; // keep running with in-memory logging only
            }
        }
    }

    public static void Debug(string msg) => Write(LogLevel.Debug, msg);
    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Warn(string msg) => Write(LogLevel.Warn, msg);
    public static void Error(string msg, Exception? ex = null) => Write(LogLevel.Error, ex is null ? msg : $"{msg}: {ex}");

    public static IReadOnlyList<string> GetRecent() => Recent.ToArray();

    public static void Write(LogLevel level, string msg)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{level.ToString().ToUpperInvariant(),-5}] [{Environment.CurrentManagedThreadId,3}] {msg}";
        Recent.Enqueue(line);
        while (Recent.Count > RecentCapacity && Recent.TryDequeue(out _)) { }
        lock (Gate)
        {
            try { _writer?.WriteLine(line); } catch (IOException) { } catch (ObjectDisposedException) { }
        }
        try { LineWritten?.Invoke(line); } catch { /* never let a listener break logging */ }
    }

    public static void Shutdown()
    {
        lock (Gate) { _writer?.Dispose(); _writer = null; }
    }
}
