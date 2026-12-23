using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static LevelingConfigResponse GetLevelingConfig(string requestedProfile)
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
                return new LevelingConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new LevelingConfigResponse();

            var root = ReadProfileSettings(configPath);
            var levelingKey = FindProperty(root, "Leveling");
            if (levelingKey == null || root[levelingKey] is not JsonObject leveling)
                return new LevelingConfigResponse();

            return ReadLevelingConfig(leveling);
        }
    }

    public static LevelingConfigResponse SaveLevelingConfig(string requestedProfile, LevelingConfigResponse request)
    {
        if (request == null)
            throw new ArgumentException("Leveling settings are required.");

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
            var leveling = GetOrCreateObject(root, "Leveling", configPath);

            SetLevelingProperty(leveling, "AutoAllocateStatPoints", request.AutoAllocateStatPoints);
            SetLevelingProperty(leveling, "StrengthPercent", Math.Clamp(request.StrengthPercent, 0, 100));
            SetLevelingProperty(leveling, "IncludeEquipmentInStatAllocation", request.IncludeEquipmentInStatAllocation);
            SetLevelingProperty(leveling, "AllocateStatPointsWhenBotStopped", request.AllocateStatPointsWhenBotStopped);
            SetLevelingProperty(leveling, "AutoLearnMastery", request.AutoLearnMastery);
            SetLevelingProperty(leveling, "LearnMasteryWhenBotStopped", request.LearnMasteryWhenBotStopped);
            SetLevelingProperty(leveling, "LearnMasterySkillsWhenBotStopped", request.LearnMasterySkillsWhenBotStopped);
            SetProperty(leveling, "SelectedMasteryIds", CreateUIntArray(request.SelectedMasteryIds));
            SetLevelingProperty(leveling, "MasteryGap", Math.Clamp(request.MasteryGap, 0, 255));

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetLevelingConfig(existingProfile);
        }
    }

    private static LevelingConfigResponse ReadLevelingConfig(JsonObject leveling)
    {
        return new LevelingConfigResponse
        {
            AutoAllocateStatPoints = ReadBooleanProperty(leveling, "AutoAllocateStatPoints"),
            StrengthPercent = ReadDoubleProperty(leveling, "StrengthPercent", 100),
            IncludeEquipmentInStatAllocation = ReadBooleanProperty(leveling, "IncludeEquipmentInStatAllocation"),
            AllocateStatPointsWhenBotStopped = ReadBooleanProperty(leveling, "AllocateStatPointsWhenBotStopped"),
            AutoLearnMastery = ReadBooleanProperty(leveling, "AutoLearnMastery"),
            LearnMasteryWhenBotStopped = ReadBooleanProperty(leveling, "LearnMasteryWhenBotStopped"),
            LearnMasterySkillsWhenBotStopped = ReadBooleanProperty(leveling, "LearnMasterySkillsWhenBotStopped"),
            SelectedMasteryIds = ReadUIntArray(leveling, "SelectedMasteryIds"),
            MasteryGap = ReadIntProperty(leveling, "MasteryGap", 0),
        };
    }

    private static void SetLevelingProperty(JsonObject leveling, string name, bool value)
    {
        SetProperty(leveling, name, JsonValue.Create(value));
    }

    private static void SetLevelingProperty(JsonObject leveling, string name, int value)
    {
        SetProperty(leveling, name, JsonValue.Create(value));
    }

    private static void SetLevelingProperty(JsonObject leveling, string name, double value)
    {
        SetProperty(leveling, name, JsonValue.Create(value));
    }

    private static double ReadDoubleProperty(JsonObject value, string name, double defaultValue)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return defaultValue;

        if (value[property] is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<double>(out var doubleResult))
                return doubleResult;
            if (jsonValue.TryGetValue<float>(out var floatResult))
                return floatResult;
            if (jsonValue.TryGetValue<int>(out var intResult))
                return intResult;
        }

        return defaultValue;
    }

    private static void SetLevelingProperty(JsonObject leveling, string name, uint value)
    {
        SetProperty(leveling, name, JsonValue.Create(value));
    }
}
