using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game;

public sealed class PlayerSessionContext
{
    public GameSession Session { get; }
    public PlayerSaveData Player { get; }
    public LevelState Level { get; } = new();
    public AssetManager Assets { get; }
    public IPlayerStore Store { get; }
    public ulong LastClientTs { get; set; }

    public PlayerSessionContext(
        GameSession session,
        PlayerSaveData player,
        AssetManager assets,
        IPlayerStore store)
    {
        Session = session;
        Player = player;
        Assets = assets;
        Store = store;
    }

    public string Uid => Player.Uid;

    public static ulong ServerTimeMs() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static long ServerTimeSec() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public ValueTask SendAsync(IMessage message, CancellationToken ct) =>
        Session.SendAsync(message, ct);

    public Task SaveAsync(CancellationToken ct) =>
        Store.SaveAsync(Player, ct);
}
