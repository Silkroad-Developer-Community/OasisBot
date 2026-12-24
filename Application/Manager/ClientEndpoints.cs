using System;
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

        router.MapPost("/v1/clients/available-languages", context =>
        {
            var request = context.ReadJson<ClientLanguagesRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.InstallPath))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A client install path is required.");

            try
            {
                var languages = ManagerReferenceService.GetAvailableClientLanguages(request.InstallPath);
                return ManagerApiResponses.Json(HttpStatusCode.OK, new { languages });
            }
            catch (Exception exception)
            {
                return ManagerApiResponses.Json(
                    HttpStatusCode.OK,
                    new { languages = Array.Empty<string>(), error = exception.Message }
                );
            }
        });

        router.MapPost("/v1/clients", context =>
        {
            var request = context.ReadJson<ClientRequest>();
            var client = ManagerProfileStore.CreateClient(request);
            ManagerLog.Info($"Added client '{client.Name}' at '{client.InstallPath}'.");
            return ManagerApiResponses.Json(HttpStatusCode.Created, client);
        });

        router.MapGet("/v1/clients/{name}/options", context =>
        {
            string name = context.RouteValue("name");
            string installPath = ManagerProfileStore.GetClientInstallPath(name);
            return ManagerApiResponses.Json(
                HttpStatusCode.OK,
                SROptionSetService.ReadOptions(name, installPath)
            );
        });

        router.MapPut("/v1/clients/{name}/options", context =>
        {
            string name = context.RouteValue("name");
            var request = context.ReadJson<SROptionSetUpdateRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Option updates are required.");

            string installPath = ManagerProfileStore.GetClientInstallPath(name);
            var updated = SROptionSetService.SaveOptions(name, installPath, request);
            ManagerLog.Info($"Updated SROptionSet.dat for client '{name}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, updated);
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
