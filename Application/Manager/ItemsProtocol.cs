using System;
using System.Collections.Generic;
using System.Text.Json;

namespace RSBot.Manager;

internal sealed class InventoryConfigResponse
{
    public bool AutoSort { get; set; } = true;
    public string[] ItemsAtTrainplace { get; set; } = Array.Empty<string>();
    public string[] AutoUseAccordingToPurpose { get; set; } = Array.Empty<string>();
}

internal sealed class InventoryViewResponse
{
    public string Profile { get; set; }
    public InventoryConfigResponse Config { get; set; } = new();
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string StateError { get; set; }
}

internal sealed class InventoryActionRequest
{
    public string Action { get; set; }
    public string Container { get; set; }
    public int Slot { get; set; }
    public int DestinationSlot { get; set; }
    public int Amount { get; set; }
    public uint ItemId { get; set; }
    public int Mode { get; set; }
    public int TeleportId { get; set; }
}

internal sealed class ItemsConfigResponse
{
    public PickupConfigResponse Pickup { get; set; } = new();
    public ShoppingConfigResponse Shopping { get; set; } = new();
}

internal sealed class PickupConfigResponse
{
    public bool PickupGold { get; set; } = true;
    public bool PickupRareItems { get; set; } = true;
    public bool PickupBlueItems { get; set; } = true;
    public bool PickupQuestItems { get; set; } = true;
    public bool PickupAnyEquips { get; set; } = true;
    public bool PickupEverything { get; set; }
    public bool PickupWhileBotting { get; set; }
    public bool PickupWhileAttacking { get; set; }
    public bool PickupInBerzerk { get; set; }
    public bool JustPickMyItems { get; set; }
    public bool UseAbilityPet { get; set; } = true;
}

internal sealed class ShoppingConfigResponse
{
    public bool Enabled { get; set; } = true;
    public bool RepairGear { get; set; } = true;
    public bool SellPetItems { get; set; } = true;
    public bool StorePetItems { get; set; } = true;
    public bool RetrieveHpPotions { get; set; }
    public bool RetrieveMpPotions { get; set; }
    public bool RetrieveGrains { get; set; }
    public bool RetrieveArrows { get; set; }
    public bool RetrieveBolts { get; set; }
    public string[] SellList { get; set; } = Array.Empty<string>();
    public string[] StoreList { get; set; } = Array.Empty<string>();
    public ShoppingPickupItemResponse[] PickupList { get; set; } = Array.Empty<ShoppingPickupItemResponse>();
    public ShoppingGroupItemResponse[] PotionGroup { get; set; } = Array.Empty<ShoppingGroupItemResponse>();
    public ShoppingGroupItemResponse[] StableGroup { get; set; } = Array.Empty<ShoppingGroupItemResponse>();
    public ShoppingGroupItemResponse[] ProtectorGroup { get; set; } = Array.Empty<ShoppingGroupItemResponse>();
    public ShoppingGroupItemResponse[] WeaponGroup { get; set; } = Array.Empty<ShoppingGroupItemResponse>();
    public ShoppingGroupItemResponse[] AccessoryGroup { get; set; } = Array.Empty<ShoppingGroupItemResponse>();
    public ShoppingGroupItemResponse[] OtherGroup { get; set; } = Array.Empty<ShoppingGroupItemResponse>();
}

internal sealed class ShoppingGroupItemResponse
{
    public string CodeName { get; set; } = string.Empty;
    public int Amount { get; set; }
}

internal sealed class ShoppingPickupItemResponse
{
    public string CodeName { get; set; } = string.Empty;
    public bool PickOnlyChar { get; set; }
}

internal sealed class ItemsViewResponse
{
    public string Profile { get; set; }
    public ItemsConfigResponse Config { get; set; } = new();
    public bool SessionRunning { get; set; }
}

internal sealed class ItemSearchRequest
{
    public string Query { get; set; }
    public string[] Categories { get; set; } = Array.Empty<string>();
    public int[] WeaponTypes { get; set; } = Array.Empty<int>();
    public string[] ArmorRaces { get; set; } = Array.Empty<string>();
    public string[] ArmorStyles { get; set; } = Array.Empty<string>();
    public int[] ArmorParts { get; set; } = Array.Empty<int>();
    public string[] ShieldRaces { get; set; } = Array.Empty<string>();
    public string[] AccessoryTypes { get; set; } = Array.Empty<string>();
    public string[] AccessoryRaces { get; set; } = Array.Empty<string>();
    public string Gender { get; set; }
    public int DegreeFrom { get; set; }
    public int DegreeTo { get; set; }
    public int LevelFrom { get; set; }
    public int LevelTo { get; set; }
    public string CashMode { get; set; }
    public bool RareOnly { get; set; }
}

internal sealed class ItemSearchResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public int Total { get; set; }
    public ItemSearchResult[] Items { get; set; } = Array.Empty<ItemSearchResult>();
}

internal sealed class ItemSearchResult
{
    public uint Id { get; set; }
    public string CodeName { get; set; }
    public string Name { get; set; }
    public int Level { get; set; }
    public int Degree { get; set; }
    public string Gender { get; set; }
    public int Rarity { get; set; }
    public string ItemType { get; set; }
    public bool IsEquip { get; set; }
    public string IconFile { get; set; }
    public bool Sell { get; set; }
    public bool Store { get; set; }
    public bool Pickup { get; set; }
    public bool PickupOnlyChar { get; set; }
}

