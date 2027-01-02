import { api } from '../api.js';
import { state, isNavMeshEnabledForProfile } from '../state.js';
import { getStreamerModeEnabled, saveStreamerMode } from './streamer-mode.js';

const STYLE_ELEMENT_ID = 'custom-css-style';

const modal = document.getElementById('settings-modal');
const openButton = document.getElementById('settings');
const closeButton = document.getElementById('settings-close');
const input = document.getElementById('custom-css-input');
const applyButton = document.getElementById('custom-css-apply');
const resetButton = document.getElementById('custom-css-reset');
const status = document.getElementById('custom-css-status');
const deleteCacheButton = document.getElementById('delete-cache-restart');
const cacheStatus = document.getElementById('cache-maintenance-status');
const generateNavmeshButton = document.getElementById('generate-navmesh-cache');
const navmeshStatus = document.getElementById('navmesh-generation-status');
const streamerModeToggle = document.getElementById('streamer-mode-toggle');
const streamerModeStatus = document.getElementById('streamer-mode-status');

let savedCss = '';
let initialized = false;
let navmeshPollTimer = null;

function getStyleElement() {
  let style = document.getElementById(STYLE_ELEMENT_ID);
  if (!style) {
    style = document.createElement('style');
    style.id = STYLE_ELEMENT_ID;
    document.head.append(style);
  }
  return style;
}

function applyCss(css) {
  getStyleElement().textContent = css || '';
}

function setStatus(message) {
  status.textContent = message;
}

async function fetchCss() {
  const data = await api('/v1/settings/custom-css');
  return data?.css ?? '';
}

async function saveCss(css) {
  const data = await api('/v1/settings/custom-css', {
    method: 'PUT',
    body: JSON.stringify({ css })
  });
  return data?.css ?? css;
}

async function initializeCss() {
  try {
    savedCss = await fetchCss();
    applyCss(savedCss);
    if (!modal.hidden && !input.value) input.value = savedCss;
  } catch (error) {
    setStatus(`Could not load custom CSS: ${error.message}`);
  } finally {
    initialized = true;
  }
}

function setStreamerModeStatus(message) {
  if (streamerModeStatus) streamerModeStatus.textContent = message;
}

function openModal() {
  input.value = savedCss;
  setStatus('');
  if (streamerModeToggle) streamerModeToggle.checked = getStreamerModeEnabled();
  setStreamerModeStatus('');
  void pollNavmeshStatus();
  modal.hidden = false;
  requestAnimationFrame(() => input.focus());
  if (!initialized) void initializeCss();
}

function closeModal() {
  modal.hidden = true;
}

async function saveAndApply(css, successMessage, restoreOnFailure) {
  applyButton.disabled = true;
  resetButton.disabled = true;
  setStatus('Saving...');
  try {
    const saved = await saveCss(css);
    savedCss = saved;
    input.value = savedCss;
    applyCss(savedCss);
    setStatus(successMessage(savedCss));
  } catch (error) {
    if (restoreOnFailure) input.value = savedCss;
    setStatus(error.message);
  } finally {
    applyButton.disabled = false;
    resetButton.disabled = false;
  }
}

function applyInput() {
  void saveAndApply(input.value, (css) => (css.trim() ? 'Custom CSS saved to Profiles.json and applied.' : 'Custom CSS cleared.'), false);
}

function resetCss() {
  input.value = '';
  void saveAndApply('', () => 'Custom CSS reset.', true);
}

function setCacheStatus(message) {
  cacheStatus.textContent = message;
}

function waitForManagerAndReload() {
  const started = Date.now();
  const timer = setInterval(async () => {
    if (Date.now() - started > 60000) {
      clearInterval(timer);
      setCacheStatus('Manager is taking longer than expected to restart.');
      deleteCacheButton.disabled = false;
      return;
    }
    try {
      const response = await fetch('/', { cache: 'no-store' });
      if (!response.ok) return;
      clearInterval(timer);
      window.location.reload();
    } catch {
      // Manager is still restarting.
    }
  }, 1000);
}

