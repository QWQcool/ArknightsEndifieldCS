using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Wave 2C: Ranch (6), Shooting Range (3), Week Raid (9), Gambling Battle (5),
/// Gambling Dungeon (3), Racing Dungeon (3), and Activity &amp; Multi-Stage (17) — 46 handlers total.
/// </summary>
public sealed class RanchRaidGamblingAndActivityHandlers
{
    private const string DefaultChipConfigKey = "default";
    private const string DefaultCardPoolId = "pool_default";
    private const string DefaultRacingDungeonId = "racing_default";
    private const string GoldItemId = "item_gold";

    private const int WeekRaidMaxDangerMeter = 100;
    private const int WeekRaidDangerStep = 10;
    private const int WeekRaidMissionBpScore = 100;
    private const int WeekRaidLeaveBpScore = 50;

    private const long RanchProductGoldPerUnit = 100L;
    private const long ActivityTaskGoldReward = 500L;
    private const long ActivityStageGoldReward = 1_000L;
    private const long ReflowOneTimeGoldReward = 2_000L;
    private const long WeekRaidBpNodeGoldReward = 1_000L;
    private const long WeekRaidPictorialGoldReward = 500L;

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly ILogger<RanchRaidGamblingAndActivityHandlers> _logger;

    public RanchRaidGamblingAndActivityHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        IPlayerStore store,
        SessionRegistry sessions,
        ILogger<RanchRaidGamblingAndActivityHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _store = store;
        _sessions = sessions;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Helpers (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SC_RANCH_DATA_SYNC BuildRanchSync(PlayerSaveData player)
    {
        var ranch = player.Ranch;
        var msg = new SC_RANCH_DATA_SYNC
        {
            IsAutoFeed = ranch.IsAutoFeed,
            AutoFeedId = ranch.AutoFeedId ?? ""
        };

        foreach (var rec in ranch.Stables.Values.OrderBy(s => s.StableId, StringComparer.Ordinal))
        {
            var lastUpdate = Math.Max(rec.LastFeedTs, rec.LastProduceTs);
            msg.AnimalStables.Add(new SCD_RANCH_ANIMAL_STABLE
            {
                StableId = rec.StableId ?? "",
                AnimalId = rec.AnimalId ?? "",
                LastUpdateTs = lastUpdate,
                FullnessFinishTs = rec.LastFeedTs > 0 ? rec.LastFeedTs + 3_600L : 0L,
                HappinessFinishTs = rec.LastFeedTs > 0 ? rec.LastFeedTs + 3_600L : 0L,
                OrdinarySecs = rec.FeedCount > 0 ? 60 : 0,
                AdvanceSecs = rec.FeedCount > 1 ? 60 : 0,
                OrdinaryNum = Math.Max(0, rec.ProductCount),
                AdvanceNum = 0
            });
        }

        return msg;
    }

    public static SC_SHOOTING_RANGE_SYNC_ALL BuildShootingRangeSync(PlayerSaveData player)
    {
        var sr = player.GameplayModes.ShootingRange;
        var msg = new SC_SHOOTING_RANGE_SYNC_ALL
        {
            Level = sr.Level,
            DailyTrainStarCnt = sr.DailyStars
        };

        if (sr.ChipConfig.TryGetValue(DefaultChipConfigKey, out var defaultChips))
        {
            foreach (var chipId in defaultChips)
            {
                if (!string.IsNullOrWhiteSpace(chipId))
                    msg.ChipConfig.Add(chipId);
            }
        }

        foreach (var (key, chips) in sr.ChipConfig.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (string.Equals(key, DefaultChipConfigKey, StringComparison.Ordinal))
                continue;
            foreach (var chipId in chips)
            {
                if (!string.IsNullOrWhiteSpace(chipId))
                    msg.ChipConfig.Add(chipId);
            }
        }

        foreach (var entry in sr.PassedSimulateTrain)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;

            var sep = entry.IndexOf(':');
            if (sep > 0)
            {
                if (int.TryParse(entry.AsSpan(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) &&
                    long.TryParse(entry.AsSpan(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ts))
                {
                    msg.PassedSimulateTrain[id] = ts;
                }
            }
            else if (int.TryParse(entry, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                msg.PassedSimulateTrain[id] = 1L;
            }
        }

        return msg;
    }

    public static SC_SYNC_WEEK_RAID BuildWeekRaidSync(PlayerSaveData player)
    {
        var wr = player.GameplayModes.WeekRaid;
        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);

        var msg = new SC_SYNC_WEEK_RAID
        {
            GameId = wr.GameId ?? "",
            BattlePassScore = wr.BpScore,
            RefreshCount = wr.RefreshCount,
            PinMission = wr.PinMissionId ?? "",
            GuideGameId = "",
            IsCompleteGuide = !isStory,
            UnreadVersion = string.IsNullOrEmpty(wr.ReadVersion),
            BombCount = wr.BombCount
        };

        msg.ReceivedNodeId.AddRange(wr.ReceivedBpNodeIds.Distinct().OrderBy(id => id));
        msg.UnlockTechId.AddRange(wr.UnlockTechIds.Where(id => !string.IsNullOrWhiteSpace(id)));
        msg.UnlockPictorialId.AddRange(wr.UnlockPictorialIds.Where(id => !string.IsNullOrWhiteSpace(id)));

        foreach (var m in wr.ScheduledMissions)
        {
            if (m.State < 2 && !string.IsNullOrWhiteSpace(m.MissionId))
                msg.ScheduledMission.Add(m.MissionId);
        }

        foreach (var m in wr.RandomMissions)
        {
            if (m.State < 2 && !string.IsNullOrWhiteSpace(m.MissionId))
                msg.RandomMission.Add(m.MissionId);
        }

        return msg;
    }

    public static SC_GAMBLING_BATTLE_SYSTEM_SYNC BuildGamblingBattleSync(PlayerSaveData player)
    {
        var gb = player.GameplayModes.GamblingBattle;
        var record = new GAMBLING_BATTLE_GAME_RECORD
        {
            CardPoolId = gb.CardPoolId ?? "",
            DoublePrize = gb.DoublePrize,
            UnlimitedMode = gb.UnlimitedMode
        };

        foreach (var card in gb.HandCards)
            record.CurHandCards.Add(FormatCardId(card));

        return new SC_GAMBLING_BATTLE_SYSTEM_SYNC
        {
            Level = gb.Level,
            DailyPlayCnt = gb.DailyPlayCount,
            DailyDoubleCnt = gb.DailyDoubleCount,
            DailyFoldCnt = gb.DailyFoldCount,
            CardPoolId = gb.CardPoolId ?? "",
            LastRefreshTs = gb.LastRefreshTs > 0 ? gb.LastRefreshTs : PlayerSessionContext.ServerTimeSec(),
            GameRecord = record
        };
    }

    public static void AppendActivitySyncInfos(SC_ACTIVITY_SYNC msg, PlayerSaveData player, AssetManager? assets = null)
    {
        var act = player.GameplayModes.Activities;
        var nowSec = PlayerSessionContext.ServerTimeSec();

        var existingById = new Dictionary<string, ACTIVITY_INFO>(StringComparer.Ordinal);
        foreach (var info in msg.Info)
        {
            if (!string.IsNullOrWhiteSpace(info.Id))
                existingById.TryAdd(info.Id, info);
        }

        var activityIds = new SortedSet<string>(StringComparer.Ordinal);
        AddNonEmptyKeys(activityIds, act.BaseMultiStageClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.ConditionalMultiStageClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.CharTrialClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.WeeklyTaskClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.WeeklyMilestoneClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.TaskGained.Keys);
        AddNonEmptyKeys(activityIds, act.TaskMilestoneClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.LotteryDrawCounts.Keys);
        AddNonEmptyKeys(activityIds, act.RacingMilestonesClaimed.Keys);
        AddNonEmptyKeys(activityIds, act.ActivityTeams.Keys);
        AddNonEmptyKeys(activityIds, act.ReflowOneTimeClaimed);

        foreach (var qKey in act.CompletedQuestionnaires)
        {
            if (TryParseQuestionnaireKey(qKey, out var actId, out _, out _) &&
                !string.IsNullOrWhiteSpace(actId))
            {
                activityIds.Add(actId);
            }
        }

        var config = assets?.ActivityConfig;

        foreach (var activityId in activityIds)
        {
            if (ActivityScheduleEvaluator.IsBlockedBrokenPrefab(activityId, assets, config) ||
                ActivityScheduleEvaluator.IsForceDisabled(activityId, config))
            {
                continue;
            }

            var tableType = assets?.Extracted.Activities.TryGetValue(activityId, out var actCfg) == true && actCfg.Type > 0
                ? actCfg.Type
                : 0;
            if (tableType == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew &&
                !WorldEnergySettlementAndProfileHandlers.HasActiveReflowState(player, activityId))
            {
                continue;
            }

            if (existingById.TryGetValue(activityId, out var existing))
            {
                MergeActivityInfoIntoExisting(existing, player, activityId, nowSec, assets);
                continue;
            }

            var created = BuildActivityInfo(player, activityId, nowSec, assets);
            if (created.Typ == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew &&
                created.Data?.DataCase != ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew)
            {
                continue;
            }
            msg.Info.Add(created);
            existingById[activityId] = created;
        }

        // Enforce invariants: never emit blocked/disabled activities or Typ=42 (ReflowNew) without ReflowNew payload.
        for (var i = msg.Info.Count - 1; i >= 0; i--)
        {
            var entry = msg.Info[i];
            if (ActivityScheduleEvaluator.IsBlockedBrokenPrefab(entry.Id, assets, config) ||
                ActivityScheduleEvaluator.IsForceDisabled(entry.Id, config) ||
                (entry.Typ == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew &&
                 entry.Data?.DataCase != ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew))
            {
                msg.Info.RemoveAt(i);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Ranch (6) — all reply via SC_RANCH_DATA_SYNC
    // -------------------------------------------------------------------------

    public async Task OnRanchUnlockStableAsync(
        PlayerSessionContext ctx,
        CS_RANCH_UNLOCK_STABLE req,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.StableId))
        {
            var stable = GetOrAddStable(ctx.Player.Ranch, req.StableId);
            stable.Unlocked = true;
            _logger.LogDebug("UID {Uid}: unlocked ranch stable '{StableId}'.", ctx.Uid, req.StableId);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(BuildRanchSync(ctx.Player), ct);
    }

    public async Task OnRanchApplyAnimalAsync(
        PlayerSessionContext ctx,
        CS_RANCH_APPLY_ANIMAL req,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.StableId))
        {
            var stable = GetOrAddStable(ctx.Player.Ranch, req.StableId);
            stable.Unlocked = true;
            stable.AnimalId = req.AnimalId ?? "";
            if (!string.IsNullOrWhiteSpace(stable.AnimalId) && stable.LastProduceTs <= 0)
                stable.LastProduceTs = PlayerSessionContext.ServerTimeSec();
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(BuildRanchSync(ctx.Player), ct);
    }

    public async Task OnRanchFeedStableAnimalAsync(
        PlayerSessionContext ctx,
        CS_RANCH_FEED_STABLE_ANIMAL req,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.StableId))
        {
            if (!string.IsNullOrWhiteSpace(req.FeedId) &&
                !_trainers.GetOrDefault(ctx.Uid).NoItemConsume &&
                _inventory.GetItemCount(ctx.Player, req.FeedId) > 0)
            {
                await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, req.FeedId, 1, ct: ct);
            }

            var nowSec = PlayerSessionContext.ServerTimeSec();
            var stable = GetOrAddStable(ctx.Player.Ranch, req.StableId);
            stable.Unlocked = true;
            stable.FeedCount++;
            stable.ProductCount++;
            stable.LastFeedTs = nowSec;
            stable.LastProduceTs = nowSec;
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(BuildRanchSync(ctx.Player), ct);
    }

    public async Task OnRanchTakeProductAsync(
        PlayerSessionContext ctx,
        CS_RANCH_TAKE_PRODUCT req,
        CancellationToken ct)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var totalProducts = 0;

        foreach (var stable in ctx.Player.Ranch.Stables.Values)
        {
            if (stable.ProductCount <= 0)
                continue;
            totalProducts += stable.ProductCount;
            stable.ProductCount = 0;
            stable.LastProduceTs = nowSec;
        }

        if (totalProducts > 0)
        {
            await _inventory.GrantItemOrCurrencyAsync(
                ctx.Player,
                ctx,
                ctx.Assets,
                GoldItemId,
                totalProducts * RanchProductGoldPerUnit,
                ct);
            await ctx.SaveAsync(ct);
        }

        await ctx.SendAsync(BuildRanchSync(ctx.Player), ct);
    }

