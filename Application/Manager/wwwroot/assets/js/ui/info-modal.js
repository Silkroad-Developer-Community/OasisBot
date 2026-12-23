import { state } from '../state.js';
import { createInitials, formatFieldName } from './format.js';
import { attachItemTooltip } from './item-tooltip.js';
import { getItemIconUrl } from './item-info-service.js';

let modal = null;
let titleElement = null;
let subtitleElement = null;
let contentElement = null;
let currentData = null;
let requestId = 0;
let activeLoader = null;
let activeProfile = '';

function ensureModal() {
  if (modal) return modal;
  modal = document.createElement('div');
  modal.className = 'modal-backdrop';
  modal.hidden = true;
  modal.innerHTML = `
    <div class="item-info-modal-card map-info-modal-card" role="dialog" aria-modal="true" aria-labelledby="manager-info-modal-title">
      <div class="item-info-modal-header">
        <div class="map-info-modal-heading">
          <h3 id="manager-info-modal-title">Info</h3>
          <div id="manager-info-modal-subtitle" class="muted"></div>
        </div>
        <div class="map-inspector-header-actions">
          <button type="button" data-info-copy class="icon-button" title="Copy JSON" aria-label="Copy info JSON">
            <i data-lucide="copy"></i>
          </button>
          <button type="button" data-info-close class="icon-button" title="Close" aria-label="Close info">
            <i data-lucide="x"></i>
          </button>
        </div>
      </div>
      <div class="item-info-modal-body map-inspector-content" data-info-content></div>
    </div>`;
  document.body.append(modal);
  titleElement = modal.querySelector('#manager-info-modal-title');
  subtitleElement = modal.querySelector('#manager-info-modal-subtitle');
  contentElement = modal.querySelector('[data-info-content]');
  modal.querySelector('[data-info-close]').addEventListener('click', closeInfoModal);
  modal.querySelector('[data-info-copy]').addEventListener('click', () => {
    if (currentData) void copyInfoData(currentData, titleElement?.textContent || 'Info');
  });
  modal.addEventListener('click', (event) => {
    if (event.target === modal) closeInfoModal();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && modal && !modal.hidden) {
      closeInfoModal();
      event.preventDefault();
    }
  });
  return modal;
}

export function closeInfoModal() {
  requestId++;
  currentData = null;
  activeLoader = null;
  activeProfile = '';
  if (!modal) return;
  modal.hidden = true;
  if (contentElement) contentElement.replaceChildren();
}

export async function copyInfoData(data, label = 'Info') {
  const text = JSON.stringify(data, null, 2);
  try {
    if (navigator.clipboard?.writeText) await navigator.clipboard.writeText(text);
    else {
      const area = document.createElement('textarea');
      area.value = text;
      area.style.position = 'fixed';
      area.style.opacity = '0';
      document.body.append(area);
      area.select();
      document.execCommand('copy');
      area.remove();
    }
    return true;
  } catch {
    return false;
  }
}

function formatValue(value) {
  if (value === null || value === undefined || value === '') return '—';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (typeof value === 'number') return Number.isInteger(value) ? String(value) : value.toFixed(2);
  if (Array.isArray(value)) {
    const text = value.map((item) => (item && typeof item === 'object' ? JSON.stringify(item) : formatValue(item))).join('; ');
    return text.length > 220 ? `${text.slice(0, 217)}...` : text;
  }
  if (typeof value === 'object') {
    const text = JSON.stringify(value);
    return text.length > 220 ? `${text.slice(0, 217)}...` : text;
  }
  const text = String(value);
  return text.length > 220 ? `${text.slice(0, 217)}...` : text;
}

function createRow(label, value) {
  const row = document.createElement('div');
  row.className = 'map-info-row';
  const labelEl = document.createElement('span');
  labelEl.className = 'map-info-row-label';
  labelEl.textContent = label;
  const valueEl = document.createElement('span');
  valueEl.className = 'map-info-row-value';
  valueEl.textContent = value;
  row.append(labelEl, valueEl);
  return row;
}

