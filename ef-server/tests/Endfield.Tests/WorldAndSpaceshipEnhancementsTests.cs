using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class WorldAndSpaceshipEnhancementsTests
{
    private static ulong _pingCounter = 610_000;

    [Fact]
    public async Task WorldDefaultNpcProxies_IndexAndSceneResync_AreConflictFreeAndPreserveSpaceshipMaps()
    {
        var storeDir = TestPaths.CreateTempDir("tracka_world_npc_proxies");
        const string uid = "trkanpc01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var sceneService = app.Services.GetRequiredService<SceneService>();

            // 1. Validate WorldDefaultNpcProxiesByMap index invariants across every map.
            Assert.True(assets.WorldDefaultNpcProxiesByMap.TryGetValue("map01", out var map01Proxies));
            Assert.True(assets.WorldDefaultNpcProxiesByMap.TryGetValue("map02", out var map02Proxies));
            Assert.True(map01Proxies!.Count >= 50, $"Expected >=50 map01 default world NPC proxies, got {map01Proxies.Count}.");
            Assert.True(map02Proxies!.Count >= 40, $"Expected >=40 map02 default world NPC proxies, got {map02Proxies.Count}.");

            // lameng_map01_default has missionId="sm1l3m3" at cond 0 and missionId="" at cond 1 -> must pick ActiveCondIndex=1.
            var lameng = Assert.Single(map01Proxies, e => e.ProxyId == "lameng_map01_default");
            Assert.Equal(1, lameng.ActiveCondIndex);
            Assert.Contains(map01Proxies, e => e.ProxyId == "domainshop1_map01_default" && e.ActiveCondIndex == 0);
            Assert.Contains(map02Proxies, e => e.ProxyId == "domainshop3_map02_default" && e.ActiveCondIndex == 0);

            foreach (var (mapId, entries) in assets.WorldDefaultNpcProxiesByMap)
            {
                var uniqueNpcIds = new HashSet<string>(StringComparer.Ordinal);
                var uniqueProxyNumIds = new HashSet<int>();
                foreach (var entry in entries)
                {
                    Assert.EndsWith("_default", entry.ProxyId, StringComparison.Ordinal);
                    Assert.True(entry.ActiveCondIndex >= 0, $"Invalid ActiveCondIndex for {entry.ProxyId} on {mapId}.");
                    Assert.True(uniqueNpcIds.Add(entry.NpcId), $"Duplicate npcId '{entry.NpcId}' on map '{mapId}'.");
                    Assert.True(uniqueProxyNumIds.Add(entry.ProxyNumId), $"Duplicate proxyNumId {entry.ProxyNumId} on map '{mapId}'.");
                }

                // Never collide with SpaceShipProxy (npcProxyType == 1) on base01_lv001 / base01_lv003.
                if (assets.SpaceshipNpcProxiesByMap.TryGetValue(mapId, out var shipProxyNumIds))
                {
                    var shipSet = shipProxyNumIds.ToHashSet();
                    Assert.All(entries, e => Assert.DoesNotContain(e.ProxyNumId, shipSet));
                }
            }

            // SpaceshipNpcProxiesByMap must remain intact.
            Assert.True(assets.SpaceshipNpcProxiesByMap.TryGetValue("base01_lv001", out var baseProxies));
            Assert.True(baseProxies!.Count >= 30);
            Assert.Contains(25, baseProxies);

            // 2. Login on map01_lv001 -> must receive SC_NPC_ENTER_MAP_RESYNC (MapName="map01") before SC_ENTER_SCENE_NOTIFY.
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

            var npcIdx = initialSync.FindIndex(m => m is SC_NPC_ENTER_MAP_RESYNC);
            var enterIdx = initialSync.FindIndex(m => m is SC_ENTER_SCENE_NOTIFY);
            Assert.True(npcIdx >= 0 && npcIdx < enterIdx,
                "Expected SC_NPC_ENTER_MAP_RESYNC before SC_ENTER_SCENE_NOTIFY on map01_lv001 login.");

            var map01Resync = (SC_NPC_ENTER_MAP_RESYNC)initialSync[npcIdx];
            Assert.Equal("map01", map01Resync.MapName);
            Assert.Equal(map01Proxies.Count, map01Resync.MapActiveNpcInfos.Count);
            Assert.Contains(map01Resync.MapActiveNpcInfos,
                info => info.ProxyNumId == lameng.ProxyNumId && info.ActiveCondIndex == 1);

            var enterScene = (SC_ENTER_SCENE_NOTIFY)initialSync[enterIdx];
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            await DrainWithPingBarrierAsync(client);

            // 3. Teleport to map02_lv001 -> receives SC_NPC_ENTER_MAP_RESYNC with MapName="map02".
            Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
            var map02LevelId = assets.LevelsByStrId["map02_lv001"].IdNum;
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx!, map02LevelId, 0f, 0f, 0f, CancellationToken.None));

            var map02Msgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var map02NpcIdx = map02Msgs.FindIndex(m => m is SC_NPC_ENTER_MAP_RESYNC);
            var map02EnterIdx = map02Msgs.FindIndex(m => m is SC_ENTER_SCENE_NOTIFY);
            Assert.True(map02NpcIdx >= 0 && map02NpcIdx < map02EnterIdx);
            var map02Resync = (SC_NPC_ENTER_MAP_RESYNC)map02Msgs[map02NpcIdx];
            Assert.Equal("map02", map02Resync.MapName);
            Assert.Equal(map02Proxies.Count, map02Resync.MapActiveNpcInfos.Count);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = map02LevelId });
            await DrainWithPingBarrierAsync(client);

            // 4. Teleport to base01_lv001 -> still emits exact SpaceshipNpcProxiesByMap list with ActiveCondIndex == 0.
            var baseLevelId = assets.LevelsByStrId["base01_lv001"].IdNum;
            await sessions.RunWithPlayerLockAsync(uid, () =>
                sceneService.TeleportToPositionAsync(liveCtx!, baseLevelId, 0f, 2.4f, -45.5f, CancellationToken.None));

            var baseMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var baseResync = baseMsgs.OfType<SC_NPC_ENTER_MAP_RESYNC>().Single();
            Assert.Equal("base01_lv001", baseResync.MapName);
            Assert.Equal(baseProxies.Count, baseResync.MapActiveNpcInfos.Count);
            Assert.All(baseResync.MapActiveNpcInfos, info => Assert.Equal(0, info.ActiveCondIndex));

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task SpInteractive_AllOneofBranches_PersistAcrossRestart_AndSyncMapVars()
    {
        var storeDir = TestPaths.CreateTempDir("tracka_sp_interactives");
        const string uid = "trkasp01";

        try
        {
            int sceneNumId;

            // --- Phase 1: Exercise all remaining CS_SCENE_INTERACT_SP_INTERACTIVE oneof branches ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);
                sceneNumId = initialSync.OfType<SC_ENTER_SCENE_NOTIFY>().Single().SceneNumId;
                await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = sceneNumId });
                await DrainWithPingBarrierAsync(client);

                // 1. new_hp_ratio (over-max clamped to 10000, then broken to 0)
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5001UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                    NewHpRatio = 99_999UL
                });
                Assert.Equal(5001UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5002UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.DoodadCommonBreak,
                    NewHpRatio = 0UL
                });
                Assert.Equal(5002UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 2. state + ResetSwitch
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5003UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetState,
                    State = 3
                });
                Assert.Equal(5003UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5004UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetState,
                    State = 2
                });
                Assert.Equal(5004UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5004UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.ResetSwitch
                });
                Assert.Equal(5004UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 3. available_list
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5005UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.UpdateAvailableList,
                    AvailableList = new SP_INTERACTIVE_OP_ARG_UPDATE_AVAILABLE_LIST
                    {
                        AvailableList = { true, false, true }
                    }
                });
                Assert.Equal(5005UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 4. state_multi
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5006UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetStateMulti,
                    StateMulti = new SP_INTERACTIVE_OP_ARG_SET_STATE_MULTI
                    {
                        StateMulti = { 1, 2, 0, 4 }
                    }
                });
                Assert.Equal(5006UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 5. horn_finish_id
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5007UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.InteractHorn,
                    HornFinishId = new SP_INTERACTIVE_OP_ARG_SET_INTERACT_HORN { FinishId = 42 }
                });
                Assert.Equal(5007UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 6. ls_enable
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5008UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetLsEnable,
                    LsEnable = new SP_INTERACTIVE_OP_ARG_SET_LS_ENABLE { IsEnable = true }
                });
                Assert.Equal(5008UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 7. moving_platform (valid + negative CurPosIndex clamped to 0)
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5009UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.UpdateMovingPlatform,
                    MovingPlatform = new SP_INTERACTIVE_OP_ARG_UPDATE_MOVING_PLATFORM
                    {
                        State = 1,
                        CurPosIndex = 3
                    }
                });
                Assert.Equal(5009UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5010UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.UpdateMovingPlatform,
                    MovingPlatform = new SP_INTERACTIVE_OP_ARG_UPDATE_MOVING_PLATFORM
                    {
                        State = 0,
                        CurPosIndex = -5
                    }
                });
                Assert.Equal(5010UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 8. set_checkpoint (set one, set+clear another)
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5011UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                    SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
                });
                Assert.Equal(5011UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5012UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                    SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = false }
                });
                Assert.Equal(5012UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5012UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetCheckpoint,
                    SetCheckpoint = new SP_INTERACTIVE_OP_ARG_SET_CHECKPOINT { IsClear = true }
                });
                Assert.Equal(5012UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 9. modify_map_var_by_index -> emits SC_SCENE_UPDATE_MAP_VAR + SC_SCENE_INTERACT_SP_INTERACTIVE
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5013UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.ModifyMapVarByIndex,
                    ModifyMapVarByIndex = new SP_INTERACTIVE_OP_ARG_MODIFY_MAP_VAR_BY_INDEX
                    {
                        Index = { 10, 20 },
                        Value = { 100L, -5L }
                    }
                });
                var mapVarMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>(client);
                var mapVarUpdate = mapVarMsgs.OfType<SC_SCENE_UPDATE_MAP_VAR>().Single();
                Assert.Equal("map01", mapVarUpdate.MapName);
                Assert.Equal(100L, mapVarUpdate.MapVars[10]);
                Assert.Equal(-5L, mapVarUpdate.MapVars[20]);
                Assert.Equal(5013UL, mapVarMsgs.OfType<SC_SCENE_INTERACT_SP_INTERACTIVE>().Single().ObjId);

                // 10. push_related_target_state_by_index (ignores negative index)
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5014UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetRelatedTargetStateByIndex,
                    PushRelatedTargetStateByIndex = new SP_INTERACTIVE_OP_ARG_SET_RELATED_TARGET_STATE_BY_INDEX
                    {
                        Index = { 0, 2, -1 },
                        Value = { 5, 9, 99 }
                    }
                });
                Assert.Equal(5014UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 11. set_bitmap_bit (deduplicates, sorts, and guards out-of-range bits)
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE
                {
                    ObjId = 5015UL,
                    OpType = SP_INTERACTIVE_OP_TYPE.SetBitmapBit,
                    SetBitmapBit = new SP_INTERACTIVE_OP_ARG_SET_BITMAP_BIT
                    {
                        BitIndex = { 12, 0, 5, 5, -2, 99_999 }
                    }
                });
                Assert.Equal(5015UL, (await client.ExpectAsync<SC_SCENE_INTERACT_SP_INTERACTIVE>()).ObjId);

                // 12. Batch CS_SCENE_INTERACT_SP_INTERACTIVE_LIST
                await client.SendAsync(new CS_SCENE_INTERACT_SP_INTERACTIVE_LIST
                {
                    InteractList =
                    {
                        new CS_SCENE_INTERACT_SP_INTERACTIVE { ObjId = 5016UL, OpType = SP_INTERACTIVE_OP_TYPE.IronActive },
                        new CS_SCENE_INTERACT_SP_INTERACTIVE { ObjId = 5017UL, OpType = SP_INTERACTIVE_OP_TYPE.IronComplete },
                        new CS_SCENE_INTERACT_SP_INTERACTIVE { ObjId = 5018UL, OpType = SP_INTERACTIVE_OP_TYPE.ErosionScan }
                    }
                });
                var listMsgs = await CollectUntilAsync<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>(client);
                var listResp = listMsgs.OfType<SC_SCENE_INTERACT_SP_INTERACTIVE_LIST>().Single();
                Assert.Equal([true, true, true], listResp.InteractResult);
                Assert.Equal(3, listMsgs.OfType<SC_SCENE_INTERACT_SP_INTERACTIVE>().Count());

                await DrainWithPingBarrierAsync(client);
                await app.StopAsync();
            }

            // --- Phase 2: Restart server and verify full disk persistence + SC_SCENE_SYNC_CUR_MAP_VAR resync ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var app2 = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await app2.StartAsync();

                var assets = app2.Services.GetRequiredService<AssetManager>();
                var store = app2.Services.GetRequiredService<IPlayerStore>();

                await using var client2 = new HeadlessClient();
                await client2.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client2.LoginAndCollectInitialSyncAsync(uid);

                var mapVarResync = resync.OfType<SC_SCENE_SYNC_CUR_MAP_VAR>().Single();
                Assert.Equal("map01", mapVarResync.MapName);
                Assert.Equal(100L, mapVarResync.MapVars[10]);
                Assert.Equal(-5L, mapVarResync.MapVars[20]);

                var saved = await store.LoadIfExistsAsync(uid, assets);
                Assert.NotNull(saved);
                var sp = saved!.WorldPois.SpInteractives;
                Assert.Equal(10_000UL, sp[$"{sceneNumId}:5001"].HpRatio);
                Assert.Equal(0UL, sp[$"{sceneNumId}:5002"].HpRatio);
                Assert.Equal(1, sp[$"{sceneNumId}:5002"].State);
                Assert.Equal(3, sp[$"{sceneNumId}:5003"].State);
                Assert.Equal(0, sp[$"{sceneNumId}:5004"].State);
                Assert.Equal([true, false, true], sp[$"{sceneNumId}:5005"].AvailableList);
                Assert.Equal([1, 2, 0, 4], sp[$"{sceneNumId}:5006"].StateMulti);
                Assert.Equal(42, sp[$"{sceneNumId}:5007"].HornFinishId);
                Assert.True(sp[$"{sceneNumId}:5008"].LsEnabled);
                Assert.Equal(1, sp[$"{sceneNumId}:5009"].MovingPlatformState);
                Assert.Equal(3, sp[$"{sceneNumId}:5009"].MovingPlatformPosIndex);
                Assert.Equal(0, sp[$"{sceneNumId}:5010"].MovingPlatformPosIndex);
                Assert.Equal(5, sp[$"{sceneNumId}:5014"].RelatedTargetStates![0]);
                Assert.Equal(9, sp[$"{sceneNumId}:5014"].RelatedTargetStates![2]);
                Assert.False(sp[$"{sceneNumId}:5014"].RelatedTargetStates!.ContainsKey(-1));
                Assert.Equal([0, 5, 12], sp[$"{sceneNumId}:5015"].BitmapBits);
                Assert.Equal(1, sp[$"{sceneNumId}:5016"].State);
                Assert.Equal(2, sp[$"{sceneNumId}:5017"].State);
                Assert.Equal(1, sp[$"{sceneNumId}:5018"].State);

                Assert.True(saved.WorldPois.SpCheckpoints.ContainsKey($"{sceneNumId}:5011"));
                Assert.False(saved.WorldPois.SpCheckpoints.ContainsKey($"{sceneNumId}:5012"));

                await app2.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task SpaceshipDailyGifts_LoginSyncPresentCharInfo_RecvGiftEndToEnd_IdempotentAndPersists()
    {
        var storeDir = TestPaths.CreateTempDir("tracka_spaceship_gifts");
        const string uid = "trkagift01";
        const string pelicaCharId = "chr_0004_pelica";
        const string pelicaGiftItemId = "item_bottled_rec_hp_2";

        try
        {
            long creditsAfterFirstClaim;
            long giftItemAfterFirstClaim;

            // --- Phase 1: Login sync emits SC_SPACESHIP_PRESENT_CHAR_INFO; receiving gift grants reward + updates state ---
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                var assets = app.Services.GetRequiredService<AssetManager>();
                var sessions = app.Services.GetRequiredService<SessionRegistry>();
                var inventory = app.Services.GetRequiredService<InventoryService>();
                var creditItemId = string.IsNullOrWhiteSpace(assets.Extracted.SpaceshipConst.CreditItemId)
                    ? "item_spaceship_credit"
                    : assets.Extracted.SpaceshipConst.CreditItemId;

                await using var client = new HeadlessClient();
                await client.ConnectAsync("127.0.0.1", gamePort1);
                var initialSync = await client.LoginAndCollectInitialSyncAsync(uid);

                var shipSync = initialSync.OfType<SC_SPACESHIP_SYNC>().Single();
                var presentInfo = initialSync.OfType<SC_SPACESHIP_PRESENT_CHAR_INFO>().Single();

                Assert.True(presentInfo.GiftInfos.Count >= 30,
                    $"Expected >=30 eligible operators in SC_SPACESHIP_PRESENT_CHAR_INFO, got {presentInfo.GiftInfos.Count}.");
                Assert.DoesNotContain(presentInfo.GiftInfos, g => g.CharId is "chr_0002_endminm" or "chr_0003_endminf" or "chr_9000_endmin");
                Assert.All(presentInfo.GiftInfos, g =>
                {
                    Assert.StartsWith("reward_gift_", g.RewardId, StringComparison.Ordinal);
                    Assert.True(assets.Extracted.Rewards.ContainsKey(g.RewardId), $"Unknown rewardId '{g.RewardId}' for {g.CharId}.");
                });

                var pelicaGift = Assert.Single(presentInfo.GiftInfos, g => g.CharId == pelicaCharId);
                Assert.Equal("reward_gift_pelica_1", pelicaGift.RewardId);
                var pelicaCharSync = Assert.Single(shipSync.Chars, c => c.CharId == pelicaCharId);
                Assert.False(pelicaCharSync.IsPresented);
                Assert.Equal("reward_gift_pelica_1", pelicaCharSync.TempRewardId);

                Assert.True(sessions.TryGet(uid, out var liveCtx) && liveCtx is not null);
                var creditsBefore = liveCtx!.Player.Wallet.GetValueOrDefault(creditItemId) + inventory.GetItemCount(liveCtx.Player, creditItemId);
                var giftItemBefore = inventory.GetItemCount(liveCtx.Player, pelicaGiftItemId);

                // Claim daily gift from Perlica
                await client.SendAsync(new CS_SPACESHIP_RECV_GIFT_FROM_CHAR { CharId = pelicaCharId });
                var recvMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_CHAR>(client);

                var recvResp = recvMsgs.OfType<SC_SPACESHIP_RECV_GIFT_FROM_CHAR>().Single();
                Assert.Equal(pelicaCharId, recvResp.CharId);

                var updatedPresentInfo = recvMsgs.OfType<SC_SPACESHIP_PRESENT_CHAR_INFO>().Single();
                Assert.DoesNotContain(updatedPresentInfo.GiftInfos, g => g.CharId == pelicaCharId);
                Assert.Equal(presentInfo.GiftInfos.Count - 1, updatedPresentInfo.GiftInfos.Count);

                var modChar = recvMsgs.OfType<SC_SPACESHIP_MODIFY_CHAR>().Single().Chars.Single(c => c.CharId == pelicaCharId);
                Assert.True(modChar.IsPresented);
                Assert.Equal("", modChar.TempRewardId);

                creditsAfterFirstClaim = liveCtx.Player.Wallet.GetValueOrDefault(creditItemId) + inventory.GetItemCount(liveCtx.Player, creditItemId);
                giftItemAfterFirstClaim = inventory.GetItemCount(liveCtx.Player, pelicaGiftItemId);
                Assert.True(creditsAfterFirstClaim > creditsBefore, "Expected spaceship credits to increase on gift receipt.");
                Assert.True(giftItemAfterFirstClaim > giftItemBefore, $"Expected '{pelicaGiftItemId}' reward item to be granted.");

                // Duplicate claim must be idempotent (responds cleanly, grants nothing extra).
                await client.SendAsync(new CS_SPACESHIP_RECV_GIFT_FROM_CHAR { CharId = pelicaCharId });
                var dupMsgs = await CollectUntilAsync<SC_SPACESHIP_MODIFY_CHAR>(client);
                Assert.Equal(pelicaCharId, dupMsgs.OfType<SC_SPACESHIP_RECV_GIFT_FROM_CHAR>().Single().CharId);
                Assert.DoesNotContain(dupMsgs.OfType<SC_SPACESHIP_PRESENT_CHAR_INFO>().Single().GiftInfos, g => g.CharId == pelicaCharId);
                Assert.Equal(creditsAfterFirstClaim,
                    liveCtx.Player.Wallet.GetValueOrDefault(creditItemId) + inventory.GetItemCount(liveCtx.Player, creditItemId));
                Assert.Equal(giftItemAfterFirstClaim, inventory.GetItemCount(liveCtx.Player, pelicaGiftItemId));

                await DrainWithPingBarrierAsync(client);
                await app.StopAsync();
            }

            // --- Phase 2: Restart server and verify claimed state persists + daily reset helper works ---
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var app2 = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await app2.StartAsync();
                var assets = app2.Services.GetRequiredService<AssetManager>();
                var store = app2.Services.GetRequiredService<IPlayerStore>();

                await using var client2 = new HeadlessClient();
                await client2.ConnectAsync("127.0.0.1", gamePort2);
                var resync = await client2.LoginAndCollectInitialSyncAsync(uid);

                var reShip = resync.OfType<SC_SPACESHIP_SYNC>().Single();
                var rePelica = Assert.Single(reShip.Chars, c => c.CharId == pelicaCharId);
                Assert.True(rePelica.IsPresented);
                Assert.Equal("", rePelica.TempRewardId);

                var rePresentInfo = resync.OfType<SC_SPACESHIP_PRESENT_CHAR_INFO>().Single();
                Assert.DoesNotContain(rePresentInfo.GiftInfos, g => g.CharId == pelicaCharId);

                // Verify UTC day rollover resets IsPresented and restores TempRewardId.
                var loaded = await store.LoadIfExistsAsync(uid, assets);
                Assert.NotNull(loaded);
                loaded!.Spaceship.LastGiftResetDayUtc = 20200101;
                SpaceshipHandlers.EnsureDailyGiftState(loaded, assets);
                Assert.False(loaded.Spaceship.Chars[pelicaCharId].IsPresented);
                Assert.Equal("reward_gift_pelica_1", loaded.Spaceship.Chars[pelicaCharId].TempRewardId);
                var resetInfo = SpaceshipHandlers.BuildPresentCharInfoMessage(loaded, assets);
                Assert.Contains(resetInfo.GiftInfos, g => g.CharId == pelicaCharId && g.RewardId == "reward_gift_pelica_1");

                await app2.StopAsync();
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
        EnableAdminConsole = false
    };

    private static (int ConfPort, int GamePort, int AdminPort) ReserveThreeDistinctPorts()
    {
        var p1 = TestPaths.ReserveFreePort();
        var p2 = TestPaths.ReserveFreePort();
        while (p2 == p1)
            p2 = TestPaths.ReserveFreePort();
        var p3 = TestPaths.ReserveFreePort();
        while (p3 == p1 || p3 == p2)
            p3 = TestPaths.ReserveFreePort();
        return (p1, p2, p3);
    }

    private static async Task<List<IMessage>> CollectUntilAsync<TTarget>(
        HeadlessClient client,
        TimeSpan? timeout = null) where TTarget : class, IMessage
    {
        var msgs = new List<IMessage>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(TTarget).Name}.");

            msgs.Add(item.Value.Message);
            if (item.Value.Message is TTarget)
                return msgs;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(TTarget).Name}.");
    }

    private static async Task<List<IMessage>> DrainWithPingBarrierAsync(HeadlessClient client)
    {
        var ts = Interlocked.Increment(ref _pingCounter);
        await client.SendAsync(new CS_PING { ClientTs = ts });

        var msgs = new List<IMessage>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException("Connection closed while draining with ping barrier.");

            if (item.Value.Message is SC_PING ping && ping.ClientTs == ts)
                return msgs;

            msgs.Add(item.Value.Message);
        }

        throw new TimeoutException($"Timed out waiting for SC_PING barrier {ts}.");
    }

    private static void CleanupDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore transient file locks on Windows temp cleanup.
        }
    }
}
