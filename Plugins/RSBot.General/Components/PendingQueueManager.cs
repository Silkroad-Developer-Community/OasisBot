using System;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;

namespace RSBot.General.Components;

/// <summary>
///     Tracks the gateway login queue without any UI surface.
/// </summary>
internal static class PendingQueueManager
{
    private static readonly object PendingLock = new();
    private static CancellationTokenSource _clientlessQueueTaskTokenSource;

    /// <summary>
    ///     Starts tracking a login queue.
    /// </summary>
    /// <param name="count">The number of players in the queue.</param>
    /// <param name="timestamp">The estimated waiting time in milliseconds.</param>
    public static void Start(int count, int timestamp)
    {
        var proxy = Kernel.Proxy;
        if (!IsCurrentGatewaySession(proxy))
            return;

        lock (PendingLock)
        {
            AutoLogin.Pending = true;
            StopClientlessQueueTask();
        }

        Log.Status(
            $"{Serverlist.Joining?.Name} is pending for server connection... People in stand by: {count} / {count}"
        );
        Log.Debug($"[General] Login queue started: {count} players, {timestamp} ms estimated wait.");

        if (GlobalConfig.Profile.Bot.PendingEnableQueueLogs)
            Log.Notify(
                $"{Serverlist.Joining?.Name} is pending for server connection... People in stand by: {count} / {count}"
            );

        StartClientlessQueueTask();
    }

    /// <summary>
    ///     Updates the current login queue state from a packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public static void Update(Packet packet)
    {
        if (packet.ReadByte() != 1)
            return;

        var end = packet.ReadUShort();
        var timestamp = packet.ReadInt();
        var begin = packet.ReadUShort();
        var proxy = Kernel.Proxy;

        if (
            !AutoLogin.Pending
            || proxy == null
            || !ReferenceEquals(Kernel.Proxy, proxy)
            || proxy.IsConnectedToAgentserver
        )
            return;

        Log.Status(
            $"{Serverlist.Joining?.Name} is pending for server connection... People in stand by: {begin} / {end}"
        );
        Log.Debug($"[General] Login queue: {begin}/{end}, {timestamp} ms estimated wait.");

        if (GlobalConfig.Profile.Bot.PendingEnableQueueLogs)
            Log.Notify(
                $"{Serverlist.Joining?.Name} is pending for server connection... People in stand by: {begin} / {end}"
            );
    }

    /// <summary>
    ///     Ends tracking the login queue.
    /// </summary>
    public static void End()
    {
        lock (PendingLock)
        {
            AutoLogin.Pending = false;
            StopClientlessQueueTask();
        }

        Log.Status("Ready");
    }

    private static bool IsCurrentGatewaySession(Proxy proxy) =>
        proxy != null
        && ReferenceEquals(Kernel.Proxy, proxy)
        && proxy.IsConnectedToGatewayserver
        && !proxy.IsConnectedToAgentserver
        && !proxy.IsSwitchingToAgentserver;

    private static void StartClientlessQueueTask()
    {
        StopClientlessQueueTask();

        if (!Game.Clientless)
            return;

        var source = new CancellationTokenSource();
        var token = source.Token;

        Interlocked.Exchange(ref _clientlessQueueTaskTokenSource, source);
        var proxy = Kernel.Proxy;

        Task.Run(
            async () =>
            {
                try
                {
                    while (
                        !token.IsCancellationRequested
                        && Game.Clientless
                        && AutoLogin.Pending
                        && ReferenceEquals(Kernel.Proxy, proxy)
                        && proxy != null
                        && !proxy.IsConnectedToAgentserver
                    )
                    {
                        ClientlessManager.RequestServerList();

                        await Task.Delay(5000, token);
                    }
                }
                catch (TaskCanceledException)
                {
                    // Task stopped
                }
                catch (Exception ex)
                {
                    Log.Error($"ClientlessQueueTask error: {ex}");
                }
            },
            token
        );
    }

    private static void StopClientlessQueueTask()
    {
        var source = Interlocked.Exchange(ref _clientlessQueueTaskTokenSource, null);
        if (source == null)
            return;
        source.Cancel();
        source.Dispose();
    }
}
