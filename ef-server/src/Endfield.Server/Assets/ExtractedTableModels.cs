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
    [property: JsonPropertyName("sortId")] int SortId,
    [property: JsonPropertyName("weaponGachaPoolId")] string? WeaponGachaPoolId = "");

public sealed record RewardTableEntry(
    [property: JsonPropertyName("rewardId")] string RewardId,
    [property: JsonPropertyName("itemBundles")] List<ItemCountEntry>? ItemBundles,
    [property: JsonPropertyName("probItemBundles")] List<ItemCountEntry>? ProbItemBundles = null);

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
    [property: JsonPropertyName("dungeonName")] I18nText? DungeonName,
    [property: JsonPropertyName("enemyLevels")] List<int>? EnemyLevels = null);

public sealed record EnemyTableEntry(
    [property: JsonPropertyName("enemyId")] string EnemyId,
    [property: JsonPropertyName("templateId")] string? TemplateId,
    [property: JsonPropertyName("attrTemplateId")] string? AttrTemplateId);

public sealed class DungeonConstData
{
    [JsonPropertyName("emptyLunchBoxItemId")] public string EmptyLunchBoxItemId { get; init; } = "item_ap_feed_in";
    [JsonPropertyName("fullLunchBoxItemId")] public string FullLunchBoxItemId { get; init; } = "item_ap_take_out";
    [JsonPropertyName("restoreStaminaInAnEmptyLunchBox")] public int RestoreStaminaInAnEmptyLunchBox { get; init; } = 120;
    [JsonPropertyName("maxFullLunchBoxCount")] public int MaxFullLunchBoxCount { get; init; } = 10;
}

public sealed class DungeonSeriesEntry
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("includeDungeonIds")] public List<string> IncludeDungeonIds { get; init; } = [];
}

// --- Factory / AIC ---
public sealed record FactoryBuildingPortEntry(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("isOutput")] int IsOutput,
    [property: JsonPropertyName("isPipe")] bool IsPipe);

public sealed record FactoryBuildingEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("bandwidth")] int Bandwidth,
    [property: JsonPropertyName("powerConsume")] long PowerConsume,
    [property: JsonPropertyName("needPower")] bool NeedPower,
    [property: JsonPropertyName("canDelete")] bool CanDelete,
    [property: JsonPropertyName("liquidEnabled")] bool LiquidEnabled = false,
    [property: JsonPropertyName("inputPorts")] List<FactoryBuildingPortEntry>? InputPorts = null,
    [property: JsonPropertyName("outputPorts")] List<FactoryBuildingPortEntry>? OutputPorts = null);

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

public sealed record FactoryMachineCrafterModeEntry(
    [property: JsonPropertyName("groupName")] string? GroupName,
    [property: JsonPropertyName("isEnvMode")] bool IsEnvMode,
    [property: JsonPropertyName("modeName")] string? ModeName);

public sealed record FactoryMachineCrafterEntry(
    [property: JsonPropertyName("modeMap")] List<FactoryMachineCrafterModeEntry>? ModeMap,
    [property: JsonPropertyName("modeUnlockDefaultMap")] Dictionary<string, bool>? ModeUnlockDefaultMap);

public sealed record FactoryPowerPoleRangeExtend(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("z")] int Z);

public sealed record FactoryPowerPoleEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("autoConnect")] bool AutoConnect,
    [property: JsonPropertyName("autoConnectLength")] float AutoConnectLength,
    [property: JsonPropertyName("defaultCanBeWireStart")] bool DefaultCanBeWireStart,
    [property: JsonPropertyName("defaultEnableDiffuser")] bool DefaultEnableDiffuser,
    [property: JsonPropertyName("rangeExtend")] FactoryPowerPoleRangeExtend? RangeExtend);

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

public sealed record FactoryBusVec3Int(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("z")] int Z);

public sealed record FactoryBusStructureEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("instKey")] string InstKey,
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("levelId")] string LevelId,
    [property: JsonPropertyName("regionId")] string? RegionId,
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("sceneId")] int SceneId,
    [property: JsonPropertyName("nodeType")] int NodeType,
    [property: JsonPropertyName("worldPosition")] FactoryBusVec3Int WorldPosition,
    [property: JsonPropertyName("worldRotation")] FactoryBusVec3Int WorldRotation,
    [property: JsonPropertyName("hasArc")] bool HasArc,
    [property: JsonPropertyName("arcPosition")] FactoryBusVec3Int? ArcPosition,
    [property: JsonPropertyName("minPoint")] FactoryBusVec3Int MinPoint,
    [property: JsonPropertyName("maxPoint")] FactoryBusVec3Int MaxPoint,
    [property: JsonPropertyName("size")] FactoryBusVec3Int Size,
    [property: JsonPropertyName("panelStoreGoodId")] string? PanelStoreGoodId = null);

public sealed record InteractiveFacWrapperEntry(
    [property: JsonPropertyName("interactiveTemplateId")] string InteractiveTemplateId,
    [property: JsonPropertyName("factoryInstIdPropertyKey")] int FactoryInstIdPropertyKey);

public sealed record ActionParamsWrapper(
    [property: JsonPropertyName("actionParams")] List<string>? ActionParams);

public sealed record FactoryPanelStoreEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("regionId")] string? RegionId,
    [property: JsonPropertyName("regionIndex")] int RegionIndex,
    [property: JsonPropertyName("goodType")] int GoodType,
    [property: JsonPropertyName("cost")] int Cost,
    [property: JsonPropertyName("currencyType")] string? CurrencyType = null,
    [property: JsonPropertyName("actions")] List<int>? Actions = null,
    [property: JsonPropertyName("actionParamsList")] List<ActionParamsWrapper>? ActionParamsList = null,
    [property: JsonPropertyName("busFreeShowCounts")] List<int>? BusFreeShowCounts = null,
    [property: JsonPropertyName("sortId")] int SortId = 0);

public sealed record FactorySewageTreatPlantLevelEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("cost")] int Cost = 0,
    [property: JsonPropertyName("domainDevExp")] int DomainDevExp = 0,
    [property: JsonPropertyName("action")] int Action = 0,
    [property: JsonPropertyName("actionParams")] List<string>? ActionParams = null);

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
    [property: JsonPropertyName("levelData")] Dictionary<string, RecycleBinLevelEntry>? LevelData = null,
    [property: JsonPropertyName("unlockCost")] int UnlockCost = 0,
    [property: JsonPropertyName("refreshMode")] int RefreshMode = 0,
    [property: JsonPropertyName("refreshParam")] int RefreshParam = 0);

