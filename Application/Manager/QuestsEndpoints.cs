using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal sealed class QuestsViewResponse
{
    public string Profile { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string Error { get; set; }
}

internal sealed class QuestTalkRequest
{
    public string NpcCode { get; set; }
    public uint[] QuestIds { get; set; }
}

internal sealed class QuestSelectRequest
{
    public int Index { get; set; }
}

internal sealed class QuestRewardRequest
{
    public uint QuestId { get; set; }
    public uint ItemId { get; set; }
}

internal static class QuestsEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/quests", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            var response = new QuestsViewResponse { Profile = profile, SessionRunning = session != null };
            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "quest-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.State = workerResponse.Data;
                    else
                        response.Error = workerResponse.Error ?? "The worker did not return quest data.";
                }
                catch (Exception exception)
                {
                    response.Error = exception.Message;
                }
            }
            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapGet("/v1/profiles/{profile}/quests/available", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            var response = new QuestsViewResponse { Profile = profile, SessionRunning = session != null };
            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "quest-available")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.State = workerResponse.Data;
                    else
                        response.Error = workerResponse.Error ?? "The worker did not return available quests.";
                }
                catch (Exception exception)
                {
                    response.Error = exception.Message;
                }
            }
            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPost("/v1/profiles/{profile}/quests/talk", async context =>
        {
            var request = context.ReadJson<QuestTalkRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.NpcCode))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An NPC code is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                return ManagerApiResponses.Error(HttpStatusCode.Conflict, "Start a worker to talk to NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"quest-npc-talk {request.NpcCode.Trim()}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/quests/accept-all", async context =>
        {
            var request = context.ReadJson<QuestTalkRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.NpcCode))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An NPC code is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                return ManagerApiResponses.Error(HttpStatusCode.Conflict, "Start a worker to talk to NPCs.");

            var questIds = (request.QuestIds ?? Array.Empty<uint>()).Where(id => id != 0).Distinct().ToArray();
            var command = $"quest-npc-accept-all {request.NpcCode.Trim()}";
            if (questIds.Length > 0)
                command += " " + string.Join(",", questIds);
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/quests/region-accept-all", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                return ManagerApiResponses.Error(HttpStatusCode.Conflict, "Start a worker to talk to NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, "quest-region-accept-all")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/quests/region-complete-all", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                return ManagerApiResponses.Error(HttpStatusCode.Conflict, "Start a worker to talk to NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, "quest-region-complete-all")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/quests/select", async context =>
        {
            var request = context.ReadJson<QuestSelectRequest>();
            if (request == null || request.Index < 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid dialog option is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                return ManagerApiResponses.Error(HttpStatusCode.Conflict, "Start a worker to talk to NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"quest-npc-select {request.Index}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/quests/reward", async context =>
        {
            var request = context.ReadJson<QuestRewardRequest>();
            if (request == null || request.QuestId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid quest ID is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                return ManagerApiResponses.Error(HttpStatusCode.Conflict, "Start a worker to talk to NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"quest-npc-reward {request.QuestId} {request.ItemId}")
                .ConfigureAwait(false);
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
