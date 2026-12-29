using RSBot.Core.Components;
using RSBot.Core.Objects.Cos;

namespace RSBot.Core.Network.Hooks;

/// <summary>
///     Filters client-originated ability pet pickup requests through the bot's pickup
///     condition so automatic pet grabs cannot bypass the item filter.
/// </summary>
internal class CosPickupRequestHook : IPacketHook
{
    public ushort Opcode => 0x70C5;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        var uniqueId = packet.ReadUInt();
        var command = packet.ReadByte();

        if (command != (byte)CosCommand.Pickup)
            return packet;

        if (
            !PickupManager.UseAbilityPet
            || Game.Player?.AbilityPet == null
            || Game.Player.AbilityPet.UniqueId != uniqueId
        )
            return packet;

        var itemUniqueId = packet.ReadUInt();
        return PickupManager.IsPickupAllowed(itemUniqueId) ? packet : null;
    }
}
