using System;
using System.Linq;
using System.Transactions;
using RSBot.Core;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Training.Bundle.Avoidance;

internal class AvoidanceBundle : IBundle
{
    /// <summary>
    ///     Gets the avoidance list.
    /// </summary>
    /// <value>
    ///     The avoidance list.
    /// </value>
    public MonsterRarity[] AvoidanceList =>
        PlayerConfig.Profile.Avoidance.AvoidMonsters?.ToArray() ?? Array.Empty<MonsterRarity>();

    /// <summary>
    ///     Gets the preferance list.
    /// </summary>
    /// <value>
    ///     The preferance list.
    /// </value>
    public MonsterRarity[] PreferanceList =>
        PlayerConfig.Profile.Avoidance.PreferMonsters?.ToArray() ?? Array.Empty<MonsterRarity>();

    /// <summary>
    ///     Gets the berserk list.
    /// </summary>
    /// <value>
    ///     The berserk list.
    /// </value>
    public MonsterRarity[] BerserkerList =>
        PlayerConfig.Profile.Avoidance.BerserkMonsters?.ToArray() ?? Array.Empty<MonsterRarity>();

    /// <summary>
    ///     Gets the avoidance monster code list.
    /// </summary>
    public string[] AvoidanceCodeList =>
        PlayerConfig.Profile.Avoidance.AvoidMonsterCodes?.ToArray() ?? Array.Empty<string>();

    /// <summary>
    ///     Gets the preference monster code list.
    /// </summary>
    public string[] PreferanceCodeList =>
        PlayerConfig.Profile.Avoidance.PreferMonsterCodes?.ToArray() ?? Array.Empty<string>();

    /// <summary>
    ///     Gets the berserk monster code list.
    /// </summary>
    public string[] BerserkerCodeList =>
        PlayerConfig.Profile.Avoidance.BerserkMonsterCodes?.ToArray() ?? Array.Empty<string>();

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke() { }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh() { }

    public void Stop()
    {
        //Nothing to do
    }

    private static bool IsSameRarity(MonsterRarity r1, MonsterRarity r2)
    {
        if (r1 == r2)
            return true;

        if (r1 == (MonsterRarity.Unique | MonsterRarity.Unique2))
            return r2 == MonsterRarity.Unique || r2 == MonsterRarity.Unique2;

        return false;
    }

    private static bool IsSameMonsterCode(string configuredCode, string codeName)
    {
        if (string.IsNullOrWhiteSpace(configuredCode) || string.IsNullOrWhiteSpace(codeName))
            return false;

        return string.Equals(configuredCode.Trim(), codeName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(MonsterRarity rarity, string codeName, MonsterRarity[] rarityList, string[] codeList)
    {
        if (rarityList.Any(r => IsSameRarity(r, rarity)))
            return true;

        return codeList.Any(code => IsSameMonsterCode(code, codeName));
    }

    /// <summary>
    ///     Avoids the monster.
    /// </summary>
    /// <param name="monster">The monster.</param>
    /// <returns></returns>
    public bool AvoidMonster(SpawnedMonster monster) =>
        monster != null
        && Matches(monster.Rarity, monster.Record?.CodeName, AvoidanceList, AvoidanceCodeList);

    /// <summary>
    ///     Prefers the monster.
    /// </summary>
    /// <param name="monster">The monster.</param>
    /// <returns></returns>
    public bool PreferMonster(SpawnedMonster monster) =>
        monster != null
        && Matches(monster.Rarity, monster.Record?.CodeName, PreferanceList, PreferanceCodeList);

    /// <summary>
    ///     Use Berserk on monster.
    /// </summary>
    /// <param name="monster">The monster.</param>
    /// <returns></returns>
    public bool UseBerserkOnMonster(SpawnedMonster monster) =>
        monster != null
        && Matches(monster.Rarity, monster.Record?.CodeName, BerserkerList, BerserkerCodeList);
}
