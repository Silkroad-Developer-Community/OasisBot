using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using RSBot.NavMeshApi.Cells;
using RSBot.NavMeshApi.Dungeon;
using RSBot.NavMeshApi.Edges;
using RSBot.NavMeshApi.Extensions;
using RSBot.NavMeshApi.Mathematics;
using RSBot.NavMeshApi.Object;
using RSBot.NavMeshApi.Terrain;

namespace RSBot.NavMeshApi.Pathfinding;

/// <summary>
/// Cell-graph A* pathfinder over the client's .nvm/.dof navmesh data.
/// Uses the client height / ResolveCell rules and exact edge crossings for terrain,
/// object instances and dungeon blocks.
/// </summary>
public static class NavMeshPathfinder
{
    public sealed class PathPoint
    {
        public RID Region { get; init; }
        public Vector3 Offset { get; set; }
    }

    public sealed class PathResult
    {
        public List<PathPoint> Points { get; } = new();
        public float Length { get; set; }
    }

    public static string LastFailureDetail { get; private set; }

    private static readonly ConditionalWeakTable<NavMeshTerrain, TerrainGrid> TerrainGridCache = new();

    private const int MaxExpansions = 300000;
    private const int MaxTerrainGridExpansions = 500000;
    private const float TransitionPenalty = 0.01f;

    public static bool TryFindPath(
        RID startRegion,
        Vector3 startOffset,
        RID endRegion,
        Vector3 endOffset,
        out PathResult result
    )
    {
        result = null;
        LastFailureDetail = null;
        if (!startRegion.IsDungeon && !endRegion.IsDungeon)
            return TryFindTerrainGridPath(startRegion, startOffset, endRegion, endOffset, out result);

        var context = new PathContext();
        if (!context.TryGetMesh(startRegion, out var startMesh))
            return false;
        if (!context.TryGetMesh(endRegion, out var endMesh))
            return false;

        var startKey = context.ResolveNode(startRegion, startMesh, startOffset, out var normalizedStart);
        var endKey = context.ResolveNode(endRegion, endMesh, endOffset, out var normalizedEnd);
        if (!startKey.HasValue || !endKey.HasValue)
            return false;

        var startNode = startKey.Value;
        var endNode = endKey.Value;
        var startPosition = context.GetNodePosition(startNode);
        var endPosition = context.GetNodePosition(endNode);
        var startPointAbs = ToAbsolute(startRegion, normalizedStart);
        var endPointAbs = ToAbsolute(endRegion, normalizedEnd);

        var points = new List<Vector3> { startPointAbs };

        if (startNode.Equals(endNode))
        {
            points.Add(endPointAbs);
            if (!BuildResult(points, startRegion, endRegion, out result, startPointAbs, endPointAbs))
                return false;
            context.PopulateHeights(result);
            return true;
        }

        var open = new PriorityQueue<NodeKey, float>();
        var gScore = new Dictionary<NodeKey, float> { [startNode] = 0f };
        var cameFrom = new Dictionary<NodeKey, (NodeKey Previous, Vector3 TransitionPoint)>();
        var closed = new HashSet<NodeKey>();
        var nodePositions = new Dictionary<NodeKey, Vector3> { [startNode] = startPosition };

        open.Enqueue(startNode, Distance(startPosition, endPosition));

        var found = false;
        var expansions = 0;
        while (open.Count > 0 && expansions++ < MaxExpansions)
        {
            var current = open.Dequeue();
            if (!closed.Add(current))
                continue;

            if (current.Equals(endNode))
            {
                found = true;
                break;
            }

            if (!nodePositions.TryGetValue(current, out var currentPosition))
            {
                currentPosition = context.GetNodePosition(current);
                nodePositions[current] = currentPosition;
            }

            var currentG = gScore[current];
            foreach (var link in context.GetNeighbors(current))
            {
                if (closed.Contains(link.To))
                    continue;

                if (!nodePositions.TryGetValue(link.To, out var nextPosition))
                {
                    nextPosition = context.GetNodePosition(link.To);
                    nodePositions[link.To] = nextPosition;
                }

                var tentativeG = currentG + Distance(currentPosition, nextPosition) + TransitionPenalty;
                if (gScore.TryGetValue(link.To, out var existingG) && tentativeG >= existingG)
                    continue;

                gScore[link.To] = tentativeG;
                cameFrom[link.To] = (current, link.TransitionPoint);
                open.Enqueue(link.To, tentativeG + Distance(nextPosition, endPosition));
            }
        }

        if (!found)
            return false;

        var chain = new List<NodeKey>();
        var currentChainNode = endNode;
        while (!currentChainNode.Equals(startNode))
        {
            chain.Add(currentChainNode);
            if (!cameFrom.TryGetValue(currentChainNode, out var entry))
                return false;
            currentChainNode = entry.Previous;
        }
        chain.Add(startNode);
        chain.Reverse();

        for (var i = 1; i < chain.Count; i++)
        {
            if (cameFrom.TryGetValue(chain[i], out var entry))
                points.Add(entry.TransitionPoint);
        }

        points.Add(endPointAbs);
        if (!BuildResult(points, startRegion, endRegion, out result, startPointAbs, endPointAbs))
            return false;
        context.PopulateHeights(result);
        return true;
    }

    /// <summary>
    /// Object meshes whose outline/global edges are mostly blocked are collision obstacles
    /// (buildings, walls, trees), not walkable terrain shortcuts.
    /// </summary>
    public static bool IsObjectObstacle(NavMeshObj obj)
    {
        if (obj == null || obj.GlobalEdges.Count == 0)
            return false;

        // An object mesh is a collision obstacle only when it is a closed volume with no
        // unblocked outline edge. Walkable surfaces (bridges, stairs, platforms, enterable
        // building interiors) have at least one open outline edge through which they connect
        // to the terrain or another instance.
        foreach (var edge in obj.GlobalEdges)
        {
            if (!edge.IsBlocked)
                return false;
        }
        return true;
    }

    private const float GridStep = 10f;
    private const int GridSize = 192;

