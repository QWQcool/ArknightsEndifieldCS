using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Runtime.CompilerServices;
using Endfield.Proto;
using Endfield.Server.Assets;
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
    public const long MoveSaveThrottleMs = 3000;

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

    private static readonly ConditionalWeakTable<AssetManager, IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>>>
        ServerInteractivesCache = new();

    private readonly ILogger<SceneService> _logger;
    private readonly TrainerStateStore _trainers;
    private readonly ActiveDungeonRegistry _activeDungeons;
    private readonly ConcurrentDictionary<string, SettledDungeonRunInfo> _lastSettledDungeons =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _settledDungeonLock = new();
    private readonly ConcurrentDictionary<string, (int LevelId, HashSet<ulong> BrokenIds)> _visitBrokenInteractives =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _visitBrokenLock = new();

    public SceneService(
        ILogger<SceneService> logger,
        TrainerStateStore trainers,
        ActiveDungeonRegistry activeDungeons)
    {
        _logger = logger;
        _trainers = trainers;
        _activeDungeons = activeDungeons;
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

    public async Task BeginChangeSceneAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        ctx.Level.Reset();
        ClearVisitBrokenInteractives(ctx.Uid);
        RespawnCharTeam(ctx);

        var scene = ctx.Player.Scene;
        var pos = new VECTOR
        {
            X = scene.Position.Length > 0 ? scene.Position[0] : 0f,
            Y = scene.Position.Length > 1 ? scene.Position[1] : 0f,
            Z = scene.Position.Length > 2 ? scene.Position[2] : 0f
        };

        await ctx.SendAsync(new SC_CHANGE_SCENE_BEGIN_NOTIFY
        {
            SceneNumId = scene.LevelId,
            Position = pos,
            PassThroughData = new PASS_THROUGH_DATA()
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
            PassThroughData = new PASS_THROUGH_DATA()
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

    public async Task RefreshVisibleObjectsAsync(PlayerSessionContext ctx, CancellationToken ct)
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

        if (hasActiveDungeonInScene)
            return;

        var interactivesByLevel = GetServerInteractivesByLevel(ctx.Assets);
        if (!interactivesByLevel.TryGetValue(levelId, out var interactives) || interactives.Count == 0)
            return;

        var pois = ctx.Player.WorldPois;
        var interactiveContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
        foreach (var (entityId, info) in interactives)
        {
            if (string.IsNullOrEmpty(info.DetailId))
                continue;
            if (IsInteractiveBrokenInCurrentVisit(ctx.Uid, levelId, entityId))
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

            if (interactiveContainer.InteractiveList.Count >= ObjectsPerEnterViewMessage)
            {
                await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = interactiveContainer }, ct);
                interactiveContainer = new SCENE_OBJECT_DETAIL_CONTAINER();
            }
        }

        if (interactiveContainer.InteractiveList.Count > 0)
        {
            await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = interactiveContainer }, ct);
        }
    }

    public static IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> GetServerInteractivesByLevel(
        AssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        return ServerInteractivesCache.GetValue(assets, BuildServerInteractivesByLevel);
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> BuildServerInteractivesByLevel(
        AssetManager assets)
    {
        var grouped = new Dictionary<int, List<(ulong EntityId, WorldEntityBriefInfo Info)>>();
        var seenByLevel = new Dictionary<int, HashSet<ulong>>();

        void AddInteractive(int levelId, ulong entityId, WorldEntityBriefInfo info)
        {
            if (string.IsNullOrEmpty(info.DetailId))
                return;
            if (!seenByLevel.TryGetValue(levelId, out var seen))
            {
                seen = [];
                seenByLevel[levelId] = seen;
            }
            if (!seen.Add(entityId))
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

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>)kv.Value);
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

    private static bool IsPermanentlyConsumedInteractive(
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
            (spRec.HpRatio == 0UL ||
             spRec.State is > 0 ||
             spRec.LastOpType == (int)SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak))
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

    public void ClearVisitBrokenInteractives(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_visitBrokenLock)
        {
            _visitBrokenInteractives.TryRemove(uid, out _);
        }
    }

    public bool TryMarkInteractiveBrokenInCurrentVisit(string uid, int levelId, ulong entityId)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityId == 0)
            return false;

        lock (_visitBrokenLock)
        {
            if (!_visitBrokenInteractives.TryGetValue(uid, out var entry) || entry.LevelId != levelId)
            {
                entry = (levelId, []);
                _visitBrokenInteractives[uid] = entry;
            }
            return entry.BrokenIds.Add(entityId);
        }
    }

    public bool IsInteractiveBrokenInCurrentVisit(string uid, int levelId, ulong entityId)
    {
        if (string.IsNullOrWhiteSpace(uid) || entityId == 0)
            return false;

        lock (_visitBrokenLock)
        {
            return _visitBrokenInteractives.TryGetValue(uid, out var entry) &&
                   entry.LevelId == levelId &&
                   entry.BrokenIds.Contains(entityId);
        }
    }

    public void ClearLastSettledDungeonRun(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        lock (_settledDungeonLock)
        {
            _lastSettledDungeons.TryRemove(uid, out _);
        }
    }

    public void RecordSettledDungeonRun(
        string uid,
        string gameId,
        long gameUniqueId,
        bool isPass,
        int passTime,
        bool rewardsGranted,
        long settledAtSec)
    {
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(gameId))
            return;

        lock (_settledDungeonLock)
        {
            if (_lastSettledDungeons.TryGetValue(uid, out var existing) &&
                string.Equals(existing.GameId, gameId, StringComparison.Ordinal) &&
                (gameUniqueId == 0L || existing.GameUniqueId == 0L || existing.GameUniqueId == gameUniqueId))
            {
                _lastSettledDungeons[uid] = new SettledDungeonRunInfo(
                    GameId: gameId,
                    GameUniqueId: gameUniqueId != 0L ? gameUniqueId : existing.GameUniqueId,
                    IsPass: existing.IsPass,
                    PassTime: existing.PassTime > 0 ? existing.PassTime : passTime,
                    RewardsGranted: existing.RewardsGranted || rewardsGranted,
                    SettledAtSec: existing.SettledAtSec > 0 ? existing.SettledAtSec : settledAtSec);
                return;
            }

            _lastSettledDungeons[uid] = new SettledDungeonRunInfo(
                GameId: gameId,
                GameUniqueId: gameUniqueId,
                IsPass: isPass,
                PassTime: Math.Max(1, passTime),
                RewardsGranted: rewardsGranted,
                SettledAtSec: settledAtSec);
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
            passTime: session.PassTime > 0 ? session.PassTime : 1,
            rewardsGranted: session.RewardsGranted,
            settledAtSec: settledAtSec);
    }

    public bool TryMarkSettledDungeonRewardsGranted(string uid, string gameId)
    {
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(gameId))
            return false;

        lock (_settledDungeonLock)
        {
            if (!_lastSettledDungeons.TryGetValue(uid, out var existing) ||
                !string.Equals(existing.GameId, gameId, StringComparison.Ordinal) ||
                !existing.IsPass ||
                existing.RewardsGranted)
            {
                return false;
            }

            _lastSettledDungeons[uid] = existing with { RewardsGranted = true };
            return true;
        }
    }

    public bool TryGetSettledDungeonRun(string uid, string? gameId, out SettledDungeonRunInfo info)
    {
        lock (_settledDungeonLock)
        {
            if (!string.IsNullOrWhiteSpace(uid) &&
                _lastSettledDungeons.TryGetValue(uid, out var existing) &&
                (string.IsNullOrWhiteSpace(gameId) ||
                 string.Equals(existing.GameId, gameId, StringComparison.Ordinal)))
            {
                info = existing;
                return true;
            }
        }

        info = default!;
        return false;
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

    public async Task OnSceneLoadFinishAsync(PlayerSessionContext ctx, CS_SCENE_LOAD_FINISH _, CancellationToken ct)
    {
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

    public async Task OnSceneRepatriateAsync(PlayerSessionContext ctx, CS_SCENE_REPATRIATE req, CancellationToken ct)
    {
        if (ctx.Player.Scene.LevelId != req.SceneNumId)
            return;
        if (!ctx.Assets.LevelsByNumId.TryGetValue(ctx.Player.Scene.LevelId, out var levelConfig))
            return;

        ctx.Player.Scene.Position = [levelConfig.PlayerInitPos.X, levelConfig.PlayerInitPos.Y, levelConfig.PlayerInitPos.Z];
        ctx.Player.Scene.Rotation = [levelConfig.PlayerInitRot.X, levelConfig.PlayerInitRot.Y, levelConfig.PlayerInitRot.Z];

        await ctx.SaveAsync(ct);
        await BeginChangeSceneAsync(ctx, ct);
    }

    public async Task TeleportToPositionAsync(
        PlayerSessionContext ctx,
        int levelId,
        float x,
        float y,
        float z,
        CancellationToken ct = default)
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

        await BeginChangeSceneAsync(ctx, ct);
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

        await TeleportToPositionAsync(ctx, targetSceneNumId, pos.X, pos.Y, pos.Z, ct);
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
