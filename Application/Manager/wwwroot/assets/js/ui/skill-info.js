import { api } from '../api.js';
import { state } from '../state.js';
import { createTextElement, refreshIcons } from './dom.js';

const modal = document.getElementById('skill-info-modal');
const closeButton = document.getElementById('skill-info-close');
const iconHost = document.getElementById('skill-info-icon');
const titleElement = document.getElementById('skill-info-title');
const codeElement = document.getElementById('skill-info-code');
const bodyElement = document.getElementById('skill-info-body');

const cache = new Map();
let lastFocus = null;

function createInitials(text) {
  const clean = String(text || '?').trim();
  if (!clean) return '?';
  const words = clean.split(/\s+/).filter(Boolean);
  if (words.length >= 2) return (words[0][0] + words[1][0]).toUpperCase();
  return clean.slice(0, 2).toUpperCase();
}

function hideModal() {
  modal.hidden = true;
  bodyElement.replaceChildren();
  if (lastFocus && typeof lastFocus.focus === 'function') lastFocus.focus();
}

function renderHeader(info) {
  iconHost.replaceChildren();
  if (info.id) {
    const image = document.createElement('img');
    image.alt = '';
    image.loading = 'lazy';
    image.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/skills/icon/${info.id}`;
    image.addEventListener('error', () => {
      if (image.parentNode) image.replaceWith(createTextElement('span', 'item-info-icon-fallback', createInitials(info.name)));
    });
    iconHost.append(image);
  } else {
    iconHost.append(createTextElement('span', 'item-info-icon-fallback', createInitials(info.name)));
  }
  titleElement.textContent = info.name || info.code || `Skill #${info.id}`;
  codeElement.textContent = info.code || '';
}

function renderInfo(info) {
  renderHeader(info);
  bodyElement.replaceChildren();

  const flagsSection = document.createElement('section');
  flagsSection.className = 'item-info-flags';
  flagsSection.append(createTextElement('strong', '', 'Flags'));
  if (Array.isArray(info.flags) && info.flags.length > 0) {
    for (const flag of info.flags) {
      const chip = createTextElement('span', 'item-info-flag', flag.label || flag.name);
      chip.title = flag.name || flag.label || '';
      flagsSection.append(chip);
    }
  } else {
    flagsSection.append(createTextElement('span', 'muted', 'No special flags'));
  }
  bodyElement.append(flagsSection);

  const sections = document.createElement('div');
  sections.className = 'item-info-sections';
  for (const section of info.sections || []) {
    const block = document.createElement('section');
    block.className = 'item-info-section';
    block.append(createTextElement('h4', '', section.title || ''));
    const properties = document.createElement('div');
    properties.className = 'item-info-properties';
    for (const property of section.properties || []) {
      const row = document.createElement('div');
      row.className = 'item-info-property';
      row.append(createTextElement('span', '', property.label || ''));
      row.append(createTextElement('strong', '', property.value === '' ? '-' : String(property.value)));
      properties.append(row);
    }
    block.append(properties);
    sections.append(block);
  }
  bodyElement.append(sections);
}

export function initSkillInfo() {
  closeButton.addEventListener('click', hideModal);
  modal.addEventListener('click', (event) => {
    if (event.target === modal) hideModal();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !modal.hidden) hideModal();
  });
}

export async function showSkillInfo(skillId) {
  const profile = state.selectedProfile;
  if (!profile || !skillId) return;

  lastFocus = document.activeElement;
  modal.hidden = false;
  titleElement.textContent = 'Skill info';
  codeElement.textContent = '';
  iconHost.replaceChildren();
  bodyElement.replaceChildren(createTextElement('p', 'muted', 'Loading skill info...'));
  refreshIcons();
  closeButton.focus();

  const cacheKey = `${profile}:${skillId}`;
  try {
    let info = cache.get(cacheKey);
    if (!info) {
      info = await api(`/v1/profiles/${encodeURIComponent(profile)}/skills/info/${skillId}`);
      cache.set(cacheKey, info);
    }
    if (modal.hidden) return;
    renderInfo(info);
  } catch (error) {
    if (modal.hidden) return;
    bodyElement.replaceChildren(createTextElement('p', 'muted', error.message || 'Skill info could not be loaded.'));
  }
  refreshIcons();
}
