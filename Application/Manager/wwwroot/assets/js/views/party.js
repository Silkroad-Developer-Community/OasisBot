import { api, saveProfileConfig } from '../api.js';
import { state, saveUiState, isViewVisible } from '../state.js';
import { createTextElement, refreshIcons, setViewStatus, showViewLoading, hideViewLoading } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';
import { createInitials } from '../ui/format.js';
import { createPlayerAvatar } from '../ui/player-avatar.js';
import { copyInfoData } from '../ui/info-modal.js';
import { openPlayerInspector } from './map.js';
import { loadPlayerInfo, loadEntityInfo } from '../ui/info-loaders.js';

const partySection = document.getElementById('party-section');
const partySubviewButtons = Array.from(document.querySelectorAll('[data-party-subview]'));
const partySubviewElements = {
  general: document.getElementById('party-subview-general'),
  matching: document.getElementById('party-subview-matching'),
  buffing: document.getElementById('party-subview-buffing')
};
const inviteBanner = document.getElementById('party-invite-banner');
const inviteTitle = document.getElementById('party-invite-title');
const inviteDetails = document.getElementById('party-invite-details');
const memberCountPill = document.getElementById('party-member-count');
const partySummary = document.getElementById('party-summary');
const partyMembers = document.getElementById('party-members');
const emptySlots = document.getElementById('party-empty-slots');
const leaveButton = document.getElementById('party-leave-button');
const inviteButton = document.getElementById('party-invite-button');
const inviteAccept = document.getElementById('party-invite-accept');
const inviteRefuse = document.getElementById('party-invite-refuse');
const autoPartyList = document.getElementById('party-auto-party-list');
const commandPlayers = document.getElementById('party-command-players');
const autoPartyAddButton = document.getElementById('party-autoparty-add');
const commandAddButton = document.getElementById('party-command-add');
const matchingStatusPill = document.getElementById('party-matching-status');
const matchingReformPill = document.getElementById('party-matching-reform-pill');
const matchingEntryId = document.getElementById('party-matching-entry-id');
const matchingPurpose = document.getElementById('party-matching-purpose');
const matchingCreate = document.getElementById('party-matching-create');
const matchingChange = document.getElementById('party-matching-change');
const matchingDelete = document.getElementById('party-matching-delete');
const matchingRefresh = document.getElementById('party-matching-refresh');
const listRefresh = document.getElementById('party-list-refresh');
const listStatus = document.getElementById('party-list-status');
const listElement = document.getElementById('party-list');
const listPagePill = document.getElementById('party-list-page');
const listPageLabel = document.getElementById('party-list-page-label');
const listPrev = document.getElementById('party-list-prev');
const listNext = document.getElementById('party-list-next');
const buffingGroups = document.getElementById('party-buffing-groups');
const buffingActiveGroup = document.getElementById('party-buffing-active-group');
const buffingMemberCount = document.getElementById('party-buffing-member-count');
const buffingMembersTitle = document.getElementById('party-buffing-members-title');
const buffingMembers = document.getElementById('party-buffing-members');
const newGroupInput = document.getElementById('party-buffing-new-group');
const addGroupButton = document.getElementById('party-buffing-add-group');
const buffingMemberGroup = document.getElementById('party-buffing-member-group');
const addMemberButton = document.getElementById('party-buffing-add-member');
const addPartyMembersButton = document.getElementById('party-buffing-add-party');

const optionInputs = Array.from(document.querySelectorAll('[data-party-option]'));
const textInputs = Array.from(document.querySelectorAll('[data-party-text]'));
const numberInputs = Array.from(document.querySelectorAll('[data-party-number]'));

const skillMenu = createContextMenu();
const playerMenu = createContextMenu();
const playerPickers = {};

let config = null;
let configProfile = '';
let dirty = false;
let stateData = null;
let localPlayers = [];
let stateError = '';
let sessionRunning = false;
let actionError = '';
let matchingList = null;
let matchingListProfile = '';
let matchingListError = '';
let matchingListLoading = false;
let matchingPage = 0;
let matchingPageCount = 0;
let openPicker = null;
let configVersion = 0;
let savedConfigVersion = 0;
let configSaveTimer = null;
let partySaveQueue = Promise.resolve();
let dirtySections = new Set();
const sectionVersions = { general: 0, matching: 0, buffing: 0 };

function switchPartySubview(subview, { persist = true, refresh = true } = {}) {
  const name = ['general', 'matching', 'buffing'].includes(subview) ? subview : 'general';
  state.partySubview = name;
  if (persist) saveUiState();
  for (const button of partySubviewButtons) {
    const active = button.dataset.partySubview === name;
    button.classList.toggle('active', active);
    button.setAttribute('aria-selected', String(active));
  }
  for (const [key, element] of Object.entries(partySubviewElements)) {
    if (element) element.hidden = key !== name;
  }
  if (refresh && isViewVisible('party') && state.selectedProfile) void refreshParty();
}

function normalizeNameList(values) {
  return [...new Set(Array.from(values || [], (value) => String(value || '').trim()).filter(Boolean))];
}

function normalizePurpose(value) {
  const text = String(value || 'Hunting').trim();
  const match = ['Hunting', 'Quest', 'Trade', 'Thief'].find((item) => item.toLowerCase() === text.toLowerCase());
  return match || 'Hunting';
}

function clampNumber(value, min, max, fallback) {
  const number = Number(value);
  if (!Number.isFinite(number)) return fallback;
  return Math.min(max, Math.max(min, Math.trunc(number)));
}

function normalizeConfig(raw) {
  const source = raw || {};
  const matching = source.matching || {};
  const buffing = source.buffing || {};
  const groups = normalizeNameList(buffing.groups);
  if (!groups.length) groups.push('Default');
  let selectedGroup = String(buffing.selectedGroup || groups[0]).trim();
  if (!groups.some((item) => item.toLowerCase() === selectedGroup.toLowerCase())) selectedGroup = groups[0];

  return {
    allowInvitations: source.allowInvitations !== false,
    acceptAll: Boolean(source.acceptAll),
    acceptFromListOnly: Boolean(source.acceptFromListOnly),
    acceptIfBotStopped: source.acceptIfBotStopped !== false,
    acceptOnlyAtTrainingPlace: Boolean(source.acceptOnlyAtTrainingPlace),
    inviteAll: Boolean(source.inviteAll),
    inviteFromListOnly: Boolean(source.inviteFromListOnly),
    autoPartyList: normalizeNameList(source.autoPartyList),
    expAutoShare: source.expAutoShare !== false,
    itemAutoShare: source.itemAutoShare !== false,
    autoJoinByName: Boolean(source.autoJoinByName),
    autoJoinTargetName: String(source.autoJoinTargetName || ''),
    autoJoinByTitle: Boolean(source.autoJoinByTitle),
    autoJoinTargetTitle: String(source.autoJoinTargetTitle || ''),
    alwaysFollowPartyMaster: Boolean(source.alwaysFollowPartyMaster),
    leaveIfMasterNotPresent: Boolean(source.leaveIfMasterNotPresent),
    masterCharacterName: String(source.masterCharacterName || ''),
    listenCommandsFromMaster: Boolean(source.listenCommandsFromMaster),
    listenCommandsOnlyFromList: Boolean(source.listenCommandsOnlyFromList),
    commandAllowedPlayers: normalizeNameList(source.commandAllowedPlayers),
    matching: {
      purpose: normalizePurpose(matching.purpose),
      title: String(matching.title || ''),
      autoReform: Boolean(matching.autoReform),
      autoAccept: matching.autoAccept !== false,
      levelFrom: clampNumber(matching.levelFrom, 1, 140, 1),
      levelTo: clampNumber(matching.levelTo, 1, 140, 140)
    },
    buffing: {
      selectedGroup,
      groups,
      hideLowerSkills: buffing.hideLowerSkills !== false,
      members: (Array.isArray(buffing.members) ? buffing.members : [])
        .map((member) => ({
          name: String(member?.name || '').trim(),
          group: String(member?.group || selectedGroup).trim() || selectedGroup,
          buffs: [...new Set(Array.from(member?.buffs || [], (value) => Number(value)).filter((value) => Number.isFinite(value) && value > 0))]
        }))
        .filter((member) => member.name)
    }
  };
}

