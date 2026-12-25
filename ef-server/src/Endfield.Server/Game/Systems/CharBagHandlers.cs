using System.Text;
using Endfield.Proto;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

public sealed class CharBagHandlers
{
    private const int MaxTeamNameUtf8Bytes = 15;

    private readonly SceneService _sceneService;
    private readonly ILogger<CharBagHandlers> _logger;

    public CharBagHandlers(SceneService sceneService, ILogger<CharBagHandlers> logger)
    {
        _sceneService = sceneService;
        _logger = logger;
    }

    public static string TruncateUtf8(string input, int maxBytes)
    {
        if (string.IsNullOrEmpty(input))
            return "";
        var bytes = Encoding.UTF8.GetBytes(input);
        if (bytes.Length <= maxBytes)
            return input;

        var end = maxBytes;
        while (end > 0 && (bytes[end] & 0xC0) == 0x80)
            end--;
        return Encoding.UTF8.GetString(bytes, 0, end);
    }

    public async Task OnSetTeamLeaderAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_TEAM_LEADER req,
        CancellationToken ct)
    {
        if (req.TeamType != CHAR_BAG_TEAM_TYPE.Main)
            return;

        var bag = ctx.Player.CharBag;
        if (req.TeamIndex < 0 || req.TeamIndex >= bag.Teams.Count)
        {
            _logger.LogWarning("UID {Uid}: invalid team index {TeamIndex}.", ctx.Uid, req.TeamIndex);
            return;
        }

        if (req.Leaderid == 0)
            return;

        var team = bag.Teams[req.TeamIndex];
        if (!team.CharObjIds.Contains(req.Leaderid))
        {
            _logger.LogWarning("UID {Uid}: leader {LeaderId} is not in team {TeamIndex}.", ctx.Uid, req.Leaderid, req.TeamIndex);
            return;
        }

        team.LeaderObjId = req.Leaderid;

        await ctx.SendAsync(new SC_CHAR_BAG_SET_TEAM_LEADER
        {
            TeamType = req.TeamType,
            TeamIndex = req.TeamIndex,
            Leaderid = req.Leaderid,
            ScopeName = 1
        }, ct);

        if (req.TeamIndex == bag.CurrTeamIndex)
            await _sceneService.SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);

        await ctx.SaveAsync(ct);
    }

    public async Task OnSetTeamAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_TEAM req,
        CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        if (req.TeamIndex < 0 || req.TeamIndex >= bag.Teams.Count)
            return;

        if (req.CharTeam.Count > TeamRecord.MaxSlots)
            return;

        if (req.CharTeam.Count == 0 && req.TeamIndex == bag.CurrTeamIndex)
        {
            _logger.LogWarning("UID {Uid}: cannot empty currently active team {TeamIndex}.", ctx.Uid, req.TeamIndex);
            return;
        }

        var seen = new HashSet<ulong>();
        foreach (var objId in req.CharTeam)
        {
            if (objId == 0 || !seen.Add(objId) || bag.FindByObjId(objId) is null)
            {
                _logger.LogWarning("UID {Uid}: invalid or duplicate char objId {ObjId} in set team.", ctx.Uid, objId);
                return;
            }
        }

        var resolvedLeaderId = req.CharTeam.Count == 0
            ? 0UL
            : (req.LeaderId != 0 && req.CharTeam.Contains(req.LeaderId)
                ? req.LeaderId
                : req.CharTeam[0]);

        var team = bag.Teams[req.TeamIndex];
        team.CharObjIds = [.. req.CharTeam];
        if (resolvedLeaderId != 0)
            team.LeaderObjId = resolvedLeaderId;

        var resp = new SC_CHAR_BAG_SET_TEAM
        {
            TeamType = CHAR_BAG_TEAM_TYPE.Main,
            TeamIndex = req.TeamIndex,
            ScopeName = 1,
            LeaderId = resolvedLeaderId
        };
        resp.CharTeam.AddRange(req.CharTeam);
        await ctx.SendAsync(resp, ct);

        if (req.TeamIndex == bag.CurrTeamIndex)
        {
            _sceneService.RespawnCharTeam(ctx);
            await _sceneService.SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);
        }

        await ctx.SaveAsync(ct);
    }

    public async Task OnSetCurrTeamIndexAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_CURR_TEAM_INDEX req,
        CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        if (req.TeamIndex < 0 || req.TeamIndex >= bag.Teams.Count)
            return;

        var team = bag.Teams[req.TeamIndex];
        if (team.CharObjIds.Count == 0)
        {
            _logger.LogWarning("UID {Uid}: cannot deploy empty team {TeamIndex}.", ctx.Uid, req.TeamIndex);
            return;
        }

        if (req.LeaderId != 0 && team.CharObjIds.Contains(req.LeaderId))
            team.LeaderObjId = req.LeaderId;
        else if (!team.CharObjIds.Contains(team.LeaderObjId))
            team.LeaderObjId = team.CharObjIds[0];

        bag.CurrTeamIndex = req.TeamIndex;

        await ctx.SendAsync(new SC_CHAR_BAG_SET_CURR_TEAM_INDEX
        {
            CurrTeamIndex = req.TeamIndex,
            ScopeName = 1
        }, ct);

        _sceneService.RespawnCharTeam(ctx);
        await _sceneService.SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrChangeTeam, ct);
        await ctx.SaveAsync(ct);
    }

    public async Task OnSetTeamNameAsync(
        PlayerSessionContext ctx,
        CS_CHAR_BAG_SET_TEAM_NAME req,
        CancellationToken ct)
    {
        var bag = ctx.Player.CharBag;
        if (req.TeamIndex < 0 || req.TeamIndex >= bag.Teams.Count)
            return;

        var clipped = TruncateUtf8(req.TeamName, MaxTeamNameUtf8Bytes);
        bag.Teams[req.TeamIndex].Name = clipped;

        await ctx.SendAsync(new SC_CHAR_BAG_SET_TEAM_NAME
        {
            TeamIndex = req.TeamIndex,
            TeamName = clipped,
            ScopeName = 1
        }, ct);

        await ctx.SaveAsync(ct);
    }

    public Task OnTeamChangeFinishAsync(PlayerSessionContext _, CS_CHAR_BAG_TEAM_CHANGE_FINISH __, CancellationToken ___) =>
        Task.CompletedTask;

    public Task OnClientLocalTeamReportAsync(PlayerSessionContext _, CS_CHAR_BAG_CLIENT_LOCAL_TEAM_REPORT __, CancellationToken ___) =>
        Task.CompletedTask;
}
