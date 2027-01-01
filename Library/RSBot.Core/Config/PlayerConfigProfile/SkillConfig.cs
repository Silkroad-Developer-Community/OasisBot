using System.Collections.Generic;

namespace RSBot.Core.PlayerConfigProfile
{
    public class SkillAttackGroup
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<string> MonsterCodes { get; set; } = new();
        public List<uint> SkillIds { get; set; } = new();
    }

    public class SkillConfig
    {
        public const ushort DefaultResDelaySeconds = 120;
        public const ushort DefaultResRadius = 100;

        public uint ImbueSkillId { get; set; } = 0;
        public uint TeleportSkillId { get; set; } = 0;
        public uint ResurrectionSkillId { get; set; } = 0;

        public Dictionary<int, List<uint>> AttackSkillsByRarity { get; set; } =
            new()
            {
                [0] = new(),
                [1] = new(),
                [2] = new(),
                [3] = new(),
                [4] = new(),
                [5] = new(),
                [6] = new(),
                [7] = new(),
                [8] = new(),
                [9] = new(),
            };

        public List<SkillAttackGroup> AttackSkillGroups { get; set; } = new();

        public List<uint> BuffSkills { get; set; } = new();

        public bool UseSkillsInOrder { get; set; } = false;
        public bool UseDefaultAttack { get; set; } = true;
        public bool CastBuffsBetweenAttacks { get; set; } = true;
        public bool CastBuffsInBerserk { get; set; } = true;
        public bool CastBuffsDuringWalkBack { get; set; } = false;
        public bool CastBuffsInTowns { get; set; } = false;
        public bool UseTeleportSkill { get; set; } = false;
        public bool WarlockMode { get; set; } = false;
        public bool DoNotAttack { get; set; } = false;

        public bool AcceptResurrection { get; set; } = true;
        public bool ResurrectPartyMembers { get; set; } = false;
        public ushort? ResDelaySeconds { get; set; } = DefaultResDelaySeconds;
        public ushort? ResRadius { get; set; } = DefaultResRadius;

        public bool ShowAttacks { get; set; } = true;
        public bool ShowBuffs { get; set; } = true;
        public bool HideLowerLevelSkills { get; set; } = false;
    }
}