function getPath(target, path) {
  return path.split('.').reduce((value, key) => (value == null ? undefined : value[key]), target);
}

function setPath(target, path, value) {
  const parts = path.split('.');
  let current = target;
  for (let index = 0; index < parts.length - 1; index++) {
    current = current[parts[index]];
  }
  current[parts[parts.length - 1]] = value;
}

function setPill(element, icon, text, active = false, extraClass = '') {
  element.className = `party-pill${active ? ' on' : ''}${extraClass ? ` ${extraClass}` : ''}`;
  element.replaceChildren();
  const iconElement = document.createElement('i');
  iconElement.setAttribute('data-lucide', icon);
  iconElement.setAttribute('aria-hidden', 'true');
  element.append(iconElement, createTextElement('span', '', text));
}

function getAvailablePlayers() {
  const selfName = String(stateData?.character?.name || '').toLowerCase();
  const partyNames = new Set((Array.isArray(stateData?.members) ? stateData.members : []).map((member) => String(member?.name || '').toLowerCase()).filter(Boolean));
  const map = new Map();

  for (const player of Array.isArray(localPlayers) ? localPlayers : []) {
    const name = String(player?.name || '').trim();
    const key = name.toLowerCase();
    if (!name || key === selfName) continue;
    map.set(key, {
      name,
      uniqueId: Number(player.uniqueId) || 0,
      level: Number(player.level) || 0,
      race: String(player.race || ''),
      portrait: player.portrait || '',
      isLocal: true,
      profile: player.profile || state.selectedProfile,
      inParty: Boolean(player.inParty) || partyNames.has(key),
      distance: 0
    });
  }

  for (const player of Array.isArray(stateData?.nearbyPlayers) ? stateData.nearbyPlayers : []) {
    const name = String(player?.name || '').trim();
    const key = name.toLowerCase();
    if (!name || key === selfName || map.has(key)) continue;
    map.set(key, {
      name,
      uniqueId: Number(player.uniqueId) || 0,
      level: Number(player.level) || 0,
      race: String(player.race || ''),
      portrait: player.portrait || '',
      isLocal: false,
      profile: '',
      inParty: Boolean(player.inParty) || partyNames.has(key),
      distance: Number(player.distance) || 0
    });
  }

  return Array.from(map.values());
}

function findPlayerByName(name) {
  const key = String(name || '')
    .trim()
    .toLowerCase();
  if (!key) return null;
  return getAvailablePlayers().find((player) => player.name.toLowerCase() === key) || null;
}

function raceCode(race) {
  if (/^ch/i.test(race)) return 'CH';
  if (/^eu/i.test(race)) return 'EU';
  return '';
}

let partyInfoProfile = '';

async function loadPartyPlayerDetails(player) {
  if (!player) return {};
  const profile = player.profile || (player.isSelf ? state.selectedProfile : '');
  if (profile) {
    try {
      return await loadPlayerInfo(profile);
    } catch {
      // Fall back to entity/nearby data below.
    }
  }
  if (player.uniqueId && state.selectedProfile) {
    try {
      return await loadEntityInfo(state.selectedProfile, player.uniqueId);
    } catch {
      // Fall back to party summary data.
    }
  }
  return player;
}

function showPartyPlayerMenu(event, player) {
  if (!player?.name) return;
  const profile = player.profile || state.selectedProfile;
  const items = [
    {
      label: 'Info',
      icon: 'info',
      action: () =>
        void openPlayerInspector(
          player.name,
          player.isLocal ? 'Local player' : 'Player',
          () => loadPartyPlayerDetails(player),
          profile
        )
    },
    {
      label: 'Copy info',
      icon: 'copy',
      action: () =>
        void (async () => {
          await copyInfoData(await loadPartyPlayerDetails(player), `${player.name} info`);
        })()
    }
  ];
  if (player.isLocal && player.uniqueId) {
    items.push({ separator: true });
    items.push({
      label: player.inParty ? 'Invite again' : 'Invite to party',
      icon: 'user-plus',
      action: () => void runPartyAction('invite', { uniqueId: Number(player.uniqueId) })
    });
  }
  playerMenu.show(event.clientX, event.clientY, items);
  refreshIcons();
}

function createPlayerPortrait(player, options = {}) {
  return createPlayerAvatar(player, {
    className: options.className || 'party-player-portrait',
    profile: options.profile || state.selectedProfile,
    onContextMenu: player?.name ? (event) => showPartyPlayerMenu(event, player) : null
  });
}

function createPlayerPicker(host, options = {}) {
  const root = document.createElement('div');
  root.className = 'party-player-combobox';
  const inputWrap = document.createElement('div');
  inputWrap.className = 'party-player-combobox-input';

  const input = document.createElement('input');
  input.maxLength = 128;
  input.autocomplete = 'off';
  input.placeholder = options.placeholder || 'Search local or nearby players...';

  const toggle = document.createElement('button');
  toggle.type = 'button';
  toggle.className = 'party-player-combobox-toggle';
  toggle.setAttribute('aria-label', 'Show player list');
  const chevron = document.createElement('i');
  chevron.setAttribute('data-lucide', 'chevron-down');
  chevron.setAttribute('aria-hidden', 'true');
  toggle.append(chevron);

  inputWrap.append(input, toggle);
  const menu = document.createElement('div');
  menu.className = 'party-player-menu';
  menu.hidden = true;
  root.append(inputWrap, menu);
  host.replaceChildren(root);

  const picker = {
    root,
    input,
    menu,
    host,
    selected: null,
    activeIndex: -1,
    filtering: false,
    onInput: options.onInput,
    setValue(value) {
      input.value = value || '';
      picker.selected = findPlayerByName(input.value);
    },
    getValue() {
      return input.value.trim();
    },
    getSelected() {
      return picker.selected || findPlayerByName(input.value);
    },
    clear() {
      input.value = '';
      picker.selected = null;
      picker.onInput?.('');
    }
  };

  picker.renderMenu = (filter = false) => {
    const allPlayers = getAvailablePlayers();
    const query = filter ? input.value.trim().toLowerCase() : '';
    const filtered = query
      ? allPlayers.filter((player) => {
          const haystack = `${player.name} lv ${player.level} ${player.race}`.toLowerCase();
          return haystack.includes(query);
        })
      : allPlayers;
    const locals = filtered.filter((player) => player.isLocal);
    const nearby = filtered.filter((player) => !player.isLocal);
    menu.replaceChildren();

    if (!filtered.length) {
      menu.append(createTextElement('div', 'party-player-empty', allPlayers.length ? 'No players match.' : 'No nearby or local players available.'));
    } else {
      if (locals.length) {
        menu.append(createTextElement('div', 'party-player-menu-head local', 'Local sessions · same client'));
        for (const player of locals) menu.append(createPlayerOption(picker, player));
      }
      if (locals.length && nearby.length) {
        menu.append(createTextElement('div', 'party-player-menu-divider', ''));
      }
      if (nearby.length) {
        menu.append(createTextElement('div', 'party-player-menu-head', 'Nearby players'));
        for (const player of nearby) menu.append(createPlayerOption(picker, player));
      }
    }

    picker.activeIndex = -1;
    if (!menu.hidden) refreshIcons();
  };

  picker.openMenu = (filter = false) => {
    if (openPicker && openPicker !== picker) closePicker(openPicker);
    picker.filtering = filter;
    picker.renderMenu(filter);
    root.classList.add('open');
    menu.hidden = false;
    openPicker = picker;
  };

  picker.closeMenu = () => {
    root.classList.remove('open');
    menu.hidden = true;
    picker.activeIndex = -1;
    if (openPicker === picker) openPicker = null;
  };

  toggle.addEventListener('click', () => {
    if (root.classList.contains('open')) picker.closeMenu();
    else picker.openMenu(false);
  });
  input.addEventListener('focus', () => {
    if (!root.classList.contains('open')) picker.openMenu(false);
  });
  input.addEventListener('click', () => {
    if (!root.classList.contains('open')) picker.openMenu(false);
  });
  input.addEventListener('input', () => {
    picker.filtering = true;
    if (!root.classList.contains('open')) picker.openMenu(true);
    else picker.renderMenu(true);
    picker.onInput?.(input.value);
  });
  input.addEventListener('keydown', (event) => {
    const visibleOptions = Array.from(menu.querySelectorAll('.party-player-option')).filter((option) => !option.hidden);
    if (!visibleOptions.length) return;
    if (event.key === 'Escape') {
      picker.closeMenu();
      return;
    }
    if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp' && event.key !== 'Enter') return;
    event.preventDefault();
    if (event.key === 'Enter') {
      const active = visibleOptions[Math.max(0, picker.activeIndex)] || visibleOptions[0];
      active?.click();
      return;
    }
    const step = event.key === 'ArrowDown' ? 1 : -1;
    picker.activeIndex = picker.activeIndex < 0 ? (step > 0 ? 0 : visibleOptions.length - 1) : (picker.activeIndex + step + visibleOptions.length) % visibleOptions.length;
    visibleOptions.forEach((option, index) => option.classList.toggle('keyboard-active', index === picker.activeIndex));
    visibleOptions[picker.activeIndex].scrollIntoView({ block: 'nearest' });
  });

  return picker;
}

