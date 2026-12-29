using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Regression tests for radial-wheel GeneralAbility unlock parity, endgame starter bottle/bomb seeding
/// and idempotent migration, and CS_FACTORY_OP liquid-body / fluid-container bottle operations.
/// </summary>
public sealed class LiquidBottleToolsTests
{
    private static async Task<AssetManager> LoadRealAssetsAsync()
    {
        var opts = new ServerOptions
        {
            AssetsDir = TestPaths.AssetsDir,
            EnableHotReload = false
        };
        var assets = new AssetManager(opts, NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false, ct: CancellationToken.None);
        return assets;
    }

    [Fact]
    public async Task DefaultUnlockedSystems_IncludesAllGeneralAbilityAndLiquidToolSystems()
    {
        var assets = await LoadRealAssetsAsync();

        // All 115 non-None UnlockSystemType values from global-metadata.dat, including the radial wheel tools:
        // Scan (58), Bomb (62), FluidInteract (63), GeneralAbility (64), WaterGun (71), Snapshot (72), WaterDroneCanUseXiranite (605).
        Assert.Equal(115, DefaultPlayerFactory.DefaultUnlockedSystems.Length);
        foreach (var requiredId in new[] { 58, 62, 63, 64, 71, 72, 605 })
            Assert.Contains(requiredId, DefaultPlayerFactory.DefaultUnlockedSystems);

        var legacyEndgame = DefaultPlayerFactory.CreateDefault("unlock_mig_endgame", assets);
        legacyEndgame.UnlockedSystems.Remove(63);
        legacyEndgame.UnlockedSystems.Remove(71);

        var migrated = DefaultPlayerFactory.EnsureSchemaDefaults(legacyEndgame, assets);
        Assert.True(migrated);
        Assert.Contains(63, legacyEndgame.UnlockedSystems);
        Assert.Contains(71, legacyEndgame.UnlockedSystems);
        Assert.False(DefaultPlayerFactory.EnsureSchemaDefaults(legacyEndgame, assets));

        var storySave = DefaultPlayerFactory.CreateDefault("unlock_mig_story", assets);
        DefaultPlayerFactory.ApplyStoryPreset(storySave, assets, preserveCustomData: false);
        storySave.UnlockedSystems.Remove(63);
        DefaultPlayerFactory.EnsureSchemaDefaults(storySave, assets);
        Assert.DoesNotContain(63, storySave.UnlockedSystems);
    }

