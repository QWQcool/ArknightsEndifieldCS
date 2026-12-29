using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Wave 2A: Friends / Social / Rank (19), Friend Chat (9, incl. upgraded simple sync),
/// PSN (5), and External Role Move (2) — 35 handlers total, plus 3 login sync helpers.
/// </summary>
public sealed class SocialAndFriendHandlers
{
    private const int RoomTypeGuestRoom = 3;
    private const int RoomTypeGuestRoomClueExtension = 5;
    private const int MaxRecommendations = 10;

    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly AssetManager _assets;
    private readonly MultiplayerRoomHandlers _roomHandlers;
    private readonly ILogger<SocialAndFriendHandlers> _logger;

    public SocialAndFriendHandlers(
        IPlayerStore store,
        SessionRegistry sessions,
        AssetManager assets,
        MultiplayerRoomHandlers roomHandlers,
        ILogger<SocialAndFriendHandlers> logger)
    {
        _store = store;
        _sessions = sessions;
        _assets = assets;
        _roomHandlers = roomHandlers;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync Helpers (consumed by LoginSyncService)
    // -------------------------------------------------------------------------

    public static SC_FRIEND_FRIEND_LIST_LOGIN_NOTIFY BuildFriendListLoginNotify(PlayerSaveData player)
    {
        var msg = new SC_FRIEND_FRIEND_LIST_LOGIN_NOTIFY();
        foreach (var roleId in player.Social.Friends.Keys.OrderBy(id => id))
            msg.RoleIdList.Add(roleId);

        return msg;
    }

    public static SC_FRIEND_REQUEST_LIST_LOGIN_NOTIFY BuildFriendRequestListLoginNotify(PlayerSaveData player)
    {
        var msg = new SC_FRIEND_REQUEST_LIST_LOGIN_NOTIFY();
        var seen = new HashSet<ulong>();
        foreach (var req in player.Social.IncomingRequests)
        {
            if (req.RoleId != 0 && seen.Add(req.RoleId))
                msg.RoleIdList.Add(req.RoleId);
        }

        return msg;
    }

    public const int MaxChatMessagesPerThread = 500;

    public static async Task<SC_FRIEND_BLACK_LIST_SYNC> BuildBlackListSyncAsync(
        PlayerSaveData player,
        IPlayerStore store,
        SessionRegistry sessions,
        AssetManager assets,
        CancellationToken ct)
    {
        var msg = new SC_FRIEND_BLACK_LIST_SYNC();
        var seen = new HashSet<ulong>();
        var blackListSnapshot = player.Social.BlackList.ToList();

        foreach (var roleId in blackListSnapshot)
        {
            if (roleId == 0 || !seen.Add(roleId))
                continue;

            var (target, isOnline) = await ResolvePlayerSnapshotAsync(roleId, store, sessions, assets, ct);
            if (target is null)
                continue;

            msg.BlackList.Add(BuildBlackListInfo(target, isOnline));
        }

        return msg;
    }

    // -------------------------------------------------------------------------
    // Friends / Social / Rank (19)
    // -------------------------------------------------------------------------

    public async Task OnFriendListSimpleSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_LIST_SIMPLE_SYNC _,
        CancellationToken ct)
    {
        ulong selfRoleId;
        List<FriendEntryRecord> friendEntries;
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            selfRoleId = ctx.Player.Base.RoleId;
            friendEntries = ctx.Player.Social.Friends.Values
                .OrderBy(f => f.CreateTime)
                .ThenBy(f => f.RoleId)
                .Select(f => new FriendEntryRecord
                {
                    RoleId = f.RoleId,
                    CreateTime = f.CreateTime,
                    RemarkName = f.RemarkName
                })
                .ToList();
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var resp = new SC_FRIEND_LIST_SIMPLE_SYNC();
        foreach (var entry in friendEntries)
        {
            var (target, isOnline) = await ResolvePlayerSnapshotAsync(entry.RoleId, _store, _sessions, _assets, ct);
            resp.FriendList.Add(BuildFriendSimpleInfo(entry, target, selfRoleId, isOnline));
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendListQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_LIST_QUERY req,
        CancellationToken ct)
    {
        ulong selfRoleId;
        var matchedEntries = new List<FriendEntryRecord>();
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            selfRoleId = ctx.Player.Base.RoleId;
            var seen = new HashSet<ulong>();
            foreach (var roleId in req.RoleIdList)
            {
                if (roleId == 0 || !seen.Add(roleId))
                    continue;

                if (ctx.Player.Social.Friends.TryGetValue(roleId, out var entry))
                {
                    matchedEntries.Add(new FriendEntryRecord
                    {
                        RoleId = entry.RoleId,
                        CreateTime = entry.CreateTime,
                        RemarkName = entry.RemarkName
                    });
                }
            }
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var resp = new SC_FRIEND_LIST_QUERY();
        foreach (var entry in matchedEntries)
        {
            var (target, isOnline) = await ResolvePlayerSnapshotAsync(entry.RoleId, _store, _sessions, _assets, ct);
            if (target is null)
                continue;

            resp.FriendList.Add(BuildFriendInfo(target, entry, selfRoleId, _assets, isOnline, req.InfoType));
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendRequestListSimpleSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REQUEST_LIST_SIMPLE_SYNC _,
        CancellationToken ct)
    {
        List<FriendRequestRecord> requests;
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            requests = ctx.Player.Social.IncomingRequests
                .OrderByDescending(r => r.CreateTime)
                .Select(r => new FriendRequestRecord
                {
                    RoleId = r.RoleId,
                    CreateTime = r.CreateTime,
                    ApplyPhaseId = r.ApplyPhaseId,
                    ApplyPanelId = r.ApplyPanelId,
                    SocialBuildingTemplateId = r.SocialBuildingTemplateId
                })
                .ToList();
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var resp = new SC_FRIEND_REQUEST_LIST_SIMPLE_SYNC();
        var seen = new HashSet<ulong>();
        foreach (var request in requests)
        {
            if (request.RoleId == 0 || !seen.Add(request.RoleId))
                continue;

            var (target, _) = await ResolvePlayerSnapshotAsync(request.RoleId, _store, _sessions, _assets, ct);
            resp.FriendRequestList.Add(BuildRequestSimpleInfo(request, target));
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendRequestListQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REQUEST_LIST_QUERY req,
        CancellationToken ct)
    {
        var matchedRequests = new List<FriendRequestRecord>();
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            var seen = new HashSet<ulong>();
            foreach (var roleId in req.RoleIdList)
            {
                if (roleId == 0 || !seen.Add(roleId))
                    continue;

                var request = ctx.Player.Social.IncomingRequests.FirstOrDefault(r => r.RoleId == roleId);
                if (request is not null)
                {
                    matchedRequests.Add(new FriendRequestRecord
                    {
                        RoleId = request.RoleId,
                        CreateTime = request.CreateTime,
                        ApplyPhaseId = request.ApplyPhaseId,
                        ApplyPanelId = request.ApplyPanelId,
                        SocialBuildingTemplateId = request.SocialBuildingTemplateId
                    });
                }
            }
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var resp = new SC_FRIEND_REQUEST_LIST_QUERY();
        foreach (var request in matchedRequests)
        {
            var (target, isOnline) = await ResolvePlayerSnapshotAsync(request.RoleId, _store, _sessions, _assets, ct);
            if (target is null)
                continue;

            resp.FriendRequestList.Add(BuildRequestInfo(request, target, _assets, isOnline));
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendBlackListSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_BLACK_LIST_SYNC _,
        CancellationToken ct)
    {
        List<ulong> blackListSnapshot;
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            blackListSnapshot = ctx.Player.Social.BlackList.ToList();
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var msg = new SC_FRIEND_BLACK_LIST_SYNC();
        var seen = new HashSet<ulong>();
        foreach (var roleId in blackListSnapshot)
        {
            if (roleId == 0 || !seen.Add(roleId))
                continue;

            var (target, isOnline) = await ResolvePlayerSnapshotAsync(roleId, _store, _sessions, _assets, ct);
            if (target is null)
                continue;

            msg.BlackList.Add(BuildBlackListInfo(target, isOnline));
        }

        await ctx.SendAsync(msg, ct);
    }

    public async Task OnSocialUserListQueryAsync(
        PlayerSessionContext ctx,
        CS_SOCIAL_USER_LIST_QUERY req,
        CancellationToken ct)
    {
        ulong selfRoleId;
        HashSet<ulong> blackListSet;
        Dictionary<ulong, FriendEntryRecord> friendsSnapshot;
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            selfRoleId = ctx.Player.Base.RoleId;
            blackListSet = new HashSet<ulong>(ctx.Player.Social.BlackList);
            friendsSnapshot = ctx.Player.Social.Friends.ToDictionary(
                kv => kv.Key,
                kv => new FriendEntryRecord
                {
                    RoleId = kv.Value.RoleId,
                    CreateTime = kv.Value.CreateTime,
                    RemarkName = kv.Value.RemarkName
                });
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var resp = new SC_SOCIAL_USER_LIST_QUERY();
        var seen = new HashSet<ulong>();

        foreach (var roleId in req.RoleIdList)
        {
            if (roleId == 0 || !seen.Add(roleId))
                continue;

            var (target, isOnline) = await ResolvePlayerSnapshotAsync(roleId, _store, _sessions, _assets, ct);
            if (target is null)
                continue;

            if (blackListSet.Contains(roleId))
            {
                resp.UserList.Add(new SCD_SOCIAL_USER_INFO
                {
                    SocialUserType = SOCIAL_USER_TYPE.SocialBlock,
                    BlackData = BuildBlackListInfo(target, isOnline)
                });
            }
            else if (friendsSnapshot.TryGetValue(roleId, out var friendEntry))
            {
                resp.UserList.Add(new SCD_SOCIAL_USER_INFO
                {
                    SocialUserType = SOCIAL_USER_TYPE.SocialFriend,
                    FriendData = BuildFriendInfo(
                        target,
                        friendEntry,
                        selfRoleId,
                        _assets,
                        isOnline,
                        FRIEND_USER_INFO_TYPE.SpaceshipDefault)
                });
            }
            else
            {
                resp.UserList.Add(new SCD_SOCIAL_USER_INFO
                {
                    SocialUserType = SOCIAL_USER_TYPE.SocialStranger,
                    StrangerData = BuildStrangerUserInfo(target, _assets, isOnline)
                });
            }
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendSearchNameAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SEARCH_NAME req,
        CancellationToken ct)
    {
        var resp = new SC_FRIEND_SEARCH_NAME();
        var query = (req.Name ?? "").Trim();
        if (query.Length == 0)
        {
            await ctx.SendAsync(resp, ct);
            return;
        }

        var selfRoleId = ctx.Player.Base.RoleId;
        var hasParsedId = ulong.TryParse(query, out var parsedRoleId);
        var players = await LoadAllPlayersPreferOnlineAsync(ct);

        foreach (var (player, _) in players)
        {
            if (player.Base.RoleId == selfRoleId)
                continue;

            var roleName = player.Base.RoleName ?? "";
            var shortId = player.Base.GetShortId();
            var matched =
                player.Uid.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                roleName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                shortId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (hasParsedId && player.Base.RoleId == parsedRoleId);

            if (!matched)
                continue;

            resp.StrangerList.Add(new SCD_FRIEND_SEARCH_NAME_STRANGER_SIMPLE_INFO
            {
                RoleId = player.Base.RoleId,
                DataType = req.Type
            });
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendSearchNameQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SEARCH_NAME_QUERY req,
        CancellationToken ct)
    {
        var resp = new SC_FRIEND_SEARCH_NAME_QUERY();
        var seen = new HashSet<ulong>();

        foreach (var roleId in req.RoleIdList)
        {
            if (roleId == 0 || !seen.Add(roleId))
                continue;

            var (target, isOnline) = await ResolvePlayerSnapshotAsync(roleId, _store, _sessions, _assets, ct);
            if (target is null)
            {
                resp.DeletedRoleIdList.Add(roleId);
                continue;
            }

            resp.StrangerList.Add(BuildStrangerUserInfo(target, _assets, isOnline));
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendSearchPlatformRoleIdAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SEARCH_PLATFORM_ROLE_ID req,
        CancellationToken ct)
    {
        var query = (req.PlatformRoleId ?? "").Trim();
        if (query.Length == 0)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendSearchUidNotExist, "Empty role identifier.", ct);
            return;
        }

        var hasParsedId = ulong.TryParse(query, out var parsedRoleId);
        var players = await LoadAllPlayersPreferOnlineAsync(ct);

        (PlayerSaveData Player, bool IsOnline)? match = null;
        foreach (var candidate in players)
        {
            var p = candidate.Player;
            if (string.Equals(p.Base.GetShortId(), query, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Uid, query, StringComparison.OrdinalIgnoreCase) ||
                (hasParsedId && p.Base.RoleId == parsedRoleId))
            {
                match = candidate;
                break;
            }
        }

        if (match is null)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendSearchUidNotExist, $"Role '{query}' not found.", ct);
            return;
        }

        if (match.Value.Player.Base.RoleId == ctx.Player.Base.RoleId)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendSearchSelf, "Cannot search self.", ct);
            return;
        }

        await ctx.SendAsync(new SC_FRIEND_SEARCH_PLATFORM_ROLE_ID
        {
            Stranger = BuildStrangerUserInfo(match.Value.Player, _assets, match.Value.IsOnline)
        }, ct);
    }

    public async Task OnFriendStrangerRecommendQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_STRANGER_RECOMMEND_QUERY _,
        CancellationToken ct)
    {
        ulong selfRoleId;
        HashSet<ulong> friendIds;
        HashSet<ulong> blackListIds;
        await ctx.StateLock.WaitAsync(ct);
        try
        {
            selfRoleId = ctx.Player.Base.RoleId;
            friendIds = new HashSet<ulong>(ctx.Player.Social.Friends.Keys);
            blackListIds = new HashSet<ulong>(ctx.Player.Social.BlackList);
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var resp = new SC_FRIEND_STRANGER_RECOMMEND_QUERY();
        var players = await LoadAllPlayersPreferOnlineAsync(ct);

        var candidates = players
            .Where(entry =>
                entry.Player.Base.RoleId != selfRoleId &&
                !friendIds.Contains(entry.Player.Base.RoleId) &&
                !blackListIds.Contains(entry.Player.Base.RoleId))
            .OrderByDescending(entry => entry.IsOnline)
            .ThenByDescending(entry => entry.Player.Adventure.Level)
            .ThenBy(entry => entry.Player.Base.RoleId)
            .Take(MaxRecommendations);

        foreach (var (player, isOnline) in candidates)
            resp.StrangerList.Add(BuildStrangerUserInfo(player, _assets, isOnline));

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendRemarkNameModifyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REMARK_NAME_MODIFY req,
        CancellationToken ct)
    {
        if (!ctx.Player.Social.Friends.TryGetValue(req.RoleId, out var entry))
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendNotInFriendList, $"Role {req.RoleId} is not a friend.", ct);
            return;
        }

