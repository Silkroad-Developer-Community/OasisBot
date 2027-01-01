using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Worker;

internal static class QuestInteraction
{
    private const double NpcInteractRange = 30.0;
    private const int ResponseTimeoutMs = 3500;
    private const int QuietPeriodMs = 500;

    private static readonly object Sync = new();
    private static readonly List<QuestDialogOption> Options = new();
    private static QuestDialogSnapshot _dialog;
    private static QuestRewardTalkSnapshot _rewardTalk;
    private static bool _questUpdated;
    private static bool _ended;
    private static bool _rewardAccepted;
    private static string _error;
    private static uint _currentNpcUid;
    private static int _version;

    static QuestInteraction()
    {
        EventManager.SubscribeEvent("OnServerPacketReceive", new Action<Packet>(OnServerPacket));
    }

    public static bool TryTalk(string npcCode, out object result, out string error)
    {
        result = null;
        error = null;

        if (!TryGetNpc(npcCode, out var npc, out error))
            return false;

        // Close any previous quest dialog so selecting the same NPC again is accepted.
        SendDeselect();

        if (!TrySelectNpc(npc, out error))
            return false;

        _currentNpcUid = npc.UniqueId;
        var version = ResetState();
        var talkPacket = new Packet(0x7046);
        talkPacket.WriteUInt(npc.UniqueId);
        talkPacket.WriteByte((byte)TalkOption.Quest);
        PacketManager.SendPacket(talkPacket, PacketDestination.Server);

        WaitForActivity(version);
        result = BuildResult();
        if (_dialog == null && _rewardTalk == null && !_ended)
        {
            error = $"NPC '{npc.Record?.CodeName}' did not respond to the quest talk.";
            return false;
        }
        return true;
    }

    public static bool TrySelectOption(int optionIndex, out object result, out string error)
    {
        result = null;
        error = null;
        if (optionIndex < 0 || optionIndex > byte.MaxValue - 5)
        {
            error = "Invalid quest dialog option.";
            return false;
        }

        var version = ResetState();
        var packet = new Packet(0x30D4);
        packet.WriteByte((byte)(5 + optionIndex));
        PacketManager.SendPacket(packet, PacketDestination.Server);

        WaitForActivity(version);
        result = BuildResult();
        if (IsEnded())
            SendDeselect();
        if (_dialog == null && _rewardTalk == null && !_ended && !_questUpdated)
        {
            error = "The server did not respond to the quest dialog option.";
            return false;
        }
        return true;
    }

    public static bool TryGetSupplyRewards(string npcCode, out object result, out string error)
    {
        result = null;
        error = null;
        if (!TryTalk(npcCode, out var talkResult, out error))
            return false;

        var dialog = (talkResult as QuestInteractionResult)?.Dialog;
        if (dialog?.Options == null || dialog.Options.Length == 0)
        {
            SendDeselect();
            error = "This NPC has no supply dialog options.";
            return false;
        }

        if (!TrySelectOption(FindSupplyOptionIndex(dialog), out var selectResult, out error))
        {
            SendDeselect();
            return false;
        }

        var rewardTalk = (selectResult as QuestInteractionResult)?.RewardTalk;
        if (rewardTalk == null || rewardTalk.QuestId == 0)
        {
            SendDeselect();
            error = "This NPC did not return a supply reward id.";
            return false;
        }

        var rewards = BuildSupplyRewards(rewardTalk.QuestId);
        SendDeselect();
        if (rewards.Length == 0)
        {
            error = "No supply rewards are available for this character level.";
            return false;
        }

        result = new
        {
            NpcCode = npcCode,
            QuestId = rewardTalk.QuestId,
            Level = Game.Player?.Level ?? 0,
            Rewards = rewards,
        };
        return true;
    }

    public static bool TryClaimSupplyReward(string npcCode, uint rewardId, out object result, out string error)
    {
        result = null;
        error = null;
        if (rewardId == 0)
        {
            error = "A valid reward item ID is required.";
            return false;
        }
        if (!TryTalk(npcCode, out var talkResult, out error))
            return false;

        var dialog = (talkResult as QuestInteractionResult)?.Dialog;
        if (dialog?.Options == null || dialog.Options.Length == 0)
        {
            SendDeselect();
            error = "This NPC has no supply dialog options.";
            return false;
        }

        if (!TrySelectOption(FindSupplyOptionIndex(dialog), out var selectResult, out error))
        {
            SendDeselect();
            return false;
        }

        var rewardTalk = (selectResult as QuestInteractionResult)?.RewardTalk;
        if (rewardTalk == null || rewardTalk.QuestId == 0)
        {
            SendDeselect();
            error = "This NPC did not return a supply reward id.";
            return false;
        }

        var reward = FindSupplyReward(rewardTalk.QuestId, rewardId);
        if (reward == null)
        {
            SendDeselect();
            error = "The selected reward is not available from this supplier at your level.";
            return false;
        }

        if (!TrySelectReward(rewardTalk.QuestId, rewardId, out _, out error))
            return false;

        result = new
        {
            NpcCode = npcCode,
            QuestId = rewardTalk.QuestId,
            RewardId = rewardId,
            CodeName = reward.ItemCodeName ?? string.Empty,
            Name = reward.Item?.GetRealName() ?? reward.ItemCodeName ?? string.Empty,
            Amount = (int)reward.ItemAmount,
            Accepted = true,
        };
        return true;
    }

