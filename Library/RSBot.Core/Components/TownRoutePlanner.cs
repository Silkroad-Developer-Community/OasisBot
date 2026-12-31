using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RSBot.Core.Client;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Objects;

namespace RSBot.Core.Components;

/// <summary>
/// Builds a navlink town route for the configured shopping list, selling, storage and repairs.
/// </summary>
public static class TownRoutePlanner
{
    private const string ServerDep = "server_dep\\silkroad\\textdata";
    private static readonly object SyncRoot = new();
    private static Dictionary<string, List<Position>> _npcPositions = new(StringComparer.OrdinalIgnoreCase);
    private static bool _npcPositionsLoaded;

    private sealed class TownStop
    {
        public string NpcCode { get; init; }
        public Position Position { get; init; }
        public bool Buy { get; set; }
        public bool Repair { get; set; }
        public bool Store { get; set; }
        public bool Supply { get; set; }
    }

    /// <summary>
    /// Builds an in-memory script of navlink moves and NPC actions based on the current town
    /// configuration and inventory state.
    /// </summary>
    public static bool TryBuildRoute(out string[] commands, out string summary)
    {
        commands = Array.Empty<string>();
        summary = string.Empty;

        var player = Game.Player;
        var referenceManager = Game.ReferenceManager;
        if (player == null || referenceManager == null)
            return false;

        ShoppingManager.RefreshFromConfig();
        LoadNpcPositions();
        if (_npcPositions.Count == 0)
            return false;

        var stops = new Dictionary<string, TownStop>(StringComparer.OrdinalIgnoreCase);
        var sellersByPackage = BuildSellerMap(referenceManager);

        bool AddStop(string npcCode, Position position)
        {
            if (string.IsNullOrWhiteSpace(npcCode))
                return false;
            if (stops.ContainsKey(npcCode))
                return true;
            stops[npcCode] = new TownStop { NpcCode = npcCode, Position = position };
            return true;
        }

        bool TryEnsureStop(string npcCode, Position origin, out TownStop stop)
        {
            stop = null;
            if (string.IsNullOrWhiteSpace(npcCode))
                return false;
            if (stops.TryGetValue(npcCode, out stop))
                return true;
            if (!TryGetNearestNpcPosition(npcCode, origin, out var position))
                return false;
            AddStop(npcCode, position);
            return stops.TryGetValue(npcCode, out stop);
        }

        // Buying: only visit sellers for items in the shopping list that are still missing.
        if (ShoppingManager.Enabled)
        {
            foreach (var entry in ShoppingManager.ShoppingList ?? new Dictionary<RefShopGood, int>())
            {
                var good = entry.Key;
                var targetAmount = entry.Value;
                if (good == null || targetAmount <= 0 || string.IsNullOrWhiteSpace(good.RefPackageItemCodeName))
                    continue;

                var packageItem = referenceManager.GetRefPackageItem(good.RefPackageItemCodeName);
                if (packageItem == null || string.IsNullOrWhiteSpace(packageItem.RefItemCodeName))
                    continue;

                var heldAmount = player.Inventory.GetSumAmount(packageItem.RefItemCodeName);
                if (heldAmount >= targetAmount)
                    continue;

                if (
                    !sellersByPackage.TryGetValue(good.RefPackageItemCodeName, out var sellerCodes)
                    || sellerCodes.Count == 0
                )
                {
                    Log.Warn(
                        $"[TownRoute] No NPC sells '{good.RefPackageItemCodeName}' (needed {targetAmount - heldAmount} more)."
                    );
                    continue;
                }

                TownStop sellerStop = null;
                foreach (var candidateCode in sellerCodes)
                {
                    if (stops.TryGetValue(candidateCode, out sellerStop))
                        break;
                }

                if (sellerStop == null)
                {
                    string bestCode = null;
                    var bestPosition = default(Position);
                    var bestDistance = double.MaxValue;
                    foreach (var candidateCode in sellerCodes)
                    {
                        if (!TryGetNearestNpcPosition(candidateCode, player.Position, out var candidatePosition))
                            continue;
                        var distance = player.Position.DistanceTo(candidatePosition);
                        if (distance >= bestDistance)
                            continue;
                        bestDistance = distance;
                        bestCode = candidateCode;
                        bestPosition = candidatePosition;
                    }

                    if (bestCode != null && AddStop(bestCode, bestPosition))
                        stops.TryGetValue(bestCode, out sellerStop);
                }

                if (sellerStop != null)
                    sellerStop.Buy = true;
            }
        }

        if (
            ShoppingManager.Enabled
            && ShoppingManager.HasAvailableSupplyRewards(player.Level)
            && TryChooseNearestNpc(
                code => code.IndexOf("LEVEL_SUPPLIES_POTION", StringComparison.OrdinalIgnoreCase) >= 0,
                player.Position,
                out var supplyCode,
                out var supplyPosition
            )
        )
        {
            AddStop(supplyCode, supplyPosition);
            stops[supplyCode].Supply = true;
        }

        var sellFilter = ShoppingManager.SellFilter ?? new List<string>();
        var needsSell = false;
        if (ShoppingManager.Enabled && sellFilter.Count > 0)
        {
            needsSell = player
                .Inventory.GetNormalPartItems(item =>
                    item?.Record != null && sellFilter.Any(filter => filter == item.Record.CodeName)
                )
                .Any();
            if (
                !needsSell
                && player.HasActiveAbilityPet
                && ShoppingManager.SellPetItems
                && player.AbilityPet?.Inventory != null
            )
            {
                needsSell = player
                    .AbilityPet.Inventory.GetItems(item =>
                        item?.Record != null && sellFilter.Any(filter => filter == item.Record.CodeName)
                    )
                    .Any();
            }
        }

        if (needsSell)
        {
            var shopStop = stops.Values.FirstOrDefault(stop =>
                referenceManager.GetRefShopGroup(stop.NpcCode) != null
            );
            if (shopStop != null)
            {
                shopStop.Buy = true;
            }
            else if (
                TryChooseNearestNpc(
                    code => referenceManager.GetRefShopGroup(code) != null,
                    player.Position,
                    out var shopCode,
                    out var shopPosition
                )
            )
            {
                AddStop(shopCode, shopPosition);
                stops[shopCode].Buy = true;
            }
        }

        var storeFilter = ShoppingManager.StoreFilter ?? new List<string>();
        var needsStore = false;
        if (storeFilter.Count > 0)
        {
            var firstSlot = CharacterInventory.NORMAL_PART_MIN_SLOT;
            needsStore = player
                .Inventory.GetItems(item =>
                    item != null
                    && item.Slot >= firstSlot
                    && item.Record != null
                    && storeFilter.Any(filter => filter == item.Record.CodeName)
                )
                .Any();
            if (
                !needsStore
                && player.HasActiveAbilityPet
                && ShoppingManager.StorePetItems
                && player.AbilityPet?.Inventory != null
            )
            {
                needsStore = player
                    .AbilityPet.Inventory.GetItems(item =>
                        item?.Record != null && storeFilter.Any(filter => filter == item.Record.CodeName)
                    )
                    .Any();
            }
        }

        if (
            needsStore
            && TryChooseNearestNpc(
                code => code.IndexOf("WAREHOUSE", StringComparison.OrdinalIgnoreCase) >= 0,
                player.Position,
                out var storageCode,
                out var storagePosition
            )
        )
        {
            AddStop(storageCode, storagePosition);
            stops[storageCode].Store = true;
        }

        if (
            ShoppingManager.RepairGear
            && player.Inventory.GetEquippedPartItems().Any(item => item?.Record?.IsEquip == true)
            && TryChooseNearestNpc(
                code => code.IndexOf("SMITH", StringComparison.OrdinalIgnoreCase) >= 0,
                player.Position,
                out var smithCode,
                out var smithPosition
            )
        )
        {
            AddStop(smithCode, smithPosition);
            stops[smithCode].Repair = true;
        }

        if (stops.Count == 0)
            return false;

        var remaining = stops.Values.ToList();
        var routeCommands = new List<string>();
        var orderedLabels = new List<string>();
        var currentPosition = player.Position;

        while (remaining.Count > 0)
        {
            var next = remaining.OrderBy(stop => currentPosition.DistanceTo(stop.Position)).First();
            remaining.Remove(next);

            if (!NavigationManager.TryBuildRouteCommands(currentPosition, next.Position, out var legCommands))
            {
                Log.Warn($"[TownRoute] No navlink route to NPC '{next.NpcCode}'.");
                return false;
            }

            routeCommands.AddRange(legCommands);
            var actions = new List<string>();
            if (next.Repair)
            {
                routeCommands.Add($"repair {next.NpcCode}");
                actions.Add("repair");
            }
            if (next.Buy)
            {
                routeCommands.Add($"buy {next.NpcCode}");
                actions.Add("shop");
            }
            if (next.Store)
            {
                routeCommands.Add($"store {next.NpcCode}");
                actions.Add("store");
            }
            if (next.Supply)
            {
                routeCommands.Add($"supply {next.NpcCode}");
                actions.Add("supply");
            }
            orderedLabels.Add($"{next.NpcCode} ({string.Join("/", actions)})");
            currentPosition = next.Position;
        }

        commands = routeCommands.ToArray();
        summary = string.Join(" -> ", orderedLabels);
        return commands.Length > 0;
    }

