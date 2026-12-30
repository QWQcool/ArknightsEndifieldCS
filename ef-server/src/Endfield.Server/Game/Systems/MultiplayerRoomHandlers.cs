using System.Collections.Concurrent;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Handles quick matchmaking, multiplayer match rooms, and multiplayer play rooms
/// for Blackjack V1D7 (game_id=1), Doudizhu (game_id=3), and DemoGame (other IDs such as 2 or 99).
/// </summary>
public sealed class MultiplayerRoomHandlers
{
    public const int GameIdBlackjack = 1;
    public const int GameIdDemo = 2;
    public const int GameIdDoudizhu = 3;

    public const int MatchGameTypeDemo = 1;
    public const int MatchGameTypeBlackjack = 2;
    public const int MatchGameTypeDoudizhu = 3;

    public static int MatchGameTypeToRoomGameId(int matchGameType) => matchGameType switch
    {
        MatchGameTypeDemo => GameIdDemo,
        MatchGameTypeBlackjack => GameIdBlackjack,
        MatchGameTypeDoudizhu => GameIdDoudizhu,
        _ => matchGameType
    };

    public static int RoomGameIdToMatchGameType(int roomGameId) => roomGameId switch
    {
        GameIdDemo => MatchGameTypeDemo,
        GameIdBlackjack => MatchGameTypeBlackjack,
        GameIdDoudizhu => MatchGameTypeDoudizhu,
        _ => roomGameId
    };

    public const string GameStrIdBlackjack = "cardgame-blackjack-v1d7";
    public const string GameStrIdDoudizhu = "cardgame-doudizhu-v1d7";

    public const int BitsetRoomGameDoneNewbieGuide = 132;
    public const string RewardCardGameGoldItemId = "item_cardgame_gold_1";
    public const int RewardCardGameGoldCount = 100;
    public const string RewardCardGameTokenItemId = "item_activity_cardgame_token_1";
    public const int RewardCardGameTokenCount = 50;

    private const ulong DdzNpcMemberIdBase = 900_000_001UL;
    private const ulong BlackjackNpcMemberIdBase = 910_000_001UL;
    private const ulong DemoNpcMemberIdBase = 920_000_001UL;

    private const int ErrorNotFound = 1;
    private const int ErrorInvalidState = 2;
    private const int ErrorRoomFull = 3;
    private const int ErrorNotHost = 4;
    private const int ErrorInvalidOp = 5;

    private sealed class QuickMatchEntry
    {
        public required ulong RoleId { get; init; }
        public required string Uid { get; init; }
        public required int MatchGameType { get; init; }
        public required long JoinTsSec { get; init; }
        public long SessionGeneration { get; set; }
    }

    private sealed class MatchRoomMember
    {
        public required ulong RoleId { get; init; }
        public required string Uid { get; init; }
        public long SessionGeneration { get; set; }
        public bool IsHost { get; set; }
        public MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE ReadyState { get; set; }
        public required SROLE_INFO CachedRoleInfo { get; set; }
        public required SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO GlobalPersonalInfo { get; set; }
    }

    private sealed class MatchRoomState
    {
        public object SyncRoot { get; } = new();
        public required long NumericRoomId { get; init; }
        public required string RoomShareCode { get; init; }
        public required string RoomShowCode { get; init; }
        public required int GameId { get; init; }
        public ulong HostRoleId { get; set; }
        public MULTIPLAYER_MATCH_ROOM_STATE Status { get; set; } = MULTIPLAYER_MATCH_ROOM_STATE.Joinable;
        public SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON LastUpdateReason { get; set; } =
            SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Default;
        public List<MatchRoomMember> Members { get; } = [];
    }

    private sealed class PlayRoomMember
    {
        public required ulong MemberId { get; init; }
        public required ulong RoleId { get; init; }
        public required string Uid { get; init; }
        public long SessionGeneration { get; set; }
        public required bool IsNpc { get; init; }
        public required int SeatId { get; init; }
        public string NpcTemplateId { get; init; } = "";
        public bool IsReady { get; set; }
        public MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS Status { get; set; } = MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.WaitingJoin;
        public required SROLE_INFO CachedRoleInfo { get; set; }
        public required SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO GlobalPersonalInfo { get; set; }
    }

    public const int MaxSettledMultiplayerRoomIds = 200;

    private sealed class PlayRoomState
    {
        public object SyncRoot { get; } = new();
        public string SettlementId { get; } = $"mp_{Guid.NewGuid():N}";
        public required long NumericRoomId { get; init; }
        public required string RoomShareCode { get; init; }
        public required string RoomShowCode { get; init; }
        public required int GameId { get; init; }
        public required bool IsNewbieGuide { get; init; }
        public string SourceMatchRoomCode { get; init; } = "";
        public MULTIPLAYER_PLAY_ROOM_STATUS Status { get; set; } = MULTIPLAYER_PLAY_ROOM_STATUS.WaitingStart;
        public bool NewbieInfiniteTimeout { get; set; }
        public bool RewardsGranted { get; set; }
        public HashSet<ulong> RewardedRoleIds { get; } = [];
        public HashSet<ulong> InFlightRewardRoleIds { get; } = [];
        public List<PlayRoomMember> Members { get; } = [];
        public DoudizhuGameEngine? Doudizhu { get; set; }
        public BlackjackV1D7GameEngine? Blackjack { get; set; }
        public DemoGameEngine? Demo { get; set; }

        private long _seqId;

        public ulong NextSeqId() => unchecked((ulong)Interlocked.Increment(ref _seqId));
    }

    private readonly SessionRegistry _sessions;
    private readonly IPlayerStore _store;
    private readonly AssetManager _assets;
    private readonly InventoryService _inventory;
    private readonly ILogger<MultiplayerRoomHandlers> _logger;

    private readonly object _quickMatchLock = new();
    private readonly Dictionary<int, List<QuickMatchEntry>> _quickMatchQueues = new();
    private readonly Dictionary<ulong, QuickMatchEntry> _quickMatchByRole = new();

    private readonly ConcurrentDictionary<string, MatchRoomState> _matchRooms = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PlayRoomState> _playRooms = new(StringComparer.Ordinal);

    private long _nextRoomNumericId = 100_000;

    public MultiplayerRoomHandlers(
        SessionRegistry sessions,
        IPlayerStore store,
        AssetManager assets,
        InventoryService inventory,
        ILogger<MultiplayerRoomHandlers> logger)
    {
        _sessions = sessions;
        _store = store;
        _assets = assets;
        _inventory = inventory;
        _logger = logger;
        _sessions.RegisterAbandonedReconnectCleanupHook((uid, roleId, abandonedGeneration) =>
            EvictPlayerRoomsAndQueuesAsync(
                roleId,
                uid: uid,
                expectedGeneration: abandonedGeneration));
        _sessions.RegisterReconnectReconcileHook(ReconcileSessionOnReconnect);
    }

    // -------------------------------------------------------------------------
    // Public Helpers / External Integration
    // -------------------------------------------------------------------------

    public static SC_MULTIPLAYER_ROOM_GAME_SYNC_ALL BuildRoomGameSyncAll(PlayerSaveData player)
    {
        var msg = new SC_MULTIPLAYER_ROOM_GAME_SYNC_ALL
        {
            GlobalPersonalInfo = BuildGlobalPersonalInfo(player)
        };
        msg.Games.Add(BuildSingleRoomGameInfo(player, GameIdBlackjack));
        msg.Games.Add(BuildSingleRoomGameInfo(player, GameIdDoudizhu));
        return msg;
    }

    public bool TryGetMatchRoomState(string roomShareCode, out SCD_MULTIPLAYER_MATCH_ROOM_STATE state)
    {
        var code = roomShareCode?.Trim() ?? "";
        if (code.Length > 0 && _matchRooms.TryGetValue(code, out var room))
        {
            lock (room.SyncRoot)
            {
                state = BuildMatchRoomStateProtoUnlocked(room);
                return true;
            }
        }

        state = new SCD_MULTIPLAYER_MATCH_ROOM_STATE();
        return false;
    }

    public async Task OnPlayerDisconnectedAsync(PlayerSessionContext ctx)
    {
        if (ctx.HasReconnectTicketSaved)
            return;

        var roleId = ctx.Player.Base.RoleId;
        await EvictPlayerRoomsAndQueuesAsync(
            roleId,
            ctx.ActiveMatchRoomCode,
            ctx.ActivePlayRoomCode,
            uid: ctx.Uid,
            expectedGeneration: ctx.SessionGeneration);

        ctx.ActiveQuickMatchGameType = 0;
        ctx.ActiveMatchRoomCode = "";
        ctx.ActivePlayRoomCode = "";
    }

    private IReadOnlyList<Google.Protobuf.IMessage> ReconcileSessionOnReconnect(PlayerSessionContext ctx)
    {
        var roleId = ctx.Player.Base.RoleId;
        if (roleId == 0)
            return [];

        var prevMatchCode = ctx.ActiveMatchRoomCode ?? "";
        var prevPlayCode = ctx.ActivePlayRoomCode ?? "";

        // 1. Reconcile QuickMatch queue membership against live queue registry.
        int liveQuickMatchGameType = 0;
        lock (_quickMatchLock)
        {
            if (_quickMatchByRole.TryGetValue(roleId, out var qEntry))
            {
                liveQuickMatchGameType = qEntry.MatchGameType;
                if (ctx.SessionGeneration > 0)
                    qEntry.SessionGeneration = ctx.SessionGeneration;
            }
        }
        ctx.ActiveQuickMatchGameType = liveQuickMatchGameType;

        // 2. Reconcile PlayRoom membership, detecting offline MatchRoom->PlayRoom or QuickMatch->PlayRoom transitions.
        PlayRoomState? livePlayRoom = null;
        PlayRoomState? prevPlayRoom = null;
        PlayRoomState? fallbackPlayRoom = null;

        foreach (var room in _playRooms.Values)
        {
            lock (room.SyncRoot)
            {
                if (room.Status == MULTIPLAYER_PLAY_ROOM_STATUS.Closing)
                    continue;

                var member = room.Members.FirstOrDefault(m => !m.IsNpc && m.RoleId == roleId);
                if (member is null)
                    continue;

                if (ctx.SessionGeneration > 0)
                    member.SessionGeneration = ctx.SessionGeneration;

                if (!string.IsNullOrEmpty(prevMatchCode) &&
                    string.Equals(room.SourceMatchRoomCode, prevMatchCode, StringComparison.Ordinal))
                {
                    livePlayRoom = room;
                    break;
                }

                if (!string.IsNullOrEmpty(prevPlayCode) &&
                    string.Equals(room.RoomShareCode, prevPlayCode, StringComparison.Ordinal))
                {
                    prevPlayRoom = room;
                }

                fallbackPlayRoom ??= room;
            }
        }

        livePlayRoom ??= prevPlayRoom ?? fallbackPlayRoom;
        var newPlayCode = livePlayRoom?.RoomShareCode ?? "";
        ctx.ActivePlayRoomCode = newPlayCode;

        // 3. Reconcile MatchRoom membership (clear obsolete code if room transitioned to InGame, closed, or evicted player).
        string newMatchCode = "";
        SCD_MULTIPLAYER_MATCH_ROOM_STATE? transitionedMatchState = null;
        int transitionedMatchGameId = 0;

        if (!string.IsNullOrEmpty(prevMatchCode) && _matchRooms.TryGetValue(prevMatchCode, out var prevMatchRoom))
        {
            lock (prevMatchRoom.SyncRoot)
            {
                var member = prevMatchRoom.Members.FirstOrDefault(m => m.RoleId == roleId);
                if (member is not null)
                {
                    if (ctx.SessionGeneration > 0)
                        member.SessionGeneration = ctx.SessionGeneration;

                    if (prevMatchRoom.Status is MULTIPLAYER_MATCH_ROOM_STATE.Joinable or MULTIPLAYER_MATCH_ROOM_STATE.Full)
                    {
                        newMatchCode = prevMatchRoom.RoomShareCode;
                    }
                    else if (prevMatchRoom.Status == MULTIPLAYER_MATCH_ROOM_STATE.InGame)
                    {
                        transitionedMatchState = BuildMatchRoomStateProtoUnlocked(prevMatchRoom);
                        transitionedMatchGameId = prevMatchRoom.GameId;
                    }
                }
            }
        }

        if (string.IsNullOrEmpty(newMatchCode))
        {
            foreach (var room in _matchRooms.Values)
            {
                lock (room.SyncRoot)
                {
                    if (room.Status is not (MULTIPLAYER_MATCH_ROOM_STATE.Joinable or MULTIPLAYER_MATCH_ROOM_STATE.Full))
                        continue;

                    var member = room.Members.FirstOrDefault(m => m.RoleId == roleId);
                    if (member is null)
                        continue;

                    if (ctx.SessionGeneration > 0)
                        member.SessionGeneration = ctx.SessionGeneration;
                    newMatchCode = room.RoomShareCode;
                    break;
                }
            }
        }
        ctx.ActiveMatchRoomCode = newMatchCode;

        // 4. Emit missed PlayRoom entry & full sync notifications if transitioned to a PlayRoom while offline.
        var transitionedToPlayRoom = livePlayRoom is not null &&
                                     !string.Equals(prevPlayCode, newPlayCode, StringComparison.Ordinal);
        if (!transitionedToPlayRoom)
            return [];

        var messages = new List<Google.Protobuf.IMessage>(3);
        if (transitionedMatchState is not null && !string.IsNullOrEmpty(prevMatchCode))
        {
            messages.Add(new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
            {
                GameId = transitionedMatchGameId,
                RoomShareCode = prevMatchCode,
                RoomStrId = prevMatchCode,
                RoomStatusChange = transitionedMatchState
            });
        }

        List<SCD_MULTIPLAYER_ROOM_MEMBER_BRIEF_INFO> briefs;
        lock (livePlayRoom!.SyncRoot)
        {
            briefs = livePlayRoom.Members
                .OrderBy(m => m.SeatId)
                .Select(m => BuildMemberBriefInfo(m, ctx))
                .ToList();
        }

        var enterNotify = new SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY
        {
            RoomShareCode = livePlayRoom.RoomShareCode,
            RoomStrId = livePlayRoom.RoomShareCode,
            GameId = livePlayRoom.GameId,
            InitBizData = BuildFullSyncBizData(livePlayRoom, roleId, seqId: 0),
            IsNewbieGuide = livePlayRoom.IsNewbieGuide
        };
        enterNotify.RoomPlayerBriefInfos.AddRange(briefs);
        messages.Add(enterNotify);
        messages.Add(BuildPlayRoomInfoSync(livePlayRoom, viewerRoleId: roleId, seqId: 0, callerCtx: ctx));
        return messages;
    }

