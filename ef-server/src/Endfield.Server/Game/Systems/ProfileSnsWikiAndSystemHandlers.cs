using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Wave 2B: Self-Profile / Card (9), SNS (4), Wiki (2), NPC Meta (2), and System / QoL (12) — 29 handlers total.
/// </summary>
public sealed class ProfileSnsWikiAndSystemHandlers
{
    private const int BitsetWiki = 2;
    private const int BitsetUnreadWiki = 3;
    private const int BitsetPhotoRewardReceived = 101;
    private const string PhotoRewardIdCategory = "photo_reward_id";

    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly ILogger<ProfileSnsWikiAndSystemHandlers> _logger;

    public ProfileSnsWikiAndSystemHandlers(
        IPlayerStore store,
        SessionRegistry sessions,
        ILogger<ProfileSnsWikiAndSystemHandlers> logger)
    {
        _store = store;
        _sessions = sessions;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Builders (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SC_FRIEND_PERSONAL_DATA_SYNC BuildFriendPersonalDataSync(PlayerSaveData player)
    {
        var extras = player.ProfileExtras;
        var data = new FRIEND_PERSONAL_DATA
        {
            UserAvatarId = unchecked((int)extras.UserAvatarId),
            UserAvatarFrameId = unchecked((int)extras.UserAvatarFrameId),
            BusinessCardTopicId = unchecked((int)extras.BusinessCardTopicId),
            Signature = extras.Signature ?? "",
            BusinessCardExpandFlag = extras.BusinessCardExpandFlag,
            HideSeasonTowerRecordFlag = extras.HideSeasonTowerRecordFlag,
            PsnOnly = player.Social?.PsnOnly ?? false,
            DailySubmitRequestCnt = player.Social?.DailySubmitRequestCnt ?? 0
        };
        data.CharList.AddRange(extras.DisplayCharObjIds);

        return new SC_FRIEND_PERSONAL_DATA_SYNC { Data = data };
    }

    public static SC_SYNC_ALL_WIKI BuildWikiSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_ALL_WIKI();
        var seen = new HashSet<uint>();

        foreach (var rawId in player.ProfileExtras.LatestUnlockWikis)
        {
            if (uint.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wikiId) &&
                seen.Add(wikiId))
            {
                msg.LatestUnlock.Add(wikiId);
            }
        }

        return msg;
    }

    private static string MakeStatKey(int type, int param) =>
        $"{type.ToString(CultureInfo.InvariantCulture)}:{param.ToString(CultureInfo.InvariantCulture)}";

    private static bool TryParseStatKey(string key, out int type, out int param)
    {
        type = 0;
        param = 0;
        var sep = key.IndexOf(':');
        if (sep <= 0 || sep >= key.Length - 1)
            return false;
        return int.TryParse(key.AsSpan(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out type) &&
               int.TryParse(key.AsSpan(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out param);
    }

    public static SC_SYNC_ALL_STAT BuildStatSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_ALL_STAT();
        var merged = new Dictionary<(int Type, int Param), uint>();

        foreach (var (type, value) in player.ProfileExtras.Stats)
            merged[(type, 0)] = value;

        if (player.ProfileExtras.StatEntries is { Count: > 0 } entries)
        {
            foreach (var (key, value) in entries)
            {
                if (TryParseStatKey(key, out var t, out var p))
                    merged[(t, p)] = value;
            }
        }

        foreach (var ((type, param), value) in merged.OrderBy(kv => kv.Key.Type).ThenBy(kv => kv.Key.Param))
        {
            msg.StatsInfo.Add(new STAT_INFO
            {
                Type = type,
                Value = value,
                Param = param
            });
        }

        return msg;
    }

    public static SC_SYNC_ALL_MINI_GAME BuildMiniGameSync(PlayerSaveData player)
    {
        var msg = new SC_SYNC_ALL_MINI_GAME();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var miniGameId in player.ProfileExtras.CompletedMiniGames)
        {
            if (!string.IsNullOrWhiteSpace(miniGameId) && seen.Add(miniGameId))
            {
                msg.CompletedMiniGame.Add(new MINI_GAME_INFO
                {
                    MiniGameId = miniGameId,
                    CompletedCount = 1
                });
            }
        }

        return msg;
    }

