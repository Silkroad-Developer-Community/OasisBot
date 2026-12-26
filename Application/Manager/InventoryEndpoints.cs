using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace RSBot.Manager;

internal static class InventoryEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/inventory", async context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.GetInventoryConfig(profile);
            var session = FindSession(context, profile);
            var response = new InventoryViewResponse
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
                        .Services.SendAsync(session.Id, "inventory-state")
                        .ConfigureAwait(false);
                    if (workerResponse.Success)
                    {
                        response.State = workerResponse.Data;
                    }
                    else
                    {
                        response.StateError = workerResponse.Error ?? "The worker did not return inventory data.";
                    }
                }
                catch (Exception exception)
                {
                    response.StateError = exception.Message;
                }
            }

            return ManagerApiResponses.Json(HttpStatusCode.OK, response);
        });

        router.MapPut("/v1/profiles/{profile}/inventory", async context =>
        {
            var request = context.ReadJson<InventoryConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Inventory settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SaveInventoryConfig(profile, request);
            await ReloadPlayerConfigAsync(context, profile).ConfigureAwait(false);
            ManagerLog.Info($"Saved inventory settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });

        router.MapPost("/v1/profiles/{profile}/inventory/action", async context =>
        {
            var request = context.ReadJson<InventoryActionRequest>();
            if (request == null || string.IsNullOrWhiteSpace(request.Action))
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "An inventory action is required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            if (session == null)
                throw new InvalidOperationException("Start a worker to perform inventory actions.");

            var container = (request.Container ?? "inventory").Trim().ToLowerInvariant();
            var action = request.Action.Trim().ToLowerInvariant();
            string command;
            switch (action)
            {
                case "sort":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory actions are supported for this action."
                        );
                    command = "inventory-sort";
                    break;
                case "use":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory actions are supported for this action."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item slot is required.");
                    command = $"inventory-use {request.Slot}";
                    break;
                case "use-item":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory actions are supported for this action."
                        );
                    if (request.ItemId == 0)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item ID is required.");
                    command = $"inventory-use-item {request.ItemId}";
                    break;
                case "use-reverse-scroll":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory actions are supported for this action."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item slot is required.");
                    if (request.Mode is not (2 or 3 or 7))
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Reverse scroll mode must be 2 (recall point), 3 (last death point), or 7 (specified point)."
                        );
                    if (request.Mode == 7 && request.TeleportId <= 0)
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "A valid specified reverse scroll point ID is required."
                        );
                    command = $"inventory-use-reverse-scroll {request.Slot} {request.Mode} {request.TeleportId}";
                    break;
                case "sell":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory actions are supported for this action."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item slot is required.");
                    if (request.Amount <= 0 || request.Amount > ushort.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid sale amount is required.");
                    command = $"inventory-sell {request.Slot} {request.Amount}";
                    break;
                case "drop":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory actions are supported for this action."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item slot is required.");
                    command = $"inventory-drop {request.Slot}";
                    break;
                case "move":
                    if (!string.IsNullOrEmpty(container) && container != "inventory" && container != "equipped")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Only player inventory and equipped slots can be moved."
                        );
                    if (
                        request.Slot < 0
                        || request.Slot > byte.MaxValue
                        || request.DestinationSlot < 0
                        || request.DestinationSlot > byte.MaxValue
                    )
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Valid source and destination slots are required."
                        );
                    if (request.Amount < 0 || request.Amount > ushort.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item amount is required.");
                    command = $"inventory-move {request.Slot} {request.DestinationSlot} {request.Amount}";
                    break;
                case "equip":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Items must come from the player inventory."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item slot is required.");
                    command = $"inventory-equip {request.Slot}";
                    break;
                case "unequip":
                    if (!string.IsNullOrEmpty(container) && container != "equipped" && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Items must come from an equipment slot."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "A valid equipment slot is required."
                        );
                    command = $"inventory-unequip {request.Slot}";
                    break;
                case "move-to-pet":
                    if (!string.IsNullOrEmpty(container) && container != "inventory")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Items must come from the player inventory."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "A valid item slot is required.");
                    if (request.DestinationSlot < -1 || request.DestinationSlot > byte.MaxValue)
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "A valid ability pet storage slot is required."
                        );
                    command = $"inventory-pet-deposit {request.Slot} {request.DestinationSlot}";
                    break;
                case "move-from-pet":
                    if (!string.IsNullOrEmpty(container) && container != "ability-pet")
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "Items must come from ability pet storage."
                        );
                    if (request.Slot < 0 || request.Slot > byte.MaxValue)
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "A valid ability pet storage slot is required."
                        );
                    if (request.DestinationSlot < -1 || request.DestinationSlot > byte.MaxValue)
                        return ManagerApiResponses.Error(
                            HttpStatusCode.BadRequest,
                            "A valid inventory destination slot is required."
                        );
                    command = $"inventory-pet-withdraw {request.Slot} {request.DestinationSlot}";
                    break;
                default:
                    return ManagerApiResponses.Error(
                        HttpStatusCode.BadRequest,
                        $"Unknown inventory action '{action}'."
                    );
            }

            var workerResponse = await context.Services.SendAsync(session.Id, command).ConfigureAwait(false);
            return ManagerApiResponses.Worker(workerResponse);
        });

        router.MapGet("/v1/profiles/{profile}/inventory/icon/{itemId}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("itemId"), out var itemId) || itemId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Item icon was not found.");
            if (!ItemReferenceService.TryGetIconFile(profile, itemId, out var iconFile))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Item icon is unavailable.");

            var bytes = SkillIconService.GetIconWebPByPath(profile, iconFile);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Item icon is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });
    }

    internal static async Task ReloadPlayerConfigAsync(ManagerRouteContext<SessionManager> context, string profile)
    {
        var session = FindSession(context, profile);
        if (session == null)
            return;

        try
        {
            var reload = await context.Services.SendAsync(session.Id, "reload-player-config").ConfigureAwait(false);
            if (!reload.Success)
                ManagerLog.Error($"Could not reload profile config in worker: {reload.Error}");
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not reload profile config in worker: {exception.Message}");
        }
    }

    private static SessionResponse FindSession(ManagerRouteContext<SessionManager> context, string profile)
    {
        return context
            .Services.List()
            .FirstOrDefault(item => item.Running && item.Profile.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }
}
