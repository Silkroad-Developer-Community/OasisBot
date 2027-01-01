using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandLine;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;
using RSBot.Core.Plugins;

namespace RSBot.Worker;

internal static class WorkerHost
{
    public static int Run(string[] args)
    {
        TextWriter workerLog = null;
        var protocolOutput = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
        {
            AutoFlush = true,
        };
        Console.SetOut(Console.Error);

        try
        {
            var parser = new Parser(settings => settings.HelpWriter = null);
            Program.CommandLineOptions options = null;
            parser.ParseArguments<Program.CommandLineOptions>(args).WithParsed(parsed => options = parsed);

            if (options == null)
                throw new InvalidOperationException("Worker command-line options are invalid.");

            workerLog = WorkerLog.Open(options.Profile ?? ProfileManager.SelectedProfile, options.Character);
            Console.SetOut(workerLog);
            Console.SetError(workerLog);
            EventManager.SubscribeEvent("OnAddLog", (string message, LogLevel level) =>
                Terminal.WriteLog($"[{level}] {message}")
            );
            EventManager.SubscribeEvent("OnChangeStatusText", (string status) =>
                Terminal.WriteLog($"[Status] {status}")
            );

            Program.RunOptions(options);
            BotCL.Initialize(ProfileManager.SelectedProfile);

            Write(protocolOutput, new WorkerResponse { Success = true });
            return RunCommandLoop(protocolOutput);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            Write(protocolOutput, new WorkerResponse { Success = false, Error = exception.Message });
            return 1;
        }
        finally
        {
            ShutdownWorker();
            workerLog?.Dispose();
        }
    }

    private static int RunCommandLoop(StreamWriter protocolOutput)
    {
        string line;
        while ((line = Console.ReadLine()) != null)
        {
            WorkerRequest request;
            try
            {
                request = JsonSerializer.Deserialize<WorkerRequest>(line, WorkerProtocol.JsonOptions);
            }
            catch (JsonException exception)
            {
                Write(protocolOutput, new WorkerResponse { Success = false, Error = exception.Message });
                continue;
            }

            if (request == null || string.IsNullOrWhiteSpace(request.Command))
            {
                Write(
                    protocolOutput,
                    new WorkerResponse
                    {
                        Id = request?.Id,
                        Success = false,
                        Error = "Invalid worker request.",
                    }
                );
                continue;
            }

            WorkerResponse response;
            try
            {
                response = HandleRequest(request);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Worker command '{request.Command}' failed: {exception}");
                response = Failure(request, exception.Message);
            }

            Write(protocolOutput, response);

            if (request.Command.Equals("shutdown", StringComparison.OrdinalIgnoreCase))
                return 0;
        }

        return 0;
    }

