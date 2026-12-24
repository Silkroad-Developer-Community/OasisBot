using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Quests;

namespace RSBot.Worker;

internal static class WorkerQuests
{
    private sealed class TargetLocation
    {
        public uint Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool HasPosition { get; set; }
        public ushort Region { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public double Distance { get; set; }
        public int SpawnCount { get; set; }
    }

    public static object CreateSnapshot()
    {
        var player = Game.Player;
        var questLog = player?.QuestLog;
        var activeQuests = questLog?.ActiveQuests?.Values ?? Enumerable.Empty<ActiveQuest>();
        var playerPosition = player?.Position ?? default;

        var quests = new List<object>();
        foreach (var activeQuest in activeQuests.OrderBy(quest => quest.Id))
        {
            var reference = activeQuest.Quest;
            var questCode = reference?.CodeName ?? string.Empty;
            var status = GetStatusText(activeQuest.Status);
            var objectives = new List<object>();
            if (activeQuest.Objectives != null)
            {
                foreach (var objective in activeQuest.Objectives)
                {
                    objectives.Add(
                        new
                        {
                            Id = objective.Id,
                            InProgress = objective.InProgress,
                            Name = Translate(objective.NameStrId),
                            NameCode = objective.NameStrId ?? string.Empty,
                            Tasks = objective.Tasks ?? Array.Empty<uint>(),
                        }
                    );
                }
            }

            var npcs = BuildNpcs(activeQuest, questCode, playerPosition, out var npcTarget);
            var monsters = BuildMonsters(questCode, playerPosition, out var monsterTarget);

            var rewardItems = new List<object>();
            if (reference?.RewardItems != null)
            {
                foreach (var rewardItem in reference.RewardItems)
                {
                    var rewardRecord = rewardItem.Item;
                    var optionalRecord = rewardItem.OptionalItem;
                    rewardItems.Add(
                        new
                        {
                            Item = rewardRecord?.GetRealName() ?? rewardItem.ItemCodeName ?? string.Empty,
                            ItemId = rewardRecord?.ID ?? 0,
                            OptionalItem = optionalRecord?.GetRealName() ?? rewardItem.OptionalItemCode ?? string.Empty,
                            OptionalItemId = optionalRecord?.ID ?? 0,
                            RewardType = rewardItem.RewardType,
                        }
                    );
                }
            }

            var reward = reference?.Reward;
            quests.Add(
                new
                {
                    Id = activeQuest.Id,
                    Name = GetQuestName(activeQuest),
                    CodeName = questCode,
                    Level = reference?.Level ?? (byte)0,
                    Status = status,
                    StatusCode = (byte)activeQuest.Status,
                    Type = (byte)activeQuest.Type,
                    RemainingTime = activeQuest.RemainingTime,
                    AchievementAmount = activeQuest.AchievementAmount,
                    RequiredShareParty = activeQuest.RequiredShareParty,
                    NoticeNpc = Translate(reference?.NoticeNPC),
                    Objectives = objectives,
                    Npcs = npcs,
                    NpcTarget = npcTarget,
                    Monsters = monsters,
                    MonsterTarget = monsterTarget,
                    Rewards = new
                    {
                        Gold = reward?.Gold ?? 0,
                        Exp = reward?.Exp ?? 0,
                        Sp = reward?.SP ?? 0,
                        SpExp = reward?.SPExp ?? 0,
                        Ap = reward?.AP ?? 0,
                        Selection = (reward?.ItemRewardType ?? 0) == 1,
                        ItemRewardType = reward?.ItemRewardType ?? (byte)0,
                        Items = rewardItems,
                    },
                }
            );
        }

        return new
        {
            Character = player?.Name ?? string.Empty,
            Quests = quests,
            CompletedCount = questLog?.CompletedQuests?.Length ?? 0,
        };
    }

    public static object CreateAvailableSnapshot()
    {
        var player = Game.Player;
        if (player == null)
            return new
            {
                Region = (ushort)0,
                RegionName = string.Empty,
                Quests = Array.Empty<object>(),
            };

        var origin = player.Position;
        var regionId = origin.Region.Id;
        var questLog = player.QuestLog;
        var activeIds = new HashSet<uint>(questLog?.ActiveQuests?.Keys ?? Enumerable.Empty<uint>());
        var completedIds = new HashSet<uint>(questLog?.CompletedQuests ?? Array.Empty<uint>());
        var quests = new List<object>();

        foreach (
            var reference in Game
                .ReferenceManager.QuestData.Values.OrderBy(quest => quest.Level)
                .ThenBy(quest => quest.ID)
        )
        {
            if (
                reference == null
                || reference.ID == 0
                || activeIds.Contains(reference.ID)
                || completedIds.Contains(reference.ID)
            )
                continue;

            var entries = new List<TargetLocation>();
            var seenIds = new HashSet<uint>();
            foreach (var npcCode in QuestTargetResolver.GetNpcCodes(reference.CodeName, false))
            {
                if (!QuestTargetResolver.TryGetCharacterIdByCodeName(npcCode, out var characterId))
                    continue;
                if (!seenIds.Add(characterId))
                    continue;
                if (
                    !QuestTargetResolver.TryGetNearestPositionInRegion(
                        characterId,
                        regionId,
                        origin,
                        out var position,
                        out var spawnCount
                    )
                )
                    continue;

                var npc = Game.ReferenceManager.GetRefObjChar(characterId);
                var name = Translate(npc?.NameStrID);
                if (string.IsNullOrWhiteSpace(name))
                    name = npc?.CodeName ?? npcCode;

                entries.Add(
                    new TargetLocation
                    {
                        Id = characterId,
                        Code = npc?.CodeName ?? npcCode,
                        Name = name,
                        HasPosition = true,
                        Region = position.Region.Id,
                        X = position.X,
                        Y = position.Y,
                        Z = position.ZOffset,
                        Distance = origin.Region.Id == 0 ? 0 : origin.DistanceTo(position),
                        SpawnCount = spawnCount,
                    }
                );
            }

            if (entries.Count == 0)
                continue;

            quests.Add(
                new
                {
                    Id = reference.ID,
                    Name = GetQuestName(reference),
                    CodeName = reference.CodeName ?? string.Empty,
                    Level = reference.Level,
                    Status = "Available",
                    StatusCode = (byte)0,
                    NoticeNpc = Translate(reference.NoticeNPC),
                    Npcs = entries,
                    NpcTarget = entries.OrderBy(entry => entry.Distance).FirstOrDefault(),
                }
            );
        }

