using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Training.Bundle.Loot;

internal class LootBundle : IBundle
{
    /// <summary>
    ///     Gets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public LootConfig Config { get; private set; }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        PickupManager.UpdateAbilityPetSettings();

        // Ability pet pickup is independent from manual character pickup: it should still
        // collect filtered items while the bot is running even when "Pickup while botting" is off.
        if (Config.UseAbilityPet && Game.Player.HasActiveAbilityPet && !PickupManager.RunningAbilityPetPickup)
            PickupManager.RunAbilityPet(Container.Bot.Area.Position, Container.Bot.Area.Radius);

        if (Bundles.Loot.Config.DontPickupWhileBotting)
            return;

        if ((Bundles.Loot.Config.DontPickupInBerzerk && Game.Player.Berzerking) || ScriptManager.Running)
            return;

        //Don't pickup if a mob is selected
        if (Game.SelectedEntity is SpawnedMonster monster && monster.State.LifeState == LifeState.Alive)
            return;

        PickupManager.RunPlayer(Game.Player.Position, Container.Bot.Area.Position, Container.Bot.Area.Radius);
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new LootConfig
        {
            UseAbilityPet = PlayerConfig.Profile.Pickup.UseAbilityPet,
            DontPickupWhileBotting = !PlayerConfig.Profile.Pickup.PickupWhileBotting,
            DontPickupInBerzerk = !PlayerConfig.Profile.Pickup.PickupInBerzerk,
        };
    }

    public void Stop()
    {
        PickupManager.Stop();
    }
}
