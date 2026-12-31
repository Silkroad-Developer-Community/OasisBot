using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Cos;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.PlayerConfigProfile;
using static RSBot.Core.Game;

namespace RSBot.Core.Components;

public static class ShoppingManager
{
    /// <summary>
    ///     Gets or sets the shopping list.
    /// </summary>
    /// <value>
    ///     The shopping list.
    /// </value>
    public static Dictionary<RefShopGood, int> ShoppingList { get; set; }

    /// <summary>
    ///     Gets a value indicating whether this <see cref="ShoppingManager" /> is finished.
    /// </summary>
    /// <value>
    ///     <c>true</c> if finished; otherwise, <c>false</c>.
    /// </value>
    public static bool Finished { get; private set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="ShoppingManager" /> is enabled.
    /// </summary>
    /// <value>
    ///     <c>true</c> if enabled; otherwise, <c>false</c>.
    /// </value>
    public static bool Enabled { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [repair gear].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [repair gear]; otherwise, <c>false</c>.
    /// </value>
    public static bool RepairGear { get; set; }

    /// <summary>
    ///     Gets or sets the sell filter.
    /// </summary>
    /// <value>
    ///     The armor sell filter.
    /// </value>
    public static List<string> SellFilter { get; set; }

    /// <summary>
    ///     Gets or sets the store filter.
    /// </summary>
    /// <value>
    ///     The store filter.
    /// </value>
    public static List<string> StoreFilter { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="ShoppingManager" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool Running { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [sell pet items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [sell pet items]; otherwise, <c>false</c>.
    /// </value>
    public static bool SellPetItems { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [store pet items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [store pet items]; otherwise, <c>false</c>.
    /// </value>
    public static bool StorePetItems { get; set; }

    /// <summary>
    ///     Gets or sets the buyback list.
    /// </summary>
    /// <value>
    ///     The buyback list.
    /// </value>
    internal static Dictionary<byte, InventoryItem> BuybackList { get; set; }

    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    internal static void Initialize()
    {
        ShoppingList = new Dictionary<RefShopGood, int>();
        StoreFilter = new List<string>();
        SellFilter = new List<string>();
        BuybackList = new Dictionary<byte, InventoryItem>();

        Log.Debug("Initialized [ShoppingManager]!");
    }

    /// <summary>
    ///     Runs this instance.
    /// </summary>
    public static void Run(string npcCodeName)
    {
        if (!Enabled)
            return;

        Finished = false;
        Running = true;

        SelectNPC(npcCodeName);

        Log.Status("Selling items");

        //Prevent modification during the for-each loop
        var tempItemSellList = Game.Player.Inventory.GetNormalPartItems(item =>
            SellFilter.Any(p => p == item.Record.CodeName)
        );

        foreach (var item in tempItemSellList)
            SellItem(item);

        if (Game.Player.HasActiveAbilityPet && SellPetItems)
        {
            tempItemSellList = Game.Player.AbilityPet.Inventory.GetItems(item =>
                SellFilter.Any(p => p == item.Record.CodeName)
            );

            foreach (var item in tempItemSellList)
            {
                var playerSlot = Game.Player.AbilityPet.MoveItemToPlayer(item.Slot);
                if (playerSlot != 0xFF)
                    SellItem(Game.Player.Inventory.GetItemAt(playerSlot));
            }
        }

        var shopGroup = ReferenceManager.GetRefShopGroup(npcCodeName);
        if (shopGroup == null)
        {
            Log.Warn("Could not buy anything from this NPC - It's not a shop!");
            CloseShop();

            Finished = true;
            Running = false;

            return;
        }

        var shopGoods = ReferenceManager.GetRefShopGoods(shopGroup);

        foreach (var item in ShoppingList)
        {
            if (!Running)
                return;

            var actualItem = shopGoods.FirstOrDefault(x => x.RefPackageItemCodeName == item.Key.RefPackageItemCodeName);

            if (actualItem == null)
                continue;

            var tabIndex = ReferenceManager.GetRefShopGoodTabIndex(npcCodeName, actualItem);
            if (tabIndex == 0xFF) //Specified item not available in this shop!
                continue;

            var refPackageItem = ReferenceManager.GetRefPackageItem(item.Key.RefPackageItemCodeName);

            var holdingAmount = Game.Player.Inventory.GetSumAmount(refPackageItem.RefItemCodeName);
            var totalAmountToBuy = item.Value - holdingAmount;

            var refItem = ReferenceManager.GetRefItem(refPackageItem.RefItemCodeName);
            if (refItem == null)
                continue; //Should not happen

            Log.Status("Buying items");

            while (totalAmountToBuy > 0 && !Game.Player.Inventory.Full)
            {
                var amountStep = totalAmountToBuy;
                if (totalAmountToBuy >= refItem.MaxStack)
                    amountStep = refItem.MaxStack; //Buy only one stack

                PurchaseItem(tabIndex, actualItem.SlotIndex, (ushort)amountStep);
                totalAmountToBuy -= amountStep; //One stack bought, substract from total amount!
                Thread.Sleep(500);
            }

            //merge stacks
            if (refItem.MaxStack > 1)
            {
                IList<InventoryItem> getItems()
                {
                    return Game.Player.Inventory.GetItems(i =>
                        i.Record.CodeName == refPackageItem.RefItemCodeName && i.Amount < refItem.MaxStack
                    );
                }

                var nonFullStacks = getItems();
                while (nonFullStacks.Count >= 2)
                {
                    Game.Player.Inventory.MoveItem(
                        nonFullStacks[1].Slot,
                        nonFullStacks[0].Slot,
                        (ushort)Math.Min(refItem.MaxStack - nonFullStacks[0].Amount, nonFullStacks[1].Amount)
                    );
                    nonFullStacks = getItems();
                    Thread.Sleep(500);
                }
            }
        }

        CloseShop();

        Finished = true;
        Running = false;
    }

    public static SpawnedNpcNpc GetOpenShopNpc()
    {
        var npc = SelectedEntity as SpawnedNpcNpc;
        if (npc?.Record == null || Game.ReferenceManager == null)
            return null;
        return Game.ReferenceManager.GetRefShopGroup(npc.Record.CodeName) != null ? npc : null;
    }

    public static bool TrySellItem(int slot, int amount, out string error)
    {
        error = null;
        if (!Game.Ready || Game.Player?.Inventory == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }
        if (slot < CharacterInventory.NORMAL_PART_MIN_SLOT || slot > byte.MaxValue)
        {
            error = "A valid player inventory slot is required.";
            return false;
        }
        if (amount <= 0 || amount > ushort.MaxValue)
        {
            error = "A valid sale amount is required.";
            return false;
        }

        var shopNpc = GetOpenShopNpc();
        if (shopNpc == null)
        {
            error = "Open a shop before selling items.";
            return false;
        }

        var item = Game.Player.Inventory.GetItemAt((byte)slot);
        if (item == null)
        {
            error = $"No item was found in slot {slot}.";
            return false;
        }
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

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_SELL_ITEM);
        packet.WriteByte(item.Slot);
        packet.WriteUShort((ushort)amount);
        packet.WriteUInt(shopNpc.UniqueId);

        var awaitResult = new AwaitCallback(
            response =>
            {
                var result = response.ReadByte();
                if (result != 0x01)
                    return AwaitCallbackResult.Fail;

                var operation = (InventoryOperation)response.ReadByte();
                if (operation != InventoryOperation.SP_SELL_ITEM)
                    return AwaitCallbackResult.ConditionFailed;

                var responseSlot = response.ReadByte();
                var responseAmount = response.ReadUShort();
                return responseSlot == item.Slot && responseAmount == (ushort)amount
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB034
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse(1500);

        if (awaitResult.IsCompleted)
            return true;

        error = "The server did not accept the sale.";
        return false;
    }

    /// <summary>
    ///     Sells the item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="cos"></param>
    public static void SellItem(InventoryItem item, SpawnedBionic cos = null)
    {
        if (SelectedEntity == null)
            return;

        var packet = new Packet(0x7034);
        packet.WriteByte(cos == null ? InventoryOperation.SP_SELL_ITEM : InventoryOperation.SP_SELL_ITEM_COS);

        if (cos != null)
            packet.WriteUInt(cos.UniqueId);

        packet.WriteByte(item.Slot);
        packet.WriteUShort(item.Amount);
        packet.WriteUInt(SelectedEntity.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();

        Log.Debug("[Shopping manager] - Sold item: " + item.Record.GetRealName());
    }

    /// <summary>
    ///     Purchases the item.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="amount">The amount.</param>
    public static void PurchaseItem(int tab, int slot, ushort amount)
    {
        if (SelectedEntity == null)
        {
            Log.Debug("Cannot buy items, because no shop is selected!");
            return;
        }

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_BUY_ITEM); //Buy item flag
        packet.WriteByte(tab);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.WriteUInt(SelectedEntity.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();
    }

    /// <summary>
    ///     Purchases the item to the given transport
    /// </summary>
    /// <param name="transport"></param>
    /// <param name="tab"></param>
    /// <param name="slot"></param>
    /// <param name="amount"></param>
    public static void PurchaseItem(Cos transport, int tab, int slot, ushort amount)
    {
        if (SelectedEntity == null)
        {
            Log.Debug("Cannot buy items, because no shop is selected!");
            return;
        }

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_BUY_ITEM_COS); //Buy item flag
        packet.WriteUInt(0); //Always 0 but should actually be the transport's unique id as it would make more sense
        //packet.WriteUInt(transport.UniqueId); //may be 0?
        packet.WriteByte(tab);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.WriteUInt(SelectedEntity.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();
    }

    public static bool HasSupplyRetrievalEnabled()
    {
        var shopping = PlayerConfig.Profile.Shopping;
        return shopping != null
            && (
                shopping.RetrieveHpPotions
                || shopping.RetrieveMpPotions
                || shopping.RetrieveGrains
                || shopping.RetrieveArrows
                || shopping.RetrieveBolts
            );
    }

    public static bool HasAvailableSupplyRewards(byte level)
    {
        if (!HasSupplyRetrievalEnabled() || ReferenceManager == null)
            return false;

        var shopping = PlayerConfig.Profile.Shopping;
        return ReferenceManager
            .EventRewardItems.Any(item =>
                item != null
                && level >= item.MinRequiredLevel
                && level <= item.MaxRequiredLevel
                && IsSupplyTypeEnabled(item.ItemCodeName, shopping)
            );
    }

    private static bool IsSupplyTypeEnabled(string itemCodeName, TownConfig shopping)
    {
        if (string.IsNullOrWhiteSpace(itemCodeName) || shopping == null)
            return false;

        var codeName = itemCodeName.ToUpperInvariant();
        if (codeName.Contains("_HP_POTION", StringComparison.Ordinal))
            return shopping.RetrieveHpPotions;
        if (codeName.Contains("_MP_POTION", StringComparison.Ordinal))
            return shopping.RetrieveMpPotions;
        if (codeName.Contains("_CURE_", StringComparison.Ordinal))
            return shopping.RetrieveGrains;
        if (codeName.Contains("_ARROW", StringComparison.Ordinal))
            return shopping.RetrieveArrows;
        if (codeName.Contains("_BOLT", StringComparison.Ordinal))
            return shopping.RetrieveBolts;
        return false;
    }

    public static void ReceiveSupplies(string npcCodeName)
    {
        Finished = false;
        Running = true;

        try
        {
            if (!HasSupplyRetrievalEnabled())
                return;

            var shopping = PlayerConfig.Profile.Shopping;
            if (shopping == null)
                return;

            uint questId = GetQuestId(npcCodeName);
            CloseShop();

            var items = ReferenceManager
                .GetEventRewardItems(questId)
                .Where(r =>
                    r?.Item != null
                    && Game.Player.Level >= r.MinRequiredLevel
                    && Game.Player.Level <= r.MaxRequiredLevel
                    && IsSupplyTypeEnabled(r.ItemCodeName, shopping)
                )
                .ToList();

            Log.Debug($"[Shopping] Supply quest {questId}, selected rewards: {items.Count}");

            foreach (var item in items)
            {
                Log.Debug($"[Shopping] Claiming supply reward {item.ItemCodeName} ({item.Item.ID})");
                ReceiveQuestReward(npcCodeName, questId, item.Item.ID);
                Thread.Sleep(250);
            }
        }
        finally
        {
            Finished = true;
            Running = false;
        }
    }

    public static uint GetQuestId(string npcCodeName)
    {
        if (!SpawnManager.TryGetEntity<SpawnedNpcNpc>(p => p.Record.CodeName == npcCodeName, out var entity))
        {
            Log.Debug("Cannot access the NPC [" + npcCodeName + "] because it does not exist nearby.");
            return 0;
        }

        SelectNPC(npcCodeName);
        if (SelectedEntity == null)
            return 0;

        var optionIndex = 0;
        var dialogCallback = new AwaitCallback(
            response =>
            {
                response.ReadByte();
                response.ReadString();
                var count = response.ReadByte();
                var keys = new List<string>(count);
                for (var index = 0; index < count; index++)
                    keys.Add(response.ReadString() ?? string.Empty);

                for (var index = 0; index < keys.Count; index++)
                {
                    var key = keys[index].ToUpperInvariant();
                    if (key.Contains("QEV") || key.Contains("SUPPLIES") || key.Contains("EVENT"))
                    {
                        optionIndex = index;
                        break;
                    }
                }

                return AwaitCallbackResult.Success;
            },
            0x30D3
        );

        var talkCallback = new AwaitCallback(
            response =>
            {
                return response.ReadByte() == 0x01 && response.ReadByte() == (byte)TalkOption.Quest
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB046
        );

        var talkPacket = new Packet(0x7046);
        talkPacket.WriteUInt(entity.UniqueId);
        talkPacket.WriteByte((byte)TalkOption.Quest);
        PacketManager.SendPacket(talkPacket, PacketDestination.Server, talkCallback, dialogCallback);
        talkCallback.AwaitResponse(1500);
        dialogCallback.AwaitResponse(1500);

        var packet = new Packet(0x30D4); //AGENT_QUEST_TALK
        packet.WriteByte((byte)(5 + optionIndex));

        uint questId = 0;
        var awaitCallback = new AwaitCallback(
            response =>
            {
                questId = response.ReadUInt();
                return AwaitCallbackResult.Success;
            },
            0x3514
        ); //AGENT_QUEST_REWARD_TALK

        PacketManager.SendPacket(packet, PacketDestination.Server, awaitCallback);
        awaitCallback.AwaitResponse(2000);

        if (questId == 0)
            Log.Debug($"[Shopping] No supply quest response from NPC '{npcCodeName}'.");

        return questId;
    }

    public static void ReceiveQuestReward(string npcCodeName, uint questId, uint rewardId)
    {
        GetQuestId(npcCodeName);

        var rewardCallback = new AwaitCallback(
            response =>
            {
                var first = response.ReadByte();
                return first == 1 ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail;
            },
            0xB515
        );

        var packet = new Packet(0x7515); //AGENT_QUEST_REWAD_SELECT
        packet.WriteUInt(questId);
        packet.WriteByte(1);
        packet.WriteUInt(rewardId);
        PacketManager.SendPacket(packet, PacketDestination.Server, rewardCallback);
        rewardCallback.AwaitResponse(2000);

        // The server ends the quest dialog after a reward selection.
        Running = false;
        Game.SelectedEntity = null;
    }

    /// <summary>
    ///     Repairs the items.
    /// </summary>
    public static void RepairItems(string npcCodeName)
    {
        if (!RepairGear)
            return;

        SelectNPC(npcCodeName);

        if (SelectedEntity == null)
        {
            Log.Debug("Cannot repair items because there is no smith selected!");
            return;
        }

        var packet = new Packet(0x703E);
        packet.WriteUInt(SelectedEntity.UniqueId);
        packet.WriteByte(2); //repair all items

        var awaitCallback = new AwaitCallback(
            response =>
            {
                var result = packet.ReadByte();

                if (result == 2)
                {
                    var errorCode = response.ReadUShort();

                    Log.Debug($"Repair of items at NPC {npcCodeName} failed [code={errorCode}]");

                    return AwaitCallbackResult.Fail;
                }

                return AwaitCallbackResult.Success;
            },
            0xB03E
        );

        PacketManager.SendPacket(packet, PacketDestination.Server, awaitCallback);
        awaitCallback.AwaitResponse();

        CloseShop();
    }

    /// <summary>
    ///     Stores the items.
    /// </summary>
    /// <param name="npcCodeName">Name of the NPC code.</param>
    public static void StoreItems(string npcCodeName)
    {
        int firstSlot = 13;
        if (
            Game.ClientType == GameClientType.Global
            || Game.ClientType == GameClientType.Korean
            || Game.ClientType == GameClientType.VTC_Game
            || Game.ClientType == GameClientType.RuSro
            || Game.ClientType == GameClientType.Turkey
            || Game.ClientType == GameClientType.Taiwan
            || Game.ClientType == GameClientType.Japanese
        )
            firstSlot = 17; //4 slots for relics

        var tempInventory = Game.Player.Inventory.GetItems(item =>
            item.Slot >= firstSlot && StoreFilter.Any(p => p == item.Record.CodeName)
        );

        SelectNPC(npcCodeName);
        var npc = SelectedEntity;
        if (npc == null)
        {
            Log.Debug("Cannot store items because there is no storage NPC selected!");
            return;
        }

        if (npc.Record.CodeName.Contains("WAREHOUSE"))
        {
            OpenStorage(npc.UniqueId);
            if (Game.Player.Storage == null)
                return;
        }
        else
        {
            OpenGuildStorage(npc.UniqueId);
            if (Game.Player.GuildStorage == null)
                return;
        }

        Log.Status("Storing items");
        foreach (var item in tempInventory)
            StoreItem(item, npc);

        if (Game.Player.HasActiveAbilityPet && StorePetItems)
        {
            var petItemStoreList = Game.Player.AbilityPet.Inventory.GetItems(item =>
                StoreFilter.Any(p => p == item.Record.CodeName)
            );

            foreach (var item in petItemStoreList)
            {
                var playerSlot = Game.Player.AbilityPet.MoveItemToPlayer(item.Slot);
                if (playerSlot != 0xFF)
                {
                    var movedItem = Game.Player.Inventory.GetItemAt(playerSlot);
                    StoreItem(movedItem, npc);
                }
            }
        }
        if (!npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseGuildStorage(npc.UniqueId);

        if (Game.Clientless || npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseShop();
        else
            CloseGuildShop();
    }

    public static void SortItems(string npcCodeName)
    {
        SelectNPC(npcCodeName);
        var npc = SelectedEntity;
        if (npc == null)
        {
            Log.Debug("Cannot sort items because there is no storage NPC selected!");
            return;
        }

        IList<InventoryItem> allStorageItems = null;

        if (npc.Record.CodeName.Contains("WAREHOUSE"))
        {
            OpenStorage(npc.UniqueId);
            Game.Player.Storage.Sort(npc);
            allStorageItems = Game.Player.Storage.GetItems(item => true);
        }
        else
        {
            OpenGuildStorage(npc.UniqueId);
            Game.Player.GuildStorage.Sort(npc);
            allStorageItems = Game.Player.GuildStorage.GetItems(item => true);
        }

        if (allStorageItems == null || allStorageItems.Count == 0)
        {
            if (!npc.Record.CodeName.Contains("WAREHOUSE"))
                CloseGuildStorage(npc.UniqueId);

            if (Game.Clientless || npc.Record.CodeName.Contains("WAREHOUSE"))
                CloseShop();
            else
                CloseGuildShop();

            return;
        }

        byte minSlot = allStorageItems.Min(i => i.Slot);
        byte maxSlot = allStorageItems.Max(i => i.Slot);

        for (byte i = minSlot; i <= maxSlot; i++)
        {
            // Get remaining items at or after slot i, ordered by grouping key
            List<InventoryItem> remaining = null;
            if (npc.Record.CodeName.Contains("WAREHOUSE"))
            {
                remaining = Game
                    .Player.Storage.GetItems(it => it.Slot >= i)
                    .OrderBy(it => it.ItemId)
                    .ThenBy(it => it.Slot)
                    .ToList();
            }
            else
            {
                remaining = Game
                    .Player.GuildStorage.GetItems(it => it.Slot >= i)
                    .OrderBy(it => it.ItemId)
                    .ThenBy(it => it.Slot)
                    .ToList();
            }

            if (remaining == null || remaining.Count == 0)
                continue;

            var groupKey = remaining[0].Record.CodeName;

            // Find smallest slot among remaining items that match the group key
            var candidateSlots = remaining
                .Where(it => it.Record.CodeName == groupKey)
                .Select(it => it.Slot)
                .OrderBy(s => s)
                .ToList();

            if (candidateSlots == null || candidateSlots.Count == 0)
                break;

            var fromSlot = candidateSlots[0];

            if (fromSlot == i)
                continue;

            Log.Debug($"[ShoppingManager] Reordering storage: moving slot {fromSlot} to slot {i}");

            // Move the entire stack from 'fromSlot' to 'i'
            InventoryItem itemToMove;
            if (npc.Record.CodeName.Contains("WAREHOUSE"))
            {
                itemToMove = Game.Player.Storage.GetItemAt(fromSlot);
                if (itemToMove != null)
                {
                    Game.Player.Storage.MoveItem(fromSlot, i, (ushort)itemToMove.Amount, npc);
                    Thread.Sleep(500);
                }
            }
            else
            {
                itemToMove = Game.Player.GuildStorage.GetItemAt(fromSlot);
                if (itemToMove != null)
                {
                    Game.Player.GuildStorage.MoveItem(fromSlot, i, (ushort)itemToMove.Amount, npc);
                    Thread.Sleep(500);
                }
            }
        }

        if (!npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseGuildStorage(npc.UniqueId);

        if (Game.Clientless || npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseShop();
        else
            CloseGuildShop();
    }

    /// <summary>
    ///     Closes the shop.
    /// </summary>
    public static void CloseShop()
    {
        Running = false;

        if (SelectedEntity != null)
        {
            SelectedEntity.TryDeselect();
            SelectedEntity = null;
        }
    }

    /// <summary>
    ///     Closes the guild shop.
    /// </summary>
    public static void CloseGuildShop()
    {
        Running = false;

        if (SelectedEntity != null)
            SelectedEntity = null;
    }

    /// <summary>
    ///     Closes the guild storage.
    /// </summary>
    public static void CloseGuildStorage(uint uniqueId)
    {
        var packet = new Packet(0x7251);
        packet.WriteUInt(uniqueId);
        var awaitResult = new AwaitCallback(null, 0xB251);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();

        Thread.Sleep(2000);
    }

    /// <summary>
    ///     Opens the storage.
    /// </summary>
    private static void OpenStorage(uint uniqueId)
    {
        if (Game.Player.Storage != null)
            return;

        var packet = new Packet(0x703C);
        packet.WriteInt(uniqueId);
        packet.WriteByte(0);

        var awaitResult = new AwaitCallback(null, 0x3049);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();

        packet = new Packet(0x7046);
        packet.WriteUInt(uniqueId);
        packet.WriteUInt(0x04);

        awaitResult = new AwaitCallback(null, 0xB046);

        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();
    }

    /// <summary>
    ///     Opens the guild storage.
    /// </summary>
    private static void OpenGuildStorage(uint uniqueId)
    {
        var packet = new Packet(0x7046);
        packet.WriteUInt(uniqueId);
        packet.WriteByte(0x0D);
        var awaitResult = new AwaitCallback(null, 0xB046);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();

        Thread.Sleep(2000);

        if (Game.Clientless)
        {
            packet = new Packet(0x7250);
            packet.WriteInt(uniqueId);
            awaitResult = new AwaitCallback(null, 0xB250);
            PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
            awaitResult.AwaitResponse();

            packet = new Packet(0x7252);
            packet.WriteInt(uniqueId);
            PacketManager.SendPacket(packet, PacketDestination.Server);
        }
    }

    /// <summary>
    ///     Opens the shop.
    /// </summary>
    /// <param name="npcCodeName">Name of the NPC code.</param>
    public static void SelectNPC(string npcCodeName)
    {
        if (SelectedEntity != null && SelectedEntity.Record.CodeName == npcCodeName)
            return;

        if (!SpawnManager.TryGetEntity<SpawnedNpcNpc>(p => p.Record.CodeName == npcCodeName, out var entity))
        {
            Log.Warn("Cannot access the NPC [" + npcCodeName + "] because it does not exist nearby.");

            return;
        }

        entity.TrySelect();
    }

    public const double MapNpcInteractRange = 30.0;

    private static bool TryGetNearestNpc(string npcCodeName, out SpawnedNpcNpc npc, out string error)
    {
        npc = null;
        error = null;

        if (!Game.Ready || Game.Player == null)
        {
            error = "The session is not connected to a character.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(npcCodeName))
        {
            error = "An NPC code is required.";
            return false;
        }

        var normalizedCode = npcCodeName.Trim();
        if (
            !SpawnManager.TryGetEntities<SpawnedNpcNpc>(
                candidate =>
                    candidate?.Record != null
                    && string.Equals(candidate.Record.CodeName, normalizedCode, StringComparison.OrdinalIgnoreCase),
                out var candidates
            )
        )
        {
            error = $"NPC '{normalizedCode}' is not spawned near the player.";
            return false;
        }

        npc = candidates
            .Where(candidate => candidate != null)
            .OrderBy(candidate => candidate.DistanceToPlayer)
            .FirstOrDefault();
        if (npc == null)
        {
            error = $"NPC '{normalizedCode}' is not spawned near the player.";
            return false;
        }

        if (npc.DistanceToPlayer > MapNpcInteractRange)
        {
            error = $"NPC '{normalizedCode}' is out of range.";
            npc = null;
            return false;
        }

        return true;
    }

    private static bool TrySelectNpc(SpawnedNpcNpc npc, out string error)
    {
        error = null;
        if (npc == null)
        {
            error = "No NPC was selected.";
            return false;
        }

        if (Game.SelectedEntity?.UniqueId == npc.UniqueId)
            return true;

        var selected = npc.TrySelect();
        if (!selected)
        {
            for (var attempt = 0; attempt < 10 && Game.SelectedEntity?.UniqueId != npc.UniqueId; attempt++)
                Thread.Sleep(25);
        }

        if (Game.SelectedEntity?.UniqueId == npc.UniqueId)
            return true;

        error = $"NPC '{npc.Record?.CodeName}' could not be selected (out of range?).";
        return false;
    }

    public static bool TryOpenNpcService(string npcCodeName, string service, out string error)
    {
        error = null;
        service = (service ?? string.Empty).Trim().ToLowerInvariant();

        if (!TryGetNearestNpc(npcCodeName, out var npc, out error))
            return false;
        if (!TrySelectNpc(npc, out error))
            return false;

        switch (service)
        {
            case "shop":
                if (Game.ReferenceManager.GetRefShopGroup(npc.Record.CodeName) == null)
                {
                    error = $"NPC '{npc.Record.CodeName}' does not have a shop.";
                    return false;
                }
                return true;

            case "storage":
                if (Game.Player.Storage == null)
                    OpenStorage(npc.UniqueId);
                if (Game.Player.Storage == null)
                {
                    error = "The storage could not be opened.";
                    return false;
                }
                return true;

            case "guild-storage":
                if (Game.Player.GuildStorage == null)
                    OpenGuildStorage(npc.UniqueId);
                if (Game.Player.GuildStorage == null)
                {
                    error = "The guild storage could not be opened.";
                    return false;
                }
                return true;

            case "supplies":
                if (npc.Record.CodeName.IndexOf("LEVEL_SUPPLIES", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    error = $"NPC '{npc.Record.CodeName}' does not offer supplies.";
                    return false;
                }
                return true;

            default:
                error = $"Unknown NPC service '{service}'.";
                return false;
        }
    }

    public static bool TryPurchaseItem(string npcCodeName, byte tab, byte slot, ushort amount, out string error)
    {
        error = null;
        if (amount == 0)
        {
            error = "The purchase amount must be greater than zero.";
            return false;
        }

        if (!TryGetNearestNpc(npcCodeName, out var npc, out error))
            return false;
        if (!TrySelectNpc(npc, out error))
            return false;

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_BUY_ITEM);
        packet.WriteByte(tab);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.WriteUInt(npc.UniqueId);

        var awaitResult = new AwaitCallback(
            response =>
            {
                var result = response.ReadByte();
                if (result != 0x01)
                    return AwaitCallbackResult.Fail;

                var operation = (InventoryOperation)response.ReadByte();
                return operation == InventoryOperation.SP_BUY_ITEM
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB034
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse(1500);

        if (awaitResult.IsCompleted)
            return true;

        error = "The server did not accept the purchase.";
        return false;
    }

    public static bool TryTransferStorageItem(
        string npcCodeName,
        bool withdraw,
        int sourceSlot,
        int destinationSlot,
        out string error
    )
    {
        error = null;
        if (sourceSlot < 0 || sourceSlot > byte.MaxValue)
        {
            error = "A valid source slot is required.";
            return false;
        }

        if (!TryGetNearestNpc(npcCodeName, out var npc, out error))
            return false;
        if (!TrySelectNpc(npc, out error))
            return false;

        var isWarehouse = npc.Record.CodeName.IndexOf("WAREHOUSE", StringComparison.OrdinalIgnoreCase) >= 0;
        InventoryItemCollection storage;
        if (isWarehouse)
        {
            if (Game.Player.Storage == null)
                OpenStorage(npc.UniqueId);
            storage = Game.Player.Storage;
        }
        else
        {
            if (Game.Player.GuildStorage == null)
                OpenGuildStorage(npc.UniqueId);
            storage = Game.Player.GuildStorage;
        }

        if (storage == null)
        {
            error = isWarehouse ? "The storage could not be opened." : "The guild storage could not be opened.";
            return false;
        }

        if (withdraw)
        {
            var sourceItem = storage.GetItemAt((byte)sourceSlot);
            if (sourceItem == null)
            {
                error = $"No item was found in storage slot {sourceSlot}.";
                return false;
            }

            if (destinationSlot < 0)
            {
                if (Game.Player.Inventory.Full)
                {
                    error = "The inventory is full.";
                    return false;
                }
                destinationSlot = Game.Player.Inventory.GetFreeSlot();
            }

            if (
                destinationSlot < CharacterInventory.NORMAL_PART_MIN_SLOT
                || destinationSlot > byte.MaxValue
                || Game.Player.Inventory.GetItemAt((byte)destinationSlot) != null
            )
            {
                error = "A valid free inventory slot is required.";
                return false;
            }
        }
        else
        {
            if (sourceSlot < CharacterInventory.NORMAL_PART_MIN_SLOT)
            {
                error = "A valid inventory slot is required.";
                return false;
            }

            var sourceItem = Game.Player.Inventory.GetItemAt((byte)sourceSlot);
            if (sourceItem == null)
            {
                error = $"No item was found in inventory slot {sourceSlot}.";
                return false;
            }

            if (destinationSlot < 0)
            {
                destinationSlot = storage.GetFreeSlot();
                if (destinationSlot == 0xFF)
                {
                    error = "The storage is full.";
                    return false;
                }
            }

            if (
                destinationSlot < 0
                || destinationSlot > byte.MaxValue
                || storage.GetItemAt((byte)destinationSlot) != null
            )
            {
                error = "A valid free storage slot is required.";
                return false;
            }
        }

        var operation = isWarehouse ? (withdraw ? (byte)0x03 : (byte)0x02) : (withdraw ? (byte)0x1F : (byte)0x1E);
        var expectedOperation = (InventoryOperation)operation;
        var packet = new Packet(0x7034);
        packet.WriteByte(operation);
        packet.WriteByte((byte)sourceSlot);
        packet.WriteByte((byte)destinationSlot);
        packet.WriteUInt(npc.UniqueId);

        var awaitResult = new AwaitCallback(
            response =>
            {
                var result = response.ReadByte();
                if (result != 0x01)
                    return AwaitCallbackResult.Fail;

                var responseOperation = (InventoryOperation)response.ReadByte();
                if (responseOperation != expectedOperation)
                    return AwaitCallbackResult.ConditionFailed;

                var responseSourceSlot = response.ReadByte();
                var responseDestinationSlot = response.ReadByte();
                return responseSourceSlot == (byte)sourceSlot && responseDestinationSlot == (byte)destinationSlot
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB034
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse(1500);

        if (awaitResult.IsCompleted)
            return true;

        error = withdraw
            ? "The server did not accept withdrawing the item."
            : "The server did not accept storing the item.";
        return false;
    }

    /// <summary>
    ///     Stores an item.
    /// </summary>
    /// <param name="item">Item to put in storage.</param>
    private static void StoreItem(InventoryItem item, SpawnedBionic npc)
    {
        //Store item
        byte destinationSlot;
        if (npc.Record.CodeName.Contains("WAREHOUSE"))
        {
            destinationSlot = Game.Player.Storage.GetFreeSlot();
        }
        else
        {
            destinationSlot = Game.Player.GuildStorage.GetFreeSlot();
        }
        var packet = new Packet(0x7034);
        packet.WriteByte(npc.Record.CodeName.Contains("WAREHOUSE") ? 0x02 : 0x1E); //Store Item Flag (02 - warehouse; 1E - guild)
        packet.WriteByte(item.Slot);
        packet.WriteByte(destinationSlot);
        packet.WriteUInt(npc.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();
    }

    public static void LoadFilters()
    {
        SellFilter ??= new List<string>();
        StoreFilter ??= new List<string>();
        SellFilter.Clear();
        StoreFilter.Clear();

        var config = PlayerConfig.Profile.Shopping;
        if (config == null)
            return;

        foreach (var item in config.SellList ?? Enumerable.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(item) && !SellFilter.Contains(item))
                SellFilter.Add(item);
        }

        foreach (var item in config.StoreList ?? Enumerable.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(item) && !StoreFilter.Contains(item))
                StoreFilter.Add(item);
        }
    }

    public static void SaveFilters()
    {
        if (PlayerConfig.Profile.Shopping == null)
            return;

        PlayerConfig.Profile.Shopping.SellList = SellFilter?.ToList() ?? new List<string>();
        PlayerConfig.Profile.Shopping.StoreList = StoreFilter?.ToList() ?? new List<string>();
    }

    public static void LoadShoppingList()
    {
        ShoppingList ??= new Dictionary<RefShopGood, int>();
        ShoppingList.Clear();
        if (Game.ReferenceManager == null)
            return;

        foreach (var group in GetShoppingGroupLists())
        {
            foreach (var item in group)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.CodeName) || item.Amount <= 0)
                    continue;

                var codeName = item.CodeName.Trim();
                if (ShoppingList.Keys.Any(existing => existing.RefPackageItemCodeName == codeName))
                    continue;

                var good = Game.ReferenceManager.GetRefShopGood(codeName);
                if (good == null)
                    continue;

                ShoppingList[good] = item.Amount;
            }
        }
    }

    public static List<ShoppingGroupEntry>[] GetShoppingGroupLists()
    {
        var shopping = PlayerConfig.Profile.Shopping;
        if (shopping == null)
            return Array.Empty<List<ShoppingGroupEntry>>();

        return new[]
        {
            shopping.PotionGroup ?? new List<ShoppingGroupEntry>(),
            shopping.StableGroup ?? new List<ShoppingGroupEntry>(),
            shopping.ProtectorGroup ?? new List<ShoppingGroupEntry>(),
            shopping.WeaponGroup ?? new List<ShoppingGroupEntry>(),
            shopping.AccessoryGroup ?? new List<ShoppingGroupEntry>(),
            shopping.OtherGroup ?? new List<ShoppingGroupEntry>(),
        };
    }

    public static void RefreshFromConfig()
    {
        var shopping = PlayerConfig.Profile.Shopping;
        if (shopping == null)
            return;

        Enabled = shopping.Enabled;
        RepairGear = shopping.RepairGear;
        SellPetItems = shopping.SellPetItems;
        StorePetItems = shopping.StorePetItems;
        LoadFilters();
        LoadShoppingList();
    }

    /// <summary>
    ///     Selects the given NPC and chooses the specified dialog option.
    /// </summary>
    /// <param name="npcCodeName"></param>
    /// <param name="option"></param>
    public static void ChooseTalkOption(string npcCodeName, TalkOption option)
    {
        if (!SpawnManager.TryGetEntity<SpawnedNpcNpc>(p => p.Record.CodeName == npcCodeName, out var entity))
        {
            Log.Debug("Cannot access the NPC [" + npcCodeName + "] because it does not exist nearby.");

            return;
        }

        SelectNPC(npcCodeName);
        //CloseShop();

        var packet = new Packet(0x7046);
        packet.WriteUInt(entity.UniqueId);
        packet.WriteByte(option);

        var awaitResult = new AwaitCallback(
            response =>
            {
                return response.ReadByte() == 0x01 && response.ReadByte() == (byte)option
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB046
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse(1000);
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public static void Stop()
    {
        Running = false;
        Finished = true;
    }
}