function createPlayerOption(picker, player) {
  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'party-player-option';
  button.dataset.value = player.name;
  button.append(createPlayerPortrait(player));

  const main = document.createElement('span');
  main.className = 'party-player-option-main';
  main.append(createTextElement('strong', '', player.name));
  const metaParts = [player.level > 0 ? `Lv. ${player.level}` : 'Lv. ?'];
  if (player.race) metaParts.push(player.race);
  if (!player.isLocal && player.distance > 0) metaParts.push(`${Math.round(player.distance)}m`);
  main.append(createTextElement('span', '', metaParts.join(' · ')));
  button.append(main);

  const tags = document.createElement('span');
  tags.className = 'party-player-option-tags';
  if (player.isLocal) tags.append(createTextElement('span', 'party-player-option-tag local', 'Local'));
  if (player.inParty) tags.append(createTextElement('span', 'party-player-option-tag party', 'In party'));
  if (tags.childElementCount) button.append(tags);

  button.addEventListener('mousedown', (event) => event.preventDefault());
  button.addEventListener('click', () => {
    picker.selected = player;
    picker.input.value = player.name;
    picker.closeMenu();
    picker.onInput?.(player.name);
  });
  return button;
}

function closePicker(picker) {
  if (picker) picker.closeMenu();
}

function renderConfigControls() {
  if (!config) return;
  for (const input of optionInputs) {
    input.checked = Boolean(getPath(config, input.dataset.partyOption));
  }
  for (const input of textInputs) {
    const value = getPath(config, input.dataset.partyText);
    input.value = value == null ? '' : String(value);
  }
  for (const input of numberInputs) {
    const value = getPath(config, input.dataset.partyNumber);
    input.value = value == null ? '' : String(value);
  }
  matchingPurpose.value = config.matching.purpose;
  playerPickers.autoJoinName?.setValue(config.autoJoinTargetName);
  playerPickers.master?.setValue(config.masterCharacterName);
}

function renderNameChips(container, names, listName) {
  container.replaceChildren();
  if (!names.length) {
    container.append(createTextElement('span', 'muted', 'No players in the list.'));
    return;
  }
  for (const name of names) {
    const chip = document.createElement('span');
    chip.className = 'party-chip';
    chip.append(document.createTextNode(name));
    const remove = document.createElement('button');
    remove.type = 'button';
    remove.setAttribute('aria-label', `Remove ${name}`);
    remove.textContent = '×';
    remove.addEventListener('click', () => {
      config[listName] = config[listName].filter((item) => item.toLowerCase() !== name.toLowerCase());
      markConfigDirty('general');
      renderLists();
    });
    chip.append(remove);
    container.append(chip);
  }
}

function renderLists() {
  if (!config) return;
  renderNameChips(autoPartyList, config.autoPartyList, 'autoPartyList');
  renderNameChips(commandPlayers, config.commandAllowedPlayers, 'commandAllowedPlayers');
}

function canAct() {
  return Boolean(state.selectedProfile && sessionRunning && stateData?.ready);
}

function renderPartyStatus() {
  const profile = state.selectedProfile;
  if (!profile) {
    setViewStatus('party', 'Select a profile to manage its party.');
    return;
  }
  if (!sessionRunning) {
    setViewStatus('party', 'Start a worker to see and control the live party. Party configuration can still be edited; changes are saved automatically.');
    return;
  }
  if (stateError) {
    setViewStatus('party', stateError);
    return;
  }
  if (!stateData?.ready) {
    setViewStatus('party', 'The worker is running but is not connected to a character.');
    return;
  }
  if (actionError) {
    setViewStatus('party', actionError);
    return;
  }
  const character = stateData.character?.name ? `${stateData.character.name}${stateData.character.level ? ` · Lv. ${stateData.character.level}` : ''}` : profile;
  if (!stateData.inParty) {
    setViewStatus('party', `${character} · Not in a party · ${stateData.character?.level ? `Lv. ${stateData.character.level}` : 'Connected'}. Invite a local or nearby player to start one.`);
    return;
  }
  const role = stateData.isLeader ? 'You are the leader' : `Leader: ${stateData.leaderName || 'Unknown'}`;
  const maxMembers = Number(stateData.maxMembers) || (config?.expAutoShare !== false || config?.itemAutoShare !== false ? 8 : 4);
  setViewStatus('party', `${character} · In party · ${role} · ${stateData.members?.length || 0} / ${maxMembers} members`);
}

function createMemberAvatar(member) {
  const player =
    member.isSelf && stateData?.character
      ? {
          portrait: stateData.character.portrait,
          race: stateData.character.race,
          level: stateData.character.level,
          name: stateData.character.name,
          profile: state.selectedProfile,
          isLocal: true,
          isSelf: true,
          inParty: true
        }
      : findPlayerByName(member.name) || { name: member.name, level: member.level, race: member.race, profile: '', inParty: true };
  return createPlayerAvatar(player, {
    className: 'party-avatar',
    profile: player.profile || state.selectedProfile,
    showRace: false,
    onContextMenu: (event) => showPartyPlayerMenu(event, player)
  });
}

