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
    [JsonPropertyName("name")] public string Name { get; set; } = "";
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
    string PollError,
    long Generation = 0);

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

    public const long DefaultStateFreshnessMs = 2500;
    public const long EspSnapshotMaxAgeMs = 6000;
    private const long StatePollIntervalMs = 350;
    private const long EspPollIntervalMs = 1000;
    private static readonly TimeSpan StateRequestTimeout = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan EspRequestTimeout = TimeSpan.FromMilliseconds(2000);
    private static readonly TimeSpan TeleportsRequestTimeout = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan WriteRequestTimeout = TimeSpan.FromMilliseconds(2500);

    private sealed record EspSnapshotEntry(
        EspEntitiesResponse Data,
        long Generation,
        string Uid,
        int SceneNumId,
        long FetchedTick);

    private sealed record TeleportsSnapshotEntry(
        TrainerTeleportsResponse Data,
        long Generation,
        string Uid,
        int SceneNumId,
        bool IncludeAll,
        long FetchedTick);

    private readonly string _adminUrl;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _selectionLock = new();
    private readonly SemaphoreSlim _stateWake = new(0, 1);
    private readonly SemaphoreSlim _espWake = new(0, 1);
    private readonly SemaphoreSlim _teleportsWake = new(0, 1);
    private readonly Task _statePollTask;
    private readonly Task _espPollTask;
    private readonly Task _teleportsPollTask;

    private string _selectedUid = "";
    private long _uidGeneration = 1;
    private volatile bool _espEnabled;
    private volatile string _espCategories = "chest,mine,plant,collectible,teleport,enemy";
    private volatile string _espDetail = "marks";
    private volatile bool _includeAllTeleports;
    private volatile bool _teleportsWanted;

    private int _espRefreshRequested;
    private int _teleportsRefreshRequested;
    private int _teleportsConsecutiveFailures;
    private long _teleportsNextRetryTick;
    private int _lastObservedSceneNumId;
    private long _lastStateSuccessTick;
    private int _wasServerReachable;

    private ServerStatusSnapshot _stateSnapshot = new(false, null, DateTimeOffset.MinValue, "", 1);
    private IReadOnlyList<string> _knownOnlineUids = Array.Empty<string>();
    private EspSnapshotEntry? _espEntry;
    private TeleportsSnapshotEntry? _teleportsEntry;
    private ActionFeedback _lastFeedback = new(false, "Ready", DateTimeOffset.MinValue);
    private bool _disposed;

    public ServerTrainerClient(string adminUrl = "http://127.0.0.1:10080", bool startBackgroundPolling = true)
    {
        _adminUrl = string.IsNullOrWhiteSpace(adminUrl)
            ? "http://127.0.0.1:10080"
            : adminUrl.Trim().TrimEnd('/');

        _http = new HttpClient
        {
            BaseAddress = new Uri(_adminUrl + "/"),
            Timeout = Timeout.InfiniteTimeSpan
        };

        if (startBackgroundPolling)
        {
            _statePollTask = Task.Run(() => StatePollLoopAsync(_cts.Token));
            _espPollTask = Task.Run(() => EspPollLoopAsync(_cts.Token));
            _teleportsPollTask = Task.Run(() => TeleportsPollLoopAsync(_cts.Token));
        }
        else
        {
            _statePollTask = Task.CompletedTask;
            _espPollTask = Task.CompletedTask;
            _teleportsPollTask = Task.CompletedTask;
        }
    }

    public string AdminUrl => _adminUrl;

    public string SelectedUid
    {
        get
        {
            lock (_selectionLock)
                return _selectedUid;
        }
    }

    public long SelectionGeneration
    {
        get
        {
            lock (_selectionLock)
                return _uidGeneration;
        }
    }

    public ServerStatusSnapshot StateSnapshot => Volatile.Read(ref _stateSnapshot);
    public IReadOnlyList<string> KnownOnlineUids => Volatile.Read(ref _knownOnlineUids);
    public ActionFeedback LastFeedback => Volatile.Read(ref _lastFeedback);

    public long StateAgeMs
    {
        get
        {
            var tick = Volatile.Read(ref _lastStateSuccessTick);
            if (tick <= 0)
                return -1;
            return Math.Max(0L, Environment.TickCount64 - tick);
        }
    }

    public bool IsStateFresh(long maxAgeMs = DefaultStateFreshnessMs)
    {
        var (_, gen) = GetSelectionSnapshot();
        var snap = StateSnapshot;
        if (!snap.Reachable || snap.State is not { Ok: true } || snap.Generation != gen)
            return false;

        var lastTick = Volatile.Read(ref _lastStateSuccessTick);
        if (lastTick <= 0)
            return false;

        return (Environment.TickCount64 - lastTick) <= maxAgeMs;
    }

    public bool TryGetValidatedTargetUid(out string targetUid, out string? blockReason)
    {
        targetUid = "";
        var (selectedUid, gen) = GetSelectionSnapshot();
        var snap = StateSnapshot;

        if (!snap.Reachable || snap.State is not { Ok: true } state || snap.Generation != gen)
        {
            blockReason = string.IsNullOrEmpty(selectedUid)
                ? "等待服务端状态同步"
                : $"UID ({selectedUid}) 状态同步中";
            return false;
        }

        if (string.IsNullOrWhiteSpace(state.Uid))
        {
            blockReason = "当前没有已同步的目标 UID";
            return false;
        }

        if (!string.IsNullOrEmpty(selectedUid) &&
            !string.Equals(state.Uid, selectedUid, StringComparison.Ordinal))
        {
            blockReason = $"快照 UID ({state.Uid}) 与选中 UID ({selectedUid}) 不一致";
            return false;
        }

        targetUid = state.Uid;
        blockReason = null;
        return true;
    }

    public EspEntitiesResponse? EspSnapshot
    {
        get
        {
            if (!_espEnabled)
                return null;

            var entry = Volatile.Read(ref _espEntry);
            if (entry is null)
                return null;

            var (selectedUid, gen) = GetSelectionSnapshot();
            if (entry.Generation != gen)
                return null;

            if (Environment.TickCount64 - entry.FetchedTick > EspSnapshotMaxAgeMs)
                return null;

            var snap = StateSnapshot;
            if (!snap.Reachable || snap.State is not { Ok: true, Online: true } state || snap.Generation != gen)
                return null;

            if (!string.IsNullOrEmpty(selectedUid) &&
                !string.Equals(entry.Uid, selectedUid, StringComparison.Ordinal))
            {
                return null;
            }

            var currentScene = state.Player?.SceneNumId ?? 0;
            if (currentScene > 0 && entry.SceneNumId > 0 && entry.SceneNumId != currentScene)
                return null;

            return entry.Data;
        }
    }

    public TrainerTeleportsResponse? TeleportsSnapshot
    {
        get
        {
            var entry = Volatile.Read(ref _teleportsEntry);
            if (entry is null)
                return null;

            var (selectedUid, gen) = GetSelectionSnapshot();
            if (entry.Generation != gen)
                return null;

            var snap = StateSnapshot;
            if (!snap.Reachable || snap.State is not { Ok: true, Online: true } state || snap.Generation != gen)
                return null;

            if (!string.IsNullOrEmpty(selectedUid) &&
                !string.Equals(entry.Uid, selectedUid, StringComparison.Ordinal))
            {
                return null;
            }

            var currentScene = state.Player?.SceneNumId ?? 0;
            if (!entry.IncludeAll && currentScene > 0 && entry.SceneNumId > 0 && entry.SceneNumId != currentScene)
                return null;

            return entry.Data;
        }
    }

    public void SetSelectedUid(string? uid)
    {
        var normalized = uid?.Trim() ?? "";
        long newGen;
        lock (_selectionLock)
        {
            if (string.Equals(_selectedUid, normalized, StringComparison.Ordinal))
                return;

            _selectedUid = normalized;
            newGen = ++_uidGeneration;
        }

        // Immediately invalidate all snapshots tied to the previous UID.
        var prevReachable = StateSnapshot.Reachable;
        Volatile.Write(
            ref _stateSnapshot,
            new ServerStatusSnapshot(prevReachable, null, DateTimeOffset.MinValue, "UID 已切换，正在刷新状态...", newGen));
        Volatile.Write(ref _espEntry, null);
        Volatile.Write(ref _teleportsEntry, null);
        Volatile.Write(ref _lastStateSuccessTick, 0);
        Volatile.Write(ref _lastObservedSceneNumId, 0);
        Volatile.Write(ref _teleportsConsecutiveFailures, 0);
        Volatile.Write(ref _teleportsNextRetryTick, 0);

        SignalWake(_stateWake);
        if (_espEnabled)
        {
            Interlocked.Exchange(ref _espRefreshRequested, 1);
            SignalWake(_espWake);
        }

        if (_teleportsWanted)
        {
            Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
            SignalWake(_teleportsWake);
        }
    }

    public void DisableEspPolling()
    {
        _espEnabled = false;
        Interlocked.Exchange(ref _espRefreshRequested, 0);
        Volatile.Write(ref _espEntry, null);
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

        if (string.Equals(categories, "none", StringComparison.Ordinal))
        {
            Volatile.Write(ref _espEntry, null);
            return;
        }

        if (newlyEnabled || catChanged || detailChanged)
        {
            Interlocked.Exchange(ref _espRefreshRequested, 1);
            SignalWake(_espWake);
        }
    }

    public void RequestTeleportsRefresh(bool includeAll)
    {
        _teleportsWanted = true;
        _includeAllTeleports = includeAll;
        Volatile.Write(ref _teleportsConsecutiveFailures, 0);
        Volatile.Write(ref _teleportsNextRetryTick, 0);
        Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
        SignalWake(_teleportsWake);
    }

    public void SetIncludeAllTeleports(bool includeAll)
    {
        _teleportsWanted = true;
        if (_includeAllTeleports == includeAll)
            return;
        _includeAllTeleports = includeAll;
        Volatile.Write(ref _teleportsEntry, null);
        Volatile.Write(ref _teleportsConsecutiveFailures, 0);
        Volatile.Write(ref _teleportsNextRetryTick, 0);
        Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
        SignalWake(_teleportsWake);
    }

    public void PatchStateFireAndForget(TrainerStatePatch patch)
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消修改");
            return;
        }

        if (!string.IsNullOrWhiteSpace(patch.Uid) &&
            !string.Equals(patch.Uid.Trim(), targetUid, StringComparison.Ordinal))
        {
            SetFeedback(true, "目标 UID 不匹配，已取消修改");
            return;
        }

        patch.Uid = targetUid;
        _ = Task.Run(() => PatchStateAsync(patch, gen));
    }

    public void TeleportFireAndForget(
        string? tpPosId = null,
        int? sceneNumId = null,
        string? sceneId = null,
        float? x = null,
        float? y = null,
        float? z = null)
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消传送");
            return;
        }

        _ = Task.Run(() => TeleportAsync(tpPosId, sceneNumId, sceneId, x, y, z, targetUid, gen));
    }

    public void KillNearbyFireAndForget(float radius, int maxCount = 100, bool grantDrops = true)
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消清怪");
            return;
        }

        _ = Task.Run(() => KillNearbyAsync(radius, maxCount, grantDrops, targetUid, gen));
    }

    public void SkipMissionFireAndForget(string? missionId, string mode = "mission")
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消跳任务");
            return;
        }

        _ = Task.Run(() => SkipMissionAsync(missionId, mode, targetUid, gen));
    }

    public void FullUltimateFireAndForget(bool allChars)
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消充能");
            return;
        }

        _ = Task.Run(() => FullUltimateAsync(allChars, targetUid, gen));
    }

    public void HealAllFireAndForget(bool restoreSp = true, bool allChars = true)
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消治疗");
            return;
        }

        _ = Task.Run(() => HealAllAsync(restoreSp, allChars, targetUid, gen));
    }

    public void RunGmCommandFireAndForget(string? uid, string command)
    {
        var (_, gen) = GetSelectionSnapshot();
        if (!TryGetValidatedTargetUid(out var validatedUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已阻止 GM 指令");
            return;
        }

        if (!string.IsNullOrWhiteSpace(uid) &&
            !string.Equals(uid.Trim(), validatedUid, StringComparison.Ordinal))
        {
            SetFeedback(true, $"请求 UID ({uid.Trim()}) 与当前目标 UID ({validatedUid}) 不一致，已阻止 GM 指令");
            return;
        }

        _ = Task.Run(() => RunGmCommandAsync(validatedUid, command, gen));
    }

    public async Task<bool> PatchStateAsync(TrainerStatePatch patch, long? expectedGeneration = null)
    {
        var (selectedUid, currentGen) = GetSelectionSnapshot();
        if (expectedGeneration.HasValue && expectedGeneration.Value != currentGen)
        {
            SetFeedback(true, "目标 UID 已切换，已取消过期修改");
            return false;
        }

        string targetUid;
        if (!string.IsNullOrWhiteSpace(patch.Uid))
        {
            targetUid = patch.Uid.Trim();
            if (!string.IsNullOrEmpty(selectedUid) && !string.Equals(targetUid, selectedUid, StringComparison.Ordinal))
            {
                SetFeedback(true, "目标 UID 已切换，已取消过期修改");
                return false;
            }
        }
        else if (!TryGetValidatedTargetUid(out targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消修改");
            return false;
        }

        patch.Uid = targetUid;
        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/state", patch, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode || !GetBool(root, "ok"))
            {
                SetFeedback(true, GetString(root, "error") ?? $"State patch failed ({(int)resp.StatusCode})");
                return false;
            }

            if (SelectionGeneration == currentGen && root.TryGetProperty("trainer", out var trainerEl))
            {
                var updatedTrainer = trainerEl.Deserialize<TrainerStateDto>(JsonOpts);
                var current = StateSnapshot;
                var respUid = GetString(root, "uid") ?? targetUid;
                if (updatedTrainer is not null &&
                    current.Generation == currentGen &&
                    current.State is not null &&
                    string.Equals(current.State.Uid, respUid, StringComparison.Ordinal))
                {
                    if (!double.IsFinite(updatedTrainer.DamageMultiplier))
                        updatedTrainer.DamageMultiplier = 1.0;

                    var clonedState = new TrainerStateResponse
                    {
                        Ok = current.State.Ok,
                        Online = GetBool(root, "online", current.State.Online),
                        Uid = respUid,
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
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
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
        float? z,
        string? explicitUid = null,
        long? expectedGeneration = null)
    {
        if (!TryResolveWriteTargetUid(explicitUid, expectedGeneration, out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消传送");
            return false;
        }

        var payload = new
        {
            uid = targetUid,
            tpPosId = string.IsNullOrWhiteSpace(tpPosId) ? null : tpPosId,
            sceneNumId,
            sceneId = string.IsNullOrWhiteSpace(sceneId) ? null : sceneId,
            x,
            y,
            z
        };

        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/teleport", payload, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var msg = GetString(root, "message") ?? GetString(root, "error") ?? $"Teleport HTTP {(int)resp.StatusCode}";
            var ok = resp.IsSuccessStatusCode && GetBool(root, "ok");
            SetFeedback(!ok, msg);
            if (ok && _espEnabled)
            {
                Interlocked.Exchange(ref _espRefreshRequested, 1);
                SignalWake(_espWake);
            }
            return ok;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"传送失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> KillNearbyAsync(
        float radius,
        int maxCount,
        bool grantDrops,
        string? explicitUid = null,
        long? expectedGeneration = null)
    {
        if (!TryResolveWriteTargetUid(explicitUid, expectedGeneration, out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消清怪");
            return false;
        }

        var payload = new
        {
            uid = targetUid,
            radius,
            maxCount,
            grantDrops
        };

        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/kill-nearby", payload, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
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
                {
                    Interlocked.Exchange(ref _espRefreshRequested, 1);
                    SignalWake(_espWake);
                }
            }
            return true;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"清怪失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> SkipMissionAsync(
        string? missionId,
        string mode,
        string? explicitUid = null,
        long? expectedGeneration = null)
    {
        if (!TryResolveWriteTargetUid(explicitUid, expectedGeneration, out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消跳任务");
            return false;
        }

        var payload = new
        {
            uid = targetUid,
            missionId = string.IsNullOrWhiteSpace(missionId) ? null : missionId,
            mode
        };

        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/skip-mission", payload, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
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
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"跳过任务失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> FullUltimateAsync(
        bool allChars,
        string? explicitUid = null,
        long? expectedGeneration = null)
    {
        if (!TryResolveWriteTargetUid(explicitUid, expectedGeneration, out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消充能");
            return false;
        }

        var payload = new { uid = targetUid, allChars };
        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/full-ultimate", payload, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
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
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"满大招失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> HealAllAsync(
        bool restoreSp,
        bool allChars,
        string? explicitUid = null,
        long? expectedGeneration = null)
    {
        if (!TryResolveWriteTargetUid(explicitUid, expectedGeneration, out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "目标 UID 未同步，已取消治疗");
            return false;
        }

        var payload = new { uid = targetUid, restoreSp, allChars };
        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            using var resp = await _http.PostAsJsonAsync("api/admin/trainer/heal-all", payload, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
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
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"回血失败: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> RunGmCommandAsync(string? uid, string command, long? expectedGeneration = null)
    {
        if (!TryResolveWriteTargetUid(uid, expectedGeneration, out var targetUid, out var blockReason))
        {
            SetFeedback(true, blockReason ?? "当前没有已验证的可用 UID");
            return false;
        }

        try
        {
            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            opCts.CancelAfter(WriteRequestTimeout);
            var path = $"api/admin/players/{Uri.EscapeDataString(targetUid)}/gm";
            using var resp = await _http.PostAsJsonAsync(path, new { command }, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(opCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var ok = resp.IsSuccessStatusCode && GetBool(root, "ok");
            var output = GetString(root, "output") ?? $"GM HTTP {(int)resp.StatusCode}";
            SetFeedback(!ok, output);
            return ok;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            SetFeedback(true, $"GM 指令失败: {ex.Message}");
            return false;
        }
    }

    private (string SelectedUid, long Generation) GetSelectionSnapshot()
    {
        lock (_selectionLock)
            return (_selectedUid, _uidGeneration);
    }

    private bool TryResolveWriteTargetUid(
        string? explicitUid,
        long? expectedGeneration,
        out string targetUid,
        out string? blockReason)
    {
        targetUid = "";
        var (selectedUid, currentGen) = GetSelectionSnapshot();
        if (expectedGeneration.HasValue && expectedGeneration.Value != currentGen)
        {
            blockReason = "目标 UID 已切换，已取消过期写操作";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(explicitUid))
        {
            var trimmed = explicitUid.Trim();
            if (!string.IsNullOrEmpty(selectedUid) &&
                !string.Equals(trimmed, selectedUid, StringComparison.Ordinal))
            {
                blockReason = $"请求 UID ({trimmed}) 与选中 UID ({selectedUid}) 不一致";
                return false;
            }

            targetUid = trimmed;
            blockReason = null;
            return true;
        }

        return TryGetValidatedTargetUid(out targetUid, out blockReason);
    }

    internal static long ComputeTeleportRetryBackoffMs(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
            return 0;
        var shift = Math.Clamp(consecutiveFailures - 1, 0, 3);
        return 1000L << shift; // 1s, 2s, 4s, 8s
    }

    internal static TrainerStateResponse? ValidateAndSanitizeState(TrainerStateResponse? dto)
    {
        if (dto is null || !dto.Ok || dto.Trainer is null)
            return null;

        dto.Uid ??= "";
        if (!double.IsFinite(dto.Trainer.DamageMultiplier) || dto.Trainer.DamageMultiplier <= 0.0)
            dto.Trainer.DamageMultiplier = 1.0;
        dto.Trainer.DropMultiplier = Math.Clamp(dto.Trainer.DropMultiplier, 1, 100);

        dto.OnlineUids = dto.OnlineUids is null
            ? []
            : dto.OnlineUids.Where(u => !string.IsNullOrWhiteSpace(u)).ToList();

        if (dto.Player is not null)
        {
            dto.Player.SceneId ??= "";
            if (dto.Player.Position is { } p &&
                (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)))
            {
                dto.Player.Position = null;
            }

            if (dto.Player.Rotation is { } r &&
                (!float.IsFinite(r.X) || !float.IsFinite(r.Y) || !float.IsFinite(r.Z)))
            {
                dto.Player.Rotation = null;
            }

            dto.Player.ActiveMissions = dto.Player.ActiveMissions is null
                ? []
                : dto.Player.ActiveMissions.Where(m => !string.IsNullOrWhiteSpace(m)).ToList();

            if (dto.Player.ActiveQuests is null)
            {
                dto.Player.ActiveQuests = [];
            }
            else
            {
                var quests = new List<ActiveQuestDto>(dto.Player.ActiveQuests.Count);
                foreach (var q in dto.Player.ActiveQuests)
                {
                    if (q is null) continue;
                    q.QuestId ??= "";
                    q.MissionId ??= "";
                    quests.Add(q);
                }
                dto.Player.ActiveQuests = quests;
            }

            if (dto.Player.Team is null)
            {
                dto.Player.Team = [];
            }
            else
            {
                var team = new List<TeamMemberDto>(dto.Player.Team.Count);
                foreach (var m in dto.Player.Team)
                {
                    if (m is null) continue;
                    m.TemplateId ??= "";
                    if (!double.IsFinite(m.Hp)) m.Hp = 0;
                    if (!double.IsFinite(m.MaxHp)) m.MaxHp = 0;
                    if (!float.IsFinite(m.UltimateSp)) m.UltimateSp = 0;
                    team.Add(m);
                }
                dto.Player.Team = team;
            }
        }

        return dto;
    }

    internal static EspEntitiesResponse? ValidateAndSanitizeEsp(EspEntitiesResponse? dto)
    {
        if (dto is null || !dto.Ok || dto.Entities is null)
            return null;

        dto.Uid ??= "";
        dto.SceneId ??= "";
        dto.Domain ??= "";
        dto.Detail ??= "marks";
        dto.CountsByCategory ??= new Dictionary<string, int>();

        var clean = new List<EspEntityDto>(dto.Entities.Count);
        foreach (var e in dto.Entities)
        {
            if (e is null)
                continue;
            if (!float.IsFinite(e.X) || !float.IsFinite(e.Y) || !float.IsFinite(e.Z))
                continue;

            e.Id ??= "";
            e.Category ??= "";
            e.Source ??= "";
            e.TemplateId ??= "";
            e.Name ??= "";
            if (e.Dist.HasValue && (!float.IsFinite(e.Dist.Value) || e.Dist.Value < 0f))
                e.Dist = null;
            clean.Add(e);
        }

        dto.Entities = clean;
        return dto;
    }

    internal static TrainerTeleportsResponse? ValidateAndSanitizeTeleports(TrainerTeleportsResponse? dto)
    {
        if (dto is null || !dto.Ok || dto.Teleports is null)
            return null;

        dto.Uid ??= "";
        dto.CurrentSceneId ??= "";

        var clean = new List<TeleportPointDto>(dto.Teleports.Count);
        foreach (var tp in dto.Teleports)
        {
            if (tp is null || string.IsNullOrWhiteSpace(tp.TpPosId))
                continue;
            if (!float.IsFinite(tp.X) || !float.IsFinite(tp.Y) || !float.IsFinite(tp.Z))
                continue;

            tp.Id ??= "";
            tp.SceneId ??= "";
            tp.Domain ??= "";
            if (tp.Dist.HasValue && (!float.IsFinite(tp.Dist.Value) || tp.Dist.Value < 0f))
                tp.Dist = null;
            clean.Add(tp);
        }

        dto.Teleports = clean;
        return dto;
    }

    internal bool TryApplyPolledState(TrainerStateResponse? rawDto, string requestedUid, long requestGeneration, string? error)
    {
        var (_, currentGen) = GetSelectionSnapshot();
        if (requestGeneration != currentGen)
            return false;

        var sanitized = ValidateAndSanitizeState(rawDto);
        if (sanitized is not null)
        {
            if (!string.IsNullOrEmpty(requestedUid) &&
                !string.Equals(sanitized.Uid, requestedUid, StringComparison.Ordinal))
            {
                return false;
            }

            var wasStateNull = StateSnapshot.State is null;
            var reconnected = Interlocked.Exchange(ref _wasServerReachable, 1) == 0;
            Volatile.Write(ref _knownOnlineUids, sanitized.OnlineUids.AsReadOnly());
            Volatile.Write(ref _lastStateSuccessTick, Environment.TickCount64);
            Volatile.Write(
                ref _stateSnapshot,
                new ServerStatusSnapshot(true, sanitized, DateTimeOffset.UtcNow, "", requestGeneration));

            if (!sanitized.Online)
            {
                Volatile.Write(ref _espEntry, null);
                Volatile.Write(ref _teleportsEntry, null);
                Volatile.Write(ref _lastObservedSceneNumId, 0);
                return true;
            }

            var currentScene = sanitized.Player?.SceneNumId ?? 0;
            var prevScene = Interlocked.Exchange(ref _lastObservedSceneNumId, currentScene);
            if (currentScene != prevScene)
            {
                Volatile.Write(ref _espEntry, null);
                if (!_includeAllTeleports)
                    Volatile.Write(ref _teleportsEntry, null);

                if (_espEnabled)
                {
                    Interlocked.Exchange(ref _espRefreshRequested, 1);
                    SignalWake(_espWake);
                }

                if (_teleportsWanted || Volatile.Read(ref _teleportsEntry) is not null)
                {
                    Volatile.Write(ref _teleportsConsecutiveFailures, 0);
                    Volatile.Write(ref _teleportsNextRetryTick, 0);
                    Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
                    SignalWake(_teleportsWake);
                }
            }
            else if (reconnected || wasStateNull)
            {
                if (_espEnabled)
                {
                    Interlocked.Exchange(ref _espRefreshRequested, 1);
                    SignalWake(_espWake);
                }

                if (_teleportsWanted)
                {
                    Volatile.Write(ref _teleportsConsecutiveFailures, 0);
                    Volatile.Write(ref _teleportsNextRetryTick, 0);
                    Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
                    SignalWake(_teleportsWake);
                }
            }

            return true;
        }

        // Server unreachable or invalid state response -> invalidate stale snapshots.
        Interlocked.Exchange(ref _wasServerReachable, 0);
        Volatile.Write(ref _lastStateSuccessTick, 0);
        Volatile.Write(ref _lastObservedSceneNumId, 0);
        Volatile.Write(ref _espEntry, null);
        Volatile.Write(ref _teleportsEntry, null);
        Volatile.Write(ref _knownOnlineUids, Array.Empty<string>());
        Volatile.Write(
            ref _stateSnapshot,
            new ServerStatusSnapshot(false, null, DateTimeOffset.UtcNow, error ?? rawDto?.Error ?? "Invalid response", requestGeneration));
        return false;
    }

    private async Task StatePollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await PollStateAsync(ct).ConfigureAwait(false);
            await WaitForWakeOrDelayAsync(_stateWake, (int)StatePollIntervalMs, ct).ConfigureAwait(false);
        }
    }

    private async Task EspPollLoopAsync(CancellationToken ct)
    {
        long nextEspTick = 0;
        while (!ct.IsCancellationRequested)
        {
            var now = Environment.TickCount64;
            if (_espEnabled)
            {
                var requested = Interlocked.Exchange(ref _espRefreshRequested, 0) == 1;
                if (requested || now >= nextEspTick)
                {
                    await PollEspAsync(ct).ConfigureAwait(false);
                    nextEspTick = Environment.TickCount64 + EspPollIntervalMs;
                }

                var waitMs = (int)Math.Clamp(nextEspTick - Environment.TickCount64, 50, EspPollIntervalMs);
                await WaitForWakeOrDelayAsync(_espWake, waitMs, ct).ConfigureAwait(false);
            }
            else
            {
                await WaitForWakeOrDelayAsync(_espWake, 500, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task TeleportsPollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var now = Environment.TickCount64;
            var pending = Volatile.Read(ref _teleportsRefreshRequested) != 0;
            if (pending)
            {
                var retryAt = Volatile.Read(ref _teleportsNextRetryTick);
                if (now >= retryAt)
                {
                    var succeeded = await PollTeleportsAsync(ct).ConfigureAwait(false);
                    if (succeeded)
                    {
                        Volatile.Write(ref _teleportsConsecutiveFailures, 0);
                        Volatile.Write(ref _teleportsNextRetryTick, 0);
                    }
                    else
                    {
                        var failures = Interlocked.Increment(ref _teleportsConsecutiveFailures);
                        var backoff = ComputeTeleportRetryBackoffMs(failures);
                        Volatile.Write(ref _teleportsNextRetryTick, Environment.TickCount64 + backoff);
                        // Keep refresh flag set so it retries after backoff.
                        Interlocked.Exchange(ref _teleportsRefreshRequested, 1);
                    }
                }
                else
                {
                    var waitMs = (int)Math.Clamp(retryAt - now, 50, 1000);
                    await WaitForWakeOrDelayAsync(_teleportsWake, waitMs, ct).ConfigureAwait(false);
                    continue;
                }
            }

            await WaitForWakeOrDelayAsync(_teleportsWake, 300, ct).ConfigureAwait(false);
        }
    }

    private async Task PollStateAsync(CancellationToken ct)
    {
        var (reqUid, reqGen) = GetSelectionSnapshot();
        try
        {
            var url = string.IsNullOrEmpty(reqUid)
                ? "api/admin/trainer/state"
                : $"api/admin/trainer/state?uid={Uri.EscapeDataString(reqUid)}";

            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            opCts.CancelAfter(StateRequestTimeout);
            var dto = await _http.GetFromJsonAsync<TrainerStateResponse>(url, JsonOpts, opCts.Token)
                .ConfigureAwait(false);
            TryApplyPolledState(dto, reqUid, reqGen, dto?.Error);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            TryApplyPolledState(null, reqUid, reqGen, ex.Message);
        }
    }

    private async Task PollEspAsync(CancellationToken ct)
    {
        if (!_espEnabled)
            return;

        var (selectedUid, reqGen) = GetSelectionSnapshot();
        var stateSnap = StateSnapshot;
        if (!stateSnap.Reachable || stateSnap.State is not { Ok: true, Online: true } state || stateSnap.Generation != reqGen)
        {
            Volatile.Write(ref _espEntry, null);
            return;
        }

        var uid = !string.IsNullOrEmpty(selectedUid) ? selectedUid : state.Uid;
        if (string.IsNullOrWhiteSpace(uid))
            return;

        var cats = _espCategories;
        if (string.Equals(cats, "none", StringComparison.Ordinal))
        {
            Volatile.Write(ref _espEntry, null);
            return;
        }

        var detail = _espDetail;
        var expectedScene = state.Player?.SceneNumId ?? 0;

        try
        {
            var url =
                $"api/admin/trainer/esp-entities?uid={Uri.EscapeDataString(uid)}&categories={Uri.EscapeDataString(cats)}&detail={Uri.EscapeDataString(detail)}&limit=1500";

            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            opCts.CancelAfter(EspRequestTimeout);
            var raw = await _http.GetFromJsonAsync<EspEntitiesResponse>(url, JsonOpts, opCts.Token)
                .ConfigureAwait(false);

            if (SelectionGeneration != reqGen || !_espEnabled)
                return;

            var dto = ValidateAndSanitizeEsp(raw);
            if (dto is null || !dto.Online)
            {
                InvalidateEspIfExpiredOrMismatched(reqGen, expectedScene);
                return;
            }

            if (!string.IsNullOrEmpty(selectedUid) &&
                !string.Equals(dto.Uid, selectedUid, StringComparison.Ordinal))
            {
                return;
            }

            var currentScene = Volatile.Read(ref _lastObservedSceneNumId);
            if (currentScene > 0 && dto.SceneNumId > 0 && dto.SceneNumId != currentScene)
                return;

            Volatile.Write(
                ref _espEntry,
                new EspSnapshotEntry(dto, reqGen, dto.Uid, dto.SceneNumId, Environment.TickCount64));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch
        {
            InvalidateEspIfExpiredOrMismatched(reqGen, expectedScene);
        }
    }

    private void InvalidateEspIfExpiredOrMismatched(long reqGen, int expectedScene)
    {
        var cur = Volatile.Read(ref _espEntry);
        if (cur is null)
            return;

        var now = Environment.TickCount64;
        var currentScene = Volatile.Read(ref _lastObservedSceneNumId);
        if (cur.Generation != reqGen ||
            now - cur.FetchedTick > EspSnapshotMaxAgeMs ||
            (currentScene > 0 && cur.SceneNumId > 0 && cur.SceneNumId != currentScene) ||
            (expectedScene > 0 && cur.SceneNumId > 0 && cur.SceneNumId != expectedScene))
        {
            Volatile.Write(ref _espEntry, null);
        }
    }

    private async Task<bool> PollTeleportsAsync(CancellationToken ct)
    {
        var (selectedUid, reqGen) = GetSelectionSnapshot();
        var stateSnap = StateSnapshot;
        if (!stateSnap.Reachable || stateSnap.State is not { Ok: true, Online: true } state || stateSnap.Generation != reqGen)
        {
            Volatile.Write(ref _teleportsEntry, null);
            return false;
        }

        var uid = !string.IsNullOrEmpty(selectedUid) ? selectedUid : state.Uid;
        if (string.IsNullOrWhiteSpace(uid))
            return false;

        var includeAll = _includeAllTeleports;
        Interlocked.Exchange(ref _teleportsRefreshRequested, 0);

        try
        {
            var url = string.Create(
                CultureInfo.InvariantCulture,
                $"api/admin/trainer/teleports?uid={Uri.EscapeDataString(uid)}&includeAll={(includeAll ? "true" : "false")}");

            using var opCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            opCts.CancelAfter(TeleportsRequestTimeout);
            var raw = await _http.GetFromJsonAsync<TrainerTeleportsResponse>(url, JsonOpts, opCts.Token)
                .ConfigureAwait(false);

            if (SelectionGeneration != reqGen)
                return true; // Superseded by a newer selection which already requested its own refresh.

            var dto = ValidateAndSanitizeTeleports(raw);
            if (dto is null || !dto.Online)
            {
                InvalidateTeleportsIfMismatched(reqGen, includeAll);
                return false;
            }

            if (!string.IsNullOrEmpty(selectedUid) &&
                !string.Equals(dto.Uid, selectedUid, StringComparison.Ordinal))
            {
                return false;
            }

            var currentScene = Volatile.Read(ref _lastObservedSceneNumId);
            if (!includeAll && currentScene > 0 && dto.CurrentSceneNumId > 0 && dto.CurrentSceneNumId != currentScene)
                return false;

            Volatile.Write(
                ref _teleportsEntry,
                new TeleportsSnapshotEntry(dto, reqGen, dto.Uid, dto.CurrentSceneNumId, includeAll, Environment.TickCount64));
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return true;
        }
        catch (Exception ex)
        {
            InvalidateTeleportsIfMismatched(reqGen, includeAll);
            SetFeedback(true, $"刷新传送点失败: {ex.Message}");
            return false;
        }
    }

    private void InvalidateTeleportsIfMismatched(long reqGen, bool includeAll)
    {
        var cur = Volatile.Read(ref _teleportsEntry);
        if (cur is null)
            return;

        var currentScene = Volatile.Read(ref _lastObservedSceneNumId);
        if (cur.Generation != reqGen ||
            cur.IncludeAll != includeAll ||
            (!includeAll && currentScene > 0 && cur.SceneNumId > 0 && cur.SceneNumId != currentScene))
        {
            Volatile.Write(ref _teleportsEntry, null);
        }
    }

    private static void SignalWake(SemaphoreSlim sem)
    {
        try
        {
            sem.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static async Task WaitForWakeOrDelayAsync(SemaphoreSlim sem, int delayMs, CancellationToken ct)
    {
        try
        {
            await sem.WaitAsync(delayMs, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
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
            Task.WhenAll(_statePollTask, _espPollTask, _teleportsPollTask).Wait(TimeSpan.FromMilliseconds(400));
        }
        catch
        {
        }
        _cts.Dispose();
        _http.Dispose();
        _stateWake.Dispose();
        _espWake.Dispose();
        _teleportsWake.Dispose();
    }
}
