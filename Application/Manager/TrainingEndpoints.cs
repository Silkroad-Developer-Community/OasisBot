using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class TrainingEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/training", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var plan = ManagerProfileStore.GetTrainingPlan(profile);
            var session = context
                .Services.List()
                .FirstOrDefault(item =>
                    item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
                );

            var response = new TrainingViewResponse
            {
                Profile = profile,
                Plan = plan,
                SessionId = session?.Id,
                SessionRunning = session != null,
            };

            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "training-report")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                    {
                        response.Report = workerResponse.Data;
                    }
                    else
                    {
                        response.ReportError = workerResponse.Error ?? "The worker did not return a training report.";
                    }
                }
                catch (Exception exception)
                {
                    response.ReportError = exception.Message;
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapGet("/v1/profiles/{profile}/monsters", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return ManagerApiResponses.Json(HttpStatusCode.OK, MonsterReferenceService.GetMonsters(profile));
        });

        router.MapGet("/v1/profiles/{profile}/training/position", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = context
                .Services.List()
                .FirstOrDefault(item =>
                    item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
                );
            if (session == null)
                throw new InvalidOperationException("Start a worker to read the current position.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, "training-position")
                .ConfigureAwait(false);
            if (!workerResponse.Success)
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    workerResponse.Error ?? "The worker could not read the current position."
                );

            return ManagerApiResponses.Json(HttpStatusCode.OK, workerResponse.Data);
        });

        router.MapPut("/v1/profiles/{profile}/training", async context =>
        {
            var request = context.ReadJson<TrainingSaveRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Training settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var plan = ManagerProfileStore.SaveTrainingPlan(profile, request);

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

            ManagerLog.Info($"Saved training settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, plan);
        });
    }
}
