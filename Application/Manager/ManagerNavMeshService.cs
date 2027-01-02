using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RSBot.Core.Objects;
using RSBot.FileSystem;
using RSBot.NavMeshApi;
using RSBot.NavMeshApi.Dungeon;
using RSBot.NavMeshApi.Edges;
using RSBot.NavMeshApi.Mathematics;
using RSBot.NavMeshApi.Object;
using RSBot.NavMeshApi.Terrain;

namespace RSBot.Manager;

internal sealed class NavMeshGeometryResponse
{
    public List<NavMeshObjectGeometry> Objects { get; set; } = new();
    public List<float[]> Edges { get; set; } = new();
}

internal sealed class NavMeshObjectGeometry
{
    public uint Id { get; set; }
    public List<float> Triangles { get; set; } = new();
}

internal sealed class MapDungeonLayer
{
    public string DungeonName { get; set; }
    public string FloorName { get; set; }
    public string Label { get; set; }
    public ushort Region { get; set; }
    public float MinX { get; set; }
    public float MinY { get; set; }
    public float MaxX { get; set; }
    public float MaxY { get; set; }
}

internal sealed class NavMeshGenerationStatus
{
    public bool Running { get; set; }
    public bool Finished { get; set; }
    public string Error { get; set; }
    public int Processed { get; set; }
    public int Total { get; set; }
    public string Current { get; set; }
}

internal sealed class MapNavPathPoint
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public ushort Region { get; set; }
}

internal sealed class MapNavPathStep
{
    public string Type { get; set; } = "walk";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public ushort Region { get; set; }
    public string Npc { get; set; }
    public uint Dest { get; set; }
    public float? SourceX { get; set; }
    public float? SourceY { get; set; }
    public float? SourceZ { get; set; }
    public ushort? SourceRegion { get; set; }
}

internal sealed class MapNavPathResult
{
    public MapNavPathPoint[] Points { get; set; } = Array.Empty<MapNavPathPoint>();
    public MapNavPathStep[] Steps { get; set; } = Array.Empty<MapNavPathStep>();
    public string[] Commands { get; set; } = Array.Empty<string>();
    public float Distance { get; set; }
}

internal static class ManagerNavMeshService
{
    private const int MaxMemoryCacheEntries = 32;
    private static readonly object SyncRoot = new();
    private static readonly object GenerationStatusLock = new();
    private static NavMeshGenerationStatus _generationStatus = new();
    private static readonly Dictionary<string, NavMeshGeometryResponse> MemoryCache = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly Queue<string> MemoryOrder = new();
    private static PackFileSystem _dataFileSystem;
    private static string _activeInstallKey;

    public static bool IsNavMeshEnabledForProfile(string profile) =>
        ManagerProfileStore.IsNavMeshEnabledForProfile(profile);

    public static NavMeshGeometryResponse GetGeometry(string profile, MapNavmeshRequest request)
    {
        if (request == null)
            throw new ArgumentException("Navmesh details are required.");
        if (!IsNavMeshEnabledForProfile(profile))
            return new NavMeshGeometryResponse();

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var dataPath = Path.Combine(source.InstallPath, "data.pk2");
        if (!File.Exists(dataPath))
            throw new InvalidOperationException($"data.pk2 was not found for client install '{source.InstallPath}'.");

        var radius = Math.Clamp(request.Radius <= 0 ? 120f : request.Radius, 20f, 1400f);
        var minX = request.X - radius;
        var minY = request.Y - radius;
        var maxX = request.X + radius;
        var maxY = request.Y + radius;
        var cacheDirectory = Path.Combine(NavMeshCachePaths.GetCacheRoot(dataPath), "display");
        var result = new NavMeshGeometryResponse();
        var seenObjectIds = new HashSet<uint>();
        var seenEdges = new HashSet<(float X1, float Y1, float X2, float Y2, int Kind)>();

        lock (SyncRoot)
        {
            if (request.IsDungeon && request.Region != 0)
            {
                EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
                var region = new RID(request.Region);
                var floorIndex = ResolveDungeonFloorIndex(region, request.FloorName);
                var geometry = GetOrBuildGeometry(cacheDirectory, $"dungeon_{request.Region}_{floorIndex}", () =>
                    BuildDungeonFloorGeometry(region, floorIndex)
                );
                MergeFiltered(geometry, result, seenObjectIds, seenEdges, minX, minY, maxX, maxY);
            }
            else
            {
                var minSectorX = Math.Max(0, (int)MathF.Floor((request.X - radius) / 192f) + 135);
                var maxSectorX = Math.Min(255, (int)MathF.Ceiling((request.X + radius) / 192f) + 135);
                var minSectorY = Math.Max(0, (int)MathF.Floor((request.Y - radius) / 192f) + 92);
                var maxSectorY = Math.Min(127, (int)MathF.Ceiling((request.Y + radius) / 192f) + 92);

                for (var sectorY = minSectorY; sectorY <= maxSectorY; sectorY++)
                {
                    for (var sectorX = minSectorX; sectorX <= maxSectorX; sectorX++)
                    {
                        var sector = new RID((byte)sectorX, (byte)sectorY);
                        var geometry = GetOrBuildGeometry(cacheDirectory, $"terrain_{sectorX}_{sectorY}", () =>
                        {
                            EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
                            return BuildTerrainSectorGeometry(sector);
                        });
                        MergeFiltered(geometry, result, seenObjectIds, seenEdges, minX, minY, maxX, maxY);
                    }
                }
            }
            NavMeshManager.InvalidateCaches();
        }

        return result;
    }

