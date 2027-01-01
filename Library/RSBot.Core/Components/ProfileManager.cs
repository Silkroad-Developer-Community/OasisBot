using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RSBot.Core.Components;

public class ProfileManager
{
    private static readonly Config<ProfileCatalog> _config;
    private static string _selectedProfile = string.Empty;

    static ProfileManager()
    {
        _config = new Config<ProfileCatalog>(GetProfileConfigFileName());
        _config.Load();
        EnsureCatalog();
    }

    private static ProfileCatalog Catalog
    {
        get
        {
            _config.Data ??= new ProfileCatalog();
            return _config.Data;
        }
    }

    private static void EnsureCatalog()
    {
        Catalog.Clients ??= new List<ClientEntry>();
        foreach (var client in Catalog.Clients)
        {
            client.Name ??= string.Empty;
            client.InstallPath ??= string.Empty;
            client.Executable ??= "sro_client.exe";
            client.Language ??= "auto";
            if (client.ConsoleKeyCode == 0)
                client.ConsoleKeyCode = 123;
            client.Profiles ??= new List<string>();
        }
    }

    /// <summary>
    ///     Get all profile identifiers across every configured client.
    /// </summary>
    public static string[] Profiles =>
        Catalog
            .Clients.SelectMany(client => client.Profiles ?? new List<string>())
            .Where(profile => !string.IsNullOrWhiteSpace(profile))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    ///     If the selected profile loaded via program args <c>true</c>; otherwise <c>false</c>.
    /// </summary>
    public static bool IsProfileLoadedByArgs { get; set; }

    /// <summary>
    ///     The selected character
    /// </summary>
    public static string SelectedCharacter { get; set; }

    /// <summary>
    ///     The selected account
    /// </summary>
    public static string SelectedAccount { get; set; }

    /// <summary>
    ///     The runtime selected profile. This is not persisted in Profiles.json; the manager
    ///     passes it to each worker process.
    /// </summary>
    public static string SelectedProfile => _selectedProfile;

    /// <summary>
    ///     Set the runtime selected profile.
    /// </summary>
    public static void SetSelectedProfile(string profile)
    {
        if (!ProfileExists(profile))
            throw new KeyNotFoundException($"Profile '{profile}' was not found in Profiles.json.");

        _selectedProfile = ResolveExistingProfileName(profile);
    }

    /// <summary>
    ///     Is profile exists <c>true</c>; otherwise <c>false</c>
    /// </summary>
    public static bool ProfileExists(string profile)
    {
        return !string.IsNullOrWhiteSpace(profile) && FindClientForProfile(profile) != null;
    }

    public static ClientEntry FindClientForProfile(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile))
            return null;

        EnsureCatalog();
        return Catalog.Clients.FirstOrDefault(client =>
            (client.Profiles ?? new List<string>()).Any(existing =>
                existing.Equals(profile, StringComparison.OrdinalIgnoreCase)
            )
        );
    }

    public static ClientEntry GetClientForProfile(string profile)
    {
        return FindClientForProfile(profile)
            ?? throw new KeyNotFoundException($"Profile '{profile}' was not found in Profiles.json.");
    }

    public static ClientEntry FindClient(string clientName)
    {
        if (string.IsNullOrWhiteSpace(clientName))
            return null;

        EnsureCatalog();
        return Catalog.Clients.FirstOrDefault(client =>
            client.Name.Equals(clientName, StringComparison.OrdinalIgnoreCase)
        );
    }

    public static string GetClientInstallPath(string profileName)
    {
        return GetClientForProfile(profileName).InstallPath;
    }

    public static string GetClientExecutable(string profileName)
    {
        return GetClientForProfile(profileName).Executable;
    }

    public static GameClientType GetClientType(string profileName)
    {
        return GetClientForProfile(profileName).ClientType;
    }

    public static string GetClientLanguage(string profileName)
    {
        return GetClientForProfile(profileName).Language;
    }

    public static void ChangeClientPath(string profileName, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A client path is required.", nameof(path));

        var client = GetClientForProfile(profileName);
        var fullPath = Path.GetFullPath(path);
        if (Directory.Exists(fullPath))
        {
            client.InstallPath = Path.TrimEndingDirectorySeparator(fullPath);
        }
        else
        {
            client.InstallPath = Path.GetDirectoryName(fullPath) ?? string.Empty;
            client.Executable = Path.GetFileName(fullPath);
        }

        Save();
    }

    public static void Save()
    {
        EnsureCatalog();
        _config.Save();
    }

    public static void Reload()
    {
        _config.Load();
        EnsureCatalog();
    }

    /// <summary>
    ///     Get profile config file name
    /// </summary>
    public static string GetProfileConfigFileName()
    {
        return Path.Combine(Kernel.BasePath, "User", "Profiles.json");
    }

    public static string GetProfileDirectory(string profileName)
    {
        var client = GetClientForProfile(profileName);
        if (string.IsNullOrWhiteSpace(client.InstallPath))
            throw new InvalidOperationException(
                $"Client '{client.Name}' for profile '{profileName}' has no configured install path."
            );

        return Path.Combine(Kernel.BasePath, "User", GetClientDirectoryName(client), profileName.Trim());
    }

    public static string GetClientDirectoryName(ClientEntry client)
    {
        return UserLogPaths.Sanitize(client.Name);
    }

    public static string GetProfileFile(string profileName)
    {
        return Path.Combine(GetProfileDirectory(profileName), "#profile.json");
    }

    public static string GetAutoLoginFile(string profileName)
    {
        return Path.Combine(GetProfileDirectory(profileName), "#autologin.json");
    }

    public static string GetCharacterConfigFile(string profileName, string characterName)
    {
        return Path.Combine(GetProfileDirectory(profileName), $"{characterName}.json");
    }

    private static string ResolveExistingProfileName(string profile)
    {
        var client = GetClientForProfile(profile);
        return client.Profiles.First(existing => existing.Equals(profile, StringComparison.OrdinalIgnoreCase));
    }

    public class ProfileCatalog
    {
        public List<ClientEntry> Clients { get; set; } = new();
    }

    public class ClientEntry
    {
        public string Name { get; set; } = string.Empty;
        public string InstallPath { get; set; } = string.Empty;
        public string Executable { get; set; } = "sro_client.exe";
        public GameClientType ClientType { get; set; } = GameClientType.Vietnam;
        public string Language { get; set; } = "auto";
        public bool ConsoleKeyEmulation { get; set; }
        public uint ConsoleKeyCode { get; set; } = 123;
        public uint SelectCharacterKeyCode { get; set; } = 0;
        public uint StartBotCurrentAreaKeyCode { get; set; } = 116;
        public uint StartBotKeyCode { get; set; } = 117;
        public uint StopBotKeyCode { get; set; } = 118;
        public List<string> Profiles { get; set; } = new();
    }
}
