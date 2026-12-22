using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class ManagerControlEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/settings/custom-css", _ =>
            ManagerApiResponses.Json(HttpStatusCode.OK, new { css = ManagerProfileStore.GetCustomCss() })
        );

        router.MapPut("/v1/settings/custom-css", context =>
        {
            var request = context.ReadJson<CustomCssRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Custom CSS details are required.");

            var css = ManagerProfileStore.SaveCustomCss(request.Css);
            ManagerLog.Info("Updated custom CSS in Profiles.json.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { css });
        });

        router.MapPost("/v1/shutdown", context =>
        {
            ManagerLog.Info("Manager shutdown requested.");
            var response = ManagerApiResponses.Json(HttpStatusCode.OK, new { stopping = true });
            response.AfterWrite = context.Services.RequestShutdown;
            return response;
        });
    }
}
