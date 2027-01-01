using System;
using System.Linq;
using System.Net;

namespace RSBot.Manager;

internal static class ItemsEndpoints
{
    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/v1/profiles/{profile}/items", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var session = FindSession(context, profile);
            return ManagerApiResponses.Json(
                HttpStatusCode.OK,
                new ItemsViewResponse
                {
                    Profile = profile,
                    Config = ManagerProfileStore.GetItemsConfig(profile),
                    SessionRunning = session != null,
                }
            );
        });

        router.MapPut("/v1/profiles/{profile}/items", async context =>
        {
            var request = context.ReadJson<ItemsConfigResponse>();
            if (request == null)
                return ManagerApiResponses.Error(HttpStatusCode.BadRequest, "Items settings are required.");

            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var config = ManagerProfileStore.SaveItemsConfig(profile, request);
            await InventoryEndpoints.ReloadPlayerConfigAsync(context, profile).ConfigureAwait(false);
            ManagerLog.Info($"Saved items settings for profile '{profile}'.");
            return ManagerApiResponses.Json(HttpStatusCode.OK, config);
        });

        router.MapPost("/v1/profiles/{profile}/items/search", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var request = context.ReadJson<ItemSearchRequest>() ?? new ItemSearchRequest();
            var config = ManagerProfileStore.GetItemsConfig(profile);
            var result = ItemReferenceService.Search(profile, request, config);
            return ManagerApiResponses.Json(HttpStatusCode.OK, result);
        });

        router.MapGet("/v1/profiles/{profile}/items/shop-catalog", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            return ManagerApiResponses.Json(HttpStatusCode.OK, ShopCatalogService.GetCatalog(profile));
        });

        router.MapGet("/v1/profiles/{profile}/items/currency-icon/{paymentType}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!int.TryParse(context.RouteValue("paymentType"), out var paymentType))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Currency icon was not found.");

            var iconFile = ShopCatalogService.GetCurrencyIconFile(paymentType);
            if (string.IsNullOrWhiteSpace(iconFile))
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Currency icon was not found.");

            var bytes = SkillIconService.GetIconWebPByPath(profile, iconFile);
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Currency icon is unavailable.");

            return ManagerApiResponses.Bytes(bytes, "image/webp");
        });

        router.MapGet("/v1/profiles/{profile}/items/info/{itemId}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("itemId"), out var itemId) || itemId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Item info was not found.");

            var info = ItemReferenceService.GetItemInfo(profile, itemId);
            if (!info.Available)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, info.Error ?? "Item info was not found.");

            return ManagerApiResponses.Json(HttpStatusCode.OK, info);
        });

        router.MapPost("/v1/profiles/{profile}/items/info/{itemId}", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            if (!uint.TryParse(context.RouteValue("itemId"), out var itemId) || itemId == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Item info was not found.");

            var request = context.ReadJson<ItemInfoInstanceRequest>();
            var info = ItemReferenceService.GetItemInfo(profile, itemId, request);
            if (!info.Available)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, info.Error ?? "Item info was not found.");

            return ManagerApiResponses.Json(HttpStatusCode.OK, info);
        });

        router.MapGet("/v1/profiles/{profile}/items/rare-edge", context =>
        {
            var profile = ManagerProfileStore.ResolveExistingProfile(context.RouteValue("profile"));
            var bytes = SkillIconService.GetIconWebPByPath(profile, "icon\\item\\etc\\icon_edge_rare.ddj");
            if (bytes == null || bytes.Length == 0)
                return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Rare edge texture is unavailable.");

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
