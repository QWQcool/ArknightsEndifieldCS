using Endfield.Server.Assets;

namespace Endfield.Server.Storage;

public static class DefaultPlayerFactory
{
    public const string DefaultLevel = "map01_lv001";
    public const string EndminVirtualCharId = "chr_9000_endmin";
    public const string EndminMaleCharId = "chr_0002_endminm";
    public const string EndminFemaleCharId = "chr_0003_endminf";
    public static readonly float[] DefaultPosition = [-384.91837f, 107.49891f, -399.27106f];

    public static bool IsNonCanonicalEndmin(string charId) =>
        string.Equals(charId, EndminMaleCharId, StringComparison.Ordinal) ||
        string.Equals(charId, EndminFemaleCharId, StringComparison.Ordinal);

    public static string NormalizeEndminTemplateId(string charId) =>
        IsNonCanonicalEndmin(charId) ? EndminVirtualCharId : charId;
    public static readonly string[] DefaultStarterTeam =
    [
        "chr_0026_lastrite",
        "chr_0040_sweetpie",
        "chr_0036_jsspsi",
        "chr_0034_typhoea"
    ];

    public static readonly (string Id, long Amount)[] DefaultCoreCurrencies =
    [
        ("item_diamond", 999_999),
        ("item_gold", 999_999),
        ("item_originium_recharge", 99_999),
        ("item_gachabyproducts_weapongold", 999_999),
        ("item_gachabyproducts_weaponticket", 99_999),
        ("item_gachabyproducts_charticket", 99_999),
        ("item_gachabyproducts_potentialticket", 99_999),
        ("item_domain_tundra_coupon", DefaultEndgameRegionalCouponAmount),
        ("item_domain_jinlong_coupon", DefaultEndgameRegionalCouponAmount)
    ];

    public const long DefaultEndgameRegionalCouponAmount = 50_000_000L;
    private const long MinEndgameRegionalCouponFloor = 20_000_000L;
    private const int ActionUnlockPanelLevel = 3000;

    /// <summary>
    /// Exploration bottles (EmptyBottleTable + clear water bottle for WaterGun) and industrial explosives
    /// (GeneralAbilityTable Bomb useItem) seeded into FactoryDepot for endgame saves (storageSpace == 3).
    /// </summary>
    public static readonly (string Id, int Count)[] DefaultEndgameFactoryTools =
    [
        ("item_glass_bottle", 50),
        ("item_glass_enr_bottle", 50),
        ("item_iron_bottle", 50),
        ("item_iron_enr_bottle", 50),
        ("item_copper_bottle", 50),
        ("item_copper_enr_bottle", 50),
        ("item_fbottle_iron_water", 20),
        ("item_proc_bomb_1", 50)
    ];

    public const int BitsetMaxValue = 695;
    public const int BitsetTypeCount = 134;

    private const int BitsetAreaFirstView = 6;
    private const int BitsetLevelHaveBeen = 12;
    private const int BitsetLevelMapFirstView = 13;
    private const int BitsetEquipTechFormula = 21;
    private const int BitsetUnlockServerDungeonSeries = 24;
    private const int BitsetChapterFirstView = 25;
    private const int BitsetDungeonEntranceTouched = 27;
    private const int BitsetEquipTechTier = 28;
    private const int DungeonRewardTypeFirstPass = 3;
    private const int BitsetInteractiveActive = 39;
    private const int BitsetReadLevel = 50;
    private const int BitsetUnlockSpaceshipRoomType = 54;
    private const int BitsetUserAvatar = 55;
    private const int BitsetUserAvatarFrame = 56;
    private const int BitsetBusinessCardTopic = 57;
    private const int BitsetMistMapUnlocked = 62;
    private const int BitsetMistMapMvWatched = 67;
    private const int BitsetUnlockDomainDepot = 73;
    private const int BitsetReadMaxWorldLevel = 90;
    private const int BitsetUnlockInnManagementExpansion = 109;

    private static readonly int[] EndgameClientVarKeys =
    [
        43, 78, 82, 125, 126,
        7, 8, 9, 10, 26, 71, 79, 80, 83, 98, 99
    ];

    public static readonly int[] DefaultUnlockedSystems =
    [
        0, 1, 2, 3, 4, 5,
        51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 69, 70, 71, 72, 73, 75, 76,
        101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120,
        121, 122, 123, 124, 125, 126, 127, 128, 130, 131,
        201, 202, 203, 204, 205, 206,
        251, 252, 253, 254, 255,
        301, 302, 303, 304, 305, 306, 307, 308, 309,
        401, 402, 403, 404, 405, 406, 407,
        501, 502, 503, 504, 511, 512, 513,
        601, 602, 603, 604, 605, 606,
        651, 652, 661, 670, 680, 701,
        801, 802, 803, 804,
        1100, 1113, 1201, 1202, 1301
    ];

    public static PlayerSaveData CreateDefault(string uid, AssetManager assets)
    {
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var player = new PlayerSaveData
        {
            SchemaVersion = PlayerSaveData.CurrentSchemaVersion,
            Preset = "endgame",
            Uid = uid,
            Base = new PlayerBaseData
            {
                CreateTs = nowSec,
                RoleName = "Endministrator",
                RoleId = 1,
                ShortId = "1",
                Level = 1,
                Exp = 0,
                CreateTsDisplay = nowSec,
                Gender = 1
            },
            Adventure = new PlayerAdventureData
            {
                Level = 1,
                Exp = 0,
                WorldLevel = 1,
                UnlockWorldLevel = 1,
                CurStamina = 200,
                MaxStamina = 200
            },
            GameVars = new PlayerGameVarsData
            {
                ServerVars = new Dictionary<int, long>
                {
                    [100003] = 1,
                    [100006] = 240,
                    [100007] = 1
                },
                ClientVars = new Dictionary<int, long>
                {
                    [43] = 1,
                    [78] = 1,
                    [82] = 1,
                    [125] = 1,
                    [126] = 1
                }
            },
            UnlockedSystems = [.. DefaultUnlockedSystems],
            Bitset = BuildDefaultBitset(assets),
            ItemBag = new PlayerItemBagData(),
            CharBag = new PlayerCharBagData(),
            Scene = BuildDefaultScene(assets),
            Gacha = new PlayerGachaData(),
            Shop = new PlayerShopData(),
            Mission = BuildDefaultMissionData(assets),
            Dungeon = new PlayerDungeonData(),
            Factory = BuildDefaultFactoryData(assets)
        };

        EnsureWalletAndDepotsInitialized(player, assets);
        PopulateDefaultCharsAndTeams(player, assets);
        ApplyEndgamePreset(player, assets, preserveCustomData: true);
        EnsureNewSystemDefaults(player, assets);
        return player;
    }

    public static QuestRecord? BuildActiveQuestRecord(string missionId, string questId, AssetManager assets)
    {
        if (!assets.Extracted.Quests.TryGetValue(questId, out var qCfg))
            return null;

        var quest = new QuestRecord
        {
            QuestId = questId,
            MissionId = missionId,
            State = 2,
            IsPaused = false,
            Objectives = []
        };

        if (qCfg.Objectives is not null)
        {
            foreach (var obj in qCfg.Objectives)
            {
                var condId = !string.IsNullOrWhiteSpace(obj.UniqueId) ? obj.UniqueId : questId;
                quest.Objectives.Add(new QuestObjectiveRecord
                {
                    ConditionId = condId,
                    IsComplete = false,
                    TargetValue = Math.Max(1, obj.ProgressToCompare),
                    Values = new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        [condId] = 0
                    },
                    DescriptionIndex = 0
                });
            }
        }

