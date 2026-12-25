using System.Text.Json.Serialization;

namespace Endfield.Server.Storage;

public sealed class PlayerSaveData
{
    public const int CurrentSchemaVersion = 3;

    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    [JsonPropertyName("preset")] public string Preset { get; set; } = "endgame";
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("base")] public PlayerBaseData Base { get; set; } = new();
    [JsonPropertyName("gameVars")] public PlayerGameVarsData GameVars { get; set; } = new();
    [JsonPropertyName("unlockedSystems")] public List<int> UnlockedSystems { get; set; } = [];
    [JsonPropertyName("bitset")] public Dictionary<int, List<int>> Bitset { get; set; } = [];
    [JsonPropertyName("wallet")] public Dictionary<string, long> Wallet { get; set; } = [];
    [JsonPropertyName("adventure")] public PlayerAdventureData Adventure { get; set; } = new();
    [JsonPropertyName("domainDevLevels")] public Dictionary<string, uint> DomainDevLevels { get; set; } = [];
    [JsonPropertyName("itemBag")] public PlayerItemBagData ItemBag { get; set; } = new();
    [JsonPropertyName("charBag")] public PlayerCharBagData CharBag { get; set; } = new();
    [JsonPropertyName("scene")] public PlayerSceneData Scene { get; set; } = new();
    [JsonPropertyName("gacha")] public PlayerGachaData Gacha { get; set; } = new();
    [JsonPropertyName("shop")] public PlayerShopData Shop { get; set; } = new();
    [JsonPropertyName("mission")] public PlayerMissionData Mission { get; set; } = new();
    [JsonPropertyName("dungeon")] public PlayerDungeonData Dungeon { get; set; } = new();
    [JsonPropertyName("factory")] public PlayerFactoryData Factory { get; set; } = new();
    [JsonPropertyName("sandbox")] public PlayerSandboxData Sandbox { get; set; } = new();
}

public sealed class PlayerBaseData
{
    [JsonPropertyName("createTs")] public long CreateTs { get; set; }
    [JsonPropertyName("roleName")] public string RoleName { get; set; } = "Endministrator";
    [JsonPropertyName("roleId")] public ulong RoleId { get; set; } = 1;
    [JsonPropertyName("level")] public uint Level { get; set; } = 1;
    [JsonPropertyName("exp")] public uint Exp { get; set; }
    [JsonPropertyName("createTsDisplay")] public long CreateTsDisplay { get; set; }
    [JsonPropertyName("gender")] public int Gender { get; set; } = 1; // 1 = Male, 2 = Female
}

public sealed class PlayerAdventureData
{
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("exp")] public long Exp { get; set; }
    [JsonPropertyName("worldLevel")] public int WorldLevel { get; set; } = 1;
    [JsonPropertyName("unlockWorldLevel")] public int UnlockWorldLevel { get; set; } = 1;
    [JsonPropertyName("lastSetWorldLevelTs")] public long LastSetWorldLevelTs { get; set; }
    [JsonPropertyName("curStamina")] public uint CurStamina { get; set; } = 200;
    [JsonPropertyName("maxStamina")] public uint MaxStamina { get; set; } = 200;
    [JsonPropertyName("nextRecoverTime")] public long NextRecoverTime { get; set; }
    [JsonPropertyName("claimedAdventureLevels")] public List<int> ClaimedAdventureLevels { get; set; } = [];
    [JsonPropertyName("adventureBookStage")] public int AdventureBookStage { get; set; } = 12;
}

public sealed class PlayerGameVarsData
{
    [JsonPropertyName("serverVars")] public Dictionary<int, long> ServerVars { get; set; } = [];
    [JsonPropertyName("clientVars")] public Dictionary<int, long> ClientVars { get; set; } = [];
}

