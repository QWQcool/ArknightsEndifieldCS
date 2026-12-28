using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Google.Protobuf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Regression suite for binary-verified 1.7.2 live-client fixes:
/// Endgame default sync (progression, missions, 358 doodad groups, world POIs &amp; mist fog,
/// factory core zones / bandwidth / Lv 3 panels / default hubs / cross-domain teleport),
/// non-destructive Schema v2 -> v3 save migration (preserving custom teams, wallet, and >695 bitsets),
/// and live GM progression commands (preset, advlv, worldlv, mission track) with reconnect persistence.
/// </summary>
public sealed class LiveClientFixesRegressionTests
{
    private static readonly JsonSerializerOptions WriteJsonOpts = new()
    {
        WriteIndented = true
    };

    [Fact]
    public async Task DefaultEndgameSync_PopulatesDoodadsFactoryCoreZonesPoisMissionsAndClearsAllMist()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("livefix_endgame");
        const string uid = "livefix01";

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
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);

            // 1. Progression (Image 5)
            var baseData = sync.OfType<SC_SYNC_BASE_DATA>().Single();
            Assert.Equal(60u, baseData.Level);

            var advSync = sync.OfType<SC_ADVENTURE_SYNC_ALL>().Single();
            Assert.Equal(60, advSync.Level);
            Assert.Equal(7, advSync.WorldLevel);
            Assert.Equal(7, advSync.UnlockWorldLevel);

            var dungeonStatus = sync.OfType<SC_SYNC_FULL_DUNGEON_STATUS>().Single();
            Assert.Equal(360u, dungeonStatus.CurStamina);

            var bookSync = sync.OfType<SC_ADVENTURE_BOOK_SYNC>().Single();
            Assert.Equal(12, bookSync.AdventureBookStage);

            // 2. Missions (Image 1)
            var missionSync = sync.OfType<SC_SYNC_ALL_MISSION>().Single();
            Assert.True(missionSync.Missions.Count >= 150, $"Expected >= 150 missions, got {missionSync.Missions.Count}");

            foreach (var completedId in new[] { "m0m2", "m0m3", "m0m4", "m0m5", "e1m1", "e6m5" })
            {
                Assert.True(missionSync.Missions.TryGetValue(completedId, out var completed), $"Missing mission '{completedId}'.");
                Assert.Equal(3, completed.MissionState);
            }

            foreach (var activeId in new[] { "e12m6d7", "sm2l2m3", "gm02m11" })
            {
                Assert.True(missionSync.Missions.TryGetValue(activeId, out var active), $"Missing active mission '{activeId}'.");
                Assert.Equal(2, active.MissionState);
            }

            foreach (var questId in new[] { "e12m6d7_q#3", "sm2l2m3_q#1", "gm02m11_q#1" })
            {
                Assert.True(missionSync.CurQuests.TryGetValue(questId, out var quest), $"Missing active quest '{questId}'.");
                Assert.NotEmpty(quest.QuestObjectives);
            }

            Assert.Equal("e12m6d7", missionSync.CurMainMissionId);
            Assert.Equal("sm2l2m3", missionSync.TrackMissionId);
            Assert.Equal(7UL, missionSync.EarlyAcceptMissionChapters);

            // 3. Mine / Doodad Icons (Image 2)
            var doodadSync = sync.OfType<SC_SYNC_ALL_DOODAD_GROUP>().Single();
            Assert.Equal(358, doodadSync.DoodadGroupInfoList.Count);

            var wulingNorthMine = Assert.Single(doodadSync.DoodadGroupInfoList, d => d.GroupId == 23100150061UL);
            Assert.Equal(231, wulingNorthMine.SceneNumId);
            Assert.True(wulingNorthMine.MaxCount > 0);
            Assert.Equal(wulingNorthMine.MaxCount, wulingNorthMine.CurCount);
            Assert.True(wulingNorthMine.ChildrenUnlock.Count > 0);
            Assert.True(wulingNorthMine.ChildrenExist.Count > 0);

            var wulingCityMine = Assert.Single(doodadSync.DoodadGroupInfoList, d => d.GroupId == 22800173034UL);
            Assert.Equal(228, wulingCityMine.SceneNumId);
            Assert.True(wulingCityMine.MaxCount > 0);
            Assert.Equal(wulingCityMine.MaxCount, wulingCityMine.CurCount);
            Assert.True(wulingCityMine.ChildrenUnlock.Count > 0);
            Assert.True(wulingCityMine.ChildrenExist.Count > 0);

            // 4. World POIs & Mist Fog (Image 3)
            var kiteSync = sync.OfType<SC_KITE_STATION_SYNC_ALL>().Single();
            Assert.True(kiteSync.KiteStations.TryGetValue("kitestation_002_1", out var kite002));
            Assert.Equal(4, kite002.CurLevel);
            Assert.InRange(kite002.UnlockTms, 1L, 253_402_300_799L);
            Assert.True(kiteSync.KiteStations.ContainsKey("kitestation_004_1"));

            var settlementSync = sync.OfType<SC_SETTLEMENT_SYNC_ALL>().Single();
            Assert.Equal(6, settlementSync.Settlements.Count);
            Assert.All(settlementSync.Settlements, s => Assert.Equal(4, s.Level));

            var depotSync = sync.OfType<SC_DOMAIN_DEPOT_SYNC_ALL_INFO>().Single();
            Assert.Equal(5, depotSync.DomainDepotInfoList.Count);
            Assert.All(depotSync.DomainDepotInfoList, d =>
            {
                Assert.Equal(4, d.Level);
                Assert.True(d.CanPackage);
            });

            var recycleSync = sync.OfType<SC_RECYCLE_BIN_SYSTEM_SYNC_ALL>().Single();
            Assert.Equal(16, recycleSync.RecycleBins.Count);
            Assert.All(recycleSync.RecycleBins, b => Assert.Equal(4, b.Lv));

            var roleSceneSync = sync.OfType<SC_SYNC_ALL_ROLE_SCENE>().Single();
            var lv002Areas = Assert.Single(roleSceneSync.UnlockAreaInfo, a => a.SceneId == "map02_lv002");
            Assert.Contains("region_map02_lv002", lv002Areas.UnlockAreaId);

            var mapMarkSync = sync.OfType<SC_SCENE_MAP_MARK_SYNC>().Single();
            Assert.True(mapMarkSync.SceneStaticMapMarkList.Count >= 200);

            var bitsetSync = sync.OfType<SC_SYNC_ALL_BITSET>().Single();
            var mistUnlocked = bitsetSync.Bitset.Single(b => b.Type == 62);
            var mistWatched = bitsetSync.Bitset.Single(b => b.Type == 67);
            foreach (var mistBit in new[] { 227, 350, 306 })
            {
                Assert.True(IsBitSet(mistUnlocked, mistBit), $"Expected mist bit {mistBit} set in bitset type 62.");
                Assert.True(IsBitSet(mistWatched, mistBit), $"Expected mist bit {mistBit} set in bitset type 67.");
            }

            // 5. Factory Core Zone, Bandwidth & Power (Images 3, 4, 5)
            var domainDevSync = sync.OfType<SC_DOMAIN_DEVELOPMENT_SYSTEM_SYNC>().Single();
            Assert.Equal(12u, domainDevSync.Domains.Single(d => d.ChapterId == "domain_1").DevDegree.Level);
            Assert.Equal(33u, domainDevSync.Domains.Single(d => d.ChapterId == "domain_2").DevDegree.Level);

            var facSync = sync.OfType<SC_FACTORY_SYNC>().Single();
            Assert.Contains(facSync.Stt.Packages, p => p.Id == "tech_group_tundra" && p.State == 1);
            Assert.Contains(facSync.Stt.Packages, p => p.Id == "tech_group_jinlong" && p.State == 1);
            Assert.Equal(6, facSync.Stt.Layers.Count);
            Assert.All(facSync.Stt.Layers, l => Assert.Equal(1, l.State));
            Assert.Equal(91, facSync.Stt.Nodes.Count);
            Assert.All(facSync.Stt.Nodes, n => Assert.Equal(1, n.State));
            Assert.True(facSync.ProgressStatus.SewageTreatPlant.TryGetValue("liquidcleanfactory_005_1", out var plant));
            Assert.Equal(4, plant.Level);

            var facScope = sync.OfType<SC_FACTORY_SYNC_SCOPE>().Single();
            Assert.Equal("domain_1", facScope.CurrentChapterId);
            Assert.Equal(54, facScope.PanelStore.Goods.Count);

            var domain2 = sync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
            var scene228 = Assert.Single(domain2.Scenes, s => s.SceneId == 228);
            Assert.Equal(350, scene228.Bandwidth.Max);
            Assert.Equal(50, scene228.Bandwidth.TravelPoleMax);
            Assert.Equal(15, scene228.Bandwidth.BattleMax);

            var panel0 = Assert.Single(scene228.Panels, p => p.Index == 0);
            Assert.Equal(3, panel0.Level);
            var mainRect = Assert.Single(panel0.MainMesh);
            Assert.Equal(-1240, mainRect.X);
            Assert.Equal(252, mainRect.Y);
            Assert.Equal(-4, mainRect.Z);
            Assert.Equal(80, mainRect.L);
            Assert.Equal(80, mainRect.W);
            Assert.Equal(40, mainRect.H);

            var scene231 = Assert.Single(domain2.Scenes, s => s.SceneId == 231);
            Assert.Equal(250, scene231.Bandwidth.Max);

            var wulingHub = Assert.Single(domain2.Nodes, n => n.InstKey == "map02_lv002_sp_hub_1");
            Assert.Equal("sp_hub_1", wulingHub.TemplateId);
            Assert.Equal(3, wulingHub.NodeType);
            Assert.Equal(85, wulingHub.Transform.MapId);
            foreach (var key in new[] { 6, 7, 22, 23, 27, 30, 61, 62, 63, 64, 65, 66 })
                Assert.True(wulingHub.ComponentPos.ContainsKey(key), $"Expected hub ComponentPos key {key}.");

            Assert.True(domain2.Blackboard.Power.PowerGen >= 200);
            Assert.False(domain2.Blackboard.Power.IsStopByPower);

            // 6. Cross-Domain Teleport (map01_lv001 -> map02_lv002)
            var tpEntry = assets.TeleportValidations.Values.First(t =>
                string.Equals(t.SceneId, "map02_lv002", StringComparison.Ordinal));
            await client.SendAsync(new CS_SCENE_TELEPORT
            {
                SceneNumId = 228,
                TpPosId = tpEntry.Id
            });

            var tpMsgs = await CollectUntilAsync<SC_ENTER_SCENE_NOTIFY>(client);
            var modScope = tpMsgs.OfType<SC_FACTORY_MODIFY_SCOPE>().Single();
            Assert.Equal("domain_2", modScope.CurrentChapterId);
            var tpHs = tpMsgs.OfType<SC_FACTORY_HS>().Single();
            Assert.Equal("domain_2", tpHs.ChapterId);
            var tpEnter = tpMsgs.OfType<SC_ENTER_SCENE_NOTIFY>().Single();
            Assert.Equal(228, tpEnter.SceneNumId);

            await client.SendAsync(new CS_SCENE_LOAD_FINISH { SceneNumId = 228 });
            var selfScene = await client.ExpectAsync<SC_SELF_SCENE_INFO>();
            Assert.Contains("region_map02_lv002", selfScene.UnlockArea);

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task SchemaV2Save_MigratesNonDestructivelyToV3_PreservingCustomTeamsAndHighBitset()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("livefix_mig_v2");
        const string uid = "mig73v2";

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

            // Build a realistic Schema v2 save with custom role, 4 chars, custom Team 1, custom wallet & high bitset (>695)
            var v2Save = DefaultPlayerFactory.CreateDefault(uid, assets);
            v2Save.SchemaVersion = 2;
            v2Save.Preset = "";
            v2Save.Base.RoleName = "CustomDoctor";
            v2Save.Base.Level = 1;
            v2Save.Adventure.Level = 1;
            v2Save.Adventure.WorldLevel = 1;
            v2Save.Adventure.UnlockWorldLevel = 1;
            v2Save.Adventure.CurStamina = 200;
            v2Save.Adventure.MaxStamina = 200;
            v2Save.Adventure.AdventureBookStage = 1;

            var fourChars = v2Save.CharBag.Chars.Take(4).ToList();
            Assert.Equal(4, fourChars.Count);
            v2Save.CharBag.Chars = fourChars;

            var customTeamObjIds = new List<ulong>
            {
                fourChars[3].ObjId,
                fourChars[1].ObjId,
                fourChars[0].ObjId,
                fourChars[2].ObjId
            };
            v2Save.CharBag.Teams[0].Name = "MyMainTeam";
            v2Save.CharBag.Teams[0].CharObjIds = [.. customTeamObjIds];
            v2Save.CharBag.Teams[0].LeaderObjId = customTeamObjIds[0];

            v2Save.Wallet["item_diamond"] = 777_777L;
            v2Save.Bitset[79] = [1342, 2403];

            // Strip v3-populated progression so migration genuinely restores them
            v2Save.DomainDevLevels.Clear();
            v2Save.Factory.UnlockedTechNodes.Clear();
            v2Save.Factory.UnlockedTechLayers.Clear();
            foreach (var ch in v2Save.Factory.Chapters.Values)
            {
                ch.Nodes.Clear();
                ch.ScenePanelLevels.Clear();
            }
            v2Save.Mission.Missions.Clear();
            v2Save.Mission.ActiveQuests.Clear();
            v2Save.Mission.EarlyAcceptMissionChapters = 0;

            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            var savePath = Path.Combine(playersDir, $"{uid}.json");
            await File.WriteAllTextAsync(savePath, JsonSerializer.Serialize(v2Save, WriteJsonOpts));

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);
            var sync = await client.LoginAndCollectInitialSyncAsync(uid);

            var baseData = sync.OfType<SC_SYNC_BASE_DATA>().Single();
            Assert.Equal("CustomDoctor", baseData.RoleName);
            Assert.Equal(60u, baseData.Level);

            var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            Assert.Equal(4, charBag.CharInfo.Count);
            Assert.Equal("MyMainTeam", charBag.TeamInfo[0].TeamName);
            Assert.Equal(customTeamObjIds, charBag.TeamInfo[0].CharTeam.ToList());
            Assert.Equal(customTeamObjIds[0], charBag.TeamInfo[0].Leaderid);

            var wallet = sync.OfType<SC_SYNC_WALLET>().Single();
            Assert.Equal(777_777L, wallet.MoneyList.Single(m => m.Id == "item_diamond").Amount);

            var bitsetSync = sync.OfType<SC_SYNC_ALL_BITSET>().Single();
            var bitset79 = bitsetSync.Bitset.Single(b => b.Type == 79);
            Assert.True(IsBitSet(bitset79, 1342), "Expected high bit 1342 (> 695) to remain set after migration.");
            Assert.True(IsBitSet(bitset79, 2403), "Expected high bit 2403 (> 695) to remain set after migration.");

            var kiteSync = sync.OfType<SC_KITE_STATION_SYNC_ALL>().Single();
            Assert.True(kiteSync.KiteStations.ContainsKey("kitestation_002_1"));

            var doodadSync = sync.OfType<SC_SYNC_ALL_DOODAD_GROUP>().Single();
            Assert.Equal(358, doodadSync.DoodadGroupInfoList.Count);

            var domain2 = sync.OfType<SC_FACTORY_SYNC_CHAPTER>().Single(c => c.ChapterId == "domain_2");
            Assert.Contains(domain2.Nodes, n => n.InstKey == "map02_lv002_sp_hub_1");
            var scene228 = Assert.Single(domain2.Scenes, s => s.SceneId == 228);
            var panel0 = Assert.Single(scene228.Panels, p => p.Index == 0);
            Assert.Equal(3, panel0.Level);

            // Persisted file on disk must now be upgraded to schemaVersion 3
            using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(savePath)))
            {
                Assert.Equal(3, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task GmProgressionCommands_PresetSwitchAdvLvWorldLvAndMissionTrack_WorkLiveAndPersist()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("livefix_gm_prog");
        const string uid = "gmpres01";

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

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                await client.LoginAndCollectInitialSyncAsync(uid);

                // 1. preset story
                await client.SendAsync(new CS_GM_COMMAND { Command = "preset story" });
                var storyMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                Assert.Equal(1u, storyMsgs.OfType<SC_SYNC_BASE_DATA>().Single().Level);
                Assert.Equal(1, storyMsgs.OfType<SC_ADVENTURE_SYNC_ALL>().Single().WorldLevel);
                var storyMission = storyMsgs.OfType<SC_SYNC_ALL_MISSION>().Single();
                Assert.Equal("e1m1", storyMission.CurMainMissionId);
                Assert.True(storyMission.CurQuests.ContainsKey("e1m1_q#49"));
                Assert.Empty(storyMsgs.OfType<SC_KITE_STATION_SYNC_ALL>().Single().KiteStations);

                // 2. advlv 35
                await client.SendAsync(new CS_GM_COMMAND { Command = "advlv 35" });
                var advLvMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                Assert.Equal(35, advLvMsgs.OfType<SC_ADVENTURE_LEVEL_MODIFY>().Single().Level);
                Assert.Equal(35u, advLvMsgs.OfType<SC_SYNC_BASE_DATA>().Single().Level);

                // 3. worldlv 5 -> pushes SC_ADVENTURE_WORLD_LEVEL_MODIFY + SC_DOODAD_GROUP_MODIFY (358 entries)
                await client.SendAsync(new CS_GM_COMMAND { Command = "worldlv 5" });
                var worldLvMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                Assert.Equal(5, worldLvMsgs.OfType<SC_ADVENTURE_WORLD_LEVEL_MODIFY>().Single().WorldLevel);
                var doodadMod = worldLvMsgs.OfType<SC_DOODAD_GROUP_MODIFY>().Single();
                Assert.Equal(358, doodadMod.DoodadGroupInfoList.Count);

                // 4. mission track e1m1
                await client.SendAsync(new CS_GM_COMMAND { Command = "mission track e1m1" });
                var trackMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                Assert.Equal("e1m1", trackMsgs.OfType<SC_TRACK_MISSION_CHANGE>().Single().MissionId);

                // 5. preset endgame
                await client.SendAsync(new CS_GM_COMMAND { Command = "preset endgame" });
                var endgameMsgs = await CollectUntilAsync<SC_GM_COMMAND>(client);
                Assert.Equal(60u, endgameMsgs.OfType<SC_SYNC_BASE_DATA>().Single().Level);
                Assert.Equal(7, endgameMsgs.OfType<SC_ADVENTURE_SYNC_ALL>().Single().WorldLevel);
                Assert.True(endgameMsgs.OfType<SC_KITE_STATION_SYNC_ALL>().Single().KiteStations.ContainsKey("kitestation_002_1"));

                await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 707 });
                await client.ExpectAsync<SC_FLUSH_SYNC>();
            }

            // 6. Reconnect and confirm Endgame state persisted cleanly
            await using (var client2 = new HeadlessClient())
            {
                await client2.ConnectAsync("127.0.0.1", gamePort);
                var reconnectSync = await client2.LoginAndCollectInitialSyncAsync(uid);
                Assert.Equal(60u, reconnectSync.OfType<SC_SYNC_BASE_DATA>().Single().Level);
                Assert.Equal(7, reconnectSync.OfType<SC_ADVENTURE_SYNC_ALL>().Single().WorldLevel);
                Assert.True(reconnectSync.OfType<SC_KITE_STATION_SYNC_ALL>().Single().KiteStations.ContainsKey("kitestation_002_1"));
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task Batch1_ClientIdInfo_CanonicalEndminMigration_AndHasPowerVar80()
    {
        var (confPort, gamePort) = ReserveTwoDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("livefix_batch1");
        const string uid = "batch1mig";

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
            Assert.True(assets.CharStrToNum.TryGetValue(DefaultPlayerFactory.EndminVirtualCharId, out var endminVirtual));
            Assert.True(assets.CharStrToNum.TryGetValue(DefaultPlayerFactory.EndminMaleCharId, out var endminMale));
            Assert.True(assets.CharStrToNum.TryGetValue(DefaultPlayerFactory.EndminFemaleCharId, out var endminFemale));

            // 1. Fresh account: receives SC_SCENE_CLIENT_ID_INFO, only canonical chr_9000_endmin, and global var 80.
            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync("batch1new");

                var clientIdIdx = sync.FindIndex(m => m is SC_SCENE_CLIENT_ID_INFO);
                var enterIdx = sync.FindIndex(m => m is SC_ENTER_SCENE_NOTIFY);
                Assert.True(clientIdIdx >= 0, "Expected SC_SCENE_CLIENT_ID_INFO during scene enter.");
                Assert.True(clientIdIdx < enterIdx, "Expected SC_SCENE_CLIENT_ID_INFO before SC_ENTER_SCENE_NOTIFY.");
                var clientIdMsg = (SC_SCENE_CLIENT_ID_INFO)sync[clientIdIdx];
                Assert.Equal(1u, clientIdMsg.RoleIdx);
                Assert.Equal(1UL, clientIdMsg.LastMaxIdx);

                var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                Assert.Single(charBag.CharInfo, c => c.Templateid == DefaultPlayerFactory.EndminVirtualCharId);
                Assert.DoesNotContain(charBag.CharInfo, c => c.Templateid == DefaultPlayerFactory.EndminMaleCharId);
                Assert.DoesNotContain(charBag.CharInfo, c => c.Templateid == DefaultPlayerFactory.EndminFemaleCharId);

                var gameVars = sync.OfType<SC_SYNC_ALL_GAME_VAR>().Single();
                Assert.True(gameVars.ClientVars.TryGetValue(80, out var hasPower));
                Assert.Equal(1, hasPower);
            }

            // 2. Legacy save containing all three Endmin records (22, 29, 38) consolidates into canonical 38.
            var playersDir = Path.Combine(storeDir, "players");
            Directory.CreateDirectory(playersDir);
            var legacySave = DefaultPlayerFactory.CreateDefault(uid, assets);
            var canonical = legacySave.CharBag.Chars.Single(c => c.TemplateId == endminVirtual);
            canonical.Level = 60;
            canonical.PotentialLevel = 2;
            var dupMale = new CharRecord
            {
                ObjId = 9001,
                TemplateId = endminMale,
                Level = 80,
                PotentialLevel = 4,
                UnlockedTalentNodes = [$"{DefaultPlayerFactory.EndminMaleCharId}_1"]
            };
            var dupFemale = new CharRecord
            {
                ObjId = 9002,
                TemplateId = endminFemale,
                Level = 70,
                PotentialLevel = 3,
                UnlockedTalentNodes = [$"{DefaultPlayerFactory.EndminFemaleCharId}_3"]
            };
            legacySave.CharBag.Chars.Add(dupMale);
            legacySave.CharBag.Chars.Add(dupFemale);
            legacySave.CharBag.Teams[0].CharObjIds = [dupMale.ObjId, dupFemale.ObjId, canonical.ObjId];
            legacySave.CharBag.Teams[0].LeaderObjId = dupMale.ObjId;
            legacySave.Spaceship.Chars[DefaultPlayerFactory.EndminMaleCharId] = new SpaceshipCharRecord
            {
                CharId = DefaultPlayerFactory.EndminMaleCharId
            };
            legacySave.Spaceship.Rooms["control_center"] = new SpaceshipRoomRecord
            {
                RoomId = "control_center",
                StationedChars = [DefaultPlayerFactory.EndminMaleCharId, DefaultPlayerFactory.EndminFemaleCharId]
            };
            legacySave.GameVars.ClientVars.Remove(80);
            var savePath = Path.Combine(playersDir, $"{uid}.json");
            await File.WriteAllTextAsync(savePath, JsonSerializer.Serialize(legacySave, WriteJsonOpts));

            await using (var client = new HeadlessClient())
            {
                await client.ConnectAsync("127.0.0.1", gamePort);
                var sync = await client.LoginAndCollectInitialSyncAsync(uid);

                var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
                var endmin = Assert.Single(charBag.CharInfo, c => c.Templateid == DefaultPlayerFactory.EndminVirtualCharId);
                Assert.DoesNotContain(charBag.CharInfo, c => c.Templateid == DefaultPlayerFactory.EndminMaleCharId);
                Assert.DoesNotContain(charBag.CharInfo, c => c.Templateid == DefaultPlayerFactory.EndminFemaleCharId);
                Assert.Equal(80, endmin.Level);
                Assert.Equal(4u, endmin.PotentialLevel);

                var team0 = charBag.TeamInfo[0];
                Assert.Equal(endmin.Objid, team0.Leaderid);
                Assert.Equal(new[] { endmin.Objid }, team0.CharTeam.ToArray());

                var gameVars = sync.OfType<SC_SYNC_ALL_GAME_VAR>().Single();
                Assert.Equal(1, gameVars.ClientVars[80]);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task KiteStation_LegacyMillisecondUnlockTms_NormalizesToUnixSeconds()
    {
        const long legacyMs = 1_798_477_206_020L;
        const long expectedSec = 1_798_477_206L;

        var opts = new ServerOptions
        {
            AssetsDir = TestPaths.AssetsDir,
            EnableHotReload = false
        };
        using var assets = new AssetManager(opts, Microsoft.Extensions.Logging.Abstractions.NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);

        var player = DefaultPlayerFactory.CreateDefault("ks_legacy_uid", assets);
        player.WorldPois.KiteStations["kitestation_002_1"] = new KiteStationRecord
        {
            KiteStationId = "kitestation_002_1",
            CurLevel = 4,
            UnlockTms = legacyMs
        };

        var protoBeforeEnsure = Endfield.Server.Game.Systems.WorldPoiAndExplorationHandlers.BuildKiteStationSyncMessage(player, assets);
        var beforeVal = protoBeforeEnsure.KiteStations["kitestation_002_1"].UnlockTms;
        Assert.Equal(expectedSec, beforeVal);
        _ = DateTimeOffset.FromUnixTimeSeconds(beforeVal);

        DefaultPlayerFactory.EnsureNewSystemDefaults(player, assets);
        Assert.Equal(expectedSec, player.WorldPois.KiteStations["kitestation_002_1"].UnlockTms);

        var protoAfterEnsure = Endfield.Server.Game.Systems.WorldPoiAndExplorationHandlers.BuildKiteStationSyncMessage(player, assets);
        var afterVal = protoAfterEnsure.KiteStations["kitestation_002_1"].UnlockTms;
        Assert.Equal(expectedSec, afterVal);
        _ = DateTimeOffset.FromUnixTimeSeconds(afterVal);
    }

    private static bool IsBitSet(BITSET_DATA bitset, int bit)
    {
        var wordIdx = bit >> 6;
        if (wordIdx < 0 || wordIdx >= bitset.Value.Count)
            return false;
        var mask = 1UL << (bit & 63);
        return (bitset.Value[wordIdx] & mask) != 0UL;
    }

    private static async Task<List<IMessage>> CollectUntilAsync<T>(HeadlessClient client, TimeSpan? timeout = null)
        where T : class, IMessage<T>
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
                throw new InvalidOperationException($"Disconnected while waiting for {typeof(T).Name}.");

            collected.Add(item.Value.Message);
            if (item.Value.Message is T)
                return collected;
        }

        throw new TimeoutException($"Timed out waiting for {typeof(T).Name}.");
    }

    private static (int Port1, int Port2) ReserveTwoDistinctPorts()
    {
        var p1 = TestPaths.ReserveFreePort();
        var p2 = TestPaths.ReserveFreePort();
        while (p2 == p1)
            p2 = TestPaths.ReserveFreePort();
        return (p1, p2);
    }

    private static void DeleteTempDir(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
