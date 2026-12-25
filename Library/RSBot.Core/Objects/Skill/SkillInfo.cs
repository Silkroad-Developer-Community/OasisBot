using System;
using System.Collections.Generic;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Network;

namespace RSBot.Core.Objects.Skill;

public class SkillInfo
{
    private static readonly object GroupCooldownSync = new();
    private static readonly Dictionary<byte, (int StartTick, int Duration)> GroupCooldowns = new();
    private static readonly object ServerCooldownSync = new();
    private static readonly Dictionary<uint, (int StartTick, int Duration, bool Confirmed)> ServerCooldowns = new();

    /// <summary>
    ///     Skill cool down environment tick
    /// </summary>
    private int _cooldownTick;

    /// <summary>
    ///     The skill buff duration
    /// </summary>
    private readonly int _duration;

    /// <summary>
    ///     Skill can not be casted environment tick
    /// </summary>
    private int _lastCastTick;

    private int _testTick;

    /// <summary>
    ///     Gets or sets the enabled.
    /// </summary>
    public bool Enabled;

    /// <summary>
    ///     Gets or sets the identifier.
    /// </summary>
    public uint Id;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SkillInfo" /> class.
    /// </summary>
    public SkillInfo(uint id, uint token)
        : this(id, false)
    {
        Token = token;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SkillInfo" /> class.
    /// </summary>
    public SkillInfo(uint id, bool enabled)
    {
        Id = id;
        Enabled = enabled;

        if (Record == null || IsPassive)
            return;

        // skill buff duration param: dura
        var index = Record.Params.IndexOf(1685418593);
        if (index != -1)
            _duration = Record.Params[index + 1];
    }

    /// <summary>
    ///     Gets the record.
    /// </summary>
    public RefSkill Record => Game.ReferenceManager.GetRefSkill(Id);

    /// <summary>
    ///     Gets a value indicating whether this <see cref="SkillInfo" /> is passive.
    /// </summary>
    /// <value>
    ///     <c>true</c> if passive; otherwise, <c>false</c>.
    /// </value>
    public bool IsPassive => Record.Basic_Activity == 0;

    /// <summary>
    ///     Gets a value indicating whether this <see cref="SkillInfo" /> is attack.
    /// </summary>
    /// <value>
    ///     <c>true</c> if attack; otherwise, <c>false</c>.
    /// </value>
    public bool IsAttack => Record.Params.Contains(6386804);

    /// <summary>
    ///     Gets a value indicating whether this <see cref="SkillInfo" /> is a DoT.
    /// </summary>
    /// <value>
    ///     <c>true</c> if DoT; otherwise, <c>false</c>.
    /// </value>
    public bool IsDot => Record.Basic_Code.StartsWith("SKILL_EU_WARLOCK_DOTA");

    /// <summary>
    ///     Gets a value indicating whether this <see cref="SkillInfo" /> is imbue.
    /// </summary>
    /// <value>
    ///     <c>true</c> if imbue; otherwise, <c>false</c>.
    /// </value>
    public bool IsImbue => Record.Basic_Activity == 1 && IsAttack;

    /// <summary>
    ///     Gets or sets a value indicating whether this instance has cooldown.
    /// </summary>
    /// <value>
    ///     <c>true</c> if this instance has cooldown; otherwise, <c>false</c>.
    /// </value>
    public int CooldownRemainingMilliseconds
    {
        get
        {
            var now = Kernel.TickCount;
            var remaining = 0;

            var record = Record;
            if (record != null && record.Action_ReuseDelay > 0)
            {
                var localRemaining = record.Action_ReuseDelay - (now - _cooldownTick);
                if (localRemaining > remaining)
                    remaining = localRemaining;
            }

            var serverRemaining = GetServerCooldownRemaining(Id, now);
            if (serverRemaining > remaining)
                remaining = serverRemaining;

            var group = record?.CoolTimeGroup ?? 0;
            if (group != 0)
            {
                var groupRemaining = GetGroupCooldownRemaining(group, now);
                if (groupRemaining > remaining)
                    remaining = groupRemaining;
            }

            return remaining > 0 ? remaining : 0;
        }
    }

    public bool HasCooldown => CooldownRemainingMilliseconds > 0;

    /// <summary>
    ///     Gets whether the server has actually refused this skill due to cooldown since it was last cast.
    /// </summary>
    public bool HasConfirmedServerCooldown => GetConfirmedServerCooldownRemaining(Id, Kernel.TickCount) > 0;

    public bool IsOnCooldown(bool respectCooldowns) =>
        respectCooldowns ? HasCooldown : HasConfirmedServerCooldown;

    private static int GetGroupCooldownRemaining(byte group, int now)
    {
        lock (GroupCooldownSync)
        {
            if (!GroupCooldowns.TryGetValue(group, out var entry))
                return 0;
            var remaining = entry.Duration - (now - entry.StartTick);
            if (remaining <= 0)
            {
                GroupCooldowns.Remove(group);
                return 0;
            }
            return remaining;
        }
    }

    private static int GetServerCooldownRemaining(uint skillId, int now)
    {
        if (skillId == 0)
            return 0;
        lock (ServerCooldownSync)
        {
            if (!ServerCooldowns.TryGetValue(skillId, out var entry))
                return 0;
            var remaining = entry.Duration - (now - entry.StartTick);
            if (remaining <= 0)
            {
                ServerCooldowns.Remove(skillId);
                return 0;
            }
            return remaining;
        }
    }

    private static int GetConfirmedServerCooldownRemaining(uint skillId, int now)
    {
        if (skillId == 0)
            return 0;
        lock (ServerCooldownSync)
        {
            if (!ServerCooldowns.TryGetValue(skillId, out var entry) || !entry.Confirmed)
                return 0;
            var remaining = entry.Duration - (now - entry.StartTick);
            if (remaining <= 0)
            {
                ServerCooldowns.Remove(skillId);
                return 0;
            }
            return remaining;
        }
    }

    private static void ClearServerCooldown(uint skillId)
    {
        if (skillId == 0)
            return;
        lock (ServerCooldownSync)
            ServerCooldowns.Remove(skillId);
    }

    /// <summary>
    ///     Marks a skill as being on cooldown for the given remaining duration.
    /// </summary>
    public static void SetServerCooldown(uint skillId, int remainingMilliseconds)
    {
        if (skillId == 0 || remainingMilliseconds <= 0)
            return;
        lock (ServerCooldownSync)
            ServerCooldowns[skillId] = (Kernel.TickCount, remainingMilliseconds, false);
    }

    private static int GetSoftCooldownRemaining(uint skillId, int now)
    {
        var remaining = 0;
        var record = Game.ReferenceManager?.GetRefSkill(skillId);
        if (record == null)
            return 0;

        var skillInfo =
            Game.Player?.Skills?.GetSkillInfoById(skillId)
            ?? SkillManager.Buffs?.Find(skill => skill.Id == skillId);
        if (skillInfo != null && record.Action_ReuseDelay > 0)
        {
            var localRemaining = record.Action_ReuseDelay - (now - skillInfo._cooldownTick);
            if (localRemaining > remaining)
                remaining = localRemaining;
        }

        var group = record.CoolTimeGroup;
        if (group != 0)
        {
            var groupRemaining = GetGroupCooldownRemaining(group, now);
            if (groupRemaining > remaining)
                remaining = groupRemaining;
        }

        return remaining > 0 ? remaining : 0;
    }

    /// <summary>
    ///     Confirms the server refused this skill due to cooldown. Preserves any restored/known remaining
    ///     time when available, otherwise falls back to the skill's reuse delay.
    /// </summary>
    public static void ConfirmServerCooldown(uint skillId)
    {
        if (skillId == 0)
            return;

        var now = Kernel.TickCount;
        lock (ServerCooldownSync)
        {
            if (ServerCooldowns.TryGetValue(skillId, out var entry))
            {
                var existingRemaining = entry.Duration - (now - entry.StartTick);
                if (existingRemaining > 0)
                {
                    ServerCooldowns[skillId] = (entry.StartTick, entry.Duration, true);
                    return;
                }
                ServerCooldowns.Remove(skillId);
            }
        }

        var remaining = GetSoftCooldownRemaining(skillId, now);
        if (remaining <= 0)
        {
            var record = Game.ReferenceManager?.GetRefSkill(skillId);
            remaining = record?.Action_ReuseDelay ?? 0;
        }
        if (remaining <= 0)
            remaining = 60000;

        lock (ServerCooldownSync)
            ServerCooldowns[skillId] = (Kernel.TickCount, remaining, true);
    }

    /// <summary>
    ///     Gets the remaining cooldown of a skill in milliseconds, including server-reported cooldowns.
    /// </summary>
    public static int GetCooldownRemaining(uint skillId)
    {
        if (skillId == 0)
            return 0;

        var now = Kernel.TickCount;
        var remaining = GetServerCooldownRemaining(skillId, now);
        var record = Game.ReferenceManager?.GetRefSkill(skillId);
        if (record != null)
        {
            var group = record.CoolTimeGroup;
            if (group != 0)
            {
                var groupRemaining = GetGroupCooldownRemaining(group, now);
                if (groupRemaining > remaining)
                    remaining = groupRemaining;
            }
        }

        var skillInfo =
            Game.Player?.Skills?.GetSkillInfoById(skillId)
            ?? SkillManager.Buffs?.Find(skill => skill.Id == skillId);
        if (skillInfo != null)
        {
            var skillRemaining = skillInfo.CooldownRemainingMilliseconds;
            if (skillRemaining > remaining)
                remaining = skillRemaining;
        }

        return remaining > 0 ? remaining : 0;
    }

    private static void StartGroupCooldown(byte group, int duration)
    {
        if (group == 0 || duration <= 0)
            return;

        lock (GroupCooldownSync)
        {
            var now = Kernel.TickCount;
            if (
                GroupCooldowns.TryGetValue(group, out var existing)
                && existing.Duration - (now - existing.StartTick) >= duration
            )
                return;
            GroupCooldowns[group] = (now, duration);
        }
    }

    internal static void ClearCooldowns()
    {
        lock (GroupCooldownSync)
            GroupCooldowns.Clear();
        ClearServerCooldowns();
    }

    internal static void ClearServerCooldowns()
    {
        lock (ServerCooldownSync)
            ServerCooldowns.Clear();
    }

    /// <summary>
    ///     Gets or sets a value indicating whether this instance can be used.
    /// </summary>
    /// <value>
    ///     <c>true</c> if this instance can be used; otherwise, <c>false</c>.
    /// </value>
    public bool CanNotBeCasted
    {
        get
        {
            if (_lastCastTick == 0)
                return false;

            return Kernel.TickCount - _lastCastTick < _duration;
        }
    }

    /// <summary>
    ///     Temprory fix for issue 377, Really interesting bug!!!
    /// </summary>
    [Obsolete]
    public bool Isbugged
    {
        get
        {
            if (_testTick == 0)
                return false;

            return Kernel.TickCount - _testTick > _duration + 10000 && _duration != 0; //bards have buffs with duration = 0
        }
    }

    /// <summary>
    ///     Gets a value indicating whether this instance can be used.
    /// </summary>
    /// <value>
    ///     <c>true</c> if this instance can be used; otherwise, <c>false</c>.
    /// </value>
    public bool CanBeCasted => CanBeCastedWithCooldownPolicy(true);

    /// <summary>
    ///     Checks whether the skill can be cast using the training cooldown policy.
    ///     When respectCooldowns is false, soft/local/restored cooldowns are ignored so the server can decide;
    ///     confirmed server rejections are still respected.
    /// </summary>
    public bool CanBeCastedWithCooldownPolicy(bool respectCooldowns)
    {
        if (IsOnCooldown(respectCooldowns))
            return false;

        if (Game.Player.Mana < Record.Consume_MP)
            return false;

        if (CanNotBeCasted)
            return false;

        return true;
    }

    /// <summary>
    ///     Skill Token (using for buffs)
    /// </summary>
    public uint Token { get; set; }

    /// <summary>
    ///     Creates a new SkillInfo object from the given packet
    /// </summary>
    /// <param name="packet">The packet.</param>
    /// <returns></returns>
    internal static SkillInfo FromPacket(Packet packet)
    {
        return new SkillInfo(packet.ReadUInt(), packet.ReadBool());
    }

    /// <summary>
    ///     Update the ticks
    /// </summary>
    public void Update()
    {
        _cooldownTick = Kernel.TickCount;
        _lastCastTick = Kernel.TickCount;
        _testTick = Kernel.TickCount;
        ClearServerCooldown(Id);

        var record = Record;
        if (record != null)
            StartGroupCooldown(record.CoolTimeGroup, record.Action_ReuseDelay);
    }

    /// <summary>
    ///     Sets the remaining cooldown in milliseconds. The value is treated as time remaining,
    ///     not as time elapsed since the cooldown started.
    /// </summary>
    public void SetCoolDown(int milliseconds)
    {
        SetServerCooldown(Id, milliseconds);
    }

    /// <summary>
    ///     Reset the ticks
    /// </summary>
    public void Reset()
    {
        //_cooldownTick = 0;
        _lastCastTick = 0;
        Token = 0;
    }

    /// <summary>
    ///     Check if the skill is low level for character (Lazy basic :-;)
    /// </summary>
    /// <param name="skill"></param>
    /// <returns>
    ///     <c>true</c> otherwise, <c>false</c>.
    /// </returns>
    public bool IsLowLevel()
    {
        var mastery = Game.Player.Skills.GetMasteryInfoById((uint)Record.ReqCommon_Mastery1);
        if (mastery == null)
            return true;

        return Record.ReqCommon_MasteryLevel1 < mastery.Level - 20;
    }

    /// <summary>
    ///     Cast the skill
    /// </summary>
    public void Cast(uint target = 0, bool buff = false)
    {
        if (buff)
            SkillManager.CastBuff(this, target);
        else
            SkillManager.CastSkill(this, target);
    }

    /// <summary>
    ///     Casts the skill at the target position.
    /// </summary>
    /// <param name="target"></param>
    public bool CastAt(Position target)
    {
        return SkillManager.CastSkillAt(this, target);
    }

    /// <summary>
    ///     Get skill info
    /// </summary>
    public override string ToString()
    {
        return $"{Record}";
    }
}
