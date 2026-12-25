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
                        if (loaded.ItemBag.NextWeaponInstId <= loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max())
                            loaded.ItemBag.NextWeaponInstId = loaded.ItemBag.Weapons.Select(w => w.InstId).DefaultIfEmpty(0UL).Max() + 1;
                        if (loaded.CharBag.NextCharObjId <= loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max())
                            loaded.CharBag.NextCharObjId = loaded.CharBag.Chars.Select(c => c.ObjId).DefaultIfEmpty(0UL).Max() + 1;

                        if (migrated)
                        {
                            await WriteAtomicInternalAsync(path, loaded, ct);
                            _logger.LogInformation(
                                "Migrated player '{Uid}' save to schema v{Version}.",
                                uid,
                                PlayerSaveData.CurrentSchemaVersion);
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
            await WriteAtomicInternalAsync(path, created, ct);
            return created;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveAsync(PlayerSaveData player, CancellationToken ct = default)
    {
        ValidateUidForPath(player.Uid);
        var gate = _uidLocks.GetOrAdd(player.Uid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            player.SchemaVersion = PlayerSaveData.CurrentSchemaVersion;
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

    private static void ValidateUidForPath(string uid)
    {
        if (string.IsNullOrEmpty(uid) || uid.Length > 16 || !uid.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));
    }
}
