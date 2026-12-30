using System.Collections.Concurrent;
using Endfield.Server.Assets;
using Endfield.Server.Network;

namespace Endfield.Server.Game;

public sealed record DungeonSpawnedEnemy(
    ulong EntityId,
    string TemplateId,
    int Level,
    Vec3 Position,
    Vec3 Rotation,
    ulong BelongLevelScriptId = 0UL,
    uint BelongScriptSlotId = 0u);

public sealed class ActiveDungeonInstance
{
    private readonly object _stateLock = new();
    private readonly HashSet<ulong> _killedEnemyIds = [];
    private readonly IReadOnlyList<DungeonSpawnedEnemy> _spawnedEnemies = [];
    private readonly HashSet<ulong> _spawnedEnemyIds = [];

    private long _challengeStartTs;
    private long _challengeStartTsMs;
    private long _challengeExpireTs;
    private bool _isCompleted;
    private bool _isPass;
    private int _passTime;
    private bool _rewardsGranted;

    public string GameId { get; set; } = "";
    public string GameInstId { get; set; } = "";
    public long GameUniqueId { get; set; }
    public long SessionGeneration { get; init; }
    public int SceneNumId { get; set; }
    public bool IsTrain { get; set; }
    public long EnterTs { get; set; }
    public long EnterTsMs { get; set; }

    public IReadOnlyList<DungeonSpawnedEnemy> SpawnedEnemies
    {
        get => _spawnedEnemies;
        init
        {
            _spawnedEnemies = value is { Count: > 0 } ? value.ToArray() : [];
            _spawnedEnemyIds.Clear();
            foreach (var enemy in _spawnedEnemies)
                _spawnedEnemyIds.Add(enemy.EntityId);
        }
    }

    public long ChallengeStartTs
    {
        get { lock (_stateLock) return _challengeStartTs; }
        set { lock (_stateLock) _challengeStartTs = value; }
    }

    public long ChallengeStartTsMs
    {
        get { lock (_stateLock) return _challengeStartTsMs; }
        set { lock (_stateLock) _challengeStartTsMs = value; }
    }

    public long ChallengeExpireTs
    {
        get { lock (_stateLock) return _challengeExpireTs; }
        set { lock (_stateLock) _challengeExpireTs = value; }
    }

    public bool IsCompleted
    {
        get { lock (_stateLock) return _isCompleted; }
        set { lock (_stateLock) _isCompleted = value; }
    }

    public bool IsPass
    {
        get { lock (_stateLock) return _isPass; }
        set { lock (_stateLock) _isPass = value; }
    }

    public int PassTime
    {
        get { lock (_stateLock) return _passTime; }
        set { lock (_stateLock) _passTime = value; }
    }

    public bool RewardsGranted
    {
        get { lock (_stateLock) return _rewardsGranted; }
        set { lock (_stateLock) _rewardsGranted = value; }
    }

    public bool ContainsSpawnedEnemy(ulong entityId) => _spawnedEnemyIds.Contains(entityId);

    public bool IsSpawnedEnemyKilled(ulong entityId)
    {
        lock (_stateLock)
            return _killedEnemyIds.Contains(entityId);
    }

    public HashSet<ulong> GetKilledEnemyIdsSnapshot()
    {
        lock (_stateLock)
            return new HashSet<ulong>(_killedEnemyIds);
    }

    public List<DungeonSpawnedEnemy> GetAliveSpawnedEnemies()
    {
        lock (_stateLock)
        {
            if (_spawnedEnemies.Count == 0)
                return [];

            var alive = new List<DungeonSpawnedEnemy>(_spawnedEnemies.Count);
            foreach (var enemy in _spawnedEnemies)
            {
                if (!_killedEnemyIds.Contains(enemy.EntityId))
                    alive.Add(enemy);
            }
            return alive;
        }
    }

    public (bool WasDungeonEnemy, bool AllTargetsDead) TryMarkEnemyKilled(ulong entityId)
    {
        if (!_spawnedEnemyIds.Contains(entityId))
            return (false, false);

        lock (_stateLock)
        {
            _killedEnemyIds.Add(entityId);
            var allDead = _spawnedEnemyIds.Count > 0 && _killedEnemyIds.Count >= _spawnedEnemyIds.Count;
            return (true, allDead);
        }
    }

