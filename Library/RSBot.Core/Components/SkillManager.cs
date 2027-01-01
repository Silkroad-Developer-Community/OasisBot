using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Core.Components;

public static class SkillManager
{
    /// <summary>
    ///     Get the skill using index
    /// </summary>
    private static int _lastIndex;

    private static readonly ConcurrentDictionary<int, InventoryItem> WeaponCache = new();

    /// <summary>
    ///     Serializes equipment changes across threads (bot casts, weapon preparation, hooks).
    /// </summary>
    private static readonly object EquipmentSync = new();

    /// <summary>
    ///     Number of skill casts currently in flight (including equipment changes and response awaits).
    /// </summary>
    private static int _castInProgress;

    private static int _castBatchInProgress;

    /// <summary>
    ///     Gets whether a skill cast is currently being prepared or awaited.
    /// </summary>
    public static bool IsCastInProgress => Volatile.Read(ref _castInProgress) != 0;

    /// <summary>
    ///     Marks the start of a group of consecutive casts (for example a buff pass) so other
    ///     threads do not swap equipment between the individual casts.
    /// </summary>
    public static void BeginCastBatch() => Interlocked.Increment(ref _castBatchInProgress);

    public static void EndCastBatch() => Interlocked.Decrement(ref _castBatchInProgress);

    public static bool IsCastBatchInProgress => Volatile.Read(ref _castBatchInProgress) != 0;

    /// <summary>
    ///     Tracks when a failed buff cast may be retried (absolute tick count).
    /// </summary>
    private static readonly ConcurrentDictionary<uint, int> FailedBuffUntilTicks = new();

    private const int FailedBuffRetryDelayMs = 5000;
    private const int ServerRejectedBuffRetryDelayMs = 30000;

    /// <summary>
    ///     The last casted skill id
    /// </summary>
    public static uint LastCastedSkillId;

    /// <summary>
    ///     The last skill id sent to the server for casting.
    /// </summary>
    public static uint LastRequestedSkillId;

    /// <summary>
    ///     Basic skills
    /// </summary>
    private static HashSet<uint> _baseSkills = new();

    /// <summary>
    ///     Gets or sets the skills organized by their mob priority.
    /// </summary>
    /// <value>
    ///     The skills.
    /// </value>
    public static Dictionary<MonsterRarity, List<SkillInfo>> Skills { get; set; }

