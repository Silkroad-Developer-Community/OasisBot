using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects.Skill;

namespace RSBot.Core.Network.Handler.Agent;

internal class BuffTokenUpdateResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x3077;

    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Handles the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        Game.Ready = true;
        Game.Player.Teleportation = null;

        Log.Debug("Game loaded!");
        EventManager.FireEvent("OnTeleportComplete");

        SkillInfo.ClearServerCooldowns();

        var itemCount = packet.ReadByte();
        for (var i = 0; i < itemCount; i++)
        {
            packet.ReadUInt(); // item id
            packet.ReadInt(); // remaining milliseconds
        }

        var skillCount = packet.ReadByte();
        for (var i = 0; i < skillCount; i++)
        {
            var skillId = packet.ReadUInt();
            var milliseconds = packet.ReadInt();

            SkillInfo.SetServerCooldown(skillId, milliseconds);
            if (milliseconds > 0)
                Log.Debug($"Restored cooldown for skill [{skillId}]: {milliseconds} ms remaining.");
        }
    }
}