public sealed record LevelId2RecycleBinsEntry(
    [property: JsonPropertyName("levelId")] string LevelId,
    [property: JsonPropertyName("recycleBinIds")] List<string>? RecycleBinIds);

public sealed record KiteStationLevelDetailEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("entrustSlotCnt")] int EntrustSlotCnt,
    [property: JsonPropertyName("upgradeQuestId")] string? UpgradeQuestId = null,
    [property: JsonPropertyName("costItemCount")] List<long>? CostItemCount = null,
    [property: JsonPropertyName("domainDevExp")] int DomainDevExp = 0);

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

public sealed record SettlementTradeItemEntry(
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("rewardMoneyCount")] int RewardMoneyCount,
    [property: JsonPropertyName("stmExp")] int StmExp);

public sealed record SettlementLevelEntry(
    [property: JsonPropertyName("bandwidth")] int Bandwidth,
    [property: JsonPropertyName("battleBuildingLimit")] int BattleBuildingLimit,
    [property: JsonPropertyName("travelPoleLimit")] int TravelPoleLimit = 5,
    [property: JsonPropertyName("moneyMax")] int MoneyMax = 0,
    [property: JsonPropertyName("upgradeMissionId")] string? UpgradeMissionId = null,
    [property: JsonPropertyName("levelUpExp")] long LevelUpExp = 0,
    [property: JsonPropertyName("moneyPeriod")] int MoneyPeriod = 0,
    [property: JsonPropertyName("isFinalMaxLevel")] bool IsFinalMaxLevel = false,
    [property: JsonPropertyName("versionStart")] string VersionStart = "",
    [property: JsonPropertyName("settlementTradeItemMap")] Dictionary<string, SettlementTradeItemEntry>? SettlementTradeItemMap = null);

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

// --- Equip ---
public sealed record EquipTableEntry(
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("minWearLv")] int MinWearLv,
    [property: JsonPropertyName("partType")] int PartType,
    [property: JsonPropertyName("suitID")] string? SuitId,
    [property: JsonPropertyName("domainId")] string? DomainId);

public sealed record EquipFormulaTableEntry(
    [property: JsonPropertyName("formulaId")] string FormulaId,
    [property: JsonPropertyName("outcomeEquipId")] string OutcomeEquipId,
    [property: JsonPropertyName("packId")] string? PackId,
    [property: JsonPropertyName("level")] string? Level,
    [property: JsonPropertyName("unlockType")] int UnlockType,
    [property: JsonPropertyName("unlockValue")] int UnlockValue);

public sealed record EquipEnhanceCostEntry(
    [property: JsonPropertyName("domainId")] string DomainId,
    [property: JsonPropertyName("consumeItemId")] string ConsumeItemId,
    [property: JsonPropertyName("consumeItemCnt")] int ConsumeItemCnt,
    [property: JsonPropertyName("allowPrimeItemIdList")] List<string>? AllowPrimeItemIdList,
    [property: JsonPropertyName("returnbackItemId")] string? ReturnbackItemId,
    [property: JsonPropertyName("returnbackItemCnt")] int ReturnbackItemCnt);

public sealed record EquipSuitEffectEntry(
    [property: JsonPropertyName("equipCnt")] int EquipCnt,
    [property: JsonPropertyName("skillID")] string SkillId,
    [property: JsonPropertyName("skillLv")] int SkillLv,
    [property: JsonPropertyName("suitID")] string SuitId,
    [property: JsonPropertyName("suitLogoName")] string? SuitLogoName = null,
    [property: JsonPropertyName("suitName")] I18nText? SuitName = null);

public sealed record EquipSuitTableEntry(
    [property: JsonPropertyName("equipList")] List<string>? EquipList,
    [property: JsonPropertyName("list")] List<EquipSuitEffectEntry>? List);

public sealed class EquipConstData
{
    [JsonPropertyName("enhanceEquipRarity")] public int EnhanceEquipRarity { get; init; } = 5;
    [JsonPropertyName("maxAttrEnhanceLevel")] public int MaxAttrEnhanceLevel { get; init; } = 3;
    [JsonPropertyName("maxEnhanceIngredientCount")] public int MaxEnhanceIngredientCount { get; init; } = 25;
}

// --- Gem ---
public sealed record GemTermTableEntry(
    [property: JsonPropertyName("gemTermId")] string GemTermId,
    [property: JsonPropertyName("isSkillTerm")] bool IsSkillTerm,
    [property: JsonPropertyName("sortOrder")] int SortOrder,
    [property: JsonPropertyName("tagId")] string TagId,
    [property: JsonPropertyName("termType")] int TermType,
    [property: JsonPropertyName("tagName")] I18nText? TagName = null);

public sealed class GemConstData
{
    [JsonPropertyName("enhanceCostGemRarity")] public int EnhanceCostGemRarity { get; init; } = 5;
    [JsonPropertyName("gemEnhancementItemId")] public string GemEnhancementItemId { get; init; } = "item_wpngem_enhance_dust";
    [JsonPropertyName("gemEnhancementItemRefundNum")] public int GemEnhancementItemRefundNum { get; init; } = 10;
}

public sealed record GemEnhanceRuleEntry(
    [property: JsonPropertyName("costEnhancementItem")] int CostEnhancementItem,
    [property: JsonPropertyName("probStateName")] string ProbStateName,
    [property: JsonPropertyName("successProbality")] int SuccessProbality,
    [property: JsonPropertyName("termCost")] int TermCost);

public sealed record GemEnhanceTableEntry(
    [property: JsonPropertyName("list")] List<GemEnhanceRuleEntry>? List);

public sealed record GemDismantleDomainEntry(
    [property: JsonPropertyName("domainId")] string DomainId,
    [property: JsonPropertyName("goldId")] string GoldId,
    [property: JsonPropertyName("goldNum")] int GoldNum,
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("itemNum")] int ItemNum);

public sealed record GemDismantleTableEntry(
    [property: JsonPropertyName("list")] Dictionary<string, GemDismantleDomainEntry>? List);