    [Fact]
    public async Task EnsureSchemaDefaults_SeedsEndgameStarterBottlesAndBombsIdempotently()
    {
        var assets = await LoadRealAssetsAsync();

        // 1. Brand-new endgame save seeds all starter empty bottles, clear water bottle, and bombs in regional FactoryDepots
        //    while keeping BagGrids empty (preserving M1GrowthBagShopTests empty-bag invariants).
        var fresh = DefaultPlayerFactory.CreateDefault("tools_fresh", assets);
        Assert.Empty(fresh.ItemBag.BagGrids);
        foreach (var domainId in new[] { "domain_1", "domain_2" })
        {
            var depot = fresh.ItemBag.GetOrAddFactoryDepot(domainId);
            foreach (var (toolId, expectedCount) in DefaultPlayerFactory.DefaultEndgameFactoryTools)
                Assert.Equal(expectedCount, depot[toolId]);
        }

        // 2. Existing legacy endgame save (SchemaVersion == 3, StarterResourcesSeeded == true, empty FactoryDepot/BagGrids)
        //    gets upgraded once on EnsureSchemaDefaults and is idempotent afterward.
        var legacy = DefaultPlayerFactory.CreateDefault("tools_legacy", assets);
        legacy.ItemBag.FactoryDepot.Clear();
        legacy.ItemBag.BagGrids.Clear();
        legacy.StarterResourcesSeeded = true;

        var firstMig = DefaultPlayerFactory.EnsureSchemaDefaults(legacy, assets);
        Assert.True(firstMig);
        Assert.Empty(legacy.ItemBag.BagGrids);
        Assert.Equal(50, legacy.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"]);
        Assert.Equal(50, legacy.ItemBag.GetOrAddFactoryDepot("domain_2")["item_glass_bottle"]);
        Assert.Equal(50, legacy.ItemBag.GetOrAddFactoryDepot("domain_1")["item_proc_bomb_1"]);
        Assert.Equal(20, legacy.ItemBag.GetOrAddFactoryDepot("domain_2")["item_fbottle_iron_water"]);

        // Second run is a no-op and preserves custom player consumption.
        legacy.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"] = 6;
        var secondMig = DefaultPlayerFactory.EnsureSchemaDefaults(legacy, assets);
        Assert.False(secondMig);
        Assert.Equal(6, legacy.ItemBag.GetOrAddFactoryDepot("domain_2")["item_iron_bottle"]);

        // 3. Story preset saves are not seeded with endgame bottles/bombs.
        var story = DefaultPlayerFactory.CreateDefault("tools_story", assets);
        story.ItemBag.FactoryDepot.Clear();
        DefaultPlayerFactory.ApplyStoryPreset(story, assets, preserveCustomData: false);
        DefaultPlayerFactory.EnsureSchemaDefaults(story, assets);
        Assert.Empty(story.ItemBag.FactoryDepot);
    }

    [Fact]
    public void FactoryHandlers_LiquidBodyAndBottleResolution_CoversKnownVolumesAndAllBottleTypes()
    {
        var chapter = new FactoryChapterState { ChapterId = "domain_2" };

        Assert.Equal("item_liquid_water", FactoryHandlers.ResolveLiquidBodyItemId(chapter, "10100030000"));
        Assert.Equal("item_liquid_acid", FactoryHandlers.ResolveLiquidBodyItemId(chapter, "22800680001"));
        Assert.Equal("item_liquid_sewage", FactoryHandlers.ResolveLiquidBodyItemId(chapter, "23300000003"));
        Assert.Equal("item_liquid_xiranite", FactoryHandlers.ResolveLiquidBodyItemId(chapter, "23100010111"));
        Assert.Equal("item_liquid_acid", FactoryHandlers.ResolveLiquidBodyItemId(chapter, "map02_lv005_acid_pool"));

        chapter.Nodes.Add(new FactoryNodeRecord
        {
            NodeId = 77,
            InstKey = "custom_fluid_node",
            CacheItems = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["item_liquid_xiranite_enr"] = 10
            }
        });
        Assert.Equal("item_liquid_xiranite_enr", FactoryHandlers.ResolveLiquidBodyItemId(chapter, "custom_fluid_node"));

        var standardEmptyBottles = new[]
        {
            "item_glass_bottle",
            "item_glass_enr_bottle",
            "item_iron_bottle",
            "item_iron_enr_bottle",
            "item_copper_bottle",
            "item_copper_enr_bottle"
        };
        var liquids = new[]
        {
            "item_liquid_water",
            "item_liquid_acid",
            "item_liquid_sewage",
            "item_liquid_plant_grass_1",
            "item_liquid_plant_grass_2",
            "item_liquid_xiranite",
            "item_liquid_xiranite_enr",
            "item_liquid_xiranite_poly",
            "item_liquid_xiranite_lowpoly",
            "item_liquid_copper",
            "item_liquid_copper_enr"
        };

        foreach (var emptyId in standardEmptyBottles)
        {
            foreach (var liquidId in liquids)
            {
                Assert.True(FactoryHandlers.TryResolveFilledBottleId(emptyId, liquidId, out var filledId, out var cap));
                Assert.Equal(1, cap);
                Assert.True(FactoryHandlers.TryResolveFullBottleInfo(filledId, out var roundtripEmpty, out var roundtripLiquid, out var roundtripCap));
                Assert.Equal(emptyId, roundtripEmpty);
                Assert.Equal(liquidId, roundtripLiquid);
                Assert.Equal(1, roundtripCap);
            }
        }

        // Activity bottle only accepts item_liquid_plant_grass_2 with capacity 5.
        Assert.True(FactoryHandlers.TryResolveFilledBottleId("item_activity_xiranite_enr_bottle", "item_liquid_plant_grass_2", out var actFilled, out var actCap));
        Assert.Equal("item_fbottle_xiranenr_grass_2", actFilled);
        Assert.Equal(5, actCap);
        Assert.False(FactoryHandlers.TryResolveFilledBottleId("item_activity_xiranite_enr_bottle", "item_liquid_water", out _, out _));
    }

