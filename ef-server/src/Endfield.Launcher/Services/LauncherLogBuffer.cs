using Endfield.Launcher.Core;

namespace Endfield.Launcher.Services;

public sealed class LauncherLogBuffer
{
    private readonly object _sync = new();
    private readonly LinkedList<LogEntry> _entries = new();
    private readonly int _capacity;
    private long _nextId;

    public event Action<LogEntry>? EntryAdded;

    public LauncherLogBuffer(int capacity = 500)
    {
        _capacity = Math.Max(50, capacity);
    }

    public LogEntry Append(string source, string level, string message)
    {
        var entry = new LogEntry
        {
            Id = Interlocked.Increment(ref _nextId),
            Timestamp = DateTime.Now.ToString("HH:mm:ss"),
            Level = NormalizeLevel(level),
            Source = string.IsNullOrWhiteSpace(source) ? "launcher" : source.Trim().ToLowerInvariant(),
            Message = message ?? "",
        };

        lock (_sync)
        {
            _entries.AddLast(entry);
            while (_entries.Count > _capacity)
                _entries.RemoveFirst();
        }

        EntryAdded?.Invoke(entry);
        return entry;
    }

    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_sync)
        {
            return _entries.ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }

    public static string InferLevelFromLine(string line, bool isStderr)
    {
        if (string.IsNullOrWhiteSpace(line))
            return isStderr ? "error" : "info";

        if (line.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("fail:", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("crit:", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase))
            return "error";

        if (line.Contains("[WARN]", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("warn:", StringComparison.OrdinalIgnoreCase))
            return "warn";

        if (isStderr)
            return "error";

        if (line.Contains("completed", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("installed!", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("restored cleanly", StringComparison.OrdinalIgnoreCase))
            return "ok";

        return "info";
    }

    private static string NormalizeLevel(string? level)
    {
        return (level ?? "info").Trim().ToLowerInvariant() switch
        {
            "warn" or "warning" => "warn",
            "error" or "err" or "fatal" => "error",
            "success" or "ok" => "ok",
            _ => "info",
        };
    }
}
