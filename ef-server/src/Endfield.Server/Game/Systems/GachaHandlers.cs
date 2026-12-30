using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;
using Google.Protobuf;

namespace Endfield.Server.Game.Systems;

public sealed class GachaHandlers
{
    private const int RewardSourceGachaCharCumulative = 55;
    private const int RewardSourceGachaCharChoicePack = 59;
    private const int RewardSourceGachaCharacterExtra = 62;
    private const int RewardSourceGachaWeaponExtra = 63;

    private const int PersonalCloseReasonBeginnerComplete = 1;

    private static readonly JsonSerializerOptions TableJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly int[] FreeTenPullOnceIndexes =
    [
        (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull,
        (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull2,
        (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull3
    ];

    private static long _toastIdSeq = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static readonly ConcurrentDictionary<string, GachaPoolRewardTableCache> RewardTableCaches =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly InventoryService _inventoryService;
    private readonly ILogger<GachaHandlers> _logger;

    public GachaHandlers(InventoryService inventoryService, ILogger<GachaHandlers> logger)
    {
        _inventoryService = inventoryService;
        _logger = logger;
    }

    public Task OnSinglePullAsync(PlayerSessionContext ctx, CS_GACHA_SINGLE_PULL_REQ req, CancellationToken ct) =>
        ExecutePullsAsync(ctx, 1, req.GachaPoolId, req.GachaType, isFree: false, ct);

    public Task OnTenPullAsync(PlayerSessionContext ctx, CS_GACHA_TEN_PULL_REQ req, CancellationToken ct) =>
        ExecutePullsAsync(ctx, 10, req.GachaPoolId, req.GachaType, req.IsFree, ct);

    private static readonly JsonSerializerOptions RollbackJsonOpts = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private sealed class GachaRollbackSnapshot
    {
        public required PlayerBaseData Base { get; set; }
        public required PlayerAdventureData Adventure { get; set; }
        public required Dictionary<string, long> Wallet { get; set; }
        public required PlayerItemBagData ItemBag { get; set; }
        public required PlayerCharBagData CharBag { get; set; }
        public required PlayerGachaData Gacha { get; set; }
    }

    private static byte[] CaptureRollbackSnapshot(PlayerSaveData player) =>
        JsonSerializer.SerializeToUtf8Bytes(new GachaRollbackSnapshot
        {
            Base = player.Base,
            Adventure = player.Adventure,
            Wallet = player.Wallet,
            ItemBag = player.ItemBag,
            CharBag = player.CharBag,
            Gacha = player.Gacha
        }, RollbackJsonOpts);

    private static void RestoreRollbackSnapshot(PlayerSaveData player, byte[] snapshotBytes)
    {
        var snapshot = JsonSerializer.Deserialize<GachaRollbackSnapshot>(snapshotBytes, RollbackJsonOpts);
        if (snapshot is null)
            return;

        player.Base = snapshot.Base;
        player.Adventure = snapshot.Adventure;
        player.Wallet = snapshot.Wallet;
        player.ItemBag = snapshot.ItemBag;
        player.CharBag = snapshot.CharBag;
        player.Gacha = snapshot.Gacha;
    }

    public async Task OnConfirmPoolVersionAsync(
        PlayerSessionContext ctx,
        CS_GACHA_CONFIRM_GACHA_POOL_VERSION_REQ req,
        CancellationToken ct)
    {
        var pool = ctx.Assets.GachaConfig.FindPool(req.GachaPoolId);
        if (pool is null)
            return;

        var rollbackSnapshot = CaptureRollbackSnapshot(ctx.Player);
        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
        rec.Version = pool.Version;
        rec.VersionConfirmed = true;

        var outbox = new List<IMessage> { BuildPoolRoleDataUpdateMessage(pool, rec, cat) };
        await FlushOutboxAndSaveAsync(ctx, outbox, rollbackSnapshot, ct);
    }

    public async Task OnConfirmRewardAsync(
        PlayerSessionContext ctx,
        CS_GACHA_CONFIRM_REWARD_REQ req,
        CancellationToken ct)
    {
        var pool = FindStrictPool(ctx.Assets.GachaConfig, req.GachaPoolId, req.GachaType);
        if (pool is null)
        {
            await SendErrorAsync(ctx, CODE.ErrGachaPoolNotOpen, $"Invalid gacha pool '{req.GachaPoolId}' (type={req.GachaType}).", ct);
            return;
        }

        if (req.RewardIndexes.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No reward indexes specified.", ct);
            return;
        }

        var rollbackSnapshot = CaptureRollbackSnapshot(ctx.Player);
        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
        EnsureRecordCollections(rec);

        var rewardMeta = GetRewardMeta(ctx.Assets, pool);
        var typeRule = GetPoolTypeRule(pool.GachaType, pool.PoolType);
        var distinctIndexes = DeduplicateIndexes(req.RewardIndexes);

        if (req.GachaRewardType == GACHA_CONFIRM_REWARD_TYPE.GcrtOnceReward)
        {
            var toGrantAndConfirm = new List<(int Index, string? RewardId, string? DirectItemId)>();
            var toMarkConfirmed = new List<int>();

            foreach (var idx in distinctIndexes)
            {
                if (!IsValidOnceAutoRewardIndex(idx))
                {
                    await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Invalid once auto-reward index {idx}.", ct);
                    return;
                }

                if (rec.OnceAutoRewardCheckMap.TryGetValue(idx, out var alreadyChecked))
                {
                    if (!alreadyChecked)
                        toMarkConfirmed.Add(idx);
                    continue;
                }

                if (!TryResolveEligibleOnceReward(idx, rec.TotalPullCount, rewardMeta, typeRule, out var rewardId, out var directItemId))
                {
                    await SendErrorAsync(
                        ctx,
                        CODE.ErrCommonParamInvalid,
                        $"Once auto-reward index {idx} is not unlocked for pool '{pool.Id}' (pulls={rec.TotalPullCount}).",
                        ct);
                    return;
                }

                toGrantAndConfirm.Add((idx, rewardId, directItemId));
            }

            var outbox = new List<IMessage>();
            if (toGrantAndConfirm.Count > 0)
            {
                var sourceType = pool.GachaType == 0 ? RewardSourceGachaCharacterExtra : RewardSourceGachaWeaponExtra;
                var toastId = NextToastId();
                var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = toastId };
                outbox.Add(new SC_REWARD_TOAST_BEGIN
                {
                    RewardSourceType = sourceType,
                    RewardToastInstId = toastId
                });

                foreach (var (idx, rewardId, directItemId) in toGrantAndConfirm)
                {
                    rec.OnceAutoRewardCheckMap[idx] = true;
                    if (!string.IsNullOrEmpty(rewardId))
                    {
                        var items = await GrantRewardIdToCanonicalDepotAsync(ctx, rewardId, outbox, ct);
                        foreach (var (id, count) in items)
                            toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = id, Count = count });
                    }
                    else if (!string.IsNullOrEmpty(directItemId))
                    {
                        var items = await GrantItemToCanonicalDepotAsync(ctx, directItemId, 1, outbox, ct);
                        foreach (var (id, count) in items)
                            toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = id, Count = count });
                    }
                }

                outbox.Add(toastEnd);
            }

