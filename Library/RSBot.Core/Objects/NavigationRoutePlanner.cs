using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using RSBot.NavMeshApi.Mathematics;
using RSBot.NavMeshApi.Pathfinding;

namespace RSBot.Core.Objects;

public sealed class NavigationRouteStep
{
    public string Type { get; set; } = "walk";
    public Position Position { get; set; }
    public Position? Source { get; set; }
    public string Npc { get; set; } = string.Empty;
    public uint Dest { get; set; }
    public bool TightArrival { get; set; }
}

public sealed class NavigationRouteResult
{
    public List<NavigationRouteStep> Steps { get; } = new();
    public List<Position> Points { get; } = new();
    public float Distance { get; set; }
}

/// <summary>
/// Builds a route using the navmesh for walking and the navigation linkage teleport graph
/// (ferries, tunnels, gates) when walking alone cannot reach the destination.
/// </summary>
public static class NavigationRoutePlanner
{
    private static readonly object SyncRoot = new();
    private static string _loadedPath;
    private static DateTime _loadedWriteTime;
    private static NavigationLinkage _linkage;
    private static Dictionary<string, string> _idToSid;
    private static Dictionary<string, List<string>> _sidToNids;
    private static Dictionary<string, List<SemanticEdge>> _adjacency;
    private static Dictionary<string, List<SemanticEdge>> _adjacencyBidirectional;

    private sealed class SemanticEdge
    {
        public string ToSid;
        public LinkageEdge Edge;
    }

    private sealed class NodePathStep
    {
        public string NodeId;
        public Position Position;
        public LinkageEdge Edge;
    }

    public static bool TryBuildRoute(
        Position start,
        Position target,
        out NavigationRouteResult result,
        bool allowTeleport = true
    )
    {
        result = null;
        if (TryBuildDirectRoute(start, target, out result))
            return true;
        if (!allowTeleport)
            return false;
        return TryBuildTeleportRoute(start, target, out result);
    }

    private static bool TryBuildDirectRoute(Position start, Position target, out NavigationRouteResult result)
    {
        result = null;
        if (!TryFindWalkPath(start, target, out var path))
            return false;

        result = new NavigationRouteResult();
        AppendWalkPath(result, path);
        return true;
    }

    private static bool TryBuildTeleportRoute(Position start, Position target, out NavigationRouteResult result)
    {
        result = null;
        if (!EnsureLinkageLoaded())
            return false;

        var startNodeId = GetNearestNodeId(start, 3000);
        var endNodeId = GetNearestNodeId(target, 3000);
        if (startNodeId == null || endNodeId == null)
            return false;
        if (!_idToSid.TryGetValue(startNodeId, out var startSid) || !_idToSid.TryGetValue(endNodeId, out var endSid))
            return false;

        var nodePath = FindNodePath(startSid, endSid, reverseTeleports: false);
        if (nodePath == null)
            nodePath = FindNodePath(startSid, endSid, reverseTeleports: true);
        if (nodePath == null)
            return false;

        var teleports = new List<LinkageEdge>();
        foreach (var step in nodePath)
        {
            if (step?.Edge != null && string.Equals(step.Edge.Type, "teleport", StringComparison.OrdinalIgnoreCase))
                teleports.Add(step.Edge);
        }
        if (teleports.Count == 0)
            return false;

        var route = new NavigationRouteResult();
        var current = start;
        foreach (var teleport in teleports)
        {
            if (
                !_linkage.Nodes.TryGetValue(teleport.From, out var sourceNode)
                || !_linkage.Nodes.TryGetValue(teleport.To, out var destinationNode)
            )
                return false;

            var sourcePosition = NodeToPosition(sourceNode);
            if (!TryFindWalkPath(current, sourcePosition, out var legPath))
                return false;
            AppendWalkPath(route, legPath);
            current = sourcePosition;

            var destinationPosition = NodeToPosition(destinationNode);
            route.Steps.Add(
                new NavigationRouteStep
                {
                    Type = "teleport",
                    Position = destinationPosition,
                    Source = sourcePosition,
                    Npc = teleport.Npc ?? string.Empty,
                    Dest = (uint)(teleport.Dest ?? 0),
                }
            );
            route.Points.Add(destinationPosition);
            current = destinationPosition;
        }

        if (!TryFindWalkPath(current, target, out var finalLeg))
            return false;
        AppendWalkPath(route, finalLeg);
        result = route;
        return true;
    }

