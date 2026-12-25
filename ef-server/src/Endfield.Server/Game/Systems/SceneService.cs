using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

public sealed class SceneService
{
    private const int ObjectsPerEnterViewMessage = 128;
    private readonly ILogger<SceneService> _logger;

    public SceneService(ILogger<SceneService> logger)
    {
        _logger = logger;
    }

    public async Task BeginChangeSceneAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        ctx.Level.Reset();
        RespawnCharTeam(ctx);

        var scene = ctx.Player.Scene;
        var pos = new VECTOR
        {
            X = scene.Position.Length > 0 ? scene.Position[0] : 0f,
            Y = scene.Position.Length > 1 ? scene.Position[1] : 0f,
            Z = scene.Position.Length > 2 ? scene.Position[2] : 0f
        };

        await ctx.SendAsync(new SC_CHANGE_SCENE_BEGIN_NOTIFY
        {
            SceneNumId = scene.LevelId,
            Position = pos,
            PassThroughData = new PASS_THROUGH_DATA()
        }, ct);

        await ctx.SendAsync(new SC_ENTER_SCENE_NOTIFY
        {
            RoleId = ctx.Player.Base.RoleId,
            SceneNumId = scene.LevelId,
            Position = pos,
            PassThroughData = new PASS_THROUGH_DATA()
        }, ct);
    }

    public void RespawnCharTeam(PlayerSessionContext ctx)
    {
        ctx.Level.DespawnTeam();

        var scene = ctx.Player.Scene;
        var pos = new Vec3(
            scene.Position.Length > 0 ? scene.Position[0] : 0f,
            scene.Position.Length > 1 ? scene.Position[1] : 0f,
            scene.Position.Length > 2 ? scene.Position[2] : 0f);
        var rot = new Vec3(
            scene.Rotation.Length > 0 ? scene.Rotation[0] : 0f,
            scene.Rotation.Length > 1 ? scene.Rotation[1] : 0f,
            scene.Rotation.Length > 2 ? scene.Rotation[2] : 0f);

        var teamIdx = ctx.Player.CharBag.CurrTeamIndex;
        if (teamIdx < 0 || teamIdx >= ctx.Player.CharBag.Teams.Count)
            return;

        var team = ctx.Player.CharBag.Teams[teamIdx];
        foreach (var charObjId in team.CharObjIds)
        {
            var ch = ctx.Player.CharBag.FindByObjId(charObjId);
            if (ch is null) continue;
            ctx.Level.SpawnCharacter(ch.ObjId, ch.TemplateId, ch.Level, ch.Hp, pos, rot);
        }
    }

    public async Task SyncSelfSceneAsync(PlayerSessionContext ctx, SELF_INFO_REASON_TYPE reason, CancellationToken ct)
    {
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        var leaderObjId = teamIdx >= 0 && teamIdx < charBag.Teams.Count
            ? charBag.Teams[teamIdx].LeaderObjId
            : 0UL;

        var detail = new SCENE_OBJECT_DETAIL_CONTAINER();
        foreach (var obj in ctx.Level.Objects)
        {
            if (!ctx.Assets.CharNumToStr.TryGetValue(obj.TemplateId, out var templateId))
                continue;

            var chRecord = ctx.Player.CharBag.FindByObjId(obj.NetId);
            var battleInfo = new BATTLE_MGR_INFO
            {
                MsgGeneration = unchecked((uint)obj.NetId),
                BattleInstId = obj.NetId,
                PartInstInfo = new BATTLE_PART_INST_INFO()
            };
            PackCharacterSkills(battleInfo, ctx.Assets, templateId, chRecord);

            var sceneChar = new SCENE_CHARACTER
            {
                Level = obj.Level,
                CommonInfo = new SCENE_OBJECT_COMMON_INFO
                {
                    Id = obj.NetId,
                    Type = 0,
                    Templateid = templateId,
                    Position = new VECTOR { X = obj.Position.X, Y = obj.Position.Y, Z = obj.Position.Z },
                    Rotation = new VECTOR { X = obj.Rotation.X, Y = obj.Rotation.Y, Z = obj.Rotation.Z },
                    SceneNumId = ctx.Player.Scene.LevelId,
                    Hp = obj.Hp
                },
                BattleInfo = battleInfo
            };

            if (ctx.Assets.Characters.TryGetValue(templateId, out var charData) && charData.Attributes.Count > 0)
            {
                var attrIdx = Math.Clamp(obj.Level - 1, 0, charData.Attributes.Count - 1);
                foreach (var attr in charData.Attributes[attrIdx].Attribute.Attrs)
                {
                    sceneChar.Attrs.Add(new ATTR_INFO
                    {
                        AttrType = attr.AttrType,
                        BasicValue = attr.AttrValue,
                        Value = attr.AttrValue
                    });
                }
            }

            detail.CharList.Add(sceneChar);
        }

        var selfSceneMsg = new SC_SELF_SCENE_INFO
        {
            SceneNumId = ctx.Player.Scene.LevelId,
            SelfInfoReason = (int)reason,
            TeamInfo = new SCD_SCENE_TEAM_INFO
            {
                TeamType = CHAR_BAG_TEAM_TYPE.Main,
                TeamIndex = teamIdx,
                CurLeaderId = leaderObjId,
                TeamChangeToken = 0
            },
            Empty = new SCENE_IMPL_EMPTY(),
            Detail = detail
        };

        if (ctx.Assets.LevelsByNumId.TryGetValue(ctx.Player.Scene.LevelId, out var lvlCfg))
        {
            selfSceneMsg.UnlockArea.AddRange(ctx.Assets.GetUnlockAreasForLevel(lvlCfg.Id));
        }

        await ctx.SendAsync(selfSceneMsg, ct);
    }

    public async Task RefreshVisibleObjectsAsync(PlayerSessionContext ctx, CancellationToken ct)
    {
        var levelId = ctx.Player.Scene.LevelId;
        if (!ctx.Assets.EnemiesByLevelId.TryGetValue(levelId, out var enemies) || enemies.Count == 0)
            return;

        var monsterLv = ctx.Assets.Extracted.AdventureWorldLevels.TryGetValue(ctx.Player.Adventure.WorldLevel, out var wlCfg) && wlCfg.MonsterBaseLv > 0
            ? wlCfg.MonsterBaseLv
            : 1;

        var container = new SCENE_OBJECT_DETAIL_CONTAINER();
        foreach (var (id, info) in enemies)
        {
            if (info.DetailId is null)
                continue;
            if (!ctx.Assets.EnemyAttributeTemplates.TryGetValue(info.DetailId, out var enemyAttrs))
                continue;

            var monsterHp = 100.0;
            List<AttributePair>? levelAttrs = null;
            if (enemyAttrs.LevelDependentAttributes.Count > 0)
            {
                var attrIdx = Math.Clamp(monsterLv - 1, 0, enemyAttrs.LevelDependentAttributes.Count - 1);
                levelAttrs = enemyAttrs.LevelDependentAttributes[attrIdx].Attrs;
                foreach (var attr in levelAttrs)
                {
                    if (attr.AttrType == EndfieldConstants.AttrMaxHp && attr.AttrValue > 0)
                    {
                        monsterHp = attr.AttrValue;
                        break;
                    }
                }
            }

            var monster = new SCENE_MONSTER
            {
                Level = monsterLv,
                CommonInfo = new SCENE_OBJECT_COMMON_INFO
                {
                    Id = id,
                    Type = 3,
                    Templateid = info.DetailId,
                    Position = new VECTOR { X = info.Position.X, Y = info.Position.Y, Z = info.Position.Z },
                    Rotation = new VECTOR { X = info.Rotation.X, Y = info.Rotation.Y, Z = info.Rotation.Z },
                    SceneNumId = levelId,
                    Hp = monsterHp
                },
                BattleInfo = new BATTLE_MGR_INFO
                {
                    MsgGeneration = unchecked((uint)id),
                    BattleInstId = id,
                    PartInstInfo = new BATTLE_PART_INST_INFO()
                }
            };

            if (levelAttrs is not null)
            {
                foreach (var attr in levelAttrs)
                {
                    monster.Attrs.Add(new ATTR_INFO
                    {
                        AttrType = attr.AttrType,
                        BasicValue = attr.AttrValue,
                        Value = attr.AttrValue
                    });
                }
            }

            foreach (var attr in enemyAttrs.LevelIndependentAttributes.Attrs)
            {
                monster.Attrs.Add(new ATTR_INFO
                {
                    AttrType = attr.AttrType,
                    BasicValue = attr.AttrValue,
                    Value = attr.AttrValue
                });
            }

            container.MonsterList.Add(monster);

            if (container.MonsterList.Count >= ObjectsPerEnterViewMessage)
            {
                await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = container }, ct);
                container = new SCENE_OBJECT_DETAIL_CONTAINER();
            }
        }

        if (container.MonsterList.Count > 0)
        {
            await ctx.SendAsync(new SC_OBJECT_ENTER_VIEW { Detail = container }, ct);
        }
    }

    public async Task OnSceneLoadFinishAsync(PlayerSessionContext ctx, CS_SCENE_LOAD_FINISH _, CancellationToken ct)
    {
        await SyncSelfSceneAsync(ctx, SELF_INFO_REASON_TYPE.SlrEnterScene, ct);
        await RefreshVisibleObjectsAsync(ctx, ct);
    }

    public async Task OnMoveObjectMoveAsync(PlayerSessionContext ctx, CS_MOVE_OBJECT_MOVE req, CancellationToken ct)
    {
        var charBag = ctx.Player.CharBag;
        var teamIdx = charBag.CurrTeamIndex;
        if (teamIdx < 0 || teamIdx >= charBag.Teams.Count)
            return;

        var leaderObjId = charBag.Teams[teamIdx].LeaderObjId;
        var sceneModified = false;

        foreach (var moveInfo in req.MoveInfo)
        {
            if (moveInfo.SceneNumId != ctx.Player.Scene.LevelId)
                continue;
            var motion = moveInfo.MotionInfo;
            if (motion?.Position is null || motion.Rotation is null)
                continue;

            var pos = new Vec3(motion.Position.X, motion.Position.Y, motion.Position.Z);
            var rot = new Vec3(motion.Rotation.X, motion.Rotation.Y, motion.Rotation.Z);

            if (!ctx.Level.TryMoveObject(moveInfo.Objid, pos, rot))
                continue;

            if (moveInfo.Objid == leaderObjId && motion.State == MOTION_STATE.MotionWalk)
            {
                ctx.Player.Scene.Position = [pos.X, pos.Y, pos.Z];
                ctx.Player.Scene.Rotation = [rot.X, rot.Y, rot.Z];
                sceneModified = true;
            }
        }

        if (sceneModified)
            await ctx.SaveAsync(ct);
    }

    public async Task OnSceneRepatriateAsync(PlayerSessionContext ctx, CS_SCENE_REPATRIATE req, CancellationToken ct)
    {
        if (ctx.Player.Scene.LevelId != req.SceneNumId)
            return;
        if (!ctx.Assets.LevelsByNumId.TryGetValue(ctx.Player.Scene.LevelId, out var levelConfig))
            return;

        ctx.Player.Scene.Position = [levelConfig.PlayerInitPos.X, levelConfig.PlayerInitPos.Y, levelConfig.PlayerInitPos.Z];
        ctx.Player.Scene.Rotation = [levelConfig.PlayerInitRot.X, levelConfig.PlayerInitRot.Y, levelConfig.PlayerInitRot.Z];

        await ctx.SaveAsync(ct);
        await BeginChangeSceneAsync(ctx, ct);
    }

    public async Task OnSceneTeleportAsync(PlayerSessionContext ctx, CS_SCENE_TELEPORT req, CancellationToken ct)
    {
        if (!ctx.Assets.TeleportValidations.TryGetValue(req.TpPosId, out var tpData))
        {
            _logger.LogWarning("UID {Uid}: invalid teleport id '{TpPosId}'.", ctx.Uid, req.TpPosId);
            return;
        }

        ctx.Player.Scene.LevelId = req.SceneNumId;
        ctx.Player.Scene.Position = [tpData.Position.X, tpData.Position.Y, tpData.Position.Z];

        var targetDomainId = ctx.Assets.ResolveDomainForLevel(req.SceneNumId);
        FactoryChapterState? switchedChapter = null;
        if (!string.IsNullOrEmpty(targetDomainId) &&
            !string.Equals(targetDomainId, ctx.Player.Factory.CurrentChapterId, StringComparison.Ordinal))
        {
            ctx.Player.Factory.CurrentChapterId = targetDomainId;
            switchedChapter = ctx.Player.Factory.GetOrAddChapter(targetDomainId);
        }

        _logger.LogInformation(
            "UID {Uid}: teleporting to scene '{SceneId}' (numId={NumId}) pos=({X}, {Y}, {Z}).",
            ctx.Uid,
            tpData.SceneId ?? "unknown",
            req.SceneNumId,
            tpData.Position.X,
            tpData.Position.Y,
            tpData.Position.Z);

        await ctx.SaveAsync(ct);

        if (switchedChapter is not null)
        {
            await ctx.SendAsync(new SC_FACTORY_MODIFY_SCOPE
            {
                ScopeName = 1,
                CurrentChapterId = targetDomainId
            }, ct);

            var (powerGen, powerCost, isStopped) = LoginSyncService.ComputeChapterPower(switchedChapter);
            await ctx.SendAsync(new SC_FACTORY_HS
            {
                Tms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ChapterId = targetDomainId,
                Blackboard = new SCD_FACTORY_HS_BB
                {
                    Power = new SCD_FACTORY_HS_BB_POWER
                    {
                        PowerGenLastSec = powerGen,
                        PowerCostSum = powerCost,
                        PowerSaveMax = 100_000,
                        PowerSaveCurrent = switchedChapter.PowerSaveCurrent,
                        IsStopByPower = isStopped,
                        BackupLastStartTs = switchedChapter.BackupLastStartTs
                    }
                }
            }, ct);
        }

        await BeginChangeSceneAsync(ctx, ct);
    }

    private static void PackCharacterSkills(
        BATTLE_MGR_INFO battleInfo,
        AssetManager assets,
        string templateId,
        CharRecord? ch)
    {
        ulong instSeq = 101;
        var potentialLv = ch is not null ? Math.Max(1, (int)ch.PotentialLevel) : 1;

        if (assets.CharSkillMap.TryGetValue(templateId, out var skills))
        {
            foreach (var name in skills.AllSkills)
            {
                var skillLv = ch is not null && ch.SkillLevels.TryGetValue(name, out var slv) && slv > 0
                    ? slv
                    : 1;
                battleInfo.SkillList.Add(MakeServerSkill(name, instSeq++, skillLv, potentialLv));
            }
        }

        foreach (var commonSkill in assets.CommonCharacterSkills)
        {
            battleInfo.SkillList.Add(MakeServerSkill(commonSkill.SkillId, instSeq++, 1, potentialLv));
        }
    }

    private static SERVER_SKILL MakeServerSkill(string skillId, ulong instId, int level = 1, int potentialLv = 1) => new()
    {
        SkillId = new TEMPLATE_ID
        {
            StrId = skillId,
            Type = BATTLE_ACTION_OWNER_TYPE.Skill
        },
        Blackboard = new BATTLE_BLACKBOARD(),
        InstId = instId,
        Level = Math.Max(1, level),
        Source = BATTLE_SKILL_SOURCE.Default,
        PotentialLv = Math.Max(1, potentialLv),
        IsEnable = true
    };
}
