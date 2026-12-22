using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.Objects.Item;
using RSBot.Core.PlayerConfigProfile;

namespace RSBot.Core.Components;

public enum StatAllocationChoice
{
    None,
    Strength,
    Intelligence,
}

public sealed class LevelingSnapshot
{
    public string Character { get; set; } = string.Empty;
    public int Level { get; set; }
    public int MaxLevel { get; set; }
    public int HighestLevel { get; set; }
    public int StatPoints { get; set; }
    public int SkillPoints { get; set; }
    public int Strength { get; set; }
    public int Intelligence { get; set; }
    public int EquipmentStrength { get; set; }
    public int EquipmentIntelligence { get; set; }
    public int BaseStrength { get; set; }
    public int BaseIntelligence { get; set; }
    public int PhysicalBalance { get; set; }
    public int MagicalBalance { get; set; }
    public double TargetStrengthPercent { get; set; }
    public double TargetIntelligencePercent { get; set; }
    public bool IncludeEquipment { get; set; }
    public int TargetStrength { get; set; }
    public int TargetIntelligence { get; set; }
    public int ProjectedStrength { get; set; }
    public int ProjectedIntelligence { get; set; }
    public int MaxPhysicalBalance { get; set; }
    public int MaxMagicalBalance { get; set; }
}

public static class LevelingStatCalculator
{
    public const int BalanceCap = 120;
    private const int FreeStatPointsPerLevel = 3;

    private const uint MagicParamStrength = 0x737472; // "str"
    private const uint MagicParamStrengthJob = 0x7374726A; // "strj"
    private const uint MagicParamStrengthAvatar = 0x73747276; // "strv"
    private const uint MagicParamStrengthAdd = 0x73747261; // "stra"
    private const uint MagicParamIntelligence = 0x696E74; // "int"
    private const uint MagicParamIntelligenceJob = 0x696E746A; // "intj"
    private const uint MagicParamIntelligenceAvatar = 0x696E7476; // "intv"
    private const uint MagicParamIntelligenceAdd = 0x696E7461; // "inta"

    public static int GetMaxCharacterLevel()
    {
        var levelData = Game.ReferenceManager?.LevelData;
        if (levelData == null || levelData.Count == 0)
            return 140;

        return levelData.Keys.Max();
    }

    public static (int Strength, int Intelligence) GetEquipmentStatBonuses(Player player)
    {
        var strength = 0;
        var intelligence = 0;
        if (player == null)
            return (0, 0);

        if (player.Inventory != null)
        {
            foreach (var item in player.Inventory.GetEquippedPartItems())
                AccumulateItemBonuses(item, ref strength, ref intelligence);
        }

        if (player.Avatars != null)
        {
            foreach (var item in player.Avatars)
                AccumulateItemBonuses(item, ref strength, ref intelligence);
        }

        return (strength, intelligence);
    }

    public static (int Strength, int Intelligence) GetEvaluatedStats(
        Player player,
        bool includeEquipment,
        (int Strength, int Intelligence) equipment
    )
    {
        var strength = Math.Max(0, (int)player.Strength);
        var intelligence = Math.Max(0, (int)player.Intelligence);
        if (includeEquipment)
            return (strength, intelligence);

        return (Math.Max(0, strength - equipment.Strength), Math.Max(0, intelligence - equipment.Intelligence));
    }

    public static StatAllocationChoice ChooseNextStat(
        int strength,
        int intelligence,
        int remainingPoints,
        double strengthPercent
    )
    {
        if (remainingPoints <= 0)
            return StatAllocationChoice.None;

        var percent = Math.Clamp(strengthPercent, 0, 100);
        var pool = strength + intelligence + remainingPoints;
        var targetStrength = RoundPercent(pool, percent);
        var targetIntelligence = pool - targetStrength;
        var needStrength = targetStrength - strength;
        var needIntelligence = targetIntelligence - intelligence;

        if (needStrength <= 0 && needIntelligence <= 0)
            return StatAllocationChoice.None;
        if (needStrength <= 0)
            return StatAllocationChoice.Intelligence;
        if (needIntelligence <= 0)
            return StatAllocationChoice.Strength;

        return needStrength >= needIntelligence ? StatAllocationChoice.Strength : StatAllocationChoice.Intelligence;
    }

