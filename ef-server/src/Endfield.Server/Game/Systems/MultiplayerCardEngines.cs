using Endfield.Proto;
using Endfield.Server.Assets;

namespace Endfield.Server.Game.Systems;

public sealed record RoomEngineSeat(ulong MemberId, ulong RoleId, bool IsNpc, int SeatId);

public sealed record RoomEngineEvent<T>(ulong? TargetMemberId, T Payload);

public sealed class DoudizhuGameEngine
{
    private const long TurnTimeoutMs = 30_000;
    private const ulong NpcMemberIdBase = 900_000_001UL;

    private readonly object _lock = new();
    private readonly Random _rng;
    private readonly List<RoomEngineSeat> _seats;
    private readonly Dictionary<ulong, int> _memberToSeatIndex = new();
    private readonly Dictionary<uint, DDZ_CARD_INST> _cardsByInstId = new();
    private readonly List<List<uint>> _hands = [[], [], []];
    private readonly List<uint> _bottomInstIds = [];

    private DDZ_PHASE _phase = DDZ_PHASE.WaitingStart;
    private bool _isFinished;
    private ulong _winnerMemberId;
    private DDZ_CAMP _winnerCamp = DDZ_CAMP.None;
    private int _turnSeatIndex;
    private int _landlordSeatIndex = -1;
    private int _bidRound;
    private int _bidActionsCount;
    private int _highestBidderSeat = -1;
    private int _highestBidAction;
    private int _playRound;
    private long _deadlineMs;
    private SCD_DDZ_PLAY_ACTION? _lastAction;
    private DDZ_PATTERN _lastPattern = DDZ_PATTERN.None;
    private int _lastMainWeight;
    private int _lastChainLength;
    private SCD_DDZ_SETTLE? _lastSettle;

    public int GameId => 3;

    public DDZ_PHASE Phase
    {
        get { lock (_lock) return _phase; }
    }

    public bool IsFinished
    {
        get { lock (_lock) return _isFinished; }
    }

    public ulong WinnerMemberId
    {
        get { lock (_lock) return _winnerMemberId; }
    }

    public DDZ_CAMP WinnerCamp
    {
        get { lock (_lock) return _winnerCamp; }
    }

    public IReadOnlyList<RoomEngineSeat> Seats => _seats;

    public SCD_DDZ_SETTLE? LastSettle
    {
        get { lock (_lock) return _lastSettle?.Clone(); }
    }

    public DoudizhuGameEngine(IEnumerable<RoomEngineSeat> seats, Random? rng = null)
    {
        ArgumentNullException.ThrowIfNull(seats);
        _rng = rng ?? Random.Shared;

        var normalized = new List<RoomEngineSeat>(3);
        var usedMemberIds = new HashSet<ulong>();

        foreach (var seat in seats)
        {
            if (normalized.Count >= 3)
            {
                break;
            }

            var seatId = normalized.Count;
            normalized.Add(seat with { SeatId = seatId });
            usedMemberIds.Add(seat.MemberId);
        }

        ulong nextNpcId = NpcMemberIdBase;
        while (normalized.Count < 3)
        {
            while (usedMemberIds.Contains(nextNpcId))
            {
                nextNpcId++;
            }

            var seatId = normalized.Count;
            normalized.Add(new RoomEngineSeat(nextNpcId, nextNpcId, IsNpc: true, SeatId: seatId));
            usedMemberIds.Add(nextNpcId);
            nextNpcId++;
        }

        _seats = normalized;
        for (int i = 0; i < _seats.Count; i++)
        {
            _memberToSeatIndex[_seats[i].MemberId] = i;
        }

        BuildDeck();
    }

    public static uint EncodeFace(DDZ_SUIT suit, DDZ_RANK rank) => ((uint)suit * 100u) + (uint)rank;

    public static (DDZ_SUIT Suit, DDZ_RANK Rank) DecodeFace(uint face) =>
        ((DDZ_SUIT)(face / 100u), (DDZ_RANK)(face % 100u));

    public static int GetRankWeight(DDZ_RANK rank) => rank switch
    {
        DDZ_RANK._3 => 3,
        DDZ_RANK._4 => 4,
        DDZ_RANK._5 => 5,
        DDZ_RANK._6 => 6,
        DDZ_RANK._7 => 7,
        DDZ_RANK._8 => 8,
        DDZ_RANK._9 => 9,
        DDZ_RANK._10 => 10,
        DDZ_RANK.Jack => 11,
        DDZ_RANK.Queen => 12,
        DDZ_RANK.King => 13,
        DDZ_RANK.Ace => 14,
        DDZ_RANK._2 => 15,
        DDZ_RANK.SmallJoker => 16,
        DDZ_RANK.BigJoker => 17,
        _ => 0,
    };

    public static (DDZ_PATTERN Pattern, int MainWeight, int ChainLength) RecognizePattern(
        IReadOnlyList<DDZ_CARD_INST> cards)
    {
        if (cards is null || cards.Count == 0)
        {
            return (DDZ_PATTERN.None, 0, 0);
        }

        var counts = new Dictionary<int, int>(cards.Count);
        foreach (var card in cards)
        {
            var (_, rank) = DecodeFace(card.Face);
            int w = GetRankWeight(rank);
            if (w <= 0)
            {
                return (DDZ_PATTERN.None, 0, 0);
            }

            counts[w] = counts.TryGetValue(w, out int existing) ? existing + 1 : 1;
        }

        int n = cards.Count;

        if (n == 1)
        {
            int w = counts.Keys.First();
            return (DDZ_PATTERN.Single, w, 1);
        }

        if (n == 2)
        {
            if (counts.ContainsKey(16) && counts.ContainsKey(17))
            {
                return (DDZ_PATTERN.Rocket, 17, 1);
            }

            if (counts.Count == 1)
            {
                return (DDZ_PATTERN.Pair, counts.Keys.First(), 1);
            }

            return (DDZ_PATTERN.None, 0, 0);
        }

        if (n == 3)
        {
            return counts.Count == 1
                ? (DDZ_PATTERN.Triple, counts.Keys.First(), 1)
                : (DDZ_PATTERN.None, 0, 0);
        }

        if (n == 4)
        {
            if (counts.Count == 1)
            {
                return (DDZ_PATTERN.Bomb, counts.Keys.First(), 1);
            }

            int tripleWeight = counts.FirstOrDefault(kv => kv.Value == 3).Key;
            return tripleWeight > 0
                ? (DDZ_PATTERN.TripleOne, tripleWeight, 1)
                : (DDZ_PATTERN.None, 0, 0);
        }

        if (n == 5)
        {
            int tripleWeight = counts.FirstOrDefault(kv => kv.Value == 3).Key;
            if (tripleWeight > 0 && counts.Count == 2 && counts.Values.Contains(2))
            {
                return (DDZ_PATTERN.TriplePair, tripleWeight, 1);
            }
        }

        if (n == 6)
        {
            int quadWeight = counts.FirstOrDefault(kv => kv.Value == 4).Key;
            if (quadWeight > 0)
            {
                return (DDZ_PATTERN.FourTwo, quadWeight, 1);
            }
        }

        if (n == 8 && counts.Count == 3)
        {
            int quadWeight = 0;
            int pairGroups = 0;
            foreach (var (w, c) in counts)
            {
                if (c == 4) quadWeight = w;
                else if (c == 2) pairGroups++;
            }

            if (quadWeight > 0 && pairGroups == 2)
            {
                return (DDZ_PATTERN.FourTwoPair, quadWeight, 1);
            }
        }

        if (n >= 5 && counts.Count == n && IsConsecutiveUpToAce(counts.Keys, out int straightStart))
        {
            return (DDZ_PATTERN.Straight, straightStart, n);
        }

        if (n >= 6 && n % 2 == 0 && counts.Values.All(c => c == 2)
            && IsConsecutiveUpToAce(counts.Keys, out int pairStart))
        {
            return (DDZ_PATTERN.PairStraight, pairStart, n / 2);
        }

        if (n >= 6 && n % 3 == 0 && counts.Values.All(c => c == 3)
            && IsConsecutiveUpToAce(counts.Keys, out int planeStart))
        {
            return (DDZ_PATTERN.Plane, planeStart, n / 3);
        }

        if (n >= 8 && n % 4 == 0)
        {
            int k = n / 4;
            if (k >= 2 && TryFindTripleRun(counts, k, requireRemainingPairs: false, out int psStart))
            {
                return (DDZ_PATTERN.PlaneSingle, psStart, k);
            }
        }

        if (n >= 10 && n % 5 == 0)
        {
            int k = n / 5;
            if (k >= 2 && TryFindTripleRun(counts, k, requireRemainingPairs: true, out int ppStart))
            {
                return (DDZ_PATTERN.PlanePair, ppStart, k);
            }
        }

        return (DDZ_PATTERN.None, 0, 0);
    }

    public static bool CanBeat(
        DDZ_PATTERN prevPat, int prevMain, int prevLen,
        DDZ_PATTERN curPat, int curMain, int curLen)
    {
        if (curPat == DDZ_PATTERN.None)
        {
            return false;
        }

        if (prevPat == DDZ_PATTERN.None)
        {
            return true;
        }

        if (curPat == DDZ_PATTERN.Rocket)
        {
            return true;
        }

        if (prevPat == DDZ_PATTERN.Rocket)
        {
            return false;
        }

        if (curPat == DDZ_PATTERN.Bomb && prevPat != DDZ_PATTERN.Bomb)
        {
            return true;
        }

        return curPat == prevPat && curLen == prevLen && curMain > prevMain;
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> Start()
    {
        lock (_lock)
        {
            var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>>(4);

            var deckIds = _cardsByInstId.Keys.OrderBy(id => id).ToList();
            Shuffle(deckIds, _rng);

            _bottomInstIds.Clear();
            for (int s = 0; s < 3; s++)
            {
                _hands[s].Clear();
                for (int i = 0; i < 17; i++)
                {
                    _hands[s].Add(deckIds[s * 17 + i]);
                }

                SortHandUnlocked(_hands[s]);
            }

            for (int i = 51; i < 54; i++)
            {
                _bottomInstIds.Add(deckIds[i]);
            }

            _phase = DDZ_PHASE.Bid;
            _isFinished = false;
            _winnerMemberId = 0;
            _winnerCamp = DDZ_CAMP.None;
            _turnSeatIndex = 0;
            _landlordSeatIndex = -1;
            _bidRound = 1;
            _bidActionsCount = 0;
            _highestBidderSeat = -1;
            _highestBidAction = 0;
            _playRound = 0;
            _lastAction = null;
            _lastPattern = DDZ_PATTERN.None;
            _lastMainWeight = 0;
            _lastChainLength = 0;
            _lastSettle = null;
            _deadlineMs = NowMs() + TurnTimeoutMs;

            for (int s = 0; s < 3; s++)
            {
                var seat = _seats[s];
                events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                    seat.MemberId,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        DataType = SCD_DDZ_DATA_TYPE.Deal,
                        Deal = BuildMemberBizDataUnlocked(s, includeHandIds: true),
                    }));
            }

