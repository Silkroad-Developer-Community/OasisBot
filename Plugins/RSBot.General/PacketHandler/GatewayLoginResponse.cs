using RSBot.Core;
using RSBot.Core.Network;
using RSBot.General.Components;

namespace RSBot.General.PacketHandler;

internal class GatewayLoginResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xA102;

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
            Log.Notify("Gateway authentication successful!");
            PendingQueueManager.End();

            if (Game.ClientType == GameClientType.Japanese)
            {
                packet.ReadUInt(); //Token
                packet.ReadString(); //IP
                packet.ReadUShort(); //Port
                GlobalConfig.Profile.Jsro.Login = packet.ReadString(); //Login
                packet.ReadByte(); //Channel
            }

            var selectedAccount = Accounts.SavedAccounts?.Find(p =>
                p.Username == GlobalConfig.Profile.Bot.AutoLoginAccountUsername
            );

            if (Game.ClientType == GameClientType.Global && selectedAccount.Channel == 0x02)
            {
                packet.ReadUInt(); //Token
                packet.ReadString(); //IP
                packet.ReadUShort(); //Port
                packet.ReadByte(); //Channel
                GlobalConfig.Profile.JcPlanet.Login = packet.ReadString(); //Login
            }

            GlobalConfig.Save();

            return;
        }

        var code = packet.ReadByte();

        switch (code)
        {
            case 1:
                Log.Notify("Wrong username or password entered!");
                break;

            case 2:
                Log.Notify(
                    "Your account has been blocked by the server administrator. Please use a different account for the auto login!"
                );
                break;

            case 3:
                Log.Notify("This account is already in the game!");
                break;

            case 4:
                Log.Warn("The selected server is under maintenance. Retrying to login in a few seconds...");
                AutoLogin.Handle();
                break;

            case 5:
                Log.Warn("The server is full! A new login attempt will be made shortly...");
                AutoLogin.Handle();
                break;

            case 15:
                Log.Warn(
                    "You cannot login to the game as your account is either inactivated or in the activating process. Please try again after completing the activating process from the portal (or website)."
                );
                break;

            case 26: // queue

                var count = packet.ReadUShort();
                var timestamp = packet.ReadInt();

                PendingQueueManager.Start(count, timestamp);

                break;

            case 28: // isro block
            case 29: // ksro block
                Log.Warn("The server is full! A new login attempt will be made shortly...");
                AutoLogin.Handle();
                break;

            case 43:
                Log.Warn("This account has been temporary blocked due to excessive login attempt.");
                break;

            default:
                Log.Warn($"Failed to login to login server. ({code})");
                break;
        }
    }
}
