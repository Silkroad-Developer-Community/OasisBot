using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class PartyEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/party", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var section = ReadQueryString(context.Request.Query, "section", "general").Trim().ToLowerInvariant();
            if (section is not ("general" or "matching" or "buffing" or "all"))
                section = "general";

            var config = ManagerProfileStore.GetPartyConfig(profile);
            var session = FindSession(context, profile);
            var response = new PartyViewResponse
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
                        .Services.SendAsync(session.Id, $"party-state {section}")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                        response.State = workerResponse.Data;
                    else
                        response.StateError = workerResponse.Error ?? "The worker did not return party data.";
                }
                catch (Exception exception)
                {
                    response.StateError = exception.Message;
                }

                if (section != "matching")
                {
                    var partyMemberNames = ReadPartyMemberNames(response.State);
                    response.LocalPlayers = await BuildLocalPlayersAsync(context, profile, partyMemberNames)
                        .ConfigureAwait(false);
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPut("/v1/profiles/{profile}/party/config/{section}", async context =>
        {
            var section = context.RouteValue("section").Trim().ToLowerInvariant();
            if (section is not ("general" or "matching" or "buffing"))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Unknown party config section.");

            var request = context.ReadJson<PartyConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Party settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SavePartyConfigSection(profile, section, request);
            await ReloadPartyConfigAsync(context, profile).ConfigureAwait(false);
            ManagerLog.Info($"Saved party {section} settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });

        router.MapPut("/v1/profiles/{profile}/party/config", async context =>
        {
            var request = context.ReadJson<PartyConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Party settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SavePartyConfig(profile, request);
            await ReloadPartyConfigAsync(context, profile).ConfigureAwait(false);
            ManagerLog.Info($"Saved party settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });

        router.MapPost("/v1/profiles/{profile}/party/invite", async context =>
        {
            var request = context.ReadJson<PartyInviteRequest>();
            if (request == null || request.UniqueId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A player to invite is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, $"party-invite {request.UniqueId}")
                .ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/invite/respond", async context =>
        {
            var request = context.ReadJson<PartyInviteRespondRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An invitation response is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var command = request.Accept ? "party-invite-accept" : "party-invite-refuse";
            return await SendPartyCommandAsync(context, profile, command).ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/leave", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, "party-leave").ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/banish", async context =>
        {
            var request = context.ReadJson<PartyBanishRequest>();
            if (request == null || request.MemberId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A party member is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, $"party-banish {request.MemberId}")
                .ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/matching/create", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, "party-matching-create").ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/matching/change", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, "party-matching-change").ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/matching/delete", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, "party-matching-delete").ConfigureAwait(false);
        });

        router.MapPost("/v1/profiles/{profile}/party/matching/join", async context =>
        {
            var request = context.ReadJson<PartyMatchingJoinRequest>();
            if (request == null || request.Id == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A party listing is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return await SendPartyCommandAsync(context, profile, $"party-matching-join {request.Id}")
                .ConfigureAwait(false);
        });

        router.MapGet("/v1/profiles/{profile}/party/matching/list", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var page = ReadQueryInt(context.Request.Query, "page", 0);
            if (page < 0 || page > 255)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "The party list page is invalid.");

            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to view the party list.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"party-matching-list {page}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });
    }

    private static async Task<PartyPlayerResponse[]> BuildLocalPlayersAsync(
        ManagerRouteContext<SessionManager> context,
        string currentProfile,
        HashSet<string> partyMemberNames
    )
    {
        string currentClient;
        try
        {
            currentClient = ManagerProfileStore.GetProfileClientName(currentProfile);
        }
        catch
        {
            return Array.Empty<PartyPlayerResponse>();
        }

        var sessions = new List<SessionResponse>();
        foreach (var session in context.Services.List())
        {
            if (!session.Running || session.Profile.Equals(currentProfile, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                if (
                    ManagerProfileStore
                        .GetProfileClientName(session.Profile)
                        .Equals(currentClient, StringComparison.OrdinalIgnoreCase)
                )
                    sessions.Add(session);
            }
            catch (Exception exception)
            {
                ManagerLog.Error($"Could not resolve client for session '{session.Id}': {exception.Message}");
            }
        }

        var results = await Task.WhenAll(
                sessions.Select(async session =>
                {
                    try
                    {
                        var workerResponse = await context
                            .Services.SendAsync(session.Id, "session-state")
                            .ConfigureAwait(false);
                        if (!workerResponse.Success || !workerResponse.Data.HasValue)
                            return null;

                        var state = workerResponse.Data.Value.Deserialize<WorkerRuntimeState>(
                            ManagerProtocol.JsonOptions
                        );
                        if (state == null || !state.PlayerConnected || string.IsNullOrWhiteSpace(state.Character))
                            return null;

                        return new PartyPlayerResponse
                        {
                            Name = state.Character,
                            UniqueId = state.CharacterUniqueId,
                            Level = state.CharacterLevel,
                            Race = state.CharacterRace ?? string.Empty,
                            Portrait = state.CharacterPortrait,
                            IsLocal = true,
                            InParty = partyMemberNames.Contains(state.Character),
                        };
                    }
                    catch (Exception exception)
                    {
                        ManagerLog.Error(
                            $"Could not read party player state for session '{session.Id}': {exception.Message}"
                        );
                        return null;
                    }
                })
            )
            .ConfigureAwait(false);

        return results
            .Where(player => player != null)
            .GroupBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static HashSet<string> ReadPartyMemberNames(JsonElement? state)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!state.HasValue || state.Value.ValueKind != JsonValueKind.Object)
            return names;
        if (!state.Value.TryGetProperty("members", out var members) || members.ValueKind != JsonValueKind.Array)
            return names;

        foreach (var member in members.EnumerateArray())
        {
            if (member.ValueKind != JsonValueKind.Object)
                continue;
            if (member.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
            {
                var value = name.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    names.Add(value);
            }
        }

        return names;
    }

    private static async Task ReloadPartyConfigAsync(ManagerRouteContext<SessionManager> context, string profile)
    {
        var session = FindSession(context, profile);
        if (session == null)
            return;

        try
        {
            var reload = await context.Services.SendAsync(session.Id, "party-reload-config").ConfigureAwait(false);
            if (!reload.Success)
                ManagerLog.Error($"Could not reload party config in worker: {reload.Error}");
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not reload party config in worker: {exception.Message}");
        }
    }

    private static async Task<ManagerApiResponse> SendPartyCommandAsync(
        ManagerRouteContext<SessionManager> context,
        string profile,
        string command
    )
    {
        var session = FindSession(context, profile);
        if (session == null)
            throw new InvalidOperationException("Start a worker to use party actions.");

        var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
        return ManagerApiResponses.Worker(workerResponse);
    }

    private static SessionResponse FindSession(ManagerRouteContext<SessionManager> context, string profile)
    {
        return context
            .Services.List()
            .FirstOrDefault(item => item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadQueryString(string query, string name, string defaultValue)
    {
        if (string.IsNullOrWhiteSpace(query))
            return defaultValue;

        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            if (!key.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (pair.Length < 2)
                return defaultValue;
            var value = Uri.UnescapeDataString(pair[1]);
            return string.IsNullOrWhiteSpace(value) ? defaultValue : value;
        }

        return defaultValue;
    }

    private static int ReadQueryInt(string query, string name, int defaultValue)
    {
        if (string.IsNullOrWhiteSpace(query))
            return defaultValue;

        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            if (!key.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (pair.Length < 2 || !int.TryParse(Uri.UnescapeDataString(pair[1]), out var value))
                return defaultValue;
            return value;
        }

        return defaultValue;
    }
}
