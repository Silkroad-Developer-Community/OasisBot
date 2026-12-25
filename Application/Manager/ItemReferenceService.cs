using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RSBot.Manager;

internal static class ItemReferenceService
{
    private static readonly object SyncRoot = new();
    private static readonly ConcurrentDictionary<string, CachedItemDataset> Cache = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly ConcurrentDictionary<string, string> CharacterIconCache = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
    };

    public static ItemSearchResponse Search(string profile, ItemSearchRequest request, ItemsConfigResponse config)
    {
        var dataset = GetDataset(profile, out var error);
        if (dataset == null)
            return new ItemSearchResponse { Available = false, Error = error };

        request ??= new ItemSearchRequest();
        var state = CreateFilterState(request);

        var sell = new HashSet<string>(
            config?.Shopping?.SellList ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase
        );
        var store = new HashSet<string>(
            config?.Shopping?.StoreList ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase
        );
        var pickup = BuildPickupLookup(config?.Shopping?.PickupList);

        var matches = new List<ItemSearchResult>();
        var total = 0;
        foreach (var item in dataset.Items)
        {
            if (!Matches(item, state, dataset))
                continue;

            total++;

            var codeName = item.CodeName ?? string.Empty;
            var hasPickup = pickup.TryGetValue(codeName, out var pickupOnlyChar);
            matches.Add(
                new ItemSearchResult
                {
                    Id = item.ID,
                    CodeName = codeName,
                    Name = GetName(dataset, item),
                    Level = item.ReqLevel1,
                    Degree = item.Degree,
                    Gender = ((int)item.ReqGender) switch
                    {
                        0 => "Female",
                        1 => "Male",
                        _ => "Neutral",
                    },
                    Rarity = item.Rarity,
                    ItemType = ResolveItemType(dataset, item),
                    IsEquip = item.TypeID2 == 1,
                    IconFile = item.AssocFileIcon ?? string.Empty,
                    Sell = sell.Contains(codeName),
                    Store = store.Contains(codeName),
                    Pickup = hasPickup,
                    PickupOnlyChar = hasPickup && pickupOnlyChar,
                }
            );
        }

        matches.Sort(
            (left, right) =>
            {
                var compare = string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
                return compare != 0 ? compare : left.Id.CompareTo(right.Id);
            }
        );

        return new ItemSearchResponse
        {
            Available = true,
            Total = total,
            Items = matches.ToArray(),
        };
    }

    private static FilterState CreateFilterState(ItemSearchRequest request)
    {
        return new FilterState
        {
            Query = (request.Query ?? string.Empty).Trim(),
            Categories = ToSet(request.Categories),
            WeaponTypes = ToIntSet(request.WeaponTypes),
            ArmorRaces = ToSet(request.ArmorRaces),
            ArmorStyles = ToSet(request.ArmorStyles),
            ArmorParts = ToIntSet(request.ArmorParts),
            ShieldRaces = ToSet(request.ShieldRaces),
            AccessoryTypes = ToSet(request.AccessoryTypes),
            AccessoryRaces = ToSet(request.AccessoryRaces),
            Gender = NormalizeGender(request.Gender),
            DegreeFrom = Math.Max(0, request.DegreeFrom),
            DegreeTo = Math.Max(0, request.DegreeTo),
            LevelFrom = Math.Max(0, request.LevelFrom),
            LevelTo = Math.Max(0, request.LevelTo),
            CashMode = (request.CashMode ?? string.Empty).Trim().ToLowerInvariant(),
            RareOnly = request.RareOnly,
        };
    }

    public static bool TryGetIconFile(string profile, uint itemId, out string iconFile)
    {
        iconFile = null;
        if (itemId == 0)
            return false;

        var dataset = GetDataset(profile, out _);
        if (dataset == null || !dataset.ById.TryGetValue(itemId, out var item))
            return false;

        iconFile = item.AssocFileIcon;
        return !string.IsNullOrWhiteSpace(iconFile);
    }

    private static Dictionary<string, bool> BuildPickupLookup(ShoppingPickupItemResponse[] pickupList)
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in pickupList ?? Array.Empty<ShoppingPickupItemResponse>())
        {
            if (item == null || string.IsNullOrWhiteSpace(item.CodeName))
                continue;
            result[item.CodeName.Trim()] = item.PickOnlyChar;
        }
        return result;
    }

    private static HashSet<string> ToSet(string[] values)
    {
        return new HashSet<string>(
            (values ?? Array.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value) && value.Trim().ToLowerInvariant() != "all")
                .Select(value => value.Trim().ToLowerInvariant()),
            StringComparer.OrdinalIgnoreCase
        );
    }

    private static HashSet<int> ToIntSet(int[] values)
    {
        return new HashSet<int>((values ?? Array.Empty<int>()).Where(value => value > 0));
    }

    private static string NormalizeGender(string value)
    {
        if (string.Equals(value, "male", StringComparison.OrdinalIgnoreCase))
            return "male";
        if (string.Equals(value, "female", StringComparison.OrdinalIgnoreCase))
            return "female";
        return string.Empty;
    }

    private static bool Matches(RefItemRecord item, FilterState state, CachedItemDataset dataset)
    {
        if (item.Service == 0 || item.ID == 0 || item.TypeID1 != 3)
            return false;
        if (IsGold(item))
            return false;

        if (state.CashMode == "exclude" && item.CashItem != 0)
            return false;
        if (state.CashMode == "only" && item.CashItem == 0)
            return false;

        if (!MatchesCategorySelection(item, state))
            return false;

        if (!string.IsNullOrEmpty(state.Gender))
        {
            var itemGender = ((int)item.ReqGender) switch
            {
                0 => "female",
                1 => "male",
                _ => "neutral",
            };
            if (!string.Equals(itemGender, state.Gender, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (state.DegreeFrom > 0 && item.Degree < state.DegreeFrom)
            return false;
        if (state.DegreeTo > 0 && item.Degree > state.DegreeTo)
            return false;
        if (state.LevelFrom > 0 && item.ReqLevel1 < state.LevelFrom)
            return false;
        if (state.LevelTo > 0 && item.ReqLevel1 > state.LevelTo)
            return false;
        if (state.RareOnly && item.Rarity != 2 && item.Rarity != 6)
            return false;

        if (state.Query.Length > 0)
        {
            var name = GetName(dataset, item);
            if (
                name.IndexOf(state.Query, StringComparison.OrdinalIgnoreCase) < 0
                && (item.CodeName ?? string.Empty).IndexOf(state.Query, StringComparison.OrdinalIgnoreCase) < 0
            )
                return false;
        }

        return true;
    }

    private static bool MatchesCategorySelection(RefItemRecord item, FilterState state)
    {
        var hasSelection =
            state.Categories.Count > 0
            || state.WeaponTypes.Count > 0
            || state.ArmorRaces.Count > 0
            || state.ArmorStyles.Count > 0
            || state.ArmorParts.Count > 0
            || state.ShieldRaces.Count > 0
            || state.AccessoryTypes.Count > 0
            || state.AccessoryRaces.Count > 0;
        if (!hasSelection)
            return true;

        if (state.Categories.Contains("weapon") || state.WeaponTypes.Count > 0)
        {
            if (
                item.TypeID2 == 1
                && item.TypeID3 == 6
                && (state.WeaponTypes.Count == 0 || state.WeaponTypes.Contains(item.TypeID4))
            )
                return true;
        }

        if (
            state.Categories.Contains("armor")
            || state.ArmorRaces.Count > 0
            || state.ArmorStyles.Count > 0
            || state.ArmorParts.Count > 0
        )
        {
            if (item.TypeID2 == 1 && IsArmorType(item.TypeID3) && MatchesArmor(item, state))
                return true;
        }

        if (state.Categories.Contains("shield") || state.ShieldRaces.Count > 0)
        {
            if (item.TypeID2 == 1 && item.TypeID3 == 4 && MatchesShield(item, state))
                return true;
        }

        if (state.Categories.Contains("accessory") || state.AccessoryTypes.Count > 0 || state.AccessoryRaces.Count > 0)
        {
            if (item.TypeID2 == 1 && (item.TypeID3 == 5 || item.TypeID3 == 12) && MatchesAccessory(item, state))
                return true;
        }

        if (state.Categories.Contains("alchemy") && item.TypeID2 == 3 && (item.TypeID3 == 10 || item.TypeID3 == 11))
            return true;
        if (state.Categories.Contains("quest") && item.TypeID2 == 3 && item.TypeID3 == 9)
            return true;
        if (state.Categories.Contains("ammo") && item.TypeID2 == 3 && item.TypeID3 == 4)
            return true;
        if (state.Categories.Contains("coin") && item.TypeID2 == 3 && item.TypeID3 == 5 && item.TypeID4 == 1)
            return true;
        if (state.Categories.Contains("other") && item.TypeID2 == 3)
            return true;
        if (state.Categories.Contains("avatar") && item.TypeID2 == 1 && (item.TypeID3 == 13 || item.TypeID3 == 14))
            return true;
        if (state.Categories.Contains("job") && item.TypeID2 == 1 && item.TypeID3 == 7)
            return true;
        if (state.Categories.Contains("pet") && item.TypeID2 == 2 && item.TypeID3 == 1)
            return true;

        return false;
    }

    private static bool IsArmorType(byte typeId3) => typeId3 is 1 or 2 or 3 or 9 or 10 or 11;

    private static bool MatchesArmor(RefItemRecord item, FilterState state)
    {
        var allowed = new HashSet<byte> { 1, 2, 3, 9, 10, 11 };
        if (state.ArmorRaces.Count > 0)
        {
            var raceTypes = new HashSet<byte>();
            if (state.ArmorRaces.Contains("chinese"))
            {
                raceTypes.Add(1);
                raceTypes.Add(2);
                raceTypes.Add(3);
            }
            if (state.ArmorRaces.Contains("european"))
            {
                raceTypes.Add(9);
                raceTypes.Add(10);
                raceTypes.Add(11);
            }
            allowed.IntersectWith(raceTypes);
        }

        if (state.ArmorStyles.Count > 0)
        {
            var styleTypes = new HashSet<byte>();
            if (state.ArmorStyles.Contains("clothes"))
            {
                styleTypes.Add(1);
                styleTypes.Add(9);
            }
            if (state.ArmorStyles.Contains("light"))
            {
                styleTypes.Add(2);
                styleTypes.Add(10);
            }
            if (state.ArmorStyles.Contains("heavy"))
            {
                styleTypes.Add(3);
                styleTypes.Add(11);
            }
            allowed.IntersectWith(styleTypes);
        }

        if (!allowed.Contains(item.TypeID3))
            return false;
        if (state.ArmorParts.Count > 0 && !state.ArmorParts.Contains(item.TypeID4))
            return false;
        return true;
    }

    private static bool MatchesShield(RefItemRecord item, FilterState state)
    {
        if (state.ShieldRaces.Count == 0)
            return true;
        var race =
            item.TypeID4 == 1 ? "chinese"
            : item.TypeID4 == 2 ? "european"
            : string.Empty;
        return state.ShieldRaces.Contains(race);
    }

    private static bool MatchesAccessory(RefItemRecord item, FilterState state)
    {
        if (state.AccessoryRaces.Count > 0)
        {
            var race =
                item.TypeID3 == 5 ? "chinese"
                : item.TypeID3 == 12 ? "european"
                : string.Empty;
            if (!state.AccessoryRaces.Contains(race))
                return false;
        }
        if (state.AccessoryTypes.Count > 0)
        {
            var type = item.TypeID4 switch
            {
                1 => "earring",
                2 => "necklace",
                3 => "ring",
                _ => string.Empty,
            };
            if (!state.AccessoryTypes.Contains(type))
                return false;
        }
        return true;
    }

    private sealed class FilterState
    {
        public string Query { get; set; } = string.Empty;
        public HashSet<string> Categories { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<int> WeaponTypes { get; set; } = new();
        public HashSet<string> ArmorRaces { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ArmorStyles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<int> ArmorParts { get; set; } = new();
        public HashSet<string> ShieldRaces { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AccessoryTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AccessoryRaces { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string Gender { get; set; } = string.Empty;
        public int DegreeFrom { get; set; }
        public int DegreeTo { get; set; }
        public int LevelFrom { get; set; }
        public int LevelTo { get; set; }
        public string CashMode { get; set; } = string.Empty;
        public bool RareOnly { get; set; }
    }

    private static bool IsGold(RefItemRecord item) => item.TypeID2 == 3 && item.TypeID3 == 5 && item.TypeID4 == 0;

    private static string GetName(CachedItemDataset dataset, RefItemRecord item)
    {
        if (
            !string.IsNullOrWhiteSpace(item.NameStrID)
            && dataset.Texts.TryGetValue(item.NameStrID, out var text)
            && !string.IsNullOrWhiteSpace(text)
        )
            return text;
        if (
            !string.IsNullOrWhiteSpace(item.ObjName)
            && !string.Equals(item.ObjName, "xxx", StringComparison.OrdinalIgnoreCase)
        )
            return item.ObjName;
        return item.CodeName ?? $"Item #{item.ID}";
    }

    private static CachedItemDataset GetDataset(string profile, out string error)
    {
        error = null;
        try
        {
            var ensureError = ManagerReferenceService.EnsureDatabase(profile);
            if (!string.IsNullOrWhiteSpace(ensureError))
            {
                error = $"Could not build reference data: {ensureError}";
                return null;
            }

            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var databasePath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "References",
                source.InstallHash + ".sqlite"
            );
            if (!File.Exists(databasePath))
            {
                error = "Reference cache is unavailable for this client.";
                return null;
            }

            var info = new FileInfo(databasePath);
            var stamp = $"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}";
            if (Cache.TryGetValue(source.InstallHash, out var cached) && cached.Stamp == stamp)
                return cached;

            lock (SyncRoot)
            {
                if (Cache.TryGetValue(source.InstallHash, out cached) && cached.Stamp == stamp)
                    return cached;

                var dataset = BuildDataset(databasePath);
                dataset.Stamp = stamp;
                Cache[source.InstallHash] = dataset;
                return dataset;
            }
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not load item reference data for profile '{profile}': {exception.Message}");
            error = exception.Message;
            return null;
        }
    }

    private static CachedItemDataset BuildDataset(string databasePath)
    {
        var dataset = new CachedItemDataset { DatabasePath = databasePath };
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = true,
            }.ToString()
        );
        connection.Open();

        dataset.Texts = LoadTexts(connection);
        var items = new List<RefItemRecord>();
        var byId = new Dictionary<uint, RefItemRecord>();
        var byCodeName = new Dictionary<string, RefItemRecord>(StringComparer.OrdinalIgnoreCase);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT \"Value\" FROM \"ref_item\";";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                RefItemRecord item;
                try
                {
                    item = JsonSerializer.Deserialize<RefItemRecord>(reader.GetString(0), JsonOptions);
                }
                catch
                {
                    continue;
                }
                if (item == null || item.ID == 0)
                    continue;

                items.Add(item);
                byId[item.ID] = item;
                if (!string.IsNullOrWhiteSpace(item.CodeName))
                    byCodeName[item.CodeName] = item;
            }
        }

        dataset.Items = items.ToArray();
        dataset.ById = byId;
        dataset.ByCodeName = byCodeName;
        LoadItemGroupings(connection, dataset);
        LoadMagicOptions(connection, dataset);
        return dataset;
    }

    private static void LoadMagicOptions(SqliteConnection connection, CachedItemDataset dataset)
    {
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'ref_magic_option' LIMIT 1;";
        if (tableCommand.ExecuteScalar() == null)
            return;

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_magic_option\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var record = JsonSerializer.Deserialize<RefMagicOptionRecord>(reader.GetString(0), JsonOptions);
                if (record != null && record.Id != 0)
                    dataset.MagicOptions[record.Id] = record;
            }
            catch
            {
                // Ignore malformed magic option rows.
            }
        }
    }

    private static void LoadItemGroupings(SqliteConnection connection, CachedItemDataset dataset)
    {
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'ref_item_grouping' LIMIT 1;";
        if (tableCommand.ExecuteScalar() == null)
            return;

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_item_grouping\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var record = JsonSerializer.Deserialize<RefItemGroupingRecord>(reader.GetString(0), JsonOptions);
                if (record == null || string.IsNullOrWhiteSpace(record.GroupKey))
                    continue;

                if (!string.IsNullOrWhiteSpace(record.CodeName))
                    dataset.ItemGroupingByCodeName[record.CodeName] = record.GroupKey;
                else
                    dataset.ItemGroupingByTypeId[
                        PackItemTypeId(record.TypeID1, record.TypeID2, record.TypeID3, record.TypeID4)
                    ] = record.GroupKey;
            }
            catch
            {
                // Ignore malformed item grouping rows.
            }
        }
    }

    private static Dictionary<string, string> LoadTexts(SqliteConnection connection)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'ref_text_lang_%' LIMIT 1;";
        var tableName = tableCommand.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(tableName))
            return result;

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Value\" FROM \"{tableName}\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var text = JsonSerializer.Deserialize<RefTextRecord>(reader.GetString(0), JsonOptions);
                if (text != null && !string.IsNullOrEmpty(text.NameStrId))
                    result[text.NameStrId] = text.Data ?? string.Empty;
            }
            catch
            {
                // Ignore malformed localization rows; item names fall back to code names.
            }
        }

        return result;
    }

    public static string GetCharacterIconFile(string profile, uint modelId)
    {
        if (modelId == 0)
            return null;

        var cacheKey = $"{profile.Trim().ToLowerInvariant()}|{modelId}";
        if (CharacterIconCache.TryGetValue(cacheKey, out var cached))
            return cached;

        try
        {
            var ensureError = ManagerReferenceService.EnsureDatabase(profile);
            if (!string.IsNullOrWhiteSpace(ensureError))
                return null;

            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var databasePath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "References",
                source.InstallHash + ".sqlite"
            );
            if (!File.Exists(databasePath))
                return null;

            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = true,
                }.ToString()
            );
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT \"Value\" FROM \"ref_character\" WHERE \"Key\" = $key LIMIT 1;";
            command.Parameters.AddWithValue("$key", modelId.ToString(CultureInfo.InvariantCulture));
            var json = command.ExecuteScalar() as string;
            if (string.IsNullOrWhiteSpace(json))
                return null;

            using var document = JsonDocument.Parse(json);
            var iconFile = document.RootElement.TryGetProperty("AssocFileIcon", out var iconElement)
                ? iconElement.GetString()
                : null;
            IconFileCacheSet(cacheKey, iconFile ?? string.Empty);
            return iconFile;
        }
        catch
        {
            return null;
        }
    }

    private static void IconFileCacheSet(string key, string value)
    {
        if (CharacterIconCache.Count > 2048)
            CharacterIconCache.Clear();
        CharacterIconCache[key] = value;
    }

    public static bool TryGetItemByCodeName(string profile, string codeName, out ItemReferenceInfo info)
    {
        info = null;
        if (string.IsNullOrWhiteSpace(codeName))
            return false;

        var dataset = GetDataset(profile, out _);
        if (dataset == null || !dataset.ByCodeName.TryGetValue(codeName, out var item))
            return false;

        info = new ItemReferenceInfo
        {
            Id = item.ID,
            CodeName = item.CodeName ?? string.Empty,
            Name = GetName(dataset, item),
            IconFile = item.AssocFileIcon ?? string.Empty,
            MaxStack = item.MaxStack,
            Rarity = item.Rarity,
            ItemType = ResolveItemType(dataset, item),
        };
        return true;
    }

    public static string GetText(string profile, string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return string.Empty;

        var dataset = GetDataset(profile, out _);
        if (dataset == null)
            return string.Empty;

        return dataset.Texts.TryGetValue(key, out var value) ? value : string.Empty;
    }

    public static ItemInfoResponse GetItemInfo(string profile, uint itemId)
    {
        return GetItemInfo(profile, itemId, null);
    }

    public static ItemInfoResponse GetItemInfo(string profile, uint itemId, ItemInfoInstanceRequest instance)
    {
        if (itemId == 0)
            return new ItemInfoResponse { Available = false, Error = "A valid item ID is required." };

        var dataset = GetDataset(profile, out var error);
        if (dataset == null)
            return new ItemInfoResponse { Available = false, Error = error };
        if (!dataset.ById.TryGetValue(itemId, out var item))
            return new ItemInfoResponse
            {
                Available = false,
                Error = $"Item {itemId} was not found in reference data.",
            };

        var name = GetName(dataset, item);
        var description = ResolveText(dataset, item.DescStrID, string.Empty);
        var isSoX = item.Rarity == 2 || item.Rarity == 6;
        var itemTypeKey = ResolveItemTypeKey(dataset, item);
        var itemType = ResolveItemType(dataset, item);
        var itemTypeLabel = ResolveText(dataset, "UIIT_STT_ITEM_TYPE", "Sort of item");
        var mountingPart = ResolveMountingPart(dataset, item);
        var mountingPartLabel = ResolveText(dataset, "UIIT_STT_ARMOR_POSITION", "Mounting part");

        var flags = new List<ItemInfoFlag>();
        void AddFlag(bool condition, string nameValue, string label)
        {
            if (condition)
                flags.Add(new ItemInfoFlag { Name = nameValue, Label = label });
        }

        AddFlag(IsEquip(item), "IsEquip", "Equipment");
        AddFlag(IsStackable(item), "IsStackable", "Stackable");
        AddFlag(IsGold(item), "IsGold", "Gold");
        AddFlag(IsAvatar(item), "IsAvatar", "Avatar");
        AddFlag(IsJobEquip(item), "IsJobEquip", "Job equipment");
        AddFlag(IsFellowEquip(item), "IsFellowEquip", "Fellow equipment");
        AddFlag(IsJobOutfit(item), "IsJobOutfit", "Job outfit");
        AddFlag(IsTrading(item), "IsTrading", "Trading goods");
        AddFlag(IsSpecialtyGoodBox(item), "IsSpecialtyGoodBox", "Specialty good box");
        AddFlag(IsQuest(item), "IsQuest", "Quest item");
        AddFlag(IsAmmunition(item), "IsAmmunition", "Ammunition");
        AddFlag(IsPet(item), "IsPet", "Pet / COS");
        AddFlag(IsGrowthPet(item), "IsGrowthPet", "Growth pet");
        AddFlag(IsGrabPet(item), "IsGrabPet", "Grab pet");
        AddFlag(IsFellowPet(item), "IsFellowPet", "Fellow pet");
        AddFlag(IsTransmonster(item), "IsTransmonster", "Transmonster");
        AddFlag(IsMagicCube(item), "IsMagicCube", "Magic cube");
        AddFlag(IsSkillItem(item), "IsSkill", "Skill item");
        AddFlag(IsPotion(item), "IsPotion", "Potion");
        AddFlag(IsHpPotion(item), "IsHpPotion", "HP potion");
        AddFlag(IsMpPotion(item), "IsMpPotion", "MP potion");
        AddFlag(IsAllPotion(item), "IsAllPotion", "All-purpose potion");
        AddFlag(IsUniversalPill(item), "IsUniversalPill", "Universal pill");
        AddFlag(IsPurificationPill(item), "IsPurificationPill", "Purification pill");
        AddFlag(IsAbnormalPotion(item), "IsAbnormalPotion", "Abnormal state potion");
        AddFlag(IsCosHpPotion(item), "IsCosHpPotion", "COS HP potion");
        AddFlag(IsFellowHpPotion(item), "IsFellowHpPotion", "Fellow HP potion");
        AddFlag(IsCosRevivalPotion(item), "IsCosRevivalPotion", "COS revival potion");
        AddFlag(IsHwanPotion(item), "IsHwanPotion", "Hwan potion");
        AddFlag(IsHgpPotion(item), "IsHgpPotion", "HGP potion");
        AddFlag(IsPet2SatietyPotion(item), "IsPet2SatietyPotion", "Pet 2 satiety potion");
        AddFlag(IsRepairKit(item), "IsRepairKit", "Repair kit");
        AddFlag(IsArmorItem(item), "IsArmor", "Armor");
        AddFlag(IsShieldItem(item), "IsShield", "Shield");
        AddFlag(IsAccessoryItem(item), "IsAccessory", "Accessory");
        AddFlag(IsWeaponItem(item), "IsWeapon", "Weapon");
        AddFlag(isSoX, "IsSoX", "SoX (Rarity 2/6)");
        AddFlag(item.CashItem != 0, "CashItem", "Cash shop item");
        AddFlag(item.TwoHanded != 0, "TwoHanded", "Two-handed");
        AddFlag(item.Quivered != 0, "Quivered", "Consumes ammunition");

        var skills = ParseItemSkills(dataset, item);

        var sections = new List<ItemInfoSection>();
        void AddSection(string title, params (string Label, object Value)[] properties)
        {
            sections.Add(
                new ItemInfoSection
                {
                    Title = title,
                    Properties = properties
                        .Select(property => new ItemInfoProperty
                        {
                            Label = property.Label,
                            Value = FormatValue(property.Value),
                        })
                        .ToArray(),
                }
            );
        }

        AddSection(
            "Identity",
            ("ID", item.ID),
            ("Code name", item.CodeName),
            ("Reference name", item.ObjName),
            ("Localization ID", item.NameStrID),
            ("Service", item.Service),
            ("Country", item.Country),
            ("Bionic", item.Bionic),
            ("Cash item", item.CashItem),
            ("Icon file", item.AssocFileIcon),
            ("Desc 1", item.Desc1),
            ("Desc 2", item.Desc2),
            ("Desc 3", item.Desc3),
            ("Desc 4", item.Desc4)
        );

        var classification = new List<(string Label, object Value)>
        {
            ("Type ID 1", item.TypeID1),
            ("Type ID 2", item.TypeID2),
            ("Type ID 3", item.TypeID3),
            ("Type ID 4", item.TypeID4),
            ("Item type", itemType),
        };
        if (!string.IsNullOrWhiteSpace(itemTypeKey))
            classification.Add(("Type key", itemTypeKey));
        classification.AddRange(
            new (string Label, object Value)[]
            {
                ("Sub type", GetSubType(item)),
                ("Rarity", $"{item.Rarity} — {GetRarityName(item.Rarity)}"),
                ("SoX", isSoX ? "Yes" : "No"),
                ("Degree", item.Degree),
                ("Degree offset", item.DegreeOffset),
                ("Item class", item.ItemClass),
                ("Max stack", item.MaxStack),
            }
        );
        AddSection("Classification", classification.ToArray());

        AddSection(
            "Requirements",
            ("Gender", FormatGender(item.ReqGender)),
            ("Required STR", item.ReqStr),
            ("Required INT", item.ReqInt),
            ("Level type 1", item.ReqLevelType1),
            ("Level 1", item.ReqLevel1),
            ("Level type 2", item.ReqLevelType2),
            ("Level 2", item.ReqLevel2),
            ("Level type 3", item.ReqLevelType3),
            ("Level 3", item.ReqLevel3),
            ("Level type 4", item.ReqLevelType4),
            ("Level 4", item.ReqLevel4)
        );

        AddSection(
            "Combat and modifiers",
            ("Two-handed", item.TwoHanded),
            ("Quivered", item.Quivered),
            ("Range", item.Range),
            ("Speed class", item.SpeedClass),
            ("Speed 1", item.Speed1),
            ("Speed 2", item.Speed2),
            ("Param 1", item.Param1),
            ("Param 2", item.Param2),
            ("Param 3", item.Param3),
            ("Param 4", item.Param4)
        );

        AddSection(
            "Behavior",
            ("Can drop", $"{item.CanDrop} — {FormatDropType(item.CanDrop)}"),
            ("Can use", $"{item.CanUse} — {FormatUseType(item.CanUse)}")
        );

        if (skills.Length > 0)
        {
            AddSection(
                "Item skills",
                skills
                    .Select(
                        (skill, index) =>
                            ($"Skill {index + 1}", (object)$"{skill.Name} (Lv. {skill.Level}) · {skill.Code}")
                    )
                    .ToArray()
            );
        }

        return new ItemInfoResponse
        {
            Available = true,
            Id = item.ID,
            CodeName = item.CodeName ?? string.Empty,
            Name = name,
            Description = description,
            IconFile = item.AssocFileIcon ?? string.Empty,
            IsSoX = isSoX,
            ItemTypeLabel = itemTypeLabel,
            ItemType = itemType,
            ItemTypeKey = itemTypeKey ?? string.Empty,
            MountingPartLabel = mountingPartLabel,
            MountingPart = mountingPart,
            Flags = flags.ToArray(),
            Skills = skills,
            Sections = sections.ToArray(),
            TextLines = BuildItemTextLines(
                dataset,
                item,
                itemType,
                itemTypeLabel,
                mountingPart,
                mountingPartLabel,
                instance
            ),
        };
    }

    private static ItemInfoTextLine[] BuildItemTextLines(
        CachedItemDataset dataset,
        RefItemRecord item,
        string itemType,
        string itemTypeLabel,
        string mountingPart,
        string mountingPartLabel,
        ItemInfoInstanceRequest instance
    )
    {
        var lines = new List<ItemInfoTextLine>();
        void Add(string kind, string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                lines.Add(new ItemInfoTextLine { Kind = kind, Text = text.Trim() });
        }

        Add("type", $"{ResolveText(dataset, "UIIT_STT_ITEM_TYPE", itemTypeLabel ?? "Sort of item")}: {itemType}");
        if (!string.IsNullOrWhiteSpace(mountingPart))
            Add(
                "type",
                $"{ResolveText(dataset, "UIIT_STT_ARMOR_POSITION", mountingPartLabel ?? "Mounting part")}: {mountingPart}"
            );

        if (item.Rarity == 2 || item.Rarity == 6)
        {
            var step = item.ItemClass > 0 ? item.ItemClass - 3 * ((item.ItemClass - 1) / 3) - 1 : -1;
            var sealKey =
                item.ItemClass >= 31 && item.ItemClass <= 34 ? "PARAM_RARE_FIRST2"
                : step == 0 ? "PARAM_RARE_FIRST"
                : step == 1 ? "PARAM_RARE_SECOND"
                : step == 2 ? "PARAM_RARE_THIRD"
                : null;
            if (!string.IsNullOrWhiteSpace(sealKey))
                Add("seal", ResolveText(dataset, sealKey, sealKey));
        }

        var degree = item.ItemClass > 0 ? (item.ItemClass - 1) / 3 + 1 : 0;
        if (IsEquip(item) && degree > 0)
        {
            var degreeFormat = ResolveText(dataset, "UIIT_TOOLTIP_EQUIPMENT_CLASS", "Degree: %d degrees");
            Add(
                "degree",
                degreeFormat.Contains("%d", StringComparison.Ordinal)
                    ? degreeFormat.Replace("%d", degree.ToString(CultureInfo.InvariantCulture))
                    : $"Degree: {degree}"
            );
        }

        AddEquipmentStats(dataset, item, instance, Add);
        AddRequirementLines(dataset, item, Add);
        AddMagicOptionLines(dataset, item, instance, Add);
        AddBindingLines(dataset, instance, Add);

        return lines.ToArray();
    }

    private static void AddEquipmentStats(
        CachedItemDataset dataset,
        RefItemRecord item,
        ItemInfoInstanceRequest instance,
        Action<string, string> add
    )
    {
        var variance = 0ul;
        if (instance != null && !string.IsNullOrWhiteSpace(instance.Attributes))
            ulong.TryParse(instance.Attributes, NumberStyles.Integer, CultureInfo.InvariantCulture, out variance);
        var byPlus = (byte)(instance?.OptLevel ?? 0);

        int Roll(int index) => (int)((variance >> (5 * index)) & 0x1F);
        static float Ratio(int roll) => roll / 31f;
        static int RollInt(int low, int high, int roll) => (int)((high - low) * Ratio(roll) + low);
        static int RollIntPlus(int low, int high, int roll, float perPlus, byte plus) =>
            (int)((high - low) * Ratio(roll) + low + perPlus * plus);
        static float RollFloat(float low, float high, int roll) => (float)((high - low) * Ratio(roll) + low);
        static float RollFloatPlus(float low, float high, int roll, float perPlus, byte plus) =>
            (float)((high - low) * Ratio(roll) + low + perPlus * plus);
        static int Quality(int roll) => Math.Min(100, (int)(roll * 100.0 / 31.0));
        static string Label(CachedItemDataset ds, string key, string fallback) =>
            string.Join(" ", ResolveText(ds, key, fallback).Split(' ', StringSplitOptions.RemoveEmptyEntries));

        void AddStat(string text)
        {
            add("stat", text);
        }

        void AddDurability(int roll)
        {
            var maxDurability = RollInt(item.DurMin, item.DurMax, roll);
            if (maxDurability <= 0)
                return;

            var percent = 0;
            if (instance?.MagicOptions != null)
            {
                foreach (var magicOption in instance.MagicOptions)
                {
                    if (magicOption == null || !dataset.MagicOptions.TryGetValue(magicOption.Id, out var option))
                        continue;
                    var name = option.Name ?? string.Empty;
                    if (
                        string.Equals(name, "MATTR_DUR", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "MATTR_DUR_SET", StringComparison.OrdinalIgnoreCase)
                    )
                        percent += (int)magicOption.Value;
                    else if (string.Equals(name, "MATTR_DEC_MAXDUR", StringComparison.OrdinalIgnoreCase))
                        percent -= (int)magicOption.Value;
                }
            }
            if (percent != 0)
                maxDurability = Math.Max(1, maxDurability + (int)(percent / 100.0 * maxDurability));

            var currentDurability =
                instance != null ? Math.Min((int)instance.Durability, maxDurability) : maxDurability;
            AddStat(
                $"{Label(dataset, "PARAM_DUR", "Durability")} {currentDurability}/{maxDurability} (+{Quality(roll)}%)"
            );
        }

        if (IsWeaponItem(item))
        {
            AddDurability(Roll(0));
            var phyMin = RollIntPlus(item.PhyAtkMinMin, item.PhyAtkMinMax, Roll(4), item.PhyAtkInc, byPlus);
            var phyMax = RollIntPlus(item.PhyAtkMaxMin, item.PhyAtkMaxMax, Roll(4), item.PhyAtkInc, byPlus);
            if (phyMax > 0)
                AddStat($"{Label(dataset, "PARAM_PA", "Phy. atk. pwr.")} {phyMin} ~ {phyMax} (+{Quality(Roll(4))}%)");
            var magMin = RollIntPlus(item.MagAtkMinMin, item.MagAtkMinMax, Roll(5), item.MagAtkInc, byPlus);
            var magMax = RollIntPlus(item.MagAtkMaxMin, item.MagAtkMaxMax, Roll(5), item.MagAtkInc, byPlus);
            if (magMax > 0)
                AddStat($"{Label(dataset, "PARAM_MA", "Mag. atk. pwr.")} {magMin} ~ {magMax} (+{Quality(Roll(5))}%)");
            if (item.Range != 0)
                AddStat($"{Label(dataset, "PARAM_RANGE", "Attack distance")} {item.Range / 10.0:F1} m");
            var hitRate = RollIntPlus(item.HitRateMin, item.HitRateMax, Roll(3), item.HitRateInc, byPlus);
            if (hitRate != 0)
                AddStat($"{Label(dataset, "PARAM_HR", "Attack rate")} {hitRate} (+{Quality(Roll(3))}%)");
            var critical = RollInt(item.CriticalMin, item.CriticalMax, Roll(6));
            if (critical != 0)
                AddStat($"{Label(dataset, "PARAM_CRITICAL", "Critical")} {critical} (+{Quality(Roll(6))}%)");
            if (
                item.PhyReinforceMinMin != 0
                || item.PhyReinforceMinMax != 0
                || item.PhyReinforceMaxMin != 0
                || item.PhyReinforceMaxMax != 0
            )
            {
                var min = RollFloat(item.PhyReinforceMinMin, item.PhyReinforceMinMax, Roll(1)) * 100f;
                var max = RollFloat(item.PhyReinforceMaxMin, item.PhyReinforceMaxMax, Roll(1)) * 100f;
                AddStat(
                    $"{Label(dataset, "PARAM_PHYSICAL_SPECIALIZE", "Physical reinforcement")} {min:F1} % ~ {max:F1} % (+{Quality(Roll(1))}%)"
                );
            }
            if (
                item.MagReinforceMinMin != 0
                || item.MagReinforceMinMax != 0
                || item.MagReinforceMaxMin != 0
                || item.MagReinforceMaxMax != 0
            )
            {
                var min = RollFloat(item.MagReinforceMinMin, item.MagReinforceMinMax, Roll(2)) * 100f;
                var max = RollFloat(item.MagReinforceMaxMin, item.MagReinforceMaxMax, Roll(2)) * 100f;
                AddStat(
                    $"{Label(dataset, "PARAM_MAGICAL_SPECIALIZE", "Magical reinforcement")} {min:F1} % ~ {max:F1} % (+{Quality(Roll(2))}%)"
                );
            }
            return;
        }

        if (item.TypeID2 == 1 && item.TypeID3 == 4)
        {
            AddDurability(Roll(0));
            var block = RollInt(item.BRMin, item.BRMax, Roll(3));
            if (block != 0)
                AddStat($"{Label(dataset, "PARAM_BLOCKING", "Blocking rate")} {block} (+{Quality(Roll(3))}%)");
            var phyDef = RollFloatPlus(item.PDMin, item.PDMax, Roll(4), item.PDInc, byPlus);
            if (phyDef != 0)
                AddStat($"{Label(dataset, "PARAM_PD", "Phy. def. pwr.")} {phyDef:F1} (+{Quality(Roll(4))}%)");
            var magDef = RollFloatPlus(item.MDMin, item.MDMax, Roll(5), item.MDInc, byPlus);
            if (magDef != 0)
                AddStat($"{Label(dataset, "PARAM_MD", "Mag. def. pwr.")} {magDef:F1} (+{Quality(Roll(5))}%)");
            AddReinforceLines(item, Roll, RollFloat, AddStat, Label, dataset);
            return;
        }

        if (IsArmorItem(item))
        {
            AddDurability(Roll(0));
            var phyDef = RollFloatPlus(item.PDMin, item.PDMax, Roll(3), item.PDInc, byPlus);
            if (phyDef != 0)
                AddStat($"{Label(dataset, "PARAM_PD", "Phy. def. pwr.")} {phyDef:F1} (+{Quality(Roll(3))}%)");
            var magDef = RollFloatPlus(item.MDMin, item.MDMax, Roll(4), item.MDInc, byPlus);
            if (magDef != 0)
                AddStat($"{Label(dataset, "PARAM_MD", "Mag. def. pwr.")} {magDef:F1} (+{Quality(Roll(4))}%)");
            var parry = RollIntPlus(item.ERMin, item.ERMax, Roll(5), item.ERInc, byPlus);
            if (parry != 0)
                AddStat($"{Label(dataset, "PARAM_ER", "Parry rate")} {parry} (+{Quality(Roll(5))}%)");
            AddReinforceLines(item, Roll, RollFloat, AddStat, Label, dataset);
            return;
        }

        if (IsAccessoryItem(item))
        {
            var phyAbsorb = RollFloatPlus(item.PARMin, item.PARMax, Roll(0), item.PARInc, byPlus);
            if (phyAbsorb != 0)
                AddStat($"{Label(dataset, "PARAM_PR", "Phy. absorption")} {phyAbsorb:F1} (+{Quality(Roll(0))}%)");
            var magAbsorb = RollFloatPlus(item.MARMin, item.MARMax, Roll(1), item.MARInc, byPlus);
            if (magAbsorb != 0)
                AddStat($"{Label(dataset, "PARAM_MR", "Mag. absorption")} {magAbsorb:F1} (+{Quality(Roll(1))}%)");
        }
    }

    private static void AddReinforceLines(
        RefItemRecord item,
        Func<int, int> roll,
        Func<float, float, int, float> rollFloat,
        Action<string> addStat,
        Func<CachedItemDataset, string, string, string> label,
        CachedItemDataset dataset
    )
    {
        if (item.PhyReinforceMin != 0 || item.PhyReinforceMax != 0)
        {
            var value = rollFloat(item.PhyReinforceMin, item.PhyReinforceMax, roll(1)) * 100f;
            addStat(
                $"{label(dataset, "PARAM_PHYSICAL_SPECIALIZE", "Physical reinforcement")} {value:F1} % (+{(int)(roll(1) * 100.0 / 31.0)}%)"
            );
        }
        if (item.MagReinforceMin != 0 || item.MagReinforceMax != 0)
        {
            var value = rollFloat(item.MagReinforceMin, item.MagReinforceMax, roll(2)) * 100f;
            addStat(
                $"{label(dataset, "PARAM_MAGICAL_SPECIALIZE", "Magical reinforcement")} {value:F1} % (+{(int)(roll(2) * 100.0 / 31.0)}%)"
            );
        }
    }

    private static void AddRequirementLines(CachedItemDataset dataset, RefItemRecord item, Action<string, string> add)
    {
        static string T(CachedItemDataset ds, string key, string fallback) => ResolveText(ds, key, fallback).Trim();
        var reqTypes = new[] { item.ReqLevelType1, item.ReqLevelType2, item.ReqLevelType3, item.ReqLevelType4 };
        var reqLevels = new[] { item.ReqLevel1, item.ReqLevel2, item.ReqLevel3, item.ReqLevel4 };
        for (var i = 0; i < 4; i++)
        {
            var type = reqTypes[i];
            var level = reqLevels[i];
            if (type <= 0)
                continue;
            if (type == 1)
            {
                add("req", $"{T(dataset, "PARAM_REQ_LV", "Required level")} {level}");
                continue;
            }
            if (type == 2 || type == 3 || type == 4)
            {
                var european = item.Country == 1;
                var key =
                    type == 2 ? (european ? "UIIT_STT_CLASS_EU_MERCHANT_%d" : "UIIT_STT_CLASS_MERCHANT_%d")
                    : type == 3 ? (european ? "UIIT_STT_CLASS_EU_THIEF_%d" : "UIIT_STT_CLASS_THIEF_%d")
                    : (european ? "UIIT_STT_CLASS_EU_HUNTER_%d" : "UIIT_STT_CLASS_HUNTER_%d");
                var gradeKey = key.Replace("%d", level.ToString(CultureInfo.InvariantCulture));
                var fallback =
                    type == 2 ? "Merchant"
                    : type == 3 ? "Thief"
                    : "Hunter";
                var grade = ResolveText(dataset, gradeKey, $"{fallback} {level}");
                add("req", $"{T(dataset, "UIIT_STT_CHAR_JOBGRADE", "Job level")}: {grade}");
                continue;
            }
            if (type == 10)
            {
                add("req", $"{T(dataset, "UIIT_STT_GUILD_REQUIRE_LEVEL", "Required Guild Level")} {level}");
                continue;
            }
            var masteryKey = type switch
            {
                0x101 => "UIIT_STT_MASTERY_VI",
                0x102 => "UIIT_STT_MASTERY_HEUK",
                0x103 => "UIIT_STT_MASTERY_PA",
                0x111 => "UIIT_STT_MASTERY_HAN",
                0x112 => "UIIT_STT_MASTERY_PUNG",
                0x113 => "UIIT_STT_MASTERY_HWA",
                0x114 => "UIIT_STT_MASTERY_GI",
                0x201 => "UIIT_STT_WARRIOR",
                0x202 => "UIIT_STT_WIZARD",
                0x203 => "UIIT_STT_ROG",
                0x204 => "UIIT_STT_WARLOCK",
                0x205 => "UIIT_STT_BARD",
                0x206 => "UIIT_STT_CLERIC",
                _ => null,
            };
            var masteryName = masteryKey != null ? ResolveText(dataset, masteryKey, "") : "";
            add(
                "req",
                $"{T(dataset, "PARAM_MASTERY_LEVEL", "Mastery level")}: {masteryName} {T(dataset, "PARAM_MASTERY", "Mastery")} {level}".Trim()
            );
        }

        if (item.ReqStr > 0)
            add("req", $"{T(dataset, "PARAM_STR", "Str")} {item.ReqStr}");
        if (item.ReqInt > 0)
            add("req", $"{T(dataset, "PARAM_INT", "Int")} {item.ReqInt}");
        if (item.ReqGender == 0)
            add("req", T(dataset, "UIO_NEWCHAR_CTL_FEMALE", "Female"));
        else if (item.ReqGender == 1)
            add("req", T(dataset, "UIO_NEWCHAR_CTL_MALE", "Male"));

        if (item.Country == 0)
            add("req", T(dataset, "UIO_NEWCHAR_CTL_CHINESE", "Chinese"));
        else if (item.Country == 1)
            add("req", T(dataset, "UIO_NEWCHAR_CTL_EUROPEAN", "European"));
        else if (item.Country == 2)
            add("req", T(dataset, "UIO_NEWCHAR_CTL_ARABIAN", "Arabian"));
    }

    private static void AddMagicOptionLines(
        CachedItemDataset dataset,
        RefItemRecord item,
        ItemInfoInstanceRequest instance,
        Action<string, string> add
    )
    {
        if (instance?.MagicOptions == null || instance.MagicOptions.Length == 0)
            return;

        string T(string key, string fallback) => ResolveText(dataset, key, fallback).Trim();

        foreach (var magicOption in instance.MagicOptions)
        {
            if (magicOption == null || !dataset.MagicOptions.TryGetValue(magicOption.Id, out var option))
                continue;

            var name = option.Name ?? string.Empty;
            var attr = option.AttrType ?? string.Empty;
            var value = magicOption.Value;
            var paramsArray = option.Params ?? Array.Empty<uint>();
            var min = paramsArray.Length > 1 ? (int)(paramsArray[1] >> 16) : 0;
            var max = 0;
            for (var i = 1; i < 4 && i < paramsArray.Length; i++)
            {
                var param = paramsArray[i];
                if ((param >> 16) == 0)
                    break;
                max = (int)(param >> 16);
                if ((param & 0xFFFF) == 0)
                    break;
                max = (int)(param & 0xFFFF);
            }
            var range = max - min;
            var percent = range > 0 ? (int)(((double)value - min) / range * 100.0) : 100;
            if (percent < 0)
                percent = 0;

            if (!attr.Contains('+', StringComparison.Ordinal))
            {
                if (string.Equals(name, "MATTR_DEC_MAXDUR", StringComparison.OrdinalIgnoreCase))
                {
                    add(
                        "penalty",
                        $"{T("PARAM_MAX_DURABILITY", "Maximum durability")} {value}% {T("PARAM_DECREASE", "Reduce")}"
                    );
                    continue;
                }
                if (string.Equals(name, "MATTR_NOT_REPARABLE", StringComparison.OrdinalIgnoreCase))
                {
                    var paramValue = paramsArray.Length > 2 ? paramsArray[2] : 0;
                    add(
                        "penalty",
                        $"{T("PARAM_NOT_REPARABLE", "Not Repairable")} ({T("PARAM_MAX_DURABILITY", "Maximum durability")} {paramValue}% {T("PARAM_INCREASE", "Increase")})"
                    );
                    continue;
                }
                add("penalty", $"{name} {value}");
                continue;
            }

            string line;
            switch (name.ToUpperInvariant())
            {
                case "MATTR_STR":
                case "MATTR_STR_SET":
                    line = $"{T("PARAM_STR", "Str")} {value} {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_INT":
                case "MATTR_INT_SET":
                    line = $"{T("PARAM_INT", "Int")} {value} {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_HP":
                case "MATTR_HP_SET":
                    line = $"{T("PARAM_HP", "HP")} {value} {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_MP":
                case "MATTR_MP_SET":
                    line = $"{T("PARAM_MP", "MP")} {value} {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_DUR":
                case "MATTR_DUR_SET":
                    line = $"{T("PARAM_DUR", "Durability")} {value}% {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_HR":
                    line = $"{T("PARAM_HR", "Attack rate")} {value}% {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_ER":
                case "MATTR_ER_SET":
                    line = $"{T("PARAM_ER", "Parry rate")} {value}% {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_CRITICAL":
                    line = $"{T("PARAM_CRITICAL", "Critical")} {value} {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_BLOCKRATE":
                    line =
                        $"{T("PARAM_BLOCKING", "Blocking rate")} {value} {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_REGENHPMP":
                    line =
                        $"{T("PARAM_HEAL_HP", "HP recovery")}/{T("PARAM_HEAL_MP", "MP recovery")} {value}% {T("PARAM_INCREASE", "Increase")} (+{percent}%)";
                    break;
                case "MATTR_REPAIR":
                    line =
                        $"{T("PARAM_REPAIR", "Available Number of Repair")} ({Math.Max(0, (long)value - 1)}{T("UIIT_STT_COUNT", " time(s)")})";
                    break;
                case "MATTR_LUCK":
                case "MATTR_LUCK_SET":
                    line = $"{T("PARAM_LUCK", "Luck")}({value}{T("UIIT_STT_COUNT", " time(s)")})";
                    break;
                case "MATTR_SOLID":
                    line = $"{T("PARAM_SOLID", "Steady")}({value}{T("UIIT_STT_COUNT", " time(s)")})";
                    break;
                case "MATTR_ASTRAL":
                    line = $"{T("PARAM_ASTRAL", "Astral")} {value} {T("UIIT_STT_COUNT", " time(s)")}";
                    break;
                case "MATTR_ATHANASIA":
                    line = $"{T("PARAM_ATHANASIA", "Immortal")}({value}{T("UIIT_STT_COUNT", " time(s)")})";
                    break;
                default:
                    line = $"{name} {value} (+{percent}%)";
                    break;
            }
            add("blue", line);
        }
    }

    private static void AddBindingLines(
        CachedItemDataset dataset,
        ItemInfoInstanceRequest instance,
        Action<string, string> add
    )
    {
        if (instance?.BindingOptions == null || instance.BindingOptions.Length == 0)
            return;
        var advanced = instance.BindingOptions.Count(binding => binding != null && binding.Type == 2);
        if (advanced <= 0)
            return;
        var format = ResolveText(
            dataset,
            "UIIT_STT_SOCKET_TIP_UPPER_REINFOREC_USED",
            "Advanced elixir is in effect  [+%d]"
        );
        add(
            "blue",
            format.Contains("%d", StringComparison.Ordinal)
                ? format.Replace("%d", advanced.ToString(CultureInfo.InvariantCulture))
                : format
        );
    }

    private static ItemInfoSkill[] ParseItemSkills(CachedItemDataset dataset, RefItemRecord item)
    {
        var candidates = new[] { item.Desc1, item.Desc2, item.Desc3, item.Desc4 }
            .Select(value => (value ?? string.Empty).Trim())
            .Where(value => value.Length > 0 && !string.Equals(value, "xxx", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (candidates.Length == 0)
            return Array.Empty<ItemInfoSkill>();

        var skillsByCode = LoadSkillRecords(dataset);
        var result = new List<ItemInfoSkill>();
        foreach (var code in candidates)
        {
            if (!skillsByCode.TryGetValue(code, out var skill))
                continue;

            var name =
                !string.IsNullOrWhiteSpace(skill.UI_SkillName)
                && dataset.Texts.TryGetValue(skill.UI_SkillName, out var text)
                && !string.IsNullOrWhiteSpace(text)
                    ? text
                    : skill.Basic_Code ?? code;
            var paramsList = skill.Params ?? Array.Empty<int>();
            var isAttack = paramsList.Contains(6386804);
            var isPassive = skill.Basic_Activity == 0;
            var isImbue = skill.Basic_Activity == 1 && isAttack;

            var properties = new (string Label, object Value)[]
            {
                ("Skill ID", skill.ID),
                ("Code", skill.Basic_Code),
                ("Level", skill.Basic_Level),
                ("Group ID", skill.GroupID),
                ("Basic group", skill.Basic_Group),
                ("Activity", skill.Basic_Activity),
                ("Chain code", skill.Basic_ChainCode),
                ("Preparing time", skill.Action_PreparingTime),
                ("Casting time", skill.Action_CastingTime),
                ("Action duration", skill.Action_ActionDuration),
                ("Reuse delay", skill.Action_ReuseDelay),
                ("Overlap", skill.Action_Overlap),
                ("Range", skill.Action_Range),
                ("Target required", skill.Target_Required),
                ("Self target", skill.TargetGroup_Self),
                ("Ally target", skill.TargetGroup_Ally),
                ("Party target", skill.TargetGroup_Party),
                ("Enemy monster target", skill.TargetGroup_Enemy_M),
                ("Enemy player target", skill.TargetGroup_Enemy_P),
                ("Select dead body", skill.TargetEtc_SelectDeadBody),
                ("Mastery 1", skill.ReqCommon_Mastery1),
                ("Mastery 1 level", skill.ReqCommon_MasteryLevel1),
                ("Mastery 2", skill.ReqCommon_Mastery2),
                ("Mastery 2 level", skill.ReqCommon_MasteryLevel2),
                ("Required STR", skill.ReqCommon_Str),
                ("Required INT", skill.ReqCommon_Int),
                ("Required SP", skill.ReqLearn_SP),
                ("Required race", skill.ReqLearn_Race),
                ("MP cost", skill.Consume_MP),
                ("UI icon", skill.UI_IconFile),
                ("Params", string.Join(", ", paramsList)),
            };

            result.Add(
                new ItemInfoSkill
                {
                    Id = skill.ID,
                    Code = skill.Basic_Code ?? code,
                    Name = name,
                    Level = skill.Basic_Level,
                    IconFile = skill.UI_IconFile ?? string.Empty,
                    IsAttack = isAttack,
                    IsPassive = isPassive,
                    IsImbue = isImbue,
                    Properties = properties
                        .Select(property => new ItemInfoProperty
                        {
                            Label = property.Label,
                            Value = FormatValue(property.Value),
                        })
                        .ToArray(),
                }
            );
        }

        return result.ToArray();
    }

    private static Dictionary<string, RefSkillRecord> LoadSkillRecords(CachedItemDataset dataset)
    {
        lock (dataset.SkillLock)
        {
            if (dataset.SkillsByCode != null)
                return dataset.SkillsByCode;

            var result = new Dictionary<string, RefSkillRecord>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(dataset.DatabasePath) || !File.Exists(dataset.DatabasePath))
            {
                dataset.SkillsByCode = result;
                return result;
            }

            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = dataset.DatabasePath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = true,
                }.ToString()
            );
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT \"Value\" FROM \"ref_skill\";";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                try
                {
                    var skill = JsonSerializer.Deserialize<RefSkillRecord>(reader.GetString(0), JsonOptions);
                    if (skill == null || string.IsNullOrWhiteSpace(skill.Basic_Code))
                        continue;
                    result[skill.Basic_Code] = skill;
                }
                catch
                {
                    // Ignore malformed skill rows.
                }
            }

            dataset.SkillsByCode = result;
            return result;
        }
    }

    private static string FormatValue(object value)
    {
        if (value == null)
            return string.Empty;
        var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        return text;
    }

    private static string ResolveItemTypeKey(CachedItemDataset dataset, RefItemRecord item)
    {
        if (
            !string.IsNullOrWhiteSpace(item.CodeName)
            && dataset.ItemGroupingByCodeName.TryGetValue(item.CodeName, out var byName)
            && !string.IsNullOrWhiteSpace(byName)
        )
            return byName;

        return dataset.ItemGroupingByTypeId.TryGetValue(
            PackItemTypeId(item.TypeID1, item.TypeID2, item.TypeID3, item.TypeID4),
            out var byTypeId
        )
            ? byTypeId
            : string.Empty;
    }

    private static string ResolveItemType(CachedItemDataset dataset, RefItemRecord item)
    {
        var groupingKey = ResolveItemTypeKey(dataset, item);
        if (
            !string.IsNullOrWhiteSpace(groupingKey)
            && dataset.Texts.TryGetValue(groupingKey, out var grouped)
            && !string.IsNullOrWhiteSpace(grouped)
        )
            return grouped.Trim();

        // Newer item types may not be listed in the client's item_grouping.txt; keep the
        // classification fallback for those.
        return GetKind(item);
    }

    private static uint PackItemTypeId(byte typeId1, byte typeId2, byte typeId3, byte typeId4)
    {
        // Same packing as the client's STypeID (bionic/cash bits are not present on item records).
        return ((uint)(typeId4 & 0x1F) << 11)
            | ((uint)(typeId3 & 0x0F) << 7)
            | ((uint)(typeId2 & 0x03) << 5)
            | ((uint)(typeId1 & 0x07) << 2);
    }

    private static string ResolveMountingPart(CachedItemDataset dataset, RefItemRecord item)
    {
        if (!IsEquip(item) || !IsArmorType(item.TypeID3) || item.TypeID4 < 1 || item.TypeID4 > 6)
            return string.Empty;

        var key = item.TypeID4 switch
        {
            1 => "UIIT_STT_ARMOR_POSITION_HEAD",
            2 => "UIIT_STT_ARMOR_POSITION_SHOULDER",
            3 => "UIIT_STT_ARMOR_POSITION_BREAST",
            4 => "UIIT_STT_ARMOR_POSITION_LEG",
            5 => "UIIT_STT_ARMOR_POSITION_HAND",
            6 => "UIIT_STT_ARMOR_POSITION_FOOT",
            _ => string.Empty,
        };
        var fallback = item.TypeID4 switch
        {
            1 => "Head",
            2 => "Shoulder",
            3 => "Chest",
            4 => "Legs",
            5 => "Hands",
            6 => "Feet",
            _ => string.Empty,
        };
        return ResolveText(dataset, key, fallback);
    }

    private static string ResolveText(CachedItemDataset dataset, string key, string fallback)
    {
        if (
            !string.IsNullOrWhiteSpace(key)
            && dataset.Texts.TryGetValue(key, out var value)
            && !string.IsNullOrWhiteSpace(value)
        )
            return value.Trim();

        return fallback;
    }

    private static string FormatGender(int gender)
    {
        return gender switch
        {
            0 => "Female",
            1 => "Male",
            _ => "Neutral",
        };
    }

    private static string GetRarityName(int rarity)
    {
        return rarity switch
        {
            0 => "Class A (White)",
            1 => "Class B (Blue)",
            2 => "Class C (SoX)",
            3 => "Class D (Set)",
            4 => "Class E",
            5 => "Class F",
            6 => "Class G (Rare)",
            7 => "Class H (Legend)",
            8 => "Class I (Unique)",
            _ => $"Class {rarity}",
        };
    }

    private static string FormatDropType(int value)
    {
        var flags = new List<string>();
        if ((value & 1) != 0)
            flags.Add("Death");
        if ((value & 2) != 0)
            flags.Add("Player");
        return flags.Count == 0 ? "No" : string.Join(" | ", flags);
    }

    private static string FormatUseType(int value)
    {
        var flags = new List<string>();
        if ((value & 1) != 0)
            flags.Add("Yes");
        if ((value & 128) != 0)
            flags.Add("Ask");
        if (value == 126)
            flags.Add("Unknown");
        return flags.Count == 0 ? "No" : string.Join(" | ", flags);
    }

    private static string GetKind(RefItemRecord item)
    {
        if (item.TypeID2 == 1)
        {
            if (item.TypeID3 == 6)
                return "Weapon";
            if (IsArmorType(item.TypeID3))
                return "Armor";
            if (item.TypeID3 == 4)
                return "Shield";
            if (item.TypeID3 == 5 || item.TypeID3 == 12)
                return "Accessory";
            if (item.TypeID3 == 13)
                return "Avatar";
            if (item.TypeID3 == 14)
                return "Devil";
            if (item.TypeID3 == 7)
                return "Job outfit";
        }
        if (item.TypeID2 == 2)
        {
            if (item.TypeID3 == 1)
                return "Pet / COS";
            if (item.TypeID3 == 2)
                return "Transmonster";
            if (item.TypeID3 == 3)
                return "Magic cube";
        }
        if (item.TypeID2 == 3)
        {
            if (item.TypeID3 == 10 || item.TypeID3 == 11)
                return "Alchemy";
            if (item.TypeID3 == 9)
                return "Quest";
            if (item.TypeID3 == 4)
                return "Ammunition";
            if (item.TypeID3 == 5)
                return item.TypeID4 == 0 ? "Gold"
                    : item.TypeID4 == 1 ? "Coin"
                    : "Stackable";
            if (item.TypeID3 == 8)
                return "Trading goods";
            if (item.TypeID3 == 13)
                return "Skill item";
            if (item.TypeID3 == 1)
                return "Potion";
            if (item.TypeID3 == 2)
                return "Pill / Potion";
            return "Stackable";
        }
        return "Other";
    }

    private static string GetSubType(RefItemRecord item)
    {
        if (item.TypeID2 == 1 && item.TypeID3 == 6)
        {
            return item.TypeID4 switch
            {
                2 => "Sword",
                3 => "Blade",
                4 => "Spear",
                5 => "Glave",
                6 => "Bow",
                7 => "1H Sword",
                8 => "2H Sword",
                9 => "Axe",
                10 => "W.Rod",
                11 => "Staff",
                12 => "Crossbow",
                13 => "Dagger",
                14 => "Harp",
                15 => "C.Rod",
                16 => "Fortress hammer",
                _ => $"Weapon type {item.TypeID4}",
            };
        }
        if (item.TypeID2 == 1 && IsArmorType(item.TypeID3))
        {
            var race = item.TypeID3 is 1 or 2 or 3 ? "Chinese" : "European";
            var style = ((item.TypeID3 - 1) % 3) switch
            {
                0 => "Clothes",
                1 => "Light",
                2 => "Heavy",
                _ => "Armor",
            };
            var part = item.TypeID4 switch
            {
                1 => "Head",
                2 => "Shoulder",
                3 => "Chest",
                4 => "Legs",
                5 => "Hands",
                6 => "Feet",
                _ => $"Part {item.TypeID4}",
            };
            return $"{race} {style} · {part}";
        }
        if (item.TypeID2 == 1 && item.TypeID3 == 4)
            return item.TypeID4 == 1 ? "Chinese shield"
                : item.TypeID4 == 2 ? "European shield"
                : "Shield";
        if (item.TypeID2 == 1 && (item.TypeID3 == 5 || item.TypeID3 == 12))
        {
            var race = item.TypeID3 == 5 ? "Chinese" : "European";
            var type = item.TypeID4 switch
            {
                1 => "Earring",
                2 => "Necklace",
                3 => "Ring",
                _ => $"Accessory {item.TypeID4}",
            };
            return $"{race} {type}";
        }
        if (item.TypeID2 == 1 && item.TypeID3 == 13)
        {
            return item.TypeID4 switch
            {
                1 => "Head piece",
                2 => "Chest",
                3 => "Attachment",
                4 => "Flag",
                _ => $"Avatar part {item.TypeID4}",
            };
        }
        if (item.TypeID2 == 1 && item.TypeID3 == 14)
            return "Devil spirit";
        if (item.TypeID2 == 1 && item.TypeID3 == 7)
            return $"Job item type {item.TypeID4}";
        if (item.TypeID2 == 2 && item.TypeID3 == 1)
        {
            return item.TypeID4 switch
            {
                1 => "Growth pet",
                2 => "Grab pet",
                3 => "Fellow pet",
                _ => "Pet / COS",
            };
        }
        return string.Empty;
    }

    private static bool IsEquip(RefItemRecord item) => item.TypeID2 == 1;

    private static bool IsStackable(RefItemRecord item) => item.TypeID2 == 3;

    private static bool IsAvatar(RefItemRecord item) => IsEquip(item) && (item.TypeID3 == 13 || item.TypeID3 == 14);

    private static bool IsJobEquip(RefItemRecord item) => item.TypeID2 == 4;

    private static bool IsFellowEquip(RefItemRecord item) => item.TypeID2 == 5;

    private static bool IsJobOutfit(RefItemRecord item) =>
        IsEquip(item) && item.TypeID3 == 7 && item.TypeID4 != 4 && item.TypeID4 != 5;

    private static bool IsTrading(RefItemRecord item) => IsStackable(item) && item.TypeID3 == 8;

    private static bool IsSpecialtyGoodBox(RefItemRecord item) => IsTrading(item) && item.TypeID4 == 3;

    private static bool IsQuest(RefItemRecord item) => IsStackable(item) && item.TypeID3 == 9;

    private static bool IsAmmunition(RefItemRecord item) => IsStackable(item) && item.TypeID3 == 4;

    private static bool IsPet(RefItemRecord item) => item.TypeID2 == 2 && item.TypeID3 == 1;

    private static bool IsGrowthPet(RefItemRecord item) => IsPet(item) && item.TypeID4 == 1;

    private static bool IsGrabPet(RefItemRecord item) => IsPet(item) && item.TypeID4 == 2;

    private static bool IsFellowPet(RefItemRecord item) => IsPet(item) && item.TypeID4 == 3;

    private static bool IsTransmonster(RefItemRecord item) => item.TypeID2 == 2 && item.TypeID3 == 2;

    private static bool IsMagicCube(RefItemRecord item) => item.TypeID2 == 2 && item.TypeID3 == 3;

    private static bool IsSkillItem(RefItemRecord item) => IsStackable(item) && item.TypeID3 == 13 && item.TypeID4 == 1;

    private static bool IsPotion(RefItemRecord item) => IsStackable(item) && item.TypeID3 == 1;

    private static bool IsHpPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 1;

    private static bool IsMpPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 2;

    private static bool IsAllPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 3;

    private static bool IsUniversalPill(RefItemRecord item) =>
        IsStackable(item) && item.TypeID3 == 2 && item.TypeID4 == 6;

    private static bool IsPurificationPill(RefItemRecord item) =>
        IsStackable(item) && item.TypeID3 == 2 && item.TypeID4 == 1;

    private static bool IsAbnormalPotion(RefItemRecord item) =>
        IsStackable(item) && item.TypeID3 == 2 && item.TypeID4 == 9;

    private static bool IsCosHpPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 4 && item.Param2 == 0;

    private static bool IsFellowHpPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 4 && item.Param2 != 0;

    private static bool IsCosRevivalPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 6;

    private static bool IsHwanPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 8;

    private static bool IsHgpPotion(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 9 && item.Param1 == 10;

    private static bool IsPet2SatietyPotion(RefItemRecord item) =>
        IsPotion(item) && item.TypeID4 == 9 && item.Param1 > 10;

    private static bool IsRepairKit(RefItemRecord item) => IsPotion(item) && item.TypeID4 == 10;

    private static bool IsArmorItem(RefItemRecord item) =>
        (IsEquip(item) && item.TypeID3 == 1) || item.TypeID3 is 2 or 3 or 9 or 10 or 11;

    private static bool IsShieldItem(RefItemRecord item) => IsEquip(item) && item.TypeID3 == 4;

    private static bool IsAccessoryItem(RefItemRecord item) =>
        (IsEquip(item) && item.TypeID3 == 5) || item.TypeID3 == 12;

    private static bool IsWeaponItem(RefItemRecord item) => IsEquip(item) && item.TypeID3 == 6;

    internal sealed class ItemReferenceInfo
    {
        public uint Id { get; set; }
        public string CodeName { get; set; }
        public string Name { get; set; }
        public string IconFile { get; set; }
        public int MaxStack { get; set; }
        public int Rarity { get; set; }
        public string ItemType { get; set; }
    }

    private sealed class RefItemGroupingRecord
    {
        public string GroupKey { get; set; }
        public string CodeName { get; set; }
        public byte TypeID1 { get; set; }
        public byte TypeID2 { get; set; }
        public byte TypeID3 { get; set; }
        public byte TypeID4 { get; set; }
    }

    private sealed class CachedItemDataset
    {
        public string Stamp { get; set; }
        public string DatabasePath { get; set; }
        public RefItemRecord[] Items { get; set; } = Array.Empty<RefItemRecord>();
        public Dictionary<uint, RefItemRecord> ById { get; set; } = new();
        public Dictionary<string, RefItemRecord> ByCodeName { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Texts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ItemGroupingByCodeName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<uint, string> ItemGroupingByTypeId { get; } = new();
        public object SkillLock { get; } = new();
        public Dictionary<string, RefSkillRecord> SkillsByCode { get; set; }
        public Dictionary<uint, RefMagicOptionRecord> MagicOptions { get; } = new();
    }

    private sealed class RefMagicOptionRecord
    {
        public uint Id { get; set; }
        public string Name { get; set; }
        public string AttrType { get; set; }
        public byte Level { get; set; }
        public uint[] Params { get; set; } = Array.Empty<uint>();
        public string[] AvailGroups { get; set; } = Array.Empty<string>();
        public int[] ReqClasses { get; set; } = Array.Empty<int>();
    }

    private sealed class RefSkillRecord
    {
        public uint ID { get; set; }
        public int GroupID { get; set; }
        public string Basic_Code { get; set; }
        public string Basic_Group { get; set; }
        public byte Basic_Level { get; set; }
        public byte Basic_Activity { get; set; }
        public uint Basic_ChainCode { get; set; }
        public int Action_PreparingTime { get; set; }
        public int Action_CastingTime { get; set; }
        public int Action_ActionDuration { get; set; }
        public int Action_ReuseDelay { get; set; }
        public int Action_Overlap { get; set; }
        public int Action_Range { get; set; }
        public bool Target_Required { get; set; }
        public bool TargetGroup_Self { get; set; }
        public bool TargetGroup_Ally { get; set; }
        public bool TargetGroup_Party { get; set; }
        public bool TargetGroup_Enemy_M { get; set; }
        public bool TargetGroup_Enemy_P { get; set; }
        public bool TargetEtc_SelectDeadBody { get; set; }
        public int ReqCommon_Mastery1 { get; set; }
        public int ReqCommon_Mastery2 { get; set; }
        public byte ReqCommon_MasteryLevel1 { get; set; }
        public byte ReqCommon_MasteryLevel2 { get; set; }
        public short ReqCommon_Str { get; set; }
        public short ReqCommon_Int { get; set; }
        public int ReqLearn_SP { get; set; }
        public byte ReqLearn_Race { get; set; }
        public short Consume_MP { get; set; }
        public string UI_SkillName { get; set; }
        public string UI_IconFile { get; set; }
        public int[] Params { get; set; }
    }

    private sealed class RefItemRecord
    {
        public byte Service { get; set; }
        public uint ID { get; set; }
        public string CodeName { get; set; }
        public string ObjName { get; set; }
        public string NameStrID { get; set; }
        public string Desc1 { get; set; }
        public string Desc2 { get; set; }
        public string Desc3 { get; set; }
        public string Desc4 { get; set; }
        public byte TypeID1 { get; set; }
        public byte TypeID2 { get; set; }
        public byte TypeID3 { get; set; }
        public byte TypeID4 { get; set; }
        public byte Bionic { get; set; }
        public int Country { get; set; }
        public byte Degree { get; set; }
        public int DegreeOffset { get; set; }
        public int ItemClass { get; set; }
        public int MaxStack { get; set; }
        public int Param1 { get; set; }
        public int Param2 { get; set; }
        public int Param3 { get; set; }
        public int Param4 { get; set; }
        public int Quivered { get; set; }
        public int Range { get; set; }
        public int ReqInt { get; set; }
        public int ReqStr { get; set; }
        public int SpeedClass { get; set; }
        public int TwoHanded { get; set; }
        public int CanDrop { get; set; }
        public int CanUse { get; set; }
        public int ReqLevelType1 { get; set; }
        public int ReqLevelType2 { get; set; }
        public int ReqLevelType3 { get; set; }
        public int ReqLevelType4 { get; set; }
        public byte ReqLevel1 { get; set; }
        public byte ReqLevel2 { get; set; }
        public byte ReqLevel3 { get; set; }
        public byte ReqLevel4 { get; set; }
        public int Speed1 { get; set; }
        public int Speed2 { get; set; }
        public byte ReqGender { get; set; }
        public byte Rarity { get; set; }
        public byte CashItem { get; set; }
        public string AssocFileIcon { get; set; }
        public string DescStrID { get; set; }
        public int SetId { get; set; }
        public int DurMin { get; set; }
        public int DurMax { get; set; }
        public float PDMin { get; set; }
        public float PDMax { get; set; }
        public float PDInc { get; set; }
        public int ERMin { get; set; }
        public int ERMax { get; set; }
        public float ERInc { get; set; }
        public float PARMin { get; set; }
        public float PARMax { get; set; }
        public float PARInc { get; set; }
        public int BRMin { get; set; }
        public int BRMax { get; set; }
        public float MDMin { get; set; }
        public float MDMax { get; set; }
        public float MDInc { get; set; }
        public float MARMin { get; set; }
        public float MARMax { get; set; }
        public float MARInc { get; set; }
        public float PhyReinforceMin { get; set; }
        public float PhyReinforceMax { get; set; }
        public float MagReinforceMin { get; set; }
        public float MagReinforceMax { get; set; }
        public int PhyAtkMinMin { get; set; }
        public int PhyAtkMinMax { get; set; }
        public int PhyAtkMaxMin { get; set; }
        public int PhyAtkMaxMax { get; set; }
        public float PhyAtkInc { get; set; }
        public int MagAtkMinMin { get; set; }
        public int MagAtkMinMax { get; set; }
        public int MagAtkMaxMin { get; set; }
        public int MagAtkMaxMax { get; set; }
        public float MagAtkInc { get; set; }
        public float PhyReinforceMinMin { get; set; }
        public float PhyReinforceMinMax { get; set; }
        public float PhyReinforceMaxMin { get; set; }
        public float PhyReinforceMaxMax { get; set; }
        public float MagReinforceMinMin { get; set; }
        public float MagReinforceMinMax { get; set; }
        public float MagReinforceMaxMin { get; set; }
        public float MagReinforceMaxMax { get; set; }
        public int HitRateMin { get; set; }
        public int HitRateMax { get; set; }
        public float HitRateInc { get; set; }
        public int CriticalMin { get; set; }
        public int CriticalMax { get; set; }
    }

    private sealed class RefTextRecord
    {
        public string Data { get; set; }
        public string NameStrId { get; set; }
    }
}
