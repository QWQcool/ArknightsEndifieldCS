using System.Collections.Concurrent;

namespace Endfield.Server.Game;

public sealed class ActiveDungeonInstance
{
    public string GameId { get; set; } = "";
    public string GameInstId { get; set; } = "";
    public long GameUniqueId { get; set; }
    public bool IsTrain { get; set; }
    public long EnterTs { get; set; }
    public long ChallengeStartTs { get; set; }
    public long ChallengeExpireTs { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsPass { get; set; }
    public int PassTime { get; set; }
}

/// <summary>
/// Unified runtime registry of active dungeon and training dungeon sessions per player UID.
/// </summary>
public sealed class ActiveDungeonRegistry
{
    private readonly ConcurrentDictionary<string, ActiveDungeonInstance> _sessions =
        new(StringComparer.OrdinalIgnoreCase);

    public void Set(string uid, ActiveDungeonInstance instance) => _sessions[uid] = instance;

    public bool TryGet(string uid, out ActiveDungeonInstance? instance) => _sessions.TryGetValue(uid, out instance);

    public ActiveDungeonInstance GetOrAdd(string uid, Func<string, ActiveDungeonInstance> factory) =>
        _sessions.GetOrAdd(uid, factory);

    public bool TryRemove(string uid, out ActiveDungeonInstance? instance) =>
        _sessions.TryRemove(uid, out instance);
}
