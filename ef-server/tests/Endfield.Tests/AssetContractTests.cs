using System.Net;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.ConfSv;
using Endfield.Server.Game;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Endfield.Tests;

/// <summary>
/// Automated version-upgrade gatekeeper suite verifying dynamic ClientVersion.json overrides,
/// cross-table referential integrity across core &amp; extracted assets, and Endgame/Story
/// DefaultPlayerFactory preset consistency.
/// </summary>
public sealed class AssetContractTests
{
    private static readonly JsonSerializerOptions WriteJsonOpts = new()
    {
        WriteIndented = true
    };

    [Fact]
    public async Task DynamicClientVersionConfig_OverridesConfSvLoginAdminStatusAndCanaryKey()
    {
        const string customVersion = "1.9.9";
        const string customInitialRes = "99999999-1";
        const string customMainRes = "99999999-2";
        const string expectedEffectiveRes = "initial_99999999-1_main_99999999-2";
        const string customCanaryHex = "00112233445566778899AABBCCDDEEFF";

        var (confPort, gamePort, adminPort) = ReserveDistinctPorts();
        var tempAssetsDir = TestPaths.CreateTempDir("asset_contract_ver_assets");
        var storeDir = TestPaths.CreateTempDir("asset_contract_ver_store");

        try
        {
            // Lightweight copy: tables/ + configs/ only (skip large extracted/; AssetManager degrades gracefully).
            TestPaths.CopyDirectory(
                Path.Combine(TestPaths.AssetsDir, "tables"),
                Path.Combine(tempAssetsDir, "tables"));
            TestPaths.CopyDirectory(
                Path.Combine(TestPaths.AssetsDir, "configs"),
                Path.Combine(tempAssetsDir, "configs"));

            var customVersionPayload = new
            {
                clientVersion = customVersion,
                gameVersion = "1.9",
                region = "CN",
                appId = "3",
                initialResVersion = customInitialRes,
                mainResVersion = customMainRes,
                resVersion = "",
                canaryKeys = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["3"] = customCanaryHex
                }
            };

            await File.WriteAllTextAsync(
                Path.Combine(tempAssetsDir, "configs", "ClientVersion.json"),
                JsonSerializer.Serialize(customVersionPayload, WriteJsonOpts));

            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AdminAddr = $"127.0.0.1:{adminPort}",
                AssetsDir = tempAssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = true,
                ClientVersionExplicitlySet = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var cfg = assets.ClientVersion;

            // Unit-level EffectiveResVersion derivation & CLI --client-version precedence
            Assert.Equal(expectedEffectiveRes, cfg.EffectiveResVersion);
            Assert.Equal("2.0.0", ServerOptions.ParseArgs(["--client-version", "2.0.0"]).ResolveClientVersion(cfg));
            Assert.Equal(customVersion, new ServerOptions().ResolveClientVersion(cfg));

            using var confHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{confPort}") };
            using var adminHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{adminPort}") };

            // 1. ConfSv GET /api/game/get_latest
            var latestResp = await confHttp.GetAsync("/api/game/get_latest");
            Assert.Equal(HttpStatusCode.OK, latestResp.StatusCode);
            using (var doc = JsonDocument.Parse(await latestResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(customVersion, doc.RootElement.GetProperty("version").GetString());
                Assert.Equal(customVersion, doc.RootElement.GetProperty("request_version").GetString());
            }

            // 2. ConfSv GET /api/game/get_latest_resources
            var resResp = await confHttp.GetAsync("/api/game/get_latest_resources");
            Assert.Equal(HttpStatusCode.OK, resResp.StatusCode);
            using (var doc = JsonDocument.Parse(await resResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(expectedEffectiveRes, doc.RootElement.GetProperty("res_version").GetString());
                var resources = doc.RootElement.GetProperty("resources").EnumerateArray().ToList();
                var mainRes = Assert.Single(resources, r => r.GetProperty("name").GetString() == "main");
                Assert.Equal(customMainRes, mainRes.GetProperty("version").GetString());
                var initialRes = Assert.Single(resources, r => r.GetProperty("name").GetString() == "initial");
                Assert.Equal(customInitialRes, initialRes.GetProperty("version").GetString());
            }

            // 3. ConfSv GET /api/remote_config/v2/canary?appId=3&configName=game_config (custom AES-128 key)
            var canaryResp = await confHttp.GetAsync("/api/remote_config/v2/canary?appId=3&configName=game_config");
            Assert.Equal(HttpStatusCode.OK, canaryResp.StatusCode);
            var ciphertext = await canaryResp.Content.ReadAsStringAsync();
            var decryptedCanary = CanaryCrypto.DecryptFromBase64(ciphertext, Convert.FromHexString(customCanaryHex));
            Assert.Contains("\"mockLogin\"", decryptedCanary, StringComparison.Ordinal);
            using (var doc = JsonDocument.Parse(decryptedCanary))
            {
                Assert.True(doc.RootElement.GetProperty("mockLogin").GetBoolean());
            }

            // 4. Admin GET /api/admin/status reflects overridden version and derived resVersion
            var statusResp = await adminHttp.GetAsync("/api/admin/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            using (var doc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(customVersion, doc.RootElement.GetProperty("version").GetString());
                Assert.Equal(expectedEffectiveRes, doc.RootElement.GetProperty("resVersion").GetString());
            }

            // 5. TCP CS_LOGIN with stale 1.7.2 version -> ErrCommonClientVersionNotEqual
            await using (var staleClient = new HeadlessClient())
            {
                await staleClient.ConnectAsync("127.0.0.1", gamePort);
                await staleClient.SendAsync(new CS_LOGIN
                {
                    Uid = "verold01",
                    ClientVersion = "1.7.2"
                });
                var err = await staleClient.ExpectAsync<SC_NTF_ERROR_CODE>();
                Assert.Equal((int)CODE.ErrCommonClientVersionNotEqual, err.ErrorCode);
            }

            // 6. TCP CS_LOGIN with custom 1.9.9 version -> succeeds with matching UID
            await using (var okClient = new HeadlessClient())
            {
                await okClient.ConnectAsync("127.0.0.1", gamePort);
                var sync = await okClient.LoginAndCollectInitialSyncAsync("verok01", clientVersion: customVersion);
                var login = sync.OfType<SC_LOGIN>().Single();
                Assert.Equal("verok01", login.Uid);
            }

            await app.StopAsync();
        }
        finally
        {
            DeleteTempDir(tempAssetsDir);
            DeleteTempDir(storeDir);
        }
    }

    [Fact]
    public async Task AllLoadedCoreAndExtractedTables_SatisfyReferentialIntegrityContract()
    {
        using var assets = new AssetManager(
            new ServerOptions { AssetsDir = TestPaths.AssetsDir },
            NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);

        // ClientVersion contract
        Assert.False(string.IsNullOrWhiteSpace(assets.ClientVersion.ClientVersion));
        Assert.StartsWith("initial_", assets.ClientVersion.EffectiveResVersion, StringComparison.Ordinal);

        // Characters, skills, and weapons minimums & cross-table referential integrity
        Assert.True(assets.Characters.Count >= 35, $"Expected >= 35 Characters, got {assets.Characters.Count}.");
        Assert.True(assets.CharSkillMap.Count >= 35, $"Expected >= 35 CharSkillMap entries, got {assets.CharSkillMap.Count}.");
        Assert.True(assets.Weapons.Count >= 80, $"Expected >= 80 Weapons, got {assets.Weapons.Count}.");

        foreach (var charId in assets.CharSkillMap.Keys)
        {
            Assert.True(assets.Characters.ContainsKey(charId), $"CharSkillMap char '{charId}' missing from Characters.");
            Assert.True(assets.CharStrToNum.ContainsKey(charId), $"CharSkillMap char '{charId}' missing from CharStrToNum.");
            Assert.True(assets.CharGrowths.ContainsKey(charId), $"CharSkillMap char '{charId}' missing from CharGrowths.");
            Assert.True(
                assets.ResolveDefaultWeaponTemplateId(charId) > 0,
                $"ResolveDefaultWeaponTemplateId('{charId}') returned 0.");
        }

        foreach (var weapon in assets.Weapons.Values)
        {
            Assert.False(string.IsNullOrEmpty(weapon.WeaponId));
            Assert.True(weapon.Rarity >= 1u, $"Weapon '{weapon.WeaponId}' has invalid rarity {weapon.Rarity}.");
        }

        // Gacha pools contract
        Assert.True(assets.GachaConfig.Pools.Count >= 40, $"Expected >= 40 GachaConfig.Pools, got {assets.GachaConfig.Pools.Count}.");
        foreach (var pool in assets.GachaConfig.Pools)
        {
            Assert.False(string.IsNullOrEmpty(pool.Id));
            Assert.False(string.IsNullOrEmpty(pool.CostItemId), $"Gacha pool '{pool.Id}' has empty CostItemId.");
            Assert.NotEmpty(pool.Star6Candidates);
            Assert.NotEmpty(pool.Star5Candidates);
        }

        // Levels, teleports, world entities, and map marks
        Assert.True(assets.LevelsByStrId.Count >= 200, $"Expected >= 200 LevelsByStrId, got {assets.LevelsByStrId.Count}.");
        Assert.Equal(assets.LevelsByStrId.Count, assets.LevelsByNumId.Count);
        Assert.True(
            assets.LevelsByStrId.ContainsKey(DefaultPlayerFactory.DefaultLevel),
            $"DefaultLevel '{DefaultPlayerFactory.DefaultLevel}' missing from LevelsByStrId.");
        Assert.True(assets.TeleportValidations.Count >= 1000, $"Expected >= 1000 TeleportValidations, got {assets.TeleportValidations.Count}.");
        Assert.True(assets.WorldEntities.Count >= 20000, $"Expected >= 20000 WorldEntities, got {assets.WorldEntities.Count}.");
        Assert.True(assets.AllMapMarks.Count >= 2000, $"Expected >= 2000 AllMapMarks, got {assets.AllMapMarks.Count}.");

        // Domains contract
        Assert.True(assets.Domains.Count >= 2, $"Expected >= 2 Domains, got {assets.Domains.Count}.");
        foreach (var domain in assets.Domains.Values)
        {
            Assert.NotEmpty(domain.LevelGroup);
            Assert.True(
                assets.GetMaxDomainDevLevel(domain.DomainId) >= 1u,
                $"Domain '{domain.DomainId}' max dev level < 1.");
            Assert.True(
                assets.ResolveMapIdForChapter(domain.DomainId) > 0,
                $"Domain '{domain.DomainId}' resolved non-positive mapId.");
            Assert.True(
                assets.ResolveLevelBandwidth(domain.DomainId, domain.LevelGroup[0], 1u).Bandwidth > 0,
                $"Domain '{domain.DomainId}' level '{domain.LevelGroup[0]}' lv1 bandwidth <= 0.");
        }

        // Extracted tables minimums
        var ext = assets.Extracted;
        Assert.True(ext.IsLoaded);
        Assert.True(ext.Items.Count >= 3000, $"Expected >= 3000 Items, got {ext.Items.Count}.");
        Assert.True(ext.Shops.Count >= 30, $"Expected >= 30 Shops, got {ext.Shops.Count}.");
        Assert.True(ext.ShopGoods.Count >= 1000, $"Expected >= 1000 ShopGoods, got {ext.ShopGoods.Count}.");
        Assert.True(ext.Missions.Count >= 500, $"Expected >= 500 Missions, got {ext.Missions.Count}.");
        Assert.True(ext.Quests.Count >= 5000, $"Expected >= 5000 Quests, got {ext.Quests.Count}.");
        Assert.True(ext.Dungeons.Count >= 400, $"Expected >= 400 Dungeons, got {ext.Dungeons.Count}.");
        Assert.True(ext.Rewards.Count >= 8000, $"Expected >= 8000 Rewards, got {ext.Rewards.Count}.");
        Assert.True(ext.FactoryBuildings.Count >= 100, $"Expected >= 100 FactoryBuildings, got {ext.FactoryBuildings.Count}.");
        Assert.True(ext.FacSttNodes.Count >= 80, $"Expected >= 80 FacSttNodes, got {ext.FacSttNodes.Count}.");
        Assert.True(ext.FacSttLayers.Count >= 6, $"Expected >= 6 FacSttLayers, got {ext.FacSttLayers.Count}.");
        Assert.True(ext.AllMistRegionIds.Count >= 180, $"Expected >= 180 AllMistRegionIds, got {ext.AllMistRegionIds.Count}.");

        var totalDoodadGroups = ext.DoodadGroups.Values.Sum(l => l.Count);
        Assert.True(totalDoodadGroups >= 300, $"Expected >= 300 total DoodadGroups, got {totalDoodadGroups}.");
        Assert.True(ext.KiteStationLevels.Count >= 2, $"Expected >= 2 KiteStationLevels, got {ext.KiteStationLevels.Count}.");
        Assert.True(ext.Settlements.Count >= 6, $"Expected >= 6 Settlements, got {ext.Settlements.Count}.");
        Assert.True(ext.DomainDepots.Count >= 5, $"Expected >= 5 DomainDepots, got {ext.DomainDepots.Count}.");
        Assert.True(ext.RecycleBins.Count >= 16, $"Expected >= 16 RecycleBins, got {ext.RecycleBins.Count}.");

        // FactoryChapterPanels cross-table contract
        Assert.NotEmpty(ext.FactoryChapterPanels);
        foreach (var chapter in ext.FactoryChapterPanels.Values)
        {
            Assert.NotNull(chapter.Levels);
            Assert.NotEmpty(chapter.Levels);

            foreach (var lvl in chapter.Levels)
            {
                Assert.True(
                    assets.LevelsByNumId.ContainsKey(lvl.SceneId),
                    $"FactoryChapterPanels chapter '{chapter.ChapterId}' level '{lvl.LevelId}' sceneId {lvl.SceneId} missing from LevelsByNumId.");

                if (lvl.Panels is not null)
                {
                    foreach (var panel in lvl.Panels)
                    {
                        Assert.True(
                            panel.L > 0 && panel.W > 0 && panel.H > 0,
                            $"Invalid panel dimensions in '{lvl.LevelId}': L={panel.L}, W={panel.W}, H={panel.H}.");
                    }
                }

                if (lvl.SoilPanels is not null)
                {
                    foreach (var soilPanel in lvl.SoilPanels)
                    {
                        Assert.True(
                            soilPanel.L > 0 && soilPanel.W > 0 && soilPanel.H > 0,
                            $"Invalid soilPanel dimensions in '{lvl.LevelId}': L={soilPanel.L}, W={soilPanel.W}, H={soilPanel.H}.");
                    }
                }

                if (lvl.DefaultHub is { } hub)
                {
                    Assert.True(
                        ext.FactoryBuildings.ContainsKey(hub.TemplateId),
                        $"DefaultHub '{hub.TemplateId}' in '{lvl.LevelId}' missing from Extracted.FactoryBuildings.");
                    Assert.True(
                        ext.FactoryHubs.ContainsKey(hub.TemplateId),
                        $"DefaultHub '{hub.TemplateId}' in '{lvl.LevelId}' missing from Extracted.FactoryHubs.");

                    var nodeType = assets.ResolveFcNodeType(hub.TemplateId);
                    Assert.True(
                        nodeType is 3 or 22 or 55,
                        $"DefaultHub '{hub.TemplateId}' in '{lvl.LevelId}' resolved unexpected NodeType {nodeType}.");
                }
            }
        }

        // FactoryBusStructures & ActionUnlockBusLine (5114) cross-table contract
        Assert.True(
            ext.FactoryBusStructures.Count >= 15,
            $"Expected >= 15 FactoryBusStructures, got {ext.FactoryBusStructures.Count}.");
        var busUnlockActionCount = 0;
        foreach (var good in ext.FactoryPanelStores.Values)
        {
            if (good.Actions is null || good.ActionParamsList is null)
                continue;

            var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
            for (var i = 0; i < actionCount; i++)
            {
                if (good.Actions[i] != 5114)
                    continue;

                var actionParams = good.ActionParamsList[i]?.ActionParams;
                Assert.NotNull(actionParams);
                Assert.True(actionParams!.Count >= 2, $"5114 good '{good.Id}' has < 2 actionParams.");

                var levelId = actionParams[0];
                var busLineId = actionParams[1];
                busUnlockActionCount++;

                Assert.True(
                    assets.TryGetBusStructure(busLineId, out var bus) && bus is not null,
                    $"5114 good '{good.Id}' busLineId '{busLineId}' missing from FactoryBusStructures.");
                Assert.Equal(busLineId, bus!.InstKey);
                Assert.Equal(2, bus.NodeType);
                Assert.True(
                    AssetManager.IsPresetBusTemplate(bus.TemplateId),
                    $"Preset bus '{busLineId}' has unexpected templateId '{bus.TemplateId}'.");

                var expectedChapterId = assets.ResolveDomainForLevel(levelId);
                var expectedChapterMapId = assets.ResolveMapIdForChapter(expectedChapterId);
                Assert.True(expectedChapterMapId is 2 or 85, $"Unexpected chapter MapId {expectedChapterMapId} for '{levelId}'.");
                Assert.Equal(expectedChapterId, bus.ChapterId);
                Assert.Equal(expectedChapterMapId, bus.MapId);
                Assert.Equal(expectedChapterMapId, assets.ResolveChapterMapIdForBusStructure(bus, levelId));

                Assert.Equal(bus.Size.X, bus.MaxPoint.X - bus.MinPoint.X + 1);
                Assert.Equal(bus.Size.Y, bus.MaxPoint.Y - bus.MinPoint.Y + 1);
                Assert.Equal(bus.Size.Z, bus.MaxPoint.Z - bus.MinPoint.Z + 1);
            }
        }
        Assert.Equal(15, busUnlockActionCount);

        // InteractiveFacWrapperTable (62-class factory wrapper buildings) & bit-62 entity ID allocator contract
        Assert.Equal(62, ext.InteractiveFacWrappers.Count);
        foreach (var (buildingId, wrapper) in ext.InteractiveFacWrappers)
        {
            Assert.True(
                ext.FactoryBuildings.ContainsKey(buildingId),
                $"InteractiveFacWrapper building '{buildingId}' missing from Extracted.FactoryBuildings.");
            Assert.False(string.IsNullOrWhiteSpace(wrapper.InteractiveTemplateId));
            Assert.StartsWith("int_fac_", wrapper.InteractiveTemplateId, StringComparison.Ordinal);
            Assert.True(
                wrapper.FactoryInstIdPropertyKey > 0,
                $"InteractiveFacWrapper '{buildingId}' has invalid FactoryInstIdPropertyKey {wrapper.FactoryInstIdPropertyKey}.");
            Assert.True(assets.TryResolveFactoryInteractiveTemplate(buildingId, out var resolvedWrapper));
            Assert.Equal(wrapper, resolvedWrapper);
        }

        var probeFac = new PlayerFactoryData();
        var seenAllocIds = new HashSet<ulong>();
        for (var i = 0; i < 64; i++)
        {
            var id = DefaultPlayerFactory.AllocateFactoryInteractiveObjectId(probeFac);
            Assert.True(seenAllocIds.Add(id), $"Duplicate bit-62 InteractiveObjectId allocated: 0x{id:X16}.");
            Assert.True((id & AssetManager.DynamicServerEntityBitMask) != 0UL);
            Assert.True((id & AssetManager.Bit62EntityMask) != 0UL);
            Assert.Equal(0UL, id & AssetManager.ClientSpawnedEntityBitMask);
            Assert.True(id > AssetManager.MaxStaticLevelLogicId);
            Assert.True(AssetManager.IsValidBit62InteractiveObjectId(id));
            Assert.NotEqual(
                ActiveDungeonRegistry.DungeonEnemyEntityIdBase & AssetManager.FactoryInteractiveEntitySubspaceMask,
                id & AssetManager.FactoryInteractiveEntitySubspaceMask);
        }

        // Endgame & Story anchor missions and quests
        foreach (var missionId in new[] { "e12m6d7", "sm2l2m3", "gm02m11", "e1m1" })
        {
            Assert.True(
                ext.Missions.ContainsKey(missionId),
                $"Required preset mission '{missionId}' missing from Extracted.Missions.");
        }

        foreach (var questId in new[] { "e12m6d7_q#3", "sm2l2m3_q#1", "gm02m11_q#1", "e1m1_q#49" })
        {
            Assert.True(
                ext.Quests.ContainsKey(questId),
                $"Required preset quest '{questId}' missing from Extracted.Quests.");
        }

        // Common character skills exist in StrIdNumCategories["skill_id"]
        Assert.NotEmpty(assets.CommonCharacterSkills);
        Assert.True(
            assets.StrIdNumCategories.TryGetValue("skill_id", out var skillIdMap),
            "Missing 'skill_id' category in StrIdNumCategories.");
        Assert.NotNull(skillIdMap);

        foreach (var commonSkill in assets.CommonCharacterSkills)
        {
            Assert.True(
                skillIdMap.ContainsKey(commonSkill.SkillId),
                $"CommonCharacterSkill '{commonSkill.SkillId}' missing from StrIdNumCategories[\"skill_id\"].");
        }
    }

    [Fact]
    public async Task DefaultPlayerFactory_EndgameAndStoryPresets_AreSelfConsistentOnExtractedTables()
    {
        using var assets = new AssetManager(
            new ServerOptions { AssetsDir = TestPaths.AssetsDir },
            NullLogger<AssetManager>.Instance);
        await assets.LoadAllAsync(enableHotReload: false);

        var p = DefaultPlayerFactory.CreateDefault("contract01", assets);

        // Endgame preset invariants
        Assert.Equal("endgame", p.Preset);
        Assert.Equal(assets.GetMaxAdventureLevel(), p.Adventure.Level);
        Assert.Equal(assets.GetMaxWorldLevel(), p.Adventure.WorldLevel);
        Assert.True(
            p.Mission.ActiveQuests.Count >= 3,
            $"Expected >= 3 endgame ActiveQuests, got {p.Mission.ActiveQuests.Count}.");
        Assert.Equal(assets.ResolveDomainForLevel(p.Scene.LevelId), p.Factory.CurrentChapterId);

        Assert.NotEmpty(p.Factory.Chapters);
        foreach (var (chapterId, chapter) in p.Factory.Chapters)
        {
            var hubCount = chapter.Nodes.Count(n => n.NodeType is 3 or 22 or 55 && n.MapId > 0);
            Assert.True(
                hubCount >= 1,
                $"Chapter '{chapterId}' expected >= 1 hub node with NodeType in {{3, 22, 55}} and MapId > 0, got {hubCount}.");
        }

        // Snapshot roster & teams before switching to Story preset with preserveCustomData: true
        var expectedCurrTeamIndex = p.CharBag.CurrTeamIndex;
        var expectedChars = p.CharBag.Chars
            .Select(c => (c.ObjId, c.TemplateId, c.Level, c.PotentialLevel, c.WeaponInstId))
            .ToList();
        var expectedTeams = p.CharBag.Teams
            .Select(t => (t.Name, t.LeaderObjId, CharObjIds: t.CharObjIds.ToList()))
            .ToList();
        Assert.NotEmpty(expectedChars);
        Assert.NotEmpty(expectedTeams);

        // Apply Story preset preserving custom data
        DefaultPlayerFactory.ApplyStoryPreset(p, assets, preserveCustomData: true);

        Assert.Equal("story", p.Preset);
        Assert.Equal(1, p.Adventure.Level);
        Assert.Equal(1, p.Adventure.WorldLevel);
        Assert.Equal("e1m1", p.Mission.CurMainMissionId);
        Assert.True(
            p.Mission.ActiveQuests.ContainsKey("e1m1_q#49"),
            "Expected Story preset ActiveQuests to contain 'e1m1_q#49'.");

        // Confirm CharBag.Chars and Teams were preserved intact
        Assert.Equal(expectedCurrTeamIndex, p.CharBag.CurrTeamIndex);
        Assert.Equal(
            expectedChars,
            p.CharBag.Chars.Select(c => (c.ObjId, c.TemplateId, c.Level, c.PotentialLevel, c.WeaponInstId)).ToList());
        Assert.Equal(expectedTeams.Count, p.CharBag.Teams.Count);
        for (var i = 0; i < expectedTeams.Count; i++)
        {
            Assert.Equal(expectedTeams[i].Name, p.CharBag.Teams[i].Name);
            Assert.Equal(expectedTeams[i].LeaderObjId, p.CharBag.Teams[i].LeaderObjId);
            Assert.Equal(expectedTeams[i].CharObjIds, p.CharBag.Teams[i].CharObjIds);
        }
    }

    private static (int ConfPort, int GamePort, int AdminPort) ReserveDistinctPorts()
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

    private static void DeleteTempDir(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
