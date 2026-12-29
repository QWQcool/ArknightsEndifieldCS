using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Endfield.Server.Admin;

public sealed class GmCommandRequest
{
    [JsonPropertyName("command")] public string Command { get; set; } = "";
}

public sealed class TeleportRequest
{
    [JsonPropertyName("tpPosId")] public string? TpPosId { get; set; }
    [JsonPropertyName("levelNumId")] public int? LevelNumId { get; set; }
    [JsonPropertyName("levelId")] public string? LevelId { get; set; }
    [JsonPropertyName("x")] public float? X { get; set; }
    [JsonPropertyName("y")] public float? Y { get; set; }
    [JsonPropertyName("z")] public float? Z { get; set; }
}

public sealed class SaveBookmarkRequest
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("levelId")] public int? LevelId { get; set; }
    [JsonPropertyName("sceneId")] public string? SceneId { get; set; }
    [JsonPropertyName("x")] public float? X { get; set; }
    [JsonPropertyName("y")] public float? Y { get; set; }
    [JsonPropertyName("z")] public float? Z { get; set; }
}

public sealed class MailAttachmentRequest
{
    [JsonPropertyName("itemId")] public string ItemId { get; set; } = "";
    [JsonPropertyName("count")] public long Count { get; set; } = 1;
}

public sealed class SendMailRequest
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("senderName")] public string SenderName { get; set; } = "Endfield CS";
    [JsonPropertyName("durationSec")] public int? DurationSec { get; set; }
    [JsonPropertyName("attachments")] public List<MailAttachmentRequest>? Attachments { get; set; }
}

public sealed class ActivityConfigSummaryDto
{
    [JsonPropertyName("total")] public int Total { get; init; }
    [JsonPropertyName("active")] public int Active { get; init; }
    [JsonPropertyName("permanent")] public int Permanent { get; init; }
    [JsonPropertyName("expired")] public int Expired { get; init; }
    [JsonPropertyName("blocked")] public int Blocked { get; init; }
    [JsonPropertyName("reflow")] public int Reflow { get; init; }
}

public sealed class ActivityScheduleEntryDto
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("type")] public int Type { get; init; }
    [JsonPropertyName("stages")] public int Stages { get; init; }
    [JsonPropertyName("time_id")] public string TimeId { get; init; } = "";
    [JsonPropertyName("open_time")] public string OpenTime { get; init; } = "";
    [JsonPropertyName("close_time")] public string CloseTime { get; init; } = "";
    [JsonPropertyName("popup_panel_id")] public string PopUpPanelId { get; init; } = "";
    [JsonPropertyName("is_permanent")] public bool IsPermanent { get; init; }
    [JsonPropertyName("is_v17")] public bool IsV17 { get; init; }
    [JsonPropertyName("is_broken_prefab")] public bool IsBrokenPrefab { get; init; }
    [JsonPropertyName("effective_active")] public bool EffectiveActive { get; init; }
    [JsonPropertyName("effective_reason")] public string EffectiveReason { get; init; } = "";
    [JsonPropertyName("override")] public string Override { get; init; } = "auto";
}

public sealed class ActivityConfigResponseDto
{
    [JsonPropertyName("mode")] public string Mode { get; init; } = ActivityConfigData.ModeOfficial;
    [JsonPropertyName("disable_checkin_popups")] public bool DisableCheckinPopups { get; init; }
    [JsonPropertyName("mock_duration_days")] public int MockDurationDays { get; init; } = 30;
    [JsonPropertyName("force_enabled_ids")] public IReadOnlyList<string> ForceEnabledIds { get; init; } = [];
    [JsonPropertyName("force_disabled_ids")] public IReadOnlyList<string> ForceDisabledIds { get; init; } = [];
    [JsonPropertyName("blocked_broken_prefab_ids")] public IReadOnlyList<string> BlockedBrokenPrefabIds { get; init; } = [];
    [JsonPropertyName("server_time_utc8")] public string ServerTimeUtc8 { get; init; } = "";
    [JsonPropertyName("time_range_count")] public int TimeRangeCount { get; init; }
    [JsonPropertyName("summary")] public ActivityConfigSummaryDto Summary { get; init; } = new();
    [JsonPropertyName("activities")] public IReadOnlyList<ActivityScheduleEntryDto> Activities { get; init; } = [];
    [JsonPropertyName("pushed_online_count")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PushedOnlineCount { get; init; }
}

internal interface IAdminListenerFeature { }

internal sealed class AdminListenerFeature : IAdminListenerFeature
{
    public static readonly AdminListenerFeature Instance = new();
}

internal sealed class AdminEndpointBinding
{
    public IPAddress ConfIp { get; }
    public int ConfPort { get; }
    public IPAddress AdminIp { get; }
    public int AdminPort { get; }
    public bool AdminEnabled { get; }
    public bool SharesListenerWithConf { get; }
    public ListenOptions? ConfListenOptions { get; private set; }
    public ListenOptions? AdminListenOptions { get; private set; }

