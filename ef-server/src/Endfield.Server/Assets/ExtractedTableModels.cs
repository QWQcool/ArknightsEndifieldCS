using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Endfield.Server.Assets;

public sealed record I18nText(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("text")] string Text);

// --- Items & Currencies ---
public sealed record ItemTableEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("showingType")] int ShowingType,
    [property: JsonPropertyName("rarity")] int Rarity,
    [property: JsonPropertyName("maxStackCount")] int MaxStackCount,
    [property: JsonPropertyName("maxBackpackStackCount")] int MaxBackpackStackCount,
    [property: JsonPropertyName("valuableTabType")] int ValuableTabType);

public sealed record MoneyExchangeEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("sourceMoneyId")] string SourceMoneyId,
    [property: JsonPropertyName("sourceMoneyCost")] long SourceMoneyCost,
    [property: JsonPropertyName("sourceMoneyMinSwap")] long SourceMoneyMinSwap,
    [property: JsonPropertyName("targetMoneyId")] string TargetMoneyId,
    [property: JsonPropertyName("targetMoneyGet")] long TargetMoneyGet);

public sealed record ExpItemEntry(
    [property: JsonPropertyName("expGain")] int ExpGain,
    [property: JsonPropertyName("expType")] int ExpType);

public sealed record WeaponExpItemEntry(
    [property: JsonPropertyName("expItemId")] string ExpItemId,
    [property: JsonPropertyName("itemExp")] ulong ItemExp,
    [property: JsonPropertyName("weaponExp")] ulong WeaponExp);

public sealed record RecoverApItemEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("apRecoverValue")] uint ApRecoverValue);

public sealed record UsableItemChestEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("rewardType")] int RewardType,
    [property: JsonPropertyName("selectedCount")] int SelectedCount,
    [property: JsonPropertyName("rewardIdList")] List<string>? RewardIdList,
    [property: JsonPropertyName("randomChestItemIds")] List<string>? RandomChestItemIds,
    [property: JsonPropertyName("randomChestItemCounts")] List<int>? RandomChestItemCounts);

// --- Character & Weapon Growth ---
public sealed record CharLevelUpEntry(
    [property: JsonPropertyName("exp")] int Exp,
    [property: JsonPropertyName("gold")] int Gold);

public sealed record CharBreakCapEntry(
    [property: JsonPropertyName("breakStatus")] int BreakStatus,
    [property: JsonPropertyName("maxLevel")] int MaxLevel,
    [property: JsonPropertyName("expType")] int ExpType,
    [property: JsonPropertyName("goldCost")] int GoldCost);

public sealed record CharPotentialBundleEntry(
    [property: JsonPropertyName("level")] uint Level,
    [property: JsonPropertyName("itemIds")] List<string>? ItemIds,
    [property: JsonPropertyName("itemCnts")] List<int>? ItemCnts,
    [property: JsonPropertyName("potentialEffectId")] string? PotentialEffectId);

public sealed record CharacterPotentialEntry(
    [property: JsonPropertyName("firstItemId")] string? FirstItemId,
    [property: JsonPropertyName("potentialUnlockBundle")] List<CharPotentialBundleEntry>? PotentialUnlockBundle);

public sealed record WeaponUpgradeLevelEntry(
    [property: JsonPropertyName("weaponLv")] uint WeaponLv,
    [property: JsonPropertyName("baseAtk")] double BaseAtk,
    [property: JsonPropertyName("lvUpExp")] ulong LvUpExp,
    [property: JsonPropertyName("lvUpGold")] long LvUpGold);

public sealed record WeaponUpgradeTemplateEntry(
    [property: JsonPropertyName("list")] List<WeaponUpgradeLevelEntry>? List);

public sealed record WeaponBreakThroughStepEntry(
    [property: JsonPropertyName("breakthroughLv")] uint BreakthroughLv,
    [property: JsonPropertyName("breakthroughShowLv")] uint BreakthroughShowLv,
    [property: JsonPropertyName("breakthroughGold")] long BreakthroughGold,
    [property: JsonPropertyName("breakItemList")] List<ItemCountEntry>? BreakItemList);

public sealed record WeaponBreakThroughTemplateEntry(
    [property: JsonPropertyName("list")] List<WeaponBreakThroughStepEntry>? List);

// --- Shops & Rewards ---
public sealed record ShopTableEntry(
    [property: JsonPropertyName("shopId")] string ShopId,
    [property: JsonPropertyName("shopGroupId")] string? ShopGroupId,
    [property: JsonPropertyName("shopName")] I18nText? ShopName,
    [property: JsonPropertyName("shopGoodsIds")] List<string>? ShopGoodsIds,
    [property: JsonPropertyName("shopRefreshType")] int ShopRefreshType,
    [property: JsonPropertyName("shopRefreshCycleType")] int ShopRefreshCycleType);

public sealed record ShopGoodsEntry(
    [property: JsonPropertyName("goodsId")] string GoodsId,
    [property: JsonPropertyName("shopId")] string ShopId,
    [property: JsonPropertyName("moneyId")] string MoneyId,
    [property: JsonPropertyName("price")] long Price,
    [property: JsonPropertyName("cnDiscount")] double CnDiscount,
    [property: JsonPropertyName("rewardId")] string RewardId,
    [property: JsonPropertyName("limitCount")] int LimitCount,
    [property: JsonPropertyName("limitCountRefreshType")] int LimitCountRefreshType,
    [property: JsonPropertyName("sortId")] int SortId);

