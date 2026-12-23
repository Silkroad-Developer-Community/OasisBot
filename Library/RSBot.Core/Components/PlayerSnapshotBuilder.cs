using System.Collections.Generic;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Objects;

namespace RSBot.Core.Components;

public static class PlayerSnapshotBuilder
{
    public static object Build(Player player)
    {
        if (player == null)
            return null;

        var buffs = new List<object>();
        foreach (var buff in player.State.ActiveBuffs)
        {
            buffs.Add(
                new
                {
                    buff.Id,
                    buff.Token,
                    Name = buff.Record?.GetRealName() ?? buff.Id.ToString(),
                }
            );
        }

        var equipment = new List<object>();
        if (player.Inventory != null)
        {
            foreach (var item in player.Inventory.GetEquippedPartItems())
                equipment.Add(BuildItemDetails(item));
        }

        var avatars = new List<object>();
        if (player.Avatars != null)
        {
            foreach (var item in player.Avatars)
                avatars.Add(BuildItemDetails(item));
        }

        var inventory = new List<object>();
        if (player.Inventory != null)
        {
            foreach (var item in player.Inventory.GetNormalPartItems())
                inventory.Add(BuildItemDetails(item));
        }

        object job = null;
        if (player.JobInformation != null)
        {
            job = new
            {
                player.JobInformation.Name,
                Type = player.JobInformation.Type.ToString(),
                player.JobInformation.Level,
                player.JobInformation.Rank,
                player.JobInformation.Title,
                player.JobInformation.Experience,
                player.JobInformation.Contribution,
                player.JobInformation.Reward,
            };
        }

        return new
        {
            Name = player.Name ?? string.Empty,
            player.Level,
            player.Health,
            player.MaximumHealth,
            player.MaximumMana,
            player.Scale,
            player.MaxLevel,
            player.Experience,
            player.SkillExperience,
            player.Gold,
            player.SkillPoints,
            player.StatPoints,
            player.BerzerkPoints,
            player.ExperienceChunk,
            player.Mana,
            AutoInvestExp = player.AutoInverstExperience.ToString(),
            player.DailyPK,
            player.TotalPK,
            player.PKPenaltyPoint,
            player.BerzerkLevel,
            PvpFlag = player.PvpFlag.ToString(),
            player.InCombat,
            player.OnTransport,
            player.TransportUniqueId,
            player.JID,
            player.IsGameMaster,
            Job = job,
            Stats = new
            {
                player.PhysicalAttackMin,
                player.PhysicalAttackMax,
                player.MagicalAttackMin,
                player.MagicalAttackMax,
                player.PhysicalDefence,
                player.MagicalDefence,
                player.HitRate,
                player.ParryRate,
                player.MaximumHealth,
                player.MaximumMana,
                player.Strength,
                player.Intelligence,
            },
            State = new
            {
                LifeState = player.State.LifeState.ToString(),
                MotionState = player.State.MotionState.ToString(),
                BodyState = player.State.BodyState.ToString(),
                BattleState = player.State.BattleState.ToString(),
                PvpState = player.State.PvpState.ToString(),
                ScrollState = player.State.ScrollState.ToString(),
                player.State.WalkSpeed,
                player.State.RunSpeed,
                player.State.BerzerkSpeed,
            },
            InventoryCount = player.Inventory?.Count ?? 0,
            InventoryCapacity = player.Inventory?.Capacity ?? 0,
            Buffs = buffs,
            Equipment = equipment,
            Avatars = avatars,
            Inventory = inventory,
        };
    }

    private static object BuildItemDetails(InventoryItem item)
    {
        var magicOptions = new List<object>();
        if (item.MagicOptions != null)
        {
            foreach (var option in item.MagicOptions)
            {
                magicOptions.Add(
                    new
                    {
                        option.Id,
                        option.Value,
                        Group = option.Record?.Group ?? string.Empty,
                        option.Record?.Level,
                        option.Record?.Param1,
                    }
                );
            }
        }

        var bindingOptions = new List<object>();
        if (item.BindingOptions != null)
        {
            foreach (var option in item.BindingOptions)
            {
                bindingOptions.Add(
                    new
                    {
                        Type = option.Type.ToString(),
                        option.Slot,
                        option.Id,
                        option.Value,
                    }
                );
            }
        }

        object rental = null;
        if (item.Rental != null)
        {
            rental = new
            {
                item.Rental.Type,
                item.Rental.CanDelete,
                item.Rental.CanRecharge,
                item.Rental.PeriodBeginTime,
                item.Rental.PeriodEndTime,
                item.Rental.MeterRateTime,
                item.Rental.PackingTime,
            };
        }

        var attributes = new List<object>();
        for (byte slot = 0; slot < 7; slot++)
        {
            attributes.Add(
                new
                {
                    Slot = slot,
                    Value = item.Attributes[slot],
                    Percentage = item.Attributes.GetPercentage(slot),
                }
            );
        }

        return new
        {
            item.ItemId,
            item.Slot,
            Name = item.Record?.GetRealName() ?? item.ItemId.ToString(),
            Code = item.Record?.CodeName ?? string.Empty,
            CodeName = item.Record?.CodeName ?? string.Empty,
            IsEquip = item.Record?.IsEquip == true,
            CanEquip = item.Record != null && item.Record.GetEquipSlot() >= 0,
            CanUse = item.Record != null && item.Record.CanUse != ObjectUseType.No,
            CanDrop = item.Record != null && item.Record.CanDrop != ObjectDropType.No,
            IsReverseScroll = item.Record != null
                && item.Record.TypeID1 == 3
                && item.Record.TypeID2 == 3
                && item.Record.TypeID3 == 3
                && item.Record.TypeID4 == 3,
            IsStackable = item.Record?.IsStackable == true,
            MaxStack = item.Record?.MaxStack ?? 1,
            item.OptLevel,
            item.Durability,
            item.Amount,
            State = item.State.ToString(),
            Variance = item.Attributes.Variance,
            Attributes = attributes,
            MagicOptions = magicOptions,
            BindingOptions = bindingOptions,
            Rental = rental,
        };
    }
}
