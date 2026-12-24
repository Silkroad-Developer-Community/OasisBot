import { api } from '../api.js';
import { state } from '../state.js';
import { createTextElement, refreshIcons, setMessage } from '../ui/dom.js';
import { moveToTargetWithRoute } from './map.js';

const questSection = document.getElementById('quest-section');
const questCharacter = document.getElementById('quest-character');
const questStatus = document.getElementById('quest-status');
const questList = document.getElementById('quest-list');
const questDialog = document.getElementById('quest-dialog');
const questAvailableRegion = document.getElementById('quest-available-region');
const questAvailableStatus = document.getElementById('quest-available-status');
const questAvailableList = document.getElementById('quest-available-list');
const questTakeAllButton = document.getElementById('quest-take-all');
const questCompleteAllButton = document.getElementById('quest-complete-all');

let questsState = null;
let availableState = null;
let loading = false;
let interactionState = null;
let takeAllRunning = false;
let completeAllRunning = false;

questTakeAllButton?.addEventListener('click', () => void takeAllAvailable());
questCompleteAllButton?.addEventListener('click', () => void completeAllReady());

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

async function talkToNpc(target) {
  const profile = state.selectedProfile;
  if (!profile || !target?.code) return;
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/quests/talk`, {
      method: 'POST',
      body: JSON.stringify({ npcCode: target.code })
    });
    applyInteractionResult(response?.data);
    setMessage(`Talking to ${target.name || target.code}...`);
  } catch (error) {
    setMessage(error.message || 'Could not talk to the NPC.');
  }
}

async function selectQuestOption(index) {
  const profile = state.selectedProfile;
  if (!profile) return;
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/quests/select`, {
      method: 'POST',
      body: JSON.stringify({ index })
    });
    applyInteractionResult(response?.data);
  } catch (error) {
    setMessage(error.message || 'Could not select the dialog option.');
  }
}