function renderSummary() {
  partySummary.replaceChildren();
  const label = createTextElement('span', 'party-summary-label', stateData?.inParty ? 'Party settings' : 'Configured defaults');
  partySummary.append(label);

  const settings = stateData?.settings || {
    experienceAutoShare: config?.expAutoShare !== false,
    itemAutoShare: config?.itemAutoShare !== false,
    allowInvitation: config?.allowInvitations !== false
  };
  const addPill = (text, active, icon) => {
    const pill = document.createElement('span');
    pill.className = `party-pill${active ? ' on' : ''}`;
    const iconElement = document.createElement('i');
    iconElement.setAttribute('data-lucide', icon);
    iconElement.setAttribute('aria-hidden', 'true');
    pill.append(iconElement, createTextElement('span', '', text));
    partySummary.append(pill);
  };
  addPill('Exp auto share', Boolean(settings.experienceAutoShare), 'sparkles');
  addPill('Item auto share', Boolean(settings.itemAutoShare), 'package');
  addPill('Invites allowed', Boolean(settings.allowInvitation), 'mail');
  if (stateData?.inParty && stateData.leaderName) {
    addPill(`Leader: ${stateData.leaderName}`, true, 'crown');
  }
}

function renderMembers() {
  const members = Array.isArray(stateData?.members) ? stateData.members : [];
  const maxMembers = Number(stateData?.maxMembers) || (config?.expAutoShare !== false || config?.itemAutoShare !== false ? 8 : 4);
  const inParty = Boolean(stateData?.inParty);
  partyMembers.replaceChildren();

  memberCountPill.replaceChildren();
  const countIcon = document.createElement('i');
  countIcon.setAttribute('data-lucide', 'users');
  countIcon.setAttribute('aria-hidden', 'true');
  memberCountPill.append(countIcon, createTextElement('span', '', `${members.length} / ${maxMembers} members`));

  if (!inParty) {
    partyMembers.append(createTextElement('div', 'party-empty', canAct() ? 'Not in a party. Invite a local or nearby player to start one.' : 'No live party data.'));
    emptySlots.hidden = true;
    leaveButton.disabled = true;
    return;
  }

  for (const member of members) {
    const row = document.createElement('div');
    const hp = Math.max(0, Math.min(100, Number(member.hpPercent) || 0));
    const mp = Math.max(0, Math.min(100, Number(member.mpPercent) || 0));
    row.className = `party-member${member.isSelf ? ' self' : ''}${hp <= 25 ? ' low' : ''}`;

    row.append(createMemberAvatar(member));

    const main = document.createElement('div');
    main.className = 'party-member-main';
    const title = document.createElement('div');
    title.className = 'party-member-title';
    title.append(createTextElement('span', 'party-member-name', member.name || 'Unknown'));
    if (member.isSelf) title.append(createTextElement('span', 'party-pill on', 'You'));
    if (member.isLeader) {
      const crown = document.createElement('span');
      crown.className = 'party-member-crown';
      crown.title = 'Party leader';
      const icon = document.createElement('i');
      icon.setAttribute('data-lucide', 'crown');
      icon.setAttribute('aria-hidden', 'true');
      crown.append(icon);
      title.append(crown);
    }
    if (hp <= 25) title.append(createTextElement('span', 'party-pill warn', 'Low HP'));
    title.append(createTextElement('span', 'party-pill', `Lv. ${member.level ?? '?'}`));
    main.append(title);

    const metaParts = [];
    if (member.guild) metaParts.push(`Guild: ${member.guild}`);
    if (Array.isArray(member.masteries) && member.masteries.length) {
      metaParts.push(`Masteries: ${member.masteries.join(' / ')}`);
    }
    if (metaParts.length) main.append(createTextElement('span', 'party-member-meta', metaParts.join(' · ')));

    const labels = document.createElement('div');
    labels.className = 'party-bar-labels';
    labels.append(createTextElement('span', '', `HP ${hp}%`), createTextElement('span', '', `MP ${mp}%`));
    main.append(labels);

    const bars = document.createElement('div');
    bars.className = 'party-bars';
    for (const [kind, value] of [
      ['hp', hp],
      ['mp', mp]
    ]) {
      const bar = document.createElement('div');
      bar.className = `party-bar ${kind}`;
      bar.setAttribute('role', 'img');
      bar.setAttribute('aria-label', `${kind.toUpperCase()} ${value}%`);
      const fill = document.createElement('span');
      fill.style.width = `${value}%`;
      bar.append(fill);
      bars.append(bar);
    }
    main.append(bars);
    row.append(main);

    const side = document.createElement('div');
    side.className = 'party-member-side';
    if (stateData?.isLeader && !member.isSelf) {
      const banish = document.createElement('button');
      banish.type = 'button';
      banish.className = 'icon-button';
      banish.title = 'Banish from party';
      banish.setAttribute('aria-label', `Banish ${member.name}`);
      const icon = document.createElement('i');
      icon.setAttribute('data-lucide', 'user-x');
      icon.setAttribute('aria-hidden', 'true');
      banish.append(icon);
      banish.addEventListener('click', () => {
        if (!window.confirm(`Banish ${member.name} from the party?`)) return;
        void runPartyAction('banish', { memberId: Number(member.memberId) });
      });
      side.append(banish);
    }
    row.append(side);
    partyMembers.append(row);
  }

  const openSlots = Math.max(0, maxMembers - members.length);
  emptySlots.hidden = openSlots <= 0;
  if (openSlots > 0) {
    emptySlots.textContent = `${openSlots} open slot${openSlots === 1 ? '' : 's'} · up to ${maxMembers} members`;
  }
  leaveButton.disabled = !canAct();
}

function renderPendingInvite() {
  const invite = stateData?.pendingInvite;
  if (!invite) {
    inviteBanner.hidden = true;
    return;
  }
  inviteBanner.hidden = false;
  inviteTitle.textContent = invite.name ? `Party invitation from ${invite.name}` : 'Party invitation';
  const details = [];
  if (invite.level > 0) details.push(`Lv. ${invite.level}`);
  if (invite.race) details.push(invite.race);
  if (invite.experienceAutoShare) details.push('Exp share');
  if (invite.itemAutoShare) details.push('Item share');
  if (invite.allowInvitation) details.push('Invites allowed');
  inviteDetails.textContent = details.join(' · ') || 'Waiting for your response.';
  inviteAccept.disabled = !canAct();
  inviteRefuse.disabled = !canAct();
}

function renderMatchingState() {
  if (!config) return;
  const hasEntry = Boolean(stateData?.matching?.hasEntry);
  const entryId = Number(stateData?.matching?.id) || 0;
  setPill(matchingStatusPill, 'radio', hasEntry ? 'Listing active' : 'Not listed', hasEntry, hasEntry ? 'live' : '');
  setPill(matchingReformPill, 'refresh-cw', config.matching.autoReform ? 'Auto reform on' : 'Auto reform off', config.matching.autoReform);
  setPill(matchingEntryId, 'hash', hasEntry && entryId ? `Entry #${entryId}` : 'No entry', hasEntry);
  matchingCreate.hidden = hasEntry;
  matchingChange.hidden = !hasEntry;
  matchingDelete.hidden = !hasEntry;
  matchingCreate.disabled = !canAct();
  matchingChange.disabled = !canAct();
  matchingDelete.disabled = !canAct();
  matchingRefresh.disabled = !canAct();
  listRefresh.disabled = !canAct();
  listPrev.disabled = matchingListLoading || matchingPage <= 0;
  listNext.disabled = matchingListLoading || matchingPage + 1 >= matchingPageCount;
}