    private static Dictionary<string, List<string>> BuildSellerMap(ReferenceManager referenceManager)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (referenceManager?.ShopGroups == null)
            return map;

        foreach (var group in referenceManager.ShopGroups.Values)
        {
            if (
                group == null
                || string.IsNullOrWhiteSpace(group.RefNpcCodeName)
                || group.RefNpcCodeName.Equals("xxx", StringComparison.OrdinalIgnoreCase)
            )
                continue;

            foreach (var good in referenceManager.GetRefShopGoods(group))
            {
                if (good == null || string.IsNullOrWhiteSpace(good.RefPackageItemCodeName))
                    continue;

                if (!map.TryGetValue(good.RefPackageItemCodeName, out var sellers))
                {
                    sellers = new List<string>();
                    map[good.RefPackageItemCodeName] = sellers;
                }

                if (!sellers.Any(code => code.Equals(group.RefNpcCodeName, StringComparison.OrdinalIgnoreCase)))
                    sellers.Add(group.RefNpcCodeName);
            }
        }

        return map;
    }

    private static bool TryChooseNearestNpc(
        Func<string, bool> predicate,
        Position origin,
        out string code,
        out Position position
    )
    {
        code = null;
        position = default;
        var bestDistance = double.MaxValue;
        foreach (var candidateCode in _npcPositions.Keys)
        {
            if (!predicate(candidateCode))
                continue;
            if (!TryGetNearestNpcPosition(candidateCode, origin, out var candidatePosition))
                continue;
            var distance = origin.DistanceTo(candidatePosition);
            if (distance >= bestDistance)
                continue;
            bestDistance = distance;
            code = candidateCode;
            position = candidatePosition;
        }
        return code != null;
    }

    private static bool TryGetNearestNpcPosition(string npcCode, Position origin, out Position position)
    {
        position = default;
        if (string.IsNullOrWhiteSpace(npcCode))
            return false;
        LoadNpcPositions();
        if (!_npcPositions.TryGetValue(npcCode.Trim(), out var positions) || positions.Count == 0)
            return false;

        var found = false;
        var bestDistance = double.MaxValue;
        foreach (var candidate in positions)
        {
            var distance = origin.DistanceTo(candidate);
            if (found && distance >= bestDistance)
                continue;
            found = true;
            bestDistance = distance;
            position = candidate;
        }
        return found;
    }

    private static void LoadNpcPositions()
    {
        if (_npcPositionsLoaded)
            return;

        lock (SyncRoot)
        {
            if (_npcPositionsLoaded)
                return;

            var positionsByCode = new Dictionary<string, List<Position>>(StringComparer.OrdinalIgnoreCase);
            var referenceManager = Game.ReferenceManager;
            var fileSystem = Game.MediaPk2;
            if (referenceManager == null || fileSystem == null)
                return;

            var codeById = new Dictionary<uint, string>();
            foreach (var entry in referenceManager.CharacterData)
            {
                var record = entry.Value;
                if (record == null || string.IsNullOrWhiteSpace(record.CodeName))
                    continue;
                codeById[entry.Key] = record.CodeName.Trim();
            }

            if (
                !fileSystem.TryGetFile($"{ServerDep}\\npcpos.txt", out var file)
                || file == null
            )
            {
                _npcPositionsLoaded = true;
                Log.Warn("[TownRoute] npcpos.txt was not found; NPC positions are unavailable.");
                return;
            }

            using (var stream = file.OpenRead().GetStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                while (!reader.EndOfStream)
                {
                    var line = reader.ReadLine();
                    if (
                        string.IsNullOrWhiteSpace(line)
                        || line.TrimStart().StartsWith("//", StringComparison.Ordinal)
                    )
                        continue;

                    var parts = line.Split('\t');
                    if (
                        parts.Length < 5
                        || !uint.TryParse(parts[0], out var characterId)
                        || !codeById.TryGetValue(characterId, out var code)
                        || !ushort.TryParse(parts[1], out var region)
                        || !float.TryParse(
                            parts[2],
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var x
                        )
                        || !float.TryParse(
                            parts[3],
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var z
                        )
                        || !float.TryParse(
                            parts[4],
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var y
                        )
                    )
                        continue;

                    if (!positionsByCode.TryGetValue(code, out var positions))
                    {
                        positions = new List<Position>();
                        positionsByCode[code] = positions;
                    }
                    positions.Add(new Position(new Region(region), x, y, z));
                }
            }

            _npcPositions = positionsByCode;
            _npcPositionsLoaded = true;
            Log.Debug($"[TownRoute] Loaded NPC positions for {positionsByCode.Count} code names.");
        }
    }
}
