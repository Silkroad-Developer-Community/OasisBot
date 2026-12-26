using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal sealed class PetsViewResponse
{
    public string Profile { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string Error { get; set; }
}

internal sealed class PetActionRequest
{
    public string Action { get; set; }
    public uint Uid { get; set; }
    public uint TargetUid { get; set; }
}

internal static class PetEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/pets", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            var response = new PetsViewResponse { Profile = profile, SessionRunning = session != null };
            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "pet-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.State = workerResponse.Data;
                    else
                        response.Error = workerResponse.Error ?? "The worker did not return pet data.";
                }
                catch (Exception exception)
                {
                    response.Error = exception.Message;
                }
            }
            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapGet("/v1/profiles/{profile}/pets/icon/{model}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("model"), out var modelId) || modelId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Pet icon was not found.");

            var iconFile = ItemReferenceService.GetCharacterIconFile(profile, modelId);
            if (string.IsNullOrWhiteSpace(iconFile))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Pet icon is unavailable.");

            var bytes = SkillIconService.GetIconWebPByPath(profile, iconFile);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Pet icon is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });

        router.MapPost("/v1/profiles/{profile}/pets/action", async context =>
        {
            var request = context.ReadJson<PetActionRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.Action) || request.Uid == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A pet action and UID are required.");

            var action = request.Action.Trim().ToLowerInvariant();
            if (
                action != "mount"
                && action != "follow"
                && action != "terminate"
                && action != "attack-toggle"
                && action != "attack-target"
                && action != "attack-selected"
            )
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, $"Unknown pet action '{action}'.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to control pets.");

            var command = $"pet-action {action} {request.Uid}";
            if (request.TargetUid != 0)
                command += $" {request.TargetUid}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });
    }

    private static SessionResponse FindSession(ManagerRouteContext<SessionManager> context, string profile)
    {
        return context
            .Services.List()
            .FirstOrDefault(item => item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }
}
