using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class ProfileEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles", _ =>
            ManagerApiResponses.Json(HttpStatusCode.OK, ManagerProfileStore.ListProfiles())
        );

        router.MapGet("/v1/profiles/{profile}/autologin", context =>
            ManagerApiResponses.Json(
                HttpStatusCode.OK,
                ManagerProfileStore.ListAutoLogin(context.RouteValue("profile"))
            )
        );

        router.MapGet("/v1/profiles/{profile}/logs", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var worker = context
                .Services.List()
                .FirstOrDefault(session =>
                    session.Running && session.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
                );
            return ManagerApiResponses.Json(HttpStatusCode.OK, WorkerLogReader.Read(profile, worker?.ProcessId));
        });

        router.MapPut("/v1/profiles/{profile}/volume", async context =>
        {
            var request = context.ReadJson<ClientVolumeRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A client volume is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var volume = ManagerProfileStore.SaveClientVolume(profile, request.Volume);
            ManagerLog.Info($"Updated client volume for profile '{profile}' to {volume}%.");

            var session = context
                .Services.List()
                .FirstOrDefault(item =>
                    item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
                );
            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, $"client-volume {volume}")
                        .ConfigureAwait(false);
                    if (!workerResponse.Success)
                        ManagerLog.Error(
                            $"Could not apply client volume for profile '{profile}': {workerResponse.Error}"
                        );
                }
                catch (Exception exception)
                {
                    ManagerLog.Error($"Could not apply client volume for profile '{profile}': {exception.Message}");
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, new { profile, volume });
        });

        router.MapPost("/v1/profiles", context =>
        {
            var request = context.ReadJson<ProfileRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Profile details are required.");

            var profile = ManagerProfileStore.AddProfile(request);
            ManagerLog.Info($"Added profile '{profile}' for client '{request.Client}'.");
            return ManagerApiResponses.Json(HttpStatusCode.Created, new { profile, username = request.Username });
        });

        router.MapPut("/v1/profiles/{profile}", context =>
        {
            var currentProfile = context.RouteValue("profile");
            var request = context.ReadJson<ProfileRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Profile details are required.");

            currentProfile = ManagerProfileStore.ResolveExistingProfile(currentProfile);
            var profile = ManagerProfileStore.UpdateProfile(
                currentProfile,
                request,
                context.Services.HasRunningProfile(currentProfile)
            );
            ManagerLog.Info($"Updated profile '{currentProfile}' to '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { profile, username = request.Username });
        });

        router.MapDelete("/v1/profiles", context =>
        {
            var request = context.ReadJson<ProfileRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A profile name is required.");

            var profile = ManagerProfileStore.RemoveProfile(
                request.Profile,
                context.Services.HasRunningProfile(request.Profile)
            );
            ManagerLog.Info($"Removed profile '{profile}' and deleted its profile data and logs.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { profile, dataDeleted = true });
        });

        router.MapPost("/v1/autologin", context =>
        {
            var request = context.ReadJson<CreateAutoLoginRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Autologin account details are required.");

            var account = ManagerProfileStore.CreateAutoLogin(
                request,
                context.Services.HasRunningProfile(request.Profile)
            );
            ManagerLog.Info($"Saved autologin account for profile '{account.Profile}'.");
            return ManagerApiResponses.Json(
                HttpStatusCode.Created,
                new
                {
                    profile = account.Profile,
                    username = account.Username,
                    enabled = true,
                }
            );
        });

        router.MapPut("/v1/autologin", context =>
        {
            var request = context.ReadJson<AutoLoginSettingsRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Autologin settings are required.");

            var updated = ManagerProfileStore.SaveAutoLoginSettings(
                request,
                context.Services.HasRunningProfile(request.Profile)
            );
            ManagerLog.Info(
                $"Updated autologin settings for profile '{request.Profile}' and account '{request.Username}'."
            );
            return ManagerApiResponses.Json(HttpStatusCode.OK, updated);
        });
    }
}
