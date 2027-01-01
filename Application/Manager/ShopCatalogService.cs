using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RSBot.FileSystem;

namespace RSBot.Manager;

internal static class ShopCatalogService
{
    private const string ServerDep = "server_dep\\silkroad\\textdata";
    private static readonly object SyncRoot = new();
    private static readonly ConcurrentDictionary<string, CachedCatalog> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, CachedCatalogResponse> ResponseCache = new(
        StringComparer.OrdinalIgnoreCase
    );

    public static ShopCatalogResponse GetCatalog(string profile)
    {
        try
        {
            var catalog = GetOrLoadCatalog(profile, out var stamp, out var error);
            if (catalog == null)
                return new ShopCatalogResponse { Available = false, Error = error };

            var language = ManagerProfileStore.GetProfileLanguage(profile) ?? string.Empty;
            var responseKey = $"{profile.Trim().ToLowerInvariant()}|{stamp}|{language}";
            if (ResponseCache.TryGetValue(responseKey, out var cachedResponse) && cachedResponse.Response != null)
                return cachedResponse.Response;

            var response = BuildResponse(profile, catalog);
            ResponseCache[responseKey] = new CachedCatalogResponse { Stamp = stamp, Response = response };
            return response;
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not parse NPC shop catalog for profile '{profile}': {exception.Message}");
            return new ShopCatalogResponse { Available = false, Error = exception.Message };
        }
    }

    public static NpcShopResponse GetNpcShop(string profile, string npcCodeName)
    {
        try
        {
            var catalog = GetOrLoadCatalog(profile, out _, out var error);
            if (catalog == null)
                return new NpcShopResponse
                {
                    Available = false,
                    Error = error,
                    NpcCodeName = npcCodeName,
                };

            return BuildNpcShopResponse(profile, catalog, npcCodeName);
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not parse NPC shop for profile '{profile}': {exception.Message}");
            return new NpcShopResponse
            {
                Available = false,
                Error = exception.Message,
                NpcCodeName = npcCodeName,
            };
        }
    }

    private static RawCatalog GetOrLoadCatalog(string profile, out string stamp, out string error)
    {
        stamp = null;
        error = null;
        var ensureError = ManagerReferenceService.EnsureDatabase(profile);
        if (!string.IsNullOrWhiteSpace(ensureError))
        {
            error = ensureError;
            return null;
        }

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var mediaPath = Path.Combine(source.InstallPath, "media.pk2");
        if (!File.Exists(mediaPath))
        {
            error = "media.pk2 was not found for this client.";
            return null;
        }

        var info = new FileInfo(mediaPath);
        stamp = $"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}";
        if (Cache.TryGetValue(source.InstallHash, out var cached) && cached.Stamp == stamp && cached.Catalog != null)
            return cached.Catalog;

        lock (SyncRoot)
        {
            if (Cache.TryGetValue(source.InstallHash, out cached) && cached.Stamp == stamp && cached.Catalog != null)
                return cached.Catalog;

            var catalog = BuildCatalog(profile, mediaPath, source.Pk2Key);
            Cache[source.InstallHash] = new CachedCatalog { Stamp = stamp, Catalog = catalog };
            return catalog;
        }
    }

    private static ShopCatalogResponse BuildResponse(string profile, RawCatalog catalog)
    {
        var aggregates = new Dictionary<string, CategoryAggregate>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in catalog.Groups.OrderBy(item => item.CodeName, StringComparer.OrdinalIgnoreCase))
        {
            var category = Categorize(group.CodeName, group.NpcCodeName);
            if (!aggregates.TryGetValue(category, out var aggregate))
            {
                aggregate = new CategoryAggregate { Category = category, Name = GetCategoryName(category) };
                aggregates[category] = aggregate;
            }

            foreach (var tab in group.Tabs)
            {
                var tabName = ItemReferenceService.GetText(profile, tab.StrId);
                if (string.IsNullOrWhiteSpace(tabName))
                    tabName = Prettify(tab.CodeName);
                tabName = tabName.Trim();
                if (tabName.Length == 0)
                    tabName = "Goods";

                if (!aggregate.TabsByName.TryGetValue(tabName, out var aggregateTab))
                {
                    aggregateTab = new CategoryTab { Name = tabName };
                    aggregate.TabsByName[tabName] = aggregateTab;
                    aggregate.Tabs.Add(aggregateTab);
                }

                foreach (var item in tab.Items)
                {
                    if (!aggregate.SeenPackages.Add(item.PackageCodeName))
                        continue;
                    aggregateTab.Items.Add(item);
                }
            }
        }

