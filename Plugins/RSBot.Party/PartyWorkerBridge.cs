using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.Plugins;
using RSBot.Party.Bundle;
using RSBot.Party.Bundle.PartyMatching.Objects;

namespace RSBot.Party
{
    internal static class PartyWorkerBridge
    {
        private static readonly string[] Commands =
        {
            "party-state",
            "party-reload-config",
            "party-invite",
            "party-invite-accept",
            "party-invite-refuse",
            "party-leave",
            "party-banish",
            "party-matching-create",
            "party-matching-change",
            "party-matching-delete",
            "party-matching-join",
            "party-matching-list",
        };

        public static bool CanHandle(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return false;

            var name = command.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
            return Commands.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public static Task<WorkerCommandResult> HandleAsync(string command, CancellationToken cancellationToken)
        {
            try
            {
                return Task.FromResult(Handle(command));
            }
            catch (Exception exception)
            {
                return Task.FromResult(Fail(exception.Message));
            }
        }

        private static WorkerCommandResult Handle(string command)
        {
            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var name = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;

            switch (name)
            {
                case "party-state":
                    return Success(CreateState(parts.Length > 1 ? parts[1].ToLowerInvariant() : "all"));
                case "party-reload-config":
                    return ReloadConfig();
                case "party-invite":
                    if (parts.Length < 2 || !uint.TryParse(parts[1], out var targetId) || targetId == 0)
                        return Fail("A valid nearby or local player is required.");
                    if (!RequireReady(out var inviteError))
                        return Fail(inviteError);
                    if (!Game.Party.CanInvite)
                        return Fail("You cannot invite players in the current party.");
                    if (!Game.Party.IsInParty)
                        Game.Party.Settings = new PartySettings(
                            PlayerConfig.Profile.Party.ExpAutoShare,
                            PlayerConfig.Profile.Party.ItemAutoShare,
                            PlayerConfig.Profile.Party.AllowInvitations
                        );
                    Game.Party.Invite(targetId);
                    return Success();
                case "party-invite-accept":
                    return RespondToInvite(accept: true);
                case "party-invite-refuse":
                    return RespondToInvite(accept: false);
                case "party-leave":
                    if (!RequireReady(out var leaveError))
                        return Fail(leaveError);
                    if (!Game.Party.IsInParty)
                        return Fail("The character is not in a party.");
                    Game.Party.Leave();
                    return Success();
                case "party-banish":
                    if (parts.Length < 2 || !uint.TryParse(parts[1], out var memberId) || memberId == 0)
                        return Fail("A valid party member is required.");
                    if (!RequireReady(out var banishError))
                        return Fail(banishError);
                    if (!Game.Party.IsLeader)
                        return Fail("Only the party leader can banish members.");
                    var member = Game.Party.Members?.FirstOrDefault(item => item.MemberId == memberId);
                    if (member == null)
                        return Fail("The party member was not found.");
                    member.Banish();
                    return Success();
                case "party-matching-create":
                    if (!RequireReady(out var createError))
                        return Fail(createError);
                    if (Container.PartyMatching == null)
                        return Fail("Party matching is not initialized.");
                    if (Container.PartyMatching.HasMatchingEntry)
                        return Fail("A party matching listing already exists.");
                    if (!Container.PartyMatching.Create())
                        return Fail("The server did not accept the party listing.");
                    return Success();
                case "party-matching-change":
                    if (!RequireReady(out var changeError))
                        return Fail(changeError);
                    if (Container.PartyMatching == null)
                        return Fail("Party matching is not initialized.");
                    if (!Container.PartyMatching.HasMatchingEntry)
                        return Fail("There is no active party listing to update.");
                    if (!Container.PartyMatching.Change())
                        return Fail("The server did not accept the party listing update.");
                    return Success();
                case "party-matching-delete":
                    if (!RequireReady(out var deleteError))
                        return Fail(deleteError);
                    if (Container.PartyMatching == null)
                        return Fail("Party matching is not initialized.");
                    if (!Container.PartyMatching.HasMatchingEntry)
                        return Fail("There is no active party listing to delete.");
                    Container.PartyMatching.Delete();
                    return Success();
                case "party-matching-join":
                    if (parts.Length < 2 || !uint.TryParse(parts[1], out var listingId) || listingId == 0)
                        return Fail("A valid party listing is required.");
                    if (!RequireReady(out var joinError))
                        return Fail(joinError);
                    if (Container.PartyMatching == null)
                        return Fail("Party matching is not initialized.");
                    return Container.PartyMatching.Join(listingId)
                        ? Success()
                        : Fail("The party did not accept the join request.");
                case "party-matching-list":
                    if (!RequireReady(out var listError))
                        return Fail(listError);
                    if (Container.PartyMatching == null)
                        return Fail("Party matching is not initialized.");
                    var page = 0;
                    if (parts.Length > 1 && (!int.TryParse(parts[1], out page) || page < 0 || page > 255))
                        return Fail("The party list page is invalid.");
                    var list = Container.PartyMatching.RequestPartyList(
                        (byte)page,
                        allowFallback: true,
                        retryRejectedPage: true
                    );
                    if (list == null)
                        return Fail("The server did not return the party list.");
                    return Success(
                        new
                        {
                            Page = list.Page,
                            PageCount = list.PageCount,
                            Parties = (list.Parties ?? new List<PartyEntry>())
                                .Select(entry => new
                                {
                                    Id = entry.Id,
                                    Leader = entry.Leader ?? string.Empty,
                                    Race = CharacterAppearance.GetRaceName(entry.Race),
                                    MemberCount = (int)entry.MemberCount,
                                    ExperienceAutoShare = entry.Settings?.ExperienceAutoShare ?? false,
                                    ItemAutoShare = entry.Settings?.ItemAutoShare ?? false,
                                    AllowInvitation = entry.Settings?.AllowInvitation ?? false,
                                    Purpose = entry.Purpose.ToString(),
                                    MinLevel = (int)entry.MinLevel,
                                    MaxLevel = (int)entry.MaxLevel,
                                    Title = entry.Title ?? string.Empty,
                                })
                                .ToArray(),
                        }
                    );
                default:
                    return Fail("Unknown party command.");
            }
        }

        private static WorkerCommandResult ReloadConfig()
        {
            if (!Game.Ready || Game.Player == null)
                return Fail("The session is not connected to a character.");

            PlayerConfig.Load(Game.Player.Name);
            EventManager.FireEvent("OnPartyBuffSettingsChanged");
            Container.Refresh();
            EventManager.FireEvent("OnSavePlayerConfig");
            return Success();
        }

        private static WorkerCommandResult RespondToInvite(bool accept)
        {
            var request = Game.AcceptanceRequest;
            if (
                request == null
                || (request.Type != InviteRequestType.Party1 && request.Type != InviteRequestType.Party2)
            )
                return Fail("There is no pending party invitation.");

            if (accept)
                request.Accept();
            else
                request.Refuse();
            return Success();
        }

        private static bool RequireReady(out string error)
        {
            if (!Game.Ready || Game.Player == null)
            {
                error = "The session is not connected to a character.";
                return false;
            }

            error = null;
            return true;
        }

        private static object CreateState(string section = "all")
        {
            var includeNearby = section == "all" || section == "general" || section == "buffing";
            var includeBuffSkills = section == "all" || section == "buffing";
            var player = Game.Player;
            var ready = Game.Ready && player != null;
            var party = Game.Party;
            var inParty = ready && party != null && party.IsInParty;
            var settings = inParty && party.Settings != null ? party.Settings : null;

            var members = new List<object>();
            if (inParty)
            {
                List<PartyMember> memberList;
                lock (party.Members)
                    memberList = party.Members.ToList();

                foreach (var member in memberList)
                {
                    if (member == null)
                        continue;

                    var isLeader = party.Leader != null && party.Leader.MemberId == member.MemberId;
                    var isSelf =
                        !string.IsNullOrWhiteSpace(player.Name)
                        && string.Equals(member.Name, player.Name, StringComparison.OrdinalIgnoreCase);
                    var hp = ((member.HealthMana >> 4) & 0x0F) * 10;
                    var mp = (member.HealthMana & 0x0F) * 10;

                    members.Add(
                        new
                        {
                            member.MemberId,
                            member.Name,
                            member.Level,
                            Guild = member.Guild ?? string.Empty,
                            HpPercent = hp,
                            MpPercent = mp,
                            IsLeader = isLeader,
                            IsSelf = isSelf,
                            Masteries = new[] { GetMasteryName(member.MasteryId1), GetMasteryName(member.MasteryId2) }
                                .Where(value => !string.IsNullOrWhiteSpace(value))
                                .Distinct()
                                .ToArray(),
                        }
                    );
                }
            }

            object pendingInvite = null;
            var request = Game.AcceptanceRequest;
            if (
                request != null
                && (request.Type == InviteRequestType.Party1 || request.Type == InviteRequestType.Party2)
            )
            {
                var inviter = request.Player;
                var inviterLevel = 0;
                if (inviter != null)
                {
                    var partyMember = party?.GetMemberByName(inviter.Name);
                    inviterLevel = partyMember != null ? partyMember.Level : inviter.Record?.Level ?? 0;
                }

                pendingInvite = new
                {
                    Type = request.Type.ToString(),
                    request.PlayerUniqueId,
                    Name = inviter?.Name ?? string.Empty,
                    Level = (int)inviterLevel,
                    Race = inviter != null ? CharacterAppearance.GetRace(inviter.Id) : string.Empty,
                    Portrait = inviter != null ? CharacterAppearance.GetPortraitFile(inviter.Id) : null,
                    ExperienceAutoShare = request.Settings?.ExperienceAutoShare ?? false,
                    ItemAutoShare = request.Settings?.ItemAutoShare ?? false,
                    AllowInvitation = request.Settings?.AllowInvitation ?? false,
                };
            }

            var nearbyPlayers = new List<object>();
            if (ready && includeNearby)
            {
                if (SpawnManager.TryGetEntities<SpawnedPlayer>(out var spawnedPlayers))
                {
                    foreach (var spawned in spawnedPlayers.OrderBy(item => item?.Name).ToList())
                    {
                        if (spawned == null || string.IsNullOrWhiteSpace(spawned.Name))
                            continue;
                        if (string.Equals(spawned.Name, player.Name, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var member = inParty ? party.GetMemberByName(spawned.Name) : null;
                        var distance = 0.0;
                        try
                        {
                            distance = Math.Round(spawned.DistanceToPlayer, 1);
                        }
                        catch
                        {
                            // The player may disappear while we are building the snapshot.
                        }

                        nearbyPlayers.Add(
                            new
                            {
                                Name = spawned.Name,
                                UniqueId = spawned.UniqueId,
                                Level = member != null ? (int)member.Level : (int)(spawned.Record?.Level ?? 0),
                                Race = CharacterAppearance.GetRace(spawned.Id),
                                Portrait = CharacterAppearance.GetPortraitFile(spawned.Id),
                                InParty = member != null,
                                Distance = distance,
                            }
                        );
                    }
                }
            }

            var skills = new List<object>();
            if (ready && includeBuffSkills)
            {
                var masteryNames = new Dictionary<uint, string>();
                foreach (var mastery in player.Skills.Masteries)
                {
                    var masteryName = mastery.Record?.Name ?? mastery.Id.ToString();
                    masteryNames[mastery.Id] = masteryName;
                }
                masteryNames[0] = "Ability";

                var seenSkillIds = new HashSet<uint>();
                player.TryGetAbilitySkills(out var abilitySkills);
                foreach (var skill in player.Skills.KnownSkills.Concat(abilitySkills))
                {
                    if (
                        skill?.Record == null
                        || !skill.Enabled
                        || skill.IsPassive
                        || skill.IsAttack
                        || skill.IsImbue
                        || !seenSkillIds.Add(skill.Id)
                    )
                        continue;

                    var masteryId = (uint)Math.Max(skill.Record.ReqCommon_Mastery1, 0);
                    if (!masteryNames.TryGetValue(masteryId, out var masteryName))
                        masteryName = masteryId == 0 ? "Ability" : masteryId.ToString();

                    var isLowLevel = false;
                    try
                    {
                        isLowLevel = skill.IsLowLevel();
                    }
                    catch
                    {
                        // Low-level detection is best effort.
                    }

                    skills.Add(
                        new
                        {
                            skill.Id,
                            Name = skill.Record.GetRealName(),
                            Level = skill.Record.Basic_Level,
                            MasteryId = masteryId,
                            MasteryName = masteryName,
                            GroupId = skill.Record.GroupID,
                            BasicGroup = skill.Record.Basic_Group,
                            SkillTab = skill.Record.UI_SkillTab,
                            SkillPage = skill.Record.UI_SkillPage,
                            SkillColumn = skill.Record.UI_SkillColumn,
                            SkillRow = skill.Record.UI_SkillRow,
                            IsLowLevel = isLowLevel,
                            IconFile = skill.Record.UI_IconFile,
                        }
                    );
                }
            }

            var profileParty = PlayerConfig.Profile?.Party;
            var expAutoShare = settings?.ExperienceAutoShare ?? profileParty?.ExpAutoShare ?? true;
            var itemAutoShare = settings?.ItemAutoShare ?? profileParty?.ItemAutoShare ?? true;
            return new
            {
                Ready = ready,
                Character = ready
                    ? new
                    {
                        player.Name,
                        Level = (int)player.Level,
                        Race = CharacterAppearance.GetRace(player.Id),
                        player.UniqueId,
                        Portrait = CharacterAppearance.GetPortraitFile(player.Id),
                    }
                    : null,
                InParty = inParty,
                IsLeader = inParty && party.IsLeader,
                LeaderName = inParty ? party.Leader?.Name ?? string.Empty : string.Empty,
                MaxMembers = expAutoShare || itemAutoShare ? 8 : 4,
                PartyType = settings != null ? (int)settings.GetPartyType() : 0,
                Settings = new
                {
                    ExperienceAutoShare = expAutoShare,
                    ItemAutoShare = itemAutoShare,
                    AllowInvitation = settings?.AllowInvitation ?? profileParty?.AllowInvitations ?? true,
                },
                Members = members.ToArray(),
                PendingInvite = pendingInvite,
                NearbyPlayers = nearbyPlayers.ToArray(),
                BuffSkills = skills.ToArray(),
                Matching = new
                {
                    HasEntry = Container.PartyMatching?.HasMatchingEntry == true,
                    Id = Container.PartyMatching?.Id ?? 0,
                },
            };
        }

        private static string GetMasteryName(uint masteryId)
        {
            if (masteryId == 0)
                return "Ability";

            try
            {
                return Game.ReferenceManager?.GetRefSkillMastery(masteryId)?.Name ?? masteryId.ToString();
            }
            catch
            {
                return masteryId.ToString();
            }
        }

        private static WorkerCommandResult Success(object data = null)
        {
            return new WorkerCommandResult { Success = true, Data = data };
        }

        private static WorkerCommandResult Fail(string error)
        {
            return new WorkerCommandResult { Success = false, Error = error };
        }
    }
}
