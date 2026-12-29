import { state, isViewVisible } from '../state.js';

const actionsContainer = document.getElementById('actions');
const actionsButtons = document.getElementById('actions-buttons');
const actionsStatusElement = document.getElementById('actions-status');
const messageElement = document.getElementById('actions-message');
const MESSAGE_TIMEOUT_MS = 5000;
const viewStatuses = new Map();
let messageTimer = null;

export function createIcon(name) {
  const icon = document.createElement('i');
  icon.setAttribute('data-lucide', name);
  icon.setAttribute('aria-hidden', 'true');
  return icon;
}

function toLucideIconKey(name) {
  return String(name || '')
    .split('-')
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join('');
}

export function createLucideSvg(name) {
  const placeholder = document.createElement('i');
  placeholder.setAttribute('data-lucide', name);
  placeholder.setAttribute('aria-hidden', 'true');
  const lucide = window.lucide;
  if (!lucide?.createElement || !lucide?.icons) return placeholder;

  const key = toLucideIconKey(name);
  const iconNode = lucide.icons[key] || lucide[key];
  if (!iconNode) return placeholder;

  try {
    const svg = lucide.createElement(iconNode, { class: 'lucide', 'aria-hidden': 'true' });
    svg.setAttribute('data-lucide', name);
    svg.classList.add(`lucide-${name}`);
    return svg;
  } catch {
    return placeholder;
  }
}

export function refreshIcons() {
  const lucide = window.lucide;
  if (!lucide) return;
  if (!lucide.createElement || !lucide.icons) {
    lucide.createIcons?.();
    return;
  }

  for (const placeholder of Array.from(document.querySelectorAll('i[data-lucide]'))) {
    const name = placeholder.getAttribute('data-lucide');
    if (!name) continue;
    const key = toLucideIconKey(name);
    const iconNode = lucide.icons[key] || lucide[key];
    if (!iconNode) continue;

    try {
      const attrs = {};
      for (const attribute of Array.from(placeholder.attributes)) {
        if (attribute.name === 'data-lucide') continue;
        attrs[attribute.name] = attribute.value;
      }
      attrs.class = ['lucide', `lucide-${name}`, attrs.class || ''].filter(Boolean).join(' ');
      if (!('aria-hidden' in attrs) && !('role' in attrs) && !('title' in attrs)) {
        attrs['aria-hidden'] = 'true';
      }

      const svg = lucide.createElement(iconNode, attrs);
      svg.setAttribute('data-lucide', name);
      placeholder.replaceWith(svg);
    } catch {
      // Leave the placeholder if this icon could not be created.
    }
  }
}

export function createTextElement(tag, className, text) {
  const element = document.createElement(tag);
  if (className) element.className = className;
  element.textContent = text;
  return element;
}

function renderViewStatus() {
  if (!actionsStatusElement) return;
  const value = viewStatuses.get(state.activeView) || (state.secondaryView ? viewStatuses.get(state.secondaryView) : '') || '';
  actionsStatusElement.textContent = value;
  actionsStatusElement.title = value;
  actionsStatusElement.hidden = !value;
}

export function setViewStatus(view, text) {
  const value = String(text ?? '').trim();
  if (value) viewStatuses.set(view, value);
  else viewStatuses.delete(view);
  if (!view || isViewVisible(view)) renderViewStatus();
}

export function refreshViewStatus() {
  renderViewStatus();
}

function clearMessageElement() {
  messageElement.textContent = '';
  messageElement.title = '';
  messageElement.hidden = true;
  if (!actionsButtons?.childElementCount && actionsStatusElement?.hidden !== false) {
    actionsContainer.hidden = true;
  }
}

export function setMessage(text) {
  clearTimeout(messageTimer);
  messageTimer = null;
  const value = String(text ?? '').trim();
  messageElement.textContent = value;
  messageElement.title = value;
  messageElement.hidden = !value;
  if (value) {
    actionsContainer.hidden = false;
    messageTimer = setTimeout(() => {
      messageTimer = null;
      clearMessageElement();
    }, MESSAGE_TIMEOUT_MS);
  } else {
    clearMessageElement();
  }
}

export function clearMessage() {
  setMessage('');
}

export function isRareSoX(rarity) {
  const value = Number(rarity);
  return value === 2 || value === 6;
}

export function setRareEdgeUrl(profile) {
  if (!profile) return;
  document.documentElement.style.setProperty('--rare-edge-url', `url("/v1/profiles/${encodeURIComponent(profile)}/items/rare-edge")`);
}

export function createRareGlow(rarity) {
  if (!isRareSoX(rarity)) return null;
  const glow = document.createElement('span');
  glow.className = 'rare-glow';
  glow.setAttribute('aria-hidden', 'true');
  glow.style.setProperty('--rare-delay', `-${(Math.random() * 1.28).toFixed(3)}s`);
  return glow;
}

let viewLoadingDepth = 0;

function refreshViewLoadingAppearance() {
  const loading = viewLoadingDepth > 0;
  const overlay = document.getElementById('view-loading');
  if (overlay) overlay.hidden = !loading;
  for (const view of document.querySelectorAll('.view')) {
    view.classList.toggle('view-stale', loading && !view.hidden);
  }
}

export function showViewLoading(text = 'Loading...') {
  viewLoadingDepth += 1;
  const label = document.getElementById('view-loading-text');
  if (label && text) label.textContent = text;
  refreshViewLoadingAppearance();
}

export function hideViewLoading() {
  viewLoadingDepth = Math.max(0, viewLoadingDepth - 1);
  refreshViewLoadingAppearance();
}

export function refreshViewLoading() {
  refreshViewLoadingAppearance();
}
