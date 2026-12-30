using System.Text;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class GameplayE2ETests
{
    [Fact]
    public async Task AuthValidation_RejectsWrongVersionAndInvalidUid()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("auth");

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

            // Wrong client version -> ErrCommonClientVersionNotEqual
            await using (var c1 = new HeadlessClient())
            {
                await c1.ConnectAsync("127.0.0.1", gamePort);
                await c1.SendAsync(new CS_LOGIN { Uid = "10001", ClientVersion = "1.6.3" });
                var err = await c1.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrCommonClientVersionNotEqual, err.ErrorCode);
            }

            // Invalid UID (non-alphanumeric) -> ErrLoginFirstPackage
            await using (var c2 = new HeadlessClient())
            {
                await c2.ConnectAsync("127.0.0.1", gamePort);
                await c2.SendAsync(new CS_LOGIN { Uid = "bad_uid!", ClientVersion = "1.7.2" });
                var err = await c2.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrLoginFirstPackage, err.ErrorCode);
            }

            // Corrupted CRC32 frame -> server disconnects cleanly without crashing
            await using (var c3 = new HeadlessClient())
            {
                await c3.ConnectAsync("127.0.0.1", gamePort);
                var badFrame = PacketFrameCodec.Encode(
                    (int)CSMessageID.CsLogin, 1, 0,
                    new CS_LOGIN { Uid = "valid123", ClientVersion = "1.7.2" });
                badFrame[^1] ^= 0xFF; // corrupt body byte to break CRC32
                await c3.SendRawAsync(badFrame);
                var resp = await c3.ReadNextAsync(TimeSpan.FromSeconds(3));
                Assert.Null(resp);
            }

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task FullM0GameplayFlow_LoginSceneMoveTeleportTeamsGacha_WorksEndToEnd()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gameplay");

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

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);

            // 1. Login & verify all 16 sync systems
            var sync = await client.LoginAndCollectInitialSyncAsync("e2e10001");
            Assert.Contains(sync, m => m is SC_LOGIN l && l.Uid == "e2e10001");
            Assert.Contains(sync, m => m is SC_SYNC_BASE_DATA);
            Assert.Contains(sync, m => m is SC_SYNC_ALL_GAME_VAR);
            Assert.Contains(sync, m => m is SC_SYNC_ALL_UNLOCK u && u.UnlockSystems.Count > 50);
            Assert.Contains(sync, m => m is SC_SYNC_ALL_BITSET b && b.Bitset.Count == 134);
            Assert.Contains(sync, m => m is SC_SYNC_FULL_DUNGEON_STATUS d && d.CurStamina >= 200);
            Assert.Contains(sync, m => m is SC_DOMAIN_DEVELOPMENT_SYSTEM_SYNC dd && dd.Domains.Count > 0);
            Assert.Contains(sync, m => m is SC_FACTORY_SYNC);
            Assert.Contains(sync, m => m is SC_FACTORY_SYNC_SCOPE);
            Assert.Contains(sync, m => m is SC_FACTORY_SYNC_CHAPTER);
            Assert.Contains(sync, m => m is SC_FACTORY_HS);
            Assert.Contains(sync, m => m is SC_ADVENTURE_SYNC_ALL);
            Assert.Contains(sync, m => m is SC_FRIEND_PERSONAL_DATA_SYNC);
            Assert.Contains(sync, m => m is SC_SYNC_ALL_MISSION);
            Assert.Contains(sync, m => m is SC_SPACESHIP_SYNC);
            Assert.Contains(sync, m => m is SC_SYNC_WALLET w && w.MoneyList.Any(x => x.Id == "item_diamond"));

            var itemBagSync = sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
            Assert.True(itemBagSync.Depot[1].InstList.Count >= 30);
            Assert.True(itemBagSync.Depot[4].StackableItems.Count > 0);

            var charBagSync = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            Assert.Equal(7, charBagSync.TeamInfo.Count);
            Assert.True(charBagSync.CharInfo.Count >= 30);
            Assert.Equal(0, charBagSync.CurrTeamIndex);

            var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();
            Assert.Equal(21, gachaSync.CharGachaPool.GachaPoolInfos.Count);
            Assert.Equal(25, gachaSync.WeaponGachaPool.GachaPoolInfos.Count);

            var enterScene = sync.OfType<SC_ENTER_SCENE_NOTIFY>().Single();

            // 2. Ping, FlushSync, FriendChat, and CS_MERGE_MSG
            await client.SendMergedAsync(
                new CS_PING { ClientTs = 12345 },
                new CS_FLUSH_SYNC { ClientTs = 12346 },
                new CS_FRIEND_CHAT_LIST_SIMPLE_SYNC());
            var ping = await client.ExpectAsync<SC_PING>();
            Assert.Equal(12345UL, ping.ClientTs);
            var flush = await client.ExpectAsync<SC_FLUSH_SYNC>();
            Assert.Equal(12346UL, flush.ClientTs);
            await client.ExpectAsync<SC_FRIEND_CHAT_LIST_SIMPLE_SYNC>();

            // 3. Scene load finish -> SC_SELF_SCENE_INFO + SC_OBJECT_ENTER_VIEW
            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = enterScene.SceneNumId });
            var selfScene = await client.ExpectAsync<SC_SELF_SCENE_INFO>();
            Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrEnterScene, selfScene.SelfInfoReason);
            Assert.Equal(4, selfScene.Detail.CharList.Count);
            Assert.All(selfScene.Detail.CharList, c => Assert.True(c.BattleInfo.SkillList.Count > 0));
            var enterView = await client.ExpectAsync<SC_OBJECT_ENTER_VIEW>();
            Assert.True(enterView.Detail.MonsterList.Count > 0);

            // 4. Move leader (MotionWalk)
            var leaderId = selfScene.TeamInfo.CurLeaderId;
            await client.SendAsync(new CS_MOVE_OBJECT_MOVE
            {
                MoveInfo =
                {
                    new MOVE_OBJECT_MOVE_INFO
                    {
                        Objid = leaderId,
                        SceneNumId = enterScene.SceneNumId,
                        MotionInfo = new MOTION_INFO
                        {
                            Position = new VECTOR { X = 12.5f, Y = 34.5f, Z = -56.25f },
                            Rotation = new VECTOR { X = 0f, Y = 90f, Z = 0f },
                            State = MOTION_STATE.MotionWalk
                        }
                    }
                }
            });

            // 5. Teleport using a real TeleportValidation entry (verifies PassThroughData forwarding)
            var tpEntry = assets.TeleportValidations.Values.First(t => !string.IsNullOrEmpty(t.SceneId) && assets.LevelsByStrId.ContainsKey(t.SceneId!));
            var targetLevelNumId = assets.LevelsByStrId[tpEntry.SceneId!].IdNum;
            var tpPassThrough = new PASS_THROUGH_DATA { IntArgs = { 1, 2, 3, 99 }, StrArgs = { "tp" } };
            await client.SendAsync(new CS_SCENE_TELEPORT
            {
                SceneNumId = targetLevelNumId,
                TpPosId = tpEntry.Id,
                PassThroughData = tpPassThrough
            });
            var tpBegin = await client.ExpectAsync<SC_CHANGE_SCENE_BEGIN_NOTIFY>();
            var tpEnter = await client.ExpectAsync<SC_ENTER_SCENE_NOTIFY>();
            Assert.Equal(targetLevelNumId, tpBegin.SceneNumId);
            Assert.Equal(tpEntry.Position.X, tpEnter.Position.X, 3);
            Assert.Equal(tpEntry.Position.Z, tpEnter.Position.Z, 3);
            Assert.Equal(new long[] { 1, 2, 3, 99 }, tpBegin.PassThroughData.IntArgs);
            Assert.Equal(new long[] { 1, 2, 3, 99 }, tpEnter.PassThroughData.IntArgs);

            // 5b. Repatriate sends SC_SCENE_REPATRIATE + in-scene SC_SCENE_TELEPORT with PassThroughData intact
            var tpLevelCfg = assets.LevelsByNumId[targetLevelNumId];
            var repPassThrough = new PASS_THROUGH_DATA { IntArgs = { 3, 0, 77, 1 } };
            await client.SendAsync(new CS_SCENE_REPATRIATE
            {
                SceneNumId = targetLevelNumId,
                RepatriateSource = 3,
                PassThroughData = repPassThrough
            });
            var repNotify = await client.ExpectAsync<SC_SCENE_REPATRIATE>();
            var repTp = await client.ExpectAsync<SC_SCENE_TELEPORT>();
            Assert.Equal(targetLevelNumId, repNotify.SceneNumId);
            Assert.Equal(3, repNotify.RepatriateSource);
            Assert.Equal(SCENE_CHECKPOINT_TYPE.LevelStartPoint, repNotify.UsingPointType);
            Assert.Equal(targetLevelNumId, repTp.SceneNumId);
            Assert.Equal(SceneService.TeleportReasonServerRepatriate, repTp.TeleportReason);
            Assert.True(repTp.TpUuid > 0);
            Assert.Equal(tpLevelCfg.PlayerInitPos.X, repTp.Position.X, 3);
            Assert.Equal(tpLevelCfg.PlayerInitPos.Z, repTp.Position.Z, 3);
            Assert.Equal(new long[] { 3, 0, 77, 1 }, repTp.PassThroughData.IntArgs);
            await client.SendAsync(new CS_SCENE_TELEPORT_FINISH { TpUuid = repTp.TpUuid });

            // 6. 7-Team management (configure Team 2, UTF-8 rename, switch active team, switch leader)
            var fourChars = charBagSync.CharInfo.Take(4).Select(c => c.Objid).ToList();
            var setTeamReq = new CS_CHAR_BAG_SET_TEAM { TeamIndex = 1, LeaderId = fourChars[2] };
            setTeamReq.CharTeam.AddRange(fourChars);
            await client.SendAsync(setTeamReq);
            var setTeamResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM>();
            Assert.Equal(1, setTeamResp.TeamIndex);
            Assert.Equal(fourChars[2], setTeamResp.LeaderId);

            // UTF-8 Chinese name > 15 bytes -> safe truncation
            const string longCnName = "终末地主力测试队伍超长名字";
            await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_NAME { TeamIndex = 1, TeamName = longCnName });
            var nameResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM_NAME>();
            Assert.True(Encoding.UTF8.GetByteCount(nameResp.TeamName) <= 15);
            Assert.Equal("终末地主力", nameResp.TeamName); // 5 Chinese chars = 15 UTF-8 bytes exact!

            await client.SendAsync(new CS_CHAR_BAG_SET_CURR_TEAM_INDEX { TeamIndex = 1, LeaderId = fourChars[1] });
            var currIdxResp = await client.ExpectAsync<SC_CHAR_BAG_SET_CURR_TEAM_INDEX>();
            Assert.Equal(1, currIdxResp.CurrTeamIndex);
            var afterTeamSwitchScene = await client.ExpectAsync<SC_SELF_SCENE_INFO>();
            Assert.Equal((int)SELF_INFO_REASON_TYPE.SlrChangeTeam, afterTeamSwitchScene.SelfInfoReason);
            Assert.Equal(fourChars[1], afterTeamSwitchScene.TeamInfo.CurLeaderId);

            await client.SendAsync(new CS_CHAR_BAG_SET_TEAM_LEADER
            {
                TeamType = CHAR_BAG_TEAM_TYPE.Main,
                TeamIndex = 1,
                Leaderid = fourChars[3]
            });
            var leaderResp = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM_LEADER>();
            Assert.Equal(fourChars[3], leaderResp.Leaderid);
            var afterLeaderScene = await client.ExpectAsync<SC_SELF_SCENE_INFO>();
            Assert.Equal(fourChars[3], afterLeaderScene.TeamInfo.CurLeaderId);

            // Emptying non-active team (index 0) succeeds
            await client.SendAsync(new CS_CHAR_BAG_SET_TEAM { TeamIndex = 0 });
            var clearTeam0 = await client.ExpectAsync<SC_CHAR_BAG_SET_TEAM>();
            Assert.Empty(clearTeam0.CharTeam);
            Assert.Equal(0UL, clearTeam0.LeaderId);

            // Confirm gacha pool version request
            var charPool = assets.GachaConfig.Pools.First(p => p.GachaType == 0 && p.FeaturedIds.Count > 0);
            await client.SendAsync(new CS_GACHA_CONFIRM_GACHA_POOL_VERSION_REQ
            {
                GachaType = 0,
                GachaPoolId = charPool.Id
            });
            var confirmedPool = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
            Assert.True(confirmedPool.GachaPoolRoleData.GachaPoolVersionConfirmed);

            // 7. Gacha 1.7.2: 120 pulls on featured char pool (hard guarantee) + 80 pulls on featured weapon pool
            for (var i = 0; i < 12; i++)
            {
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = charPool.Id
                });
                var pullRes = await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                Assert.Equal(10, pullRes.FinalResults.Count);
                var roleUpdate = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal((i + 1) * 10, roleUpdate.GachaPoolRoleData.TotalPullCount);
                if (i == 11)
                {
                    Assert.True(roleUpdate.GachaPoolRoleData.Star6GotCount >= 1);
                    Assert.True(roleUpdate.GachaPoolRoleData.UpGotCount >= 1);
                }
            }

            var wpnPool = assets.GachaConfig.Pools.First(p => p.GachaType == 1 && p.FeaturedIds.Count > 0);
            for (var i = 0; i < 8; i++)
            {
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 1,
                    GachaPoolId = wpnPool.Id
                });
                var pullRes = await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                Assert.Equal(10, pullRes.FinalResults.Count);
                var roleUpdate = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal((i + 1) * 10, roleUpdate.GachaPoolRoleData.TotalPullCount);
                if (i == 7)
                {
                    Assert.True(roleUpdate.GachaPoolRoleData.Star6GotCount >= 1);
                    Assert.True(roleUpdate.GachaPoolRoleData.UpGotCount >= 1);
                }
            }

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task GachaConfig_HotReload_UnlockAllFalse_UnlocksNewCharOnPull()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var tempAssets = TestPaths.CreateTempDir("assets_hotreload");
        var storeDir = TestPaths.CreateTempDir("store_hotreload");

        try
        {
            TestPaths.CopyDirectory(TestPaths.AssetsDir, tempAssets);

            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = tempAssets,
                StoreDir = storeDir,
                EnableHotReload = true,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            Assert.True(assets.GachaConfig.UnlockAllChars);

            // Modify GachaConfig.json on disk to unlock_all_chars=false and verify hot reload picks it up
            var gachaConfigPath = Path.Combine(tempAssets, "configs", "GachaConfig.json");
            var cfgText = await File.ReadAllTextAsync(gachaConfigPath);
            cfgText = cfgText.Replace("\"unlock_all_chars\": true", "\"unlock_all_chars\": false");
            await File.WriteAllTextAsync(gachaConfigPath, cfgText);

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (assets.GachaConfig.UnlockAllChars && DateTime.UtcNow < deadline)
                await Task.Delay(50);

            Assert.False(assets.GachaConfig.UnlockAllChars);

            // New UID should start with only 4 starter chars, and pulling should send SC_CHAR_BAG_ADD_CHAR
            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync("starter01");
            var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            Assert.Equal(4, charBag.CharInfo.Count);

            var charPool = assets.GachaConfig.Pools.First(p => p.GachaType == 0);
            await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
            {
                GachaType = 0,
                GachaPoolId = charPool.Id
            });
            var pullRes = await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
            Assert.Equal(10, pullRes.FinalResults.Count);
            Assert.Contains(pullRes.FinalResults, r => r.IsNew);
            Assert.Contains(client.ReceivedLog, x => x.Message is SC_CHAR_BAG_ADD_CHAR);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempAssets))
                Directory.Delete(tempAssets, recursive: true);
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }
}