    public AdminEndpointBinding(
        IPAddress confIp,
        int confPort,
        bool adminEnabled,
        IPAddress adminIp,
        int adminPort,
        bool sharesListenerWithConf)
    {
        ConfIp = NormalizeIp(confIp);
        ConfPort = confPort;
        AdminEnabled = adminEnabled;
        AdminIp = adminEnabled ? NormalizeIp(adminIp) : IPAddress.None;
        AdminPort = adminPort;
        SharesListenerWithConf = sharesListenerWithConf;
    }

    public void SetConfListenOptions(ListenOptions options) => ConfListenOptions = options;
    public void SetAdminListenOptions(ListenOptions options) => AdminListenOptions = options;

    public static IPAddress NormalizeIp(IPAddress ip) =>
        ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

    public bool IsAdminRequestAllowed(HttpContext http)
    {
        if (!AdminEnabled)
            return false;

        // If a dedicated Kestrel Admin listener was configured, require the connection feature stamped on that listener.
        if (!SharesListenerWithConf && AdminListenOptions is not null)
        {
            if (http.Features.Get<IAdminListenerFeature>() is null)
                return false;
        }

        var localIp = http.Connection.LocalIpAddress;
        var localPort = http.Connection.LocalPort;
        var effectiveAdminPort = AdminListenOptions?.IPEndPoint?.Port ?? AdminPort;
        var effectiveConfPort = ConfListenOptions?.IPEndPoint?.Port ?? ConfPort;

        if (effectiveAdminPort > 0 && localPort > 0 && localPort != effectiveAdminPort)
            return false;

        if (!SharesListenerWithConf &&
            effectiveAdminPort == 0 &&
            effectiveConfPort > 0 &&
            localPort == effectiveConfPort &&
            MatchesIp(localIp, ConfIp))
        {
            return false;
        }

        if (localIp is not null && !MatchesIp(localIp, AdminIp))
            return false;

        return true;
    }

    public static bool MatchesIp(IPAddress? localIp, IPAddress expectedIp)
    {
        if (localIp is null)
            return true;

        var normLocal = NormalizeIp(localIp);
        var normExpected = NormalizeIp(expectedIp);

        if (normExpected.Equals(IPAddress.IPv6Any))
            return true;

        if (normExpected.Equals(IPAddress.Any))
            return normLocal.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

        return normLocal.Equals(normExpected);
    }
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

        var binding = app.Services.GetService<AdminEndpointBinding>();
        if (binding is null)
        {
            var (confIp, confPort) = options.ParseConfEndpoint();
            var (adminIp, adminPort) = options.ParseAdminEndpoint();
            var shares = AdminEndpointBinding.NormalizeIp(adminIp).Equals(AdminEndpointBinding.NormalizeIp(confIp)) &&
                         adminPort == confPort &&
                         adminPort > 0;
            binding = new AdminEndpointBinding(confIp, confPort, true, adminIp, adminPort, shares);
        }

        var admin = app.MapGroup("").AddEndpointFilter(async (ctx, next) =>
        {
            if (!binding.IsAdminRequestAllowed(ctx.HttpContext))
                return Results.NotFound();

            return await next(ctx);
        });

        admin.MapPost("/api/admin/shutdown", (IHostApplicationLifetime lifetime, ILoggerFactory loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("Endfield.Server.Admin");
            logger.LogInformation("Graceful shutdown requested via POST /api/admin/shutdown.");
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(50);
                    lifetime.StopApplication();
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to invoke StopApplication during graceful shutdown.");
                }
            });
            return Results.Json(new { ok = true }, PrettyJsonOpts);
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
                publicHost = options.PublicHost ?? "",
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
                .Select(id =>
                {
                    assets.Characters.TryGetValue(id, out var data);
                    assets.CharStrToNum.TryGetValue(id, out var numId);
                    var (name, engName) = assets.ResolveCharacterNames(id);
                    var defWpnNum = assets.ResolveDefaultWeaponTemplateId(id);
                    assets.ItemNumToStr.TryGetValue(defWpnNum, out var defWpnStr);
                    return new
                    {
                        id,
                        numId,
                        name,
                        engName,
                        rarity = data?.Rarity ?? 0,
                        weaponType = data?.WeaponType ?? 0,
                        profession = data?.Profession ?? 0,
                        defaultWeaponId = defWpnStr ?? ""
                    };
                })
                .Where(c => Matches(c.id, c.name, c.engName))
                .ToList();

            var weapons = assets.Weapons.Values
                .OrderBy(w => w.WeaponId, StringComparer.Ordinal)
                .Select(w =>
                {
                    assets.ItemStrToNum.TryGetValue(w.WeaponId, out var numId);
                    var (name, engName) = assets.ResolveWeaponNames(w.WeaponId);
                    return new
                    {
                        id = w.WeaponId,
                        numId,
                        name,
                        engName,
                        rarity = w.Rarity,
                        weaponType = w.WeaponType,
                        maxLv = w.MaxLv
                    };
                })
                .Where(w => Matches(w.id, w.name, w.engName))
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

