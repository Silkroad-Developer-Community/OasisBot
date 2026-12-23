import { state } from '../state.js';
import { renderSm2Text } from './sm2.js';
import { createInitials } from './format.js';
import { fetchSkillInfo } from './skill-info.js';

let tooltipElement = null;
let hideTimer = null;
let requestToken = 0;

function getTooltipElement() {
  if (tooltipElement) return tooltipElement;
  tooltipElement = document.createElement('div');
  tooltipElement.className = 'item-hover-tooltip skill-hover-tooltip';
  tooltipElement.hidden = true;
  document.body.append(tooltipElement);
  return tooltipElement;
}

function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

function getSkillId(skill) {
  const value = skill?.skillId ?? skill?.id ?? skill;
  return Number(value) || 0;
}

function renderTooltip(element, info, skill, profile, skillId) {
  element.replaceChildren();

  const header = document.createElement('div');
  header.className = 'item-hover-header';
  const iconWrap = document.createElement('span');
  iconWrap.className = 'item-hover-icon';
  const image = document.createElement('img');
  image.alt = '';
  image.src = `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${encodeURIComponent(skillId)}`;
  image.addEventListener('error', () => {
    if (image.parentNode) image.replaceWith(document.createTextNode(createInitials(info?.name || skill?.name || `Skill #${skillId}`)));
  });
  iconWrap.append(image);
  const heading = document.createElement('div');
  heading.className = 'item-hover-heading';
  const name = document.createElement('div');
  name.className = 'item-hover-name';
  name.textContent = info?.name || skill?.name || skill?.code || `Skill #${skillId}`;
  const code = document.createElement('div');
  code.className = 'item-hover-code';
  code.textContent = info?.code || skill?.code || '';
  heading.append(name, code);
  header.append(iconWrap, heading);
  element.append(header);

  const body = document.createElement('div');
  body.className = 'item-hover-body';
  const tooltipText = info?.clientTooltip || info?.tooltip || info?.description || '';
  if (tooltipText) {
    const description = document.createElement('div');
    description.className = 'item-info-description item-hover-description';
    renderSm2Text(description, tooltipText);
    if (description.childElementCount) body.append(description);
  }
  if (info?.studyDescription) {
    const study = document.createElement('div');
    study.className = 'item-info-description item-hover-description item-hover-study';
    renderSm2Text(study, info.studyDescription);
    if (study.childElementCount) body.append(study);
  }
  if (!body.childElementCount) {
    const empty = document.createElement('div');
    empty.className = 'muted';
    empty.textContent = info?.error || 'No skill details available.';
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

export function hideSkillTooltip() {
  clearTimeout(hideTimer);
  requestToken++;
  getTooltipElement().hidden = true;
}

export function attachSkillTooltip(anchor, skillOrGetter, profileOrGetter = () => state.selectedProfile) {
  if (!anchor) return;
  let showTimer = null;
  const resolveSkill = () => (typeof skillOrGetter === 'function' ? skillOrGetter() : skillOrGetter);
  const resolveProfile = () => (typeof profileOrGetter === 'function' ? profileOrGetter() : profileOrGetter);

  const show = async () => {
    const skill = resolveSkill();
    const skillId = getSkillId(skill);
    const profile = resolveProfile();
    if (!skillId || !profile) return;
    const token = ++requestToken;
    const element = getTooltipElement();
    element.style.left = '-9999px';
    element.style.top = '-9999px';
    element.hidden = false;
    element.replaceChildren();
    const loading = document.createElement('div');
    loading.className = 'muted item-hover-loading';
    loading.textContent = 'Loading skill info...';
    element.append(loading);
    positionTooltip(element, anchor);
    try {
      const info = await fetchSkillInfo(profile, skillId);
      if (token !== requestToken) return;
      renderTooltip(element, info, skill, profile, skillId);
      positionTooltip(element, anchor);
    } catch (error) {
      if (token !== requestToken) return;
      element.replaceChildren();
      const message = document.createElement('div');
      message.className = 'muted';
      message.textContent = error.message || 'Skill info is unavailable.';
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
    hideSkillTooltip();
  });
  anchor.addEventListener('pointerdown', hideSkillTooltip);
}

window.addEventListener('scroll', hideSkillTooltip, true);
window.addEventListener('resize', hideSkillTooltip);
