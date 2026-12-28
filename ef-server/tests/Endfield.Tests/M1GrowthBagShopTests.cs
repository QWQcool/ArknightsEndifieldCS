using Endfield.Proto;
using Endfield.Server;
using Endfield.Server.Assets;
using Endfield.Server.Game.Systems;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Endfield.Tests;

public sealed class M1GrowthBagShopTests
{
    [Fact]
    public async Task CharacterGrowthFlow_LevelUpBreakTalentPotentialCgAndSkill_PersistsToSave()
    {
        var (confPort, gamePort) = ReserveDistinctPorts();
        var tempAssets = TestPaths.CreateTempDir("m1_char_assets");
        var storeDir = TestPaths.CreateTempDir("m1_char_store");
        const string uid = "m1char01";

        try
        {
            TestPaths.CopyDirectory(TestPaths.AssetsDir, tempAssets);

            // Switch unlock_all_chars=false so non-starter chars can be freshly added at Lv1 / Break 0 / Pot 0
            var gachaConfigPath = Path.Combine(tempAssets, "configs", "GachaConfig.json");
            var cfgText = await File.ReadAllTextAsync(gachaConfigPath);
            cfgText = cfgText.Replace("\"unlock_all_chars\": true", "\"unlock_all_chars\": false");
            await File.WriteAllTextAsync(gachaConfigPath, cfgText);

            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = tempAssets,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();
            Assert.False(assets.GachaConfig.UnlockAllChars);

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);

            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();
            Assert.Equal(4, charBag.CharInfo.Count);

            var ownedCharIds = charBag.CharInfo.Select(c => c.Templateid).ToHashSet(StringComparer.Ordinal);

            // Pick a real non-starter character that has both a BreakStage=1 char-break node and a BreakStage=1 talent node
            string? targetCharId = null;
            CharBreakCostData? breakNode1 = null;
            TalentNodeData? talentNode1 = null;

            foreach (var charId in assets.CharSkillMap.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (DefaultPlayerFactory.IsNonCanonicalEndmin(charId) || ownedCharIds.Contains(charId))
                    continue;
                if (!assets.CharGrowths.TryGetValue(charId, out var growth))
                    continue;

                var breakKeys = growth.CharBreakCostMap.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
                var b1 = growth.CharBreakCostMap
                    .FirstOrDefault(kv => kv.Value.NodeType == EndfieldConstants.TalentNodeCharBreak && kv.Value.BreakStage == 1)
                    ?.Value;
                var t1 = growth.TalentNodeMap
                    .Where(kv => !breakKeys.Contains(kv.Key))
                    .Select(kv => kv.Value)
                    .FirstOrDefault(v =>
                        (v.NodeType == EndfieldConstants.TalentNodeAttr && v.AttributeNodeInfo?.BreakStage == 1u) ||
                        (v.NodeType == EndfieldConstants.TalentNodePassiveSkill && v.PassiveSkillNodeInfo?.BreakStage == 1u) ||
                        (v.NodeType == EndfieldConstants.TalentNodeFactorySkill && v.FactorySkillNodeInfo?.BreakStage == 1u));

                if (b1 is not null && t1 is not null)
                {
                    targetCharId = charId;
                    breakNode1 = b1;
                    talentNode1 = t1;
                    break;
                }
            }

            Assert.NotNull(targetCharId);
            Assert.NotNull(breakNode1);
            Assert.NotNull(talentNode1);

            // 1. Add Lv1 character via GM `char add`
            await client.SendAsync(new CS_GM_COMMAND { Command = $"char add {targetCharId} 1 0" });
            var addChar = await client.ExpectAsync<SC_CHAR_BAG_ADD_CHAR>();
            var addGmResp = await client.ExpectAsync<SC_GM_COMMAND>();
            Assert.Contains("Added character", addGmResp.Result);
            Assert.Equal(targetCharId, addChar.Char.Templateid);
            Assert.Equal(1, addChar.Char.Level);
            Assert.Equal(0u, addChar.Char.PotentialLevel);

            var charObjId = addChar.Char.Objid;
            Assert.True(charObjId > 0);

            // 2. CS_CHAR_LEVEL_UP with a real ExpItemDataMap item
            Assert.True(assets.Extracted.CharExpItems.Count > 0, "Expected ExpItemDataMap to be loaded.");
            var expItem = assets.Extracted.CharExpItems
                .OrderByDescending(kv => kv.Value.ExpGain)
                .First();
            Assert.True(expItem.Value.ExpGain > 0);

            // Partial level-up (1 card)
            await client.SendAsync(new CS_CHAR_LEVEL_UP
            {
                CharObjId = charObjId,
                Items = { new ITEM_INFO { ResId = expItem.Key, ResCount = 1 } }
            });
            var lvExp1 = await client.ExpectAsync<SC_CHAR_SYNC_LEVEL_EXP>();
            var status1 = await client.ExpectAsync<SC_CHAR_SYNC_STATUS>();
            var lvResp1 = await client.ExpectAsync<SC_CHAR_LEVEL_UP>();
            Assert.Equal(charObjId, lvExp1.CharObjId);
            Assert.InRange(lvExp1.Level, 2, 20);
            Assert.Equal(charObjId, status1.Objid);
            Assert.True(status1.BattleInfo.Hp > 0);
            Assert.Equal(charObjId, lvResp1.CharObjId);

            // Level up to BreakStage 0 cap (Lv 20)
            if (lvExp1.Level < 20)
            {
                await client.SendAsync(new CS_CHAR_LEVEL_UP
                {
                    CharObjId = charObjId,
                    Items = { new ITEM_INFO { ResId = expItem.Key, ResCount = 10 } }
                });
                var lvExpCap = await client.ExpectAsync<SC_CHAR_SYNC_LEVEL_EXP>();
                await client.ExpectAsync<SC_CHAR_SYNC_STATUS>();
                var lvRespCap = await client.ExpectAsync<SC_CHAR_LEVEL_UP>();
                Assert.Equal(20, lvExpCap.Level);
                Assert.Equal(0, lvExpCap.Exp);
                Assert.Equal(charObjId, lvRespCap.CharObjId);
            }

            // Exceeding Lv 20 cap before breakthrough must return ErrCharLevelUpNeedBreak
            await client.SendAsync(new CS_CHAR_LEVEL_UP
            {
                CharObjId = charObjId,
                Items = { new ITEM_INFO { ResId = expItem.Key, ResCount = 1 } }
            });
            var needBreakErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrCharLevelUpNeedBreak, needBreakErr.ErrorCode);