    public static SC_MONTHLYCARD_SYNC BuildMonthlyCardSync(PlayerSaveData player)
    {
        var extras = player.ProfileExtras;
        var msg = new SC_MONTHLYCARD_SYNC
        {
            ValidEndTs = extras.MonthlyCardValidEndTs,
            LastRewardTs = extras.MonthlyCardLastRewardTs
        };

        foreach (var rec in extras.MonthlyCardRecords)
        {
            var confirmTs = int.TryParse(rec.RewardId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : rec.RewardTs;

            msg.LastRewardRecords.Add(new SCD_MONTHLYCARD_REWARD_RECORD
            {
                RewardTs = rec.RewardTs,
                ConfirmTs = confirmTs
            });
        }

        return msg;
    }

    // -------------------------------------------------------------------------
    // Self-Profile / Business Card (9)
    // -------------------------------------------------------------------------

    public async Task OnFriendUserAvatarModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_USER_AVATAR_MODIFY req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.UserAvatarId = req.UserAvatarId;

        await ctx.SendAsync(new SC_FRIEND_USER_AVATAR_MODIFY
        {
            UserAvatarId = req.UserAvatarId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendUserAvatarFrameModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_USER_AVATAR_FRAME_MODIFY req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.UserAvatarFrameId = req.UserAvatarFrameId;

        await ctx.SendAsync(new SC_FRIEND_USER_AVATAR_FRAME_MODIFY
        {
            UserAvatarFrameId = req.UserAvatarFrameId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendSignatureModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SIGNATURE_MODIFY req,
        CancellationToken ct)
    {
        var signature = req.Signature ?? "";
        ctx.Player.ProfileExtras.Signature = signature;

        await ctx.SendAsync(new SC_FRIEND_SIGNATURE_MODIFY
        {
            Signature = signature
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendDisplayCharModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_DISPLAY_CHAR_MODIFY req,
        CancellationToken ct)
    {
        var filtered = new List<ulong>(req.ObjIdList.Count);
        var seen = new HashSet<ulong>();

        foreach (var objId in req.ObjIdList)
        {
            if (objId != 0 && seen.Add(objId) && ctx.Player.CharBag.FindByObjId(objId) is not null)
                filtered.Add(objId);
        }

        ctx.Player.ProfileExtras.DisplayCharObjIds = filtered;

        var resp = new SC_FRIEND_DISPLAY_CHAR_MODIFY();
        resp.ObjIdList.AddRange(filtered);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendBusinessCardTopicModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_BUSINESS_CARD_TOPIC_MODIFY req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.BusinessCardTopicId = req.Id;

        await ctx.SendAsync(new SC_FRIEND_BUSINESS_CARD_TOPIC_MODIFY
        {
            Id = req.Id
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendBusinessCardExpandFlagModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_BUSINESS_CARD_EXPAND_FLAG_MODIFY req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.BusinessCardExpandFlag = req.Flag;

        await ctx.SendAsync(new SC_FRIEND_BUSINESS_CARD_EXPAND_FLAG_MODIFY
        {
            Flag = req.Flag
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendSetHideSeasonTowerRecordFlagModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SET_HIDE_SEASON_TOWER_RECORD_FLAG_MODIFY req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.HideSeasonTowerRecordFlag = req.Flag;

        await ctx.SendAsync(new SC_FRIEND_SET_HIDE_SEASON_TOWER_RECORD_FLAG_MODIFY
        {
            Flag = req.Flag
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async ValueTask OnFriendBusinessCardQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_BUSINESS_CARD_QUERY req,
        CancellationToken ct)
    {
        var roleId = req.RoleId != 0 ? req.RoleId : ctx.Player.Base.RoleId;
        var (target, isOnline) = await ResolveTargetPlayerAsync(ctx, roleId, ct);
        var roleInfo = BuildRoleInfo(target, ctx.Assets, isOnline);

        var resp = new SC_FRIEND_BUSINESS_CARD_QUERY
        {
            RoleId = roleId,
            Type = req.Type
        };

        if (req.Type == FRIEND_BUSINESS_CARD_TYPE.Friend)
        {
            var remarkName = ctx.Player.Social.Friends.TryGetValue(roleId, out var friendEntry)
                ? friendEntry.RemarkName ?? ""
                : "";
            resp.FriendData = new FRIEND_BUSINESS_CARD_DATA_FRIEND
            {
                BaseData = roleInfo,
                RemarkName = remarkName
            };
        }
        else
        {
            resp.StrangerData = new FRIEND_BUSINESS_CARD_DATA_STRANGER
            {
                BaseData = roleInfo
            };
        }

        await ctx.SendAsync(resp, ct);
    }

    public async ValueTask OnFriendSroleCharQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SROLE_CHAR_QUERY req,
        CancellationToken ct)
    {
        var roleId = req.RoleId != 0 ? req.RoleId : ctx.Player.Base.RoleId;
        var (target, _) = await ResolveTargetPlayerAsync(ctx, roleId, ct);
        var resp = new SC_FRIEND_SROLE_CHAR_QUERY
        {
            RoleId = roleId
        };

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var templateId in req.TemplateId)
        {
            if (string.IsNullOrWhiteSpace(templateId) || !seen.Add(templateId))
                continue;

            if (!ctx.Assets.CharStrToNum.TryGetValue(templateId, out var numId))
                continue;

            var ch = target.CharBag.FindByTemplateId(numId);
            if (ch is null)
                continue;

            var sroleChar = BuildSroleDataChar(ch, target.ItemBag, ctx.Assets);
            if (sroleChar is not null)
                resp.CharData.Add(sroleChar);
        }

        await ctx.SendAsync(resp, ct);
    }

    // -------------------------------------------------------------------------
    // SNS (4)
    // -------------------------------------------------------------------------

    public ValueTask OnSnsGetListAsync(
        PlayerSessionContext ctx,
        CS_SNS_GET_LIST req,
        CancellationToken ct)
    {
        var resp = new SC_SNS_GET_CHAT_LIST();

        if (req.SnsType == SNS_GET_TYPE.All || req.SnsType == SNS_GET_TYPE.Chat)
        {
            foreach (var chat in ctx.Player.ProfileExtras.SnsChats.Values.OrderBy(c => c.ChatId, StringComparer.Ordinal))
            {
                resp.ChatList.Add(BuildSnsChatInfo(chat));
                foreach (var dialog in chat.Dialogs.Values.OrderBy(d => d.DialogId, StringComparer.Ordinal))
                    resp.DialogList.Add(BuildSnsDialogInfo(dialog));
            }
        }

        return ctx.SendAsync(resp, ct);
    }

    public async Task OnSnsChatDialogJumpAsync(
        PlayerSessionContext ctx,
        CS_SNS_CHAT_DIALOG_JUMP req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.DialogId))
            return;

        var (chat, dialog) = FindOrCreateSnsDialog(ctx.Player.ProfileExtras, req.DialogId);
        var targetContentId = req.NextContentId != 0 ? req.NextContentId : req.CurContentId;

        dialog.CurContentId = targetContentId.ToString(CultureInfo.InvariantCulture);
        dialog.Timestamp = PlayerSessionContext.ServerTimeSec();

        if (req.IsSetOption && !dialog.SelectedOptions.Contains(req.Option))
            dialog.SelectedOptions.Add(req.Option);

        await ctx.SendAsync(new SC_SYNC_SNS_DIALOG_MODIFY
        {
            ChatInfo = BuildSnsChatInfo(chat),
            DialogInfo = BuildSnsDialogInfo(dialog),
            IsSetOption = req.IsSetOption
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSnsFinishDialogAsync(
        PlayerSessionContext ctx,
        CS_SNS_FINISH_DIALOG req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.DialogId))
            return;

        var (chat, dialog) = FindOrCreateSnsDialog(ctx.Player.ProfileExtras, req.DialogId);
        dialog.IsEnd = true;
        dialog.Timestamp = PlayerSessionContext.ServerTimeSec();

        await ctx.SendAsync(new SC_SYNC_SNS_DIALOG_MODIFY
        {
            ChatInfo = BuildSnsChatInfo(chat),
            DialogInfo = BuildSnsDialogInfo(dialog),
            IsSetOption = false
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSnsReadDialogAsync(
        PlayerSessionContext ctx,
        CS_SNS_READ_DIALOG req,
        CancellationToken ct)
    {
        if (req.DialogIds.Count == 0)
            return;

        var nowSec = PlayerSessionContext.ServerTimeSec();
        var updated = false;

        foreach (var dialogId in req.DialogIds)
        {
            if (string.IsNullOrWhiteSpace(dialogId))
                continue;

            var (chat, dialog) = FindOrCreateSnsDialog(ctx.Player.ProfileExtras, dialogId);
            dialog.IsRead = true;
            if (dialog.Timestamp == 0)
                dialog.Timestamp = nowSec;
            updated = true;

            await ctx.SendAsync(new SC_SYNC_SNS_DIALOG_MODIFY
            {
                ChatInfo = BuildSnsChatInfo(chat),
                DialogInfo = BuildSnsDialogInfo(dialog),
                IsSetOption = false
            }, ct);
        }

        if (updated)
            await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Wiki (2)
    // -------------------------------------------------------------------------

    public async Task OnUnlockWikiAsync(
        PlayerSessionContext ctx,
        CS_UNLOCK_WIKI req,
        CancellationToken ct)
    {
        if (req.WikiId <= int.MaxValue)
            AddBit(ctx.Player.Bitset, BitsetWiki, (int)req.WikiId);

        var key = req.WikiId.ToString(CultureInfo.InvariantCulture);
        var latest = ctx.Player.ProfileExtras.LatestUnlockWikis;
        latest.RemoveAll(id => string.Equals(id, key, StringComparison.Ordinal));
        latest.Add(key);

        await ctx.SendAsync(new SC_BITSET_ADD
        {
            Type = BitsetWiki,
            Source = 0,
            Value = { req.WikiId }
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnMarkWikiReadAsync(
        PlayerSessionContext ctx,
        CS_MARK_WIKI_READ req,
        CancellationToken ct)
    {
        if (req.WikiIds.Count == 0)
            return;

        foreach (var wikiId in req.WikiIds)
        {
            if (wikiId <= int.MaxValue)
                RemoveBit(ctx.Player.Bitset, BitsetUnreadWiki, (int)wikiId);
        }

        var resp = new SC_BITSET_REMOVE
        {
            Type = BitsetUnreadWiki,
            Source = 0
        };
        resp.Value.AddRange(req.WikiIds);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // NPC Meta (2)
    // -------------------------------------------------------------------------

    public async Task OnNpcSetMetaDataAsync(
        PlayerSessionContext ctx,
        CS_NPC_SET_META_DATA_REQ req,
        CancellationToken ct)
    {
        var resp = new SC_NPC_SET_META_DATA_RSP
        {
            ProxyId = req.ProxyId ?? ""
        };

        if (!string.IsNullOrWhiteSpace(req.ProxyId))
        {
            PersistNpcMeta(ctx.Player.WorldPois.NpcMetas, req.ProxyId, req.MetaKvs);
            foreach (var (key, value) in req.MetaKvs)
                resp.MetaKvs[key] = value;
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnNpcBatchSetMetaDataAsync(
        PlayerSessionContext ctx,
        CS_NPC_BATCH_SET_META_DATA_REQ req,
        CancellationToken ct)
    {
        var resp = new SC_NPC_BATCH_SET_META_DATA_RSP();

        foreach (var entry in req.NpcMetaDatas)
        {
            if (string.IsNullOrWhiteSpace(entry.ProxyId))
                continue;

            PersistNpcMeta(ctx.Player.WorldPois.NpcMetas, entry.ProxyId, entry.MetaKvs);

            var copy = new SCD_NPC_SET_META_DATA { ProxyId = entry.ProxyId };
            foreach (var (key, value) in entry.MetaKvs)
                copy.MetaKvs[key] = value;
            resp.NpcMetaDatas.Add(copy);
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // System / QoL (12)
    // -------------------------------------------------------------------------

    public async Task OnSetClientSettingAsync(
        PlayerSessionContext ctx,
        CS_SET_CLIENT_SETTING req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.ClientSettingBase64 = req.ClientSettingModify.ToBase64();

        await ctx.SendAsync(new SC_SET_CLIENT_SETTING(), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnUpdateClientLanguageAsync(
        PlayerSessionContext ctx,
        CS_UPDATE_CLIENT_LANGUAGE req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.ClientLanguage = req.ClientLanguage;
        await ctx.SaveAsync(ct);
    }

    public async Task OnSetNewMissionTagDoneAsync(
        PlayerSessionContext ctx,
        CS_SET_NEW_MISSION_TAG_DONE req,
        CancellationToken ct)
    {
        if (req.NewMissionTags.Count == 0)
            return;

        var done = ctx.Player.ProfileExtras.NewMissionTagsDone;
        var changed = false;

        foreach (var tag in req.NewMissionTags)
        {
            if (string.IsNullOrWhiteSpace(tag.MissionId) && string.IsNullOrWhiteSpace(tag.QuestId))
                continue;

            var key = FormatMissionTagKey(tag.MissionId, tag.QuestId);
            if (!done.Contains(key, StringComparer.Ordinal))
            {
                done.Add(key);
                changed = true;
            }
        }

        if (changed)
            await ctx.SaveAsync(ct);
    }

    public async Task OnStatReqIncStatAsync(
        PlayerSessionContext ctx,
        CS_STAT_REQ_INC_STAT req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.StatEntries ??= [];
        var key = MakeStatKey(req.Type, req.Param);
        var cur = ctx.Player.ProfileExtras.StatEntries.TryGetValue(key, out var entryVal)
            ? entryVal
            : (req.Param == 0 && ctx.Player.ProfileExtras.Stats.TryGetValue(req.Type, out var legacyVal) ? legacyVal : 0u);
        var next = cur == uint.MaxValue ? uint.MaxValue : cur + 1u;
        ctx.Player.ProfileExtras.StatEntries[key] = next;
        if (req.Param == 0)
            ctx.Player.ProfileExtras.Stats[req.Type] = next;

        await ctx.SendAsync(new SC_SYNC_STAT
        {
            StatInfo = new STAT_INFO
            {
                Type = req.Type,
                Value = next,
                Param = req.Param
            }
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnStatReqSetStatAsync(
        PlayerSessionContext ctx,
        CS_STAT_REQ_SET_STAT req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.StatEntries ??= [];
        ctx.Player.ProfileExtras.StatEntries[MakeStatKey(req.Type, req.Param)] = req.Value;
        if (req.Param == 0)
            ctx.Player.ProfileExtras.Stats[req.Type] = req.Value;

        await ctx.SendAsync(new SC_SYNC_STAT
        {
            StatInfo = new STAT_INFO
            {
                Type = req.Type,
                Value = req.Value,
                Param = req.Param
            }
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnCompleteMiniGameAsync(
        PlayerSessionContext ctx,
        CS_COMPLETE_MINI_GAME req,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.MiniGameId) &&
            !ctx.Player.ProfileExtras.CompletedMiniGames.Contains(req.MiniGameId, StringComparer.Ordinal))
        {
            ctx.Player.ProfileExtras.CompletedMiniGames.Add(req.MiniGameId);
        }

        await ctx.SendAsync(new SC_COMPLETE_MINI_GAME
        {
            MiniGameId = req.MiniGameId ?? "",
            CompletedCount = 1
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnPhotoGainRewardAsync(
        PlayerSessionContext ctx,
        CS_PHOTO_GAIN_REWARD req,
        CancellationToken ct)
    {
        var addedBits = new List<uint>(req.IdList.Count);

        foreach (var photoId in req.IdList)
        {
            if (TryLookupStrBit(ctx.Assets, PhotoRewardIdCategory, photoId, out var bit))
            {
                AddBit(ctx.Player.Bitset, BitsetPhotoRewardReceived, bit);
                addedBits.Add((uint)bit);
            }
            else
            {
                _logger.LogDebug("UID {Uid}: unknown photo_reward_id '{PhotoId}' ignored.", ctx.Uid, photoId);
            }
        }

        if (addedBits.Count > 0)
        {
            var resp = new SC_BITSET_ADD
            {
                Type = BitsetPhotoRewardReceived,
                Source = 0
            };
            resp.Value.AddRange(addedBits);
            await ctx.SendAsync(resp, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnMonthlyCardConfirmRewardAsync(
        PlayerSessionContext ctx,
        CS_MONTHLYCARD_CONFIRM_REWARD req,
        CancellationToken ct)
    {
        var extras = ctx.Player.ProfileExtras;
        var nowSec = (int)Math.Clamp(PlayerSessionContext.ServerTimeSec(), 0L, int.MaxValue);
        var rewardTs = req.TargetRewardTs > 0 ? req.TargetRewardTs : 0;

        // Only allow confirming an existing server-recorded pending reward timestamp within validity window.
        var matchingRecord = rewardTs > 0
            ? extras.MonthlyCardRecords.FirstOrDefault(r => r.RewardTs == rewardTs)
            : null;
        if (matchingRecord is not null &&
            (extras.MonthlyCardValidEndTs <= 0 || rewardTs <= extras.MonthlyCardValidEndTs))
        {
            if (rewardTs > extras.MonthlyCardLastRewardTs)
                extras.MonthlyCardLastRewardTs = rewardTs;
            if (string.IsNullOrEmpty(matchingRecord.RewardId))
                matchingRecord.RewardId = nowSec.ToString(CultureInfo.InvariantCulture);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(BuildMonthlyCardSync(ctx.Player), ct);
    }

    public async Task OnDoSkipChapterAsync(
        PlayerSessionContext ctx,
        CS_DO_SKIP_CHAPTER req,
        CancellationToken ct)
    {
        var chapterConfigId = req.SkipChapterConfigId ?? "";
        if (!string.IsNullOrWhiteSpace(chapterConfigId) &&
            !ctx.Player.ProfileExtras.SkippedChapters.Contains(chapterConfigId, StringComparer.Ordinal))
        {
            ctx.Player.ProfileExtras.SkippedChapters.Add(chapterConfigId);
        }

        await ctx.SendAsync(new SC_DO_SKIP_CHAPTER
        {
            SkipChapterConfigId = chapterConfigId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public ValueTask OnCheckSensitiveAsync(
        PlayerSessionContext ctx,
        CS_CHECK_SENSITIVE _,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_CHECK_SENSITIVE(), ct);
    }

    public Task OnSyncLogicalTsAsync(
        PlayerSessionContext ctx,
        CS_SYNC_LOGICAL_TS req,
        CancellationToken ct)
    {
        if (req.LogicalTs > ctx.LastClientTs)
            ctx.LastClientTs = req.LogicalTs;

        return Task.CompletedTask;
    }

    public async Task OnLogoutAsync(
        PlayerSessionContext ctx,
        CS_LOGOUT _,
        CancellationToken ct)
    {
        ctx.IsExplicitLogout = true;
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    public static SROLE_INFO BuildRoleInfo(PlayerSaveData player, AssetManager assets, bool isOnline = true)
    {
        // Note: SROLE_INFO in endfield.proto does not define last_login_time/last_logout_time/online
        // (those live on FRIEND_BASE_USER_INFO and SCD_FRIEND_FRIEND_SIMPLE_INFO).
        _ = isOnline;
        var extras = player.ProfileExtras;
        var domainDev = new SROLE_DATA_DOMAIN_DEV_SYSTEM();
        foreach (var (domainId, level) in player.DomainDevLevels.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            domainDev.Domains.Add(new SROLE_DATA_DOMAIN_DEV
            {
                DomainId = domainId,
                Level = level
            });
        }

        var achievement = new SROLE_DATA_ACHIEVEMENT();
        foreach (var (slot, achieveId) in extras.AchieveDisplay)
            achievement.Display[slot] = achieveId;

        var info = new SROLE_INFO
        {
            Name = player.Base.RoleName ?? "",
            ShortId = player.Base.GetShortId(),
            Gender = (uint)Math.Max(0, player.Base.Gender),
            BusinessCardTopicId = unchecked((int)extras.BusinessCardTopicId),
            Signature = extras.Signature ?? "",
            UserAvatarId = unchecked((int)extras.UserAvatarId),
            UserAvatarFrameId = unchecked((int)extras.UserAvatarFrameId),
            AdventureLevel = (uint)Math.Max(0, player.Adventure.Level),
            WorldLevel = (uint)Math.Max(0, player.Adventure.WorldLevel),
            MainMissionId = player.Mission.CurMainMissionId ?? "",
            CreateTime = player.Base.CreateTs,
            DomainDev = domainDev,
            Achievement = achievement,
            Statistic = new SROLE_DATA_STATISTIC
            {
                CharNum = (uint)player.CharBag.Chars.Count,
                WeaponNum = (uint)player.ItemBag.Weapons.Count,
                DocNum = (uint)player.RedDot.ReadCharDocs.Count
            },
            MonthOfBirthday = extras.BirthdayMonth,
            DayOfBirthday = extras.BirthdayDay,
            BusinessCardExpandFlag = extras.BusinessCardExpandFlag
        };

        info.RoomGameUnlockList.Add(new SROLE_DATA_ROOM_GAME_UNLOCK { GameId = 1, Unlocked = true });
        info.RoomGameUnlockList.Add(new SROLE_DATA_ROOM_GAME_UNLOCK { GameId = 3, Unlocked = true });

        foreach (var objId in extras.DisplayCharObjIds)
        {
            var ch = player.CharBag.FindByObjId(objId);
            if (ch is null)
                continue;

            if (!assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId))
                continue;

            info.CharList.Add(new FRIEND_CHAR_INFO
            {
                TemplateId = templateId,
                Level = (uint)Math.Max(0, ch.Level),
                PotentialLevel = ch.PotentialLevel
            });
        }

        return info;
    }

    private async ValueTask<(PlayerSaveData Player, bool IsOnline)> ResolveTargetPlayerAsync(
        PlayerSessionContext ctx,
        ulong roleId,
        CancellationToken ct)
    {
        if (roleId == 0 || roleId == ctx.Player.Base.RoleId)
            return (ctx.Player, true);

        if (_sessions.TryGetByRoleId(roleId, out var liveCtx) && liveCtx is not null)
            return (liveCtx.Player, true);

        var loaded = await _store.LoadByRoleIdAsync(roleId, ctx.Assets, ct);
        if (loaded is not null)
            return (loaded, false);

        return (ctx.Player, true);
    }

    private static SROLE_DATA_CHAR? BuildSroleDataChar(
        CharRecord ch,
        PlayerItemBagData itemBag,
        AssetManager assets)
    {
        var charInfo = CharPacketBuilder.BuildCharInfo(ch, assets, includeTalents: true, itemBag);
        if (charInfo is null)
            return null;

        var sroleChar = new SROLE_DATA_CHAR
        {
            TemplateId = charInfo.Templateid,
            Level = (uint)Math.Max(0, ch.Level),
            Exp = (uint)Math.Max(0, ch.Exp),
            PotentialLevel = ch.PotentialLevel,
            SkillInfo = charInfo.SkillInfo,
            EquipMedicineId = ch.EquipMedicineId,
            Talent = charInfo.Talent
        };

        foreach (var (potLv, cgId) in ch.PotentialCg)
            sroleChar.PotentialCg[potLv] = cgId;

        foreach (var (slotId, equipInstId) in ch.Equips)
        {
            if (equipInstId == 0)
                continue;

            var equip = itemBag.FindEquip(equipInstId);
            if (equip is null)
                continue;

            sroleChar.Equip[slotId] = CharPacketBuilder.BuildEquipGrid(equip, ch.ObjId, assets).Inst.Equip;
        }

        if (ch.WeaponInstId != 0)
        {
            var weapon = itemBag.FindWeapon(ch.WeaponInstId);
            if (weapon is not null)
            {
                sroleChar.Weapon = CharPacketBuilder.BuildWeaponGrid(weapon, ch.ObjId, assets).Inst.Weapon;

                if (weapon.AttachGemId != 0)
                {
                    var gem = itemBag.FindGem(weapon.AttachGemId);
                    if (gem is not null)
                        sroleChar.Gem[gem.InstId] = CharPacketBuilder.BuildGemGrid(gem, weapon.InstId, assets).Inst.Gem;
                }
            }
        }

        return sroleChar;
    }

    private static (SnsChatRecord Chat, SnsDialogRecord Dialog) FindOrCreateSnsDialog(
        PlayerProfileExtrasData extras,
        string dialogId)
    {
        foreach (var existingChat in extras.SnsChats.Values)
        {
            if (existingChat.Dialogs.TryGetValue(dialogId, out var existingDialog))
                return (existingChat, existingDialog);
        }

        if (!extras.SnsChats.TryGetValue(dialogId, out var chat))
        {
            chat = new SnsChatRecord { ChatId = dialogId };
            extras.SnsChats[dialogId] = chat;
        }

        if (!chat.Dialogs.TryGetValue(dialogId, out var dialog))
        {
            dialog = new SnsDialogRecord { DialogId = dialogId };
            chat.Dialogs[dialogId] = dialog;
        }

        return (chat, dialog);
    }

    private static SNS_CHAT_INFO BuildSnsChatInfo(SnsChatRecord chat)
    {
        var lastTs = 0L;
        foreach (var dialog in chat.Dialogs.Values)
        {
            if (dialog.Timestamp > lastTs)
                lastTs = dialog.Timestamp;
        }

        return new SNS_CHAT_INFO
        {
            ChatId = chat.ChatId ?? "",
            MemberNum = 1,
            SignatureId = 0,
            LastDialogTs = lastTs
        };
    }

    private static SNS_DIALOG_INFO BuildSnsDialogInfo(SnsDialogRecord dialog)
    {
        var curContentId = int.TryParse(dialog.CurContentId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

        var info = new SNS_DIALOG_INFO
        {
            DialogId = dialog.DialogId ?? "",
            Timestamp = dialog.Timestamp,
            CurContentId = curContentId,
            FinishTimestamp = dialog.IsEnd ? dialog.Timestamp : 0L,
            IsUnread = !dialog.IsRead
        };
        info.Options.AddRange(dialog.SelectedOptions);
        return info;
    }

    private static void PersistNpcMeta(
        Dictionary<string, Dictionary<string, string>> npcMetas,
        string proxyId,
        Google.Protobuf.Collections.MapField<int, Google.Protobuf.ByteString> metaKvs)
    {
        if (!npcMetas.TryGetValue(proxyId, out var bucket))
        {
            bucket = new Dictionary<string, string>(StringComparer.Ordinal);
            npcMetas[proxyId] = bucket;
        }

        foreach (var (key, value) in metaKvs)
            bucket[key.ToString(CultureInfo.InvariantCulture)] = value.ToBase64();
    }

    private static string FormatMissionTagKey(string? missionId, string? questId)
    {
        var m = missionId ?? "";
        var q = questId ?? "";
        return string.IsNullOrEmpty(q) ? m : $"{m}:{q}";
    }

    private static bool TryLookupStrBit(AssetManager assets, string category, string key, out int bit)
    {
        if (!string.IsNullOrWhiteSpace(key) &&
            assets.StrIdNumCategories.TryGetValue(category, out var dict) &&
            dict.TryGetValue(key, out bit) &&
            bit >= 0)
        {
            return true;
        }

        bit = -1;
        return false;
    }

    private static void AddBit(Dictionary<int, List<int>> bitset, int bitsetType, int bit)
    {
        if (bit < 0)
            return;

        if (!bitset.TryGetValue(bitsetType, out var list))
        {
            bitset[bitsetType] = [bit];
            return;
        }

        if (!list.Contains(bit))
        {
            list.Add(bit);
            list.Sort();
        }
    }

    private static void RemoveBit(Dictionary<int, List<int>> bitset, int bitsetType, int bit)
    {
        if (!bitset.TryGetValue(bitsetType, out var list))
            return;

        list.RemoveAll(v => v == bit);
        if (list.Count == 0)
            bitset.Remove(bitsetType);
    }
}
