using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class ManagerHost
{
    public const string BaseAddress = "http://127.0.0.1:1337/";

    public static async Task RunAsync()
    {
        using var cancellation = new CancellationTokenSource();
        using var transport = new LoopbackHttpTransport(BaseAddress);
        var sessions = new SessionManager(() =>
        {
            cancellation.Cancel();
            transport.Dispose();
        });
        var router = CreateRouter();
        ManagerPluginManager.Load(router, sessions);

        try
        {
            transport.Start();
            ManagerLog.Info("Manager HTTP transport started.");
            await transport
                .ListenAsync(request => router.DispatchAsync(request, sessions), cancellation.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            cancellation.Cancel();
            transport.Dispose();
            await sessions.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static ManagerRouter<SessionManager> CreateRouter()
    {
        var router = new ManagerRouter<SessionManager>();
        DashboardEndpoints.Map(router);
        ClientEndpoints.Map(router);
        ProfileEndpoints.Map(router);
        TrainingEndpoints.Map(router);
        SkillsEndpoints.Map(router);
        QualityOfLifeEndpoints.Map(router);
        LevelingEndpoints.Map(router);
        ProtectionEndpoints.Map(router);
        InventoryEndpoints.Map(router);
        ItemsEndpoints.Map(router);
        ChatEndpoints.Map(router);
        PartyEndpoints.Map(router);
        MapEndpoints.Map(router);
        NavigationEndpoints.Map(router);
        PetEndpoints.Map(router);
        QuestsEndpoints.Map(router);
        StatisticsEndpoints.Map(router);
        SessionEndpoints.Map(router);
        ManagerControlEndpoints.Map(router);
        return router;
    }
}
