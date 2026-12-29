using System;
using System.Collections.Concurrent;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Training.Bundle.Attack;

internal class AttackBundle : IBundle
{
    private const int TeleportHitGraceMs = 5000;

    private readonly ConcurrentDictionary<uint, int> _lastHitTicks = new();

    /// <summary>
    ///     The last tick count for checking func call
    /// </summary>
    private int _lastTick = Kernel.TickCount;

    /// <summary>
    ///     The unique identifier of the entity targeted by the current attack action.
    /// </summary>
    private uint _currentAttackTargetId;

    private uint _pendingSkillTargetId;
    private SkillInfo _pendingSkill;

    /// <summary>
    ///     Whether the server has confirmed that the current attack action is running.
    /// </summary>
    private bool _attackActionObserved;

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
        if (_currentAttackTargetId != 0)
        {
            if (Game.Player.InAction)
                _attackActionObserved = true;

            var targetStillAlive =
                SpawnManager.TryGetEntity<SpawnedBionic>(_currentAttackTargetId, out var actionTarget)
                && actionTarget.State.LifeState != LifeState.Dead
                && actionTarget.Health > 0;

            if (!targetStillAlive)
            {
                if (Game.Player.InAction)
                {
                    _currentAttackTargetId = 0;
                    _attackActionObserved = false;
                    SkillManager.CancelAction(0);
                }
            }
            else if (_attackActionObserved && !Game.Player.InAction)
            {
                _currentAttackTargetId = 0;
                _attackActionObserved = false;
            }
        }

        if (Game.SelectedEntity == null || !Game.Player.CanAttack)
            return;

        if (Game.SelectedEntity.State.LifeState != LifeState.Alive)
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

        if (Game.Player.InAction && !SkillManager.IsLastCastedBasic)
            return;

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

        var target = Game.SelectedEntity;
        if (_pendingSkillTargetId != target.UniqueId)
        {
            _pendingSkillTargetId = target.UniqueId;
            _pendingSkill = null;
        }

        var skill = _pendingSkill ?? SkillManager.GetNextSkill();
        if (skill != null)
            _pendingSkill = skill;

        //Log.Debug($"Getnextskill: {stopwatch.ElapsedMilliseconds} Action:{Game.Player.InAction} Entity:{Game.SelectedEntity != null} LA:{SkillManager.IsLastCastedBasic} Skill:{skill}");

        if (skill == null)
        {
            if (Game.Player.InAction)
                return;

            if (!PlayerConfig.Profile.Skills.UseDefaultAttack)
                return;

            if (!TryMoveIntoRange(target, SkillManager.GetWeaponRange()))
                return;

            if (SkillManager.CastAutoAttack())
            {
                _currentAttackTargetId = target.UniqueId;
                _attackActionObserved = false;
                Log.Status("Attacking");
            }

            return;
        }

        // Prepare the required weapon before closing distance so equipment swaps do not happen in melee range.
        if (!SkillManager.CheckSkillRequired(skill.Record))
        {
            _pendingSkill = null;
            _pendingSkillTargetId = 0;
            return;
        }

        var skillRange = SkillManager.GetSkillRange(skill);
        if (!TryMoveIntoRange(target, skillRange))
            return;

        if (Game.Player.InAction && SkillManager.IsLastCastedBasic)
            SkillManager.CancelAction();

        var uniqueId = target.UniqueId;
        if (SkillManager.CastSkill(skill, uniqueId))
        {
            _currentAttackTargetId = uniqueId;
            _attackActionObserved = false;
            _pendingSkill = null;
            _pendingSkillTargetId = 0;
            Log.Status("Attacking");
        }
    }

    private const float AttackRangeTolerance = 0.75f;
    private const float MoveDestinationTolerance = 1.5f;

    /// <summary>
    ///     Moves toward the target when it is outside the attack range.
    /// </summary>
    /// <returns><c>true</c> if the target is in range and attacking can continue.</returns>
    private static bool TryMoveIntoRange(SpawnedBionic target, float range)
    {
        if (target == null)
            return false;

        var distance = target.DistanceToPlayer;
        if (distance <= range + AttackRangeTolerance)
            return true;

        if (Game.Player.InAction)
            return false;

        // Replace any in-progress walk-around movement with movement toward the selected target.
        var alreadyMovingToTarget =
            Game.Player.Movement.Moving
            && Game.Player.Movement.HasDestination
            && Game.Player.Movement.Destination.DistanceTo(target.Position) <= MoveDestinationTolerance;

        if (!alreadyMovingToTarget)
            Game.Player.MoveTo(target.Position, false);

        return false;
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        _lastHitTicks.Clear();
        _currentAttackTargetId = 0;
        _attackActionObserved = false;
        _pendingSkill = null;
        _pendingSkillTargetId = 0;
    }

    public void Stop()
    {
        _lastHitTicks.Clear();
        _currentAttackTargetId = 0;
        _attackActionObserved = false;
        _pendingSkill = null;
        _pendingSkillTargetId = 0;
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

        var record = SkillManager.TeleportSkill.Record;
        if (record == null || record.Params.Count <= 3)
            return false;

        var distanceToMonster = Game.SelectedEntity?.DistanceToPlayer ?? 0;
        var availableDistance = record.Params[3] / 10f;

        if (availableDistance <= 0)
        {
            Log.Warn("The selected teleportation skill does not have a distance. Is this really a teleport skill?");
            return false;
        }

        var attackRange = GetEffectiveAttackRange();
        if (distanceToMonster <= attackRange + AttackRangeTolerance)
            return false;

        if (
            _lastHitTicks.TryGetValue(Game.SelectedEntity.UniqueId, out var lastHitTick)
            && Kernel.TickCount - lastHitTick < TeleportHitGraceMs
        )
            return false;

        var playerPosition = Game.Player.Position;
        var targetPosition = Game.SelectedEntity.Position;
        if (playerPosition.Region.Id == 0 || targetPosition.Region.Id != playerPosition.Region.Id)
            return false;

        var travelDistance = (float)Math.Min(distanceToMonster, availableDistance);
        var ratio = distanceToMonster > 0.01 ? travelDistance / distanceToMonster : 0d;
        var targetX = (float)(playerPosition.X + (targetPosition.X - playerPosition.X) * ratio);
        var targetY = (float)(playerPosition.Y + (targetPosition.Y - playerPosition.Y) * ratio);
        var targetZ = (float)(playerPosition.ZOffset + (targetPosition.ZOffset - playerPosition.ZOffset) * ratio);
        var destination = new Position(targetX, targetY, playerPosition.Region) { ZOffset = targetZ };

        if (!SkillManager.TeleportSkill.CastAt(destination))
        {
            Log.Debug(
                $"Failed to cast teleportation skill [{record.GetRealName()}] toward {Math.Round(travelDistance, 1)}m."
            );
            return false;
        }

        Log.Debug(
            $"Used teleportation skill [{record.GetRealName()}] (before: {distanceToMonster}m, travel: {travelDistance}m)"
        );

        return true;
    }

    private float GetEffectiveAttackRange()
    {
        var target = Game.SelectedEntity;
        var skill = _pendingSkill;
        if (skill == null && target != null)
        {
            var rarity = MonsterRarity.General;
            if (
                target is SpawnedMonster monster
                && SkillManager.Skills.TryGetValue(monster.Rarity, out var raritySkills)
                && raritySkills.Count > 0
            )
                rarity = monster.Rarity;
            skill = SkillManager.PeekNextSkill(rarity);
        }

        return skill != null ? SkillManager.GetSkillRange(skill) : SkillManager.GetWeaponRange();
    }
}
