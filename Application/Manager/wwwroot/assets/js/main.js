import { api, withPathRepair } from './api.js';
import { state, allProfiles, findClientForProfile, findSessionForProfile, saveUiState, syncSelectedProfiles, isViewVisible, visibleViews } from './state.js';
import { refreshIcons, setMessage, showViewLoading, hideViewLoading } from './ui/dom.js';
import { isPageFocused } from './ui/page-focus.js';
import { initLayout } from './ui/layout.js';
import { initNavigation, switchView } from './views/navigation.js';
import { initConsole } from './views/console.js?v=20261225';
import { renderProfiles, initProfiles, updateProfileIndicators } from './views/profiles.js';
import { renderAutologin, renderCharacterPortrait, initAutologin } from './views/autologin.js';
import { initSetup } from './views/setup.js';
import { initActions, refreshProfileState, renderActions } from './views/actions.js';
import { refreshWorkerLogs, initWorkerLogs } from './views/worker-logs.js';
import { initTraining, refreshTraining } from './views/training.js';
import { initMap, refreshMap } from './views/map.js';
import { initSkills, refreshSkills, refreshSkillsIfEmpty } from './views/skills.js';
import { initLeveling, refreshLeveling } from './views/leveling.js';
import { initProtection, refreshProtection } from './views/protection.js';
import { initInventory, refreshInventory } from './views/inventory.js';
import { initPets, refreshPets } from './views/pets.js';
import { initItems, refreshItems } from './views/items.js';
import { initQuests, refreshQuests } from './views/quests.js';
import { initChat, refreshChat } from './views/chat.js';
import { initQualityOfLife, refreshQualityOfLife } from './views/quality-of-life.js';
import { initStatistics, refreshStatisticsConfig } from './views/statistics.js';
import { initParty, refreshParty } from './views/party.js';
import { initItemInfo } from './ui/item-info.js';
import { initManagerPlugins, refreshPluginView } from './plugins.js';
import { initSkillInfo } from './ui/skill-info.js';
import { initSettings } from './ui/settings.js';
import { initClickTolerance } from './ui/click-tolerance.js';
import { initAuthPrompt } from './ui/auth-prompt.js';
import { initClientOptions } from './views/client-options.js';
import { initStreamerMode } from './ui/streamer-mode.js';

const statusText = document.getElementById('status');
const autologinSection = document.getElementById('autologin-section');
const mapSection = document.getElementById('map-section');
const trainingSection = document.getElementById('training-section');
const skillsSection = document.getElementById('skills-section');
const levelingSection = document.getElementById('leveling-section');
const protectionSection = document.getElementById('protection-section');
const inventorySection = document.getElementById('inventory-section');
const petSection = document.getElementById('pet-section');
const questSection = document.getElementById('quest-section');
const itemsSection = document.getElementById('items-section');

let logRefreshTimer;
let loadedProfile = '';

function isLogsPaneOpen() {
  return state.consoleOpen && state.consoleTab === 'logs';
}

function isReportPaneOpen() {
  return state.consoleOpen && state.consoleTab === 'report';
}

function render() {
  renderProfiles();

  const client = findClientForProfile(state.selectedProfile);
  const titleElement = document.getElementById('title');
  titleElement.textContent = state.selectedProfile || 'No profiles found';
  titleElement.title = state.selectedProfile || '';
  const session = findSessionForProfile(state.selectedProfile);
  statusText.textContent = state.selectedProfile
    ? `${client ? `${client.name} · ` : ''}${session ? `Worker ${session.processId} is running. Stop it before changing profile or autologin data.` : 'No running worker. Launching an option starts one for this profile.'}${state.selectedProfiles.length > 1 ? ` Synced edits enabled for ${state.selectedProfiles.length} profiles.` : ''}`
    : 'Add a client, then add a profile under it.';

  autologinSection.hidden = !state.selectedProfile;
  if (mapSection) mapSection.hidden = !state.selectedProfile;
  trainingSection.hidden = !state.selectedProfile;
  skillsSection.hidden = !state.selectedProfile;
  levelingSection.hidden = !state.selectedProfile;
  protectionSection.hidden = !state.selectedProfile;
  inventorySection.hidden = !state.selectedProfile;
  itemsSection.hidden = !state.selectedProfile;
  petSection.hidden = !state.selectedProfile;
  questSection.hidden = !state.selectedProfile;

  renderActions();
  renderAutologin();
  window.dispatchEvent(new Event('python-console-refresh'));
  refreshIcons();
}