    private static WorkerResponse HandleRequest(WorkerRequest request)
    {
        var commandText = request.Command.Trim();
        if (commandText.StartsWith("inventory-use ", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(commandText.Substring("inventory-use ".Length).Trim(), out var slot))
                return Failure(request, "Invalid item slot.");
            return WorkerInventory.TryUse(slot, out var error) ? Success(request) : Failure(request, error);
        }

        if (commandText.StartsWith("inventory-use-reverse-scroll ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("inventory-use-reverse-scroll ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var reverseSlot)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var reverseMode)
            )
                return Failure(request, "Valid item slot and reverse scroll mode are required.");
            var teleportId = 0;
            if (
                parts.Length > 2
                && !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out teleportId)
            )
                return Failure(request, "Invalid specified point ID.");
            return WorkerInventory.TryUseReverseScroll(reverseSlot, reverseMode, teleportId, out var reverseScrollError)
                ? Success(request)
                : Failure(request, reverseScrollError);
        }

        if (commandText.StartsWith("inventory-use-item ", StringComparison.OrdinalIgnoreCase))
        {
            if (!uint.TryParse(commandText.Substring("inventory-use-item ".Length).Trim(), out var itemId))
                return Failure(request, "Invalid item ID.");
            return WorkerInventory.TryUseByItemId(itemId, out var useItemError)
                ? Success(request)
                : Failure(request, useItemError);
        }

        if (commandText.StartsWith("inventory-sell ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("inventory-sell ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sellSlot)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sellAmount)
            )
                return Failure(request, "Valid item slot and sale amount are required.");
            return WorkerInventory.TrySell(sellSlot, sellAmount, out var sellError)
                ? Success(request)
                : Failure(request, sellError);
        }

        if (commandText.StartsWith("inventory-drop ", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(commandText.Substring("inventory-drop ".Length).Trim(), out var slot))
                return Failure(request, "Invalid item slot.");
            return WorkerInventory.TryDrop(slot, out var error) ? Success(request) : Failure(request, error);
        }

        if (commandText.StartsWith("inventory-move ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("inventory-move ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 2
                || !int.TryParse(parts[0], out var sourceSlot)
                || !int.TryParse(parts[1], out var destinationSlot)
            )
                return Failure(request, "Valid source and destination slots are required.");
            var amount = 0;
            if (parts.Length > 2 && !int.TryParse(parts[2], out amount))
                return Failure(request, "Invalid item amount.");
            return WorkerInventory.TryMove(sourceSlot, destinationSlot, amount, out var error)
                ? Success(request)
                : Failure(request, error);
        }

        if (commandText.StartsWith("inventory-pet-deposit ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("inventory-pet-deposit ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 1 || !int.TryParse(parts[0], out var sourceSlot))
                return Failure(request, "A valid inventory slot is required.");
            var destinationSlot = -1;
            if (parts.Length > 1 && !int.TryParse(parts[1], out destinationSlot))
                return Failure(request, "Invalid ability pet storage slot.");
            return WorkerInventory.TryMoveToPetStorage(sourceSlot, destinationSlot, out var petError)
                ? Success(request)
                : Failure(request, petError);
        }

        if (commandText.StartsWith("inventory-pet-withdraw ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("inventory-pet-withdraw ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 1 || !int.TryParse(parts[0], out var sourceSlot))
                return Failure(request, "A valid ability pet storage slot is required.");
            var destinationSlot = -1;
            if (parts.Length > 1 && !int.TryParse(parts[1], out destinationSlot))
                return Failure(request, "Invalid inventory destination slot.");
            return WorkerInventory.TryMoveFromPetStorage(sourceSlot, destinationSlot, out var petError)
                ? Success(request)
                : Failure(request, petError);
        }

        if (commandText.Equals("inventory-sort", StringComparison.OrdinalIgnoreCase))
        {
            return WorkerInventory.TrySort(out var error) ? Success(request) : Failure(request, error);
        }

        if (commandText.StartsWith("inventory-equip ", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(commandText.Substring("inventory-equip ".Length).Trim(), out var equipSlot))
                return Failure(request, "Invalid inventory slot.");
            return WorkerInventory.TryEquip(equipSlot, out var equipError)
                ? Success(request)
                : Failure(request, equipError);
        }

        if (commandText.StartsWith("inventory-unequip ", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(commandText.Substring("inventory-unequip ".Length).Trim(), out var unequipSlot))
                return Failure(request, "Invalid equipment slot.");
            return WorkerInventory.TryUnequip(unequipSlot, out var unequipError)
                ? Success(request)
                : Failure(request, unequipError);
        }

        if (commandText.Equals("quest-available", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");
            return new WorkerResponse
            {
                Id = request.Id,
                Success = true,
                Data = WorkerQuests.CreateAvailableSnapshot(),
            };
        }

        if (commandText.Equals("quest-state", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");
            return new WorkerResponse
            {
                Id = request.Id,
                Success = true,
                Data = WorkerQuests.CreateSnapshot(),
            };
        }

        if (commandText.StartsWith("map-npc-supplies-claim ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("map-npc-supplies-claim ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 2
                || !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rewardId)
                || rewardId == 0
            )
                return Failure(request, "Valid NPC code and reward item ID are required.");

            return QuestInteraction.TryClaimSupplyReward(parts[0], rewardId, out var claimData, out var claimError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = claimData,
                }
                : Failure(request, claimError);
        }

        if (commandText.StartsWith("map-npc-supplies ", StringComparison.OrdinalIgnoreCase))
        {
            var npcCode = commandText.Substring("map-npc-supplies ".Length).Trim();
            return QuestInteraction.TryGetSupplyRewards(npcCode, out var supplyData, out var supplyError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = supplyData,
                }
                : Failure(request, supplyError);
        }

        if (commandText.StartsWith("quest-npc-talk ", StringComparison.OrdinalIgnoreCase))
        {
            var npcCode = commandText.Substring("quest-npc-talk ".Length).Trim();
            return QuestInteraction.TryTalk(npcCode, out var talkData, out var talkError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = talkData,
                }
                : Failure(request, talkError);
        }

        if (commandText.StartsWith("quest-npc-accept-all ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("quest-npc-accept-all ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return Failure(request, "An NPC code is required.");
            var npcCode = parts[0];
            List<uint> allowedQuestIds = null;
            if (parts.Length > 1)
            {
                allowedQuestIds = new List<uint>();
                foreach (var token in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (
                        uint.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var questId)
                        && questId != 0
                    )
                        allowedQuestIds.Add(questId);
                }
            }
            return QuestInteraction.TryAcceptAll(
                npcCode,
                allowedQuestIds,
                out var acceptAllData,
                out var acceptAllError
            )
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = acceptAllData,
                }
                : Failure(request, acceptAllError);
        }

        if (
            commandText.Equals("quest-region-accept-all", StringComparison.OrdinalIgnoreCase)
            || commandText.Equals("quest-accept-all-region", StringComparison.OrdinalIgnoreCase)
        )
        {
            return QuestInteraction.TryAcceptAllInRegion(out var acceptRegionData, out var acceptRegionError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = acceptRegionData,
                }
                : Failure(request, acceptRegionError);
        }

        if (
            commandText.Equals("quest-region-complete-all", StringComparison.OrdinalIgnoreCase)
            || commandText.Equals("quest-region-deliver-all", StringComparison.OrdinalIgnoreCase)
            || commandText.Equals("quest-region-give-all", StringComparison.OrdinalIgnoreCase)
            || commandText.Equals("quest-complete-all-region", StringComparison.OrdinalIgnoreCase)
        )
        {
            return QuestInteraction.TryCompleteAllInRegion(out var completeRegionData, out var completeRegionError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = completeRegionData,
                }
                : Failure(request, completeRegionError);
        }

        if (commandText.StartsWith("quest-npc-select ", StringComparison.OrdinalIgnoreCase))
        {
            if (
                !int.TryParse(
                    commandText.Substring("quest-npc-select ".Length).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var optionIndex
                )
            )
                return Failure(request, "Invalid quest dialog option.");

            return QuestInteraction.TrySelectOption(optionIndex, out var selectData, out var selectError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = selectData,
                }
                : Failure(request, selectError);
        }

        if (commandText.StartsWith("quest-npc-complete-all ", StringComparison.OrdinalIgnoreCase))
        {
            var npcCode = commandText.Substring("quest-npc-complete-all ".Length).Trim();
            return QuestInteraction.TryCompleteAllFromNpc(
                npcCode,
                out var completedCount,
                out var completed,
                out var completeError
            )
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = new { Completed = completedCount, Quests = completed },
                }
                : Failure(request, completeError);
        }

        if (commandText.StartsWith("quest-npc-reward ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = commandText
                .Substring("quest-npc-reward ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                parts.Length < 1
                || !uint.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var questId)
                || questId == 0
            )
                return Failure(request, "A valid quest ID is required.");
            uint rewardItemId = 0;
            if (
                parts.Length > 1
                && !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out rewardItemId)
            )
                return Failure(request, "Invalid reward item ID.");

            return QuestInteraction.TrySelectReward(questId, rewardItemId, out var rewardData, out var rewardError)
                ? new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = rewardData,
                }
                : Failure(request, rewardError);
        }

        if (commandText.Equals("pet-state", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");
            return new WorkerResponse
            {
                Id = request.Id,
                Success = true,
                Data = WorkerPets.CreateSnapshot(),
            };
        }

        if (commandText.StartsWith("pet-action ", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");
            var parts = commandText.Substring("pet-action ".Length).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !uint.TryParse(parts[1], out var petUid))
                return Failure(request, "A pet action and UID are required.");
            uint targetUid = 0;
            if (parts.Length > 2 && !uint.TryParse(parts[2], out targetUid))
                return Failure(request, "Invalid target UID.");
            return WorkerPets.TryAction(parts[0], petUid, targetUid, out var petError)
                ? Success(request)
                : Failure(request, petError);
        }

        if (commandText.StartsWith("learn-skill ", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");
            if (!uint.TryParse(commandText.Substring("learn-skill ".Length).Trim(), out var learnSkillId))
                return Failure(request, "Invalid skill ID.");
            if (!SkillProgression.LearnSkill(learnSkillId, out var errorCode))
                return Failure(request, FormatSkillError(errorCode));

            return Success(request);
        }

        if (commandText.StartsWith("raise-mastery ", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");

            var parts = commandText
                .Substring("raise-mastery ".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !uint.TryParse(parts[0], out var masteryId))
                return Failure(request, "Invalid mastery ID.");
            if (!byte.TryParse(parts.Length > 1 ? parts[1] : "1", out var levels) || levels == 0)
                levels = 1;

            var levelingConfig = PlayerConfig.Profile.Leveling;
            var masteryLevelLimit = Skills.GetMasteryLevelLimit(Game.Player.Level);
            var totalLevelLimit = Skills.GetTotalMasteryLimit(
                Game.Player.Level,
                levelingConfig?.MasteryLimitMultiplier ?? Skills.DefaultTotalMasteryLimitMultiplier,
                levelingConfig?.MasteryLimitExtra ?? 0
            );
            for (var index = 0; index < levels; index++)
            {
                var mastery = Game.Player.Skills.GetMasteryInfoById(masteryId);
                if (mastery != null && mastery.Level >= masteryLevelLimit)
                    return Failure(request, $"Mastery limit reached ({mastery.Level}/{masteryLevelLimit}).");
                var totalMasteryLevel = Game.Player.Skills.TotalMasteryLevel;
                if (totalMasteryLevel >= totalLevelLimit)
                    return Failure(request, $"Total mastery limit reached ({totalMasteryLevel}/{totalLevelLimit}).");
                if (!SkillProgression.RaiseMastery(masteryId, 1, out var errorCode))
                    return Failure(request, FormatSkillError(errorCode));
            }

            return Success(request);
        }

        if (commandText.StartsWith("cast-skill ", StringComparison.OrdinalIgnoreCase))
        {
            if (!Game.Ready || Game.Player == null)
                return Failure(request, "The session is not connected to a character.");
            if (!uint.TryParse(commandText.Substring("cast-skill ".Length).Trim(), out var skillId))
                return Failure(request, "Invalid skill ID.");

            var skill = Game.Player.Skills.GetSkillInfoById(skillId);
            if (skill == null)
                return Failure(request, "The skill was not found on this character.");

            if (skill.IsAttack)
            {
                var targetId = Game.SelectedEntity?.UniqueId ?? 0;
                if (targetId == 0)
                    return Failure(request, "Select a target before casting an attack skill.");
                if (!SkillManager.CastSkill(skill, targetId))
                    return Failure(request, "The attack skill could not be cast.");
            }
            else
            {
                SkillManager.CastBuff(skill);
            }

            return Success(request);
        }

        if (commandText.StartsWith("client-volume ", StringComparison.OrdinalIgnoreCase))
        {
            if (
                !int.TryParse(commandText.Substring("client-volume ".Length).Trim(), out var volume)
                || volume < 0
                || volume > 100
            )
                return Failure(request, "Client volume must be between 0 and 100.");

            ClientManager.SetVolume(volume);
            return Success(request);
        }

        switch (commandText.ToLowerInvariant())
        {
            case "launch-client":
                if (ClientManager.IsRunning)
                    return Failure(request, "The client is already running.");

                CLIManager.Execute("start-client", Array.Empty<string>());
                return Success(request);

            case "launch-clientless":
                CLIManager.Execute("start-clientless", Array.Empty<string>());
                return Success(request);

            case "show":
            case "hide":
                if (!ClientManager.IsRunning)
                    return Failure(request, "The client is not running.");

                ClientManager.SetVisible(request.Command.Equals("show", StringComparison.OrdinalIgnoreCase));
                return Success(request);

            case "go-clientless":
                if (Game.Clientless)
                    return Failure(request, "The session is already clientless.");
                if (!ClientManager.IsRunning)
                    return Failure(request, "The client is not running.");
                if (Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
                    return Failure(request, "The client is not connected to the game server yet.");

                CLIManager.Execute("go-clientless", Array.Empty<string>());
                return Success(request);

            case "attach-client":
                if (!Game.Clientless)
                    return Failure(request, "The session is not clientless.");
                if (ClientManager.IsRunning || ClientlessManager.IsAttachingClient)
                    return Failure(request, "A game client is already running or attaching.");
                if (Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
                    return Failure(request, "The session is not connected to the game server yet.");
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");
                if (!Game.Player.CanUseReturnScroll())
                    return Failure(request, "A usable return scroll is required to attach the client.");

                CLIManager.Execute("attach-client", Array.Empty<string>());
                return Success(request);

            case "start-bot":
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");

                if (Kernel.Bot == null)
                    return Failure(request, "The bot runtime is not initialized.");

                Kernel.Bot.Start();
                return Success(request);

            case "stop-bot":
                if (Kernel.Bot == null)
                    return Failure(request, "The bot runtime is not initialized.");

                if (Kernel.Bot.Running)
                    Kernel.Bot.Stop();
                return Success(request);

            case "disconnect":
                if (Kernel.Proxy == null)
                    return Failure(request, "There is no active game connection.");

                Game.SuppressAutoLogin = true;
                ClientlessManager.CancelPendingReconnect();
                Kernel.Bot?.Stop();
                if (!ClientlessManager.Disconnect())
                {
                    Game.SuppressAutoLogin = false;
                    return Failure(request, "There is no active game connection.");
                }

                return Success(request);

            case "inventory-state":
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");

                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = WorkerInventory.CreateSnapshot(),
                };

            case "session-state":
                var currentPlayer = Game.Player;
                var currentPosition = currentPlayer?.Position;
                var currentLevelData =
                    currentPlayer != null ? Game.ReferenceManager?.GetRefLevel(currentPlayer.Level) : null;
                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = new
                    {
                        ClientRunning = ClientManager.IsRunning,
                        Clientless = Game.Clientless,
                        ClientVisible = ClientManager.IsVisible,
                        GameReady = Game.Ready,
                        PlayerConnected = Game.Ready && currentPlayer != null,
                        BotRunning = Kernel.Bot?.Running == true,
                        Character = currentPlayer?.Name ?? string.Empty,
                        CharacterModel = currentPlayer?.Id ?? 0,
                        CharacterLevel = currentPlayer?.Level ?? 0,
                        CharacterRace = CharacterAppearance.GetRace(currentPlayer?.Id ?? 0),
                        CharacterUniqueId = currentPlayer?.UniqueId ?? 0,
                        CharacterPortrait = CharacterAppearance.GetPortraitFile(currentPlayer?.Id ?? 0),
                        ServerName = Game.JoinedServer ?? string.Empty,
                        X = currentPosition?.X ?? 0,
                        Y = currentPosition?.Y ?? 0,
                        Z = currentPosition?.ZOffset ?? 0,
                        Region = currentPosition?.Region.Id ?? 0,
                        Health = currentPlayer?.Health ?? 0,
                        MaximumHealth = currentPlayer?.MaximumHealth ?? 0,
                        Mana = currentPlayer?.Mana ?? 0,
                        MaximumMana = currentPlayer?.MaximumMana ?? 0,
                        Experience = currentPlayer?.Experience ?? 0,
                        MaximumExperience = currentLevelData?.Exp_C ?? 0,
                        SkillExperience = currentPlayer?.SkillExperience ?? 0,
                        SkillPoints = currentPlayer?.SkillPoints ?? 0,
                        StatPoints = currentPlayer?.StatPoints ?? 0,
                        BerzerkPoints = currentPlayer?.BerzerkPoints ?? 0,
                        Gold = currentPlayer?.Gold ?? 0,
                        Strength = currentPlayer?.Strength ?? 0,
                        Intelligence = currentPlayer?.Intelligence ?? 0,
                    },
                };

            case "leveling-state":
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");

                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = LevelingStatCalculator.Calculate(Game.Player, PlayerConfig.Profile.Leveling),
                };

            case "skills-state":
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");

                var player = Game.Player;
                var masteryNames = new Dictionary<uint, string>();
                var masteries = new List<object>();
                foreach (var mastery in player.Skills.Masteries)
                {
                    var masteryName = mastery.Record?.Name ?? mastery.Id.ToString();
                    masteryNames[mastery.Id] = masteryName;
                    masteries.Add(
                        new
                        {
                            Id = mastery.Id,
                            Name = masteryName,
                            NameCode = mastery.Record?.NameCode ?? string.Empty,
                            Level = mastery.Level,
                        }
                    );
                }
                masteryNames[0] = "Ability";

                var skillsData = new List<object>();
                var seenSkillIds = new HashSet<uint>();
                player.TryGetAbilitySkills(out var abilitySkills);
                foreach (var skill in player.Skills.KnownSkills.Concat(abilitySkills))
                {
                    if (skill?.Record == null || !skill.Enabled || skill.IsPassive || !seenSkillIds.Add(skill.Id))
                        continue;

                    var masteryId = (uint)Math.Max(skill.Record.ReqCommon_Mastery1, 0);
                    if (!masteryNames.TryGetValue(masteryId, out var masteryName))
                        masteryName = masteryId == 0 ? "Ability" : masteryId.ToString();

                    var isLowLevel = false;
                    try
                    {
                        isLowLevel = skill.IsLowLevel();
                    }
                    catch { }

                    skillsData.Add(
                        new
                        {
                            Id = skill.Id,
                            Name = skill.Record.GetRealName(),
                            Level = skill.Record.Basic_Level,
                            MasteryId = masteryId,
                            MasteryName = masteryName,
                            GroupId = skill.Record.GroupID,
                            BasicGroup = skill.Record.Basic_Group,
                            SkillTab = skill.Record.UI_SkillTab,
                            SkillPage = skill.Record.UI_SkillPage,
                            SkillColumn = skill.Record.UI_SkillColumn,
                            SkillRow = skill.Record.UI_SkillRow,
                            IsAttack = skill.IsAttack,
                            IsImbue = skill.IsImbue,
                            IsLowLevel = isLowLevel,
                            CanBeCasted = skill.CanBeCasted,
                            CooldownRemaining = skill.CooldownRemainingMilliseconds,
                            TargetRequired = skill.Record.Target_Required,
                            IconFile = skill.Record.UI_IconFile,
                            IsTeleport = skill.Record.Action_ActionDuration == 0
                                && skill.Record.Params.Count > 2
                                && skill.Record.Params[2] == 500,
                            IsResurrection = (
                                skill.Record.TargetEtc_SelectDeadBody && !skill.Record.TargetGroup_Enemy_M
                            )
                                || skill.Record.GroupID == 659,
                        }
                    );
                }

                var knownSkills = player
                    .Skills.KnownSkills.Where(skill => skill?.Record != null)
                    .Select(skill => new
                    {
                        Id = skill.Id,
                        Level = skill.Record.Basic_Level,
                        GroupId = skill.Record.GroupID,
                    })
                    .ToList();

                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = new
                    {
                        Ready = true,
                        Character = player.Name ?? string.Empty,
                        Level = player.Level,
                        Masteries = masteries,
                        Skills = skillsData,
                        KnownSkills = knownSkills,
                    },
                };

            case "reload-player-config":
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");

                PlayerConfig.Load(Game.Player.Name);
                EventManager.FireEvent("OnSavePlayerConfig");
                return Success(request);

            case "reload-global-config":
                GlobalConfig.Load();
                EventManager.FireEvent("OnSaveGlobalConfig");
                return Success(request);

            case "reload-profile-catalog":
                ProfileManager.Reload();
                return Success(request);

            case "training-position":
                if (!Game.Ready || Game.Player == null)
                    return Failure(request, "The session is not connected to a character.");

                var position = Game.Player.Position;
                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = new
                    {
                        Region = position.Region.Id,
                        X = position.XOffset,
                        Y = position.YOffset,
                        Z = position.ZOffset,
                    },
                };

            case "training-report":
                var statisticsProvider = Kernel
                    .PluginManager.Extensions.Values.OfType<IWorkerStatisticsProvider>()
                    .FirstOrDefault();
                if (statisticsProvider == null)
                    return Failure(request, "The statistics provider is not installed in this worker.");

                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Data = statisticsProvider.GetStatisticsReport(),
                };

            case "python":
                if (string.IsNullOrWhiteSpace(request.Script))
                    return Failure(request, "Python source cannot be empty.");

                var scriptExecutor = Kernel
                    .PluginManager.Extensions.Values.OfType<IWorkerScriptExecutor>()
                    .FirstOrDefault();
                if (scriptExecutor == null)
                    return Failure(request, "The Python script executor is not installed in this worker.");

                var output = scriptExecutor
                    .ExecuteScriptAsync(request.Script, request.Args ?? Array.Empty<string>())
                    .GetAwaiter()
                    .GetResult();
                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = true,
                    Output = output,
                };
        }

        if (request.Command.Equals("shutdown", StringComparison.OrdinalIgnoreCase))
            return new WorkerResponse { Id = request.Id, Success = true };

        var commandHandler = Kernel
            .PluginManager.Extensions.Values.OfType<IWorkerCommandHandler>()
            .FirstOrDefault(handler => handler.CanHandleWorkerCommand(commandText));
        if (commandHandler != null)
        {
            try
            {
                var result = commandHandler
                    .HandleWorkerCommandAsync(commandText, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
                return new WorkerResponse
                {
                    Id = request.Id,
                    Success = result?.Success == true,
                    Error = result?.Error,
                    Output = result?.Output,
                    Data = result?.Data,
                };
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Worker plugin command '{commandText}' failed: {exception}");
                return Failure(request, exception.Message);
            }
        }

        return Failure(request, $"Unknown worker command '{request.Command}'.");
    }

    private static string FormatSkillError(ushort errorCode)
    {
        if (errorCode == 0)
            return "The server did not accept the skill request.";
        if (Enum.IsDefined(typeof(SkillLearnErrorCode), errorCode))
            return ((SkillLearnErrorCode)errorCode).ToString();
        if (Enum.IsDefined(typeof(SkillMasteryLearnErrorCodes), errorCode))
            return ((SkillMasteryLearnErrorCodes)errorCode).ToString();

        return $"Skill request failed (0x{errorCode:X4}).";
    }

    private static WorkerResponse Failure(WorkerRequest request, string error)
    {
        return new WorkerResponse
        {
            Id = request.Id,
            Success = false,
            Error = error,
        };
    }

    private static WorkerResponse Success(WorkerRequest request)
    {
        return new WorkerResponse { Id = request.Id, Success = true };
    }

    private static void Write(StreamWriter output, WorkerResponse response)
    {
        output.WriteLine(JsonSerializer.Serialize(response, WorkerProtocol.JsonOptions));
    }

    private static void ShutdownWorker()
    {
        try
        {
            Kernel.Bot?.Stop();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Could not stop the bot runtime: {exception}");
        }

        try
        {
            Kernel.Proxy?.Shutdown();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Could not stop the proxy: {exception}");
        }

        try
        {
            ClientManager.Kill();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Could not stop the game client: {exception}");
        }
    }
}
