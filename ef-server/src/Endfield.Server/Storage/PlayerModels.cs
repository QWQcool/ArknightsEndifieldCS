using System.Text.Json.Serialization;

namespace Endfield.Server.Storage;

public sealed class PlayerSaveData
{
    public const int CurrentSchemaVersion = 3;

    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    [JsonPropertyName("starterResourcesSeeded")] public bool StarterResourcesSeeded { get; set; }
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
    [JsonPropertyName("spaceship")] public PlayerSpaceshipData Spaceship { get; set; } = new();
    [JsonPropertyName("worldPois")] public PlayerWorldPoisData WorldPois { get; set; } = new();
    [JsonPropertyName("mail")] public PlayerMailData Mail { get; set; } = new();
    [JsonPropertyName("redDot")] public PlayerRedDotData RedDot { get; set; } = new();
    [JsonPropertyName("battlePass")] public PlayerBattlePassData BattlePass { get; set; } = new();
    [JsonPropertyName("profileExtras")] public PlayerProfileExtrasData ProfileExtras { get; set; } = new();
    [JsonPropertyName("ranch")] public PlayerRanchData Ranch { get; set; } = new();
    [JsonPropertyName("gameplayModes")] public PlayerGameplayModesData GameplayModes { get; set; } = new();
    [JsonPropertyName("innManagement")] public PlayerInnManagementData InnManagement { get; set; } = new();
    [JsonPropertyName("social")] public PlayerSocialData Social { get; set; } = new();
}

public sealed class PlayerBaseData
{
    [JsonPropertyName("createTs")] public long CreateTs { get; set; }
    [JsonPropertyName("roleName")] public string RoleName { get; set; } = "Endministrator";
    [JsonPropertyName("roleId")] public ulong RoleId { get; set; } = 1;
    [JsonPropertyName("shortId")] public string ShortId { get; set; } = "";
    [JsonPropertyName("level")] public uint Level { get; set; } = 1;
    [JsonPropertyName("exp")] public uint Exp { get; set; }
    [JsonPropertyName("createTsDisplay")] public long CreateTsDisplay { get; set; }
    [JsonPropertyName("gender")] public int Gender { get; set; } = 1; // 1 = Male, 2 = Female

    public string GetShortId() =>
        !string.IsNullOrWhiteSpace(ShortId) ? ShortId : (RoleId > 0 ? RoleId.ToString() : "1");
}

public sealed class AdventureTaskRecord
{
    [JsonPropertyName("taskId")] public string TaskId { get; set; } = "";
    [JsonPropertyName("progress")] public int Progress { get; set; }
    [JsonPropertyName("state")] public int State { get; set; }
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
    [JsonPropertyName("dailyActivation")] public int DailyActivation { get; set; }
    [JsonPropertyName("dailyActivationGatheredRewardIds")] public List<int> DailyActivationGatheredRewardIds { get; set; } = [];
    [JsonPropertyName("claimedBookStageRewards")] public HashSet<int> ClaimedBookStageRewards { get; set; } = [];
    [JsonPropertyName("tasks")] public Dictionary<string, AdventureTaskRecord> Tasks { get; set; } = [];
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

public sealed class EquipRecord
{
    [JsonPropertyName("instId")] public ulong InstId { get; set; }
    [JsonPropertyName("templateId")] public int TemplateId { get; set; }
    [JsonPropertyName("isLocked")] public bool IsLocked { get; set; }
    [JsonPropertyName("isNew")] public bool IsNew { get; set; }
    [JsonPropertyName("itemFlag")] public int ItemFlag { get; set; }
    [JsonPropertyName("enhance")] public Dictionary<int, int> Enhance { get; set; } = [];
    [JsonPropertyName("enhanceFailedTimes")] public Dictionary<int, Dictionary<int, int>> EnhanceFailedTimes { get; set; } = [];
    [JsonPropertyName("craftCostGoldNum")] public int CraftCostGoldNum { get; set; }
    [JsonPropertyName("craftCostGoldId")] public int CraftCostGoldId { get; set; }
}

public sealed class GemTermRecord
{
    [JsonPropertyName("termNumId")] public int TermNumId { get; set; }
    [JsonPropertyName("cost")] public int Cost { get; set; }
}

public sealed class GemRecord
{
    [JsonPropertyName("instId")] public ulong InstId { get; set; }
    [JsonPropertyName("templateId")] public int TemplateId { get; set; }
    [JsonPropertyName("domainId")] public int DomainId { get; set; } = 1;
    [JsonPropertyName("isLocked")] public bool IsLocked { get; set; }
    [JsonPropertyName("isNew")] public bool IsNew { get; set; }
    [JsonPropertyName("itemFlag")] public int ItemFlag { get; set; }
    [JsonPropertyName("terms")] public List<GemTermRecord> Terms { get; set; } = [];
}

public sealed class EquipFormulaSelectRecord
{
    [JsonPropertyName("chainId")] public int ChainId { get; set; }
    [JsonPropertyName("isManual")] public bool IsManual { get; set; }
}

public sealed class EquipPresetRecord
{
    [JsonPropertyName("presetId")] public ulong PresetId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("equips")] public Dictionary<int, ulong> Equips { get; set; } = [];
}

public sealed class PlayerItemBagData
{
    [JsonPropertyName("nextWeaponInstId")] public ulong NextWeaponInstId { get; set; } = 1;
    [JsonPropertyName("weapons")] public List<WeaponRecord> Weapons { get; set; } = [];
    [JsonPropertyName("nextEquipInstId")] public ulong NextEquipInstId { get; set; } = 1;
    [JsonPropertyName("equips")] public List<EquipRecord> Equips { get; set; } = [];
    [JsonPropertyName("nextGemInstId")] public ulong NextGemInstId { get; set; } = 1;
    [JsonPropertyName("gems")] public List<GemRecord> Gems { get; set; } = [];
    [JsonPropertyName("equipFormulaSelects")] public Dictionary<int, EquipFormulaSelectRecord> EquipFormulaSelects { get; set; } = [];
    [JsonPropertyName("equipBatchChainId")] public int EquipBatchChainId { get; set; }
    [JsonPropertyName("nextEquipPresetId")] public ulong NextEquipPresetId { get; set; } = 1;
    [JsonPropertyName("equipPresets")] public List<EquipPresetRecord> EquipPresets { get; set; } = [];
    [JsonPropertyName("equipDeleteNotifyTag")] public int EquipDeleteNotifyTag { get; set; }
    [JsonPropertyName("weaponGemWishList")] public List<int> WeaponGemWishList { get; set; } = [];
    [JsonPropertyName("stackableDepot")] public Dictionary<int, Dictionary<string, int>> StackableDepot { get; set; } = [];
    [JsonPropertyName("factoryDepot")] public Dictionary<string, Dictionary<string, int>> FactoryDepot { get; set; } = [];
    [JsonPropertyName("bagGrids")] public Dictionary<int, BagGridRecord> BagGrids { get; set; } = [];
    [JsonPropertyName("quickBar")] public List<string> QuickBar { get; set; } = [];
    [JsonPropertyName("quickBarPos")] public int QuickBarPos { get; set; }
    [JsonPropertyName("batchMoveFlag")] public long BatchMoveFlag { get; set; }
    [JsonPropertyName("lostAndFoundItems")] public Dictionary<string, int> LostAndFoundItems { get; set; } = [];
    [JsonPropertyName("confirmedExpireRecordIds")] public List<int> ConfirmedExpireRecordIds { get; set; } = [];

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
    public WeaponRecord? FindWeaponWithGem(ulong gemInstId) =>
        gemInstId == 0 ? null : Weapons.FirstOrDefault(w => w.AttachGemId == gemInstId);

    public EquipRecord AddEquip(int templateId, int craftCostGoldNum = 0, int craftCostGoldId = 0)
    {
        var id = NextEquipInstId;
        if (id == 0)
            id = (ulong)Equips.Count + 1;
        while (Equips.Any(e => e.InstId == id))
            id++;
        NextEquipInstId = id + 1;

        var equip = new EquipRecord
        {
            InstId = id,
            TemplateId = templateId,
            CraftCostGoldNum = craftCostGoldNum,
            CraftCostGoldId = craftCostGoldId
        };
        Equips.Add(equip);
        return equip;
    }

    public EquipRecord? FindEquip(ulong instId) => Equips.FirstOrDefault(e => e.InstId == instId);

    public GemRecord AddGem(int templateId, int domainId, List<GemTermRecord>? terms = null)
    {
        var id = NextGemInstId;
        if (id == 0)
            id = (ulong)Gems.Count + 1;
        while (Gems.Any(g => g.InstId == id))
            id++;
        NextGemInstId = id + 1;

        var gem = new GemRecord
        {
            InstId = id,
            TemplateId = templateId,
            DomainId = domainId,
            Terms = terms is null ? [] : [.. terms]
        };
        Gems.Add(gem);
        return gem;
    }

    public GemRecord? FindGem(ulong instId) => Gems.FirstOrDefault(g => g.InstId == instId);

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
    [JsonPropertyName("comboSkillOrder")] public List<ulong> ComboSkillOrder { get; set; } = [];
}

