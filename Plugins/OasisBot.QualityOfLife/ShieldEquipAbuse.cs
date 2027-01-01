using System;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;

namespace OasisBot.QualityOfLife;

/// <summary>
///     Automatically equips a shield during a skill's recovery window.
///     Timing starts from the server's cast-begin response (0xB070) so the equip happens
///     after the server finishes casting and before the recovery action ends.
///     The shield is left equipped; weapon switching or the player can swap back later.
/// </summary>
internal static class ShieldEquipAbuse
{
    private const int EquipDelayAfterCastMs = 100;
    private const int EquipRetryIntervalMs = 150;

    private static readonly object Sync = new();
    private static int _castEndTick;
    private static int _recoveryEndTick;
    private static int _nextAttemptTick;
    private static bool _completed;
    private static bool _attemptInProgress;

    private static bool Enabled =>
        GlobalConfig.Profile?.QualityOfLife?.AbuseShieldEquipRecoveryTimeframe == true;

    public static void Initialize()
    {
        EventManager.SubscribeEvent("OnCastSkill", new Action<uint>(OnCastSkill));
    }

    private static void OnCastSkill(uint skillId)
    {
        if (!Enabled || skillId == 0 || Game.Player == null)
            return;

        var record =
            Game.Player.Skills.GetSkillInfoById(skillId)?.Record
            ?? Game.ReferenceManager.GetRefSkill(skillId);
        if (record == null)
            return;

        var castTime = Math.Max(0, record.Action_PreparingTime) + Math.Max(0, record.Action_CastingTime);
        var recoveryTime = Math.Max(0, record.Action_ActionDuration);
        if (recoveryTime <= 0)
            return;

        lock (Sync)
        {
            var now = Kernel.TickCount;
            _castEndTick = now + castTime + EquipDelayAfterCastMs;
            _recoveryEndTick = now + castTime + recoveryTime;
            _nextAttemptTick = _castEndTick;
            _completed = false;
        }

        Log.Debug(
            $"Shield equip abuse: armed for [{record.Basic_Code}] (cast {castTime}ms, recovery {recoveryTime}ms)."
        );
    }

    public static void OnTick()
    {
        if (!Enabled)
            return;

        lock (Sync)
        {
            if (_completed || _attemptInProgress || _recoveryEndTick == 0)
                return;

            var now = Kernel.TickCount;
            if (now >= _recoveryEndTick)
            {
                ClearState();
                return;
            }

            if (now < _castEndTick || now < _nextAttemptTick)
                return;

            _nextAttemptTick = now + EquipRetryIntervalMs;
            _attemptInProgress = true;
        }

        Task.Run(EquipShield);
    }

    public static void Reset()
    {
        lock (Sync)
            ClearState();
    }

    private static void EquipShield()
    {
        try
        {
            var player = Game.Player;
            if (player == null || player.HasActiveVehicle || player.State.LifeState == LifeState.Dead)
                return;

            var equipped = player.Inventory.GetItemAt(7);
            if (equipped?.Record.IsShield == true)
            {
                MarkCompleted();
                return;
            }

            var shield = player.Inventory.GetItem(item =>
                item.Record.IsShield && item.CanBeEquipped() && item.Slot != 7
            );
            if (shield == null)
            {
                MarkCompleted();
                return;
            }

            if (SkillManager.TryEquipShieldDuringRecovery())
            {
                Log.Debug($"Shield equip abuse: equipped [{shield.Record.GetRealName()}] during recovery.");
                MarkCompleted();
            }
            else
            {
                Log.Debug("Shield equip abuse: equip failed during cast end; retrying during recovery.");
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"Shield equip abuse failed: {exception.Message}");
        }
        finally
        {
            lock (Sync)
                _attemptInProgress = false;
        }
    }

    private static void MarkCompleted()
    {
        lock (Sync)
            _completed = true;
    }

    private static void ClearState()
    {
        _castEndTick = 0;
        _recoveryEndTick = 0;
        _nextAttemptTick = 0;
        _completed = false;
        _attemptInProgress = false;
    }
}