async function selectQuestReward(questId, itemId) {
  const profile = state.selectedProfile;
  if (!profile) return;
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/quests/reward`, {
      method: 'POST',
      body: JSON.stringify({ questId, itemId })
    });
    applyInteractionResult(response?.data);
    setMessage('Quest reward selected.');
    void refreshQuests();
  } catch (error) {
    setMessage(error.message || 'Could not select the quest reward.');
  }
}

function applyInteractionResult(data) {
  if (!data) return;
  if (data.dialog) {
    interactionState = { kind: 'dialog', dialog: data.dialog };
  } else if (data.rewardTalk) {
    interactionState = { kind: 'reward', rewardTalk: data.rewardTalk };
  } else if (data.ended) {
    interactionState = null;
  }
  if (data.error) {
    setMessage(data.error);
  }
  if (data.questUpdated || data.ended || data.rewardAccepted) {
    void refreshQuests();
  }
  renderQuestDialog();
}

function renderQuestDialog() {
  if (!questDialog) return;
  if (!interactionState) {
    questDialog.hidden = true;
    questDialog.replaceChildren();
    return;
  }

  questDialog.hidden = false;
  questDialog.replaceChildren();

  const header = document.createElement('div');
  header.className = 'quest-dialog-header';
  const title = createTextElement(
    'h4',
    'quest-dialog-title',
    interactionState.kind === 'reward' ? 'Select quest reward' : 'NPC quest dialog'
  );
  const closeButton = createTextElement('button', 'quest-dialog-close', 'Close');
  closeButton.type = 'button';
  closeButton.addEventListener('click', () => {
    interactionState = null;
    renderQuestDialog();
  });
  header.append(title, closeButton);
  questDialog.append(header);

  const actions = document.createElement('div');
  actions.className = 'quest-dialog-actions';

  if (interactionState.kind === 'dialog') {
    const dialog = interactionState.dialog;
    const text = dialog.text || dialog.textKey || '';
    if (text) questDialog.append(createTextElement('p', 'quest-dialog-text', text));
    for (const option of Array.isArray(dialog.options) ? dialog.options : []) {
      const button = createTextElement(
        'button',
        'quest-action-button',
        option.text || option.key || `Option ${Number(option.index) + 1}`
      );
      button.type = 'button';
      button.addEventListener('click', () => void selectQuestOption(option.index));
      actions.append(button);
    }
  } else if (interactionState.kind === 'reward') {
    const rewardTalk = interactionState.rewardTalk;
    const quest = (questsState?.state?.quests || []).find(
      (item) => Number(item.id) === Number(rewardTalk.questId)
    );
    const text = rewardTalk.text || rewardTalk.textKey || '';
    if (text) questDialog.append(createTextElement('p', 'quest-dialog-text', text));
    if (quest?.name) questDialog.append(createTextElement('p', 'quest-dialog-text muted', quest.name));
    const rewards = quest?.rewards || {};
    const isSelectionReward = Boolean(rewards.selection) || Number(rewards.itemRewardType) === 1;
    const rewardItems = isSelectionReward
      ? (Array.isArray(rewards.items) ? rewards.items : []).filter((item) => Number(item?.itemId) > 0)
      : [];
    for (const item of rewardItems) {
      const button = createTextElement('button', 'quest-action-button', item.item || `Item #${item.itemId}`);
      button.type = 'button';
      button.addEventListener('click', () => void selectQuestReward(rewardTalk.questId, item.itemId));
      actions.append(button);
    }
    if (!rewardItems.length) {
      const button = createTextElement('button', 'quest-action-button', 'Complete');
      button.type = 'button';
      button.addEventListener('click', () => void selectQuestReward(rewardTalk.questId, 0));
      actions.append(button);
    }
  }

  if (actions.childElementCount) questDialog.append(actions);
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
  if (quest.npcTarget?.code) {
    const talkButton = createTextElement('button', 'quest-action-button', 'Talk');
    talkButton.type = 'button';
    talkButton.title = `Talk to ${quest.npcTarget.name || quest.npcTarget.code}`;
    talkButton.addEventListener('click', () => void talkToNpc(quest.npcTarget));
    actions.append(talkButton);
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

function isPlayerNearNpc(player, target) {
  if (!player || !target) return false;
  const playerRegion = Number(player.region);
  const targetRegion = Number(target.region);
  if (playerRegion && targetRegion && playerRegion !== targetRegion) return false;
  const dx = Number(player.x) - Number(target.x);
  const dy = Number(player.y) - Number(target.y);
  if (!Number.isFinite(dx) || !Number.isFinite(dy)) return false;
  return Math.hypot(dx, dy) <= 22;
}

async function moveToNpcAndWait(profile, target) {
  const destination = {
    x: Number(target.x),
    y: Number(target.y),
    region: Number(target.region),
    name: target.name || target.code || 'NPC'
  };
  if (!Number.isFinite(destination.x) || !Number.isFinite(destination.y) || destination.region <= 0) {
    throw new Error('NPC has no valid map position.');
  }

  let map = await api(`/v1/profiles/${encodeURIComponent(profile)}/map`);
  if (isPlayerNearNpc(map?.state?.player, target)) return;

  await moveToTargetWithRoute(destination, profile);
  const startedAt = Date.now();
  let sawMoving = false;
  while (Date.now() - startedAt < 120000) {
    await new Promise((resolve) => setTimeout(resolve, 750));
    map = await api(`/v1/profiles/${encodeURIComponent(profile)}/map`);
    const player = map?.state?.player;
    if (isPlayerNearNpc(player, target)) return;
    if (map?.state?.navigationMoving) sawMoving = true;
    if (!map?.state?.navigationMoving && sawMoving && Date.now() - startedAt > 4000) {
      throw new Error('Navigation stopped before reaching the NPC.');
    }
  }
  throw new Error('Timed out waiting to reach the NPC.');
}

function isReadyForDelivery(quest) {
  return String(quest?.status || '').toLowerCase().includes('ready');
}

function isTurnInCandidate(quest) {
  if (isReadyForDelivery(quest)) return true;
  const target = quest?.npcTarget;
  if (!target?.hasPosition) return false;
  const distance = Number(target.distance);
  return Number.isFinite(distance) && distance <= 30;
}

function updateCompleteAllButton(quests) {
  if (!questCompleteAllButton) return;
  const candidateCount = (Array.isArray(quests) ? quests : []).filter(isTurnInCandidate).length;
  questCompleteAllButton.disabled = completeAllRunning || candidateCount === 0;
  questCompleteAllButton.title = candidateCount
    ? `Turn in ${candidateCount} quest${candidateCount === 1 ? '' : 's'} in this region`
    : 'No quests are ready to complete here.';
}

async function completeAllReady() {
  const profile = state.selectedProfile;
  if (!profile || completeAllRunning) return;

  const readyQuests = (questsState?.state?.quests || []).filter(isTurnInCandidate);
  if (!readyQuests.length) {
    setMessage('No quests are ready to complete in this region.');
    return;
  }

  completeAllRunning = true;
  updateCompleteAllButton(questsState?.state?.quests);
  try {
    setMessage(`Completing ${readyQuests.length} quest${readyQuests.length === 1 ? '' : 's'}...`);
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/quests/region-complete-all`, {
      method: 'POST',
      body: JSON.stringify({})
    });
    const completed = Number(response?.data?.completed || 0);
    const errors = Array.isArray(response?.data?.errors) ? response.data.errors : [];
    if (completed > 0) {
      setMessage(
        `Completed ${completed} quest${completed === 1 ? '' : 's'}${
          errors.length ? `; ${errors.join('; ')}` : ''
        }.`
      );
    } else {
      setMessage(errors.join('; ') || 'No quests were completed.');
    }
  } catch (error) {
    setMessage(error.message || 'Could not complete ready quests.');
  } finally {
    completeAllRunning = false;
    await refreshQuests();
  }
}

async function takeAllAvailable() {
  const profile = state.selectedProfile;
  if (!profile || takeAllRunning) return;
  const quests = availableState?.state?.quests || [];
  const groups = new Map();
  for (const quest of quests) {
    const target = quest?.npcTarget;
    if (!target?.code || !target.hasPosition) continue;
    if (!groups.has(target.code)) groups.set(target.code, target);
  }
  if (!groups.size) {
    setMessage('No available quest NPCs in this region.');
    return;
  }

  takeAllRunning = true;
  if (questTakeAllButton) questTakeAllButton.disabled = true;
  let acceptedTotal = 0;
  const errors = [];
  try {
    let index = 0;
    for (const [code, target] of groups) {
      index++;
      const name = target.name || code;
      try {
        setMessage(`Take all: moving to ${name} (${index}/${groups.size})...`);
        await moveToNpcAndWait(profile, target);
        setMessage(`Take all: talking to ${name}...`);
        const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/quests/accept-all`, {
          method: 'POST',
          body: JSON.stringify({ npcCode: code })
        });
        const accepted = Number(response?.data?.accepted || 0);
        acceptedTotal += accepted;
        if (!accepted) errors.push(`${name}: no quests accepted`);
      } catch (error) {
        errors.push(`${name}: ${error.message || 'failed'}`);
      }
      void refreshQuests();
    }
    if (acceptedTotal > 0) {
      setMessage(
        `Accepted ${acceptedTotal} quest${acceptedTotal === 1 ? '' : 's'}${errors.length ? `; ${errors.join('; ')}` : ''}.`
      );
    } else {
      setMessage(errors.join('; ') || 'No quests were accepted.');
    }
  } finally {
    takeAllRunning = false;
    if (questTakeAllButton) questTakeAllButton.disabled = false;
    void refreshQuests();
  }
}