            var firstSeat = _seats[_turnSeatIndex];
            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.BidTurn,
                    BidTurn = new SCD_DDZ_BID_TURN
                    {
                        MemberId = firstSeat.MemberId,
                        SeatId = firstSeat.SeatId,
                        BidRound = _bidRound,
                        DeadlineMs = _deadlineMs,
                    },
                }));

            return events;
        }
    }

    public (SCD_DDZ_OP_ACK Ack, List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> Events)
        HandleOp(ulong memberId, CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU op)
    {
        ArgumentNullException.ThrowIfNull(op);
        lock (_lock)
        {
            return HandleOpUnlocked(memberId, op);
        }
    }

    public bool ConvertSeatToNpc(ulong roleId)
    {
        lock (_lock)
        {
            for (int i = 0; i < _seats.Count; i++)
            {
                if (!_seats[i].IsNpc && _seats[i].RoleId == roleId)
                {
                    _seats[i] = _seats[i] with { IsNpc = true };
                    return true;
                }
            }

            return false;
        }
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> AdvanceNpcTurns()
    {
        lock (_lock)
        {
            var allEvents = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>>();
            int safety = 0;

            while (!_isFinished && safety++ < 500)
            {
                if (_phase is not (DDZ_PHASE.Bid or DDZ_PHASE.Play))
                {
                    break;
                }

                var seat = _seats[_turnSeatIndex];
                if (!seat.IsNpc)
                {
                    break;
                }

                if (_phase == DDZ_PHASE.Bid)
                {
                    int action = ComputeNpcBid(_hands[_turnSeatIndex]);
                    var (_, evts) = HandleOpUnlocked(seat.MemberId, new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        OpType = DDZ_OP_TYPE.DdzOpBid,
                        Bid = new CSD_DDZ_BID { Action = action },
                    });
                    allEvents.AddRange(evts);
                }
                else
                {
                    var playOp = BuildNpcPlayOpUnlocked(_turnSeatIndex);
                    var (ack, evts) = HandleOpUnlocked(seat.MemberId, playOp);
                    allEvents.AddRange(evts);
                    if (ack.RetCode != DDZ_OP_RET_CODE.DdzOpRetOk)
                    {
                        break;
                    }
                }
            }

            return allEvents;
        }
    }

    public SCD_DDZ_FULL_SYNC BuildFullSync()
    {
        lock (_lock)
        {
            var sync = new SCD_DDZ_FULL_SYNC
            {
                Phase = _phase,
                LandlordMemberId = _landlordSeatIndex >= 0 ? _seats[_landlordSeatIndex].MemberId : 0UL,
                TurnMemberId = !_isFinished && _phase is DDZ_PHASE.Bid or DDZ_PHASE.Play
                    ? _seats[_turnSeatIndex].MemberId
                    : 0UL,
                BidRound = _bidRound,
                PlayRound = _playRound,
                DeadlineMs = _deadlineMs,
            };

            foreach (var card in _cardsByInstId.Values.OrderBy(c => c.InstId))
            {
                sync.CardTable.Add(card.Clone());
            }

            if (_phase is DDZ_PHASE.Play or DDZ_PHASE.Settle)
            {
                sync.BottomInstIds.AddRange(_bottomInstIds);
            }

            if (_lastAction is not null)
            {
                sync.LastAction = _lastAction.Clone();
            }

            if (_lastSettle is not null)
            {
                sync.Settle = _lastSettle.Clone();
            }

            return sync;
        }
    }

    public SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_DOUDIZHU BuildMemberBizData(
        ulong memberId, bool includeHandIds)
    {
        lock (_lock)
        {
            if (!_memberToSeatIndex.TryGetValue(memberId, out int seatIdx))
            {
                return new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_DOUDIZHU();
            }

            return BuildMemberBizDataUnlocked(seatIdx, includeHandIds);
        }
    }

    public IReadOnlyList<uint> GetHandCardInstIds(ulong memberId)
    {
        lock (_lock)
        {
            if (!_memberToSeatIndex.TryGetValue(memberId, out int seatIdx))
            {
                return [];
            }

            return _hands[seatIdx].ToArray();
        }
    }

    private void BuildDeck()
    {
        uint instId = 1;
        DDZ_SUIT[] suits = [DDZ_SUIT.Diamond, DDZ_SUIT.Club, DDZ_SUIT.Heart, DDZ_SUIT.Spade];
        DDZ_RANK[] ranks =
        [
            DDZ_RANK._3, DDZ_RANK._4, DDZ_RANK._5, DDZ_RANK._6, DDZ_RANK._7,
            DDZ_RANK._8, DDZ_RANK._9, DDZ_RANK._10, DDZ_RANK.Jack, DDZ_RANK.Queen,
            DDZ_RANK.King, DDZ_RANK.Ace, DDZ_RANK._2,
        ];

        foreach (var suit in suits)
        {
            foreach (var rank in ranks)
            {
                _cardsByInstId[instId] = new DDZ_CARD_INST
                {
                    InstId = instId,
                    Face = EncodeFace(suit, rank),
                };
                instId++;
            }
        }

        _cardsByInstId[53] = new DDZ_CARD_INST
        {
            InstId = 53,
            Face = EncodeFace(DDZ_SUIT.Joker, DDZ_RANK.SmallJoker),
        };
        _cardsByInstId[54] = new DDZ_CARD_INST
        {
            InstId = 54,
            Face = EncodeFace(DDZ_SUIT.Joker, DDZ_RANK.BigJoker),
        };
    }

    private (SCD_DDZ_OP_ACK Ack, List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> Events)
        HandleOpUnlocked(ulong memberId, CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU op)
    {
        var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>>();

        if (!_memberToSeatIndex.TryGetValue(memberId, out int seatIdx))
        {
            return (MakeAck(op.OpType, DDZ_OP_RET_CODE.DdzOpRetFail), events);
        }

        return op.OpType switch
        {
            DDZ_OP_TYPE.DdzOpBid => HandleBidUnlocked(seatIdx, op.Bid?.Action ?? 0, events),
            DDZ_OP_TYPE.DdzOpPlay => HandlePlayUnlocked(seatIdx, op.Play, events),
            DDZ_OP_TYPE.DdzOpPerformanceDone => (MakeAck(DDZ_OP_TYPE.DdzOpPerformanceDone, DDZ_OP_RET_CODE.DdzOpRetOk), events),
            _ => (MakeAck(op.OpType, DDZ_OP_RET_CODE.DdzOpRetUnknownOpType), events),
        };
    }

    private (SCD_DDZ_OP_ACK Ack, List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> Events)
        HandleBidUnlocked(
            int seatIdx,
            int action,
            List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> events)
    {
        if (_phase != DDZ_PHASE.Bid)
        {
            return (MakeAck(DDZ_OP_TYPE.DdzOpBid, DDZ_OP_RET_CODE.DdzOpRetPhaseMismatch), events);
        }

        if (seatIdx != _turnSeatIndex)
        {
            return (MakeAck(DDZ_OP_TYPE.DdzOpBid, DDZ_OP_RET_CODE.DdzOpRetNotYourTurn), events);
        }

        var seat = _seats[seatIdx];
        int currentBidRound = _bidRound;

        events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
            null,
            new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                DataType = SCD_DDZ_DATA_TYPE.BidResult,
                BidResult = new SCD_DDZ_BID_RESULT
                {
                    MemberId = seat.MemberId,
                    SeatId = seat.SeatId,
                    Action = action,
                    BidRound = currentBidRound,
                },
            }));

        if (action > _highestBidAction)
        {
            _highestBidAction = action;
            _highestBidderSeat = seatIdx;
        }

        _bidActionsCount++;
        _bidRound++;

        var ack = new SCD_DDZ_OP_ACK
        {
            OpType = DDZ_OP_TYPE.DdzOpBid,
            RetCode = DDZ_OP_RET_CODE.DdzOpRetOk,
            Bid = new SCD_DDZ_BID_ACK { BidRound = currentBidRound },
        };

        if (action > 0 || _bidActionsCount >= 3)
        {
            _landlordSeatIndex = action > 0
                ? seatIdx
                : (_highestBidderSeat >= 0 ? _highestBidderSeat : 0);

            _hands[_landlordSeatIndex].AddRange(_bottomInstIds);
            SortHandUnlocked(_hands[_landlordSeatIndex]);

            var landlord = _seats[_landlordSeatIndex];
            var bottomMsg = new SCD_DDZ_BOTTOM
            {
                LandlordMemberId = landlord.MemberId,
                LandlordSeatId = landlord.SeatId,
            };
            bottomMsg.BottomInstIds.AddRange(_bottomInstIds);

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.Bottom,
                    Bottom = bottomMsg,
                }));

            _phase = DDZ_PHASE.Play;
            _turnSeatIndex = _landlordSeatIndex;
            _playRound = 1;
            _lastAction = null;
            _lastPattern = DDZ_PATTERN.None;
            _lastMainWeight = 0;
            _lastChainLength = 0;
            _deadlineMs = NowMs() + TurnTimeoutMs;

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.PlayTurn,
                    PlayTurn = new SCD_DDZ_PLAY_TURN
                    {
                        MemberId = landlord.MemberId,
                        SeatId = landlord.SeatId,
                        CanPass = false,
                        PlayRound = _playRound,
                        DeadlineMs = _deadlineMs,
                    },
                }));
        }
        else
        {
            _turnSeatIndex = (_turnSeatIndex + 1) % 3;
            _deadlineMs = NowMs() + TurnTimeoutMs;
            var nextSeat = _seats[_turnSeatIndex];

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.BidTurn,
                    BidTurn = new SCD_DDZ_BID_TURN
                    {
                        MemberId = nextSeat.MemberId,
                        SeatId = nextSeat.SeatId,
                        BidRound = _bidRound,
                        DeadlineMs = _deadlineMs,
                    },
                }));
        }

        return (ack, events);
    }

    private (SCD_DDZ_OP_ACK Ack, List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> Events)
        HandlePlayUnlocked(
            int seatIdx,
            CSD_DDZ_PLAY? play,
            List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>> events)
    {
        if (_phase != DDZ_PHASE.Play)
        {
            return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetPhaseMismatch), events);
        }

        if (seatIdx != _turnSeatIndex)
        {
            return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetNotYourTurn), events);
        }

        if (play is null)
        {
            return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidCards), events);
        }

        var seat = _seats[seatIdx];
        var hand = _hands[seatIdx];
        bool isLeading = _lastAction is null || _lastAction.MemberId == seat.MemberId;

        if (play.ActionCase == CSD_DDZ_PLAY.ActionOneofCase.Pass)
        {
            if (isLeading)
            {
                return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidCards), events);
            }

            int passRound = _playRound;
            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.Pass,
                    Pass = new SCD_DDZ_PASS
                    {
                        MemberId = seat.MemberId,
                        SeatId = seat.SeatId,
                        PlayRound = passRound,
                    },
                }));

            var passAck = new SCD_DDZ_OP_ACK
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                RetCode = DDZ_OP_RET_CODE.DdzOpRetOk,
                Play = new SCD_DDZ_PLAY_ACK
                {
                    PlayRound = passRound,
                    Pattern = DDZ_PATTERN.None,
                    RemainCount = hand.Count,
                },
            };

            _playRound++;
            _turnSeatIndex = (_turnSeatIndex + 1) % 3;
            _deadlineMs = NowMs() + TurnTimeoutMs;
            var nextSeat = _seats[_turnSeatIndex];

            bool nextLeads = _lastAction is not null && nextSeat.MemberId == _lastAction.MemberId;
            if (nextLeads)
            {
                _lastAction = null;
                _lastPattern = DDZ_PATTERN.None;
                _lastMainWeight = 0;
                _lastChainLength = 0;
            }

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.PlayTurn,
                    PlayTurn = new SCD_DDZ_PLAY_TURN
                    {
                        MemberId = nextSeat.MemberId,
                        SeatId = nextSeat.SeatId,
                        CanPass = !nextLeads,
                        PlayRound = _playRound,
                        DeadlineMs = _deadlineMs,
                    },
                }));

            return (passAck, events);
        }

        if (play.ActionCase == CSD_DDZ_PLAY.ActionOneofCase.PlayCards && play.PlayCards is not null)
        {
            var instIds = play.PlayCards.InstIds;
            if (instIds.Count == 0)
            {
                return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidCards), events);
            }

            var seen = new HashSet<uint>(instIds.Count);
            var handSet = hand.ToHashSet();
            var cards = new List<DDZ_CARD_INST>(instIds.Count);

            foreach (uint instId in instIds)
            {
                if (!seen.Add(instId) || !_cardsByInstId.TryGetValue(instId, out var card) || !handSet.Contains(instId))
                {
                    return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidInst), events);
                }

                cards.Add(card);
            }

            var (pat, mainW, chainLen) = RecognizePattern(cards);
            if (pat == DDZ_PATTERN.None)
            {
                return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidCards), events);
            }

            if (!isLeading && !CanBeat(_lastPattern, _lastMainWeight, _lastChainLength, pat, mainW, chainLen))
            {
                return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidCards), events);
            }

            hand.RemoveAll(id => seen.Contains(id));
            int actionRound = _playRound;

            var playAction = new SCD_DDZ_PLAY_ACTION
            {
                MemberId = seat.MemberId,
                SeatId = seat.SeatId,
                Pattern = pat,
                RemainCount = hand.Count,
                PlayRound = actionRound,
            };
            playAction.InstIds.AddRange(instIds);

            _lastAction = playAction.Clone();
            _lastPattern = pat;
            _lastMainWeight = mainW;
            _lastChainLength = chainLen;

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                {
                    DataType = SCD_DDZ_DATA_TYPE.PlayAction,
                    PlayAction = playAction,
                }));

            var playAck = new SCD_DDZ_OP_ACK
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                RetCode = DDZ_OP_RET_CODE.DdzOpRetOk,
                Play = new SCD_DDZ_PLAY_ACK
                {
                    PlayRound = actionRound,
                    Pattern = pat,
                    RemainCount = hand.Count,
                },
            };

            if (hand.Count == 0)
            {
                _phase = DDZ_PHASE.Settle;
                _isFinished = true;
                _winnerMemberId = seat.MemberId;
                _winnerCamp = seatIdx == _landlordSeatIndex ? DDZ_CAMP.Landlord : DDZ_CAMP.Farmer;

                var settle = new SCD_DDZ_SETTLE
                {
                    WinnerCamp = _winnerCamp,
                    WinMemberId = seat.MemberId,
                    WinSeatId = seat.SeatId,
                    EndReason = DDZ_END_REASON.Normal,
                };

                var ranked = Enumerable.Range(0, 3)
                    .OrderBy(i => _hands[i].Count)
                    .ThenBy(i => _seats[i].SeatId)
                    .ToList();

                for (int r = 0; r < ranked.Count; r++)
                {
                    int idx = ranked[r];
                    var s = _seats[idx];
                    var camp = idx == _landlordSeatIndex ? DDZ_CAMP.Landlord : DDZ_CAMP.Farmer;
                    var memberSettle = new DDZ_MEMBER_SETTLE
                    {
                        MemberId = s.MemberId,
                        SeatId = s.SeatId,
                        RoleId = s.RoleId,
                        Camp = camp,
                        Rank = r + 1,
                        IsWinner = camp == _winnerCamp,
                    };
                    memberSettle.LeftInstIds.AddRange(_hands[idx]);
                    settle.Members.Add(memberSettle);
                }

                _lastSettle = settle.Clone();
                events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                    null,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        DataType = SCD_DDZ_DATA_TYPE.Settle,
                        Settle = settle,
                    }));
            }
            else
            {
                _playRound++;
                _turnSeatIndex = (_turnSeatIndex + 1) % 3;
                _deadlineMs = NowMs() + TurnTimeoutMs;
                var nextSeat = _seats[_turnSeatIndex];

                events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU>(
                    null,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
                    {
                        DataType = SCD_DDZ_DATA_TYPE.PlayTurn,
                        PlayTurn = new SCD_DDZ_PLAY_TURN
                        {
                            MemberId = nextSeat.MemberId,
                            SeatId = nextSeat.SeatId,
                            CanPass = true,
                            PlayRound = _playRound,
                            DeadlineMs = _deadlineMs,
                        },
                    }));
            }

            return (playAck, events);
        }

        return (MakeAck(DDZ_OP_TYPE.DdzOpPlay, DDZ_OP_RET_CODE.DdzOpRetInvalidCards), events);
    }

    private CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU BuildNpcPlayOpUnlocked(int seatIdx)
    {
        var seat = _seats[seatIdx];
        var hand = _hands[seatIdx];
        bool isLeading = _lastAction is null || _lastAction.MemberId == seat.MemberId;

        var grouped = hand
            .GroupBy(id => GetRankWeight(DecodeFace(_cardsByInstId[id].Face).Rank))
            .OrderBy(g => g.Key)
            .ToDictionary(g => g.Key, g => g.ToList());

        List<uint>? chosen = null;
        DDZ_PATTERN chosenPattern = DDZ_PATTERN.None;

        if (isLeading)
        {
            var lowestSingle = grouped.Where(kv => kv.Value.Count == 1).Select(kv => kv.Value.Take(1).ToList()).FirstOrDefault();
            var lowestPair = grouped.Where(kv => kv.Value.Count == 2).Select(kv => kv.Value.Take(2).ToList()).FirstOrDefault();
            var lowestTriple = grouped.Where(kv => kv.Value.Count == 3).Select(kv => kv.Value.Take(3).ToList()).FirstOrDefault();
            var lowestBomb = grouped.Where(kv => kv.Value.Count == 4).Select(kv => kv.Value.Take(4).ToList()).FirstOrDefault();

            if (lowestSingle is not null)
            {
                chosen = lowestSingle;
                chosenPattern = DDZ_PATTERN.Single;
            }
            else if (lowestPair is not null)
            {
                chosen = lowestPair;
                chosenPattern = DDZ_PATTERN.Pair;
            }
            else if (lowestTriple is not null)
            {
                chosen = lowestTriple;
                chosenPattern = DDZ_PATTERN.Triple;
            }
            else if (lowestBomb is not null)
            {
                chosen = lowestBomb;
                chosenPattern = DDZ_PATTERN.Bomb;
            }
            else if (hand.Count > 0)
            {
                chosen = [hand[^1]];
                chosenPattern = DDZ_PATTERN.Single;
            }
        }
        else
        {
            chosen = FindBeatingMove(grouped, _lastPattern, _lastMainWeight, _lastChainLength, out chosenPattern);
        }

        if (chosen is not null && chosen.Count > 0)
        {
            var playCards = new CSD_DDZ_PLAY_CARDS { Pattern = chosenPattern };
            playCards.InstIds.AddRange(chosen);
            return new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
            {
                OpType = DDZ_OP_TYPE.DdzOpPlay,
                Play = new CSD_DDZ_PLAY { PlayCards = playCards },
            };
        }

        return new CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DOUDIZHU
        {
            OpType = DDZ_OP_TYPE.DdzOpPlay,
            Play = new CSD_DDZ_PLAY { Pass = new CSD_DDZ_PASS() },
        };
    }

    private static List<uint>? FindBeatingMove(
        Dictionary<int, List<uint>> grouped,
        DDZ_PATTERN prevPat,
        int prevMain,
        int prevLen,
        out DDZ_PATTERN pattern)
    {
        pattern = DDZ_PATTERN.None;
        if (prevPat == DDZ_PATTERN.Rocket)
        {
            return null;
        }

        var orderedWeights = grouped.Keys.OrderBy(w => w).ToList();

        switch (prevPat)
        {
            case DDZ_PATTERN.Single:
                foreach (int w in orderedWeights)
                {
                    if (w > prevMain && grouped[w].Count >= 1 && grouped[w].Count < 4)
                    {
                        pattern = DDZ_PATTERN.Single;
                        return [grouped[w][0]];
                    }
                }
                break;

            case DDZ_PATTERN.Pair:
                foreach (int w in orderedWeights)
                {
                    if (w > prevMain && grouped[w].Count >= 2 && grouped[w].Count < 4)
                    {
                        pattern = DDZ_PATTERN.Pair;
                        return grouped[w].Take(2).ToList();
                    }
                }
                break;

            case DDZ_PATTERN.Triple:
                foreach (int w in orderedWeights)
                {
                    if (w > prevMain && grouped[w].Count >= 3 && grouped[w].Count < 4)
                    {
                        pattern = DDZ_PATTERN.Triple;
                        return grouped[w].Take(3).ToList();
                    }
                }
                break;

            case DDZ_PATTERN.TripleOne:
                foreach (int w in orderedWeights)
                {
                    if (w > prevMain && grouped[w].Count == 3)
                    {
                        var kicker = orderedWeights.FirstOrDefault(k => k != w && grouped[k].Count >= 1 && grouped[k].Count < 4);
                        if (kicker > 0)
                        {
                            var move = grouped[w].Take(3).ToList();
                            move.Add(grouped[kicker][0]);
                            pattern = DDZ_PATTERN.TripleOne;
                            return move;
                        }
                    }
                }
                break;

            case DDZ_PATTERN.TriplePair:
                foreach (int w in orderedWeights)
                {
                    if (w > prevMain && grouped[w].Count == 3)
                    {
                        var kicker = orderedWeights.FirstOrDefault(k => k != w && grouped[k].Count >= 2 && grouped[k].Count < 4);
                        if (kicker > 0)
                        {
                            var move = grouped[w].Take(3).ToList();
                            move.AddRange(grouped[kicker].Take(2));
                            pattern = DDZ_PATTERN.TriplePair;
                            return move;
                        }
                    }
                }
                break;

            case DDZ_PATTERN.Straight:
            case DDZ_PATTERN.PairStraight:
            case DDZ_PATTERN.Plane:
            {
                int needPerRank = prevPat == DDZ_PATTERN.Straight ? 1 : prevPat == DDZ_PATTERN.PairStraight ? 2 : 3;
                for (int start = prevMain + 1; start + prevLen - 1 <= 14; start++)
                {
                    bool ok = true;
                    for (int offset = 0; offset < prevLen; offset++)
                    {
                        if (!grouped.TryGetValue(start + offset, out var list) || list.Count < needPerRank || list.Count == 4)
                        {
                            ok = false;
                            break;
                        }
                    }

                    if (ok)
                    {
                        var move = new List<uint>(prevLen * needPerRank);
                        for (int offset = 0; offset < prevLen; offset++)
                        {
                            move.AddRange(grouped[start + offset].Take(needPerRank));
                        }

                        pattern = prevPat;
                        return move;
                    }
                }
                break;
            }

            case DDZ_PATTERN.Bomb:
                foreach (int w in orderedWeights)
                {
                    if (w > prevMain && grouped[w].Count == 4)
                    {
                        pattern = DDZ_PATTERN.Bomb;
                        return grouped[w].ToList();
                    }
                }
                break;
        }

        if (prevPat != DDZ_PATTERN.Bomb)
        {
            foreach (int w in orderedWeights)
            {
                if (grouped[w].Count == 4)
                {
                    pattern = DDZ_PATTERN.Bomb;
                    return grouped[w].ToList();
                }
            }
        }

        if (grouped.TryGetValue(16, out var sj) && grouped.TryGetValue(17, out var bj))
        {
            pattern = DDZ_PATTERN.Rocket;
            return [sj[0], bj[0]];
        }

        return null;
    }

    private int ComputeNpcBid(List<uint> hand)
    {
        int score = 0;
        foreach (uint id in hand)
        {
            var (_, rank) = DecodeFace(_cardsByInstId[id].Face);
            int w = GetRankWeight(rank);
            if (w >= 16) score += 2;
            else if (w == 15) score += 1;
        }

        return score >= 3 ? 1 : 0;
    }

    private SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_DOUDIZHU BuildMemberBizDataUnlocked(
        int seatIdx, bool includeHandIds)
    {
        var seat = _seats[seatIdx];
        var hand = _hands[seatIdx];
        var data = new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_DOUDIZHU
        {
            SeatId = seat.SeatId,
            HandCardsCount = hand.Count,
        };
        if (includeHandIds)
        {
            data.HandCardsInstIds.AddRange(hand);
        }

        return data;
    }

    private void SortHandUnlocked(List<uint> hand)
    {
        hand.Sort((a, b) =>
        {
            var (suitA, rankA) = DecodeFace(_cardsByInstId[a].Face);
            var (suitB, rankB) = DecodeFace(_cardsByInstId[b].Face);
            int cmp = GetRankWeight(rankB).CompareTo(GetRankWeight(rankA));
            return cmp != 0 ? cmp : ((int)suitB).CompareTo((int)suitA);
        });
    }

    private static bool IsConsecutiveUpToAce(IEnumerable<int> weights, out int startWeight)
    {
        var sorted = weights.OrderBy(w => w).ToList();
        startWeight = sorted.Count > 0 ? sorted[0] : 0;
        if (sorted.Count == 0 || sorted[^1] > 14)
        {
            return false;
        }

        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i] != sorted[i - 1] + 1)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryFindTripleRun(
        Dictionary<int, int> counts, int length, bool requireRemainingPairs, out int startWeight)
    {
        startWeight = 0;
        for (int start = 14 - length + 1; start >= 3; start--)
        {
            bool allTriples = true;
            for (int w = start; w < start + length; w++)
            {
                if (!counts.TryGetValue(w, out int c) || c < 3)
                {
                    allTriples = false;
                    break;
                }
            }

            if (!allTriples)
            {
                continue;
            }

            if (requireRemainingPairs)
            {
                bool pairsValid = true;
                int pairCount = 0;
                foreach (var (w, c) in counts)
                {
                    int rem = w >= start && w < start + length ? c - 3 : c;
                    if (rem < 0 || rem % 2 != 0)
                    {
                        pairsValid = false;
                        break;
                    }

                    pairCount += rem / 2;
                }

                if (!pairsValid || pairCount != length)
                {
                    continue;
                }
            }

            startWeight = start;
            return true;
        }

        return false;
    }

    private static SCD_DDZ_OP_ACK MakeAck(DDZ_OP_TYPE opType, DDZ_OP_RET_CODE retCode) => new()
    {
        OpType = opType,
        RetCode = retCode,
    };

    private static void Shuffle<T>(List<T> list, Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class BlackjackV1D7GameEngine
{
    private const ulong ResponseTimeoutMs = 30_000;
    private const ulong NpcMemberIdBase = 910_000_001UL;
    private const uint DefaultInitialHp = 3;
    private const uint DefaultInitialGold = 10;
    private const uint DefaultScoreCap = 21;
    private const uint DefaultHandCap = 7;
    private const uint DefaultRelicSlotMax = 6;
    private const uint DefaultRefreshCost = 2;
    private const uint DefaultInitialRelicRefreshLimit = 2;

    private static readonly int[] FallbackRelicIds = [1, 3, 11, 13, 17, 18, 22, 24, 25, 27, 28, 29];
    private static readonly int[] FallbackShopGoodsIds = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
    private static readonly int[] FallbackCardChangeIds = [1, 2, 3, 4, 5, 6];

    private sealed class BjSeatState
    {
        public required RoomEngineSeat Seat { get; set; }
        public List<BLACKJACK_V1D7_CARD> SortedDeck { get; } = [];
        public List<BLACKJACK_V1D7_CARD> DrawPile { get; } = [];
        public List<BLACKJACK_V1D7_CARD> ShownDeck { get; } = [];
        public List<BLACKJACK_V1D7_CARD> DiscardedDeck { get; } = [];
        public List<BLACKJACK_V1D7_RELIC> GainedRelics { get; } = [];
        public List<BLACKJACK_V1D7_INITIAL_RELIC_SLOT_STATE> InitialRelicSlots { get; } = [];
        public List<BLACKJACK_V1D7_SHOP_ITEM_INFO> ShopItems { get; } = [];

        public uint RelicSlotMaxLimit = DefaultRelicSlotMax;
        public uint ScoreCap = DefaultScoreCap;
        public uint HandCap = DefaultHandCap;
        public uint AdditionalPoints;
        public uint SettleScore;
        public uint Hp = DefaultInitialHp;
        public uint Gold = DefaultInitialGold;
        public bool GoldGainDisabled;
        public uint Points;
        public bool IsBust;
        public uint StandTurn;
        public bool HasChosenInitialRelic;
        public bool DecidedThisTurn;
        public bool WantsPickThisTurn;
        public bool IsStanding;
        public bool FinishedShop;
        public uint EliminatedRound;
        public uint MaxRoundScore;
        public uint RefreshCost = DefaultRefreshCost;
        public uint InitialRelicRevision = 1;
        public uint NextCardId = 53;
        public uint NextShelfItemId = 1;

        public bool IsEliminated => Hp == 0;
    }

    private readonly object _lock = new();
    private readonly Random _rng;
    private readonly int[] _relicIds;
    private readonly int[] _shopGoodsIds;
    private readonly int[] _cardChangeIds;
    private readonly List<BjSeatState> _states;
    private readonly List<RoomEngineSeat> _seats;
    private readonly Dictionary<ulong, BjSeatState> _stateByMemberId = new();

    private BLACKJACK_V1D7_GAME_PHASE _gamePhase = BLACKJACK_V1D7_GAME_PHASE.None;
    private BLACKJACK_V1D7_ROUND_PHASE _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.None;
    private bool _isFinished;
    private int _gameRound;
    private int _gameTurn;
    private int _gameGlobalTurnIdx;
    private List<BLACKJACK_V1D7_MEMBER_FINAL_SCORE_SNAPSHOT>? _finalScores;

    public int GameId => 1;

    public BLACKJACK_V1D7_GAME_PHASE GamePhase
    {
        get { lock (_lock) return _gamePhase; }
    }

    public BLACKJACK_V1D7_ROUND_PHASE RoundPhase
    {
        get { lock (_lock) return _roundPhase; }
    }

    public bool IsFinished
    {
        get { lock (_lock) return _isFinished; }
    }

    public int MaxRounds { get; }

    public IReadOnlyList<RoomEngineSeat> Seats => _seats;

    public IReadOnlyList<BLACKJACK_V1D7_MEMBER_FINAL_SCORE_SNAPSHOT>? FinalScores
    {
        get
        {
            lock (_lock)
            {
                return _finalScores?.Select(s => s.Clone()).ToArray();
            }
        }
    }

    public BlackjackV1D7GameEngine(
        IEnumerable<RoomEngineSeat> seats,
        AssetManager assets,
        int maxRounds = 3,
        Random? rng = null)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(assets);

        MaxRounds = Math.Max(1, maxRounds);
        _rng = rng ?? Random.Shared;

        _relicIds = LoadCategoryIds(assets, "blackjack_relic_id", FallbackRelicIds);
        _shopGoodsIds = LoadCategoryIds(assets, "blackjack_shop_goods_id", FallbackShopGoodsIds);
        _cardChangeIds = LoadCategoryIds(assets, "blackjack_card_change_id", FallbackCardChangeIds);

        var normalized = new List<RoomEngineSeat>(4);
        var usedMemberIds = new HashSet<ulong>();

        foreach (var seat in seats)
        {
            if (normalized.Count >= 4)
            {
                break;
            }

            normalized.Add(seat with { SeatId = normalized.Count });
            usedMemberIds.Add(seat.MemberId);
        }

        ulong nextNpcId = NpcMemberIdBase;
        while (normalized.Count < 2)
        {
            while (usedMemberIds.Contains(nextNpcId))
            {
                nextNpcId++;
            }

            normalized.Add(new RoomEngineSeat(nextNpcId, nextNpcId, IsNpc: true, SeatId: normalized.Count));
            usedMemberIds.Add(nextNpcId);
            nextNpcId++;
        }

        _seats = normalized;
        _states = new List<BjSeatState>(_seats.Count);

        foreach (var seat in _seats)
        {
            var st = new BjSeatState { Seat = seat };
            InitializeDeck(st);
            _states.Add(st);
            _stateByMemberId[seat.MemberId] = st;
        }
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> Start()
    {
        lock (_lock)
        {
            var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>>();

            _gamePhase = BLACKJACK_V1D7_GAME_PHASE.BeforeFirstRound;
            _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.None;
            _isFinished = false;
            _gameRound = 0;
            _gameTurn = 0;
            _gameGlobalTurnIdx = 0;
            _finalScores = null;

            foreach (var st in _states)
            {
                InitializeDeck(st);
                st.DrawPile.Clear();
                st.ShownDeck.Clear();
                st.DiscardedDeck.Clear();
                st.GainedRelics.Clear();
                st.ShopItems.Clear();
                st.InitialRelicSlots.Clear();
                st.RelicSlotMaxLimit = DefaultRelicSlotMax;
                st.ScoreCap = DefaultScoreCap;
                st.HandCap = DefaultHandCap;
                st.AdditionalPoints = 0;
                st.SettleScore = 0;
                st.Hp = DefaultInitialHp;
                st.Gold = DefaultInitialGold;
                st.GoldGainDisabled = false;
                st.Points = 0;
                st.IsBust = false;
                st.StandTurn = 0;
                st.HasChosenInitialRelic = false;
                st.DecidedThisTurn = false;
                st.WantsPickThisTurn = false;
                st.IsStanding = false;
                st.FinishedShop = false;
                st.EliminatedRound = 0;
                st.MaxRoundScore = 0;
                st.RefreshCost = DefaultRefreshCost;
                st.InitialRelicRevision = 1;
            }

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGame,
                NotifyStartGame = new SCD_BLACKJACK_V1D7_NOTIFY_START_GAME(),
            }));

            foreach (var st in _states)
            {
                var picks = PickUniqueIds(_relicIds, 3);
                for (int i = 0; i < picks.Count; i++)
                {
                    st.InitialRelicSlots.Add(new BLACKJACK_V1D7_INITIAL_RELIC_SLOT_STATE
                    {
                        SlotIndex = (uint)i,
                        RelicId = picks[i],
                        RefreshUsed = 0,
                    });
                }

                if (st.Seat.IsNpc)
                {
                    AddRelic(st, picks[0]);
                    st.HasChosenInitialRelic = true;
                }
                else
                {
                    var notify = new SCD_BLACKJACK_V1D7_NOTIFY_CHOOSE_INITIAL_RELIC
                    {
                        State = BuildInitialRelicState(st),
                    };
                    notify.RelicIds.AddRange(picks);

                    events.Add(MakeNotifyEvent(st.Seat.MemberId, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                    {
                        NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ChooseInitialRelic,
                        NeedAck = true,
                        ResponseTimeoutMs = ResponseTimeoutMs,
                        NotifyChooseInitialRelic = notify,
                    }));
                }
            }

            if (_states.All(s => s.HasChosenInitialRelic))
            {
                StartRoundAndAutoAdvanceUnlocked(events);
            }

            return events;
        }
    }

    public (SCD_BLACKJACK_V1D7_OP_DATA Ack, List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> Events)
        HandleOp(ulong memberId, CSD_BLACKJACK_V1D7_OP_DATA op)
    {
        ArgumentNullException.ThrowIfNull(op);
        lock (_lock)
        {
            var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>>();
            var ack = new SCD_BLACKJACK_V1D7_OP_DATA
            {
                OpType = op.OpType,
                OpSeqId = op.OpSeqId,
                ErrCode = 0,
            };

            if (!_stateByMemberId.TryGetValue(memberId, out var st))
            {
                ack.ErrCode = 1;
                return (ack, events);
            }

            switch (op.OpType)
            {
                case BLACKJACK_V1D7_OP_TYPE.AckGeneral:
                    ack.AckGeneral = new BLACKJACK_V1D7_OP_DATA_ACK_GENERAL();
                    break;

                case BLACKJACK_V1D7_OP_TYPE.RefreshInitialRelic:
                    HandleRefreshInitialRelicUnlocked(st, op.RefreshInitialRelic, ack);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.ChooseInitialRelic:
                    HandleChooseInitialRelicUnlocked(st, op.ChooseInitialRelic, ack, events);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.DeterminePickCard:
                    HandleDeterminePickCardUnlocked(st, op.DeterminePickCard, ack, events);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.BuyGoods:
                    HandleBuyGoodsUnlocked(st, op.BuyGoods, ack);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.RefreshShop:
                    HandleRefreshShopUnlocked(st, ack);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.SetShopItemPin:
                    HandleSetShopItemPinUnlocked(st, op.SetShopItemPin, ack);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.FinishShop:
                    HandleFinishShopUnlocked(st, ack, events);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.ChooseCardGain:
                {
                    var gain = op.ChooseCardGain?.Clone() ?? new BLACKJACK_V1D7_OP_DATA_CHOOSE_CARD_GAIN();
                    foreach (uint cardId in gain.CardIds)
                    {
                        var existing = st.SortedDeck.FirstOrDefault(c => c.Id == cardId);
                        if (existing is not null)
                        {
                            var clone = existing.Clone();
                            clone.Id = st.NextCardId++;
                            st.SortedDeck.Add(clone);
                        }
                    }

                    ack.ChooseCardGain = gain;
                    ack.OutOfGameState = BuildOutOfGameState(st);
                    break;
                }

                case BLACKJACK_V1D7_OP_TYPE.ChooseCardModify:
                {
                    var modify = op.ChooseCardModify?.Clone() ?? new BLACKJACK_V1D7_OP_DATA_CHOOSE_CARD_MODIFY();
                    if (!modify.Skip)
                    {
                        var card = st.SortedDeck.FirstOrDefault(c => c.Id == modify.ToModifyCardId);
                        if (card is not null)
                        {
                            card.Enhance = (int)modify.ModifyEffectId;
                        }
                    }

                    ack.ChooseCardModify = modify;
                    ack.OutOfGameState = BuildOutOfGameState(st);
                    break;
                }

                case BLACKJACK_V1D7_OP_TYPE.ChoosePreviewCard:
                {
                    var preview = op.ChoosePreviewCard?.Clone() ?? new BLACKJACK_V1D7_OP_DATA_CHOOSE_PREVIEW_CARD();
                    if (preview.Stand && _gamePhase == BLACKJACK_V1D7_GAME_PHASE.InRound && !st.IsStanding)
                    {
                        st.IsStanding = true;
                        st.StandTurn = (uint)_gameTurn;
                    }

                    ack.ChoosePreviewCard = preview;
                    break;
                }

                case BLACKJACK_V1D7_OP_TYPE.ChooseDestroyCard:
                    ack.ChooseDestroyCard = op.ChooseDestroyCard?.Clone() ?? new BLACKJACK_V1D7_OP_DATA_CHOOSE_DESTROY_CARD();
                    ack.OutOfGameState = BuildOutOfGameState(st);
                    break;

                case BLACKJACK_V1D7_OP_TYPE.ChooseAttribute:
                    ack.ChooseAttribute = op.ChooseAttribute?.Clone() ?? new BLACKJACK_V1D7_OP_DATA_CHOOSE_ATTRIBUTE();
                    ack.OutOfGameState = BuildOutOfGameState(st);
                    break;

                default:
                    ack.ErrCode = 1;
                    break;
            }

            return (ack, events);
        }
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> ConvertSeatToNpc(ulong roleId)
    {
        lock (_lock)
        {
            var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>>();
            int idx = _seats.FindIndex(s => !s.IsNpc && s.RoleId == roleId);
            if (idx < 0)
            {
                return events;
            }

            var updated = _seats[idx] with { IsNpc = true };
            _seats[idx] = updated;
            var st = _states[idx];
            st.Seat = updated;

            if (_isFinished)
            {
                return events;
            }

            if (_gamePhase == BLACKJACK_V1D7_GAME_PHASE.BeforeFirstRound && !st.HasChosenInitialRelic)
            {
                if (st.InitialRelicSlots.Count > 0)
                {
                    AddRelic(st, st.InitialRelicSlots[0].RelicId);
                }

                st.HasChosenInitialRelic = true;
                events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.MemberChosenDone,
                    NotifyMemberChosenDone = new SCD_BLACKJACK_V1D7_NOTIFY_MEMBER_CHOSEN_DONE
                    {
                        MemberId = st.Seat.MemberId,
                    },
                }));

                if (_states.All(s => s.HasChosenInitialRelic))
                {
                    StartRoundAndAutoAdvanceUnlocked(events);
                }
            }
            else if (_gamePhase == BLACKJACK_V1D7_GAME_PHASE.InRound)
            {
                EnsureNpcTurnDecisionsUnlocked();
                if (AllActiveSeatsDecidedUnlocked())
                {
                    ResolveTurnsAndRoundsUnlocked(events);
                }
            }
            else if (_gamePhase == BLACKJACK_V1D7_GAME_PHASE.InShop && !st.IsEliminated && !st.FinishedShop)
            {
                st.FinishedShop = true;
                events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.MemberChosenDone,
                    NotifyMemberChosenDone = new SCD_BLACKJACK_V1D7_NOTIFY_MEMBER_CHOSEN_DONE
                    {
                        MemberId = st.Seat.MemberId,
                    },
                }));

                if (_states.Where(s => !s.IsEliminated).All(s => s.FinishedShop))
                {
                    events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                    {
                        NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndShopPhase,
                        NotifyEndShopPhase = new SCD_BLACKJACK_V1D7_NOTIFY_END_SHOP_PHASE(),
                    }));
                    StartRoundAndAutoAdvanceUnlocked(events);
                }
            }

            return events;
        }
    }

    public BLACKJACK_V1D7_GLOBAL_STATE BuildGlobalState()
    {
        lock (_lock)
        {
            return BuildGlobalStateUnlocked();
        }
    }

    public SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_BLACKJACK_V1D7 BuildMemberBizData(ulong memberId)
    {
        lock (_lock)
        {
            if (!_stateByMemberId.TryGetValue(memberId, out var st))
            {
                return new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_BLACKJACK_V1D7();
            }

            return new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_BLACKJACK_V1D7
            {
                InGameState = BuildInGameState(st),
                OutOfGameState = BuildOutOfGameState(st),
                RelicSet = BuildRelicSet(st),
            };
        }
    }

    public SCD_BLACKJACK_V1D7_NOTIFY_SITUATION_UPDATE BuildSituationUpdate(ulong memberId)
    {
        lock (_lock)
        {
            var update = new SCD_BLACKJACK_V1D7_NOTIFY_SITUATION_UPDATE
            {
                MemberId = memberId,
                GlobalState = BuildGlobalStateUnlocked(),
            };

            if (_stateByMemberId.TryGetValue(memberId, out var st))
            {
                update.InGameState = BuildInGameState(st);
                update.OutOfGameState = BuildOutOfGameState(st);
                update.RelicSet = BuildRelicSet(st);
            }

            return update;
        }
    }

    private void HandleRefreshInitialRelicUnlocked(
        BjSeatState st,
        BLACKJACK_V1D7_OP_DATA_REFRESH_INITIAL_RELIC? req,
        SCD_BLACKJACK_V1D7_OP_DATA ack)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.BeforeFirstRound || st.HasChosenInitialRelic || req is null)
        {
            ack.ErrCode = 1;
            return;
        }

        var slot = st.InitialRelicSlots.FirstOrDefault(s => s.SlotIndex == req.SlotIndex);
        if (slot is null)
        {
            ack.ErrCode = 1;
            return;
        }

        uint totalUsed = (uint)st.InitialRelicSlots.Sum(s => (int)s.RefreshUsed);
        if (totalUsed >= DefaultInitialRelicRefreshLimit)
        {
            ack.ErrCode = 2;
            return;
        }

        var currentIds = st.InitialRelicSlots.Select(s => s.RelicId).ToHashSet();
        var candidates = _relicIds.Where(id => !currentIds.Contains(id)).ToList();
        int newRelicId = candidates.Count > 0
            ? candidates[_rng.Next(candidates.Count)]
            : _relicIds[_rng.Next(_relicIds.Length)];

        slot.RelicId = newRelicId;
        slot.RefreshUsed++;
        st.InitialRelicRevision++;

        ack.RefreshInitialRelic = new BLACKJACK_V1D7_OP_RESULT_REFRESH_INITIAL_RELIC
        {
            RefreshedSlotIndex = slot.SlotIndex,
            State = BuildInitialRelicState(st),
        };
    }

    private void HandleChooseInitialRelicUnlocked(
        BjSeatState st,
        BLACKJACK_V1D7_OP_DATA_CHOOSE_INITIAL_RELIC? req,
        SCD_BLACKJACK_V1D7_OP_DATA ack,
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.BeforeFirstRound || st.HasChosenInitialRelic || req is null)
        {
            ack.ErrCode = 1;
            return;
        }

        if (!st.InitialRelicSlots.Any(s => s.RelicId == req.RelicId))
        {
            ack.ErrCode = 1;
            return;
        }

        AddRelic(st, req.RelicId);
        st.HasChosenInitialRelic = true;
        ack.ChooseInitialRelic = new BLACKJACK_V1D7_OP_DATA_CHOOSE_INITIAL_RELIC { RelicId = req.RelicId };

        events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
        {
            NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.MemberChosenDone,
            NotifyMemberChosenDone = new SCD_BLACKJACK_V1D7_NOTIFY_MEMBER_CHOSEN_DONE
            {
                MemberId = st.Seat.MemberId,
            },
        }));

        if (_states.All(s => s.HasChosenInitialRelic))
        {
            StartRoundAndAutoAdvanceUnlocked(events);
        }
    }

    private void HandleDeterminePickCardUnlocked(
        BjSeatState st,
        BLACKJACK_V1D7_OP_DATA_DETERMINE_PICK_CARD? req,
        SCD_BLACKJACK_V1D7_OP_DATA ack,
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.InRound || st.IsEliminated || st.IsStanding || st.IsBust || req is null)
        {
            ack.ErrCode = 1;
            return;
        }

        st.DecidedThisTurn = true;
        st.WantsPickThisTurn = req.Pick;

        ack.DeterminePickCard = new BLACKJACK_V1D7_OP_DATA_DETERMINE_PICK_CARD { Pick = req.Pick };

        events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
        {
            NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.DeterminePickCardResult,
            NotifyDeterminePickCardResult = new SCD_BLACKJACK_V1D7_NOTIFY_DETERMINE_PICK_CARD_RESULT
            {
                MemberId = st.Seat.MemberId,
                Pick = req.Pick,
            },
        }));

        EnsureNpcTurnDecisionsUnlocked();
        if (AllActiveSeatsDecidedUnlocked())
        {
            ResolveTurnsAndRoundsUnlocked(events);
        }
    }

    private void HandleBuyGoodsUnlocked(
        BjSeatState st,
        BLACKJACK_V1D7_OP_DATA_BUY_GOODS? req,
        SCD_BLACKJACK_V1D7_OP_DATA ack)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.InShop || st.IsEliminated || req?.ShopItem is null)
        {
            ack.ErrCode = 1;
            return;
        }

        var item = st.ShopItems.FirstOrDefault(i =>
            (req.ShopItem.ShelfItemId != 0 && i.ShelfItemId == req.ShopItem.ShelfItemId) ||
            (i.SlotIndex == req.ShopItem.SlotIndex && (req.ShopItem.GoodsId == 0 || i.GoodsId == req.ShopItem.GoodsId)));

        if (item is null)
        {
            ack.ErrCode = 1;
            return;
        }

        if (st.Gold < item.FinalPrice)
        {
            ack.ErrCode = 2;
            return;
        }

        st.Gold -= item.FinalPrice;
        ApplyShopPurchase(st, item);
        st.ShopItems.Remove(item);

        ack.BuyGoods = new BLACKJACK_V1D7_OP_DATA_BUY_GOODS { ShopItem = item.Clone() };
        ack.OutOfGameState = BuildOutOfGameState(st);
    }

    private void HandleRefreshShopUnlocked(BjSeatState st, SCD_BLACKJACK_V1D7_OP_DATA ack)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.InShop || st.IsEliminated)
        {
            ack.ErrCode = 1;
            return;
        }

        if (st.Gold < st.RefreshCost)
        {
            ack.ErrCode = 2;
            return;
        }

        st.Gold -= st.RefreshCost;
        GenerateShopItems(st, preservePinned: true);
        st.RefreshCost = Math.Min(st.RefreshCost + 1, 5u);

        ack.RefreshShop = new BLACKJACK_V1D7_OP_DATA_REFRESH_SHOP();
        ack.OutOfGameState = BuildOutOfGameState(st);
    }

    private void HandleSetShopItemPinUnlocked(
        BjSeatState st,
        BLACKJACK_V1D7_OP_DATA_SET_SHOP_ITEM_PIN? req,
        SCD_BLACKJACK_V1D7_OP_DATA ack)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.InShop || st.IsEliminated || req?.ShopItem is null)
        {
            ack.ErrCode = 1;
            return;
        }

        var item = st.ShopItems.FirstOrDefault(i =>
            (req.ShopItem.ShelfItemId != 0 && i.ShelfItemId == req.ShopItem.ShelfItemId) ||
            i.SlotIndex == req.ShopItem.SlotIndex);

        if (item is null)
        {
            ack.ErrCode = 1;
            return;
        }

        item.Pinned = req.Pinned;
        ack.SetShopItemPin = new BLACKJACK_V1D7_OP_DATA_SET_SHOP_ITEM_PIN
        {
            ShopItem = item.Clone(),
            Pinned = item.Pinned,
        };
        ack.OutOfGameState = BuildOutOfGameState(st);
    }

    private void HandleFinishShopUnlocked(
        BjSeatState st,
        SCD_BLACKJACK_V1D7_OP_DATA ack,
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.InShop)
        {
            ack.ErrCode = 1;
            return;
        }

        st.FinishedShop = true;
        ack.FinishShop = new BLACKJACK_V1D7_OP_DATA_FINISH_SHOP();
        ack.OutOfGameState = BuildOutOfGameState(st);

        events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
        {
            NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.MemberChosenDone,
            NotifyMemberChosenDone = new SCD_BLACKJACK_V1D7_NOTIFY_MEMBER_CHOSEN_DONE
            {
                MemberId = st.Seat.MemberId,
            },
        }));

        if (_states.Where(s => !s.IsEliminated).All(s => s.FinishedShop))
        {
            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndShopPhase,
                NotifyEndShopPhase = new SCD_BLACKJACK_V1D7_NOTIFY_END_SHOP_PHASE(),
            }));

            StartRoundAndAutoAdvanceUnlocked(events);
        }
    }

    private void StartRoundAndAutoAdvanceUnlocked(
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        while (!_isFinished)
        {
            _gameRound++;
            _gameTurn = 1;
            _gameGlobalTurnIdx++;
            _gamePhase = BLACKJACK_V1D7_GAME_PHASE.InRound;
            _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.FirstTurn;

            foreach (var st in _states)
            {
                st.ShownDeck.Clear();
                st.DiscardedDeck.Clear();
                st.StandTurn = 0;
                st.IsBust = false;
                st.IsStanding = st.IsEliminated;
                st.DecidedThisTurn = false;
                st.WantsPickThisTurn = false;
                st.FinishedShop = false;
                st.Points = 0;

                st.DrawPile.Clear();
                st.DrawPile.AddRange(st.SortedDeck.Select(c => c.Clone()));
                Shuffle(st.DrawPile, _rng);
                for (int i = 0; i < st.DrawPile.Count; i++)
                {
                    st.DrawPile[i].IngameDeckIdx = (uint)i;
                }

                if (!st.IsEliminated)
                {
                    DrawOpeningCard(st);
                    DrawOpeningCard(st);
                    RecalculatePoints(st);
                    if (st.IsBust || st.ShownDeck.Count >= st.HandCap)
                    {
                        st.IsStanding = true;
                        st.StandTurn = (uint)_gameTurn;
                    }
                }
            }

            var startRoundNotify = new SCD_BLACKJACK_V1D7_NOTIFY_START_GAME_ROUND
            {
                GlobalState = BuildGlobalStateUnlocked(),
            };
            foreach (var st in _states)
            {
                startRoundNotify.Members.Add(BuildMemberSnapshot(st));
            }

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGameRound,
                NotifyStartGameRound = startRoundNotify,
            }));

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGameTurn,
                NotifyStartGameTurn = new SCD_BLACKJACK_V1D7_NOTIFY_START_GAME_TURN
                {
                    GameRound = _gameRound,
                    GameTurn = _gameTurn,
                },
            }));

            PromptTurnDecisionsUnlocked(events);
            if (!AllActiveSeatsDecidedUnlocked())
            {
                return;
            }

            ResolveTurnsAndRoundsUnlocked(events);
            if (_gamePhase != BLACKJACK_V1D7_GAME_PHASE.InShop ||
                !_states.Where(s => !s.IsEliminated).All(s => s.FinishedShop))
            {
                return;
            }

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndShopPhase,
                NotifyEndShopPhase = new SCD_BLACKJACK_V1D7_NOTIFY_END_SHOP_PHASE(),
            }));
        }
    }

    private void ResolveTurnsAndRoundsUnlocked(
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        while (!_isFinished && _gamePhase == BLACKJACK_V1D7_GAME_PHASE.InRound)
        {
            _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.ShowCard;
            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartShowCardPhase,
                NotifyStartShowCardPhase = new SCD_BLACKJACK_V1D7_NOTIFY_START_SHOW_CARD_PHASE(),
            }));

            foreach (var st in _states)
            {
                if (st.IsEliminated || st.IsStanding || st.IsBust || !st.DecidedThisTurn)
                {
                    continue;
                }

                bool pick = st.WantsPickThisTurn;
                st.DecidedThisTurn = false;
                st.WantsPickThisTurn = false;

                if (!pick)
                {
                    st.IsStanding = true;
                    st.StandTurn = (uint)_gameTurn;
                    continue;
                }

                var card = DrawCardFromPile(st);
                if (card is null)
                {
                    st.IsStanding = true;
                    st.StandTurn = (uint)_gameTurn;
                    continue;
                }

                events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.PreShowCard,
                    NotifyPreShowCard = new SCD_BLACKJACK_V1D7_NOTIFY_PRE_SHOW_CARD
                    {
                        MemberId = st.Seat.MemberId,
                    },
                }));

                events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ShowCard,
                    NotifyShowCard = new SCD_BLACKJACK_V1D7_NOTIFY_SHOW_CARD
                    {
                        MemberId = st.Seat.MemberId,
                        Card = card.Clone(),
                    },
                }));

                st.ShownDeck.Add(card);
                RecalculatePoints(st);
                if (st.IsBust || st.ShownDeck.Count >= st.HandCap)
                {
                    st.IsStanding = true;
                    st.StandTurn = (uint)_gameTurn;
                }

                var delta = new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_BLACKJACK_V1D7_DELTA
                {
                    InGameState = new BLACKJACK_V1D7_PLAYER_IN_GAME_STATE_DELTA
                    {
                        PointInfo = new BLACKJACK_V1D7_PLAYER_IN_GAME_POINT_INFO_DELTA
                        {
                            Points = st.Points,
                            ScoreCap = st.ScoreCap,
                            AdditionalPoints = st.AdditionalPoints,
                            StandTurn = st.StandTurn,
                            HandCap = st.HandCap,
                            IsBust = st.IsBust,
                        },
                        CardDeck = new BLACKJACK_V1D7_PLAYER_CARD_DECK_IN_GAME_DELTA
                        {
                            ShownDeck = new BLACKJACK_V1D7_SHOWN_DECK_CHANGES
                            {
                                Changes =
                                {
                                    new BLACKJACK_V1D7_SHOWN_DECK_CHANGE
                                    {
                                        ChangeType = BLACKJACK_V1D7_ORDERED_COLLECTION_CHANGE_TYPE.Add,
                                        Index = (uint)(st.ShownDeck.Count - 1),
                                        Card = card.Clone(),
                                    },
                                },
                            },
                            Summary = new BLACKJACK_V1D7_CARD_DECK_SUMMARY_DELTA
                            {
                                TotalCards = (uint)st.SortedDeck.Count,
                                RemainingCards = (uint)st.DrawPile.Count,
                            },
                        },
                    },
                };

                events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.ShowCardResolved,
                    NotifyShowCardResolved = new SCD_BLACKJACK_V1D7_NOTIFY_SHOW_CARD_RESOLVED
                    {
                        MemberId = st.Seat.MemberId,
                        CardId = card.Id,
                        DeltaData = delta,
                    },
                }));
            }

            var endShowNotify = new SCD_BLACKJACK_V1D7_NOTIFY_END_SHOW_CARD_PHASE
            {
                GlobalState = BuildGlobalStateUnlocked(),
            };
            foreach (var st in _states)
            {
                endShowNotify.Members.Add(BuildMemberSnapshot(st));
            }

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndShowCardPhase,
                NotifyEndShowCardPhase = endShowNotify,
            }));

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndGameTurn,
                NotifyEndGameTurn = new SCD_BLACKJACK_V1D7_NOTIFY_END_GAME_TURN(),
            }));

            bool anyActive = _states.Any(s => !s.IsEliminated && !s.IsStanding && !s.IsBust);
            if (!anyActive)
            {
                SettleRoundUnlocked(events);
                return;
            }

            _gameTurn++;
            _gameGlobalTurnIdx++;
            _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.NormalTurn;

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGameTurn,
                NotifyStartGameTurn = new SCD_BLACKJACK_V1D7_NOTIFY_START_GAME_TURN
                {
                    GameRound = _gameRound,
                    GameTurn = _gameTurn,
                },
            }));

            PromptTurnDecisionsUnlocked(events);
            if (!AllActiveSeatsDecidedUnlocked())
            {
                return;
            }
        }
    }

    private void SettleRoundUnlocked(
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.Settlement;
        events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
        {
            NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartRoundSettlePhase,
            NotifyStartRoundSettlePhase = new SCD_BLACKJACK_V1D7_NOTIFY_START_ROUND_SETTLE_PHASE(),
        }));

        var aliveNonBust = _states
            .Where(s => !s.IsEliminated && !s.IsBust)
            .OrderByDescending(s => s.Points)
            .ThenBy(s => s.ShownDeck.Count)
            .ThenBy(s => s.Seat.SeatId)
            .ToList();

        var aliveBust = _states
            .Where(s => !s.IsEliminated && s.IsBust)
            .OrderBy(s => s.Points)
            .ThenBy(s => s.Seat.SeatId)
            .ToList();

        var results = new List<BLACKJACK_V1D7_MEMBER_ROUND_SETTLEMENT_SNAPSHOT>(_states.Count);
        uint rank = 1;

        foreach (var st in aliveNonBust)
        {
            int rankBonus = Math.Max(0, 4 - (int)rank);
            int goldDelta = st.GoldGainDisabled ? 0 : 5 + rankBonus;
            st.Gold = (uint)Math.Max(0, (int)st.Gold + goldDelta);
            st.SettleScore += st.Points;
            st.MaxRoundScore = Math.Max(st.MaxRoundScore, st.Points);

            results.Add(new BLACKJACK_V1D7_MEMBER_ROUND_SETTLEMENT_SNAPSHOT
            {
                MemberId = st.Seat.MemberId,
                ResultKind = BLACKJACK_V1D7_ROUND_SETTLEMENT_RESULT_KIND.Ranked,
                Rank = rank,
                GoldDelta = goldDelta,
                HpDelta = 0,
                InGamePointInfo = BuildInGamePointInfo(st),
                OutGamePointInfo = BuildOutOfGamePointInfo(st),
                EliminatedRound = st.EliminatedRound,
            });
            rank++;
        }

        foreach (var st in aliveBust)
        {
            int goldDelta = st.GoldGainDisabled ? 0 : 5;
            st.Gold = (uint)Math.Max(0, (int)st.Gold + goldDelta);
            int hpDelta = st.Hp > 0 ? -1 : 0;
            if (st.Hp > 0)
            {
                st.Hp--;
            }

            if (st.Hp == 0 && st.EliminatedRound == 0)
            {
                st.EliminatedRound = (uint)_gameRound;
            }

            results.Add(new BLACKJACK_V1D7_MEMBER_ROUND_SETTLEMENT_SNAPSHOT
            {
                MemberId = st.Seat.MemberId,
                ResultKind = BLACKJACK_V1D7_ROUND_SETTLEMENT_RESULT_KIND.Bust,
                Rank = rank,
                GoldDelta = goldDelta,
                HpDelta = hpDelta,
                InGamePointInfo = BuildInGamePointInfo(st),
                OutGamePointInfo = BuildOutOfGamePointInfo(st),
                EliminatedRound = st.EliminatedRound,
            });
            rank++;
        }

        foreach (var st in _states.Where(s => s.IsEliminated && !aliveBust.Contains(s)))
        {
            results.Add(new BLACKJACK_V1D7_MEMBER_ROUND_SETTLEMENT_SNAPSHOT
            {
                MemberId = st.Seat.MemberId,
                ResultKind = BLACKJACK_V1D7_ROUND_SETTLEMENT_RESULT_KIND.None,
                Rank = rank++,
                GoldDelta = 0,
                HpDelta = 0,
                InGamePointInfo = BuildInGamePointInfo(st),
                OutGamePointInfo = BuildOutOfGamePointInfo(st),
                EliminatedRound = st.EliminatedRound,
            });
        }

        _roundPhase = BLACKJACK_V1D7_ROUND_PHASE.RoundOver;
        var endSettleNotify = new SCD_BLACKJACK_V1D7_NOTIFY_END_ROUND_SETTLE_PHASE
        {
            GlobalState = BuildGlobalStateUnlocked(),
        };
        endSettleNotify.Results.AddRange(results);

        events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
        {
            NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndRoundSettlePhase,
            NotifyEndRoundSettlePhase = endSettleNotify,
        }));

        events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
        {
            NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndGameRound,
            NotifyEndGameRound = new SCD_BLACKJACK_V1D7_NOTIFY_END_GAME_ROUND(),
        }));

        int aliveCount = _states.Count(s => !s.IsEliminated);
        if (_gameRound >= MaxRounds || aliveCount <= 1)
        {
            _gamePhase = BLACKJACK_V1D7_GAME_PHASE.FinalSettlement;
            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartGameSettlePhase,
                NotifyStartGameSettlePhase = new SCD_BLACKJACK_V1D7_NOTIFY_START_GAME_SETTLE_PHASE(),
            }));

            var orderedFinal = _states
                .OrderBy(s => s.IsEliminated ? 1 : 0)
                .ThenByDescending(s => s.EliminatedRound)
                .ThenByDescending(s => s.SettleScore)
                .ThenByDescending(s => s.Hp)
                .ThenByDescending(s => s.Gold)
                .ThenBy(s => s.Seat.SeatId)
                .ToList();

            var finalScores = new List<BLACKJACK_V1D7_MEMBER_FINAL_SCORE_SNAPSHOT>(orderedFinal.Count);
            for (int i = 0; i < orderedFinal.Count; i++)
            {
                var s = orderedFinal[i];
                finalScores.Add(new BLACKJACK_V1D7_MEMBER_FINAL_SCORE_SNAPSHOT
                {
                    MemberId = s.Seat.MemberId,
                    FinalRank = (uint)(i + 1),
                    IsEliminated = s.IsEliminated,
                    EliminatedRound = s.EliminatedRound,
                    IsTrustee = false,
                    PointInfo = BuildOutOfGamePointInfo(s),
                    MaxRoundScore = s.MaxRoundScore,
                });
            }

            _finalScores = finalScores.Select(f => f.Clone()).ToList();
            _gamePhase = BLACKJACK_V1D7_GAME_PHASE.GameOver;
            _isFinished = true;

            var endGameNotify = new SCD_BLACKJACK_V1D7_NOTIFY_END_GAME_SETTLE_PHASE
            {
                GlobalState = BuildGlobalStateUnlocked(),
            };
            endGameNotify.Scores.AddRange(finalScores);

            events.Add(MakeNotifyEvent(null, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
            {
                NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.EndGameSettlePhase,
                NotifyEndGameSettlePhase = endGameNotify,
            }));
            return;
        }

        _gamePhase = BLACKJACK_V1D7_GAME_PHASE.InShop;
        foreach (var st in _states)
        {
            if (st.IsEliminated)
            {
                st.FinishedShop = true;
                continue;
            }

            st.FinishedShop = false;
            st.RefreshCost = DefaultRefreshCost;
            GenerateShopItems(st, preservePinned: false);

            if (st.Seat.IsNpc)
            {
                st.FinishedShop = true;
            }
            else
            {
                var shopNotify = new SCD_BLACKJACK_V1D7_NOTIFY_START_SHOP_PHASE
                {
                    GlobalState = BuildGlobalStateUnlocked(),
                    OutOfGameState = BuildOutOfGameState(st),
                    RefreshCost = st.RefreshCost,
                };
                shopNotify.ShopItems.AddRange(st.ShopItems.Select(i => i.Clone()));

                events.Add(MakeNotifyEvent(st.Seat.MemberId, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.StartShopPhase,
                    NotifyStartShopPhase = shopNotify,
                }));
            }
        }
    }

    private void PromptTurnDecisionsUnlocked(
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>> events)
    {
        foreach (var st in _states)
        {
            if (st.IsEliminated || st.IsStanding || st.IsBust)
            {
                continue;
            }

            st.DecidedThisTurn = false;
            st.WantsPickThisTurn = false;

            if (st.Seat.IsNpc)
            {
                st.DecidedThisTurn = true;
                st.WantsPickThisTurn = st.Points < 17 && st.ShownDeck.Count < st.HandCap;
            }
            else
            {
                events.Add(MakeNotifyEvent(st.Seat.MemberId, new SCD_BLACKJACK_V1D7_NOTIFY_DATA
                {
                    NotifyType = SCD_BLACKJACK_V1D7_NOTIFY_TYPE.DeterminePickCard,
                    NeedAck = true,
                    ResponseTimeoutMs = ResponseTimeoutMs,
                    NotifyDeterminePickCard = new SCD_BLACKJACK_V1D7_NOTIFY_DETERMINE_PICK_CARD
                    {
                        Forced = false,
                        Pick = false,
                    },
                }));
            }
        }
    }

    private void EnsureNpcTurnDecisionsUnlocked()
    {
        foreach (var st in _states)
        {
            if (st.Seat.IsNpc && !st.IsEliminated && !st.IsStanding && !st.IsBust && !st.DecidedThisTurn)
            {
                st.DecidedThisTurn = true;
                st.WantsPickThisTurn = st.Points < 17 && st.ShownDeck.Count < st.HandCap;
            }
        }
    }

    private bool AllActiveSeatsDecidedUnlocked() =>
        _states.Where(s => !s.IsEliminated && !s.IsStanding && !s.IsBust).All(s => s.DecidedThisTurn);

    private void InitializeDeck(BjSeatState st)
    {
        st.SortedDeck.Clear();
        uint id = 1;
        for (int suit = 1; suit <= 4; suit++)
        {
            for (uint rank = 1; rank <= 13; rank++)
            {
                st.SortedDeck.Add(new BLACKJACK_V1D7_CARD
                {
                    Id = id,
                    OriId = id,
                    Rank = rank,
                    Suit = suit,
                    Enhance = 0,
                    CalcRank = rank == 1 ? 11u : Math.Min(rank, 10u),
                    IngameDeckIdx = id - 1,
                });
                id++;
            }
        }

        st.NextCardId = id;
    }

    private void DrawOpeningCard(BjSeatState st)
    {
        var card = DrawCardFromPile(st);
        if (card is not null)
        {
            st.ShownDeck.Add(card);
        }
    }

    private BLACKJACK_V1D7_CARD? DrawCardFromPile(BjSeatState st)
    {
        if (st.DrawPile.Count == 0 && st.DiscardedDeck.Count > 0)
        {
            st.DrawPile.AddRange(st.DiscardedDeck);
            st.DiscardedDeck.Clear();
            Shuffle(st.DrawPile, _rng);
        }

        if (st.DrawPile.Count == 0)
        {
            return null;
        }

        var card = st.DrawPile[0];
        st.DrawPile.RemoveAt(0);
        return card;
    }

    private static void RecalculatePoints(BjSeatState st)
    {
        int total = (int)st.AdditionalPoints;
        int aces = 0;

        foreach (var card in st.ShownDeck)
        {
            if (card.Rank == 1)
            {
                total += 11;
                aces++;
            }
            else
            {
                total += (int)Math.Min(card.Rank, 10u);
            }
        }

        while (total > st.ScoreCap && aces > 0)
        {
            total -= 10;
            aces--;
        }

        st.Points = (uint)Math.Max(0, total);
        st.IsBust = st.Points > st.ScoreCap;
    }

    private void AddRelic(BjSeatState st, int relicId)
    {
        if (st.GainedRelics.Count >= st.RelicSlotMaxLimit)
        {
            return;
        }

        st.GainedRelics.Add(new BLACKJACK_V1D7_RELIC { RelicId = relicId });
    }

    private void GenerateShopItems(BjSeatState st, bool preservePinned)
    {
        var keptBySlot = new Dictionary<uint, BLACKJACK_V1D7_SHOP_ITEM_INFO>();
        if (preservePinned)
        {
            foreach (var existing in st.ShopItems.Where(i => i.Pinned))
            {
                keptBySlot[existing.SlotIndex] = existing;
            }
        }

        st.ShopItems.Clear();
        for (uint slot = 0; slot < 4; slot++)
        {
            if (keptBySlot.TryGetValue(slot, out var pinned))
            {
                st.ShopItems.Add(pinned);
                continue;
            }

            int goodsId = _shopGoodsIds[_rng.Next(_shopGoodsIds.Length)];
            int slotType = (int)(slot % 3) + 1; // 1=relic, 2=card pack, 3=card change
            int itemId = slotType switch
            {
                1 => _relicIds[_rng.Next(_relicIds.Length)],
                3 => _cardChangeIds[_rng.Next(_cardChangeIds.Length)],
                _ => goodsId,
            };
            uint price = slotType == 1 ? 5u : 3u;

            st.ShopItems.Add(new BLACKJACK_V1D7_SHOP_ITEM_INFO
            {
                SlotType = slotType,
                GoodsId = goodsId,
                ItemId = itemId,
                SlotIndex = slot,
                Pinned = false,
                DiscountAmount = 0,
                OriginalPrice = price,
                FinalPrice = price,
                ShelfItemId = st.NextShelfItemId++,
            });
        }
    }

    private void ApplyShopPurchase(BjSeatState st, BLACKJACK_V1D7_SHOP_ITEM_INFO item)
    {
        switch (item.SlotType)
        {
            case 1:
                AddRelic(st, item.ItemId > 0 ? item.ItemId : _relicIds[_rng.Next(_relicIds.Length)]);
                break;

            case 2:
            {
                uint id = st.NextCardId++;
                uint rank = (uint)_rng.Next(1, 14);
                int suit = _rng.Next(1, 5);
                st.SortedDeck.Add(new BLACKJACK_V1D7_CARD
                {
                    Id = id,
                    OriId = id,
                    Rank = rank,
                    Suit = suit,
                    Enhance = 0,
                    CalcRank = rank == 1 ? 11u : Math.Min(rank, 10u),
                    IngameDeckIdx = (uint)st.SortedDeck.Count,
                });
                break;
            }

            case 3:
                if (st.SortedDeck.Count > 0)
                {
                    st.SortedDeck[0].Enhance = item.ItemId;
                }
                break;
        }
    }

    private RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7> MakeNotifyEvent(
        ulong? targetMemberId, SCD_BLACKJACK_V1D7_NOTIFY_DATA notifyData)
    {
        return new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7>(
            targetMemberId,
            new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_BLACKJACK_V1D7
            {
                GlobalState = BuildGlobalStateUnlocked(),
                NotifyData = notifyData,
            });
    }

    private BLACKJACK_V1D7_GLOBAL_STATE BuildGlobalStateUnlocked()
    {
        var state = new BLACKJACK_V1D7_GLOBAL_STATE
        {
            GameRound = _gameRound,
            GameTurn = _gameTurn,
            GamePhase = _gamePhase,
            RoundPhase = _roundPhase,
            GameGlobalTurnIdx = _gameGlobalTurnIdx,
            DealerMemberId = _seats[0].MemberId,
        };
        foreach (var seat in _seats)
        {
            state.SeatMemberIds.Add(seat.MemberId);
        }

        return state;
    }

    private static BLACKJACK_V1D7_INITIAL_RELIC_CHOICE_STATE BuildInitialRelicState(BjSeatState st)
    {
        var state = new BLACKJACK_V1D7_INITIAL_RELIC_CHOICE_STATE
        {
            Revision = st.InitialRelicRevision,
            RefreshLimit = DefaultInitialRelicRefreshLimit,
        };
        state.Slots.AddRange(st.InitialRelicSlots.Select(s => s.Clone()));
        return state;
    }

    private static BLACKJACK_V1D7_MEMBER_IN_GAME_SNAPSHOT BuildMemberSnapshot(BjSeatState st) => new()
    {
        MemberId = st.Seat.MemberId,
        InGameState = BuildInGameState(st),
    };

    private static BLACKJACK_V1D7_PLAYER_IN_GAME_POINT_INFO BuildInGamePointInfo(BjSeatState st) => new()
    {
        Points = st.Points,
        ScoreCap = st.ScoreCap,
        AdditionalPoints = st.AdditionalPoints,
        StandTurn = st.StandTurn,
        HandCap = st.HandCap,
        IsBust = st.IsBust,
    };

    private static BLACKJACK_V1D7_PLAYER_OUT_OF_GAME_POINT_INFO BuildOutOfGamePointInfo(BjSeatState st) => new()
    {
        ScoreCap = st.ScoreCap,
        AdditionalPoints = st.AdditionalPoints,
        SettleScore = st.SettleScore,
        Hp = st.Hp,
        Gold = st.Gold,
        GoldGainDisabled = st.GoldGainDisabled,
    };

    private static BLACKJACK_V1D7_PLAYER_IN_GAME_STATE BuildInGameState(BjSeatState st)
    {
        var summary = new BLACKJACK_V1D7_CARD_DECK_SUMMARY
        {
            TotalCards = (uint)st.SortedDeck.Count,
            RemainingCards = (uint)st.DrawPile.Count,
        };
        summary.RemainingDeckSorted.AddRange(st.DrawPile.OrderBy(c => c.Id).Select(c => c.Clone()));
        summary.DiscardedDeck.AddRange(st.DiscardedDeck.Select(c => c.Clone()));

        var cardDeck = new BLACKJACK_V1D7_PLAYER_CARD_DECK_IN_GAME
        {
            Summary = summary,
        };
        cardDeck.ShownDeck.AddRange(st.ShownDeck.Select(c => c.Clone()));

        return new BLACKJACK_V1D7_PLAYER_IN_GAME_STATE
        {
            PointInfo = BuildInGamePointInfo(st),
            CardDeck = cardDeck,
        };
    }

    private static BLACKJACK_V1D7_PLAYER_OUT_OF_GAME_STATE BuildOutOfGameState(BjSeatState st)
    {
        var shopInfo = new BLACKJACK_V1D7_PLAYER_SHOP_INFO
        {
            RefreshCost = st.RefreshCost,
        };
        shopInfo.CurrentShopItems.AddRange(st.ShopItems.Select(i => i.Clone()));

        var outState = new BLACKJACK_V1D7_PLAYER_OUT_OF_GAME_STATE
        {
            PointInfo = BuildOutOfGamePointInfo(st),
            ShopInfo = shopInfo,
        };
        outState.SortedDeck.AddRange(st.SortedDeck.Select(c => c.Clone()));
        return outState;
    }

    private static BLACKJACK_V1D7_PLAYER_RELIC_SET BuildRelicSet(BjSeatState st)
    {
        var relicSet = new BLACKJACK_V1D7_PLAYER_RELIC_SET
        {
            RelicSlotMaxLimit = st.RelicSlotMaxLimit,
            RelicSlotUsedLimit = (uint)st.GainedRelics.Count,
        };
        relicSet.GainedRelics.AddRange(st.GainedRelics.Select(r => r.Clone()));
        return relicSet;
    }

    private List<int> PickUniqueIds(int[] pool, int count)
    {
        var copy = pool.ToList();
        Shuffle(copy, _rng);
        return copy.Take(Math.Min(count, copy.Count)).ToList();
    }

    private static int[] LoadCategoryIds(AssetManager assets, string category, int[] fallback)
    {
        if (assets.StrIdNumCategories.TryGetValue(category, out var dict) && dict.Count > 0)
        {
            var ids = dict.Values.Where(v => v > 0).Distinct().OrderBy(v => v).ToArray();
            if (ids.Length > 0)
            {
                return ids;
            }
        }

        return fallback;
    }

    private static void Shuffle<T>(List<T> list, Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}

