using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static StatisticsConfigResponse GetStatisticsConfig(string requestedProfile)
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
                return new StatisticsConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new StatisticsConfigResponse();

            var root = ReadProfileSettings(configPath);
            var key = FindProperty(root, "Statistics");
            if (key == null || root[key] is not JsonObject statistics)
                return new StatisticsConfigResponse();

            return ReadStatisticsConfig(statistics);
        }
    }

    public static StatisticsConfigResponse SaveStatisticsConfig(
        string requestedProfile,
        StatisticsConfigResponse request
    )
    {
        if (request == null)
            throw new System.ArgumentException("Statistics settings are required.");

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
                throw new System.ArgumentException("No character is selected for this profile.");

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            var root = File.Exists(configPath) ? ReadProfileSettings(configPath) : new JsonObject();
            var statistics = GetOrCreateObject(root, "Statistics", configPath);

            SetProperty(statistics, "SPPerHour", JsonValue.Create(request.SPPerHour));
            SetProperty(statistics, "ItemsPerHour", JsonValue.Create(request.ItemsPerHour));
            SetProperty(statistics, "KillsPerHour", JsonValue.Create(request.KillsPerHour));
            SetProperty(statistics, "GoldPerHour", JsonValue.Create(request.GoldPerHour));
            SetProperty(statistics, "EXPPerHour", JsonValue.Create(request.EXPPerHour));
            SetProperty(statistics, "SPGained", JsonValue.Create(request.SPGained));
            SetProperty(statistics, "ItemsPicked", JsonValue.Create(request.ItemsPicked));
            SetProperty(statistics, "LevelUps", JsonValue.Create(request.LevelUps));
            SetProperty(statistics, "Kills", JsonValue.Create(request.Kills));
            SetProperty(statistics, "GoldGained", JsonValue.Create(request.GoldGained));
            SetProperty(statistics, "EXPGained", JsonValue.Create(request.EXPGained));
            SetProperty(statistics, "Deaths", JsonValue.Create(request.Deaths));
            SetProperty(statistics, "BottingTime", JsonValue.Create(request.BottingTime));

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetStatisticsConfig(existingProfile);
        }
    }

    private static StatisticsConfigResponse ReadStatisticsConfig(JsonObject statistics)
    {
        return new StatisticsConfigResponse
        {
            SPPerHour = ReadBooleanProperty(statistics, "SPPerHour", true),
            ItemsPerHour = ReadBooleanProperty(statistics, "ItemsPerHour", true),
            KillsPerHour = ReadBooleanProperty(statistics, "KillsPerHour", true),
            GoldPerHour = ReadBooleanProperty(statistics, "GoldPerHour", true),
            EXPPerHour = ReadBooleanProperty(statistics, "EXPPerHour", true),
            SPGained = ReadBooleanProperty(statistics, "SPGained", true),
            ItemsPicked = ReadBooleanProperty(statistics, "ItemsPicked", true),
            LevelUps = ReadBooleanProperty(statistics, "LevelUps", true),
            Kills = ReadBooleanProperty(statistics, "Kills", true),
            GoldGained = ReadBooleanProperty(statistics, "GoldGained", true),
            EXPGained = ReadBooleanProperty(statistics, "EXPGained", true),
            Deaths = ReadBooleanProperty(statistics, "Deaths", true),
            BottingTime = ReadBooleanProperty(statistics, "BottingTime", true),
        };
    }
}
