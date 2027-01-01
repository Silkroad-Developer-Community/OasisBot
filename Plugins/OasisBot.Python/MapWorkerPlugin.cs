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
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.Plugins;
using RSBot.NavMeshApi.Dungeon;

namespace OasisBot.Python
{
    public class MapWorkerPlugin : IPlugin, IWorkerCommandHandler
    {
        private const double MaxEntityDistance = 600.0;
        private const int ActivityDurationMs = 2200;
        private const int ItemActivityDurationMs = 1600;

        private static readonly object ActivitySync = new();
        private static readonly Dictionary<uint, (string Text, long ExpiresAt, long Id)> Activities = new();
        private static long _activitySequence;

        public string InternalName => "OasisBot.MapWorker";

        public void Initialize()
        {
            EventManager.SubscribeEvent("OnEntitySkillCast", new Action<uint, uint, uint>(OnEntitySkillCast));
            EventManager.SubscribeEvent("OnPlayerUseItem", new Action<uint, string>(OnPlayerUseItem));
        }

        public void OnLoadCharacter() { }

        private static void OnEntitySkillCast(uint executorId, uint skillId, uint targetId)
        {
            if (executorId == 0 || skillId == 0)
                return;

            var record = Game.ReferenceManager?.GetRefSkill(skillId);
            var name = record?.GetRealName();
            if (string.IsNullOrWhiteSpace(name))
                name = record?.Basic_Code ?? $"Skill {skillId}";

            RecordActivity(executorId, $"Casting {name}", ActivityDurationMs);
        }

        private static void OnPlayerUseItem(uint itemId, string itemName)
        {
            var uid = Game.Player?.UniqueId ?? 0;
            if (uid == 0)
                return;

            var name = string.IsNullOrWhiteSpace(itemName) ? $"Item {itemId}" : itemName;
            RecordActivity(uid, $"Using {name}", ItemActivityDurationMs);
        }

        private static void RecordActivity(uint uid, string text, int durationMs)
        {
            if (uid == 0 || string.IsNullOrWhiteSpace(text))
                return;

            var now = Environment.TickCount64;
            var expires = now + durationMs;
            lock (ActivitySync)
            {
                Activities[uid] = (text, expires, ++_activitySequence);
                if (Activities.Count > 256)
                {
                    var stale = Activities.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToList();
                    foreach (var key in stale)
                        Activities.Remove(key);
                }
            }
        }

        private static (string Text, long Id) GetActivity(uint uid)
        {
            if (uid == 0)
                return (string.Empty, 0);

            var now = Environment.TickCount64;
            lock (ActivitySync)
            {
                if (!Activities.TryGetValue(uid, out var activity))
                    return (string.Empty, 0);
                if (activity.ExpiresAt <= now)
                {
                    Activities.Remove(uid);
                    return (string.Empty, 0);
                }
                return (activity.Text, activity.Id);
            }
        }

        private static string GetActivityText(uint uid) => GetActivity(uid).Text;

        private static long GetActivityId(uint uid) => GetActivity(uid).Id;

        public bool CanHandleWorkerCommand(string command)
        {
            var text = (command ?? string.Empty).Trim();
            return text.Equals("map-state", StringComparison.OrdinalIgnoreCase)
                || text.Equals("map-player-details", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-entity-details ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-move ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-path ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-teleport ", StringComparison.OrdinalIgnoreCase)
                || text.Equals("map-stop", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-return-point ", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("map-set-return-point ", StringComparison.OrdinalIgnoreCase)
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

            if (text.Equals("map-player-details", StringComparison.OrdinalIgnoreCase))
                return HandlePlayerDetails();

            if (text.StartsWith("map-entity-details ", StringComparison.OrdinalIgnoreCase))
                return HandleEntityDetails(text);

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

            if (text.StartsWith("map-return-point ", StringComparison.OrdinalIgnoreCase))
                return HandleReturnPoint(text);

            if (text.StartsWith("map-set-return-point ", StringComparison.OrdinalIgnoreCase))
                return HandleSetReturnPoint(text);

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
                            Activity = GetActivityText(monster.UniqueId),
                            ActivityId = GetActivityId(monster.UniqueId),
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
                            Marker = monster.Marker,
                            AvatarIndex = monster.AvatarIndex,
                            IsUnique = monster.Rarity == MonsterRarity.Unique
                                || monster.Rarity == MonsterRarity.Unique2
                                || monster.Rarity == MonsterRarity.UniqueParty
                                || monster.Rarity == MonsterRarity.Unique2Party,
                            Distance = distance,
                            TargetId = monster.TargetId,
                            AttackingPlayer = monster.AttackingPlayer,
                            LifeState = monster.State.LifeState.ToString(),
                            MotionState = monster.State.MotionState.ToString(),
                            BodyState = monster.State.BodyState.ToString(),
                            BattleState = monster.State.BattleState.ToString(),
                            BadEffect = monster.BadEffect.ToString(),
                            ActualSpeed = monster.ActualSpeed,
                            Moving = monster.Movement.Moving,
                            HasDestination = monster.Movement.HasDestination,
                            Race = monster.Race.ToString(),
                            Gender = monster.Gender.ToString(),
                            GuildName = monster.GuildName ?? string.Empty,
                        }
                    );
                }
            }

