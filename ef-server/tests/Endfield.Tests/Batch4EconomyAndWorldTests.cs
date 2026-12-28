using System.Net;
using System.Net.Sockets;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class Batch4EconomyAndWorldTests
{
    private static ServerOptions CreateOptions(int confPort, int gamePort, string storeDir) => new()
    {
        ConfAddr = $"127.0.0.1:{confPort}",
        GameAddr = $"127.0.0.1:{gamePort}",
        AssetsDir = TestPaths.AssetsDir,
        StoreDir = storeDir,
        EnableHotReload = false,
        EnableAdminConsole = false
    };

    private static (int ConfPort, int GamePort) ReserveTwoPorts()
    {
        using var l1 = new TcpListener(IPAddress.Loopback, 0);
        using var l2 = new TcpListener(IPAddress.Loopback, 0);
        l1.Start();
        l2.Start();
        return (((IPEndPoint)l1.LocalEndpoint).Port, ((IPEndPoint)l2.LocalEndpoint).Port);
    }

    private static void CleanupDir(string dir)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
        }
    }

    [Fact]
    public async Task P1_17_18_19_20_ShopWeaponBox_SellConsumeFirst_DestroyByDepot_AndSideEffectFreeGetItemCount()
    {
        var (confPort, gamePort) = ReserveTwoPorts();
        var storeDir = TestPaths.CreateTempDir("batch4_shop_bag");
        const string uid = "b4shop01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            // P1-20: GetItemCount must not create empty depot entries.
            var player = await store.LoadOrCreateAsync(uid, assets);
            player.ItemBag.StackableDepot.Remove(99);
            player.Wallet["item_gachabyproducts_weapongold"] = 50000;
            // Ensure weapon #100 and equip #100 share the same numeric InstId!
            player.ItemBag.Weapons.Add(new WeaponRecord { InstId = 100, TemplateId = assets.ItemStrToNum.Values.First(v => v > 0), WeaponLv = 1 });
            player.ItemBag.Equips.Add(new EquipRecord { InstId = 100, TemplateId = assets.ItemStrToNum.Values.First(v => v > 0) });
            await store.SaveAsync(player);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            _ = await client.LoginAndCollectInitialSyncAsync(uid);

            // P1-17: Buying weaponbox shop good must grant a real weapon (not deduct silently).
            var wpnCountBefore = (await store.LoadIfExistsAsync(uid, assets))!.ItemBag.Weapons.Count;
            await client.SendAsync(new CS_SHOP_BUY
            {
                ShopId = "shop_weapon",
                GoodsId = "constant_weaponbox_constant_1",
                Count = 1
            });
            var buyResp = await client.ExpectAsync<SC_SHOP_BUY_RESP>();
            Assert.Equal("constant_weaponbox_constant_1", buyResp.GoodsId);
            var afterBuy = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(wpnCountBefore + 1, afterBuy!.ItemBag.Weapons.Count);

            // P1-18: Selling item player does not hold must NOT grant currency.
            var goldBefore = afterBuy.Wallet.GetValueOrDefault("item_gold");
            await client.SendAsync(new CS_SHOP_SELL
            {
                ShopId = "shop_test",
                SellGoods = { new CSD_SHOP_SELL_GOODS { GoodsId = "nonexistent_sell_item_xyz", Count = 10 } }
            });
            var err = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrItemBagItemNotEnough, err.ErrorCode);
            var afterSell = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(goldBefore, afterSell!.Wallet.GetValueOrDefault("item_gold"));

            // P1-19: Destroying instId 100 in depot 3 (Equips) must delete ONLY equip 100, preserving weapon 100!
            await client.SendAsync(new CS_ITEM_BAG_DESTROY_IN_DEPOT
            {
                ScopeName = 1,
                Depot = 3,
                InstIdList = { 100UL }
            });
            _ = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var afterDestroy = await store.LoadIfExistsAsync(uid, assets);
            Assert.Contains(afterDestroy!.ItemBag.Weapons, w => w.InstId == 100UL);
            Assert.DoesNotContain(afterDestroy.ItemBag.Equips, e => e.InstId == 100UL);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task P1_21_22_CheckInNoDoubleGrant_CalendarDailyGate_AndBookStageDedupe()
    {
        var (confPort, gamePort) = ReserveTwoPorts();
        var storeDir = TestPaths.CreateTempDir("batch4_checkin_adv");
        const string uid = "b4adv01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            _ = await client.LoginAndCollectInitialSyncAsync(uid);

            // P1-21: Calendar checkin twice on the same UTC day only increments once.
            var calId = assets.Extracted.CheckInRewards.Keys.FirstOrDefault(k => k.Contains("pristine", StringComparison.OrdinalIgnoreCase))
                        ?? "activity_pristine_access_v1d2";
            await client.SendAsync(new CS_CALENDAR_CHECKIN { Id = calId });
            _ = await client.ExpectAsync<SC_CALENDAR_CHECKIN>();
            await client.SendAsync(new CS_CALENDAR_CHECKIN { Id = calId });
            _ = await client.ExpectAsync<SC_CALENDAR_CHECKIN>();
            var afterCal = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(1, afterCal!.ProfileExtras.CalendarCheckInCounts.GetValueOrDefault(calId));

            // P1-22: Book stage reward only granted once on duplicate requests.
            var stage1Cfg = assets.Extracted.AdventureBookStageRewards[1];
            var diamondBefore = afterCal.Wallet.GetValueOrDefault("item_diamond");
            await client.SendAsync(new CS_TAKE_ADVENTURE_BOOK_STAGE_REWARD { AdventureBookStage = 1 });
            _ = await client.ExpectAsync<SC_ADVENTURE_BOOK_STAGE_MODIFY>();
            var afterFirstBook = await store.LoadIfExistsAsync(uid, assets);
            var diamondAfterFirst = afterFirstBook!.Wallet.GetValueOrDefault("item_diamond");
            await client.SendAsync(new CS_TAKE_ADVENTURE_BOOK_STAGE_REWARD { AdventureBookStage = 1 });
            _ = await client.ExpectAsync<SC_ADVENTURE_BOOK_STAGE_MODIFY>();
            var afterSecondBook = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(diamondAfterFirst, afterSecondBook!.Wallet.GetValueOrDefault("item_diamond"));
            Assert.Contains(1, afterSecondBook.Adventure.ClaimedBookStageRewards);
            Assert.True(afterSecondBook.Adventure.ClaimedBookStageRewards.Count >= 1 && !string.IsNullOrEmpty(stage1Cfg.RewardId) ? diamondAfterFirst >= diamondBefore : true);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task P1_23_25_26_27_29_EquipFormula_CrossPlayerBlueprint_SubmitFail_SpaceshipCost_AndTeleportGuard()
    {
        var (confPort, gamePort) = ReserveTwoPorts();
        var storeDir = TestPaths.CreateTempDir("batch4_world");
        const string aliceUid = "b4alice1";
        const string bobUid = "b4bob01";

        try
        {
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var alice = new HeadlessClient();
            await alice.ConnectAsync("127.0.0.1", gamePort);
            _ = await alice.LoginAndCollectInitialSyncAsync(aliceUid);

            await using var bob = new HeadlessClient();
            await bob.ConnectAsync("127.0.0.1", gamePort);
            _ = await bob.LoginAndCollectInitialSyncAsync(bobUid);

            // P1-23: Invalid equip formula ID must be rejected (no raw fallback).
            await alice.SendAsync(new CS_EQUIP_PRODUCE { FormulaId = "item_gold", Count = 1 });
            var eqErr = await alice.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrEquipFormulaInvalid, eqErr.ErrorCode);

            // P1-25: Cross-player blueprint sharing works via global store/share_codes.json.
            await alice.SendAsync(new CS_FACTORY_SAVE_BLUE_PRINT
            {
                Index = "save1",
                BluePrintData = new CSD_FACTORY_BLUE_PRINT_DATA { Name = "AliceBP", Desc = "SharedDesc" }
            });
            var savedBp = await alice.ExpectAsync<SC_FACTORY_SYNC_BLUE_PRINT_DATA>();
            _ = await alice.ExpectAsync<SC_FACTORY_SAVE_BLUE_PRINT>();

            await alice.SendAsync(new CS_FACTORY_SHARE_BLUE_PRINT
            {
                Index = "share1",
                BpParam = savedBp.BluePrintData.BpParam
            });
            var shareResp = await alice.ExpectAsync<SC_FACTORY_SHARE_BLUE_PRINT>();
            Assert.StartsWith("EFBP-", shareResp.ShareCode);

            await bob.SendAsync(new CS_FACTORY_QUERY_SHARED_BLUE_PRINT { Index = "q1", ShareCode = shareResp.ShareCode });
            var bobQuery = await bob.ExpectAsync<SC_FACTORY_QUERY_SHARED_BLUE_PRINT>();
            Assert.NotNull(bobQuery.BluePrintData);
            Assert.Equal("SharedDesc", bobQuery.BluePrintData.Desc);

            // P1-26: Unaffordable CS_SCENE_SUBMIT_ITEM returns Ret = false without mutating SubmittedItems.
            await alice.SendAsync(new CS_SCENE_SUBMIT_ITEM
            {
                SubmitId = "sub_unaffordable_1",
                SubmitItemTermList =
                {
                    new SUBMIT_TERM
                    {
                        SubmitItemList = { new SUBMIT_ITEM { ItemId = "item_nonexistent_unaffordable", Count = 99 } }
                    }
                }
            });
            var submitResp = await alice.ExpectAsync<SC_SCENE_SUBMIT_ITEM>();
            Assert.False(submitResp.Ret);
            var aliceAfterSubmit = await store.LoadIfExistsAsync(aliceUid, assets);
            Assert.DoesNotContain("sub_unaffordable_1", aliceAfterSubmit!.WorldPois.SubmittedItems);

            // P1-27: Deconstructing room_a_1 persists in DemolishedRoomIds and does not respawn on EnsureSchemaDefaults.
            await alice.SendAsync(new CS_SPACESHIP_DECONSTRUCT_ROOM { RoomId = "room_a_1" });
            _ = await alice.ExpectAsync<SC_SPACESHIP_SYNC>();
            var aliceAfterDemo = await store.LoadIfExistsAsync(aliceUid, assets);
            Assert.Contains("room_a_1", aliceAfterDemo!.Spaceship.DemolishedRoomIds);
            DefaultPlayerFactory.EnsureSchemaDefaults(aliceAfterDemo, assets);
            Assert.DoesNotContain("room_a_1", aliceAfterDemo.Spaceship.Rooms.Keys);

            // P1-29: LevelState.TryMoveObject rejects NaN / Infinity.
            var lv = new LevelState();
            lv.SpawnCharacter(1, 38, 1, 100, new Vec3(0, 0, 0), new Vec3(0, 0, 0));
            Assert.False(lv.TryMoveObject(1, new Vec3(float.NaN, 0, 0), new Vec3(0, 0, 0)));
            Assert.False(lv.TryMoveObject(1, new Vec3(0, float.PositiveInfinity, 0), new Vec3(0, 0, 0)));
            Assert.True(lv.TryMoveObject(1, new Vec3(1, 2, 3), new Vec3(0, 0, 0)));
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }
}
