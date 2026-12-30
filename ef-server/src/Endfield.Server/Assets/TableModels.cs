using System.Text.Json.Serialization;

namespace Endfield.Server.Assets;

public sealed record KeyValueEntry<TKey, TValue>(
    [property: JsonPropertyName("Key")] TKey Key,
    [property: JsonPropertyName("Value")] TValue Value);

public sealed record Vec3(
    [property: JsonPropertyName("x")] float X,
    [property: JsonPropertyName("y")] float Y,
    [property: JsonPropertyName("z")] float Z);

public sealed record AttributePair(
    [property: JsonPropertyName("attrType")] int AttrType,
    [property: JsonPropertyName("attrValue")] double AttrValue);

public sealed record AttributeData(
    [property: JsonPropertyName("attrs")] List<AttributePair> Attrs);

public sealed record AttributeDataPack(
    [property: JsonPropertyName("Attribute")] AttributeData Attribute,
    [property: JsonPropertyName("breakStage")] int BreakStage);

public sealed record CharacterData(
    [property: JsonPropertyName("charId")] string CharId,
    [property: JsonPropertyName("rarity")] uint Rarity,
    [property: JsonPropertyName("weaponType")] uint WeaponType,
    [property: JsonPropertyName("profession")] uint Profession,
    [property: JsonPropertyName("attributes")] List<AttributeDataPack> Attributes,
    [property: JsonPropertyName("engName")] string? EngName = null,
    [property: JsonPropertyName("name")] string? Name = null);

public sealed record CharBreakStageData(
    [property: JsonPropertyName("breakStage")] uint BreakStage,
    [property: JsonPropertyName("maxCharLevel")] uint MaxCharLevel,
    [property: JsonPropertyName("minCharLevel")] uint MinCharLevel,
    [property: JsonPropertyName("normalAttackSkillLevel")] uint NormalAttackSkillLevel,
    [property: JsonPropertyName("normalSkillLevel")] uint NormalSkillLevel,
    [property: JsonPropertyName("ultimateSkillLevel")] uint UltimateSkillLevel,
    [property: JsonPropertyName("comboSkillLevel")] uint ComboSkillLevel);

public sealed record SkillNodeInfo([property: JsonPropertyName("breakStage")] uint BreakStage);
public sealed record AttributeNodeInfo([property: JsonPropertyName("breakStage")] uint BreakStage);

public sealed record TalentNodeData(
    [property: JsonPropertyName("nodeId")] string NodeId,
    [property: JsonPropertyName("nodeType")] uint NodeType,
    [property: JsonPropertyName("factorySkillNodeInfo")] SkillNodeInfo? FactorySkillNodeInfo,
    [property: JsonPropertyName("passiveSkillNodeInfo")] SkillNodeInfo? PassiveSkillNodeInfo,
    [property: JsonPropertyName("attributeNodeInfo")] AttributeNodeInfo? AttributeNodeInfo);

public sealed record CharBreakCostData(
    [property: JsonPropertyName("breakStage")] uint BreakStage,
    [property: JsonPropertyName("nodeId")] string NodeId,
    [property: JsonPropertyName("nodeType")] uint NodeType,
    [property: JsonPropertyName("requiredItem")] List<ItemCountEntry>? RequiredItem = null);

public sealed record ItemCountEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("count")] int Count);

public sealed record SkillGroupData(
    [property: JsonPropertyName("skillGroupType")] uint SkillGroupType);

public sealed record CharGrowthData(
    [property: JsonPropertyName("talentNodeMap")] List<KeyValueEntry<string, TalentNodeData>> TalentNodeMap,
    [property: JsonPropertyName("charBreakCostMap")] List<KeyValueEntry<string, CharBreakCostData>> CharBreakCostMap,
    [property: JsonPropertyName("skillGroupMap")] List<KeyValueEntry<string, SkillGroupData>> SkillGroupMap);

public sealed record CharWpnRecommendData(
    [property: JsonPropertyName("charId")] string CharId,
    [property: JsonPropertyName("weaponIds1")] List<string> WeaponIds1,
    [property: JsonPropertyName("weaponIds2")] List<string> WeaponIds2,
    [property: JsonPropertyName("weaponIds3")] List<string> WeaponIds3);

