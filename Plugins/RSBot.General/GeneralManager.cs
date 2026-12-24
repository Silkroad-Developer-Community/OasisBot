using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.General.Components;

namespace RSBot.General
{
    public class GeneralManager
    {
        private static int _reloginSeq;
        public static bool IsClientless =>
            Game.Clientless && Kernel.Proxy != null && Kernel.Proxy.IsConnectedToAgentserver;
        public static bool IsConnected => Kernel.Proxy != null && Kernel.Proxy.IsConnectedToAgentserver;

        public GeneralManager()
        {
            SubscribeEvents();
        }

        private void SubscribeEvents()
        {
            ClientlessManager.RegionalAuthHandler = HandleRegionalAuth;

            EventManager.SubscribeEvent("OnAgentServerConnected", OnAgentServerConnected);
            EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
            EventManager.SubscribeEvent("OnGatewayServerDisconnected", OnGatewayServerDisconnected);
            EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);
            EventManager.SubscribeEvent("OnExitClient", OnExitClient);
            EventManager.SubscribeEvent("OnProfileChanged", OnProfileChanged);
        }

        private static async Task<bool> HandleRegionalAuth()
        {
            if (Game.ClientType == GameClientType.RuSro)
                return await RuSroAuthService.Auth();
            else if (Game.ClientType == GameClientType.Japanese)
                return await JSROAuthService.GetTokenAsync();
            return true;
        }

        private void OnAgentServerConnected()
        {
            Interlocked.Increment(ref _reloginSeq);
            AutoLogin.Pending = false;
            EventManager.FireEvent("OnAutoLoginAborted");
        }

        private async void OnAgentServerDisconnected()
        {
            Kernel.Bot.Stop();

            if (Game.SuppressAutoLogin)
            {
                Interlocked.Increment(ref _reloginSeq);
                AutoLogin.Pending = false;
                EventManager.FireEvent("OnAutoLoginAborted");
            }

            // Skiped: Cuz managing from ClientlessManager
            if (Game.Clientless)
                return;

            ClientManager.Kill();

            if (!Game.SuppressAutoLogin && GlobalConfig.Profile.Bot.EnableAutomatedLogin)
            {
                var reloginSeq = Interlocked.Increment(ref _reloginSeq);

                EventManager.FireEvent("OnAutoReloginStarted");

                int delay = 10000;
                if (GlobalConfig.Profile.Bot.EnableWaitAfterDC)
                    delay = (int)GlobalConfig.Profile.Bot.WaitAfterDC * 60 * 1000;

                Log.Warn($"Attempting relogin in {delay / 1000} seconds...");
                await Task.Delay(delay);

                if (reloginSeq != Volatile.Read(ref _reloginSeq) || Game.SuppressAutoLogin)
                    return;

                var userAuthenticated = await HandleRegionalAuth();
                if (reloginSeq != Volatile.Read(ref _reloginSeq) || Game.SuppressAutoLogin)
                    return;
                if (!userAuthenticated)
                {
                    Log.Warn("Regional auth failed!");
                    return;
                }

                await StartClientProcess();
                return;
            }
            EventManager.FireEvent("OnClientDisconnected");
        }

        private async void OnGatewayServerDisconnected()
        {
            AutoLogin.Pending = false;
            EventManager.FireEvent("OnAutoLoginAborted");
            if (Game.SuppressAutoLogin)
                Interlocked.Increment(ref _reloginSeq);

            var wasClientless = Game.Clientless;

            if (!Kernel.Proxy.IsConnectedToAgentserver && !Kernel.Proxy.IsSwitchingToAgentserver)
            {
                if (!Game.SuppressAutoLogin && GlobalConfig.Profile.Bot.EnableAutomatedLogin)
                {
                    var reloginSeq = Interlocked.Increment(ref _reloginSeq);

                    EventManager.FireEvent("OnAutoReloginStarted");

                    // Gateway disconnect can happen briefly during Gateway -> Agent switch (or the switch can start late
                    // due to thread scheduling). Give it a short grace period before we decide it's a real DC.
                    await Task.Delay(2000);

                    if (reloginSeq != Volatile.Read(ref _reloginSeq) || Game.SuppressAutoLogin)
                        return;

                    if (Kernel.Proxy.IsConnectedToAgentserver || Kernel.Proxy.IsSwitchingToAgentserver)
                        return;

                    EventManager.FireEvent("OnAutoReloginOngoing");

                    Log.Status("Ready");
                    Kernel.Proxy.Shutdown();

                    int delay = 10000;
                    if (GlobalConfig.Profile.Bot.EnableWaitAfterDC)
                        delay = (int)GlobalConfig.Profile.Bot.WaitAfterDC * 60 * 1000;

                    Log.Warn($"Attempting relogin in {delay / 1000} seconds...");
                    await Task.Delay(delay);

                    // Prevent double-start if the disconnect event fires multiple times.
                    if (reloginSeq != Volatile.Read(ref _reloginSeq) || Game.SuppressAutoLogin)
                        return;

                    var userAuthenticated = await HandleRegionalAuth();
                    if (reloginSeq != Volatile.Read(ref _reloginSeq) || Game.SuppressAutoLogin)
                        return;
                    if (!userAuthenticated)
                    {
                        Log.Warn("Regional auth failed!");
                        return;
                    }

                    if (wasClientless)
                    {
                        // Clientless relogin: restart proxy flow only.
                        Game.Clientless = true;
                        Game.Start();
                    }
                    else
                    {
                        // Client relogin: restart client process.
                        ClientManager.Kill();
                        await StartClientProcess();
                    }

                    return;
                }

                EventManager.FireEvent("OnClientDisconnected");

                Log.Status("Ready");
                Kernel.Proxy.Shutdown();

                Game.Clientless = false;
            }
        }

