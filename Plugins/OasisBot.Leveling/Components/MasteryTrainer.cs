using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;

namespace OasisBot.Leveling.Components;

internal sealed class MasteryTrainer
{
    private const int MaxMasteryLevel = 120;
    private const int ResponseTimeoutMilliseconds = 2000;
    private static readonly TimeSpan StepDelay = TimeSpan.FromMilliseconds(300);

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
        if (!config.AutoLearnMastery || config.SelectedMasteryIds == null || config.SelectedMasteryIds.Count == 0)
            return;
        if (!Kernel.Bot.Running && !config.LearnMasteryWhenBotStopped)
            return;
        if (!ReferenceEquals(Game.Player, player))
            return;

        var levelGap = Math.Max(0, config.MasteryGap);
        var targetLevel = Math.Clamp(player.Level - levelGap, 0, MaxMasteryLevel);
        var availableSkillPoints = player.SkillPoints;
        var selectedIds = config.SelectedMasteryIds.Distinct().ToArray();

        while (true)
        {
            if (!ReferenceEquals(Game.Player, player))
                return;

            var candidate = FindNextMastery(
                player,
                selectedIds,
                targetLevel,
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
            if (mastery == null || mastery.Level >= targetLevel)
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
}
