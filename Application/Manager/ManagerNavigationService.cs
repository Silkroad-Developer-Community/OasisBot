using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Client;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.FileSystem;

namespace RSBot.Manager;

internal static class ManagerNavigationService
{
    private static readonly object ObstacleLock = new();
    private static readonly Dictionary<string, List<NavigationObstacle>> ObstaclesByInstall = new(
        StringComparer.OrdinalIgnoreCase
    );

    public static NavigationPathResponse CalculatePath(NavigationPathRequest request)
    {
        if (request?.Start == null || request.Target == null)
        {
            return new NavigationPathResponse
            {
                Success = false,
                Error = "Start and target positions are required.",
            };
        }

        if (!NavigationManager.LoadLinkageData())
        {
            if (!NavigationManager.FetchRemoteLinkageData().GetAwaiter().GetResult())
            {
                return new NavigationPathResponse
                {
                    Success = false,
                    Error = "Could not find or download navigation linkage data.",
                };
            }
        }

        var start = new Position(request.Start.X, request.Start.Y, request.Start.Region)
        {
            ZOffset = request.Start.Z,
        };
        var target = new Position(request.Target.X, request.Target.Y, request.Target.Region)
        {
            ZOffset = request.Target.Z,
        };
        var obstacles = GetObstacles(request.Profile);

        if (
            !NavigationManager.TryCalculatePathLocal(
                start,
                target,
                out var path,
                request.AllowTeleport,
                obstacles
            )
            || path == null
        )
        {
            return new NavigationPathResponse { Success = false, Error = "No path found." };
        }

        return new NavigationPathResponse
        {
            Success = true,
            Steps = path
                .Select(step => new NavigationPathStep
                {
                    NodeId = step.NodeId,
                    X = step.Position.X,
                    Y = step.Position.Y,
                    Z = step.Position.ZOffset,
                    Region = step.Position.Region.Id,
                    EdgeType = step.Edge?.Type ?? "walk",
                    Npc = step.Edge?.Npc,
                    Dest = step.Edge?.Dest,
                })
                .ToArray(),
        };
    }

    private static List<NavigationObstacle> GetObstacles(string requestedProfile)
    {
        if (string.IsNullOrWhiteSpace(requestedProfile))
            return new List<NavigationObstacle>();

        var source = ManagerProfileStore.GetSkillIconSource(requestedProfile);
        var stamp = ReferenceDataCache.GetMediaStamp(source.InstallPath) ?? string.Empty;
        var cacheKey = $"{source.InstallHash}|{stamp}";

        lock (ObstacleLock)
        {
            if (ObstaclesByInstall.TryGetValue(cacheKey, out var cached))
                return cached;

            var obstacles = LoadObstacles(source.InstallPath, source.Pk2Key);
            ObstaclesByInstall[cacheKey] = obstacles;
            return obstacles;
        }
    }

    private static List<NavigationObstacle> LoadObstacles(string installPath, string pk2Key)
    {
        var result = new List<NavigationObstacle>();
        try
        {
            var mediaPath = Path.Combine(installPath, "media.pk2");
            if (!File.Exists(mediaPath))
                return result;

            using var fileSystem = new PackFileSystem(mediaPath, pk2Key);

            var teleportBuildingIds = new HashSet<uint>();
            foreach (
                var line in ManagerReferenceService.ReadRecordLines(
                    fileSystem,
                    "TeleportData.txt",
                    false,
                    false
                )
            )
            {
                var parts = line.Split('\t');
                if (
                    parts.Length < 4
                    || parts[0] != "1"
                    || !uint.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var assocId)
                    || assocId == 0
                )
                    continue;

                teleportBuildingIds.Add(assocId);
            }

            if (teleportBuildingIds.Count == 0)
                return result;

            foreach (
                var line in ManagerReferenceService.ReadRecordLines(
                    fileSystem,
                    "TeleportBuilding.txt",
                    false,
                    false
                )
            )
            {
                var parts = line.Split('\t');
                if (
                    parts.Length < 46
                    || parts[0] != "1"
                    || !uint.TryParse(
                        parts[1],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var buildingId
                    )
                    || !teleportBuildingIds.Contains(buildingId)
                    || parts[2].IndexOf("GATE", StringComparison.OrdinalIgnoreCase) < 0
                    || !float.TryParse(
                        parts[43],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var x
                    )
                    || !float.TryParse(
                        parts[45],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var y
                    )
                )
                    continue;

                ushort region;
                if (!ushort.TryParse(parts[41], out region))
                {
                    if (!short.TryParse(parts[41], out var signedRegion))
                        continue;
                    region = unchecked((ushort)signedRegion);
                }

                if ((region & 0x8000) != 0)
                    continue;

                var sectorX = region & 0xFF;
                var sectorY = (region >> 8) & 0xFF;
                result.Add(
                    new NavigationObstacle
                    {
                        X = (sectorX - 135) * 192f + x / 10f,
                        Y = (sectorY - 92) * 192f + y / 10f,
                        Radius = 11f,
                    }
                );
            }

            if (result.Count > 0)
                ManagerLog.Info($"[Navigation] Loaded {result.Count} gate obstacle(s) for node filtering.");
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not load navigation obstacles from '{installPath}': {exception.Message}");
        }

        return result;
    }
}
