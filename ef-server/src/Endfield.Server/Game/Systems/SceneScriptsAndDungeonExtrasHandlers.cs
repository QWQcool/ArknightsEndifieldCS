using System.Collections.Concurrent;
using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Wave 2A handlers (33 handlers):
/// Scene scripts, monster spawners, summons, trigger volumes, safe zones, checkpoints, and item submit (16);
/// Game mechanics lifecycle, time freeze, lunchbox stamina storage, dungeon entrance/train,
/// focus mode, contingency contract tags, parkour collectibles, and season tower achievements (17).
/// </summary>
public sealed class SceneScriptsAndDungeonExtrasHandlers
{
    public const int BitsetDungeonEntranceTouched = 27;
    public const int DungeonRewardTypeExtra = 2;
    public const int DungeonRewardTypeFirstPass = 3;
    public const int DungeonRewardTypeHunterMode = 4;
    public const int RewardSourceDungeonFirstPass = 66;
    public const int RewardSourceDungeonMainReward = 67;
    public const int RewardSourceDungeonExtraReward = 68;

    private const int SummonObjType = 6;
    private const int LevelScriptStateInactive = 0;
    private const int LevelScriptStateActive = 1;
    private const int LevelScriptStateStarted = 2;
    private const int SeasonTowerDefaultSeasonId = 1;
    private const int SeasonTowerDefaultWeekId = 1;
    private const long SeasonTowerSeasonDurationSec = 30L * 86_400L;
    private const long SeasonTowerWeekDurationSec = 7L * 86_400L;
    private const long DefaultChallengeDurationSec = 600L;
    private const long DefaultForceLeaveGraceSec = 120L;

    private static readonly string SeasonTowerDefaultSeasonKey =
        SeasonTowerDefaultSeasonId.ToString(CultureInfo.InvariantCulture);

    private readonly SceneService _sceneService;
    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ActiveDungeonRegistry _activeDungeons;
    private readonly ILogger<SceneScriptsAndDungeonExtrasHandlers> _logger;

    // Bit 62 set (0x4100_0000_0000_0000L) marks dynamic summons so Unity skips static LevelData lookup
    // while remaining disjoint from dungeon enemies (0x4000_...) and positive signed 64-bit.
    private long _nextSummonEntityId = 0x4100_0000_0000_0000L;

