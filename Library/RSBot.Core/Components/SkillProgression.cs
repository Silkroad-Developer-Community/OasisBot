using RSBot.Core.Network;

namespace RSBot.Core.Components;

public static class SkillProgression
{
    private const int ResponseTimeoutMilliseconds = 2000;

    public static bool LearnSkill(uint skillId, out ushort errorCode)
    {
        ushort capturedError = 0;
        var callback = new AwaitCallback(
            packet =>
            {
                var result = packet.ReadByte();
                if (result == 1)
                    return AwaitCallbackResult.Success;

                if (result == 2 && packet.Remaining >= 2)
                    capturedError = packet.ReadUShort();

                return AwaitCallbackResult.Fail;
            },
            0xB0A1
        );

        var packet = new Packet(0x70A1);
        packet.WriteUInt(skillId);
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse(ResponseTimeoutMilliseconds);
        errorCode = capturedError;
        return callback.IsCompleted;
    }

    public static bool RaiseMastery(uint masteryId, byte levels, out ushort errorCode)
    {
        ushort capturedError = 0;
        var callback = new AwaitCallback(
            packet =>
            {
                var result = packet.ReadByte();
                if (result == 1)
                    return AwaitCallbackResult.Success;

                if (result == 2 && packet.Remaining >= 2)
                    capturedError = packet.ReadUShort();

                return AwaitCallbackResult.Fail;
            },
            0xB0A2
        );

        var packet = new Packet(0x70A2);
        packet.WriteUInt(masteryId);
        packet.WriteByte(levels);
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse(ResponseTimeoutMilliseconds);
        errorCode = capturedError;
        return callback.IsCompleted;
    }
}