    private static int FindSupplyOptionIndex(QuestDialogSnapshot dialog)
    {
        if (dialog?.Options == null || dialog.Options.Length == 0)
            return -1;
        for (var index = 0; index < dialog.Options.Length; index++)
        {
            var key = (dialog.Options[index]?.Key ?? string.Empty).ToUpperInvariant();
            if (key.Contains("QEV") || key.Contains("SUPPLIES") || key.Contains("EVENT"))
                return index;
        }
        return 0;
    }

    private static SupplyRewardSnapshot[] BuildSupplyRewards(uint eventId)
    {
        if (Game.ReferenceManager == null || Game.Player == null)
            return Array.Empty<SupplyRewardSnapshot>();
        var level = Game.Player.Level;
        return Game
            .ReferenceManager.GetEventRewardItems(eventId)
            .Where(item => item?.Item != null && level >= item.MinRequiredLevel && level <= item.MaxRequiredLevel)
            .Select(item => new SupplyRewardSnapshot
            {
                RewardId = item.Item.ID,
                CodeName = item.ItemCodeName ?? string.Empty,
                Name = item.Item.GetRealName() ?? item.ItemCodeName ?? string.Empty,
                Amount = item.ItemAmount,
                MinLevel = item.MinRequiredLevel,
                MaxLevel = item.MaxRequiredLevel,
            })
            .ToArray();
    }

    private static RefEventRewardItems FindSupplyReward(uint eventId, uint rewardId)
    {
        if (Game.ReferenceManager == null || Game.Player == null)
            return null;
        var level = Game.Player.Level;
        return Game
            .ReferenceManager.GetEventRewardItems(eventId)
            .FirstOrDefault(item =>
                item?.Item != null
                && item.Item.ID == rewardId
                && level >= item.MinRequiredLevel
                && level <= item.MaxRequiredLevel
            );
    }

    public static bool TryAcceptAll(string npcCode, out object result, out string error)
    {
        return TryAcceptAll(npcCode, null, out result, out error);
    }

    public static bool TryAcceptAll(
        string npcCode,
        IReadOnlyCollection<uint> allowedQuestIds,
        out object result,
        out string error
    )
    {
        result = null;
        if (!TryAcceptAllFromNpc(npcCode, allowedQuestIds, out var acceptedCount, out var accepted, out error))
            return false;

        result = new { Accepted = acceptedCount, Quests = accepted };
        return true;
    }