    public SceneScriptsAndDungeonExtrasHandlers(
        SceneService sceneService,
        InventoryService inventory,
        TrainerStateStore trainers,
        ActiveDungeonRegistry activeDungeons,
        ILogger<SceneScriptsAndDungeonExtrasHandlers> logger)
    {
        _sceneService = sceneService;
        _inventory = inventory;
        _trainers = trainers;
        _activeDungeons = activeDungeons;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Builders (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SCD_GAME_MECHANICS_RECORD BuildGameMechanicsRecord(DungeonClearRecord rec)
    {
        ArgumentNullException.ThrowIfNull(rec);

        var proto = new SCD_GAME_MECHANICS_RECORD
        {
            GameId = rec.DungeonId ?? "",
            LastEnterGameTs = rec.LastEnterTs,
            BestPassTime = rec.BestPassTime,
            BestPassTs = rec.BestPassTs,
            IsPass = rec.IsPass,
            IsChallenged = rec.ClearCount > 0,
            IsActive = true,
            OnceRewardGot = rec.OnceRewardGot,
            CustomRewardIndex = rec.CustomRewardIndex,
            OnlyDirectPass = rec.OnlyDirectPass,
            BestScore = (int)Math.Clamp(rec.BestScore, int.MinValue, int.MaxValue)
        };

        var addedRewarded = new HashSet<int>();
        if (rec.RewardedIds is { Count: > 0 })
        {
            foreach (var rid in rec.RewardedIds)
            {
                if (rid > 0 && addedRewarded.Add(rid))
                    proto.RewardedIdList.Add(rid);
            }
        }
        if (rec.OnceRewardGot && addedRewarded.Add(DungeonRewardTypeFirstPass))
            proto.RewardedIdList.Add(DungeonRewardTypeFirstPass);

        if (rec.ParkourCollected is { Count: > 0 })
        {
            var parkourData = new GAME_MECHANICS_EXTRA_RECORD_PARKOUR_DATA();
            foreach (var (templateId, slotIds) in rec.ParkourCollected)
            {
                if (slotIds is not { Count: > 0 })
                    continue;

                var entry = new GAME_MECHANICS_EXTRA_RECORD_PARKOUR_COLLECTED_INTERACTIVE
                {
                    TemplateId = templateId ?? ""
                };
                entry.SlotIdList.AddRange(slotIds);
                parkourData.CollectedInteractiveList.Add(entry);
            }

            if (parkourData.CollectedInteractiveList.Count > 0)
                proto.ParkourData = parkourData;
        }

        return proto;
    }

    public static SC_SYNC_SEASON_TOWER_DUNGEON_INFO BuildSeasonTowerSyncMessage(PlayerSaveData player)
    {
        ArgumentNullException.ThrowIfNull(player);

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var msg = new SC_SYNC_SEASON_TOWER_DUNGEON_INFO
        {
            SeasonId = SeasonTowerDefaultSeasonId,
            WeekId = SeasonTowerDefaultWeekId,
            SeasonOpenTs = 0,
            SeasonCloseTs = nowSec + SeasonTowerSeasonDurationSec,
            WeekCloseTs = nowSec + SeasonTowerWeekDurationSec,
            SeasonBestStars = 0,
            CompleteAllPlusTasks = false
        };

        var towerRecords = player.Dungeon?.SeasonTowerRecords;
        var achieves = player.Dungeon?.SeasonTowerAchieves;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (towerRecords is { Count: > 0 })
        {
            foreach (var rec in towerRecords.Values.Where(r => r.SeasonId == SeasonTowerDefaultSeasonId))
            {
                if (string.IsNullOrWhiteSpace(rec.GroupId) || !seen.Add(rec.GroupId))
                    continue;
                msg.AchieveInfos.Add(new SEASON_TOWER_DUNGEON_GAME_ACHIEVE
                {
                    GameGroupId = rec.GroupId,
                    BestStars = rec.BestStars,
                    PassTs = rec.CompleteTs
                });
                msg.SeasonBestStars = Math.Max(msg.SeasonBestStars, rec.BestStars);
            }
        }
        if (achieves is { Count: > 0 })
        {
            foreach (var groupList in achieves.Values)
            {
                if (groupList is null)
                    continue;

                foreach (var groupId in groupList)
                {
                    if (string.IsNullOrWhiteSpace(groupId) || !seen.Add(groupId))
                        continue;

                    long passTs = 0;
                    if (player.Dungeon?.Records is { Count: > 0 } records &&
                        records.TryGetValue(groupId, out var rec))
                    {
                        passTs = rec.LastEnterTs;
                    }

                    msg.AchieveInfos.Add(new SEASON_TOWER_DUNGEON_GAME_ACHIEVE
                    {
                        GameGroupId = groupId,
                        BestStars = 0,
                        PassTs = passTs
                    });
                }
            }
        }

        return msg;
    }

    // -------------------------------------------------------------------------
    // Scene Script, Spawner, Summon, Trigger, Safe Zone & Submit Handlers (16)
    // -------------------------------------------------------------------------

    public async Task OnSceneMonsterSpawnerBeginWaveAsync(
        PlayerSessionContext ctx,
        CS_SCENE_MONSTER_SPAWNER_BEGIN_WAVE req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        _logger.LogDebug(
            "UID {Uid}: monster spawner begin wave scene={Scene} spawner={SpawnerId} wave={WaveId}.",
            ctx.Uid,
            sceneNumId,
            req.SpawnerId,
            req.WaveId);

        await ctx.SendAsync(new SC_SCENE_MONSTER_SPAWNER_BEGIN_WAVE
        {
            SceneNumId = sceneNumId,
            SpawnerId = req.SpawnerId,
            WaveId = req.WaveId
        }, ct);
    }

    public async Task OnSceneMonsterSpawnerWaveConfirmCompleteAsync(
        PlayerSessionContext ctx,
        CS_SCENE_MONSTER_SPAWNER_WAVE_CONFIRM_COMPLETE req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        _logger.LogDebug(
            "UID {Uid}: monster spawner wave complete scene={Scene} spawner={SpawnerId} wave={WaveId}.",
            ctx.Uid,
            sceneNumId,
            req.SpawnerId,
            req.WaveId);

        await ctx.SendAsync(new SC_SCENE_MONSTER_SPAWNER_WAVE_COMPLETE
        {
            SceneNumId = sceneNumId,
            SpawnerId = req.SpawnerId,
            WaveId = req.WaveId
        }, ct);
    }

    public async Task OnSceneLeavePlaneAsync(
        PlayerSessionContext ctx,
        CS_SCENE_LEAVE_PLANE req,
        CancellationToken ct)
    {
        var dirty = false;
        if (req.Position is not null)
        {
            ctx.Player.Scene.Position = [req.Position.X, req.Position.Y, req.Position.Z];
            dirty = true;
        }

        if (req.Rotation is not null)
        {
            ctx.Player.Scene.Rotation = [req.Rotation.X, req.Rotation.Y, req.Rotation.Z];
            dirty = true;
        }

        _logger.LogDebug(
            "UID {Uid}: leave plane (posUpdated={Dirty}).",
            ctx.Uid,
            dirty);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnSceneSetLevelScriptActiveAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_LEVEL_SCRIPT_ACTIVE req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        var key = $"{sceneNumId}:{req.ScriptId}";
        var state = req.IsActive ? LevelScriptStateActive : LevelScriptStateInactive;

        var states = ctx.Player.WorldPois.LevelScriptStates ??= new Dictionary<string, int>(StringComparer.Ordinal);
        states[key] = state;

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_SCENE_LEVEL_SCRIPT_STATE_NOTIFY
        {
            SceneNumId = sceneNumId,
            ScriptId = req.ScriptId,
            State = state,
            IsComplete = false
        }, ct);
    }

    public async Task OnSceneSetLevelScriptStartAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_LEVEL_SCRIPT_START req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        var key = $"{sceneNumId}:{req.ScriptId}";

        var states = ctx.Player.WorldPois.LevelScriptStates ??= new Dictionary<string, int>(StringComparer.Ordinal);
        var state = req.IsStart
            ? LevelScriptStateStarted
            : (states.TryGetValue(key, out var prev) && prev == LevelScriptStateInactive
                ? LevelScriptStateInactive
                : LevelScriptStateActive);
        states[key] = state;

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_SCENE_LEVEL_SCRIPT_STATE_NOTIFY
        {
            SceneNumId = sceneNumId,
            ScriptId = req.ScriptId,
            State = state,
            IsComplete = false
        }, ct);
    }

    public async Task OnSceneLevelScriptEventTriggerAsync(
        PlayerSessionContext ctx,
        CS_SCENE_LEVEL_SCRIPT_EVENT_TRIGGER req,
        CancellationToken ct)
    {
        _logger.LogDebug(
            "UID {Uid}: level script event trigger scene={Scene} script={ScriptId} event='{EventName}'.",
            ctx.Uid,
            ResolveSceneNumId(ctx, req.SceneNumId),
            req.ScriptId,
            req.EventName);

        await ctx.SendAsync(new SC_SCENE_LEVEL_SCRIPT_EVENT_TRIGGER(), ct);
    }

    public async Task OnSceneInteractiveEventTriggerAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACTIVE_EVENT_TRIGGER req,
        CancellationToken ct)
    {
        _logger.LogDebug(
            "UID {Uid}: interactive event trigger scene={Scene} id={Id} event='{EventName}'.",
            ctx.Uid,
            ResolveSceneNumId(ctx, req.SceneNumId),
            req.Id,
            req.EventName);

        await ctx.SendAsync(new SC_SCENE_INTERACTIVE_EVENT_TRIGGER(), ct);
    }

    public async Task OnSceneSpawnSummonAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SPAWN_SUMMON req,
        CancellationToken ct)
    {
        var sceneNumId = ctx.Player.Scene.LevelId;
        var entityId = unchecked((ulong)Interlocked.Increment(ref _nextSummonEntityId));
        var pos = CloneVectorOrFallback(req.Position, SceneService.GetLiveLeaderPosition(ctx));
        var rot = CloneVectorOrFallback(req.Rotation, SceneService.GetLiveLeaderRotation(ctx));

        var summon = new SCENE_SUMMON
        {
            CommonInfo = new SCENE_OBJECT_COMMON_INFO
            {
                Id = entityId,
                Type = SummonObjType,
                Templateid = req.SummonId ?? "",
                Position = pos,
                Rotation = rot,
                SceneNumId = sceneNumId,
                Hp = 100.0
            },
            BattleInfo = new BATTLE_MGR_INFO
            {
                MsgGeneration = unchecked((uint)entityId),
                BattleInstId = entityId,
                PartInstInfo = new BATTLE_PART_INST_INFO()
            },
            CastSkillId = req.SkillId ?? "",
            Blackboard = req.Blackboard?.Clone() ?? new BATTLE_BLACKBOARD()
        };

        await ctx.SendAsync(new SC_SCENE_CREATE_ENTITY
        {
            SceneNumId = sceneNumId,
            Id = entityId
        }, ct);

        var detail = new SCENE_OBJECT_DETAIL_CONTAINER();
        detail.SummonList.Add(summon);

        await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW
        {
            Detail = detail
        }, ct);
    }

    public async Task OnSceneInteractTreeAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACT_TREE req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.TreeTypeId))
            return;

        var pos = req.Position;
        var posKey = pos is not null
            ? FormattableString.Invariant($"{pos.X:F1},{pos.Y:F1},{pos.Z:F1}")
            : "0.0,0.0,0.0";
        var key = $"tree:{ctx.Player.Scene.LevelId}:{req.TreeTypeId}:{posKey}";

        var metas = ctx.Player.WorldPois.InteractiveMetas ??= new Dictionary<string, string>(StringComparer.Ordinal);
        metas[key] = req.IsBreaked ? "1" : "0";

        _logger.LogDebug(
            "UID {Uid}: interact tree '{TreeTypeId}' breaked={IsBreaked} key='{Key}'.",
            ctx.Uid,
            req.TreeTypeId,
            req.IsBreaked,
            key);

        await ctx.SaveAsync(ct);
    }

    public async Task OnSceneSetLastSafeZoneAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_LAST_SAFE_ZONE req,
        CancellationToken ct)
    {
        if (req.Position is not null &&
            float.IsFinite(req.Position.X) &&
            float.IsFinite(req.Position.Y) &&
            float.IsFinite(req.Position.Z))
        {
            ctx.Player.WorldPois.LastSafeZoneSceneId = ResolveSceneNumId(ctx, req.SceneNumId);
            ctx.Player.WorldPois.LastSafeZonePos = [req.Position.X, req.Position.Y, req.Position.Z];
            ctx.Player.WorldPois.LastSafeZoneRot = req.Rotation is not null &&
                float.IsFinite(req.Rotation.X) &&
                float.IsFinite(req.Rotation.Y) &&
                float.IsFinite(req.Rotation.Z)
                ? [req.Rotation.X, req.Rotation.Y, req.Rotation.Z]
                : [];
        }
        else
        {
            ctx.Player.WorldPois.LastSafeZoneSceneId = ResolveSceneNumId(ctx, req.SceneNumId);
            ctx.Player.WorldPois.LastSafeZonePos = [];
            ctx.Player.WorldPois.LastSafeZoneRot = [];
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnSceneClearLastSafeZoneAsync(
        PlayerSessionContext ctx,
        CS_SCENE_CLEAR_LAST_SAFE_ZONE req,
        CancellationToken ct)
    {
        ctx.Player.WorldPois.LastSafeZoneSceneId = 0;
        ctx.Player.WorldPois.LastSafeZonePos = [];
        ctx.Player.WorldPois.LastSafeZoneRot = [];

        await ctx.SaveAsync(ct);
    }

    public async Task OnSceneUpdateScriptTaskProgressAsync(
        PlayerSessionContext ctx,
        CS_SCENE_UPDATE_SCRIPT_TASK_PROGRESS req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        var rsp = new SC_SCENE_LEVEL_SCRIPT_TASK_PROGRESS_UPDATE
        {
            SceneNumId = sceneNumId,
            ScriptId = req.ScriptId,
            TaskId = req.TaskId ?? ""
        };

        foreach (var op in req.ObjectiveValueOps)
        {
            if (string.IsNullOrWhiteSpace(op.ConditionId))
                continue;

            rsp.ConditionCompletedMap[op.ConditionId] = op.Value > 0;
        }

        await ctx.SendAsync(rsp, ct);
    }

    public async Task OnSceneTouchTriggerVolumeReqAsync(
        PlayerSessionContext ctx,
        CS_SCENE_TOUCH_TRIGGER_VOLUME_REQ req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        var key = $"{sceneNumId}:{req.ScriptId}:{req.ScriptLocalId}";

        var counts = ctx.Player.WorldPois.TriggerVolumeCounts ??= new Dictionary<string, int>(StringComparer.Ordinal);
        counts.TryGetValue(key, out var count);

        if (!req.IsLeaveAction)
        {
            count++;
            counts[key] = count;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_SCENE_TOUCH_TRIGGER_VOLUME_RSP
        {
            SceneNumId = sceneNumId,
            ScriptId = req.ScriptId,
            ScriptLocalId = req.ScriptLocalId,
            IsLeaveAction = req.IsLeaveAction,
            IsHidden = false,
            TriggerCount = count,
            ErrorCode = 0,
            ErrorDetails = "",
            IsRoleInside = !req.IsLeaveAction
        }, ct);
    }

    public async Task OnSceneRefreshLsInteractiveMetaReqAsync(
        PlayerSessionContext ctx,
        CS_SCENE_REFRESH_LS_INTERACTIVE_META_REQ req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        var key = $"{sceneNumId}:{req.EntityId}";
        var metas = ctx.Player.WorldPois.InteractiveMetas ??= new Dictionary<string, string>(StringComparer.Ordinal);

        var meta = 0;
        if (metas.TryGetValue(key, out var rawMeta) && int.TryParse(rawMeta, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMeta))
        {
            meta = parsedMeta;
        }
        else if (ctx.Player.WorldPois.InteractiveClientMetas is { Count: > 0 } clientMetas &&
                 clientMetas.TryGetValue(req.EntityId, out var clientMeta))
        {
            meta = clientMeta;
            metas[key] = meta.ToString(CultureInfo.InvariantCulture);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_SCENE_UPDATE_INTERACTIVE_META
        {
            SceneNumId = sceneNumId,
            Id = req.EntityId,
            Meta = meta
        }, ct);
    }

    public async Task OnSceneClearCheckpointAsync(
        PlayerSessionContext ctx,
        CS_SCENE_CLEAR_CHECKPOINT req,
        CancellationToken ct)
    {
        var sceneNumId = ResolveSceneNumId(ctx, req.SceneNumId);
        _logger.LogDebug(
            "UID {Uid}: clear checkpoint scene={Scene} sourceUniqueId={SourceUniqueId}.",
            ctx.Uid,
            sceneNumId,
            req.SourceUniqueId);

        var checkpoints = ctx.Player.WorldPois?.SpCheckpoints;
        if (checkpoints is not { Count: > 0 })
            return;

        var removed = false;
        if (req.SourceUniqueId != 0)
        {
            var directKey = $"{sceneNumId}:{req.SourceUniqueId}";
            if (checkpoints.Remove(directKey))
            {
                removed = true;
            }
            else
            {
                var matchedBySource = checkpoints
                    .Where(kv => kv.Value is not null &&
                                 kv.Value.SceneNumId == sceneNumId &&
                                 kv.Value.ObjId == req.SourceUniqueId)
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var key in matchedBySource)
                    removed |= checkpoints.Remove(key);
            }
        }
        else
        {
            var scenePrefix = $"{sceneNumId}:";
            var sceneKeys = checkpoints
                .Where(kv => (kv.Value is not null && kv.Value.SceneNumId == sceneNumId) ||
                             kv.Key.StartsWith(scenePrefix, StringComparison.Ordinal))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in sceneKeys)
                removed |= checkpoints.Remove(key);
        }

        if (removed)
            await ctx.SaveAsync(ct);
    }

    public async Task OnSceneSubmitItemAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SUBMIT_ITEM req,
        CancellationToken ct)
    {
        var submitId = req.SubmitId ?? "";
        var chapterId = ctx.Player.Factory.CurrentChapterId;
        var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;

        // Pick the first fully affordable alternative term; reject without mutating if none can be afforded.
        SUBMIT_TERM? selectedTerm = null;
        var hasAnyNonEmptyTerm = false;
        foreach (var term in req.SubmitItemTermList)
        {
            if (term is null || term.SubmitItemList.Count == 0)
                continue;

            hasAnyNonEmptyTerm = true;
            if (noConsume || CanAffordSubmitTerm(ctx, term, chapterId))
            {
                selectedTerm = term;
                break;
            }
        }

        if (hasAnyNonEmptyTerm && selectedTerm is null)
        {
            await ctx.SendAsync(new SC_SCENE_SUBMIT_ITEM
            {
                SubmitId = submitId,
                Ret = false
            }, ct);
            return;
        }

        if (selectedTerm is not null && !noConsume)
        {
            var aggregated = AggregateSubmitTermCosts(selectedTerm);
            foreach (var (itemId, count) in aggregated)
            {
                if (InventoryService.IsWalletCurrency(itemId, ctx.Assets))
                    await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, itemId, count, ct);
                else if (_inventory.GetItemCount(ctx.Player, itemId) >= count)
                    await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, count, InventoryService.DefaultStackableDepotType, ct);
                else
                    await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, chapterId, itemId, -count, ct);
            }
        }

        if (!string.IsNullOrWhiteSpace(submitId))
        {
            var submitted = ctx.Player.WorldPois.SubmittedItems ??= [];
            if (!submitted.Contains(submitId, StringComparer.Ordinal))
                submitted.Add(submitId);
        }

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_SCENE_SUBMIT_ITEM
        {
            SubmitId = submitId,
            Ret = true
        }, ct);
    }

    // -------------------------------------------------------------------------
    // GameMechanics, Dungeon, Focus, Parkour, SeasonTower & Contingency (17)
    // -------------------------------------------------------------------------

    public async Task OnGameMechanicsReqActiveAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_ACTIVE req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        await ctx.SaveAsync(ct);

        await SendModifyRecordAsync(ctx, record, ct);
    }

    public async Task OnGameMechanicsDirectRewardReqAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_DIRECT_REWARD_REQ req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var dungeon);
        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        if (record.LastEnterTs == 0)
            record.LastEnterTs = PlayerSessionContext.ServerTimeSec();

        record.IsPass = true;
        record.OnlyDirectPass = true;
        if (record.ClearCount == 0)
            record.ClearCount = 1;

        if (!record.OnceRewardGot)
        {
            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.FirstPassRewardId))
            {
                await _inventory.GrantRewardByIdAsync(
                    ctx.Player,
                    ctx,
                    ctx.Assets,
                    dungeon.FirstPassRewardId,
                    multiplier: 1,
                    sendToast: true,
                    ct: ct,
                    rewardSourceType: RewardSourceDungeonFirstPass);
            }
            record.OnceRewardGot = true;
            AddDungeonRewardedId(record, DungeonRewardTypeFirstPass);
        }

        if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.RewardId))
        {
            await _inventory.GrantRewardByIdAsync(
                ctx.Player,
                ctx,
                ctx.Assets,
                dungeon.RewardId,
                multiplier: 1,
                sendToast: true,
                ct: ct,
                rewardSourceType: RewardSourceDungeonMainReward);
        }

        await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_GAME_MECHANICS_DIRECT_REWARD_RSP
        {
            GameId = gameId
        }, ct);
        await SendModifyRecordAsync(ctx, record, ct);
    }

    public async Task OnGameMechanicsNtfInstPrepareFinishAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_NTF_INST_PREPARE_FINISH req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        if (_activeDungeons.TryGetForSession(ctx, out var session) && session is not null)
        {
            session.StartChallenge(nowSec, nowSec + DefaultChallengeDurationSec);
        }

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_START
        {
            GameId = gameId,
            ChallengeStartTs = nowSec,
            ChallengeExpireTs = nowSec + DefaultChallengeDurationSec,
            PrepareChallengeSeconds = 0
        }, ct);
    }

    public async Task OnGameMechanicsReqSetCustomRewardIndexAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_SET_CUSTOM_REWARD_INDEX req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        record.CustomRewardIndex = Math.Max(0, req.CustomRewardIndex);

        await ctx.SaveAsync(ct);
        await SendModifyRecordAsync(ctx, record, ct);
    }

    public async Task OnGameMechanicsReqStopAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_STOP req,
        CancellationToken ct)
    {
        // Note: CS_GAME_MECHANICS_REQ_STOP uses CurGameId, not GameId.
        var gameId = ResolveGameId(ctx, req.CurGameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var passTime = ComputeSessionPassTimeMs(ctx, nowMs);

        if (_activeDungeons.TryGetForSession(ctx, out var session) &&
            session is not null &&
            string.Equals(session.GameId, gameId, StringComparison.Ordinal))
        {
            if (session.TryMarkCompleted(false, passTime))
            {
                _sceneService.RecordSettledDungeonRun(
                    ctx.Uid,
                    gameId,
                    session.GameUniqueId,
                    isPass: false,
                    passTime: passTime,
                    rewardsGranted: session.RewardsGranted,
                    settledAtSec: nowSec);
            }
        }

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
        {
            GameId = gameId,
            IsPass = false,
            ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
            PassTime = passTime,
            PassedExtraChallengeCount = 0
        }, ct);
    }

    public async Task OnGameMechanicsConfirmLeaveGameInstAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_CONFIRM_LEAVE_GAME_INST req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        _activeDungeons.TryRemoveForGeneration(ctx.Uid, ctx.SessionGeneration, out var session);
        if (string.IsNullOrWhiteSpace(gameId) && session is not null)
            gameId = session.GameId;

        _sceneService.RecordSettledDungeonFromSession(ctx.Uid, session, PlayerSessionContext.ServerTimeSec());

        var dirty = false;
        var dungeonSceneNumId = session?.SceneNumId > 0
            ? session.SceneNumId
            : ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, gameId);
        if (dungeonSceneNumId > 0)
            dirty |= SceneService.ClearSceneCheckpoints(ctx.Player, dungeonSceneNumId);

        if (!string.IsNullOrWhiteSpace(gameId) &&
            string.Equals(ctx.Player.Dungeon.ActiveDungeonId, gameId, StringComparison.Ordinal))
        {
            ctx.Player.Dungeon.ActiveDungeonId = "";
            dirty = true;
        }

        if (dirty)
            await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST
        {
            GameId = gameId,
            GameInstId = session?.GameInstId ?? "",
            GameUniqueId = session?.GameUniqueId ?? 0L
        }, ct);
    }

    public async Task OnGameMechanicsNtfInstPreCompletionAckAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId) &&
            _sceneService.TryGetSettledDungeonRun(ctx.Uid, null, out var fallbackSettled))
        {
            gameId = fallbackSettled.GameId;
        }
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var nowSec = req.ChallengeCompleteTs > 0
            ? (req.ChallengeCompleteTs > 10_000_000_000L ? req.ChallengeCompleteTs / 1000L : req.ChallengeCompleteTs)
            : PlayerSessionContext.ServerTimeSec();
        var nowMs = req.ChallengeCompleteTs > 0
            ? (req.ChallengeCompleteTs > 10_000_000_000L ? req.ChallengeCompleteTs : req.ChallengeCompleteTs * 1000L)
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var passTime = ComputeSessionPassTimeMs(ctx, nowMs);

        ActiveDungeonInstance? session = null;
        if (_activeDungeons.TryGetForSession(ctx, out var active) &&
            active is not null &&
            string.Equals(active.GameId, gameId, StringComparison.Ordinal))
        {
            session = active;
        }

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        if (record.LastEnterTs == 0)
            record.LastEnterTs = nowSec;

        bool effectiveIsPass;
        int effectivePassTime;

        if (session is not null)
        {
            if (session.TryMarkCompleted(true, passTime))
            {
                effectiveIsPass = true;
                effectivePassTime = passTime;
                record.IsPass = true;
                record.ClearCount++;
                if (record.BestPassTime <= 0 || passTime < record.BestPassTime)
                {
                    record.BestPassTime = passTime;
                    record.BestPassTs = nowSec;
                }

                _sceneService.RecordSettledDungeonRun(
                    ctx.Uid,
                    gameId,
                    session.GameUniqueId,
                    isPass: true,
                    passTime: passTime,
                    rewardsGranted: session.RewardsGranted,
                    settledAtSec: nowSec,
                    sessionGeneration: ctx.SessionGeneration);

                await ctx.SaveAsync(ct);
            }
            else
            {
                effectiveIsPass = session.IsPass;
                effectivePassTime = session.PassTime > 0 ? session.PassTime : passTime;
            }
        }
        else if (_sceneService.TryGetSettledDungeonRun(ctx.Uid, gameId, out var settledRun))
        {
            effectiveIsPass = settledRun.IsPass;
            effectivePassTime = settledRun.PassTime > 0 ? settledRun.PassTime : passTime;
        }
        else
        {
            effectiveIsPass = true;
            effectivePassTime = passTime;
            record.IsPass = true;
            record.ClearCount++;
            if (record.BestPassTime <= 0 || passTime < record.BestPassTime)
            {
                record.BestPassTime = passTime;
                record.BestPassTs = nowSec;
            }

            _sceneService.RecordSettledDungeonRun(
                ctx.Uid,
                gameId,
                gameUniqueId: 0L,
                isPass: true,
                passTime: passTime,
                rewardsGranted: false,
                settledAtSec: nowSec,
                sessionGeneration: ctx.SessionGeneration);

            await ctx.SaveAsync(ct);
        }

        // Send SC_GAME_MECHANICS_MODIFY_RECORDS before SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE so
        // BaseSubGame._UpdatePassInfo always finds SubGameRecord and sees the updated bestPassTimestamp.
        await SendModifyRecordAsync(ctx, record, ct);
        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
        {
            GameId = gameId,
            IsPass = effectiveIsPass,
            ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
            PassTime = effectivePassTime,
            PassedExtraChallengeCount = 0
        }, ct);
    }

    public async Task OnGameTimeFreezeStartReqAsync(
        PlayerSessionContext ctx,
        CS_GAME_TIME_FREEZE_START_REQ req,
        CancellationToken ct)
    {
        var reasons = ctx.Player.Dungeon.TimeFreezeReasons ??= [];
        if (!reasons.Contains(req.Reason))
        {
            reasons.Add(req.Reason);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_GAME_TIME_FREEZE_START_RSP
        {
            Reason = req.Reason,
            InTimeFreeze = reasons.Count > 0
        }, ct);
    }

    public async Task OnGameTimeFreezeEndReqAsync(
        PlayerSessionContext ctx,
        CS_GAME_TIME_FREEZE_END_REQ req,
        CancellationToken ct)
    {
        var reasons = ctx.Player.Dungeon.TimeFreezeReasons ??= [];
        var removed = reasons.RemoveAll(r => r == req.Reason);
        if (removed > 0)
            await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_GAME_TIME_FREEZE_END_RSP
        {
            Reason = req.Reason,
            InTimeFreeze = reasons.Count > 0
        }, ct);
    }

    public async Task OnDungeonRestoreApAsync(
        PlayerSessionContext ctx,
        CS_DUNGEON_RESTORE_AP req,
        CancellationToken ct)
    {
        // Proto contract (SC_DUNGEON_RESTORE_AP_RSP) converts empty lunchboxes + stamina into full lunchboxes.
        var dungeonConst = ctx.Assets.Extracted.DungeonConst ?? new DungeonConstData();
        var emptyId = string.IsNullOrWhiteSpace(dungeonConst.EmptyLunchBoxItemId)
            ? "item_ap_feed_in"
            : dungeonConst.EmptyLunchBoxItemId;
        var fullId = string.IsNullOrWhiteSpace(dungeonConst.FullLunchBoxItemId)
            ? "item_ap_take_out"
            : dungeonConst.FullLunchBoxItemId;
        var staminaPerBox = dungeonConst.RestoreStaminaInAnEmptyLunchBox > 0
            ? dungeonConst.RestoreStaminaInAnEmptyLunchBox
            : 120;
        var maxFull = dungeonConst.MaxFullLunchBoxCount > 0
            ? dungeonConst.MaxFullLunchBoxCount
            : 10;

        var requestedEmptyId = string.IsNullOrWhiteSpace(req.LunchBoxItemId) ? emptyId : req.LunchBoxItemId;
        if (string.Equals(requestedEmptyId, fullId, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "UID {Uid}: CS_DUNGEON_RESTORE_AP received full lunchbox id '{ItemId}' instead of empty box '{EmptyId}'.",
                ctx.Uid,
                requestedEmptyId,
                emptyId);
            await SendEmptyRestoreApAsync(ctx, ct);
            return;
        }

        var trainer = _trainers.GetOrDefault(ctx.Uid);
        var requestedCount = Math.Max(1, req.Count);
        var currentFull = _inventory.GetItemCount(ctx.Player, fullId);
        var effectiveCount = Math.Min(requestedCount, Math.Max(0, maxFull - currentFull));

        if (effectiveCount > 0 && !trainer.InfiniteStamina)
        {
            var affordableByStamina = (int)(ctx.Player.Adventure.CurStamina / (ulong)staminaPerBox);
            effectiveCount = Math.Min(effectiveCount, affordableByStamina);
        }

        if (effectiveCount > 0 && !trainer.NoItemConsume)
        {
            var emptyOwned = _inventory.GetItemCount(ctx.Player, requestedEmptyId);
            effectiveCount = Math.Min(effectiveCount, emptyOwned);
        }

        if (effectiveCount <= 0)
        {
            await SendEmptyRestoreApAsync(ctx, ct);
            return;
        }

        var staminaCost = effectiveCount * staminaPerBox;
        await _inventory.TryConsumeStackableItemAsync(
            ctx.Player, ctx, requestedEmptyId, effectiveCount, InventoryService.DefaultStackableDepotType, ct);
        await _inventory.ModifyStaminaAsync(ctx.Player, ctx, -staminaCost, ct);
        await _inventory.AddStackableItemAsync(
            ctx.Player, ctx, fullId, effectiveCount, InventoryService.DefaultStackableDepotType, ct);

        await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_DUNGEON_RESTORE_AP_RSP
        {
            CostEmptyLunchBoxItem = new ITEM_BUNDLE { Id = requestedEmptyId, Count = effectiveCount },
            CostStamina = trainer.InfiniteStamina ? 0 : staminaCost,
            RewardFullLunchBoxItem = new ITEM_BUNDLE { Id = fullId, Count = effectiveCount }
        }, ct);
    }

    public async Task OnDungeonTouchEntranceAsync(
        PlayerSessionContext ctx,
        CS_DUNGEON_TOUCH_ENTRANCE req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.DungeonSeriesId))
            return;

        var dirty = false;
        var touched = ctx.Player.WorldPois.TouchedDungeonEntrances ??= [];
        if (!touched.Contains(req.DungeonSeriesId, StringComparer.Ordinal))
        {
            touched.Add(req.DungeonSeriesId);
            dirty = true;
        }

        int? seriesBit = null;
        if (ctx.Assets.StrIdNumCategories.TryGetValue("dungeon_series_id", out var seriesMap) &&
            seriesMap.TryGetValue(req.DungeonSeriesId, out var numId) &&
            numId >= 0)
        {
            seriesBit = numId;
            ctx.Player.Bitset ??= [];
            var existing = ctx.Player.Bitset.TryGetValue(BitsetDungeonEntranceTouched, out var bits)
                ? new HashSet<int>(bits.Where(b => b >= 0))
                : [];
            if (existing.Add(numId))
            {
                ctx.Player.Bitset[BitsetDungeonEntranceTouched] = existing.OrderBy(x => x).ToList();
                dirty = true;
            }
        }

        if (dirty)
            await ctx.SaveAsync(ct);

        // Always echo SC_BITSET_ADD(BitsetType.DungeonEntranceTouched = 27) when the client sends
        // CS_DUNGEON_TOUCH_ENTRANCE so DungeonManager.OnTouchedDungeonSeriesAdd activates the rift
        // and immediately opens the Dungeon Entry UI panel.
        if (seriesBit is int bitValue)
        {
            await ctx.SendAsync(new SC_BITSET_ADD
            {
                Type = BitsetDungeonEntranceTouched,
                Source = 0,
                Value = { (uint)bitValue }
            }, ct);
        }
    }

    public async Task OnEnterTrainDungeonAsync(
        PlayerSessionContext ctx,
        CS_ENTER_TRAIN_DUNGEON req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.DungeonId))
            return;

        ctx.Assets.Extracted.Dungeons.TryGetValue(req.DungeonId, out var dungeon);
        var (sceneStrId, targetLevel) = ResolveDungeonScene(ctx, dungeon);

        var dungeonData = ctx.Player.Dungeon;
        if (string.IsNullOrEmpty(dungeonData.ActiveDungeonId))
        {
            dungeonData.ReturnLevelId = ctx.Player.Scene.LevelId;
            dungeonData.ReturnPosition = ctx.Player.Scene.Position.Length >= 3
                ? [ctx.Player.Scene.Position[0], ctx.Player.Scene.Position[1], ctx.Player.Scene.Position[2]]
                : [0f, 0f, 0f];
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var prevDungeonId = dungeonData.ActiveDungeonId;
        dungeonData.ActiveDungeonId = req.DungeonId;

        var record = GetOrAddDungeonRecord(dungeonData, req.DungeonId);
        record.LastEnterTs = nowSec;

        var previousSceneNumId = ctx.Player.Scene.LevelId;
        if (_activeDungeons.TryGetForSession(ctx, out var prevSession) && prevSession is not null)
        {
            if (!string.Equals(prevSession.GameId, req.DungeonId, StringComparison.Ordinal))
                _sceneService.RecordSettledDungeonFromSession(ctx.Uid, prevSession, nowSec);
            if (prevSession.SceneNumId > 0)
                SceneService.ClearSceneCheckpoints(ctx.Player, prevSession.SceneNumId);
        }

        if (targetLevel is not null)
        {
            ctx.Player.Scene.LevelId = targetLevel.IdNum;
            ctx.Player.Scene.Position = [targetLevel.PlayerInitPos.X, targetLevel.PlayerInitPos.Y, targetLevel.PlayerInitPos.Z];
            ctx.Player.Scene.Rotation = [targetLevel.PlayerInitRot.X, targetLevel.PlayerInitRot.Y, targetLevel.PlayerInitRot.Z];
        }

        var targetSceneNumId = targetLevel?.IdNum ?? ctx.Player.Scene.LevelId;
        SceneService.ClearSceneCheckpoints(ctx.Player, targetSceneNumId);
        if (previousSceneNumId != targetSceneNumId && !string.IsNullOrEmpty(prevDungeonId) && prevSession is null)
        {
            var prevDungeonScene = ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, prevDungeonId);
            if (prevDungeonScene > 0)
                SceneService.ClearSceneCheckpoints(ctx.Player, prevDungeonScene);
        }

        ctx.Level.ClearKilledEnemies();
        _sceneService.ClearSettledDungeonRun(ctx.Uid, req.DungeonId);

        var uniqueId = _activeDungeons.NextGameUniqueId();
        var instId = $"train_{req.DungeonId}_{uniqueId}";
        var worldMonsterBaseLv = ctx.Assets.Extracted.AdventureWorldLevels.TryGetValue(ctx.Player.Adventure.WorldLevel, out var wlCfg) &&
                                 wlCfg.MonsterBaseLv > 0
            ? wlCfg.MonsterBaseLv
            : 1;
        var spawnedEnemies = ActiveDungeonRegistry.BuildDungeonSpawnedEnemies(
            ctx.Assets,
            dungeon,
            targetLevel,
            worldMonsterBaseLv,
            uniqueId);

        _activeDungeons.Set(ctx.Uid, new ActiveDungeonInstance
        {
            GameId = req.DungeonId,
            GameInstId = instId,
            GameUniqueId = uniqueId,
            SessionGeneration = ctx.SessionGeneration,
            SceneNumId = targetLevel?.IdNum ?? ctx.Player.Scene.LevelId,
            IsTrain = true,
            EnterTs = nowSec,
            EnterTsMs = nowMs,
            SpawnedEnemies = spawnedEnemies
        });

        await ctx.SendAsync(new SC_ENTER_DUNGEON
        {
            DungeonId = req.DungeonId,
            SceneId = sceneStrId
        }, ct);

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_ENTER_GAME_INST
        {
            GameId = req.DungeonId,
            GameInstId = instId,
            GameUniqueId = uniqueId,
            IsHunterMode = false,
            IsReenter = false
        }, ct);

        await SendModifyRecordAsync(ctx, record, ct);

        await ctx.SaveAsync(ct);
        if (targetLevel is not null)
            await _sceneService.BeginChangeSceneAsync(ctx, ct);
    }

    public async Task OnFocusModeEnterReqAsync(
        PlayerSessionContext ctx,
        CS_FOCUS_MODE_ENTER_REQ req,
        CancellationToken ct)
    {
        var focusModeId = req.FocusModeId ?? "";
        ctx.Player.Dungeon.ActiveFocusModeId = focusModeId;
        await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_FOCUS_MODE_ENTER_NTF
        {
            FocusModeId = focusModeId
        }, ct);
    }

    public async Task OnFocusModeLeaveReqAsync(
        PlayerSessionContext ctx,
        CS_FOCUS_MODE_LEAVE_REQ req,
        CancellationToken ct)
    {
        var focusModeId = !string.IsNullOrWhiteSpace(req.FocusModeId)
            ? req.FocusModeId
            : ctx.Player.Dungeon.ActiveFocusModeId ?? "";
        ctx.Player.Dungeon.ActiveFocusModeId = "";
        await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_FOCUS_MODE_LEAVE_NTF
        {
            FocusModeId = focusModeId,
            LeaveReason = FOCUS_MODE_LEAVE_REASON.CltQuit
        }, ct);

        await ctx.SendAsync(new SC_FOCUS_MODE_LEAVE_END_NTF
        {
            FocusModeId = focusModeId
        }, ct);
    }

    public async Task OnContingencyContractSetTagAsync(
        PlayerSessionContext ctx,
        CS_CONTINGENCY_CONTRACT_SET_TAG req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var tags = ctx.Player.Dungeon.ContingencySelectTags ??=
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var distinctTags = req.SelectTagList.Distinct().ToList();
        tags[gameId] = distinctTags
            .Select(t => t.ToString(CultureInfo.InvariantCulture))
            .ToList();

        await ctx.SaveAsync(ct);

        var rsp = new SC_CONTINGENCY_CONTRACT_SET_TAG
        {
            GameId = gameId
        };
        rsp.SelectTagList.AddRange(distinctTags);
        await ctx.SendAsync(rsp, ct);
    }

    public async Task OnParkourDungeonCollectInteractiveAsync(
        PlayerSessionContext ctx,
        CS_PARKOUR_DUNGEON_COLLECT_INTERACTIVE req,
        CancellationToken ct)
    {
        var gameId = ResolveGameId(ctx, req.GameId);
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        record.ParkourCollected ??= new Dictionary<string, List<uint>>(StringComparer.Ordinal);
        if (!record.ParkourCollected.TryGetValue(gameId, out var slotList))
        {
            slotList = [];
            record.ParkourCollected[gameId] = slotList;
        }

        var changed = false;
        foreach (var slotId in req.SlotIdList)
        {
            if (!slotList.Contains(slotId))
            {
                slotList.Add(slotId);
                changed = true;
            }
        }

        if (changed)
            slotList.Sort();

        await ctx.SaveAsync(ct);
        await SendModifyRecordAsync(ctx, record, ct);
    }

    public async Task OnSeasonTowerDungeonReceiveGameAchieveRewardAsync(
        PlayerSessionContext ctx,
        CS_SEASON_TOWER_DUNGEON_RECEIVE_GAME_ACHIEVE_REWARD req,
        CancellationToken ct)
    {
        var groupId = req.GameGroupId ?? "";
        var nowSec = PlayerSessionContext.ServerTimeSec();

        SeasonTowerGroupRecord? towerRec = null;
        if (!string.IsNullOrWhiteSpace(groupId))
        {
            var achieves = ctx.Player.Dungeon.SeasonTowerAchieves ??=
                new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (!achieves.TryGetValue(SeasonTowerDefaultSeasonKey, out var claimedList))
            {
                claimedList = [];
                achieves[SeasonTowerDefaultSeasonKey] = claimedList;
            }

            if (!claimedList.Contains(groupId, StringComparer.Ordinal))
                claimedList.Add(groupId);

            ctx.Player.Dungeon.SeasonTowerRecords ??= new Dictionary<string, SeasonTowerGroupRecord>(StringComparer.Ordinal);
            var key = $"{SeasonTowerDefaultSeasonId}:{groupId}";
            if (!ctx.Player.Dungeon.SeasonTowerRecords.TryGetValue(key, out towerRec))
            {
                towerRec = new SeasonTowerGroupRecord
                {
                    SeasonId = SeasonTowerDefaultSeasonId,
                    GroupId = groupId,
                    BestStars = 0,
                    CompleteTs = nowSec
                };
                ctx.Player.Dungeon.SeasonTowerRecords[key] = towerRec;
            }
            else if (towerRec.CompleteTs <= 0)
            {
                towerRec.CompleteTs = nowSec;
            }

            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_SEASON_TOWER_DUNGEON_RECEIVE_GAME_ACHIEVE_REWARD
        {
            Achieve = new SEASON_TOWER_DUNGEON_GAME_ACHIEVE
            {
                GameGroupId = groupId,
                BestStars = towerRec?.BestStars ?? 0,
                PassTs = towerRec?.CompleteTs ?? nowSec
            }
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private static Dictionary<string, int> AggregateSubmitTermCosts(SUBMIT_TERM term)
    {
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in term.SubmitItemList)
        {
            if (item is null || item.IsInst || string.IsNullOrWhiteSpace(item.ItemId) || item.Count == 0)
                continue;
            var add = (int)Math.Min(item.Count, int.MaxValue);
            var prev = totals.GetValueOrDefault(item.ItemId);
            totals[item.ItemId] = (int)Math.Min((long)prev + add, int.MaxValue);
        }
        return totals;
    }

    private bool CanAffordSubmitTerm(PlayerSessionContext ctx, SUBMIT_TERM term, string chapterId)
    {
        var totals = AggregateSubmitTermCosts(term);
        foreach (var (itemId, count) in totals)
        {
            var ok = InventoryService.IsWalletCurrency(itemId, ctx.Assets)
                ? _inventory.GetMoney(ctx.Player, itemId) >= count
                : _inventory.GetItemCount(ctx.Player, itemId) >= count ||
                  _inventory.GetFactoryDepotCount(ctx.Player, chapterId, itemId) >= count;
            if (!ok)
                return false;
        }

        return true;
    }

    public static void AddDungeonRewardedId(DungeonClearRecord rec, int rewardTypeId)
    {
        if (rewardTypeId <= 0)
            return;

        rec.RewardedIds ??= [];
        if (!rec.RewardedIds.Contains(rewardTypeId))
        {
            rec.RewardedIds.Add(rewardTypeId);
            rec.RewardedIds.Sort();
        }
    }

    private int ComputeSessionPassTimeMs(PlayerSessionContext ctx, long nowMs)
    {
        if (_activeDungeons.TryGetForSession(ctx, out var session) && session is not null)
            return session.ComputeElapsedPassTimeMs(nowMs);

        return 1_000;
    }

    private static int ResolveSceneNumId(PlayerSessionContext ctx, int requestedSceneNumId) =>
        requestedSceneNumId > 0 ? requestedSceneNumId : ctx.Player.Scene.LevelId;

    private static string ResolveGameId(PlayerSessionContext ctx, string? requestedGameId) =>
        !string.IsNullOrWhiteSpace(requestedGameId)
            ? requestedGameId
            : ctx.Player.Dungeon.ActiveDungeonId ?? "";

    private static VECTOR CloneVectorOrFallback(VECTOR? vec, Vec3 fallback) =>
        vec is not null
            ? new VECTOR { X = vec.X, Y = vec.Y, Z = vec.Z }
            : new VECTOR { X = fallback.X, Y = fallback.Y, Z = fallback.Z };

    private static DungeonClearRecord GetOrAddDungeonRecord(PlayerDungeonData dungeonData, string dungeonId)
    {
        dungeonData.Records ??= new Dictionary<string, DungeonClearRecord>(StringComparer.Ordinal);
        if (!dungeonData.Records.TryGetValue(dungeonId, out var rec))
        {
            rec = new DungeonClearRecord { DungeonId = dungeonId };
            dungeonData.Records[dungeonId] = rec;
        }
        return rec;
    }

    private static ValueTask SendModifyRecordAsync(
        PlayerSessionContext ctx,
        DungeonClearRecord record,
        CancellationToken ct)
    {
        var modRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
        modRecords.GameRecords.Add(BuildGameMechanicsRecord(record));
        return ctx.SendAsync(modRecords, ct);
    }

    private static async Task SendEmptyRestoreApAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var adv = ctx.Player.Adventure;
        await ctx.SendAsync(new SC_DUNGEON_RESTORE_AP_RSP(), ct);
        await ctx.SendAsync(new SC_SYNC_STAMINA
        {
            CurStamina = adv.CurStamina,
            MaxStamina = adv.MaxStamina,
            NextRecoverTime = adv.NextRecoverTime,
            Delta = 0
        }, ct);
    }

    private static (string SceneStrId, LevelConfigData? LevelCfg) ResolveDungeonScene(
        PlayerSessionContext ctx,
        DungeonTableEntry? dungeon)
    {
        if (dungeon is not null)
        {
            if (!string.IsNullOrWhiteSpace(dungeon.SceneId) &&
                ctx.Assets.LevelsByStrId.TryGetValue(dungeon.SceneId, out var sceneCfg))
            {
                return (dungeon.SceneId, sceneCfg);
            }

            if (!string.IsNullOrWhiteSpace(dungeon.LevelId) &&
                ctx.Assets.LevelsByStrId.TryGetValue(dungeon.LevelId, out var levelCfg))
            {
                return (dungeon.LevelId, levelCfg);
            }

            if (!string.IsNullOrWhiteSpace(dungeon.SceneId))
                return (dungeon.SceneId, null);
        }

        if (ctx.Assets.LevelsByNumId.TryGetValue(ctx.Player.Scene.LevelId, out var currentCfg))
            return (currentCfg.Id, null);

        return ("", null);
    }
}