public sealed class PlayerCharBagData
{
    public const int DefaultTeamCount = 7;

    [JsonPropertyName("nextCharObjId")] public ulong NextCharObjId { get; set; } = 1;
    [JsonPropertyName("currTeamIndex")] public int CurrTeamIndex { get; set; }
    [JsonPropertyName("chars")] public List<CharRecord> Chars { get; set; } = [];
    [JsonPropertyName("teams")] public List<TeamRecord> Teams { get; set; } = [];
    [JsonPropertyName("teamRecords")] public Dictionary<int, TeamRecord> TeamRecords { get; set; } = [];
    [JsonPropertyName("charCultivatePlans")] public Dictionary<int, int> CharCultivatePlans { get; set; } = [];
    [JsonPropertyName("charPriorityList")] public List<int> CharPriorityList { get; set; } = [];

    public CharRecord? FindByObjId(ulong objId) => Chars.FirstOrDefault(c => c.ObjId == objId);
    public CharRecord? FindByTemplateId(int templateId) => Chars.FirstOrDefault(c => c.TemplateId == templateId);
    public CharRecord? FindWithWeapon(ulong weaponInstId) => Chars.FirstOrDefault(c => c.WeaponInstId == weaponInstId);

    public (CharRecord Char, int SlotId)? FindWithEquip(ulong equipInstId)
    {
        if (equipInstId == 0)
            return null;
        foreach (var ch in Chars)
        {
            foreach (var (slotId, eqId) in ch.Equips)
            {
                if (eqId == equipInstId)
                    return (ch, slotId);
            }
        }
        return null;
    }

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
    [JsonPropertyName("isClosed")] public bool IsClosed { get; set; }
    [JsonPropertyName("personalCloseReason")] public int PersonalCloseReason { get; set; }
    [JsonPropertyName("cumulativeRewardList")] public List<int> CumulativeRewardList { get; set; } = [];
    [JsonPropertyName("freeTenPullCount")] public int FreeTenPullCount { get; set; }
    [JsonPropertyName("freeTenPullGrantedMask")] public int FreeTenPullGrantedMask { get; set; }
    [JsonPropertyName("onceAutoRewardCheckMap")] public Dictionary<int, bool> OnceAutoRewardCheckMap { get; set; } = [];
    [JsonPropertyName("intervalAutoRewardCheckMap")] public Dictionary<int, bool> IntervalAutoRewardCheckMap { get; set; } = [];
    [JsonPropertyName("choicePackCount")] public int ChoicePackCount { get; set; }
    [JsonPropertyName("choicePackGranted")] public bool ChoicePackGranted { get; set; }
    [JsonPropertyName("selectedChoicePackItems")] public List<string> SelectedChoicePackItems { get; set; } = [];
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

public sealed class DomainShopPositionRecord
{
    [JsonPropertyName("quantity")] public long Quantity { get; set; }
    [JsonPropertyName("avgPrice")] public int AvgPrice { get; set; }
}

public sealed class PlayerShopData
{
    [JsonPropertyName("purchasedCounts")] public Dictionary<string, int> PurchasedCounts { get; set; } = [];
    [JsonPropertyName("purchasedPeriods")] public Dictionary<string, string> PurchasedPeriods { get; set; } = [];
    [JsonPropertyName("manualRefreshCounts")] public Dictionary<string, int> ManualRefreshCounts { get; set; } = [];
    [JsonPropertyName("domainChannels")] public Dictionary<string, Dictionary<string, int>> DomainChannels { get; set; } = [];
    [JsonPropertyName("domainPositions")] public Dictionary<string, Dictionary<string, DomainShopPositionRecord>> DomainPositions { get; set; } = [];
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
    [JsonPropertyName("bestPassTs")] public long BestPassTs { get; set; }
    [JsonPropertyName("lastEnterTs")] public long LastEnterTs { get; set; }
    [JsonPropertyName("customRewardIndex")] public int CustomRewardIndex { get; set; }
    [JsonPropertyName("onlyDirectPass")] public bool OnlyDirectPass { get; set; }
    [JsonPropertyName("bestScore")] public long BestScore { get; set; }
    [JsonPropertyName("rewardedIds")] public List<int> RewardedIds { get; set; } = [];
    [JsonPropertyName("parkourCollected")] public Dictionary<string, List<uint>> ParkourCollected { get; set; } = [];
}

public sealed class RacingDungeonRecord
{
    [JsonPropertyName("dungeonId")] public string DungeonId { get; set; } = "";
    [JsonPropertyName("bestScore")] public long BestScore { get; set; }
    [JsonPropertyName("bestTime")] public long BestTime { get; set; }
    [JsonPropertyName("completed")] public bool Completed { get; set; }
    [JsonPropertyName("receivedMilestones")] public List<string> ReceivedMilestones { get; set; } = [];
}

public sealed class SeasonTowerGroupRecord
{
    [JsonPropertyName("seasonId")] public int SeasonId { get; set; } = 1;
    [JsonPropertyName("groupId")] public string GroupId { get; set; } = "";
    [JsonPropertyName("bestStars")] public int BestStars { get; set; }
    [JsonPropertyName("completeTs")] public long CompleteTs { get; set; }
}

public sealed class PlayerDungeonData
{
    [JsonPropertyName("activeDungeonId")] public string ActiveDungeonId { get; set; } = "";
    [JsonPropertyName("returnLevelId")] public int ReturnLevelId { get; set; }
    [JsonPropertyName("returnPosition")] public float[] ReturnPosition { get; set; } = [0f, 0f, 0f];
    [JsonPropertyName("totalEnemyKills")] public int TotalEnemyKills { get; set; }
    [JsonPropertyName("records")] public Dictionary<string, DungeonClearRecord> Records { get; set; } = [];
    [JsonPropertyName("contingencySelectTags")] public Dictionary<string, List<string>> ContingencySelectTags { get; set; } = [];
    [JsonPropertyName("seasonTowerAchieves")] public Dictionary<string, List<string>> SeasonTowerAchieves { get; set; } = [];
    [JsonPropertyName("seasonTowerRecords")] public Dictionary<string, SeasonTowerGroupRecord> SeasonTowerRecords { get; set; } = [];
    [JsonPropertyName("activeFocusModeId")] public string ActiveFocusModeId { get; set; } = "";
    [JsonPropertyName("timeFreezeReasons")] public List<int> TimeFreezeReasons { get; set; } = [];
    [JsonPropertyName("racingRecords")] public Dictionary<string, RacingDungeonRecord> RacingRecords { get; set; } = [];
}

// --- M2 Factory / AIC ---
public sealed class FactorySoilNodeState
{
    [JsonPropertyName("stepCursor")] public int StepCursor { get; set; }
    [JsonPropertyName("waterGot")] public int WaterGot { get; set; }
    [JsonPropertyName("inGrowTms")] public long InGrowTms { get; set; }
    [JsonPropertyName("growMs")] public int GrowMs { get; set; }
    [JsonPropertyName("increasedType")] public int IncreasedType { get; set; }
    [JsonPropertyName("ripenCount")] public int RipenCount { get; set; }
    [JsonPropertyName("soilExtraStatus")] public int SoilExtraStatus { get; set; }
    [JsonPropertyName("usedFertilizerItemIds")] public List<int> UsedFertilizerItemIds { get; set; } = [];
    [JsonPropertyName("harvestItems")] public Dictionary<string, int> HarvestItems { get; set; } = [];
}

public sealed class FactoryTransportRouteRecord
{
    [JsonPropertyName("chapterId")] public string ChapterId { get; set; } = "";
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("targetChapterId")] public string TargetChapterId { get; set; } = "";
    [JsonPropertyName("itemId")] public string ItemId { get; set; } = "";
    [JsonPropertyName("itemNum")] public int ItemNum { get; set; }
    [JsonPropertyName("itemNumMax")] public int ItemNumMax { get; set; }
    [JsonPropertyName("status")] public int Status { get; set; }
    [JsonPropertyName("progress")] public long Progress { get; set; }
    [JsonPropertyName("lossless")] public bool Lossless { get; set; }
}

public sealed class FactorySoilMgrRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("level")] public uint Level { get; set; } = 1;
    [JsonPropertyName("depotGrids")] public Dictionary<int, uint> DepotGrids { get; set; } = [];
}

public sealed class FactoryWonderRecord
{
    [JsonPropertyName("stage")] public int Stage { get; set; }
    [JsonPropertyName("curExp")] public int CurExp { get; set; }
    [JsonPropertyName("claimedRewards")] public uint ClaimedRewards { get; set; }
    [JsonPropertyName("repeatedRewardCnt")] public Dictionary<int, int> RepeatedRewardCnt { get; set; } = [];
    [JsonPropertyName("submitTimes")] public int SubmitTimes { get; set; }
    [JsonPropertyName("inventory")] public Dictionary<string, int> Inventory { get; set; } = [];
    [JsonPropertyName("lastTrySubmitTs")] public long LastTrySubmitTs { get; set; }
}

public sealed class FactoryDecorateRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("gotCnt")] public int GotCnt { get; set; }
    [JsonPropertyName("placedCnt")] public int PlacedCnt { get; set; }
}

