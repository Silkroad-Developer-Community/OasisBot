using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Item;

namespace RSBot.Worker;

internal static class WorkerInventory
{
    public static object CreateSnapshot()
    {
        var player = Game.Player;
        if (player == null)
            return new { Containers = Array.Empty<object>() };

        var containers = new List<object>();
        if (player.Inventory != null)
        {
            containers.Add(
                CreateContainer(
                    "inventory",
                    "Inventory",
                    player.Inventory.GetNormalPartItems(),
                    player.Inventory.NormalPartSize,
                    player.Inventory.FreeSlots,
                    CharacterInventory.NORMAL_PART_MIN_SLOT
                )
            );
            var equipped = player.Inventory.GetEquippedPartItems();
            containers.Add(
                CreateContainer(
                    "equipped",
                    "Equipped",
                    equipped,
                    CharacterInventory.NORMAL_PART_MIN_SLOT,
                    Math.Max(0, CharacterInventory.NORMAL_PART_MIN_SLOT - equipped.Count),
                    0
                )
            );
        }

        AddContainer(containers, "avatars", "Avatars", player.Avatars);
        AddContainer(containers, "ability-pet", "Ability pet", player.AbilityPet?.Inventory);
        AddContainer(containers, "storage", "Storage", player.Storage);
        AddContainer(containers, "guild-storage", "Guild storage", player.GuildStorage);
        AddContainer(containers, "job-transport", "Job transport", player.JobTransport?.Inventory);
        AddContainer(containers, "job2-specialty", "Job 2 specialty bag", player.Job2SpecialtyBag);
        AddContainer(containers, "job2", "Job 2", player.Job2);
        AddContainer(containers, "fellow", "Fellow pet", player.Fellow?.Inventory);

        var shopNpc = ShoppingManager.GetOpenShopNpc();
        return new
        {
            Character = player.Name ?? string.Empty,
            Level = player.Level,
            Containers = containers,
            Shop = new
            {
                Open = shopNpc != null,
                Code = shopNpc?.Record?.CodeName ?? string.Empty,
                Name = shopNpc?.Record?.GetRealName() ?? string.Empty,
            },
        };
    }

    public static bool TryEquip(int sourceSlot, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (sourceSlot < 0 || sourceSlot > byte.MaxValue)
        {
            error = "A valid inventory slot is required.";
            return false;
        }

        var item = Game.Player.Inventory.GetItemAt((byte)sourceSlot);
        if (item?.Record == null)
        {
            error = $"No item was found in slot {sourceSlot}.";
            return false;
        }

        var targetSlot = item.Record.GetEquipSlot();
        if (targetSlot < 0)
        {
            error = "This item cannot be equipped.";
            return false;
        }
        if (targetSlot == sourceSlot)
        {
            error = "This item is already equipped.";
            return false;
        }

        // Rings can go in either ring slot.
        if (item.Record.TypeID3 is 5 or 12 && item.Record.TypeID4 == 3)
        {
            if (Game.Player.Inventory.GetItemAt(11) != null && Game.Player.Inventory.GetItemAt(12) == null)
                targetSlot = 12;
        }

        if (!Game.Player.Inventory.MoveItem((byte)sourceSlot, (byte)targetSlot))
        {
            error = "The server did not accept equipping this item.";
            return false;
        }
        return true;
    }

    public static bool TryUnequip(int sourceSlot, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (sourceSlot < 0 || sourceSlot >= CharacterInventory.NORMAL_PART_MIN_SLOT)
        {
            error = "A valid equipment slot is required.";
            return false;
        }
        if (Game.Player.Inventory.GetItemAt((byte)sourceSlot) == null)
        {
            error = $"No item was found in equipment slot {sourceSlot}.";
            return false;
        }
        if (Game.Player.Inventory.Full)
        {
            error = "The inventory is full.";
            return false;
        }

        var destinationSlot = Game.Player.Inventory.GetFreeSlot();
        if (destinationSlot < CharacterInventory.NORMAL_PART_MIN_SLOT)
        {
            error = "The inventory is full.";
            return false;
        }

        if (!Game.Player.Inventory.MoveItem((byte)sourceSlot, destinationSlot))
        {
            error = "The server did not accept unequipping this item.";
            return false;
        }
        return true;
    }

    public static bool TryUse(int slot, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (!TryGetItem(slot, out var item, out error))
            return false;

        if (!item.Use())
        {
            error = $"The server did not accept using item '{item.Record?.CodeName ?? item.ItemId.ToString()}'.";
            return false;
        }
        return true;
    }

