using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.Network.Hooks;

internal class GatewayLoginResponseHook : IPacketHook
{
    /// <summary>
    ///     Gets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xA102;

    /// <summary>
    ///     Gets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Replaces the packet and returns a new packet.
    /// </summary>
    /// <param name="packet"></param>
    /// <returns></returns>
    public Packet ReplacePacket(Packet packet)
    {
        var result = packet.ReadByte();
        if (result == 0x01)
        {
            Kernel.Proxy.Token = packet.ReadUInt();
            string agentIp;
            ushort agentPort;
            if (Game.ClientType == GameClientType.RuSro)
            {
                Dictionary<string, string> localPublicIP = new()
                {
                    { "10.96.4.66", "109.105.146.10" },
                    { "10.96.4.67", "109.105.146.11" },
                    { "10.96.4.70", "109.105.146.12" },
                };

                agentIp = localPublicIP[packet.ReadString()];
                agentPort = packet.ReadUShort();
            }
            else
            {
                agentIp = packet.ReadString();
                agentPort = packet.ReadUShort();
            }

            if (Game.Clientless)
            {
                Kernel.Proxy.SetAgentserverAddress(agentIp, agentPort);
            }
            else
            {
                var proxy = Kernel.Proxy;
                var handoff = new CancellationTokenSource();
                if (!proxy.TryBeginAgentHandoff(agentIp, agentPort, handoff))
                {
                    handoff.Dispose();
                }
                else
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            for (var waited = 0; waited < 5000 && proxy.ClientConnected; waited += 50)
                                await Task.Delay(50, handoff.Token);
                            proxy.TryCompleteAgentHandoff(handoff);
                        }
                        catch (OperationCanceledException)
                        {
                            // Pending handoff cancelled by shutdown/superseded.
                        }
                        finally
                        {
                            proxy.EndAgentHandoff(handoff);
                            handoff.Dispose();
                        }
                    });
                }
            }

            if (Game.Clientless)
                return null;
        }
        else
        {
            return packet;
        }

        var resultPacket = new Packet(packet.Opcode, packet.Encrypted, packet.Massive);
        resultPacket.WriteByte(result);
        resultPacket.WriteUInt(Kernel.Proxy.Token);
        resultPacket.WriteString("127.0.0.1");
        resultPacket.WriteUShort(Kernel.Proxy.Port);

        if (packet.Remaining > 0)
            resultPacket.WriteBytes(packet.ReadBytes(packet.Remaining));
        /*
        //unknown value
        if (Game.ClientType == GameClientType.Japanese_Old)
            resultPacket.WriteInt(packet.ReadInt());

        if (Game.ClientType >= GameClientType.Chinese)
        {
            var unk1 = packet.ReadByte();
            resultPacket.WriteByte(unk1);

            if (unk1 == 2 && packet.ReaderRemain > 0)
                resultPacket.WriteString(packet.ReadString());
        }
        */
        return resultPacket;
    }
}