function renderMatchingList() {
  listElement.replaceChildren();
  if (matchingListLoading) {
    listStatus.textContent = 'Requesting party list...';
  } else if (matchingListError) {
    listStatus.textContent = matchingListError;
  } else if (matchingList) {
    listStatus.textContent = `${matchingList.parties?.length || 0} listed part${(matchingList.parties?.length || 0) === 1 ? 'y' : 'ies'} on this page.`;
  } else {
    listStatus.textContent = 'Request the party list to browse open parties.';
  }

  const page = Number(matchingList?.page) || matchingPage;
  const pageCount = Number(matchingList?.pageCount) || 0;
  listPagePill.replaceChildren();
  const pageIcon = document.createElement('i');
  pageIcon.setAttribute('data-lucide', 'list');
  pageIcon.setAttribute('aria-hidden', 'true');
  listPagePill.append(pageIcon, createTextElement('span', '', matchingList ? `Page ${page + 1} of ${Math.max(1, pageCount)}` : 'Page -'));
  listPageLabel.textContent = matchingList ? `Page ${page + 1} of ${Math.max(1, pageCount)}` : 'Page -';

  const selfName = String(stateData?.character?.name || '')
    .trim()
    .toLowerCase();
  const ownEntryId = stateData?.matching?.hasEntry ? Number(stateData.matching.id) || 0 : 0;
  const seenIds = new Set();
  const entries = (Array.isArray(matchingList?.parties) ? matchingList.parties : []).filter((entry) => {
    if (!entry) return false;
    const id = Number(entry.id) || 0;
    if (!id) return true;
    if (seenIds.has(id)) return false;
    seenIds.add(id);
    return true;
  });
  if (!entries.length) {
    listElement.append(createTextElement('div', 'party-empty', matchingList ? 'No parties found on this page.' : 'No party list loaded.'));
    return;
  }

  for (const entry of entries) {
    const entryId = Number(entry.id) || 0;
    const isOwn =
      (ownEntryId > 0 && entryId === ownEntryId) ||
      (Boolean(selfName) &&
        String(entry.leader || '')
          .trim()
          .toLowerCase() === selfName);
    const row = document.createElement('div');
    row.className = `party-listing${isOwn ? ' own' : ''}`;
    row.append(createPlayerPortrait({ portrait: '', race: entry.race || '', name: entry.leader }));

    const main = document.createElement('div');
    main.className = 'party-listing-main';
    const titleRow = document.createElement('div');
    titleRow.className = 'party-listing-title-row';
    titleRow.append(createTextElement('span', 'party-listing-title', entry.title || 'Untitled party'));
    if (isOwn) titleRow.append(createTextElement('span', 'party-listing-tag own', 'Your listing'));
    const purposeClass = String(entry.purpose).toLowerCase() === 'hunting' ? 'on' : String(entry.purpose).toLowerCase() === 'trade' ? 'warn' : '';
    titleRow.append(createTextElement('span', `party-pill${purposeClass ? ` ${purposeClass}` : ''}`, entry.purpose || 'Hunting'));
    main.append(titleRow);

    const meta = [];
    if (entry.leader) meta.push(`Leader: ${entry.leader}`);
    if (entry.race) meta.push(entry.race);
    const listingLimit = entry.experienceAutoShare || entry.itemAutoShare ? 8 : 4;
    meta.push(`Members ${entry.memberCount ?? '?'} / ${listingLimit}`);
    meta.push(`Levels ${entry.minLevel ?? '?'}-${entry.maxLevel ?? '?'}`);
    main.append(createTextElement('span', 'party-listing-meta', meta.join(' · ')));

    const tags = document.createElement('div');
    tags.className = 'party-listing-tags';
    const addTag = (text, icon, active) => {
      const tag = document.createElement('span');
      tag.className = `party-listing-tag${active ? ' on' : ''}`;
      const iconElement = document.createElement('i');
      iconElement.setAttribute('data-lucide', icon);
      iconElement.setAttribute('aria-hidden', 'true');
      tag.append(iconElement, createTextElement('span', '', text));
      tags.append(tag);
    };
    addTag('Exp share', 'sparkles', Boolean(entry.experienceAutoShare));
    addTag('Item share', 'package', Boolean(entry.itemAutoShare));
    addTag('Invites allowed', 'mail', Boolean(entry.allowInvitation));
    main.append(tags);
    row.append(main);

    if (!isOwn) {
      const side = document.createElement('div');
      side.className = 'party-listing-side';
      const join = document.createElement('button');
      join.type = 'button';
      join.disabled = !canAct();
      const joinIcon = document.createElement('i');
      joinIcon.setAttribute('data-lucide', 'user-plus');
      joinIcon.setAttribute('aria-hidden', 'true');
      join.append(joinIcon, createTextElement('span', '', 'Join'));
      join.addEventListener('click', () => void runPartyAction('join-matching', { id: entryId }));
      side.append(join);
      row.append(side);
    }
    listElement.append(row);
  }
}

function getBuffSkillMap() {
  const map = new Map();
  for (const skill of Array.isArray(stateData?.buffSkills) ? stateData.buffSkills : []) {
    map.set(Number(skill.id), skill);
  }
  return map;
}

function skillRowKey(skill) {
  const tab = Number(skill.skillTab);
  const page = Number(skill.skillPage);
  const column = Number(skill.skillColumn);
  if (tab !== 255 && page !== 255 && column !== 255) {
    return `${skill.masteryId}:ui:${tab}:${page}:${column}`;
  }
  if (skill.basicGroup && skill.basicGroup !== 'xxx') {
    return `${skill.masteryId}:${String(skill.basicGroup).replace(/_[A-Z]$/, '')}`;
  }
  if (Number(skill.groupId) > 0) return `${skill.masteryId}:g:${skill.groupId}`;
  return `${skill.masteryId}:i:${skill.id}`;
}

function filterLatestBuffSkills(skills) {
  const groups = new Map();
  for (const skill of skills) {
    const key = skillRowKey(skill);
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(skill);
  }
  const result = [];
  for (const group of groups.values()) {
    const first = group[0];
    const hasUiLayout = Number(first.skillTab) !== 255 && Number(first.skillPage) !== 255 && Number(first.skillColumn) !== 255;
    let candidates = group;
    if (hasUiLayout) {
      const highestRow = Math.max(...group.map((skill) => Number(skill.skillRow) || 0));
      candidates = group.filter((skill) => (Number(skill.skillRow) || 0) === highestRow);
    }
    const highestLevel = Math.max(...candidates.map((skill) => Number(skill.level) || 0));
    result.push(...candidates.filter((skill) => (Number(skill.level) || 0) === highestLevel));
  }
  return result;
}

function getAvailableBuffSkills(member) {
  const used = new Set((member.buffs || []).map(Number));
  let skills = (Array.isArray(stateData?.buffSkills) ? stateData.buffSkills : []).filter((skill) => !used.has(Number(skill.id)));
  if (config?.buffing?.hideLowerSkills) skills = filterLatestBuffSkills(skills);
  return skills;
}

function createSkillIcon(skill) {
  const box = document.createElement('span');
  box.className = 'party-buff-skill-icon';
  const profile = state.selectedProfile;
  if (!profile || !skill?.id) {
    box.textContent = createInitials(skill?.name);
    return box;
  }
  const image = document.createElement('img');
  image.src = `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${skill.id}`;
  image.alt = '';
  image.draggable = false;
  image.loading = 'lazy';
  image.addEventListener('error', () => {
    if (image.parentNode) image.replaceWith(document.createTextNode(createInitials(skill.name)));
  });
  box.append(image);
  return box;
}