public sealed class DemoGameEngine
{
    private const int ChooseNumMin = 1;
    private const int ChooseNumMax = 100;
    private const long TurnTimeoutMs = 30_000;
    private const ulong NpcMemberIdBase = 920_000_001UL;

    private readonly object _lock = new();
    private readonly Random _rng;
    private readonly List<RoomEngineSeat> _seats;
    private readonly HashSet<ulong> _seatMemberIds = [];
    private readonly Dictionary<ulong, int> _totalScores = new();
    private readonly Dictionary<ulong, int> _curChoices = new();
    private readonly Dictionary<ulong, bool> _curAutoChosen = new();
    private readonly List<DEMO_GAME_ROUND_RESULT> _history = [];

    private DEMO_GAME_PHASE _phase = DEMO_GAME_PHASE.WaitingStart;
    private int _roundNo;
    private bool _isFinished;
    private long _deadlineMs;
    private DEMO_GAME_GAME_END? _lastGameEnd;

    public DEMO_GAME_PHASE Phase
    {
        get { lock (_lock) return _phase; }
    }

    public int RoundNo
    {
        get { lock (_lock) return _roundNo; }
    }

    public int MaxRounds { get; }

    public bool IsFinished
    {
        get { lock (_lock) return _isFinished; }
    }

    public IReadOnlyList<RoomEngineSeat> Seats => _seats;

