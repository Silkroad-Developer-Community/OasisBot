using System;
using System.Collections.Generic;
using RSBot.Core;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Cos;

namespace RSBot.Worker;

internal static class WorkerPets
{
    public static object CreateSnapshot()
    {
        var player = Game.Player;
        if (player == null)
            return new { Pets = Array.Empty<object>() };

        var pets = new List<object>();
        var seen = new HashSet<uint>();
        void Add(Cos cos, string kind, string label, bool attackCapable)
        {
            if (cos == null || !seen.Add(cos.UniqueId))
                return;
            var name = !string.IsNullOrWhiteSpace(cos.Name) ? cos.Name : cos.Record?.GetRealName() ?? label;
            var mounted =
                player.Vehicle?.UniqueId == cos.UniqueId
                || (player.OnTransport && player.TransportUniqueId == cos.UniqueId);
            var attackMode = cos is Growth growth
                ? growth.IsOffensive
                : cos is Fellow fellow && fellow.IsCounterAttackOn;
            pets.Add(
                new
                {
                    Uid = cos.UniqueId,
                    Kind = kind,
                    Label = label,
                    Name = name,
                    Model = cos.Id,
                    IconFile = cos.Record?.AssocFileIcon ?? string.Empty,
                    Level = (int)cos.Level,
                    Hp = cos.Health,
                    MaxHp = cos.MaxHealth,
                    Mounted = mounted,
                    AttackCapable = attackCapable,
                    AttackMode = attackMode,
                    Settings = cos.Settings,
                }
            );
        }

        Add(player.AbilityPet, "ability", "Ability pet", false);
        Add(player.Fellow, "fellow", "Fellow", true);
        Add(player.Growth, "growth", "Attack pet", true);
        Add(player.Transport, "transport", "Transport mount", false);
        Add(player.JobTransport, "job-transport", "Job transport mount", false);
        if (player.Vehicle != null)
            Add(
                player.Vehicle,
                "mount",
                "Mounted pet",
                player.Vehicle is Growth || player.Vehicle is Fellow
            );

        object selectedTarget = null;
        var target = Game.SelectedEntity;
        if (target != null)
        {
            selectedTarget = new
            {
                Uid = target.UniqueId,
                Name = target.Record?.GetRealName() ?? target.Record?.CodeName ?? $"Entity {target.UniqueId}",
            };
        }

        return new
        {
            Character = player.Name ?? string.Empty,
            Pets = pets,
            SelectedTarget = selectedTarget,
        };
    }

    public static bool TryAction(string action, uint petUid, uint targetUid, out string error)
    {
        error = null;
        var player = Game.Player;
        if (player == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }

        var cos = FindPet(player, petUid);
        if (cos == null)
        {
            error = "The pet is not active.";
            return false;
        }

        switch ((action ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "mount":
            {
                var mounted =
                    player.Vehicle?.UniqueId == cos.UniqueId
                    || (player.OnTransport && player.TransportUniqueId == cos.UniqueId);
                if (mounted)
                {
                    if (!cos.Dismount())
                    {
                        error = "The server did not accept dismounting.";
                        return false;
                    }
                }
                else if (!cos.Mount())
                {
                    error = "The server did not accept mounting.";
                    return false;
                }
                return true;
            }

            case "follow":
                if (!cos.Follow())
                {
                    error = "The server did not accept the follow command.";
                    return false;
                }
                return true;

            case "terminate":
                if (!cos.Terminate())
                {
                    error = "The server did not accept terminating the pet.";
                    return false;
                }
                return true;

            case "attack-toggle":
                if (cos is Growth growth)
                    return growth.SetAttackMode(!growth.IsOffensive, out error);
                if (cos is Fellow fellow)
                    return fellow.SetAttackMode(!fellow.IsCounterAttackOn, out error);
                error = "This pet does not support attack mode.";
                return false;

            case "attack-target":
            case "attack-selected":
            {
                if (cos is not Growth && cos is not Fellow)
                {
                    error = "This pet cannot attack targets.";
                    return false;
                }
                var target =
                    targetUid != 0 ? targetUid
                    : player == null ? 0
                    : Game.SelectedEntity?.UniqueId ?? 0;
                if (target == 0)
                {
                    error = "Select a target first.";
                    return false;
                }
                return cos.AttackTarget(target, out error);
            }

            default:
                error = $"Unknown pet action '{action}'.";
                return false;
        }
    }

    private static Cos FindPet(Player player, uint uid)
    {
        if (uid == 0)
            return null;
        if (player.AbilityPet?.UniqueId == uid)
            return player.AbilityPet;
        if (player.Fellow?.UniqueId == uid)
            return player.Fellow;
        if (player.Growth?.UniqueId == uid)
            return player.Growth;
        if (player.Transport?.UniqueId == uid)
            return player.Transport;
        if (player.JobTransport?.UniqueId == uid)
            return player.JobTransport;
        return null;
    }
}