public sealed record WeaponBasicData(
    [property: JsonPropertyName("weaponId")] string WeaponId,
    [property: JsonPropertyName("rarity")] uint Rarity,
    [property: JsonPropertyName("weaponType")] uint WeaponType,
    [property: JsonPropertyName("maxLv")] uint MaxLv,
    [property: JsonPropertyName("engName")] string? EngName = null,
    [property: JsonPropertyName("levelTemplateId")] string? LevelTemplateId = null,
    [property: JsonPropertyName("breakthroughTemplateId")] string? BreakthroughTemplateId = null,
    [property: JsonPropertyName("talentTemplateId")] string? TalentTemplateId = null);

public sealed record DomainDevelopmentLevelEffect(
    [property: JsonPropertyName("levelId")] string LevelId,
    [property: JsonPropertyName("bandwidth")] int Bandwidth,
    [property: JsonPropertyName("battleBuildingLimit")] int BattleBuildingLimit,
    [property: JsonPropertyName("travelPoleLimit")] int TravelPoleLimit);

public sealed record DomainDevelopmentLevelEntry(
    [property: JsonPropertyName("domainDevelopmentLevel")] uint DomainDevelopmentLevel,
    [property: JsonPropertyName("domainDevelopmentLevelEffect")] List<KeyValueEntry<string, DomainDevelopmentLevelEffect>>? DomainDevelopmentLevelEffect = null,
    [property: JsonPropertyName("levelUpExp")] long LevelUpExp = 0,
    [property: JsonPropertyName("rewardId")] string RewardId = "",
    [property: JsonPropertyName("versionStart")] string VersionStart = "");

public sealed record DomainData(
    [property: JsonPropertyName("domainId")] string DomainId,
    [property: JsonPropertyName("levelGroup")] List<string> LevelGroup,
    [property: JsonPropertyName("facTechPackageId")] string? FacTechPackageId = null,
    [property: JsonPropertyName("domainDevelopmentLevel")] List<DomainDevelopmentLevelEntry>? DomainDevelopmentLevel = null,
    [property: JsonPropertyName("domainGoldItemId")] string DomainGoldItemId = "");

public sealed record EnemyAttributeTemplateData(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("levelDependentAttributes")] List<AttributeData> LevelDependentAttributes,
    [property: JsonPropertyName("levelIndependentAttributes")] AttributeData LevelIndependentAttributes);

public sealed record StrToNumContainer(
    [property: JsonPropertyName("dic")] List<KeyValueEntry<string, int>> Dic);

public sealed record NumToStrContainer(
    [property: JsonPropertyName("dic")] List<KeyValueEntry<int, string>> Dic);

public sealed record GachaCharPoolData(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("gachaPoolVersion")] int GachaPoolVersion,
    [property: JsonPropertyName("sortId")] int SortId,
    [property: JsonPropertyName("ticketGachaSingleLt")] string? TicketGachaSingleLt,
    [property: JsonPropertyName("ticketGachaTenLt")] string? TicketGachaTenLt,
    [property: JsonPropertyName("upCharIds")] List<string>? UpCharIds);

public sealed record GachaCharPoolContentEntry(
    [property: JsonPropertyName("charId")] string CharId,
    [property: JsonPropertyName("isHardGuaranteeItem")] bool IsHardGuaranteeItem,
    [property: JsonPropertyName("starLevel")] int StarLevel);

public sealed record GachaCharPoolContentData(
    [property: JsonPropertyName("list")] List<GachaCharPoolContentEntry>? List);

public sealed record GachaWeaponPoolData(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("gachaPoolVersion")] int GachaPoolVersion,
    [property: JsonPropertyName("sortId")] int SortId,
    [property: JsonPropertyName("ticketGachaTenLt")] string? TicketGachaTenLt,
    [property: JsonPropertyName("upWeaponIds")] List<string>? UpWeaponIds);

public sealed record GachaWeaponPoolContentEntry(
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("isHardGuaranteeItem")] bool IsHardGuaranteeItem,
    [property: JsonPropertyName("starLevel")] int StarLevel,
    [property: JsonPropertyName("randomWeight")] int RandomWeight);

public sealed record GachaWeaponPoolContentData(
    [property: JsonPropertyName("list")] List<GachaWeaponPoolContentEntry>? List);

// Config files under assets/configs/
public sealed record CommonSkillEntry(
    [property: JsonPropertyName("skillId")] string SkillId,
    [property: JsonPropertyName("skillType")] uint SkillType);

public sealed record CommonSkillCharacterList(
    [property: JsonPropertyName("skillConfigs")] List<CommonSkillEntry> SkillConfigs);

public sealed record CommonSkillConfigInner(
    [property: JsonPropertyName("Character")] CommonSkillCharacterList Character);

