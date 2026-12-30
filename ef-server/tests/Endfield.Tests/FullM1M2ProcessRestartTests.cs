using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server.Admin;
using Endfield.Server.Assets;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Full-stack Real OS Process Restart Persistence E2E Test covering ALL M1 + M2 systems together:
/// Web Admin Box Import, Web GM &amp; In-Game GM, Shop, Weapon Growth (Exp/Breakthrough/Refine),
/// Character Skill Level-Up, Dungeon Lifecycle &amp; Adventure EXP, Mission &amp; Tracking, Dialog,
/// Client GameVar, Bitset, and Factory / AIC (Hub Place, STT Node Unlock, PinBoard).
/// Kills OS process #1 completely after CS_FLUSH_SYNC, launches OS process #2 against the same
/// --store-dir, and verifies every mutation via BOTH TCP login sync AND HTTP GET /api/admin/players/{uid}.
/// </summary>
public sealed class FullM1M2ProcessRestartTests
{
    [Fact]
    public async Task RealProcessRestart_PersistsAllM1AndM2SystemsEndToEnd()
    {
        var serverDll = ResolveServerDllPath();
        var storeDir = TestPaths.CreateTempDir("full_m1_m2_restart");

        using var assets = new AssetManager(
            new ServerOptions { AssetsDir = TestPaths.AssetsDir },
            NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);

        const string uid = "fullm1m2e2e";
        const string expectedRoleName = "EndfieldMasterM1M2";
        const int testDialogId = 900777;
        const int testGameVarKey = 8801;
        const long testGameVarValue = 135792468L;
        const int testBitsetType = 5;
        const uint testBitsetVal = 137u;
        const int testPinPos = 3;
        const ulong testPinNumId = 777UL;

        // Select verified 1.7.2 entries directly from loaded assets
        var fourChars = SelectFourPlayableCharacters(assets);
        var char0 = fourChars[0];
        var targetSkillId = assets.CharSkillMap[char0].AllSkills[0];
        var targetWeapon = SelectCompatibleWeaponForChar(assets, char0);
        var (expectedBreak1Lv, expCardsNeeded, break1Items) = ComputeWeaponBreak1Plan(assets, targetWeapon);
        var shopGoods = SelectAffordableShopGoods(assets);
        var dungeon = SelectCompletableDungeon(assets);
        var mission = SelectAcceptableMission(assets);
        var sttNode = assets.Extracted.FacSttNodes.Values.FirstOrDefault(n => !n.AlreadyUnlock)
                      ?? assets.Extracted.FacSttNodes.Values.First();

        try
        {
            ulong char0ObjId;
            ulong equippedWeaponInstId;
            ulong dupWeaponInstId;
            uint hubNodeId;
            string pinChapterId;
            int expectedAdvLevel;
            long expectedAdvExp;

            // =================================================================
            // Phase 1: Spawn OS Process #1, execute all M1 + M2 mutations, kill
            // =================================================================
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            var proc1Log = new ConcurrentQueue<string>();

            using (var proc1 = StartServerProcess(serverDll, confPort1, gamePort1, adminPort1, storeDir, proc1Log))
            {
                try
                {
                    await WaitForPortAsync("127.0.0.1", gamePort1, proc1, proc1Log, TimeSpan.FromSeconds(20));
                    await WaitForPortAsync("127.0.0.1", confPort1, proc1, proc1Log, TimeSpan.FromSeconds(10));
                    await WaitForPortAsync("127.0.0.1", adminPort1, proc1, proc1Log, TimeSpan.FromSeconds(10));

                    using var adminHttp1 = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };
                    await using var c1 = new HeadlessClient();
                    await c1.ConnectAsync("127.0.0.1", gamePort1);
                    await c1.LoginAndCollectInitialSyncAsync(uid);

                    // 1. Import Box via POST /api/admin/players/{uid}/import-box
                    var boxWallet = new Dictionary<string, long>(StringComparer.Ordinal)
                    {
                        ["item_gold"] = 500_000,
                        ["item_diamond"] = 100_000
                    };
                    if (!boxWallet.ContainsKey(shopGoods.MoneyId))
                        boxWallet[shopGoods.MoneyId] = 100_000;

                    var boxItems = new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        ["item_weapon_expcard_high"] = (int)expCardsNeeded + 100
                    };
                    foreach (var reqItem in break1Items)
                    {
                        if (!string.IsNullOrWhiteSpace(reqItem.Id) && reqItem.Count > 0)
                            boxItems[reqItem.Id] = boxItems.GetValueOrDefault(reqItem.Id) + reqItem.Count * 10;
                    }

                    var boxReq = new BoxImportRequest
                    {
                        RoleName = expectedRoleName,
                        AdventureLevel = 1,
                        WorldLevel = 1,
                        ReplaceExistingRoster = true,
                        Characters =
                        [
                            new BoxCharEntry
                            {
                                CharId = fourChars[0],
                                Level = 40,
                                BreakStage = 2,
                                PotentialLevel = 2,
                                AllSkillLevel = 2,
                                Weapon = new BoxWeaponEntry
                                {
                                    WeaponId = targetWeapon.WeaponId,
                                    Level = 1,
                                    BreakthroughLv = 0,
                                    RefineLv = 0,
                                    IsLocked = false
                                }
                            },
                            new BoxCharEntry
                            {
                                CharId = fourChars[1],
                                Level = 50,
                                BreakStage = 2,
                                PotentialLevel = 1,
                                AllSkillLevel = 3
                            },
                            new BoxCharEntry
                            {
                                CharId = fourChars[2],
                                Level = 30,
                                BreakStage = 1,
                                PotentialLevel = 0,
                                AllSkillLevel = 2
                            },
                            new BoxCharEntry
                            {
                                CharId = fourChars[3],
                                Level = 20,
                                BreakStage = 1,
                                PotentialLevel = 0,
                                AllSkillLevel = 1
                            }
                        ],
                        ExtraWeapons =
                        [
                            new BoxWeaponEntry
                            {
                                WeaponId = targetWeapon.WeaponId,
                                Level = 1,
                                BreakthroughLv = 0,
                                RefineLv = 0,
                                IsLocked = false
                            }
                        ],
                        Teams =
                        [
                            new BoxTeamEntry
                            {
                                TeamIndex = 0,
                                Name = "AlphaSquad",
                                CharIds = [.. fourChars],
                                LeaderCharId = fourChars[0]
                            },
                            new BoxTeamEntry
                            {
                                TeamIndex = 1,
                                Name = "BetaSquad",
                                CharIds = [fourChars[3], fourChars[2]],
                                LeaderCharId = fourChars[3]
                            }
                        ],
                        Wallet = boxWallet,
                        Items = boxItems
                    };

                    var importResp = await adminHttp1.PostAsJsonAsync($"/api/admin/players/{uid}/import-box", boxReq);
                    Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);
                    var importReport = await importResp.Content.ReadFromJsonAsync<BoxImportReport>();
                    Assert.NotNull(importReport);
                    Assert.True(importReport.SyncedLive);
                    Assert.Equal(4, importReport.CharsAdded);
                    Assert.Equal(2, importReport.TeamsUpdated);
                    Assert.Empty(importReport.Warnings);

                    // Drain live TCP sync pushed by BoxImporterService
                    var liveBase = await c1.ExpectAsync<SC_SYNC_BASE_DATA>();
                    Assert.Equal(expectedRoleName, liveBase.RoleName);
                    var liveItemBag = await c1.ExpectAsync<SC_ITEM_BAG_SCOPE_SYNC>();
                    var liveCharBag = await c1.ExpectAsync<SC_SYNC_CHAR_BAG_INFO>();
                    await c1.ExpectAsync<SC_SYNC_WALLET>();
                    await c1.ExpectAsync<SC_SELF_SCENE_INFO>();

                    var char0Info = liveCharBag.CharInfo.Single(c => c.Templateid == char0);
                    char0ObjId = char0Info.Objid;
                    equippedWeaponInstId = char0Info.WeaponId;
                    Assert.True(equippedWeaponInstId > 0);

                    var targetWpnTmplNum = assets.ItemStrToNum[targetWeapon.WeaponId];
                    dupWeaponInstId = liveItemBag.Depot[1].InstList
                        .First(g => g.Inst.Weapon.TemplateId == targetWpnTmplNum &&
                                    g.Inst.InstId != equippedWeaponInstId &&
                                    g.Inst.Weapon.EquipCharId == 0UL)
                        .Inst.InstId;
                    Assert.True(dupWeaponInstId > 0);

                    // 2. Web GM command (POST /api/admin/players/{uid}/gm) + In-game CS_GM_COMMAND
                    var webGmResp = await adminHttp1.PostAsJsonAsync(
                        $"/api/admin/players/{uid}/gm",
                        new GmCommandRequest { Command = "money item_gold +250000" });
                    Assert.Equal(HttpStatusCode.OK, webGmResp.StatusCode);
                    using (var gmDoc = JsonDocument.Parse(await webGmResp.Content.ReadAsStringAsync()))
                    {
                        Assert.True(gmDoc.RootElement.GetProperty("ok").GetBoolean());
                    }

                    var liveGoldPush = await c1.ExpectAsync<SC_WALLET_SYNC_MONEY>();
                    Assert.Equal("item_gold", liveGoldPush.Id);
                    Assert.Equal(750_000L, liveGoldPush.Amount);

                    await c1.SendAsync(new CS_GM_COMMAND { Command = "advexp 500" });
                    var inGameGmAdv = await c1.ExpectAsync<SC_ADVENTURE_LEVEL_MODIFY>();
                    Assert.True(inGameGmAdv.Level > 1 || inGameGmAdv.Exp >= 500);
                    var inGameGmResp = await c1.ExpectAsync<SC_GM_COMMAND>();
                    Assert.Contains("Added 500 adventure EXP", inGameGmResp.Result);

                    // 3. Buy a real 1.7.2 shop item (CS_SHOP_BUY)
                    await c1.SendAsync(new CS_SHOP_BUY
                    {
                        ShopId = shopGoods.ShopId,
                        GoodsId = shopGoods.GoodsId,
                        Count = 1
                    });
                    var shopBuyResp = await c1.ExpectAsync<SC_SHOP_BUY_RESP>();
                    Assert.Equal(shopGoods.GoodsId, shopBuyResp.GoodsId);
                    Assert.Equal(1, shopBuyResp.Count);

                    // 4. Upgrade weapon (Exp -> Breakthrough -> Refine) & character skill
                    var wpnExpReq = new CS_WEAPON_ADD_EXP { Weaponid = equippedWeaponInstId };
                    wpnExpReq.CostItemId2Count["item_weapon_expcard_high"] = expCardsNeeded;
                    await c1.SendAsync(wpnExpReq);
                    var wpnExpResp = await c1.ExpectAsync<SC_WEAPON_ADD_EXP>();
                    Assert.Equal(equippedWeaponInstId, wpnExpResp.Weaponid);
                    Assert.Equal(expectedBreak1Lv, wpnExpResp.WeaponLv);

                    await c1.SendAsync(new CS_WEAPON_BREAKTHROUGH { Weaponid = equippedWeaponInstId });
                    var wpnBtResp = await c1.ExpectAsync<SC_WEAPON_BREAKTHROUGH>();
                    Assert.Equal(equippedWeaponInstId, wpnBtResp.Weaponid);
                    Assert.Equal(1u, wpnBtResp.BreakthroughLv);

                    var wpnRefineReq = new CS_WEAPON_REFINE_UPGRADE
                    {
                        Weaponid = equippedWeaponInstId,
                        UpgradeRefineLv = 1
                    };
                    wpnRefineReq.CostWeaponIds.Add(dupWeaponInstId);
                    await c1.SendAsync(wpnRefineReq);
                    var wpnRefineResp = await c1.ExpectAsync<SC_WEAPON_REFINE_UPGRADE>();
                    Assert.Equal(equippedWeaponInstId, wpnRefineResp.Weaponid);
                    Assert.Equal(1u, wpnRefineResp.RefineLv);

                    await c1.SendAsync(new CS_CHAR_SKILL_LEVEL_UP
                    {
                        CharObjId = char0ObjId,
                        SkillId = targetSkillId
                    });
                    var skillUpResp = await c1.ExpectAsync<SC_CHAR_SKILL_LEVEL_UP>();
                    Assert.Equal(char0ObjId, skillUpResp.CharObjId);
                    Assert.Equal(targetSkillId, skillUpResp.LevelInfo.SkillId);
                    Assert.Equal(3, skillUpResp.LevelInfo.SkillLevel);

                    // 5. Enter, complete, claim rewards & leave a real 1.7.2 dungeon
                    await c1.SendAsync(new CS_ENTER_DUNGEON
                    {
                        DungeonId = dungeon.DungeonId,
                        TeamIndex = 0
                    });
                    var enterDungResp = await c1.ExpectAsync<SC_ENTER_DUNGEON>();
                    Assert.Equal(dungeon.DungeonId, enterDungResp.DungeonId);
                    await c1.ExpectAsync<SC_ENTER_SCENE_NOTIFY>();

                    await c1.SendAsync(new CS_GAME_MECHANICS_REQ_DO_COMPLETION
                    {
                        GameId = dungeon.DungeonId,
                        IsPass = true
                    });
                    await c1.ExpectAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>();
                    var compResp = await c1.ExpectAsync<SC_GAME_MECHANICS_SYNC_CHALLENGE_COMPLETE>();
                    Assert.Equal(dungeon.DungeonId, compResp.GameId);
                    Assert.True(compResp.IsPass);
                    Assert.True(compResp.PassTime >= 1_000);

                    await c1.SendAsync(new CS_GAME_MECHANICS_REQ_REWARD
                    {
                        GameId = dungeon.DungeonId,
                        RewardMultiplier = 1
                    });
                    var recAfterReward = await c1.ExpectAsync<SC_GAME_MECHANICS_MODIFY_RECORDS>();
                    Assert.Contains(recAfterReward.GameRecords, r => r.GameId == dungeon.DungeonId && r.IsPass && r.OnceRewardGot);
                    var rewardResp = await c1.ExpectAsync<SC_GAME_MECHANICS_SYNC_COMPLETION_REWARD>();
                    Assert.Equal(dungeon.DungeonId, rewardResp.GameId);
                    Assert.True(rewardResp.IsPass);

                    var lastAdvMod = c1.ReceivedLog
                        .Select(x => x.Message)
                        .OfType<SC_ADVENTURE_LEVEL_MODIFY>()
                        .Last();
                    expectedAdvLevel = lastAdvMod.Level;
                    expectedAdvExp = lastAdvMod.Exp;
                    Assert.True(expectedAdvLevel > 1 || expectedAdvExp > 0);

                    await c1.SendAsync(new CS_LEAVE_DUNGEON
                    {
                        DungeonId = dungeon.DungeonId,
                        LeaveType = DUNGEON_LEAVE_TYPE.Default
                    });
                    var leaveDungResp = await c1.ExpectAsync<SC_LEAVE_DUNGEON>();
                    Assert.Equal(dungeon.DungeonId, leaveDungResp.DungeonId);
                    await c1.ExpectAsync<SC_ENTER_SCENE_NOTIFY>();

                    // 6. Accept & track mission, finish dialog, update client GameVar & Bitset
                    await c1.SendAsync(new CS_ACCEPT_MISSION { MissionId = mission.MissionId });
                    var acceptEnd = await c1.ExpectAsync<SC_MISSION_ACCEPT_LOGIC_END>();
                    Assert.Equal(mission.MissionId, acceptEnd.MissionId);

                    await c1.SendAsync(new CS_TRACK_MISSION { MissionId = mission.MissionId });
                    var trackResp = await c1.ExpectAsync<SC_TRACK_MISSION_CHANGE>();
                    Assert.Equal(mission.MissionId, trackResp.MissionId);

                    await c1.SendAsync(new CS_FINISH_DIALOG
                    {
                        DialogId = testDialogId,
                        OptionIds = { 1, 3 },
                        FinishNums = { 2 }
                    });
                    var dialogResp = await c1.ExpectAsync<SC_FINISH_DIALOG>();
                    Assert.Equal(testDialogId, dialogResp.DialogId);

                    await c1.SendAsync(new CS_UPDATE_CLIENT_GAME_VAR
                    {
                        Key = testGameVarKey,
                        Value = testGameVarValue
                    });
                    var varResp = await c1.ExpectAsync<SC_UPDATE_GAME_VAR>();
                    Assert.Equal(testGameVarKey, varResp.Key);
                    Assert.Equal(testGameVarValue, varResp.Value);

                    await c1.SendAsync(new CS_BITSET_ADD
                    {
                        Type = testBitsetType,
                        Value = { testBitsetVal }
                    });
                    var bitsetResp = await c1.ExpectAsync<SC_BITSET_ADD>();
                    Assert.Equal(testBitsetType, bitsetResp.Type);
                    Assert.Contains(testBitsetVal, bitsetResp.Value);

                    // 7. Factory: Place sp_hub_1, unlock STT node, set pin
                    await c1.SendAsync(new CS_FACTORY_OP
                    {
                        Index = "restart_place_hub",
                        OpType = FACTORY_OP_TYPE.Place,
                        ChapterId = "domain_2",
                        Place = new CSD_FACTORY_OP_PLACE
                        {
                            TemplateId = "sp_hub_1",
                            MapId = 1,
                            Position = new SCD_VEC3_INT { X = 15, Y = 0, Z = 25 },
                            Direction = new SCD_VEC3_INT { X = 0, Y = 0, Z = 0 }
                        }
                    });
                    var hubPlaceRet = await c1.ExpectAsync<SC_FACTORY_OP_RET>();
                    Assert.Equal(FACTORY_OP_RET_CODE.Ok, hubPlaceRet.RetCode);
                    Assert.True(hubPlaceRet.Place.NodeId > 0);
                    hubNodeId = hubPlaceRet.Place.NodeId;

                    await c1.SendAsync(new CS_FACTORY_STT_UNLOCK_NODE { NodeId = sttNode.TechId });
                    var sttMod = await c1.ExpectAsync<SC_FACTORY_MODIFY_STT>();
                    Assert.Contains(sttMod.Nodes, n => n.Id == sttNode.TechId && n.State == 1);

                    await c1.SendAsync(new CS_FACTORY_PIN_SET
                    {
                        ScopeName = 1,
                        Pos = testPinPos,
                        StrId = "sp_hub_1",
                        NumId = testPinNumId,
                        Release = false
                    });
                    var pinMod = await c1.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_PIN_BOARD>();
                    pinChapterId = pinMod.ChapterId;
                    Assert.Contains(pinMod.Modified, p => p.Pos == testPinPos && p.StrId == "sp_hub_1" && p.NumId == testPinNumId);

                    // 8. CS_FLUSH_SYNC -> then kill OS process #1 completely
                    await c1.SendAsync(new CS_FLUSH_SYNC { ClientTs = 88888 });
                    var flushResp = await c1.ExpectAsync<SC_FLUSH_SYNC>();
                    Assert.Equal(88888UL, flushResp.ClientTs);
                }
                finally
                {
                    StopProcess(proc1);
                }
            }

            // Confirm JSON save file was persisted to disk with CurrentSchemaVersion
            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            Assert.True(File.Exists(savePath), $"Expected persisted save file at {savePath}");
            using (var saveDoc = JsonDocument.Parse(await File.ReadAllTextAsync(savePath)))
            {
                Assert.Equal(PlayerSaveData.CurrentSchemaVersion, saveDoc.RootElement.GetProperty("schemaVersion").GetInt32());
                Assert.Equal(uid, saveDoc.RootElement.GetProperty("uid").GetString());
            }

            // =================================================================
            // Phase 2: Spawn OS Process #2 against SAME --store-dir and assert
            // EVERY M1 & M2 mutation survived via TCP sync AND HTTP Admin API
            // =================================================================
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            var proc2Log = new ConcurrentQueue<string>();

            using (var proc2 = StartServerProcess(serverDll, confPort2, gamePort2, adminPort2, storeDir, proc2Log))
            {
                try
                {
                    await WaitForPortAsync("127.0.0.1", gamePort2, proc2, proc2Log, TimeSpan.FromSeconds(20));
                    await WaitForPortAsync("127.0.0.1", confPort2, proc2, proc2Log, TimeSpan.FromSeconds(10));
                    await WaitForPortAsync("127.0.0.1", adminPort2, proc2, proc2Log, TimeSpan.FromSeconds(10));

                    // A. Reconnect TCP HeadlessClient and verify ALL login sync messages
                    await using var c2 = new HeadlessClient();
                    await c2.ConnectAsync("127.0.0.1", gamePort2);
                    var sync2 = await c2.LoginAndCollectInitialSyncAsync(uid);

                    // Profile RoleName
                    var baseSync2 = sync2.OfType<SC_SYNC_BASE_DATA>().Single();
                    Assert.Equal(expectedRoleName, baseSync2.RoleName);

                    // Imported roster, teams & upgraded character skill level
                    var charBag2 = sync2.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                    Assert.Equal(4, charBag2.CharInfo.Count);
                    Assert.Equal(7, charBag2.TeamInfo.Count);
                    Assert.Equal("AlphaSquad", charBag2.TeamInfo[0].TeamName);
                    Assert.Equal(4, charBag2.TeamInfo[0].CharTeam.Count);
                    Assert.Equal(char0ObjId, charBag2.TeamInfo[0].Leaderid);
                    Assert.Equal("BetaSquad", charBag2.TeamInfo[1].TeamName);
                    Assert.Equal(2, charBag2.TeamInfo[1].CharTeam.Count);

                    var restoredChar0 = charBag2.CharInfo.Single(c => c.Objid == char0ObjId);
                    Assert.Equal(char0, restoredChar0.Templateid);
                    Assert.Equal(40, restoredChar0.Level);
                    Assert.Equal(2u, restoredChar0.PotentialLevel);
                    Assert.Equal(equippedWeaponInstId, restoredChar0.WeaponId);
                    var restoredSkill = restoredChar0.SkillInfo.LevelInfo.Single(s => s.SkillId == targetSkillId);
                    Assert.Equal(3, restoredSkill.SkillLevel);

                    // Upgraded weapon level / breakthrough / refine (and consumed duplicate)
                    var itemBag2 = sync2.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                    var restoredWeapon = itemBag2.Depot[1].InstList
                        .Single(g => g.Inst.InstId == equippedWeaponInstId)
                        .Inst.Weapon;
                    Assert.Equal(expectedBreak1Lv, restoredWeapon.WeaponLv);
                    Assert.Equal(1u, restoredWeapon.BreakthroughLv);
                    Assert.Equal(1u, restoredWeapon.RefineLv);
                    Assert.DoesNotContain(itemBag2.Depot[1].InstList, g => g.Inst.InstId == dupWeaponInstId);

                    // Shop purchased count in SC_SHOP_SYNC
                    var shopSync2 = sync2.OfType<SC_SHOP_SYNC>().Single();
                    var shopLim2 = shopSync2.FrequencyLimits.Single(f => f.FrequencyLimitId == shopGoods.GoodsId);
                    Assert.Equal(1, shopLim2.Count);

                    // Dungeon cleared record in SC_GAME_MECHANICS_SYNC & Adventure level/exp in SC_ADVENTURE_SYNC_ALL
                    var mechSync2 = sync2.OfType<SC_GAME_MECHANICS_SYNC>().Single();
                    var dungRec2 = mechSync2.GameRecords.Single(r => r.GameId == dungeon.DungeonId);
                    Assert.True(dungRec2.IsPass);
                    Assert.True(dungRec2.IsChallenged);
                    Assert.True(dungRec2.OnceRewardGot);

                    var advSync2 = sync2.OfType<SC_ADVENTURE_SYNC_ALL>().Single();
                    Assert.Equal(expectedAdvLevel, advSync2.Level);
                    Assert.Equal(expectedAdvExp, advSync2.Exp);
                    Assert.True(advSync2.Level > 1 || advSync2.Exp > 0);

                    // Active mission & trackMissionId in SC_SYNC_ALL_MISSION
                    var missionSync2 = sync2.OfType<SC_SYNC_ALL_MISSION>().Single();
                    Assert.Equal(mission.MissionId, missionSync2.TrackMissionId);
                    Assert.True(missionSync2.Missions.TryGetValue(mission.MissionId, out var restoredMission));
                    Assert.Equal(2, restoredMission.MissionState);

                    // Finished dialog in SC_SYNC_ALL_DIALOG
                    var dialogSync2 = sync2.OfType<SC_SYNC_ALL_DIALOG>().Single();
                    var restoredDialog = dialogSync2.DialogList.Single(d => d.DialogId == testDialogId);
                    Assert.Equal(new[] { 1, 3 }, restoredDialog.OptionIds.ToArray());
                    Assert.Equal(new[] { 2 }, restoredDialog.FinishNums.ToArray());

                    // Client GameVar in SC_SYNC_ALL_GAME_VAR
                    var gameVarSync2 = sync2.OfType<SC_SYNC_ALL_GAME_VAR>().Single();
                    Assert.Equal(testGameVarValue, gameVarSync2.ClientVars[testGameVarKey]);

                    // Bitset bit in SC_SYNC_ALL_BITSET
                    var bitsetSync2 = sync2.OfType<SC_SYNC_ALL_BITSET>().Single();
                    var bitset5 = bitsetSync2.Bitset.Single(b => b.Type == testBitsetType);
                    var wordIdx = (int)(testBitsetVal >> 6);
                    var bitMask = 1UL << (int)(testBitsetVal & 63);
                    Assert.NotEqual(0UL, bitset5.Value[wordIdx] & bitMask);

                    // Factory sp_hub_1 node + unlocked STT node + pin in SC_FACTORY_SYNC / SC_FACTORY_SYNC_CHAPTER
                    var facSync2 = sync2.OfType<SC_FACTORY_SYNC>().Single();
                    Assert.Contains(facSync2.Stt.Nodes, n => n.Id == sttNode.TechId && n.State == 1);

                    var facChapter2 = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
                    var restoredHub = facChapter2.Nodes.Single(n => n.NodeId == hubNodeId);
                    Assert.Equal("sp_hub_1", restoredHub.TemplateId);
                    Assert.Equal(15, restoredHub.Transform.Position.X);
                    Assert.Equal(25, restoredHub.Transform.Position.Z);
                    Assert.True(facChapter2.Blackboard.Power.PowerGen >= 200);
                    Assert.False(facChapter2.Blackboard.Power.IsStopByPower);

                    var facPinChapter = sync2.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == pinChapterId);
                    var restoredPin = facPinChapter.PinBoard.Cards.Single(p => p.Pos == testPinPos);
                    Assert.Equal("sp_hub_1", restoredPin.StrId);
                    Assert.Equal(testPinNumId, restoredPin.NumId);

                    // B. Query HTTP GET /api/admin/players/{uid} and cross-check every persisted M1 & M2 field
                    using var adminHttp2 = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort2}") };
                    var playerResp = await adminHttp2.GetAsync($"/api/admin/players/{uid}");
                    Assert.Equal(HttpStatusCode.OK, playerResp.StatusCode);
                    var savedPlayer = await playerResp.Content.ReadFromJsonAsync<PlayerSaveData>();
                    Assert.NotNull(savedPlayer);

                    Assert.Equal(uid, savedPlayer.Uid);
                    Assert.Equal(expectedRoleName, savedPlayer.Base.RoleName);
                    Assert.Equal(4, savedPlayer.CharBag.Chars.Count);
                    Assert.Equal("AlphaSquad", savedPlayer.CharBag.Teams[0].Name);
                    Assert.Equal("BetaSquad", savedPlayer.CharBag.Teams[1].Name);
                    Assert.Equal(3, savedPlayer.CharBag.FindByObjId(char0ObjId)!.SkillLevels[targetSkillId]);
                    Assert.True(savedPlayer.Wallet["item_gold"] > 500_000L, "Expected Web GM +250k gold delta to persist.");

                    var savedWpn = savedPlayer.ItemBag.FindWeapon(equippedWeaponInstId);
                    Assert.NotNull(savedWpn);
                    Assert.Equal(expectedBreak1Lv, savedWpn.WeaponLv);
                    Assert.Equal(1u, savedWpn.BreakthroughLv);
                    Assert.Equal(1u, savedWpn.RefineLv);
                    Assert.Null(savedPlayer.ItemBag.FindWeapon(dupWeaponInstId));

                    Assert.Equal(1, savedPlayer.Shop.PurchasedCounts[shopGoods.GoodsId]);
                    Assert.True(savedPlayer.Dungeon.Records[dungeon.DungeonId].IsPass);
                    Assert.True(savedPlayer.Dungeon.Records[dungeon.DungeonId].OnceRewardGot);
                    Assert.True(savedPlayer.Dungeon.Records[dungeon.DungeonId].ClearCount >= 1);
                    Assert.Equal(expectedAdvLevel, savedPlayer.Adventure.Level);
                    Assert.Equal(expectedAdvExp, savedPlayer.Adventure.Exp);

                    Assert.Equal(mission.MissionId, savedPlayer.Mission.TrackMissionId);
                    Assert.Equal(2, savedPlayer.Mission.Missions[mission.MissionId].State);
                    Assert.Equal(new[] { 1, 3 }, savedPlayer.Mission.FinishedDialogs[testDialogId].OptionIds);
                    Assert.Equal(testGameVarValue, savedPlayer.GameVars.ClientVars[testGameVarKey]);
                    Assert.Contains((int)testBitsetVal, savedPlayer.Bitset[testBitsetType]);

                    Assert.Contains(sttNode.TechId, savedPlayer.Factory.UnlockedTechNodes);
                    var savedDomain2 = savedPlayer.Factory.Chapters["domain_2"];
                    Assert.Contains(savedDomain2.Nodes, n => n.NodeId == hubNodeId && n.TemplateId == "sp_hub_1");
                    var savedPinChapter = savedPlayer.Factory.Chapters[pinChapterId];
                    Assert.Equal("sp_hub_1", savedPinChapter.PinBoard[testPinPos].StrId);
                    Assert.Equal(testPinNumId, savedPinChapter.PinBoard[testPinPos].NumId);
                }
                finally
                {
                    StopProcess(proc2);
                }
            }
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    // -------------------------------------------------------------------------
    // 1.7.2 Asset Selectors
    // -------------------------------------------------------------------------

    private static List<string> SelectFourPlayableCharacters(AssetManager assets)
    {
        var result = new List<string>(4);
        foreach (var starter in DefaultPlayerFactory.DefaultStarterTeam)
        {
            if (IsPlayableWithCompatibleWeapon(assets, starter) && !result.Contains(starter, StringComparer.Ordinal))
                result.Add(starter);
        }

        foreach (var charId in assets.CharSkillMap.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (result.Count >= 4)
                break;
            if (IsPlayableWithCompatibleWeapon(assets, charId) && !result.Contains(charId, StringComparer.Ordinal))
                result.Add(charId);
        }

        Assert.Equal(4, result.Count);
        return result;
    }

    private static bool IsPlayableWithCompatibleWeapon(AssetManager assets, string charId)
    {
        if (!assets.CharStrToNum.ContainsKey(charId) ||
            !assets.CharSkillMap.TryGetValue(charId, out var skills) ||
            skills.AllSkills.Count == 0 ||
            !assets.Characters.TryGetValue(charId, out var ch))
        {
            return false;
        }

        return assets.Weapons.Values.Any(w =>
            w.WeaponType == ch.WeaponType &&
            w.MaxLv >= 40 &&
            !string.IsNullOrEmpty(w.BreakthroughTemplateId) &&
            assets.Extracted.WeaponBreakThroughs.ContainsKey(w.BreakthroughTemplateId) &&
            assets.ItemStrToNum.TryGetValue(w.WeaponId, out var num) &&
            num != 0);
    }

    private static WeaponBasicData SelectCompatibleWeaponForChar(AssetManager assets, string charId)
    {
        var charData = assets.Characters[charId];
        return assets.Weapons.Values
            .OrderBy(w => w.WeaponId, StringComparer.Ordinal)
            .First(w =>
                w.WeaponType == charData.WeaponType &&
                w.MaxLv >= 40 &&
                !string.IsNullOrEmpty(w.BreakthroughTemplateId) &&
                assets.Extracted.WeaponBreakThroughs.ContainsKey(w.BreakthroughTemplateId) &&
                assets.ItemStrToNum.TryGetValue(w.WeaponId, out var num) &&
                num != 0);
    }

    private static (uint Break1Lv, ulong ExpCardsNeeded, List<ItemCountEntry> BreakItems) ComputeWeaponBreak1Plan(
        AssetManager assets,
        WeaponBasicData wpnData)
    {
        uint break1Lv = 20;
        var breakItems = new List<ItemCountEntry>();

        if (!string.IsNullOrEmpty(wpnData.BreakthroughTemplateId) &&
            assets.Extracted.WeaponBreakThroughs.TryGetValue(wpnData.BreakthroughTemplateId, out var btTmpl) &&
            btTmpl.List is not null)
        {
            var step1 = btTmpl.List.FirstOrDefault(s => s.BreakthroughShowLv == 1);
            if (step1 is not null)
            {
                if (step1.BreakthroughLv > 0)
                    break1Lv = step1.BreakthroughLv;
                if (step1.BreakItemList is not null)
                    breakItems.AddRange(step1.BreakItemList);
            }
        }

        Dictionary<uint, WeaponUpgradeLevelEntry>? curveLookup = null;
        if (!string.IsNullOrEmpty(wpnData.LevelTemplateId) &&
            assets.Extracted.WeaponUpgradeCurves.TryGetValue(wpnData.LevelTemplateId, out var curve) &&
            curve.List is { Count: > 0 })
        {
            curveLookup = new Dictionary<uint, WeaponUpgradeLevelEntry>(curve.List.Count);
            foreach (var entry in curve.List)
                curveLookup[entry.WeaponLv] = entry;
        }

        ulong totalExpNeeded = 0;
        for (uint lv = 1; lv < break1Lv; lv++)
        {
            if (curveLookup is not null && curveLookup.TryGetValue(lv, out var entry) && entry.LvUpExp > 0)
                totalExpNeeded += entry.LvUpExp;
            else
                totalExpNeeded += 100UL * lv;
        }

        var expPerHighCard = assets.Extracted.WeaponExpItemsById.TryGetValue("item_weapon_expcard_high", out var cardEntry) &&
                             cardEntry.ItemExp > 0
            ? cardEntry.ItemExp
            : 10_000UL;

        var cardsNeeded = Math.Max(1UL, (totalExpNeeded + expPerHighCard - 1UL) / expPerHighCard + 2UL);
        return (break1Lv, cardsNeeded, breakItems);
    }

    private static ShopGoodsEntry SelectAffordableShopGoods(AssetManager assets)
    {
        var coreCurrencies = DefaultPlayerFactory.DefaultCoreCurrencies
            .Select(c => c.Id)
            .ToHashSet(StringComparer.Ordinal);

        return assets.Extracted.ShopGoods.Values
            .OrderBy(g => g.GoodsId, StringComparer.Ordinal)
            .First(g =>
                !string.IsNullOrWhiteSpace(g.ShopId) &&
                !string.IsNullOrWhiteSpace(g.MoneyId) &&
                !string.IsNullOrWhiteSpace(g.RewardId) &&
                g.Price > 0 &&
                g.Price <= 10_000 &&
                (g.LimitCount == 0 || g.LimitCount >= 1) &&
                coreCurrencies.Contains(g.MoneyId));
    }

    private static DungeonTableEntry SelectCompletableDungeon(AssetManager assets)
    {
        return assets.Extracted.Dungeons.Values
                   .OrderBy(d => d.DungeonId, StringComparer.Ordinal)
                   .FirstOrDefault(d =>
                       d.CostStamina > 0 &&
                       d.CostStamina <= 60 &&
                       !string.IsNullOrWhiteSpace(d.RewardId) &&
                       assets.Extracted.Rewards.ContainsKey(d.RewardId))
               ?? assets.Extracted.Dungeons.Values
                   .OrderBy(d => d.DungeonId, StringComparer.Ordinal)
                   .First(d => d.CostStamina <= 100);
    }

    private static MissionTableEntry SelectAcceptableMission(AssetManager assets)
    {
        return assets.Extracted.Missions.Values
                   .OrderBy(m => m.MissionId, StringComparer.Ordinal)
                   .FirstOrDefault(m =>
                       !assets.SyncAllMissionMessage.Missions.ContainsKey(m.MissionId) &&
                       (m.MainPathQuests is { Count: > 0 } || m.QuestIds is { Count: > 0 }))
               ?? assets.Extracted.Missions.Values.First();
    }

    // -------------------------------------------------------------------------
    // OS Child Process & Port Helpers
    // -------------------------------------------------------------------------

    private static string ResolveServerDllPath()
    {
        var efRoot = TestPaths.FindEfServerRoot();
#if DEBUG
        var preferredConfig = "Debug";
        var fallbackConfig = "Release";
#else
        var preferredConfig = "Release";
        var fallbackConfig = "Debug";
#endif
        var candidates = new[]
        {
            Path.Combine(efRoot, "src", "Endfield.Server", "bin", preferredConfig, "net9.0", "Endfield.Server.dll"),
            Path.Combine(efRoot, "src", "Endfield.Server", "bin", fallbackConfig, "net9.0", "Endfield.Server.dll"),
            Path.Combine(AppContext.BaseDirectory, "Endfield.Server.dll")
        };

        var found = candidates.FirstOrDefault(File.Exists);
        Assert.True(found is not null, $"Endfield.Server.dll not found in expected build outputs: {string.Join(", ", candidates)}");
        return found!;
    }

    private static (int ConfPort, int GamePort, int AdminPort) ReserveThreeDistinctPorts()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        while (gamePort == confPort)
            gamePort = TestPaths.ReserveFreePort();

        var adminPort = TestPaths.ReserveFreePort();
        while (adminPort == confPort || adminPort == gamePort)
            adminPort = TestPaths.ReserveFreePort();

        return (confPort, gamePort, adminPort);
    }

    private static Process StartServerProcess(
        string serverDll,
        int confPort,
        int gamePort,
        int adminPort,
        string storeDir,
        ConcurrentQueue<string> logLines)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{serverDll}\" --conf-addr 127.0.0.1:{confPort} --game-addr 127.0.0.1:{gamePort} --admin-addr 127.0.0.1:{adminPort} --assets-dir \"{TestPaths.AssetsDir}\" --store-dir \"{storeDir}\" --no-hot-reload",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Endfield.Server process.");
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                logLines.Enqueue($"[OUT] {e.Data}");
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                logLines.Enqueue($"[ERR] {e.Data}");
        };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return proc;
    }

    private static void StopProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private static async Task WaitForPortAsync(
        string host,
        int port,
        Process proc,
        ConcurrentQueue<string> logLines,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
            {
                var recentLogs = string.Join(Environment.NewLine, logLines.TakeLast(25));
                throw new InvalidOperationException(
                    $"Server process exited early with code {proc.ExitCode}.{Environment.NewLine}{recentLogs}");
            }

            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(host, port);
                return;
            }
            catch
            {
                await Task.Delay(100);
            }
        }

        var tail = string.Join(Environment.NewLine, logLines.TakeLast(25));
        throw new TimeoutException($"Timed out waiting for {host}:{port}.{Environment.NewLine}{tail}");
    }
}
