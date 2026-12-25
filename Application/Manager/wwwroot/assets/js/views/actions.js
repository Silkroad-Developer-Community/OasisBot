import { api, withPathRepair } from '../api.js';
import { state, findClientForProfile, findSessionForProfile } from '../state.js';
import { createIcon, refreshIcons, setMessage } from '../ui/dom.js';
import { updateAuthPrompt } from '../ui/auth-prompt.js';

const actionsContainer = document.getElementById('actions');
const actionsButtons = document.getElementById('actions-buttons');
const actionsProfile = document.getElementById('actions-profile');
const actionsMessage = document.getElementById('actions-message');

const actionDefinitions = {
  'launch-client': { label: 'Launch client', icon: 'monitor-play' },
  'launch-clientless': { label: 'Launch clientless', icon: 'cloud' },
  show: { label: 'Show client', icon: 'eye' },
  hide: { label: 'Hide client', icon: 'eye-off' },
  'go-clientless': { label: 'Go clientless', icon: 'cloud' },
  'attach-client': { label: 'Attach client', icon: 'monitor-up' },
  'start-bot': { label: 'Start bot', icon: 'play' },
  'stop-bot': { label: 'Stop bot', icon: 'square' },
  disconnect: { label: 'Disconnect', icon: 'unplug' },
  'stop-worker': { label: 'Stop worker', icon: 'octagon-x', danger: true }
};

export function getActionDefinition(action) {
  return actionDefinitions[action] || { label: action, icon: 'circle' };
}

export function getProfileActionIds(profileState) {
  const profile = profileState || {};
  if (!profile.sessionRunning) return ['launch-client', 'launch-clientless'];

  const items = [];
  if (profile.clientRunning) {
    items.push(profile.clientVisible ? 'hide' : 'show');
    items.push('go-clientless');
  } else if (profile.gameReady && profile.playerConnected) {
    items.push('attach-client');
  } else {
    items.push('launch-client');
    if (!profile.gameReady || !profile.playerConnected) items.push('launch-clientless');
  }

  if (profile.gameReady && profile.playerConnected) {
    items.push(profile.botRunning ? 'stop-bot' : 'start-bot');
  }
  if (profile.gameReady || profile.playerConnected) items.push('disconnect');
  items.push('stop-worker');
  return items;
}

function fallbackProfileState(profile) {
  const session = findSessionForProfile(profile);
  return {
    profile,
    sessionRunning: Boolean(session),
    clientRunning: false,
    clientVisible: true,
    gameReady: false,
    playerConnected: false,
    botRunning: false
  };
}

export function renderActions() {
  actionsButtons.replaceChildren();
  actionsProfile.textContent = state.selectedProfile || '';
  actionsProfile.title = state.selectedProfile || '';
  if (!state.selectedProfile) {
    actionsContainer.hidden = Boolean(actionsMessage.hidden);
    return;
  }

  actionsContainer.hidden = false;
  const profileState = state.profileState && (state.profileState.profile || '').toLowerCase() === state.selectedProfile.toLowerCase() ? state.profileState : fallbackProfileState(state.selectedProfile);

  for (const action of getProfileActionIds(profileState)) {
    const definition = getActionDefinition(action);
    const button = document.createElement('button');
    button.type = 'button';
    button.dataset.action = action;
    if (definition.danger) button.classList.add('danger-action');
    button.append(createIcon(definition.icon), createText(definition.label));
    actionsButtons.append(button);
  }

  const consoleButton = document.createElement('button');
  consoleButton.type = 'button';
  consoleButton.dataset.consoleToggle = 'true';
  consoleButton.title = 'Toggle console';
  if (state.consoleOpen) consoleButton.classList.add('active');
  consoleButton.append(createIcon('terminal'), createText('Console'));
  actionsButtons.append(consoleButton);
  refreshIcons();
}

function createText(text) {
  const span = document.createElement('span');
  span.className = 'action-label';
  span.textContent = text;
  return span;
}

