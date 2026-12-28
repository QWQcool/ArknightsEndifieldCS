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
    private readonly ILogger<JsonPlayerStore> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _uidLocks = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _roleIndexLock = new(1, 1);
    private bool _roleIndexLoaded;
    private readonly Dictionary<ulong, string> _roleIdToUid = [];
    private readonly Dictionary<string, ulong> _uidToRoleId = new(StringComparer.Ordinal);
    private ulong _nextRoleId = 1;

    public JsonPlayerStore(ServerOptions options, ILogger<JsonPlayerStore> logger)
    {
        _logger = logger;
        _playersDir = Path.Combine(options.ResolveStoreDir(), "players");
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
                try
                {
                    PlayerSaveData? loaded;
                    await using (var fs = File.OpenRead(path))
                    {
                        loaded = await JsonSerializer.DeserializeAsync<PlayerSaveData>(fs, JsonOpts, ct);
                    }

                    if (loaded is not null && loaded.CharBag.Chars.Count > 0)
                    {
                        loaded.Uid = uid;
                        var migrated = DefaultPlayerFactory.EnsureSchemaDefaults(loaded, assets);
                        var roleChanged = await EnsureUniqueRoleIdAsync(uid, loaded, ct);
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
                                    uid,
                                    PlayerSaveData.CurrentSchemaVersion);
                            }
                            if (roleChanged)
                            {
                                _logger.LogInformation(
                                    "Assigned unique roleId {RoleId} to player '{Uid}'.",
                                    loaded.Base.RoleId,
                                    uid);
                            }
                        }

                        return loaded;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Save file for uid '{Uid}' was unreadable; backing up and recreating defaults.", uid);
                    var corruptBackup = $"{path}.corrupt.{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                    File.Copy(path, corruptBackup, overwrite: true);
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
                await using (var fs = File.OpenRead(path))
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

    private string GetPath(string uid) => Path.Combine(_playersDir, $"{uid}.json");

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

            File.Move(tempPath, targetPath, overwrite: true);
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
                    await using var fs = File.OpenRead(filePath);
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
                 string.Equals(owner, uid, StringComparison.Ordinal)))
            {
                if (_uidToRoleId.TryGetValue(uid, out var previousId) &&
                    previousId != currentRoleId &&
                    _roleIdToUid.TryGetValue(previousId, out var prevOwner) &&
                    string.Equals(prevOwner, uid, StringComparison.Ordinal))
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
                string.Equals(existingOwner, uid, StringComparison.Ordinal))
            {
                assignedId = existingId;
            }
            else
            {
                assignedId = AllocateNextRoleIdLocked();
                if (_uidToRoleId.TryGetValue(uid, out var oldId) &&
                    _roleIdToUid.TryGetValue(oldId, out var oldOwner) &&
                    string.Equals(oldOwner, uid, StringComparison.Ordinal))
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
                string.Equals(owner, uid, StringComparison.Ordinal))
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
                string.Equals(owner, uid, StringComparison.Ordinal))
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

    private static bool IsValidUid(string? uid) =>
        !string.IsNullOrEmpty(uid) && uid.Length <= 16 && uid.All(char.IsAsciiLetterOrDigit);

    private static void ValidateUidForPath(string uid)
    {
        if (!IsValidUid(uid))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));
    }
}
