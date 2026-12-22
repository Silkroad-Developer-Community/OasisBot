using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static ItemsConfigResponse GetItemsConfig(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existingProfile) = FindProfile(catalog, profile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");

            var profileDirectory = GetProfileDirectory(client, existingProfile);
            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var accounts = ReadAccounts(Path.Combine(profileDirectory, "#autologin.json"));
            var character = ResolveSelectedCharacter(profilePath, accounts);
            if (string.IsNullOrWhiteSpace(character))
                return new ItemsConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new ItemsConfigResponse();

            var root = ReadProfileSettings(configPath);
            var pickupKey = FindProperty(root, "Pickup");
            var shoppingKey = FindProperty(root, "Shopping");
            return new ItemsConfigResponse
            {
                Pickup =
                    pickupKey != null && root[pickupKey] is JsonObject pickup
                        ? ReadPickupConfig(pickup)
                        : new PickupConfigResponse(),
                Shopping =
                    shoppingKey != null && root[shoppingKey] is JsonObject shopping
                        ? ReadShoppingConfig(shopping)
                        : new ShoppingConfigResponse(),
            };
        }
    }

    public static ItemsConfigResponse SaveItemsConfig(string requestedProfile, ItemsConfigResponse request)
    {
        if (request == null)
            throw new ArgumentException("Items settings are required.");

        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existingProfile) = FindProfile(catalog, profile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");

            var profileDirectory = GetProfileDirectory(client, existingProfile);
            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var accounts = ReadAccounts(Path.Combine(profileDirectory, "#autologin.json"));
            var character = ResolveSelectedCharacter(profilePath, accounts);
            if (string.IsNullOrWhiteSpace(character))
                throw new ArgumentException("No character is selected for this profile.");

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            var root = File.Exists(configPath) ? ReadProfileSettings(configPath) : new JsonObject();
            var shopping = GetOrCreateObject(root, "Shopping", configPath);
            var shoppingRequest = request.Shopping ?? new ShoppingConfigResponse();

            SetProperty(shopping, "Enabled", JsonValue.Create(shoppingRequest.Enabled));
            SetProperty(shopping, "RepairGear", JsonValue.Create(shoppingRequest.RepairGear));
            SetProperty(shopping, "SellPetItems", JsonValue.Create(shoppingRequest.SellPetItems));
            SetProperty(shopping, "StorePetItems", JsonValue.Create(shoppingRequest.StorePetItems));
            SetProperty(shopping, "SellList", CreateStringArray(NormalizeStringList(shoppingRequest.SellList, 5000)));
            SetProperty(shopping, "StoreList", CreateStringArray(NormalizeStringList(shoppingRequest.StoreList, 5000)));
            SetProperty(shopping, "PickupList", CreatePickupArray(shoppingRequest.PickupList));
            SetProperty(shopping, "PotionGroup", CreateShoppingGroupArray(shoppingRequest.PotionGroup));
            SetProperty(shopping, "StableGroup", CreateShoppingGroupArray(shoppingRequest.StableGroup));
            SetProperty(shopping, "ProtectorGroup", CreateShoppingGroupArray(shoppingRequest.ProtectorGroup));
            SetProperty(shopping, "WeaponGroup", CreateShoppingGroupArray(shoppingRequest.WeaponGroup));
            SetProperty(shopping, "AccessoryGroup", CreateShoppingGroupArray(shoppingRequest.AccessoryGroup));
            SetProperty(shopping, "OtherGroup", CreateShoppingGroupArray(shoppingRequest.OtherGroup));

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetItemsConfig(existingProfile);
        }
    }

    private static PickupConfigResponse ReadPickupConfig(JsonObject pickup)
    {
        return new PickupConfigResponse
        {
            PickupGold = ReadBooleanProperty(pickup, "PickupGold", true),
            PickupRareItems = ReadBooleanProperty(pickup, "PickupRareItems", true),
            PickupBlueItems = ReadBooleanProperty(pickup, "PickupBlueItems", true),
            PickupQuestItems = ReadBooleanProperty(pickup, "PickupQuestItems", true),
            PickupAnyEquips = ReadBooleanProperty(pickup, "PickupAnyEquips", true),
            PickupEverything = ReadBooleanProperty(pickup, "PickupEverything"),
            PickupWhileBotting = ReadBooleanProperty(pickup, "PickupWhileBotting"),
            PickupWhileAttacking = ReadBooleanProperty(pickup, "PickupWhileAttacking"),
            PickupInBerzerk = ReadBooleanProperty(pickup, "PickupInBerzerk"),
            JustPickMyItems = ReadBooleanProperty(pickup, "JustPickMyItems"),
            UseAbilityPet = ReadBooleanProperty(pickup, "UseAbilityPet", true),
        };
    }

    private static ShoppingConfigResponse ReadShoppingConfig(JsonObject shopping)
    {
        return new ShoppingConfigResponse
        {
            Enabled = ReadBooleanProperty(shopping, "Enabled", true),
            RepairGear = ReadBooleanProperty(shopping, "RepairGear", true),
            SellPetItems = ReadBooleanProperty(shopping, "SellPetItems", true),
            StorePetItems = ReadBooleanProperty(shopping, "StorePetItems", true),
            SellList = ReadStringListProperty(shopping, "SellList"),
            StoreList = ReadStringListProperty(shopping, "StoreList"),
            PickupList = ReadShoppingPickupProperty(shopping, "PickupList"),
            PotionGroup = ReadShoppingGroupProperty(shopping, "PotionGroup"),
            StableGroup = ReadShoppingGroupProperty(shopping, "StableGroup"),
            ProtectorGroup = ReadShoppingGroupProperty(shopping, "ProtectorGroup"),
            WeaponGroup = ReadShoppingGroupProperty(shopping, "WeaponGroup"),
            AccessoryGroup = ReadShoppingGroupProperty(shopping, "AccessoryGroup"),
            OtherGroup = ReadShoppingGroupProperty(shopping, "OtherGroup"),
        };
    }

    private static void ApplyPickupConfig(JsonObject pickup, PickupConfigResponse request)
    {
        request ??= new PickupConfigResponse();
        SetProperty(pickup, "PickupGold", JsonValue.Create(request.PickupGold));
        SetProperty(pickup, "PickupRareItems", JsonValue.Create(request.PickupRareItems));
        SetProperty(pickup, "PickupBlueItems", JsonValue.Create(request.PickupBlueItems));
        SetProperty(pickup, "PickupQuestItems", JsonValue.Create(request.PickupQuestItems));
        SetProperty(pickup, "PickupAnyEquips", JsonValue.Create(request.PickupAnyEquips));
        SetProperty(pickup, "PickupEverything", JsonValue.Create(request.PickupEverything));
        SetProperty(pickup, "PickupWhileBotting", JsonValue.Create(request.PickupWhileBotting));
        SetProperty(pickup, "PickupWhileAttacking", JsonValue.Create(request.PickupWhileAttacking));
        SetProperty(pickup, "PickupInBerzerk", JsonValue.Create(request.PickupInBerzerk));
        SetProperty(pickup, "JustPickMyItems", JsonValue.Create(request.JustPickMyItems));
        SetProperty(pickup, "UseAbilityPet", JsonValue.Create(request.UseAbilityPet));
    }

    private static ShoppingGroupItemResponse[] ReadShoppingGroupProperty(JsonObject value, string name)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] is not JsonArray array)
            return Array.Empty<ShoppingGroupItemResponse>();

        var result = new List<ShoppingGroupItemResponse>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in array)
        {
            if (node is not JsonObject entry)
                continue;
            var codeName = ReadStringProperty(entry, "CodeName").Trim();
            var amount = ReadIntProperty(entry, "Amount", 0);
            if (codeName.Length == 0 || amount <= 0 || !seen.Add(codeName))
                continue;
            result.Add(new ShoppingGroupItemResponse { CodeName = codeName, Amount = amount });
        }
        return result.ToArray();
    }

    private static ShoppingPickupItemResponse[] ReadShoppingPickupProperty(JsonObject value, string name)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] is not JsonArray array)
            return Array.Empty<ShoppingPickupItemResponse>();

        var result = new List<ShoppingPickupItemResponse>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in array)
        {
            if (node is not JsonObject entry)
                continue;
            var codeName = ReadStringProperty(entry, "CodeName").Trim();
            if (codeName.Length == 0 || !seen.Add(codeName))
                continue;
            result.Add(
                new ShoppingPickupItemResponse
                {
                    CodeName = codeName,
                    PickOnlyChar = ReadBooleanProperty(entry, "PickOnlyChar"),
                }
            );
        }
        return result.ToArray();
    }

    private static JsonArray CreateShoppingGroupArray(IEnumerable<ShoppingGroupItemResponse> values)
    {
        var array = new JsonArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in values ?? Array.Empty<ShoppingGroupItemResponse>())
        {
            if (item == null)
                continue;
            var codeName = (item.CodeName ?? string.Empty).Trim();
            if (codeName.Length == 0 || item.Amount <= 0 || !seen.Add(codeName))
                continue;
            array.Add(new JsonObject { ["CodeName"] = codeName, ["Amount"] = item.Amount });
        }
        return array;
    }

    private static JsonArray CreatePickupArray(IEnumerable<ShoppingPickupItemResponse> values)
    {
        var array = new JsonArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in values ?? Array.Empty<ShoppingPickupItemResponse>())
        {
            if (item == null)
                continue;
            var codeName = (item.CodeName ?? string.Empty).Trim();
            if (codeName.Length == 0 || !seen.Add(codeName))
                continue;
            array.Add(new JsonObject { ["CodeName"] = codeName, ["PickOnlyChar"] = item.PickOnlyChar });
        }
        return array;
    }
}
