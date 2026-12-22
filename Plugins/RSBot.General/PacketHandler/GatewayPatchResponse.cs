using RSBot.Core;
using RSBot.Core.Client;
using RSBot.Core.Components;
using RSBot.Core.Network;

namespace RSBot.General.PacketHandler;

public class GatewayPatchResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xA100;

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
        if (packet.ReadByte() == 0x01)
        {
            Log.Notify("This client is up to date, no patch required!");

            if (Game.Clientless)
                ClientlessManager.RequestServerList();
        }
        else
        {
            var flag = packet.ReadByte(); //Error code;

            if (flag == 2)
            {
                packet.ReadString(); //DLServer IP
                packet.ReadUShort(); //DLServer Port
                var version = packet.ReadInt();
                Log.Warn($"This client [{Game.ReferenceManager.VersionInfo.Version}] is not up to date [{version}]");
                Log.Error(
                    "The client is not up to date, please manually start Launcher.exe to patch the client to the latest game version.\n\nAfter updating the client, you can use the bot again as usual."
                );
                ReferenceDataCache.ExitForClientUpdate(
                    ProfileManager.GetClientInstallPath(ProfileManager.SelectedProfile)
                );
                return;
            }

            string message;

            switch (flag)
            {
                case 1:
                    message =
                        "The client version is higher than expected by the server, therefore the client can not be started. Please reinstall the game in order to continue. If this problem still occures, you may want to contact the server administrator!";
                    break;

                default:
                    message =
                        "An unknown patch request has been sent by the server, therefore the client is not able to start!";
                    break;
            }

            Log.Error(message);
        }
    }
}