async function refresh() {
  const profileAtStart = state.selectedProfile;
  const profileChanged = Boolean(profileAtStart) && profileAtStart.toLowerCase() !== (loadedProfile || '').toLowerCase();
  if (profileChanged) showViewLoading(`Loading ${profileAtStart}...`);
  try {
    state.clients = await api('/v1/clients');
    state.sessions = await api('/v1/sessions');
    const profiles = allProfiles();
    if (!profiles.some((profile) => profile.toLowerCase() === (state.selectedProfile || '').toLowerCase())) {
      const fallback = (state.selectedProfiles || []).find((selected) => profiles.some((profile) => profile.toLowerCase() === selected.toLowerCase())) || profiles[0] || '';
      state.selectedProfile = fallback;
      saveUiState();
    }
    syncSelectedProfiles();
    state.autologin = state.selectedProfile
      ? await withPathRepair(
          () => api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/autologin`),
          () => findClientForProfile(state.selectedProfile)
        )
      : null;
    render();
    if (isLogsPaneOpen()) await refreshWorkerLogs();
    await refreshProfileState();
    renderCharacterPortrait();
    if (isViewVisible('map')) await refreshMap();
    if (isViewVisible('training') || isReportPaneOpen()) await refreshTraining();
    if (isReportPaneOpen()) await refreshStatisticsConfig();
    if (isViewVisible('skills')) await refreshSkills();
    if (isViewVisible('leveling')) await refreshLeveling();
    if (isViewVisible('protection')) await refreshProtection();
    if (isViewVisible('inventory')) await refreshInventory();
    if (isViewVisible('items')) await refreshItems();
    if (isViewVisible('pets')) await refreshPets();
    if (isViewVisible('quests')) await refreshQuests();
    if (isViewVisible('chat')) void refreshChat();
    if (isViewVisible('party')) await refreshParty();
    if (isViewVisible('quality-of-life')) refreshQualityOfLife();
    for (const view of visibleViews()) await refreshPluginView(view);
  } catch (error) {
    if (error.code === 'client_path_missing' && state.selectedProfile) {
      setMessage(error.message);
      return;
    }
    document.getElementById('title').textContent = 'Manager unavailable';
    setMessage(error.message);
  } finally {
    loadedProfile = state.selectedProfile;
    if (profileChanged) hideViewLoading();
  }
}

async function refreshSessionStates() {
  try {
    state.sessions = await api('/v1/sessions');
    updateProfileIndicators();
  } catch {
    // Keep the last known session states if the manager is busy.
  }
}

async function initialize() {
  await initStreamerMode();
  initClickTolerance();
  initAuthPrompt();
  initClientOptions();
  initLayout();
  initProfiles({ refresh });
  initSetup({ refresh, switchView });
  initAutologin({ render });
  initActions({ refresh });
  initMap();
  initTraining();
  initStatistics({ onRefresh: refreshTraining });
  initSkills();
  initLeveling();
  initProtection();
  initInventory();
  initItems();
  initPets();
  initQuests();
  initChat();
  initParty();
  initQualityOfLife();
  initItemInfo();
  initSkillInfo();
  initSettings();
  initWorkerLogs({ onShutdown: () => clearInterval(logRefreshTimer) });
  initConsole({
    onStatusActivated: refreshProfileState,
    onReportActivated: () => {
      void refreshStatisticsConfig();
      return refreshTraining();
    },
    onLogsActivated: refreshWorkerLogs
  });
  await initManagerPlugins();
  initNavigation({
    onQualityOfLifeViewActivated: refreshQualityOfLife,
    onMapViewActivated: refreshMap,
    onTrainingViewActivated: refreshTraining,
    onSkillsViewActivated: refreshSkills,
    onLevelingViewActivated: refreshLeveling,
    onProtectionViewActivated: refreshProtection,
    onInventoryViewActivated: refreshInventory,
    onItemsViewActivated: refreshItems,
    onPetsViewActivated: refreshPets,
    onQuestsViewActivated: refreshQuests,
    onPartyViewActivated: refreshParty
  });
  refreshIcons();
  await refresh();
  logRefreshTimer = setInterval(() => {
    if (!isPageFocused() || !isLogsPaneOpen()) return;
    void refreshWorkerLogs();
  }, 2000);
  setInterval(() => {
    if (!isPageFocused()) return;
    void refreshSessionStates();
    if (!state.selectedProfile) return;
    refreshProfileState().then(renderCharacterPortrait);
    if (isViewVisible('training') || isReportPaneOpen()) refreshTraining();
    if (isViewVisible('skills')) refreshSkillsIfEmpty();
    if (isViewVisible('leveling')) refreshLeveling();
    if (isViewVisible('inventory')) refreshInventory();
    if (isViewVisible('pets')) refreshPets();
    if (isViewVisible('quests')) refreshQuests();
    if (isViewVisible('chat')) void refreshChat();
    if (isViewVisible('party')) void refreshParty();
    if (isViewVisible('quality-of-life')) refreshQualityOfLife();
    for (const view of visibleViews()) void refreshPluginView(view);
  }, 3000);
}

initialize().catch((error) => {
  document.getElementById('title').textContent = 'Manager unavailable';
  setMessage(error.message);
});
