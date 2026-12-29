using System.Collections.Frozen;
using System.Net.Sockets;
using Endfield.Proto;
using Endfield.Server.Admin;
using Endfield.Server.Game.Systems;
using Google.Protobuf;

namespace Endfield.Server.Game;

public sealed class PacketDispatcher
{
    private delegate Task RawHandler(PlayerSessionContext ctx, ReadOnlyMemory<byte> body, CancellationToken ct);

    private readonly record struct HandlerEntry(RawHandler Handler, bool AcquirePlayerLock);

    private readonly FrozenDictionary<int, HandlerEntry> _handlers;
    private readonly UnhandledPacketTracker _unhandledTracker;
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
        UnhandledPacketTracker unhandledTracker,
        EquipAndGemHandlers equipAndGemHandlers,
        SpaceshipHandlers spaceshipHandlers,
        WorldPoiAndExplorationHandlers worldPoiAndExplorationHandlers,
        MailRedDotAndBpHandlers mailRedDotAndBpHandlers,
        FactoryAdvancedHandlers factoryAdvancedHandlers,
        WorldEnergySettlementAndProfileHandlers worldEnergySettlementAndProfileHandlers,
        CharShopAndBagExtrasHandlers charShopAndBagExtrasHandlers,
        SceneScriptsAndDungeonExtrasHandlers sceneScriptsAndDungeonExtrasHandlers,
        ProfileSnsWikiAndSystemHandlers profileSnsWikiAndSystemHandlers,
        RanchRaidGamblingAndActivityHandlers ranchRaidGamblingAndActivityHandlers,
        InnManagementHandlers innManagementHandlers,
        MultiplayerRoomHandlers multiplayerRoomHandlers,
        SocialAndFriendHandlers socialAndFriendHandlers,
        ILogger<PacketDispatcher> logger)
    {
        _unhandledTracker = unhandledTracker;
        _logger = logger;
        var map = new Dictionary<int, HandlerEntry>();

        void Register<T>(MessageParser<T> parser, Func<PlayerSessionContext, T, CancellationToken, Task> handler)
            where T : IMessage<T>
        {
            var msgId = MessageRegistry.GetCsMessageId<T>();
            map[msgId] = new HandlerEntry((ctx, body, ct) =>
            {
                var msg = parser.ParseFrom(body.Span);
                return handler(ctx, msg, ct);
            }, AcquirePlayerLock: true);
        }

        void RegisterVt<T>(MessageParser<T> parser, Func<PlayerSessionContext, T, CancellationToken, ValueTask> handler)
            where T : IMessage<T>
        {
            Register(parser, (ctx, msg, ct) => handler(ctx, msg, ct).AsTask());
        }

        void RegisterUnlocked<T>(MessageParser<T> parser, Func<PlayerSessionContext, T, CancellationToken, Task> handler)
            where T : IMessage<T>
        {
            var msgId = MessageRegistry.GetCsMessageId<T>();
            map[msgId] = new HandlerEntry((ctx, body, ct) =>
            {
                var msg = parser.ParseFrom(body.Span);
                return handler(ctx, msg, ct);
            }, AcquirePlayerLock: false);
        }

        void RegisterUnlockedVt<T>(MessageParser<T> parser, Func<PlayerSessionContext, T, CancellationToken, ValueTask> handler)
            where T : IMessage<T>
        {
            RegisterUnlocked(parser, (ctx, msg, ct) => handler(ctx, msg, ct).AsTask());
        }

        // --- M0: Player / Keepalive / Friend chat ---
        RegisterUnlockedVt(CS_PING.Parser, playerHandlers.OnPingAsync);
        RegisterVt(CS_FLUSH_SYNC.Parser, playerHandlers.OnFlushSyncAsync);
        RegisterVt(CS_FRIEND_CHAT_LIST_SIMPLE_SYNC.Parser, socialAndFriendHandlers.OnFriendChatListSimpleSyncAsync);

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

        // --- M1: GM Command (acquires per-UID player lock internally for player-scoped commands) ---
        RegisterUnlocked(CS_GM_COMMAND.Parser, gmCommandService.OnGmCommandAsync);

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

        // --- M3: Equip, Gem & Weapon-Gem (19) ---
        Register(CS_EQUIP_PUTON.Parser, equipAndGemHandlers.OnEquipPutOnAsync);
        Register(CS_EQUIP_PUTOFF.Parser, equipAndGemHandlers.OnEquipPutOffAsync);
        Register(CS_EQUIP_MEDICINE_MODIFY.Parser, equipAndGemHandlers.OnEquipMedicineModifyAsync);
        Register(CS_EQUIP_RECYCLE.Parser, equipAndGemHandlers.OnEquipRecycleAsync);
        Register(CS_EQUIP_ENHANCE.Parser, equipAndGemHandlers.OnEquipEnhanceAsync);
        Register(CS_EQUIP_PRODUCE.Parser, equipAndGemHandlers.OnEquipProduceAsync);
        Register(CS_EQUIP_SET_FORMULA_CHAIN_ID.Parser, equipAndGemHandlers.OnEquipSetFormulaChainIdAsync);
        Register(CS_EQUIP_CREATE_PRESET_GROUP.Parser, equipAndGemHandlers.OnEquipCreatePresetGroupAsync);
        Register(CS_EQUIP_APPLY_PRESET_GROUP.Parser, equipAndGemHandlers.OnEquipApplyPresetGroupAsync);
        Register(CS_EQUIP_DELETE_PRESET_GROUP.Parser, equipAndGemHandlers.OnEquipDeletePresetGroupAsync);
        Register(CS_EQUIP_RENAME_PRESET_GROUP.Parser, equipAndGemHandlers.OnEquipRenamePresetGroupAsync);
        Register(CS_EQUIP_PRESET_GROUP_PIN_TO_TOP.Parser, equipAndGemHandlers.OnEquipPresetGroupPinToTopAsync);
        Register(CS_EQUIP_READ_PRESET_DELETE_NOTIFY.Parser, equipAndGemHandlers.OnEquipReadPresetDeleteNotifyAsync);
        Register(CS_GEM_RECAST.Parser, equipAndGemHandlers.OnGemRecastAsync);
        Register(CS_GEM_ENHANCE.Parser, equipAndGemHandlers.OnGemEnhanceAsync);
        Register(CS_GEM_DISMANTLE.Parser, equipAndGemHandlers.OnGemDismantleAsync);
        Register(CS_WEAPON_ATTACH_GEM.Parser, equipAndGemHandlers.OnWeaponAttachGemAsync);
        Register(CS_WEAPON_DETACH_GEM.Parser, equipAndGemHandlers.OnWeaponDetachGemAsync);
        Register(CS_WEAPON_SET_GEM_WISH_LIST.Parser, equipAndGemHandlers.OnWeaponSetGemWishListAsync);

        // --- M3: Spaceship / Base (51) ---
        Register(CS_SPACESHIP_BUILD_ROOM.Parser, spaceshipHandlers.OnBuildRoomAsync);
        Register(CS_SPACESHIP_LEVEL_UP_ROOM.Parser, spaceshipHandlers.OnLevelUpRoomAsync);
        Register(CS_SPACESHIP_DECONSTRUCT_ROOM.Parser, spaceshipHandlers.OnDeconstructRoomAsync);
        Register(CS_SPACESHIP_STATION_CHAR.Parser, spaceshipHandlers.OnStationCharAsync);
        Register(CS_SPACESHIP_SET_STATION_CHAR.Parser, spaceshipHandlers.OnSetStationCharAsync);
        Register(CS_SPACESHIP_EDIT_SCHEDULE.Parser, spaceshipHandlers.OnEditScheduleAsync);
        Register(CS_SPACESHIP_MANUAL_SWITCH_CHARLIST.Parser, spaceshipHandlers.OnManualSwitchCharlistAsync);
        Register(CS_SPACESHIP_MODIFY_TEAM.Parser, spaceshipHandlers.OnModifyTeamAsync);
        Register(CS_SPACESHIP_STATION_CHAR_CHANGE_WORK_STATE.Parser, spaceshipHandlers.OnStationCharChangeWorkStateAsync);
        Register(CS_SPACESHIP_PRESENT_GIFT_TO_CHAR.Parser, spaceshipHandlers.OnPresentGiftToCharAsync);
        Register(CS_SPACESHIP_RECV_GIFT_FROM_CHAR.Parser, spaceshipHandlers.OnRecvGiftFromCharAsync);
        Register(CS_SPACESHIP_MANUFACTURING_STATION_START.Parser, spaceshipHandlers.OnManufacturingStationStartAsync);
        Register(CS_SPACESHIP_MANUFACTURING_STATION_COLLECT.Parser, spaceshipHandlers.OnManufacturingStationCollectAsync);
        Register(CS_SPACESHIP_MANUFACTURING_STATION_CANCEL.Parser, spaceshipHandlers.OnManufacturingStationCancelAsync);
        Register(CS_SPACESHIP_MANUFACTURING_STATION_CHANGE_ORDER.Parser, spaceshipHandlers.OnManufacturingStationChangeOrderAsync);
        Register(CS_SPACESHIP_GROW_CABIN_BREED.Parser, spaceshipHandlers.OnGrowCabinBreedAsync);
        Register(CS_SPACESHIP_GROW_CABIN_SOW.Parser, spaceshipHandlers.OnGrowCabinSowAsync);
        Register(CS_SPACESHIP_GROW_CABIN_HARVEST.Parser, spaceshipHandlers.OnGrowCabinHarvestAsync);
        Register(CS_SPACESHIP_GROW_CABIN_CANCEL.Parser, spaceshipHandlers.OnGrowCabinCancelAsync);
        Register(CS_SPACESHIP_GROW_CABIN_CLEAR_PREVIEW_RECIPE.Parser, spaceshipHandlers.OnGrowCabinClearPreviewRecipeAsync);
        Register(CS_SPACESHIP_VISIT_REQ.Parser, spaceshipHandlers.OnVisitReqAsync);
        Register(CS_SPACESHIP_LEAVE_VISIT_REQ.Parser, spaceshipHandlers.OnLeaveVisitReqAsync);
        Register(CS_SPACESHIP_HELP_ROOM.Parser, spaceshipHandlers.OnHelpRoomAsync);
        Register(CS_SPACESHIP_USE_HELP_CREDIT.Parser, spaceshipHandlers.OnUseHelpCreditAsync);
        Register(CS_FRIEND_VISIT_SPACESHIP.Parser, spaceshipHandlers.OnFriendVisitSpaceshipAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_RECV_CLUE.Parser, spaceshipHandlers.OnGuestRoomRecvClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_RECV_FRIEND_CLUE.Parser, spaceshipHandlers.OnGuestRoomRecvFriendClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_PRESENT_FRIEND_CLUE.Parser, spaceshipHandlers.OnGuestRoomPresentFriendClueAsync);
        Register(CS_SPACESHIP_BATCH_PRESENT_CLUE.Parser, spaceshipHandlers.OnBatchPresentClueAsync);
        Register(CS_SPACESHIP_AUTO_PLACE_CLUE.Parser, spaceshipHandlers.OnAutoPlaceClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_PLACE_CLUE.Parser, spaceshipHandlers.OnGuestRoomPlaceClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_CANCEL_PLACE_CLUE.Parser, spaceshipHandlers.OnGuestRoomCancelPlaceClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_DELETE_CLUE.Parser, spaceshipHandlers.OnGuestRoomDeleteClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_READ_CLUE.Parser, spaceshipHandlers.OnGuestRoomReadClueAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_GET_CLUE_INFO.Parser, spaceshipHandlers.OnGuestRoomGetClueInfoAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_OPEN_INFO_EXCHANGE.Parser, spaceshipHandlers.OnGuestRoomOpenInfoExchangeAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_SETTLE_INFO_EXCHANGE.Parser, spaceshipHandlers.OnGuestRoomSettleInfoExchangeAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_JOIN_FRIEND_INFO_EXCHANGE.Parser, spaceshipHandlers.OnGuestRoomJoinFriendInfoExchangeAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_SET_CHAR_PICTURE_LIST.Parser, spaceshipHandlers.OnGuestRoomSetCharPictureListAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_SET_PLAYING_MUSIC.Parser, spaceshipHandlers.OnGuestRoomSetPlayingMusicAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_QUERY_VISIT_LIST.Parser, spaceshipHandlers.OnGuestRoomQueryVisitListAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_RECV_VISIT_LIST_REWARD.Parser, spaceshipHandlers.OnGuestRoomRecvVisitListRewardAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_WEAPON_CHANGE.Parser, spaceshipHandlers.OnGuestRoomWeaponChangeAsync);
        Register(CS_SPACESHIP_GUEST_ROOM_CHAR_CHANGE.Parser, spaceshipHandlers.OnGuestRoomCharChangeAsync);
        Register(CS_SPACESHIP_EXPEDITION_START.Parser, spaceshipHandlers.OnExpeditionStartAsync);
        Register(CS_SPACESHIP_EXPEDITION_CANCEL.Parser, spaceshipHandlers.OnExpeditionCancelAsync);
        Register(CS_SPACESHIP_EXPEDITION_COLLECT.Parser, spaceshipHandlers.OnExpeditionCollectAsync);
        Register(CS_SPACESHIP_EXPEDITION_REFRESH.Parser, spaceshipHandlers.OnExpeditionRefreshAsync);
        Register(CS_SPACESHIP_SHOWCASE_MODIFY.Parser, spaceshipHandlers.OnShowcaseModifyAsync);
        Register(CS_SPACESHIP_ONE_KEY_HARVEST.Parser, spaceshipHandlers.OnOneKeyHarvestAsync);
        Register(CS_ITEM_BAG_CHG_SPACESHIP_CHAPTER.Parser, spaceshipHandlers.OnChgSpaceshipChapterAsync);

        // --- M3: World POIs, Map Marks, Scene QoL, KiteStation, DomainDepot, RecycleBin (32) ---
        Register(CS_SCENE_STATIC_MAP_MARK_UPDATE.Parser, worldPoiAndExplorationHandlers.OnStaticMapMarkUpdateAsync);
        Register(CS_SCENE_SET_TRACK_POINT.Parser, worldPoiAndExplorationHandlers.OnSetTrackPointAsync);
        Register(CS_SCENE_DYNAMIC_MAP_MARK_ADD.Parser, worldPoiAndExplorationHandlers.OnDynamicMapMarkAddAsync);
        Register(CS_SCENE_DYNAMIC_MAP_MARK_DELETE.Parser, worldPoiAndExplorationHandlers.OnDynamicMapMarkDeleteAsync);
        Register(CS_SCENE_DYNAMIC_MAP_MARK_UPDATE.Parser, worldPoiAndExplorationHandlers.OnDynamicMapMarkUpdateAsync);
        Register(CS_SCENE_TELEPORT_FINISH.Parser, worldPoiAndExplorationHandlers.OnTeleportFinishAsync);
        Register(CS_SCENE_GET_UNSTUCK_REQ.Parser, worldPoiAndExplorationHandlers.OnGetUnstuckReqAsync);
        Register(CS_SCENE_SET_LAST_RECORD_CAMPID.Parser, worldPoiAndExplorationHandlers.OnSetLastRecordCampIdAsync);
        Register(CS_SCENE_SET_SAFE_ZONE.Parser, worldPoiAndExplorationHandlers.OnSetSafeZoneAsync);
        Register(CS_SCENE_INTERACT_SP_INTERACTIVE_LIST.Parser, worldPoiAndExplorationHandlers.OnInteractSpInteractiveListAsync);
        Register(CS_SCENE_SUBMIT_ETHER.Parser, worldPoiAndExplorationHandlers.OnSubmitEtherAsync);
        Register(CS_SCENE_INTERACT_NPC.Parser, worldPoiAndExplorationHandlers.OnInteractNpcAsync);
        Register(CS_SCENE_SET_INTERACTIVE_CLIENT_META.Parser, worldPoiAndExplorationHandlers.OnSetInteractiveClientMetaAsync);
        Register(CS_KITE_STATION_LEVEL_UP.Parser, worldPoiAndExplorationHandlers.OnKiteStationLevelUpAsync);
        Register(CS_KITE_STATION_ACCEPT_TASK.Parser, worldPoiAndExplorationHandlers.OnKiteStationAcceptTaskAsync);
        Register(CS_KITE_STATION_COLLECT_REWARD.Parser, worldPoiAndExplorationHandlers.OnKiteStationCollectRewardAsync);
        Register(CS_DOMAIN_DEPOT_UNLOCK_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotUnlockAsync);
        Register(CS_DOMAIN_DEPOT_LEVEL_UPGRADE_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotLevelUpgradeAsync);
        Register(CS_REDUCE_CARGO_INTEGRITY_REQ.Parser, worldPoiAndExplorationHandlers.OnReduceCargoIntegrityAsync);
        Register(CS_DOMAIN_DEPOT_PACK_ITEM_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotPackItemAsync);
        Register(CS_DOMAIN_DEPOT_SELECT_BUYER_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotSelectBuyerAsync);
        Register(CS_DOMAIN_DEPOT_FETCH_DELEGATE_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotFetchDelegateAsync);
        Register(CS_DOMAIN_DEPOT_DELEGATE_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotDelegateAsync);
        Register(CS_DOMAIN_DEPOT_SELECT_BUYER_AND_DELEGATE_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotSelectBuyerAndDelegateAsync);
        Register(CS_DOMAIN_DEPOT_TAKE_DELEGATE_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotTakeDelegateAsync);
        Register(CS_DOMAIN_DEPOT_RECV_PACKAGE_FOR_DELIVER_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotRecvPackageForDeliverAsync);
        Register(CS_DOMAIN_DEPOT_SEND_PACKAGE_FOR_DELIVER_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotSendPackageForDeliverAsync);
        Register(CS_DOMAIN_DEPOT_COLLECT_DELEGATE_REWARD_REQ.Parser, worldPoiAndExplorationHandlers.OnDomainDepotCollectDelegateRewardAsync);
        Register(CS_RECYCLE_BIN_UNLOCK.Parser, worldPoiAndExplorationHandlers.OnRecycleBinUnlockAsync);
        Register(CS_RECYCLE_BIN_LEVEL_UP.Parser, worldPoiAndExplorationHandlers.OnRecycleBinLevelUpAsync);
        Register(CS_RECYCLE_BIN_COLLECT.Parser, worldPoiAndExplorationHandlers.OnRecycleBinCollectAsync);
        Register(CS_RECYCLE_BIN_COLLECT_ALL.Parser, worldPoiAndExplorationHandlers.OnRecycleBinCollectAllAsync);

        // --- M3: Mail, RedDot & Battle Pass (18) ---
        Register(CS_GET_MAIL.Parser, mailRedDotAndBpHandlers.OnGetMailAsync);
        Register(CS_READ_MAIL.Parser, mailRedDotAndBpHandlers.OnReadMailAsync);
        Register(CS_DELETE_MAIL.Parser, mailRedDotAndBpHandlers.OnDeleteMailAsync);
        Register(CS_DELETE_ALL_MAIL.Parser, mailRedDotAndBpHandlers.OnDeleteAllMailAsync);
        Register(CS_GET_MAIL_ATTACHMENT.Parser, mailRedDotAndBpHandlers.OnGetMailAttachmentAsync);
        Register(CS_GET_ALL_MAIL_ATTACHMENT.Parser, mailRedDotAndBpHandlers.OnGetAllMailAttachmentAsync);
        Register(CS_MARK_STAR_MAIL.Parser, mailRedDotAndBpHandlers.OnMarkStarMailAsync);
        Register(CS_RED_DOT_READ_MAIL.Parser, mailRedDotAndBpHandlers.OnRedDotReadMailAsync);
        Register(CS_REMOVE_ITEM_NEW_TAGS.Parser, mailRedDotAndBpHandlers.OnRemoveItemNewTagsAsync);
        Register(CS_RED_DOT_READ_FORMULA.Parser, mailRedDotAndBpHandlers.OnRedDotReadFormulaAsync);
        Register(CS_RED_DOT_READ_CHAR_DOC.Parser, mailRedDotAndBpHandlers.OnRedDotReadCharDocAsync);
        Register(CS_RED_DOT_READ_CHAR_VOICE.Parser, mailRedDotAndBpHandlers.OnRedDotReadCharVoiceAsync);
        Register(CS_RED_DOT_READ_EQUIP_FORMULA.Parser, mailRedDotAndBpHandlers.OnRedDotReadEquipFormulaAsync);
        Register(CS_RED_DOT_READ_WEEK_RAID_MISSION.Parser, mailRedDotAndBpHandlers.OnRedDotReadWeekRaidMissionAsync);
        Register(CS_BP_TAKE_TRACK_REWARD.Parser, mailRedDotAndBpHandlers.OnBpTakeTrackRewardAsync);
        Register(CS_BP_TAKE_TASK_REWARD.Parser, mailRedDotAndBpHandlers.OnBpTakeTaskRewardAsync);
        Register(CS_BP_BUY_LEVEL.Parser, mailRedDotAndBpHandlers.OnBpBuyLevelAsync);
        Register(CS_BP_BUY_ORIGINIUM_TRACK.Parser, mailRedDotAndBpHandlers.OnBpBuyOriginiumTrackAsync);

        // --- M4: Factory Advanced — Hub Transport Routes, Soil, Blueprints, Store/Sewage/Wonder/Decorate/Scope (26) ---
        Register(CS_FACTORY_HUB_TRANSPORT_ROUTE_SET.Parser, factoryAdvancedHandlers.OnHubTransportRouteSetAsync);
        Register(CS_FACTORY_HUB_TRANSPORT_ROUTE_RESET.Parser, factoryAdvancedHandlers.OnHubTransportRouteResetAsync);
        Register(CS_FACTORY_HUB_TRANSPORT_ROUTE_RESTART.Parser, factoryAdvancedHandlers.OnHubTransportRouteRestartAsync);
        Register(CS_FACTORY_SOIL_FERTILIZE.Parser, factoryAdvancedHandlers.OnSoilFertilizeAsync);
        Register(CS_FACTORY_SOIL_RECLAIM.Parser, factoryAdvancedHandlers.OnSoilReclaimAsync);
        Register(CS_FACTORY_SOIL_WATER.Parser, factoryAdvancedHandlers.OnSoilWaterAsync);
        Register(CS_FACTORY_SOIL_HARVEST.Parser, factoryAdvancedHandlers.OnSoilHarvestAsync);
        Register(CS_FACTORY_SOIL_SET_AI_OPTION.Parser, factoryAdvancedHandlers.OnSoilSetAiOptionAsync);
        Register(CS_FACTORY_SOIL_MGR_LEVEL_UP.Parser, factoryAdvancedHandlers.OnSoilMgrLevelUpAsync);
        Register(CS_FACTORY_SOIL_TRANSPORT_DEPOT_TO_FACTORY.Parser, factoryAdvancedHandlers.OnSoilTransportDepotToFactoryAsync);
        Register(CS_FACTORY_SAVE_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnSaveBluePrintAsync);
        Register(CS_FACTORY_MODIFY_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnModifyBluePrintAsync);
        Register(CS_FACTORY_DEL_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnDelBluePrintAsync);
        Register(CS_FACTORY_USE_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnUseBluePrintAsync);
        Register(CS_FACTORY_REVIEW_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnReviewBluePrintAsync);
        Register(CS_FACTORY_SHARE_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnShareBluePrintAsync);
        Register(CS_FACTORY_QUERY_SHARED_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnQuerySharedBluePrintAsync);
        Register(CS_FACTORY_FETCH_GIFT_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnFetchGiftBluePrintAsync);
        Register(CS_FACTORY_REPORT_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnReportBluePrintAsync);
        Register(CS_FACTORY_QUERY_GIFT_BLUE_PRINT.Parser, factoryAdvancedHandlers.OnQueryGiftBluePrintAsync);
        Register(CS_FACTORY_SET_BLUE_PRINT_FLAG.Parser, factoryAdvancedHandlers.OnSetBluePrintFlagAsync);
        Register(CS_FACTORY_PANEL_STORE_BUY.Parser, factoryAdvancedHandlers.OnPanelStoreBuyAsync);
        Register(CS_FACTORY_SEWAGE_TREAT_PLANT_LEVEL_UP.Parser, factoryAdvancedHandlers.OnSewageTreatPlantLevelUpAsync);
        Register(CS_FACTORY_WONDER_TAKE_REWARD.Parser, factoryAdvancedHandlers.OnWonderTakeRewardAsync);
        Register(CS_FACTORY_DECORATE_OBTAIN.Parser, factoryAdvancedHandlers.OnDecorateObtainAsync);
        Register(CS_FACTORY_SCOPE_OPTION_SET.Parser, factoryAdvancedHandlers.OnScopeOptionSetAsync);

        // --- M4: WorldEnergyPoint, Settlement, DomainDev, PRTS, Achieve, CheckIn/Calendar, Take*, Birthday (21) ---
        Register(CS_WORLD_ENERGY_POINT_REQ_GROUP_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnWorldEnergyPointReqGroupRewardAsync);
        Register(CS_WORLD_ENERGY_POINT_SET_TERMS.Parser, worldEnergySettlementAndProfileHandlers.OnWorldEnergyPointSetTermsAsync);
        Register(CS_WORLD_ENERGY_POINT_ABANDON_GROUP_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnWorldEnergyPointAbandonGroupRewardAsync);
        Register(CS_SETTLEMENT_SET_OFFICER.Parser, worldEnergySettlementAndProfileHandlers.OnSettlementSetOfficerAsync);
        Register(CS_SETTLEMENT_SELL_ITEM.Parser, worldEnergySettlementAndProfileHandlers.OnSettlementSellItemAsync);
        Register(CS_DOMAIN_DEVELOPMENT_READ_VERSION_INFO.Parser, worldEnergySettlementAndProfileHandlers.OnDomainDevReadVersionInfoAsync);
        Register(CS_DOMAIN_DEVELOPMENT_TAKE_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnDomainDevTakeRewardAsync);
        Register(CS_PRTS_MARK_READ.Parser, worldEnergySettlementAndProfileHandlers.OnPrtsMarkReadAsync);
        Register(CS_PRTS_MARK_TERMINAL_READ.Parser, worldEnergySettlementAndProfileHandlers.OnPrtsMarkTerminalReadAsync);
        Register(CS_PRTS_RICH_CONTENT_READ.Parser, worldEnergySettlementAndProfileHandlers.OnPrtsRichContentReadAsync);
        Register(CS_PRTS_FINISH_INVESTIGATE.Parser, worldEnergySettlementAndProfileHandlers.OnPrtsFinishInvestigateAsync);
        Register(CS_ACHIEVE_DISPLAY_INFO_CHANGE.Parser, worldEnergySettlementAndProfileHandlers.OnAchieveDisplayInfoChangeAsync);
        Register(CS_DAILY_CHECKIN.Parser, worldEnergySettlementAndProfileHandlers.OnDailyCheckinAsync);
        Register(CS_CALENDAR_CHECKIN.Parser, worldEnergySettlementAndProfileHandlers.OnCalendarCheckinAsync);
        Register(CS_TAKE_ACTIVITY_MILESTONE_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnTakeActivityMilestoneRewardAsync);
        Register(CS_TAKE_ADVENTURE_TASK_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnTakeAdventureTaskRewardAsync);
        Register(CS_TAKE_ALL_ADVENTURE_TASK_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnTakeAllAdventureTaskRewardAsync);
        Register(CS_TAKE_ALL_ACTIVATION_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnTakeAllActivationRewardAsync);
        Register(CS_TAKE_ADVENTURE_BOOK_STAGE_REWARD.Parser, worldEnergySettlementAndProfileHandlers.OnTakeAdventureBookStageRewardAsync);
        Register(CS_BIRTHDAY_SET_REQ.Parser, worldEnergySettlementAndProfileHandlers.OnBirthdaySetAsync);
        Register(CS_BIRTHDAY_SET_VISIBILITY_REQ.Parser, worldEnergySettlementAndProfileHandlers.OnBirthdaySetVisibilityAsync);

        // --- M4: CharBag, Shop & ItemBag Extras (17) ---
        Register(CS_CHAR_BAG_SET_TEAM_COMBO_SKILL_ORDER.Parser, charShopAndBagExtrasHandlers.OnSetTeamComboSkillOrderAsync);
        Register(CS_CHAR_BAG_RELEASE_NPC_TEAMMATES_FROM_AI_CONTROL.Parser, charShopAndBagExtrasHandlers.OnReleaseNpcTeammatesFromAiControlAsync);
        Register(CS_CHAR_BAG_SET_TEAM_RECORD.Parser, charShopAndBagExtrasHandlers.OnSetTeamRecordAsync);
        Register(CS_CHAR_BAG_SET_TEAM_RECORD_COMBO_SKILL_ORDER.Parser, charShopAndBagExtrasHandlers.OnSetTeamRecordComboSkillOrderAsync);
        Register(CS_CHAR_BAG_SET_CULTIVATE_PLAN.Parser, charShopAndBagExtrasHandlers.OnSetCultivatePlanAsync);
        Register(CS_CHAR_BAG_SET_PRIORITY_LIST.Parser, charShopAndBagExtrasHandlers.OnSetPriorityListAsync);
        Register(CS_SHOP_DOMAIN_CHANNEL_LEVEL_UP.Parser, charShopAndBagExtrasHandlers.OnShopDomainChannelLevelUpAsync);
        Register(CS_SHOP_SWAP_CHAR_POTENTIAL_UP.Parser, charShopAndBagExtrasHandlers.OnShopSwapCharPotentialUpAsync);
        Register(CS_SHOP_QUERY_FRIEND_GOODS_PRICE.Parser, charShopAndBagExtrasHandlers.OnShopQueryFriendGoodsPriceAsync);
        Register(CS_SHOP_QUERY_FRIEND_SHOP.Parser, charShopAndBagExtrasHandlers.OnShopQueryFriendShopAsync);
        Register(CS_ITEM_BAG_DESTROY_IN_FACTORY_DEPOT.Parser, charShopAndBagExtrasHandlers.OnDestroyInFactoryDepotAsync);
        Register(CS_ITEM_BAG_DUMP_BOTTLE_IN_BAG.Parser, charShopAndBagExtrasHandlers.OnDumpBottleInBagAsync);
        Register(CS_ITEM_BAG_DUMP_BOTTLE_IN_FACTORY_DEPOT.Parser, charShopAndBagExtrasHandlers.OnDumpBottleInFactoryDepotAsync);
        Register(CS_ITEM_BAG_TAKEOUT_LOST_AND_FOUND.Parser, charShopAndBagExtrasHandlers.OnTakeoutLostAndFoundAsync);
        Register(CS_ITEM_BAG_SET_BATCH_MOVE_FLAG.Parser, charShopAndBagExtrasHandlers.OnSetBatchMoveFlagAsync);
        Register(CS_ITEM_BAG_SPRAY_TO_BUILDING.Parser, charShopAndBagExtrasHandlers.OnSprayToBuildingAsync);
        Register(CS_ITEM_BAG_LT_ITEMS_EXPIRE_CONFIRM_REQ.Parser, charShopAndBagExtrasHandlers.OnLtItemsExpireConfirmAsync);

        // --- M5: Scene Scripts, Game Mechanics & Dungeon Extras (33) ---
        Register(CS_SCENE_MONSTER_SPAWNER_BEGIN_WAVE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneMonsterSpawnerBeginWaveAsync);
        Register(CS_SCENE_MONSTER_SPAWNER_WAVE_CONFIRM_COMPLETE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneMonsterSpawnerWaveConfirmCompleteAsync);
        Register(CS_SCENE_LEAVE_PLANE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneLeavePlaneAsync);
        Register(CS_SCENE_SET_LEVEL_SCRIPT_ACTIVE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneSetLevelScriptActiveAsync);
        Register(CS_SCENE_SET_LEVEL_SCRIPT_START.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneSetLevelScriptStartAsync);
        Register(CS_SCENE_LEVEL_SCRIPT_EVENT_TRIGGER.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneLevelScriptEventTriggerAsync);
        Register(CS_SCENE_INTERACTIVE_EVENT_TRIGGER.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneInteractiveEventTriggerAsync);
        Register(CS_SCENE_SPAWN_SUMMON.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneSpawnSummonAsync);
        Register(CS_SCENE_INTERACT_TREE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneInteractTreeAsync);
        Register(CS_SCENE_SET_LAST_SAFE_ZONE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneSetLastSafeZoneAsync);
        Register(CS_SCENE_CLEAR_LAST_SAFE_ZONE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneClearLastSafeZoneAsync);
        Register(CS_SCENE_UPDATE_SCRIPT_TASK_PROGRESS.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneUpdateScriptTaskProgressAsync);
        Register(CS_SCENE_TOUCH_TRIGGER_VOLUME_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneTouchTriggerVolumeReqAsync);
        Register(CS_SCENE_REFRESH_LS_INTERACTIVE_META_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneRefreshLsInteractiveMetaReqAsync);
        Register(CS_SCENE_CLEAR_CHECKPOINT.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneClearCheckpointAsync);
        Register(CS_SCENE_SUBMIT_ITEM.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSceneSubmitItemAsync);
        Register(CS_GAME_MECHANICS_REQ_ACTIVE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsReqActiveAsync);
        Register(CS_GAME_MECHANICS_DIRECT_REWARD_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsDirectRewardReqAsync);
        Register(CS_GAME_MECHANICS_NTF_INST_PREPARE_FINISH.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsNtfInstPrepareFinishAsync);
        Register(CS_GAME_MECHANICS_REQ_SET_CUSTOM_REWARD_INDEX.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsReqSetCustomRewardIndexAsync);
        Register(CS_GAME_MECHANICS_REQ_STOP.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsReqStopAsync);
        Register(CS_GAME_MECHANICS_CONFIRM_LEAVE_GAME_INST.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsConfirmLeaveGameInstAsync);
        Register(CS_GAME_MECHANICS_NTF_INST_PRE_COMPLETION_ACK.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameMechanicsNtfInstPreCompletionAckAsync);
        Register(CS_GAME_TIME_FREEZE_START_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameTimeFreezeStartReqAsync);
        Register(CS_GAME_TIME_FREEZE_END_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnGameTimeFreezeEndReqAsync);
        Register(CS_DUNGEON_RESTORE_AP.Parser, sceneScriptsAndDungeonExtrasHandlers.OnDungeonRestoreApAsync);
        Register(CS_DUNGEON_TOUCH_ENTRANCE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnDungeonTouchEntranceAsync);
        Register(CS_ENTER_TRAIN_DUNGEON.Parser, sceneScriptsAndDungeonExtrasHandlers.OnEnterTrainDungeonAsync);
        Register(CS_FOCUS_MODE_ENTER_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnFocusModeEnterReqAsync);
        Register(CS_FOCUS_MODE_LEAVE_REQ.Parser, sceneScriptsAndDungeonExtrasHandlers.OnFocusModeLeaveReqAsync);
        Register(CS_CONTINGENCY_CONTRACT_SET_TAG.Parser, sceneScriptsAndDungeonExtrasHandlers.OnContingencyContractSetTagAsync);
        Register(CS_PARKOUR_DUNGEON_COLLECT_INTERACTIVE.Parser, sceneScriptsAndDungeonExtrasHandlers.OnParkourDungeonCollectInteractiveAsync);
        Register(CS_SEASON_TOWER_DUNGEON_RECEIVE_GAME_ACHIEVE_REWARD.Parser, sceneScriptsAndDungeonExtrasHandlers.OnSeasonTowerDungeonReceiveGameAchieveRewardAsync);

        // --- M5: Profile, SNS, Wiki, NPC Meta & System/QoL (29) ---
        Register(CS_FRIEND_USER_AVATAR_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendUserAvatarModifyAsync);
        Register(CS_FRIEND_USER_AVATAR_FRAME_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendUserAvatarFrameModifyAsync);
        Register(CS_FRIEND_SIGNATURE_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendSignatureModifyAsync);
        Register(CS_FRIEND_DISPLAY_CHAR_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendDisplayCharModifyAsync);
        Register(CS_FRIEND_BUSINESS_CARD_TOPIC_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendBusinessCardTopicModifyAsync);
        Register(CS_FRIEND_BUSINESS_CARD_EXPAND_FLAG_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendBusinessCardExpandFlagModifyAsync);
        Register(CS_FRIEND_SET_HIDE_SEASON_TOWER_RECORD_FLAG_MODIFY.Parser, profileSnsWikiAndSystemHandlers.OnFriendSetHideSeasonTowerRecordFlagModifyAsync);
        RegisterVt(CS_FRIEND_BUSINESS_CARD_QUERY.Parser, profileSnsWikiAndSystemHandlers.OnFriendBusinessCardQueryAsync);
        RegisterVt(CS_FRIEND_SROLE_CHAR_QUERY.Parser, profileSnsWikiAndSystemHandlers.OnFriendSroleCharQueryAsync);
        RegisterVt(CS_SNS_GET_LIST.Parser, profileSnsWikiAndSystemHandlers.OnSnsGetListAsync);
        Register(CS_SNS_CHAT_DIALOG_JUMP.Parser, profileSnsWikiAndSystemHandlers.OnSnsChatDialogJumpAsync);
        Register(CS_SNS_FINISH_DIALOG.Parser, profileSnsWikiAndSystemHandlers.OnSnsFinishDialogAsync);
        Register(CS_SNS_READ_DIALOG.Parser, profileSnsWikiAndSystemHandlers.OnSnsReadDialogAsync);
        Register(CS_UNLOCK_WIKI.Parser, profileSnsWikiAndSystemHandlers.OnUnlockWikiAsync);
        Register(CS_MARK_WIKI_READ.Parser, profileSnsWikiAndSystemHandlers.OnMarkWikiReadAsync);
        Register(CS_NPC_SET_META_DATA_REQ.Parser, profileSnsWikiAndSystemHandlers.OnNpcSetMetaDataAsync);
        Register(CS_NPC_BATCH_SET_META_DATA_REQ.Parser, profileSnsWikiAndSystemHandlers.OnNpcBatchSetMetaDataAsync);
        Register(CS_SET_CLIENT_SETTING.Parser, profileSnsWikiAndSystemHandlers.OnSetClientSettingAsync);
        Register(CS_UPDATE_CLIENT_LANGUAGE.Parser, profileSnsWikiAndSystemHandlers.OnUpdateClientLanguageAsync);
        Register(CS_SET_NEW_MISSION_TAG_DONE.Parser, profileSnsWikiAndSystemHandlers.OnSetNewMissionTagDoneAsync);
        Register(CS_STAT_REQ_INC_STAT.Parser, profileSnsWikiAndSystemHandlers.OnStatReqIncStatAsync);
        Register(CS_STAT_REQ_SET_STAT.Parser, profileSnsWikiAndSystemHandlers.OnStatReqSetStatAsync);
        Register(CS_COMPLETE_MINI_GAME.Parser, profileSnsWikiAndSystemHandlers.OnCompleteMiniGameAsync);
        Register(CS_PHOTO_GAIN_REWARD.Parser, profileSnsWikiAndSystemHandlers.OnPhotoGainRewardAsync);
        Register(CS_MONTHLYCARD_CONFIRM_REWARD.Parser, profileSnsWikiAndSystemHandlers.OnMonthlyCardConfirmRewardAsync);
        Register(CS_DO_SKIP_CHAPTER.Parser, profileSnsWikiAndSystemHandlers.OnDoSkipChapterAsync);
        RegisterVt(CS_CHECK_SENSITIVE.Parser, profileSnsWikiAndSystemHandlers.OnCheckSensitiveAsync);
        Register(CS_SYNC_LOGICAL_TS.Parser, profileSnsWikiAndSystemHandlers.OnSyncLogicalTsAsync);
        Register(CS_LOGOUT.Parser, profileSnsWikiAndSystemHandlers.OnLogoutAsync);

        // --- M5: Ranch, Shooting Range, Week Raid, Gambling, Racing & Activities (46) ---
        Register(CS_RANCH_UNLOCK_STABLE.Parser, ranchRaidGamblingAndActivityHandlers.OnRanchUnlockStableAsync);
        Register(CS_RANCH_APPLY_ANIMAL.Parser, ranchRaidGamblingAndActivityHandlers.OnRanchApplyAnimalAsync);
        Register(CS_RANCH_FEED_STABLE_ANIMAL.Parser, ranchRaidGamblingAndActivityHandlers.OnRanchFeedStableAnimalAsync);
        Register(CS_RANCH_TAKE_PRODUCT.Parser, ranchRaidGamblingAndActivityHandlers.OnRanchTakeProductAsync);
        Register(CS_RANCH_AUTO_FEED.Parser, ranchRaidGamblingAndActivityHandlers.OnRanchAutoFeedAsync);
        Register(CS_RANCH_SWITCH_AUTO_FEED_ID.Parser, ranchRaidGamblingAndActivityHandlers.OnRanchSwitchAutoFeedIdAsync);
        Register(CS_SHOOTING_RANGE_SAVE_CHIP_CONFIG.Parser, ranchRaidGamblingAndActivityHandlers.OnShootingRangeSaveChipConfigAsync);
        Register(CS_SHOOTING_RANGE_GET_CHALLENGE_AFFIX_INFO.Parser, ranchRaidGamblingAndActivityHandlers.OnShootingRangeGetChallengeAffixInfoAsync);
        Register(CS_SHOOTING_RANGE_LEVEL_UP.Parser, ranchRaidGamblingAndActivityHandlers.OnShootingRangeLevelUpAsync);
        Register(CS_WEEK_RAID_READ_VERSION.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidReadVersionAsync);
        Register(CS_WEEK_RAID_BATTLE_PASS_RECEIVE_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidBattlePassReceiveRewardAsync);
        Register(CS_WEEK_RAID_PICTORIAL_RECEIVE_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidPictorialReceiveRewardAsync);
        Register(CS_WEEK_RAID_REFRESH_MISSION.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidRefreshMissionAsync);
        Register(CS_WEEK_RAID_COMPLETE_MISSION.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidCompleteMissionAsync);
        Register(CS_WEEK_RAID_SET_PIN_MISSION.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidSetPinMissionAsync);
        Register(CS_WEEK_RAID_SET_BOMB_COUNT.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidSetBombCountAsync);
        Register(CS_WEEK_RAID_TRIGGER_REGION.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidTriggerRegionAsync);
        Register(CS_WEEK_RAID_LEAVE.Parser, ranchRaidGamblingAndActivityHandlers.OnWeekRaidLeaveAsync);
        Register(CS_GAMBLING_BATTLE_START.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingBattleStartAsync);
        Register(CS_GAMBLING_BATTLE_DRAW.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingBattleDrawAsync);
        Register(CS_GAMBLING_BATTLE_DOUBLE.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingBattleDoubleAsync);
        Register(CS_GAMBLING_BATTLE_FOLD.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingBattleFoldAsync);
        Register(CS_GAMBLING_BATTLE_LEVEL_UP.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingBattleLevelUpAsync);
        Register(CS_GAMBLING_DUNGEON_DRAW.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingDungeonDrawAsync);
        Register(CS_GAMBLING_DUNGEON_DOUBLE.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingDungeonDoubleAsync);
        Register(CS_GAMBLING_DUNGEON_RESET_HAND_CARD.Parser, ranchRaidGamblingAndActivityHandlers.OnGamblingDungeonResetHandCardAsync);
        Register(CS_RACING_DUNGEON_MODIFY_GAME.Parser, ranchRaidGamblingAndActivityHandlers.OnRacingDungeonModifyGameAsync);
        Register(CS_RACING_DUNGEON_LEAVE.Parser, ranchRaidGamblingAndActivityHandlers.OnRacingDungeonLeaveAsync);
        Register(CS_RACING_DUNGEON_STATUS_REPORT.Parser, ranchRaidGamblingAndActivityHandlers.OnRacingDungeonStatusReportAsync);
        Register(CS_BASE_MULTI_STAGE_ACTIVITY_RECEIVE_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnBaseMultiStageActivityReceiveRewardAsync);
        Register(CS_CONDITIONAL_MULTI_STAGE_ACTIVITY_GAIN_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnConditionalMultiStageActivityGainRewardAsync);
        Register(CS_ACTIVITY_CHAR_TRIAL_CLAIM_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityCharTrialClaimRewardAsync);
        Register(CS_ACTIVITY_READ_PUSH.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityReadPushAsync);
        Register(CS_ACTIVITY_READ_NOTIFY.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityReadNotifyAsync);
        Register(CS_ACTIVITY_WEEKLY_TASK_TASK_GAIN_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityWeeklyTaskTaskGainRewardAsync);
        Register(CS_ACTIVITY_WEEKLY_TASK_MILESTONE_GAIN_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityWeeklyTaskMilestoneGainRewardAsync);
        Register(CS_ACTIVITY_REQ_FRIEND_RANK.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityReqFriendRankAsync);
        Register(CS_ACTIVITY_TASK_GAIN_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityTaskGainRewardAsync);
        Register(CS_ACTIVITY_LOTTERY_DRAW.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityLotteryDrawAsync);
        Register(CS_ACTIVITY_RACING_DUNGEON_RECEIVE_MILESTONE_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityRacingDungeonReceiveMilestoneRewardAsync);
        Register(CS_ACTIVITY_SET_TEAM.Parser, ranchRaidGamblingAndActivityHandlers.OnActivitySetTeamAsync);
        Register(CS_ACTIVITY_SET_TEAM_COMBO_SKILL_ORDER.Parser, ranchRaidGamblingAndActivityHandlers.OnActivitySetTeamComboSkillOrderAsync);
        Register(CS_ACTIVITY_SET_PRESET_TEAM.Parser, ranchRaidGamblingAndActivityHandlers.OnActivitySetPresetTeamAsync);
        Register(CS_ACTIVITY_GAIN_TASK_MILESTONE_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityGainTaskMilestoneRewardAsync);
        Register(CS_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityReflowNewGainOneTimeRewardAsync);
        Register(CS_ACTIVITY_MARK_QUESTIONNAIRE_COMPLETED.Parser, ranchRaidGamblingAndActivityHandlers.OnActivityMarkQuestionnaireCompletedAsync);

        // --- M5: Inn Management (24) ---
        Register(CS_INN_MANAGEMENT_LEVEL_UP.Parser, innManagementHandlers.OnLevelUpAsync);
        Register(CS_INN_MANAGEMENT_UNLOCK_EXTEND_ENTRY.Parser, innManagementHandlers.OnUnlockExtendEntryAsync);
        Register(CS_INN_MANAGEMENT_GET_MILESTONE_REWARD.Parser, innManagementHandlers.OnGetMilestoneRewardAsync);
        Register(CS_INN_MANAGEMENT_GET_MILESTONE_TASK_REWARD.Parser, innManagementHandlers.OnGetMilestoneTaskRewardAsync);
        Register(CS_INN_MANAGEMENT_START_GAME.Parser, innManagementHandlers.OnStartGameAsync);
        Register(CS_INN_MANAGEMENT_ORDER_FOOD.Parser, innManagementHandlers.OnOrderFoodAsync);
        Register(CS_INN_MANAGEMENT_PICK_UP_FOOD.Parser, innManagementHandlers.OnPickUpFoodAsync);
        Register(CS_INN_MANAGEMENT_SERVE_FOOD_COMPLETE.Parser, innManagementHandlers.OnServeFoodCompleteAsync);
        Register(CS_INN_MANAGEMENT_CHECKOUT_COMPLETE.Parser, innManagementHandlers.OnCheckoutCompleteAsync);
        Register(CS_INN_MANAGEMENT_STOP.Parser, innManagementHandlers.OnStopAsync);
        Register(CS_INN_MANAGEMENT_CONTINUE.Parser, innManagementHandlers.OnContinueAsync);
        Register(CS_INN_MANAGEMENT_EXIT.Parser, innManagementHandlers.OnExitAsync);
        Register(CS_INN_MANAGEMENT_DROP_FOOD.Parser, innManagementHandlers.OnDropFoodAsync);
        Register(CS_INN_MANAGEMENT_CANCEL_ORDER.Parser, innManagementHandlers.OnCancelOrderAsync);
        Register(CS_INN_MANAGEMENT_RETURN_DISH_TO_SERVING_COUNTER.Parser, innManagementHandlers.OnReturnDishToServingCounterAsync);
        Register(CS_INN_MANAGEMENT_RETURN_DRINK.Parser, innManagementHandlers.OnReturnDrinkAsync);
        Register(CS_INN_MANAGEMENT_START_RUSH.Parser, innManagementHandlers.OnStartRushAsync);
        Register(CS_INN_MANAGEMENT_SETTLE_OLD_GAME.Parser, innManagementHandlers.OnSettleOldGameAsync);
        Register(CS_INN_MANAGEMENT_SET_INN_SHOP_DEPOT_FIRST.Parser, innManagementHandlers.OnSetInnShopDepotFirstAsync);
        Register(CS_INN_MANAGEMENT_GUEST_GENERATE_CONTINUE.Parser, innManagementHandlers.OnGuestGenerateContinueAsync);
        Register(CS_INN_MANAGEMENT_STOP_GAME_TIME.Parser, innManagementHandlers.OnStopGameTimeAsync);
        Register(CS_INN_MANAGEMENT_CONTINUE_GAME_TIME.Parser, innManagementHandlers.OnContinueGameTimeAsync);
        Register(CS_INN_MANAGEMENT_GAME_FINISH_NOTIFY.Parser, innManagementHandlers.OnGameFinishNotifyAsync);
        Register(CS_INN_MANAGEMENT_TOPIC_SETTING_CLEAR.Parser, innManagementHandlers.OnTopicSettingClearAsync);

        // --- M6: Social, Friends, Chat, PSN & External Role Move (34 new; 1 replaced above) ---
        RegisterUnlocked(CS_FRIEND_LIST_SIMPLE_SYNC.Parser, socialAndFriendHandlers.OnFriendListSimpleSyncAsync);
        RegisterUnlocked(CS_FRIEND_LIST_QUERY.Parser, socialAndFriendHandlers.OnFriendListQueryAsync);
        RegisterUnlocked(CS_FRIEND_REQUEST_LIST_SIMPLE_SYNC.Parser, socialAndFriendHandlers.OnFriendRequestListSimpleSyncAsync);
        RegisterUnlocked(CS_FRIEND_REQUEST_LIST_QUERY.Parser, socialAndFriendHandlers.OnFriendRequestListQueryAsync);
        RegisterUnlocked(CS_FRIEND_BLACK_LIST_SYNC.Parser, socialAndFriendHandlers.OnFriendBlackListSyncAsync);
        RegisterUnlocked(CS_SOCIAL_USER_LIST_QUERY.Parser, socialAndFriendHandlers.OnSocialUserListQueryAsync);
        RegisterUnlocked(CS_FRIEND_SEARCH_NAME.Parser, socialAndFriendHandlers.OnFriendSearchNameAsync);
        RegisterUnlocked(CS_FRIEND_SEARCH_NAME_QUERY.Parser, socialAndFriendHandlers.OnFriendSearchNameQueryAsync);
        RegisterUnlocked(CS_FRIEND_SEARCH_PLATFORM_ROLE_ID.Parser, socialAndFriendHandlers.OnFriendSearchPlatformRoleIdAsync);
        RegisterUnlocked(CS_FRIEND_STRANGER_RECOMMEND_QUERY.Parser, socialAndFriendHandlers.OnFriendStrangerRecommendQueryAsync);
        Register(CS_FRIEND_REMARK_NAME_MODIFY.Parser, socialAndFriendHandlers.OnFriendRemarkNameModifyAsync);
        RegisterUnlocked(CS_FRIEND_BLACK_LIST_ADD.Parser, socialAndFriendHandlers.OnFriendBlackListAddAsync);
        Register(CS_FRIEND_BLACK_LIST_DELETE.Parser, socialAndFriendHandlers.OnFriendBlackListDeleteAsync);
        RegisterUnlocked(CS_FRIEND_REQUEST_SUBMIT.Parser, socialAndFriendHandlers.OnFriendRequestSubmitAsync);
        RegisterUnlocked(CS_FRIEND_REQUEST_ACCEPT.Parser, socialAndFriendHandlers.OnFriendRequestAcceptAsync);
        RegisterUnlocked(CS_FRIEND_REQUEST_REJECT.Parser, socialAndFriendHandlers.OnFriendRequestRejectAsync);
        RegisterUnlocked(CS_FRIEND_DELETE.Parser, socialAndFriendHandlers.OnFriendDeleteAsync);
        Register(CS_FRIEND_REPORT_USER.Parser, socialAndFriendHandlers.OnFriendReportUserAsync);
        RegisterUnlocked(CS_COMMON_FRIEND_RANK_REQ.Parser, socialAndFriendHandlers.OnCommonFriendRankReqAsync);
        Register(CS_FRIEND_CHAT_CREATE.Parser, socialAndFriendHandlers.OnFriendChatCreateAsync);
        Register(CS_FRIEND_CHAT_CLOSE.Parser, socialAndFriendHandlers.OnFriendChatCloseAsync);
        Register(CS_FRIEND_CHAT_MSG_READ.Parser, socialAndFriendHandlers.OnFriendChatMsgReadAsync);
        RegisterUnlocked(CS_FRIEND_CHAT_MSG_SEND.Parser, socialAndFriendHandlers.OnFriendChatMsgSendAsync);
        RegisterUnlocked(CS_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY.Parser, socialAndFriendHandlers.OnFriendChatMsgInstantInfoQueryAsync);
        Register(CS_FRIEND_CHAT_SOCIAL_BUILDING_RECEIVE.Parser, socialAndFriendHandlers.OnFriendChatSocialBuildingReceiveAsync);
        Register(CS_FRIEND_SET_PSN_ONLY.Parser, socialAndFriendHandlers.OnFriendSetPsnOnlyAsync);
        RegisterUnlocked(CS_EXTERNAL_ROLE_MOVE_REPORT.Parser, socialAndFriendHandlers.OnExternalRoleMoveReportAsync);
        RegisterVt(CS_FRIEND_CHAT_MSG_QUERY.Parser, socialAndFriendHandlers.OnFriendChatMsgQueryAsync);
        RegisterVt(CS_FRIEND_CHAT_SOCIAL_BUILDING_CHECK_AREA.Parser, socialAndFriendHandlers.OnFriendChatSocialBuildingCheckAreaAsync);
        RegisterVt(CS_FRIEND_PSN_FRIEND_LIST_SIMPLE_SYNC.Parser, socialAndFriendHandlers.OnFriendPsnFriendListSimpleSyncAsync);
        RegisterVt(CS_FRIEND_PSN_FRIEND_LIST_QUERY.Parser, socialAndFriendHandlers.OnFriendPsnFriendListQueryAsync);
        RegisterVt(CS_FRIEND_PSN_BLACK_LIST_SYNC.Parser, socialAndFriendHandlers.OnFriendPsnBlackListSyncAsync);
        RegisterVt(CS_FRIEND_PSN_AUTHCODE_QUERY.Parser, socialAndFriendHandlers.OnFriendPsnAuthcodeQueryAsync);
        RegisterVt(CS_SWITCH_EXTERNAL_ROLE_MOVE_REPORT.Parser, socialAndFriendHandlers.OnSwitchExternalRoleMoveReportAsync);

        // --- M6: Multiplayer Matchmaking & Room Games (16) ---
        RegisterUnlocked(CS_QUICK_MATCH_START.Parser, multiplayerRoomHandlers.OnQuickMatchStartAsync);
        Register(CS_MULTIPLAYER_ROOM_GAME_CARD_GAME_SET_CHAR.Parser, multiplayerRoomHandlers.OnCardGameSetCharAsync);
        RegisterUnlocked(CS_MULTIPLAYER_ROOM_GAME_CHAT.Parser, multiplayerRoomHandlers.OnRoomGameChatAsync);
        RegisterUnlocked(CS_MULTIPLAYER_MATCH_ROOM_OP.Parser, multiplayerRoomHandlers.OnMatchRoomOpAsync);
        RegisterUnlocked(CS_CREATE_MULTIPLAYER_PLAY_ROOM_NEWBIE_GUIDE.Parser, multiplayerRoomHandlers.OnCreatePlayRoomNewbieGuideAsync);
        RegisterUnlocked(CS_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM.Parser, multiplayerRoomHandlers.OnStartAllNpcRoomAsync);
        RegisterUnlocked(CS_ENTER_MULTIPLAYER_PLAY_ROOM.Parser, multiplayerRoomHandlers.OnEnterPlayRoomAsync);
        RegisterUnlocked(CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY.Parser, multiplayerRoomHandlers.OnPlayRoomReportReadyAsync);
        RegisterUnlocked(CS_LEAVE_MULTIPLAYER_PLAY_ROOM.Parser, multiplayerRoomHandlers.OnLeavePlayRoomAsync);
        RegisterUnlocked(CS_MULTIPLAYER_PLAY_ROOM_OP.Parser, multiplayerRoomHandlers.OnPlayRoomOpAsync);
        RegisterUnlockedVt(CS_QUICK_MATCH_CANCEL.Parser, multiplayerRoomHandlers.OnQuickMatchCancelAsync);
        RegisterUnlockedVt(CS_MATCH_QUERY_STATUS.Parser, multiplayerRoomHandlers.OnMatchQueryStatusAsync);
        RegisterVt(CS_MULTIPLAYER_ROOM_GAME_SYNC_ALL.Parser, multiplayerRoomHandlers.OnRoomGameSyncAllAsync);
        RegisterUnlockedVt(CS_MULTIPLAYER_MATCH_ROOM_STATE_REQ.Parser, multiplayerRoomHandlers.OnMatchRoomStateReqAsync);
        RegisterUnlockedVt(CS_MULTIPLAY_ROOM_GAME_SET_NEWBIE_INFINITE_TIMEOUT.Parser, multiplayerRoomHandlers.OnSetNewbieInfiniteTimeoutAsync);
        RegisterUnlockedVt(CS_FULL_SYNC_MULTIPLAYER_PLAY_ROOM_INFO.Parser, multiplayerRoomHandlers.OnFullSyncPlayRoomInfoAsync);

        _handlers = map.ToFrozenDictionary();
    }

    public async Task<bool> DispatchAsync(PlayerSessionContext ctx, int msgId, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        if (!_handlers.TryGetValue(msgId, out var entry))
        {
            _unhandledTracker.Record(msgId, MessageRegistry.GetCsName(msgId), ctx.Uid, body.Length);
            _logger.LogWarning("UID {Uid}: unhandled CS message {MsgName} (msgId={MsgId}, bytes={Bytes}).", ctx.Uid, MessageRegistry.GetCsName(msgId), msgId, body.Length);
            return true;
        }

        try
        {
            if (entry.AcquirePlayerLock)
            {
                await ctx.StateLock.WaitAsync(ct);
                try
                {
                    if (ctx.IsSuperseded)
                        return false;
                    await entry.Handler(ctx, body, ct);
                }
                finally
                {
                    ctx.StateLock.Release();
                }
            }
            else
            {
                if (ctx.IsSuperseded)
                    return false;
                await entry.Handler(ctx, body, ct);
            }
            return true;
        }
        catch (InvalidProtocolBufferException ex)
        {
            _logger.LogWarning(ex, "UID {Uid}: malformed protobuf for {MsgName} ({MsgId}).", ctx.Uid, MessageRegistry.GetCsName(msgId), msgId);
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (SocketException)
        {
            throw;
        }
        catch (IOException ex) when (ex.InnerException is SocketException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "UID {Uid}: unhandled exception in handler for {MsgName} (msgId={MsgId}); keeping session alive.",
                ctx.Uid,
                MessageRegistry.GetCsName(msgId),
                msgId);
            return true;
        }
    }
}
