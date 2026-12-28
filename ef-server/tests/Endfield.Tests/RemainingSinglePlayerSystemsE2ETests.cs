using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Options;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class RemainingSinglePlayerSystemsE2ETests
{
    private static ulong _pingCounter = 450_000;

    [Fact]
    public async Task SceneScriptsAndDungeonExtras_EndToEnd_AndPersistAcrossRestart()
    {
        var storeDir = TestPaths.CreateTempDir("rem_scene_dungeon_e2e");
        const string uid = "remscd01";
        const ulong scriptId = 1001;
        const ulong triggerLocalId = 77;
        const ulong spawnerId = 5001;
        const int waveId = 2;
        const string submitId = "submit_e2e_1";
        const string seasonTowerGroupId = "st_group_e2e_1";
        const string focusModeId = "focus_e2e_1";
        const int freezeReason = 7;

        try
        {
            string gameId;
            string trainDungeonId;
            bool trainHasScene;
            int sceneId;

            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var assets = app.Services.GetRequiredService<AssetManager>();
                Assert.NotEmpty(assets.Extracted.Dungeons);

                var orderedDungeons = assets.Extracted.Dungeons.Values
                    .OrderBy(d => d.DungeonId, StringComparer.Ordinal)
                    .ToList();
                var trainDungeon = orderedDungeons.FirstOrDefault(d =>
                        (!string.IsNullOrWhiteSpace(d.SceneId) && assets.LevelsByStrId.ContainsKey(d.SceneId)) ||
                        (!string.IsNullOrWhiteSpace(d.LevelId) && assets.LevelsByStrId.ContainsKey(d.LevelId)))
                    ?? orderedDungeons[0];

                gameId = orderedDungeons[0].DungeonId;
                trainDungeonId = trainDungeon.DungeonId;
                trainHasScene =
                    (!string.IsNullOrWhiteSpace(trainDungeon.SceneId) && assets.LevelsByStrId.ContainsKey(trainDungeon.SceneId)) ||
                    (!string.IsNullOrWhiteSpace(trainDungeon.LevelId) && assets.LevelsByStrId.ContainsKey(trainDungeon.LevelId));

                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };
                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var enterScene = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                sceneId = enterScene.SceneNumId;
                var initialGold = GetWalletAmount(initialSync.OfType<SC_SYNC_WALLET>().Single(), "item_gold");

                // 1. Level script active + event trigger
                await client.SendAsync(new CS_SCENE_SET_LEVEL_SCRIPT_ACTIVE
                {
                    SceneNumId = sceneId,
                    ScriptId = scriptId,
                    IsActive = true
                });
                var scriptNotify = await client.ExpectAsync<SC_SCENE_LEVEL_SCRIPT_STATE_NOTIFY>();
                Assert.Equal(sceneId, scriptNotify.SceneNumId);
                Assert.Equal(scriptId, scriptNotify.ScriptId);
                Assert.Equal(1, scriptNotify.State);
                Assert.False(scriptNotify.IsComplete);

                await client.SendAsync(new CS_SCENE_LEVEL_SCRIPT_EVENT_TRIGGER
                {
                    SceneNumId = sceneId,
                    ScriptId = scriptId,
                    EventName = "evt_e2e_test"
                });
                await client.ExpectAsync<SC_SCENE_LEVEL_SCRIPT_EVENT_TRIGGER>();

                // 2. Trigger volume enter + leave
                await client.SendAsync(new CS_SCENE_TOUCH_TRIGGER_VOLUME_REQ
                {
                    SceneNumId = sceneId,
                    ScriptId = scriptId,
                    ScriptLocalId = triggerLocalId,
                    IsLeaveAction = false
                });
                var touchEnter = await client.ExpectAsync<SC_SCENE_TOUCH_TRIGGER_VOLUME_RSP>();
                Assert.Equal(sceneId, touchEnter.SceneNumId);
                Assert.Equal(scriptId, touchEnter.ScriptId);
                Assert.Equal(triggerLocalId, touchEnter.ScriptLocalId);
                Assert.False(touchEnter.IsLeaveAction);
                Assert.True(touchEnter.IsRoleInside);
                Assert.Equal(1, touchEnter.TriggerCount);
                Assert.Equal(0, touchEnter.ErrorCode);

                await client.SendAsync(new CS_SCENE_TOUCH_TRIGGER_VOLUME_REQ
                {
                    SceneNumId = sceneId,
                    ScriptId = scriptId,
                    ScriptLocalId = triggerLocalId,
                    IsLeaveAction = true
                });
                var touchLeave = await client.ExpectAsync<SC_SCENE_TOUCH_TRIGGER_VOLUME_RSP>();
                Assert.True(touchLeave.IsLeaveAction);
                Assert.False(touchLeave.IsRoleInside);
                Assert.Equal(1, touchLeave.TriggerCount);

                // 3. Submit item (deducts 100 item_gold from wallet)
                await client.SendAsync(new CS_SCENE_SUBMIT_ITEM
                {
                    SubmitId = submitId,
                    SourceType = SUBMIT_SOURCE_TYPE.Interactive,
                    SubmitItemTermList =
                    {
                        new SUBMIT_TERM
                        {
                            SubmitItemList =
                            {
                                new SUBMIT_ITEM { ItemId = "item_gold", Count = 100u, IsInst = false }
                            }
                        }
                    }
                });
                var submitMsgs = await CollectUntilAsync<SC_SCENE_SUBMIT_ITEM>(client);
                var submitRsp = submitMsgs.OfType<SC_SCENE_SUBMIT_ITEM>().Single();
                Assert.Equal(submitId, submitRsp.SubmitId);
                Assert.True(submitRsp.Ret);
                var afterSubmitWallet = submitMsgs.OfType<SC_WALLET_SYNC_MONEY>().LastOrDefault(m => m.Id == "item_gold");
                Assert.NotNull(afterSubmitWallet);
                Assert.Equal(initialGold - 100L, afterSubmitWallet.Amount);

                // 4. Monster spawner begin + confirm complete
                await client.SendAsync(new CS_SCENE_MONSTER_SPAWNER_BEGIN_WAVE
                {
                    SceneNumId = sceneId,
                    SpawnerId = spawnerId,
                    WaveId = waveId,
                    ClientTimestamp = 1.0
                });
                var beginWave = await client.ExpectAsync<SC_SCENE_MONSTER_SPAWNER_BEGIN_WAVE>();
                Assert.Equal(sceneId, beginWave.SceneNumId);
                Assert.Equal(spawnerId, beginWave.SpawnerId);
                Assert.Equal(waveId, beginWave.WaveId);

                await client.SendAsync(new CS_SCENE_MONSTER_SPAWNER_WAVE_CONFIRM_COMPLETE
                {
                    SceneNumId = sceneId,
                    SpawnerId = spawnerId,
                    WaveId = waveId
                });
                var completeWave = await client.ExpectAsync<SC_SCENE_MONSTER_SPAWNER_WAVE_COMPLETE>();
                Assert.Equal(sceneId, completeWave.SceneNumId);
                Assert.Equal(spawnerId, completeWave.SpawnerId);
                Assert.Equal(waveId, completeWave.WaveId);

                // 5. Game mechanics custom reward index + direct reward
                await client.SendAsync(new CS_GAME_MECHANICS_REQ_SET_CUSTOM_REWARD_INDEX
                {
                    GameId = gameId,
                    CustomRewardIndex = 3
                });
                var customIdxMod = await client.ExpectAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>();
                var customIdxRec = customIdxMod.GameRecords.Single(r => r.GameId == gameId);
                Assert.Equal(3, customIdxRec.CustomRewardIndex);

                await client.SendAsync(new CS_GAME_MECHANICS_DIRECT_REWARD_REQ
                {
                    GameId = gameId
                });
                var directMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(
                    client,
                    m => m.GameRecords.Any(r => r.GameId == gameId && r.OnlyDirectPass));
                Assert.Contains(
                    directMsgs.OfType<SC_GAME_MECHANICS_DIRECT_REWARD_RSP>(),
                    r => r.GameId == gameId);
                var directRec = directMsgs.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>()
                    .SelectMany(m => m.GameRecords)
                    .Last(r => r.GameId == gameId);
                Assert.True(directRec.IsPass);
                Assert.True(directRec.OnlyDirectPass);
                Assert.True(directRec.OnceRewardGot);
                Assert.Equal(3, directRec.CustomRewardIndex);

                // 6. Parkour dungeon collect interactive (dedups & sorts)
                await client.SendAsync(new CS_PARKOUR_DUNGEON_COLLECT_INTERACTIVE
                {
                    GameId = gameId,
                    SlotIdList = { 10u, 3u, 10u }
                });
                var parkourMod = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>(
                    client,
                    m => m.GameRecords.Any(r => r.GameId == gameId && r.ParkourData is not null));
                var parkourRec = parkourMod.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>()
                    .SelectMany(m => m.GameRecords)
                    .Last(r => r.GameId == gameId);
                var parkourEntry = Assert.Single(parkourRec.ParkourData.CollectedInteractiveList);
                Assert.Equal(gameId, parkourEntry.TemplateId);
                Assert.Equal(new[] { 3u, 10u }, parkourEntry.SlotIdList.ToArray());

                // 7. Contingency contract tags (dedups while preserving order)
                await client.SendAsync(new CS_CONTINGENCY_CONTRACT_SET_TAG
                {
                    GameId = gameId,
                    SelectTagList = { 4, 2, 4, 9 }
                });
                var tagRsp = await client.ExpectAsync<SC_CONTINGENCY_CONTRACT_SET_TAG>();
                Assert.Equal(gameId, tagRsp.GameId);
                Assert.Equal(new[] { 4, 2, 9 }, tagRsp.SelectTagList.ToArray());

                // 8. Season tower achieve reward
                await client.SendAsync(new CS_SEASON_TOWER_DUNGEON_RECEIVE_GAME_ACHIEVE_REWARD
                {
                    GameGroupId = seasonTowerGroupId
                });
                var towerRsp = await client.ExpectAsync<SC_SEASON_TOWER_DUNGEON_RECEIVE_GAME_ACHIEVE_REWARD>();
                Assert.NotNull(towerRsp.Achieve);
                Assert.Equal(seasonTowerGroupId, towerRsp.Achieve.GameGroupId);
                Assert.True(towerRsp.Achieve.PassTs > 0);

                // 9. Focus mode enter + leave
                await client.SendAsync(new CS_FOCUS_MODE_ENTER_REQ { FocusModeId = focusModeId });
                var focusEnter = await client.ExpectAsync<SC_FOCUS_MODE_ENTER_NTF>();
                Assert.Equal(focusModeId, focusEnter.FocusModeId);

                await client.SendAsync(new CS_FOCUS_MODE_LEAVE_REQ { FocusModeId = focusModeId });
                var focusLeaveMsgs = await CollectUntilAsync<SC_FOCUS_MODE_LEAVE_END_NTF>(client);
                var focusLeaveNtf = focusLeaveMsgs.OfType<SC_FOCUS_MODE_LEAVE_NTF>().Single();
                Assert.Equal(focusModeId, focusLeaveNtf.FocusModeId);
                Assert.Equal(FOCUS_MODE_LEAVE_REASON.CltQuit, focusLeaveNtf.LeaveReason);
                Assert.Equal(focusModeId, focusLeaveMsgs.OfType<SC_FOCUS_MODE_LEAVE_END_NTF>().Single().FocusModeId);

                // 10. Game time freeze start + end
                await client.SendAsync(new CS_GAME_TIME_FREEZE_START_REQ { Reason = freezeReason });
                var freezeStart = await client.ExpectAsync<SC_GAME_TIME_FREEZE_START_RSP>();
                Assert.Equal(freezeReason, freezeStart.Reason);
                Assert.True(freezeStart.InTimeFreeze);

                await client.SendAsync(new CS_GAME_TIME_FREEZE_END_REQ { Reason = freezeReason });
                var freezeEnd = await client.ExpectAsync<SC_GAME_TIME_FREEZE_END_RSP>();
                Assert.Equal(freezeReason, freezeEnd.Reason);
                Assert.False(freezeEnd.InTimeFreeze);

                // 11. Restore AP: grant empty lunchboxes + stamina, then convert item_ap_feed_in -> item_ap_take_out
                await ExecAdminGmAsync(adminHttp, uid, "give item_ap_feed_in 3");
                await ExecAdminGmAsync(adminHttp, uid, "stamina 300");
                await DrainWithPingBarrierAsync(client);

                await client.SendAsync(new CS_DUNGEON_RESTORE_AP
                {
                    LunchBoxItemId = "item_ap_feed_in",
                    Count = 2
                });
                var restoreMsgs = await CollectUntilAsync<SC_DUNGEON_RESTORE_AP_RSP>(client);
                var restoreRsp = restoreMsgs.OfType<SC_DUNGEON_RESTORE_AP_RSP>().Single();
                Assert.Equal("item_ap_feed_in", restoreRsp.CostEmptyLunchBoxItem.Id);
                Assert.Equal(2, restoreRsp.CostEmptyLunchBoxItem.Count);
                Assert.Equal(240, restoreRsp.CostStamina);
                Assert.Equal("item_ap_take_out", restoreRsp.RewardFullLunchBoxItem.Id);
                Assert.Equal(2, restoreRsp.RewardFullLunchBoxItem.Count);
                Assert.Contains(
                    restoreMsgs.OfType<SC_SYNC_STAMINA>(),
                    s => s.CurStamina == 60u);

                // 12. Enter train dungeon
                await client.SendAsync(new CS_ENTER_TRAIN_DUNGEON { DungeonId = trainDungeonId });
                var trainMsgs = trainHasScene
                    ? await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client)
                    : await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_ENTER_GAME_INST>(client);
                Assert.Contains(trainMsgs.OfType<SC_ENTER_DUNGEON>(), m => m.DungeonId == trainDungeonId);
                var enterInst = trainMsgs.OfType<SC_GAME_MECHANICS_SYNC_ENTER_GAME_INST>().Single();
                Assert.Equal(trainDungeonId, enterInst.GameId);
                Assert.False(string.IsNullOrWhiteSpace(enterInst.GameInstId));
                Assert.True(enterInst.GameUniqueId > 0);

                await DrainWithPingBarrierAsync(client);
                await app.StopAsync();
            }

            // --- Phase 2: Full server restart persistence verification ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort2}") };
                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reGmSync = resync.OfType<SC_GAME_MECHANICS_SYNC>().Single();
                var reRec = reGmSync.GameRecords.Single(r => r.GameId == gameId);
                Assert.Equal(3, reRec.CustomRewardIndex);
                Assert.True(reRec.OnlyDirectPass);
                Assert.True(reRec.IsPass);
                Assert.True(reRec.OnceRewardGot);
                Assert.NotNull(reRec.ParkourData);
                var reParkour = Assert.Single(reRec.ParkourData.CollectedInteractiveList);
                Assert.Equal(gameId, reParkour.TemplateId);
                Assert.Equal(new[] { 3u, 10u }, reParkour.SlotIdList.ToArray());

                var reTower = resync.OfType<SC_SYNC_SEASON_TOWER_DUNGEON_INFO>().Single();
                Assert.Contains(reTower.AchieveInfos, a => a.GameGroupId == seasonTowerGroupId);

                var exported = await ExportPlayerJsonAsync(adminHttp, uid);
                var worldPois = exported["worldPois"]!.AsObject();
                Assert.Equal(1, worldPois["levelScriptStates"]![$"{sceneId}:{scriptId}"]!.GetValue<int>());
                Assert.Equal(1, worldPois["triggerVolumeCounts"]![$"{sceneId}:{scriptId}:{triggerLocalId}"]!.GetValue<int>());
                Assert.Contains(
                    worldPois["submittedItems"]!.AsArray().Select(n => n!.GetValue<string>()),
                    id => id == submitId);

                var dungeonJson = exported["dungeon"]!.AsObject();
                Assert.Equal(
                    new[] { "4", "2", "9" },
                    dungeonJson["contingencySelectTags"]![gameId]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());

                var stackable = exported["itemBag"]!["stackableDepot"]!.AsObject();
                var feedCount = 0;
                var fullCount = 0;
                foreach (var depotKv in stackable)
                {
                    if (depotKv.Value is not JsonObject depotObj)
                        continue;
                    if (depotObj.TryGetPropertyValue("item_ap_feed_in", out var fNode) && fNode is not null)
                        feedCount += fNode.GetValue<int>();
                    if (depotObj.TryGetPropertyValue("item_ap_take_out", out var tNode) && tNode is not null)
                        fullCount += tNode.GetValue<int>();
                }
                Assert.Equal(1, feedCount);
                Assert.Equal(2, fullCount);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task ProfileSnsWikiNpcAndSystem_EndToEnd_AndPersistAcrossRestart()
    {
        var storeDir = TestPaths.CreateTempDir("rem_profile_sns_wiki_e2e");
        const string uid = "remprof1";
        const uint newAvatarId = 42u;
        const uint newAvatarFrameId = 18u;
        const uint newTopicId = 25u;
        const string newSignature = "Endfield E2E bio";
        const string snsDialogId = "sns_dlg_e2e_1";
        const uint wikiId = 123u;
        const string npcProxyId = "npc_proxy_e2e_1";
        const int incStatType = 91;
        const int setStatType = 92;
        const uint setStatValue = 77u;
        const string miniGameId = "mini_e2e_1";
        const int monthlyCardRewardTs = 1_700_000_100;
        const string skipChapterConfigId = "skip_ch_e2e_1";
        var clientSettingBytes = new byte[] { 0x0A, 0x04, 0x10, 0x7F, 0x55, 0xAA };

        try
        {
            ulong firstCharObjId;
            string firstCharTemplateId;
            string photoRewardKey;
            int photoRewardBit;

            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var assets = app.Services.GetRequiredService<AssetManager>();
                (photoRewardKey, photoRewardBit) = PickStrIdNumKey(assets, "photo_reward_id");

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var baseData = initialSync.OfType<SC_SYNC_BASE_DATA>().Single();
                var roleId = baseData.Roleid;
                var charBag = initialSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                Assert.NotEmpty(charBag.CharInfo);
                var firstChar = charBag.CharInfo[0];
                firstCharObjId = firstChar.Objid;
                firstCharTemplateId = firstChar.Templateid;

                // 1. Self-profile / Business Card (9 handlers)
                await client.SendAsync(new CS_FRIEND_USER_AVATAR_MODIFY { UserAvatarId = newAvatarId });
                Assert.Equal(newAvatarId, (await client.ExpectAsync<SC_FRIEND_USER_AVATAR_MODIFY>()).UserAvatarId);

                await client.SendAsync(new CS_FRIEND_USER_AVATAR_FRAME_MODIFY { UserAvatarFrameId = newAvatarFrameId });
                Assert.Equal(newAvatarFrameId, (await client.ExpectAsync<SC_FRIEND_USER_AVATAR_FRAME_MODIFY>()).UserAvatarFrameId);

                await client.SendAsync(new CS_FRIEND_SIGNATURE_MODIFY { Signature = newSignature });
                Assert.Equal(newSignature, (await client.ExpectAsync<SC_FRIEND_SIGNATURE_MODIFY>()).Signature);

                await client.SendAsync(new CS_FRIEND_DISPLAY_CHAR_MODIFY
                {
                    ObjIdList = { firstCharObjId, 999_999_999UL }
                });
                var displayCharRsp = await client.ExpectAsync<SC_FRIEND_DISPLAY_CHAR_MODIFY>();
                Assert.Equal(new[] { firstCharObjId }, displayCharRsp.ObjIdList.ToArray());

                await client.SendAsync(new CS_FRIEND_BUSINESS_CARD_TOPIC_MODIFY { Id = newTopicId });
                Assert.Equal(newTopicId, (await client.ExpectAsync<SC_FRIEND_BUSINESS_CARD_TOPIC_MODIFY>()).Id);

                await client.SendAsync(new CS_FRIEND_BUSINESS_CARD_EXPAND_FLAG_MODIFY { Flag = true });
                Assert.True((await client.ExpectAsync<SC_FRIEND_BUSINESS_CARD_EXPAND_FLAG_MODIFY>()).Flag);

                await client.SendAsync(new CS_FRIEND_SET_HIDE_SEASON_TOWER_RECORD_FLAG_MODIFY { Flag = true });
                Assert.True((await client.ExpectAsync<SC_FRIEND_SET_HIDE_SEASON_TOWER_RECORD_FLAG_MODIFY>()).Flag);

                await client.SendAsync(new CS_FRIEND_BUSINESS_CARD_QUERY
                {
                    RoleId = 0,
                    Type = FRIEND_BUSINESS_CARD_TYPE.Friend
                });
                var cardQuery = await client.ExpectAsync<SC_FRIEND_BUSINESS_CARD_QUERY>();
                Assert.Equal(roleId, cardQuery.RoleId);
                Assert.Equal(FRIEND_BUSINESS_CARD_TYPE.Friend, cardQuery.Type);
                Assert.NotNull(cardQuery.FriendData);
                var selfCard = cardQuery.FriendData.BaseData;
                Assert.Equal((int)newAvatarId, selfCard.UserAvatarId);
                Assert.Equal((int)newAvatarFrameId, selfCard.UserAvatarFrameId);
                Assert.Equal((int)newTopicId, selfCard.BusinessCardTopicId);
                Assert.Equal(newSignature, selfCard.Signature);
                Assert.True(selfCard.BusinessCardExpandFlag);
                Assert.Equal(firstCharTemplateId, Assert.Single(selfCard.CharList).TemplateId);

                await client.SendAsync(new CS_FRIEND_SROLE_CHAR_QUERY
                {
                    RoleId = 0,
                    TemplateId = { firstCharTemplateId }
                });
                var sroleRsp = await client.ExpectAsync<SC_FRIEND_SROLE_CHAR_QUERY>();
                Assert.Equal(roleId, sroleRsp.RoleId);
                Assert.Equal(firstCharTemplateId, Assert.Single(sroleRsp.CharData).TemplateId);

                // 2. SNS (get list, finish dialog, read dialog)
                await client.SendAsync(new CS_SNS_GET_LIST { SnsType = SNS_GET_TYPE.All });
                var initialSns = await client.ExpectAsync<SC_SNS_GET_CHAT_LIST>();
                Assert.NotNull(initialSns);

                await client.SendAsync(new CS_SNS_FINISH_DIALOG { DialogId = snsDialogId });
                var finishedSns = await client.ExpectAsync<SC_SYNC_SNS_DIALOG_MODIFY>();
                Assert.Equal(snsDialogId, finishedSns.DialogInfo.DialogId);
                Assert.True(finishedSns.DialogInfo.FinishTimestamp > 0);
                Assert.True(finishedSns.DialogInfo.IsUnread);

                await client.SendAsync(new CS_SNS_READ_DIALOG { DialogIds = { snsDialogId } });
                var readSns = await client.ExpectAsync<SC_SYNC_SNS_DIALOG_MODIFY>();
                Assert.Equal(snsDialogId, readSns.DialogInfo.DialogId);
                Assert.False(readSns.DialogInfo.IsUnread);

                // 3. Wiki unlock + mark read
                await client.SendAsync(new CS_UNLOCK_WIKI { WikiId = wikiId });
                var wikiAdd = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(2, wikiAdd.Type);
                Assert.Contains(wikiId, wikiAdd.Value);

                await client.SendAsync(new CS_MARK_WIKI_READ { WikiIds = { wikiId } });
                var wikiRemove = await client.ExpectAsync<SC_BITSET_REMOVE>();
                Assert.Equal(3, wikiRemove.Type);
                Assert.Contains(wikiId, wikiRemove.Value);

                // 4. NPC metadata
                var metaVal = ByteString.CopyFromUtf8("npc_state_ok");
                await client.SendAsync(new CS_NPC_SET_META_DATA_REQ
                {
                    ProxyId = npcProxyId,
                    MetaKvs = { [1] = metaVal }
                });
                var npcRsp = await client.ExpectAsync<SC_NPC_SET_META_DATA_RSP>();
                Assert.Equal(npcProxyId, npcRsp.ProxyId);
                Assert.Equal(metaVal, npcRsp.MetaKvs[1]);

                // 5. System / QoL handlers
                await client.SendAsync(new CS_SET_CLIENT_SETTING
                {
                    ClientSettingModify = ByteString.CopyFrom(clientSettingBytes)
                });
                await client.ExpectAsync<SC_SET_CLIENT_SETTING>();

                await client.SendAsync(new CS_STAT_REQ_INC_STAT { Type = incStatType, Param = 0 });
                var incStat = await client.ExpectAsync<SC_SYNC_STAT>();
                Assert.Equal(incStatType, incStat.StatInfo.Type);
                Assert.Equal(1u, incStat.StatInfo.Value);

                await client.SendAsync(new CS_STAT_REQ_SET_STAT
                {
                    Type = setStatType,
                    Param = 1,
                    Value = setStatValue
                });
                var setStat = await client.ExpectAsync<SC_SYNC_STAT>();
                Assert.Equal(setStatType, setStat.StatInfo.Type);
                Assert.Equal(setStatValue, setStat.StatInfo.Value);
                Assert.Equal(1, setStat.StatInfo.Param);

                await client.SendAsync(new CS_COMPLETE_MINI_GAME { MiniGameId = miniGameId });
                var miniGameRsp = await client.ExpectAsync<SC_COMPLETE_MINI_GAME>();
                Assert.Equal(miniGameId, miniGameRsp.MiniGameId);
                Assert.Equal(1, miniGameRsp.CompletedCount);

                await client.SendAsync(new CS_PHOTO_GAIN_REWARD { IdList = { photoRewardKey } });
                var photoBitset = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(101, photoBitset.Type);
                Assert.Contains((uint)photoRewardBit, photoBitset.Value);

                var sessions = app.Services.GetRequiredService<Endfield.Server.Network.SessionRegistry>();
                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                liveCtx!.Player.ProfileExtras.MonthlyCardValidEndTs = monthlyCardRewardTs + 86_400;
                liveCtx.Player.ProfileExtras.MonthlyCardRecords.Add(new Endfield.Server.Storage.MonthlyCardRecord
                {
                    RewardTs = monthlyCardRewardTs
                });

                await client.SendAsync(new CS_MONTHLYCARD_CONFIRM_REWARD { TargetRewardTs = monthlyCardRewardTs });
                var monthlyRsp = await client.ExpectAsync<SC_MONTHLYCARD_SYNC>();
                Assert.Equal(monthlyCardRewardTs, monthlyRsp.LastRewardTs);
                Assert.Contains(monthlyRsp.LastRewardRecords, r => r.RewardTs == monthlyCardRewardTs);

                await client.SendAsync(new CS_DO_SKIP_CHAPTER { SkipChapterConfigId = skipChapterConfigId });
                var skipRsp = await client.ExpectAsync<SC_DO_SKIP_CHAPTER>();
                Assert.Equal(skipChapterConfigId, skipRsp.SkipChapterConfigId);

                await client.SendAsync(new CS_CHECK_SENSITIVE { Content = "hello world" });
                await client.ExpectAsync<SC_CHECK_SENSITIVE>();

                await client.SendAsync(new CS_LOGOUT());
                await DrainWithPingBarrierAsync(client);
                await app.StopAsync();
            }

            // --- Phase 2: Restart persistence verification ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reBase = resync.OfType<SC_SYNC_BASE_DATA>().Single();
                Assert.Equal(clientSettingBytes, reBase.ClientSetting.ToByteArray());

                var reFriend = resync.OfType<SC_FRIEND_PERSONAL_DATA_SYNC>().Single().Data;
                Assert.Equal((int)newAvatarId, reFriend.UserAvatarId);
                Assert.Equal((int)newAvatarFrameId, reFriend.UserAvatarFrameId);
                Assert.Equal((int)newTopicId, reFriend.BusinessCardTopicId);
                Assert.Equal(newSignature, reFriend.Signature);
                Assert.True(reFriend.BusinessCardExpandFlag);
                Assert.True(reFriend.HideSeasonTowerRecordFlag);
                Assert.Equal(new[] { firstCharObjId }, reFriend.CharList.ToArray());

                var reWiki = resync.OfType<SC_SYNC_ALL_WIKI>().Single();
                Assert.Contains(wikiId, reWiki.LatestUnlock);

                var reStat = resync.OfType<SC_SYNC_ALL_STAT>().Single();
                Assert.Contains(reStat.StatsInfo, s => s.Type == incStatType && s.Value == 1u);
                Assert.Contains(reStat.StatsInfo, s => s.Type == setStatType && s.Value == setStatValue);

                var reMini = resync.OfType<SC_SYNC_ALL_MINI_GAME>().Single();
                Assert.Contains(reMini.CompletedMiniGame, g => g.MiniGameId == miniGameId && g.CompletedCount == 1);

                var reMonthly = resync.OfType<SC_MONTHLYCARD_SYNC>().Single();
                Assert.Equal(monthlyCardRewardTs, reMonthly.LastRewardTs);
                Assert.Contains(reMonthly.LastRewardRecords, r => r.RewardTs == monthlyCardRewardTs);

                var reBitset = resync.OfType<SC_SYNC_ALL_BITSET>().Single();
                Assert.True(HasBit(reBitset, 2, (int)wikiId));
                Assert.True(HasBit(reBitset, 101, photoRewardBit));

                // Confirm SNS dialog persisted as finished and read
                await client.SendAsync(new CS_SNS_GET_LIST { SnsType = SNS_GET_TYPE.Chat });
                var reSns = await client.ExpectAsync<SC_SNS_GET_CHAT_LIST>();
                var persistedDlg = reSns.DialogList.Single(d => d.DialogId == snsDialogId);
                Assert.True(persistedDlg.FinishTimestamp > 0);
                Assert.False(persistedDlg.IsUnread);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task RanchRaidGamblingAndActivity_EndToEnd_AndPersistAcrossRestart()
    {
        var storeDir = TestPaths.CreateTempDir("rem_ranch_raid_act_e2e");
        const string uid = "remrrga1";
        const string stableId = "stable_e2e_2";
        const string animalId = "animal_e2e_1";
        const string autoFeedId = "feed_e2e_1";
        const string weekRaidGameId = "wr_e2e_1";
        const string pictorialId = "wr_pic_1";

        // Distinct activity IDs so SC_ACTIVITY_SYNC emits every ACTIVITY_INFO_SPECIFIED branch independently.
        const string actBaseId = "act_base_e2e";
        const string actCondId = "act_cond_e2e";
        const string actTeamId = "act_team_e2e";
        const string actTrialId = "act_trial_e2e";
        const string actWeeklyId = "act_weekly_e2e";
        const string actLotteryId = "act_lottery_e2e";
        const string actReflowId = "act_reflow_e2e";

        try
        {
            ulong roleId;
            ulong firstCharObjId;

            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                roleId = initialSync.OfType<SC_SYNC_BASE_DATA>().Single().Roleid;
                firstCharObjId = initialSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single().CharInfo[0].Objid;

                // 1. Ranch (all 6 handlers)
                await client.SendAsync(new CS_RANCH_UNLOCK_STABLE { StableId = stableId });
                var ranch1 = await client.ExpectAsync<SC_RANCH_DATA_SYNC>();
                Assert.Contains(ranch1.AnimalStables, s => s.StableId == stableId);

                await client.SendAsync(new CS_RANCH_APPLY_ANIMAL { StableId = stableId, AnimalId = animalId });
                var ranch2 = await client.ExpectAsync<SC_RANCH_DATA_SYNC>();
                Assert.Equal(animalId, ranch2.AnimalStables.Single(s => s.StableId == stableId).AnimalId);

                await client.SendAsync(new CS_RANCH_FEED_STABLE_ANIMAL { StableId = stableId, FeedId = "" });
                var ranch3 = await client.ExpectAsync<SC_RANCH_DATA_SYNC>();
                var fedStable = ranch3.AnimalStables.Single(s => s.StableId == stableId);
                Assert.Equal(1, fedStable.OrdinaryNum);
                Assert.Equal(60, fedStable.OrdinarySecs);
                Assert.True(fedStable.FullnessFinishTs > 0);

                await client.SendAsync(new CS_RANCH_TAKE_PRODUCT());
                var takeProdMsgs = await CollectUntilAsync<SC_RANCH_DATA_SYNC>(client);
                Assert.Contains(takeProdMsgs, m => m is SC_WALLET_SYNC_MONEY { Id: "item_gold", OpAmount: 100 });
                Assert.Equal(
                    0,
                    takeProdMsgs.OfType<SC_RANCH_DATA_SYNC>().Single().AnimalStables.Single(s => s.StableId == stableId).OrdinaryNum);

                await client.SendAsync(new CS_RANCH_AUTO_FEED());
                Assert.True((await client.ExpectAsync<SC_RANCH_DATA_SYNC>()).IsAutoFeed);

                await client.SendAsync(new CS_RANCH_SWITCH_AUTO_FEED_ID { FeedId = autoFeedId });
                Assert.Equal(autoFeedId, (await client.ExpectAsync<SC_RANCH_DATA_SYNC>()).AutoFeedId);

                // 2. Shooting Range (all 3 handlers; endgame preset starts at level 4)
                await client.SendAsync(new CS_SHOOTING_RANGE_SAVE_CHIP_CONFIG { ChipIds = { "chip_a", "chip_b" } });
                var chipRsp = await client.ExpectAsync<SC_SHOOTING_RANGE_SAVE_CHIP_CONFIG>();
                Assert.Equal(new[] { "chip_a", "chip_b" }, chipRsp.ChipIds.ToArray());

                await client.SendAsync(new CS_SHOOTING_RANGE_GET_CHALLENGE_AFFIX_INFO());
                Assert.True((await client.ExpectAsync<SC_SHOOTING_RANGE_GET_CHALLENGE_AFFIX_INFO>()).DayCount >= 1);

                await client.SendAsync(new CS_SHOOTING_RANGE_LEVEL_UP { Level = 6 });
                Assert.Equal(6, (await client.ExpectAsync<SC_SHOOTING_RANGE_LEVEL_UP>()).Level);

                // 3. Week Raid (all 9 handlers)
                await client.SendAsync(new CS_WEEK_RAID_READ_VERSION());

                await client.SendAsync(new CS_WEEK_RAID_COMPLETE_MISSION
                {
                    GameId = weekRaidGameId,
                    MissionId = "wr_m1"
                });
                var wrCompleteMsgs = await CollectUntilAsync<SC_SYNC_WEEK_RAID_BATTLE_PASS_MODIFY>(client);
                Assert.Contains(wrCompleteMsgs, m => m is SC_WEEK_RAID_COMPLETE_MISSION);
                Assert.Contains(wrCompleteMsgs, m => m is SC_WEEK_RAID_MISSION_MODIFY);
                Assert.Equal(100, wrCompleteMsgs.OfType<SC_SYNC_WEEK_RAID_BATTLE_PASS_MODIFY>().Single().BattlePassScore);

                await client.SendAsync(new CS_WEEK_RAID_REFRESH_MISSION
                {
                    GameId = weekRaidGameId,
                    MissionId = "wr_m2"
                });
                var wrRefreshMsgs = await CollectUntilAsync<SC_WEEK_RAID_MISSION_MODIFY>(client);
                var wrRefreshRsp = wrRefreshMsgs.OfType<SC_WEEK_RAID_REFRESH_MISSION>().Single();
                Assert.Equal("wr_m2", wrRefreshRsp.OrgMissionId);
                Assert.Equal("wr_m2_r1", wrRefreshRsp.NewMissionId);
                Assert.Equal(1, wrRefreshRsp.RefreshCount);
                Assert.Contains("wr_m2_r1", wrRefreshMsgs.OfType<SC_WEEK_RAID_MISSION_MODIFY>().Single().RandomMission);

                await client.SendAsync(new CS_WEEK_RAID_SET_PIN_MISSION
                {
                    GameId = weekRaidGameId,
                    PinMission = "wr_m2_r1",
                    IsClear = false
                });
                Assert.Equal("wr_m2_r1", (await client.ExpectAsync<SC_WEEK_RAID_MISSION_MODIFY>()).PinMission);

                await client.SendAsync(new CS_WEEK_RAID_BATTLE_PASS_RECEIVE_REWARD
                {
                    GameId = weekRaidGameId,
                    ReceivedNodeId = 1,
                    ReceiveAll = false
                });
                var wrBpMsgs = await CollectUntilAsync<SC_SYNC_WEEK_RAID_BATTLE_PASS_MODIFY>(client);
                Assert.Contains("week_raid_bp_1", wrBpMsgs.OfType<SC_WEEK_RAID_BATTLE_PASS_RECEIVE_REWARD>().Single().ReceiveRewards);
                Assert.Contains(1, wrBpMsgs.OfType<SC_SYNC_WEEK_RAID_BATTLE_PASS_MODIFY>().Single().ReceivedNodeId);

                await client.SendAsync(new CS_WEEK_RAID_PICTORIAL_RECEIVE_REWARD { PictorialId = pictorialId });
                var wrPicMsgs = await CollectUntilAsync<SC_WEEK_RAID_PICTORIAL_RECEIVE_REWARD>(client);
                var wrPicRsp = wrPicMsgs.OfType<SC_WEEK_RAID_PICTORIAL_RECEIVE_REWARD>().Single();
                Assert.Equal(pictorialId, wrPicRsp.PictorialId);
                Assert.Equal($"reward_pictorial_{pictorialId}", wrPicRsp.RewardId);

                await client.SendAsync(new CS_WEEK_RAID_SET_BOMB_COUNT { BombCount = 5 });
                Assert.Equal(5, (await client.ExpectAsync<SC_WEEK_RAID_SET_BOMB_COUNT>()).BombCount);

                await client.SendAsync(new CS_WEEK_RAID_TRIGGER_REGION { RegionId = 3, IsEnter = true });
                var danger = await client.ExpectAsync<SC_SYNC_WEEK_RAID_DANGER_METER_MODIFY>();
                Assert.Equal(10, danger.CurDangerMeter);
                Assert.Equal(100, danger.MaxDangerMeter);
                Assert.Equal(WEEK_RAID_DANGER_CHANGE_SOURCE.WrdcsInteractive, danger.Source);

                await client.SendAsync(new CS_WEEK_RAID_LEAVE());
                var wrSettle = await client.ExpectAsync<SC_SYNC_WEEK_RAID_SETTLEMENT>();
                Assert.Equal(weekRaidGameId, wrSettle.GameId);
                Assert.Equal(150, wrSettle.BpScore);
                Assert.Equal(10, wrSettle.DangerMeter);
                Assert.Equal(1.0f, wrSettle.ConvertRate);

                // 4. Gambling Battle (all 5 handlers; endgame preset starts at level 4)
                await client.SendAsync(new CS_GAMBLING_BATTLE_START { UnlimitedMode = true });
                var gbStart = await client.ExpectAsync<SC_GAMBLING_BATTLE_START>();
                Assert.Equal(1, gbStart.DailyPlayCnt);
                Assert.True(gbStart.UnlimitedMode);
                Assert.False(string.IsNullOrWhiteSpace(gbStart.CardId));

                await client.SendAsync(new CS_GAMBLING_BATTLE_DRAW());
                Assert.False(string.IsNullOrWhiteSpace((await client.ExpectAsync<SC_GAMBLING_BATTLE_DRAW>()).CardId));

                await client.SendAsync(new CS_GAMBLING_BATTLE_DOUBLE { DoublePrize = true });
                Assert.True((await client.ExpectAsync<SC_GAMBLING_BATTLE_DOUBLE>()).DoublePrize);

                await client.SendAsync(new CS_GAMBLING_BATTLE_LEVEL_UP());
                var gbLv = await client.ExpectAsync<SC_GAMBLING_BATTLE_LEVEL_UP>();
                Assert.Equal(5, gbLv.Level);
                Assert.Equal(1, gbLv.DailyPlayCnt);
                Assert.Equal(1, gbLv.DailyDoubleCnt);

                await client.SendAsync(new CS_GAMBLING_BATTLE_FOLD());
                var gbFold = await client.ExpectAsync<SC_GAMBLING_BATTLE_FOLD>();
                Assert.Equal(1, gbFold.DailyPlayCnt);
                Assert.Equal(1, gbFold.DailyFoldCnt);

                // 5. Gambling Dungeon (all 3 handlers)
                await client.SendAsync(new CS_GAMBLING_DUNGEON_DRAW());
                var gdDraw = await client.ExpectAsync<SC_GAMBLING_DUNGEON_DRAW>();
                Assert.False(string.IsNullOrWhiteSpace(gdDraw.CardId));
                Assert.NotNull(gdDraw.CardSuit);

                await client.SendAsync(new CS_GAMBLING_DUNGEON_DOUBLE { IsDouble = true });
                Assert.True((await client.ExpectAsync<SC_GAMBLING_DUNGEON_DOUBLE>()).IsDouble);

                await client.SendAsync(new CS_GAMBLING_DUNGEON_RESET_HAND_CARD());
                var gdReset = await client.ExpectAsync<SC_GAMBLING_DUNGEON_DATA_SYNC>();
                Assert.False(gdReset.IsDouble);
                Assert.False(gdReset.HasDouble);
                Assert.Empty(gdReset.HandCardIdList);
                Assert.Equal(0, gdReset.HandType);

                // 6. Racing Dungeon (all 3 handlers)
                await client.SendAsync(new CS_RACING_DUNGEON_MODIFY_GAME
                {
                    CollectedGold = 1200,
                    RoomId = 1,
                    Source = RACING_DUNGEON_MODIFY_GAME_STATUS_SOURCE.CompleteBattle
                });
                var racingMod = await client.ExpectAsync<SC_RACING_DUNGEON_MODIFY_GAME>();
                Assert.Equal(1200, racingMod.CollectedGold);
                Assert.Equal(RACING_DUNGEON_MODIFY_GAME_STATUS_SOURCE.CompleteBattle, racingMod.Source);

                await client.SendAsync(new CS_RACING_DUNGEON_STATUS_REPORT { CollectedGold = 1800, RoomId = 2 });

                await client.SendAsync(new CS_RACING_DUNGEON_LEAVE { CollectedGold = 2500, CurRoomId = 3 });
                var racingSettle = await client.ExpectAsync<SC_SYNC_RACING_DUNGEON_SETTLEMENT>();
                Assert.True(racingSettle.IsPassed);
                Assert.Equal(2500, racingSettle.MilestoneScore);
                Assert.Equal(2500, racingSettle.AddScore);

                // 7. Activity & Multi-Stage handlers (across distinct activityIds)
                await client.SendAsync(new CS_BASE_MULTI_STAGE_ACTIVITY_RECEIVE_REWARD
                {
                    Id = actBaseId,
                    Stage = 1,
                    StageList = { 1, 2 }
                });
                var baseStageRsp = (await CollectUntilAsync<SC_BASE_MULTI_STAGE_ACTIVITY_RECEIVE_REWARD>(client))
                    .OfType<SC_BASE_MULTI_STAGE_ACTIVITY_RECEIVE_REWARD>().Single();
                Assert.Equal(actBaseId, baseStageRsp.Id);
                Assert.Equal(new[] { 1, 2 }, baseStageRsp.StageList.ToArray());

                await client.SendAsync(new CS_CONDITIONAL_MULTI_STAGE_ACTIVITY_GAIN_REWARD
                {
                    ActivityId = actCondId,
                    StageIdList = { "cond_s1" }
                });
                var condStageRsp = (await CollectUntilAsync<SC_CONDITIONAL_MULTI_STAGE_ACTIVITY_GAIN_REWARD>(client))
                    .OfType<SC_CONDITIONAL_MULTI_STAGE_ACTIVITY_GAIN_REWARD>().Single();
                Assert.Equal(actCondId, condStageRsp.ActivityId);
                Assert.Equal(new[] { "cond_s1" }, condStageRsp.StageIdList.ToArray());

                await client.SendAsync(new CS_ACTIVITY_TASK_GAIN_REWARD
                {
                    ActivityId = actCondId,
                    GainTaskIdList = { "task_s1" }
                });
                var taskGainRsp = (await CollectUntilAsync<SC_ACTIVITY_TASK_GAIN_REWARD>(client))
                    .OfType<SC_ACTIVITY_TASK_GAIN_REWARD>().Single();
                Assert.Equal(actCondId, taskGainRsp.ActivityId);
                Assert.Equal(new[] { "task_s1" }, taskGainRsp.GainTaskIdList.ToArray());

                await client.SendAsync(new CS_ACTIVITY_RACING_DUNGEON_RECEIVE_MILESTONE_REWARD
                {
                    ActivityId = actCondId,
                    ReceiveMilestoneNode = 1,
                    ReceiveAll = true
                });
                var racingMsRsp = (await CollectUntilAsync<SC_ACTIVITY_RACING_DUNGEON_RECEIVE_MILESTONE_REWARD>(client))
                    .OfType<SC_ACTIVITY_RACING_DUNGEON_RECEIVE_MILESTONE_REWARD>().Single();
                Assert.Equal(actCondId, racingMsRsp.ActivityId);
                Assert.Equal(new[] { 1, 2 }, racingMsRsp.ReceivedMilestoneNodes.ToArray());

                await client.SendAsync(new CS_ACTIVITY_REQ_FRIEND_RANK
                {
                    ActivityId = actCondId,
                    Key = "score"
                });
                var friendRank = await client.ExpectAsync<SC_ACTIVITY_REQ_FRIEND_RANK>();
                Assert.Equal(actCondId, friendRank.ActivityId);
                Assert.Contains(friendRank.FriendRankList, r => r.RoleId == roleId && r.Value == 2500);

                await client.SendAsync(new CS_ACTIVITY_SET_TEAM
                {
                    ActivityId = actTeamId,
                    CharTeam = { firstCharObjId },
                    LeaderId = firstCharObjId
                });
                var setTeamRsp = await client.ExpectAsync<SC_ACTIVITY_SET_TEAM>();
                Assert.Equal(actTeamId, setTeamRsp.ActivityId);
                Assert.Equal(firstCharObjId, setTeamRsp.LeaderId);

                await client.SendAsync(new CS_ACTIVITY_SET_TEAM_COMBO_SKILL_ORDER
                {
                    ActivityId = actTeamId,
                    ComboSkillOrder = { firstCharObjId }
                });
                var comboRsp = await client.ExpectAsync<SC_ACTIVITY_SET_TEAM_COMBO_SKILL_ORDER>();
                Assert.Equal(new[] { firstCharObjId }, comboRsp.ComboSkillOrder.ToArray());

                await client.SendAsync(new CS_ACTIVITY_SET_PRESET_TEAM
                {
                    ActivityId = actTeamId,
                    DungeonId = "dung_preset_1",
                    TeamSetting = new PRESET_TEAM_SETTING
                    {
                        PresetTeamId = "pt_e2e_1",
                        LeaderId = new TEAM_CHAR_ID { IdType = TEAM_CHAR_ID_TYPE.ObjId, ObjId = firstCharObjId },
                        CharTeam = { new TEAM_CHAR_ID { IdType = TEAM_CHAR_ID_TYPE.ObjId, ObjId = firstCharObjId } },
                        ComboSkillOrder = { new TEAM_CHAR_ID { IdType = TEAM_CHAR_ID_TYPE.ObjId, ObjId = firstCharObjId } }
                    }
                });
                var presetTeamRsp = await client.ExpectAsync<SC_ACTIVITY_SET_PRESET_TEAM>();
                Assert.Equal(actTeamId, presetTeamRsp.ActivityId);
                Assert.Equal("pt_e2e_1", presetTeamRsp.TeamSetting.PresetTeamId);

                await client.SendAsync(new CS_ACTIVITY_CHAR_TRIAL_CLAIM_REWARD
                {
                    ActivityId = actTrialId,
                    DungeonIdList = { "trial_d1" }
                });
                var trialMod = (await CollectUntilAsync<SC_ACTIVITY_MODIFY>(client))
                    .OfType<SC_ACTIVITY_MODIFY>().Single();
                Assert.True(trialMod.Info.Single(i => i.Id == actTrialId).Data.CharTrial.DungeonStatus["trial_d1"]);

                await client.SendAsync(new CS_ACTIVITY_WEEKLY_TASK_TASK_GAIN_REWARD
                {
                    ActivityId = actWeeklyId,
                    TaskIdList = { "wt_1" }
                });
                var wtRsp = (await CollectUntilAsync<SC_ACTIVITY_WEEKLY_TASK_TASK_GAIN_REWARD>(client))
                    .OfType<SC_ACTIVITY_WEEKLY_TASK_TASK_GAIN_REWARD>().Single();
                Assert.Equal(new[] { "wt_1" }, wtRsp.TaskIdList.ToArray());

                await client.SendAsync(new CS_ACTIVITY_WEEKLY_TASK_MILESTONE_GAIN_REWARD
                {
                    ActivityId = actWeeklyId,
                    MilestoneIdList = { "wm_1" }
                });
                var wmRsp = (await CollectUntilAsync<SC_ACTIVITY_WEEKLY_TASK_MILESTONE_GAIN_REWARD>(client))
                    .OfType<SC_ACTIVITY_WEEKLY_TASK_MILESTONE_GAIN_REWARD>().Single();
                Assert.Equal(new[] { "wm_1" }, wmRsp.MilestoneIdList.ToArray());

                await client.SendAsync(new CS_ACTIVITY_LOTTERY_DRAW
                {
                    ActivityId = actLotteryId,
                    LotteryInstId = 7UL
                });
                var lotteryRsp = (await CollectUntilAsync<SC_ACTIVITY_LOTTERY_DRAW>(client))
                    .OfType<SC_ACTIVITY_LOTTERY_DRAW>().Single();
                Assert.Equal(actLotteryId, lotteryRsp.ActivityId);
                Assert.Equal(7UL, lotteryRsp.LotteryInstId);

                await client.SendAsync(new CS_ACTIVITY_GAIN_TASK_MILESTONE_REWARD
                {
                    ActivityId = actReflowId,
                    MilestoneId = "rm_1",
                    StageId = "rs_1"
                });
                var reflowMsRsp = (await CollectUntilAsync<SC_ACTIVITY_TASK_MILESTONE_PROGRESS_CHANGE>(client))
                    .OfType<SC_ACTIVITY_TASK_MILESTONE_PROGRESS_CHANGE>().Single();
                Assert.Equal(actReflowId, reflowMsRsp.ActivityId);
                Assert.Contains(reflowMsRsp.TaskMilestoneProgress.StageList, s => s.StageId == "rs_1" && s.Rewarded);

                await client.SendAsync(new CS_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD { ActivityId = actReflowId });
                var reflowOneTimeRsp = (await CollectUntilAsync<SC_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD>(client))
                    .OfType<SC_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD>().Single();
                Assert.True(reflowOneTimeRsp.OneTimeRewardReceived);

                await client.SendAsync(new CS_ACTIVITY_MARK_QUESTIONNAIRE_COMPLETED
                {
                    ActivityId = actReflowId,
                    QuestionnaireTriggerId = "qt_1",
                    QuestionnaireId = "q_1"
                });
                var questRsp = await client.ExpectAsync<SC_ACTIVITY_REFLOW_NEW_QUESTIONNAIRE_PROGRESS_CHANGE>();
                Assert.Equal(actReflowId, questRsp.ActivityId);
                Assert.Contains(questRsp.QuestionnaireList, q => q.QuestionnaireId == "q_1" && q.QuestionnaireCompleted);

                await DrainWithPingBarrierAsync(client);
                await app.StopAsync();
            }

            // --- Phase 2: Restart persistence verification ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reRanch = resync.OfType<SC_RANCH_DATA_SYNC>().Single();
                Assert.True(reRanch.IsAutoFeed);
                Assert.Equal(autoFeedId, reRanch.AutoFeedId);
                var reStable = reRanch.AnimalStables.Single(s => s.StableId == stableId);
                Assert.Equal(animalId, reStable.AnimalId);
                Assert.Equal(0, reStable.OrdinaryNum);
                Assert.Equal(60, reStable.OrdinarySecs);

                var reSr = resync.OfType<SC_SHOOTING_RANGE_SYNC_ALL>().Single();
                Assert.Equal(6, reSr.Level);
                Assert.Equal(new[] { "chip_a", "chip_b" }, reSr.ChipConfig.ToArray());

                var reWr = resync.OfType<SC_SYNC_WEEK_RAID>().Single();
                Assert.Equal(weekRaidGameId, reWr.GameId);
                Assert.Equal(150, reWr.BattlePassScore);
                Assert.Contains(1, reWr.ReceivedNodeId);
                Assert.Contains(pictorialId, reWr.UnlockPictorialId);
                Assert.Contains("wr_m2_r1", reWr.RandomMission);
                Assert.Equal(1, reWr.RefreshCount);
                Assert.Equal("wr_m2_r1", reWr.PinMission);
                Assert.False(reWr.UnreadVersion);
                Assert.Equal(5, reWr.BombCount);

                var reGb = resync.OfType<SC_GAMBLING_BATTLE_SYSTEM_SYNC>().Single();
                Assert.Equal(5, reGb.Level);
                Assert.Equal(1, reGb.DailyPlayCnt);
                Assert.Equal(1, reGb.DailyDoubleCnt);
                Assert.Equal(1, reGb.DailyFoldCnt);
                Assert.Equal("pool_default", reGb.CardPoolId);

                var reActivity = resync.OfType<SC_ACTIVITY_SYNC>().Single();
                var reBase = reActivity.Info.Single(i => i.Id == actBaseId).Data.BaseMultiStage;
                Assert.Equal(new[] { 1, 2 }, reBase.ReceiveStageList.ToArray());

                var reCond = reActivity.Info.Single(i => i.Id == actCondId).Data.ConditionalMultiStage;
                Assert.Contains(reCond.StageList, s => s.Id == "cond_s1" && s.Status == 3);
                Assert.Contains(reCond.TaskList, t => t.Id == "task_s1" && t.Status == 3);
                Assert.Equal(2500, reCond.RacingDungeon.MilestoneScore);
                Assert.Equal(new[] { 1, 2 }, reCond.RacingDungeon.ReceivedMilestoneNodes.ToArray());

                var reTeam = reActivity.Info.Single(i => i.Id == actTeamId).Data.ConditionalMultiStage.FightingDungeon;
                Assert.Equal(firstCharObjId, reTeam.LeaderId);
                Assert.Equal(new[] { firstCharObjId }, reTeam.CharTeam.ToArray());

                var reTrial = reActivity.Info.Single(i => i.Id == actTrialId).Data.CharTrial;
                Assert.True(reTrial.DungeonStatus["trial_d1"]);

                var reWeekly = reActivity.Info.Single(i => i.Id == actWeeklyId).Data.WeeklyTask;
                Assert.Contains(reWeekly.TaskInfo, t => t.Id == "wt_1" && t.Status == 3);
                Assert.Contains(reWeekly.MilestoneInfo, m => m.Id == "wm_1" && m.Rewarded);

                var reLottery = reActivity.Info.Single(i => i.Id == actLotteryId).Data.Lottery;
                Assert.Equal(1, reLottery.DrawCount);

                var reReflow = reActivity.Info.Single(i => i.Id == actReflowId).Data.ReflowNew;
                Assert.True(reReflow.OneTimeRewardReceived);
                Assert.Contains(reReflow.MilestoneList, m => m.MilestoneId == "rm_1" && m.StageList.Any(s => s.StageId == "rs_1" && s.Rewarded));
                Assert.Contains(reReflow.QuestionnaireList, q => q.QuestionnaireId == "q_1" && q.QuestionnaireCompleted);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task InnManagement_FullLoop_AndPersistAcrossRestart()
    {
        var storeDir = TestPaths.CreateTempDir("rem_inn_e2e");
        const string uid = "reminn01";
        const int topicId = 7;
        const int unlockEntryId = 12;
        const int kitchenId = 1;
        const int dishId = 1001;
        const int deskId = 1;

        try
        {
            long initialInnGold;

            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var dispatcher = app.Services.GetRequiredService<PacketDispatcher>();
                Assert.True(dispatcher.RegisteredHandlerCount >= 406);

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                initialInnGold = GetWalletAmount(initialSync.OfType<SC_SYNC_WALLET>().Single(), "item_inn_gold");
                var initialInn = initialSync.OfType<SC_INN_MANAGEMENT_SYSTEM_SYNC>().Single();
                Assert.Equal(4, initialInn.SystemStatus.Lv);

                // 1. Level up (endgame starts at Lv4 -> Lv5)
                await client.SendAsync(new CS_INN_MANAGEMENT_LEVEL_UP());
                var lvUpRsp = await client.ExpectAsync<SC_INN_MANAGEMENT_LEVEL_UP>();
                Assert.Equal(5, lvUpRsp.SystemStatus.Lv);

                // 2. Unlock extend entry (bitset 109)
                await client.SendAsync(new CS_INN_MANAGEMENT_UNLOCK_EXTEND_ENTRY { EntryId = unlockEntryId });
                var extendBit = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(109, extendBit.Type);
                Assert.Contains((uint)unlockEntryId, extendBit.Value);

                // 3. Milestone tasks (2 x 250 = 500 exp -> milestone level 1 -> 2, cur exp 0)
                await client.SendAsync(new CS_INN_MANAGEMENT_GET_MILESTONE_TASK_REWARD
                {
                    TaskId = { 101, 102 }
                });
                var taskRsp = await client.ExpectAsync<SC_INN_MANAGEMENT_GET_MILESTONE_TASK_REWARD>();
                Assert.Equal(new[] { 101, 102 }, taskRsp.TaskId.ToArray());
                Assert.Equal(0UL, taskRsp.CurExp);

                // 4. Claim milestone rewards (levels 1 & 2 -> +1000 item_inn_gold)
                await client.SendAsync(new CS_INN_MANAGEMENT_GET_MILESTONE_REWARD());
                var milestoneMsgs = await CollectUntilAsync<SC_INN_MANAGEMENT_GET_MILESTONE_REWARD>(client);
                Assert.Equal(2, milestoneMsgs.OfType<SC_INN_MANAGEMENT_GET_MILESTONE_REWARD>().Single().CurrLevel);
                Assert.Equal(
                    initialInnGold + 1000L,
                    milestoneMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == "item_inn_gold").Amount);

                // 5. Shop depot first preference
                await client.SendAsync(new CS_INN_MANAGEMENT_SET_INN_SHOP_DEPOT_FIRST { InnShopDepotFirst = true });
                Assert.True((await client.ExpectAsync<SC_INN_MANAGEMENT_SET_INN_SHOP_DEPOT_FIRST>()).InnShopDepotFirst);

                // 6. Full service loop: START -> ORDER -> PICK_UP -> SERVE -> STOP -> CONTINUE -> STOP_TIME -> CONTINUE_TIME -> START_RUSH -> CHECKOUT -> FINISH
                await client.SendAsync(new CS_INN_MANAGEMENT_START_GAME
                {
                    Setting = new INN_MANAGEMENT_SETTING { Topic = "7", SoftOpening = false },
                    TeachingMode = false
                });
                var startMsgs = await CollectUntilAsync<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>(client);
                var startRsp = startMsgs.OfType<SC_INN_MANAGEMENT_START_GAME>().Single();
                Assert.Equal("7", startRsp.Setting.Topic);
                Assert.Equal("normal", startRsp.GuestMode);

                await client.SendAsync(new CS_INN_MANAGEMENT_ORDER_FOOD
                {
                    KitchenId = kitchenId,
                    DishIds = { dishId }
                });
                var orderState = await client.ExpectAsync<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>();
                Assert.Contains(1, orderState.ServingCounter.ServingCounterFoods.Values);
                Assert.Contains(orderState.Foods, f => f.Id == 1 && f.Dish is not null && f.Dish.NumId == dishId);

                await client.SendAsync(new CS_INN_MANAGEMENT_PICK_UP_FOOD
                {
                    FoodType = INN_MANAGEMENT_FOOD_TYPE.FoodTypeDish,
                    DishList = new CSD_INN_MANAGEMENT_PICK_UP_DISH_LIST { DishInstId = { 1 } }
                });
                var pickUpState = await client.ExpectAsync<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>();
                Assert.Contains(1, pickUpState.FoodTrayEndmin.FoodTrayFoods.Values);

                await client.SendAsync(new CS_INN_MANAGEMENT_SERVE_FOOD_COMPLETE
                {
                    ServeFoodType = INN_MANAGEMENT_SERVE_FOOD_TYPE.ServeFoodTypeEndmin,
                    DeskId = deskId,
                    FoodIds = { 1 }
                });
                var serveMsgs = await CollectUntilAsync<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>(client);
                var serveRsp = serveMsgs.OfType<SC_INN_MANAGEMENT_SUBMIT_FOOD_OVER>().Single();
                Assert.Equal(deskId, serveRsp.DeskId);
                Assert.Equal(INN_MANAGEMENT_CHECKOUT_RESULT.CheckoutResultSuccess, serveRsp.CheckoutResult);
                Assert.Contains(
                    serveMsgs.OfType<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>().Single().Desks,
                    d => d.Id == deskId && d.DeskStatus == INN_MANAGEMENT_DESK_STATUS.DeskStatusWaitingForPay);

                await client.SendAsync(new CS_INN_MANAGEMENT_STOP());
                Assert.NotNull((await client.ExpectAsync<SC_INN_MANAGEMENT_STOP>()).ProgressValue);

                await client.SendAsync(new CS_INN_MANAGEMENT_CONTINUE());
                var continueRsp = await client.ExpectAsync<SC_INN_MANAGEMENT_CONTINUE>();
                Assert.NotNull(continueRsp.ProgressValue);
                Assert.True(continueRsp.StopCumMs >= 0L);

                await client.SendAsync(new CS_INN_MANAGEMENT_STOP_GAME_TIME());
                Assert.NotNull((await client.ExpectAsync<SC_INN_MANAGEMENT_STOP_GAME_TIME>()).ProgressValue);

                await client.SendAsync(new CS_INN_MANAGEMENT_CONTINUE_GAME_TIME());
                Assert.NotNull((await client.ExpectAsync<SC_INN_MANAGEMENT_CONTINUE_GAME_TIME>()).ProgressValue);

                await client.SendAsync(new CS_INN_MANAGEMENT_START_RUSH());
                var rushState = await client.ExpectAsync<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>();
                Assert.True(rushState.RushState.InRush);
                Assert.Equal(1000, rushState.RushState.RushValueK);

                // Checkout during rush: 120 base + 25 tip + 25 rush bonus = 170 item_inn_gold
                await client.SendAsync(new CS_INN_MANAGEMENT_CHECKOUT_COMPLETE
                {
                    ServeFoodType = INN_MANAGEMENT_SERVE_FOOD_TYPE.ServeFoodTypeEndmin,
                    DeskId = deskId
                });
                var checkoutMsgs = await CollectUntilAsync<SC_INN_MANAGEMENT_GAME_STATE_UPDATE>(client);
                var checkoutRsp = checkoutMsgs.OfType<SC_INN_MANAGEMENT_CHECKOUT>().Single();
                Assert.Equal(deskId, checkoutRsp.DeskId);
                Assert.Equal(120, checkoutRsp.BaseMoney);
                Assert.Equal(50, checkoutRsp.TipMoney);
                Assert.Equal(1, checkoutRsp.TotalFood);
                Assert.Equal(1, checkoutRsp.ServedDeskCount);
                Assert.Equal(
                    initialInnGold + 1170L,
                    checkoutMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == "item_inn_gold").Amount);

                await client.SendAsync(new CS_INN_MANAGEMENT_GAME_FINISH_NOTIFY());
                var finishMsgs = await CollectUntilAsync<SC_INN_MANAGEMENT_RESULT>(client);
                Assert.Contains(finishMsgs, m => m is SC_INN_MANAGEMENT_GAME_FINISH_NOTIFY);
                var result = finishMsgs.OfType<SC_INN_MANAGEMENT_RESULT>().Single();
                Assert.Equal(120, result.TotalBaseMoney);
                Assert.Equal(50, result.TotalTipMoney);
                Assert.Equal(170L, result.TotalScore);
                Assert.Equal(1, result.TopicStar);
                Assert.Equal(170, result.RewardCoupon);
                Assert.Equal(1, result.RushCount);
                Assert.Equal(1, result.TotalGuestServed);
                Assert.True(result.IsNewRecord);
                Assert.Equal(1, result.SoldDishCount[dishId]);

                // 7. Clear topic setting saved during START_GAME
                await client.SendAsync(new CS_INN_MANAGEMENT_TOPIC_SETTING_CLEAR { TopicId = topicId });
                var clearRsp = await client.ExpectAsync<SC_INN_MANAGEMENT_TOPIC_SETTING_MODIFY>();
                Assert.Equal(topicId, clearRsp.TopicId);
                Assert.Equal("", clearRsp.Setting.Topic);

                await DrainWithPingBarrierAsync(client);
                await app.StopAsync();
            }

            // --- Phase 2: Restart persistence verification ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reInn = resync.OfType<SC_INN_MANAGEMENT_SYSTEM_SYNC>().Single();
                Assert.Equal(5, reInn.SystemStatus.Lv);
                Assert.Equal(100UL, reInn.SystemStatus.Exp);
                Assert.Equal(1, reInn.SystemStatus.StarRecord[topicId]);
                Assert.Equal(170L, reInn.SystemStatus.HistoryMaxScore[topicId]);
                Assert.True(reInn.ShopDepotFirst);
                Assert.False(reInn.ExistGame);
                Assert.Equal(2, reInn.Milestone.Level);
                Assert.Equal(0UL, reInn.Milestone.Exp);
                Assert.Contains(
                    reInn.Milestone.Task,
                    t => t.TaskId == 101 && t.TaskStatus == INN_MANAGEMENT_MILESTONE_TASK_STATUS.MilestoneTaskStatusRewarded);
                Assert.Contains(
                    reInn.Milestone.Task,
                    t => t.TaskId == 102 && t.TaskStatus == INN_MANAGEMENT_MILESTONE_TASK_STATUS.MilestoneTaskStatusRewarded);
                Assert.False(reInn.TopicSetting.ContainsKey(topicId));

                var reWallet = resync.OfType<SC_SYNC_WALLET>().Single();
                Assert.Equal(initialInnGold + 1170L, GetWalletAmount(reWallet, "item_inn_gold"));

                var reBitset = resync.OfType<SC_SYNC_ALL_BITSET>().Single();
                Assert.True(HasBit(reBitset, 109, unlockEntryId));

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    private static ServerOptions CreateOptions(int confPort, int gamePort, int adminPort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AdminAddr = $"127.0.0.1:{adminPort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = true
    };

    private static (string Key, int Value) PickStrIdNumKey(AssetManager assets, string category, bool positiveOnly = false)
    {
        Assert.True(assets.StrIdNumCategories.TryGetValue(category, out var dict) && dict.Count > 0,
            $"Missing StrIdNumTable category '{category}'.");
        var kv = dict
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && (positiveOnly ? pair.Value > 0 : pair.Value >= 0))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .First();
        return (kv.Key, kv.Value);
    }

    private static long GetWalletAmount(SC_SYNC_WALLET wallet, string itemId) =>
        wallet.MoneyList.FirstOrDefault(m => m.Id == itemId)?.Amount ?? 0L;

    private static bool HasBit(SC_SYNC_ALL_BITSET sync, int bitsetType, int bit)
    {
        var data = sync.Bitset.FirstOrDefault(b => b.Type == bitsetType);
        if (data is null)
            return false;
        var wordIdx = bit >> 6;
        if (wordIdx < 0 || wordIdx >= data.Value.Count)
            return false;
        return (data.Value[wordIdx] & (1UL << (bit & 63))) != 0UL;
    }

    private static async Task<JsonObject> ExportPlayerJsonAsync(HttpClient adminHttp, string uid)
    {
        var resp = await adminHttp.GetAsync($"/api/admin/players/{uid}/export");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var json = await resp.Content.ReadAsStringAsync();
        return JsonNode.Parse(json)!.AsObject();
    }

    private static async Task ExecAdminGmAsync(HttpClient adminHttp, string uid, string command)
    {
        var resp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/gm", new { command });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.True(GetPropertyIgnoreCase(doc.RootElement, "ok").GetBoolean(), $"GM '{command}' failed: {doc.RootElement}");
    }

    private static Task<HttpResponseMessage> PostJsonAsync<T>(HttpClient http, string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return http.PostAsync(path, content);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<TFinal>(
        HeadlessClient client,
        Func<TFinal, bool>? predicate = null,
        TimeSpan? timeout = null)
        where TFinal : class, IMessage<TFinal>
    {
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(TFinal).Name}.");

            var msg = item.Value.Message;
            collected.Add(msg);
            if (msg is TFinal finalMsg && (predicate is null || predicate(finalMsg)))
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(TFinal).Name}.");
    }

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(
        HeadlessClient client,
        TimeSpan? timeout = null)
    {
        var pingTs = Interlocked.Increment(ref _pingCounter);
        await client.SendAsync(new CS_PING { ClientTs = pingTs });
        return await CollectUntilAsync<SC_PING>(client, p => p.ClientTs == pingTs, timeout);
    }

    private static (int ConfPort, int GamePort, int AdminPort) ReserveThreeDistinctPorts()
    {
        var confPort = TestPaths.ReserveFreePort();
        int gamePort;
        do
        {
            gamePort = TestPaths.ReserveFreePort();
        }
        while (gamePort == confPort);

        int adminPort;
        do
        {
            adminPort = TestPaths.ReserveFreePort();
        }
        while (adminPort == confPort || adminPort == gamePort);

        return (confPort, gamePort, adminPort);
    }

    private static JsonElement GetPropertyIgnoreCase(JsonElement obj, string name)
    {
        Assert.Equal(JsonValueKind.Object, obj.ValueKind);
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                return prop.Value;
        }

        throw new KeyNotFoundException($"Missing JSON property '{name}' in {obj}.");
    }

    private static void CleanupDirectory(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
