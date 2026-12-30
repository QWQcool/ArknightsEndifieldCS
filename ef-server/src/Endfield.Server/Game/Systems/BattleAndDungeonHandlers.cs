using System.Collections.Concurrent;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Authoritative M2 handlers for Combat / Battle Op Settlement, Scene Revival &amp; Rest,
/// Scene Drops &amp; SP Interactive Pickups, Dungeon Lifecycle, Stamina Recovery, and Adventure Progression.
/// </summary>
public sealed class BattleAndDungeonHandlers
{
    private const int MonsterObjType = 3;
    private const int OriginiumStaminaRecovery = 60;
    private const uint DefaultApItemRecovery = 40;
    private const long DefaultChallengeDurationSec = 600;
    private const long DefaultForceLeaveGraceSec = 120;
    private const long BaseEnemyKillAdventureExp = 20;
    private const long BaseEnemyKillGold = 50;
    private const long BaseDropGold = 100;
    private const ulong MaxSpInteractiveHpRatio = 10_000UL;
    private const int MaxSpInteractiveListCount = 256;
    private const int MaxSpInteractiveBitmapBitIndex = 4096;
    private const int MaxSpInteractivesPerPlayer = 4096;
    private const int MaxSpCheckpointsPerPlayer = 256;
    private const int MaxMapVarsMapsPerPlayer = 64;
    private const int MaxMapVarsPerMap = 1024;
    private const int MaxMapVarIndex = 4096;
    private const int MaxRelatedTargetStatesPerInteractive = 256;

    private readonly SceneService _sceneService;
    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ActiveDungeonRegistry _activeDungeons;
    private readonly ILogger<BattleAndDungeonHandlers> _logger;

    private readonly ConcurrentDictionary<ulong, Dictionary<string, long>> _pendingDrops = new();

    private long _nextDropId = 900_000_000_000L;
    private long _nextRewardToastSeq;

    private sealed record DungeonRewardToastPlan(
        ulong ToastId,
        int RewardSourceType,
        bool SendToast,
        List<(string Id, long Count)> GrantedItems);

    private sealed record DungeonRewardSyncPlan(
        List<DungeonRewardToastPlan> Groups,
        int AdvLevelBefore,
        long AdvExpBefore,
        uint MaxStaminaBefore,
        int UnlockWorldLevelBefore,
        int WeaponsCountBefore,
        int EquipsCountBefore,
        int GemsCountBefore,
        int CharsCountBefore,
        bool AdvExpAdded);

