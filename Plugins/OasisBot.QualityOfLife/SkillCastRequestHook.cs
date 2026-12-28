using System;
using System.IO;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Intercepts client-originated skill casts, equips the required weapon before forwarding
///     the cast, and tracks the cast window for skill recovery movement abuse.
/// </summary>
public class SkillCastRequestHook : IPacketHook
{
    private static readonly object EquipLock = new();

    public ushort Opcode => 0x7074;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        if (Game.Player == null)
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
            if (record == null)
                return packet;

            var weaponSwitching = GlobalConfig.Profile.QualityOfLife.WeaponSwitching;
            if (!weaponSwitching || SkillManager.IsSkillWeaponReady(record))
            {
                SkillRecoveryAbuse.OnSkillCastRequested(skillId, record);
                return packet;
            }

            Task.Run(() =>
            {
                lock (EquipLock)
                {
                    if (!GlobalConfig.Profile.QualityOfLife.WeaponSwitching || Game.Player == null)
                        return;

                    if (!SkillManager.CheckSkillRequired(record))
                        return;

                    SkillRecoveryAbuse.OnSkillCastRequested(skillId, record);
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
