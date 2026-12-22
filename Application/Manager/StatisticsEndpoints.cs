using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class StatisticsEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/statistics", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return ManagerApiResponses.Json(HttpStatusCode.OK, ManagerProfileStore.GetStatisticsConfig(profile));
        });

        router.MapPut("/v1/profiles/{profile}/statistics", async context =>
        {
            var request = context.ReadJson<StatisticsConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Statistics settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SaveStatisticsConfig(profile, request);
            var session = context
                .Services.List()
                .FirstOrDefault(item =>
                    item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
                );
            if (session != null)
            {
                try
                {
                    var reload = await context
                        .Services.SendAsync(session.Id, "reload-player-config")
                        .ConfigureAwait(false);
                    if (!reload.Success)
                        ManagerLog.Error($"Could not reload profile config in worker: {reload.Error}");
                }
                catch (Exception exception)
                {
                    ManagerLog.Error($"Could not reload profile config in worker: {exception.Message}");
                }
            }

            ManagerLog.Info($"Saved statistics settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });
    }
}