function renderAvailableQuestCard(quest) {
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
  if (quest.npcTarget?.code) {
    const talkButton = createTextElement('button', 'quest-action-button', 'Talk');
    talkButton.type = 'button';
    talkButton.title = `Talk to ${quest.npcTarget.name || quest.npcTarget.code}`;
    talkButton.addEventListener('click', () => void talkToNpc(quest.npcTarget));
    actions.append(talkButton);
  }
  if (actions.childElementCount) header.append(actions);
  card.append(header);

  const badges = document.createElement('div');
  badges.className = 'quest-card-badges';
  badges.append(createBadge('Available', 'active'));
  if (quest.level) badges.append(createBadge(`Lv.${quest.level}`));
  if (quest.noticeNpc) badges.append(createBadge(quest.noticeNpc));
  if (badges.childElementCount) card.append(badges);

  const npcs = (Array.isArray(quest.npcs) ? quest.npcs : []).map((npc) => npc?.name || npc?.code || `NPC ${npc?.id ?? ''}`);
  const npcSection = createSection('Start NPC', npcs);
  if (npcSection) card.append(npcSection);

  return card;
}

function renderAvailableQuests() {
  if (!questAvailableList || !questAvailableStatus) return;
  const profile = state.selectedProfile;
  const setTakeAllDisabled = (disabled) => {
    if (questTakeAllButton) questTakeAllButton.disabled = disabled || takeAllRunning;
  };

  if (!profile) {
    availableState = null;
    setTakeAllDisabled(true);
    if (questAvailableRegion) questAvailableRegion.textContent = '';
    questAvailableStatus.textContent = '';
    questAvailableList.replaceChildren();
    return;
  }
  if (!availableState) {
    setTakeAllDisabled(true);
    if (questAvailableRegion) questAvailableRegion.textContent = '';
    questAvailableStatus.textContent = 'Loading available quests...';
    questAvailableList.replaceChildren();
    return;
  }
  if (!availableState.sessionRunning) {
    setTakeAllDisabled(true);
    if (questAvailableRegion) questAvailableRegion.textContent = '';
    questAvailableStatus.textContent = `Start a worker for ${profile} to view available quests.`;
    questAvailableList.replaceChildren();
    return;
  }
  if (availableState.error) {
    setTakeAllDisabled(true);
    if (questAvailableRegion) questAvailableRegion.textContent = '';
    questAvailableStatus.textContent = availableState.error;
    questAvailableList.replaceChildren();
    return;
  }

  const snapshot = availableState.state || {};
  const quests = Array.isArray(snapshot.quests) ? snapshot.quests : [];
  const regionName = snapshot.regionName || (snapshot.region ? `Region ${snapshot.region}` : 'current region');
  if (questAvailableRegion) questAvailableRegion.textContent = regionName;
  questAvailableStatus.textContent = `${quests.length} candidate quest${quests.length === 1 ? '' : 's'} with a start NPC in ${regionName}.`;
  setTakeAllDisabled(!quests.some((quest) => quest?.npcTarget?.code && quest.npcTarget.hasPosition));
  questAvailableList.replaceChildren();
  if (!quests.length) {
    questAvailableList.append(createTextElement('p', 'muted', 'No candidate quests in this region.'));
    refreshIcons();
    return;
  }
  for (const quest of quests) questAvailableList.append(renderAvailableQuestCard(quest));
  refreshIcons();
}

