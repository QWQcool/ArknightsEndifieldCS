using System.Globalization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

public sealed record ActivityScheduleDecision(
    string Id,
    string Name,
    int Type,
    int Stages,
    string TimeId,
    string OpenTime,
    string CloseTime,
    string PopUpPanelId,
    bool IsPermanent,
    bool IsV17,
    bool IsBrokenPrefab,
    bool EffectiveActive,
    string EffectiveReason,
    string Override,
    long StartTimeSec,
    long EndTimeSec);

public static class ActivityScheduleEvaluator
{
    public const string BrokenPrefabPanelId = "ActivityFreeMonthlyPassPopUp";
    public static readonly TimeSpan CnUtcOffset = TimeSpan.FromHours(8);

    // Endfield v1.7 CN schedule window: launched 2026/11/25 07:00 +08:00 (v1.6 closed at 06:00 +08:00) through 2027/01/07 +08:00.
    private static readonly DateTimeOffset V17LaunchCutoffUtc8 = new(2026, 11, 25, 6, 0, 0, CnUtcOffset);
    private static readonly DateTimeOffset V17EndCutoffUtc8 = new(2027, 1, 10, 0, 0, 0, CnUtcOffset);

    private static readonly string[] CnTimestampFormats =
    [
        "yyyy/M/d H:mm:ss",
        "yyyy/MM/dd HH:mm:ss",
        "yyyy-M-d H:mm:ss",
        "yyyy-MM-dd HH:mm:ss"
    ];