    /// <summary>
    ///     Gets or sets attack skill rotations for custom monster groups keyed by monster code name.
    /// </summary>
    public static Dictionary<string, List<SkillInfo>> MonsterGroupSkills { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Gets or sets the resurrection skill.
    /// </summary>
    /// <value>
    ///     The resurrection skill.
    /// </value>
    public static SkillInfo ResurrectionSkill { get; set; }

    /// <summary>
    ///     Gets or sets the imbue skill.
    /// </summary>
    /// <value>
    ///     The imbue skill.
    /// </value>
    public static SkillInfo ImbueSkill { get; set; }

    /// <summary>
    ///     Gets or sets the buffs.
    /// </summary>
    /// <value>
    ///     The buffs.
    /// </value>
    public static List<SkillInfo> Buffs { get; set; }

    /// <summary>
    ///     Gets or sets the teleport skill.
    /// </summary>
    public static SkillInfo TeleportSkill { get; set; }

    /// <summary>
    ///     Gets the config to always use skills in order.
    /// </summary>
    public static bool UseSkillsInOrder => PlayerConfig.Profile.Skills.UseSkillsInOrder;

    /// <summary>
    ///     Is the last action basic skill (Auto attack) <c>true</c>; otherwise <c>false</c>
    /// </summary>
    public static bool IsLastCastedBasic => _baseSkills.Contains(LastCastedSkillId);

    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    internal static void Initialize()
    {
        Skills = Enum.GetValues(typeof(MonsterRarity))
            .Cast<MonsterRarity>()
            .ToDictionary(v => v, v => new List<SkillInfo>());
        Buffs = new List<SkillInfo>();

        EventManager.SubscribeEvent("OnLoadGameData", OnLoadGamedData);
        EventManager.SubscribeEvent("OnCastSkill", new Action<uint>(OnCastSkill));

        Log.Debug($"Initialized [SkillManager] for [{Skills.Count}] different mob rarities!");
    }

    private static void OnLoadGamedData()
    {
        _baseSkills = Game.ReferenceManager.GetBaseSkills();
    }

    /// <summary>
    ///     Call after casted skill
    /// </summary>
    /// <param name="skillId">The casted skill id</param>
    private static void OnCastSkill(uint skillId)
    {
        LastCastedSkillId = skillId;
    }

    /// <summary>
    ///     Sets the skills.
    /// </summary>
    /// <param name="monsterRarity">The monster rarity.</param>
    /// <param name="skills">The skills.</param>
    public static void SetSkills(MonsterRarity monsterRarity, List<SkillInfo> skills)
    {
        if (Skills == null || !Skills.ContainsKey(monsterRarity))
            return;

        Skills[monsterRarity] = skills;
    }

    /// <summary>
    ///     Returns whether a recently failed buff is still inside its retry cooldown.
    /// </summary>
    public static bool IsBuffOnFailedCooldown(SkillInfo skill)
    {
        return skill != null
            && FailedBuffUntilTicks.TryGetValue(skill.Id, out var untilTick)
            && Kernel.TickCount < untilTick;
    }

    /// <summary>
    ///     Checks whether a skill is currently known or granted by an equipped ability item.
    /// </summary>
    public static bool IsSkillAvailable(SkillInfo skill)
    {
        if (skill == null || Game.Player == null)
            return false;

        if (Game.Player.Skills.HasSkill(skill.Id))
            return true;

        return Game.Player.TryGetAbilitySkills(out var abilitySkills) && abilitySkills.Any(p => p.Id == skill.Id);
    }

    /// <summary>
    ///     Gets the next skill.
    /// </summary>
    /// <returns></returns>
    public static List<SkillInfo> GetAttackSkillsForEntity(SpawnedEntity entity)
    {
        if (entity is SpawnedMonster monster)
        {
            var code = monster.Record?.CodeName;
            if (
                !string.IsNullOrWhiteSpace(code)
                && MonsterGroupSkills.TryGetValue(code.Trim(), out var groupSkills)
                && groupSkills.Count > 0
            )
                return groupSkills;

            if (Skills != null && Skills.TryGetValue(monster.Rarity, out var raritySkills) && raritySkills.Count > 0)
                return raritySkills;
        }

        if (
            Skills != null
            && Skills.TryGetValue(MonsterRarity.General, out var generalSkills)
            && generalSkills.Count > 0
        )
            return generalSkills;

        return null;
    }

    public static SkillInfo GetNextSkill()
    {
        var entity = Game.SelectedEntity;
        if (entity == null)
            return null;

        var availableSkills = GetAttackSkillsForEntity(entity);
        if (availableSkills == null || availableSkills.Count == 0)
            return null;

        var distance = Game.Player.Movement.Source.DistanceTo(entity.Movement.Source);

        var minDifference = double.MaxValue;
        //var weaponRange = 0;
        var closestSkill = default(SkillInfo);

        if (entity.State.HitState == ActionHitStateFlag.KnockDown)
        {
            // try to get attack skill for only knockdown states
            closestSkill = availableSkills.Find(p => p.Record.Params.Contains(25697));
        }
        else if (UseSkillsInOrder || distance < 10)
        {
            var respectCooldowns = PlayerConfig.Profile?.Training?.RespectCooldowns == true;
            var counter = -1;
            var skillCount = availableSkills.Count;
            while (skillCount > 0 && counter < skillCount)
            {
                counter++;
                _lastIndex++;

                if (_lastIndex > availableSkills.Count - 1)
                    _lastIndex = 0;

                if (availableSkills.Count <= _lastIndex)
                    continue;

                var selectedSkill = availableSkills[_lastIndex];
                if (!selectedSkill.CanBeCastedWithCooldownPolicy(respectCooldowns))
                    continue;

                closestSkill = selectedSkill;
                break;
            }

            //Debug.WriteLine($"while loop: {stopwatch.ElapsedMilliseconds}");
        }
        else
        {
            /*var weapon = Game.Player.Inventory.GetItemAt(6);
            if (weapon != null)
                weaponRange = weapon.Record.Range / 10;
            */

            var respectCooldowns = PlayerConfig.Profile?.Training?.RespectCooldowns == true;
            for (var i = 0; i < availableSkills.Count; i++)
            {
                var s = availableSkills[i];
                if (!s.CanBeCastedWithCooldownPolicy(respectCooldowns))
                    continue;

                var range = GetSkillRange(s);
                var canReach = range >= distance - 0.5;
                var difference = canReach ? Math.Max(0, range - distance) : 1000 + Math.Max(0, distance - range);
                if (minDifference > difference)
                {
                    minDifference = difference;
                    closestSkill = s;
                }
            }
            //Debug.WriteLine($"for loop: {stopwatch.ElapsedMilliseconds}");
        }

        return closestSkill;
    }

    /// <summary>
    ///     Peeks the next attack skill that would be selected for the given rarity without
    ///     advancing the skill rotation.
    /// </summary>
    public static SkillInfo PeekNextSkill(MonsterRarity rarity = MonsterRarity.General)
    {
        if (Skills == null || !Skills.TryGetValue(rarity, out var availableSkills) || availableSkills.Count == 0)
            return null;

        return PeekNextSkillFromList(availableSkills);
    }

    public static SkillInfo PeekNextSkill(SpawnedEntity entity)
    {
        var availableSkills = GetAttackSkillsForEntity(entity);
        if (availableSkills == null || availableSkills.Count == 0)
            return null;

        return PeekNextSkillFromList(availableSkills);
    }

    private static SkillInfo PeekNextSkillFromList(List<SkillInfo> availableSkills)
    {
        var respectCooldowns = PlayerConfig.Profile?.Training?.RespectCooldowns == true;
        var index = _lastIndex;
        for (var step = 0; step < availableSkills.Count; step++)
        {
            index++;
            if (index > availableSkills.Count - 1)
                index = 0;

            var skill = availableSkills[index];
            if (skill.CanBeCastedWithCooldownPolicy(respectCooldowns))
                return skill;
        }

        return null;
    }

    /// <summary>
    ///     Prepares the required weapon for the next attack skill before a target is selected.
    /// </summary>
    public static bool PrepareNextAttackWeapon(MonsterRarity rarity = MonsterRarity.General)
    {
        if (Game.Player == null || Game.Player.InAction || Game.Player.HasActiveVehicle || !Game.Ready)
            return false;

        if (IsCastInProgress || IsCastBatchInProgress)
            return false;

        lock (EquipmentSync)
        {
            if (Game.Player.InAction || IsCastInProgress || IsCastBatchInProgress)
                return false;

            var skill = PeekNextSkill(rarity);
            return skill != null && CheckSkillRequired(skill.Record);
        }
    }

    private static bool IsCachedWeaponValid(InventoryItem item)
    {
        return item != null && ReferenceEquals(Game.Player?.Inventory?.GetItemAt(item.Slot), item);
    }

    /// <summary>
    ///     Attempts to equip a shield during a skill recovery window: when the current action
    ///     prevents casting, swap to the shield defensively. A two-handed weapon is intentionally
    ///     allowed to be displaced into the inventory and swapped back on the next cast.
    /// </summary>
    public static bool TryEquipShieldDuringRecovery()
    {
        lock (EquipmentSync)
        {
            var player = Game.Player;
            if (player == null || player.HasActiveVehicle || player.State.LifeState == LifeState.Dead)
                return false;

            var equipped = player.Inventory.GetItemAt(7);
            if (equipped?.Record.IsShield == true)
                return true;

            var shield = player.Inventory.GetItem(item =>
                item.Record.IsShield && item.CanBeEquipped() && item.Slot != 7
            );
            if (shield == null)
                return false;

            using (InventoryAutoSortGuard.Suppress())
                return player.Inventory.MoveItem(shield.Slot, 7);
        }
    }

    private static InventoryItem FindBestWeaponForSkill(RefSkill skill)
    {
        if (skill.ReqCast_Weapon1 == WeaponType.Any)
            return null;

        var key = (int)skill.ReqCast_Weapon1 | ((int)skill.ReqCast_Weapon2 << 8);
        if (WeaponCache.TryGetValue(key, out var cached) && IsCachedWeaponValid(cached))
            return cached;

        var filter = new TypeIdFilter(p =>
            p.TypeID2 == 1
            && p.TypeID3 == 6
            && (
                p.TypeID4 == (byte)skill.ReqCast_Weapon1
                || ((byte)skill.ReqCast_Weapon2 != 0xFF && p.TypeID4 == (byte)skill.ReqCast_Weapon2)
            )
        );

        var weapon = Game.Player.Inventory.GetItemBest(filter);
        if (weapon != null)
            WeaponCache[key] = weapon;
        else
            WeaponCache.TryRemove(key, out _);

        return weapon;
    }

    /// <summary>
    ///     Gets the effective attack range of the currently equipped weapon.
    /// </summary>
    public static float GetWeaponRange(float fallback = 3f)
    {
        var weapon = Game.Player?.Inventory?.GetItemAt(6);
        var range = weapon?.Record?.Range / 10f ?? 0f;
        return range > 0 ? range : fallback;
    }

    /// <summary>
    ///     Gets the effective attack range of a skill. Weapon-dependent skills with no explicit
    ///     action range use the range of the weapon required by the skill.
    /// </summary>
    public static float GetSkillRange(SkillInfo skill, float fallback = 3f)
    {
        if (skill?.Record == null)
            return fallback;

        var actionRange = skill.Record.Action_Range / 10f;
        if (actionRange > 0)
            return actionRange;

        var currentWeapon = Game.Player?.Inventory?.GetItemAt(6);
        var weapon =
            skill.Record.ReqCast_Weapon1 == WeaponType.Any
                ? currentWeapon
                : FindBestWeaponForSkill(skill.Record) ?? currentWeapon;

        var range = weapon?.Record?.Range / 10f ?? 0f;
        return range > 0 ? range : fallback;
    }

    /// <summary>
    ///     Checks whether the currently equipped weapon already satisfies the skill requirement
    ///     without performing any equipment swap.
    /// </summary>
    public static bool IsSkillWeaponReady(RefSkill skill)
    {
        if (skill == null || skill.ReqCommon_Mastery1 == 1)
            return true;

        var currentWeapon = Game.Player?.Inventory?.GetItemAt(6);
        if (currentWeapon == null)
            return false;

        if (skill.ReqCast_Weapon1 == WeaponType.Any)
        {
            var hasRequirement = false;
            for (var i = 0; i < skill.Params.Count; i++)
            {
                if (skill.Params[i] != RefSkill.REQUIRED_ITEM)
                    continue;

                hasRequirement = true;
                var typeId3 = (byte)skill.Params[++i];
                var typeId4 = (byte)skill.Params[++i];
                if (currentWeapon.Record.TypeID3 == typeId3 && currentWeapon.Record.TypeID4 == typeId4)
                    return true;
            }

            return !hasRequirement;
        }

        if (currentWeapon.Record.TypeID2 != 1 || currentWeapon.Record.TypeID3 != 6)
            return false;

        return currentWeapon.Record.TypeID4 == (byte)skill.ReqCast_Weapon1
            || ((byte)skill.ReqCast_Weapon2 != 0xFF && currentWeapon.Record.TypeID4 == (byte)skill.ReqCast_Weapon2);
    }

    /// <summary>
    ///     Check required of the using skill
    /// </summary>
    /// <param name="skill">The using skill</param>
    public static bool CheckSkillRequired(RefSkill skill)
    {
        lock (EquipmentSync)
        {
            if (skill == null || Game.Player == null)
                return false;

            if (skill.ReqCommon_Mastery1 == 1)
                return true;

            // Equipment changes are rejected by the server while an action is running and cause
            // item desyncs when attempted. Only allow a swap once the current action has ended.
            if (Game.Player.InAction && !IsSkillWeaponReady(skill))
                return false;

            InventoryItem requiredItem = null;
            TypeIdFilter filter = null;

            var currentWeapon = Game.Player.Inventory.GetItemAt(6);
            if (skill.ReqCast_Weapon1 == WeaponType.Any)
            {
                var list = new List<TypeIdFilter>(8);

                for (var i = 0; i < skill.Params.Count; i++)
                {
                    var param = skill.Params[i];
                    if (param != RefSkill.REQUIRED_ITEM)
                        continue;

                    var paramTypeId3 = (byte)skill.Params[++i];
                    var paramTypeId4 = (byte)skill.Params[++i];
                    list.Add(new TypeIdFilter(3, 1, paramTypeId3, paramTypeId4));
                }

                if (list.Count == 0)
                    return true;

                filter = list.FirstOrDefault(p =>
                    p.TypeID3 == currentWeapon?.Record.TypeID3 && p.TypeID4 == currentWeapon?.Record.TypeID4
                );
                if (filter != null)
                    return true;

                filter = list.FirstOrDefault();
            }
            else
            {
                requiredItem = FindBestWeaponForSkill(skill);
                if (requiredItem == null)
                    return false;
            }

            if (requiredItem == null)
                requiredItem = Game.Player.Inventory.GetItemBest(filter);
            if (requiredItem == null)
                return false;

            var movingSlot = (byte)(requiredItem.Record.TypeID3 == 6 ? 6 : 7);
            if (requiredItem.Slot != movingSlot && !requiredItem.Equip(movingSlot))
                return false;

            if (movingSlot == 6 && requiredItem.Record.TwoHanded == 0)
            {
                // find and equip the shield item automatically
                filter = new TypeIdFilter(3, 1, 4, (byte)(Game.Player.Race == ObjectCountry.Chinese ? 1 : 2));
                var shieldItem = Game.Player.Inventory.GetItemBest(filter);
                if (shieldItem != null && shieldItem.Slot != 7)
                    shieldItem.Equip(7);
            }

            return true;
        }
    }

    public static bool CastSkill(SkillInfo skill, uint targetId = 0)
    {
        if (!Game.Player.Skills.HasSkill(skill.Id))
            return false;

        if (!SpawnManager.TryGetEntity<SpawnedBionic>(targetId, out var entity))
            return false;

        if (entity.State.LifeState == LifeState.Dead)
            return false;

        Interlocked.Increment(ref _castInProgress);
        try
        {
            if (!CheckSkillRequired(skill.Record))
                return false;

            var packet = new Packet(0x7074);
            packet.WriteByte(ActionCommandType.Execute); //Execute
            packet.WriteByte(ActionType.Cast); //Use Skill
            packet.WriteUInt(skill.Id);
            packet.WriteByte(ActionTarget.Entity);

            // unknown byte
            if (Game.ClientType < GameClientType.Thailand)
                packet.WriteByte(1);

            packet.WriteUInt(targetId);

            Log.Debug(
                $"Skill Attacking to: {targetId} State: {entity.State.LifeState} Health: {entity.Health} HasHealth: {entity.HasHealth} Dst: {Math.Round(entity.DistanceToPlayer, 1)}"
            );

            LastRequestedSkillId = skill.Id;
            PacketManager.SendPacket(packet, PacketDestination.Server);

            return true;
        }
        finally
        {
            Interlocked.Decrement(ref _castInProgress);
        }
    }

    /// <summary>
    ///     Cast player skill
    /// </summary>
    /// <param name="skillId">The skill identifier.</param>
    /// <param name="targetId">The target unique identifier.</param>
    /// <returns> <c>true</c> if this successfully used the selected skill; otherwise, <c>false</c>.</returns>
    public static bool CastSkillOld(SkillInfo skill, uint targetId = 0)
    {
        if (!Game.Player.Skills.HasSkill(skill.Id))
            return false;

        if (!SpawnManager.TryGetEntity<SpawnedBionic>(targetId, out var entity))
            return false;

        if (entity.State.LifeState == LifeState.Dead)
            return false;

        var weapon = Game.Player.Inventory.GetItemAt(6);

        if (!CheckSkillRequired(skill.Record))
            return false;

        var distance = entity.DistanceToPlayer;
        var speed = Game.Player.ActualSpeed;
        var movingSleep = 0d;

        // tel3 warrior sprint teleport
        var tel3Index = skill.Record.Params.FindIndex(p => p == 1952803891);
        if (tel3Index != -1)
        {
            var tel3speed = skill.Record.Params[++tel3Index];
            var tel3meter = skill.Record.Params[++tel3Index] / 10;

            if (distance < tel3meter)
                movingSleep = distance / tel3speed;
            else
                movingSleep = (distance - tel3meter) / speed + tel3meter / tel3speed;
        }
        else
        {
            var range = skill.Record.Action_Range / 10;
            if (distance - 3 > range)
                movingSleep = (distance - range) / speed;
        }

        if (movingSleep < 0)
            movingSleep = 0;
        else
            movingSleep *= 10000.0;

        var duration = (int)movingSleep; /* +
                     skill.Record.Action_CastingTime; +
                     skill.Record.Action_ActionDuration +
                     skill.Record.Action_PreparingTime;*/

        var packet = new Packet(0x7074);
        packet.WriteByte(1); //Execute
        packet.WriteByte(4); //Use Skill
        packet.WriteUInt(skill.Id);
        packet.WriteByte(ActionTarget.Entity);
        packet.WriteUInt(targetId);

        var callback = new AwaitCallback(
            response =>
                response.ReadByte() == 0x02 && response.ReadByte() == 0x00
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed,
            0xB074
        );

        var altSkill = skill.Record;
        while (altSkill != null)
        {
            duration += altSkill.Action_CastingTime + altSkill.Action_ActionDuration + altSkill.Action_PreparingTime;

            if (altSkill.Basic_ChainCode != 0)
                altSkill = Game.ReferenceManager.GetRefSkill(altSkill.Basic_ChainCode);
            else
                break;
        }

        if (duration < 100)
            duration = 1000;

        Log.Debug(
            $"Skill Attacking to: {targetId} State: {entity.State.LifeState} Health: {entity.Health} HasHealth: {entity.HasHealth} Dst: {Math.Round(entity.DistanceToPlayer, 1)}"
        );

        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        Thread.Sleep(duration);

        if (skill.Record.Basic_Activity != 1)
        {
            callback.AwaitResponse(duration);
            return callback.IsCompleted;
        }

        return true;
    }

    /// <summary>
    ///     Casts the buff skill.
    /// </summary>
    /// <param name="skillId">The skill identifier.</param>
    public static void CastBuff(SkillInfo skill, uint target = 0, bool awaitBuffResponse = true)
    {
        if (skill.Id == 0)
            return;

        /*
        if (!Game.Player.Skills.HasSkill(skill.Id))
            return;
        */
        if (!IsSkillAvailable(skill))
            return;

        if (IsBuffOnFailedCooldown(skill))
            return;

        // Do not attempt equipment swaps while an action is running; retry once it ends.
        if (Game.Player.InAction && !IsSkillWeaponReady(skill.Record))
            return;

        Interlocked.Increment(ref _castInProgress);
        try
        {
            if (!CheckSkillRequired(skill.Record) || !IsSkillWeaponReady(skill.Record))
            {
                if (!Game.Player.InAction)
                    FailedBuffUntilTicks[skill.Id] = Kernel.TickCount + 500;

                return;
            }

            Log.Notify($"Casting skill (self-buff) [{skill.Record.GetRealName()}]");

            var packet = new Packet(0x7074);
            packet.WriteByte(1); //Execute
            packet.WriteByte(4); //Use Skill
            packet.WriteUInt(skill.Id);

            if (skill.Record.TargetGroup_Self || skill.Record.TargetGroup_Party)
            {
                packet.WriteByte(ActionTarget.Entity);
                packet.WriteUInt(target == 0 ? Game.Player.UniqueId : target);
            }
            else
            {
                packet.WriteByte(ActionTarget.None);
            }

            var castCallback = new AwaitCallback(
                response =>
                {
                    var result = response.ReadByte();

                    if (result != 0x01)
                        return AwaitCallbackResult.Fail;

                    var action = Objects.Action.DeserializeBegin(response);

                    return action.PlayerIsExecutor && action.SkillId == skill.Id
                        ? AwaitCallbackResult.Success
                        : AwaitCallbackResult.ConditionFailed;
                },
                0xB070
            );

            var serverRejected = false;
            var actionStateCallback = new AwaitCallback(
                response =>
                {
                    var state = response.ReadByte();
                    var recurring = response.ReadByte();

                    if (state == 0x02 && recurring == 0x00)
                        return AwaitCallbackResult.Success;

                    if (state == 0x03)
                    {
                        serverRejected = true;
                        castCallback.Abort();
                        return AwaitCallbackResult.Fail;
                    }

                    return AwaitCallbackResult.ConditionFailed;
                },
                0xB074
            );

            LastRequestedSkillId = skill.Id;

            if (!awaitBuffResponse)
            {
                PacketManager.SendPacket(packet, PacketDestination.Server);
                return;
            }

            if (skill.Record.Basic_Activity != 1)
                PacketManager.SendPacket(packet, PacketDestination.Server, castCallback, actionStateCallback);
            else
                PacketManager.SendPacket(packet, PacketDestination.Server, castCallback);

            var timeout =
                skill.Record.Action_CastingTime
                + skill.Record.Action_ActionDuration
                + skill.Record.Action_PreparingTime
                + 1500;

            castCallback.AwaitResponse(timeout);

            if (!castCallback.IsCompleted)
            {
                if (LastRequestedSkillId == skill.Id)
                    LastRequestedSkillId = 0;

                var retryDelay = serverRejected ? ServerRejectedBuffRetryDelayMs : FailedBuffRetryDelayMs;
                FailedBuffUntilTicks[skill.Id] = Kernel.TickCount + retryDelay;
                return;
            }

            if (skill.Record.Basic_Activity != 1)
                actionStateCallback.AwaitResponse(timeout);

            FailedBuffUntilTicks.TryRemove(skill.Id, out _);
        }
        finally
        {
            Interlocked.Decrement(ref _castInProgress);
        }
    }

    /// <summary>
    ///     Casts a skill to the given target position
    /// </summary>
    /// <param name="skill"></param>
    /// <param name="target"></param>
    public static bool CastSkillAt(SkillInfo skill, Position target)
    {
        if (skill?.Record == null)
            return false;

        if (target.Region == 0 || target.DistanceToPlayer() > 100)
            return false;

        if (skill.Id == 0)
            return false;

        if (!CheckSkillRequired(skill.Record))
            return false;

        var packet = new Packet(0x7074);
        packet.WriteByte(ActionCommandType.Execute); //Execute
        packet.WriteByte(ActionType.Cast); //Use Skill
        packet.WriteUInt(skill.Id);
        packet.WriteByte(ActionTarget.Area);
        packet.WriteUShort(target.Region);

        if (target.Region.IsDungeon)
        {
            packet.WriteShort(target.XOffset);
            packet.WriteShort(target.YOffset);
            packet.WriteShort(target.ZOffset);
        }
        else
        {
            packet.WriteInt(target.XOffset);
            packet.WriteInt(target.ZOffset);
            packet.WriteInt(target.YOffset);
        }

        var callback = new AwaitCallback(
            response =>
            {
                return response.ReadByte() == 0x02 && response.ReadByte() == 0x00
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB074
        );

        LastRequestedSkillId = skill.Id;
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);

        if (skill.Record.Basic_Activity != 1)
        {
            var timeout = skill.Record.Action_CastingTime + skill.Record.Action_ActionDuration + 500;
            callback.AwaitResponse(Math.Clamp(timeout, 250, 1000));
            return callback.IsCompleted;
        }

        return true;
    }

    /// <summary>
    ///     Casts the skill. Does not check any weapon requirement.
    /// </summary>
    /// <param name="skill"></param>
    /// <param name="targetId"></param>
    /// <returns></returns>
    public static bool CastAutoAttack()
    {
        var entity = Game.SelectedEntity;
        if (entity == null)
            return false;

        if (entity.State.LifeState == LifeState.Dead)
            return false;

        var packet = new Packet(0x7074);
        packet.WriteByte(ActionCommandType.Execute); //Execute
        packet.WriteByte(ActionType.Attack); //Use Skill
        packet.WriteByte(ActionTarget.Entity);

        // unknown byte
        if (Game.ClientType < GameClientType.Thailand)
            packet.WriteByte(1);

        packet.WriteUInt(entity.UniqueId);

        Log.Debug(
            $"Normal Attacking to: {entity.UniqueId} State: {entity.State.LifeState} Health: {entity.Health} HasHealth: {entity.HasHealth} Dst: {Math.Round(entity.DistanceToPlayer, 1)}"
        );

        LastRequestedSkillId = 0;
        PacketManager.SendPacket(packet, PacketDestination.Server);

        return true;
    }

    /// <summary>
    ///     Casts the skill at.
    /// </summary>
    /// <param name="skillId">The skill identifier.</param>
    /// <param name="position">The position.</param>
    public static void CastSkillAt(uint skillId, Position position)
    {
        if (!Game.Player.Skills.HasSkill(skillId))
            return;

        var packet = new Packet(0x7074);
        packet.WriteByte(ActionCommandType.Execute); //Execute
        packet.WriteByte(ActionType.Cast); //Use Skill
        packet.WriteUInt(skillId);
        packet.WriteByte(ActionTarget.Area);
        position.Region.Serialize(packet);
        packet.WriteFloat(position.XOffset);
        packet.WriteFloat(position.ZOffset);
        packet.WriteFloat(position.YOffset);

        LastRequestedSkillId = skillId;
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Cancels the buff.
    /// </summary>
    /// <param name="skillId">The skill identifier.</param>
    public static void CancelBuff(uint skillId)
    {
        if (!Game.Player.Skills.HasSkill(skillId))
            return;

        var packet = new Packet(0x7074);
        packet.WriteByte(ActionCommandType.Execute); //Execute
        packet.WriteByte(ActionType.Dispel); //Cancel Buff
        packet.WriteUInt(skillId);
        packet.WriteByte(ActionTarget.None);

        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Cancels the action.
    /// </summary>
    /// <returns></returns>
    public static bool CancelAction(int timeout = 500)
    {
        if (timeout <= 0)
        {
            PacketManager.SendPacket(CreateCancelActionPacket(), PacketDestination.Server);
            return true;
        }

        var callback = new AwaitCallback(
            response =>
            {
                var state = response.ReadByte();
                var recurring = response.ReadByte();

                if (state == 0x02 && recurring == 0x00)
                    return AwaitCallbackResult.Success;

                if (state == 0x02)
                    return AwaitCallbackResult.Fail;

                return AwaitCallbackResult.ConditionFailed;
            },
            0xB074
        );

        PacketManager.SendPacket(CreateCancelActionPacket(), PacketDestination.Server, callback);
        callback.AwaitResponse(timeout);

        return callback.IsCompleted;
    }

    private static Packet CreateCancelActionPacket()
    {
        var packet = new Packet(0x7074);
        packet.WriteByte(0x02); //Cancel

        return packet;
    }
}
