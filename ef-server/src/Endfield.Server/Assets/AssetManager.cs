using System.Collections.Frozen;
using System.Text.Json;
using Endfield.Proto;
using Endfield.Server.Options;

namespace Endfield.Server.Assets;

public sealed class AssetManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly ILogger<AssetManager> _logger;
    private readonly ServerOptions _options;
    private readonly string _assetsDir;
    private FileSystemWatcher? _configWatcher;
    private CancellationTokenSource? _reloadDebounceCts;
    private CancellationTokenSource? _activityReloadDebounceCts;
    private volatile GachaConfigData _gachaConfig = new();
    private volatile ActivityConfigData _activityConfig = new ActivityConfigData().NormalizeInPlace();
    private readonly object _reloadLock = new();

    public IReadOnlyDictionary<string, CharacterData> Characters { get; private set; } = FrozenDictionary<string, CharacterData>.Empty;
    public IReadOnlyDictionary<string, WeaponBasicData> Weapons { get; private set; } = FrozenDictionary<string, WeaponBasicData>.Empty;
    public IReadOnlyDictionary<string, CharWpnRecommendData> CharWpnRecommends { get; private set; } = FrozenDictionary<string, CharWpnRecommendData>.Empty;
    public IReadOnlyDictionary<string, DomainData> Domains { get; private set; } = FrozenDictionary<string, DomainData>.Empty;
    public IReadOnlyDictionary<string, EnemyAttributeTemplateData> EnemyAttributeTemplates { get; private set; } = FrozenDictionary<string, EnemyAttributeTemplateData>.Empty;
    public IReadOnlyDictionary<string, CharGrowthData> CharGrowths { get; private set; } = FrozenDictionary<string, CharGrowthData>.Empty;
    public IReadOnlyDictionary<uint, CharBreakStageData> CharBreakStages { get; private set; } = FrozenDictionary<uint, CharBreakStageData>.Empty;
    public IReadOnlyDictionary<string, GachaCharPoolData> GachaCharPools { get; private set; } = FrozenDictionary<string, GachaCharPoolData>.Empty;
    public IReadOnlyDictionary<string, GachaCharPoolContentData> GachaCharPoolContents { get; private set; } = FrozenDictionary<string, GachaCharPoolContentData>.Empty;
    public IReadOnlyDictionary<string, GachaWeaponPoolData> GachaWeaponPools { get; private set; } = FrozenDictionary<string, GachaWeaponPoolData>.Empty;
    public IReadOnlyDictionary<string, GachaWeaponPoolContentData> GachaWeaponPoolContents { get; private set; } = FrozenDictionary<string, GachaWeaponPoolContentData>.Empty;

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> StrIdNumCategories { get; private set; } =
        FrozenDictionary<string, IReadOnlyDictionary<string, int>>.Empty;
    public IReadOnlyDictionary<string, int> CharStrToNum { get; private set; } = FrozenDictionary<string, int>.Empty;
    public IReadOnlyDictionary<int, string> CharNumToStr { get; private set; } = FrozenDictionary<int, string>.Empty;
    public IReadOnlyDictionary<string, int> ItemStrToNum { get; private set; } = FrozenDictionary<string, int>.Empty;
    public IReadOnlyDictionary<int, string> ItemNumToStr { get; private set; } = FrozenDictionary<int, string>.Empty;

    public IReadOnlyDictionary<string, CharacterSkills> CharSkillMap { get; private set; } = FrozenDictionary<string, CharacterSkills>.Empty;
    public IReadOnlyList<CommonSkillEntry> CommonCharacterSkills { get; private set; } = [];
    public IReadOnlyDictionary<string, LevelConfigData> LevelsByStrId { get; private set; } = FrozenDictionary<string, LevelConfigData>.Empty;
    public IReadOnlyDictionary<int, LevelConfigData> LevelsByNumId { get; private set; } = FrozenDictionary<int, LevelConfigData>.Empty;
    public IReadOnlyList<ClientSingleMapMarkData> AllMapMarks { get; private set; } = [];
    public IReadOnlyDictionary<int, IReadOnlyList<ClientSingleMapMarkData>> MapMarksBySceneNumId { get; private set; } =
        FrozenDictionary<int, IReadOnlyList<ClientSingleMapMarkData>>.Empty;
    public IReadOnlyDictionary<string, TeleportValidationEntry> TeleportValidations { get; private set; } = FrozenDictionary<string, TeleportValidationEntry>.Empty;
    public IReadOnlyDictionary<ulong, WorldEntityBriefInfo> WorldEntities { get; private set; } = FrozenDictionary<ulong, WorldEntityBriefInfo>.Empty;
    public IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> EnemiesByLevelId { get; private set; } =
        FrozenDictionary<int, IReadOnlyList<(ulong, WorldEntityBriefInfo)>>.Empty;
    public IReadOnlyDictionary<int, IReadOnlyList<ScriptEnemySpawnInfo>> ScriptEnemiesByLevelId { get; private set; } =
        FrozenDictionary<int, IReadOnlyList<ScriptEnemySpawnInfo>>.Empty;
    public IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> InteractivesByLevelId { get; private set; } =
        FrozenDictionary<int, IReadOnlyList<(ulong, WorldEntityBriefInfo)>>.Empty;
    public IReadOnlyDictionary<string, ShortEntityIdEntry> ShortEntityIds { get; private set; } = FrozenDictionary<string, ShortEntityIdEntry>.Empty;
    public IReadOnlyDictionary<string, IReadOnlyList<int>> SpaceshipNpcProxiesByMap { get; private set; } =
        FrozenDictionary<string, IReadOnlyList<int>>.Empty;
    public IReadOnlyDictionary<string, IReadOnlyList<NpcProxyActiveEntry>> WorldDefaultNpcProxiesByMap { get; private set; } =
        FrozenDictionary<string, IReadOnlyList<NpcProxyActiveEntry>>.Empty;
    public SC_SYNC_ALL_MISSION SyncAllMissionMessage { get; private set; } = new();

    public GachaConfigData GachaConfig => _gachaConfig;
    public ActivityConfigData ActivityConfig => _activityConfig;
    public ClientVersionConfig ClientVersion { get; private set; } = new();
    public ExtractedAssets Extracted { get; } = new();
    public string AssetsDir => _assetsDir;
    public IReadOnlyList<string> SpecialTicketItemIds { get; private set; } = [];
    public IReadOnlyList<string> WalletTicketItemIds { get; private set; } = [];
    public IReadOnlyDictionary<string, FactoryBuildingRangeData> FactoryBuildingRanges { get; private set; } =
        FrozenDictionary<string, FactoryBuildingRangeData>.Empty;
    public IReadOnlyDictionary<string, FactoryMinerTableEntry> FactoryMiners { get; private set; } =
        FrozenDictionary<string, FactoryMinerTableEntry>.Empty;
    public IReadOnlyDictionary<string, FactoryChapterPanelsWithMinesEntry> FactoryChapterPanelsWithMines { get; private set; } =
        FrozenDictionary<string, FactoryChapterPanelsWithMinesEntry>.Empty;
    public IReadOnlyDictionary<string, IReadOnlyList<FactoryMinePointEntry>> FactoryMinesByChapter { get; private set; } =
        FrozenDictionary<string, IReadOnlyList<FactoryMinePointEntry>>.Empty;
    public IReadOnlyDictionary<int, IReadOnlyList<FactoryMinePointEntry>> FactoryMinesByMapId { get; private set; } =
        FrozenDictionary<int, IReadOnlyList<FactoryMinePointEntry>>.Empty;
    public IReadOnlyDictionary<(int MapId, int VoxelX, int VoxelZ), FactoryMinePointEntry> FactoryMinesByMapVoxel { get; private set; } =
        FrozenDictionary<(int, int, int), FactoryMinePointEntry>.Empty;
    public IReadOnlyDictionary<(string ChapterId, int MapId), IReadOnlyList<FactoryMinePointEntry>> FactoryMinesByChapterAndMap { get; private set; } =
        FrozenDictionary<(string, int), IReadOnlyList<FactoryMinePointEntry>>.Empty;
    public IReadOnlyDictionary<string, IReadOnlySet<int>> FactoryMapIdsByChapter { get; private set; } =
        FrozenDictionary<string, IReadOnlySet<int>>.Empty;
    public IReadOnlyDictionary<int, string> FactoryMapIdToChapter { get; private set; } =
        FrozenDictionary<int, string>.Empty;
    public IReadOnlyDictionary<(string ChapterId, int SceneId), (int MinX, int MaxX, int MinZ, int MaxZ)> FactorySceneSpatialBounds { get; private set; } =
        FrozenDictionary<(string, int), (int, int, int, int)>.Empty;
    public IReadOnlyDictionary<string, FactoryPanelStoreConditionEntry> FactoryPanelStoreConditions { get; private set; } =
        FrozenDictionary<string, FactoryPanelStoreConditionEntry>.Empty;
    public IReadOnlyList<FactoryMinePointEntry> AllFactoryMines { get; private set; } = [];

    public AssetManager(ServerOptions options, ILogger<AssetManager> logger)
    {
        _options = options;
        _logger = logger;
        _assetsDir = options.ResolveAssetsDir();
    }

    public async Task LoadAllAsync(bool enableHotReload = true, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tablesDir = Path.Combine(_assetsDir, "tables");
        var configsDir = Path.Combine(_assetsDir, "configs");

        if (!Directory.Exists(tablesDir) || !Directory.Exists(configsDir))
        {
            throw new DirectoryNotFoundException(
                $"Assets directory not found at '{_assetsDir}'. Run 'python ef-server/scripts/sync-assets.py' first.");
        }

        // Load all tables & configs concurrently
        var tChar = LoadKeyValueTableAsync<string, CharacterData>(Path.Combine(tablesDir, "CharacterTable.json"), ct);
        var tWpn = LoadKeyValueTableAsync<string, WeaponBasicData>(Path.Combine(tablesDir, "WeaponBasicTable.json"), ct);
        var tRec = LoadKeyValueTableAsync<string, CharWpnRecommendData>(Path.Combine(tablesDir, "CharWpnRecommendTable.json"), ct);
        var tDom = LoadKeyValueTableAsync<string, DomainData>(Path.Combine(tablesDir, "DomainDataTable.json"), ct);
        var tEnemy = LoadKeyValueTableAsync<string, EnemyAttributeTemplateData>(Path.Combine(tablesDir, "EnemyAttributeTemplateTable.json"), ct);
        var tGrowth = LoadKeyValueTableAsync<string, CharGrowthData>(Path.Combine(tablesDir, "CharGrowthTable.json"), ct);
        var tBreak = LoadKeyValueTableAsync<uint, CharBreakStageData>(Path.Combine(tablesDir, "CharBreakStageTable.json"), ct);
        var tStrToNum = LoadKeyValueTableAsync<string, StrToNumContainer>(Path.Combine(tablesDir, "StrIdNumTable.json"), ct);
        var tNumToStr = LoadKeyValueTableAsync<string, NumToStrContainer>(Path.Combine(tablesDir, "NumIdStrTable.json"), ct);
        var tGachaChar = LoadKeyValueTableAsync<string, GachaCharPoolData>(Path.Combine(tablesDir, "GachaCharPoolTable.json"), ct);
        var tGachaCharContent = LoadKeyValueTableAsync<string, GachaCharPoolContentData>(Path.Combine(tablesDir, "GachaCharPoolContentTable.json"), ct);
        var tGachaWpn = LoadKeyValueTableAsync<string, GachaWeaponPoolData>(Path.Combine(tablesDir, "GachaWeaponPoolTable.json"), ct);
        var tGachaWpnContent = LoadKeyValueTableAsync<string, GachaWeaponPoolContentData>(Path.Combine(tablesDir, "GachaWeaponPoolContentTable.json"), ct);

        var tCommonSkill = LoadJsonAsync<CommonSkillConfigRoot>(Path.Combine(configsDir, "CommonSkillConfig.json"), ct);
        var tLevels = LoadJsonAsync<Dictionary<string, LevelConfigData>>(Path.Combine(configsDir, "LevelConfigTable.json"), ct);
        var tMapMarks = LoadJsonAsync<Dictionary<string, List<ClientSingleMapMarkData>>>(Path.Combine(configsDir, "MapMarkDataTable.json"), ct);
        var tTeleport = LoadJsonAsync<TeleportValidationRoot>(Path.Combine(configsDir, "TeleportValidationDataTable.json"), ct);
        var tWorldEntities = LoadJsonAsync<WorldEntityRegistryRoot>(Path.Combine(configsDir, "WorldEntityRegistry.json"), ct);
        var tActivity = LoadJsonAsync<ActivityConstRoot>(Path.Combine(configsDir, "ActivityConst.json"), ct);
        var tShortIds = LoadJsonAsync<Dictionary<string, ShortEntityIdEntry>>(Path.Combine(configsDir, "ShortEntityIdTable.json"), ct);
        var tNpcProxyEx = LoadOptionalJsonAsync<NpcProxyExDataRoot>(Path.Combine(configsDir, "NpcProxyExDataTable.json"), ct);

        await Task.WhenAll(
            tChar, tWpn, tRec, tDom, tEnemy, tGrowth, tBreak, tStrToNum, tNumToStr,
            tGachaChar, tGachaCharContent, tGachaWpn, tGachaWpnContent,
            tCommonSkill, tLevels, tMapMarks, tTeleport, tWorldEntities, tActivity, tShortIds, tNpcProxyEx);

        Characters = tChar.Result;
        Weapons = tWpn.Result;
        CharWpnRecommends = tRec.Result;
        Domains = tDom.Result;
        EnemyAttributeTemplates = tEnemy.Result;
        CharGrowths = tGrowth.Result;
        CharBreakStages = tBreak.Result;
        GachaCharPools = tGachaChar.Result;
        GachaCharPoolContents = tGachaCharContent.Result;
        GachaWeaponPools = tGachaWpn.Result;
        GachaWeaponPoolContents = tGachaWpnContent.Result;

        StrIdNumCategories = tStrToNum.Result.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyDictionary<string, int>)ToFrozenDict(kv.Value.Dic),
            StringComparer.Ordinal);
        CharStrToNum = StrIdNumCategories.TryGetValue("char_id", out var charStrToNum)
            ? charStrToNum
            : FrozenDictionary<string, int>.Empty;
        CharNumToStr = ToFrozenDict(tNumToStr.Result["char_id"].Dic);
        ItemStrToNum = StrIdNumCategories.TryGetValue("item_id", out var itemStrToNum)
            ? itemStrToNum
            : FrozenDictionary<string, int>.Empty;
        ItemNumToStr = ToFrozenDict(tNumToStr.Result["item_id"].Dic);

        CharSkillMap = BuildCharSkillMap(Characters, CharGrowths);
        CommonCharacterSkills = tCommonSkill.Result.Config.Character.SkillConfigs;
        LevelsByStrId = tLevels.Result.ToFrozenDictionary();
        LevelsByNumId = tLevels.Result.Values.ToFrozenDictionary(v => v.IdNum);
        AllMapMarks = tMapMarks.Result.Values.SelectMany(v => v).ToList();
        MapMarksBySceneNumId = BuildMapMarksBySceneIndex(tMapMarks.Result);
        TeleportValidations = tTeleport.Result.TeleportValidationDatas.ToFrozenDictionary();
        WorldEntities = tWorldEntities.Result.WorldEntityBriefInfos;
        EnemiesByLevelId = BuildEnemiesByLevelIndex(WorldEntities);
        ScriptEnemiesByLevelId = BuildScriptEnemiesByLevelIndex(tWorldEntities.Result);
        InteractivesByLevelId = BuildInteractivesByLevelIndex(WorldEntities);
        ShortEntityIds = tShortIds.Result.ToFrozenDictionary();
        SpaceshipNpcProxiesByMap = BuildSpaceshipNpcProxiesByMap(tNpcProxyEx.Result);
        WorldDefaultNpcProxiesByMap = BuildWorldDefaultNpcProxiesByMap(tNpcProxyEx.Result);
        SyncAllMissionMessage = BuildSyncAllMission(tActivity.Result);

        var extractedDir = Path.Combine(_assetsDir, "extracted");
        await Extracted.LoadIfPresentAsync(extractedDir, _logger, ct);
        await LoadFactoryRangesAndMinesAsync(extractedDir, ct);

        SpecialTicketItemIds = ItemStrToNum.Keys
            .Where(id => id.Contains("ticketgacha", StringComparison.Ordinal) ||
                         id.Contains("ticketweaponbox", StringComparison.Ordinal) ||
                         id.Contains("gachabyproducts", StringComparison.Ordinal))
            .ToList();

        WalletTicketItemIds = SpecialTicketItemIds
            .Where(id => ResolveCanonicalItemDepot(id) == 0)
            .ToList();

        ReloadGachaConfig();
        ReloadActivityConfig();

        var clientVersionPath = Path.Combine(configsDir, "ClientVersion.json");
        if (File.Exists(clientVersionPath))
        {
            try
            {
                ClientVersion = await LoadJsonAsync<ClientVersionConfig>(clientVersionPath, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Failed to load ClientVersion.json from '{Path}'; using built-in defaults.", clientVersionPath);
                ClientVersion = new ClientVersionConfig();
            }
        }
        else
        {
            ClientVersion = new ClientVersionConfig();
        }

        if (enableHotReload)
            StartConfigWatcher(configsDir);

        sw.Stop();
        var effectiveClientVersion = _options.ResolveClientVersion(ClientVersion);
        _logger.LogInformation(
            "Loaded assets from {AssetsDir} in {ElapsedMs}ms (clientVersion={ClientVersion}, resVersion={ResVersion}, region={Region}): {Chars} playable chars, {Weapons} weapons, {Levels} levels, {Pools} gacha pools (char={CharPools}, weapon={WpnPools}).",
            _assetsDir,
            sw.ElapsedMilliseconds,
            effectiveClientVersion,
            ClientVersion.EffectiveResVersion,
            ClientVersion.Region,
            CharSkillMap.Count,
            Weapons.Count,
            LevelsByNumId.Count,
            _gachaConfig.Pools.Count,
            _gachaConfig.Pools.Count(p => p.GachaType == 0),
            _gachaConfig.Pools.Count(p => p.GachaType == 1));
    }

    public int ResolveCanonicalItemDepot(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return 4;

        // Keep explicit wallet currencies (including gachabyproducts used by existing wallet flows) in Wallet (0).
        if (Endfield.Server.Game.Systems.InventoryService.WalletItemIds.Contains(itemId))
            return 0;

        if (Extracted.Items.TryGetValue(itemId, out var info))
        {
            if (info.Type == 1)
                return 0;
            if (Extracted.ItemTypes.TryGetValue(info.Type, out var typeInfo))
            {
                if (typeInfo.StorageSpace == 1)
                    return 0;
                if (typeInfo.StorageSpace == 2 &&
                    Extracted.ItemTypeToDepot.TryGetValue(info.Type, out var mappedDepot) &&
                    mappedDepot is > 3)
                {
                    return mappedDepot;
                }
            }
        }

        if (itemId.Contains("ticketgacha", StringComparison.Ordinal) ||
            itemId.Contains("ticketweaponbox", StringComparison.Ordinal))
        {
            return itemId.StartsWith("item_", StringComparison.Ordinal) ? 10 : 0;
        }

        return 4;
    }

    public bool ReloadGachaConfig()
    {
        lock (_reloadLock)
        {
            var gachaPath = Path.Combine(_assetsDir, "configs", "GachaConfig.json");
            var rawJson = ReadAllTextShared(gachaPath);
            var cfg = JsonSerializer.Deserialize<GachaConfigData>(rawJson, JsonOpts) ?? new GachaConfigData();
            PopulateGachaPools(cfg);
            _gachaConfig = cfg;
            return true;
        }
    }

    public bool ReloadActivityConfig()
    {
        lock (_reloadLock)
        {
            var activityPath = Path.Combine(_assetsDir, "configs", "ActivityConfig.json");
            ActivityConfigData cfg;
            if (File.Exists(activityPath))
            {
                var rawJson = ReadAllTextShared(activityPath);
                cfg = JsonSerializer.Deserialize<ActivityConfigData>(rawJson, JsonOpts) ?? new ActivityConfigData();
            }
            else
            {
                cfg = new ActivityConfigData();
            }

            cfg.NormalizeInPlace();
            _activityConfig = cfg;
            return true;
        }
    }

    private static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    public uint BreakStageForLevel(uint level)
    {
        uint? best = null;
        uint highest = 0;
        foreach (var stage in CharBreakStages.Values)
        {
            if (stage.BreakStage > highest)
                highest = stage.BreakStage;
            if (stage.MaxCharLevel >= level && (best is null || stage.BreakStage < best.Value))
                best = stage.BreakStage;
        }
        return Math.Min(best ?? highest, 15u);
    }

    public (string Name, string EngName) ResolveCharacterNames(string charId)
    {
        if (string.IsNullOrWhiteSpace(charId))
            return ("", "");

        var engName = "";
        if (Characters.TryGetValue(charId, out var c))
            engName = !string.IsNullOrWhiteSpace(c.EngName) ? c.EngName.Trim() : (c.Name?.Trim() ?? "");

        var cnName = "";
        if (Extracted.Items.TryGetValue(charId, out var it))
            cnName = it.Name?.Text?.Trim() ?? "";

        if (string.Equals(charId, "chr_0002_endminm", StringComparison.OrdinalIgnoreCase))
        {
            cnName = string.IsNullOrEmpty(cnName) ? "管理员 (男)" : $"{cnName} (男)";
            engName = string.IsNullOrEmpty(engName) ? "Endministrator (M)" : $"{engName} (M)";
        }
        else if (string.Equals(charId, "chr_0003_endminf", StringComparison.OrdinalIgnoreCase))
        {
            cnName = string.IsNullOrEmpty(cnName) ? "管理员 (女)" : $"{cnName} (女)";
            engName = string.IsNullOrEmpty(engName) ? "Endministrator (F)" : $"{engName} (F)";
        }
        else if (string.Equals(charId, "chr_9000_endmin", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(cnName))
                cnName = "管理员";
            if (string.IsNullOrEmpty(engName))
                engName = "Endministrator";
        }

        if (string.IsNullOrEmpty(cnName))
            cnName = engName;
        if (string.IsNullOrEmpty(engName))
            engName = cnName;

        return (cnName, engName);
    }

    public (string Name, string EngName) ResolveWeaponNames(string weaponId)
    {
        if (string.IsNullOrWhiteSpace(weaponId))
            return ("", "");

        var engName = "";
        if (Weapons.TryGetValue(weaponId, out var w))
            engName = w.EngName?.Trim() ?? "";

        var cnName = "";
        if (Extracted.Items.TryGetValue(weaponId, out var it))
            cnName = it.Name?.Text?.Trim() ?? "";

        if (string.IsNullOrEmpty(cnName))
            cnName = engName;
        if (string.IsNullOrEmpty(engName))
            engName = cnName;

        return (cnName, engName);
    }

    public int ResolveDefaultWeaponTemplateId(string charTemplateId)
    {
        if (CharWpnRecommends.TryGetValue(charTemplateId, out var rec) &&
            rec.WeaponIds1.Count > 0 &&
            ItemStrToNum.TryGetValue(rec.WeaponIds1[0], out var recNum))
        {
            return recNum;
        }

        if (Characters.TryGetValue(charTemplateId, out var charData))
        {
            foreach (var weapon in Weapons.Values)
            {
                if (weapon.WeaponType == charData.WeaponType &&
                    ItemStrToNum.TryGetValue(weapon.WeaponId, out var num))
                {
                    return num;
                }
            }
        }

        return 0;
    }

    public string ResolveDomainForLevel(int sceneNumId)
    {
        if (LevelsByNumId.TryGetValue(sceneNumId, out var level))
            return ResolveDomainForLevel(level.Id);

        foreach (var info in Extracted.LevelBasicInfos.Values)
        {
            if (info.IdNum == sceneNumId)
                return ResolveDomainForLevel(info.Id);
        }

        return "domain_1";
    }

    public string ResolveDomainForLevel(string levelId)
    {
        if (string.IsNullOrEmpty(levelId))
            return "domain_1";

        foreach (var (domainId, domain) in Domains)
        {
            if (domain.LevelGroup.Contains(levelId))
                return string.IsNullOrEmpty(domain.DomainId) ? domainId : domain.DomainId;
        }

        if (Extracted.LevelBasicInfos.TryGetValue(levelId, out var info) &&
            !string.IsNullOrEmpty(info.DomainName))
        {
            return info.DomainName;
        }

        if (levelId.StartsWith("map02_", StringComparison.OrdinalIgnoreCase))
            return "domain_2";

        return "domain_1";
    }

    public int ResolveMapIdForChapter(string chapterId)
    {
        if (!string.IsNullOrEmpty(chapterId) &&
            Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var cp) &&
            cp.MapId > 0)
        {
            return cp.MapId;
        }

        return string.Equals(chapterId, "domain_2", StringComparison.Ordinal) ? 85 : 2;
    }

    public int ResolveMapIdForLevel(int sceneNumId)
    {
        if (LevelsByNumId.TryGetValue(sceneNumId, out var level) &&
            !string.IsNullOrEmpty(level.MapIdStr) &&
            Extracted.MapIds.MapIdStrToNum.TryGetValue(level.MapIdStr, out var mapId) &&
            mapId > 0)
        {
            return mapId;
        }

        return ResolveMapIdForChapter(ResolveDomainForLevel(sceneNumId));
    }

    public static bool IsStandardProducerMachineTemplate(string? templateId) =>
        templateId is
            "component_mc_1" or
            "dismantler_1" or
            "filling_powder_mc_1" or
            "furnance_1" or
            "furnance_nop_1" or
            "gas_reactor_1" or
            "grinder_1" or
            "liquid_purifier_1" or
            "planter_1" or
            "seedcollector_1" or
            "shaper_1" or
            "thickener_1" or
            "tools_assebling_mc_1" or
            "winder_1" or
            "xiranite_oven_1";

    public static bool IsPresetBusTemplate(string? templateId) =>
        templateId is
            "region_102_bus_1_1" or
            "region_102_bus_1_2" or
            "region_102_bus_1_3" or
            "region_102_bus_1_4";

    public static bool TryResolvePresetBusTemplateDimensions(
        string? templateId,
        out (int Width, int Height, int Depth) dimensions)
    {
        switch (templateId)
        {
            case "region_102_bus_1_1":
                dimensions = (4, 3, 28);
                return true;
            case "region_102_bus_1_2":
            case "region_102_bus_1_3":
                dimensions = (4, 3, 24);
                return true;
            case "region_102_bus_1_4":
                dimensions = (4, 3, 8);
                return true;
            default:
                dimensions = default;
                return false;
        }
    }

    public static bool TryResolveKnownLogisticsFcNodeType(string? templateId, out int fcNodeType)
    {
        switch (templateId)
        {
            case "region_102_bus_1_1":
            case "region_102_bus_1_2":
            case "region_102_bus_1_3":
            case "region_102_bus_1_4":
                fcNodeType = 2; // FCNodeType.Bus
                return true;
            case "grid_belt_01":
            case "log_belt_01":
            case "log_belt_1":
                fcNodeType = 6; // FCNodeType.BoxConveyor
                return true;
            case "log_splitter":
            case "log_converger":
                fcNodeType = 7; // FCNodeType.BoxRouterM1
                return true;
            case "log_connector":
                fcNodeType = 16; // FCNodeType.BoxBridge
                return true;
            case "log_pipe_01":
            case "log_pipe_1":
                fcNodeType = 24; // FCNodeType.FluidConveyor
                return true;
            case "log_pipe_splitter":
            case "log_pipe_converger":
                fcNodeType = 26; // FCNodeType.FluidRouterM1
                return true;
            case "log_pipe_connector":
                fcNodeType = 27; // FCNodeType.FluidBridge
                return true;
            case "log_conditioner":
                fcNodeType = 37; // FCNodeType.BoxValve
                return true;
            case "log_pipe_conditioner":
                fcNodeType = 38; // FCNodeType.FluidValve
                return true;
            default:
                fcNodeType = 0;
                return false;
        }
    }

    public bool TryResolveKnownFcNodeType(string? templateId, out int fcNodeType)
    {
        fcNodeType = 0;
        if (string.IsNullOrWhiteSpace(templateId))
            return false;

        if (TryResolveKnownLogisticsFcNodeType(templateId, out fcNodeType))
            return true;

        if (string.Equals(templateId, "miner_4", StringComparison.Ordinal))
        {
            fcNodeType = 36; // FCNodeType.WaterCollector
            return true;
        }

        if (templateId is "miner_1" or "miner_2" or "miner_3")
        {
            fcNodeType = 4; // FCNodeType.Collector
            return true;
        }

        if (FactoryMiners.ContainsKey(templateId))
        {
            fcNodeType = Extracted.FactoryBuildings.TryGetValue(templateId, out var mb) && mb.LiquidEnabled
                ? 36
                : 4;
            return true;
        }

        if (string.Equals(templateId, "magic_balancer_1", StringComparison.Ordinal))
        {
            fcNodeType = 47; // FCNodeType.ProducerWithEnv (EnvReceiver)
            return true;
        }

        if (string.Equals(templateId, "v_fluid_container_1", StringComparison.Ordinal))
        {
            fcNodeType = 28; // FCNodeType.FluidContainer
            return true;
        }

        if (Extracted.FactoryBuildings.TryGetValue(templateId, out var bld))
        {
            if (bld.Type == 8)
            {
                fcNodeType = bld.LiquidEnabled ? 36 : 4;
                return true;
            }

            if (bld.Type == 6)
            {
                // FactoryBuildingTypeToNodeType.json maps FacBuildingType 6 -> 47 because magic_balancer_1 is ProducerWithEnv (47).
                fcNodeType = string.Equals(templateId, "magic_balancer_1", StringComparison.Ordinal) ? 47 : 5;
                return true;
            }

            if (bld.Type == 30)
            {
                fcNodeType = 28; // FCNodeType.FluidContainer (v_fluid_container_1)
                return true;
            }

            if (Extracted.FactoryBuildingTypeToNodeType.TryGetValue(bld.Type, out var fcType) && fcType > 0)
            {
                fcNodeType = fcType;
                return true;
            }

            if (bld.Type > 0)
            {
                fcNodeType = bld.Type;
                return true;
            }
        }

        if (IsStandardProducerMachineTemplate(templateId))
        {
            fcNodeType = 5; // FCNodeType.Producer
            return true;
        }

        switch (templateId)
        {
            case "sp_hub_1":
                fcNodeType = 3;
                return true;
            case "sp_sub_hub_1":
                fcNodeType = 22;
                return true;
            case "sp_hub_2":
                fcNodeType = 55;
                return true;
            default:
                return false;
        }
    }

    public int ResolveFcNodeType(string templateId, int fallbackBuildingType = 0)
    {
        if (TryResolveKnownFcNodeType(templateId, out var knownType))
            return knownType;

        var bldType = fallbackBuildingType;
        if (bldType == 8)
        {
            return !string.IsNullOrWhiteSpace(templateId) &&
                   Extracted.FactoryBuildings.TryGetValue(templateId, out var mb) &&
                   mb.LiquidEnabled
                ? 36
                : 4;
        }

        if (bldType == 6)
            return string.Equals(templateId, "magic_balancer_1", StringComparison.Ordinal) ? 47 : 5;

        if (bldType == 30)
            return 28;

        if (Extracted.FactoryBuildingTypeToNodeType.TryGetValue(bldType, out var fcType))
            return fcType;

        return bldType;
    }

    public bool IsMapInChapter(string chapterId, int mapId)
    {
        if (string.IsNullOrWhiteSpace(chapterId) || mapId <= 0)
            return false;

        if (FactoryMapIdsByChapter.TryGetValue(chapterId, out var mapIds) && mapIds.Contains(mapId))
            return true;

        if (Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var cp))
        {
            if (cp.MapId == mapId)
                return true;
            if (cp.Levels is { Count: > 0 } && cp.Levels.Any(l => l.MapId == mapId))
                return true;
        }

        return false;
    }

    public bool TryResolveChapterForMapId(int mapId, out string chapterId)
    {
        if (mapId > 0 && FactoryMapIdToChapter.TryGetValue(mapId, out var found) && !string.IsNullOrWhiteSpace(found))
        {
            chapterId = found;
            return true;
        }

        chapterId = "";
        return false;
    }

    public bool TryGetBusStructure(string? busLineId, out FactoryBusStructureEntry? busStructure)
    {
        if (!string.IsNullOrWhiteSpace(busLineId) &&
            Extracted.FactoryBusStructures.TryGetValue(busLineId, out var found) &&
            found is not null)
        {
            busStructure = found;
            return true;
        }

        busStructure = null;
        return false;
    }

    public string ResolveChapterForBusStructure(FactoryBusStructureEntry bus, string? fallbackLevelId = null)
    {
        if (!string.IsNullOrWhiteSpace(bus.ChapterId))
            return bus.ChapterId;

        var levelId = !string.IsNullOrWhiteSpace(bus.LevelId) ? bus.LevelId : (fallbackLevelId ?? "");
        return ResolveDomainForLevel(levelId);
    }

    public int ResolveChapterMapIdForBusStructure(FactoryBusStructureEntry bus, string? fallbackLevelId = null) =>
        ResolveMapIdForChapter(ResolveChapterForBusStructure(bus, fallbackLevelId));

    // Bit-62 server-spawned factory interactive entity ID contract (1.7.2 GameUtil.IsServerSpawned):
    //   IsServerSpawned:  (id & 0xC000_0000_0000_0000UL) != 0
    //   IsClientSpawned:  (id & 0x2000_0000_0000_0000UL) != 0 (MUST be 0)
    //   IsValidLogicId:   id <= 10_000_000_000_000UL          (MUST be false)
    //   0x4100_0000_0000_0000UL sets bit 62 + bit 56 so factory wrapper interactives stay disjoint from
    //   ActiveDungeonRegistry.DungeonEnemyEntityIdBase (0x4000_0000_0000_0000UL).
    public const ulong DynamicServerEntityBitMask = 0xC000_0000_0000_0000UL;
    public const ulong Bit62EntityMask = 0x4000_0000_0000_0000UL;
    public const ulong ClientSpawnedEntityBitMask = 0x2000_0000_0000_0000UL;
    public const ulong FactoryInteractiveEntityIdBase = 0x4100_0000_0000_0000UL;
    public const ulong FactoryInteractiveEntitySubspaceMask = 0xFF00_0000_0000_0000UL;
    public const ulong MaxStaticLevelLogicId = 10_000_000_000_000UL;

    public static bool IsValidBit62InteractiveObjectId(ulong objectId) =>
        (objectId & Bit62EntityMask) != 0 &&
        (objectId & ClientSpawnedEntityBitMask) == 0 &&
        objectId > Bit62EntityMask;

    private static readonly FrozenDictionary<string, InteractiveFacWrapperEntry> FallbackInteractiveFacWrappers =
        new Dictionary<string, InteractiveFacWrapperEntry>(StringComparer.Ordinal)
        {
            ["battle_cannon_1"] = new("int_fac_battle_cannon_1", 4),
            ["battle_cannon_2"] = new("int_fac_battle_cannon_2", 4),
            ["battle_debuff_1"] = new("int_fac_battle_debuff_1", 1),
            ["battle_fog_1"] = new("int_fac_battle_fog_1", 1),
            ["battle_frost_1"] = new("int_fac_battle_frost_1", 1),
            ["battle_jet_1"] = new("int_fac_battle_jet_1", 1),
            ["battle_laser_1"] = new("int_fac_battle_laser_1", 1),
            ["battle_laser_2"] = new("int_fac_battle_laser_2", 1),
            ["battle_lightning_1"] = new("int_fac_battle_lightning_1", 4),
            ["battle_lightning_2"] = new("int_fac_battle_lightning_2", 4),
            ["battle_medic_1"] = new("int_fac_battle_medic_1", 4),
            ["battle_rocket_1"] = new("int_fac_battle_rocket_1", 1),
            ["battle_shockwave_1"] = new("int_fac_battle_shockwave_1", 1),
            ["battle_sniper_1"] = new("int_fac_battle_sniper_1", 1),
            ["battle_trap_1"] = new("int_fac_battle_trap_1", 1),
            ["battle_turret_1"] = new("int_fac_battle_turret_1", 5),
            ["battle_turret_2"] = new("int_fac_battle_turret_2", 4),
            ["battle_turret_3"] = new("int_fac_battle_turret_3", 1),
            ["power_diffuser_1"] = new("int_fac_power_diffuser_1", 1),
            ["power_pole_2"] = new("int_fac_power_pole_large", 1),
            ["power_port_1"] = new("int_fac_power_port_1", 9),
            ["power_station_1"] = new("int_fac_power_station_1", 1),
            ["power_terminal_1"] = new("int_fac_power_terminal_1", 10),
            ["soil_1"] = new("int_fac_soil_1", 1),
            ["soil_2"] = new("int_fac_soil_1", 1),
            ["soil_bbflower_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_bean_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_cabbage_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_cabbage_2"] = new("int_fac_soil_1", 1),
            ["soil_corp_canolaflower_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_mushroom_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_mushroom_2"] = new("int_fac_soil_1", 1),
            ["soil_corp_potato_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_strawberry_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_strawberry_2"] = new("int_fac_soil_1", 1),
            ["soil_corp_sugarcane_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_tomato_1"] = new("int_fac_soil_1", 1),
            ["soil_corp_whitegourd_1"] = new("int_fac_soil_1", 1),
            ["soil_grass_1"] = new("int_fac_soil_1", 1),
            ["soil_grass_2"] = new("int_fac_soil_1", 1),
            ["soil_grass_fast_1"] = new("int_fac_soil_1", 1),
            ["soil_grass_fast_2"] = new("int_fac_soil_1", 1),
            ["soil_moss_1"] = new("int_fac_soil_1", 1),
            ["soil_moss_2"] = new("int_fac_soil_1", 1),
            ["soil_moss_3"] = new("int_fac_soil_1", 1),
            ["soil_sp_1"] = new("int_fac_soil_1", 1),
            ["soil_sp_2"] = new("int_fac_soil_1", 1),
            ["soil_sp_3"] = new("int_fac_soil_1", 1),
            ["soil_sp_4"] = new("int_fac_soil_1", 1),
            ["soil_sp_fast_3"] = new("int_fac_soil_1", 1),
            ["soil_sp_fast_4"] = new("int_fac_soil_1", 1),
            ["sp_hub_1"] = new("int_fac_sp_hub_1", 10),
            ["sp_hub_2"] = new("int_fac_sp_sub_hub_1", 10),
            ["sp_sub_hub_1"] = new("int_fac_sp_sub_hub_1", 10),
            ["travel_pole_1"] = new("int_fac_travel_pole_1", 5),
            ["travel_pole_2"] = new("int_fac_travel_pole_2", 5),
            ["travel_pole_nop_1"] = new("int_fac_travel_pole_nop_1", 1),
            ["udpipe_loader_1"] = new("int_fac_udpipe_1", 1),
            ["udpipe_loader_2"] = new("int_fac_udpipe_2", 1),
            ["udpipe_unloader_1"] = new("int_fac_udpipe_1", 1),
            ["udpipe_unloader_2"] = new("int_fac_udpipe_2", 1),
            ["vaporizer_1"] = new("int_fac_miasma_safe_zone", 6)
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool TryResolveKnownFactoryInteractiveWrapper(
        string? buildingTemplateId,
        out InteractiveFacWrapperEntry wrapper)
    {
        if (!string.IsNullOrWhiteSpace(buildingTemplateId) &&
            FallbackInteractiveFacWrappers.TryGetValue(buildingTemplateId, out var found))
        {
            wrapper = found;
            return true;
        }

        wrapper = new InteractiveFacWrapperEntry("", 0);
        return false;
    }

    public bool TryResolveFactoryInteractiveTemplate(
        string? buildingTemplateId,
        out InteractiveFacWrapperEntry wrapper)
    {
        if (!string.IsNullOrWhiteSpace(buildingTemplateId))
        {
            if (Extracted.InteractiveFacWrappers.TryGetValue(buildingTemplateId, out var extracted) &&
                extracted is not null &&
                !string.IsNullOrWhiteSpace(extracted.InteractiveTemplateId))
            {
                wrapper = extracted;
                return true;
            }

            if (Extracted.InteractiveFacWrappers.Count == 0 &&
                FallbackInteractiveFacWrappers.TryGetValue(buildingTemplateId, out var fallback))
            {
                wrapper = fallback;
                return true;
            }
        }

        wrapper = new InteractiveFacWrapperEntry("", 0);
        return false;
    }

    public bool TryResolveFactoryInteractiveTemplate(
        string? buildingTemplateId,
        out string interactiveTemplateId,
        out int factoryInstIdPropertyKey)
    {
        if (TryResolveFactoryInteractiveTemplate(buildingTemplateId, out var wrapper))
        {
            interactiveTemplateId = wrapper.InteractiveTemplateId;
            factoryInstIdPropertyKey = wrapper.FactoryInstIdPropertyKey;
            return true;
        }

        interactiveTemplateId = "";
        factoryInstIdPropertyKey = 0;
        return false;
    }

    public int ResolveSceneNumIdForFactoryNode(
        string? chapterId,
        int mapId,
        int posX,
        int posY,
        int posZ,
        string? instKey = null,
        int activeSceneNumId = 0)
    {
        var resolvedChapter = chapterId;
        if (string.IsNullOrWhiteSpace(resolvedChapter) &&
            mapId > 0 &&
            TryResolveChapterForMapId(mapId, out var mappedCh))
        {
            resolvedChapter = mappedCh;
        }
        if (string.IsNullOrWhiteSpace(resolvedChapter))
            resolvedChapter = mapId == 85 ? "domain_2" : "domain_1";

        if (Extracted.FactoryChapterPanels.TryGetValue(resolvedChapter, out var cp) &&
            cp.Levels is { Count: > 0 })
        {
            if (!string.IsNullOrWhiteSpace(instKey))
            {
                var hubLevel = cp.Levels.FirstOrDefault(l =>
                    l.DefaultHub is not null &&
                    string.Equals(l.DefaultHub.InstKey, instKey, StringComparison.Ordinal));
                if (hubLevel is { SceneId: > 0 })
                    return hubLevel.SceneId;
            }

            if (mapId > 0)
            {
                var directScene = cp.Levels.FirstOrDefault(l => l.SceneId == mapId && l.SceneId != cp.MapId);
                if (directScene is { SceneId: > 0 })
                    return directScene.SceneId;
            }

            var bestSceneId = 0;
            long bestDistSq = long.MaxValue;
            long bestCenterDistSq = long.MaxValue;
            foreach (var lvl in cp.Levels)
            {
                if (lvl.SceneId <= 0 ||
                    !FactorySceneSpatialBounds.TryGetValue((resolvedChapter, lvl.SceneId), out var b))
                {
                    continue;
                }

                long dx = posX < b.MinX ? (long)b.MinX - posX : (posX > b.MaxX ? (long)posX - b.MaxX : 0);
                long dz = posZ < b.MinZ ? (long)b.MinZ - posZ : (posZ > b.MaxZ ? (long)posZ - b.MaxZ : 0);
                var distSq = dx * dx + dz * dz;
                var dcx2 = 2L * posX - ((long)b.MinX + b.MaxX);
                var dcz2 = 2L * posZ - ((long)b.MinZ + b.MaxZ);
                var centerDistSq = dcx2 * dcx2 + dcz2 * dcz2;

                if (distSq < bestDistSq ||
                    (distSq == bestDistSq && centerDistSq < bestCenterDistSq) ||
                    (distSq == bestDistSq && centerDistSq == bestCenterDistSq && lvl.SceneId < bestSceneId))
                {
                    bestDistSq = distSq;
                    bestCenterDistSq = centerDistSq;
                    bestSceneId = lvl.SceneId;
                }
            }

            const long nearRegionPadSq = 64L * 64L;
            if (bestSceneId > 0 && bestDistSq <= nearRegionPadSq)
                return bestSceneId;

            if (activeSceneNumId > 0 &&
                (cp.Levels.Any(l => l.SceneId == activeSceneNumId) ||
                 string.Equals(ResolveDomainForLevel(activeSceneNumId), resolvedChapter, StringComparison.Ordinal)))
            {
                return activeSceneNumId;
            }

            if (bestSceneId > 0)
                return bestSceneId;

            var mainHubLevel = cp.Levels.FirstOrDefault(l =>
                l.DefaultHub is not null &&
                string.Equals(l.DefaultHub.TemplateId, "sp_hub_1", StringComparison.Ordinal));
            if (mainHubLevel is { SceneId: > 0 })
                return mainHubLevel.SceneId;

            var firstScene = cp.Levels.FirstOrDefault(l => l.SceneId > 0);
            if (firstScene is not null)
                return firstScene.SceneId;
        }

        if (activeSceneNumId > 0 &&
            string.Equals(ResolveDomainForLevel(activeSceneNumId), resolvedChapter, StringComparison.Ordinal))
        {
            return activeSceneNumId;
        }

        return string.Equals(resolvedChapter, "domain_2", StringComparison.Ordinal) ? 228 : 21;
    }

    public (float X, float Y, float Z, float RotX, float RotY, float RotZ) ComputeFallbackWorldTransformForFactoryNode(
        string? templateId,
        int nodeType,
        int posX,
        int posY,
        int posZ,
        int dirX,
        int dirY,
        int dirZ)
    {
        int yawDeg;
        int face;
        if (dirX == 0 && dirZ == 0)
        {
            yawDeg = ((dirY % 360) + 360) % 360;
            face = (yawDeg / 90) & 3;
        }
        else if (dirX > 0 && dirZ == 0)
        {
            face = 1;
            yawDeg = 90;
        }
        else if (dirX == 0 && dirZ < 0)
        {
            face = 2;
            yawDeg = 180;
        }
        else if (dirX < 0 && dirZ == 0)
        {
            face = 3;
            yawDeg = 270;
        }
        else
        {
            face = 0;
            yawDeg = 0;
        }

        var (width, _, depth) = ResolveFactoryBuildingDimensions(templateId, nodeType);
        var spanX = (face & 1) != 0 ? depth : width;
        var spanZ = (face & 1) != 0 ? width : depth;
        return (posX + spanX * 0.5f, posY, posZ + spanZ * 0.5f, 0f, yawDeg, 0f);
    }

    public (int Width, int Height, int Depth) ResolveFactoryBuildingDimensions(string? templateId, int nodeType = 0)
    {
        if (TryResolvePresetBusTemplateDimensions(templateId, out var busDims))
            return busDims;

        if (!string.IsNullOrWhiteSpace(templateId) &&
            FactoryBuildingRanges.TryGetValue(templateId, out var rng))
        {
            return (Math.Max(1, rng.Width), Math.Max(1, rng.Height), Math.Max(1, rng.Depth));
        }

        if (nodeType == 2)
            return (4, 3, 24);

        if (nodeType is 3 or 22 or 55 ||
            templateId is "sp_hub_1" or "sp_sub_hub_1" or "sp_hub_2")
        {
            return (9, 9, 9);
        }

        if (nodeType is 4 or 36 or 50 ||
            templateId is "miner_1" or "miner_2" or "miner_3" or "miner_4" or "gas_pump_1")
        {
            return (3, 3, 3);
        }

        return (1, 1, 1);
    }

    public const int MaxMineElevationTolerance = 12;

    public bool TryResolveMineForPlacement(
        string? chapterId,
        int mapId,
        int posX,
        int posY,
        int posZ,
        int dirX,
        int dirZ,
        string? templateId,
        int nodeType,
        out FactoryMinePointEntry? matchedMine)
    {
        matchedMine = null;
        IReadOnlyList<FactoryMinePointEntry>? candidates = null;

        if (!string.IsNullOrWhiteSpace(chapterId))
        {
            if (mapId > 0)
            {
                if (!IsMapInChapter(chapterId, mapId))
                    return false;

                if (FactoryMinesByChapterAndMap.TryGetValue((chapterId, mapId), out var byChapterMap) &&
                    byChapterMap.Count > 0)
                {
                    candidates = byChapterMap;
                }
            }
            else if (FactoryMinesByChapter.TryGetValue(chapterId, out var byCh) && byCh.Count > 0)
            {
                candidates = byCh;
            }
        }
        else if (mapId > 0 && FactoryMinesByMapId.TryGetValue(mapId, out var byMap) && byMap.Count > 0)
        {
            candidates = byMap;
        }

        if (candidates is not { Count: > 0 })
            return false;

        var isGasCollector = nodeType == 50 || string.Equals(templateId, "gas_pump_1", StringComparison.Ordinal);
        FactoryMinerTableEntry? minerCfg = null;
        if (!isGasCollector && !string.IsNullOrWhiteSpace(templateId))
            FactoryMiners.TryGetValue(templateId, out minerCfg);

        var (width, _, depth) = ResolveFactoryBuildingDimensions(templateId, nodeType);
        var rotated90 = Math.Abs(dirX) == 1 && dirZ == 0;
        var spanX = rotated90 ? depth : width;
        var spanZ = rotated90 ? width : depth;
        var minX = posX;
        var maxX = posX + spanX - 1;
        var minZ = posZ;
        var maxZ = posZ + spanZ - 1;
        var centerX2 = minX + maxX; // 2 * centerX
        var centerZ2 = minZ + maxZ; // 2 * centerZ

        var hasDroneMode = isGasCollector || (minerCfg?.HasDroneMode ?? false);
        var maxChebyshevTolerance = hasDroneMode ? 16 : 1;

        long bestAabbDistSq = long.MaxValue;
        long bestCenterDistSq = long.MaxValue;
        long bestElevDiff = long.MaxValue;
        long bestLogicId = long.MaxValue;

        foreach (var mine in candidates)
        {
            if (string.IsNullOrWhiteSpace(mine.ItemId) || mine.Trans is null)
                continue;

            var isGasMine = mine.ItemId.StartsWith("item_gas_", StringComparison.Ordinal);
            if (isGasCollector != isGasMine)
                continue;

            if (!isGasCollector &&
                minerCfg?.Mineable is { Count: > 0 } mineables &&
                !mineables.Any(m => string.Equals(m.MiningItemId, mine.ItemId, StringComparison.Ordinal)))
            {
                continue;
            }

            var elevDiff = Math.Abs((long)posY - mine.Trans.VoxelY);
            if (elevDiff > MaxMineElevationTolerance)
                continue;

            var vx = mine.Trans.VoxelX;
            var vz = mine.Trans.VoxelZ;
            long dxOut = vx < minX ? minX - vx : (vx > maxX ? vx - maxX : 0);
            long dzOut = vz < minZ ? minZ - vz : (vz > maxZ ? vz - maxZ : 0);
            if (Math.Max(dxOut, dzOut) > maxChebyshevTolerance)
                continue;

            var aabbDistSq = dxOut * dxOut + dzOut * dzOut;
            var dcx2 = 2L * vx - centerX2;
            var dcz2 = 2L * vz - centerZ2;
            var centerDistSq = dcx2 * dcx2 + dcz2 * dcz2;

            if (aabbDistSq < bestAabbDistSq ||
                (aabbDistSq == bestAabbDistSq && centerDistSq < bestCenterDistSq) ||
                (aabbDistSq == bestAabbDistSq && centerDistSq == bestCenterDistSq && elevDiff < bestElevDiff) ||
                (aabbDistSq == bestAabbDistSq && centerDistSq == bestCenterDistSq && elevDiff == bestElevDiff && mine.LogicId < bestLogicId))
            {
                bestAabbDistSq = aabbDistSq;
                bestCenterDistSq = centerDistSq;
                bestElevDiff = elevDiff;
                bestLogicId = mine.LogicId;
                matchedMine = mine;
            }
        }

        return matchedMine is not null;
    }

    private async Task LoadFactoryRangesAndMinesAsync(string extractedDir, CancellationToken ct)
    {
        if (!Directory.Exists(extractedDir))
            return;

        var tBldDims = LoadOptionalJsonAsync<Dictionary<string, FactoryBuildingDimensionEntry>>(
            Path.Combine(extractedDir, "FactoryBuildingTable.json"), ct);
        var tMiners = LoadOptionalJsonAsync<Dictionary<string, FactoryMinerTableEntry>>(
            Path.Combine(extractedDir, "FactoryMinerTable.json"), ct);
        var tPanels = LoadOptionalJsonAsync<Dictionary<string, FactoryChapterPanelsWithMinesEntry>>(
            Path.Combine(extractedDir, "FactoryChapterPanels.json"), ct);
        var tPanelStoreConds = LoadOptionalJsonAsync<Dictionary<string, FactoryPanelStoreConditionEntry>>(
            Path.Combine(extractedDir, "FactoryPanelStoreTable.json"), ct);

        await Task.WhenAll(tBldDims, tMiners, tPanels, tPanelStoreConds);

        if (tBldDims.Result is { Count: > 0 } bldDims)
        {
            var ranges = new Dictionary<string, FactoryBuildingRangeData>(bldDims.Count, StringComparer.Ordinal);
            foreach (var (id, entry) in bldDims)
            {
                if (!string.IsNullOrWhiteSpace(id) && entry?.Range is not null)
                    ranges[id] = entry.Range;
            }
            FactoryBuildingRanges = ranges.ToFrozenDictionary(StringComparer.Ordinal);
        }

        if (tMiners.Result is { Count: > 0 } miners)
        {
            FactoryMiners = miners
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                .ToFrozenDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        }

        if (tPanelStoreConds.Result is { Count: > 0 } panelStoreConds)
        {
            FactoryPanelStoreConditions = panelStoreConds
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                .ToFrozenDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        }

        if (tPanels.Result is { Count: > 0 } panels)
        {
            FactoryChapterPanelsWithMines = panels.ToFrozenDictionary(StringComparer.Ordinal);

            var byChapter = new Dictionary<string, List<FactoryMinePointEntry>>(StringComparer.Ordinal);
            var byMap = new Dictionary<int, List<FactoryMinePointEntry>>();
            var byChapterMap = new Dictionary<(string ChapterId, int MapId), List<FactoryMinePointEntry>>();
            var mapIdsByChapter = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            var mapIdToChapter = new Dictionary<int, string>();
            var byMapVoxel = new Dictionary<(int MapId, int VoxelX, int VoxelZ), FactoryMinePointEntry>();
            var sceneBounds = new Dictionary<(string ChapterId, int SceneId), (int MinX, int MaxX, int MinZ, int MaxZ)>();
            var allMines = new List<FactoryMinePointEntry>(256);

            static void ExpandBounds(
                Dictionary<(string ChapterId, int SceneId), (int MinX, int MaxX, int MinZ, int MaxZ)> boundsMap,
                string chId,
                int scId,
                int minX,
                int maxX,
                int minZ,
                int maxZ)
            {
                if (scId <= 0)
                    return;
                var key = (chId, scId);
                if (boundsMap.TryGetValue(key, out var cur))
                {
                    boundsMap[key] = (
                        Math.Min(cur.MinX, minX),
                        Math.Max(cur.MaxX, maxX),
                        Math.Min(cur.MinZ, minZ),
                        Math.Max(cur.MaxZ, maxZ));
                }
                else
                {
                    boundsMap[key] = (minX, maxX, minZ, maxZ);
                }
            }

            foreach (var (chapterId, cp) in Extracted.FactoryChapterPanels)
            {
                if (!mapIdsByChapter.TryGetValue(chapterId, out var chMaps))
                {
                    chMaps = [];
                    mapIdsByChapter[chapterId] = chMaps;
                }
                if (cp.MapId > 0)
                {
                    chMaps.Add(cp.MapId);
                    mapIdToChapter.TryAdd(cp.MapId, chapterId);
                }
                if (cp.Levels is null)
                    continue;

                foreach (var lvl in cp.Levels)
                {
                    if (lvl.MapId > 0)
                    {
                        chMaps.Add(lvl.MapId);
                        mapIdToChapter.TryAdd(lvl.MapId, chapterId);
                    }
                    if (lvl.Panels is { Count: > 0 })
                    {
                        foreach (var p in lvl.Panels)
                            ExpandBounds(sceneBounds, chapterId, lvl.SceneId, p.X, p.X + Math.Max(0, p.L - 1), p.Z, p.Z + Math.Max(0, p.W - 1));
                    }
                    if (lvl.SoilPanels is { Count: > 0 })
                    {
                        foreach (var sp in lvl.SoilPanels)
                            ExpandBounds(sceneBounds, chapterId, lvl.SceneId, sp.X, sp.X + Math.Max(0, sp.L - 1), sp.Z, sp.Z + Math.Max(0, sp.W - 1));
                    }
                    if (lvl.DefaultHub is { } dh)
                    {
                        ExpandBounds(sceneBounds, chapterId, lvl.SceneId, dh.X, dh.X, dh.Z, dh.Z);
                    }
                }
            }

            foreach (var (chapterId, chapterEntry) in panels)
            {
                if (!mapIdsByChapter.TryGetValue(chapterId, out var chMaps))
                {
                    chMaps = [];
                    mapIdsByChapter[chapterId] = chMaps;
                }
                if (chapterEntry.MapId > 0)
                {
                    chMaps.Add(chapterEntry.MapId);
                    mapIdToChapter.TryAdd(chapterEntry.MapId, chapterId);
                }

                if (chapterEntry?.Levels is null)
                    continue;

                if (!byChapter.TryGetValue(chapterId, out var chList))
                {
                    chList = [];
                    byChapter[chapterId] = chList;
                }

                foreach (var lvl in chapterEntry.Levels)
                {
                    if (lvl is null)
                        continue;

                    var mapId = lvl.MapId > 0 ? lvl.MapId : chapterEntry.MapId;
                    if (mapId > 0)
                    {
                        chMaps.Add(mapId);
                        mapIdToChapter.TryAdd(mapId, chapterId);
                    }

                    if (lvl.Mines is not { Count: > 0 })
                        continue;

                    if (!byMap.TryGetValue(mapId, out var mapList))
                    {
                        mapList = [];
                        byMap[mapId] = mapList;
                    }

                    var cmKey = (chapterId, mapId);
                    if (!byChapterMap.TryGetValue(cmKey, out var cmList))
                    {
                        cmList = [];
                        byChapterMap[cmKey] = cmList;
                    }

                    foreach (var mine in lvl.Mines)
                    {
                        if (mine is null || mine.Trans is null)
                            continue;
                        chList.Add(mine);
                        mapList.Add(mine);
                        cmList.Add(mine);
                        allMines.Add(mine);
                        byMapVoxel.TryAdd((mapId, mine.Trans.VoxelX, mine.Trans.VoxelZ), mine);
                        ExpandBounds(sceneBounds, chapterId, lvl.SceneId, mine.Trans.VoxelX, mine.Trans.VoxelX, mine.Trans.VoxelZ, mine.Trans.VoxelZ);
                    }
                }
            }

            FactoryMinesByChapter = byChapter.ToFrozenDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<FactoryMinePointEntry>)kv.Value,
                StringComparer.Ordinal);
            FactoryMinesByMapId = byMap.ToFrozenDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<FactoryMinePointEntry>)kv.Value);
            FactoryMinesByChapterAndMap = byChapterMap.ToFrozenDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<FactoryMinePointEntry>)kv.Value);
            FactoryMapIdsByChapter = mapIdsByChapter.ToFrozenDictionary(
                kv => kv.Key,
                kv => (IReadOnlySet<int>)kv.Value.ToFrozenSet(),
                StringComparer.Ordinal);
            FactoryMapIdToChapter = mapIdToChapter.ToFrozenDictionary();
            FactorySceneSpatialBounds = sceneBounds.ToFrozenDictionary();
            FactoryMinesByMapVoxel = byMapVoxel.ToFrozenDictionary();
            AllFactoryMines = allMines;
        }
    }

    public (int Bandwidth, int TravelPoleLimit, int BattleLimit) ResolveLevelBandwidth(
        string domainId, string levelId, uint domainDevLevel)
    {
        if (!string.IsNullOrEmpty(domainId) &&
            !string.IsNullOrEmpty(levelId) &&
            Domains.TryGetValue(domainId, out var domain) &&
            domain.DomainDevelopmentLevel is { Count: > 0 } devLevels)
        {
            var targetLevel = Math.Max(1u, domainDevLevel);
            DomainDevelopmentLevelEntry? best = null;
            foreach (var entry in devLevels)
            {
                if (entry.DomainDevelopmentLevel <= targetLevel &&
                    (best is null || entry.DomainDevelopmentLevel > best.DomainDevelopmentLevel))
                {
                    best = entry;
                }
            }

            best ??= devLevels[0];

            if (best.DomainDevelopmentLevelEffect is not null)
            {
                foreach (var effectKv in best.DomainDevelopmentLevelEffect)
                {
                    if (string.Equals(effectKv.Key, levelId, StringComparison.Ordinal) ||
                        string.Equals(effectKv.Value.LevelId, levelId, StringComparison.Ordinal))
                    {
                        return (effectKv.Value.Bandwidth, effectKv.Value.TravelPoleLimit, effectKv.Value.BattleBuildingLimit);
                    }
                }
            }
        }

        return (100, 10, 5);
    }

    public uint GetMaxDomainDevLevel(string domainId)
    {
        if (!string.IsNullOrEmpty(domainId) &&
            Domains.TryGetValue(domainId, out var domain) &&
            domain.DomainDevelopmentLevel is { Count: > 0 } devLevels)
        {
            uint max = 0;
            foreach (var entry in devLevels)
            {
                if (entry.DomainDevelopmentLevel > max)
                    max = entry.DomainDevelopmentLevel;
            }
            if (max > 0)
                return max;
        }

        return string.Equals(domainId, "domain_2", StringComparison.Ordinal) ? 33u : 12u;
    }

    public int GetMaxAdventureLevel() =>
        Extracted.AdventureLevels.Count > 0 ? Extracted.AdventureLevels.Keys.Max() : 60;

    public int GetMaxWorldLevel() =>
        Extracted.AdventureWorldLevels.Count > 0 ? Extracted.AdventureWorldLevels.Keys.Max() : 7;

    public uint ComputeMaxStaminaForLevel(int adventureLevel)
    {
        uint sum = 0;
        foreach (var (lv, entry) in Extracted.AdventureLevels)
        {
            if (lv <= adventureLevel)
                sum += entry.RaiseMaxStamina;
        }

        return Math.Max(200u, 125u + sum);
    }

    public IReadOnlyList<string> GetUnlockAreasForLevel(string levelId)
    {
        if (string.IsNullOrEmpty(levelId))
            return [];

        return Extracted.SceneAreas.Values
            .Where(a => string.Equals(a.SceneId, levelId, StringComparison.Ordinal) &&
                        !string.IsNullOrEmpty(a.AreaId))
            .OrderBy(a => a.AreaIndex)
            .ThenBy(a => a.AreaId, StringComparer.Ordinal)
            .Select(a => a.AreaId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetAllMainWorldSceneAreas()
    {
        return Extracted.SceneAreas.Values
            .Where(a => !string.IsNullOrEmpty(a.SceneId) &&
                        !string.IsNullOrEmpty(a.AreaId) &&
                        !a.SceneId.Contains("blackbox", StringComparison.OrdinalIgnoreCase) &&
                        !a.AreaId.Contains("blackbox", StringComparison.OrdinalIgnoreCase))
            .GroupBy(a => a.SceneId!, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g
                    .OrderBy(a => a.AreaIndex)
                    .ThenBy(a => a.AreaId, StringComparer.Ordinal)
                    .Select(a => a.AreaId)
                    .Distinct(StringComparer.Ordinal)
                    .ToList(),
                StringComparer.Ordinal);
    }

    public IReadOnlySet<string> ComputeEndgameCompletedMissionIds()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (var id in SyncAllMissionMessage.Missions.Keys)
        {
            if (!string.IsNullOrEmpty(id))
                result.Add(id);
        }

        foreach (var mission in Extracted.Missions.Values)
        {
            if (mission.MissionType is 0 or 9 or 2 or 12 && !string.IsNullOrEmpty(mission.MissionId))
                result.Add(mission.MissionId);
        }

        foreach (var id in Extracted.MissionExtraInfos.Keys)
        {
            if (!string.IsNullOrEmpty(id))
                result.Add(id);
        }

        foreach (var group in Extracted.AdventureWorldLevelUnlockTaskGroups.Values)
        {
            if (group.UnlockTaskInfos is null)
                continue;
            foreach (var task in group.UnlockTaskInfos)
            {
                if (!string.IsNullOrEmpty(task.MissionId))
                    result.Add(task.MissionId);
            }
        }

        foreach (var cond in Extracted.GameMechanicConditions.Values)
        {
            if (cond.Parameter is null)
                continue;
            foreach (var param in cond.Parameter)
            {
                if (param.ValueStringList is null)
                    continue;
                foreach (var val in param.ValueStringList)
                {
                    if (!string.IsNullOrEmpty(val) && Extracted.Missions.ContainsKey(val))
                        result.Add(val);
                }
            }
        }

        foreach (var wlv in Extracted.AdventureWorldLevels.Values)
        {
            if (!string.IsNullOrEmpty(wlv.UnlockMissionId) && Extracted.Missions.ContainsKey(wlv.UnlockMissionId))
                result.Add(wlv.UnlockMissionId);
        }

        ReadOnlySpan<string> worldLevelMissions = ["m0m2", "m0m3", "m0m4", "m0m5"];
        foreach (var mid in worldLevelMissions)
        {
            if (Extracted.Missions.ContainsKey(mid))
                result.Add(mid);
        }

        result.Remove("e12m6d7");
        result.Remove("sm2l2m3");
        result.Remove("gm02m11");

        return result;
    }

    private void PopulateGachaPools(GachaConfigData cfg)
    {
        var charStar6 = new List<string>();
        var charStar5 = new List<string>();
        var charStar4 = new List<string>();

        foreach (var (id, charData) in Characters)
        {
            if (!CharStrToNum.ContainsKey(id) || !CharSkillMap.ContainsKey(id))
                continue;
            switch (charData.Rarity)
            {
                case 6: charStar6.Add(id); break;
                case 5: charStar5.Add(id); break;
                default: charStar4.Add(id); break;
            }
        }

        var wpnStar6 = new List<string>();
        var wpnStar5 = new List<string>();
        var wpnStar4 = new List<string>();
        var wpnStar3 = new List<string>();

        foreach (var (id, wpnData) in Weapons)
        {
            if (!ItemStrToNum.ContainsKey(id))
                continue;
            switch (wpnData.Rarity)
            {
                case 6: wpnStar6.Add(id); break;
                case 5: wpnStar5.Add(id); break;
                case 4: wpnStar4.Add(id); break;
                default: wpnStar3.Add(id); break;
            }
        }

        if (cfg.Pools.Count == 0)
        {
            var allPools = new List<GachaPoolConfig>();

            foreach (var pool in GachaCharPools.Values)
            {
                var featured = new List<string>();
                var s6 = new List<string>();
                var s5 = new List<string>();
                var s4 = new List<string>();

                if (pool.UpCharIds is not null)
                {
                    foreach (var cid in pool.UpCharIds)
                    {
                        if (!featured.Contains(cid, StringComparer.Ordinal))
                            featured.Add(cid);
                    }
                }

                if (GachaCharPoolContents.TryGetValue(pool.Id, out var content) && content.List is not null)
                {
                    foreach (var entry in content.List)
                    {
                        if (entry.IsHardGuaranteeItem && !featured.Contains(entry.CharId, StringComparer.Ordinal))
                            featured.Add(entry.CharId);
                        switch (entry.StarLevel)
                        {
                            case 6: s6.Add(entry.CharId); break;
                            case 5: s5.Add(entry.CharId); break;
                            default: s4.Add(entry.CharId); break;
                        }
                    }
                }

                if (s6.Count == 0) s6.AddRange(charStar6);
                if (s5.Count == 0) s5.AddRange(charStar5);
                if (s4.Count == 0) s4.AddRange(charStar4);

                var costId = !string.IsNullOrEmpty(pool.TicketGachaSingleLt)
                    ? pool.TicketGachaSingleLt
                    : pool.Type switch
                    {
                        2 => "item_ticketgacha_standard_single",
                        1 => "item_ticketgacha_beginner_ten",
                        _ => "item_ticketgacha_special_single"
                    };

                allPools.Add(new GachaPoolConfig
                {
                    Id = pool.Id,
                    GachaType = 0,
                    PoolType = pool.Type,
                    Version = pool.GachaPoolVersion,
                    SortId = pool.SortId,
                    CostItemId = costId,
                    SingleCost = 1,
                    TenCost = 10,
                    FeaturedIds = featured,
                    Star6Candidates = s6,
                    Star5Candidates = s5,
                    Star4Candidates = s4
                });
            }

            foreach (var pool in GachaWeaponPools.Values)
            {
                var featured = new List<string>();
                var s6 = new List<string>();
                var s5 = new List<string>();
                var s4 = new List<string>();
                var s3 = new List<string>();

                if (pool.UpWeaponIds is not null)
                {
                    foreach (var wid in pool.UpWeaponIds)
                    {
                        if (!featured.Contains(wid, StringComparer.Ordinal))
                            featured.Add(wid);
                    }
                }

                if (GachaWeaponPoolContents.TryGetValue(pool.Id, out var content) && content.List is not null)
                {
                    foreach (var entry in content.List)
                    {
                        if (entry.IsHardGuaranteeItem && !featured.Contains(entry.ItemId, StringComparer.Ordinal))
                            featured.Add(entry.ItemId);
                        switch (entry.StarLevel)
                        {
                            case 6: s6.Add(entry.ItemId); break;
                            case 5: s5.Add(entry.ItemId); break;
                            case 4: s4.Add(entry.ItemId); break;
                            default: s3.Add(entry.ItemId); break;
                        }
                    }
                }

                if (s6.Count == 0) s6.AddRange(wpnStar6);
                if (s5.Count == 0) s5.AddRange(wpnStar5);
                if (s4.Count == 0) s4.AddRange(wpnStar4);
                if (s3.Count == 0) s3.AddRange(wpnStar3);

                var costId = !string.IsNullOrEmpty(pool.TicketGachaTenLt)
                    ? pool.TicketGachaTenLt
                    : "item_gachabyproducts_weapongold";

                allPools.Add(new GachaPoolConfig
                {
                    Id = pool.Id,
                    GachaType = 1,
                    PoolType = pool.Type,
                    Version = pool.GachaPoolVersion,
                    SortId = pool.SortId,
                    CostItemId = costId,
                    SingleCost = 1,
                    TenCost = 10,
                    FeaturedIds = featured,
                    Star6Candidates = s6,
                    Star5Candidates = s5,
                    Star4Candidates = s4,
                    Star3Candidates = s3
                });
            }

            allPools.Sort((a, b) =>
            {
                if (a.GachaType != b.GachaType)
                    return a.GachaType.CompareTo(b.GachaType);
                return a.GachaType == 0
                    ? a.SortId.CompareTo(b.SortId)
                    : b.SortId.CompareTo(a.SortId);
            });

            cfg.Pools = allPools;
        }
        else
        {
            foreach (var pool in cfg.Pools)
            {
                if (pool.GachaType == 0)
                {
                    if (pool.Star6Candidates.Count == 0) pool.Star6Candidates = [.. charStar6];
                    if (pool.Star5Candidates.Count == 0) pool.Star5Candidates = [.. charStar5];
                    if (pool.Star4Candidates.Count == 0) pool.Star4Candidates = [.. charStar4];
                }
                else
                {
                    if (pool.Star6Candidates.Count == 0) pool.Star6Candidates = [.. wpnStar6];
                    if (pool.Star5Candidates.Count == 0) pool.Star5Candidates = [.. wpnStar5];
                    if (pool.Star4Candidates.Count == 0) pool.Star4Candidates = [.. wpnStar4];
                    if (pool.Star3Candidates.Count == 0) pool.Star3Candidates = [.. wpnStar3];
                }
            }
        }
    }

    private void StartConfigWatcher(string configsDir)
    {
        _configWatcher?.Dispose();
        _configWatcher = new FileSystemWatcher(configsDir, "*.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };

        int[] backoffMs = [100, 150, 250, 400, 600, 900, 1200, 1500];

        void ScheduleGachaReload()
        {
            CancellationToken token;
            lock (_reloadLock)
            {
                _reloadDebounceCts?.Cancel();
                _reloadDebounceCts?.Dispose();
                _reloadDebounceCts = new CancellationTokenSource();
                token = _reloadDebounceCts.Token;
            }

            Task.Run(async () =>
            {
                Exception? lastTransientEx = null;
                for (var attempt = 0; attempt < backoffMs.Length; attempt++)
                {
                    try
                    {
                        await Task.Delay(backoffMs[attempt], token);
                        ReloadGachaConfig();
                        _logger.LogInformation(
                            "Hot-reloaded GachaConfig.json (enabled={Enabled}, unlock_all_chars={UnlockAll}, pools={PoolCount}).",
                            _gachaConfig.Enabled,
                            _gachaConfig.UnlockAllChars,
                            _gachaConfig.Pools.Count);
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                    {
                        // Editor may still be writing/holding lock or JSON may be transiently half-written; retry with backoff.
                        lastTransientEx = ex;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to hot-reload GachaConfig.json; keeping previous config.");
                        return;
                    }
                }

                _logger.LogWarning(
                    lastTransientEx,
                    "Failed to hot-reload GachaConfig.json after {Attempts} attempts; keeping previous config.",
                    backoffMs.Length);
            }, CancellationToken.None);
        }

        void ScheduleActivityReload()
        {
            CancellationToken token;
            lock (_reloadLock)
            {
                _activityReloadDebounceCts?.Cancel();
                _activityReloadDebounceCts?.Dispose();
                _activityReloadDebounceCts = new CancellationTokenSource();
                token = _activityReloadDebounceCts.Token;
            }

            Task.Run(async () =>
            {
                Exception? lastTransientEx = null;
                for (var attempt = 0; attempt < backoffMs.Length; attempt++)
                {
                    try
                    {
                        await Task.Delay(backoffMs[attempt], token);
                        ReloadActivityConfig();
                        _logger.LogInformation(
                            "Hot-reloaded ActivityConfig.json (mode={Mode}, disable_checkin_popups={DisablePopups}, mock_duration_days={MockDays}, force_enabled={ForceEnabled}, force_disabled={ForceDisabled}).",
                            _activityConfig.Mode,
                            _activityConfig.DisableCheckinPopups,
                            _activityConfig.MockDurationDays,
                            _activityConfig.ForceEnabledIds.Count,
                            _activityConfig.ForceDisabledIds.Count);
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                    {
                        // Editor may still be writing/holding lock or JSON may be transiently half-written; retry with backoff.
                        lastTransientEx = ex;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to hot-reload ActivityConfig.json; keeping previous config.");
                        return;
                    }
                }

                _logger.LogWarning(
                    lastTransientEx,
                    "Failed to hot-reload ActivityConfig.json after {Attempts} attempts; keeping previous config.",
                    backoffMs.Length);
            }, CancellationToken.None);
        }

        void OnChanged(object _, FileSystemEventArgs e)
        {
            var fileName = Path.GetFileName(e.FullPath);
            if (string.Equals(fileName, "GachaConfig.json", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleGachaReload();
            }
            else if (string.Equals(fileName, "ActivityConfig.json", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleActivityReload();
            }
        }

        _configWatcher.Changed += OnChanged;
        _configWatcher.Created += OnChanged;
        _configWatcher.Renamed += (_, e) => OnChanged(_, e);
        _configWatcher.Error += (_, e) =>
        {
            _logger.LogWarning(e.GetException(), "Config FileSystemWatcher error; rescheduling GachaConfig.json and ActivityConfig.json reloads.");
            ScheduleGachaReload();
            ScheduleActivityReload();
        };
    }

    private static IReadOnlyDictionary<string, CharacterSkills> BuildCharSkillMap(
        IReadOnlyDictionary<string, CharacterData> characters,
        IReadOnlyDictionary<string, CharGrowthData> charGrowths)
    {
        var map = new Dictionary<string, CharacterSkills>(StringComparer.Ordinal);
        foreach (var charId in characters.Keys)
        {
            if (!charGrowths.TryGetValue(charId, out var growth))
                continue;

            var allSkills = new List<string>();
            string? combo = null, normal = null, attack = null, ultimate = null;

            foreach (var entry in growth.SkillGroupMap)
            {
                if (!entry.Key.StartsWith(charId, StringComparison.Ordinal))
                    continue;
                allSkills.Add(entry.Key);
                switch (entry.Value.SkillGroupType)
                {
                    case EndfieldConstants.SkillGroupNormalAttack: attack = entry.Key; break;
                    case EndfieldConstants.SkillGroupNormalSkill: normal = entry.Key; break;
                    case EndfieldConstants.SkillGroupComboSkill: combo = entry.Key; break;
                    case EndfieldConstants.SkillGroupUltimateSkill: ultimate = entry.Key; break;
                }
            }

            if (allSkills.Count == 0)
                continue;
            if (combo is null || normal is null || attack is null || ultimate is null)
                continue;

            map[charId] = new CharacterSkills(allSkills, combo, normal, attack, ultimate);
        }

        return map.ToFrozenDictionary();
    }

    public bool TryResolveEnemyAttributeTemplate(string? enemyId, out EnemyAttributeTemplateData? template)
    {
        if (string.IsNullOrWhiteSpace(enemyId))
        {
            template = null;
            return false;
        }

        if (EnemyAttributeTemplates.TryGetValue(enemyId, out template))
            return true;

        if (Extracted.Enemies.TryGetValue(enemyId, out var enemyEntry))
        {
            if (!string.IsNullOrWhiteSpace(enemyEntry.AttrTemplateId) &&
                EnemyAttributeTemplates.TryGetValue(enemyEntry.AttrTemplateId, out template))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(enemyEntry.TemplateId) &&
                EnemyAttributeTemplates.TryGetValue(enemyEntry.TemplateId, out template))
            {
                return true;
            }
        }

        // Progressive suffix stripping fallback (e.g. eny_0051_rodin_weekly_dung01 -> eny_0051_rodin)
        var candidate = enemyId;
        while (true)
        {
            var lastUnderscore = candidate.LastIndexOf('_');
            if (lastUnderscore <= 0)
                break;
            candidate = candidate[..lastUnderscore];
            if (EnemyAttributeTemplates.TryGetValue(candidate, out template))
                return true;
        }

        template = null;
        return false;
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> BuildEnemiesByLevelIndex(
        IReadOnlyDictionary<ulong, WorldEntityBriefInfo> entities)
    {
        var grouped = new Dictionary<int, List<(ulong, WorldEntityBriefInfo)>>();
        foreach (var (id, info) in entities)
        {
            if (info.EntityType != EndfieldConstants.WorldEntityEnemy || string.IsNullOrEmpty(info.DetailId))
                continue;

            var levelId = (int)(id / 100_000_000UL);
            if (!grouped.TryGetValue(levelId, out var list))
            {
                list = [];
                grouped[levelId] = list;
            }
            list.Add((id, info));
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<(ulong, WorldEntityBriefInfo)>)kv.Value);
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<ScriptEnemySpawnInfo>> BuildScriptEnemiesByLevelIndex(
        WorldEntityRegistryRoot root)
    {
        var idList = root.ScriptEntityIdList;
        var briefList = root.ScriptEntityBriefInfo;
        if (idList is null || briefList is null || idList.Count == 0 || briefList.Count == 0)
            return FrozenDictionary<int, IReadOnlyList<ScriptEnemySpawnInfo>>.Empty;

        var count = Math.Min(idList.Count, briefList.Count);
        var grouped = new Dictionary<int, List<ScriptEnemySpawnInfo>>();
        for (var i = 0; i < count; i++)
        {
            var idEntry = idList[i];
            var brief = briefList[i];
            if (idEntry is null || brief is null)
                continue;
            if (brief.EntityType != EndfieldConstants.WorldEntityEnemy || string.IsNullOrWhiteSpace(brief.DetailId))
                continue;

            var levelId = (int)(idEntry.ScriptIdGlobal / 100_000_000UL);
            var pos = brief.Position ?? new Vec3(0f, 0f, 0f);
            var rot = brief.Rotation ?? new Vec3(0f, 0f, 0f);
            if (!grouped.TryGetValue(levelId, out var list))
            {
                list = [];
                grouped[levelId] = list;
            }
            list.Add(new ScriptEnemySpawnInfo(
                idEntry.ScriptIdGlobal,
                idEntry.SlotId,
                levelId,
                brief.DetailId,
                pos,
                rot));
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<ScriptEnemySpawnInfo>)kv.Value);
    }

    private static readonly string[] InteractiveDetailPrefixes =
    [
        "int_trchest_",
        "int_doodad_spcstone",
        "int_doodad_core_spcstone",
        "int_doodad_core_plant",
        "int_doodad_crylplant",
        "int_doodad_grass_spc"
    ];

    private static IReadOnlyDictionary<int, IReadOnlyList<ClientSingleMapMarkData>> BuildMapMarksBySceneIndex(
        IReadOnlyDictionary<string, List<ClientSingleMapMarkData>> mapMarks)
    {
        var grouped = new Dictionary<int, List<ClientSingleMapMarkData>>();
        foreach (var (key, list) in mapMarks)
        {
            if (!ulong.TryParse(key, out var subId) || list is null || list.Count == 0)
                continue;

            var sceneNumId = (int)(subId / 100_000_000UL);
            if (!grouped.TryGetValue(sceneNumId, out var target))
            {
                target = [];
                grouped[sceneNumId] = target;
            }
            target.AddRange(list);
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<ClientSingleMapMarkData>)kv.Value);
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<(ulong EntityId, WorldEntityBriefInfo Info)>> BuildInteractivesByLevelIndex(
        IReadOnlyDictionary<ulong, WorldEntityBriefInfo> entities)
    {
        var grouped = new Dictionary<int, List<(ulong, WorldEntityBriefInfo)>>();
        foreach (var (id, info) in entities)
        {
            if (info.EntityType != 32 || string.IsNullOrEmpty(info.DetailId))
                continue;

            var matchesPrefix = false;
            foreach (var prefix in InteractiveDetailPrefixes)
            {
                if (info.DetailId.StartsWith(prefix, StringComparison.Ordinal))
                {
                    matchesPrefix = true;
                    break;
                }
            }
            if (!matchesPrefix)
                continue;

            var levelId = (int)(id / 100_000_000UL);
            if (!grouped.TryGetValue(levelId, out var list))
            {
                list = [];
                grouped[levelId] = list;
            }
            list.Add((id, info));
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<(ulong, WorldEntityBriefInfo)>)kv.Value);
    }

    private static SC_SYNC_ALL_MISSION BuildSyncAllMission(ActivityConstRoot activityConst)
    {
        var msg = new SC_SYNC_ALL_MISSION();
        foreach (var missionId in activityConst.ActivityBenefitsMainlineNormalMissionIds)
        {
            msg.Missions[missionId] = new MISSION
            {
                MissionId = missionId,
                MissionState = EndfieldConstants.MissionStateCompleted
            };
        }
        return msg;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<int>> BuildSpaceshipNpcProxiesByMap(NpcProxyExDataRoot? root)
    {
        if (root?.ProxyInfoData is null || root.ProxyNumId2Str is null ||
            root.ProxyInfoData.Count == 0 || root.ProxyNumId2Str.Count == 0)
        {
            return FrozenDictionary<string, IReadOnlyList<int>>.Empty;
        }

        var strToNum = new Dictionary<string, int>(root.ProxyNumId2Str.Count, StringComparer.Ordinal);
        foreach (var (numStr, proxyId) in root.ProxyNumId2Str)
        {
            if (int.TryParse(numStr, out var numId) && !string.IsNullOrWhiteSpace(proxyId))
                strToNum[proxyId] = numId;
        }

        var grouped = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (var (proxyId, info) in root.ProxyInfoData)
        {
            // npcProxyType == 1 denotes SpaceShipProxy in Beyond.Gameplay.Core.NpcProxyMgr._IsSpaceShipProxy.
            if (info.NpcProxyType != 1 || string.IsNullOrWhiteSpace(info.MapId))
                continue;
            if (!strToNum.TryGetValue(proxyId, out var proxyNumId))
                continue;

            if (!grouped.TryGetValue(info.MapId, out var set))
            {
                set = [];
                grouped[info.MapId] = set;
            }
            set.Add(proxyNumId);
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<int>)kv.Value.OrderBy(id => id).ToArray(),
            StringComparer.Ordinal);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<NpcProxyActiveEntry>> BuildWorldDefaultNpcProxiesByMap(
        NpcProxyExDataRoot? root)
    {
        if (root?.ProxyInfoData is null || root.ProxyNumId2Str is null || root.Data is null ||
            root.ProxyInfoData.Count == 0 || root.ProxyNumId2Str.Count == 0 || root.Data.Count == 0)
        {
            return FrozenDictionary<string, IReadOnlyList<NpcProxyActiveEntry>>.Empty;
        }

        var strToNum = new Dictionary<string, int>(root.ProxyNumId2Str.Count, StringComparer.Ordinal);
        foreach (var (numStr, proxyId) in root.ProxyNumId2Str)
        {
            if (int.TryParse(numStr, out var numId) && !string.IsNullOrWhiteSpace(proxyId))
                strToNum[proxyId] = numId;
        }

        // Never collide with SpaceShipProxy (npcProxyType == 1) npcIds on base01_lv001 / base01_lv003.
        var spaceshipNpcKeys = new HashSet<(string MapId, string NpcId)>();
        foreach (var info in root.ProxyInfoData.Values)
        {
            if (info.NpcProxyType == 1 &&
                !string.IsNullOrWhiteSpace(info.MapId) &&
                !string.IsNullOrWhiteSpace(info.NpcId))
            {
                spaceshipNpcKeys.Add((info.MapId, info.NpcId));
            }
        }

        // Group by (mapId, npcId) and select at most ONE safe non-mission *_default proxy per npcId
        // with an in-bounds condition entry whose missionId is empty (avoids SC_NPC_CONFLICT_NTF and
        // out-of-range activeCondIndex errors in Beyond.Gameplay.Core.NpcProxy).
        var chosenByMapNpc = new Dictionary<(string MapId, string NpcId), NpcProxyActiveEntry>();
        foreach (var (proxyId, info) in root.ProxyInfoData)
        {
            if (info.NpcProxyType != 0 ||
                string.IsNullOrWhiteSpace(info.MapId) ||
                string.IsNullOrWhiteSpace(info.NpcId))
            {
                continue;
            }

            if (spaceshipNpcKeys.Contains((info.MapId, info.NpcId)))
                continue;

            if (!proxyId.EndsWith("_default", StringComparison.Ordinal))
                continue;

            if (!strToNum.TryGetValue(proxyId, out var proxyNumId))
                continue;

            if (!root.Data.TryGetValue(proxyId, out var conds) || conds is not { Count: > 0 })
                continue;

            var activeCondIndex = -1;
            for (var i = 0; i < conds.Count; i++)
            {
                if (conds[i] is not null && string.IsNullOrWhiteSpace(conds[i].MissionId))
                {
                    activeCondIndex = i;
                    break;
                }
            }

            if (activeCondIndex < 0)
                continue;

            var mapNpcKey = (info.MapId, info.NpcId);
            var candidate = new NpcProxyActiveEntry(proxyNumId, activeCondIndex, proxyId, info.NpcId);
            if (!chosenByMapNpc.TryGetValue(mapNpcKey, out var existing) || candidate.ProxyNumId < existing.ProxyNumId)
            {
                chosenByMapNpc[mapNpcKey] = candidate;
            }
        }

        var grouped = new Dictionary<string, List<NpcProxyActiveEntry>>(StringComparer.Ordinal);
        foreach (var ((mapId, _), entry) in chosenByMapNpc)
        {
            if (!grouped.TryGetValue(mapId, out var list))
            {
                list = [];
                grouped[mapId] = list;
            }
            list.Add(entry);
        }

        return grouped.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<NpcProxyActiveEntry>)kv.Value.OrderBy(e => e.ProxyNumId).ToArray(),
            StringComparer.Ordinal);
    }

    private static async Task<T> LoadJsonAsync<T>(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var result = await JsonSerializer.DeserializeAsync<T>(fs, JsonOpts, ct);
        return result ?? throw new InvalidDataException($"Failed to deserialize JSON from {path}");
    }

    private static async Task<T?> LoadOptionalJsonAsync<T>(string path, CancellationToken ct) where T : class
    {
        if (!File.Exists(path))
            return null;

        await using var fs = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(fs, JsonOpts, ct);
    }

    private static async Task<Dictionary<TKey, TValue>> LoadKeyValueTableAsync<TKey, TValue>(
        string path, CancellationToken ct) where TKey : notnull
    {
        var entries = await LoadJsonAsync<List<KeyValueEntry<TKey, TValue>>>(path, ct);
        var dict = new Dictionary<TKey, TValue>(entries.Count);
        foreach (var entry in entries)
        {
            dict[entry.Key] = entry.Value;
        }
        return dict;
    }

    private static FrozenDictionary<TKey, TValue> ToFrozenDict<TKey, TValue>(
        List<KeyValueEntry<TKey, TValue>> entries) where TKey : notnull
    {
        var dict = new Dictionary<TKey, TValue>(entries.Count);
        foreach (var entry in entries)
        {
            dict[entry.Key] = entry.Value;
        }
        return dict.ToFrozenDictionary();
    }

    public void Dispose()
    {
        _configWatcher?.Dispose();
        lock (_reloadLock)
        {
            _reloadDebounceCts?.Cancel();
            _reloadDebounceCts?.Dispose();
            _reloadDebounceCts = null;
            _activityReloadDebounceCts?.Cancel();
            _activityReloadDebounceCts?.Dispose();
            _activityReloadDebounceCts = null;
        }
    }
}

public sealed record ConditionParamsWrapper(
    [property: System.Text.Json.Serialization.JsonPropertyName("conditionParams")] List<string>? ConditionParams);

public sealed record FactoryPanelStoreConditionEntry(
    [property: System.Text.Json.Serialization.JsonPropertyName("id")] string Id,
    [property: System.Text.Json.Serialization.JsonPropertyName("conditions")] List<int>? Conditions = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("conditionParamsList")] List<ConditionParamsWrapper>? ConditionParamsList = null);