public sealed class WeaponRecord
{
    [JsonPropertyName("instId")] public ulong InstId { get; set; }
    [JsonPropertyName("templateId")] public int TemplateId { get; set; }
    [JsonPropertyName("exp")] public ulong Exp { get; set; }
    [JsonPropertyName("weaponLv")] public uint WeaponLv { get; set; } = 1;
    [JsonPropertyName("refineLv")] public uint RefineLv { get; set; }
    [JsonPropertyName("breakthroughLv")] public uint BreakthroughLv { get; set; }
    [JsonPropertyName("attachGemId")] public ulong AttachGemId { get; set; }
    [JsonPropertyName("isLocked")] public bool IsLocked { get; set; }
}

public sealed class BagGridRecord
{
    [JsonPropertyName("gridIndex")] public int GridIndex { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("count")] public int Count { get; set; }
}

public sealed class PlayerItemBagData
{
    [JsonPropertyName("nextWeaponInstId")] public ulong NextWeaponInstId { get; set; } = 1;
    [JsonPropertyName("weapons")] public List<WeaponRecord> Weapons { get; set; } = [];
    [JsonPropertyName("stackableDepot")] public Dictionary<int, Dictionary<string, int>> StackableDepot { get; set; } = [];
    [JsonPropertyName("factoryDepot")] public Dictionary<string, Dictionary<string, int>> FactoryDepot { get; set; } = [];
    [JsonPropertyName("bagGrids")] public Dictionary<int, BagGridRecord> BagGrids { get; set; } = [];
    [JsonPropertyName("quickBar")] public List<string> QuickBar { get; set; } = [];
    [JsonPropertyName("quickBarPos")] public int QuickBarPos { get; set; }

    public WeaponRecord AddWeapon(int templateId, uint weaponLv, uint breakthroughLv)
    {
        var id = NextWeaponInstId;
        if (id == 0)
            id = (ulong)Weapons.Count + 1;
        while (Weapons.Any(w => w.InstId == id))
            id++;
        NextWeaponInstId = id + 1;

        var weapon = new WeaponRecord
        {
            InstId = id,
            TemplateId = templateId,
            Exp = 0,
            WeaponLv = weaponLv,
            RefineLv = 0,
            BreakthroughLv = breakthroughLv,
            AttachGemId = 0,
            IsLocked = false
        };
        Weapons.Add(weapon);
        return weapon;
    }

    public WeaponRecord? FindWeapon(ulong instId) => Weapons.FirstOrDefault(w => w.InstId == instId);
    public bool HasWeaponTemplate(int templateId) => Weapons.Any(w => w.TemplateId == templateId);

    public Dictionary<string, int> GetOrAddDepot(int depotType)
    {
        if (!StackableDepot.TryGetValue(depotType, out var dict))
        {
            dict = new Dictionary<string, int>(StringComparer.Ordinal);
            StackableDepot[depotType] = dict;
        }
        return dict;
    }

    public Dictionary<string, int> GetOrAddFactoryDepot(string chapterId)
    {
        if (!FactoryDepot.TryGetValue(chapterId, out var dict))
        {
            dict = new Dictionary<string, int>(StringComparer.Ordinal);
            FactoryDepot[chapterId] = dict;
        }
        return dict;
    }
}

public sealed class CharTalentsRecord
{
    [JsonPropertyName("charBreak")] public uint CharBreak { get; set; }
    [JsonPropertyName("attr")] public uint Attr { get; set; }
    [JsonPropertyName("passiveSkill")] public uint PassiveSkill { get; set; }
    [JsonPropertyName("factorySkill")] public uint FactorySkill { get; set; }
}

