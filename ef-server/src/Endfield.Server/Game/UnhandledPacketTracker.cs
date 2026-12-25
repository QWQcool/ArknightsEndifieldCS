using System.Collections.Concurrent;

namespace Endfield.Server.Game;

public sealed record UnhandledPacketStat(
    int MsgId,
    string MsgName,
    long Count,
    int LastPayloadBytes,
    string LastUid,
    DateTimeOffset FirstSeenUtc,
    DateTimeOffset LastSeenUtc);

public sealed record UnhandledPacketEvent(
    int MsgId,
    string MsgName,
    string Uid,
    int PayloadBytes,
    DateTimeOffset SeenUtc);

public sealed record UnhandledPacketSnapshot(
    long TotalUnhandledCount,
    int UniqueMsgTypes,
    IReadOnlyList<UnhandledPacketStat> ByMessage,
    IReadOnlyList<UnhandledPacketEvent> Recent);

public sealed class UnhandledPacketTracker
{
    public const int MaxRecentEvents = 100;

    private sealed class StatState(
        int msgId,
        string msgName,
        int lastPayloadBytes,
        string lastUid,
        DateTimeOffset now)
    {
        public int MsgId { get; } = msgId;
        public string MsgName { get; set; } = msgName;
        public long Count { get; set; } = 1;
        public int LastPayloadBytes { get; set; } = lastPayloadBytes;
        public string LastUid { get; set; } = lastUid;
        public DateTimeOffset FirstSeenUtc { get; } = now;
        public DateTimeOffset LastSeenUtc { get; set; } = now;

        public UnhandledPacketStat ToSnapshot() =>
            new(MsgId, MsgName, Count, LastPayloadBytes, LastUid, FirstSeenUtc, LastSeenUtc);
    }

    private readonly Lock _sync = new();
    private readonly ConcurrentDictionary<int, StatState> _stats = new();
    private readonly UnhandledPacketEvent[] _recent = new UnhandledPacketEvent[MaxRecentEvents];
    private int _recentWriteIndex;
    private int _recentCount;
    private long _totalUnhandledCount;

    public void Record(int msgId, string msgName, string uid, int payloadBytes)
    {
        var safeName = msgName ?? string.Empty;
        var safeUid = uid ?? string.Empty;
        var safeBytes = Math.Max(0, payloadBytes);
        var now = DateTimeOffset.UtcNow;

        lock (_sync)
        {
            _totalUnhandledCount++;

            if (_stats.TryGetValue(msgId, out var state))
            {
                if (!string.IsNullOrEmpty(safeName))
                    state.MsgName = safeName;
                state.Count++;
                state.LastPayloadBytes = safeBytes;
                state.LastUid = safeUid;
                state.LastSeenUtc = now;
            }
            else
            {
                _stats[msgId] = new StatState(msgId, safeName, safeBytes, safeUid, now);
            }

            _recent[_recentWriteIndex] = new UnhandledPacketEvent(msgId, safeName, safeUid, safeBytes, now);
            _recentWriteIndex = (_recentWriteIndex + 1) % MaxRecentEvents;
            if (_recentCount < MaxRecentEvents)
                _recentCount++;
        }
    }

    public UnhandledPacketSnapshot GetSnapshot(int topLimit = 100, int recentLimit = 50)
    {
        var takeStats = Math.Max(0, topLimit);
        var takeRecent = Math.Clamp(recentLimit, 0, MaxRecentEvents);

        lock (_sync)
        {
            var uniqueCount = _stats.Count;

            List<UnhandledPacketStat> byMessage = takeStats == 0 || uniqueCount == 0
                ? []
                : _stats.Values
                    .OrderByDescending(static s => s.Count)
                    .ThenByDescending(static s => s.LastSeenUtc)
                    .ThenBy(static s => s.MsgId)
                    .Take(takeStats)
                    .Select(static s => s.ToSnapshot())
                    .ToList();

            var actualRecent = Math.Min(takeRecent, _recentCount);
            List<UnhandledPacketEvent> recent = actualRecent == 0
                ? []
                : new List<UnhandledPacketEvent>(actualRecent);

            for (var i = 0; i < actualRecent; i++)
            {
                var idx = (_recentWriteIndex - 1 - i + MaxRecentEvents) % MaxRecentEvents;
                recent.Add(_recent[idx]);
            }

            return new UnhandledPacketSnapshot(_totalUnhandledCount, uniqueCount, byMessage, recent);
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _totalUnhandledCount = 0;
            _stats.Clear();
            Array.Clear(_recent);
            _recentWriteIndex = 0;
            _recentCount = 0;
        }
    }
}