function createItemCard(item, profile) {
  const card = document.createElement('div');
  card.className = 'map-info-item-card';
  const itemId = item?.itemId ?? item?.ItemId ?? item?.id ?? item?.Id;
  const iconWrap = document.createElement('span');
  iconWrap.className = 'map-info-icon map-info-item-icon';
  if (itemId) {
    const img = document.createElement('img');
    img.alt = '';
    img.loading = 'lazy';
    img.src = getItemIconUrl(profile, itemId);
    img.addEventListener('error', () => {
      if (img.parentNode) img.replaceWith(document.createTextNode(createInitials(item.name || item.codeName)));
    });
    iconWrap.append(img);
  } else {
    iconWrap.textContent = createInitials(item?.name || item?.codeName || item?.name);
  }
  const body = document.createElement('div');
  body.className = 'map-info-item-body';
  const name = document.createElement('div');
  name.className = 'map-info-item-name';
  name.textContent = item?.name || item?.Name || item?.codeName || item?.CodeName || `Item #${itemId || '?'}`;
  body.append(name);
  const chips = document.createElement('div');
  chips.className = 'map-info-item-chips';
  for (const [key, label] of [
    ['slot', 'Slot'],
    ['optLevel', '+'],
    ['plus', '+'],
    ['amount', 'x'],
  ]) {
    const value = key === 'plus' ? item?.plus : item?.[key];
    if (value === undefined || value === null || value === '' || Number(value) === 0) continue;
    const chip = document.createElement('span');
    chip.className = 'map-info-chip';
    chip.textContent = key === 'slot' ? `${label} ${value}` : `${label}${value}`;
    chips.append(chip);
  }
  if (chips.childElementCount) body.append(chips);
  card.append(iconWrap, body);
  if (itemId) attachItemTooltip(card, item, () => profile || state.selectedProfile);
  return card;
}

function renderObject(parent, label, value, depth = 0, profile = state.selectedProfile) {
  if (value === null || value === undefined) {
    parent.append(createRow(formatFieldName(label), '—'));
    return;
  }
  if (Array.isArray(value)) {
    if (!value.length) {
      parent.append(createRow(formatFieldName(label), 'None'));
      return;
    }
    if (value.every((item) => item === null || typeof item !== 'object')) {
      parent.append(createRow(formatFieldName(label), value.map(formatValue).join(', ')));
      return;
    }
    const section = document.createElement('section');
    section.className = 'map-info-section';
    const heading = document.createElement('h4');
    heading.className = 'map-info-section-title';
    heading.textContent = `${formatFieldName(label)} (${value.length})`;
    section.append(heading);
    if (value.every((item) => item && typeof item === 'object' && (item.itemId || item.ItemId || item.codeName || item.name))) {
      const grid = document.createElement('div');
      grid.className = 'map-info-item-grid';
      for (const item of value) grid.append(createItemCard(item, profile));
      section.append(grid);
    } else {
      for (const item of value) {
        const card = document.createElement('div');
        card.className = 'map-info-item-card';
        card.style.gridTemplateColumns = '1fr';
        if (item && typeof item === 'object') {
          for (const [key, child] of Object.entries(item)) {
            if (child !== undefined) card.append(createRow(formatFieldName(key), formatValue(child)));
          }
        } else {
          card.append(createRow('Value', formatValue(item)));
        }
        section.append(card);
      }
    }
    parent.append(section);
    return;
  }
  if (typeof value === 'object') {
    const entries = Object.entries(value).filter(([, child]) => child !== undefined);
    if (!entries.length) {
      parent.append(createRow(formatFieldName(label), '—'));
      return;
    }
    const section = document.createElement('section');
    section.className = 'map-info-section';
    if (depth < 2) {
      const heading = document.createElement('h4');
      heading.className = depth === 0 ? 'map-info-section-title' : 'map-info-subsection-title';
      heading.textContent = formatFieldName(label);
      section.append(heading);
    }
    const grid = document.createElement('div');
    grid.className = 'map-info-grid';
    for (const [key, child] of entries) {
      if (child && typeof child === 'object') renderObject(section, key, child, depth + 1, profile);
      else grid.append(createRow(formatFieldName(key), formatValue(child)));
    }
    if (grid.childElementCount) section.append(grid);
    parent.append(section);
    return;
  }
  parent.append(createRow(formatFieldName(label), formatValue(value)));
}