    private readonly struct GridNode : IEquatable<GridNode>
    {
        public readonly ushort RegionId;
        public readonly short X;
        public readonly short Z;

        public GridNode(ushort regionId, int x, int z)
        {
            RegionId = regionId;
            X = (short)x;
            Z = (short)z;
        }

        public bool Equals(GridNode other) => RegionId == other.RegionId && X == other.X && Z == other.Z;

        public override bool Equals(object obj) => obj is GridNode other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RegionId, X, Z);
    }

    private sealed class TerrainGrid
    {
        public readonly RID Region;
        public readonly NavMeshTerrain Terrain;
        public readonly bool[] Blocked = new bool[GridSize * GridSize];
        public readonly bool[] Override = new bool[GridSize * GridSize];

        public TerrainGrid(RID region, NavMeshTerrain terrain)
        {
            Region = region;
            Terrain = terrain;
            Build();
        }

        private void Build()
        {
            var cellCount = GridSize * GridSize;
            var terrainBlocked = new bool[cellCount];
            var obstacle = new bool[cellCount];
            var walkOverrides = new bool[cellCount];
            var elevatedActive = new bool[cellCount];
            var barriers = new bool[cellCount];

            for (var gz = 0; gz < GridSize; gz++)
            {
                var tz = Math.Min(95, gz / 2);
                for (var gx = 0; gx < GridSize; gx++)
                {
                    var tx = Math.Min(95, gx / 2);
                    terrainBlocked[gz * GridSize + gx] = Terrain.GetTile(tx, tz).IsBlocked;
                }
            }

            foreach (var instance in Terrain.Instances)
            {
                var obj = instance?.NavMeshObj;
                if (obj == null)
                    continue;
                var isObstacle = IsObjectObstacle(obj);
                foreach (var cell in obj.Cells)
                {
                    var a = Vector3.Transform(cell.Triangle.P1, instance.LocalToWorld);
                    var b = Vector3.Transform(cell.Triangle.P2, instance.LocalToWorld);
                    var c = Vector3.Transform(cell.Triangle.P3, instance.LocalToWorld);

                    if (isObstacle)
                    {
                        RasterizeObstacleTriangle(a, b, c, obstacle);
                        continue;
                    }

                    var minX = MathF.Min(a.X, MathF.Min(b.X, c.X));
                    var maxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
                    var minZ = MathF.Min(a.Z, MathF.Min(b.Z, c.Z));
                    var maxZ = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
                    var gx0 = Math.Clamp((int)MathF.Floor(minX / GridStep), 0, GridSize - 1);
                    var gx1 = Math.Clamp((int)MathF.Floor(maxX / GridStep), 0, GridSize - 1);
                    var gz0 = Math.Clamp((int)MathF.Floor(minZ / GridStep), 0, GridSize - 1);
                    var gz1 = Math.Clamp((int)MathF.Floor(maxZ / GridStep), 0, GridSize - 1);
                    for (var gz = gz0; gz <= gz1; gz++)
                    {
                        var pz = (gz + 0.5f) * GridStep;
                        for (var gx = gx0; gx <= gx1; gx++)
                        {
                            var px = (gx + 0.5f) * GridStep;
                            if (!TryTriangleHeightXZ(px, pz, a, b, c, out var objectY))
                                continue;

                            var index = gz * GridSize + gx;
                            var tx = Math.Clamp((int)(px / NavMeshTile.Width), 0, 95);
                            var tz = Math.Clamp((int)(pz / NavMeshTile.Length), 0, 95);
                            var blockedTerrain = Terrain.GetTile(tx, tz).IsBlocked;
                            if (blockedTerrain)
                                elevatedActive[index] = true;
                            // Keep grid heights terrain-based; object surface heights are resolved per path point.
                            walkOverrides[index] = true;
                            Override[index] = true;
                        }
                    }
                }

                if (isObstacle)
                    continue;

                // Mark blocked/railing object edges as thin barriers so the grid cannot cut
                // through walls, railings or other closed object sides.
                RasterizeObjectBarriers(obj.GlobalEdges, instance.LocalToWorld, elevatedActive, barriers);
            }

            var baseBlocked = new bool[cellCount];
            for (var i = 0; i < cellCount; i++)
                baseBlocked[i] = terrainBlocked[i] || obstacle[i];

            // Keep one grid cell of clearance from blocked terrain and obstacle footprints so
            // movement steps do not rub/hit walls. Walkable object surfaces override inflation.
            var inflated = (bool[])baseBlocked.Clone();
            for (var gz = 0; gz < GridSize; gz++)
            {
                for (var gx = 0; gx < GridSize; gx++)
                {
                    if (!baseBlocked[gz * GridSize + gx])
                        continue;
                    for (var oz = -1; oz <= 1; oz++)
                    {
                        for (var ox = -1; ox <= 1; ox++)
                        {
                            var nx = gx + ox;
                            var nz = gz + oz;
                            if (nx < 0 || nz < 0 || nx >= GridSize || nz >= GridSize)
                                continue;
                            inflated[nz * GridSize + nx] = true;
                        }
                    }
                }
            }
            for (var i = 0; i < cellCount; i++)
            {
                Blocked[i] = walkOverrides[i] && !obstacle[i] ? false : inflated[i];
                if (barriers[i])
                    Blocked[i] = true;
            }
        }

        private static void RasterizeObjectBarriers(
            IEnumerable<NavMeshEdge> edges,
            Matrix4x4 localToWorld,
            bool[] active,
            bool[] barriers
        )
        {
            foreach (var edge in edges)
            {
                if (!edge.IsBlocked && !edge.IsRailing)
                    continue;
                var p0 = Vector3.Transform(edge.Line.Min, localToWorld);
                var p1 = Vector3.Transform(edge.Line.Max, localToWorld);
                var dx = p1.X - p0.X;
                var dz = p1.Z - p0.Z;
                var length = MathF.Sqrt(dx * dx + dz * dz);
                if (length < 0.01f)
                    continue;
                var steps = Math.Max(1, (int)MathF.Ceiling(length / 2f));
                var hasActive = false;
                for (var i = 0; i <= steps && !hasActive; i++)
                {
                    var t = (float)i / steps;
                    var px = p0.X + dx * t;
                    var pz = p0.Z + dz * t;
                    var gx = Math.Clamp((int)MathF.Floor(px / GridStep), 0, GridSize - 1);
                    var gz = Math.Clamp((int)MathF.Floor(pz / GridStep), 0, GridSize - 1);
                    for (var oz = -1; oz <= 1 && !hasActive; oz++)
                    for (var ox = -1; ox <= 1 && !hasActive; ox++)
                    {
                        var nx = gx + ox;
                        var nz = gz + oz;
                        if (nx < 0 || nz < 0 || nx >= GridSize || nz >= GridSize)
                            continue;
                        if (active[nz * GridSize + nx])
                            hasActive = true;
                    }
                }
                if (!hasActive)
                    continue;
                for (var i = 0; i <= steps; i++)
                {
                    var t = (float)i / steps;
                    var px = p0.X + dx * t;
                    var pz = p0.Z + dz * t;
                    var gx = Math.Clamp((int)MathF.Floor(px / GridStep), 0, GridSize - 1);
                    var gz = Math.Clamp((int)MathF.Floor(pz / GridStep), 0, GridSize - 1);
                    barriers[gz * GridSize + gx] = true;
                }
            }
        }

        private void RasterizeObstacleTriangle(Vector3 a, Vector3 b, Vector3 c, bool[] obstacle)
        {
            var minX = MathF.Min(a.X, MathF.Min(b.X, c.X));
            var maxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
            var minZ = MathF.Min(a.Z, MathF.Min(b.Z, c.Z));
            var maxZ = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
            var gx0 = Math.Clamp((int)MathF.Floor(minX / GridStep), 0, GridSize - 1);
            var gx1 = Math.Clamp((int)MathF.Floor(maxX / GridStep), 0, GridSize - 1);
            var gz0 = Math.Clamp((int)MathF.Floor(minZ / GridStep), 0, GridSize - 1);
            var gz1 = Math.Clamp((int)MathF.Floor(maxZ / GridStep), 0, GridSize - 1);
            for (var gz = gz0; gz <= gz1; gz++)
            {
                var pz = (gz + 0.5f) * GridStep;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    var px = (gx + 0.5f) * GridStep;
                    if (PointInTriangleXZ(px, pz, a, b, c))
                        obstacle[gz * GridSize + gx] = true;
                }
            }
        }

        private static bool TriangleTouchesCell(Vector3 a, Vector3 b, Vector3 c, int gx, int gz)
        {
            var minX = gx * GridStep;
            var maxX = minX + GridStep;
            var minZ = gz * GridStep;
            var maxZ = minZ + GridStep;
            if (PointInRect(a.X, a.Z, minX, maxX, minZ, maxZ))
                return true;
            if (PointInRect(b.X, b.Z, minX, maxX, minZ, maxZ))
                return true;
            if (PointInRect(c.X, c.Z, minX, maxX, minZ, maxZ))
                return true;
            if (PointInTriangleXZ(minX, minZ, a, b, c))
                return true;
            if (PointInTriangleXZ(maxX, minZ, a, b, c))
                return true;
            if (PointInTriangleXZ(minX, maxZ, a, b, c))
                return true;
            if (PointInTriangleXZ(maxX, maxZ, a, b, c))
                return true;
            if (SegmentsIntersect2D(a.X, a.Z, b.X, b.Z, minX, minZ, maxX, minZ))
                return true;
            if (SegmentsIntersect2D(a.X, a.Z, b.X, b.Z, maxX, minZ, maxX, maxZ))
                return true;
            if (SegmentsIntersect2D(a.X, a.Z, b.X, b.Z, maxX, maxZ, minX, maxZ))
                return true;
            if (SegmentsIntersect2D(a.X, a.Z, b.X, b.Z, minX, maxZ, minX, minZ))
                return true;
            if (SegmentsIntersect2D(b.X, b.Z, c.X, c.Z, minX, minZ, maxX, minZ))
                return true;
            if (SegmentsIntersect2D(b.X, b.Z, c.X, c.Z, maxX, minZ, maxX, maxZ))
                return true;
            if (SegmentsIntersect2D(b.X, b.Z, c.X, c.Z, maxX, maxZ, minX, maxZ))
                return true;
            if (SegmentsIntersect2D(b.X, b.Z, c.X, c.Z, minX, maxZ, minX, minZ))
                return true;
            if (SegmentsIntersect2D(c.X, c.Z, a.X, a.Z, minX, minZ, maxX, minZ))
                return true;
            if (SegmentsIntersect2D(c.X, c.Z, a.X, a.Z, maxX, minZ, maxX, maxZ))
                return true;
            if (SegmentsIntersect2D(c.X, c.Z, a.X, a.Z, maxX, maxZ, minX, maxZ))
                return true;
            if (SegmentsIntersect2D(c.X, c.Z, a.X, a.Z, minX, maxZ, minX, minZ))
                return true;
            return false;
        }

        private static bool PointInRect(float x, float z, float minX, float maxX, float minZ, float maxZ) =>
            x >= minX && x <= maxX && z >= minZ && z <= maxZ;

        private static bool SegmentsIntersect2D(
            float ax,
            float az,
            float bx,
            float bz,
            float cx,
            float cz,
            float dx,
            float dz
        )
        {
            static float Cross(float x1, float z1, float x2, float z2, float x3, float z3) =>
                (x2 - x1) * (z3 - z1) - (z2 - z1) * (x3 - x1);
            var d1 = Cross(cx, cz, dx, dz, ax, az);
            var d2 = Cross(cx, cz, dx, dz, bx, bz);
            var d3 = Cross(ax, az, bx, bz, cx, cz);
            var d4 = Cross(ax, az, bx, bz, dx, dz);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0) || MathF.Abs(d1) < 1e-4f || MathF.Abs(d2) < 1e-4f)
                && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0) || MathF.Abs(d3) < 1e-4f || MathF.Abs(d4) < 1e-4f);
        }

        private static bool TryTriangleHeightXZ(float px, float pz, Vector3 a, Vector3 b, Vector3 c, out float y)
        {
            double x1 = a.X,
                z1 = a.Z;
            double x2 = b.X,
                z2 = b.Z;
            double x3 = c.X,
                z3 = c.Z;
            var d = (z2 - z3) * (x1 - x3) + (x3 - x2) * (z1 - z3);
            if (Math.Abs(d) < 1e-9)
            {
                y = 0f;
                return false;
            }
            var u = ((z2 - z3) * (px - x3) + (x3 - x2) * (pz - z3)) / d;
            var v = ((z3 - z1) * (px - x3) + (x1 - x3) * (pz - z3)) / d;
            var w = 1.0 - u - v;
            if (u < -1e-5 || v < -1e-5 || w < -1e-5)
            {
                y = 0f;
                return false;
            }
            y = (float)(u * a.Y + v * b.Y + w * c.Y);
            return true;
        }

        public bool IsBlocked(int gx, int gz) =>
            Blocked[Math.Clamp(gz, 0, GridSize - 1) * GridSize + Math.Clamp(gx, 0, GridSize - 1)];

        public bool IsOverride(int gx, int gz) =>
            Override[Math.Clamp(gz, 0, GridSize - 1) * GridSize + Math.Clamp(gx, 0, GridSize - 1)];

        private static bool PointInTriangleXZ(float px, float pz, Vector3 a, Vector3 b, Vector3 c)
        {
            double x1 = a.X,
                z1 = a.Z;
            double x2 = b.X,
                z2 = b.Z;
            double x3 = c.X,
                z3 = c.Z;
            var d = (z2 - z3) * (x1 - x3) + (x3 - x2) * (z1 - z3);
            if (Math.Abs(d) < 1e-9)
                return false;
            var u = ((z2 - z3) * (px - x3) + (x3 - x2) * (pz - z3)) / d;
            var v = ((z3 - z1) * (px - x3) + (x1 - x3) * (pz - z3)) / d;
            var w = 1.0 - u - v;
            return u >= -1e-5 && v >= -1e-5 && w >= -1e-5;
        }
    }

    private sealed class TerrainGridContext
    {
        private readonly Dictionary<ushort, TerrainGrid> _grids = new();
        private readonly Dictionary<(ushort Region, int Side, ushort Neighbor), List<(float Min, float Max)>> _portals =
            new();

        public bool TryGetGrid(RID region, out TerrainGrid grid)
        {
            if (_grids.TryGetValue((ushort)region, out grid))
                return grid != null;
            if (!NavMeshManager.TryGetNavMeshTerrain(region, out var terrain) || terrain == null)
            {
                _grids[(ushort)region] = null;
                return false;
            }
            grid = TerrainGridCache.GetValue(terrain, t => new TerrainGrid(t.Region, t));
            _grids[(ushort)region] = grid;
            return true;
        }

        public TerrainGrid GetGrid(RID region)
        {
            TryGetGrid(region, out var grid);
            return grid;
        }

        private List<(float Min, float Max)> GetPortals(ushort regionId, int side, ushort neighborId)
        {
            var key = (regionId, side, neighborId);
            if (_portals.TryGetValue(key, out var list))
                return list;

            list = new List<(float Min, float Max)>();
            if (TryGetGrid(new RID(regionId), out var grid))
            {
                foreach (var edge in grid.Terrain.GlobalEdges)
                {
                    if ((edge.Flag & NavMeshEdgeFlag.Blocked) != 0)
                        continue;
                    var dst = unchecked((ushort)edge.DstMeshIndex);
                    if (dst != neighborId)
                        continue;
                    var p0 = edge.Line.Min;
                    var p1 = edge.Line.Max;
                    const float eps = 1.0f;
                    if (MathF.Abs(p0.X) < eps && MathF.Abs(p1.X) < eps && side == 0)
                        list.Add((MathF.Min(p0.Z, p1.Z), MathF.Max(p0.Z, p1.Z)));
                    else if (MathF.Abs(p0.X - RID.Width) < eps && MathF.Abs(p1.X - RID.Width) < eps && side == 1)
                        list.Add((MathF.Min(p0.Z, p1.Z), MathF.Max(p0.Z, p1.Z)));
                    else if (MathF.Abs(p0.Z) < eps && MathF.Abs(p1.Z) < eps && side == 2)
                        list.Add((MathF.Min(p0.X, p1.X), MathF.Max(p0.X, p1.X)));
                    else if (MathF.Abs(p0.Z - RID.Length) < eps && MathF.Abs(p1.Z - RID.Length) < eps && side == 3)
                        list.Add((MathF.Min(p0.X, p1.X), MathF.Max(p0.X, p1.X)));
                }
            }
            _portals[key] = list;
            return list;
        }

        public bool IsPortalOpen(ushort regionId, int side, ushort neighborId, float coordinate)
        {
            const float eps = 2.0f;
            foreach (var interval in GetPortals(regionId, side, neighborId))
            {
                if (coordinate >= interval.Min - eps && coordinate <= interval.Max + eps)
                    return true;
            }
            return false;
        }

        public bool CanStep(GridNode from, GridNode to)
        {
            return true;
        }

        public static Vector3 GridCenterAbs(GridNode node)
        {
            var region = new RID(node.RegionId);
            return new Vector3(
                region.X * RID.Width + (node.X + 0.5f) * GridStep,
                0f,
                region.Z * RID.Length + (node.Z + 0.5f) * GridStep
            );
        }

        public bool IsPointWalkableAbsolute(float absX, float absZ)
        {
            var rx = (int)MathF.Floor(absX / RID.Width);
            var rz = (int)MathF.Floor(absZ / RID.Length);
            if (rx < 0 || rz < 0 || rx > 255 || rz > 127)
                return false;
            if (!TryGetGrid(new RID((byte)rx, (byte)rz), out var grid))
                return false;
            var localX = absX - rx * RID.Width;
            var localZ = absZ - rz * RID.Length;
            var gx = Math.Clamp((int)(localX / GridStep), 0, GridSize - 1);
            var gz = Math.Clamp((int)(localZ / GridStep), 0, GridSize - 1);
            return !grid.IsBlocked(gx, gz);
        }

        public bool IsSegmentWalkable(Vector3 a, Vector3 b)
        {
            var dx = b.X - a.X;
            var dz = b.Z - a.Z;
            var length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < 0.01f)
                return true;
            var steps = Math.Max(2, (int)MathF.Ceiling(length / 5f));
            var previousRegion = -1;
            for (var i = 0; i <= steps; i++)
            {
                var t = (float)i / steps;
                var x = a.X + dx * t;
                var z = a.Z + dz * t;
                if (!IsPointWalkableAbsolute(x, z))
                    return false;
                var rx = Math.Clamp((int)MathF.Floor(x / RID.Width), 0, 255);
                var rz = Math.Clamp((int)MathF.Floor(z / RID.Length), 0, 127);
                var regionId = rx | (rz << 8);
                if (previousRegion >= 0 && previousRegion != regionId)
                {
                    var prevX = previousRegion & 0xFF;
                    var prevZ = (previousRegion >> 8) & 0x7F;
                    var curX = regionId & 0xFF;
                    var curZ = (regionId >> 8) & 0x7F;
                    var localZ = z - rz * RID.Length;
                    var localX = x - rx * RID.Width;
                    if (curX == prevX + 1 && curZ == prevZ)
                    {
                        if (!IsPortalOpen((ushort)previousRegion, 1, (ushort)regionId, localZ))
                            return false;
                    }
                    else if (curX == prevX - 1 && curZ == prevZ)
                    {
                        if (!IsPortalOpen((ushort)previousRegion, 0, (ushort)regionId, localZ))
                            return false;
                    }
                    else if (curX == prevX && curZ == prevZ + 1)
                    {
                        if (!IsPortalOpen((ushort)previousRegion, 3, (ushort)regionId, localX))
                            return false;
                    }
                    else if (curX == prevX && curZ == prevZ - 1)
                    {
                        if (!IsPortalOpen((ushort)previousRegion, 2, (ushort)regionId, localX))
                            return false;
                    }
                    else
                    {
                        return false;
                    }
                }
                previousRegion = regionId;
            }
            return true;
        }
    }

    private static bool TryFindTerrainGridPath(
        RID startRegion,
        Vector3 startOffset,
        RID endRegion,
        Vector3 endOffset,
        out PathResult result
    )
    {
        result = null;
        var context = new TerrainGridContext();
        if (!context.TryGetGrid(startRegion, out var startGrid))
        {
            LastFailureDetail = $"start terrain {startRegion} missing";
            return false;
        }
        if (!context.TryGetGrid(endRegion, out var endGrid))
        {
            LastFailureDetail = $"end terrain {endRegion} missing";
            return false;
        }

        var startNode = ResolveGridCell(startGrid, startOffset, out var startPointAbs);
        var endNode = ResolveGridCell(endGrid, endOffset, out var endPointAbs);
        if (!startNode.HasValue || !endNode.HasValue)
        {
            LastFailureDetail = $"resolve failed start={startNode.HasValue} end={endNode.HasValue}";
            return false;
        }

        var pointsAbs = new List<Vector3>();
        if (
            !TryFindGridRoute(
                context,
                startGrid,
                startNode.Value,
                startPointAbs,
                endGrid,
                endNode.Value,
                endPointAbs,
                pointsAbs
            )
        )
        {
            // Weighted A* can paint itself into a corner in one direction around large
            // obstacles (e.g. city walls) while the reverse search finds the route quickly.
            var reversePoints = new List<Vector3>();
            if (
                !TryFindGridRoute(
                    context,
                    endGrid,
                    endNode.Value,
                    endPointAbs,
                    startGrid,
                    startNode.Value,
                    startPointAbs,
                    reversePoints
                )
            )
                return false;
            reversePoints.Reverse();
            pointsAbs = reversePoints;
        }

        if (!BuildResult(pointsAbs, startRegion, endRegion, out result, startPointAbs, endPointAbs))
            return false;
        foreach (var point in result.Points)
        {
            if (NavMeshManager.TryGetNavMeshTerrain(point.Region, out var terrain) && terrain != null)
            {
                var v = point.Offset;
                if (terrain.TryFindHeight(ref v))
                    point.Offset = new Vector3(point.Offset.X, v.Y, point.Offset.Z);
            }
        }
        return true;
    }

    private static bool TryFindGridRoute(
        TerrainGridContext context,
        TerrainGrid startGrid,
        GridNode start,
        Vector3 startPointAbs,
        TerrainGrid endGrid,
        GridNode end,
        Vector3 endPointAbs,
        List<Vector3> pointsAbs
    )
    {
        pointsAbs.Clear();
        var startAbs = TerrainGridContext.GridCenterAbs(start);
        var endAbs = TerrainGridContext.GridCenterAbs(end);
        if (start.Equals(end))
        {
            var direct = new List<Vector3> { startPointAbs, endPointAbs };
            var directSimplified = SimplifyGridPath(context, direct);
            pointsAbs.Add(startPointAbs);
            foreach (var point in directSimplified)
                if (point != endPointAbs)
                    pointsAbs.Add(point);
            pointsAbs.Add(endPointAbs);
            return true;
        }

        var open = new PriorityQueue<GridNode, float>();
        var gScore = new Dictionary<GridNode, float> { [start] = 0f };
        var cameFrom = new Dictionary<GridNode, GridNode>();
        var closed = new HashSet<GridNode>();
        open.Enqueue(start, Distance(startAbs, endAbs) * 2.0f);

        var found = false;
        var expansions = 0;
        while (open.Count > 0 && expansions++ < MaxTerrainGridExpansions)
        {
            var current = open.Dequeue();
            if (!closed.Add(current))
                continue;
            if (current.Equals(end))
            {
                found = true;
                break;
            }

            var currentG = gScore[current];
            var region = new RID(current.RegionId);
            var currentGrid = context.GetGrid(region);
            if (currentGrid == null)
                continue;

            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;
                    var nx = (int)current.X + dx;
                    var nz = (int)current.Z + dz;
                    GridNode next;
                    if (nx >= 0 && nx < GridSize && nz >= 0 && nz < GridSize)
                    {
                        if (currentGrid.IsBlocked(nx, nz))
                            continue;
                        if (dx != 0 && dz != 0)
                        {
                            if (
                                currentGrid.IsBlocked((int)current.X + dx, (int)current.Z)
                                || currentGrid.IsBlocked((int)current.X, (int)current.Z + dz)
                            )
                                continue;
                        }
                        next = new GridNode(current.RegionId, nx, nz);
                    }
                    else
                    {
                        // Cross-region movement is only allowed over a passable global edge.
                        if (dx != 0 && dz != 0)
                            continue;
                        var rx = (int)region.X;
                        var rz = (int)region.Z;
                        int side;
                        float coordinate;
                        if (dx > 0 && nx == GridSize)
                        {
                            rx++;
                            nx = 0;
                            side = 1;
                            coordinate = (current.Z + 0.5f) * GridStep;
                        }
                        else if (dx < 0 && nx < 0)
                        {
                            rx--;
                            nx = GridSize - 1;
                            side = 0;
                            coordinate = (current.Z + 0.5f) * GridStep;
                        }
                        else if (dz > 0 && nz == GridSize)
                        {
                            rz++;
                            nz = 0;
                            side = 3;
                            coordinate = (current.X + 0.5f) * GridStep;
                        }
                        else if (dz < 0 && nz < 0)
                        {
                            rz--;
                            nz = GridSize - 1;
                            side = 2;
                            coordinate = (current.X + 0.5f) * GridStep;
                        }
                        else
                            continue;

                        if (rx < 0 || rx > 255 || rz < 0 || rz > 127)
                            continue;
                        var nextRid = new RID((byte)rx, (byte)rz);
                        if (!context.TryGetGrid(nextRid, out var nextGrid) || nextGrid.IsBlocked(nx, nz))
                            continue;
                        if (!context.IsPortalOpen(current.RegionId, side, (ushort)nextRid, coordinate))
                        {
                            // A walkable object (bridge) can span a region border where the
                            // terrain has no global portal.
                            if (!currentGrid.IsOverride(current.X, current.Z) || !nextGrid.IsOverride(nx, nz))
                                continue;
                        }
                        next = new GridNode((ushort)nextRid, nx, nz);
                    }

                    if (closed.Contains(next))
                        continue;
                    var nextAbs = TerrainGridContext.GridCenterAbs(next);
                    var stepCost = dx != 0 && dz != 0 ? 14.142136f : GridStep;
                    var tentative = currentG + stepCost;
                    if (gScore.TryGetValue(next, out var existing) && tentative >= existing)
                        continue;
                    gScore[next] = tentative;
                    cameFrom[next] = current;
                    open.Enqueue(next, tentative + Distance(nextAbs, endAbs) * 2.0f);
                }
            }
        }

        if (!found)
        {
            LastFailureDetail =
                $"search stopped after {closed.Count} cells "
                + $"(start={start.RegionId}:{start.X},{start.Z} end={end.RegionId}:{end.X},{end.Z})";
            return false;
        }

        var chain = new List<GridNode>();
        var node = end;
        while (!node.Equals(start))
        {
            chain.Add(node);
            if (!cameFrom.TryGetValue(node, out node))
                return false;
        }
        chain.Add(start);
        chain.Reverse();

        var centers = chain.Select(TerrainGridContext.GridCenterAbs).ToList();
        var simplified = SimplifyGridPath(context, centers);
        pointsAbs.Add(startPointAbs);
        foreach (var point in simplified)
            pointsAbs.Add(point);
        pointsAbs.Add(endPointAbs);
        return true;
    }

    private static GridNode? ResolveGridCell(TerrainGrid grid, Vector3 offset, out Vector3 adjustedAbs)
    {
        var localX = Math.Clamp(offset.X, 0.1f, RID.Width - 0.1f);
        var localZ = Math.Clamp(offset.Z, 0.1f, RID.Length - 0.1f);
        var gx = Math.Clamp((int)(localX / GridStep), 0, GridSize - 1);
        var gz = Math.Clamp((int)(localZ / GridStep), 0, GridSize - 1);
        if (!grid.IsBlocked(gx, gz))
        {
            adjustedAbs = ToAbsolute(grid.Region, new Vector3(localX, offset.Y, localZ));
            return new GridNode((ushort)grid.Region, gx, gz);
        }

        var bestX = -1;
        var bestZ = -1;
        var bestDist = float.PositiveInfinity;
        for (var z = 0; z < GridSize; z++)
        {
            for (var x = 0; x < GridSize; x++)
            {
                if (grid.IsBlocked(x, z))
                    continue;
                var dx = ((x + 0.5f) * GridStep) - localX;
                var dz = ((z + 0.5f) * GridStep) - localZ;
                var dist = dx * dx + dz * dz;
                if (dist >= bestDist)
                    continue;
                bestDist = dist;
                bestX = x;
                bestZ = z;
            }
        }
        if (bestX < 0)
        {
            adjustedAbs = default;
            return null;
        }
        adjustedAbs = ToAbsolute(
            grid.Region,
            new Vector3((bestX + 0.5f) * GridStep, offset.Y, (bestZ + 0.5f) * GridStep)
        );
        return new GridNode((ushort)grid.Region, bestX, bestZ);
    }

    private static List<Vector3> SimplifyGridPath(TerrainGridContext context, List<Vector3> points)
    {
        if (points.Count <= 2)
            return points;
        var result = new List<Vector3>();
        var index = 0;
        while (index < points.Count - 1)
        {
            var chosen = index + 1;
            var max = Math.Min(points.Count - 1, index + 48);
            for (var candidate = max; candidate > index + 1; candidate--)
            {
                if (!context.IsSegmentWalkable(points[index], points[candidate]))
                    continue;
                chosen = candidate;
                break;
            }
            result.Add(points[chosen]);
            index = chosen;
        }
        return result;
    }

    private static bool BuildResult(
        List<Vector3> absolutePoints,
        RID startRegion,
        RID endRegion,
        out PathResult result,
        Vector3 startAbs,
        Vector3 endAbs
    )
    {
        result = new PathResult();
        var dungeonRegion =
            startRegion.IsDungeon ? startRegion
            : endRegion.IsDungeon ? endRegion
            : default;
        var isDungeon = startRegion.IsDungeon || endRegion.IsDungeon;

        Vector3? previous = null;
        var length = 0f;
        foreach (var absolutePoint in absolutePoints)
        {
            if (previous.HasValue)
            {
                var segment = Distance(previous.Value, absolutePoint);
                if (segment <= 0.25f)
                    continue;
                length += segment;
            }

            var (region, local) = isDungeon ? (dungeonRegion, absolutePoint) : FromAbsolute(absolutePoint);
            result.Points.Add(new PathPoint { Region = region, Offset = local });
            previous = absolutePoint;
        }

        if (result.Points.Count == 0)
        {
            var (region, local) = isDungeon ? (dungeonRegion, startAbs) : FromAbsolute(startAbs);
            result.Points.Add(new PathPoint { Region = region, Offset = local });
        }

        var (endRegionPoint, endLocalPoint) = isDungeon ? (dungeonRegion, endAbs) : FromAbsolute(endAbs);
        var last = result.Points[^1];
        if (Distance(ToAbsolute(last.Region, last.Offset), ToAbsolute(endRegionPoint, endLocalPoint)) > 0.25f)
            result.Points.Add(new PathPoint { Region = endRegionPoint, Offset = endLocalPoint });

        result.Length = length;
        return result.Points.Count > 0;
    }

    private static float Distance(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private static Vector3 ToAbsolute(RID region, Vector3 local)
    {
        if (region.IsDungeon)
            return local;
        return new Vector3(region.X * RID.Width + local.X, local.Y, region.Z * RID.Length + local.Z);
    }

    private static (RID Region, Vector3 Local) FromAbsolute(Vector3 absolute)
    {
        var regionX = Math.Clamp((int)MathF.Floor(absolute.X / RID.Width), 0, 255);
        var regionZ = Math.Clamp((int)MathF.Floor(absolute.Z / RID.Length), 0, 127);
        var local = new Vector3(absolute.X - regionX * RID.Width, absolute.Y, absolute.Z - regionZ * RID.Length);
        return (new RID((byte)regionX, (byte)regionZ), local);
    }

    private readonly struct NodeKey : IEquatable<NodeKey>
    {
        public enum Kind : byte
        {
            TerrainQuad = 0,
            TerrainObject = 1,
            DungeonTri = 2,
        }

        public readonly ushort RegionId;
        public readonly Kind NodeKind;
        public readonly int IndexA;
        public readonly int IndexB;

        private NodeKey(ushort regionId, Kind kind, int indexA, int indexB)
        {
            RegionId = regionId;
            NodeKind = kind;
            IndexA = indexA;
            IndexB = indexB;
        }

        public RID Region => new(RegionId);

        public static NodeKey Quad(ushort regionId, int quadIndex) => new(regionId, Kind.TerrainQuad, quadIndex, -1);

        public static NodeKey ObjectTri(ushort regionId, int instanceIndex, int triIndex) =>
            new(regionId, Kind.TerrainObject, instanceIndex, triIndex);

        public static NodeKey DungeonTri(ushort regionId, int blockId, int triIndex) =>
            new(regionId, Kind.DungeonTri, blockId, triIndex);

        public bool Equals(NodeKey other) =>
            RegionId == other.RegionId
            && NodeKind == other.NodeKind
            && IndexA == other.IndexA
            && IndexB == other.IndexB;

        public override bool Equals(object obj) => obj is NodeKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RegionId, NodeKind, IndexA, IndexB);
    }

    private readonly struct Neighbor
    {
        public readonly NodeKey To;
        public readonly Vector3 TransitionPoint;

        public Neighbor(NodeKey to, Vector3 transitionPoint)
        {
            To = to;
            TransitionPoint = transitionPoint;
        }
    }

    private sealed class PathContext
    {
        private readonly Dictionary<ushort, NavMesh> _meshes = new();
        private readonly Dictionary<ushort, Dictionary<int, NavMeshInstBlock>> _dungeonBlocks = new();
        private readonly Dictionary<NodeKey, Vector3> _positions = new();
        private readonly Dictionary<NodeKey, List<Neighbor>> _neighbors = new();
        private readonly Dictionary<(ushort Region, int CellIndex), bool> _walkableCache = new();
        private readonly Dictionary<(ushort Region, int InstanceIndex), List<int>> _instanceCells = new();

        public bool TryGetMesh(RID region, out NavMesh mesh)
        {
            if (_meshes.TryGetValue((ushort)region, out mesh))
                return mesh != null;
            if (!NavMeshManager.TryGetNavMesh(region, out mesh) || mesh == null)
            {
                _meshes[(ushort)region] = null;
                return false;
            }
            _meshes[(ushort)region] = mesh;
            if (mesh is NavMeshDungeon dungeon)
                _dungeonBlocks[(ushort)region] = dungeon.Blocks.ToDictionary(block => block.ID);
            return true;
        }

        public bool TryGetTerrain(RID region, out NavMeshTerrain terrain)
        {
            if (TryGetMesh(region, out var mesh) && mesh is NavMeshTerrain t)
            {
                terrain = t;
                return true;
            }
            terrain = null;
            return false;
        }

        public NodeKey? ResolveNode(RID region, NavMesh mesh, Vector3 offset, out Vector3 normalized)
        {
            if (mesh is NavMeshDungeon dungeon)
                return ResolveDungeonNode(region, dungeon, offset, out normalized);
            if (mesh is NavMeshTerrain terrain)
                return ResolveTerrainNode(region, terrain, offset, out normalized);
            normalized = offset;
            return null;
        }

        private NodeKey? ResolveTerrainNode(RID region, NavMeshTerrain terrain, Vector3 offset, out Vector3 normalized)
        {
            var local = new Vector3(
                Math.Clamp(offset.X, 0.001f, NavMeshTerrain.Width - 0.001f),
                0f,
                Math.Clamp(offset.Z, 0.001f, NavMeshTerrain.Length - 0.001f)
            );
            normalized = local;

            if (terrain.ResolveCellAndHeight(local, out var resolved, out var cell, out var instance))
            {
                normalized = new Vector3(resolved.X, resolved.Y, resolved.Z);
                if (instance != null && cell is NavMeshCellTri tri)
                {
                    var instanceIndex = terrain.Instances.IndexOf(instance);
                    if (instanceIndex >= 0)
                        return NodeKey.ObjectTri((ushort)region, instanceIndex, tri.Index);
                }
                if (cell is NavMeshCellQuad quad)
                    return NodeKey.Quad((ushort)region, quad.Index);
            }

            // Point is blocked/off-mesh: choose the nearest walkable terrain cell.
            var input = local;
            var bestCell = -1;
            var bestDistance = float.PositiveInfinity;
            var bestPoint = input;
            foreach (var quad in terrain.Cells)
            {
                if (!IsTerrainCellWalkable(region, terrain, quad.Index))
                    continue;
                var rect = quad.RectangleF;
                var nearest = new Vector3(
                    Math.Clamp(input.X, rect.Min.X, rect.Max.X),
                    0f,
                    Math.Clamp(input.Z, rect.Min.Y, rect.Max.Y)
                );
                var dx = nearest.X - input.X;
                var dz = nearest.Z - input.Z;
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                bestCell = quad.Index;
                bestPoint = nearest;
            }

            if (bestCell < 0)
                return null;
            normalized = bestPoint;
            return NodeKey.Quad((ushort)region, bestCell);
        }

        private NodeKey? ResolveDungeonNode(RID region, NavMeshDungeon dungeon, Vector3 offset, out Vector3 normalized)
        {
            normalized = offset;
            var transform = new NavMeshTransform(region, offset);
            if (
                dungeon.ResolveCellAndHeight(transform)
                && transform.Instance is NavMeshInstBlock selectedBlock
                && transform.Cell is NavMeshCellTri tri
            )
            {
                normalized = transform.Offset;
                return NodeKey.DungeonTri((ushort)region, selectedBlock.ID, tri.Index);
            }

            // Nearest triangle center across blocks.
            var bestBlock = -1;
            var bestTri = -1;
            var bestDistance = float.PositiveInfinity;
            var bestPos = offset;
            foreach (var block in dungeon.Blocks)
            {
                if (block?.NavMeshObj == null)
                    continue;
                var local = Vector3.Transform(offset, block.WorldToLocal);
                foreach (var cell in block.NavMeshObj.Cells)
                {
                    if (!cell.Triangle.Contains(local.ToVector2()))
                        continue;
                    var centerWorld = Vector3.Transform(cell.Triangle.Center, block.LocalToWorld);
                    var distance =
                        (centerWorld.X - offset.X) * (centerWorld.X - offset.X)
                        + (centerWorld.Z - offset.Z) * (centerWorld.Z - offset.Z);
                    if (distance >= bestDistance)
                        continue;
                    bestDistance = distance;
                    bestBlock = block.ID;
                    bestTri = cell.Index;
                    bestPos = centerWorld;
                }
            }

            if (bestBlock < 0)
                return null;
            normalized = bestPos;
            return NodeKey.DungeonTri((ushort)region, bestBlock, bestTri);
        }

        public Vector3 GetNodePosition(NodeKey key)
        {
            if (_positions.TryGetValue(key, out var cached))
                return cached;

            Vector3 absolute;
            var region = key.Region;
            if (key.NodeKind == NodeKey.Kind.TerrainQuad)
            {
                TryGetTerrain(region, out var terrain);
                var rect = terrain.Cells[key.IndexA].RectangleF;
                absolute = ToAbsolute(region, new Vector3(rect.Center.X, 0f, rect.Center.Y));
            }
            else if (key.NodeKind == NodeKey.Kind.TerrainObject)
            {
                TryGetTerrain(region, out var terrain);
                var instance = terrain.Instances[key.IndexA];
                var tri = instance.NavMeshObj.Cells[key.IndexB];
                var center = Vector3.Transform(tri.Triangle.Center, instance.LocalToWorld);
                absolute = ToAbsolute(region, center);
            }
            else
            {
                var block = GetDungeonBlock(region, key.IndexA);
                var tri = block.NavMeshObj.Cells[key.IndexB];
                var center = Vector3.Transform(tri.Triangle.Center, block.LocalToWorld);
                absolute = ToAbsolute(region, center);
            }

            _positions[key] = absolute;
            return absolute;
        }

        public IReadOnlyList<Neighbor> GetNeighbors(NodeKey key)
        {
            if (_neighbors.TryGetValue(key, out var cached))
                return cached;

            var list = new List<Neighbor>();
            if (!TryGetMesh(key.Region, out var mesh))
            {
                _neighbors[key] = list;
                return list;
            }

            if (key.NodeKind == NodeKey.Kind.TerrainQuad && mesh is NavMeshTerrain terrainQuad)
                AddTerrainNeighbors(key, terrainQuad, list);
            else if (key.NodeKind == NodeKey.Kind.TerrainObject && mesh is NavMeshTerrain terrainObject)
                AddObjectNeighbors(key, terrainObject, list);
            else if (key.NodeKind == NodeKey.Kind.DungeonTri && mesh is NavMeshDungeon dungeon)
                AddDungeonNeighbors(key, dungeon, list);

            _neighbors[key] = list;
            return list;
        }

        private void AddTerrainNeighbors(NodeKey key, NavMeshTerrain terrain, List<Neighbor> list)
        {
            if (key.IndexA < 0 || key.IndexA >= terrain.Cells.Count)
                return;
            if (!IsTerrainCellWalkable(key.Region, terrain, key.IndexA))
                return;

            var cell = terrain.Cells[key.IndexA];
            var currentAbs = GetNodePosition(key);

            foreach (var edge in cell.Edges)
            {
                if (edge is not NavMeshEdgeInternal)
                    continue;
                if ((edge.Flag & NavMeshEdgeFlag.Blocked) != 0 || edge.IsBlockedFrom(cell))
                    continue;
                if (edge.GetRemoteCell(cell) is not NavMeshCellQuad remote)
                    continue;
                if (!IsTerrainCellWalkable(key.Region, terrain, remote.Index))
                    continue;

                var neighbor = NodeKey.Quad(key.RegionId, remote.Index);
                var nextAbs = GetNodePosition(neighbor);
                var crossing = ComputeEdgeCrossing(
                    currentAbs,
                    nextAbs,
                    ToAbsolute(key.Region, edge.Line.Min),
                    ToAbsolute(key.Region, edge.Line.Max),
                    ToAbsolute(key.Region, edge.Line.Center)
                );
                list.Add(new Neighbor(neighbor, crossing));
            }

            foreach (var edge in terrain.GlobalEdges)
            {
                if (edge.SrcCellIndex != cell.Index)
                    continue;
                if ((edge.Flag & NavMeshEdgeFlag.Blocked) != 0)
                    continue;

                var dstRegionId = unchecked((ushort)edge.DstMeshIndex);
                if (dstRegionId == 0)
                    continue;
                if (!TryGetTerrain(new RID(dstRegionId), out var dstTerrain))
                    continue;
                if (edge.DstCellIndex < 0 || edge.DstCellIndex >= dstTerrain.Cells.Count)
                    continue;
                if (!IsTerrainCellWalkable(new RID(dstRegionId), dstTerrain, edge.DstCellIndex))
                    continue;

                var neighbor = NodeKey.Quad(dstRegionId, edge.DstCellIndex);
                var nextAbs = GetNodePosition(neighbor);
                var crossing = ComputeEdgeCrossing(
                    currentAbs,
                    nextAbs,
                    ToAbsolute(key.Region, edge.Line.Min),
                    ToAbsolute(key.Region, edge.Line.Max),
                    ToAbsolute(key.Region, edge.Line.Center)
                );
                list.Add(new Neighbor(neighbor, crossing));
            }

            foreach (var instance in cell.Instances)
            {
                if (instance?.NavMeshObj == null)
                    continue;
                var instanceIndex = terrain.Instances.IndexOf(instance);
                if (instanceIndex < 0)
                    continue;

                foreach (var tri in instance.NavMeshObj.Cells)
                {
                    var v0 = Vector3.Transform(tri.Triangle.P1, instance.LocalToWorld);
                    var v1 = Vector3.Transform(tri.Triangle.P2, instance.LocalToWorld);
                    var v2 = Vector3.Transform(tri.Triangle.P3, instance.LocalToWorld);
                    var tri2d = new TriangleF(
                        new Vector3(v0.X, 0f, v0.Z),
                        new Vector3(v1.X, 0f, v1.Z),
                        new Vector3(v2.X, 0f, v2.Z)
                    );
                    if (!cell.RectangleF.Intersects(tri2d))
                        continue;

                    var neighbor = NodeKey.ObjectTri(key.RegionId, instanceIndex, tri.Index);
                    var nextAbs = GetNodePosition(neighbor);
                    list.Add(new Neighbor(neighbor, Midpoint(currentAbs, nextAbs, 0.5f)));
                }
            }
        }

        private void AddObjectNeighbors(NodeKey key, NavMeshTerrain terrain, List<Neighbor> list)
        {
            if (key.IndexA < 0 || key.IndexA >= terrain.Instances.Count)
                return;
            var instance = terrain.Instances[key.IndexA];
            if (instance?.NavMeshObj == null)
                return;
            var cells = instance.NavMeshObj.Cells;
            if (key.IndexB < 0 || key.IndexB >= cells.Count)
                return;

            var cell = cells[key.IndexB];
            var currentAbs = GetNodePosition(key);

            for (var i = 0; i < NavMeshCellTri.EDGES_MAX; i++)
            {
                var edge = cell.GetEdge(i);
                if (edge == null)
                    continue;

                if (edge is NavMeshEdgeInternal)
                {
                    if ((edge.Flag & NavMeshEdgeFlag.Blocked) != 0 || edge.IsBlockedFrom(cell))
                        continue;
                    if (edge.GetRemoteCell(cell) is not NavMeshCellTri remote)
                        continue;

                    var neighbor = NodeKey.ObjectTri(key.RegionId, key.IndexA, remote.Index);
                    var nextAbs = GetNodePosition(neighbor);
                    var p0 = Vector3.Transform(edge.Line.Min, instance.LocalToWorld);
                    var p1 = Vector3.Transform(edge.Line.Max, instance.LocalToWorld);
                    var pc = Vector3.Transform(edge.Line.Center, instance.LocalToWorld);
                    list.Add(
                        new Neighbor(
                            neighbor,
                            ComputeEdgeCrossing(
                                currentAbs,
                                nextAbs,
                                ToAbsolute(key.Region, p0),
                                ToAbsolute(key.Region, p1),
                                ToAbsolute(key.Region, pc)
                            )
                        )
                    );
                }
                else if (edge is NavMeshEdgeGlobal)
                {
                    if (!instance.LinkEdges.TryGetValue(edge.Index, out var link))
                        continue;
                    if (link.LinkedInst is not NavMeshInstObj linkedInst || link.LinkedCell == null)
                        continue;
                    if (linkedInst.Parent is not NavMeshTerrain linkedTerrain)
                        continue;

                    var linkedRegionId = (ushort)linkedTerrain.Region;
                    if (!TryGetTerrain(linkedTerrain.Region, out var targetTerrain))
                        continue;
                    var linkedIndex = targetTerrain.Instances.IndexOf(linkedInst);
                    if (linkedIndex < 0)
                        continue;

                    var neighbor = NodeKey.ObjectTri(linkedRegionId, linkedIndex, link.LinkedCell.Index);
                    var nextAbs = GetNodePosition(neighbor);
                    var p0 = Vector3.Transform(edge.Line.Min, instance.LocalToWorld);
                    var p1 = Vector3.Transform(edge.Line.Max, instance.LocalToWorld);
                    var pc = Vector3.Transform(edge.Line.Center, instance.LocalToWorld);
                    list.Add(
                        new Neighbor(
                            neighbor,
                            ComputeEdgeCrossing(
                                currentAbs,
                                nextAbs,
                                ToAbsolute(key.Region, p0),
                                ToAbsolute(key.Region, p1),
                                ToAbsolute(key.Region, pc)
                            )
                        )
                    );
                }
            }

            // Connect the object triangle back to every terrain cell it overlaps.
            var a = Vector3.Transform(cell.Triangle.P1, instance.LocalToWorld);
            var b = Vector3.Transform(cell.Triangle.P2, instance.LocalToWorld);
            var c = Vector3.Transform(cell.Triangle.P3, instance.LocalToWorld);
            var triangle = new TriangleF(
                new Vector3(a.X, 0f, a.Z),
                new Vector3(b.X, 0f, b.Z),
                new Vector3(c.X, 0f, c.Z)
            );
            foreach (var cellIndex in GetInstanceCells(key.RegionId, terrain, key.IndexA))
            {
                if (!IsTerrainCellWalkable(key.Region, terrain, cellIndex))
                    continue;
                var quad = terrain.Cells[cellIndex];
                if (!quad.RectangleF.Intersects(triangle))
                    continue;
                var neighbor = NodeKey.Quad(key.RegionId, cellIndex);
                var nextAbs = GetNodePosition(neighbor);
                list.Add(new Neighbor(neighbor, Midpoint(currentAbs, nextAbs, 0.5f)));
            }
        }

        private void AddDungeonNeighbors(NodeKey key, NavMeshDungeon dungeon, List<Neighbor> list)
        {
            var block = GetDungeonBlock(key.Region, key.IndexA);
            if (block?.NavMeshObj == null)
                return;
            var cells = block.NavMeshObj.Cells;
            if (key.IndexB < 0 || key.IndexB >= cells.Count)
                return;

            var cell = cells[key.IndexB];
            var currentAbs = GetNodePosition(key);
            for (var i = 0; i < NavMeshCellTri.EDGES_MAX; i++)
            {
                var edge = cell.GetEdge(i);
                if (edge == null)
                    continue;

                if (edge is NavMeshEdgeInternal)
                {
                    if ((edge.Flag & NavMeshEdgeFlag.Blocked) != 0 || edge.IsBlockedFrom(cell))
                        continue;
                    if (edge.GetRemoteCell(cell) is not NavMeshCellTri remote)
                        continue;
                    var neighbor = NodeKey.DungeonTri(key.RegionId, block.ID, remote.Index);
                    var nextAbs = GetNodePosition(neighbor);
                    var p0 = Vector3.Transform(edge.Line.Min, block.LocalToWorld);
                    var p1 = Vector3.Transform(edge.Line.Max, block.LocalToWorld);
                    var pc = Vector3.Transform(edge.Line.Center, block.LocalToWorld);
                    list.Add(new Neighbor(neighbor, ComputeEdgeCrossing(currentAbs, nextAbs, p0, p1, pc)));
                }
                else if (edge is NavMeshEdgeGlobal)
                {
                    if (!block.LinkEdges.TryGetValue(edge.Index, out var link))
                        continue;
                    if (link.LinkedInst is not NavMeshInstBlock linkedBlock || link.LinkedCell == null)
                        continue;
                    var neighbor = NodeKey.DungeonTri(key.RegionId, linkedBlock.ID, link.LinkedCell.Index);
                    var nextAbs = GetNodePosition(neighbor);
                    var p0 = Vector3.Transform(edge.Line.Min, block.LocalToWorld);
                    var p1 = Vector3.Transform(edge.Line.Max, block.LocalToWorld);
                    var pc = Vector3.Transform(edge.Line.Center, block.LocalToWorld);
                    list.Add(new Neighbor(neighbor, ComputeEdgeCrossing(currentAbs, nextAbs, p0, p1, pc)));
                }
            }
        }

        public void PopulateHeights(PathResult result)
        {
            if (result == null)
                return;
            foreach (var point in result.Points)
            {
                if (TryGetTerrain(point.Region, out var terrain))
                {
                    var v = point.Offset;
                    if (terrain.TryFindHeight(ref v))
                        point.Offset = new Vector3(point.Offset.X, v.Y, point.Offset.Z);
                }
                else if (TryGetMesh(point.Region, out var mesh) && mesh is NavMeshDungeon dungeon)
                {
                    var transform = new NavMeshTransform(point.Region, point.Offset);
                    if (dungeon.ResolveCellAndHeight(transform))
                        point.Offset = new Vector3(point.Offset.X, transform.Offset.Y, point.Offset.Z);
                }
            }
        }

        private NavMeshInstBlock GetDungeonBlock(RID region, int blockId)
        {
            if (
                !_dungeonBlocks.TryGetValue((ushort)region, out var blocks)
                || !blocks.TryGetValue(blockId, out var block)
            )
                return null;
            return block;
        }

        private static Vector3 ComputeEdgeCrossing(
            Vector3 currentAbs,
            Vector3 nextAbs,
            Vector3 edgeStart,
            Vector3 edgeEnd,
            Vector3 fallback
        )
        {
            var line = new LineF(currentAbs, nextAbs);
            var edge = new LineF(edgeStart, edgeEnd);
            if (line.Intersects(edge, out var point))
            {
                // Keep the height from the fallback/edge center; X/Z are what routing cares about.
                return new Vector3(point.X, fallback.Y, point.Z);
            }
            return new Vector3(fallback.X, fallback.Y, fallback.Z);
        }

        private static Vector3 Midpoint(Vector3 a, Vector3 b, float t) =>
            new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

        private List<int> GetInstanceCells(ushort regionId, NavMeshTerrain terrain, int instanceIndex)
        {
            var cacheKey = (regionId, instanceIndex);
            if (_instanceCells.TryGetValue(cacheKey, out var cells))
                return cells;

            cells = new List<int>();
            var instance = terrain.Instances[instanceIndex];
            foreach (var cell in terrain.Cells)
            {
                if (cell.Instances.Contains(instance))
                    cells.Add(cell.Index);
            }

            _instanceCells[cacheKey] = cells;
            return cells;
        }

        private bool IsTerrainCellWalkable(RID region, NavMeshTerrain terrain, int cellIndex)
        {
            if (cellIndex < 0 || cellIndex >= terrain.Cells.Count)
                return false;

            var cacheKey = ((ushort)region, cellIndex);
            if (_walkableCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var cell = terrain.Cells[cellIndex];
            var walkable = !cell.IsBlocked;
            _walkableCache[cacheKey] = walkable;
            return walkable;
        }
    }
}