public sealed class FactoryBusFreeLimitRecord
{
    [JsonPropertyName("busStartLimit")] public int BusStartLimit { get; set; }
    [JsonPropertyName("busFreeLimit")] public int BusFreeLimit { get; set; }
}

public sealed class FactoryBlueprintRecord
{
    [JsonPropertyName("bpUid")] public ulong BpUid { get; set; }
    [JsonPropertyName("sourceType")] public int SourceType { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("desc")] public string Desc { get; set; } = "";
    [JsonPropertyName("reviewStatus")] public int ReviewStatus { get; set; }
    [JsonPropertyName("useCount")] public int UseCount { get; set; }
    [JsonPropertyName("isNew")] public bool IsNew { get; set; }
    [JsonPropertyName("fetchTime")] public long FetchTime { get; set; }
    [JsonPropertyName("shareCode")] public string ShareCode { get; set; } = "";
    [JsonPropertyName("rawProtoBase64")] public string RawProtoBase64 { get; set; } = "";
}

public sealed class FactoryGridSlotRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("count")] public int Count { get; set; }
}

public sealed class FactoryCacheTransportState
{
    [JsonPropertyName("autoTransport")] public bool AutoTransport { get; set; }
    [JsonPropertyName("inUse")] public bool InUse { get; set; }
    [JsonPropertyName("currentProgress")] public long CurrentProgress { get; set; }
    [JsonPropertyName("totalProgress")] public long TotalProgress { get; set; } = 10_000;
    [JsonPropertyName("lastTransferTs")] public long LastTransferTs { get; set; }
}

public sealed class FactoryValveState
{
    [JsonPropertyName("isFluid")] public bool IsFluid { get; set; }
    [JsonPropertyName("selectedItemId")] public string SelectedItemId { get; set; } = "";
    [JsonPropertyName("valveEnable")] public bool ValveEnable { get; set; }
    [JsonPropertyName("valveLimit")] public int ValveLimit { get; set; }
    [JsonPropertyName("currentPassed")] public int CurrentPassed { get; set; }
    [JsonPropertyName("speedLimitEnable")] public bool SpeedLimitEnable { get; set; }
    [JsonPropertyName("speedLimitValue")] public int SpeedLimitValue { get; set; } = 1;
}

public sealed class FactoryBattleState
{
    [JsonPropertyName("energyCurrent")] public int EnergyCurrent { get; set; } = 100;
    [JsonPropertyName("energyMax")] public int EnergyMax { get; set; } = 100;
    [JsonPropertyName("inOverloading")] public bool InOverloading { get; set; }
    [JsonPropertyName("healPointsCurrent")] public uint HealPointsCurrent { get; set; } = 100;
    [JsonPropertyName("healPointsMax")] public uint HealPointsMax { get; set; } = 100;
    [JsonPropertyName("lastRepairTs")] public long LastRepairTs { get; set; }
}

public sealed class FactoryBatteryBurnState
{
    [JsonPropertyName("burnItemId")] public string BurnItemId { get; set; } = "";
    [JsonPropertyName("energyLoaded")] public int EnergyLoaded { get; set; }
    [JsonPropertyName("energyCurrent")] public int EnergyCurrent { get; set; }
}

public sealed class FactorySocialState
{
    [JsonPropertyName("ownerId")] public ulong OwnerId { get; set; }
    [JsonPropertyName("socialNodeId")] public uint SocialNodeId { get; set; }
    [JsonPropertyName("like")] public ulong Like { get; set; }
    [JsonPropertyName("lastSetLikeTs")] public long LastSetLikeTs { get; set; }
    [JsonPropertyName("expirationTs")] public long ExpirationTs { get; set; }
    [JsonPropertyName("preset")] public bool Preset { get; set; }
}

