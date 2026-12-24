import { api } from '../api.js';
import { state } from '../state.js';
import { createTextElement, refreshIcons, setMessage } from '../ui/dom.js';
import { moveToTargetWithRoute } from './map.js';

const questSection = document.getElementById('quest-section');
const questCharacter = document.getElementById('quest-character');
const questStatus = document.getElementById('quest-status');
const questList = document.getElementById('quest-list');

let questsState = null;
let loading = false;

function formatNumber(value, fallback = 0) {
  const number = Number(value);
  return Number.isFinite(number) ? number : fallback;
}

function formatNumberText(value) {
  return formatNumber(value).toLocaleString();
}

function createBadge(text, className = '') {
  return createTextElement('span', `quest-badge${className ? ` ${className}` : ''}`, text);
}

function getStatusBadgeClass(status) {
  const normalized = String(status || '').toLowerCase();
  if (normalized.includes('ready') || normalized.includes('completed')) return 'active';
  if (normalized.includes('cancel') || normalized.includes('unavailable')) return 'muted';
  return '';
}

function objectiveLines(objective) {
  const name = String(objective?.name || objective?.nameCode || `Objective ${objective?.id ?? ''}`).trim();
  const tasks = Array.isArray(objective?.tasks) ? objective.tasks : [];
  if (!tasks.length) return name ? [name] : [];
  if (!name.includes('%d')) return [`${name}: ${tasks.join(', ')}`];
  return tasks.map((task) => name.replace(/%d/g, String(task)));
}

function createSection(title, lines) {
  if (!lines.length) return null;
  const section = document.createElement('div');
  section.className = 'quest-card-section';
  section.append(createTextElement('h4', 'quest-card-section-title', title));
  const list = document.createElement('ul');
  list.className = 'quest-card-list';
  for (const line of lines) list.append(createTextElement('li', '', line));
  section.append(list);
  return section;
}

async function moveToQuestTarget(target, fallbackLabel) {
  const profile = state.selectedProfile;
  if (!profile || !target) return;
  const x = Number(target.x);
  const y = Number(target.y);
  const region = Number(target.region);
  if (!Number.isFinite(x) || !Number.isFinite(y) || !Number.isFinite(region) || region <= 0) {
    setMessage(`No map position is available for ${fallbackLabel}.`);
    return;
  }

  try {
    const result = await moveToTargetWithRoute(
      { x, y, region, name: target.name || fallbackLabel },
      profile
    );
    setMessage(
      `Following route to ${target.name || fallbackLabel} · ${result.steps} step${result.steps === 1 ? '' : 's'}`
    );
  } catch (error) {
    setMessage(error.message || `Could not start movement to ${fallbackLabel}.`);
  }
}

function createQuestActionButton(label, target, fallbackLabel) {
  const button = createTextElement('button', 'quest-action-button', label);
  button.type = 'button';
  button.title = target?.name
    ? `${label}: ${target.name}${target.hasPosition && target.spawnCount > 1 ? ` (nearest of ${target.spawnCount})` : ''}`
    : label;
  button.addEventListener('click', () => void moveToQuestTarget(target, fallbackLabel));
  return button;
}

