using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;
using RSBot.Core.PlayerConfigProfile;

namespace OasisBot.Leveling.Components;

internal sealed class MasteryTrainer
{
    private const int ResponseTimeoutMilliseconds = 2000;
    private static readonly TimeSpan StepDelay = TimeSpan.FromMilliseconds(300);

    private static string _lastSkillStopReason;
    private static string _lastMasteryStopReason;
    private readonly object _syncRoot = new();
    private bool _running;
    private bool _pending;

    public void RequestUpdate()
    {
        lock (_syncRoot)
        {
            if (_running)
            {
                _pending = true;
                return;
            }

            _running = true;
        }

        _ = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                lock (_syncRoot)
                {
                    _pending = false;
                }

                var player = Game.Player;
                if (player != null)
                    await TrainAsync(player).ConfigureAwait(false);

                lock (_syncRoot)
                {
                    if (!_pending)
                    {
                        _running = false;
                        return;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            lock (_syncRoot)
            {
                _running = false;
                _pending = false;
            }

            Log.Debug($"[Leveling] Mastery learning failed: {exception.Message}");
        }
    }

    private static async Task TrainAsync(Player player)
    {
        var config = PlayerConfig.Profile.Leveling;
        if (config.SelectedMasteryIds == null || config.SelectedMasteryIds.Count == 0)
            return;

        var selectedIds = config.SelectedMasteryIds.Distinct().ToArray();
        var botRunning = Kernel.Bot?.Running == true;

        if (config.AutoLearnMastery && (botRunning || config.LearnMasteryWhenBotStopped))
            await TrainMasteriesAsync(player, config, selectedIds).ConfigureAwait(false);

        if (!botRunning && config.LearnMasterySkillsWhenBotStopped)
            await TrainMasterySkillsAsync(player, selectedIds).ConfigureAwait(false);
    }

    private static async Task TrainMasteriesAsync(Player player, LevelingConfig config, uint[] selectedIds)
    {
        if (!ReferenceEquals(Game.Player, player))
            return;

        var levelGap = Math.Max(0, config.MasteryGap);
        var masteryLevelLimit = Skills.GetMasteryLevelLimit(player.Level);
        var totalLevelLimit = Skills.GetTotalMasteryLimit(
            player.Level,
            config.MasteryLimitMultiplier,
            config.MasteryLimitExtra
        );
        var targetLevel = Math.Clamp(player.Level - levelGap, 0, masteryLevelLimit);
        var availableSkillPoints = player.SkillPoints;

        while (true)
        {
            if (!ReferenceEquals(Game.Player, player))
                return;

            var totalMasteryLevel = player.Skills.TotalMasteryLevel;
            if (totalMasteryLevel >= totalLevelLimit)
            {
                if (_lastMasteryStopReason != "total mastery limit")
                {
                    _lastMasteryStopReason = "total mastery limit";
                    Log.Notify(
                        $"[Leveling] Mastery learning stopped: total mastery limit reached ({totalMasteryLevel}/{totalLevelLimit})."
                    );
                }
                return;
            }

            _lastMasteryStopReason = null;
            var candidate = FindNextMastery(
                player,
                selectedIds,
                Math.Min(targetLevel, masteryLevelLimit),
                availableSkillPoints,
                out var skillPointCost
            );
            if (candidate == null)
                return;

            var nextLevel = (byte)(candidate.Level + 1);
            var masteryName = candidate.Record?.Name ?? candidate.Id.ToString();
            Log.Notify($"[Leveling] Learning mastery [{masteryName}] to level {nextLevel}...");

            if (!SkillProgression.RaiseMastery(candidate.Id, 1, out var errorCode))
            {
                Log.Debug(
                    $"[Leveling] Mastery learning stopped: the server rejected the request{(errorCode != 0 ? $" (0x{errorCode:X4})" : string.Empty)}."
                );
                return;
            }

            availableSkillPoints = availableSkillPoints > skillPointCost ? availableSkillPoints - skillPointCost : 0;
            await Task.Delay(StepDelay).ConfigureAwait(false);
        }
    }

    private static MasteryInfo FindNextMastery(
        Player player,
        IReadOnlyList<uint> selectedIds,
        int targetLevel,
        uint availableSkillPoints,
        out uint skillPointCost
    )
    {
        skillPointCost = 0;
        MasteryInfo best = null;
        var bestCost = 0u;

        foreach (var masteryId in selectedIds)
        {
            var mastery = player.Skills.GetMasteryInfoById(masteryId);
            if (
                mastery == null
                || mastery.Level >= targetLevel
                || mastery.Level >= Skills.GetMasteryLevelLimit(player.Level)
            )
                continue;

            var nextLevelNumber = mastery.Level + 1;
            if (nextLevelNumber > byte.MaxValue)
                continue;

            var refLevel = Game.ReferenceManager.GetRefLevel((byte)nextLevelNumber);
            if (refLevel == null)
                continue;

            var cost = (uint)Math.Max(0, refLevel.Exp_M);
            if (cost > availableSkillPoints)
                continue;

            if (best == null || mastery.Level < best.Level)
            {
                best = mastery;
                bestCost = cost;
            }
        }

        skillPointCost = bestCost;
        return best;
    }

    private sealed class SkillTreeCellState
    {
        public uint MasteryId { get; init; }
        public int GroupId { get; init; }
        public int Race { get; init; }
        public List<RefSkill> Levels { get; init; } = new();
        public int LearnedLevel { get; set; }
    }

    private static async Task TrainMasterySkillsAsync(Player player, uint[] selectedIds)
    {
        if (!ReferenceEquals(Game.Player, player) || Kernel.Bot?.Running == true)
            return;

        var skillData = Game.ReferenceManager?.SkillData;
        if (skillData == null || skillData.Count == 0)
            return;

        var selected = new HashSet<uint>(selectedIds);
        var characterRace = CharacterAppearance.GetRace(player.Id);
        var characterRaceValue =
            string.Equals(characterRace, "Chinese", StringComparison.OrdinalIgnoreCase) ? 0
            : string.Equals(characterRace, "European", StringComparison.OrdinalIgnoreCase) ? 1
            : -1;

        var cells = new List<SkillTreeCellState>();
        foreach (
            var masteryGroup in skillData
                .Values.Where(skill =>
                    skill != null
                    && skill.ReqCommon_Mastery1 > 0
                    && selected.Contains((uint)skill.ReqCommon_Mastery1)
                    && skill.UI_SkillTab != byte.MaxValue
                    && skill.UI_SkillColumn != byte.MaxValue
                    && skill.UI_SkillRow != byte.MaxValue
                    && skill.Basic_Level > 0
                    && skill.ReqLearn_SP > 0
                )
                .GroupBy(skill => skill.ReqCommon_Mastery1)
        )
        {
            var masteryId = (uint)masteryGroup.Key;
            var skills = masteryGroup.ToArray();
            if (characterRaceValue >= 0 && !MasteryMatchesRace(skills, characterRaceValue))
                continue;

            foreach (var rowGroup in skills.GroupBy(skill => (int)skill.UI_SkillColumn))
            {
                foreach (var cellGroup in rowGroup.GroupBy(skill => (int)skill.UI_SkillRow))
                {
                    var line = cellGroup
                        .GroupBy(skill => skill.GroupID)
                        .OrderByDescending(group => group.Count())
                        .ThenBy(group => group.Key)
                        .First();
                    var levels = line.GroupBy(skill => skill.Basic_Level)
                        .Select(group => group.OrderByDescending(skill => skill.ID).First())
                        .OrderBy(skill => skill.Basic_Level)
                        .ToList();
                    if (levels.Count == 0)
                        continue;

                    var groupId = line.Key;
                    var learnedLevel = 0;
                    foreach (var known in player.Skills.KnownSkills)
                    {
                        var knownRecord = known?.Record;
                        if (knownRecord == null)
                            continue;
                        if (knownRecord.GroupID != groupId && !levels.Any(level => level.ID == known.Id))
                            continue;
                        learnedLevel = Math.Max(learnedLevel, (int)knownRecord.Basic_Level);
                    }

                    cells.Add(
                        new SkillTreeCellState
                        {
                            MasteryId = masteryId,
                            GroupId = groupId,
                            Race = ResolveCellRace(levels),
                            Levels = levels,
                            LearnedLevel = learnedLevel,
                        }
                    );
                }
            }
        }

        if (cells.Count == 0)
            return;

        var availableSkillPoints = player.SkillPoints;
        var knownByGroup = new Dictionary<int, (uint Id, int Level)>();
        foreach (var skill in player.Skills.KnownSkills)
        {
            var record = skill?.Record;
            if (record == null || record.GroupID <= 0)
                continue;
            if (!knownByGroup.TryGetValue(record.GroupID, out var existing) || record.Basic_Level > existing.Level)
                knownByGroup[record.GroupID] = (skill.Id, record.Basic_Level);
        }

        var stopReason = string.Empty;
        var insufficientSp = false;

        async Task<(bool LearnedAny, bool Stop)> LearnCellAsync(SkillTreeCellState cell)
        {
            var learnedAny = false;
            foreach (var level in cell.Levels.Where(level => level.Basic_Level > cell.LearnedLevel))
            {
                if (!ReferenceEquals(Game.Player, player) || Kernel.Bot?.Running == true)
                    return (learnedAny, true);

                if (
                    !EvaluateLevel(
                        player,
                        cell,
                        level,
                        availableSkillPoints,
                        knownByGroup,
                        out var reason,
                        out var spMissing
                    )
                )
                {
                    if (string.IsNullOrEmpty(stopReason) && !string.IsNullOrEmpty(reason))
                        stopReason = reason;
                    if (spMissing)
                        insufficientSp = true;
                    return (learnedAny, spMissing);
                }

                var skillName = level.GetRealName();
                if (!SkillProgression.LearnSkill(level.ID, out var errorCode))
                {
                    if (string.IsNullOrEmpty(stopReason))
                        stopReason =
                            errorCode != 0
                                ? $"server rejected {skillName} lv.{level.Basic_Level} (0x{errorCode:X4})"
                                : $"server rejected {skillName} lv.{level.Basic_Level}";
                    return (learnedAny, false);
                }

                Log.Notify($"[Leveling] Learned mastery skill [{skillName}] lv.{level.Basic_Level}.");
                cell.LearnedLevel = level.Basic_Level;
                knownByGroup[cell.GroupId] = (level.ID, level.Basic_Level);
                availableSkillPoints =
                    availableSkillPoints > (uint)level.ReqLearn_SP ? availableSkillPoints - (uint)level.ReqLearn_SP : 0;
                learnedAny = true;
                await Task.Delay(StepDelay).ConfigureAwait(false);
            }

            return (learnedAny, false);
        }

        var initialLearned = cells.Where(cell => cell.LearnedLevel > 0).Sum(cell => cell.LearnedLevel);

        while (true)
        {
            if (!ReferenceEquals(Game.Player, player) || Kernel.Bot?.Running == true)
                return;

            var upgradedProgress = true;
            while (upgradedProgress)
            {
                upgradedProgress = false;
                foreach (var cell in cells.Where(cell => cell.LearnedLevel > 0))
                {
                    var result = await LearnCellAsync(cell).ConfigureAwait(false);
                    if (result.LearnedAny)
                        upgradedProgress = true;
                    if (result.Stop)
                        goto Finished;
                }
            }

            var neededGroups = new HashSet<int>();
            foreach (var cell in cells.Where(cell => cell.LearnedLevel > 0))
            {
                var nextLevel = cell.Levels.FirstOrDefault(level => level.Basic_Level > cell.LearnedLevel);
                if (nextLevel == null)
                    continue;
                if (
                    EvaluateLevel(player, cell, nextLevel, availableSkillPoints, knownByGroup, out _, out var spMissing)
                )
                    continue;
                if (spMissing)
                {
                    insufficientSp = true;
                    goto Finished;
                }
                foreach (
                    var (requiredGroup, requiredLevel) in new[]
                    {
                        (nextLevel.ReqLearn_Skill1, (int)nextLevel.ReqLearn_SkillLevel1),
                        (nextLevel.ReqLearn_Skill2, (int)nextLevel.ReqLearn_SkillLevel2),
                        (nextLevel.ReqLearn_Skill3, (int)nextLevel.ReqLearn_SkillLevel3),
                    }
                )
                {
                    if (requiredGroup <= 0)
                        continue;
                    if (!knownByGroup.TryGetValue(requiredGroup, out var known) || known.Level < requiredLevel)
                        neededGroups.Add(requiredGroup);
                }
            }

            var untouched = cells
                .Where(cell => cell.LearnedLevel <= 0)
                .OrderBy(cell => neededGroups.Contains(cell.GroupId) ? 0 : 1)
                .ToList();
            var untouchedProgress = false;
            foreach (var cell in untouched)
            {
                var result = await LearnCellAsync(cell).ConfigureAwait(false);
                if (result.LearnedAny)
                {
                    untouchedProgress = true;
                    break;
                }
                if (result.Stop)
                    goto Finished;
            }

            if (!untouchedProgress)
                break;
        }

        Finished:
        var learnedLevels = cells.Sum(cell => cell.LearnedLevel) - initialLearned;
        if (learnedLevels > 0)
        {
            _lastSkillStopReason = null;
            Log.Notify($"[Leveling] Mastery skill learning finished: {learnedLevels} skill level(s) learned.");
        }
        if (insufficientSp)
        {
            if (_lastSkillStopReason != "insufficient skill points")
            {
                _lastSkillStopReason = "insufficient skill points";
                Log.Notify("[Leveling] Mastery skill learning stopped: insufficient skill points.");
            }
        }
        else if (learnedLevels == 0 && !string.IsNullOrEmpty(stopReason))
        {
            if (!string.Equals(_lastSkillStopReason, stopReason, StringComparison.Ordinal))
            {
                _lastSkillStopReason = stopReason;
                Log.Debug($"[Leveling] Mastery skill learning stopped: {stopReason}.");
            }
        }
    }

    private static bool EvaluateLevel(
        Player player,
        SkillTreeCellState cell,
        RefSkill nextLevel,
        uint availableSkillPoints,
        Dictionary<int, (uint Id, int Level)> knownByGroup,
        out string reason,
        out bool insufficientSp
    )
    {
        reason = string.Empty;
        insufficientSp = false;

        if (!ReferenceEquals(Game.Player, player))
        {
            reason = "character changed";
            return false;
        }

        var currentMasteryLevel = player.Skills.GetMasteryInfoById(cell.MasteryId)?.Level ?? 0;
        if (nextLevel.ReqCommon_MasteryLevel1 > currentMasteryLevel)
        {
            reason = $"requires mastery lv.{nextLevel.ReqCommon_MasteryLevel1}";
            return false;
        }

        if (nextLevel.ReqCommon_Mastery2 > 0)
        {
            var secondMasteryLevel = player.Skills.GetMasteryInfoById((uint)nextLevel.ReqCommon_Mastery2)?.Level ?? 0;
            if (nextLevel.ReqCommon_MasteryLevel2 > secondMasteryLevel)
            {
                reason = $"requires mastery {nextLevel.ReqCommon_Mastery2} lv.{nextLevel.ReqCommon_MasteryLevel2}";
                return false;
            }
        }

        if (nextLevel.ReqCommon_Str > player.Strength)
        {
            reason = $"requires {nextLevel.ReqCommon_Str} STR";
            return false;
        }

        if (nextLevel.ReqCommon_Int > player.Intelligence)
        {
            reason = $"requires {nextLevel.ReqCommon_Int} INT";
            return false;
        }

        if (nextLevel.Basic_Level != cell.LearnedLevel + 1)
        {
            reason = "previous skill level is missing";
            return false;
        }

        var prerequisites = new[]
        {
            (nextLevel.ReqLearn_Skill1, (int)nextLevel.ReqLearn_SkillLevel1),
            (nextLevel.ReqLearn_Skill2, (int)nextLevel.ReqLearn_SkillLevel2),
            (nextLevel.ReqLearn_Skill3, (int)nextLevel.ReqLearn_SkillLevel3),
        };
        foreach (var (requiredGroup, requiredLevel) in prerequisites)
        {
            if (requiredGroup <= 0)
                continue;
            if (!knownByGroup.TryGetValue(requiredGroup, out var known) || known.Level < requiredLevel)
            {
                reason = $"requires skill group {requiredGroup} lv.{requiredLevel}";
                return false;
            }
        }

        if ((uint)Math.Max(0, nextLevel.ReqLearn_SP) > availableSkillPoints)
        {
            reason = $"insufficient skill points (need {nextLevel.ReqLearn_SP})";
            insufficientSp = true;
            return false;
        }

        return true;
    }

    private static int ResolveCellRace(IEnumerable<RefSkill> levels)
    {
        var races = levels.Select(level => (int)level.ReqLearn_Race).Where(race => race != 3).Distinct().ToArray();
        return races.Length == 1 ? races[0] : -1;
    }

    private static bool MasteryMatchesRace(IEnumerable<RefSkill> skills, int race)
    {
        var races = skills.Select(skill => (int)skill.ReqLearn_Race).Where(value => value != 3).Distinct().ToArray();
        return races.Length != 1 || races[0] == race;
    }
}