    [Fact]
    public async Task FactoryOp_TakeOutAndPutInFluidWithLiquidBody_RoundtripWorksEndToEnd()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("liquid_body_roundtrip");
        const string uid = "liqop01";
        const string chapterId = "domain_2";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);

            // Confirm initial sync includes seeded bottles and bombs in domain_2 FactoryDepot.
            var bagSync = sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
            Assert.Equal(50, bagSync.FactoryDepot[chapterId].StackableItems["item_iron_bottle"]);
            Assert.Equal(50, bagSync.FactoryDepot[chapterId].StackableItems["item_glass_bottle"]);
            Assert.Equal(50, bagSync.FactoryDepot[chapterId].StackableItems["item_proc_bomb_1"]);

            // Pull 10 item_iron_bottle -> grid 0 and 6 item_glass_bottle -> grid 1 from FactoryDepot to Bag.
            await client.SendAsync(new CS_ITEM_BAG_FACTORY_DEPOT_TO_BAG
            {
                ItemId = "item_iron_bottle",
                GridIndex = 0,
                Count = 10,
                Mode = ITEM_MOVE_MODE.Normal,
                ScopeName = 1,
                ChapterId = chapterId
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();

            await client.SendAsync(new CS_ITEM_BAG_FACTORY_DEPOT_TO_BAG
            {
                ItemId = "item_glass_bottle",
                GridIndex = 1,
                Count = 6,
                Mode = ITEM_MOVE_MODE.Normal,
                ScopeName = 1,
                ChapterId = chapterId
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();

            // 1. TakeOutFluidFromLiquidBody on a clear-water volume (5 iron + all 6 glass).
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_take_water",
                OpType = FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody,
                ChapterId = chapterId,
                TakeOutFluidFromLiquidBody = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_LIQUID_BODY
                {
                    LiquidBodyInstKey = "10100030000",
                    BottleItems =
                    {
                        new ITEM_BUNDLE { Id = "item_iron_bottle", Count = 5 },
                        new ITEM_BUNDLE { Id = "item_glass_bottle", Count = 6 }
                    }
                }
            });

            var waterBagMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            Assert.Empty(waterBagMod.Bag.Grids.Select(g => g.GridIndex).Intersect(waterBagMod.Bag.DelList));
            var waterRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, waterRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody, waterRet.OpType);
            Assert.NotNull(waterRet.TakeOutFluidFromLiquidBody);
            Assert.Equal(RET_FLUID_WITH_LIQUID_BODY.Ok, waterRet.TakeOutFluidFromLiquidBody.Ret);
            Assert.Equal(11, waterRet.TakeOutFluidFromLiquidBody.CostLiquid);
            Assert.Contains(waterRet.TakeOutFluidFromLiquidBody.CostBottleItems, b => b.Id == "item_iron_bottle" && b.Count == 5);
            Assert.Contains(waterRet.TakeOutFluidFromLiquidBody.CostBottleItems, b => b.Id == "item_glass_bottle" && b.Count == 6);
            Assert.Contains(waterRet.TakeOutFluidFromLiquidBody.GainBottleWaterItems, b => b.Id == "item_fbottle_iron_water" && b.Count == 5);
            Assert.Contains(waterRet.TakeOutFluidFromLiquidBody.GainBottleWaterItems, b => b.Id == "item_fbottle_glass_water" && b.Count == 6);

            // 2. TakeOutFluidFromLiquidBody on a known map02 acid pool (3 iron -> 3 item_fbottle_iron_acid).
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_take_acid",
                OpType = FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody,
                ChapterId = chapterId,
                TakeOutFluidFromLiquidBody = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_LIQUID_BODY
                {
                    LiquidBodyInstKey = "22800680001",
                    BottleItems =
                    {
                        new ITEM_BUNDLE { Id = "item_iron_bottle", Count = 3 }
                    }
                }
            });

            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var acidRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, acidRet.RetCode);
            Assert.Equal(RET_FLUID_WITH_LIQUID_BODY.Ok, acidRet.TakeOutFluidFromLiquidBody.Ret);
            Assert.Equal(3, acidRet.TakeOutFluidFromLiquidBody.CostLiquid);
            Assert.Contains(acidRet.TakeOutFluidFromLiquidBody.GainBottleWaterItems, b => b.Id == "item_fbottle_iron_acid" && b.Count == 3);

            // 3. PutInFluidToLiquidBody pouring back 5 water + 3 acid iron bottles -> returns 8 item_iron_bottle.
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_put_liquid",
                OpType = FACTORY_OP_TYPE.PutInFluidToLiquidBody,
                ChapterId = chapterId,
                PutInFluidToLiquidBody = new CSD_FACTORY_OP_PUT_IN_FLUID_TO_LIQUID_BODY
                {
                    LiquidBodyInstKey = "10100030000",
                    BottleWaterItems =
                    {
                        new ITEM_BUNDLE { Id = "item_fbottle_iron_water", Count = 5 },
                        new ITEM_BUNDLE { Id = "item_fbottle_iron_acid", Count = 3 }
                    }
                }
            });

            var putBagMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            Assert.Empty(putBagMod.Bag.Grids.Select(g => g.GridIndex).Intersect(putBagMod.Bag.DelList));
            var putRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, putRet.RetCode);
            Assert.Equal(FACTORY_OP_TYPE.PutInFluidToLiquidBody, putRet.OpType);
            Assert.Equal(RET_FLUID_WITH_LIQUID_BODY.Ok, putRet.PutInFluidToLiquidBody.Ret);
            Assert.Equal(8, putRet.PutInFluidToLiquidBody.GainLiquid);
            Assert.Contains(putRet.PutInFluidToLiquidBody.GainBottleItems, b => b.Id == "item_iron_bottle" && b.Count == 8);

            // 4. Verify persisted bag counts: 10 iron empty bottles restored + 6 glass water bottles remain.
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 9001 });
            await client.ExpectAsync<SC_FLUSH_SYNC>();

            var saved = await store.LoadOrCreateAsync(uid, assets);
            var bagCounts = saved.ItemBag.BagGrids.Values
                .GroupBy(g => g.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Count), StringComparer.Ordinal);
            Assert.Equal(10, bagCounts["item_iron_bottle"]);
            Assert.Equal(6, bagCounts["item_fbottle_glass_water"]);
            Assert.False(bagCounts.ContainsKey("item_fbottle_iron_water"));
            Assert.False(bagCounts.ContainsKey("item_fbottle_iron_acid"));

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task FactoryOp_LiquidBodyAndFluidComEdgeCases_HandlesEmptyPartialAndStoragerTransfer()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("liquid_edge_cases");
        const string uid = "liqedge01";
        const string chapterId = "domain_2";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);

            // 1. Requesting TakeOutFluidFromLiquidBody with 0 bottles in bag returns RET_FLUID_WITH_LIQUID_BODY.None.
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_none",
                OpType = FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody,
                ChapterId = chapterId,
                TakeOutFluidFromLiquidBody = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_LIQUID_BODY
                {
                    LiquidBodyInstKey = "10100030000",
                    BottleItems = { new ITEM_BUNDLE { Id = "item_iron_bottle", Count = 3 } }
                }
            });
            var noneRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, noneRet.RetCode);
            Assert.Equal(RET_FLUID_WITH_LIQUID_BODY.None, noneRet.TakeOutFluidFromLiquidBody.Ret);
            Assert.Equal(0, noneRet.TakeOutFluidFromLiquidBody.CostLiquid);

            // 2. Full bag with 98 unrelated stacks + 1 stack of 48 water bottles + 1 stack of 10 empty iron bottles:
            //    requesting 5 iron bottles only has 2 spaces in existing water-bottle stack -> PartialByBag (2 filled, 8 left).
            liveCtx.Player.ItemBag.BagGrids.Clear();
            for (var i = 0; i < 98; i++)
                liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_proc_bomb_1", Count = 50 };
            liveCtx.Player.ItemBag.BagGrids[98] = new BagGridRecord { GridIndex = 98, Id = "item_fbottle_iron_water", Count = 48 };
            liveCtx.Player.ItemBag.BagGrids[99] = new BagGridRecord { GridIndex = 99, Id = "item_iron_bottle", Count = 10 };

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_partial",
                OpType = FACTORY_OP_TYPE.TakeOutFluidFromLiquidBody,
                ChapterId = chapterId,
                TakeOutFluidFromLiquidBody = new CSD_FACTORY_OP_TAKE_OUT_FLUID_FROM_LIQUID_BODY
                {
                    LiquidBodyInstKey = "10100030000",
                    BottleItems = { new ITEM_BUNDLE { Id = "item_iron_bottle", Count = 5 } }
                }
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var partialRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, partialRet.RetCode);
            Assert.Equal(RET_FLUID_WITH_LIQUID_BODY.PartialByBag, partialRet.TakeOutFluidFromLiquidBody.Ret);
            Assert.Equal(2, partialRet.TakeOutFluidFromLiquidBody.CostLiquid);
            Assert.Equal(50, liveCtx.Player.ItemBag.BagGrids[98].Count);
            Assert.Equal(8, liveCtx.Player.ItemBag.BagGrids[99].Count);

            // 3. Place liquid_storager_1 and test FillingFluidComWithBag (pour in water -> extract water back).
            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_fbottle_iron_water", Count = 4 };

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_place_storager",
                OpType = FACTORY_OP_TYPE.Place,
                ChapterId = chapterId,
                Place = new CSD_FACTORY_OP_PLACE
                {
                    TemplateId = "liquid_storager_1",
                    MapId = 1,
                    Position = new SCD_VEC3_INT { X = 15, Y = 0, Z = 15 }
                }
            });
            var placedNodes = await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            await client.ExpectAsync<SC_FACTORY_HS>();
            var placeRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, placeRet.RetCode);
            var storagerNode = liveCtx.Player.Factory.GetOrAddChapter(chapterId).Nodes.Single(n => n.NodeId == placeRet.Place.NodeId);

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_fill_com_in",
                OpType = FACTORY_OP_TYPE.FillingFluidComWithBag,
                ChapterId = chapterId,
                FillingFluidComWithBag = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_BAG
                {
                    ComponentId = storagerNode.PrimaryComponentId,
                    BagGridIndex = 0,
                    ComGridIndex = 0
                }
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var fillInRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, fillInRet.RetCode);
            Assert.Equal("item_iron_bottle", liveCtx.Player.ItemBag.BagGrids[0].Id);
            Assert.Equal(4, liveCtx.Player.ItemBag.BagGrids[0].Count);
            Assert.Equal(4, storagerNode.CacheItems["item_liquid_water"]);

            // Now extract the water back from the storager into the empty bottles in grid 0.
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_fill_com_out",
                OpType = FACTORY_OP_TYPE.FillingFluidComWithBag,
                ChapterId = chapterId,
                FillingFluidComWithBag = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_BAG
                {
                    ComponentId = storagerNode.PrimaryComponentId,
                    BagGridIndex = 0,
                    ComGridIndex = 0
                }
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var fillOutRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, fillOutRet.RetCode);
            Assert.Equal("item_fbottle_iron_water", liveCtx.Player.ItemBag.BagGrids[0].Id);
            Assert.Equal(4, liveCtx.Player.ItemBag.BagGrids[0].Count);
            Assert.False(storagerNode.CacheItems.ContainsKey("item_liquid_water"));

            // 4. Full-bag (100/100) single-grid FillingFluidComWithBag regression checks:
            // (a) Grid 0 has 3 empty bottles, Grid 50 (BagGridIndex=50) has 10, other 98 slots full,
            //     storager has 5 water -> must fail cleanly without losing bottles or liquid!
            liveCtx.Player.ItemBag.BagGrids.Clear();
            liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_iron_bottle", Count = 3 };
            liveCtx.Player.ItemBag.BagGrids[50] = new BagGridRecord { GridIndex = 50, Id = "item_iron_bottle", Count = 10 };
            for (var i = 1; i < 100; i++)
            {
                if (i == 50) continue;
                liveCtx.Player.ItemBag.BagGrids[i] = new BagGridRecord { GridIndex = i, Id = "item_proc_bomb_1", Count = 50 };
            }
            storagerNode.CacheItems["item_liquid_water"] = 5;

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_fill_com_fullbag_reject",
                OpType = FACTORY_OP_TYPE.FillingFluidComWithBag,
                ChapterId = chapterId,
                FillingFluidComWithBag = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_BAG
                {
                    ComponentId = storagerNode.PrimaryComponentId,
                    BagGridIndex = 50,
                    ComGridIndex = 0
                }
            });
            var rejectRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Fail, rejectRet.RetCode);
            Assert.Equal(3, liveCtx.Player.ItemBag.BagGrids[0].Count);
            Assert.Equal("item_iron_bottle", liveCtx.Player.ItemBag.BagGrids[50].Id);
            Assert.Equal(10, liveCtx.Player.ItemBag.BagGrids[50].Count);
            Assert.Equal(5, storagerNode.CacheItems["item_liquid_water"]);

            // (b) Partial fill into existing target stack spare space (Grid 1 holds 48 water bottles -> 2 spaces):
            //     fills exactly 2 bottles and leaves 8 empty bottles + 3 water untouched.
            liveCtx.Player.ItemBag.BagGrids[1] = new BagGridRecord { GridIndex = 1, Id = "item_fbottle_iron_water", Count = 48 };
            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_fill_com_fullbag_partial",
                OpType = FACTORY_OP_TYPE.FillingFluidComWithBag,
                ChapterId = chapterId,
                FillingFluidComWithBag = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_BAG
                {
                    ComponentId = storagerNode.PrimaryComponentId,
                    BagGridIndex = 50,
                    ComGridIndex = 0
                }
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var partialComRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, partialComRet.RetCode);
            Assert.Equal(50, liveCtx.Player.ItemBag.BagGrids[1].Count);
            Assert.Equal(8, liveCtx.Player.ItemBag.BagGrids[50].Count);
            Assert.Equal(3, storagerNode.CacheItems["item_liquid_water"]);

            // (c) Full-grid in-place swap on 100/100 bag: Grid 0 has 50 empty bottles, Grid 50 has 10 empty bottles,
            //     other 98 slots full (0 water bottles), storager has 10 water -> must succeed via in-place swap!
            liveCtx.Player.ItemBag.BagGrids[0] = new BagGridRecord { GridIndex = 0, Id = "item_iron_bottle", Count = 50 };
            liveCtx.Player.ItemBag.BagGrids[1] = new BagGridRecord { GridIndex = 1, Id = "item_proc_bomb_1", Count = 50 };
            liveCtx.Player.ItemBag.BagGrids[50] = new BagGridRecord { GridIndex = 50, Id = "item_iron_bottle", Count = 10 };
            storagerNode.CacheItems["item_liquid_water"] = 10;

            await client.SendAsync(new CS_FACTORY_OP
            {
                Index = "op_fill_com_fullbag_inplace",
                OpType = FACTORY_OP_TYPE.FillingFluidComWithBag,
                ChapterId = chapterId,
                FillingFluidComWithBag = new CSD_FACTORY_OP_FILLING_FLUID_COM_WITH_BAG
                {
                    ComponentId = storagerNode.PrimaryComponentId,
                    BagGridIndex = 50,
                    ComGridIndex = 0
                }
            });
            await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            await client.ExpectAsync<SC_FACTORY_MODIFY_CHAPTER_NODES>();
            var inplaceRet = await client.ExpectAsync<SC_FACTORY_OP_RET>();
            Assert.Equal(FACTORY_OP_RET_CODE.Ok, inplaceRet.RetCode);
            Assert.Equal("item_iron_bottle", liveCtx.Player.ItemBag.BagGrids[0].Id);
            Assert.Equal(50, liveCtx.Player.ItemBag.BagGrids[0].Count);
            Assert.Equal("item_fbottle_iron_water", liveCtx.Player.ItemBag.BagGrids[50].Id);
            Assert.Equal(10, liveCtx.Player.ItemBag.BagGrids[50].Count);
            Assert.False(storagerNode.CacheItems.ContainsKey("item_liquid_water"));

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    private static (int Port1, int Port2) ReserveTwoDistinctPorts()
    {
        var p1 = TestPaths.ReserveFreePort();
        var p2 = TestPaths.ReserveFreePort();
        while (p2 == p1)
            p2 = TestPaths.ReserveFreePort();
        return (p1, p2);
    }
}