function renderQuestCard(quest) {
  const card = document.createElement('article');
  card.className = 'quest-card';

  const header = document.createElement('div');
  header.className = 'quest-card-header';
  const titleWrap = document.createElement('div');
  titleWrap.className = 'quest-card-title-wrap';
  titleWrap.append(
    createTextElement('strong', 'quest-card-name', quest.name || `Quest #${quest.id}`),
    createTextElement(
      'span',
      'quest-card-subtitle muted',
      `${quest.codeName || 'Quest'} · ID ${quest.id}${quest.level ? ` · Lv.${quest.level}` : ''}`
    )
  );
  header.append(titleWrap);

  const actions = document.createElement('div');
  actions.className = 'quest-card-actions';
  if (quest.npcTarget?.hasPosition) {
    actions.append(createQuestActionButton('Move to NPC', quest.npcTarget, 'NPC'));
  }
  if (quest.monsterTarget?.hasPosition) {
    actions.append(createQuestActionButton('Move to monsters', quest.monsterTarget, 'monsters'));
  }
  if (actions.childElementCount) header.append(actions);
  card.append(header);

  const badges = document.createElement('div');
  badges.className = 'quest-card-badges';
  if (quest.status) badges.append(createBadge(quest.status, getStatusBadgeClass(quest.status)));
  if (quest.noticeNpc) badges.append(createBadge(`NPC: ${quest.noticeNpc}`));
  if (quest.remainingTime > 0) badges.append(createBadge(`Time left: ${quest.remainingTime}`));
  if (badges.childElementCount) card.append(badges);

  const objectives = [];
  for (const objective of Array.isArray(quest.objectives) ? quest.objectives : []) {
    for (const line of objectiveLines(objective)) objectives.push(line);
  }
  const objectiveSection = createSection('Objectives', objectives);
  if (objectiveSection) card.append(objectiveSection);

  const monsters = (Array.isArray(quest.monsters) ? quest.monsters : [])
    .map((monster) => monster?.name || monster?.code || '')
    .filter(Boolean);
  const monsterSection = createSection('Monsters', monsters);
  if (monsterSection) card.append(monsterSection);

  const rewards = quest.rewards || {};
  const rewardLines = [];
  if (formatNumber(rewards.gold) > 0) rewardLines.push(`Gold: ${formatNumberText(rewards.gold)}`);
  if (formatNumber(rewards.exp) > 0) rewardLines.push(`EXP: ${formatNumberText(rewards.exp)}`);
  if (formatNumber(rewards.sp) > 0) rewardLines.push(`SP: ${formatNumberText(rewards.sp)}`);
  if (formatNumber(rewards.spExp) > 0) rewardLines.push(`SP EXP: ${formatNumberText(rewards.spExp)}`);
  if (formatNumber(rewards.ap) > 0) rewardLines.push(`AP: ${formatNumberText(rewards.ap)}`);
  for (const item of Array.isArray(rewards.items) ? rewards.items : []) {
    if (!item?.item) continue;
    const optional = item.optionalItem ? ` / ${item.optionalItem}` : '';
    rewardLines.push(`Item: ${item.item}${optional}`);
  }
  const rewardSection = createSection('Rewards', rewardLines);
  if (rewardSection) card.append(rewardSection);

  const npcs = (Array.isArray(quest.npcs) ? quest.npcs : []).map((npc) => npc?.name || `NPC ${npc?.id ?? ''}`);
  const npcSection = createSection('NPCs', npcs);
  if (npcSection) card.append(npcSection);

  return card;
}

function renderQuests() {
  if (!questSection) return;
  const profile = state.selectedProfile;
  if (!profile) {
    questSection.hidden = true;
    questsState = null;
    if (questList) questList.replaceChildren();
    return;
  }

  questSection.hidden = false;
  if (questCharacter) questCharacter.textContent = questsState?.state?.character || profile;

  if (!questsState) {
    if (questStatus) questStatus.textContent = 'Loading quests...';
    if (questList) questList.replaceChildren();
    return;
  }
  if (!questsState.sessionRunning) {
    if (questStatus) questStatus.textContent = `Start a worker for ${profile} to view quests.`;
    if (questList) questList.replaceChildren();
    return;
  }
  if (questsState.error) {
    if (questStatus) questStatus.textContent = questsState.error;
    if (questList) questList.replaceChildren();
    return;
  }

  const snapshot = questsState.state || {};
  const quests = Array.isArray(snapshot.quests) ? snapshot.quests : [];
  const completedCount = formatNumber(snapshot.completedCount);
  if (questStatus) {
    questStatus.textContent = `${quests.length} active quest${quests.length === 1 ? '' : 's'} · ${completedCount} completed.`;
  }
  if (!questList) return;
  questList.replaceChildren();
  if (!quests.length) {
    questList.append(createTextElement('p', 'muted', 'No active quests.'));
    refreshIcons();
    return;
  }
  for (const quest of quests) questList.append(renderQuestCard(quest));
  refreshIcons();
}

export async function refreshQuests() {
  const profile = state.selectedProfile;
  if (!profile) {
    questsState = null;
    renderQuests();
    return;
  }
  if (loading) return;
  loading = true;
  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/quests`);
    if (profile !== state.selectedProfile) return;
    questsState = data;
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    questsState = { profile, sessionRunning: false, error: error.message };
  } finally {
    loading = false;
  }
  renderQuests();
}

export function initQuests() {
  renderQuests();
}
