using RSBot.Core;
using RSBot.Core.Cryptography;
using RSBot.Core.Network;
using RSBot.General.Components;

namespace RSBot.General.PacketHandler;

internal class GlobalIdentificationRequest : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x2001;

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
        if (!Game.Clientless)
            return;

        var serviceName = packet.ReadString();

        if (serviceName == "GatewayServer")
        {
            var response = new Packet(0x6100);
            response.WriteByte(Game.ReferenceManager.DivisionInfo.Locale);
            response.WriteString("SR_Client");
            response.WriteUInt(Game.ReferenceManager.VersionInfo.Version);

            PacketManager.SendPacket(response, PacketDestination.Server);
        }
        else if (serviceName == "AgentServer")
        {
            var selectedAccount = Accounts.SavedAccounts.Find(p =>
                p.Username == GlobalConfig.Profile.Bot.AutoLoginAccountUsername
            );
            if (selectedAccount == null)
            {
                Log.Warn("Could not connect to the agent server because account could not be found!");
                return;
            }

            Log.Notify("Sending agent server certify...");

            var opcode = (ushort)(Game.ClientType == GameClientType.Rigid ? 0x6118 : 0x6103);
            var response = new Packet(opcode, true);
            response.WriteUInt(Kernel.Proxy.Token);

            if (Game.ClientType == GameClientType.RuSro)
            {
                response.WriteString(GlobalConfig.Profile.RuSro.Login);
                response.WriteString(Sha256.ComputeHash(GlobalConfig.Profile.RuSro.Password));
            }
            else if (Game.ClientType == GameClientType.Japanese)
            {
                response.WriteString(GlobalConfig.Profile.Jsro.Login);
                response.WriteString(Sha256.ComputeHash(GlobalConfig.Profile.Jsro.Token));
            }
            else
            {
                if (Game.ClientType == GameClientType.Global && selectedAccount.Channel == 0x02)
                    response.WriteString(GlobalConfig.Profile.JcPlanet.Login);
                else
                    response.WriteString(selectedAccount.Username);

                if (
                    Game.ClientType == GameClientType.Turkey
                    || Game.ClientType == GameClientType.VTC_Game
                    || Game.ClientType == GameClientType.Global
                    || Game.ClientType == GameClientType.Korean
                    || Game.ClientType == GameClientType.Taiwan
                )
                    response.WriteString(Sha256.ComputeHash(selectedAccount.Password));
                else
                    response.WriteString(selectedAccount.Password);
            }

            response.WriteByte(Game.ReferenceManager.DivisionInfo.Locale);
            response.WriteBytes(Game.MacAddress);
            PacketManager.SendPacket(response, PacketDestination.Server);
        }
    }
}
