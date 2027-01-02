const STORAGE_KEY = 'oasisbot.manager.ui';
const supportedViews = ['overview', 'map', 'training', 'skills', 'leveling', 'protection', 'inventory', 'items', 'pets', 'quests', 'chat', 'party', 'quality-of-life'];

function loadSavedUiState() {
  try {
    const parsed = JSON.parse(localStorage.getItem(STORAGE_KEY) || '{}');
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

const savedUi = loadSavedUiState();

export const state = {
  clients: [],
  sessions: [],
  autologin: null,
  training: null,
  trainingMessage: '',
  selectedProfile: typeof savedUi.selectedProfile === 'string' ? savedUi.selectedProfile : '',
  selectedProfiles: [],
  activeView: typeof savedUi.activeView === 'string' && savedUi.activeView ? savedUi.activeView : 'overview',
  secondaryView: typeof savedUi.secondaryView === 'string' ? savedUi.secondaryView : '',
  peekView: '',
  consoleOpen: Boolean(savedUi.consoleOpen),
  consoleTab: ['status', 'logs', 'report', 'python'].includes(savedUi.consoleTab) ? savedUi.consoleTab : 'status',
  partySubview: ['general', 'matching', 'buffing'].includes(savedUi.partySubview) ? savedUi.partySubview : 'general',
  profileSidebarCollapsed: Boolean(savedUi.profileSidebarCollapsed),
  profileState: null
};

export function saveUiState() {
  try {
    localStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({
        selectedProfile: state.selectedProfile,
        activeView: state.activeView,
        secondaryView: state.secondaryView,
        consoleOpen: state.consoleOpen,
        consoleTab: state.consoleTab,
        partySubview: state.partySubview,
        profileSidebarCollapsed: state.profileSidebarCollapsed
      })
    );
  } catch {
    // Ignore storage errors (private mode, quota, etc.).
  }
}

export function isViewVisible(view) {
  return state.activeView === view || state.secondaryView === view || state.peekView === view;
}

export function visibleViews() {
  return [state.activeView, state.secondaryView, state.peekView].filter((view, index, views) => view && views.indexOf(view) === index);
}

export function allProfiles() {
  return state.clients.flatMap((client) => client.profiles || []);
}

export function findClientForProfile(profile) {
  if (!profile) return null;
  return state.clients.find((client) => (client.profiles || []).some((item) => item.toLowerCase() === profile.toLowerCase())) || null;
}

export function isNavMeshEnabledForProfile(profile = state.selectedProfile) {
  const client = findClientForProfile(profile);
  return Boolean(client?.navMeshEnabled);
}

export function syncSelectedProfiles() {
  const profiles = allProfiles();
  const active = profiles.find((profile) => profile.toLowerCase() === (state.selectedProfile || '').toLowerCase()) || '';
  state.selectedProfile = active;
  if (!active) {
    state.selectedProfiles = [];
    return;
  }

  const client = findClientForProfile(active);
  const allowed = new Set((client?.profiles || []).map((profile) => profile.toLowerCase()));
  const selected = new Set((state.selectedProfiles || []).map((profile) => String(profile).toLowerCase()));
  selected.add(active.toLowerCase());
  state.selectedProfiles = (client?.profiles || []).filter((profile) => selected.has(profile.toLowerCase()) && allowed.has(profile.toLowerCase()));
}

export function findSessionForProfile(profile) {
  if (!profile) return null;
  const target = profile.toLowerCase();
  return state.sessions.find((item) => (item.profile || '').toLowerCase() === target && item.running) || null;
}

export function isProfileRunning(profile) {
  return Boolean(findSessionForProfile(profile));
}
