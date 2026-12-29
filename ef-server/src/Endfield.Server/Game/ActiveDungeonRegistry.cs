using System.Collections.Concurrent;

namespace Endfield.Server.Game;

public sealed class ActiveDungeonInstance
{
    public string GameId { get; set; } = "";
    public string GameInstId { get; set; } = "";
    public long GameUniqueId { get; set; }
    public long SessionGeneration { get; init; }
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

    public bool TryGetForSession(PlayerSessionContext ctx, out ActiveDungeonInstance? instance)
    {
        if (_sessions.TryGetValue(ctx.Uid, out var existing) && existing is not null)
        {
            var generationMatches = existing.SessionGeneration == 0 || existing.SessionGeneration == ctx.SessionGeneration;
            var savedDungeonId = ctx.Player.Dungeon.ActiveDungeonId;
            var gameIdMatches = string.IsNullOrEmpty(savedDungeonId) ||
                                string.Equals(existing.GameId, savedDungeonId, StringComparison.Ordinal);

            if (generationMatches && gameIdMatches)
            {
                instance = existing;
                return true;
            }

            // Stale runtime dungeon instance from a prior session generation or mismatched dungeon ID; evict atomically.
            ((ICollection<KeyValuePair<string, ActiveDungeonInstance>>)_sessions)
                .Remove(new KeyValuePair<string, ActiveDungeonInstance>(ctx.Uid, existing));
        }

        instance = null;
        return false;
    }

    public ActiveDungeonInstance GetOrAdd(string uid, Func<string, ActiveDungeonInstance> factory) =>
        _sessions.GetOrAdd(uid, factory);

    public bool TryRemove(string uid, out ActiveDungeonInstance? instance) =>
        _sessions.TryRemove(uid, out instance);

    public bool TryRemoveForGeneration(string uid, long sessionGeneration, out ActiveDungeonInstance? removed)
    {
        while (_sessions.TryGetValue(uid, out var existing) && existing is not null)
        {
            if (existing.SessionGeneration != 0 && existing.SessionGeneration != sessionGeneration)
            {
                removed = null;
                return false;
            }

            if (((ICollection<KeyValuePair<string, ActiveDungeonInstance>>)_sessions)
                .Remove(new KeyValuePair<string, ActiveDungeonInstance>(uid, existing)))
            {
                removed = existing;
                return true;
            }
        }

        removed = null;
        return false;
    }

    public Task OnPlayerDisconnectedAsync(PlayerSessionContext ctx)
    {
        TryRemoveForGeneration(ctx.Uid, ctx.SessionGeneration, out _);
        return Task.CompletedTask;
    }
}
