using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;

namespace RSBot.Core.Components;

public static class NavigationManager
{
    private const string LinkageUrl =
        "https://github.com/Silkroad-Developer-Community/Silkroad-NavLink/releases/latest/download/navigation_linkage.json.gz";
    private static readonly string LinkagePath = Path.Combine(Kernel.BasePath, "Data", "navigation_linkage.json");
    private const float TeleportAutoConnectMaxDistance = 100f;
    private static readonly object _linkageLock = new();
    private static NavigationLinkage _linkage;
    private static List<NodePathStep> _activePath;
    private static Position _targetPosition;
    private static List<NavigationObstacle> _obstacles;

    // Persisted metadata for logging after clearing heavy linkage data
    private static string _linkageVersion;
    private static string _linkageDate;
    private static string _linkageCopyright;
    private static string _linkageLicense;
    private static string _linkageMaintainer;
    private static string _linkageContributors;

    /// <summary>
    /// Loads the linkage data from the local file.
    /// </summary>
    public static bool LoadLinkageData()
    {
        lock (_linkageLock)
        {
            if (_linkage != null)
                return true;
        }

        try
        {
            if (!File.Exists(LinkagePath))
            {
                Log.Warn($"navigation linkage file not found at {LinkagePath}");
                return false;
            }

            Log.Notify("Loading navigation linkage data...");
            var json = File.ReadAllText(LinkagePath);

            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

            var linkage = JsonSerializer.Deserialize<NavigationLinkage>(json, options);

            if (linkage == null || linkage.Nodes == null || linkage.Edges == null)
            {
                Log.Error("Failed to parse navigation linkage data. Ensure both Nodes and Edges are present.");
                return false;
            }

            lock (_linkageLock)
            {
                if (_linkage != null)
                    return true;

                _linkage = linkage;

                // Persist metadata
                _linkageVersion = _linkage.Version;
                _linkageDate = _linkage.Date;
                _linkageCopyright = _linkage.Copyright;
                _linkageLicense = _linkage.License;
                _linkageMaintainer = _linkage.Maintainer;
                _linkageContributors = _linkage.Contributors;
            }

            Log.Notify($"Loaded {linkage.Nodes.Count} nodes and {linkage.Edges.Count} edges.");
            LogLinkageMetadata();

            return true;
        }
        catch (Exception e)
        {
            Log.Error($"Error loading navigation data: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Logs the linkage metadata.
    /// </summary>
    private static void LogLinkageMetadata()
    {
        lock (_linkageLock)
        {
            if (string.IsNullOrEmpty(_linkageVersion))
                return;

            Log.Notify($"[Navigation] Version: {_linkageVersion}");
            Log.Notify($"[Navigation] Date: {_linkageDate}");
            Log.Notify($"[Navigation] Copyright: {_linkageCopyright}");
            Log.Notify($"[Navigation] License: {_linkageLicense}");
            Log.Notify($"[Navigation] Maintainer: {_linkageMaintainer}");
            Log.Notify($"[Navigation] Contributors: {_linkageContributors}");
        }
    }

    /// <summary>
    /// Fetches the navigation data from the remote URL.
    /// </summary>
    public static async Task<bool> FetchRemoteLinkageData()
    {
        try
        {
            Log.Notify("Fetching navigation linkage data from GitHub...");
            using var client = new HttpClient();
            using var response = await client.GetAsync(LinkageUrl);
            response.EnsureSuccessStatusCode();

            using var responseStream = await response.Content.ReadAsStreamAsync();
            using var decompressedStream = new System.IO.Compression.GZipStream(
                responseStream,
                System.IO.Compression.CompressionMode.Decompress
            );
            using var reader = new StreamReader(decompressedStream);
            var json = await reader.ReadToEndAsync();

            if (string.IsNullOrWhiteSpace(json))
            {
                Log.Error("Fetched navigation data is empty.");
                return false;
            }

            // Validate JSON before saving
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            var linkage = JsonSerializer.Deserialize<NavigationLinkage>(json, options);

            if (linkage == null || linkage.Nodes == null || linkage.Edges == null)
            {
                Log.Error("Fetched navigation data is malformed. Validation failed.");
                return false;
            }

            var directory = Path.GetDirectoryName(LinkagePath);
            if (directory != null && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            // Use temporary file for safer replace
            var tempPath = LinkagePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, LinkagePath, true);

            Log.Notify("Successfully updated local navigation linkage data.");

            lock (_linkageLock)
            {
                _linkage = null; // Force reload
            }
            return LoadLinkageData();
        }
        catch (Exception e)
        {
            Log.Error($"Error fetching remote navigation data: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Gets the semantic name for a position.
    /// </summary>
    private static string GetSemanticName(float x, float y, ushort region)
    {
        return $"{(int)Math.Floor(x)}_{(int)Math.Floor(y)}_{region}";
    }

    /// <summary>
    /// Calculates a path to the target training area.
    /// </summary>
    public static bool CalculatePathToTrainingArea()
    {
        if (!LoadLinkageData())
        {
            Log.Notify("Local navigation data missing. Attempting to fetch from remote...");
            if (!FetchRemoteLinkageData().GetAwaiter().GetResult())
            {
                Log.Error("Could not find or download navigation linkage data.");
                return false;
            }
        }

        NavigationLinkage linkage;
        lock (_linkageLock)
        {
            linkage = _linkage;
            if (linkage == null)
                return false;
        }

        var currentArea = PlayerConfig.Profile.Training.Areas.Find(p => p.IsActive);
        if (currentArea == null)
        {
            Log.Error("No active training area found!");
            return false;
        }

        var targetPos = new Position(currentArea.Region, currentArea.X, currentArea.Y, currentArea.Z);

        var playerPos = Game.Player.Movement.Source;

        // 1. Semantic Mapping: Map every raw ID to its simplified "X_Y_R" semantic name.
        var idToSid = new Dictionary<string, string>();
        var sidToNids = new Dictionary<string, List<string>>();

        foreach (var kvp in linkage.Nodes)
        {
            var sid = GetSemanticName(kvp.Value.X, kvp.Value.Y, kvp.Value.Region);
            idToSid[kvp.Key] = sid;
            if (!sidToNids.ContainsKey(sid))
                sidToNids[sid] = new List<string>();
            sidToNids[sid].Add(kvp.Key);
        }

        var blockedNodeIds = GetBlockedGateNodeIds(linkage);
        var startNodeId = GetNearestNodeId(playerPos, linkage, blockedNodeIds);
        var endNodeId = GetNearestNodeId(targetPos, linkage, blockedNodeIds);

        if (startNodeId == null || endNodeId == null)
        {
            Log.Warn("Could not find suitable entry/exit nodes for pathfinding.");
            return false;
        }

        if (!idToSid.TryGetValue(startNodeId, out var startSid) || !idToSid.TryGetValue(endNodeId, out var endSid))
        {
            Log.Warn("Start or end node semantic mapping failed.");
            return false;
        }

        Log.Notify($"Pathfinding from {startSid} to {endSid}...");

        // 2. Build Adjacency in Semantic Space
        var adjSid = BuildAdjacency(linkage, idToSid, sidToNids, allowTeleport: true, blockedNodeIds);

        var path = FindPath(startSid, endSid, adjSid, sidToNids, linkage);

        if (path == null)
        {
            Log.Warn("No path found to training area.");
            return false;
        }

        lock (_linkageLock)
        {
            _activePath = path;
            _targetPosition = targetPos;
            _linkage = null; // Clear linkage data once path is cached to save memory
        }

        return true;
    }

    /// <summary>
    /// Calculates a navlink path between two arbitrary positions without changing the training path.
    /// </summary>
    public static bool TryCalculatePath(
        Position startPos,
        Position targetPos,
        out List<NodePathStep> path,
        bool allowTeleport = true
    )
    {
        path = null;

        if (!LoadLinkageData())
        {
            if (!FetchRemoteLinkageData().GetAwaiter().GetResult())
                return false;
        }

        NavigationLinkage linkage;
        lock (_linkageLock)
        {
            linkage = _linkage;
        }

        if (linkage?.Nodes == null || linkage.Edges == null)
            return false;

        var idToSid = new Dictionary<string, string>();
        var sidToNids = new Dictionary<string, List<string>>();

        foreach (var kvp in linkage.Nodes)
        {
            var sid = GetSemanticName(kvp.Value.X, kvp.Value.Y, kvp.Value.Region);
            idToSid[kvp.Key] = sid;
            if (!sidToNids.ContainsKey(sid))
                sidToNids[sid] = new List<string>();
            sidToNids[sid].Add(kvp.Key);
        }

        var blockedNodeIds = GetBlockedGateNodeIds(linkage);
        var startNodeId = GetNearestNodeId(startPos, linkage, blockedNodeIds);
        var endNodeId = GetNearestNodeId(targetPos, linkage, blockedNodeIds);
        if (startNodeId == null || endNodeId == null)
            return false;
        if (!idToSid.TryGetValue(startNodeId, out var startSid) || !idToSid.TryGetValue(endNodeId, out var endSid))
            return false;

        var adjSid = BuildAdjacency(linkage, idToSid, sidToNids, allowTeleport, blockedNodeIds);

        path = FindPath(startSid, endSid, adjSid, sidToNids, linkage);
        return path != null;
    }

    private static Dictionary<string, List<SemanticEdge>> BuildAdjacency(
        NavigationLinkage linkage,
        Dictionary<string, string> idToSid,
        Dictionary<string, List<string>> sidToNids,
        bool allowTeleport,
        HashSet<string> blockedNodeIds
    )
    {
        var adjSid = new Dictionary<string, List<SemanticEdge>>();
        var walkConnectedSids = new HashSet<string>();
        var teleportEndpointSids = new HashSet<string>();

        foreach (var edge in linkage.Edges.Values)
        {
            var isTeleport = string.Equals(edge.Type, "teleport", StringComparison.OrdinalIgnoreCase);
            if (isTeleport && !allowTeleport)
                continue;
            if (blockedNodeIds.Contains(edge.From) || blockedNodeIds.Contains(edge.To))
                continue;
            if (!idToSid.TryGetValue(edge.From, out var uSid) || !idToSid.TryGetValue(edge.To, out var vSid))
                continue;

            if (!adjSid.ContainsKey(uSid))
                adjSid[uSid] = new List<SemanticEdge>();
            adjSid[uSid].Add(new SemanticEdge { ToSid = vSid, EdgeData = edge });

            if (string.Equals(edge.Type, "walk", StringComparison.OrdinalIgnoreCase))
            {
                walkConnectedSids.Add(uSid);
                walkConnectedSids.Add(vSid);

                if (!adjSid.ContainsKey(vSid))
                    adjSid[vSid] = new List<SemanticEdge>();
                adjSid[vSid].Add(new SemanticEdge { ToSid = uSid, EdgeData = edge });
            }
            else if (isTeleport)
            {
                teleportEndpointSids.Add(uSid);
                teleportEndpointSids.Add(vSid);
            }
        }

        if (allowTeleport)
            AutoConnectTeleportEndpoints(linkage, sidToNids, adjSid, walkConnectedSids, teleportEndpointSids);

        return adjSid;
    }

    private static void AutoConnectTeleportEndpoints(
        NavigationLinkage linkage,
        Dictionary<string, List<string>> sidToNids,
        Dictionary<string, List<SemanticEdge>> adjSid,
        HashSet<string> walkConnectedSids,
        HashSet<string> teleportEndpointSids
    )
    {
        var candidatesByRegion = new Dictionary<ushort, List<string>>();
        foreach (var sid in walkConnectedSids)
        {
            var node = linkage.Nodes[sidToNids[sid][0]];
            if (!candidatesByRegion.TryGetValue(node.Region, out var candidates))
            {
                candidates = new List<string>();
                candidatesByRegion[node.Region] = candidates;
            }
            candidates.Add(sid);
        }

        var connectedCount = 0;
        var unresolvedCount = 0;
        foreach (var endpointSid in teleportEndpointSids)
        {
            if (walkConnectedSids.Contains(endpointSid))
                continue;

            var endpointNode = linkage.Nodes[sidToNids[endpointSid][0]];
            if (!candidatesByRegion.TryGetValue(endpointNode.Region, out var candidates) || candidates.Count == 0)
            {
                unresolvedCount++;
                continue;
            }

            var endpointPos = new Position(endpointNode.X, endpointNode.Y, endpointNode.Region);
            string bestSid = null;
            var bestDistance = float.MaxValue;

            foreach (var candidateSid in candidates)
            {
                var candidateNode = linkage.Nodes[sidToNids[candidateSid][0]];
                var candidatePos = new Position(candidateNode.X, candidateNode.Y, candidateNode.Region);
                var distance = (float)endpointPos.DistanceTo(candidatePos);
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                bestSid = candidateSid;
            }

            if (bestSid == null || bestDistance > TeleportAutoConnectMaxDistance)
            {
                unresolvedCount++;
                continue;
            }

            var connector = new LinkageEdge
            {
                From = sidToNids[endpointSid][0],
                To = sidToNids[bestSid][0],
                Type = "walk",
            };

            if (!adjSid.ContainsKey(endpointSid))
                adjSid[endpointSid] = new List<SemanticEdge>();
            adjSid[endpointSid].Add(new SemanticEdge { ToSid = bestSid, EdgeData = connector });

            if (!adjSid.ContainsKey(bestSid))
                adjSid[bestSid] = new List<SemanticEdge>();
            adjSid[bestSid].Add(new SemanticEdge { ToSid = endpointSid, EdgeData = connector });

            connectedCount++;
            Log.Debug($"[Navigation] Auto-connected teleport node {endpointSid} to {bestSid} ({bestDistance:0.0}m).");
        }

        if (connectedCount > 0 || unresolvedCount > 0)
            Log.Debug($"[Navigation] Teleport auto-connect: {connectedCount} linked, {unresolvedCount} left unlinked.");
    }

    private static string GetNearestNodeId(
        Position pos,
        NavigationLinkage linkage,
        HashSet<string> blockedNodeIds
    )
    {
        string nearestId = null;
        double minDistance = double.MaxValue;

        foreach (var kvp in linkage.Nodes)
        {
            if (blockedNodeIds.Contains(kvp.Key))
                continue;
            var node = kvp.Value;
            var nodePos = new Position(node.X, node.Y, node.Region);
            var dist = pos.DistanceTo(nodePos);

            if (dist < minDistance)
            {
                minDistance = dist;
                nearestId = kvp.Key;
            }
        }

        return minDistance < 1000 ? nearestId : null;
    }

    private static List<NodePathStep> FindPath(
        string startSid,
        string endSid,
        Dictionary<string, List<SemanticEdge>> adjSid,
        Dictionary<string, List<string>> sidToNids,
        NavigationLinkage linkage
    )
    {
        var openSet = new PriorityQueue<string, float>();
        var cameFrom = new Dictionary<string, (string PrevSid, LinkageEdge Edge)>();
        var gScore = new Dictionary<string, float>();
        var fScore = new Dictionary<string, float>();

        gScore[startSid] = 0;
        fScore[startSid] = Heuristic(startSid, endSid, sidToNids, linkage);
        openSet.Enqueue(startSid, fScore[startSid]);

        while (openSet.Count > 0)
        {
            var current = openSet.Dequeue();

            if (current == endSid)
                return ReconstructPath(cameFrom, startSid, current, sidToNids, linkage);

            if (!adjSid.ContainsKey(current))
                continue;

            foreach (var sEdge in adjSid[current])
            {
                var neighborSid = sEdge.ToSid;
                var tentativeGScore = gScore[current] + EdgeWeight(sEdge.EdgeData, linkage);

                if (!gScore.ContainsKey(neighborSid) || tentativeGScore < gScore[neighborSid])
                {
                    cameFrom[neighborSid] = (current, sEdge.EdgeData);
                    gScore[neighborSid] = tentativeGScore;
                    fScore[neighborSid] = tentativeGScore + Heuristic(neighborSid, endSid, sidToNids, linkage);
                    openSet.Enqueue(neighborSid, fScore[neighborSid]);
                }
            }
        }

        return null;
    }

    private static float Heuristic(
        string aSid,
        string bSid,
        Dictionary<string, List<string>> sidToNids,
        NavigationLinkage linkage
    )
    {
        var nodeA = linkage.Nodes[sidToNids[aSid][0]];
        var nodeB = linkage.Nodes[sidToNids[bSid][0]];

        if (nodeA.Region != nodeB.Region)
            return 0; // Cross-region: Use Dijkstra mode

        var posA = new Position(nodeA.X, nodeA.Y, nodeA.Region);
        var posB = new Position(nodeB.X, nodeB.Y, nodeB.Region);
        return (float)posA.DistanceTo(posB);
    }

    private static float EdgeWeight(LinkageEdge edge, NavigationLinkage linkage)
    {
        if (edge.Type == "teleport")
            return 100f;

        var from = linkage.Nodes[edge.From];
        var to = linkage.Nodes[edge.To];
        var posFrom = new Position(from.X, from.Y, from.Region);
        var posTo = new Position(to.X, to.Y, to.Region);
        return (float)posFrom.DistanceTo(posTo);
    }

    private static List<NodePathStep> ReconstructPath(
        Dictionary<string, (string PrevSid, LinkageEdge Edge)> cameFrom,
        string startSid,
        string endSid,
        Dictionary<string, List<string>> sidToNids,
        NavigationLinkage linkage
    )
    {
        var totalPath = new List<NodePathStep>();
        var current = endSid;

        while (cameFrom.ContainsKey(current))
        {
            var entry = cameFrom[current];
            var node = linkage.Nodes[sidToNids[current][0]];

            totalPath.Insert(
                0,
                new NodePathStep
                {
                    NodeId = sidToNids[current][0],
                    Position = new Position(node.X, node.Y, node.Region),
                    Edge = entry.Edge,
                }
            );
            current = entry.PrevSid;
        }

        var startNode = linkage.Nodes[sidToNids[startSid][0]];
        totalPath.Insert(
            0,
            new NodePathStep
            {
                NodeId = sidToNids[startSid][0],
                Position = new Position(startNode.X, startNode.Y, startNode.Region),
                Edge = new LinkageEdge { Type = "walk" },
            }
        );

        return totalPath;
    }

    private sealed class NavigationObstacle
    {
        public float X { get; init; }
        public float Y { get; init; }
        public float Radius { get; init; }
    }

    private static void EnsureObstacles()
    {
        if (_obstacles != null)
            return;

        var list = new List<NavigationObstacle>();
        var referenceManager = Game.ReferenceManager;
        var fileSystem = Game.MediaPk2;
        if (referenceManager == null || fileSystem == null)
        {
            _obstacles = list;
            return;
        }

        var buildings = new Dictionary<uint, (string Code, float X, float Y)>();
        if (
            fileSystem.TryGetFile(
                "server_dep\\silkroad\\textdata\\TeleportBuilding.txt",
                out var buildingFile
            )
            && buildingFile != null
        )
        {
            using var stream = buildingFile.OpenRead().GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, true);
            while (!reader.EndOfStream)
            {
                var line = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    continue;
                var parts = line.Split('\t');
                if (
                    parts.Length < 46
                    || parts[0] != "1"
                    || !uint.TryParse(parts[1], out var buildingId)
                    || !float.TryParse(
                        parts[43],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var x
                    )
                    || !float.TryParse(
                        parts[45],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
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
                var worldX = (sectorX - 135) * 192f + x / 10f;
                var worldY = (sectorY - 92) * 192f + y / 10f;
                buildings[buildingId] = (parts[2], worldX, worldY);
            }
        }

        foreach (var teleport in referenceManager.TeleportData)
        {
            if (teleport == null || teleport.AssocRefObjId == 0)
                continue;
            if (!buildings.TryGetValue(teleport.AssocRefObjId, out var building))
                continue;
            if (building.Code.IndexOf("GATE", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            list.Add(new NavigationObstacle { X = building.X, Y = building.Y, Radius = 11f });
        }

        _obstacles = list;
        if (list.Count > 0)
            Log.Debug($"[Navigation] Loaded {list.Count} gate obstacle(s) for node filtering.");
    }

    private static HashSet<string> GetBlockedGateNodeIds(NavigationLinkage linkage)
    {
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        EnsureObstacles();
        if (_obstacles.Count == 0 || linkage?.Nodes == null)
            return blocked;

        foreach (var entry in linkage.Nodes)
        {
            var node = entry.Value;
            if (node == null)
                continue;
            // Dungeon regions use raw local coordinates, keep their nodes untouched.
            if ((node.Region & 0x8000) != 0)
                continue;

            foreach (var obstacle in _obstacles)
            {
                var dx = node.X - obstacle.X;
                var dy = node.Y - obstacle.Y;
                if (dx * dx + dy * dy < obstacle.Radius * obstacle.Radius)
                {
                    blocked.Add(entry.Key);
                    if (blocked.Count <= 32)
                        Log.Debug(
                            $"[Navigation] Filtering gate node '{entry.Key}' at {node.X:0.0}, {node.Y:0.0}."
                        );
                    break;
                }
            }
        }

        return blocked;
    }

    /// <summary>
    /// Builds script commands that follow a navlink route from one position to another.
    /// </summary>
    public static bool TryBuildRouteCommands(
        Position startPos,
        Position targetPos,
        out List<string> commands,
        bool allowTeleport = true
    )
    {
        commands = new List<string>();
        if (!TryCalculatePath(startPos, targetPos, out var path, allowTeleport) || path == null)
            return false;

        var lastPos = startPos;
        foreach (var step in path)
        {
            if (step?.Edge == null)
                continue;

            if (string.Equals(step.Edge.Type, "teleport", StringComparison.OrdinalIgnoreCase))
            {
                if (step.Edge.Dest.GetValueOrDefault() > 0 && !string.IsNullOrWhiteSpace(step.Edge.Npc))
                {
                    commands.Add($"teleport {step.Edge.Npc} {step.Edge.Dest}");
                    lastPos = step.Position;
                }
                continue;
            }

            AddMoveCommands(commands, lastPos, step.Position);
            lastPos = step.Position;
        }

        AddMoveCommands(commands, lastPos, targetPos);
        return commands.Count > 0 || startPos.DistanceTo(targetPos) < 1;
    }

    /// <summary>
    /// Generates an RBS file from the calculated path.
    /// </summary>
    public static string GenerateRBSFile()
    {
        List<NodePathStep> activePath;
        Position targetPos;

        lock (_linkageLock)
        {
            if (_activePath == null || _activePath.Count == 0)
                return null;

            activePath = new List<NodePathStep>(_activePath);
            targetPos = _targetPosition;
            _activePath = null; // Clear path after generation
        }

        var fileName = $"dynamic_walk_{DateTime.Now:yyyyMMdd_HHmmss}.rbs";
        var dynamicScriptsDir = Path.Combine(ScriptManager.InitialDirectory, "Dynamic");

        if (!Directory.Exists(dynamicScriptsDir))
            Directory.CreateDirectory(dynamicScriptsDir);

        var filePath = Path.Combine(dynamicScriptsDir, fileName);
        var rbsLines = new List<string>();

        var lastPos = Game.Player.Movement.Source;

        foreach (var step in activePath)
        {
            if (step.Edge.Type == "teleport")
            {
                rbsLines.Add($"teleport {step.Edge.Npc} {step.Edge.Dest}");
                lastPos = step.Position;
            }
            else
            {
                AddMoveCommands(rbsLines, lastPos, step.Position);
                lastPos = step.Position;
            }
        }

        // Final link to the actual target position
        AddMoveCommands(rbsLines, lastPos, targetPos);

        File.WriteAllLines(filePath, rbsLines);
        Log.Notify($"Generated dynamic walk script: {fileName}");
        LogLinkageMetadata();

        return filePath;
    }

    /// <summary>
    /// Adds interpolated move commands to the list.
    /// </summary>
    private static void AddMoveCommands(List<string> rbsLines, Position start, Position end)
    {
        var distance = start.DistanceTo(end);
        if (distance < 1)
            return;

        if (distance <= 50)
        {
            rbsLines.Add($"move {end.XOffset} {end.YOffset} {end.ZOffset} {end.Region.X} {end.Region.Y}");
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
            rbsLines.Add(
                $"move {interpolatedPos.XOffset} {interpolatedPos.YOffset} {interpolatedPos.ZOffset} {interpolatedPos.Region.X} {interpolatedPos.Region.Y}"
            );
        }
    }

    private class SemanticEdge
    {
        public string ToSid { get; set; }
        public LinkageEdge EdgeData { get; set; }
    }
}

public class NodePathStep
{
    public string NodeId { get; set; }
    public Position Position { get; set; }
    public LinkageEdge Edge { get; set; }
}