    public bool TryMarkCompleted(bool isPass, int passTime)
    {
        lock (_stateLock)
        {
            if (_isCompleted)
                return false;

            _isCompleted = true;
            _isPass = isPass;
            _passTime = passTime;
            return true;
        }
    }

    public bool TryMarkRewardsGranted()
    {
        lock (_stateLock)
        {
            if (_rewardsGranted)
                return false;

            _rewardsGranted = true;
            return true;
        }
    }

    public void StartChallenge(long startTs, long expireTs, long startTsMs = 0L)
    {
        lock (_stateLock)
        {
            _challengeStartTs = startTs;
            _challengeStartTsMs = startTsMs > 0L ? startTsMs : (startTs > 0L ? startTs * 1000L : 0L);
            _challengeExpireTs = expireTs;
        }
    }

    /// <summary>
    /// Computes elapsed pass time in milliseconds (clamped to [1_000, 3_600_000]), matching
    /// Endfield's Unity client <c>BaseSubGame.m_passTimeMs</c>.
    /// </summary>
    public int ComputeElapsedPassTimeMs(long nowMs)
    {
        long startMs;
        lock (_stateLock)
        {
            startMs = _challengeStartTsMs > 0L
                ? _challengeStartTsMs
                : (EnterTsMs > 0L
                    ? EnterTsMs
                    : (_challengeStartTs > 0L
                        ? _challengeStartTs * 1000L
                        : (EnterTs > 0L ? EnterTs * 1000L : 0L)));
        }

        if (startMs > 0L)
            return (int)Math.Clamp(nowMs - startMs, 1_000L, 3_600_000L);

        return 1_000;
    }

    public ActiveDungeonInstance CloneForRestart(
        long sessionGeneration,
        IReadOnlyList<DungeonSpawnedEnemy>? freshEnemies = null,
        long? restartTsSec = null,
        long? restartTsMs = null) =>
        new()
        {
            GameId = GameId,
            GameInstId = GameInstId,
            GameUniqueId = GameUniqueId,
            SessionGeneration = sessionGeneration,
            SceneNumId = SceneNumId,
            IsTrain = IsTrain,
            EnterTs = restartTsSec ?? EnterTs,
            EnterTsMs = restartTsMs ?? EnterTsMs,
            ChallengeStartTs = 0,
            ChallengeStartTsMs = 0,
            ChallengeExpireTs = 0,
            IsCompleted = false,
            IsPass = false,
            PassTime = 0,
            RewardsGranted = false,
            SpawnedEnemies = freshEnemies ?? _spawnedEnemies
        };
}

/// <summary>
/// Unified runtime registry of active dungeon and training dungeon sessions per player UID.
/// </summary>
public sealed class ActiveDungeonRegistry
{
    // Bit 62 set (0x4000_0000_0000_0000UL) marks a server-dynamic entity in Endfield's Unity client:
    //   IsDynamicEntityId(id): (id & 0xC000_0000_0000_0000UL) != 0  -> true
    //   IsStaticLevelLogicId(id): id <= 10_000_000_000_000UL        -> false
    // With BelongLevelScriptId == 0 and BelongScriptSlotId == 0, BaseEntityData.InitFromCommonInfo
    // clears the LevelData requirement bit (0x2) so _MonstersEnterView spawns the boss directly
    // from template + server stats without failing RetrieveInLevelData(logicId).
    public const ulong DungeonEnemyEntityIdBase = 0x4000_0000_0000_0000UL;
    private const float DedupDistanceSq = 0.5f * 0.5f;
    private const float GeometricFallbackDistance = 22f;
    private const float GeometricLateralSpacing = 3.5f;
    private const float MaxStaticArenaVerticalDelta = 100f;

    private readonly ConcurrentDictionary<string, ActiveDungeonInstance> _sessions =
        new(StringComparer.OrdinalIgnoreCase);

    private long _nextGameUniqueId = 1_000L;

    public ActiveDungeonRegistry(SessionRegistry? sessions = null)
    {
        sessions?.RegisterAbandonedReconnectCleanupHook((uid, roleId, abandonedGeneration) =>
        {
            _ = roleId;
            if (abandonedGeneration > 0)
            {
                TryRemoveForGeneration(uid, abandonedGeneration, out _);
            }
            else if (!sessions.TryGet(uid, out _))
            {
                TryRemove(uid, out _);
            }
            return Task.CompletedTask;
        });
    }

