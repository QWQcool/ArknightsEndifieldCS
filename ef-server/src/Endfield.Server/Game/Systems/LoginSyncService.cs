using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Executes the complete login synchronization sequence (M0 16 modules + M1 Shop/Wallet/Bag + M2 Missions/Dungeons/Factory).
/// </summary>
public sealed class LoginSyncService
{
    private readonly SceneService _sceneService;

    public LoginSyncService(SceneService sceneService)
    {
        _sceneService = sceneService;
    }

    public async Task SyncOnLoginAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        await SyncBaseDataAsync(ctx, ct);
        await SyncGameVarsAsync(ctx, ct);
        await SyncUnlockAsync(ctx, ct);
        await SyncItemBagScopesAsync(ctx, ct);
        await SyncCharBagAsync(ctx, ct);
        await SyncBitsetAsync(ctx, ct);
        await SyncDungeonAsync(ctx, ct);
        await SyncDomainDevAsync(ctx, ct);
        await SyncFactoryAsync(ctx, ct);
        await SyncStubsAsync(ctx, ct);
        await SyncShopAsync(ctx, ct);
        await SyncFriendPersonalDataAsync(ctx, ct);
        await SyncMissionsAsync(ctx, ct);
        await SyncDialogsAndGuidesAsync(ctx, ct);
        await SyncSpaceshipAsync(ctx, ct);
        await SyncWalletAsync(ctx, ct);
        await SyncGachaAsync(ctx, ct);
        await _sceneService.BeginChangeSceneAsync(ctx, ct);
    }

    public static ValueTask SyncBaseDataAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var b = ctx.Player.Base;
        return ctx.SendAsync(new SC_SYNC_BASE_DATA
        {
            Roleid = b.RoleId,
            RoleName = b.RoleName,
            Level = b.Level,
            Exp = b.Exp,
            Gender = (GENDER)b.Gender,
            ShortId = "1",
            CreateTs = b.CreateTs,
            CreateTsDisplay = b.CreateTsDisplay
        }, ct);
    }

    public static ValueTask SyncGameVarsAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_SYNC_ALL_GAME_VAR();
        foreach (var (k, v) in ctx.Player.GameVars.ServerVars)
            msg.ServerVars[k] = v;
        foreach (var (k, v) in ctx.Player.GameVars.ClientVars)
            msg.ClientVars[k] = v;
        return ctx.SendAsync(msg, ct);
    }

    public static ValueTask SyncUnlockAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_SYNC_ALL_UNLOCK();
        msg.UnlockSystems.AddRange(ctx.Player.UnlockedSystems);
        return ctx.SendAsync(msg, ct);
    }

    public static ValueTask SyncItemBagScopesAsync(PlayerSessionContext ctx, CancellationToken ct)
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
            Assistant = new SCD_ITEM_BAG_SCOPE_ASSISTANT(),
            ScopeName = 1,
            CurrentChapterId = ctx.Player.Factory.CurrentChapterId
        };

        var weaponDepot = new SCD_ITEM_DEPOT();
        foreach (var weapon in bagData.Weapons)
        {
            var owner = ctx.Player.CharBag.FindWithWeapon(weapon.InstId);
            weaponDepot.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, owner?.ObjId ?? 0UL));
        }
        msg.Depot[1] = weaponDepot;

        foreach (var (depotType, items) in bagData.StackableDepot)
        {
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

        return ctx.SendAsync(msg, ct);
    }

    public static ValueTask SyncCharBagAsync(PlayerSessionContext ctx, CancellationToken ct)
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
            msg.TeamInfo.Add(info);
        }

        foreach (var ch in bag.Chars)
        {
            var info = CharPacketBuilder.BuildCharInfo(ch, ctx.Assets, includeTalents: true);
            if (info is not null)
                msg.CharInfo.Add(info);
        }

        return ctx.SendAsync(msg, ct);
    }

    public static ValueTask SyncBitsetAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var maxType = Math.Max(
            DefaultPlayerFactory.BitsetTypeCount,
            ctx.Player.Bitset.Keys.DefaultIfEmpty(0).Max());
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
                    if (bit > maxBit)
                        maxBit = bit;
                }

                var wordCount = Math.Max(defaultWordCount, (maxBit >> 6) + 1);
                masks = new ulong[wordCount];
                foreach (var bit in bits)
                {
                    if (bit >= 0)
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
            gmSync.GameRecords.Add(new SCD_GAME_MECHANICS_RECORD
            {
                GameId = rec.DungeonId,
                LastEnterGameTs = rec.LastEnterTs,
                BestPassTime = rec.BestPassTime,
                IsPass = rec.IsPass,
                IsChallenged = rec.ClearCount > 0,
                IsActive = true,
                OnceRewardGot = rec.OnceRewardGot
            });
        }
        await ctx.SendAsync(gmSync, ct);
    }

    public static ValueTask SyncDomainDevAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_DOMAIN_DEVELOPMENT_SYSTEM_SYNC();
        foreach (var chapterId in ctx.Assets.Domains.Keys)
        {
            var level = ctx.Player.DomainDevLevels.TryGetValue(chapterId, out var lv) && lv > 0 ? lv : 1u;
            msg.Domains.Add(new DOMAIN_DEVELOPMENT
            {
                ChapterId = chapterId,
                DevDegree = new DOMAIN_DEVELOPMENT_DEGREE
                {
                    Level = level,
                    RewardedLevel = level
                }
            });
        }
        return ctx.SendAsync(msg, ct);
    }

    public static async Task SyncFactoryAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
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
            foreach (var (plantId, plant) in ctx.Assets.Extracted.FactorySewageTreatPlants)
            {
                var maxLv = plant.LevelList is { Count: > 0 }
                    ? plant.LevelList.Max(l => l.Level)
                    : 4;
                progressStatus.SewageTreatPlant[plantId] = new SCD_FACTORY_SEWAGE_TREAT_PLANT
                {
                    Level = Math.Max(4, maxLv)
                };
            }

            progressStatus.RiftMgr = new SCD_RIFT_MGR
            {
                EnableRiftFilling = true
            };

            progressStatus.WonderMgr = new SCD_WONDER_MGR
            {
                Stage = 4
            };

            if (ctx.Assets.Extracted.SkipChapterFactories.TryGetValue("skip_chapter_1", out var skipCfg) &&
                skipCfg.List is { Count: > 0 })
            {
                var skipChapter = new SCD_FACTORY_SKIP_CHAPTER();
                skipChapter.SkipUnlockBuildingIds.AddRange(skipCfg.List);
                progressStatus.SkipChapter = skipChapter;
            }
        }

        await ctx.SendAsync(new SC_FACTORY_SYNC
        {
            Stt = stt,
            FormulaMan = formulaMan,
            ProgressStatus = progressStatus
        }, ct);

        var scopeBookMark = new SCD_FACTORY_STATISTIC_BOOKMARK();
        var seenBookmarks = new HashSet<string>(StringComparer.Ordinal);
        var panelStore = new SCD_FACTORY_SYNC_PANEL_STORE();
        if (!isStory)
        {
            foreach (var goodId in ctx.Assets.Extracted.FactoryPanelStores.Keys)
            {
                panelStore.Goods.Add(new SCD_FACTORY_PANEL_STORE_GOOD
                {
                    Id = goodId,
                    State = 1
                });
            }
        }

        var scope = new SC_FACTORY_SYNC_SCOPE
        {
            ScopeName = 1,
            CurrentChapterId = fac.CurrentChapterId,
            TransportRoute = new SCD_FACTORY_SYNC_HUB_TRANSPORT_ROUTE_MANAGER(),
            BookMark = scopeBookMark,
            PanelStore = panelStore,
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
                PendingPlace = new SCD_FACTORY_SYNC_PENDING_PLACE()
            };

            if (ctx.Assets.Extracted.FactoryChapterPanels.TryGetValue(chapterId, out var chapterPanels) &&
                chapterPanels.Levels is { Count: > 0 })
            {
                foreach (var lvl in chapterPanels.Levels)
                {
                    var (bwMax, tpMax, btlMax) = ctx.Assets.ResolveLevelBandwidth(chapterId, lvl.LevelId, domainDevLv);
                    var sceneProto = new SCD_FACTORY_SYNC_SCENE
                    {
                        SceneId = lvl.SceneId,
                        Bandwidth = new SCD_FACTORY_SYNC_SCENE_BANDWIDTH
                        {
                            Current = 0,
                            Max = bwMax,
                            TravelPoleCurrent = 0,
                            TravelPoleMax = tpMax,
                            BattleCurrent = 0,
                            BattleMax = btlMax,
                            SpCurrent = 0,
                            SpMax = 0
                        }
                    };

                    if (lvl.Panels is { Count: > 0 })
                    {
                        var targetLv = ch.ScenePanelLevels.TryGetValue(lvl.SceneId, out var savedLv) && savedLv > 0
                            ? savedLv
                            : (isStory ? 1 : 3);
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
                    var sceneProto = new SCD_FACTORY_SYNC_SCENE
                    {
                        SceneId = sceneId,
                        Bandwidth = new SCD_FACTORY_SYNC_SCENE_BANDWIDTH
                        {
                            Current = 0,
                            Max = bwMax,
                            TravelPoleCurrent = 0,
                            TravelPoleMax = tpMax,
                            BattleCurrent = 0,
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
                syncChapter.Nodes.Add(BuildFactoryNodeProto(node, !isStopped));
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
            gen += node.PowerGen;
            cost += node.PowerCost;
        }

        // Default base hub power if chapter has nodes or empty
        var isStopped = cost > gen && chapter.PowerSaveCurrent <= 0;
        if (chapter.Nodes.Count == 0)
            isStopped = true;
        return (gen, cost, isStopped);
    }

    public static SCD_FAC_NODE BuildFactoryNodeProto(FactoryNodeRecord node, bool inPower)
    {
        var isHub = node.NodeType is 3 or 22 or 55;
        var proto = new SCD_FAC_NODE
        {
            NodeId = node.NodeId,
            NodeType = node.NodeType,
            TemplateId = node.TemplateId,
            InstKey = node.InstKey ?? "",
            IsDeactive = node.IsDeactive,
            Transform = new SCD_FAC_TRANSFORM
            {
                MapId = node.MapId,
                Position = new SCD_VEC3_INT { X = node.PosX, Y = node.PosY, Z = node.PosZ },
                Direction = new SCD_VEC3_INT { X = node.DirX, Y = node.DirY, Z = node.DirZ }
            },
            Power = isHub
                ? new SCD_FAC_NODE_POWER
                {
                    InPower = !node.IsDeactive,
                    NeedInPower = true,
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
                AddCom(33, 27, new SCD_FAC_COM { SubHub = new SCD_FAC_COM_SUB_HUB { Level = 1 } });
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

            return proto;
        }

        if (!string.IsNullOrEmpty(node.FormulaId) || !string.IsNullOrEmpty(node.ProducerMode))
        {
            proto.ComponentPos[17] = node.PrimaryComponentId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = node.PrimaryComponentId,
                ComponentType = 8,
                Producer = new SCD_FAC_COM_PRODUCER
                {
                    FormulaId = node.FormulaId,
                    LastFormulaId = node.FormulaId,
                    InProduce = inPower && !node.IsDeactive && !string.IsNullOrEmpty(node.FormulaId)
                }
            });
        }
        else if (!string.IsNullOrEmpty(node.SelectedItemId))
        {
            proto.ComponentPos[15] = node.PrimaryComponentId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = node.PrimaryComponentId,
                ComponentType = 6,
                Selector = new SCD_FAC_COM_SELECTOR
                {
                    SelectedItemId = node.SelectedItemId
                }
            });
        }
        else if (node.PowerGen > 0)
        {
            proto.ComponentPos[27] = node.PrimaryComponentId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = node.PrimaryComponentId,
                ComponentType = 22,
                StablePower = new SCD_FAC_COM_STABLE_POWER
                {
                    PowerGenPerSec = node.PowerGen
                }
            });
        }

        if (node.CacheItems.Count > 0)
        {
            var cache = new SCD_FAC_COM_CACHE { Size = 50 };
            foreach (var (itemId, count) in node.CacheItems)
            {
                if (count > 0)
                    cache.Items.Add(new SCD_FACTORY_SYNC_ITEM { Id = itemId, Count = count });
            }
            var cacheComId = node.PrimaryComponentId + 1;
            proto.ComponentPos[14] = cacheComId;
            proto.Components.Add(new SCD_FAC_COM
            {
                ComponentId = cacheComId,
                ComponentType = 5,
                Cache = cache
            });
        }

        return proto;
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
        var nowSec = PlayerSessionContext.ServerTimeSec();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var kiteMsg = new SC_KITE_STATION_SYNC_ALL();
        if (!isStory)
        {
            foreach (var kiteId in ctx.Assets.Extracted.KiteStationLevels.Keys)
            {
                kiteMsg.KiteStations[kiteId] = new SCD_KITE_STATION_DATA
                {
                    CurLevel = 4,
                    UnlockTms = nowMs
                };
            }
        }
        await ctx.SendAsync(kiteMsg, ct);

        var stmMsg = new SC_SETTLEMENT_SYNC_ALL { LastTickTime = nowSec };
        var stmLevel = isStory ? 1 : 4;
        foreach (var stmId in ctx.Assets.Extracted.Settlements.Keys)
        {
            stmMsg.Settlements.Add(new SETTLEMENT
            {
                SettlementId = stmId,
                Level = stmLevel,
                Exp = 0,
                UnlockTs = nowSec,
                RemainMoney = 999_999
            });
        }
        await ctx.SendAsync(stmMsg, ct);

        var depotMsg = new SC_DOMAIN_DEPOT_SYNC_ALL_INFO();
        if (!isStory)
        {
            foreach (var depotId in ctx.Assets.Extracted.DomainDepots.Keys)
            {
                depotMsg.DomainDepotInfoList.Add(new DOMAIN_DEPOT_INFO
                {
                    DomainDepotId = depotId,
                    Level = 4,
                    CanPackage = true
                });
            }
        }
        await ctx.SendAsync(depotMsg, ct);

        var binMsg = new SC_RECYCLE_BIN_SYSTEM_SYNC_ALL();
        var binLv = isStory ? 1 : 4;
        foreach (var binId in ctx.Assets.Extracted.RecycleBins.Keys)
        {
            binMsg.RecycleBins.Add(new RECYCLE_BIN
            {
                RecycleBinId = binId,
                Lv = binLv,
                LastCollectTime = 0
            });
        }
        await ctx.SendAsync(binMsg, ct);

        var roleSceneMsg = new SC_SYNC_ALL_ROLE_SCENE();
        foreach (var (sceneId, areas) in ctx.Assets.GetAllMainWorldSceneAreas())
        {
            var areaInfo = new AREA_UNLOCK_INFO { SceneId = sceneId };
            areaInfo.UnlockAreaId.AddRange(areas);
            roleSceneMsg.UnlockAreaInfo.Add(areaInfo);
        }
        await ctx.SendAsync(roleSceneMsg, ct);

        var mapMarkMsg = new SC_SCENE_MAP_MARK_SYNC
        {
            TrackPoint = new SCENE_TRACK_POINT()
        };
        var seenMarkIndices = new HashSet<int>();
        foreach (var mark in ctx.Assets.AllMapMarks)
        {
            if (mark.BasicData.DefaultVisible &&
                mark.BasicData.ServerMarkIndex >= 0 &&
                seenMarkIndices.Add(mark.BasicData.ServerMarkIndex))
            {
                mapMarkMsg.SceneStaticMapMarkList.Add(new SCENE_STATIC_MAP_MARK
                {
                    Index = mark.BasicData.ServerMarkIndex
                });
            }
        }
        await ctx.SendAsync(mapMarkMsg, ct);

        if (!isStory)
        {
            await ctx.SendAsync(new SC_GAMBLING_BATTLE_SYSTEM_SYNC
            {
                Level = 4,
                LastRefreshTs = nowSec,
                GameRecord = new GAMBLING_BATTLE_GAME_RECORD()
            }, ct);

            await ctx.SendAsync(new SC_SHOOTING_RANGE_SYNC_ALL
            {
                Level = 4
            }, ct);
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
        await ctx.SendAsync(new SC_SYNC_ALL_MINI_GAME(), ct);
        await ctx.SendAsync(new SC_SYNC_ALL_MAIL(), ct);
        await ctx.SendAsync(new SC_GLOBAL_EFFECT_SYNC_ALL(), ct);
        await SyncDoodadGroupsAsync(ctx, ct, asModify: false);
        await SyncWorldPoisAsync(ctx, ct);
        await ctx.SendAsync(new SC_SYNC_ALL_WIKI(), ct);
        await ctx.SendAsync(new SC_SYNC_ALL_STAT(), ct);
        await ctx.SendAsync(new SC_BP_SYNC_ALL
        {
            SeasonData = new SCD_BP_SEASON_DATA(),
            LevelData = new SCD_BP_LEVEL_DATA(),
            BpTrackMgr = new SCD_BP_TRACK_MGR(),
            BpTaskMgr = new SCD_BP_TASK_MGR()
        }, ct);
        await ctx.SendAsync(new SC_ACHIEVE_SYNC
        {
            AchieveDisplayInfo = new SCD_ACHIEVE_DISPLAY_INFO()
        }, ct);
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

        foreach (var (goodsId, count) in ctx.Player.Shop.PurchasedCounts)
        {
            var lim = new SCD_SHOP_FREQUENCY_LIMIT { FrequencyLimitId = goodsId, Count = count };
            msg.FrequencyLimits.Add(lim);
            msg.FrequencyLimitMgr.UseCount.Add(lim.Clone());
        }

        foreach (var (shopId, count) in ctx.Player.Shop.ManualRefreshCounts)
        {
            var lim = new SCD_SHOP_FREQUENCY_LIMIT { FrequencyLimitId = shopId, Count = count };
            msg.ManualRefreshLimits.Add(lim);
            msg.FrequencyLimitMgr.ManualRefreshLimits.Add(lim.Clone());
        }

        return ctx.SendAsync(msg, ct);
    }

    private static ValueTask SyncFriendPersonalDataAsync(PlayerSessionContext ctx, CancellationToken ct) =>
        ctx.SendAsync(new SC_FRIEND_PERSONAL_DATA_SYNC
        {
            Data = new FRIEND_PERSONAL_DATA
            {
                UserAvatarId = 7,
                UserAvatarFrameId = 3,
                BusinessCardTopicId = 11
            }
        }, ct);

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
        }
        await ctx.SendAsync(guideMsg, ct);
    }

    private static ValueTask SyncSpaceshipAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var msg = new SC_SPACESHIP_SYNC
        {
            AssistData = new SCD_SPACESHIP_ASSIST(),
            ExpeditionData = new SCD_SPACESHIP_EXPEDITION()
        };

        foreach (var ch in ctx.Player.CharBag.Chars)
        {
            if (!ctx.Assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId))
                continue;
            msg.Chars.Add(new SCD_SPACESHIP_CHAR
            {
                CharId = templateId,
                Favorability = 1500
            });
        }

        return ctx.SendAsync(msg, ct);
    }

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

            mgr.GachaPoolRoleDatas.Add(new SCD_GACHA_POOL_ROLE_DATA
            {
                GachaPoolId = pool.Id,
                IsClosed = false,
                PersonalCloseReason = 0,
                TotalPullCount = rec.TotalPullCount,
                HardGuaranteeProgress = rec.HardGuaranteeProgress,
                SoftGuaranteeProgress = rec.SoftGuaranteeProgress,
                Star5SoftGuaranteeProgress = rec.Star5SoftGuaranteeProgress,
                UpGotCount = rec.UpGotCount,
                TimestampToClose = 0,
                FreeTenPullCount = 0,
                ChoicePackCount = 0,
                Star6GotCount = rec.Star6GotCount,
                GachaPoolVersion = rec.Version,
                GachaPoolVersionConfirmed = rec.VersionConfirmed
            });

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
