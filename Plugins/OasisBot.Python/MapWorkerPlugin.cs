using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OasisBot.Python.API;
using RSBot.Core;
using RSBot.Core.Client;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.Plugins;
using RSBot.NavMeshApi;
using RSBot.NavMeshApi.Cells;
using RSBot.NavMeshApi.Dungeon;
using RSBot.NavMeshApi.Mathematics;
using RSBot.NavMeshApi.Terrain;

namespace OasisBot.Python
{
    public class MapWorkerPlugin : IPlugin, IWorkerCommandHandler
    {
        private const double MaxEntityDistance = 600.0;

        public string InternalName => "OasisBot.MapWorker";

        public void Initialize() { }

        public void OnLoadCharacter() { }

        public bool CanHandleWorkerCommand(string command)
        {
            var text = (command ?? string.Empty).Trim();
            return text.Equals("map-state", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-move ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-path ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-teleport ", StringComparison.OrdinalIgnoreCase)
                || text.Equals("map-stop", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-navmesh ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-return-point ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-npc-open ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-npc-buy ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-npc-storage ", StringComparison.OrdinalIgnoreCase);
        }

        public Task<WorkerCommandResult> HandleWorkerCommandAsync(string command, CancellationToken cancellationToken)
        {
            return Task.FromResult(Handle(command));
        }

        private static WorkerCommandResult Handle(string command)
        {
            var text = (command ?? string.Empty).Trim();
            if (text.Equals("map-state", StringComparison.OrdinalIgnoreCase))
                return HandleState();

            if (text.Equals("map-stop", StringComparison.OrdinalIgnoreCase))
            {
                NavigationMover.Stop();
                return new WorkerCommandResult { Success = true, Data = new { stopped = true } };
            }

            if (text.StartsWith("map-move ", StringComparison.OrdinalIgnoreCase))
                return HandleMove(text);

            if (text.StartsWith("map-path ", StringComparison.OrdinalIgnoreCase))
                return HandlePath(text);

            if (text.StartsWith("map-teleport ", StringComparison.OrdinalIgnoreCase))
                return HandleTeleport(text);

            if (text.StartsWith("map-navmesh ", StringComparison.OrdinalIgnoreCase))
                return HandleNavmesh(text);

            if (text.StartsWith("map-return-point ", StringComparison.OrdinalIgnoreCase))
                return HandleReturnPoint(text);

            if (text.StartsWith("map-npc-open ", StringComparison.OrdinalIgnoreCase))
                return HandleNpcOpen(text);

            if (text.StartsWith("map-npc-buy ", StringComparison.OrdinalIgnoreCase))
                return HandleNpcBuy(text);

            if (text.StartsWith("map-npc-storage ", StringComparison.OrdinalIgnoreCase))
                return HandleNpcStorage(text);

            return Failure($"Unknown map command '{command}'.");
        }

        private static WorkerCommandResult HandleState()
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var player = Game.Player;
            var position = player.Position;
            var playerX = position.X;
            var playerY = position.Y;

            var entities = new List<object>();

            if (SpawnManager.TryGetEntities<SpawnedMonster>(out var monsters))
            {
                foreach (var monster in monsters)
                {
                    if (monster?.Record == null)
                        continue;
                    var distance = monster.DistanceToPlayer;
                    if (distance > MaxEntityDistance)
                        continue;
                    entities.Add(
                        new
                        {
                            Uid = monster.UniqueId,
                            Category = "monster",
                            Name = monster.Record.GetRealName(),
                            Servername = monster.Record.CodeName,
                            Model = monster.Id,
                            X = monster.Position.X,
                            Y = monster.Position.Y,
                            Z = monster.Position.ZOffset,
                            Region = monster.Position.Region.Id,
                            SectorX = monster.Position.Region.X,
                            SectorY = monster.Position.Region.Y,
                            Level = monster.Record.Level,
                            Hp = monster.Health,
                            MaxHp = monster.MaxHealth,
                            Rarity = monster.Rarity.GetName(),
                            IsUnique = monster.Rarity == MonsterRarity.Unique
                                || monster.Rarity == MonsterRarity.Unique2
                                || monster.Rarity == MonsterRarity.UniqueParty
                                || monster.Rarity == MonsterRarity.Unique2Party,
                            Distance = distance,
                        }
                    );
                }
            }

            if (SpawnManager.TryGetEntities<SpawnedNpcNpc>(out var npcs))
            {
                foreach (var npc in npcs)
                {
                    if (npc?.Record == null)
                        continue;
                    var distance = npc.DistanceToPlayer;
                    if (distance > MaxEntityDistance)
                        continue;
                    var links = GetTeleportLinks(npc);
                    var isTeleporter = links.Count > 0;
                    entities.Add(
                        new
                        {
                            Uid = npc.UniqueId,
                            Category = isTeleporter ? "teleporter" : "npc",
                            Name = npc.Record.GetRealName(),
                            Servername = npc.Record.CodeName,
                            Model = npc.Id,
                            X = npc.Position.X,
                            Y = npc.Position.Y,
                            Z = npc.Position.ZOffset,
                            Region = npc.Position.Region.Id,
                            SectorX = npc.Position.Region.X,
                            SectorY = npc.Position.Region.Y,
                            Level = npc.Record.Level,
                            npc.Health,
                            MaxHp = npc.Record.MaxHealth,
                            Rarity = string.Empty,
                            IsUnique = false,
                            Distance = distance,
                            Role = isTeleporter ? "Teleporter" : "NPC",
                            Links = links,
                        }
                    );
                }
            }

            if (SpawnManager.TryGetEntities<SpawnedPortal>(out var portals))
            {
                foreach (var portal in portals)
                {
                    if (portal?.Record == null)
                        continue;
                    var distance = portal.DistanceToPlayer;
                    if (distance > MaxEntityDistance)
                        continue;
                    var links = GetTeleportLinks(portal);
                    entities.Add(
                        new
                        {
                            Uid = portal.UniqueId,
                            Category = "teleporter",
                            Name = portal.Record.GetRealName(),
                            Servername = portal.Record.CodeName,
                            Model = portal.Id,
                            X = portal.Position.X,
                            Y = portal.Position.Y,
                            Z = portal.Position.ZOffset,
                            Region = portal.Position.Region.Id,
                            SectorX = portal.Position.Region.X,
                            SectorY = portal.Position.Region.Y,
                            Level = portal.Record.Level,
                            portal.Health,
                            MaxHp = portal.Record.MaxHealth,
                            Rarity = string.Empty,
                            IsUnique = false,
                            Distance = distance,
                            Role = "Portal",
                            Links = links,
                        }
                    );
                }
            }

            var destination = player.Movement.HasDestination
                ? new
                {
                    X = player.Movement.Destination.X,
                    Y = player.Movement.Destination.Y,
                    Z = player.Movement.Destination.ZOffset,
                    Region = player.Movement.Destination.Region.Id,
                }
                : null;

            var dungeonName = string.Empty;
            var floorName = string.Empty;
            if (position.Region.IsDungeon)
            {
                try
                {
                    if (
                        position.TryGetNavMeshTransform(out var transform)
                        && transform.Instance is NavMeshInstBlock dungeonBlock
                        && dungeonBlock.Parent is NavMeshDungeon dungeon
                    )
                    {
                        dungeonName = RegionInfoManager.GetDungeonName(position.Region) ?? string.Empty;
                        if (dungeon.FloorStringIDs.TryGetValue(dungeonBlock.FloorIndex, out var floor))
                            floorName = floor ?? string.Empty;
                    }
                }
                catch
                {
                    // Best effort: the map still shows entities without a dungeon background.
                }
            }

            object trainingArea = null;
            var activeArea = PlayerConfig.Profile?.Training?.Areas?.Find(area => area.IsActive);
            if (activeArea != null)
            {
                var areaPosition = new Position((Region)activeArea.Region, activeArea.X, activeArea.Y, activeArea.Z);
                trainingArea = new
                {
                    activeArea.Name,
                    X = areaPosition.X,
                    Y = areaPosition.Y,
                    Z = areaPosition.ZOffset,
                    Region = activeArea.Region,
                    activeArea.Radius,
                };
            }

            var scriptRoute = new List<object>();
            if (ScriptManager.Running && ScriptManager.Commands != null)
            {
                foreach (var scriptPosition in ScriptManager.GetWalkScript())
                {
                    scriptRoute.Add(
                        new
                        {
                            X = scriptPosition.X,
                            Y = scriptPosition.Y,
                            Z = scriptPosition.ZOffset,
                            Region = scriptPosition.Region.Id,
                        }
                    );
                }
            }

            return new WorkerCommandResult
            {
                Success = true,
                Data = new
                {
                    Player = new
                    {
                        player.UniqueId,
                        Name = player.Name ?? string.Empty,
                        X = playerX,
                        Y = playerY,
                        Z = position.ZOffset,
                        Region = position.Region.Id,
                        SectorX = position.Region.X,
                        SectorY = position.Region.Y,
                        RegionName = GetRegionName(position.Region.Id),
                        player.Level,
                        Hp = player.Health,
                        MaxHp = player.MaximumHealth,
                        Angle = player.Movement.Angle,
                        InAction = player.InAction,
                        Moving = player.Movement.Moving,
                        Destination = destination,
                    },
                    Entities = entities,
                    NavigationMoving = NavigationMover.IsMoving,
                    IsDungeon = position.Region.IsDungeon,
                    DungeonName = dungeonName,
                    FloorName = floorName,
                    TrainingArea = trainingArea,
                    ScriptRoute = scriptRoute,
                    ScriptRunning = ScriptManager.Running,
                },
            };
        }

        private static List<object> GetTeleportLinks(SpawnedBionic entity)
        {
            var links = new List<object>();
            List<RefTeleportLink> sourceLinks = null;

            if (entity is SpawnedPortal portal && portal.Links != null && portal.Links.Count > 0)
            {
                sourceLinks = portal.Links;
            }
            else
            {
                var teleport = Game.ReferenceManager.TeleportData.FirstOrDefault(t =>
                    t.AssocRefObjId == entity.Id && t.GenRegionID == entity.Position.Region.Id
                ) ?? Game.ReferenceManager.TeleportData.FirstOrDefault(t => t.AssocRefObjId == entity.Id);
                if (teleport != null)
                    sourceLinks = teleport.GetLinks();
            }

            if (sourceLinks == null)
                return links;

            foreach (var link in sourceLinks)
            {
                var target = link.Target;
                if (target == null)
                    continue;
                var targetPos = target.GetPosition();
                links.Add(
                    new
                    {
                        TargetId = target.ID,
                        Zone = target.ZoneName,
                        ZoneCode = target.ZoneName128,
                        Region = target.GenRegionID,
                        RegionName = GetRegionName(target.GenRegionID),
                        X = targetPos.X,
                        Y = targetPos.Y,
                        Z = targetPos.ZOffset,
                        Fee = link.Fee,
                    }
                );
            }

            return links;
        }

        private static string GetRegionName(ushort regionId)
        {
            var code = Game.ReferenceManager.GetRefRegionCode(regionId);
            var name = code?.GetRealName();
            if (!string.IsNullOrWhiteSpace(name) && name != regionId.ToString())
                return name;

            var translated = Game.ReferenceManager.GetTranslation(regionId.ToString());
            return string.IsNullOrWhiteSpace(translated) || translated == regionId.ToString()
                ? $"Region {regionId}"
                : translated;
        }

        private static WorkerCommandResult HandleMove(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5)
                return Failure("Map move requires a mode, x, y, and region.");

            var mode = parts[1];
            if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
                return Failure("Invalid target X coordinate.");
            if (!float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                return Failure("Invalid target Y coordinate.");
            if (!ushort.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var region))
                return Failure("Invalid target region.");

            if (mode.Equals("navlink", StringComparison.OrdinalIgnoreCase))
            {
                return NavigationMover.StartMove(x, y, region, out var error)
                    ? new WorkerCommandResult { Success = true, Data = new { started = true, mode = "navlink" } }
                    : Failure(error);
            }

            if (
                mode.Equals("no-teleport", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("walk", StringComparison.OrdinalIgnoreCase)
            )
            {
                return NavigationMover.StartMove(x, y, region, out var error, allowTeleport: false)
                    ? new WorkerCommandResult { Success = true, Data = new { started = true, mode = "no-teleport" } }
                    : Failure(error);
            }

            if (!mode.Equals("direct", StringComparison.OrdinalIgnoreCase))
                return Failure($"Unknown map movement mode '{mode}'.");

            return NavigationMover.StartDirectMove(x, y, region, out var directError)
                ? new WorkerCommandResult { Success = true, Data = new { started = true, mode = "direct" } }
                : Failure(directError);
        }

        private static WorkerCommandResult HandlePath(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
                return Failure("Map path requires x, y, and region.");

            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
                return Failure("Invalid target X coordinate.");
            if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                return Failure("Invalid target Y coordinate.");
            if (!ushort.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var region))
                return Failure("Invalid target region.");

            var allowTeleport = true;
            if (parts.Length >= 5)
            {
                var option = parts[4];
                if (
                    option.Equals("no-teleport", StringComparison.OrdinalIgnoreCase)
                    || option.Equals("noteleport", StringComparison.OrdinalIgnoreCase)
                    || option.Equals("walk", StringComparison.OrdinalIgnoreCase)
                )
                    allowTeleport = false;
            }

            if (!NavigationMover.TryBuildRoute(x, y, region, out var route, out _, allowTeleport))
                return Failure(
                    allowTeleport
                        ? "No navlink route was found to the requested position."
                        : "No walk-only navlink route was found to the requested position."
                );

            var steps = route
                .Select(step => new
                {
                    Type = step.Type,
                    X = step.Position.X,
                    Y = step.Position.Y,
                    Z = step.Position.ZOffset,
                    Region = step.Position.Region.Id,
                    Npc = step.Npc ?? string.Empty,
                    Dest = step.Dest,
                })
                .ToList();

            return new WorkerCommandResult { Success = true, Data = new { Steps = steps } };
        }