public sealed record RewardTableEntry(
    [property: JsonPropertyName("rewardId")] string RewardId,
    [property: JsonPropertyName("itemBundles")] List<ItemCountEntry>? ItemBundles);

public sealed record RewardDropEntry(
    [property: JsonPropertyName("rewardId")] string RewardId,
    [property: JsonPropertyName("itemIds")] List<string>? ItemIds);

// --- Missions, Quests, Dialogs, Adventure ---
public sealed record MissionTableEntry(
    [property: JsonPropertyName("missionId")] string MissionId,
    [property: JsonPropertyName("missionType")] int MissionType,
    [property: JsonPropertyName("levelId")] string? LevelId,
    [property: JsonPropertyName("rewardId")] string? RewardId,
    [property: JsonPropertyName("mainPathQuests")] List<string>? MainPathQuests,
    [property: JsonPropertyName("questIds")] List<string>? QuestIds);

public sealed record QuestObjectiveEntry(
    [property: JsonPropertyName("uniqueId")] string UniqueId,
    [property: JsonPropertyName("conditionType")] string? ConditionType,
    [property: JsonPropertyName("descriptionKey")] string? DescriptionKey,
    [property: JsonPropertyName("progressToCompare")] int ProgressToCompare,
    [property: JsonPropertyName("dialogId")] string? DialogId,
    [property: JsonPropertyName("finishId")] JsonElement? FinishId,
    [property: JsonPropertyName("itemId")] string? ItemId);

public sealed record QuestTableEntry(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("missionId")] string MissionId,
    [property: JsonPropertyName("questType")] int QuestType,
    [property: JsonPropertyName("rewardId")] string? RewardId,
    [property: JsonPropertyName("flowIndex")] int FlowIndex,
    [property: JsonPropertyName("prevQuestIdList")] List<string>? PrevQuestIdList,
    [property: JsonPropertyName("objectives")] List<QuestObjectiveEntry>? Objectives);

public sealed record AdventureLevelEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("levelUpExp")] long LevelUpExp,
    [property: JsonPropertyName("nextLevelUpExp")] long NextLevelUpExp,
    [property: JsonPropertyName("raiseMaxStamina")] uint RaiseMaxStamina,
    [property: JsonPropertyName("rewardId")] string? RewardId);

public sealed record AdventureWorldLevelEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("needAdventureLv")] int NeedAdventureLv,
    [property: JsonPropertyName("charMaxLv")] int CharMaxLv,
    [property: JsonPropertyName("monsterBaseLv")] int MonsterBaseLv,
    [property: JsonPropertyName("missionId")] string? UnlockMissionId = null,
    [property: JsonPropertyName("taskUnlockGroupId")] string? TaskUnlockGroupId = null);

// --- Dungeons & Enemies ---
public sealed record DungeonTableEntry(
    [property: JsonPropertyName("dungeonId")] string DungeonId,
    [property: JsonPropertyName("dungeonSeriesId")] string? DungeonSeriesId,
    [property: JsonPropertyName("dungeonCategory")] string? DungeonCategory,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("levelId")] string? LevelId,
    [property: JsonPropertyName("sceneId")] string? SceneId,
    [property: JsonPropertyName("costStamina")] uint CostStamina,
    [property: JsonPropertyName("recommendLv")] int RecommendLv,
    [property: JsonPropertyName("enemyIds")] List<string>? EnemyIds,
    [property: JsonPropertyName("firstPassRewardId")] string? FirstPassRewardId,
    [property: JsonPropertyName("rewardId")] string? RewardId,
    [property: JsonPropertyName("extraRewardId")] string? ExtraRewardId,
    [property: JsonPropertyName("dungeonName")] I18nText? DungeonName);

public sealed record EnemyTableEntry(
    [property: JsonPropertyName("enemyId")] string EnemyId,
    [property: JsonPropertyName("templateId")] string? TemplateId,
    [property: JsonPropertyName("attrTemplateId")] string? AttrTemplateId);

// --- Factory / AIC ---
public sealed record FactoryBuildingEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("bandwidth")] int Bandwidth,
    [property: JsonPropertyName("powerConsume")] long PowerConsume,
    [property: JsonPropertyName("needPower")] bool NeedPower,
    [property: JsonPropertyName("canDelete")] bool CanDelete);

public sealed record FactoryHubEntry(
    [property: JsonPropertyName("buildingId")] string BuildingId,
    [property: JsonPropertyName("powerGenerate")] long PowerGenerate,
    [property: JsonPropertyName("powerStorageCapacity")] long PowerStorageCapacity);

public sealed record FactoryPowerStationEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("powerProvide")] long PowerProvide,
    [property: JsonPropertyName("msPerRound")] long MsPerRound);

public sealed record FactoryManualCraftEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("defaultUnlock")] bool DefaultUnlock,
    [property: JsonPropertyName("ingredients")] List<ItemCountEntry>? Ingredients,
    [property: JsonPropertyName("outcomes")] List<ItemCountEntry>? Outcomes);

public sealed record FactoryHubCraftEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("defaultUnlock")] bool DefaultUnlock,
    [property: JsonPropertyName("ingredients")] List<ItemCountEntry>? Ingredients,
    [property: JsonPropertyName("outcomes")] List<ItemCountEntry>? Outcomes);

public sealed record FactoryMachineCraftGroup(
    [property: JsonPropertyName("group")] List<ItemCountEntry>? Group);

