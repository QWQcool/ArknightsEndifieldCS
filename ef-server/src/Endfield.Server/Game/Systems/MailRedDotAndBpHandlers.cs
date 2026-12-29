using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Block 3B: Mail (8), Red Dot (6), and Battle Pass (4) handlers (18 handlers total).
/// </summary>
public sealed class MailRedDotAndBpHandlers
{
    public const int MaxBpLevel = 60;
    public const int BpExpPerLevel = 1000;
    public const int BpTaskExpReward = 500;
    public const long BpOriginiumTrackCost = 29;
    public const long BpLevelGoldReward = 5000;
    public const long BpLevelDiamondReward = 50;

    private const string FreeTrackId = "bp_track_free";
    private const string OriginiumTrackId = "bp_track_originium";

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ILogger<MailRedDotAndBpHandlers> _logger;

    public MailRedDotAndBpHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        ILogger<MailRedDotAndBpHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Sync & Admin Helpers (consumed by LoginSyncService & AdminEndpoints)
    // -------------------------------------------------------------------------

    public const int MaxStoredMails = 500;

    public static SC_SYNC_ALL_MAIL BuildMailSyncMessage(PlayerSaveData player)
    {
        var msg = new SC_SYNC_ALL_MAIL
        {
            NewMailTag = player.Mail.Mails.Any(m => !m.RedDotRead)
        };

        foreach (var mail in player.Mail.Mails)
            msg.MailIdList.Add(mail.MailId);

        if (msg.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
        {
            msg.MailIdList.Clear();
            foreach (var mail in player.Mail.Mails.OrderByDescending(m => m.SendTime).ThenByDescending(m => m.MailId))
            {
                msg.MailIdList.Add(mail.MailId);
                if (msg.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
                {
                    msg.MailIdList.RemoveAt(msg.MailIdList.Count - 1);
                    break;
                }
            }
        }

        return msg;
    }

    public static SC_BP_SYNC_ALL BuildBpSyncMessage(PlayerSaveData player, AssetManager? assets = null)
    {
        var bp = player.BattlePass;
        var defaultSeason = assets?.Extracted.GetLatestBpSeasonId() ?? "bp_08";
        var seasonId = !string.IsNullOrWhiteSpace(bp.SeasonId) && !string.Equals(bp.SeasonId, "bp_season_1", StringComparison.Ordinal)
            ? bp.SeasonId
            : defaultSeason;
        return new SC_BP_SYNC_ALL
        {
            SeasonData = new SCD_BP_SEASON_DATA
            {
                SeasonId = seasonId,
                AbscentCnt = bp.AbscentCount,
                OpenTime = 0,
                CloseTime = 4102444800L,
                CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false },
                CanBuyLevelTms = 0
            },
            LevelData = BuildBpLevelData(bp),
            BpTrackMgr = BuildBpTrackMgr(bp),
            BpTaskMgr = BuildBpTaskMgr(bp, assets)
        };
    }

    public static async Task<MailRecord> SendMailAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string title,
        string content,
        string senderName,
        IReadOnlyList<(string ItemId, long Count)>? attachments,
        int durationSec = 2592000,
        CancellationToken ct = default)
    {
        var mailData = player.Mail;
        var id = mailData.NextMailId;
        if (id == 0)
            id = 1;
        while (mailData.Mails.Any(m => m.MailId == id))
            id++;
        mailData.NextMailId = id + 1;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var record = new MailRecord
        {
            MailId = id,
            MailType = 0,
            MailSubType = 0,
            Title = title ?? "",
            Content = content ?? "",
            SenderName = senderName ?? "Endfield CS",
            SendTime = nowSec,
            ExpireTime = nowSec + Math.Max(60L, durationSec),
            IsRead = false,
            IsAttachmentGot = false,
            IsStar = false,
            RedDotRead = false
        };

        if (attachments is not null)
        {
            foreach (var (itemId, count) in attachments)
            {
                if (!string.IsNullOrWhiteSpace(itemId) && count > 0)
                    record.Attachments.Add(new MailAttachmentRecord { ItemId = itemId, Count = count });
            }
        }

        mailData.Mails.Add(record);
        if (mailData.Mails.Count > MaxStoredMails)
        {
            // Keep starred and newest mails within bounded mailbox capacity.
            var excess = mailData.Mails.Count - MaxStoredMails;
            var toRemove = mailData.Mails
                .Where(m => m.MailId != record.MailId && !m.IsStar)
                .OrderBy(m => m.SendTime)
                .ThenBy(m => m.MailId)
                .Take(excess)
                .Select(m => m.MailId)
                .ToHashSet();
            if (toRemove.Count > 0)
                mailData.Mails.RemoveAll(m => toRemove.Contains(m.MailId));
        }

        if (liveCtx is not null)
        {
            var notify = new SC_NEW_MAIL_NOTIFY();
            notify.MailIdList.Add(id);
            await liveCtx.SendAsync(notify, ct);
        }

        return record;
    }