            foreach (var idx in toMarkConfirmed)
                rec.OnceAutoRewardCheckMap[idx] = true;

            outbox.Add(BuildPoolRoleDataUpdateMessage(pool, rec, cat));
            await FlushOutboxAndSaveAsync(ctx, outbox, rollbackSnapshot, ct);
            return;
        }

        if (req.GachaRewardType == GACHA_CONFIRM_REWARD_TYPE.GcrtIntervalReward)
        {
            var toGrantAndConfirm = new List<(int Round, string RewardId)>();
            var toMarkConfirmed = new List<int>();

            foreach (var round in distinctIndexes)
            {
                if (round <= 0)
                {
                    await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Invalid interval reward round {round}.", ct);
                    return;
                }

                if (rec.IntervalAutoRewardCheckMap.TryGetValue(round, out var alreadyChecked))
                {
                    if (!alreadyChecked)
                        toMarkConfirmed.Add(round);
                    continue;
                }

                if (!TryResolveEligibleIntervalReward(round, rec.TotalPullCount, rewardMeta, typeRule, out var rewardId))
                {
                    await SendErrorAsync(
                        ctx,
                        CODE.ErrCommonParamInvalid,
                        $"Interval auto-reward round {round} is not unlocked for pool '{pool.Id}' (pulls={rec.TotalPullCount}).",
                        ct);
                    return;
                }

                toGrantAndConfirm.Add((round, rewardId));
            }

            var outbox = new List<IMessage>();
            if (toGrantAndConfirm.Count > 0)
            {
                var sourceType = pool.GachaType == 0 ? RewardSourceGachaCharacterExtra : RewardSourceGachaWeaponExtra;
                var toastId = NextToastId();
                var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = toastId };
                outbox.Add(new SC_REWARD_TOAST_BEGIN
                {
                    RewardSourceType = sourceType,
                    RewardToastInstId = toastId
                });

                foreach (var (round, rewardId) in toGrantAndConfirm)
                {
                    rec.IntervalAutoRewardCheckMap[round] = true;
                    var items = await GrantRewardIdToCanonicalDepotAsync(ctx, rewardId, outbox, ct);
                    foreach (var (id, count) in items)
                        toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = id, Count = count });
                }

                outbox.Add(toastEnd);
            }

            foreach (var round in toMarkConfirmed)
                rec.IntervalAutoRewardCheckMap[round] = true;

            outbox.Add(BuildPoolRoleDataUpdateMessage(pool, rec, cat));
            await FlushOutboxAndSaveAsync(ctx, outbox, rollbackSnapshot, ct);
            return;
        }

        await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Unsupported confirm reward type {(int)req.GachaRewardType}.", ct);
    }

    public async Task OnClaimCumulativeRewardAsync(
        PlayerSessionContext ctx,
        CS_GACHA_CLAIM_CUMULATIVE_REWARD_REQ req,
        CancellationToken ct)
    {
        var pool = FindStrictPool(ctx.Assets.GachaConfig, req.GachaPoolId, req.GachaType);
        if (pool is null)
        {
            await SendErrorAsync(ctx, CODE.ErrGachaPoolNotOpen, $"Invalid gacha pool '{req.GachaPoolId}' (type={req.GachaType}).", ct);
            return;
        }

        if (req.RewardIndexes.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No cumulative reward indexes specified.", ct);
            return;
        }

        var rewardMeta = GetRewardMeta(ctx.Assets, pool);
        var typeRule = GetPoolTypeRule(pool.GachaType, pool.PoolType);
        var cumulativeRewardIds = rewardMeta.CumulativeRewardIds;
        var cumulativeThresholds = typeRule.CumulativeRewardsPullCount;

        if (cumulativeRewardIds.Count == 0 || cumulativeThresholds.Length == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Pool '{pool.Id}' has no cumulative rewards.", ct);
            return;
        }

        var rollbackSnapshot = CaptureRollbackSnapshot(ctx.Player);
        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
        EnsureRecordCollections(rec);

        var distinctIndexes = DeduplicateIndexes(req.RewardIndexes);
        var toClaim = new List<(int Index, string RewardId)>();

        foreach (var idx in distinctIndexes)
        {
            if (idx < 0 || idx >= cumulativeRewardIds.Count || idx >= cumulativeThresholds.Length)
            {
                await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Cumulative reward index {idx} out of range for pool '{pool.Id}'.", ct);
                return;
            }

            if (rec.TotalPullCount < cumulativeThresholds[idx])
            {
                await SendErrorAsync(
                    ctx,
                    CODE.ErrCommonParamInvalid,
                    $"Need {cumulativeThresholds[idx]} pulls to claim cumulative reward {idx} on '{pool.Id}' (have {rec.TotalPullCount}).",
                    ct);
                return;
            }

            if (rec.CumulativeRewardList.Contains(idx))
                continue;

            toClaim.Add((idx, cumulativeRewardIds[idx]));
        }

        if (toClaim.Count == 0)
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, $"Requested cumulative reward(s) on '{pool.Id}' already claimed.", ct);
            return;
        }

        var outbox = new List<IMessage>();
        var toastId = NextToastId();
        var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = toastId };
        outbox.Add(new SC_REWARD_TOAST_BEGIN
        {
            RewardSourceType = RewardSourceGachaCharCumulative,
            RewardToastInstId = toastId
        });

        foreach (var (_, rewardId) in toClaim)
        {
            var granted = await GrantRewardIdToCanonicalDepotAsync(ctx, rewardId, outbox, ct);
            foreach (var (id, count) in granted)
                toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = id, Count = count });
        }

        foreach (var (idx, _) in toClaim)
            rec.CumulativeRewardList.Add(idx);
        rec.CumulativeRewardList.Sort();

        outbox.Add(toastEnd);

        if (pool.GachaType == 0 &&
            pool.PoolType == 1 &&
            typeRule.MaxPullCount > 0 &&
            rec.TotalPullCount >= typeRule.MaxPullCount &&
            rec.CumulativeRewardList.Count >= cumulativeRewardIds.Count)
        {
            rec.IsClosed = true;
            rec.PersonalCloseReason = PersonalCloseReasonBeginnerComplete;
        }

        outbox.Add(BuildPoolRoleDataUpdateMessage(pool, rec, cat));
        await FlushOutboxAndSaveAsync(ctx, outbox, rollbackSnapshot, ct);

        _logger.LogInformation(
            "UID {Uid}: claimed cumulative reward(s) [{Indexes}] on pool '{PoolId}' (pulls={Pulls}).",
            ctx.Uid, string.Join(',', toClaim.Select(x => x.Index)), pool.Id, rec.TotalPullCount);
    }

    public async Task OnSelectChoicePackAsync(
        PlayerSessionContext ctx,
        CS_GACHA_SELECT_CHOICE_PACK_REQ req,
        CancellationToken ct)
    {
        var pool = FindStrictPool(ctx.Assets.GachaConfig, req.GachaPoolId, req.GachaType);
        if (pool is null)
        {
            await SendErrorAsync(ctx, CODE.ErrGachaPoolNotOpen, $"Invalid gacha pool '{req.GachaPoolId}' (type={req.GachaType}).", ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(req.SelectItemId))
        {
            await SendErrorAsync(ctx, CODE.ErrCommonParamInvalid, "No choice pack item selected.", ct);
            return;
        }

        var rollbackSnapshot = CaptureRollbackSnapshot(ctx.Player);
        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
        EnsureRecordCollections(rec);

        BackfillHistoricalMilestones(pool, rec);

        if (rec.ChoicePackCount <= 0)
        {
            var typeRule = GetPoolTypeRule(pool.GachaType, pool.PoolType);
            await SendErrorAsync(
                ctx,
                CODE.ErrCommonParamInvalid,
                $"No choice pack available on pool '{pool.Id}' (pulls={rec.TotalPullCount}, required={typeRule.ChoicePackPullCount}).",
                ct);
            return;
        }

        var selectedId = req.SelectItemId.Trim();
        if (pool.GachaType == 0)
        {
            selectedId = DefaultPlayerFactory.NormalizeEndminTemplateId(selectedId);
            if (!IsValidChoicePackCandidate(pool, selectedId) ||
                !ctx.Assets.CharStrToNum.ContainsKey(selectedId) ||
                !ctx.Assets.Characters.ContainsKey(selectedId))
            {
                await SendErrorAsync(
                    ctx,
                    CODE.ErrCommonParamInvalid,
                    $"Character '{req.SelectItemId}' is not a valid choice pack candidate for pool '{pool.Id}'.",
                    ct);
                return;
            }
        }
        else
        {
            if (!IsValidChoicePackCandidate(pool, selectedId) ||
                !ctx.Assets.ItemStrToNum.ContainsKey(selectedId) ||
                !ctx.Assets.Weapons.ContainsKey(selectedId))
            {
                await SendErrorAsync(
                    ctx,
                    CODE.ErrCommonParamInvalid,
                    $"Weapon '{req.SelectItemId}' is not a valid choice pack candidate for pool '{pool.Id}'.",
                    ct);
                return;
            }
        }

        var outbox = new List<IMessage>();
        var toastId = NextToastId();
        var toastEnd = new SC_REWARD_TOAST_END { RewardToastInstId = toastId };
        outbox.Add(new SC_REWARD_TOAST_BEGIN
        {
            RewardSourceType = RewardSourceGachaCharChoicePack,
            RewardToastInstId = toastId
        });

        if (pool.GachaType == 0)
        {
            var grant = await GrantGachaCharacterAsync(ctx, selectedId, includeWeaponCoin: false, outbox, ct);
            foreach (var (id, count) in grant.VirtualItems)
                toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = id, Count = count });
        }
        else
        {
            var granted = await GrantGachaWeaponAsync(ctx, selectedId, outbox, ct);
            if (granted.Granted)
                toastEnd.RewardVirtualList.Add(new REWARD_ITEM { Id = selectedId, Count = 1 });
        }

        rec.ChoicePackCount--;
        rec.OnceAutoRewardCheckMap[(int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexChoicePack] = true;
        rec.SelectedChoicePackItems.Add(selectedId);

        outbox.Add(toastEnd);
        outbox.Add(BuildPoolRoleDataUpdateMessage(pool, rec, cat));
        await FlushOutboxAndSaveAsync(ctx, outbox, rollbackSnapshot, ct);

        _logger.LogInformation(
            "UID {Uid}: selected choice pack item '{ItemId}' on pool '{PoolId}' (remaining={Remaining}).",
            ctx.Uid, selectedId, pool.Id, rec.ChoicePackCount);
    }

    private async Task ExecutePullsAsync(
        PlayerSessionContext ctx,
        int pullTimes,
        string poolId,
        int gachaType,
        bool isFree,
        CancellationToken ct)
    {
        var gachaCfg = ctx.Assets.GachaConfig;
        var pool = FindStrictPool(gachaCfg, poolId, gachaType);
        if (pool is null)
        {
            await SendErrorAsync(ctx, CODE.ErrGachaPoolNotOpen, $"Invalid gacha pool '{poolId}' (type={gachaType}).", ct);
            return;
        }

        var rates = gachaCfg.RatesFor(pool.GachaType);
        var rollbackSnapshot = CaptureRollbackSnapshot(ctx.Player);
        var rec = ctx.Player.Gacha.GetOrAddPool(pool.Id);
        var cat = ctx.Player.Gacha.GetOrAddCategory(pool.GachaType, pool.PoolType);
        EnsureRecordCollections(rec);
        BackfillHistoricalMilestones(pool, rec);

        if (rec.IsClosed)
        {
            await SendErrorAsync(ctx, CODE.ErrGachaPoolPersonalClosed, $"Gacha pool '{pool.Id}' is personally closed.", ct);
            return;
        }

        var rewardMeta = GetRewardMeta(ctx.Assets, pool);
        var typeRule = GetPoolTypeRule(pool.GachaType, pool.PoolType);

        if (typeRule.MaxPullCount > 0 && rec.TotalPullCount + pullTimes > typeRule.MaxPullCount)
        {
            await SendErrorAsync(
                ctx,
                CODE.ErrGachaPoolPersonalClosed,
                $"Gacha pool '{pool.Id}' pull limit ({typeRule.MaxPullCount}) exceeded (current={rec.TotalPullCount}, requested={pullTimes}).",
                ct);
            return;
        }

        if (isFree)
        {
            if (rec.FreeTenPullCount <= 0)
            {
                await SendErrorAsync(ctx, CODE.ErrGachaPoolFreeTenPullNotEnough, $"No free ten-pull available on '{pool.Id}'.", ct);
                return;
            }

            rec.FreeTenPullCount--;
            foreach (var onceIdx in FreeTenPullOnceIndexes)
            {
                if (!rec.OnceAutoRewardCheckMap.ContainsKey(onceIdx))
                {
                    rec.OnceAutoRewardCheckMap[onceIdx] = true;
                    break;
                }
            }
        }

        var outbox = new List<IMessage>();
        var pullUpCount = 0;
        var pullStar6Count = 0;
        var pullStar5Count = 0;

        var pullResult = new SC_GACHA_SYNC_PULL_RESULT
        {
            GachaType = pool.GachaType,
            GachaPoolId = pool.Id
        };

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

            var finalResult = new SCD_GACHA_FINAL_RESULT
            {
                ItemId = itemId,
                RewardItemId = "",
                IsNew = false,
                FirstGotRewardId = ""
            };

            if (pool.GachaType == 0)
            {
                var grant = await GrantGachaCharacterAsync(ctx, itemId, includeWeaponCoin: true, outbox, ct);
                finalResult.IsNew = grant.IsNew;
                finalResult.RewardItemId = grant.RewardItemId;
                foreach (var rid in grant.RewardIds)
                    finalResult.RewardIds.Add(rid);
            }
            else
            {
                var grant = await GrantGachaWeaponAsync(ctx, itemId, outbox, ct);
                finalResult.IsNew = grant.IsNew;
            }

            if (!string.IsNullOrEmpty(rewardMeta.BonusRewardIdEveryPull))
            {
                await GrantRewardIdToCanonicalDepotAsync(ctx, rewardMeta.BonusRewardIdEveryPull, outbox, ct);
                finalResult.RewardIds.Add(rewardMeta.BonusRewardIdEveryPull);
            }

            pullResult.OriResultIds.Add(itemId);
            pullResult.FinalResults.Add(finalResult);
        }

        await ProcessPullMilestoneAutoRewardsAsync(ctx, pool, rec, rewardMeta, typeRule, outbox, ct);

        pullResult.UpGotCount = pullUpCount;
        pullResult.Star6GotCount = pullStar6Count;
        pullResult.Star5GotCount = pullStar5Count;

        outbox.Add(pullResult);
        outbox.Add(BuildPoolRoleDataUpdateMessage(pool, rec, cat));
        await FlushOutboxAndSaveAsync(ctx, outbox, rollbackSnapshot, ct);
    }

    private async Task ProcessPullMilestoneAutoRewardsAsync(
        PlayerSessionContext ctx,
        GachaPoolConfig pool,
        GachaPoolRecord rec,
        GachaPoolRewardMeta rewardMeta,
        GachaPoolTypeRule typeRule,
        List<IMessage> outbox,
        CancellationToken ct)
    {
        // 1 & 2. Free ten-pull milestones & Standard 300-pull Choice Pack milestone
        BackfillHistoricalMilestones(pool, rec);

        // 3. Testimonial once auto-reward (60 pulls on Special -> introletter)
        var testimonialIdx = (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial;
        if (typeRule.TestimonialPullCount > 0 &&
            !string.IsNullOrEmpty(rewardMeta.TestimonialRewardItemId) &&
            rec.TotalPullCount >= typeRule.TestimonialPullCount &&
            !rec.OnceAutoRewardCheckMap.ContainsKey(testimonialIdx))
        {
            await GrantItemToCanonicalDepotAsync(ctx, rewardMeta.TestimonialRewardItemId, 1, outbox, ct);
            rec.OnceAutoRewardCheckMap[testimonialIdx] = false;
        }

        // 4. OnceRewardId (60 pulls on Joint)
        var once1Idx = (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId;
        if (typeRule.OnceRewardIdPullCount > 0 &&
            !string.IsNullOrEmpty(rewardMeta.OnceRewardId) &&
            rec.TotalPullCount >= typeRule.OnceRewardIdPullCount &&
            !rec.OnceAutoRewardCheckMap.ContainsKey(once1Idx))
        {
            await GrantRewardIdToCanonicalDepotAsync(ctx, rewardMeta.OnceRewardId, outbox, ct);
            rec.OnceAutoRewardCheckMap[once1Idx] = false;
        }

        // 5. OnceRewardId2 (120 pulls on Joint)
        var once2Idx = (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId2;
        if (typeRule.OnceRewardId2PullCount > 0 &&
            !string.IsNullOrEmpty(rewardMeta.OnceRewardId2) &&
            rec.TotalPullCount >= typeRule.OnceRewardId2PullCount &&
            !rec.OnceAutoRewardCheckMap.ContainsKey(once2Idx))
        {
            await GrantRewardIdToCanonicalDepotAsync(ctx, rewardMeta.OnceRewardId2, outbox, ct);
            rec.OnceAutoRewardCheckMap[once2Idx] = false;
        }

        // 6. Interval auto-rewards (240/480... on Special/Joint/Rerun; 100/180/260... on Weapon pools)
        if (typeRule.IntervalAutoRewardPerPullCount > 0 && rewardMeta.IntervalAutoRewardIds.Count > 0)
        {
            for (var round = 1; ; round++)
            {
                var threshold = typeRule.IntervalAutoRewardStartPullCount + (long)round * typeRule.IntervalAutoRewardPerPullCount;
                if (rec.TotalPullCount < threshold)
                    break;

                if (rec.IntervalAutoRewardCheckMap.ContainsKey(round))
                    continue;

                var rewardId = rewardMeta.IntervalAutoRewardIds[(round - 1) % rewardMeta.IntervalAutoRewardIds.Count];
                await GrantRewardIdToCanonicalDepotAsync(ctx, rewardId, outbox, ct);
                rec.IntervalAutoRewardCheckMap[round] = false;
            }
        }
    }

    private async Task<CharGrantResult> GrantGachaCharacterAsync(
        PlayerSessionContext ctx,
        string itemId,
        bool includeWeaponCoin,
        List<IMessage> outbox,
        CancellationToken ct)
    {
        var canonicalCharId = DefaultPlayerFactory.NormalizeEndminTemplateId(itemId);
        var charIdNum = ctx.Assets.CharStrToNum.TryGetValue(canonicalCharId, out var cid) ? cid : 0;
        var rarity = ctx.Assets.Characters.TryGetValue(canonicalCharId, out var charData) ? (int)charData.Rarity : 6;
        var existing = charIdNum != 0 ? ctx.Player.CharBag.FindByTemplateId(charIdNum) : null;

        var rewardIds = new List<string>();
        var virtualItems = new List<(string Id, long Count)>();
        var rewardItemId = "";
        var isNew = false;

        if (existing is null && charIdNum != 0)
        {
            isNew = true;
            var added = await _inventoryService.GrantCharacterAsync(
                ctx.Player,
                liveCtx: null,
                ctx.Assets,
                canonicalCharId,
                level: 1,
                potentialLevel: 0,
                ct);
            if (added is not null)
            {
                virtualItems.Add((canonicalCharId, 1));
                var weapon = ctx.Player.ItemBag.FindWeapon(added.WeaponInstId);
                if (weapon is not null)
                {
                    var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                    depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, added.ObjId, ctx.Assets));
                    var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                    scopeMod.Depot[1] = depotMod;
                    outbox.Add(scopeMod);
                }

                var charInfo = CharPacketBuilder.BuildCharInfo(added, ctx.Assets, includeTalents: true);
                if (charInfo is not null)
                {
                    outbox.Add(new SC_CHAR_BAG_ADD_CHAR
                    {
                        Char = charInfo,
                        ScopeName = 1
                    });
                }
            }
        }
        else if (existing is not null)
        {
            string? tokenId = null;
            if (ctx.Assets.Extracted.CharPotentials.TryGetValue(canonicalCharId, out var potEntry) &&
                !string.IsNullOrWhiteSpace(potEntry.FirstItemId))
            {
                tokenId = potEntry.FirstItemId;
            }

            var remainingPotentialSlots = Math.Max(0, 5 - (int)existing.PotentialLevel);
            var heldTokens = string.IsNullOrEmpty(tokenId) ? 0 : GetTotalStackableItemCount(ctx.Player, tokenId);

            if (!string.IsNullOrEmpty(tokenId) && heldTokens < remainingPotentialSlots)
            {
                var grantedToken = await GrantItemToCanonicalDepotAsync(ctx, tokenId, 1, outbox, ct);
                rewardItemId = tokenId;
                virtualItems.AddRange(grantedToken);
            }
            else
            {
                var convertRewardId = rarity switch
                {
                    >= 6 => "reward_star6_potential_convert",
                    5 => "reward_star5_potential_convert",
                    _ => "reward_star4_potential_convert"
                };
                var grantedConvert = await GrantRewardIdToCanonicalDepotAsync(ctx, convertRewardId, outbox, ct);
                rewardIds.Add(convertRewardId);
                if (grantedConvert.Count > 0)
                    rewardItemId = grantedConvert[0].Id;
                virtualItems.AddRange(grantedConvert);
            }

            var charTicketRewardId = rarity switch
            {
                >= 6 => "reward_6starChar_charTicket",
                5 => "reward_5starChar_charTicket",
                _ => null
            };
            if (!string.IsNullOrEmpty(charTicketRewardId))
            {
                var grantedTickets = await GrantRewardIdToCanonicalDepotAsync(ctx, charTicketRewardId, outbox, ct);
                rewardIds.Add(charTicketRewardId);
                virtualItems.AddRange(grantedTickets);
            }
        }

        if (includeWeaponCoin)
        {
            var weaponCoinRewardId = rarity switch
            {
                >= 6 => "reward_6starChar_weaponCoin",
                5 => "reward_5starChar_weaponCoin",
                _ => "reward_4starChar_weaponCoin"
            };
            var grantedCoins = await GrantRewardIdToCanonicalDepotAsync(ctx, weaponCoinRewardId, outbox, ct);
            rewardIds.Add(weaponCoinRewardId);
            virtualItems.AddRange(grantedCoins);
        }

        return new CharGrantResult(isNew, rewardItemId, rewardIds, virtualItems);
    }

    private async Task<(bool Granted, bool IsNew)> GrantGachaWeaponAsync(
        PlayerSessionContext ctx,
        string weaponTemplateStrId,
        List<IMessage> outbox,
        CancellationToken ct)
    {
        if (!ctx.Assets.ItemStrToNum.TryGetValue(weaponTemplateStrId, out var weaponTmplId) || weaponTmplId == 0)
            return (false, false);

        var isNew = !ctx.Player.ItemBag.HasWeaponTemplate(weaponTmplId);
        var weapon = await _inventoryService.GrantWeaponAsync(
            ctx.Player,
            liveCtx: null,
            ctx.Assets,
            weaponTemplateStrId,
            level: 1,
            breakthroughLv: 0,
            refineLv: 0,
            ct);
        if (weapon is not null)
        {
            var depotMod = new SCD_ITEM_DEPOT_MODIFY();
            depotMod.InstList.Add(CharPacketBuilder.BuildWeaponGrid(weapon, equipCharObjId: 0, ctx.Assets));
            var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
            scopeMod.Depot[1] = depotMod;
            outbox.Add(scopeMod);
        }
        return (weapon is not null, isNew);
    }

    private async Task<List<(string Id, long Count)>> GrantRewardIdToCanonicalDepotAsync(
        PlayerSessionContext ctx,
        string? rewardId,
        List<IMessage> outbox,
        CancellationToken ct)
    {
        var granted = new List<(string Id, long Count)>();
        if (string.IsNullOrWhiteSpace(rewardId))
            return granted;

        if (!ctx.Assets.Extracted.Rewards.TryGetValue(rewardId, out var reward) || reward.ItemBundles is null)
            return granted;

        foreach (var bundle in reward.ItemBundles)
        {
            if (string.IsNullOrWhiteSpace(bundle.Id) || bundle.Count <= 0)
                continue;
            var sub = await GrantItemToCanonicalDepotAsync(ctx, bundle.Id, bundle.Count, outbox, ct);
            granted.AddRange(sub);
        }

        return granted;
    }

    private async Task<List<(string Id, long Count)>> GrantItemToCanonicalDepotAsync(
        PlayerSessionContext ctx,
        string itemId,
        long count,
        List<IMessage> outbox,
        CancellationToken ct)
    {
        var granted = new List<(string Id, long Count)>();
        if (string.IsNullOrWhiteSpace(itemId) || count <= 0)
            return granted;

        if (itemId == "item_adventureexp" || itemId == "item_adventure_exp" || itemId == "item_player_exp")
        {
            var adv = ctx.Player.Adventure;
            var prevLevel = adv.Level;
            var prevMaxStamina = adv.MaxStamina;
            var prevUnlockWl = adv.UnlockWorldLevel;

            await _inventoryService.AddAdventureExpAsync(ctx.Player, liveCtx: null, ctx.Assets, count, ct);
            outbox.Add(new SC_ADVENTURE_LEVEL_MODIFY { Level = adv.Level, Exp = adv.Exp });
            if (adv.Level != prevLevel)
            {
                var b = ctx.Player.Base;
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
            granted.Add((itemId, count));
            return granted;
        }

        if (ctx.Assets.Extracted.Items.TryGetValue(itemId, out var itemEntry))
        {
            if (itemEntry.Type == 6)
            {
                var n = Math.Min(count, 50);
                for (var i = 0; i < n; i++)
                {
                    var equip = await _inventoryService.GrantEquipAsync(ctx.Player, liveCtx: null, ctx.Assets, itemId, ct);
                    if (equip is not null)
                    {
                        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                        depotMod.InstList.Add(CharPacketBuilder.BuildEquipGrid(equip, equipCharObjId: 0, ctx.Assets));
                        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        scopeMod.Depot[3] = depotMod;
                        outbox.Add(scopeMod);
                    }
                }
                granted.Add((itemId, n));
                return granted;
            }

            if (itemEntry.Type == 19)
            {
                var n = Math.Min(count, 50);
                for (var i = 0; i < n; i++)
                {
                    var gem = await _inventoryService.GrantGemAsync(ctx.Player, liveCtx: null, ctx.Assets, itemId, ct: ct);
                    if (gem is not null)
                    {
                        var depotMod = new SCD_ITEM_DEPOT_MODIFY();
                        depotMod.InstList.Add(CharPacketBuilder.BuildGemGrid(gem, attachWeaponId: 0, ctx.Assets));
                        var scopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
                        scopeMod.Depot[2] = depotMod;
                        outbox.Add(scopeMod);
                    }
                }
                granted.Add((itemId, n));
                return granted;
            }

            if (itemEntry.Type == 5)
            {
                var n = Math.Min(count, 50);
                for (var i = 0; i < n; i++)
                    await GrantGachaWeaponAsync(ctx, itemId, outbox, ct);
                granted.Add((itemId, n));
                return granted;
            }
        }

        if (ctx.Assets.Weapons.ContainsKey(itemId))
        {
            var n = Math.Min(count, 50);
            for (var i = 0; i < n; i++)
                await GrantGachaWeaponAsync(ctx, itemId, outbox, ct);
            granted.Add((itemId, n));
            return granted;
        }

        if (ctx.Assets.Characters.ContainsKey(itemId) && ctx.Assets.CharSkillMap.ContainsKey(itemId))
        {
            var charGrant = await GrantGachaCharacterAsync(ctx, itemId, includeWeaponCoin: false, outbox, ct);
            granted.AddRange(charGrant.VirtualItems);
            return granted;
        }

        var canonicalDepot = ctx.Assets.ResolveCanonicalItemDepot(itemId);
        if (canonicalDepot == 0)
        {
            var nextAmount = await _inventoryService.AddMoneyAsync(ctx.Player, liveCtx: null, itemId, count, ct);
            outbox.Add(new SC_WALLET_SYNC_MONEY
            {
                Id = itemId,
                Amount = nextAmount,
                OpAmount = count
            });
            granted.Add((itemId, count));
            return granted;
        }

        var targetDepot = canonicalDepot > 3 ? canonicalDepot : InventoryService.DefaultStackableDepotType;
        var addCount = (int)Math.Min(count, int.MaxValue);
        var nextItemCount = await _inventoryService.AddStackableItemAsync(ctx.Player, liveCtx: null, itemId, addCount, targetDepot, ct);
        var stackMod = new SCD_ITEM_DEPOT_MODIFY();
        stackMod.Items[itemId] = nextItemCount;
        var stackScopeMod = new SC_ITEM_BAG_SCOPE_MODIFY { ScopeName = 1 };
        stackScopeMod.Depot[targetDepot] = stackMod;
        outbox.Add(stackScopeMod);
        granted.Add((itemId, addCount));
        return granted;
    }

    private static async Task FlushOutboxAndSaveAsync(
        PlayerSessionContext ctx,
        List<IMessage> outbox,
        byte[] rollbackSnapshot,
        CancellationToken ct)
    {
        try
        {
            await ctx.SaveAsync(ct);
        }
        catch
        {
            RestoreRollbackSnapshot(ctx.Player, rollbackSnapshot);
            throw;
        }

        await ctx.SendCommittedBatchAsync(outbox, ct);
    }

    private static void BackfillHistoricalMilestones(GachaPoolConfig pool, GachaPoolRecord rec)
    {
        EnsureRecordCollections(rec);
        var typeRule = GetPoolTypeRule(pool.GachaType, pool.PoolType);

        if (rec.FreeTenPullCount < 0)
            rec.FreeTenPullCount = 0;

        var eligibleFreeTenCount = 0;
        var eligibleFreeTenMask = 0;
        var ungrantedFreeTenMask = 0;

        for (var slot = 0; slot < typeRule.FreeTenPullRewardPullCount.Length; slot++)
        {
            var threshold = typeRule.FreeTenPullRewardPullCount[slot];
            if (threshold <= 0 || rec.TotalPullCount < threshold)
                continue;

            eligibleFreeTenCount++;
            var bit = 1 << slot;
            eligibleFreeTenMask |= bit;
            if ((rec.FreeTenPullGrantedMask & bit) == 0)
                ungrantedFreeTenMask |= bit;
        }

        if (ungrantedFreeTenMask != 0)
        {
            rec.FreeTenPullGrantedMask |= eligibleFreeTenMask;
            var usedFreeTenPulls = 0;
            var slotLimit = Math.Min(typeRule.FreeTenPullRewardPullCount.Length, FreeTenPullOnceIndexes.Length);
            for (var slot = 0; slot < slotLimit; slot++)
            {
                if (rec.OnceAutoRewardCheckMap.TryGetValue(FreeTenPullOnceIndexes[slot], out var checkedFlag) && checkedFlag)
                    usedFreeTenPulls++;
            }

            // Account for both consumed slots and any existing unspent FreeTenPullCount so missing/null
            // FreeTenPullGrantedMask never duplicates historical entitlements.
            var expectedRemaining = Math.Max(0, eligibleFreeTenCount - usedFreeTenPulls);
            if (rec.FreeTenPullCount < expectedRemaining)
                rec.FreeTenPullCount = expectedRemaining;
        }

        if (rec.ChoicePackCount < 0)
            rec.ChoicePackCount = 0;

        if (typeRule.ChoicePackPullCount > 0 &&
            !rec.ChoicePackGranted &&
            rec.TotalPullCount >= typeRule.ChoicePackPullCount)
        {
            rec.ChoicePackGranted = true;
            var choiceIdx = (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexChoicePack;
            var alreadySelected = rec.SelectedChoicePackItems.Count > 0 ||
                                  (rec.OnceAutoRewardCheckMap.TryGetValue(choiceIdx, out var cpChecked) && cpChecked);
            if (!alreadySelected && rec.ChoicePackCount <= 0)
                rec.ChoicePackCount = 1;
        }
    }

    internal static SCD_GACHA_POOL_ROLE_DATA BuildPoolRoleData(GachaPoolConfig pool, GachaPoolRecord rec)
    {
        BackfillHistoricalMilestones(pool, rec);

        var roleData = new SCD_GACHA_POOL_ROLE_DATA
        {
            GachaPoolId = pool.Id,
            IsClosed = rec.IsClosed,
            PersonalCloseReason = rec.PersonalCloseReason,
            TotalPullCount = rec.TotalPullCount,
            HardGuaranteeProgress = rec.HardGuaranteeProgress,
            SoftGuaranteeProgress = rec.SoftGuaranteeProgress,
            Star5SoftGuaranteeProgress = rec.Star5SoftGuaranteeProgress,
            UpGotCount = rec.UpGotCount,
            TimestampToClose = 0,
            FreeTenPullCount = rec.FreeTenPullCount,
            ChoicePackCount = rec.ChoicePackCount,
            Star6GotCount = rec.Star6GotCount,
            GachaPoolVersion = rec.Version,
            GachaPoolVersionConfirmed = rec.VersionConfirmed
        };

        if (rec.CumulativeRewardList is { Count: > 0 })
        {
            foreach (var idx in rec.CumulativeRewardList)
                roleData.CumulativeRewardList.Add(idx);
        }

        if (rec.OnceAutoRewardCheckMap is { Count: > 0 })
        {
            foreach (var (key, confirmed) in rec.OnceAutoRewardCheckMap)
                roleData.OnceAutoRewardCheckMap[key] = confirmed;
        }

        if (rec.IntervalAutoRewardCheckMap is { Count: > 0 })
        {
            foreach (var (key, confirmed) in rec.IntervalAutoRewardCheckMap)
                roleData.IntervalAutoRewardCheckMap[key] = confirmed;
        }

        return roleData;
    }

    private static SC_GACHA_MODIFY_POOL_ROLE_DATA BuildPoolRoleDataUpdateMessage(
        GachaPoolConfig pool,
        GachaPoolRecord rec,
        GachaCategoryRecord cat) =>
        new()
        {
            GachaType = pool.GachaType,
            GachaPoolId = pool.Id,
            GachaPoolRoleData = BuildPoolRoleData(pool, rec),
            GachaPoolCategoryRoleData = new SCD_GACHA_POOL_CATEGORY_ROLE_DATA
            {
                GachaPoolType = cat.GachaPoolType,
                TotalPullCount = cat.TotalPullCount,
                SoftGuaranteeProgress = cat.SoftGuaranteeProgress,
                Star5SoftGuaranteeProgress = cat.Star5SoftGuaranteeProgress,
                Star6GotCount = cat.Star6GotCount
            }
        };

    private static ValueTask SendErrorAsync(PlayerSessionContext ctx, CODE code, string details, CancellationToken ct) =>
        ctx.SendAsync(new SC_NTF_ERROR_CODE
        {
            ErrorCode = (int)code,
            Details = details
        }, ct);

    private static GachaPoolConfig? FindStrictPool(GachaConfigData gachaCfg, string poolId, int gachaType)
    {
        if (string.IsNullOrWhiteSpace(poolId))
            return null;
        var pool = gachaCfg.FindPool(poolId);
        return pool is not null && pool.GachaType == gachaType ? pool : null;
    }

    private static bool IsValidChoicePackCandidate(GachaPoolConfig pool, string itemId) =>
        pool.Star6Candidates.Contains(itemId, StringComparer.Ordinal) ||
        pool.FeaturedIds.Contains(itemId, StringComparer.Ordinal);

    private static bool IsValidOnceAutoRewardIndex(int idx) =>
        idx is >= (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull
            and <= (int)CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexFreeTenPull3;

    private static bool TryResolveEligibleOnceReward(
        int idx,
        int totalPullCount,
        GachaPoolRewardMeta rewardMeta,
        GachaPoolTypeRule typeRule,
        out string? rewardId,
        out string? directItemId)
    {
        rewardId = null;
        directItemId = null;

        switch ((CHAR_GACHA_ONCE_AUTO_REWARD_INDEX)idx)
        {
            case CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexTestimonial:
                if (typeRule.TestimonialPullCount > 0 &&
                    !string.IsNullOrEmpty(rewardMeta.TestimonialRewardItemId) &&
                    totalPullCount >= typeRule.TestimonialPullCount)
                {
                    directItemId = rewardMeta.TestimonialRewardItemId;
                    return true;
                }
                return false;

            case CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId:
                if (typeRule.OnceRewardIdPullCount > 0 &&
                    !string.IsNullOrEmpty(rewardMeta.OnceRewardId) &&
                    totalPullCount >= typeRule.OnceRewardIdPullCount)
                {
                    rewardId = rewardMeta.OnceRewardId;
                    return true;
                }
                return false;

            case CHAR_GACHA_ONCE_AUTO_REWARD_INDEX.CgoarIndexOnceRewardId2:
                if (typeRule.OnceRewardId2PullCount > 0 &&
                    !string.IsNullOrEmpty(rewardMeta.OnceRewardId2) &&
                    totalPullCount >= typeRule.OnceRewardId2PullCount)
                {
                    rewardId = rewardMeta.OnceRewardId2;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    private static bool TryResolveEligibleIntervalReward(
        int round,
        int totalPullCount,
        GachaPoolRewardMeta rewardMeta,
        GachaPoolTypeRule typeRule,
        out string rewardId)
    {
        rewardId = "";
        if (round <= 0 ||
            typeRule.IntervalAutoRewardPerPullCount <= 0 ||
            rewardMeta.IntervalAutoRewardIds.Count == 0)
        {
            return false;
        }

        var threshold = typeRule.IntervalAutoRewardStartPullCount + (long)round * typeRule.IntervalAutoRewardPerPullCount;
        if (totalPullCount < threshold)
            return false;

        rewardId = rewardMeta.IntervalAutoRewardIds[(round - 1) % rewardMeta.IntervalAutoRewardIds.Count];
        return !string.IsNullOrEmpty(rewardId);
    }

    private static List<int> DeduplicateIndexes(IEnumerable<int> indexes)
    {
        var seen = new HashSet<int>();
        var list = new List<int>();
        foreach (var idx in indexes)
        {
            if (seen.Add(idx))
                list.Add(idx);
        }
        return list;
    }

    private static void EnsureRecordCollections(GachaPoolRecord rec)
    {
        rec.CumulativeRewardList ??= [];
        rec.OnceAutoRewardCheckMap ??= [];
        rec.IntervalAutoRewardCheckMap ??= [];
        rec.SelectedChoicePackItems ??= [];
    }

    private static int GetTotalStackableItemCount(PlayerSaveData player, string itemId)
    {
        var total = 0;
        foreach (var (depotType, items) in player.ItemBag.StackableDepot)
        {
            if (depotType is >= 1 and <= 3)
                continue;
            if (items.TryGetValue(itemId, out var count) && count > 0)
                total += count;
        }
        return total;
    }

    private static ulong NextToastId() => (ulong)Interlocked.Increment(ref _toastIdSeq);

    // Official 1.7.2 GachaCharPoolTypeTable / GachaWeaponPoolTypeTable milestone rules
    private static GachaPoolTypeRule GetPoolTypeRule(int gachaType, int poolType)
    {
        if (gachaType == 0)
        {
            return poolType switch
            {
                0 => new GachaPoolTypeRule(
                    ChoicePackPullCount: 0,
                    CumulativeRewardsPullCount: [],
                    FreeTenPullRewardPullCount: [30],
                    TestimonialPullCount: 60,
                    OnceRewardIdPullCount: 0,
                    OnceRewardId2PullCount: 0,
                    IntervalAutoRewardStartPullCount: 0,
                    IntervalAutoRewardPerPullCount: 240,
                    MaxPullCount: 0),
                1 => new GachaPoolTypeRule(
                    ChoicePackPullCount: 0,
                    CumulativeRewardsPullCount: [40],
                    FreeTenPullRewardPullCount: [],
                    TestimonialPullCount: 0,
                    OnceRewardIdPullCount: 0,
                    OnceRewardId2PullCount: 0,
                    IntervalAutoRewardStartPullCount: 0,
                    IntervalAutoRewardPerPullCount: 0,
                    MaxPullCount: 40),
                2 => new GachaPoolTypeRule(
                    ChoicePackPullCount: 300,
                    CumulativeRewardsPullCount: [],
                    FreeTenPullRewardPullCount: [],
                    TestimonialPullCount: 0,
                    OnceRewardIdPullCount: 0,
                    OnceRewardId2PullCount: 0,
                    IntervalAutoRewardStartPullCount: 0,
                    IntervalAutoRewardPerPullCount: 0,
                    MaxPullCount: 0),
                3 => new GachaPoolTypeRule(
                    ChoicePackPullCount: 0,
                    CumulativeRewardsPullCount: [],
                    FreeTenPullRewardPullCount: [30],
                    TestimonialPullCount: 0,
                    OnceRewardIdPullCount: 60,
                    OnceRewardId2PullCount: 120,
                    IntervalAutoRewardStartPullCount: 0,
                    IntervalAutoRewardPerPullCount: 240,
                    MaxPullCount: 0),
                4 => new GachaPoolTypeRule(
                    ChoicePackPullCount: 0,
                    CumulativeRewardsPullCount: [],
                    FreeTenPullRewardPullCount: [30, 60, 90],
                    TestimonialPullCount: 0,
                    OnceRewardIdPullCount: 0,
                    OnceRewardId2PullCount: 0,
                    IntervalAutoRewardStartPullCount: 0,
                    IntervalAutoRewardPerPullCount: 240,
                    MaxPullCount: 0),
                _ => GachaPoolTypeRule.Empty
            };
        }

        // Weapon pools (type 0 Normal, type 1 Rerun)
        return new GachaPoolTypeRule(
            ChoicePackPullCount: 0,
            CumulativeRewardsPullCount: [],
            FreeTenPullRewardPullCount: [],
            TestimonialPullCount: 0,
            OnceRewardIdPullCount: 0,
            OnceRewardId2PullCount: 0,
            IntervalAutoRewardStartPullCount: 20,
            IntervalAutoRewardPerPullCount: 80,
            MaxPullCount: 0);
    }

    private static GachaPoolRewardMeta GetRewardMeta(AssetManager assets, GachaPoolConfig pool)
    {
        var cache = RewardTableCaches.GetOrAdd(assets.AssetsDir, LoadRewardTableCache);
        var map = pool.GachaType == 0 ? cache.CharPools : cache.WeaponPools;
        return map.TryGetValue(pool.Id, out var meta) ? meta : GachaPoolRewardMeta.Empty;
    }

    private static GachaPoolRewardTableCache LoadRewardTableCache(string assetsDir)
    {
        var charPools = new Dictionary<string, GachaPoolRewardMeta>(StringComparer.Ordinal);
        var weaponPools = new Dictionary<string, GachaPoolRewardMeta>(StringComparer.Ordinal);

        var tablesDir = Path.Combine(assetsDir, "tables");
        var charPath = Path.Combine(tablesDir, "GachaCharPoolTable.json");
        if (File.Exists(charPath))
        {
            var entries = JsonSerializer.Deserialize<List<KeyValueEntry<string, RawCharPoolRewardEntry>>>(
                File.ReadAllText(charPath), TableJsonOpts);
            if (entries is not null)
            {
                foreach (var entry in entries)
                {
                    if (entry.Value is null || string.IsNullOrEmpty(entry.Key))
                        continue;
                    charPools[entry.Key] = new GachaPoolRewardMeta(
                        entry.Value.CumulativeRewardIds ?? [],
                        entry.Value.IntervalAutoRewardIds ?? [],
                        entry.Value.OnceRewardId ?? "",
                        entry.Value.OnceRewardId2 ?? "",
                        entry.Value.TestimonialRewardItemId ?? "",
                        entry.Value.BonusRewardIdEveryPull ?? "");
                }
            }
        }

        var wpnPath = Path.Combine(tablesDir, "GachaWeaponPoolTable.json");
        if (File.Exists(wpnPath))
        {
            var entries = JsonSerializer.Deserialize<List<KeyValueEntry<string, RawWeaponPoolRewardEntry>>>(
                File.ReadAllText(wpnPath), TableJsonOpts);
            if (entries is not null)
            {
                foreach (var entry in entries)
                {
                    if (entry.Value is null || string.IsNullOrEmpty(entry.Key))
                        continue;
                    weaponPools[entry.Key] = new GachaPoolRewardMeta(
                        [],
                        entry.Value.IntervalAutoRewardIds ?? [],
                        "",
                        "",
                        "",
                        "");
                }
            }
        }

        return new GachaPoolRewardTableCache(charPools, weaponPools);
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

    private sealed record CharGrantResult(
        bool IsNew,
        string RewardItemId,
        List<string> RewardIds,
        List<(string Id, long Count)> VirtualItems);

    private sealed record GachaPoolTypeRule(
        int ChoicePackPullCount,
        int[] CumulativeRewardsPullCount,
        int[] FreeTenPullRewardPullCount,
        int TestimonialPullCount,
        int OnceRewardIdPullCount,
        int OnceRewardId2PullCount,
        int IntervalAutoRewardStartPullCount,
        int IntervalAutoRewardPerPullCount,
        int MaxPullCount)
    {
        public static readonly GachaPoolTypeRule Empty = new(0, [], [], 0, 0, 0, 0, 0, 0);
    }

    private sealed record GachaPoolRewardMeta(
        IReadOnlyList<string> CumulativeRewardIds,
        IReadOnlyList<string> IntervalAutoRewardIds,
        string OnceRewardId,
        string OnceRewardId2,
        string TestimonialRewardItemId,
        string BonusRewardIdEveryPull)
    {
        public static readonly GachaPoolRewardMeta Empty = new([], [], "", "", "", "");
    }

    private sealed record GachaPoolRewardTableCache(
        IReadOnlyDictionary<string, GachaPoolRewardMeta> CharPools,
        IReadOnlyDictionary<string, GachaPoolRewardMeta> WeaponPools);

    private sealed record RawCharPoolRewardEntry(
        [property: JsonPropertyName("cumulativeRewardIds")] List<string>? CumulativeRewardIds,
        [property: JsonPropertyName("intervalAutoRewardIds")] List<string>? IntervalAutoRewardIds,
        [property: JsonPropertyName("onceRewardId")] string? OnceRewardId,
        [property: JsonPropertyName("onceRewardId2")] string? OnceRewardId2,
        [property: JsonPropertyName("testimonialRewardItemId")] string? TestimonialRewardItemId,
        [property: JsonPropertyName("bonusRewardIdEveryPull")] string? BonusRewardIdEveryPull);

    private sealed record RawWeaponPoolRewardEntry(
        [property: JsonPropertyName("intervalAutoRewardIds")] List<string>? IntervalAutoRewardIds);
}