    private static bool TryFindWalkPath(Position start, Position target, out NavMeshPathfinder.PathResult path)
    {
        var startOffset = new Vector3(start.XOffset, start.ZOffset, start.YOffset);
        var endOffset = new Vector3(target.XOffset, target.ZOffset, target.YOffset);
        return NavMeshPathfinder.TryFindPath(start.Region.Id, startOffset, target.Region.Id, endOffset, out path);
    }

    private static void AppendWalkPath(NavigationRouteResult route, NavMeshPathfinder.PathResult path)
    {
        foreach (var point in path.Points)
        {
            var position = new Position
            {
                Region = (Region)(ushort)point.Region,
                XOffset = point.Offset.X,
                YOffset = point.Offset.Z,
                ZOffset = point.Offset.Y,
            };
            route.Points.Add(position);
            route.Steps.Add(new NavigationRouteStep { Type = "walk", Position = position });
        }
        route.Distance += path.Length;
    }

    private static Position NodeToPosition(LinkageNode node) => new(node.X, node.Y, node.Region);

    private static bool EnsureLinkageLoaded()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "navigation_linkage.json");
        if (!File.Exists(path))
            return false;

        var writeTime = File.GetLastWriteTimeUtc(path);
        lock (SyncRoot)
        {
            if (_linkage != null && _loadedPath == path && _loadedWriteTime == writeTime)
                return true;

            try
            {
                var json = File.ReadAllText(path);
                var linkage = JsonSerializer.Deserialize<NavigationLinkage>(
                    json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                );
                if (linkage?.Nodes == null || linkage.Edges == null)
                    return false;

                var idToSid = new Dictionary<string, string>();
                var sidToNids = new Dictionary<string, List<string>>();
                foreach (var kvp in linkage.Nodes)
                {
                    var sid = GetSemanticName(kvp.Value.X, kvp.Value.Y, kvp.Value.Region);
                    idToSid[kvp.Key] = sid;
                    if (!sidToNids.TryGetValue(sid, out var ids))
                    {
                        ids = new List<string>();
                        sidToNids[sid] = ids;
                    }
                    ids.Add(kvp.Key);
                }

                var adjacency = new Dictionary<string, List<SemanticEdge>>();
                foreach (var edge in linkage.Edges.Values)
                {
                    if (
                        !idToSid.TryGetValue(edge.From, out var fromSid) || !idToSid.TryGetValue(edge.To, out var toSid)
                    )
                        continue;
                    if (!adjacency.TryGetValue(fromSid, out var edges))
                    {
                        edges = new List<SemanticEdge>();
                        adjacency[fromSid] = edges;
                    }
                    edges.Add(new SemanticEdge { ToSid = toSid, Edge = edge });
                    if (string.Equals(edge.Type, "walk", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!adjacency.TryGetValue(toSid, out var reverseEdges))
                        {
                            reverseEdges = new List<SemanticEdge>();
                            adjacency[toSid] = reverseEdges;
                        }
                        reverseEdges.Add(new SemanticEdge { ToSid = fromSid, Edge = edge });
                    }
                }

                _loadedPath = path;
                _loadedWriteTime = writeTime;
                _linkage = linkage;
                _idToSid = idToSid;
                _sidToNids = sidToNids;
                var bidirectional = new Dictionary<string, List<SemanticEdge>>();
                foreach (var pair in adjacency)
                    bidirectional[pair.Key] = new List<SemanticEdge>(pair.Value);
                foreach (var edge in linkage.Edges.Values)
                {
                    if (!string.Equals(edge.Type, "teleport", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (
                        !idToSid.TryGetValue(edge.From, out var fromSid) || !idToSid.TryGetValue(edge.To, out var toSid)
                    )
                        continue;
                    if (string.Equals(fromSid, toSid, StringComparison.Ordinal))
                        continue;
                    if (!bidirectional.TryGetValue(toSid, out var reverseEdges))
                    {
                        reverseEdges = new List<SemanticEdge>();
                        bidirectional[toSid] = reverseEdges;
                    }
                    var forward = adjacency[fromSid].FirstOrDefault(e => ReferenceEquals(e.Edge, edge));
                    if (forward == null)
                        continue;
                    reverseEdges.Add(
                        new SemanticEdge
                        {
                            ToSid = fromSid,
                            Edge = new LinkageEdge
                            {
                                From = edge.To,
                                To = edge.From,
                                Type = edge.Type,
                                Npc = edge.Npc,
                                Dest = edge.Dest,
                            },
                        }
                    );
                }
                _adjacency = adjacency;
                _adjacencyBidirectional = bidirectional;
                return true;
            }
            catch
            {
                _linkage = null;
                return false;
            }
        }
    }

    private static string GetSemanticName(float x, float y, ushort region) =>
        $"{(int)Math.Floor(x)}_{(int)Math.Floor(y)}_{region}";

    private static string GetNearestNodeId(Position position, double maxDistance)
    {
        string nearestId = null;
        var minDistance = double.MaxValue;
        foreach (var kvp in _linkage.Nodes)
        {
            var node = kvp.Value;
            var nodePosition = new Position(node.X, node.Y, node.Region);
            var distance = position.DistanceTo(nodePosition);
            if (distance >= minDistance)
                continue;
            minDistance = distance;
            nearestId = kvp.Key;
        }
        return minDistance <= maxDistance ? nearestId : null;
    }

    private static List<NodePathStep> FindNodePath(string startSid, string endSid, bool reverseTeleports)
    {
        var adjacency = reverseTeleports ? _adjacencyBidirectional : _adjacency;
        var openSet = new PriorityQueue<string, float>();
        var cameFrom = new Dictionary<string, (string PrevSid, LinkageEdge Edge)>();
        var gScore = new Dictionary<string, float> { [startSid] = 0f };
        openSet.Enqueue(startSid, Heuristic(startSid, endSid));

        while (openSet.Count > 0)
        {
            var current = openSet.Dequeue();
            if (current == endSid)
                return ReconstructPath(cameFrom, startSid, endSid);

            if (!adjacency.TryGetValue(current, out var edges))
                continue;

            var currentG = gScore[current];
            foreach (var edge in edges)
            {
                var neighbor = edge.ToSid;
                var tentative = currentG + EdgeWeight(edge.Edge);
                if (gScore.TryGetValue(neighbor, out var existing) && tentative >= existing)
                    continue;
                cameFrom[neighbor] = (current, edge.Edge);
                gScore[neighbor] = tentative;
                openSet.Enqueue(neighbor, tentative + Heuristic(neighbor, endSid));
            }
        }
        return null;
    }

    private static float Heuristic(string aSid, string bSid)
    {
        if (!_sidToNids.TryGetValue(aSid, out var aIds) || !_sidToNids.TryGetValue(bSid, out var bIds))
            return 0;
        var nodeA = _linkage.Nodes[aIds[0]];
        var nodeB = _linkage.Nodes[bIds[0]];
        if (nodeA.Region != nodeB.Region)
            return 0;
        return (float)
            new Position(nodeA.X, nodeA.Y, nodeA.Region).DistanceTo(new Position(nodeB.X, nodeB.Y, nodeB.Region));
    }

    private static float EdgeWeight(LinkageEdge edge)
    {
        if (string.Equals(edge.Type, "teleport", StringComparison.OrdinalIgnoreCase))
            return 100f;
        var from = _linkage.Nodes[edge.From];
        var to = _linkage.Nodes[edge.To];
        return (float)new Position(from.X, from.Y, from.Region).DistanceTo(new Position(to.X, to.Y, to.Region));
    }

    private static List<NodePathStep> ReconstructPath(
        Dictionary<string, (string PrevSid, LinkageEdge Edge)> cameFrom,
        string startSid,
        string endSid
    )
    {
        var path = new List<NodePathStep>();
        var current = endSid;
        while (cameFrom.TryGetValue(current, out var entry))
        {
            var node = _linkage.Nodes[_sidToNids[current][0]];
            path.Insert(
                0,
                new NodePathStep
                {
                    NodeId = _sidToNids[current][0],
                    Position = new Position(node.X, node.Y, node.Region),
                    Edge = entry.Edge,
                }
            );
            current = entry.PrevSid;
        }
        var startNode = _linkage.Nodes[_sidToNids[startSid][0]];
        path.Insert(
            0,
            new NodePathStep
            {
                NodeId = _sidToNids[startSid][0],
                Position = new Position(startNode.X, startNode.Y, startNode.Region),
                Edge = new LinkageEdge { Type = "walk" },
            }
        );
        return path;
    }
}
