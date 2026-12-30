using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

public sealed class GachaRewardsAndChoicePackTests
{
    private const int RewardSourceGachaCharCumulative = 55;
    private const int RewardSourceGachaCharChoicePack = 59;
    private const int RewardSourceGachaCharacterExtra = 62;

    [Fact]
    public async Task BeginnerPool_CumulativeReward_ClaimValidationGrantAndReconnectPersistence()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_beginner_cum");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var uid = "gachacum01";
            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // Pull 30 times (below 40-pull cumulative threshold)
                for (var i = 0; i < 3; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "beginner"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    Assert.Equal((i + 1) * 10, role.GachaPoolRoleData.TotalPullCount);
                    Assert.Empty(role.GachaPoolRoleData.CumulativeRewardList);
                }

                // Premature claim (30 < 40) must fail
                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner",
                    RewardIndexes = { 0 }
                });
                var earlyErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrCommonParamInvalid, earlyErr.ErrorCode);

                // Invalid pool, wrong gachaType, empty indexes, negative & out-of-range indexes must fail
                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "nonexistent_pool",
                    RewardIndexes = { 0 }
                });
                Assert.Equal((int)CODE.ErrGachaPoolNotOpen, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 1,
                    GachaPoolId = "beginner",
                    RewardIndexes = { 0 }
                });
                Assert.Equal((int)CODE.ErrGachaPoolNotOpen, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner"
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Pull 10 more times to hit 40-pull milestone
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner"
                });
                await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                var role40 = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal(40, role40.GachaPoolRoleData.TotalPullCount);
                Assert.False(role40.GachaPoolRoleData.IsClosed);

                // Mixed valid + invalid index must fail atomically without granting
                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner",
                    RewardIndexes = { 0, 99 }
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Claim index 0 (send [0, 0] to verify deduplication in same request)
                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner",
                    RewardIndexes = { 0, 0 }
                });
                var claimMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                var toastBegin = claimMsgs.OfType<SC_REWARD_TOAST_BEGIN>().Single();
                Assert.Equal(RewardSourceGachaCharCumulative, toastBegin.RewardSourceType);
                var toastEnd = claimMsgs.OfType<SC_REWARD_TOAST_END>().Single();
                Assert.Equal(toastBegin.RewardToastInstId, toastEnd.RewardToastInstId);
                Assert.Contains(toastEnd.RewardVirtualList, r => r.Id == "item_case_wpn_selfselect_gacha_beginner" && r.Count == 1);

                var bagMod = claimMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>()
                    .Single(m => m.Depot.TryGetValue(10, out var d) && d.Items.ContainsKey("item_case_wpn_selfselect_gacha_beginner"));
                Assert.Equal(1, bagMod.Depot[10].Items["item_case_wpn_selfselect_gacha_beginner"]);

                var roleAfterClaim = claimMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single();
                Assert.Equal([0], roleAfterClaim.GachaPoolRoleData.CumulativeRewardList.ToArray());
                Assert.True(roleAfterClaim.GachaPoolRoleData.IsClosed);
                Assert.Equal(1, roleAfterClaim.GachaPoolRoleData.PersonalCloseReason);

                // Duplicate claim must fail and NOT double-grant
                await client.SendAsync(new CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner",
                    RewardIndexes = { 0 }
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Pulling on personally closed beginner pool must be rejected
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "beginner"
                });
                Assert.Equal((int)CODE.ErrGachaPoolPersonalClosed, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Open the claimed beginner weapon self-select case to verify real item usability
                await client.SendAsync(new CS_ITEM_BAG_USE_ITEM_CASE
                {
                    Id = "item_case_wpn_selfselect_gacha_beginner",
                    Count = 1,
                    SelectRewards = { "reward_case_wpn_sword_0012" }
                });
                var openMsgs = await CollectUntilAsync<SC_ITEM_BAG_USE_ITEM_CASE>(client);
                Assert.Contains(
                    openMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>(),
                    m => m.Depot.TryGetValue(1, out var d) && d.InstList.Any(g => g.Id == "wpn_sword_0012"));
            }

            // Reconnect and verify SyncGachaAsync hydrates persisted cumulative reward & closed state
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();
                var beginnerRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "beginner");
                Assert.Equal(40, beginnerRole.TotalPullCount);
                Assert.Equal([0], beginnerRole.CumulativeRewardList.ToArray());
                Assert.True(beginnerRole.IsClosed);
                Assert.Equal(1, beginnerRole.PersonalCloseReason);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task SpecialAndJointPools_AutoRewardsAndConfirmReward_OnceAndIntervalWithReconnectPersistence()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_confirm_char");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var uid = "gachaconfirm01";
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // 1) Special pool: 30 pulls -> unlocks free ten-pull; 60 pulls -> testimonial auto-reward
                for (var i = 0; i < 3; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "special_1_7_1"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    if (i == 2)
                        Assert.Equal(1, role.GachaPoolRoleData.FreeTenPullCount);
                }

                // Spend the free ten-pull
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    IsFree = true
                });
                await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                var afterFree = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal(40, afterFree.GachaPoolRoleData.TotalPullCount);
                Assert.Equal(0, afterFree.GachaPoolRoleData.FreeTenPullCount);
                Assert.True(afterFree.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull]);

                // Second free ten-pull must fail
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    IsFree = true
                });
                Assert.Equal((int)CODE.ErrGachaPoolFreeTenPullNotEnough, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // 20 more pulls -> 60 pulls unlocks Testimonial (index 2 = false until confirmed)
                for (var i = 0; i < 2; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "special_1_7_1"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    if (i == 1)
                    {
                        Assert.Equal(60, role.GachaPoolRoleData.TotalPullCount);
                        Assert.True(role.GachaPoolRoleData.OnceAutoRewardCheckMap.TryGetValue(
                            (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial, out var checkedVal));
                        Assert.False(checkedVal);
                    }
                }

                var savedBeforeConfirm = await store.LoadIfExistsAsync(uid, assets);
                Assert.NotNull(savedBeforeConfirm);
                Assert.Equal(1, savedBeforeConfirm!.ItemBag.StackableDepot[10]["item_gacha_introletter_1_7_1"]);

                // Confirm testimonial reward -> flips check flag to true WITHOUT double granting
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                    RewardIndexes = { (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial }
                });
                var confirmedTestimonial = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.True(confirmedTestimonial.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial]);

                // Idempotent duplicate confirm -> stays true, still count 1
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                    RewardIndexes = { (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial }
                });
                var reconfirmed = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.True(reconfirmed.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial]);

                var savedAfterConfirm = await store.LoadIfExistsAsync(uid, assets);
                Assert.Equal(1, savedAfterConfirm!.ItemBag.StackableDepot[10]["item_gacha_introletter_1_7_1"]);

                // Unearned & overflow interval confirm rounds must be rejected
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtIntervalReward,
                    RewardIndexes = { 1 }
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtIntervalReward,
                    RewardIndexes = { int.MaxValue }
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // 2) Joint pool: 60 (OnceRewardId), 120 (OnceRewardId2), 240 (IntervalAutoReward round 1)
                var ticketsBefore = savedAfterConfirm.ItemBag.StackableDepot.TryGetValue(10, out var d10) &&
                                    d10.TryGetValue("item_ticketgacha_standard_single", out var tc) ? tc : 0;

                for (var i = 0; i < 24; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "joint_1_2_2"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    if (i == 23)
                    {
                        Assert.Equal(240, role.GachaPoolRoleData.TotalPullCount);
                        Assert.False(role.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId]);
                        Assert.False(role.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId2]);
                        Assert.False(role.GachaPoolRoleData.IntervalAutoRewardCheckMap[1]);
                    }
                }

                // Confirm once rewards [4, 5] and interval reward [1]
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "joint_1_2_2",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                    RewardIndexes =
                    {
                        (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId,
                        (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId2
                    }
                });
                var jointOnceConfirmed = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.True(jointOnceConfirmed.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId]);
                Assert.True(jointOnceConfirmed.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId2]);

                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "joint_1_2_2",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtIntervalReward,
                    RewardIndexes = { 1 }
                });
                var jointIntConfirmed = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.True(jointIntConfirmed.GachaPoolRoleData.IntervalAutoRewardCheckMap[1]);

                var savedJoint = await store.LoadIfExistsAsync(uid, assets);
                Assert.NotNull(savedJoint);
                Assert.Equal(ticketsBefore + 10, savedJoint!.ItemBag.StackableDepot[10]["item_ticketgacha_standard_single"]);
                Assert.Equal(1, savedJoint.ItemBag.StackableDepot[10]["item_case_char_selfselect_gahca_1_2_2"]);
                Assert.Equal(1, savedJoint.ItemBag.StackableDepot[10]["item_case_token_selfselect_gahca_1_2_2"]);
            }

            // Reconnect and verify SyncGachaAsync preserves confirmed states
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();

                var specialRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "special_1_7_1");
                Assert.Equal(60, specialRole.TotalPullCount);
                Assert.True(specialRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull]);
                Assert.True(specialRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial]);

                var jointRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "joint_1_2_2");
                Assert.Equal(240, jointRole.TotalPullCount);
                Assert.True(jointRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId]);
                Assert.True(jointRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId2]);
                Assert.True(jointRole.IntervalAutoRewardCheckMap[1]);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task WeaponPool_IntervalAutoRewards_AlternatingChestAndFeaturedWeaponAndConfirm()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_weapon_interval");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var uid = "gachawpnint01";
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();
            var featuredWpnTmplNum = assets.ItemStrToNum["wpn_lance_0017"];

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // 90 pulls: below first weapon interval milestone (20 + 80*1 = 100)
                for (var i = 0; i < 9; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 1,
                        GachaPoolId = "weaponbox_1_7_1"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    Assert.Empty(role.GachaPoolRoleData.IntervalAutoRewardCheckMap);
                }

                // Confirming round 1 at 90 pulls must fail
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 1,
                    GachaPoolId = "weaponbox_1_7_1",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtIntervalReward,
                    RewardIndexes = { 1 }
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // 10 more pulls -> 100 pulls triggers round 1 (self-select weapon chest)
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 1,
                    GachaPoolId = "weaponbox_1_7_1"
                });
                await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                var role100 = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal(100, role100.GachaPoolRoleData.TotalPullCount);
                Assert.True(role100.GachaPoolRoleData.IntervalAutoRewardCheckMap.TryGetValue(1, out var r1Check));
                Assert.False(r1Check);

                var saved100 = await store.LoadIfExistsAsync(uid, assets);
                Assert.Equal(1, saved100!.ItemBag.StackableDepot[10]["item_case_wpn_selfselect_gahca_1_7_1"]);
                var lanceCountBefore180 = saved100.ItemBag.Weapons.Count(w => w.TemplateId == featuredWpnTmplNum);

                // 80 more pulls -> 180 pulls triggers round 2 (featured weapon wpn_lance_0017)
                var lancePulledIn80 = 0;
                for (var i = 0; i < 8; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 1,
                        GachaPoolId = "weaponbox_1_7_1"
                    });
                    var pullRes = await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    lancePulledIn80 += pullRes.OriResultIds.Count(id => id == "wpn_lance_0017");
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    if (i == 7)
                    {
                        Assert.Equal(180, role.GachaPoolRoleData.TotalPullCount);
                        Assert.True(role.GachaPoolRoleData.IntervalAutoRewardCheckMap.TryGetValue(2, out var r2Check));
                        Assert.False(r2Check);
                    }
                }

                var saved180 = await store.LoadIfExistsAsync(uid, assets);
                Assert.Equal(lanceCountBefore180 + lancePulledIn80 + 1, saved180!.ItemBag.Weapons.Count(w => w.TemplateId == featuredWpnTmplNum));

                // Confirm both rounds [1, 2]
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 1,
                    GachaPoolId = "weaponbox_1_7_1",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtIntervalReward,
                    RewardIndexes = { 1, 2 }
                });
                var confirmed = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.True(confirmed.GachaPoolRoleData.IntervalAutoRewardCheckMap[1]);
                Assert.True(confirmed.GachaPoolRoleData.IntervalAutoRewardCheckMap[2]);

                // Verify no duplicate grant after confirm
                var savedAfter = await store.LoadIfExistsAsync(uid, assets);
                Assert.Equal(1, savedAfter!.ItemBag.StackableDepot[10]["item_case_wpn_selfselect_gahca_1_7_1"]);
                Assert.Equal(lanceCountBefore180 + lancePulledIn80 + 1, savedAfter.ItemBag.Weapons.Count(w => w.TemplateId == featuredWpnTmplNum));
            }

            // Reconnect and verify weapon pool role data persists
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();
                var wpnRole = gachaSync.WeaponGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "weaponbox_1_7_1");
                Assert.Equal(180, wpnRole.TotalPullCount);
                Assert.True(wpnRole.IntervalAutoRewardCheckMap[1]);
                Assert.True(wpnRole.IntervalAutoRewardCheckMap[2]);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task StandardPool_ChoicePack_300PullUnlockValidationAndReconnectPersistence()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_choice_300");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var uid = "gachachoice300";
            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // 290 pulls on standard -> ChoicePackCount still 0
                for (var i = 0; i < 29; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "standard"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    Assert.Equal(0, role.GachaPoolRoleData.ChoicePackCount);
                }

                // Selecting before 300 pulls must fail
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0025_ardelia"
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // 300th pull unlocks 1 choice pack, with OnceAutoRewardCheckMap[3] still absent (not used yet)
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard"
                });
                await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                var role300 = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal(300, role300.GachaPoolRoleData.TotalPullCount);
                Assert.Equal(1, role300.GachaPoolRoleData.ChoicePackCount);
                Assert.False(role300.GachaPoolRoleData.OnceAutoRewardCheckMap.ContainsKey(
                    (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexChoicePack));

                // Invalid selections must be rejected without consuming ChoicePackCount
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0040_sweetpie" // limited-only char, not in standard 6-star candidates
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = ""
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Valid selection succeeds and marks choice pack used
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0025_ardelia"
                });
                var selectMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                var toastBegin = selectMsgs.OfType<SC_REWARD_TOAST_BEGIN>().Single();
                Assert.Equal(RewardSourceGachaCharChoicePack, toastBegin.RewardSourceType);
                var toastEnd = selectMsgs.OfType<SC_REWARD_TOAST_END>().Single();
                Assert.NotEmpty(toastEnd.RewardVirtualList);

                var roleAfter = selectMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single();
                Assert.Equal(0, roleAfter.GachaPoolRoleData.ChoicePackCount);
                Assert.True(roleAfter.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexChoicePack]);

                // Duplicate second choice pack claim must fail
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0015_lifeng"
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);
            }

            // Reconnect and verify SyncGachaAsync preserves choice pack used state
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();
                var stdRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "standard");
                Assert.Equal(300, stdRole.TotalPullCount);
                Assert.Equal(0, stdRole.ChoicePackCount);
                Assert.True(stdRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexChoicePack]);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task ChoicePack_NewChar_DuplicateToken_AndMaxPotentialConversion_WorkAuthoritatively()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var tempAssets = TestPaths.CreateTempDir("gacha_choice_conv_assets");
        var storeDir = TestPaths.CreateTempDir("gacha_choice_conv_store");

        try
        {
            TestPaths.CopyDirectory(TestPaths.AssetsDir, tempAssets);
            var gachaConfigPath = Path.Combine(tempAssets, "configs", "GachaConfig.json");
            var cfgText = await File.ReadAllTextAsync(gachaConfigPath);
            await File.WriteAllTextAsync(gachaConfigPath, cfgText.Replace("\"unlock_all_chars\": true", "\"unlock_all_chars\": false"));

            await using var app = CreateTestApp(confPort, gamePort, tempAssets, storeDir);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            // Pre-create a starter player with 3 choice packs on standard:
            //   - chr_0015_lifeng is NOT owned (tests NEW character grant)
            //   - chr_0026_lastrite IS owned at PotentialLevel=0 (tests DUPLICATE token + charTicket conversion)
            //   - chr_0029_pograni IS owned at PotentialLevel=5 (tests MAX POTENTIAL overflow potentialticket + charTicket conversion)
            var uid = "gachachoiceconv";
            var save = await store.LoadOrCreateAsync(uid, assets);
            var lastrite = save.CharBag.FindByTemplateId(assets.CharStrToNum["chr_0026_lastrite"]);
            Assert.NotNull(lastrite);
            lastrite!.PotentialLevel = 0;

            var pograniNum = assets.CharStrToNum["chr_0029_pograni"];
            var pograniWpn = save.ItemBag.AddWeapon(assets.ResolveDefaultWeaponTemplateId("chr_0029_pograni"), 1, 0);
            save.CharBag.AddChar(new CharRecord
            {
                TemplateId = pograniNum,
                Level = 1,
                Hp = 100.0,
                UltimateSp = 100.0f,
                WeaponInstId = pograniWpn.InstId,
                PotentialLevel = 5,
                Talents = new CharTalentsRecord()
            });
            var stdRec = save.Gacha.GetOrAddPool("standard");
            stdRec.TotalPullCount = 300;
            stdRec.ChoicePackGranted = true;
            stdRec.ChoicePackCount = 3;
            await store.SaveAsync(save);

            var charTicketBefore = save.Wallet.GetValueOrDefault("item_gachabyproducts_charticket", 0);
            var potTicketBefore = save.Wallet.GetValueOrDefault("item_gachabyproducts_potentialticket", 0);

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);
                var syncRole = sync.OfType<SC_GACHA_SYNC>().Single()
                    .CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "standard");
                Assert.Equal(3, syncRole.ChoicePackCount);

                // 1) Unowned char -> SC_CHAR_BAG_ADD_CHAR + default weapon
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0015_lifeng"
                });
                var newCharMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                var addedChar = newCharMsgs.OfType<SC_CHAR_BAG_ADD_CHAR>().Single();
                Assert.Equal("chr_0015_lifeng", addedChar.Char.Templateid);
                Assert.Equal(2, newCharMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single().GachaPoolRoleData.ChoicePackCount);

                // 2) Owned char at potential 0 -> potential token + 50 charTicket (no duplicate CharRecord)
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0026_lastrite"
                });
                var dupMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                Assert.Empty(dupMsgs.OfType<SC_CHAR_BAG_ADD_CHAR>());
                Assert.Contains(
                    dupMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>(),
                    m => m.Depot.TryGetValue(10, out var d) && d.Items.GetValueOrDefault("item_charpotentialup_chr_0026_lastrite") == 1);
                Assert.Contains(
                    dupMsgs.OfType<SC_WALLET_SYNC_MONEY>(),
                    w => w.Id == "item_gachabyproducts_charticket" && w.OpAmount == 50);
                Assert.Equal(1, dupMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single().GachaPoolRoleData.ChoicePackCount);

                // 3) Owned char at max potential 5 -> +10 potentialticket + 50 charTicket
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = "chr_0029_pograni"
                });
                var maxPotMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                Assert.Empty(maxPotMsgs.OfType<SC_CHAR_BAG_ADD_CHAR>());
                Assert.Contains(
                    maxPotMsgs.OfType<SC_WALLET_SYNC_MONEY>(),
                    w => w.Id == "item_gachabyproducts_potentialticket" && w.OpAmount == 10);
                Assert.Contains(
                    maxPotMsgs.OfType<SC_WALLET_SYNC_MONEY>(),
                    w => w.Id == "item_gachabyproducts_charticket" && w.OpAmount == 50);
                Assert.Equal(0, maxPotMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single().GachaPoolRoleData.ChoicePackCount);
            }

            var finalSave = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(finalSave);
            Assert.NotNull(finalSave!.CharBag.FindByTemplateId(assets.CharStrToNum["chr_0015_lifeng"]));
            Assert.Equal(1, finalSave.CharBag.Chars.Count(c => c.TemplateId == assets.CharStrToNum["chr_0026_lastrite"]));
            Assert.Equal(1, finalSave.ItemBag.StackableDepot[10]["item_charpotentialup_chr_0026_lastrite"]);
            Assert.Equal(charTicketBefore + 100, finalSave.Wallet["item_gachabyproducts_charticket"]);
            Assert.Equal(potTicketBefore + 10, finalSave.Wallet["item_gachabyproducts_potentialticket"]);
            Assert.Equal(
                ["chr_0015_lifeng", "chr_0026_lastrite", "chr_0029_pograni"],
                finalSave.Gacha.Pools["standard"].SelectedChoicePackItems);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(tempAssets);
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task LegacySaveCatchUp_ConfirmReward_GrantsOnceAndNeverDuplicates()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_legacy_confirm");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            // Simulate a legacy save with 60 pulls on special_1_7_1 and no OnceAutoRewardCheckMap entries yet
            var uid = "gachalegacy01";
            var save = await store.LoadOrCreateAsync(uid, assets);
            var specialRec = save.Gacha.GetOrAddPool("special_1_7_1");
            specialRec.TotalPullCount = 60;
            await store.SaveAsync(save);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            await client.LoginAndCollectInitialSyncAsync(uid);

            // First confirm catches up and grants the testimonial item once with toast
            await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
            {
                GachaType = 0,
                GachaPoolId = "special_1_7_1",
                GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                RewardIndexes = { (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial }
            });
            var msgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
            var toast = msgs.OfType<SC_REWARD_TOAST_BEGIN>().Single();
            Assert.Equal(RewardSourceGachaCharacterExtra, toast.RewardSourceType);
            Assert.Contains(
                msgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>(),
                m => m.Depot.TryGetValue(10, out var d) && d.Items.GetValueOrDefault("item_gacha_introletter_1_7_1") == 1);
            Assert.True(msgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single()
                .GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial]);

            // Second confirm must NOT grant a second item
            await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
            {
                GachaType = 0,
                GachaPoolId = "special_1_7_1",
                GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                RewardIndexes = { (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial }
            });
            var retryMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
            Assert.Empty(retryMsgs.OfType<SC_REWARD_TOAST_BEGIN>());
            Assert.Empty(retryMsgs.OfType<SC_ITEM_BAG_SCOPE_MODIFY>());

            var reloaded = await store.LoadIfExistsAsync(uid, assets);
            Assert.Equal(1, reloaded!.ItemBag.StackableDepot[10]["item_gacha_introletter_1_7_1"]);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task RerunPool_ThreeFreeTenPullMilestones_AndInvalidConfirmRejections()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_rerun_free");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var uid = "gacharerun01";
            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // Rerun char pool (type 4): free ten-pull unlocked at 30, 60, 90 pulls
                for (var i = 0; i < 9; i++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "rerun_chr_aglina"
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    var totalPulls = (i + 1) * 10;
                    var expectedFree = totalPulls switch
                    {
                        >= 90 => 3,
                        >= 60 => 2,
                        >= 30 => 1,
                        _ => 0
                    };
                    Assert.Equal(expectedFree, role.GachaPoolRoleData.FreeTenPullCount);
                }

                // Spend all 3 free ten-pulls -> marks indexes 1, 6, 7 in OnceAutoRewardCheckMap
                for (var f = 0; f < 3; f++)
                {
                    await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                    {
                        GachaType = 0,
                        GachaPoolId = "rerun_chr_aglina",
                        IsFree = true
                    });
                    await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                    var role = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                    Assert.Equal(2 - f, role.GachaPoolRoleData.FreeTenPullCount);
                }

                // 4th free ten-pull must fail
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "rerun_chr_aglina",
                    IsFree = true
                });
                Assert.Equal((int)CODE.ErrGachaPoolFreeTenPullNotEnough, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Invalid confirm requests (invalid pool, empty indexes, out-of-range once index)
                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "bad_pool",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                    RewardIndexes = { 1 }
                });
                Assert.Equal((int)CODE.ErrGachaPoolNotOpen, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "rerun_chr_aglina",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_CONFIRM_REWARD_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "rerun_chr_aglina",
                    GachaRewardType = GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward,
                    RewardIndexes = { 99 }
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);
            }

            // Reconnect and verify all 3 free-ten-pull used flags persist
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();
                var rerunRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "rerun_chr_aglina");
                Assert.Equal(120, rerunRole.TotalPullCount);
                Assert.Equal(0, rerunRole.FreeTenPullCount);
                Assert.True(rerunRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull]);
                Assert.True(rerunRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull2]);
                Assert.True(rerunRole.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull3]);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task ExecutePulls_StrictPoolLookup_AndHistoricalMilestoneLoginBackfill()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_strict_and_backfill");

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();
            const string uid = "gachabackfill1";

            // Seed a legacy save with historical pull counts reached before milestone tracking existed.
            var seeded = await store.LoadOrCreateAsync(uid, assets);
            var stdRec = seeded.Gacha.GetOrAddPool("standard");
            stdRec.TotalPullCount = 300;
            stdRec.ChoicePackCount = 0;
            stdRec.ChoicePackGranted = false;

            var specialRec = seeded.Gacha.GetOrAddPool("special_1_7_1");
            specialRec.TotalPullCount = 35;
            specialRec.FreeTenPullCount = 0;
            specialRec.FreeTenPullGrantedMask = 0;

            var rerunRec = seeded.Gacha.GetOrAddPool("rerun_chr_aglina");
            rerunRec.TotalPullCount = 65;
            rerunRec.FreeTenPullCount = 0;
            rerunRec.FreeTenPullGrantedMask = 0;
            rerunRec.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull] = true;

            await store.SaveAsync(seeded);

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();

                var stdRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "standard");
                Assert.Equal(300, stdRole.TotalPullCount);
                Assert.Equal(1, stdRole.ChoicePackCount);

                var specialRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "special_1_7_1");
                Assert.Equal(35, specialRole.TotalPullCount);
                Assert.Equal(1, specialRole.FreeTenPullCount);

                var rerunRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "rerun_chr_aglina");
                Assert.Equal(65, rerunRole.TotalPullCount);
                Assert.Equal(1, rerunRole.FreeTenPullCount);

                // P2-10: Strict pool lookup in ExecutePullsAsync must reject unknown, empty, or mismatched-type pool IDs.
                await client.SendAsync(new CS_GACHA_SINGLE_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "nonexistent_pool_id"
                });
                Assert.Equal((int)CODE.ErrGachaPoolNotOpen, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = ""
                });
                Assert.Equal((int)CODE.ErrGachaPoolNotOpen, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 1,
                    GachaPoolId = "standard"
                });
                Assert.Equal((int)CODE.ErrGachaPoolNotOpen, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);

                // Spend the backfilled free ten-pull on special_1_7_1 and claim the backfilled 300-pull choice pack on standard.
                await client.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "special_1_7_1",
                    IsFree = true
                });
                await client.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                var specialAfterFree = await client.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal(45, specialAfterFree.GachaPoolRoleData.TotalPullCount);
                Assert.Equal(0, specialAfterFree.GachaPoolRoleData.FreeTenPullCount);

                var stdPoolCfg = assets.GachaConfig.FindPool("standard")!;
                var candidateCharId = stdPoolCfg.Star6Candidates.First();
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = candidateCharId
                });
                var choiceMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                var stdAfterChoice = choiceMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single();
                Assert.Equal(0, stdAfterChoice.GachaPoolRoleData.ChoicePackCount);
                Assert.True(stdAfterChoice.GachaPoolRoleData.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexChoicePack]);
            }

            // Re-login and verify historical backfill is idempotent and does NOT re-grant spent milestones.
            await using (var reconnect = new HeadlessClient())
            {
                await reconnect.ConnectAsync("127.0.0.1", gamePort);
                var sync2 = await reconnect.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync2 = sync2.OfType<SC_GACHA_SYNC>().Single();

                var stdRole2 = gachaSync2.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "standard");
                Assert.Equal(300, stdRole2.TotalPullCount);
                Assert.Equal(0, stdRole2.ChoicePackCount);

                var specialRole2 = gachaSync2.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "special_1_7_1");
                Assert.Equal(45, specialRole2.TotalPullCount);
                Assert.Equal(0, specialRole2.FreeTenPullCount);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    private sealed class ToggleFailSavePlayerStore(IPlayerStore inner) : IPlayerStore
    {
        public bool FailNextSave { get; set; }

        public Task<PlayerSaveData> LoadOrCreateAsync(string uid, AssetManager assets, CancellationToken ct = default) =>
            inner.LoadOrCreateAsync(uid, assets, ct);

        public Task<PlayerSaveData?> LoadIfExistsAsync(string uid, AssetManager assets, CancellationToken ct = default) =>
            inner.LoadIfExistsAsync(uid, assets, ct);

        public Task<string?> FindUidByRoleIdAsync(ulong roleId, CancellationToken ct = default) =>
            inner.FindUidByRoleIdAsync(roleId, ct);

        public Task<PlayerSaveData?> LoadByRoleIdAsync(ulong roleId, AssetManager assets, CancellationToken ct = default) =>
            inner.LoadByRoleIdAsync(roleId, assets, ct);

        public Task<IReadOnlyList<PlayerSaveData>> ListAllPlayersAsync(AssetManager assets, CancellationToken ct = default) =>
            inner.ListAllPlayersAsync(assets, ct);

        public Task SaveAsync(PlayerSaveData player, CancellationToken ct = default)
        {
            if (FailNextSave)
                throw new IOException("Simulated disk full during SaveAsync.");
            return inner.SaveAsync(player, ct);
        }

        public Task<bool> MutatePlayerAsync(
            string uid,
            AssetManager assets,
            PlayerSaveData? livePlayer,
            Func<PlayerSaveData, Task<bool>> mutator,
            CancellationToken ct = default) =>
            inner.MutatePlayerAsync(uid, assets, livePlayer, mutator, ct);

        public Task<bool> MutateTwoPlayersAsync(
            string uidA,
            string uidB,
            AssetManager assets,
            PlayerSaveData? liveA,
            PlayerSaveData? liveB,
            Func<PlayerSaveData, PlayerSaveData, Task<bool>> mutator,
            CancellationToken ct = default) =>
            inner.MutateTwoPlayersAsync(uidA, uidB, assets, liveA, liveB, mutator, ct);

        public Task<bool> ExistsAsync(string uid, CancellationToken ct = default) =>
            inner.ExistsAsync(uid, ct);

        public Task<IReadOnlyList<string>> ListUidsAsync(CancellationToken ct = default) =>
            inner.ListUidsAsync(ct);

        public Task RegisterShareCodeAsync(string shareCode, SharedBlueprintIndexEntry entry, CancellationToken ct = default) =>
            inner.RegisterShareCodeAsync(shareCode, entry, ct);

        public Task<SharedBlueprintIndexEntry?> ResolveShareCodeAsync(string shareCode, CancellationToken ct = default) =>
            inner.ResolveShareCodeAsync(shareCode, ct);
    }

    [Fact]
    public async Task GachaAndSpaceship_SaveFailure_PersistsBeforeFlush_RollsBackAndEmitsNoSuccessPackets()
    {
        var storeDir = TestPaths.CreateTempDir("gacha_ship_save_fail");
        try
        {
            var opts = new ServerOptions
            {
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };
            using var assets = new AssetManager(opts, NullLogger<AssetManager>.Instance);
            await assets.LoadAllAsync(enableHotReload: false);
            var jsonStore = new JsonPlayerStore(opts, NullLogger<JsonPlayerStore>.Instance);
            var failingStore = new ToggleFailSavePlayerStore(jsonStore);
            var sessions = new SessionRegistry();
            var trainers = new TrainerStateStore();
            var inventory = new InventoryService(trainers);
            var gachaHandlers = new GachaHandlers(inventory, NullLogger<GachaHandlers>.Instance);
            var spaceshipHandlers = new SpaceshipHandlers(inventory, trainers, failingStore, sessions, NullLogger<SpaceshipHandlers>.Instance);

            const string uid = "savefail01";
            var player = await jsonStore.LoadOrCreateAsync(uid, assets);
            var giftCharId = player.Spaceship.Chars.Values
                .Select(c => c.CharId)
                .FirstOrDefault(id => SpaceshipHandlers.TryResolveCharPresentRewardId(id, assets, out _))
                ?? assets.Characters.Keys.First(id => SpaceshipHandlers.TryResolveCharPresentRewardId(id, assets, out _));
            if (player.Spaceship.Chars.TryGetValue(giftCharId, out var existingGiftChar))
                existingGiftChar.IsPresented = false;
            await jsonStore.SaveAsync(player);

            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            using var clientTcp = new TcpClient();
            var acceptTask = listener.AcceptTcpClientAsync();
            await clientTcp.ConnectAsync(IPAddress.Loopback, port);
            using var serverTcp = await acceptTask;

            await using var gameSession = new GameSession(
                serverTcp,
                opts,
                assets,
                failingStore,
                loginSync: null!,
                dispatcher: null!,
                sessions,
                NullLogger.Instance);
            var ctx = new PlayerSessionContext(gameSession, player, assets, failingStore, sessions.GetPlayerLock(uid));

            var initialCharCount = player.CharBag.Chars.Count;
            var initialWeaponCount = player.ItemBag.Weapons.Count;
            var initialWalletSnapshot = new Dictionary<string, long>(player.Wallet);

            // 1. Arm SaveAsync failure and attempt a gacha 10-pull -> must throw, roll back memory, and emit ZERO frames.
            failingStore.FailNextSave = true;
            await Assert.ThrowsAsync<IOException>(() =>
                gachaHandlers.OnTenPullAsync(
                    ctx,
                    new CS_GACHA_TEN_PULL_REQ { GachaType = 0, GachaPoolId = "standard" },
                    CancellationToken.None));

            Assert.Equal(0, ctx.Player.Gacha.Pools.GetValueOrDefault("standard")?.TotalPullCount ?? 0);
            Assert.Equal(initialCharCount, ctx.Player.CharBag.Chars.Count);
            Assert.Equal(initialWeaponCount, ctx.Player.ItemBag.Weapons.Count);
            Assert.Equal(initialWalletSnapshot, ctx.Player.Wallet);
            Assert.Equal(0, clientTcp.Available);

            // 2. Arm SaveAsync failure and attempt Spaceship OnRecvGiftFromCharAsync -> must throw, roll back memory, and emit ZERO frames.
            await Assert.ThrowsAsync<IOException>(() =>
                spaceshipHandlers.OnRecvGiftFromCharAsync(
                    ctx,
                    new CS_SPACESHIP_RECV_GIFT_FROM_CHAR { CharId = giftCharId },
                    CancellationToken.None));

            Assert.False(ctx.Player.Spaceship.Chars.TryGetValue(giftCharId, out var rolledBackGiftChar) && rolledBackGiftChar.IsPresented);
            Assert.Equal(initialWalletSnapshot, ctx.Player.Wallet);
            Assert.Equal(0, clientTcp.Available);

            // 3. Disarm SaveAsync failure -> both operations now persist cleanly and flush their success packets!
            failingStore.FailNextSave = false;
            await gachaHandlers.OnTenPullAsync(
                ctx,
                new CS_GACHA_TEN_PULL_REQ { GachaType = 0, GachaPoolId = "standard" },
                CancellationToken.None);
            await spaceshipHandlers.OnRecvGiftFromCharAsync(
                ctx,
                new CS_SPACESHIP_RECV_GIFT_FROM_CHAR { CharId = giftCharId },
                CancellationToken.None);

            var clientStream = clientTcp.GetStream();
            var receivedTypes = new List<Type>();
            using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (receivedTypes.Count == 0 || clientTcp.Available > 0 || !receivedTypes.Contains(typeof(SC_SPACESHIP_MODIFY_CHAR)))
            {
                var (frame, err) = await PacketFrameCodec.ReadAsync(clientStream, validateCsMessageId: false, readCts.Token);
                Assert.Equal(FrameReadError.None, err);
                Assert.True(MessageRegistry.TryGetScEntry(frame.Head.Msgid, out var entry));
                receivedTypes.Add(entry.Parser.ParseFrom(frame.Body).GetType());
            }

            Assert.Contains(typeof(SC_GACHA_SYNC_PULL_RESULT), receivedTypes);
            Assert.Contains(typeof(SC_GACHA_MODIFY_POOL_ROLE_DATA), receivedTypes);
            Assert.Contains(typeof(SC_SPACESHIP_RECV_GIFT_FROM_CHAR), receivedTypes);
            Assert.True(ctx.Player.Spaceship.Chars[giftCharId].IsPresented);
            var diskSaved = await jsonStore.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(diskSaved);
            Assert.Equal(10, diskSaved!.Gacha.Pools["standard"].TotalPullCount);
            Assert.True(diskSaved.Spaceship.Chars[giftCharId].IsPresented);
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task GachaTenPull_MidOutboxDisconnect_ReplaysCompleteBatchAndPreventsDuplicatePullOnReconnect()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_mid_outbox_drop");
        const string uid = "gachadrop01";

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<SessionRegistry>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();

            string token1;
            ulong pullUpSeq;
            ulong firstFrameDownSeq;

            // 1. Login and drop the socket deterministically right after frame 0 of the 10-pull outbox is written.
            await using (var client1 = new HeadlessClient())
            {
                await client1.ConnectAsync("127.0.0.1", gamePort);
                var sync1 = await client1.LoginAndCollectInitialSyncAsync(uid);
                token1 = sync1.OfType<SC_LOGIN>().Single().ReconnectToken;

                Assert.True(sessions.TryGet(uid, out var ctx1) && ctx1 is not null);
                var hookProp = typeof(GameSession).GetProperty(
                    "OnBeforeBatchFrameWriteForTest",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(hookProp);
                hookProp!.SetValue(ctx1!.Session, new Action<int>(frameIndex =>
                {
                    if (frameIndex == 1)
                        throw new IOException("Simulated mid-outbox socket drop.", new SocketException((int)SocketError.ConnectionReset));
                }));

                await client1.SendAsync(new CS_GACHA_TEN_PULL_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard"
                });
                pullUpSeq = client1.LastSentUpSeqId;

                var firstFrame = await client1.ReadNextRawAsync(TimeSpan.FromSeconds(5));
                Assert.NotNull(firstFrame);
                firstFrameDownSeq = firstFrame!.Value.Head.DownSeqid;
                Assert.IsNotType<SC_GACHA_SYNC_PULL_RESULT>(firstFrame.Value.Message);

                // Connection closes immediately after frame 0.
                var eofOrErr = false;
                try
                {
                    eofOrErr = await client1.ReadNextRawAsync(TimeSpan.FromSeconds(3)) is null;
                }
                catch (IOException)
                {
                    eofOrErr = true;
                }
                Assert.True(eofOrErr);
            }

            var waitDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (sessions.TryGet(uid, out _) && DateTime.UtcNow < waitDeadline)
                await Task.Delay(20);
            Assert.False(sessions.TryGet(uid, out _));

            // 2. Seamlessly reconnect with LastRecvDownSeqid = firstFrameDownSeq:
            // Must report LastRecvUpSeqid == pullUpSeq AND replay the full pull result + pool update!
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                await client2.SendAsync(new CS_LOGIN
                {
                    Uid = uid,
                    ClientVersion = "1.7.2",
                    ReconnectToken = token1,
                    LastRecvDownSeqid = firstFrameDownSeq
                });

                var loginFrame = await client2.ReadNextRawAsync();
                Assert.NotNull(loginFrame);
                var scLogin2 = Assert.IsType<SC_LOGIN>(loginFrame!.Value.Message);
                Assert.True(scLogin2.IsReconnect);
                Assert.Equal(pullUpSeq, scLogin2.LastRecvUpSeqid);

                var replayed = new List<IMessage>();
                ulong lastDown = 0;
                while (true)
                {
                    var item = await client2.ReadNextRawAsync();
                    Assert.NotNull(item);
                    lastDown = item!.Value.Head.DownSeqid;
                    replayed.Add(item.Value.Message);
                    if (item.Value.Message is SC_RECONNECT_INCR)
                        break;
                }
                client2.SetExpectedDownSeqId(lastDown + 1);

                var pullRes = Assert.Single(replayed.OfType<SC_GACHA_SYNC_PULL_RESULT>());
                Assert.Equal(10, pullRes.FinalResults.Count);
                var roleUpdate = Assert.Single(replayed.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>());
                Assert.Equal(10, roleUpdate.GachaPoolRoleData.TotalPullCount);

                // 3. Even if a buggy client retries the exact same UpSeqid == pullUpSeq, server MUST NOT execute a second 10-pull!
                var dupFrame = PacketFrameCodec.Encode(
                    MessageRegistry.GetCsMessageId<CS_GACHA_TEN_PULL_REQ>(),
                    pullUpSeq,
                    downSeqId: 0,
                    new CS_GACHA_TEN_PULL_REQ { GachaType = 0, GachaPoolId = "standard" });
                await client2.SendRawAsync(dupFrame);

                // Send a ping barrier to verify no duplicate pull packets were emitted.
                var pingFrame = PacketFrameCodec.Encode(
                    MessageRegistry.GetCsMessageId<CS_PING>(),
                    pullUpSeq + 1,
                    downSeqId: 0,
                    new CS_PING { ClientTs = 991122 });
                await client2.SendRawAsync(pingFrame);

                var afterDup = new List<IMessage>();
                while (true)
                {
                    var item = await client2.ReadNextAsync();
                    Assert.NotNull(item);
                    afterDup.Add(item!.Value.Message);
                    if (item.Value.Message is SC_PING p && p.ClientTs == 991122)
                        break;
                }
                Assert.Empty(afterDup.OfType<SC_GACHA_SYNC_PULL_RESULT>());
                Assert.Empty(afterDup.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>());

                // 4. Subsequent new pull with a fresh UpSeqid executes normally (10 -> 11).
                var nextPullFrame = PacketFrameCodec.Encode(
                    MessageRegistry.GetCsMessageId<CS_GACHA_SINGLE_PULL_REQ>(),
                    pullUpSeq + 2,
                    downSeqId: 0,
                    new CS_GACHA_SINGLE_PULL_REQ { GachaType = 0, GachaPoolId = "standard" });
                await client2.SendRawAsync(nextPullFrame);
                var singleRes = await client2.ExpectAsync<SC_GACHA_SYNC_PULL_RESULT>();
                Assert.Single(singleRes.FinalResults);
                var roleAfterSingle = await client2.ExpectAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>();
                Assert.Equal(11, roleAfterSingle.GachaPoolRoleData.TotalPullCount);
            }

            var saved = await store.LoadIfExistsAsync(uid, assets);
            Assert.NotNull(saved);
            Assert.Equal(11, saved!.Gacha.Pools["standard"].TotalPullCount);

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    [Fact]
    public async Task BackfillHistoricalMilestones_ReconcilesExistingUnspentBalances_WithoutDuplicatingEntitlements()
    {
        var confPort = TestPaths.ReserveFreePort();
        var gamePort = TestPaths.ReserveFreePort();
        var storeDir = TestPaths.CreateTempDir("gacha_backfill_existing_balance");
        const string uid = "gachabackbal1";

        try
        {
            await using var app = CreateTestApp(confPort, gamePort, TestPaths.AssetsDir, storeDir);
            await app.StartAsync();

            var store = app.Services.GetRequiredService<IPlayerStore>();
            var assets = app.Services.GetRequiredService<AssetManager>();

            // Seed existing unspent balances on standard, special, and rerun pools, then null out grant flags on disk.
            var seeded = await store.LoadOrCreateAsync(uid, assets);
            var stdRec = seeded.Gacha.GetOrAddPool("standard");
            stdRec.TotalPullCount = 300;
            stdRec.ChoicePackCount = 1;
            stdRec.ChoicePackGranted = true;

            var specialRec = seeded.Gacha.GetOrAddPool("special_1_7_1");
            specialRec.TotalPullCount = 35;
            specialRec.FreeTenPullCount = 1;
            specialRec.FreeTenPullGrantedMask = 1;

            var rerunRec = seeded.Gacha.GetOrAddPool("rerun_chr_aglina");
            rerunRec.TotalPullCount = 65;
            rerunRec.FreeTenPullCount = 1;
            rerunRec.FreeTenPullGrantedMask = 3;
            rerunRec.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull] = true;

            await store.SaveAsync(seeded);

            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            var rootNode = JsonNode.Parse(await File.ReadAllTextAsync(savePath))!.AsObject();
            var poolsNode = rootNode["gacha"]!["pools"]!.AsObject();
            poolsNode["standard"]!["choicePackGranted"] = null;
            poolsNode["special_1_7_1"]!["freeTenPullGrantedMask"] = null;
            poolsNode["rerun_chr_aglina"]!["freeTenPullGrantedMask"] = null;
            await File.WriteAllTextAsync(savePath, rootNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);
                var gachaSync = sync.OfType<SC_GACHA_SYNC>().Single();

                var stdRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "standard");
                Assert.Equal(1, stdRole.ChoicePackCount);

                var specialRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "special_1_7_1");
                Assert.Equal(1, specialRole.FreeTenPullCount);

                var rerunRole = gachaSync.CharGachaPool.GachaPoolRoleDatas.Single(r => r.GachaPoolId == "rerun_chr_aglina");
                Assert.Equal(1, rerunRole.FreeTenPullCount);

                // Redeem the single choice pack and verify a second redemption is rejected (was never duplicated to 2).
                var candidateCharId = assets.GachaConfig.FindPool("standard")!.Star6Candidates.First();
                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = candidateCharId
                });
                var choiceMsgs = await CollectUntilAsync<SC_GACHA_MODIFY_POOL_ROLE_DATA>(client);
                Assert.Equal(0, choiceMsgs.OfType<SC_GACHA_MODIFY_POOL_ROLE_DATA>().Single().GachaPoolRoleData.ChoicePackCount);

                await client.SendAsync(new CS_GACHA_SELECT_CHOICE_PACK_REQ
                {
                    GachaType = 0,
                    GachaPoolId = "standard",
                    SelectItemId = candidateCharId
                });
                Assert.Equal((int)CODE.ErrCommonParamInvalid, (await client.ExpectAsync<SC_NTF_ERROR_CODE>()).ErrorCode);
            }

            await app.StopAsync();
        }
        finally
        {
            CleanupDir(storeDir);
        }
    }

    private static Microsoft.AspNetCore.Builder.WebApplication CreateTestApp(
        int confPort,
        int gamePort,
        string assetsDir,
        string storeDir)
    {
        return ServerHostFactory.CreateApp(new ServerOptions
        {
            ConfAddr = $"127.0.0.1:{confPort}",
            GameAddr = $"127.0.0.1:{gamePort}",
            AssetsDir = assetsDir,
            StoreDir = storeDir,
            EnableHotReload = false,
            EnableAdminConsole = false
        });
    }

    private static async Task<List<IMessage>> CollectUntilAsync<T>(HeadlessClient client, TimeSpan? timeout = null)
        where T : class, IMessage<T>
    {
        var collected = new List<IMessage>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;
            var item = await client.ReadNextAsync(remaining);
            if (item is null)
                throw new InvalidOperationException($"Connection closed while waiting for {typeof(T).Name}.");
            collected.Add(item.Value.Message);
            if (item.Value.Message is T)
                return collected;
        }
        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
    }

    private static void CleanupDir(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
