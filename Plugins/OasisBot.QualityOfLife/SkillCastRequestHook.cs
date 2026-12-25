using System;
using System.IO;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Intercepts client-originated skill casts and equips the required weapon before forwarding
///     the cast, so weapon switching also works during manual gameplay / PvP.
/// </summary>
public class SkillCastRequestHook : IPacketHook
{
    private static readonly object EquipLock = new();

    public ushort Opcode => 0x7074;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        if (!GlobalConfig.Profile.QualityOfLife.WeaponSwitching || Game.Player == null)
            return packet;

        try
        {
            var copy = new Packet(packet);
            copy.SeekRead(0, SeekOrigin.Begin);

            var command = copy.ReadByte();
            var action = copy.ReadByte();
            if (command != (byte)ActionCommandType.Execute || action != (byte)ActionType.Cast)
                return packet;

            var skillId = copy.ReadUInt();
            if (skillId == 0)
                return packet;

            var skillInfo = Game.Player.Skills.GetSkillInfoById(skillId);
            var record = skillInfo?.Record ?? Game.ReferenceManager.GetRefSkill(skillId);
            if (record == null || SkillManager.IsSkillWeaponReady(record))
                return packet;

            Task.Run(() =>
            {
                lock (EquipLock)
                {
                    if (!GlobalConfig.Profile.QualityOfLife.WeaponSwitching || Game.Player == null)
                        return;

                    if (!SkillManager.CheckSkillRequired(record))
                        return;

                    var forward = new Packet(copy);
                    PacketManager.SendPacket(forward, PacketDestination.Server);
                    Log.Debug(
                        $"Equipped required weapon and forwarded skill cast [{record.Basic_Code}]."
                    );
                }
            });

            return null;
        }
        catch
        {
            return packet;
        }
    }
}
