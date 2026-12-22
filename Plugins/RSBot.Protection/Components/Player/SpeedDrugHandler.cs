using System;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Objects;

namespace RSBot.Protection.Components.Player;

public class SpeedDrugHandler
{
    private static DateTime _lastAttemptUtc = DateTime.MinValue;

    /// <summary>
    ///     Initialize the <see cref="SpeedDrugHandler" />
    /// </summary>
    public static void Initialize()
    {
        SubscribeEvents();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnTick", OnTick);
    }

    private static void OnTick()
    {
        if (!PlayerConfig.Profile.Protection.UseSpeedDrug || Game.Player == null)
            return;

        if (Game.Player.State.ActiveBuffs.FindIndex(p => p.Record.Params.Contains(1752396901)) >= 0)
            return;

        if (DateTime.UtcNow - _lastAttemptUtc < TimeSpan.FromMinutes(1))
            return;
        _lastAttemptUtc = DateTime.UtcNow;

        var item = Game.Player.Inventory.GetItem(new TypeIdFilter(3, 3, 13, 1), p =>
            p.Record.Desc1.Contains("_SPEED_")
        );
        item?.Use();
    }
}