        private static WorkerCommandResult HandleNavmesh(string command)
        {
            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 4
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var worldX)
                || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var worldY)
                || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var radius)
            )
                return Failure("Map navmesh requires x, y, and radius.");

            radius = Math.Clamp(radius, 20f, 500f);
            var rawCells = new List<(float X1, float Y1, float X2, float Y2, bool Blocked)>();
            var minSectorX = Math.Max(0, (int)MathF.Floor((worldX - radius) / 192f) + 135);
            var maxSectorX = Math.Min(255, (int)MathF.Ceiling((worldX + radius) / 192f) + 135);
            var minSectorY = Math.Max(0, (int)MathF.Floor((worldY - radius) / 192f) + 92);
            var maxSectorY = Math.Min(127, (int)MathF.Ceiling((worldY + radius) / 192f) + 92);

            for (var sectorY = minSectorY; sectorY <= maxSectorY; sectorY++)
            {
                for (var sectorX = minSectorX; sectorX <= maxSectorX; sectorX++)
                {
                    var rid = new RID((byte)sectorX, (byte)sectorY);
                    if (!NavMeshManager.TryGetNavMesh(rid, out var mesh) || mesh is not NavMeshTerrain terrain)
                        continue;

                    var originX = (sectorX - 135) * 192f;
                    var originY = (sectorY - 92) * 192f;
                    foreach (var cell in terrain.Cells)
                    {
                        var rect = cell.RectangleF;
                        var x1 = originX + rect.Min.X / 10f;
                        var x2 = originX + rect.Max.X / 10f;
                        var y1 = originY + rect.Min.Y / 10f;
                        var y2 = originY + rect.Max.Y / 10f;
                        if (
                            x2 < worldX - radius
                            || x1 > worldX + radius
                            || y2 < worldY - radius
                            || y1 > worldY + radius
                        )
                            continue;

                        rawCells.Add((x1, y1, x2, y2, cell.IsBlocked));
                    }
                }
            }

            var cells = new List<object>();
            foreach (var row in rawCells.GroupBy(cell => (cell.Y1, cell.Y2, cell.Blocked)))
            {
                var ordered = row.OrderBy(cell => cell.X1).ToList();
                var current = ordered[0];
                for (var i = 1; i < ordered.Count; i++)
                {
                    var next = ordered[i];
                    if (next.X1 <= current.X2 + 0.05f)
                    {
                        current = (current.X1, current.Y1, Math.Max(current.X2, next.X2), current.Y2, current.Blocked);
                        continue;
                    }
                    cells.Add(
                        new
                        {
                            X1 = current.X1,
                            Y1 = current.Y1,
                            X2 = current.X2,
                            Y2 = current.Y2,
                            B = current.Blocked,
                        }
                    );
                    current = next;
                }
                cells.Add(
                    new
                    {
                        X1 = current.X1,
                        Y1 = current.Y1,
                        X2 = current.X2,
                        Y2 = current.Y2,
                        B = current.Blocked,
                    }
                );
            }

            return new WorkerCommandResult { Success = true, Data = new { Cells = cells } };
        }

        private static WorkerCommandResult HandleReturnPoint(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 2
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pointId)
                || pointId <= 0
            )
                return Failure("Map return point requires a valid point ID.");
            if (!Game.ReferenceManager.OptionalTeleports.ContainsKey(pointId))
                return Failure("Return point was not found.");

            var item = Game.Player.Inventory.GetItem(new TypeIdFilter(3, 3, 3, 3));
            if (item == null)
                return Failure("A reverse return scroll is required to teleport to a return point.");
            if (!item.UseTo(7, pointId))
                return Failure("The reverse return scroll could not be used.");

            return new WorkerCommandResult { Success = true, Data = new { teleporting = true, pointId } };
        }

        private static WorkerCommandResult HandleTeleport(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 3
                || !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var npcUid)
                || !uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetId)
                || targetId == 0
            )
                return Failure("Map teleport requires a valid NPC UID and target ID.");

            if (!SpawnManager.TryGetEntity<SpawnedBionic>(npcUid, out var entity) || entity == null)
                return Failure("The teleporter NPC is no longer nearby.");

            try
            {
                if (Game.SelectedEntity?.UniqueId != entity.UniqueId)
                    entity.TrySelect();
            }
            catch (Exception exception)
            {
                Log.Debug($"[Map] Could not select teleporter {npcUid}: {exception.Message}");
            }

            var packet = new Packet(0x705A);
            packet.WriteUInt(entity.UniqueId);
            packet.WriteByte(0x02);
            packet.WriteUInt(targetId);
            PacketManager.SendPacket(packet, PacketDestination.Server);

            return new WorkerCommandResult
            {
                Success = true,
                Data = new
                {
                    teleporting = true,
                    npcUid,
                    targetId,
                },
            };
        }

        private static WorkerCommandResult HandleNpcOpen(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                return Failure("Map NPC open requires a code and service.");

            return ShoppingManager.TryOpenNpcService(parts[1], parts[2], out var error)
                ? new WorkerCommandResult
                {
                    Success = true,
                    Data = new
                    {
                        opened = true,
                        code = parts[1],
                        service = parts[2],
                    },
                }
                : Failure(error);
        }

        private static WorkerCommandResult HandleNpcBuy(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 5
                || !byte.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tab)
                || !byte.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var slot)
                || !ushort.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount)
                || amount == 0
            )
                return Failure("Map NPC buy requires code, tab, slot, and amount.");

            return ShoppingManager.TryPurchaseItem(parts[1], tab, slot, amount, out var error)
                ? new WorkerCommandResult
                {
                    Success = true,
                    Data = new
                    {
                        bought = true,
                        code = parts[1],
                        tab,
                        slot,
                        amount,
                    },
                }
                : Failure(error);
        }

        private static WorkerCommandResult HandleNpcStorage(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 4
                || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sourceSlot)
            )
                return Failure("Map NPC storage requires code, direction, and a source slot.");

            var direction = parts[2].Trim();
            bool withdraw;
            if (direction.Equals("withdraw", StringComparison.OrdinalIgnoreCase))
                withdraw = true;
            else if (direction.Equals("deposit", StringComparison.OrdinalIgnoreCase))
                withdraw = false;
            else
                return Failure($"Unknown storage direction '{direction}'.");

            var destinationSlot = -1;
            if (
                parts.Length >= 5
                && !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out destinationSlot)
            )
                return Failure("Invalid storage destination slot.");

            return ShoppingManager.TryTransferStorageItem(
                parts[1],
                withdraw,
                sourceSlot,
                destinationSlot,
                out var error
            )
                ? new WorkerCommandResult
                {
                    Success = true,
                    Data = new
                    {
                        moved = true,
                        code = parts[1],
                        direction,
                        sourceSlot,
                        destinationSlot,
                    },
                }
                : Failure(error);
        }

        private static WorkerCommandResult Failure(string error)
        {
            return new WorkerCommandResult { Success = false, Error = error };
        }
    }
}
