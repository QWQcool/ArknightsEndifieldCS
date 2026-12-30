using System.Collections.Frozen;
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

public sealed class TrainerStatePatchRequest
{
    [JsonPropertyName("uid")] public string? Uid { get; set; }
    [JsonPropertyName("godMode")] public bool? GodMode { get; set; }
    [JsonPropertyName("oneHitKill")] public bool? OneHitKill { get; set; }
    [JsonPropertyName("damageMultiplier")] public double? DamageMultiplier { get; set; }
    [JsonPropertyName("infiniteUltimateSp")] public bool? InfiniteUltimateSp { get; set; }
    [JsonPropertyName("infiniteStamina")] public bool? InfiniteStamina { get; set; }
    [JsonPropertyName("critRate100")] public bool? CritRate100 { get; set; }
    [JsonPropertyName("autoLootDrops")] public bool? AutoLootDrops { get; set; }
    [JsonPropertyName("dropMultiplier")] public int? DropMultiplier { get; set; }
    [JsonPropertyName("noItemConsume")] public bool? NoItemConsume { get; set; }
}

public sealed class TrainerTeleportRequest
{
    [JsonPropertyName("uid")] public string? Uid { get; set; }
    [JsonPropertyName("tpPosId")] public string? TpPosId { get; set; }
    [JsonPropertyName("sceneNumId")] public int? SceneNumId { get; set; }
    [JsonPropertyName("levelNumId")] public int? LevelNumId { get; set; }
    [JsonPropertyName("sceneId")] public string? SceneId { get; set; }
    [JsonPropertyName("levelId")] public string? LevelId { get; set; }
    [JsonPropertyName("x")] public float? X { get; set; }
    [JsonPropertyName("y")] public float? Y { get; set; }
    [JsonPropertyName("z")] public float? Z { get; set; }
}

public sealed class TrainerKillNearbyRequest
{
    [JsonPropertyName("uid")] public string? Uid { get; set; }
    [JsonPropertyName("radius")] public float? Radius { get; set; }
    [JsonPropertyName("maxCount")] public int? MaxCount { get; set; }
    [JsonPropertyName("grantDrops")] public bool? GrantDrops { get; set; }
}

public sealed class TrainerSkipMissionRequest
{
    [JsonPropertyName("uid")] public string? Uid { get; set; }
    [JsonPropertyName("missionId")] public string? MissionId { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; }
}

public sealed class TrainerFullUltimateRequest
{
    [JsonPropertyName("uid")] public string? Uid { get; set; }
    [JsonPropertyName("allChars")] public bool? AllChars { get; set; }
}

public sealed class TrainerHealAllRequest
{
    [JsonPropertyName("uid")] public string? Uid { get; set; }
    [JsonPropertyName("restoreSp")] public bool? RestoreSp { get; set; }
    [JsonPropertyName("allChars")] public bool? AllChars { get; set; }
}