            if (SpawnManager.TryGetEntities<SpawnedPlayer>(out var players))
            {
                foreach (var spawnedPlayer in players)
                {
                    if (spawnedPlayer?.Record == null)
                        continue;
                    var distance = spawnedPlayer.DistanceToPlayer;
                    if (distance > MaxEntityDistance)
                        continue;
                    entities.Add(
                        new
                        {
                            Uid = spawnedPlayer.UniqueId,
                            Category = "player",
                            Name = spawnedPlayer.Name ?? spawnedPlayer.Record.GetRealName(),
                            Activity = GetActivityText(spawnedPlayer.UniqueId),
                            ActivityId = GetActivityId(spawnedPlayer.UniqueId),
                            Servername = spawnedPlayer.Record.CodeName,
                            Model = spawnedPlayer.Id,
                            X = spawnedPlayer.Position.X,
                            Y = spawnedPlayer.Position.Y,
                            Z = spawnedPlayer.Position.ZOffset,
                            Region = spawnedPlayer.Position.Region.Id,
                            SectorX = spawnedPlayer.Position.Region.X,
                            SectorY = spawnedPlayer.Position.Region.Y,
                            Level = spawnedPlayer.Record.Level,
                            Hp = spawnedPlayer.Health,
                            MaxHp = spawnedPlayer.Record.MaxHealth,
                            Rarity = string.Empty,
                            IsUnique = false,
                            Distance = distance,
                            Role = "Player",
                            Race = spawnedPlayer.Race.ToString(),
                            Gender = spawnedPlayer.Gender.ToString(),
                            GuildName = spawnedPlayer.Guild?.Name ?? spawnedPlayer.GuildName ?? string.Empty,
                            TargetId = spawnedPlayer.TargetId,
                            LifeState = spawnedPlayer.State.LifeState.ToString(),
                            MotionState = spawnedPlayer.State.MotionState.ToString(),
                            BodyState = spawnedPlayer.State.BodyState.ToString(),
                            BattleState = spawnedPlayer.State.BattleState.ToString(),
                            BadEffect = spawnedPlayer.BadEffect.ToString(),
                            ActualSpeed = spawnedPlayer.ActualSpeed,
                            Moving = spawnedPlayer.Movement.Moving,
                            HasDestination = spawnedPlayer.Movement.HasDestination,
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
                            Activity = GetActivityText(npc.UniqueId),
                            ActivityId = GetActivityId(npc.UniqueId),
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
                            Activity = GetActivityText(portal.UniqueId),
                            ActivityId = GetActivityId(portal.UniqueId),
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
                            OwnerName = portal.OwnerName ?? string.Empty,
                            OwnerUniqueId = portal.OwnerUniqueId,
                        }
                    );
                }
            }

            if (SpawnManager.TryGetEntities<SpawnedItem>(out var items))
            {
                foreach (var item in items)
                {
                    if (item?.Record == null)
                        continue;
                    var distance = item.Position.DistanceTo(player.Position);
                    if (distance > MaxEntityDistance)
                        continue;
                    entities.Add(
                        new
                        {
                            Uid = item.UniqueId,
                            Category = "item",
                            Name = item.Record.GetRealName(),
                            Servername = item.Record.CodeName,
                            Model = item.Id,
                            X = item.Position.X,
                            Y = item.Position.Y,
                            Z = item.Position.ZOffset,
                            Region = item.Position.Region.Id,
                            SectorX = item.Position.Region.X,
                            SectorY = item.Position.Region.Y,
                            Level = 0,
                            Hp = 0,
                            MaxHp = 0,
                            Rarity = item.Rarity.ToString(),
                            IsUnique = false,
                            Distance = distance,
                            Role = "Item",
                            Amount = item.Amount,
                            OptLevel = item.OptLevel,
                            OwnerName = item.OwnerName ?? string.Empty,
                            OwnerJid = item.OwnerJID,
                            HasOwner = item.HasOwner,
                        }
                    );
                }
            }

