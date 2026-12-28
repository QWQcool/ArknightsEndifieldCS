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
    public ulong ActiveVisitHostRoleId { get; set; }
    public bool ExternalRoleMoveEnabled { get; set; }
    public int ExternalRoleMoveReason { get; set; }
    public string ExternalRoleMoveRuleId { get; set; } = "";
    public string ActiveMatchRoomCode { get; set; } = "";
    public string ActivePlayRoomCode { get; set; } = "";
    public int ActiveQuickMatchGameType { get; set; }

    private static long _nextGeneration;
    public long SessionGeneration { get; } = Interlocked.Increment(ref _nextGeneration);

    private volatile bool _isSuperseded;
    public bool IsSuperseded
    {
        get => _isSuperseded;
        internal set => _isSuperseded = value;
    }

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
        IsSuperseded ? Task.CompletedTask : Store.SaveAsync(Player, ct);
}
