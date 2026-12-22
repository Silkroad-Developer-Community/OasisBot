using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;
using RSBot.Training.Bot;

namespace OasisBot.Python.API
{
    public static class NavigationMover
    {
        public sealed class RouteStep
        {
            public string Type { get; set; }
            public Position Position { get; set; }
            public Position? Source { get; set; }
            public string Npc { get; set; }
            public uint Dest { get; set; }
        }

        private static readonly object RouteLock = new();
        private static CancellationTokenSource _routeCts;
        private static volatile bool _moving;

        public static bool IsMoving => _moving;

        public static bool TryGetPath(
            float x,
            float y,
            ushort region,
            out List<NodePathStep> path,
            bool allowTeleport = true
        )
        {
            path = null;
            if (Game.Player == null)
                return false;

            Position target = new(x, y, region);
            return NavigationManager.TryCalculatePath(Game.Player.Position, target, out path, allowTeleport)
                && path != null;
        }

        public static bool TryBuildRoute(
            float x,
            float y,
            ushort region,
            out List<RouteStep> route,
            out Position targetPosition,
            bool allowTeleport = true
        )
        {
            route = null;
            targetPosition = default;
            if (!TryGetPath(x, y, region, out var path, allowTeleport))
                return false;

            targetPosition = new Position(x, y, region);
            route = BuildRoute(path, targetPosition);
            return route.Count > 0;
        }

        public static bool StartMove(float x, float y, ushort region, out string error, bool allowTeleport = true)
        {
            error = null;
            if (Game.Player == null || Kernel.Proxy == null)
            {
                error = "The session is not connected to a character.";
                return false;
            }

            try
            {
                if (!TryBuildRoute(x, y, region, out var route, out _, allowTeleport))
                {
                    error = allowTeleport
                        ? "No navlink route was found to the requested position."
                        : "No walk-only navlink route was found to the requested position.";
                    return false;
                }

                CancellationTokenSource cts;
                lock (RouteLock)
                {
                    _routeCts?.Cancel();
                    _routeCts?.Dispose();
                    cts = new CancellationTokenSource();
                    _routeCts = cts;
                    _moving = true;
                }

                Task.Run(() => ExecuteRoute(route, cts));
                return true;
            }
            catch (Exception exception)
            {
                error = $"Failed to start navlink movement: {exception.Message}";
                return false;
            }
        }

        public static bool StartDirectMove(float x, float y, ushort region, out string error)
        {
            error = null;
            if (Game.Player == null || Kernel.Proxy == null)
            {
                error = "The session is not connected to a character.";
                return false;
            }

            try
            {
                var target = new Position(x, y, region);
                var route = new List<RouteStep>();
                AddWalkSteps(route, Game.Player.Position, target);
                if (route.Count == 0)
                    return true;

                CancellationTokenSource cts;
                lock (RouteLock)
                {
                    _routeCts?.Cancel();
                    _routeCts?.Dispose();
                    cts = new CancellationTokenSource();
                    _routeCts = cts;
                    _moving = true;
                }

                Task.Run(() => ExecuteRoute(route, cts));
                return true;
            }
            catch (Exception exception)
            {
                error = $"Failed to start direct movement: {exception.Message}";
                return false;
            }
        }

        public static void Stop()
        {
            lock (RouteLock)
            {
                _routeCts?.Cancel();
                _routeCts?.Dispose();
                _routeCts = null;
                _moving = false;
            }
        }

        private static List<RouteStep> BuildRoute(List<NodePathStep> path, Position target)
        {
            var route = new List<RouteStep>();
            var current = Game.Player.Position;

            foreach (var step in path)
            {
                if (step?.Edge == null)
                    continue;

                if (string.Equals(step.Edge.Type, "teleport", StringComparison.OrdinalIgnoreCase))
                {
                    if (step.Edge.Dest.GetValueOrDefault() > 0 && !string.IsNullOrWhiteSpace(step.Edge.Npc))
                    {
                        route.Add(
                            new RouteStep
                            {
                                Type = "teleport",
                                Position = step.Position,
                                Source = current,
                                Npc = step.Edge.Npc,
                                Dest = (uint)step.Edge.Dest.Value,
                            }
                        );
                        current = step.Position;
                    }
                    continue;
                }

                AddWalkSteps(route, current, step.Position);
                current = step.Position;
            }

            AddWalkSteps(route, current, target);
            return route;
        }

