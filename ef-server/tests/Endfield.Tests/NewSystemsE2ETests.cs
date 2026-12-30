using System.Net;
using System.Text;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class NewSystemsE2ETests
{
    private static ulong _pingCounter = 250_000;

    [Fact]
    public async Task EquipAndGem_FullLifecycle_And_RestartPersistence()
    {
        var storeDir = TestPaths.CreateTempDir("new_sys_equip_gem");
        const string uid = "eqgem01";

        try
        {
            ulong charObjId;
            ulong weaponInstId;
            int weaponTmplId;
            ulong eq1;
            ulong eq2;
            ulong eq3;
            int formulaNumId1;
            int formulaNumId2;
            ulong preset1Id;
            ulong preset2Id;
            ulong gem1;
            ulong gem2;
            ulong gem3;
            int enhancedTermId;
            int enhancedTermCost;

            // --- Phase 1: Full Equip, Preset, Lock/Recycle, Gem & WishList lifecycle ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var assets = app.Services.GetRequiredService<AssetManager>();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                var (produceFormulaId, outcomeEquipId) = ResolveValidEquipFormula(assets);
                (formulaNumId1, formulaNumId2) = ResolveTwoEquipFormulaNumIds(assets);

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                Assert.Single(initialSync.OfType<SC_SYNC_EQUIP_FORMULA_DATA>());
                Assert.Single(initialSync.OfType<SC_SYNC_ALL_EQUIP_CHANGE_PRESET_GROUP>());
                Assert.Single(initialSync.OfType<SC_SYNC_WEAPON_GEM_WISH_LIST>());

                var bagSync = initialSync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                Assert.True(bagSync.Depot.TryGetValue(1, out var weaponDepot), "Expected Depot[1] (weapons) on login.");
                Assert.NotEmpty(weaponDepot.InstList);

                var charBag = initialSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                Assert.NotEmpty(charBag.CharInfo);
                var targetChar = charBag.CharInfo[0];
                charObjId = targetChar.Objid;
                weaponInstId = targetChar.WeaponId;
                var starterWeaponGrid = weaponDepot.InstList.Single(g => g.Inst.InstId == weaponInstId);
                weaponTmplId = starterWeaponGrid.Inst.Weapon.TemplateId;
                Assert.True(weaponTmplId > 0);

                // Grant enhance materials via admin GM endpoint (real consumption path).
                await ExecAdminGmAsync(adminHttp, uid, "give item_equip_enhance_wuling 20");
                await ExecAdminGmAsync(adminHttp, uid, "give item_wpngem_enhance_dust 1000");
                await DrainWithPingBarrierAsync(client);

                // Produce 2 equips from a real EquipFormulaTable key.
                await client.SendAsync(new CS_EQUIP_PRODUCE { FormulaId = produceFormulaId, Count = 2 });
                var produceResp = await client.ExpectAsync<SC_EQUIP_PRODUCE>();
                Assert.Equal(produceFormulaId, produceResp.FormulaId);
                Assert.Equal(2, produceResp.NewEquipInstid.Count);
                eq1 = produceResp.NewEquipInstid[0];
                eq2 = produceResp.NewEquipInstid[1];
                Assert.NotEqual(eq1, eq2);

                // Equip eq1 on slot 0 and modify medicine ID.
                await client.SendAsync(new CS_EQUIP_PUTON { Charid = charObjId, Slotid = 0, Equipid = eq1 });
                var putOnResp = await client.ExpectAsync<SC_EQUIP_PUTON>();
                Assert.Equal(charObjId, putOnResp.Charid);
                Assert.Equal(0, putOnResp.Slotid);
                Assert.Equal(eq1, putOnResp.Equipid);

                await client.SendAsync(new CS_EQUIP_MEDICINE_MODIFY { CharId = charObjId, EquipMedicineId = 1001 });
                var medResp = await client.ExpectAsync<SC_EQUIP_MEDICINE_MODIFY>();
                Assert.Equal(charObjId, medResp.CharId);
                Assert.Equal(1001, medResp.EquipMedicineId);

                // Enhance attr_index 1 on eq1 consuming eq2.
                await client.SendAsync(new CS_EQUIP_ENHANCE
                {
                    EquipInstId = eq1,
                    AttrIndex = 1,
                    IngredientInstId = eq2
                });
                var enhanceMsgs = await CollectUntilAsync<SC_EQUIP_ENHANCE>(client);
                var enhanceResp = enhanceMsgs.OfType<SC_EQUIP_ENHANCE>().Single();
                Assert.Equal(eq1, enhanceResp.EquipInstId);
                Assert.NotNull(enhanceResp.EquipData);
                Assert.Equal(1, enhanceResp.EquipData.Enhance[1]);
                var enhanceMod = enhanceMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>().Last();
                Assert.Contains(eq2, enhanceMod.Depot[3].DelInstList);

                // Formula chain ID: Single then Batch then a second manual Single.
                await client.SendAsync(new CS_EQUIP_SET_FORMULA_CHAIN_ID
                {
                    Mode = EQUIP_FORMULA_CHAIN_MODE.Single,
                    FormulaId = formulaNumId1,
                    ChainId = 2
                });
                var singleChainResp = await client.ExpectAsync<SC_EQUIP_SET_FORMULA_CHAIN_ID>();
                Assert.Equal(EQUIP_FORMULA_CHAIN_MODE.Single, singleChainResp.Mode);
                Assert.Equal(2, singleChainResp.ChangedFormulas[formulaNumId1].ChainId);
                Assert.True(singleChainResp.ChangedFormulas[formulaNumId1].IsManual);

                await client.SendAsync(new CS_EQUIP_SET_FORMULA_CHAIN_ID
                {
                    Mode = EQUIP_FORMULA_CHAIN_MODE.Batch,
                    ChainId = 3
                });
                var batchChainResp = await client.ExpectAsync<SC_EQUIP_SET_FORMULA_CHAIN_ID>();
                Assert.Equal(EQUIP_FORMULA_CHAIN_MODE.Batch, batchChainResp.Mode);
                Assert.Equal(3, batchChainResp.BatchChainId);
                Assert.Equal(3, batchChainResp.ChangedFormulas[formulaNumId1].ChainId);
                Assert.False(batchChainResp.ChangedFormulas[formulaNumId1].IsManual);

                await client.SendAsync(new CS_EQUIP_SET_FORMULA_CHAIN_ID
                {
                    Mode = EQUIP_FORMULA_CHAIN_MODE.Single,
                    FormulaId = formulaNumId2,
                    ChainId = 4
                });
                var singleChainResp2 = await client.ExpectAsync<SC_EQUIP_SET_FORMULA_CHAIN_ID>();
                Assert.Equal(4, singleChainResp2.ChangedFormulas[formulaNumId2].ChainId);
                Assert.True(singleChainResp2.ChangedFormulas[formulaNumId2].IsManual);

                // Equip presets CRUD + pin + apply + delete notify.
                await client.SendAsync(new CS_EQUIP_CREATE_PRESET_GROUP { CharId = charObjId, Name = "Alpha" });
                var createMsgs1 = await CollectUntilAsync<SC_EQUIP_UPDATE_PRESET_GROUP>(client);
                var createResp1 = createMsgs1.OfType<SC_EQUIP_CREATE_PRESET_GROUP>().Single();
                preset1Id = createResp1.PresetId;
                Assert.True(preset1Id > 0);
                Assert.Equal("Alpha", createResp1.Name);

                await client.SendAsync(new CS_EQUIP_RENAME_PRESET_GROUP { PresetId = preset1Id, Name = "AlphaRenamed" });
                var renameResp = await client.ExpectAsync<SC_EQUIP_UPDATE_PRESET_GROUP>();
                Assert.Contains(renameResp.GroupList, g => g.PresetId == preset1Id && g.Name == "AlphaRenamed");

                await client.SendAsync(new CS_EQUIP_CREATE_PRESET_GROUP { CharId = charObjId, Name = "Beta" });
                var createMsgs2 = await CollectUntilAsync<SC_EQUIP_UPDATE_PRESET_GROUP>(client);
                preset2Id = createMsgs2.OfType<SC_EQUIP_CREATE_PRESET_GROUP>().Single().PresetId;
                Assert.NotEqual(preset1Id, preset2Id);

                await client.SendAsync(new CS_EQUIP_PRESET_GROUP_PIN_TO_TOP { PresetId = preset2Id });
                var pinResp = await client.ExpectAsync<SC_EQUIP_PRESET_GROUP_PIN_TO_TOP>();
                Assert.Equal(preset2Id, pinResp.PresetId);

                await client.SendAsync(new CS_EQUIP_APPLY_PRESET_GROUP
                {
                    CharId = charObjId,
                    PresetId = preset1Id,
                    UseSubstituteTemplate = false
                });
                var applyResp = await client.ExpectAsync<SC_EQUIP_APPLY_PRESET_GROUP>();
                Assert.Equal(charObjId, applyResp.CharId);
                Assert.Equal(preset1Id, applyResp.PresetId);

                await client.SendAsync(new CS_EQUIP_READ_PRESET_DELETE_NOTIFY());
                var notifyResp = await client.ExpectAsync<SC_EQUIP_UPDATE_PRESET_DELETE_NOTIFY>();
                Assert.Equal(0, notifyResp.DeleteEquipNotifyTag);

                await client.SendAsync(new CS_EQUIP_DELETE_PRESET_GROUP { PresetId = preset2Id });
                var delPresetResp = await client.ExpectAsync<SC_EQUIP_DELETE_PRESET_GROUP>();
                Assert.Equal(preset2Id, delPresetResp.PresetId);

                // Produce spare equip eq3, lock -> blocked from recycle -> unlock -> recycle.
                await client.SendAsync(new CS_EQUIP_PRODUCE { FormulaId = produceFormulaId, Count = 1 });
                var produceResp3 = await client.ExpectAsync<SC_EQUIP_PRODUCE>();
                eq3 = produceResp3.EquipInstid;
                Assert.True(eq3 > 0);

                await client.SendAsync(new CS_ITEM_BAG_SET_ITEM_LOCK
                {
                    ScopeName = 1,
                    LockInfoList =
                    {
                        new ITEM_INST_LOCK_INFO
                        {
                            ItemId = outcomeEquipId,
                            InstId = eq3,
                            IsLock = true,
                            ItemFlag = ITEM_FLAG.ItemLock
                        }
                    }
                });
                var lockResp = await client.ExpectAsync<SC_ITEM_BAG_SET_ITEM_LOCK>();
                Assert.True(lockResp.LockInfoList.Single(i => i.InstId == eq3).IsLock);

                await client.SendAsync(new CS_EQUIP_RECYCLE { ScopeName = 1, EquipInstidList = { eq3 } });
                var blockedRecycleResp = await client.ExpectAsync<SC_EQUIP_RECYCLE>();
                Assert.Empty(blockedRecycleResp.EquipInstidList);

                await client.SendAsync(new CS_ITEM_BAG_SET_ITEM_LOCK
                {
                    ScopeName = 1,
                    LockInfoList =
                    {
                        new ITEM_INST_LOCK_INFO
                        {
                            ItemId = outcomeEquipId,
                            InstId = eq3,
                            IsLock = false,
                            ItemFlag = ITEM_FLAG.ItemNormal
                        }
                    }
                });
                var unlockResp = await client.ExpectAsync<SC_ITEM_BAG_SET_ITEM_LOCK>();
                Assert.False(unlockResp.LockInfoList.Single(i => i.InstId == eq3).IsLock);

                await client.SendAsync(new CS_EQUIP_RECYCLE { ScopeName = 1, EquipInstidList = { eq3 } });
                var recycleResp = await client.ExpectAsync<SC_EQUIP_RECYCLE>();
                Assert.Contains(eq3, recycleResp.EquipInstidList);
                Assert.Contains("item_gold", recycleResp.ItemId);

                // Gem recast (3 gems): attach -> detach -> re-attach gem1, enhance gem1 consuming gem2, dismantle gem3.
                await client.SendAsync(new CS_GEM_RECAST { FormulaId = "gem_recast_tundra", Count = 3 });
                var recastMsgs = await CollectUntilAsync<SC_GEM_RECAST>(client);
                var recastResp = recastMsgs.OfType<SC_GEM_RECAST>().Single();
                Assert.Equal(3, recastResp.GemInstIds.Count);
                gem1 = recastResp.GemInstIds[0];
                gem2 = recastResp.GemInstIds[1];
                gem3 = recastResp.GemInstIds[2];

                var gem1Grid = recastMsgs
                    .OfType<SC_ITEM_BAG_SCOPE_MODIFY>()
                    .SelectMany(m => m.Depot.TryGetValue(2, out var gd) ? gd.InstList : Enumerable.Empty<SCD_ITEM_GRID>())
                    .Single(g => g.Inst.InstId == gem1);

                var fallbackTermId = assets.StrIdNumCategories.TryGetValue("weapon_gem_term_id", out var termDict) && termDict.Count > 0
                    ? termDict.Values.First(v => v != 0)
                    : 1;
                var initialCost = gem1Grid.Inst.Gem.Terms.Count > 0 ? gem1Grid.Inst.Gem.Terms[0].Cost : 0;
                enhancedTermId = gem1Grid.Inst.Gem.Terms.Count > 0 ? gem1Grid.Inst.Gem.Terms[0].TermNumId : fallbackTermId;

                await client.SendAsync(new CS_WEAPON_ATTACH_GEM { Weaponid = weaponInstId, Gemid = gem1 });
                var attachResp = await client.ExpectAsync<SC_WEAPON_ATTACH_GEM>();
                Assert.Equal(weaponInstId, attachResp.Weaponid);
                Assert.Equal(gem1, attachResp.Gemid);

                await client.SendAsync(new CS_WEAPON_DETACH_GEM { Weaponid = weaponInstId });
                var detachResp = await client.ExpectAsync<SC_WEAPON_DETACH_GEM>();
                Assert.Equal(weaponInstId, detachResp.Weaponid);
                Assert.Equal(gem1, detachResp.DetachGemid);

                await client.SendAsync(new CS_WEAPON_ATTACH_GEM { Weaponid = weaponInstId, Gemid = gem1 });
                var reattachResp = await client.ExpectAsync<SC_WEAPON_ATTACH_GEM>();
                Assert.Equal(gem1, reattachResp.Gemid);

                await client.SendAsync(new CS_GEM_ENHANCE
                {
                    EnhanceGemInstId = gem1,
                    TermId = enhancedTermId,
                    CostGemInstId = gem2,
                    UseEnhancementItem = true
                });
                var gemEnhResp = await client.ExpectAsync<SC_GEM_ENHANCE>();
                Assert.True(gemEnhResp.IsSuccess);
                Assert.Equal(gem1, gemEnhResp.GemInstId);
                enhancedTermCost = gemEnhResp.Terms.Single(t => t.TermNumId == enhancedTermId).Cost;
                Assert.Equal(initialCost + 1, enhancedTermCost);

                await client.SendAsync(new CS_GEM_DISMANTLE { GemInstIds = { gem3 } });
                var dismantleResp = await client.ExpectAsync<SC_GEM_DISMANTLE>();
                Assert.NotEmpty(dismantleResp.RefundItems);
                Assert.NotEmpty(dismantleResp.RefundMoney);

                await client.SendAsync(new CS_WEAPON_SET_GEM_WISH_LIST { WeaponItemIds = { weaponTmplId } });
                var wishResp = await client.ExpectAsync<SC_SYNC_WEAPON_GEM_WISH_LIST>();
                Assert.Contains(weaponTmplId, wishResp.WeaponItemIds);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 301 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
                await app.StopAsync();
            }

            // --- Phase 2: Full server restart against same temp store ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reBag = resync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                Assert.True(reBag.Depot.TryGetValue(1, out var reWeapons));
                var reWeapon = reWeapons.InstList.Single(g => g.Inst.InstId == weaponInstId);
                Assert.Equal(gem1, reWeapon.Inst.Weapon.AttachGemId);

                Assert.True(reBag.Depot.TryGetValue(2, out var reGems), "Expected Depot[2] (gems) persisted after restart.");
                var reGem1 = reGems.InstList.Single(g => g.Inst.InstId == gem1);
                Assert.Equal(weaponInstId, reGem1.Inst.Gem.WeaponId);
                Assert.Equal(enhancedTermCost, reGem1.Inst.Gem.Terms.Single(t => t.TermNumId == enhancedTermId).Cost);
                Assert.DoesNotContain(reGems.InstList, g => g.Inst.InstId == gem2);
                Assert.DoesNotContain(reGems.InstList, g => g.Inst.InstId == gem3);

                Assert.True(reBag.Depot.TryGetValue(3, out var reEquips), "Expected Depot[3] (equips) persisted after restart.");
                var reEq1 = reEquips.InstList.Single(g => g.Inst.InstId == eq1);
                Assert.Equal(charObjId, reEq1.Inst.Equip.EquipCharId);
                Assert.Equal(1, reEq1.Inst.Equip.Enhance[1]);
                Assert.DoesNotContain(reEquips.InstList, g => g.Inst.InstId == eq2);
                Assert.DoesNotContain(reEquips.InstList, g => g.Inst.InstId == eq3);

                var reFormulas = resync.OfType<SC_SYNC_EQUIP_FORMULA_DATA>().Single();
                Assert.Equal(3, reFormulas.BatchChainId);
                Assert.Equal(3, reFormulas.EquipFormulaSelectData[formulaNumId1].ChainId);
                Assert.False(reFormulas.EquipFormulaSelectData[formulaNumId1].IsManual);
                Assert.Equal(4, reFormulas.EquipFormulaSelectData[formulaNumId2].ChainId);
                Assert.True(reFormulas.EquipFormulaSelectData[formulaNumId2].IsManual);

                var rePresets = resync.OfType<SC_SYNC_ALL_EQUIP_CHANGE_PRESET_GROUP>().Single();
                Assert.Contains(rePresets.GroupList, p => p.PresetId == preset1Id && p.Name == "AlphaRenamed");
                Assert.DoesNotContain(rePresets.GroupList, p => p.PresetId == preset2Id);

                var reWish = resync.OfType<SC_SYNC_WEAPON_GEM_WISH_LIST>().Single();
                Assert.Contains(weaponTmplId, reWish.WeaponItemIds);

                var reCharBag = resync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                var reChar = reCharBag.CharInfo.Single(c => c.Objid == charObjId);
                Assert.Equal(eq1, reChar.EquipCol[0]);
                Assert.Equal(1001, reChar.EquipMedicineId);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task Spaceship_FullLifecycle_And_RestartPersistence()
    {
        var storeDir = TestPaths.CreateTempDir("new_sys_spaceship");
        const string uid = "ship01";
        const string musicId = "item_music_e2e_test";
        const int showcaseSlot = 1;
        const int showcaseItem = 42;

        try
        {
            string shipCharId;

            // --- Phase 1: Full Spaceship lifecycle ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var shipSync = initialSync.OfType<SC_SPACESHIP_SYNC>().Single();
                Assert.Contains(shipSync.Rooms, r => r.Id == "control_center");
                Assert.NotEmpty(shipSync.Chars);
                Assert.All(shipSync.Chars, c => Assert.True(c.PhysicalStrength > 0f));
                shipCharId = shipSync.Chars[0].CharId;

                // Grant gift and room construction materials for real consumption path.
                await ExecAdminGmAsync(adminHttp, uid, "give item_gift_tundra_1 5");
                await ExecAdminGmAsync(adminHttp, uid, "give item_spaceship_cmpt_1 20");
                await ExecAdminGmAsync(adminHttp, uid, "give item_spaceship_key_1 5");
                await ExecAdminGmAsync(adminHttp, uid, "give item_gold 20000");
                await DrainWithPingBarrierAsync(client);

                // Build & level up room_a_2 (flex manufacturing station 999998 -> type 1).
                await client.SendAsync(new CS_SPACESHIP_BUILD_ROOM { RoomId = "room_a_2", RoomType = 999998 });
                var buildMsgs = await CollectUntilAsync<SC_SPACESHIP_SYNC_ROOM_LEVEL_UP>(client);
                var builtInfo = buildMsgs.OfType<SC_SPACESHIP_SYNC_ROOM_LEVEL_UP>().Single().RoomLevelUpInfos.Single();
                Assert.Equal("room_a_2", builtInfo.Id);
                Assert.Equal(1, builtInfo.Type);
                Assert.Equal(1, builtInfo.Level);

                await client.SendAsync(new CS_SPACESHIP_LEVEL_UP_ROOM { RoomId = "room_a_2" });
                var lvUpMsgs = await CollectUntilAsync<SC_SPACESHIP_SYNC_ROOM_LEVEL_UP>(client);
                var lvUpInfo = lvUpMsgs.OfType<SC_SPACESHIP_SYNC_ROOM_LEVEL_UP>().Single().RoomLevelUpInfos.Single();
                Assert.Equal("room_a_2", lvUpInfo.Id);
                Assert.Equal(2, lvUpInfo.Level);

                // Station, schedule, work state, present/recv gift.
                await client.SendAsync(new CS_SPACESHIP_STATION_CHAR
                {
                    RoomId = "room_a_2",
                    StationedCharList = { shipCharId }
                });
                var stationMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_CHAR>(client);
                var stationRoom = stationMsgs.OfType<SC_SPACESHIP_SYNC_ROOM_STATION>().Single()
                    .Rooms.Single(r => r.Id == "room_a_2");
                Assert.Contains(shipCharId, stationRoom.StationedCharList);

                await client.SendAsync(new CS_SPACESHIP_EDIT_SCHEDULE
                {
                    RoomId = "room_a_2",
                    IsAutoSchedule = true,
                    AppliesTeamType = 1,
                    StartTsOffset = 3600,
                    EndTsOffset = 14400
                });
                var schedMsgs = await CollectUntilAsync<SC_SPACESHIP_SYNC_ROOM_STATION>(client);
                var schedResp = schedMsgs.OfType<SC_SPACESHIP_EDIT_SCHEDULE>().Single();
                Assert.Equal("room_a_2", schedResp.RoomId);
                Assert.True(schedResp.IsAutoSchedule);
                Assert.Equal(3600, schedResp.StartTsOffset);

                await client.SendAsync(new CS_SPACESHIP_STATION_CHAR_CHANGE_WORK_STATE
                {
                    CharId = shipCharId,
                    GoToWork = false
                });
                var workMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_CHAR>(client);
                var workChar = workMsgs.OfType<SC_SPACESHIP_MODIFY_CHAR>().Single().Chars.Single(c => c.CharId == shipCharId);
                Assert.False(workChar.IsWorking);

                await client.SendAsync(new CS_SPACESHIP_PRESENT_GIFT_TO_CHAR
                {
                    CharId = shipCharId,
                    Gifts = { new ITEM_BUNDLE { Id = "item_gift_tundra_1", Count = 1 } }
                });
                var giftMsgs = await CollectUntilAsync<SC_SPACESHIP_CHAR_FAVORABILITY_CHANGE>(client);
                var giftResp = giftMsgs.OfType<SC_SPACESHIP_PRESENT_GIFT_TO_CHAR>().Single();
                Assert.Equal(shipCharId, giftResp.CharId);
                Assert.True(giftResp.RecvGiftCnt >= 1);
                Assert.True(giftResp.DailyAddFavorability > 0);

                await client.SendAsync(new CS_SPACESHIP_RECV_GIFT_FROM_CHAR { CharId = shipCharId });
                var recvGiftMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_CHAR>(client);
                Assert.Equal(shipCharId, recvGiftMsgs.OfType<SC_SPACESHIP_RECV_GIFT_FROM_CHAR>().Single().CharId);
                Assert.True(recvGiftMsgs.OfType<SC_SPACESHIP_MODIFY_CHAR>().Single().Chars.Single(c => c.CharId == shipCharId).IsPresented);

                // Manufacturing Station: start + collect.
                await client.SendAsync(new CS_SPACESHIP_MANUFACTURING_STATION_START
                {
                    RoomId = "room_a_1",
                    FormulaId = "mfg_exp_1_1",
                    Count = 2
                });
                var mfgStartMsgs = await CollectUntilAsync<SC_SPACESHIP_MANUFACTURING_STATION_SYNC>(client);
                var mfgStartResp = mfgStartMsgs.OfType<SC_SPACESHIP_MANUFACTURING_STATION_START>().Single();
                Assert.Equal("room_a_1", mfgStartResp.RoomId);
                Assert.Equal("mfg_exp_1_1", mfgStartResp.RemainProduceOrder.FormulaId);
                Assert.Equal(2, mfgStartResp.RemainProduceOrder.RemainProduceCount);

                await client.SendAsync(new CS_SPACESHIP_MANUFACTURING_STATION_COLLECT { RoomId = "room_a_1" });
                var mfgCollectMsgs = await CollectUntilAsync<SC_SPACESHIP_MANUFACTURING_STATION_SYNC>(client);
                Assert.Equal("room_a_1", mfgCollectMsgs.OfType<SC_SPACESHIP_MANUFACTURING_STATION_COLLECT>().Single().RoomId);
                Assert.Empty(mfgCollectMsgs.OfType<SC_SPACESHIP_MANUFACTURING_STATION_SYNC>().Single().ProductMap);

                // Grow Cabin: breed -> sow -> harvest.
                await client.SendAsync(new CS_SPACESHIP_GROW_CABIN_BREED
                {
                    RoomId = "room_b_1",
                    RecipeId = "growcabin_plant_crylplant_1_1",
                    Multi = 1
                });
                var breedResp = await client.ExpectAsync<SC_SPACESHIP_GROW_CABIN_BREED>();
                Assert.NotEmpty(breedResp.Items);

                await client.SendAsync(new CS_SPACESHIP_GROW_CABIN_SOW
                {
                    RoomId = "room_b_1",
                    Boxes =
                    {
                        new CSD_SPACESHIP_GROW_CABIN_SOW
                        {
                            BoxId = 1,
                            RecipeId = "growcabin_plant_crylplant_1_1"
                        }
                    }
                });
                var sowMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_GROW_CABIN>(client);
                var sowBox = sowMsgs.OfType<SC_SPACESHIP_MODIFY_GROW_CABIN>().Single().Boxes.Single(b => b.BoxId == 1);
                Assert.True(sowBox.IsReady);
                Assert.Equal("growcabin_plant_crylplant_1_1", sowBox.RecipeId);

                await client.SendAsync(new CS_SPACESHIP_GROW_CABIN_HARVEST
                {
                    RoomId = "room_b_1",
                    BoxIdList = { 1 },
                    All = false
                });
                var harvestMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_GROW_CABIN>(client);
                var harvestResp = harvestMsgs.OfType<SC_SPACESHIP_GROW_CABIN_HARVEST>().Single();
                Assert.Contains(harvestResp.Items, i => i.Id == "item_plant_crylplant_1_1");

                // Guest Room: clues, auto-place, music, open & settle info exchange.
                await client.SendAsync(new CS_SPACESHIP_GUEST_ROOM_RECV_CLUE());
                var clueResp = await client.ExpectAsync<SC_SPACESHIP_GUEST_ROOM_RECV_CLUE>();
                Assert.True(clueResp.Clue.InstId > 0);

                await client.SendAsync(new CS_SPACESHIP_AUTO_PLACE_CLUE());
                var placeResp = await client.ExpectAsync<SC_SPACESHIP_GUEST_ROOM_PLACE_CLUE>();
                Assert.Contains(clueResp.Clue.InstId, placeResp.PlacedClueStatus.Values);

                await client.SendAsync(new CS_SPACESHIP_GUEST_ROOM_SET_PLAYING_MUSIC { MusicItemId = musicId });
                var musicResp = await client.ExpectAsync<SC_SPACESHIP_GUEST_ROOM_MUSIC_PLAYER_MODIFY>();
                Assert.Equal(musicId, musicResp.MusicPlayer.CurMusicItem);

                await client.SendAsync(new CS_SPACESHIP_GUEST_ROOM_OPEN_INFO_EXCHANGE());
                var openExResp = await client.ExpectAsync<SC_SPACESHIP_GUEST_ROOM_OPEN_INFO_EXCHANGE>();
                Assert.True(openExResp.InfoExchangeInstId > 0);
                Assert.True(openExResp.ExpireTs > 0);

                await client.SendAsync(new CS_SPACESHIP_GUEST_ROOM_SETTLE_INFO_EXCHANGE());
                var settleExResp = await client.ExpectAsync<SC_SPACESHIP_GUEST_ROOM_SETTLE_INFO_EXCHANGE>();
                Assert.Equal(openExResp.InfoExchangeInstId, settleExResp.InfoExchangeInstId);
                Assert.NotEmpty(settleExResp.BaseRewardMap);

                // Expeditions: refresh -> start -> collect.
                await client.SendAsync(new CS_SPACESHIP_EXPEDITION_REFRESH { RegionId = "domain_1" });
                var expRefreshMsgs = await CollectUntilAsync<SC_SPACESHIP_EXPEDITION_REGION_UPDATE>(client);
                var domain1Region = expRefreshMsgs.OfType<SC_SPACESHIP_EXPEDITION_REGION_UPDATE>().Single()
                    .Regions.Single(r => r.RegionId == "domain_1");
                Assert.NotEmpty(domain1Region.Expeditions);
                var expInstId = domain1Region.Expeditions[0].InstanceId;

                await client.SendAsync(new CS_SPACESHIP_EXPEDITION_START
                {
                    ExpeditionInstanceId = expInstId,
                    RoomId = "control_center",
                    CharIds = { shipCharId }
                });
                var expStartMsgs = await CollectUntilAsync<SC_SPACESHIP_EXPEDITION_EXPEDITION_UPDATE>(client);
                var startedExp = expStartMsgs.OfType<SC_SPACESHIP_EXPEDITION_EXPEDITION_UPDATE>().Single()
                    .Expeditions.Single(e => e.InstanceId == expInstId);
                Assert.Equal(ExpeditionStatus.InProgress, startedExp.Status);

                await client.SendAsync(new CS_SPACESHIP_EXPEDITION_COLLECT { ExpeditionInstanceId = expInstId });
                var expCollectMsgs = await CollectUntilAsync<SC_SPACESHIP_EXPEDITION_REGION_UPDATE>(client);
                var collectedExp = expCollectMsgs.OfType<SC_SPACESHIP_EXPEDITION_EXPEDITION_UPDATE>().Single()
                    .Expeditions.Single(e => e.InstanceId == expInstId);
                Assert.Equal(ExpeditionStatus.Completed, collectedExp.Status);

                // Showcase, One-Key Harvest, and Spaceship Chapter selection.
                await client.SendAsync(new CS_SPACESHIP_SHOWCASE_MODIFY
                {
                    ShowcaseId = showcaseSlot,
                    ItemId = showcaseItem
                });
                var showcaseResp = await client.ExpectAsync<SC_SPACESHIP_SHOWCASE_MODIFY>();
                Assert.Equal(showcaseItem, showcaseResp.ShowcaseInfo[showcaseSlot]);

                await client.SendAsync(new CS_SPACESHIP_ONE_KEY_HARVEST());
                var oneKeyResp = await client.ExpectAsync<SC_SPACESHIP_ONE_KEY_HARVEST>();
                Assert.NotEmpty(oneKeyResp.Data);
                Assert.Contains(oneKeyResp.Data, d => d.RoomId == "guest_room_clue_extension");

                await client.SendAsync(new CS_ITEM_BAG_CHG_SPACESHIP_CHAPTER { SpaceshipChapterId = "domain_1" });
                var chapterResp = await client.ExpectAsync<SC_ITEM_BAG_CHG_SPACESHIP_CHAPTER>();
                Assert.Equal("domain_1", chapterResp.SpaceshipChapterId);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 302 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
                await app.StopAsync();
            }

            // --- Phase 2: Restart server and verify persistence ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort2}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reShip = resync.OfType<SC_SPACESHIP_SYNC>().Single();
                var reRoomA2 = reShip.Rooms.Single(r => r.Id == "room_a_2");
                Assert.Equal(1, reRoomA2.Type);
                Assert.Equal(2, reRoomA2.Level);
                Assert.Contains(shipCharId, reRoomA2.StationedCharList);
                Assert.True(reRoomA2.Schedule.AutoSchedule);

                var reGuestRoom = reShip.Rooms.Single(r => r.Id == "guest_room");
                Assert.Equal(musicId, reGuestRoom.GuestRoom.FurnitureData.MusicPlayer.CurMusicItem);
                Assert.Equal(showcaseItem, reShip.ShowcaseInfo[showcaseSlot]);

                var reBag = resync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                if (!string.IsNullOrEmpty(reBag.SpaceshipChapterId))
                    Assert.Equal("domain_1", reBag.SpaceshipChapterId);

                var playerResp = await adminHttp.GetAsync($"/api/admin/players/{uid}");
                Assert.Equal(HttpStatusCode.OK, playerResp.StatusCode);
                using (var doc = JsonDocument.Parse(await playerResp.Content.ReadAsStringAsync()))
                {
                    var shipEl = GetPropertyIgnoreCase(doc.RootElement, "spaceship");
                    var chId = GetPropertyIgnoreCase(shipEl, "spaceshipChapterId").GetString();
                    Assert.Equal("domain_1", chId);
                }

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task WorldPois_MapMarks_KiteStation_DomainDepot_RecycleBin_And_RestartPersistence()
    {
        var storeDir = TestPaths.CreateTempDir("new_sys_world_pois");
        const string uid = "poi01";
        const string ksId = "kitestation_002_1";
        const string depotId = "domain_1_lv005_depot_1";
        const string recycleBinId = "recycle_bin_1_001_1";
        const string trackInstId = "track_e2e_001";

        try
        {
            uint deletedMarkId;
            uint persistedMarkId;
            int sceneNumId;

            // --- Phase 1: Full World POIs lifecycle ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                Assert.Single(initialSync.OfType<SC_SCENE_MAP_MARK_SYNC>());
                var ksSync = initialSync.OfType<SC_KITE_STATION_SYNC_ALL>().Single();
                Assert.True(ksSync.KiteStations.ContainsKey(ksId));
                var ddSync = initialSync.OfType<SC_DOMAIN_DEPOT_SYNC_ALL_INFO>().Single();
                Assert.Contains(ddSync.DomainDepotInfoList, d => d.DomainDepotId == depotId);
                var rbSync = initialSync.OfType<SC_RECYCLE_BIN_SYSTEM_SYNC_ALL>().Single();
                Assert.Contains(rbSync.RecycleBins, b => b.RecycleBinId == recycleBinId);

                var enterScene = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
                sceneNumId = enterScene.SceneNumId;
                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = sceneNumId });
                await DrainWithPingBarrierAsync(client);

                // Map Marks: add -> update -> track point -> static mark update -> delete -> add 2nd mark.
                await client.SendAsync(new CS_SCENE_DYNAMIC_MAP_MARK_ADD
                {
                    SceneNumId = sceneNumId,
                    Position = new VECTOR { X = 10f, Y = 20f, Z = 30f },
                    Note = "TempPin",
                    Typ = 1,
                    TierIndex = 0,
                    TierId = 1
                });
                var addMarkResp = await client.ExpectAsync<SC_SCENE_DYNAMIC_MAP_MARK_MODIFY>();
                deletedMarkId = addMarkResp.ModifiedMarks.Single().Id;
                Assert.True(deletedMarkId > 0);

                await client.SendAsync(new CS_SCENE_DYNAMIC_MAP_MARK_UPDATE
                {
                    SceneNumId = sceneNumId,
                    Id = deletedMarkId,
                    Note = "UpdatedPin",
                    Typ = 2
                });
                var updMarkResp = await client.ExpectAsync<SC_SCENE_DYNAMIC_MAP_MARK_MODIFY>();
                Assert.Equal("UpdatedPin", updMarkResp.ModifiedMarks.Single().Note);
                Assert.Equal(2u, updMarkResp.ModifiedMarks.Single().Typ);

                await client.SendAsync(new CS_SCENE_SET_TRACK_POINT
                {
                    TrackPoint = new SCENE_TRACK_POINT { InstId = trackInstId }
                });
                var trackResp = await client.ExpectAsync<SC_SCENE_SET_TRACK_POINT>();
                Assert.Equal(trackInstId, trackResp.TrackPoint.InstId);

                await client.SendAsync(new CS_SCENE_STATIC_MAP_MARK_UPDATE
                {
                    Ops =
                    {
                        new CSD_SCENE_STATIC_MAP_MARK_UPDATE
                        {
                            Mark = new SCENE_STATIC_MAP_MARK { Index = 999 },
                            IsAdd = true
                        }
                    }
                });
                var staticResp = await client.ExpectAsync<SC_SCENE_STATIC_MAP_MARK_MODIFY>();
                Assert.Contains(staticResp.AddedList, m => m.Index == 999);

                await client.SendAsync(new CS_SCENE_DYNAMIC_MAP_MARK_DELETE
                {
                    SceneNumId = sceneNumId,
                    Id = { deletedMarkId }
                });
                var delMarkResp = await client.ExpectAsync<SC_SCENE_DYNAMIC_MAP_MARK_MODIFY>();
                Assert.Contains(deletedMarkId, delMarkResp.DeletedMarks);

                await client.SendAsync(new CS_SCENE_DYNAMIC_MAP_MARK_ADD
                {
                    SceneNumId = sceneNumId,
                    Position = new VECTOR { X = 111f, Y = 222f, Z = 333f },
                    Note = "PersistedPin",
                    Typ = 3,
                    TierIndex = 0,
                    TierId = 2
                });
                var addMark2Resp = await client.ExpectAsync<SC_SCENE_DYNAMIC_MAP_MARK_MODIFY>();
                persistedMarkId = addMark2Resp.ModifiedMarks.Single().Id;
                Assert.NotEqual(deletedMarkId, persistedMarkId);

                // Scene QoL handlers.
                await client.SendAsync(new CS_SCENE_SET_LAST_RECORD_CAMPID { LastCampId = 777, SceneNumId = sceneNumId });
                var campResp = await client.ExpectAsync<SC_SCENE_SET_LAST_RECORD_CAMPID>();
                Assert.Equal(777UL, campResp.LastCampId);

                await client.SendAsync(new CS_SCENE_SET_SAFE_ZONE { InZone = true, Id = 888 });
                var safeResp = await client.ExpectAsync<SC_SCENE_SET_SAFE_ZONE>();
                Assert.True(safeResp.InZone);
                Assert.Equal(888UL, safeResp.Id);

                await client.SendAsync(new CS_SCENE_SUBMIT_ETHER { DomainId = "domain_1" });
                var etherResp = await client.ExpectAsync<SC_SCENE_SUBMIT_ETHER>();
                Assert.Equal("domain_1", etherResp.DomainId);
                Assert.True(etherResp.Count >= 1);
                Assert.True(etherResp.Level >= 1);

                await client.SendAsync(new CS_SCENE_INTERACT_NPC { ObjId = 12345 });
                var npcMsgs = await CollectUntilAsync<SC_SCENE_UPDATE_NPC_LAST_INTERACT_TIME>(client);
                Assert.Equal(12345UL, npcMsgs.OfType<SC_SCENE_INTERACT_NPC>().Single().ObjId);
                Assert.True(npcMsgs.OfType<SC_SCENE_UPDATE_NPC_LAST_INTERACT_TIME>().Single().LastInteractTimeStamp > 0);

                await client.SendAsync(new CS_SCENE_SET_INTERACTIVE_CLIENT_META { ObjId = 54321, ClientMeta = 7 });
                var metaMsgs = await CollectUntilAsync<SC_SCENE_UPDATE_INTERACTIVE_CLIENT_META>(client);
                Assert.Single(metaMsgs.OfType<SC_SCENE_SET_INTERACTIVE_CLIENT_META>());
                Assert.Equal(7, metaMsgs.OfType<SC_SCENE_UPDATE_INTERACTIVE_CLIENT_META>().Single().ClientMeta);

                await client.SendAsync(new CS_SCENE_GET_UNSTUCK_REQ { SceneNumId = sceneNumId });
                var unstuckResp = await client.ExpectAsync<SC_SCENE_GET_UNSTUCK_RSP>();
                Assert.Equal(sceneNumId, unstuckResp.SceneNumId);
                Assert.True(unstuckResp.LastGetUnstuckExecTs > 0);
                var unstuckRepat = await client.ExpectAsync<SC_SCENE_REPATRIATE>();
                var unstuckTp = await client.ExpectAsync<SC_SCENE_TELEPORT>();
                Assert.Equal(sceneNumId, unstuckRepat.SceneNumId);
                Assert.Equal(SceneService.TeleportReasonServerGetUnstuck, unstuckTp.TeleportReason);
                Assert.True(unstuckTp.TpUuid > 0);
                await DrainWithPingBarrierAsync(client);

                await client.SendAsync(new CS_SCENE_TELEPORT_FINISH { TpUuid = unstuckTp.TpUuid });
                await DrainWithPingBarrierAsync(client);

                // KiteStation: accept task -> collect rewards -> level up.
                await client.SendAsync(new CS_KITE_STATION_ACCEPT_TASK { KiteStationId = ksId, TaskIdx = 1 });
                var ksAcceptMsgs = await CollectUntilAsync<SC_KITE_STATION_MODIFY_KS>(client);
                Assert.Equal(1, ksAcceptMsgs.OfType<SC_KITE_STATION_ACCEPT_TASK>().Single().TaskIdx);
                Assert.Equal(
                    KITE_STATION_ENTRUST_TASK_STATUS.Processing,
                    ksAcceptMsgs.OfType<SC_KITE_STATION_MODIFY_KS>().Single().KiteStations[ksId].CurEntrustTaskIdx[1]);

                await client.SendAsync(new CS_KITE_STATION_COLLECT_REWARD
                {
                    KiteStationId = ksId,
                    CollCnt = { 1, 4 }
                });
                var ksRewardMsgs = await CollectUntilAsync<SC_KITE_STATION_MODIFY_KS>(client);
                Assert.Equal(0b11u, ksRewardMsgs.OfType<SC_KITE_STATION_MODIFY_KS>().Single().KiteStations[ksId].CollectionReward & 0b11u);

                await client.SendAsync(new CS_KITE_STATION_LEVEL_UP { KiteStationId = ksId, TargetLevel = 4 });
                var ksLvMsgs = await CollectUntilAsync<SC_KITE_STATION_MODIFY_KS>(client);
                Assert.Equal(4, ksLvMsgs.OfType<SC_KITE_STATION_LEVEL_UP>().Single().CurLevel);

                // DomainDepot full delivery lifecycle.
                await client.SendAsync(new CS_DOMAIN_DEPOT_UNLOCK_REQ { DomainDepotId = depotId });
                Assert.Equal(depotId, (await client.ExpectAsync<SC_DOMAIN_DEPOT_UNLOCK_RSP>()).DomainDepotId);

                await client.SendAsync(new CS_DOMAIN_DEPOT_PACK_ITEM_REQ
                {
                    DomainDepotId = depotId,
                    DeliverPackType = 1,
                    DeliverItemType = 1,
                    Items = { { "item_expcard_stage1_low", 5L } }
                });
                var packResp = await client.ExpectAsync<SC_DOMAIN_DEPOT_PACK_ITEM_RSP>();
                var deliverInstId = packResp.DeliverInstId;
                Assert.True(deliverInstId > 0);
                Assert.NotEmpty(packResp.BuyerCandidateList);
                var buyerId = packResp.BuyerCandidateList[0].BuyerNumId.ToString();

                await client.SendAsync(new CS_DOMAIN_DEPOT_SELECT_BUYER_REQ
                {
                    DeliverInstId = deliverInstId,
                    BuyerId = buyerId
                });
                var buyerResp = await client.ExpectAsync<SC_DOMAIN_DEPOT_SELECT_BUYER_RSP>();
                Assert.True(buyerResp.RewardValue > 0);

                await client.SendAsync(new CS_DOMAIN_DEPOT_DELEGATE_REQ { DeliverInstId = deliverInstId });
                Assert.Equal(deliverInstId, (await client.ExpectAsync<SC_DOMAIN_DEPOT_DELEGATE_RSP>()).DeliverInstId);

                await client.SendAsync(new CS_DOMAIN_DEPOT_FETCH_DELEGATE_REQ { DomainId = "domain_1" });
                var fetchResp = await client.ExpectAsync<SC_DOMAIN_DEPOT_FETCH_DELEGATE_RSP>();
                Assert.Contains(fetchResp.DelegateInfoList, d => d.InstId == deliverInstId);

                await client.SendAsync(new CS_DOMAIN_DEPOT_TAKE_DELEGATE_REQ { DeliverInstId = deliverInstId });
                var takeResp = await client.ExpectAsync<SC_DOMAIN_DEPOT_TAKE_DELEGATE_RSP>();
                Assert.Equal(deliverInstId, takeResp.DeliverInstId);
                Assert.True(takeResp.DailyTakeDelegateCount >= 1);

                await client.SendAsync(new CS_DOMAIN_DEPOT_RECV_PACKAGE_FOR_DELIVER_REQ { DeliverInstId = deliverInstId });
                Assert.Equal(deliverInstId, (await client.ExpectAsync<SC_DOMAIN_DEPOT_RECV_PACKAGE_FOR_DELIVER_RSP>()).DeliverInstId);

                await client.SendAsync(new CS_DOMAIN_DEPOT_SEND_PACKAGE_FOR_DELIVER_REQ { DeliverInstId = deliverInstId });
                var sendResp = await client.ExpectAsync<SC_DOMAIN_DEPOT_SEND_PACKAGE_FOR_DELIVER_RSP>();
                Assert.True(sendResp.RewardValue > 0);
                Assert.True(sendResp.ExtraCreditCount > 0);

                await client.SendAsync(new CS_DOMAIN_DEPOT_COLLECT_DELEGATE_REWARD_REQ { DeliverInstId = { deliverInstId } });
                var collectResp = await client.ExpectAsync<SC_DOMAIN_DEPOT_COLLECT_DELEGATE_REWARD_RSP>();
                Assert.Contains(deliverInstId, collectResp.DeliverInstId);
                Assert.True(collectResp.MoneyIdToAddValue.ContainsKey("item_domain_tundra_coupon"));

                // RecycleBin: unlock -> collect -> collect all.
                await client.SendAsync(new CS_RECYCLE_BIN_UNLOCK { RecycleBinId = recycleBinId });
                var rbUnlockResp = await client.ExpectAsync<SC_RECYCLE_BIN_MODIFY>();
                Assert.Equal(recycleBinId, rbUnlockResp.RecycleBin.RecycleBinId);
                Assert.True(rbUnlockResp.RecycleBin.Lv >= 1);

                await client.SendAsync(new CS_RECYCLE_BIN_COLLECT { RecycleBinId = recycleBinId });
                var rbCollectResp = await client.ExpectAsync<SC_RECYCLE_BIN_MODIFY>();
                Assert.True(rbCollectResp.RecycleBin.LastCollectTime > 0);

                // P2-02: daily cooldown prevents re-collecting the same bin via CollectAll on the same UTC day.
                await client.SendAsync(new CS_RECYCLE_BIN_COLLECT_ALL { DomainId = "domain_1" });
                var rbAllResp = await client.ExpectAsync<SC_RECYCLE_BIN_COLLECT_ALL>();
                Assert.DoesNotContain(rbAllResp.CollectedRecycleBins, b => b.RecycleBinId == recycleBinId);
                Assert.NotEmpty(rbAllResp.CollectedRecycleBins);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 303 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
                await app.StopAsync();
            }

            // --- Phase 2: Restart server and verify persistence ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reMarks = resync.OfType<SC_SCENE_MAP_MARK_SYNC>().Single();
                Assert.Equal(trackInstId, reMarks.TrackPoint.InstId);
                Assert.Contains(reMarks.SceneDynamicMapMarkList, m => m.Id == persistedMarkId && m.Note == "PersistedPin" && m.Typ == 3u);
                Assert.DoesNotContain(reMarks.SceneDynamicMapMarkList, m => m.Id == deletedMarkId);
                Assert.Contains(reMarks.SceneStaticMapMarkList, m => m.Index == 999);

                var reKs = resync.OfType<SC_KITE_STATION_SYNC_ALL>().Single();
                Assert.Equal(KITE_STATION_ENTRUST_TASK_STATUS.Processing, reKs.KiteStations[ksId].CurEntrustTaskIdx[1]);
                Assert.Equal(0b11u, reKs.KiteStations[ksId].CollectionReward & 0b11u);

                var reRb = resync.OfType<SC_RECYCLE_BIN_SYSTEM_SYNC_ALL>().Single();
                Assert.True(reRb.RecycleBins.Single(b => b.RecycleBinId == recycleBinId).LastCollectTime > 0);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task Mail_RedDot_BattlePass_And_UnhandledPacketTelemetry_E2E()
    {
        var storeDir = TestPaths.CreateTempDir("new_sys_mail_bp_telemetry");
        const string uid = "mailbp01";

        try
        {
            ulong customMailId;

            // --- Phase 1: Mail, RedDot, BattlePass & Unhandled Packet Telemetry ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();
                var assets = app.Services.GetRequiredService<AssetManager>();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                // Starter welcome mail & BP state.
                var initialMails = initialSync.OfType<SC_SYNC_ALL_MAIL>().Single();
                Assert.Contains(1UL, initialMails.MailIdList);
                var initialBp = initialSync.OfType<SC_BP_SYNC_ALL>().Single();
                Assert.Equal(1, initialBp.LevelData.CurLevel);

                // Send custom mail with item_diamond x 123 via HTTP Admin API -> verify live push over TCP.
                var sendMailResp = await PostJsonAsync(adminHttp, $"/api/admin/players/{uid}/mail", new
                {
                    title = "E2E Reward Mail",
                    content = "Testing live SC_NEW_MAIL_NOTIFY push.",
                    senderName = "Endfield Admin",
                    attachments = new[]
                    {
                        new { itemId = "item_diamond", count = 123 }
                    }
                });
                Assert.Equal(HttpStatusCode.OK, sendMailResp.StatusCode);

                var newMailNotify = await client.ExpectAsync<SC_NEW_MAIL_NOTIFY>();
                Assert.NotEmpty(newMailNotify.MailIdList);
                customMailId = newMailNotify.MailIdList[0];
                Assert.NotEqual(1UL, customMailId);

                // Mail lifecycle: get -> read -> star -> claim attachment.
                await client.SendAsync(new CS_GET_MAIL { MailIdList = { customMailId } });
                var getMailResp = await client.ExpectAsync<SC_GET_MAIL>();
                var mailDef = getMailResp.MailList.Single(m => m.MailId == customMailId);
                Assert.Equal("E2E Reward Mail", mailDef.MailContent.Title);
                Assert.Contains(mailDef.ItemList, it => it.Id == "item_diamond" && it.Count == 123);

                await client.SendAsync(new CS_READ_MAIL { MailId = customMailId });
                Assert.Equal(customMailId, (await client.ExpectAsync<SC_READ_MAIL>()).MailId);

                await client.SendAsync(new CS_MARK_STAR_MAIL { MailId = customMailId, IsStar = true });
                var starResp = await client.ExpectAsync<SC_MARK_STAR_MAIL>();
                Assert.Equal(customMailId, starResp.MailId);
                Assert.True(starResp.IsStar);

                await client.SendAsync(new CS_GET_MAIL_ATTACHMENT { MailId = customMailId });
                var attResp = await client.ExpectAsync<SC_GET_MAIL_ATTACHMENT>();
                Assert.Contains(customMailId, attResp.SuccessMailIdList);

                // Verify GET /api/admin/players/{uid}/mail reflects read/starred/claimed.
                var listMailResp = await adminHttp.GetAsync($"/api/admin/players/{uid}/mail");
                Assert.Equal(HttpStatusCode.OK, listMailResp.StatusCode);
                using (var doc = JsonDocument.Parse(await listMailResp.Content.ReadAsStringAsync()))
                {
                    Assert.True(
                        TryFindMailEntry(doc.RootElement, customMailId, out var mailEl),
                        $"Expected mail {customMailId} in GET /mail response: {doc.RootElement}");
                    Assert.True(GetPropertyIgnoreCase(mailEl, "isRead").GetBoolean());
                    Assert.True(GetPropertyIgnoreCase(mailEl, "isStar").GetBoolean());
                    Assert.True(GetPropertyIgnoreCase(mailEl, "isAttachmentGot").GetBoolean());
                }

                // Unstar & delete custom mail.
                await client.SendAsync(new CS_MARK_STAR_MAIL { MailId = customMailId, IsStar = false });
                var unstarResp = await client.ExpectAsync<SC_MARK_STAR_MAIL>();
                Assert.False(unstarResp.IsStar);

                await client.SendAsync(new CS_DELETE_MAIL { MailId = customMailId });
                var delMailNotify = await client.ExpectAsync<SC_DEL_MAIL_NOTIFY>();
                Assert.Contains(customMailId, delMailNotify.MailIdList);

                // Red Dot handlers.
                await client.SendAsync(new CS_REMOVE_ITEM_NEW_TAGS
                {
                    ItemIds = { 303u },
                    InstData = { new REMOVE_ITEM_NEW_DATA { DepotType = 3, InstIds = { 1UL } } }
                });
                await client.ExpectAsync<SC_REMOVE_ITEM_NEW_TAGS>();

                await client.SendAsync(new CS_RED_DOT_READ_FORMULA { FormulaIds = { 101u } });
                await client.SendAsync(new CS_RED_DOT_READ_EQUIP_FORMULA { Id = 202u, Ids = { 203u } });
                await DrainWithPingBarrierAsync(client);

                var redDotResp = await adminHttp.GetAsync($"/api/admin/players/{uid}");
                Assert.Equal(HttpStatusCode.OK, redDotResp.StatusCode);
                using (var doc = JsonDocument.Parse(await redDotResp.Content.ReadAsStringAsync()))
                {
                    var rd = GetPropertyIgnoreCase(doc.RootElement, "redDot");
                    var removedNew = GetPropertyIgnoreCase(rd, "removedNewItemIds").EnumerateArray().Select(e => e.GetUInt32()).ToList();
                    var readFormulas = GetPropertyIgnoreCase(rd, "readFormulas").EnumerateArray().Select(e => e.GetUInt32()).ToList();
                    var readEquipFormulas = GetPropertyIgnoreCase(rd, "readEquipFormulas").EnumerateArray().Select(e => e.GetUInt32()).ToList();
                    Assert.Contains(303u, removedNew);
                    Assert.Contains(101u, readFormulas);
                    Assert.Contains(202u, readEquipFormulas);
                    Assert.Contains(203u, readEquipFormulas);
                }

                // Battle Pass: take real bp_08 task reward -> buy originium track -> buy level 5 -> take free track reward level 1.
                var bpSync = initialSync.OfType<SC_BP_SYNC_ALL>().Single();
                Assert.Equal(assets.Extracted.GetLatestBpSeasonId(), bpSync.SeasonData.SeasonId);
                var bpTaskId = bpSync.BpTaskMgr.Labels
                    .SelectMany(l => l.Groups)
                    .SelectMany(g => g.Tasks)
                    .First().TaskId;
                var expectedBpExp = assets.Extracted.BattlePassTasks.TryGetValue(bpTaskId, out var bpTaskCfg) && bpTaskCfg.AddExp > 0
                    ? bpTaskCfg.AddExp
                    : MailRedDotAndBpHandlers.BpTaskExpReward;
                var expAfterTaskLv = 1 + (expectedBpExp / MailRedDotAndBpHandlers.BpExpPerLevel);
                var expAfterTaskRem = expectedBpExp % MailRedDotAndBpHandlers.BpExpPerLevel;
                await client.SendAsync(new CS_BP_TAKE_TASK_REWARD { TaskIds = { bpTaskId } });
                var bpTaskMsgs = await CollectUntilAsync<SC_BP_LEVEL_MODIFY>(client);
                Assert.Equal(
                    BP_TASK_STATE.TakeReward,
                    bpTaskMsgs.OfType<SC_BP_TASK_STATE_MODIFY>().Single().TaskState[bpTaskId]);
                var bpLvAfterTask = bpTaskMsgs.OfType<SC_BP_LEVEL_MODIFY>().Single().LevelData;
                Assert.Equal(expAfterTaskLv, bpLvAfterTask.CurLevel);
                Assert.Equal(expAfterTaskRem, bpLvAfterTask.CurExp);

                await client.SendAsync(new CS_BP_BUY_ORIGINIUM_TRACK());
                var bpOrigMsgs = await CollectUntilAsync<SC_BP_TRACK_MGR_MODIFY>(client);
                var origTrack = bpOrigMsgs.OfType<SC_BP_TRACK_MGR_MODIFY>().Single()
                    .BpTrackMgr.TrackData.Single(t => t.BpTrackId == "bp_track_originium");
                Assert.Equal(BP_TRACK_ACTIVE_TYPE.BtatPay, origTrack.ActiveType);

                await client.SendAsync(new CS_BP_BUY_LEVEL { TargetLevel = 5 });
                var bpLvMsgs = await CollectUntilAsync<SC_BP_BUY_LEVEL>(client);
                Assert.Equal(5, bpLvMsgs.OfType<SC_BP_BUY_LEVEL>().Single().TargetLevel);
                Assert.Equal(5, bpLvMsgs.OfType<SC_BP_LEVEL_MODIFY>().Single().LevelData.CurLevel);

                await client.SendAsync(new CS_BP_TAKE_TRACK_REWARD
                {
                    TakeTrackReward =
                    {
                        new CSD_BP_TRACK_REWARD
                        {
                            BpTrackId = "bp_track_free",
                            Level = { 1 }
                        }
                    }
                });
                var bpRewardMsgs = await CollectUntilAsync<SC_BP_TAKE_TRACK_REWARD>(client);
                var bpRewardResp = bpRewardMsgs.OfType<SC_BP_TAKE_TRACK_REWARD>().Single();
                Assert.Empty(bpRewardResp.FailedReward);
                Assert.Contains(bpRewardResp.Items, i => i.Id == "item_gold");
                Assert.Contains(bpRewardResp.Items, i => i.Id == "item_diamond");

                // Unhandled packet telemetry: send unregistered CS_PLATFORM_INFO_QUERY -> inspect -> clear -> verify 0.
                await client.SendAsync(new CS_PLATFORM_INFO_QUERY());
                await DrainWithPingBarrierAsync(client);

                var diagResp = await adminHttp.GetAsync("/api/admin/diagnostics/unhandled-packets");
                Assert.Equal(HttpStatusCode.OK, diagResp.StatusCode);
                var diagBody = await diagResp.Content.ReadAsStringAsync();
                Assert.Contains("CsPlatformInfoQuery", diagBody, StringComparison.OrdinalIgnoreCase);
                using (var doc = JsonDocument.Parse(diagBody))
                {
                    Assert.True(GetPropertyIgnoreCase(doc.RootElement, "uniqueMsgTypes").GetInt32() >= 1);
                    Assert.True(GetPropertyIgnoreCase(doc.RootElement, "totalUnhandledCount").GetInt64() >= 1L);
                }

                var clearResp = await adminHttp.PostAsync(
                    "/api/admin/diagnostics/unhandled-packets/clear",
                    new StringContent("{}", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.OK, clearResp.StatusCode);

                var afterClearResp = await adminHttp.GetAsync("/api/admin/diagnostics/unhandled-packets");
                Assert.Equal(HttpStatusCode.OK, afterClearResp.StatusCode);
                using (var doc = JsonDocument.Parse(await afterClearResp.Content.ReadAsStringAsync()))
                {
                    Assert.Equal(0L, GetPropertyIgnoreCase(doc.RootElement, "totalUnhandledCount").GetInt64());
                }

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 304 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
                await app.StopAsync();
            }

            // --- Phase 2: Restart server and verify BP & Mail deletion persisted ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reBp = resync.OfType<SC_BP_SYNC_ALL>().Single();
                Assert.Equal(5, reBp.LevelData.CurLevel);
                var reOrigTrack = reBp.BpTrackMgr.TrackData.Single(t => t.BpTrackId == "bp_track_originium");
                Assert.Equal(BP_TRACK_ACTIVE_TYPE.BtatPay, reOrigTrack.ActiveType);
                var reFreeTrack = reBp.BpTrackMgr.TrackData.Single(t => t.BpTrackId == "bp_track_free");
                Assert.True((reFreeTrack.RewardState[0] & 1UL) == 1UL);

                var reMail = resync.OfType<SC_SYNC_ALL_MAIL>().Single();
                Assert.Contains(1UL, reMail.MailIdList);
                Assert.DoesNotContain(customMailId, reMail.MailIdList);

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

    private static (string FormulaId, string OutcomeEquipId) ResolveValidEquipFormula(AssetManager assets)
    {
        const string preferred = "item_formu_t4_parts_wuling00_body_01";
        if (assets.Extracted.EquipFormulas.TryGetValue(preferred, out var prefCfg) &&
            !string.IsNullOrWhiteSpace(prefCfg.OutcomeEquipId) &&
            assets.ItemStrToNum.TryGetValue(prefCfg.OutcomeEquipId, out var prefNum) &&
            prefNum != 0)
        {
            return (preferred, prefCfg.OutcomeEquipId);
        }

        foreach (var (formulaId, cfg) in assets.Extracted.EquipFormulas)
        {
            if (!string.IsNullOrWhiteSpace(cfg.OutcomeEquipId) &&
                assets.ItemStrToNum.TryGetValue(cfg.OutcomeEquipId, out var numId) &&
                numId != 0)
            {
                return (formulaId, cfg.OutcomeEquipId);
            }
        }

        throw new InvalidOperationException("No valid equip formula found in EquipFormulaTable.");
    }

    private static (int First, int Second) ResolveTwoEquipFormulaNumIds(AssetManager assets)
    {
        if (assets.StrIdNumCategories.TryGetValue("equip_formula_id", out var dict) && dict.Count >= 2)
        {
            var ids = dict.Values.Where(v => v > 0).Distinct().OrderBy(v => v).Take(2).ToList();
            if (ids.Count >= 2)
                return (ids[0], ids[1]);
        }

        return (1, 2);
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

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static bool TryFindMailEntry(JsonElement root, ulong mailId, out JsonElement entry)
    {
        JsonElement listEl = default;
        if (root.ValueKind == JsonValueKind.Array)
        {
            listEl = root;
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (!TryGetPropertyIgnoreCase(root, "mails", out listEl) &&
                !TryGetPropertyIgnoreCase(root, "mailList", out listEl))
            {
                entry = default;
                return false;
            }
        }

        if (listEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in listEl.EnumerateArray())
            {
                if (TryGetPropertyIgnoreCase(item, "mailId", out var idEl) &&
                    ((idEl.ValueKind == JsonValueKind.Number && idEl.TryGetUInt64(out var n) && n == mailId) ||
                     (idEl.ValueKind == JsonValueKind.String && ulong.TryParse(idEl.GetString(), out var s) && s == mailId)))
                {
                    entry = item;
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    private static void CleanupDirectory(string dir)
    {
        if (!Directory.Exists(dir))
            return;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(50);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