        var categoryOrder = new[] { "potion", "stable", "protector", "weapon", "accessory", "other" };
        var groups = new List<ShopCatalogGroup>();
        foreach (var category in categoryOrder)
        {
            if (!aggregates.TryGetValue(category, out var aggregate))
                continue;

            var tabs = new List<ShopCatalogTab>();
            foreach (var tab in aggregate.Tabs)
            {
                var items = new List<ShopCatalogItem>();
                foreach (var item in tab.Items)
                    items.Add(CreateCatalogItem(profile, item));

                if (items.Count == 0)
                    continue;

                items.Sort(
                    (left, right) =>
                    {
                        var compare = string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
                        return compare != 0
                            ? compare
                            : string.Compare(
                                left.PackageCodeName,
                                right.PackageCodeName,
                                StringComparison.OrdinalIgnoreCase
                            );
                    }
                );

                tabs.Add(
                    new ShopCatalogTab
                    {
                        Id = $"{aggregate.Category}_{tabs.Count + 1}",
                        Name = tab.Name,
                        Items = items.ToArray(),
                    }
                );
            }

            if (tabs.Count == 0)
                continue;

            groups.Add(
                new ShopCatalogGroup
                {
                    Id = aggregate.Category,
                    CodeName = aggregate.Category,
                    NpcCodeName = string.Empty,
                    Name = aggregate.Name,
                    Category = aggregate.Category,
                    Tabs = tabs.ToArray(),
                }
            );
        }