    public static bool TryFindPath(
        string profile,
        float startX,
        float startY,
        ushort startRegion,
        float endX,
        float endY,
        ushort endRegion,
        out MapNavPathResult result
    )
    {
        result = null;
        if (!IsNavMeshEnabledForProfile(profile))
            return false;

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var dataPath = Path.Combine(source.InstallPath, "data.pk2");
        if (!File.Exists(dataPath))
            throw new InvalidOperationException($"data.pk2 was not found for client install '{source.InstallPath}'.");

        lock (SyncRoot)
        {
            EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
            try
            {
                var startPosition = new Position(startX, startY, startRegion);
                var endPosition = new Position(endX, endY, endRegion);
                if (
                    !NavigationRoutePlanner.TryBuildRoute(
                        startPosition,
                        endPosition,
                        out var route,
                        allowTeleport: true
                    )
                )
                    return false;

                var points = new MapNavPathPoint[route.Points.Count];
                for (var i = 0; i < route.Points.Count; i++)
                {
                    var position = route.Points[i];
                    points[i] = new MapNavPathPoint
                    {
                        X = position.X,
                        Y = position.Y,
                        Z = position.ZOffset,
                        Region = position.Region.Id,
                    };
                }

                var steps = new MapNavPathStep[route.Steps.Count];
                for (var i = 0; i < route.Steps.Count; i++)
                {
                    var step = route.Steps[i];
                    steps[i] = new MapNavPathStep
                    {
                        Type = step.Type,
                        X = step.Position.X,
                        Y = step.Position.Y,
                        Z = step.Position.ZOffset,
                        Region = step.Position.Region.Id,
                        Npc = string.IsNullOrEmpty(step.Npc) ? null : step.Npc,
                        Dest = step.Dest,
                        SourceX = step.Source?.X,
                        SourceY = step.Source?.Y,
                        SourceZ = step.Source?.ZOffset,
                        SourceRegion = step.Source?.Region.Id,
                    };
                }

                result = new MapNavPathResult
                {
                    Points = points,
                    Steps = steps,
                    Commands = BuildRouteCommands(route, startPosition, endPosition).ToArray(),
                    Distance = route.Distance,
                };
                return true;
            }
            finally
            {
                if (
                    NavMeshManager.CachedTerrainCount > 16
                    || NavMeshManager.CachedDungeonCount > 8
                    || NavMeshManager.CachedObjectCount > 256
                )
                    NavMeshManager.InvalidateCaches();
            }
        }
    }