public sealed record FactoryMachineCraftEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("machineId")] string? MachineId,
    [property: JsonPropertyName("formulaGroupId")] string? FormulaGroupId,
    [property: JsonPropertyName("ingredients")] List<FactoryMachineCraftGroup>? Ingredients,
    [property: JsonPropertyName("outcomes")] List<FactoryMachineCraftGroup>? Outcomes,
    [property: JsonPropertyName("progressRound")] int ProgressRound);

public sealed record FacSttCostItem(
    [property: JsonPropertyName("costItemId")] string CostItemId,
    [property: JsonPropertyName("costItemCount")] int CostItemCount);

public sealed record FacSttGroupEntry(
    [property: JsonPropertyName("groupId")] string GroupId,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("layerIds")] List<string>? LayerIds,
    [property: JsonPropertyName("categoryIds")] List<string>? CategoryIds,
    [property: JsonPropertyName("techIds")] List<string>? TechIds);

public sealed record FacSttLayerEntry(
    [property: JsonPropertyName("layerId")] string LayerId,
    [property: JsonPropertyName("groupId")] string? GroupId,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("order")] int Order,
    [property: JsonPropertyName("preLayer")] string? PreLayer,
    [property: JsonPropertyName("costItems")] List<FacSttCostItem>? CostItems,
    [property: JsonPropertyName("techIds")] List<string>? TechIds);

public sealed record FacSttCategoryEntry(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("groupId")] string? GroupId,
    [property: JsonPropertyName("defaultHidden")] bool DefaultHidden);

public sealed record FacSttNodeEntry(
    [property: JsonPropertyName("techId")] string TechId,
    [property: JsonPropertyName("groupId")] string? GroupId,
    [property: JsonPropertyName("layer")] string? Layer,
    [property: JsonPropertyName("category")] string? Category,
    [property: JsonPropertyName("preNode")] List<string>? PreNode,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("alreadyUnlock")] bool AlreadyUnlock,
    [property: JsonPropertyName("costPointCount")] int CostPointCount,
    [property: JsonPropertyName("costItems")] List<FacSttCostItem>? CostItems);

// --- World, Map, Factory Panels, Settlements & Endgame Tables ---
public sealed record DoodadGroupTableEntry(
    [property: JsonPropertyName("doodadGroupId")] ulong DoodadGroupId,
    [property: JsonPropertyName("mapMarkInstId")] string? MapMarkInstId,
    [property: JsonPropertyName("centerId")] ulong CenterId,
    [property: JsonPropertyName("outerId")] List<ulong>? OuterId,
    [property: JsonPropertyName("upgradeSource")] int UpgradeSource,
    [property: JsonPropertyName("upgradeSceneGrade")] List<int>? UpgradeSceneGrade,
    [property: JsonPropertyName("refreshGroupUpperLimitLevel")] List<int>? RefreshGroupUpperLimitLevel,
    [property: JsonPropertyName("refreshGroupNumLevel")] List<int>? RefreshGroupNumLevel,
    [property: JsonPropertyName("doodadGroupType")] int DoodadGroupType);

public sealed record MapRegionEntry(
    [property: JsonPropertyName("mapRegionId")] int MapRegionId,
    [property: JsonPropertyName("isMist")] bool IsMist,
    [property: JsonPropertyName("levelId")] string? LevelId);

public sealed record MapMarkTempEntry(
    [property: JsonPropertyName("markInfoId")] string MarkInfoId,
    [property: JsonPropertyName("markType")] int MarkType,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("isTpRelatedMark")] bool IsTpRelatedMark);

public sealed record MapIdTableData(
    [property: JsonPropertyName("mapIdStrToNum")] Dictionary<string, int> MapIdStrToNum,
    [property: JsonPropertyName("mapIdNumToStr")] Dictionary<string, string> MapIdNumToStr)
{
    public static MapIdTableData Empty => new(
        new Dictionary<string, int>(StringComparer.Ordinal),
        new Dictionary<string, string>(StringComparer.Ordinal));
}

public sealed record LevelBasicInfoEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("idNum")] int IdNum,
    [property: JsonPropertyName("domainName")] string? DomainName,
    [property: JsonPropertyName("levelType")] int LevelType,
    [property: JsonPropertyName("scope")] int Scope);

public sealed record FactoryPanelRectEntry(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("z")] int Z,
    [property: JsonPropertyName("l")] int L,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H);

public sealed record FactoryDefaultHubEntry(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("instKey")] string InstKey,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("z")] int Z);

public sealed record FactoryLevelPanelsEntry(
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("levelId")] string LevelId,
    [property: JsonPropertyName("sceneId")] int SceneId,
    [property: JsonPropertyName("regionId")] string? RegionId,
    [property: JsonPropertyName("coreRegionHeight")] double CoreRegionHeight,
    [property: JsonPropertyName("panels")] List<FactoryPanelRectEntry>? Panels,
    [property: JsonPropertyName("soilPanels")] List<FactoryPanelRectEntry>? SoilPanels,
    [property: JsonPropertyName("defaultHub")] FactoryDefaultHubEntry? DefaultHub);

public sealed record FactoryChapterPanelsEntry(
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("levels")] List<FactoryLevelPanelsEntry>? Levels);

public sealed record FactoryPanelStoreEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("regionId")] string? RegionId,
    [property: JsonPropertyName("regionIndex")] int RegionIndex,
    [property: JsonPropertyName("goodType")] int GoodType,
    [property: JsonPropertyName("cost")] int Cost,
    [property: JsonPropertyName("currencyType")] string? CurrencyType = null);

public sealed record FactorySewageTreatPlantLevelEntry(
    [property: JsonPropertyName("level")] int Level);

public sealed record FactorySewageTreatPlantEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("levelId")] string? LevelId,
    [property: JsonPropertyName("levelList")] List<FactorySewageTreatPlantLevelEntry>? LevelList);

public sealed record RecycleBinLevelEntry(
    [property: JsonPropertyName("lv")] int Lv,
    [property: JsonPropertyName("lvUpCost")] int LvUpCost,
    [property: JsonPropertyName("rewardId")] string? RewardId);

public sealed record RecycleBinEntry(
    [property: JsonPropertyName("recycleBinId")] string RecycleBinId,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("levelId")] string? LevelId,
    [property: JsonPropertyName("levelData")] Dictionary<string, RecycleBinLevelEntry>? LevelData = null);

public sealed record KiteStationLevelDetailEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("entrustSlotCnt")] int EntrustSlotCnt,
    [property: JsonPropertyName("upgradeQuestId")] string? UpgradeQuestId = null);

public sealed record KiteStationLevelEntry(
    [property: JsonPropertyName("kiteStation")] string KiteStation,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("levelId")] string? LevelId,
    [property: JsonPropertyName("list")] Dictionary<int, KiteStationLevelDetailEntry>? List);

public sealed record SceneAreaEntry(
    [property: JsonPropertyName("areaId")] string AreaId,
    [property: JsonPropertyName("areaIndex")] int AreaIndex,
    [property: JsonPropertyName("sceneId")] string? SceneId,
    [property: JsonPropertyName("bandwidth")] int Bandwidth);

public sealed record SettlementLevelEntry(
    [property: JsonPropertyName("bandwidth")] int Bandwidth,
    [property: JsonPropertyName("battleBuildingLimit")] int BattleBuildingLimit,
    [property: JsonPropertyName("travelPoleLimit")] int TravelPoleLimit = 5,
    [property: JsonPropertyName("moneyMax")] int MoneyMax = 0,
    [property: JsonPropertyName("upgradeMissionId")] string? UpgradeMissionId = null);

public sealed record SettlementBasicDataEntry(
    [property: JsonPropertyName("settlementId")] string SettlementId,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("domainLevelId")] string? DomainLevelId,
    [property: JsonPropertyName("facRegionIndex")] int FacRegionIndex,
    [property: JsonPropertyName("settlementLevelMap")] Dictionary<string, SettlementLevelEntry>? SettlementLevelMap);

public sealed record DomainDepotEntry(
    [property: JsonPropertyName("domainDepotId")] string DomainDepotId,
    [property: JsonPropertyName("domainId")] string? DomainId,
    [property: JsonPropertyName("refLevelId")] string? RefLevelId,
    [property: JsonPropertyName("unlockQuestId")] string? UnlockQuestId);

public sealed record MissionExtraInfoEntry(
    [property: JsonPropertyName("missionId")] string MissionId,
    [property: JsonPropertyName("extraInfoType")] int ExtraInfoType);

public sealed record AdventureWorldLevelUnlockTaskInfo(
    [property: JsonPropertyName("missionId")] string MissionId,
    [property: JsonPropertyName("missionState")] int MissionState);

public sealed record AdventureWorldLevelUnlockTaskGroupEntry(
    [property: JsonPropertyName("groupId")] string GroupId,
    [property: JsonPropertyName("unlockTaskInfos")] List<AdventureWorldLevelUnlockTaskInfo>? UnlockTaskInfos);

public sealed record GameMechanicParamEntry(
    [property: JsonPropertyName("valueStringList")] List<string>? ValueStringList);

public sealed record GameMechanicConditionEntry(
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("gameMechanicsId")] string? GameMechanicsId,
    [property: JsonPropertyName("conditionType")] int ConditionType,
    [property: JsonPropertyName("parameter")] List<GameMechanicParamEntry>? Parameter);

public sealed record SkipChapterFactoryEntry(
    [property: JsonPropertyName("list")] List<string>? List);

public sealed record AdventureTaskGroupEntry(
    [property: JsonPropertyName("adventureTaskGroupType")] int AdventureTaskGroupType,
    [property: JsonPropertyName("domainId")] string? DomainId);

