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

    private readonly SceneService _sceneService;
    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ActiveDungeonRegistry _activeDungeons;
    private readonly ILogger<BattleAndDungeonHandlers> _logger;

    private readonly ConcurrentDictionary<ulong, Dictionary<string, long>> _pendingDrops = new();

    private long _nextDropId = 900_000_000_000L;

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

    internal async Task<bool> InteractSpInteractiveCoreAsync(
        PlayerSessionContext ctx,
        CS_SCENE_INTERACT_SP_INTERACTIVE req,
        bool saveImmediately,
        CancellationToken ct)
    {
        var dirty = false;
        var sceneNumId = ctx.Player.Scene.LevelId;
        var objKey = $"{sceneNumId}:{req.ObjId}";
        var pois = ctx.Player.WorldPois ??= new PlayerWorldPoisData();

        SpInteractiveStateRecord GetOrAddSpState()
        {
            pois.SpInteractives ??= new Dictionary<string, SpInteractiveStateRecord>(StringComparer.Ordinal);
            if (!pois.SpInteractives.TryGetValue(objKey, out var rec))
            {
                rec = new SpInteractiveStateRecord();
                pois.SpInteractives[objKey] = rec;
            }
            rec.LastOpType = (int)req.OpType;
            return rec;
        }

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
                dirty = true;
            }
            else if (req.HasItemId && !string.IsNullOrWhiteSpace(req.ItemId))
            {
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, req.ItemId, 1, ct);
                await ctx.SendAsync(new SC_SCENE_DROP_DELETE { DropId = req.ObjId }, ct);
                dirty = true;
            }
        }
        else if (req.OpType == SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak &&
                 req.HasItemId &&
                 !string.IsNullOrWhiteSpace(req.ItemId))
        {
            await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, req.ItemId, 1, ct);
            dirty = true;
        }

        switch (req.DataCase)
        {
            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.NewHpRatio when req.ObjId != 0:
            {
                var clampedHpRatio = Math.Min(req.NewHpRatio, MaxSpInteractiveHpRatio);
                var rec = GetOrAddSpState();
                rec.HpRatio = clampedHpRatio;
                if (req.OpType == SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak && clampedHpRatio == 0)
                    rec.State = 1;
                dirty = true;
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.State when req.ObjId != 0:
            {
                var rec = GetOrAddSpState();
                rec.State = req.State;
                dirty = true;
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.AvailableList when req.ObjId != 0:
            {
                if (req.AvailableList is not null)
                {
                    var rec = GetOrAddSpState();
                    var count = Math.Min(req.AvailableList.AvailableList.Count, MaxSpInteractiveListCount);
                    var list = new List<bool>(count);
                    for (var i = 0; i < count; i++)
                        list.Add(req.AvailableList.AvailableList[i]);
                    rec.AvailableList = list;
                    dirty = true;
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.StateMulti when req.ObjId != 0:
            {
                if (req.StateMulti is not null)
                {
                    var rec = GetOrAddSpState();
                    var count = Math.Min(req.StateMulti.StateMulti.Count, MaxSpInteractiveListCount);
                    var list = new List<int>(count);
                    for (var i = 0; i < count; i++)
                        list.Add(req.StateMulti.StateMulti[i]);
                    rec.StateMulti = list;
                    dirty = true;
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.HornFinishId when req.ObjId != 0:
            {
                if (req.HornFinishId is not null)
                {
                    var rec = GetOrAddSpState();
                    rec.HornFinishId = req.HornFinishId.FinishId;
                    dirty = true;
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.LsEnable when req.ObjId != 0:
            {
                if (req.LsEnable is not null)
                {
                    var rec = GetOrAddSpState();
                    rec.LsEnabled = req.LsEnable.IsEnable;
                    dirty = true;
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.MovingPlatform when req.ObjId != 0:
            {
                if (req.MovingPlatform is not null)
                {
                    var rec = GetOrAddSpState();
                    rec.MovingPlatformState = req.MovingPlatform.State;
                    rec.MovingPlatformPosIndex = Math.Max(0, req.MovingPlatform.CurPosIndex);
                    dirty = true;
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
                    }
                    else
                    {
                        var pos = SceneService.GetLiveLeaderPosition(ctx);
                        var rot = SceneService.GetLiveLeaderRotation(ctx);
                        pois.SpCheckpoints[objKey] = new SpCheckpointRecord
                        {
                            SceneNumId = sceneNumId,
                            ObjId = req.ObjId,
                            Pos = [pos.X, pos.Y, pos.Z],
                            Rot = [rot.X, rot.Y, rot.Z],
                            ModifyTime = (ulong)Math.Max(0L, PlayerSessionContext.ServerTimeSec())
                        };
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
                        if (!pois.MapVars.TryGetValue(mapName, out var mapVars))
                        {
                            mapVars = [];
                            pois.MapVars[mapName] = mapVars;
                        }

                        var updateMsg = new SC_SCENE_UPDATE_MAP_VAR
                        {
                            MapName = mapName,
                            ResetTag = false
                        };
                        for (var i = 0; i < count; i++)
                        {
                            var idx = arg.Index[i];
                            var val = arg.Value[i];
                            mapVars[idx] = val;
                            updateMsg.MapVars[idx] = val;
                        }

                        await ctx.SendAsync(updateMsg, ct);
                        dirty = true;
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
                        var rec = GetOrAddSpState();
                        rec.RelatedTargetStates ??= [];
                        var updated = false;
                        for (var i = 0; i < count; i++)
                        {
                            var idx = arg.Index[i];
                            if (idx < 0)
                                continue;
                            rec.RelatedTargetStates[idx] = arg.Value[i];
                            updated = true;
                        }
                        dirty |= updated;
                    }
                }
                break;
            }

            case CS_SCENE_INTERACT_SP_INTERACTIVE.DataOneofCase.SetBitmapBit when req.ObjId != 0:
            {
                var arg = req.SetBitmapBit;
                if (arg is not null && arg.BitIndex.Count > 0)
                {
                    var rec = GetOrAddSpState();
                    var bits = new SortedSet<int>(rec.BitmapBits ?? []);
                    var count = Math.Min(arg.BitIndex.Count, MaxSpInteractiveListCount);
                    var added = false;
                    for (var i = 0; i < count; i++)
                    {
                        var bitIdx = arg.BitIndex[i];
                        if (bitIdx < 0 || bitIdx >= MaxSpInteractiveBitmapBitIndex)
                            continue;
                        added |= bits.Add(bitIdx);
                    }
                    if (added || rec.BitmapBits is null)
                    {
                        rec.BitmapBits = [.. bits];
                        dirty = true;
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
                        case SP_INTERACTIVE_OP_TYPE.ResetSwitch:
                            GetOrAddSpState().State = 0;
                            dirty = true;
                            break;
                        case SP_INTERACTIVE_OP_TYPE.IronActive:
                            GetOrAddSpState().State = 1;
                            dirty = true;
                            break;
                        case SP_INTERACTIVE_OP_TYPE.IronComplete:
                            GetOrAddSpState().State = 2;
                            dirty = true;
                            break;
                        case SP_INTERACTIVE_OP_TYPE.ErosionScan:
                            GetOrAddSpState().State = 1;
                            dirty = true;
                            break;
                    }
                }
                break;
            }
        }

        await ctx.SendAsync(new SC_SCENE_INTERACT_SP_INTERACTIVE
        {
            ObjId = req.ObjId
        }, ct);

        if (dirty && saveImmediately)
            await ctx.SaveAsync(ct);

        return dirty;
    }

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
        dungeonData.ActiveDungeonId = req.DungeonId;

        var record = GetOrAddDungeonRecord(dungeonData, req.DungeonId);
        record.LastEnterTs = nowSec;

        if (targetLevel is not null)
        {
            ctx.Player.Scene.LevelId = targetLevel.IdNum;
            ctx.Player.Scene.Position = [targetLevel.PlayerInitPos.X, targetLevel.PlayerInitPos.Y, targetLevel.PlayerInitPos.Z];
            ctx.Player.Scene.Rotation = [targetLevel.PlayerInitRot.X, targetLevel.PlayerInitRot.Y, targetLevel.PlayerInitRot.Z];
        }

        // Always reset killed enemy state on dungeon entry so re-entering spawns a fresh alive Boss.
        ctx.Level.ClearKilledEnemies();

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
        var expireTs = nowSec + DefaultChallengeDurationSec;

        if (_activeDungeons.TryGetForSession(ctx, out var existing) &&
            existing is not null &&
            string.Equals(existing.GameId, gameId, StringComparison.Ordinal))
        {
            existing.StartChallenge(nowSec, expireTs);
        }
        else
        {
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
                ChallengeStartTs = nowSec,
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
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        await CompleteDungeonSessionAsync(ctx, gameId, req.IsPass, autoGrantRewards: false, ct);
    }

    private async Task CompleteDungeonSessionAsync(
        PlayerSessionContext ctx,
        string gameId,
        bool isPass,
        bool autoGrantRewards,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var passTime = 1;

        ActiveDungeonInstance? session = null;
        if (_activeDungeons.TryGetForSession(ctx, out var active) &&
            active is not null &&
            string.Equals(active.GameId, gameId, StringComparison.Ordinal))
        {
            session = active;
            var startTs = session.ChallengeStartTs > 0 ? session.ChallengeStartTs : session.EnterTs;
            if (startTs > 0)
                passTime = (int)Math.Clamp(nowSec - startTs, 1, 3600);
        }

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        if (record.LastEnterTs == 0)
            record.LastEnterTs = nowSec;

        var newlyCompleted = session is null || session.TryMarkCompleted(isPass, passTime);
        if (!newlyCompleted)
        {
            // Already completed (e.g. Boss-kill auto-completion already ran before client sent DoCompletion).
            // Reply idempotently without incrementing clear counts or double-granting rewards.
            var recordedPass = session!.IsPass;
            var recordedTime = session.PassTime > 0 ? session.PassTime : passTime;

            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
            {
                GameId = gameId,
                IsPass = recordedPass,
                ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
                PassTime = recordedTime,
                PassedExtraChallengeCount = recordedPass ? 1 : 0
            }, ct);

            var existingModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            existingModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
            await ctx.SendAsync(existingModRecords, ct);
            return;
        }

        if (isPass)
        {
            record.IsPass = true;
            record.ClearCount++;
            if (record.BestPassTime <= 0 || passTime < record.BestPassTime)
                record.BestPassTime = passTime;
        }

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
        {
            GameId = gameId,
            IsPass = isPass,
            ForceLeaveTs = nowSec + DefaultForceLeaveGraceSec,
            PassTime = passTime,
            PassedExtraChallengeCount = isPass ? 1 : 0
        }, ct);

        if (isPass && autoGrantRewards)
        {
            ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var dungeon);
            var baseStaminaCost = dungeon?.CostStamina ?? 0u;
            if (baseStaminaCost == 0 && (session is null || session.TryMarkRewardsGranted()))
            {
                await GrantDungeonClearRewardsAsync(
                    ctx,
                    dungeon,
                    record,
                    multiplier: 1,
                    withoutStaminaReward: false,
                    staminaCost: 0u,
                    ct);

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
        }

        var modRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
        modRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
        await ctx.SendAsync(modRecords, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnGameMechanicsReqRewardAsync(
        PlayerSessionContext ctx,
        CS_GAME_MECHANICS_REQ_REWARD req,
        CancellationToken ct)
    {
        var gameId = !string.IsNullOrWhiteSpace(req.GameId)
            ? req.GameId
            : ctx.Player.Dungeon.ActiveDungeonId;
        if (string.IsNullOrWhiteSpace(gameId))
            return;

        var multiplier = Math.Clamp(req.RewardMultiplier <= 0 ? 1 : req.RewardMultiplier, 1, 10);
        ctx.Assets.Extracted.Dungeons.TryGetValue(gameId, out var dungeon);

        var record = GetOrAddDungeonRecord(ctx.Player.Dungeon, gameId);
        if (record.LastEnterTs == 0)
            record.LastEnterTs = PlayerSessionContext.ServerTimeSec();

        ActiveDungeonInstance? session = null;
        if (_activeDungeons.TryGetForSession(ctx, out var active) &&
            active is not null &&
            string.Equals(active.GameId, gameId, StringComparison.Ordinal))
        {
            session = active;
        }

        // Prevent double-granting rewards for the same dungeon run (e.g. already granted on Boss kill).
        if (session is not null && session.RewardsGranted)
        {
            await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
            {
                GameId = gameId,
                IsPass = true,
                ForceLeaveTs = PlayerSessionContext.ServerTimeSec() + DefaultForceLeaveGraceSec,
                RewardMultiplier = multiplier,
                WithoutStaminaReward = req.WithoutStaminaReward,
                UseStaminaReduce = req.UseStaminaReduce
            }, ct);

            var alreadyModRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
            alreadyModRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
            await ctx.SendAsync(alreadyModRecords, ct);
            return;
        }

        var baseStaminaCost = dungeon?.CostStamina ?? 0u;
        var staminaCost = req.WithoutStaminaReward ? 0u : baseStaminaCost * (uint)multiplier;
        var trainer = _trainers.GetOrDefault(ctx.Uid);

        if (staminaCost > 0 && !trainer.InfiniteStamina)
        {
            if (ctx.Player.Adventure.CurStamina < staminaCost)
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient stamina ({Cur} < {Cost}) for dungeon reward '{GameId}'.",
                    ctx.Uid,
                    ctx.Player.Adventure.CurStamina,
                    staminaCost,
                    gameId);
                return;
            }

            await _inventory.ModifyStaminaAsync(ctx.Player, ctx, -(int)staminaCost, ct);
        }

        if (session is not null && !session.TryMarkRewardsGranted())
            return;

        await GrantDungeonClearRewardsAsync(
            ctx,
            dungeon,
            record,
            multiplier,
            req.WithoutStaminaReward,
            staminaCost,
            ct);

        record.IsPass = true;
        if (record.ClearCount == 0)
            record.ClearCount = 1;

        await ctx.SendAsync(new SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
        {
            GameId = gameId,
            IsPass = true,
            ForceLeaveTs = PlayerSessionContext.ServerTimeSec() + DefaultForceLeaveGraceSec,
            RewardMultiplier = multiplier,
            WithoutStaminaReward = req.WithoutStaminaReward,
            UseStaminaReduce = req.UseStaminaReduce
        }, ct);

        var modRecords = new SC_GAME_MECHANICS_MODIFY_RECORDS();
        modRecords.GameRecords.Add(BuildMechanicsRecordProto(record));
        await ctx.SendAsync(modRecords, ct);

        await ctx.SaveAsync(ct);
    }

    private async Task GrantDungeonClearRewardsAsync(
        PlayerSessionContext ctx,
        DungeonTableEntry? dungeon,
        DungeonClearRecord record,
        int multiplier,
        bool withoutStaminaReward,
        uint staminaCost,
        CancellationToken ct)
    {
        var baseStaminaCost = dungeon?.CostStamina ?? 0u;
        long rewardAdvExpToAdd = 0;
        var hasBuiltInAdvExp = false;

        // First-pass reward granted at most once per dungeon
        if (!record.OnceRewardGot)
        {
            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.FirstPassRewardId))
            {
                var firstItems = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, ctx, ctx.Assets, dungeon.FirstPassRewardId, multiplier: 1, sendToast: true, ct: ct);
                AccumulateAdventureExpInfo(firstItems, ref rewardAdvExpToAdd, ref hasBuiltInAdvExp);
            }

            record.OnceRewardGot = true;
        }

        // Standard repeatable reward (multiplied) unless skipped via WithoutStaminaReward on stamina-gated dungeons
        if (!withoutStaminaReward || baseStaminaCost == 0)
        {
            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.RewardId))
            {
                var mainItems = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, ctx, ctx.Assets, dungeon.RewardId, multiplier: multiplier, sendToast: true, ct: ct);
                AccumulateAdventureExpInfo(mainItems, ref rewardAdvExpToAdd, ref hasBuiltInAdvExp);
            }

            if (dungeon is not null && !string.IsNullOrWhiteSpace(dungeon.ExtraRewardId))
            {
                var extraItems = await _inventory.GrantRewardByIdAsync(
                    ctx.Player, ctx, ctx.Assets, dungeon.ExtraRewardId, multiplier: multiplier, sendToast: false, ct: ct);
                AccumulateAdventureExpInfo(extraItems, ref rewardAdvExpToAdd, ref hasBuiltInAdvExp);
            }
        }

        // Grant Adventure EXP (extracted RewardTable uses "item_adventureexp"; fallback if no exp item in table)
        if (rewardAdvExpToAdd > 0)
        {
            await _inventory.AddAdventureExpAsync(ctx.Player, ctx, ctx.Assets, rewardAdvExpToAdd, ct);
        }
        else if (!hasBuiltInAdvExp)
        {
            var fallbackExp = staminaCost > 0 ? staminaCost * 6L : 100L * multiplier;
            await _inventory.AddAdventureExpAsync(ctx.Player, ctx, ctx.Assets, fallbackExp, ct);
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

            _activeDungeons.Set(ctx.Uid, session.CloneForRestart(ctx.SessionGeneration, freshEnemies));
        }

        ctx.Level.ClearKilledEnemies();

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

        if (allDungeonTargetsDead && activeDungeon is not null && !activeDungeon.IsCompleted)
        {
            await CompleteDungeonSessionAsync(ctx, activeDungeon.GameId, isPass: true, autoGrantRewards: true, ct);
        }
        else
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

        if (_activeDungeons.TryGetForSession(ctx, out var activeDungeon) &&
            activeDungeon is not null &&
            activeDungeon.ContainsSpawnedEnemy(entityId))
        {
            return !activeDungeon.IsSpawnedEnemyKilled(entityId);
        }

        if (ctx.Assets.WorldEntities.TryGetValue(entityId, out var worldEntity))
        {
            return worldEntity.EntityType == EndfieldConstants.WorldEntityEnemy &&
                   !string.IsNullOrEmpty(worldEntity.DetailId);
        }

        // Dynamic wave enemies not present in static WorldEntityRegistry are only allowed inside active dungeons;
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
            if (wasDungeonEnemy && allTargetsDead && !activeDungeon.IsCompleted)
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

    private static SCD_GAME_MECHANICS_RECORD BuildMechanicsRecordProto(DungeonClearRecord rec) => new()
    {
        GameId = rec.DungeonId,
        LastEnterGameTs = rec.LastEnterTs,
        BestPassTime = rec.BestPassTime,
        IsPass = rec.IsPass,
        IsChallenged = rec.ClearCount > 0,
        IsActive = true,
        OnceRewardGot = rec.OnceRewardGot
    };

    private static void AccumulateAdventureExpInfo(
        List<(string Id, long Count)> granted,
        ref long advExpToAdd,
        ref bool hasBuiltInAdvExp)
    {
        foreach (var (id, count) in granted)
        {
            if (string.Equals(id, "item_adventureexp", StringComparison.Ordinal))
                advExpToAdd += count;
            else if (string.Equals(id, "item_adventure_exp", StringComparison.Ordinal) ||
                     string.Equals(id, "item_player_exp", StringComparison.Ordinal))
                hasBuiltInAdvExp = true;
        }
    }
}
