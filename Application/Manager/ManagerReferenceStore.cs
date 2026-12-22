using System;
using RSBot.Core;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static GameClientType GetProfileClientType(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var (client, existingProfile) = FindProfile(catalog, profile);
            if (existingProfile == null)
                throw new System.Collections.Generic.KeyNotFoundException($"Profile '{profile}' was not found.");

            if (Enum.TryParse<GameClientType>(client.ClientType, true, out var clientType))
                return clientType;
            return GameClientType.Vietnam;
        }
    }
}
