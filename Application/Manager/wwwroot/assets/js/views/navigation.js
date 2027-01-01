import { state, saveUiState } from '../state.js';
import { refreshIcons, refreshViewLoading, refreshViewStatus } from '../ui/dom.js';

const viewNav = document.getElementById('view-nav');
const viewPeekBackdrop = document.getElementById('view-peek-backdrop');
const viewPeekTitle = document.getElementById('view-peek-title');
const viewPeekBody = document.getElementById('view-peek-body');
const viewPeekClose = document.getElementById('view-peek-close');
let viewHandlers = {};
let peekOrigin = null;
let suppressPeekOutsideClick = false;

function getViews() {
  return Array.from(document.querySelectorAll('.view'));
}

function resolveView(view) {
  let target = getViews().find((item) => item.id === `view-${view}`);
  if (!target) {
    view = 'overview';
    target = getViews().find((item) => item.id === 'view-overview');
  }
  return { view, target };
}

function isCompactViewport() {
  return window.matchMedia('(max-width: 900px)').matches;
}

function ensureActiveViewVisible() {
  if (viewNav.scrollWidth <= viewNav.clientWidth) return;
  const active = viewNav.querySelector('button[data-view].active');
  if (!active) return;
  active.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'smooth' });
}

function applyViewState() {
  const compact = isCompactViewport();
  if (compact && state.peekView) {
    restorePeekElement(state.peekView);
    state.peekView = '';
    if (viewPeekBackdrop) viewPeekBackdrop.hidden = true;
    if (viewPeekBody) viewPeekBody.replaceChildren();
  }
  const active = state.activeView;
  const secondary = !compact && state.secondaryView && state.secondaryView !== active ? state.secondaryView : '';
  if (!compact) state.secondaryView = secondary;
  const peek = compact ? '' : state.peekView;

  document.body.classList.toggle('split-view-active', Boolean(secondary));
  document.body.classList.toggle('peek-view-active', Boolean(peek));
  document.body.classList.toggle('map-view-active', active === 'map' || secondary === 'map');

  const visibleViews = new Set([active, secondary, peek].filter(Boolean));
  for (const item of getViews()) {
    const id = item.id.startsWith('view-') ? item.id.slice(5) : '';
    item.hidden = !visibleViews.has(id);
    item.classList.toggle('split-pane-primary', id === active);
    item.classList.toggle('split-pane-secondary', id === secondary);
  }

  for (const button of viewNav.querySelectorAll('button[data-view]')) {
    const id = button.dataset.view;
    const isActive = id === active;
    const isSecondary = id === secondary;
    const isPeek = id === peek;
    button.classList.toggle('active', isActive);
    button.classList.toggle('split', isSecondary);
    button.classList.toggle('peek', isPeek);
    if (isActive) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
    if (isSecondary) button.setAttribute('aria-pressed', 'true');
    else button.removeAttribute('aria-pressed');
  }

  ensureActiveViewVisible();
  refreshViewLoading();
  refreshViewStatus();
}

function callViewHandler(view, callbacks = {}) {
  const handlers = { ...viewHandlers, ...callbacks };
  handlers[view]?.();
}

export function registerViewHandler(view, handler) {
  if (!view || typeof handler !== 'function') return;
  viewHandlers[view] = handler;
}

function restorePeekElement(view) {
  if (!peekOrigin || peekOrigin.view !== view) return;
  const { element, parent, nextSibling } = peekOrigin;
  peekOrigin = null;
  element.hidden = true;
  if (!parent) return;
  if (nextSibling && nextSibling.parentNode === parent) parent.insertBefore(element, nextSibling);
  else parent.append(element);
}

export function closePeek() {
  const view = state.peekView;
  if (!view) return;
  state.peekView = '';
  restorePeekElement(view);
  if (viewPeekBackdrop) viewPeekBackdrop.hidden = true;
  if (viewPeekBody) viewPeekBody.replaceChildren();
  applyViewState();
  refreshIcons();
}

