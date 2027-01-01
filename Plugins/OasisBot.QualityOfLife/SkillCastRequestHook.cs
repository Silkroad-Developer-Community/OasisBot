using System;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Intercepts client-originated skill casts, redirects self-castable buffs with an invalid
///     target to the player, equips the required weapon before forwarding the cast, and tracks
///     the cast window for skill recovery movement abuse.
/// </summary>
public class SkillCastRequestHook : IPacketHook
{
    private static readonly object EquipLock = new();
    private const int TargetTypeOffset = 6;

    public ushort Opcode => 0x7074;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        if (Game.Player == null)
            return packet;

        try
        {
            var bytes = packet.GetBytes();
            if (bytes == null || bytes.Length < TargetTypeOffset + 1)
                return packet;

            var command = bytes[0];
            var action = bytes[1];
            if (command != (byte)ActionCommandType.Execute || action != (byte)ActionType.Cast)
                return packet;

            var skillId = ReadUInt32(bytes, 2);
            if (skillId == 0)
                return packet;

            var skillInfo = Game.Player.Skills.GetSkillInfoById(skillId);
            var record = skillInfo?.Record ?? Game.ReferenceManager.GetRefSkill(skillId);
            if (record == null)
                return packet;

            var result = packet;
            if (GlobalConfig.Profile?.QualityOfLife?.AutoSelfCastBuffs == true)
            {
                var rewritten = TryRewriteSelfCastTarget(packet, bytes, record);
                if (rewritten != null)
                    result = rewritten;
            }

            var weaponSwitching = GlobalConfig.Profile.QualityOfLife.WeaponSwitching;
            if (!weaponSwitching || SkillManager.IsSkillWeaponReady(record))
            {
                SkillRecoveryAbuse.OnSkillCastRequested(skillId, record);
                return result;
            }

            var forwardBytes = (byte[])result.GetBytes().Clone();
            Task.Run(() =>
            {
                lock (EquipLock)
                {
                    if (!GlobalConfig.Profile.QualityOfLife.WeaponSwitching || Game.Player == null)
                        return;

                    var weaponReady = SkillManager.CheckSkillRequired(record);
                    if (weaponReady)
                        SkillRecoveryAbuse.OnSkillCastRequested(skillId, record);
                    else
                        Log.Debug(
                            $"Could not equip required weapon for skill cast [{record.Basic_Code}], forwarding as-is."
                        );

                    var forward = new Packet(result.Opcode, result.Encrypted, result.Massive, forwardBytes);
                    PacketManager.SendPacket(forward, PacketDestination.Server);
                    if (weaponReady)
                        Log.Debug($"Equipped required weapon and forwarded skill cast [{record.Basic_Code}].");
                }
            });

            return null;
        }
        catch
        {
            return packet;
        }
    }

    private static Packet TryRewriteSelfCastTarget(Packet packet, byte[] bytes, RefSkill record)
    {
        if (!IsSelfCastableBuff(record) || Game.Player == null)
            return null;

        var playerId = Game.Player.UniqueId;
        if (playerId == 0)
            return null;

        var targetType = bytes[TargetTypeOffset];
        var includeUnknownByte = Game.ClientType < GameClientType.Thailand;

        if (targetType == (byte)ActionTarget.Entity)
        {
            var targetIdOffset = TargetTypeOffset + 1 + (includeUnknownByte ? 1 : 0);
            if (targetIdOffset + 4 > bytes.Length)
                return null;

            var targetId = ReadUInt32(bytes, targetIdOffset);
            if (targetId == playerId || IsValidFriendlyTarget(targetId, record))
                return null;

            var rewritten = (byte[])bytes.Clone();
            WriteUInt32(rewritten, targetIdOffset, playerId);
            Log.Debug(
                $"Redirected self-castable buff [{record.Basic_Code}] from invalid target {targetId} to self."
            );
            return CreatePacket(packet, rewritten);
        }

        if (targetType != (byte)ActionTarget.None && targetType != (byte)ActionTarget.Area)
            return null;

        var payloadEnd = GetTargetPayloadEnd(bytes, targetType, includeUnknownByte);
        if (payloadEnd < 0 || payloadEnd > bytes.Length)
            return null;

        var targetTypeLength = 1;
        var targetIdLength = (includeUnknownByte ? 1 : 0) + 4;
        var tailLength = bytes.Length - payloadEnd;
        var rewrittenBytes = new byte[TargetTypeOffset + targetTypeLength + targetIdLength + tailLength];
        Array.Copy(bytes, 0, rewrittenBytes, 0, TargetTypeOffset);

        var offset = TargetTypeOffset;
        rewrittenBytes[offset++] = (byte)ActionTarget.Entity;
        if (includeUnknownByte)
            rewrittenBytes[offset++] = 1;
        WriteUInt32(rewrittenBytes, offset, playerId);
        offset += 4;

        if (tailLength > 0)
            Array.Copy(bytes, payloadEnd, rewrittenBytes, offset, tailLength);

        Log.Debug($"Redirected self-castable buff [{record.Basic_Code}] with no/invalid target to self.");
        return CreatePacket(packet, rewrittenBytes);
    }

    private static Packet CreatePacket(Packet source, byte[] bytes)
    {
        return new Packet(source.Opcode, source.Encrypted, source.Massive, bytes);
    }

    private static bool IsSelfCastableBuff(RefSkill record)
    {
        if (record == null)
            return false;

        if (record.TargetEtc_SelectDeadBody)
            return false;

        return record.TargetGroup_Self || record.TargetGroup_Party;
    }

    private static bool IsValidFriendlyTarget(uint targetId, RefSkill record)
    {
        if (targetId == 0)
            return false;

        if (!record.TargetGroup_Party && !record.TargetGroup_Ally)
            return false;

        if (!SpawnManager.TryGetEntity<SpawnedPlayer>(targetId, out var target))
            return false;

        if (target.State.LifeState == LifeState.Dead)
            return false;

        if (record.TargetGroup_Party)
            return Game.Party?.Members?.Any(member => member.Name == target.Name) ?? false;

        return record.TargetGroup_Ally;
    }

    private static int GetTargetPayloadEnd(byte[] bytes, byte targetType, bool includeUnknownByte)
    {
        if (targetType == (byte)ActionTarget.None)
            return TargetTypeOffset + 1;

        if (targetType == (byte)ActionTarget.Area)
        {
            var regionOffset = TargetTypeOffset + 1;
            if (regionOffset + 2 > bytes.Length)
                return -1;

            var region = (Region)BitConverter.ToUInt16(bytes, regionOffset);
            var coordinateOffset = regionOffset + 2;
            var coordinateSize = region.IsDungeon ? 6 : 12;

            return coordinateOffset + coordinateSize;
        }

        return -1;
    }

    private static uint ReadUInt32(byte[] bytes, int offset)
    {
        return (uint)(
            bytes[offset]
            | (bytes[offset + 1] << 8)
            | (bytes[offset + 2] << 16)
            | (bytes[offset + 3] << 24)
        );
    }

    private static void WriteUInt32(byte[] bytes, int offset, uint value)
    {
        bytes[offset] = (byte)(value & 0xFF);
        bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
        bytes[offset + 2] = (byte)((value >> 16) & 0xFF);
        bytes[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
