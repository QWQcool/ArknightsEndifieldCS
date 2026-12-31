using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Executes the complete login synchronization sequence (M0 16 modules + M1 Shop/Wallet/Bag + M2 Missions/Dungeons/Factory).
/// </summary>
public sealed class LoginSyncService
{
    private readonly SceneService _sceneService;
    private readonly SessionRegistry _sessions;
    private readonly ILogger<LoginSyncService>? _logger;

    public LoginSyncService(
        SceneService sceneService,
        SessionRegistry sessions,
        ILogger<LoginSyncService>? logger = null)
    {
        _sceneService = sceneService;
        _sessions = sessions;
        _logger = logger;
    }

    public async Task SyncOnLoginAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        await SyncBaseDataAsync(ctx, ct);
        await SyncGameVarsAsync(ctx, ct);
        await SyncUnlockAsync(ctx, ct);
        await SyncItemBagScopesAsync(ctx, ct);
        await SyncCharBagAsync(ctx, ct);
        await SyncEquipAndGemExtrasAsync(ctx, ct);
        await SyncBitsetAsync(ctx, ct);
        await SyncDungeonAsync(ctx, ct);
        await SyncDomainDevAsync(ctx, ct);
        await SyncFactoryAsync(ctx, ct);
        await SyncStubsAsync(ctx, ct);
        await SyncShopAsync(ctx, ct);
        await SyncFriendPersonalDataAsync(ctx, ct);
        await SyncSocialAndRoomGamesAsync(ctx, ct);
        await SyncMissionsAsync(ctx, ct);
        await SyncDialogsAndGuidesAsync(ctx, ct);
        await SyncSpaceshipAsync(ctx, ct);
        await SyncBirthdayAsync(ctx, ct);
        await SyncWalletAsync(ctx, ct);
        await SyncGachaAsync(ctx, ct);
        await ctx.SendAsync(new SC_SYNC_FULL_DATA_END(), ct);
        await _sceneService.BeginChangeSceneAsync(ctx, ct);
    }

    public static ValueTask SyncBaseDataAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var b = ctx.Player.Base;
        var msg = new SC_SYNC_BASE_DATA
        {
            Roleid = b.RoleId,
            RoleName = b.RoleName,
            Level = b.Level,
            Exp = b.Exp,
            Gender = (GENDER)b.Gender,
            ShortId = b.GetShortId(),
            CreateTs = b.CreateTs,
            CreateTsDisplay = b.CreateTsDisplay
        };
        if (!string.IsNullOrEmpty(ctx.Player.ProfileExtras?.ClientSettingBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(ctx.Player.ProfileExtras.ClientSettingBase64);
                msg.ClientSetting = ByteString.CopyFrom(bytes);
            }
            catch (FormatException)
            {
            }
        }
        return ctx.SendAsync(msg, ct);
    }

    public static ValueTask SyncGameVarsAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = BuildSafeGameVarsSync(ctx.Player, out var omittedCount);
        if (omittedCount > 0)
        {
            Console.Error.WriteLine(
                $"[LoginSyncService] UID '{ctx.Uid}': truncated {omittedCount} oversized GameVar entries to keep SC_SYNC_ALL_GAME_VAR within {MaxSafeFrameBodyBytes} bytes.");
        }
        return ctx.SendAsync(msg, ct);
    }

    public static SC_SYNC_ALL_GAME_VAR BuildSafeGameVarsSync(PlayerSaveData player, out int omittedCount)
    {
        omittedCount = 0;
        var msg = new SC_SYNC_ALL_GAME_VAR();
        foreach (var (k, v) in player.GameVars.ServerVars)
            msg.ServerVars[k] = v;
        foreach (var (k, v) in player.GameVars.ClientVars)
            msg.ClientVars[k] = v;

        if (msg.CalculateSize() <= MaxSafeFrameBodyBytes)
            return msg;

        // Rebuild within MaxSafeFrameBodyBytes: preserve ServerVars first, then ClientVars in deterministic key order.
        var bounded = new SC_SYNC_ALL_GAME_VAR();
        foreach (var (k, v) in player.GameVars.ServerVars.OrderBy(kv => kv.Key))
        {
            bounded.ServerVars[k] = v;
            if (bounded.CalculateSize() > MaxSafeFrameBodyBytes)
            {
                bounded.ServerVars.Remove(k);
                omittedCount++;
            }
        }

        foreach (var (k, v) in player.GameVars.ClientVars.OrderBy(kv => kv.Key))
        {
            bounded.ClientVars[k] = v;
            if (bounded.CalculateSize() > MaxSafeFrameBodyBytes)
            {
                bounded.ClientVars.Remove(k);
                omittedCount++;
            }
        }

        return bounded;
    }

    public static ValueTask SyncUnlockAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_SYNC_ALL_UNLOCK();
        msg.UnlockSystems.AddRange(ctx.Player.UnlockedSystems);
        if (msg.CalculateSize() > MaxSafeFrameBodyBytes)
        {
            msg = new SC_SYNC_ALL_UNLOCK();
            foreach (var sysId in ctx.Player.UnlockedSystems)
            {
                msg.UnlockSystems.Add(sysId);
                if (msg.CalculateSize() > MaxSafeFrameBodyBytes)
                {
                    msg.UnlockSystems.RemoveAt(msg.UnlockSystems.Count - 1);
                    break;
                }
            }
        }
        return ctx.SendAsync(msg, ct);
    }

    public static async Task SyncItemBagScopesAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var bagData = ctx.Player.ItemBag;
        var bagProto = new SCD_ITEM_BAG { GridLimit = 100 };
        foreach (var grid in bagData.BagGrids.Values.OrderBy(g => g.GridIndex))
        {
            if (grid.Count <= 0) continue;
            bagProto.Grids.Add(new SCD_ITEM_GRID
            {
                GridIndex = grid.GridIndex,
                Id = grid.Id,
                Count = grid.Count
            });
        }

        var quickBar = new SCD_ITEM_BAG_SYNC_QUICK_BAR { Pos = bagData.QuickBarPos };
        quickBar.ItemId.AddRange(bagData.QuickBar);

        var msg = new SC_ITEM_BAG_SCOPE_SYNC
        {
            Bag = bagProto,
            QuickBar = quickBar,
            Assistant = new SCD_ITEM_BAG_SCOPE_ASSISTANT { BatchMoveFlag = bagData.BatchMoveFlag },
            ScopeName = 1,
            CurrentChapterId = ctx.Player.Factory.CurrentChapterId
        };

        var weaponDepot = new SCD_ITEM_DEPOT();
        foreach (var weapon in bagData.Weapons)
        {
            var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
            weaponDepot.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL, ctx.Assets));
        }
        msg.Depot[1] = weaponDepot;

        var gemDepot = new SCD_ITEM_DEPOT();
        foreach (var gem in bagData.Gems)
        {
            var attachWeapon = bagData.FindWeaponWithGem(gem.InstId);
            gemDepot.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeapon?.InstId ?? 0UL, ctx.Assets));
        }
        msg.Depot[2] = gemDepot;

        var equipDepot = new SCD_ITEM_DEPOT();
        foreach (var equip in bagData.Equips)
        {
            var owner = ctx.Player.CharBag.FindWithEquip(equip.InstId);
            equipDepot.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, owner?.Char.ObjId ?? 0UL, ctx.Assets));
        }
        msg.Depot[3] = equipDepot;

        foreach (var (depotType, items) in bagData.StackableDepot)
        {
            if (depotType is >= 1 and <= 3)
                continue;
            var depot = new SCD_ITEM_DEPOT();
            foreach (var (itemId, count) in items)
            {
                if (count > 0)
                    depot.StackableItems[itemId] = count;
            }
            msg.Depot[depotType] = depot;
        }

        foreach (var (chapterId, items) in bagData.FactoryDepot)
        {
            var depot = new SCD_ITEM_DEPOT();
            foreach (var (itemId, count) in items)
            {
                if (count > 0)
                    depot.StackableItems[itemId] = count;
            }
            msg.FactoryDepot[chapterId] = depot;
        }

        if (msg.CalculateSize() <= MaxSafeFrameBodyBytes)
        {
            await ctx.SendAsync(msg, ct);
            await ctx.SendAsync(CharShopAndBagExtrasHandlers.BuildItemBagCommonSync(ctx.Player), ct);
            return;
        }

        // Chunk oversized item bag sync across initial SC_ITEM_BAG_SCOPE_SYNC + SC_ITEM_BAG_SCOPE_MODIFY frames.
        var initialSync = new SC_ITEM_BAG_SCOPE_SYNC
        {
            Bag = bagProto,
            QuickBar = quickBar,
            Assistant = new SCD_ITEM_BAG_SCOPE_ASSISTANT { BatchMoveFlag = bagData.BatchMoveFlag },
            ScopeName = 1,
            CurrentChapterId = ctx.Player.Factory.CurrentChapterId
        };
        initialSync.Depot[1] = new SCD_ITEM_DEPOT();
        initialSync.Depot[2] = new SCD_ITEM_DEPOT();
        initialSync.Depot[3] = new SCD_ITEM_DEPOT();
        await ctx.SendAsync(initialSync, ct);

        foreach (var (depotId, depot) in msg.Depot.OrderBy(kv => kv.Key))
        {
            if (depot.InstList.Count == 0 && depot.StackableItems.Count == 0)
                continue;

            var mod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            var dm = new SCD_ITEM_DEPOT_MODIFY();
            mod.Depot[depotId] = dm;

            foreach (var grid in depot.InstList)
            {
                dm.InstList.Add(grid);
                if (mod.CalculateSize() > MaxSafeFrameBodyBytes - 4096)
                {
                    if (dm.InstList.Count > 1)
                    {
                        dm.InstList.RemoveAt(dm.InstList.Count - 1);
                        await ctx.SendAsync(mod, ct);
                        mod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        dm = new SCD_ITEM_DEPOT_MODIFY();
                        mod.Depot[depotId] = dm;
                        dm.InstList.Add(grid);
                    }
                    else
                    {
                        await ctx.SendAsync(mod, ct);
                        mod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        dm = new SCD_ITEM_DEPOT_MODIFY();
                        mod.Depot[depotId] = dm;
                    }
                }
            }

            foreach (var (itemId, count) in depot.StackableItems)
            {
                dm.Items[itemId] = count;
                if (mod.CalculateSize() > MaxSafeFrameBodyBytes - 2048)
                {
                    dm.Items.Remove(itemId);
                    if (dm.InstList.Count > 0 || dm.Items.Count > 0)
                        await ctx.SendAsync(mod, ct);
                    mod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    dm = new SCD_ITEM_DEPOT_MODIFY();
                    mod.Depot[depotId] = dm;
                    dm.Items[itemId] = count;
                }
            }

            if (dm.InstList.Count > 0 || dm.Items.Count > 0)
                await ctx.SendAsync(mod, ct);
        }

        foreach (var (chapterId, depot) in msg.FactoryDepot)
        {
            if (depot.StackableItems.Count == 0)
                continue;
            var mod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            var dm = new SCD_ITEM_DEPOT_MODIFY();
            mod.FactoryDepot[chapterId] = dm;
            foreach (var (itemId, count) in depot.StackableItems)
            {
                dm.Items[itemId] = count;
                if (mod.CalculateSize() > MaxSafeFrameBodyBytes - 2048)
                {
                    dm.Items.Remove(itemId);
                    if (dm.Items.Count > 0)
                        await ctx.SendAsync(mod, ct);
                    mod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    dm = new SCD_ITEM_DEPOT_MODIFY();
                    mod.FactoryDepot[chapterId] = dm;
                    dm.Items[itemId] = count;
                }
            }
            if (dm.Items.Count > 0)
                await ctx.SendAsync(mod, ct);
        }

        await ctx.SendAsync(CharShopAndBagExtrasHandlers.BuildItemBagCommonSync(ctx.Player), ct);
    }

    public const int MaxSafeFrameBodyBytes = 58_000;

    public static async Task SyncCharBagAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        var msg = new SC_SYNC_CHAR_BAG_INFO
        {
            CurrTeamIndex = bag.CurrTeamIndex,
            TempTeamInfo = new CHAR_TEAM_INFO(),
            ScopeName = 1,
            MaxCharTeamMemberCount = TeamRecord.MaxSlots
        };

        foreach (var team in bag.Teams)
        {
            var info = new CHAR_TEAM_INFO
            {
                TeamName = team.Name,
                Leaderid = team.CharObjIds.Count > 0 ? team.LeaderObjId : 0UL
            };
            info.CharTeam.AddRange(team.CharObjIds);
            if (team.ComboSkillOrder is { Count: > 0 })
                info.ComboSkillOrder.AddRange(team.ComboSkillOrder);
            msg.TeamInfo.Add(info);
        }

        if (bag.TeamRecords is { Count: > 0 })
        {
            foreach (var (recordType, team) in bag.TeamRecords)
            {
                if (team is null) continue;
                var info = new CHAR_TEAM_INFO
                {
                    TeamName = team.Name ?? "",
                    Leaderid = team.CharObjIds is { Count: > 0 } ? team.LeaderObjId : 0UL
                };
                if (team.CharObjIds is { Count: > 0 })
                    info.CharTeam.AddRange(team.CharObjIds);
                if (team.ComboSkillOrder is { Count: > 0 })
                    info.ComboSkillOrder.AddRange(team.ComboSkillOrder);
                msg.TeamRecords[recordType] = info;
            }
        }

        foreach (var ch in bag.Chars)
        {
            var info = CharPacketBuilder.BuildCharInfo(ch, ctx.Assets, includeTalents: true, ctx.Player.ItemBag);
            if (info is not null)
                msg.CharInfo.Add(info);
        }

        await ctx.SendAsync(msg, ct);
        await ctx.SendAsync(CharShopAndBagExtrasHandlers.BuildCharCultivateInfosSync(ctx.Player), ct);
    }

    public static async Task SyncEquipAndGemExtrasAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        await ctx.SendAsync(EquipAndGemHandlers.BuildEquipFormulaSync(ctx.Player), ct);
        await ctx.SendAsync(EquipAndGemHandlers.BuildEquipPresetSync(ctx.Player), ct);
        await ctx.SendAsync(EquipAndGemHandlers.BuildWeaponGemWishListSync(ctx.Player), ct);
    }

    public static ValueTask SyncBitsetAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        const int maxSafeBitIndex = 65_535;
        var maxType = Math.Max(
            DefaultPlayerFactory.BitsetTypeCount,
            ctx.Player.Bitset.Keys.Where(k => k > 0 && k <= 256).DefaultIfEmpty(0).Max());
        var defaultWordCount = (DefaultPlayerFactory.BitsetMaxValue + 64) / 64;
        var msg = new SC_SYNC_ALL_BITSET();

        for (var bitsetType = 1; bitsetType <= maxType; bitsetType++)
        {
            ulong[] masks;
            if (ctx.Player.Bitset.TryGetValue(bitsetType, out var bits) && bits.Count > 0)
            {
                var maxBit = 0;
                foreach (var bit in bits)
                {
                    if (bit >= 0 && bit <= maxSafeBitIndex && bit > maxBit)
                        maxBit = bit;
                }

                var wordCount = Math.Max(defaultWordCount, (maxBit >> 6) + 1);
                masks = new ulong[wordCount];
                foreach (var bit in bits)
                {
                    if (bit >= 0 && bit <= maxSafeBitIndex)
                        masks[bit >> 6] |= 1UL << (bit & 63);
                }
            }
            else
            {
                masks = new ulong[defaultWordCount];
            }

            var data = new BITSET_DATA { Type = bitsetType };
            data.Value.AddRange(masks);
            msg.Bitset.Add(data);
            if (msg.CalculateSize() > MaxSafeFrameBodyBytes)
            {
                msg.Bitset.RemoveAt(msg.Bitset.Count - 1);
                break;
            }
        }

        return ctx.SendAsync(msg, ct);
    }

    private static async Task SyncDungeonAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var adv = ctx.Player.Adventure;
        await ctx.SendAsync(new SC_SYNC_FULL_DUNGEON_STATUS
        {
            CurStamina = adv.CurStamina,
            MaxStamina = adv.MaxStamina,
            NextRecoverTime = adv.NextRecoverTime
        }, ct);

        var gmSync = new SC_GAME_MECHANICS_SYNC();
        foreach (var rec in ctx.Player.Dungeon.Records.Values)
        {
            gmSync.GameRecords.Add(SceneScriptsAndDungeonExtrasHandlers.BuildGameMechanicsRecord(rec));
        }
        gmSync.GameGroupRecords.AddRange(WorldEnergySettlementAndProfileHandlers.BuildGameGroupRecords(ctx.Player, ctx.Assets));
        await ctx.SendAsync(gmSync, ct);
        await ctx.SendAsync(SceneScriptsAndDungeonExtrasHandlers.BuildSeasonTowerSyncMessage(ctx.Player), ct);
    }

    public static ValueTask SyncDomainDevAsync(PlayerSessionContext ctx, CancellationToken ct) =>
        ctx.SendAsync(WorldEnergySettlementAndProfileHandlers.BuildDomainDevSyncMessage(ctx.Player, ctx.Assets), ct);

    public static async Task SyncFactoryAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        if (DefaultPlayerFactory.ReconcileUnlockedPresetBusNodes(ctx.Player, ctx.Assets))
            await ctx.SaveAsync(ct);

        var fac = ctx.Player.Factory;
        var isStory = string.Equals(ctx.Player.Preset, "story", StringComparison.OrdinalIgnoreCase);

        var stt = new SCD_FACTORY_SYNC_STT();
        foreach (var nodeId in fac.UnlockedTechNodes)
            stt.Nodes.Add(new SCD_FACTORY_STT_NODE { Id = nodeId, State = 1 });
        foreach (var layerId in fac.UnlockedTechLayers)
            stt.Layers.Add(new SCD_FACTORY_STT_LAYER { Id = layerId, State = 1 });

        var packageIds = new List<string>();
        var seenPackages = new HashSet<string>(StringComparer.Ordinal);
        foreach (var domain in ctx.Assets.Domains.Values)
        {
            if (!string.IsNullOrWhiteSpace(domain.FacTechPackageId) &&
                seenPackages.Add(domain.FacTechPackageId))
            {
                packageIds.Add(domain.FacTechPackageId);
            }
        }
        if (seenPackages.Add("tech_group_tundra"))
            packageIds.Add("tech_group_tundra");
        if (seenPackages.Add("tech_group_jinlong"))
            packageIds.Add("tech_group_jinlong");

        foreach (var pkgId in packageIds)
        {
            stt.Packages.Add(new SCD_FACTORY_STT_PACKAGE
            {
                Id = pkgId,
                State = (!isStory || string.Equals(pkgId, "tech_group_tundra", StringComparison.Ordinal)) ? 1 : 0
            });
        }

        foreach (var cat in ctx.Assets.Extracted.FacSttCategories.Values)
        {
            if (string.IsNullOrWhiteSpace(cat.Category))
                continue;
            stt.Categories.Add(new SCD_FACTORY_STT_CATEGORY
            {
                Id = cat.Category,
                Hidden = isStory && cat.DefaultHidden
            });
        }

        var formulaMan = new SCD_FACTORY_SYNC_FORMULA_MAN();
        formulaMan.Unlocked.AddRange(fac.UnlockedFormulas);
        formulaMan.Visible.AddRange(fac.VisibleFormulas);
        formulaMan.ProductManual.AddRange(fac.ProductManual);

        var progressStatus = new SCD_FACTORY_SYNC_PROGRESS_STATUS();
        if (!isStory)
        {
            progressStatus.RiftMgr = new SCD_RIFT_MGR
            {
                EnableRiftFilling = true
            };

            if (ctx.Assets.Extracted.SkipChapterFactories.TryGetValue("skip_chapter_1", out var skipCfg) &&
                skipCfg.List is { Count: > 0 })
            {
                var skipChapter = new SCD_FACTORY_SKIP_CHAPTER();
                skipChapter.SkipUnlockBuildingIds.AddRange(skipCfg.List);
                progressStatus.SkipChapter = skipChapter;
            }
        }
        FactoryAdvancedHandlers.ApplyProgressStatusExtras(progressStatus, ctx.Player, ctx.Assets);

        await ctx.SendAsync(new SC_FACTORY_SYNC
        {
            Stt = stt,
            FormulaMan = formulaMan,
            ProgressStatus = progressStatus,
            Decorate = FactoryAdvancedHandlers.BuildDecorateSync(fac)
        }, ct);

        var scopeBookMark = new SCD_FACTORY_STATISTIC_BOOKMARK();
        var seenBookmarks = new HashSet<string>(StringComparer.Ordinal);

        var scope = new SC_FACTORY_SYNC_SCOPE
        {
            ScopeName = 1,
            CurrentChapterId = fac.CurrentChapterId,
            TransportRoute = FactoryAdvancedHandlers.BuildTransportRouteManager(fac),
            BookMark = scopeBookMark,
            PanelStore = FactoryAdvancedHandlers.BuildPanelStoreSync(ctx.Player, ctx.Assets),
            SignMgr = new SCD_FACTORY_SYNC_SIGN_MGR(),
            SharedMgr = new SCD_FACTORY_SYNC_SHARED_MGR()
        };

        foreach (var (cid, ch) in fac.Chapters)
        {
            if (ch.Bookmarks.Count == 0)
                continue;

            var chBookmark = new SCD_FACTORY_STATISTIC_BOOKMARK();
            foreach (var itemId in ch.Bookmarks)
            {
                if (string.IsNullOrWhiteSpace(itemId))
                    continue;
                chBookmark.BookmarkItemIds.Add(itemId);
                if (seenBookmarks.Add(itemId))
                    scopeBookMark.BookmarkItemIds.Add(itemId);
            }

            if (chBookmark.BookmarkItemIds.Count > 0)
                scope.StatisticBookmarkMgr[cid] = chBookmark;
        }

        scope.ActiveChapterIds.AddRange(ctx.Assets.Domains.Keys);
        await ctx.SendAsync(scope, ct);

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var chapterId in ctx.Assets.Domains.Keys)
        {
            var ch = fac.GetOrAddChapter(chapterId);
            var (powerGen, powerCost, isStopped) = ComputeChapterPower(ch);
            var domainDevLv = ctx.Player.DomainDevLevels.TryGetValue(chapterId, out var devLv) && devLv > 0
                ? devLv
                : 1u;

            var syncChapter = new SC_FACTORY_SYNC_CHAPTER
            {
                Tms = nowMs,
                ChapterId = chapterId,
                Blackboard = new SCD_FACTORY_SYNC_BLACKBOARD
                {
                    InventoryNodeId = ResolveChapterInventoryNodeId(ch),
                    Power = new SCD_FACTORY_SYNC_BLACKBOARD_POWER
                    {
                        PowerGen = powerGen,
                        PowerCost = powerCost,
                        PowerSaveMax = FactoryHandlers.PowerSaveMax,
                        PowerSaveCurrent = ch.PowerSaveCurrent,
                        IsStopByPower = isStopped,
                        BackupLastStartTs = ch.BackupLastStartTs
                    }
                },
                PinBoard = new SCD_FACTORY_SYNC_PIN_BOARD(),
                Statistic = new SCD_FACTORY_SYNC_STATISTIC(),
                PendingPlace = new SCD_FACTORY_SYNC_PENDING_PLACE(),
                SoilMgrSystem = FactoryAdvancedHandlers.BuildSoilMgrSystem(ctx.Player, chapterId, ctx.Assets)
            };

            if (ctx.Assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var chapterPanels) &&
                chapterPanels.Levels is { Count: > 0 })
            {
                foreach (var lvl in chapterPanels.Levels)
                {
                    var (bwMax, tpMax, btlMax) = ctx.Assets.ResolveLevelBandwidth(chapterId, lvl.LevelId, domainDevLv);
                    var (bwCur, tpCur, btlCur) = ComputeSceneBandwidthUsage(ch, ctx.Assets, lvl.SceneId);
                    var sceneProto = new SCD_FACTORY_SYNC_SCENE
                    {
                        SceneId = lvl.SceneId,
                        Bandwidth = new SCD_FACTORY_SYNC_SCENE_BANDWIDTH
                        {
                            Current = bwCur,
                            Max = bwMax,
                            TravelPoleCurrent = tpCur,
                            TravelPoleMax = tpMax,
                            BattleCurrent = btlCur,
                            BattleMax = btlMax,
                            SpCurrent = 0,
                            SpMax = 0
                        }
                    };

                    if (lvl.Panels is { Count: > 0 })
                    {
                        var targetLv = ch.ScenePanelLevels.TryGetValue(lvl.SceneId, out var savedLv) && savedLv > 0
                            ? savedLv
                            : 1;
                        foreach (var panelGroup in lvl.Panels.GroupBy(p => p.Index))
                        {
                            var rect = panelGroup.FirstOrDefault(p => p.Level == targetLv)
                                       ?? panelGroup.OrderBy(p => p.Level).Last();
                            sceneProto.Panels.Add(new SCD_FACTORY_SYNC_SCENE_PANEL
                            {
                                Index = rect.Index,
                                Level = rect.Level,
                                MainMesh =
                                {
                                    new SCD_RECT_INT
                                    {
                                        X = rect.X,
                                        Y = rect.Y,
                                        Z = rect.Z,
                                        L = rect.L,
                                        W = rect.W,
                                        H = rect.H
                                    }
                                }
                            });
                        }
                    }

                    if (lvl.SoilPanels is { Count: > 0 })
                    {
                        foreach (var soil in lvl.SoilPanels)
                        {
                            sceneProto.SoilPanels.Add(new SCD_FACTORY_SYNC_SCENE_PANEL
                            {
                                Index = soil.Index,
                                Level = soil.Level,
                                MainMesh =
                                {
                                    new SCD_RECT_INT
                                    {
                                        X = soil.X,
                                        Y = soil.Y,
                                        Z = soil.Z,
                                        L = soil.L,
                                        W = soil.W,
                                        H = soil.H
                                    }
                                }
                            });
                        }
                    }

                    AddSceneSettlements(sceneProto, ctx.Assets, lvl.LevelId, isStory);
                    syncChapter.Scenes.Add(sceneProto);
                }
            }
            else if (ctx.Assets.Domains.TryGetValue(chapterId, out var domain) &&
                     domain.LevelGroup is { Count: > 0 })
            {
                foreach (var levelId in domain.LevelGroup)
                {
                    var sceneId = ctx.Assets.LevelsByStrId.TryGetValue(levelId, out var lvCfg)
                        ? lvCfg.IdNum
                        : (ctx.Assets.Extracted.LevelBasicInfos.TryGetValue(levelId, out var lvInfo)
                            ? lvInfo.IdNum
                            : 0);
                    if (sceneId <= 0)
                        continue;

                    var (bwMax, tpMax, btlMax) = ctx.Assets.ResolveLevelBandwidth(chapterId, levelId, domainDevLv);
                    var (bwCur, tpCur, btlCur) = ComputeSceneBandwidthUsage(ch, ctx.Assets, sceneId);
                    var sceneProto = new SCD_FACTORY_SYNC_SCENE
                    {
                        SceneId = sceneId,
                        Bandwidth = new SCD_FACTORY_SYNC_SCENE_BANDWIDTH
                        {
                            Current = bwCur,
                            Max = bwMax,
                            TravelPoleCurrent = tpCur,
                            TravelPoleMax = tpMax,
                            BattleCurrent = btlCur,
                            BattleMax = btlMax,
                            SpCurrent = 0,
                            SpMax = 0
                        }
                    };

                    AddSceneSettlements(sceneProto, ctx.Assets, levelId, isStory);
                    syncChapter.Scenes.Add(sceneProto);
                }
            }

            foreach (var node in ch.Nodes)
            {
                syncChapter.Nodes.Add(BuildFactoryNodeProto(node, !isStopped, ctx.Assets, ch, fac));
            }

            if (ch.Wires.Count == 0)
            {
                syncChapter.Maps.Add(new SCD_FACTORY_SYNC_MAP
                {
                    MapId = ctx.Assets.ResolveMapIdForChapter(chapterId)
                });
            }
            else
            {
                foreach (var wireGroup in ch.Wires.GroupBy(w => w.MapId))
                {
                    var mapProto = new SCD_FACTORY_SYNC_MAP { MapId = wireGroup.Key };
                    foreach (var wire in wireGroup)
                    {
                        mapProto.Wires.Add(new SCD_FACTORY_SYNC_MAP_WIRE
                        {
                            Index = wire.Index,
                            FromComId = wire.FromComId,
                            ToComId = wire.ToComId
                        });
                    }
                    syncChapter.Maps.Add(mapProto);
                }
            }

            foreach (var pin in ch.PinBoard.Values)
            {
                syncChapter.PinBoard.Cards.Add(new SCD_FACTORY_PIN_CARD
                {
                    Pos = pin.Pos,
                    StrId = pin.StrId,
                    NumId = pin.NumId
                });
            }

            foreach (var (qbType, list) in ch.Quickbars)
            {
                var qb = new SCD_FACTORY_SYNC_QUICKBAR { Type = qbType };
                qb.List.AddRange(list);
                syncChapter.Quickbars.Add(qb);
            }

            if (ch.PendingBatches is { Count: > 0 })
            {
                foreach (var pendingBatch in ch.PendingBatches
                             .Where(kv => kv.Key >= 0 && kv.Value is not null && kv.Value.SlotId >= 0)
                             .Select(kv => kv.Value)
                             .OrderBy(b => b.SlotId))
                {
                    syncChapter.PendingPlace.PendingPlaceInfo.Add(
                        FactoryHandlers.BuildPendingBatchProto(pendingBatch, !isStopped, ctx.Assets, ch, fac));
                }
            }

            await ctx.SendAsync(syncChapter, ct);

            await ctx.SendAsync(new SC_FACTORY_HS
            {
                Tms = nowMs,
                ChapterId = chapterId,
                Blackboard = new SCD_FACTORY_HS_BB
                {
                    Power = new SCD_FACTORY_HS_BB_POWER
                    {
                        PowerGenLastSec = powerGen,
                        PowerCostSum = powerCost,
                        PowerSaveMax = FactoryHandlers.PowerSaveMax,
                        PowerSaveCurrent = ch.PowerSaveCurrent,
                        IsStopByPower = isStopped,
                        BackupLastStartTs = ch.BackupLastStartTs
                    }
                }
            }, ct);
        }

        await ctx.SendAsync(FactoryAdvancedHandlers.BuildBluePrintMgrSync(ctx.Player), ct);
        await ctx.SendAsync(FactoryAdvancedHandlers.BuildScopeOptionSync(fac), ct);
    }

    private static void AddSceneSettlements(
        SCD_FACTORY_SYNC_SCENE sceneProto,
        AssetManager assets,
        string levelId,
        bool isStory)
    {
        if (string.IsNullOrEmpty(levelId))
            return;

        var levelKey = isStory ? "1" : "4";
        foreach (var stm in assets.Extracted.Settlements.Values)
        {
            if (!string.Equals(stm.DomainLevelId, levelId, StringComparison.Ordinal))
                continue;
            if (stm.SettlementLevelMap is not { Count: > 0 })
                continue;

            if (!stm.SettlementLevelMap.TryGetValue(levelKey, out var stmLv))
                stmLv = stm.SettlementLevelMap.Values.First();

            sceneProto.Settlements[stm.SettlementId] = new SCD_FACTORY_SYNC_SCENE_BANDWIDTH
            {
                Current = 0,
                Max = stmLv.Bandwidth,
                TravelPoleCurrent = 0,
                TravelPoleMax = stmLv.TravelPoleLimit,
                BattleCurrent = 0,
                BattleMax = stmLv.BattleBuildingLimit
            };
        }
    }

    public static (long PowerGen, long PowerCost, bool IsStopByPower) ComputeChapterPower(FactoryChapterState chapter)
    {
        long gen = 0;
        long cost = 0;
        foreach (var node in chapter.Nodes)
        {
            if (node.IsDeactive) continue;

            if (node.NodeType == 10)
            {
                if (node.BatteryBurn is { EnergyCurrent: > 0 })
                    gen += node.PowerGen > 0 ? node.PowerGen : 150L;
            }
            else
            {
                gen += node.PowerGen;
            }

            cost += node.PowerCost;
        }

        // Default base hub power if chapter has nodes or empty
        var isStopped = cost > gen && chapter.PowerSaveCurrent <= 0;
        if (chapter.Nodes.Count == 0)
            isStopped = true;
        return (gen, cost, isStopped);
    }

    public static uint ResolveChapterInventoryNodeId(FactoryChapterState chapter)
    {
        var mainHub = chapter.Nodes.FirstOrDefault(n =>
            n.NodeType == 3 || string.Equals(n.TemplateId, "sp_hub_1", StringComparison.Ordinal));
        if (mainHub is not null && mainHub.NodeId > 0)
            return mainHub.NodeId;

        var subHub = chapter.Nodes.FirstOrDefault(n =>
            n.NodeType is 22 or 55 ||
            string.Equals(n.TemplateId, "sp_sub_hub_1", StringComparison.Ordinal) ||
            string.Equals(n.TemplateId, "sp_hub_2", StringComparison.Ordinal));
        return subHub?.NodeId ?? 0u;
    }

    public static int ResolveHubSceneId(FactoryNodeRecord node, AssetManager? assets, string? chapterId = null)
    {
        if (assets is null)
            return 0;

        IEnumerable<FactoryChapterPanelsEntry> chapters =
            !string.IsNullOrWhiteSpace(chapterId) &&
            assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var singleChapter)
                ? [singleChapter]
                : assets.Extracted.FactoryChapterPanels.Values;

        // Priority 1: Current spatial position inside a scene's panels (or exact DefaultHub position)
        // on the matching map so moved sub-hubs track their destination scene's upgrade level.
        foreach (var cp in chapters)
        {
            if (cp.Levels is null)
                continue;

            foreach (var lvl in cp.Levels)
            {
                if (node.MapId != 0 && lvl.MapId != 0 && node.MapId != lvl.MapId && node.MapId != lvl.SceneId)
                    continue;

                if (lvl.Panels is { Count: > 0 } &&
                    lvl.Panels.Any(p =>
                        node.PosX >= p.X && node.PosX < p.X + p.L &&
                        node.PosZ >= p.Z && node.PosZ < p.Z + p.W))
                {
                    return lvl.SceneId;
                }

                if (lvl.DefaultHub is { } defHub &&
                    defHub.X == node.PosX &&
                    defHub.Z == node.PosZ)
                {
                    return lvl.SceneId;
                }
            }
        }

        // Priority 2: Explicit MapId matching a unique SceneId that owns panels (and is distinct from chapter MapId).
        if (node.MapId > 0)
        {
            foreach (var cp in chapters)
            {
                if (cp.Levels is null)
                    continue;

                foreach (var lvl in cp.Levels)
                {
                    if (lvl.Panels is { Count: > 0 } &&
                        lvl.SceneId == node.MapId &&
                        lvl.SceneId != lvl.MapId)
                    {
                        return lvl.SceneId;
                    }
                }
            }
        }

        // Priority 3: Fallback to static InstKey when position is outside all panel rects.
        if (!string.IsNullOrEmpty(node.InstKey))
        {
            foreach (var cp in chapters)
            {
                if (cp.Levels is null)
                    continue;

                foreach (var lvl in cp.Levels)
                {
                    if (lvl.DefaultHub is { } defHub &&
                        string.Equals(defHub.InstKey, node.InstKey, StringComparison.Ordinal))
                    {
                        return lvl.SceneId;
                    }

                    if (!string.IsNullOrEmpty(lvl.LevelId) &&
                        node.InstKey.StartsWith(lvl.LevelId + "_", StringComparison.Ordinal))
                    {
                        return lvl.SceneId;
                    }
                }
            }
        }

        return 0;
    }

    public static int ResolveNodeSceneId(FactoryNodeRecord node, AssetManager? assets, string? chapterId = null)
    {
        if (assets is null)
            return 0;

        var hubOrPanelScene = ResolveHubSceneId(node, assets, chapterId);
        if (hubOrPanelScene > 0)
            return hubOrPanelScene;

        var resolvedChapter = !string.IsNullOrWhiteSpace(chapterId)
            ? chapterId
            : (node.MapId > 0 && assets.TryResolveChapterForMapId(node.MapId, out var chFromMap) ? chFromMap : null);

        if (string.IsNullOrWhiteSpace(resolvedChapter) ||
            !assets.Extracted.FactoryChapterPanels.TryGetValue(resolvedChapter, out var cp) ||
            cp.Levels is not { Count: > 0 })
        {
            return 0;
        }

        // Match explicit SceneId when distinct from chapter MapId.
        if (node.MapId > 0)
        {
            var directScene = cp.Levels.FirstOrDefault(l => l.SceneId == node.MapId && l.SceneId != l.MapId);
            if (directScene is not null)
                return directScene.SceneId;
        }

        // Match open-world nodes (e.g. travel poles, turrets, miners) to their scene using spatial bounds.
        var bestSceneId = 0;
        long bestDistSq = long.MaxValue;
        long bestCenterDistSq = long.MaxValue;

        foreach (var lvl in cp.Levels)
        {
            if (lvl.SceneId <= 0 ||
                !assets.FactorySceneSpatialBounds.TryGetValue((resolvedChapter, lvl.SceneId), out var b))
            {
                continue;
            }

            long dx = node.PosX < b.MinX ? b.MinX - node.PosX : (node.PosX > b.MaxX ? node.PosX - b.MaxX : 0);
            long dz = node.PosZ < b.MinZ ? b.MinZ - node.PosZ : (node.PosZ > b.MaxZ ? node.PosZ - b.MaxZ : 0);
            var distSq = dx * dx + dz * dz;
            var dcx2 = 2L * node.PosX - (b.MinX + b.MaxX);
            var dcz2 = 2L * node.PosZ - (b.MinZ + b.MaxZ);
            var centerDistSq = dcx2 * dcx2 + dcz2 * dcz2;

            if (distSq < bestDistSq ||
                (distSq == bestDistSq && centerDistSq < bestCenterDistSq) ||
                (distSq == bestDistSq && centerDistSq == bestCenterDistSq && lvl.SceneId < bestSceneId))
            {
                bestDistSq = distSq;
                bestCenterDistSq = centerDistSq;
                bestSceneId = lvl.SceneId;
            }
        }

        return bestSceneId;
    }

    public static (int Current, int TravelPoleCurrent, int BattleCurrent) ComputeSceneBandwidthUsage(
        FactoryChapterState chapter,
        AssetManager? assets,
        int sceneId)
    {
        if (assets is null || sceneId <= 0 || chapter.Nodes.Count == 0)
            return (0, 0, 0);

        var current = 0;
        var travelPoles = 0;
        var battleBuildings = 0;

        foreach (var node in chapter.Nodes)
        {
            if (ResolveNodeSceneId(node, assets, chapter.ChapterId) != sceneId)
                continue;

            FactoryBuildingEntry? bld = null;
            if (!string.IsNullOrWhiteSpace(node.TemplateId))
                assets.Extracted.FactoryBuildings.TryGetValue(node.TemplateId, out bld);

            if (bld is not null && bld.Bandwidth > 0)
                current += bld.Bandwidth;

            var isTravelPole = bld is not null
                ? bld.Type == 16 && (bld.Bandwidth > 0 || bld.CanDelete)
                : node.NodeType == 15;
            if (isTravelPole)
                travelPoles++;

            var isBattle = bld is not null
                ? bld.Type == 21 && (bld.Bandwidth > 0 || bld.CanDelete)
                : node.NodeType is 14 or 21;
            if (isBattle)
                battleBuildings++;
        }

        return (current, travelPoles, battleBuildings);
    }

    private static int ResolveHubPanelLevel(
        FactoryNodeRecord node,
        AssetManager? assets,
        FactoryChapterState? chapter)
    {
        if (chapter is null)
            return 1;

        var sceneId = ResolveHubSceneId(node, assets, chapter.ChapterId);
        if (sceneId > 0 &&
            chapter.ScenePanelLevels.TryGetValue(sceneId, out var savedLv) &&
            savedLv > 0)
        {
            return Math.Clamp(savedLv, 1, 3);
        }

        return 1;
    }

    public static SCD_FAC_NODE BuildFactoryNodeProto(
        FactoryNodeRecord node,
        bool inPower,
        AssetManager? assets = null,
        FactoryChapterState? chapter = null,
        PlayerFactoryData? factoryData = null)
    {
        var isHub = node.NodeType is 3 or 22 or 55;
        var isPresetBus = FactoryHandlers.IsPresetBusNode(node, assets);
        var effectiveNodeType = isPresetBus ? 2 : node.NodeType;
        var dirX = node.DirX;
        var dirY = node.DirY;
        var dirZ = node.DirZ;
        if (!isPresetBus && dirX == 0 && dirY == 0 && dirZ == 0)
            dirZ = 1;

        var effectiveMapId = node.MapId;
        if (isPresetBus && assets is not null)
        {
            var resolvedChapterMapId = 0;
            if (!string.IsNullOrWhiteSpace(chapter?.ChapterId))
            {
                resolvedChapterMapId = assets.ResolveMapIdForChapter(chapter.ChapterId);
            }
            else if (!string.IsNullOrWhiteSpace(node.InstKey) &&
                     assets.TryGetBusStructure(node.InstKey, out var busCfg) &&
                     busCfg is not null)
            {
                resolvedChapterMapId = assets.ResolveChapterMapIdForBusStructure(busCfg);
            }
            else if (effectiveMapId > 0 &&
                     assets.TryResolveChapterForMapId(effectiveMapId, out var chFromMap) &&
                     !string.IsNullOrWhiteSpace(chFromMap))
            {
                resolvedChapterMapId = assets.ResolveMapIdForChapter(chFromMap);
            }

            if (resolvedChapterMapId > 0)
            {
                effectiveMapId = resolvedChapterMapId;
                node.MapId = resolvedChapterMapId;
            }
        }

        var transform = new SCD_FAC_TRANSFORM
        {
            MapId = effectiveMapId,
            Position = new SCD_VEC3_INT { X = node.PosX, Y = node.PosY, Z = node.PosZ },
            Direction = new SCD_VEC3_INT { X = dirX, Y = dirY, Z = dirZ }
        };

        if (node.ConveyorPoints is not { Count: > 0 })
        {
            var (width, height, depth) = assets is not null
                ? assets.ResolveFactoryBuildingDimensions(node.TemplateId, effectiveNodeType)
                : (AssetManager.TryResolvePresetBusTemplateDimensions(node.TemplateId, out var presetBusDims)
                    ? presetBusDims
                    : (isHub || node.TemplateId is "sp_hub_1" or "sp_sub_hub_1" or "sp_hub_2"
                        ? (9, 9, 9)
                        : (effectiveNodeType is 4 or 36 or 50 ? (3, 3, 3) : (1, 1, 1))));

            var normRotY = ((dirY % 360) + 360) % 360;
            var rotated90 = (Math.Abs(dirX) == 1 && dirZ == 0) || (normRotY is 90 or 270);
            var spanX = Math.Max(1, rotated90 ? depth : width);
            var spanY = Math.Max(1, height);
            var spanZ = Math.Max(1, rotated90 ? width : depth);

            transform.Mesh = new SCD_FAC_MESH
            {
                MeshType = 0,
                Points =
                {
                    new SCD_VEC3_INT { X = node.PosX, Y = node.PosY, Z = node.PosZ },
                    new SCD_VEC3_INT
                    {
                        X = node.PosX + spanX - 1,
                        Y = node.PosY + spanY - 1,
                        Z = node.PosZ + spanZ - 1
                    }
                }
            };
        }

        var isInteractiveWrapper = assets is not null
            ? assets.TryResolveFactoryInteractiveTemplate(node.TemplateId, out _)
            : AssetManager.TryResolveKnownFactoryInteractiveWrapper(node.TemplateId, out _);
        if (isInteractiveWrapper)
        {
            if (factoryData is not null)
            {
                _ = DefaultPlayerFactory.EnsureFactoryNodeInteractiveIdentity(
                    factoryData,
                    chapter?.ChapterId,
                    node,
                    assets);
            }
            else if (!AssetManager.IsValidBit62InteractiveObjectId(node.InteractiveObjectId))
            {
                node.InteractiveObjectId = AssetManager.FactoryInteractiveEntityIdBase |
                                           Math.Max(1UL, node.NodeId > 0 ? node.NodeId : 1UL);
            }
        }

        var proto = new SCD_FAC_NODE
        {
            NodeId = node.NodeId,
            NodeType = effectiveNodeType,
            TemplateId = node.TemplateId,
            InstKey = node.InstKey ?? "",
            IsDeactive = node.IsDeactive,
            Transform = transform,
            InteractiveObject = isInteractiveWrapper && AssetManager.IsValidBit62InteractiveObjectId(node.InteractiveObjectId)
                ? new SCD_FAC_INTERACTIVE_OBJECT { ObjectId = node.InteractiveObjectId }
                : null,
            Power = isHub
                ? new SCD_FAC_NODE_POWER
                {
                    InPower = !node.IsDeactive,
                    NeedInPower = true,
                    PowerCost = 0,
                    PowerCostShow = 0
                }
                : isPresetBus
                    ? new SCD_FAC_NODE_POWER
                    {
                        InPower = !node.IsDeactive,
                        NeedInPower = false,
                        PowerCost = 0,
                        PowerCostShow = 0
                    }
                    : new SCD_FAC_NODE_POWER
                    {
                        InPower = inPower && !node.IsDeactive,
                        PowerCost = node.PowerCost,
                        NeedInPower = node.PowerCost > 0,
                        PowerCostShow = node.PowerCost
                    }
        };

        if (isHub)
        {
            var nextCid = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;

            void AddCom(int pos, int comType, SCD_FAC_COM com)
            {
                com.ComponentId = nextCid++;
                com.ComponentType = comType;
                proto.ComponentPos[pos] = com.ComponentId;
                proto.Components.Add(com);
            }

            AddCom(6, 12, new SCD_FAC_COM { PortManager = new SCD_FAC_COM_PORT_MANAGER() });
            AddCom(7, 12, new SCD_FAC_COM { PortManager = new SCD_FAC_COM_PORT_MANAGER() });
            AddCom(22, 17, new SCD_FAC_COM { PowerPole = new SCD_FAC_COM_POWER_POLE() });
            AddCom(23, 18, new SCD_FAC_COM { PowerSave = new SCD_FAC_COM_POWER_SAVE { PowerSave = FactoryHandlers.PowerSaveMax } });
            AddCom(27, 22, new SCD_FAC_COM { StablePower = new SCD_FAC_COM_STABLE_POWER { PowerGenPerSec = node.PowerGen } });

            if (node.NodeType == 3)
            {
                AddCom(30, 15, new SCD_FAC_COM());
            }
            else if (node.NodeType == 22)
            {
                var hubLevel = ResolveHubPanelLevel(node, assets, chapter);
                AddCom(33, 27, new SCD_FAC_COM { SubHub = new SCD_FAC_COM_SUB_HUB { Level = hubLevel } });
            }

            for (var s = 0; s < 6; s++)
            {
                AddCom(61 + s, 6, new SCD_FAC_COM { Selector = new SCD_FAC_COM_SELECTOR { SelectedItemId = "" } });
            }

            if (node.CacheItems.Count > 0)
            {
                var cache = new SCD_FAC_COM_CACHE { Size = 50 };
                foreach (var (itemId, count) in node.CacheItems)
                {
                    if (count > 0)
                        cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
                }
                AddCom(14, 5, new SCD_FAC_COM { Cache = cache });
            }

            FactoryAdvancedHandlers.AttachSoilComponentIfNeeded(proto, node);
            FactoryHandlers.AttachExtraNodeComponents(proto, node, assets, !node.IsDeactive, factoryData);
            return proto;
        }

        FactoryHandlers.SyncNodeSlotCaches(node, assets);
        var baseComId = node.PrimaryComponentId > 0 ? node.PrimaryComponentId : 100u;
        var activeInPower = inPower && !node.IsDeactive;

        if (isPresetBus)
        {
            proto.ComponentPos[12] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 3
            });
        }
        else if (node.NodeType == 4)
        {
            var collector = new SCD_FAC_COM_COLLECTOR();
            var miningId = ResolveAdvertisedMinerItemId(node, assets, isGasCollector: false);
            if (!string.IsNullOrWhiteSpace(miningId))
                collector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });

            proto.ComponentPos[16] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 7,
                Collector = collector
            });

            var cacheOut = FactoryHandlers.BuildSolidSlotCacheProto(node, 51, includeFallbackNonFluid: true);
            var cacheOutId = baseComId + 1u;
            proto.ComponentPos[51] = cacheOutId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = cacheOutId,
                ComponentType = 5,
                Cache = cacheOut
            });
        }
        else if (node.NodeType == 36)
        {
            var waterCollector = new SCD_FAC_COM_WATER_COLLECTOR
            {
                InProduce = activeInPower && FactoryHandlers.GetNodeItemCount(node, "item_liquid_water") > 0
            };
            var miningId = ResolveAdvertisedMinerItemId(node, assets, isGasCollector: false);
            if (!string.IsNullOrWhiteSpace(miningId))
                waterCollector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });

            proto.ComponentPos[106] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 39,
                WaterCollector = waterCollector
            });

            var fluidInComId = baseComId + 1u;
            proto.ComponentPos[46] = fluidInComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = fluidInComId,
                ComponentType = 32,
                FluidContainer = FactoryHandlers.BuildFluidSlotContainerProto(node, 46, preferredFluidId: "item_liquid_water")
            });

            var cacheOutComId = baseComId + 2u;
            proto.ComponentPos[51] = cacheOutComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = cacheOutComId,
                ComponentType = 5,
                Cache = FactoryHandlers.BuildSolidSlotCacheProto(node, 51, includeFallbackNonFluid: true)
            });
        }
        else if (node.NodeType == 50)
        {
            var gasCollector = new SCD_FAC_COM_GAS_COLLECTOR
            {
                CurrentProgress = FactoryHandlers.FormatGasCollectorProgress(0L)
            };
            var miningId = ResolveAdvertisedMinerItemId(node, assets, isGasCollector: true);
            if (!string.IsNullOrWhiteSpace(miningId))
                gasCollector.ItemsRound.Add(new SCD_FACTORY_SYNC_ITEM { Id = miningId, Count = 1 });

            proto.ComponentPos[107] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 54,
                GasCollector = gasCollector
            });

            var cacheOutComId = baseComId + 1u;
            proto.ComponentPos[51] = cacheOutComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = cacheOutComId,
                ComponentType = 5,
                Cache = FactoryHandlers.BuildAllItemsSlotCacheProto(node, 51)
            });
        }
        else if (FactoryHandlers.IsProducerMachineNode(node, assets))
        {
            FactoryHandlers.AttachProducerNodeComponents(proto, node, activeInPower, assets, factoryData);
        }
        else if (node.NodeType is 11 or 23)
        {
            proto.ComponentPos[22] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 17,
                PowerPole = new SCD_FAC_COM_POWER_POLE()
            });
        }
        else if (!string.IsNullOrEmpty(node.SelectedItemId) && node.NodeType != 8)
        {
            proto.ComponentPos[15] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 6,
                Selector = new SCD_FAC_COM_SELECTOR
                {
                    SelectedItemId = node.SelectedItemId
                }
            });
        }
        else if (node.NodeType == 10)
        {
            var burnGen = node.BatteryBurn is { EnergyCurrent: > 0 }
                ? (node.PowerGen > 0 ? node.PowerGen : 150L)
                : 0L;
            proto.ComponentPos[21] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 16,
                BurnPower = new SCD_FAC_COM_BURN_POWER
                {
                    CurrentBurnItemId = node.BatteryBurn?.BurnItemId ?? "",
                    PowerGenPerSec = burnGen
                }
            });
        }
        else if (node.PowerGen > 0)
        {
            proto.ComponentPos[27] = baseComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = baseComId,
                ComponentType = 22,
                StablePower = new SCD_FAC_COM_STABLE_POWER
                {
                    PowerGenPerSec = node.PowerGen
                }
            });
        }

        if (FactoryHandlers.ShouldMountGenericCachePos14(node, assets) && node.CacheItems.Count > 0)
        {
            var cache = new SCD_FAC_COM_CACHE { Size = 50 };
            foreach (var (itemId, count) in node.CacheItems)
            {
                if (count > 0)
                    cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
            }
            var cacheComId = baseComId + 1u;
            proto.ComponentPos[14] = cacheComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = cacheComId,
                ComponentType = 5,
                Cache = cache
            });
        }

        FactoryAdvancedHandlers.AttachSoilComponentIfNeeded(proto, node);
        FactoryHandlers.AttachExtraNodeComponents(proto, node, assets, activeInPower, factoryData);
        return proto;
    }

    internal static string? ResolveAdvertisedMinerItemId(
        FactoryNodeRecord node,
        AssetManager? assets,
        bool isGasCollector)
    {
        var miningId = node.MiningItemId;
        if (string.IsNullOrWhiteSpace(miningId))
            return null;

        if (isGasCollector)
            return miningId.StartsWith("item_gas_", StringComparison.Ordinal) ? miningId : null;

        if (assets is not null &&
            !string.IsNullOrWhiteSpace(node.TemplateId) &&
            assets.FactoryMiners.TryGetValue(node.TemplateId, out var minerCfg) &&
            minerCfg.Mineable is { Count: > 0 } &&
            !minerCfg.Mineable.Any(m => string.Equals(m.MiningItemId, miningId, StringComparison.Ordinal)))
        {
            return null;
        }

        return miningId;
    }

    public static async Task SyncAdventureAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var adv = ctx.Player.Adventure;
        var isStory = string.Equals(ctx.Player.Preset, "story", StringComparison.OrdinalIgnoreCase);

        await ctx.SendAsync(new SC_ADVENTURE_SYNC_ALL
        {
            Level = adv.Level,
            Exp = adv.Exp,
            WorldLevel = adv.WorldLevel,
            UnlockWorldLevel = adv.UnlockWorldLevel,
            LastSetWorldLevelTs = adv.LastSetWorldLevelTs
        }, ct);

        var bookMsg = new SC_ADVENTURE_BOOK_SYNC
        {
            AdventureBookStage = adv.AdventureBookStage > 0 ? adv.AdventureBookStage : 1
        };
        IEnumerable<int> groupTypes = ctx.Assets.Extracted.AdventureTaskGroups.Count > 0
            ? ctx.Assets.Extracted.AdventureTaskGroups.Values
                .Select(g => g.AdventureTaskGroupType)
                .Distinct()
                .OrderBy(g => g)
            : [0, 1, 2];
        foreach (var g in groupTypes)
        {
            bookMsg.Groups.Add(new ADVENTURE_BOOK_GROUP
            {
                GroupType = g,
                Unlocked = !isStory || g == 0
            });
        }
        WorldEnergySettlementAndProfileHandlers.PopulateAdventureBookSync(bookMsg, ctx.Player);
        await ctx.SendAsync(bookMsg, ct);

        await ctx.SendAsync(new SC_SYNC_STAMINA
        {
            CurStamina = adv.CurStamina,
            MaxStamina = adv.MaxStamina,
            NextRecoverTime = adv.NextRecoverTime,
            Delta = 0
        }, ct);
    }

    public static ValueTask SyncDoodadGroupsAsync(
        PlayerSessionContext ctx,
        CancellationToken ct,
        bool asModify = false)
    {
        var isStory = string.Equals(ctx.Player.Preset, "story", StringComparison.OrdinalIgnoreCase);
        var groupInfos = new List<DOODAD_GROUP_INFO>();

        foreach (var (subKey, entries) in ctx.Assets.Extracted.DoodadGroups)
        {
            if (!long.TryParse(subKey, out var subId) || entries is null)
                continue;

            var sceneNumId = (int)(subId / 100_000_000L);
            foreach (var entry in entries)
            {
                var sourceLevel = entry.UpgradeSource switch
                {
                    0 => (int)ctx.Player.DomainDevLevels.GetValueOrDefault(
                        ctx.Assets.ResolveDomainForLevel(sceneNumId), 1u),
                    1 => ctx.Player.Adventure.WorldLevel,
                    2 => isStory ? 1 : 4,
                    _ => 1
                };

                var gradeIdx = 0;
                if (entry.UpgradeSceneGrade is { Count: > 1 } grades)
                {
                    gradeIdx = 1;
                    for (var i = 1; i < grades.Count; i++)
                    {
                        if (sourceLevel >= grades[i])
                            gradeIdx = i;
                    }
                }

                var maxCount = entry.RefreshGroupUpperLimitLevel is { Count: > 0 } upperLimits &&
                               gradeIdx < upperLimits.Count &&
                               upperLimits[gradeIdx] > 0
                    ? upperLimits[gradeIdx]
                    : (entry.OuterId?.Count ?? 1);

                var nextRefreshCount = entry.RefreshGroupNumLevel is { Count: > 0 } numLevels &&
                                       gradeIdx < numLevels.Count &&
                                       numLevels[gradeIdx] > 0
                    ? numLevels[gradeIdx]
                    : 1;

                var curCount = maxCount;
                var info = new DOODAD_GROUP_INFO
                {
                    SceneNumId = sceneNumId,
                    GroupId = entry.DoodadGroupId,
                    NextRefreshTime = 0L,
                    NextRefreshCount = nextRefreshCount,
                    MaxCount = maxCount,
                    CurCount = curCount
                };

                if (entry.OuterId is { Count: > 0 } outerIds)
                {
                    for (var i = 0; i < outerIds.Count; i++)
                    {
                        var childId = outerIds[i];
                        info.ChildrenUnlock[childId] = i < maxCount;
                        info.ChildrenExist[childId] = i < curCount;
                    }
                }

                groupInfos.Add(info);
            }
        }

        if (asModify)
        {
            var modMsg = new SC_DOODAD_GROUP_MODIFY();
            modMsg.DoodadGroupInfoList.AddRange(groupInfos);
            return ctx.SendAsync(modMsg, ct);
        }

        var allMsg = new SC_SYNC_ALL_DOODAD_GROUP();
        allMsg.DoodadGroupInfoList.AddRange(groupInfos);
        return ctx.SendAsync(allMsg, ct);
    }

    public static async Task SyncWorldPoisAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var isStory = string.Equals(ctx.Player.Preset, "story", StringComparison.OrdinalIgnoreCase);

        await ctx.SendAsync(WorldPoiAndExplorationHandlers.BuildKiteStationSyncMessage(ctx.Player, ctx.Assets), ct);

        await ctx.SendAsync(WorldEnergySettlementAndProfileHandlers.BuildSettlementSyncMessage(ctx.Player, ctx.Assets), ct);

        await ctx.SendAsync(WorldPoiAndExplorationHandlers.BuildDomainDepotSyncMessage(ctx.Player, ctx.Assets), ct);

        await ctx.SendAsync(WorldPoiAndExplorationHandlers.BuildRecycleBinSyncMessage(ctx.Player, ctx.Assets), ct);

        var roleSceneMsg = new SC_SYNC_ALL_ROLE_SCENE();
        foreach (var (sceneId, areas) in ctx.Assets.GetAllMainWorldSceneAreas())
        {
            var areaInfo = new AREA_UNLOCK_INFO { SceneId = sceneId };
            areaInfo.UnlockAreaId.AddRange(areas);
            roleSceneMsg.UnlockAreaInfo.Add(areaInfo);
        }
        await ctx.SendAsync(roleSceneMsg, ct);

        await ctx.SendAsync(WorldPoiAndExplorationHandlers.BuildMapMarkSyncMessage(ctx.Player, ctx.Assets), ct);

        if (!isStory)
        {
            await ctx.SendAsync(RanchRaidGamblingAndActivityHandlers.BuildGamblingBattleSync(ctx.Player), ct);
            await ctx.SendAsync(RanchRaidGamblingAndActivityHandlers.BuildShootingRangeSync(ctx.Player), ct);
        }
    }

    public static async Task SyncFullProgressionAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        await SyncBaseDataAsync(ctx, ct);
        await SyncGameVarsAsync(ctx, ct);
        await SyncUnlockAsync(ctx, ct);
        await SyncBitsetAsync(ctx, ct);
        await SyncAdventureAsync(ctx, ct);
        await SyncDomainDevAsync(ctx, ct);
        await SyncFactoryAsync(ctx, ct);
        await SyncDoodadGroupsAsync(ctx, ct, asModify: true);
        await SyncWorldPoisAsync(ctx, ct);
        await SyncMissionsAsync(ctx, ct);
    }

    private static async Task SyncStubsAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        await SyncAdventureAsync(ctx, ct);
        await ctx.SendAsync(ProfileSnsWikiAndSystemHandlers.BuildMiniGameSync(ctx.Player), ct);
        await ctx.SendAsync(MailRedDotAndBpHandlers.BuildMailSyncMessage(ctx.Player), ct);
        await ctx.SendAsync(new SC_GLOBAL_EFFECT_SYNC_ALL(), ct);
        await SyncDoodadGroupsAsync(ctx, ct, asModify: false);
        await SyncWorldPoisAsync(ctx, ct);
        await ctx.SendAsync(ProfileSnsWikiAndSystemHandlers.BuildWikiSync(ctx.Player), ct);
        await ctx.SendAsync(ProfileSnsWikiAndSystemHandlers.BuildStatSync(ctx.Player), ct);
        await ctx.SendAsync(MailRedDotAndBpHandlers.BuildBpSyncMessage(ctx.Player, ctx.Assets), ct);
        await ctx.SendAsync(WorldEnergySettlementAndProfileHandlers.BuildAchieveSyncMessage(ctx.Player), ct);
        var activitySync = WorldEnergySettlementAndProfileHandlers.BuildActivitySyncMessage(ctx.Player, ctx.Assets);
        RanchRaidGamblingAndActivityHandlers.AppendActivitySyncInfos(activitySync, ctx.Player, ctx.Assets);
        await ctx.SendAsync(activitySync, ct);
        await ctx.SendAsync(ProfileSnsWikiAndSystemHandlers.BuildMonthlyCardSync(ctx.Player), ct);
        await ctx.SendAsync(RanchRaidGamblingAndActivityHandlers.BuildRanchSync(ctx.Player), ct);
        await ctx.SendAsync(RanchRaidGamblingAndActivityHandlers.BuildWeekRaidSync(ctx.Player), ct);
        await ctx.SendAsync(InnManagementHandlers.BuildInnManagementSync(ctx.Player, ctx.Assets), ct);
    }

    public static ValueTask SyncShopAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_SHOP_SYNC
        {
            ShopGroupData = new SCD_SHOP_GROUP_DATA(),
            FrequencyLimitMgr = new SCD_SHOP_FREQUENCY_LIMIT_MGR()
        };

        foreach (var shop in ctx.Assets.Extracted.Shops.Values)
        {
            msg.Shops.Add(new SCD_SHOP
            {
                ShopId = shop.ShopId,
                ShopRefreshType = shop.ShopRefreshType
            });
        }

        var shopNowUtc = DateTimeOffset.UtcNow;
        foreach (var (goodsId, count) in ctx.Player.Shop.PurchasedCounts)
        {
            var effective = ctx.Assets.Extracted.ShopGoods.TryGetValue(goodsId, out var goodsCfg)
                ? ItemBagAndShopHandlers.GetEffectivePurchasedCount(ctx.Player.Shop, goodsCfg, shopNowUtc)
                : count;
            if (effective <= 0)
                continue;
            var lim = new SCD_SHOP_FREQUENCY_LIMIT { FrequencyLimitId = goodsId, Count = effective };
            msg.FrequencyLimits.Add(lim);
            msg.FrequencyLimitMgr.UseCount.Add(lim.Clone());
        }

        foreach (var (shopId, count) in ctx.Player.Shop.ManualRefreshCounts)
        {
            var lim = new SCD_SHOP_FREQUENCY_LIMIT { FrequencyLimitId = shopId, Count = count };
            msg.ManualRefreshLimits.Add(lim);
            msg.FrequencyLimitMgr.ManualRefreshLimits.Add(lim.Clone());
        }

        CharShopAndBagExtrasHandlers.PopulateShopGroupData(msg, ctx.Player, ctx.Assets);
        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SyncFriendPersonalDataAsync(PlayerSessionContext ctx, CancellationToken ct) =>
        ctx.SendAsync(ProfileSnsWikiAndSystemHandlers.BuildFriendPersonalDataSync(ctx.Player), ct);

    private async Task SyncSocialAndRoomGamesAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        await ctx.SendAsync(SocialAndFriendHandlers.BuildFriendListLoginNotify(ctx.Player), ct);
        await ctx.SendAsync(SocialAndFriendHandlers.BuildFriendRequestListLoginNotify(ctx.Player), ct);
        await ctx.SendAsync(await SocialAndFriendHandlers.BuildBlackListSyncAsync(ctx.Player, ctx.Store, _sessions, ctx.Assets, ct), ct);
        await ctx.SendAsync(MultiplayerRoomHandlers.BuildRoomGameSyncAll(ctx.Player), ct);
    }

    public static ValueTask SyncMissionsAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var mData = ctx.Player.Mission;
        var msg = new SC_SYNC_ALL_MISSION
        {
            TrackMissionId = mData.TrackMissionId,
            CurMainMissionId = mData.CurMainMissionId,
            DailyMissionId = mData.DailyMissionId,
            EarlyAcceptMissionChapters = mData.EarlyAcceptMissionChapters
        };

        foreach (var (id, rec) in mData.Missions)
        {
            msg.Missions[id] = new MISSION
            {
                MissionId = rec.MissionId,
                MissionState = rec.State,
                SucceedId = rec.SucceedId,
                AcceptTime = rec.AcceptTime,
                IsPasued = rec.IsPaused
            };
        }

        foreach (var (qid, q) in mData.ActiveQuests)
        {
            var qProto = new QUEST
            {
                QuestId = q.QuestId,
                QuestState = q.State,
                IsPasued = q.IsPaused
            };
            foreach (var obj in q.Objectives)
            {
                var objProto = new QUEST_OBJECTIVE
                {
                    ConditionId = obj.ConditionId,
                    IsComplete = obj.IsComplete,
                    DescriptionIndex = obj.DescriptionIndex
                };
                foreach (var (k, v) in obj.Values)
                    objProto.Values[k] = v;
                qProto.QuestObjectives.Add(objProto);
            }
            msg.CurQuests[qid] = qProto;
        }

        if (ctx.Player.ProfileExtras?.NewMissionTagsDone is { Count: > 0 } tags)
        {
            foreach (var entry in tags)
            {
                if (string.IsNullOrEmpty(entry))
                    continue;
                var sep = entry.IndexOf(':');
                if (sep >= 0)
                {
                    msg.NewMissionTags.Add(new NEW_MISSION_TAG
                    {
                        MissionId = entry[..sep],
                        QuestId = entry[(sep + 1)..]
                    });
                }
                else
                {
                    msg.NewMissionTags.Add(new NEW_MISSION_TAG
                    {
                        MissionId = entry
                    });
                }
            }
        }

        if (msg.CalculateSize() > MaxSafeFrameBodyBytes)
        {
            // Keep active missions and active quests intact; trim completed overflow missions if a save is bloated.
            var removableMissionIds = msg.Missions
                .Where(kv => kv.Value.MissionState != 2 && !string.Equals(kv.Key, mData.TrackMissionId, StringComparison.Ordinal))
                .Select(kv => kv.Key)
                .OrderByDescending(k => k, StringComparer.Ordinal)
                .ToList();
            foreach (var mid in removableMissionIds)
            {
                msg.Missions.Remove(mid);
                if (msg.CalculateSize() <= MaxSafeFrameBodyBytes)
                    break;
            }
            while (msg.NewMissionTags.Count > 0 && msg.CalculateSize() > MaxSafeFrameBodyBytes)
                msg.NewMissionTags.RemoveAt(msg.NewMissionTags.Count - 1);
        }

        return ctx.SendAsync(msg, ct);
    }

    private static async Task SyncDialogsAndGuidesAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var dlgMsg = new SC_SYNC_ALL_DIALOG();
        foreach (var dlg in ctx.Player.Mission.FinishedDialogs.Values)
        {
            var item = new DIALOG { DialogId = dlg.DialogId };
            item.OptionIds.AddRange(dlg.OptionIds);
            item.FinishNums.AddRange(dlg.FinishNums);
            dlgMsg.DialogList.Add(item);
            if (dlgMsg.CalculateSize() > MaxSafeFrameBodyBytes)
            {
                dlgMsg.DialogList.RemoveAt(dlgMsg.DialogList.Count - 1);
                break;
            }
        }
        await ctx.SendAsync(dlgMsg, ct);

        var guideMsg = new SC_SYNC_ALL_GUIDE();
        foreach (var gid in ctx.Player.Mission.CompletedGuides)
        {
            guideMsg.GuideGroupList.Add(new GUIDE_GROUP_INFO
            {
                GuideGroupId = gid,
                GuideState = 3
            });
            if (guideMsg.CalculateSize() > MaxSafeFrameBodyBytes)
            {
                guideMsg.GuideGroupList.RemoveAt(guideMsg.GuideGroupList.Count - 1);
                break;
            }
        }
        await ctx.SendAsync(guideMsg, ct);
    }

    private static async ValueTask SyncSpaceshipAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        SpaceshipHandlers.EnsureDailyGiftState(ctx.Player, ctx.Assets);
        await ctx.SendAsync(SpaceshipHandlers.BuildSyncMessage(ctx.Player, ctx.Assets), ct);
        await ctx.SendAsync(SpaceshipHandlers.BuildPresentCharInfoMessage(ctx.Player, ctx.Assets), ct);
    }

    public static ValueTask SyncBirthdayAsync(PlayerSessionContext ctx, CancellationToken ct) =>
        ctx.SendAsync(WorldEnergySettlementAndProfileHandlers.BuildBirthdaySyncMessage(ctx.Player), ct);

    public static ValueTask SyncWalletAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_SYNC_WALLET();
        foreach (var (id, amount) in ctx.Player.Wallet)
        {
            msg.MoneyList.Add(new MONEY_INFO { Id = id, Amount = amount });
        }
        return ctx.SendAsync(msg, ct);
    }

    public static ValueTask SyncGachaAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var gachaCfg = ctx.Assets.GachaConfig;
        if (!gachaCfg.Enabled)
            return ValueTask.CompletedTask;

        var charMgr = new SCD_GACHA_POOL_MGR();
        var weaponMgr = new SCD_GACHA_POOL_MGR();
        var seenCharCats = new HashSet<int>();
        var seenWeaponCats = new HashSet<int>();

        foreach (var pool in gachaCfg.Pools)
        {
            var isChar = pool.GachaType == 0;
            var mgr = isChar ? charMgr : weaponMgr;
            var seenCats = isChar ? seenCharCats : seenWeaponCats;

            mgr.GachaPoolInfos.Add(new SCD_GACHA_POOL_INFO
            {
                GachaPoolId = pool.Id,
                OpenTime = 0,
                CloseTime = 4102444800L,
                IsClosed = false,
                PublicCloseReason = 0
            });

            var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
            rec.Version = pool.Version;
            rec.VersionConfirmed = true;

            mgr.GachaPoolRoleDatas.Add(GachaHandlers.BuildPoolRoleData(pool, rec));

            var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
            if (seenCats.Add(cat.GachaPoolType))
            {
                mgr.GachaPoolCategoryRoleDatas.Add(new SCD_GACHA_POOL_CATEGORY_ROLE_DATA
                {
                    GachaPoolType = cat.GachaPoolType,
                    TotalPullCount = cat.TotalPullCount,
                    SoftGuaranteeProgress = cat.SoftGuaranteeProgress,
                    Star5SoftGuaranteeProgress = cat.Star5SoftGuaranteeProgress,
                    Star6GotCount = cat.Star6GotCount
                });
            }
        }

        return ctx.SendAsync(new SC_GACHA_SYNC
        {
            CharGachaPool = charMgr,
            WeaponGachaPool = weaponMgr
        }, ct);
    }
}