    public DEMO_GAME_GAME_END? LastGameEnd
    {
        get { lock (_lock) return _lastGameEnd?.Clone(); }
    }

    public DemoGameEngine(IEnumerable<RoomEngineSeat> seats, int maxRounds = 3, Random? rng = null)
    {
        ArgumentNullException.ThrowIfNull(seats);
        MaxRounds = Math.Max(1, maxRounds);
        _rng = rng ?? Random.Shared;

        var normalized = new List<RoomEngineSeat>();
        foreach (var seat in seats)
        {
            normalized.Add(seat with { SeatId = normalized.Count });
            _seatMemberIds.Add(seat.MemberId);
            _totalScores[seat.MemberId] = 0;
        }

        if (normalized.Count == 0)
        {
            normalized.Add(new RoomEngineSeat(NpcMemberIdBase, NpcMemberIdBase, IsNpc: true, SeatId: 0));
            _seatMemberIds.Add(NpcMemberIdBase);
            _totalScores[NpcMemberIdBase] = 0;
        }

        _seats = normalized;
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>> Start()
    {
        lock (_lock)
        {
            _roundNo = 1;
            _phase = DEMO_GAME_PHASE.Choosing;
            _isFinished = false;
            _lastGameEnd = null;
            _history.Clear();
            _curChoices.Clear();
            _curAutoChosen.Clear();

            foreach (var seat in _seats)
            {
                _totalScores[seat.MemberId] = 0;
            }

            _deadlineMs = NowMs() + TurnTimeoutMs;
            return
            [
                new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>(
                    null,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                    {
                        RoundStart = new DEMO_GAME_ROUND_START
                        {
                            RoundNo = _roundNo,
                            ChooseNumMin = ChooseNumMin,
                            ChooseNumMax = ChooseNumMax,
                            ChooseDeadlineMs = _deadlineMs,
                        },
                    }),
            ];
        }
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>> HandleOp(
        ulong memberId, CSD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME op)
    {
        ArgumentNullException.ThrowIfNull(op);
        lock (_lock)
        {
            var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>>();

            if (op.OpType == DEMO_GAME_OP_TYPE.QueryHistory)
            {
                var history = new DEMO_GAME_HISTORY();
                history.Rounds.AddRange(_history.Select(r => r.Clone()));
                events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>(
                    memberId,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                    {
                        History = history,
                    }));
                return events;
            }

            if (op.OpType != DEMO_GAME_OP_TYPE.ChooseNum ||
                _isFinished ||
                _phase != DEMO_GAME_PHASE.Choosing ||
                !_seatMemberIds.Contains(memberId))
            {
                return events;
            }

            if (op.ChooseNum < ChooseNumMin || op.ChooseNum > ChooseNumMax)
            {
                return events;
            }

            _curChoices[memberId] = op.ChooseNum;
            _curAutoChosen[memberId] = false;

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>(
                memberId,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                {
                    ChooseAck = new DEMO_GAME_CHOOSE_ACK
                    {
                        RoundNo = _roundNo,
                        MyChosenNum = op.ChooseNum,
                    },
                }));

            FillNpcChoicesAndResolveIfReadyUnlocked(events);
            return events;
        }
    }

