using System.Security.Cryptography;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

public sealed class GachaHandlers
{
    public Task OnSinglePullAsync(PlayerSessionContext ctx, CS_GACHA_SINGLE_PULL_REQ req, CancellationToken ct) =>
        ExecutePullsAsync(ctx, 1, req.GachaPoolId, req.GachaType, ct);

    public Task OnTenPullAsync(PlayerSessionContext ctx, CS_GACHA_TEN_PULL_REQ req, CancellationToken ct) =>
        ExecutePullsAsync(ctx, 10, req.GachaPoolId, req.GachaType, ct);

    public async Task OnConfirmPoolVersionAsync(
        PlayerSessionContext ctx,
        CS_GACHA_CONFIRM_GACHA_POOL_VERSION_REQ req,
        CancellationToken ct)
    {
        var pool = ctx.Assets.GachaConfig.FindPool(req.GachaPoolId);
        if (pool is null)
            return;

        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
        rec.Version = pool.Version;
        rec.VersionConfirmed = true;

        await SendPoolRoleDataUpdateAsync(ctx, pool, rec, cat, ct);
        await ctx.SaveAsync(ct);
    }

    public Task OnConfirmRewardAsync(PlayerSessionContext _, CS_GACHA_CONFIRM_REWARD_REQ __, CancellationToken ___) =>
        Task.CompletedTask;

    public Task OnClaimCumulativeRewardAsync(PlayerSessionContext _, CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ __, CancellationToken ___) =>
        Task.CompletedTask;

    public Task OnSelectChoicePackAsync(PlayerSessionContext _, CS_GACHA_SELECT_CHOICE_PACK_REQ __, CancellationToken ___) =>
        Task.CompletedTask;

    private static async Task ExecutePullsAsync(
        PlayerSessionContext ctx,
        int pullTimes,
        string poolId,
        int gachaType,
        CancellationToken ct)
    {
        var gachaCfg = ctx.Assets.GachaConfig;
        var pool = gachaCfg.FindPool(poolId)
                   ?? gachaCfg.Pools.FirstOrDefault(p => p.GachaType == gachaType)
                   ?? gachaCfg.Pools.FirstOrDefault();
        if (pool is null)
            return;

        var rates = gachaCfg.RatesFor(pool.GachaType);
        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);

        var pullUpCount = 0;
        var pullStar6Count = 0;
        var pullStar5Count = 0;

        var pullResult = new SC_GACHA_SYNC_PULL_RESULT
        {
            GachaType = pool.GachaType,
            GachaPoolId = pool.Id
        };

        var nowSec = PlayerSessionContext.ServerTimeSec();

