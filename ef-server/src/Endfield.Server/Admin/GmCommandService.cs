using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Admin;

public sealed record GmCommandResult(bool Ok, string Output);

public sealed class GachaConfigPatch
{
    [JsonPropertyName("enabled")] public bool? Enabled { get; set; }
    [JsonPropertyName("unlock_all_chars")] public bool? UnlockAllChars { get; set; }
    [JsonPropertyName("char_rates")] public GachaRatesConfig? CharRates { get; set; }
    [JsonPropertyName("weapon_rates")] public GachaRatesConfig? WeaponRates { get; set; }
}

public sealed class ActivityConfigPatch
{
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("disable_checkin_popups")] public bool? DisableCheckinPopups { get; set; }
    [JsonPropertyName("mock_duration_days")] public int? MockDurationDays { get; set; }
    [JsonPropertyName("force_enabled_ids")] public List<string>? ForceEnabledIds { get; set; }
    [JsonPropertyName("force_disabled_ids")] public List<string>? ForceDisabledIds { get; set; }
    [JsonPropertyName("blocked_broken_prefab_ids")] public List<string>? BlockedBrokenPrefabIds { get; set; }

    public bool HasAnyField =>
        Mode is not null ||
        DisableCheckinPopups.HasValue ||
        MockDurationDays.HasValue ||
        ForceEnabledIds is not null ||
        ForceDisabledIds is not null ||
        BlockedBrokenPrefabIds is not null;
}

/// <summary>
/// Unified GM command engine serving both in-game CS_GM_COMMAND packets and the local Web GM Console.
/// Works seamlessly for both online sessions (pushing live SC_* notifications) and offline saves.
/// </summary>
public sealed class GmCommandService
{
    private const int MaxUidLength = 16;

    private static readonly string[] SupplyCoreCurrencies =
    [
        "item_diamond",
        "item_gold",
        "item_originium_recharge",
        "item_domain_tundra_coupon",
        "item_domain_jinlong_coupon"
    ];

    private static readonly SemaphoreSlim GachaConfigLock = new(1, 1);
    private static readonly SemaphoreSlim ActivityConfigLock = new(1, 1);

    private static readonly JsonSerializerOptions GachaReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions GachaWriteOpts = new()
    {
        WriteIndented = true
    };

    private readonly AssetManager _assets;
    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly InventoryService _inventory;
    private readonly SceneService _sceneService;
    private readonly ILogger<GmCommandService> _logger;
    private readonly UnhandledPacketTracker? _unhandledTracker;

    public GmCommandService(
        AssetManager assets,
        IPlayerStore store,
        SessionRegistry sessions,
        InventoryService inventory,
        SceneService sceneService,
        ILogger<GmCommandService> logger,
        UnhandledPacketTracker? unhandledTracker = null)
    {
        _assets = assets;
        _store = store;
        _sessions = sessions;
        _inventory = inventory;
        _sceneService = sceneService;
        _logger = logger;
        _unhandledTracker = unhandledTracker;
    }

    public static bool IsValidUid(string? uid)
    {
        if (string.IsNullOrEmpty(uid) || uid.Length > MaxUidLength)
            return false;
        foreach (var ch in uid)
        {
            if (!char.IsAsciiLetterOrDigit(ch))
                return false;
        }
        return true;
    }

    public static uint WeaponBreakForLevel(int level) => level switch
    {
        <= 20 => 0u,
        <= 40 => 1u,
        <= 60 => 2u,
        <= 80 => 3u,
        _ => 4u
    };

    public static (double Hp, float Sp) ComputeCharStats(AssetManager assets, string charTemplateId, int level)
    {
        double hp = 100.0;
        float sp = 100.0f;
        if (assets.Characters.TryGetValue(charTemplateId, out var charData) && charData.Attributes.Count > 0)
        {
            var idx = Math.Clamp(level - 1, 0, charData.Attributes.Count - 1);
            foreach (var attr in charData.Attributes[idx].Attribute.Attrs)
            {
                if (attr.AttrType == EndfieldConstants.AttrMaxHp) hp = attr.AttrValue;
                else if (attr.AttrType == EndfieldConstants.AttrMaxUltimateSp) sp = (float)attr.AttrValue;
            }
        }
        return (hp, sp);
    }