public sealed class CharRecord
{
    [JsonPropertyName("objId")] public ulong ObjId { get; set; }
    [JsonPropertyName("templateId")] public int TemplateId { get; set; }
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("exp")] public int Exp { get; set; }
    [JsonPropertyName("isDead")] public bool IsDead { get; set; }
    [JsonPropertyName("hp")] public double Hp { get; set; } = 100.0;
    [JsonPropertyName("ultimateSp")] public float UltimateSp { get; set; } = 100.0f;
    [JsonPropertyName("weaponInstId")] public ulong WeaponInstId { get; set; }
    [JsonPropertyName("ownTime")] public long OwnTime { get; set; }
    [JsonPropertyName("equipMedicineId")] public int EquipMedicineId { get; set; }
    [JsonPropertyName("potentialLevel")] public uint PotentialLevel { get; set; }
    [JsonPropertyName("talents")] public CharTalentsRecord Talents { get; set; } = new();
    [JsonPropertyName("skillLevels")] public Dictionary<string, int> SkillLevels { get; set; } = [];
    [JsonPropertyName("unlockedTalentNodes")] public List<string> UnlockedTalentNodes { get; set; } = [];
    [JsonPropertyName("latestBreakNode")] public string LatestBreakNode { get; set; } = "";
    [JsonPropertyName("potentialCg")] public Dictionary<int, string> PotentialCg { get; set; } = [];
    [JsonPropertyName("potentialUnlockTs")] public Dictionary<int, long> PotentialUnlockTs { get; set; } = [];
    [JsonPropertyName("equips")] public Dictionary<int, ulong> Equips { get; set; } = [];
}

public sealed class TeamRecord
{
    public const int MaxSlots = 4;

    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("charObjIds")] public List<ulong> CharObjIds { get; set; } = [];
    [JsonPropertyName("leaderObjId")] public ulong LeaderObjId { get; set; }
}

public sealed class PlayerCharBagData
{
    public const int DefaultTeamCount = 7;

    [JsonPropertyName("nextCharObjId")] public ulong NextCharObjId { get; set; } = 1;
    [JsonPropertyName("currTeamIndex")] public int CurrTeamIndex { get; set; }
    [JsonPropertyName("chars")] public List<CharRecord> Chars { get; set; } = [];
    [JsonPropertyName("teams")] public List<TeamRecord> Teams { get; set; } = [];

    public CharRecord? FindByObjId(ulong objId) => Chars.FirstOrDefault(c => c.ObjId == objId);
    public CharRecord? FindByTemplateId(int templateId) => Chars.FirstOrDefault(c => c.TemplateId == templateId);
    public CharRecord? FindWithWeapon(ulong weaponInstId) => Chars.FirstOrDefault(c => c.WeaponInstId == weaponInstId);

    public CharRecord AddChar(CharRecord record)
    {
        var id = NextCharObjId;
        if (id == 0)
            id = (ulong)Chars.Count + 1;
        while (Chars.Any(c => c.ObjId == id))
            id++;
        NextCharObjId = id + 1;
        record.ObjId = id;
        Chars.Add(record);
        return record;
    }

    public void EnsureSevenTeams()
    {
        var fallbackLeader = Teams.FirstOrDefault()?.LeaderObjId ?? Chars.FirstOrDefault()?.ObjId ?? 0UL;
        while (Teams.Count < DefaultTeamCount)
        {
            Teams.Add(new TeamRecord
            {
                Name = $"Team {Teams.Count + 1}",
                CharObjIds = [],
                LeaderObjId = fallbackLeader
            });
        }

        if (CurrTeamIndex < 0 || CurrTeamIndex >= Teams.Count)
            CurrTeamIndex = 0;
    }
}

public sealed class PlayerSceneData
{
    [JsonPropertyName("levelId")] public int LevelId { get; set; }
    [JsonPropertyName("position")] public float[] Position { get; set; } = [0f, 0f, 0f];
    [JsonPropertyName("rotation")] public float[] Rotation { get; set; } = [0f, 0f, 0f];
}

