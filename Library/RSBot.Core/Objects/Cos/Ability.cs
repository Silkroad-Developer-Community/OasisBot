using RSBot.Core.Components;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Inventory;

namespace RSBot.Core.Objects.Cos;

public class Ability : Cos
{
    /// <summary>
    ///     Deserialize the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public override void Deserialize(Packet packet)
    {
        Settings = packet.ReadInt();
        Name = packet.ReadString();

        Inventory = new InventoryItemCollection(packet);
        OwnerUniqueId = packet.ReadUInt();
        packet.ReadByte(); // inventorySlot

        if (string.IsNullOrWhiteSpace(Name))
            Name = "< No Name >";
    }

    public override bool Terminate()
    {
        var packet = new Packet(0x7116);
        packet.WriteInt(UniqueId);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        return true;
    }

    public bool SetSettings(uint settings, out string error)
    {
        return SendPetOption(2, settings, out error);
    }

    /// <summary>
    ///     Moves the item to player.
    /// </summary>
    /// <param name="slot">The slot.</param>
    public byte MoveItemToPlayer(byte slot)
    {
        if (Game.Player.Inventory.Full)
            return 0xFF;

        var destinationSlot = Game.Player.Inventory.GetFreeSlot();

        var packet = new Packet(0x7034);
        packet.WriteByte(0x1A);
        packet.WriteUInt(UniqueId);
        packet.WriteByte(slot);
        packet.WriteByte(destinationSlot);

        var callback = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse();

        if (callback.IsCompleted)
            return destinationSlot;

        return 0xFF;
    }

    public bool TryMoveItemToInventory(byte sourceSlot, byte destinationSlot, out string error)
    {
        error = null;
        if (!Game.Player.HasActiveAbilityPet)
        {
            error = "No active ability pet.";
            return false;
        }
        if (Inventory == null)
        {
            error = "Ability pet storage is not available.";
            return false;
        }
        if (Inventory.GetItemAt(sourceSlot) == null)
        {
            error = $"No item was found in ability pet slot {sourceSlot}.";
            return false;
        }
        if (
            destinationSlot < CharacterInventory.NORMAL_PART_MIN_SLOT
            || Game.Player.Inventory.GetItemAt(destinationSlot) != null
        )
        {
            error = "A valid free inventory slot is required.";
            return false;
        }

        var packet = new Packet(0x7034);
        packet.WriteByte((byte)InventoryOperation.SP_MOVE_ITEM_PET_PC);
        packet.WriteUInt(UniqueId);
        packet.WriteByte(sourceSlot);
        packet.WriteByte(destinationSlot);

        var callback = new AwaitCallback(
            response =>
            {
                if (response.ReadByte() != 0x01)
                    return AwaitCallbackResult.Fail;
                if ((InventoryOperation)response.ReadByte() != InventoryOperation.SP_MOVE_ITEM_PET_PC)
                    return AwaitCallbackResult.ConditionFailed;
                if (response.ReadUInt() != UniqueId)
                    return AwaitCallbackResult.ConditionFailed;
                return response.ReadByte() == sourceSlot && response.ReadByte() == destinationSlot
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB034
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse(1500);

        if (callback.IsCompleted)
            return true;

        error = "The server did not accept withdrawing the item from ability pet storage.";
        return false;
    }

    public bool TryMoveItemFromInventory(byte sourceSlot, byte destinationSlot, out string error)
    {
        error = null;
        if (!Game.Player.HasActiveAbilityPet)
        {
            error = "No active ability pet.";
            return false;
        }
        if (Inventory == null)
        {
            error = "Ability pet storage is not available.";
            return false;
        }
        if (sourceSlot < CharacterInventory.NORMAL_PART_MIN_SLOT || Game.Player.Inventory.GetItemAt(sourceSlot) == null)
        {
            error = $"No item was found in inventory slot {sourceSlot}.";
            return false;
        }
        if (destinationSlot >= Inventory.Capacity || Inventory.GetItemAt(destinationSlot) != null)
        {
            error = "A valid free ability pet slot is required.";
            return false;
        }

        var packet = new Packet(0x7034);
        packet.WriteByte((byte)InventoryOperation.SP_MOVE_ITEM_PC_PET);
        packet.WriteUInt(UniqueId);
        packet.WriteByte(sourceSlot);
        packet.WriteByte(destinationSlot);

        var callback = new AwaitCallback(
            response =>
            {
                if (response.ReadByte() != 0x01)
                    return AwaitCallbackResult.Fail;
                if ((InventoryOperation)response.ReadByte() != InventoryOperation.SP_MOVE_ITEM_PC_PET)
                    return AwaitCallbackResult.ConditionFailed;
                if (response.ReadUInt() != UniqueId)
                    return AwaitCallbackResult.ConditionFailed;
                return response.ReadByte() == sourceSlot && response.ReadByte() == destinationSlot
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB034
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, callback);
        callback.AwaitResponse(1500);

        if (callback.IsCompleted)
            return true;

        error = "The server did not accept storing the item in ability pet storage.";
        return false;
    }
}
