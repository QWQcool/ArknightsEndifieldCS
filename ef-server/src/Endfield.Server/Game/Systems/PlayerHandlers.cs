using Endfield.Proto;

namespace Endfield.Server.Game.Systems;

public sealed class PlayerHandlers
{
    public ValueTask OnPingAsync(PlayerSessionContext ctx, CS_PING req, CancellationToken ct)
    {
        ctx.LastClientTs = req.ClientTs;
        return ctx.SendAsync(new SC_PING
        {
            ClientTs = req.ClientTs,
            ServerTs = PlayerSessionContext.ServerTimeMs()
        }, ct);
    }

    public ValueTask OnFlushSyncAsync(PlayerSessionContext ctx, CS_FLUSH_SYNC req, CancellationToken ct)
    {
        ctx.LastClientTs = req.ClientTs;
        return ctx.SendAsync(new SC_FLUSH_SYNC
        {
            ClientTs = req.ClientTs,
            ServerTs = PlayerSessionContext.ServerTimeMs()
        }, ct);
    }

    public ValueTask OnFriendChatListSimpleSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_LIST_SIMPLE_SYNC _,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_FRIEND_CHAT_LIST_SIMPLE_SYNC(), ct);
    }
}
