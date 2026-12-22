using System;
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

internal sealed class MapNavmeshRequest
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Radius { get; set; } = 120;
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
                        response.State = workerResponse.Data;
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

        router.MapGet("/v1/profiles/{profile}/map/static-points", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var json = ManagerReferenceService.GetMapStaticPointsJson(profile);
            return ManagerApiResponses.Bytes(
                System.Text.Encoding.UTF8.GetBytes(json),
                "application/json; charset=utf-8"
            );
        });

        router.MapPost("/v1/profiles/{profile}/map/navmesh", async context =>
        {
            var request = context.ReadJson<MapNavmeshRequest>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Navmesh details are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to inspect the navmesh.");

            var radius = Math.Clamp(request.Radius <= 0 ? 120f : request.Radius, 20f, 500f);
            var command =
                "map-navmesh "
                + $"{request.X.ToString("R", CultureInfo.InvariantCulture)} "
                + $"{request.Y.ToString("R", CultureInfo.InvariantCulture)} "
                + $"{radius.ToString("R", CultureInfo.InvariantCulture)}";
            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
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

        router.MapPost("/v1/profiles/{profile}/map/stop", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to stop map movement.");

            var workerResponse = await context.Services.SendAsync(session.Id, "map-stop").ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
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
            var bytes = MapTileService.GetSectorPng(profile, sectorX, sectorY, dungeonName, floorName);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Map sector is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/png");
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
            if (service != "shop" && service != "storage" && service != "guild-storage")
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
