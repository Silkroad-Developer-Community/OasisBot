import { state, saveUiState } from '../state.js';
import { refreshViewLoading, refreshViewStatus } from '../ui/dom.js';

const viewNav = document.getElementById('view-nav');
let viewHandlers = {};

function getViews() {
  return Array.from(document.querySelectorAll('.view'));
}

export function registerViewHandler(view, handler) {
  if (!view || typeof handler !== 'function') return;
  viewHandlers[view] = handler;
}

export function switchView(view, callbacks = {}) {
  const handlers = { ...viewHandlers, ...callbacks };
  const views = getViews();
  let target = views.find((item) => item.id === `view-${view}`);
  if (!target) {
    view = 'overview';
    target = views.find((item) => item.id === 'view-overview');
  }
  if (!target) return;
  state.activeView = view;
  saveUiState();
  document.body.classList.toggle('map-view-active', view === 'map');
  for (const item of views) item.hidden = item !== target;
  for (const button of viewNav.querySelectorAll('button[data-view]')) {
    const active = button.dataset.view === view;
    button.classList.toggle('active', active);
    if (active) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
  }
  refreshViewLoading();
  refreshViewStatus();
  if (state.selectedProfile) handlers[view]?.();
}

export function initNavigation({
  onMapViewActivated,
  onTrainingViewActivated,
  onSkillsViewActivated,
  onLevelingViewActivated,
  onProtectionViewActivated,
  onInventoryViewActivated,
  onPetsViewActivated,
  onItemsViewActivated,
  onQuestsViewActivated,
  onPartyViewActivated,
  onQualityOfLifeViewActivated
}) {
  viewHandlers = {
    ...viewHandlers,
    map: onMapViewActivated,
    training: onTrainingViewActivated,
    skills: onSkillsViewActivated,
    leveling: onLevelingViewActivated,
    protection: onProtectionViewActivated,
    inventory: onInventoryViewActivated,
    items: onItemsViewActivated,
    pets: onPetsViewActivated,
    quests: onQuestsViewActivated,
    party: onPartyViewActivated,
    'quality-of-life': onQualityOfLifeViewActivated
  };
  viewNav.addEventListener('click', (event) => {
    const button = event.target.closest('button[data-view]');
    if (!button) return;
    switchView(button.dataset.view);
  });
  switchView(state.activeView);
}
