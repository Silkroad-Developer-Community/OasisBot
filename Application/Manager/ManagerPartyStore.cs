using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    private static readonly string[] PartyPurposes = { "Hunting", "Quest", "Trade", "Thief" };

    public static string GetProfileClientName(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (client, existingProfile) = FindProfile(ReadCatalog(), profile);
            if (existingProfile == null)
                throw new KeyNotFoundException($"Profile '{profile}' was not found.");
            return client.Name;
        }
    }

    public static PartyConfigResponse GetPartyConfig(string requestedProfile)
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
                return new PartyConfigResponse();

            var configPath = Path.Combine(profileDirectory, $"{character}.json");
            if (!File.Exists(configPath))
                return new PartyConfigResponse();

            var root = ReadProfileSettings(configPath);
            var partyKey = FindProperty(root, "Party");
            if (partyKey == null || root[partyKey] is not JsonObject party)
                return new PartyConfigResponse();

            return ReadPartyConfig(party);
        }
    }

    public static PartyConfigResponse SavePartyConfig(string requestedProfile, PartyConfigResponse request)
    {
        if (request == null)
            throw new ArgumentException("Party settings are required.");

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
            var party = GetOrCreateObject(root, "Party", configPath);

            var autoPartyList = NormalizeNameList(request.AutoPartyList, "Auto party player list");
            var commandPlayers = NormalizeNameList(request.CommandAllowedPlayers, "Command player list");
            var matching = request.Matching ?? new PartyMatchingConfigResponse();
            var matchingPurpose = NormalizePurpose(matching.Purpose);
            var matchingTitle = ValidateOptionalText(matching.Title, "Party matching title", 128).Trim();
            var levelFrom = Math.Clamp(matching.LevelFrom, 1, 140);
            var levelTo = Math.Clamp(matching.LevelTo, 1, 140);
            if (levelFrom > levelTo)
                throw new ArgumentException("Party matching level from must not be greater than level to.");

            var buffing = NormalizeBuffingConfig(request.Buffing);

            SetProperty(party, "AllowInvitations", JsonValue.Create(request.AllowInvitations));
            SetProperty(party, "AcceptAll", JsonValue.Create(request.AcceptAll));
            SetProperty(party, "AcceptFromListOnly", JsonValue.Create(request.AcceptFromListOnly));
            SetProperty(party, "AcceptIfBotStopped", JsonValue.Create(request.AcceptIfBotStopped));
            SetProperty(party, "AcceptOnlyAtTrainingPlace", JsonValue.Create(request.AcceptOnlyAtTrainingPlace));
            SetProperty(party, "InviteAll", JsonValue.Create(request.InviteAll));
            SetProperty(party, "InviteFromListOnly", JsonValue.Create(request.InviteFromListOnly));
            SetProperty(party, "AutoPartyList", CreateStringArray(autoPartyList));
            SetProperty(party, "ExpAutoShare", JsonValue.Create(request.ExpAutoShare));
            SetProperty(party, "ItemAutoShare", JsonValue.Create(request.ItemAutoShare));
            SetProperty(party, "AutoJoinByName", JsonValue.Create(request.AutoJoinByName));
            SetProperty(
                party,
                "AutoJoinTargetName",
                JsonValue.Create(ValidateOptionalText(request.AutoJoinTargetName, "Auto join name", 128).Trim())
            );
            SetProperty(party, "AutoJoinByTitle", JsonValue.Create(request.AutoJoinByTitle));
            SetProperty(
                party,
                "AutoJoinTargetTitle",
                JsonValue.Create(ValidateOptionalText(request.AutoJoinTargetTitle, "Auto join title", 128).Trim())
            );
            SetProperty(party, "AlwaysFollowPartyMaster", JsonValue.Create(request.AlwaysFollowPartyMaster));
            SetProperty(party, "LeaveIfMasterNotPresent", JsonValue.Create(request.LeaveIfMasterNotPresent));
            SetProperty(
                party,
                "MasterCharacterName",
                JsonValue.Create(ValidateOptionalText(request.MasterCharacterName, "Master character name", 128).Trim())
            );
            SetProperty(party, "ListenCommandsFromMaster", JsonValue.Create(request.ListenCommandsFromMaster));
            SetProperty(party, "ListenCommandsOnlyFromList", JsonValue.Create(request.ListenCommandsOnlyFromList));
            SetProperty(party, "CommandAllowedPlayers", CreateStringArray(commandPlayers));

            var matchingNode = GetOrCreateObject(party, "Matching", configPath);
            SetProperty(matchingNode, "Purpose", JsonValue.Create(matchingPurpose));
            SetProperty(matchingNode, "Title", JsonValue.Create(matchingTitle));
            SetProperty(matchingNode, "AutoReform", JsonValue.Create(matching.AutoReform));
            SetProperty(matchingNode, "AutoAccept", JsonValue.Create(matching.AutoAccept));
            SetProperty(matchingNode, "LevelFrom", JsonValue.Create(levelFrom));
            SetProperty(matchingNode, "LevelTo", JsonValue.Create(levelTo));

            var buffingNode = GetOrCreateObject(party, "Buffing", configPath);
            SetProperty(buffingNode, "SelectedGroup", JsonValue.Create(buffing.SelectedGroup));
            SetProperty(buffingNode, "Groups", CreateStringArray(buffing.Groups));
            SetProperty(buffingNode, "HideLowerSkills", JsonValue.Create(buffing.HideLowerSkills));
            SetProperty(buffingNode, "Members", JsonValue.Create(SerializeBuffingMembers(buffing.Members)));

            WriteAtomic(configPath, root.ToJsonString(JsonOptions));
            return GetPartyConfig(existingProfile);
        }
    }

    public static PartyConfigResponse SavePartyConfigSection(
        string requestedProfile,
        string section,
        PartyConfigResponse request
    )
    {
        if (request == null)
            throw new ArgumentException("Party settings are required.");

        var profile = ValidateProfileName(requestedProfile);
        var current = GetPartyConfig(profile);
        switch ((section ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "general":
                current.AllowInvitations = request.AllowInvitations;
                current.AcceptAll = request.AcceptAll;
                current.AcceptFromListOnly = request.AcceptFromListOnly;
                current.AcceptIfBotStopped = request.AcceptIfBotStopped;
                current.AcceptOnlyAtTrainingPlace = request.AcceptOnlyAtTrainingPlace;
                current.InviteAll = request.InviteAll;
                current.InviteFromListOnly = request.InviteFromListOnly;
                current.AutoPartyList = request.AutoPartyList ?? new List<string>();
                current.ExpAutoShare = request.ExpAutoShare;
                current.ItemAutoShare = request.ItemAutoShare;
                current.AutoJoinByName = request.AutoJoinByName;
                current.AutoJoinTargetName = request.AutoJoinTargetName ?? string.Empty;
                current.AutoJoinByTitle = request.AutoJoinByTitle;
                current.AutoJoinTargetTitle = request.AutoJoinTargetTitle ?? string.Empty;
                current.AlwaysFollowPartyMaster = request.AlwaysFollowPartyMaster;
                current.LeaveIfMasterNotPresent = request.LeaveIfMasterNotPresent;
                current.MasterCharacterName = request.MasterCharacterName ?? string.Empty;
                current.ListenCommandsFromMaster = request.ListenCommandsFromMaster;
                current.ListenCommandsOnlyFromList = request.ListenCommandsOnlyFromList;
                current.CommandAllowedPlayers = request.CommandAllowedPlayers ?? new List<string>();
                break;
            case "matching":
                current.Matching = request.Matching ?? new PartyMatchingConfigResponse();
                break;
            case "buffing":
                current.Buffing = request.Buffing ?? new PartyBuffingConfigResponse();
                break;
            default:
                throw new ArgumentException($"Unknown party config section '{section}'.");
        }

        return SavePartyConfig(profile, current);
    }

    private static PartyConfigResponse ReadPartyConfig(JsonObject party)
    {
        var config = new PartyConfigResponse
        {
            AllowInvitations = ReadBooleanProperty(party, "AllowInvitations", true),
            AcceptAll = ReadBooleanProperty(party, "AcceptAll"),
            AcceptFromListOnly = ReadBooleanProperty(party, "AcceptFromListOnly"),
            AcceptIfBotStopped = ReadBooleanProperty(party, "AcceptIfBotStopped", true),
            AcceptOnlyAtTrainingPlace = ReadBooleanProperty(party, "AcceptOnlyAtTrainingPlace"),
            InviteAll = ReadBooleanProperty(party, "InviteAll"),
            InviteFromListOnly = ReadBooleanProperty(party, "InviteFromListOnly"),
            AutoPartyList = ReadStringList(party, "AutoPartyList"),
            ExpAutoShare = ReadBooleanProperty(party, "ExpAutoShare", true),
            ItemAutoShare = ReadBooleanProperty(party, "ItemAutoShare", true),
            AutoJoinByName = ReadBooleanProperty(party, "AutoJoinByName"),
            AutoJoinTargetName = ReadOptionalString(party, "AutoJoinTargetName"),
            AutoJoinByTitle = ReadBooleanProperty(party, "AutoJoinByTitle"),
            AutoJoinTargetTitle = ReadOptionalString(party, "AutoJoinTargetTitle"),
            AlwaysFollowPartyMaster = ReadBooleanProperty(party, "AlwaysFollowPartyMaster"),
            LeaveIfMasterNotPresent = ReadBooleanProperty(party, "LeaveIfMasterNotPresent"),
            MasterCharacterName = ReadOptionalString(party, "MasterCharacterName"),
            ListenCommandsFromMaster = ReadBooleanProperty(party, "ListenCommandsFromMaster"),
            ListenCommandsOnlyFromList = ReadBooleanProperty(party, "ListenCommandsOnlyFromList"),
            CommandAllowedPlayers = ReadStringList(party, "CommandAllowedPlayers"),
        };

        var matchingKey = FindProperty(party, "Matching");
        if (matchingKey != null && party[matchingKey] is JsonObject matching)
        {
            config.Matching = new PartyMatchingConfigResponse
            {
                Purpose = NormalizePurpose(ReadOptionalString(matching, "Purpose")),
                Title = ReadOptionalString(matching, "Title"),
                AutoReform = ReadBooleanProperty(matching, "AutoReform"),
                AutoAccept = ReadBooleanProperty(matching, "AutoAccept", true),
                LevelFrom = Math.Clamp(ReadIntProperty(matching, "LevelFrom", 1), 1, 140),
                LevelTo = Math.Clamp(ReadIntProperty(matching, "LevelTo", 140), 1, 140),
            };
        }

        var buffingKey = FindProperty(party, "Buffing");
        if (buffingKey != null && party[buffingKey] is JsonObject buffing)
            config.Buffing = ReadBuffingConfig(buffing);

        return config;
    }

    private static PartyBuffingConfigResponse ReadBuffingConfig(JsonObject buffing)
    {
        var groups = ReadStringList(buffing, "Groups")
            .Select(TrimToken)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (groups.Count == 0)
            groups.Add("Default");

        var selectedGroup = TrimToken(ReadOptionalString(buffing, "SelectedGroup"));
        if (!groups.Contains(selectedGroup, StringComparer.OrdinalIgnoreCase))
            selectedGroup = groups[0];

        var members = new List<PartyBuffingMemberResponse>();
        var serializedMembers = ReadOptionalString(buffing, "Members");
        foreach (
            var entry in serializedMembers.Split(
                ';',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            var parts = entry.Split(':', 3);
            if (parts.Length != 3)
                continue;

            var name = TrimToken(parts[0]);
            var group = TrimToken(parts[1]);
            if (name.Length == 0)
                continue;
            if (group.Length == 0)
                group = selectedGroup;
            if (!groups.Contains(group, StringComparer.OrdinalIgnoreCase))
                groups.Add(group);

            var buffs = parts[2]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value => uint.TryParse(value, out var parsed) ? parsed : 0)
                .Where(value => value > 0)
                .Distinct()
                .ToList();

            members.Add(
                new PartyBuffingMemberResponse
                {
                    Name = name,
                    Group = group,
                    Buffs = buffs,
                }
            );
        }

        return new PartyBuffingConfigResponse
        {
            SelectedGroup = selectedGroup,
            Groups = groups,
            HideLowerSkills = ReadBooleanProperty(buffing, "HideLowerSkills", true),
            Members = members,
        };
    }

    private static PartyBuffingConfigResponse NormalizeBuffingConfig(PartyBuffingConfigResponse request)
    {
        var source = request ?? new PartyBuffingConfigResponse();
        var groups = new List<string>();
        foreach (var group in source.Groups ?? new List<string>())
        {
            var token = TrimToken(group);
            if (token.Length == 0 || groups.Contains(token, StringComparer.OrdinalIgnoreCase))
                continue;
            if (token.Length > 64)
                throw new ArgumentException("Buffing group names must be at most 64 characters.");
            groups.Add(token);
            if (groups.Count >= 64)
                break;
        }
        if (groups.Count == 0)
            groups.Add("Default");

        var selectedGroup = TrimToken(source.SelectedGroup);
        if (!groups.Contains(selectedGroup, StringComparer.OrdinalIgnoreCase))
            selectedGroup = groups[0];

        var members = new List<PartyBuffingMemberResponse>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in source.Members ?? new List<PartyBuffingMemberResponse>())
        {
            if (member == null)
                continue;

            var name = ValidateOptionalText(member.Name, "Buffing member name", 128).Trim();
            if (name.Length == 0)
                continue;
            if (name.Contains(':') || name.Contains(';'))
                throw new ArgumentException("Buffing member names cannot contain ':' or ';'.");
            if (!seenNames.Add(name))
                continue;

            var group = TrimToken(member.Group);
            if (group.Length == 0)
                group = selectedGroup;
            if (group.Length > 64)
                throw new ArgumentException("Buffing group names must be at most 64 characters.");
            if (group.Contains(':') || group.Contains(';'))
                throw new ArgumentException("Buffing group names cannot contain ':' or ';'.");
            if (!groups.Contains(group, StringComparer.OrdinalIgnoreCase))
                groups.Add(group);

            var buffs = (member.Buffs ?? new List<uint>()).Where(value => value > 0).Distinct().ToList();
            members.Add(
                new PartyBuffingMemberResponse
                {
                    Name = name,
                    Group = group,
                    Buffs = buffs,
                }
            );
            if (members.Count >= 128)
                break;
        }

        return new PartyBuffingConfigResponse
        {
            SelectedGroup = selectedGroup,
            Groups = groups,
            HideLowerSkills = source.HideLowerSkills,
            Members = members,
        };
    }

    private static string SerializeBuffingMembers(List<PartyBuffingMemberResponse> members)
    {
        return string.Concat(
            members.Select(member =>
                $"{member.Name}:{member.Group}:{string.Join(",", member.Buffs ?? new List<uint>())};"
            )
        );
    }

    private static string NormalizePurpose(string purpose)
    {
        if (string.IsNullOrWhiteSpace(purpose))
            return "Hunting";

        var match = PartyPurposes.FirstOrDefault(value =>
            value.Equals(purpose.Trim(), StringComparison.OrdinalIgnoreCase)
        );
        if (match != null)
            return match;

        if (int.TryParse(purpose, out var numeric) && numeric >= 0 && numeric < PartyPurposes.Length)
            return PartyPurposes[numeric];

        return "Hunting";
    }

    private static List<string> NormalizeNameList(IEnumerable<string> values, string field)
    {
        var result = new List<string>();
        foreach (var value in values ?? Array.Empty<string>())
        {
            var name = ValidateOptionalText(value, field, 128).Trim();
            if (name.Length == 0)
                continue;
            if (result.Contains(name, StringComparer.OrdinalIgnoreCase))
                continue;
            result.Add(name);
            if (result.Count >= 128)
                break;
        }

        return result;
    }

    private static string TrimToken(string value)
    {
        return (value ?? string.Empty).Trim();
    }

    private static string ReadOptionalString(JsonObject value, string name)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] == null)
            return string.Empty;

        if (value[property] is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var result))
            return result ?? string.Empty;
        return string.Empty;
    }

    private static List<string> ReadStringList(JsonObject value, string name)
    {
        var property = FindProperty(value, name);
        if (property == null || value[property] is not JsonArray array)
            return new List<string>();

        var result = new List<string>();
        foreach (var node in array)
        {
            if (node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
            {
                var trimmed = TrimToken(text);
                if (trimmed.Length > 0 && !result.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    result.Add(trimmed);
            }
        }

        return result;
    }
}
