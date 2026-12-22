using System;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace OasisBot.Leveling.Components;

internal sealed class StatPointAllocator
{
    private const int ResponseTimeoutMilliseconds = 2000;
    private static readonly TimeSpan StepDelay = TimeSpan.FromMilliseconds(250);

    private readonly object _syncRoot = new();
    private bool _running;
    private bool _pending;

    public void RequestAllocation()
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
                    await AllocateAsync(player).ConfigureAwait(false);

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

            Log.Debug($"[Leveling] Stat point allocation failed: {exception.Message}");
        }
    }

    private static async Task AllocateAsync(Player player)
    {
        var config = PlayerConfig.Profile.Leveling;
        if (!config.AutoAllocateStatPoints)
            return;
        if (!Kernel.Bot.Running && !config.AllocateStatPointsWhenBotStopped)
            return;
        if (player.StatPoints == 0)
            return;
        if (player.Strength == 0 && player.Intelligence == 0)
            return;

        var targetPercent = Math.Clamp(config.StrengthPercent, 0, 100);
        var equipment = LevelingStatCalculator.GetEquipmentStatBonuses(player);
        var includeEquipment = config.IncludeEquipmentInStatAllocation;
        var (currentStrength, currentIntelligence) = LevelingStatCalculator.GetEvaluatedStats(
            player,
            includeEquipment,
            equipment
        );
        var initialPoints = player.StatPoints;

        for (var allocated = 0; allocated < initialPoints; allocated++)
        {
            if (!ReferenceEquals(Game.Player, player) || player.StatPoints == 0)
                return;

            var choice = LevelingStatCalculator.ChooseNextStat(
                currentStrength,
                currentIntelligence,
                player.StatPoints,
                targetPercent
            );
            if (choice == StatAllocationChoice.None)
                return;

            var allocateStrength = choice == StatAllocationChoice.Strength;
            Log.Notify(
                $"[Leveling] Allocating stat point to {(allocateStrength ? "STR" : "INT")} "
                    + $"(target {targetPercent:0.##}% STR / {100 - targetPercent:0.##}% INT)."
            );

            if (!await AllocateSinglePointAsync(player, allocateStrength).ConfigureAwait(false))
                return;

            if (allocateStrength)
                currentStrength++;
            else
                currentIntelligence++;

            await Task.Delay(StepDelay).ConfigureAwait(false);
        }
    }

    private static async Task<bool> AllocateSinglePointAsync(Player player, bool strength)
    {
        if (!ReferenceEquals(Game.Player, player) || player.StatPoints == 0)
            return false;

        var statPointsBefore = player.StatPoints;
        var requestOpcode = strength ? (ushort)0x7050 : (ushort)0x7051;
        var responseOpcode = strength ? (ushort)0xB050 : (ushort)0xB051;

        var callback = new AwaitCallback(null, responseOpcode);
        var packet = new Packet(requestOpcode);
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        await callback.AwaitResponseAsync(ResponseTimeoutMilliseconds).ConfigureAwait(false);

        return ReferenceEquals(Game.Player, player) && player.StatPoints < statPointsBefore;
    }
}
