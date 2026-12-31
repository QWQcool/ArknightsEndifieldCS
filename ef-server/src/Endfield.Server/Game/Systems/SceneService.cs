using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Runtime.CompilerServices;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

public sealed record SettledDungeonRunInfo(
    string GameId,
    long GameUniqueId,
    bool IsPass,
    int PassTime,
    bool RewardsGranted,
    long SettledAtSec);

public sealed class SceneService
{
    private const int ObjectsPerEnterViewMessage = 128;
    public const int InteractiveObjType = (int)MOVE_OBJECT_TYPE.Interactive; // 5
    public const uint WorldEntityTypeInteractive = 32u;
    public const int TeleportReasonServerGetUnstuck = 3; // Beyond.GEnums.C2STeleportReason.ServerGetUnstuck
    public const int TeleportReasonServerRepatriate = 6; // Beyond.GEnums.C2STeleportReason.ServerRepatriate
    public const long MoveSaveThrottleMs = 3000;
    public const long DefaultSettledDungeonTtlSec = 600;
    private const int MaxSettledDungeonsPerUid = 32;
    private const int SettledDungeonGlobalSweepThreshold = 256;

    private static readonly string[] ServerSpawnableInteractivePrefixes =
    [
        "int_doodad_",
        "int_factory_gas_",
        "int_trchest_",
        "int_collection_",
        "int_campfire_",
        "int_kite_platform",
        "int_system_fac_",
        "int_system_domain_",
        "int_system_kite_station",
        "int_system_world_energy_point",
        "int_system_dungeon_entry",
        "int_system_racing_dungeon_battle_entry",
        "int_system_ranch",
        "int_system_farm_terminal"
    ];

    private sealed class ServerInteractivesIndex(
        IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> byLevel,
        IReadOnlyDictionary<int, IReadOnlyDictionary<ulong, WorldEntityBriefInfo>> byLevelMap)
    {
        public IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> ByLevel { get; } = byLevel;
        public IReadOnlyDictionary<int, IReadOnlyDictionary<ulong, WorldEntityBriefInfo>> ByLevelMap { get; } = byLevelMap;
    }

    private sealed record SettledDungeonCacheEntry(SettledDungeonRunInfo Info, long SessionGeneration);

    private static readonly ConditionalWeakTable<AssetManager, ServerInteractivesIndex>
        ServerInteractivesCache = new();
    private static readonly ConditionalWeakTable<AssetManager, IReadOnlyDictionary<int, IReadOnlyList<DoodadGroupTableEntry>>>
        DoodadGroupsByLevelCache = new();

    private readonly ILogger<SceneService> _logger;
    private readonly TrainerStateStore _trainers;
    private readonly ActiveDungeonRegistry _activeDungeons;
    private readonly SessionRegistry? _sessions;
    private readonly ConcurrentDictionary<string, Dictionary<string, SettledDungeonCacheEntry>> _settledDungeons =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _settledDungeonLock = new();
    private readonly ConcurrentDictionary<string, (long SessionGeneration, int LevelId, HashSet<ulong> BrokenIds)> _visitBrokenInteractives =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (long SessionGeneration, int LevelId, HashSet<ulong> SpawnedIds)> _visitSpawnedInteractives =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _visitBrokenLock = new();
    private long _nextTeleportUuid;

    public long SettledDungeonTtlSec { get; set; } = DefaultSettledDungeonTtlSec;

    public SceneService(
        ILogger<SceneService> logger,
        TrainerStateStore trainers,
        ActiveDungeonRegistry activeDungeons,
        SessionRegistry? sessions = null)
    {
        _logger = logger;
        _trainers = trainers;
        _activeDungeons = activeDungeons;
        _sessions = sessions;

        if (_sessions is not null)
        {
            _sessions.RegisterDisconnectHook(OnPlayerDisconnectedAsync);
            _sessions.RegisterAbandonedReconnectCleanupHook(OnAbandonedReconnectCleanupAsync);
        }
    }

    public static Vec3 GetLiveLeaderPosition(PlayerSessionContext ctx)
    {
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        var leaderObjId = teamIdx >= 0 && teamIdx < charBag.Teams.Count
            ? charBag.Teams[teamIdx].LeaderObjId
            : 0UL;

        if (leaderObjId != 0 && ctx.Level.TryGetPosition(leaderObjId, out var pos, out _))
            return pos;

        var sp = ctx.Player.Scene.Position;
        return new Vec3(
            sp.Length > 0 ? sp[0] : 0f,
            sp.Length > 1 ? sp[1] : 0f,
            sp.Length > 2 ? sp[2] : 0f);
    }

    public static Vec3 GetLiveLeaderRotation(PlayerSessionContext ctx)
    {
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        var leaderObjId = teamIdx >= 0 && teamIdx < charBag.Teams.Count
            ? charBag.Teams[teamIdx].LeaderObjId
            : 0UL;

        if (leaderObjId != 0 && ctx.Level.TryGetPosition(leaderObjId, out _, out var rot))
            return rot;

        var sr = ctx.Player.Scene.Rotation;
        return new Vec3(
            sr.Length > 0 ? sr[0] : 0f,
            sr.Length > 1 ? sr[1] : 0f,
            sr.Length > 2 ? sr[2] : 0f);
    }

    public async Task BeginChangeSceneAsync(
        PlayerSessionContext ctx,
        CancellationToken ct,
        PASS_THROUGH_DATA? passThroughData = null)
    {
        ctx.Level.Reset();
        ClearVisitInteractives(ctx.Uid);
        RespawnCharTeam(ctx);

        var scene = ctx.Player.Scene;
        var pos = new VECTOR
        {
            X = scene.Position.Length > 0 ? scene.Position[0] : 0f,
            Y = scene.Position.Length > 1 ? scene.Position[1] : 0f,
            Z = scene.Position.Length > 2 ? scene.Position[2] : 0f
        };
        var ptData = passThroughData?.Clone() ?? new PASS_THROUGH_DATA();

        await ctx.SendAsync(new SC_CHANGE_SCENE_BEGIN_NOTIFY
        {
            SceneNumId = scene.LevelId,
            Position = pos,
            PassThroughData = ptData
        }, ct);

        await ctx.SendAsync(new SC_SCENE_CLIENT_ID_INFO
        {
            RoleIdx = 1,
            LastMaxIdx = 1
        }, ct);

        if (ctx.Assets.LevelsByNumId.TryGetValue(scene.LevelId, out var levelCfg))
        {
            var mapName = !string.IsNullOrWhiteSpace(levelCfg.MapIdStr)
                ? levelCfg.MapIdStr
                : levelCfg.Id;

            if (ctx.Assets.SpaceshipNpcProxiesByMap.TryGetValue(levelCfg.Id, out var spaceshipProxies) &&
                spaceshipProxies.Count > 0)
            {
                var npcResync = new SC_NPC_ENTER_MAP_RESYNC { MapName = levelCfg.Id };
                foreach (var proxyNumId in spaceshipProxies)
                {
                    npcResync.MapActiveNpcInfos.Add(new SCD_NPC_PROXY_INFO
                    {
                        ProxyNumId = proxyNumId,
                        ActiveCondIndex = 0
                    });
                }
                await ctx.SendAsync(npcResync, ct);
            }
            else if (ctx.Assets.WorldDefaultNpcProxiesByMap.TryGetValue(mapName, out var worldProxies) &&
                     worldProxies.Count > 0)
            {
                var npcResync = new SC_NPC_ENTER_MAP_RESYNC { MapName = mapName };
                foreach (var entry in worldProxies)
                {
                    npcResync.MapActiveNpcInfos.Add(new SCD_NPC_PROXY_INFO
                    {
                        ProxyNumId = entry.ProxyNumId,
                        ActiveCondIndex = entry.ActiveCondIndex
                    });
                }
                await ctx.SendAsync(npcResync, ct);
            }

            if (ctx.Player.WorldPois.MapVars is { Count: > 0 } allMapVars &&
                allMapVars.TryGetValue(mapName, out var curMapVars) &&
                curMapVars.Count > 0)
            {
                var mapVarSync = new SC_SCENE_SYNC_CUR_MAP_VAR { MapName = mapName };
                foreach (var (varIndex, varValue) in curMapVars)
                    mapVarSync.MapVars[varIndex] = varValue;
                await ctx.SendAsync(mapVarSync, ct);
            }
        }

        await ctx.SendAsync(new SC_ENTER_SCENE_NOTIFY
        {
            RoleId = ctx.Player.Base.RoleId,
            SceneNumId = scene.LevelId,
            Position = pos,
            PassThroughData = ptData.Clone()
        }, ct);
    }