    public static bool TryAcceptAllInRegion(out object result, out string error)
    {
        result = null;
        error = null;
        if (!Game.Ready || Game.Player == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }

        var player = Game.Player;
        var origin = player.Position;
        var regionId = origin.Region.Id;
        if (regionId == 0)
        {
            error = "The current region is not available.";
            return false;
        }

        var questLog = player.QuestLog;
        var activeIds = new HashSet<uint>(questLog?.ActiveQuests?.Keys ?? Enumerable.Empty<uint>());
        var completedIds = new HashSet<uint>(questLog?.CompletedQuests ?? Array.Empty<uint>());
        var targetsByCode = new Dictionary<string, RegionNpcTarget>(StringComparer.OrdinalIgnoreCase);

        foreach (var reference in Game.ReferenceManager.QuestData.Values)
        {
            if (
                reference == null
                || reference.ID == 0
                || activeIds.Contains(reference.ID)
                || completedIds.Contains(reference.ID)
            )
                continue;

            foreach (var npcCode in QuestTargetResolver.GetNpcCodes(reference.CodeName, false))
            {
                if (string.IsNullOrWhiteSpace(npcCode))
                    continue;
                if (!QuestTargetResolver.TryGetCharacterIdByCodeName(npcCode, out var characterId))
                    continue;
                if (
                    !QuestTargetResolver.TryGetNearestPositionInRegion(
                        characterId,
                        regionId,
                        origin,
                        out var position,
                        out _
                    )
                )
                    continue;

                if (!targetsByCode.TryGetValue(npcCode, out var target))
                {
                    var npc = Game.ReferenceManager.GetRefObjChar(characterId);
                    var name = Translate(npc?.NameStrID);
                    if (string.IsNullOrWhiteSpace(name))
                        name = npc?.CodeName ?? npcCode;

                    target = new RegionNpcTarget
                    {
                        Code = npc?.CodeName ?? npcCode,
                        Name = name,
                        Position = position,
                        Distance = origin.DistanceTo(position),
                    };
                    targetsByCode[npcCode] = target;
                }
                target.QuestIds.Add(reference.ID);
            }
        }

        if (targetsByCode.Count == 0)
        {
            error = "No available quest NPCs were found in the current region.";
            return false;
        }

        var npcResults = new List<object>();
        var errors = new List<string>();
        var totalAccepted = 0;
        var anyTalked = false;

        foreach (var target in targetsByCode.Values.OrderBy(item => item.Distance))
        {
            var accepted = 0;
            var acceptedQuests = new List<object>();
            string npcError = null;

            try
            {
                if (!IsNpcInInteractRange(target.Code))
                {
                    if (!TryMoveNear(target.Position, out var moveError))
                        npcError = moveError;
                }

                if (
                    npcError == null
                    && !TryAcceptAllFromNpc(
                        target.Code,
                        target.QuestIds,
                        out accepted,
                        out acceptedQuests,
                        out var npcTalkError
                    )
                )
                    npcError = npcTalkError;
                else if (npcError == null)
                    anyTalked = true;
            }
            catch (Exception exception)
            {
                npcError = exception.Message;
            }

            if (!string.IsNullOrWhiteSpace(npcError))
                errors.Add($"{target.Name}: {npcError}");

            totalAccepted += accepted;
            npcResults.Add(
                new
                {
                    target.Code,
                    target.Name,
                    Accepted = accepted,
                    Quests = acceptedQuests,
                    Error = npcError,
                    QuestIds = target.QuestIds.ToArray(),
                }
            );
        }

        result = new
        {
            Region = regionId,
            Accepted = totalAccepted,
            Npcs = npcResults,
            Errors = errors,
        };

        if (!anyTalked && errors.Count > 0)
        {
            error = string.Join("; ", errors);
            return false;
        }

        return true;
    }

    private static bool TryAcceptAllFromNpc(
        string npcCode,
        IReadOnlyCollection<uint> allowedQuestIds,
        out int acceptedCount,
        out List<object> accepted,
        out string error
    )
    {
        var allowedIds = allowedQuestIds != null ? new HashSet<uint>(allowedQuestIds) : null;
        acceptedCount = 0;
        accepted = new List<object>();
        error = null;
        if (string.IsNullOrWhiteSpace(npcCode))
        {
            error = "An NPC code is required.";
            return false;
        }

        var questsByCode = new Dictionary<string, RSBot.Core.Client.ReferenceObjects.RefQuest>(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (var reference in Game.ReferenceManager.QuestData.Values)
        {
            if (!string.IsNullOrWhiteSpace(reference?.CodeName))
                questsByCode[reference.CodeName] = reference;
        }

        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var round = 0; round < 40; round++)
        {
            var talked = false;
            string talkError = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (TryTalk(npcCode, out _, out talkError))
                {
                    talked = true;
                    break;
                }
                Thread.Sleep(400);
            }
            if (!talked)
            {
                if (accepted.Count > 0)
                    break;
                error = talkError;
                return false;
            }

            var dialog = GetCurrentDialog();
            if (dialog?.Options == null || dialog.Options.Length == 0)
                break;

            var option = FindAvailableQuestOption(dialog, questsByCode, attempted, allowedIds);
            if (option == null)
                break;

            attempted.Add(option.Key);
            if (!TrySelectOption(option.Index, out _, out var selectError))
            {
                if (accepted.Count > 0)
                    break;
                error = selectError;
                return false;
            }

            WaitForDialogOrEnd(1500);
            var acceptedThisQuest = WasQuestUpdated();
            for (var step = 0; step < 8 && !IsEnded(); step++)
            {
                WaitForDialogOrEnd(1200);
                if (IsEnded())
                    break;
                var nextDialog = GetCurrentDialog();
                if (nextDialog?.Options == null || nextDialog.Options.Length == 0)
                    break;
                var autoOption = FindConfirmationOption(nextDialog);
                if (autoOption == null)
                    break;
                if (!TrySelectOption(autoOption.Index, out _, out _))
                    break;
                WaitForDialogOrEnd(1200);
                if (WasQuestUpdated())
                    acceptedThisQuest = true;
            }

            if (acceptedThisQuest)
            {
                accepted.Add(new { option.Key, option.Text });
            }
            else
            {
                attempted.Remove(option.Key);
                break;
            }

            if (!IsEnded())
                SendDeselect();
            Thread.Sleep(350);
        }