    public bool ConvertSeatToNpc(ulong roleId)
    {
        lock (_lock)
        {
            for (int i = 0; i < _seats.Count; i++)
            {
                if (!_seats[i].IsNpc && _seats[i].RoleId == roleId)
                {
                    _seats[i] = _seats[i] with { IsNpc = true };
                    return true;
                }
            }

            return false;
        }
    }

    public List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>> AdvanceNpcTurns()
    {
        lock (_lock)
        {
            var events = new List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>>();
            int safety = 0;
            while (!_isFinished && _phase == DEMO_GAME_PHASE.Choosing && safety++ < MaxRounds + 5)
            {
                int prevRound = _roundNo;
                FillNpcChoicesAndResolveIfReadyUnlocked(events);
                if (_isFinished || (_roundNo == prevRound) || _seats.Any(s => !s.IsNpc))
                {
                    break;
                }
            }

            return events;
        }
    }

    private void FillNpcChoicesAndResolveIfReadyUnlocked(
        List<RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>> events)
    {
            foreach (var seat in _seats)
            {
                if (seat.IsNpc && !_curChoices.ContainsKey(seat.MemberId))
                {
                    _curChoices[seat.MemberId] = _rng.Next(ChooseNumMin, ChooseNumMax + 1);
                    _curAutoChosen[seat.MemberId] = true;
                }
            }

            if (_curChoices.Count < _seats.Count)
            {
                return;
            }

            int target = _rng.Next(ChooseNumMin, ChooseNumMax + 1);
            int minDiff = _seats.Min(s => Math.Abs(_curChoices[s.MemberId] - target));

            var roundResult = new DEMO_GAME_ROUND_RESULT
            {
                RoundNo = _roundNo,
                TargetNum = target,
            };

            foreach (var seat in _seats)
            {
                int chosen = _curChoices[seat.MemberId];
                bool isWinner = Math.Abs(chosen - target) == minDiff;
                int delta = isWinner ? 10 : 0;
                int total = _totalScores[seat.MemberId] + delta;
                _totalScores[seat.MemberId] = total;

                roundResult.Choices.Add(new DEMO_GAME_MEMBER_CHOICE
                {
                    MemberId = seat.MemberId,
                    ChosenNum = chosen,
                    IsAutoChosen = _curAutoChosen.TryGetValue(seat.MemberId, out bool auto) && auto,
                    DeltaScore = delta,
                    TotalScore = total,
                    IsRoundWinner = isWinner,
                });
            }

            _history.Add(roundResult.Clone());
            _curChoices.Clear();
            _curAutoChosen.Clear();

            events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>(
                null,
                new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                {
                    RoundResult = roundResult,
                }));

