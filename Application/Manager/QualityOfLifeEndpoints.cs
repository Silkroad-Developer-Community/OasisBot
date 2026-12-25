using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class QualityOfLifeEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/quality-of-life", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return ManagerApiResponses.Json(HttpStatusCode.OK, ManagerProfileStore.GetQualityOfLifeConfig(profile));
        });

        router.MapPut("/v1/profiles/{profile}/quality-of-life", async context =>
        {
            var request = context.ReadJson<QualityOfLifeConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Quality of life settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SaveQualityOfLifeConfig(profile, request);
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
                        .Services.SendAsync(session.Id, "reload-global-config")
                        .ConfigureAwait(false);
                    if (!reload.Success)
                        ManagerLog.Error($"Could not reload global config in worker: {reload.Error}");
                }
                catch (Exception exception)
                {
                    ManagerLog.Error($"Could not reload global config in worker: {exception.Message}");
                }
            }

            ManagerLog.Info($"Saved quality of life settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });
    }
}