    public BattleAndDungeonHandlers(
        SceneService sceneService,
        InventoryService inventory,
        TrainerStateStore trainers,
        ActiveDungeonRegistry activeDungeons,
        ILogger<BattleAndDungeonHandlers> logger)
    {
        _sceneService = sceneService;
        _inventory = inventory;
        _trainers = trainers;
        _activeDungeons = activeDungeons;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Battle & Scene Combat Settlement
    // -------------------------------------------------------------------------

    public async Task OnSceneSetBattleAsync(
        PlayerSessionContext ctx,
        CS_SCENE_SET_BATTLE req,
        CancellationToken ct)
    {
        _logger.LogDebug(
            "UID {Uid}: scene battle state -> {InBattle} (enterTs={EnterTs}).",
            ctx.Uid,
            req.InBattle,
            req.EnterBattleTs);

        await ctx.SendAsync(new SC_SCENE_SET_BATTLE
        {
            InBattle = req.InBattle
        }, ct);
    }

    public async Task OnBattleOpAsync(
        PlayerSessionContext ctx,
        CS_BATTLE_OP req,
        CancellationToken ct)
    {
        if (req.ClientData is null || req.ClientData.OpList.Count == 0)
            return;

        var maxSeqId = -1;
        var dirtyImmediate = false;
        var dirtyThrottled = false;
        var diedEntitiesInBatch = new HashSet<ulong>();
        var trainer = _trainers.GetOrDefault(ctx.Uid);

        foreach (var op in req.ClientData.OpList)
        {
            if (op.SeqId > maxSeqId)
                maxSeqId = op.SeqId;

            switch (op.OpDataImplCase)
            {
                case BATTLE_CLIENT_OP_DATA.OpDataImplOneofCase.EntityDieOpData:
                {
                    var die = op.EntityDieOpData;
                    if (die is null) break;

                    var entityId = die.EntityInstId != 0 ? die.EntityInstId : op.OwnerId;
                    if (entityId == 0 || !diedEntitiesInBatch.Add(entityId))
                        break;

                    var ch = ctx.Player.CharBag.FindByObjId(entityId);
                    if (ch is not null)
                    {
                        var (maxHp, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
                        ch.UltimateSp = SanitizeSp(ch.UltimateSp, 0f, maxSp);
                        if (trainer.GodMode)
                        {
                            ch.IsDead = false;
                            ch.Hp = maxHp;
                            SyncLevelCharHp(ctx, ch);
                            dirtyImmediate = true;
                            await SendCharPropertyChangeAsync(ctx, ch, ct);
                            await SendCharSyncStatusAsync(ctx, ch, ct);
                        }
                        else
                        {
                            ch.Hp = 0.0;
                            ch.IsDead = true;
                            SyncLevelCharHp(ctx, ch);
                            dirtyImmediate = true;

                            await ctx.SendAsync(new SC_CHAR_SYNC_STATUS
                            {
                                Objid = ch.ObjId,
                                IsDead = true,
                                BattleInfo = new BATTLE_INFO
                                {
                                    Hp = 0.0,
                                    Ultimatesp = ch.UltimateSp
                                }
                            }, ct);
                        }
                    }
                    else if (IsValidKillableEnemy(ctx, entityId))
                    {
                        await HandleEnemyDieAsync(ctx, entityId, ct);
                        dirtyImmediate = true;
                    }
                    break;
                }

                case BATTLE_CLIENT_OP_DATA.OpDataImplOneofCase.EntityValueModifyData:
                {
                    var mod = op.EntityValueModifyData;
                    if (mod is null) break;

                    var entityId = mod.EntityInstId != 0 ? mod.EntityInstId : op.OwnerId;
                    var ch = ctx.Player.CharBag.FindByObjId(entityId);
                    if (ch is null)
                        break;

                    var (maxHp, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
                    ch.Hp = SanitizeHp(ch.Hp, ch.IsDead ? 0.0 : maxHp, maxHp);
                    ch.UltimateSp = SanitizeSp(ch.UltimateSp, 0f, maxSp);

                    if (mod.ModifyType == VALUE_MODIFY_TYPE.Hp)
                    {
                        if (!double.IsFinite(mod.Value) || !double.IsFinite(mod.DeltaValue))
                        {
                            _logger.LogWarning(
                                "UID {Uid}: ignoring non-finite HP battle op for char {CharObjId} (value={Value}, delta={Delta}).",
                                ctx.Uid, ch.ObjId, mod.Value, mod.DeltaValue);
                            break;
                        }

                        var wasDead = ch.IsDead;
                        var godBlocked = false;
                        if (trainer.GodMode && (mod.IsReduce || mod.DeltaValue < 0.0 || (mod.Value > 0.0 && mod.Value < ch.Hp)))
                        {
                            ch.Hp = maxHp;
                            ch.IsDead = false;
                            godBlocked = true;
                        }
                        else if (mod.Value > 0.0)
                        {
                            ch.Hp = SanitizeHp(mod.Value, ch.Hp, maxHp);
                        }
                        else if (mod.DeltaValue != 0.0)
                        {
                            var delta = mod.IsReduce ? -Math.Abs(mod.DeltaValue) : mod.DeltaValue;
                            ch.Hp = SanitizeHp(ch.Hp + delta, ch.Hp, maxHp);
                        }
                        else if (mod.IsReduce)
                        {
                            ch.Hp = 0.0;
                        }

                        ch.IsDead = ch.Hp <= 0.0;
                        SyncLevelCharHp(ctx, ch);
                        if (ch.IsDead != wasDead)
                            dirtyImmediate = true;
                        else
                            dirtyThrottled = true;

                        await SendCharPropertyChangeAsync(ctx, ch, ct);
                        if (ch.IsDead || godBlocked)
                            await SendCharSyncStatusAsync(ctx, ch, ct);
                    }
                    else if (mod.ModifyType == VALUE_MODIFY_TYPE.Usp)
                    {
                        if (trainer.InfiniteUltimateSp)
                        {
                            ch.UltimateSp = Math.Max(maxSp, 300f);
                            dirtyThrottled = true;
                            await SendCharPropertyChangeAsync(ctx, ch, ct);
                            await SendCharSyncStatusAsync(ctx, ch, ct);
                        }
                        else
                        {
                            if (!double.IsFinite(mod.Value) || !double.IsFinite(mod.DeltaValue))
                            {
                                _logger.LogWarning(
                                    "UID {Uid}: ignoring non-finite USP battle op for char {CharObjId} (value={Value}, delta={Delta}).",
                                    ctx.Uid, ch.ObjId, mod.Value, mod.DeltaValue);
                                break;
                            }

                            if (mod.Value > 0.0)
                            {
                                ch.UltimateSp = SanitizeSp(mod.Value, ch.UltimateSp, maxSp);
                            }
                            else if (mod.DeltaValue != 0.0)
                            {
                                var delta = mod.IsReduce ? -Math.Abs(mod.DeltaValue) : mod.DeltaValue;
                                ch.UltimateSp = SanitizeSp(ch.UltimateSp + delta, ch.UltimateSp, maxSp);
                            }
                            else if (mod.IsReduce)
                            {
                                ch.UltimateSp = 0f;
                            }

                            dirtyThrottled = true;
                            await SendCharPropertyChangeAsync(ctx, ch, ct);
                        }
                    }
                    break;
                }

                case BATTLE_CLIENT_OP_DATA.OpDataImplOneofCase.SetBackgroundCharUspOpData:
                {
                    var usp = op.SetBackgroundCharUspOpData;
                    if (usp is null) break;

                    var ch = ctx.Player.CharBag.FindByObjId(usp.CharId);
                    if (ch is null) break;

                    var (_, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
                    ch.UltimateSp = SanitizeSp(ch.UltimateSp, 0f, maxSp);
                    if (trainer.InfiniteUltimateSp)
                    {
                        ch.UltimateSp = Math.Max(maxSp, 300f);
                    }
                    else
                    {
                        if (!float.IsFinite(usp.UspValue))
                        {
                            _logger.LogWarning(
                                "UID {Uid}: ignoring non-finite background USP op for char {CharObjId} (value={Value}).",
                                ctx.Uid, ch.ObjId, usp.UspValue);
                            break;
                        }
                        ch.UltimateSp = SanitizeSp(usp.UspValue, ch.UltimateSp, maxSp);
                    }
                    dirtyThrottled = true;

                    await SendCharPropertyChangeAsync(ctx, ch, ct);
                    break;
                }

                case BATTLE_CLIENT_OP_DATA.OpDataImplOneofCase.TriggerActionOpData:
                {
                    var action = op.TriggerActionOpData?.Action;
                    if (action is null) break;

                    if (action.InstImplCase == BATTLE_ACTION_INST.InstImplOneofCase.DamageAction &&
                        action.DamageAction is not null)
                    {
                        foreach (var detail in action.DamageAction.Details)
                        {
                            if (!double.IsFinite(detail.Value) || !double.IsFinite(detail.CurHp))
                            {
                                _logger.LogWarning(
                                    "UID {Uid}: ignoring non-finite DamageAction detail for target {TargetId} (value={Value}, curHp={CurHp}).",
                                    ctx.Uid, detail.TargetId, detail.Value, detail.CurHp);
                                continue;
                            }

                            var ch = ctx.Player.CharBag.FindByObjId(detail.TargetId);
                            if (ch is null)
                            {
                                if (trainer.OneHitKill &&
                                    detail.Value > 0.0 &&
                                    detail.TargetId != 0 &&
                                    IsValidKillableEnemy(ctx, detail.TargetId) &&
                                    diedEntitiesInBatch.Add(detail.TargetId))
                                {
                                    await HandleEnemyDieAsync(ctx, detail.TargetId, ct);
                                    dirtyImmediate = true;
                                }
                                continue;
                            }

                            var (maxHp, _) = GetCharMaxVitals(ctx.Assets, ch);
                            ch.Hp = SanitizeHp(ch.Hp, ch.IsDead ? 0.0 : maxHp, maxHp);
                            if (trainer.GodMode)
                            {
                                ch.Hp = maxHp;
                                ch.IsDead = false;
                                SyncLevelCharHp(ctx, ch);
                                dirtyThrottled = true;
                                await SendCharPropertyChangeAsync(ctx, ch, ct);
                                continue;
                            }

                            var wasDead = ch.IsDead;
                            ch.Hp = detail.CurHp > 0.0
                                ? SanitizeHp(detail.CurHp, ch.Hp, maxHp)
                                : SanitizeHp(ch.Hp - Math.Max(0.0, detail.Value), ch.Hp, maxHp);
                            ch.IsDead = ch.Hp <= 0.0;
                            SyncLevelCharHp(ctx, ch);
                            if (ch.IsDead != wasDead)
                                dirtyImmediate = true;
                            else
                                dirtyThrottled = true;

                            await SendCharPropertyChangeAsync(ctx, ch, ct);
                            if (ch.IsDead)
                                await SendCharSyncStatusAsync(ctx, ch, ct);
                        }
                    }
                    else if (action.InstImplCase == BATTLE_ACTION_INST.InstImplOneofCase.HealAction &&
                             action.HealAction is not null)
                    {
                        foreach (var detail in action.HealAction.Details)
                        {
                            if (!double.IsFinite(detail.Value) || !double.IsFinite(detail.CurHp))
                            {
                                _logger.LogWarning(
                                    "UID {Uid}: ignoring non-finite HealAction detail for target {TargetId} (value={Value}, curHp={CurHp}).",
                                    ctx.Uid, detail.TargetId, detail.Value, detail.CurHp);
                                continue;
                            }

                            var ch = ctx.Player.CharBag.FindByObjId(detail.TargetId);
                            if (ch is null) continue;

                            var (maxHp, _) = GetCharMaxVitals(ctx.Assets, ch);
                            ch.Hp = SanitizeHp(ch.Hp, ch.IsDead ? 0.0 : maxHp, maxHp);
                            var wasDead = ch.IsDead;
                            ch.Hp = detail.CurHp > 0.0
                                ? SanitizeHp(detail.CurHp, ch.Hp, maxHp)
                                : SanitizeHp(ch.Hp + Math.Max(0.0, detail.Value), ch.Hp, maxHp);
                            if (ch.Hp > 0.0)
                                ch.IsDead = false;
                            SyncLevelCharHp(ctx, ch);
                            if (ch.IsDead != wasDead)
                                dirtyImmediate = true;
                            else
                                dirtyThrottled = true;

                            await SendCharPropertyChangeAsync(ctx, ch, ct);
                        }
                    }
                    break;
                }

                case BATTLE_CLIENT_OP_DATA.OpDataImplOneofCase.ModifyBattleStateOpData:
                {
                    var stateOp = op.ModifyBattleStateOpData;
                    if (stateOp is null) break;

                    await ctx.SendAsync(new SC_SCENE_SET_BATTLE
                    {
                        InBattle = stateOp.IsInBattle
                    }, ct);
                    break;
                }
            }
        }

        if (maxSeqId >= 0)
        {
            await ctx.SendAsync(new SC_BATTLE_SYNC_SEQ_ID
            {
                LastMaxSeqId = maxSeqId
            }, ct);
        }

        if (dirtyImmediate)
            await ctx.SaveAsync(ct);
        else if (dirtyThrottled)
            await ctx.SaveThrottledAsync(ct, logger: _logger, reason: "battle");
    }

    public async Task OnSceneRevivalAsync(
        PlayerSessionContext ctx,
        CS_SCENE_REVIVAL _,
        CancellationToken ct)
    {
        var levelId = ctx.Player.Scene.LevelId;
        SpCheckpointRecord? latestCheckpoint = null;
        if (ctx.Player.WorldPois?.SpCheckpoints is { Count: > 0 } checkpoints)
        {
            foreach (var cp in checkpoints.Values)
            {
                if (cp is null ||
                    cp.SceneNumId != levelId ||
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
            ctx.Player.Scene.Position = [latestCheckpoint.Pos[0], latestCheckpoint.Pos[1], latestCheckpoint.Pos[2]];
            if (latestCheckpoint.Rot is { Length: >= 3 } &&
                float.IsFinite(latestCheckpoint.Rot[0]) &&
                float.IsFinite(latestCheckpoint.Rot[1]) &&
                float.IsFinite(latestCheckpoint.Rot[2]))
            {
                ctx.Player.Scene.Rotation = [latestCheckpoint.Rot[0], latestCheckpoint.Rot[1], latestCheckpoint.Rot[2]];
            }
        }
        else if (ctx.Player.WorldPois is { } revivePois &&
                 revivePois.LastSafeZoneSceneId == levelId &&
                 revivePois.LastSafeZonePos is { Length: >= 3 } reviveSzPos &&
                 float.IsFinite(reviveSzPos[0]) &&
                 float.IsFinite(reviveSzPos[1]) &&
                 float.IsFinite(reviveSzPos[2]))
        {
            ctx.Player.Scene.Position = [reviveSzPos[0], reviveSzPos[1], reviveSzPos[2]];
            if (revivePois.LastSafeZoneRot is { Length: >= 3 } reviveSzRot &&
                float.IsFinite(reviveSzRot[0]) &&
                float.IsFinite(reviveSzRot[1]) &&
                float.IsFinite(reviveSzRot[2]))
            {
                ctx.Player.Scene.Rotation = [reviveSzRot[0], reviveSzRot[1], reviveSzRot[2]];
            }
        }
        else if (ctx.Assets.LevelsByNumId.TryGetValue(levelId, out var levelCfg) &&
                 LevelState.IsFinite(levelCfg.PlayerInitPos))
        {
            ctx.Player.Scene.Position = [levelCfg.PlayerInitPos.X, levelCfg.PlayerInitPos.Y, levelCfg.PlayerInitPos.Z];
            if (LevelState.IsFinite(levelCfg.PlayerInitRot))
                ctx.Player.Scene.Rotation = [levelCfg.PlayerInitRot.X, levelCfg.PlayerInitRot.Y, levelCfg.PlayerInitRot.Z];
        }

        var healedChars = HealActiveTeam(ctx, restoreSp: false, alsoHealDeadRoster: true);
        _sceneService.RespawnCharTeam(ctx);

        await ctx.SendAsync(new SC_SCENE_REVIVAL(), ct);
        foreach (var ch in healedChars)
            await SendCharSyncStatusAsync(ctx, ch, ct);

        await _sceneService.SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrReviveDead, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSceneRestAsync(
        PlayerSessionContext ctx,
        CS_SCENE_REST req,
        CancellationToken ct)
    {
        _logger.LogDebug(
            "UID {Uid}: scene rest at scene={SceneNumId}, camp={CampId}, hubNode={HubNodeId}.",
            ctx.Uid,
            req.SceneNumId,
            req.CampId,
            req.HubNodeId);

        var healedChars = HealActiveTeam(ctx, restoreSp: true, alsoHealDeadRoster: true);
        _sceneService.RespawnCharTeam(ctx);

        foreach (var ch in healedChars)
            await SendCharSyncStatusAsync(ctx, ch, ct);

        await _sceneService.SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrReviveRest, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnInteractSpInteractiveAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACT_SP_INTERACTIVE req,
        CancellationToken ct)
    {
        _ = await InteractSpInteractiveCoreAsync(ctx, req, saveImmediately: true, ct);
    }

    internal async Task<(bool Valid, bool Dirty)> InteractSpInteractiveCoreAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACT_SP_INTERACTIVE? req,
        bool saveImmediately,
        CancellationToken ct)
    {
        if (req is null)
            return (false, false);

        if (!IsDataCaseConsistentWithOpType(req.OpType, req.DataCase))
        {
            await ctx.SendAsync(new SC_SCENE_INTERACT_SP_INTERACTIVE
            {
                ObjId = req.ObjId
            }, ct);
            return (false, false);
        }

        var valid = false;
        var dirty = false;
        var sceneNumId = ctx.Player.Scene.LevelId;
        var objKey = $"{sceneNumId}:{req.ObjId}";
        var pois = ctx.Player.WorldPois ??= new PlayerWorldPoisData();

        SpInteractiveStateRecord? TryGetOrAddSpState()
        {
            pois.SpInteractives ??= new Dictionary<string, SpInteractiveStateRecord>(StringComparer.Ordinal);
            if (!pois.SpInteractives.TryGetValue(objKey, out var rec))
            {
                if (pois.SpInteractives.Count >= MaxSpInteractivesPerPlayer)
                    return null;
                rec = new SpInteractiveStateRecord();
                pois.SpInteractives[objKey] = rec;
            }
            rec.LastOpType = (int)req.OpType;
            return rec;
        }

        var sendBrokenInteractiveLeaveView = false;
        var skipNewHpRatioStateWrite = false;

        if (req.OpType == SP_INTERACTIVE_OP_TYPE.PickDropPackItem)
        {
            if (_pendingDrops.TryRemove(req.ObjId, out var dropItems))
            {
                foreach (var (itemId, count) in dropItems)
                {
                    if (count > 0)
                        await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
                }

                await ctx.SendAsync(new SC_SCENE_DROP_DELETE { DropId = req.ObjId }, ct);
                valid = true;
                dirty = true;
            }
            else if (req.HasItemId && !string.IsNullOrWhiteSpace(req.ItemId))
            {
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, req.ItemId, 1, ct);
                await ctx.SendAsync(new SC_SCENE_DROP_DELETE { DropId = req.ObjId }, ct);
                valid = true;
                dirty = true;
            }
        }
        else if (req.OpType == SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak)
        {
            var isBreak = req.DataCase != CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.NewHpRatio ||
                          req.NewHpRatio == 0UL;

            WorldEntityBriefInfo? worldEnt = null;
            var hasWorldEnt = req.ObjId != 0 && ctx.Assets.WorldEntities.TryGetValue(req.ObjId, out worldEnt);
            var doodadBreakRejected = false;

            if (req.ObjId == 0)
            {
                doodadBreakRejected = true;
            }
            else if (hasWorldEnt)
            {
                var inCurrentScene =
                    SceneService.TryGetServerInteractiveInLevel(ctx.Assets, sceneNumId, req.ObjId, out _) ||
                    (worldEnt!.EntityType == SceneService.WorldEntityTypeInteractive &&
                     (int)(req.ObjId / 100_000_000UL) == sceneNumId);
                var isBreakableDoodad =
                    worldEnt!.EntityType == SceneService.WorldEntityTypeInteractive &&
                    IsBreakableDoodadTemplate(worldEnt.DetailId);
                var isLockedGroupChild = SceneService.IsDoodadGroupChildLocked(ctx, sceneNumId, req.ObjId);

                if (!inCurrentScene || !isBreakableDoodad || isLockedGroupChild)
                    doodadBreakRejected = true;
            }
            else if (req.ObjId >= 100_000_000UL && (int)(req.ObjId / 100_000_000UL) != sceneNumId)
            {
                doodadBreakRejected = true;
            }

            if (doodadBreakRejected)
            {
                await ctx.SendAsync(new SC_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = req.ObjId
                }, ct);
                return (false, false);
            }

            if (req.HasItemId && !string.IsNullOrWhiteSpace(req.ItemId))
            {
                var alreadyConsumed = hasWorldEnt &&
                                      SceneService.IsPermanentlyConsumedInteractive(pois, sceneNumId, req.ObjId, worldEnt!.DetailId!);
                if (!alreadyConsumed &&
                    _sceneService.TryMarkInteractiveBrokenInCurrentVisit(ctx.Uid, sceneNumId, req.ObjId, ctx.SessionGeneration))
                {
                    await GrantInteractiveDropsWithToastAsync(ctx, [(req.ItemId, 1L)], ct);
                    if (hasWorldEnt)
                    {
                        var rec = TryGetOrAddSpState();
                        if (rec is not null)
                        {
                            rec.HpRatio = 0UL;
                            rec.State = 1;
                        }
                        sendBrokenInteractiveLeaveView = true;
                    }
                    dirty = true;
                }
                valid = true;
            }
            else if (isBreak && hasWorldEnt)
            {
                var alreadyConsumed = SceneService.IsPermanentlyConsumedInteractive(pois, sceneNumId, req.ObjId, worldEnt!.DetailId!);
                if (!alreadyConsumed &&
                    _sceneService.TryMarkInteractiveBrokenInCurrentVisit(ctx.Uid, sceneNumId, req.ObjId, ctx.SessionGeneration))
                {
                    var dropMult = Math.Clamp(_trainers.GetOrDefault(ctx.Uid).DropMultiplier, 1, 50);
                    var resolvedDrops = ResolveBrokenDoodadDrops(ctx.Assets, worldEnt.DetailId!);
                    var scaledDrops = resolvedDrops
                        .Select(d => (d.ItemId, Count: d.Count * dropMult))
                        .Where(d => d.Count > 0)
                        .ToList();
                    if (scaledDrops.Count > 0)
                        await GrantInteractiveDropsWithToastAsync(ctx, scaledDrops, ct);

                    var rec = TryGetOrAddSpState();
                    if (rec is not null)
                    {
                        rec.HpRatio = 0UL;
                        rec.State = 1;
                    }

                    sendBrokenInteractiveLeaveView = true;
                    dirty = true;
                }
                else
                {
                    // Duplicate break replay in current visit (or already permanently consumed): keep idempotent without rewriting state.
                    skipNewHpRatioStateWrite = true;
                }

                valid = true;
            }
            else if (!isBreak &&
                     hasWorldEnt &&
                     (SceneService.IsPermanentlyConsumedInteractive(pois, sceneNumId, req.ObjId, worldEnt!.DetailId!) ||
                      _sceneService.IsInteractiveBrokenInCurrentVisit(ctx.Uid, sceneNumId, req.ObjId, ctx.SessionGeneration)))
            {
                skipNewHpRatioStateWrite = true;
                valid = true;
            }
        }

        switch (req.DataCase)
        {
            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.NewHpRatio when req.ObjId != 0 && !skipNewHpRatioStateWrite:
            {
                var rec = TryGetOrAddSpState();
                if (rec is not null)
                {
                    var clampedHpRatio = Math.Min(req.NewHpRatio, MaxSpInteractiveHpRatio);
                    rec.HpRatio = clampedHpRatio;
                    if (req.OpType == SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak && clampedHpRatio == 0)
                        rec.State = 1;
                    valid = true;
                    dirty = true;
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.State when req.ObjId != 0:
            {
                var rec = TryGetOrAddSpState();
                if (rec is not null)
                {
                    rec.State = req.State;
                    valid = true;
                    dirty = true;
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.AvailableList when req.ObjId != 0:
            {
                if (req.AvailableList is { AvailableList.Count: > 0 })
                {
                    var rec = TryGetOrAddSpState();
                    if (rec is not null)
                    {
                        var count = Math.Min(req.AvailableList.AvailableList.Count, MaxSpInteractiveListCount);
                        var list = new List<bool>(count);
                        for (var i = 0; i < count; i++)
                            list.Add(req.AvailableList.AvailableList[i]);
                        rec.AvailableList = list;
                        valid = true;
                        dirty = true;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.StateMulti when req.ObjId != 0:
            {
                if (req.StateMulti is { StateMulti.Count: > 0 })
                {
                    var rec = TryGetOrAddSpState();
                    if (rec is not null)
                    {
                        var count = Math.Min(req.StateMulti.StateMulti.Count, MaxSpInteractiveListCount);
                        var list = new List<int>(count);
                        for (var i = 0; i < count; i++)
                            list.Add(req.StateMulti.StateMulti[i]);
                        rec.StateMulti = list;
                        valid = true;
                        dirty = true;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.HornFinishId when req.ObjId != 0:
            {
                if (req.HornFinishId is not null)
                {
                    var rec = TryGetOrAddSpState();
                    if (rec is not null)
                    {
                        rec.HornFinishId = req.HornFinishId.FinishId;
                        valid = true;
                        dirty = true;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.LsEnable when req.ObjId != 0:
            {
                if (req.LsEnable is not null)
                {
                    var rec = TryGetOrAddSpState();
                    if (rec is not null)
                    {
                        rec.LsEnabled = req.LsEnable.IsEnable;
                        valid = true;
                        dirty = true;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.MovingPlatform when req.ObjId != 0:
            {
                if (req.MovingPlatform is not null)
                {
                    var rec = TryGetOrAddSpState();
                    if (rec is not null)
                    {
                        rec.MovingPlatformState = req.MovingPlatform.State;
                        rec.MovingPlatformPosIndex = Math.Max(0, req.MovingPlatform.CurPosIndex);
                        valid = true;
                        dirty = true;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.SetCheckpoint when req.ObjId != 0:
            {
                if (req.SetCheckpoint is not null)
                {
                    pois.SpCheckpoints ??= new Dictionary<string, SpCheckpointRecord>(StringComparer.Ordinal);
                    if (req.SetCheckpoint.IsClear)
                    {
                        dirty |= pois.SpCheckpoints.Remove(objKey);
                        valid = true;
                    }
                    else if (pois.SpCheckpoints.ContainsKey(objKey) || pois.SpCheckpoints.Count < MaxSpCheckpointsPerPlayer)
                    {
                        var pos = SceneService.GetLiveLeaderPosition(ctx);
                        var rot = SceneService.GetLiveLeaderRotation(ctx);
                        var nowModifyTime = (ulong)Math.Max(0L, PlayerSessionContext.ServerTimeSec());
                        foreach (var existingCp in pois.SpCheckpoints.Values)
                        {
                            if (existingCp is not null &&
                                existingCp.SceneNumId == sceneNumId &&
                                existingCp.ModifyTime >= nowModifyTime)
                            {
                                nowModifyTime = existingCp.ModifyTime + 1UL;
                            }
                        }

                        pois.SpCheckpoints[objKey] = new SpCheckpointRecord
                        {
                            SceneNumId = sceneNumId,
                            ObjId = req.ObjId,
                            Pos = [pos.X, pos.Y, pos.Z],
                            Rot = [rot.X, rot.Y, rot.Z],
                            ModifyTime = nowModifyTime
                        };
                        valid = true;
                        dirty = true;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.ModifyMapVarByIndex:
            {
                var arg = req.ModifyMapVarByIndex;
                if (arg is not null)
                {
                    var count = Math.Min(Math.Min(arg.Index.Count, arg.Value.Count), MaxSpInteractiveListCount);
                    if (count > 0)
                    {
                        var mapName = ctx.Assets.LevelsByNumId.TryGetValue(sceneNumId, out var lvlCfg)
                            ? (!string.IsNullOrWhiteSpace(lvlCfg.MapIdStr) ? lvlCfg.MapIdStr : lvlCfg.Id)
                            : sceneNumId.ToString(System.Globalization.CultureInfo.InvariantCulture);

                        pois.MapVars ??= new Dictionary<string, Dictionary<int, long>>(StringComparer.Ordinal);
                        var hasExistingMap = pois.MapVars.TryGetValue(mapName, out var existingMapVars) && existingMapVars is not null;
                        if (hasExistingMap || pois.MapVars.Count < MaxMapVarsMapsPerPlayer)
                        {
                            Dictionary<int, long>? mapVars = existingMapVars;
                            SC_SCENE_UPDATE_MAP_VAR? updateMsg = null;

                            for (var i = 0; i < count; i++)
                            {
                                var idx = arg.Index[i];
                                if (idx < 0 || idx >= MaxMapVarIndex)
                                    continue;

                                if (mapVars is not null &&
                                    !mapVars.ContainsKey(idx) &&
                                    mapVars.Count >= MaxMapVarsPerMap)
                                {
                                    continue;
                                }

                                if (mapVars is null)
                                {
                                    mapVars = [];
                                    pois.MapVars[mapName] = mapVars;
                                }

                                var val = arg.Value[i];
                                mapVars[idx] = val;
                                updateMsg ??= new SC_SCENE_UPDATE_MAP_VAR
                                {
                                    MapName = mapName,
                                    ResetTag = false
                                };
                                updateMsg.MapVars[idx] = val;
                            }

                            if (updateMsg is not null)
                            {
                                await ctx.SendAsync(updateMsg, ct);
                                valid = true;
                                dirty = true;
                            }
                        }
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.PushRelatedTargetStateByIndex when req.ObjId != 0:
            {
                var arg = req.PushRelatedTargetStateByIndex;
                if (arg is not null)
                {
                    var count = Math.Min(Math.Min(arg.Index.Count, arg.Value.Count), MaxSpInteractiveListCount);
                    if (count > 0)
                    {
                        SpInteractiveStateRecord? rec = null;
                        var updated = false;
                        for (var i = 0; i < count; i++)
                        {
                            var idx = arg.Index[i];
                            if (idx < 0 || idx >= MaxMapVarIndex)
                                continue;

                            rec ??= TryGetOrAddSpState();
                            if (rec is null)
                                break;

                            rec.RelatedTargetStates ??= [];
                            if (!rec.RelatedTargetStates.ContainsKey(idx) &&
                                rec.RelatedTargetStates.Count >= MaxRelatedTargetStatesPerInteractive)
                            {
                                continue;
                            }

                            rec.RelatedTargetStates[idx] = arg.Value[i];
                            updated = true;
                        }

                        if (updated)
                        {
                            valid = true;
                            dirty = true;
                        }
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.SetBitmapBit when req.ObjId != 0:
            {
                var arg = req.SetBitmapBit;
                if (arg is not null && arg.BitIndex.Count > 0)
                {
                    var count = Math.Min(arg.BitIndex.Count, MaxSpInteractiveListCount);
                    List<int>? validBits = null;
                    for (var i = 0; i < count; i++)
                    {
                        var bitIdx = arg.BitIndex[i];
                        if (bitIdx < 0 || bitIdx >= MaxSpInteractiveBitmapBitIndex)
                            continue;
                        validBits ??= [];
                        validBits.Add(bitIdx);
                    }

                    if (validBits is { Count: > 0 })
                    {
                        var rec = TryGetOrAddSpState();
                        if (rec is not null)
                        {
                            var bits = new SortedSet<int>(rec.BitmapBits ?? []);
                            var added = false;
                            foreach (var bitIdx in validBits)
                                added |= bits.Add(bitIdx);

                            valid = true;
                            if (added || rec.BitmapBits is null)
                            {
                                rec.BitmapBits = [.. bits];
                                dirty = true;
                            }
                        }
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None:
            {
                if (req.ObjId != 0)
                {
                    switch (req.OpType)
                    {
                        case SP_INTERACTIVE_OP_TYPE.DefaultInteract:
                        {
                            if (ctx.Assets.WorldEntities.TryGetValue(req.ObjId, out var intEnt) &&
                                intEnt.EntityType == SceneService.WorldEntityTypeInteractive &&
                                !string.IsNullOrEmpty(intEnt.DetailId) &&
                                (SceneService.TryGetServerInteractiveInLevel(ctx.Assets, sceneNumId, req.ObjId, out _) ||
                                 (int)(req.ObjId / 100_000_000UL) == sceneNumId))
                            {
                                if (intEnt.DetailId.StartsWith("int_collection_", StringComparison.Ordinal))
                                {
                                    var alreadyConsumed = SceneService.IsPermanentlyConsumedInteractive(
                                        pois, sceneNumId, req.ObjId, intEnt.DetailId);
                                    if (!alreadyConsumed &&
                                        _sceneService.TryMarkInteractiveBrokenInCurrentVisit(
                                            ctx.Uid, sceneNumId, req.ObjId, ctx.SessionGeneration))
                                    {
                                        if (intEnt.DetailId.StartsWith("int_collection_coin", StringComparison.Ordinal))
                                        {
                                            var isWuling =
                                                intEnt.DetailId.Contains("hongshan", StringComparison.OrdinalIgnoreCase) ||
                                                string.Equals(
                                                    ctx.Assets.ResolveDomainForLevel(sceneNumId),
                                                    "domain_2",
                                                    StringComparison.OrdinalIgnoreCase);
                                            var etherItemId = isWuling
                                                ? "item_collection_ether_wuling"
                                                : "item_collection_ether";
                                            await GrantInteractiveDropsWithToastAsync(ctx, [(etherItemId, 1L)], ct);
                                        }
                                        else
                                        {
                                            await GrantInteractiveDropsWithToastAsync(ctx, [("item_gold", 500L)], ct);
                                        }

                                        var rec = TryGetOrAddSpState();
                                        if (rec is not null)
                                        {
                                            rec.HpRatio = 0UL;
                                            rec.State = 1;
                                        }

                                        var sceneName = ctx.Assets.LevelsByNumId.TryGetValue(sceneNumId, out var lvlCfg)
                                            ? lvlCfg.Id
                                            : sceneNumId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                        await ctx.SendAsync(new SC_SCENE_COLLECTION_MODIFY
                                        {
                                            SceneName = sceneName,
                                            PrefabId = intEnt.DetailId,
                                            Count = 1,
                                            NewDetailObjId = req.ObjId
                                        }, ct);

                                        sendBrokenInteractiveLeaveView = true;
                                        dirty = true;
                                    }
                                    valid = true;
                                }
                                else if (IsBreakableDoodadTemplate(intEnt.DetailId) &&
                                         !SceneService.IsDoodadGroupChildLocked(ctx, sceneNumId, req.ObjId))
                                {
                                    // Pickable wild plants, flowers (e.g. int_doodad_flower_1 -> 荞花), mushrooms,
                                    // grasses, insects, crops, etc. Client ReqDoodadCommonPick sends DefaultInteract.
                                    var alreadyConsumed = SceneService.IsPermanentlyConsumedInteractive(
                                        pois, sceneNumId, req.ObjId, intEnt.DetailId);
                                    if (!alreadyConsumed &&
                                        _sceneService.TryMarkInteractiveBrokenInCurrentVisit(
                                            ctx.Uid, sceneNumId, req.ObjId, ctx.SessionGeneration))
                                    {
                                        var dropMult = Math.Clamp(_trainers.GetOrDefault(ctx.Uid).DropMultiplier, 1, 50);
                                        var resolvedDrops = ResolveBrokenDoodadDrops(ctx.Assets, intEnt.DetailId);
                                        var scaledDrops = resolvedDrops
                                            .Select(d => (d.ItemId, Count: d.Count * dropMult))
                                            .Where(d => d.Count > 0)
                                            .ToList();
                                        if (scaledDrops.Count > 0)
                                            await GrantInteractiveDropsWithToastAsync(ctx, scaledDrops, ct);

                                        var rec = TryGetOrAddSpState();
                                        if (rec is not null)
                                        {
                                            rec.HpRatio = 0UL;
                                            rec.State = 1;
                                        }

                                        sendBrokenInteractiveLeaveView = true;
                                        dirty = true;
                                    }
                                    valid = true;
                                }
                            }
                            break;
                        }
                        case SP_INTERACTIVE_OP_TYPE.ResetSwitch:
                        {
                            var rec = TryGetOrAddSpState();
                            if (rec is not null)
                            {
                                rec.State = 0;
                                valid = true;
                                dirty = true;
                            }
                            break;
                        }
                        case SP_INTERACTIVE_OP_TYPE.IronActive:
                        {
                            var rec = TryGetOrAddSpState();
                            if (rec is not null)
                            {
                                rec.State = 1;
                                valid = true;
                                dirty = true;
                            }
                            break;
                        }
                        case SP_INTERACTIVE_OP_TYPE.IronComplete:
                        {
                            var rec = TryGetOrAddSpState();
                            if (rec is not null)
                            {
                                rec.State = 2;
                                valid = true;
                                dirty = true;
                            }
                            break;
                        }
                        case SP_INTERACTIVE_OP_TYPE.ErosionScan:
                        {
                            var rec = TryGetOrAddSpState();
                            if (rec is not null)
                            {
                                rec.State = 1;
                                valid = true;
                                dirty = true;
                            }
                            break;
                        }
                    }
                }
                break;
            }
        }

        if (sendBrokenInteractiveLeaveView)
        {
            var leaveView = new SC_OBJECT_LEAVE_VIEW();
            leaveView.ObjList.Add(new LEAVE_OBJECT_INFO
            {
                ObjType = SceneService.InteractiveObjType,
                ObjId = req.ObjId
            });
            await ctx.SendAsync(leaveView, ct);
        }

        await ctx.SendAsync(new SC_SCENE_INTERACT_SP_INTERACTIVE
        {
            ObjId = req.ObjId
        }, ct);

        if (dirty && saveImmediately)
            await ctx.SaveAsync(ct);

        return (valid, dirty);
    }

    private async Task GrantInteractiveDropsWithToastAsync(
        PlayerSessionContext ctx,
        IReadOnlyList<(string ItemId, long Count)> drops,
        CancellationToken ct)
    {
        if (drops.Count == 0)
            return;

        var toastId =
            (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() +
            (ulong)Interlocked.Increment(ref _nextRewardToastSeq);

        await ctx.SendAsync(new SC_REWARD_TOAST_BEGIN
        {
            RewardSourceType = 1, // RewardSourceType.Interactive
            RewardToastInstId = toastId
        }, ct);

        var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = toastId };
        foreach (var (itemId, count) in drops)
        {
            if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
                continue;

            await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
            toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = itemId, Count = count });
        }

        await ctx.SendAsync(toastEnd, ct);
    }

    public static List<(string ItemId, long Count)> ResolveBrokenDoodadDrops(AssetManager assets, string detailId)
    {
        var results = new List<(string ItemId, long Count)>();
        if (string.IsNullOrWhiteSpace(detailId))
            return results;

        static bool TryAddFromRewardTable(
            AssetManager assets,
            List<(string ItemId, long Count)> target,
            string rewardId)
        {
            if (!assets.Extracted.Rewards.TryGetValue(rewardId, out var reward))
                return false;

            if (reward.ItemBundles is { Count: > 0 })
            {
                foreach (var bundle in reward.ItemBundles)
                {
                    if (string.IsNullOrWhiteSpace(bundle.Id))
                        continue;
                    // RewardTable uses count=0 for variable-quantity wild plant / crate drops (default 1).
                    var effectiveCount = bundle.Count > 0 ? bundle.Count : 1L;
                    target.Add((bundle.Id, effectiveCount));
                }
                if (target.Count > 0)
                    return true;
            }

            if (reward.ProbItemBundles is { Count: > 0 })
            {
                var validProbs = reward.ProbItemBundles
                    .Where(b => !string.IsNullOrWhiteSpace(b.Id))
                    .ToList();
                if (validProbs.Count > 0)
                {
                    var picked = validProbs[Random.Shared.Next(validProbs.Count)];
                    var effectiveCount = picked.Count > 0 ? picked.Count : 1L;
                    target.Add((picked.Id, effectiveCount));
                    return true;
                }
            }

            return false;
        }

        static void AddResolvedOrFallback(
            AssetManager assets,
            List<(string ItemId, long Count)> target,
            string rewardId,
            string fallbackItemId,
            long fallbackCount)
        {
            if (TryAddFromRewardTable(assets, target, rewardId))
                return;

            target.Add((fallbackItemId, fallbackCount));
        }

        if (detailId.Contains("ore_cluster_originium", StringComparison.OrdinalIgnoreCase) ||
            detailId.Contains("mine_originium", StringComparison.OrdinalIgnoreCase))
        {
            AddResolvedOrFallback(assets, results, "reward_doodad_originium_ore", "item_originium_ore", 2L);
            return results;
        }

        if (detailId.Contains("ore_cluster_quartz", StringComparison.OrdinalIgnoreCase) ||
            detailId.Contains("mine_quartz", StringComparison.OrdinalIgnoreCase))
        {
            AddResolvedOrFallback(assets, results, "reward_doodad_quartz_sand", "item_quartz_sand", 2L);
            return results;
        }

        if (detailId.Contains("ore_cluster_iron", StringComparison.OrdinalIgnoreCase) ||
            detailId.Contains("mine_iron", StringComparison.OrdinalIgnoreCase))
        {
            AddResolvedOrFallback(assets, results, "reward_doodad_iron_ore", "item_iron_ore", 2L);
            return results;
        }

        if (detailId.Contains("ore_cluster_copper", StringComparison.OrdinalIgnoreCase) ||
            detailId.Contains("mine_copper", StringComparison.OrdinalIgnoreCase))
        {
            AddResolvedOrFallback(assets, results, "reward_doodad_copper_ore", "item_copper_ore", 2L);
            return results;
        }

        if (detailId.StartsWith("int_doodad_", StringComparison.Ordinal))
        {
            var suffix = detailId["int_doodad_".Length..];

            // 1. Direct RewardTable lookup (covers grass, mushroom, crylplant, insect, bbflower, corp, food, spcstone, etc.)
            if (TryAddFromRewardTable(assets, results, $"reward_doodad_{suffix}"))
                return results;

            // 2. Strip "_once" variant suffix (e.g. grass_spc_once_1 -> reward_doodad_grass_spc_1)
            var normalizedSuffix = suffix.Replace("_once_", "_", StringComparison.Ordinal);
            if (!string.Equals(normalizedSuffix, suffix, StringComparison.Ordinal) &&
                TryAddFromRewardTable(assets, results, $"reward_doodad_{normalizedSuffix}"))
            {
                return results;
            }

            // 3. Flower templates map to moss rewards in DoodadGeneralTable (flower_1=荞花, flower_2=柑实, flower_3=砂叶)
            if (normalizedSuffix.StartsWith("flower_", StringComparison.Ordinal))
            {
                var mossSuffix = "moss_" + normalizedSuffix["flower_".Length..];
                if (TryAddFromRewardTable(assets, results, $"reward_doodad_{mossSuffix}"))
                    return results;
            }

            // 4. Special template aliases (destructible crates, story food crate, mushroom sub-variant)
            if (string.Equals(suffix, "mushroom_2_3_1", StringComparison.Ordinal) &&
                TryAddFromRewardTable(assets, results, "reward_doodad_mushroom_2_3"))
            {
                return results;
            }

            if (string.Equals(suffix, "food_f1m36", StringComparison.Ordinal) &&
                TryAddFromRewardTable(assets, results, "reward_doodad_food_corp_1"))
            {
                return results;
            }

            if (suffix.StartsWith("grade", StringComparison.Ordinal))
            {
                AddResolvedOrFallback(assets, results, "reward_doodad_artificial_1", "item_equip_script_1", 1L);
                return results;
            }
        }

        return results;
    }

    private static bool IsBreakableDoodadTemplate(string? detailId)
    {
        if (string.IsNullOrWhiteSpace(detailId))
            return false;

        return detailId.StartsWith("int_doodad_", StringComparison.Ordinal) &&
               !detailId.StartsWith("int_doodad_core_", StringComparison.Ordinal);
    }

    private static bool IsDataCaseConsistentWithOpType(
        SP_INTERACTIVE_OP_TYPE opType,
        CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase dataCase) => opType switch
    {
        SP_INTERACTIVE_OP_TYPE.DefaultInteract =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None,
        SP_INTERACTIVE_OP_TYPE.PickDropPackItem =>
            dataCase is CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None
                or CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.ItemId,
        SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak =>
            dataCase is CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None
                or CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.NewHpRatio
                or CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.ItemId,
        SP_INTERACTIVE_OP_TYPE.SetState =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.State,
        SP_INTERACTIVE_OP_TYPE.ResetSwitch =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None,
        SP_INTERACTIVE_OP_TYPE.UpdateAvailableList =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.AvailableList,
        SP_INTERACTIVE_OP_TYPE.SetStateMulti =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.StateMulti,
        SP_INTERACTIVE_OP_TYPE.InteractHorn =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.HornFinishId,
        SP_INTERACTIVE_OP_TYPE.SetLsEnable =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.LsEnable,
        SP_INTERACTIVE_OP_TYPE.UpdateMovingPlatform =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.MovingPlatform,
        SP_INTERACTIVE_OP_TYPE.IronActive =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None,
        SP_INTERACTIVE_OP_TYPE.IronComplete =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None,
        SP_INTERACTIVE_OP_TYPE.ErosionScan =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.None,
        SP_INTERACTIVE_OP_TYPE.SetCheckpoint =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.SetCheckpoint,
        SP_INTERACTIVE_OP_TYPE.ModifyMapVarByIndex =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.ModifyMapVarByIndex,
        SP_INTERACTIVE_OP_TYPE.SetRelatedTargetStateByIndex =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.PushRelatedTargetStateByIndex,
        SP_INTERACTIVE_OP_TYPE.SetBitmapBit =>
            dataCase == CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.SetBitmapBit,
        _ => false
    };

    // -------------------------------------------------------------------------
    // Dungeon Lifecycle & Game Mechanics
    // -------------------------------------------------------------------------

    public async Task OnEnterDungeonAsync(
        PlayerSessionContext ctx,
        CS_ENTER_DUNGEON req,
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

        if (req.TeamIndex >= 0 &&
            req.TeamIndex < ctx.Player.CharBag.Teams.Count &&
            ctx.Player.CharBag.Teams[req.TeamIndex].CharObjIds.Count > 0)
        {
            ctx.Player.CharBag.CurrTeamIndex = req.TeamIndex;
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var prevDungeonId = dungeonData.ActiveDungeonId;
        var prevSceneNumId = ctx.Player.Scene.LevelId;
        dungeonData.ActiveDungeonId = req.DungeonId;

        var record = GetOrAddDungeonRecord(dungeonData, req.DungeonId);
        record.LastEnterTs = nowSec;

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
        if (prevSceneNumId != targetSceneNumId && !string.IsNullOrEmpty(prevDungeonId) && prevSession is null)
        {
            var prevDungeonScene = ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, prevDungeonId);
            if (prevDungeonScene > 0)
                SceneService.ClearSceneCheckpoints(ctx.Player, prevDungeonScene);
        }

        // Always reset killed enemy state on dungeon entry so re-entering spawns a fresh alive Boss.
        ctx.Level.ClearKilledEnemies();
        _sceneService.ClearSettledDungeonRun(ctx.Uid, req.DungeonId);

        var uniqueId = _activeDungeons.NextGameUniqueId();
        var instId = $"inst_{req.DungeonId}_{uniqueId}";
        var worldMonsterBaseLv = ResolveWorldMonsterBaseLevel(ctx);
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
            IsTrain = false,
            EnterTs = nowSec,
            EnterTsMs = nowMs,
            SpawnedEnemies = spawnedEnemies
        });

        _logger.LogInformation(
            "UID {Uid}: entering dungeon '{DungeonId}' (scene='{SceneId}', sceneNumId={SceneNumId}, instId='{InstId}', spawnedTargets={TargetCount}).",
            ctx.Uid,
            req.DungeonId,
            sceneStrId,
            targetLevel?.IdNum ?? ctx.Player.Scene.LevelId,
            instId,
            spawnedEnemies.Count);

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

        // Ensure client's GameMechanicsSystem has a SubGameRecord for this dungeon before completion
        // (even on a first-ever clear) so BaseSubGame._UpdatePassInfo always records pass time.
        var enterModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
        enterModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
        await ctx.SendAsync(enterModRecords, ct);

        await ctx.SaveAsync(ct);
        await _sceneService.BeginChangeSceneAsync(ctx, ct);
    }

    public async Task OnGameMechanicsStartAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_START req,
        CancellationToken ct)
    {
        var gameId = !string.IsNullOrWhiteSpace(req.GameId)
            ? req.GameId
            : ctx.Player.Dungeon.ActiveDungeonId;
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expireTs = nowSec + DefaultChallengeDurationSec;

        if (_activeDungeons.TryGetForSession(ctx, out var existing) &&
            existing is not null &&
            string.Equals(existing.GameId, gameId, StringComparison.Ordinal))
        {
            existing.StartChallenge(nowSec, expireTs, nowMs);
        }
        else
        {
            _sceneService.ClearSettledDungeonRun(ctx.Uid, gameId);
            ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var dungeon);
            var (_, targetLevel) = ResolveDungeonScene(ctx, dungeon);
            var uid = _activeDungeons.NextGameUniqueId();
            var spawnedEnemies = ActiveDungeonRegistry.BuildDungeonSpawnedEnemies(
                ctx.Assets,
                dungeon,
                targetLevel,
                ResolveWorldMonsterBaseLevel(ctx),
                uid);

            _activeDungeons.Set(ctx.Uid, new ActiveDungeonInstance
            {
                GameId = gameId,
                GameInstId = $"inst_{gameId}_{uid}",
                GameUniqueId = uid,
                SessionGeneration = ctx.SessionGeneration,
                SceneNumId = targetLevel?.IdNum ?? ctx.Player.Scene.LevelId,
                IsTrain = false,
                EnterTs = nowSec,
                EnterTsMs = nowMs,
                ChallengeStartTs = nowSec,
                ChallengeStartTsMs = nowMs,
                ChallengeExpireTs = expireTs,
                IsCompleted = false,
                IsPass = false,
                PassTime = 0,
                SpawnedEnemies = spawnedEnemies
            });
        }

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_START
        {
            GameId = gameId,
            ChallengeStartTs = nowSec,
            ChallengeExpireTs = expireTs,
            PrepareChallengeSeconds = 0
        }, ct);
    }

    public async Task OnGameMechanicsDoCompletionAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_DO_COMPLETION req,
        CancellationToken ct)
    {
        var gameId = !string.IsNullOrWhiteSpace(req.GameId)
            ? req.GameId
            : ctx.Player.Dungeon.ActiveDungeonId;
        if (string.IsNullOrWhiteSpace(gameId) &&
            _sceneService.TryGetSettledDungeonRun(ctx.Uid, null, out var fallbackSettled))
        {
            gameId = fallbackSettled.GameId;
        }
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        await CompleteDungeonSessionAsync(ctx, gameId, req.IsPass, autoGrantRewards: false, ct);
    }

    private async Task<bool> CompleteDungeonSessionAsync(
        PlayerSessionContext ctx,
        string gameId,
        bool isPass,
        bool autoGrantRewards,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var passTime = 1_000;

        ActiveDungeonInstance? session = null;
        if (_activeDungeons.TryGetForSession(ctx, out var active) &&
            active is not null &&
            string.Equals(active.GameId, gameId, StringComparison.Ordinal))
        {
            session = active;
            passTime = session.ComputeElapsedPassTimeMs(nowMs);
        }

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        if (record.LastEnterTs == 0)
            record.LastEnterTs = nowSec;

        if (session is null && _sceneService.TryGetSettledDungeonRun(ctx.Uid, gameId, out var settledRun))
        {
            var settledTime = settledRun.PassTime >= 1_000 ? settledRun.PassTime : passTime;
            var settledModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            settledModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
            await ctx.SendAsync(settledModRecords, ct);

            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
            {
                GameId = gameId,
                IsPass = settledRun.IsPass,
                ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                PassTime = settledTime,
                PassedExtraChallengeCount = settledRun.IsPass ? 1 : 0
            }, ct);
            return false;
        }

        var newlyCompleted = session is null || session.TryMarkCompleted(isPass, passTime);
        if (!newlyCompleted)
        {
            // Already completed (e.g. PreCompletionAck or DoCompletion ran before final Boss death, or replay after Boss kill).
            // Never re-increment ClearCount, but if this call is autoGrantRewards on a 0-stamina dungeon whose rewards were
            // not yet granted during an earlier PreCompletionAck/DoCompletion, deliver the clear rewards now!
            var recordedPass = session!.IsPass;
            var recordedTime = session.PassTime >= 1_000 ? session.PassTime : passTime;

            DungeonRewardSyncPlan? deferredRewardPlan = null;
            if (recordedPass && autoGrantRewards)
            {
                ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var existingDungeon);
                var existingStaminaCost = existingDungeon?.CostStamina ?? 0u;
                if (existingStaminaCost == 0 && !session.RewardsGranted)
                {
                    ct.ThrowIfCancellationRequested();
                    deferredRewardPlan = await ApplyDungeonClearRewardsInMemoryAsync(
                        ctx,
                        existingDungeon,
                        record,
                        multiplier: 1,
                        withoutStaminaReward: false,
                        staminaCost: 0u);

                    session.TryMarkRewardsGranted();
                    _sceneService.RecordSettledDungeonRun(
                        ctx.Uid,
                        gameId,
                        session.GameUniqueId,
                        isPass: recordedPass,
                        passTime: recordedTime,
                        rewardsGranted: true,
                        settledAtSec: nowSec,
                        sessionGeneration: ctx.SessionGeneration);

                    await ctx.SaveAsync(CancellationToken.None);
                }
            }

            // Send SC_GAME_MECHANICS_MODIFY_RECORDS and reward toasts (66/67/68) BEFORE
            // SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE & SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
            // so BaseSubGame._UpdatePassInfo and InventorySystem.ConsumeLatestRewardPackOfType both succeed.
            var existingModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            existingModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
            await ctx.SendAsync(existingModRecords, ct);

            if (deferredRewardPlan is not null)
                await SendDungeonRewardSyncAsync(ctx, deferredRewardPlan, ct);

            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
            {
                GameId = gameId,
                IsPass = recordedPass,
                ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                PassTime = recordedTime,
                PassedExtraChallengeCount = recordedPass ? 1 : 0
            }, ct);

            if (deferredRewardPlan is not null)
            {
                await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
                {
                    GameId = gameId,
                    IsPass = true,
                    ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                    RewardMultiplier = 1,
                    WithoutStaminaReward = false,
                    UseStaminaReduce = false
                }, ct);
            }

            return deferredRewardPlan is not null;
        }

        if (isPass)
        {
            record.IsPass = true;
            record.ClearCount++;
            if (record.BestPassTime <= 0 || passTime < record.BestPassTime)
            {
                record.BestPassTime = passTime;
                record.BestPassTs = nowSec;
            }
        }

        DungeonRewardSyncPlan? autoRewardPlan = null;
        if (isPass && autoGrantRewards)
        {
            ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var dungeon);
            var baseStaminaCost = dungeon?.CostStamina ?? 0u;
            if (baseStaminaCost == 0 && (session is null || !session.RewardsGranted))
            {
                autoRewardPlan = await ApplyDungeonClearRewardsInMemoryAsync(
                    ctx,
                    dungeon,
                    record,
                    multiplier: 1,
                    withoutStaminaReward: false,
                    staminaCost: 0u);
                session?.TryMarkRewardsGranted();
            }
        }

        _sceneService.RecordSettledDungeonRun(
            ctx.Uid,
            gameId,
            session?.GameUniqueId ?? 0L,
            isPass: isPass,
            passTime: passTime,
            rewardsGranted: autoRewardPlan is not null || (session?.RewardsGranted ?? false),
            settledAtSec: nowSec,
            sessionGeneration: ctx.SessionGeneration);

        await ctx.SaveAsync(CancellationToken.None);

        // Order matters for Unity client settlement:
        // 1. SC_GAME_MECHANICS_MODIFY_RECORDS: populates SubGameRecord + bestPassTimestamp before _UpdatePassInfo
        // 2. Reward toasts (RewardSourceType 66/67/68): populates InventorySystem.m_latestRewardPackDic
        // 3. SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE: sets BaseSubGame.m_passTimeMs & m_isPassNewTimeRecord
        // 4. SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD: triggers settlement popup consuming m_latestRewardPackDic[66/67/68]
        var modRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
        modRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
        await ctx.SendAsync(modRecords, ct);

        if (autoRewardPlan is not null)
            await SendDungeonRewardSyncAsync(ctx, autoRewardPlan, ct);

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
        {
            GameId = gameId,
            IsPass = isPass,
            ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
            PassTime = passTime,
            PassedExtraChallengeCount = isPass ? 1 : 0
        }, ct);

        if (autoRewardPlan is not null)
        {
            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
            {
                GameId = gameId,
                IsPass = true,
                ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                RewardMultiplier = 1,
                WithoutStaminaReward = false,
                UseStaminaReduce = false
            }, ct);
        }

        return true;
    }

    public async Task OnGameMechanicsReqRewardAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_REWARD req,
        CancellationToken ct)
    {
        var gameId = !string.IsNullOrWhiteSpace(req.GameId)
            ? req.GameId
            : ctx.Player.Dungeon.ActiveDungeonId;
        if (string.IsNullOrWhiteSpace(gameId) &&
            _sceneService.TryGetSettledDungeonRun(ctx.Uid, null, out var fallbackSettled))
        {
            gameId = fallbackSettled.GameId;
        }
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var multiplier = Math.Clamp(req.RewardMultiplier <= 0 ? 1 : req.RewardMultiplier, 1, 10);
        ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var dungeon);

        var nowSec = PlayerSessionContext.ServerTimeSec();

        ActiveDungeonInstance? session = null;
        if (_activeDungeons.TryGetForSession(ctx, out var active) &&
            active is not null &&
            string.Equals(active.GameId, gameId, StringComparison.Ordinal))
        {
            session = active;
        }

        var hasSettledRun = false;
        SettledDungeonRunInfo settledRun = default!;
        if (session is null)
        {
            hasSettledRun = _sceneService.TryGetSettledDungeonRun(ctx.Uid, gameId, out settledRun);
        }

        // Require either a completed active session or a matching non-expired settled run.
        if (session is not null)
        {
            if (!session.IsCompleted)
            {
                _logger.LogWarning(
                    "UID {Uid}: rejecting CS_GAME_MECHANICS_REQ_REWARD for incomplete active dungeon session '{GameId}'.",
                    ctx.Uid,
                    gameId);
                return;
            }
        }
        else if (!hasSettledRun)
        {
            _logger.LogWarning(
                "UID {Uid}: rejecting CS_GAME_MECHANICS_REQ_REWARD for '{GameId}' without completed session or settled run.",
                ctx.Uid,
                gameId);
            return;
        }

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        if (record.LastEnterTs == 0)
            record.LastEnterTs = nowSec;

        // Prevent granting rewards on a run that already settled as failed.
        if ((session is not null && !session.IsPass) ||
            (session is null && !settledRun.IsPass))
        {
            var failedModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            failedModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
            await ctx.SendAsync(failedModRecords, ct);

            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
            {
                GameId = gameId,
                IsPass = false,
                ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                RewardMultiplier = multiplier,
                WithoutStaminaReward = req.WithoutStaminaReward,
                UseStaminaReduce = req.UseStaminaReduce
            }, ct);
            return;
        }

        // Prevent double-granting rewards for the same dungeon run (including post-leave and cross-dungeon ReqReward replays!).
        if ((session is not null && session.RewardsGranted) ||
            (session is null && settledRun.RewardsGranted))
        {
            var alreadyModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            alreadyModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
            await ctx.SendAsync(alreadyModRecords, ct);

            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
            {
                GameId = gameId,
                IsPass = true,
                ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                RewardMultiplier = multiplier,
                WithoutStaminaReward = req.WithoutStaminaReward,
                UseStaminaReduce = req.UseStaminaReduce
            }, ct);
            return;
        }

        var baseStaminaCost = dungeon?.CostStamina ?? 0u;
        var staminaCost = req.WithoutStaminaReward ? 0u : baseStaminaCost * (uint)multiplier;
        var trainer = _trainers.GetOrDefault(ctx.Uid);

        if (staminaCost > 0 && !trainer.InfiniteStamina && ctx.Player.Adventure.CurStamina < staminaCost)
        {
            _logger.LogWarning(
                "UID {Uid}: insufficient stamina ({Cur} < {Cost}) for dungeon reward '{GameId}'.",
                ctx.Uid,
                ctx.Player.Adventure.CurStamina,
                staminaCost,
                gameId);
            return;
        }

        // Reject already-cancelled connections before mutating player state.
        ct.ThrowIfCancellationRequested();

        // Atomically apply stamina deduction + all clear rewards + record updates in memory (zero network awaits)
        // BEFORE marking RewardsGranted or writing SC_SYNC_STAMINA to the socket.
        var deductedStamina = false;
        if (staminaCost > 0 && !trainer.InfiniteStamina)
        {
            await _inventory.ModifyStaminaAsync(ctx.Player, liveCtx: null, -(int)staminaCost, CancellationToken.None);
            deductedStamina = true;
        }

        var rewardPlan = await ApplyDungeonClearRewardsInMemoryAsync(
            ctx,
            dungeon,
            record,
            multiplier,
            req.WithoutStaminaReward,
            staminaCost);

        record.IsPass = true;
        if (record.ClearCount == 0)
            record.ClearCount = 1;

        if (session is not null)
        {
            session.TryMarkRewardsGranted();
        }
        else
        {
            _sceneService.TryMarkSettledDungeonRewardsGranted(ctx.Uid, gameId);
        }

        _sceneService.RecordSettledDungeonRun(
            ctx.Uid,
            gameId,
            session?.GameUniqueId ?? settledRun.GameUniqueId,
            isPass: true,
            passTime: session is not null && session.PassTime >= 1_000
                ? session.PassTime
                : (settledRun.PassTime >= 1_000 ? settledRun.PassTime : 1_000),
            rewardsGranted: true,
            settledAtSec: nowSec,
            sessionGeneration: ctx.SessionGeneration);

        // Persist the complete atomic stamina + rewards mutation BEFORE emitting network packets,
        // so a mid-send disconnect during SC_SYNC_STAMINA can never consume stamina/claim without granting rewards.
        await ctx.SaveAsync(CancellationToken.None);

        if (deductedStamina)
        {
            var adv = ctx.Player.Adventure;
            await ctx.SendAsync(new SC_SYNC_STAMINA
            {
                CurStamina = adv.CurStamina,
                MaxStamina = adv.MaxStamina,
                NextRecoverTime = adv.NextRecoverTime,
                Delta = -(int)staminaCost
            }, ct);
        }

        await SendDungeonRewardSyncAsync(ctx, rewardPlan, ct);

        var modRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
        modRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
        await ctx.SendAsync(modRecords, ct);

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
        {
            GameId = gameId,
            IsPass = true,
            ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
            RewardMultiplier = multiplier,
            WithoutStaminaReward = req.WithoutStaminaReward,
            UseStaminaReduce = req.UseStaminaReduce
        }, ct);
    }

    private async Task<DungeonRewardSyncPlan> ApplyDungeonClearRewardsInMemoryAsync(
        PlayerSessionContext ctx,
        DungeonTableEntry? dungeon,
        DungeonClearRecord record,
        int multiplier,
        bool withoutStaminaReward,
        uint staminaCost)
    {
        var baseStaminaCost = dungeon?.CostStamina ?? 0u;
        long rewardAdvExpToAdd = 0;
        var hasBuiltInAdvExp = false;

        var adv = ctx.Player.Adventure;
        var advLevelBefore = adv.Level;
        var advExpBefore = adv.Exp;
        var maxStaminaBefore = adv.MaxStamina;
        var unlockWlBefore = adv.UnlockWorldLevel;
        var weaponsCountBefore = ctx.Player.ItemBag.Weapons.Count;
        var equipsCountBefore = ctx.Player.ItemBag.Equips.Count;
        var gemsCountBefore = ctx.Player.ItemBag.Gems.Count;
        var charsCountBefore = ctx.Player.CharBag.Chars.Count;

        var groups = new List<DungeonRewardToastPlan>();
        ulong NextToastId() =>
            (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() +
            (ulong)Interlocked.Increment(ref _nextRewardToastSeq);

        // First-pass reward granted at most once per dungeon
        if (!record.OnceRewardGot)
        {
            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.FirstPassRewardId))
            {
                var firstItems = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, liveCtx: null, ctx.Assets, dungeon.FirstPassRewardId, multiplier: 1, sendToast: false, ct: CancellationToken.None);
                AccumulateAdventureExpInfo(firstItems, ref rewardAdvExpToAdd, ref hasBuiltInAdvExp);
                if (firstItems.Count > 0)
                {
                    groups.Add(new DungeonRewardToastPlan(
                        NextToastId(),
                        SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonFirstPass,
                        SendToast: true,
                        firstItems));
                }
            }

            record.OnceRewardGot = true;
            SceneScriptsAndDungeonExtrasHandlers.AddDungeonRewardedId(
                record,
                SceneScriptsAndDungeonExtrasHandlers.DungeonRewardTypeFirstPass);
        }

        // Standard repeatable reward (multiplied) unless skipped via WithoutStaminaReward on stamina-gated dungeons
        if (!withoutStaminaReward || baseStaminaCost == 0)
        {
            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.RewardId))
            {
                var mainItems = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, liveCtx: null, ctx.Assets, dungeon.RewardId, multiplier: multiplier, sendToast: false, ct: CancellationToken.None);
                AccumulateAdventureExpInfo(mainItems, ref rewardAdvExpToAdd, ref hasBuiltInAdvExp);
                if (mainItems.Count > 0)
                {
                    groups.Add(new DungeonRewardToastPlan(
                        NextToastId(),
                        SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonMainReward,
                        SendToast: true,
                        mainItems));
                }
            }

            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.ExtraRewardId))
            {
                var extraItems = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, liveCtx: null, ctx.Assets, dungeon.ExtraRewardId, multiplier: multiplier, sendToast: false, ct: CancellationToken.None);
                AccumulateAdventureExpInfo(extraItems, ref rewardAdvExpToAdd, ref hasBuiltInAdvExp);
                if (extraItems.Count > 0)
                {
                    groups.Add(new DungeonRewardToastPlan(
                        NextToastId(),
                        SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonExtraReward,
                        SendToast: true,
                        extraItems));
                    SceneScriptsAndDungeonExtrasHandlers.AddDungeonRewardedId(
                        record,
                        SceneScriptsAndDungeonExtrasHandlers.DungeonRewardTypeExtra);
                }
            }
        }

        // Grant Adventure EXP (extracted RewardTable uses "item_adventureexp"; fallback if no exp item in table)
        var advExpAdded = hasBuiltInAdvExp;
        if (rewardAdvExpToAdd > 0)
        {
            await _inventory.AddAdventureExpAsync(ctx.Player, liveCtx: null, ctx.Assets, rewardAdvExpToAdd, CancellationToken.None);
            advExpAdded = true;
        }
        else if (!hasBuiltInAdvExp)
        {
            var fallbackExp = staminaCost > 0 ? staminaCost * 6L : 100L * multiplier;
            await _inventory.AddAdventureExpAsync(ctx.Player, liveCtx: null, ctx.Assets, fallbackExp, CancellationToken.None);
            advExpAdded = fallbackExp > 0;
        }

        return new DungeonRewardSyncPlan(
            groups,
            advLevelBefore,
            advExpBefore,
            maxStaminaBefore,
            unlockWlBefore,
            weaponsCountBefore,
            equipsCountBefore,
            gemsCountBefore,
            charsCountBefore,
            advExpAdded);
    }

    private async Task SendDungeonRewardSyncAsync(
        PlayerSessionContext ctx,
        DungeonRewardSyncPlan plan,
        CancellationToken ct)
    {
        foreach (var group in plan.Groups)
        {
            if (group.GrantedItems.Count == 0)
                continue;

            if (group.SendToast)
            {
                await ctx.SendAsync(new SC_REWARD_TOAST_BEGIN
                {
                    RewardSourceType = group.RewardSourceType,
                    RewardToastInstId = group.ToastId
                }, ct);
            }

            var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = group.ToastId };
            foreach (var (itemId, count) in group.GrantedItems)
            {
                toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = itemId, Count = count });

                if (string.Equals(itemId, "item_adventureexp", StringComparison.Ordinal) ||
                    string.Equals(itemId, "item_adventure_exp", StringComparison.Ordinal) ||
                    string.Equals(itemId, "item_player_exp", StringComparison.Ordinal))
                {
                    continue;
                }

                if (ctx.Assets.Extracted.Items.TryGetValue(itemId, out var itemEntry) &&
                    itemEntry.Type is 5 or 6 or 19)
                {
                    continue;
                }

                if (ctx.Assets.Weapons.ContainsKey(itemId) ||
                    (ctx.Assets.Characters.ContainsKey(itemId) && ctx.Assets.CharSkillMap.ContainsKey(itemId)))
                {
                    continue;
                }

                if (InventoryService.IsWalletCurrency(itemId, ctx.Assets))
                {
                    await ctx.SendAsync(new SC_WALLET_SYNC_MONEY
                    {
                        Id = itemId,
                        Amount = _inventory.GetMoney(ctx.Player, itemId),
                        OpAmount = count
                    }, ct);
                }
                else
                {
                    var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                    depotMod.Items[itemId] = _inventory.GetItemCount(ctx.Player, itemId);
                    var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    scopeMod.Depot[InventoryService.DefaultStackableDepotType] = depotMod;
                    await ctx.SendAsync(scopeMod, ct);
                }
            }

            if (group.SendToast)
            {
                await ctx.SendAsync(toastEnd, ct);
            }
        }

        // Sync any newly granted instance items (weapons, equips, gems, characters).
        var newChars = ctx.Player.CharBag.Chars;
        for (var i = plan.WeaponsCountBefore; i < ctx.Player.ItemBag.Weapons.Count; i++)
        {
            var weapon = ctx.Player.ItemBag.Weapons[i];
            ulong equipCharObjId = 0;
            for (var c = plan.CharsCountBefore; c < newChars.Count; c++)
            {
                if (newChars[c].WeaponInstId == weapon.InstId)
                {
                    equipCharObjId = newChars[c].ObjId;
                    break;
                }
            }

            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, equipCharObjId, ctx.Assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[1] = depotMod;
            await ctx.SendAsync(scopeMod, ct);
        }

        for (var i = plan.EquipsCountBefore; i < ctx.Player.ItemBag.Equips.Count; i++)
        {
            var equip = ctx.Player.ItemBag.Equips[i];
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, equipCharObjId: 0, ctx.Assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[3] = depotMod;
            await ctx.SendAsync(scopeMod, ct);
        }

        for (var i = plan.GemsCountBefore; i < ctx.Player.ItemBag.Gems.Count; i++)
        {
            var gem = ctx.Player.ItemBag.Gems[i];
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeaponId: 0, ctx.Assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[2] = depotMod;
            await ctx.SendAsync(scopeMod, ct);
        }

        for (var i = plan.CharsCountBefore; i < newChars.Count; i++)
        {
            var charInfo = CharPacketBuilder.BuildCharInfo(newChars[i], ctx.Assets, includeTalents: true);
            if (charInfo is not null)
            {
                await ctx.SendAsync(new SC_CHAR_BAG_ADD_CHAR
                {
                    Char = charInfo,
                    ScopeName = 1
                }, ct);
            }
        }

        if (plan.AdvExpAdded)
        {
            var adv = ctx.Player.Adventure;
            await ctx.SendAsync(new SC_ADVENTURE_LEVEL_MODIFY
            {
                Level = adv.Level,
                Exp = adv.Exp
            }, ct);

            if (adv.Level != plan.AdvLevelBefore)
                await LoginSyncService.SyncBaseDataAsync(ctx, ct);

            if (adv.MaxStamina > plan.MaxStaminaBefore)
            {
                await ctx.SendAsync(new SC_SYNC_STAMINA
                {
                    CurStamina = adv.CurStamina,
                    MaxStamina = adv.MaxStamina,
                    NextRecoverTime = adv.NextRecoverTime
                }, ct);
            }

            if (adv.UnlockWorldLevel > plan.UnlockWorldLevelBefore)
            {
                await ctx.SendAsync(new SC_ADVENTURE_WORLD_LEVEL_MODIFY
                {
                    WorldLevel = adv.WorldLevel,
                    UnlockWorldLevel = adv.UnlockWorldLevel,
                    LastSetWorldLevelTs = adv.LastSetWorldLevelTs
                }, ct);
            }
        }
    }

    public async Task OnRestartDungeonAsync(
        PlayerSessionContext ctx,
        CS_RESTART_DUNGEON req,
        CancellationToken ct)
    {
        var dungeonId = !string.IsNullOrWhiteSpace(req.DungeonId)
            ? req.DungeonId
            : ctx.Player.Dungeon.ActiveDungeonId;

        var healedChars = HealActiveTeam(ctx, restoreSp: true, alsoHealDeadRoster: true);
        _sceneService.RespawnCharTeam(ctx);

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        DungeonClearRecord? restartRecord = null;
        if (!string.IsNullOrWhiteSpace(dungeonId))
        {
            restartRecord = GetOrAddDungeonRecord(ctx.Player.Dungeon, dungeonId);
            restartRecord.LastEnterTs = nowSec;
        }

        List<DungeonSpawnedEnemy>? oldAliveEnemies = null;
        if (_activeDungeons.TryGetForSession(ctx, out var session) && session is not null)
        {
            oldAliveEnemies = session.GetAliveSpawnedEnemies();
            ctx.Assets.Extracted.Dungeons.TryGetValue(session.GameId, out var dungeon);
            ctx.Assets.LevelsByNumId.TryGetValue(
                session.SceneNumId > 0 ? session.SceneNumId : ctx.Player.Scene.LevelId,
                out var levelCfg);
            var freshUniqueId = _activeDungeons.NextGameUniqueId();
            var freshEnemies = ActiveDungeonRegistry.BuildDungeonSpawnedEnemies(
                ctx.Assets,
                dungeon,
                levelCfg,
                ResolveWorldMonsterBaseLevel(ctx),
                freshUniqueId);

            _activeDungeons.Set(
                ctx.Uid,
                session.CloneForRestart(ctx.SessionGeneration, freshEnemies, restartTsSec: nowSec, restartTsMs: nowMs));
        }

        var restartSceneNumId = session?.SceneNumId > 0 ? session.SceneNumId : ctx.Player.Scene.LevelId;
        SceneService.ClearSceneCheckpoints(ctx.Player, restartSceneNumId);
        ctx.Level.ClearKilledEnemies();
        _sceneService.ClearSettledDungeonRun(ctx.Uid, session?.GameId ?? dungeonId);

        if (oldAliveEnemies is { Count: > 0 })
        {
            var leaveOld = new SC_OBJECT_LEAVE_VIEW();
            foreach (var oldEnemy in oldAliveEnemies)
            {
                leaveOld.ObjList.Add(new LEAVE_OBJECT_INFO
                {
                    ObjType = MonsterObjType,
                    ObjId = oldEnemy.EntityId
                });
            }
            await ctx.SendAsync(leaveOld, ct);
        }

        await ctx.SendAsync(new SC_RESTART_DUNGEON_BEGIN
        {
            DungeonId = dungeonId
        }, ct);

        foreach (var ch in healedChars)
            await SendCharSyncStatusAsync(ctx, ch, ct);

        await ctx.SendAsync(new SC_RESTART_DUNGEON
        {
            DungeonId = dungeonId
        }, ct);

        if (restartRecord is not null)
        {
            var restartModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            restartModRecords.GameRecords.Add(BuildMechanicsRecordProto(restartRecord));
            await ctx.SendAsync(restartModRecords, ct);
        }

        await _sceneService.SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrReviveByDungeonRestart, ct);
        await _sceneService.RefreshVisibleObjectsAsync(ctx, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnLeaveDungeonAsync(
        PlayerSessionContext ctx,
        CS_LEAVE_DUNGEON req,
        CancellationToken ct)
    {
        var dungeonData = ctx.Player.Dungeon;
        var dungeonId = !string.IsNullOrWhiteSpace(req.DungeonId)
            ? req.DungeonId
            : dungeonData.ActiveDungeonId;

        _activeDungeons.TryRemoveForGeneration(ctx.Uid, ctx.SessionGeneration, out var session);
        _sceneService.RecordSettledDungeonFromSession(ctx.Uid, session, PlayerSessionContext.ServerTimeSec());

        var leavingDungeonSceneNumId = session?.SceneNumId > 0
            ? session.SceneNumId
            : ActiveDungeonRegistry.ResolveDungeonSceneNumId(ctx.Assets, dungeonId);
        if (leavingDungeonSceneNumId <= 0)
            leavingDungeonSceneNumId = ctx.Player.Scene.LevelId;
        SceneService.ClearSceneCheckpoints(ctx.Player, leavingDungeonSceneNumId);

        if (dungeonData.ReturnLevelId > 0)
        {
            ctx.Player.Scene.LevelId = dungeonData.ReturnLevelId;
            if (dungeonData.ReturnPosition.Length >= 3)
            {
                ctx.Player.Scene.Position =
                [
                    dungeonData.ReturnPosition[0],
                    dungeonData.ReturnPosition[1],
                    dungeonData.ReturnPosition[2]
                ];
            }
        }
        else if (ctx.Assets.LevelsByStrId.TryGetValue(DefaultPlayerFactory.DefaultLevel, out var defaultLevel))
        {
            ctx.Player.Scene.LevelId = defaultLevel.IdNum;
            ctx.Player.Scene.Position = [.. DefaultPlayerFactory.DefaultPosition];
        }

        dungeonData.ActiveDungeonId = "";

        _logger.LogInformation(
            "UID {Uid}: leaving dungeon '{DungeonId}' (leaveType={LeaveType}) -> return levelId={LevelId}.",
            ctx.Uid,
            dungeonId,
            req.LeaveType,
            ctx.Player.Scene.LevelId);

        await ctx.SendAsync(new SC_LEAVE_DUNGEON
        {
            DungeonId = dungeonId
        }, ct);

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST
        {
            GameId = dungeonId,
            GameInstId = session?.GameInstId ?? "",
            GameUniqueId = session?.GameUniqueId ?? 0L
        }, ct);

        await ctx.SaveAsync(ct);
        await _sceneService.BeginChangeSceneAsync(ctx, ct);
    }

    public async Task OnDungeonRecoverApAsync(
        PlayerSessionContext ctx,
        CS_DUNGEON_RECOVER_AP req,
        CancellationToken ct)
    {
        var totalRecovered = 0;

        if (req.UseMoney)
        {
            var buyCount = req.ExpectMoneyBuyCount > 0 ? req.ExpectMoneyBuyCount : 1;
            if (await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, "item_originium_recharge", buyCount, ct))
            {
                totalRecovered += buyCount * OriginiumStaminaRecovery;
            }
            else
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient item_originium_recharge to buy {Count}x stamina recovery.",
                    ctx.Uid,
                    buyCount);
            }
        }

        foreach (var bundle in req.Items)
        {
            if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                continue;

            var apPerItem = ctx.Assets.Extracted.RecoverApItems.TryGetValue(bundle.Id, out var apCfg)
                ? apCfg.ApRecoverValue
                : DefaultApItemRecovery;

            if (await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, bundle.Id, bundle.Count, ct: ct))
                totalRecovered += checked((int)(apPerItem * (uint)bundle.Count));
        }

        foreach (var inst in req.InstItems)
        {
            if (string.IsNullOrWhiteSpace(inst.Id) || inst.Count <= 0)
                continue;

            var apPerItem = ctx.Assets.Extracted.RecoverApItems.TryGetValue(inst.Id, out var apCfg)
                ? apCfg.ApRecoverValue
                : DefaultApItemRecovery;

            if (await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, inst.Id, inst.Count, ct: ct))
                totalRecovered += checked((int)(apPerItem * (uint)inst.Count));
        }

