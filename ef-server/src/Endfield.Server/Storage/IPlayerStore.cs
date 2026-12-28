using Endfield.Server.Assets;

namespace Endfield.Server.Storage;

public interface IPlayerStore
{
    Task<PlayerSaveData> LoadOrCreateAsync(string uid, AssetManager assets, CancellationToken ct = default);
    Task<PlayerSaveData?> LoadIfExistsAsync(string uid, AssetManager assets, CancellationToken ct = default);
    Task<string?> FindUidByRoleIdAsync(ulong roleId, CancellationToken ct = default);
    Task<PlayerSaveData?> LoadByRoleIdAsync(ulong roleId, AssetManager assets, CancellationToken ct = default);
    Task<IReadOnlyList<PlayerSaveData>> ListAllPlayersAsync(AssetManager assets, CancellationToken ct = default);
    Task SaveAsync(PlayerSaveData player, CancellationToken ct = default);
    Task<bool> ExistsAsync(string uid, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListUidsAsync(CancellationToken ct = default);
}
