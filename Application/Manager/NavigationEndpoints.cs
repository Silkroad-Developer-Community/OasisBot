using System.Net;
using RSBot.Core.Objects;

namespace RSBot.Manager;

internal static class NavigationEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapPost("/v1/navigation/path", context =>
        {
            var request = context.ReadJson<NavigationPathRequest>();
            if (request == null)
            {
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "Start and target positions are required."
                );
            }

            return ManagerApiResponses.Json(
                HttpStatusCode.OK,
                ManagerNavigationService.CalculatePath(request)
            );
        });
    }
}
