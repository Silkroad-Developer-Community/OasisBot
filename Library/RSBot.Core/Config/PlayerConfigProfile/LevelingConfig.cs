using System.Collections.Generic;

namespace RSBot.Core.PlayerConfigProfile
{
    public class LevelingConfig
    {
        public bool AutoAllocateStatPoints { get; set; } = false;
        public double StrengthPercent { get; set; } = 100;
        public bool IncludeEquipmentInStatAllocation { get; set; } = false;
        public bool AllocateStatPointsWhenBotStopped { get; set; } = false;

        public bool AutoLearnMastery { get; set; } = false;
        public bool LearnMasteryWhenBotStopped { get; set; } = false;
        public bool LearnMasterySkillsWhenBotStopped { get; set; } = false;
        public List<uint> SelectedMasteryIds { get; set; } = new();
        public int MasteryGap { get; set; } = 0;
        public int MasteryLimitMultiplier { get; set; } = 2;
        public int MasteryLimitExtra { get; set; } = 0;
    }
}