    public void RespawnCharTeam(PlayerSessionContext ctx)
    {
        ctx.Level.DespawnTeam();

        var scene = ctx.Player.Scene;
        var pos = new Vec3(
            scene.Position.Length > 0 ? scene.Position[0] : 0f,
            scene.Position.Length > 1 ? scene.Position[1] : 0f,
            scene.Position.Length > 2 ? scene.Position[2] : 0f);
        var rot = new Vec3(
            scene.Rotation.Length > 0 ? scene.Rotation[0] : 0f,
            scene.Rotation.Length > 1 ? scene.Rotation[1] : 0f,
            scene.Rotation.Length > 2 ? scene.Rotation[2] : 0f);

        var teamIdx = ctx.Player.CharBag.CurrTeamIndex;
        if (teamIdx < 0 || teamIdx >= ctx.Player.CharBag.Teams.Count)
            return;

        var team = ctx.Player.CharBag.Teams[teamIdx];
        foreach (var charObjId in team.CharObjIds)
        {
            var ch = ctx.Player.CharBag.FindByObjId(charObjId);
            if (ch is null) continue;
            ctx.Level.SpawnCharacter(ch.ObjId, ch.TemplateId, ch.Level, ch.Hp, pos, rot);
        }
    }

    public async Task SyncSelfSceneAsync(PlayerSessionContext ctx, SELF_INFO_REASON_TYPE reason, CancellationToken ct)
    {
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        var leaderObjId = teamIdx >= 0 && teamIdx < charBag.Teams.Count
            ? charBag.Teams[teamIdx].LeaderObjId
            : 0UL;

        var sandbox = ctx.Player.Sandbox ??= new PlayerSandboxData();
        var statMult = Math.Clamp(sandbox.CharStatMultiplier <= 0 ? 1.0 : sandbox.CharStatMultiplier, 0.1, 100.0);
        var trainer = _trainers.GetOrDefault(ctx.Uid);
        var atkMult = trainer.OneHitKill ? Math.Max(trainer.DamageMultiplier, 1000.0) : trainer.DamageMultiplier;

        var detail = new SCENE_OBJECT_DETAIL_CONTAINER();
        foreach (var obj in ctx.Level.Objects)
        {
            if (!ctx.Assets.CharNumToStr.TryGetValue(obj.TemplateId, out var templateId))
                continue;

            var chRecord = ctx.Player.CharBag.FindByObjId(obj.NetId);
            var battleInfo = new BATTLE_MGR_INFO
            {
                MsgGeneration = unchecked((uint)obj.NetId),
                BattleInstId = obj.NetId,
                PartInstInfo = new BATTLE_PART_INST_INFO()
            };
            PackCharacterSkills(battleInfo, ctx.Assets, templateId, chRecord);

            var sceneChar = new SCENE_CHARACTER
            {
                Level = obj.Level,
                CommonInfo = new SCENE_OBJECT_COMMON_INFO
                {
                    Id = obj.NetId,
                    Type = 0,
                    Templateid = templateId,
                    Position = new VECTOR { X = obj.Position.X, Y = obj.Position.Y, Z = obj.Position.Z },
                    Rotation = new VECTOR { X = obj.Rotation.X, Y = obj.Rotation.Y, Z = obj.Rotation.Z },
                    SceneNumId = ctx.Player.Scene.LevelId,
                    Hp = obj.Hp
                },
                BattleInfo = battleInfo
            };

            double scaledMaxHp = 0.0;
            var hasDef = false;
            var hasCrit = false;
            var hasUspGain = false;
            if (ctx.Assets.Characters.TryGetValue(templateId, out var charData) && charData.Attributes.Count > 0)
            {
                var attrIdx = Math.Clamp(obj.Level - 1, 0, charData.Attributes.Count - 1);
                foreach (var attr in charData.Attributes[attrIdx].Attribute.Attrs)
                {
                    double scaledVal;
                    switch (attr.AttrType)
                    {
                        case EndfieldConstants.AttrMaxHp:
                            scaledVal = attr.AttrValue * statMult;
                            if (scaledVal > 0.0)
                                scaledMaxHp = scaledVal;
                            break;
                        case EndfieldConstants.AttrAtk:
                            scaledVal = attr.AttrValue * statMult * atkMult;
                            break;
                        case EndfieldConstants.AttrDef:
                            scaledVal = attr.AttrValue * statMult + (trainer.GodMode ? 1_000_000.0 : 0.0);
                            hasDef = true;
                            break;
                        case EndfieldConstants.AttrCriticalRate:
                            scaledVal = trainer.CritRate100 ? 1.0 : attr.AttrValue;
                            hasCrit = true;
                            break;
                        case EndfieldConstants.AttrUltimateSpGainScalar:
                            scaledVal = trainer.InfiniteUltimateSp ? 50.0 : attr.AttrValue;
                            hasUspGain = true;
                            break;
                        default:
                            scaledVal = attr.AttrValue;
                            break;
                    }

                    sceneChar.Attrs.Add(new ATTR_INFO
                    {
                        AttrType = attr.AttrType,
                        BasicValue = scaledVal,
                        Value = scaledVal
                    });
                }
            }

            if (trainer.GodMode && !hasDef)
            {
                sceneChar.Attrs.Add(new ATTR_INFO
                {
                    AttrType = EndfieldConstants.AttrDef,
                    BasicValue = 1_000_000.0,
                    Value = 1_000_000.0
                });
            }

            if (trainer.CritRate100 && !hasCrit)
            {
                sceneChar.Attrs.Add(new ATTR_INFO
                {
                    AttrType = EndfieldConstants.AttrCriticalRate,
                    BasicValue = 1.0,
                    Value = 1.0
                });
            }

            if (trainer.InfiniteUltimateSp && !hasUspGain)
            {
                sceneChar.Attrs.Add(new ATTR_INFO
                {
                    AttrType = EndfieldConstants.AttrUltimateSpGainScalar,
                    BasicValue = 50.0,
                    Value = 50.0
                });
            }

            if (chRecord is { IsDead: true })
            {
                sceneChar.CommonInfo.Hp = 0.0;
            }
            else
            {
                var scaledHp = obj.Hp * statMult;
                sceneChar.CommonInfo.Hp = scaledMaxHp > 0.0
                    ? Math.Min(scaledHp, scaledMaxHp)
                    : scaledHp;
            }

            detail.CharList.Add(sceneChar);
        }

        var selfSceneMsg = new SC_SELF_SCENE_INFO
        {
            SceneNumId = ctx.Player.Scene.LevelId,
            SelfInfoReason = (int)reason,
            TeamInfo = new SCD_SCENE_TEAM_INFO
            {
                TeamType = CHAR_BAG_TEAM_TYPE.Main,
                TeamIndex = teamIdx,
                CurLeaderId = leaderObjId,
                TeamChangeToken = 0
            },
            Detail = detail
        };

        var clearedStaleDungeon = false;
        if (_activeDungeons.TryGetForSession(ctx, out var activeDungeon) && activeDungeon is not null)
        {
            var expectedSceneNumId = activeDungeon.SceneNumId > 0
                ? activeDungeon.SceneNumId
                : ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, activeDungeon.GameId);
            if (expectedSceneNumId > 0 && expectedSceneNumId != ctx.Player.Scene.LevelId)
            {
                _activeDungeons.TryRemoveForGeneration(ctx.Uid, ctx.SessionGeneration, out _);
                ctx.Player.Dungeon.ActiveDungeonId = "";
                clearedStaleDungeon = true;
                selfSceneMsg.Empty = new SCENE_IMPL_EMPTY();
            }
            else
            {
                selfSceneMsg.Dungeon = new SCENE_IMPL_DUNGEON
                {
                    DungeonId = activeDungeon.GameId,
                    ChallengeExpireTs = activeDungeon.ChallengeExpireTs,
                    IsCalc = activeDungeon.IsCompleted,
                    IsPass = activeDungeon.IsPass
                };
            }
        }
        else if (!string.IsNullOrEmpty(ctx.Player.Dungeon.ActiveDungeonId))
        {
            var expectedSceneNumId = ActiveDungeonRegistry.ResolveDungeonSceneNumId(
                ctx.Assets, ctx.Player.Dungeon.ActiveDungeonId);
            if (expectedSceneNumId > 0 && expectedSceneNumId != ctx.Player.Scene.LevelId)
            {
                ctx.Player.Dungeon.ActiveDungeonId = "";
                clearedStaleDungeon = true;
                selfSceneMsg.Empty = new SCENE_IMPL_EMPTY();
            }
            else
            {
                selfSceneMsg.Dungeon = new SCENE_IMPL_DUNGEON
                {
                    DungeonId = ctx.Player.Dungeon.ActiveDungeonId
                };
            }
        }
        else
        {
            selfSceneMsg.Empty = new SCENE_IMPL_EMPTY();
        }

        if (clearedStaleDungeon)
            await ctx.SaveAsync(ct);