    public static async Task<GachaConfigData> UpdateGachaConfigAsync(
        AssetManager assets,
        GachaConfigPatch patch,
        CancellationToken ct = default)
    {
        var gachaPath = Path.Combine(assets.AssetsDir, "configs", "GachaConfig.json");
        await GachaConfigLock.WaitAsync(ct);
        try
        {
            GachaConfigData diskConfig;
            if (File.Exists(gachaPath))
            {
                var raw = await File.ReadAllTextAsync(gachaPath, ct);
                diskConfig = JsonSerializer.Deserialize<GachaConfigData>(raw, GachaReadOpts) ?? new GachaConfigData();
            }
            else
            {
                diskConfig = new GachaConfigData();
            }

            if (patch.Enabled.HasValue)
                diskConfig.Enabled = patch.Enabled.Value;
            if (patch.UnlockAllChars.HasValue)
                diskConfig.UnlockAllChars = patch.UnlockAllChars.Value;
            if (patch.CharRates is not null)
                diskConfig.CharRates = patch.CharRates;
            if (patch.WeaponRates is not null)
                diskConfig.WeaponRates = patch.WeaponRates;

            var dir = Path.GetDirectoryName(gachaPath)!;
            Directory.CreateDirectory(dir);

            var tempPath = $"{gachaPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(fs, diskConfig, GachaWriteOpts, ct);
                    await fs.FlushAsync(ct);
                }

                await JsonPlayerStore.MoveFileWithRetryAsync(tempPath, gachaPath, ct);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
                }
            }

            assets.ReloadGachaConfig();
            return assets.GachaConfig;
        }
        finally
        {
            GachaConfigLock.Release();
        }
    }

    public static async Task<int> PushActivitySyncToOnlineSessionsAsync(
        AssetManager assets,
        SessionRegistry? sessions,
        CancellationToken ct = default)
    {
        if (sessions is null)
            return 0;

        var pushed = 0;
        foreach (var session in sessions.OnlineSessions)
        {
            if (session.IsSuperseded)
                continue;

            try
            {
                SC_ACTIVITY_SYNC? sync = null;
                await sessions.RunWithPlayerLockAsync(session.Uid, () =>
                {
                    if (session.IsSuperseded)
                        return false;
                    var msg = WorldEnergySettlementAndProfileHandlers.BuildActivitySyncMessage(session.Player, assets);
                    RanchRaidGamblingAndActivityHandlers.AppendActivitySyncInfos(msg, session.Player, assets);
                    sync = msg;
                    return true;
                }, ct);

                if (sync is not null)
                {
                    await session.SendAsync(sync, ct);
                    pushed++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Best-effort push; session may have closed concurrently.
            }
        }

        return pushed;
    }

    public static async Task<(ActivityConfigData Config, int PushedOnlineCount)> UpdateActivityConfigAsync(
        AssetManager assets,
        SessionRegistry? sessions,
        ActivityConfigPatch patch,
        CancellationToken ct = default)
    {
        var activityPath = Path.Combine(assets.AssetsDir, "configs", "ActivityConfig.json");
        await ActivityConfigLock.WaitAsync(ct);
        try
        {
            ActivityConfigData diskConfig;
            if (File.Exists(activityPath))
            {
                var raw = await File.ReadAllTextAsync(activityPath, ct);
                diskConfig = JsonSerializer.Deserialize<ActivityConfigData>(raw, GachaReadOpts) ?? new ActivityConfigData();
            }
            else
            {
                diskConfig = new ActivityConfigData();
            }

            diskConfig.NormalizeInPlace();

            if (patch.Mode is not null)
                diskConfig.Mode = ActivityConfigData.NormalizeMode(patch.Mode);
            if (patch.DisableCheckinPopups.HasValue)
                diskConfig.DisableCheckinPopups = patch.DisableCheckinPopups.Value;
            if (patch.MockDurationDays.HasValue)
                diskConfig.MockDurationDays = Math.Clamp(patch.MockDurationDays.Value, 1, 3650);
            if (patch.ForceEnabledIds is not null)
                diskConfig.ForceEnabledIds = ActivityConfigData.NormalizeIdList(patch.ForceEnabledIds);
            if (patch.ForceDisabledIds is not null)
                diskConfig.ForceDisabledIds = ActivityConfigData.NormalizeIdList(patch.ForceDisabledIds);
            if (patch.ForceEnabledIds is not null && patch.ForceDisabledIds is null)
            {
                var enabledSet = new HashSet<string>(diskConfig.ForceEnabledIds, StringComparer.Ordinal);
                diskConfig.ForceDisabledIds.RemoveAll(id => enabledSet.Contains(id));
            }
            else if (patch.ForceDisabledIds is not null && patch.ForceEnabledIds is null)
            {
                var disabledSet = new HashSet<string>(diskConfig.ForceDisabledIds, StringComparer.Ordinal);
                diskConfig.ForceEnabledIds.RemoveAll(id => disabledSet.Contains(id));
            }
            if (patch.BlockedBrokenPrefabIds is not null)
                diskConfig.BlockedBrokenPrefabIds = ActivityConfigData.NormalizeIdList(patch.BlockedBrokenPrefabIds);

            diskConfig.NormalizeInPlace();

            var dir = Path.GetDirectoryName(activityPath)!;
            Directory.CreateDirectory(dir);

            var tempPath = $"{activityPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(fs, diskConfig, GachaWriteOpts, ct);
                    await fs.FlushAsync(ct);
                }

                await JsonPlayerStore.MoveFileWithRetryAsync(tempPath, activityPath, ct);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
                }
            }

            assets.ReloadActivityConfig();
        }
        finally
        {
            ActivityConfigLock.Release();
        }

        var pushed = await PushActivitySyncToOnlineSessionsAsync(assets, sessions, ct);
        return (assets.ActivityConfig, pushed);
    }

    public async Task OnGmCommandAsync(PlayerSessionContext ctx, CS_GM_COMMAND req, CancellationToken ct)
    {
        GmCommandResult res;
        if (IsGlobalNonPlayerCommand(req.Command))
        {
            res = await ExecuteCoreAsync(ctx.Player, ctx, req.Command, ct);
        }
        else
        {
            res = await _sessions.RunWithPlayerLockAsync(
                ctx.Uid,
                () => ExecuteCoreAsync(ctx.Player, ctx, req.Command, ct),
                ct);
        }
        await ctx.SendAsync(new SC_GM_COMMAND { Result = res.Output }, ct);
    }

    public async Task<GmCommandResult> ExecuteAsync(string uid, string commandLine, CancellationToken ct = default)
    {
        if (!IsValidUid(uid))
            return new GmCommandResult(false, $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.");

        if (IsGlobalNonPlayerCommand(commandLine))
        {
            var stub = new PlayerSaveData { Uid = uid };
            return await ExecuteCoreAsync(stub, liveCtx: null, commandLine, ct);
        }

        return await _sessions.RunWithPlayerLockAsync(uid, async () =>
        {
            _sessions.TryGet(uid, out var liveCtx);
            if (liveCtx?.IsSuperseded == true)
                liveCtx = null;

            var player = liveCtx?.Player ?? await _store.LoadOrCreateAsync(uid, _assets, ct);
            return await ExecuteCoreAsync(player, liveCtx, commandLine, ct);
        }, ct);
    }

    private static bool IsGlobalNonPlayerCommand(string? commandLine)
    {
        var raw = (commandLine ?? "").Trim();
        if (raw.StartsWith('/'))
            raw = raw.TrimStart('/').Trim();

        var tokens = Tokenize(raw);
        if (tokens.Count == 0)
            return true;

        return tokens[0].ToLowerInvariant() is "help" or "?" or "gacha" or "activity" or "unhandled";
    }

    public async Task<(bool Ok, string Message, PlayerSceneData? Scene)> TeleportPlayerAsync(
        string uid,
        string? tpPosId,
        int? levelNumId,
        string? levelStrId,
        float? x,
        float? y,
        float? z,
        CancellationToken ct = default)
    {
        if (!IsValidUid(uid))
            return (false, $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", null);

        return await _sessions.RunWithPlayerLockAsync(uid, async () =>
        {
            _sessions.TryGet(uid, out var liveCtx);
            if (liveCtx?.IsSuperseded == true)
                liveCtx = null;

            var player = liveCtx?.Player ?? await _store.LoadOrCreateAsync(uid, _assets, ct);
            var (ok, message, scene) = await TeleportPlayerCoreAsync(player, liveCtx, tpPosId, levelNumId, levelStrId, x, y, z, ct);
            var sceneCopy = scene is null
                ? null
                : new PlayerSceneData
                {
                    LevelId = scene.LevelId,
                    Position = scene.Position is not null ? (float[])scene.Position.Clone() : [0f, 0f, 0f],
                    Rotation = scene.Rotation is not null ? (float[])scene.Rotation.Clone() : [0f, 0f, 0f]
                };
            return (ok, message, sceneCopy);
        }, ct);
    }

    private async Task<(bool Ok, string Message, PlayerSceneData? Scene)> TeleportPlayerCoreAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string? tpPosId,
        int? levelNumId,
        string? levelStrId,
        float? x,
        float? y,
        float? z,
        CancellationToken ct)
    {
        int levelId;
        string levelName;
        float defaultX;
        float defaultY;
        float defaultZ;
        float[] rot = [.. player.Scene.Rotation];

        if (!string.IsNullOrWhiteSpace(tpPosId) &&
            _assets.TeleportValidations.TryGetValue(tpPosId, out var tp))
        {
            if (!string.IsNullOrEmpty(tp.SceneId) &&
                _assets.LevelsByStrId.TryGetValue(tp.SceneId, out var tpLv))
            {
                levelId = tpLv.IdNum;
                levelName = tpLv.Id;
            }
            else
            {
                levelId = player.Scene.LevelId;
                levelName = tp.SceneId ?? levelId.ToString(CultureInfo.InvariantCulture);
            }

            defaultX = tp.Position.X;
            defaultY = tp.Position.Y;
            defaultZ = tp.Position.Z;
        }
        else if (levelNumId is > 0 &&
                 _assets.LevelsByNumId.TryGetValue(levelNumId.Value, out var lvByNum))
        {
            levelId = lvByNum.IdNum;
            levelName = lvByNum.Id;
            defaultX = lvByNum.PlayerInitPos.X;
            defaultY = lvByNum.PlayerInitPos.Y;
            defaultZ = lvByNum.PlayerInitPos.Z;
            rot = [lvByNum.PlayerInitRot.X, lvByNum.PlayerInitRot.Y, lvByNum.PlayerInitRot.Z];
        }
        else if (!string.IsNullOrWhiteSpace(levelStrId) &&
                 _assets.LevelsByStrId.TryGetValue(levelStrId, out var lvByStr))
        {
            levelId = lvByStr.IdNum;
            levelName = lvByStr.Id;
            defaultX = lvByStr.PlayerInitPos.X;
            defaultY = lvByStr.PlayerInitPos.Y;
            defaultZ = lvByStr.PlayerInitPos.Z;
            rot = [lvByStr.PlayerInitRot.X, lvByStr.PlayerInitRot.Y, lvByStr.PlayerInitRot.Z];
        }
        else if (string.IsNullOrWhiteSpace(tpPosId) &&
                 levelNumId is null &&
                 string.IsNullOrWhiteSpace(levelStrId) &&
                 x.HasValue && y.HasValue && z.HasValue)
        {
            levelId = player.Scene.LevelId;
            levelName = _assets.LevelsByNumId.TryGetValue(levelId, out var curLv)
                ? curLv.Id
                : levelId.ToString(CultureInfo.InvariantCulture);
            defaultX = x.Value;
            defaultY = y.Value;
            defaultZ = z.Value;
        }
        else
        {
            var targetLabel = !string.IsNullOrWhiteSpace(tpPosId)
                ? $"teleport point '{tpPosId}'"
                : !string.IsNullOrWhiteSpace(levelStrId)
                    ? $"level '{levelStrId}'"
                    : levelNumId.HasValue
                        ? $"level ID '{levelNumId.Value}'"
                        : "target (provide tpPosId, levelNumId, levelStrId, or x/y/z)";
            return (false, $"Unknown or invalid {targetLabel}.", null);
        }

        var tx = x ?? defaultX;
        var ty = y ?? defaultY;
        var tz = z ?? defaultZ;

        if (!float.IsFinite(tx) || !float.IsFinite(ty) || !float.IsFinite(tz))
            return (false, "Invalid coordinates: x, y, z must be finite numbers.", null);

        player.Scene.Rotation = rot;

        if (liveCtx is not null)
        {
            await _sceneService.TeleportToPositionAsync(liveCtx, levelId, tx, ty, tz, ct);
        }
        else
        {
            player.Scene.LevelId = levelId;
            player.Scene.Position = [tx, ty, tz];

            var targetDomainId = _assets.ResolveDomainForLevel(levelId);
            if (!string.IsNullOrEmpty(targetDomainId) &&
                !string.Equals(targetDomainId, player.Factory.CurrentChapterId, StringComparison.Ordinal))
            {
                player.Factory.CurrentChapterId = targetDomainId;
                player.Factory.GetOrAddChapter(targetDomainId);
            }

            await _store.SaveAsync(player, ct);
        }

        return (true,
            $"Teleported UID {player.Uid} to '{levelName}' (levelId={levelId}) at ({tx:F2}, {ty:F2}, {tz:F2}).",
            player.Scene);
    }

    private async Task<GmCommandResult> ExecuteCoreAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string commandLine,
        CancellationToken ct)
    {
        var raw = (commandLine ?? "").Trim();
        if (raw.StartsWith('/'))
            raw = raw.TrimStart('/').Trim();

        var tokens = Tokenize(raw);
        if (tokens.Count == 0)
            return new GmCommandResult(false, "Empty command. Type 'help' to list available GM commands.");

        var verb = tokens[0].ToLowerInvariant();
        _logger.LogInformation("GM [{Uid}] ({Mode}): {Command}", player.Uid, liveCtx is not null ? "online" : "offline", raw);

        GmCommandResult result;
        var mutated = false;
        var alreadySaved = false;

        try
        {
            switch (verb)
            {
                case "help":
                case "?":
                    result = new GmCommandResult(true, BuildHelpText());
                    break;

                case "status":
                    result = new GmCommandResult(true, BuildStatusText(player, liveCtx is not null));
                    break;

                case "give":
                case "item":
                    (result, mutated) = await HandleGiveAsync(player, liveCtx, tokens, ct);
                    break;

                case "money":
                    (result, mutated) = await HandleMoneyAsync(player, liveCtx, tokens, ct);
                    break;

                case "char":
                    (result, mutated) = await HandleCharAsync(player, liveCtx, tokens, ct);
                    break;

                case "weapon":
                    (result, mutated) = await HandleWeaponAsync(player, liveCtx, tokens, ct);
                    break;

                case "tp":
                    (result, mutated, alreadySaved) = await HandleTeleportAsync(player, liveCtx, tokens, ct);
                    break;

                case "stamina":
                    (result, mutated) = await HandleStaminaAsync(player, liveCtx, tokens, ct);
                    break;

                case "advexp":
                    (result, mutated) = await HandleAdvExpAsync(player, liveCtx, tokens, ct);
                    break;

                case "advlv":
                    (result, mutated, alreadySaved) = await HandleAdvLvAsync(player, liveCtx, tokens, ct);
                    break;

                case "worldlv":
                    (result, mutated, alreadySaved) = await HandleWorldLvAsync(player, liveCtx, tokens, ct);
                    break;

                case "preset":
                    (result, mutated, alreadySaved) = await HandlePresetAsync(player, liveCtx, tokens, ct);
                    break;

                case "unlock":
                    (result, mutated, alreadySaved) = await HandleUnlockAsync(player, liveCtx, tokens, ct);
                    break;

                case "mission":
                    (result, mutated, alreadySaved) = await HandleMissionAsync(player, liveCtx, tokens, ct);
                    break;

                case "factory":
                    (result, mutated, alreadySaved) = await HandleFactoryAsync(player, liveCtx, tokens, ct);
                    break;

                case "gacha":
                    result = await HandleGachaAsync(tokens, ct);
                    break;

                case "activity":
                    result = await HandleActivityAsync(tokens, ct);
                    break;

                case "bookmark":
                    (result, mutated, alreadySaved) = await HandleBookmarkAsync(player, liveCtx, tokens, ct);
                    break;

                case "sandbox":
                    (result, mutated, alreadySaved) = await HandleSandboxAsync(player, liveCtx, tokens, ct);
                    break;

                case "battle":
                    (result, mutated, alreadySaved) = await HandleBattleAsync(player, liveCtx, tokens, ct);
                    break;

                case "dungeon":
                    (result, mutated, alreadySaved) = await HandleDungeonAsync(player, liveCtx, tokens, ct);
                    break;

                case "doodad":
                    (result, mutated, alreadySaved) = await HandleDoodadAsync(liveCtx, tokens, ct);
                    break;

                case "supply":
                    (result, mutated, alreadySaved) = await HandleSupplyAsync(player, liveCtx, tokens, ct);
                    break;

                case "equip":
                    (result, mutated) = await HandleEquipAsync(player, liveCtx, tokens, ct);
                    break;

                case "gem":
                    (result, mutated) = await HandleGemAsync(player, liveCtx, tokens, ct);
                    break;

                case "mail":
                    (result, mutated) = await HandleMailAsync(player, liveCtx, tokens, ct);
                    break;

                case "unhandled":
                    result = HandleUnhandled();
                    break;

                default:
                    result = new GmCommandResult(false, $"Unknown command '{tokens[0]}'. Type 'help' for available commands.");
                    break;
            }

            if (mutated && !alreadySaved)
            {
                if (liveCtx is not null)
                    await liveCtx.SaveAsync(ct);
                else
                    await _store.SaveAsync(player, ct);
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GM command failed for UID '{Uid}': {Command}", player.Uid, raw);
            return new GmCommandResult(false, $"Command error: {ex.Message}");
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleGiveAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: give <itemId> [count]"), false);

        var itemId = tokens[1];
        long count = 1;
        if (tokens.Count >= 3 && (!long.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count <= 0))
            return (new GmCommandResult(false, $"Invalid count '{tokens[2]}': must be a positive integer."), false);

        await _inventory.GrantItemOrCurrencyAsync(player, liveCtx, _assets, itemId, count, ct);

        var kind = itemId is "item_adventure_exp" or "item_player_exp"
            ? "adventure_exp"
            : _assets.Weapons.ContainsKey(itemId)
                ? "weapon"
                : (_assets.Characters.ContainsKey(itemId) && _assets.CharSkillMap.ContainsKey(itemId))
                    ? "character"
                    : InventoryService.IsWalletCurrency(itemId, _assets)
                        ? "currency"
                        : "item";

        return (new GmCommandResult(true, $"Granted {count}x '{itemId}' ({kind}) to UID {player.Uid}."), true);
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleEquipAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: equip <equipId>"), false);

        var equipId = tokens[1];
        var equip = await _inventory.GrantEquipAsync(player, liveCtx, _assets, equipId, ct);
        if (equip is null)
            return (new GmCommandResult(false, $"Unknown equip '{equipId}'."), false);

        return (new GmCommandResult(true, $"Granted equip '{equipId}' (instId={equip.InstId}) to UID {player.Uid}."), true);
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleGemAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: gem <gemId>"), false);

        var gemId = tokens[1];
        var gem = await _inventory.GrantGemAsync(player, liveCtx, _assets, gemId, ct: ct);
        if (gem is null)
            return (new GmCommandResult(false, $"Unknown gem '{gemId}'."), false);

        return (new GmCommandResult(true, $"Granted gem '{gemId}' (instId={gem.InstId}) to UID {player.Uid}."), true);
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleMailAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: mail <title> [itemId] [count]"), false);

        var title = tokens[1];
        List<(string ItemId, long Count)>? attachments = null;
        if (tokens.Count >= 3)
        {
            var itemId = tokens[2];
            long count = 1;
            if (tokens.Count >= 4 && (!long.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count <= 0))
                return (new GmCommandResult(false, $"Invalid count '{tokens[3]}': must be a positive integer."), false);

            attachments = [(itemId, count)];
        }

        var record = await MailRedDotAndBpHandlers.SendMailAsync(
            player,
            liveCtx,
            title,
            "GM mail from Endfield Console",
            "Endfield CS",
            attachments,
            ct: ct);

        var attachSummary = attachments is { Count: > 0 }
            ? $" with {attachments[0].Count}x '{attachments[0].ItemId}'"
            : "";
        return (new GmCommandResult(true,
            $"Sent mail #{record.MailId} ('{record.Title}'{attachSummary}) to UID {player.Uid} ({(liveCtx is not null ? "live push" : "offline queued")})."), true);
    }

    private GmCommandResult HandleUnhandled()
    {
        if (_unhandledTracker is null)
            return new GmCommandResult(false, "UnhandledPacketTracker is not available.");

        var snap = _unhandledTracker.GetSnapshot(topLimit: 20, recentLimit: 0);
        if (snap.TotalUnhandledCount == 0)
            return new GmCommandResult(true, "No unhandled CS packets recorded.");

        var sb = new StringBuilder();
        sb.AppendLine($"Unhandled CS packets: total={snap.TotalUnhandledCount}, unique={snap.UniqueMsgTypes}");
        foreach (var s in snap.ByMessage)
        {
            var name = string.IsNullOrEmpty(s.MsgName) ? "(unknown)" : s.MsgName;
            sb.AppendLine($"  {s.Count}x {name} ({s.MsgId}) lastBytes={s.LastPayloadBytes} lastUid={s.LastUid}");
        }
        return new GmCommandResult(true, sb.ToString().TrimEnd());
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleMoneyAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 3)
            return (new GmCommandResult(false, "Usage: money <moneyId> <amount|+delta|-delta>"), false);

        var moneyId = tokens[1];
        var rawAmount = tokens[2];
        var isDelta = rawAmount.StartsWith('+') || rawAmount.StartsWith('-');

        if (!long.TryParse(rawAmount, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
            return (new GmCommandResult(false, $"Invalid amount '{rawAmount}'."), false);

        var current = _inventory.GetMoney(player, moneyId);
        long delta;
        if (isDelta)
        {
            delta = parsed;
        }
        else
        {
            if (parsed < 0)
                return (new GmCommandResult(false, "Exact money amount cannot be negative."), false);
            delta = parsed - current;
        }

        var next = await _inventory.AddMoneyAsync(player, liveCtx, moneyId, delta, ct);
        return (new GmCommandResult(true, $"Wallet '{moneyId}': {current} -> {next} (delta {(delta >= 0 ? "+" : "")}{delta})."), true);
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleCharAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
        {
            return (new GmCommandResult(false,
                "Usage: char <add|max|lv|pot|break|skill> ..."), false);
        }

        var sub = tokens[1].ToLowerInvariant();
        switch (sub)
        {
            case "add":
            {
                if (tokens.Count < 3)
                    return (new GmCommandResult(false, "Usage: char add <charId> [level] [potential]"), false);

                var charId = DefaultPlayerFactory.NormalizeEndminTemplateId(tokens[2]);
                if (!_assets.CharStrToNum.TryGetValue(charId, out var charIdNum) ||
                    !_assets.CharSkillMap.TryGetValue(charId, out var skills))
                {
                    return (new GmCommandResult(false, $"Unknown playable character '{charId}'."), false);
                }

                var level = 1;
                if (tokens.Count >= 4 && (!int.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || level < 1 || level > 90))
                    return (new GmCommandResult(false, $"Invalid level '{tokens[3]}': expected 1..90."), false);

                var potential = 0;
                if (tokens.Count >= 5 && (!int.TryParse(tokens[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out potential) || potential < 0 || potential > 5))
                    return (new GmCommandResult(false, $"Invalid potential '{tokens[4]}': expected 0..5."), false);

                var existing = player.CharBag.FindByTemplateId(charIdNum);
                if (existing is null)
                {
                    var added = await _inventory.GrantCharacterAsync(player, liveCtx, _assets, charId, level, (uint)potential, ct);
                    if (added is null)
                        return (new GmCommandResult(false, $"Failed to add character '{charId}'."), false);

                    return (new GmCommandResult(true,
                        $"Added character '{charId}' (objId={added.ObjId}, Lv {added.Level}, Break {added.Talents.CharBreak}, Pot {added.PotentialLevel}, weaponInstId={added.WeaponInstId})."), true);
                }

                if (tokens.Count >= 4)
                    ApplyCharLevel(existing, charId, level);
                if (tokens.Count >= 5)
                    existing.PotentialLevel = (uint)potential;
                else if (tokens.Count == 3 && existing.PotentialLevel < 5)
                    existing.PotentialLevel++;

                if (existing.SkillLevels.Count == 0)
                {
                    var defSkill = Math.Max(1, (int)Math.Min(3 + existing.Talents.CharBreak * 3, 12));
                    foreach (var s in skills.AllSkills)
                        existing.SkillLevels[s] = defSkill;
                }

                if (liveCtx is not null)
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);

                return (new GmCommandResult(true,
                    $"Updated existing character '{charId}' (objId={existing.ObjId}, Lv {existing.Level}, Break {existing.Talents.CharBreak}, Pot {existing.PotentialLevel})."), true);
            }

            case "max":
            {
                if (tokens.Count < 3)
                    return (new GmCommandResult(false, "Usage: char max <charId|all>"), false);

                var targets = ResolveCharacters(player, tokens[2]);
                if (targets.Count == 0)
                    return (new GmCommandResult(false, $"Character '{tokens[2]}' not found in roster."), false);

                foreach (var ch in targets)
                    MaximizeCharacter(ch);

                if (liveCtx is not null)
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);

                return (new GmCommandResult(true,
                    $"Maximized {targets.Count} character(s) to Lv 90 / Break 4 / Pot 5 / Skills Lv 12."), true);
            }

            case "lv":
            {
                if (tokens.Count < 4)
                    return (new GmCommandResult(false, "Usage: char lv <charId|all> <1..90>"), false);

                if (!int.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lv) || lv < 1 || lv > 90)
                    return (new GmCommandResult(false, $"Invalid level '{tokens[3]}': expected 1..90."), false);

                var targets = ResolveCharacters(player, tokens[2]);
                if (targets.Count == 0)
                    return (new GmCommandResult(false, $"Character '{tokens[2]}' not found in roster."), false);

                foreach (var ch in targets)
                {
                    var strId = _assets.CharNumToStr.GetValueOrDefault(ch.TemplateId, "");
                    ApplyCharLevel(ch, strId, lv);
                }

                if (liveCtx is not null)
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);

                return (new GmCommandResult(true, $"Set level to {lv} on {targets.Count} character(s)."), true);
            }

            case "pot":
            {
                if (tokens.Count < 4)
                    return (new GmCommandResult(false, "Usage: char pot <charId|all> <0..5>"), false);

                if (!uint.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pot) || pot > 5)
                    return (new GmCommandResult(false, $"Invalid potential '{tokens[3]}': expected 0..5."), false);

                var targets = ResolveCharacters(player, tokens[2]);
                if (targets.Count == 0)
                    return (new GmCommandResult(false, $"Character '{tokens[2]}' not found in roster."), false);

                foreach (var ch in targets)
                    ch.PotentialLevel = pot;

                if (liveCtx is not null)
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);

                return (new GmCommandResult(true, $"Set potential to {pot} on {targets.Count} character(s)."), true);
            }

            case "break":
            {
                if (tokens.Count < 4)
                    return (new GmCommandResult(false, "Usage: char break <charId|all> <0..4>"), false);

                if (!uint.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var brk) || brk > 4)
                    return (new GmCommandResult(false, $"Invalid break stage '{tokens[3]}': expected 0..4."), false);

                var targets = ResolveCharacters(player, tokens[2]);
                if (targets.Count == 0)
                    return (new GmCommandResult(false, $"Character '{tokens[2]}' not found in roster."), false);

                foreach (var ch in targets)
                {
                    ch.Talents.CharBreak = brk;
                    ch.Talents.Attr = brk;
                    ch.Talents.PassiveSkill = brk;
                    ch.Talents.FactorySkill = brk;
                    ch.LatestBreakNode = "";
                }

                if (liveCtx is not null)
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);

                return (new GmCommandResult(true, $"Set break stage to {brk} on {targets.Count} character(s)."), true);
            }

            case "skill":
            {
                if (tokens.Count < 4)
                    return (new GmCommandResult(false, "Usage: char skill <charId|all> <1..12>"), false);

                if (!int.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var skillLv) || skillLv < 1 || skillLv > 12)
                    return (new GmCommandResult(false, $"Invalid skill level '{tokens[3]}': expected 1..12."), false);

                var targets = ResolveCharacters(player, tokens[2]);
                if (targets.Count == 0)
                    return (new GmCommandResult(false, $"Character '{tokens[2]}' not found in roster."), false);

                var reqBreak = skillLv <= 3 ? 0u : (uint)Math.Min(4, (skillLv - 1) / 3);
                foreach (var ch in targets)
                {
                    if (ch.Talents.CharBreak < reqBreak)
                    {
                        ch.Talents.CharBreak = reqBreak;
                        ch.Talents.Attr = Math.Max(ch.Talents.Attr, reqBreak);
                        ch.Talents.PassiveSkill = Math.Max(ch.Talents.PassiveSkill, reqBreak);
                        ch.Talents.FactorySkill = Math.Max(ch.Talents.FactorySkill, reqBreak);
                        ch.LatestBreakNode = "";
                    }

                    if (_assets.CharNumToStr.TryGetValue(ch.TemplateId, out var strId) &&
                        _assets.CharSkillMap.TryGetValue(strId, out var skills))
                    {
                        foreach (var s in skills.AllSkills)
                            ch.SkillLevels[s] = skillLv;
                    }
                    else
                    {
                        foreach (var key in ch.SkillLevels.Keys.ToList())
                            ch.SkillLevels[key] = skillLv;
                    }
                }

                if (liveCtx is not null)
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);

                return (new GmCommandResult(true, $"Set all skills to Lv {skillLv} on {targets.Count} character(s)."), true);
            }

            default:
                return (new GmCommandResult(false, $"Unknown char subcommand '{tokens[1]}'. Expected: add, max, lv, pot, break, skill."), false);
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleWeaponAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: weapon <add|max> ..."), false);

        var sub = tokens[1].ToLowerInvariant();
        switch (sub)
        {
            case "add":
            {
                if (tokens.Count < 3)
                    return (new GmCommandResult(false, "Usage: weapon add <weaponId> [lv] [break] [refine]"), false);

                var weaponId = tokens[2];
                if (!_assets.Weapons.ContainsKey(weaponId) || !_assets.ItemStrToNum.TryGetValue(weaponId, out var tmplNum) || tmplNum == 0)
                    return (new GmCommandResult(false, $"Unknown weapon '{weaponId}'."), false);

                var lv = 1;
                if (tokens.Count >= 4 && (!int.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out lv) || lv < 1 || lv > 90))
                    return (new GmCommandResult(false, $"Invalid weapon level '{tokens[3]}': expected 1..90."), false);

                var brk = WeaponBreakForLevel(lv);
                if (tokens.Count >= 5 && (!uint.TryParse(tokens[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out brk) || brk > 4))
                    return (new GmCommandResult(false, $"Invalid weapon break '{tokens[4]}': expected 0..4."), false);

                uint refine = 0;
                if (tokens.Count >= 6 && (!uint.TryParse(tokens[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out refine) || refine > 5))
                    return (new GmCommandResult(false, $"Invalid weapon refine '{tokens[5]}': expected 0..5."), false);

                var wpn = await _inventory.GrantWeaponAsync(player, liveCtx, _assets, weaponId, (uint)lv, brk, refine, ct);
                if (wpn is null)
                    return (new GmCommandResult(false, $"Failed to grant weapon '{weaponId}'."), false);

                return (new GmCommandResult(true,
                    $"Added weapon '{weaponId}' (instId={wpn.InstId}, Lv {wpn.WeaponLv}, Break {wpn.BreakthroughLv}, Refine {wpn.RefineLv})."), true);
            }

            case "max":
            {
                if (tokens.Count < 3)
                    return (new GmCommandResult(false, "Usage: weapon max <instId|all>"), false);

                var target = tokens[2];
                List<WeaponRecord> weapons;
                if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
                {
                    weapons = player.ItemBag.Weapons;
                }
                else if (ulong.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out var instId))
                {
                    var found = player.ItemBag.FindWeapon(instId);
                    weapons = found is not null ? [found] : [];
                }
                else if (_assets.ItemStrToNum.TryGetValue(target, out var wTmpl))
                {
                    weapons = player.ItemBag.Weapons.Where(w => w.TemplateId == wTmpl).ToList();
                }
                else
                {
                    weapons = [];
                }

                if (weapons.Count == 0)
                    return (new GmCommandResult(false, $"Weapon '{target}' not found in bag."), false);

                foreach (var w in weapons)
                {
                    w.WeaponLv = 90;
                    w.BreakthroughLv = 4;
                    w.RefineLv = 5;
                    w.Exp = 0;
                }

                if (liveCtx is not null)
                    await LoginSyncService.SyncItemBagScopesAsync(liveCtx, ct);

                return (new GmCommandResult(true, $"Maximized {weapons.Count} weapon(s) to Lv 90 / Break 4 / Refine 5."), true);
            }

            default:
                return (new GmCommandResult(false, $"Unknown weapon subcommand '{tokens[1]}'. Expected: add, max."), false);
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleTeleportAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: tp <tpPosId|levelStrId|levelNumId> [x y z]"), false, false);

        string? tpPosId = null;
        int? levelNumId = null;
        string? levelStrId = null;
        float? x = null;
        float? y = null;
        float? z = null;

        // Convenience: `tp <x> <y> <z>` teleports within the current level
        if (tokens.Count == 4 &&
            TryParseFloat(tokens[1], out var cx) &&
            TryParseFloat(tokens[2], out var cy) &&
            TryParseFloat(tokens[3], out var cz))
        {
            x = cx;
            y = cy;
            z = cz;
        }
        else
        {
            var target = tokens[1];
            if (_assets.TeleportValidations.ContainsKey(target))
            {
                tpPosId = target;
            }
            else if (_assets.LevelsByStrId.ContainsKey(target))
            {
                levelStrId = target;
            }
            else if (int.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numId) &&
                     _assets.LevelsByNumId.ContainsKey(numId))
            {
                levelNumId = numId;
            }
            else
            {
                return (new GmCommandResult(false, $"Unknown teleport point or level '{target}'."), false, false);
            }

            if (tokens.Count >= 5)
            {
                if (!TryParseFloat(tokens[2], out var px) ||
                    !TryParseFloat(tokens[3], out var py) ||
                    !TryParseFloat(tokens[4], out var pz))
                {
                    return (new GmCommandResult(false, "Invalid coordinates: expected numeric 'x y z'."), false, false);
                }
                x = px;
                y = py;
                z = pz;
            }
            else if (tokens.Count is 3 or 4)
            {
                return (new GmCommandResult(false, "Coordinates require all three values: tp <target> <x> <y> <z>"), false, false);
            }
        }

        var (ok, message, _) = await TeleportPlayerCoreAsync(player, liveCtx, tpPosId, levelNumId, levelStrId, x, y, z, ct);
        return (new GmCommandResult(ok, message), ok, ok);
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleStaminaAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: stamina <amount|+delta|-delta>"), false);

        var raw = tokens[1];
        if (raw.StartsWith('+') || raw.StartsWith('-'))
        {
            if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var delta))
                return (new GmCommandResult(false, $"Invalid stamina delta '{raw}'."), false);

            var next = await _inventory.ModifyStaminaAsync(player, liveCtx, delta, ct);
            return (new GmCommandResult(true, $"Stamina updated to {next}/{player.Adventure.MaxStamina} (delta {delta:+#;-#;0})."), true);
        }

        if (!uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount))
            return (new GmCommandResult(false, $"Invalid stamina amount '{raw}': expected non-negative integer."), false);

        var prev = player.Adventure.CurStamina;
        player.Adventure.CurStamina = amount;
        var diff = (int)Math.Clamp((long)amount - (long)prev, int.MinValue, int.MaxValue);

        if (liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_SYNC_STAMINA
            {
                CurStamina = player.Adventure.CurStamina,
                MaxStamina = player.Adventure.MaxStamina,
                NextRecoverTime = player.Adventure.NextRecoverTime,
                Delta = diff
            }, ct);
        }

        return (new GmCommandResult(true, $"Stamina set to {player.Adventure.CurStamina}/{player.Adventure.MaxStamina}."), true);
    }

    private async Task<(GmCommandResult Result, bool Mutated)> HandleAdvExpAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: advexp <amount>"), false);

        if (!long.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            return (new GmCommandResult(false, $"Invalid adventure exp '{tokens[1]}': must be a positive integer."), false);

        var beforeLv = player.Adventure.Level;
        await _inventory.AddAdventureExpAsync(player, liveCtx, _assets, amount, ct);
        return (new GmCommandResult(true,
            $"Added {amount} adventure EXP: Lv {beforeLv} -> Lv {player.Adventure.Level} (exp={player.Adventure.Exp}, worldLv={player.Adventure.WorldLevel}/{player.Adventure.UnlockWorldLevel})."),
            true);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleAdvLvAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        var maxLv = Math.Max(1, _assets.GetMaxAdventureLevel());
        if (tokens.Count < 2)
            return (new GmCommandResult(false, $"Usage: advlv <1..{maxLv}>"), false, false);

        if (!int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return (new GmCommandResult(false, $"Invalid adventure level '{tokens[1]}': expected integer 1..{maxLv}."), false, false);

        var targetLv = Math.Clamp(parsed, 1, maxLv);
        var beforeLv = player.Adventure.Level;

        player.Adventure.Level = targetLv;
        player.Base.Level = (uint)targetLv;
        player.Adventure.Exp = 0;
        player.Base.Exp = 0;
        player.Adventure.MaxStamina = _assets.ComputeMaxStaminaForLevel(targetLv);
        player.Adventure.CurStamina = Math.Max(player.Adventure.CurStamina, player.Adventure.MaxStamina);

        var maxWl = Math.Max(1, _assets.GetMaxWorldLevel());
        foreach (var (wlv, cfg) in _assets.Extracted.AdventureWorldLevels)
        {
            if (targetLv >= cfg.NeedAdventureLv && wlv > player.Adventure.UnlockWorldLevel)
                player.Adventure.UnlockWorldLevel = Math.Min(wlv, maxWl);
        }

        await _store.SaveAsync(player, ct);

        if (liveCtx is not null)
        {
            await LoginSyncService.SyncBaseDataAsync(liveCtx, ct);
            await LoginSyncService.SyncAdventureAsync(liveCtx, ct);
            await liveCtx.SendAsync(new SC_ADVENTURE_LEVEL_MODIFY
            {
                Level = player.Adventure.Level,
                Exp = player.Adventure.Exp
            }, ct);
            await liveCtx.SendAsync(new SC_ADVENTURE_WORLD_LEVEL_MODIFY
            {
                WorldLevel = player.Adventure.WorldLevel,
                UnlockWorldLevel = player.Adventure.UnlockWorldLevel,
                LastSetWorldLevelTs = player.Adventure.LastSetWorldLevelTs
            }, ct);
        }

        return (new GmCommandResult(true,
            $"Adventure level set: Lv {beforeLv} -> Lv {player.Adventure.Level} (stamina={player.Adventure.CurStamina}/{player.Adventure.MaxStamina}, worldLv={player.Adventure.WorldLevel}/{player.Adventure.UnlockWorldLevel})."),
            true, true);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleWorldLvAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        var maxWl = Math.Max(1, _assets.GetMaxWorldLevel());
        if (tokens.Count < 2)
            return (new GmCommandResult(false, $"Usage: worldlv <1..{maxWl}>"), false, false);

        if (!int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return (new GmCommandResult(false, $"Invalid world level '{tokens[1]}': expected integer 1..{maxWl}."), false, false);

        var targetWl = Math.Clamp(parsed, 1, maxWl);
        var beforeWl = player.Adventure.WorldLevel;

        player.Adventure.WorldLevel = targetWl;
        player.Adventure.UnlockWorldLevel = Math.Max(player.Adventure.UnlockWorldLevel, targetWl);
        player.Adventure.LastSetWorldLevelTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        await _store.SaveAsync(player, ct);

        if (liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_ADVENTURE_WORLD_LEVEL_MODIFY
            {
                WorldLevel = player.Adventure.WorldLevel,
                UnlockWorldLevel = player.Adventure.UnlockWorldLevel,
                LastSetWorldLevelTs = player.Adventure.LastSetWorldLevelTs
            }, ct);
            await LoginSyncService.SyncAdventureAsync(liveCtx, ct);
            await LoginSyncService.SyncDoodadGroupsAsync(liveCtx, ct, asModify: true);
        }

        return (new GmCommandResult(true,
            $"World level set: WL {beforeWl} -> WL {player.Adventure.WorldLevel} (unlocked={player.Adventure.UnlockWorldLevel})."),
            true, true);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandlePresetAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: preset <endgame|story>"), false, false);

        var presetName = tokens[1].ToLowerInvariant();
        switch (presetName)
        {
            case "endgame":
                DefaultPlayerFactory.ApplyEndgamePreset(player, _assets, preserveCustomData: true);
                break;

            case "story":
                DefaultPlayerFactory.ApplyStoryPreset(player, _assets, preserveCustomData: true);
                break;

            default:
                return (new GmCommandResult(false, $"Unknown preset '{tokens[1]}'. Expected: endgame, story."), false, false);
        }

        await _store.SaveAsync(player, ct);
        if (liveCtx is not null)
            await LoginSyncService.SyncFullProgressionAsync(liveCtx, ct);

        var completedMissions = player.Mission.Missions.Values.Count(m => m.State == EndfieldConstants.MissionStateCompleted);
        var activeMissions = player.Mission.Missions.Values.Count(m => m.State == 2);
        var factoryHubs = player.Factory.Chapters.Values.Sum(c => c.Nodes.Count(n => n.TemplateId.Contains("hub", StringComparison.OrdinalIgnoreCase)));
        var factoryNodes = player.Factory.Chapters.Values.Sum(c => c.Nodes.Count);

        return (new GmCommandResult(true,
            $"Applied preset '{player.Preset}': Adv Lv {player.Adventure.Level}, World Lv {player.Adventure.WorldLevel}/{player.Adventure.UnlockWorldLevel}, Missions {completedMissions} completed / {activeMissions} active ({player.Mission.ActiveQuests.Count} quests), Factory {factoryHubs} hubs / {factoryNodes} nodes ({player.Factory.UnlockedTechNodes.Count} STT nodes)."),
            true, true);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleUnlockAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2 || !string.Equals(tokens[1], "all", StringComparison.OrdinalIgnoreCase))
            return (new GmCommandResult(false, "Usage: unlock all"), false, false);

        DefaultPlayerFactory.ApplyEndgamePreset(player, _assets, preserveCustomData: true);

        await _store.SaveAsync(player, ct);
        if (liveCtx is not null)
            await LoginSyncService.SyncFullProgressionAsync(liveCtx, ct);

        var completedMissions = player.Mission.Missions.Values.Count(m => m.State == EndfieldConstants.MissionStateCompleted);
        var activeMissions = player.Mission.Missions.Values.Count(m => m.State == 2);
        var mistCount = player.Bitset.TryGetValue(62, out var mistBits) ? mistBits.Count : 0;
        var factoryHubs = player.Factory.Chapters.Values.Sum(c => c.Nodes.Count(n => n.TemplateId.Contains("hub", StringComparison.OrdinalIgnoreCase)));
        var factoryNodes = player.Factory.Chapters.Values.Sum(c => c.Nodes.Count);

        return (new GmCommandResult(true,
            $"Unlocked all progression (preset={player.Preset}): Adv Lv {player.Adventure.Level}, World Lv {player.Adventure.WorldLevel}/{player.Adventure.UnlockWorldLevel}, {player.UnlockedSystems.Count} systems, {mistCount} mist regions, Missions {completedMissions} completed / {activeMissions} active, Factory {factoryHubs} hubs / {factoryNodes} nodes ({player.Factory.UnlockedTechNodes.Count} STT nodes)."),
            true, true);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleMissionAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: mission <accept|complete|reset|skip|completecurrent|track|mainline> [missionId|clear]"), false, false);

        var action = tokens[1].ToLowerInvariant();
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (action == "skip")
        {
            if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                return (new GmCommandResult(false, "Usage: mission skip <missionId>"), false, false);

            var skipId = tokens[2];
            var (skipRec, removedQuests, granted) = await SkipSingleMissionAsync(player, liveCtx, skipId, nowSec, ct);

            await _store.SaveAsync(player, ct);

            if (liveCtx is not null)
            {
                foreach (var qid in removedQuests)
                {
                    await liveCtx.SendAsync(new SC_QUEST_STATE_UPDATE
                    {
                        QuestId = qid,
                        QuestState = EndfieldConstants.MissionStateCompleted,
                        BRollback = false
                    }, ct);
                }

                await liveCtx.SendAsync(new SC_MISSION_STATE_UPDATE
                {
                    MissionId = skipRec.MissionId,
                    MissionState = skipRec.State,
                    SucceedId = skipRec.SucceedId,
                    AcceptTime = skipRec.AcceptTime
                }, ct);

                await LoginSyncService.SyncMissionsAsync(liveCtx, ct);
            }

            var skipRewardSummary = granted.Count > 0
                ? " Rewards: " + string.Join(", ", granted.Select(g => $"{g.Id}x{g.Count}"))
                : "";
            return (new GmCommandResult(true,
                $"Skipped mission '{skipId}' (state={skipRec.State}, {removedQuests.Count} quest(s) completed).{skipRewardSummary}"),
                true, true);
        }

        if (action == "completecurrent")
        {
            List<string> targetMissionIds;
            var trackId = player.Mission.TrackMissionId;
            if (!string.IsNullOrWhiteSpace(trackId) &&
                player.Mission.Missions.TryGetValue(trackId, out var trackRec) &&
                trackRec.State == 2)
            {
                targetMissionIds = [trackId];
            }
            else
            {
                targetMissionIds = player.Mission.Missions.Values
                    .Where(m => m.State == 2)
                    .Select(m => m.MissionId)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList();
            }

            if (targetMissionIds.Count == 0)
                return (new GmCommandResult(true, "No active (Processing) missions to complete."), false, false);

            var completedRecs = new List<MissionRecord>(targetMissionIds.Count);
            var allRemovedQuests = new List<string>();
            var allGranted = new List<(string Id, long Count)>();

            foreach (var mid in targetMissionIds)
            {
                var (cRec, removedQuests, granted) = await SkipSingleMissionAsync(player, liveCtx, mid, nowSec, ct);
                completedRecs.Add(cRec);
                allRemovedQuests.AddRange(removedQuests);
                allGranted.AddRange(granted);
            }

            await _store.SaveAsync(player, ct);

            if (liveCtx is not null)
            {
                foreach (var qid in allRemovedQuests)
                {
                    await liveCtx.SendAsync(new SC_QUEST_STATE_UPDATE
                    {
                        QuestId = qid,
                        QuestState = EndfieldConstants.MissionStateCompleted,
                        BRollback = false
                    }, ct);
                }

                foreach (var cRec in completedRecs)
                {
                    await liveCtx.SendAsync(new SC_MISSION_STATE_UPDATE
                    {
                        MissionId = cRec.MissionId,
                        MissionState = cRec.State,
                        SucceedId = cRec.SucceedId,
                        AcceptTime = cRec.AcceptTime
                    }, ct);
                }

                await LoginSyncService.SyncMissionsAsync(liveCtx, ct);
            }

            var idPreview = targetMissionIds.Count <= 5
                ? string.Join(", ", targetMissionIds)
                : $"{string.Join(", ", targetMissionIds.Take(5))} (+{targetMissionIds.Count - 5} more)";
            var ccRewardSummary = allGranted.Count > 0
                ? $" Rewards: {allGranted.Count} item(s)."
                : "";
            return (new GmCommandResult(true,
                $"Completed {completedRecs.Count} active mission(s) [{idPreview}] ({allRemovedQuests.Count} quest(s) cleared).{ccRewardSummary}"),
                true, true);
        }

        if (action == "mainline")
        {
            player.Mission.EarlyAcceptMissionChapters = 7;

            (string MissionId, string QuestId)[] endgameActiveMissions =
            [
                ("e12m6d7", "e12m6d7_q#3"),
                ("sm2l2m3", "sm2l2m3_q#1"),
                ("gm02m11", "gm02m11_q#1")
            ];

            var completedIds = _assets.ComputeEndgameCompletedMissionIds();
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
                var staleCompleted = player.Mission.ActiveQuests
                    .Where(kv => completedIds.Contains(kv.Value.MissionId))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var key in staleCompleted)
                    player.Mission.ActiveQuests.Remove(key);
            }

            var activeSeeded = 0;
            foreach (var (mid, qid) in endgameActiveMissions)
            {
                var questRec = DefaultPlayerFactory.BuildActiveQuestRecord(mid, qid, _assets);
                if (questRec is null && _assets.Extracted.Missions.TryGetValue(mid, out var mCfg))
                {
                    var fallbackQid = ResolveFirstQuestId(mCfg);
                    if (!string.IsNullOrEmpty(fallbackQid))
                        questRec = DefaultPlayerFactory.BuildActiveQuestRecord(mid, fallbackQid, _assets);
                }

                var staleKeys = player.Mission.ActiveQuests
                    .Where(kv => string.Equals(kv.Value.MissionId, mid, StringComparison.Ordinal))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var staleKey in staleKeys)
                    player.Mission.ActiveQuests.Remove(staleKey);

                if (questRec is not null)
                    player.Mission.ActiveQuests[questRec.QuestId] = questRec;

                player.Mission.Missions[mid] = new MissionRecord
                {
                    MissionId = mid,
                    State = 2,
                    AcceptTime = nowSec
                };
                activeSeeded++;
            }

            player.Mission.CurMainMissionId = "e12m6d7";
            player.Mission.TrackMissionId = "sm2l2m3";

            await _store.SaveAsync(player, ct);
            if (liveCtx is not null)
                await LoginSyncService.SyncMissionsAsync(liveCtx, ct);

            return (new GmCommandResult(true,
                $"Mainline missions completed: {completedIds.Count} completed, {activeSeeded} active endgame missions seeded (curMain={player.Mission.CurMainMissionId}, track={player.Mission.TrackMissionId})."),
                true, true);
        }

        if (action == "track")
        {
            if (tokens.Count < 3)
                return (new GmCommandResult(false, "Usage: mission track <missionId|clear>"), false, false);

            var arg = tokens[2];
            var nextTrack = string.Equals(arg, "clear", StringComparison.OrdinalIgnoreCase) ? "" : arg;
            player.Mission.TrackMissionId = nextTrack;

            await _store.SaveAsync(player, ct);
            if (liveCtx is not null)
            {
                await liveCtx.SendAsync(new SC_TRACK_MISSION_CHANGE
                {
                    MissionId = player.Mission.TrackMissionId
                }, ct);
            }

            return (new GmCommandResult(true,
                string.IsNullOrEmpty(nextTrack) ? "Cleared tracked mission." : $"Tracking mission '{nextTrack}'."),
                true, true);
        }

        if (action is not ("accept" or "complete" or "reset"))
            return (new GmCommandResult(false, $"Unknown mission action '{tokens[1]}'. Expected: accept, complete, reset, skip, completecurrent, track, mainline."), false, false);

        if (tokens.Count < 3)
            return (new GmCommandResult(false, "Usage: mission <accept|complete|reset> <missionId>"), false, false);

        var missionId = tokens[2];
        if (!player.Mission.Missions.TryGetValue(missionId, out var rec))
        {
            rec = new MissionRecord { MissionId = missionId };
            player.Mission.Missions[missionId] = rec;
        }

        var rewardSummary = "";
        var questSummary = "";
        QuestRecord? activatedQuest = null;
        var trackChanged = false;

        switch (action)
        {
            case "accept":
                rec.State = 2; // Processing
                rec.SucceedId = 0;
                rec.AcceptTime = nowSec;
                rec.IsPaused = false;
                if (string.IsNullOrEmpty(player.Mission.TrackMissionId))
                {
                    player.Mission.TrackMissionId = missionId;
                    trackChanged = true;
                }

                if (_assets.Extracted.Missions.TryGetValue(missionId, out var acceptEntry))
                {
                    var firstQuestId = ResolveFirstQuestId(acceptEntry);
                    if (!string.IsNullOrEmpty(firstQuestId))
                    {
                        var staleQuests = player.Mission.ActiveQuests
                            .Where(kv => string.Equals(kv.Value.MissionId, missionId, StringComparison.Ordinal))
                            .Select(kv => kv.Key)
                            .ToList();
                        foreach (var staleKey in staleQuests)
                            player.Mission.ActiveQuests.Remove(staleKey);

                        activatedQuest = DefaultPlayerFactory.BuildActiveQuestRecord(missionId, firstQuestId, _assets);
                        if (activatedQuest is not null)
                        {
                            player.Mission.ActiveQuests[firstQuestId] = activatedQuest;
                            questSummary = $" (quest={firstQuestId})";
                        }
                    }
                }
                break;

            case "complete":
                rec.State = EndfieldConstants.MissionStateCompleted; // 3 = Completed
                if (rec.SucceedId == 0)
                    rec.SucceedId = 1;
                if (rec.AcceptTime == 0)
                    rec.AcceptTime = nowSec;
                rec.IsPaused = false;

                var questsToRemove = player.Mission.ActiveQuests
                    .Where(kv => string.Equals(kv.Value.MissionId, missionId, StringComparison.Ordinal))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var qid in questsToRemove)
                    player.Mission.ActiveQuests.Remove(qid);

                if (_assets.Extracted.Missions.TryGetValue(missionId, out var mEntry) &&
                    !string.IsNullOrWhiteSpace(mEntry.RewardId))
                {
                    var granted = await _inventory.GrantRewardByIdAsync(
                        player, liveCtx, _assets, mEntry.RewardId, multiplier: 1, sendToast: liveCtx is not null, ct: ct);
                    if (granted.Count > 0)
                    {
                        rewardSummary = " Rewards: " + string.Join(", ", granted.Select(g => $"{g.Id}x{g.Count}"));
                    }
                }
                break;

            case "reset":
                rec.State = 1; // Available
                rec.SucceedId = 0;
                rec.AcceptTime = 0;
                rec.IsPaused = false;

                var resetQuests = player.Mission.ActiveQuests
                    .Where(kv => string.Equals(kv.Value.MissionId, missionId, StringComparison.Ordinal))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var qid in resetQuests)
                    player.Mission.ActiveQuests.Remove(qid);
                break;
        }

        await _store.SaveAsync(player, ct);

        if (liveCtx is not null)
        {
            await liveCtx.SendAsync(new SC_MISSION_STATE_UPDATE
            {
                MissionId = rec.MissionId,
                MissionState = rec.State,
                SucceedId = rec.SucceedId,
                AcceptTime = rec.AcceptTime
            }, ct);

            if (activatedQuest is not null)
            {
                await liveCtx.SendAsync(new SC_QUEST_STATE_UPDATE
                {
                    QuestId = activatedQuest.QuestId,
                    QuestState = activatedQuest.State,
                    BRollback = false
                }, ct);

                var objMsg = new SC_QUEST_OBJECTIVES_UPDATE
                {
                    QuestId = activatedQuest.QuestId
                };
                foreach (var obj in activatedQuest.Objectives)
                {
                    var protoObj = new QUEST_OBJECTIVE
                    {
                        ConditionId = obj.ConditionId,
                        IsComplete = obj.IsComplete,
                        DescriptionIndex = obj.DescriptionIndex
                    };
                    foreach (var (k, v) in obj.Values)
                        protoObj.Values[k] = v;
                    objMsg.QuestObjectives.Add(protoObj);
                }
                await liveCtx.SendAsync(objMsg, ct);
            }

            if (trackChanged)
            {
                await liveCtx.SendAsync(new SC_TRACK_MISSION_CHANGE
                {
                    MissionId = player.Mission.TrackMissionId
                }, ct);
            }
        }

        return (new GmCommandResult(true, $"Mission '{missionId}' -> {action} (state={rec.State}).{questSummary}{rewardSummary}"), true, true);
    }

    private async Task<(MissionRecord Rec, List<string> RemovedQuests, List<(string Id, long Count)> GrantedRewards)> SkipSingleMissionAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        string missionId,
        long nowSec,
        CancellationToken ct)
    {
        if (!player.Mission.Missions.TryGetValue(missionId, out var rec))
        {
            rec = new MissionRecord { MissionId = missionId };
            player.Mission.Missions[missionId] = rec;
        }

        rec.State = EndfieldConstants.MissionStateCompleted;
        rec.SucceedId = 1;
        if (rec.AcceptTime == 0)
            rec.AcceptTime = nowSec;
        rec.IsPaused = false;

        var removedQuests = player.Mission.ActiveQuests
            .Where(kv => string.Equals(kv.Value.MissionId, missionId, StringComparison.Ordinal))
            .Select(kv => kv.Key)
            .ToList();
        foreach (var qid in removedQuests)
            player.Mission.ActiveQuests.Remove(qid);

        if (string.Equals(player.Mission.TrackMissionId, missionId, StringComparison.Ordinal))
            player.Mission.TrackMissionId = "";

        var granted = new List<(string Id, long Count)>();
        if (_assets.Extracted.Missions.TryGetValue(missionId, out var mEntry) &&
            !string.IsNullOrWhiteSpace(mEntry.RewardId))
        {
            granted = await _inventory.GrantRewardByIdAsync(
                player, liveCtx, _assets, mEntry.RewardId, multiplier: 1, sendToast: liveCtx is not null, ct: ct);
        }

        return (rec, removedQuests, granted);
    }

    private string? ResolveFirstQuestId(MissionTableEntry mission)
    {
        if (mission.MainPathQuests is { Count: > 0 })
        {
            var found = mission.MainPathQuests.FirstOrDefault(q => !string.IsNullOrWhiteSpace(q) && _assets.Extracted.Quests.ContainsKey(q))
                ?? mission.MainPathQuests.FirstOrDefault(q => !string.IsNullOrWhiteSpace(q));
            if (!string.IsNullOrWhiteSpace(found))
                return found;
        }

        if (mission.QuestIds is { Count: > 0 })
        {
            var found = mission.QuestIds.FirstOrDefault(q => !string.IsNullOrWhiteSpace(q) && _assets.Extracted.Quests.ContainsKey(q))
                ?? mission.QuestIds.FirstOrDefault(q => !string.IsNullOrWhiteSpace(q));
            if (!string.IsNullOrWhiteSpace(found))
                return found;
        }

        return null;
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleFactoryAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: factory <unlockall|unlock | item <itemId> <count> [chapterId]>"), false, false);

        var sub = tokens[1].ToLowerInvariant();
        switch (sub)
        {
            case "unlockall":
            case "unlock":
            {
                var fac = player.Factory;
                var nodeSet = new HashSet<string>(fac.UnlockedTechNodes, StringComparer.Ordinal);
                foreach (var techId in _assets.Extracted.FacSttNodes.Keys)
                    nodeSet.Add(techId);
                fac.UnlockedTechNodes = nodeSet.OrderBy(x => x, StringComparer.Ordinal).ToList();

                var layerSet = new HashSet<string>(fac.UnlockedTechLayers, StringComparer.Ordinal);
                foreach (var layerId in _assets.Extracted.FacSttLayers.Keys)
                    layerSet.Add(layerId);
                fac.UnlockedTechLayers = layerSet.OrderBy(x => x, StringComparer.Ordinal).ToList();

                var unlockedFormulas = new HashSet<string>(fac.UnlockedFormulas, StringComparer.Ordinal);
                var visibleFormulas = new HashSet<string>(fac.VisibleFormulas, StringComparer.Ordinal);

                foreach (var fid in _assets.Extracted.FactoryManualCrafts.Keys)
                {
                    unlockedFormulas.Add(fid);
                    visibleFormulas.Add(fid);
                }
                foreach (var fid in _assets.Extracted.FactoryHubCrafts.Keys)
                {
                    unlockedFormulas.Add(fid);
                    visibleFormulas.Add(fid);
                }
                foreach (var fid in _assets.Extracted.FactoryMachineCrafts.Keys)
                {
                    unlockedFormulas.Add(fid);
                    visibleFormulas.Add(fid);
                }

                fac.UnlockedFormulas = unlockedFormulas.OrderBy(x => x, StringComparer.Ordinal).ToList();
                fac.VisibleFormulas = visibleFormulas.OrderBy(x => x, StringComparer.Ordinal).ToList();

                foreach (var domainId in _assets.Domains.Keys)
                {
                    player.DomainDevLevels[domainId] = _assets.GetMaxDomainDevLevel(domainId);
                }

                DefaultPlayerFactory.EnsureDefaultFactoryHubs(player, _assets, defaultPanelLevel: 3);
                DefaultPlayerFactory.UnlockAllPanelStoreGoods(player, _assets);

                await _store.SaveAsync(player, ct);

                if (liveCtx is not null)
                {
                    await LoginSyncService.SyncDomainDevAsync(liveCtx, ct);
                    await LoginSyncService.SyncFactoryAsync(liveCtx, ct);
                }

                var totalNodes = fac.Chapters.Values.Sum(c => c.Nodes.Count);
                return (new GmCommandResult(true,
                    $"Factory unlocked: {fac.UnlockedTechNodes.Count} STT nodes, {fac.UnlockedTechLayers.Count} STT layers, {fac.UnlockedFormulas.Count} formulas, {totalNodes} factory/hub nodes, max domain dev levels."),
                    true, true);
            }

            case "item":
            {
                if (tokens.Count < 4)
                    return (new GmCommandResult(false, "Usage: factory item <itemId> <count> [chapterId]"), false, false);

                var itemId = tokens[2];
                if (!int.TryParse(tokens[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var count) || count == 0)
                    return (new GmCommandResult(false, $"Invalid count '{tokens[3]}': must be a non-zero integer."), false, false);

                var chapterId = tokens.Count >= 5 && !string.IsNullOrWhiteSpace(tokens[4])
                    ? tokens[4]
                    : player.Factory.CurrentChapterId;

                var next = await _inventory.AddFactoryDepotItemAsync(player, liveCtx, chapterId, itemId, count, ct);
                return (new GmCommandResult(true,
                    $"Factory depot '{chapterId}' item '{itemId}': delta {count:+#;-#;0}, now {next}."), true, false);
            }

            default:
                return (new GmCommandResult(false, $"Unknown factory subcommand '{tokens[1]}'. Expected: unlockall, unlock, item."), false, false);
        }
    }

    private async Task<GmCommandResult> HandleGachaAsync(List<string> tokens, CancellationToken ct)
    {
        if (tokens.Count < 2)
            return new GmCommandResult(false, "Usage: gacha <reload | unlockall <true|false>>");

        var sub = tokens[1].ToLowerInvariant();
        switch (sub)
        {
            case "reload":
            {
                _assets.ReloadGachaConfig();
                var cfg = _assets.GachaConfig;
                return new GmCommandResult(true,
                    $"Reloaded GachaConfig.json: enabled={cfg.Enabled}, unlock_all_chars={cfg.UnlockAllChars}, pools={cfg.Pools.Count}.");
            }

            case "unlockall":
            {
                if (tokens.Count < 3 || !TryParseBool(tokens[2], out var flag))
                    return new GmCommandResult(false, "Usage: gacha unlockall <true|false>");

                var updated = await UpdateGachaConfigAsync(_assets, new GachaConfigPatch { UnlockAllChars = flag }, ct);
                return new GmCommandResult(true,
                    $"Updated GachaConfig.json: unlock_all_chars={updated.UnlockAllChars} (enabled={updated.Enabled}, pools={updated.Pools.Count}).");
            }

            default:
                return new GmCommandResult(false, $"Unknown gacha subcommand '{tokens[1]}'. Expected: reload, unlockall.");
        }
    }

    private async Task<GmCommandResult> HandleActivityAsync(List<string> tokens, CancellationToken ct)
    {
        if (tokens.Count < 2)
            return new GmCommandResult(false, "Usage: activity <mode <official|version_1_7|custom> | reload | enable <id> | disable <id> | auto <id>>");

        var sub = tokens[1].ToLowerInvariant();
        switch (sub)
        {
            case "mode":
            {
                if (tokens.Count < 3 || !ActivityConfigData.IsValidMode(tokens[2]))
                    return new GmCommandResult(false, "Usage: activity mode <official|version_1_7|custom>");

                var normalizedMode = ActivityConfigData.NormalizeMode(tokens[2]);
                var (updated, pushed) = await UpdateActivityConfigAsync(
                    _assets,
                    _sessions,
                    new ActivityConfigPatch { Mode = normalizedMode },
                    ct);
                return new GmCommandResult(true,
                    $"Updated ActivityConfig.json: mode={updated.Mode}, disable_checkin_popups={updated.DisableCheckinPopups}, pushed_online={pushed}.");
            }

            case "reload":
            {
                _assets.ReloadActivityConfig();
                var pushed = await PushActivitySyncToOnlineSessionsAsync(_assets, _sessions, ct);
                var cfg = _assets.ActivityConfig;
                return new GmCommandResult(true,
                    $"Reloaded ActivityConfig.json: mode={cfg.Mode}, disable_checkin_popups={cfg.DisableCheckinPopups}, force_enabled={cfg.ForceEnabledIds.Count}, force_disabled={cfg.ForceDisabledIds.Count}, pushed_online={pushed}.");
            }

            case "enable":
            {
                if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                    return new GmCommandResult(false, "Usage: activity enable <id>");

                var id = tokens[2].Trim();
                if (ActivityScheduleEvaluator.IsBlockedBrokenPrefab(id, _assets, _assets.ActivityConfig))
                    return new GmCommandResult(false, $"Cannot enable '{id}': hard-blocked due to missing client prefab (broken_prefab).");

                var cur = _assets.ActivityConfig;
                var forceEnabled = ActivityConfigData.NormalizeIdList(cur.ForceEnabledIds.Append(id));
                var forceDisabled = cur.ForceDisabledIds.Where(x => !string.Equals(x, id, StringComparison.Ordinal)).ToList();
                var (updated, pushed) = await UpdateActivityConfigAsync(
                    _assets,
                    _sessions,
                    new ActivityConfigPatch { ForceEnabledIds = forceEnabled, ForceDisabledIds = forceDisabled },
                    ct);
                return new GmCommandResult(true,
                    $"Force-enabled activity '{id}' (mode={updated.Mode}, force_enabled={updated.ForceEnabledIds.Count}, pushed_online={pushed}).");
            }

            case "disable":
            {
                if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                    return new GmCommandResult(false, "Usage: activity disable <id>");

                var id = tokens[2].Trim();
                var cur = _assets.ActivityConfig;
                var forceDisabled = ActivityConfigData.NormalizeIdList(cur.ForceDisabledIds.Append(id));
                var forceEnabled = cur.ForceEnabledIds.Where(x => !string.Equals(x, id, StringComparison.Ordinal)).ToList();
                var (updated, pushed) = await UpdateActivityConfigAsync(
                    _assets,
                    _sessions,
                    new ActivityConfigPatch { ForceEnabledIds = forceEnabled, ForceDisabledIds = forceDisabled },
                    ct);
                return new GmCommandResult(true,
                    $"Force-disabled activity '{id}' (mode={updated.Mode}, force_disabled={updated.ForceDisabledIds.Count}, pushed_online={pushed}).");
            }

            case "auto":
            {
                if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                    return new GmCommandResult(false, "Usage: activity auto <id>");

                var id = tokens[2].Trim();
                var cur = _assets.ActivityConfig;
                var forceEnabled = cur.ForceEnabledIds.Where(x => !string.Equals(x, id, StringComparison.Ordinal)).ToList();
                var forceDisabled = cur.ForceDisabledIds.Where(x => !string.Equals(x, id, StringComparison.Ordinal)).ToList();
                var (updated, pushed) = await UpdateActivityConfigAsync(
                    _assets,
                    _sessions,
                    new ActivityConfigPatch { ForceEnabledIds = forceEnabled, ForceDisabledIds = forceDisabled },
                    ct);
                return new GmCommandResult(true,
                    $"Reset activity '{id}' override to auto (mode={updated.Mode}, pushed_online={pushed}).");
            }

            default:
                return new GmCommandResult(false, $"Unknown activity subcommand '{tokens[1]}'. Expected: mode, reload, enable, disable, auto.");
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleBookmarkAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: bookmark <add <name> | tp <name> | del <name> | list>"), false, false);

        var sandbox = player.Sandbox ??= new PlayerSandboxData();
        sandbox.Bookmarks ??= [];
        var sub = tokens[1].ToLowerInvariant();

        switch (sub)
        {
            case "add":
            {
                if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                    return (new GmCommandResult(false, "Usage: bookmark add <name>"), false, false);

                var name = tokens[2].Trim();
                var levelId = player.Scene.LevelId;
                var sceneId = _assets.LevelsByNumId.TryGetValue(levelId, out var lvCfg) ? lvCfg.Id : "";
                var pos = player.Scene.Position;
                var x = pos.Length > 0 ? pos[0] : 0f;
                var y = pos.Length > 1 ? pos[1] : 0f;
                var z = pos.Length > 2 ? pos[2] : 0f;
                var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                var existing = sandbox.Bookmarks.FirstOrDefault(b =>
                    string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    existing.Name = name;
                    existing.LevelId = levelId;
                    existing.SceneId = sceneId;
                    existing.X = x;
                    existing.Y = y;
                    existing.Z = z;
                    existing.CreatedTs = nowSec;
                }
                else
                {
                    sandbox.Bookmarks.Add(new SceneBookmarkRecord
                    {
                        Name = name,
                        LevelId = levelId,
                        SceneId = sceneId,
                        X = x,
                        Y = y,
                        Z = z,
                        CreatedTs = nowSec
                    });
                }

                await _store.SaveAsync(player, ct);
                var lvLabel = string.IsNullOrEmpty(sceneId) ? $"#{levelId}" : $"{sceneId} (#{levelId})";
                return (new GmCommandResult(true,
                    $"Saved bookmark '{name}' at {lvLabel} ({x:F2}, {y:F2}, {z:F2})."), true, true);
            }

            case "tp":
            {
                if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                    return (new GmCommandResult(false, "Usage: bookmark tp <name>"), false, false);

                var name = tokens[2].Trim();
                var bm = sandbox.Bookmarks.FirstOrDefault(b =>
                    string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
                if (bm is null)
                    return (new GmCommandResult(false, $"Bookmark '{name}' not found."), false, false);

                var (ok, message, _) = await TeleportPlayerCoreAsync(
                    player,
                    liveCtx,
                    tpPosId: null,
                    levelNumId: bm.LevelId > 0 ? bm.LevelId : null,
                    levelStrId: string.IsNullOrWhiteSpace(bm.SceneId) ? null : bm.SceneId,
                    x: bm.X,
                    y: bm.Y,
                    z: bm.Z,
                    ct: ct);

                return (new GmCommandResult(ok, ok ? $"Bookmark '{bm.Name}': {message}" : message), ok, ok);
            }

            case "del":
            case "delete":
            case "rm":
            {
                if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
                    return (new GmCommandResult(false, "Usage: bookmark del <name>"), false, false);

                var name = tokens[2].Trim();
                var removed = sandbox.Bookmarks.RemoveAll(b =>
                    string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
                if (removed == 0)
                    return (new GmCommandResult(false, $"Bookmark '{name}' not found."), false, false);

                await _store.SaveAsync(player, ct);
                return (new GmCommandResult(true, $"Deleted bookmark '{name}'."), true, true);
            }

            case "list":
            {
                if (sandbox.Bookmarks.Count == 0)
                    return (new GmCommandResult(true, "No saved bookmarks."), false, false);

                var sb = new StringBuilder();
                sb.AppendLine($"Saved bookmarks ({sandbox.Bookmarks.Count}):");
                foreach (var bm in sandbox.Bookmarks)
                {
                    var lvLabel = string.IsNullOrEmpty(bm.SceneId)
                        ? $"#{bm.LevelId}"
                        : $"{bm.SceneId} (#{bm.LevelId})";
                    sb.AppendLine($"  - {bm.Name}: {lvLabel} @ ({bm.X:F2}, {bm.Y:F2}, {bm.Z:F2})");
                }
                return (new GmCommandResult(true, sb.ToString().TrimEnd()), false, false);
            }

            default:
                return (new GmCommandResult(false, $"Unknown bookmark subcommand '{tokens[1]}'. Expected: add, tp, del, list."), false, false);
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleSandboxAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: sandbox <mult <0.1..100> | monsterlv <0..90> | status>"), false, false);

        var sandbox = player.Sandbox ??= new PlayerSandboxData();
        var sub = tokens[1].ToLowerInvariant();

        switch (sub)
        {
            case "mult":
            {
                if (tokens.Count < 3)
                    return (new GmCommandResult(false, "Usage: sandbox mult <0.1..100>"), false, false);

                if (!double.TryParse(tokens[2], NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var rawMult) ||
                    !double.IsFinite(rawMult))
                {
                    return (new GmCommandResult(false, $"Invalid multiplier '{tokens[2]}': expected number in 0.1..100."), false, false);
                }

                var mult = Math.Clamp(rawMult, 0.1, 100.0);
                sandbox.CharStatMultiplier = mult;

                await _store.SaveAsync(player, ct);
                if (liveCtx is not null)
                    await _sceneService.SyncSelfSceneAsync(liveCtx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);

                return (new GmCommandResult(true,
                    $"Sandbox character stat multiplier set to {mult:0.##}x (MaxHp/Atk/Def)."), true, true);
            }

            case "monsterlv":
            {
                if (tokens.Count < 3)
                    return (new GmCommandResult(false, "Usage: sandbox monsterlv <0..90> (0 = auto/WorldLevel)"), false, false);

                if (!int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawLv))
                    return (new GmCommandResult(false, $"Invalid monster level '{tokens[2]}': expected integer 0..90."), false, false);

                var lv = Math.Clamp(rawLv, 0, 90);
                sandbox.MonsterLevelOverride = lv;

                await _store.SaveAsync(player, ct);
                if (liveCtx is not null)
                    await _sceneService.RefreshVisibleObjectsAsync(liveCtx, ct);

                var desc = lv == 0 ? "auto (WorldLevel)" : $"Lv {lv}";
                return (new GmCommandResult(true, $"Sandbox monster level override set to {desc}."), true, true);
            }

            case "status":
            {
                var mult = Math.Clamp(sandbox.CharStatMultiplier <= 0 ? 1.0 : sandbox.CharStatMultiplier, 0.1, 100.0);
                var mlvDesc = sandbox.MonsterLevelOverride > 0
                    ? $"Lv {sandbox.MonsterLevelOverride}"
                    : "auto (WorldLevel)";
                var bmCount = sandbox.Bookmarks?.Count ?? 0;
                return (new GmCommandResult(true,
                    $"Sandbox: CharStatMultiplier={mult:0.##}x, MonsterLevelOverride={mlvDesc}, Bookmarks={bmCount}."),
                    false, false);
            }

            default:
                return (new GmCommandResult(false, $"Unknown sandbox subcommand '{tokens[1]}'. Expected: mult, monsterlv, status."), false, false);
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleBattleAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: battle <revive | clearmonsters [maxCount]>"), false, false);

        var sub = tokens[1].ToLowerInvariant();
        switch (sub)
        {
            case "revive":
            {
                foreach (var ch in player.CharBag.Chars)
                {
                    var (maxHp, maxSp) = _assets.CharNumToStr.TryGetValue(ch.TemplateId, out var strId)
                        ? ComputeCharStats(_assets, strId, ch.Level)
                        : (100.0, 100.0f);
                    ch.IsDead = false;
                    ch.Hp = maxHp > 0.0 ? maxHp : 100.0;
                    ch.UltimateSp = maxSp > 0.0f ? maxSp : 100.0f;
                }

                await _store.SaveAsync(player, ct);

                if (liveCtx is not null)
                {
                    _sceneService.RespawnCharTeam(liveCtx);

                    var teamIdx = player.CharBag.CurrTeamIndex;
                    if (teamIdx >= 0 && teamIdx < player.CharBag.Teams.Count)
                    {
                        var team = player.CharBag.Teams[teamIdx];
                        foreach (var objId in team.CharObjIds)
                        {
                            var ch = player.CharBag.FindByObjId(objId);
                            if (ch is null) continue;
                            await liveCtx.SendAsync(new SC_CHAR_SYNC_STATUS
                            {
                                Objid = ch.ObjId,
                                IsDead = ch.IsDead,
                                BattleInfo = new BATTLE_INFO
                                {
                                    Hp = ch.Hp,
                                    Ultimatesp = ch.UltimateSp
                                }
                            }, ct);
                        }
                    }

                    await _sceneService.SyncSelfSceneAsync(liveCtx, SELF_INFO_REASON_TYPE.SlrReviveDead, ct);
                }

                return (new GmCommandResult(true,
                    $"Revived and restored HP/SP for {player.CharBag.Chars.Count} character(s)."), true, true);
            }

            case "clearmonsters":
            {
                var maxCount = 50;
                if (tokens.Count >= 3)
                {
                    if (!int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out maxCount))
                        return (new GmCommandResult(false, $"Invalid maxCount '{tokens[2]}': expected integer 1..200."), false, false);
                    maxCount = Math.Clamp(maxCount, 1, 200);
                }

                if (!_assets.EnemiesByLevelId.TryGetValue(player.Scene.LevelId, out var enemies) || enemies.Count == 0)
                {
                    return (new GmCommandResult(true, $"No monsters found in current level (#{player.Scene.LevelId})."), false, false);
                }

                var clearedCount = Math.Min(enemies.Count, maxCount);
                var worldLv = Math.Max(1, player.Adventure.WorldLevel);
                var totalGold = 50L * worldLv * clearedCount;
                var totalAdvExp = 20L * clearedCount;

                player.Dungeon.TotalEnemyKills += clearedCount;
                await _inventory.AddMoneyAsync(player, liveCtx, "item_gold", totalGold, ct);
                await _inventory.AddAdventureExpAsync(player, liveCtx, _assets, totalAdvExp, ct);
                await _store.SaveAsync(player, ct);

                if (liveCtx is not null)
                {
                    var leave = new SC_OBJECT_LEAVE_VIEW();
                    for (var i = 0; i < clearedCount; i++)
                    {
                        leave.ObjList.Add(new LEAVE_OBJECT_INFO
                        {
                            ObjType = 3,
                            ObjId = enemies[i].EntityId
                        });
                    }
                    await liveCtx.SendAsync(leave, ct);
                }

                return (new GmCommandResult(true,
                    $"Cleared {clearedCount} monster(s) in level #{player.Scene.LevelId} (+{totalGold} gold, +{totalAdvExp} adv EXP, totalKills={player.Dungeon.TotalEnemyKills})."),
                    true, true);
            }

            default:
                return (new GmCommandResult(false, $"Unknown battle subcommand '{tokens[1]}'. Expected: revive, clearmonsters."), false, false);
        }
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleDungeonAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2)
            return (new GmCommandResult(false, "Usage: dungeon clear <dungeonId>"), false, false);

        var sub = tokens[1].ToLowerInvariant();
        if (sub != "clear")
            return (new GmCommandResult(false, $"Unknown dungeon subcommand '{tokens[1]}'. Expected: clear."), false, false);

        if (tokens.Count < 3 || string.IsNullOrWhiteSpace(tokens[2]))
            return (new GmCommandResult(false, "Usage: dungeon clear <dungeonId>"), false, false);

        var dungeonId = tokens[2];
        if (!_assets.Extracted.Dungeons.TryGetValue(dungeonId, out var cfg))
            return (new GmCommandResult(false, $"Unknown dungeon '{dungeonId}'."), false, false);

        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!player.Dungeon.Records.TryGetValue(dungeonId, out var rec))
        {
            rec = new DungeonClearRecord { DungeonId = dungeonId };
            player.Dungeon.Records[dungeonId] = rec;
        }

        rec.IsPass = true;
        rec.ClearCount++;
        const int defaultGmClearMs = 30_000;
        if (rec.BestPassTime <= 0 || defaultGmClearMs < rec.BestPassTime)
        {
            rec.BestPassTime = defaultGmClearMs;
            rec.BestPassTs = nowSec;
        }
        rec.LastEnterTs = nowSec;

        var grantedAll = new List<(string Id, long Count)>();
        if (!rec.OnceRewardGot && !string.IsNullOrEmpty(cfg.FirstPassRewardId))
        {
            rec.OnceRewardGot = true;
            SceneScriptsAndDungeonExtrasHandlers.AddDungeonRewardedId(
                rec,
                SceneScriptsAndDungeonExtrasHandlers.DungeonRewardTypeFirstPass);
            var firstGranted = await _inventory.GrantRewardByIdAsync(
                player,
                liveCtx,
                _assets,
                cfg.FirstPassRewardId,
                multiplier: 1,
                sendToast: true,
                ct: ct,
                rewardSourceType: SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonFirstPass);
            grantedAll.AddRange(firstGranted);
        }

        if (!string.IsNullOrEmpty(cfg.RewardId))
        {
            var mainGranted = await _inventory.GrantRewardByIdAsync(
                player,
                liveCtx,
                _assets,
                cfg.RewardId,
                multiplier: 1,
                sendToast: true,
                ct: ct,
                rewardSourceType: SceneScriptsAndDungeonExtrasHandlers.RewardSourceDungeonMainReward);
            grantedAll.AddRange(mainGranted);
        }

        await _store.SaveAsync(player, ct);

        if (liveCtx is not null)
        {
            var gmSync = new SC_GAME_MECHANICS_SYNC();
            foreach (var r in player.Dungeon.Records.Values)
            {
                gmSync.GameRecords.Add(SceneScriptsAndDungeonExtrasHandlers.BuildGameMechanicsRecord(r));
            }
            await liveCtx.SendAsync(gmSync, ct);
        }

        var rewardSummary = grantedAll.Count > 0
            ? " Rewards: " + string.Join(", ", grantedAll.Select(g => $"{g.Id}x{g.Count}"))
            : "";
        return (new GmCommandResult(true,
            $"Cleared dungeon '{dungeonId}' (clears={rec.ClearCount}, bestTime={rec.BestPassTime / 1000.0:0.#}s, onceRewardGot={rec.OnceRewardGot}).{rewardSummary}"),
            true, true);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleDoodadAsync(
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2 || !string.Equals(tokens[1], "refill", StringComparison.OrdinalIgnoreCase))
            return (new GmCommandResult(false, "Usage: doodad refill"), false, false);

        var count = _assets.Extracted.DoodadGroups.Values.Sum(v => v?.Count ?? 0);
        if (liveCtx is not null)
        {
            await LoginSyncService.SyncDoodadGroupsAsync(liveCtx, ct, asModify: true);
            return (new GmCommandResult(true, $"Refilled {count} doodad group(s) and pushed live sync."), false, false);
        }

        return (new GmCommandResult(true, $"Doodad refill ready ({count} doodad group(s); player is offline, full sync applies on login)."), false, false);
    }

    private async Task<(GmCommandResult Result, bool Mutated, bool AlreadySaved)> HandleSupplyAsync(
        PlayerSaveData player,
        PlayerSessionContext? liveCtx,
        List<string> tokens,
        CancellationToken ct)
    {
        if (tokens.Count < 2 || !string.Equals(tokens[1], "all", StringComparison.OrdinalIgnoreCase))
            return (new GmCommandResult(false, "Usage: supply all"), false, false);

        var currenciesTopped = 0;
        foreach (var currencyId in SupplyCoreCurrencies)
        {
            var cur = player.Wallet.TryGetValue(currencyId, out var amt) ? amt : 0L;
            if (cur < 999_999L)
            {
                player.Wallet[currencyId] = 999_999L;
                currenciesTopped++;
            }
        }

        var depot4 = player.ItemBag.GetOrAddDepot(InventoryService.DefaultStackableDepotType);
        var expItemCount = 0;
        foreach (var expId in _assets.Extracted.CharExpItems.Keys)
        {
            var cur = depot4.TryGetValue(expId, out var c) ? c : 0;
            depot4[expId] = Math.Min(999_999, cur + 999);
            expItemCount++;
        }

        foreach (var wpnExpId in _assets.Extracted.WeaponExpItemsById.Keys)
        {
            var cur = depot4.TryGetValue(wpnExpId, out var c) ? c : 0;
            depot4[wpnExpId] = Math.Min(999_999, cur + 999);
            expItemCount++;
        }

        var apItemCount = 0;
        foreach (var apId in _assets.Extracted.RecoverApItems.Keys)
        {
            var cur = depot4.TryGetValue(apId, out var c) ? c : 0;
            depot4[apId] = Math.Min(99, cur + 99);
            apItemCount++;
        }

        const int maxFactoryItems = 50;
        const int manualCraftQuota = 35;
        var factoryItems = new List<string>(maxFactoryItems);
        var seenFactory = new HashSet<string>(StringComparer.Ordinal);

        // First collect basic crafting ingredients from FactoryManualCrafts
        foreach (var formula in _assets.Extracted.FactoryManualCrafts.Values.OrderBy(f => f.Id, StringComparer.Ordinal))
        {
            if (formula.Ingredients is null) continue;
            foreach (var ing in formula.Ingredients)
            {
                if (string.IsNullOrWhiteSpace(ing.Id)) continue;
                if (seenFactory.Add(ing.Id))
                {
                    factoryItems.Add(ing.Id);
                    if (factoryItems.Count >= manualCraftQuota) break;
                }
            }
            if (factoryItems.Count >= manualCraftQuota) break;
        }

        // Next include factory building items from FactoryHubCrafts outcomes (item_port_*)
        if (factoryItems.Count < maxFactoryItems)
        {
            foreach (var formula in _assets.Extracted.FactoryHubCrafts.Values.OrderBy(f => f.Id, StringComparer.Ordinal))
            {
                if (formula.Outcomes is null) continue;
                foreach (var outcome in formula.Outcomes)
                {
                    if (string.IsNullOrWhiteSpace(outcome.Id)) continue;
                    if (seenFactory.Add(outcome.Id))
                    {
                        factoryItems.Add(outcome.Id);
                        if (factoryItems.Count >= maxFactoryItems) break;
                    }
                }
                if (factoryItems.Count >= maxFactoryItems) break;
            }
        }

        // Fill any remaining slots up to 50 from remaining FactoryManualCrafts ingredients or FactoryBuildings
        if (factoryItems.Count < maxFactoryItems)
        {
            foreach (var formula in _assets.Extracted.FactoryManualCrafts.Values.OrderBy(f => f.Id, StringComparer.Ordinal))
            {
                if (formula.Ingredients is null) continue;
                foreach (var ing in formula.Ingredients)
                {
                    if (string.IsNullOrWhiteSpace(ing.Id)) continue;
                    if (seenFactory.Add(ing.Id))
                    {
                        factoryItems.Add(ing.Id);
                        if (factoryItems.Count >= maxFactoryItems) break;
                    }
                }
                if (factoryItems.Count >= maxFactoryItems) break;
            }
        }

        if (factoryItems.Count < maxFactoryItems)
        {
            foreach (var bldId in _assets.Extracted.FactoryBuildings.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var candidate = $"item_port_{bldId}";
                var itemId = _assets.ItemStrToNum.ContainsKey(candidate) || _assets.Extracted.Items.ContainsKey(candidate)
                    ? candidate
                    : bldId;
                if (seenFactory.Add(itemId))
                {
                    factoryItems.Add(itemId);
                    if (factoryItems.Count >= maxFactoryItems) break;
                }
            }
        }

        var facDepot1 = player.ItemBag.GetOrAddFactoryDepot("domain_1");
        var facDepot2 = player.ItemBag.GetOrAddFactoryDepot("domain_2");
        foreach (var itemId in factoryItems)
        {
            facDepot1[itemId] = Math.Min(999_999, (facDepot1.TryGetValue(itemId, out var c1) ? c1 : 0) + 999);
            facDepot2[itemId] = Math.Min(999_999, (facDepot2.TryGetValue(itemId, out var c2) ? c2 : 0) + 999);
        }

        await _store.SaveAsync(player, ct);

        if (liveCtx is not null)
        {
            await LoginSyncService.SyncItemBagScopesAsync(liveCtx, ct);
            await LoginSyncService.SyncWalletAsync(liveCtx, ct);
        }

        return (new GmCommandResult(true,
            $"Supplied UID {player.Uid}: topped {currenciesTopped}/{SupplyCoreCurrencies.Length} core currencies to >=999,999, added {expItemCount} EXP item types (+999) and {apItemCount} AP recovery item types (capped 99) to Depot[4], and added {factoryItems.Count} factory item(s) (+999) to domain_1 & domain_2."),
            true, true);
    }

    private List<CharRecord> ResolveCharacters(PlayerSaveData player, string selector)
    {
        if (string.Equals(selector, "all", StringComparison.OrdinalIgnoreCase))
            return player.CharBag.Chars;

        if (_assets.CharStrToNum.TryGetValue(selector, out var tmplNum))
        {
            var byStr = player.CharBag.FindByTemplateId(tmplNum);
            return byStr is not null ? [byStr] : [];
        }

        if (ulong.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            var byObj = player.CharBag.FindByObjId(id);
            if (byObj is not null)
                return [byObj];

            if (id <= int.MaxValue)
            {
                var byNum = player.CharBag.FindByTemplateId((int)id);
                if (byNum is not null)
                    return [byNum];
            }
        }

        return [];
    }

    private void ApplyCharLevel(CharRecord ch, string charTemplateId, int level)
    {
        level = Math.Clamp(level, 1, 90);
        ch.Level = level;
        ch.Exp = 0;

        var minBreak = _assets.BreakStageForLevel((uint)level);
        if (ch.Talents.CharBreak < minBreak)
        {
            ch.Talents.CharBreak = minBreak;
            ch.Talents.Attr = Math.Max(ch.Talents.Attr, minBreak);
            ch.Talents.PassiveSkill = Math.Max(ch.Talents.PassiveSkill, minBreak);
            ch.Talents.FactorySkill = Math.Max(ch.Talents.FactorySkill, minBreak);
            ch.LatestBreakNode = "";
        }

        if (!string.IsNullOrEmpty(charTemplateId))
        {
            var (hp, sp) = ComputeCharStats(_assets, charTemplateId, level);
            ch.Hp = hp;
            ch.UltimateSp = sp;
        }
    }

    private void MaximizeCharacter(CharRecord ch)
    {
        ch.Level = 90;
        ch.Exp = 0;
        ch.IsDead = false;
        ch.PotentialLevel = 5;
        ch.Talents.CharBreak = 4;
        ch.Talents.Attr = 4;
        ch.Talents.PassiveSkill = 4;
        ch.Talents.FactorySkill = 4;
        ch.LatestBreakNode = "";

        if (_assets.CharNumToStr.TryGetValue(ch.TemplateId, out var strId))
        {
            var (hp, sp) = ComputeCharStats(_assets, strId, 90);
            ch.Hp = hp;
            ch.UltimateSp = sp;

            if (_assets.CharSkillMap.TryGetValue(strId, out var skills))
            {
                foreach (var s in skills.AllSkills)
                    ch.SkillLevels[s] = 12;
            }
        }
        else
        {
            foreach (var key in ch.SkillLevels.Keys.ToList())
                ch.SkillLevels[key] = 12;
        }
    }

    private string BuildStatusText(PlayerSaveData player, bool online)
    {
        var levelStr = _assets.LevelsByNumId.TryGetValue(player.Scene.LevelId, out var lvCfg)
            ? lvCfg.Id
            : player.Scene.LevelId.ToString(CultureInfo.InvariantCulture);

        var pos = player.Scene.Position;
        var posStr = pos.Length >= 3 ? $"({pos[0]:F1}, {pos[1]:F1}, {pos[2]:F1})" : "(0, 0, 0)";
        var diamond = _inventory.GetMoney(player, "item_diamond");
        var gold = _inventory.GetMoney(player, "item_gold");
        var completedMissions = player.Mission.Missions.Values.Count(m => m.State == EndfieldConstants.MissionStateCompleted);
        var activeMissions = player.Mission.Missions.Values.Count(m => m.State == 2);
        var factoryNodes = player.Factory.Chapters.Values.Sum(c => c.Nodes.Count);
        var sandbox = player.Sandbox ??= new PlayerSandboxData();
        var statMult = Math.Clamp(sandbox.CharStatMultiplier <= 0 ? 1.0 : sandbox.CharStatMultiplier, 0.1, 100.0);
        var monsterLvStr = sandbox.MonsterLevelOverride > 0
            ? $"Lv {sandbox.MonsterLevelOverride}"
            : "auto";
        var bookmarkCount = sandbox.Bookmarks?.Count ?? 0;

        var sb = new StringBuilder();
        sb.AppendLine($"UID: {player.Uid} ({(online ? "ONLINE" : "OFFLINE")}) | Role: {player.Base.RoleName} | Preset: {player.Preset}");
        sb.AppendLine($"AdventureLv: {player.Adventure.Level} (EXP {player.Adventure.Exp}) | WorldLv: {player.Adventure.WorldLevel}/{player.Adventure.UnlockWorldLevel} | Stamina: {player.Adventure.CurStamina}/{player.Adventure.MaxStamina}");
        sb.AppendLine($"Scene: {levelStr} (#{player.Scene.LevelId}) @ {posStr}");
        sb.AppendLine($"Roster: {player.CharBag.Chars.Count} chars, {player.ItemBag.Weapons.Count} weapons, activeTeam={player.CharBag.CurrTeamIndex}");
        sb.AppendLine($"Wallet: diamond={diamond}, gold={gold} ({player.Wallet.Count} currencies)");
        sb.AppendLine($"Progress: {completedMissions}/{player.Mission.Missions.Count} completed, ActiveMissions={activeMissions} ({player.Mission.ActiveQuests.Count} quests, track='{player.Mission.TrackMissionId}')");
        sb.AppendLine($"Factory: FactoryNodes={factoryNodes}, {player.Factory.UnlockedTechNodes.Count} STT nodes, {player.Factory.UnlockedTechLayers.Count} layers, {player.Factory.UnlockedFormulas.Count} formulas");
        sb.AppendLine($"Sandbox: StatMult={statMult:0.##}x, MonsterLv={monsterLvStr}, Bookmarks={bookmarkCount}");
        return sb.ToString().TrimEnd();
    }

    private static string BuildHelpText() => """
        Available GM Commands (leading '/' optional):
          help                                       Show this command reference
          status                                     Show player & progression summary
          give <itemId> [count]                      Grant item, currency, weapon, char, or adv exp (alias: item)
          money <moneyId> <amount|+delta|-delta>     Set or adjust wallet currency
          char add <charId> [level] [potential]      Add character (Lv 1..90, Pot 0..5)
          char max <charId|all>                      Max character(s) to Lv 90 / Break 4 / Pot 5 / Skills 12
          char lv <charId|all> <1..90>               Set character level
          char pot <charId|all> <0..5>               Set character potential
          char break <charId|all> <0..4>             Set character break stage
          char skill <charId|all> <1..12>            Set all skill levels on character
          weapon add <weaponId> [lv] [break] [ref]   Add weapon instance
          weapon max <instId|all>                    Max weapon(s) to Lv 90 / Break 4 / Refine 5
          equip <equipId>                            Grant equipment instance to bag
          gem <gemId>                                Grant weapon gem instance to bag
          mail <title> [itemId] [count]              Send in-game mail with optional attachment
          unhandled                                  Show top unhandled CS packet summary
          tp <tpPosId|levelStr|levelNum> [x y z]     Teleport to point/level (or 'tp x y z' in current level)
          bookmark <add|tp|del> <name>               Save, teleport to, or delete a scene position bookmark
          bookmark list                              List all saved scene bookmarks
          sandbox mult <0.1..100>                    Set character combat stat multiplier (MaxHp/Atk/Def)
          sandbox monsterlv <0..90>                  Override spawned monster level (0 = auto/WorldLevel)
          sandbox status                             Show current sandbox multipliers, monster level & bookmarks
          battle revive                              Revive & restore full HP/SP for all characters
          battle clearmonsters [maxCount]            Clear monsters in current scene (1..200, default 50) & grant drops
          dungeon clear <dungeonId>                  Mark dungeon cleared, grant first-pass/clear rewards & sync
          doodad refill                              Refill all world doodad/gatherable groups (live sync)
          supply all                                 Top up currencies, EXP/AP items & factory depot materials
          stamina <amount|+delta|-delta>             Set or adjust stamina
          advexp <amount>                            Add adventure EXP
          advlv <1..60>                              Set adventure level directly (updates stamina & world level unlock)
          worldlv <1..7>                             Set world level directly (pushes live adventure & doodad sync)
          preset <endgame|story>                     Apply full endgame (Lv60/WL7/all unlock) or story progression preset
          unlock all                                 Unlock all systems, mist regions, domain dev, factory hubs & mainline
          mission <accept|complete|reset> <id>       Update mission state (accept seeds first quest; complete grants reward)
          mission skip <missionId>                   Force-complete a mission, clear its quests, grant reward & sync
          mission completecurrent                    Complete tracked active mission (or all active missions) & sync
          mission track <missionId|clear>            Set or clear tracked mission
          mission mainline                           Complete all mainline prerequisites & seed 3 active endgame missions
          factory unlockall | factory unlock         Unlock all STT tech/layers/formulas, max domain dev & default hubs
          factory item <itemId> <count> [chapterId]  Add/remove item in factory depot
          gacha reload                               Hot-reload GachaConfig.json
          gacha unlockall <true|false>               Toggle unlock_all_chars in GachaConfig.json
          activity mode <official|version_1_7|custom> Set activity schedule mode & sync online players
          activity reload                            Hot-reload ActivityConfig.json & sync online players
          activity enable <id>                       Force-enable an activity ID (except broken prefabs)
          activity disable <id>                      Force-disable an activity ID
          activity auto <id>                         Clear force enable/disable override for an activity ID
        """;

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(input))
            return tokens;

        var sb = new StringBuilder();
        var quote = '\0';

        foreach (var ch in input)
        {
            if (quote != '\0')
            {
                if (ch == quote)
                {
                    quote = '\0';
                }
                else
                {
                    sb.Append(ch);
                }
            }
            else if (ch is '"' or '\'')
            {
                quote = ch;
            }
            else if (char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else
            {
                sb.Append(ch);
            }
        }

        if (sb.Length > 0)
            tokens.Add(sb.ToString());

        return tokens;
    }

    private static bool TryParseFloat(string s, out float value) =>
        float.TryParse(s, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private static bool TryParseBool(string s, out bool value)
    {
        switch (s.ToLowerInvariant())
        {
            case "true":
            case "1":
            case "yes":
            case "on":
                value = true;
                return true;
            case "false":
            case "0":
            case "no":
            case "off":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }
}