    private static List<string> BuildRouteCommands(NavigationRouteResult route, Position start, Position target)
    {
        var commands = new List<string>();
        var lastPosition = start;
        foreach (var step in route.Steps)
        {
            if (step?.Position == null)
                continue;

            if (string.Equals(step.Type, "teleport", StringComparison.OrdinalIgnoreCase))
            {
                if (step.Dest > 0 && !string.IsNullOrWhiteSpace(step.Npc))
                {
                    commands.Add($"teleport {step.Npc} {step.Dest}");
                    lastPosition = step.Position;
                }
                continue;
            }

            AddMoveCommands(commands, lastPosition, step.Position);
            lastPosition = step.Position;
        }
        AddMoveCommands(commands, lastPosition, target);
        return commands;
    }

    private static void AddMoveCommands(List<string> commands, Position start, Position end)
    {
        var distance = start.DistanceTo(end);
        if (distance < 1)
            return;

        if (distance <= 50)
        {
            commands.Add($"move {end.XOffset} {end.YOffset} {end.ZOffset} {end.Region.X} {end.Region.Y}");
            return;
        }

        var segments = (int)Math.Ceiling(distance / 50.0);
        for (var i = 1; i <= segments; i++)
        {
            var t = (float)i / segments;
            var x = start.X + (end.X - start.X) * t;
            var y = start.Y + (end.Y - start.Y) * t;
            var z = start.ZOffset + (end.ZOffset - start.ZOffset) * t;

            var currentRegion = t < 0.5 ? start.Region : end.Region;
            var interpolatedPos = new Position(x, y, currentRegion) { ZOffset = z };
            commands.Add(
                $"move {interpolatedPos.XOffset} {interpolatedPos.YOffset} {interpolatedPos.ZOffset} {interpolatedPos.Region.X} {interpolatedPos.Region.Y}"
            );
        }
    }

    private static void EnsureNavMeshManager(string installHash, string installPath, string pk2Key, string dataPath)
    {
        var key = $"{installHash}|{dataPath}";
        if (_dataFileSystem != null && string.Equals(_activeInstallKey, key, StringComparison.Ordinal))
            return;

        NavMeshManager.InvalidateCaches();
        _dataFileSystem?.Dispose();
        _dataFileSystem = null;
        _activeInstallKey = null;

        try
        {
            _dataFileSystem = new PackFileSystem(dataPath, pk2Key);
            NavMeshManager.Initialize(_dataFileSystem);
            _activeInstallKey = key;
        }
        catch
        {
            _dataFileSystem?.Dispose();
            _dataFileSystem = null;
            throw;
        }
    }

    private static int ResolveDungeonFloorIndex(RID region, string floorName)
    {
        if (string.IsNullOrWhiteSpace(floorName))
            return 0;
        if (!NavMeshManager.TryGetNavMeshDungeon(region, out var dungeon))
            return 0;

        foreach (var entry in dungeon.FloorStringIDs)
        {
            if (string.Equals(entry.Value, floorName, StringComparison.OrdinalIgnoreCase))
                return entry.Key;
        }
        return 0;
    }

    private static NavMeshGeometryResponse BuildTerrainSectorGeometry(RID region)
    {
        var geometry = new NavMeshGeometryResponse();
        if (!NavMeshManager.TryGetNavMeshTerrain(region, out var terrain))
            return geometry;

        var originX = (region.X - 135) * 192f;
        var originY = (region.Z - 92) * 192f;
        var drawnUids = new HashSet<uint>();

        foreach (var edge in terrain.GlobalEdges)
            AddEdge(edge.Line.Min, edge.Line.Max, edge.Flag, originX, originY, geometry.Edges, null);
        foreach (var edge in terrain.InternalEdges)
            AddEdge(edge.Line.Min, edge.Line.Max, edge.Flag, originX, originY, geometry.Edges, null);

        foreach (var instance in terrain.Instances)
        {
            if (instance.NavMeshObj == null)
                continue;

            var uid = unchecked((uint)instance.WorldUID);
            if (!drawnUids.Add(uid))
                continue;

            CollectObject(
                instance.NavMeshObj,
                uid,
                instance.LocalToWorld,
                originX,
                originY,
                geometry.Objects,
                geometry.Edges
            );
        }

        return geometry;
    }

