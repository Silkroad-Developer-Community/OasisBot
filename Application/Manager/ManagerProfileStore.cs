using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RSBot.Core.Client;
using RSBot.Core.Objects;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    private static readonly object SyncRoot = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string[] ListProfiles()
    {
        lock (SyncRoot)
        {
            return ReadCatalog()
                .Clients.SelectMany(client => client.Profiles)
                .Where(profile => !string.IsNullOrWhiteSpace(profile))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(profile => profile, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public static string ResolveExistingProfile(string profile)
    {
        profile = ValidateProfileName(profile);
        lock (SyncRoot)
        {
            return ResolveCatalogProfile(profile);
        }
    }

    public static string GetProfileDirectoryPath(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (_, profileDirectory) = ResolveProfileDirectory(profile);
            return profileDirectory;
        }
    }

    public static string GetSelectedCharacter(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (_, _, character, _) = ResolveProfileConfigPath(profile, false);
            return character ?? string.Empty;
        }
    }

    public static ClientResponse[] ListClients()
    {
        lock (SyncRoot)
        {
            return ReadCatalog()
                .Clients.OrderBy(client => client.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToClientResponse)
                .ToArray();
        }
    }

    public static ClientResponse CreateClient(ClientRequest request)
    {
        if (request == null)
            throw new ArgumentException("Client details are required.");

        var name = ValidateClientName(request.Name);
        var (installPath, executable) = NormalizeClientPath(name, request.InstallPath, request.Executable);
        var clientType = ValidateOptionalText(request.ClientType, "Client type", 64);
        if (string.IsNullOrWhiteSpace(clientType))
            clientType = "Vietnam";
        var language = ValidateClientLanguage(request.Language);

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            if (catalog.Clients.Any(client => string.Equals(client.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Client '{name}' already exists.");
            if (
                catalog.Clients.Any(client =>
                    string.Equals(client.InstallPath, installPath, StringComparison.OrdinalIgnoreCase)
                )
            )
                throw new InvalidOperationException($"A client with install path '{installPath}' already exists.");

            var client = new ClientEntry
            {
                Name = name,
                InstallPath = installPath,
                Executable = executable,
                ClientType = clientType,
                Language = language,
                NavMeshEnabled = request.NavMeshEnabled ?? false,
                Profiles = new List<string>(),
            };
            catalog.Clients.Add(client);
            WriteCatalog(catalog);
            return ToClientResponse(client);
        }
    }

    public static ClientResponse UpdateClient(string name, ClientRequest request)
    {
        name = ValidateClientName(name);
        if (request == null)
            throw new ArgumentException("Client details are required.");

        var newName = string.IsNullOrWhiteSpace(request.Name) ? name : ValidateClientName(request.Name);
        var clientType = ValidateOptionalText(request.ClientType, "Client type", 64);
        var language = request.Language == null ? null : ValidateClientLanguage(request.Language);

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var client = catalog.Clients.FirstOrDefault(existing =>
                string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
            ) ?? throw new KeyNotFoundException($"Client '{name}' was not found.");

            if (
                !string.Equals(client.Name, newName, StringComparison.Ordinal)
                && catalog.Clients.Any(other =>
                    !ReferenceEquals(other, client)
                    && string.Equals(other.Name, newName, StringComparison.OrdinalIgnoreCase)
                )
            )
                throw new InvalidOperationException($"Client '{newName}' already exists.");

            var executableInput = string.IsNullOrWhiteSpace(request.Executable)
                ? client.Executable
                : request.Executable;
            var (installPath, executable) = NormalizeClientPath(newName, request.InstallPath, executableInput);

            if (
                catalog.Clients.Any(other =>
                    !ReferenceEquals(other, client)
                    && string.Equals(other.InstallPath, installPath, StringComparison.OrdinalIgnoreCase)
                )
            )
                throw new InvalidOperationException($"A client with install path '{installPath}' already exists.");

            var oldDirectoryName = GetClientDirectoryName(client.Name);
            var newDirectoryName = GetClientDirectoryName(newName);

            if (!oldDirectoryName.Equals(newDirectoryName, StringComparison.OrdinalIgnoreCase))
                MoveClientDataDirectory(oldDirectoryName, newDirectoryName);

            client.Name = newName;
            client.InstallPath = installPath;
            client.Executable = executable;
            if (!string.IsNullOrWhiteSpace(clientType))
                client.ClientType = clientType;
            if (language != null)
                client.Language = language;
            if (request.NavMeshEnabled.HasValue)
                client.NavMeshEnabled = request.NavMeshEnabled.Value;
            WriteCatalog(catalog);
            return ToClientResponse(client);
        }
    }

    public static string[] GetClientProfiles(string name)
    {
        name = ValidateClientName(name);
        lock (SyncRoot)
        {
            var client = ReadCatalog()
                .Clients.FirstOrDefault(existing =>
                    string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
                )
                ?? throw new KeyNotFoundException($"Client '{name}' was not found.");
            return client.Profiles.ToArray();
        }
    }

    public static bool IsNavMeshEnabledForProfile(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (client, existingProfile) = FindProfile(ReadCatalog(), profile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");
            return client.NavMeshEnabled;
        }
    }

    public static string GetClientInstallPath(string name)
    {
        name = ValidateClientName(name);
        lock (SyncRoot)
        {
            var client = ReadCatalog()
                .Clients.FirstOrDefault(existing =>
                    string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
                )
                ?? throw new KeyNotFoundException($"Client '{name}' was not found.");
            return client.InstallPath;
        }
    }

    public static string RemoveClient(string name)
    {
        name = ValidateClientName(name);
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var client = catalog.Clients.FirstOrDefault(existing =>
                string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
            ) ?? throw new KeyNotFoundException($"Client '{name}' was not found.");

            var removedName = client.Name;
            var clientDirectory = GetClientDirectory(client);
            if (Directory.Exists(clientDirectory))
                Directory.Delete(clientDirectory, true);

            var clientLogDirectory = GetClientLogDirectory(client);
            if (Directory.Exists(clientLogDirectory))
                Directory.Delete(clientLogDirectory, true);

            catalog.Clients.Remove(client);
            WriteCatalog(catalog);
            return removedName;
        }
    }

    public static void EnsureProfileClientPath(string profile)
    {
        profile = ValidateProfileName(profile);
        lock (SyncRoot)
        {
            var (client, existing) = FindProfile(ReadCatalog(), profile);
            if (existing == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");
            EnsureClientPath(client);
        }
    }

    public static string GetAccountLogDirectory(string profile)
    {
        profile = ValidateProfileName(profile);
        lock (SyncRoot)
        {
            var (client, existing) = FindProfile(ReadCatalog(), profile);
            if (existing == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");

            return Path.Combine(GetClientLogDirectory(client), SanitizePathSegment(existing));
        }
    }

    public static (string InstallHash, string InstallPath, string Pk2Key) GetSkillIconSource(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (client, existingProfile) = FindProfile(ReadCatalog(), profile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");

            var profileDirectory = GetProfileDirectory(client, existingProfile);
            var profileSettings = ReadProfileSettings(Path.Combine(profileDirectory, "#profile.json"));
            var pk2Key = ReadStringProperty(profileSettings, "Pk2Key");
            if (string.IsNullOrWhiteSpace(pk2Key))
                pk2Key = "169841";

            return (ComputeInstallHash(client.InstallPath), client.InstallPath, pk2Key.Trim());
        }
    }

    public static string AddProfile(ProfileRequest request)
    {
        if (request == null)
            throw new ArgumentException("Profile details are required.");

        var username = ValidateRequiredText(request.Username, "Username", 128).Trim();
        var profile = ValidateProfileName(username);
        var password = ValidateOptionalText(request.Password, "Password", 256);
        var secondaryPassword = ValidateOptionalText(request.SecondaryPassword, "Secondary password", 256);
        var serverName = ValidateOptionalText(request.ServerName, "Server name", 128);
        var character = ValidateOptionalText(request.Character, "Character", 128);
        if (request.Channel < 1 || request.Channel > byte.MaxValue)
            throw new ArgumentException("Channel must be between 1 and 255.");

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var client = ResolveClientForNewProfile(catalog, request.Client);
            if (!IsRuSroClient(client) && string.IsNullOrWhiteSpace(password))
                throw new ArgumentException("Password is required for this client type.");
            if (
                catalog.Clients.Any(existingClient =>
                    existingClient.Profiles.Any(existing =>
                        string.Equals(existing, profile, StringComparison.OrdinalIgnoreCase)
                    )
                )
            )
                throw new InvalidOperationException($"Profile '{profile}' already exists.");

            EnsureClientPath(client);
            var directory = GetProfileDirectory(client, profile);
            Directory.CreateDirectory(directory);

            var accounts = new List<AutoLoginAccount>
            {
                new()
                {
                    Username = username,
                    Password = password,
                    SecondaryPassword = secondaryPassword,
                    Channel = (byte)request.Channel,
                    Servername = serverName,
                    SelectedCharacter = character,
                },
            };
            var accountsPath = Path.Combine(directory, "#autologin.json");
            var profilePath = Path.Combine(directory, "#profile.json");
            var updatedProfile = UpdateAutologinSettings(profilePath, username, true);
            WriteAtomic(accountsPath, JsonSerializer.Serialize(accounts, JsonOptions));
            WriteAtomic(profilePath, updatedProfile);

            client.Profiles.Add(profile);
            WriteCatalog(catalog);
            return profile;
        }
    }

    public static string UpdateProfile(string currentProfile, ProfileRequest request, bool hasRunningSession)
    {
        currentProfile = ValidateProfileName(currentProfile);
        if (request == null)
            throw new ArgumentException("Profile details are required.");

        var username = ValidateRequiredText(request.Username, "Username", 128).Trim();
        var newProfile = ValidateProfileName(username);
        var password = request.Password ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(password))
            password = ValidateRequiredText(password, "Password", 256);
        var secondaryPassword = ValidateOptionalText(request.SecondaryPassword, "Secondary password", 256);
        var serverName = ValidateOptionalText(request.ServerName, "Server name", 128);
        var character = ValidateOptionalText(request.Character, "Character", 128);
        if (request.Channel < 1 || request.Channel > byte.MaxValue)
            throw new ArgumentException("Channel must be between 1 and 255.");

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (oldClient, existingProfile) = FindProfile(catalog, currentProfile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{currentProfile}' was not found.");
            if (hasRunningSession)
                throw new InvalidOperationException("Stop this profile's worker before editing it.");

            var newClient = string.IsNullOrWhiteSpace(request.Client)
                ? oldClient
                : ResolveClientForNewProfile(catalog, request.Client);

            if (
                catalog.Clients.Any(client =>
                    client.Profiles.Any(existing =>
                        string.Equals(existing, newProfile, StringComparison.OrdinalIgnoreCase)
                        && !(
                            ReferenceEquals(client, oldClient)
                            && string.Equals(existing, existingProfile, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                )
            )
                throw new InvalidOperationException($"Profile '{newProfile}' already exists.");

            var oldDirectory = GetProfileDirectory(oldClient, existingProfile);
            var newDirectory = GetProfileDirectory(newClient, newProfile);
            var directoryChanged = !string.Equals(
                Path.GetFullPath(oldDirectory),
                Path.GetFullPath(newDirectory),
                StringComparison.OrdinalIgnoreCase
            );

            if (directoryChanged)
            {
                if (Directory.Exists(newDirectory))
                    throw new InvalidOperationException(
                        $"Profile '{newProfile}' already has data at its new location."
                    );

                Directory.CreateDirectory(Path.GetDirectoryName(newDirectory) ?? UserDirectory);
                if (Directory.Exists(oldDirectory))
                    Directory.Move(oldDirectory, newDirectory);
                else
                    Directory.CreateDirectory(newDirectory);
            }
            else
            {
                Directory.CreateDirectory(newDirectory);
            }

            var profilePath = Path.Combine(newDirectory, "#profile.json");
            var accountsPath = Path.Combine(newDirectory, "#autologin.json");
            var accounts = ReadAccounts(accountsPath);
            var oldSettings = ReadProfileSettings(profilePath);
            var oldBot = GetBotSettings(oldSettings, profilePath);
            var selectedUsername = ReadStringProperty(oldBot, "AutoLoginAccountUsername");
            var account = accounts.FirstOrDefault(item =>
                item != null
                && !string.IsNullOrWhiteSpace(selectedUsername)
                && string.Equals(item.Username, selectedUsername, StringComparison.OrdinalIgnoreCase)
            )
                ?? accounts.FirstOrDefault(item =>
                    item != null && string.Equals(item.Username, existingProfile, StringComparison.OrdinalIgnoreCase)
                )
                ?? accounts.FirstOrDefault(item => item != null);
            if (account == null)
            {
                if (string.IsNullOrWhiteSpace(password) && !IsRuSroClient(newClient))
                    throw new ArgumentException("Password is required when the profile has no stored account.");
                account = new AutoLoginAccount { Username = username, Password = password };
                accounts.Add(account);
            }

            account.Username = username;
            if (!string.IsNullOrWhiteSpace(password))
                account.Password = password;
            if (!string.IsNullOrWhiteSpace(secondaryPassword))
                account.SecondaryPassword = secondaryPassword;
            account.Servername = serverName;
            account.Channel = (byte)request.Channel;
            account.SelectedCharacter = character;

            WriteAtomic(accountsPath, JsonSerializer.Serialize(accounts, JsonOptions));
            var updatedProfile = UpdateAutologinSettings(profilePath, username, true);
            WriteAtomic(profilePath, updatedProfile);

            if (!ReferenceEquals(oldClient, newClient))
                oldClient.Profiles.Remove(existingProfile);

            var existingIndex = newClient.Profiles.FindIndex(item =>
                string.Equals(item, existingProfile, StringComparison.OrdinalIgnoreCase)
            );
            if (existingIndex >= 0)
                newClient.Profiles[existingIndex] = newProfile;
            else
                newClient.Profiles.Add(newProfile);

            WriteCatalog(catalog);
            return newProfile;
        }
    }

    private static void MoveClientDataDirectory(string oldName, string newName)
    {
        MoveDirectory(
            Path.Combine(UserDirectory, oldName),
            Path.Combine(UserDirectory, newName),
            "Profile data already exists for the new client name."
        );

        MoveDirectory(
            Path.Combine(UserDirectory, "Logs", oldName),
            Path.Combine(UserDirectory, "Logs", newName),
            "Logs already exist for the new client name."
        );
    }

    private static void MoveDirectory(string oldDirectory, string newDirectory, string conflictMessage)
    {
        if (!Directory.Exists(oldDirectory))
            return;

        if (Directory.Exists(newDirectory))
            throw new InvalidOperationException(conflictMessage);

        Directory.CreateDirectory(Path.GetDirectoryName(newDirectory) ?? UserDirectory);
        Directory.Move(oldDirectory, newDirectory);
    }

    public static string RemoveProfile(string profile, bool hasRunningSession)
    {
        profile = ValidateProfileName(profile);
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existing) = FindProfile(catalog, profile);
            if (existing == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");
            if (hasRunningSession)
                throw new InvalidOperationException("Stop this profile's worker before deleting it.");

            var profileDirectory = Path.Combine(GetClientDirectory(client), SanitizePathSegment(existing));
            var profileLogDirectory = Path.Combine(GetClientLogDirectory(client), SanitizePathSegment(existing));

            if (Directory.Exists(profileDirectory))
                Directory.Delete(profileDirectory, true);

            if (Directory.Exists(profileLogDirectory))
                Directory.Delete(profileLogDirectory, true);

            client.Profiles.Remove(existing);
            WriteCatalog(catalog);
            return existing;
        }
    }

    public static AutoLoginResult CreateAutoLogin(CreateAutoLoginRequest request, bool hasRunningSession)
    {
        if (request == null)
            throw new ArgumentException("An autologin account is required.");

        var requestedProfile = ValidateProfileName(request.Profile);
        var username = ValidateRequiredText(request.Username, "Username", 128).Trim();
        var password = ValidateOptionalText(request.Password, "Password", 256);
        var secondaryPassword = ValidateOptionalText(request.SecondaryPassword, "Secondary password", 256);
        var serverName = ValidateOptionalText(request.ServerName, "Server name", 128);
        var character = ValidateOptionalText(request.Character, "Character", 128);
        if (request.Channel < 1 || request.Channel > byte.MaxValue)
            throw new ArgumentException("Channel must be between 1 and 255.");

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existingProfile) = FindProfile(catalog, requestedProfile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{requestedProfile}' was not found.");
            if (hasRunningSession)
                throw new InvalidOperationException("Stop this profile's worker before changing autologin settings.");
            if (!IsRuSroClient(client) && string.IsNullOrWhiteSpace(password))
                throw new ArgumentException("Password is required for this client type.");

            var profileDirectory = GetProfileDirectory(client, existingProfile);
            Directory.CreateDirectory(profileDirectory);
            var accountsPath = Path.Combine(profileDirectory, "#autologin.json");
            var accounts = ReadAccounts(accountsPath);
            var account = new AutoLoginAccount
            {
                Username = username,
                Password = password,
                SecondaryPassword = secondaryPassword,
                Channel = (byte)request.Channel,
                Servername = serverName,
                SelectedCharacter = character,
            };
            var existingIndex = accounts.FindIndex(item =>
                item != null && string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase)
            );
            if (existingIndex < 0)
                accounts.Add(account);
            else
                accounts[existingIndex] = account;

            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var updatedProfile = UpdateAutologinSettings(profilePath, username, true);
            WriteAtomic(accountsPath, JsonSerializer.Serialize(accounts, JsonOptions));
            WriteAtomic(profilePath, updatedProfile);
            return new AutoLoginResult { Profile = existingProfile, Username = username };
        }
    }

    public static TrainingPlanResponse GetTrainingPlan(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (existingProfile, _, character, configPath) = ResolveProfileConfigPath(profile, false);
            var configFile = string.IsNullOrWhiteSpace(character) ? string.Empty : $"{character}.json";
            var hasConfig = configPath != null && File.Exists(configPath);

            var plan = new TrainingPlanResponse
            {
                Profile = existingProfile,
                Character = character,
                ConfigFile = configFile,
                HasConfig = hasConfig,
                Areas = Array.Empty<TrainingAreaResponse>(),
                Options = new TrainingOptionsResponse(),
                Avoidance = new TrainingAvoidanceResponse(),
                AvailableScripts = ListWalkScripts(),
            };

            if (!hasConfig)
                return plan;

            var root = ReadProfileSettings(configPath);
            var pickupKey = FindProperty(root, "Pickup");
            if (pickupKey != null && root[pickupKey] is JsonObject pickupConfig)
                plan.Pickup = ReadPickupConfig(pickupConfig);

            var trainingKey = FindProperty(root, "Training");
            if (trainingKey == null || root[trainingKey] is not JsonObject training)
                return plan;

            var areas = new List<TrainingAreaResponse>();
            var areasKey = FindProperty(training, "Areas");
            if (areasKey != null && training[areasKey] is JsonArray areaArray)
            {
                foreach (var node in areaArray)
                {
                    if (node is not JsonObject area)
                        continue;

                    areas.Add(
                        new TrainingAreaResponse
                        {
                            Name = ReadStringProperty(area, "Name"),
                            Radius = ReadIntProperty(area, "Radius", 50),
                            Region = (ushort)ReadIntProperty(area, "Region", 0),
                            X = ReadFloatProperty(area, "X", 0),
                            Y = ReadFloatProperty(area, "Y", 0),
                            Z = ReadFloatProperty(area, "Z", 0),
                            IsActive = ReadBooleanProperty(area, "IsActive"),
                        }
                    );
                }
            }

            plan.Areas = areas.ToArray();
            plan.Options = new TrainingOptionsResponse
            {
                AttackWeakerFirst = ReadBooleanProperty(training, "AttackWeakerFirst"),
                DontFollowMobs = ReadBooleanProperty(training, "DontFollowMobs"),
                IgnoreDimensionPillar = ReadBooleanProperty(training, "IgnoreDimensionPillar"),
                RespectCooldowns = ReadBooleanProperty(training, "RespectCooldowns"),
                WalkAround = ReadBooleanProperty(training, "WalkAround", true),
                ReturnToCenter = ReadBooleanProperty(training, "ReturnToCenter"),
                CastBuffs = ReadBooleanProperty(training, "CastBuffs", true),
                UseMount = ReadBooleanProperty(training, "UseMount", true),
                UseReverseScroll = ReadBooleanProperty(training, "UseReverseScroll"),
                ReverseScrollMode = NormalizeReverseScrollMode(ReadIntProperty(training, "ReverseScrollMode", 3)),
                ReverseScrollTeleportId = Math.Max(0, ReadIntProperty(training, "ReverseScrollTeleportId", 0)),
                WalkbackFile = ReadStringProperty(training, "WalkbackFile"),
                BerserkWhenFull = ReadBooleanProperty(training, "BerserkWhenFull"),
                BerserkOnMonsterRarity = ReadBooleanProperty(training, "BerserkOnMonsterRarity"),
                BerserkOnMonsterAmount = ReadBooleanProperty(training, "BerserkOnMonsterAmount"),
                MinBerserkMonsterAmount = (byte)ReadIntProperty(training, "MinBerserkMonsterAmount", 5),
                BerserkAvoidance = ReadBooleanProperty(training, "BerserkAvoidance"),
            };
            plan.Avoidance = ReadAvoidance(root);
            return plan;
        }
    }

    public static TrainingPlanResponse SetActiveTrainingArea(
        string requestedProfile,
        float worldX,
        float worldY,
        ushort regionId,
        string name = null
    )
    {
        if (!float.IsFinite(worldX) || !float.IsFinite(worldY))
            throw new ArgumentException("Training area coordinates must be valid numbers.");

        var plan = GetTrainingPlan(requestedProfile);
        if (!plan.HasConfig)
            throw new ArgumentException("No character config was found for this profile.");

        var position = new Position(worldX, worldY, regionId);
        var areas = (plan.Areas ?? Array.Empty<TrainingAreaResponse>())
            .Select(area => new TrainingAreaResponse
            {
                Name = area.Name,
                Radius = area.Radius,
                Region = area.Region,
                X = area.X,
                Y = area.Y,
                Z = area.Z,
                IsActive = area.IsActive,
            })
            .ToList();

        var activeArea = areas.FirstOrDefault(area => area.IsActive);
        if (activeArea == null)
        {
            activeArea = new TrainingAreaResponse
            {
                Name = string.IsNullOrWhiteSpace(name) ? "Training Area" : name.Trim(),
                Radius = 50,
                IsActive = true,
            };
            areas.Add(activeArea);
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            activeArea.Name = name.Trim();
        }

        foreach (var area in areas)
            area.IsActive = ReferenceEquals(area, activeArea);

        activeArea.Region = position.Region.Id;
        activeArea.X = position.XOffset;
        activeArea.Y = position.YOffset;
        activeArea.Z = position.ZOffset;
        if (activeArea.Radius < 5 || activeArea.Radius > 100)
            activeArea.Radius = 50;

        return SaveTrainingPlan(
            requestedProfile,
            new TrainingSaveRequest
            {
                Areas = areas.ToArray(),
                Options = plan.Options,
                Avoidance = plan.Avoidance,
                Pickup = plan.Pickup,
            }
        );
    }

    public static TrainingPlanResponse SaveTrainingPlan(string requestedProfile, TrainingSaveRequest request)
    {
        if (request == null)
            throw new ArgumentException("Training settings are required.");

        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (existingProfile, _, character, configPath) = ResolveProfileConfigPath(profile, true);
            var configFile = $"{character}.json";
            var root = File.Exists(configPath) ? ReadProfileSettings(configPath) : new JsonObject();
            var training = GetOrCreateObject(root, "Training", configPath);
            var options = request.Options ?? new TrainingOptionsResponse();
            var walkbackFile = ValidateOptionalText(options.WalkbackFile, "Walkback script", 1024).Trim();
            if (options.MinBerserkMonsterAmount > byte.MaxValue)
                throw new ArgumentException("Minimum berserk monster amount must be between 0 and 255.");
            if (options.ReverseScrollTeleportId < 0)
                throw new ArgumentException("Reverse scroll specified point ID must be 0 or greater.");

            var areas = new JsonArray();
            var activeAssigned = false;
            foreach (var area in request.Areas ?? Array.Empty<TrainingAreaResponse>())
            {
                if (area == null)
                    continue;

                var areaName = ValidateOptionalText(area.Name, "Area name", 128).Trim();
                if (string.IsNullOrWhiteSpace(areaName))
                    areaName = "Training Area";
                if (area.Radius < 5 || area.Radius > 100)
                    throw new ArgumentException($"Area '{areaName}' radius must be between 5 and 100.");
                if (!float.IsFinite(area.X) || !float.IsFinite(area.Y) || !float.IsFinite(area.Z))
                    throw new ArgumentException($"Area '{areaName}' coordinates must be valid numbers.");

                var isActive = area.IsActive && !activeAssigned;
                if (isActive)
                    activeAssigned = true;

                areas.Add(
                    new JsonObject
                    {
                        ["Name"] = areaName,
                        ["Radius"] = area.Radius,
                        ["Region"] = area.Region,
                        ["X"] = area.X,
                        ["Y"] = area.Y,
                        ["Z"] = area.Z,
                        ["IsActive"] = isActive,
                    }
                );
            }

            SetProperty(training, "Areas", areas);
            SetProperty(training, "AttackWeakerFirst", JsonValue.Create(options.AttackWeakerFirst));
            SetProperty(training, "DontFollowMobs", JsonValue.Create(options.DontFollowMobs));
            SetProperty(training, "IgnoreDimensionPillar", JsonValue.Create(options.IgnoreDimensionPillar));
            SetProperty(training, "RespectCooldowns", JsonValue.Create(options.RespectCooldowns));
            SetProperty(training, "WalkAround", JsonValue.Create(options.WalkAround));
            SetProperty(training, "ReturnToCenter", JsonValue.Create(options.ReturnToCenter));
            SetProperty(training, "CastBuffs", JsonValue.Create(options.CastBuffs));
            SetProperty(training, "UseMount", JsonValue.Create(options.UseMount));
            SetProperty(training, "UseReverseScroll", JsonValue.Create(options.UseReverseScroll));
            SetProperty(
                training,
                "ReverseScrollMode",
                JsonValue.Create(NormalizeReverseScrollMode(options.ReverseScrollMode))
            );
            SetProperty(training, "ReverseScrollTeleportId", JsonValue.Create(options.ReverseScrollTeleportId));
            SetProperty(training, "WalkbackFile", JsonValue.Create(walkbackFile));
            SetProperty(training, "BerserkWhenFull", JsonValue.Create(options.BerserkWhenFull));
            SetProperty(training, "BerserkOnMonsterRarity", JsonValue.Create(options.BerserkOnMonsterRarity));
            SetProperty(training, "BerserkOnMonsterAmount", JsonValue.Create(options.BerserkOnMonsterAmount));
            SetProperty(training, "MinBerserkMonsterAmount", JsonValue.Create(options.MinBerserkMonsterAmount));
            SetProperty(training, "BerserkAvoidance", JsonValue.Create(options.BerserkAvoidance));

            var avoidance = GetOrCreateObject(root, "Avoidance", configPath);
            var requestedAvoidance = request.Avoidance ?? new TrainingAvoidanceResponse();
            SetProperty(
                avoidance,
                "AvoidMonsters",
                CreateRarityArray(requestedAvoidance.AvoidMonsters, "Avoid monsters")
            );
            SetProperty(
                avoidance,
                "PreferMonsters",
                CreateRarityArray(requestedAvoidance.PreferMonsters, "Prefer monsters")
            );
            SetProperty(
                avoidance,
                "BerserkMonsters",
                CreateRarityArray(requestedAvoidance.BerserkMonsters, "Berserk monsters")
            );
            SetProperty(
                avoidance,
                "AvoidMonsterCodes",
                CreateMonsterCodeArray(requestedAvoidance.AvoidMonsterCodes, "Avoid monster codes")
            );
            SetProperty(
                avoidance,
                "PreferMonsterCodes",
                CreateMonsterCodeArray(requestedAvoidance.PreferMonsterCodes, "Prefer monster codes")
            );
            SetProperty(
                avoidance,
                "BerserkMonsterCodes",
                CreateMonsterCodeArray(requestedAvoidance.BerserkMonsterCodes, "Berserk monster codes")
            );

            var pickup = GetOrCreateObject(root, "Pickup", configPath);
            ApplyPickupConfig(pickup, request.Pickup ?? new PickupConfigResponse());

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetTrainingPlan(existingProfile);
        }
    }

    public static int GetClientVolume(string requestedProfile)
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
            var profileSettings = ReadProfileSettings(profilePath);
            var botSettings = GetBotSettings(profileSettings, profilePath);
            return Math.Clamp(ReadIntProperty(botSettings, "ClientVolume", 100), 0, 100);
        }
    }

    public static int SaveClientVolume(string requestedProfile, int volume)
    {
        var profile = ValidateProfileName(requestedProfile);
        volume = Math.Clamp(volume, 0, 100);
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existingProfile) = FindProfile(catalog, profile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");

            var profileDirectory = GetProfileDirectory(client, existingProfile);
            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var profileSettings = ReadProfileSettings(profilePath);
            var botSettings = GetBotSettings(profileSettings, profilePath);
            SetProperty(botSettings, "ClientVolume", JsonValue.Create(volume));
            WriteAtomic(profilePath, profileSettings.ToJsonString(JsonOptions));
            return volume;
        }
    }

    public static AutoLoginProfileResponse ListAutoLogin(string requestedProfile)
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
            var profileSettings = ReadProfileSettings(profilePath);
            var botSettings = GetBotSettings(profileSettings, profilePath);
            var selectedUsername = ReadStringProperty(botSettings, "AutoLoginAccountUsername");
            var enabled = ReadBooleanProperty(botSettings, "EnableAutomatedLogin", true);
            var accountsPath = Path.Combine(profileDirectory, "#autologin.json");
            var accounts = ReadAccounts(accountsPath)
                .Where(account => account != null && !string.IsNullOrWhiteSpace(account.Username))
                .Select(account => new AutoLoginAccountResponse
                {
                    Username = account.Username,
                    ServerName = account.Servername,
                    Channel = account.Channel,
                    SelectedCharacter = account.SelectedCharacter,
                    Characters = (account.Characters ?? new List<string>())
                        .Where(character => !string.IsNullOrWhiteSpace(character))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray(),
                })
                .ToArray();

            return new AutoLoginProfileResponse
            {
                Enabled = enabled,
                Username = selectedUsername,
                Accounts = accounts,
                StartBot = ReadBooleanProperty(botSettings, "StartBot"),
                HideOnStartClient = ReadBooleanProperty(botSettings, "HideOnStartClient"),
                TrimClientMemory = ReadBooleanProperty(botSettings, "TrimClientMemory"),
                EnableLoginDelay = ReadBooleanProperty(botSettings, "EnableLoginDelay", true),
                LoginDelay = ReadDecimalProperty(botSettings, "LoginDelay", 3),
                EnableStaticCaptcha = ReadBooleanProperty(botSettings, "EnableStaticCaptcha"),
                StaticCaptcha = ReadStringProperty(botSettings, "StaticCaptcha"),
                CharacterAutoSelect = ReadBooleanProperty(botSettings, "CharacterAutoSelect", true),
                CharacterAutoSelectFirst = ReadBooleanProperty(botSettings, "CharacterAutoSelectFirst", true),
                CharacterAutoSelectHigher = ReadBooleanProperty(botSettings, "CharacterAutoSelectHigher"),
            };
        }
    }

    public static AutoLoginProfileResponse SaveAutoLoginSettings(
        AutoLoginSettingsRequest request,
        bool hasRunningSession
    )
    {
        if (request == null)
            throw new ArgumentException("Autologin settings are required.");

        var requestedProfile = ValidateProfileName(request.Profile);
        var username = ValidateRequiredText(request.Username, "Username", 128).Trim();
        var character = ValidateOptionalText(request.Character, "Character", 128);
        var staticCaptcha = ValidateOptionalText(request.StaticCaptcha, "Static captcha", 256);
        if (request.LoginDelay < 0 || request.LoginDelay > int.MaxValue / 1000)
            throw new ArgumentException("Login delay must be between 0 and 2147483 seconds.");
        if (request.CharacterAutoSelectFirst && request.CharacterAutoSelectHigher)
            throw new ArgumentException("Choose either first-character or highest-level selection, not both.");

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existingProfile) = FindProfile(catalog, requestedProfile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{requestedProfile}' was not found.");
            if (hasRunningSession)
                throw new InvalidOperationException("Stop this profile's worker before changing autologin settings.");

            var profileDirectory = GetProfileDirectory(client, existingProfile);
            var accountsPath = Path.Combine(profileDirectory, "#autologin.json");
            var accounts = ReadAccounts(accountsPath);
            var account = accounts.FirstOrDefault(item =>
                item != null && string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase)
            );
            if (account == null)
                throw new KeyNotFoundException(
                    $"Autologin account '{username}' was not found for profile '{existingProfile}'."
                );

            account.SelectedCharacter = character;
            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var updatedProfile = UpdateAutoLoginSettings(profilePath, account.Username, request, staticCaptcha);
            WriteAtomic(accountsPath, JsonSerializer.Serialize(accounts, JsonOptions));
            WriteAtomic(profilePath, updatedProfile);
            return ListAutoLogin(existingProfile);
        }
    }

    public static string GetCustomCss()
    {
        lock (SyncRoot)
        {
            return ReadCatalog().CustomCss ?? string.Empty;
        }
    }

    public static string SaveCustomCss(string customCss)
    {
        var value = customCss ?? string.Empty;
        if (value.Length > 1_000_000)
            throw new ArgumentException("Custom CSS must be at most 1,000,000 characters.");

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            catalog.CustomCss = value;
            WriteCatalog(catalog);
            return value;
        }
    }

    public static bool GetStreamerMode()
    {
        lock (SyncRoot)
        {
            return ReadCatalog().StreamerMode;
        }
    }

    public static bool SaveStreamerMode(bool enabled)
    {
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            catalog.StreamerMode = enabled;
            WriteCatalog(catalog);
            return enabled;
        }
    }

    public static string[] GetStreamerAccountIds()
    {
        lock (SyncRoot)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var catalog = ReadCatalog();
            foreach (var profile in catalog.Clients.SelectMany(client => client.Profiles ?? new List<string>()))
            {
                if (!string.IsNullOrWhiteSpace(profile))
                    result.Add(profile.Trim());
            }

            if (Directory.Exists(UserDirectory))
            {
                foreach (
                    var path in Directory.EnumerateFiles(UserDirectory, "#autologin.json", SearchOption.AllDirectories)
                )
                {
                    foreach (var account in ReadAccounts(path))
                    {
                        if (!string.IsNullOrWhiteSpace(account?.Username))
                            result.Add(account.Username.Trim());
                    }
                }
            }

            return result
                .Where(value => value.Length >= 3)
                .OrderByDescending(value => value.Length)
                .ThenBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    private static string UserDirectory => Path.Combine(AppContext.BaseDirectory, "User");

    private static ProfileCatalog ReadCatalog()
    {
        var path = Path.Combine(UserDirectory, "Profiles.json");
        if (!File.Exists(path))
            return new ProfileCatalog();

        var json = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(json))
            return new ProfileCatalog();

        ProfileCatalog catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<ProfileCatalog>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The profile list at '{path}' is not valid JSON.", exception);
        }

        if (catalog == null)
            throw new InvalidDataException($"The profile list at '{path}' is empty.");

        catalog.Clients ??= new List<ClientEntry>();
        catalog.CustomCss ??= string.Empty;
        foreach (var client in catalog.Clients)
        {
            client.Name ??= string.Empty;
            client.InstallPath ??= string.Empty;
            client.Executable ??= "sro_client.exe";
            client.ClientType ??= "Vietnam";
            client.Language ??= ReferenceLanguageDetector.AutoLanguage;
            if (client.ConsoleKeyCode == 0)
                client.ConsoleKeyCode = 123;
            client.Profiles ??= new List<string>();
        }
        return catalog;
    }

    private static void WriteCatalog(ProfileCatalog catalog)
    {
        WriteAtomic(Path.Combine(UserDirectory, "Profiles.json"), JsonSerializer.Serialize(catalog, JsonOptions));
    }

    private static (ClientEntry Client, string Profile) FindProfile(ProfileCatalog catalog, string profile)
    {
        foreach (var client in catalog.Clients)
        {
            var existing = client.Profiles.FirstOrDefault(name =>
                string.Equals(name, profile, StringComparison.OrdinalIgnoreCase)
            );
            if (existing != null)
                return (client, existing);
        }

        return (null, null);
    }

    private static string ResolveCatalogProfile(string profile)
    {
        var (_, existing) = FindProfile(ReadCatalog(), profile);
        return existing ?? throw new KeyNotFoundException($"Profile '{profile}' was not found.");
    }

    private static ClientEntry ResolveClientForNewProfile(ProfileCatalog catalog, string clientName)
    {
        if (string.IsNullOrWhiteSpace(clientName))
        {
            if (catalog.Clients.Count == 1)
                return catalog.Clients[0];

            throw new ArgumentException("A client is required when creating a profile.");
        }

        return catalog.Clients.FirstOrDefault(client =>
            string.Equals(client.Name, clientName, StringComparison.OrdinalIgnoreCase)
        ) ?? throw new KeyNotFoundException($"Client '{clientName}' was not found.");
    }

    private static bool IsRuSroClient(ClientEntry client)
    {
        return string.Equals(client?.ClientType, "RuSro", StringComparison.OrdinalIgnoreCase);
    }

    private static string ValidateClientLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return ReferenceLanguageDetector.AutoLanguage;
        string value = language.Trim();
        if (value.Equals(ReferenceLanguageDetector.AutoLanguage, StringComparison.OrdinalIgnoreCase))
            return ReferenceLanguageDetector.AutoLanguage;
        if (!ReferenceLanguageDetector.TryGetLanguage(value, out var definition))
            throw new ArgumentException($"Unsupported language '{value}'.");
        return definition.Name;
    }

    private static ClientResponse ToClientResponse(ClientEntry client)
    {
        return new ClientResponse
        {
            Name = client.Name,
            InstallPath = client.InstallPath,
            Executable = client.Executable,
            ClientType = client.ClientType,
            Language = string.IsNullOrWhiteSpace(client.Language)
                ? ReferenceLanguageDetector.AutoLanguage
                : client.Language,
            NavMeshEnabled = client.NavMeshEnabled,
            Profiles = client.Profiles.ToArray(),
        };
    }

    private static string ComputeInstallHash(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            throw new InvalidDataException("A client install path is required.");

        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
    }

    private static void EnsureClientPath(ClientEntry client)
    {
        if (string.IsNullOrWhiteSpace(client.InstallPath) || !Directory.Exists(client.InstallPath))
            throw new ClientPathMissingException(client.Name, client.InstallPath);
    }

    private static (string InstallPath, string Executable) NormalizeClientPath(
        string clientName,
        string installPath,
        string executable
    )
    {
        if (string.IsNullOrWhiteSpace(installPath))
            throw new ArgumentException("A client install path is required.");

        var rawPath = installPath.Trim().Trim('"');
        var expectedExecutable = string.IsNullOrWhiteSpace(executable) ? null : executable.Trim().Trim('"');
        string directory;
        string resolvedExecutable;

        if (rawPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(rawPath))
                throw new ClientPathMissingException(clientName, rawPath);

            var fullExecutablePath = Path.GetFullPath(rawPath);
            directory = Path.GetDirectoryName(fullExecutablePath) ?? string.Empty;
            resolvedExecutable = Path.GetFileName(fullExecutablePath);
        }
        else
        {
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawPath));
            resolvedExecutable = string.IsNullOrWhiteSpace(expectedExecutable) ? "sro_client.exe" : expectedExecutable;
        }

        if (!Directory.Exists(directory))
            throw new ClientPathMissingException(clientName, rawPath);

        return (directory, resolvedExecutable);
    }

    private static string SanitizePathSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "_unknown";

        var invalidCharacters = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var character in value.Trim())
            builder.Append(Array.IndexOf(invalidCharacters, character) >= 0 ? '_' : character);
        var result = builder.ToString().TrimEnd('.', ' ');
        return string.IsNullOrWhiteSpace(result) ? "_unknown" : result;
    }

    private static string GetProfileDirectory(ClientEntry client, string profile)
    {
        EnsureClientPath(client);
        return Path.Combine(GetClientDirectory(client), SanitizePathSegment(profile));
    }

    private static string GetClientDirectoryName(string clientName)
    {
        return SanitizePathSegment(clientName);
    }

    private static string GetClientDirectory(ClientEntry client)
    {
        return Path.Combine(UserDirectory, GetClientDirectoryName(client.Name));
    }

    private static string GetClientLogDirectory(ClientEntry client)
    {
        return Path.Combine(UserDirectory, "Logs", GetClientDirectoryName(client.Name));
    }

    private static List<AutoLoginAccount> ReadAccounts(string path)
    {
        if (!File.Exists(path))
            return new List<AutoLoginAccount>();

        var json = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(json))
            return new List<AutoLoginAccount>();

        try
        {
            return JsonSerializer.Deserialize<List<AutoLoginAccount>>(json, JsonOptions)
                ?? new List<AutoLoginAccount>();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Autologin data at '{path}' is not valid JSON.", exception);
        }
    }

    private static string UpdateAutologinSettings(string path, string username, bool enabled)
    {
        var profile = ReadProfileSettings(path);
        var bot = GetBotSettings(profile, path);
        SetProperty(bot, "EnableAutomatedLogin", JsonValue.Create(enabled));
        SetProperty(bot, "AutoLoginAccountUsername", JsonValue.Create(username));
        SetDefaultProperty(bot, "StartBot", JsonValue.Create(false));
        SetDefaultProperty(bot, "HideOnStartClient", JsonValue.Create(false));
        SetDefaultProperty(bot, "TrimClientMemory", JsonValue.Create(false));
        SetDefaultProperty(bot, "ClientVolume", JsonValue.Create(100));
        SetDefaultProperty(bot, "EnableLoginDelay", JsonValue.Create(true));
        SetDefaultProperty(bot, "LoginDelay", JsonValue.Create(3));
        SetDefaultProperty(bot, "EnableStaticCaptcha", JsonValue.Create(false));
        SetDefaultProperty(bot, "StaticCaptcha", JsonValue.Create(string.Empty));
        SetDefaultProperty(bot, "CharacterAutoSelect", JsonValue.Create(true));
        SetDefaultProperty(bot, "CharacterAutoSelectFirst", JsonValue.Create(true));
        SetDefaultProperty(bot, "CharacterAutoSelectHigher", JsonValue.Create(false));
        return profile.ToJsonString(JsonOptions);
    }

    private static string UpdateAutoLoginSettings(
        string path,
        string username,
        AutoLoginSettingsRequest request,
        string staticCaptcha
    )
    {
        var profile = ReadProfileSettings(path);
        var bot = GetBotSettings(profile, path);
        SetProperty(bot, "EnableAutomatedLogin", JsonValue.Create(request.Enabled));
        SetProperty(bot, "AutoLoginAccountUsername", JsonValue.Create(username));
        SetProperty(bot, "StartBot", JsonValue.Create(request.StartBot));
        SetProperty(bot, "HideOnStartClient", JsonValue.Create(request.HideOnStartClient));
        SetProperty(bot, "TrimClientMemory", JsonValue.Create(request.TrimClientMemory));
        SetProperty(bot, "EnableLoginDelay", JsonValue.Create(request.EnableLoginDelay));
        SetProperty(bot, "LoginDelay", JsonValue.Create(request.LoginDelay));
        SetProperty(bot, "EnableStaticCaptcha", JsonValue.Create(request.EnableStaticCaptcha));
        SetProperty(bot, "StaticCaptcha", JsonValue.Create(staticCaptcha));
        SetProperty(bot, "CharacterAutoSelect", JsonValue.Create(request.CharacterAutoSelect));
        SetProperty(bot, "CharacterAutoSelectFirst", JsonValue.Create(request.CharacterAutoSelectFirst));
        SetProperty(bot, "CharacterAutoSelectHigher", JsonValue.Create(request.CharacterAutoSelectHigher));
        return profile.ToJsonString(JsonOptions);
    }

    private static (string Profile, string ProfileDirectory) ResolveProfileDirectory(string profile)
    {
        var catalog = ReadCatalog();
        var (client, existingProfile) = FindProfile(catalog, profile);
        if (existingProfile == null)
            throw new KeyNotFoundException($"Profile '{profile}' was not found.");

        return (existingProfile, GetProfileDirectory(client, existingProfile));
    }

    private static (
        string Profile,
        string ProfileDirectory,
        string Character,
        string ConfigPath
    ) ResolveProfileConfigPath(string profile, bool requireCharacter)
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
        {
            if (requireCharacter)
                throw new ArgumentException("No character is selected for this profile.");
            return (existingProfile, profileDirectory, string.Empty, null);
        }

        return (existingProfile, profileDirectory, character, Path.Combine(profileDirectory, $"{character}.json"));
    }

    private static JsonObject ReadProfileSettings(string path)
    {
        if (!File.Exists(path) || string.IsNullOrWhiteSpace(File.ReadAllText(path)))
            return new JsonObject();

        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new InvalidDataException($"Profile settings at '{path}' must contain a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Profile settings at '{path}' are not valid JSON.", exception);
        }
    }

    private static JsonObject GetBotSettings(JsonObject profile, string path)
    {
        var botKey = FindProperty(profile, "Bot");
        if (botKey == null)
        {
            botKey = "Bot";
            profile[botKey] = new JsonObject();
        }

        if (profile[botKey] is not JsonObject bot)
            throw new InvalidDataException($"The Bot settings at '{path}' must contain a JSON object.");

        return bot;
    }

    private static string ReadStringProperty(JsonObject value, string name)
    {
        var property = FindProperty(value, name);
        return property == null ? string.Empty : value[property]?.GetValue<string>() ?? string.Empty;
    }

    public static ScriptOptionResponse[] ListWalkScripts()
    {
        var scriptsDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
        if (!Directory.Exists(scriptsDirectory))
            return Array.Empty<ScriptOptionResponse>();

        return Directory
            .EnumerateFiles(scriptsDirectory, "*.rbs", SearchOption.AllDirectories)
            .Select(path => new ScriptOptionResponse
            {
                Path = path,
                Name = Path.GetRelativePath(scriptsDirectory, path).Replace('\\', '/'),
            })
            .OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static readonly Dictionary<string, string> RarityNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["General"] = "General",
        ["Champion"] = "Champion",
        ["Unique"] = "Unique",
        ["Giant"] = "Giant",
        ["Titan"] = "Titan",
        ["Elite"] = "Elite",
        ["EliteStrong"] = "EliteStrong",
        ["Unique2"] = "Unique2",
        ["GeneralParty"] = "GeneralParty",
        ["ChampionParty"] = "ChampionParty",
        ["UniqueParty"] = "UniqueParty",
        ["GiantParty"] = "GiantParty",
        ["TitanParty"] = "TitanParty",
        ["EliteParty"] = "EliteParty",
        ["Unique2Party"] = "Unique2Party",
        ["Event"] = "Event",
    };

    private static readonly Dictionary<int, string> RarityNumbers = new()
    {
        [0] = "General",
        [1] = "Champion",
        [3] = "Unique",
        [4] = "Giant",
        [5] = "Titan",
        [6] = "Elite",
        [7] = "EliteStrong",
        [8] = "Unique2",
        [16] = "GeneralParty",
        [17] = "ChampionParty",
        [19] = "UniqueParty",
        [20] = "GiantParty",
        [21] = "TitanParty",
        [22] = "EliteParty",
        [24] = "Unique2Party",
        [255] = "Event",
    };

    private static TrainingAvoidanceResponse ReadAvoidance(JsonObject root)
    {
        var response = new TrainingAvoidanceResponse();
        var avoidanceKey = FindProperty(root, "Avoidance");
        if (avoidanceKey == null || root[avoidanceKey] is not JsonObject avoidance)
            return response;

        response.AvoidMonsters = ReadRarityArray(avoidance, "AvoidMonsters");
        response.PreferMonsters = ReadRarityArray(avoidance, "PreferMonsters");
        response.BerserkMonsters = ReadRarityArray(avoidance, "BerserkMonsters");
        response.AvoidMonsterCodes = ReadStringArray(avoidance, "AvoidMonsterCodes");
        response.PreferMonsterCodes = ReadStringArray(avoidance, "PreferMonsterCodes");
        response.BerserkMonsterCodes = ReadStringArray(avoidance, "BerserkMonsterCodes");
        return response;
    }

    private static string[] ReadStringArray(JsonObject value, string name)
    {
        var key = FindProperty(value, name);
        if (key == null || value[key] is not JsonArray array)
            return Array.Empty<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in array)
        {
            if (node is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out var text))
                continue;

            var normalized = text?.Trim();
            if (string.IsNullOrWhiteSpace(normalized) || !seen.Add(normalized))
                continue;

            result.Add(normalized);
        }

        return result.ToArray();
    }

    private static string[] ReadRarityArray(JsonObject value, string name)
    {
        var key = FindProperty(value, name);
        if (key == null || value[key] is not JsonArray array)
            return Array.Empty<string>();

        var result = new List<string>();
        foreach (var node in array)
        {
            if (node is not JsonValue jsonValue)
                continue;

            string rarity = null;
            if (jsonValue.TryGetValue<string>(out var text))
            {
                if (RarityNames.TryGetValue(text, out var normalized))
                    rarity = normalized;
            }
            else if (jsonValue.TryGetValue<int>(out var number))
            {
                if (RarityNumbers.TryGetValue(number, out var normalized))
                    rarity = normalized;
            }

            if (rarity != null && !result.Contains(rarity, StringComparer.OrdinalIgnoreCase))
                result.Add(rarity);
        }

        return result.ToArray();
    }

    private static JsonArray CreateMonsterCodeArray(string[] values, string field)
    {
        var array = new JsonArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;

            var code = value.Trim();
            if (code.Length > 128)
                throw new ArgumentException($"Monster code '{code}' in {field} must be 128 characters or fewer.");
            if (!seen.Add(code))
                continue;

            array.Add(code);
        }

        return array;
    }

    private static JsonArray CreateRarityArray(string[] values, string field)
    {
        var array = new JsonArray();
        foreach (var value in values ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;
            if (!RarityNames.TryGetValue(value.Trim(), out var normalized))
                throw new ArgumentException($"Unknown monster rarity '{value}' in {field}.");
            if (
                !array.Any(node =>
                    string.Equals(node?.GetValue<string>(), normalized, StringComparison.OrdinalIgnoreCase)
                )
            )
                array.Add(normalized);
        }

        return array;
    }

    private static JsonObject GetOrCreateObject(JsonObject root, string name, string path)
    {
        var key = FindProperty(root, name);
        if (key == null)
        {
            var created = new JsonObject();
            root[name] = created;
            return created;
        }

        if (root[key] is JsonObject existing)
            return existing;

        throw new InvalidDataException($"The {name} settings at '{path}' must contain a JSON object.");
    }

    private static byte NormalizeReverseScrollMode(int value)
    {
        return value is 2 or 3 or 7 ? (byte)value : (byte)3;
    }

    private static bool ReadBooleanProperty(JsonObject value, string name, bool defaultValue = false)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return defaultValue;

        if (value[property] is JsonValue jsonValue && jsonValue.TryGetValue<bool>(out var result))
            return result;
        return defaultValue;
    }

    private static int ReadIntProperty(JsonObject value, string name, int defaultValue)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return defaultValue;

        if (value[property] is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<int>(out var intResult))
                return intResult;
            if (jsonValue.TryGetValue<double>(out var doubleResult))
                return (int)doubleResult;
        }

        return defaultValue;
    }

    private static float ReadFloatProperty(JsonObject value, string name, float defaultValue)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return defaultValue;

        if (value[property] is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<float>(out var floatResult))
                return floatResult;
            if (jsonValue.TryGetValue<double>(out var doubleResult))
                return (float)doubleResult;
        }

        return defaultValue;
    }

    private static string ResolveSelectedCharacter(string profilePath, List<AutoLoginAccount> accounts)
    {
        var selectedCharacter = string.Empty;
        try
        {
            var profileSettings = ReadProfileSettings(profilePath);
            var bot = GetBotSettings(profileSettings, profilePath);
            var username = ReadStringProperty(bot, "AutoLoginAccountUsername");
            var account = accounts.FirstOrDefault(item =>
                item != null && string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase)
            ) ?? accounts.FirstOrDefault(item => item != null && !string.IsNullOrWhiteSpace(item.SelectedCharacter));
            selectedCharacter = account?.SelectedCharacter ?? string.Empty;
        }
        catch
        {
            var account = accounts.FirstOrDefault(item =>
                item != null && !string.IsNullOrWhiteSpace(item.SelectedCharacter)
            );
            selectedCharacter = account?.SelectedCharacter ?? string.Empty;
        }

        selectedCharacter = selectedCharacter.Trim();
        if (string.IsNullOrWhiteSpace(selectedCharacter))
            return string.Empty;

        return string.Equals(selectedCharacter, Path.GetFileName(selectedCharacter), StringComparison.Ordinal)
            ? selectedCharacter
            : string.Empty;
    }

    private static decimal ReadDecimalProperty(JsonObject value, string name, decimal defaultValue)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return defaultValue;

        if (value[property] is JsonValue jsonValue && jsonValue.TryGetValue<decimal>(out var result))
            return result;

        throw new InvalidDataException($"The '{name}' bot setting must be a number.");
    }

    private static string FindProperty(JsonObject value, string name)
    {
        foreach (var property in value)
        {
            if (property.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                return property.Key;
        }

        return null;
    }

    private static void SetProperty(JsonObject value, string name, JsonNode newValue)
    {
        value[FindProperty(value, name) ?? name] = newValue;
    }

    private static void SetDefaultProperty(JsonObject value, string name, JsonNode defaultValue)
    {
        if (FindProperty(value, name) == null)
            value[name] = defaultValue;
    }

    private static string ValidateClientName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A client name is required.");

        var name = value.Trim();
        if (
            name.Length > 64
            || name is "." or ".."
            || name.Equals("Logs", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Profiles.json", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(' ')
            || name.EndsWith('.')
            || name.Any(character => char.IsControl(character))
        )
            throw new ArgumentException("Client names must be 1-64 characters and cannot end with a dot or space.");

        return name;
    }

    private static string ValidateProfileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A profile name is required.");

        var name = value.Trim();
        var invalidCharacters = Path.GetInvalidFileNameChars();
        if (
            name.Length > 128
            || name is "." or ".."
            || name.EndsWith(' ')
            || name.EndsWith('.')
            || name.Any(character => char.IsControl(character) || Array.IndexOf(invalidCharacters, character) >= 0)
        )
            throw new ArgumentException(
                "Profile names must be 1-128 characters and cannot contain path characters or end with a dot or space."
            );

        var deviceName = name.Split('.')[0];
        if (
            deviceName.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || deviceName.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || deviceName.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || deviceName.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || deviceName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                && deviceName.Length == 4
                && char.IsDigit(deviceName[3])
            || deviceName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)
                && deviceName.Length == 4
                && char.IsDigit(deviceName[3])
        )
            throw new ArgumentException("That profile name is reserved by Windows.");

        return name;
    }

    private static string ValidateRequiredText(string value, string field, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength)
            throw new ArgumentException($"{field} is required and must be at most {maximumLength} characters.");
        if (value.Any(char.IsControl))
            throw new ArgumentException($"{field} cannot contain control characters.");
        return value;
    }

    private static string ValidateOptionalText(string value, string field, int maximumLength)
    {
        if (value == null)
            return string.Empty;
        if (value.Length > maximumLength || value.Any(char.IsControl))
            throw new ArgumentException(
                $"{field} must be at most {maximumLength} characters and cannot contain control characters."
            );
        return value;
    }

    private static void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
            File.Move(temporaryPath, path, true);
        }
        catch
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }
    }

    private sealed class ProfileCatalog
    {
        public string CustomCss { get; set; } = string.Empty;
        public bool StreamerMode { get; set; }
        public List<ClientEntry> Clients { get; set; } = new();
    }

    private sealed class ClientEntry
    {
        public string Name { get; set; }
        public string InstallPath { get; set; }
        public string Executable { get; set; } = "sro_client.exe";
        public string ClientType { get; set; } = "Vietnam";
        public string Language { get; set; } = ReferenceLanguageDetector.AutoLanguage;
        public bool NavMeshEnabled { get; set; }
        public bool ConsoleKeyEmulation { get; set; }
        public uint ConsoleKeyCode { get; set; } = 123;
        public uint SelectCharacterKeyCode { get; set; } = 0;
        public uint StartBotCurrentAreaKeyCode { get; set; } = 116;
        public uint StartBotKeyCode { get; set; } = 117;
        public uint StopBotKeyCode { get; set; } = 118;
        public List<string> Profiles { get; set; } = new();
    }

    private sealed class AutoLoginAccount
    {
        public string Username { get; set; }
        public string Password { get; set; }
        public string SecondaryPassword { get; set; }
        public byte Channel { get; set; } = 1;
        public string Servername { get; set; }
        public string SelectedCharacter { get; set; }
        public List<string> Characters { get; set; } = new();
    }
}

internal sealed class ClientPathMissingException : Exception
{
    public ClientPathMissingException(string clientName, string installPath)
        : base($"Client '{clientName}' path does not exist: '{installPath}'. Enter a new path.")
    {
        ClientName = clientName;
        InstallPath = installPath;
    }

    public string ClientName { get; }
    public string InstallPath { get; }
}
