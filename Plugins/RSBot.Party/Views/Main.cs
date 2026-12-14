using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.Objects.Party;
using RSBot.Core.Objects.Skill;
using RSBot.Party.Bundle.PartyMatching.Objects;
using SDUI;
using SDUI.Controls;
using Button = SDUI.Controls.Button;
using ListViewExtensions = RSBot.Core.Extensions.ListViewExtensions;

namespace RSBot.Party.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private bool _applySettings = true;
    private int _partyListRequestVersion;
    private byte _partyListPage;
    private byte _partyListPageCount;
    private (byte Page, bool RetryRejectedPage)? _pendingPartyListRequest;
    private bool _partyListRequestInProgress;

    /// <summary>
    ///     The buffing party member list
    /// </summary>
    private List<BuffingPartyMember> _buffings;

    /// <summary>
    ///     The selected buffing group
    /// </summary>
    private ListViewItem _selectedBuffingGroup;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();

        selectedMemberBuffs.SmallImageList = ListViewExtensions.StaticImageList;
        listPartyBuffSkills.SmallImageList = ListViewExtensions.StaticImageList;

        _selectedBuffingGroup = new ListViewItem();
        _buffings = new List<BuffingPartyMember>();
        CheckForIllegalCrossThreadCalls = false;
        cbPartySearchPurpose.SelectedIndex = 0;

        SubscribeEvents();
    }

    /// <summary>
    ///     Translated No Guild Text
    /// </summary>
    private string _noGuildText => LanguageManager.GetLang("NoGuild");

    private string _none => LanguageManager.GetLang("none");

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnCreatePartyEntry", OnCreatePartyEntry);
        EventManager.SubscribeEvent("OnChangePartyEntry", OnChangePartyEntry);
        EventManager.SubscribeEvent("OnDeletePartyEntry", new Action<uint, bool>(OnDeletePartyEntry));
        EventManager.SubscribeEvent("OnPartyData", OnPartyData);
        EventManager.SubscribeEvent("OnPartyMemberJoin", new Action<PartyMember>(OnPartyMemberJoin));
        EventManager.SubscribeEvent("OnPartyMemberLeave", new Action<PartyMember>(OnPartyMemberLeave));
        EventManager.SubscribeEvent("OnPartyMemberBanned", new Action<PartyMember>(OnPartyMemberBanned));
        EventManager.SubscribeEvent("OnPartyMemberUpdate", new Action<PartyMember>(OnPartyMemberUpdate));
        EventManager.SubscribeEvent("OnPartyDismiss", OnPartyDismiss);
        EventManager.SubscribeEvent("OnPartyLeaderChange", OnPartyData);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentDisconnected);
    }

    private void RunOnUiThread(Action action)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(action);
            }
            catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated) { }
            return;
        }

        action();
    }

    public void AddNewPartyMember(PartyMember member)
    {
        var key = member.MemberId.ToString();
        if (listParty.Items.ContainsKey(key))
            return;

        var viewItem = listParty.Items.Add(key, member.Name, 0);
        viewItem.UseItemStyleForSubItems = false;
        viewItem.Tag = member;
        viewItem.SubItems.AddRange(new[] { "", "", "", "" });
        UpdatePartyMember(viewItem, member);
    }

    /// <summary>
    ///     Load the buffing groups
    /// </summary>
    /// <returns>The groups</returns>
    private string[] LoadBuffingGroups()
    {
        return PartyManager.GetBuffingGroups();
    }

    /// <summary>
    ///     Save the buffing groups
    /// </summary>
    private void SaveBuffingGroups()
    {
        PartyManager.SaveBuffingGroups(listViewGroups.Items.Cast<ListViewItem>().Select(p => p.Text));
    }

    /// <summary>
    ///     Get party buffing members from the config
    /// </summary>
    /// <returns>Configured buffed party members</returns>
    private void LoadBuffingMembers()
    {
        var buffingMembers = new List<BuffingPartyMember>();

        var settings = PartyManager.GetBuffingMembers();
        var collection = settings.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var item in collection)
            buffingMembers.Add(new BuffingPartyMember(item));

        _buffings = buffingMembers;
    }

    /// <summary>
    ///     Saves the buffing party members
    /// </summary>
    /// <param name="members"></param>
    private void SaveBuffingPartyMembers()
    {
        var stringBuilder = new StringBuilder();
        foreach (var item in _buffings)
            stringBuilder.Append(item.Serialize());

        PartyManager.SaveBuffingPartyMembers(stringBuilder.ToString());
    }

    /// <summary>
    ///     Saves the automatic party player list.
    /// </summary>
    private void SaveAutoPartyPlayerList()
    {
        PartyManager.SaveAutoPartyPlayerList(listAutoParty.Items.OfType<ListViewItem>().Select(p => p.Text));
    }

    /// <summary>
    ///     Saves the automatic party player list.
    /// </summary>
    private void SaveCommandPlayersList()
    {
        PartyManager.SaveCommandPlayersList(
            listCommandPlayers.Items.OfType<ListViewItem>().Select(p => p.Text).ToArray()
        );
    }

    /// <summary>
    ///     Refresh the buffing group members
    /// </summary>
    private void RefreshGroupMembers()
    {
        listViewPartyMembers.Items.Clear();

        foreach (ListViewItem itemGroup in listViewGroups.Items)
        {
            var members = _buffings.FindAll(p => p.Group == itemGroup.Text);

            itemGroup.SubItems[1].Text = members.Count.ToString();

            if (itemGroup.Text == _selectedBuffingGroup.Text)
                foreach (var member in members)
                {
                    var item = listViewPartyMembers.Items.Add(member.Name, member.Name, 0);
                    if (item.Index == 0)
                        item.Selected = true;
                }
        }

        LoadPartyBuffSkills();
    }

    /// <summary>
    ///     Requests the party list.
    /// </summary>
    private void RequestPartyList(byte page = 0, bool forceRefresh = false, bool retryRejectedPage = false)
    {
        RunOnUiThread(() =>
        {
            var pending = _pendingPartyListRequest;
            var samePage = pending?.Page == page;
            if (!Game.Ready || (!forceRefresh && samePage))
                return;

            var request = (
                Page: page,
                RetryRejectedPage: retryRejectedPage || (samePage && pending.Value.RetryRejectedPage)
            );
            var version = ++_partyListRequestVersion;
            _pendingPartyListRequest = request;
            btnPrev.Enabled = false;
            btnNext.Enabled = false;

            if (!_partyListRequestInProgress)
                _ = LoadPartyListAsync(request, version);
        });
    }

    private async Task LoadPartyListAsync((byte Page, bool RetryRejectedPage) request, int version)
    {
        _partyListRequestInProgress = true;
        PartyList currentPage = null;
        try
        {
            currentPage = await Task.Run(() =>
                    Bundle.Container.PartyMatching.RequestPartyList(
                        request.Page,
                        allowFallback: true,
                        retryRejectedPage: request.RetryRejectedPage
                    )
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }

        RunOnUiThread(() =>
        {
            _partyListRequestInProgress = false;
            if (version != _partyListRequestVersion && Game.Ready && _pendingPartyListRequest is { } pending)
            {
                _ = LoadPartyListAsync(pending, _partyListRequestVersion);
                return;
            }

            try
            {
                if (version == _partyListRequestVersion && Game.Ready && currentPage != null)
                    ShowPartyList(currentPage);
            }
            finally
            {
                _pendingPartyListRequest = null;
                RefreshPartyListNavigation();
            }
        });
    }

    private void ShowPartyList(PartyList currentPage)
    {
        _partyListPage = currentPage.Page;
        _partyListPageCount = currentPage.PageCount;
        lbl_partyPageRange.Text = _partyListPageCount == 0 ? "0 / 0" : $"{_partyListPage + 1} / {_partyListPageCount}";

        var listViewItems = new List<ListViewItem>();
        var player = Game.Player;
        foreach (var party in currentPage.Parties)
        {
            var key = party.Id.ToString();
            if (listViewItems.Exists(item => item.Name == key))
                continue;

            var listItem = new ListViewItem { Text = key, Name = key };
            listItem.SubItems.Add(party.Race.ToString());
            listItem.SubItems.Add(party.Leader);
            listItem.SubItems.Add(party.Title);
            listItem.SubItems.Add(party.Purpose.ToString());
            listItem.SubItems.Add(party.MemberCount.ToString("#/" + party.Settings.MaxMember));
            listItem.SubItems.Add(party.MinLevel + "~" + party.MaxLevel);
            listItem.ToolTipText = party.Settings.ToString();

            if (
                party.Leader == player?.Name
                || party.Leader == player?.JobInformation?.Name
                || party.Leader == Game.Party?.Leader?.Name
            )
            {
                listItem.Font = new Font(Font, FontStyle.Bold);
                listItem.BackColor = ControlPaint.Light(ColorScheme.BackColor, .15f);
                listViewItems.Insert(0, listItem);
            }
            else
                listViewItems.Add(listItem);
        }

        lvPartyMatching.BeginUpdate();
        try
        {
            lvPartyMatching.Items.Clear();
            lvPartyMatching.Items.AddRange(listViewItems.ToArray());
        }
        finally
        {
            lvPartyMatching.EndUpdate();
        }
    }

    private void RefreshPartyListNavigation()
    {
        btnPrev.Enabled = _partyListPage > 0;
        btnNext.Enabled = _partyListPage + 1 < _partyListPageCount;
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        _applySettings = false;

        Bundle.Container.Refresh();

        checkAutoExpAutoShare.Checked = PlayerConfig.Profile.Party.ExpAutoShare;
        checkAutoItemAutoShare.Checked = PlayerConfig.Profile.Party.ItemAutoShare;
        checkAutoAllowInvitations.Checked = PlayerConfig.Profile.Party.AllowInvitations;
        checkAcceptAtTrainingPlace.Checked = Bundle.Container.AutoParty.Config.OnlyAtTrainingPlace;
        checkInviteAll.Checked = Bundle.Container.AutoParty.Config.InviteAll;
        checkInviteFromList.Checked = Bundle.Container.AutoParty.Config.InviteFromList;
        checkAcceptAll.Checked = Bundle.Container.AutoParty.Config.AcceptAll;
        checkAcceptFromList.Checked = Bundle.Container.AutoParty.Config.AcceptFromList;

        checkBoxLeaveIfMasterNot.Checked = Bundle.Container.AutoParty.Config.LeaveIfMasterNot;
        textBoxLeaveIfMasterNotName.Text = Bundle.Container.AutoParty.Config.LeaveIfMasterNotName;
        textBoxLeaveIfMasterNotName.Enabled = !checkBoxLeaveIfMasterNot.Checked;
        checkBoxFollowMaster.Checked = PlayerConfig.Profile.Party.AlwaysFollowPartyMaster;

        checkAcceptIfBotStopped.Checked = Bundle.Container.AutoParty.Config.AcceptIfBotIsStopped;
        checkBoxListenMasterCommands.Checked = Bundle.Container.Commands.Config.ListenOnlyMaster;
        checkBoxListenCommandsOnlyList.Checked = Bundle.Container.Commands.Config.ListenFromList;

        var autoPartyList = PlayerConfig.Profile.Party.AutoPartyList;
        foreach (var item in autoPartyList)
            listAutoParty.Items.Add(item);

        var playerList = PlayerConfig.Profile.Party.CommandAllowedPlayers;
        foreach (var item in playerList)
            listCommandPlayers.Items.Add(item);

        _applySettings = true;
    }

    /// <summary>
    ///     This event will fire as soon as character loaded
    /// </summary>
    private void OnLoadCharacter()
    {
        listViewGroups.Items.Clear();

        var selectedGroup = PartyManager.GetSelectedGroup();

        LoadBuffingMembers();
        var groups = LoadBuffingGroups();
        if (groups.Length == 0)
        {
            var item = listViewGroups.Items.Add("Default", "Default", 0);
            item.SubItems.Add("0");
            item.Selected = true;
            _selectedBuffingGroup = item;

            SaveBuffingGroups();
        }
        else
        {
            foreach (var group in groups)
            {
                var item = listViewGroups.Items.Add(group, group, 0);
                item.SubItems.Add("0");

                if (group == selectedGroup)
                {
                    item.Selected = true;
                    _selectedBuffingGroup = item;
                }
            }
        }

        RefreshGroupMembers();
    }

    /// <summary>
    ///     Load party related buffs
    /// </summary>
    /// <summary>
    ///     Loads the skills.
    /// </summary>
    private void LoadPartyBuffSkills()
    {
        Log.Notify("Refreshing party buff skills");

        if (Game.Player == null)
            return;

        listPartyBuffSkills.BeginUpdate();
        listPartyBuffSkills.Items.Clear();
        listPartyBuffSkills.Groups.Clear();

        foreach (var mastery in Game.Player.Skills.Masteries)
        {
            var group = new ListViewGroup(
                Game.ReferenceManager.GetTranslation(mastery.Record.NameCode) + " (lv. " + mastery.Level + ")"
            );
            group.Tag = mastery.Id;
            listPartyBuffSkills.Groups.Add(group);
        }

        var skills = Game.Player.Skills.KnownSkills.Where(s =>
            s.Enabled && s.Record.TargetGroup_Party && !s.Record.TargetEtc_SelectDeadBody
        );

        List<string> additionalGroups =
        [
            "SKILL_EU_BARD_SPEEDUPA_MSPEED_A", //Moving March
            "SKILL_EU_BARD_SPEEDUPA_MSPEED_B", //Swing March
            "SKILL_EU_CLERIC_SAINTA_ABNORMAL_B", //Holy Spell
            "SKILL_EU_CLERIC_SAINTA_ABNORMAL_B_1", //God's Spell
        ];

        var additionalSkills = Game.Player.Skills.KnownSkills.Where(s =>
            s.Enabled && additionalGroups.Contains(s.Record.Basic_Group)
        );

        IEnumerable<SkillInfo> partyBuffSkills = skills.Union(additionalSkills);

        foreach (var skill in partyBuffSkills)
        {
            if (skill.IsPassive)
                continue;

            if (checkHideLowerLevelSkills.Checked && skill.IsLowLevel())
                continue;

            var limit = 0;
            var paramIndex = skill.Record.Params.FindIndex(p => p == 1819175795);

            if (paramIndex != -1)
                limit = skill.Record.Params[paramIndex + 3];

            var count = _buffings.Count(p => p.Group == _selectedBuffingGroup.Text && p.Buffs.Any(v => v == skill.Id));

            var item = new ListViewItem($"{skill.Record.GetRealName()}");
            item.Tag = skill;

            var subItem = item.SubItems.Add(limit != 0 ? $"{limit - count}" : "No limit");
            item.UseItemStyleForSubItems = false;

            if (limit == 0)
                subItem.ForeColor = Color.DarkGreen;
            else
                subItem.ForeColor = Color.DarkRed;

            subItem.Font = new Font("Segoe UI", 9f, FontStyle.Bold);

            foreach (
                var group in listPartyBuffSkills
                    .Groups.Cast<ListViewGroup>()
                    .Where(group => Convert.ToInt32(group.Tag) == skill.Record.ReqCommon_Mastery1)
            )
                item.Group = group;

            listPartyBuffSkills.Items.Add(item);

            item.LoadSkillImageAsync();
        }

        listPartyBuffSkills.EndUpdate();
    }

    public void OnPartyData()
    {
        RunOnUiThread(RefreshParty);
    }

    private void RefreshParty()
    {
        var party = Game.Party;
        var members = party?.Members;
        var player = Game.Player;
        var leader = party?.Leader;
        var hasParty = false;
        var selection = listParty.SelectedItems.Cast<ListViewItem>().Select(item => item.Name).ToArray();

        listParty.BeginUpdate();
        try
        {
            listParty.Items.Clear();
            if (members != null)
            {
                PartyMember[] roster;
                lock (members)
                    roster = members.ToArray();

                hasParty = roster.Length > 0;
                foreach (var member in roster)
                    AddNewPartyMember(member);
            }

            foreach (var key in selection)
            {
                var selected = listParty.Items[key];
                if (selected != null)
                    selected.Selected = true;
            }

            menuBanish.Enabled = hasParty && player != null && leader?.Name == player.Name;
            lblLeader.Text = (hasParty ? leader?.Name : null) ?? LanguageManager.GetLang("NotInParty");
            btnLeaveParty.Enabled = hasParty;
            menuLeave.Enabled = hasParty;
            RefreshMatchingControls();
        }
        finally
        {
            listParty.EndUpdate();
        }
    }

    private void RefreshMatchingControls()
    {
        var hasEntry = Bundle.Container.PartyMatching?.HasMatchingEntry == true;
        var party = Game.Party;
        var hasParty = party?.IsInParty == true;

        btnPartyMatchForm.Enabled = !hasEntry && !hasParty;
        btnJoinFormedParty.Enabled = !hasEntry && !hasParty;
        btnPartyMatchChangeEntry.Enabled = hasEntry;
        btnPartyMatchDeleteEntry.Enabled = hasEntry;
        grbAutoPartySettings.Enabled = !hasEntry;

        var settings = hasParty || hasEntry ? party?.Settings : null;
        var applySettings = _applySettings;
        _applySettings = false;
        try
        {
            checkCurrentAllowInvitations.Checked = settings?.AllowInvitation == true;
            checkCurrentAutoShareEXP.Checked = settings?.ExperienceAutoShare == true;
            checkCurrentAutoShareItems.Checked = settings?.ItemAutoShare == true;
        }
        finally
        {
            _applySettings = applySettings;
        }
    }

    private void OnChangePartyEntry()
    {
        Log.NotifyLang("FormedPartyChanged", Bundle.Container.PartyMatching.Id);
        RunOnUiThread(() =>
        {
            RefreshMatchingControls();
            if (tabMain.SelectedTab == tpPartyMatching)
                RequestPartyList(_pendingPartyListRequest?.Page ?? _partyListPage, forceRefresh: true);
        });
    }

    private void OnDeletePartyEntry(uint deletedId, bool _)
    {
        RunOnUiThread(() =>
        {
            if (deletedId != 0)
            {
                var pageToRefresh = _pendingPartyListRequest?.Page ?? _partyListPage;
                ++_partyListRequestVersion;
                _pendingPartyListRequest = null;
                if (deletedId != Bundle.Container.PartyMatching?.Id)
                    lvPartyMatching.Items.RemoveByKey(deletedId.ToString());

                RefreshPartyListNavigation();
                if (tabMain.SelectedTab == tpPartyMatching)
                    RequestPartyList(pageToRefresh, retryRejectedPage: true);
            }

            RefreshMatchingControls();
        });
    }

    private void OnCreatePartyEntry()
    {
        Log.NotifyLang("FormedPartyEntry", Bundle.Container.PartyMatching.Id);
        RunOnUiThread(() =>
        {
            RefreshMatchingControls();
            if (tabMain.SelectedTab == tpPartyMatching)
                RequestPartyList(_pendingPartyListRequest?.Page ?? _partyListPage, forceRefresh: true);
        });
    }

    private void OnPartyMemberJoin(PartyMember member)
    {
        Log.NotifyLang("UserJoinedParty", member.Name);
        OnPartyData();
    }

    private void OnPartyMemberLeave(PartyMember member)
    {
        Log.NotifyLang("UserLeftParty", member.Name);
        OnPartyData();
    }

    private void OnPartyMemberBanned(PartyMember member)
    {
        Log.NotifyLang("UserBannedParty", member.Name);
        OnPartyData();
    }

    private void OnPartyMemberUpdate(PartyMember member)
    {
        RunOnUiThread(() =>
        {
            var item = listParty.Items[member.MemberId.ToString()];
            if (item == null || item.Tag != member)
                return;

            UpdatePartyMember(item, member);
        });
    }

    private void UpdatePartyMember(ListViewItem item, PartyMember member)
    {
        item.Text = member.Name;
        item.SubItems[1].Text = member.Level.ToString();
        if (string.IsNullOrWhiteSpace(member.Guild))
        {
            item.SubItems[2].Text = _noGuildText;
            item.SubItems[2].ForeColor = Color.DarkGray;
        }
        else
        {
            item.SubItems[2].Text = member.Guild;
            item.SubItems[2].ResetStyle();
        }

        var mastery1 = Game.ReferenceManager.GetRefSkillMastery(member.MasteryId1);
        var mastery2 = Game.ReferenceManager.GetRefSkillMastery(member.MasteryId2);
        var masteryInfo = mastery1?.Name ?? _none;
        if (mastery2 != null)
            masteryInfo += $", {mastery2.Name}";

        item.SubItems[3].Text = masteryInfo;
        item.SubItems[4].Text = Game.ReferenceManager.GetTranslation(member.Position.Region.ToString());
    }

    public void OnPartyDismiss()
    {
        Log.NotifyLang("PartyDismissed");
        OnPartyData();
    }

    private void OnAgentDisconnected()
    {
        RunOnUiThread(() =>
        {
            ++_partyListRequestVersion;
            _pendingPartyListRequest = null;
            _partyListPage = 0;
            _partyListPageCount = 0;
            lbl_partyPageRange.Text = "0 / 0";
            RefreshPartyListNavigation();
            lvPartyMatching.Items.Clear();
            RefreshParty();
        });
    }

    /// <summary>
    ///     Handles the Click event of the btnLeaveParty control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void btnLeaveParty_Click(object sender, EventArgs e)
    {
        PartyManager.LeaveParty();
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkSettings control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void checkSettings_CheckedChanged(object sender, EventArgs e)
    {
        if (!_applySettings)
            return;

        PartyManager.SetPartyExpAutoShare(checkAutoExpAutoShare.Checked);
        PartyManager.SetPartyItemAutoShare(checkAutoItemAutoShare.Checked);
        PartyManager.SetPartyAllowInvites(checkAutoAllowInvitations.Checked);
    }

    /// <summary>
    ///     Handles the Click event of the menuBanish control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void menuBanish_Click(object sender, EventArgs e)
    {
        if (listParty.SelectedItems.Count == 1)
            PartyManager.BanishMemberFromParty(listParty.SelectedItems[0].Text);
    }

    /// <summary>
    ///     Handles the Click event of the btnAddToAutoParty control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void btnAddToAutoParty_Click(object sender, EventArgs e)
    {
        var dialog = new InputDialog(
            "Input",
            LanguageManager.GetLang("CharName"),
            LanguageManager.GetLang("EnterCharNameForPartyList")
        );

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        listAutoParty.Items.Add(dialog.Value.ToString());
        SaveAutoPartyPlayerList();
    }

    /// <summary>
    ///     Handles the Click event of the btnRemoveFromAutoParty control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void btnRemoveFromAutoParty_Click(object sender, EventArgs e)
    {
        if (listAutoParty.SelectedIndices.Count == 0)
            return;

        listAutoParty.Items.RemoveAt(listAutoParty.SelectedIndices[0]);

        SaveAutoPartyPlayerList();
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkAutoPartySetting control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void checkAutoPartySetting_CheckedChanged(object sender, EventArgs e)
    {
        if (!_applySettings)
            return;

        PartyManager.SetPartyAutoAcceptInvitesAll(checkAcceptAll.Checked);
        PartyManager.SetPartyAutoAcceptInvitesFromList(checkAcceptFromList.Checked);
        PartyManager.SetPartyAutoInviteAll(checkInviteAll.Checked);
        PartyManager.SetPartyAutoInviteList(checkInviteFromList.Checked);
        PartyManager.SetPartyAutoAcceptAtTrainingPlace(checkAcceptAtTrainingPlace.Checked);
        PartyManager.SetPartyAutoAcceptIfBotStopped(checkAcceptIfBotStopped.Checked);
        PartyManager.SetPartyAutoLeaveIfMasterNot(checkBoxLeaveIfMasterNot.Checked);
        PartyManager.SetPartyAutoLeaveMaster(textBoxLeaveIfMasterNotName.Text);

        textBoxLeaveIfMasterNotName.Enabled = !checkBoxLeaveIfMasterNot.Checked;

        PartyManager.SetPartyCommandListenFromMaster(checkBoxListenMasterCommands.Checked);
        PartyManager.SetPartyCommandListenFromList(checkBoxListenCommandsOnlyList.Checked);
    }

    /// <summary>
    ///     Handles the Click event of the ctxJoinParty control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void btnJoinFormedParty_Click(object sender, EventArgs e)
    {
        if (lvPartyMatching.SelectedItems.Count != 1)
            return;

        var partyNumber = Convert.ToUInt32(lvPartyMatching.SelectedItems[0].Text);

        Log.NotifyLang("JoinFormedParty", partyNumber);

        Task.Run(() =>
        {
            btnJoinFormedParty.Enabled = false;
            btnJoinFormedParty.Text = LanguageManager.GetLang("Joining");

            var joiningResult = Bundle.Container.PartyMatching.Join(partyNumber);
            if (joiningResult)
                RequestPartyList();

            btnJoinFormedParty.Text = LanguageManager.GetLang("JoinParty");
            btnJoinFormedParty.Enabled = !joiningResult;
        });
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the tpPartyMatching page.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void tabMain_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (tabMain.SelectedTab == tpPartyMatching)
            RequestPartyList();
    }

    /// <summary>
    ///     Handles the Click event of the btnPartyMatchForm control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnPartyMatchForm_Click(object sender, EventArgs e)
    {
        var senderName = (sender as Button).Name;

        View.PartyWindow.Text =
            senderName == nameof(btnPartyMatchForm)
                ? LanguageManager.GetLang("FormingParty")
                : LanguageManager.GetLang("ChangeEntry");

        if (View.PartyWindow.ShowDialog() == DialogResult.OK)
        {
            if (senderName == nameof(btnPartyMatchForm))
                Bundle.Container.PartyMatching.Create();
            else
                Bundle.Container.PartyMatching.Change();
        }
    }

    private void PageNatigateBtn_Click(object sender, EventArgs e)
    {
        var offset = sender == btnPrev ? -1 : 1;
        RequestPartyList((byte)(_partyListPage + offset));
    }

    private void btnPartyMatchDeleteEntry_Click(object sender, EventArgs e)
    {
        PartyManager.DeletePartyMatchingEntry();
    }

    private void btnPartyRefresh_Click(object sender, EventArgs e)
    {
        RequestPartyList(_partyListPage);
    }

    private void btnPartySearch_Click(object sender, EventArgs e)
    {
        var lvItems = lvPartyMatching.Items.Cast<ListViewItem>().ToList();

        var selectedPurpose = cbPartySearchPurpose.SelectedItem.ToString();

        if (selectedPurpose != "All")
            lvItems.RemoveAll(p => p.SubItems[4].Text != selectedPurpose);

        if (!string.IsNullOrWhiteSpace(tbPartySearchName.Text))
            //No case sensitivity
            lvItems.RemoveAll(p =>
                !p.SubItems[2].Text.ToLowerInvariant().Contains(tbPartySearchName.Text.ToLowerInvariant())
            );

        if (nudPartySearchMin.Value > 1 || nudPartySearchMax.Value < 140)
        {
            lvItems.RemoveAll(p => p.SubItems[6].Text != nudPartySearchMin.Value + "~" + nudPartySearchMax.Value);

            if (selectedPurpose != "All")
                lvItems.RemoveAll(p => p.SubItems[4].Text != selectedPurpose);
        }

        if (lvItems?.Count() > 0 && lvItems?.Count() != lvPartyMatching.Items.Count)
        {
            lvPartyMatching.Items.Clear();

            lvPartyMatching.Items.AddRange(lvItems.ToArray());
        }
    }

    private void checkHideLowerLevelSkills_CheckedChanged(object sender, EventArgs e)
    {
        LoadPartyBuffSkills();
        PlayerConfig.Profile.Party.Buffing.HideLowerSkills = checkHideLowerLevelSkills.Checked;
        PlayerConfig.Save();
    }

    private void listViewGroups_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (
            listViewGroups.SelectedIndices.Count == 0
            || listViewGroups.SelectedIndices[0] == _selectedBuffingGroup.Index
        )
            return;

        _selectedBuffingGroup = listViewGroups.SelectedItems[0];

        PlayerConfig.Profile.Party.Buffing.SelectedGroup = _selectedBuffingGroup.Text;
        PlayerConfig.Save();
        RefreshGroupMembers();
    }

    private void listViewPartyMembers_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (listViewPartyMembers.SelectedItems.Count == 0)
            return;

        selectedMemberBuffs.Items.Clear();

        var name = listViewPartyMembers.SelectedItems[0].Text;
        var member = _buffings.Find(p => p.Name == name);
        if (member == null)
            return;

        foreach (var skillId in member.Buffs)
        {
            var listViewItemOfMainList = listPartyBuffSkills
                .Items.Cast<ListViewItem>()
                .FirstOrDefault(p => ((SkillInfo)p.Tag).Id == skillId);
            if (listViewItemOfMainList == null)
                continue;

            var clone = (ListViewItem)listViewItemOfMainList.Clone();
            clone.SubItems.RemoveAt(1);
            selectedMemberBuffs.Items.Add(clone);
        }
    }

    private void btnAddBuffToMember_Click(object sender, EventArgs e)
    {
        if (listViewPartyMembers.SelectedItems.Count == 0)
            return;

        if (listPartyBuffSkills.SelectedItems.Count == 0)
            return;

        var memberName = listViewPartyMembers.SelectedItems[0].Text;

        var buffingMember = _buffings.Find(p => p.Name == memberName);
        if (buffingMember == null)
            return;

        foreach (ListViewItem viewItem in listPartyBuffSkills.SelectedItems)
        {
            var skill = viewItem.Tag as SkillInfo;
            if (skill == null)
                continue;

            // TODO: Some buffs have Action_Overlap = 0. When filtering only by indirect criteria, such as Action_Overlap,
            // there are situations when the buff is not added, because another buff is detected as this buff (Physical Screen = Morale Screen).
            // We need to find an attribute that allows us to accurately determine the inheritance of buffs from another books (Body Deity -> Angel's Body).
            // As a temporary solution, we are filtering only the skills of one group, but in this case,
            // buffs from different books/series are not considered inheritable.
            if (
                buffingMember.Buffs.Any(id =>
                    id == skill.Id
                    || (
                        Game.ReferenceManager.SkillData.TryGetValue(id, out var refSkill)
                        && refSkill.Action_Overlap == skill.Record.Action_Overlap
                        && refSkill.Basic_Group.StartsWith(skill.Record.Basic_Group)
                    )
                )
            )
                continue;

            buffingMember.Buffs.Add(skill.Id);

            var buffItem = (ListViewItem)viewItem.Clone();
            buffItem.SubItems.RemoveAt(1);
            selectedMemberBuffs.Items.Add(buffItem);

            var subItem = viewItem.SubItems[1];
            if (int.TryParse(subItem.Text, out var limit))
                subItem.Text = (limit - 1).ToString();
        }

        SaveBuffingPartyMembers();
    }

    private void btnRemoveBuffFromMember_Click(object sender, EventArgs e)
    {
        if (listViewPartyMembers.SelectedItems.Count == 0)
            return;

        if (selectedMemberBuffs.SelectedItems.Count == 0)
            return;

        var memberName = listViewPartyMembers.SelectedItems[0].Text;

        var buffingMember = _buffings.FirstOrDefault(p => p.Name == memberName);
        if (buffingMember == null)
            return;

        foreach (ListViewItem viewItem in selectedMemberBuffs.SelectedItems)
        {
            var skill = viewItem.Tag as SkillInfo;
            if (skill == null)
                continue;

            buffingMember.Buffs.Remove(skill.Id);
            viewItem.Remove();

            var mainItem = listPartyBuffSkills.Items.Cast<ListViewItem>().FirstOrDefault(p => p.Tag == skill);
            if (mainItem == null)
                continue;

            var subItem = mainItem.SubItems[1];
            if (int.TryParse(subItem.Text, out var limit))
                subItem.Text = (limit + 1).ToString();
        }

        SaveBuffingPartyMembers();
    }

    private void menuItemAddToBuffing_Click(object sender, EventArgs e)
    {
        if (listParty.SelectedItems.Count == 0)
            return;

        var partyMember = listParty.SelectedItems[0].Tag as PartyMember;
        if (partyMember == null)
            return;

        if (partyMember.Name == Game.Player.Name)
            return;

        var dialogTitle = LanguageManager.GetLang("SelectGroup", partyMember.Name);
        var dialogDesc = LanguageManager.GetLang("SelectGroupDesc");
        var dialog = new InputDialog(dialogTitle, dialogTitle, dialogDesc, InputDialog.InputType.Combobox);

        var groups = listViewGroups.Items.Cast<ListViewItem>().Select(p => p.Text).ToArray();

        dialog.Selector.Items.AddRange(groups);

        dialog.Selector.SelectedIndex = 0;

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var dialogValue = dialog.Value.ToString();

            if (_buffings.Any(p => p.Group == dialogValue && p.Name == partyMember.Name))
            {
                MessageBox.Show(LanguageManager.GetLang("MsgBoxGroupAlreadyIn", partyMember.Name));
                return;
            }

            _buffings.Add(new BuffingPartyMember { Name = partyMember.Name, Group = dialogValue });

            if (dialogValue == _selectedBuffingGroup.Text)
                RefreshGroupMembers();

            SaveBuffingPartyMembers();

            MessageBox.Show(LanguageManager.GetLang("SuccessAddedBuffing"));
        }
    }

    private void menuItemRefreshBuffs_Click(object sender, EventArgs e)
    {
        LoadPartyBuffSkills();
    }

    private void buttonAddGroup_Click(object sender, EventArgs e)
    {
        var title = LanguageManager.GetLang("CreateNewGroup");
        var desc = LanguageManager.GetLang("CreateNewGroupDesc");

        var dialog = new InputDialog(title, title, desc);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var value = dialog.Value.ToString();
            var item = listViewGroups.Items.Add(value, value, 0);
            item.SubItems.Add("0");
            item.Selected = true;

            SaveBuffingGroups();
        }
    }

    private void buttonRemoveGroup_Click(object sender, EventArgs e)
    {
        if (listViewGroups.SelectedItems.Count == 0)
            return;

        var selectedItem = listViewGroups.SelectedItems[0];
        var group = selectedItem.Text;

        var count = _buffings.Count(p => p.Group == group);
        if (count == 0)
        {
            selectedItem.Remove();

            SaveBuffingGroups();

            return;
        }

        if (
            MessageBox.Show(this, LanguageManager.GetLang("GroupDeleteWarn", count), "Warning", MessageBoxButtons.YesNo)
            == DialogResult.Yes
        )
        {
            if (group != "Default")
                selectedItem.Remove();

            var affected = _buffings.RemoveAll(p => p.Group == group) > 0;

            SaveBuffingGroups();
            SaveBuffingPartyMembers();

            if (affected)
                LoadPartyBuffSkills();
        }
    }

    private void buttonRemoveCharFromBuffing_Click(object sender, EventArgs e)
    {
        if (listViewPartyMembers.SelectedItems.Count == 0)
            return;

        if (
            MessageBox.Show(this, LanguageManager.GetLang("GroupCharDeleteWarn"), "Warning", MessageBoxButtons.YesNo)
            == DialogResult.Yes
        )
        {
            var selectedItem = listViewPartyMembers.SelectedItems[0];
            var name = selectedItem.Text;

            var affected = _buffings.RemoveAll(p => p.Name == name);
            if (affected > 0)
            {
                selectedItem.Remove();
                RefreshGroupMembers();
                SaveBuffingPartyMembers();
                LoadPartyBuffSkills();
            }
        }
    }

    private void buttonAddCharToBuffing_Click(object sender, EventArgs e)
    {
        var diag = new InputDialog(
            "Input",
            LanguageManager.GetLang("CharName"),
            LanguageManager.GetLang("EnterCharNameForBuffing")
        );

        if (diag.ShowDialog(this) != DialogResult.OK)
            return;

        string name = diag.Value.ToString();

        if (_buffings.Any(p => p.Group == _selectedBuffingGroup.Text && p.Name == name))
        {
            MessageBox.Show(LanguageManager.GetLang("MsgBoxGroupAlreadyIn", name));
            return;
        }

        _buffings.Add(new BuffingPartyMember { Name = name, Group = _selectedBuffingGroup.Text });

        RefreshGroupMembers();
        SaveBuffingPartyMembers();
    }

    private void buttonCommandPlayerAdd_Click(object sender, EventArgs e)
    {
        var diag = new InputDialog(
            "Input",
            LanguageManager.GetLang("CharName"),
            LanguageManager.GetLang("EnterCharNameForCommandList")
        );

        if (diag.ShowDialog(this) != DialogResult.OK)
            return;

        listCommandPlayers.Items.Add(diag.Value.ToString());
        SaveCommandPlayersList();
    }

    private void buttonCommandPlayerRemove_Click(object sender, EventArgs e)
    {
        if (listCommandPlayers.SelectedIndices.Count == 0)
            return;

        listCommandPlayers.Items.RemoveAt(listCommandPlayers.SelectedIndices[0]);

        SaveCommandPlayersList();
    }

    private void buttonAutoJoinConfig_Click(object sender, EventArgs e)
    {
        checkBoxJoinByName.Checked = PlayerConfig.Profile.Party.AutoJoinByName;
        checkBoxJoinByTitle.Checked = PlayerConfig.Profile.Party.AutoJoinByTitle;
        textBoxJoinByName.Text = PlayerConfig.Profile.Party.AutoJoinTargetName;
        textBoxJoinByTitle.Text = PlayerConfig.Profile.Party.AutoJoinTargetTitle;
        topPartyPanel.Height = 120;

        buttonAutoJoinConfig.Color = ColorScheme.BackColor;
    }

    private void buttonConfirmJoinConfig_Click(object sender, EventArgs e)
    {
        PartyManager.SetPartyAutoJoinByName(checkBoxJoinByName.Checked);
        PartyManager.SetPartyAutoJoinByTitle(checkBoxJoinByTitle.Checked);

        if (checkBoxJoinByName.Checked)
            PartyManager.SetPartyAutoJoinName(textBoxJoinByName.Text);

        if (checkBoxJoinByTitle.Checked)
            PartyManager.SetPartyAutoJoinTitle(textBoxJoinByTitle.Text);

        buttonAutoJoinConfig.Color = Color.Transparent;
        topPartyPanel.Height = 47;
    }

    private void checkBoxFollowMaster_CheckedChanged(object sender, EventArgs e)
    {
        PartyManager.SetFollowMaster(checkBoxFollowMaster.Checked);
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        LoadSettings();
        RefreshParty();
    }
}