export function togglePeekView(view) {
  if (isCompactViewport()) return;
  if (state.peekView === view) {
    closePeek();
    return;
  }
  if (view === state.activeView || view === state.secondaryView) return;
  const target = getViews().find((item) => item.id === `view-${view}`);
  if (!target || !viewPeekBackdrop || !viewPeekBody) return;
  if (state.peekView) closePeek();

  state.peekView = view;
  peekOrigin = { view, element: target, parent: target.parentNode, nextSibling: target.nextSibling };
  viewPeekBody.append(target);
  target.hidden = false;
  const navButton = viewNav.querySelector(`button[data-view="${view}"]`);
  if (viewPeekTitle) viewPeekTitle.textContent = navButton?.title || view;
  viewPeekBackdrop.hidden = false;
  applyViewState();
  refreshIcons();
  if (state.selectedProfile) callViewHandler(view);
}

export function switchView(view, callbacks = {}) {
  const resolved = resolveView(view);
  if (!resolved.target) return;
  if (state.peekView) closePeek();
  view = resolved.view;
  const previousActive = state.activeView;
  state.activeView = view;
  if (state.secondaryView === view) {
    state.secondaryView = previousActive && previousActive !== view ? previousActive : '';
  }
  saveUiState();
  applyViewState();
  if (state.selectedProfile) callViewHandler(view, callbacks);
}

export function splitView(view) {
  if (isCompactViewport()) return switchView(view);
  const target = getViews().find((item) => item.id === `view-${view}`);
  if (!target) return;
  if (state.peekView) closePeek();
  if (view === state.activeView) return;
  if (view === state.secondaryView) {
    state.secondaryView = '';
    saveUiState();
    applyViewState();
    return;
  }
  state.secondaryView = view;
  saveUiState();
  applyViewState();
  if (state.selectedProfile) callViewHandler(view);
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
    if ((event.ctrlKey || event.metaKey) && !isCompactViewport()) {
      event.preventDefault();
      splitView(button.dataset.view);
      return;
    }
    switchView(button.dataset.view);
  });
  viewNav.addEventListener(
    'wheel',
    (event) => {
      if (viewNav.scrollWidth <= viewNav.clientWidth) return;
      if (Math.abs(event.deltaY) > Math.abs(event.deltaX)) {
        viewNav.scrollLeft += event.deltaY;
        event.preventDefault();
      }
    },
    { passive: false }
  );
  viewNav.addEventListener('mousedown', (event) => {
    if (event.button === 1 && event.target.closest('button[data-view]')) event.preventDefault();
  });
  viewNav.addEventListener('auxclick', (event) => {
    if (event.button !== 1 || isCompactViewport()) return;
    const button = event.target.closest('button[data-view]');
    if (!button) return;
    event.preventDefault();
    togglePeekView(button.dataset.view);
  });
  viewPeekBackdrop?.addEventListener('click', (event) => {
    if (event.target === viewPeekBackdrop) closePeek();
  });
  viewPeekClose?.addEventListener('click', closePeek);
  document.addEventListener(
    'pointerdown',
    (event) => {
      if (!state.peekView) return;
      const panel = viewPeekBackdrop?.querySelector('.view-peek');
      if (panel?.contains(event.target)) return;
      if (event.target?.closest?.('.context-menu, .modal-backdrop')) return;
      suppressPeekOutsideClick = true;
      event.preventDefault();
      closePeek();
    },
    true
  );
  document.addEventListener(
    'pointerup',
    () => {
      if (!suppressPeekOutsideClick) return;
      setTimeout(() => {
        suppressPeekOutsideClick = false;
      }, 0);
    },
    true
  );
  document.addEventListener(
    'click',
    (event) => {
      if (!suppressPeekOutsideClick) return;
      event.preventDefault();
      event.stopPropagation();
      suppressPeekOutsideClick = false;
    },
    true
  );
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && state.peekView) {
      closePeek();
      event.preventDefault();
    }
  });

  const initial = resolveView(state.activeView);
  state.activeView = initial.view;
  state.peekView = '';
  if (!state.secondaryView || state.secondaryView === state.activeView || !getViews().some((item) => item.id === `view-${state.secondaryView}`)) {
    state.secondaryView = '';
  }
  saveUiState();
  applyViewState();
  window.addEventListener('resize', () => applyViewState());
  if (state.selectedProfile) {
    callViewHandler(state.activeView);
    if (state.secondaryView && !isCompactViewport()) callViewHandler(state.secondaryView);
  }
}