    public long NextGameUniqueId() => Interlocked.Increment(ref _nextGameUniqueId);

    public static int ResolveDungeonSceneNumId(AssetManager assets, string? dungeonId)
    {
        if (string.IsNullOrWhiteSpace(dungeonId) ||
            !assets.Extracted.Dungeons.TryGetValue(dungeonId, out var dungeon))
        {
            return 0;
        }

        if (!string.IsNullOrWhiteSpace(dungeon.SceneId) &&
            assets.LevelsByStrId.TryGetValue(dungeon.SceneId, out var sceneCfg))
        {
            return sceneCfg.IdNum;
        }

        if (!string.IsNullOrWhiteSpace(dungeon.LevelId) &&
            assets.LevelsByStrId.TryGetValue(dungeon.LevelId, out var levelCfg))
        {
            return levelCfg.IdNum;
        }

        return 0;
    }

    public static List<DungeonSpawnedEnemy> BuildDungeonSpawnedEnemies(
        AssetManager assets,
        DungeonTableEntry? dungeon,
        LevelConfigData? targetLevel,
        int fallbackWorldMonsterLv,
        long uniqueId)
    {
        var result = new List<DungeonSpawnedEnemy>();
        if (targetLevel is null)
            return result;

        var levelNum = targetLevel.IdNum;
        var safeWorldLv = Math.Clamp(fallbackWorldMonsterLv <= 0 ? 1 : fallbackWorldMonsterLv, 1, 90);
        var fallbackLv = dungeon is { RecommendLv: > 0 }
            ? Math.Clamp(dungeon.RecommendLv, 1, 90)
            : safeWorldLv;

        var dedupScriptEnemies = DeduplicateScriptEnemies(assets, levelNum);
        var dedupStaticEnemies = DeduplicateStaticEnemies(assets, levelNum, targetLevel.PlayerInitPos.Y);

        var idPrefix = DungeonEnemyEntityIdBase + (ulong)Math.Abs(uniqueId) * 1000UL;

        if (dungeon is not null && dungeon.EnemyIds is { Count: > 0 })
        {
            var validTargets = new List<(string EnemyId, int OriginalIndex)>(dungeon.EnemyIds.Count);
            for (var i = 0; i < dungeon.EnemyIds.Count; i++)
            {
                var enemyId = dungeon.EnemyIds[i];
                if (!string.IsNullOrWhiteSpace(enemyId))
                    validTargets.Add((enemyId.Trim(), i));
            }

            if (validTargets.Count == 0)
                return result;

            var usedScriptIndices = new HashSet<int>();
            var usedStaticIndices = new HashSet<int>();
            var resolved = new (string EnemyId, int Level, Vec3? Position, Vec3? Rotation, ulong ScriptId, uint SlotId)[validTargets.Count];
            var geometricFallbackCount = 0;

            for (var i = 0; i < validTargets.Count; i++)
            {
                var (enemyId, origIdx) = validTargets[i];
                var lv = dungeon.EnemyLevels is not null &&
                         origIdx < dungeon.EnemyLevels.Count &&
                         dungeon.EnemyLevels[origIdx] > 0
                    ? Math.Clamp(dungeon.EnemyLevels[origIdx], 1, 90)
                    : fallbackLv;

                var matchScriptIdx = FindMatchingScriptIndex(assets, dedupScriptEnemies, usedScriptIndices, enemyId);
                if (matchScriptIdx >= 0)
                {
                    usedScriptIndices.Add(matchScriptIdx);
                    var s = dedupScriptEnemies[matchScriptIdx];
                    resolved[i] = (enemyId, lv, s.Position, s.Rotation, s.ScriptIdGlobal, s.SlotId);
                    continue;
                }

                var matchStaticIdx = FindMatchingStaticIndex(assets, dedupStaticEnemies, usedStaticIndices, enemyId);
                if (matchStaticIdx >= 0)
                {
                    usedStaticIndices.Add(matchStaticIdx);
                    var st = dedupStaticEnemies[matchStaticIdx];
                    resolved[i] = (enemyId, lv, st.Position, st.Rotation, 0UL, 0u);
                    continue;
                }

                var anyScriptIdx = FindFirstUnusedIndex(dedupScriptEnemies.Count, usedScriptIndices);
                if (anyScriptIdx >= 0)
                {
                    usedScriptIndices.Add(anyScriptIdx);
                    var s = dedupScriptEnemies[anyScriptIdx];
                    resolved[i] = (enemyId, lv, s.Position, s.Rotation, s.ScriptIdGlobal, s.SlotId);
                    continue;
                }

                resolved[i] = (enemyId, lv, null, null, 0UL, 0u);
                geometricFallbackCount++;
            }

            var fallbackRank = 0;
            for (var i = 0; i < resolved.Length; i++)
            {
                var item = resolved[i];
                Vec3 pos;
                Vec3 rot;
                if (item.Position is not null && item.Rotation is not null &&
                    LevelState.IsFinite(item.Position) && LevelState.IsFinite(item.Rotation))
                {
                    pos = item.Position;
                    rot = item.Rotation;
                }
                else
                {
                    (pos, rot) = ComputeGeometricFallbackPose(
                        targetLevel.PlayerInitPos,
                        targetLevel.PlayerInitRot,
                        fallbackRank++,
                        geometricFallbackCount);
                }

                result.Add(new DungeonSpawnedEnemy(
                    idPrefix + (ulong)i,
                    item.EnemyId,
                    item.Level,
                    pos,
                    rot,
                    item.ScriptId,
                    item.SlotId));
            }

            return result;
        }

        // Non-bossrush script dungeon with no EnemyIds and no static enemies: use deduplicated script enemies.
        var hasStaticEnemies = assets.EnemiesByLevelId.TryGetValue(levelNum, out var staticForLevel) &&
                               staticForLevel.Count > 0;
        if (!hasStaticEnemies && dedupScriptEnemies.Count > 0)
        {
            for (var i = 0; i < dedupScriptEnemies.Count; i++)
            {
                var s = dedupScriptEnemies[i];
                result.Add(new DungeonSpawnedEnemy(
                    idPrefix + (ulong)i,
                    s.DetailId,
                    fallbackLv,
                    s.Position,
                    s.Rotation,
                    s.ScriptIdGlobal,
                    s.SlotId));
            }
        }

        return result;
    }