function renderBuffing() {
  if (!config) return;
  const buffing = config.buffing;
  const selectedGroup = buffing.selectedGroup || buffing.groups[0] || 'Default';
  const groups = buffing.groups;
  buffingGroups.replaceChildren();

  for (const group of groups) {
    const count = buffing.members.filter((member) => String(member.group).toLowerCase() === group.toLowerCase()).length;
    const row = document.createElement('div');
    row.className = 'party-group-row';
    const button = document.createElement('button');
    button.type = 'button';
    button.className = `party-group-item${group.toLowerCase() === selectedGroup.toLowerCase() ? ' active' : ''}`;
    const icon = document.createElement('i');
    icon.setAttribute('data-lucide', group.toLowerCase() === selectedGroup.toLowerCase() ? 'check' : 'users');
    icon.setAttribute('aria-hidden', 'true');
    button.append(icon, createTextElement('span', '', group), createTextElement('span', 'party-group-count', String(count)));
    button.addEventListener('click', () => {
      config.buffing.selectedGroup = group;
      markConfigDirty('buffing');
      renderBuffing();
    });
    row.append(button);

    const rename = document.createElement('button');
    rename.type = 'button';
    rename.className = 'icon-button';
    rename.title = 'Rename group';
    rename.setAttribute('aria-label', `Rename ${group}`);
    const renameIcon = document.createElement('i');
    renameIcon.setAttribute('data-lucide', 'pencil');
    renameIcon.setAttribute('aria-hidden', 'true');
    rename.append(renameIcon);
    rename.addEventListener('click', (event) => {
      event.stopPropagation();
      const next = window.prompt('Rename buffing group:', group);
      if (next === null) return;
      const name = next.trim();
      if (!name || name.includes(':') || name.includes(';')) return;
      if (groups.some((item) => item.toLowerCase() === name.toLowerCase() && item !== group)) return;
      config.buffing.groups = groups.map((item) => (item === group ? name : item));
      for (const member of config.buffing.members) {
        if (member.group.toLowerCase() === group.toLowerCase()) member.group = name;
      }
      if (selectedGroup.toLowerCase() === group.toLowerCase()) config.buffing.selectedGroup = name;
      markConfigDirty('buffing');
      renderBuffing();
    });
    row.append(rename);

    if (groups.length > 1) {
      const remove = document.createElement('button');
      remove.type = 'button';
      remove.className = 'icon-button';
      remove.title = 'Delete group';
      remove.setAttribute('aria-label', `Delete ${group}`);
      const removeIcon = document.createElement('i');
      removeIcon.setAttribute('data-lucide', 'trash-2');
      removeIcon.setAttribute('aria-hidden', 'true');
      remove.append(removeIcon);
      remove.addEventListener('click', (event) => {
        event.stopPropagation();
        if (!window.confirm(`Delete buffing group "${group}"? Members in it will move to the first remaining group.`)) return;
        const remaining = groups.filter((item) => item !== group);
        const fallback = remaining[0];
        for (const member of config.buffing.members) {
          if (member.group.toLowerCase() === group.toLowerCase()) member.group = fallback;
        }
        config.buffing.groups = remaining;
        if (selectedGroup.toLowerCase() === group.toLowerCase()) config.buffing.selectedGroup = fallback;
        markConfigDirty('buffing');
        renderBuffing();
      });
      row.append(remove);
    }
    buffingGroups.append(row);
  }

  const activeCount = buffing.members.length;
  buffingActiveGroup.replaceChildren();
  const activeIcon = document.createElement('i');
  activeIcon.setAttribute('data-lucide', 'sparkles');
  activeIcon.setAttribute('aria-hidden', 'true');
  buffingActiveGroup.append(activeIcon, createTextElement('span', '', `Active group: ${selectedGroup}`));
  buffingMemberCount.replaceChildren();
  const countIcon = document.createElement('i');
  countIcon.setAttribute('data-lucide', 'users');
  countIcon.setAttribute('aria-hidden', 'true');
  buffingMemberCount.append(countIcon, createTextElement('span', '', `${activeCount} member${activeCount === 1 ? '' : 's'} configured`));
  buffingMembersTitle.textContent = `Members in ${selectedGroup}`;

  buffingMemberGroup.replaceChildren();
  for (const group of groups) {
    const option = document.createElement('option');
    option.value = group;
    option.textContent = group;
    option.selected = group.toLowerCase() === selectedGroup.toLowerCase();
    buffingMemberGroup.append(option);
  }

  const skillMap = getBuffSkillMap();
  const visibleMembers = buffing.members.filter((member) => String(member.group).toLowerCase() === selectedGroup.toLowerCase());
  buffingMembers.replaceChildren();
  if (!visibleMembers.length) {
    buffingMembers.append(createTextElement('div', 'party-empty', 'No members in this buffing group. Add a local or nearby player below.'));
    return;
  }

  for (const member of visibleMembers) {
    const row = document.createElement('div');
    row.className = 'party-buffing-member';
    const nameBox = document.createElement('div');
    nameBox.className = 'party-buffing-member-name';
    nameBox.append(createTextElement('strong', '', member.name), createTextElement('span', '', `Group: ${member.group} · ${member.buffs.length} buff${member.buffs.length === 1 ? '' : 's'}`));
    row.append(nameBox);

    const chips = document.createElement('div');
    chips.className = 'party-buff-chips';
    for (const skillId of member.buffs) {
      const skill = skillMap.get(Number(skillId)) || {
        id: skillId,
        name: `Skill #${skillId}`,
        level: ''
      };
      const chip = document.createElement('span');
      chip.className = 'party-buff-chip';
      chip.append(createSkillIcon(skill));
      chip.append(createTextElement('span', '', skill.level ? `${skill.name} Lv. ${skill.level}` : skill.name));
      const remove = document.createElement('button');
      remove.type = 'button';
      remove.setAttribute('aria-label', `Remove ${skill.name}`);
      remove.textContent = '×';
      remove.addEventListener('click', () => {
        member.buffs = member.buffs.filter((value) => Number(value) !== Number(skillId));
        markConfigDirty('buffing');
        renderBuffing();
      });
      chip.append(remove);
      chips.append(chip);
    }

    const addBuff = document.createElement('button');
    addBuff.type = 'button';
    addBuff.className = 'party-buff-add';
    addBuff.disabled = !stateData?.ready;
    const plusIcon = document.createElement('i');
    plusIcon.setAttribute('data-lucide', 'plus');
    plusIcon.setAttribute('aria-hidden', 'true');
    addBuff.append(plusIcon, createTextElement('span', '', 'Add buff'));
    addBuff.addEventListener('click', () => openBuffSkillMenu(addBuff, member));
    chips.append(addBuff);
    row.append(chips);

    const actions = document.createElement('div');
    actions.className = 'party-buffing-member-actions';
    const removeMember = document.createElement('button');
    removeMember.type = 'button';
    removeMember.className = 'icon-button';
    removeMember.title = 'Remove member from group';
    removeMember.setAttribute('aria-label', `Remove ${member.name} from buffing group`);
    const trashIcon = document.createElement('i');
    trashIcon.setAttribute('data-lucide', 'trash-2');
    trashIcon.setAttribute('aria-hidden', 'true');
    removeMember.append(trashIcon);
    removeMember.addEventListener('click', () => {
      config.buffing.members = config.buffing.members.filter((item) => item !== member);
      markConfigDirty('buffing');
      renderBuffing();
    });
    actions.append(removeMember);
    row.append(actions);
    buffingMembers.append(row);
  }
}

