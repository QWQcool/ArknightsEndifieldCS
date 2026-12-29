using System.Text.Json;
using System.Text.Json.Serialization;
using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Admin;

public sealed class BoxImportRequest
{
    [JsonPropertyName("preset")] public string? Preset { get; set; }
    [JsonPropertyName("roleName")] public string? RoleName { get; set; }
    [JsonPropertyName("adventureLevel")] public int? AdventureLevel { get; set; }
    [JsonPropertyName("worldLevel")] public int? WorldLevel { get; set; }
    [JsonPropertyName("replaceExistingRoster")] public bool ReplaceExistingRoster { get; set; }
    [JsonPropertyName("characters")] public List<BoxCharEntry> Characters { get; set; } = [];
    [JsonPropertyName("extraWeapons")] public List<BoxWeaponEntry> ExtraWeapons { get; set; } = [];
    [JsonPropertyName("teams")] public List<BoxTeamEntry> Teams { get; set; } = [];
    [JsonPropertyName("wallet")] public Dictionary<string, long>? Wallet { get; set; }
    [JsonPropertyName("items")] public Dictionary<string, int>? Items { get; set; }
}

public sealed class BoxCharEntry
{
    [JsonPropertyName("charId")] public string CharId { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("breakStage")] public int? BreakStage { get; set; }
    [JsonPropertyName("potentialLevel")] public int PotentialLevel { get; set; }
    [JsonPropertyName("allSkillLevel")] public int? AllSkillLevel { get; set; }
    [JsonPropertyName("skillLevels")] public Dictionary<string, int>? SkillLevels { get; set; }
    [JsonPropertyName("weapon")] public BoxWeaponEntry? Weapon { get; set; }
}

public sealed class BoxWeaponEntry
{
    [JsonPropertyName("weaponId")] public string WeaponId { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("breakthroughLv")] public int? BreakthroughLv { get; set; }
    [JsonPropertyName("refineLv")] public int RefineLv { get; set; }
    [JsonPropertyName("isLocked")] public bool IsLocked { get; set; }
}

public sealed class BoxTeamEntry
{
    [JsonPropertyName("teamIndex")] public int TeamIndex { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("charIds")] public List<string> CharIds { get; set; } = [];
    [JsonPropertyName("leaderCharId")] public string? LeaderCharId { get; set; }
}

public sealed record BoxImportReport(
    string Uid,
    int CharsAdded,
    int CharsUpdated,
    int WeaponsCreated,
    int TeamsUpdated,
    int WalletUpdated,
    int ItemsUpdated,
    List<string> Warnings,
    bool SyncedLive);

/// <summary>
/// Declarative offline JSON roster importer &amp; exporter (zero credentials, zero network calls).
/// Supports replacing or upserting characters, weapons, 7-team formations, wallet currencies, and stackable items.
/// </summary>
public sealed class BoxImporterService
{
    private const int MaxTeamNameUtf8Bytes = 15;

    private readonly AssetManager _assets;
    private readonly IPlayerStore _store;
    private readonly SessionRegistry _sessions;
    private readonly SceneService _sceneService;
    private readonly ILogger<BoxImporterService> _logger;

    public BoxImporterService(
        AssetManager assets,
        IPlayerStore store,
        SessionRegistry sessions,
        SceneService sceneService,
        ILogger<BoxImporterService> logger)
    {
        _assets = assets;
        _store = store;
        _sessions = sessions;
        _sceneService = sceneService;
        _logger = logger;
    }