    private static List<ScriptEnemySpawnInfo> DeduplicateScriptEnemies(AssetManager assets, int levelNum)
    {
        var kept = new List<ScriptEnemySpawnInfo>();
        if (!assets.ScriptEnemiesByLevelId.TryGetValue(levelNum, out var raw) || raw.Count == 0)
            return kept;

        foreach (var entry in raw)
        {
            if (string.IsNullOrWhiteSpace(entry.DetailId) || !LevelState.IsFinite(entry.Position))
                continue;

            var duplicate = false;
            foreach (var existing in kept)
            {
                if (string.Equals(existing.DetailId, entry.DetailId, StringComparison.Ordinal) &&
                    DistanceSq(existing.Position, entry.Position) < DedupDistanceSq)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                kept.Add(entry);
        }

        return kept;
    }

    private static List<(string DetailId, Vec3 Position, Vec3 Rotation)> DeduplicateStaticEnemies(
        AssetManager assets,
        int levelNum,
        float playerInitY)
    {
        var kept = new List<(string DetailId, Vec3 Position, Vec3 Rotation)>();
        if (!assets.EnemiesByLevelId.TryGetValue(levelNum, out var raw) || raw.Count == 0)
            return kept;

        foreach (var (_, info) in raw)
        {
            if (string.IsNullOrWhiteSpace(info.DetailId) || !LevelState.IsFinite(info.Position))
                continue;

            // Exclude off-arena staging entities (e.g. phase-2 sub-floor spawns at y = -366).
            if (MathF.Abs(info.Position.Y - playerInitY) > MaxStaticArenaVerticalDelta)
                continue;

            var rot = info.Rotation is not null && LevelState.IsFinite(info.Rotation)
                ? info.Rotation
                : new Vec3(0f, 0f, 0f);

            var duplicate = false;
            foreach (var existing in kept)
            {
                if (string.Equals(existing.DetailId, info.DetailId, StringComparison.Ordinal) &&
                    DistanceSq(existing.Position, info.Position) < DedupDistanceSq)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                kept.Add((info.DetailId, info.Position, rot));
        }

        return kept;
    }

    private static int FindMatchingScriptIndex(
        AssetManager assets,
        List<ScriptEnemySpawnInfo> list,
        HashSet<int> used,
        string enemyId)
    {
        var baseTemplate = ResolveBaseEnemyTemplateId(assets, enemyId);
        for (var i = 0; i < list.Count; i++)
        {
            if (used.Contains(i)) continue;
            if (string.Equals(list[i].DetailId, enemyId, StringComparison.Ordinal))
                return i;
        }
        if (!string.IsNullOrEmpty(baseTemplate))
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (used.Contains(i)) continue;
                var candidateBase = ResolveBaseEnemyTemplateId(assets, list[i].DetailId);
                if (string.Equals(list[i].DetailId, baseTemplate, StringComparison.Ordinal) ||
                    string.Equals(candidateBase, baseTemplate, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static int FindMatchingStaticIndex(
        AssetManager assets,
        List<(string DetailId, Vec3 Position, Vec3 Rotation)> list,
        HashSet<int> used,
        string enemyId)
    {
        var baseTemplate = ResolveBaseEnemyTemplateId(assets, enemyId);
        for (var i = 0; i < list.Count; i++)
        {
            if (used.Contains(i)) continue;
            if (string.Equals(list[i].DetailId, enemyId, StringComparison.Ordinal))
                return i;
        }
        if (!string.IsNullOrEmpty(baseTemplate))
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (used.Contains(i)) continue;
                var candidateBase = ResolveBaseEnemyTemplateId(assets, list[i].DetailId);
                if (string.Equals(list[i].DetailId, baseTemplate, StringComparison.Ordinal) ||
                    string.Equals(candidateBase, baseTemplate, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static int FindFirstUnusedIndex(int count, HashSet<int> used)
    {
        for (var i = 0; i < count; i++)
        {
            if (!used.Contains(i))
                return i;
        }
        return -1;
    }

    private static string ResolveBaseEnemyTemplateId(AssetManager assets, string enemyId)
    {
        if (assets.Extracted.Enemies.TryGetValue(enemyId, out var entry) &&
            !string.IsNullOrWhiteSpace(entry.TemplateId))
        {
            return entry.TemplateId;
        }
        return enemyId;
    }

    private static (Vec3 Position, Vec3 Rotation) ComputeGeometricFallbackPose(
        Vec3 playerInitPos,
        Vec3 playerInitRot,
        int rank,
        int totalFallbackCount)
    {
        var safePos = playerInitPos is not null && LevelState.IsFinite(playerInitPos)
            ? playerInitPos
            : new Vec3(0f, 0f, 0f);
        var safeYaw = playerInitRot is not null && float.IsFinite(playerInitRot.Y)
            ? playerInitRot.Y
            : 0f;

        var yawRad = safeYaw * (MathF.PI / 180f);
        var forwardX = MathF.Sin(yawRad);
        var forwardZ = MathF.Cos(yawRad);
        var rightX = MathF.Cos(yawRad);
        var rightZ = -MathF.Sin(yawRad);
        var lateralOffset = totalFallbackCount > 1
            ? (rank - (totalFallbackCount - 1) * 0.5f) * GeometricLateralSpacing
            : 0f;

        var pos = new Vec3(
            safePos.X + forwardX * GeometricFallbackDistance + rightX * lateralOffset,
            safePos.Y,
            safePos.Z + forwardZ * GeometricFallbackDistance + rightZ * lateralOffset);
        var facingYaw = ((safeYaw + 180f) % 360f + 360f) % 360f;
        var rot = new Vec3(0f, facingYaw, 0f);
        return (pos, rot);
    }

    private static float DistanceSq(Vec3 a, Vec3 b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        var dz = a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }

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

    public (bool WasDungeonEnemy, bool AllTargetsDead) TryMarkEnemyKilled(PlayerSessionContext ctx, ulong entityId)
    {
        if (TryGetForSession(ctx, out var existing) && existing is not null)
            return existing.TryMarkEnemyKilled(entityId);
        return (false, false);
    }

    public Task OnPlayerDisconnectedAsync(PlayerSessionContext ctx)
    {
        if (ctx.HasReconnectTicketSaved)
            return Task.CompletedTask;

        TryRemoveForGeneration(ctx.Uid, ctx.SessionGeneration, out _);
        return Task.CompletedTask;
    }
}