    private static NavMeshGeometryResponse BuildDungeonFloorGeometry(RID region, int floorIndex)
    {
        var geometry = new NavMeshGeometryResponse();
        if (!NavMeshManager.TryGetNavMeshDungeon(region, out var dungeon))
            return geometry;

        foreach (var block in dungeon.Blocks)
        {
            if (block.FloorIndex != floorIndex || block.NavMeshObj == null)
                continue;

            CollectObject(
                block.NavMeshObj,
                unchecked((uint)block.ID),
                block.LocalToWorld,
                0f,
                0f,
                geometry.Objects,
                geometry.Edges
            );
        }

        return geometry;
    }

    private static void CollectObject(
        NavMeshObj navMeshObj,
        uint colorId,
        Matrix4x4 localToWorld,
        float originX,
        float originY,
        List<NavMeshObjectGeometry> objects,
        List<float[]> edges
    )
    {
        var triangles = new List<float>();
        foreach (var cell in navMeshObj.Cells)
        {
            var p0 = TransformPoint(cell.Triangle.P1, localToWorld, originX, originY);
            var p1 = TransformPoint(cell.Triangle.P2, localToWorld, originX, originY);
            var p2 = TransformPoint(cell.Triangle.P3, localToWorld, originX, originY);
            triangles.Add(p0.X);
            triangles.Add(p0.Y);
            triangles.Add(p1.X);
            triangles.Add(p1.Y);
            triangles.Add(p2.X);
            triangles.Add(p2.Y);
        }

        if (triangles.Count > 0)
            objects.Add(new NavMeshObjectGeometry { Id = colorId, Triangles = triangles });

        foreach (var edge in navMeshObj.GlobalEdges)
            AddEdge(edge.Line.Min, edge.Line.Max, edge.Flag, originX, originY, edges, localToWorld);
        foreach (var edge in navMeshObj.InternalEdges)
            AddEdge(edge.Line.Min, edge.Line.Max, edge.Flag, originX, originY, edges, localToWorld);
    }

    private static void AddEdge(
        Vector3 p0,
        Vector3 p1,
        NavMeshEdgeFlag flag,
        float originX,
        float originY,
        List<float[]> edges,
        Matrix4x4? localToWorld
    )
    {
        var a = TransformPoint(p0, localToWorld, originX, originY);
        var b = TransformPoint(p1, localToWorld, originX, originY);
        var kind =
            (flag & NavMeshEdgeFlag.Blocked) != 0 ? 1
            : (flag & NavMeshEdgeFlag.Railing) != 0 ? 2
            : 0;
        edges.Add(new[] { a.X, a.Y, b.X, b.Y, kind });
    }

    private static Vector2 TransformPoint(Vector3 point, Matrix4x4? localToWorld, float originX, float originY)
    {
        var transformed = localToWorld.HasValue ? Vector3.Transform(point, localToWorld.Value) : point;
        return new Vector2(originX + transformed.X / 10f, originY + transformed.Z / 10f);
    }

    private static void MergeFiltered(
        NavMeshGeometryResponse source,
        NavMeshGeometryResponse target,
        HashSet<uint> seenObjectIds,
        HashSet<(float X1, float Y1, float X2, float Y2, int Kind)> seenEdges,
        float minX,
        float minY,
        float maxX,
        float maxY
    )
    {
        foreach (var obj in source.Objects)
        {
            if (!seenObjectIds.Add(obj.Id))
                continue;

            var triangles = new List<float>();
            for (var index = 0; index + 5 < obj.Triangles.Count; index += 6)
            {
                var x0 = obj.Triangles[index];
                var y0 = obj.Triangles[index + 1];
                var x1 = obj.Triangles[index + 2];
                var y1 = obj.Triangles[index + 3];
                var x2 = obj.Triangles[index + 4];
                var y2 = obj.Triangles[index + 5];
                if (
                    MathF.Max(x0, MathF.Max(x1, x2)) < minX
                    || MathF.Min(x0, MathF.Min(x1, x2)) > maxX
                    || MathF.Max(y0, MathF.Max(y1, y2)) < minY
                    || MathF.Min(y0, MathF.Min(y1, y2)) > maxY
                )
                    continue;
                triangles.Add(x0);
                triangles.Add(y0);
                triangles.Add(x1);
                triangles.Add(y1);
                triangles.Add(x2);
                triangles.Add(y2);
            }
            if (triangles.Count > 0)
                target.Objects.Add(new NavMeshObjectGeometry { Id = obj.Id, Triangles = triangles });
        }

        foreach (var edge in source.Edges)
        {
            if (edge.Length < 5)
                continue;
            var x1 = edge[0];
            var y1 = edge[1];
            var x2 = edge[2];
            var y2 = edge[3];
            if (
                MathF.Max(x1, x2) < minX
                || MathF.Min(x1, x2) > maxX
                || MathF.Max(y1, y2) < minY
                || MathF.Min(y1, y2) > maxY
            )
                continue;
            var keyX1 = MathF.Round(x1, 3);
            var keyY1 = MathF.Round(y1, 3);
            var keyX2 = MathF.Round(x2, 3);
            var keyY2 = MathF.Round(y2, 3);
            if (keyX1 > keyX2 || (keyX1 == keyX2 && keyY1 > keyY2))
            {
                (keyX1, keyX2) = (keyX2, keyX1);
                (keyY1, keyY2) = (keyY2, keyY1);
            }
            if (!seenEdges.Add((keyX1, keyY1, keyX2, keyY2, (int)edge[4])))
                continue;
            target.Edges.Add(edge);
        }
    }

