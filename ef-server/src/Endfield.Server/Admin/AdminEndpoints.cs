using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;

namespace Endfield.Server.Admin;

public sealed class GmCommandRequest
{
    [JsonPropertyName("command")] public string Command { get; set; } = "";
}

public static class AdminEndpoints
{
    private static readonly JsonSerializerOptions ReadJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions PrettyJsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions SaveJsonOpts = new()
    {
        WriteIndented = true
    };

    public static void MapAdminEndpoints(this WebApplication app, ServerOptions options)
    {
        if (!options.EnableAdminConsole || string.IsNullOrWhiteSpace(options.AdminAddr))
            return;

        var (_, adminPort) = options.ParseAdminEndpoint();
        var (_, confPort) = options.ParseConfEndpoint();

        var admin = app.MapGroup("").AddEndpointFilter(async (ctx, next) =>
        {
            if (adminPort != confPort)
            {
                var localPort = ctx.HttpContext.Connection.LocalPort;
                if (adminPort > 0 && localPort != adminPort)
                    return Results.NotFound();
                if (adminPort == 0 && confPort > 0 && localPort == confPort)
                    return Results.NotFound();
            }

            return await next(ctx);
        });

        admin.MapGet("/", () => Results.Content(AdminConsoleHtml.PageHtml, "text/html; charset=utf-8"));
        admin.MapGet("/admin", () => Results.Content(AdminConsoleHtml.PageHtml, "text/html; charset=utf-8"));

        admin.MapGet("/api/admin/status", async (
            HttpContext http,
            AssetManager assets,
            SessionRegistry sessions,
            IPlayerStore store,
            CancellationToken ct) =>
        {
            var tcpServer = http.RequestServices.GetService<GameTcpServer>();
            var savedUids = await store.ListUidsAsync(ct);
            var onlineUids = sessions.OnlineUids.OrderBy(x => x, StringComparer.Ordinal).ToList();
            var gacha = assets.GachaConfig;
            var cv = assets.ClientVersion;

            return Results.Json(new
            {
                serverName = options.ServerName,
                version = options.ResolveClientVersion(cv),
                resVersion = cv.EffectiveResVersion,
                region = cv.Region,
                ports = new
                {
                    conf = options.ConfAddr,
                    game = options.GameAddr,
                    gameListeningPort = tcpServer?.ListeningPort ?? 0,
                    admin = options.AdminAddr
                },
                onlineUids,
                onlineCount = onlineUids.Count,
                savedPlayerCount = savedUids.Count,
                tables = new
                {
                    characters = assets.CharSkillMap.Count,
                    charactersTotal = assets.Characters.Count,
                    weapons = assets.Weapons.Count,
                    items = assets.Extracted.Items.Count,
                    shops = assets.Extracted.Shops.Count,
                    shopGoods = assets.Extracted.ShopGoods.Count,
                    missions = assets.Extracted.Missions.Count,
                    quests = assets.Extracted.Quests.Count,
                    dungeons = assets.Extracted.Dungeons.Count,
                    factoryBuildings = assets.Extracted.FactoryBuildings.Count,
                    facSttNodes = assets.Extracted.FacSttNodes.Count,
                    facSttLayers = assets.Extracted.FacSttLayers.Count,
                    levels = assets.LevelsByNumId.Count,
                    teleportPoints = assets.TeleportValidations.Count,
                    gachaPools = gacha.Pools.Count,
                    gachaCharPools = gacha.Pools.Count(p => p.GachaType == 0),
                    gachaWeaponPools = gacha.Pools.Count(p => p.GachaType == 1),
                    extractedLoaded = assets.Extracted.IsLoaded
                },
                gachaConfig = new
                {
                    enabled = gacha.Enabled,
                    unlock_all_chars = gacha.UnlockAllChars,
                    starter_char_ids = gacha.StarterCharIds,
                    char_rates = gacha.CharRates,
                    weapon_rates = gacha.WeaponRates,
                    pool_count = gacha.Pools.Count
                }
            }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/catalog", (HttpRequest req, AssetManager assets) =>
        {
            var query = req.Query["q"].ToString().Trim();
            var limit = 100;
            if (int.TryParse(req.Query["limit"].ToString(), out var parsedLimit))
                limit = Math.Clamp(parsedLimit, 1, 500);

            bool Matches(params string?[] fields)
            {
                if (string.IsNullOrEmpty(query))
                    return true;
                foreach (var f in fields)
                {
                    if (!string.IsNullOrEmpty(f) && f.Contains(query, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }

            var characters = assets.CharSkillMap.Keys
                .OrderBy(id => id, StringComparer.Ordinal)
                .Where(id => Matches(id))
                .Select(id =>
                {
                    assets.Characters.TryGetValue(id, out var data);
                    assets.CharStrToNum.TryGetValue(id, out var numId);
                    var defWpnNum = assets.ResolveDefaultWeaponTemplateId(id);
                    assets.ItemNumToStr.TryGetValue(defWpnNum, out var defWpnStr);
                    return new
                    {
                        id,
                        numId,
                        rarity = data?.Rarity ?? 0,
                        weaponType = data?.WeaponType ?? 0,
                        profession = data?.Profession ?? 0,
                        defaultWeaponId = defWpnStr ?? ""
                    };
                })
                .ToList();

            var weapons = assets.Weapons.Values
                .OrderBy(w => w.WeaponId, StringComparer.Ordinal)
                .Where(w => Matches(w.WeaponId, w.EngName))
                .Select(w =>
                {
                    assets.ItemStrToNum.TryGetValue(w.WeaponId, out var numId);
                    return new
                    {
                        id = w.WeaponId,
                        numId,
                        engName = w.EngName ?? "",
                        rarity = w.Rarity,
                        weaponType = w.WeaponType,
                        maxLv = w.MaxLv
                    };
                })
                .ToList();

            var items = assets.Extracted.Items.Values
                .Where(it => Matches(it.Id, it.Name?.Text))
                .OrderBy(it => it.Id, StringComparer.Ordinal)
                .Take(limit)
                .Select(it => new
                {
                    id = it.Id,
                    name = it.Name?.Text ?? "",
                    type = it.Type,
                    rarity = it.Rarity
                })
                .ToList();

            var teleports = assets.TeleportValidations.Values
                .Where(tp => Matches(tp.Id, tp.SceneId))
                .OrderBy(tp => tp.Id, StringComparer.Ordinal)
                .Take(limit)
                .Select(tp => new
                {
                    id = tp.Id,
                    sceneId = tp.SceneId ?? "",
                    x = tp.Position.X,
                    y = tp.Position.Y,
                    z = tp.Position.Z
                })
                .ToList();

            var levels = assets.LevelsByStrId.Values
                .Where(lv => Matches(lv.Id, lv.IdNum.ToString()))
                .OrderBy(lv => lv.Id, StringComparer.Ordinal)
                .Take(limit)
                .Select(lv => new
                {
                    id = lv.Id,
                    numId = lv.IdNum,
                    x = lv.PlayerInitPos.X,
                    y = lv.PlayerInitPos.Y,
                    z = lv.PlayerInitPos.Z
                })
                .ToList();

            var missions = assets.Extracted.Missions.Values
                .Where(m => Matches(m.MissionId, m.LevelId, m.RewardId))
                .OrderBy(m => m.MissionId, StringComparer.Ordinal)
                .Take(Math.Min(limit, 50))
                .Select(m => new
                {
                    id = m.MissionId,
                    missionType = m.MissionType,
                    levelId = m.LevelId ?? "",
                    rewardId = m.RewardId ?? ""
                })
                .ToList();

            var factoryBuildings = assets.Extracted.FactoryBuildings.Values
                .Where(b => Matches(b.Id, b.Name?.Text))
                .OrderBy(b => b.Id, StringComparer.Ordinal)
                .Take(limit)
                .Select(b => new
                {
                    id = b.Id,
                    name = b.Name?.Text ?? "",
                    type = b.Type,
                    powerConsume = b.PowerConsume
                })
                .ToList();

            return Results.Json(new
            {
                query,
                limit,
                characters,
                weapons,
                items,
                totalItems = assets.Extracted.Items.Count,
                teleports,
                totalTeleports = assets.TeleportValidations.Count,
                levels,
                shopsCount = assets.Extracted.Shops.Count,
                missionsCount = assets.Extracted.Missions.Count,
                missions,
                factoryBuildings,
                totalFactoryBuildings = assets.Extracted.FactoryBuildings.Count
            }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/players", async (
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            var onlineSet = new HashSet<string>(sessions.OnlineUids, StringComparer.Ordinal);
            var savedUids = await store.ListUidsAsync(ct);
            var allUids = savedUids.Union(onlineSet, StringComparer.Ordinal)
                .OrderBy(u => u, StringComparer.Ordinal)
                .ToList();

            var list = new List<object>(allUids.Count);
            foreach (var uid in allUids)
            {
                if (!GmCommandService.IsValidUid(uid))
                    continue;

                var isOnline = sessions.TryGet(uid, out var liveCtx) && liveCtx is not null;
                try
                {
                    var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                    list.Add(new
                    {
                        uid = player.Uid,
                        online = isOnline,
                        roleName = player.Base.RoleName,
                        preset = player.Preset,
                        level = player.Adventure.Level,
                        worldLevel = player.Adventure.WorldLevel,
                        charCount = player.CharBag.Chars.Count,
                        weaponCount = player.ItemBag.Weapons.Count
                    });
                }
                catch
                {
                    list.Add(new
                    {
                        uid,
                        online = isOnline,
                        roleName = "(unreadable)",
                        preset = "",
                        level = 0,
                        worldLevel = 0,
                        charCount = 0,
                        weaponCount = 0
                    });
                }
            }

            return Results.Json(new { players = list }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/players/{uid}", async (
            string uid,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            sessions.TryGet(uid, out var liveCtx);
            var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
            return Results.Json(player, SaveJsonOpts);
        });

        admin.MapGet("/api/admin/players/{uid}/export", async (
            string uid,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            sessions.TryGet(uid, out var liveCtx);
            var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(player, SaveJsonOpts);
            return Results.File(bytes, "application/json; charset=utf-8", $"{uid}.save.json");
        });

        admin.MapPost("/api/admin/players/{uid}/import", async (
            string uid,
            HttpContext http,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            SceneService sceneService,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            PlayerSaveData? imported;
            try
            {
                imported = await http.Request.ReadFromJsonAsync<PlayerSaveData>(ReadJsonOpts, ct);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { error = $"Invalid save JSON: {ex.Message}" });
            }

            if (imported is null)
                return Results.BadRequest(new { error = "Request body must be a valid PlayerSaveData JSON object." });

            if (imported.CharBag.Chars.Count == 0)
                return Results.BadRequest(new { error = "Imported save must contain at least one character in charBag.chars." });

            imported.Uid = uid;
            DefaultPlayerFactory.EnsureSchemaV2Defaults(imported, assets);

            var maxWpnId = imported.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max();
            if (imported.ItemBag.NextWeaponInstId <= maxWpnId)
                imported.ItemBag.NextWeaponInstId = maxWpnId + 1;

            var maxCharId = imported.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max();
            if (imported.CharBag.NextCharObjId <= maxCharId)
                imported.CharBag.NextCharObjId = maxCharId + 1;

            await store.SaveAsync(imported, ct);

            var syncedLive = false;
            if (sessions.TryGet(uid, out var liveCtx) && liveCtx is not null)
            {
                CopySaveDataIntoLive(liveCtx.Player, imported);
                try
                {
                    await LoginSyncService.SyncFullProgressionAsync(liveCtx, ct);
                    await LoginSyncService.SyncItemBagScopesAsync(liveCtx, ct);
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);
                    await LoginSyncService.SyncWalletAsync(liveCtx, ct);
                    await LoginSyncService.SyncShopAsync(liveCtx, ct);
                    await LoginSyncService.SyncGachaAsync(liveCtx, ct);
                    sceneService.RespawnCharTeam(liveCtx);
                    await sceneService.SyncSelfSceneAsync(liveCtx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);
                    syncedLive = true;
                }
                catch
                {
                    // Disk save already succeeded; live push failed because socket closed or errored.
                }
            }

            return Results.Json(new
            {
                ok = true,
                uid,
                syncedLive,
                charCount = imported.CharBag.Chars.Count,
                weaponCount = imported.ItemBag.Weapons.Count
            }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/players/{uid}/box", async (
            string uid,
            BoxImporterService boxImporter,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            var box = await boxImporter.ExportBoxAsync(uid, ct);
            return Results.Json(box, SaveJsonOpts);
        });

        admin.MapPost("/api/admin/players/{uid}/import-box", async (
            string uid,
            HttpContext http,
            BoxImporterService boxImporter,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            BoxImportRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<BoxImportRequest>(ReadJsonOpts, ct);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { error = $"Invalid box JSON: {ex.Message}" });
            }

            if (req is null)
                return Results.BadRequest(new { error = "Request body must be a valid BoxImportRequest JSON object." });

            var report = await boxImporter.ImportBoxAsync(uid, req, ct);
            return Results.Json(report, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/players/{uid}/gm", async (
            string uid,
            HttpContext http,
            GmCommandService gm,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { ok = false, output = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            GmCommandRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<GmCommandRequest>(ReadJsonOpts, ct);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { ok = false, output = $"Invalid JSON: {ex.Message}" });
            }

            if (req is null || string.IsNullOrWhiteSpace(req.Command))
                return Results.BadRequest(new { ok = false, output = "Missing 'command' field." });

            var res = await gm.ExecuteAsync(uid, req.Command, ct);
            return Results.Json(new { ok = res.Ok, output = res.Output }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/gacha-config", async (
            HttpContext http,
            AssetManager assets,
            CancellationToken ct) =>
        {
            GachaConfigPatch? patch = null;
            if (http.Request.ContentLength is null or > 0)
            {
                try
                {
                    using var reader = new StreamReader(http.Request.Body, Encoding.UTF8, leaveOpen: true);
                    var rawBody = await reader.ReadToEndAsync(ct);
                    if (!string.IsNullOrWhiteSpace(rawBody))
                        patch = JsonSerializer.Deserialize<GachaConfigPatch>(rawBody, ReadJsonOpts);
                }
                catch (JsonException ex)
                {
                    return Results.BadRequest(new { error = $"Invalid GachaConfig patch JSON: {ex.Message}" });
                }
            }

            GachaConfigData updated;
            if (patch is not null &&
                (patch.Enabled.HasValue || patch.UnlockAllChars.HasValue || patch.CharRates is not null || patch.WeaponRates is not null))
            {
                updated = await GmCommandService.UpdateGachaConfigAsync(assets, patch, ct);
            }
            else
            {
                assets.ReloadGachaConfig();
                updated = assets.GachaConfig;
            }

            return Results.Json(new
            {
                ok = true,
                enabled = updated.Enabled,
                unlock_all_chars = updated.UnlockAllChars,
                starter_char_ids = updated.StarterCharIds,
                char_rates = updated.CharRates,
                weapon_rates = updated.WeaponRates,
                pool_count = updated.Pools.Count
            }, PrettyJsonOpts);
        });
    }

    private static void CopySaveDataIntoLive(PlayerSaveData target, PlayerSaveData source)
    {
        target.SchemaVersion = source.SchemaVersion;
        target.Preset = source.Preset;
        target.Uid = source.Uid;
        target.Base = source.Base;
        target.GameVars = source.GameVars;
        target.UnlockedSystems = source.UnlockedSystems;
        target.Bitset = source.Bitset;
        target.Wallet = source.Wallet;
        target.Adventure = source.Adventure;
        target.DomainDevLevels = source.DomainDevLevels;
        target.ItemBag = source.ItemBag;
        target.CharBag = source.CharBag;
        target.Scene = source.Scene;
        target.Gacha = source.Gacha;
        target.Shop = source.Shop;
        target.Mission = source.Mission;
        target.Dungeon = source.Dungeon;
        target.Factory = source.Factory;
    }
}