        private static void AddWalkSteps(List<RouteStep> route, Position start, Position end)
        {
            var distance = start.DistanceTo(end);
            if (distance < 1)
                return;

            if (distance <= 50)
            {
                route.Add(new RouteStep { Type = "walk", Position = end });
                return;
            }

            var segments = (int)Math.Ceiling(distance / 50.0);
            for (var i = 1; i <= segments; i++)
            {
                var t = (float)i / segments;
                var x = start.X + (end.X - start.X) * t;
                var y = start.Y + (end.Y - start.Y) * t;
                var z = start.ZOffset + (end.ZOffset - start.ZOffset) * t;
                var region = t < 0.5f ? start.Region : end.Region;
                var position = new Position(x, y, region) { ZOffset = z };
                route.Add(new RouteStep { Type = "walk", Position = position });
            }
        }

        private static void ExecuteRoute(List<RouteStep> route, CancellationTokenSource cts)
        {
            var token = cts.Token;
            try
            {
                foreach (var step in route)
                {
                    if (token.IsCancellationRequested || Game.Player == null)
                        return;

                    if (step.Type == "teleport")
                    {
                        if (!ExecuteTeleportStep(step, token))
                        {
                            Log.Warn($"[Navigation] Teleport step via '{step.Npc}' failed or timed out.");
                            return;
                        }
                    }
                    else
                    {
                        if (!ExecuteWalkStep(step.Position, token))
                        {
                            Log.Warn("[Navigation] Walk step failed or timed out.");
                            return;
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception exception)
            {
                Log.Warn($"[Navigation] Movement failed: {exception.Message}");
            }
            finally
            {
                lock (RouteLock)
                {
                    if (ReferenceEquals(_routeCts, cts))
                    {
                        _routeCts = null;
                        _moving = false;
                    }
                }
                cts.Dispose();
            }
        }

        private static bool ExecuteWalkStep(Position target, CancellationToken token)
        {
            const int maxAttempts = 3;

            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                if (token.IsCancellationRequested || Game.Player == null)
                    return false;

                var player = Game.Player;
                var distance = player.Position.DistanceTo(target);
                if (distance <= 6)
                    return true;

                while (player.InAction && !token.IsCancellationRequested)
                    Thread.Sleep(100);

                if (!player.MoveTo(target, false))
                {
                    WaitOrCancel(400, token);
                    continue;
                }

                var timeoutMs = Math.Max(2500, (int)(distance * 90) + 3000);
                var startedAt = Environment.TickCount64;
                var arrived = false;
                while (!token.IsCancellationRequested)
                {
                    if (Game.Player == null)
                        return false;
                    if (Game.Player.Position.DistanceTo(target) <= 8)
                    {
                        arrived = true;
                        break;
                    }
                    if (Environment.TickCount64 - startedAt >= timeoutMs)
                        break;
                    Thread.Sleep(100);
                }

                if (arrived)
                    return true;
            }

            return false;
        }

        private static bool ExecuteTeleportStep(RouteStep step, CancellationToken token)
        {
            if (token.IsCancellationRequested || Game.Player == null)
                return false;

            var source = step.Source;
            var initialDistance =
                source.HasValue && Game.Player != null ? Game.Player.Position.DistanceTo(source.Value) : 0;
            var deadline =
                Environment.TickCount64 + Math.Max(45000, Math.Min(120000, (long)(initialDistance * 120) + 45000));
            var nextApproachAt = 0L;

            while (Environment.TickCount64 < deadline && !token.IsCancellationRequested)
            {
                if (
                    SpawnManager.TryGetEntity<SpawnedBionic>(
                        entity =>
                            entity?.Record != null
                            && string.Equals(entity.Record.CodeName, step.Npc, StringComparison.OrdinalIgnoreCase),
                        out var npc
                    )
                    && npc != null
                )
                {
                    var idleDeadline = Environment.TickCount64 + 5000;
                    while (
                        Environment.TickCount64 < idleDeadline
                        && !token.IsCancellationRequested
                        && Game.Player != null
                        && (Game.Player.Movement.Moving || Game.Player.InAction)
                    )
                        Thread.Sleep(100);

                    var selected = false;
                    try
                    {
                        selected = Game.SelectedEntity?.UniqueId == npc.UniqueId;
                        if (!selected)
                            selected = npc.TrySelect();
                    }
                    catch (Exception exception)
                    {
                        Log.Debug($"[Navigation] Could not select teleporter '{step.Npc}': {exception.Message}");
                    }

                    if (!selected)
                    {
                        if (Game.Player != null && npc.DistanceToPlayer > 6)
                        {
                            var playerPosition = Game.Player.Position;
                            var npcPosition = npc.Position;
                            var distance = playerPosition.DistanceTo(npcPosition);
                            var approach = npcPosition;
                            if (distance > 30)
                            {
                                var ratio = 30.0 / distance;
                                var x = (float)(playerPosition.X + (npcPosition.X - playerPosition.X) * ratio);
                                var y = (float)(playerPosition.Y + (npcPosition.Y - playerPosition.Y) * ratio);
                                var z = (float)(
                                    playerPosition.ZOffset + (npcPosition.ZOffset - playerPosition.ZOffset) * ratio
                                );
                                var region = ratio < 0.5 ? playerPosition.Region : npcPosition.Region;
                                approach = new Position(x, y, region) { ZOffset = z };
                            }

                            Game.Player.MoveTo(approach, false);
                            var moveDeadline = Environment.TickCount64 + 5000;
                            while (
                                Environment.TickCount64 < moveDeadline
                                && !token.IsCancellationRequested
                                && Game.Player != null
                                && Game.Player.Movement.Moving
                            )
                                Thread.Sleep(100);
                        }
                        else
                        {
                            Thread.Sleep(300);
                        }
                        continue;
                    }

                    Thread.Sleep(150);
                    var packet = new Packet(0x705A);
                    packet.WriteUInt(npc.UniqueId);
                    packet.WriteByte(0x02);
                    packet.WriteUInt(step.Dest);

                    var startPosition = Game.Player?.Position ?? default;
                    var startRegion = startPosition.Region.Id;
                    var sawLoading = false;
                    PacketManager.SendPacket(packet, PacketDestination.Server);

                    var teleportDeadline = Environment.TickCount64 + 20000;
                    while (Environment.TickCount64 < teleportDeadline && !token.IsCancellationRequested)
                    {
                        if (Game.Player == null)
                        {
                            Thread.Sleep(100);
                            continue;
                        }

                        if (!Game.Ready)
                            sawLoading = true;

                        if (Game.Ready)
                        {
                            var position = Game.Player.Position;
                            if (
                                sawLoading
                                || position.Region.Id != startRegion
                                || position.DistanceTo(startPosition) > 30
                                || position.DistanceTo(step.Position) <= 120
                            )
                                return true;
                        }

                        Thread.Sleep(100);
                    }

                    Log.Debug($"[Navigation] Teleport via '{step.Npc}' was not acknowledged; retrying.");
                    Thread.Sleep(500);
                    continue;
                }

                // The teleporter NPC may not be spawned yet because the player is still
                // outside its spawn range. Move toward the teleport source node while
                // continuing to poll for the NPC.
                if (source.HasValue && Game.Player != null && Environment.TickCount64 >= nextApproachAt)
                {
                    if (Game.Player.InAction)
                    {
                        Thread.Sleep(100);
                        continue;
                    }

                    var playerPosition = Game.Player.Position;
                    var distanceToSource = playerPosition.DistanceTo(source.Value);
                    if (distanceToSource > 6)
                    {
                        var approach = source.Value;
                        if (distanceToSource > 140)
                        {
                            var ratio = 140.0 / distanceToSource;
                            var x = (float)(playerPosition.X + (source.Value.X - playerPosition.X) * ratio);
                            var y = (float)(playerPosition.Y + (source.Value.Y - playerPosition.Y) * ratio);
                            var z = (float)(
                                playerPosition.ZOffset + (source.Value.ZOffset - playerPosition.ZOffset) * ratio
                            );
                            var region = ratio < 0.5 ? playerPosition.Region : source.Value.Region;
                            approach = new Position(x, y, region) { ZOffset = z };
                        }

                        Game.Player.MoveTo(approach, false);
                        nextApproachAt = Environment.TickCount64 + 500;
                    }
                }

                Thread.Sleep(100);
            }
            return false;
        }

        private static void WaitOrCancel(int milliseconds, CancellationToken token)
        {
            if (token.WaitHandle.WaitOne(milliseconds))
                throw new OperationCanceledException(token);
        }
    }
}