public sealed class GachaPoolRecord
{
    [JsonPropertyName("poolId")] public string PoolId { get; set; } = "";
    [JsonPropertyName("totalPullCount")] public int TotalPullCount { get; set; }
    [JsonPropertyName("hardGuaranteeProgress")] public int HardGuaranteeProgress { get; set; }
    [JsonPropertyName("softGuaranteeProgress")] public int SoftGuaranteeProgress { get; set; }
    [JsonPropertyName("star5SoftGuaranteeProgress")] public int Star5SoftGuaranteeProgress { get; set; }
    [JsonPropertyName("upGotCount")] public int UpGotCount { get; set; }
    [JsonPropertyName("star6GotCount")] public int Star6GotCount { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("versionConfirmed")] public bool VersionConfirmed { get; set; }
    [JsonPropertyName("guaranteedUpStar6")] public bool GuaranteedUpStar6 { get; set; }
    [JsonPropertyName("guaranteedUpStar5")] public bool GuaranteedUpStar5 { get; set; }
}

public sealed class GachaCategoryRecord
{
    [JsonPropertyName("gachaType")] public int GachaType { get; set; }
    [JsonPropertyName("gachaPoolType")] public int GachaPoolType { get; set; }
    [JsonPropertyName("totalPullCount")] public int TotalPullCount { get; set; }
    [JsonPropertyName("softGuaranteeProgress")] public int SoftGuaranteeProgress { get; set; }
    [JsonPropertyName("star5SoftGuaranteeProgress")] public int Star5SoftGuaranteeProgress { get; set; }
    [JsonPropertyName("star6GotCount")] public int Star6GotCount { get; set; }
}

public sealed class PlayerGachaData
{
    [JsonPropertyName("pools")] public Dictionary<string, GachaPoolRecord> Pools { get; set; } = [];
    [JsonPropertyName("categories")] public Dictionary<string, GachaCategoryRecord> Categories { get; set; } = [];

    public GachaPoolRecord GetOrAddPool(string poolId)
    {
        if (!Pools.TryGetValue(poolId, out var rec))
        {
            rec = new GachaPoolRecord { PoolId = poolId };
            Pools[poolId] = rec;
        }
        return rec;
    }

    public GachaCategoryRecord GetOrAddCategory(int gachaType, int poolType)
    {
        var key = $"{gachaType}:{poolType}";
        if (!Categories.TryGetValue(key, out var cat))
        {
            cat = new GachaCategoryRecord { GachaType = gachaType, GachaPoolType = poolType };
            Categories[key] = cat;
        }
        return cat;
    }
}

public sealed class PlayerShopData
{
    [JsonPropertyName("purchasedCounts")] public Dictionary<string, int> PurchasedCounts { get; set; } = [];
    [JsonPropertyName("manualRefreshCounts")] public Dictionary<string, int> ManualRefreshCounts { get; set; } = [];
}

// --- M2 Mission / Quest / Dialog ---
public sealed class MissionRecord
{
    [JsonPropertyName("missionId")] public string MissionId { get; set; } = "";
    [JsonPropertyName("state")] public int State { get; set; } // 1=Available, 2=Processing, 3=Completed, 4=Failed, 5=Disabled
    [JsonPropertyName("succeedId")] public int SucceedId { get; set; }
    [JsonPropertyName("acceptTime")] public long AcceptTime { get; set; }
    [JsonPropertyName("isPaused")] public bool IsPaused { get; set; }
}

public sealed class QuestObjectiveRecord
{
    [JsonPropertyName("conditionId")] public string ConditionId { get; set; } = "";
    [JsonPropertyName("isComplete")] public bool IsComplete { get; set; }
    [JsonPropertyName("values")] public Dictionary<string, int> Values { get; set; } = [];
    [JsonPropertyName("targetValue")] public int TargetValue { get; set; } = 1;
    [JsonPropertyName("descriptionIndex")] public int DescriptionIndex { get; set; }
}

public sealed class QuestRecord
{
    [JsonPropertyName("questId")] public string QuestId { get; set; } = "";
    [JsonPropertyName("missionId")] public string MissionId { get; set; } = "";
    [JsonPropertyName("state")] public int State { get; set; } = 2; // 2=Processing, 3=Completed, 4=Failed
    [JsonPropertyName("isPaused")] public bool IsPaused { get; set; }
    [JsonPropertyName("objectives")] public List<QuestObjectiveRecord> Objectives { get; set; } = [];
}

