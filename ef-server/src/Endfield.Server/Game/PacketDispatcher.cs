using System.Collections.Frozen;
using Endfield.Proto;
using Endfield.Server.Admin;
using Endfield.Server.Game.Systems;
using Google.Protobuf;

namespace Endfield.Server.Game;

public sealed class PacketDispatcher
{
    private delegate Task RawHandler(PlayerSessionContext ctx, ReadOnlyMemory<byte> body, CancellationToken ct);

    private readonly FrozenDictionary<int, RawHandler> _handlers;
    private readonly ILogger<PacketDispatcher> _logger;

    public int RegisteredHandlerCount => _handlers.Count;

    public PacketDispatcher(
        PlayerHandlers playerHandlers,
        SceneService sceneService,
        CharBagHandlers charBagHandlers,
        GachaHandlers gachaHandlers,
        GrowthHandlers growthHandlers,
        ItemBagAndShopHandlers itemBagAndShopHandlers,
        GmCommandService gmCommandService,
        BattleAndDungeonHandlers battleAndDungeonHandlers,
        MissionAndDialogHandlers missionAndDialogHandlers,
        FactoryHandlers factoryHandlers,
        ILogger<PacketDispatcher> logger)
    {
        _logger = logger;
        var map = new Dictionary<int, RawHandler>();

        void Register<T>(MessageParser<T> parser, Func<PlayerSessionContext, T, CancellationToken, Task> handler)
            where T : IMessage<T>
        {
            var msgId = MessageRegistry.GetCsMessageId<T>();
            map[msgId] = (ctx, body, ct) =>
            {
                var msg = parser.ParseFrom(body.Span);
                return handler(ctx, msg, ct);
            };
        }

        void RegisterVt<T>(MessageParser<T> parser, Func<PlayerSessionContext, T, CancellationToken, ValueTask> handler)
            where T : IMessage<T>
        {
            Register(parser, (ctx, msg, ct) => handler(ctx, msg, ct).AsTask());
        }

        // --- M0: Player / Keepalive / Friend chat ---
        RegisterVt(CS_PING.Parser, playerHandlers.OnPingAsync);
        RegisterVt(CS_FLUSH_SYNC.Parser, playerHandlers.OnFlushSyncAsync);
        RegisterVt(CS_FRIEND_CHAT_LIST_SIMPLE_SYNC.Parser, playerHandlers.OnFriendChatListSimpleSyncAsync);

        // --- M0: Scene & Teleport ---
        Register(CS_SCENE_LOAD_FINISH.Parser, sceneService.OnSceneLoadFinishAsync);
        Register(CS_MOVE_OBJECT_MOVE.Parser, sceneService.OnMoveObjectMoveAsync);
        Register(CS_SCENE_REPATRIATE.Parser, sceneService.OnSceneRepatriateAsync);
        Register(CS_SCENE_TELEPORT.Parser, sceneService.OnSceneTeleportAsync);

        // --- M0: CharBag / 7-Team Management ---
        Register(CS_CHAR_BAG_SET_TEAM_LEADER.Parser, charBagHandlers.OnSetTeamLeaderAsync);
        Register(CS_CHAR_BAG_SET_TEAM.Parser, charBagHandlers.OnSetTeamAsync);
        Register(CS_CHAR_BAG_SET_CURR_TEAM_INDEX.Parser, charBagHandlers.OnSetCurrTeamIndexAsync);
        Register(CS_CHAR_BAG_SET_TEAM_NAME.Parser, charBagHandlers.OnSetTeamNameAsync);
        Register(CS_CHAR_BAG_TEAM_CHANGE_FINISH.Parser, charBagHandlers.OnTeamChangeFinishAsync);
        Register(CS_CHAR_BAG_CLIENT_LOCAL_TEAM_REPORT.Parser, charBagHandlers.OnClientLocalTeamReportAsync);

        // --- M0: Gacha 1.7.2 ---
        Register(CS_GACHA_SINGLE_PULL_REQ.Parser, gachaHandlers.OnSinglePullAsync);
        Register(CS_GACHA_TEN_PULL_REQ.Parser, gachaHandlers.OnTenPullAsync);
        Register(CS_GACHA_CONFIRM_GACHA_POOL_VERSION_REQ.Parser, gachaHandlers.OnConfirmPoolVersionAsync);
        Register(CS_GACHA_CONFIRM_REWARD_REQ.Parser, gachaHandlers.OnConfirmRewardAsync);
        Register(CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ.Parser, gachaHandlers.OnClaimCumulativeRewardAsync);
        Register(CS_GACHA_SELECT_CHOICE_PACK_REQ.Parser, gachaHandlers.OnSelectChoicePackAsync);

        // --- M1: GM Command ---
        Register(CS_GM_COMMAND.Parser, gmCommandService.OnGmCommandAsync);

        // --- M1: Character & Weapon Growth ---
        Register(CS_CHAR_LEVEL_UP.Parser, growthHandlers.OnCharLevelUpAsync);
        Register(CS_CHAR_UNLOCK_TALENT_NODE.Parser, growthHandlers.OnCharUnlockTalentNodeAsync);
        Register(CS_CHAR_POTENTIAL_UNLOCK.Parser, growthHandlers.OnCharPotentialUnlockAsync);
        Register(CS_CHAR_SET_POTENTIAL_CG.Parser, growthHandlers.OnCharSetPotentialCgAsync);
        Register(CS_CHAR_SKILL_LEVEL_UP.Parser, growthHandlers.OnCharSkillLevelUpAsync);
        Register(CS_WEAPON_PUTON.Parser, growthHandlers.OnWeaponPutOnAsync);
        Register(CS_WEAPON_ADD_EXP.Parser, growthHandlers.OnWeaponAddExpAsync);
        Register(CS_WEAPON_BREAKTHROUGH.Parser, growthHandlers.OnWeaponBreakthroughAsync);
        Register(CS_WEAPON_REFINE_UPGRADE.Parser, growthHandlers.OnWeaponRefineUpgradeAsync);
        Register(CS_WEAPON_BATCH_LOCK.Parser, growthHandlers.OnWeaponBatchLockAsync);
        Register(CS_WEAPON_RECYCLE.Parser, growthHandlers.OnWeaponRecycleAsync);

        // --- M1: Item Bag, Wallet, Profile & Shop ---
        Register(CS_ITEM_BAG_SET_ITEM_LOCK.Parser, itemBagAndShopHandlers.OnItemBagSetItemLockAsync);
        Register(CS_ITEM_BAG_USE_ITEM.Parser, itemBagAndShopHandlers.OnItemBagUseItemAsync);
        Register(CS_ITEM_BAG_USE_ITEM_CASE.Parser, itemBagAndShopHandlers.OnItemBagUseItemCaseAsync);
        Register(CS_ITEM_BAG_DESTROY_IN_DEPOT.Parser, itemBagAndShopHandlers.OnItemBagDestroyInDepotAsync);
        Register(CS_ITEM_BAG_ABANDON_IN_BAG.Parser, itemBagAndShopHandlers.OnItemBagAbandonInBagAsync);
        Register(CS_ITEM_BAG_MOVE_IN_BAG.Parser, itemBagAndShopHandlers.OnItemBagMoveInBagAsync);
        Register(CS_ITEM_BAG_SPLIT_IN_BAG.Parser, itemBagAndShopHandlers.OnItemBagSplitInBagAsync);
        Register(CS_ITEM_BAG_TIDY_IN_BAG.Parser, itemBagAndShopHandlers.OnItemBagTidyInBagAsync);
        Register(CS_ITEM_BAG_FACTORY_DEPOT_TO_BAG.Parser, itemBagAndShopHandlers.OnItemBagFactoryDepotToBagAsync);
        Register(CS_ITEM_BAG_BAG_TO_FACTORY_DEPOT.Parser, itemBagAndShopHandlers.OnItemBagBagToFactoryDepotAsync);
        Register(CS_WALLET_RECORD_REQUIRE.Parser, itemBagAndShopHandlers.OnWalletRecordRequireAsync);
        Register(CS_SET_NAME.Parser, itemBagAndShopHandlers.OnSetNameAsync);
        Register(CS_CHECK_NAME.Parser, itemBagAndShopHandlers.OnCheckNameAsync);
        Register(CS_SET_GENDER.Parser, itemBagAndShopHandlers.OnSetGenderAsync);
        Register(CS_SHOP_BUY.Parser, itemBagAndShopHandlers.OnShopBuyAsync);
        Register(CS_SHOP_SWAP_MONEY.Parser, itemBagAndShopHandlers.OnShopSwapMoneyAsync);
        Register(CS_SHOP_SELL.Parser, itemBagAndShopHandlers.OnShopSellAsync);
        Register(CS_SHOP_MANUAL_REFRESH.Parser, itemBagAndShopHandlers.OnShopManualRefreshAsync);

        // --- M2: Battle, Combat Drops, Dungeon & Adventure ---
        Register(CS_SCENE_SET_BATTLE.Parser, battleAndDungeonHandlers.OnSceneSetBattleAsync);
        Register(CS_BATTLE_OP.Parser, battleAndDungeonHandlers.OnBattleOpAsync);
        Register(CS_SCENE_REVIVAL.Parser, battleAndDungeonHandlers.OnSceneRevivalAsync);
        Register(CS_SCENE_REST.Parser, battleAndDungeonHandlers.OnSceneRestAsync);
        Register(CS_SCENE_INTERACT_SP_INTERACTIVE.Parser, battleAndDungeonHandlers.OnInteractSpInteractiveAsync);
        Register(CS_ENTER_DUNGEON.Parser, battleAndDungeonHandlers.OnEnterDungeonAsync);
        Register(CS_GAME_MECHANICS_REQ_START.Parser, battleAndDungeonHandlers.OnGameMechanicsStartAsync);
        Register(CS_GAME_MECHANICS_REQ_DO_COMPLETION.Parser, battleAndDungeonHandlers.OnGameMechanicsDoCompletionAsync);
        Register(CS_GAME_MECHANICS_REQ_REWARD.Parser, battleAndDungeonHandlers.OnGameMechanicsReqRewardAsync);
        Register(CS_RESTART_DUNGEON.Parser, battleAndDungeonHandlers.OnRestartDungeonAsync);
        Register(CS_LEAVE_DUNGEON.Parser, battleAndDungeonHandlers.OnLeaveDungeonAsync);
        Register(CS_DUNGEON_RECOVER_AP.Parser, battleAndDungeonHandlers.OnDungeonRecoverApAsync);
        Register(CS_ADVENTURE_SET_WORLD_LEVEL.Parser, battleAndDungeonHandlers.OnAdventureSetWorldLevelAsync);
        Register(CS_ADVENTURE_TAKE_REWARD_ALL.Parser, battleAndDungeonHandlers.OnAdventureTakeRewardAllAsync);

        // --- M2: Missions, Quests, Dialog, Guide, Bitset, Client GameVars ---
        Register(CS_ACCEPT_MISSION.Parser, missionAndDialogHandlers.OnAcceptMissionAsync);
        Register(CS_TRACK_MISSION.Parser, missionAndDialogHandlers.OnTrackMissionAsync);
        Register(CS_STOP_TRACKING_MISSION.Parser, missionAndDialogHandlers.OnStopTrackingMissionAsync);
        Register(CS_UPDATE_QUEST_OBJECTIVE.Parser, missionAndDialogHandlers.OnUpdateQuestObjectiveAsync);
        Register(CS_FAIL_MISSION.Parser, missionAndDialogHandlers.OnFailMissionAsync);
        Register(CS_MISSION_EVENT_TRIGGER.Parser, missionAndDialogHandlers.OnMissionEventTriggerAsync);
        Register(CS_MISSION_CLIENT_TRIGGER_DONE.Parser, missionAndDialogHandlers.OnMissionClientTriggerDoneAsync);
        Register(CS_FINISH_DIALOG.Parser, missionAndDialogHandlers.OnFinishDialogAsync);
        Register(CS_COMPLETE_GUIDE_GROUP.Parser, missionAndDialogHandlers.OnCompleteGuideGroupAsync);
        Register(CS_COMPLETE_GUIDE_GROUP_KEY_STEP.Parser, missionAndDialogHandlers.OnCompleteGuideGroupKeyStepAsync);
        Register(CS_BITSET_ADD.Parser, missionAndDialogHandlers.OnBitsetAddAsync);
        Register(CS_BITSET_REMOVE.Parser, missionAndDialogHandlers.OnBitsetRemoveAsync);
        Register(CS_BITSET_REMOVE_ALL.Parser, missionAndDialogHandlers.OnBitsetRemoveAllAsync);
        Register(CS_UPDATE_CLIENT_GAME_VAR.Parser, missionAndDialogHandlers.OnUpdateClientGameVarAsync);

        // --- M2: Factory / AIC ---
        Register(CS_FACTORY_OP.Parser, factoryHandlers.OnFactoryOpAsync);
        Register(CS_FACTORY_STT_UNLOCK_NODE.Parser, factoryHandlers.OnSttUnlockNodeAsync);
        Register(CS_FACTORY_STT_UNLOCK_LAYER.Parser, factoryHandlers.OnSttUnlockLayerAsync);
        Register(CS_FACTORY_MANUALLY_WORK_EXEC.Parser, factoryHandlers.OnManuallyWorkExecAsync);
        Register(CS_FACTORY_HUB_WORKSHOP_MAKE.Parser, factoryHandlers.OnHubWorkshopMakeAsync);
        Register(CS_FACTORY_PRODUCT_MANUAL_UNLOCK.Parser, factoryHandlers.OnProductManualUnlockAsync);
        Register(CS_FACTORY_QUICKBAR_SET_ONE.Parser, factoryHandlers.OnQuickbarSetOneAsync);
        Register(CS_FACTORY_QUICKBAR_MOVE_ONE.Parser, factoryHandlers.OnQuickbarMoveOneAsync);
        Register(CS_FACTORY_PIN_SET.Parser, factoryHandlers.OnPinSetAsync);
        Register(CS_FACTORY_STATISTIC_SET_BOOKMARK_ITEM_IDS.Parser, factoryHandlers.OnStatisticSetBookmarkItemIdsAsync);
        Register(CS_FACTORY_USE_POWER_BACKUP.Parser, factoryHandlers.OnUsePowerBackupAsync);
        Register(CS_FACTORY_STATISTIC_REQUIRE.Parser, factoryHandlers.OnStatisticRequireAsync);
        Register(CS_FACTORY_HS_FB.Parser, factoryHandlers.OnHsFbAsync);

        _handlers = map.ToFrozenDictionary();
    }

    public async Task<bool> DispatchAsync(PlayerSessionContext ctx, int msgId, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        if (!_handlers.TryGetValue(msgId, out var handler))
        {
            _logger.LogDebug("UID {Uid}: no handler for {MsgName} ({MsgId}).", ctx.Uid, MessageRegistry.GetCsName(msgId), msgId);
            return true;
        }

        try
        {
            await handler(ctx, body, ct);
            return true;
        }
        catch (InvalidProtocolBufferException ex)
        {
            _logger.LogWarning(ex, "UID {Uid}: malformed protobuf for {MsgName} ({MsgId}).", ctx.Uid, MessageRegistry.GetCsName(msgId), msgId);
            return false;
        }
    }
}