            if (SpawnManager.TryGetEntities<SpawnedCos>(out var cosEntities))
            {
                foreach (var cos in cosEntities)
                {
                    if (cos?.Record == null)
                        continue;
                    var distance = cos.DistanceToPlayer;
                    if (distance > MaxEntityDistance)
                        continue;
                    entities.Add(
                        new
                        {
                            Uid = cos.UniqueId,
                            Category = "cos",
                            Name = GetCosName(cos),
                            Activity = GetActivityText(cos.UniqueId),
                            ActivityId = GetActivityId(cos.UniqueId),
                            Servername = cos.Record.CodeName,
                            Model = cos.Id,
                            X = cos.Position.X,
                            Y = cos.Position.Y,
                            Z = cos.Position.ZOffset,
                            Region = cos.Position.Region.Id,
                            SectorX = cos.Position.Region.X,
                            SectorY = cos.Position.Region.Y,
                            Level = cos.Record.Level,
                            Hp = cos.Health,
                            MaxHp = cos.Record.MaxHealth,
                            Rarity = string.Empty,
                            IsUnique = false,
                            Distance = distance,
                            Role = "COS",
                            OwnerName = cos.OwnerName ?? string.Empty,
                            OwnerUniqueId = cos.OwnerUniqueId,
                            IsMount = IsMountedCos(cos),
                            GuildName = cos.GuildName ?? string.Empty,
                            TargetId = cos.TargetId,
                            BadEffect = cos.BadEffect.ToString(),
                            LifeState = cos.State.LifeState.ToString(),
                            MotionState = cos.State.MotionState.ToString(),
                            BattleState = cos.State.BattleState.ToString(),
                            Moving = cos.Movement.Moving,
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

            var scriptRunning = ScriptManager.Running;
            var scriptRoute = new List<object>();
            if (scriptRunning && ScriptManager.Commands != null)
            {
                var walkScript = ScriptManager.GetWalkScript(Math.Max(0, ScriptManager.CurrentLineIndex));
                if (walkScript != null && walkScript.Count > 0)
                {
                    foreach (var scriptPosition in walkScript)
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
            }

            var partyMembers = new List<object>();
            var party = Game.Party;
            if (party != null && party.IsInParty && party.Members != null)
            {
                List<PartyMember> memberList;
                lock (party.Members)
                    memberList = party.Members.ToList();

                foreach (var member in memberList)
                {
                    if (member == null)
                        continue;

                    var spawnedMember = member.Player;
                    var memberPosition =
                        member.Position.Region.Id != 0 ? member.Position : spawnedMember?.Position ?? default;
                    if (memberPosition.Region.Id == 0)
                        continue;

                    var hpPercent = ((member.HealthMana >> 4) & 0x0F) * 10;
                    var mpPercent = (member.HealthMana & 0x0F) * 10;
                    var isSelf =
                        !string.IsNullOrWhiteSpace(player.Name)
                        && string.Equals(member.Name, player.Name, StringComparison.OrdinalIgnoreCase);

                    partyMembers.Add(
                        new
                        {
                            member.MemberId,
                            UniqueId = spawnedMember?.UniqueId ?? 0,
                            Name = member.Name ?? spawnedMember?.Name ?? string.Empty,
                            member.Level,
                            Guild = member.Guild ?? string.Empty,
                            MasteryId1 = member.MasteryId1,
                            MasteryId2 = member.MasteryId2,
                            Mastery1Name = GetMasteryName(member.MasteryId1),
                            Mastery2Name = GetMasteryName(member.MasteryId2),
                            X = memberPosition.X,
                            Y = memberPosition.Y,
                            Z = memberPosition.ZOffset,
                            Region = memberPosition.Region.Id,
                            RegionName = GetRegionName(memberPosition.Region.Id),
                            IsLeader = party.Leader != null && party.Leader.MemberId == member.MemberId,
                            IsSelf = isSelf,
                            HpPercent = hpPercent,
                            MpPercent = mpPercent,
                            Activity = GetActivityText(spawnedMember?.UniqueId ?? 0),
                            ActivityId = GetActivityId(spawnedMember?.UniqueId ?? 0),
                            Spawned = spawnedMember != null,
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
                        Activity = GetActivityText(player.UniqueId),
                        ActivityId = GetActivityId(player.UniqueId),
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
                        Mp = player.Mana,
                        MaxMp = player.MaximumMana,
                        Angle = player.Movement.Angle,
                        InAction = player.InAction,
                        Moving = player.Movement.Moving,
                        Destination = destination,
                        TargetId = Game.SelectedEntity?.UniqueId ?? 0,
                    },
                    Entities = entities,
                    PartyMembers = partyMembers,
                    ServerName = Game.JoinedServer ?? string.Empty,
                    NavigationMoving = NavigationMover.IsMoving,
                    IsDungeon = position.Region.IsDungeon,
                    DungeonName = dungeonName,
                    FloorName = floorName,
                    TrainingArea = trainingArea,
                    ScriptRoute = scriptRoute,
                    ScriptRunning = scriptRunning,
                },
            };
        }

        private static WorkerCommandResult HandlePlayerDetails()
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            return new WorkerCommandResult { Success = true, Data = PlayerSnapshotBuilder.Build(Game.Player) };
        }

        private static WorkerCommandResult HandleEntityDetails(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !uint.TryParse(parts[1], out var uid))
                return Failure("A valid entity UID is required.");

            if (!SpawnManager.TryGetEntityIncludingMe(uid, out var entity) || entity == null)
                return Failure("The entity was not found nearby.");

            return new WorkerCommandResult { Success = true, Data = BuildEntityDetails(entity) };
        }

        private static object BuildEntityDetails(SpawnedEntity entity)
        {
            object playerInfo = null;
            if (entity is SpawnedPlayer player)
                playerInfo = BuildPlayerInfo(player);

            object talkInfo = null;
            if (entity is SpawnedNpc npc)
                talkInfo = BuildTalkInfo(npc.Talk);

            object bionicInfo = null;
            if (entity is SpawnedBionic bionic)
                bionicInfo = BuildBionicInfo(bionic);

            object monsterInfo = null;
            if (entity is SpawnedMonster monster)
            {
                monsterInfo = new
                {
                    Rarity = monster.Rarity.ToString(),
                    RarityName = monster.Rarity.GetName(),
                    monster.Marker,
                    monster.AvatarIndex,
                    monster.MaxHealth,
                    IsUnique = monster.Rarity == MonsterRarity.Unique
                        || monster.Rarity == MonsterRarity.Unique2
                        || monster.Rarity == MonsterRarity.UniqueParty
                        || monster.Rarity == MonsterRarity.Unique2Party,
                };
            }

            object links = null;
            if (entity is SpawnedBionic bionicEntity)
                links = GetTeleportLinks(bionicEntity);

            object itemInfo = null;
            if (entity is SpawnedItem item)
            {
                itemInfo = new
                {
                    ItemId = item.Id,
                    item.Amount,
                    item.OptLevel,
                    item.OwnerName,
                    item.OwnerJID,
                    item.HasOwner,
                    Rarity = item.Rarity.ToString(),
                };
            }

            object cosInfo = null;
            if (entity is SpawnedCos cos)
            {
                cosInfo = new
                {
                    cos.Name,
                    cos.OwnerName,
                    cos.OwnerUniqueId,
                    cos.GuildName,
                };
            }

            var codeName = entity is SpawnedItem itemEntity
                ? itemEntity.Record?.CodeName ?? string.Empty
                : entity.Record?.CodeName ?? string.Empty;

            return new
            {
                entity.UniqueId,
                Category = GetEntityCategory(entity),
                Name = GetEntityName(entity),
                entity.Id,
                Servername = codeName,
                X = entity.Position.X,
                Y = entity.Position.Y,
                Z = entity.Position.ZOffset,
                Region = entity.Position.Region.Id,
                SectorX = entity.Position.Region.X,
                SectorY = entity.Position.Region.Y,
                RegionName = GetRegionName(entity.Position.Region.Id),
                Distance = entity.Position.DistanceTo(Game.Player.Position),
                RecordInfo = BuildRecordInfo(entity),
                BionicInfo = bionicInfo,
                TalkInfo = talkInfo,
                PlayerInfo = playerInfo,
                MonsterInfo = monsterInfo,
                Links = links,
                ItemInfo = itemInfo,
                CosInfo = cosInfo,
            };
        }

        private static string GetEntityCategory(SpawnedEntity entity)
        {
            return entity switch
            {
                SpawnedPlayer => "player",
                SpawnedMonster => "monster",
                SpawnedPortal => "teleporter",
                SpawnedItem => "item",
                SpawnedCos => "cos",
                SpawnedNpc npc when GetTeleportLinks(npc).Count > 0 => "teleporter",
                SpawnedNpc => "npc",
                _ => "entity",
            };
        }

        private static bool IsMountedCos(SpawnedCos cos)
        {
            if (cos == null || cos.OwnerUniqueId == 0)
                return false;

            if (Game.Player != null && Game.Player.Vehicle?.UniqueId == cos.UniqueId)
                return true;

            if (
                SpawnManager.TryGetEntity<SpawnedPlayer>(cos.OwnerUniqueId, out var owner)
                && owner != null
                && owner.OnTransport
                && owner.TransportUniqueId == cos.UniqueId
            )
                return true;

            return false;
        }

        private static string GetCosName(SpawnedCos cos)
        {
            if (cos == null)
                return string.Empty;

            if (!string.IsNullOrWhiteSpace(cos.Name))
                return cos.Name;

            var record = cos.Record;
            if (record == null)
                return string.Empty;

            var realName = record.GetRealName();
            if (!string.IsNullOrWhiteSpace(realName))
                return realName;

            return record.CodeName ?? string.Empty;
        }

        private static string GetEntityName(SpawnedEntity entity)
        {
            return entity switch
            {
                SpawnedPlayer player => player.Name ?? player.Record?.GetRealName() ?? string.Empty,
                SpawnedCos cos => GetCosName(cos),
                SpawnedItem item => item.Record?.GetRealName() ?? entity.UniqueId.ToString(),
                _ => entity.Record?.GetRealName() ?? entity.UniqueId.ToString(),
            };
        }

        private static object BuildTalkInfo(NpcTalk talk)
        {
            if (talk == null)
                return null;

            return new
            {
                talk.Flag,
                CustomName = talk.CustomName ?? string.Empty,
                Options = talk.Options?.Select(value => (int)value).ToArray() ?? Array.Empty<int>(),
                OptionsRaw = talk.Options ?? Array.Empty<byte>(),
                talk.OptionFlags,
                talk.CustomType,
                talk.CustomId,
            };
        }

        private static object BuildBionicInfo(SpawnedBionic entity)
        {
            if (entity == null)
                return null;

            var buffs = new List<object>();
            foreach (var buff in entity.State.ActiveBuffs)
            {
                buffs.Add(
                    new
                    {
                        buff.Id,
                        buff.Token,
                        Name = buff.Record?.GetRealName() ?? buff.Id.ToString(),
                    }
                );
            }

            var attackers = new List<object>();
            try
            {
                var list = entity.GetAttackers();
                if (list != null)
                {
                    foreach (var attacker in list.Take(20))
                    {
                        if (attacker == null)
                            continue;
                        attackers.Add(new { attacker.UniqueId, Name = attacker.Record?.GetRealName() ?? string.Empty });
                    }
                }
            }
            catch
            {
                // Attackers are best effort while entities despawn.
            }

            object destination = null;
            if (entity.Movement.HasDestination)
            {
                var position = entity.Movement.Destination;
                destination = new
                {
                    X = position.X,
                    Y = position.Y,
                    Z = position.ZOffset,
                    Region = position.Region.Id,
                };
            }

            var sourcePosition = entity.Movement.Source;
            return new
            {
                TargetId = entity.TargetId,
                BadEffect = entity.BadEffect.ToString(),
                LifeState = entity.State.LifeState.ToString(),
                MotionState = entity.State.MotionState.ToString(),
                BodyState = entity.State.BodyState.ToString(),
                BattleState = entity.State.BattleState.ToString(),
                PvpState = entity.State.PvpState.ToString(),
                ScrollState = entity.State.ScrollState.ToString(),
                WalkSpeed = entity.State.WalkSpeed,
                RunSpeed = entity.State.RunSpeed,
                BerzerkSpeed = entity.State.BerzerkSpeed,
                ActualSpeed = entity.ActualSpeed,
                Moving = entity.Movement.Moving,
                HasDestination = entity.Movement.HasDestination,
                Destination = destination,
                HasSource = entity.Movement.HasSource,
                Source = new
                {
                    X = sourcePosition.X,
                    Y = sourcePosition.Y,
                    Z = sourcePosition.ZOffset,
                    Region = sourcePosition.Region.Id,
                },
                HasAngle = entity.Movement.HasAngle,
                Angle = entity.Movement.Angle,
                MovementType = entity.Movement.Type.ToString(),
                IsBehindObstacle = entity.IsBehindObstacle,
                IsInDungeon = entity.IsInDungeon,
                Attackers = attackers,
                Buffs = buffs,
            };
        }

        private static object BuildRecordInfo(SpawnedEntity entity)
        {
            var record = entity.Record;
            if (record == null)
                return null;

            return new
            {
                record.CodeName,
                Name = record.GetRealName(),
                record.TypeID1,
                record.TypeID2,
                record.TypeID3,
                record.TypeID4,
                record.Level,
                record.MaxHealth,
                record.MaxMP,
                Race = entity.Race.ToString(),
                Gender = entity.Gender.ToString(),
                record.IsEventMob,
                record.IsPandora,
                record.IsDimensionPillar,
                record.IsSummonFlower,
            };
        }

        private static object BuildPlayerInfo(SpawnedPlayer player)
        {
            if (player == null)
                return null;

            var equipment = new List<object>();
            if (player.Inventory != null)
            {
                foreach (var entry in player.Inventory)
                {
                    equipment.Add(
                        new
                        {
                            ItemId = entry.Key.ID,
                            Slot = entry.Key.GetEquipSlot(),
                            entry.Key.CodeName,
                            Name = entry.Key.GetRealName(),
                            Plus = (byte)entry.Value,
                        }
                    );
                }
            }

            var avatars = new List<object>();
            if (player.Avatars != null)
            {
                foreach (var entry in player.Avatars)
                {
                    avatars.Add(
                        new
                        {
                            ItemId = entry.Key.ID,
                            entry.Key.CodeName,
                            Name = entry.Key.GetRealName(),
                            Plus = (byte)entry.Value,
                        }
                    );
                }
            }

            object guild = null;
            if (player.Guild != null)
            {
                guild = new
                {
                    player.Guild.Name,
                    player.Guild.Id,
                    player.Guild.LastCrestRev,
                    player.Guild.IsFriendly,
                    Nickname = player.Guild.Member?.Nickname ?? string.Empty,
                    FortSiegeAuthority = player.Guild.Member?.FortSiegeAuthority.ToString() ?? string.Empty,
                    UnionId = player.Guild.Union?.Id ?? 0,
                    UnionLastCrestRev = player.Guild.Union?.LastCrestRev ?? 0,
                };
            }

            object stall = null;
            if (player.Stall != null)
            {
                stall = new
                {
                    player.Stall.Name,
                    player.Stall.DecorationId,
                    Decoration = player.Stall.Decoration?.GetRealName() ?? string.Empty,
                };
            }

            return new
            {
                Job = player.Job.ToString(),
                player.JobLevel,
                PvpState = player.PvpState.ToString(),
                PvpCape = player.PvpCape.ToString(),
                player.PKFlag,
                player.HwanLevel,
                player.Scale,
                AutoInvestExp = player.AutoInverstExp.ToString(),
                player.InCombat,
                player.OnTransport,
                player.TransportUniqueId,
                ScrollMode = player.ScrollMode.ToString(),
                InteractMode = player.InteractMode.ToString(),
                player.WearsJobSuite,
                player.InventorySize,
                player.AvatarInventorySize,
                Guild = guild,
                Stall = stall,
                Equipment = equipment,
                Avatars = avatars,
            };
        }

        private static string GetMasteryName(uint masteryId)
        {
            if (masteryId == 0)
                return string.Empty;

            try
            {
                return Game.ReferenceManager?.GetRefSkillMastery(masteryId)?.Name ?? masteryId.ToString();
            }
            catch
            {
                return masteryId.ToString();
            }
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

        private static WorkerCommandResult HandleSetReturnPoint(string command)
        {
            if (!Game.Ready || Game.Player == null)
                return Failure("The session is not connected to a character.");

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 2
                || !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var npcUid)
                || npcUid == 0
            )
                return Failure("Map set return point requires a valid NPC UID.");

            if (!SpawnManager.TryGetEntity<SpawnedBionic>(npcUid, out var entity) || entity == null)
                return Failure("The gate NPC is no longer nearby.");

            var packet = new Packet(0x7059);
            packet.WriteUInt(entity.UniqueId);
            PacketManager.SendPacket(packet, PacketDestination.Server);

            return new WorkerCommandResult
            {
                Success = true,
                Data = new { designated = true, npcUid = entity.UniqueId },
            };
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