        for (var i = 0; i < pullTimes; i++)
        {
            var rarity = RollRarity(rec, rates, pool);
            var itemId = ChooseItem(rec, rates, pool, rarity);

            var isUp = rarity == 6 && IsFeatured(pool, itemId);
            if (isUp) pullUpCount++;
            if (rarity == 6) pullStar6Count++;
            if (rarity == 5) pullStar5Count++;

            rec.TotalPullCount++;
            cat.TotalPullCount++;

            if (rarity == 6)
            {
                rec.SoftGuaranteeProgress = 0;
                rec.Star6GotCount++;
                cat.SoftGuaranteeProgress = 0;
                cat.Star6GotCount++;
                if (isUp)
                {
                    rec.UpGotCount++;
                    rec.HardGuaranteeProgress = 0;
                }
                else
                {
                    rec.HardGuaranteeProgress++;
                }
                rec.Star5SoftGuaranteeProgress = 0;
                cat.Star5SoftGuaranteeProgress = 0;
            }
            else if (rarity == 5)
            {
                rec.SoftGuaranteeProgress++;
                rec.HardGuaranteeProgress++;
                rec.Star5SoftGuaranteeProgress = 0;
                cat.SoftGuaranteeProgress++;
                cat.Star5SoftGuaranteeProgress = 0;
            }
            else
            {
                rec.SoftGuaranteeProgress++;
                rec.HardGuaranteeProgress++;
                rec.Star5SoftGuaranteeProgress++;
                cat.SoftGuaranteeProgress++;
                cat.Star5SoftGuaranteeProgress++;
            }

            var isNew = false;

            if (pool.GachaType == 0)
            {
                var canonicalCharId = DefaultPlayerFactory.NormalizeEndminTemplateId(itemId);
                var charIdNum = ctx.Assets.CharStrToNum.TryGetValue(canonicalCharId, out var cid) ? cid : 0;
                var existing = charIdNum != 0 ? ctx.Player.CharBag.FindByTemplateId(charIdNum) : null;

                if (existing is null && charIdNum != 0)
                {
                    isNew = true;
                    var weaponTemplateId = ctx.Assets.ResolveDefaultWeaponTemplateId(canonicalCharId);
                    var weapon = ctx.Player.ItemBag.AddWeapon(weaponTemplateId, weaponLv: 1, breakthroughLv: 0);

                    double hp = 100.0;
                    float sp = 100.0f;
                    if (ctx.Assets.Characters.TryGetValue(canonicalCharId, out var charData) && charData.Attributes.Count > 0)
                    {
                        foreach (var attr in charData.Attributes[0].Attribute.Attrs)
                        {
                            if (attr.AttrType == EndfieldConstants.AttrMaxHp) hp = attr.AttrValue;
                            else if (attr.AttrType == EndfieldConstants.AttrMaxUltimateSp) sp = (float)attr.AttrValue;
                        }
                    }

                    var newChar = ctx.Player.CharBag.AddChar(new CharRecord
                    {
                        TemplateId = charIdNum,
                        Level = 1,
                        Exp = 0,
                        IsDead = false,
                        Hp = hp,
                        UltimateSp = sp,
                        WeaponInstId = weapon.InstId,
                        OwnTime = nowSec,
                        EquipMedicineId = 0,
                        PotentialLevel = 0,
                        Talents = new CharTalentsRecord()
                    });

                    var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                    depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, newChar.ObjId, ctx.Assets));
                    var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    scopeMod.Depot[1] = depotMod;
                    await ctx.SendAsync(scopeMod, ct);

                    var charInfo = CharPacketBuilder.BuildCharInfo(newChar, ctx.Assets, includeTalents: false);
                    if (charInfo is not null)
                    {
                        await ctx.SendAsync(new SC_CHAR_BAG_ADD_CHAR
                        {
                            Char = charInfo,
                            ScopeName = 1
                        }, ct);
                    }
                }
                else if (existing is not null && existing.PotentialLevel < 5)
                {
                    existing.PotentialLevel++;
                }
            }
            else
            {
                if (ctx.Assets.ItemStrToNum.TryGetValue(itemId, out var weaponTmplId) && weaponTmplId != 0)
                {
                    isNew = !ctx.Player.ItemBag.HasWeaponTemplate(weaponTmplId);
                    var weapon = ctx.Player.ItemBag.AddWeapon(weaponTmplId, weaponLv: 1, breakthroughLv: 0);

                    var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                    depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, equipCharObjId: 0, ctx.Assets));
                    var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    scopeMod.Depot[1] = depotMod;
                    await ctx.SendAsync(scopeMod, ct);
                }
            }

            pullResult.OriResultIds.Add(itemId);
            pullResult.FinalResults.Add(new SCD_GACHA_FINAL_RESULT
            {
                ItemId = itemId,
                RewardItemId = "",
                IsNew = isNew,
                FirstGotRewardId = ""
            });
        }

        pullResult.UpGotCount = pullUpCount;
        pullResult.Star6GotCount = pullStar6Count;
        pullResult.Star5GotCount = pullStar5Count;

        await ctx.SendAsync(pullResult, ct);
        await SendPoolRoleDataUpdateAsync(ctx, pool, rec, cat, ct);
        await ctx.SaveAsync(ct);
    }

    private static ValueTask SendPoolRoleDataUpdateAsync(
        PlayerSessionContext ctx,
        GachaPoolConfig pool,
        GachaPoolRecord rec,
        GachaCategoryRecord cat,
        CancellationToken ct)
    {
        return ctx.SendAsync(new SC_GACHA_MODIFY_POOL_ROLE_DATA
        {
            GachaType = pool.GachaType,
            GachaPoolId = pool.Id,
            GachaPoolRoleData = new SCD_GACHA_POOL_ROLE_DATA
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
            },
            GachaPoolCategoryRoleData = new SCD_GACHA_POOL_CATEGORY_ROLE_DATA
            {
                GachaPoolType = cat.GachaPoolType,
                TotalPullCount = cat.TotalPullCount,
                SoftGuaranteeProgress = cat.SoftGuaranteeProgress,
                Star5SoftGuaranteeProgress = cat.Star5SoftGuaranteeProgress,
                Star6GotCount = cat.Star6GotCount
            }
        }, ct);
    }

    private static bool IsFeatured(GachaPoolConfig pool, string itemId) =>
        pool.FeaturedIds.Contains(itemId, StringComparer.Ordinal);

    private static int NextInt(int exclusiveMax) =>
        exclusiveMax <= 1 ? 0 : RandomNumberGenerator.GetInt32(exclusiveMax);

    private static int RollRarity(GachaPoolRecord rec, GachaRatesConfig rates, GachaPoolConfig pool)
    {
        var hardPullNum = rec.HardGuaranteeProgress + 1;
        if (rates.FeaturedHardGuarantee > 0 &&
            pool.FeaturedIds.Count > 0 &&
            rec.UpGotCount == 0 &&
            hardPullNum >= rates.FeaturedHardGuarantee)
        {
            return 6;
        }

        var pullNum = rec.SoftGuaranteeProgress + 1;
        if (pullNum >= rates.Star6HardPity)
            return 6;

        var denom = rates.RateDenominator > 0 ? rates.RateDenominator : 10000u;
        ulong star6Rate = rates.Star6BaseRate;
        if (pullNum >= rates.Star6SoftPityStart && rates.Star6SoftPityStep > 0)
        {
            var extraPulls = (ulong)(pullNum - rates.Star6SoftPityStart + 1);
            star6Rate = Math.Min(denom, star6Rate + extraPulls * rates.Star6SoftPityStep);
        }

        var roll = (ulong)NextInt((int)denom);
        if (roll < star6Rate)
            return 6;

        if (rec.Star5SoftGuaranteeProgress + 1 >= rates.Star5HardPity)
            return 5;

        if (roll < star6Rate + rates.Star5BaseRate)
            return 5;

        return 4;
    }

    private static string ChooseItem(GachaPoolRecord rec, GachaRatesConfig rates, GachaPoolConfig pool, int rarity)
    {
        if (rarity == 6)
        {
            if (pool.FeaturedIds.Count > 0)
            {
                var hardPullNum = rec.HardGuaranteeProgress + 1;
                var forceFeatured = rates.FeaturedHardGuarantee > 0 &&
                                    rec.UpGotCount == 0 &&
                                    hardPullNum >= rates.FeaturedHardGuarantee;
                var winNum = rates.FeaturedStar6WinNumerator;
                var winDen = rates.FeaturedStar6WinDenominator > 0 ? rates.FeaturedStar6WinDenominator : 2u;
                var winFeatured = forceFeatured || rec.GuaranteedUpStar6 || (uint)NextInt((int)winDen) < winNum;

                if (winFeatured)
                {
                    rec.GuaranteedUpStar6 = false;
                    return pool.FeaturedIds[NextInt(pool.FeaturedIds.Count)];
                }

                var nonFeatured = pool.Star6Candidates.Where(cid => !IsFeatured(pool, cid)).ToList();
                if (nonFeatured.Count > 0)
                {
                    rec.GuaranteedUpStar6 = true;
                    return nonFeatured[NextInt(nonFeatured.Count)];
                }

                if (pool.Star6Candidates.Count > 0)
                {
                    var chosen = pool.Star6Candidates[NextInt(pool.Star6Candidates.Count)];
                    rec.GuaranteedUpStar6 = !IsFeatured(pool, chosen);
                    return chosen;
                }

                rec.GuaranteedUpStar6 = true;
            }

            if (pool.Star6Candidates.Count > 0)
                return pool.Star6Candidates[NextInt(pool.Star6Candidates.Count)];
        }
        else if (rarity == 5)
        {
            if (pool.RateUp5StarIds.Count > 0)
            {
                var winNum = rates.FeaturedStar5WinNumerator;
                var winDen = rates.FeaturedStar5WinDenominator > 0 ? rates.FeaturedStar5WinDenominator : 2u;
                var winFeatured = rec.GuaranteedUpStar5 || (uint)NextInt((int)winDen) < winNum;
                if (winFeatured)
                {
                    rec.GuaranteedUpStar5 = false;
                    return pool.RateUp5StarIds[NextInt(pool.RateUp5StarIds.Count)];
                }
                rec.GuaranteedUpStar5 = true;
            }

            if (pool.Star5Candidates.Count > 0)
                return pool.Star5Candidates[NextInt(pool.Star5Candidates.Count)];
        }
        else
        {
            if (pool.Star4Candidates.Count > 0)
                return pool.Star4Candidates[NextInt(pool.Star4Candidates.Count)];
            if (pool.Star3Candidates.Count > 0)
                return pool.Star3Candidates[NextInt(pool.Star3Candidates.Count)];
        }

        if (pool.Star6Candidates.Count > 0)
            return pool.Star6Candidates[0];

        return pool.GachaType == 0 ? "chr_0026_lastrite" : "wpn_sword_0007";
    }
}