    internal async Task EvictPlayerRoomsAndQueuesAsync(
        ulong roleId,
        string? hintedMatchRoomCode = null,
        string? hintedPlayRoomCode = null,
        string? uid = null,
        long expectedGeneration = 0)
    {
        if (roleId == 0 && string.IsNullOrWhiteSpace(uid))
            return;

        if (expectedGeneration > 0 && !string.IsNullOrWhiteSpace(uid) &&
            _sessions.TryGet(uid, out var liveForUid) &&
            liveForUid is not null &&
            !liveForUid.IsSuperseded &&
            liveForUid.SessionGeneration != expectedGeneration)
        {
            // A newer session generation is already active; only evict entries explicitly tagged with expectedGeneration.
        }

        RemoveFromQuickMatchQueueMatching(roleId, uid, expectedGeneration, out var removedQueueEntry);
        if (roleId == 0 && removedQueueEntry is not null)
            roleId = removedQueueEntry.RoleId;

        var matchTargets = new Dictionary<string, ulong>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(hintedMatchRoomCode) && roleId != 0)
            matchTargets[hintedMatchRoomCode] = roleId;

        foreach (var (code, room) in _matchRooms)
        {
            lock (room.SyncRoot)
            {
                var member = room.Members.FirstOrDefault(m =>
                    (roleId != 0 && m.RoleId == roleId) ||
                    (!string.IsNullOrWhiteSpace(uid) && string.Equals(m.Uid, uid, StringComparison.OrdinalIgnoreCase)));
                if (member is null)
                    continue;
                if (expectedGeneration > 0 && member.SessionGeneration != 0 && member.SessionGeneration != expectedGeneration)
                    continue;
                matchTargets[code] = member.RoleId;
            }
        }

        foreach (var (code, targetRoleId) in matchTargets)
        {
            await RemovePlayerFromMatchRoomAsync(
                code,
                targetRoleId,
                MULTIPLAYER_MATCH_ROOM_LEAVE_REASON.HeartbeatTimeout,
                SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Offline,
                excludeRoleId: targetRoleId,
                callerCtx: null,
                CancellationToken.None,
                expectedGeneration: expectedGeneration);
        }