// --- Spaceship ---
public sealed class SpaceshipConstData
{
    [JsonPropertyName("controlCenterRoomId")] public string ControlCenterRoomId { get; init; } = "control_center";
    [JsonPropertyName("guestRoomId")] public string GuestRoomId { get; init; } = "guest_room";
    [JsonPropertyName("guestRoomClueExtensionId")] public string GuestRoomClueExtensionId { get; init; } = "guest_room_clue_extension";
    [JsonPropertyName("defaultBuiltRooms")] public List<string> DefaultBuiltRooms { get; init; } = ["control_center"];
    [JsonPropertyName("creditItemId")] public string CreditItemId { get; init; } = "item_spaceship_credit";
    [JsonPropertyName("infoTokenItemId")] public string InfoTokenItemId { get; init; } = "item_spaceship_intelligence";
    [JsonPropertyName("musicPlayerDefaultMusic")] public string MusicPlayerDefaultMusic { get; init; } = "item_music_fac_dijiang";
    [JsonPropertyName("maxPhysicalStrength")] public int MaxPhysicalStrength { get; init; } = 10000;
    [JsonPropertyName("maxFavorability")] public int MaxFavorability { get; init; } = 1500;
    [JsonPropertyName("charRecvGiftMaxCountPerDay")] public int CharRecvGiftMaxCountPerDay { get; init; } = 9;
    [JsonPropertyName("growCabinBoxCount")] public int GrowCabinBoxCount { get; init; } = 9;
    [JsonPropertyName("spaceshipGuestRoomClueTypeTotalCount")] public int SpaceshipGuestRoomClueTypeTotalCount { get; init; } = 7;
    [JsonPropertyName("clueCollectPointMaxValue")] public long ClueCollectPointMaxValue { get; init; } = 8800000;
    [JsonPropertyName("clueExpireDuration")] public long ClueExpireDuration { get; init; } = 864000;
    [JsonPropertyName("spaceshipGuestRoomInformationExchangeDuration")] public long SpaceshipGuestRoomInformationExchangeDuration { get; init; } = 72000;
    [JsonPropertyName("selfClueStorageMaxCount")] public int SelfClueStorageMaxCount { get; init; } = 20;
    [JsonPropertyName("nonSelfClueStorageMaxCount")] public int NonSelfClueStorageMaxCount { get; init; } = 100;
    [JsonPropertyName("charExhibitionMaxCount")] public int CharExhibitionMaxCount { get; init; } = 6;
    [JsonPropertyName("charPictureMaxCount")] public int CharPictureMaxCount { get; init; } = 5;
    [JsonPropertyName("claymoresExhibitionMaxCount")] public int ClaymoresExhibitionMaxCount { get; init; } = 3;
    [JsonPropertyName("lanceExhibitionMaxCount")] public int LanceExhibitionMaxCount { get; init; } = 3;
    [JsonPropertyName("pistolExhibitionMaxCount")] public int PistolExhibitionMaxCount { get; init; } = 4;
    [JsonPropertyName("swordExhibitionMaxCount")] public int SwordExhibitionMaxCount { get; init; } = 4;
    [JsonPropertyName("wandExhibitionMaxCount")] public int WandExhibitionMaxCount { get; init; } = 4;
    [JsonPropertyName("dailyAddCreditCnt")] public int DailyAddCreditCnt { get; init; } = 300;
    [JsonPropertyName("helpOthersCountLimit")] public int HelpOthersCountLimit { get; init; } = 5;
    [JsonPropertyName("joinInfoExchangeCountLimit")] public int JoinInfoExchangeCountLimit { get; init; } = 5;
    [JsonPropertyName("autoSwitchDefaultStartTs")] public long AutoSwitchDefaultStartTs { get; init; }
    [JsonPropertyName("autoSwitchDefaultEndTs")] public long AutoSwitchDefaultEndTs { get; init; } = 43200;
    [JsonPropertyName("baseSceneName")] public string BaseSceneName { get; init; } = "base01_lv001";
    [JsonPropertyName("visitSceneName")] public string VisitSceneName { get; init; } = "base01_lv003";
}

public sealed record SpaceshipRoomTypeEntry(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("allowBuildType")] int AllowBuildType,
    [property: JsonPropertyName("name")] I18nText? Name,
    [property: JsonPropertyName("sortId")] int SortId);

public sealed record SpaceshipRoomLvEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("costItems")] List<ItemCountEntry>? CostItems,
    [property: JsonPropertyName("conditionType")] int ConditionType,
    [property: JsonPropertyName("parameter1")] GameMechanicParamEntry? Parameter1,
    [property: JsonPropertyName("progressToCompare")] int ProgressToCompare);

public sealed record SpaceshipManufactureFormulaEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("outcomeItemId")] string OutcomeItemId,
    [property: JsonPropertyName("perCapacity")] int PerCapacity,
    [property: JsonPropertyName("rarity")] int Rarity,
    [property: JsonPropertyName("roomAttrType")] int RoomAttrType,
    [property: JsonPropertyName("totalProgress")] long TotalProgress);

public sealed record SpaceshipGrowCabinFormulaEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("outcomeItemId")] string OutcomeItemId,
    [property: JsonPropertyName("outcomeItemCount")] int OutcomeItemCount,
    [property: JsonPropertyName("seedFormulaId")] string? SeedFormulaId,
    [property: JsonPropertyName("seedItemId")] string? SeedItemId,
    [property: JsonPropertyName("seedItemCount")] int SeedItemCount,
    [property: JsonPropertyName("roomAttrType")] int RoomAttrType,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("totalProgress")] long TotalProgress,
    [property: JsonPropertyName("rarity")] int Rarity);

// --- KiteStation ---
public sealed class KiteStationConstData
{
    [JsonPropertyName("ksRefreshInterval")] public int KsRefreshInterval { get; init; } = 2;
}

public sealed record KiteStationRewardItemEntry(
    [property: JsonPropertyName("collectionCnt")] int CollectionCnt,
    [property: JsonPropertyName("kiteStation")] string KiteStation,
    [property: JsonPropertyName("rewardId")] string RewardId);

public sealed record KiteStationRewardTableEntry(
    [property: JsonPropertyName("rewardList")] List<KiteStationRewardItemEntry>? RewardList);

// --- DomainDepot ---
public sealed class DomainDepotConstData
{
    [JsonPropertyName("dailyTakeDelegateCount")] public int DailyTakeDelegateCount { get; init; } = 3;
    [JsonPropertyName("delegateExtraRewardCreditCount")] public int DelegateExtraRewardCreditCount { get; init; } = 30;
    [JsonPropertyName("delegateRewardTimeoutDayCount")] public int DelegateRewardTimeoutDayCount { get; init; } = 30;
    [JsonPropertyName("depositRatio")] public int DepositRatio { get; init; } = 30;
    [JsonPropertyName("expireFinalPaymentRatio")] public int ExpireFinalPaymentRatio { get; init; } = 50;
    [JsonPropertyName("expireTime")] public int ExpireTime { get; init; } = 3;
    [JsonPropertyName("nonConfigDepotBaseItemLimit")] public int NonConfigDepotBaseItemLimit { get; init; } = 10000;
    [JsonPropertyName("depotDeliverMissionId")] public string DepotDeliverMissionId { get; init; } = "f1m25";
}

public sealed record DomainDepotLevelDetailEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("costDomainMoney")] long CostDomainMoney,
    [property: JsonPropertyName("extraDepotLimit")] int ExtraDepotLimit,
    [property: JsonPropertyName("deliverItemTypeList")] List<int>? DeliverItemTypeList,
    [property: JsonPropertyName("deliverPackTypeList")] List<int>? DeliverPackTypeList,
    [property: JsonPropertyName("isFinalMaxLevel")] bool IsFinalMaxLevel);

public sealed record DomainDepotLevelTableEntry(
    [property: JsonPropertyName("levelList")] Dictionary<string, DomainDepotLevelDetailEntry>? LevelList);

// --- Mail ---
public sealed record MailSenderEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("senderIcon")] string? SenderIcon,
    [property: JsonPropertyName("senderName")] I18nText? SenderName);

public sealed record MailTemplateEntry(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("duration")] long Duration,
    [property: JsonPropertyName("mailContent")] I18nText? MailContent,
    [property: JsonPropertyName("rewardId")] string? RewardId,
    [property: JsonPropertyName("senderId")] string? SenderId,
    [property: JsonPropertyName("title")] I18nText? Title,
    [property: JsonPropertyName("type")] int Type);

// --- Soil / World Energy Point / Domain Shop / Adventure / CheckIn ---
public sealed record SoilMgrLevelEntry(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("levelUpCost")] int LevelUpCost,
    [property: JsonPropertyName("depotCapacity")] int DepotCapacity,
    [property: JsonPropertyName("autoHarvest")] bool AutoHarvest,
    [property: JsonPropertyName("autoReclaim")] bool AutoReclaim,
    [property: JsonPropertyName("enableMutation")] bool EnableMutation,
    [property: JsonPropertyName("enableNeighborIncrease")] bool EnableNeighborIncrease,
    [property: JsonPropertyName("unlockInnLevel")] int UnlockInnLevel);

public sealed record SoilMgrEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("sceneId")] string SceneId,
    [property: JsonPropertyName("panelIndex")] int PanelIndex,
    [property: JsonPropertyName("levelUpMoney")] string LevelUpMoney,
    [property: JsonPropertyName("levelList")] List<SoilMgrLevelEntry>? LevelList);

public sealed class WorldEnergyPointConstData
{
    [JsonPropertyName("worldLevelEnergyPointFull")] public int WorldLevelEnergyPointFull { get; init; } = 4;
    [JsonPropertyName("worldLevelEnergyPointWeakTimes")] public int WorldLevelEnergyPointWeakTimes { get; init; } = 10;
}

public sealed record WorldEnergyPointGroupEntry(
    [property: JsonPropertyName("gameGroupId")] string GameGroupId,
    [property: JsonPropertyName("firstPassRewardId")] string? FirstPassRewardId,
    [property: JsonPropertyName("gemCustomItemId")] string? GemCustomItemId,
    [property: JsonPropertyName("gemRandId")] string? GemRandId,
    [property: JsonPropertyName("primAttrTermIds")] List<string>? PrimAttrTermIds,
    [property: JsonPropertyName("secAttrTermIds")] List<string>? SecAttrTermIds,
    [property: JsonPropertyName("skillTermIds")] List<string>? SkillTermIds,
    [property: JsonPropertyName("worldLevel2GameMechanicsIdMap")] Dictionary<string, string>? WorldLevel2GameMechanicsIdMap);

public sealed record WorldEnergyPointEntry(
    [property: JsonPropertyName("gameMechanicsId")] string GameMechanicsId,
    [property: JsonPropertyName("costStamina")] int CostStamina,
    [property: JsonPropertyName("regularItemIds")] List<string>? RegularItemIds,
    [property: JsonPropertyName("regularItemCount")] List<int>? RegularItemCount,
    [property: JsonPropertyName("probGemItemIds")] List<string>? ProbGemItemIds,
    [property: JsonPropertyName("worldLevel")] int WorldLevel,
    [property: JsonPropertyName("gameGroupId")] string? GameGroupId,
    [property: JsonPropertyName("levelId")] string? LevelId);

public sealed record ShopGroupDomainEntry(
    [property: JsonPropertyName("domainId")] string DomainId,
    [property: JsonPropertyName("channelPartnerList")] List<string>? ChannelPartnerList);

public sealed record DailyActivationRewardEntry(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("activation")] int Activation,
    [property: JsonPropertyName("rewardId")] string RewardId);

public sealed record AdventureTaskEntry(
    [property: JsonPropertyName("adventureTaskId")] string TaskId,
    [property: JsonPropertyName("taskType")] int TaskType,
    [property: JsonPropertyName("adventureBookStage")] int AdventureBookStage,
    [property: JsonPropertyName("rewardId")] string? RewardId);

public sealed record AdventureBookStageRewardEntry(
    [property: JsonPropertyName("adventureBookStage")] int AdventureBookStage,
    [property: JsonPropertyName("rewardId")] string? RewardId,
    [property: JsonPropertyName("taskIds")] List<string>? TaskIds);

public sealed record CheckInStageEntry(
    [property: JsonPropertyName("activityId")] string ActivityId,
    [property: JsonPropertyName("day")] int Day,
    [property: JsonPropertyName("rewardId")] string? RewardId,
    [property: JsonPropertyName("charId")] string? CharId,
    [property: JsonPropertyName("weaponId")] string? WeaponId,
    [property: JsonPropertyName("isKeyReward")] bool IsKeyReward,
    [property: JsonPropertyName("isPopup")] bool IsPopup);

public sealed record CheckInRewardTableEntry(
    [property: JsonPropertyName("stageList")] List<CheckInStageEntry>? StageList);

public sealed record ActivityTableEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("panelId")] string? PanelId,
    [property: JsonPropertyName("popUpPanelId")] string? PopUpPanelId,
    [property: JsonPropertyName("sortId")] int SortId,
    [property: JsonPropertyName("timeId")] string? TimeId = null,
    [property: JsonPropertyName("name")] I18nText? Name = null);

