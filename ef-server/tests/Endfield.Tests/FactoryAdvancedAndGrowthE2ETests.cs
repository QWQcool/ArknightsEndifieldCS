using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class FactoryAdvancedAndGrowthE2ETests
{
    private static ulong _pingCounter = 350_000;

    [Fact]
    public async Task FactoryAdvanced_Blueprints_Soil_Routes_Store_Sewage_Wonder_Decorate_And_RestartPersistence()
    {
        var storeDir = TestPaths.CreateTempDir("fac_adv_e2e");
        const string uid = "facadv01";
        const string soilMgrId = "soil_mgr_map02_lv002_1";
        const string panelStoreGoodId = "map01_lv001_region_2";
        const string sewagePlantId = "liquidcleanfactory_005_1";
        const string decorateId = "dec_e2e_test_1";
        const string cropItemId = "item_plant_crylplant_1_1";
        const uint soilNodeId = 9001;

        try
        {
            ulong bp1Uid;
            ulong bp2Uid;
            ulong giftBpUid;
            string shareCode;
            int cropItemNumId;

            // --- Phase 1: Full Factory Advanced lifecycle (26 handlers) ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var assets = app.Services.GetRequiredService<AssetManager>();
                Assert.True(assets.ItemStrToNum.TryGetValue(cropItemId, out cropItemNumId) && cropItemNumId > 0);
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                Assert.Single(initialSync.OfType<SC_FACTORY_SYNC_BLUE_PRINT_MGR>());
                Assert.Single(initialSync.OfType<SC_FACTORY_SCOPE_OPTION_SYNC>());

                // Switch to story preset so SoilMgr is Lv1, PanelStore is unbought, Sewage is Lv0, Wonder is Stage0.
                await ExecAdminGmAsync(adminHttp, uid, "preset story");
                await DrainWithPingBarrierAsync(client);

                // Seed a soil node with harvestable crops and a SoilMgr depot item via export/import.
                var saveNode = await ExportPlayerJsonAsync(adminHttp, uid);
                var facNode = saveNode["factory"]!.AsObject();
                var soilMgrsNode = facNode["soilMgrs"]!.AsObject();
                soilMgrsNode[soilMgrId] = new JsonObject
                {
                    ["id"] = soilMgrId,
                    ["level"] = 1,
                    ["depotGrids"] = new JsonObject
                    {
                        [cropItemNumId.ToString()] = 2
                    }
                };
                var chaptersNode = facNode["chapters"]!.AsObject();
                if (chaptersNode["domain_2"] is not JsonObject domain2Node)
                {
                    domain2Node = new JsonObject { ["chapterId"] = "domain_2", ["nodes"] = new JsonArray() };
                    chaptersNode["domain_2"] = domain2Node;
                }
                var nodesArr = domain2Node["nodes"]?.AsArray() ?? new JsonArray();
                domain2Node["nodes"] = nodesArr;
                nodesArr.Add(new JsonObject
                {
                    ["nodeId"] = soilNodeId,
                    ["nodeType"] = 35,
                    ["templateId"] = "soil_1",
                    ["mapId"] = 2,
                    ["primaryComponentId"] = soilNodeId,
                    ["soilState"] = new JsonObject
                    {
                        ["stepCursor"] = 0,
                        ["waterGot"] = 0,
                        ["harvestItems"] = new JsonObject
                        {
                            [cropItemId] = 3
                        }
                    }
                });
                await ImportPlayerJsonAsync(adminHttp, uid, saveNode);
                await DrainWithPingBarrierAsync(client);

                // Hub transport routes (3): Set -> Restart -> Reset on index 0, then Set index 1 to persist.
                await client.SendAsync(new CS_FACTORY_HUB_TRANSPORT_ROUTE_SET
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    Index = 0,
                    TargetChapterId = "domain_1",
                    ItemId = cropItemId,
                    ItemNumMax = 50,
                    Lossless = true
                });
                var setRouteResp = await client.ExpectAsync<SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY>();
                var route0 = setRouteResp.TransportRouteModified.Routes
                    .Single(r => r.ChapterId == "domain_2" && r.Index == 0);
                Assert.Equal("domain_1", route0.TargetChapterId);
                Assert.Equal(cropItemId, route0.ItemId);
                Assert.Equal(50, route0.ItemNumMax);
                Assert.Equal(1, route0.Status);
                Assert.True(route0.Lossless);

                await client.SendAsync(new CS_FACTORY_HUB_TRANSPORT_ROUTE_RESTART
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    Index = 0
                });
                var restartRouteResp = await client.ExpectAsync<SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY>();
                var restartedRoute0 = restartRouteResp.TransportRouteModified.Routes
                    .Single(r => r.ChapterId == "domain_2" && r.Index == 0);
                Assert.Equal(1, restartedRoute0.Status);
                Assert.Equal(0L, restartedRoute0.Progress);

                await client.SendAsync(new CS_FACTORY_HUB_TRANSPORT_ROUTE_RESET
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    Index = 0
                });
                var resetRouteResp = await client.ExpectAsync<SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY>();
                var resetRoute0 = resetRouteResp.TransportRouteModified.Routes
                    .Single(r => r.ChapterId == "domain_2" && r.Index == 0);
                Assert.Equal(0, resetRoute0.Status);
                Assert.Equal("", resetRoute0.ItemId);
                Assert.Equal("", resetRoute0.TargetChapterId);
                Assert.False(resetRoute0.Lossless);

                await client.SendAsync(new CS_FACTORY_HUB_TRANSPORT_ROUTE_SET
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    Index = 1,
                    TargetChapterId = "domain_1",
                    ItemId = cropItemId,
                    ItemNumMax = 100,
                    Lossless = true
                });
                var setRoute1Resp = await client.ExpectAsync<SC_FACTORY_HUB_TRANSPORT_ROUTE_MODIFY>();
                Assert.Contains(setRoute1Resp.TransportRouteModified.Routes,
                    r => r.ChapterId == "domain_2" && r.Index == 1 && r.Status == 1 && r.Lossless);

                // Soil / Farming (7): AI option, level up, depot transfer, fertilize, water, harvest, reclaim.
                await client.SendAsync(new CS_FACTORY_SOIL_SET_AI_OPTION
                {
                    OpenAutoSoil = true,
                    OnlySameSoil = true
                });
                var aiOptResp = await client.ExpectAsync<SC_FACTORY_SOIL_SET_AI_OPTION>();
                Assert.True(aiOptResp.OpenAutoSoil);
                Assert.True(aiOptResp.OnlySameSoil);

                await client.SendAsync(new CS_FACTORY_SOIL_MGR_LEVEL_UP { Id = soilMgrId });
                var soilLvMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_MGR_LEVEL_UP>(client);
                var soilLvResp = soilLvMsgs.OfType<SC_FACTORY_SOIL_MGR_LEVEL_UP>().Single();
                Assert.Equal(soilMgrId, soilLvResp.Id);
                Assert.Equal(2, soilLvResp.Level);

                await client.SendAsync(new CS_FACTORY_SOIL_TRANSPORT_DEPOT_TO_FACTORY { Id = soilMgrId });
                var soilTransportMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_MGR_DEPOT_MODIFY>(client);
                var soilDepotMod = soilTransportMsgs.OfType<SC_FACTORY_SOIL_MGR_DEPOT_MODIFY>().Single();
                Assert.Equal(soilMgrId, soilDepotMod.Id);
                Assert.True(soilDepotMod.ClearFlag);
                Assert.Contains(
                    soilTransportMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>(),
                    m => m.FactoryDepot.TryGetValue("domain_2", out var fd) &&
                         fd.Items.TryGetValue(cropItemId, out var c) && c >= 2);

                await client.SendAsync(new CS_FACTORY_SOIL_FERTILIZE
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    NodeId = soilNodeId,
                    ItemId = cropItemId
                });
                var fertMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_FERTILIZE>(client);
                Assert.True(fertMsgs.OfType<SC_FACTORY_SOIL_FERTILIZE>().Single().Result);
                var fertComProto = fertMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_COMPONENTS>().Single()
                    .Components.Single(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Soil);
                Assert.Equal(40, fertComProto.ComponentType);
                var fertSoilCom = fertComProto.Soil;
                Assert.Contains(cropItemNumId, fertSoilCom.UsedFertilizerItemIds);
                Assert.Equal(1, fertSoilCom.IncreasedType);

                await client.SendAsync(new CS_FACTORY_SOIL_WATER
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    NodeId = soilNodeId
                });
                var waterMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_WATER>(client);
                Assert.True(waterMsgs.OfType<SC_FACTORY_SOIL_WATER>().Single().Result);
                var waterComProto = waterMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_COMPONENTS>().Single()
                    .Components.Single(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Soil);
                Assert.Equal(40, waterComProto.ComponentType);
                var waterSoilCom = waterComProto.Soil;
                Assert.Equal(1, waterSoilCom.WaterGot);
                Assert.True(waterSoilCom.StepCursor >= 2);

                await client.SendAsync(new CS_FACTORY_SOIL_HARVEST
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    NodeId = soilNodeId
                });
                var harvestMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_HARVEST>(client);
                Assert.True(harvestMsgs.OfType<SC_FACTORY_SOIL_HARVEST>().Single().Result);
                var harvestComProto = harvestMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_COMPONENTS>().Single()
                    .Components.Single(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Soil);
                Assert.Equal(40, harvestComProto.ComponentType);
                var harvestSoilCom = harvestComProto.Soil;
                Assert.Equal(1, harvestSoilCom.RipenCount);
                Assert.Contains(
                    harvestMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>(),
                    m => m.FactoryDepot.TryGetValue("domain_2", out var fd) &&
                         fd.Items.TryGetValue(cropItemId, out var c) && c >= 5);

                await client.SendAsync(new CS_FACTORY_SOIL_RECLAIM
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    NodeId = soilNodeId
                });
                var reclaimMsgs = await CollectUntilAsync<SC_FACTORY_SOIL_RECLAIM>(client);
                Assert.True(reclaimMsgs.OfType<SC_FACTORY_SOIL_RECLAIM>().Single().Result);
                var reclaimComProto = reclaimMsgs.OfType<SC_FACTORY_MODIFY_CHAPTER_COMPONENTS>().Single()
                    .Components.Single(c => c.ComponentPayloadCase == SCD_FAC_COM.ComponentPayloadOneofCase.Soil);
                Assert.Equal(40, reclaimComProto.ComponentType);
                var reclaimSoilCom = reclaimComProto.Soil;
                Assert.Equal(1, reclaimSoilCom.StepCursor);
                Assert.Equal(0, reclaimSoilCom.WaterGot);
                Assert.Empty(reclaimSoilCom.UsedFertilizerItemIds);

                // Blueprints (11): SAVE -> MODIFY -> REVIEW -> SHARE -> QUERY_SHARED -> FETCH_GIFT -> QUERY_GIFT -> SET_FLAG -> USE -> REPORT -> SAVE #2 & DEL #2.
                await client.SendAsync(new CS_FACTORY_SAVE_BLUE_PRINT
                {
                    Index = "bp_save_1",
                    BluePrintData = new CSD_FACTORY_BLUE_PRINT_DATA
                    {
                        Name = "E2E BP1",
                        Desc = "Initial Desc",
                        BpSize = new CSD_FACTORY_BLUE_PRINT_SIZE { XLen = 4, ZLen = 4 },
                        IsNew = true
                    }
                });
                var saveBp1Msgs = await CollectUntilAsync<SC_FACTORY_SAVE_BLUE_PRINT>(client);
                Assert.Equal("bp_save_1", saveBp1Msgs.OfType<SC_FACTORY_SAVE_BLUE_PRINT>().Single().Index);
                bp1Uid = saveBp1Msgs.OfType<SC_FACTORY_SYNC_BLUE_PRINT_DATA>().Single().BluePrintData.BpParam.MyBpUid;
                Assert.True(bp1Uid > 0);

                var bp1Param = new CSD_FACTORY_BLUE_PRINT_PARAM
                {
                    SourceType = FACTORY_BP_SOURCE_TYPE.FbstMine,
                    MyBpUid = bp1Uid
                };

                await client.SendAsync(new CS_FACTORY_MODIFY_BLUE_PRINT
                {
                    Index = "bp_mod_1",
                    BpParam = bp1Param,
                    ModifyData =
                    {
                        new FACTORY_BLUE_PRINT_MODIFY_DATA
                        {
                            ModifyType = FACTORY_BP_MODIFY_TYPE.FbmtName,
                            ModifyName = "E2E BP1 Renamed"
                        },
                        new FACTORY_BLUE_PRINT_MODIFY_DATA
                        {
                            ModifyType = FACTORY_BP_MODIFY_TYPE.FbmtDesc,
                            ModifyDesc = "Updated Desc"
                        }
                    }
                });
                var modBpResp = await client.ExpectAsync<SC_FACTORY_MODIFY_BLUE_PRINT>();
                Assert.Equal("bp_mod_1", modBpResp.Index);

                await client.SendAsync(new CS_FACTORY_REVIEW_BLUE_PRINT
                {
                    Index = "bp_rev_1",
                    BpParam = bp1Param
                });
                var revBpResp = await client.ExpectAsync<SC_FACTORY_REVIEW_BLUE_PRINT>();
                Assert.Equal(FACTORY_BP_REVIEW_STATUS.Approved, revBpResp.Status);

                await client.SendAsync(new CS_FACTORY_SHARE_BLUE_PRINT
                {
                    Index = "bp_share_1",
                    BpParam = bp1Param
                });
                var shareBpResp = await client.ExpectAsync<SC_FACTORY_SHARE_BLUE_PRINT>();
                shareCode = shareBpResp.ShareCode;
                Assert.False(string.IsNullOrEmpty(shareCode));

                await client.SendAsync(new CS_FACTORY_QUERY_SHARED_BLUE_PRINT
                {
                    Index = "bp_qshare_1",
                    ShareCode = shareCode
                });
                var qShareResp = await client.ExpectAsync<SC_FACTORY_QUERY_SHARED_BLUE_PRINT>();
                Assert.NotNull(qShareResp.BluePrintData);
                Assert.Equal("E2E BP1 Renamed", qShareResp.BluePrintData.Name);
                Assert.Equal("Updated Desc", qShareResp.BluePrintData.Desc);

                await client.SendAsync(new CS_FACTORY_FETCH_GIFT_BLUE_PRINT
                {
                    Index = "bp_fetch_1",
                    ShareCode = shareCode
                });
                var fetchGiftMsgs = await CollectUntilAsync<SC_FACTORY_FETCH_GIFT_BLUE_PRINT>(client);
                var giftBpData = fetchGiftMsgs.OfType<SC_FACTORY_SYNC_BLUE_PRINT_DATA>().Single().BluePrintData;
                Assert.Equal(FACTORY_BP_SOURCE_TYPE.FbstGift, giftBpData.BpParam.SourceType);
                Assert.NotNull(giftBpData.BpParam.GiftBpKey);
                giftBpUid = giftBpData.BpParam.GiftBpKey.BpUid;
                Assert.True(giftBpUid > 0);

                await client.SendAsync(new CS_FACTORY_QUERY_GIFT_BLUE_PRINT
                {
                    Index = "bp_qgift_1",
                    BpParams = { giftBpData.BpParam.Clone() }
                });
                var qGiftResp = await client.ExpectAsync<SC_FACTORY_QUERY_GIFT_BLUE_PRINT>();
                Assert.Single(qGiftResp.BluePrintData);
                Assert.Equal("E2E BP1 Renamed", qGiftResp.BluePrintData[0].Name);

                await client.SendAsync(new CS_FACTORY_SET_BLUE_PRINT_FLAG
                {
                    Index = "bp_flag_1",
                    SetBpFlag =
                    {
                        new CSD_FACTORY_SET_BP_FLAG
                        {
                            BpParam = bp1Param.Clone(),
                            IsNew = false
                        }
                    }
                });
                var flagBpResp = await client.ExpectAsync<SC_FACTORY_SET_BLUE_PRINT_FLAG>();
                Assert.Single(flagBpResp.SuccessSet);
                Assert.False(flagBpResp.SuccessSet[0].IsNew);

                await client.SendAsync(new CS_FACTORY_USE_BLUE_PRINT
                {
                    Index = "bp_use_1",
                    ScopeName = 1,
                    MapId = 2,
                    BpParam = bp1Param.Clone()
                });
                var useBpResp = await client.ExpectAsync<SC_FACTORY_USE_BLUE_PRINT>();
                Assert.Equal(1, useBpResp.UseCount);

                await client.SendAsync(new CS_FACTORY_REPORT_BLUE_PRINT
                {
                    Index = "bp_rep_1",
                    BpParam = bp1Param.Clone(),
                    Reason = { "spam" },
                    Content = "E2E report probe"
                });
                var repBpResp = await client.ExpectAsync<SC_FACTORY_REPORT_BLUE_PRINT>();
                Assert.Equal("bp_rep_1", repBpResp.Index);

                await client.SendAsync(new CS_FACTORY_SAVE_BLUE_PRINT
                {
                    Index = "bp_save_2",
                    BluePrintData = new CSD_FACTORY_BLUE_PRINT_DATA
                    {
                        Name = "Temp BP2",
                        Desc = "To be deleted"
                    }
                });
                var saveBp2Msgs = await CollectUntilAsync<SC_FACTORY_SAVE_BLUE_PRINT>(client);
                bp2Uid = saveBp2Msgs.OfType<SC_FACTORY_SYNC_BLUE_PRINT_DATA>().Single().BluePrintData.BpParam.MyBpUid;
                Assert.NotEqual(bp1Uid, bp2Uid);

                await client.SendAsync(new CS_FACTORY_DEL_BLUE_PRINT
                {
                    Index = "bp_del_2",
                    BpParam =
                    {
                        new CSD_FACTORY_BLUE_PRINT_PARAM
                        {
                            SourceType = FACTORY_BP_SOURCE_TYPE.FbstMine,
                            MyBpUid = bp2Uid
                        }
                    }
                });
                var delBpResp = await client.ExpectAsync<SC_FACTORY_DEL_BLUE_PRINT>();
                Assert.Equal("bp_del_2", delBpResp.Index);

                // Store / Sewage / Wonder / Decorate / Scope (5)
                await client.SendAsync(new CS_FACTORY_PANEL_STORE_BUY { Id = panelStoreGoodId });
                var storeMsgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PANEL_STORE>(client);
                Assert.Contains(storeMsgs.OfType<SC_FACTORY_MODIFY_PANEL_STORE>().Single().Goods,
                    g => g.Id == panelStoreGoodId && g.State == 1);
                Assert.Contains(storeMsgs, m => m is SC_FACTORY_MODIFY_CHAPTER_SCENE);

                await client.SendAsync(new CS_FACTORY_SEWAGE_TREAT_PLANT_LEVEL_UP
                {
                    InstId = sewagePlantId,
                    ToLevel = 2
                });
                var sewageMsgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PROGRESS_STATUS>(client);
                Assert.Equal(2, sewageMsgs.OfType<SC_FACTORY_MODIFY_PROGRESS_STATUS>().Single()
                    .SewageTreatPlant[sewagePlantId].Level);

                await client.SendAsync(new CS_FACTORY_WONDER_TAKE_REWARD { WonderStage = 1 });
                var wonderMsgs = await CollectUntilAsync<SC_FACTORY_MODIFY_PROGRESS_STATUS>(client);
                var claimedMask = wonderMsgs.OfType<SC_FACTORY_MODIFY_PROGRESS_STATUS>().Single()
                    .WonderMgr.ClaimedRewards;
                Assert.True((claimedMask & (1u << 1)) != 0u);

                await client.SendAsync(new CS_FACTORY_DECORATE_OBTAIN { ObtainId = decorateId });
                var decResp = await client.ExpectAsync<SC_FACTORY_MODIFY_DECORATE>();
                Assert.Contains(decorateId, decResp.GotObtainedIds);
                Assert.Contains(decResp.Decorates, d => d.Id == decorateId && d.GotCnt == 1);

                await client.SendAsync(new CS_FACTORY_SCOPE_OPTION_SET
                {
                    ScopeName = 1,
                    Options =
                    {
                        new CSD_FACTORY_SCOPE_OPTION { DisableBackPowerAutoStartup = true }
                    }
                });
                var scopeOptResp = await client.ExpectAsync<SC_FACTORY_SCOPE_OPTION_SYNC>();
                Assert.True(scopeOptResp.Options.Single().DisableBackPowerAutoStartup);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 401 });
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

                var reBpMgr = resync.OfType<SC_FACTORY_SYNC_BLUE_PRINT_MGR>().Single();
                var reBp1 = reBpMgr.BluePrintInfo.Single(b => b.BpParam.MyBpUid == bp1Uid);
                Assert.Equal("E2E BP1 Renamed", reBp1.Name);
                Assert.Equal("Updated Desc", reBp1.Desc);
                Assert.Equal(1, reBp1.UseCount);
                Assert.False(reBp1.IsNew);
                Assert.Equal(FACTORY_BP_REVIEW_STATUS.Approved, reBp1.ReviewStatus);
                Assert.DoesNotContain(reBpMgr.BluePrintInfo, b => b.BpParam.MyBpUid == bp2Uid);
                Assert.Contains(reBpMgr.GiftBluePrint, g => g.GiftBpParam.GiftBpKey.BpUid == giftBpUid);

                var reScopeOpt = resync.OfType<SC_FACTORY_SCOPE_OPTION_SYNC>().Single();
                Assert.True(reScopeOpt.Options.Single().DisableBackPowerAutoStartup);

                var reFacSync = resync.OfType<SC_FACTORY_SYNC>().Single();
                Assert.NotNull(reFacSync.Decorate);
                Assert.Contains(decorateId, reFacSync.Decorate.AlreadyObtainedIds);
                Assert.Contains(reFacSync.Decorate.Decorates, d => d.Id == decorateId && d.GotCnt == 1);
                Assert.NotNull(reFacSync.ProgressStatus.WonderMgr);
                Assert.True((reFacSync.ProgressStatus.WonderMgr.ClaimedRewards & (1u << 1)) != 0u);
                Assert.Equal(2, reFacSync.ProgressStatus.SewageTreatPlant[sewagePlantId].Level);

                var reScope = resync.OfType<SC_FACTORY_SYNC_SCOPE>().Single();
                Assert.Contains(reScope.TransportRoute.Routes,
                    r => r.ChapterId == "domain_2" && r.Index == 1 && r.ItemId == cropItemId && r.Status == 1 && r.Lossless);
                Assert.Contains(reScope.TransportRoute.Routes,
                    r => r.ChapterId == "domain_2" && r.Index == 0 && r.Status == 0 && r.ItemId == "");
                Assert.Contains(reScope.PanelStore.Goods, g => g.Id == panelStoreGoodId && g.State == 1);

                var reDomain2 = resync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
                var reSoilNode = Assert.Single(reDomain2.Nodes, n => n.NodeId == soilNodeId);
                Assert.Equal(35, reSoilNode.NodeType);
                Assert.True(reSoilNode.ComponentPos.ContainsKey(121));
                Assert.False(reSoilNode.ComponentPos.ContainsKey(35));
                var reSoilCom = Assert.Single(reSoilNode.Components, c => c.Soil is not null);
                Assert.Equal(40, reSoilCom.ComponentType);
                Assert.Equal(reSoilNode.ComponentPos[121], reSoilCom.ComponentId);

                var playerResp = await adminHttp.GetAsync($"/api/admin/players/{uid}");
                Assert.Equal(HttpStatusCode.OK, playerResp.StatusCode);
                using (var doc = JsonDocument.Parse(await playerResp.Content.ReadAsStringAsync()))
                {
                    var facEl = GetPropertyIgnoreCase(doc.RootElement, "factory");
                    Assert.True(GetPropertyIgnoreCase(facEl, "openAutoSoil").GetBoolean());
                    Assert.True(GetPropertyIgnoreCase(facEl, "onlySameSoil").GetBoolean());
                    var mgrEl = GetPropertyIgnoreCase(GetPropertyIgnoreCase(facEl, "soilMgrs"), soilMgrId);
                    Assert.Equal(2u, GetPropertyIgnoreCase(mgrEl, "level").GetUInt32());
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
    public async Task WorldEnergyPoint_Settlement_DomainDev_Prts_And_RestartPersistence()
    {
        var storeDir = TestPaths.CreateTempDir("wep_stm_dom_prts_e2e");
        const string uid = "wepst01";
        const string wepGroupId = "world_energy_point_group01";
        const string settlementId = "stm_hongs_1";
        const string tradeItemId = "item_bottled_rec_hp_4";
        const string domainId = "domain_1";

        try
        {
            string selectedTerm;
            string officerCharStr;
            string prtsCollectKey;
            int prtsCollectBit;
            string prtsTerminalKey;
            int prtsTerminalBit;
            string prtsRichKey;
            int prtsRichBit;
            string prtsInvestigateKey;
            int prtsInvestigateBit;
            long remainMoneyAfterSell;
            string readVersion;

            // --- Phase 1: WEP, Settlement, DomainDev & PRTS (11 handlers) ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var assets = app.Services.GetRequiredService<AssetManager>();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                (selectedTerm, _) = PickStrIdNumKey(assets, "weapon_gem_term_id", positiveOnly: true);
                (prtsCollectKey, prtsCollectBit) = PickStrIdNumKey(assets, "prts_collect_id");
                (prtsTerminalKey, prtsTerminalBit) = PickStrIdNumKey(assets, "prts_terminal_content_id");
                (prtsRichKey, prtsRichBit) = PickStrIdNumKey(assets, "prts_first_lv_id");
                (prtsInvestigateKey, prtsInvestigateBit) = PickStrIdNumKey(assets, "prts_investigate_id");

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var charBag = initialSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                Assert.NotEmpty(charBag.CharInfo);
                officerCharStr = charBag.CharInfo[0].Templateid;
                Assert.False(string.IsNullOrEmpty(officerCharStr));

                // World Energy Point (3): SET_TERMS -> REQ_GROUP_REWARD -> ABANDON_GROUP_REWARD.
                await client.SendAsync(new CS_WORLD_ENERGY_POINT_SET_TERMS
                {
                    GameGroupId = wepGroupId,
                    Terms = { selectedTerm }
                });
                var setTermsResp = await client.ExpectAsync<SC_GAME_MECHANICS_MODIFY_GROUP_RECORDS>();
                var termsRec = setTermsResp.GameGroupRecords.Single(r => r.GameGroupId == wepGroupId);
                Assert.Contains(selectedTerm, termsRec.WorldEnergyPoint.SelectTerms);

                await client.SendAsync(new CS_WORLD_ENERGY_POINT_REQ_GROUP_REWARD
                {
                    GameGroupId = wepGroupId,
                    RewardMultiplier = 1,
                    WithoutStaminaReward = false,
                    UseTerms = true
                });
                var wepRewardMsgs = await CollectUntilAsync<SC_GAME_MECHANICS_MODIFY_GROUP_RECORDS>(client);
                var wepResp = wepRewardMsgs.OfType<SC_WORLD_ENERGY_POINT_REQ_GROUP_REWARD>().Single();
                Assert.StartsWith("world_energy_point01_", wepResp.GameId, StringComparison.Ordinal);
                Assert.Contains(
                    wepRewardMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>(),
                    m => m.Depot.TryGetValue(2, out var gemDepot) && gemDepot.InstList.Any(g => g.Inst?.Gem is not null));
                var rewardedRec = wepRewardMsgs.OfType<SC_GAME_MECHANICS_MODIFY_GROUP_RECORDS>().Single()
                    .GameGroupRecords.Single(r => r.GameGroupId == wepGroupId);
                Assert.Contains(1, rewardedRec.RewardedTypeList);

                await client.SendAsync(new CS_WORLD_ENERGY_POINT_ABANDON_GROUP_REWARD
                {
                    GameGroupId = wepGroupId
                });
                var abandonResp = await client.ExpectAsync<SC_GAME_MECHANICS_MODIFY_GROUP_RECORDS>();
                var abandonedRec = abandonResp.GameGroupRecords.Single(r => r.GameGroupId == wepGroupId);
                Assert.Equal("", abandonedRec.WorldEnergyPoint.UnreceivedRewardGameId);
                Assert.Contains(selectedTerm, abandonedRec.WorldEnergyPoint.SelectTerms);

                // Settlement (2): SET_OFFICER -> SELL_ITEM (granting real trade item).
                await ExecAdminGmAsync(adminHttp, uid, $"give {tradeItemId} 5");
                await DrainWithPingBarrierAsync(client);

                await client.SendAsync(new CS_SETTLEMENT_SET_OFFICER
                {
                    SettlementId = settlementId,
                    OfficerTemplateId = officerCharStr
                });
                var officerMsgs = await CollectUntilAsync<SC_SETTLEMENT_SYNC_MODIFY>(client);
                var officerResp = officerMsgs.OfType<SC_SETTLEMENT_SET_OFFICER>().Single();
                Assert.Equal(settlementId, officerResp.SettlementId);
                Assert.Equal(officerCharStr, officerResp.OfficerTemplateId);
                var officerStm = officerMsgs.OfType<SC_SETTLEMENT_SYNC_MODIFY>().Single()
                    .SettlementsModify.Single(s => s.SettlementId == settlementId);
                Assert.Equal(officerCharStr, officerStm.OfficerCharTemplateId);

                await client.SendAsync(new CS_SETTLEMENT_SELL_ITEM
                {
                    SettlementId = settlementId,
                    ItemId = tradeItemId,
                    Count = 5
                });
                var sellMsgs = await CollectUntilAsync<SC_SETTLEMENT_REMAIN_MONEY_SYNC>(client);
                var sellResp = sellMsgs.OfType<SC_SETTLEMENT_SELL_ITEM>().Single();
                Assert.Equal(settlementId, sellResp.SettlementId);
                Assert.Equal(tradeItemId, sellResp.SellItemId);
                Assert.Equal(5, sellResp.ExpectSellCount);
                Assert.Equal(5, sellResp.RealSellCount);
                Assert.True(sellResp.RewardBase.Count > 0);
                var sellStm = sellMsgs.OfType<SC_SETTLEMENT_SYNC_MODIFY>().Single()
                    .SettlementsModify.Single(s => s.SettlementId == settlementId);
                Assert.True(sellStm.Exp > 0);
                remainMoneyAfterSell = sellMsgs.OfType<SC_SETTLEMENT_REMAIN_MONEY_SYNC>().Single()
                    .RemainMoney[settlementId];
                Assert.True(remainMoneyAfterSell < 999_999L);

                // DomainDev (2): READ_VERSION_INFO -> TAKE_REWARD (level 3).
                await client.SendAsync(new CS_DOMAIN_DEVELOPMENT_READ_VERSION_INFO { ChapterId = domainId });
                var verResp = await client.ExpectAsync<SC_DOMAIN_DEVELOPMENT_READ_VERSION_INFO_MODIFY>();
                var verEntry = verResp.Data.Single(d => d.ChapterId == domainId);
                readVersion = verEntry.Version;
                Assert.False(string.IsNullOrEmpty(readVersion));

                await client.SendAsync(new CS_DOMAIN_DEVELOPMENT_TAKE_REWARD
                {
                    ChapterId = domainId,
                    RewardedLevel = 3
                });
                var devRewMsgs = await CollectUntilAsync<SC_DOMAIN_DEVELOPMENT_REWARDED_LEVEL_MODIFY>(client);
                var devRewResp = devRewMsgs.OfType<SC_DOMAIN_DEVELOPMENT_REWARDED_LEVEL_MODIFY>().Single();
                Assert.Equal(domainId, devRewResp.ChapterId);
                Assert.Equal(3UL, devRewResp.RewardedLevel);

                // PRTS (4): all 4 handlers verify SC_BITSET_REMOVE / SC_BITSET_ADD.
                await client.SendAsync(new CS_PRTS_MARK_READ { PrtsId = prtsCollectKey });
                var prtsReadMsgs = await CollectUntilAsync<SC_BITSET_ADD>(client);
                var prtsRem = prtsReadMsgs.OfType<SC_BITSET_REMOVE>().Single();
                Assert.Equal(9, prtsRem.Type);
                Assert.Contains((uint)prtsCollectBit, prtsRem.Value);
                var prtsAdd = prtsReadMsgs.OfType<SC_BITSET_ADD>().Single();
                Assert.Equal(8, prtsAdd.Type);
                Assert.Contains((uint)prtsCollectBit, prtsAdd.Value);

                await client.SendAsync(new CS_PRTS_MARK_TERMINAL_READ { TerminalContentId = prtsTerminalKey });
                var termAdd = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(11, termAdd.Type);
                Assert.Contains((uint)prtsTerminalBit, termAdd.Value);

                await client.SendAsync(new CS_PRTS_RICH_CONTENT_READ { Id = prtsRichKey });
                var richAdd = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(10, richAdd.Type);
                Assert.Contains((uint)prtsRichBit, richAdd.Value);

                await client.SendAsync(new CS_PRTS_FINISH_INVESTIGATE { Id = prtsInvestigateKey });
                var invAdd = await client.ExpectAsync<SC_BITSET_ADD>();
                Assert.Equal(34, invAdd.Type);
                Assert.Contains((uint)prtsInvestigateBit, invAdd.Value);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 402 });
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

                var reGmSync = resync.OfType<SC_GAME_MECHANICS_SYNC>().Single();
                var reWepRec = reGmSync.GameGroupRecords.Single(r => r.GameGroupId == wepGroupId);
                Assert.Contains(selectedTerm, reWepRec.WorldEnergyPoint.SelectTerms);
                Assert.Contains(1, reWepRec.RewardedTypeList);
                Assert.Equal("", reWepRec.WorldEnergyPoint.UnreceivedRewardGameId);

                var reStmSync = resync.OfType<SC_SETTLEMENT_SYNC_ALL>().Single();
                var reStm = reStmSync.Settlements.Single(s => s.SettlementId == settlementId);
                Assert.Equal(officerCharStr, reStm.OfficerCharTemplateId);
                Assert.True(reStm.Exp > 0);
                Assert.Equal(remainMoneyAfterSell, reStm.RemainMoney);

                var reDomSync = resync.OfType<SC_DOMAIN_DEVELOPMENT_SYSTEM_SYNC>().Single();
                var reDom = reDomSync.Domains.Single(d => d.ChapterId == domainId);
                Assert.Equal(3UL, reDom.DevDegree.RewardedLevel);
                Assert.Equal(readVersion, reDom.Version);

                var reBitset = resync.OfType<SC_SYNC_ALL_BITSET>().Single();
                Assert.True(HasBit(reBitset, 8, prtsCollectBit));
                Assert.True(HasBit(reBitset, 11, prtsTerminalBit));
                Assert.True(HasBit(reBitset, 10, prtsRichBit));
                Assert.True(HasBit(reBitset, 34, prtsInvestigateBit));

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task CharBag_Shop_ItemBag_And_ProfileQoL_Achieve_CheckIn_AdventureBook_Birthday_And_RestartPersistence()
    {
        var storeDir = TestPaths.CreateTempDir("char_shop_bag_profile_e2e");
        const string uid = "qolall01";
        const string filledBottleId = "item_fbottle_iron_acid";
        const string emptyBottleId = "item_iron_bottle";
        const string potentialUpItemId = "item_charpotentialup_chr_0002_endminm";
        const string checkInActivityId = "activity_checkin_1";
        const string calendarActivityId = "activity_calendar_e2e";
        const string shopGroupId = "domainshop_map01";
        const string shopChannelId = "domainshop_channel_map01_1";
        const string shopId = "domainshop_page_com_map01";
        const string goodsId = "domainshop_goods_map01_1001";

        try
        {
            ulong char0ObjId;
            ulong char1ObjId;
            int char0TmplId;

            // --- Phase 1: CharBag (6) + Shop (4) + ItemBag (7) + Profile QoL (10) = 27 handlers ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var charBag = initialSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                Assert.True(charBag.CharInfo.Count >= 2);
                char0ObjId = charBag.CharInfo[0].Objid;
                char1ObjId = charBag.CharInfo[1].Objid;
                var assets = app.Services.GetRequiredService<AssetManager>();
                Assert.True(assets.CharStrToNum.TryGetValue(charBag.CharInfo[0].Templateid, out char0TmplId));

                // Seed bag grid bottle, lost-and-found, factory depot bottles, and adventure book stage/tasks.
                var saveNode = await ExportPlayerJsonAsync(adminHttp, uid);
                var itemBagNode = saveNode["itemBag"]!.AsObject();
                var bagGridsNode = itemBagNode["bagGrids"]!.AsObject();
                bagGridsNode["0"] = new JsonObject
                {
                    ["gridIndex"] = 0,
                    ["id"] = filledBottleId,
                    ["count"] = 5
                };
                var lostNode = itemBagNode["lostAndFoundItems"]!.AsObject();
                lostNode[emptyBottleId] = 3;
                var facDepotNode = itemBagNode["factoryDepot"]!.AsObject();
                var d2Depot = facDepotNode["domain_2"]?.AsObject() ?? new JsonObject();
                facDepotNode["domain_2"] = d2Depot;
                d2Depot[filledBottleId] = 4;
                d2Depot[emptyBottleId] = 6;

                var advNode = saveNode["adventure"]!.AsObject();
                advNode["adventureBookStage"] = 1;
                advNode["dailyActivation"] = 0;
                advNode["dailyActivationGatheredRewardIds"] = new JsonArray();
                advNode["tasks"] = new JsonObject
                {
                    ["daily_001"] = new JsonObject { ["taskId"] = "daily_001", ["progress"] = 1, ["state"] = 1 },
                    ["daily_002"] = new JsonObject { ["taskId"] = "daily_002", ["progress"] = 1, ["state"] = 1 },
                    ["ab_01_01"] = new JsonObject { ["taskId"] = "ab_01_01", ["progress"] = 1, ["state"] = 1 }
                };
                await ImportPlayerJsonAsync(adminHttp, uid, saveNode);
                await DrainWithPingBarrierAsync(client);

                // CharBag (6)
                await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_COMBO_SKILL_ORDER
                {
                    TeamIndex = 0,
                    ComboSkillOrder = { char1ObjId, char0ObjId },
                    ScopeName = 1
                });
                var comboResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM_COMBO_SKILL_ORDER>();
                Assert.Equal(0, comboResp.TeamIndex);
                Assert.Equal(new[] { char1ObjId, char0ObjId }, comboResp.ComboSkillOrder.ToArray());

                await client.SendAsync(new CS_CHAR_BAG_RELEASE_NPC_TEAMMATES_FROM_AI_CONTROL
                {
                    DungeonId = "dung_e2e_probe",
                    EnvType = 0,
                    EnvId = ""
                });
                var npcResp = await client.ExpectAsync<SC_CHAR_BAG_SET_NPC_TEAMMATES>();
                Assert.Equal(CHAR_BAG_TEAM_TYPE.Main, npcResp.TeamType);

                await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_RECORD
                {
                    RecordType = 1,
                    CharTeam = { char0ObjId, char1ObjId },
                    LeaderId = char0ObjId
                });
                var recResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM_RECORD>();
                Assert.Equal(1, recResp.RecordType);
                Assert.Equal(char0ObjId, recResp.LeaderId);
                Assert.Equal(new[] { char0ObjId, char1ObjId }, recResp.CharTeam.ToArray());

                await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_RECORD_COMBO_SKILL_ORDER
                {
                    RecordType = 1,
                    ComboSkillOrder = { char1ObjId, char0ObjId }
                });
                var recComboResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM_RECORD_COMBO_SKILL_ORDER>();
                Assert.Equal(1, recComboResp.RecordType);
                Assert.Equal(new[] { char1ObjId, char0ObjId }, recComboResp.ComboSkillOrder.ToArray());

                await client.SendAsync(new CS_CHAR_BAG_SET_CULTIVATE_PLAN
                {
                    CharTemplateId = char0TmplId,
                    PlanId = 3
                });
                var planResp = await client.ExpectAsync<SC_CHAR_BAG_SET_CULTIVATE_PLAN>();
                Assert.Equal(char0TmplId, planResp.CharTemplateId);
                Assert.Equal(3, planResp.PlanId);

                await client.SendAsync(new CS_CHAR_BAG_SET_PRIORITY_LIST
                {
                    IsRemove = false,
                    CharTemplateId = char0TmplId
                });
                var prioResp = await client.ExpectAsync<SC_CHAR_BAG_SET_PRIORITY_LIST>();
                Assert.False(prioResp.IsRemove);
                Assert.Equal(char0TmplId, prioResp.CharTemplateId);

                // Shop (4)
                await client.SendAsync(new CS_SHOP_DOMAIN_CHANNEL_LEVEL_UP
                {
                    ShopGroupId = shopGroupId,
                    ChannelId = shopChannelId,
                    TargetLevel = 3
                });
                var chanResp = await client.ExpectAsync<SC_SHOP_DOMAIN_CHANNEL_LEVEL_UP>();
                Assert.Equal(shopGroupId, chanResp.ShopGroupId);
                Assert.Equal(shopChannelId, chanResp.ChannelId);
                Assert.Equal(3, chanResp.TargetLevel);

                await ExecAdminGmAsync(adminHttp, uid, $"give {potentialUpItemId} 2");
                await DrainWithPingBarrierAsync(client);

                await client.SendAsync(new CS_SHOP_SWAP_CHAR_POTENTIAL_UP
                {
                    PuItems = { new ITEM_BUNDLE { Id = potentialUpItemId, Count = 2 } }
                });
                var swapMsgs = await CollectUntilAsync<SC_SHOP_SWAP_CHAR_POTENTIAL_UP>(client);
                Assert.Contains(
                    swapMsgs.OfType<SC_WALLET_SYNC_MONEY>(),
                    w => w.Id == "item_gachabyproducts_potentialticket" && w.OpAmount == 20);

                await client.SendAsync(new CS_SHOP_QUERY_FRIEND_GOODS_PRICE
                {
                    ShopId = shopId,
                    GoodsId = goodsId,
                    RoleIds = { 1234UL }
                });
                var priceResp = await client.ExpectAsync<SC_SHOP_QUERY_FRIEND_GOODS_PRICE>();
                Assert.Equal(50_000, priceResp.HisPrice.Single().Price[0]);

                await client.SendAsync(new CS_SHOP_QUERY_FRIEND_SHOP
                {
                    FriendRoleId = 1234UL,
                    ShopIds = { shopId }
                });
                var friendShopResp = await client.ExpectAsync<SC_SHOP_QUERY_FRIEND_SHOP>();
                Assert.Equal(1234UL, friendShopResp.FriendRoleId);
                Assert.NotEmpty(friendShopResp.ShopGoods[shopId].Discounts);

                // ItemBag (7)
                await client.SendAsync(new CS_ITEM_BAG_DESTROY_IN_FACTORY_DEPOT
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    Items = { [emptyBottleId] = 2 }
                });
                var destroyMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                Assert.Equal(4, destroyMod.FactoryDepot["domain_2"].Items[emptyBottleId]);

                await client.SendAsync(new CS_ITEM_BAG_DUMP_BOTTLE_IN_FACTORY_DEPOT
                {
                    ScopeName = 1,
                    ChapterId = "domain_2",
                    ItemId = filledBottleId,
                    Count = 2
                });
                var dumpFac1 = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                var dumpFac2 = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                Assert.Equal(2, dumpFac1.FactoryDepot["domain_2"].Items[filledBottleId]);
                Assert.Equal(6, dumpFac2.FactoryDepot["domain_2"].Items[emptyBottleId]);

                await client.SendAsync(new CS_ITEM_BAG_DUMP_BOTTLE_IN_BAG
                {
                    ScopeName = 1,
                    GridIndex = 0,
                    Count = 2
                });
                var dumpBagMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                Assert.Equal(3, dumpBagMod.Bag.Grids.Single(g => g.GridIndex == 0).Count);
                Assert.Contains(dumpBagMod.Bag.Grids, g => g.Id == emptyBottleId && g.Count == 2);

                await client.SendAsync(new CS_ITEM_BAG_TAKEOUT_LOST_AND_FOUND { All = true });
                var lfMsgs = await CollectUntilAsync<SC_ITEM_BAG_TAKEOUT_LOST_AND_FOUND>(client);
                Assert.False(lfMsgs.OfType<SC_ITEM_BAG_TAKEOUT_LOST_AND_FOUND>().Single().NothingGot);
                Assert.Equal(0, lfMsgs.OfType<SC_ITEM_BAG_COMMON_MODIFY>().Single().LostAndFound.Items[emptyBottleId]);
                var bottleCountAfterTakeout = lfMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>().Single()
                    .Depot[4].Items[emptyBottleId];
                Assert.True(bottleCountAfterTakeout >= 3);

                await client.SendAsync(new CS_ITEM_BAG_SET_BATCH_MOVE_FLAG
                {
                    ScopeName = 1,
                    BatchMoveFlag = 42L
                });
                var batchFlagMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                Assert.Equal(42L, batchFlagMod.Assistant.BatchMoveFlag);

                await client.SendAsync(new CS_ITEM_BAG_SPRAY_TO_BUILDING
                {
                    ScopeName = 1,
                    ItemId = emptyBottleId,
                    BulletWaste = 2
                });
                var sprayMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                Assert.Equal(bottleCountAfterTakeout - 2, sprayMod.Depot[4].Items[emptyBottleId]);

                await client.SendAsync(new CS_ITEM_BAG_LT_ITEMS_EXPIRE_CONFIRM_REQ
                {
                    RecordIdList = { 77, 88 }
                });
                var expireResp = await client.ExpectAsync<SC_ITEM_BAG_LT_ITEMS_EXPIRE_CONFIRM_RSP>();
                Assert.Equal(new[] { 77, 88 }, expireResp.RecordIdList.ToArray());

                // Profile QoL (10): Achieve, CheckIn, Calendar, Milestone, Tasks, Activation, BookStage, Birthday
                await client.SendAsync(new CS_ACHIEVE_DISPLAY_INFO_CHANGE
                {
                    Display = { [1] = 57 },
                    DisplayDepot = { 57, 61 }
                });
                await client.ExpectAsync<SC_ACHIEVE_DISPLAY_INFO_CHANGE>();

                await client.SendAsync(new CS_DAILY_CHECKIN
                {
                    Id = checkInActivityId,
                    Days = { 1u }
                });
                var dailyCiMsgs = await CollectUntilAsync<SC_DAILY_CHECKIN>(client);
                Assert.Contains(1u, dailyCiMsgs.OfType<SC_DAILY_CHECKIN>().Single().Days);

                await client.SendAsync(new CS_CALENDAR_CHECKIN { Id = calendarActivityId });
                var calCiMsgs = await CollectUntilAsync<SC_CALENDAR_CHECKIN>(client);
                Assert.Equal(calendarActivityId, calCiMsgs.OfType<SC_CALENDAR_CHECKIN>().Single().Id);

                await client.SendAsync(new CS_TAKE_ACTIVITY_MILESTONE_REWARD
                {
                    ActivityId = checkInActivityId,
                    MilestoneId = "ms_1"
                });
                var msMsgs = await CollectUntilAsync<SC_TAKE_ACTIVITY_MILESTONE_REWARD>(client);
                Assert.Contains("ms_1", msMsgs.OfType<SC_TAKE_ACTIVITY_MILESTONE_REWARD>().Single().TakenMilestoneIdList);

                await client.SendAsync(new CS_TAKE_ADVENTURE_TASK_REWARD { TaskId = "daily_001" });
                var task1Msgs = await CollectUntilAsync<SC_DAILY_ACTIVATION_MODIFY>(client);
                Assert.Contains(task1Msgs.OfType<SC_ADVENTURE_TASK_MODIFY>().Single().Tasks,
                    t => t.TaskId == "daily_001" && t.State == 3);
                Assert.True(task1Msgs.OfType<SC_DAILY_ACTIVATION_MODIFY>().Single().DailyActivation >= 20);

                await client.SendAsync(new CS_TAKE_ALL_ADVENTURE_TASK_REWARD { TaskType = 0 });
                var taskAllMsgs = await CollectUntilAsync<SC_DAILY_ACTIVATION_MODIFY>(client);
                var modifiedAllTasks = taskAllMsgs.OfType<SC_ADVENTURE_TASK_MODIFY>().Single().Tasks;
                Assert.Contains(modifiedAllTasks, t => t.TaskId == "daily_002" && t.State == 3);
                Assert.Contains(modifiedAllTasks, t => t.TaskId == "ab_01_01" && t.State == 3);

                await client.SendAsync(new CS_TAKE_ALL_ACTIVATION_REWARD());
                var actMsgs = await CollectUntilAsync<SC_DAILY_ACTIVATION_MODIFY>(client);
                Assert.Contains(1, actMsgs.OfType<SC_DAILY_ACTIVATION_MODIFY>().Single().DailyActivationGatheredRewardIds);

                await client.SendAsync(new CS_TAKE_ADVENTURE_BOOK_STAGE_REWARD { AdventureBookStage = 1 });
                var bookMsgs = await CollectUntilAsync<SC_ADVENTURE_BOOK_STAGE_MODIFY>(client);
                Assert.Equal(2, bookMsgs.OfType<SC_ADVENTURE_BOOK_STAGE_MODIFY>().Single().AdventureBookStage);

                await client.SendAsync(new CS_BIRTHDAY_SET_REQ { MonthOfBirthday = 7, DayOfBirthday = 19 });
                var bdayMsgs = await CollectUntilAsync<SC_BIRTHDAY_MODIFY_SYNC>(client);
                var bdayMod = bdayMsgs.OfType<SC_BIRTHDAY_MODIFY_SYNC>().Single();
                Assert.Equal(7, bdayMod.MonthOfBirthday);
                Assert.Equal(19, bdayMod.DayOfBirthday);

                await client.SendAsync(new CS_BIRTHDAY_SET_VISIBILITY_REQ { IsVisible = false });
                var bdayVisMsgs = await CollectUntilAsync<SC_BIRTHDAY_VISIBILITY_MODIFY_SYNC>(client);
                Assert.False(bdayVisMsgs.OfType<SC_BIRTHDAY_VISIBILITY_MODIFY_SYNC>().Single().IsVisible);

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 403 });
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

                var reCultivate = resync.OfType<SC_SYNC_CHAR_CULTIVATE_INFOS>().Single();
                Assert.Equal(3, reCultivate.CharPlans[char0TmplId]);
                Assert.Contains(char0TmplId, reCultivate.CharPriorityList);

                var reCharBag = resync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                Assert.Equal(new[] { char1ObjId, char0ObjId }, reCharBag.TeamInfo[0].ComboSkillOrder.ToArray());
                var reTeamRec = reCharBag.TeamRecords[1];
                Assert.Equal(char0ObjId, reTeamRec.Leaderid);
                Assert.Equal(new[] { char0ObjId, char1ObjId }, reTeamRec.CharTeam.ToArray());
                Assert.Equal(new[] { char1ObjId, char0ObjId }, reTeamRec.ComboSkillOrder.ToArray());

                var reBagSync = resync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
                Assert.Equal(42L, reBagSync.Assistant.BatchMoveFlag);

                var reShop = resync.OfType<SC_SHOP_SYNC>().Single();
                Assert.Contains(reShop.ShopGroupData.DomainChannels,
                    dc => dc.DomainId == "domainshop_map01" && dc.Channels.TryGetValue(shopChannelId, out var lv) && lv == 3);

                var reAchieve = resync.OfType<SC_ACHIEVE_SYNC>().Single();
                Assert.Equal(57, reAchieve.AchieveDisplayInfo.Display[1]);
                Assert.Contains(57, reAchieve.AchieveDisplayInfo.DisplayDepot);
                Assert.Contains(61, reAchieve.AchieveDisplayInfo.DisplayDepot);

                var reBirthday = resync.OfType<SC_BIRTHDAY_SYNC>().Single();
                Assert.Equal(7, reBirthday.MonthOfBirthday);
                Assert.Equal(19, reBirthday.DayOfBirthday);
                Assert.False(reBirthday.IsVisible);

                var reActivity = resync.OfType<SC_ACTIVITY_SYNC>().Single();
                var reCheckIn = reActivity.Info.Single(i => i.Id == checkInActivityId);
                Assert.Contains(1UL, reCheckIn.Data.Checkin.RewardDays);
                Assert.Contains("ms_1", reCheckIn.Milestone.TakenMilestoneIdSet);
                var reCalendar = reActivity.Info.Single(i => i.Id == calendarActivityId);
                Assert.Equal(1, reCalendar.Data.CalendarCheckin.RewardCnt);

                var reBook = resync.OfType<SC_ADVENTURE_BOOK_SYNC>().Single();
                Assert.Equal(2, reBook.AdventureBookStage);
                Assert.Contains(1, reBook.DailyActivationGatheredRewardIds);
                Assert.Contains(reBook.Tasks, t => t.TaskId == "daily_001" && t.State == 3);
                Assert.Contains(reBook.Tasks, t => t.TaskId == "ab_01_01" && t.State == 3);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task Admin_LiveImport_CopySaveDataIntoLive_CopiesAllNewSystemsAndPersists()
    {
        var storeDir = TestPaths.CreateTempDir("admin_live_import_e2e");
        const string uid = "liveimp01";
        const string importedTrackId = "track_imported_e2e";
        const ulong importedMailId = 500UL;
        const string importedMailTitle = "Imported Live Mail";

        try
        {
            // --- Phase 1: Mutate online player, import modified JSON while ONLINE, flush & stop ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort1}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // Mutate all 6 new sections before exporting.
                await client.SendAsync(new CS_SPACESHIP_SHOWCASE_MODIFY { ShowcaseId = 1, ItemId = 11 });
                await client.ExpectAsync<SC_SPACESHIP_SHOWCASE_MODIFY>();
                await client.SendAsync(new CS_SPACESHIP_GUEST_ROOM_SET_PLAYING_MUSIC { MusicItemId = "item_music_before" });
                await client.ExpectAsync<SC_SPACESHIP_GUEST_ROOM_MUSIC_PLAYER_MODIFY>();

                await client.SendAsync(new CS_SCENE_SET_TRACK_POINT
                {
                    TrackPoint = new SCENE_TRACK_POINT { InstId = "track_before_import" }
                });
                await client.ExpectAsync<SC_SCENE_SET_TRACK_POINT>();

                await client.SendAsync(new CS_RED_DOT_READ_FORMULA { FormulaIds = { 101u } });
                await client.SendAsync(new CS_BP_BUY_LEVEL { TargetLevel = 3 });
                await CollectUntilAsync<SC_BP_BUY_LEVEL>(client);

                await client.SendAsync(new CS_BIRTHDAY_SET_REQ { MonthOfBirthday = 1, DayOfBirthday = 2 });
                await CollectUntilAsync<SC_BIRTHDAY_MODIFY_SYNC>(client);

                await DrainWithPingBarrierAsync(client);

                // Export current JSON and modify ALL 6 new sections.
                var saveNode = await ExportPlayerJsonAsync(adminHttp, uid);
                var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                saveNode["spaceship"]!["showcaseInfo"] = new JsonObject
                {
                    ["1"] = 99,
                    ["2"] = 77
                };
                saveNode["worldPois"]!["trackPointInstId"] = importedTrackId;

                var mailNode = saveNode["mail"]!.AsObject();
                var mailsArr = mailNode["mails"]!.AsArray();
                mailsArr.Add(new JsonObject
                {
                    ["mailId"] = importedMailId,
                    ["mailType"] = 0,
                    ["mailSubType"] = 0,
                    ["title"] = importedMailTitle,
                    ["content"] = "Injected via online import.",
                    ["senderName"] = "Admin Import",
                    ["sendTime"] = nowSec,
                    ["expireTime"] = nowSec + 86_400L,
                    ["attachments"] = new JsonArray
                    {
                        new JsonObject { ["itemId"] = "item_diamond", ["count"] = 50 }
                    }
                });
                mailNode["nextMailId"] = importedMailId + 1;

                saveNode["redDot"]!["readFormulas"] = new JsonArray(901, 902);
                saveNode["battlePass"]!["curLevel"] = 42;

                var profileExtras = saveNode["profileExtras"]!.AsObject();
                profileExtras["birthdayMonth"] = 10;
                profileExtras["birthdayDay"] = 24;
                profileExtras["birthdayVisible"] = false;

                // Import while player is ONLINE.
                var importResp = await ImportPlayerJsonAsync(adminHttp, uid, saveNode);
                Assert.True(GetPropertyIgnoreCase(importResp, "ok").GetBoolean());
                Assert.True(GetPropertyIgnoreCase(importResp, "syncedLive").GetBoolean());

                await DrainWithPingBarrierAsync(client);

                // Confirm the live session itself reflects all 6 imported sections before flush.
                var liveResp = await adminHttp.GetAsync($"/api/admin/players/{uid}");
                Assert.Equal(HttpStatusCode.OK, liveResp.StatusCode);
                using (var doc = JsonDocument.Parse(await liveResp.Content.ReadAsStringAsync()))
                {
                    var root = doc.RootElement;
                    Assert.Equal(99, GetPropertyIgnoreCase(GetPropertyIgnoreCase(GetPropertyIgnoreCase(root, "spaceship"), "showcaseInfo"), "1").GetInt32());
                    Assert.Equal(importedTrackId, GetPropertyIgnoreCase(GetPropertyIgnoreCase(root, "worldPois"), "trackPointInstId").GetString());
                    var rdFormulas = GetPropertyIgnoreCase(GetPropertyIgnoreCase(root, "redDot"), "readFormulas")
                        .EnumerateArray().Select(e => e.GetUInt32()).ToList();
                    Assert.Contains(901u, rdFormulas);
                    Assert.Contains(902u, rdFormulas);
                    Assert.Equal(42, GetPropertyIgnoreCase(GetPropertyIgnoreCase(root, "battlePass"), "curLevel").GetInt32());
                    var pe = GetPropertyIgnoreCase(root, "profileExtras");
                    Assert.Equal(10, GetPropertyIgnoreCase(pe, "birthdayMonth").GetInt32());
                    Assert.Equal(24, GetPropertyIgnoreCase(pe, "birthdayDay").GetInt32());
                    Assert.False(GetPropertyIgnoreCase(pe, "birthdayVisible").GetBoolean());
                }

                // Flush liveCtx.Player to disk — fails persistence if CopySaveDataIntoLive missed any section.
                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 404 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
                await app.StopAsync();
            }

            // --- Phase 2: Restart server and verify all 6 imported sections persisted ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();
                using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort2}") };

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client.LoginAndCollectInitialSyncAsync(uid);

                var reShip = resync.OfType<SC_SPACESHIP_SYNC>().Single();
                Assert.Equal(99, reShip.ShowcaseInfo[1]);
                Assert.Equal(77, reShip.ShowcaseInfo[2]);

                var reMarks = resync.OfType<SC_SCENE_MAP_MARK_SYNC>().Single();
                Assert.Equal(importedTrackId, reMarks.TrackPoint.InstId);

                var reMailSync = resync.OfType<SC_SYNC_ALL_MAIL>().Single();
                Assert.Contains(importedMailId, reMailSync.MailIdList);
                await client.SendAsync(new CS_GET_MAIL { MailIdList = { importedMailId } });
                var reMailDetail = await client.ExpectAsync<SC_GET_MAIL>();
                Assert.Equal(importedMailTitle, reMailDetail.MailList.Single(m => m.MailId == importedMailId).MailContent.Title);

                var reBp = resync.OfType<SC_BP_SYNC_ALL>().Single();
                Assert.Equal(42, reBp.LevelData.CurLevel);

                var reBirthday = resync.OfType<SC_BIRTHDAY_SYNC>().Single();
                Assert.Equal(10, reBirthday.MonthOfBirthday);
                Assert.Equal(24, reBirthday.DayOfBirthday);
                Assert.False(reBirthday.IsVisible);

                var afterRestartResp = await adminHttp.GetAsync($"/api/admin/players/{uid}");
                Assert.Equal(HttpStatusCode.OK, afterRestartResp.StatusCode);
                using (var doc = JsonDocument.Parse(await afterRestartResp.Content.ReadAsStringAsync()))
                {
                    var rdFormulas = GetPropertyIgnoreCase(GetPropertyIgnoreCase(doc.RootElement, "redDot"), "readFormulas")
                        .EnumerateArray().Select(e => e.GetUInt32()).ToList();
                    Assert.Contains(901u, rdFormulas);
                    Assert.Contains(902u, rdFormulas);
                }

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

    private static async Task<JsonElement> ImportPlayerJsonAsync(HttpClient adminHttp, string uid, JsonObject payload)
    {
        var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        var resp = await adminHttp.PostAsync($"/api/admin/players/{uid}/import", content);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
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

    [Fact]
    public async Task LoginSync_ActivityTypes_ShopGroupIds_BirthdayOrder_AndLoginMetadata()
    {
        var storeDir = TestPaths.CreateTempDir("login_sync_contract_e2e");
        const string uid = "loginsync01";
        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            Assert.True(assets.Extracted.Activities.Count >= 100);
            Assert.Equal(2, assets.Extracted.Activities["activity_checkin_1"].Type);
            Assert.Equal(28, assets.Extracted.Activities["activity_pristine_access_v1d2"].Type);
            Assert.Equal(42, assets.Extracted.Activities["activity_v1d4_01_returnback_new_1"].Type);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);

            // 1. SC_LOGIN carries CN ServerAreaType=1, non-empty BranchVersion, and numeric RoleId.
            var login = sync.OfType<SC_LOGIN>().Single();
            Assert.Equal(1, login.ServerAreaType);
            Assert.False(string.IsNullOrWhiteSpace(login.BranchVersion));
            Assert.True(ulong.TryParse(login.RoleId, out var loginRoleId) && loginRoleId > 0);

            // 2. SC_FRIEND_PERSONAL_DATA_SYNC arrives strictly before SC_BIRTHDAY_SYNC.
            var friendSyncIdx = sync.FindIndex(m => m is SC_FRIEND_PERSONAL_DATA_SYNC);
            var birthdaySyncIdx = sync.FindIndex(m => m is SC_BIRTHDAY_SYNC);
            Assert.True(friendSyncIdx >= 0, "Expected SC_FRIEND_PERSONAL_DATA_SYNC in initial sync.");
            Assert.True(birthdaySyncIdx > friendSyncIdx,
                $"Expected SC_BIRTHDAY_SYNC (idx={birthdaySyncIdx}) after SC_FRIEND_PERSONAL_DATA_SYNC (idx={friendSyncIdx}).");

            // 3. Every SCD_SHOP_DOMAIN_CHANNEL uses a ShopGroupDomainTable key as DomainId.
            var shopSync = sync.OfType<SC_SHOP_SYNC>().Single();
            Assert.NotEmpty(shopSync.ShopGroupData.DomainChannels);
            Assert.All(shopSync.ShopGroupData.DomainChannels,
                dc => Assert.Contains(dc.DomainId, assets.Extracted.ShopGroupDomains.Keys));
            Assert.Contains(shopSync.ShopGroupData.DomainChannels, dc => dc.DomainId == "domainshop_map01");
            Assert.Contains(shopSync.ShopGroupData.DomainChannels, dc => dc.DomainId == "domainshop_map02");

            // 4. SC_ACTIVITY_SYNC enforces official schedule governance: permanent activity_checkin_1 is emitted,
            //    expired historical check-ins are suppressed, broken-prefab activity_pristine_access_v1d2 is hard-blocked,
            //    and unused ReflowNew campaigns remain suppressed.
            var actSync = sync.OfType<SC_ACTIVITY_SYNC>().Single();
            var checkIn1 = actSync.Info.Single(i => i.Id == "activity_checkin_1");
            Assert.Equal(WorldEnergySettlementAndProfileHandlers.ActivityTypeCheckin, checkIn1.Typ);
            Assert.Equal(WorldEnergySettlementAndProfileHandlers.ActivityStatusInProgress, checkIn1.Status);
            Assert.Equal(ACTIVITY_INFO_SPECIFIED.DataOneofCase.Checkin, checkIn1.Data.DataCase);
            var stageCount1 = assets.Extracted.CheckInRewards[checkIn1.Id].StageList?.Count ?? 0;
            Assert.InRange(checkIn1.Data.Checkin.LoginDays, 1, stageCount1);

            Assert.DoesNotContain(actSync.Info, i => i.Id == "activity_pristine_access_v1d2");
            Assert.DoesNotContain(actSync.Info, i => i.Id == "activity_checkin_lizhiyan");
            Assert.DoesNotContain(actSync.Info, i => i.Id == "activity_v1d4_01_returnback_new_1");
            Assert.DoesNotContain(actSync.Info, i => i.Id == "activity_v1d4_01_returnback_new_2");

            // 5. Saved ReflowNew state emits Typ=42, Status=2, non-null Checkin, and merged reflow fields.
            var reflowPlayer = DefaultPlayerFactory.CreateDefault("reflow01", assets);
            reflowPlayer.ProfileExtras.CheckInRewardDays["activity_v1d4_01_returnback_new_1"] = [1u];
            reflowPlayer.GameplayModes.Activities.ReflowOneTimeClaimed.Add("activity_v1d4_01_returnback_new_1");
            var reflowSync = WorldEnergySettlementAndProfileHandlers.BuildActivitySyncMessage(reflowPlayer, assets);
            RanchRaidGamblingAndActivityHandlers.AppendActivitySyncInfos(reflowSync, reflowPlayer, assets);
            var reflowInfo = reflowSync.Info.Single(i => i.Id == "activity_v1d4_01_returnback_new_1");
            Assert.Equal(WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew, reflowInfo.Typ);
            Assert.Equal(WorldEnergySettlementAndProfileHandlers.ActivityStatusInProgress, reflowInfo.Status);
            Assert.Equal(ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew, reflowInfo.Data.DataCase);
            Assert.NotNull(reflowInfo.Data.ReflowNew.Checkin);
            Assert.Contains(1UL, reflowInfo.Data.ReflowNew.Checkin.RewardDays);
            Assert.True(reflowInfo.Data.ReflowNew.OneTimeRewardReceived);

            // 6. Batch 2 regressions: ReflowNew mixed states, shop legacy migration, grid IDs, depot dedupe, BP bp_08.
            var mixedReflow = DefaultPlayerFactory.CreateDefault("reflowmix", assets);
            mixedReflow.ProfileExtras.ActivityTakenMilestones["activity_v1d4_01_returnback_new_1"] = ["ms_1"];
            mixedReflow.GameplayModes.Activities.TaskGained["activity_v1d4_01_returnback_new_2"] = ["task_1"];
            var mixedSync = WorldEnergySettlementAndProfileHandlers.BuildActivitySyncMessage(mixedReflow, assets);
            RanchRaidGamblingAndActivityHandlers.AppendActivitySyncInfos(mixedSync, mixedReflow, assets);
            Assert.DoesNotContain(mixedSync.Info, i => i.Typ == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew && i.Data?.DataCase != ACTIVITY_INFO_SPECIFIED.DataOneofCase.ReflowNew);

            var legShopPlayer = DefaultPlayerFactory.CreateDefault("legshop", assets);
            legShopPlayer.Shop.DomainChannels["domain_1"] = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["domainshop_channel_map01_1"] = 3
            };
            var legShopMsg = new SC_SHOP_SYNC { ShopGroupData = new SCD_SHOP_GROUP_DATA() };
            CharShopAndBagExtrasHandlers.PopulateShopGroupData(legShopMsg, legShopPlayer, assets);
            Assert.DoesNotContain(legShopMsg.ShopGroupData.DomainChannels, dc => dc.DomainId == "domain_1");
            Assert.Equal(3, legShopMsg.ShopGroupData.DomainChannels.Single(dc => dc.DomainId == "domainshop_map01").Channels["domainshop_channel_map01_1"]);

            var bagSync = sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
            Assert.NotEmpty(bagSync.Depot[1].InstList);
            Assert.All(bagSync.Depot[1].InstList, g => Assert.False(string.IsNullOrEmpty(g.Id)));
            var walletSync = sync.OfType<SC_SYNC_WALLET>().Single();
            var walletIds = walletSync.MoneyList.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var (depotId, depot) in bagSync.Depot)
            {
                if (depotId <= 3) continue;
                foreach (var itemId in depot.StackableItems.Keys)
                    Assert.DoesNotContain(itemId, walletIds);
            }
            if (bagSync.Depot.TryGetValue(4, out var d4) && bagSync.Depot.TryGetValue(10, out var d10))
            {
                foreach (var itemId in d10.StackableItems.Keys)
                    Assert.False(d4.StackableItems.ContainsKey(itemId), $"Item {itemId} duplicated across Depot 4 and Depot 10.");
            }

            var bpSync = sync.OfType<SC_BP_SYNC_ALL>().Single();
            Assert.Equal(assets.Extracted.GetLatestBpSeasonId(), bpSync.SeasonData.SeasonId);
            Assert.NotEqual("bp_season_1", bpSync.SeasonData.SeasonId);
            foreach (var task in bpSync.BpTaskMgr.Labels.SelectMany(l => l.Groups).SelectMany(g => g.Tasks))
                Assert.True(assets.Extracted.BattlePassTasks.ContainsKey(task.TaskId), $"Unknown BP task '{task.TaskId}'.");

            var legacyBp = DefaultPlayerFactory.CreateDefault("legbp01", assets);
            legacyBp.BattlePass.SeasonId = "bp_season_1";
            legacyBp.BattlePass.TaskStates.Clear();
            legacyBp.BattlePass.TaskStates["bp_task_daily_1"] = 2;
            DefaultPlayerFactory.EnsureSchemaDefaults(legacyBp, assets);
            Assert.Equal(assets.Extracted.GetLatestBpSeasonId(), legacyBp.BattlePass.SeasonId);
            Assert.False(legacyBp.BattlePass.TaskStates.ContainsKey("bp_task_daily_1"));
            Assert.NotEmpty(legacyBp.BattlePass.TaskStates);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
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
