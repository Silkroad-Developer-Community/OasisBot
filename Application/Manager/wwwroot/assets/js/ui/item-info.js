import { api } from '../api.js';
import { state } from '../state.js';
import { createRareGlow, createTextElement, refreshIcons } from './dom.js';
import { createContextMenu } from './context-menu.js';
import { createInitials } from './format.js';
import { renderSm2Text } from './sm2.js';
export { renderSm2Text } from './sm2.js';
import { showSkillInfo } from './skill-info.js';
import { attachSkillTooltip } from './skill-tooltip.js';

const modal = document.getElementById('item-info-modal');
const modalCard = modal.querySelector('.item-info-modal-card');
const closeButton = document.getElementById('item-info-close');
const iconHost = document.getElementById('item-info-icon');
const titleElement = document.getElementById('item-info-title');
const codeElement = document.getElementById('item-info-code');
const bodyElement = document.getElementById('item-info-body');

const cache = new Map();
let lastFocus = null;
const contextMenu = createContextMenu();

function hideModal() {
  modal.hidden = true;
  bodyElement.replaceChildren();
  if (lastFocus && typeof lastFocus.focus === 'function') lastFocus.focus();
}

function renderHeader(info, profile = state.selectedProfile) {
  iconHost.replaceChildren();
  if (info.id) {
    const image = document.createElement('img');
    image.alt = '';
    image.src = `/v1/profiles/${encodeURIComponent(profile)}/inventory/icon/${info.id}`;
    image.addEventListener('error', () => {
      if (image.parentNode) image.replaceWith(createTextElement('span', 'item-info-icon-fallback', createInitials(info.name)));
    });
    iconHost.append(image);
  } else {
    iconHost.append(createTextElement('span', 'item-info-icon-fallback', createInitials(info.name)));
  }
  const glow = createRareGlow(info.isSoX ? 2 : 0);
  if (glow) iconHost.append(glow);

  titleElement.textContent = info.name || info.codeName || `Item #${info.id}`;
  codeElement.textContent = info.codeName || '';
}

function renderInfo(info, profile = state.selectedProfile) {
  renderHeader(info, profile);
  bodyElement.replaceChildren();

  const tooltip = document.createElement('div');
  tooltip.className = 'item-info-tooltip-lines';
  for (const line of info.textLines || []) {
    if (!line || !line.text) continue;
    tooltip.append(createTextElement('div', `item-info-text-line kind-${line.kind || 'white'}`, line.text));
  }
  if (info.description) {
    const description = document.createElement('div');
    description.className = 'item-info-description';
    renderSm2Text(description, info.description);
    tooltip.append(description);
  }
  if (tooltip.childElementCount > 0) bodyElement.append(tooltip);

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

  if (Array.isArray(info.skills) && info.skills.length > 0) {
    const skillsBlock = document.createElement('section');
    skillsBlock.className = 'item-info-skills';
    skillsBlock.append(createTextElement('h4', '', `Skills (${info.skills.length})`));
    const skillsGrid = document.createElement('div');
    skillsGrid.className = 'item-info-skills-grid';
    for (const skill of info.skills) {
      const card = document.createElement('article');
      card.className = 'item-info-skill';

      const header = document.createElement('div');
      header.className = 'item-info-skill-header';
      const iconWrap = document.createElement('span');
      iconWrap.className = 'item-info-skill-icon-wrap';
      if (skill.id) {
        const image = document.createElement('img');
        image.alt = '';
        image.loading = 'lazy';
        image.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/skills/icon/${skill.id}`;
        image.addEventListener('error', () => {
          if (image.parentNode) image.replaceWith(createTextElement('span', 'item-info-icon-fallback', createInitials(skill.name)));
        });
        iconWrap.append(image);
      } else {
        iconWrap.append(createTextElement('span', 'item-info-icon-fallback', createInitials(skill.name)));
      }
      const heading = document.createElement('div');
      heading.className = 'item-info-skill-heading';
      heading.append(createTextElement('strong', '', skill.name || skill.code || `Skill #${skill.id}`));
      heading.append(createTextElement('code', '', skill.code || ''));
      const badges = document.createElement('div');
      badges.className = 'item-info-skill-badges';
      badges.append(createTextElement('span', 'item-info-flag', `Lv. ${skill.level ?? 0}`));
      if (skill.isPassive) badges.append(createTextElement('span', 'item-info-flag', 'Passive'));
      else if (skill.isImbue) badges.append(createTextElement('span', 'item-info-flag', 'Imbue'));
      else if (skill.isAttack) badges.append(createTextElement('span', 'item-info-flag', 'Attack'));
      else badges.append(createTextElement('span', 'item-info-flag', 'Buff / Active'));
      header.append(iconWrap, heading, badges);
      card.append(header);

      const properties = document.createElement('div');
      properties.className = 'item-info-properties item-info-skill-properties';
      for (const property of skill.properties || []) {
        const row = document.createElement('div');
        row.className = 'item-info-property';
        row.append(createTextElement('span', '', property.label || ''));
        row.append(createTextElement('strong', '', property.value === '' ? '-' : String(property.value)));
        properties.append(row);
      }
      card.append(properties);
      card.addEventListener('contextmenu', (event) => {
        event.preventDefault();
        event.stopPropagation();
        contextMenu.show(event.clientX, event.clientY, [
          {
            label: 'Info',
            icon: 'info',
            action: () => showSkillInfo(skill.id)
          }
        ]);
        refreshIcons();
      });
      if (skill.id) attachSkillTooltip(card, { skillId: skill.id, name: skill.name, code: skill.code });
      skillsGrid.append(card);
    }
    skillsBlock.append(skillsGrid);
    bodyElement.append(skillsBlock);
  }

  if (Array.isArray(info.sections) && info.sections.length > 0) {
    const details = document.createElement('details');
    details.className = 'item-info-reference';
    details.append(createTextElement('summary', '', 'Reference data'));
    const sections = document.createElement('div');
    sections.className = 'item-info-sections';
    for (const section of info.sections) {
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
    details.append(sections);
    bodyElement.append(details);
  }
}

export function initItemInfo() {
  closeButton.addEventListener('click', hideModal);
  modal.addEventListener('click', (event) => {
    if (event.target === modal) hideModal();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !modal.hidden) hideModal();
  });
}

export async function showItemInfo(itemId, instance = null, profile = state.selectedProfile) {
  if (!profile || !itemId) return;

  lastFocus = document.activeElement;
  modal.hidden = false;
  titleElement.textContent = 'Item info';
  codeElement.textContent = '';
  iconHost.replaceChildren();
  bodyElement.replaceChildren(createTextElement('p', 'muted', 'Loading item info...'));
  refreshIcons();
  closeButton.focus();

  const cacheKey = instance ? null : `${profile}:${itemId}`;
  try {
    let info = cacheKey ? cache.get(cacheKey) : null;
    if (!info) {
      if (instance) {
        info = await api(`/v1/profiles/${encodeURIComponent(profile)}/items/info/${itemId}`, {
          method: 'POST',
          body: JSON.stringify(instance)
        });
      } else {
        info = await api(`/v1/profiles/${encodeURIComponent(profile)}/items/info/${itemId}`);
        cache.set(cacheKey, info);
      }
    }
    if (modal.hidden) return;
    renderInfo(info, profile);
  } catch (error) {
    if (modal.hidden) return;
    bodyElement.replaceChildren(createTextElement('p', 'muted', error.message || 'Item info could not be loaded.'));
  }
  refreshIcons();
}
