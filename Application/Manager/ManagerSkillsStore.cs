using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static SkillsConfigResponse GetSkillsConfig(string requestedProfile)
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
                return new SkillsConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new SkillsConfigResponse();

            var root = ReadProfileSettings(configPath);
            var skillsKey = FindProperty(root, "Skills");
            if (skillsKey == null || root[skillsKey] is not JsonObject skills)
                return new SkillsConfigResponse();

            var config = new SkillsConfigResponse
            {
                ImbueSkillId = (uint)ReadIntProperty(skills, "ImbueSkillId", 0),
                TeleportSkillId = (uint)ReadIntProperty(skills, "TeleportSkillId", 0),
                ResurrectionSkillId = (uint)ReadIntProperty(skills, "ResurrectionSkillId", 0),
                BuffSkills = ReadUIntArray(skills, "BuffSkills"),
                UseSkillsInOrder = ReadBooleanProperty(skills, "UseSkillsInOrder"),
                UseDefaultAttack = ReadBooleanProperty(skills, "UseDefaultAttack", true),
                CastBuffsBetweenAttacks = ReadBooleanProperty(skills, "CastBuffsBetweenAttacks", true),
                CastBuffsDuringWalkBack = ReadBooleanProperty(skills, "CastBuffsDuringWalkBack"),
                CastBuffsInTowns = ReadBooleanProperty(skills, "CastBuffsInTowns"),
                UseTeleportSkill = ReadBooleanProperty(skills, "UseTeleportSkill"),
                WarlockMode = ReadBooleanProperty(skills, "WarlockMode"),
                DoNotAttack = ReadBooleanProperty(skills, "DoNotAttack"),
                AcceptResurrection = ReadBooleanProperty(skills, "AcceptResurrection", true),
                ResurrectPartyMembers = ReadBooleanProperty(skills, "ResurrectPartyMembers"),
                ResDelaySeconds = ReadNullableUShortProperty(skills, "ResDelaySeconds", 120),
                ResRadius = ReadNullableUShortProperty(skills, "ResRadius", 100),
                ShowAttacks = ReadBooleanProperty(skills, "ShowAttacks", true),
                ShowBuffs = ReadBooleanProperty(skills, "ShowBuffs", true),
                HideLowerLevelSkills = ReadBooleanProperty(skills, "HideLowerLevelSkills"),
            };

            var attackKey = FindProperty(skills, "AttackSkillsByRarity");
            if (attackKey != null && skills[attackKey] is JsonObject attackDictionary)
            {
                foreach (var entry in attackDictionary)
                {
                    if (!int.TryParse(entry.Key, out var rarity) || entry.Value is not JsonArray array)
                        continue;
                    config.AttackSkillsByRarity[rarity] = ReadUIntArray(array);
                }
            }
            for (var rarity = 0; rarity < 10; rarity++)
            {
                if (!config.AttackSkillsByRarity.ContainsKey(rarity))
                    config.AttackSkillsByRarity[rarity] = new List<uint>();
            }

            return config;
        }
    }

    public static SkillsConfigResponse SaveSkillsConfig(string requestedProfile, SkillsConfigResponse request)
    {
        if (request == null)
            throw new ArgumentException("Skills settings are required.");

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
            var skills = GetOrCreateObject(root, "Skills", configPath);
            var resDelay = request.ResDelaySeconds ?? 120;
            var resRadius = request.ResRadius ?? 100;

            SetProperty(skills, "ImbueSkillId", JsonValue.Create(request.ImbueSkillId));
            SetProperty(skills, "TeleportSkillId", JsonValue.Create(request.TeleportSkillId));
            SetProperty(skills, "ResurrectionSkillId", JsonValue.Create(request.ResurrectionSkillId));

            var attackDictionary = new JsonObject();
            foreach (var entry in request.AttackSkillsByRarity ?? new Dictionary<int, List<uint>>())
            {
                if (entry.Key < 0 || entry.Key > 255)
                    continue;
                attackDictionary[entry.Key.ToString()] = CreateUIntArray(entry.Value);
            }
            SetProperty(skills, "AttackSkillsByRarity", attackDictionary);
            SetProperty(skills, "BuffSkills", CreateUIntArray(request.BuffSkills));

            SetProperty(skills, "UseSkillsInOrder", JsonValue.Create(request.UseSkillsInOrder));
            SetProperty(skills, "UseDefaultAttack", JsonValue.Create(request.UseDefaultAttack));
            SetProperty(skills, "CastBuffsBetweenAttacks", JsonValue.Create(request.CastBuffsBetweenAttacks));
            SetProperty(skills, "CastBuffsDuringWalkBack", JsonValue.Create(request.CastBuffsDuringWalkBack));
            SetProperty(skills, "CastBuffsInTowns", JsonValue.Create(request.CastBuffsInTowns));
            SetProperty(skills, "UseTeleportSkill", JsonValue.Create(request.UseTeleportSkill));
            SetProperty(skills, "WarlockMode", JsonValue.Create(request.WarlockMode));
            SetProperty(skills, "DoNotAttack", JsonValue.Create(request.DoNotAttack));
            SetProperty(skills, "AcceptResurrection", JsonValue.Create(request.AcceptResurrection));
            SetProperty(skills, "ResurrectPartyMembers", JsonValue.Create(request.ResurrectPartyMembers));
            SetProperty(skills, "ResDelaySeconds", JsonValue.Create((int)resDelay));
            SetProperty(skills, "ResRadius", JsonValue.Create((int)resRadius));
            SetProperty(skills, "ShowAttacks", JsonValue.Create(request.ShowAttacks));
            SetProperty(skills, "ShowBuffs", JsonValue.Create(request.ShowBuffs));
            SetProperty(skills, "HideLowerLevelSkills", JsonValue.Create(request.HideLowerLevelSkills));

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetSkillsConfig(existingProfile);
        }
    }

    private static List<uint> ReadUIntArray(JsonObject value, string name)
    {
        var key = FindProperty(value, name);
        if (key == null || value[key] is not JsonArray array)
            return new List<uint>();
        return ReadUIntArray(array);
    }

    private static List<uint> ReadUIntArray(JsonArray array)
    {
        var result = new List<uint>();
        foreach (var node in array)
        {
            if (node is JsonValue jsonValue && jsonValue.TryGetValue<uint>(out var value))
            {
                if (!result.Contains(value))
                    result.Add(value);
            }
            else if (node is JsonValue numberValue && numberValue.TryGetValue<int>(out var intValue) && intValue >= 0)
            {
                var cast = (uint)intValue;
                if (!result.Contains(cast))
                    result.Add(cast);
            }
        }
        return result;
    }

    private static JsonArray CreateUIntArray(List<uint> values)
    {
        var array = new JsonArray();
        foreach (var value in values ?? new List<uint>())
        {
            if (value != 0 && !array.Any(node => node?.GetValue<uint>() == value))
                array.Add(value);
        }
        return array;
    }

    private static ushort? ReadNullableUShortProperty(JsonObject value, string name, ushort defaultValue)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return defaultValue;
        if (value[property] is JsonValue jsonValue && jsonValue.TryGetValue<int>(out var number))
            return (ushort)Math.Clamp(number, 0, ushort.MaxValue);
        return defaultValue;
    }
}
