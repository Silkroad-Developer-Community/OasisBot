using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal sealed class MapViewResponse
{
    public string Profile { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string Error { get; set; }
    public MapLocalPlayerResponse[] LocalPlayers { get; set; } = Array.Empty<MapLocalPlayerResponse>();
}

internal sealed class MapLocalPlayerResponse
{
    public string Profile { get; set; }
    public string SessionId { get; set; }
    public string Name { get; set; }
    public uint UniqueId { get; set; }
    public int Level { get; set; }
    public string Race { get; set; }
    public string Portrait { get; set; }
    public string ServerName { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public ushort Region { get; set; }
    public bool InParty { get; set; }
    public JsonElement? Details { get; set; }
}

internal sealed class MapMoveRequest
{
    public float X { get; set; }
    public float Y { get; set; }
    public ushort Region { get; set; }
    public string Mode { get; set; }
}

internal sealed class MapPathRequest
{
    public float X { get; set; }
    public float Y { get; set; }
    public ushort Region { get; set; }
    public bool NoTeleport { get; set; }
}

internal sealed class MapNavPathRequest
{
    public float X { get; set; }
    public float Y { get; set; }
    public ushort Region { get; set; }
    public float? StartX { get; set; }
    public float? StartY { get; set; }
    public ushort? StartRegion { get; set; }
}

internal sealed class MapNavmeshRequest
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Radius { get; set; } = 120;
    public bool IsDungeon { get; set; }
    public ushort Region { get; set; }
    public string FloorName { get; set; }
}

internal sealed class NavMeshCacheEnsureRequest
{
    public string Profile { get; set; }
    public string Kind { get; set; }
    public ushort Region { get; set; }
    public int ObjectIndex { get; set; }
    public string ObjectPath { get; set; }
}

internal sealed class NavMeshGenerateRequest
{
    public string Profile { get; set; }
}

internal sealed class MapReturnPointRequest
{
    public int Id { get; set; }
}

internal sealed class MapTrainingAreaRequest
{
    public float X { get; set; }
    public float Y { get; set; }
    public ushort Region { get; set; }
    public string Name { get; set; }
}

internal sealed class MapTeleportRequest
{
    public uint NpcUid { get; set; }
    public uint TargetId { get; set; }
}

internal sealed class MapSetReturnPointRequest
{
    public uint NpcUid { get; set; }
}

internal sealed class MapNpcOpenRequest
{
    public string Code { get; set; }
    public string Service { get; set; }
}

internal sealed class MapNpcBuyRequest
{
    public string Code { get; set; }
    public int Tab { get; set; }
    public int Slot { get; set; }
    public int Amount { get; set; }
}

internal sealed class MapNpcSupplyClaimRequest
{
    public string Code { get; set; }
    public uint RewardId { get; set; }
}

internal sealed class MapNpcStorageRequest
{
    public string Code { get; set; }
    public string Direction { get; set; }
    public int SourceSlot { get; set; } = -1;
    public int DestinationSlot { get; set; } = -1;
}

internal static class MapEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/map", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            var response = new MapViewResponse { Profile = profile, SessionRunning = session != null };

            if (session != null)
            {
                try
                {
                    var workerResponse = await context
                        .Services.SendAsync(session.Id, "map-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                    {
                        response.State = workerResponse.Data;
                        var serverName = ReadStateString(response.State, "serverName");
                        var partyMemberNames = ReadPartyMemberNames(response.State);
                        response.LocalPlayers = await BuildLocalPlayersAsync(
                                context,
                                profile,
                                session.Id,
                                serverName,
                                partyMemberNames
                            )
                            .ConfigureAwait(false);
                    }
                    else
                        response.Error = workerResponse.Error ?? "The worker did not return map data.";
                }
                catch (Exception exception)
                {
                    response.Error = exception.Message;
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapGet("/v1/profiles/{profile}/map/player-details", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to inspect the player.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, "map-player-details")
                .ConfigureAwait(false);
            if (!workerResponse.Success)
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    workerResponse.Error ?? "The worker did not return player details."
                );
            return ManagerApiResponses.Json(HttpStatusCode.OK, workerResponse.Data);
        });

        router.MapGet("/v1/profiles/{profile}/map/entity/{uid}", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("uid"), out var uid) || uid == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid entity UID is required.");

            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to inspect entities.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"map-entity-details {uid}")
                .ConfigureAwait(false);
            if (!workerResponse.Success)
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    workerResponse.Error ?? "The worker did not return entity details."
                );
            return ManagerApiResponses.Json(HttpStatusCode.OK, workerResponse.Data);
        });

        router.MapPost("/v1/profiles/{profile}/map/move", async context =>
        {
            var request = context.ReadJson<MapMoveRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Map movement details are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to move the character.");

            var mode =
                string.Equals(request.Mode, "navlink", StringComparison.OrdinalIgnoreCase) ? "navlink"
                : (
                    string.Equals(request.Mode, "no-teleport", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(request.Mode, "walk", StringComparison.OrdinalIgnoreCase)
                )
                    ? "no-teleport"
                : "direct";
            var command =
                $"map-move {mode} "
                + $"{request.X.ToString("R", CultureInfo.InvariantCulture)} "
                + $"{request.Y.ToString("R", CultureInfo.InvariantCulture)} "
                + $"{request.Region.ToString(CultureInfo.InvariantCulture)}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/path", async context =>
        {
            var request = context.ReadJson<MapPathRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Map path details are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to calculate a navlink path.");

            var command =
                "map-path "
                + $"{request.X.ToString("R", CultureInfo.InvariantCulture)} "
                + $"{request.Y.ToString("R", CultureInfo.InvariantCulture)} "
                + $"{request.Region.ToString(CultureInfo.InvariantCulture)}"
                + (request.NoTeleport ? " no-teleport" : string.Empty);
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/navpath", async context =>
        {
            var request = context.ReadJson<MapNavPathRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Map path details are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!ManagerNavMeshService.IsNavMeshEnabledForProfile(profile))
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "NavMesh is disabled for this client. Enable it in the client settings."
                );
            var hasStart = request.StartX.HasValue && request.StartY.HasValue && request.StartRegion.HasValue;
            float startX;
            float startY;
            ushort startRegion;

            if (hasStart)
            {
                startX = request.StartX.Value;
                startY = request.StartY.Value;
                startRegion = request.StartRegion.Value;
            }
            else
            {
                // Fallback for callers that only pass a destination: use the current player
                // position if a worker is running. Explicit start coordinates never need one.
                var session = FindSession(context, profile);
                if (session == null)
                    return ManagerApiResponses.Error(
                        HttpStatusCode.BadRequest,
                        "Start coordinates are required when no worker is running."
                    );
                var stateResponse = await context.Services.SendAsync(session.Id, "session-state").ConfigureAwait(false);
                if (!stateResponse.Success || !stateResponse.Data.HasValue)
                    return ManagerApiResponses.Error(
                        HttpStatusCode.Conflict,
                        stateResponse.Error ?? "Could not read the player position."
                    );
                var state = stateResponse.Data.Value.Deserialize<WorkerRuntimeState>(ManagerProtocol.JsonOptions);
                if (state == null || state.Region == 0)
                    return ManagerApiResponses.Error(HttpStatusCode.Conflict, "The player position is unavailable.");
                startX = state.X;
                startY = state.Y;
                startRegion = state.Region;
            }

            if (
                !ManagerNavMeshService.TryFindPath(
                    profile,
                    startX,
                    startY,
                    startRegion,
                    request.X,
                    request.Y,
                    request.Region,
                    out var path
                )
            )
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    "No navmesh path was found to the requested position."
                        + (
                            string.IsNullOrEmpty(RSBot.NavMeshApi.Pathfinding.NavMeshPathfinder.LastFailureDetail)
                                ? string.Empty
                                : " [" + RSBot.NavMeshApi.Pathfinding.NavMeshPathfinder.LastFailureDetail + "]"
                        )
                );

            var response = new WorkerResponse
            {
                Success = true,
                Data = JsonSerializer.SerializeToElement(path, ManagerProtocol.JsonOptions),
            };
            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapGet("/v1/profiles/{profile}/map/static-points", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var json = ManagerReferenceService.GetMapStaticPointsJson(profile);
            return ManagerApiResponses.Bytes(
                System.Text.Encoding.UTF8.GetBytes(json),
                "application/json; charset=utf-8"
            );
        });

        router.MapGet("/v1/profiles/{profile}/map/dungeons", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return ManagerApiResponses.Json(
                HttpStatusCode.OK,
                new { layers = ManagerNavMeshService.GetDungeonLayers(profile) }
            );
        });

        router.MapGet("/v1/navmesh/generate", context =>
        {
            return ManagerApiResponses.Json(HttpStatusCode.OK, ManagerNavMeshService.GetGenerationStatus());
        });

        router.MapPost("/v1/navmesh/generate", context =>
        {
            var request = context.ReadJson<NavMeshGenerateRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.Profile))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A profile is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(request.Profile);
            if (!ManagerNavMeshService.IsNavMeshEnabledForProfile(profile))
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "NavMesh generation is disabled for this client."
                );
            return ManagerApiResponses.Json(HttpStatusCode.OK, ManagerNavMeshService.StartGeneration(profile));
        });

        router.MapPost("/v1/navmesh/cache/ensure", context =>
        {
            var request = context.ReadJson<NavMeshCacheEnsureRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.Profile))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A profile is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(request.Profile);
            if (!ManagerNavMeshService.IsNavMeshEnabledForProfile(profile))
                return ManagerApiResponses.Json(
                    HttpStatusCode.OK,
                    new { ensured = false, disabled = true }
                );
            ManagerNavMeshService.EnsureNavigationCache(
                profile,
                request.Kind,
                request.Region,
                request.ObjectIndex,
                request.ObjectPath
            );
            return ManagerApiResponses.Json(HttpStatusCode.OK, new { ensured = true });
        });

        router.MapPost("/v1/profiles/{profile}/map/navmesh", context =>
        {
            var request = context.ReadJson<MapNavmeshRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Navmesh details are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!ManagerNavMeshService.IsNavMeshEnabledForProfile(profile))
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "NavMesh is disabled for this client. Enable it in the client settings."
                );
            var geometry = ManagerNavMeshService.GetGeometry(profile, request);
            return ManagerApiResponses.Json(HttpStatusCode.OK, geometry);
        });

        router.MapPost("/v1/profiles/{profile}/map/return-point", async context =>
        {
            var request = context.ReadJson<MapReturnPointRequest>();
            if (request == null || request.Id <= 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid return point ID is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to teleport to a return point.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"map-return-point {request.Id}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/training-area", async context =>
        {
            var request = context.ReadJson<MapTrainingAreaRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Training area details are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var plan = ManagerProfileStore.SetActiveTrainingArea(
                profile,
                request.X,
                request.Y,
                request.Region,
                request.Name
            );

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

            return ManagerApiResponses.Json(HttpStatusCode.OK, plan);
        });

        router.MapPost("/v1/profiles/{profile}/map/teleport", async context =>
        {
            var request = context.ReadJson<MapTeleportRequest>();
            if (request == null || request.NpcUid == 0 || request.TargetId == 0)
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "A teleporter NPC and target destination are required."
                );

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to execute teleport actions.");

            var command = $"map-teleport {request.NpcUid} {request.TargetId}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/set-return-point", async context =>
        {
            var request = context.ReadJson<MapSetReturnPointRequest>();
            if (request == null || request.NpcUid == 0)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid gate NPC UID is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to set a return point.");

            var command = $"map-set-return-point {request.NpcUid.ToString(CultureInfo.InvariantCulture)}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/stop", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to stop map movement.");

            var workerResponse = await context.Services.SendAsync(session.Id, "map-stop").ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapGet("/v1/profiles/{profile}/map/overview/{gx}/{gy}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (
                !byte.TryParse(context.RouteValue("gx"), out var groupX)
                || !byte.TryParse(context.RouteValue("gy"), out var groupY)
                || groupX > 15
                || groupY > 15
            )
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Map overview tile was not found.");

            var bytes = MapTileService.GetOverviewRgba(profile, groupX, groupY);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Bytes(
                    new byte[MapTileService.OverviewByteLength],
                    "application/octet-stream"
                );
            return ManagerApiResponses.Bytes(bytes, "application/octet-stream");
        });

        router.MapGet("/v1/profiles/{profile}/map/sector/{x}/{y}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (
                !byte.TryParse(context.RouteValue("x"), out var sectorX)
                || !byte.TryParse(context.RouteValue("y"), out var sectorY)
            )
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Map sector was not found.");

            var dungeonName = ReadQueryString(context.Request.Query, "dungeon");
            var floorName = ReadQueryString(context.Request.Query, "floor");
            var scale = 1;
            if (int.TryParse(ReadQueryString(context.Request.Query, "scale"), out var requestedScale))
                scale = Math.Clamp(requestedScale, 1, 4);
            var bytes = MapTileService.GetSectorWebP(profile, sectorX, sectorY, dungeonName, floorName, scale);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Bytes(MapTileService.EmptySectorWebP, "image/webp");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });

        router.MapGet("/v1/profiles/{profile}/map/npc-shop/{code}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var code = context.RouteValue("code");
            if (string.IsNullOrWhiteSpace(code))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An NPC code is required.");

            var response = ShopCatalogService.GetNpcShop(profile, code);
            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPost("/v1/profiles/{profile}/map/npc-open", async context =>
        {
            var request = context.ReadJson<MapNpcOpenRequest>();
            if (
                request == null
                || string.IsNullOrWhiteSpace(request.Code)
                || string.IsNullOrWhiteSpace(request.Service)
            )
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An NPC code and service are required.");

            var service = request.Service.Trim().ToLowerInvariant();
            if (service != "shop" && service != "storage" && service != "guild-storage" && service != "supplies")
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, $"Unknown NPC service '{service}'.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to interact with NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"map-npc-open {request.Code.Trim()} {service}")
                .ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/npc-buy", async context =>
        {
            var request = context.ReadJson<MapNpcBuyRequest>();
            if (
                request == null
                || string.IsNullOrWhiteSpace(request.Code)
                || request.Tab < 0
                || request.Tab > byte.MaxValue
                || request.Slot < 0
                || request.Slot > byte.MaxValue
                || request.Amount <= 0
                || request.Amount > ushort.MaxValue
            )
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "Valid NPC code, tab, slot, and amount are required."
                );

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to purchase items.");

            var command =
                $"map-npc-buy {request.Code.Trim()} {request.Tab.ToString(CultureInfo.InvariantCulture)} "
                + $"{request.Slot.ToString(CultureInfo.InvariantCulture)} {request.Amount.ToString(CultureInfo.InvariantCulture)}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapGet("/v1/profiles/{profile}/map/npc-supplies/{code}", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var code = context.RouteValue("code");
            if (string.IsNullOrWhiteSpace(code))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An NPC code is required.");

            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to interact with NPCs.");

            var workerResponse = await context
                .Services.SendAsync(session.Id, $"map-npc-supplies {code.Trim()}")
                .ConfigureAwait(false);
            if (!workerResponse.Success)
                return ManagerApiResponses.Error(
                    HttpStatusCode.Conflict,
                    workerResponse.Error ?? "The worker did not return supply rewards."
                );
            return ManagerApiResponses.Json(HttpStatusCode.OK, workerResponse.Data);
        });

        router.MapPost("/v1/profiles/{profile}/map/npc-supplies/claim", async context =>
        {
            var request = context.ReadJson<MapNpcSupplyClaimRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.Code) || request.RewardId == 0)
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "Valid NPC code and reward item ID are required."
                );

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to interact with NPCs.");

            var command =
                $"map-npc-supplies-claim {request.Code.Trim()} {request.RewardId.ToString(CultureInfo.InvariantCulture)}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapPost("/v1/profiles/{profile}/map/npc-storage", async context =>
        {
            var request = context.ReadJson<MapNpcStorageRequest>();
            if (
                request == null
                || string.IsNullOrWhiteSpace(request.Code)
                || string.IsNullOrWhiteSpace(request.Direction)
                || request.SourceSlot < 0
                || request.SourceSlot > byte.MaxValue
            )
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    "Valid NPC code, direction, and source slot are required."
                );

            var direction = request.Direction.Trim().ToLowerInvariant();
            if (direction != "withdraw" && direction != "deposit")
                return ManagerApiResponses.Error(
                    HttpStatusCode.BadRequest,
                    $"Unknown storage direction '{direction}'."
                );

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to use storage keepers.");

            var destination = request.DestinationSlot < 0 ? -1 : request.DestinationSlot;
            var command =
                $"map-npc-storage {request.Code.Trim()} {direction} "
                + $"{request.SourceSlot.ToString(CultureInfo.InvariantCulture)} "
                + $"{destination.ToString(CultureInfo.InvariantCulture)}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });
    }

    private static async Task<MapLocalPlayerResponse[]> BuildLocalPlayersAsync(
        ManagerRouteContext<SessionManager> context,
        string currentProfile,
        string currentSessionId,
        string currentServer,
        HashSet<string> partyMemberNames
    )
    {
        string currentClient;
        try
        {
            currentClient = ManagerProfileStore.GetProfileClientName(currentProfile);
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not resolve client for profile '{currentProfile}': {exception.Message}");
            return Array.Empty<MapLocalPlayerResponse>();
        }

        var sessions = new List<SessionResponse>();
        foreach (var session in context.Services.List())
        {
            if (
                !session.Running
                || session.Profile.Equals(currentProfile, StringComparison.OrdinalIgnoreCase)
                || string.Equals(session.Id, currentSessionId, StringComparison.Ordinal)
            )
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
                        if (
                            state == null
                            || !state.PlayerConnected
                            || string.IsNullOrWhiteSpace(state.Character)
                            || state.Region == 0
                            || !ServersMatch(currentServer, state.ServerName)
                        )
                            return null;

                        return new MapLocalPlayerResponse
                        {
                            Profile = session.Profile,
                            SessionId = session.Id,
                            Name = state.Character,
                            UniqueId = state.CharacterUniqueId,
                            Level = state.CharacterLevel,
                            Race = state.CharacterRace ?? string.Empty,
                            Portrait = state.CharacterPortrait,
                            ServerName = state.ServerName ?? string.Empty,
                            X = state.X,
                            Y = state.Y,
                            Z = state.Z,
                            Region = state.Region,
                            InParty = partyMemberNames.Contains(state.Character),
                            Details = state.PlayerDetails,
                        };
                    }
                    catch (Exception exception)
                    {
                        ManagerLog.Error(
                            $"Could not read local player state for session '{session.Id}': {exception.Message}"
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
            .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool ServersMatch(string first, string second)
    {
        var left = (first ?? string.Empty).Trim();
        var right = (second ?? string.Empty).Trim();
        if (left.Length == 0 && right.Length == 0)
            return true;
        if (left.Length == 0 || right.Length == 0)
            return false;
        return left.Equals(right, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadStateString(JsonElement? state, string propertyName)
    {
        if (
            !state.HasValue
            || state.Value.ValueKind != JsonValueKind.Object
            || !state.Value.TryGetProperty(propertyName, out var value)
            || value.ValueKind != JsonValueKind.String
        )
            return string.Empty;
        return value.GetString() ?? string.Empty;
    }

    private static HashSet<string> ReadPartyMemberNames(JsonElement? state)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (
            !state.HasValue
            || state.Value.ValueKind != JsonValueKind.Object
            || !state.Value.TryGetProperty("partyMembers", out var members)
            || members.ValueKind != JsonValueKind.Array
        )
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

    private static string ReadQueryString(string query, string name)
    {
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(name))
            return null;

        var value = query[0] == '?' ? query.Substring(1) : query;
        foreach (var pair in value.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator >= 0 ? pair.Substring(0, separator) : pair;
            if (!string.Equals(Uri.UnescapeDataString(key.Replace('+', ' ')), name, StringComparison.OrdinalIgnoreCase))
                continue;
            var raw = separator >= 0 ? pair.Substring(separator + 1) : string.Empty;
            return Uri.UnescapeDataString(raw.Replace('+', ' '));
        }
        return null;
    }

    private static SessionResponse FindSession(ManagerRouteContext<SessionManager> context, string profile)
    {
        return context
            .Services.List()
            .FirstOrDefault(item => item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }
}
