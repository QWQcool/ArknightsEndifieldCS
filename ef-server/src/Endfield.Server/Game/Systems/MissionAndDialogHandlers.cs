using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Authoritative M2 handlers for Mission &amp; Quest State Machine, Dialog Completion &amp; Item Submission,
/// Guide Groups, Player Bitsets, and Client Game Variables.
/// </summary>
public sealed class MissionAndDialogHandlers
{
    private const int MissionStateProcessing = 2;
    private const int MissionStateCompleted = EndfieldConstants.MissionStateCompleted; // 3
    private const int MissionStateFailed = 4;

    private const int QuestStateProcessing = 2;
    private const int QuestStateCompleted = 3;

    private const string PlaceholderConditionType = "GameConditionServerPlaceHolder";

    private readonly InventoryService _inventory;
    private readonly ILogger<MissionAndDialogHandlers> _logger;

    public MissionAndDialogHandlers(
        InventoryService inventory,
        ILogger<MissionAndDialogHandlers> logger)
    {
        _inventory = inventory;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Missions & Quests
    // -------------------------------------------------------------------------

    public async Task OnAcceptMissionAsync(
        PlayerSessionContext ctx,
        CS_ACCEPT_MISSION req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.MissionId))
            return;

        var missionId = req.MissionId;
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var ctxToken = $"accept_{missionId}_{nowSec}";

        ctx.Assets.Extracted.Missions.TryGetValue(missionId, out var missionEntry);

        var mData = ctx.Player.Mission;
        if (!mData.Missions.TryGetValue(missionId, out var missionRec))
        {
            missionRec = new MissionRecord { MissionId = missionId };
            mData.Missions[missionId] = missionRec;
        }

        missionRec.State = MissionStateProcessing;
        missionRec.SucceedId = 0;
        missionRec.AcceptTime = nowSec;
        missionRec.IsPaused = false;

        // Collect or instantiate initial quest(s) for this mission
        var activatedQuests = new List<QuestRecord>();
        var orderedQuests = GetOrderedQuestIds(missionEntry);

        if (orderedQuests.Count > 0)
        {
            var firstQuestId = orderedQuests[0];
            if (!mData.ActiveQuests.TryGetValue(firstQuestId, out var qRec))
            {
                ctx.Assets.Extracted.Quests.TryGetValue(firstQuestId, out var questEntry);
                qRec = CreateQuestRecord(firstQuestId, missionId, questEntry);
                mData.ActiveQuests[firstQuestId] = qRec;
            }
            activatedQuests.Add(qRec);
        }

        _logger.LogInformation(
            "UID {Uid}: accepted mission '{MissionId}' with {QuestCount} initial quest(s).",
            ctx.Uid,
            missionId,
            activatedQuests.Count);

        await ctx.SendAsync(new SC_MISSION_ACCEPT_LOGIC_BEGIN
        {
            MissionId = missionId,
            CtxToken = ctxToken
        }, ct);

        await ctx.SendAsync(new SC_MISSION_STATE_UPDATE
        {
            MissionId = missionId,
            MissionState = MissionStateProcessing,
            SucceedId = missionRec.SucceedId,
            AcceptTime = missionRec.AcceptTime,
            RoleBaseInfo = BuildRoleBaseInfo(ctx)
        }, ct);

        foreach (var qRec in activatedQuests)
        {
            await ctx.SendAsync(new SC_QUEST_STATE_UPDATE
            {
                QuestId = qRec.QuestId,
                QuestState = qRec.State,
                BRollback = false,
                RoleBaseInfo = BuildRoleBaseInfo(ctx)
            }, ct);

            await ctx.SendAsync(BuildQuestObjectivesUpdate(qRec), ct);
        }