public sealed class ExtractedAssets
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public bool IsLoaded { get; private set; }
    public IReadOnlyDictionary<string, ItemTableEntry> Items { get; private set; } = FrozenDictionary<string, ItemTableEntry>.Empty;
    public IReadOnlyDictionary<string, MoneyExchangeEntry> MoneyExchanges { get; private set; } = FrozenDictionary<string, MoneyExchangeEntry>.Empty;
    public IReadOnlyDictionary<string, ExpItemEntry> CharExpItems { get; private set; } = FrozenDictionary<string, ExpItemEntry>.Empty;
    public IReadOnlyDictionary<string, WeaponExpItemEntry> WeaponExpItemsById { get; private set; } = FrozenDictionary<string, WeaponExpItemEntry>.Empty;
    public IReadOnlyDictionary<string, RecoverApItemEntry> RecoverApItems { get; private set; } = FrozenDictionary<string, RecoverApItemEntry>.Empty;
    public IReadOnlyDictionary<string, UsableItemChestEntry> UsableChests { get; private set; } = FrozenDictionary<string, UsableItemChestEntry>.Empty;

    public IReadOnlyDictionary<int, CharLevelUpEntry> CharLevelUps { get; private set; } = FrozenDictionary<int, CharLevelUpEntry>.Empty;
    public IReadOnlyDictionary<int, CharBreakCapEntry> CharBreakCaps { get; private set; } = FrozenDictionary<int, CharBreakCapEntry>.Empty;
    public IReadOnlyDictionary<string, CharacterPotentialEntry> CharPotentials { get; private set; } = FrozenDictionary<string, CharacterPotentialEntry>.Empty;
    public IReadOnlyDictionary<string, WeaponUpgradeTemplateEntry> WeaponUpgradeCurves { get; private set; } = FrozenDictionary<string, WeaponUpgradeTemplateEntry>.Empty;
    public IReadOnlyDictionary<string, WeaponBreakThroughTemplateEntry> WeaponBreakThroughs { get; private set; } = FrozenDictionary<string, WeaponBreakThroughTemplateEntry>.Empty;

    public IReadOnlyDictionary<string, ShopTableEntry> Shops { get; private set; } = FrozenDictionary<string, ShopTableEntry>.Empty;
    public IReadOnlyDictionary<string, ShopGoodsEntry> ShopGoods { get; private set; } = FrozenDictionary<string, ShopGoodsEntry>.Empty;
    public IReadOnlyDictionary<string, RewardTableEntry> Rewards { get; private set; } = FrozenDictionary<string, RewardTableEntry>.Empty;
    public IReadOnlyDictionary<string, RewardDropEntry> RewardDrops { get; private set; } = FrozenDictionary<string, RewardDropEntry>.Empty;

    public IReadOnlyDictionary<string, MissionTableEntry> Missions { get; private set; } = FrozenDictionary<string, MissionTableEntry>.Empty;
    public IReadOnlyDictionary<string, QuestTableEntry> Quests { get; private set; } = FrozenDictionary<string, QuestTableEntry>.Empty;
    public IReadOnlyDictionary<int, AdventureLevelEntry> AdventureLevels { get; private set; } = FrozenDictionary<int, AdventureLevelEntry>.Empty;
    public IReadOnlyDictionary<int, AdventureWorldLevelEntry> AdventureWorldLevels { get; private set; } = FrozenDictionary<int, AdventureWorldLevelEntry>.Empty;

    public IReadOnlyDictionary<string, DungeonTableEntry> Dungeons { get; private set; } = FrozenDictionary<string, DungeonTableEntry>.Empty;
    public IReadOnlyDictionary<string, EnemyTableEntry> Enemies { get; private set; } = FrozenDictionary<string, EnemyTableEntry>.Empty;

    public IReadOnlyDictionary<string, FactoryBuildingEntry> FactoryBuildings { get; private set; } = FrozenDictionary<string, FactoryBuildingEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryHubEntry> FactoryHubs { get; private set; } = FrozenDictionary<string, FactoryHubEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryPowerStationEntry> FactoryPowerStations { get; private set; } = FrozenDictionary<string, FactoryPowerStationEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryManualCraftEntry> FactoryManualCrafts { get; private set; } = FrozenDictionary<string, FactoryManualCraftEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryHubCraftEntry> FactoryHubCrafts { get; private set; } = FrozenDictionary<string, FactoryHubCraftEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryMachineCraftEntry> FactoryMachineCrafts { get; private set; } = FrozenDictionary<string, FactoryMachineCraftEntry>.Empty;
    public IReadOnlyDictionary<string, FacSttGroupEntry> FacSttGroups { get; private set; } = FrozenDictionary<string, FacSttGroupEntry>.Empty;
    public IReadOnlyDictionary<string, FacSttLayerEntry> FacSttLayers { get; private set; } = FrozenDictionary<string, FacSttLayerEntry>.Empty;
    public IReadOnlyDictionary<string, FacSttCategoryEntry> FacSttCategories { get; private set; } = FrozenDictionary<string, FacSttCategoryEntry>.Empty;
    public IReadOnlyDictionary<string, FacSttNodeEntry> FacSttNodes { get; private set; } = FrozenDictionary<string, FacSttNodeEntry>.Empty;

    public IReadOnlyDictionary<string, List<DoodadGroupTableEntry>> DoodadGroups { get; private set; } = FrozenDictionary<string, List<DoodadGroupTableEntry>>.Empty;
    public IReadOnlyDictionary<string, List<MapRegionEntry>> MapRegions { get; private set; } = FrozenDictionary<string, List<MapRegionEntry>>.Empty;
    public IReadOnlyDictionary<string, MapMarkTempEntry> MapMarkTemps { get; private set; } = FrozenDictionary<string, MapMarkTempEntry>.Empty;
    public IReadOnlyList<int> AllMistRegionIds { get; private set; } = [];
    public MapIdTableData MapIds { get; private set; } = MapIdTableData.Empty;
    public IReadOnlyDictionary<string, LevelBasicInfoEntry> LevelBasicInfos { get; private set; } = FrozenDictionary<string, LevelBasicInfoEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryChapterPanelsEntry> FactoryChapterPanels { get; private set; } = FrozenDictionary<string, FactoryChapterPanelsEntry>.Empty;
    public IReadOnlyDictionary<int, int> FactoryBuildingTypeToNodeType { get; private set; } = FrozenDictionary<int, int>.Empty;
    public IReadOnlyDictionary<string, FactoryPanelStoreEntry> FactoryPanelStores { get; private set; } = FrozenDictionary<string, FactoryPanelStoreEntry>.Empty;
    public IReadOnlyDictionary<string, FactorySewageTreatPlantEntry> FactorySewageTreatPlants { get; private set; } = FrozenDictionary<string, FactorySewageTreatPlantEntry>.Empty;
    public IReadOnlyDictionary<string, RecycleBinEntry> RecycleBins { get; private set; } = FrozenDictionary<string, RecycleBinEntry>.Empty;
    public IReadOnlyDictionary<string, KiteStationLevelEntry> KiteStationLevels { get; private set; } = FrozenDictionary<string, KiteStationLevelEntry>.Empty;
    public IReadOnlyDictionary<string, SceneAreaEntry> SceneAreas { get; private set; } = FrozenDictionary<string, SceneAreaEntry>.Empty;
    public IReadOnlyDictionary<string, SettlementBasicDataEntry> Settlements { get; private set; } = FrozenDictionary<string, SettlementBasicDataEntry>.Empty;
    public IReadOnlyDictionary<string, DomainDepotEntry> DomainDepots { get; private set; } = FrozenDictionary<string, DomainDepotEntry>.Empty;
    public IReadOnlyDictionary<string, MissionExtraInfoEntry> MissionExtraInfos { get; private set; } = FrozenDictionary<string, MissionExtraInfoEntry>.Empty;
    public IReadOnlyDictionary<string, AdventureWorldLevelUnlockTaskGroupEntry> AdventureWorldLevelUnlockTaskGroups { get; private set; } = FrozenDictionary<string, AdventureWorldLevelUnlockTaskGroupEntry>.Empty;
    public IReadOnlyDictionary<string, GameMechanicConditionEntry> GameMechanicConditions { get; private set; } = FrozenDictionary<string, GameMechanicConditionEntry>.Empty;
    public IReadOnlyDictionary<string, SkipChapterFactoryEntry> SkipChapterFactories { get; private set; } = FrozenDictionary<string, SkipChapterFactoryEntry>.Empty;
    public IReadOnlyDictionary<int, AdventureTaskGroupEntry> AdventureTaskGroups { get; private set; } = FrozenDictionary<int, AdventureTaskGroupEntry>.Empty;

    public async Task LoadIfPresentAsync(string extractedDir, ILogger logger, CancellationToken ct)
    {
        if (!Directory.Exists(extractedDir))
        {
            logger.LogWarning("Extracted 1.7.2 table dir not found at '{Dir}'; M1/M2 extended tables will use fallback defaults.", extractedDir);
            return;
        }

        var tItems = LoadOptionalDictAsync<ItemTableEntry>(Path.Combine(extractedDir, "ItemTable.json"), ct);
        var tMoneyEx = LoadOptionalDictAsync<MoneyExchangeEntry>(Path.Combine(extractedDir, "MoneyExchangeTable.json"), ct);
        var tCharExp = LoadOptionalDictAsync<ExpItemEntry>(Path.Combine(extractedDir, "ExpItemDataMap.json"), ct);
        var tWpnExp = LoadOptionalDictAsync<WeaponExpItemEntry>(Path.Combine(extractedDir, "WeaponExpItemTable.json"), ct);
        var tAp = LoadOptionalDictAsync<RecoverApItemEntry>(Path.Combine(extractedDir, "RecoverApItemTable.json"), ct);
        var tChests = LoadOptionalDictAsync<UsableItemChestEntry>(Path.Combine(extractedDir, "UsableItemChestTable.json"), ct);

        var tCharLv = LoadOptionalIntDictAsync<CharLevelUpEntry>(Path.Combine(extractedDir, "CharLevelUpTable.json"), ct);
        var tCharBreak = LoadOptionalIntDictAsync<CharBreakCapEntry>(Path.Combine(extractedDir, "CharBreakTable.json"), ct);
        var tCharPot = LoadOptionalDictAsync<CharacterPotentialEntry>(Path.Combine(extractedDir, "CharacterPotentialTable.json"), ct);
        var tWpnUp = LoadOptionalDictAsync<WeaponUpgradeTemplateEntry>(Path.Combine(extractedDir, "WeaponUpgradeTemplateTable.json"), ct);
        var tWpnBrk = LoadOptionalDictAsync<WeaponBreakThroughTemplateEntry>(Path.Combine(extractedDir, "WeaponBreakThroughTemplateTable.json"), ct);

        var tShops = LoadOptionalDictAsync<ShopTableEntry>(Path.Combine(extractedDir, "ShopTable.json"), ct);
        var tShopGoods = LoadOptionalDictAsync<ShopGoodsEntry>(Path.Combine(extractedDir, "ShopGoodsTable.json"), ct);
        var tRewards = LoadOptionalDictAsync<RewardTableEntry>(Path.Combine(extractedDir, "RewardTable.json"), ct);
        var tDrops = LoadOptionalDictAsync<RewardDropEntry>(Path.Combine(extractedDir, "RewardDropTable.json"), ct);

        var tMissions = LoadOptionalDictAsync<MissionTableEntry>(Path.Combine(extractedDir, "MissionTable.json"), ct);
        var tQuests = LoadOptionalDictAsync<QuestTableEntry>(Path.Combine(extractedDir, "QuestTable.json"), ct);
        var tAdvLv = LoadOptionalIntDictAsync<AdventureLevelEntry>(Path.Combine(extractedDir, "AdventureLevelTable.json"), ct);
        var tAdvWlv = LoadOptionalIntDictAsync<AdventureWorldLevelEntry>(Path.Combine(extractedDir, "AdventureWorldLevelTable.json"), ct);

        var tDungeons = LoadOptionalDictAsync<DungeonTableEntry>(Path.Combine(extractedDir, "DungeonTable.json"), ct);
        var tEnemies = LoadOptionalDictAsync<EnemyTableEntry>(Path.Combine(extractedDir, "EnemyTable.json"), ct);

        var tFacBld = LoadOptionalDictAsync<FactoryBuildingEntry>(Path.Combine(extractedDir, "FactoryBuildingTable.json"), ct);
        var tFacHub = LoadOptionalDictAsync<FactoryHubEntry>(Path.Combine(extractedDir, "FactoryHubTable.json"), ct);
        var tFacPwr = LoadOptionalDictAsync<FactoryPowerStationEntry>(Path.Combine(extractedDir, "FactoryPowerStationTable.json"), ct);
        var tFacMan = LoadOptionalDictAsync<FactoryManualCraftEntry>(Path.Combine(extractedDir, "FactoryManualCraftTable.json"), ct);
        var tFacHubC = LoadOptionalDictAsync<FactoryHubCraftEntry>(Path.Combine(extractedDir, "FactoryHubCraftTable.json"), ct);
        var tFacMach = LoadOptionalDictAsync<FactoryMachineCraftEntry>(Path.Combine(extractedDir, "FactoryMachineCraftTable.json"), ct);
        var tSttGrp = LoadOptionalDictAsync<FacSttGroupEntry>(Path.Combine(extractedDir, "FacSTTGroupTable.json"), ct);
        var tSttLay = LoadOptionalDictAsync<FacSttLayerEntry>(Path.Combine(extractedDir, "FacSTTLayerTable.json"), ct);
        var tSttCat = LoadOptionalDictAsync<FacSttCategoryEntry>(Path.Combine(extractedDir, "FacSTTCategoryTable.json"), ct);
        var tSttNod = LoadOptionalDictAsync<FacSttNodeEntry>(Path.Combine(extractedDir, "FacSTTNodeTable.json"), ct);

        var tDoodadGrp = LoadOptionalDictAsync<List<DoodadGroupTableEntry>>(Path.Combine(extractedDir, "DoodadGroupTable.json"), ct);
        var tMapReg = LoadOptionalDictAsync<List<MapRegionEntry>>(Path.Combine(extractedDir, "MapRegionTable.json"), ct);
        var tMapMarkTemps = LoadOptionalDictAsync<MapMarkTempEntry>(Path.Combine(extractedDir, "MapMarkTempTable.json"), ct);
        var tMapIds = LoadOptionalAsync<MapIdTableData>(Path.Combine(extractedDir, "MapIdTable.json"), ct);
        var tLvBasic = LoadOptionalDictAsync<LevelBasicInfoEntry>(Path.Combine(extractedDir, "LevelBasicInfoTable.json"), ct);
        var tFacPanels = LoadOptionalDictAsync<FactoryChapterPanelsEntry>(Path.Combine(extractedDir, "FactoryChapterPanels.json"), ct);
        var tFacNodeTypes = LoadOptionalIntDictAsync<int>(Path.Combine(extractedDir, "FactoryBuildingTypeToNodeType.json"), ct);
        var tFacPanelStores = LoadOptionalDictAsync<FactoryPanelStoreEntry>(Path.Combine(extractedDir, "FactoryPanelStoreTable.json"), ct);
        var tFacSewage = LoadOptionalDictAsync<FactorySewageTreatPlantEntry>(Path.Combine(extractedDir, "FactorySewageTreatPlantStoreTable.json"), ct);
        var tRecycleBins = LoadOptionalDictAsync<RecycleBinEntry>(Path.Combine(extractedDir, "RecycleBinTable.json"), ct);
        var tKiteStations = LoadOptionalDictAsync<KiteStationLevelEntry>(Path.Combine(extractedDir, "KiteStationLevelTable.json"), ct);
        var tSceneAreas = LoadOptionalDictAsync<SceneAreaEntry>(Path.Combine(extractedDir, "SceneAreaTable.json"), ct);
        var tSettlements = LoadOptionalDictAsync<SettlementBasicDataEntry>(Path.Combine(extractedDir, "SettlementBasicDataTable.json"), ct);
        var tDomainDepots = LoadOptionalDictAsync<DomainDepotEntry>(Path.Combine(extractedDir, "DomainDepotTable.json"), ct);
        var tMissionExtra = LoadOptionalDictAsync<MissionExtraInfoEntry>(Path.Combine(extractedDir, "MissionExtraInfoTable.json"), ct);
        var tAdvWlvUnlock = LoadOptionalDictAsync<AdventureWorldLevelUnlockTaskGroupEntry>(Path.Combine(extractedDir, "AdventureWorldLevelUnlockTaskGroupTable.json"), ct);
        var tGameMechCond = LoadOptionalDictAsync<GameMechanicConditionEntry>(Path.Combine(extractedDir, "GameMechanicConditionTable.json"), ct);
        var tSkipFac = LoadOptionalDictAsync<SkipChapterFactoryEntry>(Path.Combine(extractedDir, "SkipChapterFactoryTable.json"), ct);
        var tAdvTaskGrp = LoadOptionalIntDictAsync<AdventureTaskGroupEntry>(Path.Combine(extractedDir, "AdventureTaskGroupTable.json"), ct);

        await Task.WhenAll(
            tItems, tMoneyEx, tCharExp, tWpnExp, tAp, tChests,
            tCharLv, tCharBreak, tCharPot, tWpnUp, tWpnBrk,
            tShops, tShopGoods, tRewards, tDrops,
            tMissions, tQuests, tAdvLv, tAdvWlv,
            tDungeons, tEnemies,
            tFacBld, tFacHub, tFacPwr, tFacMan, tFacHubC, tFacMach, tSttGrp, tSttLay, tSttCat, tSttNod,
            tDoodadGrp, tMapReg, tMapMarkTemps, tMapIds, tLvBasic, tFacPanels, tFacNodeTypes, tFacPanelStores,
            tFacSewage, tRecycleBins, tKiteStations, tSceneAreas, tSettlements, tDomainDepots,
            tMissionExtra, tAdvWlvUnlock, tGameMechCond, tSkipFac, tAdvTaskGrp);

        Items = tItems.Result;
        MoneyExchanges = tMoneyEx.Result;
        CharExpItems = tCharExp.Result;
        WeaponExpItemsById = tWpnExp.Result.Values
            .Where(v => !string.IsNullOrEmpty(v.ExpItemId))
            .GroupBy(v => v.ExpItemId, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        RecoverApItems = tAp.Result;
        UsableChests = tChests.Result;

        CharLevelUps = tCharLv.Result;
        CharBreakCaps = tCharBreak.Result;
        CharPotentials = tCharPot.Result;
        WeaponUpgradeCurves = tWpnUp.Result;
        WeaponBreakThroughs = tWpnBrk.Result;

        Shops = tShops.Result;
        ShopGoods = tShopGoods.Result;
        Rewards = tRewards.Result;
        RewardDrops = tDrops.Result;

        Missions = tMissions.Result;
        Quests = tQuests.Result;
        AdventureLevels = tAdvLv.Result;
        AdventureWorldLevels = tAdvWlv.Result;

        Dungeons = tDungeons.Result;
        Enemies = tEnemies.Result;

        FactoryBuildings = tFacBld.Result;
        FactoryHubs = tFacHub.Result;
        FactoryPowerStations = tFacPwr.Result;
        FactoryManualCrafts = tFacMan.Result;
        FactoryHubCrafts = tFacHubC.Result;
        FactoryMachineCrafts = tFacMach.Result;
        FacSttGroups = tSttGrp.Result;
        FacSttLayers = tSttLay.Result;
        FacSttCategories = tSttCat.Result;
        FacSttNodes = tSttNod.Result;

        DoodadGroups = tDoodadGrp.Result;
        MapRegions = tMapReg.Result;
        MapMarkTemps = tMapMarkTemps.Result;
        AllMistRegionIds = MapRegions.Values
            .SelectMany(list => list)
            .Where(r => r.IsMist && r.MapRegionId > 0)
            .Select(r => r.MapRegionId)
            .Distinct()
            .OrderBy(id => id)
            .ToList();
        var loadedMapIds = tMapIds.Result;
        MapIds = loadedMapIds is null
            ? MapIdTableData.Empty
            : new MapIdTableData(
                loadedMapIds.MapIdStrToNum ?? new Dictionary<string, int>(StringComparer.Ordinal),
                loadedMapIds.MapIdNumToStr ?? new Dictionary<string, string>(StringComparer.Ordinal));
        LevelBasicInfos = tLvBasic.Result;
        FactoryChapterPanels = tFacPanels.Result;
        FactoryBuildingTypeToNodeType = tFacNodeTypes.Result;
        FactoryPanelStores = tFacPanelStores.Result;
        FactorySewageTreatPlants = tFacSewage.Result;
        RecycleBins = tRecycleBins.Result;
        KiteStationLevels = tKiteStations.Result;
        SceneAreas = tSceneAreas.Result;
        Settlements = tSettlements.Result;
        DomainDepots = tDomainDepots.Result;
        MissionExtraInfos = tMissionExtra.Result;
        AdventureWorldLevelUnlockTaskGroups = tAdvWlvUnlock.Result;
        GameMechanicConditions = tGameMechCond.Result;
        SkipChapterFactories = tSkipFac.Result;
        AdventureTaskGroups = tAdvTaskGrp.Result;
        IsLoaded = true;

        logger.LogInformation(
            "Loaded extracted 1.7.2 tables: {Items} items, {Shops} shops/{Goods} goods, {Missions} missions/{Quests} quests, {Dungeons} dungeons, {Rewards} rewards, {FacBld} factory buildings/{SttNodes} STT nodes, {MistRegions} mist regions, {Settlements} settlements.",
            Items.Count, Shops.Count, ShopGoods.Count, Missions.Count, Quests.Count, Dungeons.Count, Rewards.Count, FactoryBuildings.Count, FacSttNodes.Count, AllMistRegionIds.Count, Settlements.Count);
    }

    private static async Task<T?> LoadOptionalAsync<T>(string path, CancellationToken ct) where T : class
    {
        if (!File.Exists(path))
            return null;
        await using var fs = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(fs, JsonOpts, ct);
    }

    private static async Task<IReadOnlyDictionary<string, T>> LoadOptionalDictAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return FrozenDictionary<string, T>.Empty;
        await using var fs = File.OpenRead(path);
        var dict = await JsonSerializer.DeserializeAsync<Dictionary<string, T>>(fs, JsonOpts, ct);
        return dict is null
            ? FrozenDictionary<string, T>.Empty
            : dict.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyDictionary<int, T>> LoadOptionalIntDictAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return FrozenDictionary<int, T>.Empty;
        await using var fs = File.OpenRead(path);
        var raw = await JsonSerializer.DeserializeAsync<Dictionary<string, T>>(fs, JsonOpts, ct);
        if (raw is null)
            return FrozenDictionary<int, T>.Empty;

        var result = new Dictionary<int, T>(raw.Count);
        foreach (var (k, v) in raw)
        {
            if (int.TryParse(k, out var intKey))
                result[intKey] = v;
        }
        return result.ToFrozenDictionary();
    }
}