function renderQuests() {
  if (!questSection) return;
  const profile = state.selectedProfile;
  if (!profile) {
    questSection.hidden = true;
    questsState = null;
    updateCompleteAllButton([]);
    if (questList) questList.replaceChildren();
    return;
  }

  questSection.hidden = false;
  if (questCharacter) questCharacter.textContent = questsState?.state?.character || profile;

  if (!questsState) {
    if (questStatus) questStatus.textContent = 'Loading quests...';
    updateCompleteAllButton([]);
    if (questList) questList.replaceChildren();
    return;
  }
  if (!questsState.sessionRunning) {
    if (questStatus) questStatus.textContent = `Start a worker for ${profile} to view quests.`;
    updateCompleteAllButton([]);
    if (questList) questList.replaceChildren();
    return;
  }
  if (questsState.error) {
    if (questStatus) questStatus.textContent = questsState.error;
    updateCompleteAllButton([]);
    if (questList) questList.replaceChildren();
    return;
  }

  const snapshot = questsState.state || {};
  const quests = Array.isArray(snapshot.quests) ? snapshot.quests : [];
  updateCompleteAllButton(quests);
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
    availableState = null;
    renderQuests();
    renderAvailableQuests();
    renderQuestDialog();
    return;
  }
  if (loading) return;
  loading = true;
  try {
    const [data, available] = await Promise.all([
      api(`/v1/profiles/${encodeURIComponent(profile)}/quests`),
      api(`/v1/profiles/${encodeURIComponent(profile)}/quests/available`).catch((error) => ({
        profile,
        sessionRunning: true,
        error: error.message
      }))
    ]);
    if (profile !== state.selectedProfile) return;
    questsState = data;
    availableState = available;
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    questsState = { profile, sessionRunning: false, error: error.message };
    availableState = null;
  } finally {
    loading = false;
  }
  renderQuests();
  renderAvailableQuests();
  renderQuestDialog();
}

export function initQuests() {
  renderQuests();
  renderAvailableQuests();
  renderQuestDialog();
}
