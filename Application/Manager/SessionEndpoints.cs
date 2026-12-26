using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using RSBot.Core.Components;

namespace RSBot.Manager;

internal static class SessionEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapPost("/v1/scripts/execute", async context =>
        {
            var request = context.ReadJson<PythonExecutionRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A target and Python source are required.");

            var result = await context
                .Services.ExecutePythonAsync(request.Target, request.Source, request.Args)
                .ConfigureAwait(false);
            return ManagerApiResponses.Json(HttpStatusCode.OK, result);
        });

        router.MapGet("/v1/python/functions", context =>
        {
            return ManagerApiResponses.Json(
                HttpStatusCode.OK,
                new { Functions = ReadPythonFunctions() }
            );
        });

        router.MapGet("/v1/sessions", async context =>
            ManagerApiResponses.Json(
                HttpStatusCode.OK,
                await context.Services.ListWithStateAsync().ConfigureAwait(false)
            )
        );

        router.MapPost("/v1/sessions", async context =>
        {
            var request = context.ReadJson<CreateSessionRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.Profile))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A profile is required.");

            request.Profile = ManagerProfileStore.ResolveExistingProfile(request.Profile);
            ManagerProfileStore.EnsureProfileClientPath(request.Profile);
            AuthPromptStore.Clear(ManagerProfileStore.GetProfileDirectoryPath(request.Profile));
            var session = await context.Services.CreateAsync(request).ConfigureAwait(false);
            return ManagerApiResponses.Json(HttpStatusCode.Created, session);
        });

        router.MapGet("/v1/profiles/{profile}/state", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = context
                .Services.List()
                .FirstOrDefault(item =>
                    item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase)
                );
            var response = new ProfileStateResponse
            {
                Profile = profile,
                SessionRunning = session != null,
                ClientVolume = ManagerProfileStore.GetClientVolume(profile),
            };
            if (session == null)
                return ManagerApiResponses.Json(HttpStatusCode.OK, response);

            response.AuthPrompt = AuthPromptStore.ReadRequest(ManagerProfileStore.GetProfileDirectoryPath(profile));

            try
            {
                var workerResponse = await context
                    .Services.SendAsync(session.Id, "session-state")
                    .ConfigureAwait(false);
                if (workerResponse.Success && workerResponse.Data.HasValue)
                {
                    var workerState = workerResponse.Data.Value.Deserialize<WorkerRuntimeState>(
                        ManagerProtocol.JsonOptions
                    );
                    if (workerState != null)
                    {
                        response.ClientRunning = workerState.ClientRunning;
                        response.Clientless = workerState.Clientless;
                        response.ClientVisible = workerState.ClientVisible;
                        response.GameReady = workerState.GameReady;
                        response.PlayerConnected = workerState.PlayerConnected;
                        response.BotRunning = workerState.BotRunning;
                        response.Character = workerState.Character;
                        response.CharacterModel = workerState.CharacterModel;
                        response.CharacterLevel = workerState.CharacterLevel;
                        response.CharacterRace = workerState.CharacterRace;
                        response.CharacterUniqueId = workerState.CharacterUniqueId;
                        response.CharacterPortrait = workerState.CharacterPortrait;
                        response.ServerName = workerState.ServerName;
                        response.X = workerState.X;
                        response.Y = workerState.Y;
                        response.Z = workerState.Z;
                        response.Region = workerState.Region;
                        response.Health = workerState.Health;
                        response.MaximumHealth = workerState.MaximumHealth;
                        response.Mana = workerState.Mana;
                        response.MaximumMana = workerState.MaximumMana;
                        response.Experience = workerState.Experience;
                        response.MaximumExperience = workerState.MaximumExperience;
                        response.SkillExperience = workerState.SkillExperience;
                        response.SkillPoints = workerState.SkillPoints;
                        response.StatPoints = workerState.StatPoints;
                        response.BerzerkPoints = workerState.BerzerkPoints;
                        response.Gold = workerState.Gold;
                        response.Strength = workerState.Strength;
                        response.Intelligence = workerState.Intelligence;
                    }
                }
                else
                {
                    response.Error = workerResponse.Error;
                }
            }
            catch (Exception exception)
            {
                response.Error = exception.Message;
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPost("/v1/profiles/{profile}/auth-prompt", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var request = context.ReadJson<AuthPromptResponse>();
            if (request == null || string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Action))
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "An authorization prompt id and action are required."
                );

            string profileDirectory = ManagerProfileStore.GetProfileDirectoryPath(profile);
            AuthPromptRequest pending = AuthPromptStore.ReadRequest(profileDirectory);
            if (pending == null)
                return ManagerApiResponses.Error(
                    HttpStatusCode.NotFound,
                    "There is no pending authorization prompt for this profile."
                );
            if (!string.Equals(pending.Id, request.Id, StringComparison.Ordinal))
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    "The authorization prompt is no longer current."
                );

            AuthPromptStore.WriteResponse(profileDirectory, request);
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { submitted = true });
        });

        router.MapGet("/v1/profiles/{profile}/character-portrait/{portrait}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var portrait = context.RouteValue("portrait");
            var bytes = SkillIconService.GetCharacterPortraitWebP(profile, portrait);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Character portrait is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });

        router.MapPost("/v1/sessions/{id}/actions/{action}", async context =>
        {
            var id = context.RouteValue("id");
            var action = context.RouteValue("action");
            if (action.Equals("stop-worker", StringComparison.OrdinalIgnoreCase))
            {
                if (!await context.Services.RemoveAsync(id).ConfigureAwait(false))
                    return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Session was not found.");

                ManagerLog.Info($"Stopped worker session '{id}'.");
                return ManagerApiResponses.Json(HttpStatusCode.OK, new { stopped = true });
            }

            var command = action.ToLowerInvariant() switch
            {
                "launch-client" => "launch-client",
                "launch-clientless" => "launch-clientless",
                "show" => "show",
                "hide" => "hide",
                "go-clientless" => "go-clientless",
                "attach-client" => "attach-client",
                "start-bot" => "start-bot",
                "stop-bot" => "stop-bot",
                "disconnect" => "disconnect",
                _ => null,
            };
            if (command == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, $"Unknown session action '{action}'.");

            var response = await context.Services.SendAsync(id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(response, HttpStatusCode.Accepted);
        });

        router.MapDelete("/v1/sessions/{id}", async context =>
        {
            var id = context.RouteValue("id");
            if (!await context.Services.RemoveAsync(id).ConfigureAwait(false))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Session was not found.");

            return ManagerApiResponses.Json(HttpStatusCode.OK, new { stopped = true });
        });
    }

    private static object[] ReadPythonFunctions()
    {
        var stubPath = Path.Combine(
            AppContext.BaseDirectory,
            "Data",
            "Python",
            "Plugins",
            "OasisBot.pyi"
        );
        if (!File.Exists(stubPath))
            return Array.Empty<object>();

        var functions = new List<object>();
        var group = "General";
        foreach (var rawLine in File.ReadLines(stubPath))
        {
            var line = rawLine.TrimStart('\uFEFF');
            var trimmed = line.Trim();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                var comment = trimmed.Substring(2).Trim();
                if (
                    !comment.StartsWith("Auto-generated", StringComparison.OrdinalIgnoreCase)
                    && !comment.StartsWith("Generated:", StringComparison.OrdinalIgnoreCase)
                )
                    group = comment;
                continue;
            }

            if (!trimmed.StartsWith("def ", StringComparison.Ordinal))
                continue;
            var openParen = trimmed.IndexOf('(');
            if (openParen <= 4)
                continue;
            var name = trimmed.Substring(4, openParen - 4).Trim();
            if (name.Length == 0)
                continue;
            functions.Add(
                new
                {
                    Name = name,
                    Signature = trimmed,
                    Group = group,
                }
            );
        }

        return functions.ToArray();
    }
}
