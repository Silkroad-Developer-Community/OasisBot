import { api } from '../api.js';
import { state, findClientForProfile, findSessionForProfile, isProfileRunning, saveUiState } from '../state.js';
import { createIcon, refreshIcons, setMessage } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';
import { loadPlayerInfo } from '../ui/info-loaders.js';
import { openPlayerInspector } from './map.js';
import { openAddClientForm, openAddProfileForm, openEditClientForm, openEditProfileForm } from './setup.js';
import { openClientOptions } from './client-options.js';
import { fetchProfileState, getActionDefinition, getProfileActionIds, runAction, runActionOnProfiles } from './actions.js';

const clientsList = document.getElementById('clients');
const contextMenu = createContextMenu();
const hotkeyHint = document.getElementById('profile-hotkey-hint');

let refreshCallback = null;
let hotkeyDigits = '';
let hotkeyCommitTimer = null;
let hotkeyHideTimer = null;
const HOTKEY_COMMIT_DELAY_MS = 550;
const HOTKEY_HIDE_DELAY_MS = 900;

function selectProfile(profile, { toggle = false } = {}) {
  if (!profile) return;
  const client = findClientForProfile(profile);
  const currentClient = findClientForProfile(state.selectedProfile);
  const sameClient = client && currentClient && client.name.toLowerCase() === currentClient.name.toLowerCase();

  if (toggle && state.selectedProfile) {
    if (!sameClient) return;
    const lower = profile.toLowerCase();
    const activeLower = state.selectedProfile.toLowerCase();
    const selected = new Set((state.selectedProfiles || []).map((item) => item.toLowerCase()));

    if (selected.has(lower)) {
      if (lower === activeLower) return;
      selected.delete(lower);
      state.selectedProfiles = (client.profiles || []).filter((item) => selected.has(item.toLowerCase()));
    } else {
      selected.add(lower);
      state.selectedProfiles = (client.profiles || []).filter((item) => selected.has(item.toLowerCase()));
    }
    renderProfiles();
    refreshCallback();
    return;
  }

  state.selectedProfile = profile;
  state.selectedProfiles = [profile];
  saveUiState();
  setMessage('');
  refreshCallback();
}

function getSelectedClientProfiles() {
  const client = findClientForProfile(state.selectedProfile) || state.clients[0] || null;
  return client?.profiles || [];
}

function hideHotkeyHintSoon() {
  if (!hotkeyHint) return;
  clearTimeout(hotkeyHideTimer);
  hotkeyHideTimer = setTimeout(() => {
    hotkeyHint.hidden = true;
  }, HOTKEY_HIDE_DELAY_MS);
}

function updateHotkeyHint(digits, profiles) {
  if (!hotkeyHint) return;
  const index = Number(digits);
  const profile = index >= 1 && index <= profiles.length ? profiles[index - 1] : '';
  hotkeyHint.textContent = profile ? `Go to profile ${index}: ${profile}` : `No profile #${index}`;
  hotkeyHint.hidden = false;
}

function commitHotkeySelection() {
  const digits = hotkeyDigits;
  hotkeyDigits = '';
  hotkeyCommitTimer = null;
  if (!digits) return;
  const profiles = getSelectedClientProfiles();
  const index = Number(digits);
  const profile = index >= 1 && index <= profiles.length ? profiles[index - 1] : '';
  if (profile) {
    selectProfile(profile);
    if (hotkeyHint) hotkeyHint.textContent = `Selected profile ${index}: ${profile}`;
  } else if (hotkeyHint) {
    hotkeyHint.textContent = `No profile #${index}`;
  }
  hideHotkeyHintSoon();
}

function getAltDigit(event) {
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return '';
  if (/^[0-9]$/.test(event.key)) return event.key;
  if (/^Digit[0-9]$/.test(event.code)) return event.code.slice(5);
  if (/^Numpad[0-9]$/.test(event.code)) return event.code.slice(6);
  return '';
}

function handleProfileHotkey(event) {
  const digit = getAltDigit(event);
  if (!digit) return;
  const target = event.target;
  if (target instanceof HTMLElement && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))) return;

  event.preventDefault();
  if (event.repeat) return;

  clearTimeout(hotkeyCommitTimer);
  clearTimeout(hotkeyHideTimer);
  hotkeyDigits = (hotkeyDigits + digit).slice(-3);
  updateHotkeyHint(hotkeyDigits, getSelectedClientProfiles());
  hotkeyCommitTimer = setTimeout(commitHotkeySelection, HOTKEY_COMMIT_DELAY_MS);
}

function openContextMenu(clientX, clientY, items) {
  contextMenu.show(clientX, clientY, items);
  refreshIcons();
}

