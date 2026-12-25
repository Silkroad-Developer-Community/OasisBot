using System;
using System.IO;
using System.Linq;
using System.Net;

namespace RSBot.Manager;

internal static class DashboardEndpoints
{
    private const string ContentRootFolder = "wwwroot";

    public static void Map(ManagerRouter<SessionManager> router)
    {
        router.MapGet("/", _ => ServeFile("index.html", "text/html; charset=utf-8"));
        router.MapGet("/favicon.ico", _ => ServeBinaryFile("favicon.ico", "image/x-icon"));

        router.MapGet("/assets/{file}", context => ServeAsset(context.RouteValue("file")));
        router.MapGet("/assets/{folder}/{file}", context =>
            ServeAsset(context.RouteValue("folder"), context.RouteValue("file"))
        );
        router.MapGet("/assets/{section}/{folder}/{file}", context =>
            ServeAsset(context.RouteValue("section"), context.RouteValue("folder"), context.RouteValue("file"))
        );
        router.MapGet("/assets/{section}/{folder}/{subfolder}/{file}", context =>
            ServeAsset(
                context.RouteValue("section"),
                context.RouteValue("folder"),
                context.RouteValue("subfolder"),
                context.RouteValue("file")
            )
        );
    }

    private static ManagerApiResponse ServeAsset(params string[] segments)
    {
        if (
            segments.Length == 0
            || segments.Any(segment =>
                string.IsNullOrWhiteSpace(segment)
                || !string.Equals(segment, Path.GetFileName(segment), StringComparison.Ordinal)
            )
        )
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Asset was not found.");

        var file = segments[^1];
        var contentType = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".html" => "text/html; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => null,
        };
        if (contentType == null)
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Asset was not found.");

        return ServeFile(Path.Combine(new[] { "assets" }.Concat(segments).ToArray()), contentType);
    }

    private static ManagerApiResponse ServeFile(string relativePath, string contentType)
    {
        var path = Path.Combine(AppContext.BaseDirectory, ContentRootFolder, relativePath);
        if (!File.Exists(path))
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Dashboard resource was not found.");

        return ManagerApiResponses.Text(File.ReadAllText(path), contentType);
    }

    private static ManagerApiResponse ServeBinaryFile(string relativePath, string contentType)
    {
        var path = Path.Combine(AppContext.BaseDirectory, ContentRootFolder, relativePath);
        if (!File.Exists(path))
            return ManagerApiResponses.Error(HttpStatusCode.NotFound, "Dashboard resource was not found.");

        return ManagerApiResponses.Bytes(File.ReadAllBytes(path), contentType);
    }
}
