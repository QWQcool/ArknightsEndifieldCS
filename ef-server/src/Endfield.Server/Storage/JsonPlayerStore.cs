using System.Collections.Concurrent;
using System.Text.Json;
using Endfield.Server.Assets;
using Endfield.Server.Options;

namespace Endfield.Server.Storage;

/// <summary>
/// Per-UID readable schema-versioned JSON player store with atomic temporary-file replacement.
/// Stored at &lt;StoreDir&gt;/players/&lt;uid&gt;.json.
/// </summary>
public sealed class JsonPlayerStore : IPlayerStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _playersDir;
    private readonly string _shareCodesPath;
    private readonly ILogger<JsonPlayerStore> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _uidLocks = new(StringComparer.OrdinalIgnoreCase);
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
                try
                {
                    await using var fs = OpenSharedRead(path);
                    loaded = await JsonSerializer.DeserializeAsync<PlayerSaveData>(fs, JsonOpts, ct);
                    if (loaded is null || loaded.CharBag.Chars.Count == 0)
                        needsCorruptBackup = true;
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "Save file for uid '{Uid}' contains invalid JSON; backing up uniquely and recreating defaults.", uid);
                    loaded = null;
                    needsCorruptBackup = true;
                }

                if (!needsCorruptBackup && loaded is not null)
                {
                    loaded.Uid = !string.IsNullOrWhiteSpace(loaded.Uid)
                        ? loaded.Uid
                        : Path.GetFileNameWithoutExtension(path);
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

                    if (migrated || roleChanged || shortIdChanged)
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
                await using (var fs = OpenSharedRead(path))
                {
                    loaded = await JsonSerializer.DeserializeAsync<PlayerSaveData>(fs, JsonOpts, ct);
                }

                if (loaded is null || loaded.CharBag.Chars.Count == 0)
                    return null;

                loaded.Uid = uid;
                DefaultPlayerFactory.EnsureSchemaDefaults(loaded, assets);
                var roleChanged = await EnsureUniqueRoleIdAsync(uid, loaded, ct);
                if (loaded.ItemBag.NextWeaponInstId <= loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max())
                    loaded.ItemBag.NextWeaponInstId = loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max() + 1;
                if (loaded.CharBag.NextCharObjId <= loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max())
                    loaded.CharBag.NextCharObjId = loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max() + 1;

                if (roleChanged)
                {
                    await WriteAtomicInternalAsync(path, loaded, ct);
                    _logger.LogInformation(
                        "Assigned unique roleId {RoleId} to player '{Uid}'.",
                        loaded.Base.RoleId,
                        uid);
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
            player.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
            await EnsureUniqueRoleIdAsync(player.Uid, player, ct);
            if (string.IsNullOrWhiteSpace(player.Base.ShortId) && player.Base.RoleId > 0)
                player.Base.ShortId = player.Base.RoleId.ToString();
            await WriteAtomicInternalAsync(GetPath(player.Uid), player, ct);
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
            var player = livePlayer ?? await LoadUnlockedIfExistsAsync(path, uid, assets, ct);
            if (player is null)
                return false;

            var dirty = await mutator(player);
            if (dirty)
            {
                player.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
                await EnsureUniqueRoleIdAsync(player.Uid, player, ct);
                if (string.IsNullOrWhiteSpace(player.Base.ShortId) && player.Base.RoleId > 0)
                    player.Base.ShortId = player.Base.RoleId.ToString();
                await WriteAtomicInternalAsync(GetPath(player.Uid), player, ct);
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
                var pA = liveA ?? await LoadUnlockedIfExistsAsync(pathA, uidA, assets, ct);
                var pB = liveB ?? await LoadUnlockedIfExistsAsync(pathB, uidB, assets, ct);
                if (pA is null || pB is null)
                    return false;

                var dirty = await mutator(pA, pB);
                if (dirty)
                {
                    pA.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
                    pB.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
                    await EnsureUniqueRoleIdAsync(pA.Uid, pA, ct);
                    await EnsureUniqueRoleIdAsync(pB.Uid, pB, ct);
                    await WriteAtomicInternalAsync(GetPath(pA.Uid), pA, ct);
                    await WriteAtomicInternalAsync(GetPath(pB.Uid), pB, ct);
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
        if (loaded is null || loaded.CharBag.Chars.Count == 0)
            return null;

        loaded.Uid = Path.GetFileNameWithoutExtension(path);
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

    private string GetPath(string uid)
    {
        if (Directory.Exists(_playersDir))
        {
            var match = Directory.EnumerateFiles(_playersDir, "*.json")
                .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), uid, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }
        return Path.Combine(_playersDir, $"{uid}.json");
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

    private static async Task WriteAtomicInternalAsync(string targetPath, PlayerSaveData player, CancellationToken ct)
    {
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
            await EnsureShareCodesLoadedLockedAsync(ct);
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
            await EnsureShareCodesLoadedLockedAsync(ct);
            return _shareCodes.TryGetValue(shareCode, out var entry) ? entry : null;
        }
        finally
        {
            _shareCodeLock.Release();
        }
    }

    private async Task EnsureShareCodesLoadedLockedAsync(CancellationToken ct)
    {
        if (_shareCodesLoaded)
            return;

        _shareCodesLoaded = true;
        if (!File.Exists(_shareCodesPath))
            return;

        try
        {
            var json = await File.ReadAllTextAsync(_shareCodesPath, ct);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, SharedBlueprintIndexEntry>>(json, JsonOpts);
            if (loaded is not null)
                _shareCodes = new Dictionary<string, SharedBlueprintIndexEntry>(loaded, StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load share_codes.json; starting empty in memory.");
        }
    }

    private static bool IsValidUid(string? uid) =>
        !string.IsNullOrEmpty(uid) && uid.Length <= 16 && uid.All(char.IsAsciiLetterOrDigit);

    private static void ValidateUidForPath(string uid)
    {
        if (!IsValidUid(uid))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));
    }
}
