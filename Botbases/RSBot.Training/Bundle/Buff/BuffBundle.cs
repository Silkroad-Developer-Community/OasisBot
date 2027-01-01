using System.Linq;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;

namespace RSBot.Training.Bundle.Buff;

internal class BuffBundle : IBundle
{
    private bool _invoked;
    private bool _buffBetweenAttacks { get; set; } = true;
    private bool _buffInBerserk { get; set; } = true;

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (_invoked)
            return;

        if ((Game.Player.Untouchable || Game.Player.InAction) && !_buffBetweenAttacks)
            return;
        if (Game.Player.Untouchable && _buffBetweenAttacks)
            return;
        if (Game.Player.Berzerking && !_buffInBerserk)
            return;

        try
        {
            _invoked = true;

            /*
             * #377
             * I think the bug now fixed but As a precaution, I find it appropriate to keep this solution here.
             * If the last fix is working, I will remove this code block from here in v2.4
             * Temporary fixer:
             * Issue: Sometimes the buffs dont removing with token from the active buffs list
             *      Problems:
             *          ActionBuffRemoveResponse:0xb072 does not calling
             *          There have another opcode for remove buff with token
             */
            foreach (
                var buff in SkillManager.Buffs.Union(new[] { SkillManager.ImbueSkill, SkillManager.ResurrectionSkill })
            )
            {
                if (buff == null)
                    continue;

                var isActive = Game.Player.State.HasActiveBuff(buff, out var info);
                if (isActive && buff.Isbugged && info.Isbugged)
                {
                    //#377 bug detected!
                    Log.Notify($"[#377] The buff [{buff.Token}-{buff.Record?.GetRealName()}] expired");

                    EventManager.FireEvent("OnRemoveBuff", info);

                    var playerSkill = Game.Player.Skills.GetSkillInfoById(info.Id);
                    playerSkill?.Reset();
                    Game.Player.State.TryRemoveActiveBuff(info.Token, out _);
                }
            }

            var respectCooldowns = PlayerConfig.Profile.Training.RespectCooldowns;
            var currentWeaponType = Game.Player.Inventory.GetItemAt(6)?.Record.TypeID4 ?? (byte)WeaponType.Any;
            var buffs = SkillManager
                .Buffs.Where(p =>
                    SkillManager.IsSkillAvailable(p)
                    && !SkillManager.IsBuffOnFailedCooldown(p)
                    && !Game.Player.State.HasActiveBuff(p, out _)
                    && p.CanBeCastedWithCooldownPolicy(respectCooldowns)
                    && !(Game.Player.InAction && !SkillManager.IsSkillWeaponReady(p.Record))
                )
                // Cast buffs that work with the current weapon first, then group the rest by
                // required weapon so each weapon swap covers as many buffs as possible.
                .OrderBy(p =>
                    p.Record.ReqCast_Weapon1 == WeaponType.Any
                    || (byte)p.Record.ReqCast_Weapon1 == currentWeaponType
                    || (byte)p.Record.ReqCast_Weapon2 == currentWeaponType
                        ? 0
                        : 1
                )
                .ThenBy(p => (byte)p.Record.ReqCast_Weapon1)
                .ToList();
            if (buffs.Count == 0)
                return;

            Log.Status("Buffing");

            SkillManager.BeginCastBatch();
            try
            {
                foreach (var buff in buffs)
                {
                    if (Game.Player.State.LifeState != LifeState.Alive || Game.Player.HasActiveVehicle)
                        break;

                    if (Game.Player.State.HasActiveBuff(buff, out _) && !buff.IsOnCooldown(respectCooldowns))
                        continue;

                    Log.Debug($"Trying to cast buff: {buff} {buff.Record.Basic_Code}");

                    buff.Cast(buff: true);
                }
            }
            finally
            {
                SkillManager.EndCastBatch();
            }
        }
        finally
        {
            _invoked = false;
        }
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        _buffBetweenAttacks = PlayerConfig.Profile.Skills.CastBuffsBetweenAttacks;
        _buffInBerserk = PlayerConfig.Profile.Skills.CastBuffsInBerserk;
        _invoked = false;
    }

    public void Stop()
    {
        _invoked = false;
    }
}
