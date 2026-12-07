using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Objects.Party;

namespace RSBot.Party
{
    public class PartyManager
    {
        public PartyManager()
        {
            SubscribeEvents();
        }

        private void SubscribeEvents()
        {
            EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);
            EventManager.SubscribeEvent("OnDeletePartyEntry", new Action<uint, bool>(HandleMatchingEntryDeleted));
            EventManager.SubscribeEvent("OnPartyMemberLeave", new Action<PartyMember>(HandlePartyMemberRemoved));
            EventManager.SubscribeEvent("OnPartyMemberBanned", new Action<PartyMember>(HandlePartyMemberRemoved));
            EventManager.SubscribeEvent("OnPartyDismiss", HandlePartyDismissed);
            EventManager.SubscribeEvent("OnAgentServerDisconnected", HandleAgentDisconnected);
        }

        private async void OnEnterGame()
        {
            await Task.Delay(5000);
            TryAutoReform();
        }

        private static void HandlePartyMemberRemoved(PartyMember member)
        {
            var party = Game.Party;
            var memberCount = party?.Members?.Count;
            if (memberCount > 0 && memberCount < party.Settings.MaxMember)
                TryAutoReform();
        }

        private static void HandlePartyDismissed()
        {
            Bundle.Container.PartyMatching?.ResetEntry(allowAutoReform: true);
        }

        private static void HandleAgentDisconnected()
        {
            Bundle.Container.PartyMatching?.ResetEntry(allowAutoReform: false);
        }

        private static void HandleMatchingEntryDeleted(uint _, bool allowAutoReform)
        {
            if (allowAutoReform)
                TryAutoReform();
        }

        private static void TryAutoReform()
        {
            Bundle.Container.PartyMatching?.TryAutoReform();
        }

        public static string[] GetBuffingGroups()
        {
            return PlayerConfig.Profile.Party.Buffing.Groups.ToArray();
        }

        public static void SaveBuffingGroups(IEnumerable<string> buffs)
        {
            PlayerConfig.Profile.Party.Buffing.Groups.Clear();
            PlayerConfig.Profile.Party.Buffing.Groups.AddRange(buffs);
            PlayerConfig.Save();
        }

        public static string GetBuffingMembers()
        {
            return PlayerConfig.Profile.Party.Buffing.Members;
        }

        public static void SaveBuffingPartyMembers(string members)
        {
            PlayerConfig.Profile.Party.Buffing.Members = members;
            PlayerConfig.Save();

            EventManager.FireEvent("OnPartyBuffSettingsChanged");
        }

        public static void SaveAutoPartyPlayerList(IEnumerable<string> players)
        {
            PlayerConfig.Profile.Party.AutoPartyList.Clear();
            PlayerConfig.Profile.Party.AutoPartyList.AddRange(players);
            PlayerConfig.Save();

            Bundle.Container.Refresh();
        }

        public static void SaveCommandPlayersList(IEnumerable<string> players)
        {
            PlayerConfig.Profile.Party.CommandAllowedPlayers.Clear();
            PlayerConfig.Profile.Party.CommandAllowedPlayers.AddRange(players);
            PlayerConfig.Save();

            Bundle.Container.Refresh();
        }

        public static string GetSelectedGroup()
        {
            return PlayerConfig.Profile.Party.Buffing.SelectedGroup;
        }

        public static void LeaveParty()
        {
            Game.Party?.Leave();
        }

        public static void SetPartyExpAutoShare(bool enabled)
        {
            PlayerConfig.Profile.Party.ExpAutoShare = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyItemAutoShare(bool enabled)
        {
            PlayerConfig.Profile.Party.ItemAutoShare = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAllowInvites(bool enabled)
        {
            PlayerConfig.Profile.Party.AllowInvitations = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoAcceptInvitesAll(bool enabled)
        {
            PlayerConfig.Profile.Party.AcceptAll = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoAcceptInvitesFromList(bool enabled)
        {
            PlayerConfig.Profile.Party.AcceptFromListOnly = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoInviteAll(bool enabled)
        {
            PlayerConfig.Profile.Party.InviteAll = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoInviteList(bool enabled)
        {
            PlayerConfig.Profile.Party.InviteFromListOnly = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoAcceptAtTrainingPlace(bool enabled)
        {
            PlayerConfig.Profile.Party.AcceptOnlyAtTrainingPlace = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoAcceptIfBotStopped(bool enabled)
        {
            PlayerConfig.Profile.Party.AcceptIfBotStopped = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoLeaveIfMasterNot(bool enabled)
        {
            PlayerConfig.Profile.Party.LeaveIfMasterNotPresent = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoLeaveMaster(string masterName)
        {
            PlayerConfig.Profile.Party.MasterCharacterName = masterName;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyCommandListenFromMaster(bool enabled)
        {
            PlayerConfig.Profile.Party.ListenCommandsFromMaster = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyCommandListenFromList(bool enabled)
        {
            PlayerConfig.Profile.Party.ListenCommandsOnlyFromList = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetFollowMaster(bool enabled)
        {
            PlayerConfig.Profile.Party.AlwaysFollowPartyMaster = enabled;
            PlayerConfig.Save();

            Bundle.Container.Refresh();
        }

        public static void SetPartyAutoJoinByName(bool enabled)
        {
            PlayerConfig.Profile.Party.AutoJoinByName = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoJoinByTitle(bool enabled)
        {
            PlayerConfig.Profile.Party.AutoJoinByTitle = enabled;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoJoinName(string name)
        {
            PlayerConfig.Profile.Party.AutoJoinTargetName = name;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void SetPartyAutoJoinTitle(string title)
        {
            PlayerConfig.Profile.Party.AutoJoinTargetTitle = title;
            PlayerConfig.Save();
            Bundle.Container.AutoParty.Refresh();
        }

        public static void BanishMemberFromParty(string memberName)
        {
            if (Game.Party.IsLeader)
                Game.Party.GetMemberByName(memberName)?.Banish();
        }

        public static void DeletePartyMatchingEntry()
        {
            if (!Game.Ready)
                return;
            Bundle.Container.PartyMatching.Config.AutoReform = false;
            PlayerConfig.Save();
            Bundle.Container.PartyMatching.Delete();
        }
    }
}
