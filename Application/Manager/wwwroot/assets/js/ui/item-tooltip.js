import { state } from '../state.js';
import { renderSm2Text } from './sm2.js';
import { fetchItemInfo, getItemId, getItemIconUrl } from './item-info-service.js';
import { createInitials } from './format.js';

let tooltipElement = null;
let hideTimer = null;
let requestToken = 0;

function getTooltipElement() {
  if (tooltipElement) return tooltipElement;
  tooltipElement = document.createElement('div');
  tooltipElement.className = 'item-hover-tooltip';
  tooltipElement.hidden = true;
  document.body.append(tooltipElement);
  return tooltipElement;
}

function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

function renderTooltip(info, item, profile, itemId) {
  const element = getTooltipElement();
  element.replaceChildren();

  const header = document.createElement('div');
  header.className = 'item-hover-header';
  const iconWrap = document.createElement('span');
  iconWrap.className = 'item-hover-icon';
  const image = document.createElement('img');
  image.alt = '';
  image.src = getItemIconUrl(profile, itemId);
  image.addEventListener('error', () => {
    if (image.parentNode) image.replaceWith(document.createTextNode(createInitials(info?.name || item?.name)));
  });
  iconWrap.append(image);
  const heading = document.createElement('div');
  heading.className = 'item-hover-heading';
  const name = document.createElement('div');
  name.className = 'item-hover-name';
  name.textContent = info?.name || item?.name || item?.codeName || `Item #${itemId}`;
  const code = document.createElement('div');
  code.className = 'item-hover-code';
  code.textContent = info?.codeName || item?.codeName || '';
  heading.append(name, code);
  header.append(iconWrap, heading);
  element.append(header);

  const body = document.createElement('div');
  body.className = 'item-hover-body';
  for (const line of info?.textLines || []) {
    if (!line?.text) continue;
    const row = document.createElement('div');
    row.className = `item-info-text-line kind-${line.kind || 'white'}`;
    row.textContent = line.text;
    body.append(row);
  }
  if (info?.description) {
    const description = document.createElement('div');
    description.className = 'item-info-description item-hover-description';
    renderSm2Text(description, info.description);
    if (description.childElementCount) body.append(description);
  }
  if (!body.childElementCount) {
    const empty = document.createElement('div');
    empty.className = 'muted';
    empty.textContent = info?.error || 'No item details available.';
    body.append(empty);
  }
  element.append(body);
}

function positionTooltip(element, anchor) {
  const rect = anchor.getBoundingClientRect();
  const tooltipRect = element.getBoundingClientRect();
  const gap = 10;
  let left = rect.right + gap;
  if (left + tooltipRect.width > window.innerWidth - 8) left = rect.left - tooltipRect.width - gap;
  if (left < 8) left = clamp(rect.left, 8, Math.max(8, window.innerWidth - tooltipRect.width - 8));
  let top = rect.top;
  if (top + tooltipRect.height > window.innerHeight - 8) top = window.innerHeight - tooltipRect.height - 8;
  top = Math.max(8, top);
  element.style.left = `${Math.round(left)}px`;
  element.style.top = `${Math.round(top)}px`;
}

export function hideItemTooltip() {
  clearTimeout(hideTimer);
  requestToken++;
  getTooltipElement().hidden = true;
}

export function attachItemTooltip(anchor, itemOrGetter, profileOrGetter = () => state.selectedProfile) {
  if (!anchor) return;
  let showTimer = null;
  const resolveItem = () => (typeof itemOrGetter === 'function' ? itemOrGetter() : itemOrGetter);
  const resolveProfile = () => (typeof profileOrGetter === 'function' ? profileOrGetter() : profileOrGetter);

  const show = async () => {
    const item = resolveItem();
    const itemId = getItemId(item);
    const profile = resolveProfile();
    if (!itemId || !profile) return;
    const token = ++requestToken;
    const element = getTooltipElement();
    element.style.left = '-9999px';
    element.style.top = '-9999px';
    element.hidden = false;
    element.replaceChildren();
    const loading = document.createElement('div');
    loading.className = 'muted item-hover-loading';
    loading.textContent = 'Loading item info...';
    element.append(loading);
    positionTooltip(element, anchor);
    try {
      const info = await fetchItemInfo(profile, item);
      if (token !== requestToken) return;
      renderTooltip(info, item, profile, itemId);
      positionTooltip(element, anchor);
    } catch (error) {
      if (token !== requestToken) return;
      element.replaceChildren();
      const message = document.createElement('div');
      message.className = 'muted';
      message.textContent = error.message || 'Item info is unavailable.';
      element.append(message);
      positionTooltip(element, anchor);
    }
  };

  anchor.addEventListener('pointerenter', () => {
    clearTimeout(showTimer);
    clearTimeout(hideTimer);
    showTimer = setTimeout(() => void show(), 160);
  });
  anchor.addEventListener('pointerleave', () => {
    clearTimeout(showTimer);
    hideItemTooltip();
  });
  anchor.addEventListener('pointerdown', hideItemTooltip);
}

window.addEventListener('scroll', hideItemTooltip, true);
window.addEventListener('resize', hideItemTooltip);