public sealed record CommonSkillConfigRoot(
    [property: JsonPropertyName("config")] CommonSkillConfigInner Config);

public sealed record LevelConfigData(
    [property: JsonPropertyName("m_id")] string Id,
    [property: JsonPropertyName("m_idNum")] int IdNum,
    [property: JsonPropertyName("m_playerInitPos")] Vec3 PlayerInitPos,
    [property: JsonPropertyName("m_playerInitRot")] Vec3 PlayerInitRot,
    [property: JsonPropertyName("m_mapIdStr")] string? MapIdStr = null);

public sealed record MapMarkBasicData(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("markInstId")] string MarkInstId,
    [property: JsonPropertyName("pos")] Vec3 Pos,
    [property: JsonPropertyName("mistMap")] uint MistMap,
    [property: JsonPropertyName("defaultVisible")] bool DefaultVisible = false,
    [property: JsonPropertyName("serverMarkIndex")] int ServerMarkIndex = -1);

public sealed record ClientSingleMapMarkData(
    [property: JsonPropertyName("basicData")] MapMarkBasicData BasicData);

public sealed record TeleportValidationEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("teleportReason")] int TeleportReason,
    [property: JsonPropertyName("sceneId")] string? SceneId,
    [property: JsonPropertyName("position")] Vec3 Position);

public sealed record TeleportValidationRoot(
    [property: JsonPropertyName("teleportValidationDatas")] Dictionary<string, TeleportValidationEntry> TeleportValidationDatas);

public sealed record WorldEntityBriefInfo(
    [property: JsonPropertyName("entityType")] uint EntityType,
    [property: JsonPropertyName("detailId")] string? DetailId,
    [property: JsonPropertyName("position")] Vec3 Position,
    [property: JsonPropertyName("rotation")] Vec3 Rotation);

public sealed record ScriptEntityIdEntry(
    [property: JsonPropertyName("scriptIdGlobal")] ulong ScriptIdGlobal,
    [property: JsonPropertyName("slotId")] uint SlotId);

public sealed record ScriptEnemySpawnInfo(
    ulong ScriptIdGlobal,
    uint SlotId,
    int LevelId,
    string DetailId,
    Vec3 Position,
    Vec3 Rotation);

public sealed record WorldEntityRegistryRoot(
    [property: JsonPropertyName("worldEntityBriefInfos")] Dictionary<ulong, WorldEntityBriefInfo> WorldEntityBriefInfos,
    [property: JsonPropertyName("m_scriptEntityIdList")] List<ScriptEntityIdEntry>? ScriptEntityIdList = null,
    [property: JsonPropertyName("m_scriptEntityBriefInfo")] List<WorldEntityBriefInfo>? ScriptEntityBriefInfo = null);

public sealed record NpcProxyExConditionEntry(
    [property: JsonPropertyName("missionId")] string? MissionId,
    [property: JsonPropertyName("dialogId")] string? DialogId);

public sealed record NpcProxyInfoEntry(
    [property: JsonPropertyName("npcProxyType")] int NpcProxyType,
    [property: JsonPropertyName("npcId")] string? NpcId,
    [property: JsonPropertyName("npcNameId")] string? NpcNameId,
    [property: JsonPropertyName("mapId")] string? MapId);

public sealed record NpcProxyExDataRoot(
    [property: JsonPropertyName("proxyInfoData")] Dictionary<string, NpcProxyInfoEntry>? ProxyInfoData,
    [property: JsonPropertyName("proxyNumId2Str")] Dictionary<string, string>? ProxyNumId2Str,
    [property: JsonPropertyName("data")] Dictionary<string, List<NpcProxyExConditionEntry>>? Data = null);

public sealed record NpcProxyActiveEntry(
    int ProxyNumId,
    int ActiveCondIndex,
    string ProxyId,
    string NpcId);

public sealed record ActivityConstRoot(
    [property: JsonPropertyName("ActivityBenefitsMainlineNormalMissionIds")] List<string> ActivityBenefitsMainlineNormalMissionIds);

public sealed record ShortEntityIdEntry(
    [property: JsonPropertyName("sceneName")] string SceneName,
    [property: JsonPropertyName("ids")] Dictionary<string, ulong> Ids);

// Factory 3D Building Ranges, Chapter Mine Points & Miner Specs
public sealed record FactoryBuildingRangeData(
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("depth")] int Depth,
    [property: JsonPropertyName("x")] int X = 0,
    [property: JsonPropertyName("y")] int Y = 0,
    [property: JsonPropertyName("z")] int Z = 0);

public sealed record FactoryBuildingDimensionEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("liquidEnabled")] bool LiquidEnabled = false,
    [property: JsonPropertyName("range")] FactoryBuildingRangeData? Range = null);

public sealed record FactoryMineTransformEntry(
    [property: JsonPropertyName("face")] int Face,
    [property: JsonPropertyName("posX")] int PosX,
    [property: JsonPropertyName("posZ")] int PosZ,
    [property: JsonPropertyName("voxelX")] int VoxelX,
    [property: JsonPropertyName("voxelY")] int VoxelY,
    [property: JsonPropertyName("voxelZ")] int VoxelZ);

public sealed record FactoryMinePointEntry(
    [property: JsonPropertyName("logicId")] long LogicId,
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("protoId")] string ProtoId,
    [property: JsonPropertyName("mineHeight")] float MineHeight,
    [property: JsonPropertyName("offset")] float Offset,
    [property: JsonPropertyName("densityLevel")] List<int>? DensityLevel,
    [property: JsonPropertyName("trans")] FactoryMineTransformEntry Trans);

public sealed record FactoryChapterLevelPanelEntry(
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("levelId")] string LevelId,
    [property: JsonPropertyName("sceneId")] int SceneId,
    [property: JsonPropertyName("regionId")] string? RegionId,
    [property: JsonPropertyName("mines")] List<FactoryMinePointEntry>? Mines);

public sealed record FactoryChapterPanelsWithMinesEntry(
    [property: JsonPropertyName("chapterId")] string ChapterId,
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("levels")] List<FactoryChapterLevelPanelEntry>? Levels);

public sealed record FactoryMinerMineableEntry(
    [property: JsonPropertyName("miningItemId")] string MiningItemId,
    [property: JsonPropertyName("produceRate")] int ProduceRate = 1,
    [property: JsonPropertyName("consumeItem")] ItemCountEntry? ConsumeItem = null);

public sealed record FactoryMinerTableEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("hasDroneMode")] bool HasDroneMode = false,
    [property: JsonPropertyName("msPerRound")] int MsPerRound = 3000,
    [property: JsonPropertyName("msTransferCD")] int MsTransferCd = 0,
    [property: JsonPropertyName("mineable")] List<FactoryMinerMineableEntry>? Mineable = null);

// GachaConfig.json
public sealed class GachaRatesConfig
{
    [JsonPropertyName("rate_denominator")] public uint RateDenominator { get; set; } = 10000;
    [JsonPropertyName("star6_base_rate")] public uint Star6BaseRate { get; set; } = 80;
    [JsonPropertyName("star5_base_rate")] public uint Star5BaseRate { get; set; } = 800;
    [JsonPropertyName("featured_star6_win_numerator")] public uint FeaturedStar6WinNumerator { get; set; } = 1;
    [JsonPropertyName("featured_star6_win_denominator")] public uint FeaturedStar6WinDenominator { get; set; } = 2;
    [JsonPropertyName("featured_star5_win_numerator")] public uint FeaturedStar5WinNumerator { get; set; } = 1;
    [JsonPropertyName("featured_star5_win_denominator")] public uint FeaturedStar5WinDenominator { get; set; } = 2;
    [JsonPropertyName("star6_hard_pity")] public int Star6HardPity { get; set; } = 80;
    [JsonPropertyName("star6_soft_pity_start")] public int Star6SoftPityStart { get; set; } = 65;
    [JsonPropertyName("star6_soft_pity_step")] public uint Star6SoftPityStep { get; set; } = 500;
    [JsonPropertyName("star5_hard_pity")] public int Star5HardPity { get; set; } = 10;
    [JsonPropertyName("featured_hard_guarantee")] public int FeaturedHardGuarantee { get; set; } = 120;

    public static GachaRatesConfig DefaultWeaponRates() => new()
    {
        RateDenominator = 10000,
        Star6BaseRate = 400,
        Star5BaseRate = 1500,
        FeaturedStar6WinNumerator = 1,
        FeaturedStar6WinDenominator = 4,
        FeaturedStar5WinNumerator = 1,
        FeaturedStar5WinDenominator = 2,
        Star6HardPity = 40,
        Star6SoftPityStart = 40,
        Star6SoftPityStep = 0,
        Star5HardPity = 10,
        FeaturedHardGuarantee = 80
    };
}