    public async Task OnRanchAutoFeedAsync(
        PlayerSessionContext ctx,
        CS_RANCH_AUTO_FEED req,
        CancellationToken ct)
    {
        ctx.Player.Ranch.IsAutoFeed = !ctx.Player.Ranch.IsAutoFeed;
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(BuildRanchSync(ctx.Player), ct);
    }

    public async Task OnRanchSwitchAutoFeedIdAsync(
        PlayerSessionContext ctx,
        CS_RANCH_SWITCH_AUTO_FEED_ID req,
        CancellationToken ct)
    {
        ctx.Player.Ranch.AutoFeedId = req.FeedId ?? "";
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(BuildRanchSync(ctx.Player), ct);
    }

    // -------------------------------------------------------------------------
    // Shooting Range (3)
    // -------------------------------------------------------------------------

    public async Task OnShootingRangeSaveChipConfigAsync(
        PlayerSessionContext ctx,
        CS_SHOOTING_RANGE_SAVE_CHIP_CONFIG req,
        CancellationToken ct)
    {
        var chips = req.ChipIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToList();

        ctx.Player.GameplayModes.ShootingRange.ChipConfig[DefaultChipConfigKey] = chips;

        var resp = new SC_SHOOTING_RANGE_SAVE_CHIP_CONFIG();
        resp.ChipIds.AddRange(chips);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnShootingRangeGetChallengeAffixInfoAsync(
        PlayerSessionContext ctx,
        CS_SHOOTING_RANGE_GET_CHALLENGE_AFFIX_INFO req,
        CancellationToken ct)
    {
        var resp = new SC_SHOOTING_RANGE_GET_CHALLENGE_AFFIX_INFO
        {
            DayCount = Math.Max(1, DateTimeOffset.UtcNow.DayOfYear)
        };
        await ctx.SendAsync(resp, ct);
    }

    public async Task OnShootingRangeLevelUpAsync(
        PlayerSessionContext ctx,
        CS_SHOOTING_RANGE_LEVEL_UP req,
        CancellationToken ct)
    {
        var sr = ctx.Player.GameplayModes.ShootingRange;
        sr.Level = req.Level > 0 ? Math.Max(sr.Level, req.Level) : sr.Level + 1;

        await ctx.SendAsync(new SC_SHOOTING_RANGE_LEVEL_UP
        {
            Level = sr.Level
        }, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Week Raid (9)
    // -------------------------------------------------------------------------

    public async Task OnWeekRaidReadVersionAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_READ_VERSION req,
        CancellationToken ct)
    {
        ctx.Player.GameplayModes.WeekRaid.ReadVersion = "1";
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidBattlePassReceiveRewardAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_BATTLE_PASS_RECEIVE_REWARD req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        if (!string.IsNullOrWhiteSpace(req.GameId))
            wr.GameId = req.GameId;

        var newlyClaimed = new List<int>();
        if (req.ReceivedNodeId > 0 && !wr.ReceivedBpNodeIds.Contains(req.ReceivedNodeId))
        {
            wr.ReceivedBpNodeIds.Add(req.ReceivedNodeId);
            newlyClaimed.Add(req.ReceivedNodeId);
        }

        if (req.ReceiveAll && wr.BpScore > 0)
        {
            var maxEligibleNode = Math.Min(50, wr.BpScore / WeekRaidMissionBpScore);
            for (var nodeId = 1; nodeId <= maxEligibleNode; nodeId++)
            {
                if (!wr.ReceivedBpNodeIds.Contains(nodeId))
                {
                    wr.ReceivedBpNodeIds.Add(nodeId);
                    newlyClaimed.Add(nodeId);
                }
            }
        }

        wr.ReceivedBpNodeIds.Sort();

        var resp = new SC_WEEK_RAID_BATTLE_PASS_RECEIVE_REWARD
        {
            GameId = wr.GameId ?? ""
        };
        foreach (var nodeId in newlyClaimed.OrderBy(id => id))
            resp.ReceiveRewards.Add($"week_raid_bp_{nodeId}");

        if (newlyClaimed.Count > 0)
            await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed.Count * WeekRaidBpNodeGoldReward, ct);

        await ctx.SendAsync(resp, ct);
        await ctx.SendAsync(BuildWeekRaidBattlePassModify(wr), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidPictorialReceiveRewardAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_PICTORIAL_RECEIVE_REWARD req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        var pictorialId = req.PictorialId ?? "";
        var rewardId = "";

        if (!string.IsNullOrWhiteSpace(pictorialId))
        {
            if (!wr.UnlockPictorialIds.Contains(pictorialId, StringComparer.Ordinal))
            {
                wr.UnlockPictorialIds.Add(pictorialId);
                var mod = new SC_WEEK_RAID_PICTORIAL_MODIFY { GameId = wr.GameId ?? "" };
                mod.NewUnlockPictorialId.Add(pictorialId);
                await ctx.SendAsync(mod, ct);
            }

            if (!wr.ClaimedPictorialIds.Contains(pictorialId, StringComparer.Ordinal))
            {
                wr.ClaimedPictorialIds.Add(pictorialId);
                rewardId = $"reward_pictorial_{pictorialId}";
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, WeekRaidPictorialGoldReward, ct);
            }
        }

        await ctx.SendAsync(new SC_WEEK_RAID_PICTORIAL_RECEIVE_REWARD
        {
            PictorialId = pictorialId,
            RewardId = rewardId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidRefreshMissionAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_REFRESH_MISSION req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        if (!string.IsNullOrWhiteSpace(req.GameId))
            wr.GameId = req.GameId;

        wr.RefreshCount++;
        var orgMissionId = req.MissionId ?? "";
        var newMissionId = string.IsNullOrWhiteSpace(orgMissionId)
            ? $"wr_mission_r{wr.RefreshCount}"
            : $"{orgMissionId}_r{wr.RefreshCount}";

        var existing = FindWeekRaidMission(wr, orgMissionId);
        if (existing is not null)
        {
            existing.MissionId = newMissionId;
            existing.State = 0;
            existing.Progress = 0;
            existing.IsPinned = string.Equals(wr.PinMissionId, orgMissionId, StringComparison.Ordinal);
        }
        else
        {
            wr.RandomMissions.Add(new WeekRaidMissionRecord
            {
                MissionId = newMissionId,
                State = 0,
                Progress = 0,
                Target = 1,
                IsPinned = false
            });
        }

        if (!string.IsNullOrWhiteSpace(orgMissionId) &&
            string.Equals(wr.PinMissionId, orgMissionId, StringComparison.Ordinal))
        {
            wr.PinMissionId = newMissionId;
        }

        await ctx.SendAsync(new SC_WEEK_RAID_REFRESH_MISSION
        {
            GameId = wr.GameId ?? "",
            OrgMissionId = orgMissionId,
            NewMissionId = newMissionId,
            RefreshCount = wr.RefreshCount
        }, ct);
        await ctx.SendAsync(BuildWeekRaidMissionModify(wr), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidCompleteMissionAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_COMPLETE_MISSION req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        if (!string.IsNullOrWhiteSpace(req.GameId))
            wr.GameId = req.GameId;

        var scoreChanged = false;
        if (!string.IsNullOrWhiteSpace(req.MissionId))
        {
            var existing = FindWeekRaidMission(wr, req.MissionId);
            if (existing is not null)
            {
                if (existing.State < 2)
                {
                    existing.State = 2;
                    existing.Target = Math.Max(1, existing.Target);
                    existing.Progress = Math.Max(existing.Target, existing.Progress);
                    existing.IsPinned = false;
                    wr.BpScore += WeekRaidMissionBpScore;
                    scoreChanged = true;
                }
            }
            else
            {
                wr.ScheduledMissions.Add(new WeekRaidMissionRecord
                {
                    MissionId = req.MissionId,
                    State = 2,
                    Progress = 1,
                    Target = 1,
                    IsPinned = false
                });
                wr.BpScore += WeekRaidMissionBpScore;
                scoreChanged = true;
            }

            if (string.Equals(wr.PinMissionId, req.MissionId, StringComparison.Ordinal))
                wr.PinMissionId = "";
        }

        await ctx.SendAsync(new SC_WEEK_RAID_COMPLETE_MISSION(), ct);
        await ctx.SendAsync(BuildWeekRaidMissionModify(wr), ct);
        if (scoreChanged)
            await ctx.SendAsync(BuildWeekRaidBattlePassModify(wr), ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidSetPinMissionAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_SET_PIN_MISSION req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        if (!string.IsNullOrWhiteSpace(req.GameId))
            wr.GameId = req.GameId;

        wr.PinMissionId = req.IsClear || string.IsNullOrWhiteSpace(req.PinMission)
            ? ""
            : req.PinMission;

        foreach (var m in wr.ScheduledMissions)
            m.IsPinned = !string.IsNullOrEmpty(wr.PinMissionId) && string.Equals(m.MissionId, wr.PinMissionId, StringComparison.Ordinal);
        foreach (var m in wr.RandomMissions)
            m.IsPinned = !string.IsNullOrEmpty(wr.PinMissionId) && string.Equals(m.MissionId, wr.PinMissionId, StringComparison.Ordinal);

        await ctx.SendAsync(BuildWeekRaidMissionModify(wr), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidSetBombCountAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_SET_BOMB_COUNT req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        wr.BombCount = Math.Max(0, req.BombCount);

        await ctx.SendAsync(new SC_WEEK_RAID_SET_BOMB_COUNT
        {
            BombCount = wr.BombCount
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidTriggerRegionAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_TRIGGER_REGION req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        var regionKey = req.RegionId.ToString(CultureInfo.InvariantCulture);

        if (req.IsEnter)
        {
            if (!wr.TriggeredRegions.Contains(regionKey, StringComparer.Ordinal))
                wr.TriggeredRegions.Add(regionKey);
            wr.DangerMeter = Math.Min(WeekRaidMaxDangerMeter, wr.DangerMeter + WeekRaidDangerStep);
        }

        await ctx.SendAsync(new SC_SYNC_WEEK_RAID_DANGER_METER_MODIFY
        {
            CurDangerMeter = wr.DangerMeter,
            MaxDangerMeter = WeekRaidMaxDangerMeter,
            CurDangerLevel = wr.DangerMeter / 25,
            Source = WEEK_RAID_DANGER_CHANGE_SOURCE.WrdcsInteractive,
            DelayEndTs = 0
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWeekRaidLeaveAsync(
        PlayerSessionContext ctx,
        CS_WEEK_RAID_LEAVE req,
        CancellationToken ct)
    {
        var wr = ctx.Player.GameplayModes.WeekRaid;
        var danger = wr.DangerMeter;
        wr.BpScore += WeekRaidLeaveBpScore;

        await ctx.SendAsync(new SC_SYNC_WEEK_RAID_SETTLEMENT
        {
            GameId = wr.GameId ?? "",
            BpScore = wr.BpScore,
            DangerMeter = danger,
            TotalPlaytime = 0,
            ConvertRate = 1.0f
        }, ct);

        wr.DangerMeter = 0;
        wr.TriggeredRegions.Clear();
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Gambling Battle (5)
    // -------------------------------------------------------------------------

    public async Task OnGamblingBattleStartAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_BATTLE_START req,
        CancellationToken ct)
    {
        var gb = ctx.Player.GameplayModes.GamblingBattle;
        gb.InGame = true;
        gb.UnlimitedMode = req.UnlimitedMode;
        gb.DoublePrize = false;
        gb.DailyPlayCount++;
        gb.LastRefreshTs = PlayerSessionContext.ServerTimeSec();
        if (string.IsNullOrWhiteSpace(gb.CardPoolId))
            gb.CardPoolId = DefaultCardPoolId;

        gb.HandCards.Clear();
        var card = DrawNextCard(gb.HandCards);
        gb.HandCards.Add(card);

        await ctx.SendAsync(new SC_GAMBLING_BATTLE_START
        {
            DailyPlayCnt = gb.DailyPlayCount,
            CardPoolId = gb.CardPoolId,
            CardId = FormatCardId(card),
            UnlimitedMode = gb.UnlimitedMode
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGamblingBattleDrawAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_BATTLE_DRAW req,
        CancellationToken ct)
    {
        var gb = ctx.Player.GameplayModes.GamblingBattle;
        gb.InGame = true;
        var card = DrawNextCard(gb.HandCards);
        gb.HandCards.Add(card);

        await ctx.SendAsync(new SC_GAMBLING_BATTLE_DRAW
        {
            CardId = FormatCardId(card)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGamblingBattleDoubleAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_BATTLE_DOUBLE req,
        CancellationToken ct)
    {
        var gb = ctx.Player.GameplayModes.GamblingBattle;
        if (req.DoublePrize && !gb.DoublePrize)
            gb.DailyDoubleCount++;
        gb.DoublePrize = req.DoublePrize;

        await ctx.SendAsync(new SC_GAMBLING_BATTLE_DOUBLE
        {
            DoublePrize = gb.DoublePrize
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGamblingBattleFoldAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_BATTLE_FOLD req,
        CancellationToken ct)
    {
        var gb = ctx.Player.GameplayModes.GamblingBattle;
        gb.InGame = false;
        gb.DoublePrize = false;
        gb.HandCards.Clear();
        gb.DailyFoldCount++;

        await ctx.SendAsync(new SC_GAMBLING_BATTLE_FOLD
        {
            DailyPlayCnt = gb.DailyPlayCount,
            DailyFoldCnt = gb.DailyFoldCount
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGamblingBattleLevelUpAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_BATTLE_LEVEL_UP req,
        CancellationToken ct)
    {
        var gb = ctx.Player.GameplayModes.GamblingBattle;
        gb.Level++;

        await ctx.SendAsync(new SC_GAMBLING_BATTLE_LEVEL_UP
        {
            Level = gb.Level,
            DailyPlayCnt = gb.DailyPlayCount,
            DailyDoubleCnt = gb.DailyDoubleCount,
            DailyFoldCnt = gb.DailyFoldCount
        }, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Gambling Dungeon (3)
    // -------------------------------------------------------------------------

    public async Task OnGamblingDungeonDrawAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_DUNGEON_DRAW req,
        CancellationToken ct)
    {
        var gd = ctx.Player.GameplayModes.GamblingDungeon;
        if (string.IsNullOrWhiteSpace(gd.CardPoolId))
            gd.CardPoolId = DefaultCardPoolId;

        var card = DrawNextCard(gd.HandCards);
        gd.HandCards.Add(card);
        gd.HandType = ComputeHandType(gd.HandCards);
        gd.IsMatchHandType = gd.HandType > 0;

        var cardId = FormatCardId(card);
        await ctx.SendAsync(new SC_GAMBLING_DUNGEON_DRAW
        {
            CardId = cardId,
            IsMatchHandtype = gd.IsMatchHandType, // Lowercase 't' in SC_GAMBLING_DUNGEON_DRAW
            CardSuit = new HandCardSuit
            {
                CardId = cardId,
                Suit = GetCardSuit(card)
            },
            HandType = gd.HandType
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGamblingDungeonDoubleAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_DUNGEON_DOUBLE req,
        CancellationToken ct)
    {
        var gd = ctx.Player.GameplayModes.GamblingDungeon;
        gd.IsDouble = req.IsDouble;
        if (req.IsDouble)
            gd.HasDouble = true;

        await ctx.SendAsync(new SC_GAMBLING_DUNGEON_DOUBLE
        {
            IsDouble = gd.IsDouble
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGamblingDungeonResetHandCardAsync(
        PlayerSessionContext ctx,
        CS_GAMBLING_DUNGEON_RESET_HAND_CARD req,
        CancellationToken ct)
    {
        var gd = ctx.Player.GameplayModes.GamblingDungeon;
        gd.HandCards.Clear();
        gd.IsDouble = false;
        gd.HasDouble = false;
        gd.HandType = 0;
        gd.IsMatchHandType = false;

        await ctx.SendAsync(BuildGamblingDungeonSync(gd), ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Racing Dungeon (3)
    // -------------------------------------------------------------------------

    public async Task OnRacingDungeonModifyGameAsync(
        PlayerSessionContext ctx,
        CS_RACING_DUNGEON_MODIFY_GAME req,
        CancellationToken ct)
    {
        var rec = GetOrAddRacingRecord(ctx.Player);
        var effectiveGold = req.CollectedGold != 0 || req.ChangeGold == 0
            ? Math.Max(0, req.CollectedGold)
            : Math.Max(0, (int)Math.Min(int.MaxValue, rec.BestScore + req.ChangeGold));

        if (effectiveGold > rec.BestScore)
            rec.BestScore = effectiveGold;

        await ctx.SendAsync(new SC_RACING_DUNGEON_MODIFY_GAME
        {
            CollectedGold = effectiveGold,
            Source = req.Source
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnRacingDungeonLeaveAsync(
        PlayerSessionContext ctx,
        CS_RACING_DUNGEON_LEAVE req,
        CancellationToken ct)
    {
        var rec = GetOrAddRacingRecord(ctx.Player);
        var addScore = req.CollectedGold != 0 || req.ChangeGold == 0
            ? Math.Max(0, req.CollectedGold)
            : Math.Max(0, (int)Math.Min(int.MaxValue, rec.BestScore + req.ChangeGold));

        if (addScore > rec.BestScore)
            rec.BestScore = addScore;
        rec.Completed = true;

        await ctx.SendAsync(new SC_SYNC_RACING_DUNGEON_SETTLEMENT
        {
            DungeonId = rec.DungeonId,
            IsPassed = true,
            MilestoneScore = (int)Math.Min(int.MaxValue, rec.BestScore),
            AddScore = addScore
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnRacingDungeonStatusReportAsync(
        PlayerSessionContext ctx,
        CS_RACING_DUNGEON_STATUS_REPORT req,
        CancellationToken ct)
    {
        var rec = GetOrAddRacingRecord(ctx.Player);
        var effectiveGold = req.CollectedGold != 0 || req.ChangeGold == 0
            ? Math.Max(0, req.CollectedGold)
            : Math.Max(0, (int)Math.Min(int.MaxValue, rec.BestScore + req.ChangeGold));

        if (effectiveGold > rec.BestScore)
            rec.BestScore = effectiveGold;

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Activity & Multi-Stage (17)
    // -------------------------------------------------------------------------

    public async Task OnBaseMultiStageActivityReceiveRewardAsync(
        PlayerSessionContext ctx,
        CS_BASE_MULTI_STAGE_ACTIVITY_RECEIVE_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.Id ?? "";
        var requested = new List<int>();
        if (req.StageList.Count > 0)
            requested.AddRange(req.StageList);
        if (req.Stage > 0 || requested.Count == 0)
            requested.Add(req.Stage);

        var distinctStages = requested.Distinct().OrderBy(s => s).ToList();
        var newlyClaimed = 0;

        if (!string.IsNullOrWhiteSpace(activityId))
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.BaseMultiStageClaimed, activityId);
            foreach (var stage in distinctStages)
            {
                var key = stage.ToString(CultureInfo.InvariantCulture);
                if (!claimed.Contains(key, StringComparer.Ordinal))
                {
                    claimed.Add(key);
                    newlyClaimed++;
                }
            }

            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityStageGoldReward, ct);
        }

        var resp = new SC_BASE_MULTI_STAGE_ACTIVITY_RECEIVE_REWARD
        {
            Id = activityId,
            RewardId = newlyClaimed > 0 ? $"reward_base_multi_stage_{activityId}" : ""
        };
        resp.StageList.AddRange(distinctStages);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnConditionalMultiStageActivityGainRewardAsync(
        PlayerSessionContext ctx,
        CS_CONDITIONAL_MULTI_STAGE_ACTIVITY_GAIN_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var stages = req.StageIdList
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!string.IsNullOrWhiteSpace(activityId) && stages.Count > 0)
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.ConditionalMultiStageClaimed, activityId);
            var newlyClaimed = MergeUnique(claimed, stages);
            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityStageGoldReward, ct);
        }

        var resp = new SC_CONDITIONAL_MULTI_STAGE_ACTIVITY_GAIN_REWARD
        {
            ActivityId = activityId
        };
        resp.StageIdList.AddRange(stages);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityCharTrialClaimRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_CHAR_TRIAL_CLAIM_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var dungeons = req.DungeonIdList
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!string.IsNullOrWhiteSpace(activityId) && dungeons.Count > 0)
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.CharTrialClaimed, activityId);
            var newlyClaimed = MergeUnique(claimed, dungeons);
            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityStageGoldReward, ct);
        }

        var modify = new SC_ACTIVITY_MODIFY();
        if (!string.IsNullOrWhiteSpace(activityId) &&
            !ActivityScheduleEvaluator.IsBlockedBrokenPrefab(activityId, ctx.Assets, ctx.Assets.ActivityConfig) &&
            !ActivityScheduleEvaluator.IsForceDisabled(activityId, ctx.Assets.ActivityConfig))
        {
            modify.Info.Add(BuildActivityInfo(ctx.Player, activityId, PlayerSessionContext.ServerTimeSec(), ctx.Assets));
        }

        await ctx.SendAsync(modify, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityReadPushAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_READ_PUSH req,
        CancellationToken ct)
    {
        var pushKeys = req.PushIdList
            .Select(id => id.ToString(CultureInfo.InvariantCulture))
            .ToList();

        if (MergeUnique(ctx.Player.GameplayModes.Activities.ReadPushes, pushKeys) > 0)
            await ctx.SaveAsync(ct);
    }

    public async Task OnActivityReadNotifyAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_READ_NOTIFY req,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.ActivityId) &&
            !ctx.Player.GameplayModes.Activities.ReadNotifies.Contains(req.ActivityId, StringComparer.Ordinal))
        {
            ctx.Player.GameplayModes.Activities.ReadNotifies.Add(req.ActivityId);
            await ctx.SaveAsync(ct);
        }
    }

    public async Task OnActivityWeeklyTaskTaskGainRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_WEEKLY_TASK_TASK_GAIN_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var taskIds = req.TaskIdList
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!string.IsNullOrWhiteSpace(activityId) && taskIds.Count > 0)
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.WeeklyTaskClaimed, activityId);
            var newlyClaimed = MergeUnique(claimed, taskIds);
            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityTaskGoldReward, ct);
        }

        var resp = new SC_ACTIVITY_WEEKLY_TASK_TASK_GAIN_REWARD
        {
            ActivityId = activityId
        };
        resp.TaskIdList.AddRange(taskIds);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityWeeklyTaskMilestoneGainRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_WEEKLY_TASK_MILESTONE_GAIN_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var milestoneIds = req.MilestoneIdList
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!string.IsNullOrWhiteSpace(activityId) && milestoneIds.Count > 0)
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.WeeklyMilestoneClaimed, activityId);
            var newlyClaimed = MergeUnique(claimed, milestoneIds);
            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityStageGoldReward, ct);
        }

        var resp = new SC_ACTIVITY_WEEKLY_TASK_MILESTONE_GAIN_REWARD
        {
            ActivityId = activityId
        };
        resp.MilestoneIdList.AddRange(milestoneIds);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityReqFriendRankAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_REQ_FRIEND_RANK req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var key = req.Key ?? "";
        var entries = new List<ACTIVITY_FRIEND_RANK_INFO>
        {
            new()
            {
                RoleId = ctx.Player.Base.RoleId,
                Value = ComputeActivityRankScore(ctx.Player, activityId, key)
            }
        };

        foreach (var friendRoleId in ctx.Player.Social.Friends.Keys)
        {
            if (friendRoleId == 0 || friendRoleId == ctx.Player.Base.RoleId)
                continue;

            PlayerSaveData? friend = null;
            if (_sessions.TryGetByRoleId(friendRoleId, out var liveCtx) && liveCtx is not null)
                friend = liveCtx.Player;
            else
                friend = await _store.LoadByRoleIdAsync(friendRoleId, ctx.Assets, ct);

            if (friend is null)
                continue;

            entries.Add(new ACTIVITY_FRIEND_RANK_INFO
            {
                RoleId = friend.Base.RoleId,
                Value = ComputeActivityRankScore(friend, activityId, key)
            });
        }

        entries.Sort((a, b) =>
        {
            var cmp = b.Value.CompareTo(a.Value);
            return cmp != 0 ? cmp : a.RoleId.CompareTo(b.RoleId);
        });

        var resp = new SC_ACTIVITY_REQ_FRIEND_RANK
        {
            ActivityId = activityId,
            Key = key
        };
        resp.FriendRankList.AddRange(entries);

        await ctx.SendAsync(resp, ct);
    }

    private static int ComputeActivityRankScore(PlayerSaveData player, string activityId, string key)
    {
        long best = 0L;
        var racingRecords = player.Dungeon.RacingRecords;
        if (!string.IsNullOrWhiteSpace(activityId) && racingRecords.TryGetValue(activityId, out var byActivity))
        {
            best = byActivity.BestScore;
        }
        else if (!string.IsNullOrWhiteSpace(key) && racingRecords.TryGetValue(key, out var byKey))
        {
            best = byKey.BestScore;
        }
        else if (racingRecords.Count > 0)
        {
            best = racingRecords.Values.Max(r => r.BestScore);
        }

        if (best <= 0)
        {
            if (activityId.Contains("shoot", StringComparison.OrdinalIgnoreCase) &&
                player.GameplayModes.ShootingRange.DailyStars > 0)
            {
                best = player.GameplayModes.ShootingRange.DailyStars;
            }
            else if ((activityId.Contains("week", StringComparison.OrdinalIgnoreCase) ||
                      activityId.Contains("raid", StringComparison.OrdinalIgnoreCase)) &&
                     player.GameplayModes.WeekRaid.BpScore > 0)
            {
                best = player.GameplayModes.WeekRaid.BpScore;
            }
        }

        return (int)Math.Clamp(best, 0L, int.MaxValue);
    }

    public async Task OnActivityTaskGainRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_TASK_GAIN_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var taskIds = req.GainTaskIdList
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!string.IsNullOrWhiteSpace(activityId) && taskIds.Count > 0)
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.TaskGained, activityId);
            var newlyClaimed = MergeUnique(claimed, taskIds);
            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityTaskGoldReward, ct);
        }

        var resp = new SC_ACTIVITY_TASK_GAIN_REWARD
        {
            ActivityId = activityId
        };
        resp.GainTaskIdList.AddRange(taskIds);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityLotteryDrawAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_LOTTERY_DRAW req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        if (!string.IsNullOrWhiteSpace(activityId))
        {
            var counts = ctx.Player.GameplayModes.Activities.LotteryDrawCounts;
            counts[activityId] = counts.GetValueOrDefault(activityId, 0) + 1;
            await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, ActivityTaskGoldReward, ct);
        }

        await ctx.SendAsync(new SC_ACTIVITY_LOTTERY_DRAW
        {
            ActivityId = activityId,
            LotteryInstId = req.LotteryInstId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityRacingDungeonReceiveMilestoneRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_RACING_DUNGEON_RECEIVE_MILESTONE_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var allClaimedInts = new List<int>();

        if (!string.IsNullOrWhiteSpace(activityId))
        {
            var claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.RacingMilestonesClaimed, activityId);
            var newlyClaimed = 0;

            if (req.ReceiveMilestoneNode > 0)
            {
                var nodeKey = req.ReceiveMilestoneNode.ToString(CultureInfo.InvariantCulture);
                if (!claimed.Contains(nodeKey, StringComparer.Ordinal))
                {
                    claimed.Add(nodeKey);
                    newlyClaimed++;
                }
            }

            if (req.ReceiveAll)
            {
                var maxScore = ctx.Player.Dungeon.RacingRecords.Count > 0
                    ? ctx.Player.Dungeon.RacingRecords.Values.Max(r => r.BestScore)
                    : 0L;
                var eligible = Math.Min(10, (int)(maxScore / 1_000L));
                for (var node = 1; node <= eligible; node++)
                {
                    var nodeKey = node.ToString(CultureInfo.InvariantCulture);
                    if (!claimed.Contains(nodeKey, StringComparer.Ordinal))
                    {
                        claimed.Add(nodeKey);
                        newlyClaimed++;
                    }
                }
            }

            if (ctx.Player.Dungeon.RacingRecords.TryGetValue(activityId, out var racingRec))
                MergeUnique(racingRec.ReceivedMilestones, claimed);

            if (newlyClaimed > 0)
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, newlyClaimed * ActivityStageGoldReward, ct);

            allClaimedInts = ParseSortedInts(claimed);
        }

        var resp = new SC_ACTIVITY_RACING_DUNGEON_RECEIVE_MILESTONE_REWARD
        {
            ActivityId = activityId
        };
        resp.ReceivedMilestoneNodes.AddRange(allClaimedInts);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivitySetTeamAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_SET_TEAM req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        if (!string.IsNullOrWhiteSpace(activityId))
        {
            var team = GetOrAddActivityTeam(ctx.Player.GameplayModes.Activities, activityId);
            team.CharObjIds = req.CharTeam.ToList();
            team.LeaderObjId = req.LeaderId;
        }

        var resp = new SC_ACTIVITY_SET_TEAM
        {
            ActivityId = activityId,
            LeaderId = req.LeaderId
        };
        resp.CharTeam.AddRange(req.CharTeam);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivitySetTeamComboSkillOrderAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_SET_TEAM_COMBO_SKILL_ORDER req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        if (!string.IsNullOrWhiteSpace(activityId))
        {
            var team = GetOrAddActivityTeam(ctx.Player.GameplayModes.Activities, activityId);
            team.ComboSkillOrder = req.ComboSkillOrder.ToList();
        }

        var resp = new SC_ACTIVITY_SET_TEAM_COMBO_SKILL_ORDER
        {
            ActivityId = activityId
        };
        resp.ComboSkillOrder.AddRange(req.ComboSkillOrder);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivitySetPresetTeamAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_SET_PRESET_TEAM req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        if (!string.IsNullOrWhiteSpace(activityId) && req.TeamSetting is not null)
        {
            var team = GetOrAddActivityTeam(ctx.Player.GameplayModes.Activities, activityId);
            team.PresetTeamId = req.TeamSetting.PresetTeamId ?? "";
            team.CharObjIds = req.TeamSetting.CharTeam
                .Where(c => c.HasObjId)
                .Select(c => c.ObjId)
                .ToList();
            team.ComboSkillOrder = req.TeamSetting.ComboSkillOrder
                .Where(c => c.HasObjId)
                .Select(c => c.ObjId)
                .ToList();
            if (req.TeamSetting.LeaderId is { HasObjId: true })
                team.LeaderObjId = req.TeamSetting.LeaderId.ObjId;
        }

        await ctx.SendAsync(new SC_ACTIVITY_SET_PRESET_TEAM
        {
            ActivityId = activityId,
            DungeonId = req.DungeonId ?? "",
            TeamSetting = req.TeamSetting?.Clone()
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityGainTaskMilestoneRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_GAIN_TASK_MILESTONE_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var milestoneId = req.MilestoneId ?? "";
        var stageId = req.StageId ?? "";
        List<string> claimed = [];

        if (!string.IsNullOrWhiteSpace(activityId))
        {
            claimed = GetOrAddList(ctx.Player.GameplayModes.Activities.TaskMilestoneClaimed, activityId);
            var key = FormatMilestoneStageKey(milestoneId, stageId);
            if (!string.IsNullOrWhiteSpace(key) && !claimed.Contains(key, StringComparer.Ordinal))
            {
                claimed.Add(key);
                await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, ActivityStageGoldReward, ct);
            }
        }

        await ctx.SendAsync(new SC_ACTIVITY_TASK_MILESTONE_PROGRESS_CHANGE
        {
            ActivityId = activityId,
            TaskMilestoneProgress = BuildTaskMilestoneProgress(claimed, milestoneId)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityReflowNewGainOneTimeRewardAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        if (!string.IsNullOrWhiteSpace(activityId) &&
            !ctx.Player.GameplayModes.Activities.ReflowOneTimeClaimed.Contains(activityId, StringComparer.Ordinal))
        {
            ctx.Player.GameplayModes.Activities.ReflowOneTimeClaimed.Add(activityId);
            await _inventory.AddMoneyAsync(ctx.Player, ctx, GoldItemId, ReflowOneTimeGoldReward, ct);
        }

        await ctx.SendAsync(new SC_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD
        {
            ActivityId = activityId,
            OneTimeRewardReceived = true
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnActivityMarkQuestionnaireCompletedAsync(
        PlayerSessionContext ctx,
        CS_ACTIVITY_MARK_QUESTIONNAIRE_COMPLETED req,
        CancellationToken ct)
    {
        var activityId = req.ActivityId ?? "";
        var triggerId = req.QuestionnaireTriggerId ?? "";
        var questionnaireId = req.QuestionnaireId ?? "";

        if (!string.IsNullOrWhiteSpace(activityId))
        {
            var entry = $"{activityId}|{triggerId}|{questionnaireId}";
            if (!ctx.Player.GameplayModes.Activities.CompletedQuestionnaires.Contains(entry, StringComparer.Ordinal))
                ctx.Player.GameplayModes.Activities.CompletedQuestionnaires.Add(entry);
        }

        var resp = new SC_ACTIVITY_REFLOW_NEW_QUESTIONNAIRE_PROGRESS_CHANGE
        {
            ActivityId = activityId
        };
        resp.QuestionnaireList.AddRange(BuildQuestionnaireProgressList(ctx.Player.GameplayModes.Activities, activityId));

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private static RanchStableRecord GetOrAddStable(PlayerRanchData ranch, string stableId)
    {
        if (!ranch.Stables.TryGetValue(stableId, out var stable))
        {
            stable = new RanchStableRecord { StableId = stableId };
            ranch.Stables[stableId] = stable;
        }
        return stable;
    }

    private static WeekRaidMissionRecord? FindWeekRaidMission(WeekRaidData wr, string missionId)
    {
        if (string.IsNullOrWhiteSpace(missionId))
            return null;

        return wr.ScheduledMissions.FirstOrDefault(m => string.Equals(m.MissionId, missionId, StringComparison.Ordinal))
               ?? wr.RandomMissions.FirstOrDefault(m => string.Equals(m.MissionId, missionId, StringComparison.Ordinal));
    }

    private static SC_SYNC_WEEK_RAID_BATTLE_PASS_MODIFY BuildWeekRaidBattlePassModify(WeekRaidData wr)
    {
        var msg = new SC_SYNC_WEEK_RAID_BATTLE_PASS_MODIFY
        {
            GameId = wr.GameId ?? "",
            BattlePassScore = wr.BpScore
        };
        msg.ReceivedNodeId.AddRange(wr.ReceivedBpNodeIds.Distinct().OrderBy(id => id));
        return msg;
    }

    private static SC_WEEK_RAID_MISSION_MODIFY BuildWeekRaidMissionModify(WeekRaidData wr)
    {
        var msg = new SC_WEEK_RAID_MISSION_MODIFY
        {
            GameId = wr.GameId ?? "",
            PinMission = wr.PinMissionId ?? "",
            RefreshCount = wr.RefreshCount
        };

        foreach (var m in wr.ScheduledMissions)
        {
            if (m.State < 2 && !string.IsNullOrWhiteSpace(m.MissionId))
                msg.ScheduledMission.Add(m.MissionId);
        }

        foreach (var m in wr.RandomMissions)
        {
            if (m.State < 2 && !string.IsNullOrWhiteSpace(m.MissionId))
                msg.RandomMission.Add(m.MissionId);
        }

        return msg;
    }

    private static int DrawNextCard(List<int> handCards)
    {
        var existing = new HashSet<int>(handCards);
        var seed = (handCards.Count * 13 + 7) % 52;
        for (var i = 0; i < 52; i++)
        {
            var candidate = ((seed + i) % 52) + 1;
            if (!existing.Contains(candidate))
                return candidate;
        }
        return (handCards.Count % 52) + 1;
    }

    private static string FormatCardId(int card) => $"card_{card}";
    private static int GetCardSuit(int card) => ((Math.Max(1, card) - 1) % 4) + 1;

    private static int ComputeHandType(List<int> handCards)
    {
        if (handCards.Count >= 5)
            return 3;
        if (handCards.Count >= 3)
            return 2;
        if (handCards.Count >= 2)
            return 1;
        return 0;
    }

    private static SC_GAMBLING_DUNGEON_DATA_SYNC BuildGamblingDungeonSync(GamblingDungeonData gd)
    {
        var msg = new SC_GAMBLING_DUNGEON_DATA_SYNC
        {
            IsDouble = gd.IsDouble,
            HasDouble = gd.HasDouble,
            HandType = gd.HandType,
            IsMatchHandType = gd.IsMatchHandType, // Uppercase 'T' in SC_GAMBLING_DUNGEON_DATA_SYNC
            CardPoolId = gd.CardPoolId ?? "",
            CurCardPoolId = gd.CardPoolId ?? ""
        };

        foreach (var card in gd.HandCards)
        {
            var cardId = FormatCardId(card);
            msg.HandCardIdList.Add(cardId);
            msg.HandCardSuitList.Add(new HandCardSuit
            {
                CardId = cardId,
                Suit = GetCardSuit(card)
            });
        }

        return msg;
    }

    private static RacingDungeonRecord GetOrAddRacingRecord(PlayerSaveData player)
    {
        var dungeonId = string.IsNullOrWhiteSpace(player.Dungeon.ActiveDungeonId)
            ? DefaultRacingDungeonId
            : player.Dungeon.ActiveDungeonId;

        if (!player.Dungeon.RacingRecords.TryGetValue(dungeonId, out var rec))
        {
            rec = new RacingDungeonRecord { DungeonId = dungeonId };
            player.Dungeon.RacingRecords[dungeonId] = rec;
        }
        return rec;
    }

    private static ACTIVITY_INFO BuildActivityInfo(
        PlayerSaveData player,
        string activityId,
        long nowSec,
        AssetManager? assets = null)
    {
        var nowUtc = DateTimeOffset.FromUnixTimeSeconds(nowSec);
        var (startTs, endTs) = ActivityScheduleEvaluator.ResolveActivityWindow(activityId, assets, nowUtc);
        var tableType = assets?.Extracted.Activities.TryGetValue(activityId, out var cfg) == true && cfg.Type > 0
            ? cfg.Type
            : 0;
        var specified = tableType == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew
            ? BuildReflowSpecified(player, activityId, nowSec, assets)
            : BuildActivitySpecified(player, activityId, nowSec, assets);
        var typ = tableType > 0 ? tableType : InferActivityType(specified);
        var info = new ACTIVITY_INFO
        {
            IsEnable = true,
            Id = activityId,
            StartTime = startTs,
            EndTime = endTs,
            Typ = typ,
            Status = WorldEnergySettlementAndProfileHandlers.ActivityStatusInProgress
        };

        if (specified is not null)
            info.Data = specified;

        return info;
    }

    private static void MergeActivityInfoIntoExisting(
        ACTIVITY_INFO existing,
        PlayerSaveData player,
        string activityId,
        long nowSec,
        AssetManager? assets = null)
    {
        var tableType = assets?.Extracted.Activities.TryGetValue(activityId, out var cfg) == true && cfg.Type > 0
            ? cfg.Type
            : existing.Typ;
        var specified = tableType == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew
            ? BuildReflowSpecified(player, activityId, nowSec, assets)
            : BuildActivitySpecified(player, activityId, nowSec, assets);
        if (existing.Data is null || existing.Data.DataCase == ACTIVITY_INFO_SPECIFIED.DataOneofCase.None)
        {
            if (specified is not null)
                existing.Data = specified;
        }
        else if (existing.Data.DataCase == ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew &&
                 specified?.DataCase == ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew)
        {
            existing.Data.ReflowNew.OneTimeRewardReceived |= specified.ReflowNew.OneTimeRewardReceived;
            existing.Data.ReflowNew.QuestionnaireList.AddRange(specified.ReflowNew.QuestionnaireList);
            existing.Data.ReflowNew.MilestoneList.AddRange(specified.ReflowNew.MilestoneList);
        }

        if (existing.Typ == 0)
        {
            existing.Typ = tableType > 0 ? tableType : InferActivityType(existing.Data);
        }
    }

    private static ACTIVITY_INFO_SPECIFIED? BuildReflowSpecified(PlayerSaveData player, string activityId, long nowSec, AssetManager? assets = null)
    {
        if (!WorldEnergySettlementAndProfileHandlers.HasActiveReflowState(player, activityId))
            return null;

        var (startTs, endTs) = ActivityScheduleEvaluator.ResolveActivityWindow(
            activityId,
            assets,
            DateTimeOffset.FromUnixTimeSeconds(nowSec));
        var act = player.GameplayModes.Activities;
        var hasReflowOneTime = act.ReflowOneTimeClaimed.Contains(activityId, StringComparer.Ordinal);
        var questionnaires = BuildQuestionnaireProgressList(act, activityId);
        var hasTaskMilestones = act.TaskMilestoneClaimed.TryGetValue(activityId, out var taskMilestones) && taskMilestones.Count > 0;
        var todayUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var checkin = new ACTIVITY_INFO_SPECIFIED_CHECKIN
        {
            LoginDays = WorldEnergySettlementAndProfileHandlers.EnsureCheckInLoginDays(player.ProfileExtras, activityId, 7, todayUtc)
        };
        if (player.ProfileExtras.CheckInRewardDays.TryGetValue(activityId, out var claimedDays))
        {
            foreach (var day in claimedDays.OrderBy(d => d))
                checkin.RewardDays.Add(day);
        }

        var reflow = new ACTIVITY_INFO_SPECIFIED_REFLOW_NEW
        {
            StartTime = startTs,
            EndTime = endTs,
            Checkin = checkin,
            OneTimeRewardReceived = hasReflowOneTime
        };
        reflow.QuestionnaireList.AddRange(questionnaires);

        if (hasTaskMilestones && taskMilestones is not null)
        {
            var groups = taskMilestones
                .Select(SplitMilestoneStageKey)
                .GroupBy(pair => pair.MilestoneId, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var progress = new ACTIVITY_TASK_MILESTONE_PROGRESS
                {
                    MilestoneId = group.Key
                };
                foreach (var (_, stageId) in group)
                {
                    if (!string.IsNullOrWhiteSpace(stageId))
                    {
                        progress.StageList.Add(new ACTIVITY_TASK_MILESTONE_STAGE_PROGRESS
                        {
                            StageId = stageId,
                            Reached = true,
                            Rewarded = true
                        });
                    }
                }
                reflow.MilestoneList.Add(progress);
            }
        }

        return new ACTIVITY_INFO_SPECIFIED { ReflowNew = reflow };
    }

    private static int InferActivityType(ACTIVITY_INFO_SPECIFIED? specified) =>
        specified?.DataCase switch
        {
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.Checkin => WorldEnergySettlementAndProfileHandlers.ActivityTypeCheckin,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.CalendarCheckin => WorldEnergySettlementAndProfileHandlers.ActivityTypeCalendarCheckin,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew => WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.CharTrial => 9,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.WeeklyTask => 16,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.Lottery => 14,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.BaseMultiStage => 3,
            ACTIVITY_INFO_SPECIFIED.DataOneofCase.ConditionalMultiStage =>
                specified.ConditionalMultiStage.RacingDungeon is not null
                    ? 40
                    : (specified.ConditionalMultiStage.FightingDungeon is not null ? 17 : 7),
            _ => WorldEnergySettlementAndProfileHandlers.ActivityTypeBasic
        };

    private static ACTIVITY_INFO_SPECIFIED? BuildActivitySpecified(PlayerSaveData player, string activityId, long nowSec, AssetManager? assets = null)
    {
        var act = player.GameplayModes.Activities;

        if (act.BaseMultiStageClaimed.TryGetValue(activityId, out var baseStages) && baseStages.Count > 0)
        {
            var bms = new ACTIVITY_INFO_SPECIFIED_BASE_MULTI_STAGE();
            var parsed = ParseSortedInts(baseStages);
            bms.ReceiveStageList.AddRange(parsed);
            bms.CompleteStageList.AddRange(parsed);
            return new ACTIVITY_INFO_SPECIFIED { BaseMultiStage = bms };
        }

        var hasCondStages = act.ConditionalMultiStageClaimed.TryGetValue(activityId, out var condStages) && condStages.Count > 0;
        var hasTasks = act.TaskGained.TryGetValue(activityId, out var gainedTasks) && gainedTasks.Count > 0;
        var hasRacingMilestones = act.RacingMilestonesClaimed.TryGetValue(activityId, out var racingMilestones) && racingMilestones.Count > 0;
        var hasTeam = act.ActivityTeams.TryGetValue(activityId, out var team);

        if (hasCondStages || hasTasks || hasRacingMilestones || hasTeam)
        {
            var cms = new ACTIVITY_INFO_SPECIFIED_CONDITIONAL_MULTI_STAGE();
            if (condStages is not null)
            {
                foreach (var stageId in condStages)
                    cms.StageList.Add(new ACTIVITY_CONDITIONAL_STAGE_INFO { Id = stageId, Status = 3 });
            }
            if (gainedTasks is not null)
            {
                foreach (var taskId in gainedTasks)
                    cms.TaskList.Add(new ACTIVITY_CONDITIONAL_TASK_INFO { Id = taskId, Status = 3 });
            }

            if (hasRacingMilestones && racingMilestones is not null)
            {
                var bestScore = player.Dungeon.RacingRecords.Count > 0
                    ? player.Dungeon.RacingRecords.Values.Max(r => r.BestScore)
                    : 0L;
                var racingExtra = new ACTIVITY_INFO_CONDITIONAL_MULTI_STAGE_EXTRA_DATA_RACING_DUNGEON
                {
                    MilestoneScore = (int)Math.Clamp(bestScore, 0L, int.MaxValue)
                };
                racingExtra.ReceivedMilestoneNodes.AddRange(ParseSortedInts(racingMilestones));
                cms.RacingDungeon = racingExtra;
            }
            else if (hasTeam && team is not null)
            {
                var fighting = new ACTIVITY_INFO_CONDITIONAL_MULTI_STAGE_EXTRA_DATA_FIGHTING_DUNGEON
                {
                    LeaderId = team.LeaderObjId
                };
                fighting.CharTeam.AddRange(team.CharObjIds);
                cms.FightingDungeon = fighting;
            }

            return new ACTIVITY_INFO_SPECIFIED { ConditionalMultiStage = cms };
        }

        if (act.CharTrialClaimed.TryGetValue(activityId, out var trialDungeons) && trialDungeons.Count > 0)
        {
            var trial = new ACTIVITY_INFO_SPECIFIED_CHAR_TRIAL();
            foreach (var dungeonId in trialDungeons)
                trial.DungeonStatus[dungeonId] = true;
            return new ACTIVITY_INFO_SPECIFIED { CharTrial = trial };
        }

        var hasWeeklyTasks = act.WeeklyTaskClaimed.TryGetValue(activityId, out var weeklyTasks) && weeklyTasks.Count > 0;
        var hasWeeklyMilestones = act.WeeklyMilestoneClaimed.TryGetValue(activityId, out var weeklyMilestones) && weeklyMilestones.Count > 0;
        if (hasWeeklyTasks || hasWeeklyMilestones)
        {
            var weekly = new ACTIVITY_INFO_SPECIFIED_WEEKLY_TASK();
            if (weeklyTasks is not null)
            {
                foreach (var taskId in weeklyTasks)
                    weekly.TaskInfo.Add(new ACTIVITY_CONDITIONAL_STAGE_INFO { Id = taskId, Status = 3 });
            }
            if (weeklyMilestones is not null)
            {
                foreach (var mId in weeklyMilestones)
                    weekly.MilestoneInfo.Add(new ACTIVITY_WEEKLY_TASK_MILESTONE { Id = mId, Rewarded = true });
            }
            return new ACTIVITY_INFO_SPECIFIED { WeeklyTask = weekly };
        }

        if (act.LotteryDrawCounts.TryGetValue(activityId, out var drawCount))
        {
            return new ACTIVITY_INFO_SPECIFIED
            {
                Lottery = new ACTIVITY_INFO_SPECIFIED_LOTTERY
                {
                    DrawCount = drawCount,
                    Lottery = new ACTIVITY_LOTTERY { LotteryInstId = 1 }
                }
            };
        }

        var hasReflowOneTime = act.ReflowOneTimeClaimed.Contains(activityId, StringComparer.Ordinal);
        var questionnaires = BuildQuestionnaireProgressList(act, activityId);
        var hasTaskMilestones = act.TaskMilestoneClaimed.TryGetValue(activityId, out var taskMilestones) && taskMilestones.Count > 0;

        if (hasReflowOneTime || questionnaires.Count > 0 || hasTaskMilestones)
        {
            var checkin = new ACTIVITY_INFO_SPECIFIED_CHECKIN { LoginDays = 7 };
            if (player.ProfileExtras.CheckInRewardDays.TryGetValue(activityId, out var claimedDays))
            {
                foreach (var day in claimedDays.OrderBy(d => d))
                    checkin.RewardDays.Add(day);
            }

            var (refStartTs, refEndTs) = ActivityScheduleEvaluator.ResolveActivityWindow(
                activityId,
                assets,
                DateTimeOffset.FromUnixTimeSeconds(nowSec));
            var reflow = new ACTIVITY_INFO_SPECIFIED_REFLOW_NEW
            {
                StartTime = refStartTs,
                EndTime = refEndTs,
                Checkin = checkin,
                OneTimeRewardReceived = hasReflowOneTime
            };
            reflow.QuestionnaireList.AddRange(questionnaires);

            if (hasTaskMilestones && taskMilestones is not null)
            {
                var groups = taskMilestones
                    .Select(SplitMilestoneStageKey)
                    .GroupBy(pair => pair.MilestoneId, StringComparer.Ordinal);
                foreach (var group in groups)
                {
                    var progress = new ACTIVITY_TASK_MILESTONE_PROGRESS
                    {
                        MilestoneId = group.Key
                    };
                    foreach (var (_, stageId) in group)
                    {
                        if (!string.IsNullOrWhiteSpace(stageId))
                        {
                            progress.StageList.Add(new ACTIVITY_TASK_MILESTONE_STAGE_PROGRESS
                            {
                                StageId = stageId,
                                Reached = true,
                                Rewarded = true
                            });
                        }
                    }
                    reflow.MilestoneList.Add(progress);
                }
            }

            return new ACTIVITY_INFO_SPECIFIED { ReflowNew = reflow };
        }

        return null;
    }

    private static ACTIVITY_TASK_MILESTONE_PROGRESS BuildTaskMilestoneProgress(
        List<string> claimedEntries,
        string milestoneId)
    {
        var progress = new ACTIVITY_TASK_MILESTONE_PROGRESS
        {
            MilestoneId = milestoneId ?? ""
        };

        foreach (var entry in claimedEntries)
        {
            var (mId, stageId) = SplitMilestoneStageKey(entry);
            if (!string.IsNullOrEmpty(milestoneId) &&
                !string.Equals(mId, milestoneId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(stageId))
            {
                progress.StageList.Add(new ACTIVITY_TASK_MILESTONE_STAGE_PROGRESS
                {
                    StageId = stageId,
                    Reached = true,
                    Rewarded = true
                });
            }
        }

        return progress;
    }

    private static List<ACTIVITY_QUESTIONNAIRE_PROGRESS> BuildQuestionnaireProgressList(
        PlayerActivitiesData act,
        string activityId)
    {
        var list = new List<ACTIVITY_QUESTIONNAIRE_PROGRESS>();
        foreach (var entry in act.CompletedQuestionnaires)
        {
            if (!TryParseQuestionnaireKey(entry, out var actId, out var triggerId, out var qId))
                continue;
            if (!string.Equals(actId, activityId, StringComparison.Ordinal))
                continue;

            list.Add(new ACTIVITY_QUESTIONNAIRE_PROGRESS
            {
                TaskInfo = new ACTIVITY_CONDITIONAL_TASK_INFO { Id = qId, Status = 3 },
                QuestionnaireTriggerId = triggerId,
                QuestionnaireId = qId,
                QuestionnaireSent = true,
                QuestionnaireCompleted = true
            });
        }
        return list;
    }

    private static string FormatMilestoneStageKey(string milestoneId, string stageId)
    {
        if (string.IsNullOrWhiteSpace(milestoneId) && string.IsNullOrWhiteSpace(stageId))
            return "";
        return $"{milestoneId}|{stageId}";
    }

    private static (string MilestoneId, string StageId) SplitMilestoneStageKey(string key)
    {
        var separator = key.IndexOf('|');
        return separator >= 0
            ? (key[..separator], key[(separator + 1)..])
            : ("", key);
    }

    private static bool TryParseQuestionnaireKey(
        string entry,
        out string activityId,
        out string triggerId,
        out string questionnaireId)
    {
        var first = entry.IndexOf('|');
        if (first < 0)
        {
            activityId = "";
            triggerId = "";
            questionnaireId = "";
            return false;
        }

        var second = entry.IndexOf('|', first + 1);
        if (second < 0)
        {
            activityId = entry[..first];
            triggerId = "";
            questionnaireId = entry[(first + 1)..];
            return true;
        }

        activityId = entry[..first];
        triggerId = entry[(first + 1)..second];
        questionnaireId = entry[(second + 1)..];
        return true;
    }

    private static List<string> GetOrAddList(Dictionary<string, List<string>> dict, string key)
    {
        if (!dict.TryGetValue(key, out var list))
        {
            list = [];
            dict[key] = list;
        }
        return list;
    }

    private static ActivityTeamRecord GetOrAddActivityTeam(PlayerActivitiesData act, string activityId)
    {
        if (!act.ActivityTeams.TryGetValue(activityId, out var team))
        {
            team = new ActivityTeamRecord();
            act.ActivityTeams[activityId] = team;
        }
        return team;
    }

    private static int MergeUnique(List<string> target, IEnumerable<string> items)
    {
        var added = 0;
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item))
                continue;
            if (!target.Contains(item, StringComparer.Ordinal))
            {
                target.Add(item);
                added++;
            }
        }
        return added;
    }

    private static void AddNonEmptyKeys(SortedSet<string> target, IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
                target.Add(key);
        }
    }

    private static List<int> ParseSortedInts(IEnumerable<string> values)
    {
        var result = new List<int>();
        foreach (var value in values)
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
                !result.Contains(parsed))
            {
                result.Add(parsed);
            }
        }
        result.Sort();
        return result;
    }
}