public sealed class FactoryDynamicParameterRecord
{
    [JsonPropertyName("valueType")] public int ValueType { get; set; }
    [JsonPropertyName("realType")] public int RealType { get; set; }
    [JsonPropertyName("boolValues"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<bool>? BoolValues { get; set; }
    [JsonPropertyName("intValues"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? IntValues { get; set; }
    [JsonPropertyName("floatValues"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<float>? FloatValues { get; set; }
    [JsonPropertyName("stringValues"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? StringValues { get; set; }
}

public sealed class FactoryInteractiveParamState
{
    [JsonPropertyName("position"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float[]? Position { get; set; }
    [JsonPropertyName("rotation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float[]? Rotation { get; set; }
    [JsonPropertyName("properties"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, FactoryDynamicParameterRecord>? Properties { get; set; }
}

public sealed class FactoryPendingBatchRecord
{
    [JsonPropertyName("slotId")] public int SlotId { get; set; }
    [JsonPropertyName("preCostItems")] public Dictionary<string, int> PreCostItems { get; set; } = [];
    [JsonPropertyName("submittedItems")] public Dictionary<string, int> SubmittedItems { get; set; } = [];
    [JsonPropertyName("nodes")] public List<FactoryNodeRecord> Nodes { get; set; } = [];
}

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
    [JsonPropertyName("miningItemId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MiningItemId { get; set; }
    [JsonPropertyName("powerCost")] public long PowerCost { get; set; }
    [JsonPropertyName("powerGen")] public long PowerGen { get; set; }
    [JsonPropertyName("primaryComponentId")] public uint PrimaryComponentId { get; set; }
    [JsonPropertyName("cacheItems")] public Dictionary<string, int> CacheItems { get; set; } = [];
    [JsonPropertyName("slotCaches"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, Dictionary<string, int>>? SlotCaches { get; set; }
    [JsonPropertyName("soilState")] public FactorySoilNodeState? SoilState { get; set; }
    [JsonPropertyName("gridBoxSlots"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, FactoryGridSlotRecord>? GridBoxSlots { get; set; }
    [JsonPropertyName("conveyorItems"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, FactoryGridSlotRecord>? ConveyorItems { get; set; }
    [JsonPropertyName("conveyorPoints"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int[]>? ConveyorPoints { get; set; }
    [JsonPropertyName("fluidConveyorReversed"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FluidConveyorReversed { get; set; }
    [JsonPropertyName("cacheTransport"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FactoryCacheTransportState? CacheTransport { get; set; }
    [JsonPropertyName("valveState"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FactoryValveState? ValveState { get; set; }
    [JsonPropertyName("fluidReactionAutoClear"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? FluidReactionAutoClear { get; set; }
    [JsonPropertyName("travelPoleDefaultNext"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public uint? TravelPoleDefaultNext { get; set; }
    [JsonPropertyName("battleState"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FactoryBattleState? BattleState { get; set; }
    [JsonPropertyName("batteryBurn"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FactoryBatteryBurnState? BatteryBurn { get; set; }
    [JsonPropertyName("udPipeConnComId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong UdPipeConnComId { get; set; }
    [JsonPropertyName("socialState"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FactorySocialState? SocialState { get; set; }
    [JsonPropertyName("signParams"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? SignParams { get; set; }
    [JsonPropertyName("formationIds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? FormationIds { get; set; }
    [JsonPropertyName("interactiveObjectId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong InteractiveObjectId { get; set; }
    [JsonPropertyName("interactiveSceneId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int InteractiveSceneId { get; set; }
    [JsonPropertyName("interactiveParam"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FactoryInteractiveParamState? InteractiveParam { get; set; }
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
    [JsonPropertyName("pendingBatches")] public Dictionary<int, FactoryPendingBatchRecord> PendingBatches { get; set; } = [];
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
    [JsonPropertyName("transportUpdateTs")] public long TransportUpdateTs { get; set; }
    [JsonPropertyName("transportRoutes")] public List<FactoryTransportRouteRecord> TransportRoutes { get; set; } = [];
    [JsonPropertyName("soilMgrs")] public Dictionary<string, FactorySoilMgrRecord> SoilMgrs { get; set; } = [];
    [JsonPropertyName("openAutoSoil")] public bool OpenAutoSoil { get; set; }
    [JsonPropertyName("onlySameSoil")] public bool OnlySameSoil { get; set; }
    [JsonPropertyName("sewageTreatPlantLevels")] public Dictionary<string, int> SewageTreatPlantLevels { get; set; } = [];
    [JsonPropertyName("wonder")] public FactoryWonderRecord Wonder { get; set; } = new();
    [JsonPropertyName("obtainedDecorateIds")] public List<string> ObtainedDecorateIds { get; set; } = [];
    [JsonPropertyName("decorates")] public Dictionary<string, FactoryDecorateRecord> Decorates { get; set; } = [];
    [JsonPropertyName("purchasedPanelStoreGoods")] public List<string> PurchasedPanelStoreGoods { get; set; } = [];
    [JsonPropertyName("busFreeLimits")] public Dictionary<string, Dictionary<int, FactoryBusFreeLimitRecord>> BusFreeLimits { get; set; } = [];
    [JsonPropertyName("unlockedBusLines")] public Dictionary<string, List<string>> UnlockedBusLines { get; set; } = [];
    [JsonPropertyName("disableBackPowerAutoStartup")] public bool DisableBackPowerAutoStartup { get; set; }
    [JsonPropertyName("nextBlueprintUid")] public ulong NextBlueprintUid { get; set; } = 1;
    [JsonPropertyName("blueprints")] public List<FactoryBlueprintRecord> Blueprints { get; set; } = [];
    [JsonPropertyName("shareCodeToBpUid")] public Dictionary<string, ulong> ShareCodeToBpUid { get; set; } = [];
    [JsonPropertyName("forbidShare")] public bool ForbidShare { get; set; }
    [JsonPropertyName("forbidFetch")] public bool ForbidFetch { get; set; }
    [JsonPropertyName("reportedSignNodeIds")] public List<ulong> ReportedSignNodeIds { get; set; } = [];
    [JsonPropertyName("nextInteractiveObjectSeq"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong NextInteractiveObjectSeq { get; set; }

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

// --- Spaceship ---
public sealed class SpaceshipManufacturingOrderRecord
{
    [JsonPropertyName("formulaId")] public string FormulaId { get; set; } = "";
    [JsonPropertyName("remainProduceCount")] public int RemainProduceCount { get; set; }
    [JsonPropertyName("currentProgress")] public long CurrentProgress { get; set; }
}

public sealed class SpaceshipGrowBoxRecord
{
    [JsonPropertyName("boxId")] public int BoxId { get; set; }
    [JsonPropertyName("recipeId")] public string RecipeId { get; set; } = "";
    [JsonPropertyName("previewRecipeId")] public string PreviewRecipeId { get; set; } = "";
    [JsonPropertyName("progress")] public float Progress { get; set; }
    [JsonPropertyName("isReady")] public bool IsReady { get; set; }
}

public sealed class SpaceshipRoomRecord
{
    [JsonPropertyName("roomId")] public string RoomId { get; set; } = "";
    [JsonPropertyName("roomType")] public int RoomType { get; set; }
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("serialNum")] public int SerialNum { get; set; }
    [JsonPropertyName("stationedChars")] public List<string> StationedChars { get; set; } = [];
    [JsonPropertyName("stationedCharsA")] public List<string> StationedCharsA { get; set; } = [];
    [JsonPropertyName("stationedCharsB")] public List<string> StationedCharsB { get; set; } = [];
    [JsonPropertyName("autoSchedule")] public bool AutoSchedule { get; set; }
    [JsonPropertyName("startTsOffset")] public long StartTsOffset { get; set; }
    [JsonPropertyName("endTsOffset")] public long EndTsOffset { get; set; }
    [JsonPropertyName("appliesTeamType")] public int AppliesTeamType { get; set; }
    [JsonPropertyName("currentWorkingTeamType")] public int CurrentWorkingTeamType { get; set; } = 1;
    [JsonPropertyName("teamCount")] public int TeamCount { get; set; } = 2;
    [JsonPropertyName("manufacturingOrder")] public SpaceshipManufacturingOrderRecord? ManufacturingOrder { get; set; }
    [JsonPropertyName("productMap")] public Dictionary<string, int> ProductMap { get; set; } = [];
    [JsonPropertyName("growBoxes")] public List<SpaceshipGrowBoxRecord> GrowBoxes { get; set; } = [];
    [JsonPropertyName("inProgressExpeditionInstId")] public ulong InProgressExpeditionInstId { get; set; }
}

public sealed class SpaceshipCharRecord
{
    [JsonPropertyName("charId")] public string CharId { get; set; } = "";
    [JsonPropertyName("physicalStrength")] public float PhysicalStrength { get; set; } = 10000f;
    [JsonPropertyName("favorability")] public int Favorability { get; set; } = 1500;
    [JsonPropertyName("stationedRoomId")] public string StationedRoomId { get; set; } = "";
    [JsonPropertyName("isWorking")] public bool IsWorking { get; set; }
    [JsonPropertyName("teamType")] public int TeamType { get; set; }
    [JsonPropertyName("isPresented")] public bool IsPresented { get; set; }
    [JsonPropertyName("recvGiftCnt")] public int RecvGiftCnt { get; set; }
    [JsonPropertyName("tempRewardId")] public string TempRewardId { get; set; } = "";
    [JsonPropertyName("dailyAddFavorability")] public int DailyAddFavorability { get; set; }
    [JsonPropertyName("presentGiftMap")] public Dictionary<int, int> PresentGiftMap { get; set; } = [];
}

public sealed class SpaceshipAssistRecord
{
    [JsonPropertyName("helpOthersCount")] public int HelpOthersCount { get; set; }
    [JsonPropertyName("beHelpedCreditLeft")] public int BeHelpedCreditLeft { get; set; }
    [JsonPropertyName("beHelpedCountTotal")] public int BeHelpedCountTotal { get; set; }
    [JsonPropertyName("beHelpedCountMap")] public Dictionary<string, int> BeHelpedCountMap { get; set; } = [];
    [JsonPropertyName("helpedRoomIds")] public List<string> HelpedRoomIds { get; set; } = [];
}

public sealed class SpaceshipClueRecord
{
    [JsonPropertyName("clueId")] public int ClueId { get; set; }
    [JsonPropertyName("instId")] public ulong InstId { get; set; }
    [JsonPropertyName("fromRoleId")] public ulong FromRoleId { get; set; }
    [JsonPropertyName("expireTs")] public long ExpireTs { get; set; }
    [JsonPropertyName("generateTs")] public long GenerateTs { get; set; }
    [JsonPropertyName("isRead")] public bool IsRead { get; set; }
}

public sealed class SpaceshipGuestRoomRecord
{
    [JsonPropertyName("charPictureIds")] public List<uint> CharPictureIds { get; set; } = [];
    [JsonPropertyName("curMusicItem")] public string CurMusicItem { get; set; } = "item_music_fac_dijiang";
    [JsonPropertyName("unlockedMusicItems")] public List<string> UnlockedMusicItems { get; set; } = [];
    [JsonPropertyName("displayWeaponMap")] public Dictionary<int, List<ulong>> DisplayWeaponMap { get; set; } = [];
    [JsonPropertyName("displayCharIds")] public List<int> DisplayCharIds { get; set; } = [];
    [JsonPropertyName("nextClueInstId")] public ulong NextClueInstId { get; set; } = 1;
    [JsonPropertyName("selfClues")] public List<SpaceshipClueRecord> SelfClues { get; set; } = [];
    [JsonPropertyName("receiveClues")] public List<SpaceshipClueRecord> ReceiveClues { get; set; } = [];
    [JsonPropertyName("preReceiveClues")] public List<SpaceshipClueRecord> PreReceiveClues { get; set; } = [];
    [JsonPropertyName("placedClues")] public Dictionary<int, ulong> PlacedClues { get; set; } = [];
    [JsonPropertyName("nextInfoExchangeId")] public ulong NextInfoExchangeId { get; set; } = 1;
    [JsonPropertyName("infoExchangeInstId")] public ulong InfoExchangeInstId { get; set; }
    [JsonPropertyName("infoExchangeExpireTs")] public long InfoExchangeExpireTs { get; set; }
    [JsonPropertyName("collectClueProgress")] public double CollectClueProgress { get; set; }
    [JsonPropertyName("joinedInfoExchangeRoleIds")] public Dictionary<ulong, long> JoinedInfoExchangeRoleIds { get; set; } = [];
    [JsonPropertyName("recvClueCnt")] public int RecvClueCnt { get; set; }
    [JsonPropertyName("dailyClueIndex")] public int DailyClueIndex { get; set; }
    [JsonPropertyName("weeklyVisitRoleIds")] public List<ulong> WeeklyVisitRoleIds { get; set; } = [];
    [JsonPropertyName("weeklyJoinInfoExchangeCnt")] public int WeeklyJoinInfoExchangeCnt { get; set; }
    [JsonPropertyName("weeklyProdSupportCnt")] public int WeeklyProdSupportCnt { get; set; }
}

public sealed class SpaceshipExpeditionItemRecord
{
    [JsonPropertyName("instanceId")] public ulong InstanceId { get; set; }
    [JsonPropertyName("expeditionId")] public string ExpeditionId { get; set; } = "";
    [JsonPropertyName("status")] public int Status { get; set; } // 0=Available, 1=InProgress, 2=Completed
    [JsonPropertyName("expireTime")] public long ExpireTime { get; set; }
    [JsonPropertyName("assignedRoomId")] public string AssignedRoomId { get; set; } = "";
    [JsonPropertyName("progress")] public float Progress { get; set; }
    [JsonPropertyName("charIds")] public List<string> CharIds { get; set; } = [];
}

public sealed class SpaceshipExpeditionRegionRecord
{
    [JsonPropertyName("regionId")] public string RegionId { get; set; } = "";
    [JsonPropertyName("status")] public int Status { get; set; } = 1;
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("upgradeProgress")] public int UpgradeProgress { get; set; }
    [JsonPropertyName("manualRefreshCount")] public int ManualRefreshCount { get; set; }
    [JsonPropertyName("refreshExpeditionTimes")] public List<long> RefreshExpeditionTimes { get; set; } = [];
    [JsonPropertyName("expeditions")] public List<SpaceshipExpeditionItemRecord> Expeditions { get; set; } = [];
}

public sealed class SpaceshipExpeditionRecord
{
    [JsonPropertyName("infoTokens")] public int InfoTokens { get; set; } = 200;
    [JsonPropertyName("nextExpeditionInstId")] public ulong NextExpeditionInstId { get; set; } = 1;
    [JsonPropertyName("regions")] public Dictionary<string, SpaceshipExpeditionRegionRecord> Regions { get; set; } = [];
}

public sealed class PlayerSpaceshipData
{
    [JsonPropertyName("spaceshipChapterId")] public string SpaceshipChapterId { get; set; } = "domain_2";
    [JsonPropertyName("rooms")] public Dictionary<string, SpaceshipRoomRecord> Rooms { get; set; } = [];
    [JsonPropertyName("chars")] public Dictionary<string, SpaceshipCharRecord> Chars { get; set; } = [];
    [JsonPropertyName("blackboardKvs")] public Dictionary<int, int> BlackboardKvs { get; set; } = [];
    [JsonPropertyName("showcaseInfo")] public Dictionary<int, int> ShowcaseInfo { get; set; } = [];
    [JsonPropertyName("assist")] public SpaceshipAssistRecord Assist { get; set; } = new();
    [JsonPropertyName("guestRoom")] public SpaceshipGuestRoomRecord GuestRoom { get; set; } = new();
    [JsonPropertyName("expedition")] public SpaceshipExpeditionRecord Expedition { get; set; } = new();
    [JsonPropertyName("demolishedRoomIds")] public HashSet<string> DemolishedRoomIds { get; set; } = new(StringComparer.Ordinal);
    [JsonPropertyName("lastGiftResetDayUtc")] public int LastGiftResetDayUtc { get; set; }
}

// --- World POIs (Map Marks, KiteStation, DomainDepot, RecycleBin) ---
public sealed class DynamicMapMarkRecord
{
    [JsonPropertyName("id")] public uint Id { get; set; }
    [JsonPropertyName("sceneNumId")] public int SceneNumId { get; set; }
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("typ")] public int Typ { get; set; }
    [JsonPropertyName("tierIndex")] public int TierIndex { get; set; }
    [JsonPropertyName("tierId")] public string TierId { get; set; } = "";
}

public sealed class KiteStationEntrustTaskRecord
{
    [JsonPropertyName("sortIdx")] public int SortIdx { get; set; }
    [JsonPropertyName("status")] public int Status { get; set; }
    [JsonPropertyName("acceptKsLv")] public int AcceptKsLv { get; set; }
}

public sealed class KiteStationRecord
{
    [JsonPropertyName("kiteStationId")] public string KiteStationId { get; set; } = "";
    [JsonPropertyName("curLevel")] public int CurLevel { get; set; }
    [JsonPropertyName("unlockTms")] public long UnlockTms { get; set; }
    [JsonPropertyName("collectionRecords")] public ulong CollectionRecords { get; set; }
    [JsonPropertyName("collectionReward")] public uint CollectionReward { get; set; }
    [JsonPropertyName("entrustTasks")] public Dictionary<int, KiteStationEntrustTaskRecord> EntrustTasks { get; set; } = [];
}

public sealed class DomainDepotRecord
{
    [JsonPropertyName("domainDepotId")] public string DomainDepotId { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("canPackage")] public bool CanPackage { get; set; } = true;
    [JsonPropertyName("deliverInstId")] public ulong DeliverInstId { get; set; }
}

public sealed class DomainDepotBuyerRecord
{
    [JsonPropertyName("deliverNumId")] public int DeliverNumId { get; set; }
    [JsonPropertyName("buyerNumId")] public int BuyerNumId { get; set; }
    [JsonPropertyName("rewardValue")] public long RewardValue { get; set; }
    [JsonPropertyName("isCritical")] public bool IsCritical { get; set; }
    [JsonPropertyName("priceCfgIdx")] public int PriceCfgIdx { get; set; }
}

public sealed class DomainDepotDeliverRecord
{
    [JsonPropertyName("instId")] public ulong InstId { get; set; }
    [JsonPropertyName("domainDepotId")] public string DomainDepotId { get; set; } = "";
    [JsonPropertyName("domainDepotNumId")] public int DomainDepotNumId { get; set; }
    [JsonPropertyName("packageType")] public int PackageType { get; set; }
    [JsonPropertyName("packageProgress")] public int PackageProgress { get; set; }
    [JsonPropertyName("originalRoleId")] public ulong OriginalRoleId { get; set; }
    [JsonPropertyName("cargoIntegrity")] public int CargoIntegrity { get; set; } = 100;
    [JsonPropertyName("expireTs")] public long ExpireTs { get; set; }
    [JsonPropertyName("originalPrice")] public long OriginalPrice { get; set; }
    [JsonPropertyName("deliverPackType")] public int DeliverPackType { get; set; }
    [JsonPropertyName("deliverItemType")] public int DeliverItemType { get; set; }
    [JsonPropertyName("buyerList")] public List<DomainDepotBuyerRecord> BuyerList { get; set; } = [];
    [JsonPropertyName("selectedBuyerNumId")] public int SelectedBuyerNumId { get; set; }
    [JsonPropertyName("selectedBuyerId")] public string SelectedBuyerId { get; set; } = "";
    [JsonPropertyName("delegateRoleId")] public ulong DelegateRoleId { get; set; }
    [JsonPropertyName("finalPaymentValue")] public long FinalPaymentValue { get; set; }
    [JsonPropertyName("state")] public int State { get; set; }
    [JsonPropertyName("rewardCollected")] public bool RewardCollected { get; set; }
    [JsonPropertyName("items")] public Dictionary<string, long> Items { get; set; } = [];
}

public sealed class RecycleBinRecord
{
    [JsonPropertyName("recycleBinId")] public string RecycleBinId { get; set; } = "";
    [JsonPropertyName("lv")] public int Lv { get; set; }
    [JsonPropertyName("lastCollectTime")] public long LastCollectTime { get; set; }
}

public sealed class WorldEnergyGroupRecord
{
    [JsonPropertyName("gameGroupId")] public string GameGroupId { get; set; } = "";
    [JsonPropertyName("lastEnterTs")] public long LastEnterTs { get; set; }
    [JsonPropertyName("rewardedTypes")] public List<int> RewardedTypes { get; set; } = [];
    [JsonPropertyName("selectTerms")] public List<string> SelectTerms { get; set; } = [];
    [JsonPropertyName("unreceivedRewardGameId")] public string UnreceivedRewardGameId { get; set; } = "";
    [JsonPropertyName("dailyStartCount")] public int DailyStartCount { get; set; }
}

public sealed class SettlementRecord
{
    [JsonPropertyName("settlementId")] public string SettlementId { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("exp")] public long Exp { get; set; }
    [JsonPropertyName("officerCharTemplateId")] public int OfficerCharTemplateId { get; set; }
    [JsonPropertyName("unlockTs")] public long UnlockTs { get; set; }
    [JsonPropertyName("remainMoney")] public long RemainMoney { get; set; } = 999_999;
}

public sealed class SpInteractiveStateRecord
{
    [JsonPropertyName("hpRatio")] public ulong? HpRatio { get; set; }
    [JsonPropertyName("state")] public int? State { get; set; }
    [JsonPropertyName("availableList")] public List<bool>? AvailableList { get; set; }
    [JsonPropertyName("stateMulti")] public List<int>? StateMulti { get; set; }
    [JsonPropertyName("hornFinishId")] public int? HornFinishId { get; set; }
    [JsonPropertyName("lsEnabled")] public bool? LsEnabled { get; set; }
    [JsonPropertyName("movingPlatformState")] public int? MovingPlatformState { get; set; }
    [JsonPropertyName("movingPlatformPosIndex")] public int? MovingPlatformPosIndex { get; set; }
    [JsonPropertyName("relatedTargetStates")] public Dictionary<int, int>? RelatedTargetStates { get; set; }
    [JsonPropertyName("bitmapBits")] public List<int>? BitmapBits { get; set; }
    [JsonPropertyName("lastOpType")] public int LastOpType { get; set; }
}

public sealed class SpCheckpointRecord
{
    [JsonPropertyName("sceneNumId")] public int SceneNumId { get; set; }
    [JsonPropertyName("objId")] public ulong ObjId { get; set; }
    [JsonPropertyName("pos")] public float[] Pos { get; set; } = [];
    [JsonPropertyName("rot")] public float[] Rot { get; set; } = [];
    [JsonPropertyName("modifyTime")] public ulong ModifyTime { get; set; }
}

public sealed class PlayerWorldPoisData
{
    [JsonPropertyName("nextDynamicMarkId")] public uint NextDynamicMarkId { get; set; } = 1;
    [JsonPropertyName("dynamicMapMarks")] public List<DynamicMapMarkRecord> DynamicMapMarks { get; set; } = [];
    [JsonPropertyName("addedStaticMapMarks")] public List<int> AddedStaticMapMarks { get; set; } = [];
    [JsonPropertyName("deletedStaticMapMarks")] public List<int> DeletedStaticMapMarks { get; set; } = [];
    [JsonPropertyName("trackPointInstId")] public string TrackPointInstId { get; set; } = "";
    [JsonPropertyName("kiteStations")] public Dictionary<string, KiteStationRecord> KiteStations { get; set; } = [];
    [JsonPropertyName("domainDepots")] public Dictionary<string, DomainDepotRecord> DomainDepots { get; set; } = [];
    [JsonPropertyName("nextDeliverInstId")] public ulong NextDeliverInstId { get; set; } = 1;
    [JsonPropertyName("domainDepotDelivers")] public List<DomainDepotDeliverRecord> DomainDepotDelivers { get; set; } = [];
    [JsonPropertyName("curDeliverInstId")] public ulong CurDeliverInstId { get; set; }
    [JsonPropertyName("dailyTakeDelegateCount")] public int DailyTakeDelegateCount { get; set; }
    [JsonPropertyName("recycleBins")] public Dictionary<string, RecycleBinRecord> RecycleBins { get; set; } = [];
    [JsonPropertyName("domainEtherCounts")] public Dictionary<string, int> DomainEtherCounts { get; set; } = [];
    [JsonPropertyName("interactiveClientMetas")] public Dictionary<ulong, int> InteractiveClientMetas { get; set; } = [];
    [JsonPropertyName("lastCampId")] public string LastCampId { get; set; } = "";
    [JsonPropertyName("lastSafeZoneId")] public string LastSafeZoneId { get; set; } = "";
    [JsonPropertyName("worldEnergyGroups")] public Dictionary<string, WorldEnergyGroupRecord> WorldEnergyGroups { get; set; } = [];
    [JsonPropertyName("settlements")] public Dictionary<string, SettlementRecord> Settlements { get; set; } = [];
    [JsonPropertyName("domainDevExps")] public Dictionary<string, ulong> DomainDevExps { get; set; } = [];
    [JsonPropertyName("domainDevRewardedLevels")] public Dictionary<string, ulong> DomainDevRewardedLevels { get; set; } = [];
    [JsonPropertyName("domainDevReadVersions")] public Dictionary<string, string> DomainDevReadVersions { get; set; } = [];
    [JsonPropertyName("levelScriptStates")] public Dictionary<string, int> LevelScriptStates { get; set; } = [];
    [JsonPropertyName("interactiveMetas")] public Dictionary<string, string> InteractiveMetas { get; set; } = [];
    [JsonPropertyName("lastSafeZoneSceneId")] public int LastSafeZoneSceneId { get; set; }
    [JsonPropertyName("lastSafeZonePos")] public float[] LastSafeZonePos { get; set; } = [];
    [JsonPropertyName("lastSafeZoneRot")] public float[] LastSafeZoneRot { get; set; } = [];
    [JsonPropertyName("triggerVolumeCounts")] public Dictionary<string, int> TriggerVolumeCounts { get; set; } = [];
    [JsonPropertyName("submittedItems")] public List<string> SubmittedItems { get; set; } = [];
    [JsonPropertyName("npcMetas")] public Dictionary<string, Dictionary<string, string>> NpcMetas { get; set; } = [];
    [JsonPropertyName("touchedDungeonEntrances")] public List<string> TouchedDungeonEntrances { get; set; } = [];
    [JsonPropertyName("spInteractives")] public Dictionary<string, SpInteractiveStateRecord> SpInteractives { get; set; } = [];
    [JsonPropertyName("mapVars")] public Dictionary<string, Dictionary<int, long>> MapVars { get; set; } = [];
    [JsonPropertyName("spCheckpoints")] public Dictionary<string, SpCheckpointRecord> SpCheckpoints { get; set; } = [];
}

// --- Mail ---
public sealed class MailAttachmentRecord
{
    [JsonPropertyName("itemId")] public string ItemId { get; set; } = "";
    [JsonPropertyName("count")] public long Count { get; set; }
}

public sealed class MailRecord
{
    [JsonPropertyName("mailId")] public ulong MailId { get; set; }
    [JsonPropertyName("mailType")] public int MailType { get; set; }
    [JsonPropertyName("mailSubType")] public int MailSubType { get; set; }
    [JsonPropertyName("templateId")] public string TemplateId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("senderName")] public string SenderName { get; set; } = "";
    [JsonPropertyName("senderIcon")] public string SenderIcon { get; set; } = "";
    [JsonPropertyName("sendTime")] public long SendTime { get; set; }
    [JsonPropertyName("expireTime")] public long ExpireTime { get; set; }
    [JsonPropertyName("isRead")] public bool IsRead { get; set; }
    [JsonPropertyName("isAttachmentGot")] public bool IsAttachmentGot { get; set; }
    [JsonPropertyName("isStar")] public bool IsStar { get; set; }
    [JsonPropertyName("redDotRead")] public bool RedDotRead { get; set; }
    [JsonPropertyName("attachments")] public List<MailAttachmentRecord> Attachments { get; set; } = [];
}

public sealed class PlayerMailData
{
    [JsonPropertyName("nextMailId")] public ulong NextMailId { get; set; } = 1;
    [JsonPropertyName("mails")] public List<MailRecord> Mails { get; set; } = [];
}

// --- RedDot ---
public sealed class PlayerRedDotData
{
    [JsonPropertyName("removedNewItemIds")] public List<uint> RemovedNewItemIds { get; set; } = [];
    [JsonPropertyName("readFormulas")] public List<uint> ReadFormulas { get; set; } = [];
    [JsonPropertyName("readCharDocs")] public List<uint> ReadCharDocs { get; set; } = [];
    [JsonPropertyName("readCharVoices")] public List<uint> ReadCharVoices { get; set; } = [];
    [JsonPropertyName("readEquipFormulas")] public List<uint> ReadEquipFormulas { get; set; } = [];
    [JsonPropertyName("readWeekRaidMissions")] public List<uint> ReadWeekRaidMissions { get; set; } = [];
}

// --- BattlePass ---
public sealed class BattlePassTrackRecord
{
    [JsonPropertyName("trackId")] public string TrackId { get; set; } = "";
    [JsonPropertyName("activeType")] public int ActiveType { get; set; }
    [JsonPropertyName("claimedLevels")] public List<int> ClaimedLevels { get; set; } = [];
    [JsonPropertyName("recurringTimes")] public int RecurringTimes { get; set; }
}

public sealed class PlayerBattlePassData
{
    [JsonPropertyName("seasonId")] public string SeasonId { get; set; } = "bp_08";
    [JsonPropertyName("curLevel")] public int CurLevel { get; set; } = 1;
    [JsonPropertyName("curExp")] public int CurExp { get; set; }
    [JsonPropertyName("abscentCount")] public int AbscentCount { get; set; }
    [JsonPropertyName("originiumTrackUnlocked")] public bool OriginiumTrackUnlocked { get; set; }
    [JsonPropertyName("tracks")] public Dictionary<string, BattlePassTrackRecord> Tracks { get; set; } = [];
    [JsonPropertyName("taskStates")] public Dictionary<string, int> TaskStates { get; set; } = [];
}

// --- Profile Extras ---
public sealed class SnsDialogRecord
{
    [JsonPropertyName("dialogId")] public string DialogId { get; set; } = "";
    [JsonPropertyName("curContentId")] public string CurContentId { get; set; } = "";
    [JsonPropertyName("isEnd")] public bool IsEnd { get; set; }
    [JsonPropertyName("isRead")] public bool IsRead { get; set; }
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
    [JsonPropertyName("selectedOptions")] public List<int> SelectedOptions { get; set; } = [];
}

public sealed class SnsChatRecord
{
    [JsonPropertyName("chatId")] public string ChatId { get; set; } = "";
    [JsonPropertyName("dialogs")] public Dictionary<string, SnsDialogRecord> Dialogs { get; set; } = [];
}

public sealed class MonthlyCardRecord
{
    [JsonPropertyName("rewardTs")] public int RewardTs { get; set; }
    [JsonPropertyName("rewardId")] public string RewardId { get; set; } = "";
}

public sealed class PlayerProfileExtrasData
{
    [JsonPropertyName("achieveDisplay")] public Dictionary<int, int> AchieveDisplay { get; set; } = [];
    [JsonPropertyName("achieveDisplayDepot")] public List<int> AchieveDisplayDepot { get; set; } = [];
    [JsonPropertyName("birthdayMonth")] public int BirthdayMonth { get; set; }
    [JsonPropertyName("birthdayDay")] public int BirthdayDay { get; set; }
    [JsonPropertyName("birthdayVisible")] public bool BirthdayVisible { get; set; } = true;
    [JsonPropertyName("checkInRewardDays")] public Dictionary<string, List<uint>> CheckInRewardDays { get; set; } = [];
    [JsonPropertyName("checkInLoginDays")] public Dictionary<string, int> CheckInLoginDays { get; set; } = [];
    [JsonPropertyName("checkInLastLoginDateUtc")] public Dictionary<string, string> CheckInLastLoginDateUtc { get; set; } = [];
    [JsonPropertyName("calendarCheckInCounts")] public Dictionary<string, int> CalendarCheckInCounts { get; set; } = [];
    [JsonPropertyName("calendarCheckInLastDay")] public Dictionary<string, string> CalendarCheckInLastDay { get; set; } = [];
    [JsonPropertyName("activityTakenMilestones")] public Dictionary<string, List<string>> ActivityTakenMilestones { get; set; } = [];
    [JsonPropertyName("userAvatarId")] public uint UserAvatarId { get; set; } = 7;
    [JsonPropertyName("userAvatarFrameId")] public uint UserAvatarFrameId { get; set; } = 3;
    [JsonPropertyName("businessCardTopicId")] public uint BusinessCardTopicId { get; set; } = 11;
    [JsonPropertyName("signature")] public string Signature { get; set; } = "";
    [JsonPropertyName("displayCharObjIds")] public List<ulong> DisplayCharObjIds { get; set; } = [];
    [JsonPropertyName("businessCardExpandFlag")] public bool BusinessCardExpandFlag { get; set; }
    [JsonPropertyName("hideSeasonTowerRecordFlag")] public bool HideSeasonTowerRecordFlag { get; set; }
    [JsonPropertyName("clientSettingBase64")] public string ClientSettingBase64 { get; set; } = "";
    [JsonPropertyName("clientLanguage")] public int ClientLanguage { get; set; }
    [JsonPropertyName("stats")] public Dictionary<int, uint> Stats { get; set; } = [];
    [JsonPropertyName("statEntries")] public Dictionary<string, uint> StatEntries { get; set; } = [];
    [JsonPropertyName("completedMiniGames")] public List<string> CompletedMiniGames { get; set; } = [];
    [JsonPropertyName("latestUnlockWikis")] public List<string> LatestUnlockWikis { get; set; } = [];
    [JsonPropertyName("snsChats")] public Dictionary<string, SnsChatRecord> SnsChats { get; set; } = [];
    [JsonPropertyName("monthlyCardValidEndTs")] public int MonthlyCardValidEndTs { get; set; }
    [JsonPropertyName("monthlyCardLastRewardTs")] public int MonthlyCardLastRewardTs { get; set; }
    [JsonPropertyName("monthlyCardRecords")] public List<MonthlyCardRecord> MonthlyCardRecords { get; set; } = [];
    [JsonPropertyName("skippedChapters")] public List<string> SkippedChapters { get; set; } = [];
    [JsonPropertyName("newMissionTagsDone")] public List<string> NewMissionTagsDone { get; set; } = [];
}

// --- Ranch ---
public sealed class RanchStableRecord
{
    [JsonPropertyName("stableId")] public string StableId { get; set; } = "";
    [JsonPropertyName("unlocked")] public bool Unlocked { get; set; }
    [JsonPropertyName("animalId")] public string AnimalId { get; set; } = "";
    [JsonPropertyName("feedCount")] public int FeedCount { get; set; }
    [JsonPropertyName("productCount")] public int ProductCount { get; set; }
    [JsonPropertyName("lastFeedTs")] public long LastFeedTs { get; set; }
    [JsonPropertyName("lastProduceTs")] public long LastProduceTs { get; set; }
}

public sealed class PlayerRanchData
{
    [JsonPropertyName("stables")] public Dictionary<string, RanchStableRecord> Stables { get; set; } = [];
    [JsonPropertyName("isAutoFeed")] public bool IsAutoFeed { get; set; }
    [JsonPropertyName("autoFeedId")] public string AutoFeedId { get; set; } = "";
}

// --- Gameplay Modes ---
public sealed class ShootingRangeData
{
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("chipConfig")] public Dictionary<string, List<string>> ChipConfig { get; set; } = [];
    [JsonPropertyName("dailyStars")] public int DailyStars { get; set; }
    [JsonPropertyName("passedSimulateTrain")] public List<string> PassedSimulateTrain { get; set; } = [];
}

public sealed class WeekRaidMissionRecord
{
    [JsonPropertyName("missionId")] public string MissionId { get; set; } = "";
    [JsonPropertyName("state")] public int State { get; set; }
    [JsonPropertyName("progress")] public int Progress { get; set; }
    [JsonPropertyName("target")] public int Target { get; set; }
    [JsonPropertyName("isPinned")] public bool IsPinned { get; set; }
}

public sealed class WeekRaidData
{
    [JsonPropertyName("gameId")] public string GameId { get; set; } = "";
    [JsonPropertyName("bpScore")] public int BpScore { get; set; }
    [JsonPropertyName("receivedBpNodeIds")] public List<int> ReceivedBpNodeIds { get; set; } = [];
    [JsonPropertyName("unlockTechIds")] public List<string> UnlockTechIds { get; set; } = [];
    [JsonPropertyName("unlockPictorialIds")] public List<string> UnlockPictorialIds { get; set; } = [];
    [JsonPropertyName("claimedPictorialIds")] public List<string> ClaimedPictorialIds { get; set; } = [];
    [JsonPropertyName("scheduledMissions")] public List<WeekRaidMissionRecord> ScheduledMissions { get; set; } = [];
    [JsonPropertyName("randomMissions")] public List<WeekRaidMissionRecord> RandomMissions { get; set; } = [];
    [JsonPropertyName("pinMissionId")] public string PinMissionId { get; set; } = "";
    [JsonPropertyName("refreshCount")] public int RefreshCount { get; set; }
    [JsonPropertyName("bombCount")] public int BombCount { get; set; }
    [JsonPropertyName("readVersion")] public string ReadVersion { get; set; } = "";
    [JsonPropertyName("dangerMeter")] public int DangerMeter { get; set; }
    [JsonPropertyName("triggeredRegions")] public List<string> TriggeredRegions { get; set; } = [];
}

public sealed class GamblingBattleData
{
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("dailyPlayCount")] public int DailyPlayCount { get; set; }
    [JsonPropertyName("dailyDoubleCount")] public int DailyDoubleCount { get; set; }
    [JsonPropertyName("dailyFoldCount")] public int DailyFoldCount { get; set; }
    [JsonPropertyName("cardPoolId")] public string CardPoolId { get; set; } = "";
    [JsonPropertyName("handCards")] public List<int> HandCards { get; set; } = [];
    [JsonPropertyName("doublePrize")] public bool DoublePrize { get; set; }
    [JsonPropertyName("unlimitedMode")] public bool UnlimitedMode { get; set; }
    [JsonPropertyName("inGame")] public bool InGame { get; set; }
    [JsonPropertyName("lastRefreshTs")] public long LastRefreshTs { get; set; }
}

public sealed class GamblingDungeonData
{
    [JsonPropertyName("isDouble")] public bool IsDouble { get; set; }
    [JsonPropertyName("hasDouble")] public bool HasDouble { get; set; }
    [JsonPropertyName("handCards")] public List<int> HandCards { get; set; } = [];
    [JsonPropertyName("handType")] public int HandType { get; set; }
    [JsonPropertyName("cardPoolId")] public string CardPoolId { get; set; } = "";
    [JsonPropertyName("isMatchHandType")] public bool IsMatchHandType { get; set; }
}

public sealed class ActivityTeamRecord
{
    [JsonPropertyName("charObjIds")] public List<ulong> CharObjIds { get; set; } = [];
    [JsonPropertyName("leaderObjId")] public ulong LeaderObjId { get; set; }
    [JsonPropertyName("comboSkillOrder")] public List<ulong> ComboSkillOrder { get; set; } = [];
    [JsonPropertyName("presetTeamId")] public string PresetTeamId { get; set; } = "";
}

public sealed class PlayerActivitiesData
{
    [JsonPropertyName("baseMultiStageClaimed")] public Dictionary<string, List<string>> BaseMultiStageClaimed { get; set; } = [];
    [JsonPropertyName("conditionalMultiStageClaimed")] public Dictionary<string, List<string>> ConditionalMultiStageClaimed { get; set; } = [];
    [JsonPropertyName("charTrialClaimed")] public Dictionary<string, List<string>> CharTrialClaimed { get; set; } = [];
    [JsonPropertyName("weeklyTaskClaimed")] public Dictionary<string, List<string>> WeeklyTaskClaimed { get; set; } = [];
    [JsonPropertyName("weeklyMilestoneClaimed")] public Dictionary<string, List<string>> WeeklyMilestoneClaimed { get; set; } = [];
    [JsonPropertyName("taskGained")] public Dictionary<string, List<string>> TaskGained { get; set; } = [];
    [JsonPropertyName("taskMilestoneClaimed")] public Dictionary<string, List<string>> TaskMilestoneClaimed { get; set; } = [];
    [JsonPropertyName("lotteryDrawCounts")] public Dictionary<string, int> LotteryDrawCounts { get; set; } = [];
    [JsonPropertyName("racingMilestonesClaimed")] public Dictionary<string, List<string>> RacingMilestonesClaimed { get; set; } = [];
    [JsonPropertyName("activityTeams")] public Dictionary<string, ActivityTeamRecord> ActivityTeams { get; set; } = [];
    [JsonPropertyName("reflowOneTimeClaimed")] public List<string> ReflowOneTimeClaimed { get; set; } = [];
    [JsonPropertyName("completedQuestionnaires")] public List<string> CompletedQuestionnaires { get; set; } = [];
    [JsonPropertyName("readPushes")] public List<string> ReadPushes { get; set; } = [];
    [JsonPropertyName("readNotifies")] public List<string> ReadNotifies { get; set; } = [];
}

public sealed class PlayerGameplayModesData
{
    [JsonPropertyName("shootingRange")] public ShootingRangeData ShootingRange { get; set; } = new();
    [JsonPropertyName("weekRaid")] public WeekRaidData WeekRaid { get; set; } = new();
    [JsonPropertyName("gamblingBattle")] public GamblingBattleData GamblingBattle { get; set; } = new();
    [JsonPropertyName("gamblingDungeon")] public GamblingDungeonData GamblingDungeon { get; set; } = new();
    [JsonPropertyName("activities")] public PlayerActivitiesData Activities { get; set; } = new();
}

// --- Inn Management ---
public sealed class InnMilestoneTaskRecord
{
    [JsonPropertyName("taskId")] public string TaskId { get; set; } = "";
    [JsonPropertyName("progress")] public int Progress { get; set; }
    [JsonPropertyName("claimed")] public bool Claimed { get; set; }
}

public sealed class InnOrderRecord
{
    [JsonPropertyName("orderId")] public int OrderId { get; set; }
    [JsonPropertyName("deskId")] public int DeskId { get; set; }
    [JsonPropertyName("dishId")] public string DishId { get; set; } = "";
    [JsonPropertyName("isDrink")] public bool IsDrink { get; set; }
    [JsonPropertyName("isRare")] public bool IsRare { get; set; }
    [JsonPropertyName("state")] public int State { get; set; }
}

public sealed class InnDishRecord
{
    [JsonPropertyName("orderId")] public int OrderId { get; set; }
    [JsonPropertyName("dishId")] public string DishId { get; set; } = "";
    [JsonPropertyName("isDrink")] public bool IsDrink { get; set; }
    [JsonPropertyName("isRare")] public bool IsRare { get; set; }
}

public sealed class InnDeskRecord
{
    [JsonPropertyName("deskId")] public int DeskId { get; set; }
    [JsonPropertyName("status")] public int Status { get; set; }
    [JsonPropertyName("pendingGold")] public int PendingGold { get; set; }
    [JsonPropertyName("orderIds")] public List<int> OrderIds { get; set; } = [];
}

public sealed class InnActiveGameState
{
    [JsonPropertyName("inGame")] public bool InGame { get; set; }
    [JsonPropertyName("stageId")] public string StageId { get; set; } = "";
    [JsonPropertyName("startTs")] public long StartTs { get; set; }
    [JsonPropertyName("paused")] public bool Paused { get; set; }
    [JsonPropertyName("timeStopped")] public bool TimeStopped { get; set; }
    [JsonPropertyName("pausedAtMs")] public long PausedAtMs { get; set; }
    [JsonPropertyName("accumulatedPausedMs")] public long AccumulatedPausedMs { get; set; }
    [JsonPropertyName("rushActive")] public bool RushActive { get; set; }
    [JsonPropertyName("guestGeneratePaused")] public bool GuestGeneratePaused { get; set; }
    [JsonPropertyName("score")] public int Score { get; set; }
    [JsonPropertyName("servedCount")] public int ServedCount { get; set; }
    [JsonPropertyName("earnedGold")] public int EarnedGold { get; set; }
    [JsonPropertyName("nextOrderId")] public int NextOrderId { get; set; } = 1;
    [JsonPropertyName("orders")] public List<InnOrderRecord> Orders { get; set; } = [];
    [JsonPropertyName("trayDishes")] public List<InnDishRecord> TrayDishes { get; set; } = [];
    [JsonPropertyName("desks")] public List<InnDeskRecord> Desks { get; set; } = [];
}

public sealed class PlayerInnManagementData
{
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("exp")] public int Exp { get; set; }
    [JsonPropertyName("customerVolume")] public int CustomerVolume { get; set; } = 100;
    [JsonPropertyName("nextTs")] public long NextTs { get; set; }
    [JsonPropertyName("shopDepotFirst")] public bool ShopDepotFirst { get; set; }
    [JsonPropertyName("starRecords")] public Dictionary<string, int> StarRecords { get; set; } = [];
    [JsonPropertyName("historyMaxScores")] public Dictionary<string, int> HistoryMaxScores { get; set; } = [];
    [JsonPropertyName("milestoneLevel")] public int MilestoneLevel { get; set; } = 1;
    [JsonPropertyName("milestoneExp")] public int MilestoneExp { get; set; }
    [JsonPropertyName("claimedMilestoneLevels")] public List<int> ClaimedMilestoneLevels { get; set; } = [];
    [JsonPropertyName("milestoneTasks")] public Dictionary<string, InnMilestoneTaskRecord> MilestoneTasks { get; set; } = [];
    [JsonPropertyName("currentSettingBase64")] public string CurrentSettingBase64 { get; set; } = "";
    [JsonPropertyName("topicSettingsBase64")] public Dictionary<string, string> TopicSettingsBase64 { get; set; } = [];
    [JsonPropertyName("activeGame")] public InnActiveGameState? ActiveGame { get; set; }
}

// --- Social / Friends / Chat ---
public sealed class FriendEntryRecord
{
    [JsonPropertyName("roleId")] public ulong RoleId { get; set; }
    [JsonPropertyName("createTime")] public long CreateTime { get; set; }
    [JsonPropertyName("remarkName")] public string RemarkName { get; set; } = "";
}

public sealed class FriendRequestRecord
{
    [JsonPropertyName("roleId")] public ulong RoleId { get; set; }
    [JsonPropertyName("createTime")] public long CreateTime { get; set; }
    [JsonPropertyName("applyPhaseId")] public string ApplyPhaseId { get; set; } = "";
    [JsonPropertyName("applyPanelId")] public string ApplyPanelId { get; set; } = "";
    [JsonPropertyName("socialBuildingTemplateId")] public string SocialBuildingTemplateId { get; set; } = "";
}

public sealed class FriendChatMsgRecord
{
    [JsonPropertyName("msgIndex")] public uint MsgIndex { get; set; }
    [JsonPropertyName("ownerId")] public ulong OwnerId { get; set; }
    [JsonPropertyName("ts")] public long Ts { get; set; }
    [JsonPropertyName("type")] public int Type { get; set; }
    [JsonPropertyName("extraFlag")] public int ExtraFlag { get; set; }
    [JsonPropertyName("presetOrEmojiNumId")] public int PresetOrEmojiNumId { get; set; }
    [JsonPropertyName("chapterId")] public string ChapterId { get; set; } = "";
    [JsonPropertyName("nodeId")] public uint NodeId { get; set; }
    [JsonPropertyName("sceneNumId")] public int SceneNumId { get; set; }
    [JsonPropertyName("templateId")] public int TemplateId { get; set; }
    [JsonPropertyName("pos")] public float[] Pos { get; set; } = [];
    [JsonPropertyName("dirY")] public int DirY { get; set; }
    [JsonPropertyName("sharedCode")] public string SharedCode { get; set; } = "";
    [JsonPropertyName("gameId")] public int GameId { get; set; }
    [JsonPropertyName("isMatchRoom")] public bool IsMatchRoom { get; set; }
    [JsonPropertyName("roomShareCode")] public string RoomShareCode { get; set; } = "";
    [JsonPropertyName("roomStrId")] public string RoomStrId { get; set; } = "";
}

public sealed class FriendChatThreadRecord
{
    [JsonPropertyName("peerRoleId")] public ulong PeerRoleId { get; set; }
    [JsonPropertyName("isOpen")] public bool IsOpen { get; set; } = true;
    [JsonPropertyName("readIndex")] public uint ReadIndex { get; set; }
    [JsonPropertyName("newestIndex")] public uint NewestIndex { get; set; }
    [JsonPropertyName("messages")] public List<FriendChatMsgRecord> Messages { get; set; } = [];
}

public sealed class PlayerSocialData
{
    [JsonPropertyName("friends")] public Dictionary<ulong, FriendEntryRecord> Friends { get; set; } = [];
    [JsonPropertyName("incomingRequests")] public List<FriendRequestRecord> IncomingRequests { get; set; } = [];
    [JsonPropertyName("outgoingRequests")] public List<ulong> OutgoingRequests { get; set; } = [];
    [JsonPropertyName("blackList")] public List<ulong> BlackList { get; set; } = [];
    [JsonPropertyName("chatThreads")] public Dictionary<ulong, FriendChatThreadRecord> ChatThreads { get; set; } = [];
    [JsonPropertyName("psnOnly")] public bool PsnOnly { get; set; }
    [JsonPropertyName("dailySubmitRequestCnt")] public int DailySubmitRequestCnt { get; set; }
    [JsonPropertyName("dailySocialBuildingShareCnt")] public int DailySocialBuildingShareCnt { get; set; }
    [JsonPropertyName("dailyBluePrintShareCnt")] public int DailyBluePrintShareCnt { get; set; }
    [JsonPropertyName("lastLoginTime")] public long LastLoginTime { get; set; }
    [JsonPropertyName("lastLogoutTime")] public long LastLogoutTime { get; set; }
    [JsonPropertyName("cardGameCharTemplateId")] public string CardGameCharTemplateId { get; set; } = "";
    [JsonPropertyName("newbieGuideDoneGameIds")] public List<int> NewbieGuideDoneGameIds { get; set; } = [];
    [JsonPropertyName("settledMultiplayerRoomIds")] public List<string> SettledMultiplayerRoomIds { get; set; } = [];
}