async function deleteAllCacheAndRestart() {
  if (!window.confirm('Delete all cached data and restart the manager? All workers and game clients will be stopped.')) return;

  deleteCacheButton.disabled = true;
  setCacheStatus('Deleting cache...');
  try {
    await api('/v1/cache/delete-and-restart', {
      method: 'POST',
      body: JSON.stringify({})
    });
    setCacheStatus('Cache deleted. Restarting manager...');
    waitForManagerAndReload();
  } catch (error) {
    deleteCacheButton.disabled = false;
    setCacheStatus(error.message);
  }
}

function setNavmeshStatus(message) {
  navmeshStatus.textContent = message;
}

function renderNavmeshStatus(status) {
  if (!status) return;
  if (status.running) {
    generateNavmeshButton.disabled = true;
    const current = status.current ? ` · ${status.current}` : '';
    setNavmeshStatus(`Generating NavMesh... ${status.processed}/${status.total}${current}`);
    return;
  }
  const enabled = Boolean(state.selectedProfile) && isNavMeshEnabledForProfile(state.selectedProfile);
  if (!enabled) {
    generateNavmeshButton.disabled = true;
    setNavmeshStatus(state.selectedProfile ? 'NavMesh generation is disabled for this client.' : 'Select a profile first.');
    return;
  }
  generateNavmeshButton.disabled = false;
  if (status.error) {
    setNavmeshStatus(`NavMesh generation failed: ${status.error}`);
  } else if (status.finished) {
    setNavmeshStatus(`All NavMesh cache generated (${status.processed}/${status.total}).`);
  } else {
    setNavmeshStatus('');
  }
}

async function pollNavmeshStatus() {
  if (navmeshPollTimer) {
    clearTimeout(navmeshPollTimer);
    navmeshPollTimer = null;
  }
  try {
    const status = await api('/v1/navmesh/generate');
    renderNavmeshStatus(status);
    if (status?.running) {
      navmeshPollTimer = setTimeout(() => void pollNavmeshStatus(), 750);
    }
  } catch (error) {
    setNavmeshStatus(`Could not read NavMesh generation status: ${error.message}`);
  }
}

async function generateAllNavmesh() {
  const profile = state.selectedProfile;
  if (!profile) {
    setNavmeshStatus('Select a profile first.');
    return;
  }
  if (!isNavMeshEnabledForProfile(profile)) {
    setNavmeshStatus('NavMesh generation is disabled for this client.');
    return;
  }

  generateNavmeshButton.disabled = true;
  setNavmeshStatus('Starting NavMesh generation...');
  try {
    const status = await api('/v1/navmesh/generate', {
      method: 'POST',
      body: JSON.stringify({ profile })
    });
    renderNavmeshStatus(status);
    if (status?.running) navmeshPollTimer = setTimeout(() => void pollNavmeshStatus(), 750);
  } catch (error) {
    generateNavmeshButton.disabled = false;
    setNavmeshStatus(error.message);
  }
}

export function initSettings() {
  void initializeCss();
  void pollNavmeshStatus();

  openButton.addEventListener('click', openModal);
  closeButton.addEventListener('click', closeModal);
  streamerModeToggle?.addEventListener('change', async () => {
    const next = streamerModeToggle.checked;
    const wasEnabled = getStreamerModeEnabled();
    streamerModeToggle.disabled = true;
    setStreamerModeStatus('Saving...');
    try {
      await saveStreamerMode(next);
      setStreamerModeStatus(next ? 'Streamer mode enabled. Account IDs are hidden.' : 'Streamer mode disabled.');
      if (!next && wasEnabled) setTimeout(() => window.location.reload(), 150);
    } catch (error) {
      streamerModeToggle.checked = wasEnabled;
      setStreamerModeStatus(`Could not save streamer mode: ${error.message}`);
    } finally {
      streamerModeToggle.disabled = false;
    }
  });
  deleteCacheButton.addEventListener('click', () => void deleteAllCacheAndRestart());
  generateNavmeshButton.addEventListener('click', () => void generateAllNavmesh());

  modal.addEventListener('click', (event) => {
    if (event.target === modal) closeModal();
  });

  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !modal.hidden) closeModal();
  });

  input.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      applyInput();
    }
  });

  applyButton.addEventListener('click', applyInput);
  resetButton.addEventListener('click', resetCss);
}