public sealed class GachaPoolConfig
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("gacha_type")] public int GachaType { get; set; }
    [JsonPropertyName("pool_type")] public int PoolType { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("sort_id")] public int SortId { get; set; }
    [JsonPropertyName("cost_item_id")] public string CostItemId { get; set; } = "";
    [JsonPropertyName("single_cost")] public int SingleCost { get; set; } = 1;
    [JsonPropertyName("ten_cost")] public int TenCost { get; set; } = 10;
    [JsonPropertyName("featured_ids")] public List<string> FeaturedIds { get; set; } = [];
    [JsonPropertyName("rate_up_5star_ids")] public List<string> RateUp5StarIds { get; set; } = [];
    [JsonPropertyName("star6_candidates")] public List<string> Star6Candidates { get; set; } = [];
    [JsonPropertyName("star5_candidates")] public List<string> Star5Candidates { get; set; } = [];
    [JsonPropertyName("star4_candidates")] public List<string> Star4Candidates { get; set; } = [];
    [JsonPropertyName("star3_candidates")] public List<string> Star3Candidates { get; set; } = [];
}

public sealed class GachaConfigData
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("unlock_all_chars")] public bool UnlockAllChars { get; set; } = true;
    [JsonPropertyName("starter_char_ids")] public List<string> StarterCharIds { get; set; } = [];
    [JsonPropertyName("char_rates")] public GachaRatesConfig CharRates { get; set; } = new();
    [JsonPropertyName("weapon_rates")] public GachaRatesConfig WeaponRates { get; set; } = GachaRatesConfig.DefaultWeaponRates();
    [JsonPropertyName("pools")] public List<GachaPoolConfig> Pools { get; set; } = [];

    public GachaRatesConfig RatesFor(int gachaType) => gachaType == 0 ? CharRates : WeaponRates;
    public GachaPoolConfig? FindPool(string poolId) => Pools.FirstOrDefault(p => p.Id == poolId);
}

// ActivityConfig.json
public sealed class ActivityConfigData
{
    public const string ModeOfficial = "official";
    public const string ModeVersion17 = "version_1_7";
    public const string ModeCustom = "custom";

    public static readonly IReadOnlyList<string> DefaultBlockedBrokenPrefabIds =
    [
        "activity_pristine_access_v1d2"
    ];

    [JsonPropertyName("mode")] public string Mode { get; set; } = ModeOfficial;
    [JsonPropertyName("disable_checkin_popups")] public bool DisableCheckinPopups { get; set; }
    [JsonPropertyName("mock_duration_days")] public int MockDurationDays { get; set; } = 30;
    [JsonPropertyName("force_enabled_ids")] public List<string> ForceEnabledIds { get; set; } = [];
    [JsonPropertyName("force_disabled_ids")] public List<string> ForceDisabledIds { get; set; } = [];
    [JsonPropertyName("blocked_broken_prefab_ids")] public List<string> BlockedBrokenPrefabIds { get; set; } = [.. DefaultBlockedBrokenPrefabIds];

    public static bool IsValidMode(string? mode) =>
        (mode ?? "").Trim().ToLowerInvariant() is ModeOfficial or ModeVersion17 or ModeCustom;

    public static string NormalizeMode(string? mode) =>
        (mode ?? "").Trim().ToLowerInvariant() switch
        {
            ModeOfficial => ModeOfficial,
            ModeVersion17 => ModeVersion17,
            ModeCustom => ModeCustom,
            _ => ModeOfficial
        };

    public ActivityConfigData NormalizeInPlace()
    {
        Mode = NormalizeMode(Mode);
        MockDurationDays = Math.Clamp(MockDurationDays <= 0 ? 30 : MockDurationDays, 1, 3650);
        ForceEnabledIds = NormalizeIdList(ForceEnabledIds);
        ForceDisabledIds = NormalizeIdList(ForceDisabledIds);

        var blocked = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in DefaultBlockedBrokenPrefabIds)
        {
            if (seen.Add(id))
                blocked.Add(id);
        }
        if (BlockedBrokenPrefabIds is not null)
        {
            foreach (var raw in BlockedBrokenPrefabIds)
            {
                var id = (raw ?? "").Trim();
                if (!string.IsNullOrEmpty(id) && seen.Add(id))
                    blocked.Add(id);
            }
        }
        BlockedBrokenPrefabIds = blocked;
        return this;
    }

    public static List<string> NormalizeIdList(IEnumerable<string>? ids)
    {
        var result = new List<string>();
        if (ids is null)
            return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in ids)
        {
            var id = (raw ?? "").Trim();
            if (!string.IsNullOrEmpty(id) && seen.Add(id))
                result.Add(id);
        }
        return result;
    }
}