        private async void OnEnterGame()
        {
            while (!Game.Ready)
                await Task.Delay(100);

            var startBot = GlobalConfig.Profile.Bot.StartBot;
            var useReturnScroll = GlobalConfig.Profile.Bot.UseReturnScroll;

            if (useReturnScroll)
                Game.Player.UseReturnScroll();

            if (GlobalConfig.Profile.Bot.HideOnStartClient)
                ClientManager.SetVisible(false);

            if (startBot)
                Kernel.Bot.Start();
        }

        private void OnExitClient()
        {
            if (ClientlessManager.IsAttachingClient)
            {
                ClientlessManager.CancelClientAttach("The game client exited before the session was attached.");
            }

            Log.Status("Ready");

            if (Game.Clientless)
                return;

            if (!GlobalConfig.Profile.Bot.StayConnected)
            {
                var proxy = Kernel.Proxy;
                if (proxy != null && (proxy.IsConnectedToAgentserver || proxy.IsConnectedToGatewayserver))
                {
                    Game.SuppressAutoLogin = true;
                    ClientlessManager.CancelPendingReconnect();
                }
                proxy?.Shutdown();
            }
            else
            {
                if (!Kernel.Proxy.IsConnectedToAgentserver)
                    return;

                if (!ClientlessManager.TryGoClientless())
                    return;

                EventManager.FireEvent("OnSwitchToClientless");

                Log.Notify("Clientless mode has been activated.");
            }
        }

        private void OnProfileChanged()
        {
            Accounts.Load();
        }

        private async Task StartClientProcess()
        {
            EventManager.FireEvent("OnClientProcessStarted");
            Game.Start();

            await Task.Run(async () =>
            {
                var startedResult = await ClientManager.Start();
                if (!startedResult)
                {
                    OnExitClient();
                    Log.Warn("The game client could not starting, please try again!");
                }
                else if (GlobalConfig.Profile.Bot.HideOnStartClient)
                {
                    ClientManager.HideWhenWindowReady(TimeSpan.FromMinutes(5));
                }
            });
        }

        public static void ChangeSilkroadPath(string path)
        {
            ProfileManager.ChangeClientPath(ProfileManager.SelectedProfile, path);
        }

        public static void GoClientless()
        {
            if (Game.Clientless)
                return;

            if (!ClientlessManager.TryGoClientless())
                return;
            ClientManager.Kill();

            EventManager.FireEvent("OnSwitchToClientless");
        }

        public static async Task StartClientlessAsync()
        {
            await Task.Run(async () =>
            {
                if (Game.Clientless)
                    return;

                var started = false;
                Game.Clientless = true;
                try
                {
                    Log.Status("Starting clientless session...");
                    EventManager.FireEvent("OnClientlessProcessStarted");

                    var userAuthenticated = await HandleRegionalAuth();
                    if (!userAuthenticated)
                    {
                        Log.Warn("Regional auth failed!");
                        return;
                    }

                    Game.Start();
                    started = true;
                }
                finally
                {
                    if (!started)
                    {
                        Game.Clientless = false;
                        EventManager.FireEvent("OnClientDisconnected");
                    }
                }
            });
        }

        public static async Task DisconnectAsync()
        {
            var proxy = Kernel.Proxy;
            await Task.Run(() =>
            {
                Game.SuppressAutoLogin = true;
                ClientlessManager.CancelPendingReconnect();
                Game.Clientless = false;
                AutoLogin.Pending = false;
                EventManager.FireEvent("OnAutoLoginAborted");
                EventManager.FireEvent("OnAutoReloginOngoing");
                proxy?.Shutdown();
            });
        }

        public async Task<bool> StartClientAsync()
        {
            var userAuthenticated = await HandleRegionalAuth();

            if (!userAuthenticated)
                return false;

            await StartClientProcess();
            return true;
        }

        public static async Task AttachClientAsync()
        {
            if (!Game.Clientless)
            {
                Log.Warn("The session is not clientless.");
                return;
            }
            if (ClientManager.IsRunning || ClientlessManager.IsAttachingClient)
            {
                Log.Warn("A game client is already running or attaching.");
                return;
            }
            if (Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
            {
                Log.Warn("The session is not connected to the game server.");
                return;
            }
            if (!Game.Ready || Game.Player == null)
            {
                Log.Warn("The session is not connected to a character.");
                return;
            }
            if (!Game.Player.CanUseReturnScroll())
            {
                Log.Warn("A usable return scroll is required to attach the game client.");
                return;
            }
            if (!ClientlessManager.TryBeginClientAttach(out var error))
            {
                Log.Warn(error);
                return;
            }

            EventManager.FireEvent("OnClientProcessStarted");

            try
            {
                var started = await ClientManager.Start().ConfigureAwait(false);
                if (!started)
                {
                    ClientlessManager.CancelClientAttach("The game client could not be started.");
                    return;
                }

                if (GlobalConfig.Profile.Bot.HideOnStartClient)
                    ClientManager.HideWhenWindowReady(TimeSpan.FromMinutes(5));
            }
            catch (Exception ex)
            {
                ClientlessManager.CancelClientAttach(ex.Message);
                Log.Error("Failed to attach the game client: " + ex.Message);
            }
        }

        public static void KillClient()
        {
            if (!IsClientless)
            {
                ClientManager.Kill();
            }
        }
    }
}
