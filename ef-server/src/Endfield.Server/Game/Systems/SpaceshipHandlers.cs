using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// O.M.V. Dijiang (Spaceship) handlers covering rooms, stationing/scheduling/gifts,
/// manufacturing station, grow cabin, visit/assist, guest room clues/info exchange,
/// guest room display/music/visit list, expeditions, showcase, one-key harvest, and chapter selection.
/// </summary>
public sealed class SpaceshipHandlers
{
    private const int FlexRoomTypeManufacturing = 999998;
    private const int FlexRoomTypeGrowCabin = 999997;

    private const int RoomTypeControlCenter = 0;
    private const int RoomTypeManufacturingStation = 1;
    private const int RoomTypeGrowCabin = 2;
    private const int RoomTypeGuestRoom = 3;
    private const int RoomTypeCommandCenter = 4;
    private const int RoomTypeGuestRoomClueExtension = 5;

    private const int DefaultCreditGiftCount = 20;
    private const int DefaultRecycleClueCredit = 5;
    private const int DefaultSettleInfoExchangeCredit = 200;
    private const int DefaultSettleInfoExchangeInfoToken = 50;
    private const int DefaultVisitListRewardCredit = 50;
    private const int DefaultExpeditionCollectGold = 5000;
    private const int DefaultExpeditionCollectCredit = 30;
    private const int DefaultHelpRestorePhysicalStrength = 3000;
    private const int DefaultGiftFavorabilityGain = 50;
    private const int DefaultExpeditionsPerRegion = 2;
    private const long DefaultExpeditionExpireSeconds = 86400L * 3;

    private readonly InventoryService _inventory;
    private readonly TrainerStateStore _trainers;
    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly ILogger<SpaceshipHandlers> _logger;

