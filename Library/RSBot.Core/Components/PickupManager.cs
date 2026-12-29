using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.PlayerConfigProfile;

namespace RSBot.Core.Components;

public class PickupManager
{
    private const uint AbilityPetPickupOn = 0x80;
    private const uint AbilityPetPickupAll = 0x40;
    private const uint AbilityPetLegacyFilterMask = 0x07;
    private const int AbilityPetSettingsRetryMs = 2000;

    private static readonly object _abilityPetSettingsLock = new();
    private static long _nextAbilityPetSettingsAttemptAt;

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="PickupManager" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool RunningPlayerPickup { get; private set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="PickupManager" /> is running for AbilityPet.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool RunningAbilityPetPickup { get; private set; }

    /// <summary>
    ///     Gets or sets the pickup items.
    /// </summary>
    /// <value>
    ///     The pickup items.
    /// </value>
    public static List<(string CodeName, bool PickOnlyChar)> PickupFilter { get; } = new();

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup gold].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup gold]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupGold => PlayerConfig.Profile.Pickup.PickupGold;

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup rare items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup rare items]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupRareItems => PlayerConfig.Profile.Pickup.PickupRareItems;

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup rare items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup rare items]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupBlueItems => PlayerConfig.Profile.Pickup.PickupBlueItems;

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup quest items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup quest items]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupQuestItems => PlayerConfig.Profile.Pickup.PickupQuestItems;

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup clean equips].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup clean equips]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupAnyEquips => PlayerConfig.Profile.Pickup.PickupAnyEquips;

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup everything].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup everything]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupEverything => PlayerConfig.Profile.Pickup.PickupEverything;

    /// <summary>
    ///     Gets or sets a value indicating whether [use ability pet].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [use ability pet]; otherwise, <c>false</c>.
    /// </value>
    public static bool UseAbilityPet => PlayerConfig.Profile.Pickup.UseAbilityPet;

    /// <summary>
    ///     Gets or sets a value indicating whether [just pick my items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [use ability pet]; otherwise, <c>false</c>.
    /// </value>
    public static bool JustPickMyItems => PlayerConfig.Profile.Pickup.JustPickMyItems;

    /// <summary>
    ///     Runs the specified center position.
    /// </summary>
    /// <param name="playerPosition">The player position.</param>
    /// <param name="centerPosition">The center position.</param>
    /// <param name="radius">The radius.</param>
    public static void RunPlayer(Position playerPosition, Position centerPosition, int radius = 50)
    {
        if (RunningPlayerPickup)
            return;

        RunningPlayerPickup = true;
        try
        {
            var flag = UseAbilityPet && Game.Player.HasActiveAbilityPet;
            if (
                !SpawnManager.TryGetEntities<SpawnedItem>(
                    i => Condition(i, centerPosition, radius, flag, flag),
                    out var entities
                )
            )
            {
                RunningPlayerPickup = false;
                return;
            }

            foreach (
                var item in entities.OrderBy(item =>
                    item.Movement.Source.DistanceTo(playerPosition) /*.Take(5)*/
                )
            )
            {
                if (!RunningPlayerPickup)
                    return;

                while (Game.Player.InAction)
                    Thread.Sleep(50);

                if (item.Record.IsSpecialtyGoodBox && Game.Player.Job2SpecialtyBag.Full)
                    continue;

                //Make sure the player is at the item's location
                //Game.Player.MoveTo(item.Movement.Source);
                item.Pickup();
            }
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
        finally
        {
            RunningPlayerPickup = false;
        }
    }

    public static void UpdateAbilityPetSettings()
    {
        if (!Game.Ready || Game.Player == null)
            return;

        var pet = Game.Player.AbilityPet;
        if (pet == null)
            return;

        var current = (uint)pet.Settings;
        // Vietnam 188 only has the low three target filters; other clients may have the
        // extended pickup UI (auto-transfer, exclusions and extra filter bits).
        // Keep the pet pickup option enabled so manual pickup commands are accepted, but
        // clear every client filter and grab-all bit. A hook drops the client's own auto
        // pickup requests so only Condition()-approved items are picked.
        var desired =
            Game.ClientType != GameClientType.Vietnam
                ? 0u
                : current & ~(AbilityPetLegacyFilterMask | AbilityPetPickupAll);
        var inventoryFull = pet.Inventory == null || pet.Inventory.Full;
        if (UseAbilityPet && !inventoryFull)
            desired |= AbilityPetPickupOn;
        else
            desired &= ~AbilityPetPickupOn;

        if (current == desired)
        {
            lock (_abilityPetSettingsLock)
                _nextAbilityPetSettingsAttemptAt = 0;
            return;
        }

        var now = Environment.TickCount64;
        lock (_abilityPetSettingsLock)
        {
            if (now < _nextAbilityPetSettingsAttemptAt)
                return;

            _nextAbilityPetSettingsAttemptAt = now + AbilityPetSettingsRetryMs;
        }

        if (pet.SetSettings(desired, out var error))
        {
            pet.Settings = unchecked((int)desired);
            Log.Debug($"[Pet] Updated ability pet grab settings to 0x{desired:X2}.");
        }
        else
        {
            Log.Debug($"[Pet] Failed to update ability pet grab settings: {error}");
        }
    }

    public static async void RunAbilityPet(Position centerPosition, int radius = 50)
    {
        if (RunningAbilityPetPickup)
            return;

        RunningAbilityPetPickup = true;

        try
        {
            UpdateAbilityPetSettings();

            var pet = Game.Player?.AbilityPet;
            if (pet == null || pet.Inventory == null || pet.Inventory.Full)
            {
                RunningAbilityPetPickup = false;
                return;
            }

            if (
                !SpawnManager.TryGetEntities<SpawnedItem>(
                    i => Condition(i, centerPosition, radius, true),
                    out var entities
                )
            )
            {
                RunningAbilityPetPickup = false;
                return;
            }

            foreach (
                var item in entities.OrderBy(item => item.Movement.Source.DistanceTo(pet.Position))
            )
            {
                if (!RunningAbilityPetPickup)
                    return;

                if (item.Record.IsSpecialtyGoodBox && Game.Player.Job2SpecialtyBag.Full)
                    continue;

                await pet.PickupAsync(item.UniqueId);
                await Task.Yield();
            }
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
        finally
        {
            RunningAbilityPetPickup = false;
        }
    }

    private static bool Condition(
        SpawnedItem e,
        Position centerPosition,
        int radius,
        bool applyPickOnlyChar = false,
        bool pickOnlyChar = false
    )
    {
        var playerJid = Game.Player.JID;

        if (JustPickMyItems && !IsPlayerOrPartyMemberJid(e.OwnerJID))
            return false;

        // Check if Item is within the training area + tolerance
        const int tolerance = 15;
        if (e.Movement.Source.DistanceTo(centerPosition) > radius + tolerance)
            return false;

        if (applyPickOnlyChar && e.IsBehindObstacle)
            return false;

        bool isItemAutoShareParty = Game.Party.IsInParty && Game.Party.Settings.GetPartyType() is 2 or 3 or 6 or 7;

        if (isItemAutoShareParty && PickupGold && e.Record.IsGold)
        {
            if (!(applyPickOnlyChar && pickOnlyChar))
                return true;
        }

        if (e.HasOwner && e.OwnerJID != playerJid)
        {
            if (!isItemAutoShareParty)
                return false;

            if (e.Record.IsQuest && Game.Party.Members.Any(m => m.MemberId == e.OwnerJID))
                return false;
        }

        if (PickupGold && e.Record.IsGold && !(applyPickOnlyChar && pickOnlyChar))
            return true;

        if (
            (PickupRareItems && (byte)e.Rarity >= 2)
            || (PickupBlueItems && (byte)e.Rarity >= 1)
            || (PickupAnyEquips && e.Record.IsEquip)
            || (PickupQuestItems && IsQuestCollectible(e))
            || PickupEverything
        )
            return true;

        return applyPickOnlyChar
            ? PickupFilter.Any(p => p.CodeName == e.Record.CodeName && p.PickOnlyChar == pickOnlyChar)
            : PickupFilter.Any(p => p.CodeName == e.Record.CodeName);
    }

    public static bool IsPickupAllowed(uint itemUniqueId)
    {
        if (!SpawnManager.TryGetEntity<SpawnedItem>(itemUniqueId, out var item) || item == null)
            return false;

        return Condition(item, item.Position, 1000, true, false);
    }

    private static bool IsQuestCollectible(SpawnedItem item)
    {
        if (item.Record.IsQuest)
            return true;

        var activeQuests = Game.Player?.QuestLog?.ActiveQuests;
        if (activeQuests == null || activeQuests.Count == 0)
            return false;

        var itemName = item.Record.GetRealName();
        if (string.IsNullOrWhiteSpace(itemName))
            return false;

        var pluralName = itemName + "s";
        foreach (var quest in activeQuests.Values)
        {
            if (quest.Objectives == null)
                continue;

            foreach (var objective in quest.Objectives)
            {
                if (!objective.InProgress || string.IsNullOrWhiteSpace(objective.NameStrId))
                    continue;

                var objectiveName = Game.ReferenceManager.GetTranslation(objective.NameStrId);
                if (string.IsNullOrWhiteSpace(objectiveName))
                    continue;

                if (
                    objectiveName.IndexOf(itemName, StringComparison.OrdinalIgnoreCase) >= 0
                    || objectiveName.IndexOf(pluralName, StringComparison.OrdinalIgnoreCase) >= 0
                )
                    return true;
            }
        }

        return false;
    }

    private static bool IsPlayerOrPartyMemberJid(uint jid)
    {
        if (jid == 0)
            return false;
        if (jid == Game.Player.JID)
            return true;
        return Game.Party.IsInParty && Game.Party.Members != null
            && Game.Party.Members.Any(member => member.MemberId == jid);
    }

    public static void AddFilter(string codeName, bool pickOnlyChar = false)
    {
        PickupFilter.RemoveAll(p => p.CodeName == codeName);
        PickupFilter.Add((codeName, pickOnlyChar));

        SaveFilter();
    }

    public static void RemoveFilter(string codeName)
    {
        PickupFilter.RemoveAll(p => p.CodeName == codeName);
        SaveFilter();
    }

    public static void LoadFilter()
    {
        PickupFilter.Clear();
        var config = PlayerConfig.Profile.Shopping.PickupList;
        if (config == null)
            return;

        foreach (var item in config)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.CodeName))
                continue;

            var codeName = item.CodeName.Trim();
            if (PickupFilter.Any(p => p.CodeName == codeName))
                continue;

            PickupFilter.Add((codeName, item.PickOnlyChar));
        }
    }

    public static void SaveFilter()
    {
        PlayerConfig.Profile.Shopping.PickupList = PickupFilter
            .Select(p => new ShoppingPickupEntry { CodeName = p.CodeName, PickOnlyChar = p.PickOnlyChar })
            .ToList();
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public static void Stop()
    {
        RunningPlayerPickup = false;
        RunningAbilityPetPickup = false;
        lock (_abilityPetSettingsLock)
            _nextAbilityPetSettingsAttemptAt = 0;
    }
}