public sealed class DialogRecord
{
    [JsonPropertyName("dialogId")] public int DialogId { get; set; }
    [JsonPropertyName("optionIds")] public List<int> OptionIds { get; set; } = [];
    [JsonPropertyName("finishNums")] public List<int> FinishNums { get; set; } = [];
}

public sealed class PlayerMissionData
{
    [JsonPropertyName("trackMissionId")] public string TrackMissionId { get; set; } = "";
    [JsonPropertyName("curMainMissionId")] public string CurMainMissionId { get; set; } = "";
    [JsonPropertyName("dailyMissionId")] public string DailyMissionId { get; set; } = "";
    [JsonPropertyName("missions")] public Dictionary<string, MissionRecord> Missions { get; set; } = [];
    [JsonPropertyName("activeQuests")] public Dictionary<string, QuestRecord> ActiveQuests { get; set; } = [];
    [JsonPropertyName("finishedDialogs")] public Dictionary<int, DialogRecord> FinishedDialogs { get; set; } = [];
    [JsonPropertyName("completedGuides")] public List<string> CompletedGuides { get; set; } = [];
    [JsonPropertyName("earlyAcceptMissionChapters")] public ulong EarlyAcceptMissionChapters { get; set; } = 7;
}

// --- M2 Dungeon & Battle ---
public sealed class DungeonClearRecord
{
    [JsonPropertyName("dungeonId")] public string DungeonId { get; set; } = "";
    [JsonPropertyName("isPass")] public bool IsPass { get; set; }
    [JsonPropertyName("onceRewardGot")] public bool OnceRewardGot { get; set; }
    [JsonPropertyName("clearCount")] public int ClearCount { get; set; }
    [JsonPropertyName("bestPassTime")] public int BestPassTime { get; set; }
    [JsonPropertyName("lastEnterTs")] public long LastEnterTs { get; set; }
}

public sealed class PlayerDungeonData
{
    [JsonPropertyName("activeDungeonId")] public string ActiveDungeonId { get; set; } = "";
    [JsonPropertyName("returnLevelId")] public int ReturnLevelId { get; set; }
    [JsonPropertyName("returnPosition")] public float[] ReturnPosition { get; set; } = [0f, 0f, 0f];
    [JsonPropertyName("totalEnemyKills")] public int TotalEnemyKills { get; set; }
    [JsonPropertyName("records")] public Dictionary<string, DungeonClearRecord> Records { get; set; } = [];
}

// --- M2 Factory / AIC ---
public sealed class FactoryNodeRecord
{
    [JsonPropertyName("nodeId")] public uint NodeId { get; set; }
    [JsonPropertyName("nodeType")] public int NodeType { get; set; }
    [JsonPropertyName("templateId")] public string TemplateId { get; set; } = "";
    [JsonPropertyName("instKey")] public string InstKey { get; set; } = "";
    [JsonPropertyName("mapId")] public int MapId { get; set; }
    [JsonPropertyName("posX")] public int PosX { get; set; }
    [JsonPropertyName("posY")] public int PosY { get; set; }
    [JsonPropertyName("posZ")] public int PosZ { get; set; }
    [JsonPropertyName("dirX")] public int DirX { get; set; }
    [JsonPropertyName("dirY")] public int DirY { get; set; }
    [JsonPropertyName("dirZ")] public int DirZ { get; set; }
    [JsonPropertyName("isDeactive")] public bool IsDeactive { get; set; }
    [JsonPropertyName("producerMode")] public string ProducerMode { get; set; } = "";
    [JsonPropertyName("formulaId")] public string FormulaId { get; set; } = "";
    [JsonPropertyName("selectedItemId")] public string SelectedItemId { get; set; } = "";
    [JsonPropertyName("powerCost")] public long PowerCost { get; set; }
    [JsonPropertyName("powerGen")] public long PowerGen { get; set; }
    [JsonPropertyName("primaryComponentId")] public uint PrimaryComponentId { get; set; }
    [JsonPropertyName("cacheItems")] public Dictionary<string, int> CacheItems { get; set; } = [];
}