        SendDeselect();
        acceptedCount = accepted.Count;
        return true;
    }

    private static bool IsNpcInInteractRange(string npcCode)
    {
        if (!Game.Ready || Game.Player == null || string.IsNullOrWhiteSpace(npcCode))
            return false;

        var normalized = npcCode.Trim();
        if (
            !SpawnManager.TryGetEntities<SpawnedNpcNpc>(
                candidate =>
                    candidate?.Record != null
                    && string.Equals(candidate.Record.CodeName, normalized, StringComparison.OrdinalIgnoreCase),
                out var candidates
            )
        )
            return false;

        var npc = candidates
            .Where(candidate => candidate != null)
            .OrderBy(candidate => candidate.DistanceToPlayer)
            .FirstOrDefault();
        return npc != null && npc.DistanceToPlayer <= NpcInteractRange;
    }

    private static bool TryMoveNear(Position target, out string error)
    {
        error = null;
        for (var step = 0; step < 30; step++)
        {
            if (!Game.Ready || Game.Player == null)
            {
                error = "The session is not connected to a character.";
                return false;
            }

            var player = Game.Player;
            var current = player.Position;
            if (current.Region.Id != target.Region.Id)
            {
                error = "The NPC is in another region.";
                return false;
            }

            var distance = current.DistanceTo(target);
            if (distance <= NpcInteractRange - 6)
                return true;

            while (player.InAction)
            {
                if (!Game.Ready || Game.Player == null)
                {
                    error = "The session is not connected to a character.";
                    return false;
                }
                Thread.Sleep(100);
            }

            Position destination;
            if (distance <= 140)
            {
                destination = target;
            }
            else
            {
                var dx = (target.X - current.X) / distance;
                var dy = (target.Y - current.Y) / distance;
                destination = new Position((float)(current.X + dx * 140), (float)(current.Y + dy * 140), target.Region)
                {
                    ZOffset = target.ZOffset,
                };
            }

            if (!player.MoveTo(destination, false))
            {
                Thread.Sleep(400);
                continue;
            }

            var timeoutMs = Math.Max(2500, (int)(distance * 120) + 3000);
            var startedAt = Environment.TickCount64;
            var moved = false;
            while (Environment.TickCount64 - startedAt < timeoutMs)
            {
                if (!Game.Ready || Game.Player == null)
                {
                    error = "The session is not connected to a character.";
                    return false;
                }

                var nextDistance = Game.Player.Position.DistanceTo(target);
                if (nextDistance <= NpcInteractRange - 6)
                    return true;
                if (nextDistance < distance - 0.5)
                    moved = true;
                if (!Game.Player.Movement.Moving && moved)
                    break;
                Thread.Sleep(100);
            }
        }

        error = "Could not move close enough to the NPC.";
        return false;
    }

    private sealed class RegionNpcTarget
    {
        public string Code { get; set; }
        public string Name { get; set; }
        public Position Position { get; set; }
        public double Distance { get; set; }
        public HashSet<uint> QuestIds { get; } = new();
    }

    public static bool TryCompleteAllInRegion(out object result, out string error)
    {
        result = null;
        error = null;
        if (!Game.Ready || Game.Player == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }

        var player = Game.Player;
        var origin = player.Position;
        var regionId = origin.Region.Id;
        if (regionId == 0)
        {
            error = "The current region is not available.";
            return false;
        }

        var targetsByCode = new Dictionary<string, RegionNpcTarget>(StringComparer.OrdinalIgnoreCase);
        var activeQuests = player.QuestLog?.ActiveQuests?.Values
            ?? Enumerable.Empty<RSBot.Core.Objects.Quests.ActiveQuest>();
        foreach (var activeQuest in activeQuests)
        {
            if (!IsReadyForDelivery(activeQuest.Status))
                continue;

            var questCode = activeQuest.Quest?.CodeName ?? string.Empty;
            var npcCodes = new List<string>();
            if (activeQuest.Npcs != null)
            {
                foreach (var npcId in activeQuest.Npcs)
                {
                    var npcRecord = Game.ReferenceManager.GetRefObjChar(npcId);
                    if (npcRecord != null && !string.IsNullOrWhiteSpace(npcRecord.CodeName))
                        npcCodes.Add(npcRecord.CodeName);
                }
            }
            if (npcCodes.Count == 0)
                npcCodes.AddRange(QuestTargetResolver.GetNpcCodes(questCode, true));

            foreach (var npcCode in npcCodes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(npcCode))
                    continue;
                if (!QuestTargetResolver.TryGetCharacterIdByCodeName(npcCode, out var characterId))
                    continue;
                if (
                    !QuestTargetResolver.TryGetNearestPositionInRegion(
                        characterId,
                        regionId,
                        origin,
                        out var position,
                        out _
                    )
                )
                    continue;

                if (!targetsByCode.TryGetValue(npcCode, out var target))
                {
                    var npc = Game.ReferenceManager.GetRefObjChar(characterId);
                    var name = Translate(npc?.NameStrID);
                    if (string.IsNullOrWhiteSpace(name))
                        name = npc?.CodeName ?? npcCode;

                    target = new RegionNpcTarget
                    {
                        Code = npc?.CodeName ?? npcCode,
                        Name = name,
                        Position = position,
                        Distance = origin.DistanceTo(position),
                    };
                    targetsByCode[npcCode] = target;
                }
                target.QuestIds.Add(activeQuest.Id);
            }
        }

        if (targetsByCode.Count == 0)
        {
            error = "No quests ready for delivery were found in the current region.";
            return false;
        }

        return CompleteTargets(targetsByCode.Values, regionId, out result, out error);
    }

    public static bool TryCompleteAllFromNpc(
        string npcCode,
        out int completedCount,
        out List<object> completed,
        out string error
    )
    {
        completedCount = 0;
        completed = new List<object>();
        error = null;
        if (string.IsNullOrWhiteSpace(npcCode))
        {
            error = "An NPC code is required.";
            return false;
        }

        var questsByCode = new Dictionary<string, RSBot.Core.Client.ReferenceObjects.RefQuest>(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (var reference in Game.ReferenceManager.QuestData.Values)
        {
            if (!string.IsNullOrWhiteSpace(reference?.CodeName))
                questsByCode[reference.CodeName] = reference;
        }

        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var consecutiveTalkFailures = 0;
        for (var round = 0; round < 40; round++)
        {
            while (Game.Player != null && Game.Player.InAction)
                Thread.Sleep(100);

            var talked = false;
            string talkError = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (TryTalk(npcCode, out _, out talkError))
                {
                    talked = true;
                    break;
                }
                Thread.Sleep(400);
            }
            if (!talked)
            {
                if (completed.Count == 0)
                {
                    error = talkError;
                    return false;
                }
                if (++consecutiveTalkFailures >= 5)
                    break;
                Thread.Sleep(500);
                continue;
            }
            consecutiveTalkFailures = 0;

            var dialog = GetCurrentDialog();
            if (dialog?.Options == null || dialog.Options.Length == 0)
                break;

            var option = FindReadyQuestOption(dialog, questsByCode, attempted);
            if (option == null)
                break;

            attempted.Add(option.Key);
            if (!TrySelectOption(option.Index, out _, out var selectError))
            {
                if (completed.Count > 0)
                    break;
                error = selectError;
                return false;
            }

            WaitForDialogOrEnd(1500);
            var rewardTalk = GetCurrentRewardTalk();
            var handled = false;
            for (var step = 0; step < 8 && !IsEnded(); step++)
            {
                if (rewardTalk != null)
                {
                    var rewardItemId = GetSelectionRewardItemId(rewardTalk.QuestId);
                    if (!TrySelectReward(rewardTalk.QuestId, rewardItemId, out _, out var rewardError))
                    {
                        error = rewardError;
                        break;
                    }
                    completed.Add(
                        new
                        {
                            option.Key,
                            option.Text,
                            rewardTalk.QuestId,
                        }
                    );
                    attempted.Remove(option.Key);
                    handled = true;
                    break;
                }

                var nextDialog = GetCurrentDialog();
                if (nextDialog?.Options == null || nextDialog.Options.Length == 0)
                    break;
                var autoOption = FindConfirmationOption(nextDialog);
                if (autoOption == null)
                    break;
                if (!TrySelectOption(autoOption.Index, out _, out _))
                    break;
                WaitForDialogOrEnd(1200);
                rewardTalk = GetCurrentRewardTalk();
            }

            if (!handled)
            {
                attempted.Remove(option.Key);
                break;
            }

            SendDeselect();
            Thread.Sleep(500);
        }

        SendDeselect();
        completedCount = completed.Count;
        return true;
    }

    private static bool CompleteTargets(
        IEnumerable<RegionNpcTarget> targets,
        ushort regionId,
        out object result,
        out string error
    )
    {
        result = null;
        error = null;
        var npcResults = new List<object>();
        var errors = new List<string>();
        var totalCompleted = 0;
        var anyTalked = false;

        foreach (var target in targets.OrderBy(item => item.Distance))
        {
            var completed = 0;
            var completedQuests = new List<object>();
            string npcError = null;

            try
            {
                if (!IsNpcInInteractRange(target.Code) && !TryMoveNear(target.Position, out var moveError))
                    npcError = moveError;

                if (
                    npcError == null
                    && !TryCompleteAllFromNpc(target.Code, out completed, out completedQuests, out var npcTalkError)
                )
                    npcError = npcTalkError;
                else if (npcError == null)
                    anyTalked = true;
            }
            catch (Exception exception)
            {
                npcError = exception.Message;
            }

            if (!string.IsNullOrWhiteSpace(npcError))
                errors.Add($"{target.Name}: {npcError}");

            totalCompleted += completed;
            npcResults.Add(
                new
                {
                    target.Code,
                    target.Name,
                    Completed = completed,
                    Quests = completedQuests,
                    Error = npcError,
                }
            );
        }

        result = new
        {
            Region = regionId,
            Completed = totalCompleted,
            Npcs = npcResults,
            Errors = errors,
        };

        if (!anyTalked && errors.Count > 0)
        {
            error = string.Join("; ", errors);
            return false;
        }
        return true;
    }

    private static QuestDialogOption FindReadyQuestOption(
        QuestDialogSnapshot dialog,
        IReadOnlyDictionary<string, RSBot.Core.Client.ReferenceObjects.RefQuest> questsByCode,
        HashSet<string> attempted
    )
    {
        foreach (var option in dialog.Options)
        {
            if (option == null || string.IsNullOrWhiteSpace(option.Key) || attempted.Contains(option.Key))
                continue;

            var code = option.Key.StartsWith("SN_", StringComparison.OrdinalIgnoreCase)
                ? option.Key.Substring(3)
                : option.Key;
            if (!questsByCode.TryGetValue(code, out var reference) || reference == null)
                continue;

            var activeQuest = GetActiveQuest(reference.ID);
            if (activeQuest == null || !IsReadyForDelivery(activeQuest.Value.Status))
                continue;
            return option;
        }
        return null;
    }

    private static bool IsReadyForDelivery(RSBot.Core.Objects.Quests.QuestStatus status)
    {
        return status == RSBot.Core.Objects.Quests.QuestStatus.CompletedButNotSupplied
            || status == RSBot.Core.Objects.Quests.QuestStatus.CompletedByUserButNotSupplied;
    }

    private static RSBot.Core.Objects.Quests.ActiveQuest? GetActiveQuest(uint questId)
    {
        var questLog = Game.Player?.QuestLog;
        if (questLog?.ActiveQuests == null)
            return null;
        return questLog.ActiveQuests.TryGetValue(questId, out var activeQuest) ? activeQuest : null;
    }

    private static uint GetSelectionRewardItemId(uint questId)
    {
        var quest = GetActiveQuest(questId)?.Quest ?? Game.ReferenceManager?.GetRefQuest(questId);
        if (quest?.Reward == null || quest.Reward.ItemRewardType != 1)
            return 0;
        foreach (
            var rewardItem in quest.RewardItems
                ?? Enumerable.Empty<RSBot.Core.Client.ReferenceObjects.RefQuestRewardItem>()
        )
        {
            var itemId = rewardItem?.Item?.ID ?? 0;
            if (itemId != 0)
                return itemId;
            itemId = rewardItem?.OptionalItem?.ID ?? 0;
            if (itemId != 0)
                return itemId;
        }
        return 0;
    }

    private static QuestRewardTalkSnapshot GetCurrentRewardTalk()
    {
        lock (Sync)
            return _rewardTalk;
    }

    private static void WaitForDialogOrEnd(int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        lock (Sync)
        {
            while (!_ended && (_dialog == null || _dialog.Options == null || _dialog.Options.Length == 0))
            {
                var remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0)
                    return;
                Monitor.Wait(Sync, remaining);
            }
        }
    }

    private static QuestDialogSnapshot GetCurrentDialog()
    {
        lock (Sync)
            return _dialog;
    }

    private static bool WasQuestUpdated()
    {
        lock (Sync)
            return _questUpdated;
    }

    private static QuestDialogOption FindAvailableQuestOption(
        QuestDialogSnapshot dialog,
        IReadOnlyDictionary<string, RSBot.Core.Client.ReferenceObjects.RefQuest> questsByCode,
        HashSet<string> attempted,
        HashSet<uint> allowedQuestIds
    )
    {
        foreach (var option in dialog.Options)
        {
            if (option == null || string.IsNullOrWhiteSpace(option.Key) || attempted.Contains(option.Key))
                continue;

            var code = option.Key.StartsWith("SN_", StringComparison.OrdinalIgnoreCase)
                ? option.Key.Substring(3)
                : option.Key;
            if (!questsByCode.TryGetValue(code, out var reference) || reference == null)
                continue;
            if (allowedQuestIds != null && !allowedQuestIds.Contains(reference.ID))
                continue;
            if (IsQuestActiveOrCompleted(reference.ID))
                continue;
            return option;
        }
        return null;
    }

    private static bool IsQuestActiveOrCompleted(uint questId)
    {
        var questLog = Game.Player?.QuestLog;
        if (questLog == null)
            return false;
        if (questLog.ActiveQuests != null && questLog.ActiveQuests.ContainsKey(questId))
            return true;
        if (questLog.CompletedQuests != null)
        {
            foreach (var completedId in questLog.CompletedQuests)
            {
                if (completedId == questId)
                    return true;
            }
        }
        return false;
    }

    private static QuestDialogOption FindConfirmationOption(QuestDialogSnapshot dialog)
    {
        foreach (var option in dialog.Options)
        {
            var key = (option?.Key ?? string.Empty).ToUpperInvariant();
            if (
                key.Contains("COMMON_ACCEPT")
                || key.Contains("COMMON_OK")
                || key.EndsWith("_ACCEPT", StringComparison.Ordinal)
                || key.EndsWith("_OK", StringComparison.Ordinal)
            )
                return option;
        }
        return dialog.Options.Length == 1 ? dialog.Options[0] : null;
    }

    public static bool TrySelectReward(uint questId, uint itemId, out object result, out string error)
    {
        result = null;
        error = null;
        if (questId == 0)
        {
            error = "A quest ID is required.";
            return false;
        }

        var version = ResetState();
        var packet = new Packet(0x7515);
        packet.WriteUInt(questId);
        if (itemId == 0)
        {
            packet.WriteByte(0);
        }
        else
        {
            packet.WriteByte(1);
            packet.WriteUInt(itemId);
        }
        PacketManager.SendPacket(packet, PacketDestination.Server);

        WaitForActivity(version);
        result = BuildResult();
        if (IsRewardAccepted() || IsEnded())
            SendDeselect();
        if (!_rewardAccepted && !_ended && !_questUpdated)
        {
            error = _error ?? "The server did not accept the quest reward selection.";
            return false;
        }
        return true;
    }

    private static bool TryGetNpc(string npcCode, out SpawnedNpcNpc npc, out string error)
    {
        npc = null;
        error = null;
        if (!Game.Ready || Game.Player == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(npcCode))
        {
            error = "An NPC code is required.";
            return false;
        }

        var normalized = npcCode.Trim();
        if (
            !SpawnManager.TryGetEntities<SpawnedNpcNpc>(
                candidate =>
                    candidate?.Record != null
                    && string.Equals(candidate.Record.CodeName, normalized, StringComparison.OrdinalIgnoreCase),
                out var candidates
            )
        )
        {
            error = $"NPC '{normalized}' is not spawned near the player.";
            return false;
        }

        npc = candidates
            .Where(candidate => candidate != null)
            .OrderBy(candidate => candidate.DistanceToPlayer)
            .FirstOrDefault();
        if (npc == null)
        {
            error = $"NPC '{normalized}' is not spawned near the player.";
            return false;
        }
        if (npc.DistanceToPlayer > NpcInteractRange)
        {
            error = $"NPC '{normalized}' is out of range. Move closer first.";
            npc = null;
            return false;
        }
        return true;
    }

    private static bool TrySelectNpc(SpawnedNpcNpc npc, out string error)
    {
        error = null;
        if (npc == null)
        {
            error = "No NPC was selected.";
            return false;
        }
        if (Game.SelectedEntity?.UniqueId == npc.UniqueId)
            return true;

        var selected = npc.TrySelect();
        if (!selected)
        {
            for (var attempt = 0; attempt < 20 && Game.SelectedEntity?.UniqueId != npc.UniqueId; attempt++)
                Thread.Sleep(25);
        }
        if (Game.SelectedEntity?.UniqueId == npc.UniqueId)
            return true;

        error = $"NPC '{npc.Record?.CodeName}' could not be selected (out of range?).";
        return false;
    }

    private static bool IsEnded()
    {
        lock (Sync)
            return _ended;
    }

    private static bool IsRewardAccepted()
    {
        lock (Sync)
            return _rewardAccepted;
    }

    private static void SendDeselect()
    {
        var npcUid = _currentNpcUid;
        if (npcUid == 0)
            return;
        _currentNpcUid = 0;
        try
        {
            var packet = new Packet(0x704B);
            packet.WriteUInt(npcUid);
            PacketManager.SendPacket(packet, PacketDestination.Server);
            Game.SelectedEntity = null;
        }
        catch (Exception exception)
        {
            Log.Debug($"[QuestInteraction] Failed to deselect NPC: {exception.Message}");
        }
    }

    private static int ResetState()
    {
        lock (Sync)
        {
            _dialog = null;
            _rewardTalk = null;
            _questUpdated = false;
            _ended = false;
            _rewardAccepted = false;
            _error = null;
            _endText = null;
            Options.Clear();
            _version = 0;
            return _version;
        }
    }

    private static void WaitForActivity(int previousVersion)
    {
        var overallDeadline = Environment.TickCount64 + ResponseTimeoutMs;
        lock (Sync)
        {
            while (_version == previousVersion)
            {
                var remaining = (int)(overallDeadline - Environment.TickCount64);
                if (remaining <= 0)
                    return;
                Monitor.Wait(Sync, remaining);
            }

            var quietDeadline = Environment.TickCount64 + QuietPeriodMs;
            while (true)
            {
                var remaining = (int)(quietDeadline - Environment.TickCount64);
                if (remaining <= 0)
                    return;
                if (!Monitor.Wait(Sync, remaining))
                    return;
                if (_version != previousVersion)
                    quietDeadline = Environment.TickCount64 + QuietPeriodMs;
            }
        }
    }

    private static void OnServerPacket(Packet packet)
    {
        if (packet == null)
            return;

        try
        {
            switch (packet.Opcode)
            {
                case 0x30D3:
                    ParseDialog(new Packet(packet));
                    break;
                case 0x3514:
                    ParseRewardTalk(new Packet(packet));
                    break;
                case 0x30EC:
                    ParseNotice(new Packet(packet));
                    break;
                case 0x30D5:
                    lock (Sync)
                    {
                        _questUpdated = true;
                        _version++;
                        Monitor.PulseAll(Sync);
                    }
                    break;
                case 0xB515:
                    ParseRewardSelectResponse(new Packet(packet));
                    break;
                case 0xB04B:
                    lock (Sync)
                    {
                        _ended = true;
                        _version++;
                        Monitor.PulseAll(Sync);
                    }
                    break;
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"[QuestInteraction] Failed to parse packet 0x{packet.Opcode:X4}: {exception.Message}");
        }
    }

    private static void ParseRewardSelectResponse(Packet packet)
    {
        var success = false;
        if (packet.Remaining > 0)
        {
            var first = packet.ReadByte();
            success = first == 1;
            if (first == 2 && packet.Remaining > 0)
                success = packet.ReadByte() == 1;
        }

        lock (Sync)
        {
            _rewardAccepted = success;
            if (success)
                _ended = true;
            else
                _error = "The server rejected the quest reward selection.";
            _version++;
            Monitor.PulseAll(Sync);
        }
    }

    private static void ParseDialog(Packet packet)
    {
        packet.ReadByte();
        var textKey = packet.ReadString();
        var count = packet.ReadByte();
        var options = new List<QuestDialogOption>(count);
        for (var index = 0; index < count; index++)
        {
            var key = packet.ReadString();
            options.Add(
                new QuestDialogOption
                {
                    Index = index,
                    Key = key ?? string.Empty,
                    Text = Translate(key),
                }
            );
        }

        lock (Sync)
        {
            _dialog = new QuestDialogSnapshot
            {
                TextKey = textKey ?? string.Empty,
                Text = Translate(textKey),
                Options = options.ToArray(),
            };
            _rewardTalk = null;
            _ended = false;
            _version++;
            Monitor.PulseAll(Sync);
        }
    }

    private static void ParseRewardTalk(Packet packet)
    {
        var questId = packet.ReadUInt();
        packet.ReadByte();
        var textKey = packet.ReadString();
        lock (Sync)
        {
            _rewardTalk = new QuestRewardTalkSnapshot
            {
                QuestId = questId,
                TextKey = textKey ?? string.Empty,
                Text = Translate(textKey),
            };
            _dialog = null;
            _version++;
            Monitor.PulseAll(Sync);
        }
    }

    private static void ParseNotice(Packet packet)
    {
        var textKey = packet.ReadString();
        lock (Sync)
        {
            _endText = Translate(textKey);
            _version++;
            Monitor.PulseAll(Sync);
        }
    }

    private static string _endText;

    private static string Translate(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;
        var translated = Game.ReferenceManager?.GetTranslation(key);
        return string.IsNullOrWhiteSpace(translated) ? key : translated;
    }

    private static object BuildResult()
    {
        lock (Sync)
        {
            return new QuestInteractionResult
            {
                Dialog = _dialog,
                RewardTalk = _rewardTalk,
                QuestUpdated = _questUpdated,
                Ended = _ended,
                RewardAccepted = _rewardAccepted,
                Error = _error,
                EndText = _endText ?? string.Empty,
            };
        }
    }

    public sealed class QuestDialogOption
    {
        public int Index { get; set; }
        public string Key { get; set; }
        public string Text { get; set; }
    }

    public sealed class QuestDialogSnapshot
    {
        public string TextKey { get; set; }
        public string Text { get; set; }
        public QuestDialogOption[] Options { get; set; }
    }

    public sealed class QuestRewardTalkSnapshot
    {
        public uint QuestId { get; set; }
        public string TextKey { get; set; }
        public string Text { get; set; }
    }

    public sealed class QuestInteractionResult
    {
        public QuestDialogSnapshot Dialog { get; set; }
        public QuestRewardTalkSnapshot RewardTalk { get; set; }
        public bool QuestUpdated { get; set; }
        public bool Ended { get; set; }
        public bool RewardAccepted { get; set; }
        public string Error { get; set; }
        public string EndText { get; set; }
    }

    public sealed class SupplyRewardSnapshot
    {
        public uint RewardId { get; set; }
        public string CodeName { get; set; }
        public string Name { get; set; }
        public ushort Amount { get; set; }
        public ushort MinLevel { get; set; }
        public ushort MaxLevel { get; set; }
    }
}
