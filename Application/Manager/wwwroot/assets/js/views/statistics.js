import { api } from '../api.js';
import { state } from '../state.js';
import { refreshIcons } from '../ui/dom.js';

const optionInputs = Array.from(document.querySelectorAll('[data-statistics-option]'));
const enabledCount = document.getElementById('statistics-enabled-count');
const refreshButton = document.getElementById('statistics-refresh');
const optionKeys = ['spPerHour', 'itemsPerHour', 'killsPerHour', 'goldPerHour', 'expPerHour', 'spGained', 'itemsPicked', 'levelUps', 'kills', 'goldGained', 'expGained', 'deaths', 'bottingTime'];

let config = null;
let configProfile = '';
let configVersion = 0;
let savedVersion = 0;
let saveTimer = null;
let saveQueue = Promise.resolve();
let refreshCallback = null;

function normalizeConfig(raw) {
  const source = raw || {};
  const result = {};
  for (const key of optionKeys) result[key] = source[key] !== false;
  return result;
}

function updateCount() {
  const enabled = config ? optionKeys.filter((key) => config[key]).length : 0;
  enabledCount.textContent = `${enabled} / ${optionKeys.length}`;
}

function renderConfigControls() {
  for (const input of optionInputs) {
    const key = input.dataset.statisticsOption;
    input.disabled = !config || !state.selectedProfile;
    input.checked = config ? config[key] !== false : false;
  }
  updateCount();
  refreshIcons();
}

function scheduleSave() {
  const profile = state.selectedProfile;
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => {
    saveTimer = null;
    if (profile === state.selectedProfile) void saveConfig();
  }, 250);
}

async function saveConfig() {
  clearTimeout(saveTimer);
  saveTimer = null;
  const profile = state.selectedProfile;
  if (!profile || !config) return false;
  const snapshot = { ...config };
  const version = configVersion;
  const task = saveQueue.then(async () => {
    if (profile !== state.selectedProfile) return false;
    try {
      const saved = await api(`/v1/profiles/${encodeURIComponent(profile)}/statistics`, {
        method: 'PUT',
        body: JSON.stringify(snapshot)
      });
      if (profile !== state.selectedProfile) return false;
      if (version >= savedVersion) {
        savedVersion = version;
        if (version === configVersion) {
          config = normalizeConfig(saved);
          updateCount();
        }
      }
      await refreshCallback?.();
      return true;
    } catch (error) {
      console.error(error);
      return false;
    }
  });
  saveQueue = task.catch(() => false);
  return task;
}

export async function refreshStatisticsConfig() {
  const profile = state.selectedProfile;
  if (!profile) {
    config = null;
    configProfile = '';
    renderConfigControls();
    return;
  }

  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/statistics`);
    if (profile !== state.selectedProfile) return;
    if (!config || configProfile.toLowerCase() !== profile.toLowerCase()) {
      clearTimeout(saveTimer);
      saveTimer = null;
      configVersion = 0;
      savedVersion = 0;
      config = normalizeConfig(data);
      configProfile = profile;
      renderConfigControls();
    }
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    console.error(error);
  }
}

export function initStatistics({ onRefresh } = {}) {
  refreshCallback = onRefresh || null;

  for (const input of optionInputs) {
    input.addEventListener('change', () => {
      if (!config) return;
      const key = input.dataset.statisticsOption;
      config[key] = input.checked;
      configVersion++;
      updateCount();
      scheduleSave();
    });
  }

  refreshButton?.addEventListener('click', async () => {
    await refreshStatisticsConfig();
    await refreshCallback?.();
  });

  renderConfigControls();
}