        return new ShopCatalogResponse { Available = true, Groups = groups.ToArray() };
    }

    private static NpcShopResponse BuildNpcShopResponse(string profile, RawCatalog catalog, string npcCodeName)
    {
        var group = catalog.Groups.FirstOrDefault(item =>
            string.Equals(item.NpcCodeName, npcCodeName, StringComparison.OrdinalIgnoreCase)
        );
        if (group == null)
            return new NpcShopResponse
            {
                Available = false,
                Error = $"NPC '{npcCodeName}' has no shop.",
                NpcCodeName = npcCodeName,
            };

        var tabs = new List<NpcShopTab>();
        foreach (var tab in group.Tabs.OrderBy(item => item.TabIndex))
        {
            var items = new List<ShopCatalogItem>();
            foreach (var item in tab.Items)
                items.Add(CreateCatalogItem(profile, item));
            if (items.Count == 0)
                continue;

            var name = ItemReferenceService.GetText(profile, tab.StrId);
            if (string.IsNullOrWhiteSpace(name))
                name = Prettify(tab.CodeName);
            if (string.IsNullOrWhiteSpace(name))
                name = "Goods";

            tabs.Add(
                new NpcShopTab
                {
                    TabIndex = tab.TabIndex,
                    Name = name.Trim(),
                    Items = items.ToArray(),
                }
            );
        }

        if (tabs.Count == 0)
            return new NpcShopResponse
            {
                Available = false,
                Error = $"NPC '{npcCodeName}' has no shop goods.",
                NpcCodeName = npcCodeName,
            };

        return new NpcShopResponse
        {
            Available = true,
            NpcCodeName = npcCodeName,
            Tabs = tabs.ToArray(),
        };
    }

    private static ShopCatalogItem CreateCatalogItem(string profile, RawGood item)
    {
        var iconFile = string.Empty;
        var name = item.ItemCodeName;
        var itemId = 0u;
        var maxStack = 1;
        var rarity = 0;
        var itemType = string.Empty;
        if (ItemReferenceService.TryGetItemByCodeName(profile, item.ItemCodeName, out var itemInfo))
        {
            name = itemInfo.Name;
            iconFile = itemInfo.IconFile;
            itemId = itemInfo.Id;
            maxStack = itemInfo.MaxStack;
            rarity = itemInfo.Rarity;
            itemType = itemInfo.ItemType;
        }

        return new ShopCatalogItem
        {
            PackageCodeName = item.PackageCodeName,
            ItemId = itemId,
            ItemCodeName = item.ItemCodeName,
            Name = string.IsNullOrWhiteSpace(name) ? item.PackageCodeName : name.Trim(),
            IconFile = iconFile,
            MaxStack = maxStack,
            Rarity = rarity,
            ItemType = itemType ?? string.Empty,
            SlotIndex = item.SlotIndex,
            Prices = item
                .Prices.OrderBy(price => price.PaymentType)
                .Select(price => new ShopCatalogPrice
                {
                    PaymentType = price.PaymentType,
                    Currency = GetCurrencyName(price.PaymentType),
                    Amount = price.Amount,
                })
                .ToArray(),
        };
    }

    public static string GetCurrencyIconFile(int paymentType)
    {
        return paymentType switch
        {
            1 => "item\\etc\\etc_gold.ddj",
            2 => "interface\\Mall\\Mall_silk_icon.ddj",
            8 => "item\\etc\\GUILD_CREST_USER.ddj",
            32 => "interface\\Guild\\gil_honor_medals.ddj",
            64 => "item\\etc\\sd_token_copper.ddj",
            128 => "item\\etc\\sd_token_steel.ddj",
            256 => "item\\etc\\sd_token_silver.ddj",
            512 => "item\\etc\\sd_token_gold.ddj",
            1024 => "item\\etc\\honor_medals.ddj",
            8192 => "item\\etc\\level_token_01.ddj",
            16384 => "item\\etc\\level_token_02.ddj",
            32768 => "item\\etc\\level_token_03.ddj",
            65536 => "item\\etc\\survival_arena_pt_coin.ddj",
            131072 => "item\\etc\\survival_arena_sl_coin.ddj",
            _ => null,
        };
    }

    private static string GetCurrencyName(int paymentType)
    {
        return paymentType switch
        {
            1 => "Gold",
            2 => "Silk",
            8 => "Guild Points",
            32 => "Honor Points",
            64 => "Copper Coin",
            128 => "Iron Coin",
            256 => "Silver Coin",
            512 => "Gold Coin",
            1024 => "Arena Coin",
            8192 => "Monk's Token",
            16384 => "Soldier's Token",
            32768 => "General's Token",
            65536 => "Survival Arena Coin",
            131072 => "Survival Arena Coin",
            _ => $"Currency {paymentType}",
        };
    }

    private static string GetCategoryName(string category)
    {
        return category switch
        {
            "potion" => "Potions",
            "stable" => "Stable keeper",
            "protector" => "Protector",
            "weapon" => "Weapon trader",
            "accessory" => "Accessory trader",
            _ => "Other NPCs",
        };
    }

    private static RawCatalog BuildCatalog(string profile, string mediaPath, string pk2Key)
    {
        using var fileSystem = new PackFileSystem(mediaPath, pk2Key);

        var groupRows = ReadRows(fileSystem, "RefShopGroup.txt");
        var shopRows = ReadRows(fileSystem, "RefShop.txt");
        var tabRows = ReadRows(fileSystem, "RefShopTab.txt");
        var mappingGroupRows = ReadRows(fileSystem, "RefMappingShopGroup.txt");
        var mappingTabRows = ReadRows(fileSystem, "RefMappingShopWithTab.txt");
        var scrapRows = ReadRows(fileSystem, "RefScrapOfPackageItem.txt");
        var goodsRows = ReadRows(fileSystem, "RefShopGoods.txt");
        var priceRows = ReadRows(fileSystem, "RefPricePolicyOfItem.txt");

        var groups = new List<RawGroup>();
        foreach (var row in groupRows)
        {
            if (!IsActiveRow(row))
                continue;
            var id = GetInt(row, 2);
            var codeName = GetString(row, 3);
            if (string.IsNullOrWhiteSpace(codeName))
                continue;
            if (
                codeName.StartsWith("GROUP_MALL", StringComparison.OrdinalIgnoreCase)
                || codeName.Contains("_MALL_", StringComparison.OrdinalIgnoreCase)
                || codeName.Contains("MALL_", StringComparison.OrdinalIgnoreCase)
            )
                continue;
            groups.Add(
                new RawGroup
                {
                    Id = id,
                    CodeName = codeName,
                    NpcCodeName = GetString(row, 4),
                }
            );
        }

        var shopsByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in shopRows)
        {
            if (!IsActiveRow(row))
                continue;
            var name = GetString(row, 3);
            if (!string.IsNullOrWhiteSpace(name))
                shopsByName[name] = name;
        }

        var tabsByName = new Dictionary<string, RawTab>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in tabRows)
        {
            if (!IsActiveRow(row))
                continue;
            var codeName = GetString(row, 3);
            if (string.IsNullOrWhiteSpace(codeName))
                continue;
            tabsByName[codeName] = new RawTab
            {
                CodeName = codeName,
                TabGroupCodeName = GetString(row, 4),
                StrId = GetString(row, 5),
            };
        }

        var shopsByGroup = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in mappingGroupRows)
        {
            if (!IsActiveRow(row))
                continue;
            var group = GetString(row, 2);
            var shop = GetString(row, 3);
            if (string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(shop) || !shopsByName.ContainsKey(shop))
                continue;
            if (!shopsByGroup.TryGetValue(group, out var list))
                shopsByGroup[group] = list = new List<string>();
            if (!list.Contains(shop, StringComparer.OrdinalIgnoreCase))
                list.Add(shop);
        }

        var tabGroupsByShop = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in mappingTabRows)
        {
            if (!IsActiveRow(row))
                continue;
            var shop = GetString(row, 2);
            var tabGroup = GetString(row, 3);
            if (string.IsNullOrWhiteSpace(shop) || string.IsNullOrWhiteSpace(tabGroup))
                continue;
            if (!tabGroupsByShop.TryGetValue(shop, out var list))
                tabGroupsByShop[shop] = list = new List<string>();
            if (!list.Contains(tabGroup, StringComparer.OrdinalIgnoreCase))
                list.Add(tabGroup);
        }

        var scraps = new Dictionary<string, RawScrap>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in scrapRows)
        {
            if (!IsActiveRow(row))
                continue;
            var package = GetString(row, 2);
            var item = GetString(row, 3);
            if (string.IsNullOrWhiteSpace(package) || string.IsNullOrWhiteSpace(item))
                continue;
            scraps[package] = new RawScrap
            {
                PackageCodeName = package,
                ItemCodeName = item,
                OptLevel = (byte)GetInt(row, 4),
            };
        }

        var pricesByPackage = new Dictionary<string, List<RawPrice>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in priceRows)
        {
            if (!IsActiveRow(row))
                continue;
            var package = GetString(row, 2);
            if (string.IsNullOrWhiteSpace(package) || !TryGetLong(row, 5, out var price) || price <= 0)
                continue;
            var paymentType = GetInt(row, 3);
            if (!pricesByPackage.TryGetValue(package, out var list))
                pricesByPackage[package] = list = new List<RawPrice>();
            if (list.All(item => item.PaymentType != paymentType))
                list.Add(new RawPrice { PaymentType = paymentType, Amount = price });
        }

        var goodsByTab = new Dictionary<string, List<RawGood>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in goodsRows)
        {
            if (!IsActiveRow(row))
                continue;
            var tabCode = GetString(row, 2);
            var package = GetString(row, 3);
            if (string.IsNullOrWhiteSpace(tabCode) || string.IsNullOrWhiteSpace(package))
                continue;
            if (!scraps.TryGetValue(package, out var scrap))
                continue;
            if (!goodsByTab.TryGetValue(tabCode, out var list))
                goodsByTab[tabCode] = list = new List<RawGood>();
            pricesByPackage.TryGetValue(package, out var prices);
            list.Add(
                new RawGood
                {
                    PackageCodeName = package,
                    ItemCodeName = scrap.ItemCodeName,
                    SlotIndex = GetInt(row, 4),
                    Prices = prices ?? new List<RawPrice>(),
                }
            );
        }

        var result = new RawCatalog();
        foreach (var group in groups)
        {
            if (!shopsByGroup.TryGetValue(group.CodeName, out var shops))
                continue;

            var rawTabs = new List<RawTab>();
            var seenTabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var shop in shops)
            {
                if (!tabGroupsByShop.TryGetValue(shop, out var tabGroups))
                    continue;
                var shopTabIndex = 0;
                foreach (var tabGroup in tabGroups)
                {
                    foreach (
                        var tab in tabsByName.Values.Where(item =>
                            item.TabGroupCodeName.Equals(tabGroup, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    {
                        var currentTabIndex = shopTabIndex++;
                        if (!seenTabs.Add(tab.CodeName))
                            continue;
                        if (!goodsByTab.TryGetValue(tab.CodeName, out var goods))
                            continue;

                        var rawTab = new RawTab
                        {
                            CodeName = tab.CodeName,
                            StrId = tab.StrId,
                            TabIndex = currentTabIndex,
                        };
                        foreach (
                            var good in goods
                                .OrderBy(item => item.SlotIndex)
                                .ThenBy(item => item.PackageCodeName, StringComparer.OrdinalIgnoreCase)
                        )
                        {
                            if (!seenPackages.Add(good.PackageCodeName))
                                continue;
                            rawTab.Items.Add(good);
                        }

                        if (rawTab.Items.Count > 0)
                            rawTabs.Add(rawTab);
                    }
                }
            }

            if (rawTabs.Count > 0)
                result.Groups.Add(
                    new RawGroup
                    {
                        Id = group.Id,
                        CodeName = group.CodeName,
                        NpcCodeName = group.NpcCodeName,
                        Tabs = rawTabs,
                    }
                );
        }

        return result;
    }

    private static string Categorize(string groupCodeName, string npcCodeName)
    {
        var value = $"{groupCodeName} {npcCodeName}".ToUpperInvariant();
        if (value.Contains("STABLE", StringComparison.Ordinal))
            return "stable";
        if (value.Contains("POTION", StringComparison.Ordinal))
            return "potion";
        if (value.Contains("PROTECTOR", StringComparison.Ordinal) || value.Contains("ARMOR", StringComparison.Ordinal))
            return "protector";
        if (value.Contains("ACCESSORY", StringComparison.Ordinal))
            return "accessory";
        if (value.Contains("SMITH", StringComparison.Ordinal) || value.Contains("WEAPON", StringComparison.Ordinal))
            return "weapon";
        return "other";
    }

    private static string Prettify(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var parts = value.Split(new[] { '_', ' ', '-', '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            if (part.Length == 0)
                continue;
            parts[index] = char.ToUpperInvariant(part[0]) + part.Substring(1).ToLowerInvariant();
        }
        return string.Join(" ", parts);
    }

    private static List<string[]> ReadRows(PackFileSystem fileSystem, string fileName)
    {
        var rows = new List<string[]>();
        if (!fileSystem.TryGetFile($"{ServerDep}\\{fileName}", out var file))
            return rows;

        var lines = ReadLines(file);
        var dataLines = lines
            .Select(line => line.Trim('\uFEFF', '\r', '\n'))
            .Where(line =>
                !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
            )
            .ToList();
        if (dataLines.Count == 0)
            return rows;

        if (
            !dataLines.Any(line => line.Contains('\t'))
            && dataLines.All(line => line.Trim().EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        )
        {
            foreach (var entry in dataLines)
            {
                var path = $"{ServerDep}\\{entry.Trim().Replace('/', '\\')}";
                if (!fileSystem.TryGetFile(path, out var subFile))
                    continue;
                foreach (var line in ReadLines(subFile))
                {
                    var trimmed = line.Trim('\uFEFF', '\r', '\n');
                    if (
                        string.IsNullOrWhiteSpace(trimmed)
                        || trimmed.TrimStart().StartsWith("//", StringComparison.Ordinal)
                    )
                        continue;
                    rows.Add(trimmed.Split('\t'));
                }
            }
            return rows;
        }

        foreach (var line in dataLines)
            rows.Add(line.Split('\t'));
        return rows;
    }

    private static List<string> ReadLines(IFile file)
    {
        var lines = new List<string>();
        using var stream = file.OpenRead().GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        while (!reader.EndOfStream)
            lines.Add(reader.ReadLine() ?? string.Empty);
        return lines;
    }

    private static bool IsActiveRow(string[] row)
    {
        if (row == null || row.Length == 0)
            return false;
        var serviceText = GetString(row, 0);
        if (!int.TryParse(serviceText, out var service))
            return true;
        return service != 0;
    }

    private static string GetString(string[] row, int index) =>
        index >= 0 && index < row.Length ? (row[index] ?? string.Empty).Trim() : string.Empty;

    private static int GetInt(string[] row, int index)
    {
        return int.TryParse(GetString(row, index), out var value) ? value : 0;
    }

    private static bool TryGetLong(string[] row, int index, out long value)
    {
        return long.TryParse(GetString(row, index), out value);
    }

    private sealed class CategoryAggregate
    {
        public string Category { get; set; }
        public string Name { get; set; }
        public HashSet<string> SeenPackages { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, CategoryTab> TabsByName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<CategoryTab> Tabs { get; } = new();
    }

    private sealed class CategoryTab
    {
        public string Name { get; set; }
        public List<RawGood> Items { get; } = new();
    }

    private sealed class CachedCatalog
    {
        public string Stamp { get; set; }
        public RawCatalog Catalog { get; set; }
    }

    private sealed class CachedCatalogResponse
    {
        public string Stamp { get; set; }
        public ShopCatalogResponse Response { get; set; }
    }

    private sealed class RawCatalog
    {
        public List<RawGroup> Groups { get; } = new();
    }

    private sealed class RawGroup
    {
        public int Id { get; set; }
        public string CodeName { get; set; }
        public string NpcCodeName { get; set; }
        public List<RawTab> Tabs { get; set; } = new();
    }

    private sealed class RawTab
    {
        public string CodeName { get; set; }
        public string TabGroupCodeName { get; set; }
        public string StrId { get; set; }
        public int TabIndex { get; set; }
        public List<RawGood> Items { get; } = new();
    }

    private sealed class RawScrap
    {
        public string PackageCodeName { get; set; }
        public string ItemCodeName { get; set; }
        public byte OptLevel { get; set; }
    }

    private sealed class RawPrice
    {
        public int PaymentType { get; set; }
        public long Amount { get; set; }
    }

    private sealed class RawGood
    {
        public string PackageCodeName { get; set; }
        public string ItemCodeName { get; set; }
        public int SlotIndex { get; set; }
        public List<RawPrice> Prices { get; set; } = new();
    }
}
