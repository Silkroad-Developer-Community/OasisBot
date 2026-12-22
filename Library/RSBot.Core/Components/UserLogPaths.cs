using System;
using System.IO;
using System.Text;

namespace RSBot.Core.Components;

public static class UserLogPaths
{
    public static string GetRoot()
    {
        return Path.Combine(Kernel.BasePath, "User", "Logs");
    }

    public static string GetAccountDirectory(string profileName, string characterName = null)
    {
        var client = ProfileManager.GetClientForProfile(profileName);
        if (string.IsNullOrWhiteSpace(client.InstallPath))
            throw new InvalidOperationException(
                $"Client '{client.Name}' for profile '{profileName}' has no configured install path."
            );

        var accountDirectory = Path.Combine(
            GetRoot(),
            ProfileManager.GetClientDirectoryName(client),
            Sanitize(profileName)
        );
        if (string.IsNullOrWhiteSpace(characterName))
            return accountDirectory;

        return Path.Combine(accountDirectory, Sanitize(characterName));
    }

    public static string GetWorkerLogFile(string profileName, string characterName, DateTime timestamp, int processId)
    {
        var characterSegment = string.IsNullOrWhiteSpace(characterName) ? "_no-character" : Sanitize(characterName);
        var client = ProfileManager.GetClientForProfile(profileName);
        var directory = Path.Combine(
            GetRoot(),
            ProfileManager.GetClientDirectoryName(client),
            Sanitize(profileName),
            characterSegment,
            "Workers",
            timestamp.ToString("yyyy-MM-dd")
        );

        return Path.Combine(directory, $"{Sanitize(profileName)}-{timestamp:yyyyMMdd-HHmmss}-{processId}.log");
    }

    public static string Sanitize(string value)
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
}
