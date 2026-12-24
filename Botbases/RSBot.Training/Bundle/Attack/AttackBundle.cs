using System;
using System.Collections.Concurrent;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;

namespace RSBot.Training.Bundle.Attack;

internal class AttackBundle : IBundle
{
    private const int TeleportHitGraceMs = 5000;

    private readonly ConcurrentDictionary<uint, int> _lastHitTicks = new();

    /// <summary>
    ///     The last tick count for checking func call
    /// </summary>
    private int _lastTick = Kernel.TickCount;

    public AttackBundle()
    {
        EventManager.SubscribeEvent("OnEntityHit", new Action<uint, uint, uint, int, bool>(OnEntityHit));
    }

    private void OnEntityHit(uint actionId, uint executorId, uint targetId, int damage, bool critical)
    {
        _lastHitTicks[targetId] = Kernel.TickCount;

        if (_lastHitTicks.Count <= 256)
            return;

        foreach (var key in _lastHitTicks.Keys)
        {
            if (_lastHitTicks.TryGetValue(key, out var tick) && Kernel.TickCount - tick >= TeleportHitGraceMs)
                _lastHitTicks.TryRemove(key, out _);
        }
    }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (Game.SelectedEntity == null || !Game.Player.CanAttack)
            return;

        if (Game.SelectedEntity.IsBehindObstacle)
        {
            Log.Debug("Deselecting entity because it moved behind an obstacle!");

            if (Game.Player.InAction)
                SkillManager.CancelAction();

            Game.SelectedEntity?.TryDeselect();
            Game.SelectedEntity = null;

            return;
        }

        bool dontFollowMobs = PlayerConfig.Profile.Training.DontFollowMobs;
        if (dontFollowMobs && !Container.Bot.Area.IsInSight(Game.SelectedEntity))
        {
            Log.Debug("Deselecting entity because it moved far away from training area!");

            if (Game.Player.InAction)
                SkillManager.CancelAction();

            Game.SelectedEntity?.TryDeselect();
            Game.SelectedEntity = null;

            double distance = Game.Player.Position.DistanceTo(Container.Bot.Area.Position);
            bool hasCollision = Game.Player.Position.HasCollisionBetween(Container.Bot.Area.Position);

            if (distance > Container.Bot.Area.Radius && !hasCollision)
                Game.Player.MoveTo(Container.Bot.Area.Position, false);

            return;
        }

        var respectCooldowns = PlayerConfig.Profile.Training.RespectCooldowns;
        if (
            SkillManager.ImbueSkill != null
            && !Game.Player.State.HasActiveBuff(SkillManager.ImbueSkill, out _)
            && SkillManager.ImbueSkill.CanBeCastedWithCooldownPolicy(respectCooldowns)
        )
            SkillManager.ImbueSkill.Cast(buff: true);

        if (Kernel.TickCount - _lastTick < 500)
            return;

        _lastTick = Kernel.TickCount;

        //if (Game.Player.InAction && !SkillManager.IsLastCastedBasic)
        //  return;

        var useTeleportSkill = PlayerConfig.Profile.Skills.UseTeleportSkill;
        if (useTeleportSkill && CastTeleportation(respectCooldowns))
            return;

        //var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var skill = SkillManager.GetNextSkill();

        //Log.Debug($"Getnextskill: {stopwatch.ElapsedMilliseconds} Action:{Game.Player.InAction} Entity:{Game.SelectedEntity != null} LA:{SkillManager.IsLastCastedBasic} Skill:{skill}");

        if (!Game.Player.InAction)
            Log.Status("Attacking");

        if (skill == null)
        {
            if (Game.Player.InAction)
                return;

            if (PlayerConfig.Profile.Skills.UseDefaultAttack)
                SkillManager.CastAutoAttack();

            return;
        }

        if (Game.Player.InAction && SkillManager.IsLastCastedBasic)
            SkillManager.CancelAction();

        var uniqueId = Game.SelectedEntity?.UniqueId;
        if (uniqueId == null)
            return;

        skill?.Cast(uniqueId.Value);
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        _lastHitTicks.Clear();
    }

    public void Stop()
    {
        _lastHitTicks.Clear();
    }

    /// <summary>
    ///     Casts the teleportation skill if it's set up.
    /// </summary>
    /// <returns></returns>
    private bool CastTeleportation(bool respectCooldowns)
    {
        if (
            SkillManager.TeleportSkill?.CanBeCastedWithCooldownPolicy(respectCooldowns) != true
            || Game.SelectedEntity?.State.LifeState != LifeState.Alive
        )
            return false;

        var distanceToMonster = Game.SelectedEntity?.DistanceToPlayer ?? 0;
        var availableDistance = SkillManager.TeleportSkill.Record.Params[3] / 10;

        if (availableDistance <= 0)
        {
            Log.Warn("The selected teleportation skill does not have a distance. Is this really a teleport skill?");
            return false;
        }

        if (distanceToMonster <= 6)
            return false;

        if (
            _lastHitTicks.TryGetValue(Game.SelectedEntity.UniqueId, out var lastHitTick)
            && Kernel.TickCount - lastHitTick < TeleportHitGraceMs
        )
            return false;

        SkillManager.TeleportSkill.CastAt(Game.SelectedEntity.Position);

        Log.Debug(
            $"Used teleportation skill [{SkillManager.TeleportSkill.Record.GetRealName()}] (before: {distanceToMonster}m, travel: {availableDistance}m)"
        );

        return true;
    }
}