function getProfileIndicator(profile) {
  const session = state.sessions.find((item) => item.running && (item.profile || '').toLowerCase() === (profile || '').toLowerCase());
  if (!session) {
    return {
      key: 'offline',
      label: 'Worker stopped',
      icons: [{ name: 'power', className: 'mode offline' }]
    };
  }

  const connected = Boolean(session.gameReady && session.playerConnected);
  const clientless = connected && Boolean(session.clientless);
  const clientRunning = Boolean(session.clientRunning);
  const botRunning = Boolean(session.botRunning);
  const mode = clientless ? 'clientless' : clientRunning ? 'client' : 'starting';
  const icons = [];
  if (clientless) icons.push({ name: 'cloud', className: 'mode clientless' });
  else if (clientRunning) icons.push({ name: 'monitor', className: 'mode client' });
  else icons.push({ name: 'loader-circle', className: 'mode starting' });

  if (!connected && !clientRunning && !botRunning) {
    return { key: 'starting', label: 'Worker starting', icons };
  }

  icons.push({ name: botRunning ? 'play' : 'square', className: `bot ${botRunning ? 'running' : 'stopped'}` });
  const modeLabel = clientless ? 'Clientless' : clientRunning ? 'Client running' : 'Connected';
  return {
    key: `${mode}-bot-${botRunning ? 'running' : 'stopped'}`,
    label: `${modeLabel} · Bot ${botRunning ? 'running' : 'stopped'}`,
    icons
  };
}

function applyProfileIndicator(button, profile) {
  const status = getProfileIndicator(profile);
  let indicator = button.querySelector('.profile-state-indicator');
  if (!indicator) {
    indicator = document.createElement('span');
    indicator.className = 'profile-state-indicator';
    indicator.setAttribute('aria-hidden', 'true');
    button.append(indicator);
  }

  const changed = button.dataset.state !== status.key;
  if (changed || !indicator.childElementCount) {
    indicator.replaceChildren();
    for (const icon of status.icons) {
      const wrapper = document.createElement('span');
      wrapper.className = `profile-state-icon ${icon.className}`;
      const iconElement = document.createElement('i');
      iconElement.setAttribute('data-lucide', icon.name);
      iconElement.setAttribute('aria-hidden', 'true');
      wrapper.append(iconElement);
      indicator.append(wrapper);
    }
  }

  button.dataset.state = status.key;
  button.title = `${profile} — ${status.label}`;
  button.setAttribute('aria-label', `${profile}, ${status.label}`);
  return changed;
}

export function updateProfileIndicators() {
  let changed = false;
  for (const button of clientsList.querySelectorAll('.profile-item')) {
    if (applyProfileIndicator(button, button.dataset.profile)) changed = true;
  }
  if (changed) refreshIcons();
}

function toggleClientSelection(client) {
  const profiles = client?.profiles || [];
  if (!profiles.length || !state.selectedProfile) return;
  const activeClient = findClientForProfile(state.selectedProfile);
  if (!activeClient || activeClient.name.toLowerCase() !== client.name.toLowerCase()) return;

  const activeLower = state.selectedProfile.toLowerCase();
  const selected = new Set((state.selectedProfiles || []).map((item) => item.toLowerCase()));
  const allSelected = profiles.every((profile) => selected.has(profile.toLowerCase()));

  if (allSelected) {
    state.selectedProfiles = profiles.filter((profile) => profile.toLowerCase() === activeLower);
  } else {
    state.selectedProfiles = [...profiles];
  }

  renderProfiles();
  refreshCallback();
}

export function renderProfiles() {
  clientsList.replaceChildren();
  for (const client of state.clients) {
    const group = document.createElement('div');
    group.className = 'client-group';
    group.dataset.client = client.name;

    const header = document.createElement('button');
    header.type = 'button';
    header.className = 'client-header';
    header.title = client.name;
    header.setAttribute('aria-label', client.name);
    const headerText = document.createElement('span');
    headerText.className = 'client-header-text';
    const name = document.createElement('span');
    name.className = 'client-name';
    name.textContent = client.name;
    const path = document.createElement('span');
    path.className = 'client-path';
    path.textContent = client.installPath;
    path.title = client.installPath;
    headerText.append(name, path);
    header.append(createIcon('server'), headerText);
    header.addEventListener('click', (event) => {
      if (event.ctrlKey || event.metaKey) {
        toggleClientSelection(client);
        return;
      }
      selectProfile(client.profiles?.[0]);
    });
    group.append(header);

    const profileList = document.createElement('div');
    profileList.className = 'client-profiles';
    for (const profile of client.profiles || []) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'profile-item';
      button.dataset.profile = profile;
      button.title = profile;
      button.setAttribute('aria-label', profile);
      const label = document.createElement('span');
      label.className = 'profile-label';
      label.textContent = profile;
      button.append(createIcon('user-round'), label);
      applyProfileIndicator(button, profile);
      button.classList.toggle('selected', profile.toLowerCase() === (state.selectedProfile || '').toLowerCase());
      button.classList.toggle('multi-selected', profile.toLowerCase() !== (state.selectedProfile || '').toLowerCase() && (state.selectedProfiles || []).some((item) => item.toLowerCase() === profile.toLowerCase()));
      button.addEventListener('click', (event) => {
        selectProfile(profile, { toggle: event.ctrlKey || event.metaKey });
      });
      profileList.append(button);
    }
    if (!profileList.childElementCount) {
      const empty = document.createElement('span');
      empty.className = 'empty-profiles';
      empty.textContent = 'No profiles';
      profileList.append(empty);
    }
    group.append(profileList);
    clientsList.append(group);
  }
  refreshIcons();
}

