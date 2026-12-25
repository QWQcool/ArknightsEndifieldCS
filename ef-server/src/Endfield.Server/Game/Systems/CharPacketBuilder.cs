using Endfield.Proto;
using Endfield.Server.Assets;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

public static class CharPacketBuilder
{
    public static CHAR_INFO? BuildCharInfo(CharRecord ch, AssetManager assets, bool includeTalents)
    {
        if (!assets.CharNumToStr.TryGetValue(ch.TemplateId, out var templateId))
            return null;

        var charInfo = new CHAR_INFO
        {
            Objid = ch.ObjId,
            Templateid = templateId,
            CharType = CHAR_TYPE.DefaultType,
            Level = ch.Level,
            Exp = ch.Exp,
            IsDead = ch.IsDead,
            WeaponId = ch.WeaponInstId,
            OwnTime = ch.OwnTime,
            EquipMedicineId = ch.EquipMedicineId,
            PotentialLevel = ch.PotentialLevel,
            BattleInfo = new BATTLE_INFO
            {
                Hp = ch.Hp,
                Ultimatesp = ch.UltimateSp
            },
            BattleMgrInfo = new BATTLE_MGR_INFO
            {
                MsgGeneration = unchecked((uint)ch.ObjId),
                BattleInstId = ch.ObjId,
                PartInstInfo = new BATTLE_PART_INST_INFO()
            },
            TrialData = new TRIAL_CHAR_DATA()
        };

        if (assets.CharSkillMap.TryGetValue(templateId, out var skills))
        {
            charInfo.NormalSkill = skills.NormalSkill;
            var skillInfo = new SKILL_INFO
            {
                NormalSkill = skills.NormalSkill,
                ComboSkill = skills.ComboSkill,
                UltimateSkill = skills.UltimateSkill,
                DispNormalAttackSkill = skills.AttackSkill
            };

            var skillMaxLv = includeTalents
                ? (int)Math.Min(3 + ch.Talents.CharBreak * 3, 12)
                : 3;

            foreach (var skillId in skills.AllSkills)
            {
                var skillLv = ch.SkillLevels.TryGetValue(skillId, out var persistedLv) && persistedLv > 0
                    ? Math.Min(persistedLv, skillMaxLv)
                    : (includeTalents ? skillMaxLv : 1);

                skillInfo.LevelInfo.Add(new SKILL_LEVEL_INFO
                {
                    SkillId = skillId,
                    SkillMaxLevel = skillMaxLv,
                    SkillLevel = skillLv
                });
            }

            charInfo.SkillInfo = skillInfo;
        }

        foreach (var (potLv, cgId) in ch.PotentialCg)
            charInfo.PotentialCg[potLv] = cgId;
        foreach (var (potLv, ts) in ch.PotentialUnlockTs)
            charInfo.PotentialUnlockTs[potLv] = ts;
        foreach (var (slotId, eqId) in ch.Equips)
            charInfo.EquipCol[slotId] = eqId;

        if (includeTalents && assets.CharGrowths.TryGetValue(templateId, out var growth))
        {
            var latestBreak = !string.IsNullOrEmpty(ch.LatestBreakNode)
                ? ch.LatestBreakNode
                : ResolveLatestBreakNode(growth, ch.Talents.CharBreak);

            var talent = new TALENT
            {
                LatestBreakNode = latestBreak
            };

            var unlockedSet = new HashSet<string>(ch.UnlockedTalentNodes, StringComparer.Ordinal);

            foreach (var pair in growth.TalentNodeMap)
            {
                var node = pair.Value;
                switch (node.NodeType)
                {
                    case EndfieldConstants.TalentNodeAttr:
                        if ((node.AttributeNodeInfo is not null && node.AttributeNodeInfo.BreakStage <= ch.Talents.Attr) ||
                            unlockedSet.Contains(node.NodeId))
                            talent.AttrNodes.Add(node.NodeId);
                        break;
                    case EndfieldConstants.TalentNodePassiveSkill:
                        if ((node.PassiveSkillNodeInfo is not null && node.PassiveSkillNodeInfo.BreakStage <= ch.Talents.PassiveSkill) ||
                            unlockedSet.Contains(node.NodeId))
                            talent.LatestPassiveSkillNodes.Add(node.NodeId);
                        break;
                    case EndfieldConstants.TalentNodeFactorySkill:
                        if ((node.FactorySkillNodeInfo is not null && node.FactorySkillNodeInfo.BreakStage <= ch.Talents.FactorySkill) ||
                            unlockedSet.Contains(node.NodeId))
                            talent.LatestFactorySkillNodes.Add(node.NodeId);
                        break;
                }
            }

            charInfo.Talent = talent;
        }

        return charInfo;
    }

    public static SCD_ITEM_GRID BuildWeaponGrid(WeaponRecord weapon, ulong equipCharObjId)
    {
        return new SCD_ITEM_GRID
        {
            Count = 1,
            Inst = new ITEM_INST
            {
                InstId = weapon.InstId,
                IsLock = weapon.IsLocked,
                ItemFlag = weapon.IsLocked ? ITEM_FLAG.ItemLock : ITEM_FLAG.ItemNormal,
                Weapon = new WEAPON_DATA
                {
                    InstId = weapon.InstId,
                    TemplateId = weapon.TemplateId,
                    Exp = weapon.Exp,
                    WeaponLv = weapon.WeaponLv,
                    RefineLv = weapon.RefineLv,
                    BreakthroughLv = weapon.BreakthroughLv,
                    AttachGemId = weapon.AttachGemId,
                    EquipCharId = equipCharObjId
                }
            }
        };
    }

    private static string ResolveLatestBreakNode(CharGrowthData growth, uint breakStage)
    {
        var best = "";
        uint bestStage = 0;

        foreach (var pair in growth.CharBreakCostMap)
        {
            var node = pair.Value;
            if (node.NodeType != EndfieldConstants.TalentNodeCharBreak)
                continue;
            if (node.BreakStage <= breakStage && node.BreakStage > bestStage)
            {
                bestStage = node.BreakStage;
                best = node.NodeId;
            }
        }

        return best;
    }
}
