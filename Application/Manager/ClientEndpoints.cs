using System.Linq;
using System.Net;

namespace RSBot.Manager;

internal static class ClientEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/clients", _ =>
            ManagerApiResponses.Json(HttpStatusCode.OK, ManagerProfileStore.ListClients())
        );

        router.MapPost("/v1/clients", context =>
        {
            var request = context.ReadJson<ClientRequest>();
            var client = ManagerProfileStore.CreateClient(request);
            ManagerLog.Info($"Added client '{client.Name}' at '{client.InstallPath}'.");
            return ManagerApiResponses.Json(HttpStatusCode.Created, client);
        });

        router.MapPut("/v1/clients/{name}", context =>
        {
            var request = context.ReadJson<ClientRequest>();
            var client = ManagerProfileStore.UpdateClient(context.RouteValue("name"), request);
            ManagerLog.Info($"Updated client '{client.Name}' to '{client.InstallPath}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, client);
        });

        router.MapDelete("/v1/clients/{name}", context =>
        {
            var name = context.RouteValue("name");
            var profiles = ManagerProfileStore.GetClientProfiles(name);
            if (profiles.Any(profile => context.Services.HasRunningProfile(profile)))
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    "Stop all workers for this client before removing it."
                );

            var removed = ManagerProfileStore.RemoveClient(name);
            ManagerLog.Info($"Removed client '{removed}' and deleted its directory and logs.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { client = removed, deleted = true });
        });
    }
}