internal sealed class ShopCatalogResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public ShopCatalogGroup[] Groups { get; set; } = Array.Empty<ShopCatalogGroup>();
}

internal sealed class ShopCatalogGroup
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string CodeName { get; set; }
    public string NpcCodeName { get; set; }
    public string Category { get; set; }
    public ShopCatalogTab[] Tabs { get; set; } = Array.Empty<ShopCatalogTab>();
}

internal sealed class ShopCatalogTab
{
    public string Id { get; set; }
    public string Name { get; set; }
    public ShopCatalogItem[] Items { get; set; } = Array.Empty<ShopCatalogItem>();
}

internal sealed class ShopCatalogItem
{
    public string PackageCodeName { get; set; }
    public uint ItemId { get; set; }
    public string ItemCodeName { get; set; }
    public string Name { get; set; }
    public string IconFile { get; set; }
    public int MaxStack { get; set; }
    public int Rarity { get; set; }
    public string ItemType { get; set; }
    public int SlotIndex { get; set; }
    public ShopCatalogPrice[] Prices { get; set; } = Array.Empty<ShopCatalogPrice>();
}

internal sealed class ShopCatalogPrice
{
    public int PaymentType { get; set; }
    public string Currency { get; set; }
    public long Amount { get; set; }
}

internal sealed class NpcShopResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public string NpcCodeName { get; set; }
    public NpcShopTab[] Tabs { get; set; } = Array.Empty<NpcShopTab>();
}

internal sealed class NpcShopTab
{
    public int TabIndex { get; set; }
    public string Name { get; set; }
    public ShopCatalogItem[] Items { get; set; } = Array.Empty<ShopCatalogItem>();
}

internal sealed class ItemInfoInstanceRequest
{
    public int Slot { get; set; } = -1;
    public int Amount { get; set; } = 1;
    public int OptLevel { get; set; }
    public string Attributes { get; set; }
    public uint Durability { get; set; }
    public ItemInfoMagicOption[] MagicOptions { get; set; } = Array.Empty<ItemInfoMagicOption>();
    public ItemInfoBindingOption[] BindingOptions { get; set; } = Array.Empty<ItemInfoBindingOption>();
}

internal sealed class ItemInfoMagicOption
{
    public uint Id { get; set; }
    public uint Value { get; set; }
}

internal sealed class ItemInfoBindingOption
{
    public int Type { get; set; }
    public int Slot { get; set; }
    public uint Id { get; set; }
    public uint Value { get; set; }
}

internal sealed class ItemInfoTextLine
{
    public string Text { get; set; }
    public string Kind { get; set; }
}

internal sealed class ItemInfoResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public uint Id { get; set; }
    public string CodeName { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public string IconFile { get; set; }
    public bool IsSoX { get; set; }
    public string ItemTypeLabel { get; set; }
    public string ItemType { get; set; }
    public string ItemTypeKey { get; set; }
    public string MountingPartLabel { get; set; }
    public string MountingPart { get; set; }
    public ItemInfoFlag[] Flags { get; set; } = Array.Empty<ItemInfoFlag>();
    public ItemInfoSkill[] Skills { get; set; } = Array.Empty<ItemInfoSkill>();
    public ItemInfoSection[] Sections { get; set; } = Array.Empty<ItemInfoSection>();
    public ItemInfoTextLine[] TextLines { get; set; } = Array.Empty<ItemInfoTextLine>();
}

internal sealed class ItemInfoSkill
{
    public uint Id { get; set; }
    public string Code { get; set; }
    public string Name { get; set; }
    public int Level { get; set; }
    public string IconFile { get; set; }
    public bool IsAttack { get; set; }
    public bool IsPassive { get; set; }
    public bool IsImbue { get; set; }
    public ItemInfoProperty[] Properties { get; set; } = Array.Empty<ItemInfoProperty>();
}

internal sealed class ItemInfoFlag
{
    public string Name { get; set; }
    public string Label { get; set; }
}

internal sealed class ItemInfoSection
{
    public string Title { get; set; }
    public ItemInfoProperty[] Properties { get; set; } = Array.Empty<ItemInfoProperty>();
}

internal sealed class ItemInfoProperty
{
    public string Label { get; set; }
    public string Value { get; set; }
}

internal sealed class SkillInfoResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public uint Id { get; set; }
    public string Code { get; set; }
    public string Name { get; set; }
    public string IconFile { get; set; }
    public string ClientTooltip { get; set; }
    public string Tooltip { get; set; }
    public string Description { get; set; }
    public string StudyDescription { get; set; }
    public ItemInfoFlag[] Flags { get; set; } = Array.Empty<ItemInfoFlag>();
    public ItemInfoSection[] Sections { get; set; } = Array.Empty<ItemInfoSection>();
}

internal sealed class SkillReferenceSummary
{
    public uint Id { get; set; }
    public string Name { get; set; }
    public int Level { get; set; }
    public uint MasteryId { get; set; }
    public string MasteryName { get; set; }
    public bool IsAttack { get; set; }
    public bool IsImbue { get; set; }
    public bool IsPassive { get; set; }
    public bool IsTeleport { get; set; }
    public bool IsResurrection { get; set; }
    public bool IsLowLevel { get; set; }
    public bool TargetRequired { get; set; }
}

internal sealed class SkillResolveRequest
{
    public uint[] SkillIds { get; set; } = Array.Empty<uint>();
}