        var regionName = Game.ReferenceManager?.GetRefRegionCode(regionId)?.GetRealName() ?? regionId.ToString();
        return new
        {
            Region = regionId,
            RegionName = regionName,
            Quests = quests,
        };
    }

    private static List<object> BuildNpcs(ActiveQuest activeQuest, string questCode, Position origin, out object target)
    {
        var results = new List<object>();
        var entries = new List<TargetLocation>();
        var seenIds = new HashSet<uint>();
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddNpc(RefObjChar npc)
        {
            if (npc == null)
                return;
            if (!seenIds.Add(npc.ID))
                return;
            if (!string.IsNullOrWhiteSpace(npc.CodeName) && !seenCodes.Add(npc.CodeName))
                return;

            var name = Translate(npc.NameStrID);
            if (string.IsNullOrWhiteSpace(name))
                name = npc.CodeName ?? $"NPC {npc.ID}";

            var entry = new TargetLocation
            {
                Id = npc.ID,
                Code = npc.CodeName ?? string.Empty,
                Name = name,
            };
            if (QuestTargetResolver.TryGetNearestPosition(npc.ID, origin, out var position, out var spawnCount))
            {
                entry.HasPosition = true;
                entry.Region = position.Region.Id;
                entry.X = position.X;
                entry.Y = position.Y;
                entry.Z = position.ZOffset;
                entry.Distance = origin.Region.Id == 0 ? 0 : origin.DistanceTo(position);
                entry.SpawnCount = spawnCount;
            }
            entries.Add(entry);
        }

        if (activeQuest.Npcs != null)
        {
            foreach (var npcId in activeQuest.Npcs)
                AddNpc(Game.ReferenceManager?.GetRefObjChar(npcId));
        }

        if (entries.Count == 0)
        {
            var delivery =
                activeQuest.Status == QuestStatus.CompletedButNotSupplied
                || activeQuest.Status == QuestStatus.CompletedByUserButNotSupplied;
            foreach (var npcCode in QuestTargetResolver.GetNpcCodes(questCode, delivery))
                AddNpc(Game.ReferenceManager?.GetRefObjChar(npcCode));
        }

        foreach (var entry in entries)
            results.Add(entry);

        target = entries.Where(entry => entry.HasPosition).OrderBy(entry => entry.Distance).FirstOrDefault();
        return results;
    }

    private static List<object> BuildMonsters(string questCode, Position origin, out object target)
    {
        var results = new List<object>();
        TargetLocation nearest = null;

        foreach (var monsterCode in QuestTargetResolver.GetMonsterCodes(questCode))
        {
            var monster = Game.ReferenceManager?.GetRefObjChar(monsterCode);
            if (monster == null)
                continue;
            if (!QuestTargetResolver.TryGetNearestPosition(monster.ID, origin, out var position, out var spawnCount))
                continue;

            var name = Translate(monster.NameStrID);
            if (string.IsNullOrWhiteSpace(name))
                name = monster.CodeName ?? monsterCode;

            var entry = new TargetLocation
            {
                Id = monster.ID,
                Code = monster.CodeName ?? monsterCode,
                Name = name,
                HasPosition = true,
                Region = position.Region.Id,
                X = position.X,
                Y = position.Y,
                Z = position.ZOffset,
                Distance = origin.Region.Id == 0 ? 0 : origin.DistanceTo(position),
                SpawnCount = spawnCount,
            };
            results.Add(entry);

            if (nearest == null || entry.Distance < nearest.Distance)
                nearest = entry;
        }

        target = nearest;
        return results;
    }

    private static string GetQuestName(ActiveQuest activeQuest)
    {
        return GetQuestName(activeQuest.Quest, activeQuest.Id);
    }

    private static string GetQuestName(RefQuest reference)
    {
        return GetQuestName(reference, reference?.ID ?? 0);
    }

    private static string GetQuestName(RefQuest reference, uint questId)
    {
        if (reference == null)
            return $"Quest #{questId}";
        var name = Translate(reference.NameString);
        if (string.IsNullOrWhiteSpace(name))
            name = reference.CodeName;
        return string.IsNullOrWhiteSpace(name) ? $"Quest #{questId}" : name;
    }

    private static string Translate(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;
        var translated = Game.ReferenceManager?.GetTranslation(key);
        return string.IsNullOrWhiteSpace(translated) ? key : translated;
    }

    private static string GetStatusText(QuestStatus status)
    {
        switch (status)
        {
            case QuestStatus.Cancelled:
                return "Cancelled";
            case QuestStatus.Completed:
            case QuestStatus.CompletedXTimes:
                return "Completed";
            case QuestStatus.CompletedButNotSupplied:
            case QuestStatus.CompletedByUserButNotSupplied:
                return "Ready for delivery";
            case QuestStatus.Initialized:
            case QuestStatus.StartedByUser:
                return "In progress";
            case QuestStatus.Unavailable:
                return "Unavailable";
            default:
                return status == 0 ? "Active" : status.ToString();
        }
    }
}