            // 3. CS_CHAR_UNLOCK_TALENT_NODE (reject talent requiring break 1 first, then unlock break 1, then talent)
            await client.SendAsync(new CS_CHAR_UNLOCK_TALENT_NODE
            {
                CharObjId = charObjId,
                NodeId = talentNode1.NodeId
            });
            var lockedTalentErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrCharCanNotUnlockTalentNode, lockedTalentErr.ErrorCode);

            // Grant non-gold break materials so real material consumption is also exercised
            if (breakNode1.RequiredItem is not null)
            {
                foreach (var reqItem in breakNode1.RequiredItem)
                {
                    if (string.IsNullOrWhiteSpace(reqItem.Id) || reqItem.Count <= 0 || reqItem.Id == "item_gold")
                        continue;
                    await client.SendAsync(new CS_GM_COMMAND { Command = $"give {reqItem.Id} {reqItem.Count}" });
                    await client.ExpectAsync<SC_GM_COMMAND>();
                }
            }

            // Unlock BreakStage 1 node
            await client.SendAsync(new CS_CHAR_UNLOCK_TALENT_NODE
            {
                CharObjId = charObjId,
                NodeId = breakNode1.NodeId
            });
            var breakStatus = await client.ExpectAsync<SC_CHAR_SYNC_STATUS>();
            var breakResp = await client.ExpectAsync<SC_CHAR_UNLOCK_TALENT_NODE>();
            Assert.Equal(charObjId, breakStatus.Objid);
            Assert.Equal(charObjId, breakResp.CharObjId);
            Assert.Equal(breakNode1.NodeId, breakResp.NodeId);

            // Verify level cap increased beyond Lv 20
            await client.SendAsync(new CS_CHAR_LEVEL_UP
            {
                CharObjId = charObjId,
                Items = { new ITEM_INFO { ResId = expItem.Key, ResCount = 2 } }
            });
            var lvExpPostBreak = await client.ExpectAsync<SC_CHAR_SYNC_LEVEL_EXP>();
            await client.ExpectAsync<SC_CHAR_SYNC_STATUS>();
            await client.ExpectAsync<SC_CHAR_LEVEL_UP>();
            Assert.True(lvExpPostBreak.Level > 20, $"Expected level > 20 after break 1, got {lvExpPostBreak.Level}.");

            // Unlock regular talent node (now eligible at BreakStage 1)
            await client.SendAsync(new CS_CHAR_UNLOCK_TALENT_NODE
            {
                CharObjId = charObjId,
                NodeId = talentNode1.NodeId
            });
            var talentResp = await client.ExpectAsync<SC_CHAR_UNLOCK_TALENT_NODE>();
            Assert.Equal(charObjId, talentResp.CharObjId);
            Assert.Equal(talentNode1.NodeId, talentResp.NodeId);

            // Duplicate talent node unlock rejected
            await client.SendAsync(new CS_CHAR_UNLOCK_TALENT_NODE
            {
                CharObjId = charObjId,
                NodeId = talentNode1.NodeId
            });
            var dupTalentErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrCharCanNotUnlockTalentNode, dupTalentErr.ErrorCode);

            // 4. CS_CHAR_POTENTIAL_UNLOCK & CS_CHAR_SET_POTENTIAL_CG
            // Skipping potential 1 -> 2 rejected
            await client.SendAsync(new CS_CHAR_POTENTIAL_UNLOCK { CharObjId = charObjId, Level = 2 });
            var badPotErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrCharPotentialLevelInvalid, badPotErr.ErrorCode);

            await client.SendAsync(new CS_CHAR_POTENTIAL_UNLOCK { CharObjId = charObjId, Level = 1 });
            var potResp = await client.ExpectAsync<SC_CHAR_POTENTIAL_UNLOCK>();
            Assert.Equal(charObjId, potResp.CharObjId);
            Assert.Equal(1u, potResp.Level);
            Assert.True(potResp.UnlockTs > 0);

            // Setting CG for un-unlocked potential 2 rejected
            await client.SendAsync(new CS_CHAR_SET_POTENTIAL_CG
            {
                CharObjId = charObjId,
                PotentialLevel = 2,
                CgId = "cg_locked_pot2"
            });
            var badCgErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrCharPotentialLevelInvalid, badCgErr.ErrorCode);

            const string potCgId = "cg_endfield_pot1_verified";
            await client.SendAsync(new CS_CHAR_SET_POTENTIAL_CG
            {
                CharObjId = charObjId,
                PotentialLevel = 1,
                CgId = potCgId
            });
            var cgResp = await client.ExpectAsync<SC_CHAR_SET_POTENTIAL_CG>();
            Assert.Equal(charObjId, cgResp.CharObjId);
            Assert.Equal(1, cgResp.PotentialLevel);
            Assert.Equal(potCgId, cgResp.CgId);

            // 5. CS_CHAR_SKILL_LEVEL_UP (Lv 1 -> 2 -> 3; breakStage=1 => skillMaxLevel=6)
            var skillId = assets.CharSkillMap[targetCharId].NormalSkill;
            await client.SendAsync(new CS_CHAR_SKILL_LEVEL_UP
            {
                CharObjId = charObjId,
                SkillId = skillId
            });
            var skillGold1 = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var skillResp1 = await client.ExpectAsync<SC_CHAR_SKILL_LEVEL_UP>();
            Assert.Equal("item_gold", skillGold1.Id);
            Assert.Equal(-1000L, skillGold1.OpAmount);
            Assert.Equal(charObjId, skillResp1.CharObjId);
            Assert.Equal(skillId, skillResp1.LevelInfo.SkillId);
            Assert.Equal(2, skillResp1.LevelInfo.SkillLevel);
            Assert.Equal(6, skillResp1.LevelInfo.SkillMaxLevel);

            await client.SendAsync(new CS_CHAR_SKILL_LEVEL_UP
            {
                CharObjId = charObjId,
                SkillId = skillId
            });
            var skillGold2 = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var skillResp2 = await client.ExpectAsync<SC_CHAR_SKILL_LEVEL_UP>();
            Assert.Equal(-2000L, skillGold2.OpAmount);
            Assert.Equal(3, skillResp2.LevelInfo.SkillLevel);

            // Flush and verify persisted save on disk
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 1001 });
            await client.ExpectAsync<SC_FLUSH_SYNC>();

            var savePath = Path.Combine(storeDir, "players", $"{uid}.json");
            Assert.True(File.Exists(savePath), $"Expected persisted save at {savePath}");

            var saved = await store.LoadOrCreateAsync(uid, assets);
            var savedChar = saved.CharBag.FindByObjId(charObjId);
            Assert.NotNull(savedChar);
            Assert.Equal(lvExpPostBreak.Level, savedChar!.Level);
            Assert.Equal(1u, savedChar.Talents.CharBreak);
            Assert.Equal(breakNode1.NodeId, savedChar.LatestBreakNode);
            Assert.Contains(breakNode1.NodeId, savedChar.UnlockedTalentNodes);
            Assert.Contains(talentNode1.NodeId, savedChar.UnlockedTalentNodes);
            Assert.Equal(1u, savedChar.PotentialLevel);
            Assert.Equal(potResp.UnlockTs, savedChar.PotentialUnlockTs[1]);
            Assert.Equal(potCgId, savedChar.PotentialCg[1]);
            Assert.Equal(3, savedChar.SkillLevels[skillId]);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempAssets))
                Directory.Delete(tempAssets, recursive: true);
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task WeaponGrowthFlow_ExpBreakthroughRefinePutOnLockBatchLockAndRecycle_UpdatesDepotAndSave()
    {
        var (confPort, gamePort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_wpn_store");
        const string uid = "m1wpn01";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);

            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var charBag = sync.OfType<SC_SYNC_CHAR_BAG_INFO>().Single();

            // Select a real 5-star weapon and two distinct owned characters with matching WeaponType
            WeaponBasicData? chosenWeapon = null;
            List<CHAR_INFO>? matchingChars = null;

            foreach (var wpn in assets.Weapons.Values.OrderBy(w => w.WeaponId, StringComparer.Ordinal))
            {
                if (wpn.Rarity != 5 || !assets.ItemStrToNum.ContainsKey(wpn.WeaponId))
                    continue;

                var compatible = charBag.CharInfo
                    .Where(c => assets.Characters.TryGetValue(c.Templateid, out var cd) && cd.WeaponType == wpn.WeaponType)
                    .Take(2)
                    .ToList();
                if (compatible.Count == 2)
                {
                    chosenWeapon = wpn;
                    matchingChars = compatible;
                    break;
                }
            }

            Assert.NotNull(chosenWeapon);
            Assert.NotNull(matchingChars);
            var weaponStrId = chosenWeapon!.WeaponId;
            var charA = matchingChars![0];
            var charB = matchingChars[1];
            var charAInitialWeaponId = charA.WeaponId;
            var charBInitialWeaponId = charB.WeaponId;

            // 1. Add 3 fresh Lv1 copies of the 5-star weapon via GM `weapon add`
            async Task<ulong> AddLv1WeaponAsync()
            {
                await client.SendAsync(new CS_GM_COMMAND { Command = $"weapon add {weaponStrId} 1 0 0" });
                var depotMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
                var gmResp = await client.ExpectAsync<SC_GM_COMMAND>();
                Assert.Contains("Added weapon", gmResp.Result);
                var grid = depotMod.Depot[1].InstList.Single();
                Assert.Equal(1u, grid.Inst.Weapon.WeaponLv);
                Assert.Equal(0u, grid.Inst.Weapon.BreakthroughLv);
                Assert.Equal(0u, grid.Inst.Weapon.RefineLv);
                Assert.False(grid.Inst.IsLock);
                return grid.Inst.InstId;
            }

            var wpnMainId = await AddLv1WeaponAsync();
            var wpnRefineFodderId = await AddLv1WeaponAsync();
            var wpnRecycleId = await AddLv1WeaponAsync();
            Assert.Equal(3, new[] { wpnMainId, wpnRefineFodderId, wpnRecycleId }.Distinct().Count());

            // 2. CS_WEAPON_ADD_EXP (partial -> Lv20 cap -> reject further exp until breakthrough)
            var midExpItem = assets.Extracted.WeaponExpItemsById.Values
                .OrderBy(e => e.ItemExp)
                .First(e => e.ItemExp >= 500)
                .ExpItemId;
            var highExpItem = assets.Extracted.WeaponExpItemsById.Values
                .OrderByDescending(e => e.ItemExp)
                .First()
                .ExpItemId;

            await client.SendAsync(new CS_WEAPON_ADD_EXP
            {
                Weaponid = wpnMainId,
                CostItemId2Count = { [midExpItem] = 1UL }
            });
            var expResp1 = await client.ExpectAsync<SC_WEAPON_ADD_EXP>();
            Assert.Equal(wpnMainId, expResp1.Weaponid);
            Assert.InRange(expResp1.WeaponLv, 2u, 20u);

            if (expResp1.WeaponLv < 20u)
            {
                await client.SendAsync(new CS_WEAPON_ADD_EXP
                {
                    Weaponid = wpnMainId,
                    CostItemId2Count = { [highExpItem] = 2UL }
                });
                var expRespCap = await client.ExpectAsync<SC_WEAPON_ADD_EXP>();
                Assert.Equal(20u, expRespCap.WeaponLv);
                Assert.Equal(0UL, expRespCap.NewExp);
            }

            await client.SendAsync(new CS_WEAPON_ADD_EXP
            {
                Weaponid = wpnMainId,
                CostItemId2Count = { [midExpItem] = 1UL }
            });
            var needBtErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrWeaponNeedBreakthrough, needBtErr.ErrorCode);

            // 3. CS_WEAPON_BREAKTHROUGH (0 -> 1) and verify level cap raised beyond Lv 20
            await client.SendAsync(new CS_WEAPON_BREAKTHROUGH { Weaponid = wpnMainId });
            var btDepotMod = await ExpectWeaponDepotModifyAsync(client);
            var btResp = await client.ExpectAsync<SC_WEAPON_BREAKTHROUGH>();
            Assert.Equal(wpnMainId, btResp.Weaponid);
            Assert.Equal(1u, btResp.BreakthroughLv);
            Assert.Equal(1u, btDepotMod.Depot[1].InstList.Single(g => g.Inst.InstId == wpnMainId).Inst.Weapon.BreakthroughLv);

            await client.SendAsync(new CS_WEAPON_ADD_EXP
            {
                Weaponid = wpnMainId,
                CostItemId2Count = { [highExpItem] = 1UL }
            });
            var expPostBt = await client.ExpectAsync<SC_WEAPON_ADD_EXP>();
            Assert.True(expPostBt.WeaponLv > 20u, $"Expected weapon level > 20 after breakthrough 1, got {expPostBt.WeaponLv}.");

            // 4. CS_WEAPON_REFINE_UPGRADE consuming duplicate fodder weapon
            await client.SendAsync(new CS_WEAPON_REFINE_UPGRADE
            {
                Weaponid = wpnMainId,
                UpgradeRefineLv = 1u,
                CostWeaponIds = { wpnRefineFodderId }
            });
            var refineDepotMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var refineResp = await client.ExpectAsync<SC_WEAPON_REFINE_UPGRADE>();
            Assert.Contains(wpnRefineFodderId, refineDepotMod.Depot[1].DelInstList);
            Assert.Equal(1u, refineDepotMod.Depot[1].InstList.Single(g => g.Inst.InstId == wpnMainId).Inst.Weapon.RefineLv);
            Assert.Equal(wpnMainId, refineResp.Weaponid);
            Assert.Equal(1u, refineResp.RefineLv);

            // 5. CS_WEAPON_PUTON: equip on charA, then swap directly onto charB
            await client.SendAsync(new CS_WEAPON_PUTON
            {
                Charid = charA.Objid,
                Weaponid = wpnMainId
            });
            var putOnModA = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var putOnRespA = await client.ExpectAsync<SC_WEAPON_PUTON>();
            Assert.Equal(charA.Objid, putOnRespA.Charid);
            Assert.Equal(wpnMainId, putOnRespA.Weaponid);
            Assert.Equal(charAInitialWeaponId, putOnRespA.Offweaponid);
            Assert.Equal(0UL, putOnRespA.PutOffCharid);
            Assert.Equal(charA.Objid, putOnModA.Depot[1].InstList.Single(g => g.Inst.InstId == wpnMainId).Inst.Weapon.EquipCharId);

            // Swap onto charB: charA receives charB's previous weapon
            await client.SendAsync(new CS_WEAPON_PUTON
            {
                Charid = charB.Objid,
                Weaponid = wpnMainId
            });
            var putOnModB = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var putOnRespB = await client.ExpectAsync<SC_WEAPON_PUTON>();
            Assert.Equal(charB.Objid, putOnRespB.Charid);
            Assert.Equal(wpnMainId, putOnRespB.Weaponid);
            Assert.Equal(charBInitialWeaponId, putOnRespB.Offweaponid);
            Assert.Equal(charA.Objid, putOnRespB.PutOffCharid);
            Assert.Equal(charB.Objid, putOnModB.Depot[1].InstList.Single(g => g.Inst.InstId == wpnMainId).Inst.Weapon.EquipCharId);
            if (charBInitialWeaponId != 0)
            {
                Assert.Equal(charA.Objid, putOnModB.Depot[1].InstList.Single(g => g.Inst.InstId == charBInitialWeaponId).Inst.Weapon.EquipCharId);
            }

            // 6. CS_ITEM_BAG_SET_ITEM_LOCK, CS_WEAPON_BATCH_LOCK, and CS_WEAPON_RECYCLE
            await client.SendAsync(new CS_ITEM_BAG_SET_ITEM_LOCK
            {
                ScopeName = 1,
                LockInfoList =
                {
                    new ITEM_INST_LOCK_INFO
                    {
                        ItemId = weaponStrId,
                        InstId = wpnRecycleId,
                        IsLock = true,
                        ItemFlag = ITEM_FLAG.ItemLock
                    }
                }
            });
            var lockMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var lockResp = await client.ExpectAsync<SC_ITEM_BAG_SET_ITEM_LOCK>();
            Assert.True(lockMod.Depot[1].InstList.Single(g => g.Inst.InstId == wpnRecycleId).Inst.IsLock);
            Assert.Single(lockResp.LockInfoList);
            Assert.Equal(wpnRecycleId, lockResp.LockInfoList[0].InstId);
            Assert.True(lockResp.LockInfoList[0].IsLock);
            Assert.Equal(ITEM_FLAG.ItemLock, lockResp.LockInfoList[0].ItemFlag);

            // Recycling a locked weapon must be rejected
            await client.SendAsync(new CS_WEAPON_RECYCLE { WeaponIds = { wpnRecycleId } });
            var lockedRecycleErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrItemBagItemLocked, lockedRecycleErr.ErrorCode);

            // Batch lock all 5-star weapons (locks wpnMainId)
            await client.SendAsync(new CS_WEAPON_BATCH_LOCK { Mode = WEAPON_BATCH_LOCK_MODE.LockAllFiveStar });
            var batchLockMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var batchLockResp = await client.ExpectAsync<SC_WEAPON_BATCH_LOCK>();
            Assert.Equal(WEAPON_BATCH_LOCK_MODE.LockAllFiveStar, batchLockResp.Mode);
            Assert.True(batchLockMod.Depot[1].InstList.Single(g => g.Inst.InstId == wpnMainId).Inst.IsLock);

            // Batch unlock all 5-star weapons (unlocks both wpnMainId and wpnRecycleId)
            await client.SendAsync(new CS_WEAPON_BATCH_LOCK { Mode = WEAPON_BATCH_LOCK_MODE.UnlockAllFiveStar });
            var batchUnlockMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var batchUnlockResp = await client.ExpectAsync<SC_WEAPON_BATCH_LOCK>();
            Assert.Equal(WEAPON_BATCH_LOCK_MODE.UnlockAllFiveStar, batchUnlockResp.Mode);
            Assert.False(batchUnlockMod.Depot[1].InstList.Single(g => g.Inst.InstId == wpnRecycleId).Inst.IsLock);
            Assert.False(batchUnlockMod.Depot[1].InstList.Single(g => g.Inst.InstId == wpnMainId).Inst.IsLock);

            // Recycling an equipped weapon must be rejected
            await client.SendAsync(new CS_WEAPON_RECYCLE { WeaponIds = { wpnMainId } });
            var equippedRecycleErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrWeaponCannotRecycle, equippedRecycleErr.ErrorCode);

            // Recycling the now-unlocked, unequipped 5-star weapon succeeds and grants weapon exp cards
            await client.SendAsync(new CS_WEAPON_RECYCLE { WeaponIds = { wpnRecycleId } });
            var recycleDepotMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var recycleResp = await client.ExpectAsync<SC_WEAPON_RECYCLE>();
            Assert.Contains(wpnRecycleId, recycleDepotMod.Depot[1].DelInstList);
            Assert.Equal(1, recycleResp.ItemList["item_weapon_expcard_high"]);

            // 7. Verify persisted depot & character equipment state
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 2001 });
            await client.ExpectAsync<SC_FLUSH_SYNC>();

            var saved = await store.LoadOrCreateAsync(uid, assets);
            var savedMainWpn = saved.ItemBag.FindWeapon(wpnMainId);
            Assert.NotNull(savedMainWpn);
            Assert.Equal(expPostBt.WeaponLv, savedMainWpn!.WeaponLv);
            Assert.Equal(1u, savedMainWpn.BreakthroughLv);
            Assert.Equal(1u, savedMainWpn.RefineLv);
            Assert.False(savedMainWpn.IsLocked);
            Assert.Null(saved.ItemBag.FindWeapon(wpnRefineFodderId));
            Assert.Null(saved.ItemBag.FindWeapon(wpnRecycleId));
            Assert.Equal(wpnMainId, saved.CharBag.FindByObjId(charB.Objid)!.WeaponInstId);
            Assert.Equal(charBInitialWeaponId, saved.CharBag.FindByObjId(charA.Objid)!.WeaponInstId);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task ItemBagAndProfileFlow_NameGenderUseItemsFactoryTransferAndWalletRecord_WorksEndToEnd()
    {
        var (confPort, gamePort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_bag_profile");
        const string uid = "m1bag01";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);

            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var initialDungeon = sync.OfType<SC_SYNC_FULL_DUNGEON_STATUS>().Single();
            var initialStamina = initialDungeon.CurStamina;

            // 1. Profile: CS_CHECK_NAME, CS_SET_NAME, CS_SET_GENDER
            await client.SendAsync(new CS_CHECK_NAME { Name = "   " });
            var checkEmpty = await client.ExpectAsync<SC_CHECK_NAME>();
            Assert.False(checkEmpty.Pass);

            await client.SendAsync(new CS_CHECK_NAME { Name = new string('X', 25) });
            var checkTooLong = await client.ExpectAsync<SC_CHECK_NAME>();
            Assert.False(checkTooLong.Pass);

            const string newRoleName = "DoctorEndfield";
            await client.SendAsync(new CS_CHECK_NAME { Name = newRoleName });
            var checkOk = await client.ExpectAsync<SC_CHECK_NAME>();
            Assert.Equal(newRoleName, checkOk.Name);
            Assert.True(checkOk.Pass);

            await client.SendAsync(new CS_SET_NAME { Name = "   " });
            var emptyNameErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrNameEmptyString, emptyNameErr.ErrorCode);

            await client.SendAsync(new CS_SET_NAME { Name = newRoleName });
            var setNameResp = await client.ExpectAsync<SC_SET_NAME>();
            Assert.Equal(newRoleName, setNameResp.Name);
            Assert.Equal("1", setNameResp.ShortId);

            await client.SendAsync(new CS_SET_GENDER { Gender = GENDER.GenInvalid, FirstSet = false });
            var badGenderErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrCommonParamInvalid, badGenderErr.ErrorCode);

            await client.SendAsync(new CS_SET_GENDER { Gender = GENDER.GenFemale, FirstSet = true });
            var setGenderResp = await client.ExpectAsync<SC_SET_GENDER>();
            Assert.Equal(GENDER.GenFemale, setGenderResp.Gender);
            Assert.True(setGenderResp.FirstSet);

            // 2. CS_ITEM_BAG_USE_ITEM with a real RecoverApItemTable item
            var apItem = assets.Extracted.RecoverApItems.Values
                .OrderBy(a => a.Id, StringComparer.Ordinal)
                .First(a => a.ApRecoverValue > 0);

            await client.SendAsync(new CS_GM_COMMAND { Command = $"give {apItem.Id} 2" });
            await client.ExpectAsync<SC_GM_COMMAND>();

            await client.SendAsync(new CS_ITEM_BAG_USE_ITEM
            {
                ItemId = apItem.Id,
                Count = 1,
                GridIndex = -1,
                ScopeName = 1,
                UseType = ITEM_BAG_USE_TYPE.Default
            });
            var staminaSync = await client.ExpectAsync<SC_SYNC_STAMINA>();
            var useApResp = await client.ExpectAsync<SC_ITEM_BAG_USE_ITEM>();
            Assert.Equal(initialStamina + apItem.ApRecoverValue, staminaSync.CurStamina);
            Assert.Equal((int)apItem.ApRecoverValue, staminaSync.Delta);
            Assert.Equal(E_USE_ITEM_RESULT.Ok, useApResp.Result);
            Assert.Equal(apItem.Id, useApResp.UsedItem.Id);
            Assert.Equal(1, useApResp.UsedItem.Count);

            // 3. CS_ITEM_BAG_USE_ITEM with a real UsableItemChestTable item that grants a positive RewardTable bundle
            var chest = assets.Extracted.UsableChests.Values
                .OrderBy(c => c.Id, StringComparer.Ordinal)
                .First(c =>
                    c.RewardIdList is { Count: 1 } &&
                    assets.Extracted.Rewards.TryGetValue(c.RewardIdList[0], out var r) &&
                    r.ItemBundles is { Count: > 0 } &&
                    r.ItemBundles.Any(b => b.Count > 0));
            var expectedChestReward = assets.Extracted.Rewards[chest.RewardIdList![0]];
            var expectedPositiveBundle = expectedChestReward.ItemBundles!.First(b => b.Count > 0);

            await client.SendAsync(new CS_GM_COMMAND { Command = $"give {chest.Id} 1" });
            await client.ExpectAsync<SC_GM_COMMAND>();

            await client.SendAsync(new CS_ITEM_BAG_USE_ITEM
            {
                ItemId = chest.Id,
                Count = 1,
                GridIndex = -1,
                ScopeName = 1,
                UseType = ITEM_BAG_USE_TYPE.ItemCase
            });
            var toastEnd = await client.ExpectAsync<SC_REWARD_TOAST_END>();
            var useChestResp = await client.ExpectAsync<SC_ITEM_BAG_USE_ITEM>();
            Assert.Contains(toastEnd.RewardVirtualList,
                ri => ri.Id == expectedPositiveBundle.Id && ri.Count == expectedPositiveBundle.Count);
            Assert.Equal(E_USE_ITEM_RESULT.Ok, useChestResp.Result);
            Assert.Equal(chest.Id, useChestResp.UsedItem.Id);

            // Using chest again with 0 remaining fails gracefully
            await client.SendAsync(new CS_ITEM_BAG_USE_ITEM
            {
                ItemId = chest.Id,
                Count = 1,
                GridIndex = -1,
                ScopeName = 1,
                UseType = ITEM_BAG_USE_TYPE.ItemCase
            });
            var lackItemErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            var failUseResp = await client.ExpectAsync<SC_ITEM_BAG_USE_ITEM>();
            Assert.Equal((int)CODE.ErrItemBagItemNotEnough, lackItemErr.ErrorCode);
            Assert.Equal(E_USE_ITEM_RESULT.CondiitonFail, failUseResp.Result);

            // 4. CS_ITEM_BAG_FACTORY_DEPOT_TO_BAG & CS_ITEM_BAG_BAG_TO_FACTORY_DEPOT
            var facItemId = assets.Extracted.Items.Values
                .OrderBy(i => i.Id, StringComparer.Ordinal)
                .First(i => i.MaxBackpackStackCount >= 20)
                .Id;

            await client.SendAsync(new CS_GM_COMMAND { Command = $"factory item {facItemId} 50" });
            var facSeedMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            await client.ExpectAsync<SC_GM_COMMAND>();
            var chapterId = facSeedMod.CurrentChapterId;
            Assert.Equal(50, facSeedMod.FactoryDepot[chapterId].Items[facItemId]);

            // Factory depot -> Backpack grid 0 (move 15)
            await client.SendAsync(new CS_ITEM_BAG_FACTORY_DEPOT_TO_BAG
            {
                ItemId = facItemId,
                GridIndex = 0,
                Count = 15,
                Mode = ITEM_MOVE_MODE.Normal,
                ScopeName = 1,
                ChapterId = chapterId
            });
            var toBagMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            var grid0 = toBagMod.Bag.Grids.Single(g => g.GridIndex == 0);
            Assert.Equal(facItemId, grid0.Id);
            Assert.Equal(15, grid0.Count);
            Assert.Equal(35, toBagMod.FactoryDepot[chapterId].Items[facItemId]);

            // Backpack grid 0 -> Factory depot (HalfGrid: moves 7, leaves 8 in bag, 42 in factory depot)
            await client.SendAsync(new CS_ITEM_BAG_BAG_TO_FACTORY_DEPOT
            {
                GridList = { 0 },
                Mode = ITEM_MOVE_MODE.HalfGrid,
                ScopeName = 1,
                ChapterId = chapterId
            });
            var halfReturnMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            Assert.Equal(8, halfReturnMod.Bag.Grids.Single(g => g.GridIndex == 0).Count);
            Assert.Equal(42, halfReturnMod.FactoryDepot[chapterId].Items[facItemId]);

            // Backpack grid 0 -> Factory depot (Normal: moves remaining 8, deletes grid 0, 50 in factory depot)
            await client.SendAsync(new CS_ITEM_BAG_BAG_TO_FACTORY_DEPOT
            {
                GridList = { 0 },
                Mode = ITEM_MOVE_MODE.Normal,
                ScopeName = 1,
                ChapterId = chapterId
            });
            var fullReturnMod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>();
            Assert.Contains(0, fullReturnMod.Bag.DelList);
            Assert.Equal(50, fullReturnMod.FactoryDepot[chapterId].Items[facItemId]);

            // 5. CS_WALLET_RECORD_REQUIRE
            await client.SendAsync(new CS_WALLET_RECORD_REQUIRE { Id = "item_diamond" });
            var walletRecordResp = await client.ExpectAsync<SC_SYNC_WALLET_RECORD>();
            Assert.NotNull(walletRecordResp.Record);
            Assert.Equal(1, walletRecordResp.Record.RecordType);
            Assert.Equal("item_diamond", walletRecordResp.Record.MoneyId);
            Assert.NotNull(walletRecordResp.Record.DailySourceData);

            // 6. Verify persisted save
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 3001 });
            await client.ExpectAsync<SC_FLUSH_SYNC>();

            var saved = await store.LoadOrCreateAsync(uid, assets);
            Assert.Equal(newRoleName, saved.Base.RoleName);
            Assert.Equal((int)GENDER.GenFemale, saved.Base.Gender);
            Assert.Equal(initialStamina + apItem.ApRecoverValue, saved.Adventure.CurStamina);
            var apDepot = assets.ResolveCanonicalItemDepot(apItem.Id);
            Assert.Equal(1, saved.ItemBag.GetOrAddDepot(apDepot)[apItem.Id]);
            Assert.Equal(50, saved.ItemBag.GetOrAddFactoryDepot(chapterId)[facItemId]);
            Assert.Empty(saved.ItemBag.BagGrids);

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    [Fact]
    public async Task ShopFlow_BuyWithLimitSwapMoneyAndManualRefresh_WorksEndToEnd()
    {
        var (confPort, gamePort) = ReserveDistinctPorts();
        var storeDir = TestPaths.CreateTempDir("m1_shop_store");
        const string uid = "m1shop01";

        try
        {
            var opts = new ServerOptions
            {
                ConfAddr = $"127.0.0.1:{confPort}",
                GameAddr = $"127.0.0.1:{gamePort}",
                AssetsDir = TestPaths.AssetsDir,
                StoreDir = storeDir,
                EnableHotReload = false,
                EnableAdminConsole = false
            };

            await using var app = ServerHostFactory.CreateApp(opts);
            await app.StartAsync();

            var assets = app.Services.GetRequiredService<AssetManager>();
            var store = app.Services.GetRequiredService<IPlayerStore>();

            await using var client = new HeadlessClient();
            await client.ConnectAsync("127.0.0.1", gamePort);

            var sync = await client.LoginAndCollectInitialSyncAsync(uid);
            var walletSync = sync.OfType<SC_SYNC_WALLET>().Single();
            var walletMap = walletSync.MoneyList.ToDictionary(m => m.Id, m => m.Amount, StringComparer.Ordinal);
            var itemSync = sync.OfType<SC_ITEM_BAG_SCOPE_SYNC>().Single();
            var initialDepot4 = itemSync.Depot[4].StackableItems.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

            // Pick a real 1.7.2 ShopGoodsTable entry with LimitCount > 0, Price > 0, valid ShopTable link, and stackable RewardTable item
            var goods = assets.Extracted.ShopGoods.Values
                .OrderBy(g => g.GoodsId, StringComparer.Ordinal)
                .First(g =>
                    g.LimitCount >= 1 && g.LimitCount <= 10 &&
                    g.Price > 0 &&
                    !string.IsNullOrEmpty(g.MoneyId) &&
                    g.MoneyId != "item_originium_recharge" &&
                    g.MoneyId != "item_diamond" &&
                    walletMap.TryGetValue(g.MoneyId, out var bal) && bal >= g.Price * (g.LimitCount + 2) &&
                    assets.Extracted.Shops.TryGetValue(g.ShopId, out var s) &&
                    s.ShopGoodsIds is not null && s.ShopGoodsIds.Contains(g.GoodsId) &&
                    assets.Extracted.Rewards.TryGetValue(g.RewardId, out var r) &&
                    r.ItemBundles is { Count: > 0 } &&
                    r.ItemBundles.All(b =>
                        b.Count > 0 &&
                        !assets.Weapons.ContainsKey(b.Id) &&
                        !assets.Characters.ContainsKey(b.Id) &&
                        b.Id != "item_diamond" &&
                        b.Id != "item_originium_recharge"));

            var shop = assets.Extracted.Shops[goods.ShopId];
            var reward = assets.Extracted.Rewards[goods.RewardId];
            var firstBundle = reward.ItemBundles![0];
            var unitPrice = (long)Math.Round(goods.Price * (goods.CnDiscount > 0 ? goods.CnDiscount : 1.0));
            var initialCurrencyBalance = walletMap[goods.MoneyId];

            // 1. CS_SHOP_BUY up to full LimitCount (buy 1 first, then buy remaining if LimitCount > 1)
            await client.SendAsync(new CS_SHOP_BUY
            {
                ShopId = goods.ShopId,
                GoodsId = goods.GoodsId,
                Count = 1
            });
            var moneyAfterBuy1 = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var toastAfterBuy1 = await client.ExpectAsync<SC_REWARD_TOAST_END>();
            var freqAfterBuy1 = await client.ExpectAsync<SC_SHOP_MODIFY_FREQUENCY_LIMIT>();
            var buyResp1 = await client.ExpectAsync<SC_SHOP_BUY_RESP>();

            Assert.Equal(goods.MoneyId, moneyAfterBuy1.Id);
            Assert.Equal(-unitPrice, moneyAfterBuy1.OpAmount);
            Assert.Equal(initialCurrencyBalance - unitPrice, moneyAfterBuy1.Amount);
            Assert.Contains(toastAfterBuy1.RewardVirtualList,
                ri => ri.Id == firstBundle.Id && ri.Count == firstBundle.Count);
            Assert.Equal(goods.GoodsId, freqAfterBuy1.FrequencyLimits[0].FrequencyLimitId);
            Assert.Equal(1, freqAfterBuy1.FrequencyLimits[0].Count);
            Assert.Equal(1, freqAfterBuy1.FrequencyLimitMgr.UseCount[0].Count);
            Assert.Equal(goods.ShopId, buyResp1.ShopId);
            Assert.Equal(goods.GoodsId, buyResp1.GoodsId);
            Assert.Equal(1, buyResp1.Count);

            if (goods.LimitCount > 1)
            {
                var remaining = goods.LimitCount - 1;
                await client.SendAsync(new CS_SHOP_BUY
                {
                    ShopId = goods.ShopId,
                    GoodsId = goods.GoodsId,
                    Count = remaining
                });
                var moneyAfterRest = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
                var toastAfterRest = await client.ExpectAsync<SC_REWARD_TOAST_END>();
                var freqAfterRest = await client.ExpectAsync<SC_SHOP_MODIFY_FREQUENCY_LIMIT>();
                var buyRespRest = await client.ExpectAsync<SC_SHOP_BUY_RESP>();

                Assert.Equal(-(unitPrice * remaining), moneyAfterRest.OpAmount);
                Assert.Equal(initialCurrencyBalance - unitPrice * goods.LimitCount, moneyAfterRest.Amount);
                Assert.Contains(toastAfterRest.RewardVirtualList,
                    ri => ri.Id == firstBundle.Id && ri.Count == (long)firstBundle.Count * remaining);
                Assert.Equal(goods.LimitCount, freqAfterRest.FrequencyLimits[0].Count);
                Assert.Equal(remaining, buyRespRest.Count);
            }

            // Exceeding purchase limit must be rejected with ErrBizGoodsNotEnough
            await client.SendAsync(new CS_SHOP_BUY
            {
                ShopId = goods.ShopId,
                GoodsId = goods.GoodsId,
                Count = 1
            });
            var limitExceededErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrBizGoodsNotEnough, limitExceededErr.ErrorCode);

            // 2. CS_SHOP_MANUAL_REFRESH resets purchase limits for this shop
            await client.SendAsync(new CS_SHOP_MANUAL_REFRESH
            {
                ShopId = goods.ShopId,
                ShopGroupId = shop.ShopGroupId ?? ""
            });
            var delFreq = await client.ExpectAsync<SC_SHOP_DELETE_FREQUENCY_LIMIT>();
            var modRefreshFreq = await client.ExpectAsync<SC_SHOP_MODIFY_FREQUENCY_LIMIT>();
            var refreshResp = await client.ExpectAsync<SC_SHOP_MANUAL_REFRESH>();

            Assert.Contains(goods.GoodsId, delFreq.FrequencyLimits);
            Assert.Equal(goods.ShopId, modRefreshFreq.ManualRefreshLimits[0].FrequencyLimitId);
            Assert.Equal(1, modRefreshFreq.ManualRefreshLimits[0].Count);
            Assert.Equal(goods.ShopId, refreshResp.ShopId);
            Assert.Equal(1, refreshResp.RefreshCount);

            // Buying 1x again succeeds because limit was reset
            await client.SendAsync(new CS_SHOP_BUY
            {
                ShopId = goods.ShopId,
                GoodsId = goods.GoodsId,
                Count = 1
            });
            var buyPostRefresh = await client.ExpectAsync<SC_SHOP_BUY_RESP>();
            Assert.Equal(goods.GoodsId, buyPostRefresh.GoodsId);
            Assert.Equal(1, buyPostRefresh.Count);

            // 3. CS_SHOP_SWAP_MONEY with real item_originium_recharge -> item_diamond
            var exchangeRule = assets.Extracted.MoneyExchanges.Values.Single(r =>
                r.SourceMoneyId == "item_originium_recharge" &&
                r.TargetMoneyId == "item_diamond");
            var swapCount = 10L;
            var swapSourceNum = swapCount * Math.Max(1L, exchangeRule.SourceMoneyCost);
            var expectedDiamondGain = swapCount * exchangeRule.TargetMoneyGet;
            var initialOriginium = walletMap["item_originium_recharge"];
            var initialDiamond = walletMap["item_diamond"];

            await client.SendAsync(new CS_SHOP_SWAP_MONEY
            {
                SourceMoneyId = "item_originium_recharge",
                TargetMoneyId = "item_diamond",
                SwapSourceMoneyNum = swapSourceNum
            });
            var srcMoneySync = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var dstMoneySync = await client.ExpectAsync<SC_WALLET_SYNC_MONEY>();
            var swapResp = await client.ExpectAsync<SC_SHOP_SWAP_MONEY>();

            Assert.Equal("item_originium_recharge", srcMoneySync.Id);
            Assert.Equal(-swapSourceNum, srcMoneySync.OpAmount);
            Assert.Equal(initialOriginium - swapSourceNum, srcMoneySync.Amount);

            Assert.Equal("item_diamond", dstMoneySync.Id);
            Assert.Equal(expectedDiamondGain, dstMoneySync.OpAmount);
            Assert.Equal(initialDiamond + expectedDiamondGain, dstMoneySync.Amount);

            Assert.Equal("item_originium_recharge", swapResp.SourceMoneyId);
            Assert.Equal("item_diamond", swapResp.TargetMoneyId);
            Assert.Equal(swapSourceNum, swapResp.CostSourceMoneyNum);
            Assert.Equal(expectedDiamondGain, swapResp.GetTargetMoneyNum);

            // Undefined currency exchange pair must return ErrMoneyChangeUndefineCombi
            await client.SendAsync(new CS_SHOP_SWAP_MONEY
            {
                SourceMoneyId = "item_gold",
                TargetMoneyId = "item_originium_recharge",
                SwapSourceMoneyNum = 100
            });
            var badSwapErr = await client.ExpectAsync<SC_NTF_ERROR_CODE>();
            Assert.Equal((int)CODE.ErrMoneyChangeUndefineCombi, badSwapErr.ErrorCode);

            // 4. Verify persisted save state
            await client.SendAsync(new CS_FLUSH_SYNC { ClientTs = 4001 });
            await client.ExpectAsync<SC_FLUSH_SYNC>();

            var saved = await store.LoadOrCreateAsync(uid, assets);
            var totalBought = goods.LimitCount + 1;
            Assert.Equal(initialCurrencyBalance - unitPrice * totalBought, saved.Wallet[goods.MoneyId]);
            Assert.Equal(initialOriginium - swapSourceNum, saved.Wallet["item_originium_recharge"]);
            Assert.Equal(initialDiamond + expectedDiamondGain, saved.Wallet["item_diamond"]);
            Assert.Equal(1, saved.Shop.PurchasedCounts[goods.GoodsId]);
            Assert.Equal(1, saved.Shop.ManualRefreshCounts[goods.ShopId]);

            var expectedRewardQty = firstBundle.Count * totalBought;
            if (InventoryService.IsWalletCurrency(firstBundle.Id, assets))
            {
                var beforeBal = walletMap.TryGetValue(firstBundle.Id, out var b) ? b : 0L;
                Assert.Equal(beforeBal + expectedRewardQty, saved.Wallet[firstBundle.Id]);
            }
            else
            {
                var beforeCnt = initialDepot4.TryGetValue(firstBundle.Id, out var c) ? c : 0;
                Assert.Equal(beforeCnt + expectedRewardQty, saved.ItemBag.GetOrAddDepot(4)[firstBundle.Id]);
            }

            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(storeDir))
                Directory.Delete(storeDir, recursive: true);
        }
    }

    private static async Task<SC_ITEM_BAG_SCOPE_MODIFY> ExpectWeaponDepotModifyAsync(
        HeadlessClient client,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            var mod = await client.ExpectAsync<SC_ITEM_BAG_SCOPE_MODIFY>(remaining);
            if (mod.Depot.ContainsKey(1))
                return mod;
        }

        throw new TimeoutException("Timed out waiting for weapon depot (Depot[1]) SC_ITEM_BAG_SCOPE_MODIFY.");
    }

    private static (int ConfPort, int GamePort) ReserveDistinctPorts()
    {
        var confPort = TestPaths.ReserveFreePort();
        int gamePort;
        do
        {
            gamePort = TestPaths.ReserveFreePort();
        }
        while (gamePort == confPort);

        return (confPort, gamePort);
    }
}