        var playTargets = new Dictionary<string, ulong>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(hintedPlayRoomCode) && roleId != 0)
            playTargets[hintedPlayRoomCode] = roleId;

        foreach (var (code, room) in _playRooms)
        {
            lock (room.SyncRoot)
            {
                var member = room.Members.FirstOrDefault(m =>
                    !m.IsNpc &&
                    ((roleId != 0 && m.RoleId == roleId) ||
                     (!string.IsNullOrWhiteSpace(uid) && string.Equals(m.Uid, uid, StringComparison.OrdinalIgnoreCase))));
                if (member is null)
                    continue;
                if (expectedGeneration > 0 && member.SessionGeneration != 0 && member.SessionGeneration != expectedGeneration)
                    continue;
                playTargets[code] = member.RoleId;
            }
        }

        foreach (var (code, targetRoleId) in playTargets)
        {
            await RemovePlayerFromPlayRoomAsync(
                code,
                targetRoleId,
                MULTIPLAYER_PLAY_ROOM_LEAVE_REASON.Normal,
                excludeRoleId: targetRoleId,
                callerCtx: null,
                CancellationToken.None,
                expectedGeneration: expectedGeneration);
        }
    }

    // -------------------------------------------------------------------------
    // 1-3: Quick Matchmaking
    // -------------------------------------------------------------------------

    public async Task OnQuickMatchStartAsync(
        PlayerSessionContext ctx,
        CS_QUICK_MATCH_START req,
        CancellationToken ct)
    {
        var roleId = ctx.Player.Base.RoleId;
        var gameType = req.MatchGameType;
        var requiredPlayers = GetRequiredPlayersForMatch(gameType);
        List<QuickMatchEntry>? matched = null;

        lock (_quickMatchLock)
        {
            RemoveFromQuickMatchQueueUnlocked(roleId, out _);

            if (!_quickMatchQueues.TryGetValue(gameType, out var queue))
            {
                queue = [];
                _quickMatchQueues[gameType] = queue;
            }

            // Drop offline/superseded entries unless they still hold a valid unexpired reconnect ticket
            // (keep the caller who may not be registered in unit tests).
            queue.RemoveAll(e =>
            {
                if (e.RoleId == roleId)
                    return true;
                if (_sessions.TryGetByRoleId(e.RoleId, out var live) && live is not null && !live.IsSuperseded)
                    return false;
                if (_sessions.HasActiveReconnectTicket(e.Uid) || _sessions.HasActiveReconnectTicketForRole(e.RoleId))
                    return false;

                _quickMatchByRole.Remove(e.RoleId);
                return true;
            });

            var entry = new QuickMatchEntry
            {
                RoleId = roleId,
                Uid = ctx.Uid,
                MatchGameType = gameType,
                JoinTsSec = PlayerSessionContext.ServerTimeSec(),
                SessionGeneration = ctx.SessionGeneration
            };
            queue.Add(entry);
            _quickMatchByRole[roleId] = entry;
            ctx.ActiveQuickMatchGameType = gameType;

            if (queue.Count >= requiredPlayers)
            {
                matched = queue.GetRange(0, requiredPlayers);
                queue.RemoveRange(0, requiredPlayers);
                foreach (var m in matched)
                    _quickMatchByRole.Remove(m.RoleId);
                if (queue.Count == 0)
                    _quickMatchQueues.Remove(gameType);
            }
        }

        await ctx.SendAsync(new SC_QUICK_MATCH_START_RSP
        {
            MatchGameType = gameType
        }, ct);

        if (matched is null)
            return;

        var participants = new List<(ulong RoleId, string Uid, long SessionGeneration, SROLE_INFO RoleInfo, SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO PersonalInfo)>(matched.Count);
        foreach (var m in matched)
        {
            var memberCtx = ResolveSession(m.RoleId, ctx);
            if (memberCtx is not null)
            {
                memberCtx.ActiveQuickMatchGameType = 0;
                participants.Add((
                    m.RoleId,
                    m.Uid,
                    memberCtx.SessionGeneration,
                    ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(memberCtx.Player, _assets, isOnline: true),
                    BuildGlobalPersonalInfo(memberCtx.Player)));
            }
            else
            {
                var saved = await _store.LoadIfExistsAsync(m.Uid, _assets, ct);
                participants.Add((
                    m.RoleId,
                    m.Uid,
                    m.SessionGeneration,
                    saved is not null
                        ? ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(saved, _assets, isOnline: false)
                        : new SROLE_INFO { Name = $"Player {m.RoleId}" },
                    saved is not null
                        ? BuildGlobalPersonalInfo(saved)
                        : new SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO()));
            }
        }

        var roomGameId = MatchGameTypeToRoomGameId(gameType);
        var room = CreatePlayRoom(roomGameId, isNewbieGuide: false, sourceMatchRoomCode: "", participants);
        var matchId = $"match_{room.NumericRoomId}_{PlayerSessionContext.ServerTimeMs()}";
        int totalMembers;
        int aiCount;
        List<ulong> humanRoles;

        lock (room.SyncRoot)
        {
            totalMembers = room.Members.Count;
            aiCount = room.Members.Count(m => m.IsNpc);
            humanRoles = room.Members.Where(m => !m.IsNpc).Select(m => m.RoleId).ToList();
        }

        foreach (var memberRoleId in humanRoles)
        {
            var memberCtx = ResolveSession(memberRoleId, ctx);
            if (memberCtx is not null)
                memberCtx.ActivePlayRoomCode = room.RoomShareCode;

            var successNtf = new SC_MATCH_SUCCESS_NTF
            {
                MatchGameType = gameType,
                MatchId = matchId,
                ApplyId = $"{matchId}_{memberRoleId}",
                RoomId = room.NumericRoomId,
                MemberNum = totalMembers,
                Score = 0,
                ParticipantNum = totalMembers,
                AiNum = aiCount,
                BizData = new SCD_MATCH_RESULT_BIZ_DATA()
            };
            await SendToRoleAsync(memberRoleId, successNtf, ctx, ct);
        }

        await BroadcastEnterPlayRoomNotifyAsync(room, humanRoles, ctx, ct);
    }

    public ValueTask OnQuickMatchCancelAsync(
        PlayerSessionContext ctx,
        CS_QUICK_MATCH_CANCEL req,
        CancellationToken ct)
    {
        _ = req;
        var roleId = ctx.Player.Base.RoleId;
        var removed = RemoveFromQuickMatchQueue(roleId, out var removedEntry);
        var gameType = removed ? removedEntry!.MatchGameType : ctx.ActiveQuickMatchGameType;
        ctx.ActiveQuickMatchGameType = 0;

        return ctx.SendAsync(new SC_QUICK_MATCH_CANCEL_RSP
        {
            MatchGameType = gameType
        }, ct);
    }

    public ValueTask OnMatchQueryStatusAsync(
        PlayerSessionContext ctx,
        CS_MATCH_QUERY_STATUS req,
        CancellationToken ct)
    {
        _ = req;
        var roleId = ctx.Player.Base.RoleId;
        int gameType = 0;
        int waitSec = 0;
        int memberNum = 0;

        lock (_quickMatchLock)
        {
            if (_quickMatchByRole.TryGetValue(roleId, out var entry))
            {
                gameType = entry.MatchGameType;
                waitSec = (int)Math.Max(0, PlayerSessionContext.ServerTimeSec() - entry.JoinTsSec);
                memberNum = _quickMatchQueues.TryGetValue(gameType, out var q) ? q.Count : 0;
            }
            else
            {
                ctx.ActiveQuickMatchGameType = 0;
            }
        }

        return ctx.SendAsync(new SC_MATCH_QUERY_STATUS_RSP
        {
            MatchGameType = gameType,
            WaitSec = waitSec,
            PhaseIndex = 0,
            PhaseWaitMaxSec = 30,
            AllowBotFill = true,
            UnitStage = 0,
            MemberNum = memberNum,
            Score = 0
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 4-6: Room Game Sync, Set Char, Chat
    // -------------------------------------------------------------------------

    public ValueTask OnRoomGameSyncAllAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_ROOM_GAME_SYNC_ALL req,
        CancellationToken ct)
    {
        _ = req;
        return ctx.SendAsync(BuildRoomGameSyncAll(ctx.Player), ct);
    }

    public async Task OnCardGameSetCharAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_ROOM_GAME_CARD_GAME_SET_CHAR req,
        CancellationToken ct)
    {
        var templateId = req.CharTemplateId ?? "";
        ctx.Player.Social.CardGameCharTemplateId = templateId;
        await ctx.SaveAsync(ct);

        await ctx.SendAsync(new SC_MULTIPLAYER_ROOM_GAME_CARD_GAME_SET_CHAR
        {
            Errcode = 0,
            CharTemplateId = templateId
        }, ct);

        await ctx.SendAsync(new SC_MULTIPLAYER_ROOM_GAME_SYNC_GLOBAL_PERSONAL_INFO
        {
            GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player)
        }, ct);
    }

    public async Task OnRoomGameChatAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_ROOM_GAME_CHAT req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
        {
            roomCode = !string.IsNullOrEmpty(ctx.ActivePlayRoomCode)
                ? ctx.ActivePlayRoomCode
                : ctx.ActiveMatchRoomCode;
        }

        var recipients = new List<ulong>();
        if (!string.IsNullOrEmpty(roomCode))
        {
            if (_matchRooms.TryGetValue(roomCode, out var matchRoom))
            {
                lock (matchRoom.SyncRoot)
                    recipients.AddRange(matchRoom.Members.Select(m => m.RoleId));
            }
            else if (_playRooms.TryGetValue(roomCode, out var playRoom))
            {
                lock (playRoom.SyncRoot)
                    recipients.AddRange(playRoom.Members.Where(m => !m.IsNpc).Select(m => m.RoleId));
            }
        }

        if (recipients.Count == 0)
            return;

        var notify = new SC_MULTIPLAYER_ROOM_GAME_CHAT_NOTIFY
        {
            RoomShareCode = roomCode,
            RoomStrId = roomCode,
            SenderRoleId = ctx.Player.Base.RoleId,
            TimestampMs = (long)PlayerSessionContext.ServerTimeMs(),
            ChatData = req.ChatData?.Clone()
        };

        foreach (var targetRoleId in recipients.Distinct())
            await SendToRoleAsync(targetRoleId, notify, ctx, ct);
    }

    // -------------------------------------------------------------------------
    // 7-8: Match Room Operations & State Query
    // -------------------------------------------------------------------------

    public async Task OnMatchRoomOpAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        switch (req.OpType)
        {
            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.New:
                await HandleMatchRoomNewAsync(ctx, req, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.Join:
                await HandleMatchRoomJoinAsync(ctx, req, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.Leave:
                await HandleMatchRoomLeaveAsync(ctx, req, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.Ready:
                await HandleMatchRoomSetReadyAsync(ctx, req, ready: true, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.Unready:
                await HandleMatchRoomSetReadyAsync(ctx, req, ready: false, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.Kick:
                await HandleMatchRoomKickAsync(ctx, req, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.StartMatch:
                await HandleMatchRoomMatchToggleAsync(ctx, req, matching: true, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.StopMatch:
                await HandleMatchRoomMatchToggleAsync(ctx, req, matching: false, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.Reconnect:
                await HandleMatchRoomReconnectAsync(ctx, req, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.StartPlay:
                await HandleMatchRoomStartPlayAsync(ctx, req, ct);
                break;

            case MULTIPLAYER_MATCH_ROOM_OP_TYPE.BizOp:
                await HandleMatchRoomBizOpAsync(ctx, req, ct);
                break;

            default:
                await ctx.SendAsync(BuildMatchRoomOpRsp(
                    req.GameId,
                    req.OpType,
                    ErrorInvalidOp,
                    ResolveRoomCode(req.RoomShareCode, req.RoomStrId)), ct);
                break;
        }
    }

    public ValueTask OnMatchRoomStateReqAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_STATE_REQ req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.MatchRoomShareCode, req.MatchRoomStrId);
        var gameId = req.GameId;

        SCD_MULTIPLAYER_MATCH_ROOM_STATE state;
        if (TryGetMatchRoomState(roomCode, out var found))
        {
            state = found;
            if (_matchRooms.TryGetValue(roomCode, out var room))
                gameId = room.GameId;
        }
        else
        {
            state = new SCD_MULTIPLAYER_MATCH_ROOM_STATE
            {
                RoomShareCode = roomCode,
                RoomStrId = roomCode,
                State = MULTIPLAYER_MATCH_ROOM_STATE.Closed
            };
        }

        return ctx.SendAsync(new SC_MULTIPLAYER_MATCH_ROOM_STATE_NOTIFY
        {
            GameId = gameId,
            MatchRoomShareCode = roomCode,
            MatchRoomStrId = roomCode,
            State = state
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 9-16: Play Room Lifecycle & Gameplay
    // -------------------------------------------------------------------------

    public async Task OnCreatePlayRoomNewbieGuideAsync(
        PlayerSessionContext ctx,
        CS_CREATE_MULTIPLAYER_PLAY_ROOM_NEWBIE_GUIDE req,
        CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(ctx.ActivePlayRoomCode))
        {
            await RemovePlayerFromPlayRoomAsync(
                ctx.ActivePlayRoomCode,
                ctx.Player.Base.RoleId,
                MULTIPLAYER_PLAY_ROOM_LEAVE_REASON.Normal,
                excludeRoleId: ctx.Player.Base.RoleId,
                callerCtx: ctx,
                ct);
        }

        var room = CreatePlayRoom(
            req.GameId,
            isNewbieGuide: true,
            sourceMatchRoomCode: "",
            [
                (
                    ctx.Player.Base.RoleId,
                    ctx.Uid,
                    ctx.SessionGeneration,
                    ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true),
                    BuildGlobalPersonalInfo(ctx.Player)
                )
            ]);

        ctx.ActivePlayRoomCode = room.RoomShareCode;

        await ctx.SendAsync(new SC_CREATE_MULTIPLAYER_PLAY_ROOM_NEWBIE_GUIDE
        {
            GameId = room.GameId,
            Errcode = 0,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode
        }, ct);

        await BroadcastEnterPlayRoomNotifyAsync(room, [ctx.Player.Base.RoleId], ctx, ct);
    }

    public async Task OnStartAllNpcRoomAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM req,
        CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(ctx.ActivePlayRoomCode))
        {
            await RemovePlayerFromPlayRoomAsync(
                ctx.ActivePlayRoomCode,
                ctx.Player.Base.RoleId,
                MULTIPLAYER_PLAY_ROOM_LEAVE_REASON.Normal,
                excludeRoleId: ctx.Player.Base.RoleId,
                callerCtx: ctx,
                ct);
        }

        var room = CreatePlayRoom(
            req.GameId,
            isNewbieGuide: false,
            sourceMatchRoomCode: "",
            [
                (
                    ctx.Player.Base.RoleId,
                    ctx.Uid,
                    ctx.SessionGeneration,
                    ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true),
                    BuildGlobalPersonalInfo(ctx.Player)
                )
            ]);

        ctx.ActivePlayRoomCode = room.RoomShareCode;

        await ctx.SendAsync(new SC_MULTIPLAYER_ROOM_GAME_START_ALL_NPC_ROOM
        {
            GameId = room.GameId,
            Errcode = 0,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode
        }, ct);

        await BroadcastEnterPlayRoomNotifyAsync(room, [ctx.Player.Base.RoleId], ctx, ct);
    }

    public async Task OnEnterPlayRoomAsync(
        PlayerSessionContext ctx,
        CS_ENTER_MULTIPLAYER_PLAY_ROOM req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode) || !_playRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(new SC_ENTER_MULTIPLAYER_PLAY_ROOM
            {
                GameId = req.GameId,
                Errcode = ErrorNotFound,
                RoomShareCode = roomCode,
                RoomStrId = roomCode
            }, ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        int errcode = 0;
        List<ulong> peerRoleIds = [];
        ulong callerMemberId = 0;
        bool addedNewMember = false;

        lock (room.SyncRoot)
        {
            var existing = room.Members.FirstOrDefault(m => !m.IsNpc && m.RoleId == roleId);
            if (existing is null)
            {
                if (room.Status is not (MULTIPLAYER_PLAY_ROOM_STATUS.Creating or MULTIPLAYER_PLAY_ROOM_STATUS.WaitingStart) ||
                    room.Members.Count >= GetMaxSeatCount(room.GameId))
                {
                    errcode = ErrorInvalidState;
                }
                else
                {
                    existing = new PlayRoomMember
                    {
                        MemberId = roleId,
                        RoleId = roleId,
                        Uid = ctx.Uid,
                        SessionGeneration = ctx.SessionGeneration,
                        IsNpc = false,
                        SeatId = room.Members.Count,
                        Status = MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.WaitingJoin,
                        CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true),
                        GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player)
                    };
                    room.Members.Add(existing);
                    callerMemberId = existing.MemberId;
                    addedNewMember = true;
                }
            }
            else
            {
                existing.SessionGeneration = ctx.SessionGeneration;
                existing.CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true);
                existing.GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player);
                if (existing.Status == MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.Offline)
                {
                    existing.Status = room.Status == MULTIPLAYER_PLAY_ROOM_STATUS.Playing
                        ? MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.Playing
                        : MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.WaitingJoin;
                }
                callerMemberId = existing.MemberId;
            }

            if (errcode == 0)
            {
                peerRoleIds = room.Members
                    .Where(m => !m.IsNpc && m.RoleId != roleId)
                    .Select(m => m.RoleId)
                    .ToList();
            }
        }

        if (errcode != 0)
        {
            await ctx.SendAsync(new SC_ENTER_MULTIPLAYER_PLAY_ROOM
            {
                GameId = room.GameId,
                Errcode = errcode,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode
            }, ct);
            return;
        }

        ctx.ActivePlayRoomCode = room.RoomShareCode;

        if (addedNewMember)
            RebuildEngineForRoom(room);

        var (gameInfo, members) = BuildPlayRoomSnapshot(room, viewerMemberId: callerMemberId, seqId: 0, callerCtx: ctx);
        var enterRsp = new SC_ENTER_MULTIPLAYER_PLAY_ROOM
        {
            GameId = room.GameId,
            Errcode = 0,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            GameInfo = gameInfo
        };
        enterRsp.Members.AddRange(members);
        await ctx.SendAsync(enterRsp, ct);

        foreach (var peerRoleId in peerRoleIds)
        {
            var peerSync = BuildPlayRoomInfoSync(room, viewerRoleId: peerRoleId, seqId: 0, callerCtx: ctx);
            var joinedMemberInfo = BuildSinglePlayRoomMemberInfo(room, roleId, includePrivateHand: false, callerCtx: ctx);
            var joinNotify = new SC_MULTIPLAYER_PLAY_ROOM_MEMBER_JOIN_NOTIFY
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Member = joinedMemberInfo,
                FullSyncInfo = peerSync
            };
            await SendToRoleAsync(peerRoleId, joinNotify, ctx, ct);
        }
    }

    public async Task OnPlayRoomReportReadyAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_PLAY_ROOM_REPORT_READY req,
        CancellationToken ct)
    {
        var roomCode = ResolvePlayRoomCodeForSession(ctx, req.RoomShareCode, req.RoomStrId);

        if (string.IsNullOrEmpty(roomCode) || !_playRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = req.GameId,
                Errcode = ErrorNotFound,
                RoomShareCode = roomCode,
                RoomStrId = roomCode
            }, ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        bool shouldStart = false;
        bool memberFound;
        List<ulong> humanRoles;

        lock (room.SyncRoot)
        {
            var member = room.Members.FirstOrDefault(m => !m.IsNpc && m.RoleId == roleId);
            memberFound = member is not null;
            if (member is not null)
            {
                member.IsReady = true;
                member.Status = MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.Playing;
                member.CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true);
                member.GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player);
            }

            humanRoles = room.Members.Where(m => !m.IsNpc).Select(m => m.RoleId).ToList();

            if (memberFound &&
                room.Status is MULTIPLAYER_PLAY_ROOM_STATUS.Creating or MULTIPLAYER_PLAY_ROOM_STATUS.WaitingStart &&
                room.Members.Where(m => !m.IsNpc).All(m => m.IsReady))
            {
                room.Status = MULTIPLAYER_PLAY_ROOM_STATUS.Playing;
                shouldStart = true;
            }
        }

        if (!memberFound)
        {
            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_REPORT_READY
            {
                GameId = room.GameId,
                Errcode = ErrorInvalidState,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode
            }, ct);
            return;
        }

        await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_REPORT_READY
        {
            GameId = room.GameId,
            Errcode = 0,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode
        }, ct);

        foreach (var recipientRoleId in humanRoles)
        {
            var infoUpdate = new SC_MULTIPLAYER_PLAY_ROOM_MEMBER_INFO_UPDATE_NOTIFY
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Member = BuildSinglePlayRoomMemberInfo(room, roleId, includePrivateHand: recipientRoleId == roleId, callerCtx: ctx)
            };
            await SendToRoleAsync(recipientRoleId, infoUpdate, ctx, ct);
        }

        if (!shouldStart)
            return;

        EnsureEngineCreated(room);

        var statusNotify = new SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            State = MULTIPLAYER_PLAY_ROOM_STATUS.Playing
        };
        foreach (var recipientRoleId in humanRoles)
            await SendToRoleAsync(recipientRoleId, statusNotify, ctx, ct);

        DoudizhuGameEngine? ddz;
        BlackjackV1D7GameEngine? bj;
        DemoGameEngine? demo;
        lock (room.SyncRoot)
        {
            ddz = room.Doudizhu;
            bj = room.Blackjack;
            demo = room.Demo;
        }

        if (ddz is not null)
        {
            var startEvents = ddz.Start();
            var npcEvents = ddz.AdvanceNpcTurns();
            await DispatchDoudizhuEventsAsync(room, startEvents, ctx, ct);
            await DispatchDoudizhuEventsAsync(room, npcEvents, ctx, ct);
        }
        else if (bj is not null)
        {
            var startEvents = bj.Start();
            await DispatchBlackjackEventsAsync(room, startEvents, ctx, ct);
        }
        else if (demo is not null)
        {
            var startEvents = demo.Start();
            await DispatchDemoEventsAsync(room, startEvents, ctx, ct);
        }

        await HandleGameFinishedIfNeededAsync(room, ctx, ct);
    }

    public ValueTask OnSetNewbieInfiniteTimeoutAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAY_ROOM_GAME_SET_NEWBIE_INFINITE_TIMEOUT req,
        CancellationToken ct)
    {
        var roomCode = ResolvePlayRoomCodeForSession(ctx, req.RoomShareCode, req.RoomStrId);

        int errcode = ErrorNotFound;
        int gameId = req.GameId;
        if (!string.IsNullOrEmpty(roomCode) && _playRooms.TryGetValue(roomCode, out var room))
        {
            lock (room.SyncRoot)
            {
                room.NewbieInfiniteTimeout = req.SetInfinite;
                gameId = room.GameId;
            }
            errcode = 0;
        }

        return ctx.SendAsync(new SC_MULTIPLAY_ROOM_GAME_SET_NEWBIE_INFINITE_TIMEOUT
        {
            GameId = gameId,
            Errcode = errcode,
            RoomShareCode = roomCode,
            RoomStrId = roomCode,
            SetInfinite = req.SetInfinite
        }, ct);
    }

    public async Task OnLeavePlayRoomAsync(
        PlayerSessionContext ctx,
        CS_LEAVE_MULTIPLAYER_PLAY_ROOM req,
        CancellationToken ct)
    {
        var roomCode = ResolvePlayRoomCodeForSession(ctx, req.RoomShareCode, req.RoomStrId);

        var wasActive = !string.IsNullOrEmpty(roomCode) &&
                        string.Equals(ctx.ActivePlayRoomCode, roomCode, StringComparison.Ordinal);

        int gameId = req.GameId;
        bool existed = false;
        if (!string.IsNullOrEmpty(roomCode) && _playRooms.TryGetValue(roomCode, out var room))
        {
            existed = true;
            gameId = room.GameId;
        }

        if (wasActive)
            ctx.ActivePlayRoomCode = "";

        await ctx.SendAsync(new SC_LEAVE_MULTIPLAYER_PLAY_ROOM
        {
            GameId = gameId,
            Errcode = existed || wasActive ? 0 : ErrorNotFound,
            RoomShareCode = roomCode,
            RoomStrId = roomCode
        }, ct);

        if (existed)
        {
            await RemovePlayerFromPlayRoomAsync(
                roomCode,
                ctx.Player.Base.RoleId,
                MULTIPLAYER_PLAY_ROOM_LEAVE_REASON.Normal,
                excludeRoleId: ctx.Player.Base.RoleId,
                callerCtx: ctx,
                ct);
        }
    }

    public ValueTask OnFullSyncPlayRoomInfoAsync(
        PlayerSessionContext ctx,
        CS_FULL_SYNC_MULTIPLAYER_PLAY_ROOM_INFO req,
        CancellationToken ct)
    {
        var roomCode = ResolvePlayRoomCodeForSession(ctx, req.RoomShareCode, req.RoomStrId);

        if (string.IsNullOrEmpty(roomCode) || !_playRooms.TryGetValue(roomCode, out var room))
        {
            return ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC
            {
                GameId = req.GameId,
                Errcode = ErrorNotFound,
                RoomShareCode = roomCode,
                RoomStrId = roomCode
            }, ct);
        }

        var sync = BuildPlayRoomInfoSync(room, viewerRoleId: ctx.Player.Base.RoleId, seqId: 0, callerCtx: ctx);
        return ctx.SendAsync(sync, ct);
    }

    public async Task OnPlayRoomOpAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_PLAY_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolvePlayRoomCodeForSession(ctx, req.RoomShareCode, req.RoomStrId);

        if (string.IsNullOrEmpty(roomCode) || !_playRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = req.GameId,
                RoomShareCode = roomCode,
                RoomStrId = roomCode,
                Errcode = ErrorNotFound
            }, ct);
            return;
        }

        if (req.BizData?.DataCase == CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA.DataOneofCase.CountdownSyncAck)
        {
            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = req.BizData.SeqId,
                    CountdownSyncAck = req.BizData.CountdownSyncAck.Clone()
                }
            }, ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        ulong memberId;
        DoudizhuGameEngine? ddz;
        BlackjackV1D7GameEngine? bj;
        DemoGameEngine? demo;

        lock (room.SyncRoot)
        {
            var member = room.Members.FirstOrDefault(m => !m.IsNpc && m.RoleId == roleId);
            if (member is null)
            {
                memberId = 0;
                ddz = null;
                bj = null;
                demo = null;
            }
            else
            {
                memberId = member.MemberId;
                ddz = room.Doudizhu;
                bj = room.Blackjack;
                demo = room.Demo;
            }
        }

        if (memberId == 0)
        {
            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = ErrorInvalidState
            }, ct);
            return;
        }

        if (ddz is not null)
        {
            var ddzOp = req.BizData?.Doudizhu;
            if (ddzOp is null)
            {
                await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
                {
                    GameId = room.GameId,
                    RoomShareCode = room.RoomShareCode,
                    RoomStrId = room.RoomShareCode,
                    Errcode = ErrorInvalidOp
                }, ct);
                return;
            }

            var (ack, events) = ddz.HandleOp(memberId, ddzOp);
            var npcEvents = ddz.AdvanceNpcTurns();

            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = room.NextSeqId(),
                    Doudizhu = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        DataType = SCD_DDZ_DATA_TYPE.Ack,
                        Ack = ack
                    }
                }
            }, ct);

            await DispatchDoudizhuEventsAsync(room, events, ctx, ct);
            await DispatchDoudizhuEventsAsync(room, npcEvents, ctx, ct);
        }
        else if (bj is not null)
        {
            var bjOp = req.BizData?.BlackjackV1D7?.OpData;
            if (bjOp is null)
            {
                await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
                {
                    GameId = room.GameId,
                    RoomShareCode = room.RoomShareCode,
                    RoomStrId = room.RoomShareCode,
                    Errcode = ErrorInvalidOp
                }, ct);
                return;
            }

            var (ack, events) = bj.HandleOp(memberId, bjOp);

            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = room.NextSeqId(),
                    BlackjackV1D7 = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7
                    {
                        GlobalState = bj.BuildGlobalState(),
                        OpData = ack
                    }
                }
            }, ct);

            await DispatchBlackjackEventsAsync(room, events, ctx, ct);
        }
        else if (demo is not null)
        {
            var demoOp = req.BizData?.DemoGame;
            if (demoOp is null)
            {
                await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
                {
                    GameId = room.GameId,
                    RoomShareCode = room.RoomShareCode,
                    RoomStrId = room.RoomShareCode,
                    Errcode = ErrorInvalidOp
                }, ct);
                return;
            }

            var events = demo.HandleOp(memberId, demoOp);

            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = room.NextSeqId()
                }
            }, ct);

            await DispatchDemoEventsAsync(room, events, ctx, ct);
        }
        else
        {
            await ctx.SendAsync(new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = ErrorInvalidState
            }, ct);
            return;
        }

        await HandleGameFinishedIfNeededAsync(room, ctx, ct);
    }

    // -------------------------------------------------------------------------
    // Match Room Sub-Handlers
    // -------------------------------------------------------------------------

    private async Task HandleMatchRoomNewAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roleId = ctx.Player.Base.RoleId;
        if (!string.IsNullOrEmpty(ctx.ActiveMatchRoomCode))
        {
            await RemovePlayerFromMatchRoomAsync(
                ctx.ActiveMatchRoomCode,
                roleId,
                MULTIPLAYER_MATCH_ROOM_LEAVE_REASON.Normal,
                SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Leave,
                excludeRoleId: roleId,
                callerCtx: ctx,
                ct);
        }

        var numericId = Interlocked.Increment(ref _nextRoomNumericId);
        var shareCode = $"M{numericId}";
        var showCode = (numericId % 1_000_000).ToString("D6");
        var gameId = req.GameId > 0 ? req.GameId : GameIdBlackjack;

        var room = new MatchRoomState
        {
            NumericRoomId = numericId,
            RoomShareCode = shareCode,
            RoomShowCode = showCode,
            GameId = gameId,
            HostRoleId = roleId,
            Status = MULTIPLAYER_MATCH_ROOM_STATE.Joinable,
            LastUpdateReason = SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Default
        };

        var member = new MatchRoomMember
        {
            RoleId = roleId,
            Uid = ctx.Uid,
            SessionGeneration = ctx.SessionGeneration,
            IsHost = true,
            ReadyState = MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Ready,
            CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true),
            GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player)
        };
        room.Members.Add(member);

        _matchRooms[shareCode] = room;
        ctx.ActiveMatchRoomCode = shareCode;

        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);
        await SendMatchRoomFullSyncAsync(room, roleId, ctx, ct);
    }

    private async Task HandleMatchRoomJoinAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        if (!string.IsNullOrEmpty(ctx.ActiveMatchRoomCode) &&
            !string.Equals(ctx.ActiveMatchRoomCode, room.RoomShareCode, StringComparison.Ordinal))
        {
            await RemovePlayerFromMatchRoomAsync(
                ctx.ActiveMatchRoomCode,
                roleId,
                MULTIPLAYER_MATCH_ROOM_LEAVE_REASON.Normal,
                SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Leave,
                excludeRoleId: roleId,
                callerCtx: ctx,
                ct);
        }

        int errcode = 0;
        bool added = false;
        SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_INFO? joinedProto = null;
        SCD_MULTIPLAYER_MATCH_ROOM_STATE? stateProto = null;
        List<ulong> peerRoleIds = [];

        lock (room.SyncRoot)
        {
            if (room.Status is MULTIPLAYER_MATCH_ROOM_STATE.Closed or MULTIPLAYER_MATCH_ROOM_STATE.InGame)
            {
                errcode = ErrorInvalidState;
            }
            else
            {
                var existing = room.Members.FirstOrDefault(m => m.RoleId == roleId);
                if (existing is not null)
                {
                    existing.SessionGeneration = ctx.SessionGeneration;
                    existing.CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true);
                    existing.GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player);
                }
                else if (room.Members.Count >= GetMaxSeatCount(room.GameId))
                {
                    errcode = ErrorRoomFull;
                }
                else
                {
                    var member = new MatchRoomMember
                    {
                        RoleId = roleId,
                        Uid = ctx.Uid,
                        SessionGeneration = ctx.SessionGeneration,
                        IsHost = false,
                        ReadyState = MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Unready,
                        CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true),
                        GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player)
                    };
                    peerRoleIds = room.Members.Select(m => m.RoleId).ToList();
                    room.Members.Add(member);
                    room.Status = room.Members.Count >= GetMaxSeatCount(room.GameId)
                        ? MULTIPLAYER_MATCH_ROOM_STATE.Full
                        : MULTIPLAYER_MATCH_ROOM_STATE.Joinable;
                    room.LastUpdateReason = SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Join;
                    joinedProto = BuildMatchRoomPlayerInfo(room.GameId, member);
                    stateProto = BuildMatchRoomStateProtoUnlocked(room);
                    added = true;
                }
            }
        }

        if (errcode != 0)
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, errcode, room.RoomShareCode), ct);
            return;
        }

        ctx.ActiveMatchRoomCode = room.RoomShareCode;
        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);
        await SendMatchRoomFullSyncAsync(room, roleId, ctx, ct);

        if (added && joinedProto is not null && stateProto is not null)
        {
            var joinNotify = new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                PlayerJoin = joinedProto
            };
            var statusNotify = new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                RoomStatusChange = stateProto
            };

            foreach (var peerRoleId in peerRoleIds)
            {
                await SendToRoleAsync(peerRoleId, joinNotify, ctx, ct);
                await SendToRoleAsync(peerRoleId, statusNotify, ctx, ct);
            }
        }
    }

    private async Task HandleMatchRoomLeaveAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        int gameId = req.GameId;
        bool existed = false;
        if (!string.IsNullOrEmpty(roomCode) && _matchRooms.TryGetValue(roomCode, out var room))
        {
            existed = true;
            gameId = room.GameId;
        }

        if (string.Equals(ctx.ActiveMatchRoomCode, roomCode, StringComparison.Ordinal))
            ctx.ActiveMatchRoomCode = "";

        await ctx.SendAsync(BuildMatchRoomOpRsp(gameId, req.OpType, existed ? 0 : ErrorNotFound, roomCode), ct);

        if (existed)
        {
            await RemovePlayerFromMatchRoomAsync(
                roomCode,
                ctx.Player.Base.RoleId,
                MULTIPLAYER_MATCH_ROOM_LEAVE_REASON.Normal,
                SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Leave,
                excludeRoleId: ctx.Player.Base.RoleId,
                callerCtx: ctx,
                ct);
        }
    }

    private async Task HandleMatchRoomSetReadyAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        bool ready,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_INFO? changedProto = null;
        List<ulong> recipients = [];

        lock (room.SyncRoot)
        {
            var member = room.Members.FirstOrDefault(m => m.RoleId == roleId);
            if (member is not null)
            {
                member.ReadyState = ready
                    ? MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Ready
                    : MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Unready;
                member.CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true);
                member.GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player);
                changedProto = BuildMatchRoomPlayerInfo(room.GameId, member);
                recipients = room.Members.Select(m => m.RoleId).ToList();
            }
        }

        if (changedProto is null)
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, ErrorInvalidState, room.RoomShareCode), ct);
            return;
        }

        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);

        var notify = new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            PlayerStateChange = changedProto
        };
        foreach (var recipientRoleId in recipients)
            await SendToRoleAsync(recipientRoleId, notify, ctx, ct);
    }

    private async Task HandleMatchRoomKickAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);
            return;
        }

        var callerRoleId = ctx.Player.Base.RoleId;
        var targetRoleId = req.OpData?.KickTargetRoleId ?? 0UL;
        int errcode = 0;

        lock (room.SyncRoot)
        {
            if (room.HostRoleId != callerRoleId)
                errcode = ErrorNotHost;
            else if (targetRoleId == 0 || targetRoleId == callerRoleId || room.Members.All(m => m.RoleId != targetRoleId))
                errcode = ErrorInvalidOp;
        }

        if (errcode != 0)
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, errcode, room.RoomShareCode), ct);
            return;
        }

        if (_sessions.TryGetByRoleId(targetRoleId, out var targetCtx) &&
            targetCtx is not null &&
            string.Equals(targetCtx.ActiveMatchRoomCode, room.RoomShareCode, StringComparison.Ordinal))
        {
            targetCtx.ActiveMatchRoomCode = "";
        }

        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);

        await RemovePlayerFromMatchRoomAsync(
            room.RoomShareCode,
            targetRoleId,
            MULTIPLAYER_MATCH_ROOM_LEAVE_REASON.Kick,
            SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.Kick,
            excludeRoleId: 0,
            callerCtx: ctx,
            ct);
    }

    private async Task HandleMatchRoomMatchToggleAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        bool matching,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);
            return;
        }

        SCD_MULTIPLAYER_MATCH_ROOM_STATE stateProto;
        List<SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_INFO> playerUpdates = [];
        List<ulong> recipients;

        lock (room.SyncRoot)
        {
            if (room.Members.All(m => m.RoleId != ctx.Player.Base.RoleId))
            {
                stateProto = new SCD_MULTIPLAYER_MATCH_ROOM_STATE();
                recipients = [];
            }
            else
            {
                room.Status = matching
                    ? MULTIPLAYER_MATCH_ROOM_STATE.Matching
                    : (room.Members.Count >= GetMaxSeatCount(room.GameId)
                        ? MULTIPLAYER_MATCH_ROOM_STATE.Full
                        : MULTIPLAYER_MATCH_ROOM_STATE.Joinable);
                room.LastUpdateReason = matching
                    ? SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.BeginMatch
                    : SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON.StopMatch;

                foreach (var m in room.Members)
                {
                    m.ReadyState = matching
                        ? MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Matching
                        : (m.IsHost
                            ? MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Ready
                            : MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.Unready);
                    playerUpdates.Add(BuildMatchRoomPlayerInfo(room.GameId, m));
                }

                stateProto = BuildMatchRoomStateProtoUnlocked(room);
                recipients = room.Members.Select(m => m.RoleId).ToList();
            }
        }

        if (recipients.Count == 0)
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, ErrorInvalidState, room.RoomShareCode), ct);
            return;
        }

        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);

        var statusNotify = new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            RoomStatusChange = stateProto
        };
        foreach (var recipientRoleId in recipients)
        {
            await SendToRoleAsync(recipientRoleId, statusNotify, ctx, ct);
            foreach (var p in playerUpdates)
            {
                await SendToRoleAsync(recipientRoleId, new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
                {
                    GameId = room.GameId,
                    RoomShareCode = room.RoomShareCode,
                    RoomStrId = room.RoomShareCode,
                    PlayerStateChange = p
                }, ctx, ct);
            }
        }
    }

    private async Task HandleMatchRoomReconnectAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        bool isMember;
        lock (room.SyncRoot)
        {
            var member = room.Members.FirstOrDefault(m => m.RoleId == roleId);
            isMember = member is not null;
            if (member is not null)
            {
                member.CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(ctx.Player, _assets, isOnline: true);
                member.GlobalPersonalInfo = BuildGlobalPersonalInfo(ctx.Player);
            }
        }

        if (!isMember)
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, ErrorInvalidState, room.RoomShareCode), ct);
            return;
        }

        ctx.ActiveMatchRoomCode = room.RoomShareCode;
        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);
        await SendMatchRoomFullSyncAsync(room, roleId, ctx, ct);
    }

    private async Task HandleMatchRoomStartPlayAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);
            return;
        }

        var roleId = ctx.Player.Base.RoleId;
        List<(ulong RoleId, string Uid, long SessionGeneration, SROLE_INFO RoleInfo, SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO PersonalInfo)> humans;
        SCD_MULTIPLAYER_MATCH_ROOM_STATE stateProto;
        int errcode = 0;

        lock (room.SyncRoot)
        {
            if (room.HostRoleId != roleId)
            {
                errcode = ErrorNotHost;
                humans = [];
                stateProto = new SCD_MULTIPLAYER_MATCH_ROOM_STATE();
            }
            else if (room.Members.Count == 0 || room.Status == MULTIPLAYER_MATCH_ROOM_STATE.Closed)
            {
                errcode = ErrorInvalidState;
                humans = [];
                stateProto = new SCD_MULTIPLAYER_MATCH_ROOM_STATE();
            }
            else
            {
                room.Status = MULTIPLAYER_MATCH_ROOM_STATE.InGame;
                foreach (var m in room.Members)
                {
                    m.ReadyState = MULTIPLAYER_MATCH_ROOM_PLAYER_READY_STATE.InGame;
                    var live = ResolveSession(m.RoleId, ctx);
                    if (live is not null)
                    {
                        m.SessionGeneration = live.SessionGeneration;
                        m.CachedRoleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(live.Player, _assets, isOnline: true);
                        m.GlobalPersonalInfo = BuildGlobalPersonalInfo(live.Player);
                    }
                }

                humans = room.Members
                    .Select(m => (m.RoleId, m.Uid, m.SessionGeneration, m.CachedRoleInfo.Clone(), m.GlobalPersonalInfo.Clone()))
                    .ToList();
                stateProto = BuildMatchRoomStateProtoUnlocked(room);
            }
        }

        if (errcode != 0)
        {
            await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, errcode, room.RoomShareCode), ct);
            return;
        }

        var playRoom = CreatePlayRoom(
            room.GameId,
            isNewbieGuide: false,
            sourceMatchRoomCode: room.RoomShareCode,
            humans);

        var humanRoleIds = humans.Select(h => h.RoleId).ToList();
        foreach (var memberRoleId in humanRoleIds)
        {
            var memberCtx = ResolveSession(memberRoleId, ctx);
            if (memberCtx is not null)
            {
                memberCtx.ActiveMatchRoomCode = "";
                memberCtx.ActivePlayRoomCode = playRoom.RoomShareCode;
            }
        }

        await ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);

        var statusNotify = new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            RoomStatusChange = stateProto
        };
        foreach (var memberRoleId in humanRoleIds)
            await SendToRoleAsync(memberRoleId, statusNotify, ctx, ct);

        await BroadcastEnterPlayRoomNotifyAsync(playRoom, humanRoleIds, ctx, ct);
    }

    private ValueTask HandleMatchRoomBizOpAsync(
        PlayerSessionContext ctx,
        CS_MULTIPLAYER_MATCH_ROOM_OP req,
        CancellationToken ct)
    {
        var roomCode = ResolveRoomCode(req.RoomShareCode, req.RoomStrId);
        if (string.IsNullOrEmpty(roomCode))
            roomCode = ctx.ActiveMatchRoomCode;

        if (string.IsNullOrEmpty(roomCode) || !_matchRooms.TryGetValue(roomCode, out var room))
            return ctx.SendAsync(BuildMatchRoomOpRsp(req.GameId, req.OpType, ErrorNotFound, roomCode), ct);

        return ctx.SendAsync(BuildMatchRoomOpRsp(room.GameId, req.OpType, 0, room.RoomShareCode), ct);
    }

    // -------------------------------------------------------------------------
    // Room Creation, Cleanup & Event Dispatch Helpers
    // -------------------------------------------------------------------------

    private PlayRoomState CreatePlayRoom(
        int gameId,
        bool isNewbieGuide,
        string sourceMatchRoomCode,
        IReadOnlyList<(ulong RoleId, string Uid, long SessionGeneration, SROLE_INFO RoleInfo, SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO PersonalInfo)> humans)
    {
        var numericId = Interlocked.Increment(ref _nextRoomNumericId);
        var shareCode = $"P{numericId}";
        var showCode = (numericId % 1_000_000).ToString("D6");

        var room = new PlayRoomState
        {
            NumericRoomId = numericId,
            RoomShareCode = shareCode,
            RoomShowCode = showCode,
            GameId = gameId,
            IsNewbieGuide = isNewbieGuide,
            SourceMatchRoomCode = sourceMatchRoomCode,
            Status = MULTIPLAYER_PLAY_ROOM_STATUS.WaitingStart
        };

        var usedIds = new HashSet<ulong>();
        var maxSeats = GetMaxSeatCount(gameId);

        foreach (var h in humans.Take(maxSeats))
        {
            room.Members.Add(new PlayRoomMember
            {
                MemberId = h.RoleId,
                RoleId = h.RoleId,
                Uid = h.Uid,
                SessionGeneration = h.SessionGeneration,
                IsNpc = false,
                SeatId = room.Members.Count,
                Status = MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.WaitingJoin,
                CachedRoleInfo = h.RoleInfo.Clone(),
                GlobalPersonalInfo = h.PersonalInfo.Clone()
            });
            usedIds.Add(h.RoleId);
        }

        var minSeats = GetMinSeatCount(gameId);
        ulong nextNpcId = GetNpcMemberIdBase(gameId);
        int npcIndex = 1;
        while (room.Members.Count < minSeats)
        {
            while (usedIds.Contains(nextNpcId))
                nextNpcId++;

            var seatId = room.Members.Count;
            room.Members.Add(new PlayRoomMember
            {
                MemberId = nextNpcId,
                RoleId = nextNpcId,
                Uid = "",
                IsNpc = true,
                SeatId = seatId,
                NpcTemplateId = $"npc_cardgame_{npcIndex}",
                IsReady = true,
                Status = MULTIPLAYER_PLAY_ROOM_MEMBER_STATUS.Playing,
                CachedRoleInfo = new SROLE_INFO { Name = $"NPC {npcIndex}" },
                GlobalPersonalInfo = new SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO()
            });
            usedIds.Add(nextNpcId);
            nextNpcId++;
            npcIndex++;
        }

        EnsureEngineCreated(room);
        _playRooms[shareCode] = room;
        return room;
    }

    private void EnsureEngineCreated(PlayRoomState room)
    {
        lock (room.SyncRoot)
        {
            if (room.Doudizhu is not null || room.Blackjack is not null || room.Demo is not null)
                return;

            var seats = room.Members
                .OrderBy(m => m.SeatId)
                .Select(m => new RoomEngineSeat(m.MemberId, m.RoleId, m.IsNpc, m.SeatId))
                .ToList();

            if (room.GameId == GameIdDoudizhu)
                room.Doudizhu = new DoudizhuGameEngine(seats);
            else if (room.GameId == GameIdBlackjack)
                room.Blackjack = new BlackjackV1D7GameEngine(seats, _assets);
            else
                room.Demo = new DemoGameEngine(seats);
        }
    }

    private void RebuildEngineForRoom(PlayRoomState room)
    {
        lock (room.SyncRoot)
        {
            if (room.Status is not (MULTIPLAYER_PLAY_ROOM_STATUS.Creating or MULTIPLAYER_PLAY_ROOM_STATUS.WaitingStart))
                return;

            var seats = room.Members
                .OrderBy(m => m.SeatId)
                .Select(m => new RoomEngineSeat(m.MemberId, m.RoleId, m.IsNpc, m.SeatId))
                .ToList();

            room.Doudizhu = null;
            room.Blackjack = null;
            room.Demo = null;

            if (room.GameId == GameIdDoudizhu)
                room.Doudizhu = new DoudizhuGameEngine(seats);
            else if (room.GameId == GameIdBlackjack)
                room.Blackjack = new BlackjackV1D7GameEngine(seats, _assets);
            else
                room.Demo = new DemoGameEngine(seats);
        }
    }

    private async Task RemovePlayerFromMatchRoomAsync(
        string roomCode,
        ulong roleId,
        MULTIPLAYER_MATCH_ROOM_LEAVE_REASON leaveReason,
        SCD_MULTIPLAYER_MATCH_ROOM_STATE_UPDATE_REASON updateReason,
        ulong excludeRoleId,
        PlayerSessionContext? callerCtx,
        CancellationToken ct,
        long expectedGeneration = 0)
    {
        if (!_matchRooms.TryGetValue(roomCode, out var room))
            return;

        bool removed = false;
        bool shouldDelete = false;
        List<ulong> notifyRoles = [];
        SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_INFO? newHostProto = null;
        SCD_MULTIPLAYER_MATCH_ROOM_STATE? stateProto = null;

        lock (room.SyncRoot)
        {
            var idx = room.Members.FindIndex(m => m.RoleId == roleId);
            if (idx < 0)
                return;

            var departing = room.Members[idx];
            if (expectedGeneration > 0 && departing.SessionGeneration != 0 && departing.SessionGeneration != expectedGeneration)
                return;
            room.Members.RemoveAt(idx);
            removed = true;

            if (room.Members.Count == 0)
            {
                room.Status = MULTIPLAYER_MATCH_ROOM_STATE.Closed;
                shouldDelete = true;
            }
            else
            {
                if (departing.IsHost || room.HostRoleId == roleId)
                {
                    var nextHost = room.Members[0];
                    nextHost.IsHost = true;
                    room.HostRoleId = nextHost.RoleId;
                    newHostProto = BuildMatchRoomPlayerInfo(room.GameId, nextHost);
                }

                if (room.Status == MULTIPLAYER_MATCH_ROOM_STATE.Full)
                    room.Status = MULTIPLAYER_MATCH_ROOM_STATE.Joinable;

                room.LastUpdateReason = updateReason;
                stateProto = BuildMatchRoomStateProtoUnlocked(room);
                notifyRoles = room.Members.Select(m => m.RoleId).ToList();
            }
        }

        if (!removed)
            return;

        if (shouldDelete)
            _matchRooms.TryRemove(roomCode, out _);

        if (leaveReason == MULTIPLAYER_MATCH_ROOM_LEAVE_REASON.Kick && roleId != excludeRoleId)
            notifyRoles.Add(roleId);

        if (notifyRoles.Count == 0)
            return;

        var leaveNotify = new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            PlayerLeave = new SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_LEAVE
            {
                RoleId = roleId,
                Reason = leaveReason
            }
        };

        foreach (var targetRoleId in notifyRoles.Distinct())
        {
            if (targetRoleId == excludeRoleId)
                continue;

            await SendToRoleAsync(targetRoleId, leaveNotify, callerCtx, ct);

            if (targetRoleId != roleId)
            {
                if (newHostProto is not null)
                {
                    await SendToRoleAsync(targetRoleId, new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
                    {
                        GameId = room.GameId,
                        RoomShareCode = room.RoomShareCode,
                        RoomStrId = room.RoomShareCode,
                        PlayerStateChange = newHostProto
                    }, callerCtx, ct);
                }

                if (stateProto is not null)
                {
                    await SendToRoleAsync(targetRoleId, new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
                    {
                        GameId = room.GameId,
                        RoomShareCode = room.RoomShareCode,
                        RoomStrId = room.RoomShareCode,
                        RoomStatusChange = stateProto
                    }, callerCtx, ct);
                }
            }
        }
    }

    private async Task RemovePlayerFromPlayRoomAsync(
        string roomCode,
        ulong roleId,
        MULTIPLAYER_PLAY_ROOM_LEAVE_REASON reason,
        ulong excludeRoleId,
        PlayerSessionContext? callerCtx,
        CancellationToken ct,
        long expectedGeneration = 0)
    {
        if (!_playRooms.TryGetValue(roomCode, out var room))
            return;

        bool removed = false;
        bool shouldDelete = false;
        List<ulong> remainingHumans = [];
        string sourceMatchCode = "";
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> ddzNpcEvents = [];
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> bjNpcEvents = [];
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>> demoNpcEvents = [];

        lock (room.SyncRoot)
        {
            var idx = room.Members.FindIndex(m => !m.IsNpc && m.RoleId == roleId);
            if (idx < 0)
                return;

            var departing = room.Members[idx];
            if (expectedGeneration > 0 && departing.SessionGeneration != 0 && departing.SessionGeneration != expectedGeneration)
                return;

            room.Members.RemoveAt(idx);
            removed = true;
            remainingHumans = room.Members.Where(m => !m.IsNpc).Select(m => m.RoleId).ToList();
            if (remainingHumans.Count == 0)
            {
                room.Status = MULTIPLAYER_PLAY_ROOM_STATUS.Closing;
                shouldDelete = true;
                sourceMatchCode = room.SourceMatchRoomCode;
            }
            else
            {
                if (room.Doudizhu is not null && room.Doudizhu.ConvertSeatToNpc(roleId))
                    ddzNpcEvents = room.Doudizhu.AdvanceNpcTurns();
                if (room.Blackjack is not null)
                    bjNpcEvents = room.Blackjack.ConvertSeatToNpc(roleId);
                if (room.Demo is not null && room.Demo.ConvertSeatToNpc(roleId))
                    demoNpcEvents = room.Demo.AdvanceNpcTurns();
            }
        }

        if (!removed)
            return;

        if (shouldDelete)
        {
            _playRooms.TryRemove(roomCode, out _);
            if (!string.IsNullOrEmpty(sourceMatchCode) &&
                _matchRooms.TryGetValue(sourceMatchCode, out var matchRoom))
            {
                bool closeMatch = false;
                lock (matchRoom.SyncRoot)
                {
                    if (matchRoom.Status == MULTIPLAYER_MATCH_ROOM_STATE.InGame)
                    {
                        matchRoom.Status = MULTIPLAYER_MATCH_ROOM_STATE.Closed;
                        closeMatch = true;
                    }
                }
                if (closeMatch)
                    _matchRooms.TryRemove(sourceMatchCode, out _);
            }
        }

        var leaveNotify = new SC_MULTIPLAYER_PLAY_ROOM_MEMBER_LEAVE_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            RoleId = roleId,
            Reason = reason
        };

        foreach (var peerRoleId in remainingHumans)
        {
            if (peerRoleId == excludeRoleId)
                continue;
            await SendToRoleAsync(peerRoleId, leaveNotify, callerCtx, ct);
        }

        if (!shouldDelete)
        {
            if (ddzNpcEvents.Count > 0)
                await DispatchDoudizhuEventsAsync(room, ddzNpcEvents, callerCtx, ct);
            if (bjNpcEvents.Count > 0)
                await DispatchBlackjackEventsAsync(room, bjNpcEvents, callerCtx, ct);
            if (demoNpcEvents.Count > 0)
                await DispatchDemoEventsAsync(room, demoNpcEvents, callerCtx, ct);
            await HandleGameFinishedIfNeededAsync(room, callerCtx, ct);
        }
    }

    private async Task BroadcastEnterPlayRoomNotifyAsync(
        PlayRoomState room,
        IReadOnlyList<ulong> humanRoles,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        List<SCD_MULTIPLAYER_ROOM_MEMBER_BRIEF_INFO> briefs;
        lock (room.SyncRoot)
        {
            briefs = room.Members
                .OrderBy(m => m.SeatId)
                .Select(m => BuildMemberBriefInfo(m, callerCtx))
                .ToList();
        }

        foreach (var roleId in humanRoles)
        {
            var notify = new SC_ENTER_MULTIPLAYER_PLAY_ROOM_NOTIFY
            {
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                GameId = room.GameId,
                InitBizData = BuildFullSyncBizData(room, roleId, seqId: 0),
                IsNewbieGuide = room.IsNewbieGuide
            };
            notify.RoomPlayerBriefInfos.AddRange(briefs.Select(b => b.Clone()));
            await SendToRoleAsync(roleId, notify, callerCtx, ct);
        }
    }

    private async Task DispatchDoudizhuEventsAsync(
        PlayRoomState room,
        IReadOnlyList<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> events,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        foreach (var evt in events)
        {
            var msg = new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = room.NextSeqId(),
                    Doudizhu = evt.Payload.Clone()
                }
            };
            await RouteRoomEventAsync(room, evt.TargetMemberId, msg, callerCtx, ct);
        }
    }

    private async Task DispatchBlackjackEventsAsync(
        PlayRoomState room,
        IReadOnlyList<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        foreach (var evt in events)
        {
            var msg = new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = room.NextSeqId(),
                    BlackjackV1D7 = evt.Payload.Clone()
                }
            };
            await RouteRoomEventAsync(room, evt.TargetMemberId, msg, callerCtx, ct);
        }
    }

    private async Task DispatchDemoEventsAsync(
        PlayRoomState room,
        IReadOnlyList<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>> events,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        foreach (var evt in events)
        {
            var msg = new SC_MULTIPLAYER_PLAY_ROOM_OP
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                Errcode = 0,
                BizData = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
                {
                    GameId = room.GameId,
                    SeqId = room.NextSeqId(),
                    DemoGame = evt.Payload.Clone()
                }
            };
            await RouteRoomEventAsync(room, evt.TargetMemberId, msg, callerCtx, ct);
        }
    }

    private async Task RouteRoomEventAsync(
        PlayRoomState room,
        ulong? targetMemberId,
        SC_MULTIPLAYER_PLAY_ROOM_OP message,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        List<ulong> recipients;
        lock (room.SyncRoot)
        {
            if (targetMemberId is { } target)
            {
                var seat = room.Members.FirstOrDefault(m => !m.IsNpc && m.MemberId == target);
                if (seat is null)
                    return;
                recipients = [seat.RoleId];
            }
            else
            {
                recipients = room.Members.Where(m => !m.IsNpc).Select(m => m.RoleId).ToList();
            }
        }

        foreach (var roleId in recipients)
            await SendToRoleAsync(roleId, message, callerCtx, ct);
    }

    private async Task HandleGameFinishedIfNeededAsync(
        PlayRoomState room,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        bool finished;
        List<(ulong RoleId, string Uid)> pendingParticipants;
        bool firstFinishTransition;

        lock (room.SyncRoot)
        {
            finished = (room.Doudizhu?.IsFinished ?? false) ||
                       (room.Blackjack?.IsFinished ?? false) ||
                       (room.Demo?.IsFinished ?? false);

            if (!finished)
                return;

            firstFinishTransition = room.Status != MULTIPLAYER_PLAY_ROOM_STATUS.Finished;
            room.Status = MULTIPLAYER_PLAY_ROOM_STATUS.Finished;
            pendingParticipants = room.Members
                .Where(m => !m.IsNpc && !room.RewardedRoleIds.Contains(m.RoleId) && room.InFlightRewardRoleIds.Add(m.RoleId))
                .Select(m => (m.RoleId, m.Uid))
                .ToList();
            if (pendingParticipants.Count == 0)
            {
                if (room.Members.Where(m => !m.IsNpc).All(m => room.RewardedRoleIds.Contains(m.RoleId)))
                    room.RewardsGranted = true;
                return;
            }
        }

        if (firstFinishTransition)
        {
            var statusNotify = new SC_MULTIPLAYER_PLAY_ROOM_STATUS_CHANGE_NOTIFY
            {
                GameId = room.GameId,
                RoomShareCode = room.RoomShareCode,
                RoomStrId = room.RoomShareCode,
                State = MULTIPLAYER_PLAY_ROOM_STATUS.Finished
            };

            foreach (var (roleId, _) in pendingParticipants)
                await SendToRoleAsync(roleId, statusNotify, callerCtx, ct);
        }

        var allSucceeded = true;
        foreach (var (roleId, uid) in pendingParticipants)
        {
            var rewarded = false;
            var alreadySettled = false;
            PlayerSessionContext? pushLiveCtx = null;
            long goldBalance = 0;
            long tokenBalance = 0;
            SCD_MULTIPLAYER_ROOM_GAME_INFO? singleGameInfo = null;

            try
            {
                await _sessions.RunWithPlayerLockAsync(uid, async () =>
                {
                    var liveCtx = ResolveSession(roleId, callerCtx);
                    if (liveCtx?.IsSuperseded == true)
                        liveCtx = null;

                    if (liveCtx is not null)
                    {
                        var player = liveCtx.Player;
                        player.Social ??= new PlayerSocialData();
                        player.Social.SettledMultiplayerRoomIds ??= [];
                        if (player.Social.SettledMultiplayerRoomIds.Contains(room.SettlementId))
                        {
                            rewarded = true;
                            alreadySettled = true;
                            return;
                        }

                        var hadGold = player.Wallet.TryGetValue(RewardCardGameGoldItemId, out var prevGold);
                        var hadToken = player.Wallet.TryGetValue(RewardCardGameTokenItemId, out var prevToken);
                        var addedNewbieGuide = false;
                        var hadBitBucket = player.Bitset.ContainsKey(BitsetRoomGameDoneNewbieGuide);
                        var addedBit = false;
                        var prevSettledCount = player.Social.SettledMultiplayerRoomIds.Count;
                        var prevSettledCopy = new List<string>(player.Social.SettledMultiplayerRoomIds);

                        try
                        {
                            if (room.IsNewbieGuide)
                            {
                                player.Social.NewbieGuideDoneGameIds ??= [];
                                if (!player.Social.NewbieGuideDoneGameIds.Contains(room.GameId))
                                {
                                    player.Social.NewbieGuideDoneGameIds.Add(room.GameId);
                                    addedNewbieGuide = true;
                                }

                                if (!player.Bitset.TryGetValue(BitsetRoomGameDoneNewbieGuide, out var existingBits) ||
                                    !existingBits.Contains(room.GameId))
                                {
                                    AddBit(player.Bitset, BitsetRoomGameDoneNewbieGuide, room.GameId);
                                    addedBit = true;
                                }
                            }

                            await _inventory.GrantItemOrCurrencyAsync(
                                player, liveCtx: null, _assets, RewardCardGameGoldItemId, RewardCardGameGoldCount, ct);
                            await _inventory.GrantItemOrCurrencyAsync(
                                player, liveCtx: null, _assets, RewardCardGameTokenItemId, RewardCardGameTokenCount, ct);

                            player.Social.SettledMultiplayerRoomIds.Add(room.SettlementId);
                            if (player.Social.SettledMultiplayerRoomIds.Count > MaxSettledMultiplayerRoomIds)
                            {
                                player.Social.SettledMultiplayerRoomIds.RemoveRange(
                                    0,
                                    player.Social.SettledMultiplayerRoomIds.Count - MaxSettledMultiplayerRoomIds);
                            }

                            await liveCtx.SaveAsync(ct);

                            rewarded = true;
                            pushLiveCtx = liveCtx;
                            goldBalance = _inventory.GetMoney(player, RewardCardGameGoldItemId);
                            tokenBalance = _inventory.GetMoney(player, RewardCardGameTokenItemId);
                            if (room.IsNewbieGuide)
                                singleGameInfo = BuildSingleRoomGameInfo(player, room.GameId);
                        }
                        catch
                        {
                            // Roll back all in-memory reward mutations so retries cannot double-grant.
                            if (hadGold)
                                player.Wallet[RewardCardGameGoldItemId] = prevGold;
                            else
                                player.Wallet.Remove(RewardCardGameGoldItemId);

                            if (hadToken)
                                player.Wallet[RewardCardGameTokenItemId] = prevToken;
                            else
                                player.Wallet.Remove(RewardCardGameTokenItemId);

                            if (addedNewbieGuide)
                                player.Social.NewbieGuideDoneGameIds?.Remove(room.GameId);

                            if (addedBit && player.Bitset.TryGetValue(BitsetRoomGameDoneNewbieGuide, out var bits))
                            {
                                bits.Remove(room.GameId);
                                if (!hadBitBucket && bits.Count == 0)
                                    player.Bitset.Remove(BitsetRoomGameDoneNewbieGuide);
                            }

                            player.Social.SettledMultiplayerRoomIds = prevSettledCopy;
                            _ = prevSettledCount;
                            throw;
                        }
                    }
                    else
                    {
                        var foundOffline = false;
                        await _store.MutatePlayerAsync(
                            uid,
                            _assets,
                            livePlayer: null,
                            async player =>
                            {
                                foundOffline = true;
                                player.Social ??= new PlayerSocialData();
                                player.Social.SettledMultiplayerRoomIds ??= [];
                                if (player.Social.SettledMultiplayerRoomIds.Contains(room.SettlementId))
                                {
                                    rewarded = true;
                                    alreadySettled = true;
                                    return false;
                                }

                                if (room.IsNewbieGuide)
                                {
                                    player.Social.NewbieGuideDoneGameIds ??= [];
                                    if (!player.Social.NewbieGuideDoneGameIds.Contains(room.GameId))
                                        player.Social.NewbieGuideDoneGameIds.Add(room.GameId);

                                    AddBit(player.Bitset, BitsetRoomGameDoneNewbieGuide, room.GameId);
                                }

                                await _inventory.GrantItemOrCurrencyAsync(
                                    player, liveCtx: null, _assets, RewardCardGameGoldItemId, RewardCardGameGoldCount, ct);
                                await _inventory.GrantItemOrCurrencyAsync(
                                    player, liveCtx: null, _assets, RewardCardGameTokenItemId, RewardCardGameTokenCount, ct);

                                player.Social.SettledMultiplayerRoomIds.Add(room.SettlementId);
                                if (player.Social.SettledMultiplayerRoomIds.Count > MaxSettledMultiplayerRoomIds)
                                {
                                    player.Social.SettledMultiplayerRoomIds.RemoveRange(
                                        0,
                                        player.Social.SettledMultiplayerRoomIds.Count - MaxSettledMultiplayerRoomIds);
                                }

                                return true;
                            },
                            ct);

                        if (foundOffline)
                            rewarded = true;
                    }
                }, ct);

                if (!rewarded)
                    allSucceeded = false;
            }
            catch (Exception ex)
            {
                allSucceeded = false;
                _logger.LogWarning(ex, "Failed to grant multiplayer reward for role {RoleId} in room {RoomCode}; will remain retryable.", roleId, room.RoomShareCode);
            }
            finally
            {
                lock (room.SyncRoot)
                {
                    room.InFlightRewardRoleIds.Remove(roleId);
                    if (rewarded)
                        room.RewardedRoleIds.Add(roleId);
                }
            }

            if (rewarded && !alreadySettled && pushLiveCtx is not null && !pushLiveCtx.IsSuperseded)
            {
                try
                {
                    if (room.IsNewbieGuide && singleGameInfo is not null)
                    {
                        await pushLiveCtx.SendAsync(new SC_BITSET_ADD
                        {
                            Type = BitsetRoomGameDoneNewbieGuide,
                            Source = 0,
                            Value = { (uint)room.GameId }
                        }, ct);

                        await pushLiveCtx.SendAsync(new SC_MULTIPLAYER_ROOM_GAME_SYNC_SINGLE
                        {
                            GameId = room.GameId,
                            Games = singleGameInfo
                        }, ct);
                    }

                    await pushLiveCtx.SendAsync(new SC_WALLET_SYNC_MONEY
                    {
                        Id = RewardCardGameGoldItemId,
                        Amount = goldBalance,
                        OpAmount = RewardCardGameGoldCount
                    }, ct);
                    await pushLiveCtx.SendAsync(new SC_WALLET_SYNC_MONEY
                    {
                        Id = RewardCardGameTokenItemId,
                        Amount = tokenBalance,
                        OpAmount = RewardCardGameTokenCount
                    }, ct);

                    SC_SYNC_WALLET? walletSync = null;
                    await _sessions.RunWithPlayerLockAsync(uid, () =>
                    {
                        var walletMsg = new SC_SYNC_WALLET();
                        foreach (var (id, amount) in pushLiveCtx.Player.Wallet)
                            walletMsg.MoneyList.Add(new MONEY_INFO { Id = id, Amount = amount });
                        walletSync = walletMsg;
                        return true;
                    }, ct);
                    if (walletSync is not null)
                        await pushLiveCtx.SendAsync(walletSync, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Durable multiplayer reward persisted for role {RoleId}, but live wallet push failed.", roleId);
                }
            }
        }

        if (allSucceeded)
        {
            lock (room.SyncRoot)
            {
                if (room.Members.Where(m => !m.IsNpc).All(m => room.RewardedRoleIds.Contains(m.RoleId)))
                    room.RewardsGranted = true;
            }
        }
    }

    // -------------------------------------------------------------------------
    // Proto Builders
    // -------------------------------------------------------------------------

    private static SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO BuildGlobalPersonalInfo(PlayerSaveData player)
    {
        var charTemplateId = player.Social.CardGameCharTemplateId ?? "";
        var info = new SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO
        {
            CardGameCharTemplateId = charTemplateId
        };
        if (!string.IsNullOrEmpty(charTemplateId))
        {
            info.CardGameIngameAvatar = new SCD_MULTIPLAYER_ROOM_GAME_INFO_GLOBAL_PERSONAL_INFO_CARD_GAME_INGAME_AVATAR
            {
                ActualAvatarTemplateId = charTemplateId,
                HasFullPotentialFx = false
            };
        }

        return info;
    }

    private static SCD_MULTIPLAYER_ROOM_GAME_INFO BuildSingleRoomGameInfo(PlayerSaveData player, int gameId)
    {
        var (strId, gameType) = gameId switch
        {
            GameIdBlackjack => (GameStrIdBlackjack, CS_ROOM_GAME_TYPE.BlackjackV1D7),
            GameIdDoudizhu => (GameStrIdDoudizhu, CS_ROOM_GAME_TYPE.Doudizhu),
            _ => ($"room_game_{gameId}", CS_ROOM_GAME_TYPE.DemoGame)
        };

        var bizData = new SCD_MULTIPLAYER_ROOM_GAME_BIZ_DATA
        {
            GameId = strId,
            GameType = (int)gameType
        };
        if (gameId == GameIdDoudizhu)
            bizData.Doudizhu = new SCD_MULTIPLAYER_ROOM_GAME_BIZ_DATA_DOUDIZHU();
        else if (gameId != GameIdBlackjack)
            bizData.DemoGame = new SCD_MULTIPLAYER_ROOM_GAME_BIZ_DATA_DEMO_GAME();

        var newbieDone = (player.Social.NewbieGuideDoneGameIds?.Contains(gameId) ?? false) ||
                         HasBit(player.Bitset, BitsetRoomGameDoneNewbieGuide, gameId);

        return new SCD_MULTIPLAYER_ROOM_GAME_INFO
        {
            GameId = strId,
            Status = E_MULTIPLAYER_ROOM_GAME_STATUS.Opening,
            Unlocked = true,
            BizData = bizData,
            NewbieGuideDone = newbieDone
        };
    }

    private static SC_MULTIPLAYER_MATCH_ROOM_OP BuildMatchRoomOpRsp(
        int gameId,
        MULTIPLAYER_MATCH_ROOM_OP_TYPE opType,
        int errcode,
        string roomShareCode) =>
        new()
        {
            GameId = gameId,
            OpType = opType,
            Errcode = errcode,
            RoomShareCode = roomShareCode,
            RoomStrId = roomShareCode,
            BizData = BuildMatchRoomBizData(gameId)
        };

    private static SCD_MULTIPLAYER_MATCH_ROOM_BIZ_DATA BuildMatchRoomBizData(int gameId)
    {
        var biz = new SCD_MULTIPLAYER_MATCH_ROOM_BIZ_DATA { GameId = gameId };
        if (gameId == GameIdDoudizhu)
            biz.Doudizhu = new SCD_MULTIPLAYER_MATCH_ROOM_BIZ_DATA_DOUDIZHU();
        else if (gameId != GameIdBlackjack)
            biz.DemoGame = new SCD_MULTIPLAYER_MATCH_ROOM_BIZ_DATA_DEMO_GAME();
        return biz;
    }

    private static SCD_MULTIPLAYER_MATCH_ROOM_STATE BuildMatchRoomStateProtoUnlocked(MatchRoomState room) =>
        new()
        {
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            RoomShowCode = room.RoomShowCode,
            State = room.Status,
            MemberCount = room.Members.Count,
            UpdateReason = room.LastUpdateReason
        };

    private static SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_INFO BuildMatchRoomPlayerInfo(
        int gameId,
        MatchRoomMember member)
    {
        var bizInfo = new SCD_MULTIPLAYER_MATCH_ROOM_MEMBER_BIZ_INFO();
        if (gameId == GameIdDoudizhu)
            bizInfo.Doudizhu = new SCD_MULTIPLAYER_MATCH_ROOM_MEMBER_BIZ_DATA_DOUDIZHU();
        else if (gameId == GameIdBlackjack)
            bizInfo.BlackjackV1D7 = new SCD_MULTIPLAYER_MATCH_ROOM_MEMBER_BIZ_DATA_BLACKJACK_V1D7();
        else
            bizInfo.DemoGame = new SCD_MULTIPLAYER_MATCH_ROOM_MEMBER_BIZ_DATA_DEMO_GAME();

        return new SCD_MULTIPLAYER_MATCH_ROOM_PLAYER_INFO
        {
            RoleId = member.RoleId,
            IsHost = member.IsHost,
            State = member.ReadyState,
            BriefInfo = new SCD_MULTIPLAYER_ROOM_MEMBER_BRIEF_INFO
            {
                RoleId = member.RoleId,
                SroleInfo = member.CachedRoleInfo.Clone(),
                IsDisconnected = false,
                GlobalPersonalInfo = member.GlobalPersonalInfo.Clone()
            },
            BizInfo = bizInfo
        };
    }

    private Task SendMatchRoomFullSyncAsync(
        MatchRoomState room,
        ulong recipientRoleId,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        SCD_MULTIPLAYER_MATCH_ROOM_FULL_INFO fullInfo;
        lock (room.SyncRoot)
        {
            fullInfo = new SCD_MULTIPLAYER_MATCH_ROOM_FULL_INFO
            {
                RoomState = BuildMatchRoomStateProtoUnlocked(room),
                BizData = BuildMatchRoomBizData(room.GameId)
            };
            foreach (var m in room.Members)
                fullInfo.Players.Add(BuildMatchRoomPlayerInfo(room.GameId, m));
        }

        return SendToRoleAsync(recipientRoleId, new SC_MULTIPLAYER_MATCH_ROOM_NOTIFY
        {
            GameId = room.GameId,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            FullSync = fullInfo
        }, callerCtx, ct);
    }

    private SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC BuildPlayRoomInfoSync(
        PlayRoomState room,
        ulong viewerRoleId,
        ulong seqId,
        PlayerSessionContext? callerCtx = null)
    {
        var (gameInfo, members) = BuildPlayRoomSnapshot(room, viewerRoleId, seqId, callerCtx);
        var sync = new SC_MULTIPLAYER_PLAY_ROOM_INFO_SYNC
        {
            GameId = room.GameId,
            GameInfo = gameInfo,
            Errcode = 0,
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode
        };
        sync.Members.AddRange(members);
        return sync;
    }

    private (SCD_MULTIPLAYER_PLAY_ROOM_GAME_INFO GameInfo, List<SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_INFO> Members)
        BuildPlayRoomSnapshot(PlayRoomState room, ulong viewerMemberId, ulong seqId, PlayerSessionContext? callerCtx = null)
    {
        List<PlayRoomMember> memberSnapshot;
        MULTIPLAYER_PLAY_ROOM_STATUS status;
        lock (room.SyncRoot)
        {
            status = room.Status;
            memberSnapshot = room.Members.OrderBy(m => m.SeatId).ToList();
        }

        var gameInfo = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_INFO
        {
            RoomShareCode = room.RoomShareCode,
            RoomStrId = room.RoomShareCode,
            RoomShowCode = room.RoomShowCode,
            State = status,
            BizData = BuildFullSyncBizData(room, viewerMemberId, seqId),
            IsNewbieGuide = room.IsNewbieGuide,
            IsPsOnly = false
        };

        var members = memberSnapshot
            .Select(m => BuildPlayRoomMemberInfo(room, m, includePrivateHand: !m.IsNpc && m.MemberId == viewerMemberId, callerCtx))
            .ToList();

        return (gameInfo, members);
    }

    private SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_INFO BuildSinglePlayRoomMemberInfo(
        PlayRoomState room,
        ulong targetRoleId,
        bool includePrivateHand,
        PlayerSessionContext? callerCtx = null)
    {
        PlayRoomMember? member;
        lock (room.SyncRoot)
            member = room.Members.FirstOrDefault(m => !m.IsNpc && m.RoleId == targetRoleId);

        if (member is null)
            return new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_INFO { RoleId = targetRoleId };

        return BuildPlayRoomMemberInfo(room, member, includePrivateHand, callerCtx);
    }

    private SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_INFO BuildPlayRoomMemberInfo(
        PlayRoomState room,
        PlayRoomMember member,
        bool includePrivateHand,
        PlayerSessionContext? callerCtx = null)
    {
        DoudizhuGameEngine? ddz;
        BlackjackV1D7GameEngine? bj;
        DemoGameEngine? demo;
        lock (room.SyncRoot)
        {
            ddz = room.Doudizhu;
            bj = room.Blackjack;
            demo = room.Demo;
        }

        var bizInfo = new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_INFO();
        if (ddz is not null)
            bizInfo.Doudizhu = ddz.BuildMemberBizData(member.MemberId, includePrivateHand);
        else if (bj is not null)
            bizInfo.BlackjackV1D7 = bj.BuildMemberBizData(member.MemberId);
        else if (demo is not null)
            bizInfo.DemoGame = demo.BuildMemberBizData(member.MemberId);

        return new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_INFO
        {
            RoleId = member.RoleId,
            MemberType = member.IsNpc
                ? MULTIPLAYER_PLAY_ROOM_MEMBER_TYPE.Npc
                : MULTIPLAYER_PLAY_ROOM_MEMBER_TYPE.Player,
            MemberStatus = member.Status,
            MemberData = new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_DATA
            {
                MemberId = member.MemberId,
                BriefInfo = BuildMemberBriefInfo(member, callerCtx),
                BizInfo = bizInfo
            }
        };
    }

    private SCD_MULTIPLAYER_ROOM_MEMBER_BRIEF_INFO BuildMemberBriefInfo(
        PlayRoomMember member,
        PlayerSessionContext? callerCtx)
    {
        bool isDisconnected = false;
        var roleInfo = member.CachedRoleInfo;
        var personalInfo = member.GlobalPersonalInfo;

        if (!member.IsNpc)
        {
            var live = ResolveSession(member.RoleId, callerCtx);
            if (live is not null)
            {
                roleInfo = ProfileSnsWikiAndSystemHandlers.BuildRoleInfo(live.Player, _assets, isOnline: true);
                personalInfo = BuildGlobalPersonalInfo(live.Player);
            }
            else
            {
                isDisconnected = true;
            }
        }

        return new SCD_MULTIPLAYER_ROOM_MEMBER_BRIEF_INFO
        {
            RoleId = member.RoleId,
            SroleInfo = roleInfo.Clone(),
            IsDisconnected = isDisconnected,
            NpcTemplateId = member.NpcTemplateId,
            GlobalPersonalInfo = personalInfo.Clone()
        };
    }

    private static SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA BuildFullSyncBizData(
        PlayRoomState room,
        ulong viewerMemberId,
        ulong seqId)
    {
        DoudizhuGameEngine? ddz;
        BlackjackV1D7GameEngine? bj;
        DemoGameEngine? demo;
        lock (room.SyncRoot)
        {
            ddz = room.Doudizhu;
            bj = room.Blackjack;
            demo = room.Demo;
        }

        var biz = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA
        {
            GameId = room.GameId,
            SeqId = seqId
        };

        if (ddz is not null)
        {
            biz.Doudizhu = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                DataType = SCD_DDZ_DATA_TYPE.FullSync,
                FullSync = ddz.BuildFullSync()
            };
        }
        else if (bj is not null)
        {
            biz.BlackjackV1D7 = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7
            {
                GlobalState = bj.BuildGlobalState(),
                NotifyData = new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.SituationUpdate,
                    NotifySituationUpdate = bj.BuildSituationUpdate(viewerMemberId)
                }
            };
        }
        else if (demo is not null)
        {
            biz.DemoGame = new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
            {
                FullSync = demo.BuildFullSync()
            };
        }

        return biz;
    }

    // -------------------------------------------------------------------------
    // Utility Helpers
    // -------------------------------------------------------------------------

    private bool RemoveFromQuickMatchQueue(ulong roleId, out QuickMatchEntry? removed)
    {
        lock (_quickMatchLock)
            return RemoveFromQuickMatchQueueUnlocked(roleId, out removed);
    }

    private bool RemoveFromQuickMatchQueueMatching(
        ulong roleId,
        string? uid,
        long expectedGeneration,
        out QuickMatchEntry? removed)
    {
        lock (_quickMatchLock)
        {
            QuickMatchEntry? target = null;
            if (roleId != 0 && _quickMatchByRole.TryGetValue(roleId, out var byRole))
            {
                target = byRole;
            }
            else if (!string.IsNullOrWhiteSpace(uid))
            {
                target = _quickMatchByRole.Values.FirstOrDefault(e =>
                    string.Equals(e.Uid, uid, StringComparison.OrdinalIgnoreCase));
            }

            if (target is null)
            {
                removed = null;
                return false;
            }

            if (expectedGeneration > 0 && target.SessionGeneration != 0 && target.SessionGeneration != expectedGeneration)
            {
                removed = null;
                return false;
            }

            return RemoveFromQuickMatchQueueUnlocked(target.RoleId, out removed);
        }
    }

    private string ResolvePlayRoomCodeForSession(PlayerSessionContext ctx, string? shareCode, string? strId)
    {
        var roomCode = ResolveRoomCode(shareCode, strId);
        if (!string.IsNullOrEmpty(roomCode))
            return roomCode;

        if (!string.IsNullOrEmpty(ctx.ActivePlayRoomCode) && _playRooms.ContainsKey(ctx.ActivePlayRoomCode))
            return ctx.ActivePlayRoomCode;

        var roleId = ctx.Player.Base.RoleId;
        if (roleId != 0)
        {
            foreach (var (code, room) in _playRooms)
            {
                lock (room.SyncRoot)
                {
                    if (room.Status != MULTIPLAYER_PLAY_ROOM_STATUS.Closing &&
                        room.Members.Any(m => !m.IsNpc && m.RoleId == roleId))
                    {
                        ctx.ActivePlayRoomCode = code;
                        return code;
                    }
                }
            }
        }

        return ctx.ActivePlayRoomCode;
    }

    private bool RemoveFromQuickMatchQueueUnlocked(ulong roleId, out QuickMatchEntry? removed)
    {
        if (!_quickMatchByRole.Remove(roleId, out removed))
            return false;

        if (_quickMatchQueues.TryGetValue(removed.MatchGameType, out var queue))
        {
            queue.RemoveAll(e => e.RoleId == roleId);
            if (queue.Count == 0)
                _quickMatchQueues.Remove(removed.MatchGameType);
        }

        return true;
    }

    private PlayerSessionContext? ResolveSession(ulong roleId, PlayerSessionContext? callerCtx)
    {
        if (callerCtx is not null && !callerCtx.IsSuperseded && callerCtx.Player.Base.RoleId == roleId)
            return callerCtx;

        return _sessions.TryGetByRoleId(roleId, out var live) && live is not null && !live.IsSuperseded
            ? live
            : null;
    }

    private async Task SendToRoleAsync(
        ulong roleId,
        Google.Protobuf.IMessage message,
        PlayerSessionContext? callerCtx,
        CancellationToken ct)
    {
        var target = ResolveSession(roleId, callerCtx);
        if (target is null)
            return;

        try
        {
            await target.SendAsync(message, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send {MessageType} to role {RoleId}.", message.GetType().Name, roleId);
        }
    }

    private static string ResolveRoomCode(string? shareCode, string? strId)
    {
        if (!string.IsNullOrWhiteSpace(shareCode))
            return shareCode.Trim();
        if (!string.IsNullOrWhiteSpace(strId))
            return strId.Trim();
        return "";
    }

    private static int GetRequiredPlayersForMatch(int matchGameType) =>
        matchGameType == MatchGameTypeDoudizhu ? 3 : 2;

    private static int GetMinSeatCount(int gameId) =>
        gameId == GameIdDoudizhu ? 3 : 2;

    private static int GetMaxSeatCount(int gameId) =>
        gameId == GameIdDoudizhu ? 3 : 4;

    private static ulong GetNpcMemberIdBase(int gameId) => gameId switch
    {
        GameIdDoudizhu => DdzNpcMemberIdBase,
        GameIdBlackjack => BlackjackNpcMemberIdBase,
        _ => DemoNpcMemberIdBase
    };

    private static bool HasBit(Dictionary<int, List<int>> bitset, int bitsetType, int bit) =>
        bitset.TryGetValue(bitsetType, out var list) && list.Contains(bit);

    private static void AddBit(Dictionary<int, List<int>> bitset, int bitsetType, int bit)
    {
        if (bit < 0)
            return;

        if (!bitset.TryGetValue(bitsetType, out var list))
        {
            bitset[bitsetType] = [bit];
            return;
        }

        if (!list.Contains(bit))
        {
            list.Add(bit);
            list.Sort();
        }
    }
}