// ClientVersion.json
public sealed record ResourceKeyEntry(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value")] string Value);

public sealed class ClientVersionConfig
{
    [JsonPropertyName("clientVersion")] public string ClientVersion { get; set; } = "1.7.2";
    [JsonPropertyName("gameVersion")] public string GameVersion { get; set; } = "1.7";
    [JsonPropertyName("region")] public string Region { get; set; } = "CN";
    [JsonPropertyName("appId")] public string AppId { get; set; } = "3";
    [JsonPropertyName("resVersion")] public string ResVersion { get; set; } = "initial_12641590-7_main_12641590-7";
    [JsonPropertyName("mainResVersion")] public string MainResVersion { get; set; } = "12641590-7";
    [JsonPropertyName("initialResVersion")] public string InitialResVersion { get; set; } = "12641590-7";
    [JsonPropertyName("domain")] public string Domain { get; set; } = "https://beyond.hg-cdn.com";
    [JsonPropertyName("updateFilePath")] public string UpdateFilePath { get; set; } = "https://beyond.hg-cdn.com/YDUTE5gscDZ229CW/1.7/update/6/6/Windows/1.7.2_0JZrgEJ21r1lBwTl/files";
    [JsonPropertyName("mainResPath")] public string MainResPath { get; set; } = "https://beyond.hg-cdn.com/YDUTE5gscDZ229CW/1.7/resource/Windows/main/12641590-7_SMWgruhF0pO8icdh/files";
    [JsonPropertyName("initialResPath")] public string InitialResPath { get; set; } = "https://beyond.hg-cdn.com/YDUTE5gscDZ229CW/1.7/resource/Windows/initial/12641590-7_CcKRBZdQqk4r23Qy/files";
    [JsonPropertyName("subChannel")] public string SubChannel { get; set; } = "6";
    [JsonPropertyName("gameFilesMd5")] public string GameFilesMd5 { get; set; } = "f610574a6888953d6995ccfa790a47e7";
    [JsonPropertyName("configs")] public string Configs { get; set; } = "{\"kick_flag\":true}";
    [JsonPropertyName("patchIndexPath")] public string PatchIndexPath { get; set; } = "";
    [JsonPropertyName("launcherUrl")] public string LauncherUrl { get; set; } = "https://launcher.gryphline.com";
    [JsonPropertyName("resourceKeys")] public List<ResourceKeyEntry> ResourceKeys { get; set; } =
    [
        new("1d7d4", "QSLKaO4JKybtTLYr95d1Qj6K/Tp0Dcue666TF9lUSmd8lEWFZIj/EK3ZTS3Ex0l3PwG5Sr83gf+nHCKmAf1ENw==")
    ];
    [JsonPropertyName("canaryKeys")] public Dictionary<string, string> CanaryKeys { get; set; } = new(StringComparer.Ordinal)
    {
        ["3"] = "5A0C6E825E6A562AF1EEBDE49BA9D7B4",
        ["1003"] = "7199BCE947C3A7F9202776A02B1F8764"
    };

    public string EffectiveResVersion =>
        !string.IsNullOrWhiteSpace(ResVersion)
            ? ResVersion
            : $"initial_{InitialResVersion}_main_{MainResVersion}";
}

public sealed record CharacterSkills(
    IReadOnlyList<string> AllSkills,
    string ComboSkill,
    string NormalSkill,
    string AttackSkill,
    string UltimateSkill);

public static class EndfieldConstants
{
    public const int AttrMaxHp = 1;
    public const int AttrAtk = 2;
    public const int AttrDef = 3;
    public const int AttrCriticalRate = 9;
    public const int AttrMaxUltimateSp = 22;
    public const int AttrStr = 39;
    public const int AttrAgi = 40;
    public const int AttrWisd = 41;
    public const int AttrWill = 42;
    public const int AttrUltimateSpGainScalar = 44;

    public const uint SkillGroupNormalAttack = 0;
    public const uint SkillGroupNormalSkill = 1;
    public const uint SkillGroupUltimateSkill = 2;
    public const uint SkillGroupComboSkill = 3;

    public const uint TalentNodeCharBreak = 1;
    public const uint TalentNodeAttr = 3;
    public const uint TalentNodePassiveSkill = 4;
    public const uint TalentNodeFactorySkill = 5;

    public const uint WorldEntityEnemy = 16;
    public const int MissionStateCompleted = 3;
}
