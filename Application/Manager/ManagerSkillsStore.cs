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
            var (_, _, _, configPath) = ResolveProfileConfigPath(profile, false);
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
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
                CastBuffsInBerserk = ReadBooleanProperty(skills, "CastBuffsInBerserk", true),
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

            var groupsKey = FindProperty(skills, "AttackSkillGroups");
            if (groupsKey != null && skills[groupsKey] is JsonArray groupsArray)
            {
                foreach (var node in groupsArray)
                {
                    if (node is not JsonObject groupObject)
                        continue;

                    var name = ReadStringProperty(groupObject, "Name")?.Trim() ?? string.Empty;
                    var codes = ReadStringArray(groupObject, "MonsterCodes").ToList();
                    var skillIds = ReadUIntArray(groupObject, "SkillIds");
                    if (string.IsNullOrWhiteSpace(name) && codes.Count == 0 && skillIds.Count == 0)
                        continue;

                    config.AttackSkillGroups.Add(
                        new AttackSkillGroupResponse
                        {
                            Id = ReadStringProperty(groupObject, "Id")?.Trim() ?? string.Empty,
                            Name = name,
                            MonsterCodes = codes,
                            SkillIds = skillIds,
                        }
                    );
                }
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
            var (existingProfile, _, _, configPath) = ResolveProfileConfigPath(profile, true);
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
            var groupsArray = new JsonArray();
            var seenGroupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in request.AttackSkillGroups ?? new List<AttackSkillGroupResponse>())
            {
                if (group == null)
                    continue;

                var name = (group.Name ?? string.Empty).Trim();
                if (name.Length > 128)
                    throw new ArgumentException("Attack skill group names must be 128 characters or fewer.");
                if (string.IsNullOrWhiteSpace(name))
                    name = "Monster group";

                var id = (group.Id ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(id) || !seenGroupIds.Add(id))
                {
                    id = Guid.NewGuid().ToString("N");
                    seenGroupIds.Add(id);
                }

                var groupObject = new JsonObject
                {
                    ["Id"] = id,
                    ["Name"] = name,
                    ["MonsterCodes"] = CreateMonsterCodeArray(
                        (group.MonsterCodes ?? new List<string>()).ToArray(),
                        "Attack skill group monster codes"
                    ),
                    ["SkillIds"] = CreateUIntArray(group.SkillIds),
                };
                groupsArray.Add(groupObject);
            }
            SetProperty(skills, "AttackSkillGroups", groupsArray);
            SetProperty(skills, "BuffSkills", CreateUIntArray(request.BuffSkills));

            SetProperty(skills, "UseSkillsInOrder", JsonValue.Create(request.UseSkillsInOrder));
            SetProperty(skills, "UseDefaultAttack", JsonValue.Create(request.UseDefaultAttack));
            SetProperty(skills, "CastBuffsBetweenAttacks", JsonValue.Create(request.CastBuffsBetweenAttacks));
            SetProperty(skills, "CastBuffsInBerserk", JsonValue.Create(request.CastBuffsInBerserk));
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
