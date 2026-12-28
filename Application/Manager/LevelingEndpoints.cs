using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class LevelingEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/leveling", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.GetLevelingConfig(profile);
            var session = FindSession(context, profile);
            var response = new LevelingViewResponse
            {
                Profile = profile,
                Config = config,
                SessionRunning = session != null,
            };

            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "leveling-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.State = workerResponse.Data;
                    else
                        response.StateError = workerResponse.Error ?? "The worker did not return leveling data.";
                }
                catch (Exception exception)
                {
                    response.StateError = exception.Message;
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapGet("/v1/profiles/{profile}/leveling/tree", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return ManagerApiResponses.Json(HttpStatusCode.OK, SkillTreeService.GetSkillTree(profile));
        });

        router.MapPut("/v1/profiles/{profile}/leveling", async context =>
        {
            var request = context.ReadJson<LevelingConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Leveling settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SaveLevelingConfig(profile, request);
            var session = FindSession(context, profile);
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

            ManagerLog.Info($"Saved leveling settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });

        router.MapPost("/v1/profiles/{profile}/leveling/skills/learn", async context =>
        {
            var request = context.ReadJson<SkillLearnRequest>();
            if (request == null || request.SkillId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A skill ID is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to learn skills.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"learn-skill {request.SkillId}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/leveling/mastery/raise", async context =>
        {
            var request = context.ReadJson<MasteryRaiseRequest>();
            if (request == null || request.MasteryId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A mastery ID is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to raise masteries.");

            var levels = Math.Max(1, (int)request.Levels);
            var workerResponse = await context
                .Services.SendAsync(session.Id, $"raise-mastery {request.MasteryId} {levels}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapGet("/v1/profiles/{profile}/leveling/mastery-icon/{masteryId}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("masteryId"), out var masteryId) || masteryId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Mastery icon was not found.");
            if (!SkillTreeService.TryGetMasteryIconFile(profile, masteryId, out var iconFile))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Mastery icon is unavailable.");

            var bytes = SkillIconService.GetIconWebPByPath(profile, iconFile);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Mastery icon is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });

        router.MapGet("/v1/profiles/{profile}/leveling/group-icon/{masteryId}/{page}/{row}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("masteryId"), out var masteryId) || masteryId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill row icon was not found.");
            if (!int.TryParse(context.RouteValue("page"), out var page) || page < 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill row icon was not found.");
            if (!int.TryParse(context.RouteValue("row"), out var row))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill row icon was not found.");
            if (!SkillTreeService.TryGetGroupIconFile(profile, masteryId, page, row, out var iconFile))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill row icon is unavailable.");

            var bytes = SkillIconService.GetIconWebPByPath(profile, iconFile);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill row icon is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });
    }

    private static SessionResponse FindSession(ManagerRouteContext<SessionManager> context, string profile)
    {
        return context
            .Services.List()
            .FirstOrDefault(item => item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }
}
