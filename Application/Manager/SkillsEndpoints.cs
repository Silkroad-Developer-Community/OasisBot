using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class SkillsEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/skills", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.GetSkillsConfig(profile);
            var session = FindSession(context, profile);
            var configuredIds = new[] { config.ImbueSkillId, config.TeleportSkillId, config.ResurrectionSkillId }
                .Concat(config.BuffSkills ?? new System.Collections.Generic.List<uint>())
                .Concat(
                    (
                        config.AttackSkillsByRarity
                        ?? new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<uint>>()
                    ).Values.SelectMany(items => items ?? new System.Collections.Generic.List<uint>())
                )
                .Concat(
                    (
                        config.AttackSkillGroups ?? new System.Collections.Generic.List<AttackSkillGroupResponse>()
                    ).SelectMany(group => group?.SkillIds ?? new System.Collections.Generic.List<uint>())
                );
            var response = new SkillsViewResponse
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
                        .Services.SendAsync(session.Id, "skills-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.Skills = workerResponse.Data;
                    else
                        response.SkillsError = workerResponse.Error ?? "The worker did not return skill data.";
                }
                catch (Exception exception)
                {
                    response.SkillsError = exception.Message;
                }
            }

            response.SkillReferences = SkillInfoService.GetSkillSummaries(profile, configuredIds);

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPut("/v1/profiles/{profile}/skills", async context =>
        {
            var request = context.ReadJson<SkillsConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Skills settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SaveSkillsConfig(profile, request);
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

            ManagerLog.Info($"Saved skills settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });

        router.MapPost("/v1/profiles/{profile}/skills/cast", async context =>
        {
            var request = context.ReadJson<SkillCastRequest>();
            if (request == null || request.SkillId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A skill ID is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to cast skills.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"cast-skill {request.SkillId}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/skills/resolve", context =>
        {
            var request = context.ReadJson<SkillResolveRequest>() ?? new SkillResolveRequest();
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var summaries = SkillInfoService.GetSkillSummaries(profile, request.SkillIds ?? Array.Empty<uint>());
            return ManagerApiResponses.Json(HttpStatusCode.OK, summaries);
        });

        router.MapGet("/v1/profiles/{profile}/skills/info/{skillId}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("skillId"), out var skillId) || skillId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill info was not found.");

            var info = SkillInfoService.GetSkillInfo(profile, skillId);
            if (!info.Available)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, info.Error ?? "Skill info was not found.");

            return ManagerApiResponses.Json(HttpStatusCode.OK, info);
        });

        router.MapGet("/v1/profiles/{profile}/skills/icon/{skillId}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("skillId"), out var skillId) || skillId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill icon was not found.");

            var bytes = SkillIconService.GetIconWebP(profile, skillId);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Skill icon is unavailable.");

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