    public static bool TryUseByItemId(uint itemId, out string error)
    {
        error = null;
        if (itemId == 0)
        {
            error = "A valid item ID is required.";
            return false;
        }
        if (!ValidatePlayer(out error))
            return false;

        var item = Game
            .Player.Inventory.GetNormalPartItems()
            .Where(candidate => candidate != null && candidate.ItemId == itemId)
            .OrderBy(candidate => candidate.Slot)
            .FirstOrDefault();
        if (item == null)
        {
            error = $"Item '{itemId}' was not found in the character inventory.";
            return false;
        }
        if (item.Record?.CanUse == ObjectUseType.No)
        {
            error = "This item cannot be used.";
            return false;
        }

        if (!item.Use())
        {
            error = $"The server did not accept using item '{item.Record?.CodeName ?? itemId.ToString()}'.";
            return false;
        }
        return true;
    }

    public static bool TryUseReverseScroll(int slot, int mode, int teleportId, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (!TryGetItem(slot, out var item, out error))
            return false;
        if (item.Record == null)
        {
            error = "The reverse scroll record is unavailable.";
            return false;
        }
        var record = item.Record;
        if (record.TypeID1 != 3 || record.TypeID2 != 3 || record.TypeID3 != 3 || record.TypeID4 != 3)
        {
            error = "This item is not a reverse scroll.";
            return false;
        }

        bool used;
        switch (mode)
        {
            case 2:
                used = item.UseTo(2);
                break;
            case 3:
                used = item.UseTo(3);
                break;
            case 7:
                if (teleportId <= 0)
                {
                    error = "A valid specified reverse scroll point is required.";
                    return false;
                }
                if (!Game.ReferenceManager.OptionalTeleports.ContainsKey(teleportId))
                {
                    error = "Return point was not found.";
                    return false;
                }
                used = item.UseTo(7, teleportId);
                break;
            default:
                error = "Invalid reverse scroll destination.";
                return false;
        }

        if (!used)
        {
            error = "The reverse scroll could not be used.";
            return false;
        }
        return true;
    }

    public static bool TrySell(int slot, int amount, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (amount <= 0 || amount > ushort.MaxValue)
        {
            error = "A valid sale amount is required.";
            return false;
        }
        if (!TryGetItem(slot, out var item, out error))
            return false;
        if (item.Record?.IsGold == true)
        {
            error = "Gold cannot be sold.";
            return false;
        }
        if (amount > item.Amount)
        {
            error = "The sale amount is larger than the stack amount.";
            return false;
        }
        return ShoppingManager.TrySellItem(slot, amount, out error);
    }

    public static bool TryDrop(int slot, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (!TryGetItem(slot, out var item, out error))
            return false;
        if (item.Record?.CanDrop == ObjectDropType.No)
        {
            error = "This item cannot be dropped.";
            return false;
        }

        if (!item.Drop())
        {
            error = "The server did not accept dropping this item.";
            return false;
        }
        return true;
    }

    public static bool TryMove(int sourceSlot, int destinationSlot, int amount, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (sourceSlot < 0 || sourceSlot > byte.MaxValue)
        {
            error = "A valid player inventory slot is required.";
            return false;
        }
        var item = Game.Player.Inventory.GetItemAt((byte)sourceSlot);
        if (item == null)
        {
            error = $"No item was found in slot {sourceSlot}.";
            return false;
        }
        if (sourceSlot == destinationSlot)
        {
            error = "The source and destination slots are the same.";
            return false;
        }
        if (destinationSlot < 0 || destinationSlot > byte.MaxValue)
        {
            error = "Invalid destination slot.";
            return false;
        }
        if (amount < 0 || amount > ushort.MaxValue)
        {
            error = "Invalid item amount.";
            return false;
        }
        if (amount > item.Amount)
        {
            error = "The item amount is larger than the stack amount.";
            return false;
        }

        if (!Game.Player.Inventory.MoveItem((byte)sourceSlot, (byte)destinationSlot, (ushort)amount))
        {
            error = "The server did not accept moving this item.";
            return false;
        }
        return true;
    }

    public static bool TryMoveToPetStorage(int sourceSlot, int destinationSlot, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (!Game.Player.HasActiveAbilityPet || Game.Player.AbilityPet?.Inventory == null)
        {
            error = "Ability pet storage is not open.";
            return false;
        }
        if (sourceSlot < CharacterInventory.NORMAL_PART_MIN_SLOT || sourceSlot > byte.MaxValue)
        {
            error = "A valid player inventory slot is required.";
            return false;
        }

        var pet = Game.Player.AbilityPet;
        if (destinationSlot < 0)
        {
            if (pet.Inventory.Full)
            {
                error = "Ability pet storage is full.";
                return false;
            }
            destinationSlot = pet.Inventory.GetFreeSlot();
            if (destinationSlot == 0xFF)
            {
                error = "Ability pet storage is full.";
                return false;
            }
        }
        if (destinationSlot < 0 || destinationSlot > byte.MaxValue)
        {
            error = "Invalid ability pet storage slot.";
            return false;
        }

        return pet.TryMoveItemFromInventory((byte)sourceSlot, (byte)destinationSlot, out error);
    }

