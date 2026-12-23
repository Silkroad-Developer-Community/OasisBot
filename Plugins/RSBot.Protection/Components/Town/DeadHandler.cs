using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace RSBot.Protection.Components.Town;

public class DeadHandler : AbstractTownHandler
{
    private const int ResurrectRetryIntervalMs = 1000;
    private const int ResurrectMaxAttempts = 15;
    private static int _resurrectRequestId;

    /// <summary>
    ///     Initializes this instance.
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
        EventManager.SubscribeEvent("OnPlayerDied", OnPlayerDied);
    }

    /// <summary>
    ///     Cores the entity life state changed.
    /// </summary>
    private static async void OnPlayerDied()
    {
        var player = Game.Player;
        if (!Kernel.Bot.Running || player == null)
            return;

        var requestId = Interlocked.Increment(ref _resurrectRequestId);

        if (player.Level < 10)
        {
            await Task.Delay(5000);
            await ResurrectWithRetryAsync(player, 2, requestId);
            return;
        }

        if (!PlayerConfig.Profile.Protection.CheckDead)
            return;

        if (player.State.LifeState != LifeState.Dead)
            return;

        var itemsToUse = PlayerConfig.Profile.Inventory.AutoUseAccordingToPurpose;
        var inventoryItem = player.Inventory.GetItem(new TypeIdFilter(3, 3, 13, 6), p =>
            itemsToUse.Contains(p.Record.CodeName)
        );
        if (inventoryItem != null)
        {
            inventoryItem.Use();
            return;
        }

        var timeOut = Math.Max(0, PlayerConfig.Profile.Protection.DeadTimeoutSeconds);

        Log.Warn($"Resurrect at the specified point in {timeOut} seconds");

        if (timeOut > 0)
            await Task.Delay(timeOut * 1000);

        await ResurrectWithRetryAsync(player, 1, requestId);
    }

    private static async Task ResurrectWithRetryAsync(RSBot.Core.Objects.Player player, byte option, int requestId)
    {
        for (var attempt = 0; attempt < ResurrectMaxAttempts; attempt++)
        {
            if (Volatile.Read(ref _resurrectRequestId) != requestId)
                return;

            if (!ReferenceEquals(Game.Player, player) || player.State.LifeState != LifeState.Dead)
                return;

            var isTeleporting = player.Teleportation?.IsTeleporting == true;
            if (Game.Ready && !isTeleporting)
            {
                var packet = new Packet(0x3053);
                packet.WriteByte(option);
                PacketManager.SendPacket(packet, PacketDestination.Server);
            }

            if (attempt == ResurrectMaxAttempts - 1)
                break;

            await Task.Delay(ResurrectRetryIntervalMs);
        }

        if (
            Volatile.Read(ref _resurrectRequestId) == requestId
            && ReferenceEquals(Game.Player, player)
            && player.State.LifeState == LifeState.Dead
        )
            Log.Warn("Could not resurrect after multiple attempts.");
    }
}
