using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Options;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class MultiplayerAndSocialE2ETests
{
    private const int GameIdBlackjack = 1;
    private const int GameIdDemo = 2;
    private const int GameIdDoudizhu = 3;
    private const int MatchGameTypeDemo = 1;
    private const int MatchGameTypeBlackjack = 2;
    private const int BitsetRoomGameDoneNewbieGuide = 132;
    private const string RewardCardGameGoldItemId = "item_cardgame_gold_1";
    private const string RewardCardGameTokenItemId = "item_activity_cardgame_token_1";

    private static ulong _pingCounter = 650_000;

    [Fact]
    public async Task MultiplayerInfra_UniqueRoleIds_DuplicateLoginKick_AndPublicHostServerList()
    {
        var storeDir = TestPaths.CreateTempDir("mp_infra_e2e");
        const string aliceUid = "mpalice1";
        const string bobUid = "mpbob001";
        const string publicHost = "100.64.0.42";

        try
        {
            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            var options1 = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort1}",
                GameAddr = $"0.0.0.0:{gamePort1}",
                AdminAddr = $"127.0.0.1:{adminPort1}",
                PublicHost = publicHost,
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true
            };

            await using (var app = ServerHostFactory.CreateApp(options1))
            {
                await app.StartAsync();

                using var confHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{confPort1}") };
                var listResp = await confHttp.GetAsync("/get_server_list");
                Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
                using (var doc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
                {
                    var servers = doc.RootElement.GetProperty("servers");
                    Assert.Equal(1, servers.GetArrayLength());
                    Assert.Equal(publicHost, servers[0].GetProperty("addr").GetString());
                    Assert.Equal(gamePort1, servers[0].GetProperty("port").GetInt32());
                }

                await using var alice1 = new HeadlessClient();
                await alice1.ConnectAsync("127.0.0.1", gamePort1);
                var alice1Sync = await alice1.LoginAndCollectInitialSyncAsync(aliceUid);
                var alice1Base = alice1Sync.OfType<SC_SYNC_BASE_DATA>().Single();
                Assert.Equal(1UL, alice1Base.Roleid);
                Assert.Equal("1", alice1Base.ShortId);

                // Keep alice1 connected while bob logs in concurrently.
                await using var bob = new HeadlessClient();
                await bob.ConnectAsync("127.0.0.1", gamePort1);
                var bobSync = await bob.LoginAndCollectInitialSyncAsync(bobUid);
                var bobBase = bobSync.OfType<SC_SYNC_BASE_DATA>().Single();
                Assert.Equal(2UL, bobBase.Roleid);
                Assert.Equal("2", bobBase.ShortId);
                Assert.NotEqual(alice1Base.Roleid, bobBase.Roleid);
                Assert.NotEqual(alice1Base.ShortId, bobBase.ShortId);

                // Second TCP login for alice should kick the first session.
                await using var alice2 = new HeadlessClient();
                await alice2.ConnectAsync("127.0.0.1", gamePort1);
                var alice2Sync = await alice2.LoginAndCollectInitialSyncAsync(aliceUid);
                var alice2Base = alice2Sync.OfType<SC_SYNC_BASE_DATA>().Single();
                Assert.Equal(1UL, alice2Base.Roleid);
                Assert.Equal("1", alice2Base.ShortId);

                await AssertDisconnectedAsync(alice1, TimeSpan.FromSeconds(5));
                await DrainWithPingBarrierAsync(alice2);
                await DrainWithPingBarrierAsync(bob);

                await app.StopAsync();
            }

            // Restart and confirm RoleId/ShortId persistence.
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            var options2 = CreateOptions(confPort2, gamePort2, adminPort2, storeDir);
            options2.PublicHost = publicHost;

            await using (var restartedApp = ServerHostFactory.CreateApp(options2))
            {
                await restartedApp.StartAsync();

                await using var alice = new HeadlessClient();
                await alice.ConnectAsync("127.0.0.1", gamePort2);
                var aliceBase = (await alice.LoginAndCollectInitialSyncAsync(aliceUid))
                    .OfType<SC_SYNC_BASE_DATA>().Single();
                Assert.Equal(1UL, aliceBase.Roleid);
                Assert.Equal("1", aliceBase.ShortId);

                await using var bob = new HeadlessClient();
                await bob.ConnectAsync("127.0.0.1", gamePort2);
                var bobBase = (await bob.LoginAndCollectInitialSyncAsync(bobUid))
                    .OfType<SC_SYNC_BASE_DATA>().Single();
                Assert.Equal(2UL, bobBase.Roleid);
                Assert.Equal("2", bobBase.ShortId);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task FriendsAndRealtimeChat_TwoClients_LivePush_AndPersistAcrossRestart()
    {
        var storeDir = TestPaths.CreateTempDir("mp_friends_chat_e2e");
        const string aliceUid = "mpfali01";
        const string bobUid = "mpfbob01";
        const string charlieUid = "mpfcha01";
        const string remark = "BestBuddy";
        const string blueprintCode = "BP-TEST-001";

        try
        {
            ulong aliceId;
            ulong bobId;
            ulong charlieId;

            var (confPort1, gamePort1, adminPort1) = ReserveThreeDistinctPorts();
            await using (var app = ServerHostFactory.CreateApp(CreateOptions(confPort1, gamePort1, adminPort1, storeDir)))
            {
                await app.StartAsync();

                await using var alice = new HeadlessClient();
                await alice.ConnectAsync("127.0.0.1", gamePort1);
                aliceId = (await alice.LoginAndCollectInitialSyncAsync(aliceUid))
                    .OfType<SC_SYNC_BASE_DATA>().Single().Roleid;

                await using var bob = new HeadlessClient();
                await bob.ConnectAsync("127.0.0.1", gamePort1);
                bobId = (await bob.LoginAndCollectInitialSyncAsync(bobUid))
                    .OfType<SC_SYNC_BASE_DATA>().Single().Roleid;

                await using var charlie = new HeadlessClient();
                await charlie.ConnectAsync("127.0.0.1", gamePort1);
                charlieId = (await charlie.LoginAndCollectInitialSyncAsync(charlieUid))
                    .OfType<SC_SYNC_BASE_DATA>().Single().Roleid;

                Assert.Equal(3, new[] { aliceId, bobId, charlieId }.Distinct().Count());

                // Search by name / UID
                await alice.SendAsync(new CS_FRIEND_SEARCH_NAME
                {
                    Name = bobUid,
                    Type = FRIEND_SEARCH_NAME_TYPE.Default
                });
                var searchNameRsp = await alice.ExpectAsync<SC_FRIEND_SEARCH_NAME>();
                Assert.Contains(searchNameRsp.StrangerList, s => s.RoleId == bobId);

                // Search by platform role id
                await alice.SendAsync(new CS_FRIEND_SEARCH_PLATFORM_ROLE_ID
                {
                    PlatformRoleId = bobId.ToString()
                });
                var searchPlatformRsp = await alice.ExpectAsync<SC_FRIEND_SEARCH_PLATFORM_ROLE_ID>();
                Assert.Equal(bobId, searchPlatformRsp.Stranger.BaseData.RoleId);
                Assert.Equal(bobId.ToString(), searchPlatformRsp.Stranger.BaseData.ShortId);

                // Recommendations
                await alice.SendAsync(new CS_FRIEND_STRANGER_RECOMMEND_QUERY());
                var recommendRsp = await alice.ExpectAsync<SC_FRIEND_STRANGER_RECOMMEND_QUERY>();
                Assert.Contains(recommendRsp.StrangerList, s => s.BaseData.RoleId == bobId);
                Assert.Contains(recommendRsp.StrangerList, s => s.BaseData.RoleId == charlieId);

                // Friend request submit + live push to bob
                await alice.SendAsync(new CS_FRIEND_REQUEST_SUBMIT { RoleId = bobId });
                var submitMsgs = await CollectUntilAsync<SC_FRIEND_DAILY_SUBMIT_REQUEST_CNT_MODIFY>(alice);
                Assert.Equal(bobId, submitMsgs.OfType<SC_FRIEND_REQUEST_SUBMIT>().Single().RoleId);
                Assert.Equal(1, submitMsgs.OfType<SC_FRIEND_DAILY_SUBMIT_REQUEST_CNT_MODIFY>().Single().Cnt);

                var reqNotify = await bob.ExpectAsync<SC_FRIEND_REQUEST_ADD_NOTIFY>();
                Assert.Equal(aliceId, reqNotify.FriendRequestInfo.StrangerUserInfo.BaseData.RoleId);

                // Friend request accept + live push to alice
                await bob.SendAsync(new CS_FRIEND_REQUEST_ACCEPT { RoleId = aliceId });
                var acceptRsp = await bob.ExpectAsync<SC_FRIEND_REQUEST_ACCEPT>();
                Assert.Equal(aliceId, acceptRsp.FriendInfo.FriendUserInfo.BaseData.RoleId);
                Assert.True(acceptRsp.FriendInfo.FriendUserInfo.BaseData.Online);

                var addNotify = await alice.ExpectAsync<SC_FRIEND_ADD_NOTIFY>();
                Assert.Equal(bobId, addNotify.FriendInfo.FriendUserInfo.BaseData.RoleId);
                Assert.True(addNotify.FriendInfo.FriendUserInfo.BaseData.Online);

                // Modify remark
                await alice.SendAsync(new CS_FRIEND_REMARK_NAME_MODIFY
                {
                    RoleId = bobId,
                    RemarkName = remark
                });
                var remarkRsp = await alice.ExpectAsync<SC_FRIEND_REMARK_NAME_MODIFY>();
                Assert.Equal(bobId, remarkRsp.RoleId);
                Assert.Equal(remark, remarkRsp.RemarkName);

                // Open chat thread
                await alice.SendAsync(new CS_FRIEND_CHAT_CREATE { RoleId = bobId });
                var chatCreateRsp = await alice.ExpectAsync<SC_FRIEND_CHAT_LIST_ADD>();
                Assert.Equal(bobId, chatCreateRsp.Data.RoleId);

                // 1) PresetText
                await alice.SendAsync(new CS_FRIEND_CHAT_MSG_SEND
                {
                    TargetRoleId = bobId,
                    Type = FRIEND_CHAT_MSG_TYPE.PresetText,
                    PresetTextData = new CSD_FRIEND_CHAT_MSG_DATA_PRESET_TEXT { NumId = 101 }
                });
                var presetSender = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(alice);
                var presetSelfNtf = presetSender.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single();
                Assert.True(presetSelfNtf.FromSelf);
                Assert.Equal(bobId, presetSelfNtf.TargetRoleId);
                Assert.Equal(1u, presetSelfNtf.NewestIndex);

                var presetReceiver = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(bob);
                var presetPeerNtf = presetReceiver.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single();
                Assert.False(presetPeerNtf.FromSelf);
                Assert.Equal(aliceId, presetPeerNtf.TargetRoleId);
                Assert.Equal(1u, presetPeerNtf.NewestIndex);

                // 2) Emoji
                await alice.SendAsync(new CS_FRIEND_CHAT_MSG_SEND
                {
                    TargetRoleId = bobId,
                    Type = FRIEND_CHAT_MSG_TYPE.Emoji,
                    EmojiData = new CSD_FRIEND_CHAT_MSG_DATA_EMOJI { NumId = 202 }
                });
                var emojiSender = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(alice);
                Assert.True(emojiSender.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single().FromSelf);
                Assert.Equal(2u, emojiSender.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single().NewestIndex);

                var emojiReceiver = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(bob);
                Assert.False(emojiReceiver.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single().FromSelf);
                Assert.Equal(2u, emojiReceiver.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single().NewestIndex);

                // 3) BluePrint
                await alice.SendAsync(new CS_FRIEND_CHAT_MSG_SEND
                {
                    TargetRoleId = bobId,
                    Type = FRIEND_CHAT_MSG_TYPE.BluePrint,
                    BluePrintData = new CSD_FRIEND_CHAT_MSG_DATA_BLUE_PRINT { SharedCode = blueprintCode }
                });
                var bpSender = await CollectUntilAsync<SC_FRIEND_CHAT_DAILY_BLUE_PRINT_SHARE_CNT_MODIFY>(alice);
                var bpSelfNtf = bpSender.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single();
                Assert.True(bpSelfNtf.FromSelf);
                Assert.Equal(3u, bpSelfNtf.NewestIndex);
                Assert.Equal(1, bpSender.OfType<SC_FRIEND_CHAT_DAILY_BLUE_PRINT_SHARE_CNT_MODIFY>().Single().Cnt);

                var bpReceiver = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(bob);
                var bpPeerNtf = bpReceiver.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single();
                Assert.False(bpPeerNtf.FromSelf);
                Assert.Equal(aliceId, bpPeerNtf.TargetRoleId);
                Assert.Equal(3u, bpPeerNtf.NewestIndex);

                // Bob queries messages & marks read
                await bob.SendAsync(new CS_FRIEND_CHAT_MSG_QUERY { TargetRoleId = aliceId, All = true });
                var msgQuery = await bob.ExpectAsync<SC_FRIEND_CHAT_MSG_QUERY>();
                Assert.Equal(3, msgQuery.MsgList.Count);
                Assert.Equal(FRIEND_CHAT_MSG_TYPE.PresetText, msgQuery.MsgList[0].Type);
                Assert.Equal(101, msgQuery.MsgList[0].PresetTextData.NumId);
                Assert.Equal(FRIEND_CHAT_MSG_TYPE.Emoji, msgQuery.MsgList[1].Type);
                Assert.Equal(202, msgQuery.MsgList[1].EmojiData.NumId);
                Assert.Equal(FRIEND_CHAT_MSG_TYPE.BluePrint, msgQuery.MsgList[2].Type);
                Assert.Equal(blueprintCode, msgQuery.MsgList[2].BluePrintData.SharedCode);
                Assert.All(msgQuery.MsgList, m => Assert.Equal(aliceId, m.OwnerId));

                await bob.SendAsync(new CS_FRIEND_CHAT_MSG_READ { TargetRoleId = aliceId, ReadIndex = 3 });
                var readRsp = await bob.ExpectAsync<SC_FRIEND_CHAT_MSG_READ>();
                Assert.Equal(aliceId, readRsp.TargetRoleId);
                Assert.Equal(3u, readRsp.ReadIndex);

                await bob.SendAsync(new CS_FRIEND_CHAT_LIST_SIMPLE_SYNC());
                var chatListRsp = await bob.ExpectAsync<SC_FRIEND_CHAT_LIST_SIMPLE_SYNC>();
                Assert.Contains(chatListRsp.DataList, d => d.RoleId == aliceId && d.NewestIndex == 3u && d.ReadIndex == 3u);

                // Common friend rank
                await alice.SendAsync(new CS_COMMON_FRIEND_RANK_REQ { UniqueId = "rank_e2e" });
                var rankRsp = await alice.ExpectAsync<SC_COMMON_FRIEND_RANK_RESP>();
                Assert.Contains(rankRsp.FriendRankList, e => e.RoleId == aliceId);
                Assert.Contains(rankRsp.FriendRankList, e => e.RoleId == bobId);

                // Blacklist add/delete on charlie so alice & bob stay friends
                await alice.SendAsync(new CS_FRIEND_BLACK_LIST_ADD { RoleId = charlieId });
                var blAddRsp = await alice.ExpectAsync<SC_FRIEND_BLACK_LIST_MODIFY>();
                Assert.Contains(blAddRsp.AddList, b => b.RoleId == charlieId);

                await alice.SendAsync(new CS_FRIEND_BLACK_LIST_DELETE { RoleId = charlieId });
                var blDelRsp = await alice.ExpectAsync<SC_FRIEND_BLACK_LIST_MODIFY>();
                Assert.Contains(charlieId, blDelRsp.DelList);

                // PSN stubs & social building area check
                await alice.SendAsync(new CS_FRIEND_SET_PSN_ONLY { PsnOnly = true });
                Assert.True((await alice.ExpectAsync<SC_FRIEND_SET_PSN_ONLY>()).PsnOnly);

                await alice.SendAsync(new CS_FRIEND_PSN_AUTHCODE_QUERY
                {
                    AuthCode = "tok_e2e",
                    PsnEnv = "np",
                    QueryType = PSN_AUTHCODE_QUERY_TYPE.PsnFriendlistUpdate
                });
                var psnAuthRsp = await alice.ExpectAsync<SC_FRIEND_PSN_AUTHCODE_QUERY>();
                Assert.Equal(PSN_AUTHCODE_QUERY_TYPE.PsnFriendlistUpdate, psnAuthRsp.QueryType);

                await alice.SendAsync(new CS_FRIEND_CHAT_SOCIAL_BUILDING_CHECK_AREA
                {
                    SceneId = "map01_lv001",
                    Pos = new VECTOR { X = 1f, Y = 2f, Z = 3f }
                });
                var areaRsp = await alice.ExpectAsync<SC_FRIEND_CHAT_SOCIAL_BUILDING_CHECK_AREA>();
                Assert.Equal("map01_lv001", areaRsp.SceneId);
                Assert.True(areaRsp.IsEnable);

                await DrainWithPingBarrierAsync(alice);
                await DrainWithPingBarrierAsync(bob);
                await DrainWithPingBarrierAsync(charlie);
                await app.StopAsync();
            }

            // Restart and verify persistence of friends, remark, chat messages, read index, and PsnOnly
            var (confPort2, gamePort2, adminPort2) = ReserveThreeDistinctPorts();
            await using (var restartedApp = ServerHostFactory.CreateApp(CreateOptions(confPort2, gamePort2, adminPort2, storeDir)))
            {
                await restartedApp.StartAsync();

                await using var alice = new HeadlessClient();
                await alice.ConnectAsync("127.0.0.1", gamePort2);
                var aliceResync = await alice.LoginAndCollectInitialSyncAsync(aliceUid);

                var loginFriendList = aliceResync.OfType<SC_FRIEND_FRIEND_LIST_LOGIN_NOTIFY>().Single();
                Assert.Contains(bobId, loginFriendList.RoleIdList);
                Assert.True(aliceResync.OfType<SC_FRIEND_PERSONAL_DATA_SYNC>().Single().Data.PsnOnly);

                await alice.SendAsync(new CS_FRIEND_LIST_QUERY
                {
                    InfoType = FRIEND_USER_INFO_TYPE.SpaceshipDefault,
                    RoleIdList = { bobId }
                });
                var listQuery = await alice.ExpectAsync<SC_FRIEND_LIST_QUERY>();
                var bobFriend = listQuery.FriendList.Single(f => f.FriendUserInfo.BaseData.RoleId == bobId);
                Assert.Equal(remark, bobFriend.RemarkName);

                await using var bob = new HeadlessClient();
                await bob.ConnectAsync("127.0.0.1", gamePort2);
                _ = await bob.LoginAndCollectInitialSyncAsync(bobUid);

                await bob.SendAsync(new CS_FRIEND_CHAT_MSG_QUERY { TargetRoleId = aliceId, All = true });
                var reMsgQuery = await bob.ExpectAsync<SC_FRIEND_CHAT_MSG_QUERY>();
                Assert.Equal(3, reMsgQuery.MsgList.Count);
                Assert.Equal(101, reMsgQuery.MsgList[0].PresetTextData.NumId);
                Assert.Equal(202, reMsgQuery.MsgList[1].EmojiData.NumId);
                Assert.Equal(blueprintCode, reMsgQuery.MsgList[2].BluePrintData.SharedCode);

                await bob.SendAsync(new CS_FRIEND_CHAT_LIST_SIMPLE_SYNC());
                var reChatList = await bob.ExpectAsync<SC_FRIEND_CHAT_LIST_SIMPLE_SYNC>();
                Assert.Contains(reChatList.DataList, d => d.RoleId == aliceId && d.NewestIndex == 3u && d.ReadIndex == 3u);

                await restartedApp.StopAsync();
            }
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task CrossPlayerGameplay_CardQuery_SpaceshipVisitHelpClue_ExternalMove_ShopAndDepot()
    {
        var storeDir = TestPaths.CreateTempDir("mp_cross_player_e2e");
        const string aliceUid = "mpcali01";
        const string bobUid = "mpcbob01";
        const string aliceSignature = "Hello Endfield!";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var shop = assets.Extracted.Shops.Values
                .Where(s => s.ShopGoodsIds is { Count: > 0 })
                .OrderBy(s => s.ShopId, StringComparer.Ordinal)
                .First();
            var shopId = shop.ShopId;
            var goodsId = shop.ShopGoodsIds![0];

            await using var alice = new HeadlessClient();
            await alice.ConnectAsync("127.0.0.1", gamePort);
            var aliceSync = await alice.LoginAndCollectInitialSyncAsync(aliceUid);
            var aliceId = aliceSync.OfType<SC_SYNC_BASE_DATA>().Single().Roleid;
            var aliceShip = aliceSync.OfType<SC_SPACESHIP_SYNC>().Single();
            Assert.NotEmpty(aliceShip.Rooms);
            var roomId = aliceShip.Rooms[0].Id;
            var aliceCharTemplateId = aliceSync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single().CharInfo[0].Templateid;

            await using var bob = new HeadlessClient();
            await bob.ConnectAsync("127.0.0.1", gamePort);
            var bobSync = await bob.LoginAndCollectInitialSyncAsync(bobUid);
            var bobId = bobSync.OfType<SC_SYNC_BASE_DATA>().Single().Roleid;

            await MakeFriendsAsync(alice, aliceId, bob, bobId);

            // Alice updates business card signature and avatar.
            await alice.SendAsync(new CS_FRIEND_SIGNATURE_MODIFY { Signature = aliceSignature });
            Assert.Equal(aliceSignature, (await alice.ExpectAsync<SC_FRIEND_SIGNATURE_MODIFY>()).Signature);

            await alice.SendAsync(new CS_FRIEND_USER_AVATAR_MODIFY { UserAvatarId = 42 });
            Assert.Equal(42u, (await alice.ExpectAsync<SC_FRIEND_USER_AVATAR_MODIFY>()).UserAvatarId);

            // Bob queries Alice's business card & char showcase.
            await bob.SendAsync(new CS_FRIEND_BUSINESS_CARD_QUERY
            {
                RoleId = aliceId,
                Type = FRIEND_BUSINESS_CARD_TYPE.Friend
            });
            var cardRsp = await bob.ExpectAsync<SC_FRIEND_BUSINESS_CARD_QUERY>();
            Assert.Equal(aliceId, cardRsp.RoleId);
            Assert.NotNull(cardRsp.FriendData);
            Assert.Equal(aliceSignature, cardRsp.FriendData.BaseData.Signature);
            Assert.Equal(aliceId.ToString(), cardRsp.FriendData.BaseData.ShortId);
            Assert.Equal(42, cardRsp.FriendData.BaseData.UserAvatarId);

            await bob.SendAsync(new CS_FRIEND_SROLE_CHAR_QUERY
            {
                RoleId = aliceId,
                TemplateId = { aliceCharTemplateId }
            });
            var charRsp = await bob.ExpectAsync<SC_FRIEND_SROLE_CHAR_QUERY>();
            Assert.Equal(aliceId, charRsp.RoleId);
            Assert.Contains(charRsp.CharData, c => c.TemplateId == aliceCharTemplateId);

            // Bob visits Alice's spaceship.
            await bob.SendAsync(new CS_FRIEND_VISIT_SPACESHIP { RoleId = aliceId });
            var visitMeta = await bob.ExpectAsync<SC_FRIEND_VISIT_SPACESHIP>();
            Assert.Equal(aliceId, visitMeta.RoleId);

            await bob.SendAsync(new CS_SPACESHIP_VISIT_REQ { HostRoleId = aliceId });
            var visitSync = await bob.ExpectAsync<SC_SPACESHIP_VISIT_SYNC>();
            Assert.Equal(aliceId, visitSync.HostRoleId);
            Assert.Equal(aliceId.ToString(), visitSync.HostShortId);

            // External role move live relay.
            await alice.SendAsync(new CS_SWITCH_EXTERNAL_ROLE_MOVE_REPORT
            {
                IsEnable = true,
                Reason = 1,
                RuleId = "e2e_move"
            });
            Assert.True((await alice.ExpectAsync<SC_SWITCH_EXTERNAL_ROLE_MOVE_REPORT>()).IsEnable);

            await bob.SendAsync(new CS_SWITCH_EXTERNAL_ROLE_MOVE_REPORT
            {
                IsEnable = true,
                Reason = 1,
                RuleId = "e2e_move"
            });
            Assert.True((await bob.ExpectAsync<SC_SWITCH_EXTERNAL_ROLE_MOVE_REPORT>()).IsEnable);

            await alice.SendAsync(new CS_EXTERNAL_ROLE_MOVE_REPORT
            {
                Reason = 1,
                RoleMoveInfo = new EXTERNAL_ROLE_MOVE_INFO
                {
                    Reason = 1,
                    MotionInfo = new MOTION_INFO
                    {
                        Position = new VECTOR { X = 10f, Y = 2f, Z = -5f }
                    }
                }
            });
            var movePush = await bob.ExpectAsync<SC_EXTERNAL_ROLE_MOVE_REPORT>();
            Assert.Equal(1, movePush.Reason);
            Assert.Equal(10f, movePush.RoleMoveInfo.MotionInfo.Position.X);
            Assert.Equal(-5f, movePush.RoleMoveInfo.MotionInfo.Position.Z);

            // Bob helps a room on Alice's spaceship: Alice gets BeHelpedCountTotal, Bob gets HelpOthersCount.
            await bob.SendAsync(new CS_SPACESHIP_HELP_ROOM { RoomId = roomId });
            var bobHelpMsgs = await CollectUntilAsync<SC_SPACESHIP_ASSIST_DATA>(bob);
            var helpRsp = bobHelpMsgs.OfType<SC_SPACESHIP_HELP_ROOM>().Single();
            Assert.Equal(roomId, helpRsp.RoomId);
            Assert.Equal(0, helpRsp.ErrorCode);
            Assert.True(SumBeHelpedCount(helpRsp.BeHelpedCountTotal) >= 1);

            var bobAssist = bobHelpMsgs.OfType<SC_SPACESHIP_ASSIST_DATA>().Single().AssistData;
            Assert.Equal(1, bobAssist.HelpOthersCount);
            Assert.Empty(bobAssist.BeHelpedCountTotal);

            var aliceShipPush = await alice.ExpectAsync<SC_SPACESHIP_SYNC>();
            Assert.True(aliceShipPush.AssistData.BeHelpedCountTotal.ContainsKey(roomId));
            Assert.True(SumBeHelpedCount(aliceShipPush.AssistData.BeHelpedCountTotal[roomId]) >= 1);
            Assert.Equal(0, aliceShipPush.AssistData.HelpOthersCount);

            // Friend shop & goods price
            await alice.SendAsync(new CS_SHOP_QUERY_FRIEND_SHOP
            {
                FriendRoleId = bobId,
                ShopIds = { shopId }
            });
            var friendShopRsp = await alice.ExpectAsync<SC_SHOP_QUERY_FRIEND_SHOP>();
            Assert.Equal(bobId, friendShopRsp.FriendRoleId);
            Assert.True(friendShopRsp.ShopGoods.ContainsKey(shopId));
            Assert.Contains(friendShopRsp.HisPrice, p => p.RoleId == bobId && p.ShopId == shopId && p.Price.Count > 0);

            await alice.SendAsync(new CS_SHOP_QUERY_FRIEND_GOODS_PRICE
            {
                ShopId = shopId,
                GoodsId = goodsId,
                RoleIds = { aliceId, bobId }
            });
            var priceRsp = await alice.ExpectAsync<SC_SHOP_QUERY_FRIEND_GOODS_PRICE>();
            Assert.Contains(priceRsp.HisPrice, p => p.RoleId == aliceId && p.ShopId == shopId && p.GoodsId == goodsId);
            Assert.Contains(priceRsp.HisPrice, p => p.RoleId == bobId && p.ShopId == shopId && p.GoodsId == goodsId);

            // Friend activity rank includes both alice and bob.
            await alice.SendAsync(new CS_ACTIVITY_REQ_FRIEND_RANK
            {
                ActivityId = "act_e2e",
                Key = "score"
            });
            var actRankRsp = await alice.ExpectAsync<SC_ACTIVITY_REQ_FRIEND_RANK>();
            Assert.Contains(actRankRsp.FriendRankList, e => e.RoleId == aliceId);
            Assert.Contains(actRankRsp.FriendRankList, e => e.RoleId == bobId);

            // Bob leaves visit and receives his own spaceship sync.
            await bob.SendAsync(new CS_SPACESHIP_LEAVE_VISIT_REQ { GoToSelfSpaceship = true });
            var bobBackSync = await bob.ExpectAsync<SC_SPACESHIP_SYNC>();
            Assert.Equal(1, bobBackSync.AssistData.HelpOthersCount);
            Assert.Empty(bobBackSync.AssistData.BeHelpedCountTotal);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task MultiplayerMatchRoom_AndDoudizhu_ThreeClients_AndAllNpc_FullGameToSettlement()
    {
        var storeDir = TestPaths.CreateTempDir("mp_ddz_e2e");
        const string aliceUid = "mpdali01";
        const string bobUid = "mpdbob01";
        const string charlieUid = "mpdcha01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            var dispatcher = app.Services.GetRequiredService<PacketDispatcher>();
            Assert.Equal(456, dispatcher.RegisteredHandlerCount);

            await using var alice = new HeadlessClient();
            await alice.ConnectAsync("127.0.0.1", gamePort);
            var aliceSync = await alice.LoginAndCollectInitialSyncAsync(aliceUid);
            var aliceId = aliceSync.OfType<SC_SYNC_BASE_DATA>().Single().Roleid;
            var initialGold = GetWalletAmount(aliceSync.OfType<SC_SYNC_WALLET>().Single(), RewardCardGameGoldItemId);
            var initialToken = GetWalletAmount(aliceSync.OfType<SC_SYNC_WALLET>().Single(), RewardCardGameTokenItemId);

            await using var bob = new HeadlessClient();
            await bob.ConnectAsync("127.0.0.1", gamePort);
            var bobId = (await bob.LoginAndCollectInitialSyncAsync(bobUid))
                .OfType<SC_SYNC_BASE_DATA>().Single().Roleid;

            await using var charlie = new HeadlessClient();
            await charlie.ConnectAsync("127.0.0.1", gamePort);
            var charlieId = (await charlie.LoginAndCollectInitialSyncAsync(charlieUid))
                .OfType<SC_SYNC_BASE_DATA>().Single().Roleid;

            // --- Part 1: 3-human MatchRoom + MatchRoomInvite chat card + Doudizhu play ---
            await alice.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = GameIdDoudizhu,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.New
            });
            var newRoomMsgs = await CollectUntilAsync<SC_MULTIPLAYER_MATCH_ROOM_NOTIFY>(
                alice,
                n => n.FullSync is not null);
            var newRoomRsp = newRoomMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single();
            Assert.Equal(0, newRoomRsp.Errcode);
            Assert.Equal(GameIdDoudizhu, newRoomRsp.GameId);
            var matchCode = newRoomRsp.RoomShareCode;
            Assert.False(string.IsNullOrWhiteSpace(matchCode));

            // Send MatchRoomInvite chat card to bob and verify instant info reports Joinable.
            await alice.SendAsync(new CS_FRIEND_CHAT_MSG_SEND
            {
                TargetRoleId = bobId,
                Type = FRIEND_CHAT_MSG_TYPE.MatchRoomInvite,
                MatchRoomInviteData = new CSD_FRIEND_CHAT_MSG_DATA_MATCH_ROOM_INVITE
                {
                    GameId = GameIdDoudizhu,
                    IsMatchRoom = true,
                    RoomShareCode = matchCode,
                    RoomStrId = matchCode
                }
            });
            var inviteSenderMsgs = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(alice);
            var inviteMsgIdx = inviteSenderMsgs.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single().NewestIndex;

            var inviteReceiverMsgs = await CollectUntilAsync<SC_FRIEND_CHAT_LIST_TOP>(bob);
            Assert.False(inviteReceiverMsgs.OfType<SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY>().Single().FromSelf);

            await bob.SendAsync(new CS_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY
            {
                TargetRoleId = aliceId,
                QueryList =
                {
                    new CSD_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY
                    {
                        MsgIndex = inviteMsgIdx,
                        Type = FRIEND_CHAT_MSG_INSTANT_INFO_TYPE.MatchRoomInvite,
                        MatchRoomInviteData = new CSD_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY_MATCH_ROOM_INVITE
                        {
                            RoomShareCode = matchCode,
                            RoomStrId = matchCode
                        }
                    }
                }
            });
            var instantRsp = await bob.ExpectAsync<SC_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY>();
            Assert.Single(instantRsp.MsgList);
            var inviteState = instantRsp.MsgList[0].MatchRoomInviteData.State;
            Assert.Equal(MULTIPLAYER_MATCH_ROOM_STATE.Joinable, inviteState.State);
            Assert.Equal(1, inviteState.MemberCount);

            // Bob and Charlie join match room.
            await bob.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = GameIdDoudizhu,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.Join,
                RoomShareCode = matchCode,
                RoomStrId = matchCode
            });
            var bobJoinMsgs = await CollectUntilAsync<SC_MULTIPLAYER_MATCH_ROOM_NOTIFY>(bob, n => n.FullSync is not null);
            Assert.Equal(0, bobJoinMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single().Errcode);
            Assert.Equal(2, bobJoinMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_NOTIFY>().Last(n => n.FullSync is not null).FullSync.Players.Count);

            await charlie.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = GameIdDoudizhu,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.Join,
                RoomShareCode = matchCode,
                RoomStrId = matchCode
            });
            var charlieJoinMsgs = await CollectUntilAsync<SC_MULTIPLAYER_MATCH_ROOM_NOTIFY>(charlie, n => n.FullSync is not null);
            Assert.Equal(0, charlieJoinMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_OP>().Single().Errcode);
            var fullMatchInfo = charlieJoinMsgs.OfType<SC_MULTIPLAYER_MATCH_ROOM_NOTIFY>().Last(n => n.FullSync is not null).FullSync;
            Assert.Equal(3, fullMatchInfo.Players.Count);
            Assert.Equal(MULTIPLAYER_MATCH_ROOM_STATE.Full, fullMatchInfo.RoomState.State);

            // Emoji chat broadcast to all 3 players.
            await bob.SendAsync(new CS_MULTIPLAYER_ROOM_GAME_CHAT
            {
                RoomShareCode = matchCode,
                RoomStrId = matchCode,
                ChatData = new CSD_MULTIPLAYER_ROOM_GAME_CHAT
                {
                    Emoji = new CSD_MULTIPLAYER_ROOM_GAME_CHAT_EMOJI { EmojiId = "wave" }
                }
            });
            foreach (var c in new[] { alice, bob, charlie })
            {
                var chatNtf = await c.ExpectAsync<SC_MULTIPLAYER_ROOM_GAME_CHAT_NOTIFY>();
                Assert.Equal(bobId, chatNtf.SenderRoleId);
                Assert.Equal("wave", chatNtf.ChatData.Emoji.EmojiId);
            }

            // Ready up & StartPlay.
            await bob.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = GameIdDoudizhu,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.Ready,
                RoomShareCode = matchCode,
                RoomStrId = matchCode
            });
            Assert.Equal(0, (await bob.ExpectAsync<SC_MULTIPLAYER_MATCH_ROOM_OP>()).Errcode);

            await charlie.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = GameIdDoudizhu,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.Ready,
                RoomShareCode = matchCode,
                RoomStrId = matchCode
            });
            Assert.Equal(0, (await charlie.ExpectAsync<SC_MULTIPLAYER_MATCH_ROOM_OP>()).Errcode);

            await alice.SendAsync(new CS_MULTIPLAYER_MATCH_ROOM_OP
            {
                GameId = GameIdDoudizhu,
                OpType = MULTIPLAYER_MATCH_ROOM_OP_TYPE.StartPlay,
                RoomShareCode = matchCode,
                RoomStrId = matchCode
            });
            var aliceEnterNtf = await alice.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>();
            var bobEnterNtf = await bob.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>();
            var charlieEnterNtf = await charlie.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>();
            var playCode = aliceEnterNtf.RoomShareCode;
            Assert.Equal(playCode, bobEnterNtf.RoomShareCode);
            Assert.Equal(playCode, charlieEnterNtf.RoomShareCode);
            Assert.Equal(3, aliceEnterNtf.RoomPlayerBriefInfos.Count);

            // Enter & report ready for all 3 players.
            foreach (var c in new[] { alice, bob, charlie })
            {
                await c.SendAsync(new CS_ENTER_MULTIPLAYER_PLAY_ROOM
                {
                    GameId = GameIdDoudizhu,
                    RoomShareCode = playCode,
                    RoomStrId = playCode
                });
                var enterRsp = await c.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM>();
                Assert.Equal(0, enterRsp.Errcode);
                Assert.Equal(3, enterRsp.Members.Count);
            }

            foreach (var c in new[] { alice, bob, charlie })
            {
                await c.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
                {
                    GameId = GameIdDoudizhu,
                    RoomShareCode = playCode,
                    RoomStrId = playCode
                });
            }

            foreach (var c in new[] { alice, bob, charlie })
            {
                var startMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                    c,
                    m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.BidTurn);
                Assert.Contains(startMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY>(),
                    s => s.State == MULTIPLAYER_PLAY_ROOM_STATUS.Playing);
                var dealOp = startMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                    .Single(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.Deal);
                Assert.Equal(17, dealOp.BizData.Doudizhu.Deal.HandCardsInstIds.Count);
                var bidTurn = startMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                    .Last(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.BidTurn).BizData.Doudizhu.BidTurn;
                Assert.Equal(aliceId, bidTurn.MemberId);
            }

            // Alice bids landlord -> gets 20 cards and Bottom broadcast.
            await SendDdzOpAsync(alice, playCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpBid,
                Bid = new CSD_DDZ_BID { Action = 1 }
            });
            foreach (var c in new[] { alice, bob, charlie })
            {
                var bidMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                    c,
                    m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.PlayTurn);
                var bottom = bidMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                    .Single(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.Bottom).BizData.Doudizhu.Bottom;
                Assert.Equal(aliceId, bottom.LandlordMemberId);
                Assert.Equal(3, bottom.BottomInstIds.Count);
                var turn = bidMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                    .Last(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.PlayTurn).BizData.Doudizhu.PlayTurn;
                Assert.Equal(aliceId, turn.MemberId);
                Assert.False(turn.CanPass);
            }

            // Full sync verifies 54-card table, 20 cards for alice, hidden hands for peers.
            await alice.SendAsync(new CS_FULL_SYNC_MULTIPLAYER_PLAY_ROOM_INFO
            {
                GameId = GameIdDoudizhu,
                RoomShareCode = playCode,
                RoomStrId = playCode
            });
            var fullSync = await alice.ExpectAsync<SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC>();
            var ddzSync = fullSync.GameInfo.BizData.Doudizhu.FullSync;
            Assert.Equal(54, ddzSync.CardTable.Count);
            Assert.Equal(3, ddzSync.BottomInstIds.Count);
            var cardFaceByInst = ddzSync.CardTable.ToDictionary(c => c.InstId, c => c.Face);
            var aliceHand = fullSync.Members.Single(m => m.RoleId == aliceId)
                .MemberData.BizInfo.Doudizhu.HandCardsInstIds.ToList();
            Assert.Equal(20, aliceHand.Count);
            Assert.All(fullSync.Members.Where(m => m.RoleId != aliceId),
                m => Assert.Empty(m.MemberData.BizInfo.Doudizhu.HandCardsInstIds));

            // Invalid pass while leading -> DdzOpRetInvalidCards.
            await SendDdzOpAsync(alice, playCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                Play = new CSD_DDZ_PLAY { Pass = new CSD_DDZ_PASS() }
            });
            var invalidPassRsp = await alice.ExpectAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>();
            Assert.Equal(DDZ_OP_RET_CODE.DdzOpRetInvalidCards, invalidPassRsp.BizData.Doudizhu.Ack.RetCode);

            // Legal single play -> advances to bob (CanPass = true).
            var firstCard = aliceHand[0];
            aliceHand.RemoveAt(0);
            await SendDdzOpAsync(alice, playCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                Play = new CSD_DDZ_PLAY
                {
                    PlayCards = new CSD_DDZ_PLAY_CARDS { Pattern = DDZ_PATTERN.Single, InstIds = { firstCard } }
                }
            });
            await AssertNextDdzTurnAsync(new[] { alice, bob, charlie }, bobId, expectedCanPass: true);

            // Bob passes -> charlie (CanPass = true).
            await SendDdzOpAsync(bob, playCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                Play = new CSD_DDZ_PLAY { Pass = new CSD_DDZ_PASS() }
            });
            await AssertNextDdzTurnAsync(new[] { alice, bob, charlie }, charlieId, expectedCanPass: true);

            // Charlie passes -> wraps back to alice (CanPass = false, free lead).
            await SendDdzOpAsync(charlie, playCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                Play = new CSD_DDZ_PLAY { Pass = new CSD_DDZ_PASS() }
            });
            await AssertNextDdzTurnAsync(new[] { alice, bob, charlie }, aliceId, expectedCanPass: false);

            // Alice plays a legal pair (mathematically guaranteed from 19 cards across 15 ranks).
            var pairIds = aliceHand
                .GroupBy(id => cardFaceByInst[id] % 100u)
                .First(g => g.Count() >= 2)
                .Take(2)
                .ToArray();
            await SendDdzOpAsync(alice, playCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                Play = new CSD_DDZ_PLAY
                {
                    PlayCards = new CSD_DDZ_PLAY_CARDS
                    {
                        Pattern = DDZ_PATTERN.Pair,
                        InstIds = { pairIds[0], pairIds[1] }
                    }
                }
            });
            var alicePairMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                alice,
                m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.PlayTurn);
            var pairAck = alicePairMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                .Single(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.Ack).BizData.Doudizhu.Ack;
            Assert.Equal(DDZ_OP_RET_CODE.DdzOpRetOk, pairAck.RetCode);
            Assert.Equal(DDZ_PATTERN.Pair, pairAck.Play.Pattern);
            Assert.Equal(17, pairAck.Play.RemainCount);
            await AssertNextDdzTurnAsync(new[] { bob, charlie }, bobId, expectedCanPass: true);

            // Leave 3-human room.
            foreach (var c in new[] { alice, bob, charlie })
            {
                await c.SendAsync(new CS_LEAVE_MULTIPLAYER_PLAY_ROOM
                {
                    GameId = GameIdDoudizhu,
                    RoomShareCode = playCode,
                    RoomStrId = playCode
                });
                Assert.Equal(0, (await c.ExpectAsync<SC_LEAVE_MULTIPLAYER_PLAY_ROOM>()).Errcode);
            }

            // --- Part 2: All-NPC Doudizhu full game to Settle ---
            await alice.SendAsync(new CS_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM { GameId = GameIdDoudizhu });
            var npcStartRsp = await alice.ExpectAsync<SC_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM>();
            Assert.Equal(0, npcStartRsp.Errcode);
            var npcCode = npcStartRsp.RoomShareCode;
            var npcEnterNtf = await alice.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>();
            Assert.Equal(npcCode, npcEnterNtf.RoomShareCode);

            await alice.SendAsync(new CS_ENTER_MULTIPLAYER_PLAY_ROOM
            {
                GameId = GameIdDoudizhu,
                RoomShareCode = npcCode,
                RoomStrId = npcCode
            });
            Assert.Equal(0, (await alice.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM>()).Errcode);

            await alice.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = GameIdDoudizhu,
                RoomShareCode = npcCode,
                RoomStrId = npcCode
            });
            var npcDealMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                alice,
                m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.BidTurn);
            var npcHand = npcDealMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                .Single(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.Deal)
                .BizData.Doudizhu.Deal.HandCardsInstIds.ToList();
            Assert.Equal(17, npcHand.Count);

            await SendDdzOpAsync(alice, npcCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpBid,
                Bid = new CSD_DDZ_BID { Action = 1 }
            });

            var allNpcMsgs = new List<IMessage>();
            bool settled = false;
            for (int step = 0; step < 200 && !settled; step++)
            {
                SCD_DDZ_PLAY_TURN? myTurn = null;
                while (true)
                {
                    var item = await alice.ReadNextAsync(TimeSpan.FromSeconds(10));
                    Assert.NotNull(item);
                    var msg = item.Value.Message;
                    allNpcMsgs.Add(msg);

                    if (msg is not SC_MULTIPLAYER_PLAY_ROOM_OP { BizData.Doudizhu: var ddz })
                        continue;

                    if (ddz.DataType == SCD_DDZ_DATA_TYPE.Ack && ddz.Ack is not null)
                    {
                        Assert.Equal(DDZ_OP_RET_CODE.DdzOpRetOk, ddz.Ack.RetCode);
                    }
                    else if (ddz.DataType == SCD_DDZ_DATA_TYPE.Bottom && ddz.Bottom is { } bottom &&
                             bottom.LandlordMemberId == aliceId)
                    {
                        npcHand.AddRange(bottom.BottomInstIds);
                    }
                    else if (ddz.DataType == SCD_DDZ_DATA_TYPE.PlayAction && ddz.PlayAction is { } pa &&
                             pa.MemberId == aliceId)
                    {
                        var played = pa.InstIds.ToHashSet();
                        npcHand.RemoveAll(id => played.Contains(id));
                    }
                    else if (ddz.DataType == SCD_DDZ_DATA_TYPE.Settle && ddz.Settle is not null)
                    {
                        settled = true;
                        break;
                    }
                    else if (ddz.DataType == SCD_DDZ_DATA_TYPE.PlayTurn && ddz.PlayTurn is { } turn &&
                             turn.MemberId == aliceId)
                    {
                        myTurn = turn;
                        break;
                    }
                }

                if (settled)
                    break;

                Assert.NotNull(myTurn);
                if (myTurn.CanPass)
                {
                    await SendDdzOpAsync(alice, npcCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        OpType = DDZ_OP_TYPE.DdzOpPlay,
                        Play = new CSD_DDZ_PLAY { Pass = new CSD_DDZ_PASS() }
                    });
                }
                else
                {
                    Assert.NotEmpty(npcHand);
                    await SendDdzOpAsync(alice, npcCode, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        OpType = DDZ_OP_TYPE.DdzOpPlay,
                        Play = new CSD_DDZ_PLAY
                        {
                            PlayCards = new CSD_DDZ_PLAY_CARDS
                            {
                                Pattern = DDZ_PATTERN.Single,
                                InstIds = { npcHand[0] }
                            }
                        }
                    });
                }
            }

            Assert.True(settled, "All-NPC Doudizhu game did not reach Settle within safety limit.");
            allNpcMsgs.AddRange(await DrainWithPingBarrierAsync(alice));
            Assert.Contains(allNpcMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY>(),
                s => s.State == MULTIPLAYER_PLAY_ROOM_STATUS.Finished);
            Assert.Equal(initialGold + 100L,
                allNpcMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == RewardCardGameGoldItemId).Amount);
            Assert.Equal(initialToken + 50L,
                allNpcMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == RewardCardGameTokenItemId).Amount);

            await alice.SendAsync(new CS_LEAVE_MULTIPLAYER_PLAY_ROOM
            {
                GameId = GameIdDoudizhu,
                RoomShareCode = npcCode,
                RoomStrId = npcCode
            });
            Assert.Equal(0, (await alice.ExpectAsync<SC_LEAVE_MULTIPLAYER_PLAY_ROOM>()).Errcode);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    [Fact]
    public async Task MultiplayerPlayRoom_BlackjackV1D7_AndDemoGame_FullLoop_AndNewbieGuide()
    {
        var storeDir = TestPaths.CreateTempDir("mp_bj_demo_e2e");
        const string aliceUid = "mpbali01";
        const string bobUid = "mpbbob01";

        try
        {
            var (confPort, gamePort, adminPort) = ReserveThreeDistinctPorts();
            await using var app = ServerHostFactory.CreateApp(CreateOptions(confPort, gamePort, adminPort, storeDir));
            await app.StartAsync();

            await using var alice = new HeadlessClient();
            await alice.ConnectAsync("127.0.0.1", gamePort);
            var aliceSync = await alice.LoginAndCollectInitialSyncAsync(aliceUid);
            var aliceWallet = aliceSync.OfType<SC_SYNC_WALLET>().Single();
            var aliceGold0 = GetWalletAmount(aliceWallet, RewardCardGameGoldItemId);
            var aliceToken0 = GetWalletAmount(aliceWallet, RewardCardGameTokenItemId);

            await using var bob = new HeadlessClient();
            await bob.ConnectAsync("127.0.0.1", gamePort);
            var bobSync = await bob.LoginAndCollectInitialSyncAsync(bobUid);
            var bobWallet = bobSync.OfType<SC_SYNC_WALLET>().Single();
            var bobGold0 = GetWalletAmount(bobWallet, RewardCardGameGoldItemId);
            var bobToken0 = GetWalletAmount(bobWallet, RewardCardGameTokenItemId);

            // --- Part 1: Quick Match Blackjack V1D7 (2 human clients, MatchGameType=2 -> RoomGameId=1) ---
            await alice.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MatchGameTypeBlackjack });
            Assert.Equal(MatchGameTypeBlackjack, (await alice.ExpectAsync<SC_QUICK_MATCH_START_RSP>()).MatchGameType);

            await alice.SendAsync(new CS_MATCH_QUERY_STATUS());
            var matchStatus = await alice.ExpectAsync<SC_MATCH_QUERY_STATUS_RSP>();
            Assert.Equal(MatchGameTypeBlackjack, matchStatus.MatchGameType);
            Assert.Equal(1, matchStatus.MemberNum);

            await bob.SendAsync(new CS_QUICK_MATCH_START { MatchGameType = MatchGameTypeBlackjack });

            var aliceMatchMsgs = await CollectUntilAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>(alice);
            var bobMatchMsgs = await CollectUntilAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>(bob);
            Assert.Contains(aliceMatchMsgs, m => m is SC_MATCH_SUCCESS_NTF);
            Assert.Contains(bobMatchMsgs, m => m is SC_MATCH_SUCCESS_NTF);

            var bjCode = aliceMatchMsgs.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>().Single().RoomShareCode;
            Assert.Equal(bjCode, bobMatchMsgs.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>().Single().RoomShareCode);
            Assert.Equal(GameIdBlackjack, aliceMatchMsgs.OfType<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>().Single().GameId);

            foreach (var c in new[] { alice, bob })
            {
                await c.SendAsync(new CS_ENTER_MULTIPLAYER_PLAY_ROOM
                {
                    GameId = GameIdBlackjack,
                    RoomShareCode = bjCode,
                    RoomStrId = bjCode
                });
                Assert.Equal(0, (await c.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM>()).Errcode);
            }

            foreach (var c in new[] { alice, bob })
            {
                await c.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
                {
                    GameId = GameIdBlackjack,
                    RoomShareCode = bjCode,
                    RoomStrId = bjCode
                });
            }

            var aliceInitMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                alice,
                m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ChooseInitialRelic);
            var bobInitMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                bob,
                m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ChooseInitialRelic);

            Assert.Contains(aliceInitMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>(),
                m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGame);
            Assert.Contains(bobInitMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>(),
                m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGame);

            var bobRelicIds = bobInitMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                .Last(m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ChooseInitialRelic)
                .BizData.BlackjackV1D7.NotifyData.NotifyChooseInitialRelic.RelicIds;
            Assert.Equal(3, bobRelicIds.Count);

            // Alice exercises RefreshInitialRelic before choosing.
            await SendBjOpAsync(alice, bjCode, new CSD_BLACKJACK_V1D7_OP_DATA
            {
                OpType = BLACKJACK_V1D7_OP_TYPE.RefreshInitialRelic,
                OpSeqId = 1,
                RefreshInitialRelic = new BLACKJACK_V1D7_OP_DATA_REFRESH_INITIAL_RELIC { SlotIndex = 0 }
            });
            var refreshRelicAck = await WaitForBjOpAckAsync(alice, BLACKJACK_V1D7_OP_TYPE.RefreshInitialRelic, aliceInitMsgs);
            Assert.Equal(0, refreshRelicAck.ErrCode);
            Assert.Equal(3, refreshRelicAck.RefreshInitialRelic.State.Slots.Count);
            var aliceRelicId = refreshRelicAck.RefreshInitialRelic.State.Slots.Single(s => s.SlotIndex == 0).RelicId;

            await SendBjOpAsync(alice, bjCode, new CSD_BLACKJACK_V1D7_OP_DATA
            {
                OpType = BLACKJACK_V1D7_OP_TYPE.ChooseInitialRelic,
                OpSeqId = 2,
                ChooseInitialRelic = new BLACKJACK_V1D7_OP_DATA_CHOOSE_INITIAL_RELIC { RelicId = aliceRelicId }
            });
            await SendBjOpAsync(bob, bjCode, new CSD_BLACKJACK_V1D7_OP_DATA
            {
                OpType = BLACKJACK_V1D7_OP_TYPE.ChooseInitialRelic,
                OpSeqId = 1,
                ChooseInitialRelic = new BLACKJACK_V1D7_OP_DATA_CHOOSE_INITIAL_RELIC { RelicId = bobRelicIds[0] }
            });

            var driveTasks = await Task.WhenAll(
                DriveBlackjackToEndAsync(alice, bjCode, exerciseShopOnce: true),
                DriveBlackjackToEndAsync(bob, bjCode, exerciseShopOnce: false));

            var aliceBjMsgs = driveTasks[0];
            var bobBjMsgs = driveTasks[1];
            aliceBjMsgs.AddRange(await DrainWithPingBarrierAsync(alice));
            bobBjMsgs.AddRange(await DrainWithPingBarrierAsync(bob));

            Assert.Contains(aliceBjMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>(),
                m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGameRound);
            Assert.Contains(aliceBjMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY>(),
                s => s.State == MULTIPLAYER_PLAY_ROOM_STATUS.Finished);
            Assert.Contains(bobBjMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY>(),
                s => s.State == MULTIPLAYER_PLAY_ROOM_STATUS.Finished);

            Assert.Equal(aliceGold0 + 100L,
                aliceBjMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == RewardCardGameGoldItemId).Amount);
            Assert.Equal(aliceToken0 + 50L,
                aliceBjMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == RewardCardGameTokenItemId).Amount);
            Assert.Equal(bobGold0 + 100L,
                bobBjMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == RewardCardGameGoldItemId).Amount);
            Assert.Equal(bobToken0 + 50L,
                bobBjMsgs.OfType<SC_WALLET_SYNC_MONEY>().Last(m => m.Id == RewardCardGameTokenItemId).Amount);

            foreach (var c in new[] { alice, bob })
            {
                await c.SendAsync(new CS_LEAVE_MULTIPLAYER_PLAY_ROOM
                {
                    GameId = GameIdBlackjack,
                    RoomShareCode = bjCode,
                    RoomStrId = bjCode
                });
                Assert.Equal(0, (await c.ExpectAsync<SC_LEAVE_MULTIPLAYER_PLAY_ROOM>()).Errcode);
            }

            // --- Part 2: Newbie guide room (Blackjack) + infinite timeout + completion bitset ---
            await alice.SendAsync(new CS_CREATE_MULTIPLAYER_PLAY_ROOM_NEWBIE_GUIDE { GameId = GameIdBlackjack });
            var newbieCreateRsp = await alice.ExpectAsync<SC_CREATE_MULTIPLAYER_PLAY_ROOM_NEWBIE_GUIDE>();
            Assert.Equal(0, newbieCreateRsp.Errcode);
            var newbieCode = newbieCreateRsp.RoomShareCode;
            var newbieEnterNtf = await alice.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>();
            Assert.True(newbieEnterNtf.IsNewbieGuide);

            await alice.SendAsync(new CS_MULTIPLAY_ROOM_GAME_SET_NEWBIE_INFINITE_TIMEOUT
            {
                GameId = GameIdBlackjack,
                RoomShareCode = newbieCode,
                RoomStrId = newbieCode,
                SetInfinite = true
            });
            var timeoutRsp = await alice.ExpectAsync<SC_MULTIPLAY_ROOM_GAME_SET_NEWBIE_INFINITE_TIMEOUT>();
            Assert.Equal(0, timeoutRsp.Errcode);
            Assert.True(timeoutRsp.SetInfinite);

            await alice.SendAsync(new CS_ENTER_MULTIPLAYER_PLAY_ROOM
            {
                GameId = GameIdBlackjack,
                RoomShareCode = newbieCode,
                RoomStrId = newbieCode
            });
            Assert.Equal(0, (await alice.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM>()).Errcode);

            await alice.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = GameIdBlackjack,
                RoomShareCode = newbieCode,
                RoomStrId = newbieCode
            });
            var newbieInitMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                alice,
                m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ChooseInitialRelic);
            var newbieRelicId = newbieInitMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                .Last(m => m.BizData?.BlackjackV1D7?.NotifyData?.NotifyType == SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ChooseInitialRelic)
                .BizData.BlackjackV1D7.NotifyData.NotifyChooseInitialRelic.RelicIds[0];

            await SendBjOpAsync(alice, newbieCode, new CSD_BLACKJACK_V1D7_OP_DATA
            {
                OpType = BLACKJACK_V1D7_OP_TYPE.ChooseInitialRelic,
                OpSeqId = 1,
                ChooseInitialRelic = new BLACKJACK_V1D7_OP_DATA_CHOOSE_INITIAL_RELIC { RelicId = newbieRelicId }
            });
            var newbieMsgs = await DriveBlackjackToEndAsync(alice, newbieCode, exerciseShopOnce: false);
            Assert.Contains(newbieMsgs.OfType<SC_BITSET_ADD>(),
                b => b.Type == BitsetRoomGameDoneNewbieGuide && b.Value.Contains((uint)GameIdBlackjack));
            Assert.Contains(newbieMsgs.OfType<SC_MULTIPLAYER_ROOM_GAME_SYNC_SINGLE>(),
                s => s.GameId == GameIdBlackjack && s.Games.NewbieGuideDone);

            await alice.SendAsync(new CS_LEAVE_MULTIPLAYER_PLAY_ROOM
            {
                GameId = GameIdBlackjack,
                RoomShareCode = newbieCode,
                RoomStrId = newbieCode
            });
            Assert.Equal(0, (await alice.ExpectAsync<SC_LEAVE_MULTIPLAYER_PLAY_ROOM>()).Errcode);

            // --- Part 3: DemoGame (game_id = 2) full 3-round loop to GameEnd ---
            await bob.SendAsync(new CS_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM { GameId = GameIdDemo });
            var demoStartRsp = await bob.ExpectAsync<SC_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM>();
            Assert.Equal(0, demoStartRsp.Errcode);
            var demoCode = demoStartRsp.RoomShareCode;
            Assert.Equal(demoCode, (await bob.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY>()).RoomShareCode);

            await bob.SendAsync(new CS_ENTER_MULTIPLAYER_PLAY_ROOM
            {
                GameId = GameIdDemo,
                RoomShareCode = demoCode,
                RoomStrId = demoCode
            });
            Assert.Equal(0, (await bob.ExpectAsync<SC_ENTER_MULTIPLAYER_PLAY_ROOM>()).Errcode);

            await bob.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = GameIdDemo,
                RoomShareCode = demoCode,
                RoomStrId = demoCode
            });
            var demoReadyMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                bob,
                m => m.BizData?.DemoGame?.RoundStart is { RoundNo: 1 });
            Assert.NotEmpty(demoReadyMsgs);

            var allDemoMsgs = new List<IMessage>();
            for (int round = 1; round <= 3; round++)
            {
                await bob.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_OP
                {
                    GameId = GameIdDemo,
                    RoomShareCode = demoCode,
                    RoomStrId = demoCode,
                    BizData = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                    {
                        GameId = GameIdDemo,
                        DemoGame = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                        {
                            OpType = DEMO_GAME_OP_TYPE.ChooseNum,
                            ChooseNum = 50
                        }
                    }
                });
                var roundMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                    bob,
                    m => m.BizData?.DemoGame?.RoundResult is { } rr && rr.RoundNo == round);
                allDemoMsgs.AddRange(roundMsgs);
                Assert.Contains(roundMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>(),
                    m => m.BizData?.DemoGame?.ChooseAck is { } ack && ack.MyChosenNum == 50);
            }

            allDemoMsgs.AddRange(await DrainWithPingBarrierAsync(bob));
            Assert.Contains(allDemoMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>(),
                m => m.BizData?.DemoGame?.GameEnd is { EndReason: DEMO_GAME_END_REASON.Normal });
            Assert.Contains(allDemoMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY>(),
                s => s.State == MULTIPLAYER_PLAY_ROOM_STATUS.Finished);

            await bob.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = GameIdDemo,
                RoomShareCode = demoCode,
                RoomStrId = demoCode,
                BizData = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = GameIdDemo,
                    DemoGame = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                    {
                        OpType = DEMO_GAME_OP_TYPE.QueryHistory
                    }
                }
            });
            var historyMsgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                bob,
                m => m.BizData?.DemoGame?.History is not null);
            Assert.Equal(3, historyMsgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                .Last(m => m.BizData?.DemoGame?.History is not null)
                .BizData.DemoGame.History.Rounds.Count);

            await bob.SendAsync(new CS_LEAVE_MULTIPLAYER_PLAY_ROOM
            {
                GameId = GameIdDemo,
                RoomShareCode = demoCode,
                RoomStrId = demoCode
            });
            Assert.Equal(0, (await bob.ExpectAsync<SC_LEAVE_MULTIPLAYER_PLAY_ROOM>()).Errcode);

            await app.StopAsync();
        }
        finally
        {
            CleanupDirectory(storeDir);
        }
    }

    private static async Task<List<IMessage>> DriveBlackjackToEndAsync(
        HeadlessClient client,
        string roomCode,
        bool exerciseShopOnce)
    {
        var collected = new List<IMessage>();
        uint seq = 10;
        bool shopExercised = false;
        bool ended = false;

        while (!ended)
        {
            var item = await client.ReadNextAsync(TimeSpan.FromSeconds(15));
            Assert.NotNull(item);
            var msg = item.Value.Message;
            collected.Add(msg);

            if (msg is not SC_MULTIPLAYER_PLAY_ROOM_OP { BizData.BlackjackV1D7.NotifyData: { } notify })
                continue;

            switch (notify.NotifyType)
            {
                case SCD_BLACKJACK_V1D7_NOTIFY_TYPE.DeterminePickCard:
                    await SendBjOpAsync(client, roomCode, new CSD_BLACKJACK_V1D7_OP_DATA
                    {
                        OpType = BLACKJACK_V1D7_OP_TYPE.DeterminePickCard,
                        OpSeqId = ++seq,
                        DeterminePickCard = new BLACKJACK_V1D7_OP_DATA_DETERMINE_PICK_CARD { Pick = false }
                    });
                    break;

                case SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartShopPhase:
                    if (exerciseShopOnce && !shopExercised)
                    {
                        shopExercised = true;
                        var shopItems = notify.NotifyStartShopPhase.ShopItems;
                        Assert.NotEmpty(shopItems);

                        var pinnedTarget = shopItems[0].Clone();
                        await SendBjOpAsync(client, roomCode, new CSD_BLACKJACK_V1D7_OP_DATA
                        {
                            OpType = BLACKJACK_V1D7_OP_TYPE.SetShopItemPin,
                            OpSeqId = ++seq,
                            SetShopItemPin = new BLACKJACK_V1D7_OP_DATA_SET_SHOP_ITEM_PIN
                            {
                                ShopItem = pinnedTarget,
                                Pinned = true
                            }
                        });
                        var pinAck = await WaitForBjOpAckAsync(client, BLACKJACK_V1D7_OP_TYPE.SetShopItemPin, collected);
                        Assert.Equal(0, pinAck.ErrCode);
                        Assert.True(pinAck.SetShopItemPin.Pinned);

                        await SendBjOpAsync(client, roomCode, new CSD_BLACKJACK_V1D7_OP_DATA
                        {
                            OpType = BLACKJACK_V1D7_OP_TYPE.RefreshShop,
                            OpSeqId = ++seq,
                            RefreshShop = new BLACKJACK_V1D7_OP_DATA_REFRESH_SHOP()
                        });
                        var refreshAck = await WaitForBjOpAckAsync(client, BLACKJACK_V1D7_OP_TYPE.RefreshShop, collected);
                        Assert.Equal(0, refreshAck.ErrCode);
                        var currentItems = refreshAck.OutOfGameState.ShopInfo.CurrentShopItems;
                        var gold = refreshAck.OutOfGameState.PointInfo.Gold;
                        Assert.Contains(currentItems, i => i.ShelfItemId == pinnedTarget.ShelfItemId && i.Pinned);

                        var toBuy = currentItems.OrderBy(i => i.FinalPrice).First(i => i.FinalPrice <= gold);
                        await SendBjOpAsync(client, roomCode, new CSD_BLACKJACK_V1D7_OP_DATA
                        {
                            OpType = BLACKJACK_V1D7_OP_TYPE.BuyGoods,
                            OpSeqId = ++seq,
                            BuyGoods = new BLACKJACK_V1D7_OP_DATA_BUY_GOODS { ShopItem = toBuy.Clone() }
                        });
                        var buyAck = await WaitForBjOpAckAsync(client, BLACKJACK_V1D7_OP_TYPE.BuyGoods, collected);
                        Assert.Equal(0, buyAck.ErrCode);
                    }

                    await SendBjOpAsync(client, roomCode, new CSD_BLACKJACK_V1D7_OP_DATA
                    {
                        OpType = BLACKJACK_V1D7_OP_TYPE.FinishShop,
                        OpSeqId = ++seq,
                        FinishShop = new BLACKJACK_V1D7_OP_DATA_FINISH_SHOP()
                    });
                    break;

                case SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndGameSettlePhase:
                    ended = true;
                    break;
            }
        }

        collected.AddRange(await DrainWithPingBarrierAsync(client));
        return collected;
    }

    private static async Task<SCD_BLACKJACK_V1D7_OP_DATA> WaitForBjOpAckAsync(
        HeadlessClient client,
        BLACKJACK_V1D7_OP_TYPE expectedOp,
        List<IMessage> collected)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var item = await client.ReadNextAsync(deadline - DateTime.UtcNow);
            Assert.NotNull(item);
            collected.Add(item.Value.Message);

            if (item.Value.Message is SC_MULTIPLAYER_PLAY_ROOM_OP { BizData.BlackjackV1D7.OpData: { } ack } &&
                ack.OpType == expectedOp)
            {
                return ack;
            }
        }

        throw new TimeoutException($"Timed out waiting for Blackjack op ack {expectedOp}.");
    }

    private static Task SendBjOpAsync(HeadlessClient client, string roomCode, CSD_BLACKJACK_V1D7_OP_DATA opData) =>
        client.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_OP
        {
            GameId = GameIdBlackjack,
            RoomShareCode = roomCode,
            RoomStrId = roomCode,
            BizData = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
            {
                GameId = GameIdBlackjack,
                BlackjackV1D7 = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7
                {
                    OpData = opData
                }
            }
        });

    private static Task SendDdzOpAsync(
        HeadlessClient client,
        string roomCode,
        CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU ddzOp) =>
        client.SendAsync(new CS_MULTIPLAYER_PLAY_ROOM_OP
        {
            GameId = GameIdDoudizhu,
            RoomShareCode = roomCode,
            RoomStrId = roomCode,
            BizData = new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
            {
                GameId = GameIdDoudizhu,
                Doudizhu = ddzOp
            }
        });

    private static async Task AssertNextDdzTurnAsync(
        HeadlessClient[] clients,
        ulong expectedMemberId,
        bool expectedCanPass)
    {
        foreach (var c in clients)
        {
            var msgs = await CollectUntilAsync<SC_MULTIPLAYER_PLAY_ROOM_OP>(
                c,
                m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.PlayTurn);
            var turn = msgs.OfType<SC_MULTIPLAYER_PLAY_ROOM_OP>()
                .Last(m => m.BizData?.Doudizhu?.DataType == SCD_DDZ_DATA_TYPE.PlayTurn)
                .BizData.Doudizhu.PlayTurn;
            Assert.Equal(expectedMemberId, turn.MemberId);
            Assert.Equal(expectedCanPass, turn.CanPass);
        }
    }

    private static async Task MakeFriendsAsync(
        HeadlessClient requester,
        ulong requesterId,
        HeadlessClient accepter,
        ulong accepterId)
    {
        await requester.SendAsync(new CS_FRIEND_REQUEST_SUBMIT { RoleId = accepterId });
        _ = await CollectUntilAsync<SC_FRIEND_DAILY_SUBMIT_REQUEST_CNT_MODIFY>(requester);
        var reqNtf = await accepter.ExpectAsync<SC_FRIEND_REQUEST_ADD_NOTIFY>();
        Assert.Equal(requesterId, reqNtf.FriendRequestInfo.StrangerUserInfo.BaseData.RoleId);

        await accepter.SendAsync(new CS_FRIEND_REQUEST_ACCEPT { RoleId = requesterId });
        _ = await accepter.ExpectAsync<SC_FRIEND_REQUEST_ACCEPT>();
        var addNtf = await requester.ExpectAsync<SC_FRIEND_ADD_NOTIFY>();
        Assert.Equal(accepterId, addNtf.FriendInfo.FriendUserInfo.BaseData.RoleId);
    }

    private static async Task AssertDisconnectedAsync(HeadlessClient client, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            try
            {
                var item = await client.ReadNextAsync(remaining);
                if (item is null)
                    return;
            }
            catch (IOException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }

        throw new TimeoutException("Expected superseded client session to be disconnected.");
    }

    private static int SumBeHelpedCount(BeHelpedCount count) =>
        count.ControlCenter +
        count.ManufacturingStation +
        count.CommandCenter +
        count.GrowCabin.Values.Sum();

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

    private static long GetWalletAmount(SC_SYNC_WALLET wallet, string itemId) =>
        wallet.MoneyList.FirstOrDefault(m => m.Id == itemId)?.Amount ?? 0L;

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