function openBuffSkillMenu(anchor, member) {
  if (!stateData?.ready) return;
  const skills = getAvailableBuffSkills(member);
  if (!skills.length) {
    skillMenu.show(anchor.getBoundingClientRect().left, anchor.getBoundingClientRect().bottom, [{ label: 'No buff skills available', icon: 'sparkles', disabled: true }]);
    refreshIcons();
    return;
  }
  const profile = state.selectedProfile;
  const byMastery = new Map();
  for (const skill of skills) {
    const key = skill.masteryName || 'Ability';
    if (!byMastery.has(key)) byMastery.set(key, []);
    byMastery.get(key).push(skill);
  }
  const items = Array.from(byMastery.entries()).map(([masteryName, masterySkills]) => ({
    label: masteryName,
    icon: 'book-open',
    submenu: masterySkills.map((skill) => ({
      label: skill.level ? `${skill.name} Lv. ${skill.level}` : skill.name,
      iconUrl: profile ? `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${skill.id}` : '',
      action: () => {
        if (!member.buffs.some((value) => Number(value) === Number(skill.id))) {
          member.buffs.push(Number(skill.id));
          markConfigDirty('buffing');
          renderBuffing();
        }
      }
    }))
  }));
  const rect = anchor.getBoundingClientRect();
  skillMenu.show(rect.left, rect.bottom, items);
  refreshIcons();
}

function renderAll() {
  renderPartyStatus();
  renderPendingInvite();
  if (state.partySubview === 'general') {
    renderSummary();
    renderMembers();
    renderLists();
  } else if (state.partySubview === 'matching') {
    renderMatchingState();
    renderMatchingList();
  } else if (state.partySubview === 'buffing') {
    renderBuffing();
  }
  inviteButton.disabled = !canAct();
  refreshIcons();
}

async function runPartyAction(type, payload = {}) {
  const profile = state.selectedProfile;
  if (!profile) return;
  try {
    actionError = '';
    if (type === 'banish') {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/banish`, {
        method: 'POST',
        body: JSON.stringify(payload)
      });
    } else if (type === 'join-matching') {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/matching/join`, {
        method: 'POST',
        body: JSON.stringify(payload)
      });
    } else if (type === 'leave') {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/leave`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    } else if (type === 'invite') {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/invite`, {
        method: 'POST',
        body: JSON.stringify(payload)
      });
    } else if (type === 'respond') {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/invite/respond`, {
        method: 'POST',
        body: JSON.stringify(payload)
      });
    } else if (type === 'matching-create') {
      if (!(await savePartyConfig())) return;
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/matching/create`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    } else if (type === 'matching-change') {
      if (!(await savePartyConfig())) return;
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/matching/change`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    } else if (type === 'matching-delete') {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/party/matching/delete`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    }
    await refreshParty();
  } catch (error) {
    actionError = error.message;
    renderPartyStatus();
  }
}

function markConfigDirty(section = 'general') {
  if (!config) return;
  const name = ['general', 'matching', 'buffing'].includes(section) ? section : 'general';
  dirtySections.add(name);
  configVersion++;
  sectionVersions[name] = configVersion;
  dirty = true;
  schedulePartyConfigSave();
}

function schedulePartyConfigSave(delay = 350) {
  const profile = state.selectedProfile;
  clearTimeout(configSaveTimer);
  configSaveTimer = setTimeout(() => {
    configSaveTimer = null;
    if (profile === state.selectedProfile) void savePartyConfig();
  }, delay);
}

async function savePartyConfig(sections = null) {
  clearTimeout(configSaveTimer);
  configSaveTimer = null;
  const profile = state.selectedProfile;
  if (!profile || !config) return false;
  config.matching.levelFrom = clampNumber(config.matching.levelFrom, 1, 140, 1);
  config.matching.levelTo = clampNumber(config.matching.levelTo, 1, 140, 140);
  if (config.matching.levelFrom > config.matching.levelTo) {
    actionError = 'Party matching level from must not be greater than level to.';
    renderPartyStatus();
    return false;
  }

  const targetSections = (Array.isArray(sections) && sections.length ? sections : Array.from(dirtySections)).filter((section) => ['general', 'matching', 'buffing'].includes(section));
  if (!targetSections.length) return true;

  const snapshot = JSON.parse(JSON.stringify(config));
  const version = configVersion;
  const targetVersions = Object.fromEntries(targetSections.map((section) => [section, sectionVersions[section] || 0]));
  const task = partySaveQueue.then(async () => {
    if (profile !== state.selectedProfile) return false;
    let saved = null;
    try {
      for (const section of targetSections) {
        if (section === 'general') {
          saved = await saveProfileConfig(profile, 'party/config/general', snapshot);
        } else {
          saved = await api(`/v1/profiles/${encodeURIComponent(profile)}/party/config/${section}`, {
            method: 'PUT',
            body: JSON.stringify(snapshot)
          });
        }
        if (profile !== state.selectedProfile) return false;
        if ((sectionVersions[section] || 0) === targetVersions[section]) dirtySections.delete(section);
      }

      savedConfigVersion = Math.max(savedConfigVersion, version);
      if (saved && dirtySections.size === 0 && targetSections.every((section) => (sectionVersions[section] || 0) === targetVersions[section])) {
        config = normalizeConfig(saved);
        configProfile = profile;
        dirty = false;
        actionError = '';
        renderMatchingState();
        renderLists();
        renderBuffing();
        renderPartyStatus();
      } else if (dirtySections.size > 0) {
        schedulePartyConfigSave();
      }
      return true;
    } catch (error) {
      if (profile === state.selectedProfile) {
        dirty = true;
        actionError = error.message;
        renderPartyStatus();
      }
      return false;
    }
  });
  partySaveQueue = task.catch(() => false);
  return task;
}

async function loadMatchingList(page = 0) {
  const profile = state.selectedProfile;
  if (!profile || !canAct()) return;
  matchingListLoading = true;
  matchingListError = '';
  renderMatchingList();
  renderMatchingState();
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/party/matching/list?page=${Math.max(0, Math.min(255, page))}`);
    if (profile !== state.selectedProfile) return;
    const data = response?.data ?? response;
    matchingList = {
      page: Number(data?.page) || 0,
      pageCount: Number(data?.pageCount) || 0,
      parties: Array.isArray(data?.parties) ? data.parties : []
    };
    matchingPage = matchingList.page;
    matchingPageCount = matchingList.pageCount;
    matchingListProfile = profile;
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    matchingListError = error.message;
  } finally {
    if (profile === state.selectedProfile) {
      matchingListLoading = false;
      renderMatchingList();
      renderMatchingState();
      refreshIcons();
    }
  }
}

export async function refreshParty() {
  const profile = state.selectedProfile;
  if (!profile) {
    config = null;
    configProfile = '';
    stateData = null;
    localPlayers = [];
    sessionRunning = false;
    stateError = '';
    actionError = '';
    matchingList = null;
    matchingListProfile = '';
    partySection.hidden = true;
    return;
  }

  partySection.hidden = false;
  const profileChanged = !config || configProfile.toLowerCase() !== profile.toLowerCase();
  const showLoading = profileChanged || !stateData;
  if (showLoading) showViewLoading(`Loading ${profile}...`);
  if (profileChanged) {
    if (openPicker) closePicker(openPicker);
    config = null;
    configProfile = '';
    dirty = false;
    stateData = null;
    localPlayers = [];
    sessionRunning = false;
    stateError = '';
    actionError = '';
    matchingList = null;
    matchingListProfile = '';
    matchingListError = '';
    matchingListLoading = false;
    matchingPage = 0;
    matchingPageCount = 0;
    clearTimeout(configSaveTimer);
    configSaveTimer = null;
    configVersion = 0;
    savedConfigVersion = 0;
    dirtySections = new Set();
    sectionVersions.general = 0;
    sectionVersions.matching = 0;
    sectionVersions.buffing = 0;
    for (const picker of Object.values(playerPickers)) {
      picker.input.value = '';
      picker.selected = null;
    }
    setViewStatus('party', `Loading party data for ${profile}...`);
  }

  try {
    const section = state.partySubview || 'general';
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/party?section=${encodeURIComponent(section)}`);
    if (profile !== state.selectedProfile) return;
    sessionRunning = Boolean(data.sessionRunning);
    stateData = data.state || null;
    if (section !== 'matching') {
      localPlayers = Array.isArray(data.localPlayers) ? data.localPlayers : [];
    }
    stateError = data.stateError || '';

    if (!config || configProfile.toLowerCase() !== profile.toLowerCase()) {
      actionError = '';
      config = normalizeConfig(data.config);
      configProfile = profile;
      dirty = false;
      renderConfigControls();
    }

    renderAll();

    if (state.partySubview === 'matching' && sessionRunning && stateData?.ready && !matchingList && !matchingListLoading && matchingListProfile.toLowerCase() !== profile.toLowerCase()) {
      matchingListProfile = profile;
      void loadMatchingList(0);
    }
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    sessionRunning = false;
    stateData = null;
    localPlayers = [];
    stateError = error.message;
    renderAll();
  } finally {
    if (showLoading) hideViewLoading();
  }
}