    public async Task<BoxImportReport> ImportBoxAsync(
        string uid,
        BoxImportRequest box,
        CancellationToken ct = default)
    {
        if (!GmCommandService.IsValidUid(uid))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));
        ArgumentNullException.ThrowIfNull(box);

        ValidateBoxRequest(box);

        return await _sessions.RunWithPlayerLockAsync(uid, async () =>
        {
            _sessions.TryGet(uid, out var liveCtx);
            if (liveCtx?.IsSuperseded == true)
                liveCtx = null;

            var sourcePlayer = liveCtx?.Player ?? await _store.LoadOrCreateAsync(uid, _assets, ct);
            var player = ClonePlayerSaveData(sourcePlayer);
            var canonicalUid = player.Uid;

            var warnings = new List<string>();
            var charsAdded = 0;
            var charsUpdated = 0;
            var weaponsCreated = 0;
            var teamsUpdated = 0;
            var walletUpdated = 0;
            var itemsUpdated = 0;

            // 1. Optional preset, profile & adventure overrides
            if (!string.IsNullOrWhiteSpace(box.Preset))
            {
                var preset = box.Preset.Trim().ToLowerInvariant();
                if (preset == "endgame")
                    DefaultPlayerFactory.ApplyEndgamePreset(player, _assets, preserveCustomData: true);
                else if (preset == "story")
                    DefaultPlayerFactory.ApplyStoryPreset(player, _assets, preserveCustomData: true);
                else
                    warnings.Add($"Unknown preset '{box.Preset}'; expected 'endgame' or 'story'.");
            }

            if (!string.IsNullOrWhiteSpace(box.RoleName))
                player.Base.RoleName = box.RoleName.Trim();

            if (box.AdventureLevel.HasValue)
            {
                var maxAdv = Math.Max(1, _assets.GetMaxAdventureLevel());
                var advLv = Math.Clamp(box.AdventureLevel.Value, 1, maxAdv);
                player.Adventure.Level = advLv;
                player.Base.Level = (uint)advLv;
                player.Adventure.Exp = 0;
                player.Base.Exp = 0;
                player.Adventure.MaxStamina = _assets.ComputeMaxStaminaForLevel(advLv);
                player.Adventure.CurStamina = Math.Max(player.Adventure.CurStamina, player.Adventure.MaxStamina);

                var maxWl = Math.Max(1, _assets.GetMaxWorldLevel());
                foreach (var (wlv, cfg) in _assets.Extracted.AdventureWorldLevels)
                {
                    if (advLv >= cfg.NeedAdventureLv && wlv > player.Adventure.UnlockWorldLevel)
                        player.Adventure.UnlockWorldLevel = Math.Min(wlv, maxWl);
                }
            }

            if (box.WorldLevel.HasValue)
            {
                var maxWl = Math.Max(1, _assets.GetMaxWorldLevel());
                var wlv = Math.Clamp(box.WorldLevel.Value, 1, maxWl);
                player.Adventure.WorldLevel = wlv;
                if (player.Adventure.UnlockWorldLevel < wlv)
                    player.Adventure.UnlockWorldLevel = wlv;
            }

            // 2. Replace existing roster on the isolated staging copy if requested
            if (box.ReplaceExistingRoster)
            {
                player.CharBag.Chars.Clear();
                player.ItemBag.Weapons.Clear();
                player.CharBag.NextCharObjId = 1;
                player.ItemBag.NextWeaponInstId = 1;
                foreach (var team in player.CharBag.Teams)
                {
                    team.CharObjIds.Clear();
                    team.LeaderObjId = 0;
                }
            }

            // 3. Upsert characters & equipped weapons on staging copy
            var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (box.Characters is not null)
            {
                foreach (var entry in box.Characters)
                {
                    if (entry is null)
                    {
                        warnings.Add("Skipped null character entry.");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(entry.CharId))
                    {
                        warnings.Add("Skipped character entry with empty charId.");
                        continue;
                    }

                    var charId = DefaultPlayerFactory.NormalizeEndminTemplateId(entry.CharId.Trim());
                    if (!_assets.CharStrToNum.TryGetValue(charId, out var charIdNum) ||
                        !_assets.CharSkillMap.TryGetValue(charId, out var skills))
                    {
                        warnings.Add($"Unknown playable character '{charId}'; skipped.");
                        continue;
                    }

                    var level = Math.Clamp(entry.Level, 1, 90);
                    var breakStage = entry.BreakStage.HasValue
                        ? (uint)Math.Clamp(entry.BreakStage.Value, 0, 4)
                        : _assets.BreakStageForLevel((uint)level);
                    var potential = (uint)Math.Clamp(entry.PotentialLevel, 0, 5);
                    var (hp, sp) = GmCommandService.ComputeCharStats(_assets, charId, level);

                    var existing = player.CharBag.FindByTemplateId(charIdNum);
                    if (existing is not null)
                    {
                        existing.Level = level;
                        existing.Exp = 0;
                        existing.IsDead = false;
                        existing.Hp = hp;
                        existing.UltimateSp = sp;
                        existing.PotentialLevel = potential;
                        existing.Talents.CharBreak = breakStage;
                        existing.Talents.Attr = breakStage;
                        existing.Talents.PassiveSkill = breakStage;
                        existing.Talents.FactorySkill = breakStage;
                        existing.LatestBreakNode = "";

                        ApplySkillLevels(existing, skills, entry, breakStage, isNew: false);

                        if (entry.Weapon is not null)
                        {
                            var (weaponRec, created) = CreateOrUpdateEquippedWeapon(player, existing, entry.Weapon, warnings);
                            if (weaponRec is not null)
                            {
                                existing.WeaponInstId = weaponRec.InstId;
                                if (created)
                                    weaponsCreated++;
                            }
                        }

                        charsUpdated++;
                    }
                    else
                    {
                        WeaponRecord? equippedWeapon = null;
                        if (entry.Weapon is not null)
                        {
                            equippedWeapon = CreateWeaponFromEntry(player, entry.Weapon, warnings);
                            if (equippedWeapon is not null)
                                weaponsCreated++;
                        }

                        if (equippedWeapon is null)
                        {
                            var defaultWpnTmpl = _assets.ResolveDefaultWeaponTemplateId(charId);
                            if (defaultWpnTmpl != 0)
                            {
                                equippedWeapon = player.ItemBag.AddWeapon(defaultWpnTmpl, (uint)level, GmCommandService.WeaponBreakForLevel(level));
                                weaponsCreated++;
                            }
                        }

                        var newChar = new CharRecord
                        {
                            TemplateId = charIdNum,
                            Level = level,
                            Exp = 0,
                            IsDead = false,
                            Hp = hp,
                            UltimateSp = sp,
                            WeaponInstId = equippedWeapon?.InstId ?? 0UL,
                            OwnTime = nowSec,
                            EquipMedicineId = 0,
                            PotentialLevel = potential,
                            Talents = new CharTalentsRecord
                            {
                                CharBreak = breakStage,
                                Attr = breakStage,
                                PassiveSkill = breakStage,
                                FactorySkill = breakStage
                            }
                        };
                        ApplySkillLevels(newChar, skills, entry, breakStage, isNew: true);
                        player.CharBag.AddChar(newChar);
                        charsAdded++;
                    }
                }
            }

            // Guard: keep at least one starter character if ReplaceExistingRoster left roster empty
            if (player.CharBag.Chars.Count == 0)
            {
                warnings.Add("Roster was empty after import; added fallback starter character so save remains valid.");
                var fallbackAdded = AddFallbackStarterCharacter(player, nowSec);
                if (fallbackAdded.CharAdded) charsAdded++;
                if (fallbackAdded.WeaponCreated) weaponsCreated++;
            }

            if (player.CharBag.Chars.Count == 0)
                throw new InvalidOperationException("Box import produced an empty character roster; aborting without modifying player state.");

            // 4. Extra unequipped weapons
            if (box.ExtraWeapons is not null)
            {
                foreach (var wpnEntry in box.ExtraWeapons)
                {
                    if (wpnEntry is null)
                    {
                        warnings.Add("Skipped null extraWeapon entry.");
                        continue;
                    }

                    var created = CreateWeaponFromEntry(player, wpnEntry, warnings);
                    if (created is not null)
                        weaponsCreated++;
                }
            }

            // 5. Teams rebuild & validation
            player.CharBag.EnsureSevenTeams();

            // Purge any stale character ObjIds across all teams
            foreach (var team in player.CharBag.Teams)
            {
                team.CharObjIds.RemoveAll(id => player.CharBag.FindByObjId(id) is null);
                if (team.CharObjIds.Count == 0)
                    team.LeaderObjId = 0;
                else if (!team.CharObjIds.Contains(team.LeaderObjId))
                    team.LeaderObjId = team.CharObjIds[0];
            }

            if (box.Teams is not null)
            {
                foreach (var tEntry in box.Teams)
                {
                    if (tEntry is null)
                    {
                        warnings.Add("Skipped null team entry.");
                        continue;
                    }

                    if (tEntry.TeamIndex < 0 || tEntry.TeamIndex >= PlayerCharBagData.DefaultTeamCount)
                    {
                        warnings.Add($"Team index {tEntry.TeamIndex} is out of range (0..{PlayerCharBagData.DefaultTeamCount - 1}); skipped.");
                        continue;
                    }

                    var team = player.CharBag.Teams[tEntry.TeamIndex];
                    if (!string.IsNullOrWhiteSpace(tEntry.Name))
                        team.Name = CharBagHandlers.TruncateUtf8(tEntry.Name.Trim(), MaxTeamNameUtf8Bytes);

                    var resolvedIds = new List<ulong>(TeamRecord.MaxSlots);
                    var seen = new HashSet<ulong>();

                    if (tEntry.CharIds is not null)
                    {
                        foreach (var cid in tEntry.CharIds)
                        {
                            if (resolvedIds.Count >= TeamRecord.MaxSlots)
                            {
                                warnings.Add($"Team {tEntry.TeamIndex}: ignored extra member '{cid}' beyond max {TeamRecord.MaxSlots} slots.");
                                break;
                            }

                            if (string.IsNullOrWhiteSpace(cid) ||
                                !_assets.CharStrToNum.TryGetValue(cid.Trim(), out var cidNum))
                            {
                                warnings.Add($"Team {tEntry.TeamIndex}: unknown charId '{cid}'; skipped.");
                                continue;
                            }

                            var ch = player.CharBag.FindByTemplateId(cidNum);
                            if (ch is null)
                            {
                                warnings.Add($"Team {tEntry.TeamIndex}: character '{cid}' is not owned in roster; skipped.");
                                continue;
                            }

                            if (seen.Add(ch.ObjId))
                                resolvedIds.Add(ch.ObjId);
                        }
                    }

                    team.CharObjIds = resolvedIds;
                    if (resolvedIds.Count == 0)
                    {
                        team.LeaderObjId = 0;
                    }
                    else
                    {
                        ulong leaderObjId = 0;
                        if (!string.IsNullOrWhiteSpace(tEntry.LeaderCharId) &&
                            _assets.CharStrToNum.TryGetValue(tEntry.LeaderCharId.Trim(), out var leaderNum))
                        {
                            var leaderChar = player.CharBag.FindByTemplateId(leaderNum);
                            if (leaderChar is not null && resolvedIds.Contains(leaderChar.ObjId))
                                leaderObjId = leaderChar.ObjId;
                            else
                                warnings.Add($"Team {tEntry.TeamIndex}: leaderCharId '{tEntry.LeaderCharId}' is not in team; defaulted to slot 0.");
                        }

                        team.LeaderObjId = leaderObjId != 0 ? leaderObjId : resolvedIds[0];
                    }

                    teamsUpdated++;
                }
            }

            // Ensure active team is never empty
            var activeTeam = player.CharBag.Teams[player.CharBag.CurrTeamIndex];
            if (activeTeam.CharObjIds.Count == 0)
            {
                var firstNonEmptyIdx = player.CharBag.Teams.FindIndex(t => t.CharObjIds.Count > 0);
                if (firstNonEmptyIdx >= 0)
                {
                    player.CharBag.CurrTeamIndex = firstNonEmptyIdx;
                }
                else if (player.CharBag.Chars.Count > 0)
                {
                    var team0 = player.CharBag.Teams[0];
                    foreach (var ch in player.CharBag.Chars.Take(TeamRecord.MaxSlots))
                        team0.CharObjIds.Add(ch.ObjId);
                    team0.LeaderObjId = team0.CharObjIds[0];
                    player.CharBag.CurrTeamIndex = 0;
                }
            }

            // 6. Wallet overrides
            if (box.Wallet is not null)
            {
                foreach (var (moneyId, amount) in box.Wallet)
                {
                    if (string.IsNullOrWhiteSpace(moneyId))
                        continue;
                    player.Wallet[moneyId.Trim()] = Math.Max(0L, amount);
                    walletUpdated++;
                }
            }

            // 7. Stackable items overrides
            if (box.Items is not null)
            {
                var depot = player.ItemBag.GetOrAddDepot(InventoryService.DefaultStackableDepotType);
                foreach (var (itemId, count) in box.Items)
                {
                    if (string.IsNullOrWhiteSpace(itemId))
                        continue;
                    var key = itemId.Trim();
                    if (count <= 0)
                        depot.Remove(key);
                    else
                        depot[key] = count;
                    itemsUpdated++;
                }
            }

            player.Uid = canonicalUid;
            DefaultPlayerFactory.EnsureSchemaV2Defaults(player, _assets);
            JsonPlayerStore.SanitizePlayerNumericFields(player);

            var dirtyVer = liveCtx?.CaptureDirtyVersion() ?? 0L;
            await _store.SaveAsync(player, ct);

            // 8. Atomically commit staged copy to live online session only AFTER durable disk save succeeded
            var syncedLive = false;
            if (liveCtx is not null && !liveCtx.IsSuperseded)
            {
                AdminEndpoints.CopySaveDataIntoLive(liveCtx.Player, player);
                liveCtx.NotifySavedExternally(dirtyVer);

                try
                {
                    await LoginSyncService.SyncFullProgressionAsync(liveCtx, ct);
                    await LoginSyncService.SyncItemBagScopesAsync(liveCtx, ct);
                    await LoginSyncService.SyncCharBagAsync(liveCtx, ct);
                    await LoginSyncService.SyncWalletAsync(liveCtx, ct);
                    _sceneService.RespawnCharTeam(liveCtx);
                    await _sceneService.SyncSelfSceneAsync(liveCtx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);
                    syncedLive = true;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Box import saved for UID '{Uid}', but live session push failed.", canonicalUid);
                    warnings.Add($"Saved to disk, but live push failed: {ex.Message}");
                }
            }

            _logger.LogInformation(
                "Imported box for UID '{Uid}': +{Added}/~{Updated} chars, +{Weapons} weapons, {Teams} teams, {Wallet} wallet, {Items} items, live={Live}, warnings={Warnings}.",
                canonicalUid, charsAdded, charsUpdated, weaponsCreated, teamsUpdated, walletUpdated, itemsUpdated, syncedLive, warnings.Count);

            return new BoxImportReport(
                Uid: canonicalUid,
                CharsAdded: charsAdded,
                CharsUpdated: charsUpdated,
                WeaponsCreated: weaponsCreated,
                TeamsUpdated: teamsUpdated,
                WalletUpdated: walletUpdated,
                ItemsUpdated: itemsUpdated,
                Warnings: warnings,
                SyncedLive: syncedLive);
        }, ct);
    }

    private static void ValidateBoxRequest(BoxImportRequest box)
    {
        if (box.Characters is not null)
        {
            for (var i = 0; i < box.Characters.Count; i++)
            {
                if (box.Characters[i] is null)
                    throw new ArgumentException($"Invalid box import: characters[{i}] must not be null.", nameof(box));
            }
        }

        if (box.ExtraWeapons is not null)
        {
            for (var i = 0; i < box.ExtraWeapons.Count; i++)
            {
                if (box.ExtraWeapons[i] is null)
                    throw new ArgumentException($"Invalid box import: extraWeapons[{i}] must not be null.", nameof(box));
            }
        }

        if (box.Teams is not null)
        {
            for (var i = 0; i < box.Teams.Count; i++)
            {
                if (box.Teams[i] is null)
                    throw new ArgumentException($"Invalid box import: teams[{i}] must not be null.", nameof(box));
            }
        }
    }

    private static PlayerSaveData ClonePlayerSaveData(PlayerSaveData source)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(source);
        return JsonSerializer.Deserialize<PlayerSaveData>(bytes)
            ?? throw new InvalidOperationException("Failed to clone PlayerSaveData for box import staging.");
    }

    public async Task<BoxImportRequest> ExportBoxAsync(string uid, CancellationToken ct = default)
    {
        if (!GmCommandService.IsValidUid(uid))
            throw new ArgumentException($"Invalid UID '{uid}': must be 1..16 ASCII alphanumeric characters.", nameof(uid));

        return await _sessions.RunWithPlayerLockAsync(uid, async () =>
        {
            _sessions.TryGet(uid, out var liveCtx);
            if (liveCtx?.IsSuperseded == true)
                liveCtx = null;

            var player = liveCtx?.Player ?? await _store.LoadOrCreateAsync(uid, _assets, ct);
            return BuildBoxExport(player);
        }, ct);
    }

    private BoxImportRequest BuildBoxExport(PlayerSaveData player)
    {

        var equippedWeaponIds = new HashSet<ulong>();
        var exportedChars = new List<BoxCharEntry>(player.CharBag.Chars.Count);

        foreach (var ch in player.CharBag.Chars)
        {
            if (!_assets.CharNumToStr.TryGetValue(ch.TemplateId, out var charId))
                continue;

            BoxWeaponEntry? wpnEntry = null;
            if (ch.WeaponInstId != 0)
            {
                var wpn = player.ItemBag.FindWeapon(ch.WeaponInstId);
                if (wpn is not null && _assets.ItemNumToStr.TryGetValue(wpn.TemplateId, out var wpnStr))
                {
                    equippedWeaponIds.Add(wpn.InstId);
                    wpnEntry = new BoxWeaponEntry
                    {
                        WeaponId = wpnStr,
                        Level = (int)wpn.WeaponLv,
                        BreakthroughLv = (int)wpn.BreakthroughLv,
                        RefineLv = (int)wpn.RefineLv,
                        IsLocked = wpn.IsLocked
                    };
                }
            }

            exportedChars.Add(new BoxCharEntry
            {
                CharId = charId,
                Level = ch.Level,
                BreakStage = (int)ch.Talents.CharBreak,
                PotentialLevel = (int)ch.PotentialLevel,
                SkillLevels = ch.SkillLevels.Count > 0
                    ? new Dictionary<string, int>(ch.SkillLevels, StringComparer.Ordinal)
                    : null,
                Weapon = wpnEntry
            });
        }

        var extraWeapons = new List<BoxWeaponEntry>();
        foreach (var wpn in player.ItemBag.Weapons)
        {
            if (equippedWeaponIds.Contains(wpn.InstId))
                continue;
            if (!_assets.ItemNumToStr.TryGetValue(wpn.TemplateId, out var wpnStr))
                continue;

            extraWeapons.Add(new BoxWeaponEntry
            {
                WeaponId = wpnStr,
                Level = (int)wpn.WeaponLv,
                BreakthroughLv = (int)wpn.BreakthroughLv,
                RefineLv = (int)wpn.RefineLv,
                IsLocked = wpn.IsLocked
            });
        }

        var teams = new List<BoxTeamEntry>();
        for (var i = 0; i < player.CharBag.Teams.Count; i++)
        {
            var team = player.CharBag.Teams[i];
            if (team.CharObjIds.Count == 0)
                continue;

            var memberIds = new List<string>(team.CharObjIds.Count);
            foreach (var objId in team.CharObjIds)
            {
                var ch = player.CharBag.FindByObjId(objId);
                if (ch is not null && _assets.CharNumToStr.TryGetValue(ch.TemplateId, out var cid))
                    memberIds.Add(cid);
            }

            string? leaderId = null;
            if (team.LeaderObjId != 0)
            {
                var leader = player.CharBag.FindByObjId(team.LeaderObjId);
                if (leader is not null && _assets.CharNumToStr.TryGetValue(leader.TemplateId, out var lid))
                    leaderId = lid;
            }

            teams.Add(new BoxTeamEntry
            {
                TeamIndex = i,
                Name = team.Name,
                CharIds = memberIds,
                LeaderCharId = leaderId
            });
        }

        var depot = player.ItemBag.StackableDepot.TryGetValue(InventoryService.DefaultStackableDepotType, out var d4)
            ? new Dictionary<string, int>(d4, StringComparer.Ordinal)
            : new Dictionary<string, int>(StringComparer.Ordinal);

        return new BoxImportRequest
        {
            Preset = player.Preset,
            RoleName = player.Base.RoleName,
            AdventureLevel = player.Adventure.Level,
            WorldLevel = player.Adventure.WorldLevel,
            ReplaceExistingRoster = false,
            Characters = exportedChars,
            ExtraWeapons = extraWeapons,
            Teams = teams,
            Wallet = new Dictionary<string, long>(player.Wallet, StringComparer.Ordinal),
            Items = depot
        };
    }

    private (WeaponRecord? Weapon, bool Created) CreateOrUpdateEquippedWeapon(
        PlayerSaveData player,
        CharRecord existingChar,
        BoxWeaponEntry entry,
        List<string> warnings)
    {
        if (!TryResolveWeaponTemplate(entry.WeaponId, out var tmplNum))
        {
            warnings.Add($"Unknown weapon '{entry.WeaponId}' for char objId={existingChar.ObjId}; kept existing weapon.");
            return (null, false);
        }

        var lv = Math.Clamp(entry.Level, 1, 90);
        var brk = entry.BreakthroughLv.HasValue
            ? (uint)Math.Clamp(entry.BreakthroughLv.Value, 0, 4)
            : GmCommandService.WeaponBreakForLevel(lv);
        var refine = (uint)Math.Clamp(entry.RefineLv, 0, 5);

        if (existingChar.WeaponInstId != 0)
        {
            var current = player.ItemBag.FindWeapon(existingChar.WeaponInstId);
            if (current is not null && current.TemplateId == tmplNum)
            {
                current.WeaponLv = (uint)lv;
                current.BreakthroughLv = brk;
                current.RefineLv = refine;
                current.IsLocked = entry.IsLocked;
                current.Exp = 0;
                return (current, false);
            }
        }

        var added = player.ItemBag.AddWeapon(tmplNum, (uint)lv, brk);
        added.RefineLv = refine;
        added.IsLocked = entry.IsLocked;
        return (added, true);
    }

    private WeaponRecord? CreateWeaponFromEntry(PlayerSaveData player, BoxWeaponEntry entry, List<string> warnings)
    {
        if (!TryResolveWeaponTemplate(entry.WeaponId, out var tmplNum))
        {
            warnings.Add($"Unknown weapon '{entry.WeaponId}'; skipped.");
            return null;
        }

        var lv = Math.Clamp(entry.Level, 1, 90);
        var brk = entry.BreakthroughLv.HasValue
            ? (uint)Math.Clamp(entry.BreakthroughLv.Value, 0, 4)
            : GmCommandService.WeaponBreakForLevel(lv);
        var refine = (uint)Math.Clamp(entry.RefineLv, 0, 5);

        var weapon = player.ItemBag.AddWeapon(tmplNum, (uint)lv, brk);
        weapon.RefineLv = refine;
        weapon.IsLocked = entry.IsLocked;
        return weapon;
    }

    private bool TryResolveWeaponTemplate(string? weaponId, out int tmplNum)
    {
        tmplNum = 0;
        if (string.IsNullOrWhiteSpace(weaponId))
            return false;

        var key = weaponId.Trim();
        return _assets.Weapons.ContainsKey(key) &&
               _assets.ItemStrToNum.TryGetValue(key, out tmplNum) &&
               tmplNum != 0;
    }

    private static void ApplySkillLevels(
        CharRecord ch,
        CharacterSkills skills,
        BoxCharEntry entry,
        uint breakStage,
        bool isNew)
    {
        if (entry.AllSkillLevel.HasValue)
        {
            var lv = Math.Clamp(entry.AllSkillLevel.Value, 1, 12);
            foreach (var s in skills.AllSkills)
                ch.SkillLevels[s] = lv;
        }
        else if (isNew || ch.SkillLevels.Count == 0)
        {
            var defLv = Math.Max(1, (int)Math.Min(3 + breakStage * 3, 12));
            foreach (var s in skills.AllSkills)
                ch.SkillLevels[s] = entry.Level <= 1 ? 1 : defLv;
        }

        if (entry.SkillLevels is not null)
        {
            foreach (var (skillId, lv) in entry.SkillLevels)
            {
                if (!string.IsNullOrWhiteSpace(skillId))
                    ch.SkillLevels[skillId] = Math.Clamp(lv, 1, 12);
            }
        }
    }

    private (bool CharAdded, bool WeaponCreated) AddFallbackStarterCharacter(PlayerSaveData player, long nowSec)
    {
        var candidate = DefaultPlayerFactory.DefaultStarterTeam
            .FirstOrDefault(cid => _assets.CharStrToNum.ContainsKey(cid) && _assets.CharSkillMap.ContainsKey(cid))
            ?? _assets.CharSkillMap.Keys.FirstOrDefault(cid => _assets.CharStrToNum.ContainsKey(cid));

        if (candidate is null)
            return (false, false);

        var charIdNum = _assets.CharStrToNum[candidate];
        var skills = _assets.CharSkillMap[candidate];
        const int lv = 1;
        var brk = _assets.BreakStageForLevel(lv);
        var (hp, sp) = GmCommandService.ComputeCharStats(_assets, candidate, lv);

        var wpnTmpl = _assets.ResolveDefaultWeaponTemplateId(candidate);
        WeaponRecord? weapon = null;
        if (wpnTmpl != 0)
            weapon = player.ItemBag.AddWeapon(wpnTmpl, lv, 0);

        var skillMap = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in skills.AllSkills)
            skillMap[s] = 1;

        player.CharBag.AddChar(new CharRecord
        {
            TemplateId = charIdNum,
            Level = lv,
            Exp = 0,
            IsDead = false,
            Hp = hp,
            UltimateSp = sp,
            WeaponInstId = weapon?.InstId ?? 0UL,
            OwnTime = nowSec,
            PotentialLevel = 0,
            Talents = new CharTalentsRecord
            {
                CharBreak = brk,
                Attr = brk,
                PassiveSkill = brk,
                FactorySkill = brk
            },
            SkillLevels = skillMap
        });

        return (true, weapon is not null);
    }
}
