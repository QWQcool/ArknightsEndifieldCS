using Endfield.Server.Assets;

namespace Endfield.Server.Storage;

public sealed record SharedBlueprintIndexEntry(
    string OwnerUid,
    ulong OwnerRoleId,
    ulong BpUid,
    string Name,
    string Desc,
    string RawProtoBase64);

public interface IPlayerStore
{
    Task<PlayerSaveData> LoadOrCreateAsync(string uid, AssetManager assets, CancellationToken ct = default);
    Task<PlayerSaveData?> LoadIfExistsAsync(string uid, AssetManager assets, CancellationToken ct = default);
    Task<string?> FindUidByRoleIdAsync(ulong roleId, CancellationToken ct = default);
    Task<PlayerSaveData?> LoadByRoleIdAsync(ulong roleId, AssetManager assets, CancellationToken ct = default);
    Task<IReadOnlyList<PlayerSaveData>> ListAllPlayersAsync(AssetManager assets, CancellationToken ct = default);
    Task SaveAsync(PlayerSaveData player, CancellationToken ct = default);
    Task<bool> MutatePlayerAsync(string uid, AssetManager assets, PlayerSaveData? livePlayer, Func<PlayerSaveData, Task<bool>> mutator, CancellationToken ct = default);
    Task<bool> MutateTwoPlayersAsync(string uidA, string uidB, AssetManager assets, PlayerSaveData? liveA, PlayerSaveData? liveB, Func<PlayerSaveData, PlayerSaveData, Task<bool>> mutator, CancellationToken ct = default);
    Task RegisterShareCodeAsync(string shareCode, SharedBlueprintIndexEntry entry, CancellationToken ct = default);
    Task<SharedBlueprintIndexEntry?> ResolveShareCodeAsync(string shareCode, CancellationToken ct = default);
    Task<bool> ExistsAsync(string uid, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListUidsAsync(CancellationToken ct = default);
}
