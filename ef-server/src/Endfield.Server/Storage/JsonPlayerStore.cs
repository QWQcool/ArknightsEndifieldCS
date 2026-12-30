using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Endfield.Server.Assets;
using Endfield.Server.Options;

namespace Endfield.Server.Storage;

/// <summary>
/// Per-UID readable schema-versioned JSON player store with atomic temporary-file replacement.
/// Stored at &lt;StoreDir&gt;/players/&lt;uid&gt;.json.
/// </summary>
public sealed class JsonPlayerStore : IPlayerStore
{
    private sealed class LenientNullTracker
    {
        public int NullPrimitiveCount;
        public void MarkNullReplaced() => Interlocked.Increment(ref NullPrimitiveCount);
    }

    private static readonly AsyncLocal<LenientNullTracker?> ActiveNullTracker = new();

    private static readonly JsonSerializerOptions JsonOpts = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };
        opts.Converters.Add(new LenientInt32Converter());
        opts.Converters.Add(new LenientUInt32Converter());
        opts.Converters.Add(new LenientInt64Converter());
        opts.Converters.Add(new LenientUInt64Converter());
        opts.Converters.Add(new LenientSingleConverter());
        opts.Converters.Add(new LenientDoubleConverter());
        opts.Converters.Add(new LenientBooleanConverter());
        return opts;
    }

    private readonly string _playersDir;
    private readonly string _shareCodesPath;
    private readonly ILogger<JsonPlayerStore> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _uidLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _uidPathCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _roleIndexLock = new(1, 1);
    private readonly SemaphoreSlim _shareCodeLock = new(1, 1);
    private bool _shareCodesLoaded;
    private Dictionary<string, SharedBlueprintIndexEntry> _shareCodes = new(StringComparer.Ordinal);
    private bool _roleIndexLoaded;
    private readonly Dictionary<ulong, string> _roleIdToUid = [];
    private readonly Dictionary<string, ulong> _uidToRoleId = new(StringComparer.OrdinalIgnoreCase);
    private ulong _nextRoleId = 1;

    public JsonPlayerStore(ServerOptions options, ILogger<JsonPlayerStore> logger)
    {
        _logger = logger;
        var storeDir = options.ResolveStoreDir();
        _playersDir = Path.Combine(storeDir, "players");
        _shareCodesPath = Path.Combine(storeDir, "share_codes.json");
        Directory.CreateDirectory(_playersDir);
        SeedUidPathCache();
    }

    public async Task<PlayerSaveData> LoadOrCreateAsync(string uid, AssetManager assets, CancellationToken ct = default)
    {
        ValidateUidForPath(uid);
        var gate = _uidLocks.GetOrAdd(uid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var path = GetPath(uid);
            if (File.Exists(path))
            {
                PlayerSaveData? loaded;
                var needsCorruptBackup = false;
                var nullTracker = new LenientNullTracker();
                var prevTracker = ActiveNullTracker.Value;
                ActiveNullTracker.Value = nullTracker;
                try
                {
                    await using var fs = OpenSharedRead(path);
                    loaded = await JsonSerializer.DeserializeAsync<PlayerSaveData>(fs, JsonOpts, ct);
                    loaded?.CharBag?.Chars?.RemoveAll(c => c is null);
                    if (loaded is null || loaded.CharBag?.Chars is null || loaded.CharBag.Chars.Count == 0)
                        needsCorruptBackup = true;
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "Save file for uid '{Uid}' contains invalid JSON; backing up uniquely and recreating defaults.", uid);
                    loaded = null;
                    needsCorruptBackup = true;
                }
                finally
                {
                    ActiveNullTracker.Value = prevTracker;
                }

                if (!needsCorruptBackup && loaded is not null)
                {
                    if (nullTracker.NullPrimitiveCount > 0)
                    {
                        _logger.LogWarning(
                            "Save file for uid '{Uid}' contained {NullCount} null primitive field(s); coerced to default values.",
                            uid,
                            nullTracker.NullPrimitiveCount);
                    }

                    var canonicalUid = ResolveAuthoritativeUid(path, uid);
                    var uidChanged = !string.Equals(loaded.Uid, canonicalUid, StringComparison.Ordinal);
                    if (uidChanged && !string.IsNullOrWhiteSpace(loaded.Uid) &&
                        !string.Equals(loaded.Uid, canonicalUid, StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogWarning(
                            "Save file '{File}' had mismatched internal uid '{InternalUid}'; enforcing authoritative filename uid '{CanonicalUid}'.",
                            path,
                            loaded.Uid,
                            canonicalUid);
                    }
                    loaded.Uid = canonicalUid;

                    var collectionsHealed = SanitizeDeserializedCollections(loaded);
                    var numericSanitized = SanitizePlayerNumericFields(loaded);
                    var sanitized = nullTracker.NullPrimitiveCount > 0 || collectionsHealed || numericSanitized;
                    var migrated = DefaultPlayerFactory.EnsureSchemaDefaults(loaded, assets);
                    var roleChanged = await EnsureUniqueRoleIdAsync(loaded.Uid, loaded, ct);
                    var shortIdChanged = false;
                    if (string.IsNullOrWhiteSpace(loaded.Base.ShortId) && loaded.Base.RoleId > 0)
                    {
                        loaded.Base.ShortId = loaded.Base.RoleId.ToString();
                        shortIdChanged = true;
                    }

                    if (loaded.ItemBag.NextWeaponInstId <= loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max())
                        loaded.ItemBag.NextWeaponInstId = loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max() + 1;
                    if (loaded.CharBag.NextCharObjId <= loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max())
                        loaded.CharBag.NextCharObjId = loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max() + 1;

                    if (uidChanged || sanitized || migrated || roleChanged || shortIdChanged)
                    {
                        await WriteAtomicInternalAsync(path, loaded, ct);
                        if (migrated)
                        {
                            _logger.LogInformation(
                                "Migrated player '{Uid}' save to schema v{Version}.",
                                loaded.Uid,
                                PlayerSaveData.CurrentSchemaVersion);
                        }
                        if (roleChanged)
                        {
                            _logger.LogInformation(
                                "Assigned unique roleId {RoleId} to player '{Uid}'.",
                                loaded.Base.RoleId,
                                loaded.Uid);
                        }
                    }

                    return loaded;
                }

                if (needsCorruptBackup)
                {
                    var corruptBackup = $"{path}.corrupt.{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}.{Guid.NewGuid():N}";
                    File.Copy(path, corruptBackup, overwrite: false);
                }
            }

            var created = DefaultPlayerFactory.CreateDefault(uid, assets);
            var (allocatedRoleId, newlyAllocated) = await AllocateNewRoleIdAsync(uid, ct);
            created.Base.RoleId = allocatedRoleId;
            created.Base.ShortId = allocatedRoleId.ToString();
            try
            {
                await WriteAtomicInternalAsync(path, created, ct);
            }
            catch
            {
                if (newlyAllocated)
                    await ReleaseUnpersistedRoleIdAsync(uid, allocatedRoleId);
                throw;
            }
            return created;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<PlayerSaveData?> LoadIfExistsAsync(string uid, AssetManager assets, CancellationToken ct = default)
    {
        ValidateUidForPath(uid);
        var gate = _uidLocks.GetOrAdd(uid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var path = GetPath(uid);
            if (!File.Exists(path))
                return null;

            try
            {
                PlayerSaveData? loaded;
                var nullTracker = new LenientNullTracker();
                var prevTracker = ActiveNullTracker.Value;
                ActiveNullTracker.Value = nullTracker;
                try
                {
                    await using var fs = OpenSharedRead(path);
                    loaded = await JsonSerializer.DeserializeAsync<PlayerSaveData>(fs, JsonOpts, ct);
                }
                finally
                {
                    ActiveNullTracker.Value = prevTracker;
                }

                loaded?.CharBag?.Chars?.RemoveAll(c => c is null);
                if (loaded is null || loaded.CharBag?.Chars is null || loaded.CharBag.Chars.Count == 0)
                    return null;

                if (nullTracker.NullPrimitiveCount > 0)
                {
                    _logger.LogWarning(
                        "Save file for uid '{Uid}' contained {NullCount} null primitive field(s); coerced to default values.",
                        uid,
                        nullTracker.NullPrimitiveCount);
                }

                var canonicalUid = ResolveAuthoritativeUid(path, uid);
                var uidChanged = !string.Equals(loaded.Uid, canonicalUid, StringComparison.Ordinal);
                if (uidChanged && !string.IsNullOrWhiteSpace(loaded.Uid) &&
                    !string.Equals(loaded.Uid, canonicalUid, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning(
                        "Save file '{File}' had mismatched internal uid '{InternalUid}'; enforcing authoritative filename uid '{CanonicalUid}'.",
                        path,
                        loaded.Uid,
                        canonicalUid);
                }
                loaded.Uid = canonicalUid;

                var collectionsHealed = SanitizeDeserializedCollections(loaded);
                var numericSanitized = SanitizePlayerNumericFields(loaded);
                var sanitized = nullTracker.NullPrimitiveCount > 0 || collectionsHealed || numericSanitized;
                DefaultPlayerFactory.EnsureSchemaDefaults(loaded, assets);
                var roleChanged = await EnsureUniqueRoleIdAsync(canonicalUid, loaded, ct);
                if (loaded.ItemBag.NextWeaponInstId <= loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max())
                    loaded.ItemBag.NextWeaponInstId = loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max() + 1;
                if (loaded.CharBag.NextCharObjId <= loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max())
                    loaded.CharBag.NextCharObjId = loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max() + 1;

                if (uidChanged || sanitized || roleChanged)
                {
                    await WriteAtomicInternalAsync(path, loaded, ct);
                    if (roleChanged)
                    {
                        _logger.LogInformation(
                            "Assigned unique roleId {RoleId} to player '{Uid}'.",
                            loaded.Base.RoleId,
                            canonicalUid);
                    }
                }

                return loaded;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read save file for uid '{Uid}'.", uid);
                return null;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<string?> FindUidByRoleIdAsync(ulong roleId, CancellationToken ct = default)
    {
        if (roleId == 0)
            return null;

        await _roleIndexLock.WaitAsync(ct);
        try
        {
            await EnsureRoleIndexLoadedLockedAsync(ct);
            return _roleIdToUid.TryGetValue(roleId, out var uid) ? uid : null;
        }
        finally
        {
            _roleIndexLock.Release();
        }
    }

    public async Task<PlayerSaveData?> LoadByRoleIdAsync(ulong roleId, AssetManager assets, CancellationToken ct = default)
    {
        var uid = await FindUidByRoleIdAsync(roleId, ct);
        if (uid is null)
            return null;

        return await LoadIfExistsAsync(uid, assets, ct);
    }

    public async Task<IReadOnlyList<PlayerSaveData>> ListAllPlayersAsync(AssetManager assets, CancellationToken ct = default)
    {
        var uids = await ListUidsAsync(ct);
        var result = new List<PlayerSaveData>(uids.Count);
        foreach (var uid in uids)
        {
            if (!IsValidUid(uid))
                continue;

            var player = await LoadIfExistsAsync(uid, assets, ct);
            if (player is not null)
                result.Add(player);
        }

        return result;
    }

    public async Task SaveAsync(PlayerSaveData player, CancellationToken ct = default)
    {
        ValidateUidForPath(player.Uid);
        var gate = _uidLocks.GetOrAdd(player.Uid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var path = GetPath(player.Uid);
            player.Uid = ResolveAuthoritativeUid(path, player.Uid);
            player.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
            await EnsureUniqueRoleIdAsync(player.Uid, player, ct);
            if (string.IsNullOrWhiteSpace(player.Base.ShortId) && player.Base.RoleId > 0)
                player.Base.ShortId = player.Base.RoleId.ToString();
            await WriteAtomicInternalAsync(path, player, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> MutatePlayerAsync(
        string uid,
        AssetManager assets,
        PlayerSaveData? livePlayer,
        Func<PlayerSaveData, Task<bool>> mutator,
        CancellationToken ct = default)
    {
        ValidateUidForPath(uid);
        var gate = _uidLocks.GetOrAdd(uid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var path = GetPath(uid);
            var canonicalUid = ResolveAuthoritativeUid(path, uid);
            var player = livePlayer ?? await LoadUnlockedIfExistsAsync(path, canonicalUid, assets, ct);
            if (player is null)
                return false;

            player.Uid = canonicalUid;
            var dirty = await mutator(player);
            if (dirty)
            {
                player.Uid = canonicalUid;
                player.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
                await EnsureUniqueRoleIdAsync(canonicalUid, player, ct);
                if (string.IsNullOrWhiteSpace(player.Base.ShortId) && player.Base.RoleId > 0)
                    player.Base.ShortId = player.Base.RoleId.ToString();
                await WriteAtomicInternalAsync(path, player, ct);
            }
            return dirty;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> MutateTwoPlayersAsync(
        string uidA,
        string uidB,
        AssetManager assets,
        PlayerSaveData? liveA,
        PlayerSaveData? liveB,
        Func<PlayerSaveData, PlayerSaveData, Task<bool>> mutator,
        CancellationToken ct = default)
    {
        ValidateUidForPath(uidA);
        ValidateUidForPath(uidB);
        if (string.Equals(uidA, uidB, StringComparison.OrdinalIgnoreCase))
            return false;

        var firstFirst = StringComparer.OrdinalIgnoreCase.Compare(uidA, uidB) <= 0;
        var gate1 = _uidLocks.GetOrAdd(firstFirst ? uidA : uidB, _ => new SemaphoreSlim(1, 1));
        var gate2 = _uidLocks.GetOrAdd(firstFirst ? uidB : uidA, _ => new SemaphoreSlim(1, 1));

        await gate1.WaitAsync(ct);
        try
        {
            await gate2.WaitAsync(ct);
            try
            {
                var pathA = GetPath(uidA);
                var pathB = GetPath(uidB);
                var canonicalA = ResolveAuthoritativeUid(pathA, uidA);
                var canonicalB = ResolveAuthoritativeUid(pathB, uidB);
                var pA = liveA ?? await LoadUnlockedIfExistsAsync(pathA, canonicalA, assets, ct);
                var pB = liveB ?? await LoadUnlockedIfExistsAsync(pathB, canonicalB, assets, ct);
                if (pA is null || pB is null)
                    return false;

                pA.Uid = canonicalA;
                pB.Uid = canonicalB;
                var dirty = await mutator(pA, pB);
                if (dirty)
                {
                    pA.Uid = canonicalA;
                    pB.Uid = canonicalB;
                    pA.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
                    pB.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
                    await EnsureUniqueRoleIdAsync(canonicalA, pA, ct);
                    await EnsureUniqueRoleIdAsync(canonicalB, pB, ct);
                    await WriteAtomicInternalAsync(pathA, pA, ct);
                    await WriteAtomicInternalAsync(pathB, pB, ct);
                }
                return dirty;
            }
            finally
            {
                gate2.Release();
            }
        }
        finally
        {
            gate1.Release();
        }
    }

    private async Task<PlayerSaveData?> LoadUnlockedIfExistsAsync(string path, string uid, AssetManager assets, CancellationToken ct)
    {
        if (!File.Exists(path))
            return null;

        await using var fs = OpenSharedRead(path);
        var loaded = await JsonSerializer.DeserializeAsync<PlayerSaveData>(fs, JsonOpts, ct);
        loaded?.CharBag?.Chars?.RemoveAll(c => c is null);
        if (loaded is null || loaded.CharBag?.Chars is null || loaded.CharBag.Chars.Count == 0)
            return null;

        loaded.Uid = ResolveAuthoritativeUid(path, uid);
        SanitizeDeserializedCollections(loaded);
        SanitizePlayerNumericFields(loaded);
        DefaultPlayerFactory.EnsureSchemaDefaults(loaded, assets);
        return loaded;
    }

    public Task<bool> ExistsAsync(string uid, CancellationToken ct = default)
    {
        ValidateUidForPath(uid);
        return Task.FromResult(File.Exists(GetPath(uid)));
    }

    public Task<IReadOnlyList<string>> ListUidsAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_playersDir))
            return Task.FromResult<IReadOnlyList<string>>([]);

        var uids = Directory.EnumerateFiles(_playersDir, "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<IReadOnlyList<string>>(uids);
    }

    private void SeedUidPathCache()
    {
        if (!Directory.Exists(_playersDir))
            return;

        foreach (var file in Directory.EnumerateFiles(_playersDir, "*.json"))
        {
            var fileUid = Path.GetFileNameWithoutExtension(file);
            if (IsValidUid(fileUid))
                _uidPathCache[fileUid] = file;
        }
    }

    private string GetPath(string uid)
    {
        if (_uidPathCache.TryGetValue(uid, out var cachedPath))
        {
            if (File.Exists(cachedPath))
                return cachedPath;

            _uidPathCache.TryRemove(new KeyValuePair<string, string>(uid, cachedPath));
        }

        if (Directory.Exists(_playersDir))
        {
            string? match = null;
            if (OperatingSystem.IsWindows())
            {
                match = Directory.EnumerateFiles(_playersDir, $"{uid}.json")
                    .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), uid, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                var exact = Path.Combine(_playersDir, $"{uid}.json");
                if (File.Exists(exact))
                {
                    match = exact;
                }
                else
                {
                    match = Directory.EnumerateFiles(_playersDir, "*.json")
                        .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), uid, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (match is not null)
            {
                var fileUid = Path.GetFileNameWithoutExtension(match);
                if (IsValidUid(fileUid))
                    _uidPathCache[fileUid] = match;
                return match;
            }
        }

        return Path.Combine(_playersDir, $"{uid}.json");
    }

    private static string ResolveAuthoritativeUid(string path, string fallbackUid)
    {
        var fileUid = Path.GetFileNameWithoutExtension(path);
        return IsValidUid(fileUid) ? fileUid : fallbackUid;
    }

    public static bool SanitizePlayerNumericFields(PlayerSaveData player)
    {
        var changed = false;

        static bool SanitizeDouble(ref double value, double fallback)
        {
            if (double.IsFinite(value))
                return false;
            value = fallback;
            return true;
        }

        static bool SanitizeFloat(ref float value, float fallback)
        {
            if (float.IsFinite(value))
                return false;
            value = fallback;
            return true;
        }

        static bool SanitizeFloatArray(float[]? arr, float fallback = 0f)
        {
            if (arr is null)
                return false;
            var modified = false;
            for (var i = 0; i < arr.Length; i++)
            {
                if (!float.IsFinite(arr[i]))
                {
                    arr[i] = fallback;
                    modified = true;
                }
            }
            return modified;
        }

        if (player.CharBag?.Chars is not null)
        {
            foreach (var ch in player.CharBag.Chars)
            {
                if (ch is null) continue;
                if (ch.Level <= 0)
                {
                    ch.Level = 1;
                    changed = true;
                }
                var hp = ch.Hp;
                if (SanitizeDouble(ref hp, ch.IsDead ? 0.0 : 100.0))
                {
                    ch.Hp = hp;
                    changed = true;
                }

                var sp = ch.UltimateSp;
                if (SanitizeFloat(ref sp, 0f))
                {
                    ch.UltimateSp = sp;
                    changed = true;
                }
            }
        }

        if (player.Scene is not null)
        {
            changed |= SanitizeFloatArray(player.Scene.Position);
            changed |= SanitizeFloatArray(player.Scene.Rotation);
        }

        if (player.Dungeon is not null)
        {
            changed |= SanitizeFloatArray(player.Dungeon.ReturnPosition);
        }

        if (player.Sandbox is not null)
        {
            var statMult = player.Sandbox.CharStatMultiplier;
            if (SanitizeDouble(ref statMult, 1.0))
            {
                player.Sandbox.CharStatMultiplier = statMult;
                changed = true;
            }

            if (player.Sandbox.Bookmarks is not null)
            {
                foreach (var bm in player.Sandbox.Bookmarks)
                {
                    if (bm is null) continue;
                    var x = bm.X;
                    var y = bm.Y;
                    var z = bm.Z;
                    if (SanitizeFloat(ref x, 0f)) { bm.X = x; changed = true; }
                    if (SanitizeFloat(ref y, 0f)) { bm.Y = y; changed = true; }
                    if (SanitizeFloat(ref z, 0f)) { bm.Z = z; changed = true; }
                }
            }
        }

        if (player.Spaceship is not null)
        {
            if (player.Spaceship.Rooms is not null)
            {
                foreach (var room in player.Spaceship.Rooms.Values)
                {
                    if (room?.GrowBoxes is null) continue;
                    foreach (var box in room.GrowBoxes)
                    {
                        if (box is null) continue;
                        var prog = box.Progress;
                        if (SanitizeFloat(ref prog, 0f)) { box.Progress = prog; changed = true; }
                    }
                }
            }

            if (player.Spaceship.GuestRoom is not null)
            {
                var clueProg = player.Spaceship.GuestRoom.CollectClueProgress;
                if (SanitizeDouble(ref clueProg, 0.0)) { player.Spaceship.GuestRoom.CollectClueProgress = clueProg; changed = true; }
            }

            if (player.Spaceship.Chars is not null)
            {
                foreach (var ch in player.Spaceship.Chars.Values)
                {
                    if (ch is null) continue;
                    var str = ch.PhysicalStrength;
                    if (SanitizeFloat(ref str, 10000f)) { ch.PhysicalStrength = str; changed = true; }
                }
            }

            if (player.Spaceship.Expedition?.Regions is not null)
            {
                foreach (var region in player.Spaceship.Expedition.Regions.Values)
                {
                    if (region?.Expeditions is null) continue;
                    foreach (var exp in region.Expeditions)
                    {
                        if (exp is null) continue;
                        var prog = exp.Progress;
                        if (SanitizeFloat(ref prog, 0f)) { exp.Progress = prog; changed = true; }
                    }
                }
            }
        }

        if (player.WorldPois is not null)
        {
            if (player.WorldPois.DynamicMapMarks is not null)
            {
                foreach (var mark in player.WorldPois.DynamicMapMarks)
                {
                    if (mark is null) continue;
                    var x = mark.X;
                    var y = mark.Y;
                    var z = mark.Z;
                    if (SanitizeFloat(ref x, 0f)) { mark.X = x; changed = true; }
                    if (SanitizeFloat(ref y, 0f)) { mark.Y = y; changed = true; }
                    if (SanitizeFloat(ref z, 0f)) { mark.Z = z; changed = true; }
                }
            }

            changed |= SanitizeFloatArray(player.WorldPois.LastSafeZonePos);
        }

        if (player.Social?.ChatThreads is not null)
        {
            foreach (var thread in player.Social.ChatThreads.Values)
            {
                if (thread?.Messages is null) continue;
                foreach (var msg in thread.Messages)
                {
                    if (msg is null) continue;
                    changed |= SanitizeFloatArray(msg.Pos);
                }
            }
        }

        return changed;
    }

    private static FileStream OpenSharedRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);

    internal static async Task MoveFileWithRetryAsync(
        string sourcePath,
        string targetPath,
        CancellationToken ct,
        int maxAttempts = 8,
        int initialDelayMs = 15)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(sourcePath, targetPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && IsTransientMoveException(ex))
            {
                var delayMs = Math.Min(initialDelayMs * (1 << (attempt - 1)), 250);
                await Task.Delay(delayMs, ct);
            }
        }
    }

    private static bool IsTransientMoveException(Exception ex) =>
        ex is UnauthorizedAccessException ||
        (ex is IOException &&
         ex is not FileNotFoundException &&
         ex is not DirectoryNotFoundException &&
         ex is not PathTooLongException);

    private async Task WriteAtomicInternalAsync(string targetPath, PlayerSaveData player, CancellationToken ct)
    {
        SanitizePlayerNumericFields(player);

        var dir = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(dir);

        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fs, player, JsonOpts, ct);
                await fs.FlushAsync(ct);
            }

            await MoveFileWithRetryAsync(tempPath, targetPath, ct);
            var fileUid = Path.GetFileNameWithoutExtension(targetPath);
            if (IsValidUid(fileUid))
                _uidPathCache[fileUid] = targetPath;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best effort cleanup */ }
            }
        }
    }

    // Lock ordering invariant: callers may hold _uidLocks[uid], never hold _roleIndexLock while acquiring _uidLocks.
    private async Task EnsureRoleIndexLoadedLockedAsync(CancellationToken ct)
    {
        if (_roleIndexLoaded)
            return;

        _roleIdToUid.Clear();
        _uidToRoleId.Clear();
        ulong maxRoleId = 0;

        if (Directory.Exists(_playersDir))
        {
            var files = Directory.EnumerateFiles(_playersDir, "*.json")
                .Select(f => (Path: f, Uid: Path.GetFileNameWithoutExtension(f)))
                .Where(x => IsValidUid(x.Uid))
                .OrderByDescending(x => string.Equals(x.Uid, "73y352y", StringComparison.Ordinal))
                .ThenBy(x => x.Uid, StringComparer.Ordinal)
                .ToList();

            foreach (var (filePath, fileUid) in files)
            {
                try
                {
                    await using var fs = OpenSharedRead(filePath);
                    using var doc = await JsonDocument.ParseAsync(fs, cancellationToken: ct);
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                        continue;

                    var uid = fileUid;
                    if (TryGetPropertyCaseInsensitive(root, "uid", out var uidEl) &&
                        uidEl.ValueKind == JsonValueKind.String)
                    {
                        var rawUid = uidEl.GetString();
                        if (!string.IsNullOrWhiteSpace(rawUid) && IsValidUid(rawUid))
                            uid = fileUid; // filename is authoritative on disk
                    }

                    ulong roleId = 0;
                    if (TryGetPropertyCaseInsensitive(root, "base", out var baseEl) &&
                        baseEl.ValueKind == JsonValueKind.Object &&
                        TryGetPropertyCaseInsensitive(baseEl, "roleId", out var roleEl) &&
                        roleEl.TryGetUInt64(out var parsedRoleId))
                    {
                        roleId = parsedRoleId;
                    }

                    if (roleId == 0)
                        continue;

                    if (roleId > maxRoleId)
                        maxRoleId = roleId;

                    if (_roleIdToUid.ContainsKey(roleId))
                    {
                        _logger.LogWarning(
                            "Duplicate roleId {RoleId} found on disk for uid '{Uid}'; it will be reassigned on load.",
                            roleId,
                            uid);
                        continue;
                    }

                    _roleIdToUid[roleId] = uid;
                    _uidToRoleId[uid] = roleId;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Skipping unreadable save file '{File}' during roleId index scan.", filePath);
                }
            }
        }

        _nextRoleId = maxRoleId == 0 ? 1UL : maxRoleId + 1UL;
        _roleIndexLoaded = true;
    }

    private async Task<bool> EnsureUniqueRoleIdAsync(string uid, PlayerSaveData player, CancellationToken ct)
    {
        await _roleIndexLock.WaitAsync(ct);
        try
        {
            await EnsureRoleIndexLoadedLockedAsync(ct);

            var currentRoleId = player.Base.RoleId;
            if (currentRoleId > 0 &&
                (!_roleIdToUid.TryGetValue(currentRoleId, out var owner) ||
                 string.Equals(owner, uid, StringComparison.OrdinalIgnoreCase)))
            {
                if (_uidToRoleId.TryGetValue(uid, out var previousId) &&
                    previousId != currentRoleId &&
                    _roleIdToUid.TryGetValue(previousId, out var prevOwner) &&
                    string.Equals(prevOwner, uid, StringComparison.OrdinalIgnoreCase))
                {
                    _roleIdToUid.Remove(previousId);
                }

                _roleIdToUid[currentRoleId] = uid;
                _uidToRoleId[uid] = currentRoleId;
                if (currentRoleId >= _nextRoleId)
                    _nextRoleId = currentRoleId + 1UL;
                return false;
            }

            ulong assignedId;
            if (_uidToRoleId.TryGetValue(uid, out var existingId) &&
                existingId > 0 &&
                _roleIdToUid.TryGetValue(existingId, out var existingOwner) &&
                string.Equals(existingOwner, uid, StringComparison.OrdinalIgnoreCase))
            {
                assignedId = existingId;
            }
            else
            {
                assignedId = AllocateNextRoleIdLocked();
                if (_uidToRoleId.TryGetValue(uid, out var oldId) &&
                    _roleIdToUid.TryGetValue(oldId, out var oldOwner) &&
                    string.Equals(oldOwner, uid, StringComparison.OrdinalIgnoreCase))
                {
                    _roleIdToUid.Remove(oldId);
                }

                _roleIdToUid[assignedId] = uid;
                _uidToRoleId[uid] = assignedId;
            }

            player.Base.RoleId = assignedId;
            player.Base.ShortId = assignedId.ToString();
            return true;
        }
        finally
        {
            _roleIndexLock.Release();
        }
    }

    private async Task<(ulong RoleId, bool NewlyAllocated)> AllocateNewRoleIdAsync(string uid, CancellationToken ct)
    {
        await _roleIndexLock.WaitAsync(ct);
        try
        {
            await EnsureRoleIndexLoadedLockedAsync(ct);

            if (_uidToRoleId.TryGetValue(uid, out var existingId) &&
                existingId > 0 &&
                _roleIdToUid.TryGetValue(existingId, out var owner) &&
                string.Equals(owner, uid, StringComparison.OrdinalIgnoreCase))
            {
                return (existingId, false);
            }

            var newId = AllocateNextRoleIdLocked();
            _roleIdToUid[newId] = uid;
            _uidToRoleId[uid] = newId;
            return (newId, true);
        }
        finally
        {
            _roleIndexLock.Release();
        }
    }

    private async Task ReleaseUnpersistedRoleIdAsync(string uid, ulong roleId)
    {
        await _roleIndexLock.WaitAsync(CancellationToken.None);
        try
        {
            if (_roleIdToUid.TryGetValue(roleId, out var owner) &&
                string.Equals(owner, uid, StringComparison.OrdinalIgnoreCase))
            {
                _roleIdToUid.Remove(roleId);
            }

            if (_uidToRoleId.TryGetValue(uid, out var mappedId) && mappedId == roleId)
                _uidToRoleId.Remove(uid);
        }
        finally
        {
            _roleIndexLock.Release();
        }
    }

    private ulong AllocateNextRoleIdLocked()
    {
        if (_nextRoleId == 0)
            _nextRoleId = 1;
        while (_roleIdToUid.ContainsKey(_nextRoleId))
            _nextRoleId++;
        return _nextRoleId++;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    public async Task RegisterShareCodeAsync(string shareCode, SharedBlueprintIndexEntry entry, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(shareCode))
            return;

        await _shareCodeLock.WaitAsync(ct);
        try
        {
            await EnsureShareCodesLoadedLockedAsync(ct, throwOnFailure: true);
            _shareCodes[shareCode] = entry;
            Directory.CreateDirectory(Path.GetDirectoryName(_shareCodesPath)!);
            var tmp = $"{_shareCodesPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(_shareCodes, JsonOpts);
                await File.WriteAllTextAsync(tmp, json, ct);
                await MoveFileWithRetryAsync(tmp, _shareCodesPath, ct);
            }
            finally
            {
                if (File.Exists(tmp))
                {
                    try { File.Delete(tmp); } catch { /* best effort cleanup */ }
                }
            }
        }
        finally
        {
            _shareCodeLock.Release();
        }
    }

    public async Task<SharedBlueprintIndexEntry?> ResolveShareCodeAsync(string shareCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(shareCode))
            return null;

        await _shareCodeLock.WaitAsync(ct);
        try
        {
            var loaded = await EnsureShareCodesLoadedLockedAsync(ct, throwOnFailure: false);
            if (!loaded)
                return null;
            return _shareCodes.TryGetValue(shareCode, out var entry) ? entry : null;
        }
        finally
        {
            _shareCodeLock.Release();
        }
    }

    private async Task<bool> EnsureShareCodesLoadedLockedAsync(CancellationToken ct, bool throwOnFailure)
    {
        if (_shareCodesLoaded)
            return true;

        if (!File.Exists(_shareCodesPath))
        {
            _shareCodes = new Dictionary<string, SharedBlueprintIndexEntry>(StringComparer.Ordinal);
            _shareCodesLoaded = true;
            return true;
        }

        const int maxAttempts = 4;
        Exception? lastEx = null;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var fs = OpenSharedRead(_shareCodesPath);
                var loaded = await JsonSerializer.DeserializeAsync<Dictionary<string, SharedBlueprintIndexEntry>>(fs, JsonOpts, ct);
                _shareCodes = loaded is not null
                    ? new Dictionary<string, SharedBlueprintIndexEntry>(loaded, StringComparer.Ordinal)
                    : new Dictionary<string, SharedBlueprintIndexEntry>(StringComparer.Ordinal);
                _shareCodesLoaded = true;
                return true;
            }
            catch (FileNotFoundException)
            {
                _shareCodes = new Dictionary<string, SharedBlueprintIndexEntry>(StringComparer.Ordinal);
                _shareCodesLoaded = true;
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                lastEx = ex;
                if (attempt < maxAttempts)
                {
                    await Task.Delay(30 * attempt, ct);
                    continue;
                }
            }
        }

        _logger.LogWarning(
            lastEx,
            "Failed to load share_codes.json after {Attempts} attempts; leaving index unloaded so existing data on disk is not overwritten.",
            maxAttempts);

        if (throwOnFailure)
            throw new IOException($"Unable to load existing share_codes.json safely from '{_shareCodesPath}'.", lastEx);

        return false;
    }

    private static bool SanitizeDeserializedCollections(PlayerSaveData loaded)
    {
        var changed = false;

        static bool RemoveNullDictionaryValues<TKey, TValue>(Dictionary<TKey, TValue>? dict)
            where TKey : notnull
            where TValue : class
        {
            if (dict is null || dict.Count == 0)
                return false;

            List<TKey>? nullKeys = null;
            foreach (var (k, v) in dict)
            {
                if (v is null)
                {
                    nullKeys ??= [];
                    nullKeys.Add(k);
                }
            }

            if (nullKeys is null)
                return false;

            foreach (var k in nullKeys)
                dict.Remove(k);
            return true;
        }

        if (loaded.Base is null) { loaded.Base = new(); changed = true; }
        if (loaded.GameVars is null) { loaded.GameVars = new(); changed = true; }
        if (loaded.GameVars.ServerVars is null) { loaded.GameVars.ServerVars = []; changed = true; }
        if (loaded.GameVars.ClientVars is null) { loaded.GameVars.ClientVars = []; changed = true; }
        if (loaded.UnlockedSystems is null) { loaded.UnlockedSystems = []; changed = true; }
        if (loaded.Bitset is null) { loaded.Bitset = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Bitset);
        if (loaded.Wallet is null) { loaded.Wallet = []; changed = true; }
        if (loaded.Adventure is null) { loaded.Adventure = new(); changed = true; }
        if (loaded.DomainDevLevels is null) { loaded.DomainDevLevels = []; changed = true; }
        if (loaded.ItemBag is null) { loaded.ItemBag = new(); changed = true; }
        if (loaded.ItemBag.Weapons is null) { loaded.ItemBag.Weapons = []; changed = true; }
        else if (loaded.ItemBag.Weapons.RemoveAll(w => w is null) > 0) changed = true;
        foreach (var w in loaded.ItemBag.Weapons)
        {
            if (w.WeaponLv == 0)
            {
                w.WeaponLv = 1;
                changed = true;
            }
        }
        if (loaded.ItemBag.Equips is null) { loaded.ItemBag.Equips = []; changed = true; }
        else if (loaded.ItemBag.Equips.RemoveAll(e => e is null) > 0) changed = true;
        if (loaded.ItemBag.Gems is null) { loaded.ItemBag.Gems = []; changed = true; }
        else if (loaded.ItemBag.Gems.RemoveAll(g => g is null) > 0) changed = true;
        if (loaded.ItemBag.StackableDepot is null) { loaded.ItemBag.StackableDepot = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.StackableDepot);
        if (loaded.ItemBag.FactoryDepot is null) { loaded.ItemBag.FactoryDepot = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.FactoryDepot);
        if (loaded.ItemBag.BagGrids is null) { loaded.ItemBag.BagGrids = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.BagGrids);

        if (loaded.Scene is null) { loaded.Scene = new(); changed = true; }
        if (loaded.Gacha is null) { loaded.Gacha = new(); changed = true; }
        if (loaded.Gacha.Pools is null)
        {
            loaded.Gacha.Pools = [];
            changed = true;
        }
        else
        {
            changed |= RemoveNullDictionaryValues(loaded.Gacha.Pools);
            foreach (var poolRec in loaded.Gacha.Pools.Values)
            {
                if (poolRec.CumulativeRewardList is null) { poolRec.CumulativeRewardList = []; changed = true; }
                if (poolRec.OnceAutoRewardCheckMap is null) { poolRec.OnceAutoRewardCheckMap = []; changed = true; }
                if (poolRec.IntervalAutoRewardCheckMap is null) { poolRec.IntervalAutoRewardCheckMap = []; changed = true; }
                if (poolRec.SelectedChoicePackItems is null) { poolRec.SelectedChoicePackItems = []; changed = true; }
            }
        }

        if (loaded.Gacha.Categories is null)
        {
            loaded.Gacha.Categories = [];
            changed = true;
        }
        else
        {
            changed |= RemoveNullDictionaryValues(loaded.Gacha.Categories);
        }

        if (loaded.Shop is null) { loaded.Shop = new(); changed = true; }
        if (loaded.Mission is null) { loaded.Mission = new(); changed = true; }
        if (loaded.Dungeon is null) { loaded.Dungeon = new(); changed = true; }
        if (loaded.Factory is null) { loaded.Factory = new(); changed = true; }
        if (loaded.Factory.Chapters is null) { loaded.Factory.Chapters = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Factory.Chapters);
        if (loaded.Sandbox is null) { loaded.Sandbox = new(); changed = true; }
        if (loaded.Spaceship is null) { loaded.Spaceship = new(); changed = true; }
        if (loaded.Spaceship.Rooms is null) { loaded.Spaceship.Rooms = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Spaceship.Rooms);
        if (loaded.Spaceship.Chars is null) { loaded.Spaceship.Chars = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Spaceship.Chars);
        if (loaded.WorldPois is null) { loaded.WorldPois = new(); changed = true; }
        if (loaded.Mail is null) { loaded.Mail = new(); changed = true; }
        if (loaded.RedDot is null) { loaded.RedDot = new(); changed = true; }
        if (loaded.BattlePass is null) { loaded.BattlePass = new(); changed = true; }
        if (loaded.ProfileExtras is null) { loaded.ProfileExtras = new(); changed = true; }
        if (loaded.Ranch is null) { loaded.Ranch = new(); changed = true; }
        if (loaded.GameplayModes is null) { loaded.GameplayModes = new(); changed = true; }
        if (loaded.InnManagement is null) { loaded.InnManagement = new(); changed = true; }
        if (loaded.Social is null) { loaded.Social = new(); changed = true; }

        return changed;
    }

    private static bool IsValidUid(string? uid) =>
        !string.IsNullOrEmpty(uid) && uid.Length <= 16 && uid.All(char.IsAsciiLetterOrDigit);

    private static void ValidateUidForPath(string uid)
    {
        if (!IsValidUid(uid))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));
    }

    private sealed class LenientInt32Converter : JsonConverter<int>
    {
        public override bool HandleNull => true;

        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return 0;
            }
            if (reader.TokenType == JsonTokenType.String &&
                int.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return reader.GetInt32();
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override int ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            int.Parse(reader.GetString() ?? throw new JsonException("Null int dictionary key."), NumberStyles.Integer, CultureInfo.InvariantCulture);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class LenientUInt32Converter : JsonConverter<uint>
    {
        public override bool HandleNull => true;

        public override uint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return 0u;
            }
            if (reader.TokenType == JsonTokenType.String &&
                uint.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return reader.GetUInt32();
        }

        public override void Write(Utf8JsonWriter writer, uint value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override uint ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            uint.Parse(reader.GetString() ?? throw new JsonException("Null uint dictionary key."), NumberStyles.Integer, CultureInfo.InvariantCulture);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, uint value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class LenientInt64Converter : JsonConverter<long>
    {
        public override bool HandleNull => true;

        public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return 0L;
            }
            if (reader.TokenType == JsonTokenType.String &&
                long.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return reader.GetInt64();
        }

        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override long ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            long.Parse(reader.GetString() ?? throw new JsonException("Null long dictionary key."), NumberStyles.Integer, CultureInfo.InvariantCulture);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class LenientUInt64Converter : JsonConverter<ulong>
    {
        public override bool HandleNull => true;

        public override ulong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return 0UL;
            }
            if (reader.TokenType == JsonTokenType.String &&
                ulong.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return reader.GetUInt64();
        }

        public override void Write(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override ulong ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ulong.Parse(reader.GetString() ?? throw new JsonException("Null ulong dictionary key."), NumberStyles.Integer, CultureInfo.InvariantCulture);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class LenientSingleConverter : JsonConverter<float>
    {
        public override bool HandleNull => true;

        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return 0f;
            }
            if (reader.TokenType == JsonTokenType.String &&
                float.TryParse(reader.GetString(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return reader.GetSingle();
        }

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(float.IsFinite(value) ? value : 0f);
    }

    private sealed class LenientDoubleConverter : JsonConverter<double>
    {
        public override bool HandleNull => true;

        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return 0.0;
            }
            if (reader.TokenType == JsonTokenType.String &&
                double.TryParse(reader.GetString(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return reader.GetDouble();
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(double.IsFinite(value) ? value : 0.0);
    }

    private sealed class LenientBooleanConverter : JsonConverter<bool>
    {
        public override bool HandleNull => true;

        public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                ActiveNullTracker.Value?.MarkNullReplaced();
                return false;
            }
            if (reader.TokenType == JsonTokenType.String &&
                bool.TryParse(reader.GetString(), out var parsed))
            {
                return parsed;
            }
            return reader.GetBoolean();
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
            writer.WriteBooleanValue(value);

        public override bool ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            bool.Parse(reader.GetString() ?? throw new JsonException("Null bool dictionary key."));

        public override void WriteAsPropertyName(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value ? "true" : "false");
    }
}
