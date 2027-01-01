using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects.Skill;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Core.Network.Handler.Agent.Action;

internal class ActionSkillCastResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xB070;

    /// <summary>
    ///     Invokes the specified packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        var result = packet.ReadByte();
        if (result != 0x01)
        {
            var errorCode = packet.ReadByte();

            switch (errorCode)
            {
                case 0x0C:
                    // Same other skills are already running
                    break;

                case 0x0E:
                    Game.Player.EquipAmmunition();
                    break;

                case 0x05:
                {
                    var rejectedSkillId = SkillManager.LastRequestedSkillId;
                    if (rejectedSkillId != 0)
                    {
                        SkillInfo.ConfirmServerCooldown(rejectedSkillId);
                        var record = Game.ReferenceManager?.GetRefSkill(rejectedSkillId);
                        Log.Debug(
                            $"Skill cooldown error. Confirmed server cooldown for [{record?.Basic_Code ?? rejectedSkillId.ToString()}]."
                        );
                    }
                    else
                    {
                        Log.Debug("Skill cooldown error. Still have time!");
                    }
                    break;
                }

                case 0x06: // invalid target
                    break;

                case 0x10: // obstacle
                    EventManager.FireEvent("OnTargetBehindObstacle");
                    break;

                default:
                    Log.Error($"Invalid skill error code: 0x{errorCode:X2}");
                    break;
            }

            if (SkillManager.LastRequestedSkillId != 0)
                SkillManager.LastRequestedSkillId = 0;
            return;
        }

        var action = Objects.Action.DeserializeBegin(packet);

        EventManager.FireEvent("OnEntitySkillCast", action.ExecutorId, action.SkillId, action.TargetId);

        if (action.PlayerIsExecutor)
        {
            //Game.Player.StopMoving();

            var skillInfo = Game.Player.Skills.GetSkillInfoById(action.SkillId);
            if (skillInfo == null)
                skillInfo = SkillManager.Buffs.Find(p => p.Id == action.SkillId);

            skillInfo?.Update();
            SkillManager.LastRequestedSkillId = 0;

            EventManager.FireEvent("OnCastSkill", action.SkillId);

            return;
        }

        if (!action.TryGetExecutor<SpawnedBionic>(out var executor))
            return;

        executor.TargetId = action.TargetId;
        //executor.StopMoving();

        if (!action.PlayerIsTarget)
            return;

        EventManager.FireEvent("OnEnemySkillOnPlayer");

        executor.StartAttackingTimer();
    }
}
