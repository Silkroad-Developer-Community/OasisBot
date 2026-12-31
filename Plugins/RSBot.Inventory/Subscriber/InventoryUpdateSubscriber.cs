using System;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;

namespace RSBot.Inventory.Subscriber;

internal static class InventoryUpdateSubscriber
{
    private const int SortCooldownMs = 200;
    private static object _lock;
    private static long _lastSortTicks;

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    public static void SubscribeEvents()
    {
        _lock = new object();
        EventManager.SubscribeEvent("OnInventoryUpdate", OnInventoryUpdate);
    }

    private static void OnInventoryUpdate()
    {
        if (InventoryAutoSortGuard.IsSuppressed)
            return;

        var autoSort = PlayerConfig.Profile.Inventory.AutoSort;
        if (!autoSort)
            return;

        if (!Game.Ready || Game.Player?.Inventory == null)
            return;

        lock (_lock)
        {
            if (InventoryAutoSortGuard.IsSuppressed)
                return;

            if (!Game.Ready || Game.Player?.Inventory == null || Game.Player.Inventory.IsSorting)
                return;

            var now = Environment.TickCount64;
            if (now - _lastSortTicks < SortCooldownMs)
                return;

            _lastSortTicks = now;
            using (InventoryAutoSortGuard.Suppress())
            {
                Game.Player.Inventory.Sort();
            }
        }
    }
}