            if (_roundNo >= MaxRounds)
            {
                _phase = DEMO_GAME_PHASE.Ended;
                _isFinished = true;

                int maxScore = _seats.Max(s => _totalScores[s.MemberId]);
                var gameEnd = new DEMO_GAME_GAME_END
                {
                    EndReason = DEMO_GAME_END_REASON.Normal,
                };

                foreach (var seat in _seats.OrderByDescending(s => _totalScores[s.MemberId]).ThenBy(s => s.SeatId))
                {
                    int score = _totalScores[seat.MemberId];
                    bool isWinner = score == maxScore;
                    if (isWinner)
                    {
                        gameEnd.WinnerMemberIds.Add(seat.MemberId);
                    }

                    gameEnd.FinalScores.Add(new DEMO_GAME_MEMBER_CHOICE
                    {
                        MemberId = seat.MemberId,
                        TotalScore = score,
                        IsRoundWinner = isWinner,
                    });
                }

                _lastGameEnd = gameEnd.Clone();
                events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>(
                    null,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                    {
                        GameEnd = gameEnd,
                    }));
            }
            else
            {
                _roundNo++;
                _phase = DEMO_GAME_PHASE.Choosing;
                _deadlineMs = NowMs() + TurnTimeoutMs;

                events.Add(new RoomEngineEvent<SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME>(
                    null,
                    new SCD_MULTIPLAYER_PLAY_ROOM_GAME_BIZ_DATA_DEMO_GAME
                    {
                        RoundStart = new DEMO_GAME_ROUND_START
                        {
                            RoundNo = _roundNo,
                            ChooseNumMin = ChooseNumMin,
                            ChooseNumMax = ChooseNumMax,
                            ChooseDeadlineMs = _deadlineMs,
                        },
                    }));
            }
    }

    public DEMO_GAME_FULL_SYNC BuildFullSync()
    {
        lock (_lock)
        {
            var sync = new DEMO_GAME_FULL_SYNC
            {
                RoundNo = _roundNo,
                Phase = _phase,
                ChooseNumMin = ChooseNumMin,
                ChooseNumMax = ChooseNumMax,
                ChooseDeadlineMs = _deadlineMs,
            };
            sync.History.AddRange(_history.Select(r => r.Clone()));
            return sync;
        }
    }

    public SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_DEMO_GAME BuildMemberBizData(ulong memberId)
    {
        lock (_lock)
        {
            _totalScores.TryGetValue(memberId, out int total);
            bool hasChosen = _curChoices.TryGetValue(memberId, out int chosen);
            return new SCD_MULTIPLAYER_PLAY_ROOM_MEMBER_BIZ_DATA_DEMO_GAME
            {
                TotalScore = total,
                CurRoundChosenNum = hasChosen ? chosen : 0,
                CurRoundHasChosen = hasChosen,
            };
        }
    }

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