public sealed record TimeRangeWindow(
    [property: JsonPropertyName("openTime")] string? OpenTime,
    [property: JsonPropertyName("closeTime")] string? CloseTime);

public sealed record TimeRangeTableEntry(
    [property: JsonPropertyName("timeRangeList")] List<TimeRangeWindow>? TimeRangeList);

public sealed record ItemTypeEntry(
    [property: JsonPropertyName("itemType")] int ItemType,
    [property: JsonPropertyName("storageSpace")] int StorageSpace,
    [property: JsonPropertyName("valuableTabType")] int ValuableTabType);

public sealed record ValuableDepotEntry(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("gridLimit")] int GridLimit,
    [property: JsonPropertyName("isHidden")] bool IsHidden,
    [property: JsonPropertyName("storageItemType")] List<int>? StorageItemType);

public sealed record BattlePassSeasonEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("levelGroupId")] string? LevelGroupId,
    [property: JsonPropertyName("maxLevel")] int MaxLevel);

public sealed record BattlePassTrackEntry(
    [property: JsonPropertyName("trackId")] string TrackId,
    [property: JsonPropertyName("trackType")] int TrackType,
    [property: JsonPropertyName("bpExpUpRatio")] int BpExpUpRatio);

public sealed record BattlePassTaskLabelEntry(
    [property: JsonPropertyName("labelId")] string LabelId,
    [property: JsonPropertyName("sortId")] int SortId,
    [property: JsonPropertyName("isLifeTime")] bool IsLifeTime);

public sealed record BattlePassTaskGroupEntry(
    [property: JsonPropertyName("groupId")] string GroupId,
    [property: JsonPropertyName("labelId")] string? LabelId,
    [property: JsonPropertyName("isDefault")] bool IsDefault,
    [property: JsonPropertyName("sortId")] int SortId);