    private static NavMeshGeometryResponse GetOrBuildGeometry(
        string cacheDirectory,
        string key,
        Func<NavMeshGeometryResponse> build
    )
    {
        var memoryKey = $"{cacheDirectory}|{key}";
        if (MemoryCache.TryGetValue(memoryKey, out var cached))
            return cached;

        var path = Path.Combine(cacheDirectory, key + ".json");
        if (File.Exists(path))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<NavMeshGeometryResponse>(
                    File.ReadAllBytes(path),
                    ManagerProtocol.JsonOptions
                );
                if (loaded != null)
                {
                    AddToMemory(memoryKey, loaded);
                    return loaded;
                }
            }
            catch (Exception exception)
            {
                ManagerLog.Error($"Could not read cached navmesh '{path}': {exception.Message}");
            }
        }

        var geometry = build();
        AddToMemory(memoryKey, geometry);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(
                temporaryPath,
                JsonSerializer.SerializeToUtf8Bytes(geometry, ManagerProtocol.JsonOptions)
            );
            File.Move(temporaryPath, path, true);
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not cache navmesh '{path}': {exception.Message}");
        }
        return geometry;
    }

    private static void AddToMemory(string key, NavMeshGeometryResponse geometry)
    {
        if (MemoryCache.ContainsKey(key))
            return;
        MemoryCache[key] = geometry;
        MemoryOrder.Enqueue(key);
        while (MemoryCache.Count > MaxMemoryCacheEntries && MemoryOrder.Count > 0)
        {
            var oldest = MemoryOrder.Dequeue();
            MemoryCache.Remove(oldest);
        }
    }

    public static void EnsureNavigationCache(
        string profile,
        string kind,
        ushort region,
        int objectIndex,
        string objectPath
    )
    {
        if (!IsNavMeshEnabledForProfile(profile))
            return;

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var dataPath = Path.Combine(source.InstallPath, "data.pk2");
        if (!File.Exists(dataPath))
            throw new InvalidOperationException($"data.pk2 was not found for client install '{source.InstallPath}'.");

        lock (SyncRoot)
        {
            EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
            switch ((kind ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "terrain":
                    NavMeshManager.EnsureTerrainCached(new RID(region));
                    break;
                case "dungeon":
                    NavMeshManager.EnsureDungeonCached(new RID(region));
                    break;
                case "objectindex":
                    NavMeshManager.EnsureObjectIndexCached(objectIndex);
                    break;
                case "objectpath":
                    NavMeshManager.EnsureObjectPathCached(objectPath);
                    break;
                default:
                    throw new ArgumentException($"Unknown navmesh cache kind '{kind}'.");
            }
            NavMeshManager.InvalidateCaches();
        }
    }

    public static List<MapDungeonLayer> GetDungeonLayers(string profile)
    {
        var result = new List<MapDungeonLayer>();
        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var dataPath = Path.Combine(source.InstallPath, "data.pk2");
        if (!File.Exists(dataPath))
            return result;

        lock (SyncRoot)
        {
            EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
            if (!NavMeshManager.TryReadDataTextFile("regioninfo.txt", out var regionInfoText))
                return result;
            var dungeonNames = ParseDungeonNames(regionInfoText);
            var mediaPath = Path.Combine(source.InstallPath, "media.pk2");
            PackFileSystem mediaFileSystem = null;
            try
            {
                var folderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (File.Exists(mediaPath))
                {
                    mediaFileSystem = new PackFileSystem(mediaPath, source.Pk2Key);
                    if (mediaFileSystem.FolderExists("minimap_d"))
                    {
                        foreach (var folder in mediaFileSystem.GetFolders("minimap_d"))
                            folderNames[folder.Name] = folder.Name;
                    }
                }

                foreach (var entry in NavMeshManager.DungeonInfo.Dungeons)
                {
                    if (
                        !dungeonNames.TryGetValue((ushort)entry.Key, out var dungeonName)
                        || string.IsNullOrWhiteSpace(dungeonName)
                    )
                        continue;
                    if (mediaFileSystem != null)
                    {
                        if (!folderNames.TryGetValue(dungeonName, out var canonicalName))
                            continue;
                        dungeonName = canonicalName;
                    }
                    if (
                        !NavMeshManager.TryReadDungeonMetadata(entry.Key, out var bbox, out var floorLabels)
                        || floorLabels == null
                        || floorLabels.Count == 0
                    )
                        continue;

                    foreach (var floor in floorLabels)
                    {
                        if (string.IsNullOrWhiteSpace(floor.Value))
                            continue;
                        result.Add(
                            new MapDungeonLayer
                            {
                                DungeonName = dungeonName,
                                FloorName = floor.Value,
                                Region = (ushort)entry.Key,
                                MinX = bbox.Min.X / 10f,
                                MinY = bbox.Min.Z / 10f,
                                MaxX = bbox.Max.X / 10f,
                                MaxY = bbox.Max.Z / 10f,
                            }
                        );
                    }
                }
            }
            finally
            {
                mediaFileSystem?.Dispose();
                NavMeshManager.InvalidateCaches();
            }
        }

        var duplicateLabels = result
            .GroupBy(layer => $"{layer.DungeonName}|{layer.FloorName}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var layer in result)
        {
            var key = $"{layer.DungeonName}|{layer.FloorName}";
            layer.Label =
                duplicateLabels.TryGetValue(key, out var count) && count > 1
                    ? $"{layer.FloorName} · {layer.Region}"
                    : layer.FloorName;
        }
        return result
            .OrderBy(layer => layer.DungeonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(layer => layer.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<ushort, string> ParseDungeonNames(string text)
    {
        var result = new Dictionary<ushort, string>();
        var lines = (text ?? string.Empty).Split('\n');
        string currentLegacyDungeon = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                continue;
            var fields = line.Split('\t');
            if (line.StartsWith("#", StringComparison.Ordinal))
            {
                if (
                    fields.Length >= 5
                    && byte.TryParse(fields[2].Trim(), out var inlineX)
                    && byte.TryParse(fields[3].Trim(), out var inlineY)
                )
                {
                    var name = CleanRegionName(fields[4]);
                    if (!string.IsNullOrWhiteSpace(name))
                        result[(ushort)(inlineX | (inlineY << 8))] = name;
                    currentLegacyDungeon = null;
                }
                else
                {
                    currentLegacyDungeon = fields.Length >= 3 ? CleanRegionName(fields[2]) : null;
                }
                continue;
            }
            if (
                !string.IsNullOrWhiteSpace(currentLegacyDungeon)
                && fields.Length >= 2
                && byte.TryParse(fields[0].Trim(), out var x)
                && byte.TryParse(fields[1].Trim(), out var y)
            )
                result[(ushort)(x | (y << 8))] = currentLegacyDungeon;
        }
        return result;
    }

    private static string CleanRegionName(string value)
    {
        return (value ?? string.Empty).Trim().Trim('"');
    }

    public static NavMeshGenerationStatus GetGenerationStatus()
    {
        lock (GenerationStatusLock)
        {
            return new NavMeshGenerationStatus
            {
                Running = _generationStatus.Running,
                Finished = _generationStatus.Finished,
                Error = _generationStatus.Error,
                Processed = _generationStatus.Processed,
                Total = _generationStatus.Total,
                Current = _generationStatus.Current,
            };
        }
    }

    public static NavMeshGenerationStatus StartGeneration(string profile)
    {
        if (!IsNavMeshEnabledForProfile(profile))
        {
            return new NavMeshGenerationStatus
            {
                Running = false,
                Finished = true,
                Error = "NavMesh generation is disabled for this client.",
            };
        }

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var dataPath = Path.Combine(source.InstallPath, "data.pk2");
        if (!File.Exists(dataPath))
            throw new InvalidOperationException($"data.pk2 was not found for client install '{source.InstallPath}'.");

        lock (GenerationStatusLock)
        {
            if (_generationStatus.Running)
                return GetGenerationStatus();
            _generationStatus = new NavMeshGenerationStatus
            {
                Running = true,
                Finished = false,
                Current = "Preparing...",
            };
        }

        Task.Run(() => RunGeneration(profile));
        return GetGenerationStatus();
    }

    private static void RunGeneration(string profile)
    {
        try
        {
            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var dataPath = Path.Combine(source.InstallPath, "data.pk2");
            var terrainRegions = new List<RID>();
            var dungeonRegions = new List<RID>();

            lock (SyncRoot)
            {
                EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
                var mapWidth = Math.Max(0, (int)NavMeshManager.RegionManager.MapWidth);
                var mapLength = Math.Max(0, (int)NavMeshManager.RegionManager.MapLength);
                for (var sectorY = 0; sectorY < mapLength; sectorY++)
                {
                    for (var sectorX = 0; sectorX < mapWidth; sectorX++)
                    {
                        var region = new RID((byte)sectorX, (byte)sectorY);
                        if (NavMeshManager.RegionManager.IsEnabled(region))
                            terrainRegions.Add(region);
                    }
                }
                foreach (var entry in NavMeshManager.DungeonInfo.Dungeons)
                    dungeonRegions.Add(entry.Key);
            }

            var total = terrainRegions.Count + dungeonRegions.Count;
            UpdateGenerationStatus(status =>
            {
                status.Total = total;
                status.Processed = 0;
                status.Current = "Generating terrain...";
            });

            foreach (var region in terrainRegions)
            {
                lock (SyncRoot)
                {
                    EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
                    NavMeshManager.EnsureTerrainCached(region);
                    if (NavMeshManager.TryGetNavMeshTerrain(region, out var terrain) && terrain != null)
                    {
                        foreach (var instance in terrain.Instances)
                            NavMeshManager.EnsureObjectIndexCached(instance.ObjectIndexId);
                    }
                    NavMeshManager.InvalidateCaches();
                }
                UpdateGenerationStatus(status =>
                {
                    status.Processed++;
                    status.Current = $"Terrain {region.X}:{region.Z}";
                });
            }

            foreach (var region in dungeonRegions)
            {
                lock (SyncRoot)
                {
                    EnsureNavMeshManager(source.InstallHash, source.InstallPath, source.Pk2Key, dataPath);
                    NavMeshManager.EnsureDungeonCached(region);
                    if (NavMeshManager.TryGetNavMeshDungeon(region, out var dungeon) && dungeon != null)
                    {
                        foreach (var block in dungeon.Blocks)
                        {
                            if (!string.IsNullOrWhiteSpace(block.NavMeshObjectPath))
                                NavMeshManager.EnsureObjectPathCached(block.NavMeshObjectPath);
                        }
                    }
                    NavMeshManager.InvalidateCaches();
                }
                UpdateGenerationStatus(status =>
                {
                    status.Processed++;
                    status.Current = $"Dungeon {region.X}:{region.Z}";
                });
            }

            NavMeshManager.InvalidateCaches();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false, false);
            UpdateGenerationStatus(status =>
            {
                status.Running = false;
                status.Finished = true;
                status.Error = null;
                status.Current = string.Empty;
            });
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not generate all navmesh cache for '{profile}': {exception}");
            UpdateGenerationStatus(status =>
            {
                status.Running = false;
                status.Finished = true;
                status.Error = exception.Message;
                status.Current = string.Empty;
            });
        }
    }

    private static void UpdateGenerationStatus(Action<NavMeshGenerationStatus> update)
    {
        lock (GenerationStatusLock)
        {
            update(_generationStatus);
        }
    }
}