    public static bool TryMoveFromPetStorage(int sourceSlot, int destinationSlot, out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (!Game.Player.HasActiveAbilityPet || Game.Player.AbilityPet?.Inventory == null)
        {
            error = "Ability pet storage is not open.";
            return false;
        }
        if (sourceSlot < 0 || sourceSlot > byte.MaxValue)
        {
            error = "A valid ability pet storage slot is required.";
            return false;
        }

        var pet = Game.Player.AbilityPet;
        if (destinationSlot < 0)
        {
            if (Game.Player.Inventory.Full)
            {
                error = "The inventory is full.";
                return false;
            }
            destinationSlot = Game.Player.Inventory.GetFreeSlot();
            if (destinationSlot == 0)
            {
                error = "The inventory is full.";
                return false;
            }
        }
        if (destinationSlot < 0 || destinationSlot > byte.MaxValue)
        {
            error = "Invalid inventory destination slot.";
            return false;
        }

        return pet.TryMoveItemToInventory((byte)sourceSlot, (byte)destinationSlot, out error);
    }

    public static bool TrySort(out string error)
    {
        error = null;
        if (!ValidatePlayer(out error))
            return false;
        if (Game.Player.InAction)
        {
            error = "The character is busy.";
            return false;
        }

        Game.Player.Inventory.Sort();
        return true;
    }

    private static bool ValidatePlayer(out string error)
    {
        error = null;
        if (!Game.Ready || Game.Player == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }
        if (Game.Player.Inventory == null)
        {
            error = "The character inventory is not available.";
            return false;
        }
        return true;
    }

    private static bool TryGetItem(int slot, out InventoryItem item, out string error)
    {
        item = null;
        error = null;
        if (slot < CharacterInventory.NORMAL_PART_MIN_SLOT || slot > byte.MaxValue)
        {
            error = "A valid player inventory slot is required.";
            return false;
        }
        item = Game.Player.Inventory.GetItemAt((byte)slot);
        if (item == null)
        {
            error = $"No item was found in slot {slot}.";
            return false;
        }
        return true;
    }

    private static void AddContainer(
        List<object> containers,
        string id,
        string label,
        InventoryItemCollection collection
    )
    {
        if (collection == null)
        {
            containers.Add(
                new
                {
                    Id = id,
                    Label = label,
                    Available = false,
                    Capacity = 92,
                    FreeSlots = 0,
                    FirstSlot = 0,
                    Items = Array.Empty<object>(),
                }
            );
            return;
        }

        containers.Add(
            CreateContainer(id, label, collection.GetItems(item => true), collection.Capacity, collection.FreeSlots, 0)
        );
    }

    private static object CreateContainer(
        string id,
        string label,
        IEnumerable<InventoryItem> items,
        int capacity,
        int freeSlots,
        int firstSlot
    )
    {
        return new
        {
            Id = id,
            Label = label,
            Available = true,
            Capacity = capacity,
            FreeSlots = freeSlots,
            FirstSlot = firstSlot,
            Items = items.Where(item => item != null).OrderBy(item => item.Slot).Select(CreateItem).ToArray(),
        };
    }

    private static object CreateItem(InventoryItem item)
    {
        var record = item.Record;
        return new
        {
            Slot = (int)item.Slot,
            ItemId = item.ItemId,
            CodeName = record?.CodeName ?? string.Empty,
            Name = record?.GetRealName() ?? $"Item #{item.ItemId}",
            Amount = (int)item.Amount,
            OptLevel = (int)item.OptLevel,
            Rarity = record != null && record.IsEquip ? record.GetRarityName() : string.Empty,
            RarityValue = record != null ? (int)record.Rarity : 0,
            IsEquip = record?.IsEquip == true,
            CanEquip = record != null && record.GetEquipSlot() >= 0,
            IsStackable = record?.IsStackable == true,
            MaxStack = record?.MaxStack ?? 1,
            CanUse = record != null && record.CanUse != ObjectUseType.No,
            CanDrop = record != null && record.CanDrop != ObjectDropType.No,
            CanSell = record != null && !record.IsGold,
            IsReverseScroll = record != null
                && record.TypeID1 == 3
                && record.TypeID2 == 3
                && record.TypeID3 == 3
                && record.TypeID4 == 3,
            IsGold = record?.IsGold == true,
            Attributes = item.Attributes.Variance.ToString(CultureInfo.InvariantCulture),
            Durability = item.Durability,
            MagicOptions = (item.MagicOptions ?? new List<MagicOptionInfo>())
                .Where(option => option != null)
                .Select(option => new { option.Id, option.Value })
                .ToArray(),
            BindingOptions = (item.BindingOptions ?? new List<BindingOption>())
                .Where(option => option != null)
                .Select(option => new
                {
                    Type = (int)option.Type,
                    Slot = (int)option.Slot,
                    option.Id,
                    option.Value,
                })
                .ToArray(),
        };
    }
}