async function deleteProfile(profile) {
  if (!profile || isProfileRunning(profile)) return;
  if (!window.confirm(`Remove ${profile} and delete its settings, autologin accounts, and logs? This cannot be undone.`)) return;
  try {
    await api('/v1/profiles', {
      method: 'DELETE',
      body: JSON.stringify({ profile })
    });
    state.selectedProfiles = (state.selectedProfiles || []).filter((item) => item.toLowerCase() !== profile.toLowerCase());
    if ((state.selectedProfile || '').toLowerCase() === profile.toLowerCase()) {
      state.selectedProfile = '';
      saveUiState();
    }
    await refreshCallback();
  } catch (error) {
    setMessage(error.message);
  }
}

async function removeClient(clientName) {
  if (!window.confirm(`Remove client '${clientName}' and delete its entire directory, including all profiles, accounts, and logs?`)) return;
  try {
    await api(`/v1/clients/${encodeURIComponent(clientName)}`, {
      method: 'DELETE'
    });
    await refreshCallback();
  } catch (error) {
    setMessage(error.message);
  }
}

function getClientRunningSessions(client, sessions = state.sessions) {
  const profiles = new Set((client.profiles || []).map((profile) => profile.toLowerCase()));
  return sessions.filter((session) => session.running && profiles.has((session.profile || '').toLowerCase()));
}

async function refreshRunningSessions() {
  try {
    state.sessions = await api('/v1/sessions');
  } catch {
    // Fall back to the last known session list if the manager is busy.
  }
  return state.sessions;
}

async function launchAllProfiles(client, action) {
  await refreshRunningSessions();
  for (const profile of client.profiles || []) {
    if (findSessionForProfile(profile)) continue;
    await runAction(action, refreshCallback, profile);
  }
}

async function stopAllProfiles(client) {
  const sessions = getClientRunningSessions(client, await refreshRunningSessions());
  if (!sessions.length) return;
  try {
    for (const session of sessions) {
      await api(`/v1/sessions/${session.id}`, { method: 'DELETE' });
    }
    await refreshCallback();
  } catch (error) {
    setMessage(error.message);
  }
}