export async function fetchProfileState(profile) {
  if (!profile) return null;
  try {
    return await api(`/v1/profiles/${encodeURIComponent(profile)}/state`);
  } catch {
    return {
      profile,
      sessionRunning: Boolean(findSessionForProfile(profile)),
      clientRunning: false,
      clientVisible: true,
      gameReady: false,
      playerConnected: false,
      botRunning: false
    };
  }
}

export async function refreshProfileState() {
  const profile = state.selectedProfile;
  if (!profile) {
    state.profileState = null;
    renderActions();
    return;
  }

  const profileState = await fetchProfileState(profile);
  if (profile !== state.selectedProfile) return;
  state.profileState = profileState;
  renderActions();
  updateAuthPrompt(profile, profileState?.authPrompt || null);
  window.dispatchEvent(new CustomEvent('profile-state-changed', { detail: { profile } }));
}

async function executeProfileAction(action, profile) {
  await withPathRepair(
    async () => {
      let session = findSessionForProfile(profile);
      if (action === 'disconnect' && !session) throw new Error('No running worker for this profile.');
      if (action === 'stop-worker') {
        if (!session) throw new Error('No running worker for this profile.');
        await api(`/v1/sessions/${session.id}`, { method: 'DELETE' });
        return;
      }
      if (!session) {
        session = await api('/v1/sessions', {
          method: 'POST',
          body: JSON.stringify({ profile })
        });
        state.sessions.push(session);
      }
      await api(`/v1/sessions/${session.id}/actions/${action}`, {
        method: 'POST',
        body: JSON.stringify({})
      });
      if (action === 'disconnect' && state.profileState?.profile?.toLowerCase() === profile.toLowerCase()) {
        state.profileState = {
          ...state.profileState,
          gameReady: false,
          playerConnected: false,
          botRunning: false,
          clientRunning: false,
          clientVisible: false
        };
        renderActions();
      }
    },
    () => findClientForProfile(profile)
  );
}

export async function runAction(action, refresh, profile = state.selectedProfile) {
  if (!profile) return;
  try {
    await executeProfileAction(action, profile);
    await refresh();
  } catch (error) {
    setMessage(error.message);
  }
}

export async function runActionOnProfiles(action, refresh, profiles) {
  const unique = [];
  const seen = new Set();
  for (const profile of profiles || []) {
    if (!profile) continue;
    const key = profile.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    unique.push(profile);
  }
  if (!unique.length) return;

  const states = await Promise.all(unique.map((profile) => fetchProfileState(profile)));
  let applied = 0;
  let skipped = 0;
  const errors = [];

  for (let index = 0; index < unique.length; index++) {
    const profile = unique[index];
    const profileState = states[index];
    if (!profileState || !getProfileActionIds(profileState).includes(action)) {
      skipped += 1;
      continue;
    }
    try {
      await executeProfileAction(action, profile);
      applied += 1;
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  await refresh();
  const label = getActionDefinition(action).label;
  if (errors.length) {
    setMessage(`${label} failed for ${errors.join('; ')}`);
  } else if (skipped > 0) {
    setMessage(`${label} applied to ${applied} profile${applied === 1 ? '' : 's'}; skipped ${skipped}.`);
  }
}

export function initActions({ refresh }) {
  actionsContainer.addEventListener('click', (event) => {
    const button = event.target.closest('button[data-action]');
    if (!button) return;
    const active = state.selectedProfile;
    const selected = (state.selectedProfiles || []).filter(Boolean);
    const activeSelected = selected.some((profile) => profile.toLowerCase() === (active || '').toLowerCase());
    const targets = activeSelected && selected.length > 0 ? selected : active ? [active] : [];
    if (!targets.length) return;
    if (targets.length > 1) void runActionOnProfiles(button.dataset.action, refresh, targets);
    else void runAction(button.dataset.action, refresh, targets[0]);
  });
}
