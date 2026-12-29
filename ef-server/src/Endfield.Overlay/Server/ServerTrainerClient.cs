using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Endfield.Overlay.Server;

public sealed class TrainerStateDto
{
    [JsonPropertyName("godMode")] public bool GodMode { get; set; }
    [JsonPropertyName("oneHitKill")] public bool OneHitKill { get; set; }
    [JsonPropertyName("damageMultiplier")] public double DamageMultiplier { get; set; } = 1.0;
    [JsonPropertyName("infiniteUltimateSp")] public bool InfiniteUltimateSp { get; set; }
    [JsonPropertyName("infiniteStamina")] public bool InfiniteStamina { get; set; }
    [JsonPropertyName("critRate100")] public bool CritRate100 { get; set; }
    [JsonPropertyName("autoLootDrops")] public bool AutoLootDrops { get; set; }
    [JsonPropertyName("dropMultiplier")] public int DropMultiplier { get; set; } = 1;
    [JsonPropertyName("noItemConsume")] public bool NoItemConsume { get; set; }
}

public sealed class TrainerStatePatch
{
    [JsonPropertyName("uid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Uid { get; set; }

    [JsonPropertyName("godMode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? GodMode { get; set; }

    [JsonPropertyName("oneHitKill")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OneHitKill { get; set; }

    [JsonPropertyName("damageMultiplier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DamageMultiplier { get; set; }

    [JsonPropertyName("infiniteUltimateSp")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InfiniteUltimateSp { get; set; }

    [JsonPropertyName("infiniteStamina")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InfiniteStamina { get; set; }

    [JsonPropertyName("critRate100")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CritRate100 { get; set; }

    [JsonPropertyName("autoLootDrops")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoLootDrops { get; set; }

    [JsonPropertyName("dropMultiplier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DropMultiplier { get; set; }

    [JsonPropertyName("noItemConsume")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NoItemConsume { get; set; }
}

public sealed class Vec3Dto
{
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }
}

public sealed class ActiveQuestDto
{
    [JsonPropertyName("questId")] public string QuestId { get; set; } = "";
    [JsonPropertyName("missionId")] public string MissionId { get; set; } = "";
}

public sealed class TeamMemberDto
{
    [JsonPropertyName("objId")] public ulong ObjId { get; set; }
    [JsonPropertyName("templateId")] public string TemplateId { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("hp")] public double Hp { get; set; }
    [JsonPropertyName("maxHp")] public double MaxHp { get; set; }
    [JsonPropertyName("ultimateSp")] public float UltimateSp { get; set; }
    [JsonPropertyName("isDead")] public bool IsDead { get; set; }
    [JsonPropertyName("isLeader")] public bool IsLeader { get; set; }
}

public sealed class LivePlayerDto
{
    [JsonPropertyName("sceneNumId")] public int SceneNumId { get; set; }
    [JsonPropertyName("sceneId")] public string SceneId { get; set; } = "";
    [JsonPropertyName("position")] public Vec3Dto? Position { get; set; }
    [JsonPropertyName("rotation")] public Vec3Dto? Rotation { get; set; }
    [JsonPropertyName("adventureLevel")] public int AdventureLevel { get; set; }
    [JsonPropertyName("worldLevel")] public int WorldLevel { get; set; }
    [JsonPropertyName("curStamina")] public long CurStamina { get; set; }
    [JsonPropertyName("maxStamina")] public long MaxStamina { get; set; }
    [JsonPropertyName("trackMissionId")] public string? TrackMissionId { get; set; }
    [JsonPropertyName("activeMissions")] public List<string> ActiveMissions { get; set; } = [];
    [JsonPropertyName("activeQuests")] public List<ActiveQuestDto> ActiveQuests { get; set; } = [];
    [JsonPropertyName("team")] public List<TeamMemberDto> Team { get; set; } = [];
}

public sealed class TrainerStateResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("online")] public bool Online { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("onlineUids")] public List<string> OnlineUids { get; set; } = [];
    [JsonPropertyName("trainer")] public TrainerStateDto Trainer { get; set; } = new();
    [JsonPropertyName("player")] public LivePlayerDto? Player { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public sealed class EspEntityDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("entityId")] public ulong? EntityId { get; set; }
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("templateId")] public string TemplateId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }
    [JsonPropertyName("dist")] public float? Dist { get; set; }
    [JsonPropertyName("tpPosId")] public string? TpPosId { get; set; }
    [JsonPropertyName("markInstId")] public string? MarkInstId { get; set; }
}

public sealed class EspEntitiesResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("online")] public bool Online { get; set; }
    [JsonPropertyName("sceneNumId")] public int SceneNumId { get; set; }
    [JsonPropertyName("sceneId")] public string SceneId { get; set; } = "";
    [JsonPropertyName("domain")] public string Domain { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "marks";
    [JsonPropertyName("totalMatched")] public int TotalMatched { get; set; }
    [JsonPropertyName("returnedCount")] public int ReturnedCount { get; set; }
    [JsonPropertyName("countsByCategory")] public Dictionary<string, int> CountsByCategory { get; set; } = new();
    [JsonPropertyName("entities")] public List<EspEntityDto> Entities { get; set; } = [];
}

public sealed class TeleportPointDto
{
    [JsonPropertyName("tpPosId")] public string TpPosId { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("teleportReason")] public int TeleportReason { get; set; }
    [JsonPropertyName("sceneId")] public string SceneId { get; set; } = "";
    [JsonPropertyName("sceneNumId")] public int SceneNumId { get; set; }
    [JsonPropertyName("domain")] public string Domain { get; set; } = "";
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }
    [JsonPropertyName("dist")] public float? Dist { get; set; }
}

public sealed class TrainerTeleportsResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("online")] public bool Online { get; set; }
    [JsonPropertyName("currentSceneNumId")] public int CurrentSceneNumId { get; set; }
    [JsonPropertyName("currentSceneId")] public string CurrentSceneId { get; set; } = "";
    [JsonPropertyName("includeAll")] public bool IncludeAll { get; set; }
    [JsonPropertyName("teleports")] public List<TeleportPointDto> Teleports { get; set; } = [];
}

public sealed record ServerStatusSnapshot(
    bool Reachable,
    TrainerStateResponse? State,
    DateTimeOffset LastPollUtc,
    string PollError);

public sealed record ActionFeedback(
    bool IsError,
    string Message,
    DateTimeOffset TimestampUtc);

public sealed class ServerTrainerClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private const long StatePollIntervalMs = 350;
    private const long EspPollIntervalMs = 1000;

    private readonly string _adminUrl;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _pollTask;

    private volatile string _selectedUid = "";
    private volatile bool _espEnabled;
    private volatile string _espCategories = "chest,mine,plant,collectible,teleport,enemy";
    private volatile string _espDetail = "marks";
    private volatile bool _includeAllTeleports;

    private int _espRefreshRequested;
    private int _teleportsRefreshRequested;
    private int _lastObservedSceneNumId;

    private ServerStatusSnapshot _stateSnapshot = new(false, null, DateTimeOffset.MinValue, "");
    private EspEntitiesResponse? _espSnapshot;
    private TrainerTeleportsResponse? _teleportsSnapshot;
    private ActionFeedback _lastFeedback = new(false, "Ready", DateTimeOffset.MinValue);
    private bool _disposed;

    public ServerTrainerClient(string adminUrl = "http://127.0.0.1:10080")
    {
        _adminUrl = string.IsNullOrWhiteSpace(adminUrl)
            ? "http://127.0.0.1:10080"
            : adminUrl.Trim().TrimEnd('/');

        _http = new HttpClient
        {
            BaseAddress = new Uri(_adminUrl + "/"),
            Timeout = TimeSpan.FromSeconds(2)
        };

        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public string AdminUrl => _adminUrl;
    public string SelectedUid => _selectedUid;

    public ServerStatusSnapshot StateSnapshot => Volatile.Read(ref _stateSnapshot);
    public EspEntitiesResponse? EspSnapshot => Volatile.Read(ref _espSnapshot);
    public TrainerTeleportsResponse? TeleportsSnapshot => Volatile.Read(ref _teleportsSnapshot);
    public ActionFeedback LastFeedback => Volatile.Read(ref _lastFeedback);

    public void SetSelectedUid(string? uid)
    {
        var normalized = uid?.Trim() ?? "";
        if (string.Equals(_selectedUid, normalized, StringComparison.Ordinal))
            return;
        _selectedUid = normalized;
        if (_espEnabled)
            Interlocked.Exchange(ref _espRefreshRequested, 1);
        Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
    }

    public void DisableEspPolling()
    {
        _espEnabled = false;
        Interlocked.Exchange(ref _espRefreshRequested, 0);
    }

    public void ConfigureEspPolling(bool enabled, string categories, string detail)
    {
        if (!enabled)
        {
            DisableEspPolling();
            return;
        }

        var catChanged = !string.Equals(_espCategories, categories, StringComparison.Ordinal);
        var detailChanged = !string.Equals(_espDetail, detail, StringComparison.Ordinal);
        var newlyEnabled = !_espEnabled;

        _espCategories = categories;
        _espDetail = detail;
        _espEnabled = true;

        if (newlyEnabled || catChanged || detailChanged)
            Interlocked.Exchange(ref _espRefreshRequested, 1);
    }

    public void RequestTeleportsRefresh(bool includeAll)
    {
        _includeAllTeleports = includeAll;
        Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
    }

    public void SetIncludeAllTeleports(bool includeAll)
    {
        if (_includeAllTeleports == includeAll)
            return;
        _includeAllTeleports = includeAll;
        Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
    }

    public void PatchStateFireAndForget(TrainerStatePatch patch) =>
        _ = Task.Run(() => PatchStateAsync(patch));

    public void TeleportFireAndForget(
        string? tpPosId = null,
        int? sceneNumId = null,
        string? sceneId = null,
        float? x = null,
        float? y = null,
        float? z = null) =>
        _ = Task.Run(() => TeleportAsync(tpPosId, sceneNumId, sceneId, x, y, z));

    public void KillNearbyFireAndForget(float radius, int maxCount = 100, bool grantDrops = true) =>
        _ = Task.Run(() => KillNearbyAsync(radius, maxCount, grantDrops));

    public void SkipMissionFireAndForget(string? missionId, string mode = "mission") =>
        _ = Task.Run(() => SkipMissionAsync(missionId, mode));

    public void FullUltimateFireAndForget(bool allChars) =>
        _ = Task.Run(() => FullUltimateAsync(allChars));

    public void HealAllFireAndForget(bool restoreSp = true, bool allChars = true) =>
        _ = Task.Run(() => HealAllAsync(restoreSp, allChars));

    public void RunGmCommandFireAndForget(string? uid, string command) =>
        _ = Task.Run(() => RunGmCommandAsync(uid, command));

    public async Task<bool> PatchStateAsync(TrainerStatePatch patch)
    {
        patch.Uid ??= ResolveEffectiveUid();
        try
        {
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/state", patch, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode || !GetBool(root, "ok"))
            {
                SetFeedback(true, GetString(root, "error") ?? $"State patch failed ({(int)resp.StatusCode})");
                return false;
            }

            if (root.TryGetProperty("trainer", out var trainerEl))
            {
                var updatedTrainer = trainerEl.Deserialize<TrainerStateDto>(JsonOpts);
                var current = StateSnapshot;
                if (updatedTrainer is not null && current.State is not null)
                {
                    var clonedState = new TrainerStateResponse
                    {
                        Ok = current.State.Ok,
                        Online = GetBool(root, "online", current.State.Online),
                        Uid = GetString(root, "uid") ?? current.State.Uid,
                        OnlineUids = current.State.OnlineUids,
                        Trainer = updatedTrainer,
                        Player = current.State.Player
                    };
                    Volatile.Write(ref _stateSnapshot, current with { State = clonedState });
                }
            }

            SetFeedback(false, "训练器状态已同步");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"状态同步失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TeleportAsync(
        string? tpPosId,
        int? sceneNumId,
        string? sceneId,
        float? x,
        float? y,
        float? z)
    {
        var payload = new
        {
            uid = ResolveEffectiveUid(),
            tpPosId = string.IsNullOrWhiteSpace(tpPosId) ? null : tpPosId,
            sceneNumId,
            sceneId = string.IsNullOrWhiteSpace(sceneId) ? null : sceneId,
            x,
            y,
            z
        };

        try
        {
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/teleport", payload, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var msg = GetString(root, "message") ?? GetString(root, "error") ?? $"Teleport HTTP {(int)resp.StatusCode}";
            var ok = resp.IsSuccessStatusCode && GetBool(root, "ok");
            SetFeedback(!ok, msg);
            if (ok && _espEnabled)
                Interlocked.Exchange(ref _espRefreshRequested, 1);
            return ok;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"传送失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> KillNearbyAsync(float radius, int maxCount, bool grantDrops)
    {
        var payload = new
        {
            uid = ResolveEffectiveUid(),
            radius,
            maxCount,
            grantDrops
        };

        try
        {
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/kill-nearby", payload, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode || !GetBool(root, "ok"))
            {
                SetFeedback(true, GetString(root, "error") ?? $"Kill nearby failed ({(int)resp.StatusCode})");
                return false;
            }

            var killed = root.TryGetProperty("killedCount", out var k) && k.TryGetInt32(out var kv) ? kv : 0;
            var gold = root.TryGetProperty("goldGranted", out var g) && g.TryGetInt64(out var gv) ? gv : 0;
            var exp = root.TryGetProperty("advExpGranted", out var e) && e.TryGetInt64(out var ev) ? ev : 0;
            if (killed > 0)
            {
                SetFeedback(false, $"已清理 {killed} 名敌人 (Gold +{gold}, Exp +{exp})");
                if (_espEnabled)
                    Interlocked.Exchange(ref _espRefreshRequested, 1);
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"清怪失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> SkipMissionAsync(string? missionId, string mode)
    {
        var payload = new
        {
            uid = ResolveEffectiveUid(),
            missionId = string.IsNullOrWhiteSpace(missionId) ? null : missionId,
            mode
        };

        try
        {
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/skip-mission", payload, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode || !GetBool(root, "ok"))
            {
                SetFeedback(true, GetString(root, "error") ?? $"Skip mission failed ({(int)resp.StatusCode})");
                return false;
            }

            var mCount = CountJsonArray(root, "completedMissions");
            var qCount = CountJsonArray(root, "completedQuests");
            SetFeedback(false, $"任务推进完成: {mCount} 个任务 / {qCount} 个步骤");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"跳过任务失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> FullUltimateAsync(bool allChars)
    {
        var payload = new { uid = ResolveEffectiveUid(), allChars };
        try
        {
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/full-ultimate", payload, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode || !GetBool(root, "ok"))
            {
                SetFeedback(true, GetString(root, "error") ?? $"Full ultimate failed ({(int)resp.StatusCode})");
                return false;
            }

            var count = root.TryGetProperty("refilledCount", out var c) && c.TryGetInt32(out var cv) ? cv : 0;
            SetFeedback(false, $"已为 {count} 名角色充能满大招");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"满大招失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> HealAllAsync(bool restoreSp, bool allChars)
    {
        var payload = new { uid = ResolveEffectiveUid(), restoreSp, allChars };
        try
        {
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/heal-all", payload, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode || !GetBool(root, "ok"))
            {
                SetFeedback(true, GetString(root, "error") ?? $"Heal all failed ({(int)resp.StatusCode})");
                return false;
            }

            var healed = root.TryGetProperty("healedCount", out var h) && h.TryGetInt32(out var hv) ? hv : 0;
            var revived = root.TryGetProperty("revivedCount", out var r) && r.TryGetInt32(out var rv) ? rv : 0;
            SetFeedback(false, $"已治疗 {healed} 名角色，复活 {revived} 名角色");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"回血失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> RunGmCommandAsync(string? uid, string command)
    {
        var targetUid = string.IsNullOrWhiteSpace(uid) ? ResolveEffectiveUid() : uid.Trim();
        if (string.IsNullOrWhiteSpace(targetUid))
        {
            SetFeedback(true, "当前没有可用的 UID");
            return false;
        }

        try
        {
            var path = $"api/admin/players/{Uri.EscapeDataString(targetUid)}/gm";
            using var resp = await _http.PostAsJsonAsync(path, new { command }, JsonOpts, _cts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var ok = resp.IsSuccessStatusCode && GetBool(root, "ok");
            var output = GetString(root, "output") ?? $"GM HTTP {(int)resp.StatusCode}";
            SetFeedback(!ok, output);
            return ok;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"GM 指令失败: {ex.Message}");
            return false;
        }
    }

    private string? ResolveEffectiveUid()
    {
        if (!string.IsNullOrWhiteSpace(_selectedUid))
            return _selectedUid;

        var active = StateSnapshot.State?.Uid;
        return string.IsNullOrWhiteSpace(active) ? null : active;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        long nextStateTick = 0;
        long nextEspTick = 0;

        while (!ct.IsCancellationRequested)
        {
            var now = Environment.TickCount64;

            if (now >= nextStateTick)
            {
                await PollStateAsync(ct).ConfigureAwait(false);
                nextStateTick = Environment.TickCount64 + StatePollIntervalMs;
            }

            var currentScene = StateSnapshot.State?.Player?.SceneNumId ?? 0;
            if (currentScene != _lastObservedSceneNumId)
            {
                _lastObservedSceneNumId = currentScene;
                if (_espEnabled)
                    Interlocked.Exchange(ref _espRefreshRequested, 1);
                if (TeleportsSnapshot is not null)
                    Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
            }

            if (_espEnabled &&
                (Interlocked.Exchange(ref _espRefreshRequested, 0) == 1 || now >= nextEspTick))
            {
                await PollEspAsync(ct).ConfigureAwait(false);
                nextEspTick = Environment.TickCount64 + EspPollIntervalMs;
            }

            if (Interlocked.Exchange(ref _teleportsRefreshRequested, 0) == 1)
            {
                await PollTeleportsAsync(ct).ConfigureAwait(false);
            }

            try
            {
                await Task.Delay(75, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task PollStateAsync(CancellationToken ct)
    {
        try
        {
            var uid = _selectedUid;
            var url = string.IsNullOrEmpty(uid)
                ? "api/admin/trainer/state"
                : $"api/admin/trainer/state?uid={Uri.EscapeDataString(uid)}";

            var dto = await _http.GetFromJsonAsync<TrainerStateResponse>(url, JsonOpts, ct).ConfigureAwait(false);
            if (dto is not null && dto.Ok)
            {
                Volatile.Write(ref _stateSnapshot, new ServerStatusSnapshot(true, dto, DateTimeOffset.UtcNow, ""));
            }
            else
            {
                Volatile.Write(
                    ref _stateSnapshot,
                    new ServerStatusSnapshot(false, StateSnapshot.State, DateTimeOffset.UtcNow, dto?.Error ?? "Invalid response"));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Volatile.Write(
                ref _stateSnapshot,
                new ServerStatusSnapshot(false, StateSnapshot.State, DateTimeOffset.UtcNow, ex.Message));
        }
    }

    private async Task PollEspAsync(CancellationToken ct)
    {
        if (!_espEnabled)
            return;

        try
        {
            var uid = ResolveEffectiveUid() ?? "";
            var cats = _espCategories;
            if (string.Equals(cats, "none", StringComparison.Ordinal))
                return;
            var detail = _espDetail;
            var url =
                $"api/admin/trainer/esp-entities?uid={Uri.EscapeDataString(uid)}&categories={Uri.EscapeDataString(cats)}&detail={Uri.EscapeDataString(detail)}&limit=1500";

            var dto = await _http.GetFromJsonAsync<EspEntitiesResponse>(url, JsonOpts, ct).ConfigureAwait(false);
            if (dto is not null && dto.Ok)
                Volatile.Write(ref _espSnapshot, dto);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch
        {
        }
    }

    private async Task PollTeleportsAsync(CancellationToken ct)
    {
        try
        {
            var uid = ResolveEffectiveUid() ?? "";
            var includeAll = _includeAllTeleports;
            var url = string.Create(
                CultureInfo.InvariantCulture,
                $"api/admin/trainer/teleports?uid={Uri.EscapeDataString(uid)}&includeAll={(includeAll ? "true" : "false")}");

            var dto = await _http.GetFromJsonAsync<TrainerTeleportsResponse>(url, JsonOpts, ct).ConfigureAwait(false);
            if (dto is not null && dto.Ok)
                Volatile.Write(ref _teleportsSnapshot, dto);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"刷新传送点失败: {ex.Message}");
        }
    }

    private void SetFeedback(bool isError, string message)
    {
        Volatile.Write(ref _lastFeedback, new ActionFeedback(isError, message, DateTimeOffset.UtcNow));
    }

    private static bool GetBool(JsonElement root, string name, bool fallback = false)
    {
        if (root.TryGetProperty(name, out var el))
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
        }
        return fallback;
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static int CountJsonArray(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Array
            ? el.GetArrayLength()
            : 0;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts.Cancel();
        try
        {
            _pollTask.Wait(TimeSpan.FromMilliseconds(300));
        }
        catch
        {
        }
        _cts.Dispose();
        _http.Dispose();
    }
}