        await ctx.SendAsync(new SC_MISSION_ACCEPT_LOGIC_END
        {
            MissionId = missionId,
            CtxToken = ctxToken
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnTrackMissionAsync(
        PlayerSessionContext ctx,
        CS_TRACK_MISSION req,
        CancellationToken ct)
    {
        ctx.Player.Mission.TrackMissionId = req.MissionId ?? "";

        await ctx.SendAsync(new SC_TRACK_MISSION_CHANGE
        {
            MissionId = ctx.Player.Mission.TrackMissionId
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnStopTrackingMissionAsync(
        PlayerSessionContext ctx,
        CS_STOP_TRACKING_MISSION _,
        CancellationToken ct)
    {
        ctx.Player.Mission.TrackMissionId = "";

        await ctx.SendAsync(new SC_TRACK_MISSION_CHANGE
        {
            MissionId = ""
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnUpdateQuestObjectiveAsync(
        PlayerSessionContext ctx,
        CS_UPDATE_QUEST_OBJECTIVE req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.QuestId))
            return;

        var mData = ctx.Player.Mission;
        if (!mData.ActiveQuests.TryGetValue(req.QuestId, out var quest))
        {
            if (!ctx.Assets.Extracted.Quests.TryGetValue(req.QuestId, out var qEntry))
            {
                _logger.LogWarning("UID {Uid}: quest '{QuestId}' not active and not found in QuestTable.", ctx.Uid, req.QuestId);
                return;
            }

            quest = CreateQuestRecord(req.QuestId, qEntry.MissionId, qEntry);
            mData.ActiveQuests[req.QuestId] = quest;

            if (!string.IsNullOrWhiteSpace(quest.MissionId) && !mData.Missions.ContainsKey(quest.MissionId))
            {
                mData.Missions[quest.MissionId] = new MissionRecord
                {
                    MissionId = quest.MissionId,
                    State = MissionStateProcessing,
                    AcceptTime = PlayerSessionContext.ServerTimeSec()
                };
            }
        }

        foreach (var op in req.ObjectiveValueOps)
        {
            if (string.IsNullOrWhiteSpace(op.ConditionId))
                continue;

            var obj = quest.Objectives.FirstOrDefault(o =>
                string.Equals(o.ConditionId, op.ConditionId, StringComparison.Ordinal));

            if (obj is null)
            {
                if (quest.Objectives.Count == 1 &&
                    string.Equals(quest.Objectives[0].ConditionId, quest.QuestId, StringComparison.Ordinal))
                {
                    obj = quest.Objectives[0];
                    obj.Values.Clear();
                    obj.ConditionId = op.ConditionId;
                }
                else
                {
                    obj = new QuestObjectiveRecord
                    {
                        ConditionId = op.ConditionId,
                        TargetValue = 1,
                        Values = new Dictionary<string, int>(StringComparer.Ordinal)
                    };
                    quest.Objectives.Add(obj);
                }
            }

            var prev = obj.Values.TryGetValue(obj.ConditionId, out var cur) ? cur : 0;
            var next = op.IsAdd ? prev + op.Value : op.Value;
            obj.Values[obj.ConditionId] = next;

            var target = obj.TargetValue > 0 ? obj.TargetValue : 1;
            obj.IsComplete = next >= target;
        }

        await ctx.SendAsync(BuildQuestObjectivesUpdate(quest), ct);

        if (quest.Objectives.Count > 0 && quest.Objectives.All(o => o.IsComplete))
        {
            await CompleteQuestAndAdvanceAsync(ctx, quest, ct);
            await ctx.SaveAsync(ct);
        }
        else
        {
            await ctx.SaveThrottledAsync(ct, logger: _logger, reason: "quest_objective");
        }
    }

    public async Task OnFailMissionAsync(
        PlayerSessionContext ctx,
        CS_FAIL_MISSION req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.MissionId))
            return;

        var missionId = req.MissionId;
        var mData = ctx.Player.Mission;

        if (!mData.Missions.TryGetValue(missionId, out var missionRec))
        {
            missionRec = new MissionRecord { MissionId = missionId };
            mData.Missions[missionId] = missionRec;
        }

        missionRec.State = MissionStateFailed;
        missionRec.SucceedId = 0;

        var questsToRemove = mData.ActiveQuests.Values
            .Where(q => string.Equals(q.MissionId, missionId, StringComparison.Ordinal))
            .Select(q => q.QuestId)
            .ToList();

        foreach (var qid in questsToRemove)
            mData.ActiveQuests.Remove(qid);

        if (string.Equals(mData.TrackMissionId, missionId, StringComparison.Ordinal))
            mData.TrackMissionId = "";

        await ctx.SendAsync(new SC_MISSION_FAILED
        {
            MissionId = missionId
        }, ct);

        await ctx.SendAsync(new SC_MISSION_STATE_UPDATE
        {
            MissionId = missionId,
            MissionState = MissionStateFailed,
            SucceedId = 0,
            AcceptTime = missionRec.AcceptTime,
            RoleBaseInfo = BuildRoleBaseInfo(ctx)
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnMissionEventTriggerAsync(
        PlayerSessionContext ctx,
        CS_MISSION_EVENT_TRIGGER req,
        CancellationToken ct)
    {
        await ctx.SendAsync(new SC_MISSION_EVENT_TRIGGER
        {
            MissionId = req.MissionId,
            EventName = req.EventName
        }, ct);

        if (!string.IsNullOrWhiteSpace(req.MissionId))
            await AdvancePlaceholderObjectivesAsync(ctx, req.MissionId, ct);
    }

    public async Task OnMissionClientTriggerDoneAsync(
        PlayerSessionContext ctx,
        CS_MISSION_CLIENT_TRIGGER_DONE req,
        CancellationToken ct)
    {
        var eventName = !string.IsNullOrWhiteSpace(req.AreaId)
            ? req.AreaId
            : req.SceneName;

        await ctx.SendAsync(new SC_MISSION_EVENT_TRIGGER
        {
            MissionId = req.MissionId,
            EventName = eventName
        }, ct);

        if (!string.IsNullOrWhiteSpace(req.MissionId))
            await AdvancePlaceholderObjectivesAsync(ctx, req.MissionId, ct);
    }

    // -------------------------------------------------------------------------
    // Dialogs & Guides
    // -------------------------------------------------------------------------

    public async Task OnFinishDialogAsync(
        PlayerSessionContext ctx,
        CS_FINISH_DIALOG req,
        CancellationToken ct)
    {
        ctx.Player.Mission.FinishedDialogs[req.DialogId] = new DialogRecord
        {
            DialogId = req.DialogId,
            OptionIds = [.. req.OptionIds],
            FinishNums = [.. req.FinishNums]
        };

        var resp = new SC_FINISH_DIALOG { DialogId = req.DialogId };
        resp.OptionIds.AddRange(req.OptionIds);
        resp.FinishNums.AddRange(req.FinishNums);
        await ctx.SendAsync(resp, ct);

        if (req.DialogExtraInfoType == DialogExtraInfoType.SubmitItem && req.SubmitInfo is not null)
        {
            foreach (var term in req.SubmitInfo.SubmitItemTermList)
            {
                foreach (var item in term.SubmitItemList)
                {
                    if (!item.IsInst && !string.IsNullOrWhiteSpace(item.ItemId) && item.Count > 0)
                        await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, item.ItemId, (int)item.Count, ct: ct);
                }
            }

            await ctx.SendAsync(new SC_SCENE_SUBMIT_ITEM
            {
                SubmitId = req.SubmitInfo.SubmitId,
                Ret = true
            }, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnCompleteGuideGroupAsync(
        PlayerSessionContext ctx,
        CS_COMPLETE_GUIDE_GROUP req,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.GuideGroupId) &&
            !ctx.Player.Mission.CompletedGuides.Contains(req.GuideGroupId, StringComparer.Ordinal))
        {
            ctx.Player.Mission.CompletedGuides.Add(req.GuideGroupId);
        }

        await ctx.SendAsync(new SC_COMPLETE_GUIDE_GROUP
        {
            GuideGroupId = req.GuideGroupId,
            IsClosed = req.IsClose
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnCompleteGuideGroupKeyStepAsync(
        PlayerSessionContext ctx,
        CS_COMPLETE_GUIDE_GROUP_KEY_STEP req,
        CancellationToken ct)
    {
        await ctx.SendAsync(new SC_COMPLETE_GUIDE_GROUP_KEY_STEP
        {
            GuideGroupId = req.GuideGroupId
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Bitset & Client Game Vars
    // -------------------------------------------------------------------------

    public async Task OnBitsetAddAsync(
        PlayerSessionContext ctx,
        CS_BITSET_ADD req,
        CancellationToken ct)
    {
        if (!ctx.Player.Bitset.TryGetValue(req.Type, out var existing))
        {
            existing = [];
            ctx.Player.Bitset[req.Type] = existing;
        }

        var set = new HashSet<int>(existing);
        foreach (var rawVal in req.Value)
        {
            if (rawVal <= int.MaxValue)
                set.Add((int)rawVal);
        }

        ctx.Player.Bitset[req.Type] = set.OrderBy(v => v).ToList();

        var resp = new SC_BITSET_ADD
        {
            Type = req.Type,
            Source = 0
        };
        resp.Value.AddRange(req.Value);
        await ctx.SendAsync(resp, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnBitsetRemoveAsync(
        PlayerSessionContext ctx,
        CS_BITSET_REMOVE req,
        CancellationToken ct)
    {
        if (ctx.Player.Bitset.TryGetValue(req.Type, out var existing))
        {
            var toRemove = new HashSet<int>();
            foreach (var rawVal in req.Value)
            {
                if (rawVal <= int.MaxValue)
                    toRemove.Add((int)rawVal);
            }

            existing.RemoveAll(v => toRemove.Contains(v));
            if (existing.Count == 0)
                ctx.Player.Bitset.Remove(req.Type);
        }

        var resp = new SC_BITSET_REMOVE
        {
            Type = req.Type,
            Source = 0
        };
        resp.Value.AddRange(req.Value);
        await ctx.SendAsync(resp, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnBitsetRemoveAllAsync(
        PlayerSessionContext ctx,
        CS_BITSET_REMOVE_ALL req,
        CancellationToken ct)
    {
        ctx.Player.Bitset.Remove(req.Type);

        await ctx.SendAsync(new SC_BITSET_REMOVE_ALL
        {
            Type = req.Type,
            Source = 0
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public const int MaxClientGameVarCount = 2500;

    public async Task OnUpdateClientGameVarAsync(
        PlayerSessionContext ctx,
        CS_UPDATE_CLIENT_GAME_VAR req,
        CancellationToken ct)
    {
        var clientVars = ctx.Player.GameVars.ClientVars;
        var canStore = clientVars.ContainsKey(req.Key) || clientVars.Count < MaxClientGameVarCount;
        if (canStore)
        {
            clientVars[req.Key] = req.Value;
        }
        else
        {
            _logger.LogWarning(
                "UID {Uid}: ignoring new client GameVar key {Key} because ClientVars reached safety cap ({Cap}).",
                ctx.Uid,
                req.Key,
                MaxClientGameVarCount);
        }

        await ctx.SendAsync(new SC_UPDATE_GAME_VAR
        {
            Key = req.Key,
            Value = req.Value,
            Type = 0 // Beyond.GEnums.GameVarType.Client
        }, ct);

        if (canStore)
            await ctx.SaveThrottledAsync(ct, logger: _logger, reason: "client_game_var");
    }

    // -------------------------------------------------------------------------
    // Trainer Helpers
    // -------------------------------------------------------------------------

    public async Task<(List<string> CompletedMissions, List<string> CompletedQuests, string? NextQuestId, List<(string Id, long Count)> Rewards)> ForceSkipMissionAsync(
        PlayerSessionContext ctx,
        string? missionId,
        string mode,
        CancellationToken ct)
    {
        var mData = ctx.Player.Mission;
        var completedMissions = new List<string>();
        var completedQuests = new List<string>();
        string? nextQuestId = null;
        var rewards = new List<(string Id, long Count)>();
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "mission" : mode.Trim().ToLowerInvariant();
        var explicitMissionId = string.IsNullOrWhiteSpace(missionId) ? null : missionId.Trim();

        switch (normalizedMode)
        {
            case "quest":
            {
                QuestRecord? quest = null;
                if (explicitMissionId is not null)
                {
                    quest = mData.ActiveQuests.Values.FirstOrDefault(q =>
                        string.Equals(q.MissionId, explicitMissionId, StringComparison.Ordinal));
                }
                else if (!string.IsNullOrWhiteSpace(mData.TrackMissionId))
                {
                    quest = mData.ActiveQuests.Values.FirstOrDefault(q =>
                        string.Equals(q.MissionId, mData.TrackMissionId, StringComparison.Ordinal));
                }
                quest ??= mData.ActiveQuests.Values.FirstOrDefault();

                if (quest is not null)
                {
                    var prevActiveIds = new HashSet<string>(mData.ActiveQuests.Keys, StringComparer.Ordinal);
                    foreach (var obj in quest.Objectives)
                    {
                        var target = obj.TargetValue > 0 ? obj.TargetValue : 1;
                        obj.Values[obj.ConditionId] = target;
                        obj.IsComplete = true;
                    }

                    await ctx.SendAsync(BuildQuestObjectivesUpdate(quest), ct);
                    await CompleteQuestAndAdvanceAsync(ctx, quest, ct, rewards);

                    completedQuests.Add(quest.QuestId);
                    nextQuestId = mData.ActiveQuests.Keys.FirstOrDefault(id => !prevActiveIds.Contains(id));
                    if (!string.IsNullOrWhiteSpace(quest.MissionId) &&
                        mData.Missions.TryGetValue(quest.MissionId, out var mRec) &&
                        mRec.State == MissionStateCompleted)
                    {
                        completedMissions.Add(quest.MissionId);
                    }

                    await ctx.SaveAsync(ct);
                }
                break;
            }

            case "all_active":
            {
                var activeIds = mData.Missions.Values
                    .Where(m => m.State == MissionStateProcessing)
                    .Select(m => m.MissionId)
                    .ToList();

                foreach (var activeId in activeIds)
                    await CompleteMissionDirectlyAsync(ctx, activeId, completedMissions, completedQuests, rewards, ct);

                if (activeIds.Count > 0)
                {
                    await LoginSyncService.SyncMissionsAsync(ctx, ct);
                    await ctx.SaveAsync(ct);
                }
                break;
            }

            default:
            {
                var targetMissionId = explicitMissionId;
                if (targetMissionId is null &&
                    !string.IsNullOrWhiteSpace(mData.TrackMissionId) &&
                    mData.Missions.TryGetValue(mData.TrackMissionId, out var tracked) &&
                    tracked.State == MissionStateProcessing)
                {
                    targetMissionId = mData.TrackMissionId;
                }
                targetMissionId ??= mData.Missions.Values
                    .FirstOrDefault(m => m.State == MissionStateProcessing)?.MissionId;

                if (!string.IsNullOrWhiteSpace(targetMissionId))
                {
                    await CompleteMissionDirectlyAsync(ctx, targetMissionId, completedMissions, completedQuests, rewards, ct);
                    await LoginSyncService.SyncMissionsAsync(ctx, ct);
                    await ctx.SaveAsync(ct);
                }
                break;
            }
        }

        return (completedMissions, completedQuests, nextQuestId, rewards);
    }

    private async Task CompleteMissionDirectlyAsync(
        PlayerSessionContext ctx,
        string missionId,
        List<string> completedMissions,
        List<string> completedQuests,
        List<(string Id, long Count)> rewards,
        CancellationToken ct)
    {
        var mData = ctx.Player.Mission;
        if (!mData.Missions.TryGetValue(missionId, out var missionRec))
        {
            missionRec = new MissionRecord { MissionId = missionId };
            mData.Missions[missionId] = missionRec;
        }

        missionRec.State = MissionStateCompleted;
        missionRec.SucceedId = 1;

        if (string.Equals(mData.TrackMissionId, missionId, StringComparison.Ordinal))
            mData.TrackMissionId = "";

        var activeForMission = mData.ActiveQuests.Values
            .Where(q => string.Equals(q.MissionId, missionId, StringComparison.Ordinal))
            .ToList();

        foreach (var q in activeForMission)
        {
            q.State = QuestStateCompleted;
            mData.ActiveQuests.Remove(q.QuestId);
            completedQuests.Add(q.QuestId);

            await ctx.SendAsync(new SC_QUEST_STATE_UPDATE
            {
                QuestId = q.QuestId,
                QuestState = QuestStateCompleted,
                BRollback = false,
                RoleBaseInfo = BuildRoleBaseInfo(ctx)
            }, ct);
        }

        if (ctx.Assets.Extracted.Missions.TryGetValue(missionId, out var missionEntry) &&
            !string.IsNullOrWhiteSpace(missionEntry.RewardId))
        {
            // GrantRewardByIdAsync already routes item_adventureexp to AddAdventureExpAsync.
            var granted = await _inventory.GrantRewardByIdAsync(
                ctx.Player, ctx, ctx.Assets, missionEntry.RewardId, multiplier: 1, sendToast: true, ct: ct);
            rewards.AddRange(granted);
        }

        await ctx.SendAsync(new SC_MISSION_STATE_UPDATE
        {
            MissionId = missionId,
            MissionState = MissionStateCompleted,
            SucceedId = missionRec.SucceedId,
            AcceptTime = missionRec.AcceptTime,
            RoleBaseInfo = BuildRoleBaseInfo(ctx)
        }, ct);

        completedMissions.Add(missionId);
        _logger.LogInformation("UID {Uid}: force-skipped mission '{MissionId}'.", ctx.Uid, missionId);
    }

    // -------------------------------------------------------------------------
    // Internal State Machine Helpers
    // -------------------------------------------------------------------------

    private async Task AdvancePlaceholderObjectivesAsync(
        PlayerSessionContext ctx,
        string missionId,
        CancellationToken ct)
    {
        var activeForMission = ctx.Player.Mission.ActiveQuests.Values
            .Where(q => string.Equals(q.MissionId, missionId, StringComparison.Ordinal))
            .ToList();

        if (activeForMission.Count == 0)
            return;

        var dirty = false;

        foreach (var quest in activeForMission)
        {
            ctx.Assets.Extracted.Quests.TryGetValue(quest.QuestId, out var qEntry);
            var placeholderConditionIds = new HashSet<string>(StringComparer.Ordinal);
            if (qEntry?.Objectives is { Count: > 0 })
            {
                foreach (var entryObj in qEntry.Objectives)
                {
                    if (string.Equals(entryObj.ConditionType, PlaceholderConditionType, StringComparison.Ordinal) &&
                        !string.IsNullOrWhiteSpace(entryObj.UniqueId))
                    {
                        placeholderConditionIds.Add(entryObj.UniqueId);
                    }
                }
            }

            if (placeholderConditionIds.Count == 0)
                continue;

            var questUpdated = false;
            foreach (var obj in quest.Objectives)
            {
                if (obj.IsComplete || !placeholderConditionIds.Contains(obj.ConditionId))
                    continue;

                var prev = obj.Values.TryGetValue(obj.ConditionId, out var cur) ? cur : 0;
                var target = obj.TargetValue > 0 ? obj.TargetValue : 1;
                var next = Math.Min(target, prev + 1);
                obj.Values[obj.ConditionId] = next;
                obj.IsComplete = next >= target;
                questUpdated = true;
            }

            if (!questUpdated)
                continue;

            dirty = true;
            await ctx.SendAsync(BuildQuestObjectivesUpdate(quest), ct);

            if (quest.Objectives.Count > 0 && quest.Objectives.All(o => o.IsComplete))
                await CompleteQuestAndAdvanceAsync(ctx, quest, ct);
        }

        if (dirty)
            await ctx.SaveAsync(ct);
    }

    private async Task CompleteQuestAndAdvanceAsync(
        PlayerSessionContext ctx,
        QuestRecord quest,
        CancellationToken ct,
        List<(string Id, long Count)>? grantedRewards = null)
    {
        var mData = ctx.Player.Mission;
        quest.State = QuestStateCompleted;
        mData.ActiveQuests.Remove(quest.QuestId);

        ctx.Assets.Extracted.Quests.TryGetValue(quest.QuestId, out var qEntry);
        if (!string.IsNullOrWhiteSpace(qEntry?.RewardId))
            await GrantRewardWithAdventureExpAsync(ctx, qEntry.RewardId, ct, grantedRewards);

        await ctx.SendAsync(new SC_QUEST_STATE_UPDATE
        {
            QuestId = quest.QuestId,
            QuestState = QuestStateCompleted,
            BRollback = false,
            RoleBaseInfo = BuildRoleBaseInfo(ctx)
        }, ct);

        var missionId = !string.IsNullOrWhiteSpace(quest.MissionId)
            ? quest.MissionId
            : (qEntry?.MissionId ?? "");

        if (string.IsNullOrWhiteSpace(missionId))
            return;

        ctx.Assets.Extracted.Missions.TryGetValue(missionId, out var missionEntry);
        var orderedQuests = GetOrderedQuestIds(missionEntry);
        var currentIdx = orderedQuests.IndexOf(quest.QuestId);

        if (currentIdx >= 0 && currentIdx + 1 < orderedQuests.Count)
        {
            var nextQuestId = orderedQuests[currentIdx + 1];
            ctx.Assets.Extracted.Quests.TryGetValue(nextQuestId, out var nextEntry);
            var nextQuest = CreateQuestRecord(nextQuestId, missionId, nextEntry);
            mData.ActiveQuests[nextQuestId] = nextQuest;

            await ctx.SendAsync(new SC_QUEST_STATE_UPDATE
            {
                QuestId = nextQuest.QuestId,
                QuestState = QuestStateProcessing,
                BRollback = false,
                RoleBaseInfo = BuildRoleBaseInfo(ctx)
            }, ct);

            await ctx.SendAsync(BuildQuestObjectivesUpdate(nextQuest), ct);
            return;
        }

        var hasOtherActiveQuests = mData.ActiveQuests.Values.Any(q =>
            string.Equals(q.MissionId, missionId, StringComparison.Ordinal));
        if (hasOtherActiveQuests)
            return;

        // Complete entire mission
        if (!mData.Missions.TryGetValue(missionId, out var missionRec))
        {
            missionRec = new MissionRecord { MissionId = missionId };
            mData.Missions[missionId] = missionRec;
        }

        missionRec.State = MissionStateCompleted;
        missionRec.SucceedId = 1;

        if (string.Equals(mData.TrackMissionId, missionId, StringComparison.Ordinal))
            mData.TrackMissionId = "";

        if (!string.IsNullOrWhiteSpace(missionEntry?.RewardId))
            await GrantRewardWithAdventureExpAsync(ctx, missionEntry.RewardId, ct, grantedRewards);

        await ctx.SendAsync(new SC_MISSION_STATE_UPDATE
        {
            MissionId = missionId,
            MissionState = MissionStateCompleted,
            SucceedId = missionRec.SucceedId,
            AcceptTime = missionRec.AcceptTime,
            RoleBaseInfo = BuildRoleBaseInfo(ctx)
        }, ct);

        _logger.LogInformation("UID {Uid}: completed mission '{MissionId}'.", ctx.Uid, missionId);
    }

    private async Task GrantRewardWithAdventureExpAsync(
        PlayerSessionContext ctx,
        string rewardId,
        CancellationToken ct,
        List<(string Id, long Count)>? grantedRewards = null)
    {
        var granted = await _inventory.GrantRewardByIdAsync(
            ctx.Player, ctx, ctx.Assets, rewardId, multiplier: 1, sendToast: true, ct: ct);
        grantedRewards?.AddRange(granted);

        long advExp = 0;
        foreach (var (id, count) in granted)
        {
            if (string.Equals(id, "item_adventureexp", StringComparison.Ordinal))
                advExp += count;
        }

        if (advExp > 0)
            await _inventory.AddAdventureExpAsync(ctx.Player, ctx, ctx.Assets, advExp, ct);
    }

    private static List<string> GetOrderedQuestIds(MissionTableEntry? mission)
    {
        if (mission?.MainPathQuests is { Count: > 0 })
            return mission.MainPathQuests;
        if (mission?.QuestIds is { Count: > 0 })
            return mission.QuestIds;
        return [];
    }

    private static QuestRecord CreateQuestRecord(
        string questId,
        string missionId,
        QuestTableEntry? questEntry)
    {
        var q = new QuestRecord
        {
            QuestId = questId,
            MissionId = !string.IsNullOrWhiteSpace(questEntry?.MissionId) ? questEntry.MissionId : missionId,
            State = QuestStateProcessing,
            IsPaused = false,
            Objectives = []
        };

        if (questEntry?.Objectives is { Count: > 0 })
        {
            foreach (var obj in questEntry.Objectives)
            {
                var condId = !string.IsNullOrWhiteSpace(obj.UniqueId) ? obj.UniqueId : questId;
                var target = obj.ProgressToCompare > 0 ? obj.ProgressToCompare : 1;
                q.Objectives.Add(new QuestObjectiveRecord
                {
                    ConditionId = condId,
                    IsComplete = false,
                    TargetValue = target,
                    DescriptionIndex = 0,
                    Values = new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        [condId] = 0
                    }
                });
            }
        }
        else
        {
            q.Objectives.Add(new QuestObjectiveRecord
            {
                ConditionId = questId,
                IsComplete = false,
                TargetValue = 1,
                DescriptionIndex = 0,
                Values = new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    [questId] = 0
                }
            });
        }

        return q;
    }

    private static SC_QUEST_OBJECTIVES_UPDATE BuildQuestObjectivesUpdate(QuestRecord quest)
    {
        var msg = new SC_QUEST_OBJECTIVES_UPDATE
        {
            QuestId = quest.QuestId
        };

        foreach (var obj in quest.Objectives)
        {
            var proto = new QUEST_OBJECTIVE
            {
                ConditionId = obj.ConditionId,
                IsComplete = obj.IsComplete,
                DescriptionIndex = obj.DescriptionIndex
            };
            foreach (var (k, v) in obj.Values)
                proto.Values[k] = v;
            msg.QuestObjectives.Add(proto);
        }

        return msg;
    }

    private static ROLE_BASE_INFO BuildRoleBaseInfo(PlayerSessionContext ctx)
    {
        var charBag = ctx.Player.CharBag;
        var leaderId = charBag.CurrTeamIndex >= 0 && charBag.CurrTeamIndex < charBag.Teams.Count
            ? charBag.Teams[charBag.CurrTeamIndex].LeaderObjId
            : 0UL;

        var scene = ctx.Player.Scene;
        var sceneName = ctx.Assets.LevelsByNumId.TryGetValue(scene.LevelId, out var lvCfg)
            ? lvCfg.Id
            : "";

        return new ROLE_BASE_INFO
        {
            LeaderCharId = leaderId,
            LeaderPosition = new VECTOR
            {
                X = scene.Position.Length > 0 ? scene.Position[0] : 0f,
                Y = scene.Position.Length > 1 ? scene.Position[1] : 0f,
                Z = scene.Position.Length > 2 ? scene.Position[2] : 0f
            },
            LeaderRotation = new VECTOR
            {
                X = scene.Rotation.Length > 0 ? scene.Rotation[0] : 0f,
                Y = scene.Rotation.Length > 1 ? scene.Rotation[1] : 0f,
                Z = scene.Rotation.Length > 2 ? scene.Rotation[2] : 0f
            },
            SceneName = sceneName,
            ServerTs = PlayerSessionContext.ServerTimeMs()
        };
    }
}
