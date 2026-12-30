using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class M2BattleAndMissionTests
{
    private static ulong _pingCounter = 50_000;

    [Fact]
    public async Task CombatOps_EnemyKillDrops_Pickup_DeathRevivalAndRest_WorkEndToEnd()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("m2_combat");

        try
        {
            var opts = CreateServerOptions(confPort, gamePort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            const string uid = "m2combat01";

            ulong leaderId;
            double leaderMaxHp;
            float leaderMaxSp;
            long expectedGoldAfterDrop;
            string? droppedExpCardId = null;
            int expectedExpCardCount = 0;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);

                var enterScene = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                var charBagSync = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                var walletSync = sync.OfType<SC_SYNC_WALLET>().Single();
                var advSync = sync.OfType<SC_ADVENTURE_SYNC_ALL>().Single();
                var itemBagSync = sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();

                var initialGold = walletSync.MoneyList.Single(m => m.Id == "item_gold").Amount;
                var initialAdvExp = advSync.Exp;
                var depot4Initial = itemBagSync.Depot[4].StackableItems;

                // Load scene and drain all SC_OBJECT_ENTER_VIEW packets with a ping barrier
                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
                var sceneLoadMsgs = await DrainWithPingBarrierAsync(client);

                var selfScene = sceneLoadMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrEnterScene, selfScene.SelfInfoReason);
                Assert.True(selfScene.Detail.CharList.Count >= 2);

                leaderId = selfScene.TeamInfo.CurLeaderId;
                var teammateId = selfScene.Detail.CharList.First(c => c.CommonInfo.Id != leaderId).CommonInfo.Id;

                var leaderInfo = charBagSync.CharInfo.Single(c => c.Objid == leaderId);
                var teammateInfo = charBagSync.CharInfo.Single(c => c.Objid == teammateId);
                leaderMaxHp = leaderInfo.BattleInfo.Hp;
                leaderMaxSp = leaderInfo.BattleInfo.Ultimatesp;
                Assert.True(leaderMaxHp > 10.0);
                Assert.True(teammateInfo.BattleInfo.Hp > 10.0);

                var monsterId = sceneLoadMsgs
                    .OfType<SC_OBJECT_ENTER_VIEW>()
                    .SelectMany(v => v.Detail.MonsterList)
                    .First()
                    .CommonInfo.Id;
                Assert.NotEqual(0UL, monsterId);

                // 1. CS_SCENE_SET_BATTLE -> SC_SCENE_SET_BATTLE
                await client.SendAsync(new CS_SCENE_SET_BATTLE
                {
                    InBattle = true,
                    EnterBattleTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                });
                var setBattleTrue = await client.ExpectAsync<SC_SCENE_SET_BATTLE>();
                Assert.True(setBattleTrue.InBattle);

                // 2a. CS_BATTLE_OP (BattleOpEntityValueModify) partially reducing leader HP -> SC_ENTITY_PROPERTY_CHANGE + SC_BATTLE_SYNC_SEQ_ID
                var partialDamage = Math.Floor(leaderMaxHp * 0.25);
                if (partialDamage < 1.0) partialDamage = 1.0;

                await client.SendAsync(new CS_BATTLE_OP
                {
                    ClientData = new BATTLE_CLIENT_DATA
                    {
                        OpList =
                        {
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = leaderId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                                SeqId = 1,
                                EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                                {
                                    EntityInstId = leaderId,
                                    SceneNumId = enterScene.SceneNumId,
                                    ModifyType = VALUE_MODIFY_TYPE.Hp,
                                    DeltaValue = partialDamage,
                                    IsReduce = true
                                }
                            }
                        }
                    }
                });
                var partialModMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);
                var leaderPropChange = partialModMsgs.OfType<SC_ENTITY_PROPERTY_CHANGE>().Single();
                Assert.Equal(leaderId, leaderPropChange.InstId);
                Assert.Equal(leaderMaxHp - partialDamage, leaderPropChange.Info.Hp, 3);
                Assert.Equal(1, partialModMsgs.OfType<SC_BATTLE_SYNC_SEQ_ID>().Single().LastMaxSeqId);

                // 2b. CS_BATTLE_OP (BattleOpEntityValueModify) reducing teammate HP to 0 -> SC_ENTITY_PROPERTY_CHANGE + SC_CHAR_SYNC_STATUS(IsDead=true) + SC_BATTLE_SYNC_SEQ_ID
                await client.SendAsync(new CS_BATTLE_OP
                {
                    ClientData = new BATTLE_CLIENT_DATA
                    {
                        OpList =
                        {
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = teammateId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                                SeqId = 2,
                                EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                                {
                                    EntityInstId = teammateId,
                                    SceneNumId = enterScene.SceneNumId,
                                    ModifyType = VALUE_MODIFY_TYPE.Hp,
                                    DeltaValue = teammateInfo.BattleInfo.Hp + 100.0,
                                    IsReduce = true
                                }
                            }
                        }
                    }
                });
                var lethalModMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);
                var teammatePropChange = lethalModMsgs.OfType<SC_ENTITY_PROPERTY_CHANGE>().Single();
                Assert.Equal(teammateId, teammatePropChange.InstId);
                Assert.Equal(0.0, teammatePropChange.Info.Hp, 3);
                var teammateDeadStatus = lethalModMsgs.OfType<SC_CHAR_SYNC_STATUS>().Single();
                Assert.Equal(teammateId, teammateDeadStatus.Objid);
                Assert.True(teammateDeadStatus.IsDead);
                Assert.Equal(0.0, teammateDeadStatus.BattleInfo.Hp, 3);
                Assert.Equal(2, lethalModMsgs.OfType<SC_BATTLE_SYNC_SEQ_ID>().Single().LastMaxSeqId);

                // 3. CS_BATTLE_OP (BattleOpEntityDie) on a monster ID -> SC_OBJECT_LEAVE_VIEW + SC_SCENE_DROP_CREATE + gold & adventure EXP updates
                await client.SendAsync(new CS_BATTLE_OP
                {
                    ClientData = new BATTLE_CLIENT_DATA
                    {
                        OpList =
                        {
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = monsterId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                                SeqId = 3,
                                EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                                {
                                    EntityInstId = monsterId,
                                    SceneNumId = enterScene.SceneNumId
                                }
                            }
                        }
                    }
                });
                var enemyDieMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);

                var leaveView = enemyDieMsgs.OfType<SC_OBJECT_LEAVE_VIEW>().Single();
                Assert.Contains(leaveView.ObjList, o => o.ObjType == 3 && o.ObjId == monsterId);

                var advAfterKill = enemyDieMsgs.OfType<SC_ADVENTURE_LEVEL_MODIFY>().Single();
                Assert.True(advAfterKill.Exp >= initialAdvExp + 20L || advAfterKill.Level > advSync.Level);

                var expectedKillGold = 50L * Math.Max(1, advSync.WorldLevel);
                var goldAfterKill = enemyDieMsgs.OfType<SC_WALLET_SYNC_MONEY>().Single(m => m.Id == "item_gold");
                Assert.Equal(expectedKillGold, goldAfterKill.OpAmount);
                Assert.Equal(initialGold + expectedKillGold, goldAfterKill.Amount);

                var dropCreate = enemyDieMsgs.OfType<SC_SCENE_DROP_CREATE>().Single();
                Assert.NotNull(dropCreate.DropData);
                var dropId = dropCreate.DropData.DropId;
                Assert.True(dropId > 0UL);
                Assert.True(dropCreate.DropData.StackableItems.TryGetValue("item_gold", out var dropGoldCount));
                Assert.Equal(100L * Math.Max(1, advSync.WorldLevel), dropGoldCount);

                droppedExpCardId = dropCreate.DropData.StackableItems.Keys.FirstOrDefault(k => k != "item_gold");
                if (assets.Extracted.CharExpItems.Count > 0)
                    Assert.False(string.IsNullOrEmpty(droppedExpCardId));

                Assert.Equal(3, enemyDieMsgs.OfType<SC_BATTLE_SYNC_SEQ_ID>().Single().LastMaxSeqId);

                // 4. CS_SCENE_INTERACT_SP_INTERACTIVE (PickDropPackItem) -> SC_SCENE_DROP_DELETE + SC_SCENE_INTERACT_SP_INTERACTIVE + drop items granted
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = dropId,
                    OpType = SP_INTERACTIVE_OP_TYPE.PickDropPackItem,
                    OperateCharId = leaderId
                });
                var pickupMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);

                var dropDelete = pickupMsgs.OfType<SC_SCENE_DROP_DELETE>().Single();
                Assert.Equal(dropId, dropDelete.DropId);

                var interactResp = pickupMsgs.OfType<SC_SCENE_INTERACT_SP_INTERACTIVE>().Single();
                Assert.Equal(dropId, interactResp.ObjId);

                var goldAfterDrop = pickupMsgs.OfType<SC_WALLET_SYNC_MONEY>().Single(m => m.Id == "item_gold");
                Assert.Equal(dropGoldCount, goldAfterDrop.OpAmount);
                expectedGoldAfterDrop = initialGold + expectedKillGold + dropGoldCount;
                Assert.Equal(expectedGoldAfterDrop, goldAfterDrop.Amount);

                if (!string.IsNullOrEmpty(droppedExpCardId))
                {
                    var dropItemDelta = (int)dropCreate.DropData.StackableItems[droppedExpCardId];
                    var beforeCount = depot4Initial.TryGetValue(droppedExpCardId, out var c) ? c : 0;
                    expectedExpCardCount = beforeCount + dropItemDelta;

                    var bagMod = pickupMsgs
                        .OfType<SC_ITEM_BAG_SCOPE_MODIFY>()
                        .Single(m => m.Depot.TryGetValue(4, out var d) && d.Items.ContainsKey(droppedExpCardId));
                    Assert.Equal(expectedExpCardCount, bagMod.Depot[4].Items[droppedExpCardId]);
                }

                // 5. CS_BATTLE_OP (BattleOpEntityDie) on leader char -> SC_CHAR_SYNC_STATUS(IsDead=true),
                //    then CS_SCENE_REVIVAL -> SC_SCENE_REVIVAL + SC_CHAR_SYNC_STATUS(IsDead=false, Hp > 0) + SC_SELF_SCENE_INFO(SlrReviveDead)
                await client.SendAsync(new CS_BATTLE_OP
                {
                    ClientData = new BATTLE_CLIENT_DATA
                    {
                        OpList =
                        {
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = leaderId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityDie,
                                SeqId = 4,
                                EntityDieOpData = new BATTLE_ENTITY_DIE_OP_DATA
                                {
                                    EntityInstId = leaderId,
                                    SceneNumId = enterScene.SceneNumId
                                }
                            }
                        }
                    }
                });
                var leaderDieMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);
                var leaderDeadStatus = leaderDieMsgs.OfType<SC_CHAR_SYNC_STATUS>().Single();
                Assert.Equal(leaderId, leaderDeadStatus.Objid);
                Assert.True(leaderDeadStatus.IsDead);
                Assert.Equal(0.0, leaderDeadStatus.BattleInfo.Hp, 3);
                Assert.Equal(4, leaderDieMsgs.OfType<SC_BATTLE_SYNC_SEQ_ID>().Single().LastMaxSeqId);

                await client.SendAsync(new CS_SCENE_REVIVAL());
                var revivalMsgs = await CollectUntilAsync<SC_SELF_SCENE_INFO>(client);

                Assert.Single(revivalMsgs.OfType<SC_SCENE_REVIVAL>());
                var revivedStatuses = revivalMsgs.OfType<SC_CHAR_SYNC_STATUS>().ToList();
                var leaderRevived = revivedStatuses.Single(s => s.Objid == leaderId);
                Assert.False(leaderRevived.IsDead);
                Assert.True(leaderRevived.BattleInfo.Hp > 0.0);
                Assert.Equal(leaderMaxHp, leaderRevived.BattleInfo.Hp, 3);

                var teammateRevived = revivedStatuses.Single(s => s.Objid == teammateId);
                Assert.False(teammateRevived.IsDead);
                Assert.True(teammateRevived.BattleInfo.Hp > 0.0);

                var reviveSelfScene = revivalMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrReviveDead, reviveSelfScene.SelfInfoReason);
                Assert.All(reviveSelfScene.Detail.CharList, c => Assert.True(c.CommonInfo.Hp > 0.0));

                // 6. Damage leader HP & USP again, then CS_SCENE_REST -> restores full HP & SP + SC_SELF_SCENE_INFO(SlrReviveRest)
                var spDrain = Math.Min(20.0, Math.Max(1.0, leaderMaxSp * 0.5));
                await client.SendAsync(new CS_BATTLE_OP
                {
                    ClientData = new BATTLE_CLIENT_DATA
                    {
                        OpList =
                        {
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = leaderId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                                SeqId = 5,
                                EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                                {
                                    EntityInstId = leaderId,
                                    SceneNumId = enterScene.SceneNumId,
                                    ModifyType = VALUE_MODIFY_TYPE.Hp,
                                    DeltaValue = partialDamage,
                                    IsReduce = true
                                }
                            },
                            new BATTLE_CLIENT_OP_DATA
                            {
                                OwnerId = leaderId,
                                OpType = BATTLE_ACTION_OPERATE_TYPE.BattleOpEntityValueModify,
                                SeqId = 6,
                                EntityValueModifyData = new BATTLE_ENTITY_VALUE_MODIFY_DATA
                                {
                                    EntityInstId = leaderId,
                                    SceneNumId = enterScene.SceneNumId,
                                    ModifyType = VALUE_MODIFY_TYPE.Usp,
                                    DeltaValue = spDrain,
                                    IsReduce = true
                                }
                            }
                        }
                    }
                });
                var preRestDamageMsgs = await CollectUntilAsync<SC_BATTLE_SYNC_SEQ_ID>(client);
                var preRestPropChanges = preRestDamageMsgs.OfType<SC_ENTITY_PROPERTY_CHANGE>().ToList();
                Assert.Equal(2, preRestPropChanges.Count);
                Assert.Equal(leaderMaxHp - partialDamage, preRestPropChanges[0].Info.Hp, 3);
                Assert.True(preRestPropChanges[1].Info.Ultimatesp < leaderMaxSp);
                Assert.Equal(6, preRestDamageMsgs.OfType<SC_BATTLE_SYNC_SEQ_ID>().Single().LastMaxSeqId);

                await client.SendAsync(new CS_SCENE_REST
                {
                    SceneNumId = enterScene.SceneNumId,
                    CampId = 1001UL,
                    HubNodeId = 2001UL
                });
                var restMsgs = await CollectUntilAsync<SC_SELF_SCENE_INFO>(client);

                var leaderRestStatus = restMsgs.OfType<SC_CHAR_SYNC_STATUS>().Single(s => s.Objid == leaderId);
                Assert.False(leaderRestStatus.IsDead);
                Assert.Equal(leaderMaxHp, leaderRestStatus.BattleInfo.Hp, 3);
                Assert.True(leaderRestStatus.BattleInfo.Ultimatesp >= leaderMaxSp - 0.01f);

                var restSelfScene = restMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrReviveRest, restSelfScene.SelfInfoReason);
                var sceneLeader = restSelfScene.Detail.CharList.Single(c => c.CommonInfo.Id == leaderId);
                Assert.Equal(leaderMaxHp, sceneLeader.CommonInfo.Hp, 3);

                // Leave battle state and ensure all saves are flushed before disconnect
                await client.SendAsync(new CS_SCENE_SET_BATTLE { InBattle = false });
                var setBattleFalse = await client.ExpectAsync<SC_SCENE_SET_BATTLE>();
                Assert.False(setBattleFalse.InBattle);

                await DrainWithPingBarrierAsync(client);
            }

            // Reconnect and verify combat gold/drops/revived HP persisted
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var resync = await reconnect.LoginAndCollectInitialSyncAsync(uid);

                var resyncWallet = resync.OfType<SC_SYNC_WALLET>().Single();
                Assert.Equal(expectedGoldAfterDrop, resyncWallet.MoneyList.Single(m => m.Id == "item_gold").Amount);

                var resyncLeader = resync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single().CharInfo.Single(c => c.Objid == leaderId);
                Assert.False(resyncLeader.IsDead);
                Assert.Equal(leaderMaxHp, resyncLeader.BattleInfo.Hp, 3);

                if (!string.IsNullOrEmpty(droppedExpCardId))
                {
                    var resyncBag = resync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                    Assert.Equal(expectedExpCardCount, resyncBag.Depot[4].StackableItems[droppedExpCardId]);
                }
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task DungeonLifecycle_Settlement_StaminaRecovery_AndAdventureProgression_WorkEndToEnd()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("m2_dungeon");

        try
        {
            var opts = CreateServerOptions(confPort, gamePort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            const string uid = "m2dungeon01";

            string chosenDungeonId;
            uint finalStamina;
            int finalAdvLevel;
            long finalAdvExp;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);

                var enterScene = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                var dungeonStatusSync = sync.OfType<SC_SYNC_FULL_DUNGEON_STATUS>().Single();
                var advSync = sync.OfType<SC_ADVENTURE_SYNC_ALL>().Single();
                var walletSync = sync.OfType<SC_SYNC_WALLET>().Single();

                var originalSceneNumId = enterScene.SceneNumId;
                var originalPos = enterScene.Position.Clone();
                var initialStamina = dungeonStatusSync.CurStamina;
                var initialOriginium = walletSync.MoneyList.Single(m => m.Id == "item_originium_recharge").Amount;

                // Pick a real dungeon from assets.Extracted.Dungeons.Values with CostStamina > 0, valid RewardId,
                // and a distinct SceneId in LevelConfigTable so enter/leave scene transitions are verified.
                var dungeon = assets.Extracted.Dungeons.Values
                    .OrderBy(d => d.CostStamina)
                    .ThenBy(d => d.DungeonId, StringComparer.Ordinal)
                    .First(d =>
                        d.CostStamina is > 0 and <= 80 &&
                        !string.IsNullOrWhiteSpace(d.RewardId) &&
                        assets.Extracted.Rewards.TryGetValue(d.RewardId, out var rew) &&
                        rew.ItemBundles is { Count: > 0 } &&
                        !string.IsNullOrWhiteSpace(d.SceneId) &&
                        assets.LevelsByStrId.TryGetValue(d.SceneId, out var lv) &&
                        lv.IdNum != originalSceneNumId);

                chosenDungeonId = dungeon.DungeonId;
                var expectedDungeonSceneNumId = assets.LevelsByStrId[dungeon.SceneId!].IdNum;
                var rewardCfg = assets.Extracted.Rewards[dungeon.RewardId!];

                // 1. CS_ENTER_DUNGEON -> SC_ENTER_DUNGEON + SC_GAME_MECHANICS_SYNC_ENTER_GAME_INST + SC_ENTER_SCENE_NOTIFY
                await client.SendAsync(new CS_ENTER_DUNGEON
                {
                    DungeonId = dungeon.DungeonId,
                    TeamIndex = 0
                });
                var enterDungeonMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

                var scEnterDungeon = enterDungeonMsgs.OfType<SC_ENTER_DUNGEON>().Single();
                Assert.Equal(dungeon.DungeonId, scEnterDungeon.DungeonId);
                Assert.Equal(dungeon.SceneId, scEnterDungeon.SceneId);

                var enterInst = enterDungeonMsgs.OfType<SC_GAME_MECHANICS_SYNC_ENTER_GAME_INST>().Single();
                Assert.Equal(dungeon.DungeonId, enterInst.GameId);
                Assert.False(string.IsNullOrWhiteSpace(enterInst.GameInstId));
                Assert.True(enterInst.GameUniqueId > 0L);
                Assert.False(enterInst.IsReenter);

                var dungeonEnterScene = enterDungeonMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                Assert.Equal(expectedDungeonSceneNumId, dungeonEnterScene.SceneNumId);

                // 2. CS_GAME_MECHANICS_REQ_START -> SC_GAME_MECHANICS_SYNC_CHALLENGE_START
                await client.SendAsync(new CS_GAME_MECHANICS_REQ_START
                {
                    GameId = dungeon.DungeonId
                });
                var challengeStart = await client.ExpectAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_START>();
                Assert.Equal(dungeon.DungeonId, challengeStart.GameId);
                Assert.True(challengeStart.ChallengeStartTs > 0L);
                Assert.True(challengeStart.ChallengeExpireTs > challengeStart.ChallengeStartTs);

                // 3. CS_GAME_MECHANICS_REQ_DO_COMPLETION(IsPass=true) -> SC_GAME_MECHANICS_MODIFY_RECORDS(IsPass=true) + SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE
                await client.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
                {
                    GameId = dungeon.DungeonId,
                    IsPass = true
                });
                var completionMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>(client);

                var modRecAfterComplete = completionMsgs.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>().Single();
                var challengeComplete = completionMsgs.OfType<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>().Single();
                Assert.True(completionMsgs.IndexOf(modRecAfterComplete) < completionMsgs.IndexOf(challengeComplete));
                Assert.Equal(dungeon.DungeonId, challengeComplete.GameId);
                Assert.True(challengeComplete.IsPass);
                Assert.True(challengeComplete.PassTime >= 1_000);
                Assert.Equal(1, challengeComplete.PassedExtraChallengeCount);

                var completeRecord = Assert.Single(modRecAfterComplete.GameRecords, r => r.GameId == dungeon.DungeonId);
                Assert.True(completeRecord.IsPass);
                Assert.True(completeRecord.IsChallenged);
                Assert.True(completeRecord.BestPassTime >= 1_000);
                Assert.True(completeRecord.BestPassTs >= completeRecord.LastEnterGameTs);

                // 4. CS_GAME_MECHANICS_REQ_REWARD(RewardMultiplier=2) -> SC_SYNC_STAMINA + SC_REWARD_TOAST_BEGIN/END(66/67/68) + SC_ADVENTURE_LEVEL_MODIFY + SC_GAME_MECHANICS_MODIFY_RECORDS + SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD
                const int multiplier = 2;
                await client.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
                {
                    GameId = dungeon.DungeonId,
                    RewardMultiplier = multiplier,
                    WithoutStaminaReward = false,
                    UseStaminaReduce = false
                });
                var rewardMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>(client);

                var expectedStaminaCost = dungeon.CostStamina * (uint)multiplier;
                var staminaAfterReward = rewardMsgs.OfType<SC_SYNC_STAMINA>().Single();
                Assert.Equal(-(int)expectedStaminaCost, staminaAfterReward.Delta);
                Assert.Equal(initialStamina - expectedStaminaCost, staminaAfterReward.CurStamina);

                var toastBegins = rewardMsgs.OfType<SC_REWARD_TOAST_BEGIN>().ToList();
                var toastEnds = rewardMsgs.OfType<SC_REWARD_TOAST_END>().ToList();
                Assert.NotEmpty(toastBegins);
                Assert.Equal(toastBegins.Count, toastEnds.Count);
                Assert.All(toastBegins, b => Assert.Contains(b.RewardSourceType, new[]
                {
                    SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonFirstPass,
                    SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonMainReward,
                    SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonExtraReward
                }));

                var mainToastBegin = Assert.Single(
                    toastBegins,
                    b => b.RewardSourceType == SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonMainReward);
                var mainToastEnd = Assert.Single(toastEnds, t => t.RewardToastInstId == mainToastBegin.RewardToastInstId);
                foreach (var bundle in rewardCfg.ItemBundles!)
                {
                    if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0) continue;
                    Assert.Contains(
                        mainToastEnd.RewardVirtualList,
                        ri => ri.Id == bundle.Id && ri.Count == (long)bundle.Count * multiplier);
                }

                var advMods = rewardMsgs.OfType<SC_ADVENTURE_LEVEL_MODIFY>().ToList();
                Assert.NotEmpty(advMods);
                var latestAdvMod = advMods.Last();
                Assert.True(latestAdvMod.Level > advSync.Level || latestAdvMod.Exp > advSync.Exp);

                var completionReward = rewardMsgs.OfType<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>().Single();
                Assert.Equal(dungeon.DungeonId, completionReward.GameId);
                Assert.True(completionReward.IsPass);
                Assert.Equal(multiplier, completionReward.RewardMultiplier);
                Assert.False(completionReward.WithoutStaminaReward);

                var modRecAfterReward = rewardMsgs.OfType<SC_GAME_MECHANICS_MODIFY_RECORDS>().Single();
                var rewardRecord = Assert.Single(modRecAfterReward.GameRecords, r => r.GameId == dungeon.DungeonId);
                Assert.True(rewardRecord.IsPass);
                Assert.True(rewardRecord.OnceRewardGot);

                // 5. CS_RESTART_DUNGEON -> SC_RESTART_DUNGEON_BEGIN + SC_RESTART_DUNGEON + SC_SELF_SCENE_INFO(SlrReviveByDungeonRestart)
                await client.SendAsync(new CS_RESTART_DUNGEON
                {
                    DungeonId = dungeon.DungeonId,
                    CompletionStatus = DUNGEON_COMPLETION_STATUS.DcStatusAfterReward
                });
                var restartMsgs = await CollectUntilAsync<SC_SELF_SCENE_INFO>(client);

                var restartBegin = restartMsgs.OfType<SC_RESTART_DUNGEON_BEGIN>().Single();
                Assert.Equal(dungeon.DungeonId, restartBegin.DungeonId);
                var restartDone = restartMsgs.OfType<SC_RESTART_DUNGEON>().Single();
                Assert.Equal(dungeon.DungeonId, restartDone.DungeonId);
                Assert.NotEmpty(restartMsgs.OfType<SC_CHAR_SYNC_STATUS>());
                var restartSelfScene = restartMsgs.OfType<SC_SELF_SCENE_INFO>().Single();
                Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrReviveByDungeonRestart, restartSelfScene.SelfInfoReason);

                // 6. CS_LEAVE_DUNGEON -> SC_LEAVE_DUNGEON + SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST + returns to original scene
                await client.SendAsync(new CS_LEAVE_DUNGEON
                {
                    DungeonId = dungeon.DungeonId,
                    LeaveType = DUNGEON_LEAVE_TYPE.Default
                });
                var leaveMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);

                var scLeaveDungeon = leaveMsgs.OfType<SC_LEAVE_DUNGEON>().Single();
                Assert.Equal(dungeon.DungeonId, scLeaveDungeon.DungeonId);

                var leaveInst = leaveMsgs.OfType<SC_GAME_MECHANICS_SYNC_LEAVE_GAME_INST>().Single();
                Assert.Equal(dungeon.DungeonId, leaveInst.GameId);
                Assert.Equal(enterInst.GameInstId, leaveInst.GameInstId);
                Assert.Equal(enterInst.GameUniqueId, leaveInst.GameUniqueId);

                var returnedScene = leaveMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                Assert.Equal(originalSceneNumId, returnedScene.SceneNumId);
                Assert.Equal(originalPos.X, returnedScene.Position.X, 2);
                Assert.Equal(originalPos.Z, returnedScene.Position.Z, 2);

                // 7a. CS_DUNGEON_RECOVER_AP via Originium -> consumes 1 item_originium_recharge, +60 stamina via SC_SYNC_STAMINA
                var curStamina = staminaAfterReward.CurStamina;
                await client.SendAsync(new CS_DUNGEON_RECOVER_AP
                {
                    UseMoney = true,
                    ExpectMoneyBuyCount = 1
                });
                var originiumRecoverMsgs = await CollectUntilAsync<SC_SYNC_STAMINA>(client);

                var originiumWalletMod = originiumRecoverMsgs
                    .OfType<SC_WALLET_SYNC_MONEY>()
                    .Single(m => m.Id == "item_originium_recharge");
                Assert.Equal(-1L, originiumWalletMod.OpAmount);
                Assert.Equal(initialOriginium - 1L, originiumWalletMod.Amount);

                var staminaAfterOriginium = originiumRecoverMsgs.OfType<SC_SYNC_STAMINA>().Single();
                Assert.Equal(60, staminaAfterOriginium.Delta);
                Assert.Equal(curStamina + 60u, staminaAfterOriginium.CurStamina);
                curStamina = staminaAfterOriginium.CurStamina;

                // 7b. CS_DUNGEON_RECOVER_AP via real AP supply item -> consumes 1 item from Depot 4, +ApRecoverValue stamina
                var apItem = assets.Extracted.RecoverApItems.Values
                    .OrderBy(a => a.Id, StringComparer.Ordinal)
                    .First(a => a.ApRecoverValue > 0 && !InventoryService.IsWalletCurrency(a.Id, assets));

                await client.SendAsync(new CS_GM_COMMAND { Command = $"give {apItem.Id} 2" });
                var giveApMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                Assert.Contains(apItem.Id, giveApMsgs.OfType<SC_GM_COMMAND>().Single().Result);

                await client.SendAsync(new CS_DUNGEON_RECOVER_AP
                {
                    Items =
                    {
                        new ITEM_BUNDLE { Id = apItem.Id, Count = 1 }
                    }
                });
                var itemRecoverMsgs = await CollectUntilAsync<SC_SYNC_STAMINA>(client);

                var apItemBagMod = itemRecoverMsgs
                    .OfType<SC_ITEM_BAG_SCOPE_MODIFY>()
                    .Single(m => m.Depot.TryGetValue(4, out var d) && d.Items.ContainsKey(apItem.Id));
                Assert.Equal(1, apItemBagMod.Depot[4].Items[apItem.Id]);

                var staminaAfterApItem = itemRecoverMsgs.OfType<SC_SYNC_STAMINA>().Single();
                Assert.Equal((int)apItem.ApRecoverValue, staminaAfterApItem.Delta);
                Assert.Equal(curStamina + apItem.ApRecoverValue, staminaAfterApItem.CurStamina);
                finalStamina = staminaAfterApItem.CurStamina;

                // Ensure Adventure Level >= 2 so AdventureLevelTable level-up rewards exist (Lv 1 has empty rewardId, Lv 2+ has rewards)
                finalAdvLevel = latestAdvMod.Level;
                finalAdvExp = latestAdvMod.Exp;
                if (finalAdvLevel < 2)
                {
                    await client.SendAsync(new CS_GM_COMMAND { Command = "advexp 600" });
                    var advGmMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                    var advAfterGm = advGmMsgs.OfType<SC_ADVENTURE_LEVEL_MODIFY>().Last();
                    finalAdvLevel = advAfterGm.Level;
                    finalAdvExp = advAfterGm.Exp;
                }
                Assert.True(finalAdvLevel >= 2);

                // 8. CS_ADVENTURE_SET_WORLD_LEVEL -> SC_ADVENTURE_WORLD_LEVEL_MODIFY
                await client.SendAsync(new CS_ADVENTURE_SET_WORLD_LEVEL { WorldLevel = 2 });
                var worldLvMod = await client.ExpectAsync<SC_ADVENTURE_WORLD_LEVEL_MODIFY>();
                Assert.Equal(2, worldLvMod.WorldLevel);
                Assert.True(worldLvMod.UnlockWorldLevel >= 2);
                Assert.True(worldLvMod.LastSetWorldLevelTs > 0L);

                // 9. CS_ADVENTURE_TAKE_REWARD_ALL -> grants level-up reward toast(s) and is idempotent on repeat
                await client.SendAsync(new CS_ADVENTURE_TAKE_REWARD_ALL());
                var takeRewardMsgs = await DrainWithPingBarrierAsync(client);

                var advToastBegins = takeRewardMsgs.OfType<SC_REWARD_TOAST_BEGIN>().ToList();
                var advToastEnds = takeRewardMsgs.OfType<SC_REWARD_TOAST_END>().ToList();
                Assert.NotEmpty(advToastBegins);
                Assert.Equal(advToastBegins.Count, advToastEnds.Count);
                Assert.Contains(advToastEnds, e => e.RewardVirtualList.Count > 0);

                // Verify second call claims nothing (already claimed)
                await client.SendAsync(new CS_ADVENTURE_TAKE_REWARD_ALL());
                var secondTakeMsgs = await DrainWithPingBarrierAsync(client);
                Assert.DoesNotContain(secondTakeMsgs, m => m is SC_REWARD_TOAST_BEGIN);
            }

            // Reconnect fresh HeadlessClient and verify dungeon clear record, stamina, and adventure/world level persisted
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var resync = await reconnect.LoginAndCollectInitialSyncAsync(uid);

                var gmSync = resync.OfType<SC_GAME_MECHANICS_SYNC>().Single();
                var persistedRec = Assert.Single(gmSync.GameRecords, r => r.GameId == chosenDungeonId);
                Assert.True(persistedRec.IsPass);
                Assert.True(persistedRec.OnceRewardGot);
                Assert.True(persistedRec.IsChallenged);

                var resyncDungeonStatus = resync.OfType<SC_SYNC_FULL_DUNGEON_STATUS>().Single();
                Assert.Equal(finalStamina, resyncDungeonStatus.CurStamina);

                var resyncAdv = resync.OfType<SC_ADVENTURE_SYNC_ALL>().Single();
                Assert.Equal(finalAdvLevel, resyncAdv.Level);
                Assert.Equal(finalAdvExp, resyncAdv.Exp);
                Assert.Equal(2, resyncAdv.WorldLevel);
                Assert.True(resyncAdv.UnlockWorldLevel >= 2);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task MissionQuestStateMachine_DialogGuideBitsetGameVar_AndReconnectSync_WorkEndToEnd()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("m2_mission");

        try
        {
            var opts = CreateServerOptions(confPort, gamePort, storeDir);
            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            const string uid = "m2mission01";

            // Pick a real 2-quest mission with a valid reward (e.g. a1m1), plus main mission e1m1, plus a third mission to fail
            var shortMission = assets.Extracted.Missions.TryGetValue("a1m1", out var a1m1) &&
                               GetOrderedQuests(a1m1).Count == 2 &&
                               !string.IsNullOrWhiteSpace(a1m1.RewardId) &&
                               assets.Extracted.Rewards.ContainsKey(a1m1.RewardId)
                ? a1m1
                : assets.Extracted.Missions.Values
                    .OrderBy(m => m.MissionId, StringComparer.Ordinal)
                    .First(m =>
                        m.MissionId != "e1m1" &&
                        GetOrderedQuests(m).Count is >= 1 and <= 2 &&
                        !string.IsNullOrWhiteSpace(m.RewardId) &&
                        assets.Extracted.Rewards.TryGetValue(m.RewardId, out var rew) &&
                        rew.ItemBundles is { Count: > 0 });

            var shortMissionQuests = GetOrderedQuests(shortMission);
            Assert.NotEmpty(shortMissionQuests);

            Assert.True(assets.Extracted.Missions.TryGetValue("e1m1", out var e1m1Mission));
            var e1m1Quests = GetOrderedQuests(e1m1Mission);
            Assert.True(e1m1Quests.Count >= 2);

            var failMission = assets.Extracted.Missions.Values
                .OrderBy(m => m.MissionId, StringComparer.Ordinal)
                .First(m =>
                    m.MissionId != shortMission.MissionId &&
                    m.MissionId != "e1m1" &&
                    GetOrderedQuests(m).Count >= 1);

            const int testDialogId = 900101;
            const string testSubmitId = "submit_m2_dialog_001";
            const string testGuideGroupId = "guide_group_m2_e2e_01";
            const int bitsetTypePersist = 100;
            const int bitsetTypeCleared = 101;
            const int customGameVarKey = 777;
            const long customGameVarVal = 424242L;
            const int overrideGameVarKey = 43;
            const long overrideGameVarVal = 99L;

            var submitItemId = assets.Extracted.CharExpItems.Keys.OrderBy(k => k, StringComparer.Ordinal).First();
            int expectedSubmitItemCountAfter;
            long expectedGoldAfterMission;

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);

                var initialBag = sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                var initialSubmitItemCount = initialBag.Depot[4].StackableItems[submitItemId];
                Assert.True(initialSubmitItemCount >= 3);

                var initialGold = sync.OfType<SC_SYNC_WALLET>().Single().MoneyList.Single(m => m.Id == "item_gold").Amount;
                var missionGoldReward = assets.Extracted.Rewards[shortMission.RewardId!].ItemBundles!
                    .Where(b => b.Id == "item_gold")
                    .Sum(b => (long)b.Count);
                foreach (var qid in shortMissionQuests)
                {
                    if (assets.Extracted.Quests.TryGetValue(qid, out var qCfg) &&
                        !string.IsNullOrWhiteSpace(qCfg.RewardId) &&
                        assets.Extracted.Rewards.TryGetValue(qCfg.RewardId, out var qRew) &&
                        qRew.ItemBundles is not null)
                    {
                        missionGoldReward += qRew.ItemBundles
                            .Where(b => b.Id == "item_gold")
                            .Sum(b => (long)b.Count);
                    }
                }
                expectedGoldAfterMission = initialGold + missionGoldReward;

                // 1. CS_ACCEPT_MISSION on real 2-quest mission -> BEGIN, MISSION_STATE_UPDATE(2), QUEST_STATE_UPDATE(2), QUEST_OBJECTIVES_UPDATE, END
                await client.SendAsync(new CS_ACCEPT_MISSION { MissionId = shortMission.MissionId });
                var acceptShortMsgs = await CollectUntilAsync<SC_MISSION_ACCEPT_LOGIC_END>(client);

                var acceptBegin = acceptShortMsgs.OfType<SC_MISSION_ACCEPT_LOGIC_BEGIN>().Single();
                var acceptEnd = acceptShortMsgs.OfType<SC_MISSION_ACCEPT_LOGIC_END>().Single();
                Assert.Equal(shortMission.MissionId, acceptBegin.MissionId);
                Assert.Equal(shortMission.MissionId, acceptEnd.MissionId);
                Assert.False(string.IsNullOrWhiteSpace(acceptBegin.CtxToken));
                Assert.Equal(acceptBegin.CtxToken, acceptEnd.CtxToken);

                var missionStateAccept = acceptShortMsgs.OfType<SC_MISSION_STATE_UPDATE>().Single();
                Assert.Equal(shortMission.MissionId, missionStateAccept.MissionId);
                Assert.Equal(2, missionStateAccept.MissionState);
                Assert.True(missionStateAccept.AcceptTime > 0L);

                var firstQuestState = acceptShortMsgs.OfType<SC_QUEST_STATE_UPDATE>().Single();
                Assert.Equal(shortMissionQuests[0], firstQuestState.QuestId);
                Assert.Equal(2, firstQuestState.QuestState);

                var currentObjUpdate = acceptShortMsgs.OfType<SC_QUEST_OBJECTIVES_UPDATE>().Single();
                Assert.Equal(shortMissionQuests[0], currentObjUpdate.QuestId);
                Assert.NotEmpty(currentObjUpdate.QuestObjectives);

                // 2. CS_TRACK_MISSION -> SC_TRACK_MISSION_CHANGE(MissionId), then CS_STOP_TRACKING_MISSION -> SC_TRACK_MISSION_CHANGE("")
                await client.SendAsync(new CS_TRACK_MISSION { MissionId = shortMission.MissionId });
                var trackResp = await client.ExpectAsync<SC_TRACK_MISSION_CHANGE>();
                Assert.Equal(shortMission.MissionId, trackResp.MissionId);

                await client.SendAsync(new CS_STOP_TRACKING_MISSION());
                var stopTrackResp = await client.ExpectAsync<SC_TRACK_MISSION_CHANGE>();
                Assert.Equal("", stopTrackResp.MissionId);

                // 3. CS_UPDATE_QUEST_OBJECTIVE through every quest of shortMission -> advances to next quest and completes mission (State=3) with reward!
                for (var qIdx = 0; qIdx < shortMissionQuests.Count; qIdx++)
                {
                    var questId = shortMissionQuests[qIdx];
                    var updateReq = BuildCompleteQuestObjectiveRequest(assets, questId, currentObjUpdate);
                    await client.SendAsync(updateReq);
                    var stepMsgs = await DrainWithPingBarrierAsync(client);

                    var completedObjMsg = stepMsgs
                        .OfType<SC_QUEST_OBJECTIVES_UPDATE>()
                        .First(m => m.QuestId == questId);
                    Assert.All(completedObjMsg.QuestObjectives, o => Assert.True(o.IsComplete));

                    Assert.Contains(
                        stepMsgs.OfType<SC_QUEST_STATE_UPDATE>(),
                        q => q.QuestId == questId && q.QuestState == 3);

                    if (qIdx + 1 < shortMissionQuests.Count)
                    {
                        var nextQuestId = shortMissionQuests[qIdx + 1];
                        Assert.Contains(
                            stepMsgs.OfType<SC_QUEST_STATE_UPDATE>(),
                            q => q.QuestId == nextQuestId && q.QuestState == 2);
                        currentObjUpdate = stepMsgs
                            .OfType<SC_QUEST_OBJECTIVES_UPDATE>()
                            .Single(m => m.QuestId == nextQuestId);
                    }
                    else
                    {
                        var completedMissionUpdate = stepMsgs
                            .OfType<SC_MISSION_STATE_UPDATE>()
                            .Single(m => m.MissionId == shortMission.MissionId);
                        Assert.Equal(3, completedMissionUpdate.MissionState);
                        Assert.Equal(1, completedMissionUpdate.SucceedId);

                        Assert.NotEmpty(stepMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
                        var missionToastEnd = stepMsgs.OfType<SC_REWARD_TOAST_END>().Last();
                        Assert.NotEmpty(missionToastEnd.RewardVirtualList);
                    }
                }

                // 4. Accept & advance e1m1 (keep it active and tracked so re-login sync verifies active mission + active quest + TrackMissionId)
                await client.SendAsync(new CS_ACCEPT_MISSION { MissionId = "e1m1" });
                var acceptE1m1Msgs = await CollectUntilAsync<SC_MISSION_ACCEPT_LOGIC_END>(client);
                Assert.Contains(acceptE1m1Msgs.OfType<SC_MISSION_STATE_UPDATE>(), m => m.MissionId == "e1m1" && m.MissionState == 2);
                var e1m1Q1Obj = acceptE1m1Msgs.OfType<SC_QUEST_OBJECTIVES_UPDATE>().Single(q => q.QuestId == e1m1Quests[0]);

                await client.SendAsync(new CS_TRACK_MISSION { MissionId = "e1m1" });
                var trackE1m1 = await client.ExpectAsync<SC_TRACK_MISSION_CHANGE>();
                Assert.Equal("e1m1", trackE1m1.MissionId);

                await client.SendAsync(BuildCompleteQuestObjectiveRequest(assets, e1m1Quests[0], e1m1Q1Obj));
                var advanceE1m1Msgs = await DrainWithPingBarrierAsync(client);
                Assert.Contains(advanceE1m1Msgs.OfType<SC_QUEST_STATE_UPDATE>(), q => q.QuestId == e1m1Quests[0] && q.QuestState == 3);
                Assert.Contains(advanceE1m1Msgs.OfType<SC_QUEST_STATE_UPDATE>(), q => q.QuestId == e1m1Quests[1] && q.QuestState == 2);

                // 5. CS_FAIL_MISSION on a separate accepted mission -> SC_MISSION_FAILED + SC_MISSION_STATE_UPDATE(State=4)
                await client.SendAsync(new CS_ACCEPT_MISSION { MissionId = failMission.MissionId });
                await CollectUntilAsync<SC_MISSION_ACCEPT_LOGIC_END>(client);

                await client.SendAsync(new CS_FAIL_MISSION { MissionId = failMission.MissionId });
                var failMsgs = await CollectUntilAsync<SC_MISSION_STATE_UPDATE>(client);

                var scFailed = failMsgs.OfType<SC_MISSION_FAILED>().Single();
                Assert.Equal(failMission.MissionId, scFailed.MissionId);
                var failedState = failMsgs.OfType<SC_MISSION_STATE_UPDATE>().Single();
                Assert.Equal(failMission.MissionId, failedState.MissionId);
                Assert.Equal(4, failedState.MissionState);

                // 6. CS_FINISH_DIALOG (with DialogExtraInfoType.SubmitItem + SubmitInfo) -> SC_FINISH_DIALOG + SC_SCENE_SUBMIT_ITEM(Ret=true) + item consumed
                await client.SendAsync(new CS_FINISH_DIALOG
                {
                    DialogId = testDialogId,
                    OptionIds = { 1, 2 },
                    FinishNums = { 10 },
                    DialogExtraInfoType = DialogExtraInfoType.SubmitItem,
                    SubmitInfo = new CS_SCENE_SUBMIT_ITEM
                    {
                        SubmitId = testSubmitId,
                        SourceType = SUBMIT_SOURCE_TYPE.Mission,
                        SubmitItemTermList =
                        {
                            new SUBMIT_TERM
                            {
                                SubmitItemList =
                                {
                                    new SUBMIT_ITEM
                                    {
                                        ItemId = submitItemId,
                                        Count = 3u,
                                        IsInst = false
                                    }
                                }
                            }
                        }
                    }
                });
                var dialogMsgs = await CollectUntilAsync<SC_SCENE_SUBMIT_ITEM>(client);

                var finishDialogResp = dialogMsgs.OfType<SC_FINISH_DIALOG>().Single();
                Assert.Equal(testDialogId, finishDialogResp.DialogId);
                Assert.Equal(new[] { 1, 2 }, finishDialogResp.OptionIds.ToArray());
                Assert.Equal(new[] { 10 }, finishDialogResp.FinishNums.ToArray());

                expectedSubmitItemCountAfter = initialSubmitItemCount - 3;
                var submitBagMod = dialogMsgs
                    .OfType<SC_ITEM_BAG_SCOPE_MODIFY>()
                    .Single(m => m.Depot.TryGetValue(4, out var d) && d.Items.ContainsKey(submitItemId));
                Assert.Equal(expectedSubmitItemCountAfter, submitBagMod.Depot[4].Items[submitItemId]);

                var submitResp = dialogMsgs.OfType<SC_SCENE_SUBMIT_ITEM>().Single();
                Assert.Equal(testSubmitId, submitResp.SubmitId);
                Assert.True(submitResp.Ret);

                // 7. CS_COMPLETE_GUIDE_GROUP (IsClose=true) -> SC_COMPLETE_GUIDE_GROUP(IsClosed=true)
                await client.SendAsync(new CS_COMPLETE_GUIDE_GROUP
                {
                    GuideGroupId = testGuideGroupId,
                    IsClose = true
                });
                var guideResp = await client.ExpectAsync<SC_COMPLETE_GUIDE_GROUP>();
                Assert.Equal(testGuideGroupId, guideResp.GuideGroupId);
                Assert.True(guideResp.IsClosed);

                await client.SendAsync(new CS_COMPLETE_GUIDE_GROUP_KEY_STEP { GuideGroupId = testGuideGroupId });
                var guideStepResp = await client.ExpectAsync<SC_COMPLETE_GUIDE_GROUP_KEY_STEP>();
                Assert.Equal(testGuideGroupId, guideStepResp.GuideGroupId);

                // 8. CS_BITSET_ADD / CS_BITSET_REMOVE / CS_BITSET_REMOVE_ALL -> SC_BITSET_*
                await client.SendAsync(new CS_BITSET_ADD
                {
                    Type = bitsetTypePersist,
                    Value = { 5u, 65u, 130u }
                });
                var bitsetAdd1 = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(bitsetTypePersist, bitsetAdd1.Type);
                Assert.Equal(new uint[] { 5u, 65u, 130u }, bitsetAdd1.Value.ToArray());

                await client.SendAsync(new CS_BITSET_REMOVE
                {
                    Type = bitsetTypePersist,
                    Value = { 65u }
                });
                var bitsetRem = await client.ExpectAsync<SC_BITSET_REMOVE>();
                Assert.Equal(bitsetTypePersist, bitsetRem.Type);
                Assert.Equal(new uint[] { 65u }, bitsetRem.Value.ToArray());

                await client.SendAsync(new CS_BITSET_ADD
                {
                    Type = bitsetTypeCleared,
                    Value = { 10u, 20u }
                });
                var bitsetAdd2 = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(bitsetTypeCleared, bitsetAdd2.Type);

                await client.SendAsync(new CS_BITSET_REMOVE_ALL { Type = bitsetTypeCleared });
                var bitsetRemAll = await client.ExpectAsync<SC_BITSET_REMOVE_ALL>();
                Assert.Equal(bitsetTypeCleared, bitsetRemAll.Type);

                // 9. CS_UPDATE_CLIENT_GAME_VAR -> SC_UPDATE_GAME_VAR
                await client.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR
                {
                    Key = customGameVarKey,
                    Value = customGameVarVal
                });
                var gvResp1 = await client.ExpectAsync<SC_UPDATE_GAME_VAR>();
                Assert.Equal(customGameVarKey, gvResp1.Key);
                Assert.Equal(customGameVarVal, gvResp1.Value);
                Assert.Equal(0, gvResp1.Type);

                await client.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR
                {
                    Key = overrideGameVarKey,
                    Value = overrideGameVarVal
                });
                var gvResp2 = await client.ExpectAsync<SC_UPDATE_GAME_VAR>();
                Assert.Equal(overrideGameVarKey, gvResp2.Key);
                Assert.Equal(overrideGameVarVal, gvResp2.Value);
                Assert.Equal(0, gvResp2.Type);

                // Flush all handler SaveAsync calls before disconnecting
                await DrainWithPingBarrierAsync(client);
            }

            // 10. Reconnect fresh HeadlessClient with same UID -> verify missions, finished dialogs,
            //     completed guides, bitset bits, client game vars, and inventory/wallet all synced accurately!
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var resync = await reconnect.LoginAndCollectInitialSyncAsync(uid);

                // Missions & active quests
                var missionSync = resync.OfType<SC_SYNC_ALL_MISSION>().Single();
                Assert.Equal("e1m1", missionSync.TrackMissionId);

                Assert.True(missionSync.Missions.TryGetValue(shortMission.MissionId, out var syncedShortMission));
                Assert.Equal(3, syncedShortMission.MissionState);
                Assert.Equal(1, syncedShortMission.SucceedId);
                foreach (var qid in shortMissionQuests)
                    Assert.False(missionSync.CurQuests.ContainsKey(qid));

                Assert.True(missionSync.Missions.TryGetValue("e1m1", out var syncedE1m1));
                Assert.Equal(2, syncedE1m1.MissionState);
                Assert.True(missionSync.CurQuests.TryGetValue(e1m1Quests[1], out var syncedE1m1Q2));
                Assert.Equal(2, syncedE1m1Q2.QuestState);
                Assert.False(missionSync.CurQuests.ContainsKey(e1m1Quests[0]));

                Assert.True(missionSync.Missions.TryGetValue(failMission.MissionId, out var syncedFailedMission));
                Assert.Equal(4, syncedFailedMission.MissionState);
                foreach (var qid in GetOrderedQuests(failMission))
                    Assert.False(missionSync.CurQuests.ContainsKey(qid));

                // Finished dialogs
                var dialogSync = resync.OfType<SC_SYNC_ALL_DIALOG>().Single();
                var syncedDialog = Assert.Single(dialogSync.DialogList, d => d.DialogId == testDialogId);
                Assert.Equal(new[] { 1, 2 }, syncedDialog.OptionIds.ToArray());
                Assert.Equal(new[] { 10 }, syncedDialog.FinishNums.ToArray());

                // Completed guides
                var guideSync = resync.OfType<SC_SYNC_ALL_GUIDE>().Single();
                var syncedGuide = Assert.Single(guideSync.GuideGroupList, g => g.GuideGroupId == testGuideGroupId);
                Assert.Equal(3, syncedGuide.GuideState);

                // Bitset bits
                var bitsetSync = resync.OfType<SC_SYNC_ALL_BITSET>().Single();
                var persistedBitset = bitsetSync.Bitset.Single(b => b.Type == bitsetTypePersist);
                Assert.True(IsBitSet(persistedBitset, 5));
                Assert.False(IsBitSet(persistedBitset, 65));
                Assert.True(IsBitSet(persistedBitset, 130));

                var clearedBitset = bitsetSync.Bitset.Single(b => b.Type == bitsetTypeCleared);
                Assert.All(clearedBitset.Value, word => Assert.Equal(0UL, word));

                // Client game vars
                var gameVarSync = resync.OfType<SC_SYNC_ALL_GAME_VAR>().Single();
                Assert.Equal(customGameVarVal, gameVarSync.ClientVars[customGameVarKey]);
                Assert.Equal(overrideGameVarVal, gameVarSync.ClientVars[overrideGameVarKey]);

                // Persisted dialog item consumption & mission reward gold
                var resyncBag = resync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                Assert.Equal(expectedSubmitItemCountAfter, resyncBag.Depot[4].StackableItems[submitItemId]);

                var resyncWallet = resync.OfType<SC_SYNC_WALLET>().Single();
                Assert.Equal(expectedGoldAfterMission, resyncWallet.MoneyList.Single(m => m.Id == "item_gold").Amount);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    private static ServerOptions CreateServerOptions(int confPort, int gamePort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = false
    };

    private static void CleanupDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<TTerminal>(
        HeadlessClient client,
        Func<TTerminal, bool>? predicate = null,
        TimeSpan? timeout = null)
        where TTerminal : class, IMessage
    {
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));

        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;

            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(TTerminal).Name}.");

            var msg = item.Value.Message;
            collected.Add(msg);
            if (msg is TTerminal terminal && (predicate is null || predicate(terminal)))
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(TTerminal).Name}.");
    }

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(
        HeadlessClient client,
        TimeSpan? timeout = null)
    {
        var pingTs = Interlocked.Increment(ref _pingCounter);
        await client.SendAsync(new CS_PING { ClientTs = pingTs });
        return await CollectUntilAsync<SC_PING>(client, p => p.ClientTs == pingTs, timeout);
    }

    private static List<string> GetOrderedQuests(MissionTableEntry mission)
    {
        if (mission.MainPathQuests is { Count: > 0 })
            return mission.MainPathQuests;
        if (mission.QuestIds is { Count: > 0 })
            return mission.QuestIds;
        return [];
    }

    private static CS_UPDATE_QUEST_OBJECTIVE BuildCompleteQuestObjectiveRequest(
        AssetManager assets,
        string questId,
        SC_QUEST_OBJECTIVES_UPDATE objUpdate)
    {
        assets.Extracted.Quests.TryGetValue(questId, out var questEntry);
        var req = new CS_UPDATE_QUEST_OBJECTIVE { QuestId = questId };

        foreach (var obj in objUpdate.QuestObjectives)
        {
            var cfgObj = questEntry?.Objectives?.FirstOrDefault(o =>
                string.Equals(o.UniqueId, obj.ConditionId, StringComparison.Ordinal));
            var target = cfgObj is { ProgressToCompare: > 0 } ? cfgObj.ProgressToCompare : 1;

            req.ObjectiveValueOps.Add(new OBJECTIVE_VALUE_OP
            {
                ConditionId = obj.ConditionId,
                Value = target,
                IsAdd = false
            });
        }

        return req;
    }

    private static bool IsBitSet(BITSET_DATA data, int bit)
    {
        var wordIdx = bit >> 6;
        if (wordIdx < 0 || wordIdx >= data.Value.Count)
            return false;
        return (data.Value[wordIdx] & (1UL << (bit & 63))) != 0UL;
    }
}
