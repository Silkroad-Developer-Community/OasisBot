using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static ProtectionConfigResponse GetProtectionConfig(string requestedProfile)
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
                return new ProtectionConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new ProtectionConfigResponse();

            var root = ReadProfileSettings(configPath);
            var protectionKey = FindProperty(root, "Protection");
            if (protectionKey == null || root[protectionKey] is not JsonObject protection)
                return new ProtectionConfigResponse();

            return ReadProtectionConfig(protection);
        }
    }

    public static ProtectionConfigResponse SaveProtectionConfig(
        string requestedProfile,
        ProtectionConfigResponse request
    )
    {
        if (request == null)
            throw new ArgumentException("Protection settings are required.");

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
            var protection = GetOrCreateObject(root, "Protection", configPath);

            SetProtectionProperty(protection, "UseSpeedDrug", request.UseSpeedDrug);
            SetProtectionProperty(protection, "UseHpPotions", request.UseHpPotions);
            SetProtectionProperty(protection, "MinHpPotionPercent", request.MinHpPotionPercent);
            SetProtectionProperty(protection, "MinHpPotionsLeft", request.MinHpPotionsLeft);
            SetProtectionProperty(protection, "UseMpPotions", request.UseMpPotions);
            SetProtectionProperty(protection, "MinMpPotionPercent", request.MinMpPotionPercent);
            SetProtectionProperty(protection, "MinMpPotionsLeft", request.MinMpPotionsLeft);
            SetProtectionProperty(protection, "ChinesePotionCooldownMs", Math.Max(0, request.ChinesePotionCooldownMs));
            SetProtectionProperty(
                protection,
                "ChinesePercentPotionCooldownMs",
                Math.Max(0, request.ChinesePercentPotionCooldownMs)
            );
            SetProtectionProperty(protection, "EuropeanPotionCooldownMs", Math.Max(0, request.EuropeanPotionCooldownMs));
            SetProtectionProperty(
                protection,
                "EuropeanPercentPotionCooldownMs",
                Math.Max(0, request.EuropeanPercentPotionCooldownMs)
            );
            SetProtectionProperty(protection, "UseVigorHp", request.UseVigorHp);
            SetProtectionProperty(protection, "MinPlayerHpVigorPercent", request.MinPlayerHpVigorPercent);
            SetProtectionProperty(protection, "UseVigorMp", request.UseVigorMp);
            SetProtectionProperty(protection, "MinPlayerMpVigorPercent", request.MinPlayerMpVigorPercent);
            SetProtectionProperty(protection, "UseUniversalPills", request.UseUniversalPills);
            SetProtectionProperty(protection, "UseAbnormalStatePotion", request.UseAbnormalStatePotion);
            SetProtectionProperty(protection, "UniversalPillCooldownMs", Math.Max(0, request.UniversalPillCooldownMs));
            SetProtectionProperty(protection, "PurificationPillCooldownMs", Math.Max(0, request.PurificationPillCooldownMs));
            SetProtectionProperty(protection, "UseSkillHp", request.UseSkillHp);
            SetProtectionProperty(protection, "MinSkillHpPercent", request.MinSkillHpPercent);
            SetProtectionProperty(protection, "HpSkillId", request.HpSkillId);
            SetProtectionProperty(protection, "UseSkillMp", request.UseSkillMp);
            SetProtectionProperty(protection, "MinSkillMpPercent", request.MinSkillMpPercent);
            SetProtectionProperty(protection, "MpSkillId", request.MpSkillId);
            SetProtectionProperty(protection, "UseBadStatusSkill", request.UseBadStatusSkill);
            SetProtectionProperty(protection, "BadStatusSkillId", request.BadStatusSkillId);
            SetProtectionProperty(protection, "UsePetHp", request.UsePetHp);
            SetProtectionProperty(protection, "MinPetHpPercent", request.MinPetHpPercent);
            SetProtectionProperty(protection, "UsePetHgp", request.UsePetHgp);
            SetProtectionProperty(protection, "MinPetHgpPercent", request.MinPetHgpPercent);
            SetProtectionProperty(protection, "AutoSummonAttackPet", request.AutoSummonAttackPet);
            SetProtectionProperty(protection, "AutoReviveAttackPet", request.AutoReviveAttackPet);
            SetProtectionProperty(protection, "ReturnOnFullPetInventory", request.ReturnOnFullPetInventory);
            SetProtectionProperty(protection, "CheckDead", request.CheckDead);
            SetProtectionProperty(protection, "DeadTimeoutSeconds", request.DeadTimeoutSeconds);
            SetProtectionProperty(protection, "CheckDurability", request.CheckDurability);
            SetProtectionProperty(protection, "CheckInventoryFull", request.CheckInventoryFull);
            SetProtectionProperty(protection, "CheckNoArrows", request.CheckNoArrows);
            SetProtectionProperty(protection, "CheckNoHpPotions", request.CheckNoHpPotions);
            SetProtectionProperty(protection, "CheckNoMpPotions", request.CheckNoMpPotions);
            SetProtectionProperty(protection, "CheckLevelUp", request.CheckLevelUp);
            SetProtectionProperty(protection, "StopBotOnReturnToTown", request.StopBotOnReturnToTown);
            SetProtectionProperty(protection, "CheckShardFatigue", request.CheckShardFatigue);
            SetProtectionProperty(protection, "ShardFatigueMinToDc", request.ShardFatigueMinToDc);

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetProtectionConfig(existingProfile);
        }
    }

    private static ProtectionConfigResponse ReadProtectionConfig(JsonObject protection)
    {
        return new ProtectionConfigResponse
        {
            UseSpeedDrug = ReadBooleanProperty(protection, "UseSpeedDrug", true),
            UseHpPotions = ReadBooleanProperty(protection, "UseHpPotions", true),
            MinHpPotionPercent = ReadIntProperty(protection, "MinHpPotionPercent", 75),
            MinHpPotionsLeft = ReadIntProperty(protection, "MinHpPotionsLeft", 15),
            UseMpPotions = ReadBooleanProperty(protection, "UseMpPotions", true),
            MinMpPotionPercent = ReadIntProperty(protection, "MinMpPotionPercent", 75),
            MinMpPotionsLeft = ReadIntProperty(protection, "MinMpPotionsLeft", 15),
            ChinesePotionCooldownMs = Math.Max(0, ReadIntProperty(protection, "ChinesePotionCooldownMs", 1100)),
            ChinesePercentPotionCooldownMs = Math.Max(
                0,
                ReadIntProperty(protection, "ChinesePercentPotionCooldownMs", 4100)
            ),
            EuropeanPotionCooldownMs = Math.Max(0, ReadIntProperty(protection, "EuropeanPotionCooldownMs", 15100)),
            EuropeanPercentPotionCooldownMs = Math.Max(
                0,
                ReadIntProperty(protection, "EuropeanPercentPotionCooldownMs", 4100)
            ),
            UseVigorHp = ReadBooleanProperty(protection, "UseVigorHp"),
            MinPlayerHpVigorPercent = ReadIntProperty(protection, "MinPlayerHpVigorPercent", 50),
            UseVigorMp = ReadBooleanProperty(protection, "UseVigorMp"),
            MinPlayerMpVigorPercent = ReadIntProperty(protection, "MinPlayerMpVigorPercent", 50),
            UseUniversalPills = ReadBooleanProperty(protection, "UseUniversalPills", true),
            UseAbnormalStatePotion = ReadBooleanProperty(protection, "UseAbnormalStatePotion", true),
            UniversalPillCooldownMs = Math.Max(0, ReadIntProperty(protection, "UniversalPillCooldownMs", 1100)),
            PurificationPillCooldownMs = Math.Max(
                0,
                ReadIntProperty(protection, "PurificationPillCooldownMs", 20100)
            ),
            UseSkillHp = ReadBooleanProperty(protection, "UseSkillHp"),
            MinSkillHpPercent = ReadIntProperty(protection, "MinSkillHpPercent", 50),
            HpSkillId = (uint)ReadIntProperty(protection, "HpSkillId", 0),
            UseSkillMp = ReadBooleanProperty(protection, "UseSkillMp"),
            MinSkillMpPercent = ReadIntProperty(protection, "MinSkillMpPercent", 50),
            MpSkillId = (uint)ReadIntProperty(protection, "MpSkillId", 0),
            UseBadStatusSkill = ReadBooleanProperty(protection, "UseBadStatusSkill"),
            BadStatusSkillId = (uint)ReadIntProperty(protection, "BadStatusSkillId", 0),
            UsePetHp = ReadBooleanProperty(protection, "UsePetHp"),
            MinPetHpPercent = ReadIntProperty(protection, "MinPetHpPercent", 80),
            UsePetHgp = ReadBooleanProperty(protection, "UsePetHgp"),
            MinPetHgpPercent = ReadIntProperty(protection, "MinPetHgpPercent", 90),
            AutoSummonAttackPet = ReadBooleanProperty(protection, "AutoSummonAttackPet"),
            AutoReviveAttackPet = ReadBooleanProperty(protection, "AutoReviveAttackPet"),
            ReturnOnFullPetInventory = ReadBooleanProperty(protection, "ReturnOnFullPetInventory"),
            CheckDead = ReadBooleanProperty(protection, "CheckDead"),
            DeadTimeoutSeconds = ReadIntProperty(protection, "DeadTimeoutSeconds", 30),
            CheckDurability = ReadBooleanProperty(protection, "CheckDurability"),
            CheckInventoryFull = ReadBooleanProperty(protection, "CheckInventoryFull"),
            CheckNoArrows = ReadBooleanProperty(protection, "CheckNoArrows"),
            CheckNoHpPotions = ReadBooleanProperty(protection, "CheckNoHpPotions"),
            CheckNoMpPotions = ReadBooleanProperty(protection, "CheckNoMpPotions"),
            CheckLevelUp = ReadBooleanProperty(protection, "CheckLevelUp"),
            StopBotOnReturnToTown = ReadBooleanProperty(protection, "StopBotOnReturnToTown"),
            CheckShardFatigue = ReadBooleanProperty(protection, "CheckShardFatigue"),
            ShardFatigueMinToDc = ReadIntProperty(protection, "ShardFatigueMinToDc", 15),
        };
    }

    private static void SetProtectionProperty(JsonObject protection, string name, bool value)
    {
        SetProperty(protection, name, JsonValue.Create(value));
    }

    private static void SetProtectionProperty(JsonObject protection, string name, int value)
    {
        SetProperty(protection, name, JsonValue.Create(value));
    }

    private static void SetProtectionProperty(JsonObject protection, string name, uint value)
    {
        SetProperty(protection, name, JsonValue.Create(value));
    }
}
