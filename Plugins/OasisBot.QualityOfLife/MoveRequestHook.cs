using RSBot.Core.Network;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Intercepts client-originated movement requests during a skill cast and holds them until
///     the cast finishes so they can be replayed during recovery.
/// </summary>
public class MoveRequestHook : IPacketHook
{
    public ushort Opcode => 0x7021;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        return SkillRecoveryAbuse.TryQueueMove(packet) ? null : packet;
    }
}
