using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;

namespace RSBot.Skills
{
    public class SkillsManager
    {
        private const int _numMonsterTypes = 10;

        public SkillsManager()
        {
            SubscribeEvents();
        }

        private void SubscribeEvents()
        {
            EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);

            EventManager.SubscribeEvent("OnSkillUpgraded", new Action<SkillInfo, SkillInfo>(OnSkillUpgraded));
            EventManager.SubscribeEvent("OnWithdrawSkill", new Action<SkillInfo, SkillInfo>(OnWithdrawSkill));

            EventManager.SubscribeEvent("OnResurrectionRequest", OnResurrectionRequest);
        }

        #region Events
        /// <summary>
        ///     Main_s the on load character.
        /// </summary>
        private void OnLoadCharacter()
        {
            ReloadFromConfig();
        }

        public static void ReloadFromConfig()
        {
            ApplyAttackSkills();
            ApplyBuffSkills();

            var skills = PlayerConfig.Profile.Skills;
            SkillManager.ResurrectionSkill =
                skills.ResurrectionSkillId != 0
                    ? Game.Player.Skills.GetSkillInfoById(skills.ResurrectionSkillId)
                    : null;
            SkillManager.ImbueSkill =
                skills.ImbueSkillId != 0 ? Game.Player.Skills.GetSkillInfoById(skills.ImbueSkillId) : null;
            SkillManager.TeleportSkill =
                skills.TeleportSkillId != 0 ? Game.Player.Skills.GetSkillInfoById(skills.TeleportSkillId) : null;
        }

        private void OnSkillUpgraded(SkillInfo oldSkill, SkillInfo newSkill)
        {
            Log.Notify($"The skill [{newSkill}] has been upgraded!");

            CheckSkillWithdrawnOrUpgraded(oldSkill, newSkill);
        }

        private void OnWithdrawSkill(SkillInfo oldSkill, SkillInfo newSkill)
        {
            Log.Notify($"The skill [{oldSkill}] was withdrawn.");

            CheckSkillWithdrawnOrUpgraded(oldSkill, newSkill);
        }

        private void OnResurrectionRequest()
        {
            if (Game.AcceptanceRequest != null && PlayerConfig.Profile.Skills.AcceptResurrection)
                Game.AcceptanceRequest.Accept();
        }

        #endregion

        /// <summary>
        ///     Applies the attack skills.
        /// </summary>
        public static void ApplyAttackSkills()
        {
            foreach (var collection in SkillManager.Skills.Values)
                collection.Clear();
            SkillManager.MonsterGroupSkills.Clear();

            for (var i = 0; i < _numMonsterTypes; i++)
            {
                if (!PlayerConfig.Profile.Skills.AttackSkillsByRarity.TryGetValue(i, out var skillIds))
                    continue;

                foreach (var skillId in skillIds)
                {
                    var skillInfo = Game.Player.Skills.GetSkillInfoById(skillId);
                    if (skillInfo == null)
                        continue;

                    switch (i)
                    {
                        case 1:
                            SkillManager.Skills[MonsterRarity.Champion].Add(skillInfo);
                            continue;
                        case 2:
                            SkillManager.Skills[MonsterRarity.Giant].Add(skillInfo);
                            continue;
                        case 3:
                            SkillManager.Skills[MonsterRarity.GeneralParty].Add(skillInfo);
                            continue;
                        case 4:
                            SkillManager.Skills[MonsterRarity.ChampionParty].Add(skillInfo);
                            continue;
                        case 5:
                            SkillManager.Skills[MonsterRarity.GiantParty].Add(skillInfo);
                            continue;
                        case 6:
                            SkillManager.Skills[MonsterRarity.Elite].Add(skillInfo);
                            continue;
                        case 7:
                            SkillManager.Skills[MonsterRarity.EliteStrong].Add(skillInfo);
                            continue;
                        case 8:
                            SkillManager.Skills[MonsterRarity.Unique].Add(skillInfo);
                            continue;
                        case 9:
                            SkillManager.Skills[MonsterRarity.Event].Add(skillInfo);
                            continue;
                        default:
                            SkillManager.Skills[MonsterRarity.General].Add(skillInfo);
                            continue;
                    }
                }
            }

            var groups = PlayerConfig.Profile.Skills.AttackSkillGroups;
            if (groups == null)
                return;

            foreach (var group in groups)
            {
                if (group?.SkillIds == null || group.MonsterCodes == null || group.MonsterCodes.Count == 0)
                    continue;

                var groupSkills = new List<SkillInfo>();
                foreach (var skillId in group.SkillIds)
                {
                    var skillInfo = Game.Player.Skills.GetSkillInfoById(skillId);
                    if (skillInfo != null && !groupSkills.Contains(skillInfo))
                        groupSkills.Add(skillInfo);
                }

                if (groupSkills.Count == 0)
                    continue;

                foreach (var code in group.MonsterCodes)
                {
                    var normalized = code?.Trim();
                    if (string.IsNullOrWhiteSpace(normalized))
                        continue;
                    if (!SkillManager.MonsterGroupSkills.ContainsKey(normalized))
                        SkillManager.MonsterGroupSkills[normalized] = groupSkills;
                }
            }
        }

