using Endfield.Proto;

namespace Endfield.Server.Game.Systems;

public sealed class PlayerHandlers
{
    private readonly ILogger<PlayerHandlers>? _logger;

    public PlayerHandlers(ILogger<PlayerHandlers>? logger = null)
    {
        _logger = logger;
    }

    public ValueTask OnPingAsync(PlayerSessionContext ctx, CS_PING req, CancellationToken ct)
    {
        ctx.LastClientTs = req.ClientTs;
        return ctx.SendAsync(new SC_PING
        {
            ClientTs = req.ClientTs,
            ServerTs = PlayerSessionContext.ServerTimeMs()
        }, ct);
    }

    public async ValueTask OnFlushSyncAsync(PlayerSessionContext ctx, CS_FLUSH_SYNC req, CancellationToken ct)
    {
        ctx.LastClientTs = req.ClientTs;
        if (ctx.HasPendingMoveSave)
        {
            try
            {
                await ctx.SaveAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ctx.DeferMoveSaveRetry();
                _logger?.LogWarning(ex, "UID {Uid}: failed to flush pending move save on CS_FLUSH_SYNC.", ctx.Uid);
            }
        }

        await ctx.SendAsync(new SC_FLUSH_SYNC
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
