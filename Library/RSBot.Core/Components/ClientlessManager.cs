using System;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Event;
using RSBot.Core.Network;

namespace RSBot.Core.Components;

public class ClientlessManager
{
    private static int _keepAliveGeneration;
    private static int _suppressAgentReconnect;
    private static int _reloginGeneration;

    /// <summary>
    ///     Optional regional authentication handler provided by the host plugin.
    ///     Returns <c>true</c> if authentication succeeded (or is not required).
    /// </summary>
    public static Func<Task<bool>>? RegionalAuthHandler { get; set; }

    /// <summary>
    ///     Runs the regional auth flow if a handler is registered.
    /// </summary>
    public static async Task<bool> HandleRegionalAuth()
    {
        if (RegionalAuthHandler != null)
            return await RegionalAuthHandler();

        return true;
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    internal static void Initialize()
    {
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnAgentServerConnected", OnAgentServerConnected);
    }

    /// <summary>
    ///     Kills the client.
    /// </summary>
    public static void GoClientless()
    {
        TryGoClientless();
    }

    public static bool TryGoClientless()
    {
        if (Game.Clientless)
            return true;
        if (Game.ClientType == GameClientType.VTC_Game)
        {
            if (Kernel.Proxy == null)
                return false;
            if (!Kernel.Proxy.TrySwitchToClientless(out var error))
            {
                Log.Warn(error);
                return false;
            }
        }
        else
        {
            Kernel.Proxy.Client?.Shutdown();
            Game.Clientless = true;
        }

        KeepAlivePacketWorker();
        return true;
    }

    public static void CancelPendingReconnect()
    {
        Interlocked.Increment(ref _reloginGeneration);
    }

    public static bool Disconnect()
    {
        var proxy = Kernel.Proxy;
        if (proxy == null)
            return false;

        Interlocked.Increment(ref _reloginGeneration);
        if (Game.Clientless && proxy.IsConnectedToAgentserver)
            Interlocked.Exchange(ref _suppressAgentReconnect, 1);

        proxy.Shutdown();
        return true;
    }

    /// <summary>
    ///     Gets whether a game client is currently being attached to the clientless session.
    /// </summary>
    public static bool IsAttachingClient => Kernel.Proxy?.IsAttachingClient == true;

    /// <summary>
    ///     Prepares the local proxy listener used to attach a game client to a live clientless session.
    /// </summary>
    public static bool TryBeginClientAttach(out string error)
    {
        var proxy = Kernel.Proxy;
        if (proxy == null)
        {
            error = "There is no active proxy session.";
            return false;
        }

        return proxy.TryBeginClientAttach(out error);
    }

    /// <summary>
    ///     Cancels a pending game client attach and closes its local listener.
    /// </summary>
    public static void CancelClientAttach(string reason = null)
    {
        Kernel.Proxy?.CancelClientAttach(reason);
    }

    /// <summary>
    ///     Requests the server list.
    /// </summary>
    public static void RequestServerList()
    {
        if (!Kernel.Proxy.IsConnectedToGatewayserver)
            return;

        PacketManager.SendPacket(new Packet(0x6101, true), PacketDestination.Server);
    }

    /// <summary>
    ///     Called when [agent server disconnected].
    /// </summary>
    private static async void OnAgentServerDisconnected()
    {
        if (Game.SuppressAutoLogin)
            return;
        if (!Game.Clientless)
            return;
        if (Interlocked.Exchange(ref _suppressAgentReconnect, 0) != 0)
            return;

        int delay = 10000;
        if (GlobalConfig.Profile.Bot.EnableWaitAfterDC)
            delay = (int)GlobalConfig.Profile.Bot.WaitAfterDC * 60 * 1000;

        var reloginGeneration = Interlocked.Increment(ref _reloginGeneration);
        Log.Warn($"Attempting relogin in {delay / 1000} seconds...");
        await Task.Delay(delay);

        if (Game.SuppressAutoLogin || !Game.Clientless || reloginGeneration != Volatile.Read(ref _reloginGeneration))
            return;

        var userAuthenticated = await HandleRegionalAuth();
        if (Game.SuppressAutoLogin || !Game.Clientless || reloginGeneration != Volatile.Read(ref _reloginGeneration))
            return;
        if (!userAuthenticated)
        {
            Log.Warn("Regional auth failed!");
            return;
        }

        Game.Start();
    }

    /// <summary>
    ///     Called when [agent server connected].
    /// </summary>
    private static void OnAgentServerConnected()
    {
        Interlocked.Increment(ref _reloginGeneration);
        if (!Game.Clientless)
            return;

        KeepAlivePacketWorker();
    }

    /// <summary>
    ///     Pings the server.
    /// </summary>
    private static async void KeepAlivePacketWorker()
    {
        var proxy = Kernel.Proxy;
        var generation = Interlocked.Increment(ref _keepAliveGeneration);
        while (
            ReferenceEquals(Kernel.Proxy, proxy)
            && proxy != null
            && Game.Clientless
            && proxy.IsConnectedToAgentserver
            && generation == Volatile.Read(ref _keepAliveGeneration)
        )
        {
            await Task.Delay(10000);
            if (
                !ReferenceEquals(Kernel.Proxy, proxy)
                || !Game.Clientless
                || !proxy.IsConnectedToAgentserver
                || generation != Volatile.Read(ref _keepAliveGeneration)
            )
                return;
            PacketManager.SendPacket(new Packet(0x2002), PacketDestination.Server, proxy);
        }
    }
}