        admin.MapGet("/api/admin/world/entities", (HttpRequest req, AssetManager assets) =>
        {
            var type = req.Query["type"].ToString().Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(type))
                type = "all";

            var levelFilter = req.Query["level"].ToString().Trim();
            var query = req.Query["q"].ToString().Trim();
            var limit = 60;
            if (int.TryParse(req.Query["limit"].ToString(), out var parsedLimit))
                limit = Math.Clamp(parsedLimit, 1, 200);

            var wantAll = type == "all";
            var wantTeleports = wantAll || type is "teleport" or "teleports";
            var wantDoodads = wantAll || type is "doodad" or "doodads";
            var wantEnemies = wantAll || type is "enemy" or "enemies";
            var wantMarks = wantAll || type is "mark" or "marks";
            var wantLevels = wantAll || type is "level" or "levels";
            var wantDungeons = wantAll || type is "dungeon" or "dungeons";

            var perCatLimit = wantAll ? Math.Min(limit, 50) : limit;

            int? filterLevelNum = null;
            string? filterLevelStr = null;
            if (!string.IsNullOrEmpty(levelFilter))
            {
                if (int.TryParse(levelFilter, out var parsedLvNum))
                {
                    filterLevelNum = parsedLvNum;
                    if (assets.LevelsByNumId.TryGetValue(parsedLvNum, out var lvByNum))
                        filterLevelStr = lvByNum.Id;
                }
                else if (assets.LevelsByStrId.TryGetValue(levelFilter, out var lvByStr))
                {
                    filterLevelStr = lvByStr.Id;
                    filterLevelNum = lvByStr.IdNum;
                }
            }

            bool MatchesQuery(params string?[] fields)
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

            bool MatchesLevel(int? numId, string? strId)
            {
                if (string.IsNullOrEmpty(levelFilter))
                    return true;
                if (filterLevelNum.HasValue && numId.HasValue && numId.Value == filterLevelNum.Value)
                    return true;
                if (!string.IsNullOrEmpty(filterLevelStr) && !string.IsNullOrEmpty(strId) &&
                    string.Equals(strId, filterLevelStr, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!string.IsNullOrEmpty(strId) &&
                    strId.Contains(levelFilter, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (numId.HasValue && string.Equals(numId.Value.ToString(), levelFilter, StringComparison.Ordinal))
                    return true;
                return false;
            }

            object[] teleports = [];
            if (wantTeleports)
            {
                teleports = assets.TeleportValidations.Values
                    .OrderBy(tp => tp.Id, StringComparer.Ordinal)
                    .Select(tp =>
                    {
                        var sid = tp.SceneId ?? "";
                        var lvNum = !string.IsNullOrEmpty(sid) && assets.LevelsByStrId.TryGetValue(sid, out var lv)
                            ? lv.IdNum
                            : 0;
                        return (tp, sid, lvNum);
                    })
                    .Where(x =>
                        MatchesLevel(x.lvNum > 0 ? x.lvNum : null, x.sid) &&
                        MatchesQuery(x.tp.Id, x.sid, x.lvNum > 0 ? x.lvNum.ToString() : null))
                    .Take(perCatLimit)
                    .Select(x => (object)new
                    {
                        id = x.tp.Id,
                        sceneId = x.sid,
                        levelNumId = x.lvNum,
                        x = x.tp.Position.X,
                        y = x.tp.Position.Y,
                        z = x.tp.Position.Z
                    })
                    .ToArray();
            }

            object[] doodads = [];
            if (wantDoodads)
            {
                var marksByInstId = new Dictionary<string, ClientSingleMapMarkData>(StringComparer.Ordinal);
                var marksByComposite = new Dictionary<string, ClientSingleMapMarkData>(StringComparer.Ordinal);
                foreach (var m in assets.AllMapMarks)
                {
                    var instId = m.BasicData.MarkInstId;
                    if (!string.IsNullOrEmpty(instId))
                    {
                        marksByInstId.TryAdd(instId, m);
                        var tmpl = m.BasicData.TemplateId;
                        if (!string.IsNullOrEmpty(tmpl))
                            marksByComposite.TryAdd(tmpl + instId, m);
                    }
                }

                var doodadRows = new List<(ulong GroupId, int SceneNumId, string SceneId, int DoodadGroupType, string MapMarkInstId, float X, float Y, float Z, bool HasPos)>();
                foreach (var (subKey, entries) in assets.Extracted.DoodadGroups)
                {
                    if (entries is null)
                        continue;

                    var hasSubId = long.TryParse(subKey, out var subId);
                    var keySceneNumId = hasSubId ? (int)(subId / 100_000_000L) : 0;

                    foreach (var entry in entries)
                    {
                        var sceneNumId = keySceneNumId > 0
                            ? keySceneNumId
                            : (int)(entry.DoodadGroupId / 100_000_000UL);
                        var sceneId = assets.LevelsByNumId.TryGetValue(sceneNumId, out var lv) ? lv.Id : "";
                        if (!MatchesLevel(sceneNumId > 0 ? sceneNumId : null, sceneId))
                            continue;

                        var groupIdStr = entry.DoodadGroupId.ToString();
                        var mapMarkInstId = entry.MapMarkInstId ?? "";

                        ClientSingleMapMarkData? mark = null;
                        if (!marksByInstId.TryGetValue(groupIdStr, out mark) && !string.IsNullOrEmpty(mapMarkInstId))
                        {
                            if (!marksByComposite.TryGetValue(mapMarkInstId, out mark) &&
                                !marksByInstId.TryGetValue(mapMarkInstId, out mark))
                            {
                                var bestLen = 0;
                                foreach (var candidate in assets.AllMapMarks)
                                {
                                    var cInst = candidate.BasicData.MarkInstId;
                                    if (!string.IsNullOrEmpty(cInst) &&
                                        cInst.Length > bestLen &&
                                        mapMarkInstId.EndsWith(cInst, StringComparison.Ordinal))
                                    {
                                        mark = candidate;
                                        bestLen = cInst.Length;
                                    }
                                }
                            }
                        }

                        var hasPos = mark is not null;
                        var px = hasPos ? mark!.BasicData.Pos.X : 0f;
                        var py = hasPos ? mark!.BasicData.Pos.Y : 0f;
                        var pz = hasPos ? mark!.BasicData.Pos.Z : 0f;

                        if (!MatchesQuery(groupIdStr, mapMarkInstId, sceneId, sceneNumId.ToString(), mark?.BasicData.TemplateId))
                            continue;

                        doodadRows.Add((entry.DoodadGroupId, sceneNumId, sceneId, entry.DoodadGroupType, mapMarkInstId, px, py, pz, hasPos));
                    }
                }

                doodads = doodadRows
                    .OrderBy(d => d.DoodadGroupType is 2 or 3 ? 0 : 1)
                    .ThenBy(d => d.HasPos ? 0 : 1)
                    .ThenBy(d => d.SceneNumId)
                    .ThenBy(d => d.GroupId)
                    .Take(perCatLimit)
                    .Select(d => (object)new
                    {
                        groupId = d.GroupId,
                        sceneNumId = d.SceneNumId,
                        sceneId = d.SceneId,
                        doodadGroupType = d.DoodadGroupType,
                        mapMarkInstId = d.MapMarkInstId,
                        x = d.X,
                        y = d.Y,
                        z = d.Z,
                        hasPos = d.HasPos
                    })
                    .ToArray();
            }

            object[] enemies = [];
            if (wantEnemies)
            {
                var enemyList = new List<object>(Math.Min(perCatLimit, 64));
                foreach (var (sceneNumId, list) in assets.EnemiesByLevelId.OrderBy(kv => kv.Key))
                {
                    var sceneId = assets.LevelsByNumId.TryGetValue(sceneNumId, out var lv) ? lv.Id : "";
                    if (!MatchesLevel(sceneNumId, sceneId))
                        continue;

                    foreach (var (entityId, info) in list)
                    {
                        var detailId = info.DetailId ?? "";
                        if (!MatchesQuery(entityId.ToString(), detailId, sceneId, sceneNumId.ToString()))
                            continue;

                        enemyList.Add(new
                        {
                            entityId,
                            detailId,
                            sceneNumId,
                            sceneId,
                            x = info.Position.X,
                            y = info.Position.Y,
                            z = info.Position.Z
                        });

                        if (enemyList.Count >= perCatLimit)
                            break;
                    }

                    if (enemyList.Count >= perCatLimit)
                        break;
                }
                enemies = enemyList.ToArray();
            }

            object[] marks = [];
            if (wantMarks)
            {
                var markList = new List<object>(Math.Min(perCatLimit, 64));
                foreach (var m in assets.AllMapMarks)
                {
                    var bd = m.BasicData;
                    var templateId = bd.TemplateId ?? "";
                    var markInstId = bd.MarkInstId ?? "";

                    var sceneNumId = 0;
                    var sceneId = "";
                    if (ulong.TryParse(markInstId, out var numericMarkId) && numericMarkId >= 100_000_000UL)
                    {
                        var candScene = (int)(numericMarkId / 100_000_000UL);
                        if (assets.LevelsByNumId.TryGetValue(candScene, out var lv))
                        {
                            sceneNumId = candScene;
                            sceneId = lv.Id;
                        }
                    }

                    if (!string.IsNullOrEmpty(levelFilter) &&
                        !MatchesLevel(sceneNumId > 0 ? sceneNumId : null, sceneId) &&
                        !templateId.Contains(levelFilter, StringComparison.OrdinalIgnoreCase) &&
                        !markInstId.Contains(levelFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!MatchesQuery(templateId, markInstId, sceneId, sceneNumId > 0 ? sceneNumId.ToString() : null))
                        continue;

                    markList.Add(new
                    {
                        templateId,
                        markInstId,
                        sceneNumId,
                        sceneId,
                        x = bd.Pos.X,
                        y = bd.Pos.Y,
                        z = bd.Pos.Z,
                        mistMap = bd.MistMap,
                        defaultVisible = bd.DefaultVisible
                    });

                    if (markList.Count >= perCatLimit)
                        break;
                }
                marks = markList.ToArray();
            }

            object[] levels = [];
            if (wantLevels)
            {
                levels = assets.LevelsByStrId.Values
                    .OrderBy(lv => lv.Id, StringComparer.Ordinal)
                    .Select(lv => (lv, domain: assets.ResolveDomainForLevel(lv.Id)))
                    .Where(x =>
                        MatchesLevel(x.lv.IdNum, x.lv.Id) &&
                        MatchesQuery(x.lv.Id, x.lv.IdNum.ToString(), x.domain))
                    .Take(perCatLimit)
                    .Select(x => (object)new
                    {
                        id = x.lv.Id,
                        numId = x.lv.IdNum,
                        domain = x.domain,
                        x = x.lv.PlayerInitPos.X,
                        y = x.lv.PlayerInitPos.Y,
                        z = x.lv.PlayerInitPos.Z
                    })
                    .ToArray();
            }

            object[] dungeons = [];
            if (wantDungeons)
            {
                dungeons = assets.Extracted.Dungeons.Values
                    .OrderBy(d => d.DungeonId, StringComparer.Ordinal)
                    .Select(d =>
                    {
                        var lvId = !string.IsNullOrEmpty(d.LevelId) ? d.LevelId : (d.SceneId ?? "");
                        var lvNum = !string.IsNullOrEmpty(lvId) && assets.LevelsByStrId.TryGetValue(lvId, out var lv)
                            ? lv.IdNum
                            : 0;
                        return (d, lvId, lvNum, name: d.DungeonName?.Text ?? "");
                    })
                    .Where(x =>
                        MatchesLevel(x.lvNum > 0 ? x.lvNum : null, x.lvId) &&
                        MatchesQuery(x.d.DungeonId, x.name, x.lvId, x.d.SceneId, x.d.DungeonCategory, x.d.DomainId))
                    .Take(perCatLimit)
                    .Select(x => (object)new
                    {
                        id = x.d.DungeonId,
                        name = x.name,
                        levelId = x.lvId,
                        recommendLv = x.d.RecommendLv,
                        costStamina = x.d.CostStamina,
                        category = x.d.DungeonCategory ?? ""
                    })
                    .ToArray();
            }

            return Results.Json(new
            {
                query,
                type,
                level = levelFilter,
                teleports,
                doodads,
                enemies,
                marks,
                levels,
                dungeons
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

                var isOnline = false;
                try
                {
                    var summary = await sessions.RunWithPlayerLockAsync(uid, async () =>
                    {
                        sessions.TryGet(uid, out var liveCtx);
                        if (liveCtx?.IsSuperseded == true)
                            liveCtx = null;
                        isOnline = liveCtx is not null;

                        var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                        return new
                        {
                            uid = player.Uid,
                            online = isOnline,
                            roleName = player.Base.RoleName,
                            preset = player.Preset,
                            level = player.Adventure.Level,
                            worldLevel = player.Adventure.WorldLevel,
                            charCount = player.CharBag.Chars.Count,
                            weaponCount = player.ItemBag.Weapons.Count
                        };
                    }, ct);
                    list.Add(summary);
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

            var bytes = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                return JsonSerializer.SerializeToUtf8Bytes(player, SaveJsonOpts);
            }, ct);
            return Results.Bytes(bytes, "application/json; charset=utf-8");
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

            var bytes = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                return JsonSerializer.SerializeToUtf8Bytes(player, SaveJsonOpts);
            }, ct);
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
            JsonPlayerStore.SanitizePlayerNumericFields(imported);

            var maxWpnId = imported.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max();
            if (imported.ItemBag.NextWeaponInstId <= maxWpnId)
                imported.ItemBag.NextWeaponInstId = maxWpnId + 1;

            var maxCharId = imported.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max();
            if (imported.CharBag.NextCharObjId <= maxCharId)
                imported.CharBag.NextCharObjId = maxCharId + 1;

            var (syncedLive, charCount, weaponCount) = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var dirtyVer = liveCtx?.CaptureDirtyVersion() ?? 0L;
                await store.SaveAsync(imported, ct);

                var liveSynced = false;
                if (liveCtx is not null && !liveCtx.IsSuperseded)
                {
                    CopySaveDataIntoLive(liveCtx.Player, imported);
                    liveCtx.NotifySavedExternally(dirtyVer);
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
                        liveSynced = true;
                    }
                    catch
                    {
                        // Disk save already succeeded; live push failed because socket closed or errored.
                    }
                }

                return (liveSynced, imported.CharBag.Chars.Count, imported.ItemBag.Weapons.Count);
            }, ct);

            return Results.Json(new
            {
                ok = true,
                uid,
                syncedLive,
                charCount,
                weaponCount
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

            try
            {
                var report = await boxImporter.ImportBoxAsync(uid, req, ct);
                return Results.Json(report, PrettyJsonOpts);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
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

        admin.MapPost("/api/admin/players/{uid}/teleport", async (
            string uid,
            HttpContext http,
            GmCommandService gm,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
            {
                return Results.Json(
                    new { ok = false, message = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", scene = (PlayerSceneData?)null },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            TeleportRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<TeleportRequest>(ReadJsonOpts, ct);
            }
            catch (JsonException ex)
            {
                return Results.Json(
                    new { ok = false, message = $"Invalid JSON: {ex.Message}", scene = (PlayerSceneData?)null },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (req is null)
            {
                return Results.Json(
                    new { ok = false, message = "Request body must be a valid TeleportRequest JSON object.", scene = (PlayerSceneData?)null },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var (ok, message, scene) = await gm.TeleportPlayerAsync(
                uid,
                req.TpPosId,
                req.LevelNumId,
                req.LevelId,
                req.X,
                req.Y,
                req.Z,
                ct);

            if (!ok)
            {
                return Results.Json(
                    new { ok = false, message, scene },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return Results.Json(new { ok = true, message, scene }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/players/{uid}/bookmarks", async (
            string uid,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            var bookmarks = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                player.Sandbox ??= new PlayerSandboxData();
                player.Sandbox.Bookmarks ??= [];
                return player.Sandbox.Bookmarks
                    .Where(b => b is not null)
                    .Select(b => new SceneBookmarkRecord
                    {
                        Name = b.Name,
                        LevelId = b.LevelId,
                        SceneId = b.SceneId,
                        X = b.X,
                        Y = b.Y,
                        Z = b.Z,
                        CreatedTs = b.CreatedTs
                    })
                    .ToList();
            }, ct);

            return Results.Json(new
            {
                uid,
                bookmarks
            }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/players/{uid}/bookmarks", async (
            string uid,
            HttpContext http,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { ok = false, error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            SaveBookmarkRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<SaveBookmarkRequest>(ReadJsonOpts, ct);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
            }

            if (req is null || string.IsNullOrWhiteSpace(req.Name))
                return Results.BadRequest(new { ok = false, error = "Missing bookmark 'name'." });

            if ((req.X.HasValue && !float.IsFinite(req.X.Value)) ||
                (req.Y.HasValue && !float.IsFinite(req.Y.Value)) ||
                (req.Z.HasValue && !float.IsFinite(req.Z.Value)))
            {
                return Results.BadRequest(new { ok = false, error = "Bookmark coordinates x, y, z must be finite numbers." });
            }

            var name = req.Name.Trim();
            if (name.Length > 64)
                name = name[..64];

            var (bookmark, bookmarksSnapshot) = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                player.Sandbox ??= new PlayerSandboxData();
                player.Sandbox.Bookmarks ??= [];

                var levelId = player.Scene.LevelId;
                if (req.LevelId.HasValue && req.LevelId.Value > 0)
                {
                    levelId = req.LevelId.Value;
                }
                else if (!string.IsNullOrWhiteSpace(req.SceneId) &&
                         assets.LevelsByStrId.TryGetValue(req.SceneId.Trim(), out var lvByStr))
                {
                    levelId = lvByStr.IdNum;
                }

                var sceneId = assets.LevelsByNumId.TryGetValue(levelId, out var lvByNum)
                    ? lvByNum.Id
                    : (!string.IsNullOrWhiteSpace(req.SceneId) ? req.SceneId.Trim() : "");

                var curPos = player.Scene.Position;
                var fallbackX = curPos is { Length: > 0 } ? curPos[0] : 0f;
                var fallbackY = curPos is { Length: > 1 } ? curPos[1] : 0f;
                var fallbackZ = curPos is { Length: > 2 } ? curPos[2] : 0f;

                if (req.X is null && req.Y is null && req.Z is null &&
                    levelId != player.Scene.LevelId &&
                    lvByNum is not null)
                {
                    fallbackX = lvByNum.PlayerInitPos.X;
                    fallbackY = lvByNum.PlayerInitPos.Y;
                    fallbackZ = lvByNum.PlayerInitPos.Z;
                }

                var created = new SceneBookmarkRecord
                {
                    Name = name,
                    LevelId = levelId,
                    SceneId = sceneId,
                    X = req.X ?? fallbackX,
                    Y = req.Y ?? fallbackY,
                    Z = req.Z ?? fallbackZ,
                    CreatedTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                };

                var existingIdx = player.Sandbox.Bookmarks.FindIndex(b =>
                    string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existingIdx >= 0)
                    player.Sandbox.Bookmarks[existingIdx] = created;
                else
                    player.Sandbox.Bookmarks.Add(created);

                if (liveCtx is not null)
                    await liveCtx.SaveAsync(ct);
                else
                    await store.SaveAsync(player, ct);

                var snapshot = player.Sandbox.Bookmarks.ToList();
                return (created, snapshot);
            }, ct);

            return Results.Json(new
            {
                ok = true,
                bookmark,
                bookmarks = bookmarksSnapshot
            }, PrettyJsonOpts);
        });

        admin.MapDelete("/api/admin/players/{uid}/bookmarks/{name}", async (
            string uid,
            string name,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { ok = false, error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            var targetName = (name ?? "").Trim();
            if (string.IsNullOrEmpty(targetName))
                return Results.BadRequest(new { ok = false, error = "Missing bookmark name." });

            var (removed, bookmarksSnapshot) = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                player.Sandbox ??= new PlayerSandboxData();
                player.Sandbox.Bookmarks ??= [];

                var didRemove = player.Sandbox.Bookmarks.RemoveAll(b =>
                    string.Equals(b.Name, targetName, StringComparison.OrdinalIgnoreCase)) > 0;

                if (didRemove)
                {
                    if (liveCtx is not null)
                        await liveCtx.SaveAsync(ct);
                    else
                        await store.SaveAsync(player, ct);
                }

                return (didRemove, player.Sandbox.Bookmarks.ToList());
            }, ct);

            return Results.Json(new
            {
                ok = true,
                removed,
                bookmarks = bookmarksSnapshot
            }, PrettyJsonOpts);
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

        admin.MapGet("/api/admin/activity-config", (AssetManager assets) =>
        {
            var payload = BuildActivityConfigResponse(assets, assets.ActivityConfig, DateTimeOffset.UtcNow, pushedOnlineCount: null);
            return Results.Json(payload, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/activity-config", async (
            HttpContext http,
            AssetManager assets,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            ActivityConfigPatch? patch = null;
            if (http.Request.ContentLength is null or > 0)
            {
                try
                {
                    using var reader = new StreamReader(http.Request.Body, Encoding.UTF8, leaveOpen: true);
                    var rawBody = await reader.ReadToEndAsync(ct);
                    if (!string.IsNullOrWhiteSpace(rawBody))
                        patch = JsonSerializer.Deserialize<ActivityConfigPatch>(rawBody, ReadJsonOpts);
                }
                catch (JsonException ex)
                {
                    return Results.BadRequest(new { error = $"Invalid ActivityConfig patch JSON: {ex.Message}" });
                }
            }

            if (patch is not null && patch.Mode is not null && !ActivityConfigData.IsValidMode(patch.Mode))
            {
                return Results.BadRequest(new
                {
                    error = $"Invalid activity mode '{patch.Mode}'. Expected: official, version_1_7, custom."
                });
            }

            if (patch is not null && patch.MockDurationDays.HasValue &&
                (patch.MockDurationDays.Value < 1 || patch.MockDurationDays.Value > 3650))
            {
                return Results.BadRequest(new
                {
                    error = "mock_duration_days must be between 1 and 3650."
                });
            }

            ActivityConfigData updated;
            int pushedOnlineCount;
            if (patch is not null && patch.HasAnyField)
            {
                (updated, pushedOnlineCount) = await GmCommandService.UpdateActivityConfigAsync(assets, sessions, patch, ct);
            }
            else
            {
                assets.ReloadActivityConfig();
                updated = assets.ActivityConfig;
                pushedOnlineCount = await GmCommandService.PushActivitySyncToOnlineSessionsAsync(assets, sessions, ct);
            }

            var payload = BuildActivityConfigResponse(assets, updated, DateTimeOffset.UtcNow, pushedOnlineCount);
            return Results.Json(payload, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/diagnostics/unhandled-packets", (UnhandledPacketTracker tracker) =>
            Results.Json(tracker.GetSnapshot(), PrettyJsonOpts));

        admin.MapPost("/api/admin/diagnostics/unhandled-packets/clear", (UnhandledPacketTracker tracker) =>
        {
            tracker.Clear();
            return Results.Json(new { ok = true }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/players/{uid}/mail", async (
            string uid,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            var bytes = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                player.Mail ??= new PlayerMailData();
                player.Mail.Mails ??= [];

                var mails = player.Mail.Mails
                    .OrderByDescending(m => m.SendTime)
                    .ThenByDescending(m => m.MailId)
                    .ToList();

                return JsonSerializer.SerializeToUtf8Bytes(new { uid, mails }, PrettyJsonOpts);
            }, ct);

            return Results.Bytes(bytes, "application/json; charset=utf-8");
        });

        admin.MapPost("/api/admin/players/{uid}/mail", async (
            string uid,
            HttpContext http,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            if (!GmCommandService.IsValidUid(uid))
                return Results.BadRequest(new { ok = false, error = $"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters." });

            SendMailRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<SendMailRequest>(ReadJsonOpts, ct);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
            }

            if (req is null || string.IsNullOrWhiteSpace(req.Title))
                return Results.BadRequest(new { ok = false, error = "Missing mail 'title'." });

            var attachments = req.Attachments?
                .Where(a => a is not null && !string.IsNullOrWhiteSpace(a.ItemId) && a.Count > 0)
                .Select(a => (a.ItemId.Trim(), a.Count))
                .ToList();

            var senderName = string.IsNullOrWhiteSpace(req.SenderName) ? "Endfield CS" : req.SenderName.Trim();
            var durationSec = req.DurationSec is > 0 ? req.DurationSec.Value : 2592000;

            var (mailId, isOnline) = await sessions.RunWithPlayerLockAsync(uid, async () =>
            {
                sessions.TryGet(uid, out var liveCtx);
                if (liveCtx?.IsSuperseded == true)
                    liveCtx = null;

                var player = liveCtx?.Player ?? await store.LoadOrCreateAsync(uid, assets, ct);
                player.Mail ??= new PlayerMailData();
                player.Mail.Mails ??= [];

                var record = await MailRedDotAndBpHandlers.SendMailAsync(
                    player,
                    liveCtx,
                    req.Title.Trim(),
                    req.Content ?? "",
                    senderName,
                    attachments,
                    durationSec,
                    ct);

                if (liveCtx is not null)
                    await liveCtx.SaveAsync(ct);
                else
                    await store.SaveAsync(player, ct);

                return (record.MailId, liveCtx is not null);
            }, ct);

            return Results.Json(new
            {
                ok = true,
                mailId,
                online = isOnline
            }, PrettyJsonOpts);
        });

        admin.MapTrainerEndpoints();
    }

    public static ActivityConfigResponseDto BuildActivityConfigResponse(
        AssetManager assets,
        ActivityConfigData config,
        DateTimeOffset nowUtc,
        int? pushedOnlineCount)
    {
        var decisions = ActivityScheduleEvaluator.EvaluateAllCheckIns(assets, config, nowUtc);
        var items = decisions.Select(d => new ActivityScheduleEntryDto
        {
            Id = d.Id,
            Name = d.Name,
            Type = d.Type,
            Stages = d.Stages,
            TimeId = d.TimeId,
            OpenTime = d.OpenTime,
            CloseTime = d.CloseTime,
            PopUpPanelId = d.PopUpPanelId,
            IsPermanent = d.IsPermanent,
            IsV17 = d.IsV17,
            IsBrokenPrefab = d.IsBrokenPrefab,
            EffectiveActive = d.EffectiveActive,
            EffectiveReason = d.EffectiveReason,
            Override = d.Override
        }).ToList();

        var summary = new ActivityConfigSummaryDto
        {
            Total = items.Count,
            Active = items.Count(a => a.EffectiveActive),
            Permanent = items.Count(a => a.IsPermanent),
            Expired = items.Count(a => string.Equals(a.EffectiveReason, "expired", StringComparison.Ordinal)),
            Blocked = items.Count(a => a.IsBrokenPrefab),
            Reflow = items.Count(a => a.Type == WorldEnergySettlementAndProfileHandlers.ActivityTypeReflowNew)
        };

        return new ActivityConfigResponseDto
        {
            Mode = ActivityConfigData.NormalizeMode(config.Mode),
            DisableCheckinPopups = config.DisableCheckinPopups,
            MockDurationDays = Math.Clamp(config.MockDurationDays <= 0 ? 30 : config.MockDurationDays, 1, 3650),
            ForceEnabledIds = config.ForceEnabledIds,
            ForceDisabledIds = config.ForceDisabledIds,
            BlockedBrokenPrefabIds = config.BlockedBrokenPrefabIds,
            ServerTimeUtc8 = nowUtc.ToOffset(ActivityScheduleEvaluator.CnUtcOffset).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            TimeRangeCount = assets.Extracted.TimeRanges.Count,
            Summary = summary,
            Activities = items,
            PushedOnlineCount = pushedOnlineCount
        };
    }

    internal static void CopySaveDataIntoLive(PlayerSaveData target, PlayerSaveData source)
    {
        target.SchemaVersion = source.SchemaVersion;
        target.StarterResourcesSeeded = source.StarterResourcesSeeded;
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
        target.Spaceship = source.Spaceship ?? new PlayerSpaceshipData();
        target.WorldPois = source.WorldPois ?? new PlayerWorldPoisData();
        target.Mail = source.Mail ?? new PlayerMailData();
        target.RedDot = source.RedDot ?? new PlayerRedDotData();
        target.BattlePass = source.BattlePass ?? new PlayerBattlePassData();
        target.ProfileExtras = source.ProfileExtras ?? new PlayerProfileExtrasData();
        target.Ranch = source.Ranch ?? new PlayerRanchData();
        target.GameplayModes = source.GameplayModes ?? new PlayerGameplayModesData();
        target.InnManagement = source.InnManagement ?? new PlayerInnManagementData();
        target.Social = source.Social ?? new PlayerSocialData();
        target.Sandbox = source.Sandbox ?? new PlayerSandboxData();
    }
}