public sealed class FactoryWireRecord
{
    [JsonPropertyName("index")] public ulong Index { get; set; }
    [JsonPropertyName("mapId")] public int MapId { get; set; }
    [JsonPropertyName("fromComId")] public ulong FromComId { get; set; }
    [JsonPropertyName("toComId")] public ulong ToComId { get; set; }
}

public sealed class FactoryPinRecord
{
    [JsonPropertyName("pos")] public int Pos { get; set; }
    [JsonPropertyName("strId")] public string StrId { get; set; } = "";
    [JsonPropertyName("numId")] public ulong NumId { get; set; }
}

public sealed class FactoryChapterState
{
    [JsonPropertyName("chapterId")] public string ChapterId { get; set; } = "";
    [JsonPropertyName("nextNodeId")] public uint NextNodeId { get; set; } = 1;
    [JsonPropertyName("nextComponentId")] public uint NextComponentId { get; set; } = 100;
    [JsonPropertyName("nextWireIndex")] public ulong NextWireIndex { get; set; } = 1;
    [JsonPropertyName("nodes")] public List<FactoryNodeRecord> Nodes { get; set; } = [];
    [JsonPropertyName("wires")] public List<FactoryWireRecord> Wires { get; set; } = [];
    [JsonPropertyName("pinBoard")] public Dictionary<int, FactoryPinRecord> PinBoard { get; set; } = [];
    [JsonPropertyName("quickbars")] public Dictionary<int, List<string>> Quickbars { get; set; } = [];
    [JsonPropertyName("bookmarks")] public List<string> Bookmarks { get; set; } = [];
    [JsonPropertyName("powerSaveCurrent")] public long PowerSaveCurrent { get; set; } = 100_000;
    [JsonPropertyName("backupLastStartTs")] public long BackupLastStartTs { get; set; }
    [JsonPropertyName("scenePanelLevels")] public Dictionary<int, int> ScenePanelLevels { get; set; } = [];
}

public sealed class PlayerFactoryData
{
    [JsonPropertyName("currentChapterId")] public string CurrentChapterId { get; set; } = "domain_2";
    [JsonPropertyName("unlockedTechNodes")] public List<string> UnlockedTechNodes { get; set; } = [];
    [JsonPropertyName("unlockedTechLayers")] public List<string> UnlockedTechLayers { get; set; } = [];
    [JsonPropertyName("unlockedFormulas")] public List<string> UnlockedFormulas { get; set; } = [];
    [JsonPropertyName("visibleFormulas")] public List<string> VisibleFormulas { get; set; } = [];
    [JsonPropertyName("productManual")] public List<string> ProductManual { get; set; } = [];
    [JsonPropertyName("chapters")] public Dictionary<string, FactoryChapterState> Chapters { get; set; } = [];

    public FactoryChapterState GetOrAddChapter(string chapterId)
    {
        if (string.IsNullOrWhiteSpace(chapterId))
            chapterId = CurrentChapterId;
        if (!Chapters.TryGetValue(chapterId, out var chapter))
        {
            chapter = new FactoryChapterState { ChapterId = chapterId };
            Chapters[chapterId] = chapter;
        }
        return chapter;
    }
}

public sealed class SceneBookmarkRecord
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("levelId")] public int LevelId { get; set; }
    [JsonPropertyName("sceneId")] public string SceneId { get; set; } = "";
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }
    [JsonPropertyName("createdTs")] public long CreatedTs { get; set; }
}

public sealed class PlayerSandboxData
{
    [JsonPropertyName("charStatMultiplier")] public double CharStatMultiplier { get; set; } = 1.0;
    [JsonPropertyName("monsterLevelOverride")] public int MonsterLevelOverride { get; set; }
    [JsonPropertyName("bookmarks")] public List<SceneBookmarkRecord> Bookmarks { get; set; } = [];
}
