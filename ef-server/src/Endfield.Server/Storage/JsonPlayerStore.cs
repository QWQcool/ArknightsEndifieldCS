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
        opts.Converters.Add(new LenientInt32ListConverter());
        opts.Converters.Add(new LenientUInt32ListConverter());
        opts.Converters.Add(new LenientInt64ListConverter());
        opts.Converters.Add(new LenientUInt64ListConverter());
        opts.Converters.Add(new LenientInt32HashSetConverter());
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
                byte[]? rawBytes = null;
                var hasNullSchemaVersion = false;
                var needsCorruptBackup = false;
                var nullTracker = new LenientNullTracker();
                var prevTracker = ActiveNullTracker.Value;
                ActiveNullTracker.Value = nullTracker;
                try
                {
                    rawBytes = await ReadAllBytesSharedAsync(path, ct);
                    hasNullSchemaVersion = HasNullTopLevelSchemaVersion(rawBytes);
                    loaded = JsonSerializer.Deserialize<PlayerSaveData>(rawBytes, JsonOpts);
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
                    if (hasNullSchemaVersion && loaded.SchemaVersion == 0)
                        loaded.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;

                    if (nullTracker.NullPrimitiveCount > 0)
                    {
                        _logger.LogWarning(
                            "Save file for uid '{Uid}' contained {NullCount} null primitive/list value(s); healed conservatively.",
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
                        if (nullTracker.NullPrimitiveCount > 0 && rawBytes is not null)
                            await WriteHealedBackupAsync(path, rawBytes, ct);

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
                byte[] rawBytes;
                var hasNullSchemaVersion = false;
                var nullTracker = new LenientNullTracker();
                var prevTracker = ActiveNullTracker.Value;
                ActiveNullTracker.Value = nullTracker;
                try
                {
                    rawBytes = await ReadAllBytesSharedAsync(path, ct);
                    hasNullSchemaVersion = HasNullTopLevelSchemaVersion(rawBytes);
                    loaded = JsonSerializer.Deserialize<PlayerSaveData>(rawBytes, JsonOpts);
                }
                finally
                {
                    ActiveNullTracker.Value = prevTracker;
                }

                loaded?.CharBag?.Chars?.RemoveAll(c => c is null);
                if (loaded is null || loaded.CharBag?.Chars is null || loaded.CharBag.Chars.Count == 0)
                    return null;

                if (hasNullSchemaVersion && loaded.SchemaVersion == 0)
                    loaded.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;

                if (nullTracker.NullPrimitiveCount > 0)
                {
                    _logger.LogWarning(
                        "Save file for uid '{Uid}' contained {NullCount} null primitive/list value(s); healed conservatively.",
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
                var roleChanged = await EnsureUniqueRoleIdAsync(canonicalUid, loaded, ct);
                if (loaded.ItemBag.NextWeaponInstId <= loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max())
                    loaded.ItemBag.NextWeaponInstId = loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max() + 1;
                if (loaded.CharBag.NextCharObjId <= loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max())
                    loaded.CharBag.NextCharObjId = loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max() + 1;

                if (uidChanged || sanitized || migrated || roleChanged)
                {
                    if (nullTracker.NullPrimitiveCount > 0)
                        await WriteHealedBackupAsync(path, rawBytes, ct);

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

        var rawBytes = await ReadAllBytesSharedAsync(path, ct);
        var hasNullSchemaVersion = HasNullTopLevelSchemaVersion(rawBytes);
        var loaded = JsonSerializer.Deserialize<PlayerSaveData>(rawBytes, JsonOpts);
        loaded?.CharBag?.Chars?.RemoveAll(c => c is null);
        if (loaded is null || loaded.CharBag?.Chars is null || loaded.CharBag.Chars.Count == 0)
            return null;

        if (hasNullSchemaVersion && loaded.SchemaVersion == 0)
            loaded.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;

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

        if (player.Factory?.Chapters is not null)
        {
            static bool SanitizeInteractiveParamFloats(FactoryInteractiveParamState? param)
            {
                if (param is null)
                    return false;
                var pChanged = false;
                pChanged |= SanitizeFloatArray(param.Position);
                pChanged |= SanitizeFloatArray(param.Rotation);
                if (param.Properties is not null)
                {
                    foreach (var prop in param.Properties.Values)
                    {
                        if (prop?.FloatValues is null)
                            continue;
                        for (var i = 0; i < prop.FloatValues.Count; i++)
                        {
                            var fv = prop.FloatValues[i];
                            if (SanitizeFloat(ref fv, 0f))
                            {
                                prop.FloatValues[i] = fv;
                                pChanged = true;
                            }
                        }
                    }
                }
                return pChanged;
            }

            foreach (var ch in player.Factory.Chapters.Values)
            {
                if (ch is null)
                    continue;
                if (ch.Nodes is not null)
                {
                    foreach (var node in ch.Nodes)
                    {
                        if (node is not null)
                            changed |= SanitizeInteractiveParamFloats(node.InteractiveParam);
                    }
                }
                if (ch.PendingBatches is not null)
                {
                    foreach (var batch in ch.PendingBatches.Values)
                    {
                        if (batch?.Nodes is null)
                            continue;
                        foreach (var node in batch.Nodes)
                        {
                            if (node is not null)
                                changed |= SanitizeInteractiveParamFloats(node.InteractiveParam);
                        }
                    }
                }
            }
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
            changed |= SanitizeFloatArray(player.WorldPois.LastSafeZoneRot);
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

    private static async Task<byte[]> ReadAllBytesSharedAsync(string path, CancellationToken ct)
    {
        await using var fs = OpenSharedRead(path);
        using var ms = new MemoryStream(fs.CanSeek && fs.Length <= int.MaxValue ? (int)fs.Length : 0);
        await fs.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    private static async Task WriteHealedBackupAsync(string path, byte[] rawBytes, CancellationToken ct)
    {
        var healedBackup = $"{path}.healed.{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}.{Guid.NewGuid():N}.bak";
        await File.WriteAllBytesAsync(healedBackup, rawBytes, ct);
    }

    private static bool HasNullTopLevelSchemaVersion(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length >= 3 && utf8Json[0] == 0xEF && utf8Json[1] == 0xBB && utf8Json[2] == 0xBF)
            utf8Json = utf8Json[3..];

        try
        {
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                return false;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return false;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    return false;

                var isSchemaVersion = string.Equals(reader.GetString(), "schemaVersion", StringComparison.OrdinalIgnoreCase);
                if (!reader.Read())
                    return false;

                if (isSchemaVersion)
                    return reader.TokenType == JsonTokenType.Null;

                reader.Skip();
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static bool TryReadLenientUInt64(JsonElement el, out ulong value)
    {
        if (el.ValueKind == JsonValueKind.Number)
            return el.TryGetUInt64(out value);

        if (el.ValueKind == JsonValueKind.String)
            return ulong.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        value = 0;
        return false;
    }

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
                        TryReadLenientUInt64(roleEl, out var parsedRoleId))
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

        static bool RemoveNullListEntries<T>(List<T>? list) where T : class =>
            list is not null && list.RemoveAll(static item => item is null) > 0;

        if (loaded.Base is null) { loaded.Base = new(); changed = true; }
        if (loaded.GameVars is null) { loaded.GameVars = new(); changed = true; }
        if (loaded.GameVars.ServerVars is null) { loaded.GameVars.ServerVars = []; changed = true; }
        if (loaded.GameVars.ClientVars is null) { loaded.GameVars.ClientVars = []; changed = true; }
        if (loaded.UnlockedSystems is null) { loaded.UnlockedSystems = []; changed = true; }
        if (loaded.Bitset is null) { loaded.Bitset = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Bitset);
        if (loaded.Wallet is null) { loaded.Wallet = []; changed = true; }
        if (loaded.Adventure is null) { loaded.Adventure = new(); changed = true; }
        if (loaded.Adventure.ClaimedAdventureLevels is null) { loaded.Adventure.ClaimedAdventureLevels = []; changed = true; }
        if (loaded.Adventure.DailyActivationGatheredRewardIds is null) { loaded.Adventure.DailyActivationGatheredRewardIds = []; changed = true; }
        if (loaded.Adventure.ClaimedBookStageRewards is null) { loaded.Adventure.ClaimedBookStageRewards = []; changed = true; }
        if (loaded.Adventure.Tasks is null) { loaded.Adventure.Tasks = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Adventure.Tasks);
        if (loaded.DomainDevLevels is null) { loaded.DomainDevLevels = []; changed = true; }

        if (loaded.ItemBag is null) { loaded.ItemBag = new(); changed = true; }
        if (loaded.ItemBag.Weapons is null) { loaded.ItemBag.Weapons = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.ItemBag.Weapons);
        foreach (var w in loaded.ItemBag.Weapons)
        {
            if (w.WeaponLv == 0)
            {
                w.WeaponLv = 1;
                changed = true;
            }
        }
        if (loaded.ItemBag.Equips is null) { loaded.ItemBag.Equips = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.ItemBag.Equips);
        foreach (var e in loaded.ItemBag.Equips)
        {
            if (e.Enhance is null) { e.Enhance = []; changed = true; }
            if (e.EnhanceFailedTimes is null) { e.EnhanceFailedTimes = []; changed = true; }
            changed |= RemoveNullDictionaryValues(e.EnhanceFailedTimes);
        }
        if (loaded.ItemBag.Gems is null) { loaded.ItemBag.Gems = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.ItemBag.Gems);
        foreach (var g in loaded.ItemBag.Gems)
        {
            if (g.Terms is null) { g.Terms = []; changed = true; }
            else changed |= RemoveNullListEntries(g.Terms);
        }
        if (loaded.ItemBag.EquipFormulaSelects is null) { loaded.ItemBag.EquipFormulaSelects = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.EquipFormulaSelects);
        if (loaded.ItemBag.EquipPresets is null) { loaded.ItemBag.EquipPresets = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.ItemBag.EquipPresets);
        foreach (var p in loaded.ItemBag.EquipPresets)
        {
            if (p.Equips is null) { p.Equips = []; changed = true; }
        }
        if (loaded.ItemBag.WeaponGemWishList is null) { loaded.ItemBag.WeaponGemWishList = []; changed = true; }
        if (loaded.ItemBag.StackableDepot is null) { loaded.ItemBag.StackableDepot = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.StackableDepot);
        if (loaded.ItemBag.FactoryDepot is null) { loaded.ItemBag.FactoryDepot = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.FactoryDepot);
        if (loaded.ItemBag.BagGrids is null) { loaded.ItemBag.BagGrids = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ItemBag.BagGrids);
        if (loaded.ItemBag.QuickBar is null) { loaded.ItemBag.QuickBar = []; changed = true; }
        if (loaded.ItemBag.LostAndFoundItems is null) { loaded.ItemBag.LostAndFoundItems = []; changed = true; }
        if (loaded.ItemBag.ConfirmedExpireRecordIds is null) { loaded.ItemBag.ConfirmedExpireRecordIds = []; changed = true; }

        if (loaded.CharBag is null) { loaded.CharBag = new(); changed = true; }
        if (loaded.CharBag.Chars is null) { loaded.CharBag.Chars = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.CharBag.Chars);
        foreach (var c in loaded.CharBag.Chars)
        {
            if (c.Talents is null) { c.Talents = new(); changed = true; }
            if (c.SkillLevels is null) { c.SkillLevels = []; changed = true; }
            if (c.UnlockedTalentNodes is null) { c.UnlockedTalentNodes = []; changed = true; }
            if (c.PotentialCg is null) { c.PotentialCg = []; changed = true; }
            if (c.PotentialUnlockTs is null) { c.PotentialUnlockTs = []; changed = true; }
            if (c.Equips is null) { c.Equips = []; changed = true; }
        }
        if (loaded.CharBag.Teams is null) { loaded.CharBag.Teams = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.CharBag.Teams);
        foreach (var team in loaded.CharBag.Teams)
        {
            if (team.CharObjIds is null) { team.CharObjIds = []; changed = true; }
            if (team.ComboSkillOrder is null) { team.ComboSkillOrder = []; changed = true; }
        }
        if (loaded.CharBag.TeamRecords is null) { loaded.CharBag.TeamRecords = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.CharBag.TeamRecords);
        foreach (var team in loaded.CharBag.TeamRecords.Values)
        {
            if (team.CharObjIds is null) { team.CharObjIds = []; changed = true; }
            if (team.ComboSkillOrder is null) { team.ComboSkillOrder = []; changed = true; }
        }
        if (loaded.CharBag.CharCultivatePlans is null) { loaded.CharBag.CharCultivatePlans = []; changed = true; }
        if (loaded.CharBag.CharPriorityList is null) { loaded.CharBag.CharPriorityList = []; changed = true; }

        if (loaded.Scene is null) { loaded.Scene = new(); changed = true; }
        if (loaded.Scene.Position is null) { loaded.Scene.Position = [0f, 0f, 0f]; changed = true; }
        if (loaded.Scene.Rotation is null) { loaded.Scene.Rotation = [0f, 0f, 0f]; changed = true; }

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
        if (loaded.Shop.PurchasedCounts is null) { loaded.Shop.PurchasedCounts = []; changed = true; }
        if (loaded.Shop.PurchasedPeriods is null) { loaded.Shop.PurchasedPeriods = []; changed = true; }
        if (loaded.Shop.ManualRefreshCounts is null) { loaded.Shop.ManualRefreshCounts = []; changed = true; }
        if (loaded.Shop.DomainChannels is null) { loaded.Shop.DomainChannels = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Shop.DomainChannels);
        if (loaded.Shop.DomainPositions is null) { loaded.Shop.DomainPositions = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Shop.DomainPositions);
        foreach (var domainPos in loaded.Shop.DomainPositions.Values)
            changed |= RemoveNullDictionaryValues(domainPos);

        if (loaded.Mission is null) { loaded.Mission = new(); changed = true; }
        if (loaded.Mission.Missions is null) { loaded.Mission.Missions = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Mission.Missions);
        if (loaded.Mission.ActiveQuests is null) { loaded.Mission.ActiveQuests = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Mission.ActiveQuests);
        foreach (var quest in loaded.Mission.ActiveQuests.Values)
        {
            if (quest.Objectives is null) { quest.Objectives = []; changed = true; }
            else changed |= RemoveNullListEntries(quest.Objectives);
            foreach (var obj in quest.Objectives)
            {
                if (obj.Values is null) { obj.Values = []; changed = true; }
            }
        }
        if (loaded.Mission.FinishedDialogs is null) { loaded.Mission.FinishedDialogs = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Mission.FinishedDialogs);
        foreach (var dialog in loaded.Mission.FinishedDialogs.Values)
        {
            if (dialog.OptionIds is null) { dialog.OptionIds = []; changed = true; }
            if (dialog.FinishNums is null) { dialog.FinishNums = []; changed = true; }
        }
        if (loaded.Mission.CompletedGuides is null) { loaded.Mission.CompletedGuides = []; changed = true; }

        if (loaded.Dungeon is null) { loaded.Dungeon = new(); changed = true; }
        if (loaded.Dungeon.ReturnPosition is null) { loaded.Dungeon.ReturnPosition = [0f, 0f, 0f]; changed = true; }
        if (loaded.Dungeon.Records is null) { loaded.Dungeon.Records = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Dungeon.Records);
        foreach (var rec in loaded.Dungeon.Records.Values)
        {
            if (rec.ParkourCollected is null) { rec.ParkourCollected = []; changed = true; }
            changed |= RemoveNullDictionaryValues(rec.ParkourCollected);
        }
        if (loaded.Dungeon.ContingencySelectTags is null) { loaded.Dungeon.ContingencySelectTags = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Dungeon.ContingencySelectTags);
        if (loaded.Dungeon.SeasonTowerAchieves is null) { loaded.Dungeon.SeasonTowerAchieves = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Dungeon.SeasonTowerAchieves);
        if (loaded.Dungeon.SeasonTowerRecords is null) { loaded.Dungeon.SeasonTowerRecords = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Dungeon.SeasonTowerRecords);
        if (loaded.Dungeon.TimeFreezeReasons is null) { loaded.Dungeon.TimeFreezeReasons = []; changed = true; }
        if (loaded.Dungeon.RacingRecords is null) { loaded.Dungeon.RacingRecords = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Dungeon.RacingRecords);
        foreach (var rec in loaded.Dungeon.RacingRecords.Values)
        {
            if (rec.ReceivedMilestones is null) { rec.ReceivedMilestones = []; changed = true; }
        }

        if (loaded.Factory is null) { loaded.Factory = new(); changed = true; }
        if (loaded.Factory.UnlockedTechNodes is null) { loaded.Factory.UnlockedTechNodes = []; changed = true; }
        if (loaded.Factory.UnlockedTechLayers is null) { loaded.Factory.UnlockedTechLayers = []; changed = true; }
        if (loaded.Factory.UnlockedFormulas is null) { loaded.Factory.UnlockedFormulas = []; changed = true; }
        if (loaded.Factory.VisibleFormulas is null) { loaded.Factory.VisibleFormulas = []; changed = true; }
        if (loaded.Factory.ProductManual is null) { loaded.Factory.ProductManual = []; changed = true; }
        if (loaded.Factory.Chapters is null) { loaded.Factory.Chapters = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Factory.Chapters);
        static bool SanitizeFactoryNode(FactoryNodeRecord node, int expectedChapterMapId)
        {
            var nodeChanged = false;
            if (node.CacheItems is null)
            {
                node.CacheItems = [];
                nodeChanged = true;
            }
            nodeChanged |= RemoveNullDictionaryValues(node.SlotCaches);
            nodeChanged |= RemoveNullDictionaryValues(node.GridBoxSlots);
            nodeChanged |= RemoveNullDictionaryValues(node.ConveyorItems);
            if (node.SoilState is not null)
            {
                if (node.SoilState.UsedFertilizerItemIds is null) { node.SoilState.UsedFertilizerItemIds = []; nodeChanged = true; }
                if (node.SoilState.HarvestItems is null) { node.SoilState.HarvestItems = []; nodeChanged = true; }
            }
            if (node.InteractiveParam?.Properties is not null)
            {
                nodeChanged |= RemoveNullDictionaryValues(node.InteractiveParam.Properties);
                foreach (var prop in node.InteractiveParam.Properties.Values)
                {
                    if (prop.StringValues is not null)
                        nodeChanged |= RemoveNullListEntries(prop.StringValues);
                }
            }

            if (string.Equals(node.TemplateId, "miner_4", StringComparison.Ordinal) && node.NodeType == 4)
            {
                node.NodeType = 36;
                nodeChanged = true;
            }
            else if (node.NodeType == 47 &&
                     !string.IsNullOrWhiteSpace(node.TemplateId) &&
                     !string.Equals(node.TemplateId, "magic_balancer_1", StringComparison.Ordinal) &&
                     AssetManager.IsStandardProducerMachineTemplate(node.TemplateId))
            {
                node.NodeType = 5;
                nodeChanged = true;
            }
            else if (AssetManager.TryResolveKnownLogisticsFcNodeType(node.TemplateId, out var logisticsNodeType) &&
                     node.NodeType != logisticsNodeType)
            {
                node.NodeType = logisticsNodeType;
                nodeChanged = true;
            }

            if ((node.NodeType == 2 || AssetManager.IsPresetBusTemplate(node.TemplateId)) &&
                expectedChapterMapId > 0 &&
                node.MapId != expectedChapterMapId)
            {
                node.MapId = expectedChapterMapId;
                nodeChanged = true;
            }

            return nodeChanged;
        }

        foreach (var (chapterKey, chapter) in loaded.Factory.Chapters)
        {
            var expectedChapterMapId = string.Equals(chapterKey, "domain_2", StringComparison.Ordinal)
                ? 85
                : (string.Equals(chapterKey, "domain_1", StringComparison.Ordinal) ? 2 : 0);

            if (chapter.Nodes is null) { chapter.Nodes = []; changed = true; }
            else changed |= RemoveNullListEntries(chapter.Nodes);
            foreach (var node in chapter.Nodes)
            {
                changed |= SanitizeFactoryNode(node, expectedChapterMapId);
            }
            if (chapter.Wires is null) { chapter.Wires = []; changed = true; }
            else changed |= RemoveNullListEntries(chapter.Wires);
            if (chapter.PinBoard is null) { chapter.PinBoard = []; changed = true; }
            changed |= RemoveNullDictionaryValues(chapter.PinBoard);
            if (chapter.Quickbars is null) { chapter.Quickbars = []; changed = true; }
            changed |= RemoveNullDictionaryValues(chapter.Quickbars);
            if (chapter.Bookmarks is null) { chapter.Bookmarks = []; changed = true; }
            if (chapter.ScenePanelLevels is null) { chapter.ScenePanelLevels = []; changed = true; }
            if (chapter.PendingBatches is null) { chapter.PendingBatches = []; changed = true; }
            changed |= RemoveNullDictionaryValues(chapter.PendingBatches);
            foreach (var batch in chapter.PendingBatches.Values)
            {
                if (batch.PreCostItems is null) { batch.PreCostItems = []; changed = true; }
                if (batch.SubmittedItems is null) { batch.SubmittedItems = []; changed = true; }
                if (batch.Nodes is null) { batch.Nodes = []; changed = true; }
                else changed |= RemoveNullListEntries(batch.Nodes);
                foreach (var node in batch.Nodes)
                {
                    changed |= SanitizeFactoryNode(node, expectedChapterMapId);
                }
            }
        }
        var seenInteractiveIds = new HashSet<ulong>();
        foreach (var (chapterKey, chapter) in loaded.Factory.Chapters)
        {
            foreach (var node in chapter.Nodes)
            {
                if (AssetManager.TryResolveKnownFactoryInteractiveWrapper(node.TemplateId, out _))
                {
                    if (!AssetManager.IsValidBit62InteractiveObjectId(node.InteractiveObjectId) ||
                        !seenInteractiveIds.Add(node.InteractiveObjectId))
                    {
                        node.InteractiveObjectId = DefaultPlayerFactory.AllocateFactoryInteractiveObjectId(loaded.Factory);
                        seenInteractiveIds.Add(node.InteractiveObjectId);
                        changed = true;
                    }
                }
            }
            foreach (var batch in chapter.PendingBatches.Values)
            {
                foreach (var node in batch.Nodes)
                {
                    if (AssetManager.TryResolveKnownFactoryInteractiveWrapper(node.TemplateId, out _))
                    {
                        if (!AssetManager.IsValidBit62InteractiveObjectId(node.InteractiveObjectId) ||
                            !seenInteractiveIds.Add(node.InteractiveObjectId))
                        {
                            node.InteractiveObjectId = DefaultPlayerFactory.AllocateFactoryInteractiveObjectId(loaded.Factory);
                            seenInteractiveIds.Add(node.InteractiveObjectId);
                            changed = true;
                        }
                    }
                }
            }
        }
        if (loaded.Factory.TransportRoutes is null) { loaded.Factory.TransportRoutes = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Factory.TransportRoutes);
        if (loaded.Factory.SoilMgrs is null) { loaded.Factory.SoilMgrs = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Factory.SoilMgrs);
        foreach (var soil in loaded.Factory.SoilMgrs.Values)
        {
            if (soil.DepotGrids is null) { soil.DepotGrids = []; changed = true; }
        }
        if (loaded.Factory.SewageTreatPlantLevels is null) { loaded.Factory.SewageTreatPlantLevels = []; changed = true; }
        if (loaded.Factory.Wonder is null) { loaded.Factory.Wonder = new(); changed = true; }
        if (loaded.Factory.Wonder.RepeatedRewardCnt is null) { loaded.Factory.Wonder.RepeatedRewardCnt = []; changed = true; }
        if (loaded.Factory.Wonder.Inventory is null) { loaded.Factory.Wonder.Inventory = []; changed = true; }
        if (loaded.Factory.ObtainedDecorateIds is null) { loaded.Factory.ObtainedDecorateIds = []; changed = true; }
        if (loaded.Factory.Decorates is null) { loaded.Factory.Decorates = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Factory.Decorates);
        if (loaded.Factory.PurchasedPanelStoreGoods is null) { loaded.Factory.PurchasedPanelStoreGoods = []; changed = true; }
        if (loaded.Factory.BusFreeLimits is null) { loaded.Factory.BusFreeLimits = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Factory.BusFreeLimits);
        foreach (var inner in loaded.Factory.BusFreeLimits.Values)
            changed |= RemoveNullDictionaryValues(inner);
        if (loaded.Factory.UnlockedBusLines is null) { loaded.Factory.UnlockedBusLines = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Factory.UnlockedBusLines);
        if (loaded.Factory.Blueprints is null) { loaded.Factory.Blueprints = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Factory.Blueprints);
        if (loaded.Factory.ShareCodeToBpUid is null) { loaded.Factory.ShareCodeToBpUid = []; changed = true; }
        if (loaded.Factory.ReportedSignNodeIds is null) { loaded.Factory.ReportedSignNodeIds = []; changed = true; }

        if (loaded.Sandbox is null) { loaded.Sandbox = new(); changed = true; }
        if (loaded.Sandbox.Bookmarks is null) { loaded.Sandbox.Bookmarks = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Sandbox.Bookmarks);

        if (loaded.Spaceship is null) { loaded.Spaceship = new(); changed = true; }
        if (loaded.Spaceship.Rooms is null) { loaded.Spaceship.Rooms = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Spaceship.Rooms);
        foreach (var room in loaded.Spaceship.Rooms.Values)
        {
            if (room.StationedChars is null) { room.StationedChars = []; changed = true; }
            if (room.StationedCharsA is null) { room.StationedCharsA = []; changed = true; }
            if (room.StationedCharsB is null) { room.StationedCharsB = []; changed = true; }
            if (room.ProductMap is null) { room.ProductMap = []; changed = true; }
            if (room.GrowBoxes is null) { room.GrowBoxes = []; changed = true; }
            else changed |= RemoveNullListEntries(room.GrowBoxes);
        }
        if (loaded.Spaceship.Chars is null) { loaded.Spaceship.Chars = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Spaceship.Chars);
        foreach (var ch in loaded.Spaceship.Chars.Values)
        {
            if (ch.PresentGiftMap is null) { ch.PresentGiftMap = []; changed = true; }
        }
        if (loaded.Spaceship.BlackboardKvs is null) { loaded.Spaceship.BlackboardKvs = []; changed = true; }
        if (loaded.Spaceship.ShowcaseInfo is null) { loaded.Spaceship.ShowcaseInfo = []; changed = true; }
        if (loaded.Spaceship.DemolishedRoomIds is null) { loaded.Spaceship.DemolishedRoomIds = new HashSet<string>(StringComparer.Ordinal); changed = true; }
        if (loaded.Spaceship.Assist is null) { loaded.Spaceship.Assist = new(); changed = true; }
        if (loaded.Spaceship.Assist.BeHelpedCountMap is null) { loaded.Spaceship.Assist.BeHelpedCountMap = []; changed = true; }
        if (loaded.Spaceship.Assist.HelpedRoomIds is null) { loaded.Spaceship.Assist.HelpedRoomIds = []; changed = true; }
        if (loaded.Spaceship.GuestRoom is null) { loaded.Spaceship.GuestRoom = new(); changed = true; }
        if (loaded.Spaceship.GuestRoom.CharPictureIds is null) { loaded.Spaceship.GuestRoom.CharPictureIds = []; changed = true; }
        if (loaded.Spaceship.GuestRoom.UnlockedMusicItems is null) { loaded.Spaceship.GuestRoom.UnlockedMusicItems = []; changed = true; }
        if (loaded.Spaceship.GuestRoom.DisplayWeaponMap is null) { loaded.Spaceship.GuestRoom.DisplayWeaponMap = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Spaceship.GuestRoom.DisplayWeaponMap);
        if (loaded.Spaceship.GuestRoom.DisplayCharIds is null) { loaded.Spaceship.GuestRoom.DisplayCharIds = []; changed = true; }
        if (loaded.Spaceship.GuestRoom.SelfClues is null) { loaded.Spaceship.GuestRoom.SelfClues = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Spaceship.GuestRoom.SelfClues);
        if (loaded.Spaceship.GuestRoom.ReceiveClues is null) { loaded.Spaceship.GuestRoom.ReceiveClues = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Spaceship.GuestRoom.ReceiveClues);
        if (loaded.Spaceship.GuestRoom.PreReceiveClues is null) { loaded.Spaceship.GuestRoom.PreReceiveClues = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Spaceship.GuestRoom.PreReceiveClues);
        if (loaded.Spaceship.GuestRoom.PlacedClues is null) { loaded.Spaceship.GuestRoom.PlacedClues = []; changed = true; }
        if (loaded.Spaceship.GuestRoom.JoinedInfoExchangeRoleIds is null) { loaded.Spaceship.GuestRoom.JoinedInfoExchangeRoleIds = []; changed = true; }
        if (loaded.Spaceship.GuestRoom.WeeklyVisitRoleIds is null) { loaded.Spaceship.GuestRoom.WeeklyVisitRoleIds = []; changed = true; }
        if (loaded.Spaceship.Expedition is null) { loaded.Spaceship.Expedition = new(); changed = true; }
        if (loaded.Spaceship.Expedition.Regions is null) { loaded.Spaceship.Expedition.Regions = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Spaceship.Expedition.Regions);
        foreach (var region in loaded.Spaceship.Expedition.Regions.Values)
        {
            if (region.RefreshExpeditionTimes is null) { region.RefreshExpeditionTimes = []; changed = true; }
            if (region.Expeditions is null) { region.Expeditions = []; changed = true; }
            else changed |= RemoveNullListEntries(region.Expeditions);
            foreach (var exp in region.Expeditions)
            {
                if (exp.CharIds is null) { exp.CharIds = []; changed = true; }
            }
        }

        if (loaded.WorldPois is null) { loaded.WorldPois = new(); changed = true; }
        if (loaded.WorldPois.DynamicMapMarks is null) { loaded.WorldPois.DynamicMapMarks = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.WorldPois.DynamicMapMarks);
        if (loaded.WorldPois.AddedStaticMapMarks is null) { loaded.WorldPois.AddedStaticMapMarks = []; changed = true; }
        if (loaded.WorldPois.DeletedStaticMapMarks is null) { loaded.WorldPois.DeletedStaticMapMarks = []; changed = true; }
        if (loaded.WorldPois.KiteStations is null) { loaded.WorldPois.KiteStations = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.KiteStations);
        foreach (var ks in loaded.WorldPois.KiteStations.Values)
        {
            if (ks.EntrustTasks is null) { ks.EntrustTasks = []; changed = true; }
            changed |= RemoveNullDictionaryValues(ks.EntrustTasks);
        }
        if (loaded.WorldPois.DomainDepots is null) { loaded.WorldPois.DomainDepots = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.DomainDepots);
        if (loaded.WorldPois.DomainDepotDelivers is null) { loaded.WorldPois.DomainDepotDelivers = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.WorldPois.DomainDepotDelivers);
        foreach (var deliver in loaded.WorldPois.DomainDepotDelivers)
        {
            if (deliver.BuyerList is null) { deliver.BuyerList = []; changed = true; }
            else changed |= RemoveNullListEntries(deliver.BuyerList);
            if (deliver.Items is null) { deliver.Items = []; changed = true; }
        }
        if (loaded.WorldPois.RecycleBins is null) { loaded.WorldPois.RecycleBins = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.RecycleBins);
        if (loaded.WorldPois.DomainEtherCounts is null) { loaded.WorldPois.DomainEtherCounts = []; changed = true; }
        if (loaded.WorldPois.InteractiveClientMetas is null) { loaded.WorldPois.InteractiveClientMetas = []; changed = true; }
        if (loaded.WorldPois.WorldEnergyGroups is null) { loaded.WorldPois.WorldEnergyGroups = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.WorldEnergyGroups);
        foreach (var weg in loaded.WorldPois.WorldEnergyGroups.Values)
        {
            if (weg.RewardedTypes is null) { weg.RewardedTypes = []; changed = true; }
            if (weg.SelectTerms is null) { weg.SelectTerms = []; changed = true; }
        }
        if (loaded.WorldPois.Settlements is null) { loaded.WorldPois.Settlements = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.Settlements);
        if (loaded.WorldPois.DomainDevExps is null) { loaded.WorldPois.DomainDevExps = []; changed = true; }
        if (loaded.WorldPois.DomainDevRewardedLevels is null) { loaded.WorldPois.DomainDevRewardedLevels = []; changed = true; }
        if (loaded.WorldPois.DomainDevReadVersions is null) { loaded.WorldPois.DomainDevReadVersions = []; changed = true; }
        if (loaded.WorldPois.LevelScriptStates is null) { loaded.WorldPois.LevelScriptStates = []; changed = true; }
        if (loaded.WorldPois.InteractiveMetas is null) { loaded.WorldPois.InteractiveMetas = []; changed = true; }
        if (loaded.WorldPois.LastSafeZonePos is null) { loaded.WorldPois.LastSafeZonePos = []; changed = true; }
        if (loaded.WorldPois.LastSafeZoneRot is null) { loaded.WorldPois.LastSafeZoneRot = []; changed = true; }
        if (loaded.WorldPois.TriggerVolumeCounts is null) { loaded.WorldPois.TriggerVolumeCounts = []; changed = true; }
        if (loaded.WorldPois.SubmittedItems is null) { loaded.WorldPois.SubmittedItems = []; changed = true; }
        if (loaded.WorldPois.NpcMetas is null) { loaded.WorldPois.NpcMetas = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.NpcMetas);
        if (loaded.WorldPois.TouchedDungeonEntrances is null) { loaded.WorldPois.TouchedDungeonEntrances = []; changed = true; }
        if (loaded.WorldPois.SpInteractives is null) { loaded.WorldPois.SpInteractives = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.SpInteractives);
        if (loaded.WorldPois.MapVars is null) { loaded.WorldPois.MapVars = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.MapVars);
        if (loaded.WorldPois.SpCheckpoints is null) { loaded.WorldPois.SpCheckpoints = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.WorldPois.SpCheckpoints);
        foreach (var cp in loaded.WorldPois.SpCheckpoints.Values)
        {
            if (cp.Pos is null) { cp.Pos = []; changed = true; }
            if (cp.Rot is null) { cp.Rot = []; changed = true; }
        }

        if (loaded.Mail is null) { loaded.Mail = new(); changed = true; }
        if (loaded.Mail.Mails is null) { loaded.Mail.Mails = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Mail.Mails);
        foreach (var mail in loaded.Mail.Mails)
        {
            if (mail.Attachments is null) { mail.Attachments = []; changed = true; }
            else changed |= RemoveNullListEntries(mail.Attachments);
        }

        if (loaded.RedDot is null) { loaded.RedDot = new(); changed = true; }
        if (loaded.RedDot.RemovedNewItemIds is null) { loaded.RedDot.RemovedNewItemIds = []; changed = true; }
        if (loaded.RedDot.ReadFormulas is null) { loaded.RedDot.ReadFormulas = []; changed = true; }
        if (loaded.RedDot.ReadCharDocs is null) { loaded.RedDot.ReadCharDocs = []; changed = true; }
        if (loaded.RedDot.ReadCharVoices is null) { loaded.RedDot.ReadCharVoices = []; changed = true; }
        if (loaded.RedDot.ReadEquipFormulas is null) { loaded.RedDot.ReadEquipFormulas = []; changed = true; }
        if (loaded.RedDot.ReadWeekRaidMissions is null) { loaded.RedDot.ReadWeekRaidMissions = []; changed = true; }

        if (loaded.BattlePass is null) { loaded.BattlePass = new(); changed = true; }
        if (loaded.BattlePass.Tracks is null) { loaded.BattlePass.Tracks = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.BattlePass.Tracks);
        foreach (var track in loaded.BattlePass.Tracks.Values)
        {
            if (track.ClaimedLevels is null) { track.ClaimedLevels = []; changed = true; }
        }
        if (loaded.BattlePass.TaskStates is null) { loaded.BattlePass.TaskStates = []; changed = true; }

        if (loaded.ProfileExtras is null) { loaded.ProfileExtras = new(); changed = true; }
        if (loaded.ProfileExtras.AchieveDisplay is null) { loaded.ProfileExtras.AchieveDisplay = []; changed = true; }
        if (loaded.ProfileExtras.AchieveDisplayDepot is null) { loaded.ProfileExtras.AchieveDisplayDepot = []; changed = true; }
        if (loaded.ProfileExtras.CheckInRewardDays is null) { loaded.ProfileExtras.CheckInRewardDays = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ProfileExtras.CheckInRewardDays);
        if (loaded.ProfileExtras.CheckInLoginDays is null) { loaded.ProfileExtras.CheckInLoginDays = []; changed = true; }
        if (loaded.ProfileExtras.CheckInLastLoginDateUtc is null) { loaded.ProfileExtras.CheckInLastLoginDateUtc = []; changed = true; }
        if (loaded.ProfileExtras.CalendarCheckInCounts is null) { loaded.ProfileExtras.CalendarCheckInCounts = []; changed = true; }
        if (loaded.ProfileExtras.CalendarCheckInLastDay is null) { loaded.ProfileExtras.CalendarCheckInLastDay = []; changed = true; }
        if (loaded.ProfileExtras.ActivityTakenMilestones is null) { loaded.ProfileExtras.ActivityTakenMilestones = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ProfileExtras.ActivityTakenMilestones);
        if (loaded.ProfileExtras.DisplayCharObjIds is null) { loaded.ProfileExtras.DisplayCharObjIds = []; changed = true; }
        if (loaded.ProfileExtras.Stats is null) { loaded.ProfileExtras.Stats = []; changed = true; }
        if (loaded.ProfileExtras.StatEntries is null) { loaded.ProfileExtras.StatEntries = []; changed = true; }
        if (loaded.ProfileExtras.CompletedMiniGames is null) { loaded.ProfileExtras.CompletedMiniGames = []; changed = true; }
        if (loaded.ProfileExtras.LatestUnlockWikis is null) { loaded.ProfileExtras.LatestUnlockWikis = []; changed = true; }
        if (loaded.ProfileExtras.SnsChats is null) { loaded.ProfileExtras.SnsChats = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.ProfileExtras.SnsChats);
        foreach (var chat in loaded.ProfileExtras.SnsChats.Values)
        {
            if (chat.Dialogs is null) { chat.Dialogs = []; changed = true; }
            changed |= RemoveNullDictionaryValues(chat.Dialogs);
            foreach (var dlg in chat.Dialogs.Values)
            {
                if (dlg.SelectedOptions is null) { dlg.SelectedOptions = []; changed = true; }
            }
        }
        if (loaded.ProfileExtras.MonthlyCardRecords is null) { loaded.ProfileExtras.MonthlyCardRecords = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.ProfileExtras.MonthlyCardRecords);
        if (loaded.ProfileExtras.SkippedChapters is null) { loaded.ProfileExtras.SkippedChapters = []; changed = true; }
        if (loaded.ProfileExtras.NewMissionTagsDone is null) { loaded.ProfileExtras.NewMissionTagsDone = []; changed = true; }

        if (loaded.Ranch is null) { loaded.Ranch = new(); changed = true; }
        if (loaded.Ranch.Stables is null) { loaded.Ranch.Stables = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Ranch.Stables);

        if (loaded.GameplayModes is null) { loaded.GameplayModes = new(); changed = true; }
        if (loaded.GameplayModes.ShootingRange is null) { loaded.GameplayModes.ShootingRange = new(); changed = true; }
        if (loaded.GameplayModes.ShootingRange.ChipConfig is null) { loaded.GameplayModes.ShootingRange.ChipConfig = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.GameplayModes.ShootingRange.ChipConfig);
        if (loaded.GameplayModes.ShootingRange.PassedSimulateTrain is null) { loaded.GameplayModes.ShootingRange.PassedSimulateTrain = []; changed = true; }
        if (loaded.GameplayModes.WeekRaid is null) { loaded.GameplayModes.WeekRaid = new(); changed = true; }
        if (loaded.GameplayModes.WeekRaid.ReceivedBpNodeIds is null) { loaded.GameplayModes.WeekRaid.ReceivedBpNodeIds = []; changed = true; }
        if (loaded.GameplayModes.WeekRaid.UnlockTechIds is null) { loaded.GameplayModes.WeekRaid.UnlockTechIds = []; changed = true; }
        if (loaded.GameplayModes.WeekRaid.UnlockPictorialIds is null) { loaded.GameplayModes.WeekRaid.UnlockPictorialIds = []; changed = true; }
        if (loaded.GameplayModes.WeekRaid.ClaimedPictorialIds is null) { loaded.GameplayModes.WeekRaid.ClaimedPictorialIds = []; changed = true; }
        if (loaded.GameplayModes.WeekRaid.ScheduledMissions is null) { loaded.GameplayModes.WeekRaid.ScheduledMissions = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.GameplayModes.WeekRaid.ScheduledMissions);
        if (loaded.GameplayModes.WeekRaid.RandomMissions is null) { loaded.GameplayModes.WeekRaid.RandomMissions = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.GameplayModes.WeekRaid.RandomMissions);
        if (loaded.GameplayModes.WeekRaid.TriggeredRegions is null) { loaded.GameplayModes.WeekRaid.TriggeredRegions = []; changed = true; }
        if (loaded.GameplayModes.GamblingBattle is null) { loaded.GameplayModes.GamblingBattle = new(); changed = true; }
        if (loaded.GameplayModes.GamblingBattle.HandCards is null) { loaded.GameplayModes.GamblingBattle.HandCards = []; changed = true; }
        if (loaded.GameplayModes.GamblingDungeon is null) { loaded.GameplayModes.GamblingDungeon = new(); changed = true; }
        if (loaded.GameplayModes.GamblingDungeon.HandCards is null) { loaded.GameplayModes.GamblingDungeon.HandCards = []; changed = true; }
        if (loaded.GameplayModes.Activities is null) { loaded.GameplayModes.Activities = new(); changed = true; }
        var acts = loaded.GameplayModes.Activities;
        if (acts.BaseMultiStageClaimed is null) { acts.BaseMultiStageClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.BaseMultiStageClaimed);
        if (acts.ConditionalMultiStageClaimed is null) { acts.ConditionalMultiStageClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.ConditionalMultiStageClaimed);
        if (acts.CharTrialClaimed is null) { acts.CharTrialClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.CharTrialClaimed);
        if (acts.WeeklyTaskClaimed is null) { acts.WeeklyTaskClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.WeeklyTaskClaimed);
        if (acts.WeeklyMilestoneClaimed is null) { acts.WeeklyMilestoneClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.WeeklyMilestoneClaimed);
        if (acts.TaskGained is null) { acts.TaskGained = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.TaskGained);
        if (acts.TaskMilestoneClaimed is null) { acts.TaskMilestoneClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.TaskMilestoneClaimed);
        if (acts.LotteryDrawCounts is null) { acts.LotteryDrawCounts = []; changed = true; }
        if (acts.RacingMilestonesClaimed is null) { acts.RacingMilestonesClaimed = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.RacingMilestonesClaimed);
        if (acts.ActivityTeams is null) { acts.ActivityTeams = []; changed = true; }
        changed |= RemoveNullDictionaryValues(acts.ActivityTeams);
        foreach (var team in acts.ActivityTeams.Values)
        {
            if (team.CharObjIds is null) { team.CharObjIds = []; changed = true; }
            if (team.ComboSkillOrder is null) { team.ComboSkillOrder = []; changed = true; }
        }
        if (acts.ReflowOneTimeClaimed is null) { acts.ReflowOneTimeClaimed = []; changed = true; }
        if (acts.CompletedQuestionnaires is null) { acts.CompletedQuestionnaires = []; changed = true; }
        if (acts.ReadPushes is null) { acts.ReadPushes = []; changed = true; }
        if (acts.ReadNotifies is null) { acts.ReadNotifies = []; changed = true; }

        if (loaded.InnManagement is null) { loaded.InnManagement = new(); changed = true; }
        if (loaded.InnManagement.StarRecords is null) { loaded.InnManagement.StarRecords = []; changed = true; }
        if (loaded.InnManagement.HistoryMaxScores is null) { loaded.InnManagement.HistoryMaxScores = []; changed = true; }
        if (loaded.InnManagement.ClaimedMilestoneLevels is null) { loaded.InnManagement.ClaimedMilestoneLevels = []; changed = true; }
        if (loaded.InnManagement.MilestoneTasks is null) { loaded.InnManagement.MilestoneTasks = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.InnManagement.MilestoneTasks);
        if (loaded.InnManagement.TopicSettingsBase64 is null) { loaded.InnManagement.TopicSettingsBase64 = []; changed = true; }
        if (loaded.InnManagement.ActiveGame is not null)
        {
            if (loaded.InnManagement.ActiveGame.Orders is null) { loaded.InnManagement.ActiveGame.Orders = []; changed = true; }
            else changed |= RemoveNullListEntries(loaded.InnManagement.ActiveGame.Orders);
            if (loaded.InnManagement.ActiveGame.TrayDishes is null) { loaded.InnManagement.ActiveGame.TrayDishes = []; changed = true; }
            else changed |= RemoveNullListEntries(loaded.InnManagement.ActiveGame.TrayDishes);
            if (loaded.InnManagement.ActiveGame.Desks is null) { loaded.InnManagement.ActiveGame.Desks = []; changed = true; }
            else changed |= RemoveNullListEntries(loaded.InnManagement.ActiveGame.Desks);
            foreach (var desk in loaded.InnManagement.ActiveGame.Desks)
            {
                if (desk.OrderIds is null) { desk.OrderIds = []; changed = true; }
            }
        }

        if (loaded.Social is null) { loaded.Social = new(); changed = true; }
        if (loaded.Social.Friends is null) { loaded.Social.Friends = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Social.Friends);
        if (loaded.Social.IncomingRequests is null) { loaded.Social.IncomingRequests = []; changed = true; }
        else changed |= RemoveNullListEntries(loaded.Social.IncomingRequests);
        if (loaded.Social.OutgoingRequests is null) { loaded.Social.OutgoingRequests = []; changed = true; }
        if (loaded.Social.BlackList is null) { loaded.Social.BlackList = []; changed = true; }
        if (loaded.Social.ChatThreads is null) { loaded.Social.ChatThreads = []; changed = true; }
        changed |= RemoveNullDictionaryValues(loaded.Social.ChatThreads);
        foreach (var thread in loaded.Social.ChatThreads.Values)
        {
            if (thread.Messages is null) { thread.Messages = []; changed = true; }
            else changed |= RemoveNullListEntries(thread.Messages);
            foreach (var msg in thread.Messages)
            {
                if (msg.Pos is null) { msg.Pos = []; changed = true; }
            }
        }
        if (loaded.Social.NewbieGuideDoneGameIds is null) { loaded.Social.NewbieGuideDoneGameIds = []; changed = true; }
        if (loaded.Social.SettledMultiplayerRoomIds is null) { loaded.Social.SettledMultiplayerRoomIds = []; changed = true; }

        return changed;
    }

    private static bool IsValidUid(string? uid) =>
        !string.IsNullOrEmpty(uid) && uid.Length <= 16 && uid.All(char.IsAsciiLetterOrDigit);

    private static void ValidateUidForPath(string uid)
    {
        if (!IsValidUid(uid))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));
    }

    private static int ReadLenientInt32(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var num))
            return num;
        if (reader.TokenType == JsonTokenType.String &&
            int.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        throw new JsonException($"Invalid int32 JSON value (token={reader.TokenType}).");
    }

    private static uint ReadLenientUInt32(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetUInt32(out var num))
            return num;
        if (reader.TokenType == JsonTokenType.String &&
            uint.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        throw new JsonException($"Invalid uint32 JSON value (token={reader.TokenType}).");
    }

    private static long ReadLenientInt64(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var num))
            return num;
        if (reader.TokenType == JsonTokenType.String &&
            long.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        throw new JsonException($"Invalid int64 JSON value (token={reader.TokenType}).");
    }

    private static ulong ReadLenientUInt64(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetUInt64(out var num))
            return num;
        if (reader.TokenType == JsonTokenType.String &&
            ulong.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }
        throw new JsonException($"Invalid uint64 JSON value (token={reader.TokenType}).");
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
            return ReadLenientInt32(ref reader);
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override int ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString();
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            throw new JsonException($"Invalid int32 dictionary key '{raw ?? "<null>"}'.");
        }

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
            return ReadLenientUInt32(ref reader);
        }

        public override void Write(Utf8JsonWriter writer, uint value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override uint ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString();
            if (uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            throw new JsonException($"Invalid uint32 dictionary key '{raw ?? "<null>"}'.");
        }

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
            return ReadLenientInt64(ref reader);
        }

        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override long ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString();
            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            throw new JsonException($"Invalid int64 dictionary key '{raw ?? "<null>"}'.");
        }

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
            return ReadLenientUInt64(ref reader);
        }

        public override void Write(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public override ulong ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString();
            if (ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            throw new JsonException($"Invalid uint64 dictionary key '{raw ?? "<null>"}'.");
        }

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
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetSingle(out var num))
                return num;
            if (reader.TokenType == JsonTokenType.String &&
                float.TryParse(reader.GetString(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            throw new JsonException($"Invalid float JSON value (token={reader.TokenType}).");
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
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var num))
                return num;
            if (reader.TokenType == JsonTokenType.String &&
                double.TryParse(reader.GetString(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            throw new JsonException($"Invalid double JSON value (token={reader.TokenType}).");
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
            if (reader.TokenType == JsonTokenType.True)
                return true;
            if (reader.TokenType == JsonTokenType.False)
                return false;
            if (reader.TokenType == JsonTokenType.String &&
                bool.TryParse(reader.GetString(), out var parsed))
            {
                return parsed;
            }
            throw new JsonException($"Invalid boolean JSON value (token={reader.TokenType}).");
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
            writer.WriteBooleanValue(value);

        public override bool ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString();
            if (bool.TryParse(raw, out var parsed))
                return parsed;
            throw new JsonException($"Invalid boolean dictionary key '{raw ?? "<null>"}'.");
        }

        public override void WriteAsPropertyName(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value ? "true" : "false");
    }

    private sealed class LenientInt32ListConverter : JsonConverter<List<int>>
    {
        public override List<int> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Expected array for List<int>, got {reader.TokenType}.");

            var list = new List<int>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                    return list;
                if (reader.TokenType == JsonTokenType.Null)
                {
                    ActiveNullTracker.Value?.MarkNullReplaced();
                    continue;
                }
                list.Add(ReadLenientInt32(ref reader));
            }
            throw new JsonException("Unexpected end of JSON while reading List<int>.");
        }

        public override void Write(Utf8JsonWriter writer, List<int> value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStartArray();
            foreach (var item in value)
                writer.WriteNumberValue(item);
            writer.WriteEndArray();
        }
    }

    private sealed class LenientUInt32ListConverter : JsonConverter<List<uint>>
    {
        public override List<uint> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Expected array for List<uint>, got {reader.TokenType}.");

            var list = new List<uint>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                    return list;
                if (reader.TokenType == JsonTokenType.Null)
                {
                    ActiveNullTracker.Value?.MarkNullReplaced();
                    continue;
                }
                list.Add(ReadLenientUInt32(ref reader));
            }
            throw new JsonException("Unexpected end of JSON while reading List<uint>.");
        }

        public override void Write(Utf8JsonWriter writer, List<uint> value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStartArray();
            foreach (var item in value)
                writer.WriteNumberValue(item);
            writer.WriteEndArray();
        }
    }

    private sealed class LenientInt64ListConverter : JsonConverter<List<long>>
    {
        public override List<long> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Expected array for List<long>, got {reader.TokenType}.");

            var list = new List<long>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                    return list;
                if (reader.TokenType == JsonTokenType.Null)
                {
                    ActiveNullTracker.Value?.MarkNullReplaced();
                    continue;
                }
                list.Add(ReadLenientInt64(ref reader));
            }
            throw new JsonException("Unexpected end of JSON while reading List<long>.");
        }

        public override void Write(Utf8JsonWriter writer, List<long> value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStartArray();
            foreach (var item in value)
                writer.WriteNumberValue(item);
            writer.WriteEndArray();
        }
    }

    private sealed class LenientUInt64ListConverter : JsonConverter<List<ulong>>
    {
        public override List<ulong> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Expected array for List<ulong>, got {reader.TokenType}.");

            var list = new List<ulong>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                    return list;
                if (reader.TokenType == JsonTokenType.Null)
                {
                    ActiveNullTracker.Value?.MarkNullReplaced();
                    continue;
                }
                list.Add(ReadLenientUInt64(ref reader));
            }
            throw new JsonException("Unexpected end of JSON while reading List<ulong>.");
        }

        public override void Write(Utf8JsonWriter writer, List<ulong> value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStartArray();
            foreach (var item in value)
                writer.WriteNumberValue(item);
            writer.WriteEndArray();
        }
    }

    private sealed class LenientInt32HashSetConverter : JsonConverter<HashSet<int>>
    {
        public override HashSet<int> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Expected array for HashSet<int>, got {reader.TokenType}.");

            var set = new HashSet<int>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                    return set;
                if (reader.TokenType == JsonTokenType.Null)
                {
                    ActiveNullTracker.Value?.MarkNullReplaced();
                    continue;
                }
                set.Add(ReadLenientInt32(ref reader));
            }
            throw new JsonException("Unexpected end of JSON while reading HashSet<int>.");
        }

        public override void Write(Utf8JsonWriter writer, HashSet<int> value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStartArray();
            foreach (var item in value)
                writer.WriteNumberValue(item);
            writer.WriteEndArray();
        }
    }
}