    public static bool TryParseCnTimestamp(string? raw, out DateTimeOffset result)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            result = default;
            return false;
        }

        if (DateTime.TryParseExact(
                raw.Trim(),
                CnTimestampFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var dt))
        {
            result = new DateTimeOffset(dt, CnUtcOffset);
            return true;
        }

        result = default;
        return false;
    }

    public static bool IsBlockedBrokenPrefab(
        string activityId,
        AssetManager? assets,
        ActivityConfigData? config)
    {
        if (string.IsNullOrWhiteSpace(activityId))
            return false;

        foreach (var blockedId in ActivityConfigData.DefaultBlockedBrokenPrefabIds)
        {
            if (string.Equals(activityId, blockedId, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (config?.BlockedBrokenPrefabIds is { Count: > 0 })
        {
            foreach (var blockedId in config.BlockedBrokenPrefabIds)
            {
                if (!string.IsNullOrWhiteSpace(blockedId) &&
                    string.Equals(activityId, blockedId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (assets is not null &&
            assets.Extracted.Activities.TryGetValue(activityId, out var actCfg) &&
            string.Equals(actCfg.PopUpPanelId, BrokenPrefabPanelId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static bool IsForceDisabled(string activityId, ActivityConfigData? config) =>
        !string.IsNullOrWhiteSpace(activityId) &&
        config?.ForceDisabledIds is { Count: > 0 } &&
        config.ForceDisabledIds.Contains(activityId, StringComparer.Ordinal);

    public static bool IsForceEnabled(string activityId, ActivityConfigData? config) =>
        !string.IsNullOrWhiteSpace(activityId) &&
        config?.ForceEnabledIds is { Count: > 0 } &&
        config.ForceEnabledIds.Contains(activityId, StringComparer.Ordinal);

    public static (long StartTimeSec, long EndTimeSec) ResolveActivityWindow(
        string activityId,
        AssetManager? assets,
        DateTimeOffset nowUtc,
        ActivityConfigData? configOverride = null)
    {
        var cfg = configOverride ?? assets?.ActivityConfig ?? new ActivityConfigData();
        var mockDays = Math.Clamp(cfg.MockDurationDays <= 0 ? 30 : cfg.MockDurationDays, 1, 3650);
        var nowSec = nowUtc.ToUnixTimeSeconds();

        if (assets is not null &&
            assets.Extracted.Activities.TryGetValue(activityId, out var actCfg) &&
            !string.IsNullOrWhiteSpace(actCfg.TimeId) &&
            assets.Extracted.TimeRanges.TryGetValue(actCfg.TimeId, out var tr) &&
            tr.TimeRangeList is { Count: > 0 })
        {
            var cn = tr.TimeRangeList[0];
            var openStr = cn.OpenTime?.Trim() ?? "";
            var closeStr = cn.CloseTime?.Trim() ?? "";
            var hasOpen = TryParseCnTimestamp(openStr, out var openDt);
            var hasClose = TryParseCnTimestamp(closeStr, out var closeDt);

            if (string.IsNullOrEmpty(closeStr))
            {
                var startSec = hasOpen ? openDt.ToUnixTimeSeconds() : nowSec - 86_400L * 30;
                return (startSec, nowSec + 86_400L * 365);
            }

            if (hasClose && closeDt > nowUtc)
            {
                var startSec = hasOpen && openDt <= nowUtc ? openDt.ToUnixTimeSeconds() : nowSec - 86_400L;
                return (startSec, closeDt.ToUnixTimeSeconds());
            }
        }

        return (nowSec - 86_400L, nowSec + 86_400L * mockDays);
    }

    public static ActivityScheduleDecision EvaluateCheckIn(
        string activityId,
        AssetManager assets,
        ActivityConfigData config,
        DateTimeOffset nowUtc)
    {
        assets.Extracted.Activities.TryGetValue(activityId, out var actCfg);
        assets.Extracted.CheckInRewards.TryGetValue(activityId, out var checkInTable);

        var type = actCfg is { Type: > 0 } ? actCfg.Type : WorldEnergySettlementAndProfileHandlers.ActivityTypeCheckin;
        var name = actCfg?.Name?.Text ?? "";
        var stages = checkInTable?.StageList?.Count ?? 0;
        var timeId = actCfg?.TimeId ?? "";
        var popUpPanelId = actCfg?.PopUpPanelId ?? "";

        TimeRangeWindow? cnWindow = null;
        if (!string.IsNullOrWhiteSpace(timeId) &&
            assets.Extracted.TimeRanges.TryGetValue(timeId, out var tr) &&
            tr.TimeRangeList is { Count: > 0 })
        {
            cnWindow = tr.TimeRangeList[0];
        }

        var openStr = cnWindow?.OpenTime?.Trim() ?? "";
        var closeStr = cnWindow?.CloseTime?.Trim() ?? "";
        var hasOpen = TryParseCnTimestamp(openStr, out var openDt);
        var hasClose = TryParseCnTimestamp(closeStr, out var closeDt);

        var nowUtc8 = nowUtc.ToOffset(CnUtcOffset);
        var nowSec = nowUtc.ToUnixTimeSeconds();
        var mockDays = Math.Clamp(config.MockDurationDays <= 0 ? 30 : config.MockDurationDays, 1, 3650);
        var mockStart = nowSec - 86_400L;
        var mockEnd = nowSec + 86_400L * mockDays;

        var isBrokenPrefab = IsBlockedBrokenPrefab(activityId, assets, config);
        var isForceDisabled = IsForceDisabled(activityId, config);
        var isForceEnabled = IsForceEnabled(activityId, config);
        var overrideState = isForceDisabled
            ? "force_disabled"
            : (isForceEnabled ? "force_enabled" : "auto");

        if (isBrokenPrefab)
        {
            return new ActivityScheduleDecision(
                Id: activityId,
                Name: name,
                Type: type,
                Stages: stages,
                TimeId: timeId,
                OpenTime: openStr,
                CloseTime: closeStr,
                PopUpPanelId: popUpPanelId,
                IsPermanent: false,
                IsV17: false,
                IsBrokenPrefab: true,
                EffectiveActive: false,
                EffectiveReason: "broken_prefab",
                Override: overrideState,
                StartTimeSec: mockStart,
                EndTimeSec: mockEnd);
        }

        if (type == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew)
        {
            var (refStart, refEnd) = ResolveActivityWindow(activityId, assets, nowUtc, config);
            return new ActivityScheduleDecision(
                Id: activityId,
                Name: name,
                Type: type,
                Stages: stages,
                TimeId: timeId,
                OpenTime: openStr,
                CloseTime: closeStr,
                PopUpPanelId: popUpPanelId,
                IsPermanent: false,
                IsV17: false,
                IsBrokenPrefab: false,
                EffectiveActive: false,
                EffectiveReason: "reflow_inactive",
                Override: overrideState,
                StartTimeSec: refStart,
                EndTimeSec: refEnd);
        }

        var isPermanent = cnWindow is not null &&
                          string.IsNullOrEmpty(closeStr) &&
                          (string.IsNullOrEmpty(openStr) || (hasOpen && openDt <= nowUtc8));

        var isV17 = !isPermanent &&
                    (timeId.Contains("1_7", StringComparison.OrdinalIgnoreCase) ||
                     activityId.Contains("v1d7", StringComparison.OrdinalIgnoreCase) ||
                     activityId.Contains("sweetpie", StringComparison.OrdinalIgnoreCase) ||
                     (hasClose && closeDt > V17LaunchCutoffUtc8 && (!hasOpen || openDt <= V17EndCutoffUtc8)));

        var realTimedActive = !isPermanent &&
                              hasClose &&
                              nowUtc <= closeDt &&
                              (!hasOpen || openDt <= nowUtc);
        var realTimedStrictlyOpen = !isPermanent &&
                                    hasClose &&
                                    nowUtc < closeDt &&
                                    (!hasOpen || openDt <= nowUtc);

        var permStart = hasOpen ? openDt.ToUnixTimeSeconds() : nowSec - 86_400L * 30;
        var permEnd = nowSec + 86_400L * 365;

        if (isForceDisabled)
        {
            return new ActivityScheduleDecision(
                activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                isPermanent, isV17, false,
                EffectiveActive: false, EffectiveReason: "force_disabled", Override: overrideState,
                StartTimeSec: mockStart, EndTimeSec: mockEnd);
        }

        if (isForceEnabled)
        {
            long startSec;
            long endSec;
            if (realTimedStrictlyOpen)
            {
                startSec = hasOpen ? openDt.ToUnixTimeSeconds() : mockStart;
                endSec = closeDt.ToUnixTimeSeconds();
            }
            else if (isPermanent)
            {
                startSec = permStart;
                endSec = permEnd;
            }
            else
            {
                startSec = mockStart;
                endSec = mockEnd;
            }

            return new ActivityScheduleDecision(
                activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                isPermanent, isV17, false,
                EffectiveActive: true, EffectiveReason: "force_enabled", Override: overrideState,
                StartTimeSec: startSec, EndTimeSec: endSec);
        }

        if (config.DisableCheckinPopups && type == WorldEnergySettlementAndProfileHandlers.ActivityTypeCheckin)
        {
            return new ActivityScheduleDecision(
                activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                isPermanent, isV17, false,
                EffectiveActive: false, EffectiveReason: "popups_disabled", Override: overrideState,
                StartTimeSec: mockStart, EndTimeSec: mockEnd);
        }

        var mode = ActivityConfigData.NormalizeMode(config.Mode);
        switch (mode)
        {
            case ActivityConfigData.ModeVersion17:
                if (isPermanent)
                {
                    return new ActivityScheduleDecision(
                        activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                        isPermanent, isV17, false,
                        EffectiveActive: true, EffectiveReason: "permanent", Override: overrideState,
                        StartTimeSec: permStart, EndTimeSec: permEnd);
                }

                if (isV17)
                {
                    var startSec = realTimedStrictlyOpen && hasOpen ? openDt.ToUnixTimeSeconds() : mockStart;
                    var endSec = realTimedStrictlyOpen ? closeDt.ToUnixTimeSeconds() : mockEnd;
                    return new ActivityScheduleDecision(
                        activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                        isPermanent, isV17, false,
                        EffectiveActive: true, EffectiveReason: "version_1_7", Override: overrideState,
                        StartTimeSec: startSec, EndTimeSec: endSec);
                }

                return new ActivityScheduleDecision(
                    activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                    isPermanent, isV17, false,
                    EffectiveActive: false, EffectiveReason: "expired", Override: overrideState,
                    StartTimeSec: mockStart, EndTimeSec: mockEnd);

            case ActivityConfigData.ModeCustom:
                return new ActivityScheduleDecision(
                    activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                    isPermanent, isV17, false,
                    EffectiveActive: false, EffectiveReason: "custom_excluded", Override: overrideState,
                    StartTimeSec: mockStart, EndTimeSec: mockEnd);

            case ActivityConfigData.ModeOfficial:
            default:
                if (isPermanent)
                {
                    return new ActivityScheduleDecision(
                        activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                        isPermanent, isV17, false,
                        EffectiveActive: true, EffectiveReason: "permanent", Override: overrideState,
                        StartTimeSec: permStart, EndTimeSec: permEnd);
                }

                if (realTimedActive)
                {
                    return new ActivityScheduleDecision(
                        activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                        isPermanent, isV17, false,
                        EffectiveActive: true, EffectiveReason: "official_active", Override: overrideState,
                        StartTimeSec: hasOpen ? openDt.ToUnixTimeSeconds() : mockStart,
                        EndTimeSec: closeDt.ToUnixTimeSeconds());
                }

                return new ActivityScheduleDecision(
                    activityId, name, type, stages, timeId, openStr, closeStr, popUpPanelId,
                    isPermanent, isV17, false,
                    EffectiveActive: false, EffectiveReason: "expired", Override: overrideState,
                    StartTimeSec: mockStart, EndTimeSec: mockEnd);
        }
    }

    public static IReadOnlyList<ActivityScheduleDecision> EvaluateAllCheckIns(
        AssetManager assets,
        ActivityConfigData config,
        DateTimeOffset nowUtc)
    {
        return assets.Extracted.CheckInRewards.Keys
            .Select(id => EvaluateCheckIn(id, assets, config, nowUtc))
            .OrderBy(a => a.EffectiveActive ? 0 : 1)
            .ThenBy(a => a.IsPermanent ? 0 : 1)
            .ThenBy(a => a.IsV17 ? 0 : 1)
            .ThenBy(a => a.IsBrokenPrefab ? 2 : (a.Type == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew ? 1 : 0))
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList();
    }
}

/// <summary>
/// Block 2B: World Energy Points (3), Settlement (2), Domain Development (2), PRTS (4),
/// Achieve (1), CheckIn/Calendar (2), CS_TAKE_* (5), and Birthday (2) — 21 handlers total.
/// </summary>
public sealed class WorldEnergySettlementAndProfileHandlers
{
    public const int ActivityTypeBasic = 1;
    public const int ActivityTypeCheckin = 2;
    public const int ActivityTypeCalendarCheckin = 28;
    public const int ActivityTypeReflowNew = 42;
    public const int ActivityStatusInProgress = 2;

    private const int BitsetPrtsCollectRead = 8;
    private const int BitsetPrtsCollectUnread = 9;
    private const int BitsetPrtsRichContentRead = 10;
    private const int BitsetPrtsTerminalRead = 11;
    private const int BitsetPrtsInvestigateFinished = 34;

    private const string DailyActivationItemId = "item_daily_activation";
    private const string DefaultDomainDevVersion = "v0d8d0";
    private const string DefaultFallbackGemItemId = "item_gem_rarity_5";
    private const string DefaultFallbackDomainGoldItemId = "item_domain_tundra_coupon";
    private const long DefaultSettlementRemainMoney = 999_999L;

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly ILogger<WorldEnergySettlementAndProfileHandlers> _logger;

    public WorldEnergySettlementAndProfileHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        ILogger<WorldEnergySettlementAndProfileHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Builders (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static IEnumerable<SCD_GAME_MECHANICS_GROUP_RECORD> BuildGameGroupRecords(
        PlayerSaveData player,
        AssetManager assets)
    {
        var groupIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in assets.Extracted.WorldEnergyPointGroups.Keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
                groupIds.Add(key);
        }
        foreach (var key in player.WorldPois.WorldEnergyGroups.Keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
                groupIds.Add(key);
        }

        foreach (var groupId in groupIds.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (player.WorldPois.WorldEnergyGroups.TryGetValue(groupId, out var rec))
            {
                yield return BuildGroupRecordProto(rec);
            }
            else
            {
                yield return new SCD_GAME_MECHANICS_GROUP_RECORD
                {
                    GameGroupId = groupId,
                    WorldEnergyPoint = new GAME_MECHANICS_WORLD_ENERGY_POINT_GROUP_RECORD()
                };
            }
        }
    }

    public static SC_SETTLEMENT_SYNC_ALL BuildSettlementSyncMessage(
        PlayerSaveData player,
        AssetManager assets)
    {
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);
        var defaultLevel = isStory ? 1 : 4;
        var msg = new SC_SETTLEMENT_SYNC_ALL { LastTickTime = nowSec };

        var settlementIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in assets.Extracted.Settlements.Keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
                settlementIds.Add(key);
        }
        foreach (var key in player.WorldPois.Settlements.Keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
                settlementIds.Add(key);
        }

        foreach (var settlementId in settlementIds.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (player.WorldPois.Settlements.TryGetValue(settlementId, out var rec))
            {
                msg.Settlements.Add(ToSettlementProto(rec, assets));
            }
            else
            {
                msg.Settlements.Add(new SETTLEMENT
                {
                    SettlementId = settlementId,
                    Level = defaultLevel,
                    Exp = 0,
                    OfficerCharTemplateId = "",
                    UnlockTs = nowSec,
                    RemainMoney = DefaultSettlementRemainMoney
                });
            }
        }

        return msg;
    }

    public static SC_DOMAIN_DEVELOPMENT_SYSTEM_SYNC BuildDomainDevSyncMessage(
        PlayerSaveData player,
        AssetManager assets)
    {
        var msg = new SC_DOMAIN_DEVELOPMENT_SYSTEM_SYNC();
        foreach (var chapterId in assets.Domains.Keys)
        {
            var level = player.DomainDevLevels.TryGetValue(chapterId, out var lv) && lv > 0 ? lv : 1u;
            var exp = player.WorldPois.DomainDevExps.GetValueOrDefault(chapterId, 0UL);
            var rewardedLevel = player.WorldPois.DomainDevRewardedLevels.GetValueOrDefault(chapterId, 0UL);
            var version = player.WorldPois.DomainDevReadVersions.GetValueOrDefault(chapterId, "");

            msg.Domains.Add(new DOMAIN_DEVELOPMENT
            {
                ChapterId = chapterId,
                DevDegree = new DOMAIN_DEVELOPMENT_DEGREE
                {
                    Exp = exp,
                    Level = level,
                    RewardedLevel = rewardedLevel
                },
                Version = version
            });
        }

        return msg;
    }

    public static SC_ACHIEVE_SYNC BuildAchieveSyncMessage(PlayerSaveData player)
    {
        var displayInfo = new SCD_ACHIEVE_DISPLAY_INFO();
        foreach (var (slot, achieveId) in player.ProfileExtras.AchieveDisplay)
            displayInfo.Display[slot] = achieveId;
        if (player.ProfileExtras.AchieveDisplayDepot.Count > 0)
            displayInfo.DisplayDepot.AddRange(player.ProfileExtras.AchieveDisplayDepot);

        return new SC_ACHIEVE_SYNC
        {
            AchieveDisplayInfo = displayInfo
        };
    }

    public static SC_BIRTHDAY_SYNC BuildBirthdaySyncMessage(PlayerSaveData player) => new()
    {
        MonthOfBirthday = player.ProfileExtras.BirthdayMonth,
        DayOfBirthday = player.ProfileExtras.BirthdayDay,
        IsVisible = player.ProfileExtras.BirthdayVisible
    };

    public static SC_ACTIVITY_SYNC BuildActivitySyncMessage(
        PlayerSaveData player,
        AssetManager assets) =>
        BuildActivitySyncMessage(player, assets, DateTimeOffset.UtcNow);

    public static SC_ACTIVITY_SYNC BuildActivitySyncMessage(
        PlayerSaveData player,
        AssetManager assets,
        DateTimeOffset nowUtc)
    {
        var config = assets.ActivityConfig;
        var todayUtc = nowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var extras = player.ProfileExtras;
        var msg = new SC_ACTIVITY_SYNC();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        var evaluatedCheckInIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (activityId, table) in assets.Extracted.CheckInRewards.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            evaluatedCheckInIds.Add(activityId);

            if (ActivityScheduleEvaluator.IsBlockedBrokenPrefab(activityId, assets, config))
                continue;

            var activityType = assets.Extracted.Activities.TryGetValue(activityId, out var actCfg) && actCfg.Type > 0
                ? actCfg.Type
                : ActivityTypeCheckin;

            if (activityType == ActivityTypeReflowNew)
            {
                if (ActivityScheduleEvaluator.IsForceDisabled(activityId, config))
                    continue;
                if (!HasActiveReflowState(player, activityId))
                    continue;

                var (refStartTs, refEndTs) = ActivityScheduleEvaluator.ResolveActivityWindow(activityId, assets, nowUtc, config);
                emitted.Add(activityId);
                var info = new ACTIVITY_INFO
                {
                    IsEnable = true,
                    Id = activityId,
                    StartTime = refStartTs,
                    EndTime = refEndTs,
                    Typ = ActivityTypeReflowNew,
                    Status = ActivityStatusInProgress,
                    Data = new ACTIVITY_INFO_SPECIFIED
                    {
                        ReflowNew = new ACTIVITY_INFO_SPECIFIED_REFLOW_NEW
                        {
                            StartTime = refStartTs,
                            EndTime = refEndTs,
                            Checkin = BuildCheckinPayload(extras, activityId, table.StageList?.Count ?? 0, todayUtc)
                        }
                    }
                };
                AttachMilestonesIfAny(info, extras, activityId);
                msg.Info.Add(info);
                continue;
            }

            var decision = ActivityScheduleEvaluator.EvaluateCheckIn(activityId, assets, config, nowUtc);
            if (!decision.EffectiveActive)
                continue;

            if (activityType == ActivityTypeCalendarCheckin)
            {
                emitted.Add(activityId);
                var lastDay = extras.CalendarCheckInLastDay.GetValueOrDefault(activityId, "");
                var info = new ACTIVITY_INFO
                {
                    IsEnable = true,
                    Id = activityId,
                    StartTime = decision.StartTimeSec,
                    EndTime = decision.EndTimeSec,
                    Typ = ActivityTypeCalendarCheckin,
                    Status = ActivityStatusInProgress,
                    Data = new ACTIVITY_INFO_SPECIFIED
                    {
                        CalendarCheckin = new ACTIVITY_INFO_SPECIFIED_CALENDAR_CHECKIN
                        {
                            CurDayRewarded = string.Equals(lastDay, todayUtc, StringComparison.Ordinal),
                            RewardCnt = extras.CalendarCheckInCounts.GetValueOrDefault(activityId, 0)
                        }
                    }
                };
                AttachMilestonesIfAny(info, extras, activityId);
                msg.Info.Add(info);
                continue;
            }

            emitted.Add(activityId);
            var checkinInfo = new ACTIVITY_INFO
            {
                IsEnable = true,
                Id = activityId,
                StartTime = decision.StartTimeSec,
                EndTime = decision.EndTimeSec,
                Typ = activityType,
                Status = ActivityStatusInProgress,
                Data = new ACTIVITY_INFO_SPECIFIED
                {
                    Checkin = BuildCheckinPayload(extras, activityId, table.StageList?.Count ?? 0, todayUtc)
                }
            };
            AttachMilestonesIfAny(checkinInfo, extras, activityId);
            msg.Info.Add(checkinInfo);
        }

        foreach (var (activityId, count) in extras.CalendarCheckInCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (emitted.Contains(activityId))
                continue;
            if (ActivityScheduleEvaluator.IsBlockedBrokenPrefab(activityId, assets, config))
                continue;
            if (ActivityScheduleEvaluator.IsForceDisabled(activityId, config))
                continue;
            if (evaluatedCheckInIds.Contains(activityId))
                continue;

            var calType = assets.Extracted.Activities.TryGetValue(activityId, out var calCfg) && calCfg.Type > 0
                ? calCfg.Type
                : ActivityTypeCalendarCheckin;
            if (calType == ActivityTypeReflowNew)
                continue;

            emitted.Add(activityId);
            var (calStartTs, calEndTs) = ActivityScheduleEvaluator.ResolveActivityWindow(activityId, assets, nowUtc, config);
            var lastDay = extras.CalendarCheckInLastDay.GetValueOrDefault(activityId, "");
            var info = new ACTIVITY_INFO
            {
                IsEnable = true,
                Id = activityId,
                StartTime = calStartTs,
                EndTime = calEndTs,
                Typ = calType,
                Status = ActivityStatusInProgress,
                Data = new ACTIVITY_INFO_SPECIFIED
                {
                    CalendarCheckin = new ACTIVITY_INFO_SPECIFIED_CALENDAR_CHECKIN
                    {
                        CurDayRewarded = string.Equals(lastDay, todayUtc, StringComparison.Ordinal),
                        RewardCnt = count
                    }
                }
            };
            AttachMilestonesIfAny(info, extras, activityId);
            msg.Info.Add(info);
        }

        foreach (var (activityId, taken) in extras.ActivityTakenMilestones.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (emitted.Contains(activityId))
                continue;
            if (ActivityScheduleEvaluator.IsBlockedBrokenPrefab(activityId, assets, config))
                continue;
            if (ActivityScheduleEvaluator.IsForceDisabled(activityId, config))
                continue;
            if (evaluatedCheckInIds.Contains(activityId))
                continue;

            var msType = assets.Extracted.Activities.TryGetValue(activityId, out var msCfg) && msCfg.Type > 0
                ? msCfg.Type
                : ActivityTypeBasic;
            // Never emit a ReflowNew activity (Typ=42) without an explicit active reflow payload.
            if (msType == ActivityTypeReflowNew)
                continue;

            emitted.Add(activityId);
            var (msStartTs, msEndTs) = ActivityScheduleEvaluator.ResolveActivityWindow(activityId, assets, nowUtc, config);
            var info = new ACTIVITY_INFO
            {
                IsEnable = true,
                Id = activityId,
                StartTime = msStartTs,
                EndTime = msEndTs,
                Typ = msType,
                Status = ActivityStatusInProgress,
                Milestone = new ACTIVITY_INFO_MILESTONE()
            };
            info.Milestone.TakenMilestoneIdSet.AddRange(taken);
            msg.Info.Add(info);
        }

        return msg;
    }

    internal static bool HasActiveReflowState(PlayerSaveData player, string activityId)
    {
        var extras = player.ProfileExtras;
        var act = player.GameplayModes.Activities;
        return (extras.CheckInRewardDays.TryGetValue(activityId, out var reflowDays) && reflowDays.Count > 0) ||
               act.ReflowOneTimeClaimed.Contains(activityId, StringComparer.Ordinal) ||
               (act.TaskMilestoneClaimed.TryGetValue(activityId, out var taskMs) && taskMs.Count > 0) ||
               act.CompletedQuestionnaires.Any(q => q.StartsWith(activityId + "|", StringComparison.Ordinal));
    }

    internal static int EnsureCheckInLoginDays(
        PlayerProfileExtrasData extras,
        string activityId,
        int stageCount,
        string todayUtc)
    {
        var maxDays = Math.Max(stageCount, 1);
        var claimedMax = extras.CheckInRewardDays.TryGetValue(activityId, out var claimedDays) && claimedDays.Count > 0
            ? (int)claimedDays.Max()
            : 0;
        var current = extras.CheckInLoginDays.GetValueOrDefault(activityId, 0);
        var lastDate = extras.CheckInLastLoginDateUtc.GetValueOrDefault(activityId, "");
        if (!string.Equals(lastDate, todayUtc, StringComparison.Ordinal))
        {
            current = Math.Clamp(Math.Max(current + 1, Math.Max(1, claimedMax)), 1, maxDays);
            extras.CheckInLoginDays[activityId] = current;
            extras.CheckInLastLoginDateUtc[activityId] = todayUtc;
        }
        else
        {
            current = Math.Clamp(Math.Max(current, Math.Max(1, claimedMax)), 1, maxDays);
            extras.CheckInLoginDays[activityId] = current;
        }
        return current;
    }

    private static ACTIVITY_INFO_SPECIFIED_CHECKIN BuildCheckinPayload(
        PlayerProfileExtrasData extras,
        string activityId,
        int stageCount,
        string todayUtc)
    {
        var checkin = new ACTIVITY_INFO_SPECIFIED_CHECKIN
        {
            LoginDays = EnsureCheckInLoginDays(extras, activityId, stageCount, todayUtc)
        };
        if (extras.CheckInRewardDays.TryGetValue(activityId, out var claimedDays))
        {
            foreach (var day in claimedDays.OrderBy(d => d))
                checkin.RewardDays.Add(day);
        }
        return checkin;
    }

    public static void PopulateAdventureBookSync(SC_ADVENTURE_BOOK_SYNC msg, PlayerSaveData player)
    {
        var adv = player.Adventure;
        if (msg.AdventureBookStage <= 0)
            msg.AdventureBookStage = adv.AdventureBookStage > 0 ? adv.AdventureBookStage : 1;

        msg.DailyActivation = adv.DailyActivation;
        msg.DailyActivationGatheredRewardIds.Clear();
        msg.DailyActivationGatheredRewardIds.AddRange(adv.DailyActivationGatheredRewardIds.OrderBy(id => id));

        msg.Tasks.Clear();
        foreach (var rec in adv.Tasks.Values.OrderBy(t => t.TaskId, StringComparer.Ordinal))
            msg.Tasks.Add(ToAdventureTaskProto(rec));
    }

    // -------------------------------------------------------------------------
    // World Energy Points (3)
    // -------------------------------------------------------------------------

    public async Task OnWorldEnergyPointReqGroupRewardAsync(
        PlayerSessionContext ctx,
        CS_WORLD_ENERGY_POINT_REQ_GROUP_REWARD req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.GameGroupId))
            return;

        var rec = GetOrAddWorldEnergyGroup(ctx.Player, req.GameGroupId);
        ctx.Assets.Extracted.WorldEnergyPointGroups.TryGetValue(req.GameGroupId, out var groupCfg);

        var gameId = ResolveWorldEnergyPointGameId(groupCfg, rec, ctx.Player.Adventure.WorldLevel);
        WorldEnergyPointEntry? pointCfg = null;
        if (!string.IsNullOrWhiteSpace(gameId))
            ctx.Assets.Extracted.WorldEnergyPoints.TryGetValue(gameId, out pointCfg);

        var mult = Math.Max(1, req.RewardMultiplier);
        var costStamina = pointCfg is not null ? Math.Max(0, pointCfg.CostStamina) * mult : 0;
        var trainer = _trainers.GetOrDefault(ctx.Uid);

        if (!req.WithoutStaminaReward && !trainer.NoItemConsume && costStamina > 0)
        {
            if (!trainer.InfiniteStamina && ctx.Player.Adventure.CurStamina < (uint)costStamina)
            {
                _logger.LogWarning(
                    "UID {Uid}: insufficient stamina ({Cur} < {Cost}) for world energy point '{GroupId}'/'{GameId}'.",
                    ctx.Uid,
                    ctx.Player.Adventure.CurStamina,
                    costStamina,
                    req.GameGroupId,
                    gameId);
                return;
            }

            await _inventory.ModifyStaminaAsync(ctx.Player, ctx, -costStamina, ct);
        }

        if (pointCfg?.RegularItemIds is { Count: > 0 } itemIds)
        {
            var counts = pointCfg.RegularItemCount;
            for (var i = 0; i < itemIds.Count; i++)
            {
                var itemId = itemIds[i];
                if (string.IsNullOrWhiteSpace(itemId))
                    continue;
                var baseCount = counts is not null && i < counts.Count ? counts[i] : 1;
                if (baseCount <= 0)
                    continue;
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, (long)baseCount * mult, ct);
            }
        }

        if (groupCfg is not null &&
            !string.IsNullOrWhiteSpace(groupCfg.FirstPassRewardId) &&
            !rec.RewardedTypes.Contains(1))
        {
            await GrantRewardByIdAsync(ctx, groupCfg.FirstPassRewardId, 1, ct);
            rec.RewardedTypes.Add(1);
        }

        var gemItemId = pointCfg?.ProbGemItemIds?.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id))
                        ?? DefaultFallbackGemItemId;
        var gemTerms = BuildSelectedGemTerms(rec.SelectTerms, ctx.Assets);
        var gemDomainId = ResolveGemDomainId(pointCfg?.LevelId, ctx.Player.Factory.CurrentChapterId, ctx.Assets);
        await _inventory.GrantGemAsync(ctx.Player, ctx, ctx.Assets, gemItemId, gemDomainId, gemTerms, ct);

        rec.UnreceivedRewardGameId = "";
        rec.LastEnterTs = PlayerSessionContext.ServerTimeSec();

        await ctx.SendAsync(new SC_WORLD_ENERGY_POINT_REQ_GROUP_REWARD
        {
            GameId = gameId,
            RewardMultiplier = mult,
            WithoutStaminaReward = req.WithoutStaminaReward,
            UseStaminaReduce = req.UseStaminaReduce
        }, ct);

        await SendGroupRecordModifyAsync(ctx, rec, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWorldEnergyPointSetTermsAsync(
        PlayerSessionContext ctx,
        CS_WORLD_ENERGY_POINT_SET_TERMS req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.GameGroupId))
            return;

        var rec = GetOrAddWorldEnergyGroup(ctx.Player, req.GameGroupId);
        rec.SelectTerms = req.Terms
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        await SendGroupRecordModifyAsync(ctx, rec, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnWorldEnergyPointAbandonGroupRewardAsync(
        PlayerSessionContext ctx,
        CS_WORLD_ENERGY_POINT_ABANDON_GROUP_REWARD req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.GameGroupId))
            return;

        var rec = GetOrAddWorldEnergyGroup(ctx.Player, req.GameGroupId);
        rec.UnreceivedRewardGameId = "";

        await SendGroupRecordModifyAsync(ctx, rec, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Settlement (2)
    // -------------------------------------------------------------------------

    public async Task OnSettlementSetOfficerAsync(
        PlayerSessionContext ctx,
        CS_SETTLEMENT_SET_OFFICER req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.SettlementId))
            return;

        var target = GetOrAddSettlement(ctx.Player, req.SettlementId);
        var officerNumId = 0;
        if (!string.IsNullOrWhiteSpace(req.OfficerTemplateId) &&
            ctx.Assets.CharStrToNum.TryGetValue(req.OfficerTemplateId, out var mappedNumId))
        {
            officerNumId = mappedNumId;
        }

        var modified = new List<SettlementRecord>();
        if (officerNumId != 0)
        {
            foreach (var other in ctx.Player.WorldPois.Settlements.Values)
            {
                if (!string.Equals(other.SettlementId, req.SettlementId, StringComparison.Ordinal) &&
                    other.OfficerCharTemplateId == officerNumId)
                {
                    other.OfficerCharTemplateId = 0;
                    modified.Add(other);
                }
            }
        }

        target.OfficerCharTemplateId = officerNumId;
        modified.Add(target);

        await ctx.SendAsync(new SC_SETTLEMENT_SET_OFFICER
        {
            SettlementId = req.SettlementId,
            OfficerTemplateId = officerNumId != 0 ? req.OfficerTemplateId : ""
        }, ct);

        var syncMod = new SC_SETTLEMENT_SYNC_MODIFY
        {
            LastTickTime = PlayerSessionContext.ServerTimeSec()
        };
        foreach (var rec in modified)
            syncMod.SettlementsModify.Add(ToSettlementProto(rec, ctx.Assets));
        await ctx.SendAsync(syncMod, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnSettlementSellItemAsync(
        PlayerSessionContext ctx,
        CS_SETTLEMENT_SELL_ITEM req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.SettlementId) || string.IsNullOrWhiteSpace(req.ItemId))
            return;

        var expectCount = Math.Max(0, req.Count);
        var rec = GetOrAddSettlement(ctx.Player, req.SettlementId);
        ctx.Assets.Extracted.Settlements.TryGetValue(req.SettlementId, out var stmMeta);

        var domainId = !string.IsNullOrWhiteSpace(stmMeta?.DomainId)
            ? stmMeta.DomainId
            : ctx.Player.Factory.CurrentChapterId;
        var goldItemId = ctx.Assets.Domains.TryGetValue(domainId, out var domainCfg) &&
                         !string.IsNullOrWhiteSpace(domainCfg.DomainGoldItemId)
            ? domainCfg.DomainGoldItemId
            : DefaultFallbackDomainGoldItemId;

        var rewardMoneyPerItem = 10;
        var expPerItem = 10;
        var lvKey = rec.Level.ToString(CultureInfo.InvariantCulture);
        if (stmMeta?.SettlementLevelMap is not null &&
            stmMeta.SettlementLevelMap.TryGetValue(lvKey, out var lvCfg) &&
            lvCfg.SettlementTradeItemMap is not null &&
            lvCfg.SettlementTradeItemMap.TryGetValue(req.ItemId, out var tradeCfg))
        {
            rewardMoneyPerItem = tradeCfg.RewardMoneyCount > 0 ? tradeCfg.RewardMoneyCount : 10;
            expPerItem = tradeCfg.StmExp > 0 ? tradeCfg.StmExp : 10;
        }

        int realSellCount;
        if (expectCount == 0)
        {
            realSellCount = 0;
        }
        else if (_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
        {
            realSellCount = expectCount;
        }
        else
        {
            var facAvail = _inventory.GetFactoryDepotCount(ctx.Player, domainId, req.ItemId);
            var takeFromFac = Math.Min(expectCount, facAvail);
            if (takeFromFac > 0)
                await _inventory.AddFactoryDepotItemAsync(ctx.Player, ctx, domainId, req.ItemId, -takeFromFac, ct);

            var remaining = expectCount - takeFromFac;
            var bagAvail = remaining > 0
                ? _inventory.GetItemCount(ctx.Player, req.ItemId, InventoryService.DefaultStackableDepotType)
                : 0;
            var takeFromBag = Math.Min(remaining, bagAvail);
            if (takeFromBag > 0)
            {
                await _inventory.AddStackableItemAsync(
                    ctx.Player, ctx, req.ItemId, -takeFromBag, InventoryService.DefaultStackableDepotType, ct);
            }

            realSellCount = takeFromFac + takeFromBag;
        }

        var totalMoney = (long)rewardMoneyPerItem * realSellCount;
        var totalExp = (long)expPerItem * realSellCount;

        if (realSellCount > 0)
        {
            await _inventory.AddMoneyAsync(ctx.Player, ctx, goldItemId, totalMoney, ct);

            rec.Exp += totalExp;
            while (stmMeta?.SettlementLevelMap is not null &&
                   stmMeta.SettlementLevelMap.TryGetValue(rec.Level.ToString(CultureInfo.InvariantCulture), out var curLv) &&
                   !curLv.IsFinalMaxLevel &&
                   curLv.LevelUpExp > 0 &&
                   rec.Exp >= curLv.LevelUpExp &&
                   stmMeta.SettlementLevelMap.ContainsKey((rec.Level + 1).ToString(CultureInfo.InvariantCulture)))
            {
                rec.Exp -= curLv.LevelUpExp;
                rec.Level++;
            }

            rec.RemainMoney = Math.Max(0L, rec.RemainMoney - totalMoney);
        }

        var sellResp = new SC_SETTLEMENT_SELL_ITEM
        {
            SettlementId = req.SettlementId,
            SellItemId = req.ItemId,
            ExpectSellCount = expectCount,
            RealSellCount = realSellCount
        };
        if (totalMoney > 0)
            sellResp.RewardBase[goldItemId] = totalMoney;
        await ctx.SendAsync(sellResp, ct);

        var syncMod = new SC_SETTLEMENT_SYNC_MODIFY
        {
            LastTickTime = PlayerSessionContext.ServerTimeSec()
        };
        syncMod.SettlementsModify.Add(ToSettlementProto(rec, ctx.Assets));
        await ctx.SendAsync(syncMod, ct);

        var remainSync = new SC_SETTLEMENT_REMAIN_MONEY_SYNC();
        remainSync.RemainMoney[rec.SettlementId] = rec.RemainMoney;
        await ctx.SendAsync(remainSync, ct);

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Domain Development (2)
    // -------------------------------------------------------------------------

    public async Task OnDomainDevReadVersionInfoAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEVELOPMENT_READ_VERSION_INFO req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ChapterId))
            return;

        ctx.Player.WorldPois.DomainDevReadVersions[req.ChapterId] = DefaultDomainDevVersion;

        var msg = new SC_DOMAIN_DEVELOPMENT_READ_VERSION_INFO_MODIFY();
        msg.Data.Add(new SCD_DOMAIN_DEVELOPMENT_READ_VERSION_INFO_MODIFY
        {
            DataType = DOMAIN_DEVELOPMENT_READ_VERSION_TYPE.DomainDevSystem,
            ChapterId = req.ChapterId,
            Version = DefaultDomainDevVersion
        });
        await ctx.SendAsync(msg, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDomainDevTakeRewardAsync(
        PlayerSessionContext ctx,
        CS_DOMAIN_DEVELOPMENT_TAKE_REWARD req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ChapterId))
            return;

        var currentLevel = ctx.Player.DomainDevLevels.TryGetValue(req.ChapterId, out var lv) && lv > 0
            ? (ulong)lv
            : 1UL;
        var oldRewarded = ctx.Player.WorldPois.DomainDevRewardedLevels.GetValueOrDefault(req.ChapterId, 0UL);
        var target = Math.Min(req.RewardedLevel, currentLevel);

        if (target > oldRewarded &&
            ctx.Assets.Domains.TryGetValue(req.ChapterId, out var domainCfg) &&
            domainCfg.DomainDevelopmentLevel is { Count: > 0 } devLevels)
        {
            var byLevel = new Dictionary<int, DomainDevelopmentLevelEntry>(devLevels.Count);
            foreach (var entry in devLevels)
                byLevel[(int)entry.DomainDevelopmentLevel] = entry;

            for (var level = (int)oldRewarded + 1; level <= (int)target; level++)
            {
                if (byLevel.TryGetValue(level, out var entry) && !string.IsNullOrWhiteSpace(entry.RewardId))
                    await GrantRewardByIdAsync(ctx, entry.RewardId, 1, ct);
            }
        }

        var updatedRewarded = Math.Max(oldRewarded, target);
        ctx.Player.WorldPois.DomainDevRewardedLevels[req.ChapterId] = updatedRewarded;

        await ctx.SendAsync(new SC_DOMAIN_DEVELOPMENT_REWARDED_LEVEL_MODIFY
        {
            ChapterId = req.ChapterId,
            RewardedLevel = updatedRewarded
        }, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // PRTS (4)
    // -------------------------------------------------------------------------

    public async Task OnPrtsMarkReadAsync(
        PlayerSessionContext ctx,
        CS_PRTS_MARK_READ req,
        CancellationToken ct)
    {
        if (TryLookupStrBit(ctx.Assets, "prts_collect_id", req.PrtsId, out var bit))
        {
            RemoveBit(ctx.Player.Bitset, BitsetPrtsCollectUnread, bit);
            AddBit(ctx.Player.Bitset, BitsetPrtsCollectRead, bit);

            await ctx.SendAsync(new SC_BITSET_REMOVE
            {
                Type = BitsetPrtsCollectUnread,
                Source = 0,
                Value = { (uint)bit }
            }, ct);
            await ctx.SendAsync(new SC_BITSET_ADD
            {
                Type = BitsetPrtsCollectRead,
                Source = 0,
                Value = { (uint)bit }
            }, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnPrtsMarkTerminalReadAsync(
        PlayerSessionContext ctx,
        CS_PRTS_MARK_TERMINAL_READ req,
        CancellationToken ct)
    {
        if (TryLookupStrBit(ctx.Assets, "prts_terminal_content_id", req.TerminalContentId, out var bit))
        {
            AddBit(ctx.Player.Bitset, BitsetPrtsTerminalRead, bit);
            await ctx.SendAsync(new SC_BITSET_ADD
            {
                Type = BitsetPrtsTerminalRead,
                Source = 0,
                Value = { (uint)bit }
            }, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnPrtsRichContentReadAsync(
        PlayerSessionContext ctx,
        CS_PRTS_RICH_CONTENT_READ req,
        CancellationToken ct)
    {
        if (TryLookupStrBit(ctx.Assets, "prts_first_lv_id", req.Id, out var bit))
        {
            AddBit(ctx.Player.Bitset, BitsetPrtsRichContentRead, bit);
            await ctx.SendAsync(new SC_BITSET_ADD
            {
                Type = BitsetPrtsRichContentRead,
                Source = 0,
                Value = { (uint)bit }
            }, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnPrtsFinishInvestigateAsync(
        PlayerSessionContext ctx,
        CS_PRTS_FINISH_INVESTIGATE req,
        CancellationToken ct)
    {
        if (TryLookupStrBit(ctx.Assets, "prts_investigate_id", req.Id, out var bit))
        {
            AddBit(ctx.Player.Bitset, BitsetPrtsInvestigateFinished, bit);
            await ctx.SendAsync(new SC_BITSET_ADD
            {
                Type = BitsetPrtsInvestigateFinished,
                Source = 0,
                Value = { (uint)bit }
            }, ct);
        }

        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Achieve, CheckIn, Calendar, CS_TAKE_*, Birthday (10)
    // -------------------------------------------------------------------------

    public async Task OnAchieveDisplayInfoChangeAsync(
        PlayerSessionContext ctx,
        CS_ACHIEVE_DISPLAY_INFO_CHANGE req,
        CancellationToken ct)
    {
        var display = new Dictionary<int, int>();
        foreach (var (slot, achieveId) in req.Display)
            display[slot] = achieveId;

        ctx.Player.ProfileExtras.AchieveDisplay = display;
        ctx.Player.ProfileExtras.AchieveDisplayDepot = req.DisplayDepot.Distinct().ToList();

        await ctx.SendAsync(new SC_ACHIEVE_DISPLAY_INFO_CHANGE(), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDailyCheckinAsync(
        PlayerSessionContext ctx,
        CS_DAILY_CHECKIN req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Id))
            return;

        var extras = ctx.Player.ProfileExtras;
        if (!extras.CheckInRewardDays.TryGetValue(req.Id, out var claimedDays))
        {
            claimedDays = [];
            extras.CheckInRewardDays[req.Id] = claimedDays;
        }

        var claimedSet = new HashSet<uint>(claimedDays);
        ctx.Assets.Extracted.CheckInRewards.TryGetValue(req.Id, out var table);
        var stageCount = table?.StageList?.Count ?? 7;
        var todayUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var loginDays = EnsureCheckInLoginDays(extras, req.Id, stageCount, todayUtc);

        foreach (var day in req.Days)
        {
            if (day == 0 || day > (uint)loginDays)
                continue;
            if (claimedSet.Contains(day))
                continue;

            var stage = table?.StageList?.FirstOrDefault(s => s.Day == (int)day);
            if (stage is null)
                continue;

            claimedSet.Add(day);
            claimedDays.Add(day);

            HashSet<string>? rewardBundleIds = null;
            if (!string.IsNullOrWhiteSpace(stage.RewardId))
            {
                if (ctx.Assets.Extracted.Rewards.TryGetValue(stage.RewardId, out var rewardCfg) &&
                    rewardCfg.ItemBundles is { Count: > 0 })
                {
                    rewardBundleIds = rewardCfg.ItemBundles
                        .Select(b => b.Id)
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .ToHashSet(StringComparer.Ordinal);
                }
                await GrantRewardByIdAsync(ctx, stage.RewardId, 1, ct);
            }

            if (!string.IsNullOrWhiteSpace(stage.CharId) &&
                (rewardBundleIds is null || !rewardBundleIds.Contains(stage.CharId)))
            {
                await _inventory.GrantCharacterAsync(ctx.Player, ctx, ctx.Assets, stage.CharId, ct: ct);
            }
            if (!string.IsNullOrWhiteSpace(stage.WeaponId) &&
                (rewardBundleIds is null || !rewardBundleIds.Contains(stage.WeaponId)))
            {
                await _inventory.GrantWeaponAsync(ctx.Player, ctx, ctx.Assets, stage.WeaponId, ct: ct);
            }
        }

        claimedDays.Sort();
        var resp = new SC_DAILY_CHECKIN { Id = req.Id };
        resp.Days.AddRange(claimedDays);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnCalendarCheckinAsync(
        PlayerSessionContext ctx,
        CS_CALENDAR_CHECKIN req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Id))
            return;

        var extras = ctx.Player.ProfileExtras;
        var todayUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (extras.CalendarCheckInLastDay.TryGetValue(req.Id, out var lastDay) &&
            string.Equals(lastDay, todayUtc, StringComparison.Ordinal))
        {
            await ctx.SendAsync(new SC_CALENDAR_CHECKIN { Id = req.Id }, ct);
            return;
        }

        var nextCount = extras.CalendarCheckInCounts.GetValueOrDefault(req.Id, 0) + 1;
        extras.CalendarCheckInCounts[req.Id] = nextCount;
        extras.CalendarCheckInLastDay[req.Id] = todayUtc;

        var grantedFromTable = false;
        if (ctx.Assets.Extracted.CheckInRewards.TryGetValue(req.Id, out var calTable) &&
            calTable.StageList is { Count: > 0 })
        {
            var stage = calTable.StageList.FirstOrDefault(s => s.Day == nextCount)
                        ?? calTable.StageList.FirstOrDefault(s => s.Day == DateTimeOffset.UtcNow.Day);
            if (stage is not null && !string.IsNullOrWhiteSpace(stage.RewardId))
            {
                (grantedFromTable, _) = await GrantRewardByIdAsync(ctx, stage.RewardId, 1, ct);
            }
        }

        if (!grantedFromTable)
        {
            await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_gold", 5000, ct);
            await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_diamond", 50, ct);
        }

        await ctx.SendAsync(new SC_CALENDAR_CHECKIN { Id = req.Id }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnTakeActivityMilestoneRewardAsync(
        PlayerSessionContext ctx,
        CS_TAKE_ACTIVITY_MILESTONE_REWARD req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ActivityId))
            return;

        var extras = ctx.Player.ProfileExtras;
        if (!extras.ActivityTakenMilestones.TryGetValue(req.ActivityId, out var taken))
        {
            taken = [];
            extras.ActivityTakenMilestones[req.ActivityId] = taken;
        }

        if (!string.IsNullOrWhiteSpace(req.MilestoneId) &&
            !taken.Contains(req.MilestoneId, StringComparer.Ordinal))
        {
            taken.Add(req.MilestoneId);
            await _inventory.AddMoneyAsync(ctx.Player, ctx, "item_gold", 5000, ct);
        }

        var resp = new SC_TAKE_ACTIVITY_MILESTONE_REWARD { ActivityId = req.ActivityId };
        resp.TakenMilestoneIdList.AddRange(taken);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnTakeAdventureTaskRewardAsync(
        PlayerSessionContext ctx,
        CS_TAKE_ADVENTURE_TASK_REWARD req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.TaskId))
            return;

        var tasks = ctx.Player.Adventure.Tasks;
        if (!tasks.TryGetValue(req.TaskId, out var rec))
        {
            rec = new AdventureTaskRecord
            {
                TaskId = req.TaskId,
                Progress = 1,
                State = 1
            };
            tasks[req.TaskId] = rec;
        }

        var activationDelta = 0;
        if (rec.State != 3)
        {
            rec.State = 3;
            rec.Progress = Math.Max(1, rec.Progress);
            if (ctx.Assets.Extracted.AdventureTasks.TryGetValue(req.TaskId, out var taskCfg) &&
                !string.IsNullOrWhiteSpace(taskCfg.RewardId))
            {
                (_, activationDelta) = await GrantRewardByIdAsync(ctx, taskCfg.RewardId, 1, ct);
            }
        }

        var taskMod = new SC_ADVENTURE_TASK_MODIFY();
        taskMod.Tasks.Add(ToAdventureTaskProto(rec));
        await ctx.SendAsync(taskMod, ct);

        if (activationDelta > 0)
            await ctx.SendAsync(BuildDailyActivationModifyMessage(ctx.Player), ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnTakeAllAdventureTaskRewardAsync(
        PlayerSessionContext ctx,
        CS_TAKE_ALL_ADVENTURE_TASK_REWARD req,
        CancellationToken ct)
    {
        var taskMod = new SC_ADVENTURE_TASK_MODIFY();
        var totalActivationDelta = 0;

        foreach (var rec in ctx.Player.Adventure.Tasks.Values.OrderBy(t => t.TaskId, StringComparer.Ordinal))
        {
            if (rec.State == 3)
                continue;

            ctx.Assets.Extracted.AdventureTasks.TryGetValue(rec.TaskId, out var taskCfg);
            if (req.TaskType != 0 && (taskCfg is null || taskCfg.TaskType != req.TaskType))
                continue;

            rec.State = 3;
            rec.Progress = Math.Max(1, rec.Progress);
            if (taskCfg is not null && !string.IsNullOrWhiteSpace(taskCfg.RewardId))
            {
                var (_, activationDelta) = await GrantRewardByIdAsync(ctx, taskCfg.RewardId, 1, ct);
                totalActivationDelta += activationDelta;
            }

            taskMod.Tasks.Add(ToAdventureTaskProto(rec));
        }

        await ctx.SendAsync(taskMod, ct);

        if (totalActivationDelta > 0)
            await ctx.SendAsync(BuildDailyActivationModifyMessage(ctx.Player), ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnTakeAllActivationRewardAsync(
        PlayerSessionContext ctx,
        CS_TAKE_ALL_ACTIVATION_REWARD req,
        CancellationToken ct)
    {
        var adv = ctx.Player.Adventure;
        var gathered = new HashSet<int>(adv.DailyActivationGatheredRewardIds);

        foreach (var entry in ctx.Assets.Extracted.DailyActivationRewards.Values.OrderBy(e => e.Id))
        {
            if (entry.Activation <= adv.DailyActivation && gathered.Add(entry.Id))
            {
                adv.DailyActivationGatheredRewardIds.Add(entry.Id);
                if (!string.IsNullOrWhiteSpace(entry.RewardId))
                    await GrantRewardByIdAsync(ctx, entry.RewardId, 1, ct);
            }
        }

        adv.DailyActivationGatheredRewardIds.Sort();
        await ctx.SendAsync(BuildDailyActivationModifyMessage(ctx.Player), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnTakeAdventureBookStageRewardAsync(
        PlayerSessionContext ctx,
        CS_TAKE_ADVENTURE_BOOK_STAGE_REWARD req,
        CancellationToken ct)
    {
        ctx.Player.Adventure.ClaimedBookStageRewards ??= [];
        if (ctx.Player.Adventure.ClaimedBookStageRewards.Add(req.AdventureBookStage) &&
            ctx.Assets.Extracted.AdventureBookStageRewards.TryGetValue(req.AdventureBookStage, out var stageCfg) &&
            !string.IsNullOrWhiteSpace(stageCfg.RewardId))
        {
            await GrantRewardByIdAsync(ctx, stageCfg.RewardId, 1, ct);
        }

        var nextStage = Math.Max(ctx.Player.Adventure.AdventureBookStage, req.AdventureBookStage + 1);
        ctx.Player.Adventure.AdventureBookStage = nextStage;

        await ctx.SendAsync(new SC_ADVENTURE_BOOK_STAGE_MODIFY
        {
            AdventureBookStage = nextStage
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnBirthdaySetAsync(
        PlayerSessionContext ctx,
        CS_BIRTHDAY_SET_REQ req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.BirthdayMonth = req.MonthOfBirthday;
        ctx.Player.ProfileExtras.BirthdayDay = req.DayOfBirthday;

        await ctx.SendAsync(new SC_BIRTHDAY_SET_RSP(), ct);
        await ctx.SendAsync(new SC_BIRTHDAY_MODIFY_SYNC
        {
            MonthOfBirthday = req.MonthOfBirthday,
            DayOfBirthday = req.DayOfBirthday
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnBirthdaySetVisibilityAsync(
        PlayerSessionContext ctx,
        CS_BIRTHDAY_SET_VISIBILITY_REQ req,
        CancellationToken ct)
    {
        ctx.Player.ProfileExtras.BirthdayVisible = req.IsVisible;

        await ctx.SendAsync(new SC_BIRTHDAY_SET_VISIBILITY_RSP(), ct);
        await ctx.SendAsync(new SC_BIRTHDAY_VISIBILITY_MODIFY_SYNC
        {
            IsVisible = req.IsVisible
        }, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task<(bool Granted, int ActivationDelta)> GrantRewardByIdAsync(
        PlayerSessionContext ctx,
        string rewardId,
        int multiplier,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rewardId) || multiplier <= 0)
            return (false, 0);

        if (!ctx.Assets.Extracted.Rewards.TryGetValue(rewardId, out var reward) || reward.ItemBundles is null)
            return (false, 0);

        var granted = false;
        var activationDelta = 0;

        foreach (var bundle in reward.ItemBundles)
        {
            if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                continue;

            var total = (long)bundle.Count * multiplier;
            if (string.Equals(bundle.Id, DailyActivationItemId, StringComparison.Ordinal))
            {
                var delta = (int)Math.Min(total, int.MaxValue);
                ctx.Player.Adventure.DailyActivation += delta;
                activationDelta += delta;
                granted = true;
                continue;
            }

            await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, bundle.Id, total, ct);
            granted = true;
        }

        return (granted, activationDelta);
    }

    private static WorldEnergyGroupRecord GetOrAddWorldEnergyGroup(PlayerSaveData player, string groupId)
    {
        if (!player.WorldPois.WorldEnergyGroups.TryGetValue(groupId, out var rec))
        {
            rec = new WorldEnergyGroupRecord { GameGroupId = groupId };
            player.WorldPois.WorldEnergyGroups[groupId] = rec;
        }

        rec.RewardedTypes ??= [];
        rec.SelectTerms ??= [];
        return rec;
    }

    private static SettlementRecord GetOrAddSettlement(PlayerSaveData player, string settlementId)
    {
        if (!player.WorldPois.Settlements.TryGetValue(settlementId, out var rec))
        {
            var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);
            rec = new SettlementRecord
            {
                SettlementId = settlementId,
                Level = isStory ? 1 : 4,
                UnlockTs = PlayerSessionContext.ServerTimeSec(),
                RemainMoney = DefaultSettlementRemainMoney
            };
            player.WorldPois.Settlements[settlementId] = rec;
        }

        return rec;
    }

    private static string ResolveWorldEnergyPointGameId(
        WorldEnergyPointGroupEntry? groupCfg,
        WorldEnergyGroupRecord rec,
        int worldLevel)
    {
        var map = groupCfg?.WorldLevel2GameMechanicsIdMap;
        if (map is { Count: > 0 })
        {
            if (map.TryGetValue(worldLevel.ToString(CultureInfo.InvariantCulture), out var exact) &&
                !string.IsNullOrWhiteSpace(exact))
            {
                return exact;
            }

            string? bestBelow = null;
            var bestBelowLevel = int.MinValue;
            string? firstValid = null;

            foreach (var (wlKey, gameId) in map)
            {
                if (string.IsNullOrWhiteSpace(gameId))
                    continue;
                firstValid ??= gameId;
                if (int.TryParse(wlKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWl) &&
                    parsedWl <= worldLevel &&
                    parsedWl > bestBelowLevel)
                {
                    bestBelowLevel = parsedWl;
                    bestBelow = gameId;
                }
            }

            if (!string.IsNullOrWhiteSpace(bestBelow))
                return bestBelow;
            if (!string.IsNullOrWhiteSpace(firstValid))
                return firstValid;
        }

        return rec.UnreceivedRewardGameId ?? "";
    }

    private static List<GemTermRecord>? BuildSelectedGemTerms(
        IReadOnlyList<string> selectTerms,
        AssetManager assets)
    {
        if (selectTerms.Count == 0 ||
            !assets.StrIdNumCategories.TryGetValue("weapon_gem_term_id", out var termDict) ||
            termDict.Count == 0)
        {
            return null;
        }

        var result = new List<GemTermRecord>(selectTerms.Count);
        foreach (var termStr in selectTerms)
        {
            if (termDict.TryGetValue(termStr, out var termNumId))
            {
                result.Add(new GemTermRecord
                {
                    TermNumId = termNumId,
                    Cost = 1
                });
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static int ResolveGemDomainId(string? levelId, string fallbackChapterId, AssetManager assets)
    {
        var domainId = !string.IsNullOrWhiteSpace(levelId)
            ? assets.ResolveDomainForLevel(levelId)
            : fallbackChapterId;

        return !string.IsNullOrWhiteSpace(domainId) && domainId.EndsWith("2", StringComparison.Ordinal)
            ? 2
            : 1;
    }

    private static ValueTask SendGroupRecordModifyAsync(
        PlayerSessionContext ctx,
        WorldEnergyGroupRecord rec,
        CancellationToken ct)
    {
        var msg = new SC_GAME_MECHANICS_MODIFY_GROUP_RECORDS();
        msg.GameGroupRecords.Add(BuildGroupRecordProto(rec));
        return ctx.SendAsync(msg, ct);
    }

    private static SCD_GAME_MECHANICS_GROUP_RECORD BuildGroupRecordProto(WorldEnergyGroupRecord rec)
    {
        var wep = new GAME_MECHANICS_WORLD_ENERGY_POINT_GROUP_RECORD
        {
            UnreceivedRewardGameId = rec.UnreceivedRewardGameId ?? "",
            DailyStartCount = rec.DailyStartCount
        };
        if (rec.SelectTerms is { Count: > 0 })
            wep.SelectTerms.AddRange(rec.SelectTerms);

        var proto = new SCD_GAME_MECHANICS_GROUP_RECORD
        {
            GameGroupId = rec.GameGroupId,
            LastEnterGameGroupTs = rec.LastEnterTs,
            WorldEnergyPoint = wep
        };
        if (rec.RewardedTypes is { Count: > 0 })
            proto.RewardedTypeList.AddRange(rec.RewardedTypes);

        return proto;
    }

    private static SETTLEMENT ToSettlementProto(SettlementRecord rec, AssetManager assets)
    {
        var officerStr = "";
        if (rec.OfficerCharTemplateId != 0 &&
            assets.CharNumToStr.TryGetValue(rec.OfficerCharTemplateId, out var resolved))
        {
            officerStr = resolved;
        }

        return new SETTLEMENT
        {
            SettlementId = rec.SettlementId,
            Level = rec.Level,
            Exp = rec.Exp,
            OfficerCharTemplateId = officerStr,
            UnlockTs = rec.UnlockTs,
            RemainMoney = rec.RemainMoney
        };
    }

    private static ADVENTURE_TASK ToAdventureTaskProto(AdventureTaskRecord rec) => new()
    {
        TaskId = rec.TaskId,
        Progress = rec.Progress,
        State = rec.State
    };

    private static SC_DAILY_ACTIVATION_MODIFY BuildDailyActivationModifyMessage(PlayerSaveData player)
    {
        var msg = new SC_DAILY_ACTIVATION_MODIFY
        {
            DailyActivation = player.Adventure.DailyActivation
        };
        msg.DailyActivationGatheredRewardIds.AddRange(
            player.Adventure.DailyActivationGatheredRewardIds.OrderBy(id => id));
        return msg;
    }

    private static void AttachMilestonesIfAny(
        ACTIVITY_INFO info,
        PlayerProfileExtrasData extras,
        string activityId)
    {
        if (extras.ActivityTakenMilestones.TryGetValue(activityId, out var taken) && taken.Count > 0)
        {
            var milestone = new ACTIVITY_INFO_MILESTONE();
            milestone.TakenMilestoneIdSet.AddRange(taken);
            info.Milestone = milestone;
        }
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