async function startAllBots(client) {
  const sessions = getClientRunningSessions(client, await refreshRunningSessions());
  if (!sessions.length) return;
  try {
    for (const session of sessions) {
      await api(`/v1/sessions/${session.id}/actions/start-bot`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    }
    await refreshCallback();
  } catch (error) {
    setMessage(error.message);
  }
}

async function stopAllBots(client) {
  const sessions = getClientRunningSessions(client, await refreshRunningSessions());
  if (!sessions.length) return;
  try {
    for (const session of sessions) {
      await api(`/v1/sessions/${session.id}/actions/stop-bot`, {
        method: 'POST',
        body: JSON.stringify({})
      });
    }
    await refreshCallback();
  } catch (error) {
    setMessage(error.message);
  }
}

async function updateProfileVolume(profile, volume) {
  try {
    const result = await api(`/v1/profiles/${encodeURIComponent(profile)}/volume`, {
      method: 'PUT',
      body: JSON.stringify({ volume })
    });
    if (state.profileState?.profile?.toLowerCase() === profile.toLowerCase()) {
      state.profileState = { ...state.profileState, clientVolume: Number(result?.volume ?? volume) };
    }
  } catch (error) {
    setMessage(error.message);
  }
}

export function initProfiles({ refresh }) {
  refreshCallback = refresh;
  document.addEventListener('keydown', handleProfileHotkey, true);

  document.addEventListener('contextmenu', async (event) => {
    if (event.defaultPrevented) return;

    const profileButton = event.target.closest('.profile-item');
    if (profileButton) {
      event.preventDefault();
      const profile = profileButton.dataset.profile;
      const profileLower = profile.toLowerCase();
      const selectedLower = new Set((state.selectedProfiles || []).map((item) => item.toLowerCase()));
      const targetProfiles = selectedLower.has(profileLower) ? [...new Set([...(state.selectedProfiles || []), profile])] : [profile];
      const states = await Promise.all(targetProfiles.map((item) => fetchProfileState(item)));
      const profileState = states.find((item) => (item?.profile || '').toLowerCase() === profileLower) || states[0];
      const actionIds = [];
      for (const item of states) {
        for (const action of getProfileActionIds(item)) {
          if (!actionIds.includes(action)) actionIds.push(action);
        }
      }
      const useBatch = targetProfiles.length > 1;
      const actionItems = actionIds.map((action) => {
        const definition = getActionDefinition(action);
        return {
          label: definition.label,
          icon: definition.icon,
          danger: definition.danger,
          action: () => (useBatch ? runActionOnProfiles(action, refreshCallback, targetProfiles) : runAction(action, refreshCallback, profile))
        };
      });
      openContextMenu(event.clientX, event.clientY, [
        ...actionItems,
        { separator: true },
        {
          label: 'Info',
          icon: 'info',
          action: () =>
            void openPlayerInspector(profile, 'Player info', () => loadPlayerInfo(profile), profile)
        },
        {
          type: 'slider',
          label: 'Volume',
          min: 0,
          max: 100,
          step: 1,
          value: Number(profileState?.clientVolume ?? 100),
          format: (value) => `${value}%`,
          onChange: (value) => {
            void updateProfileVolume(profile, value);
          }
        },
        { separator: true },
        {
          label: 'Edit',
          icon: 'pencil',
          disabled: isProfileRunning(profile),
          action: () => openEditProfileForm(profile)
        },
        {
          label: 'Remove',
          icon: 'trash-2',
          disabled: isProfileRunning(profile),
          action: async () => {
            state.selectedProfile = profile;
            await deleteProfile(profile);
          }
        }
      ]);
      return;
    }

    const clientGroup = event.target.closest('.client-group');
    if (clientGroup) {
      event.preventDefault();
      const clientName = clientGroup.dataset.client;
      const client = state.clients.find((item) => item.name === clientName);
      if (!client) return;
      const running = state.sessions.some((session) => session.running && (client.profiles || []).some((profile) => profile.toLowerCase() === session.profile.toLowerCase()));
      openContextMenu(event.clientX, event.clientY, [
        {
          label: 'Launch all',
          icon: 'play',
          disabled: !client.profiles?.length,
          submenu: [
            {
              label: 'Launch clients',
              icon: 'monitor-play',
              disabled: !client.profiles?.length,
              action: () => launchAllProfiles(client, 'launch-client')
            },
            {
              label: 'Launch clientless',
              icon: 'cloud',
              disabled: !client.profiles?.length,
              action: () => launchAllProfiles(client, 'launch-clientless')
            }
          ]
        },
        {
          label: 'Start all bots',
          icon: 'play',
          disabled: !running,
          action: () => startAllBots(client)
        },
        {
          label: 'Stop all bots',
          icon: 'square',
          disabled: !running,
          action: () => stopAllBots(client)
        },
        {
          label: 'Stop all workers',
          icon: 'octagon-x',
          danger: true,
          disabled: !running,
          action: () => stopAllProfiles(client)
        },
        {
          label: 'Add profile',
          icon: 'user-plus',
          action: () => openAddProfileForm(client.name)
        },
        {
          label: 'Edit',
          icon: 'pencil',
          action: () => openEditClientForm(client)
        },
        {
          label: 'Game options',
          icon: 'sliders-horizontal',
          action: () => void openClientOptions(client.name)
        },
        { separator: true },
        {
          label: 'Remove',
          icon: 'trash-2',
          disabled: running,
          action: () => removeClient(client.name)
        }
      ]);
      return;
    }

    if (event.target.closest('main')) return;
    if (event.target.closest('input, textarea, select, button, a, label, pre, code')) return;

    event.preventDefault();
    openContextMenu(event.clientX, event.clientY, [
      {
        label: 'Add client',
        icon: 'server',
        action: () => openAddClientForm()
      },
      {
        label: 'Add profile',
        icon: 'user-plus',
        disabled: state.clients.length === 0,
        action: () => openAddProfileForm()
      },
      {
        label: 'Delete selected profile',
        icon: 'trash-2',
        disabled: !state.selectedProfile || isProfileRunning(state.selectedProfile),
        action: () => deleteProfile(state.selectedProfile)
      }
    ]);
  });
}
