using System;
using System.Linq;
using System.Transactions;
using RSBot.Core;
using RSBot.Core.Objects;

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

        if(r1 == (MonsterRarity.Unique | MonsterRarity.Unique2))
            return r2 == MonsterRarity.Unique || r2 == MonsterRarity.Unique2;

        return false;
    }

    /// <summary>
    ///     Avoids the monster.
    /// </summary>
    /// <param name="rarity">The rarity.</param>
    /// <returns></returns>
    public bool AvoidMonster(MonsterRarity rarity) =>
        AvoidanceList.Any(r => IsSameRarity(r, rarity));

    /// <summary>
    ///     Prefers the monster.
    /// </summary>
    /// <param name="rarity">The rarity.</param>
    /// <returns></returns>
    public bool PreferMonster(MonsterRarity rarity) =>
        PreferanceList.Any(r => IsSameRarity(r, rarity));

    /// <summary>
    ///     Use Berserk on monster.
    /// </summary>
    /// <param name="rarity">The rarity.</param>
    /// <returns></returns>
    public bool UseBerserkOnMonster(MonsterRarity rarity) =>
        BerserkerList.Any(r => IsSameRarity(r, rarity));
}