        return quest;
    }

    public static void EnsureDefaultFactoryHubs(PlayerSaveData player, AssetManager assets, int defaultPanelLevel = 1)
    {
        foreach (var domainId in assets.Domains.Keys)
        {
            player.Factory.GetOrAddChapter(domainId);
        }

        foreach (var (chapterId, chapterPanels) in assets.Extracted.FactoryChapterPanels)
        {
            var ch = player.Factory.GetOrAddChapter(chapterId);
            if (chapterPanels.Levels is null)
                continue;

            foreach (var lvl in chapterPanels.Levels)
            {
                if (lvl.Panels is { Count: > 0 })
                {
                    if (!ch.ScenePanelLevels.TryGetValue(lvl.SceneId, out var curLv) || curLv < defaultPanelLevel)
                        ch.ScenePanelLevels[lvl.SceneId] = defaultPanelLevel;
                }

                if (lvl.DefaultHub is { } hub && !string.IsNullOrWhiteSpace(hub.TemplateId))
                {
                    var existing = ch.Nodes.FirstOrDefault(n =>
                        (!string.IsNullOrEmpty(hub.InstKey) && string.Equals(n.InstKey, hub.InstKey, StringComparison.Ordinal)) ||
                        (string.Equals(n.TemplateId, hub.TemplateId, StringComparison.Ordinal) &&
                         n.PosX == hub.X && n.PosY == hub.Y && n.PosZ == hub.Z));

                    if (existing is not null)
                    {
                        if (string.IsNullOrEmpty(existing.InstKey) && !string.IsNullOrEmpty(hub.InstKey))
                            existing.InstKey = hub.InstKey;
                        if (existing.DirX == 0 && existing.DirY == 0 && existing.DirZ == 0)
                            existing.DirZ = 1;
                        continue;
                    }

                    if (ch.NextNodeId == 0)
                        ch.NextNodeId = 1;
                    while (ch.Nodes.Any(n => n.NodeId == ch.NextNodeId))
                        ch.NextNodeId++;
                    var nodeId = ch.NextNodeId++;

                    if (ch.NextComponentId < 100)
                        ch.NextComponentId = 100;
                    while (ch.Nodes.Any(n =>
                        ch.NextComponentId < n.PrimaryComponentId + 24 &&
                        n.PrimaryComponentId < ch.NextComponentId + 24))
                    {
                        ch.NextComponentId += 24;
                    }
                    var compId = ch.NextComponentId;
                    ch.NextComponentId += 24;

                    var nodeType = assets.ResolveFcNodeType(hub.TemplateId);
                    var powerGen = assets.Extracted.FactoryHubs.TryGetValue(hub.TemplateId, out var hubCfg)
                        ? hubCfg.PowerGenerate
                        : (string.Equals(hub.TemplateId, "sp_hub_1", StringComparison.Ordinal) ? 200L : 0L);

                    ch.Nodes.Add(new FactoryNodeRecord
                    {
                        NodeId = nodeId,
                        NodeType = nodeType,
                        TemplateId = hub.TemplateId,
                        InstKey = hub.InstKey ?? "",
                        MapId = lvl.MapId,
                        PosX = hub.X,
                        PosY = hub.Y,
                        PosZ = hub.Z,
                        DirX = 0,
                        DirY = 0,
                        DirZ = 1,
                        PowerGen = powerGen,
                        PowerCost = 0,
                        PrimaryComponentId = compId
                    });
                }
            }
        }

        var seenHubInteractiveIds = new HashSet<ulong>();
        foreach (var (chapterId, ch) in player.Factory.Chapters)
        {
            foreach (var node in ch.Nodes)
            {
                if (assets.TryResolveKnownFcNodeType(node.TemplateId, out var resolvedType) &&
                    resolvedType > 0)
                {
                    node.NodeType = resolvedType;
                }
                if (node.NodeType != 2 && node.DirX == 0 && node.DirY == 0 && node.DirZ == 0)
                    node.DirZ = 1;
                _ = EnsureFactoryNodeInteractiveIdentity(player.Factory, chapterId, node, assets, seenIds: seenHubInteractiveIds);
            }
        }
    }

    public static void ApplyEndgamePreset(PlayerSaveData player, AssetManager assets, bool preserveCustomData = true)
    {
        if (!preserveCustomData)
            player.Scene = BuildDefaultScene(assets);

        player.Preset = "endgame";

        var maxAdv = Math.Max(1, assets.GetMaxAdventureLevel());
        var maxWl = Math.Max(1, assets.GetMaxWorldLevel());

        player.Adventure.Level = maxAdv;
        player.Base.Level = (uint)maxAdv;
        player.Adventure.Exp = 0;
        player.Base.Exp = 0;
        player.Adventure.WorldLevel = maxWl;
        player.Adventure.UnlockWorldLevel = maxWl;
        player.Adventure.MaxStamina = assets.ComputeMaxStaminaForLevel(maxAdv);
        player.Adventure.CurStamina = Math.Max(player.Adventure.CurStamina, player.Adventure.MaxStamina);
        player.Adventure.AdventureBookStage = 12;

        foreach (var domainId in assets.Domains.Keys)
        {
            player.DomainDevLevels[domainId] = assets.GetMaxDomainDevLevel(domainId);
        }

        player.GameVars.ServerVars[100003] = 1;
        player.GameVars.ServerVars[100006] = 240;
        player.GameVars.ServerVars[100007] = 1;

        foreach (var key in EndgameClientVarKeys)
        {
            player.GameVars.ClientVars[key] = 1;
        }

        var unlockedSys = new HashSet<int>(player.UnlockedSystems);
        foreach (var sysId in DefaultUnlockedSystems)
            unlockedSys.Add(sysId);
        player.UnlockedSystems = unlockedSys.OrderBy(x => x).ToList();

        // Bitset union-merge (never removes existing client bits, never caps at BitsetMaxValue)
        var levelIds = assets.LevelsByStrId.Values
            .Where(l => l.IdNum >= 0)
            .Select(l => l.IdNum)
            .ToList();
        MergeBitset(player.Bitset, BitsetLevelHaveBeen, levelIds);
        MergeBitset(player.Bitset, BitsetLevelMapFirstView, levelIds);
        MergeBitset(player.Bitset, BitsetReadLevel, levelIds);

        var interactiveIds = new List<int>();
        foreach (var shortEntry in assets.ShortEntityIds.Values)
        {
            foreach (var id in shortEntry.Ids.Values)
            {
                if (id <= int.MaxValue)
                    interactiveIds.Add((int)id);
            }
        }
        MergeBitset(player.Bitset, BitsetInteractiveActive, interactiveIds);

        var mistIds = new List<int>(assets.Extracted.AllMistRegionIds.Count + assets.AllMapMarks.Count);
        foreach (var mistId in assets.Extracted.AllMistRegionIds)
        {
            if (mistId >= 0)
                mistIds.Add(mistId);
        }
        foreach (var mark in assets.AllMapMarks)
        {
            if (mark.BasicData.MistMap <= int.MaxValue)
                mistIds.Add((int)mark.BasicData.MistMap);
        }
        MergeBitset(player.Bitset, BitsetMistMapUnlocked, mistIds);
        MergeBitset(player.Bitset, BitsetMistMapMvWatched, mistIds);

        MergeBitset(player.Bitset, BitsetAreaFirstView, GetStrIdNumValues(assets, "area_id"));
        MergeBitset(player.Bitset, BitsetEquipTechFormula, GetStrIdNumValues(assets, "equip_formula_id"));
        MergeBitset(player.Bitset, BitsetUnlockServerDungeonSeries, GetStrIdNumValues(assets, "dungeon_series_id"));
        MergeBitset(player.Bitset, BitsetChapterFirstView, [1, 2]);
        MergeBitset(player.Bitset, BitsetEquipTechTier, [1, 2, 3, 4]);
        MergeBitset(player.Bitset, BitsetUnlockSpaceshipRoomType, [0, 1, 2, 3, 5]);
        MergeBitset(player.Bitset, BitsetUnlockDomainDepot, GetStrIdNumValues(assets, "domain_depot_id", 4, 5, 6, 7, 8));
        MergeBitset(player.Bitset, BitsetReadMaxWorldLevel, Enumerable.Range(1, maxWl));
        MergeBitset(player.Bitset, BitsetUnlockInnManagementExpansion, GetStrIdNumValues(assets, "inn_management_expansion_id", 3, 4, 5, 6, 7, 8, 9));

        // Mission progression
        player.Mission.EarlyAcceptMissionChapters = 7;

        (string MissionId, string QuestId)[] endgameActiveMissions =
        [
            ("e12m6d7", "e12m6d7_q#3"),
            ("sm2l2m3", "sm2l2m3_q#1"),
            ("gm02m11", "gm02m11_q#1")
        ];

        var alreadyCompletedActives = new HashSet<string>(StringComparer.Ordinal);
        if (preserveCustomData)
        {
            foreach (var (missionId, _) in endgameActiveMissions)
            {
                if (player.Mission.Missions.TryGetValue(missionId, out var existingMission) &&
                    existingMission.State == EndfieldConstants.MissionStateCompleted)
                {
                    alreadyCompletedActives.Add(missionId);
                }
            }
        }

        var completedIds = assets.ComputeEndgameCompletedMissionIds();
        foreach (var mid in completedIds)
        {
            player.Mission.Missions[mid] = new MissionRecord
            {
                MissionId = mid,
                State = EndfieldConstants.MissionStateCompleted,
                SucceedId = 1
            };
        }

        if (player.Mission.ActiveQuests.Count > 0)
        {
            var staleCompletedQuestKeys = player.Mission.ActiveQuests
                .Where(kv => completedIds.Contains(kv.Value.MissionId))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in staleCompletedQuestKeys)
                player.Mission.ActiveQuests.Remove(key);
        }

        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var (missionId, questId) in endgameActiveMissions)
        {
            if (alreadyCompletedActives.Contains(missionId))
                continue;

            var questRec = BuildActiveQuestRecord(missionId, questId, assets);
            if (questRec is null)
                continue;

            var staleKeys = player.Mission.ActiveQuests
                .Where(kv => string.Equals(kv.Value.MissionId, missionId, StringComparison.Ordinal))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var staleKey in staleKeys)
                player.Mission.ActiveQuests.Remove(staleKey);

            player.Mission.ActiveQuests[questId] = questRec;
            player.Mission.Missions[missionId] = new MissionRecord
            {
                MissionId = missionId,
                State = 2,
                AcceptTime = nowSec
            };
        }

        if (player.Mission.Missions.TryGetValue("e12m6d7", out var mainMission) && mainMission.State == 2)
            player.Mission.CurMainMissionId = "e12m6d7";
        else if (completedIds.Contains(player.Mission.CurMainMissionId))
            player.Mission.CurMainMissionId = "";

        if (player.Mission.Missions.TryGetValue("sm2l2m3", out var trackMission) && trackMission.State == 2)
            player.Mission.TrackMissionId = "sm2l2m3";
        else if (completedIds.Contains(player.Mission.TrackMissionId))
            player.Mission.TrackMissionId = "";

        // Factory: sync chapter to scene, unlock all tech/layers/formulas, seed Option A Lv 1 panels, hubs & regional coupons
        player.Factory.CurrentChapterId = assets.ResolveDomainForLevel(player.Scene.LevelId);
        UnionStrings(player.Factory.UnlockedTechNodes, assets.Extracted.FacSttNodes.Keys);
        UnionStrings(player.Factory.UnlockedTechLayers, assets.Extracted.FacSttLayers.Keys);

        var allFormulas = assets.Extracted.FactoryManualCrafts.Keys
            .Concat(assets.Extracted.FactoryHubCrafts.Keys)
            .Concat(assets.Extracted.FactoryMachineCrafts.Keys)
            .ToList();
        UnionStrings(player.Factory.UnlockedFormulas, allFormulas);
        UnionStrings(player.Factory.VisibleFormulas, allFormulas);

        if (!preserveCustomData)
        {
            player.Factory.PurchasedPanelStoreGoods?.Clear();
            player.Factory.UnlockedBusLines?.Clear();
            player.Factory.BusFreeLimits?.Clear();
        }
        else
            ClearSyntheticLegacyPanelStoreGoods(player, assets);

        EnsureDefaultFactoryHubs(player, assets, defaultPanelLevel: 1);
        EnsureWalletAndDepotsInitialized(player, assets);
        EnsureEndgameRegionalCouponsSeeded(player, assets, forceTopUp: true);
        EnsureEndgameFactoryToolsSeeded(player, assets);
        EnsureNewSystemDefaults(player, assets);
        ReconcileScenePanelLevelsWithPurchasedGoods(player, assets);
    }

    public static void ApplyStoryPreset(PlayerSaveData player, AssetManager assets, bool preserveCustomData = true)
    {
        if (!preserveCustomData)
            player.Scene = BuildDefaultScene(assets);

        player.Preset = "story";

        player.Base.Level = 1;
        player.Base.Exp = 0;
        player.Adventure.Level = 1;
        player.Adventure.Exp = 0;
        player.Adventure.WorldLevel = 1;
        player.Adventure.UnlockWorldLevel = 1;
        player.Adventure.MaxStamina = 200;
        player.Adventure.CurStamina = 200;
        player.Adventure.AdventureBookStage = 1;

        player.DomainDevLevels.Clear();
        foreach (var domainId in assets.Domains.Keys)
        {
            player.DomainDevLevels[domainId] = 1;
        }

        player.Factory.CurrentChapterId = assets.ResolveDomainForLevel(player.Scene.LevelId);
        player.Factory.UnlockedTechNodes = assets.Extracted.FacSttNodes
            .Where(kv => kv.Value.AlreadyUnlock)
            .Select(kv => kv.Key)
            .ToList();
        player.Factory.UnlockedTechLayers.Clear();

        var defaultFormulas = new List<string>();
        var seenFormulas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (fid, formula) in assets.Extracted.FactoryManualCrafts)
        {
            if (formula.DefaultUnlock && seenFormulas.Add(fid))
                defaultFormulas.Add(fid);
        }
        foreach (var (fid, formula) in assets.Extracted.FactoryHubCrafts)
        {
            if (formula.DefaultUnlock && seenFormulas.Add(fid))
                defaultFormulas.Add(fid);
        }
        player.Factory.UnlockedFormulas = [.. defaultFormulas];
        player.Factory.VisibleFormulas = [.. defaultFormulas];

        foreach (var domainId in assets.Domains.Keys)
        {
            player.Factory.GetOrAddChapter(domainId);
        }

        if (!preserveCustomData)
        {
            foreach (var ch in player.Factory.Chapters.Values)
            {
                ch.Nodes.Clear();
                ch.Wires.Clear();
                ch.NextNodeId = 1;
                ch.NextComponentId = 100;
                ch.NextWireIndex = 1;
            }
        }

        foreach (var (chapterId, chapterPanels) in assets.Extracted.FactoryChapterPanels)
        {
            var ch = player.Factory.GetOrAddChapter(chapterId);
            if (chapterPanels.Levels is null)
                continue;

            foreach (var lvl in chapterPanels.Levels)
            {
                if (lvl.Panels is { Count: > 0 })
                    ch.ScenePanelLevels[lvl.SceneId] = 1;
            }
        }

        foreach (var ch in player.Factory.Chapters.Values)
        {
            foreach (var node in ch.Nodes)
            {
                if (assets.TryResolveKnownFcNodeType(node.TemplateId, out var resolvedType) &&
                    resolvedType > 0)
                {
                    node.NodeType = resolvedType;
                }
            }
        }

        player.Mission.Missions.Clear();
        player.Mission.ActiveQuests.Clear();
        player.Mission.EarlyAcceptMissionChapters = 0;

        player.Mission.Missions["e0m0"] = new MissionRecord
        {
            MissionId = "e0m0",
            State = EndfieldConstants.MissionStateCompleted,
            SucceedId = 1
        };
        player.Mission.Missions["e0m2"] = new MissionRecord
        {
            MissionId = "e0m2",
            State = EndfieldConstants.MissionStateCompleted,
            SucceedId = 1
        };

        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        player.Mission.Missions["e1m1"] = new MissionRecord
        {
            MissionId = "e1m1",
            State = 2,
            AcceptTime = nowSec
        };

        var e1m1Quest = BuildActiveQuestRecord("e1m1", "e1m1_q#49", assets);
        if (e1m1Quest is null && assets.Extracted.Missions.TryGetValue("e1m1", out var e1m1Cfg))
        {
            var fallbackQuestId = e1m1Cfg.MainPathQuests?.FirstOrDefault(q => assets.Extracted.Quests.ContainsKey(q))
                ?? e1m1Cfg.QuestIds?.FirstOrDefault(q => assets.Extracted.Quests.ContainsKey(q));
            if (!string.IsNullOrEmpty(fallbackQuestId))
                e1m1Quest = BuildActiveQuestRecord("e1m1", fallbackQuestId, assets);
        }
        if (e1m1Quest is not null)
            player.Mission.ActiveQuests[e1m1Quest.QuestId] = e1m1Quest;

        player.Mission.CurMainMissionId = "e1m1";
        player.Mission.TrackMissionId = "e1m1";
        player.Mission.DailyMissionId = "";

        player.WorldPois.KiteStations.Clear();
        player.WorldPois.DomainDepots.Clear();
        player.WorldPois.RecycleBins.Clear();
        player.WorldPois.Settlements?.Clear();
        player.Factory.PurchasedPanelStoreGoods?.Clear();
        player.Factory.UnlockedBusLines?.Clear();
        player.Factory.BusFreeLimits?.Clear();
        player.Factory.SewageTreatPlantLevels?.Clear();
        player.Factory.SoilMgrs?.Clear();
        player.Factory.Wonder ??= new FactoryWonderRecord();
        player.Factory.Wonder.Stage = 0;

        player.GameplayModes ??= new PlayerGameplayModesData();
        player.GameplayModes.ShootingRange ??= new ShootingRangeData();
        player.GameplayModes.ShootingRange.Level = 0;
        player.GameplayModes.GamblingBattle ??= new GamblingBattleData();
        player.GameplayModes.GamblingBattle.Level = 0;
        player.InnManagement ??= new PlayerInnManagementData();
        player.InnManagement.Level = 1;

        EnsureWalletAndDepotsInitialized(player, assets);
        EnsureNewSystemDefaults(player, assets);
    }

    public static void EnsureSchemaV2Defaults(PlayerSaveData player, AssetManager assets) =>
        _ = EnsureSchemaDefaults(player, assets);

    public static bool EnsureSchemaDefaults(PlayerSaveData player, AssetManager assets)
    {
        var wasOldSchema = player.SchemaVersion < PlayerSaveData.CurrentSchemaVersion;
        player.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
        player.CharBag.EnsureSevenTeams();

        if (wasOldSchema && (string.IsNullOrWhiteSpace(player.Preset) ||
                             string.Equals(player.Preset, "endgame", StringComparison.OrdinalIgnoreCase)))
        {
            ApplyEndgamePreset(player, assets, preserveCustomData: true);
        }

        if (string.IsNullOrWhiteSpace(player.Preset))
            player.Preset = "endgame";

        if (player.Adventure.Level <= 0)
            player.Adventure.Level = 1;
        player.Base.Level = (uint)Math.Max(1, player.Adventure.Level);

        var maxWl = Math.Max(1, assets.GetMaxWorldLevel());
        player.Adventure.WorldLevel = Math.Clamp(player.Adventure.WorldLevel, 1, maxWl);
        player.Adventure.UnlockWorldLevel = Math.Clamp(
            Math.Max(player.Adventure.UnlockWorldLevel, player.Adventure.WorldLevel),
            1,
            maxWl);

        if (player.Adventure.MaxStamina == 0)
        {
            player.Adventure.MaxStamina = assets.ComputeMaxStaminaForLevel(player.Adventure.Level);
            if (player.Adventure.CurStamina == 0)
                player.Adventure.CurStamina = player.Adventure.MaxStamina;
        }

        foreach (var domainId in assets.Domains.Keys)
        {
            if (!player.DomainDevLevels.TryGetValue(domainId, out var devLv) || devLv < 1)
                player.DomainDevLevels[domainId] = 1;
        }

        if (string.IsNullOrWhiteSpace(player.Factory.CurrentChapterId) ||
            !assets.Domains.ContainsKey(player.Factory.CurrentChapterId))
        {
            player.Factory.CurrentChapterId = assets.ResolveDomainForLevel(player.Scene.LevelId);
        }

        foreach (var domainId in assets.Domains.Keys)
        {
            player.Factory.GetOrAddChapter(domainId);
        }

        EnsureWalletAndDepotsInitialized(player, assets);
        var unlockedMerged = EnsureEndgameUnlockedSystems(player);
        var toolsSeeded = EnsureEndgameFactoryToolsSeeded(player, assets);
        EnsureNewSystemDefaults(player, assets);
        var dungeonMigrated = EnsureDungeonBitsetsAndRecordsMigrated(player, assets);
        var syntheticGoodsCleared = ClearSyntheticLegacyPanelStoreGoods(player, assets);
        var couponsSeeded = EnsureEndgameRegionalCouponsSeeded(player, assets, forceTopUp: false);
        var panelsReconciled = ReconcileScenePanelLevelsWithPurchasedGoods(player, assets);
        var busesReconciled = ReconcileUnlockedPresetBusNodes(player, assets);
        var nodesNormalized = NormalizeFactoryNodesOnLoad(player, assets);
        EnsureCanonicalEndmin(player, assets);
        ReconcileDuplicateDepots(player, assets);
        MigrateLegacyShopGroups(player, assets);
        EnsureCanonicalBattlePass(player, assets);
        player.StarterResourcesSeeded = true;
        // Backfill map01_lv001_hasPower (ID 80) so neither story nor endgame triggers missing global var errors.
        player.GameVars.ClientVars.TryAdd(80, string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase) ? 0 : 1);

        // Backfill per-char SkillLevels if empty from v1 saves
        foreach (var ch in player.CharBag.Chars)
        {
            if (ch.SkillLevels.Count == 0 &&
                assets.CharNumToStr.TryGetValue(ch.TemplateId, out var tmplId) &&
                assets.CharSkillMap.TryGetValue(tmplId, out var skills))
            {
                var lv = (int)Math.Min(3 + ch.Talents.CharBreak * 3, 12);
                foreach (var s in skills.AllSkills)
                    ch.SkillLevels[s] = lv;
            }
        }

        return wasOldSchema || unlockedMerged || toolsSeeded || dungeonMigrated || syntheticGoodsCleared || couponsSeeded || panelsReconciled || busesReconciled || nodesNormalized;
    }

    private const int ActionUnlockBusLine = 5114;
    private const int ActionAddBusFreeLimit = 5122;

    /// <summary>
    /// Clears legacy synthetically stuffed <c>PurchasedPanelStoreGoods</c> created by pre-Option-A
    /// <c>EnsureNewSystemDefaults</c> (which copied all 54 <c>FactoryPanelStores.Keys</c> without
    /// executing all bus unlock / bus free-limit actions). Even if stale partial bus records survive
    /// from earlier preset toggles, a genuinely full-purchased 54-good save must satisfy every
    /// <c>ActionUnlockBusLine</c> and cumulative <c>ActionAddBusFreeLimit</c> in the catalog.
    /// Genuine player purchases remain untouched.
    /// </summary>
    public static bool ClearSyntheticLegacyPanelStoreGoods(PlayerSaveData player, AssetManager assets)
    {
        if (string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase))
            return false;

        var fac = player.Factory;
        var catalog = assets.Extracted.FactoryPanelStores;
        if (catalog.Count <= 0 ||
            fac.PurchasedPanelStoreGoods is not { Count: > 0 } ||
            fac.PurchasedPanelStoreGoods.Count < catalog.Count)
        {
            return false;
        }

        // Check whether every catalog bus line unlock and cumulative bus free-limit action
        // implied by owning all 54 goods is actually reflected in UnlockedBusLines / BusFreeLimits.
        var expectedBusLines = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var expectedBusLimits = new Dictionary<(string LevelId, int PanelIndex), (int StartLimit, int FreeLimit)>();

        foreach (var good in catalog.Values)
        {
            if (good.Actions is not { Count: > 0 } || good.ActionParamsList is not { Count: > 0 })
                continue;

            var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
            for (var i = 0; i < actionCount; i++)
            {
                var action = good.Actions[i];
                var ap = good.ActionParamsList[i]?.ActionParams;
                if (ap is null)
                    continue;

                if (action == ActionUnlockBusLine && ap.Count >= 2 &&
                    !string.IsNullOrWhiteSpace(ap[0]) && !string.IsNullOrWhiteSpace(ap[1]))
                {
                    if (!expectedBusLines.TryGetValue(ap[0], out var set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        expectedBusLines[ap[0]] = set;
                    }
                    set.Add(ap[1]);
                }
                else if (action == ActionAddBusFreeLimit && ap.Count >= 4 &&
                         !string.IsNullOrWhiteSpace(ap[0]) &&
                         int.TryParse(ap[2], out var panelIndex) &&
                         int.TryParse(ap[3], out var delta) &&
                         delta > 0)
                {
                    var key = (ap[0], panelIndex);
                    var cur = expectedBusLimits.GetValueOrDefault(key);
                    var isSource = string.Equals(ap[1], "log_hongs_bus_source", StringComparison.OrdinalIgnoreCase) ||
                                   ap[1].Contains("source", StringComparison.OrdinalIgnoreCase);
                    expectedBusLimits[key] = isSource
                        ? (cur.StartLimit + delta, cur.FreeLimit)
                        : (cur.StartLimit, cur.FreeLimit + delta);
                }
            }
        }

        var allBusActionsMatched = true;
        foreach (var (levelId, busIds) in expectedBusLines)
        {
            if (fac.UnlockedBusLines is null ||
                !fac.UnlockedBusLines.TryGetValue(levelId, out var actualList) ||
                actualList is null)
            {
                allBusActionsMatched = false;
                break;
            }

            foreach (var busId in busIds)
            {
                if (!actualList.Contains(busId, StringComparer.Ordinal))
                {
                    allBusActionsMatched = false;
                    break;
                }
            }

            if (!allBusActionsMatched)
                break;
        }

        if (allBusActionsMatched)
        {
            foreach (var ((levelId, panelIndex), (expStart, expFree)) in expectedBusLimits)
            {
                if (fac.BusFreeLimits is null ||
                    !fac.BusFreeLimits.TryGetValue(levelId, out var panelMap) ||
                    panelMap is null ||
                    !panelMap.TryGetValue(panelIndex, out var rec) ||
                    rec is null ||
                    rec.BusStartLimit < expStart ||
                    rec.BusFreeLimit < expFree)
                {
                    allBusActionsMatched = false;
                    break;
                }
            }
        }

        if (!allBusActionsMatched && (expectedBusLines.Count > 0 || expectedBusLimits.Count > 0))
        {
            fac.PurchasedPanelStoreGoods.Clear();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Purchases and executes all catalog panel store goods (panel level unlocks, bus line unlocks,
    /// and bus free limits) idempotently so GM <c>factory unlockall</c> persists Lv 3 panels across
    /// cold logins and passes synthetic-legacy checks.
    /// </summary>
    public static void UnlockAllPanelStoreGoods(PlayerSaveData player, AssetManager assets)
    {
        var fac = player.Factory;
        fac.PurchasedPanelStoreGoods ??= [];
        fac.UnlockedBusLines ??= [];
        fac.BusFreeLimits ??= [];

        var owned = new HashSet<string>(fac.PurchasedPanelStoreGoods, StringComparer.Ordinal);
        foreach (var good in assets.Extracted.FactoryPanelStores.Values.OrderBy(g => g.Id, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(good.Id))
                continue;

            var newlyAdded = owned.Add(good.Id);
            if (newlyAdded)
                fac.PurchasedPanelStoreGoods.Add(good.Id);

            if (good.Actions is not { Count: > 0 } || good.ActionParamsList is not { Count: > 0 })
                continue;

            var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
            for (var i = 0; i < actionCount; i++)
            {
                var action = good.Actions[i];
                var ap = good.ActionParamsList[i]?.ActionParams;
                if (ap is null)
                    continue;

                if (action == ActionUnlockPanelLevel && ap.Count >= 2 &&
                    !string.IsNullOrWhiteSpace(ap[0]) &&
                    int.TryParse(ap[1], out var targetLv))
                {
                    var levelId = ap[0];
                    var chapterId = assets.ResolveDomainForLevel(levelId);
                    var sceneId = assets.LevelsByStrId.TryGetValue(levelId, out var lvCfg) && lvCfg.IdNum > 0
                        ? lvCfg.IdNum
                        : (assets.Extracted.LevelBasicInfos.TryGetValue(levelId, out var lvInfo) && lvInfo.IdNum > 0
                            ? lvInfo.IdNum
                            : 0);
                    if (sceneId <= 0 && assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var cp) && cp.Levels is not null)
                    {
                        sceneId = cp.Levels.FirstOrDefault(l => string.Equals(l.LevelId, levelId, StringComparison.Ordinal))?.SceneId ?? 0;
                    }
                    if (sceneId > 0)
                    {
                        var ch = fac.GetOrAddChapter(chapterId);
                        ch.ScenePanelLevels[sceneId] = Math.Max(ch.ScenePanelLevels.GetValueOrDefault(sceneId, 1), Math.Max(1, targetLv));
                    }
                }
                else if (action == ActionUnlockBusLine && ap.Count >= 2 &&
                         !string.IsNullOrWhiteSpace(ap[0]) &&
                         !string.IsNullOrWhiteSpace(ap[1]))
                {
                    if (!fac.UnlockedBusLines.TryGetValue(ap[0], out var busList))
                    {
                        busList = [];
                        fac.UnlockedBusLines[ap[0]] = busList;
                    }
                    if (!busList.Contains(ap[1], StringComparer.Ordinal))
                        busList.Add(ap[1]);
                }
                else if (newlyAdded && action == ActionAddBusFreeLimit && ap.Count >= 4 &&
                         !string.IsNullOrWhiteSpace(ap[0]) &&
                         int.TryParse(ap[2], out var panelIndex) &&
                         int.TryParse(ap[3], out var delta) &&
                         delta > 0)
                {
                    if (!fac.BusFreeLimits.TryGetValue(ap[0], out var panelMap))
                    {
                        panelMap = [];
                        fac.BusFreeLimits[ap[0]] = panelMap;
                    }
                    if (!panelMap.TryGetValue(panelIndex, out var limitRec))
                    {
                        limitRec = new FactoryBusFreeLimitRecord();
                        panelMap[panelIndex] = limitRec;
                    }
                    var isSource = string.Equals(ap[1], "log_hongs_bus_source", StringComparison.OrdinalIgnoreCase) ||
                                   ap[1].Contains("source", StringComparison.OrdinalIgnoreCase);
                    if (isSource)
                        limitRec.BusStartLimit += delta;
                    else
                        limitRec.BusFreeLimit += delta;
                }
            }
        }

        // Ensure BusFreeLimits meet full catalog sums even if some goods had been partially marked before unlockall.
        var expectedBusLimits = new Dictionary<(string LevelId, int PanelIndex), (int StartLimit, int FreeLimit)>();
        foreach (var good in assets.Extracted.FactoryPanelStores.Values)
        {
            if (good.Actions is not { Count: > 0 } || good.ActionParamsList is not { Count: > 0 })
                continue;
            var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
            for (var i = 0; i < actionCount; i++)
            {
                if (good.Actions[i] != ActionAddBusFreeLimit)
                    continue;
                var ap = good.ActionParamsList[i]?.ActionParams;
                if (ap is not { Count: >= 4 } || string.IsNullOrWhiteSpace(ap[0]) ||
                    !int.TryParse(ap[2], out var panelIndex) || !int.TryParse(ap[3], out var delta) || delta <= 0)
                    continue;
                var key = (ap[0], panelIndex);
                var cur = expectedBusLimits.GetValueOrDefault(key);
                var isSource = string.Equals(ap[1], "log_hongs_bus_source", StringComparison.OrdinalIgnoreCase) ||
                               ap[1].Contains("source", StringComparison.OrdinalIgnoreCase);
                expectedBusLimits[key] = isSource
                    ? (cur.StartLimit + delta, cur.FreeLimit)
                    : (cur.StartLimit, cur.FreeLimit + delta);
            }
        }
        foreach (var ((levelId, panelIndex), (expStart, expFree)) in expectedBusLimits)
        {
            if (!fac.BusFreeLimits.TryGetValue(levelId, out var panelMap))
            {
                panelMap = [];
                fac.BusFreeLimits[levelId] = panelMap;
            }
            if (!panelMap.TryGetValue(panelIndex, out var limitRec))
            {
                limitRec = new FactoryBusFreeLimitRecord();
                panelMap[panelIndex] = limitRec;
            }
            if (limitRec.BusStartLimit < expStart)
                limitRec.BusStartLimit = expStart;
            if (limitRec.BusFreeLimit < expFree)
                limitRec.BusFreeLimit = expFree;
        }

        _ = ReconcileUnlockedPresetBusNodes(player, assets);
    }

    public static bool TryMaterializePresetBusNode(
        PlayerFactoryData fac,
        string? levelId,
        string? busLineId,
        AssetManager assets,
        out string chapterId,
        out FactoryChapterState chapter,
        out FactoryNodeRecord busNode,
        out bool createdOrUpdated)
    {
        createdOrUpdated = false;
        if (string.IsNullOrWhiteSpace(busLineId))
        {
            chapterId = "";
            chapter = new FactoryChapterState();
            busNode = new FactoryNodeRecord();
            return false;
        }

        assets.TryGetBusStructure(busLineId, out var busCfg);

        var effectiveLevelId = !string.IsNullOrWhiteSpace(busCfg?.LevelId)
            ? busCfg.LevelId
            : (levelId ?? "");
        chapterId = busCfg is not null
            ? assets.ResolveChapterForBusStructure(busCfg, effectiveLevelId)
            : assets.ResolveDomainForLevel(effectiveLevelId);
        var chapterMapId = assets.ResolveMapIdForChapter(chapterId);
        var targetChapter = fac.GetOrAddChapter(chapterId);
        chapter = targetChapter;

        var instKey = !string.IsNullOrWhiteSpace(busCfg?.InstKey) ? busCfg.InstKey : busLineId;
        var templateId = !string.IsNullOrWhiteSpace(busCfg?.TemplateId) ? busCfg.TemplateId : "region_102_bus_1_3";

        var targetPosX = busCfg?.MinPoint.X ?? 0;
        var targetPosY = busCfg?.MinPoint.Y ?? 0;
        var targetPosZ = busCfg?.MinPoint.Z ?? 0;
        var targetDirX = busCfg?.WorldRotation.X ?? 0;
        var targetDirY = busCfg?.WorldRotation.Y ?? 0;
        var targetDirZ = busCfg?.WorldRotation.Z ?? 0;

        if (busCfg is null &&
            !string.IsNullOrWhiteSpace(effectiveLevelId) &&
            assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var cp) &&
            cp.Levels is not null)
        {
            var lvl = cp.Levels.FirstOrDefault(l => string.Equals(l.LevelId, effectiveLevelId, StringComparison.Ordinal));
            if (lvl is not null)
            {
                targetPosY = (int)Math.Floor(lvl.CoreRegionHeight);
                var firstPanel = lvl.Panels?.FirstOrDefault();
                if (firstPanel is not null)
                {
                    targetPosX = firstPanel.X;
                    targetPosZ = firstPanel.Z;
                }
                else if (lvl.DefaultHub is not null)
                {
                    targetPosX = lvl.DefaultHub.X;
                    targetPosY = lvl.DefaultHub.Y;
                    targetPosZ = lvl.DefaultHub.Z;
                }
            }
        }

        var existing = targetChapter.Nodes.FirstOrDefault(n =>
            string.Equals(n.InstKey, instKey, StringComparison.Ordinal));
        if (existing is not null)
        {
            if (existing.NodeId == 0)
            {
                existing.NodeId = AllocateNextNodeId(targetChapter);
                createdOrUpdated = true;
            }

            if (existing.PrimaryComponentId == 0)
            {
                existing.PrimaryComponentId = AllocatePresetBusComponentId(targetChapter);
                createdOrUpdated = true;
            }

            if (existing.NodeType != 2)
            {
                existing.NodeType = 2;
                createdOrUpdated = true;
            }

            if (!string.Equals(existing.TemplateId, templateId, StringComparison.Ordinal))
            {
                existing.TemplateId = templateId;
                createdOrUpdated = true;
            }

            if (existing.MapId != chapterMapId)
            {
                existing.MapId = chapterMapId;
                createdOrUpdated = true;
            }

            if (busCfg is not null)
            {
                if (existing.PosX != targetPosX || existing.PosY != targetPosY || existing.PosZ != targetPosZ)
                {
                    existing.PosX = targetPosX;
                    existing.PosY = targetPosY;
                    existing.PosZ = targetPosZ;
                    createdOrUpdated = true;
                }

                if (existing.DirX != targetDirX || existing.DirY != targetDirY || existing.DirZ != targetDirZ)
                {
                    existing.DirX = targetDirX;
                    existing.DirY = targetDirY;
                    existing.DirZ = targetDirZ;
                    createdOrUpdated = true;
                }
            }

            if (existing.IsDeactive)
            {
                existing.IsDeactive = false;
                createdOrUpdated = true;
            }

            busNode = existing;
            return true;
        }

        var nodeId = AllocateNextNodeId(targetChapter);
        var compId = AllocatePresetBusComponentId(targetChapter);

        busNode = new FactoryNodeRecord
        {
            NodeId = nodeId,
            NodeType = 2,
            TemplateId = templateId,
            InstKey = instKey,
            MapId = chapterMapId,
            PosX = targetPosX,
            PosY = targetPosY,
            PosZ = targetPosZ,
            DirX = targetDirX,
            DirY = targetDirY,
            DirZ = targetDirZ,
            IsDeactive = false,
            PowerCost = 0,
            PowerGen = 0,
            PrimaryComponentId = compId
        };
        targetChapter.Nodes.Add(busNode);
        createdOrUpdated = true;
        return true;
    }

    private static uint AllocateNextNodeId(FactoryChapterState chapter)
    {
        if (chapter.NextNodeId == 0)
            chapter.NextNodeId = 1;
        while (chapter.Nodes.Any(n => n.NodeId == chapter.NextNodeId))
            chapter.NextNodeId++;
        return chapter.NextNodeId++;
    }

    private static uint AllocatePresetBusComponentId(FactoryChapterState chapter)
    {
        if (chapter.NextComponentId < 100)
            chapter.NextComponentId = 100;
        while (chapter.Nodes.Any(n =>
            n.PrimaryComponentId > 0 &&
            chapter.NextComponentId < n.PrimaryComponentId + 24 &&
            n.PrimaryComponentId < chapter.NextComponentId + 24))
        {
            chapter.NextComponentId += 24;
        }
        var compId = chapter.NextComponentId;
        chapter.NextComponentId += 24;
        return compId;
    }

    public static bool ReconcileUnlockedPresetBusNodes(PlayerSaveData player, AssetManager assets)
    {
        var fac = player.Factory;
        fac.UnlockedBusLines ??= [];
        var changed = false;

        if (fac.PurchasedPanelStoreGoods is { Count: > 0 })
        {
            foreach (var goodId in fac.PurchasedPanelStoreGoods)
            {
                if (string.IsNullOrWhiteSpace(goodId) ||
                    !assets.Extracted.FactoryPanelStores.TryGetValue(goodId, out var good) ||
                    good.Actions is not { Count: > 0 } ||
                    good.ActionParamsList is not { Count: > 0 })
                {
                    continue;
                }

                var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
                for (var i = 0; i < actionCount; i++)
                {
                    if (good.Actions[i] != ActionUnlockBusLine)
                        continue;
                    var ap = good.ActionParamsList[i]?.ActionParams;
                    if (ap is not { Count: >= 2 } ||
                        string.IsNullOrWhiteSpace(ap[0]) ||
                        string.IsNullOrWhiteSpace(ap[1]))
                    {
                        continue;
                    }

                    if (!fac.UnlockedBusLines.TryGetValue(ap[0], out var busList) || busList is null)
                    {
                        busList = [];
                        fac.UnlockedBusLines[ap[0]] = busList;
                        changed = true;
                    }
                    if (!busList.Contains(ap[1], StringComparer.Ordinal))
                    {
                        busList.Add(ap[1]);
                        changed = true;
                    }
                }
            }
        }

        foreach (var (levelId, busList) in fac.UnlockedBusLines.ToList())
        {
            if (busList is not { Count: > 0 })
                continue;
            foreach (var busLineId in busList)
            {
                if (string.IsNullOrWhiteSpace(busLineId))
                    continue;
                if (TryMaterializePresetBusNode(
                        fac,
                        levelId,
                        busLineId,
                        assets,
                        out _,
                        out _,
                        out _,
                        out var nodeChanged) &&
                    nodeChanged)
                {
                    changed = true;
                }
            }
        }

        return changed;
    }

    public static bool EnsureEndgameRegionalCouponsSeeded(
        PlayerSaveData player,
        AssetManager assets,
        bool forceTopUp = false)
    {
        if (string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase))
            return false;

        var changed = false;
        var hasNoPanelPurchases = player.Factory.PurchasedPanelStoreGoods is not { Count: > 0 };
        foreach (var couponId in new[] { "item_domain_tundra_coupon", "item_domain_jinlong_coupon" })
        {
            var depot = assets.ResolveCanonicalItemDepot(couponId);
            if (depot == 0)
            {
                var cur = player.Wallet.GetValueOrDefault(couponId);
                if (forceTopUp ||
                    (hasNoPanelPurchases && cur < MinEndgameRegionalCouponFloor) ||
                    cur == 999_999L)
                {
                    if (cur < DefaultEndgameRegionalCouponAmount)
                    {
                        player.Wallet[couponId] = DefaultEndgameRegionalCouponAmount;
                        changed = true;
                    }
                }
            }
            else
            {
                var stackDepot = player.ItemBag.GetOrAddDepot(depot);
                var cur = stackDepot.GetValueOrDefault(couponId);
                var target = (int)Math.Min(DefaultEndgameRegionalCouponAmount, int.MaxValue);
                if (forceTopUp ||
                    (hasNoPanelPurchases && cur < MinEndgameRegionalCouponFloor) ||
                    cur == 999_999)
                {
                    if (cur < target)
                    {
                        stackDepot[couponId] = target;
                        changed = true;
                    }
                }
            }
        }

        return changed;
    }

    public static bool ReconcileScenePanelLevelsWithPurchasedGoods(PlayerSaveData player, AssetManager assets)
    {
        var unlockedByLevelId = new Dictionary<string, int>(StringComparer.Ordinal);
        if (player.Factory.PurchasedPanelStoreGoods is { Count: > 0 })
        {
            foreach (var goodId in player.Factory.PurchasedPanelStoreGoods)
            {
                if (string.IsNullOrWhiteSpace(goodId) ||
                    !assets.Extracted.FactoryPanelStores.TryGetValue(goodId, out var good) ||
                    good.Actions is null ||
                    good.ActionParamsList is null)
                {
                    continue;
                }

                var actionCount = Math.Min(good.Actions.Count, good.ActionParamsList.Count);
                for (var i = 0; i < actionCount; i++)
                {
                    if (good.Actions[i] != ActionUnlockPanelLevel)
                        continue;
                    var ap = good.ActionParamsList[i]?.ActionParams;
                    if (ap is not { Count: >= 2 } ||
                        string.IsNullOrWhiteSpace(ap[0]) ||
                        !int.TryParse(ap[1], out var targetLv))
                    {
                        continue;
                    }

                    unlockedByLevelId[ap[0]] = Math.Max(unlockedByLevelId.GetValueOrDefault(ap[0], 1), Math.Max(1, targetLv));
                }
            }
        }

        var sceneIdToLevelId = new Dictionary<int, string>();
        foreach (var cp in assets.Extracted.FactoryChapterPanels.Values)
        {
            if (cp.Levels is null)
                continue;
            foreach (var lvl in cp.Levels)
            {
                if (lvl.SceneId > 0 && !string.IsNullOrWhiteSpace(lvl.LevelId))
                    sceneIdToLevelId.TryAdd(lvl.SceneId, lvl.LevelId);
            }
        }

        var changed = false;
        foreach (var (chapterId, cp) in assets.Extracted.FactoryChapterPanels)
        {
            if (cp.Levels is null)
                continue;
            var ch = player.Factory.GetOrAddChapter(chapterId);
            foreach (var lvl in cp.Levels)
            {
                if (lvl.Panels is not { Count: > 0 })
                    continue;

                var unlockedLv = unlockedByLevelId.GetValueOrDefault(lvl.LevelId, 1);
                if (!ch.ScenePanelLevels.TryGetValue(lvl.SceneId, out var curLv) || curLv != unlockedLv)
                {
                    ch.ScenePanelLevels[lvl.SceneId] = unlockedLv;
                    changed = true;
                }
            }
        }

        foreach (var ch in player.Factory.Chapters.Values)
        {
            foreach (var (sceneId, curLv) in ch.ScenePanelLevels.ToList())
            {
                string? levelId = null;
                if (!sceneIdToLevelId.TryGetValue(sceneId, out levelId) &&
                    assets.LevelsByNumId.TryGetValue(sceneId, out var lvCfg))
                {
                    levelId = lvCfg.Id;
                }

                var unlockedLv = !string.IsNullOrWhiteSpace(levelId)
                    ? unlockedByLevelId.GetValueOrDefault(levelId, 1)
                    : 1;
                if (curLv > unlockedLv || curLv < 1)
                {
                    ch.ScenePanelLevels[sceneId] = unlockedLv;
                    changed = true;
                }
            }
        }

        return changed;
    }

    public static ulong AllocateFactoryInteractiveObjectId(PlayerFactoryData fac)
    {
        var usedIds = new HashSet<ulong>();
        ulong maxSeq = fac.NextInteractiveObjectSeq;

        foreach (var ch in fac.Chapters.Values)
        {
            if (ch is null)
                continue;

            if (ch.Nodes is not null)
            {
                foreach (var n in ch.Nodes)
                {
                    if (n is null || n.InteractiveObjectId == 0)
                        continue;
                    usedIds.Add(n.InteractiveObjectId);
                    if ((n.InteractiveObjectId & AssetManager.FactoryInteractiveEntitySubspaceMask) ==
                        AssetManager.FactoryInteractiveEntityIdBase)
                    {
                        var seq = n.InteractiveObjectId - AssetManager.FactoryInteractiveEntityIdBase;
                        if (seq > maxSeq)
                            maxSeq = seq;
                    }
                }
            }

            if (ch.PendingBatches is not null)
            {
                foreach (var batch in ch.PendingBatches.Values)
                {
                    if (batch?.Nodes is null)
                        continue;
                    foreach (var n in batch.Nodes)
                    {
                        if (n is null || n.InteractiveObjectId == 0)
                            continue;
                        usedIds.Add(n.InteractiveObjectId);
                        if ((n.InteractiveObjectId & AssetManager.FactoryInteractiveEntitySubspaceMask) ==
                            AssetManager.FactoryInteractiveEntityIdBase)
                        {
                            var seq = n.InteractiveObjectId - AssetManager.FactoryInteractiveEntityIdBase;
                            if (seq > maxSeq)
                                maxSeq = seq;
                        }
                    }
                }
            }
        }

        var nextSeq = maxSeq == 0 ? 1UL : (fac.NextInteractiveObjectSeq > maxSeq ? fac.NextInteractiveObjectSeq : maxSeq + 1UL);
        if (fac.NextInteractiveObjectSeq >= 1 && !usedIds.Contains(AssetManager.FactoryInteractiveEntityIdBase + fac.NextInteractiveObjectSeq) && fac.NextInteractiveObjectSeq > maxSeq)
            nextSeq = fac.NextInteractiveObjectSeq;

        ulong candidate;
        while (true)
        {
            candidate = AssetManager.FactoryInteractiveEntityIdBase + nextSeq;
            nextSeq++;
            if (!usedIds.Contains(candidate))
                break;
        }

        fac.NextInteractiveObjectSeq = nextSeq;
        return candidate;
    }

    public static bool EnsureFactoryNodeInteractiveIdentity(
        PlayerFactoryData fac,
        string? chapterId,
        FactoryNodeRecord node,
        AssetManager? assets,
        int activeSceneNumId = 0,
        HashSet<ulong>? seenIds = null)
    {
        var isWrapper = assets is not null
            ? assets.TryResolveFactoryInteractiveTemplate(node.TemplateId, out _)
            : AssetManager.TryResolveKnownFactoryInteractiveWrapper(node.TemplateId, out _);
        if (!isWrapper)
            return false;

        var changed = false;
        var validId = AssetManager.IsValidBit62InteractiveObjectId(node.InteractiveObjectId) &&
                      (seenIds is null || seenIds.Add(node.InteractiveObjectId));
        if (!validId)
        {
            node.InteractiveObjectId = AllocateFactoryInteractiveObjectId(fac);
            seenIds?.Add(node.InteractiveObjectId);
            changed = true;
        }

        if (assets is not null && node.InteractiveSceneId <= 0)
        {
            var resolvedSceneId = assets.ResolveSceneNumIdForFactoryNode(
                chapterId,
                node.MapId,
                node.PosX,
                node.PosY,
                node.PosZ,
                node.InstKey,
                activeSceneNumId);
            if (resolvedSceneId > 0)
            {
                node.InteractiveSceneId = resolvedSceneId;
                changed = true;
            }
        }

        return changed;
    }

    private static bool NormalizeFactoryNodesOnLoad(PlayerSaveData player, AssetManager assets)
    {
        var changed = false;
        var seenInteractiveIds = new HashSet<ulong>();
        foreach (var (chapterId, ch) in player.Factory.Chapters)
        {
            var chapterMapId = assets.ResolveMapIdForChapter(chapterId);
            foreach (var node in ch.Nodes)
            {
                if (assets.TryResolveKnownFcNodeType(node.TemplateId, out var resolvedType) &&
                    resolvedType > 0 &&
                    node.NodeType != resolvedType)
                {
                    node.NodeType = resolvedType;
                    changed = true;
                }

                var isPresetBus = node.NodeType == 2 ||
                                  AssetManager.IsPresetBusTemplate(node.TemplateId) ||
                                  (!string.IsNullOrWhiteSpace(node.InstKey) && assets.TryGetBusStructure(node.InstKey, out _));
                if (isPresetBus)
                {
                    if (node.NodeType != 2)
                    {
                        node.NodeType = 2;
                        changed = true;
                    }
                    if (chapterMapId > 0 && node.MapId != chapterMapId)
                    {
                        node.MapId = chapterMapId;
                        changed = true;
                    }
                    if (!string.IsNullOrWhiteSpace(node.InstKey) &&
                        assets.TryGetBusStructure(node.InstKey, out var busCfg) &&
                        busCfg is not null)
                    {
                        if (!string.Equals(node.TemplateId, busCfg.TemplateId, StringComparison.Ordinal))
                        {
                            node.TemplateId = busCfg.TemplateId;
                            changed = true;
                        }
                        if (node.PosX != busCfg.MinPoint.X || node.PosY != busCfg.MinPoint.Y || node.PosZ != busCfg.MinPoint.Z)
                        {
                            node.PosX = busCfg.MinPoint.X;
                            node.PosY = busCfg.MinPoint.Y;
                            node.PosZ = busCfg.MinPoint.Z;
                            changed = true;
                        }
                        if (node.DirX != busCfg.WorldRotation.X || node.DirY != busCfg.WorldRotation.Y || node.DirZ != busCfg.WorldRotation.Z)
                        {
                            node.DirX = busCfg.WorldRotation.X;
                            node.DirY = busCfg.WorldRotation.Y;
                            node.DirZ = busCfg.WorldRotation.Z;
                            changed = true;
                        }
                    }
                }
                else if (node.DirX == 0 && node.DirY == 0 && node.DirZ == 0)
                {
                    node.DirZ = 1;
                    changed = true;
                }

                if (node.NodeType is 4 or 36 or 50 &&
                    string.IsNullOrWhiteSpace(node.MiningItemId) &&
                    assets.TryResolveMineForPlacement(
                        chapterId,
                        node.MapId,
                        node.PosX,
                        node.PosY,
                        node.PosZ,
                        node.DirX,
                        node.DirZ,
                        node.TemplateId,
                        node.NodeType,
                        out var mine) &&
                    mine is not null)
                {
                    node.MiningItemId = mine.ItemId;
                    changed = true;
                }

                if (EnsureFactoryNodeInteractiveIdentity(player.Factory, chapterId, node, assets, seenIds: seenInteractiveIds))
                    changed = true;
            }

            if (ch.PendingBatches is { Count: > 0 })
            {
                var existingNodeIds = ch.Nodes.Select(n => n.NodeId).ToHashSet();
                var staleRefundKeys = new List<int>();
                foreach (var (slotKey, batch) in ch.PendingBatches)
                {
                    if (slotKey < 0)
                    {
                        var trackedNodeId = (uint)(-slotKey);
                        if (!existingNodeIds.Contains(trackedNodeId))
                            staleRefundKeys.Add(slotKey);
                        continue;
                    }

                    if (batch?.Nodes is null)
                        continue;
                    foreach (var pNode in batch.Nodes)
                    {
                        if (pNode is null)
                            continue;

                        if (assets.TryResolveKnownFcNodeType(pNode.TemplateId, out var pResolvedType) &&
                            pResolvedType > 0 &&
                            pNode.NodeType != pResolvedType)
                        {
                            pNode.NodeType = pResolvedType;
                            changed = true;
                        }

                        if (pNode.NodeType == 2 || AssetManager.IsPresetBusTemplate(pNode.TemplateId))
                        {
                            if (pNode.NodeType != 2)
                            {
                                pNode.NodeType = 2;
                                changed = true;
                            }
                            if (chapterMapId > 0 && pNode.MapId != chapterMapId)
                            {
                                pNode.MapId = chapterMapId;
                                changed = true;
                            }
                        }
                        else if (pNode.DirX == 0 && pNode.DirY == 0 && pNode.DirZ == 0)
                        {
                            pNode.DirZ = 1;
                            changed = true;
                        }

                        if (EnsureFactoryNodeInteractiveIdentity(player.Factory, chapterId, pNode, assets, seenIds: seenInteractiveIds))
                            changed = true;
                    }
                }

                foreach (var staleKey in staleRefundKeys)
                {
                    ch.PendingBatches.Remove(staleKey);
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>
    /// Ensures non-story saves have all 115 non-None <c>Beyond.GEnums.UnlockSystemType</c> IDs
    /// (including GeneralAbility radial wheel tools 58/62/63/64/71/72 and 605).
    /// </summary>
    public static bool EnsureEndgameUnlockedSystems(PlayerSaveData player)
    {
        if (string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase))
            return false;

        var unlockedSys = new HashSet<int>(player.UnlockedSystems);
        var addedAny = false;
        foreach (var sysId in DefaultUnlockedSystems)
        {
            if (unlockedSys.Add(sysId))
                addedAny = true;
        }

        if (addedAny)
            player.UnlockedSystems = unlockedSys.OrderBy(x => x).ToList();

        return addedAny;
    }

    /// <summary>
    /// Idempotently seeds starter bottles (for FluidInteract / WaterGun on map02) and industrial explosives
    /// (for Bomb on the radial wheel) into regional FactoryDepots for endgame saves that have none yet.
    /// Does not modify BagGrids so existing bag-capacity and empty-bag invariants remain intact.
    /// </summary>
    public static bool EnsureEndgameFactoryToolsSeeded(PlayerSaveData player, AssetManager assets)
    {
        if (string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase))
            return false;

        // If the save already owns any starter bottle or bomb in any FactoryDepot or BagGrid, leave it untouched.
        foreach (var (toolId, _) in DefaultEndgameFactoryTools)
        {
            if (player.ItemBag.BagGrids.Values.Any(g => g.Count > 0 && string.Equals(g.Id, toolId, StringComparison.Ordinal)))
                return false;

            foreach (var depot in player.ItemBag.FactoryDepot.Values)
            {
                if (depot.TryGetValue(toolId, out var count) && count > 0)
                    return false;
            }
        }

        var domainIds = assets.Domains.Count > 0
            ? (IEnumerable<string>)assets.Domains.Keys
            : ["domain_1", "domain_2"];

        var seededAny = false;
        foreach (var domainId in domainIds)
        {
            var depot = player.ItemBag.GetOrAddFactoryDepot(domainId);
            foreach (var (toolId, count) in DefaultEndgameFactoryTools)
            {
                if (assets.Extracted.Items.Count > 0 && !assets.Extracted.Items.ContainsKey(toolId))
                    continue;
                if (depot.TryAdd(toolId, count))
                    seededAny = true;
            }
        }

        return seededAny;
    }

    public static void EnsureWalletAndDepotsInitialized(PlayerSaveData player, AssetManager assets)
    {
        if (player.StarterResourcesSeeded)
            return;

        // If an existing save already has wallet/depot entries, treat it as seeded and only reconcile duplicates.
        if (player.Wallet.Count > 0 || player.ItemBag.StackableDepot.Values.Any(d => d.Count > 0))
        {
            player.StarterResourcesSeeded = true;
            return;
        }

        foreach (var (id, amount) in DefaultCoreCurrencies)
        {
            var depot = assets.ResolveCanonicalItemDepot(id);
            if (depot == 0)
                player.Wallet.TryAdd(id, amount);
            else
                player.ItemBag.GetOrAddDepot(depot).TryAdd(id, (int)Math.Clamp(amount, 0L, int.MaxValue));
        }

        foreach (var itemId in assets.SpecialTicketItemIds)
        {
            var depot = assets.ResolveCanonicalItemDepot(itemId);
            if (depot == 0)
                player.Wallet.TryAdd(itemId, 9_999);
            else
                player.ItemBag.GetOrAddDepot(depot).TryAdd(itemId, 9_999);
        }

        // Seed starter growth materials for M1 usability into their single canonical depot.
        foreach (var expId in assets.Extracted.CharExpItems.Keys)
        {
            var depot = assets.ResolveCanonicalItemDepot(expId);
            if (depot > 3)
                player.ItemBag.GetOrAddDepot(depot).TryAdd(expId, 999);
        }
        foreach (var wpnExpId in assets.Extracted.WeaponExpItemsById.Keys)
        {
            var depot = assets.ResolveCanonicalItemDepot(wpnExpId);
            if (depot > 3)
                player.ItemBag.GetOrAddDepot(depot).TryAdd(wpnExpId, 999);
        }

        player.StarterResourcesSeeded = true;
    }

    public static bool ReconcileDuplicateDepots(PlayerSaveData player, AssetManager assets)
    {
        var changed = false;

        // Never allow stackable depots 1..3 (reserved for Weapon/Gem/Equip instances).
        foreach (var reserved in new[] { 1, 2, 3 })
        {
            if (player.ItemBag.StackableDepot.Remove(reserved, out var badDepot) && badDepot.Count > 0)
                changed = true;
        }

        // Consolidate wallet items that were duplicated into stackable depots.
        foreach (var (depotType, items) in player.ItemBag.StackableDepot.ToList())
        {
            foreach (var (itemId, count) in items.ToList())
            {
                var canonical = assets.ResolveCanonicalItemDepot(itemId);
                if (canonical == depotType)
                    continue;

                if (canonical == 0)
                {
                    if (!player.Wallet.TryGetValue(itemId, out var existing) || count > existing)
                        player.Wallet[itemId] = count;
                }
                else
                {
                    var target = player.ItemBag.GetOrAddDepot(canonical);
                    if (!target.TryGetValue(itemId, out var existing) || count > existing)
                        target[itemId] = count;
                }
                items.Remove(itemId);
                changed = true;
            }
        }

        // Remove any non-wallet item that leaked into Wallet when it belongs in a stackable depot.
        foreach (var (itemId, amount) in player.Wallet.ToList())
        {
            var canonical = assets.ResolveCanonicalItemDepot(itemId);
            if (canonical <= 3)
                continue;

            var target = player.ItemBag.GetOrAddDepot(canonical);
            var clamped = (int)Math.Clamp(amount, 0L, int.MaxValue);
            if (!target.TryGetValue(itemId, out var existing) || clamped > existing)
                target[itemId] = clamped;
            player.Wallet.Remove(itemId);
            changed = true;
        }

        return changed;
    }

    public static bool MigrateLegacyShopGroups(PlayerSaveData player, AssetManager assets)
    {
        var domainChannels = player.Shop.DomainChannels;
        if (domainChannels is null || domainChannels.Count == 0 || assets.Extracted.ShopGroupDomains.Count == 0)
            return false;

        var changed = false;
        foreach (var (legacyKey, channels) in domainChannels.ToList())
        {
            if (assets.Extracted.ShopGroupDomains.ContainsKey(legacyKey))
                continue;

            if (assets.Extracted.ShopDomainIdToGroupId.TryGetValue(legacyKey, out var mappedGroupId) &&
                assets.Extracted.ShopGroupDomains.TryGetValue(mappedGroupId, out var entry))
            {
                if (!domainChannels.TryGetValue(mappedGroupId, out var target))
                {
                    target = new Dictionary<string, int>(StringComparer.Ordinal);
                    domainChannels[mappedGroupId] = target;
                }
                var allowed = new HashSet<string>(entry.ChannelPartnerList ?? [], StringComparer.Ordinal);
                foreach (var (chId, lv) in channels)
                {
                    if ((allowed.Count == 0 || allowed.Contains(chId)) && lv > 0)
                    {
                        if (!target.TryGetValue(chId, out var curLv) || lv > curLv)
                            target[chId] = lv;
                    }
                }
                domainChannels.Remove(legacyKey);
                changed = true;
            }
        }
        return changed;
    }

    public static bool EnsureCanonicalBattlePass(PlayerSaveData player, AssetManager assets)
    {
        var bp = player.BattlePass;
        var changed = false;
        var latestSeason = assets.Extracted.GetLatestBpSeasonId();

        if (string.IsNullOrWhiteSpace(bp.SeasonId) ||
            string.Equals(bp.SeasonId, "bp_season_1", StringComparison.Ordinal) ||
            (assets.Extracted.BattlePassSeasons.Count > 0 && !assets.Extracted.BattlePassSeasons.ContainsKey(bp.SeasonId)))
        {
            bp.SeasonId = latestSeason;
            changed = true;
        }

        if (assets.Extracted.BattlePassTasks.Count > 0)
        {
            foreach (var badTask in bp.TaskStates.Keys
                         .Where(id => !assets.Extracted.BattlePassTasks.ContainsKey(id))
                         .ToList())
            {
                bp.TaskStates.Remove(badTask);
                changed = true;
            }

            if (bp.TaskStates.Count == 0)
            {
                foreach (var taskId in assets.Extracted.GetDefaultBpTaskIds(bp.SeasonId).Take(2))
                {
                    bp.TaskStates[taskId] = 2; // HasCompleted so default accounts can claim immediately
                    changed = true;
                }
            }
        }

        return changed;
    }

    public static void EnsureNewSystemDefaults(PlayerSaveData player, AssetManager assets)
    {
        player.Spaceship ??= new PlayerSpaceshipData();
        player.Spaceship.Rooms ??= [];
        player.Spaceship.DemolishedRoomIds ??= new HashSet<string>(StringComparer.Ordinal);
        player.Spaceship.Chars ??= [];
        player.Spaceship.BlackboardKvs ??= [];
        player.Spaceship.ShowcaseInfo ??= [];
        player.Spaceship.Assist ??= new SpaceshipAssistRecord();
        player.Spaceship.GuestRoom ??= new SpaceshipGuestRoomRecord();
        player.Spaceship.GuestRoom.UnlockedMusicItems ??= [];
        player.Spaceship.Expedition ??= new SpaceshipExpeditionRecord();
        player.Spaceship.Expedition.Regions ??= [];
        player.Bitset ??= [];
        player.Dungeon ??= new PlayerDungeonData();
        player.Dungeon.Records ??= [];
        foreach (var rec in player.Dungeon.Records.Values)
        {
            rec.RewardedIds ??= [];
            rec.ParkourCollected ??= [];
        }
        player.Dungeon.ContingencySelectTags ??= [];
        player.Dungeon.SeasonTowerAchieves ??= [];
        player.Dungeon.ActiveFocusModeId ??= "";
        player.Dungeon.TimeFreezeReasons ??= [];
        player.Dungeon.RacingRecords ??= [];
        foreach (var rec in player.Dungeon.RacingRecords.Values)
            rec.ReceivedMilestones ??= [];
        player.WorldPois ??= new PlayerWorldPoisData();
        player.WorldPois.KiteStations ??= [];
        player.WorldPois.DomainDepots ??= [];
        player.WorldPois.RecycleBins ??= [];
        player.WorldPois.WorldEnergyGroups ??= [];
        player.WorldPois.Settlements ??= [];
        player.WorldPois.DomainDevExps ??= [];
        player.WorldPois.DomainDevRewardedLevels ??= [];
        player.WorldPois.DomainDevReadVersions ??= [];
        player.WorldPois.LevelScriptStates ??= [];
        player.WorldPois.InteractiveMetas ??= [];
        player.WorldPois.LastSafeZonePos ??= [];
        player.WorldPois.LastSafeZoneRot ??= [];
        player.WorldPois.TriggerVolumeCounts ??= [];
        player.WorldPois.SubmittedItems ??= [];
        player.WorldPois.NpcMetas ??= [];
        player.WorldPois.TouchedDungeonEntrances ??= [];
        player.Factory ??= new PlayerFactoryData();
        player.Factory.TransportRoutes ??= [];
        player.Factory.SoilMgrs ??= [];
        player.Factory.SewageTreatPlantLevels ??= [];
        player.Factory.Wonder ??= new FactoryWonderRecord();
        player.Factory.Wonder.RepeatedRewardCnt ??= [];
        player.Factory.Wonder.Inventory ??= [];
        player.Factory.ObtainedDecorateIds ??= [];
        player.Factory.Decorates ??= [];
        player.Factory.PurchasedPanelStoreGoods ??= [];
        player.Factory.BusFreeLimits ??= [];
        player.Factory.Blueprints ??= [];
        player.Factory.ShareCodeToBpUid ??= [];
        player.CharBag ??= new PlayerCharBagData();
        player.CharBag.TeamRecords ??= [];
        player.CharBag.CharCultivatePlans ??= [];
        player.CharBag.CharPriorityList ??= [];
        if (player.CharBag.Teams is not null)
        {
            foreach (var team in player.CharBag.Teams)
                team.ComboSkillOrder ??= [];
        }
        foreach (var team in player.CharBag.TeamRecords.Values)
            team.ComboSkillOrder ??= [];
        player.ItemBag ??= new PlayerItemBagData();
        player.ItemBag.LostAndFoundItems ??= [];
        player.ItemBag.ConfirmedExpireRecordIds ??= [];
        player.Shop ??= new PlayerShopData();
        player.Shop.DomainChannels ??= [];
        player.Shop.PurchasedPeriods ??= [];
        player.Shop.DomainPositions ??= [];
        player.Adventure ??= new PlayerAdventureData();
        player.Adventure.DailyActivationGatheredRewardIds ??= [];
        player.Adventure.ClaimedBookStageRewards ??= [];
        player.Adventure.Tasks ??= [];
        player.Dungeon.SeasonTowerRecords ??= [];
        player.Factory.UnlockedBusLines ??= [];
        player.Mail ??= new PlayerMailData();
        player.Mail.Mails ??= [];
        player.RedDot ??= new PlayerRedDotData();
        player.BattlePass ??= new PlayerBattlePassData();
        player.BattlePass.Tracks ??= [];
        player.BattlePass.TaskStates ??= [];
        player.ProfileExtras ??= new PlayerProfileExtrasData();
        player.ProfileExtras.AchieveDisplay ??= [];
        player.ProfileExtras.AchieveDisplayDepot ??= [];
        player.ProfileExtras.CheckInRewardDays ??= [];
        player.ProfileExtras.CalendarCheckInCounts ??= [];
        player.ProfileExtras.CalendarCheckInLastDay ??= [];
        player.ProfileExtras.ActivityTakenMilestones ??= [];
        if (player.ProfileExtras.UserAvatarId == 0)
            player.ProfileExtras.UserAvatarId = 7;
        if (player.ProfileExtras.UserAvatarFrameId == 0)
            player.ProfileExtras.UserAvatarFrameId = 3;
        if (player.ProfileExtras.BusinessCardTopicId == 0)
            player.ProfileExtras.BusinessCardTopicId = 11;
        player.ProfileExtras.Signature ??= "";
        player.ProfileExtras.DisplayCharObjIds ??= [];
        player.ProfileExtras.ClientSettingBase64 ??= "";
        player.ProfileExtras.Stats ??= [];
        player.ProfileExtras.StatEntries ??= [];
        player.ProfileExtras.CompletedMiniGames ??= [];
        player.ProfileExtras.LatestUnlockWikis ??= [];
        player.ProfileExtras.SnsChats ??= [];
        foreach (var chat in player.ProfileExtras.SnsChats.Values)
        {
            chat.Dialogs ??= [];
            foreach (var dlg in chat.Dialogs.Values)
                dlg.SelectedOptions ??= [];
        }
        player.ProfileExtras.MonthlyCardRecords ??= [];
        player.ProfileExtras.SkippedChapters ??= [];
        player.ProfileExtras.NewMissionTagsDone ??= [];

        player.Ranch ??= new PlayerRanchData();
        player.Ranch.Stables ??= [];
        player.Ranch.AutoFeedId ??= "";

        player.GameplayModes ??= new PlayerGameplayModesData();
        player.GameplayModes.ShootingRange ??= new ShootingRangeData();
        player.GameplayModes.ShootingRange.ChipConfig ??= [];
        player.GameplayModes.ShootingRange.PassedSimulateTrain ??= [];
        player.GameplayModes.WeekRaid ??= new WeekRaidData();
        player.GameplayModes.WeekRaid.GameId ??= "";
        player.GameplayModes.WeekRaid.ReceivedBpNodeIds ??= [];
        player.GameplayModes.WeekRaid.UnlockTechIds ??= [];
        player.GameplayModes.WeekRaid.UnlockPictorialIds ??= [];
        player.GameplayModes.WeekRaid.ClaimedPictorialIds ??= [];
        player.GameplayModes.WeekRaid.ScheduledMissions ??= [];
        player.GameplayModes.WeekRaid.RandomMissions ??= [];
        player.GameplayModes.WeekRaid.PinMissionId ??= "";
        player.GameplayModes.WeekRaid.ReadVersion ??= "";
        player.GameplayModes.WeekRaid.TriggeredRegions ??= [];
        player.GameplayModes.GamblingBattle ??= new GamblingBattleData();
        player.GameplayModes.GamblingBattle.CardPoolId ??= "";
        player.GameplayModes.GamblingBattle.HandCards ??= [];
        player.GameplayModes.GamblingDungeon ??= new GamblingDungeonData();
        player.GameplayModes.GamblingDungeon.HandCards ??= [];
        player.GameplayModes.GamblingDungeon.CardPoolId ??= "";
        player.GameplayModes.Activities ??= new PlayerActivitiesData();
        player.GameplayModes.Activities.BaseMultiStageClaimed ??= [];
        player.GameplayModes.Activities.ConditionalMultiStageClaimed ??= [];
        player.GameplayModes.Activities.CharTrialClaimed ??= [];
        player.GameplayModes.Activities.WeeklyTaskClaimed ??= [];
        player.GameplayModes.Activities.WeeklyMilestoneClaimed ??= [];
        player.GameplayModes.Activities.TaskGained ??= [];
        player.GameplayModes.Activities.TaskMilestoneClaimed ??= [];
        player.GameplayModes.Activities.LotteryDrawCounts ??= [];
        player.GameplayModes.Activities.RacingMilestonesClaimed ??= [];
        player.GameplayModes.Activities.ActivityTeams ??= [];
        foreach (var team in player.GameplayModes.Activities.ActivityTeams.Values)
        {
            team.CharObjIds ??= [];
            team.ComboSkillOrder ??= [];
            team.PresetTeamId ??= "";
        }
        player.GameplayModes.Activities.ReflowOneTimeClaimed ??= [];
        player.GameplayModes.Activities.CompletedQuestionnaires ??= [];
        player.GameplayModes.Activities.ReadPushes ??= [];
        player.GameplayModes.Activities.ReadNotifies ??= [];

        player.InnManagement ??= new PlayerInnManagementData();
        if (player.InnManagement.Level <= 0)
            player.InnManagement.Level = 1;
        if (player.InnManagement.CustomerVolume <= 0)
            player.InnManagement.CustomerVolume = 100;
        if (player.InnManagement.MilestoneLevel <= 0)
            player.InnManagement.MilestoneLevel = 1;
        player.InnManagement.StarRecords ??= [];
        player.InnManagement.HistoryMaxScores ??= [];
        player.InnManagement.ClaimedMilestoneLevels ??= [];
        player.InnManagement.MilestoneTasks ??= [];
        player.InnManagement.CurrentSettingBase64 ??= "";
        player.InnManagement.TopicSettingsBase64 ??= [];
        if (player.InnManagement.ActiveGame is not null)
        {
            player.InnManagement.ActiveGame.StageId ??= "";
            if (player.InnManagement.ActiveGame.NextOrderId <= 0)
                player.InnManagement.ActiveGame.NextOrderId = 1;
            player.InnManagement.ActiveGame.Orders ??= [];
            player.InnManagement.ActiveGame.TrayDishes ??= [];
            player.InnManagement.ActiveGame.Desks ??= [];
            foreach (var desk in player.InnManagement.ActiveGame.Desks)
                desk.OrderIds ??= [];
        }

        player.Base ??= new PlayerBaseData();
        if (string.IsNullOrWhiteSpace(player.Base.ShortId) && player.Base.RoleId > 0)
            player.Base.ShortId = player.Base.RoleId.ToString();

        player.Social ??= new PlayerSocialData();
        player.Social.Friends ??= [];
        foreach (var entry in player.Social.Friends.Values)
            entry.RemarkName ??= "";
        player.Social.IncomingRequests ??= [];
        foreach (var req in player.Social.IncomingRequests)
        {
            req.ApplyPhaseId ??= "";
            req.ApplyPanelId ??= "";
            req.SocialBuildingTemplateId ??= "";
        }
        player.Social.OutgoingRequests ??= [];
        player.Social.BlackList ??= [];
        player.Social.ChatThreads ??= [];
        foreach (var thread in player.Social.ChatThreads.Values)
        {
            thread.Messages ??= [];
            foreach (var msg in thread.Messages)
            {
                msg.ChapterId ??= "";
                msg.Pos ??= [];
                msg.SharedCode ??= "";
                msg.RoomShareCode ??= "";
                msg.RoomStrId ??= "";
            }
        }
        player.Social.CardGameCharTemplateId ??= "";
        player.Social.NewbieGuideDoneGameIds ??= [];

        var isStory = string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase);
        if (!isStory)
        {
            MergeBitset(player.Bitset, BitsetUserAvatar, GetStrIdNumValues(assets, "user_avatar_id"));
            MergeBitset(player.Bitset, BitsetUserAvatarFrame, GetStrIdNumValues(assets, "user_avatar_frame_id"));
            MergeBitset(player.Bitset, BitsetBusinessCardTopic, GetStrIdNumValues(assets, "business_card_topic_id"));

            player.GameplayModes.ShootingRange.Level = Math.Max(player.GameplayModes.ShootingRange.Level, 4);
            player.GameplayModes.GamblingBattle.Level = Math.Max(player.GameplayModes.GamblingBattle.Level, 4);
            player.InnManagement.Level = Math.Max(player.InnManagement.Level, 4);

            if (player.Ranch.Stables.Count == 0)
            {
                player.Ranch.Stables["stable_1"] = new RanchStableRecord
                {
                    StableId = "stable_1",
                    Unlocked = true
                };
            }
        }
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var spConst = assets.Extracted.SpaceshipConst;

        // Spaceship rooms
        player.Spaceship.Rooms.TryAdd("control_center", new SpaceshipRoomRecord
        {
            RoomId = "control_center",
            RoomType = 0,
            Level = isStory ? 1 : 5,
            SerialNum = 1
        });

        if (!isStory)
        {
            if (!player.Spaceship.DemolishedRoomIds.Contains("room_a_1"))
            {
                player.Spaceship.Rooms.TryAdd("room_a_1", new SpaceshipRoomRecord
                {
                    RoomId = "room_a_1",
                    RoomType = 1,
                    Level = 3,
                    SerialNum = 1
                });
            }

            if (!player.Spaceship.DemolishedRoomIds.Contains("room_b_1"))
            {
                if (!player.Spaceship.Rooms.TryGetValue("room_b_1", out var growCabin))
                {
                    growCabin = new SpaceshipRoomRecord
                    {
                        RoomId = "room_b_1",
                        RoomType = 2,
                        Level = 3,
                        SerialNum = 1
                    };
                    player.Spaceship.Rooms["room_b_1"] = growCabin;
                }

                if (growCabin.GrowBoxes.Count == 0)
                {
                    var boxCount = Math.Max(1, spConst.GrowCabinBoxCount);
                    for (var boxId = 1; boxId <= boxCount; boxId++)
                    {
                        growCabin.GrowBoxes.Add(new SpaceshipGrowBoxRecord { BoxId = boxId });
                    }
                }
            }

            player.Spaceship.Rooms.TryAdd("guest_room", new SpaceshipRoomRecord
            {
                RoomId = "guest_room",
                RoomType = 3,
                Level = 1,
                SerialNum = 1
            });

            player.Spaceship.Rooms.TryAdd("guest_room_clue_extension", new SpaceshipRoomRecord
            {
                RoomId = "guest_room_clue_extension",
                RoomType = 5,
                Level = 3,
                SerialNum = 1
            });
        }

        // Guest room default music
        var defaultMusic = string.IsNullOrWhiteSpace(spConst.MusicPlayerDefaultMusic)
            ? "item_music_fac_dijiang"
            : spConst.MusicPlayerDefaultMusic;
        if (string.IsNullOrWhiteSpace(player.Spaceship.GuestRoom.CurMusicItem))
            player.Spaceship.GuestRoom.CurMusicItem = defaultMusic;
        if (!player.Spaceship.GuestRoom.UnlockedMusicItems.Contains(defaultMusic, StringComparer.Ordinal))
            player.Spaceship.GuestRoom.UnlockedMusicItems.Add(defaultMusic);

        // Spaceship character entries
        foreach (var ch in player.CharBag.Chars)
        {
            if (!assets.CharNumToStr.TryGetValue(ch.TemplateId, out var charIdStr) ||
                string.IsNullOrWhiteSpace(charIdStr))
            {
                continue;
            }

            player.Spaceship.Chars.TryAdd(charIdStr, new SpaceshipCharRecord
            {
                CharId = charIdStr,
                PhysicalStrength = spConst.MaxPhysicalStrength,
                Favorability = spConst.MaxFavorability
            });
        }

        // Spaceship expedition default regions & starter available expeditions
        var exp = player.Spaceship.Expedition;
        foreach (var regionId in (ReadOnlySpan<string>)["domain_1", "domain_2"])
        {
            if (!exp.Regions.TryGetValue(regionId, out var region))
            {
                region = new SpaceshipExpeditionRegionRecord
                {
                    RegionId = regionId,
                    Status = 1,
                    Level = 1
                };
                exp.Regions[regionId] = region;
            }

            if (region.Expeditions.Count == 0)
            {
                for (var i = 1; i <= 2; i++)
                {
                    if (exp.NextExpeditionInstId == 0)
                        exp.NextExpeditionInstId = 1;
                    region.Expeditions.Add(new SpaceshipExpeditionItemRecord
                    {
                        InstanceId = exp.NextExpeditionInstId++,
                        ExpeditionId = $"exp_{regionId}_{i}",
                        Status = 0,
                        ExpireTime = nowSec + 86400L * 3
                    });
                }
            }
        }

        // World POIs
        if (player.WorldPois.KiteStations.Count == 0 && !isStory)
        {
            foreach (var ksId in assets.Extracted.KiteStationLevels.Keys)
            {
                player.WorldPois.KiteStations[ksId] = new KiteStationRecord
                {
                    KiteStationId = ksId,
                    CurLevel = 4,
                    UnlockTms = nowSec
                };
            }
        }

        foreach (var rec in player.WorldPois.KiteStations.Values)
            rec.UnlockTms = Endfield.Server.Game.Systems.WorldPoiAndExplorationHandlers.NormalizeUnixSeconds(rec.UnlockTms);

        if (player.WorldPois.DomainDepots.Count == 0 && !isStory)
        {
            foreach (var ddId in assets.Extracted.DomainDepots.Keys)
            {
                player.WorldPois.DomainDepots[ddId] = new DomainDepotRecord
                {
                    DomainDepotId = ddId,
                    Level = 4,
                    CanPackage = true
                };
            }
        }

        if (player.WorldPois.RecycleBins.Count == 0)
        {
            foreach (var rbId in assets.Extracted.RecycleBins.Keys)
            {
                player.WorldPois.RecycleBins[rbId] = new RecycleBinRecord
                {
                    RecycleBinId = rbId,
                    Lv = isStory ? 1 : 4,
                    LastCollectTime = 0
                };
            }
        }

        if (player.WorldPois.Settlements.Count == 0)
        {
            foreach (var settlementId in assets.Extracted.Settlements.Keys)
            {
                player.WorldPois.Settlements[settlementId] = new SettlementRecord
                {
                    SettlementId = settlementId,
                    Level = isStory ? 1 : 4,
                    UnlockTs = nowSec,
                    RemainMoney = 999_999
                };
            }
        }

        if (player.WorldPois.WorldEnergyGroups.Count == 0)
        {
            foreach (var groupId in assets.Extracted.WorldEnergyPointGroups.Keys)
            {
                player.WorldPois.WorldEnergyGroups[groupId] = new WorldEnergyGroupRecord
                {
                    GameGroupId = groupId
                };
            }
        }

        foreach (var domainId in assets.Domains.Keys)
        {
            player.WorldPois.DomainDevRewardedLevels.TryAdd(domainId, 0UL);
        }

        // Factory AIC advanced defaults
        if (player.Factory.SoilMgrs.Count == 0)
        {
            foreach (var soilMgrId in assets.Extracted.SoilMgrs.Keys)
            {
                player.Factory.SoilMgrs[soilMgrId] = new FactorySoilMgrRecord
                {
                    Id = soilMgrId,
                    Level = isStory ? 1u : 4u
                };
            }
        }

        if (player.Factory.SewageTreatPlantLevels.Count == 0 && !isStory)
        {
            foreach (var (plantId, plant) in assets.Extracted.FactorySewageTreatPlants)
            {
                var maxLv = plant.LevelList is { Count: > 0 }
                    ? plant.LevelList.Max(l => l.Level)
                    : 0;
                player.Factory.SewageTreatPlantLevels[plantId] = Math.Max(4, maxLv);
            }
        }

        if (!isStory && player.Factory.Wonder.Stage == 0 && player.Factory.Wonder.ClaimedRewards == 0)
        {
            player.Factory.Wonder.Stage = 4;
        }

        // Domain shop channels
        if (player.Shop.DomainChannels.Count == 0)
        {
            foreach (var (shopGroupId, entry) in assets.Extracted.ShopGroupDomains)
            {
                var channels = new Dictionary<string, int>(StringComparer.Ordinal);
                if (entry.ChannelPartnerList is not null)
                {
                    foreach (var channelId in entry.ChannelPartnerList)
                    {
                        if (!string.IsNullOrWhiteSpace(channelId))
                            channels[channelId] = 1;
                    }
                }
                player.Shop.DomainChannels[shopGroupId] = channels;
            }
        }

        // Adventure tasks (seed first 3 daily + first 1 book stage task as claimable)
        if (player.Adventure.Tasks.Count == 0 && assets.Extracted.AdventureTasks.Count > 0)
        {
            foreach (var task in assets.Extracted.AdventureTasks.Values
                         .Where(t => t.TaskType == 1)
                         .OrderBy(t => t.TaskId, StringComparer.Ordinal)
                         .Take(3))
            {
                player.Adventure.Tasks[task.TaskId] = new AdventureTaskRecord
                {
                    TaskId = task.TaskId,
                    Progress = 1,
                    State = 1
                };
            }

            foreach (var task in assets.Extracted.AdventureTasks.Values
                         .Where(t => t.TaskType == 2)
                         .OrderBy(t => t.TaskId, StringComparer.Ordinal)
                         .Take(1))
            {
                player.Adventure.Tasks[task.TaskId] = new AdventureTaskRecord
                {
                    TaskId = task.TaskId,
                    Progress = 1,
                    State = 1
                };
            }
        }

        // BattlePass defaults
        if (player.BattlePass.Tracks.Count == 0)
        {
            player.BattlePass.Tracks["bp_track_free"] = new BattlePassTrackRecord
            {
                TrackId = "bp_track_free",
                ActiveType = 0
            };
            player.BattlePass.Tracks["bp_track_originium"] = new BattlePassTrackRecord
            {
                TrackId = "bp_track_originium",
                ActiveType = 0
            };
        }

        if (player.BattlePass.TaskStates.Count == 0)
        {
            var seasonId = assets.Extracted.GetLatestBpSeasonId();
            player.BattlePass.SeasonId = seasonId;
            var defaultTasks = assets.Extracted.GetDefaultBpTaskIds(seasonId);
            foreach (var taskId in defaultTasks.Take(2))
                player.BattlePass.TaskStates[taskId] = 2;
        }

        // Starter welcome mail (only once; deleting all mails won't re-seed because NextMailId > 1)
        if (player.Mail.NextMailId == 1 && player.Mail.Mails.Count == 0)
        {
            player.Mail.Mails.Add(new MailRecord
            {
                MailId = 1,
                MailType = 0,
                MailSubType = 0,
                Title = "欢迎来到 ArknightsEndifieldCS",
                Content = "感谢体验 ArknightsEndifieldCS 本地服务端！附件为初始补给。",
                SenderName = "Endfield CS",
                SendTime = nowSec,
                ExpireTime = nowSec + 86400L * 365,
                Attachments =
                [
                    new MailAttachmentRecord { ItemId = "item_gold", Count = 10000 }
                ]
            });
            player.Mail.NextMailId = 2;
        }
    }

    private static PlayerMissionData BuildDefaultMissionData(AssetManager assets)
    {
        var data = new PlayerMissionData();
        foreach (var (missionId, mission) in assets.SyncAllMissionMessage.Missions)
        {
            data.Missions[missionId] = new MissionRecord
            {
                MissionId = missionId,
                State = mission.MissionState,
                SucceedId = mission.SucceedId
            };
        }
        return data;
    }

    private static PlayerFactoryData BuildDefaultFactoryData(AssetManager assets)
    {
        var fac = new PlayerFactoryData { CurrentChapterId = assets.ResolveDomainForLevel(DefaultLevel) };
        foreach (var chapterId in assets.Domains.Keys)
        {
            fac.GetOrAddChapter(chapterId);
        }

        foreach (var (techId, node) in assets.Extracted.FacSttNodes)
        {
            if (node.AlreadyUnlock)
                fac.UnlockedTechNodes.Add(techId);
        }

        foreach (var (fid, formula) in assets.Extracted.FactoryManualCrafts)
        {
            if (formula.DefaultUnlock)
            {
                fac.UnlockedFormulas.Add(fid);
                fac.VisibleFormulas.Add(fid);
            }
        }

        foreach (var (fid, formula) in assets.Extracted.FactoryHubCrafts)
        {
            if (formula.DefaultUnlock && !fac.UnlockedFormulas.Contains(fid))
            {
                fac.UnlockedFormulas.Add(fid);
                fac.VisibleFormulas.Add(fid);
            }
        }

        return fac;
    }

    private static Dictionary<int, List<int>> BuildDefaultBitset(AssetManager assets)
    {
        var bitset = new Dictionary<int, List<int>>();

        var levelIds = assets.LevelsByStrId.Values
            .Where(l => l.IdNum >= 0)
            .Select(l => l.IdNum)
            .ToList();
        MergeBitset(bitset, BitsetLevelHaveBeen, levelIds);
        MergeBitset(bitset, BitsetLevelMapFirstView, levelIds);
        MergeBitset(bitset, BitsetReadLevel, levelIds);

        var interactiveIds = new List<int>();
        foreach (var shortEntry in assets.ShortEntityIds.Values)
        {
            foreach (var id in shortEntry.Ids.Values)
            {
                if (id <= int.MaxValue)
                    interactiveIds.Add((int)id);
            }
        }
        MergeBitset(bitset, BitsetInteractiveActive, interactiveIds);

        var mistIds = new List<int>(assets.Extracted.AllMistRegionIds.Count + assets.AllMapMarks.Count);
        foreach (var mistId in assets.Extracted.AllMistRegionIds)
        {
            if (mistId >= 0)
                mistIds.Add(mistId);
        }
        foreach (var mark in assets.AllMapMarks)
        {
            if (mark.BasicData.MistMap <= int.MaxValue)
                mistIds.Add((int)mark.BasicData.MistMap);
        }
        MergeBitset(bitset, BitsetMistMapUnlocked, mistIds);
        MergeBitset(bitset, BitsetMistMapMvWatched, mistIds);

        return bitset;
    }

    private static IEnumerable<int> GetStrIdNumValues(
        AssetManager assets,
        string category,
        params int[] fallback)
    {
        if (assets.StrIdNumCategories.TryGetValue(category, out var dict) && dict.Count > 0)
            return dict.Values;
        return fallback;
    }

    private static void MergeBitset(Dictionary<int, List<int>> bitset, int bitsetType, IEnumerable<int> bits)
    {
        HashSet<int> set = bitset.TryGetValue(bitsetType, out var existing)
            ? new HashSet<int>(existing.Where(b => b >= 0))
            : [];

        foreach (var bit in bits)
        {
            if (bit >= 0)
                set.Add(bit);
        }

        if (set.Count > 0)
            bitset[bitsetType] = set.OrderBy(x => x).ToList();
    }

    private static bool MergeBitsetChanged(Dictionary<int, List<int>> bitset, int bitsetType, IEnumerable<int> bits)
    {
        HashSet<int> set = bitset.TryGetValue(bitsetType, out var existing)
            ? new HashSet<int>(existing.Where(b => b >= 0))
            : [];

        var added = false;
        foreach (var bit in bits)
        {
            if (bit >= 0 && set.Add(bit))
                added = true;
        }

        if (added)
            bitset[bitsetType] = set.OrderBy(x => x).ToList();

        return added;
    }

    /// <summary>
    /// Synchronizes overworld touched dungeon entrances into <c>BitsetType.DungeonEntranceTouched (27)</c>,
    /// ensures endgame saves unlock all <c>dungeon_series_id</c> entries in bitset 24, and migrates
    /// legacy second-based <see cref="DungeonClearRecord.BestPassTime"/> records to milliseconds.
    /// </summary>
    public static bool EnsureDungeonBitsetsAndRecordsMigrated(PlayerSaveData player, AssetManager assets)
    {
        var changed = false;
        player.Bitset ??= [];

        if (!string.Equals(player.Preset, "story", StringComparison.OrdinalIgnoreCase))
        {
            var allSeriesIds = GetStrIdNumValues(assets, "dungeon_series_id");
            if (MergeBitsetChanged(player.Bitset, BitsetUnlockServerDungeonSeries, allSeriesIds))
                changed = true;
        }

        if (player.WorldPois?.TouchedDungeonEntrances is { Count: > 0 } touchedSeries &&
            assets.StrIdNumCategories.TryGetValue("dungeon_series_id", out var seriesMap))
        {
            var touchedBits = new List<int>(touchedSeries.Count);
            foreach (var seriesId in touchedSeries)
            {
                if (!string.IsNullOrWhiteSpace(seriesId) &&
                    seriesMap.TryGetValue(seriesId, out var numId) &&
                    numId >= 0)
                {
                    touchedBits.Add(numId);
                }
            }

            if (touchedBits.Count > 0 && MergeBitsetChanged(player.Bitset, BitsetDungeonEntranceTouched, touchedBits))
                changed = true;
        }

        if (player.Dungeon?.Records is { Count: > 0 } records)
        {
            foreach (var rec in records.Values)
            {
                rec.RewardedIds ??= [];

                // Legacy saves stored BestPassTime in seconds (1..999); Endfield's client expects milliseconds (m_passTimeMs).
                if (rec.IsPass && rec.BestPassTime > 0 && rec.BestPassTime < 1_000)
                {
                    rec.BestPassTime *= 1_000;
                    changed = true;
                }

                if (rec.IsPass && rec.BestPassTime > 0 && rec.BestPassTs <= 0 && rec.LastEnterTs > 0)
                {
                    rec.BestPassTs = rec.LastEnterTs;
                    changed = true;
                }

                if (rec.OnceRewardGot && !rec.RewardedIds.Contains(DungeonRewardTypeFirstPass))
                {
                    rec.RewardedIds.Add(DungeonRewardTypeFirstPass);
                    rec.RewardedIds.Sort();
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static void UnionStrings(List<string> target, IEnumerable<string> additions)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var merged = new List<string>(target.Count);
        foreach (var item in target)
        {
            if (!string.IsNullOrEmpty(item) && seen.Add(item))
                merged.Add(item);
        }
        foreach (var item in additions)
        {
            if (!string.IsNullOrEmpty(item) && seen.Add(item))
                merged.Add(item);
        }
        target.Clear();
        target.AddRange(merged);
    }

    private static PlayerSceneData BuildDefaultScene(AssetManager assets)
    {
        var levelId = assets.LevelsByStrId.TryGetValue(DefaultLevel, out var cfg)
            ? cfg.IdNum
            : assets.LevelsByNumId.Keys.FirstOrDefault();

        return new PlayerSceneData
        {
            LevelId = levelId,
            Position = [.. DefaultPosition],
            Rotation = [0f, 0f, 0f]
        };
    }

    private static void PopulateDefaultCharsAndTeams(PlayerSaveData player, AssetManager assets)
    {
        var gachaCfg = assets.GachaConfig;
        var starterList = gachaCfg.StarterCharIds.Count > 0
            ? (IReadOnlyList<string>)gachaCfg.StarterCharIds
            : DefaultStarterTeam;
        var starterSet = new HashSet<string>(starterList, StringComparer.Ordinal);

        const uint defaultLevel = 90;
        var breakStage = assets.BreakStageForLevel(defaultLevel);

        foreach (var (charIdStr, charData) in assets.Characters)
        {
            if (IsNonCanonicalEndmin(charIdStr))
                continue;
            if (!assets.CharStrToNum.TryGetValue(charIdStr, out var charIdNum))
                continue;
            if (!assets.CharSkillMap.TryGetValue(charIdStr, out var skills))
                continue;
            if (!gachaCfg.UnlockAllChars && !starterSet.Contains(charIdStr))
                continue;

            var weaponTemplateId = assets.ResolveDefaultWeaponTemplateId(charIdStr);
            if (weaponTemplateId == 0)
                continue;

            var weapon = player.ItemBag.AddWeapon(weaponTemplateId, defaultLevel, breakStage);

            double hp = 100.0;
            float sp = 100.0f;
            if (defaultLevel - 1 < charData.Attributes.Count)
            {
                foreach (var attr in charData.Attributes[(int)defaultLevel - 1].Attribute.Attrs)
                {
                    if (attr.AttrType == EndfieldConstants.AttrMaxHp) hp = attr.AttrValue;
                    else if (attr.AttrType == EndfieldConstants.AttrMaxUltimateSp) sp = (float)attr.AttrValue;
                }
            }

            var skillLevels = new Dictionary<string, int>(StringComparer.Ordinal);
            var defaultSkillLv = (int)Math.Min(3 + breakStage * 3, 12);
            foreach (var s in skills.AllSkills)
                skillLevels[s] = defaultSkillLv;

            player.CharBag.AddChar(new CharRecord
            {
                TemplateId = charIdNum,
                Level = (int)defaultLevel,
                Exp = 0,
                IsDead = false,
                Hp = hp,
                UltimateSp = sp,
                WeaponInstId = weapon.InstId,
                OwnTime = 0,
                EquipMedicineId = 0,
                PotentialLevel = 5,
                Talents = new CharTalentsRecord
                {
                    CharBreak = breakStage,
                    Attr = breakStage,
                    PassiveSkill = breakStage,
                    FactorySkill = breakStage
                },
                SkillLevels = skillLevels
            });
        }

        var team1Chars = new List<ulong>();
        foreach (var starterIdStr in starterList)
        {
            if (team1Chars.Count >= TeamRecord.MaxSlots) break;
            if (!assets.CharStrToNum.TryGetValue(starterIdStr, out var idNum)) continue;
            var ch = player.CharBag.FindByTemplateId(idNum);
            if (ch is null) continue;
            team1Chars.Add(ch.ObjId);
        }

        if (team1Chars.Count == 0 && player.CharBag.Chars.Count > 0)
            team1Chars.Add(player.CharBag.Chars[0].ObjId);

        var defaultLeader = team1Chars.FirstOrDefault();
        player.CharBag.Teams.Add(new TeamRecord
        {
            Name = "Team 1",
            CharObjIds = team1Chars,
            LeaderObjId = defaultLeader
        });

        for (var n = 2; n <= PlayerCharBagData.DefaultTeamCount; n++)
        {
            player.CharBag.Teams.Add(new TeamRecord
            {
                Name = $"Team {n}",
                CharObjIds = [],
                LeaderObjId = defaultLeader
            });
        }

        player.CharBag.CurrTeamIndex = 0;
    }

    public static bool EnsureCanonicalEndmin(PlayerSaveData player, AssetManager assets)
    {
        if (!assets.CharStrToNum.TryGetValue(EndminVirtualCharId, out var virtualId))
            return false;

        assets.CharStrToNum.TryGetValue(EndminMaleCharId, out var maleId);
        assets.CharStrToNum.TryGetValue(EndminFemaleCharId, out var femaleId);

        var changed = false;
        var matches = player.CharBag.Chars
            .Where(c => c.TemplateId == virtualId ||
                        (maleId != 0 && c.TemplateId == maleId) ||
                        (femaleId != 0 && c.TemplateId == femaleId))
            .ToList();

        if (matches.Count > 0)
        {
            var canonical = matches.FirstOrDefault(c => c.TemplateId == virtualId) ?? matches[0];
            if (canonical.TemplateId != virtualId)
            {
                canonical.TemplateId = virtualId;
                changed = true;
            }

            var removedObjIds = new HashSet<ulong>();
            foreach (var dup in matches)
            {
                if (ReferenceEquals(dup, canonical))
                    continue;

                removedObjIds.Add(dup.ObjId);
                if (dup.Level > canonical.Level)
                {
                    canonical.Level = dup.Level;
                    canonical.Exp = dup.Exp;
                }
                if (dup.PotentialLevel > canonical.PotentialLevel)
                    canonical.PotentialLevel = dup.PotentialLevel;
                canonical.Talents.CharBreak = Math.Max(canonical.Talents.CharBreak, dup.Talents.CharBreak);
                canonical.Talents.Attr = Math.Max(canonical.Talents.Attr, dup.Talents.Attr);
                canonical.Talents.PassiveSkill = Math.Max(canonical.Talents.PassiveSkill, dup.Talents.PassiveSkill);
                canonical.Talents.FactorySkill = Math.Max(canonical.Talents.FactorySkill, dup.Talents.FactorySkill);
                if (canonical.WeaponInstId == 0 && dup.WeaponInstId != 0)
                    canonical.WeaponInstId = dup.WeaponInstId;
                foreach (var (slot, eqId) in dup.Equips)
                    canonical.Equips.TryAdd(slot, eqId);
                foreach (var (skillId, lv) in dup.SkillLevels)
                {
                    if (!canonical.SkillLevels.TryGetValue(skillId, out var curLv) || lv > curLv)
                        canonical.SkillLevels[skillId] = lv;
                }
                foreach (var (pot, cg) in dup.PotentialCg)
                    canonical.PotentialCg.TryAdd(pot, cg);
                foreach (var (pot, ts) in dup.PotentialUnlockTs)
                    canonical.PotentialUnlockTs.TryAdd(pot, ts);
                foreach (var node in dup.UnlockedTalentNodes)
                {
                    var normNode = RemapEndminTalentNodeId(node);
                    if (!canonical.UnlockedTalentNodes.Contains(normNode, StringComparer.Ordinal))
                        canonical.UnlockedTalentNodes.Add(normNode);
                }
            }

            for (var i = 0; i < canonical.UnlockedTalentNodes.Count; i++)
            {
                var norm = RemapEndminTalentNodeId(canonical.UnlockedTalentNodes[i]);
                if (!string.Equals(norm, canonical.UnlockedTalentNodes[i], StringComparison.Ordinal))
                {
                    canonical.UnlockedTalentNodes[i] = norm;
                    changed = true;
                }
            }
            canonical.UnlockedTalentNodes = canonical.UnlockedTalentNodes.Distinct(StringComparer.Ordinal).ToList();

            if (!string.IsNullOrEmpty(canonical.LatestBreakNode))
            {
                var normBreak = RemapEndminTalentNodeId(canonical.LatestBreakNode);
                if (assets.CharGrowths.TryGetValue(EndminVirtualCharId, out var growth) &&
                    !growth.CharBreakCostMap.Any(kv => string.Equals(kv.Key, normBreak, StringComparison.Ordinal)))
                {
                    canonical.LatestBreakNode = "";
                    changed = true;
                }
                else if (!string.Equals(normBreak, canonical.LatestBreakNode, StringComparison.Ordinal))
                {
                    canonical.LatestBreakNode = normBreak;
                    changed = true;
                }
            }

            if (removedObjIds.Count > 0)
            {
                player.CharBag.Chars.RemoveAll(c => removedObjIds.Contains(c.ObjId));
                foreach (var team in player.CharBag.Teams)
                {
                    var newIds = new List<ulong>(team.CharObjIds.Count);
                    foreach (var oid in team.CharObjIds)
                    {
                        var mapped = removedObjIds.Contains(oid) ? canonical.ObjId : oid;
                        if (!newIds.Contains(mapped))
                            newIds.Add(mapped);
                    }
                    team.CharObjIds = newIds;

                    if (removedObjIds.Contains(team.LeaderObjId))
                        team.LeaderObjId = canonical.ObjId;

                    if (team.ComboSkillOrder.Count > 0)
                    {
                        var newOrder = new List<ulong>(team.ComboSkillOrder.Count);
                        foreach (var oid in team.ComboSkillOrder)
                        {
                            var mapped = removedObjIds.Contains(oid) ? canonical.ObjId : oid;
                            if (!newOrder.Contains(mapped))
                                newOrder.Add(mapped);
                        }
                        team.ComboSkillOrder = newOrder;
                    }
                }
                changed = true;
            }
        }

        // Remap any legacy Endmin string IDs inside Spaceship records.
        if (player.Spaceship is not null)
        {
            foreach (var legacyId in new[] { EndminMaleCharId, EndminFemaleCharId })
            {
                if (player.Spaceship.Chars.Remove(legacyId, out var oldRec))
                {
                    oldRec.CharId = EndminVirtualCharId;
                    player.Spaceship.Chars.TryAdd(EndminVirtualCharId, oldRec);
                    changed = true;
                }
            }

            foreach (var room in player.Spaceship.Rooms.Values)
            {
                changed |= RemapEndminStringList(room.StationedChars);
                changed |= RemapEndminStringList(room.StationedCharsA);
                changed |= RemapEndminStringList(room.StationedCharsB);
            }
        }

        return changed;
    }

    private static string RemapEndminTalentNodeId(string nodeId)
    {
        if (nodeId.StartsWith(EndminMaleCharId + "_", StringComparison.Ordinal))
            return EndminVirtualCharId + nodeId[EndminMaleCharId.Length..];
        if (nodeId.StartsWith(EndminFemaleCharId + "_", StringComparison.Ordinal))
            return EndminVirtualCharId + nodeId[EndminFemaleCharId.Length..];
        return nodeId;
    }

    private static bool RemapEndminStringList(List<string> ids)
    {
        var any = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>(ids.Count);
        foreach (var id in ids)
        {
            var mapped = NormalizeEndminTemplateId(id);
            if (!string.Equals(mapped, id, StringComparison.Ordinal))
                any = true;
            if (seen.Add(mapped))
                result.Add(mapped);
            else
                any = true;
        }
        if (any)
        {
            ids.Clear();
            ids.AddRange(result);
        }
        return any;
    }
}
