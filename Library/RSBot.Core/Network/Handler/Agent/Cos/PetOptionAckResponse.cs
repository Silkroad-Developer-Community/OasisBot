using RSBot.Core.Event;

namespace RSBot.Core.Network.Handler.Agent;

internal class PetOptionAckResponse : IPacketHandler
{
    public ushort Opcode => 0xB420;

    public PacketDestination Destination => PacketDestination.Client;

    public void Invoke(Packet packet)
    {
        var result = packet.ReadByte();
        if (result == 2)
        {
            packet.ReadUShort(); // error code
            return;
        }
        if (result != 1)
            return;

        var uniqueId = packet.ReadUInt();
        packet.ReadByte(); // option kind
        var state = packet.ReadUInt();

        if (Game.Player.Growth?.UniqueId == uniqueId)
            Game.Player.Growth.Settings = unchecked((int)state);
        else if (Game.Player.Fellow?.UniqueId == uniqueId)
            Game.Player.Fellow.Settings = unchecked((int)state);
        else if (Game.Player.AbilityPet?.UniqueId == uniqueId)
            Game.Player.AbilityPet.Settings = unchecked((int)state);
        else
            return;

        EventManager.FireEvent("OnPetOptionUpdate", uniqueId);
    }
}