    // -------------------------------------------------------------------------
    // Mail (8)
    // -------------------------------------------------------------------------

    public async Task OnGetMailAsync(
        PlayerSessionContext ctx,
        CS_GET_MAIL req,
        CancellationToken ct)
    {
        var resp = new SC_GET_MAIL();
        var mails = ctx.Player.Mail.Mails;
        IEnumerable<MailRecord> selected;

        if (req.MailIdList.Count == 0)
        {
            selected = mails.OrderByDescending(m => m.SendTime).ThenByDescending(m => m.MailId);
        }
        else
        {
            var requested = req.MailIdList.ToHashSet();
            selected = mails.Where(m => requested.Contains(m.MailId));
        }

        foreach (var mail in selected)
        {
            var proto = ToMailProto(mail);
            resp.MailList.Add(proto);
            if (resp.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
            {
                resp.MailList.RemoveAt(resp.MailList.Count - 1);
                if (resp.MailList.Count == 0)
                {
                    // Single oversized mail: truncate body content so the frame still encodes safely.
                    proto.MailContent.Content = proto.MailContent.Content.Length > 1024
                        ? proto.MailContent.Content[..1024]
                        : "";
                    if (proto.CalculateSize() <= LoginSyncService.MaxSafeFrameBodyBytes)
                        resp.MailList.Add(proto);
                }
                break;
            }
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnReadMailAsync(
        PlayerSessionContext ctx,
        CS_READ_MAIL req,
        CancellationToken ct)
    {
        var mail = ctx.Player.Mail.Mails.FirstOrDefault(m => m.MailId == req.MailId);
        if (mail is not null)
        {
            mail.IsRead = true;
            mail.RedDotRead = true;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_READ_MAIL { MailId = req.MailId }, ct);
    }

    public async Task OnDeleteMailAsync(
        PlayerSessionContext ctx,
        CS_DELETE_MAIL req,
        CancellationToken ct)
    {
        var notify = new SC_DEL_MAIL_NOTIFY();
        var mail = ctx.Player.Mail.Mails.FirstOrDefault(m => m.MailId == req.MailId);
        if (mail is not null && !mail.IsStar)
        {
            ctx.Player.Mail.Mails.Remove(mail);
            notify.MailIdList.Add(mail.MailId);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(notify, ct);
    }

    public async Task OnDeleteAllMailAsync(
        PlayerSessionContext ctx,
        CS_DELETE_ALL_MAIL req,
        CancellationToken ct)
    {
        var notify = new SC_DEL_MAIL_NOTIFY();
        var mails = ctx.Player.Mail.Mails;

        for (var i = mails.Count - 1; i >= 0; i--)
        {
            var mail = mails[i];
            var hasUnclaimed = !mail.IsAttachmentGot && mail.Attachments.Count > 0;
            if (!mail.IsStar && mail.IsRead && !hasUnclaimed)
            {
                notify.MailIdList.Add(mail.MailId);
                mails.RemoveAt(i);
            }
        }

        await ctx.SendAsync(notify, ct);
        if (notify.MailIdList.Count > 0)
            await ctx.SaveAsync(ct);
    }

    public async Task OnGetMailAttachmentAsync(
        PlayerSessionContext ctx,
        CS_GET_MAIL_ATTACHMENT req,
        CancellationToken ct)
    {
        var resp = new SC_GET_MAIL_ATTACHMENT();
        var mail = ctx.Player.Mail.Mails.FirstOrDefault(m => m.MailId == req.MailId);

        if (mail is not null && !mail.IsAttachmentGot && mail.Attachments.Count > 0)
        {
            // Commit state + inventory atomically and save BEFORE awaiting any outgoing notification packets.
            mail.IsAttachmentGot = true;
            mail.IsRead = true;
            mail.RedDotRead = true;
            resp.SuccessMailIdList.Add(mail.MailId);

            foreach (var att in mail.Attachments)
            {
                if (!string.IsNullOrWhiteSpace(att.ItemId) && att.Count > 0)
                {
                    await _inventory.GrantItemOrCurrencyAsync(
                        ctx.Player, liveCtx: null, ctx.Assets, att.ItemId, att.Count, ct);
                }
            }

            await ctx.SaveAsync(ct);
            await LoginSyncService.SyncWalletAsync(ctx, ct);
        }
        else
        {
            resp.FailedMailIdList.Add(req.MailId);
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnGetAllMailAttachmentAsync(
        PlayerSessionContext ctx,
        CS_GET_ALL_MAIL_ATTACHMENT req,
        CancellationToken ct)
    {
        var resp = new SC_GET_MAIL_ATTACHMENT();
        foreach (var mail in ctx.Player.Mail.Mails)
        {
            if (mail.IsAttachmentGot || mail.Attachments.Count == 0)
                continue;

            mail.IsAttachmentGot = true;
            mail.IsRead = true;
            mail.RedDotRead = true;
            resp.SuccessMailIdList.Add(mail.MailId);

            foreach (var att in mail.Attachments)
            {
                if (!string.IsNullOrWhiteSpace(att.ItemId) && att.Count > 0)
                {
                    await _inventory.GrantItemOrCurrencyAsync(
                        ctx.Player, liveCtx: null, ctx.Assets, att.ItemId, att.Count, ct);
                }
            }
        }

        if (resp.SuccessMailIdList.Count > 0)
        {
            await ctx.SaveAsync(ct);
            await LoginSyncService.SyncWalletAsync(ctx, ct);
        }
        await ctx.SendAsync(resp, ct);
    }

    public async Task OnMarkStarMailAsync(
        PlayerSessionContext ctx,
        CS_MARK_STAR_MAIL req,
        CancellationToken ct)
    {
        var mail = ctx.Player.Mail.Mails.FirstOrDefault(m => m.MailId == req.MailId);
        var isStar = req.IsStar;
        if (mail is not null)
        {
            mail.IsStar = req.IsStar;
            isStar = mail.IsStar;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_MARK_STAR_MAIL
        {
            MailId = req.MailId,
            IsStar = isStar
        }, ct);
    }

    public async Task OnRedDotReadMailAsync(
        PlayerSessionContext ctx,
        CS_RED_DOT_READ_MAIL req,
        CancellationToken ct)
    {
        var mail = ctx.Player.Mail.Mails.FirstOrDefault(m => m.MailId == req.MailId);
        if (mail is not null)
        {
            mail.RedDotRead = true;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_RED_DOT_READ_MAIL { MailId = req.MailId }, ct);
    }

    // -------------------------------------------------------------------------
    // Red Dot (6)
    // -------------------------------------------------------------------------

    public async Task OnRemoveItemNewTagsAsync(
        PlayerSessionContext ctx,
        CS_REMOVE_ITEM_NEW_TAGS req,
        CancellationToken ct)
    {
        var dirty = MergeUnique(ctx.Player.RedDot.RemovedNewItemIds, req.ItemIds);

        foreach (var instGroup in req.InstData)
        {
            if (instGroup.InstIds.Count == 0)
                continue;

            var instSet = instGroup.InstIds.ToHashSet();
            switch (instGroup.DepotType)
            {
                case 2: // Gems
                    foreach (var gem in ctx.Player.ItemBag.Gems)
                    {
                        if (instSet.Contains(gem.InstId) && gem.IsNew)
                        {
                            gem.IsNew = false;
                            dirty = true;
                        }
                    }
                    break;
                case 3: // Equips
                    foreach (var equip in ctx.Player.ItemBag.Equips)
                    {
                        if (instSet.Contains(equip.InstId) && equip.IsNew)
                        {
                            equip.IsNew = false;
                            dirty = true;
                        }
                    }
                    break;
                case 1: // Weapons (WeaponRecord has no IsNew field)
                default:
                    break;
            }
        }

        await ctx.SendAsync(new SC_REMOVE_ITEM_NEW_TAGS(), ct);
        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnRedDotReadFormulaAsync(
        PlayerSessionContext ctx,
        CS_RED_DOT_READ_FORMULA req,
        CancellationToken ct)
    {
        if (MergeUnique(ctx.Player.RedDot.ReadFormulas, req.FormulaIds))
            await ctx.SaveAsync(ct);
    }

    public async Task OnRedDotReadCharDocAsync(
        PlayerSessionContext ctx,
        CS_RED_DOT_READ_CHAR_DOC req,
        CancellationToken ct)
    {
        if (MergeUnique(ctx.Player.RedDot.ReadCharDocs, req.Ids))
            await ctx.SaveAsync(ct);
    }

    public async Task OnRedDotReadCharVoiceAsync(
        PlayerSessionContext ctx,
        CS_RED_DOT_READ_CHAR_VOICE req,
        CancellationToken ct)
    {
        if (MergeUnique(ctx.Player.RedDot.ReadCharVoices, req.Ids))
            await ctx.SaveAsync(ct);
    }

    public async Task OnRedDotReadEquipFormulaAsync(
        PlayerSessionContext ctx,
        CS_RED_DOT_READ_EQUIP_FORMULA req,
        CancellationToken ct)
    {
        var dirty = false;
        if (req.Id != 0 && !ctx.Player.RedDot.ReadEquipFormulas.Contains(req.Id))
        {
            ctx.Player.RedDot.ReadEquipFormulas.Add(req.Id);
            dirty = true;
        }

        if (MergeUnique(ctx.Player.RedDot.ReadEquipFormulas, req.Ids))
            dirty = true;

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnRedDotReadWeekRaidMissionAsync(
        PlayerSessionContext ctx,
        CS_RED_DOT_READ_WEEK_RAID_MISSION req,
        CancellationToken ct)
    {
        if (MergeUnique(ctx.Player.RedDot.ReadWeekRaidMissions, req.MissionIds))
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Battle Pass (4)
    // -------------------------------------------------------------------------

    public async Task OnBpTakeTrackRewardAsync(
        PlayerSessionContext ctx,
        CS_BP_TAKE_TRACK_REWARD req,
        CancellationToken ct)
    {
        var bp = ctx.Player.BattlePass;
        EnsureDefaultTracks(bp);

        var resp = new SC_BP_TAKE_TRACK_REWARD();
        var itemTotals = new Dictionary<string, long>(StringComparer.Ordinal);
        var dirty = false;

        foreach (var trackReq in req.TakeTrackReward)
        {
            var trackId = trackReq.BpTrackId ?? "";
            var failed = new CSD_BP_TRACK_REWARD { BpTrackId = trackId };

            if (!bp.Tracks.TryGetValue(trackId, out var track))
            {
                failed.Level.AddRange(trackReq.Level);
                resp.FailedReward.Add(failed);
                continue;
            }

            var isUnlocked = string.Equals(trackId, FreeTrackId, StringComparison.Ordinal) ||
                             track.ActiveType != (int)BP_TRACK_ACTIVE_TYPE.BtatFree ||
                             (string.Equals(trackId, OriginiumTrackId, StringComparison.Ordinal) &&
                              bp.OriginiumTrackUnlocked);

            foreach (var lv in trackReq.Level)
            {
                if (!isUnlocked || lv < 1 || lv > bp.CurLevel || track.ClaimedLevels.Contains(lv))
                {
                    failed.Level.Add(lv);
                    continue;
                }

                track.ClaimedLevels.Add(lv);
                itemTotals["item_gold"] = itemTotals.GetValueOrDefault("item_gold") + BpLevelGoldReward;
                itemTotals["item_diamond"] = itemTotals.GetValueOrDefault("item_diamond") + BpLevelDiamondReward;
                dirty = true;
            }

            if (failed.Level.Count > 0)
                resp.FailedReward.Add(failed);
        }

        foreach (var (itemId, total) in itemTotals)
        {
            await _inventory.AddMoneyAsync(ctx.Player, ctx, itemId, total, ct);
            resp.Items.Add(new ITEM_BUNDLE
            {
                Id = itemId,
                Count = (int)Math.Min(total, int.MaxValue)
            });
        }

        await ctx.SendAsync(new SC_BP_TRACK_MGR_MODIFY
        {
            BpTrackMgr = BuildBpTrackMgr(bp)
        }, ct);
        await ctx.SendAsync(resp, ct);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnBpTakeTaskRewardAsync(
        PlayerSessionContext ctx,
        CS_BP_TAKE_TASK_REWARD req,
        CancellationToken ct)
    {
        var bp = ctx.Player.BattlePass;
        var stateMod = new SC_BP_TASK_STATE_MODIFY();
        var expGained = 0;
        var dirty = false;

        foreach (var taskId in req.TaskIds)
        {
            if (string.IsNullOrEmpty(taskId))
                continue;

            var curState = bp.TaskStates.GetValueOrDefault(taskId, (int)BP_TASK_STATE.NotAccept);
            if (curState == (int)BP_TASK_STATE.HasCompleted)
            {
                bp.TaskStates[taskId] = (int)BP_TASK_STATE.TakeReward;
                stateMod.TaskState[taskId] = BP_TASK_STATE.TakeReward;
                var rewardExp = ctx.Assets.Extracted.BattlePassTasks.TryGetValue(taskId, out var taskCfg) && taskCfg.AddExp > 0
                    ? taskCfg.AddExp
                    : BpTaskExpReward;
                expGained += rewardExp;
                dirty = true;
            }
            else
            {
                stateMod.TaskState[taskId] = ToBpTaskState(curState);
            }
        }

        if (expGained > 0)
            AddBpExp(bp, expGained);

        await ctx.SendAsync(stateMod, ct);
        await ctx.SendAsync(new SC_BP_LEVEL_MODIFY
        {
            LevelData = BuildBpLevelData(bp)
        }, ct);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnBpBuyLevelAsync(
        PlayerSessionContext ctx,
        CS_BP_BUY_LEVEL req,
        CancellationToken ct)
    {
        var bp = ctx.Player.BattlePass;
        var curLevel = Math.Clamp(bp.CurLevel, 1, MaxBpLevel);
        var targetLevel = Math.Clamp(req.TargetLevel, 1, MaxBpLevel);
        var dirty = false;

        if (targetLevel > curLevel)
        {
            var cost = (long)(targetLevel - curLevel);
            if (!_trainers.GetOrDefault(ctx.Uid).NoItemConsume &&
                !await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, "item_originium_recharge", cost, ct))
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient item_originium_recharge ({Cost}) to buy BP levels {Cur}->{Target}.",
                    ctx.Uid, cost, curLevel, targetLevel);
                await ctx.SendAsync(new SC_BP_LEVEL_MODIFY { LevelData = BuildBpLevelData(bp) }, ct);
                await ctx.SendAsync(new SC_BP_BUY_LEVEL { TargetLevel = curLevel }, ct);
                return;
            }

            bp.CurLevel = targetLevel;
            dirty = true;
        }

        await ctx.SendAsync(new SC_BP_LEVEL_MODIFY { LevelData = BuildBpLevelData(bp) }, ct);
        await ctx.SendAsync(new SC_BP_BUY_LEVEL { TargetLevel = Math.Clamp(bp.CurLevel, 1, MaxBpLevel) }, ct);

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    public async Task OnBpBuyOriginiumTrackAsync(
        PlayerSessionContext ctx,
        CS_BP_BUY_ORIGINIUM_TRACK req,
        CancellationToken ct)
    {
        var bp = ctx.Player.BattlePass;
        EnsureDefaultTracks(bp);

        if (!bp.OriginiumTrackUnlocked)
        {
            if (!_trainers.GetOrDefault(ctx.Uid).NoItemConsume &&
                !await _inventory.TryConsumeMoneyAsync(
                    ctx.Player, ctx, "item_originium_recharge", BpOriginiumTrackCost, ct))
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient item_originium_recharge ({Cost}) to unlock BP originium track.",
                    ctx.Uid, BpOriginiumTrackCost);
                await ctx.SendAsync(new SC_BP_TRACK_MGR_MODIFY { BpTrackMgr = BuildBpTrackMgr(bp) }, ct);
                return;
            }

            bp.OriginiumTrackUnlocked = true;
            bp.Tracks[OriginiumTrackId].ActiveType = (int)BP_TRACK_ACTIVE_TYPE.BtatPay;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(new SC_BP_TRACK_MGR_MODIFY
        {
            BpTrackMgr = BuildBpTrackMgr(bp)
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static CS_MAIL_DEF ToMailProto(MailRecord mail)
    {
        var proto = new CS_MAIL_DEF
        {
            MailType = mail.MailType,
            MailId = mail.MailId,
            ExpireTime = mail.ExpireTime,
            IsRead = mail.IsRead,
            IsAttachmentGot = mail.IsAttachmentGot,
            SendTime = mail.SendTime,
            MailContent = new MAIL_CONTENT
            {
                TemplateId = mail.TemplateId ?? "",
                Title = mail.Title ?? "",
                Content = mail.Content ?? "",
                SenderName = mail.SenderName ?? "",
                SenderIcon = mail.SenderIcon ?? ""
            },
            IsStar = mail.IsStar,
            MailSubType = mail.MailSubType,
            RedDotRead = mail.RedDotRead
        };

        foreach (var att in mail.Attachments)
        {
            proto.ItemList.Add(new REWARD_ITEM
            {
                Id = att.ItemId ?? "",
                Count = att.Count
            });
        }

        return proto;
    }

    private static bool MergeUnique(List<uint> target, IEnumerable<uint> incoming)
    {
        var existing = target.ToHashSet();
        var added = false;
        foreach (var id in incoming)
        {
            if (existing.Add(id))
            {
                target.Add(id);
                added = true;
            }
        }
        return added;
    }

    private static void EnsureDefaultTracks(PlayerBattlePassData bp)
    {
        if (!bp.Tracks.ContainsKey(FreeTrackId))
        {
            bp.Tracks[FreeTrackId] = new BattlePassTrackRecord
            {
                TrackId = FreeTrackId,
                ActiveType = (int)BP_TRACK_ACTIVE_TYPE.BtatFree
            };
        }

        if (!bp.Tracks.ContainsKey(OriginiumTrackId))
        {
            bp.Tracks[OriginiumTrackId] = new BattlePassTrackRecord
            {
                TrackId = OriginiumTrackId,
                ActiveType = bp.OriginiumTrackUnlocked
                    ? (int)BP_TRACK_ACTIVE_TYPE.BtatPay
                    : (int)BP_TRACK_ACTIVE_TYPE.BtatFree
            };
        }
    }

    private static void AddBpExp(PlayerBattlePassData bp, int expDelta)
    {
        bp.CurLevel = Math.Clamp(bp.CurLevel, 1, MaxBpLevel);
        bp.CurExp = Math.Max(0, bp.CurExp) + expDelta;

        while (bp.CurLevel < MaxBpLevel && bp.CurExp >= BpExpPerLevel)
        {
            bp.CurExp -= BpExpPerLevel;
            bp.CurLevel++;
        }

        if (bp.CurLevel >= MaxBpLevel)
            bp.CurExp = 0;
    }

    private static SCD_BP_LEVEL_DATA BuildBpLevelData(PlayerBattlePassData bp) => new()
    {
        CurLevel = Math.Clamp(bp.CurLevel, 1, MaxBpLevel),
        CurExp = Math.Max(0, bp.CurExp)
    };

    private static SCD_BP_TRACK_MGR BuildBpTrackMgr(PlayerBattlePassData bp)
    {
        var mgr = new SCD_BP_TRACK_MGR();

        if (bp.Tracks.Count == 0)
        {
            mgr.TrackData.Add(BuildTrackRewardProto(new BattlePassTrackRecord
            {
                TrackId = FreeTrackId,
                ActiveType = (int)BP_TRACK_ACTIVE_TYPE.BtatFree
            }, bp.OriginiumTrackUnlocked));
            mgr.TrackData.Add(BuildTrackRewardProto(new BattlePassTrackRecord
            {
                TrackId = OriginiumTrackId,
                ActiveType = bp.OriginiumTrackUnlocked
                    ? (int)BP_TRACK_ACTIVE_TYPE.BtatPay
                    : (int)BP_TRACK_ACTIVE_TYPE.BtatFree
            }, bp.OriginiumTrackUnlocked));
            return mgr;
        }

        foreach (var track in bp.Tracks.Values)
            mgr.TrackData.Add(BuildTrackRewardProto(track, bp.OriginiumTrackUnlocked));

        return mgr;
    }

    private static SCD_BP_TRACK_REWARD_DATA BuildTrackRewardProto(
        BattlePassTrackRecord track,
        bool originiumUnlocked)
    {
        var activeTypeRaw = track.ActiveType;
        if (string.Equals(track.TrackId, OriginiumTrackId, StringComparison.Ordinal) && originiumUnlocked)
            activeTypeRaw = (int)BP_TRACK_ACTIVE_TYPE.BtatPay;

        var activeType = Enum.IsDefined(typeof(BP_TRACK_ACTIVE_TYPE), activeTypeRaw)
            ? (BP_TRACK_ACTIVE_TYPE)activeTypeRaw
            : BP_TRACK_ACTIVE_TYPE.BtatFree;

        var maxLv = track.ClaimedLevels.Count > 0 ? track.ClaimedLevels.Max() : 1;
        var wordCount = Math.Max(1, (Math.Max(1, maxLv) - 1) / 64 + 1);
        var words = new ulong[wordCount];
        foreach (var lv in track.ClaimedLevels)
        {
            if (lv < 1)
                continue;
            var wordIdx = (lv - 1) / 64;
            var bitIdx = (lv - 1) % 64;
            if (wordIdx < words.Length)
                words[wordIdx] |= 1UL << bitIdx;
        }

        var data = new SCD_BP_TRACK_REWARD_DATA
        {
            BpTrackId = track.TrackId ?? "",
            RecurringTimes = track.RecurringTimes,
            ActiveType = activeType
        };
        data.RewardState.AddRange(words);
        return data;
    }

    private static SCD_BP_TASK_MGR BuildBpTaskMgr(PlayerBattlePassData bp, AssetManager? assets)
    {
        var mgr = new SCD_BP_TASK_MGR();
        if (bp.TaskStates.Count == 0)
            return mgr;

        var hasTables = assets is not null && assets.Extracted.BattlePassTasks.Count > 0;
        if (!hasTables)
        {
            var fallbackGroup = new SCD_BP_TASK_GROUP
            {
                TaskGroupId = "bp_group_default",
                CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false }
            };
            foreach (var (taskId, state) in bp.TaskStates)
            {
                fallbackGroup.Tasks.Add(new SCD_BP_TASK
                {
                    TaskId = taskId,
                    TaskState = ToBpTaskState(state),
                    CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false }
                });
            }
            var fallbackLabel = new SCD_BP_TASK_LABEL
            {
                TaskLabelId = "bp_label_default",
                CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false }
            };
            fallbackLabel.Groups.Add(fallbackGroup);
            mgr.Labels.Add(fallbackLabel);
            return mgr;
        }

        var labelsById = new Dictionary<string, (SCD_BP_TASK_LABEL Label, Dictionary<string, SCD_BP_TASK_GROUP> Groups)>(StringComparer.Ordinal);
        foreach (var (taskId, state) in bp.TaskStates.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!assets!.Extracted.BattlePassTasks.TryGetValue(taskId, out var taskCfg))
                continue;

            var groupId = !string.IsNullOrWhiteSpace(taskCfg.GroupId) ? taskCfg.GroupId : "bp_group_default";
            var labelId = assets.Extracted.BattlePassTaskGroups.TryGetValue(groupId, out var grpCfg) &&
                          !string.IsNullOrWhiteSpace(grpCfg.LabelId)
                ? grpCfg.LabelId
                : "bp_label_default";

            if (!labelsById.TryGetValue(labelId, out var labelEntry))
            {
                var label = new SCD_BP_TASK_LABEL
                {
                    TaskLabelId = labelId,
                    CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false }
                };
                labelEntry = (label, new Dictionary<string, SCD_BP_TASK_GROUP>(StringComparer.Ordinal));
                labelsById[labelId] = labelEntry;
                mgr.Labels.Add(label);
            }

            if (!labelEntry.Groups.TryGetValue(groupId, out var group))
            {
                group = new SCD_BP_TASK_GROUP
                {
                    TaskGroupId = groupId,
                    CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false }
                };
                labelEntry.Groups[groupId] = group;
                labelEntry.Label.Groups.Add(group);
            }

            group.Tasks.Add(new SCD_BP_TASK
            {
                TaskId = taskId,
                TaskState = ToBpTaskState(state),
                CloseStatus = new SCD_BP_CLOSE_STATUS { IsClose = false }
            });
        }

        return mgr;
    }

    private static BP_TASK_STATE ToBpTaskState(int raw) =>
        Enum.IsDefined(typeof(BP_TASK_STATE), raw)
            ? (BP_TASK_STATE)raw
            : BP_TASK_STATE.NotAccept;
}