public sealed record BattlePassTaskEntry(
    [property: JsonPropertyName("taskId")] string? TaskId,
    [property: JsonPropertyName("groupId")] string? GroupId,
    [property: JsonPropertyName("addexp")] int AddExp,
    [property: JsonPropertyName("defaultEnable")] bool DefaultEnable);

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
    public DungeonConstData DungeonConst { get; private set; } = new();
    public IReadOnlyDictionary<string, DungeonSeriesEntry> DungeonSeries { get; private set; } = FrozenDictionary<string, DungeonSeriesEntry>.Empty;
    public IReadOnlyDictionary<string, EnemyTableEntry> Enemies { get; private set; } = FrozenDictionary<string, EnemyTableEntry>.Empty;

    public IReadOnlyDictionary<string, FactoryBuildingEntry> FactoryBuildings { get; private set; } = FrozenDictionary<string, FactoryBuildingEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryHubEntry> FactoryHubs { get; private set; } = FrozenDictionary<string, FactoryHubEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryPowerStationEntry> FactoryPowerStations { get; private set; } = FrozenDictionary<string, FactoryPowerStationEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryManualCraftEntry> FactoryManualCrafts { get; private set; } = FrozenDictionary<string, FactoryManualCraftEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryHubCraftEntry> FactoryHubCrafts { get; private set; } = FrozenDictionary<string, FactoryHubCraftEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryMachineCraftEntry> FactoryMachineCrafts { get; private set; } = FrozenDictionary<string, FactoryMachineCraftEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryMachineCrafterEntry> FactoryMachineCrafters { get; private set; } = FrozenDictionary<string, FactoryMachineCrafterEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryPowerPoleEntry> FactoryPowerPoles { get; private set; } = FrozenDictionary<string, FactoryPowerPoleEntry>.Empty;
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
    public IReadOnlyDictionary<string, FactoryBusStructureEntry> FactoryBusStructures { get; private set; } = FrozenDictionary<string, FactoryBusStructureEntry>.Empty;
    public IReadOnlyDictionary<string, InteractiveFacWrapperEntry> InteractiveFacWrappers { get; private set; } = FrozenDictionary<string, InteractiveFacWrapperEntry>.Empty;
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

    public IReadOnlyDictionary<string, EquipTableEntry> Equips { get; private set; } = FrozenDictionary<string, EquipTableEntry>.Empty;
    public IReadOnlyDictionary<string, EquipFormulaTableEntry> EquipFormulas { get; private set; } = FrozenDictionary<string, EquipFormulaTableEntry>.Empty;
    public IReadOnlyDictionary<string, EquipEnhanceCostEntry> EquipEnhanceCosts { get; private set; } = FrozenDictionary<string, EquipEnhanceCostEntry>.Empty;
    public IReadOnlyDictionary<string, EquipSuitTableEntry> EquipSuits { get; private set; } = FrozenDictionary<string, EquipSuitTableEntry>.Empty;
    public EquipConstData EquipConst { get; private set; } = new();

    public IReadOnlyDictionary<string, GemTermTableEntry> GemTerms { get; private set; } = FrozenDictionary<string, GemTermTableEntry>.Empty;
    public GemConstData GemConst { get; private set; } = new();
    public IReadOnlyDictionary<string, GemEnhanceTableEntry> GemEnhanceRules { get; private set; } = FrozenDictionary<string, GemEnhanceTableEntry>.Empty;
    public IReadOnlyDictionary<string, GemDismantleTableEntry> GemDismantleRules { get; private set; } = FrozenDictionary<string, GemDismantleTableEntry>.Empty;

    public SpaceshipConstData SpaceshipConst { get; private set; } = new();
    public IReadOnlyDictionary<int, SpaceshipRoomTypeEntry> SpaceshipRoomTypes { get; private set; } = FrozenDictionary<int, SpaceshipRoomTypeEntry>.Empty;
    public IReadOnlyDictionary<string, SpaceshipRoomLvEntry> SpaceshipRoomLevels { get; private set; } = FrozenDictionary<string, SpaceshipRoomLvEntry>.Empty;
    public IReadOnlyDictionary<string, SpaceshipManufactureFormulaEntry> SpaceshipManufactureFormulas { get; private set; } = FrozenDictionary<string, SpaceshipManufactureFormulaEntry>.Empty;
    public IReadOnlyDictionary<string, SpaceshipGrowCabinFormulaEntry> SpaceshipGrowCabinFormulas { get; private set; } = FrozenDictionary<string, SpaceshipGrowCabinFormulaEntry>.Empty;

    public KiteStationConstData KiteStationConst { get; private set; } = new();
    public IReadOnlyDictionary<string, KiteStationRewardTableEntry> KiteStationRewards { get; private set; } = FrozenDictionary<string, KiteStationRewardTableEntry>.Empty;

    public DomainDepotConstData DomainDepotConst { get; private set; } = new();
    public IReadOnlyDictionary<string, DomainDepotLevelTableEntry> DomainDepotLevels { get; private set; } = FrozenDictionary<string, DomainDepotLevelTableEntry>.Empty;

    public IReadOnlyDictionary<string, LevelId2RecycleBinsEntry> LevelId2RecycleBins { get; private set; } = FrozenDictionary<string, LevelId2RecycleBinsEntry>.Empty;

    public IReadOnlyDictionary<string, MailSenderEntry> MailSenders { get; private set; } = FrozenDictionary<string, MailSenderEntry>.Empty;
    public IReadOnlyDictionary<string, MailTemplateEntry> MailTemplates { get; private set; } = FrozenDictionary<string, MailTemplateEntry>.Empty;

    public IReadOnlyDictionary<string, SoilMgrEntry> SoilMgrs { get; private set; } = FrozenDictionary<string, SoilMgrEntry>.Empty;
    public WorldEnergyPointConstData WorldEnergyPointConst { get; private set; } = new();
    public IReadOnlyDictionary<string, WorldEnergyPointGroupEntry> WorldEnergyPointGroups { get; private set; } = FrozenDictionary<string, WorldEnergyPointGroupEntry>.Empty;
    public IReadOnlyDictionary<string, WorldEnergyPointEntry> WorldEnergyPoints { get; private set; } = FrozenDictionary<string, WorldEnergyPointEntry>.Empty;
    public IReadOnlyDictionary<string, ShopGroupDomainEntry> ShopGroupDomains { get; private set; } = FrozenDictionary<string, ShopGroupDomainEntry>.Empty;
    public IReadOnlyDictionary<int, DailyActivationRewardEntry> DailyActivationRewards { get; private set; } = FrozenDictionary<int, DailyActivationRewardEntry>.Empty;
    public IReadOnlyDictionary<string, AdventureTaskEntry> AdventureTasks { get; private set; } = FrozenDictionary<string, AdventureTaskEntry>.Empty;
    public IReadOnlyDictionary<int, AdventureBookStageRewardEntry> AdventureBookStageRewards { get; private set; } = FrozenDictionary<int, AdventureBookStageRewardEntry>.Empty;
    public IReadOnlyDictionary<string, CheckInRewardTableEntry> CheckInRewards { get; private set; } = FrozenDictionary<string, CheckInRewardTableEntry>.Empty;
    public IReadOnlyDictionary<string, ActivityTableEntry> Activities { get; private set; } = FrozenDictionary<string, ActivityTableEntry>.Empty;
    public IReadOnlyDictionary<string, TimeRangeTableEntry> TimeRanges { get; private set; } = FrozenDictionary<string, TimeRangeTableEntry>.Empty;
    public IReadOnlyDictionary<int, ItemTypeEntry> ItemTypes { get; private set; } = FrozenDictionary<int, ItemTypeEntry>.Empty;
    public IReadOnlyDictionary<int, ValuableDepotEntry> ValuableDepots { get; private set; } = FrozenDictionary<int, ValuableDepotEntry>.Empty;
    public IReadOnlyDictionary<int, int> ItemTypeToDepot { get; private set; } = FrozenDictionary<int, int>.Empty;
    public IReadOnlyDictionary<string, BattlePassSeasonEntry> BattlePassSeasons { get; private set; } = FrozenDictionary<string, BattlePassSeasonEntry>.Empty;
    public IReadOnlyDictionary<string, BattlePassTrackEntry> BattlePassTracks { get; private set; } = FrozenDictionary<string, BattlePassTrackEntry>.Empty;
    public IReadOnlyDictionary<string, BattlePassTaskLabelEntry> BattlePassTaskLabels { get; private set; } = FrozenDictionary<string, BattlePassTaskLabelEntry>.Empty;
    public IReadOnlyDictionary<string, BattlePassTaskGroupEntry> BattlePassTaskGroups { get; private set; } = FrozenDictionary<string, BattlePassTaskGroupEntry>.Empty;
    public IReadOnlyDictionary<string, BattlePassTaskEntry> BattlePassTasks { get; private set; } = FrozenDictionary<string, BattlePassTaskEntry>.Empty;
    public IReadOnlyDictionary<string, string> ShopDomainIdToGroupId { get; private set; } = FrozenDictionary<string, string>.Empty;

    public string GetLatestBpSeasonId() =>
        BattlePassSeasons.Keys.OrderByDescending(k => k, StringComparer.Ordinal).FirstOrDefault() ?? "bp_08";

    public IReadOnlyList<string> GetDefaultBpTaskIds(string seasonId)
    {
        var prefix = seasonId + "_";
        var candidates = BattlePassTasks
            .Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal) && kv.Value.DefaultEnable)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key)
            .ToList();
        if (candidates.Count == 0)
        {
            candidates = BattlePassTasks.Keys
                .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
        }
        return candidates;
    }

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
        var tDungeonConst = LoadOptionalAsync<DungeonConstData>(Path.Combine(extractedDir, "DungeonConst.json"), ct);
        var tDungeonSeries = LoadOptionalDictAsync<DungeonSeriesEntry>(Path.Combine(extractedDir, "DungeonSeriesTable.json"), ct);
        var tEnemies = LoadOptionalDictAsync<EnemyTableEntry>(Path.Combine(extractedDir, "EnemyTable.json"), ct);

        var tFacBld = LoadOptionalDictAsync<FactoryBuildingEntry>(Path.Combine(extractedDir, "FactoryBuildingTable.json"), ct);
        var tFacHub = LoadOptionalDictAsync<FactoryHubEntry>(Path.Combine(extractedDir, "FactoryHubTable.json"), ct);
        var tFacPwr = LoadOptionalDictAsync<FactoryPowerStationEntry>(Path.Combine(extractedDir, "FactoryPowerStationTable.json"), ct);
        var tFacMan = LoadOptionalDictAsync<FactoryManualCraftEntry>(Path.Combine(extractedDir, "FactoryManualCraftTable.json"), ct);
        var tFacHubC = LoadOptionalDictAsync<FactoryHubCraftEntry>(Path.Combine(extractedDir, "FactoryHubCraftTable.json"), ct);
        var tFacMach = LoadOptionalDictAsync<FactoryMachineCraftEntry>(Path.Combine(extractedDir, "FactoryMachineCraftTable.json"), ct);
        var tFacMachCrafter = LoadOptionalDictAsync<FactoryMachineCrafterEntry>(Path.Combine(extractedDir, "FactoryMachineCrafterTable.json"), ct);
        var tFacPowerPole = LoadOptionalDictAsync<FactoryPowerPoleEntry>(Path.Combine(extractedDir, "FactoryPowerPoleTable.json"), ct);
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
        var tFacBusStructures = LoadOptionalDictAsync<FactoryBusStructureEntry>(Path.Combine(extractedDir, "FactoryBusStructureTable.json"), ct);
        var tFacWrappers = LoadOptionalDictAsync<InteractiveFacWrapperEntry>(Path.Combine(extractedDir, "InteractiveFacWrapperTable.json"), ct);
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

        var tEquips = LoadOptionalDictAsync<EquipTableEntry>(Path.Combine(extractedDir, "EquipTable.json"), ct);
        var tEquipFormulas = LoadOptionalDictAsync<EquipFormulaTableEntry>(Path.Combine(extractedDir, "EquipFormulaTable.json"), ct);
        var tEquipEnhanceCosts = LoadOptionalDictAsync<EquipEnhanceCostEntry>(Path.Combine(extractedDir, "EquipEnhanceCostTable.json"), ct);
        var tEquipSuits = LoadOptionalDictAsync<EquipSuitTableEntry>(Path.Combine(extractedDir, "EquipSuitTable.json"), ct);
        var tEquipConst = LoadOptionalAsync<EquipConstData>(Path.Combine(extractedDir, "EquipConst.json"), ct);

        var tGemTerms = LoadOptionalDictAsync<GemTermTableEntry>(Path.Combine(extractedDir, "GemTable.json"), ct);
        var tGemConst = LoadOptionalAsync<GemConstData>(Path.Combine(extractedDir, "GemConst.json"), ct);
        var tGemEnhance = LoadOptionalDictAsync<GemEnhanceTableEntry>(Path.Combine(extractedDir, "GemEnhanceTable.json"), ct);
        var tGemDismantle = LoadOptionalDictAsync<GemDismantleTableEntry>(Path.Combine(extractedDir, "GemDismantleTable.json"), ct);

        var tSpConst = LoadOptionalAsync<SpaceshipConstData>(Path.Combine(extractedDir, "SpaceshipConst.json"), ct);
        var tSpRoomTypes = LoadOptionalIntDictAsync<SpaceshipRoomTypeEntry>(Path.Combine(extractedDir, "SpaceshipRoomTypeTable.json"), ct);
        var tSpRoomLvs = LoadOptionalDictAsync<SpaceshipRoomLvEntry>(Path.Combine(extractedDir, "SpaceshipRoomLvTable.json"), ct);
        var tSpMfg = LoadOptionalDictAsync<SpaceshipManufactureFormulaEntry>(Path.Combine(extractedDir, "SpaceshipManufactureFormulaTable.json"), ct);
        var tSpGrow = LoadOptionalDictAsync<SpaceshipGrowCabinFormulaEntry>(Path.Combine(extractedDir, "SpaceshipGrowCabinFormulaTable.json"), ct);

        var tKsConst = LoadOptionalAsync<KiteStationConstData>(Path.Combine(extractedDir, "KiteStationConst.json"), ct);
        var tKsRewards = LoadOptionalDictAsync<KiteStationRewardTableEntry>(Path.Combine(extractedDir, "KiteStationRewardTable.json"), ct);

        var tDdConst = LoadOptionalAsync<DomainDepotConstData>(Path.Combine(extractedDir, "DomainDepotConst.json"), ct);
        var tDdLevels = LoadOptionalDictAsync<DomainDepotLevelTableEntry>(Path.Combine(extractedDir, "DomainDepotLevelTable.json"), ct);

        var tLv2Rb = LoadOptionalDictAsync<LevelId2RecycleBinsEntry>(Path.Combine(extractedDir, "LevelId2RecycleBinsTable.json"), ct);

        var tMailSenders = LoadOptionalDictAsync<MailSenderEntry>(Path.Combine(extractedDir, "MailSenderTable.json"), ct);
        var tMailTemplates = LoadOptionalDictAsync<MailTemplateEntry>(Path.Combine(extractedDir, "MailTemplateTable.json"), ct);

        var tSoilMgrs = LoadOptionalDictAsync<SoilMgrEntry>(Path.Combine(extractedDir, "SoilMgrTable.json"), ct);
        var tWepConst = LoadOptionalAsync<WorldEnergyPointConstData>(Path.Combine(extractedDir, "WorldEnergyPointConst.json"), ct);
        var tWepGroups = LoadOptionalDictAsync<WorldEnergyPointGroupEntry>(Path.Combine(extractedDir, "WorldEnergyPointGroupTable.json"), ct);
        var tWepPoints = LoadOptionalDictAsync<WorldEnergyPointEntry>(Path.Combine(extractedDir, "WorldEnergyPointTable.json"), ct);
        var tShopGroupDomains = LoadOptionalDictAsync<ShopGroupDomainEntry>(Path.Combine(extractedDir, "ShopGroupDomainTable.json"), ct);
        var tDailyActRewards = LoadOptionalIntDictAsync<DailyActivationRewardEntry>(Path.Combine(extractedDir, "DailyActivationRewardTable.json"), ct);
        var tAdvTasks = LoadOptionalDictAsync<AdventureTaskEntry>(Path.Combine(extractedDir, "AdventureTaskTable.json"), ct);
        var tAdvBookRewards = LoadOptionalIntDictAsync<AdventureBookStageRewardEntry>(Path.Combine(extractedDir, "AdventureBookStageRewardTable.json"), ct);
        var tCheckInRewards = LoadOptionalDictAsync<CheckInRewardTableEntry>(Path.Combine(extractedDir, "CheckInRewardTable.json"), ct);
        var tActivities = LoadOptionalDictAsync<ActivityTableEntry>(Path.Combine(extractedDir, "ActivityTable.json"), ct);
        var tTimeRanges = LoadOptionalDictAsync<TimeRangeTableEntry>(Path.Combine(extractedDir, "TimeRangeTable.json"), ct);
        var tItemTypes = LoadOptionalIntDictAsync<ItemTypeEntry>(Path.Combine(extractedDir, "ItemTypeTable.json"), ct);
        var tValuableDepots = LoadOptionalIntDictAsync<ValuableDepotEntry>(Path.Combine(extractedDir, "ValuableDepot.json"), ct);
        var tBpSeasons = LoadOptionalDictAsync<BattlePassSeasonEntry>(Path.Combine(extractedDir, "BattlePassSeasonTable.json"), ct);
        var tBpTracks = LoadOptionalDictAsync<BattlePassTrackEntry>(Path.Combine(extractedDir, "BattlePassTrackTable.json"), ct);
        var tBpLabels = LoadOptionalDictAsync<BattlePassTaskLabelEntry>(Path.Combine(extractedDir, "BattlePassTaskLabelTable.json"), ct);
        var tBpGroups = LoadOptionalDictAsync<BattlePassTaskGroupEntry>(Path.Combine(extractedDir, "BattlePassTaskGroupTable.json"), ct);
        var tBpTasks = LoadOptionalDictAsync<BattlePassTaskEntry>(Path.Combine(extractedDir, "BattlePassTaskTable.json"), ct);

        await Task.WhenAll(
            tItems, tMoneyEx, tCharExp, tWpnExp, tAp, tChests,
            tCharLv, tCharBreak, tCharPot, tWpnUp, tWpnBrk,
            tShops, tShopGoods, tRewards, tDrops,
            tMissions, tQuests, tAdvLv, tAdvWlv,
            tDungeons, tDungeonConst, tDungeonSeries, tEnemies,
            tFacBld, tFacHub, tFacPwr, tFacMan, tFacHubC, tFacMach, tFacMachCrafter, tFacPowerPole, tSttGrp, tSttLay, tSttCat, tSttNod,
            tDoodadGrp, tMapReg, tMapMarkTemps, tMapIds, tLvBasic, tFacPanels, tFacBusStructures, tFacWrappers, tFacNodeTypes, tFacPanelStores,
            tFacSewage, tRecycleBins, tKiteStations, tSceneAreas, tSettlements, tDomainDepots,
            tMissionExtra, tAdvWlvUnlock, tGameMechCond, tSkipFac, tAdvTaskGrp,
            tEquips, tEquipFormulas, tEquipEnhanceCosts, tEquipSuits, tEquipConst,
            tGemTerms, tGemConst, tGemEnhance, tGemDismantle,
            tSpConst, tSpRoomTypes, tSpRoomLvs, tSpMfg, tSpGrow,
            tKsConst, tKsRewards, tDdConst, tDdLevels, tLv2Rb, tMailSenders, tMailTemplates,
            tSoilMgrs, tWepConst, tWepGroups, tWepPoints, tShopGroupDomains,
            tDailyActRewards, tAdvTasks, tAdvBookRewards, tCheckInRewards, tActivities, tTimeRanges,
            tItemTypes, tValuableDepots, tBpSeasons, tBpTracks, tBpLabels, tBpGroups, tBpTasks);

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
        DungeonConst = tDungeonConst.Result ?? new DungeonConstData();
        DungeonSeries = tDungeonSeries.Result;
        Enemies = tEnemies.Result;

        FactoryBuildings = tFacBld.Result;
        FactoryHubs = tFacHub.Result;
        FactoryPowerStations = tFacPwr.Result;
        FactoryManualCrafts = tFacMan.Result;
        FactoryHubCrafts = tFacHubC.Result;
        FactoryMachineCrafts = tFacMach.Result;
        FactoryMachineCrafters = tFacMachCrafter.Result;
        FactoryPowerPoles = tFacPowerPole.Result;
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
        FactoryBusStructures = tFacBusStructures.Result;
        InteractiveFacWrappers = tFacWrappers.Result;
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

        Equips = tEquips.Result;
        EquipFormulas = tEquipFormulas.Result;
        EquipEnhanceCosts = tEquipEnhanceCosts.Result;
        EquipSuits = tEquipSuits.Result;
        EquipConst = tEquipConst.Result ?? new EquipConstData();

        GemTerms = tGemTerms.Result;
        GemConst = tGemConst.Result ?? new GemConstData();
        GemEnhanceRules = tGemEnhance.Result;
        GemDismantleRules = tGemDismantle.Result;

        SpaceshipConst = tSpConst.Result ?? new SpaceshipConstData();
        SpaceshipRoomTypes = tSpRoomTypes.Result;
        SpaceshipRoomLevels = tSpRoomLvs.Result;
        SpaceshipManufactureFormulas = tSpMfg.Result;
        SpaceshipGrowCabinFormulas = tSpGrow.Result;

        KiteStationConst = tKsConst.Result ?? new KiteStationConstData();
        KiteStationRewards = tKsRewards.Result;

        DomainDepotConst = tDdConst.Result ?? new DomainDepotConstData();
        DomainDepotLevels = tDdLevels.Result;

        LevelId2RecycleBins = tLv2Rb.Result;

        MailSenders = tMailSenders.Result;
        MailTemplates = tMailTemplates.Result;

        SoilMgrs = tSoilMgrs.Result;
        WorldEnergyPointConst = tWepConst.Result ?? new WorldEnergyPointConstData();
        WorldEnergyPointGroups = tWepGroups.Result;
        WorldEnergyPoints = tWepPoints.Result;
        ShopGroupDomains = tShopGroupDomains.Result;
        DailyActivationRewards = tDailyActRewards.Result;
        AdventureTasks = tAdvTasks.Result;
        AdventureBookStageRewards = tAdvBookRewards.Result;
        CheckInRewards = tCheckInRewards.Result;
        Activities = tActivities.Result;
        TimeRanges = tTimeRanges.Result;
        ItemTypes = tItemTypes.Result;
        ValuableDepots = tValuableDepots.Result;
        var itemTypeToDepot = new Dictionary<int, int>();
        foreach (var (depotId, vd) in ValuableDepots)
        {
            if (vd.StorageItemType is null) continue;
            foreach (var itemType in vd.StorageItemType)
                itemTypeToDepot.TryAdd(itemType, depotId);
        }
        ItemTypeToDepot = itemTypeToDepot.ToFrozenDictionary();
        BattlePassSeasons = tBpSeasons.Result;
        BattlePassTracks = tBpTracks.Result;
        BattlePassTaskLabels = tBpLabels.Result;
        BattlePassTaskGroups = tBpGroups.Result;
        BattlePassTasks = tBpTasks.Result;
        var domainToGroup = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (groupId, entry) in ShopGroupDomains)
        {
            if (!string.IsNullOrWhiteSpace(entry.DomainId))
                domainToGroup.TryAdd(entry.DomainId, groupId);
        }
        ShopDomainIdToGroupId = domainToGroup.ToFrozenDictionary(StringComparer.Ordinal);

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
