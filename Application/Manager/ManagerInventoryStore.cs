using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static InventoryConfigResponse GetInventoryConfig(string requestedProfile)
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
                return new InventoryConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new InventoryConfigResponse();

            var root = ReadProfileSettings(configPath);
            var inventoryKey = FindProperty(root, "Inventory");
            if (inventoryKey == null || root[inventoryKey] is not JsonObject inventory)
                return new InventoryConfigResponse();

            return new InventoryConfigResponse
            {
                AutoSort = ReadBooleanProperty(inventory, "AutoSort", true),
                ItemsAtTrainplace = ReadStringListProperty(inventory, "ItemsAtTrainplace"),
                AutoUseAccordingToPurpose = ReadStringListProperty(inventory, "AutoUseAccordingToPurpose"),
            };
        }
    }

    public static InventoryConfigResponse SaveInventoryConfig(string requestedProfile, InventoryConfigResponse request)
    {
        if (request == null)
            throw new ArgumentException("Inventory settings are required.");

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
            var inventory = GetOrCreateObject(root, "Inventory", configPath);

            SetProperty(inventory, "AutoSort", JsonValue.Create(request.AutoSort));
            SetProperty(
                inventory,
                "ItemsAtTrainplace",
                CreateStringArray(NormalizeStringList(request.ItemsAtTrainplace, 256))
            );
            SetProperty(
                inventory,
                "AutoUseAccordingToPurpose",
                CreateStringArray(NormalizeStringList(request.AutoUseAccordingToPurpose, 256))
            );

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetInventoryConfig(existingProfile);
        }
    }

    private static string[] ReadStringListProperty(JsonObject value, string name)
    {
        var key = FindProperty(value, name);
        if (key == null || value[key] is not JsonArray array)
            return Array.Empty<string>();

        var result = new List<string>();
        foreach (var node in array)
        {
            if (
                node is JsonValue jsonValue
                && jsonValue.TryGetValue<string>(out var item)
                && !string.IsNullOrWhiteSpace(item)
            )
            {
                if (!result.Contains(item))
                    result.Add(item);
            }
        }
        return result.ToArray();
    }

    private static JsonArray CreateStringArray(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values ?? Array.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(value) && !array.Any(node => node?.GetValue<string>() == value))
                array.Add(value);
        }
        return array;
    }

    private static List<string> NormalizeStringList(IEnumerable<string> values, int maxItems)
    {
        var result = new List<string>();
        foreach (var raw in values ?? Array.Empty<string>())
        {
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0 || result.Contains(value))
                continue;
            if (result.Count >= maxItems)
                break;
            result.Add(value);
        }
        return result;
    }
}