        if (totalRecovered > 0)
        {
            await _inventory.ModifyStaminaAsync(ctx.Player, ctx, totalRecovered, ct);
            await ctx.SaveAsync(ct);
        }
        else
        {
            var adv = ctx.Player.Adventure;
            await ctx.SendAsync(new SC_SYNC_STAMINA
            {
                CurStamina = adv.CurStamina,
                MaxStamina = adv.MaxStamina,
                NextRecoverTime = adv.NextRecoverTime,
                Delta = 0
            }, ct);
        }
    }

    // -------------------------------------------------------------------------
    // Adventure Level & World Level
    // -------------------------------------------------------------------------

    public async Task OnAdventureSetWorldLevelAsync(
        PlayerSessionContext ctx,
        CS_ADVENTURE_SET_WORLD_LEVEL req,
        CancellationToken ct)
    {
        var adv = ctx.Player.Adventure;
        var maxWorldLv = Math.Max(1, ctx.Assets.GetMaxWorldLevel());
        var requestedWl = Math.Clamp(req.WorldLevel, 1, maxWorldLv);

        if (ctx.Assets.Extracted.AdventureWorldLevels.TryGetValue(requestedWl, out var wlCfg) &&
            adv.Level >= wlCfg.NeedAdventureLv &&
            requestedWl > adv.UnlockWorldLevel)
        {
            adv.UnlockWorldLevel = requestedWl;
        }

        adv.UnlockWorldLevel = Math.Clamp(adv.UnlockWorldLevel, 1, maxWorldLv);
        var maxAllowed = Math.Clamp(adv.UnlockWorldLevel, 1, maxWorldLv);
        adv.WorldLevel = Math.Clamp(requestedWl, 1, maxAllowed);
        adv.LastSetWorldLevelTs = PlayerSessionContext.ServerTimeSec();

        await ctx.SendAsync(new SC_ADVENTURE_WORLD_LEVEL_MODIFY
        {
            WorldLevel = adv.WorldLevel,
            UnlockWorldLevel = adv.UnlockWorldLevel,
            LastSetWorldLevelTs = adv.LastSetWorldLevelTs
        }, ct);

        await LoginSyncService.SyncDoodadGroupsAsync(ctx, ct, asModify: true);

        await ctx.SaveAsync(ct);
    }

    public async Task OnAdventureTakeRewardAllAsync(
        PlayerSessionContext ctx,
        CS_ADVENTURE_TAKE_REWARD_ALL _,
        CancellationToken ct)
    {
        var adv = ctx.Player.Adventure;
        var claimed = new HashSet<int>(adv.ClaimedAdventureLevels);
        var anyClaimed = false;

        foreach (var level in ctx.Assets.Extracted.AdventureLevels.Keys.OrderBy(k => k))
        {
            if (level > adv.Level)
                break;
            if (claimed.Contains(level))
                continue;

            var entry = ctx.Assets.Extracted.AdventureLevels[level];
            if (string.IsNullOrWhiteSpace(entry.RewardId))
                continue;

            await _inventory.GrantRewardByIdAsync(
                ctx.Player, ctx, ctx.Assets, entry.RewardId, multiplier: 1, sendToast: true, ct: ct);

            adv.ClaimedAdventureLevels.Add(level);
            claimed.Add(level);
            anyClaimed = true;
        }

        if (anyClaimed)
        {
            adv.ClaimedAdventureLevels.Sort();
            await ctx.SaveAsync(ct);
        }
    }

    // -------------------------------------------------------------------------
    // Trainer Helpers
    // -------------------------------------------------------------------------

    public async Task<(int KilledCount, List<ulong> KilledIds, long GoldGranted, long AdvExpGranted)> KillNearbyEnemiesAsync(
        PlayerSessionContext ctx,
        float radius,
        int maxCount,
        bool grantDrops,
        CancellationToken ct)
    {
        var killedIds = new List<ulong>();
        var levelId = ctx.Player.Scene.LevelId;
        var leaderPos = SceneService.GetLiveLeaderPosition(ctx);
        var limit = Math.Clamp(maxCount, 1, 500);
        var useRadius = radius > 0f;
        var radiusSq = (double)radius * radius;

        var candidates = new List<(ulong EntityId, double DistSq)>();
        ActiveDungeonInstance? activeDungeon = null;
        if (_activeDungeons.TryGetForSession(ctx, out var session) &&
            session is not null &&
            session.SceneNumId == levelId &&
            session.SpawnedEnemies.Count > 0)
        {
            activeDungeon = session;
            foreach (var enemy in session.GetAliveSpawnedEnemies())
            {
                if (ctx.Level.IsEnemyKilled(enemy.EntityId))
                    continue;

                var dx = (double)enemy.Position.X - leaderPos.X;
                var dy = (double)enemy.Position.Y - leaderPos.Y;
                var dz = (double)enemy.Position.Z - leaderPos.Z;
                var distSq = dx * dx + dy * dy + dz * dz;

                if (useRadius && distSq > radiusSq)
                    continue;

                candidates.Add((enemy.EntityId, distSq));
            }
        }
        else if (ctx.Assets.EnemiesByLevelId.TryGetValue(levelId, out var enemies) && enemies.Count > 0)
        {
            foreach (var (entityId, info) in enemies)
            {
                if (ctx.Level.IsEnemyKilled(entityId))
                    continue;

                var dx = (double)info.Position.X - leaderPos.X;
                var dy = (double)info.Position.Y - leaderPos.Y;
                var dz = (double)info.Position.Z - leaderPos.Z;
                var distSq = dx * dx + dy * dy + dz * dz;

                if (useRadius && distSq > radiusSq)
                    continue;

                candidates.Add((entityId, distSq));
            }
        }

        if (candidates.Count == 0)
            return (0, killedIds, 0L, 0L);

        candidates.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
        var killCount = Math.Min(candidates.Count, limit);
        var leaveChunk = new SC_OBJECT_LEAVE_VIEW();
        var allDungeonTargetsDead = false;

        for (var i = 0; i < killCount; i++)
        {
            var id = candidates[i].EntityId;
            ctx.Level.MarkEnemyKilled(id);
            ctx.Player.Dungeon.TotalEnemyKills++;
            killedIds.Add(id);

            if (activeDungeon is not null)
            {
                var (wasDungeonEnemy, allDead) = activeDungeon.TryMarkEnemyKilled(id);
                if (wasDungeonEnemy && allDead)
                    allDungeonTargetsDead = true;
            }

            leaveChunk.ObjList.Add(new LEAVE_OBJECT_INFO
            {
                ObjType = MonsterObjType,
                ObjId = id
            });

            if (leaveChunk.ObjList.Count >= 128)
            {
                await ctx.SendAsync(leaveChunk, ct);
                leaveChunk = new SC_OBJECT_LEAVE_VIEW();
            }
        }

        if (leaveChunk.ObjList.Count > 0)
            await ctx.SendAsync(leaveChunk, ct);

        var trainer = _trainers.GetOrDefault(ctx.Uid);
        var dropMult = Math.Clamp(trainer.DropMultiplier, 1, 50);
        var worldLv = Math.Max(1, ctx.Player.Adventure.WorldLevel);
        var advExpGranted = BaseEnemyKillAdventureExp * dropMult * killedIds.Count;
        var goldGranted = BaseEnemyKillGold * worldLv * dropMult * killedIds.Count;

        await _inventory.AddAdventureExpAsync(ctx.Player, ctx, ctx.Assets, advExpGranted, ct);
        await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_gold", goldGranted, ct);

        if (grantDrops)
        {
            var perKillDrops = BuildEnemyDropItems(ctx, worldLv, dropMult);
            foreach (var (itemId, count) in perKillDrops)
            {
                var total = count * killedIds.Count;
                if (total <= 0)
                    continue;
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, total, ct);
                if (string.Equals(itemId, "item_gold", StringComparison.Ordinal))
                    goldGranted += total;
            }
        }

        var savedByCompletion = false;
        if (allDungeonTargetsDead && activeDungeon is not null && (!activeDungeon.IsCompleted || !activeDungeon.RewardsGranted))
        {
            savedByCompletion = await CompleteDungeonSessionAsync(ctx, activeDungeon.GameId, isPass: true, autoGrantRewards: true, ct);
        }

        if (!savedByCompletion)
        {
            await ctx.SaveAsync(ct);
        }

        return (killedIds.Count, killedIds, goldGranted, advExpGranted);
    }

    public async Task<int> RefillUltimateSpAsync(
        PlayerSessionContext ctx,
        bool allChars,
        CancellationToken ct)
    {
        var activeTeamIds = GetActiveTeamObjIds(ctx);
        var targets = allChars
            ? ctx.Player.CharBag.Chars
            : ctx.Player.CharBag.Chars.Where(c => activeTeamIds.Contains(c.ObjId)).ToList();

        var count = 0;
        foreach (var ch in targets)
        {
            var (_, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
            ch.UltimateSp = Math.Max(maxSp, 300f);
            count++;

            if (activeTeamIds.Contains(ch.ObjId))
            {
                await SendCharPropertyChangeAsync(ctx, ch, ct);
                await SendCharSyncStatusAsync(ctx, ch, ct);
            }
        }

        if (count > 0)
            await ctx.SaveAsync(ct);

        return count;
    }

    public async Task<(int HealedCount, int RevivedCount)> HealAndReviveAllAsync(
        PlayerSessionContext ctx,
        bool restoreSp,
        bool allChars,
        CancellationToken ct)
    {
        var activeTeamIds = GetActiveTeamObjIds(ctx);
        var targets = allChars
            ? ctx.Player.CharBag.Chars
            : ctx.Player.CharBag.Chars.Where(c => activeTeamIds.Contains(c.ObjId)).ToList();

        var healedCount = 0;
        var revivedCount = 0;

        foreach (var ch in targets)
        {
            var (maxHp, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
            if (ch.IsDead)
            {
                ch.IsDead = false;
                revivedCount++;
            }

            ch.Hp = maxHp;
            if (restoreSp)
            {
                var safeSp = float.IsFinite(ch.UltimateSp) ? ch.UltimateSp : 0f;
                ch.UltimateSp = Math.Max(safeSp, Math.Max(maxSp, 300f));
            }

            SyncLevelCharHp(ctx, ch);
            healedCount++;

            if (activeTeamIds.Contains(ch.ObjId))
            {
                await SendCharPropertyChangeAsync(ctx, ch, ct);
                await SendCharSyncStatusAsync(ctx, ch, ct);
            }
        }

        if (healedCount > 0)
            await ctx.SaveAsync(ct);

        return (healedCount, revivedCount);
    }

    private static HashSet<ulong> GetActiveTeamObjIds(PlayerSessionContext ctx)
    {
        var ids = new HashSet<ulong>();
        var charBag = ctx.Player.CharBag;
        if (charBag.CurrTeamIndex >= 0 && charBag.CurrTeamIndex < charBag.Teams.Count)
        {
            foreach (var objId in charBag.Teams[charBag.CurrTeamIndex].CharObjIds)
                ids.Add(objId);
        }
        return ids;
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private bool IsValidKillableEnemy(PlayerSessionContext ctx, ulong entityId)
    {
        if (entityId == 0 || ctx.Level.IsEnemyKilled(entityId))
            return false;

        if (ctx.Player.CharBag.FindByObjId(entityId) is not null)
            return false;

        _activeDungeons.TryGetForSession(ctx, out var activeDungeon);
        if (activeDungeon is not null &&
            activeDungeon.SceneNumId == ctx.Player.Scene.LevelId &&
            activeDungeon.SpawnedEnemies.Count > 0)
        {
            return activeDungeon.ContainsSpawnedEnemy(entityId) &&
                   !activeDungeon.IsSpawnedEnemyKilled(entityId);
        }

        if (activeDungeon is not null && activeDungeon.ContainsSpawnedEnemy(entityId))
            return !activeDungeon.IsSpawnedEnemyKilled(entityId);

        // Synthetic server entity IDs (legacy 700B+/900B+ drops & 0x4000_0000_0000_0000UL+ dynamic bosses/summons)
        // are never unknown dynamic wave enemies.
        const ulong syntheticServerEntityIdFloor = 700_000_000_000UL;
        if (entityId >= syntheticServerEntityIdFloor || entityId >= ActiveDungeonRegistry.DungeonEnemyEntityIdBase)
            return false;

        if (ctx.Assets.WorldEntities.TryGetValue(entityId, out var worldEntity))
        {
            return worldEntity.EntityType == EndfieldConstants.WorldEntityEnemy &&
                   !string.IsNullOrEmpty(worldEntity.DetailId) &&
                   (int)(entityId / 100_000_000UL) == ctx.Player.Scene.LevelId;
        }

        // Dynamic wave enemies not present in static WorldEntityRegistry are only allowed inside active wave dungeons;
        // transient summons, projectiles, and ambient entities in hub/overworld scenes must never pay out enemy drops.
        return activeDungeon is not null ||
               !string.IsNullOrEmpty(ctx.Player.Dungeon.ActiveDungeonId);
    }

    private async Task HandleEnemyDieAsync(
        PlayerSessionContext ctx,
        ulong enemyEntityId,
        CancellationToken ct)
    {
        ctx.Level.MarkEnemyKilled(enemyEntityId);
        ctx.Player.Dungeon.TotalEnemyKills++;

        var leave = new SC_OBJECT_LEAVE_VIEW();
        leave.ObjList.Add(new LEAVE_OBJECT_INFO
        {
            ObjType = MonsterObjType,
            ObjId = enemyEntityId
        });
        await ctx.SendAsync(leave, ct);

        var trainer = _trainers.GetOrDefault(ctx.Uid);
        var dropMult = Math.Clamp(trainer.DropMultiplier, 1, 50);
        var worldLv = Math.Max(1, ctx.Player.Adventure.WorldLevel);
        await _inventory.AddAdventureExpAsync(ctx.Player, ctx, ctx.Assets, BaseEnemyKillAdventureExp * dropMult, ct);
        await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_gold", BaseEnemyKillGold * worldLv * dropMult, ct);

        var dropItems = BuildEnemyDropItems(ctx, worldLv, dropMult);
        if (trainer.AutoLootDrops)
        {
            foreach (var (itemId, count) in dropItems)
            {
                if (count > 0)
                    await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
            }
        }
        else
        {
            var dropId = unchecked((ulong)Interlocked.Increment(ref _nextDropId));
            _pendingDrops[dropId] = dropItems;

            var dropProto = new SCENE_DROP { DropId = dropId };
            foreach (var (itemId, count) in dropItems)
                dropProto.StackableItems[itemId] = count;

            await ctx.SendAsync(new SC_SCENE_DROP_CREATE
            {
                DropData = dropProto
            }, ct);
        }

        if (_activeDungeons.TryGetForSession(ctx, out var activeDungeon) &&
            activeDungeon is not null &&
            activeDungeon.SceneNumId == ctx.Player.Scene.LevelId)
        {
            var (wasDungeonEnemy, allTargetsDead) = activeDungeon.TryMarkEnemyKilled(enemyEntityId);
            if (wasDungeonEnemy && allTargetsDead && (!activeDungeon.IsCompleted || !activeDungeon.RewardsGranted))
            {
                await CompleteDungeonSessionAsync(ctx, activeDungeon.GameId, isPass: true, autoGrantRewards: true, ct);
            }
        }
    }

    private static int ResolveWorldMonsterBaseLevel(PlayerSessionContext ctx) =>
        ctx.Assets.Extracted.AdventureWorldLevels.TryGetValue(ctx.Player.Adventure.WorldLevel, out var wlCfg) &&
        wlCfg.MonsterBaseLv > 0
            ? wlCfg.MonsterBaseLv
            : 1;

    private static Dictionary<string, long> BuildEnemyDropItems(PlayerSessionContext ctx, int worldLv, int dropMult = 1)
    {
        var mult = Math.Clamp(dropMult, 1, 50);
        var items = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["item_gold"] = BaseDropGold * worldLv * mult
        };

        const string defaultExpCard = "item_expcard_stage1_low";
        if (ctx.Assets.Extracted.CharExpItems.ContainsKey(defaultExpCard))
        {
            items[defaultExpCard] = mult;
        }
        else
        {
            var fallbackExpItem = ctx.Assets.Extracted.CharExpItems.Keys.FirstOrDefault();
            if (!string.IsNullOrEmpty(fallbackExpItem))
                items[fallbackExpItem] = mult;
        }

        return items;
    }

    private static List<CharRecord> HealActiveTeam(
        PlayerSessionContext ctx,
        bool restoreSp,
        bool alsoHealDeadRoster)
    {
        var healed = new List<CharRecord>();
        var seen = new HashSet<ulong>();

        var charBag = ctx.Player.CharBag;
        if (charBag.CurrTeamIndex >= 0 && charBag.CurrTeamIndex < charBag.Teams.Count)
        {
            foreach (var objId in charBag.Teams[charBag.CurrTeamIndex].CharObjIds)
            {
                var ch = charBag.FindByObjId(objId);
                if (ch is null || !seen.Add(ch.ObjId))
                    continue;

                var (maxHp, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
                ch.IsDead = false;
                ch.Hp = maxHp;
                if (restoreSp)
                    ch.UltimateSp = Math.Max(float.IsFinite(ch.UltimateSp) ? ch.UltimateSp : 0f, maxSp);
                healed.Add(ch);
            }
        }

        if (alsoHealDeadRoster)
        {
            foreach (var ch in charBag.Chars)
            {
                if (!ch.IsDead || !seen.Add(ch.ObjId))
                    continue;

                var (maxHp, maxSp) = GetCharMaxVitals(ctx.Assets, ch);
                ch.IsDead = false;
                ch.Hp = maxHp;
                if (restoreSp)
                    ch.UltimateSp = Math.Max(float.IsFinite(ch.UltimateSp) ? ch.UltimateSp : 0f, maxSp);
                healed.Add(ch);
            }
        }

        return healed;
    }

    private static void SyncLevelCharHp(PlayerSessionContext ctx, CharRecord ch) =>
        ctx.Level.TryUpdateHp(ch.ObjId, ch.Hp);

    private static double SanitizeHp(double candidate, double fallback, double maxHp)
    {
        var safeMax = double.IsFinite(maxHp) && maxHp > 0.0 ? maxHp : 100.0;
        var safeFallback = double.IsFinite(fallback) ? Math.Clamp(fallback, 0.0, safeMax) : safeMax;
        return double.IsFinite(candidate) ? Math.Clamp(candidate, 0.0, safeMax) : safeFallback;
    }

    private static float SanitizeSp(double candidate, float fallback, float maxSp)
    {
        var safeMax = float.IsFinite(maxSp) && maxSp > 0f ? maxSp : 100f;
        var safeFallback = float.IsFinite(fallback) ? Math.Clamp(fallback, 0f, safeMax) : 0f;
        return double.IsFinite(candidate) ? (float)Math.Clamp(candidate, 0.0, safeMax) : safeFallback;
    }

    private static (double MaxHp, float MaxSp) GetCharMaxVitals(AssetManager assets, CharRecord ch)
    {
        var hp = 100.0;
        var sp = 100.0f;

        if (assets.CharNumToStr.TryGetValue(ch.TemplateId, out var charIdStr) &&
            assets.Characters.TryGetValue(charIdStr, out var charData) &&
            charData.Attributes.Count > 0)
        {
            var idx = Math.Clamp(ch.Level - 1, 0, charData.Attributes.Count - 1);
            foreach (var attr in charData.Attributes[idx].Attribute.Attrs)
            {
                if (attr.AttrType == EndfieldConstants.AttrMaxHp && double.IsFinite(attr.AttrValue) && attr.AttrValue > 0)
                    hp = attr.AttrValue;
                else if (attr.AttrType == EndfieldConstants.AttrMaxUltimateSp && double.IsFinite(attr.AttrValue) && attr.AttrValue > 0)
                    sp = (float)attr.AttrValue;
            }
        }

        return (hp, sp);
    }

    private static ValueTask SendCharPropertyChangeAsync(
        PlayerSessionContext ctx,
        CharRecord ch,
        CancellationToken ct) =>
        ctx.SendAsync(new SC_ENTITY_PROPERTY_CHANGE
        {
            InstId = ch.ObjId,
            Info = new BATTLE_INFO
            {
                Hp = ch.Hp,
                Ultimatesp = ch.UltimateSp
            }
        }, ct);

    private static ValueTask SendCharSyncStatusAsync(
        PlayerSessionContext ctx,
        CharRecord ch,
        CancellationToken ct) =>
        ctx.SendAsync(new SC_CHAR_SYNC_STATUS
        {
            Objid = ch.ObjId,
            IsDead = ch.IsDead,
            BattleInfo = new BATTLE_INFO
            {
                Hp = ch.Hp,
                Ultimatesp = ch.UltimateSp
            }
        }, ct);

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

    private static DungeonClearRecord GetOrAddDungeonRecord(PlayerDungeonData dungeonData, string dungeonId)
    {
        if (!dungeonData.Records.TryGetValue(dungeonId, out var rec))
        {
            rec = new DungeonClearRecord { DungeonId = dungeonId };
            dungeonData.Records[dungeonId] = rec;
        }
        return rec;
    }

    private static SCD_GAME_MECHANICS_RECORD BuildMechanicsRecordProto(DungeonClearRecord rec) =>
        SceneScriptsAndDungeonExtrasHandlers.BuildGameMechanicsRecord(rec);

    private static void AccumulateAdventureExpInfo(
        List<(string Id, long Count)> granted,
        ref long advExpToAdd,
        ref bool hasBuiltInAdvExp)
    {
        _ = advExpToAdd;
        foreach (var (id, count) in granted)
        {
            if (count <= 0)
                continue;

            // InventoryService.GrantItemOrCurrencyAsync already calls AddAdventureExpAsync for all three EXP item IDs.
            if (string.Equals(id, "item_adventureexp", StringComparison.Ordinal) ||
                string.Equals(id, "item_adventure_exp", StringComparison.Ordinal) ||
                string.Equals(id, "item_player_exp", StringComparison.Ordinal))
            {
                hasBuiltInAdvExp = true;
            }
        }
    }
}