function addConfigName(listName, picker) {
  const name = picker.getValue();
  if (!name) return;
  if (!config[listName].some((item) => item.toLowerCase() === name.toLowerCase())) {
    config[listName].push(name);
    markConfigDirty('general');
    renderLists();
  }
  picker.clear();
}

function addBuffingMember(name, group) {
  const cleanName = String(name || '').trim();
  if (!cleanName) return;
  const targetGroup = String(group || config.buffing.selectedGroup || config.buffing.groups[0]).trim();
  if (!config.buffing.groups.some((item) => item.toLowerCase() === targetGroup.toLowerCase())) {
    config.buffing.groups.push(targetGroup);
  }
  let member = config.buffing.members.find((item) => item.name.toLowerCase() === cleanName.toLowerCase());
  if (member) {
    member.group = targetGroup;
  } else {
    member = { name: cleanName, group: targetGroup, buffs: [] };
    config.buffing.members.push(member);
  }
  markConfigDirty('buffing');
  renderBuffing();
}

export function initParty() {
  for (const button of partySubviewButtons) {
    button.addEventListener('click', () => switchPartySubview(button.dataset.partySubview));
  }
  switchPartySubview(state.partySubview, { persist: false, refresh: false });

  playerPickers.invite = createPlayerPicker(document.getElementById('party-invite-picker-host'), {
    placeholder: 'Invite player...'
  });
  playerPickers.autoJoinName = createPlayerPicker(document.getElementById('party-autojoin-name-picker-host'), {
    placeholder: 'Search local or nearby players...',
    onInput: (value) => {
      if (!config) return;
      config.autoJoinTargetName = value.trim();
      markConfigDirty('general');
    }
  });
  playerPickers.autoPartyAdd = createPlayerPicker(document.getElementById('party-autoparty-picker-host'), {
    placeholder: 'Search local or nearby players...'
  });
  playerPickers.master = createPlayerPicker(document.getElementById('party-master-picker-host'), {
    placeholder: 'Party master...',
    onInput: (value) => {
      if (!config) return;
      config.masterCharacterName = value.trim();
      markConfigDirty('general');
    }
  });
  playerPickers.commandAdd = createPlayerPicker(document.getElementById('party-command-picker-host'), {
    placeholder: 'Search local or nearby players...'
  });
  playerPickers.buffingMemberAdd = createPlayerPicker(document.getElementById('party-buffing-member-picker-host'), { placeholder: 'Search local or nearby players...' });

  document.addEventListener('mousedown', (event) => {
    if (!openPicker) return;
    if (event.target.closest('.party-player-combobox') === openPicker.root) return;
    closePicker(openPicker);
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && openPicker) closePicker(openPicker);
  });

  for (const input of optionInputs) {
    input.addEventListener('change', () => {
      if (!config) return;
      const path = input.dataset.partyOption;
      setPath(config, path, input.checked);
      markConfigDirty(path.startsWith('matching.') ? 'matching' : path.startsWith('buffing.') ? 'buffing' : 'general');
      if (path.startsWith('matching.')) renderMatchingState();
      if (path === 'buffing.hideLowerSkills') renderBuffing();
    });
  }
  for (const input of textInputs) {
    input.addEventListener('input', () => {
      if (!config) return;
      const path = input.dataset.partyText;
      setPath(config, path, input.value);
      markConfigDirty(path.startsWith('matching.') ? 'matching' : 'general');
    });
  }
  for (const input of numberInputs) {
    input.addEventListener('input', () => {
      if (!config) return;
      const path = input.dataset.partyNumber;
      setPath(config, path, clampNumber(input.value, Number(input.min) || 1, Number(input.max) || 140, 1));
      markConfigDirty(path.startsWith('matching.') ? 'matching' : 'general');
    });
  }
  matchingPurpose.addEventListener('change', () => {
    if (!config) return;
    config.matching.purpose = normalizePurpose(matchingPurpose.value);
    markConfigDirty('matching');
  });

  autoPartyAddButton.addEventListener('click', () => addConfigName('autoPartyList', playerPickers.autoPartyAdd));
  commandAddButton.addEventListener('click', () => addConfigName('commandAllowedPlayers', playerPickers.commandAdd));

  inviteButton.addEventListener('click', () => {
    const player = playerPickers.invite.getSelected();
    if (!player || !player.uniqueId) {
      actionError = 'Select a local or nearby player to invite.';
      renderPartyStatus();
      return;
    }
    void runPartyAction('invite', { uniqueId: player.uniqueId }).then(() => {
      if (!actionError) playerPickers.invite.clear();
    });
  });

  leaveButton.addEventListener('click', () => {
    if (!window.confirm('Leave the current party?')) return;
    void runPartyAction('leave');
  });

  inviteAccept.addEventListener('click', () => void runPartyAction('respond', { accept: true }));
  inviteRefuse.addEventListener('click', () => void runPartyAction('respond', { accept: false }));

  matchingCreate.addEventListener('click', () => void runPartyAction('matching-create'));
  matchingChange.addEventListener('click', () => void runPartyAction('matching-change'));
  matchingDelete.addEventListener('click', () => {
    if (!window.confirm('Delete the active party matching listing?')) return;
    void runPartyAction('matching-delete');
  });
  matchingRefresh.addEventListener('click', () => void loadMatchingList(matchingPage));
  listRefresh.addEventListener('click', () => void loadMatchingList(matchingPage));
  listPrev.addEventListener('click', () => {
    if (matchingPage > 0) void loadMatchingList(matchingPage - 1);
  });
  listNext.addEventListener('click', () => {
    if (matchingPage + 1 < matchingPageCount) void loadMatchingList(matchingPage + 1);
  });

  addGroupButton.addEventListener('click', () => {
    if (!config) return;
    const name = newGroupInput.value.trim();
    if (!name || name.includes(':') || name.includes(';')) return;
    if (config.buffing.groups.some((item) => item.toLowerCase() === name.toLowerCase())) {
      config.buffing.selectedGroup = config.buffing.groups.find((item) => item.toLowerCase() === name.toLowerCase());
    } else {
      config.buffing.groups.push(name);
      config.buffing.selectedGroup = name;
    }
    newGroupInput.value = '';
    markConfigDirty('buffing');
    renderBuffing();
  });

  addMemberButton.addEventListener('click', () => {
    if (!config) return;
    const picker = playerPickers.buffingMemberAdd;
    addBuffingMember(picker.getValue(), buffingMemberGroup.value || config.buffing.selectedGroup);
    picker.clear();
  });

  addPartyMembersButton.addEventListener('click', () => {
    if (!config) return;
    const names = (Array.isArray(stateData?.members) ? stateData.members : []).map((member) => String(member?.name || '').trim()).filter(Boolean);
    for (const name of names) addBuffingMember(name, config.buffing.selectedGroup);
  });
}