    public static LevelingSnapshot Calculate(Player player, LevelingConfig config)
    {
        config ??= new LevelingConfig();

        var maxLevel = GetMaxCharacterLevel();
        var highestLevel = Math.Max((int)player.Level, (int)player.MaxLevel);
        if (highestLevel <= 0)
            highestLevel = player.Level;

        var equipment = GetEquipmentStatBonuses(player);
        var totalStrength = Math.Max(0, (int)player.Strength);
        var totalIntelligence = Math.Max(0, (int)player.Intelligence);
        var baseStrength = Math.Max(0, totalStrength - equipment.Strength);
        var baseIntelligence = Math.Max(0, totalIntelligence - equipment.Intelligence);
        var includeEquipment = config.IncludeEquipmentInStatAllocation;
        var evaluatedStrength = includeEquipment ? totalStrength : baseStrength;
        var evaluatedIntelligence = includeEquipment ? totalIntelligence : baseIntelligence;
        var strengthPercent = Math.Clamp(config.StrengthPercent, 0, 100);
        var statPoints = Math.Max(0, (int)player.StatPoints);

        var currentPool = evaluatedStrength + evaluatedIntelligence + statPoints;
        var targetStrength = RoundPercent(currentPool, strengthPercent);
        var targetIntelligence = currentPool - targetStrength;

        var projectedEvaluated = ProjectAtMaxLevel(
            evaluatedStrength,
            evaluatedIntelligence,
            player.Level,
            maxLevel,
            statPoints,
            strengthPercent
        );
        var projectedStrength = includeEquipment
            ? projectedEvaluated.Strength
            : projectedEvaluated.Strength + equipment.Strength;
        var projectedIntelligence = includeEquipment
            ? projectedEvaluated.Intelligence
            : projectedEvaluated.Intelligence + equipment.Intelligence;

        return new LevelingSnapshot
        {
            Character = player.Name ?? string.Empty,
            Level = player.Level,
            MaxLevel = maxLevel,
            HighestLevel = highestLevel,
            StatPoints = statPoints,
            SkillPoints = Math.Max(0, (int)player.SkillPoints),
            Strength = totalStrength,
            Intelligence = totalIntelligence,
            EquipmentStrength = equipment.Strength,
            EquipmentIntelligence = equipment.Intelligence,
            BaseStrength = baseStrength,
            BaseIntelligence = baseIntelligence,
            PhysicalBalance = GetPhysicalBalance(totalStrength, highestLevel),
            MagicalBalance = GetMagicalBalance(totalIntelligence, highestLevel),
            TargetStrengthPercent = strengthPercent,
            TargetIntelligencePercent = 100 - strengthPercent,
            IncludeEquipment = includeEquipment,
            TargetStrength = targetStrength,
            TargetIntelligence = targetIntelligence,
            ProjectedStrength = projectedStrength,
            ProjectedIntelligence = projectedIntelligence,
            MaxPhysicalBalance = GetPhysicalBalance(projectedStrength, maxLevel),
            MaxMagicalBalance = GetMagicalBalance(projectedIntelligence, maxLevel),
        };
    }

    public static int GetPhysicalBalance(int strength, int level)
    {
        var maxLevel = Math.Max(1, level);
        var value = (strength + 2.0 * maxLevel + 14.0) * 100.0;
        var baseValue = (float)(((maxLevel - 1) * 7.0 + 56.0) * 0.8571428656578064);
        if (baseValue <= 0)
            return 0;

        return Math.Clamp((int)(value / baseValue), 0, BalanceCap);
    }

    public static int GetMagicalBalance(int intelligence, int level)
    {
        var maxLevel = Math.Max(1, level);
        var denominator = 5.0 * (maxLevel + 7.0) * 0.8;
        return Math.Clamp((int)(intelligence * 100.0 / denominator), 0, BalanceCap);
    }

    private static void AccumulateItemBonuses(InventoryItem item, ref int strength, ref int intelligence)
    {
        if (item?.MagicOptions == null)
            return;

        foreach (var option in item.MagicOptions)
        {
            if (option == null)
                continue;

            var record = option.Record;
            if (record == null)
                continue;

            var value = option.Value;
            switch (record.Param1)
            {
                case MagicParamStrength:
                    strength += (int)(value != 0 ? value : record.Level);
                    break;
                case MagicParamStrengthJob:
                case MagicParamStrengthAvatar:
                case MagicParamStrengthAdd:
                    strength += (int)value;
                    break;
                case MagicParamIntelligence:
                    intelligence += (int)(value != 0 ? value : record.Level);
                    break;
                case MagicParamIntelligenceJob:
                case MagicParamIntelligenceAvatar:
                case MagicParamIntelligenceAdd:
                    intelligence += (int)value;
                    break;
            }
        }
    }

    private static (int Strength, int Intelligence) ProjectAtMaxLevel(
        int strength,
        int intelligence,
        int currentLevel,
        int maxLevel,
        int unspentPoints,
        double strengthPercent
    )
    {
        var levelsRemaining = Math.Max(0, maxLevel - currentLevel);
        var strengthAfterLevels = Math.Max(0, strength + levelsRemaining);
        var intelligenceAfterLevels = Math.Max(0, intelligence + levelsRemaining);
        var freePoints = Math.Max(0, unspentPoints) + levelsRemaining * FreeStatPointsPerLevel;
        var simulatedStrength = strengthAfterLevels;
        var simulatedIntelligence = intelligenceAfterLevels;

        for (var index = 0; index < freePoints; index++)
        {
            var choice = ChooseNextStat(simulatedStrength, simulatedIntelligence, freePoints - index, strengthPercent);
            if (choice == StatAllocationChoice.Strength)
                simulatedStrength++;
            else if (choice == StatAllocationChoice.Intelligence)
                simulatedIntelligence++;
            else
                break;
        }

        return (simulatedStrength, simulatedIntelligence);
    }

    private static int RoundPercent(int total, double percent)
    {
        return (int)Math.Round(total * percent / 100.0, MidpointRounding.AwayFromZero);
    }
}