        if (ctx.Assets.LevelsByNumId.TryGetValue(ctx.Player.Scene.LevelId, out var lvlCfg))
        {
            selfSceneMsg.UnlockArea.AddRange(ctx.Assets.GetUnlockAreasForLevel(lvlCfg.Id));
        }

        await ctx.SendAsync(selfSceneMsg, ct);
    }

    public async Task RefreshVisibleObjectsAsync(
        PlayerSessionContext ctx,
        CancellationToken ct,
        bool includeInteractives = true)
    {
        var levelId = ctx.Player.Scene.LevelId;
        var sandbox = ctx.Player.Sandbox ??= new PlayerSandboxData();
        var trainer = _trainers.GetOrDefault(ctx.Uid);
        var defaultMonsterLv = sandbox.MonsterLevelOverride > 0
            ? Math.Clamp(sandbox.MonsterLevelOverride, 1, 90)
            : (ctx.Assets.Extracted.AdventureWorldLevels.TryGetValue(ctx.Player.Adventure.WorldLevel, out var wlCfg) && wlCfg.MonsterBaseLv > 0
                ? wlCfg.MonsterBaseLv
                : 1);

        // If reconnecting directly into a saved dungeon scene, lazily rebuild its runtime session and boss targets.
        if (!_activeDungeons.TryGetForSession(ctx, out var activeDungeon) &&
            !string.IsNullOrEmpty(ctx.Player.Dungeon.ActiveDungeonId) &&
            ctx.Assets.Extracted.Dungeons.TryGetValue(ctx.Player.Dungeon.ActiveDungeonId, out var savedDungeon))
        {
            var savedSceneNumId = ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, savedDungeon.DungeonId);
            if (savedSceneNumId == levelId &&
                ctx.Assets.LevelsByNumId.TryGetValue(levelId, out var savedLevelCfg))
            {
                var uniqueId = _activeDungeons.NextGameUniqueId();
                var spawned = ActiveDungeonRegistry.BuildDungeonSpawnedEnemies(
                    ctx.Assets, savedDungeon, savedLevelCfg, defaultMonsterLv, uniqueId);
                activeDungeon = new ActiveDungeonInstance
                {
                    GameId = savedDungeon.DungeonId,
                    GameInstId = $"inst_{savedDungeon.DungeonId}_{uniqueId}",
                    GameUniqueId = uniqueId,
                    SessionGeneration = ctx.SessionGeneration,
                    SceneNumId = levelId,
                    IsTrain = string.Equals(savedDungeon.DungeonCategory, "dungeon_train", StringComparison.OrdinalIgnoreCase),
                    EnterTs = PlayerSessionContext.ServerTimeSec(),
                    SpawnedEnemies = spawned
                };
                _activeDungeons.Set(ctx.Uid, activeDungeon);
            }
        }

        // Authoritative dungeon combat targets (Boss Rush, resource/tower/high-difficulty/script dungeons).
        if (activeDungeon is not null &&
            activeDungeon.SceneNumId == levelId &&
            activeDungeon.SpawnedEnemies.Count > 0)
        {
            var dungeonContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
            foreach (var enemy in activeDungeon.GetAliveSpawnedEnemies())
            {
                if (ctx.Level.IsEnemyKilled(enemy.EntityId))
                    continue;

                var effectiveLv = sandbox.MonsterLevelOverride > 0
                    ? Math.Clamp(sandbox.MonsterLevelOverride, 1, 90)
                    : Math.Clamp(enemy.Level, 1, 90);

                var monster = BuildSceneMonster(
                    ctx.Assets,
                    enemy.EntityId,
                    enemy.TemplateId,
                    effectiveLv,
                    enemy.Position,
                    enemy.Rotation,
                    levelId,
                    trainer.OneHitKill,
                    requireAttrTemplate: false);
                if (monster is null)
                    continue;

                dungeonContainer.MonsterList.Add(monster);

                if (dungeonContainer.MonsterList.Count >= ObjectsPerEnterViewMessage)
                {
                    await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = dungeonContainer }, ct);
                    dungeonContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
                }
            }

            if (dungeonContainer.MonsterList.Count > 0)
            {
                await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = dungeonContainer }, ct);
            }

            return;
        }

        var hasActiveDungeonInScene = activeDungeon is not null && activeDungeon.SceneNumId == levelId;

        if (ctx.Assets.EnemiesByLevelId.TryGetValue(levelId, out var enemies) && enemies.Count > 0)
        {
            var container = new SCENE_OBJECT_DETAIL_CONTAINER();
            foreach (var (id, info) in enemies)
            {
                if (ctx.Level.IsEnemyKilled(id))
                    continue;
                if (info.DetailId is null)
                    continue;

                var monster = BuildSceneMonster(
                    ctx.Assets,
                    id,
                    info.DetailId,
                    defaultMonsterLv,
                    info.Position,
                    info.Rotation,
                    levelId,
                    trainer.OneHitKill,
                    requireAttrTemplate: true);
                if (monster is null)
                    continue;

                container.MonsterList.Add(monster);

                if (container.MonsterList.Count >= ObjectsPerEnterViewMessage)
                {
                    await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = container }, ct);
                    container = new SCENE_OBJECT_DETAIL_CONTAINER();
                }
            }

            if (container.MonsterList.Count > 0)
            {
                await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = container }, ct);
            }
        }

        if (hasActiveDungeonInScene || !includeInteractives)
            return;

        var interactivesByLevel = GetServerInteractivesByLevel(ctx.Assets);
        interactivesByLevel.TryGetValue(levelId, out var interactives);

        var pois = ctx.Player.WorldPois;
        var interactiveContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
        var batchEntityIds = new List<ulong>(ObjectsPerEnterViewMessage);

        if (interactives is { Count: > 0 })
        {
            var lockedDoodadChildren = GetLockedDoodadGroupChildrenForLevel(ctx, levelId);
            foreach (var (entityId, info) in interactives)
            {
                if (string.IsNullOrEmpty(info.DetailId))
                    continue;
                if (IsInteractiveSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, levelId, entityId))
                    continue;
                if (IsInteractiveBrokenInCurrentVisit(ctx.Uid, levelId, entityId, ctx.SessionGeneration))
                    continue;
                if (lockedDoodadChildren.Contains(entityId))
                    continue;
                if (IsPermanentlyConsumedInteractive(pois, levelId, entityId, info.DetailId))
                    continue;

                var meta = 0;
                var objKey = $"{levelId}:{entityId}";
                if (pois?.InteractiveMetas is { Count: > 0 } metas &&
                    metas.TryGetValue(objKey, out var rawMeta) &&
                    int.TryParse(rawMeta, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMeta))
                {
                    meta = parsedMeta;
                }

                var clientMeta = pois?.InteractiveClientMetas is { Count: > 0 } clientMetas &&
                                 clientMetas.TryGetValue(entityId, out var cm)
                    ? cm
                    : 0;

                var pos = info.Position ?? new Vec3(0f, 0f, 0f);
                var rot = info.Rotation ?? new Vec3(0f, 0f, 0f);
                interactiveContainer.InteractiveList.Add(new SCENE_INTERACTIVE
                {
                    CommonInfo = new SCENE_OBJECT_COMMON_INFO
                    {
                        Id = entityId,
                        Type = InteractiveObjType,
                        Templateid = info.DetailId,
                        Position = ToProtoVec(pos),
                        Rotation = ToProtoVec(rot),
                        SceneNumId = levelId,
                        Hp = 100.0
                    },
                    OriginId = entityId,
                    Meta = meta,
                    ClientMeta = clientMeta
                });
                batchEntityIds.Add(entityId);

                if (interactiveContainer.InteractiveList.Count >= ObjectsPerEnterViewMessage)
                {
                    await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = interactiveContainer }, ct);
                    MarkInteractivesSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, levelId, batchEntityIds);
                    batchEntityIds.Clear();
                    interactiveContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
                }
            }
        }

        // Issue #1 §2 ⑤: Also spawn active (non-pending) type-62 factory wrapper interactives belonging to levelId.
        var factoryIdentityChanged = false;
        if (ctx.Player.Factory?.Chapters is { Count: > 0 } factoryChapters)
        {
            var seenWrapperIds = new HashSet<ulong>();
            foreach (var (chId, ch) in factoryChapters)
            {
                if (ch?.Nodes is not { Count: > 0 })
                    continue;

                foreach (var node in ch.Nodes)
                {
                    if (node is null || !ctx.Assets.TryResolveFactoryInteractiveTemplate(node.TemplateId, out _))
                        continue;

                    if (DefaultPlayerFactory.EnsureFactoryNodeInteractiveIdentity(
                            ctx.Player.Factory,
                            chId,
                            node,
                            ctx.Assets,
                            seenIds: seenWrapperIds))
                    {
                        factoryIdentityChanged = true;
                    }

                    var nodeSceneId = node.InteractiveSceneId > 0
                        ? node.InteractiveSceneId
                        : ctx.Assets.ResolveSceneNumIdForFactoryNode(
                            chId,
                            node.MapId,
                            node.PosX,
                            node.PosY,
                            node.PosZ,
                            node.InstKey);
                    if (nodeSceneId != levelId)
                        continue;

                    var entityId = node.InteractiveObjectId;
                    if (entityId == 0 ||
                        IsInteractiveSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, levelId, entityId))
                    {
                        continue;
                    }

                    var facInteractive = FactoryAdvancedHandlers.TryBuildFactoryWrapperSceneInteractive(
                        ctx.Player,
                        chId,
                        node,
                        ctx.Assets);
                    if (facInteractive is null)
                        continue;

                    facInteractive.CommonInfo.SceneNumId = levelId;
                    interactiveContainer.InteractiveList.Add(facInteractive);
                    batchEntityIds.Add(entityId);

                    if (interactiveContainer.InteractiveList.Count >= ObjectsPerEnterViewMessage)
                    {
                        await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = interactiveContainer }, ct);
                        MarkInteractivesSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, levelId, batchEntityIds);
                        batchEntityIds.Clear();
                        interactiveContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
                    }
                }
            }
        }

        if (factoryIdentityChanged)
            await ctx.SaveAsync(ct);

        if (interactiveContainer.InteractiveList.Count > 0)
        {
            await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = interactiveContainer }, ct);
            MarkInteractivesSpawnedInCurrentVisit(ctx.Uid, ctx.SessionGeneration, levelId, batchEntityIds);
        }
    }

    public static IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> GetServerInteractivesByLevel(
        AssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        return ServerInteractivesCache.GetValue(assets, BuildServerInteractivesIndex).ByLevel;
    }

    public static bool TryGetServerInteractiveInLevel(
        AssetManager assets,
        int levelId,
        ulong entityId,
        out WorldEntityBriefInfo? info)
    {
        ArgumentNullException.ThrowIfNull(assets);
        var index = ServerInteractivesCache.GetValue(assets, BuildServerInteractivesIndex);
        if (index.ByLevelMap.TryGetValue(levelId, out var map) && map.TryGetValue(entityId, out var found))
        {
            info = found;
            return true;
        }

        info = null;
        return false;
    }

    private static ServerInteractivesIndex BuildServerInteractivesIndex(
        AssetManager assets)
    {
        var grouped = new Dictionary<int, List<(ulong EntityId, WorldEntityBriefInfo Info)>>();
        var mapByLevel = new Dictionary<int, Dictionary<ulong, WorldEntityBriefInfo>>();

        void AddInteractive(int levelId, ulong entityId, WorldEntityBriefInfo info)
        {
            if (string.IsNullOrEmpty(info.DetailId))
                return;
            if (!mapByLevel.TryGetValue(levelId, out var levelMap))
            {
                levelMap = [];
                mapByLevel[levelId] = levelMap;
            }
            if (!levelMap.TryAdd(entityId, info))
                return;
            if (!grouped.TryGetValue(levelId, out var list))
            {
                list = [];
                grouped[levelId] = list;
            }
            list.Add((entityId, info));
        }

        foreach (var (levelId, entries) in assets.InteractivesByLevelId)
        {
            if (entries is null)
                continue;
            foreach (var (entityId, info) in entries)
                AddInteractive(levelId, entityId, info);
        }

        foreach (var (entityId, info) in assets.WorldEntities)
        {
            if (info.EntityType != WorldEntityTypeInteractive || string.IsNullOrEmpty(info.DetailId))
                continue;
            if (!IsServerSpawnableInteractive(info.DetailId))
                continue;

            var levelId = (int)(entityId / 100_000_000UL);
            AddInteractive(levelId, entityId, info);
        }

        var frozenLists = grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>)kv.Value);
        var frozenMaps = mapByLevel.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyDictionary<ulong, WorldEntityBriefInfo>)kv.Value.ToFrozenDictionary());

        return new ServerInteractivesIndex(frozenLists, frozenMaps);
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<DoodadGroupTableEntry>> BuildDoodadGroupsByLevel(
        AssetManager assets)
    {
        var grouped = new Dictionary<int, List<DoodadGroupTableEntry>>();
        foreach (var (subKey, entries) in assets.Extracted.DoodadGroups)
        {
            if (!long.TryParse(subKey, out var subId) || entries is null || entries.Count == 0)
                continue;

            var sceneNumId = (int)(subId / 100_000_000L);
            if (!grouped.TryGetValue(sceneNumId, out var list))
            {
                list = [];
                grouped[sceneNumId] = list;
            }
            list.AddRange(entries);
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<DoodadGroupTableEntry>)kv.Value);
    }

    public static HashSet<ulong> GetLockedDoodadGroupChildrenForLevel(PlayerSessionContext ctx, int levelId)
    {
        var locked = new HashSet<ulong>();
        var groupsByLevel = DoodadGroupsByLevelCache.GetValue(ctx.Assets, BuildDoodadGroupsByLevel);
        if (!groupsByLevel.TryGetValue(levelId, out var entries) || entries.Count == 0)
            return locked;

        var isStory = string.Equals(ctx.Player.Preset, "story", StringComparison.OrdinalIgnoreCase);
        var domainId = ctx.Assets.ResolveDomainForLevel(levelId);
        var domainDevLv = (int)ctx.Player.DomainDevLevels.GetValueOrDefault(domainId, 1u);
        var worldLv = ctx.Player.Adventure.WorldLevel;

        foreach (var entry in entries)
        {
            if (entry.OuterId is not { Count: > 0 } outerIds)
                continue;

            var sourceLevel = entry.UpgradeSource switch
            {
                0 => domainDevLv,
                1 => worldLv,
                2 => isStory ? 1 : 4,
                _ => 1
            };

            var gradeIdx = 0;
            if (entry.UpgradeSceneGrade is { Count: > 1 } grades)
            {
                gradeIdx = 1;
                for (var i = 1; i < grades.Count; i++)
                {
                    if (sourceLevel >= grades[i])
                        gradeIdx = i;
                }
            }

            var maxCount = entry.RefreshGroupUpperLimitLevel is { Count: > 0 } upperLimits &&
                           gradeIdx < upperLimits.Count &&
                           upperLimits[gradeIdx] > 0
                ? upperLimits[gradeIdx]
                : outerIds.Count;

            for (var i = maxCount; i < outerIds.Count; i++)
                locked.Add(outerIds[i]);
        }

        return locked;
    }

    public static bool IsDoodadGroupChildLocked(PlayerSessionContext ctx, int levelId, ulong entityId)
    {
        if (entityId == 0)
            return false;

        var locked = GetLockedDoodadGroupChildrenForLevel(ctx, levelId);
        return locked.Contains(entityId);
    }

    public static bool ClearSceneCheckpoints(PlayerSaveData? player, int sceneNumId)
    {
        var checkpoints = player?.WorldPois?.SpCheckpoints;
        if (checkpoints is not { Count: > 0 } || sceneNumId <= 0)
            return false;

        var scenePrefix = $"{sceneNumId}:";
        var sceneKeys = checkpoints
            .Where(kv => (kv.Value is not null && kv.Value.SceneNumId == sceneNumId) ||
                         kv.Key.StartsWith(scenePrefix, StringComparison.Ordinal))
            .Select(kv => kv.Key)
            .ToList();

        var removed = false;
        foreach (var key in sceneKeys)
            removed |= checkpoints.Remove(key);
        return removed;
    }

    private static bool IsServerSpawnableInteractive(string detailId)
    {
        foreach (var prefix in ServerSpawnableInteractivePrefixes)
        {
            if (detailId.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsAlwaysRespawningInteractive(string detailId)
    {
        if (detailId.StartsWith("int_doodad_core_", StringComparison.Ordinal) ||
            detailId.StartsWith("int_doodad_ore_cluster_", StringComparison.Ordinal) ||
            detailId.StartsWith("int_factory_gas_", StringComparison.Ordinal) ||
            detailId.StartsWith("int_campfire_", StringComparison.Ordinal) ||
            detailId.StartsWith("int_kite_platform", StringComparison.Ordinal) ||
            detailId.StartsWith("int_system_", StringComparison.Ordinal))
        {
            return true;
        }

        if (detailId.StartsWith("int_doodad_", StringComparison.Ordinal) &&
            !detailId.Contains("_once", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    internal static bool IsPermanentlyConsumedInteractive(
        PlayerWorldPoisData? pois,
        int levelId,
        ulong entityId,
        string detailId)
    {
        if (pois is null || IsAlwaysRespawningInteractive(detailId))
            return false;

        var objKey = $"{levelId}:{entityId}";
        if (pois.SpInteractives is { Count: > 0 } spMap &&
            spMap.TryGetValue(objKey, out var spRec) &&
            spRec is not null &&
            (spRec.HpRatio == 0UL || spRec.State is > 0))
        {
            return true;
        }

        if (pois.InteractiveMetas is { Count: > 0 } metas &&
            metas.TryGetValue(objKey, out var rawMeta) &&
            int.TryParse(rawMeta, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMeta) &&
            parsedMeta > 0)
        {
            return true;
        }

        if (pois.InteractiveClientMetas is { Count: > 0 } clientMetas &&
            clientMetas.TryGetValue(entityId, out var clientMeta) &&
            clientMeta > 0)
        {
            return true;
        }

        return false;
    }

    private static VECTOR ToProtoVec(Vec3 v) => new()
    {
        X = float.IsFinite(v.X) ? v.X : 0f,
        Y = float.IsFinite(v.Y) ? v.Y : 0f,
        Z = float.IsFinite(v.Z) ? v.Z : 0f
    };

    public void ClearVisitInteractives(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_visitBrokenLock)
        {
            _visitBrokenInteractives.TryRemove(uid, out _);
            _visitSpawnedInteractives.TryRemove(uid, out _);
        }
    }

    public void ClearVisitBrokenInteractives(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_visitBrokenLock)
        {
            _visitBrokenInteractives.TryRemove(uid, out _);
        }
    }

    public bool TryMarkInteractiveBrokenInCurrentVisit(
        string uid,
        int levelId,
        ulong entityId,
        long sessionGeneration = 0L)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityId == 0)
            return false;

        lock (_visitBrokenLock)
        {
            if (!_visitBrokenInteractives.TryGetValue(uid, out var entry) ||
                entry.LevelId != levelId ||
                (sessionGeneration != 0L && entry.SessionGeneration != 0L && entry.SessionGeneration != sessionGeneration))
            {
                entry = (sessionGeneration, levelId, []);
                _visitBrokenInteractives[uid] = entry;
            }
            else if (entry.SessionGeneration == 0L && sessionGeneration != 0L)
            {
                entry = (sessionGeneration, entry.LevelId, entry.BrokenIds);
                _visitBrokenInteractives[uid] = entry;
            }

            return entry.BrokenIds.Add(entityId);
        }
    }

    public bool IsInteractiveBrokenInCurrentVisit(
        string uid,
        int levelId,
        ulong entityId,
        long sessionGeneration = 0L)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityId == 0)
            return false;

        lock (_visitBrokenLock)
        {
            return _visitBrokenInteractives.TryGetValue(uid, out var entry) &&
                   entry.LevelId == levelId &&
                   (sessionGeneration == 0L || entry.SessionGeneration == 0L || entry.SessionGeneration == sessionGeneration) &&
                   entry.BrokenIds.Contains(entityId);
        }
    }

    public bool IsInteractiveSpawnedInCurrentVisit(string uid, long sessionGeneration, int levelId, ulong entityId)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityId == 0)
            return false;

        lock (_visitBrokenLock)
        {
            return _visitSpawnedInteractives.TryGetValue(uid, out var entry) &&
                   entry.SessionGeneration == sessionGeneration &&
                   entry.LevelId == levelId &&
                   entry.SpawnedIds.Contains(entityId);
        }
    }

    public void MarkInteractivesSpawnedInCurrentVisit(
        string uid,
        long sessionGeneration,
        int levelId,
        IReadOnlyCollection<ulong> entityIds)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityIds.Count == 0)
            return;

        lock (_visitBrokenLock)
        {
            if (!_visitSpawnedInteractives.TryGetValue(uid, out var entry) ||
                entry.SessionGeneration != sessionGeneration ||
                entry.LevelId != levelId)
            {
                entry = (sessionGeneration, levelId, new HashSet<ulong>(entityIds.Count));
                _visitSpawnedInteractives[uid] = entry;
            }

            foreach (var id in entityIds)
                entry.SpawnedIds.Add(id);
        }
    }

    public void UnmarkInteractivesSpawnedInCurrentVisit(
        string uid,
        long sessionGeneration,
        int levelId,
        IReadOnlyCollection<ulong> entityIds)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityIds.Count == 0)
            return;

        lock (_visitBrokenLock)
        {
            if (!_visitSpawnedInteractives.TryGetValue(uid, out var entry) ||
                entry.SessionGeneration != sessionGeneration ||
                entry.LevelId != levelId)
            {
                return;
            }

            foreach (var id in entityIds)
                entry.SpawnedIds.Remove(id);
        }
    }

    private bool IsSettledRunExpired(SettledDungeonRunInfo info, long nowSec)
    {
        var ttl = Math.Max(1L, SettledDungeonTtlSec);
        return info.SettledAtSec > 0 && nowSec - info.SettledAtSec >= ttl;
    }

    private void PruneExpiredSettledForUidLocked(string uid, long nowSec)
    {
        if (!_settledDungeons.TryGetValue(uid, out var map))
            return;

        List<string>? expiredKeys = null;
        foreach (var (k, v) in map)
        {
            if (IsSettledRunExpired(v.Info, nowSec))
            {
                expiredKeys ??= [];
                expiredKeys.Add(k);
            }
        }

        if (expiredKeys is not null)
        {
            foreach (var k in expiredKeys)
                map.Remove(k);
        }

        if (map.Count == 0)
            _settledDungeons.TryRemove(uid, out _);
    }

    private void PruneAllExpiredSettledLocked(long nowSec)
    {
        List<string>? emptyUids = null;
        foreach (var (uid, map) in _settledDungeons)
        {
            List<string>? expiredKeys = null;
            foreach (var (k, v) in map)
            {
                if (IsSettledRunExpired(v.Info, nowSec))
                {
                    expiredKeys ??= [];
                    expiredKeys.Add(k);
                }
            }

            if (expiredKeys is not null)
            {
                foreach (var k in expiredKeys)
                    map.Remove(k);
            }

            if (map.Count == 0)
            {
                emptyUids ??= [];
                emptyUids.Add(uid);
            }
        }

        if (emptyUids is not null)
        {
            foreach (var uid in emptyUids)
                _settledDungeons.TryRemove(uid, out _);
        }
    }

    public void ClearLastSettledDungeonRun(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_settledDungeonLock)
        {
            _settledDungeons.TryRemove(uid, out _);
        }
    }

    public void ClearSettledDungeonRun(string uid, string gameId)
    {
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(gameId))
            return;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        lock (_settledDungeonLock)
        {
            if (_settledDungeons.TryGetValue(uid, out var map))
            {
                map.Remove(gameId);
                PruneExpiredSettledForUidLocked(uid, nowSec);
            }
        }
    }

    public void RecordSettledDungeonRun(
        string uid,
        string gameId,
        long gameUniqueId,
        bool isPass,
        int passTime,
        bool rewardsGranted,
        long settledAtSec,
        long sessionGeneration = 0L)
    {
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(gameId))
            return;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        lock (_settledDungeonLock)
        {
            if (_settledDungeons.Count >= SettledDungeonGlobalSweepThreshold)
                PruneAllExpiredSettledLocked(nowSec);
            else
                PruneExpiredSettledForUidLocked(uid, nowSec);

            if (!_settledDungeons.TryGetValue(uid, out var map))
            {
                map = new Dictionary<string, SettledDungeonCacheEntry>(StringComparer.Ordinal);
                _settledDungeons[uid] = map;
            }

            if (map.TryGetValue(gameId, out var existingEntry) &&
                !IsSettledRunExpired(existingEntry.Info, nowSec) &&
                (gameUniqueId == 0L || existingEntry.Info.GameUniqueId == 0L || existingEntry.Info.GameUniqueId == gameUniqueId))
            {
                var existing = existingEntry.Info;
                var effectiveGen = sessionGeneration != 0L ? sessionGeneration : existingEntry.SessionGeneration;
                map[gameId] = new SettledDungeonCacheEntry(
                    new SettledDungeonRunInfo(
                        GameId: gameId,
                        GameUniqueId: gameUniqueId != 0L ? gameUniqueId : existing.GameUniqueId,
                        IsPass: existing.IsPass,
                        PassTime: existing.PassTime > 0 ? existing.PassTime : Math.Max(1, passTime),
                        RewardsGranted: existing.RewardsGranted || rewardsGranted,
                        SettledAtSec: existing.SettledAtSec > 0 ? existing.SettledAtSec : settledAtSec),
                    effectiveGen);
                return;
            }

            if (!map.ContainsKey(gameId) && map.Count >= MaxSettledDungeonsPerUid)
            {
                string? oldestKey = null;
                var oldestTs = long.MaxValue;
                foreach (var (k, v) in map)
                {
                    if (v.Info.SettledAtSec < oldestTs)
                    {
                        oldestTs = v.Info.SettledAtSec;
                        oldestKey = k;
                    }
                }
                if (oldestKey is not null)
                    map.Remove(oldestKey);
            }

            map[gameId] = new SettledDungeonCacheEntry(
                new SettledDungeonRunInfo(
                    GameId: gameId,
                    GameUniqueId: gameUniqueId,
                    IsPass: isPass,
                    PassTime: Math.Max(1, passTime),
                    RewardsGranted: rewardsGranted,
                    SettledAtSec: settledAtSec),
                sessionGeneration);
        }
    }

    public void RecordSettledDungeonFromSession(string uid, ActiveDungeonInstance? session, long settledAtSec)
    {
        if (session is null || (!session.IsCompleted && !session.RewardsGranted))
            return;

        RecordSettledDungeonRun(
            uid,
            session.GameId,
            session.GameUniqueId,
            isPass: session.IsCompleted ? session.IsPass : session.RewardsGranted,
            passTime: session.PassTime > 0 ? session.PassTime : 1_000,
            rewardsGranted: session.RewardsGranted,
            settledAtSec: settledAtSec,
            sessionGeneration: session.SessionGeneration);
    }

    public bool TryMarkSettledDungeonRewardsGranted(string uid, string gameId)
    {
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(gameId))
            return false;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        lock (_settledDungeonLock)
        {
            PruneExpiredSettledForUidLocked(uid, nowSec);
            if (!_settledDungeons.TryGetValue(uid, out var map) ||
                !map.TryGetValue(gameId, out var existingEntry) ||
                !existingEntry.Info.IsPass ||
                existingEntry.Info.RewardsGranted)
            {
                return false;
            }

            map[gameId] = existingEntry with { Info = existingEntry.Info with { RewardsGranted = true } };
            return true;
        }
    }

    public bool TryGetSettledDungeonRun(string uid, string? gameId, out SettledDungeonRunInfo info)
    {
        if (!string.IsNullOrWhiteSpace(uid))
        {
            var nowSec = PlayerSessionContext.ServerTimeSec();
            lock (_settledDungeonLock)
            {
                PruneExpiredSettledForUidLocked(uid, nowSec);
                if (_settledDungeons.TryGetValue(uid, out var map) && map.Count > 0)
                {
                    if (!string.IsNullOrWhiteSpace(gameId))
                    {
                        if (map.TryGetValue(gameId, out var matched))
                        {
                            info = matched.Info;
                            return true;
                        }
                    }
                    else
                    {
                        SettledDungeonRunInfo? latest = null;
                        foreach (var entry in map.Values)
                        {
                            if (latest is null || entry.Info.SettledAtSec >= latest.SettledAtSec)
                                latest = entry.Info;
                        }

                        if (latest is not null)
                        {
                            info = latest;
                            return true;
                        }
                    }
                }
            }
        }

        info = default!;
        return false;
    }

    public Task OnPlayerDisconnectedAsync(PlayerSessionContext ctx)
    {
        if (ctx.HasReconnectTicketSaved)
            return Task.CompletedTask;

        ClearCachesForDisconnectedGeneration(ctx.Uid, ctx.SessionGeneration);
        return Task.CompletedTask;
    }

    public Task OnAbandonedReconnectCleanupAsync(string uid, ulong _)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return Task.CompletedTask;

        var activeGen = _sessions is not null && _sessions.TryGet(uid, out var live) && live is not null
            ? live.SessionGeneration
            : 0L;

        ClearCachesExceptGeneration(uid, activeGen);
        return Task.CompletedTask;
    }

    private void ClearCachesForDisconnectedGeneration(string uid, long sessionGeneration)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_visitBrokenLock)
        {
            if (_visitBrokenInteractives.TryGetValue(uid, out var broken) &&
                (broken.SessionGeneration == 0L || broken.SessionGeneration == sessionGeneration))
            {
                _visitBrokenInteractives.TryRemove(uid, out _);
            }

            if (_visitSpawnedInteractives.TryGetValue(uid, out var spawned) &&
                (spawned.SessionGeneration == 0L || spawned.SessionGeneration == sessionGeneration))
            {
                _visitSpawnedInteractives.TryRemove(uid, out _);
            }
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        lock (_settledDungeonLock)
        {
            if (_settledDungeons.TryGetValue(uid, out var map))
            {
                var toRemove = new List<string>();
                foreach (var (k, v) in map)
                {
                    if (v.SessionGeneration == 0L ||
                        v.SessionGeneration == sessionGeneration ||
                        IsSettledRunExpired(v.Info, nowSec))
                    {
                        toRemove.Add(k);
                    }
                }

                foreach (var k in toRemove)
                    map.Remove(k);

                if (map.Count == 0)
                    _settledDungeons.TryRemove(uid, out _);
            }
        }
    }

    private void ClearCachesExceptGeneration(string uid, long keepGeneration)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_visitBrokenLock)
        {
            if (_visitBrokenInteractives.TryGetValue(uid, out var broken) &&
                (keepGeneration == 0L || broken.SessionGeneration != keepGeneration))
            {
                _visitBrokenInteractives.TryRemove(uid, out _);
            }

            if (_visitSpawnedInteractives.TryGetValue(uid, out var spawned) &&
                (keepGeneration == 0L || spawned.SessionGeneration != keepGeneration))
            {
                _visitSpawnedInteractives.TryRemove(uid, out _);
            }
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        lock (_settledDungeonLock)
        {
            if (_settledDungeons.TryGetValue(uid, out var map))
            {
                var toRemove = new List<string>();
                foreach (var (k, v) in map)
                {
                    if (keepGeneration == 0L ||
                        v.SessionGeneration != keepGeneration ||
                        IsSettledRunExpired(v.Info, nowSec))
                    {
                        toRemove.Add(k);
                    }
                }

                foreach (var k in toRemove)
                    map.Remove(k);

                if (map.Count == 0)
                    _settledDungeons.TryRemove(uid, out _);
            }
        }
    }

    public bool HasCachedStateForUid(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return false;

        lock (_visitBrokenLock)
        {
            if (_visitBrokenInteractives.ContainsKey(uid) || _visitSpawnedInteractives.ContainsKey(uid))
                return true;
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        lock (_settledDungeonLock)
        {
            PruneExpiredSettledForUidLocked(uid, nowSec);
            return _settledDungeons.TryGetValue(uid, out var map) && map.Count > 0;
        }
    }

    private static SCENE_MONSTER? BuildSceneMonster(
        AssetManager assets,
        ulong id,
        string templateId,
        int monsterLv,
        Vec3 position,
        Vec3 rotation,
        int levelId,
        bool oneHitKill,
        bool requireAttrTemplate)
    {
        var hasAttrTemplate = assets.TryResolveEnemyAttributeTemplate(templateId, out var enemyAttrs) &&
                              enemyAttrs is not null;
        if (requireAttrTemplate && !hasAttrTemplate)
            return null;

        var monsterHp = 100.0;
        List<AttributePair>? levelAttrs = null;
        if (enemyAttrs is not null && enemyAttrs.LevelDependentAttributes.Count > 0)
        {
            var attrIdx = Math.Clamp(monsterLv - 1, 0, enemyAttrs.LevelDependentAttributes.Count - 1);
            levelAttrs = enemyAttrs.LevelDependentAttributes[attrIdx].Attrs;
            foreach (var attr in levelAttrs)
            {
                if (attr.AttrType == EndfieldConstants.AttrMaxHp && attr.AttrValue > 0)
                {
                    monsterHp = attr.AttrValue;
                    break;
                }
            }
        }

        if (oneHitKill)
            monsterHp = 1.0;

        var monster = new SCENE_MONSTER
        {
            Level = monsterLv,
            CommonInfo = new SCENE_OBJECT_COMMON_INFO
            {
                Id = id,
                Type = 3,
                Templateid = templateId,
                Position = new VECTOR { X = position.X, Y = position.Y, Z = position.Z },
                Rotation = new VECTOR { X = rotation.X, Y = rotation.Y, Z = rotation.Z },
                SceneNumId = levelId,
                Hp = monsterHp
            },
            BattleInfo = new BATTLE_MGR_INFO
            {
                MsgGeneration = unchecked((uint)id),
                BattleInstId = id,
                PartInstInfo = new BATTLE_PART_INST_INFO()
            }
        };

        if (levelAttrs is not null)
        {
            foreach (var attr in levelAttrs)
            {
                var attrVal = oneHitKill && attr.AttrType == EndfieldConstants.AttrMaxHp
                    ? 1.0
                    : attr.AttrValue;
                monster.Attrs.Add(new ATTR_INFO
                {
                    AttrType = attr.AttrType,
                    BasicValue = attrVal,
                    Value = attrVal
                });
            }
        }

        if (enemyAttrs?.LevelIndependentAttributes?.Attrs is { Count: > 0 } indepAttrs)
        {
            foreach (var attr in indepAttrs)
            {
                monster.Attrs.Add(new ATTR_INFO
                {
                    AttrType = attr.AttrType,
                    BasicValue = attr.AttrValue,
                    Value = attr.AttrValue
                });
            }
        }

        return monster;
    }

    public async Task OnSceneLoadFinishAsync(PlayerSessionContext ctx, CS_SCENE_LOAD_FINISH req, CancellationToken ct)
    {
        if (req.SceneNumId != ctx.Player.Scene.LevelId)
        {
            _logger.LogDebug(
                "UID {Uid}: ignoring stale CS_SCENE_LOAD_FINISH for scene {ReqScene} (current={CurScene}).",
                ctx.Uid,
                req.SceneNumId,
                ctx.Player.Scene.LevelId);
            return;
        }

        await SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrEnterScene, ct);
        await RefreshVisibleObjectsAsync(ctx, ct);
    }

    public async Task OnMoveObjectMoveAsync(PlayerSessionContext ctx, CS_MOVE_OBJECT_MOVE req, CancellationToken ct)
    {
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        if (teamIdx < 0 || teamIdx >= charBag.Teams.Count)
            return;

        var leaderObjId = charBag.Teams[teamIdx].LeaderObjId;
        var sceneModified = false;

        foreach (var moveInfo in req.MoveInfo)
        {
            if (moveInfo.SceneNumId != ctx.Player.Scene.LevelId)
                continue;
            var motion = moveInfo.MotionInfo;
            if (motion?.Position is null || motion.Rotation is null)
                continue;

            var pos = new Vec3(motion.Position.X, motion.Position.Y, motion.Position.Z);
            var rot = new Vec3(motion.Rotation.X, motion.Rotation.Y, motion.Rotation.Z);
            if (!LevelState.IsFinite(pos) || !LevelState.IsFinite(rot))
            {
                _logger.LogWarning("UID {Uid}: rejecting non-finite move coordinates for obj {ObjId}.", ctx.Uid, moveInfo.Objid);
                continue;
            }

            if (!ctx.Level.TryMoveObject(moveInfo.Objid, pos, rot))
                continue;

            if (moveInfo.Objid == leaderObjId)
            {
                ctx.Player.Scene.Position = [pos.X, pos.Y, pos.Z];
                ctx.Player.Scene.Rotation = [rot.X, rot.Y, rot.Z];
                if (motion.State == MOTION_STATE.MotionWalk)
                    sceneModified = true;
            }
        }

        if (sceneModified)
        {
            ctx.MarkMoveSavePending();
            if (ctx.ShouldPersistMoveNow(MoveSaveThrottleMs))
            {
                try
                {
                    await ctx.SaveAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ctx.DeferMoveSaveRetry();
                    _logger.LogWarning(
                        ex,
                        "UID {Uid}: transient save failure during movement; keeping session alive and retrying later.",
                        ctx.Uid);
                }
            }
        }
    }

    public Task OnSceneRepatriateAsync(PlayerSessionContext ctx, CS_SCENE_REPATRIATE req, CancellationToken ct) =>
        RepatriateInSceneAsync(
            ctx,
            req,
            TeleportReasonServerRepatriate,
            allowLastSafeZone: true,
            ct);

    public async Task RepatriateInSceneAsync(
        PlayerSessionContext ctx,
        CS_SCENE_REPATRIATE req,
        int teleportReason,
        bool allowLastSafeZone,
        CancellationToken ct)
    {
        var sceneNumId = req.SceneNumId != 0 ? req.SceneNumId : ctx.Player.Scene.LevelId;
        if (ctx.Player.Scene.LevelId != sceneNumId)
            return;
        if (!ctx.Assets.LevelsByNumId.TryGetValue(sceneNumId, out var levelConfig))
            return;

        var (targetPos, targetRot, pointType) = ResolveRepatriateTarget(ctx.Player, levelConfig, sceneNumId, allowLastSafeZone);

        ctx.Player.Scene.Position = [targetPos.X, targetPos.Y, targetPos.Z];
        ctx.Player.Scene.Rotation = [targetRot.X, targetRot.Y, targetRot.Z];

        var activeTeamObjIds = new List<ulong>(4);
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        if (teamIdx >= 0 && teamIdx < charBag.Teams.Count)
        {
            foreach (var charObjId in charBag.Teams[teamIdx].CharObjIds)
            {
                activeTeamObjIds.Add(charObjId);
                ctx.Level.TryMoveObject(charObjId, targetPos, targetRot);
            }
        }

        await ctx.SaveAsync(ct);

        // 1. Send SC_SCENE_REPATRIATE first so client GameplayNetwork._Handle_Repatriate clears
        //    repatriate/water buffs (FinishBuffOnRepatriate) and records the pre-teleport dead point.
        await ctx.SendAsync(new SC_SCENE_REPATRIATE
        {
            SceneNumId = sceneNumId,
            RepatriateSource = req.RepatriateSource,
            UsingPointType = pointType
        }, ct);

        // 2. Send in-scene SC_SCENE_TELEPORT echoing PassThroughData intact so client
        //    LoadFinishStep.DoExecute -> TeleportProcessor.InvokeTeleportCallback invokes
        //    RepatriateManager._OnRepatriateTpCallback() to fade out the black screen!
        var tpUuid = (ulong)Interlocked.Increment(ref _nextTeleportUuid);
        var tpMsg = new SC_SCENE_TELEPORT
        {
            SceneNumId = sceneNumId,
            Position = new VECTOR { X = targetPos.X, Y = targetPos.Y, Z = targetPos.Z },
            Rotation = new VECTOR { X = targetRot.X, Y = targetRot.Y, Z = targetRot.Z },
            ServerTime = (uint)Math.Max(0L, PlayerSessionContext.ServerTimeSec()),
            TeleportReason = teleportReason,
            TpUuid = tpUuid,
            PassThroughData = req.PassThroughData?.Clone() ?? new PASS_THROUGH_DATA()
        };
        tpMsg.ObjIdList.AddRange(activeTeamObjIds);

        _logger.LogInformation(
            "UID {Uid}: repatriating in scene {SceneNumId} (source={Source}, reason={Reason}, pointType={PointType}, tpUuid={TpUuid}) to ({X:F2}, {Y:F2}, {Z:F2}).",
            ctx.Uid,
            sceneNumId,
            req.RepatriateSource,
            teleportReason,
            pointType,
            tpUuid,
            targetPos.X,
            targetPos.Y,
            targetPos.Z);

        await ctx.SendAsync(tpMsg, ct);
    }

    private static (Vec3 Pos, Vec3 Rot, SCENE_CHECKPOINT_TYPE PointType) ResolveRepatriateTarget(
        PlayerSaveData player,
        LevelConfigData levelConfig,
        int sceneNumId,
        bool allowLastSafeZone)
    {
        var fallbackRot = LevelState.IsFinite(levelConfig.PlayerInitRot)
            ? levelConfig.PlayerInitRot
            : new Vec3(0f, 0f, 0f);
        var pois = player.WorldPois;
        if (allowLastSafeZone &&
            pois is not null &&
            pois.LastSafeZoneSceneId == sceneNumId &&
            pois.LastSafeZonePos is { Length: >= 3 } szPos &&
            float.IsFinite(szPos[0]) &&
            float.IsFinite(szPos[1]) &&
            float.IsFinite(szPos[2]))
        {
            var szRot = pois.LastSafeZoneRot is { Length: >= 3 } r &&
                float.IsFinite(r[0]) &&
                float.IsFinite(r[1]) &&
                float.IsFinite(r[2])
                ? new Vec3(r[0], r[1], r[2])
                : fallbackRot;
            return (new Vec3(szPos[0], szPos[1], szPos[2]), szRot, SCENE_CHECKPOINT_TYPE.LastSafeZonePoint);
        }

        SpCheckpointRecord? latestCheckpoint = null;
        if (pois?.SpCheckpoints is { Count: > 0 } checkpoints)
        {
            foreach (var cp in checkpoints.Values)
            {
                if (cp is null ||
                    cp.SceneNumId != sceneNumId ||
                    cp.Pos is not { Length: >= 3 } ||
                    !float.IsFinite(cp.Pos[0]) ||
                    !float.IsFinite(cp.Pos[1]) ||
                    !float.IsFinite(cp.Pos[2]))
                {
                    continue;
                }

                if (latestCheckpoint is null || cp.ModifyTime >= latestCheckpoint.ModifyTime)
                    latestCheckpoint = cp;
            }
        }

        if (latestCheckpoint is not null)
        {
            var cpRot = latestCheckpoint.Rot is { Length: >= 3 } r &&
                float.IsFinite(r[0]) &&
                float.IsFinite(r[1]) &&
                float.IsFinite(r[2])
                ? new Vec3(r[0], r[1], r[2])
                : fallbackRot;
            return (
                new Vec3(latestCheckpoint.Pos[0], latestCheckpoint.Pos[1], latestCheckpoint.Pos[2]),
                cpRot,
                SCENE_CHECKPOINT_TYPE.SavePoint);
        }

        var fallbackPos = LevelState.IsFinite(levelConfig.PlayerInitPos)
            ? levelConfig.PlayerInitPos
            : new Vec3(0f, 0f, 0f);
        return (fallbackPos, fallbackRot, SCENE_CHECKPOINT_TYPE.LevelStartPoint);
    }

    public async Task TeleportToPositionAsync(
        PlayerSessionContext ctx,
        int levelId,
        float x,
        float y,
        float z,
        CancellationToken ct = default,
        PASS_THROUGH_DATA? passThroughData = null)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        {
            _logger.LogWarning("UID {Uid}: rejecting teleport to non-finite coordinates ({X}, {Y}, {Z}).", ctx.Uid, x, y, z);
            return;
        }

        // Cleanly exit any active dungeon when teleporting to a different scene so the overworld
        // never inherits a stale SCENE_IMPL_DUNGEON state or stuck exit/evacuate button.
        var hasActiveSession = _activeDungeons.TryGetForSession(ctx, out var activeDungeon) && activeDungeon is not null;
        var savedDungeonId = ctx.Player.Dungeon.ActiveDungeonId;
        if (hasActiveSession || !string.IsNullOrEmpty(savedDungeonId))
        {
            var activeDungeonSceneNumId = activeDungeon?.SceneNumId ?? 0;
            if (activeDungeonSceneNumId <= 0 && !string.IsNullOrEmpty(savedDungeonId))
                activeDungeonSceneNumId = ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, savedDungeonId);

            var leavingDungeonScene = activeDungeonSceneNumId > 0
                ? levelId != activeDungeonSceneNumId
                : levelId != ctx.Player.Scene.LevelId;

            if (leavingDungeonScene)
            {
                var leavingDungeonId = !string.IsNullOrWhiteSpace(savedDungeonId)
                    ? savedDungeonId
                    : activeDungeon?.GameId ?? "";
                ctx.Player.Dungeon.ActiveDungeonId = "";
                _activeDungeons.TryRemoveForGeneration(ctx.Uid, ctx.SessionGeneration, out var removedSession);
                var leaveSession = removedSession ?? activeDungeon;
                RecordSettledDungeonFromSession(ctx.Uid, leaveSession, PlayerSessionContext.ServerTimeSec());
                if (activeDungeonSceneNumId > 0)
                    ClearSceneCheckpoints(ctx.Player, activeDungeonSceneNumId);

                _logger.LogInformation(
                    "UID {Uid}: leaving active dungeon '{DungeonId}' on teleport to scene {TargetLevelId}.",
                    ctx.Uid,
                    leavingDungeonId,
                    levelId);

                if (!string.IsNullOrEmpty(leavingDungeonId) || leaveSession is not null)
                {
                    await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST
                    {
                        GameId = leavingDungeonId,
                        GameInstId = leaveSession?.GameInstId ?? "",
                        GameUniqueId = leaveSession?.GameUniqueId ?? 0L
                    }, ct);
                }
            }
        }

        ctx.Player.Scene.LevelId = levelId;
        ctx.Player.Scene.Position = [x, y, z];

        var targetDomainId = ctx.Assets.ResolveDomainForLevel(levelId);
        FactoryChapterState? switchedChapter = null;
        if (!string.IsNullOrEmpty(targetDomainId) &&
            !string.Equals(targetDomainId, ctx.Player.Factory.CurrentChapterId, StringComparison.Ordinal))
        {
            ctx.Player.Factory.CurrentChapterId = targetDomainId;
            switchedChapter = ctx.Player.Factory.GetOrAddChapter(targetDomainId);
        }

        await ctx.SaveAsync(ct);

        if (switchedChapter is not null)
        {
            await ctx.SendAsync(new SC_FACTORY_MODIFY_SCOPE
            {
                ScopeName = 1,
                CurrentChapterId = targetDomainId
            }, ct);

            var (powerGen, powerCost, isStopped) = LoginSyncService.ComputeChapterPower(switchedChapter);
            await ctx.SendAsync(new SC_FACTORY_HS
            {
                Tms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ChapterId = targetDomainId,
                Blackboard = new SCD_FACTORY_HS_BB
                {
                    Power = new SCD_FACTORY_HS_BB_POWER
                    {
                        PowerGenLastSec = powerGen,
                        PowerCostSum = powerCost,
                        PowerSaveMax = 100_000,
                        PowerSaveCurrent = switchedChapter.PowerSaveCurrent,
                        IsStopByPower = isStopped,
                        BackupLastStartTs = switchedChapter.BackupLastStartTs
                    }
                }
            }, ct);
        }

        await BeginChangeSceneAsync(ctx, ct, passThroughData);
    }

    public async Task OnSceneTeleportAsync(PlayerSessionContext ctx, CS_SCENE_TELEPORT req, CancellationToken ct)
    {
        if (!ctx.Assets.TeleportValidations.TryGetValue(req.TpPosId, out var tpData))
        {
            _logger.LogWarning("UID {Uid}: invalid teleport id '{TpPosId}'.", ctx.Uid, req.TpPosId);
            return;
        }

        int targetSceneNumId;
        if (!string.IsNullOrWhiteSpace(tpData.SceneId) &&
            ctx.Assets.LevelsByStrId.TryGetValue(tpData.SceneId, out var authLevel))
        {
            targetSceneNumId = authLevel.IdNum;
            if (req.SceneNumId != 0 && req.SceneNumId != targetSceneNumId)
            {
                _logger.LogWarning(
                    "UID {Uid}: teleport '{TpPosId}' requested scene {ReqScene}, overriding with authoritative scene '{SceneId}' ({AuthScene}).",
                    ctx.Uid, req.TpPosId, req.SceneNumId, tpData.SceneId, targetSceneNumId);
            }
        }
        else if (ctx.Assets.LevelsByNumId.ContainsKey(req.SceneNumId))
        {
            targetSceneNumId = req.SceneNumId;
        }
        else
        {
            _logger.LogWarning(
                "UID {Uid}: teleport '{TpPosId}' resolved unknown scene '{SceneId}' (req={ReqScene}).",
                ctx.Uid, req.TpPosId, tpData.SceneId ?? "", req.SceneNumId);
            return;
        }

        var pos = tpData.Position;
        if (!LevelState.IsFinite(pos))
        {
            _logger.LogWarning("UID {Uid}: teleport '{TpPosId}' has non-finite coordinates.", ctx.Uid, req.TpPosId);
            return;
        }

        _logger.LogInformation(
            "UID {Uid}: teleporting to scene '{SceneId}' (numId={NumId}) pos=({X}, {Y}, {Z}).",
            ctx.Uid,
            tpData.SceneId ?? "unknown",
            targetSceneNumId,
            pos.X,
            pos.Y,
            pos.Z);

        await TeleportToPositionAsync(ctx, targetSceneNumId, pos.X, pos.Y, pos.Z, ct, req.PassThroughData);
    }

    private static void PackCharacterSkills(
        BATTLE_MGR_INFO battleInfo,
        AssetManager assets,
        string templateId,
        CharRecord? ch)
    {
        ulong instSeq = 101;
        var potentialLv = ch is not null ? Math.Max(1, (int)ch.PotentialLevel) : 1;

        if (assets.CharSkillMap.TryGetValue(templateId, out var skills))
        {
            foreach (var name in skills.AllSkills)
            {
                var skillLv = ch is not null && ch.SkillLevels.TryGetValue(name, out var slv) && slv > 0
                    ? slv
                    : 1;
                battleInfo.SkillList.Add(MakeServerSkill(name, instSeq++, skillLv, potentialLv));
            }
        }

        foreach (var commonSkill in assets.CommonCharacterSkills)
        {
            battleInfo.SkillList.Add(MakeServerSkill(commonSkill.SkillId, instSeq++, 1, potentialLv));
        }
    }

    private static SERVER_SKILL MakeServerSkill(string skillId, ulong instId, int level = 1, int potentialLv = 1) => new()
    {
        SkillId = new TEMPLATE_ID
        {
            StrId = skillId,
            Type = BATTLE_ACTION_OWNER_TYPE.Skill
        },
        Blackboard = new BATTLE_BLACKBOARD(),
        InstId = instId,
        Level = Math.Max(1, level),
        Source = BATTLE_SKILL_SOURCE.Default,
        PotentialLv = Math.Max(1, potentialLv),
        IsEnable = true
    };
}