public static class TrainerEndpoints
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

    private static readonly FrozenDictionary<string, string> MarkCategoryMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["mark_detector_treasur_chest"] = "chest",
            ["mark_equip_formula_chest"] = "chest",
            ["mark_food_box"] = "chest",
            ["mark_p_doodad_spcstone"] = "mine",
            ["mark_p_minepoint_team"] = "mine",
            ["mark_p_gasmine_point_team"] = "mine",
            ["mark_p_doodad_tundranest"] = "plant",
            ["mark_detector_coin"] = "collectible",
            ["mark_detector_star"] = "collectible",
            ["mark_p_fixablerobot"] = "collectible",
            ["mark_minigame_balloon"] = "collectible",
            ["mark_p_pazzle"] = "collectible",
            ["mark_sp_campfire"] = "teleport",
            ["mark_dg_blackbox"] = "poi",
            ["mark_p_recycler"] = "poi",
            ["mark_p_domain_depot"] = "poi",
            ["mark_map_rift"] = "poi",
            ["mark_dg_bossrush"] = "poi"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] DefaultEspCategories =
        ["chest", "mine", "plant", "collectible", "teleport", "enemy"];

    private static readonly string[] AllEspCategories =
        ["chest", "mine", "plant", "collectible", "teleport", "enemy", "poi"];

    private sealed record EspEntityRow(
        string Id,
        ulong? EntityId,
        string Category,
        string Source,
        string TemplateId,
        string Name,
        float X,
        float Y,
        float Z,
        float? Dist,
        string? TpPosId,
        string? MarkInstId);

    public static void MapTrainerEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/api/admin/trainer/state", async (
            HttpRequest req,
            AssetManager assets,
            SessionRegistry sessions,
            TrainerStateStore trainers,
            CancellationToken ct) =>
        {
            var onlineUids = GetSortedOnlineUids(sessions);
            var (ok, targetUid, error) = ResolveTargetUid(req.Query["uid"].ToString(), onlineUids);
            if (!ok)
                return Results.Json(new { ok = false, error }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var trainer = string.IsNullOrEmpty(targetUid)
                ? new PlayerTrainerState()
                : trainers.GetOrDefault(targetUid).Clone();

            object? playerPayload = null;
            var isOnline = false;
            if (!string.IsNullOrEmpty(targetUid))
            {
                await sessions.RunWithPlayerLockAsync(targetUid, () =>
                {
                    if (sessions.TryGet(targetUid, out var liveCtx) && liveCtx is not null && !liveCtx.IsSuperseded)
                    {
                        isOnline = true;
                        playerPayload = BuildLivePlayerPayload(liveCtx, assets);
                    }
                    return true;
                }, ct);
            }

            return Results.Json(new
            {
                ok = true,
                online = isOnline,
                uid = targetUid,
                onlineUids,
                trainer,
                player = playerPayload
            }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/trainer/state", async (
            HttpContext http,
            SessionRegistry sessions,
            TrainerStateStore trainers,
            SceneService sceneService,
            BattleAndDungeonHandlers battle,
            CancellationToken ct) =>
        {
            var (req, readErr) = await ReadOptionalJsonAsync<TrainerStatePatchRequest>(http.Request, ct);
            if (readErr is not null)
                return Results.Json(new { ok = false, error = readErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var onlineUids = GetSortedOnlineUids(sessions);
            var (uidOk, targetUid, uidErr, uidStatus) = ResolveTargetUid(req.Uid, onlineUids, allowAutoSelectMultiple: false);
            if (!uidOk)
                return Results.Json(new { ok = false, error = uidErr }, PrettyJsonOpts, statusCode: uidStatus);
            if (string.IsNullOrEmpty(targetUid))
            {
                return Results.Json(
                    new { ok = false, error = "No UID specified and no player is currently online." },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var state = trainers.GetOrCreate(targetUid);
            PlayerTrainerState snapshot;
            bool combatAttrsChanged;
            bool oneHitKillChanged;
            bool infiniteUltNewlyEnabled;
            bool godModeNewlyEnabled;
            bool infiniteStaminaNewlyEnabled;

            lock (state)
            {
                var prevGod = state.GodMode;
                var prevOhk = state.OneHitKill;
                var prevDmg = state.DamageMultiplier;
                var prevInfUlt = state.InfiniteUltimateSp;
                var prevInfStamina = state.InfiniteStamina;
                var prevCrit = state.CritRate100;

                if (req.GodMode.HasValue) state.GodMode = req.GodMode.Value;
                if (req.OneHitKill.HasValue) state.OneHitKill = req.OneHitKill.Value;
                if (req.DamageMultiplier.HasValue && double.IsFinite(req.DamageMultiplier.Value))
                    state.DamageMultiplier = req.DamageMultiplier.Value;
                if (req.InfiniteUltimateSp.HasValue) state.InfiniteUltimateSp = req.InfiniteUltimateSp.Value;
                if (req.InfiniteStamina.HasValue) state.InfiniteStamina = req.InfiniteStamina.Value;
                if (req.CritRate100.HasValue) state.CritRate100 = req.CritRate100.Value;
                if (req.AutoLootDrops.HasValue) state.AutoLootDrops = req.AutoLootDrops.Value;
                if (req.DropMultiplier.HasValue) state.DropMultiplier = req.DropMultiplier.Value;
                if (req.NoItemConsume.HasValue) state.NoItemConsume = req.NoItemConsume.Value;

                state.Clamp();
                snapshot = state.Clone();

                combatAttrsChanged =
                    snapshot.GodMode != prevGod ||
                    snapshot.OneHitKill != prevOhk ||
                    Math.Abs(snapshot.DamageMultiplier - prevDmg) > 1e-6 ||
                    snapshot.CritRate100 != prevCrit ||
                    snapshot.InfiniteUltimateSp != prevInfUlt;
                oneHitKillChanged = snapshot.OneHitKill != prevOhk;
                infiniteUltNewlyEnabled = !prevInfUlt && snapshot.InfiniteUltimateSp;
                godModeNewlyEnabled = !prevGod && snapshot.GodMode;
                infiniteStaminaNewlyEnabled = !prevInfStamina && snapshot.InfiniteStamina;
            }

            var isOnline = false;
            var syncedLive = false;
            await sessions.RunWithPlayerLockAsync(targetUid, async () =>
            {
                if (!sessions.TryGet(targetUid, out var liveCtx) || liveCtx is null || liveCtx.IsSuperseded)
                    return;

                isOnline = true;
                var revived = 0;
                if (infiniteUltNewlyEnabled)
                {
                    await battle.RefillUltimateSpAsync(liveCtx, false, ct);
                    syncedLive = true;
                }

                if (godModeNewlyEnabled)
                {
                    (_, revived) = await battle.HealAndReviveAllAsync(liveCtx, false, false, ct);
                    if (revived > 0)
                    {
                        sceneService.RespawnCharTeam(liveCtx);
                        await sceneService.SyncSelfSceneAsync(liveCtx, SELF_INFO_REASON_TYPE.SlrReviveDead, ct);
                    }
                    syncedLive = true;
                }

                if (combatAttrsChanged && revived == 0)
                {
                    await sceneService.SyncSelfSceneAsync(liveCtx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);
                    syncedLive = true;
                }

                if (oneHitKillChanged)
                {
                    await sceneService.RefreshVisibleObjectsAsync(liveCtx, ct, includeInteractives: false);
                    syncedLive = true;
                }

                if (infiniteStaminaNewlyEnabled &&
                    liveCtx.Player.Adventure.CurStamina < liveCtx.Player.Adventure.MaxStamina)
                {
                    var prevStamina = liveCtx.Player.Adventure.CurStamina;
                    var maxStamina = liveCtx.Player.Adventure.MaxStamina;
                    liveCtx.Player.Adventure.CurStamina = maxStamina;
                    var diff = (int)Math.Clamp((long)maxStamina - (long)prevStamina, int.MinValue, int.MaxValue);
                    await liveCtx.SendAsync(new SC_SYNC_STAMINA
                    {
                        CurStamina = maxStamina,
                        MaxStamina = maxStamina,
                        NextRecoverTime = liveCtx.Player.Adventure.NextRecoverTime,
                        Delta = diff
                    }, ct);
                    await liveCtx.SaveAsync(ct);
                    syncedLive = true;
                }
            }, ct);

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                online = isOnline,
                syncedLive,
                trainer = snapshot
            }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/trainer/teleport", async (
            HttpContext http,
            SessionRegistry sessions,
            GmCommandService gm,
            CancellationToken ct) =>
        {
            var (req, readErr) = await ReadOptionalJsonAsync<TrainerTeleportRequest>(http.Request, ct);
            if (readErr is not null)
            {
                return Results.Json(
                    new { ok = false, message = readErr, scene = (PlayerSceneData?)null },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var onlineUids = GetSortedOnlineUids(sessions);
            var (uidOk, targetUid, uidErr, uidStatus) = ResolveTargetUid(req.Uid, onlineUids, allowAutoSelectMultiple: false);
            if (!uidOk || string.IsNullOrEmpty(targetUid))
            {
                return Results.Json(
                    new { ok = false, message = uidErr ?? "No UID specified and no player is currently online.", scene = (PlayerSceneData?)null },
                    PrettyJsonOpts,
                    statusCode: uidOk ? StatusCodes.Status400BadRequest : uidStatus);
            }

            var targetSceneNumId = req.SceneNumId ?? req.LevelNumId;
            var targetSceneId = !string.IsNullOrWhiteSpace(req.SceneId) ? req.SceneId : req.LevelId;

            var (ok, message, scene) = await gm.TeleportPlayerAsync(
                targetUid,
                req.TpPosId,
                targetSceneNumId,
                targetSceneId,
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

        admin.MapPost("/api/admin/trainer/kill-nearby", async (
            HttpContext http,
            SessionRegistry sessions,
            BattleAndDungeonHandlers battle,
            CancellationToken ct) =>
        {
            var (req, readErr) = await ReadOptionalJsonAsync<TrainerKillNearbyRequest>(http.Request, ct);
            if (readErr is not null)
                return Results.Json(new { ok = false, error = readErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var (resolveOk, liveCtx, error, statusCode) = ResolveOnlineSession(req.Uid, sessions);
            if (!resolveOk || liveCtx is null)
                return Results.Json(new { ok = false, error }, PrettyJsonOpts, statusCode: statusCode);

            var radius = req.Radius is { } r && float.IsFinite(r) && r > 0f
                ? Math.Clamp(r, 0.5f, 10000f)
                : 50f;
            var maxCount = Math.Clamp(req.MaxCount ?? 100, 1, 500);
            var grantDrops = req.GrantDrops ?? true;

            var targetUid = liveCtx.Uid;
            var (foundOnline, killedCount, killedIds, goldGranted, advExpGranted) =
                await sessions.RunWithPlayerLockAsync(targetUid, async () =>
                {
                    if (!sessions.TryGet(targetUid, out var currentCtx) || currentCtx is null || currentCtx.IsSuperseded)
                        return (false, 0, new List<ulong>(), 0L, 0L);

                    var res = await battle.KillNearbyEnemiesAsync(currentCtx, radius, maxCount, grantDrops, ct);
                    return (true, res.KilledCount, res.KilledIds, res.GoldGranted, res.AdvExpGranted);
                }, ct);

            if (!foundOnline)
                return Results.Json(new { ok = false, error = $"Player '{targetUid}' is not online." }, PrettyJsonOpts, statusCode: StatusCodes.Status404NotFound);

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                radius,
                maxCount,
                grantDrops,
                killedCount,
                killedIds,
                goldGranted,
                advExpGranted
            }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/trainer/skip-mission", async (
            HttpContext http,
            SessionRegistry sessions,
            MissionAndDialogHandlers missions,
            CancellationToken ct) =>
        {
            var (req, readErr) = await ReadOptionalJsonAsync<TrainerSkipMissionRequest>(http.Request, ct);
            if (readErr is not null)
                return Results.Json(new { ok = false, error = readErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var (resolveOk, liveCtx, error, statusCode) = ResolveOnlineSession(req.Uid, sessions);
            if (!resolveOk || liveCtx is null)
                return Results.Json(new { ok = false, error }, PrettyJsonOpts, statusCode: statusCode);

            var mode = string.IsNullOrWhiteSpace(req.Mode)
                ? "mission"
                : req.Mode.Trim().ToLowerInvariant();
            if (mode is not ("mission" or "quest" or "all_active"))
            {
                return Results.Json(
                    new { ok = false, error = $"Invalid mode '{req.Mode}': expected 'mission', 'quest', or 'all_active'." },
                    PrettyJsonOpts,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var targetUid = liveCtx.Uid;
            var (foundOnline, completedMissions, completedQuests, nextQuestId, rewards) =
                await sessions.RunWithPlayerLockAsync(targetUid, async () =>
                {
                    if (!sessions.TryGet(targetUid, out var currentCtx) || currentCtx is null || currentCtx.IsSuperseded)
                        return (false, new List<string>(), new List<string>(), (string?)null, new List<(string Id, long Count)>());

                    var res = await missions.ForceSkipMissionAsync(currentCtx, req.MissionId, mode, ct);
                    return (true, res.CompletedMissions, res.CompletedQuests, res.NextQuestId, res.Rewards);
                }, ct);

            if (!foundOnline)
                return Results.Json(new { ok = false, error = $"Player '{targetUid}' is not online." }, PrettyJsonOpts, statusCode: StatusCodes.Status404NotFound);

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                mode,
                completedMissions,
                completedQuests,
                nextQuestId,
                rewards = rewards.Select(r => new { id = r.Id, count = r.Count }).ToList()
            }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/trainer/esp-entities", async (
            HttpRequest req,
            AssetManager assets,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            var onlineUids = GetSortedOnlineUids(sessions);
            var (uidOk, targetUid, uidErr) = ResolveTargetUid(req.Query["uid"].ToString(), onlineUids);
            if (!uidOk)
                return Results.Json(new { ok = false, error = uidErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var sceneNumId = 0;
            var sceneNumRaw = req.Query["sceneNumId"].ToString().Trim();
            if (!string.IsNullOrEmpty(sceneNumRaw))
            {
                if (!int.TryParse(sceneNumRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out sceneNumId) || sceneNumId <= 0)
                    return Results.Json(new { ok = false, error = $"Invalid sceneNumId '{sceneNumRaw}'." }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);
            }

            var isOnline = false;
            var liveSceneNumId = 0;
            var hasPlayerPos = false;
            var playerPos = new Vec3(0f, 0f, 0f);
            HashSet<ulong>? killedEnemies = null;

            if (!string.IsNullOrEmpty(targetUid))
            {
                await sessions.RunWithPlayerLockAsync(targetUid, () =>
                {
                    if (sessions.TryGet(targetUid, out var liveCtx) && liveCtx is not null && !liveCtx.IsSuperseded)
                    {
                        isOnline = true;
                        liveSceneNumId = liveCtx.Player.Scene.LevelId;
                        if (sceneNumId <= 0)
                            sceneNumId = liveSceneNumId;
                        if (sceneNumId > 0 && liveSceneNumId == sceneNumId)
                        {
                            hasPlayerPos = true;
                            playerPos = SceneService.GetLiveLeaderPosition(liveCtx);
                            killedEnemies = liveCtx.Level.GetKilledEnemiesSnapshot();
                        }
                    }
                    return true;
                }, ct);
            }

            var sceneId = sceneNumId > 0 && assets.LevelsByNumId.TryGetValue(sceneNumId, out var lv) ? lv.Id : "";
            var domain = sceneNumId > 0 ? assets.ResolveDomainForLevel(sceneNumId) : "";

            var detail = req.Query["detail"].ToString().Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(detail))
                detail = "marks";
            var includeNodes = detail == "nodes";

            var limit = 1500;
            if (int.TryParse(req.Query["limit"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLimit))
                limit = Math.Clamp(parsedLimit, 1, 3000);

            var radius = 0f;
            if (float.TryParse(req.Query["radius"].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedRadius) &&
                float.IsFinite(parsedRadius) &&
                parsedRadius > 0f)
            {
                radius = parsedRadius;
            }

            var categories = ParseEspCategories(req.Query["categories"].ToString());

            var rows = new List<EspEntityRow>();
            var seenEntityIds = new HashSet<ulong>();
            var countsByCategory = new Dictionary<string, int>(StringComparer.Ordinal);

            float? ComputeDist(float x, float y, float z)
            {
                if (!hasPlayerPos)
                    return null;
                var dx = x - playerPos.X;
                var dy = y - playerPos.Y;
                var dz = z - playerPos.Z;
                return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            }

            void AddRow(EspEntityRow row)
            {
                if (radius > 0f && row.Dist.HasValue && row.Dist.Value > radius)
                    return;
                rows.Add(row);
                countsByCategory[row.Category] = countsByCategory.GetValueOrDefault(row.Category) + 1;
            }

            if (sceneNumId > 0)
            {
                if (assets.MapMarksBySceneNumId.TryGetValue(sceneNumId, out var marks))
                {
                    foreach (var mark in marks)
                    {
                        var bd = mark.BasicData;
                        if (bd is null)
                            continue;

                        var templateId = bd.TemplateId ?? "";
                        if (!MarkCategoryMap.TryGetValue(templateId, out var category) || !categories.Contains(category))
                            continue;

                        var markInstId = bd.MarkInstId ?? "";
                        ulong? numericId = null;
                        if (ulong.TryParse(markInstId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedId))
                        {
                            numericId = parsedId;
                            seenEntityIds.Add(parsedId);
                        }

                        var px = bd.Pos.X;
                        var py = bd.Pos.Y;
                        var pz = bd.Pos.Z;
                        var dist = ComputeDist(px, py, pz);

                        string? tpPosId = null;
                        if (category == "teleport" && !string.IsNullOrEmpty(markInstId))
                        {
                            var candidateTpId = $"TpForMap_ent_{markInstId}";
                            if (assets.TeleportValidations.ContainsKey(candidateTpId))
                                tpPosId = candidateTpId;
                        }

                        var displayName = ResolveMarkDisplayName(assets, templateId);
                        AddRow(new EspEntityRow(
                            Id: string.IsNullOrEmpty(markInstId) ? $"{templateId}@{px:0.#},{py:0.#},{pz:0.#}" : markInstId,
                            EntityId: numericId,
                            Category: category,
                            Source: "mark",
                            TemplateId: templateId,
                            Name: displayName,
                            X: px,
                            Y: py,
                            Z: pz,
                            Dist: dist,
                            TpPosId: tpPosId,
                            MarkInstId: string.IsNullOrEmpty(markInstId) ? null : markInstId));
                    }
                }

                if (includeNodes &&
                    (categories.Contains("chest") || categories.Contains("mine") || categories.Contains("plant")) &&
                    assets.InteractivesByLevelId.TryGetValue(sceneNumId, out var interactives))
                {
                    foreach (var (entityId, info) in interactives)
                    {
                        if (seenEntityIds.Contains(entityId))
                            continue;

                        var detailId = info.DetailId ?? "";
                        var category = ClassifyInteractiveCategory(detailId);
                        if (category is null || !categories.Contains(category))
                            continue;

                        if (!seenEntityIds.Add(entityId))
                            continue;

                        var px = info.Position.X;
                        var py = info.Position.Y;
                        var pz = info.Position.Z;
                        var dist = ComputeDist(px, py, pz);

                        AddRow(new EspEntityRow(
                            Id: entityId.ToString(CultureInfo.InvariantCulture),
                            EntityId: entityId,
                            Category: category,
                            Source: "node",
                            TemplateId: detailId,
                            Name: ResolveMarkDisplayName(assets, detailId),
                            X: px,
                            Y: py,
                            Z: pz,
                            Dist: dist,
                            TpPosId: null,
                            MarkInstId: null));
                    }
                }

                if (categories.Contains("enemy") && assets.EnemiesByLevelId.TryGetValue(sceneNumId, out var enemies))
                {
                    foreach (var (entityId, info) in enemies)
                    {
                        if (killedEnemies is not null && killedEnemies.Contains(entityId))
                            continue;

                        var detailId = info.DetailId ?? "";
                        var px = info.Position.X;
                        var py = info.Position.Y;
                        var pz = info.Position.Z;
                        var dist = ComputeDist(px, py, pz);

                        AddRow(new EspEntityRow(
                            Id: entityId.ToString(CultureInfo.InvariantCulture),
                            EntityId: entityId,
                            Category: "enemy",
                            Source: "enemy",
                            TemplateId: detailId,
                            Name: string.IsNullOrEmpty(detailId) ? "enemy" : detailId,
                            X: px,
                            Y: py,
                            Z: pz,
                            Dist: dist,
                            TpPosId: null,
                            MarkInstId: null));
                    }
                }
            }

            if (hasPlayerPos)
            {
                rows.Sort((a, b) =>
                {
                    var cmp = (a.Dist ?? float.MaxValue).CompareTo(b.Dist ?? float.MaxValue);
                    return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
                });
            }
            else
            {
                rows.Sort((a, b) =>
                {
                    var cmp = string.Compare(a.Category, b.Category, StringComparison.Ordinal);
                    return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
                });
            }

            var totalMatched = rows.Count;
            var entities = totalMatched > limit ? rows.Take(limit).ToList() : rows;

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                online = isOnline,
                sceneNumId,
                sceneId,
                domain,
                detail,
                radius = radius > 0f ? radius : (float?)null,
                playerPosition = hasPlayerPos ? new { x = playerPos.X, y = playerPos.Y, z = playerPos.Z } : null,
                totalMatched,
                returnedCount = entities.Count,
                countsByCategory,
                entities
            }, PrettyJsonOpts);
        });

        admin.MapGet("/api/admin/trainer/teleports", async (
            HttpRequest req,
            AssetManager assets,
            IPlayerStore store,
            SessionRegistry sessions,
            CancellationToken ct) =>
        {
            var onlineUids = GetSortedOnlineUids(sessions);
            var (uidOk, targetUid, uidErr) = ResolveTargetUid(req.Query["uid"].ToString(), onlineUids);
            if (!uidOk)
                return Results.Json(new { ok = false, error = uidErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var isOnline = false;
            var currentSceneNumId = 0;
            var hasPlayerPos = false;
            var playerPos = new Vec3(0f, 0f, 0f);
            List<SceneBookmarkRecord> bookmarks = [];

            if (!string.IsNullOrEmpty(targetUid))
            {
                await sessions.RunWithPlayerLockAsync(targetUid, async () =>
                {
                    if (sessions.TryGet(targetUid, out var liveCtx) && liveCtx is not null && !liveCtx.IsSuperseded)
                    {
                        isOnline = true;
                        currentSceneNumId = liveCtx.Player.Scene.LevelId;
                        hasPlayerPos = currentSceneNumId > 0;
                        if (hasPlayerPos)
                            playerPos = SceneService.GetLiveLeaderPosition(liveCtx);
                        bookmarks = CloneBookmarks(liveCtx.Player.Sandbox?.Bookmarks);
                    }
                    else if (await store.ExistsAsync(targetUid, ct))
                    {
                        var offline = await store.LoadOrCreateAsync(targetUid, assets, ct);
                        currentSceneNumId = offline.Scene.LevelId;
                        bookmarks = CloneBookmarks(offline.Sandbox?.Bookmarks);
                    }
                }, ct);
            }

            var currentSceneId = currentSceneNumId > 0 && assets.LevelsByNumId.TryGetValue(currentSceneNumId, out var curLv)
                ? curLv.Id
                : "";

            var includeAll = ParseBoolQuery(req.Query["includeAll"].ToString());
            var query = req.Query["q"].ToString().Trim();
            var levelFilter = req.Query["level"].ToString().Trim();

            int? filterSceneNum = null;
            string? filterSceneStr = null;
            var sceneNumRaw = req.Query["sceneNumId"].ToString().Trim();
            if (!string.IsNullOrEmpty(sceneNumRaw))
            {
                if (!int.TryParse(sceneNumRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSceneNum) || parsedSceneNum <= 0)
                    return Results.Json(new { ok = false, error = $"Invalid sceneNumId '{sceneNumRaw}'." }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);
                filterSceneNum = parsedSceneNum;
                if (assets.LevelsByNumId.TryGetValue(parsedSceneNum, out var lvBySceneNum))
                    filterSceneStr = lvBySceneNum.Id;
            }
            else if (!string.IsNullOrEmpty(levelFilter))
            {
                if (int.TryParse(levelFilter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLvNum))
                {
                    filterSceneNum = parsedLvNum;
                    if (assets.LevelsByNumId.TryGetValue(parsedLvNum, out var lvByNum))
                        filterSceneStr = lvByNum.Id;
                }
                else if (assets.LevelsByStrId.TryGetValue(levelFilter, out var lvByStr))
                {
                    filterSceneStr = lvByStr.Id;
                    filterSceneNum = lvByStr.IdNum;
                }
            }

            var teleports = assets.TeleportValidations.Values
                .Where(tp => includeAll || tp.TeleportReason is 2 or 23)
                .Select(tp =>
                {
                    var sid = tp.SceneId ?? "";
                    var lvNum = !string.IsNullOrEmpty(sid) && assets.LevelsByStrId.TryGetValue(sid, out var lv)
                        ? lv.IdNum
                        : 0;
                    var domain = lvNum > 0
                        ? assets.ResolveDomainForLevel(lvNum)
                        : (!string.IsNullOrEmpty(sid) ? assets.ResolveDomainForLevel(sid) : "");
                    float? dist = null;
                    if (hasPlayerPos && lvNum == currentSceneNumId)
                    {
                        var dx = tp.Position.X - playerPos.X;
                        var dy = tp.Position.Y - playerPos.Y;
                        var dz = tp.Position.Z - playerPos.Z;
                        dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                    }
                    return (tp, sid, lvNum, domain, dist);
                })
                .Where(x =>
                {
                    if (!string.IsNullOrEmpty(sceneNumRaw))
                    {
                        if (x.lvNum != filterSceneNum!.Value)
                            return false;
                    }
                    else if (!string.IsNullOrEmpty(levelFilter))
                    {
                        var matchLevel =
                            (filterSceneNum.HasValue && x.lvNum == filterSceneNum.Value) ||
                            (!string.IsNullOrEmpty(filterSceneStr) && string.Equals(x.sid, filterSceneStr, StringComparison.OrdinalIgnoreCase)) ||
                            x.sid.Contains(levelFilter, StringComparison.OrdinalIgnoreCase) ||
                            (x.lvNum > 0 && string.Equals(x.lvNum.ToString(CultureInfo.InvariantCulture), levelFilter, StringComparison.Ordinal));
                        if (!matchLevel)
                            return false;
                    }

                    if (!string.IsNullOrEmpty(query))
                    {
                        var matchQuery =
                            x.tp.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            x.sid.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            x.domain.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            (x.lvNum > 0 && x.lvNum.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase));
                        if (!matchQuery)
                            return false;
                    }

                    return true;
                })
                .OrderBy(x => x.lvNum == currentSceneNumId && currentSceneNumId > 0 ? 0 : 1)
                .ThenBy(x => x.tp.TeleportReason)
                .ThenBy(x => x.lvNum)
                .ThenBy(x => x.tp.Id, StringComparer.Ordinal)
                .Select(x => new
                {
                    tpPosId = x.tp.Id,
                    id = x.tp.Id,
                    teleportReason = x.tp.TeleportReason,
                    sceneId = x.sid,
                    sceneNumId = x.lvNum,
                    domain = x.domain,
                    x = x.tp.Position.X,
                    y = x.tp.Position.Y,
                    z = x.tp.Position.Z,
                    dist = x.dist
                })
                .ToList();

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                online = isOnline,
                currentSceneNumId,
                currentSceneId,
                includeAll,
                teleports,
                bookmarks
            }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/trainer/full-ultimate", async (
            HttpContext http,
            SessionRegistry sessions,
            BattleAndDungeonHandlers battle,
            CancellationToken ct) =>
        {
            var (req, readErr) = await ReadOptionalJsonAsync<TrainerFullUltimateRequest>(http.Request, ct);
            if (readErr is not null)
                return Results.Json(new { ok = false, error = readErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var (resolveOk, liveCtx, error, statusCode) = ResolveOnlineSession(req.Uid, sessions);
            if (!resolveOk || liveCtx is null)
                return Results.Json(new { ok = false, error }, PrettyJsonOpts, statusCode: statusCode);

            var allChars = req.AllChars ?? false;
            var targetUid = liveCtx.Uid;
            var (foundOnline, refilledCount) = await sessions.RunWithPlayerLockAsync(targetUid, async () =>
            {
                if (!sessions.TryGet(targetUid, out var currentCtx) || currentCtx is null || currentCtx.IsSuperseded)
                    return (false, 0);
                var count = await battle.RefillUltimateSpAsync(currentCtx, allChars, ct);
                return (true, count);
            }, ct);

            if (!foundOnline)
                return Results.Json(new { ok = false, error = $"Player '{targetUid}' is not online." }, PrettyJsonOpts, statusCode: StatusCodes.Status404NotFound);

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                allChars,
                refilledCount
            }, PrettyJsonOpts);
        });

        admin.MapPost("/api/admin/trainer/heal-all", async (
            HttpContext http,
            SessionRegistry sessions,
            SceneService sceneService,
            BattleAndDungeonHandlers battle,
            CancellationToken ct) =>
        {
            var (req, readErr) = await ReadOptionalJsonAsync<TrainerHealAllRequest>(http.Request, ct);
            if (readErr is not null)
                return Results.Json(new { ok = false, error = readErr }, PrettyJsonOpts, statusCode: StatusCodes.Status400BadRequest);

            var (resolveOk, liveCtx, error, statusCode) = ResolveOnlineSession(req.Uid, sessions);
            if (!resolveOk || liveCtx is null)
                return Results.Json(new { ok = false, error }, PrettyJsonOpts, statusCode: statusCode);

            var restoreSp = req.RestoreSp ?? true;
            var allChars = req.AllChars ?? true;
            var targetUid = liveCtx.Uid;
            var (foundOnline, healedCount, revivedCount) = await sessions.RunWithPlayerLockAsync(targetUid, async () =>
            {
                if (!sessions.TryGet(targetUid, out var currentCtx) || currentCtx is null || currentCtx.IsSuperseded)
                    return (false, 0, 0);

                var (healed, revived) = await battle.HealAndReviveAllAsync(currentCtx, restoreSp, allChars, ct);
                if (revived > 0)
                {
                    sceneService.RespawnCharTeam(currentCtx);
                    await sceneService.SyncSelfSceneAsync(currentCtx, SELF_INFO_REASON_TYPE.SlrReviveDead, ct);
                }
                return (true, healed, revived);
            }, ct);

            if (!foundOnline)
                return Results.Json(new { ok = false, error = $"Player '{targetUid}' is not online." }, PrettyJsonOpts, statusCode: StatusCodes.Status404NotFound);

            return Results.Json(new
            {
                ok = true,
                uid = targetUid,
                restoreSp,
                allChars,
                healedCount,
                revivedCount
            }, PrettyJsonOpts);
        });
    }

    private static List<SceneBookmarkRecord> CloneBookmarks(List<SceneBookmarkRecord>? source)
    {
        if (source is null || source.Count == 0)
            return [];

        return source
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
    }

    private static List<string> GetSortedOnlineUids(SessionRegistry sessions) =>
        sessions.OnlineUids.OrderBy(u => u, StringComparer.Ordinal).ToList();

    private static (bool Ok, string Uid, string? Error) ResolveTargetUid(string? requestedUid, IReadOnlyList<string> onlineUids)
    {
        var (ok, uid, err, _) = ResolveTargetUid(requestedUid, onlineUids, allowAutoSelectMultiple: true);
        return (ok, uid, err);
    }

    private static (bool Ok, string Uid, string? Error, int StatusCode) ResolveTargetUid(
        string? requestedUid,
        IReadOnlyList<string> onlineUids,
        bool allowAutoSelectMultiple)
    {
        if (!string.IsNullOrWhiteSpace(requestedUid))
        {
            var trimmed = requestedUid.Trim();
            if (!GmCommandService.IsValidUid(trimmed))
                return (false, "", $"Invalid UID '{trimmed}': must be 1..16 ASCII alphanumeric characters.", StatusCodes.Status400BadRequest);
            return (true, trimmed, null, StatusCodes.Status200OK);
        }

        if (!allowAutoSelectMultiple && onlineUids.Count > 1)
        {
            return (false, "", "Multiple players are online; specify 'uid' explicitly.", StatusCodes.Status409Conflict);
        }

        return (true, onlineUids.Count > 0 ? onlineUids[0] : "", null, StatusCodes.Status200OK);
    }

    private static (bool Ok, PlayerSessionContext? Ctx, string? Error, int StatusCode) ResolveOnlineSession(
        string? requestedUid,
        SessionRegistry sessions)
    {
        var onlineUids = GetSortedOnlineUids(sessions);
        var (uidOk, targetUid, uidErr, uidStatus) = ResolveTargetUid(requestedUid, onlineUids, allowAutoSelectMultiple: false);
        if (!uidOk)
            return (false, null, uidErr, uidStatus);
        if (string.IsNullOrEmpty(targetUid))
            return (false, null, "No player is currently online.", StatusCodes.Status404NotFound);
        if (!sessions.TryGet(targetUid, out var liveCtx) || liveCtx is null)
            return (false, null, $"Player '{targetUid}' is not online.", StatusCodes.Status404NotFound);

        return (true, liveCtx, null, StatusCodes.Status200OK);
    }

    private static object BuildLivePlayerPayload(PlayerSessionContext liveCtx, AssetManager assets)
    {
        var player = liveCtx.Player;
        var sceneNumId = player.Scene.LevelId;
        var sceneId = assets.LevelsByNumId.TryGetValue(sceneNumId, out var lv) ? lv.Id : "";
        var pos = SceneService.GetLiveLeaderPosition(liveCtx);
        var rot = SceneService.GetLiveLeaderRotation(liveCtx);

        var mission = player.Mission ?? new PlayerMissionData();
        var activeMissions = mission.Missions.Values
            .Where(m => m.State == 2)
            .Select(m => m.MissionId)
            .Where(id => !string.IsNullOrEmpty(id))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
        var activeQuests = mission.ActiveQuests.Values
            .Where(q => q.State == 2)
            .OrderBy(q => q.QuestId, StringComparer.Ordinal)
            .Select(q => new { questId = q.QuestId, missionId = q.MissionId })
            .ToList();

        var sandbox = player.Sandbox ?? new PlayerSandboxData();
        var statMult = Math.Clamp(sandbox.CharStatMultiplier <= 0 ? 1.0 : sandbox.CharStatMultiplier, 0.1, 100.0);

        var sceneObjsByCharId = new Dictionary<ulong, SceneObject>();
        foreach (var obj in liveCtx.Level.Objects)
        {
            var objId = obj.CharObjId != 0 ? obj.CharObjId : obj.NetId;
            sceneObjsByCharId.TryAdd(objId, obj);
        }

        var charBag = player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        var teamRecord = teamIdx >= 0 && teamIdx < charBag.Teams.Count ? charBag.Teams[teamIdx] : null;
        var leaderObjId = teamRecord?.LeaderObjId ?? 0UL;
        var team = new List<object>();

        if (teamRecord is not null)
        {
            foreach (var charObjId in teamRecord.CharObjIds)
            {
                var chRecord = charBag.FindByObjId(charObjId);
                sceneObjsByCharId.TryGetValue(charObjId, out var sceneObj);
                if (chRecord is null && sceneObj is null)
                    continue;

                var templateNumId = sceneObj?.TemplateId ?? chRecord!.TemplateId;
                var level = sceneObj?.Level ?? chRecord!.Level;
                var breakStage = (int)(chRecord?.Talents.CharBreak ?? 0u);
                var templateId = assets.CharNumToStr.TryGetValue(templateNumId, out var tmplStr)
                    ? tmplStr
                    : templateNumId.ToString(CultureInfo.InvariantCulture);

                var maxHp = ComputeScaledMaxHp(assets, templateId, level, breakStage, statMult);
                var rawHp = sceneObj?.Hp ?? chRecord!.Hp;
                var isDead = chRecord?.IsDead ?? false;
                double hp;
                if (isDead)
                {
                    hp = 0.0;
                }
                else
                {
                    var scaledHp = rawHp * statMult;
                    hp = maxHp > 0.0 ? Math.Min(scaledHp, maxHp) : scaledHp;
                }

                var (charName, charEngName) = assets.ResolveCharacterNames(templateId);
                team.Add(new
                {
                    objId = charObjId,
                    templateId,
                    name = charName,
                    engName = charEngName,
                    level,
                    hp,
                    maxHp,
                    ultimateSp = chRecord?.UltimateSp ?? 0f,
                    isDead,
                    isLeader = charObjId == leaderObjId
                });
            }
        }

        return new
        {
            sceneNumId,
            sceneId,
            position = new { x = pos.X, y = pos.Y, z = pos.Z },
            rotation = new { x = rot.X, y = rot.Y, z = rot.Z },
            adventureLevel = player.Adventure.Level,
            worldLevel = player.Adventure.WorldLevel,
            curStamina = player.Adventure.CurStamina,
            maxStamina = player.Adventure.MaxStamina,
            trackMissionId = mission.TrackMissionId,
            activeMissions,
            activeQuests,
            team
        };
    }

    private static double ComputeScaledMaxHp(
        AssetManager assets,
        string templateId,
        int level,
        int breakStage,
        double statMult)
    {
        if (!assets.Characters.TryGetValue(templateId, out var charData) || charData.Attributes.Count == 0)
            return 0.0;

        AttributeDataPack? exactMatch = null;
        AttributeDataPack? levelMatch = null;
        foreach (var pack in charData.Attributes)
        {
            var packLevel = -1;
            foreach (var attr in pack.Attribute.Attrs)
            {
                if (attr.AttrType == 0)
                {
                    packLevel = (int)Math.Round(attr.AttrValue);
                    break;
                }
            }

            if (packLevel == level)
            {
                levelMatch = pack;
                if (pack.BreakStage == breakStage)
                {
                    exactMatch = pack;
                    break;
                }
            }
        }

        var selected = exactMatch
            ?? levelMatch
            ?? charData.Attributes[Math.Clamp(level - 1, 0, charData.Attributes.Count - 1)];

        foreach (var attr in selected.Attribute.Attrs)
        {
            if (attr.AttrType == EndfieldConstants.AttrMaxHp && attr.AttrValue > 0.0)
                return attr.AttrValue * statMult;
        }

        return 0.0;
    }

    private static HashSet<string> ParseEspCategories(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new HashSet<string>(DefaultEspCategories, StringComparer.Ordinal);

        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (token.ToLowerInvariant())
            {
                case "all":
                    foreach (var cat in AllEspCategories)
                        set.Add(cat);
                    break;
                case "chest" or "chests":
                    set.Add("chest");
                    break;
                case "mine" or "mines":
                    set.Add("mine");
                    break;
                case "plant" or "plants":
                    set.Add("plant");
                    break;
                case "collectible" or "collectibles":
                    set.Add("collectible");
                    break;
                case "teleport" or "teleports":
                    set.Add("teleport");
                    break;
                case "enemy" or "enemies":
                    set.Add("enemy");
                    break;
                case "poi" or "pois":
                    set.Add("poi");
                    break;
            }
        }

        return set;
    }

    private static string? ClassifyInteractiveCategory(string? detailId)
    {
        if (string.IsNullOrEmpty(detailId))
            return null;
        if (detailId.StartsWith("int_trchest_", StringComparison.OrdinalIgnoreCase))
            return "chest";
        if (detailId.StartsWith("int_doodad_spcstone", StringComparison.OrdinalIgnoreCase) ||
            detailId.StartsWith("int_doodad_core_spcstone", StringComparison.OrdinalIgnoreCase))
            return "mine";
        if (detailId.StartsWith("int_doodad_core_plant", StringComparison.OrdinalIgnoreCase) ||
            detailId.StartsWith("int_doodad_crylplant", StringComparison.OrdinalIgnoreCase) ||
            detailId.StartsWith("int_doodad_grass_spc", StringComparison.OrdinalIgnoreCase))
            return "plant";
        return null;
    }

    private static string ResolveMarkDisplayName(AssetManager assets, string templateId)
    {
        if (!string.IsNullOrEmpty(templateId) &&
            assets.Extracted.MapMarkTemps.TryGetValue(templateId, out var temp) &&
            !string.IsNullOrWhiteSpace(temp.Name?.Text))
        {
            return temp.Name!.Text;
        }

        return templateId;
    }

    private static bool ParseBoolQuery(string raw) =>
        raw.Equals("true", StringComparison.OrdinalIgnoreCase) ||
        raw.Equals("1", StringComparison.Ordinal) ||
        raw.Equals("yes", StringComparison.OrdinalIgnoreCase);

    private static async Task<(T Value, string? Error)> ReadOptionalJsonAsync<T>(HttpRequest req, CancellationToken ct)
        where T : class, new()
    {
        if (req.ContentLength == 0)
            return (new T(), null);

        try
        {
            using var reader = new StreamReader(req.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
            var raw = await reader.ReadToEndAsync(ct);
            if (string.IsNullOrWhiteSpace(raw))
                return (new T(), null);

            var parsed = JsonSerializer.Deserialize<T>(raw, ReadJsonOpts);
            return (parsed ?? new T(), null);
        }
        catch (JsonException ex)
        {
            return (new T(), $"Invalid JSON: {ex.Message}");
        }
    }
}