function renderInfo(data, profile = state.selectedProfile) {
  if (!contentElement) return;
  contentElement.replaceChildren();
  const render = document.createElement('div');
  render.className = 'map-info-render';

  const hero = document.createElement('div');
  hero.className = 'map-info-hero';
  const icon = document.createElement('div');
  icon.className = 'map-info-hero-icon';
  icon.textContent = createInitials(data?.profile || data?.name || titleElement?.textContent);
  const body = document.createElement('div');
  body.className = 'map-info-hero-body';
  const heroTitle = document.createElement('div');
  heroTitle.className = 'map-info-hero-title';
  heroTitle.textContent = titleElement?.textContent || 'Info';
  const heroSubtitle = document.createElement('div');
  heroSubtitle.className = 'map-info-hero-subtitle';
  heroSubtitle.textContent = subtitleElement?.textContent || '';
  body.append(heroTitle, heroSubtitle);
  hero.append(icon, body);
  render.append(hero);

  const sections = document.createElement('div');
  sections.className = 'map-info-sections';
  for (const [key, value] of Object.entries(data || {})) {
    if (value === undefined || value === null) continue;
    renderObject(sections, key, value, 0, profile);
  }
  if (!sections.childElementCount) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.textContent = data?.Loading ? 'Loading...' : 'No info data available.';
    sections.append(empty);
  }
  render.append(sections);

  const raw = document.createElement('details');
  raw.className = 'map-inspector-raw';
  const summary = document.createElement('summary');
  summary.textContent = 'Raw JSON';
  const pre = document.createElement('pre');
  pre.textContent = JSON.stringify(data, null, 2);
  raw.append(summary, pre);
  render.append(raw);
  contentElement.append(render);
}

async function refreshOpenInfo() {
  if (!modal || modal.hidden || !activeLoader) return;
  const token = ++requestId;
  try {
    const loaded = await activeLoader();
    if (token !== requestId || modal.hidden) return;
    currentData = loaded || { Note: 'No data available.' };
    renderInfo(currentData, activeProfile);
  } catch (error) {
    if (token !== requestId || modal.hidden) return;
    currentData = { Error: error.message || 'Could not load info.' };
    renderInfo(currentData, activeProfile);
  }
}

window.addEventListener('inventory-changed', (event) => {
  if (!modal || modal.hidden || !activeLoader) return;
  const changedProfile = String(event?.detail?.profile || state.selectedProfile || '').toLowerCase();
  if (activeProfile && changedProfile && changedProfile !== String(activeProfile).toLowerCase()) return;
  void refreshOpenInfo();
});

export async function openInfoModal({ title = 'Info', subtitle = '', data = null, loader = null, profile = state.selectedProfile } = {}) {
  ensureModal();
  const token = ++requestId;
  activeLoader = loader;
  activeProfile = profile;
  titleElement.textContent = String(title || 'Info');
  subtitleElement.textContent = String(subtitle || '');
  currentData = loader ? { Loading: true } : data || { Note: 'No data available.' };
  modal.hidden = false;
  renderInfo(currentData, profile);
  if (!loader) return;
  try {
    const loaded = await loader();
    if (token !== requestId || modal.hidden) return;
    currentData = loaded || { Note: 'No data available.' };
    renderInfo(currentData, profile);
  } catch (error) {
    if (token !== requestId || modal.hidden) return;
    currentData = { Error: error.message || 'Could not load info.' };
    renderInfo(currentData, profile);
  }
}
