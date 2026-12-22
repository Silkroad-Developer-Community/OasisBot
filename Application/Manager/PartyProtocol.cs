using System;
using System.Collections.Generic;
using System.Text.Json;

namespace RSBot.Manager;

internal sealed class PartyViewResponse
{
    public string Profile { get; set; }
    public PartyConfigResponse Config { get; set; } = new();
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string StateError { get; set; }
    public PartyPlayerResponse[] LocalPlayers { get; set; } = Array.Empty<PartyPlayerResponse>();
}

internal sealed class PartyPlayerResponse
{
    public string Name { get; set; } = string.Empty;
    public uint UniqueId { get; set; }
    public int Level { get; set; }
    public string Race { get; set; } = string.Empty;
    public string Portrait { get; set; }
    public bool IsLocal { get; set; }
    public bool InParty { get; set; }
    public double Distance { get; set; }
}

internal sealed class PartyConfigResponse
{
    public bool AllowInvitations { get; set; } = true;
    public bool AcceptAll { get; set; }
    public bool AcceptFromListOnly { get; set; }
    public bool AcceptIfBotStopped { get; set; } = true;
    public bool AcceptOnlyAtTrainingPlace { get; set; }
    public bool InviteAll { get; set; }
    public bool InviteFromListOnly { get; set; }
    public List<string> AutoPartyList { get; set; } = new();
    public PartyMatchingConfigResponse Matching { get; set; } = new();
    public bool ExpAutoShare { get; set; } = true;
    public bool ItemAutoShare { get; set; } = true;
    public bool AutoJoinByName { get; set; }
    public string AutoJoinTargetName { get; set; } = string.Empty;
    public bool AutoJoinByTitle { get; set; }
    public string AutoJoinTargetTitle { get; set; } = string.Empty;
    public bool AlwaysFollowPartyMaster { get; set; }
    public bool LeaveIfMasterNotPresent { get; set; }
    public string MasterCharacterName { get; set; } = string.Empty;
    public bool ListenCommandsFromMaster { get; set; }
    public bool ListenCommandsOnlyFromList { get; set; }
    public List<string> CommandAllowedPlayers { get; set; } = new();
    public PartyBuffingConfigResponse Buffing { get; set; } = new();
}

internal sealed class PartyMatchingConfigResponse
{
    public string Purpose { get; set; } = "Hunting";
    public string Title { get; set; } = "For opening hunting on the silkroad!";
    public bool AutoReform { get; set; }
    public bool AutoAccept { get; set; } = true;
    public int LevelFrom { get; set; } = 1;
    public int LevelTo { get; set; } = 140;
}

internal sealed class PartyBuffingConfigResponse
{
    public string SelectedGroup { get; set; } = "Default";
    public List<string> Groups { get; set; } = new() { "Default" };
    public bool HideLowerSkills { get; set; } = true;
    public List<PartyBuffingMemberResponse> Members { get; set; } = new();
}

internal sealed class PartyBuffingMemberResponse
{
    public string Name { get; set; } = string.Empty;
    public string Group { get; set; } = "Default";
    public List<uint> Buffs { get; set; } = new();
}

internal sealed class PartyInviteRequest
{
    public uint UniqueId { get; set; }
}

internal sealed class PartyInviteRespondRequest
{
    public bool Accept { get; set; }
}

internal sealed class PartyBanishRequest
{
    public uint MemberId { get; set; }
}

internal sealed class PartyMatchingJoinRequest
{
    public uint Id { get; set; }
}