    public SpaceshipHandlers(
        InventoryService inventory,
        TrainerStateStore trainers,
        IPlayerStore store,
        SessionRegistry sessions,
        ILogger<SpaceshipHandlers> logger)
    {
        _inventory = inventory;
        _trainers = trainers;
        _store = store;
        _sessions = sessions;
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // Static Login Sync & Proto Builders
    // -------------------------------------------------------------------------

    public static SC_SPACESHIP_SYNC BuildSyncMessage(PlayerSaveData player, AssetManager assets)
    {
        var ship = player.Spaceship ?? new PlayerSpaceshipData();
        var spConst = assets.Extracted.SpaceshipConst;

        var msg = new SC_SPACESHIP_SYNC
        {
            AssistData = BuildAssistProto(ship),
            ExpeditionData = BuildExpeditionProto(ship.Expedition)
        };

        foreach (var room in ship.Rooms.Values)
            msg.Rooms.Add(BuildRoomProto(room, ship, assets));

        if (ship.Chars.Count > 0)
        {
            foreach (var ch in ship.Chars.Values)
                msg.Chars.Add(BuildCharProto(ch));
        }
        else
        {
            foreach (var ch in player.CharBag.Chars)
            {
                if (!assets.CharNumToStr.TryGetValue(ch.TemplateId, out var charIdStr) ||
                    string.IsNullOrWhiteSpace(charIdStr))
                {
                    continue;
                }

                msg.Chars.Add(new SCD_SPACESHIP_CHAR
                {
                    CharId = charIdStr,
                    PhysicalStrength = spConst.MaxPhysicalStrength,
                    Favorability = spConst.MaxFavorability,
                    TempRewardId = TryResolveCharPresentRewardId(charIdStr, assets, out var rewardId) ? rewardId : ""
                });
            }
        }

        foreach (var (k, v) in ship.BlackboardKvs)
            msg.BlackboardKvs[k] = v;

        foreach (var (k, v) in ship.ShowcaseInfo)
            msg.ShowcaseInfo[k] = v;

        return msg;
    }

    public static void EnsureDailyGiftState(PlayerSaveData player, AssetManager assets)
    {
        var ship = player.Spaceship ??= new PlayerSpaceshipData();
        var nowUtc = DateTimeOffset.UtcNow;
        var todayUtcDay = nowUtc.Year * 10000 + nowUtc.Month * 100 + nowUtc.Day;

        if (ship.LastGiftResetDayUtc > 0 && ship.LastGiftResetDayUtc < todayUtcDay)
        {
            foreach (var ch in ship.Chars.Values)
            {
                ch.IsPresented = false;
                ch.TempRewardId = "";
            }
            ship.LastGiftResetDayUtc = todayUtcDay;
        }
        else if (ship.LastGiftResetDayUtc == 0)
        {
            ship.LastGiftResetDayUtc = todayUtcDay;
        }

        foreach (var ch in ship.Chars.Values)
        {
            if (ch.IsPresented)
            {
                ch.TempRewardId = "";
                continue;
            }

            if (string.IsNullOrWhiteSpace(ch.TempRewardId) ||
                !assets.Extracted.Rewards.ContainsKey(ch.TempRewardId))
            {
                ch.TempRewardId = TryResolveCharPresentRewardId(ch.CharId, assets, out var rewardId)
                    ? rewardId
                    : "";
            }
        }
    }

    public static bool TryResolveCharPresentRewardId(
        string? charId,
        AssetManager assets,
        out string rewardId)
    {
        rewardId = "";
        if (string.IsNullOrWhiteSpace(charId))
            return false;

        // Endministrator is the player avatar and does not present operator gifts.
        if (charId is "chr_0002_endminm" or "chr_0003_endminf" or "chr_9000_endmin")
            return false;

        var sepIdx = charId.LastIndexOf('_');
        var suffix = sepIdx >= 0 && sepIdx + 1 < charId.Length
            ? charId[(sepIdx + 1)..]
            : charId;
        if (string.IsNullOrWhiteSpace(suffix))
            return false;

        string? fallbackRewardId = null;
        for (var tier = 1; tier <= 3; tier++)
        {
            var candidate = $"reward_gift_{suffix}_{tier}";
            if (!assets.Extracted.Rewards.TryGetValue(candidate, out var rewardEntry))
                continue;

            fallbackRewardId ??= candidate;
            if (rewardEntry.ItemBundles is { Count: > 0 } &&
                rewardEntry.ItemBundles.Any(b => !string.IsNullOrWhiteSpace(b.Id)))
            {
                rewardId = candidate;
                return true;
            }
        }

        if (fallbackRewardId is not null)
        {
            rewardId = fallbackRewardId;
            return true;
        }

        return false;
    }

    public static SC_SPACESHIP_PRESENT_CHAR_INFO BuildPresentCharInfoMessage(
        PlayerSaveData player,
        AssetManager assets)
    {
        var ship = player.Spaceship ?? new PlayerSpaceshipData();
        var msg = new SC_SPACESHIP_PRESENT_CHAR_INFO();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (ship.Chars.Count > 0)
        {
            foreach (var ch in ship.Chars.Values.OrderBy(c => c.CharId, StringComparer.Ordinal))
            {
                if (ch.IsPresented || string.IsNullOrWhiteSpace(ch.CharId) || !seen.Add(ch.CharId))
                    continue;

                string rewardId;
                if (!string.IsNullOrWhiteSpace(ch.TempRewardId) &&
                    assets.Extracted.Rewards.ContainsKey(ch.TempRewardId))
                {
                    rewardId = ch.TempRewardId;
                }
                else if (TryResolveCharPresentRewardId(ch.CharId, assets, out var resolved))
                {
                    rewardId = resolved;
                    ch.TempRewardId = resolved;
                }
                else
                {
                    continue;
                }

                msg.GiftInfos.Add(new CHAR_PRESENT_GIFT_INFO
                {
                    CharId = ch.CharId,
                    RewardId = rewardId
                });
            }
        }
        else
        {
            var candidates = new List<(string CharId, string RewardId)>();
            foreach (var ch in player.CharBag.Chars)
            {
                if (!assets.CharNumToStr.TryGetValue(ch.TemplateId, out var charIdStr) ||
                    string.IsNullOrWhiteSpace(charIdStr) ||
                    !seen.Add(charIdStr))
                {
                    continue;
                }

                if (TryResolveCharPresentRewardId(charIdStr, assets, out var rewardId))
                    candidates.Add((charIdStr, rewardId));
            }

            foreach (var (charIdStr, rewardId) in candidates.OrderBy(c => c.CharId, StringComparer.Ordinal))
            {
                msg.GiftInfos.Add(new CHAR_PRESENT_GIFT_INFO
                {
                    CharId = charIdStr,
                    RewardId = rewardId
                });
            }
        }

        return msg;
    }

    public static SCD_SPACESHIP_ROOM BuildRoomProto(
        SpaceshipRoomRecord room,
        PlayerSpaceshipData ship,
        AssetManager assets)
    {
        var spConst = assets.Extracted.SpaceshipConst;
        var proto = new SCD_SPACESHIP_ROOM
        {
            Id = room.RoomId,
            Type = room.RoomType,
            Level = room.Level,
            SerialNum = room.SerialNum,
            Schedule = BuildScheduleProto(room)
        };
        proto.StationedCharList.AddRange(room.StationedChars);

        switch (room.RoomType)
        {
            case RoomTypeControlCenter:
                proto.ControlCenter = new SCD_SPACESHIP_CONTROL_CENTER();
                break;

            case RoomTypeManufacturingStation:
            {
                var mfg = new SCD_SPACESHIP_MANUFACTURING_STATION
                {
                    RemainProduceOrder = BuildManufacturingOrderProto(room.ManufacturingOrder)
                };
                foreach (var (itemId, count) in room.ProductMap)
                    mfg.ProductMap[itemId] = count;
                proto.ManufacturingStation = mfg;
                break;
            }

            case RoomTypeGrowCabin:
            {
                var grow = new SCD_SPACESHIP_GROW_CABIN();
                AppendGrowBoxes(grow.Boxes, room, spConst);
                proto.GrowCabin = grow;
                break;
            }

            case RoomTypeCommandCenter:
                proto.CommandCenter = new SCD_SPACESHIP_COMMAND_CENTER
                {
                    InProgressExpeditionInstanceId = room.InProgressExpeditionInstId
                };
                break;

            case RoomTypeGuestRoom:
            {
                var gr = ship.GuestRoom ?? new SpaceshipGuestRoomRecord();
                var furniture = new SPACESHIP_GUEST_ROOM_FURNITURE_DATA
                {
                    MusicPlayer = BuildMusicPlayerProto(gr, spConst)
                };
                furniture.CharPictureIds.AddRange(gr.CharPictureIds);

                var visitRecord = new SPACESHIP_GUEST_ROOM_VISIT_RECORD_DATA
                {
                    WeeklyJoinInfoExchangeCnt = gr.WeeklyJoinInfoExchangeCnt,
                    WeeklyProdSupportCnt = gr.WeeklyProdSupportCnt
                };
                visitRecord.WeeklyVisitRoleIds.AddRange(gr.WeeklyVisitRoleIds);

                var weaponDisplay = new SCD_SPACESHIP_GUEST_ROOM_WEAPON();
                foreach (var (wType, instIds) in gr.DisplayWeaponMap)
                {
                    var byType = new SCD_SPACESHIP_GUEST_ROOM_WEAPON_DATA_BY_TYPE();
                    byType.InstIdList.AddRange(instIds);
                    weaponDisplay.WeaponMap[wType] = byType;
                }

                var charDisplay = new SCD_SPACESHIP_GUEST_ROOM_CHAR();
                charDisplay.CharTemplateIdList.AddRange(gr.DisplayCharIds);

                proto.GuestRoom = new SCD_SPACESHIP_GUEST_ROOM
                {
                    FurnitureData = furniture,
                    VisitRecordData = visitRecord,
                    DisplayData = new SPACESHIP_GUEST_ROOM_DISPLAY_DATA
                    {
                        Weapon = weaponDisplay,
                        Char = charDisplay
                    }
                };
                break;
            }

            case RoomTypeGuestRoomClueExtension:
            {
                var gr = ship.GuestRoom ?? new SpaceshipGuestRoomRecord();
                proto.GuestRoomClueExtension = new SCD_SPACESHIP_GUEST_ROOM_CLUE_EXTENSION
                {
                    ClueData = BuildClueDataProto(gr, room.Level)
                };
                break;
            }
        }

        return proto;
    }

    public static SCD_SPACESHIP_CHAR BuildCharProto(SpaceshipCharRecord ch)
    {
        var proto = new SCD_SPACESHIP_CHAR
        {
            CharId = ch.CharId,
            PhysicalStrength = ch.PhysicalStrength,
            Favorability = ch.Favorability,
            StationedRoomId = ch.StationedRoomId ?? "",
            IsWorking = ch.IsWorking,
            IsPresented = ch.IsPresented,
            RecvGiftCnt = ch.RecvGiftCnt,
            TempRewardId = ch.TempRewardId ?? "",
            DailyAddFavorability = ch.DailyAddFavorability
        };

        foreach (var (k, v) in ch.PresentGiftMap)
            proto.PresentGiftMap[k] = v;

        return proto;
    }

    // -------------------------------------------------------------------------
    // A. Rooms (3)
    // -------------------------------------------------------------------------

    public async Task OnBuildRoomAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_BUILD_ROOM req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.RoomId))
            return;

        var ship = ctx.Player.Spaceship;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var resolvedType = ResolveRoomType(req.RoomType);

        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
        {
            var levelKey = ResolveRoomLevelKey(resolvedType, 1);
            if (!await TryConsumeRoomLevelCostsAsync(ctx, levelKey, ct))
            {
                _logger.LogWarning("UID {Uid}: insufficient materials to build room {RoomId} ({LevelKey}).", ctx.Uid, req.RoomId, levelKey);
                return;
            }

            ship.DemolishedRoomIds ??= new HashSet<string>(StringComparer.Ordinal);
            ship.DemolishedRoomIds.Remove(req.RoomId);

            var nextSerial = ship.Rooms.Values
                .Where(r => r.RoomType == resolvedType)
                .Select(r => r.SerialNum)
                .DefaultIfEmpty(0)
                .Max() + 1;

            room = new SpaceshipRoomRecord
            {
                RoomId = req.RoomId,
                RoomType = resolvedType,
                Level = 1,
                SerialNum = nextSerial,
                CurrentWorkingTeamType = 1,
                TeamCount = 2
            };

            if (resolvedType == RoomTypeGrowCabin)
                EnsureGrowBoxes(room, spConst);

            ship.Rooms[req.RoomId] = room;
        }
        else if (room.RoomType == RoomTypeGrowCabin)
        {
            EnsureGrowBoxes(room, spConst);
        }

        await SendRoomUpdateAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnLevelUpRoomAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_LEVEL_UP_ROOM req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
        {
            _logger.LogWarning("UID {Uid}: level up requested for unknown room {RoomId}.", ctx.Uid, req.RoomId);
            return;
        }

        var maxLevel = GetMaxRoomLevel(room.RoomType);
        if (room.Level >= maxLevel)
            return;

        var nextLevel = room.Level + 1;
        var levelKey = ResolveRoomLevelKey(room.RoomType, nextLevel);
        if (!await TryConsumeRoomLevelCostsAsync(ctx, levelKey, ct))
        {
            _logger.LogWarning("UID {Uid}: insufficient materials to level up room {RoomId} ({LevelKey}).", ctx.Uid, req.RoomId, levelKey);
            return;
        }

        room.Level = nextLevel;
        if (room.RoomType == RoomTypeGrowCabin)
            EnsureGrowBoxes(room, ctx.Assets.Extracted.SpaceshipConst);

        await SendRoomUpdateAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnDeconstructRoomAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_DECONSTRUCT_ROOM req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        if (IsProtectedRoom(room, ctx.Assets.Extracted.SpaceshipConst))
        {
            _logger.LogWarning("UID {Uid}: refusing to deconstruct protected room {RoomId}.", ctx.Uid, req.RoomId);
            return;
        }

        var modifiedChars = new List<SpaceshipCharRecord>();
        foreach (var ch in ship.Chars.Values)
        {
            if (string.Equals(ch.StationedRoomId, room.RoomId, StringComparison.Ordinal))
            {
                ch.StationedRoomId = "";
                ch.IsWorking = false;
                ch.TeamType = 0;
                modifiedChars.Add(ch);
            }
        }

        ship.Rooms.Remove(room.RoomId);
        ship.DemolishedRoomIds ??= new HashSet<string>(StringComparer.Ordinal);
        ship.DemolishedRoomIds.Add(room.RoomId);

        if (modifiedChars.Count > 0)
            await SendModifyCharsAsync(ctx, modifiedChars, ct);

        await ctx.SendAsync(BuildSyncMessage(ctx.Player, ctx.Assets), ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // B. Station / Schedule / Gifts (8)
    // -------------------------------------------------------------------------

    public async Task OnStationCharAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_STATION_CHAR req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        var touchedRooms = new Dictionary<string, SpaceshipRoomRecord>(StringComparer.Ordinal)
        {
            [room.RoomId] = room
        };
        var touchedChars = new Dictionary<string, SpaceshipCharRecord>(StringComparer.Ordinal);
        var desired = DedupeNonEmpty(req.StationedCharList);
        var desiredSet = new HashSet<string>(desired, StringComparer.Ordinal);
        var activeTeam = room.CurrentWorkingTeamType == 2 ? 2 : 1;

        // Clear previously stationed chars no longer assigned here.
        foreach (var oldCharId in room.StationedChars.ToList())
        {
            if (desiredSet.Contains(oldCharId))
                continue;
            if (ship.Chars.TryGetValue(oldCharId, out var oldCh) &&
                string.Equals(oldCh.StationedRoomId, room.RoomId, StringComparison.Ordinal))
            {
                oldCh.StationedRoomId = "";
                oldCh.IsWorking = false;
                oldCh.TeamType = 0;
                touchedChars[oldCh.CharId] = oldCh;
            }
        }

        // Remove newly stationed chars from any other room they were in.
        foreach (var charId in desired)
        {
            RemoveCharFromOtherRooms(ship, charId, room.RoomId, touchedRooms);
            var ch = GetOrAddChar(ship, charId, ctx.Assets.Extracted.SpaceshipConst);
            ch.StationedRoomId = room.RoomId;
            ch.IsWorking = true;
            ch.TeamType = activeTeam;
            touchedChars[ch.CharId] = ch;
        }

        room.StationedChars = desired;
        if (activeTeam == 2)
            room.StationedCharsB = [.. desired];
        else
            room.StationedCharsA = [.. desired];

        await SendStationSyncAsync(ctx, touchedRooms.Values, touchedChars.Values, ct);
        if (touchedChars.Count > 0)
            await SendModifyCharsAsync(ctx, touchedChars.Values, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSetStationCharAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_SET_STATION_CHAR req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        var touchedRooms = new Dictionary<string, SpaceshipRoomRecord>(StringComparer.Ordinal)
        {
            [room.RoomId] = room
        };
        var touchedChars = new Dictionary<string, SpaceshipCharRecord>(StringComparer.Ordinal);
        var previousAll = room.StationedCharsA
            .Concat(room.StationedCharsB)
            .Concat(room.StationedChars)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (req.SetCharlistA)
            room.StationedCharsA = DedupeNonEmpty(req.CharlistA);
        if (req.SetCharlistB)
            room.StationedCharsB = DedupeNonEmpty(req.CharlistB);

        var activeTeam = room.CurrentWorkingTeamType == 2 ? 2 : 1;
        var activeList = activeTeam == 2 ? room.StationedCharsB : room.StationedCharsA;
        room.StationedChars = [.. activeList];

        var listASet = new HashSet<string>(room.StationedCharsA, StringComparer.Ordinal);
        var listBSet = new HashSet<string>(room.StationedCharsB, StringComparer.Ordinal);
        var activeSet = new HashSet<string>(activeList, StringComparer.Ordinal);

        foreach (var oldCharId in previousAll)
        {
            if (listASet.Contains(oldCharId) || listBSet.Contains(oldCharId))
                continue;
            if (ship.Chars.TryGetValue(oldCharId, out var oldCh) &&
                string.Equals(oldCh.StationedRoomId, room.RoomId, StringComparison.Ordinal))
            {
                oldCh.StationedRoomId = "";
                oldCh.IsWorking = false;
                oldCh.TeamType = 0;
                touchedChars[oldCh.CharId] = oldCh;
            }
        }

        foreach (var charId in listASet.Union(listBSet, StringComparer.Ordinal))
        {
            RemoveCharFromOtherRooms(ship, charId, room.RoomId, touchedRooms);
            var ch = GetOrAddChar(ship, charId, ctx.Assets.Extracted.SpaceshipConst);
            ch.StationedRoomId = room.RoomId;
            ch.TeamType = listBSet.Contains(charId) && !listASet.Contains(charId)
                ? 2
                : (listASet.Contains(charId) ? 1 : 0);
            ch.IsWorking = activeSet.Contains(charId);
            touchedChars[ch.CharId] = ch;
        }

        await SendStationSyncAsync(ctx, touchedRooms.Values, touchedChars.Values, ct);
        if (touchedChars.Count > 0)
            await SendModifyCharsAsync(ctx, touchedChars.Values, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnEditScheduleAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_EDIT_SCHEDULE req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        room.AutoSchedule = req.IsAutoSchedule;
        room.AppliesTeamType = req.AppliesTeamType;
        room.StartTsOffset = req.StartTsOffset;
        room.EndTsOffset = req.EndTsOffset;

        await ctx.SendAsync(new SC_SPACESHIP_EDIT_SCHEDULE
        {
            RoomId = room.RoomId,
            IsAutoSchedule = room.AutoSchedule,
            AppliesTeamType = room.AppliesTeamType,
            StartTsOffset = room.StartTsOffset,
            EndTsOffset = room.EndTsOffset
        }, ct);

        await SendStationSyncAsync(ctx, [room], [], ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnManualSwitchCharlistAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_MANUAL_SWITCH_CHARLIST req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        var touchedChars = new List<SpaceshipCharRecord>();
        room.CurrentWorkingTeamType = req.TeamType is 0 or 1 or 2 ? req.TeamType : 1;

        List<string> activeList = room.CurrentWorkingTeamType switch
        {
            2 => [.. room.StationedCharsB],
            1 => [.. room.StationedCharsA],
            _ => []
        };
        room.StationedChars = activeList;

        var activeSet = new HashSet<string>(activeList, StringComparer.Ordinal);
        foreach (var charId in room.StationedCharsA.Concat(room.StationedCharsB).Distinct(StringComparer.Ordinal))
        {
            var ch = GetOrAddChar(ship, charId, ctx.Assets.Extracted.SpaceshipConst);
            ch.StationedRoomId = room.RoomId;
            ch.IsWorking = activeSet.Contains(charId);
            ch.TeamType = room.StationedCharsB.Contains(charId) && !room.StationedCharsA.Contains(charId) ? 2 : 1;
            touchedChars.Add(ch);
        }

        await SendStationSyncAsync(ctx, [room], touchedChars, ct);
        if (touchedChars.Count > 0)
            await SendModifyCharsAsync(ctx, touchedChars, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnModifyTeamAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_MODIFY_TEAM req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        var touchedChars = new List<SpaceshipCharRecord>();
        if (req.IsAdd)
        {
            room.TeamCount = Math.Clamp(Math.Max(room.TeamCount, 1) + 1, 1, 2);
        }
        else
        {
            room.TeamCount = Math.Clamp(room.TeamCount - 1, 1, 2);
            if (req.TeamType == 2 || room.TeamCount < 2)
            {
                var removed = room.StationedCharsB.ToList();
                room.StationedCharsB.Clear();
                if (room.CurrentWorkingTeamType == 2)
                {
                    room.CurrentWorkingTeamType = 1;
                    room.StationedChars = [.. room.StationedCharsA];
                }

                foreach (var charId in removed)
                {
                    if (room.StationedCharsA.Contains(charId, StringComparer.Ordinal))
                        continue;
                    if (ship.Chars.TryGetValue(charId, out var ch) &&
                        string.Equals(ch.StationedRoomId, room.RoomId, StringComparison.Ordinal))
                    {
                        ch.StationedRoomId = "";
                        ch.IsWorking = false;
                        ch.TeamType = 0;
                        touchedChars.Add(ch);
                    }
                }
            }
        }

        await SendStationSyncAsync(ctx, [room], touchedChars, ct);
        if (touchedChars.Count > 0)
            await SendModifyCharsAsync(ctx, touchedChars, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnStationCharChangeWorkStateAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_STATION_CHAR_CHANGE_WORK_STATE req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.CharId))
            return;

        var ship = ctx.Player.Spaceship;
        var ch = GetOrAddChar(ship, req.CharId, ctx.Assets.Extracted.SpaceshipConst);
        ch.IsWorking = req.GoToWork;

        var rooms = new List<SpaceshipRoomRecord>();
        if (!string.IsNullOrWhiteSpace(ch.StationedRoomId) &&
            ship.Rooms.TryGetValue(ch.StationedRoomId, out var room))
        {
            rooms.Add(room);
        }

        await SendStationSyncAsync(ctx, rooms, [ch], ct);
        await SendModifyCharsAsync(ctx, [ch], ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnPresentGiftToCharAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_PRESENT_GIFT_TO_CHAR req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.CharId))
            return;

        var ship = ctx.Player.Spaceship;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var ch = GetOrAddChar(ship, req.CharId, spConst);
        var maxFav = spConst.MaxFavorability > 0 ? spConst.MaxFavorability : 1500;
        var noConsume = _trainers.GetOrDefault(ctx.Uid).NoItemConsume;

        foreach (var gift in req.Gifts)
        {
            if (string.IsNullOrWhiteSpace(gift.Id) || gift.Count <= 0)
                continue;

            if (!noConsume)
            {
                var owned = _inventory.GetItemCount(ctx.Player, gift.Id);
                if (owned < gift.Count)
                    continue;
                await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, gift.Id, gift.Count, ct: ct);
            }

            var perGift = ctx.Assets.Extracted.Items.TryGetValue(gift.Id, out var entry) && entry.Rarity > 0
                ? entry.Rarity * 20
                : DefaultGiftFavorabilityGain;
            var gain = perGift * gift.Count;

            ch.Favorability = Math.Min(maxFav, ch.Favorability + gain);
            ch.DailyAddFavorability += gain;
            ch.RecvGiftCnt += gift.Count;

            if (ctx.Assets.ItemStrToNum.TryGetValue(gift.Id, out var numId) && numId > 0)
                ch.PresentGiftMap[numId] = ch.PresentGiftMap.GetValueOrDefault(numId) + gift.Count;
        }

        var resp = new SC_SPACESHIP_PRESENT_GIFT_TO_CHAR
        {
            CharId = ch.CharId,
            CurFav = ch.Favorability,
            RecvGiftCnt = ch.RecvGiftCnt,
            DailyAddFavorability = ch.DailyAddFavorability
        };
        foreach (var (k, v) in ch.PresentGiftMap)
            resp.PresentGiftMap[k] = v;

        await ctx.SendAsync(resp, ct);

        var favMsg = new SC_SPACESHIP_CHAR_FAVORABILITY_CHANGE();
        favMsg.ChangeInfos.Add(new SPACESHIP_CHAR_FAVORABILITY_CHANGE_INFO
        {
            CharId = ch.CharId,
            CurFav = ch.Favorability
        });
        await ctx.SendAsync(favMsg, ct);
        await ctx.SaveAsync(ct);
    }

    private static readonly System.Text.Json.JsonSerializerOptions GiftRollbackJsonOpts = new()
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private sealed class SpaceshipGiftRollbackSnapshot
    {
        public required PlayerBaseData Base { get; set; }
        public required PlayerAdventureData Adventure { get; set; }
        public required Dictionary<string, long> Wallet { get; set; }
        public required PlayerItemBagData ItemBag { get; set; }
        public required PlayerCharBagData CharBag { get; set; }
        public required PlayerSpaceshipData Spaceship { get; set; }
    }

    private static byte[] CaptureGiftRollbackSnapshot(PlayerSaveData player) =>
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new SpaceshipGiftRollbackSnapshot
        {
            Base = player.Base,
            Adventure = player.Adventure,
            Wallet = player.Wallet,
            ItemBag = player.ItemBag,
            CharBag = player.CharBag,
            Spaceship = player.Spaceship
        }, GiftRollbackJsonOpts);

    private static void RestoreGiftRollbackSnapshot(PlayerSaveData player, byte[] snapshotBytes)
    {
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<SpaceshipGiftRollbackSnapshot>(
            snapshotBytes,
            GiftRollbackJsonOpts);
        if (snapshot is null)
            return;

        player.Base = snapshot.Base;
        player.Adventure = snapshot.Adventure;
        player.Wallet = snapshot.Wallet;
        player.ItemBag = snapshot.ItemBag;
        player.CharBag = snapshot.CharBag;
        player.Spaceship = snapshot.Spaceship;
    }

    public async Task OnRecvGiftFromCharAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_RECV_GIFT_FROM_CHAR req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.CharId))
            return;

        var shipCheck = ctx.Player.Spaceship;
        if (!shipCheck.Chars.ContainsKey(req.CharId) && !ctx.Assets.Characters.ContainsKey(req.CharId))
            return;

        var rollbackSnapshot = CaptureGiftRollbackSnapshot(ctx.Player);
        EnsureDailyGiftState(ctx.Player, ctx.Assets);

        var ship = ctx.Player.Spaceship;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var ch = GetOrAddChar(ship, req.CharId, spConst);

        var outbox = new List<Google.Protobuf.IMessage>();
        var dirty = false;
        if (!ch.IsPresented)
        {
            var rewardId = !string.IsNullOrWhiteSpace(ch.TempRewardId) &&
                           ctx.Assets.Extracted.Rewards.ContainsKey(ch.TempRewardId)
                ? ch.TempRewardId
                : (TryResolveCharPresentRewardId(ch.CharId, ctx.Assets, out var resolved) ? resolved : "");

            if (!string.IsNullOrWhiteSpace(rewardId) &&
                ctx.Assets.Extracted.Rewards.TryGetValue(rewardId, out var rewardEntry) &&
                rewardEntry.ItemBundles is { Count: > 0 })
            {
                foreach (var bundle in rewardEntry.ItemBundles)
                {
                    if (string.IsNullOrWhiteSpace(bundle.Id))
                        continue;
                    var count = Math.Max(1, bundle.Count);
                    await GrantGiftItemInMemoryAsync(ctx, bundle.Id, count, outbox, ct);
                }
            }

            await GrantGiftItemInMemoryAsync(
                ctx,
                ResolveCreditItemId(spConst),
                DefaultCreditGiftCount,
                outbox,
                ct);

            ch.IsPresented = true;
            ch.TempRewardId = "";
            dirty = true;
        }

        outbox.Add(new SC_SPACESHIP_RECV_GIFT_FROM_CHAR { CharId = ch.CharId });
        outbox.Add(BuildPresentCharInfoMessage(ctx.Player, ctx.Assets));
        var modifyCharsMsg = new SC_SPACESHIP_MODIFY_CHAR();
        modifyCharsMsg.Chars.Add(BuildCharProto(ch));
        outbox.Add(modifyCharsMsg);

        if (dirty)
        {
            try
            {
                await ctx.SaveAsync(ct);
            }
            catch
            {
                RestoreGiftRollbackSnapshot(ctx.Player, rollbackSnapshot);
                throw;
            }

            await ctx.SendCommittedBatchAsync(outbox, ct);
        }
        else
        {
            foreach (var msg in outbox)
                await ctx.SendAsync(msg, ct);
        }
    }

    private async Task GrantGiftItemInMemoryAsync(
        PlayerSessionContext ctx,
        string itemId,
        long count,
        List<Google.Protobuf.IMessage> outbox,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
            return;

        var player = ctx.Player;
        var assets = ctx.Assets;

        if (itemId == "item_adventureexp" || itemId == "item_adventure_exp" || itemId == "item_player_exp")
        {
            var adv = player.Adventure;
            var prevLevel = adv.Level;
            var prevMaxStamina = adv.MaxStamina;
            var prevUnlockWl = adv.UnlockWorldLevel;

            await _inventory.AddAdventureExpAsync(player, liveCtx: null, assets, count, ct);
            outbox.Add(new SC_ADVENTURE_LEVEL_MODIFY { Level = adv.Level, Exp = adv.Exp });
            if (adv.Level != prevLevel)
            {
                var b = player.Base;
                outbox.Add(new SC_SYNC_BASE_DATA
                {
                    Roleid = b.RoleId,
                    RoleName = b.RoleName,
                    Level = b.Level,
                    Exp = b.Exp,
                    Gender = (GENDER)b.Gender,
                    ShortId = b.GetShortId(),
                    CreateTs = b.CreateTs,
                    CreateTsDisplay = b.CreateTsDisplay
                });
            }
            if (adv.MaxStamina != prevMaxStamina)
            {
                outbox.Add(new SC_SYNC_STAMINA
                {
                    CurStamina = adv.CurStamina,
                    MaxStamina = adv.MaxStamina,
                    NextRecoverTime = adv.NextRecoverTime
                });
            }
            if (adv.UnlockWorldLevel != prevUnlockWl)
            {
                outbox.Add(new SC_ADVENTURE_WORLD_LEVEL_MODIFY
                {
                    WorldLevel = adv.WorldLevel,
                    UnlockWorldLevel = adv.UnlockWorldLevel,
                    LastSetWorldLevelTs = adv.LastSetWorldLevelTs
                });
            }
            return;
        }

        if (assets.Extracted.Items.TryGetValue(itemId, out var itemEntry))
        {
            if (itemEntry.Type == 6)
            {
                for (var i = 0; i < Math.Min(count, 50); i++)
                {
                    var equip = await _inventory.GrantEquipAsync(player, liveCtx: null, assets, itemId, ct);
                    if (equip is not null)
                    {
                        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                        depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, equipCharObjId: 0, assets));
                        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        scopeMod.Depot[3] = depotMod;
                        outbox.Add(scopeMod);
                    }
                }
                return;
            }

            if (itemEntry.Type == 19)
            {
                for (var i = 0; i < Math.Min(count, 50); i++)
                {
                    var gem = await _inventory.GrantGemAsync(player, liveCtx: null, assets, itemId, ct: ct);
                    if (gem is not null)
                    {
                        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                        depotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeaponId: 0, assets));
                        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        scopeMod.Depot[2] = depotMod;
                        outbox.Add(scopeMod);
                    }
                }
                return;
            }

            if (itemEntry.Type == 5)
            {
                for (var i = 0; i < Math.Min(count, 50); i++)
                {
                    var weapon = await _inventory.GrantWeaponAsync(player, liveCtx: null, assets, itemId, ct: ct);
                    if (weapon is not null)
                    {
                        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                        depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, equipCharObjId: 0, assets));
                        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        scopeMod.Depot[1] = depotMod;
                        outbox.Add(scopeMod);
                    }
                }
                return;
            }
        }

        if (assets.Weapons.ContainsKey(itemId))
        {
            for (var i = 0; i < Math.Min(count, 50); i++)
            {
                var weapon = await _inventory.GrantWeaponAsync(player, liveCtx: null, assets, itemId, ct: ct);
                if (weapon is not null)
                {
                    var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                    depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, equipCharObjId: 0, assets));
                    var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    scopeMod.Depot[1] = depotMod;
                    outbox.Add(scopeMod);
                }
            }
            return;
        }

        if (assets.Characters.ContainsKey(itemId) && assets.CharSkillMap.ContainsKey(itemId))
        {
            var canonicalCharId = DefaultPlayerFactory.NormalizeEndminTemplateId(itemId);
            var hadCharBefore = assets.CharStrToNum.TryGetValue(canonicalCharId, out var cid) &&
                                player.CharBag.FindByTemplateId(cid) is not null;
            var added = await _inventory.GrantCharacterAsync(player, liveCtx: null, assets, canonicalCharId, ct: ct);
            if (!hadCharBefore && added is not null)
            {
                var weapon = player.ItemBag.FindWeapon(added.WeaponInstId);
                if (weapon is not null)
                {
                    var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                    depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, added.ObjId, assets));
                    var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    scopeMod.Depot[1] = depotMod;
                    outbox.Add(scopeMod);
                }
                var charInfo = CharPacketBuilder.BuildCharInfo(added, assets, includeTalents: true);
                if (charInfo is not null)
                {
                    outbox.Add(new SC_CHAR_BAG_ADD_CHAR
                    {
                        Char = charInfo,
                        ScopeName = 1
                    });
                }
            }
            return;
        }

        if (InventoryService.IsWalletCurrency(itemId, assets))
        {
            var nextMoney = await _inventory.AddMoneyAsync(player, liveCtx: null, itemId, count, ct);
            outbox.Add(new SC_WALLET_SYNC_MONEY
            {
                Id = itemId,
                Amount = nextMoney,
                OpAmount = count
            });
            return;
        }

        var addCount = (int)Math.Min(count, int.MaxValue);
        var nextStack = await _inventory.AddStackableItemAsync(
            player,
            liveCtx: null,
            itemId,
            addCount,
            InventoryService.DefaultStackableDepotType,
            ct);
        var stackMod = new SCD_ITEM_DEPOT_MODIFY();
        stackMod.Items[itemId] = nextStack;
        var stackScope = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
        stackScope.Depot[InventoryService.DefaultStackableDepotType] = stackMod;
        outbox.Add(stackScope);
    }

    // -------------------------------------------------------------------------
    // C. Manufacturing Station (4)
    // -------------------------------------------------------------------------

    public async Task OnManufacturingStationStartAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_MANUFACTURING_STATION_START req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        var count = Math.Max(1, req.Count);
        ctx.Assets.Extracted.SpaceshipManufactureFormulas.TryGetValue(req.FormulaId, out var formula);

        room.ManufacturingOrder = new SpaceshipManufacturingOrderRecord
        {
            FormulaId = req.FormulaId,
            RemainProduceCount = count,
            CurrentProgress = formula?.TotalProgress ?? 0
        };

        if (formula is not null && !string.IsNullOrWhiteSpace(formula.OutcomeItemId))
        {
            var qty = Math.Max(1, formula.PerCapacity) * count;
            room.ProductMap[formula.OutcomeItemId] =
                room.ProductMap.GetValueOrDefault(formula.OutcomeItemId) + qty;
        }

        await ctx.SendAsync(new SC_SPACESHIP_MANUFACTURING_STATION_START
        {
            RoomId = room.RoomId,
            RemainProduceOrder = BuildManufacturingOrderProto(room.ManufacturingOrder)
        }, ct);

        await SendManufacturingSyncAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnManufacturingStationCollectAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_MANUFACTURING_STATION_COLLECT req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        await CollectManufacturingProductsAsync(ctx, room, ct);

        await ctx.SendAsync(new SC_SPACESHIP_MANUFACTURING_STATION_COLLECT
        {
            RoomId = room.RoomId
        }, ct);

        await SendManufacturingSyncAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnManufacturingStationCancelAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_MANUFACTURING_STATION_CANCEL req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        room.ManufacturingOrder = null;

        await ctx.SendAsync(new SC_SPACESHIP_MANUFACTURING_STATION_CANCEL
        {
            RoomId = room.RoomId
        }, ct);

        await SendManufacturingSyncAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnManufacturingStationChangeOrderAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_MANUFACTURING_STATION_CHANGE_ORDER req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        var count = Math.Max(0, req.Count);
        if (count == 0 || string.IsNullOrWhiteSpace(req.FormulaId))
        {
            room.ManufacturingOrder = null;
        }
        else
        {
            ctx.Assets.Extracted.SpaceshipManufactureFormulas.TryGetValue(req.FormulaId, out var formula);
            room.ManufacturingOrder = new SpaceshipManufacturingOrderRecord
            {
                FormulaId = req.FormulaId,
                RemainProduceCount = count,
                CurrentProgress = formula?.TotalProgress ?? 0
            };

            if (formula is not null && !string.IsNullOrWhiteSpace(formula.OutcomeItemId))
            {
                room.ProductMap[formula.OutcomeItemId] = Math.Max(1, formula.PerCapacity) * count;
            }
        }

        await SendManufacturingSyncAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // D. Grow Cabin (5)
    // -------------------------------------------------------------------------

    public async Task OnGrowCabinBreedAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GROW_CABIN_BREED req,
        CancellationToken ct)
    {
        var resp = new SC_SPACESHIP_GROW_CABIN_BREED();
        var multi = Math.Max(1, req.Multi);
        var formula = FindGrowFormula(ctx.Assets, req.RecipeId);

        if (formula is not null)
        {
            var seedItemId = !string.IsNullOrWhiteSpace(formula.SeedItemId)
                ? formula.SeedItemId
                : formula.OutcomeItemId;
            if (!string.IsNullOrWhiteSpace(seedItemId))
            {
                var qty = (formula.SeedItemCount > 0 ? formula.SeedItemCount : 1) * multi;
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, seedItemId, qty, ct);
                resp.Items.Add(new ITEM_BUNDLE { Id = seedItemId, Count = qty });
            }
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGrowCabinSowAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GROW_CABIN_SOW req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        EnsureGrowBoxes(room, ctx.Assets.Extracted.SpaceshipConst);

        foreach (var sow in req.Boxes)
        {
            var box = FindOrAddGrowBox(room, sow.BoxId);
            box.RecipeId = sow.RecipeId ?? "";
            box.PreviewRecipeId = sow.RecipeId ?? "";
            box.Progress = 1.0f;
            box.IsReady = !string.IsNullOrWhiteSpace(box.RecipeId);
        }

        await ctx.SendAsync(new SC_SPACESHIP_GROW_CABIN_SOW(), ct);
        await SendGrowCabinModifyAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGrowCabinHarvestAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GROW_CABIN_HARVEST req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        EnsureGrowBoxes(room, ctx.Assets.Extracted.SpaceshipConst);

        var resp = new SC_SPACESHIP_GROW_CABIN_HARVEST();
        await HarvestGrowBoxesAsync(ctx, room, req.All, req.BoxIdList, resp.Items, ct);

        await ctx.SendAsync(resp, ct);
        await SendGrowCabinModifyAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGrowCabinCancelAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GROW_CABIN_CANCEL req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        EnsureGrowBoxes(room, ctx.Assets.Extracted.SpaceshipConst);
        var box = FindOrAddGrowBox(room, req.BoxId);
        box.RecipeId = "";
        box.Progress = 0f;
        box.IsReady = false;

        await ctx.SendAsync(new SC_SPACESHIP_GROW_CABIN_CANCEL(), ct);
        await SendGrowCabinModifyAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGrowCabinClearPreviewRecipeAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GROW_CABIN_CLEAR_PREVIEW_RECIPE req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (!ship.Rooms.TryGetValue(req.RoomId, out var room))
            return;

        EnsureGrowBoxes(room, ctx.Assets.Extracted.SpaceshipConst);
        var box = FindOrAddGrowBox(room, req.BoxId);
        box.PreviewRecipeId = "";

        await SendGrowCabinModifyAsync(ctx, room, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // E. Visit & Assist / Help (5)
    // -------------------------------------------------------------------------

    public async Task OnVisitReqAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_VISIT_REQ req,
        CancellationToken ct)
    {
        var (host, _, found) = await ResolvePlayerAsync(ctx, req.HostRoleId, ct);
        ctx.ActiveVisitHostRoleId = found && host.Base.RoleId != ctx.Player.Base.RoleId
            ? host.Base.RoleId
            : 0;

        var hostSync = BuildSyncMessage(host, ctx.Assets);
        var visitSync = new SC_SPACESHIP_VISIT_SYNC
        {
            HostRoleId = req.HostRoleId != 0 ? req.HostRoleId : host.Base.RoleId,
            HostRoleName = host.Base.RoleName,
            HostShortId = host.Base.GetShortId(),
            AssistData = hostSync.AssistData,
            ExpeditionData = hostSync.ExpeditionData,
            ExtraData = new SCD_SPACESHIP_VISIT_EXTRA_DATA
            {
                Achievement = new SCD_SPACESHIP_VISIT_EXTRA_DATA_ACHIEVEMENT()
            }
        };
        visitSync.Rooms.AddRange(hostSync.Rooms);
        visitSync.Chars.AddRange(hostSync.Chars);
        foreach (var (k, v) in hostSync.BlackboardKvs)
            visitSync.BlackboardKvs[k] = v;
        foreach (var (k, v) in hostSync.ShowcaseInfo)
            visitSync.ShowcaseInfo[k] = v;

        await ctx.SendAsync(visitSync, ct);
    }

    public async Task OnLeaveVisitReqAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_LEAVE_VISIT_REQ req,
        CancellationToken ct)
    {
        ctx.ActiveVisitHostRoleId = 0;
        await ctx.SendAsync(BuildSyncMessage(ctx.Player, ctx.Assets), ct);
    }

    public async Task OnHelpRoomAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_HELP_ROOM req,
        CancellationToken ct)
    {
        var roomKey = req.RoomId ?? "";
        if (ctx.ActiveVisitHostRoleId != 0 && ctx.ActiveVisitHostRoleId != ctx.Player.Base.RoleId)
        {
            var (host, hostLiveCtx, found) = await ResolvePlayerAsync(ctx, ctx.ActiveVisitHostRoleId, ct);
            if (found && host.Base.RoleId != ctx.Player.Base.RoleId)
            {
                ctx.Player.Spaceship.Assist.HelpOthersCount++;

                var hostShip = host.Spaceship;
                var hostAssist = hostShip.Assist;
                hostAssist.BeHelpedCountTotal++;
                hostAssist.BeHelpedCreditLeft++;

                if (!string.IsNullOrEmpty(roomKey))
                {
                    hostAssist.BeHelpedCountMap[roomKey] = hostAssist.BeHelpedCountMap.GetValueOrDefault(roomKey) + 1;
                    if (!hostAssist.HelpedRoomIds.Contains(roomKey, StringComparer.Ordinal))
                        hostAssist.HelpedRoomIds.Add(roomKey);
                }

                var hostRoomType = hostShip.Rooms.TryGetValue(roomKey, out var hostRoom)
                    ? hostRoom.RoomType
                    : RoomTypeControlCenter;
                var hostRoomCount = hostAssist.BeHelpedCountMap.GetValueOrDefault(roomKey, hostAssist.BeHelpedCountTotal);

                await _store.SaveAsync(host, ct);
                if (hostLiveCtx is not null)
                    await TryPushAsync(hostLiveCtx, BuildSyncMessage(host, ctx.Assets), ct);

                await ctx.SendAsync(new SC_SPACESHIP_HELP_ROOM
                {
                    RoomId = roomKey,
                    ErrorCode = 0,
                    BeHelpedCountTotal = BuildBeHelpedCount(hostRoomType, hostRoomCount)
                }, ct);

                await ctx.SendAsync(new SC_SPACESHIP_ASSIST_DATA
                {
                    AssistData = BuildAssistProto(ctx.Player.Spaceship)
                }, ct);
                await ctx.SaveAsync(ct);
                return;
            }
        }

        var ship = ctx.Player.Spaceship;
        var assist = ship.Assist;
        assist.HelpOthersCount++;
        assist.BeHelpedCountTotal++;
        assist.BeHelpedCreditLeft++;

        if (!string.IsNullOrEmpty(roomKey))
        {
            assist.BeHelpedCountMap[roomKey] = assist.BeHelpedCountMap.GetValueOrDefault(roomKey) + 1;
            if (!assist.HelpedRoomIds.Contains(roomKey, StringComparer.Ordinal))
                assist.HelpedRoomIds.Add(roomKey);
        }

        var roomType = ship.Rooms.TryGetValue(roomKey, out var room) ? room.RoomType : RoomTypeControlCenter;
        var roomCount = assist.BeHelpedCountMap.GetValueOrDefault(roomKey, assist.BeHelpedCountTotal);

        await ctx.SendAsync(new SC_SPACESHIP_HELP_ROOM
        {
            RoomId = roomKey,
            ErrorCode = 0,
            BeHelpedCountTotal = BuildBeHelpedCount(roomType, roomCount)
        }, ct);

        await ctx.SendAsync(new SC_SPACESHIP_ASSIST_DATA
        {
            AssistData = BuildAssistProto(ship)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnUseHelpCreditAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_USE_HELP_CREDIT req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var times = Math.Max(1, req.Times);
        ship.Assist.BeHelpedCreditLeft = Math.Max(0, ship.Assist.BeHelpedCreditLeft - times);

        var maxStamina = spConst.MaxPhysicalStrength > 0 ? spConst.MaxPhysicalStrength : 10000;
        var modifiedChars = new List<SpaceshipCharRecord>();
        foreach (var charId in req.CharIds)
        {
            if (string.IsNullOrWhiteSpace(charId))
                continue;
            var ch = GetOrAddChar(ship, charId, spConst);
            ch.PhysicalStrength = Math.Min(maxStamina, ch.PhysicalStrength + DefaultHelpRestorePhysicalStrength * times);
            modifiedChars.Add(ch);
        }

        await ctx.SendAsync(new SC_SPACESHIP_USE_HELP_CREDIT
        {
            RoomId = req.RoomId ?? "",
            Times = times
        }, ct);

        await ctx.SendAsync(new SC_SPACESHIP_ASSIST_DATA
        {
            AssistData = BuildAssistProto(ship)
        }, ct);

        if (modifiedChars.Count > 0)
            await SendModifyCharsAsync(ctx, modifiedChars, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnFriendVisitSpaceshipAsync(
        PlayerSessionContext ctx,
        CS_FRIEND_VISIT_SPACESHIP req,
        CancellationToken ct)
    {
        var (target, _, _) = await ResolvePlayerAsync(ctx, req.RoleId, ct);
        var ship = target.Spaceship;
        var resp = new SC_FRIEND_VISIT_SPACESHIP
        {
            RoleId = req.RoleId != 0 ? req.RoleId : target.Base.RoleId,
            ClueEndTs = (ulong)Math.Max(0L, ship.GuestRoom.InfoExchangeExpireTs),
            ControlCenterFlag = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeControlCenter),
            ManufacturingStationFlag = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeManufacturingStation),
            GrowCabinFlag = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeGrowCabin),
            CommandCenterFlag = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeCommandCenter),
            HasJoinedInfoExchange = ship.GuestRoom.JoinedInfoExchangeRoleIds.ContainsKey(ctx.Player.Base.RoleId),
            GuestRoomUnlock = ship.Rooms.Values.Any(r => r.RoomType == RoomTypeGuestRoom)
        };

        foreach (var (roomId, count) in ship.Assist.BeHelpedCountMap)
        {
            if (ship.Rooms.TryGetValue(roomId, out var room))
                resp.RoomHelpCounts[room.RoomType] = resp.RoomHelpCounts.GetValueOrDefault(room.RoomType) + count;
        }

        await ctx.SendAsync(resp, ct);
    }

    // -------------------------------------------------------------------------
    // F. Guest Room Clues & Info Exchange (13)
    // -------------------------------------------------------------------------

    public async Task OnGuestRoomRecvClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_RECV_CLUE req,
        CancellationToken ct)
    {
        var clue = GenerateSelfClue(ctx);
        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_RECV_CLUE
        {
            Clue = BuildClueProto(clue)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomRecvFriendClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_RECV_FRIEND_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var resp = new SC_SPACESHIP_GUEST_ROOM_RECV_FRIEND_CLUE();

        foreach (var instId in req.ClueInstIds)
        {
            var idx = gr.PreReceiveClues.FindIndex(c => c.InstId == instId);
            if (idx >= 0)
            {
                var clue = gr.PreReceiveClues[idx];
                gr.PreReceiveClues.RemoveAt(idx);
                gr.ReceiveClues.Add(clue);
                gr.RecvClueCnt++;
                resp.ClueInstIds.Add(instId);
            }
        }

        if (resp.ClueInstIds.Count == 0 && req.ClueInstIds.Count > 0)
            resp.ClueInstIds.AddRange(req.ClueInstIds);

        resp.RecvClueCnt = gr.RecvClueCnt;
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomPresentFriendClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_PRESENT_FRIEND_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var sourceClue = gr.SelfClues.FirstOrDefault(c => c.InstId == req.ClueInstId)
                         ?? gr.ReceiveClues.FirstOrDefault(c => c.InstId == req.ClueInstId);
        RemoveClueByInstId(gr, req.ClueInstId, out _);

        if (sourceClue is not null && req.FriendRoleId != 0 && req.FriendRoleId != ctx.Player.Base.RoleId)
        {
            var (target, targetLiveCtx, found) = await ResolvePlayerAsync(ctx, req.FriendRoleId, ct);
            if (found && target.Base.RoleId != ctx.Player.Base.RoleId)
            {
                DeliverClueToTarget(target.Spaceship.GuestRoom, sourceClue, ctx.Player.Base.RoleId);
                await _store.SaveAsync(target, ct);
                if (targetLiveCtx is not null)
                    await TryPushAsync(targetLiveCtx, BuildClueInfoMessage(target), ct);
            }
        }

        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_PRESENT_FRIEND_CLUE
        {
            FriendRoleId = req.FriendRoleId,
            ClueInstId = req.ClueInstId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnBatchPresentClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_BATCH_PRESENT_CLUE req,
        CancellationToken ct)
    {
        var resp = new SC_SPACESHIP_BATCH_PRESENT_CLUE();
        var friendRoleIds = ctx.Player.Social.Friends.Keys
            .Where(id => id != 0 && id != ctx.Player.Base.RoleId)
            .ToList();

        if (friendRoleIds.Count > 0)
        {
            var gr = ctx.Player.Spaceship.GuestRoom;
            var placedInstIds = new HashSet<ulong>(gr.PlacedClues.Values);
            var candidates = gr.SelfClues
                .Concat(gr.ReceiveClues)
                .Where(c => !placedInstIds.Contains(c.InstId))
                .ToList();

            if (candidates.Count > 0)
            {
                var targets = new List<(PlayerSaveData Player, PlayerSessionContext? LiveCtx, HashSet<int> OwnedClueIds, bool Dirty)>();
                foreach (var friendRoleId in friendRoleIds)
                {
                    var (target, targetLiveCtx, found) = await ResolvePlayerAsync(ctx, friendRoleId, ct);
                    if (!found || target.Base.RoleId == ctx.Player.Base.RoleId)
                        continue;

                    var targetGr = target.Spaceship.GuestRoom;
                    var owned = targetGr.SelfClues
                        .Concat(targetGr.ReceiveClues)
                        .Concat(targetGr.PreReceiveClues)
                        .Select(c => c.ClueId)
                        .ToHashSet();
                    targets.Add((target, targetLiveCtx, owned, false));
                }

                for (var cIdx = 0; cIdx < candidates.Count && targets.Count > 0; cIdx++)
                {
                    var clue = candidates[cIdx];
                    var matchIdx = targets.FindIndex(t => !t.OwnedClueIds.Contains(clue.ClueId));
                    if (matchIdx < 0)
                        continue;

                    var t = targets[matchIdx];
                    RemoveClueByInstId(gr, clue.InstId, out _);
                    DeliverClueToTarget(t.Player.Spaceship.GuestRoom, clue, ctx.Player.Base.RoleId);
                    t.OwnedClueIds.Add(clue.ClueId);
                    targets[matchIdx] = (t.Player, t.LiveCtx, t.OwnedClueIds, true);
                    resp.SuccessPresentClueInstIds.Add(clue.InstId);
                }

                foreach (var t in targets)
                {
                    if (!t.Dirty)
                        continue;
                    await _store.SaveAsync(t.Player, ct);
                    if (t.LiveCtx is not null)
                        await TryPushAsync(t.LiveCtx, BuildClueInfoMessage(t.Player), ct);
                }

                if (resp.SuccessPresentClueInstIds.Count > 0)
                    await ctx.SaveAsync(ct);
            }
        }

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnAutoPlaceClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_AUTO_PLACE_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var totalSlots = GetTotalClueSlots(spConst);
        var placedInstIds = new HashSet<ulong>(gr.PlacedClues.Values);

        foreach (var clue in gr.SelfClues.Concat(gr.ReceiveClues))
        {
            if (placedInstIds.Contains(clue.InstId))
                continue;

            var targetSlot = 0;
            if (clue.ClueId >= 1 && clue.ClueId <= totalSlots && !gr.PlacedClues.ContainsKey(clue.ClueId))
            {
                targetSlot = clue.ClueId;
            }
            else
            {
                for (var slot = 1; slot <= totalSlots; slot++)
                {
                    if (!gr.PlacedClues.ContainsKey(slot))
                    {
                        targetSlot = slot;
                        break;
                    }
                }
            }

            if (targetSlot == 0)
                break;

            gr.PlacedClues[targetSlot] = clue.InstId;
            placedInstIds.Add(clue.InstId);
        }

        await SendPlaceClueAsync(ctx, gr, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomPlaceClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_PLACE_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var totalSlots = GetTotalClueSlots(ctx.Assets.Extracted.SpaceshipConst);
        var clue = gr.SelfClues.FirstOrDefault(c => c.InstId == req.ClueInstId)
                   ?? gr.ReceiveClues.FirstOrDefault(c => c.InstId == req.ClueInstId);

        if (clue is not null)
        {
            RemovePlacedClueInst(gr, clue.InstId);

            var targetSlot = clue.ClueId >= 1 && clue.ClueId <= totalSlots
                ? clue.ClueId
                : Enumerable.Range(1, totalSlots).FirstOrDefault(s => !gr.PlacedClues.ContainsKey(s));

            if (targetSlot >= 1)
                gr.PlacedClues[targetSlot] = clue.InstId;
        }

        await SendPlaceClueAsync(ctx, gr, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomCancelPlaceClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_CANCEL_PLACE_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        RemovePlacedClueInst(gr, req.ClueInstId);

        var resp = new SC_SPACESHIP_GUEST_ROOM_CANCEL_PLACE_CLUE();
        foreach (var (slot, instId) in gr.PlacedClues)
            resp.PlacedClueStatus[slot] = instId;

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomDeleteClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_DELETE_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var removed = RemoveClueByInstId(gr, req.ClueInstId, out var isSelfClue);

        var rewardCnt = 0;
        if (removed)
        {
            rewardCnt = DefaultRecycleClueCredit;
            await _inventory.GrantItemOrCurrencyAsync(
                ctx.Player,
                ctx,
                ctx.Assets,
                ResolveCreditItemId(spConst),
                rewardCnt,
                ct);
        }

        var resp = new SC_SPACESHIP_GUEST_ROOM_DELETE_CLUE
        {
            ClueInstId = req.ClueInstId,
            RecycleCreditRewardCnt = rewardCnt,
            IsSelfClue = isSelfClue
        };
        foreach (var (slot, instId) in gr.PlacedClues)
            resp.PlacedClueStatus[slot] = instId;

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomReadClueAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_READ_CLUE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var targetIds = new HashSet<ulong>(req.ClueInstIds);
        if (targetIds.Count == 0)
            return;

        foreach (var clue in gr.SelfClues.Concat(gr.ReceiveClues).Concat(gr.PreReceiveClues))
        {
            if (targetIds.Contains(clue.InstId))
                clue.IsRead = true;
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomGetClueInfoAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_GET_CLUE_INFO req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        var gr = ship.GuestRoom;
        var clueRoomLevel = ship.Rooms.Values
            .FirstOrDefault(r => r.RoomType == RoomTypeGuestRoomClueExtension)?.Level ?? 1;

        var resp = new SC_SPACESHIP_GUEST_ROOM_GET_CLUE_INFO
        {
            Data = BuildClueDataProto(gr, clueRoomLevel)
        };
        resp.JoinedInfoExchangeRoleIds.AddRange(gr.JoinedInfoExchangeRoleIds.Keys);

        await ctx.SendAsync(resp, ct);
    }

    public async Task OnGuestRoomOpenInfoExchangeAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_OPEN_INFO_EXCHANGE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        if (gr.NextInfoExchangeId == 0)
            gr.NextInfoExchangeId = 1;

        var duration = spConst.SpaceshipGuestRoomInformationExchangeDuration > 0
            ? spConst.SpaceshipGuestRoomInformationExchangeDuration
            : 72000L;

        gr.InfoExchangeInstId = gr.NextInfoExchangeId++;
        gr.InfoExchangeExpireTs = PlayerSessionContext.ServerTimeSec() + duration;

        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_OPEN_INFO_EXCHANGE
        {
            InfoExchangeInstId = gr.InfoExchangeInstId,
            ExpireTs = gr.InfoExchangeExpireTs
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomSettleInfoExchangeAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_SETTLE_INFO_EXCHANGE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var settledInstId = gr.InfoExchangeInstId;
        var friendRoleIds = gr.JoinedInfoExchangeRoleIds.Keys.ToList();

        var consumedInstIds = new HashSet<ulong>(gr.PlacedClues.Values);
        if (consumedInstIds.Count > 0)
        {
            gr.SelfClues.RemoveAll(c => consumedInstIds.Contains(c.InstId));
            gr.ReceiveClues.RemoveAll(c => consumedInstIds.Contains(c.InstId));
            gr.PlacedClues.Clear();
        }

        gr.InfoExchangeInstId = 0;
        gr.InfoExchangeExpireTs = 0;
        gr.JoinedInfoExchangeRoleIds.Clear();

        var creditId = ResolveCreditItemId(spConst);
        var infoTokenId = ResolveInfoTokenItemId(spConst);
        await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, creditId, DefaultSettleInfoExchangeCredit, ct);
        await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, infoTokenId, DefaultSettleInfoExchangeInfoToken, ct);

        var resp = new SC_SPACESHIP_GUEST_ROOM_SETTLE_INFO_EXCHANGE
        {
            InfoExchangeInstId = settledInstId
        };
        resp.BaseRewardMap[creditId] = DefaultSettleInfoExchangeCredit;
        resp.BaseRewardMap[infoTokenId] = DefaultSettleInfoExchangeInfoToken;
        resp.FriendRoleIds.AddRange(friendRoleIds);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomJoinFriendInfoExchangeAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_JOIN_FRIEND_INFO_EXCHANGE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        gr.WeeklyJoinInfoExchangeCnt++;
        var now = PlayerSessionContext.ServerTimeSec();
        if (req.FriendRoleId != 0)
        {
            gr.JoinedInfoExchangeRoleIds[req.FriendRoleId] = now;
            if (req.FriendRoleId != ctx.Player.Base.RoleId)
            {
                var (target, targetLiveCtx, found) = await ResolvePlayerAsync(ctx, req.FriendRoleId, ct);
                if (found && target.Base.RoleId != ctx.Player.Base.RoleId)
                {
                    target.Spaceship.GuestRoom.JoinedInfoExchangeRoleIds[ctx.Player.Base.RoleId] = now;
                    await _store.SaveAsync(target, ct);
                    if (targetLiveCtx is not null)
                        await TryPushAsync(targetLiveCtx, BuildClueInfoMessage(target), ct);
                }
            }
        }

        var resp = new SC_SPACESHIP_GUEST_ROOM_JOIN_FRIEND_INFO_EXCHANGE
        {
            FriendRoleId = req.FriendRoleId,
            InfoExchangeInstId = req.InfoExchangeInstId
        };
        if (req.FriendRoleId != 0)
            resp.FriendRoleMap[req.FriendRoleId] = true;

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // G. Guest Room Furniture / Display / Visit List (6)
    // -------------------------------------------------------------------------

    public async Task OnGuestRoomSetCharPictureListAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_SET_CHAR_PICTURE_LIST req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        gr.CharPictureIds = [.. req.CharPictureIds];

        var resp = new SC_SPACESHIP_GUEST_ROOM_SET_CHAR_PICTURE_LIST();
        resp.CharPictureIds.AddRange(gr.CharPictureIds);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomSetPlayingMusicAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_SET_PLAYING_MUSIC req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        if (!string.IsNullOrWhiteSpace(req.MusicItemId))
        {
            gr.CurMusicItem = req.MusicItemId;
            if (!gr.UnlockedMusicItems.Contains(req.MusicItemId, StringComparer.Ordinal))
                gr.UnlockedMusicItems.Add(req.MusicItemId);
        }

        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_MUSIC_PLAYER_MODIFY
        {
            MusicPlayer = BuildMusicPlayerProto(gr, spConst)
        }, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomQueryVisitListAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_QUERY_VISIT_LIST req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_QUERY_VISIT_LIST
        {
            WeeklyVisitRoleCnt = gr.WeeklyVisitRoleIds.Count,
            WeeklyBeSupportedCnt = gr.WeeklyProdSupportCnt,
            WeeklyJoinInfoExchangeCnt = gr.WeeklyJoinInfoExchangeCnt
        }, ct);
    }

    public async Task OnGuestRoomRecvVisitListRewardAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_RECV_VISIT_LIST_REWARD req,
        CancellationToken ct)
    {
        await _inventory.GrantItemOrCurrencyAsync(
            ctx.Player,
            ctx,
            ctx.Assets,
            ResolveCreditItemId(ctx.Assets.Extracted.SpaceshipConst),
            DefaultVisitListRewardCredit,
            ct);

        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_RECV_VISIT_LIST_REWARD(), ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomWeaponChangeAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_WEAPON_CHANGE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        gr.DisplayWeaponMap[req.Type] = [.. req.WeaponInstIds];

        var resp = new SC_SPACESHIP_GUEST_ROOM_WEAPON_CHANGE
        {
            Type = req.Type
        };
        resp.WeaponInstIds.AddRange(req.WeaponInstIds);

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnGuestRoomCharChangeAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_GUEST_ROOM_CHAR_CHANGE req,
        CancellationToken ct)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var templateIds = new List<int>(req.CharIds.Count);
        foreach (var charId in req.CharIds)
        {
            if (ctx.Assets.CharStrToNum.TryGetValue(charId, out var numId) && numId > 0)
                templateIds.Add(numId);
            else if (int.TryParse(charId, out var parsed) && parsed > 0)
                templateIds.Add(parsed);
        }

        gr.DisplayCharIds = templateIds;

        var resp = new SC_SPACESHIP_GUEST_ROOM_CHAR_CHANGE();
        resp.CharIds.AddRange(req.CharIds);
        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // H. Expedition (4)
    // -------------------------------------------------------------------------

    public async Task OnExpeditionStartAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_EXPEDITION_START req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        var found = FindExpedition(ship.Expedition, req.ExpeditionInstanceId);
        if (found is null)
            return;

        var (_, item) = found.Value;
        item.Status = (int)ExpeditionStatus.InProgress;
        item.AssignedRoomId = req.RoomId ?? "";
        item.CharIds = DedupeNonEmpty(req.CharIds);
        item.Progress = 1.0f;

        if (!string.IsNullOrWhiteSpace(item.AssignedRoomId) &&
            ship.Rooms.TryGetValue(item.AssignedRoomId, out var room))
        {
            room.InProgressExpeditionInstId = item.InstanceId;
        }

        var resp = new SC_SPACESHIP_EXPEDITION_START
        {
            ExpeditionInstanceId = item.InstanceId,
            RoomId = item.AssignedRoomId
        };
        resp.CharIds.AddRange(item.CharIds);
        await ctx.SendAsync(resp, ct);

        await SendExpeditionUpdateAsync(ctx, item, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnExpeditionCancelAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_EXPEDITION_CANCEL req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        var found = FindExpedition(ship.Expedition, req.ExpeditionInstanceId);
        if (found is null)
            return;

        var (_, item) = found.Value;
        ClearRoomExpeditionReference(ship, item);

        item.Status = (int)ExpeditionStatus.Available;
        item.AssignedRoomId = "";
        item.CharIds.Clear();
        item.Progress = 0f;

        await ctx.SendAsync(new SC_SPACESHIP_EXPEDITION_CANCEL
        {
            ExpeditionInstanceId = item.InstanceId
        }, ct);

        await SendExpeditionUpdateAsync(ctx, item, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnExpeditionCollectAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_EXPEDITION_COLLECT req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        var found = FindExpedition(ship.Expedition, req.ExpeditionInstanceId);
        if (found is null)
            return;

        var (region, item) = found.Value;
        ClearRoomExpeditionReference(ship, item);

        item.Status = (int)ExpeditionStatus.Completed;
        item.Progress = 1.0f;
        region.UpgradeProgress += 10;

        await _inventory.GrantItemOrCurrencyAsync(
            ctx.Player,
            ctx,
            ctx.Assets,
            "item_gold",
            DefaultExpeditionCollectGold,
            ct);
        await _inventory.GrantItemOrCurrencyAsync(
            ctx.Player,
            ctx,
            ctx.Assets,
            ResolveCreditItemId(ctx.Assets.Extracted.SpaceshipConst),
            DefaultExpeditionCollectCredit,
            ct);

        await ctx.SendAsync(new SC_SPACESHIP_EXPEDITION_COLLECT
        {
            ExpeditionInstanceId = item.InstanceId
        }, ct);

        await SendExpeditionUpdateAsync(ctx, item, ct);
        await SendExpeditionRegionUpdateAsync(ctx, region, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnExpeditionRefreshAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_EXPEDITION_REFRESH req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.RegionId))
            return;

        var exp = ctx.Player.Spaceship.Expedition;
        if (!exp.Regions.TryGetValue(req.RegionId, out var region))
        {
            region = new SpaceshipExpeditionRegionRecord
            {
                RegionId = req.RegionId,
                Status = (int)RegionStatus.Explored,
                Level = 1
            };
            exp.Regions[req.RegionId] = region;
        }

        var nowSec = PlayerSessionContext.ServerTimeSec();
        region.ManualRefreshCount++;
        region.RefreshExpeditionTimes.Add(nowSec);
        region.Expeditions.Clear();

        for (var i = 1; i <= DefaultExpeditionsPerRegion; i++)
        {
            if (exp.NextExpeditionInstId == 0)
                exp.NextExpeditionInstId = 1;
            region.Expeditions.Add(new SpaceshipExpeditionItemRecord
            {
                InstanceId = exp.NextExpeditionInstId++,
                ExpeditionId = $"exp_{req.RegionId}_{region.ManualRefreshCount}_{i}",
                Status = (int)ExpeditionStatus.Available,
                ExpireTime = nowSec + DefaultExpeditionExpireSeconds
            });
        }

        await ctx.SendAsync(new SC_SPACESHIP_EXPEDITION_REFRESH
        {
            RegionId = region.RegionId
        }, ct);

        await SendExpeditionRegionUpdateAsync(ctx, region, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // I. Showcase, One-Key Harvest & Chapter (3)
    // -------------------------------------------------------------------------

    public async Task OnShowcaseModifyAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_SHOWCASE_MODIFY req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        if (req.ItemId == 0)
            ship.ShowcaseInfo.Remove(req.ShowcaseId);
        else
            ship.ShowcaseInfo[req.ShowcaseId] = req.ItemId;

        var resp = new SC_SPACESHIP_SHOWCASE_MODIFY();
        foreach (var (k, v) in ship.ShowcaseInfo)
            resp.ShowcaseInfo[k] = v;

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnOneKeyHarvestAsync(
        PlayerSessionContext ctx,
        CS_SPACESHIP_ONE_KEY_HARVEST req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var targetRooms = req.RoomIds.Count > 0
            ? req.RoomIds
                .Where(id => ship.Rooms.ContainsKey(id))
                .Select(id => ship.Rooms[id])
                .ToList()
            : ship.Rooms.Values.ToList();

        var resp = new SC_SPACESHIP_ONE_KEY_HARVEST();

        foreach (var room in targetRooms)
        {
            var statusEntry = new SCD_SPACESHIP_ONE_KEY_HARVEST
            {
                RoomId = room.RoomId,
                RoomType = room.RoomType
            };

            switch (room.RoomType)
            {
                case RoomTypeManufacturingStation:
                {
                    var collected = await CollectManufacturingProductsAsync(ctx, room, ct);
                    if (collected)
                    {
                        statusEntry.Status.Add(OneKeyHarvestRoomStatus.Success);
                        await SendManufacturingSyncAsync(ctx, room, ct);
                    }
                    else
                    {
                        statusEntry.Status.Add(OneKeyHarvestRoomStatus.NeedSetFormula);
                    }
                    break;
                }

                case RoomTypeGrowCabin:
                {
                    EnsureGrowBoxes(room, spConst);
                    var harvestedItems = new List<ITEM_BUNDLE>();
                    var harvested = await HarvestGrowBoxesAsync(ctx, room, harvestAll: true, [], harvestedItems, ct);
                    if (harvested)
                    {
                        statusEntry.Status.Add(OneKeyHarvestRoomStatus.Success);
                        await SendGrowCabinModifyAsync(ctx, room, ct);
                    }
                    else
                    {
                        statusEntry.Status.Add(OneKeyHarvestRoomStatus.GrowCabinLackOfSow);
                    }
                    break;
                }

                case RoomTypeGuestRoomClueExtension:
                {
                    var maxSelfClues = spConst.SelfClueStorageMaxCount > 0 ? spConst.SelfClueStorageMaxCount : 20;
                    if (ship.GuestRoom.SelfClues.Count < maxSelfClues)
                    {
                        var clue = GenerateSelfClue(ctx);
                        statusEntry.Status.Add(OneKeyHarvestRoomStatus.Success);
                        await ctx.SendAsync(new SC_SPACESHIP_GUEST_ROOM_RECV_CLUE
                        {
                            Clue = BuildClueProto(clue)
                        }, ct);
                    }
                    else
                    {
                        statusEntry.Status.Add(OneKeyHarvestRoomStatus.GuestRoomFullClue);
                    }
                    break;
                }

                default:
                    statusEntry.Status.Add(OneKeyHarvestRoomStatus.None);
                    break;
            }

            resp.Data.Add(statusEntry);
        }

        await ctx.SendAsync(resp, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnChgSpaceshipChapterAsync(
        PlayerSessionContext ctx,
        CS_ITEM_BAG_CHG_SPACESHIP_CHAPTER req,
        CancellationToken ct)
    {
        var ship = ctx.Player.Spaceship;
        ship.SpaceshipChapterId = req.SpaceshipChapterId ?? "";

        await ctx.SendAsync(new SC_ITEM_BAG_CHG_SPACESHIP_CHAPTER
        {
            SpaceshipChapterId = ship.SpaceshipChapterId
        }, ct);
        await ctx.SaveAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private async Task<bool> TryConsumeRoomLevelCostsAsync(
        PlayerSessionContext ctx,
        string? levelKey,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(levelKey))
            return true;
        if (!ctx.Assets.Extracted.SpaceshipRoomLevels.TryGetValue(levelKey, out var entry) ||
            entry.CostItems is null || entry.CostItems.Count == 0)
        {
            return true;
        }

        if (_trainers.GetOrDefault(ctx.Uid).NoItemConsume)
            return true;

        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var cost in entry.CostItems)
        {
            if (string.IsNullOrWhiteSpace(cost.Id) || cost.Count <= 0)
                continue;
            totals[cost.Id] = totals.GetValueOrDefault(cost.Id) + cost.Count;
        }

        // First verify EVERY required cost is affordable before deducting anything.
        foreach (var (itemId, count) in totals)
        {
            var affordable = InventoryService.IsWalletCurrency(itemId, ctx.Assets)
                ? _inventory.GetMoney(ctx.Player, itemId) >= count
                : _inventory.GetItemCount(ctx.Player, itemId) >= count;
            if (!affordable)
                return false;
        }

        foreach (var (itemId, count) in totals)
        {
            if (InventoryService.IsWalletCurrency(itemId, ctx.Assets))
                await _inventory.TryConsumeMoneyAsync(ctx.Player, ctx, itemId, count, ct);
            else
                await _inventory.TryConsumeStackableItemAsync(ctx.Player, ctx, itemId, (int)Math.Min(count, int.MaxValue), ct: ct);
        }

        return true;
    }

    private async Task<bool> CollectManufacturingProductsAsync(
        PlayerSessionContext ctx,
        SpaceshipRoomRecord room,
        CancellationToken ct)
    {
        var collectedAny = false;

        if (room.ProductMap.Count > 0)
        {
            var snapshot = room.ProductMap.ToList();
            room.ProductMap.Clear();
            foreach (var (itemId, count) in snapshot)
            {
                if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
                    continue;
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, itemId, count, ct);
                collectedAny = true;
            }
            room.ManufacturingOrder = null;
        }
        else if (room.ManufacturingOrder is { RemainProduceCount: > 0 } order)
        {
            if (ctx.Assets.Extracted.SpaceshipManufactureFormulas.TryGetValue(order.FormulaId, out var formula) &&
                !string.IsNullOrWhiteSpace(formula.OutcomeItemId))
            {
                var qty = Math.Max(1, formula.PerCapacity) * order.RemainProduceCount;
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, formula.OutcomeItemId, qty, ct);
                collectedAny = true;
            }
            room.ManufacturingOrder = null;
        }

        return collectedAny;
    }

    private async Task<bool> HarvestGrowBoxesAsync(
        PlayerSessionContext ctx,
        SpaceshipRoomRecord room,
        bool harvestAll,
        IReadOnlyCollection<int> boxIds,
        ICollection<ITEM_BUNDLE> outItems,
        CancellationToken ct)
    {
        var targetSet = harvestAll ? null : new HashSet<int>(boxIds);
        var harvestedAny = false;

        foreach (var box in room.GrowBoxes)
        {
            if (string.IsNullOrWhiteSpace(box.RecipeId))
                continue;
            if (harvestAll)
            {
                if (!box.IsReady)
                    continue;
            }
            else if (!targetSet!.Contains(box.BoxId))
            {
                continue;
            }

            var formula = FindGrowFormula(ctx.Assets, box.RecipeId);
            if (formula is not null && !string.IsNullOrWhiteSpace(formula.OutcomeItemId))
            {
                var qty = Math.Max(1, formula.OutcomeItemCount);
                await _inventory.GrantItemOrCurrencyAsync(ctx.Player, ctx, ctx.Assets, formula.OutcomeItemId, qty, ct);
                outItems.Add(new ITEM_BUNDLE { Id = formula.OutcomeItemId, Count = qty });
            }

            box.PreviewRecipeId = box.RecipeId;
            box.RecipeId = "";
            box.Progress = 0f;
            box.IsReady = false;
            harvestedAny = true;
        }

        return harvestedAny;
    }

    private static SpaceshipClueRecord GenerateSelfClue(PlayerSessionContext ctx)
    {
        var gr = ctx.Player.Spaceship.GuestRoom;
        var spConst = ctx.Assets.Extracted.SpaceshipConst;
        var totalTypes = GetTotalClueSlots(spConst);
        if (gr.NextClueInstId == 0)
            gr.NextClueInstId = 1;

        var now = PlayerSessionContext.ServerTimeSec();
        var expireDuration = spConst.ClueExpireDuration > 0 ? spConst.ClueExpireDuration : 864000L;
        var nextClueId = (gr.DailyClueIndex % totalTypes) + 1;
        gr.DailyClueIndex = nextClueId;

        var clue = new SpaceshipClueRecord
        {
            ClueId = nextClueId,
            InstId = gr.NextClueInstId++,
            FromRoleId = ctx.Player.Base.RoleId,
            GenerateTs = now,
            ExpireTs = now + expireDuration,
            IsRead = false
        };
        gr.SelfClues.Add(clue);
        return clue;
    }

    private static ValueTask SendRoomUpdateAsync(
        PlayerSessionContext ctx,
        SpaceshipRoomRecord room,
        CancellationToken ct)
    {
        var mod = new SC_SPACESHIP_MODIFY_ROOM();
        mod.Rooms.Add(BuildRoomProto(room, ctx.Player.Spaceship, ctx.Assets));

        var lv = new SC_SPACESHIP_SYNC_ROOM_LEVEL_UP();
        lv.RoomLevelUpInfos.Add(new SCD_SPACESHIP_ROOM_LEVEL_UP
        {
            Id = room.RoomId,
            Type = room.RoomType,
            Level = room.Level
        });

        return SendTwoAsync(ctx, mod, lv, ct);
    }

    private static async ValueTask SendTwoAsync(
        PlayerSessionContext ctx,
        Google.Protobuf.IMessage first,
        Google.Protobuf.IMessage second,
        CancellationToken ct)
    {
        await ctx.SendAsync(first, ct);
        await ctx.SendAsync(second, ct);
    }

    private static ValueTask SendStationSyncAsync(
        PlayerSessionContext ctx,
        IEnumerable<SpaceshipRoomRecord> rooms,
        IEnumerable<SpaceshipCharRecord> chars,
        CancellationToken ct)
    {
        var msg = new SC_SPACESHIP_SYNC_ROOM_STATION();
        foreach (var room in rooms)
            msg.Rooms.Add(BuildRoomStationProto(room, ctx.Player.Spaceship));
        foreach (var ch in chars)
            msg.Chars.Add(BuildCharStationProto(ch));
        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SendModifyCharsAsync(
        PlayerSessionContext ctx,
        IEnumerable<SpaceshipCharRecord> chars,
        CancellationToken ct)
    {
        var msg = new SC_SPACESHIP_MODIFY_CHAR();
        foreach (var ch in chars)
            msg.Chars.Add(BuildCharProto(ch));
        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SendManufacturingSyncAsync(
        PlayerSessionContext ctx,
        SpaceshipRoomRecord room,
        CancellationToken ct)
    {
        var sync = new SC_SPACESHIP_MANUFACTURING_STATION_SYNC
        {
            RoomId = room.RoomId,
            RemainProduceOrder = BuildManufacturingOrderProto(room.ManufacturingOrder)
        };
        foreach (var (itemId, count) in room.ProductMap)
            sync.ProductMap[itemId] = count;
        return ctx.SendAsync(sync, ct);
    }

    private static ValueTask SendGrowCabinModifyAsync(
        PlayerSessionContext ctx,
        SpaceshipRoomRecord room,
        CancellationToken ct)
    {
        var msg = new SC_SPACESHIP_MODIFY_GROW_CABIN
        {
            Id = room.RoomId
        };
        AppendGrowBoxes(msg.Boxes, room, ctx.Assets.Extracted.SpaceshipConst);
        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SendPlaceClueAsync(
        PlayerSessionContext ctx,
        SpaceshipGuestRoomRecord gr,
        CancellationToken ct)
    {
        var resp = new SC_SPACESHIP_GUEST_ROOM_PLACE_CLUE();
        foreach (var (slot, instId) in gr.PlacedClues)
            resp.PlacedClueStatus[slot] = instId;
        return ctx.SendAsync(resp, ct);
    }

    private static ValueTask SendExpeditionUpdateAsync(
        PlayerSessionContext ctx,
        SpaceshipExpeditionItemRecord item,
        CancellationToken ct)
    {
        var msg = new SC_SPACESHIP_EXPEDITION_EXPEDITION_UPDATE();
        msg.Expeditions.Add(BuildExpeditionItemProto(item));
        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SendExpeditionRegionUpdateAsync(
        PlayerSessionContext ctx,
        SpaceshipExpeditionRegionRecord region,
        CancellationToken ct)
    {
        var msg = new SC_SPACESHIP_EXPEDITION_REGION_UPDATE();
        msg.Domains.Add(new SCD_SPACESHIP_EXPEDITION_DOMAIN
        {
            DomainId = region.RegionId,
            Progress = region.UpgradeProgress
        });
        msg.Regions.Add(BuildExpeditionRegionProto(region));
        return ctx.SendAsync(msg, ct);
    }

    private static SCD_SPACESHIP_ROOM_SCHEDULE BuildScheduleProto(SpaceshipRoomRecord room)
    {
        var schedule = new SCD_SPACESHIP_ROOM_SCHEDULE
        {
            AutoSchedule = room.AutoSchedule,
            StartTsOffset = room.StartTsOffset,
            EndTsOffset = room.EndTsOffset,
            AppliesTeamType = room.AppliesTeamType,
            CurrentWorkingTeamType = room.CurrentWorkingTeamType,
            TeamCount = room.TeamCount
        };
        schedule.StationedCharListA.AddRange(room.StationedCharsA);
        schedule.StationedCharListB.AddRange(room.StationedCharsB);
        return schedule;
    }

    private static SCD_SPACESHIP_ROOM_STATION BuildRoomStationProto(
        SpaceshipRoomRecord room,
        PlayerSpaceshipData ship)
    {
        var st = new SCD_SPACESHIP_ROOM_STATION
        {
            Id = room.RoomId,
            Type = room.RoomType,
            Schedule = BuildScheduleProto(room)
        };
        st.StationedCharList.AddRange(room.StationedChars);

        switch (room.RoomType)
        {
            case RoomTypeManufacturingStation:
                st.ManufacturingStationProduceStatus = new SCD_SPACESHIP_MANUFACTURING_STATION_PRODUCE_STATUS
                {
                    RemainProduceOrder = BuildManufacturingOrderProto(room.ManufacturingOrder)
                };
                break;

            case RoomTypeGrowCabin:
            {
                var growStatus = new SCD_SPACESHIP_GROW_CABIN_PRODUCE_STATUS();
                foreach (var box in room.GrowBoxes.OrderBy(b => b.BoxId))
                    growStatus.Boxes.Add(BuildGrowBoxProto(box));
                st.GrowCabinProduceStatus = growStatus;
                break;
            }

            case RoomTypeGuestRoom:
            case RoomTypeGuestRoomClueExtension:
                st.GuestRoomProduceStatus = new SCD_SPACESHIP_GUEST_ROOM_PRODUCE_STATUS
                {
                    CurCollectProcess = ship.GuestRoom.CollectClueProgress
                };
                break;
        }

        return st;
    }

    private static SCD_SPACESHIP_CHAR_STATION BuildCharStationProto(SpaceshipCharRecord ch) => new()
    {
        CharId = ch.CharId,
        StationedRoomId = ch.StationedRoomId ?? "",
        IsWorking = ch.IsWorking,
        PhysicalStrength = ch.PhysicalStrength,
        TeamType = (SpaceshipCharTeamType)Math.Clamp(ch.TeamType, 0, 2)
    };

    private static SPACESHIP_MANUFACTURING_ORDER? BuildManufacturingOrderProto(SpaceshipManufacturingOrderRecord? order)
    {
        if (order is null || string.IsNullOrWhiteSpace(order.FormulaId))
            return null;

        return new SPACESHIP_MANUFACTURING_ORDER
        {
            FormulaId = order.FormulaId,
            RemainProduceCount = order.RemainProduceCount,
            CurrentProgress = (int)Math.Clamp(order.CurrentProgress, 0L, int.MaxValue)
        };
    }

    private static SCD_SPACESHIP_GROW_BOX BuildGrowBoxProto(SpaceshipGrowBoxRecord box) => new()
    {
        BoxId = box.BoxId,
        RecipeId = box.RecipeId ?? "",
        PreviewRecipeId = box.PreviewRecipeId ?? "",
        Progress = box.Progress,
        IsReady = box.IsReady
    };

    private static void AppendGrowBoxes(
        Google.Protobuf.Collections.RepeatedField<SCD_SPACESHIP_GROW_BOX> target,
        SpaceshipRoomRecord room,
        SpaceshipConstData spConst)
    {
        if (room.GrowBoxes.Count > 0)
        {
            foreach (var box in room.GrowBoxes.OrderBy(b => b.BoxId))
                target.Add(BuildGrowBoxProto(box));
            return;
        }

        var boxCount = Math.Max(1, spConst.GrowCabinBoxCount);
        for (var boxId = 1; boxId <= boxCount; boxId++)
            target.Add(new SCD_SPACESHIP_GROW_BOX { BoxId = boxId });
    }

    private static SCD_SPACESHIP_GUEST_ROOM_MUSIC_PLAYER BuildMusicPlayerProto(
        SpaceshipGuestRoomRecord gr,
        SpaceshipConstData spConst)
    {
        var defaultMusic = string.IsNullOrWhiteSpace(spConst.MusicPlayerDefaultMusic)
            ? "item_music_fac_dijiang"
            : spConst.MusicPlayerDefaultMusic;
        var mp = new SCD_SPACESHIP_GUEST_ROOM_MUSIC_PLAYER
        {
            CurMusicItem = string.IsNullOrWhiteSpace(gr.CurMusicItem) ? defaultMusic : gr.CurMusicItem
        };
        mp.UnlockMusicItemList.AddRange(gr.UnlockedMusicItems);
        if (mp.UnlockMusicItemList.Count == 0)
            mp.UnlockMusicItemList.Add(defaultMusic);
        return mp;
    }

    private static SPACESHIP_GUEST_ROOM_CLUE BuildClueProto(SpaceshipClueRecord rec) => new()
    {
        ClueId = $"clue_{rec.ClueId}",
        InstId = rec.InstId,
        FromRoleId = rec.FromRoleId,
        ExpireTs = rec.ExpireTs,
        GenerateTs = rec.GenerateTs,
        IsRead = rec.IsRead
    };

    private static SPACESHIP_GUEST_ROOM_CLUE_DATA BuildClueDataProto(
        SpaceshipGuestRoomRecord gr,
        int clueRoomLevel)
    {
        var data = new SPACESHIP_GUEST_ROOM_CLUE_DATA
        {
            InfoExchangeInstId = gr.InfoExchangeInstId,
            InfoExchangeExpireTs = gr.InfoExchangeExpireTs,
            CollectClueProgress = gr.CollectClueProgress,
            ClueRoomLevel = clueRoomLevel,
            BaseCreditReward = DefaultSettleInfoExchangeCredit,
            BaseInfoReward = DefaultSettleInfoExchangeInfoToken,
            JoinFriendExchangeCnt = gr.WeeklyJoinInfoExchangeCnt,
            DailyClueIndex = gr.DailyClueIndex,
            RecvClueCnt = gr.RecvClueCnt
        };

        foreach (var c in gr.SelfClues)
            data.SelfClues.Add(BuildClueProto(c));
        foreach (var c in gr.ReceiveClues)
            data.ReceiveClues.Add(BuildClueProto(c));
        foreach (var c in gr.PreReceiveClues)
            data.PreReceiveClues.Add(BuildClueProto(c));
        foreach (var (slot, instId) in gr.PlacedClues)
            data.PlacedClueStatus[slot] = instId;
        foreach (var (roleId, ts) in gr.JoinedInfoExchangeRoleIds)
            data.JoinedInfoExchangeRoleIds[roleId] = ts;

        return data;
    }

    private static SCD_SPACESHIP_ASSIST BuildAssistProto(PlayerSpaceshipData ship)
    {
        var assist = ship.Assist ?? new SpaceshipAssistRecord();
        var proto = new SCD_SPACESHIP_ASSIST
        {
            HelpOthersCount = assist.HelpOthersCount
        };

        foreach (var (roomId, count) in assist.BeHelpedCountMap)
        {
            var roomType = ship.Rooms.TryGetValue(roomId, out var room) ? room.RoomType : RoomTypeControlCenter;
            proto.BeHelpedCountTotal[roomId] = BuildBeHelpedCount(roomType, count);
            if (assist.BeHelpedCreditLeft > 0)
                proto.BeHelpedCreditLeft[roomId] = BuildBeHelpedCount(roomType, assist.BeHelpedCreditLeft);
        }

        return proto;
    }

    private static BeHelpedCount BuildBeHelpedCount(int roomType, int count)
    {
        var entry = new BeHelpedCount();
        switch (roomType)
        {
            case RoomTypeManufacturingStation:
                entry.ManufacturingStation = count;
                break;
            case RoomTypeGrowCabin:
                entry.GrowCabin[1] = count;
                break;
            case RoomTypeCommandCenter:
                entry.CommandCenter = count;
                break;
            default:
                entry.ControlCenter = count;
                break;
        }
        return entry;
    }

    private static SCD_SPACESHIP_EXPEDITION BuildExpeditionProto(SpaceshipExpeditionRecord? exp)
    {
        var src = exp ?? new SpaceshipExpeditionRecord();
        var proto = new SCD_SPACESHIP_EXPEDITION
        {
            InfoTokens = src.InfoTokens
        };

        foreach (var region in src.Regions.Values)
        {
            proto.Domains.Add(new SCD_SPACESHIP_EXPEDITION_DOMAIN
            {
                DomainId = region.RegionId,
                Progress = region.UpgradeProgress
            });
            proto.Regions.Add(BuildExpeditionRegionProto(region));
        }

        return proto;
    }

    private static SCD_SPACESHIP_EXPEDITION_REGION BuildExpeditionRegionProto(SpaceshipExpeditionRegionRecord region)
    {
        var proto = new SCD_SPACESHIP_EXPEDITION_REGION
        {
            RegionId = region.RegionId,
            Status = (RegionStatus)Math.Clamp(region.Status, 0, 2),
            Level = region.Level,
            UpgradeProgress = region.UpgradeProgress,
            ManualRefreshCount = region.ManualRefreshCount
        };
        proto.RefreshExpeditionTime.AddRange(region.RefreshExpeditionTimes);
        foreach (var item in region.Expeditions)
            proto.Expeditions.Add(BuildExpeditionItemProto(item));
        return proto;
    }

    private static SCD_SPACESHIP_EXPEDITION_EXPEDITION BuildExpeditionItemProto(SpaceshipExpeditionItemRecord item) => new()
    {
        InstanceId = item.InstanceId,
        ExpeditionId = item.ExpeditionId,
        Status = (ExpeditionStatus)Math.Clamp(item.Status, 0, 2),
        ExpireTime = item.ExpireTime,
        AssignedRoomId = item.AssignedRoomId ?? "",
        Progress = item.Progress
    };

    private static (SpaceshipExpeditionRegionRecord Region, SpaceshipExpeditionItemRecord Item)? FindExpedition(
        SpaceshipExpeditionRecord exp,
        ulong instanceId)
    {
        foreach (var region in exp.Regions.Values)
        {
            var item = region.Expeditions.FirstOrDefault(e => e.InstanceId == instanceId);
            if (item is not null)
                return (region, item);
        }
        return null;
    }

    private static void ClearRoomExpeditionReference(PlayerSpaceshipData ship, SpaceshipExpeditionItemRecord item)
    {
        if (!string.IsNullOrWhiteSpace(item.AssignedRoomId) &&
            ship.Rooms.TryGetValue(item.AssignedRoomId, out var room) &&
            room.InProgressExpeditionInstId == item.InstanceId)
        {
            room.InProgressExpeditionInstId = 0;
        }
    }

    private static int ResolveRoomType(int roomType) => roomType switch
    {
        FlexRoomTypeManufacturing => RoomTypeManufacturingStation,
        FlexRoomTypeGrowCabin => RoomTypeGrowCabin,
        _ => roomType
    };

    private static int GetMaxRoomLevel(int roomType) => roomType switch
    {
        RoomTypeControlCenter => 5,
        RoomTypeGuestRoom => 1,
        _ => 3
    };

    private static string ResolveRoomLevelKey(int roomType, int level) => roomType switch
    {
        RoomTypeControlCenter => $"control_center_level_{level}",
        RoomTypeManufacturingStation => $"manufacturing_station_level_{level}",
        RoomTypeGrowCabin => $"grow_cabin_level_{level}",
        RoomTypeGuestRoom => $"guest_room_level_{level}",
        RoomTypeCommandCenter => $"command_center_level_{level}",
        RoomTypeGuestRoomClueExtension => $"guest_room_clue_extension_level_{level}",
        _ => $"control_center_level_{level}"
    };

    private static bool IsProtectedRoom(SpaceshipRoomRecord room, SpaceshipConstData spConst) =>
        room.RoomType is RoomTypeControlCenter or RoomTypeGuestRoom or RoomTypeGuestRoomClueExtension ||
        string.Equals(room.RoomId, spConst.ControlCenterRoomId, StringComparison.Ordinal) ||
        string.Equals(room.RoomId, spConst.GuestRoomId, StringComparison.Ordinal) ||
        string.Equals(room.RoomId, spConst.GuestRoomClueExtensionId, StringComparison.Ordinal);

    private static SpaceshipCharRecord GetOrAddChar(
        PlayerSpaceshipData ship,
        string charId,
        SpaceshipConstData spConst)
    {
        if (!ship.Chars.TryGetValue(charId, out var ch))
        {
            ch = new SpaceshipCharRecord
            {
                CharId = charId,
                PhysicalStrength = spConst.MaxPhysicalStrength > 0 ? spConst.MaxPhysicalStrength : 10000,
                Favorability = spConst.MaxFavorability > 0 ? spConst.MaxFavorability : 1500
            };
            ship.Chars[charId] = ch;
        }
        return ch;
    }

    private static void RemoveCharFromOtherRooms(
        PlayerSpaceshipData ship,
        string charId,
        string keepRoomId,
        IDictionary<string, SpaceshipRoomRecord> touchedRooms)
    {
        foreach (var other in ship.Rooms.Values)
        {
            if (string.Equals(other.RoomId, keepRoomId, StringComparison.Ordinal))
                continue;

            var changed = false;
            changed |= other.StationedChars.RemoveAll(c => string.Equals(c, charId, StringComparison.Ordinal)) > 0;
            changed |= other.StationedCharsA.RemoveAll(c => string.Equals(c, charId, StringComparison.Ordinal)) > 0;
            changed |= other.StationedCharsB.RemoveAll(c => string.Equals(c, charId, StringComparison.Ordinal)) > 0;
            if (changed)
                touchedRooms[other.RoomId] = other;
        }
    }

    private static void EnsureGrowBoxes(SpaceshipRoomRecord room, SpaceshipConstData spConst)
    {
        var boxCount = Math.Max(1, spConst.GrowCabinBoxCount);
        for (var boxId = 1; boxId <= boxCount; boxId++)
        {
            if (!room.GrowBoxes.Any(b => b.BoxId == boxId))
                room.GrowBoxes.Add(new SpaceshipGrowBoxRecord { BoxId = boxId });
        }
    }

    private static SpaceshipGrowBoxRecord FindOrAddGrowBox(SpaceshipRoomRecord room, int boxId)
    {
        var box = room.GrowBoxes.FirstOrDefault(b => b.BoxId == boxId);
        if (box is null)
        {
            box = new SpaceshipGrowBoxRecord { BoxId = boxId };
            room.GrowBoxes.Add(box);
        }
        return box;
    }

    private static SpaceshipGrowCabinFormulaEntry? FindGrowFormula(AssetManager assets, string recipeId)
    {
        if (string.IsNullOrWhiteSpace(recipeId))
            return null;

        if (assets.Extracted.SpaceshipGrowCabinFormulas.TryGetValue(recipeId, out var direct))
            return direct;

        return assets.Extracted.SpaceshipGrowCabinFormulas.Values
            .FirstOrDefault(v => string.Equals(v.SeedFormulaId, recipeId, StringComparison.Ordinal));
    }

    private static bool RemoveClueByInstId(SpaceshipGuestRoomRecord gr, ulong clueInstId, out bool isSelfClue)
    {
        var selfIdx = gr.SelfClues.FindIndex(c => c.InstId == clueInstId);
        if (selfIdx >= 0)
        {
            gr.SelfClues.RemoveAt(selfIdx);
            RemovePlacedClueInst(gr, clueInstId);
            isSelfClue = true;
            return true;
        }

        var recvIdx = gr.ReceiveClues.FindIndex(c => c.InstId == clueInstId);
        if (recvIdx >= 0)
        {
            gr.ReceiveClues.RemoveAt(recvIdx);
            RemovePlacedClueInst(gr, clueInstId);
            isSelfClue = false;
            return true;
        }

        isSelfClue = false;
        return false;
    }

    private static void RemovePlacedClueInst(SpaceshipGuestRoomRecord gr, ulong clueInstId)
    {
        var slotsToRemove = gr.PlacedClues
            .Where(kv => kv.Value == clueInstId)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var slot in slotsToRemove)
            gr.PlacedClues.Remove(slot);
    }

    private static int GetTotalClueSlots(SpaceshipConstData spConst) =>
        spConst.SpaceshipGuestRoomClueTypeTotalCount > 0 ? spConst.SpaceshipGuestRoomClueTypeTotalCount : 7;

    private static string ResolveCreditItemId(SpaceshipConstData spConst) =>
        string.IsNullOrWhiteSpace(spConst.CreditItemId) ? "item_spaceship_credit" : spConst.CreditItemId;

    private static string ResolveInfoTokenItemId(SpaceshipConstData spConst) =>
        string.IsNullOrWhiteSpace(spConst.InfoTokenItemId) ? "item_spaceship_intelligence" : spConst.InfoTokenItemId;

    private static List<string> DedupeNonEmpty(IEnumerable<string> input)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in input)
        {
            if (!string.IsNullOrWhiteSpace(s) && seen.Add(s))
                result.Add(s);
        }
        return result;
    }

    private async Task<(PlayerSaveData Player, PlayerSessionContext? LiveCtx, bool Found)> ResolvePlayerAsync(
        PlayerSessionContext ctx,
        ulong roleId,
        CancellationToken ct)
    {
        if (roleId == 0 || roleId == ctx.Player.Base.RoleId)
            return (ctx.Player, ctx, true);

        if (_sessions.TryGetByRoleId(roleId, out var liveCtx) && liveCtx is not null)
            return (liveCtx.Player, liveCtx, true);

        var loaded = await _store.LoadByRoleIdAsync(roleId, ctx.Assets, ct);
        if (loaded is not null)
            return (loaded, null, true);

        return (ctx.Player, ctx, false);
    }

    private static void DeliverClueToTarget(
        SpaceshipGuestRoomRecord targetGr,
        SpaceshipClueRecord sourceClue,
        ulong fromRoleId)
    {
        var existingIds = targetGr.SelfClues
            .Concat(targetGr.ReceiveClues)
            .Concat(targetGr.PreReceiveClues)
            .Select(c => c.InstId)
            .ToHashSet();

        var nextInstId = targetGr.NextClueInstId == 0 ? 1UL : targetGr.NextClueInstId;
        while (nextInstId == 0 || existingIds.Contains(nextInstId))
            nextInstId++;
        targetGr.NextClueInstId = nextInstId + 1;

        targetGr.PreReceiveClues.Add(new SpaceshipClueRecord
        {
            ClueId = sourceClue.ClueId,
            InstId = nextInstId,
            FromRoleId = fromRoleId,
            GenerateTs = sourceClue.GenerateTs,
            ExpireTs = sourceClue.ExpireTs,
            IsRead = false
        });
    }

    private static SC_SPACESHIP_GUEST_ROOM_GET_CLUE_INFO BuildClueInfoMessage(PlayerSaveData player)
    {
        var ship = player.Spaceship;
        var gr = ship.GuestRoom;
        var clueRoomLevel = ship.Rooms.Values
            .FirstOrDefault(r => r.RoomType == RoomTypeGuestRoomClueExtension)?.Level ?? 1;

        var msg = new SC_SPACESHIP_GUEST_ROOM_GET_CLUE_INFO
        {
            Data = BuildClueDataProto(gr, clueRoomLevel)
        };
        msg.JoinedInfoExchangeRoleIds.AddRange(gr.JoinedInfoExchangeRoleIds.Keys);
        return msg;
    }

    private async Task TryPushAsync(
        PlayerSessionContext targetCtx,
        Google.Protobuf.IMessage message,
        CancellationToken ct)
    {
        try
        {
            await targetCtx.SendAsync(message, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to push {MessageType} to online role {RoleId}.",
                message.GetType().Name, targetCtx.Player.Base.RoleId);
        }
    }
}