        /// <summary>
        ///     Applies the buff skills.
        /// </summary>
        public static void ApplyBuffSkills()
        {
            SkillManager.Buffs.Clear();

            Game.Player.TryGetAbilitySkills(out var abilitySkills);

            foreach (var buffId in PlayerConfig.Profile.Skills.BuffSkills)
            {
                var skillInfo = Game.Player.Skills.GetSkillInfoById(buffId);
                if (skillInfo == null)
                {
                    skillInfo = abilitySkills.FirstOrDefault(p => p.Id == buffId);
                    if (skillInfo == null)
                        continue;
                }

                SkillManager.Buffs.Add(skillInfo);
            }
        }

        public static void SaveSkills(string monsterType, uint[] skills)
        {
            if (monsterType == "RSBot.Skills.Buffs" || monsterType == "Buffs")
            {
                PlayerConfig.Profile.Skills.BuffSkills.Clear();
                PlayerConfig.Profile.Skills.BuffSkills.AddRange(skills);
            }
            else
            {
                var indexStr = monsterType.Replace("RSBot.Skills.Attacks_", "");
                if (int.TryParse(indexStr, out var rarityIndex))
                {
                    if (!PlayerConfig.Profile.Skills.AttackSkillsByRarity.ContainsKey(rarityIndex))
                        PlayerConfig.Profile.Skills.AttackSkillsByRarity[rarityIndex] = new();

                    PlayerConfig.Profile.Skills.AttackSkillsByRarity[rarityIndex].Clear();
                    PlayerConfig.Profile.Skills.AttackSkillsByRarity[rarityIndex].AddRange(skills);
                }
            }

            PlayerConfig.Save();
        }

        public static void CheckSkillWithdrawnOrUpgraded(SkillInfo oldSkill, SkillInfo newSkill)
        {
            for (var i = 0; i < _numMonsterTypes; i++)
            {
                if (!PlayerConfig.Profile.Skills.AttackSkillsByRarity.TryGetValue(i, out var skills))
                    continue;

                var index = skills.IndexOf(oldSkill.Id);
                if (index == -1)
                    continue;

                if (oldSkill.Id == newSkill.Id)
                    skills.RemoveAt(index);
                else
                    skills[index] = newSkill.Id;
            }

            if (PlayerConfig.Profile.Skills.AttackSkillGroups != null)
            {
                foreach (var group in PlayerConfig.Profile.Skills.AttackSkillGroups)
                {
                    if (group?.SkillIds == null)
                        continue;
                    var groupIndex = group.SkillIds.IndexOf(oldSkill.Id);
                    if (groupIndex == -1)
                        continue;
                    if (oldSkill.Id == newSkill.Id)
                        group.SkillIds.RemoveAt(groupIndex);
                    else
                        group.SkillIds[groupIndex] = newSkill.Id;
                }
            }

            var buffs = PlayerConfig.Profile.Skills.BuffSkills;
            var buffIndex = buffs.IndexOf(oldSkill.Id);
            if (buffIndex != -1)
            {
                // remove skill
                if (newSkill.Id == oldSkill.Id)
                    buffs.RemoveAt(buffIndex);
                else
                    buffs[buffIndex] = newSkill.Id;
            }

            if (PlayerConfig.Profile.Skills.ResurrectionSkillId == oldSkill.Id)
            {
                if (oldSkill.Id == newSkill.Id)
                {
                    SkillManager.ResurrectionSkill = null;
                    PlayerConfig.Profile.Skills.ResurrectionSkillId = 0;
                }
                else
                {
                    PlayerConfig.Profile.Skills.ResurrectionSkillId = newSkill.Id;
                    SkillManager.ResurrectionSkill = newSkill;
                }
            }

            if (PlayerConfig.Profile.Skills.ImbueSkillId == oldSkill.Id)
            {
                if (oldSkill.Id == newSkill.Id)
                {
                    SkillManager.ImbueSkill = null;
                    PlayerConfig.Profile.Skills.ImbueSkillId = 0;
                }
                else
                {
                    PlayerConfig.Profile.Skills.ImbueSkillId = newSkill.Id;
                    SkillManager.ImbueSkill = newSkill;
                }
            }

            if (PlayerConfig.Profile.Skills.TeleportSkillId == oldSkill.Id)
            {
                if (oldSkill.Id == newSkill.Id)
                {
                    SkillManager.TeleportSkill = null;
                    PlayerConfig.Profile.Skills.TeleportSkillId = 0;
                }
                else
                {
                    PlayerConfig.Profile.Skills.TeleportSkillId = newSkill.Id;
                    SkillManager.TeleportSkill = newSkill;
                }
            }

            ApplyAttackSkills();
            ApplyBuffSkills();

            PlayerConfig.Save();
        }

        public static void SetImbueSkill(SkillInfo imbue)
        {
            SkillManager.ImbueSkill = imbue;
            PlayerConfig.Profile.Skills.ImbueSkillId = imbue == null ? 0 : imbue.Id;
            PlayerConfig.Save();
        }

        public static void SetResurrectionSkill(SkillInfo skill)
        {
            SkillManager.ResurrectionSkill = skill;
            PlayerConfig.Profile.Skills.ResurrectionSkillId = skill == null ? 0 : skill.Id;
            PlayerConfig.Save();
        }

        public static void SetTeleportSkill(uint skillId)
        {
            PlayerConfig.Profile.Skills.TeleportSkillId = skillId;
            PlayerConfig.Save();

            SkillManager.TeleportSkill = Game.Player.Skills.GetSkillInfoById(skillId);
        }
    }
}