        entry.RemarkName = req.RemarkName ?? "";
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FRIEND_REMARK_NAME_MODIFY
        {
            RoleId = req.RoleId,
            RemarkName = entry.RemarkName
        }, ct);
    }

    public async Task OnFriendBlackListAddAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_BLACK_LIST_ADD req,
        CancellationToken ct)
    {
        var selfRoleId = ctx.Player.Base.RoleId;
        if (req.RoleId == 0 || req.RoleId == selfRoleId)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, "Invalid blacklist target.", ct);
            return;
        }

        var targetUid = await ResolveTargetUidByRoleIdAsync(req.RoleId, ct);
        if (string.IsNullOrWhiteSpace(targetUid))
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.RoleId} not found.", ct);
            return;
        }

        CODE? errorCode = null;
        var errorMsg = "";
        FRIEND_BLACK_LIST_INFO? blackListInfo = null;
        PlayerSessionContext? pushTargetCtx = null;
        var targetRemovedFriend = false;

        var committed = await _sessions.RunWithTwoPlayerLocksAsync(ctx.Uid, targetUid, async () =>
        {
            if (ctx.IsSuperseded)
                return false;

            _sessions.TryGet(targetUid, out var targetCtx);
            if (targetCtx?.IsSuperseded == true)
                targetCtx = null;
            pushTargetCtx = targetCtx;

            var myDirtyVer = ctx.CaptureDirtyVersion();
            var targetDirtyVer = targetCtx?.CaptureDirtyVersion() ?? 0L;

            var saved = await _store.MutateTwoPlayersAsync(
                ctx.Uid,
                targetUid,
                _assets,
                ctx.Player,
                targetCtx?.Player,
                (myPlayer, targetPlayer) =>
                {
                    var social = myPlayer.Social;
                    if (social.BlackList.Contains(req.RoleId))
                    {
                        errorCode = CODE.ErrFriendInBlackList;
                        errorMsg = $"Role {req.RoleId} is already blacklisted.";
                        return Task.FromResult(false);
                    }

                    social.BlackList.Add(req.RoleId);
                    social.Friends.Remove(req.RoleId);
                    social.IncomingRequests.RemoveAll(r => r.RoleId == req.RoleId);
                    social.OutgoingRequests.RemoveAll(id => id == req.RoleId);

                    targetRemovedFriend = targetPlayer.Social.Friends.Remove(selfRoleId);
                    targetPlayer.Social.IncomingRequests.RemoveAll(r => r.RoleId == selfRoleId);
                    targetPlayer.Social.OutgoingRequests.RemoveAll(id => id == selfRoleId);

                    blackListInfo = BuildBlackListInfo(targetPlayer, targetCtx is not null && !targetCtx.IsSuperseded);
                    return Task.FromResult(true);
                },
                ct);

            if (saved)
            {
                ctx.NotifySavedExternally(myDirtyVer);
                targetCtx?.NotifySavedExternally(targetDirtyVer);
            }

            return saved;
        }, ct);

        if (errorCode is not null)
        {
            await SendErrorCodeAsync(ctx, errorCode.Value, errorMsg, ct);
            return;
        }
        if (!committed || blackListInfo is null)
        {
            if (!ctx.IsSuperseded)
                await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.RoleId} not found.", ct);
            return;
        }

        var resp = new SC_FRIEND_BLACK_LIST_MODIFY();
        resp.AddList.Add(blackListInfo);
        await ctx.SendAsync(resp, ct);

        if (targetRemovedFriend)
            await TryPushAsync(pushTargetCtx, new SC_FRIEND_DELETE { RoleId = selfRoleId }, ct);
    }

    public async Task OnFriendBlackListDeleteAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_BLACK_LIST_DELETE req,
        CancellationToken ct)
    {
        var removed = ctx.Player.Social.BlackList.RemoveAll(id => id == req.RoleId);
        if (removed == 0)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendNotInBlackList, $"Role {req.RoleId} is not blacklisted.", ct);
            return;
        }

        await ctx.SaveAsync(ct);
        var resp = new SC_FRIEND_BLACK_LIST_MODIFY();
        resp.DelList.Add(req.RoleId);
        await ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendRequestSubmitAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REQUEST_SUBMIT req,
        CancellationToken ct)
    {
        var selfRoleId = ctx.Player.Base.RoleId;
        if (req.RoleId == 0)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, "Target role ID is required.", ct);
            return;
        }

        if (req.RoleId == selfRoleId)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendSearchSelf, "Cannot send friend request to self.", ct);
            return;
        }

        var targetUid = await ResolveTargetUidByRoleIdAsync(req.RoleId, ct);
        if (string.IsNullOrWhiteSpace(targetUid))
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.RoleId} not found.", ct);
            return;
        }

        CODE? errorCode = null;
        var errorMsg = "";
        var dailySubmitCnt = 0;
        FRIEND_REQUEST_INFO? requestInfoForTarget = null;
        PlayerSessionContext? pushTargetCtx = null;

        var committed = await _sessions.RunWithTwoPlayerLocksAsync(ctx.Uid, targetUid, async () =>
        {
            if (ctx.IsSuperseded)
                return false;

            _sessions.TryGet(targetUid, out var targetCtx);
            if (targetCtx?.IsSuperseded == true)
                targetCtx = null;
            pushTargetCtx = targetCtx;

            var myDirtyVer = ctx.CaptureDirtyVersion();
            var targetDirtyVer = targetCtx?.CaptureDirtyVersion() ?? 0L;

            var saved = await _store.MutateTwoPlayersAsync(
                ctx.Uid,
                targetUid,
                _assets,
                ctx.Player,
                targetCtx?.Player,
                (myPlayer, targetPlayer) =>
                {
                    var mySocial = myPlayer.Social;
                    var targetSocial = targetPlayer.Social;

                    if (mySocial.Friends.ContainsKey(req.RoleId) || targetSocial.Friends.ContainsKey(selfRoleId))
                    {
                        errorCode = CODE.ErrFriendInFriendList;
                        errorMsg = $"Role {req.RoleId} is already a friend.";
                        return Task.FromResult(false);
                    }

                    if (mySocial.BlackList.Contains(req.RoleId))
                    {
                        errorCode = CODE.ErrFriendInBlackList;
                        errorMsg = $"Role {req.RoleId} is in blacklist.";
                        return Task.FromResult(false);
                    }

                    if (targetSocial.BlackList.Contains(selfRoleId))
                    {
                        errorCode = CODE.ErrFriendInTargetBlackList;
                        errorMsg = "Target has blacklisted you.";
                        return Task.FromResult(false);
                    }

                    if (mySocial.OutgoingRequests.Contains(req.RoleId) ||
                        targetSocial.IncomingRequests.Any(r => r.RoleId == selfRoleId))
                    {
                        errorCode = CODE.ErrFriendRepeatedSubmit;
                        errorMsg = $"Friend request to {req.RoleId} already sent.";
                        return Task.FromResult(false);
                    }

                    var nowSec = PlayerSessionContext.ServerTimeSec();
                    mySocial.OutgoingRequests.Add(req.RoleId);
                    mySocial.DailySubmitRequestCnt++;
                    dailySubmitCnt = mySocial.DailySubmitRequestCnt;

                    var record = new FriendRequestRecord
                    {
                        RoleId = selfRoleId,
                        CreateTime = nowSec,
                        ApplyPhaseId = req.ApplyPhaseId ?? "",
                        ApplyPanelId = req.ApplyPanelId ?? "",
                        SocialBuildingTemplateId = req.SocialBuildingTemplateId ?? ""
                    };
                    targetSocial.IncomingRequests.Add(record);

                    if (targetCtx is not null)
                        requestInfoForTarget = BuildRequestInfo(record, myPlayer, _assets, isOnline: true);

                    return Task.FromResult(true);
                },
                ct);

            if (saved)
            {
                ctx.NotifySavedExternally(myDirtyVer);
                targetCtx?.NotifySavedExternally(targetDirtyVer);
            }

            return saved;
        }, ct);

        if (errorCode is not null)
        {
            await SendErrorCodeAsync(ctx, errorCode.Value, errorMsg, ct);
            return;
        }
        if (!committed)
        {
            if (!ctx.IsSuperseded)
                await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.RoleId} not found.", ct);
            return;
        }

        await ctx.SendAsync(new SC_FRIEND_REQUEST_SUBMIT { RoleId = req.RoleId }, ct);
        await ctx.SendAsync(new SC_FRIEND_DAILY_SUBMIT_REQUEST_CNT_MODIFY
        {
            Cnt = dailySubmitCnt
        }, ct);

        if (requestInfoForTarget is not null)
        {
            await TryPushAsync(pushTargetCtx, new SC_FRIEND_REQUEST_ADD_NOTIFY
            {
                FriendRequestInfo = requestInfoForTarget
            }, ct);
        }
    }

    public async Task OnFriendRequestAcceptAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REQUEST_ACCEPT req,
        CancellationToken ct)
    {
        var selfRoleId = ctx.Player.Base.RoleId;
        var targetUid = await ResolveTargetUidByRoleIdAsync(req.RoleId, ct);
        if (string.IsNullOrWhiteSpace(targetUid))
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.RoleId} not found.", ct);
            return;
        }

        CODE? errorCode = null;
        var errorMsg = "";
        FRIEND_FRIEND_INFO? friendInfoForSelf = null;
        FRIEND_FRIEND_INFO? friendInfoForTarget = null;
        PlayerSessionContext? pushTargetCtx = null;

        var committed = await _sessions.RunWithTwoPlayerLocksAsync(ctx.Uid, targetUid, async () =>
        {
            if (ctx.IsSuperseded)
                return false;

            _sessions.TryGet(targetUid, out var targetCtx);
            if (targetCtx?.IsSuperseded == true)
                targetCtx = null;
            pushTargetCtx = targetCtx;

            var myDirtyVer = ctx.CaptureDirtyVersion();
            var targetDirtyVer = targetCtx?.CaptureDirtyVersion() ?? 0L;

            var saved = await _store.MutateTwoPlayersAsync(
                ctx.Uid,
                targetUid,
                _assets,
                ctx.Player,
                targetCtx?.Player,
                (myPlayer, targetPlayer) =>
                {
                    var mySocial = myPlayer.Social;
                    var targetSocial = targetPlayer.Social;

                    var pendingIndex = mySocial.IncomingRequests.FindIndex(r => r.RoleId == req.RoleId);
                    if (pendingIndex < 0)
                    {
                        errorCode = CODE.ErrFriendNotInRequestList;
                        errorMsg = $"No pending request from {req.RoleId}.";
                        return Task.FromResult(false);
                    }

                    if (mySocial.BlackList.Contains(req.RoleId))
                    {
                        errorCode = CODE.ErrFriendInBlackList;
                        errorMsg = $"Role {req.RoleId} is in blacklist.";
                        return Task.FromResult(false);
                    }

                    if (targetSocial.BlackList.Contains(selfRoleId))
                    {
                        errorCode = CODE.ErrFriendInTargetBlackList;
                        errorMsg = "Target has blacklisted you.";
                        return Task.FromResult(false);
                    }

                    var nowSec = PlayerSessionContext.ServerTimeSec();
                    mySocial.IncomingRequests.RemoveAll(r => r.RoleId == req.RoleId);
                    mySocial.OutgoingRequests.RemoveAll(id => id == req.RoleId);
                    targetSocial.OutgoingRequests.RemoveAll(id => id == selfRoleId);
                    targetSocial.IncomingRequests.RemoveAll(r => r.RoleId == selfRoleId);

                    if (!mySocial.Friends.TryGetValue(req.RoleId, out var myEntry))
                    {
                        myEntry = new FriendEntryRecord
                        {
                            RoleId = req.RoleId,
                            CreateTime = nowSec,
                            RemarkName = ""
                        };
                        mySocial.Friends[req.RoleId] = myEntry;
                    }

                    if (!targetSocial.Friends.TryGetValue(selfRoleId, out var targetEntry))
                    {
                        targetEntry = new FriendEntryRecord
                        {
                            RoleId = selfRoleId,
                            CreateTime = nowSec,
                            RemarkName = ""
                        };
                        targetSocial.Friends[selfRoleId] = targetEntry;
                    }

                    var targetOnline = targetCtx is not null && !targetCtx.IsSuperseded;
                    friendInfoForSelf = BuildFriendInfo(
                        targetPlayer,
                        myEntry,
                        selfRoleId,
                        _assets,
                        targetOnline,
                        FRIEND_USER_INFO_TYPE.SpaceshipDefault);

                    if (targetOnline)
                    {
                        friendInfoForTarget = BuildFriendInfo(
                            myPlayer,
                            targetEntry,
                            targetPlayer.Base.RoleId,
                            _assets,
                            isOnline: true,
                            FRIEND_USER_INFO_TYPE.SpaceshipDefault);
                    }

                    return Task.FromResult(true);
                },
                ct);

            if (saved)
            {
                ctx.NotifySavedExternally(myDirtyVer);
                targetCtx?.NotifySavedExternally(targetDirtyVer);
            }

            return saved;
        }, ct);

        if (errorCode is not null)
        {
            await SendErrorCodeAsync(ctx, errorCode.Value, errorMsg, ct);
            return;
        }
        if (!committed || friendInfoForSelf is null)
        {
            if (!ctx.IsSuperseded)
                await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.RoleId} not found.", ct);
            return;
        }

        await ctx.SendAsync(new SC_FRIEND_REQUEST_ACCEPT
        {
            FriendInfo = friendInfoForSelf
        }, ct);

        if (friendInfoForTarget is not null)
        {
            await TryPushAsync(pushTargetCtx, new SC_FRIEND_ADD_NOTIFY
            {
                FriendInfo = friendInfoForTarget
            }, ct);
        }
    }

    public async Task OnFriendRequestRejectAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REQUEST_REJECT req,
        CancellationToken ct)
    {
        var selfRoleId = ctx.Player.Base.RoleId;
        var targetUid = await ResolveTargetUidByRoleIdAsync(req.RoleId, ct);
        var anyRemoved = false;
        PlayerSessionContext? pushTargetCtx = null;

        if (!string.IsNullOrWhiteSpace(targetUid) &&
            !string.Equals(targetUid, ctx.Uid, StringComparison.OrdinalIgnoreCase))
        {
            await _sessions.RunWithTwoPlayerLocksAsync(ctx.Uid, targetUid, async () =>
            {
                if (ctx.IsSuperseded)
                    return;

                _sessions.TryGet(targetUid, out var targetCtx);
                if (targetCtx?.IsSuperseded == true)
                    targetCtx = null;
                pushTargetCtx = targetCtx;

                var myDirtyVer = ctx.CaptureDirtyVersion();
                var targetDirtyVer = targetCtx?.CaptureDirtyVersion() ?? 0L;

                var saved = await _store.MutateTwoPlayersAsync(
                    ctx.Uid,
                    targetUid,
                    _assets,
                    ctx.Player,
                    targetCtx?.Player,
                    (myPlayer, targetPlayer) =>
                    {
                        var myRemoved = myPlayer.Social.IncomingRequests.RemoveAll(r => r.RoleId == req.RoleId);
                        var targetRemoved = targetPlayer.Social.OutgoingRequests.RemoveAll(id => id == selfRoleId);
                        anyRemoved = myRemoved > 0 || targetRemoved > 0;
                        return Task.FromResult(anyRemoved);
                    },
                    ct);

                if (saved)
                {
                    ctx.NotifySavedExternally(myDirtyVer);
                    targetCtx?.NotifySavedExternally(targetDirtyVer);
                }
            }, ct);
        }
        else
        {
            await _sessions.RunWithPlayerLockAsync(ctx.Uid, async () =>
            {
                if (ctx.IsSuperseded)
                    return;

                var myRemoved = ctx.Player.Social.IncomingRequests.RemoveAll(r => r.RoleId == req.RoleId);
                if (myRemoved > 0)
                {
                    anyRemoved = true;
                    await ctx.SaveAsync(ct);
                }
            }, ct);
        }

        await ctx.SendAsync(new SC_FRIEND_REQUEST_REJECT { RoleId = req.RoleId }, ct);

        if (pushTargetCtx is not null && anyRemoved)
            await TryPushAsync(pushTargetCtx, new SC_FRIEND_REQUEST_REJECTED_NOTIFY { RoleId = selfRoleId }, ct);
    }

    public async Task OnFriendDeleteAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_DELETE req,
        CancellationToken ct)
    {
        var selfRoleId = ctx.Player.Base.RoleId;
        var targetUid = await ResolveTargetUidByRoleIdAsync(req.RoleId, ct);
        var anyRemoved = false;
        PlayerSessionContext? pushTargetCtx = null;

        if (!string.IsNullOrWhiteSpace(targetUid) &&
            !string.Equals(targetUid, ctx.Uid, StringComparison.OrdinalIgnoreCase))
        {
            await _sessions.RunWithTwoPlayerLocksAsync(ctx.Uid, targetUid, async () =>
            {
                if (ctx.IsSuperseded)
                    return;

                _sessions.TryGet(targetUid, out var targetCtx);
                if (targetCtx?.IsSuperseded == true)
                    targetCtx = null;
                pushTargetCtx = targetCtx;

                var myDirtyVer = ctx.CaptureDirtyVersion();
                var targetDirtyVer = targetCtx?.CaptureDirtyVersion() ?? 0L;

                var saved = await _store.MutateTwoPlayersAsync(
                    ctx.Uid,
                    targetUid,
                    _assets,
                    ctx.Player,
                    targetCtx?.Player,
                    (myPlayer, targetPlayer) =>
                    {
                        var myRemoved = myPlayer.Social.Friends.Remove(req.RoleId);
                        var targetRemoved = targetPlayer.Social.Friends.Remove(selfRoleId);
                        anyRemoved = myRemoved || targetRemoved;
                        return Task.FromResult(anyRemoved);
                    },
                    ct);

                if (saved)
                {
                    ctx.NotifySavedExternally(myDirtyVer);
                    targetCtx?.NotifySavedExternally(targetDirtyVer);
                }
            }, ct);
        }
        else
        {
            await _sessions.RunWithPlayerLockAsync(ctx.Uid, async () =>
            {
                if (ctx.IsSuperseded)
                    return;

                if (ctx.Player.Social.Friends.Remove(req.RoleId))
                {
                    anyRemoved = true;
                    await ctx.SaveAsync(ct);
                }
            }, ct);
        }

        await ctx.SendAsync(new SC_FRIEND_DELETE { RoleId = req.RoleId }, ct);

        if (pushTargetCtx is not null && anyRemoved)
            await TryPushAsync(pushTargetCtx, new SC_FRIEND_DELETE { RoleId = selfRoleId }, ct);
    }

    public Task OnFriendReportUserAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_REPORT_USER req,
        CancellationToken ct)
    {
        _logger.LogInformation(
            "Player {ReporterRoleId} reported role {TargetRoleId} (type={ReportType}, reasons=[{Reasons}], content='{Content}').",
            ctx.Player.Base.RoleId,
            req.RoleId,
            req.ReportType,
            string.Join(",", req.Reason),
            req.Content ?? "");

        return Task.CompletedTask;
    }

    public async Task OnCommonFriendRankReqAsync(
        PlayerSessionContext ctx,
        CS_COMMON_FRIEND_RANK_REQ req,
        CancellationToken ct)
    {
        var uniqueId = req.UniqueId ?? "";
        ulong selfRoleId;
        long selfScore;
        int selfAdvLv;
        List<ulong> friendRoleIds;

        await ctx.StateLock.WaitAsync(ct);
        try
        {
            selfRoleId = ctx.Player.Base.RoleId;
            selfScore = ComputeRankScore(ctx.Player, uniqueId);
            selfAdvLv = ctx.Player.Adventure.Level;
            friendRoleIds = ctx.Player.Social.Friends.Keys.ToList();
        }
        finally
        {
            ctx.StateLock.Release();
        }

        var entries = new List<(ulong RoleId, long Value, int AdventureLevel)>
        {
            (selfRoleId, selfScore, selfAdvLv)
        };

        var seen = new HashSet<ulong> { selfRoleId };
        foreach (var friendRoleId in friendRoleIds)
        {
            if (friendRoleId == 0 || !seen.Add(friendRoleId))
                continue;

            var (friend, _) = await ResolvePlayerSnapshotAsync(friendRoleId, _store, _sessions, _assets, ct);
            if (friend is null)
                continue;

            entries.Add((friend.Base.RoleId, ComputeRankScore(friend, uniqueId), friend.Adventure.Level));
        }

        var resp = new SC_COMMON_FRIEND_RANK_RESP { UniqueId = uniqueId };
        foreach (var entry in entries
            .OrderByDescending(e => e.Value)
            .ThenByDescending(e => e.AdventureLevel)
            .ThenBy(e => e.RoleId))
        {
            resp.FriendRankList.Add(new COMMON_FRIEND_RANK_INFO
            {
                RoleId = entry.RoleId,
                Value = entry.Value
            });
        }

        await ctx.SendAsync(resp, ct);
    }

    // -------------------------------------------------------------------------
    // Friend Chat (9: upgraded simple sync + 8 handlers)
    // -------------------------------------------------------------------------

    public ValueTask OnFriendChatListSimpleSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_LIST_SIMPLE_SYNC _,
        CancellationToken ct)
    {
        var social = ctx.Player.Social;
        var resp = new SC_FRIEND_CHAT_LIST_SIMPLE_SYNC
        {
            DailySocialBuildingShareCnt = social.DailySocialBuildingShareCnt,
            DailyBluePrintShareCnt = social.DailyBluePrintShareCnt
        };

        foreach (var thread in social.ChatThreads.Values
            .Where(t => t.IsOpen)
            .OrderByDescending(t => t.Messages.Count > 0 ? t.Messages[^1].Ts : 0L)
            .ThenByDescending(t => t.NewestIndex)
            .ThenBy(t => t.PeerRoleId))
        {
            resp.DataList.Add(BuildChatListData(thread));
            if (resp.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
            {
                resp.DataList.RemoveAt(resp.DataList.Count - 1);
                break;
            }
        }

        return ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendChatCreateAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_CREATE req,
        CancellationToken ct)
    {
        var thread = GetOrCreateChatThread(ctx.Player.Social, req.RoleId);
        thread.IsOpen = true;

        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FRIEND_CHAT_LIST_ADD
        {
            Data = BuildChatListData(thread)
        }, ct);
    }

    public async Task OnFriendChatCloseAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_CLOSE req,
        CancellationToken ct)
    {
        var resp = new SC_FRIEND_CHAT_LIST_DELETE();
        var changed = false;

        foreach (var roleId in req.RoleId)
        {
            if (ctx.Player.Social.ChatThreads.TryGetValue(roleId, out var thread))
            {
                if (thread.IsOpen)
                {
                    thread.IsOpen = false;
                    changed = true;
                }

                resp.RoleIdList.Add(roleId);
            }
        }

        if (changed)
            await ctx.SaveAsync(ct);

        await ctx.SendAsync(resp, ct);
    }

    public ValueTask OnFriendChatMsgQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_MSG_QUERY req,
        CancellationToken ct)
    {
        var resp = new SC_FRIEND_CHAT_MSG_QUERY
        {
            TargetRoleId = req.TargetRoleId
        };

        if (ctx.Player.Social.ChatThreads.TryGetValue(req.TargetRoleId, out var thread))
        {
            if (req.All)
            {
                // Keep the most recent messages that fit safely inside the 64KB wire frame limit, in ascending order.
                var selected = new List<SCD_FRIEND_CHAT_MSG>();
                var probe = new SC_FRIEND_CHAT_MSG_QUERY { TargetRoleId = req.TargetRoleId };
                foreach (var msg in thread.Messages.OrderByDescending(m => m.MsgIndex))
                {
                    var proto = BuildChatMsgProto(msg);
                    probe.MsgList.Add(proto);
                    if (probe.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
                    {
                        probe.MsgList.RemoveAt(probe.MsgList.Count - 1);
                        break;
                    }
                    selected.Add(proto);
                }
                selected.Reverse();
                resp.MsgList.AddRange(selected);
            }
            else
            {
                var query = thread.Messages.Where(m =>
                    m.MsgIndex >= req.StartIndex &&
                    (req.EndIndex == 0 || m.MsgIndex <= req.EndIndex));

                foreach (var msg in query.OrderBy(m => m.MsgIndex))
                {
                    resp.MsgList.Add(BuildChatMsgProto(msg));
                    if (resp.CalculateSize() > LoginSyncService.MaxSafeFrameBodyBytes)
                    {
                        resp.MsgList.RemoveAt(resp.MsgList.Count - 1);
                        break;
                    }
                }
            }
        }

        return ctx.SendAsync(resp, ct);
    }

    public async Task OnFriendChatMsgReadAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_MSG_READ req,
        CancellationToken ct)
    {
        uint readIndex = req.ReadIndex;
        if (ctx.Player.Social.ChatThreads.TryGetValue(req.TargetRoleId, out var thread))
        {
            var clamped = thread.NewestIndex > 0 ? Math.Min(req.ReadIndex, thread.NewestIndex) : req.ReadIndex;
            if (clamped > thread.ReadIndex)
            {
                thread.ReadIndex = clamped;
                await ctx.SaveAsync(ct);
            }

            readIndex = thread.ReadIndex;
        }

        await ctx.SendAsync(new SC_FRIEND_CHAT_MSG_READ
        {
            TargetRoleId = req.TargetRoleId,
            ReadIndex = readIndex
        }, ct);
    }

    public async Task OnFriendChatMsgSendAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_MSG_SEND req,
        CancellationToken ct)
    {
        var selfRoleId = ctx.Player.Base.RoleId;
        if (req.TargetRoleId == 0 || req.TargetRoleId == selfRoleId)
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, "Invalid chat target.", ct);
            return;
        }

        var targetUid = await ResolveTargetUidByRoleIdAsync(req.TargetRoleId, ct);
        if (string.IsNullOrWhiteSpace(targetUid))
        {
            await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.TargetRoleId} not found.", ct);
            return;
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        uint msgIndex = 0;
        var socialBuildingShared = false;
        var bluePrintShared = false;
        var dailySocialBuildingCnt = 0;
        var dailyBluePrintCnt = 0;
        CODE? errorCode = null;
        string errorMsg = "";
        PlayerSessionContext? pushTargetCtx = null;

        var committed = await _sessions.RunWithTwoPlayerLocksAsync(ctx.Uid, targetUid, async () =>
        {
            if (ctx.IsSuperseded)
                return false;

            _sessions.TryGet(targetUid, out var targetCtx);
            if (targetCtx?.IsSuperseded == true)
                targetCtx = null;
            pushTargetCtx = targetCtx;

            var myDirtyVer = ctx.CaptureDirtyVersion();
            var targetDirtyVer = targetCtx?.CaptureDirtyVersion() ?? 0L;

            var saved = await _store.MutateTwoPlayersAsync(
                ctx.Uid,
                targetUid,
                _assets,
                ctx.Player,
                targetCtx?.Player,
                (sender, target) =>
                {
                    if (sender.Social.BlackList.Contains(req.TargetRoleId))
                    {
                        errorCode = CODE.ErrFriendInBlackList;
                        errorMsg = $"Role {req.TargetRoleId} is in blacklist.";
                        return Task.FromResult(false);
                    }

                    if (target.Social.BlackList.Contains(selfRoleId))
                    {
                        errorCode = CODE.ErrFriendInTargetBlackList;
                        errorMsg = "Target has blacklisted you.";
                        return Task.FromResult(false);
                    }

                    var senderThread = GetOrCreateChatThread(sender.Social, req.TargetRoleId);
                    var targetThread = GetOrCreateChatThread(target.Social, selfRoleId);
                    msgIndex = Math.Max(senderThread.NewestIndex, targetThread.NewestIndex) + 1;

                    var msg = new FriendChatMsgRecord
                    {
                        MsgIndex = msgIndex,
                        OwnerId = selfRoleId,
                        Ts = nowSec,
                        Type = (int)req.Type,
                        ExtraFlag = (int)req.ExtraFlag
                    };

                    switch (req.Type)
                    {
                        case FRIEND_CHAT_MSG_TYPE.PresetText:
                            msg.PresetOrEmojiNumId = req.PresetTextData?.NumId ?? 0;
                            break;

                        case FRIEND_CHAT_MSG_TYPE.Emoji:
                            msg.PresetOrEmojiNumId = req.EmojiData?.NumId ?? 0;
                            break;

                        case FRIEND_CHAT_MSG_TYPE.SocialBuilding:
                            PopulateSocialBuildingMsg(sender, req.SocialBuildingData, msg);
                            sender.Social.DailySocialBuildingShareCnt++;
                            dailySocialBuildingCnt = sender.Social.DailySocialBuildingShareCnt;
                            socialBuildingShared = true;
                            break;

                        case FRIEND_CHAT_MSG_TYPE.BluePrint:
                            msg.SharedCode = req.BluePrintData?.SharedCode ?? "";
                            sender.Social.DailyBluePrintShareCnt++;
                            dailyBluePrintCnt = sender.Social.DailyBluePrintShareCnt;
                            bluePrintShared = true;
                            break;

                        case FRIEND_CHAT_MSG_TYPE.MatchRoomInvite:
                            msg.GameId = req.MatchRoomInviteData?.GameId ?? 0;
                            msg.IsMatchRoom = req.MatchRoomInviteData?.IsMatchRoom ?? false;
                            msg.RoomShareCode = req.MatchRoomInviteData?.RoomShareCode ?? "";
                            msg.RoomStrId = req.MatchRoomInviteData?.RoomStrId ?? "";
                            break;
                    }

                    senderThread.IsOpen = true;
                    senderThread.NewestIndex = msgIndex;
                    senderThread.ReadIndex = msgIndex;
                    senderThread.Messages.Add(CloneChatMsg(msg));
                    if (senderThread.Messages.Count > MaxChatMessagesPerThread)
                        senderThread.Messages.RemoveRange(0, senderThread.Messages.Count - MaxChatMessagesPerThread);

                    targetThread.IsOpen = true;
                    targetThread.NewestIndex = msgIndex;
                    targetThread.Messages.Add(CloneChatMsg(msg));
                    if (targetThread.Messages.Count > MaxChatMessagesPerThread)
                        targetThread.Messages.RemoveRange(0, targetThread.Messages.Count - MaxChatMessagesPerThread);
                    return Task.FromResult(true);
                },
                ct);

            if (saved)
            {
                ctx.NotifySavedExternally(myDirtyVer);
                targetCtx?.NotifySavedExternally(targetDirtyVer);
            }

            return saved;
        }, ct);

        if (errorCode is not null)
        {
            await SendErrorCodeAsync(ctx, errorCode.Value, errorMsg, ct);
            return;
        }
        if (!committed)
        {
            if (!ctx.IsSuperseded)
                await SendErrorCodeAsync(ctx, CODE.ErrFriendTargetNotExist, $"Role {req.TargetRoleId} not found.", ct);
            return;
        }

        await ctx.SendAsync(new SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY
        {
            TargetRoleId = req.TargetRoleId,
            NewestIndex = msgIndex,
            ExtraFlag = req.ExtraFlag,
            FromSelf = true
        }, ct);
        await ctx.SendAsync(new SC_FRIEND_CHAT_LIST_TOP { RoleId = req.TargetRoleId }, ct);

        if (socialBuildingShared)
        {
            await ctx.SendAsync(new SC_FRIEND_CHAT_DAILY_SOCIAL_BUILDING_SHARE_CNT_MODIFY
            {
                Cnt = dailySocialBuildingCnt
            }, ct);
        }

        if (bluePrintShared)
        {
            await ctx.SendAsync(new SC_FRIEND_CHAT_DAILY_BLUE_PRINT_SHARE_CNT_MODIFY
            {
                Cnt = dailyBluePrintCnt
            }, ct);
        }

        await TryPushAsync(pushTargetCtx, new SC_FRIEND_CHAT_MSG_RECEIVE_NOTIFY
        {
            TargetRoleId = selfRoleId,
            NewestIndex = msgIndex,
            ExtraFlag = req.ExtraFlag,
            FromSelf = false
        }, ct);
        await TryPushAsync(pushTargetCtx, new SC_FRIEND_CHAT_LIST_TOP { RoleId = selfRoleId }, ct);
    }

    public async Task OnFriendChatMsgInstantInfoQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY req,
        CancellationToken ct)
    {
        var resp = new SC_FRIEND_CHAT_MSG_INSTANT_INFO_QUERY
        {
            TargetRoleId = req.TargetRoleId
        };

        List<(PlayerSaveData Player, bool IsOnline)>? allPlayersCache = null;
        PlayerSaveData? targetSnapshot = null;
        var targetLoaded = false;

        foreach (var query in req.QueryList)
        {
            var item = new SCD_FRIEND_CHAT_MSG_INSTANT_INFO
            {
                MsgIndex = query.MsgIndex,
                Type = query.Type
            };

            switch (query.Type)
            {
                case FRIEND_CHAT_MSG_INSTANT_INFO_TYPE.SocialBuilding:
                {
                    var creatorId = query.SocialBuildingData?.CreatorId ?? 0;
                    var (creator, _) = await ResolvePlayerSnapshotAsync(creatorId, _store, _sessions, _assets, ct);
                    item.SocialBuildingData = creator is null
                        ? new SCD_FRIEND_CHAT_MSG_INSTANT_INFO_SOCIAL_BUILDING { IsDeleted = true }
                        : new SCD_FRIEND_CHAT_MSG_INSTANT_INFO_SOCIAL_BUILDING
                        {
                            Name = creator.Base.RoleName ?? "",
                            ShortId = creator.Base.GetShortId(),
                            IsDeleted = false
                        };
                    break;
                }

                case FRIEND_CHAT_MSG_INSTANT_INFO_TYPE.BluePrint:
                {
                    var shareCode = query.BluePrintData?.SharedCode ?? "";
                    FactoryBlueprintRecord? bpRec = FindBlueprintByShareCode(ctx.Player.Factory, shareCode);

                    if (bpRec is null && req.TargetRoleId != 0 && req.TargetRoleId != ctx.Player.Base.RoleId)
                    {
                        if (!targetLoaded)
                        {
                            targetLoaded = true;
                            (targetSnapshot, _) = await ResolvePlayerSnapshotAsync(req.TargetRoleId, _store, _sessions, _assets, ct);
                        }

                        if (targetSnapshot is not null)
                            bpRec = FindBlueprintByShareCode(targetSnapshot.Factory, shareCode);
                    }

                    if (bpRec is null && !string.IsNullOrWhiteSpace(shareCode))
                    {
                        allPlayersCache ??= await LoadAllPlayersPreferOnlineAsync(ct);
                        foreach (var (candidate, _) in allPlayersCache)
                        {
                            bpRec = FindBlueprintByShareCode(candidate.Factory, shareCode);
                            if (bpRec is not null)
                                break;
                        }
                    }

                    item.BluePrintData = BuildInstantBlueprintInfo(bpRec);
                    break;
                }

                case FRIEND_CHAT_MSG_INSTANT_INFO_TYPE.MatchRoomInvite:
                {
                    var roomShareCode = query.MatchRoomInviteData?.RoomShareCode ?? "";
                    var roomStrId = query.MatchRoomInviteData?.RoomStrId ?? "";
                    if (_roomHandlers.TryGetMatchRoomState(roomShareCode, out var roomState) && roomState is not null)
                    {
                        item.MatchRoomInviteData = new SCD_FRIEND_CHAT_MSG_INSTANT_INFO_MATCH_ROOM_INVITE
                        {
                            State = roomState.Clone()
                        };
                    }
                    else
                    {
                        item.MatchRoomInviteData = new SCD_FRIEND_CHAT_MSG_INSTANT_INFO_MATCH_ROOM_INVITE
                        {
                            State = new SCD_MULTIPLAYER_MATCH_ROOM_STATE
                            {
                                RoomShareCode = roomShareCode,
                                RoomStrId = roomStrId,
                                State = MULTIPLAYER_MATCH_ROOM_STATE.Closed
                            }
                        };
                    }
                    break;
                }
            }

            resp.MsgList.Add(item);
        }

        await ctx.SendAsync(resp, ct);
    }

    public Task OnFriendChatSocialBuildingReceiveAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_SOCIAL_BUILDING_RECEIVE req,
        CancellationToken ct)
    {
        _logger.LogDebug(
            "Player {RoleId} acknowledged social building receive from {TargetRoleId} msgIndex={MsgIndex}.",
            ctx.Player.Base.RoleId,
            req.TargetRoleId,
            req.MsgIndex);

        return Task.CompletedTask;
    }

    public ValueTask OnFriendChatSocialBuildingCheckAreaAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_CHAT_SOCIAL_BUILDING_CHECK_AREA req,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_FRIEND_CHAT_SOCIAL_BUILDING_CHECK_AREA
        {
            SceneId = req.SceneId ?? "",
            IsEnable = true
        }, ct);
    }

    // -------------------------------------------------------------------------
    // PSN (5)
    // -------------------------------------------------------------------------

    public async Task OnFriendSetPsnOnlyAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_SET_PSN_ONLY req,
        CancellationToken ct)
    {
        ctx.Player.Social.PsnOnly = req.PsnOnly;
        await ctx.SaveAsync(ct);
        await ctx.SendAsync(new SC_FRIEND_SET_PSN_ONLY { PsnOnly = req.PsnOnly }, ct);
    }

    public ValueTask OnFriendPsnFriendListSimpleSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_PSN_FRIEND_LIST_SIMPLE_SYNC _,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_FRIEND_PSN_FRIEND_LIST_SIMPLE_SYNC(), ct);
    }

    public ValueTask OnFriendPsnFriendListQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_PSN_FRIEND_LIST_QUERY _,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_FRIEND_PSN_FRIEND_LIST_QUERY(), ct);
    }

    public ValueTask OnFriendPsnBlackListSyncAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_PSN_BLACK_LIST_SYNC _,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_FRIEND_PSN_BLACK_LIST_SYNC(), ct);
    }

    public ValueTask OnFriendPsnAuthcodeQueryAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_PSN_AUTHCODE_QUERY req,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_FRIEND_PSN_AUTHCODE_QUERY
        {
            QueryType = req.QueryType
        }, ct);
    }

    // -------------------------------------------------------------------------
    // External Role Move (2)
    // -------------------------------------------------------------------------

    public ValueTask OnSwitchExternalRoleMoveReportAsync(
        PlayerSessionContext ctx,
        CS_SWITCH_EXTERNAL_ROLE_MOVE_REPORT req,
        CancellationToken ct)
    {
        ctx.ExternalRoleMoveEnabled = req.IsEnable;
        ctx.ExternalRoleMoveReason = req.Reason;
        ctx.ExternalRoleMoveRuleId = req.RuleId ?? "";

        return ctx.SendAsync(new SC_SWITCH_EXTERNAL_ROLE_MOVE_REPORT
        {
            IsEnable = req.IsEnable,
            Reason = req.Reason,
            RuleId = ctx.ExternalRoleMoveRuleId
        }, ct);
    }

    public async Task OnExternalRoleMoveReportAsync(
        PlayerSessionContext ctx,
        CS_EXTERNAL_ROLE_MOVE_REPORT req,
        CancellationToken ct)
    {
        var moveInfo = req.RoleMoveInfo?.Clone() ?? new EXTERNAL_ROLE_MOVE_INFO();
        moveInfo.ServerTime = unchecked((uint)PlayerSessionContext.ServerTimeSec());
        if (moveInfo.Reason == 0)
            moveInfo.Reason = req.Reason;
        if (moveInfo.SceneNumId == 0)
            moveInfo.SceneNumId = ctx.Player.Scene.LevelId;

        var broadcast = new SC_EXTERNAL_ROLE_MOVE_REPORT
        {
            Reason = req.Reason,
            RoleMoveInfo = moveInfo
        };

        var selfRoleId = ctx.Player.Base.RoleId;
        var myVisitHost = ctx.ActiveVisitHostRoleId;
        var sceneNumId = moveInfo.SceneNumId;

        foreach (var peer in _sessions.OnlineSessions)
        {
            if (ReferenceEquals(peer, ctx) || peer.IsSuperseded)
                continue;

            var sameVisitHost =
                (myVisitHost != 0 && (peer.ActiveVisitHostRoleId == myVisitHost || peer.Player.Base.RoleId == myVisitHost)) ||
                (peer.ActiveVisitHostRoleId != 0 && peer.ActiveVisitHostRoleId == selfRoleId);

            var sameSceneEnabled =
                ctx.ExternalRoleMoveEnabled &&
                peer.ExternalRoleMoveEnabled &&
                sceneNumId != 0 &&
                peer.Player.Scene.LevelId == sceneNumId;

            if (sameVisitHost || sameSceneEnabled)
                await TryPushAsync(peer, broadcast, ct);
        }
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private async Task<string?> ResolveTargetUidByRoleIdAsync(ulong roleId, CancellationToken ct)
    {
        if (roleId == 0)
            return null;

        if (_sessions.TryGetByRoleId(roleId, out var onlineCtx) && onlineCtx is not null && !onlineCtx.IsSuperseded)
            return onlineCtx.Uid;

        return await _store.FindUidByRoleIdAsync(roleId, ct);
    }

    private async Task<(PlayerSaveData Player, PlayerSessionContext? OnlineCtx)?> LoadPlayerByRoleIdAsync(
        ulong roleId,
        CancellationToken ct)
    {
        if (roleId == 0)
            return null;

        if (_sessions.TryGetByRoleId(roleId, out var onlineCtx) && onlineCtx is not null)
            return (onlineCtx.Player, onlineCtx);

        var offline = await _store.LoadByRoleIdAsync(roleId, _assets, ct);
        return offline is null ? null : (offline, null);
    }

    private Task SaveTargetAsync(PlayerSaveData player, PlayerSessionContext? onlineCtx, CancellationToken ct) =>
        onlineCtx is not null ? onlineCtx.SaveAsync(ct) : _store.SaveAsync(player, ct);

    private async Task<List<(PlayerSaveData Player, bool IsOnline)>> LoadAllPlayersPreferOnlineAsync(CancellationToken ct)
    {
        var allDisk = await _store.ListAllPlayersAsync(_assets, ct);
        var byRoleId = new Dictionary<ulong, (PlayerSaveData Player, bool IsOnline)>();

        foreach (var player in allDisk)
        {
            if (player.Base.RoleId != 0)
                byRoleId[player.Base.RoleId] = (player, false);
        }

        foreach (var online in _sessions.OnlineSessions)
        {
            if (online.IsSuperseded || online.Player.Base.RoleId == 0)
                continue;

            byRoleId[online.Player.Base.RoleId] = (online.Player, true);
        }

        return byRoleId.Values.ToList();
    }

    private async Task TryPushAsync(PlayerSessionContext? targetCtx, IMessage message, CancellationToken ct)
    {
        if (targetCtx is null || targetCtx.IsSuperseded)
            return;

        try
        {
            await targetCtx.SendAsync(message, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(
                ex,
                "Live push {MessageType} failed for role {RoleId}.",
                message.GetType().Name,
                targetCtx.Player.Base.RoleId);
        }
    }

    private static async Task<(PlayerSaveData? Player, bool IsOnline)> ResolvePlayerSnapshotAsync(
        ulong roleId,
        IPlayerStore store,
        SessionRegistry sessions,
        AssetManager assets,
        CancellationToken ct)
    {
        if (roleId == 0)
            return (null, false);

        if (sessions.TryGetByRoleId(roleId, out var onlineCtx) && onlineCtx is not null)
            return (onlineCtx.Player, !onlineCtx.IsSuperseded);

        var offline = await store.LoadByRoleIdAsync(roleId, assets, ct);
        return (offline, false);
    }

    private static FRIEND_BASE_USER_INFO BuildBaseUserInfo(
        PlayerSaveData player,
        AssetManager assets,
        bool isOnline)
    {
        var role = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(player, assets, isOnline);
        var info = new FRIEND_BASE_USER_INFO
        {
            RoleId = player.Base.RoleId,
            Name = !string.IsNullOrEmpty(role.Name) ? role.Name : (player.Base.RoleName ?? ""),
            ShortId = !string.IsNullOrWhiteSpace(role.ShortId) ? role.ShortId : player.Base.GetShortId(),
            LastLoginTime = player.Social.LastLoginTime,
            LastLogoutTime = player.Social.LastLogoutTime,
            Online = isOnline,
            AdventureLevel = role.AdventureLevel > 0 ? role.AdventureLevel : (uint)Math.Max(0, player.Adventure.Level),
            Signature = role.Signature ?? "",
            Gender = role.Gender != 0 ? (GENDER)role.Gender : (GENDER)player.Base.Gender,
            BusinessCardTopicId = role.BusinessCardTopicId,
            UserAvatarId = role.UserAvatarId,
            UserAvatarFrameId = role.UserAvatarFrameId,
            LastLoginType = role.LastLoginType
        };

        info.CharData.AddRange(role.CharList);

        if (role.ContingencyContractBestRecord is not null)
            info.ContingencyContractBestRecord = role.ContingencyContractBestRecord;
        if (role.SeasonTowerRecord is not null)
            info.SeasonTowerDungeonRecord = role.SeasonTowerRecord;
        if (role.ThirdAccountData is not null)
            info.ThirdAccountData = role.ThirdAccountData;

        return info;
    }

    private static FRIEND_SPACESHIP_DEFAULT_DATA BuildSpaceshipDefaultData(PlayerSaveData target, ulong viewerRoleId)
    {
        _ = viewerRoleId;
        var ship = target.Spaceship;
        var unlockGuestRoom = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeGuestRoom);
        var unlockClueRoom = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeGuestRoomClueExtension);
        var hasHelpCredit = ship.Assist.BeHelpedCreditLeft > 0;
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var hasClue =
            ship.GuestRoom.InfoExchangeExpireTs > nowSec ||
            ship.GuestRoom.SelfClues.Count > 0 ||
            ship.GuestRoom.PlacedClues.Count > 0;

        var helpStatus = hasHelpCredit
            ? FRIEND_SPACESHIP_HELP_STATUS.CanHelp
            : (unlockGuestRoom ? FRIEND_SPACESHIP_HELP_STATUS.Helped : FRIEND_SPACESHIP_HELP_STATUS.Invalid);

        return new FRIEND_SPACESHIP_DEFAULT_DATA
        {
            HelpFlag = hasHelpCredit,
            ClueFlag = hasClue,
            UnlockGuestRoom = unlockGuestRoom,
            HelpStatus = helpStatus,
            UnlockClueRoom = unlockClueRoom
        };
    }

    private static FRIEND_FRIEND_INFO BuildFriendInfo(
        PlayerSaveData target,
        FriendEntryRecord entry,
        ulong viewerRoleId,
        AssetManager assets,
        bool isOnline,
        FRIEND_USER_INFO_TYPE infoType)
    {
        var userInfo = new FRIEND_FRIEND_USER_INFO
        {
            DataType = infoType,
            BaseData = BuildBaseUserInfo(target, assets, isOnline)
        };

        switch (infoType)
        {
            case FRIEND_USER_INFO_TYPE.PsnBlockState:
                userInfo.PsnBlockState = new FRIEND_PSN_BLOCK_STATE_DATA();
                break;

            case FRIEND_USER_INFO_TYPE.None:
                break;

            default:
                userInfo.DataType = FRIEND_USER_INFO_TYPE.SpaceshipDefault;
                userInfo.SpaceshipDefault = BuildSpaceshipDefaultData(target, viewerRoleId);
                break;
        }

        return new FRIEND_FRIEND_INFO
        {
            FriendUserInfo = userInfo,
            CreateTime = entry.CreateTime,
            RemarkName = entry.RemarkName ?? ""
        };
    }

    private static SCD_FRIEND_FRIEND_SIMPLE_INFO BuildFriendSimpleInfo(
        FriendEntryRecord entry,
        PlayerSaveData? target,
        ulong viewerRoleId,
        bool isOnline)
    {
        var info = new SCD_FRIEND_FRIEND_SIMPLE_INFO
        {
            RoleId = entry.RoleId,
            Online = isOnline,
            CreateTime = entry.CreateTime,
            RemarkName = entry.RemarkName ?? "",
            LastLoginType = HG_THIRD_ACCOUNT_TYPE.AccountTypeDefault
        };

        if (target is null)
            return info;

        var shipDefault = BuildSpaceshipDefaultData(target, viewerRoleId);
        info.LastLogoutTime = target.Social.LastLogoutTime;
        info.AdventureLevel = (uint)Math.Max(0, target.Adventure.Level);
        info.HelpFlag = shipDefault.HelpFlag;
        info.ClueFlag = shipDefault.ClueFlag;
        info.Name = target.Base.RoleName ?? "";
        info.HelpStatus = shipDefault.HelpStatus;
        info.GuestRoomUnlock = shipDefault.UnlockGuestRoom;
        info.ShortId = target.Base.GetShortId();
        info.Signature = target.ProfileExtras.Signature ?? "";
        info.UserAvatarId = unchecked((int)target.ProfileExtras.UserAvatarId);
        info.UserAvatarFrameId = unchecked((int)target.ProfileExtras.UserAvatarFrameId);
        info.BusinessCardTopicId = unchecked((int)target.ProfileExtras.BusinessCardTopicId);
        info.ClueRoomUnlock = shipDefault.UnlockClueRoom;

        var ship = target.Spaceship;
        foreach (var (roomId, count) in ship.Assist.BeHelpedCountMap)
        {
            if (ship.Rooms.TryGetValue(roomId, out var room))
                info.RoomHelpCounts[room.RoomType] = info.RoomHelpCounts.GetValueOrDefault(room.RoomType) + count;
        }

        return info;
    }

    private static FRIEND_STRANGER_USER_INFO BuildStrangerUserInfo(
        PlayerSaveData target,
        AssetManager assets,
        bool isOnline) =>
        new()
        {
            BaseData = BuildBaseUserInfo(target, assets, isOnline)
        };

    private static SCD_FRIEND_REQUEST_SIMPLE_INFO BuildRequestSimpleInfo(
        FriendRequestRecord request,
        PlayerSaveData? target) =>
        new()
        {
            RoleId = request.RoleId,
            CreateTime = request.CreateTime,
            AdventureLevel = target is not null ? (uint)Math.Max(0, target.Adventure.Level) : 0u,
            LastLogoutTime = target?.Social.LastLogoutTime ?? 0L,
            LastLoginType = HG_THIRD_ACCOUNT_TYPE.AccountTypeDefault
        };

    private static FRIEND_REQUEST_INFO BuildRequestInfo(
        FriendRequestRecord request,
        PlayerSaveData target,
        AssetManager assets,
        bool isOnline) =>
        new()
        {
            StrangerUserInfo = BuildStrangerUserInfo(target, assets, isOnline),
            CreateTime = request.CreateTime
        };

    private static FRIEND_BLACK_LIST_INFO BuildBlackListInfo(PlayerSaveData target, bool isOnline) =>
        new()
        {
            RoleId = target.Base.RoleId,
            Name = target.Base.RoleName ?? "",
            ShortId = target.Base.GetShortId(),
            Online = isOnline,
            LastLogoutTime = target.Social.LastLogoutTime,
            AdventureLevel = (uint)Math.Max(0, target.Adventure.Level),
            BusinessCardTopicId = unchecked((int)target.ProfileExtras.BusinessCardTopicId),
            UserAvatarId = unchecked((int)target.ProfileExtras.UserAvatarId),
            UserAvatarFrameId = unchecked((int)target.ProfileExtras.UserAvatarFrameId),
            LastLoginType = HG_THIRD_ACCOUNT_TYPE.AccountTypeDefault
        };

    private static long ComputeRankScore(PlayerSaveData player, string uniqueId)
    {
        if (!string.IsNullOrEmpty(uniqueId))
        {
            if (player.Dungeon.Records.TryGetValue(uniqueId, out var dungeonRec) && dungeonRec.BestScore > 0)
                return dungeonRec.BestScore;

            if (player.Dungeon.RacingRecords.TryGetValue(uniqueId, out var racingRec) && racingRec.BestScore > 0)
                return racingRec.BestScore;

            if (player.InnManagement.HistoryMaxScores.TryGetValue(uniqueId, out var innScore) && innScore > 0)
                return innScore;
        }

        return player.Adventure.Level;
    }

    private static FriendChatThreadRecord GetOrCreateChatThread(PlayerSocialData social, ulong peerRoleId)
    {
        if (!social.ChatThreads.TryGetValue(peerRoleId, out var thread))
        {
            thread = new FriendChatThreadRecord
            {
                PeerRoleId = peerRoleId,
                IsOpen = true
            };
            social.ChatThreads[peerRoleId] = thread;
        }

        return thread;
    }

    private static SCD_FRIEND_CHAT_LIST_DATA BuildChatListData(FriendChatThreadRecord thread) =>
        new()
        {
            RoleId = thread.PeerRoleId,
            ReadIndex = thread.ReadIndex,
            NewestIndex = thread.NewestIndex,
            DataType = FRIEND_CHAT_LIST_SIMPLE_SYNC_TYPE.ChatListSimpleSyncDefault
        };

    private static SCD_FRIEND_CHAT_MSG BuildChatMsgProto(FriendChatMsgRecord rec)
    {
        var msg = new SCD_FRIEND_CHAT_MSG
        {
            MsgIndex = rec.MsgIndex,
            OwnerId = rec.OwnerId,
            Ts = rec.Ts,
            Type = (FRIEND_CHAT_MSG_TYPE)rec.Type
        };

        switch ((FRIEND_CHAT_MSG_TYPE)rec.Type)
        {
            case FRIEND_CHAT_MSG_TYPE.PresetText:
                msg.PresetTextData = new SCD_FRIEND_CHAT_MSG_DATA_PRESET_TEXT { NumId = rec.PresetOrEmojiNumId };
                break;

            case FRIEND_CHAT_MSG_TYPE.Emoji:
                msg.EmojiData = new SCD_FRIEND_CHAT_MSG_DATA_EMOJI { NumId = rec.PresetOrEmojiNumId };
                break;

            case FRIEND_CHAT_MSG_TYPE.SocialBuilding:
                msg.SocialBuildingData = new SCD_FRIEND_CHAT_MSG_DATA_SOCIAL_BUILDING
                {
                    CreatorId = rec.OwnerId,
                    NodeId = rec.NodeId,
                    SceneNumId = rec.SceneNumId,
                    TemplateId = rec.TemplateId,
                    Pos = ArrayToVector(rec.Pos),
                    DirY = rec.DirY
                };
                break;

            case FRIEND_CHAT_MSG_TYPE.BluePrint:
                msg.BluePrintData = new SCD_FRIEND_CHAT_MSG_DATA_BLUE_PRINT
                {
                    SharedCode = rec.SharedCode ?? ""
                };
                break;

            case FRIEND_CHAT_MSG_TYPE.MatchRoomInvite:
                msg.MatchRoomInviteData = new SCD_FRIEND_CHAT_MSG_DATA_MATCH_ROOM_INVITE
                {
                    GameId = rec.GameId,
                    IsMatchRoom = rec.IsMatchRoom,
                    RoomShareCode = rec.RoomShareCode ?? "",
                    RoomStrId = rec.RoomStrId ?? ""
                };
                break;
        }

        return msg;
    }

    private void PopulateSocialBuildingMsg(
        PlayerSaveData sender,
        CSD_FRIEND_CHAT_MSG_DATA_SOCIAL_BUILDING? data,
        FriendChatMsgRecord msg)
    {
        msg.ChapterId = data?.ChapterId ?? "";
        msg.NodeId = data?.NodeId ?? 0;
        msg.SceneNumId = sender.Scene.LevelId;

        if (data is null || string.IsNullOrEmpty(data.ChapterId))
            return;

        if (!sender.Factory.Chapters.TryGetValue(data.ChapterId, out var chapter))
            return;

        var node = chapter.Nodes.FirstOrDefault(n => n.NodeId == data.NodeId);
        if (node is null)
            return;

        if (node.MapId != 0)
            msg.SceneNumId = node.MapId;

        msg.TemplateId = ResolveBuildingTemplateNumId(node.TemplateId);
        msg.Pos = [node.PosX, node.PosY, node.PosZ];
        msg.DirY = node.DirY;
    }

    private int ResolveBuildingTemplateNumId(string? templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            return 0;

        if (int.TryParse(templateId, out var numeric))
            return numeric;

        if (_assets.ItemStrToNum.TryGetValue(templateId, out var itemNum))
            return itemNum;

        return 0;
    }

    private static FriendChatMsgRecord CloneChatMsg(FriendChatMsgRecord src) =>
        new()
        {
            MsgIndex = src.MsgIndex,
            OwnerId = src.OwnerId,
            Ts = src.Ts,
            Type = src.Type,
            ExtraFlag = src.ExtraFlag,
            PresetOrEmojiNumId = src.PresetOrEmojiNumId,
            ChapterId = src.ChapterId,
            NodeId = src.NodeId,
            SceneNumId = src.SceneNumId,
            TemplateId = src.TemplateId,
            Pos = src.Pos.Length > 0 ? (float[])src.Pos.Clone() : [],
            DirY = src.DirY,
            SharedCode = src.SharedCode,
            GameId = src.GameId,
            IsMatchRoom = src.IsMatchRoom,
            RoomShareCode = src.RoomShareCode,
            RoomStrId = src.RoomStrId
        };

    private static FactoryBlueprintRecord? FindBlueprintByShareCode(PlayerFactoryData factory, string shareCode)
    {
        if (string.IsNullOrWhiteSpace(shareCode))
            return null;

        if (!factory.ShareCodeToBpUid.TryGetValue(shareCode, out var bpUid))
            return null;

        return factory.Blueprints.FirstOrDefault(b => b.BpUid == bpUid);
    }

    private static SCD_FRIEND_CHAT_MSG_INSTANT_INFO_BLUE_PRINT BuildInstantBlueprintInfo(FactoryBlueprintRecord? rec)
    {
        if (rec is null)
        {
            return new SCD_FRIEND_CHAT_MSG_INSTANT_INFO_BLUE_PRINT
            {
                Status = BRIEF_BP_STATUS.Invalid
            };
        }

        var info = new SCD_FRIEND_CHAT_MSG_INSTANT_INFO_BLUE_PRINT
        {
            Name = rec.Name ?? "",
            Status = BRIEF_BP_STATUS.Exist,
            ShareIdx = 0,
            BpUid = rec.BpUid
        };

        if (!string.IsNullOrEmpty(rec.RawProtoBase64))
        {
            try
            {
                var bpData = CSD_FACTORY_BLUE_PRINT_DATA.Parser.ParseFrom(Convert.FromBase64String(rec.RawProtoBase64));
                if (!string.IsNullOrEmpty(bpData.Name))
                    info.Name = bpData.Name;
                info.Tags.AddRange(bpData.BpTags);
                if (bpData.BpIcon is not null)
                {
                    info.Icon = bpData.BpIcon.Icon ?? "";
                    info.BaseColor = bpData.BpIcon.BaseColor;
                }
            }
            catch (Exception ex) when (ex is FormatException or InvalidProtocolBufferException)
            {
                // Fall back to metadata stored directly on FactoryBlueprintRecord.
            }
        }

        return info;
    }

    private static VECTOR ArrayToVector(float[] arr) =>
        new()
        {
            X = arr.Length > 0 ? arr[0] : 0f,
            Y = arr.Length > 1 ? arr[1] : 0f,
            Z = arr.Length > 2 ? arr[2] : 0f
        };

    private static ValueTask SendErrorCodeAsync(
        PlayerSessionContext ctx,
        CODE errorCode,
        string details,
        CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)errorCode,
            Details = details
        }, ct);
}
