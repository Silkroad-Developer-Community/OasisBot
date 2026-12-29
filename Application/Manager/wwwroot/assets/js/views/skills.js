import { api, getProfileSyncTargets, saveProfileConfig } from '../api.js';
import { state, findSessionForProfile } from '../state.js';
import { createTextElement, refreshIcons, setMessage, setViewStatus } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';
import { createIconSelect } from '../ui/icon-select.js';
import { createInitials } from '../ui/format.js';
import { showSkillInfo } from '../ui/skill-info.js';
import { attachSkillTooltip } from '../ui/skill-tooltip.js';

const skillsSection = document.getElementById('skills-section');
const attackList = document.getElementById('skills-attack-list');
const buffList = document.getElementById('skills-buff-list');
const attackSelectedList = document.getElementById('skills-attack-selected');
const buffSelectedList = document.getElementById('skills-buff-selected');
const monsterTypeSelect = document.getElementById('skills-monster-type');
const addMonsterGroupButton = document.getElementById('skills-add-monster-group');
const monsterGroupEditor = document.getElementById('skills-monster-group-editor');
const clearAttackButton = document.getElementById('skills-clear-attack');
const clearBuffButton = document.getElementById('skills-clear-buff');
const showAttacksCheckbox = document.getElementById('skills-show-attacks');
const showBuffsCheckbox = document.getElementById('skills-show-buffs');
const latestOnlyCheckbox = document.getElementById('skills-latest-only');
const optionInputs = Array.from(document.querySelectorAll('[data-skills-option]'));
const numberInputs = Array.from(document.querySelectorAll('[data-skills-number]'));

const contextMenu = createContextMenu();

const monsterTypes = [
  { index: 0, label: 'General (Default)' },
  { index: 1, label: 'Champion' },
  { index: 2, label: 'Giant' },
  { index: 3, label: 'General (Party)' },
  { index: 4, label: 'Champion (Party)' },
  { index: 5, label: 'Giant (Party)' },
  { index: 6, label: 'Elite' },
  { index: 7, label: 'Strong' },
  { index: 8, label: 'Unique' },
  { index: 9, label: 'Event' }
];

function rarityTargetKey(index) {
  return `rarity:${Number(index) || 0}`;
}

function groupTargetKey(id) {
  return `group:${String(id ?? '')}`;
}

let skillsData = null;
let skillReferences = [];
let skillsConfig = null;
let configProfile = '';
let skillsError = '';
let sessionRunning = false;
let selectedAttackTarget = rarityTargetKey(0);
let draggedConfiguredSkill = null;
const collapsedMasteries = new Set();
const monsterCatalogCache = new Map();
let saveQueue = Promise.resolve();

const imbueSelect = createIconSelect(document.getElementById('skills-imbue-select'), {
  onChange: (value) => setSpecialSkill('imbueSkillId', value),
  onInfo: (skillId) => showSkillInfo(skillId)
});
const teleportSelect = createIconSelect(document.getElementById('skills-teleport-select'), {
  onChange: (value) => setSpecialSkill('teleportSkillId', value),
  onInfo: (skillId) => showSkillInfo(skillId)
});
const resurrectionSelect = createIconSelect(document.getElementById('skills-resurrection-select'), {
  onChange: (value) => setSpecialSkill('resurrectionSkillId', value),
  onInfo: (skillId) => showSkillInfo(skillId)
});

function normalizeConfig(raw) {
  const source = raw || {};
  const attackSkillsByRarity = {};
  for (let index = 0; index < 10; index++) {
    const values = source.attackSkillsByRarity?.[index] ?? source.attackSkillsByRarity?.[String(index)] ?? [];
    attackSkillsByRarity[index] = [...new Set(Array.from(values, Number).filter((value) => Number.isFinite(value) && value > 0))];
  }
  const attackSkillGroups = [];
  const seenGroupIds = new Set();
  const rawGroups = Array.isArray(source.attackSkillGroups)
    ? source.attackSkillGroups
    : Array.isArray(source.AttackSkillGroups)
      ? source.AttackSkillGroups
      : [];
  for (const rawGroup of rawGroups) {
    if (!rawGroup || typeof rawGroup !== 'object') continue;
    let id = String(rawGroup.id ?? rawGroup.Id ?? '').trim();
    if (!id || seenGroupIds.has(id)) {
      id = `group-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;
    }
    seenGroupIds.add(id);
    const name = String(rawGroup.name ?? rawGroup.Name ?? '').trim() || 'Monster group';
    const codes = [];
    const seenCodes = new Set();
    for (const entry of rawGroup.monsterCodes ?? rawGroup.MonsterCodes ?? []) {
      const code = String(entry ?? '').trim();
      if (!code) continue;
      const key = code.toLowerCase();
      if (seenCodes.has(key)) continue;
      seenCodes.add(key);
      codes.push(code);
    }
    const skillIds = [
      ...new Set(
        Array.from(rawGroup.skillIds ?? rawGroup.SkillIds ?? [], Number).filter((value) => Number.isFinite(value) && value > 0)
      )
    ];
    attackSkillGroups.push({ id, name, monsterCodes: codes, skillIds });
  }

  return {
    imbueSkillId: Number(source.imbueSkillId) || 0,
    teleportSkillId: Number(source.teleportSkillId) || 0,
    resurrectionSkillId: Number(source.resurrectionSkillId) || 0,
    attackSkillsByRarity,
    attackSkillGroups,
    buffSkills: [...new Set(Array.from(source.buffSkills || [], Number).filter((value) => Number.isFinite(value) && value > 0))],
    useSkillsInOrder: Boolean(source.useSkillsInOrder),
    useDefaultAttack: source.useDefaultAttack !== false,
    castBuffsBetweenAttacks: source.castBuffsBetweenAttacks !== false,
    castBuffsDuringWalkBack: Boolean(source.castBuffsDuringWalkBack),
    castBuffsInTowns: Boolean(source.castBuffsInTowns),
    useTeleportSkill: Boolean(source.useTeleportSkill),
    warlockMode: Boolean(source.warlockMode),
    doNotAttack: Boolean(source.doNotAttack),
    acceptResurrection: source.acceptResurrection !== false,
    resurrectPartyMembers: Boolean(source.resurrectPartyMembers),
    resDelaySeconds: source.resDelaySeconds ?? 120,
    resRadius: source.resRadius ?? 100,
    showAttacks: source.showAttacks !== false,
    showBuffs: source.showBuffs !== false,
    hideLowerLevelSkills: Boolean(source.hideLowerLevelSkills)
  };
}

function getSelectedAttackGroup() {
  if (!skillsConfig || !selectedAttackTarget.startsWith('group:')) return null;
  const groupId = selectedAttackTarget.slice('group:'.length);
  return (skillsConfig.attackSkillGroups || []).find((group) => group.id === groupId) || null;
}

function getAttackSkillsForTarget(targetKey) {
  if (!skillsConfig) return [];
  const key = String(targetKey || '');
  if (key.startsWith('group:')) {
    const groupId = key.slice('group:'.length);
    const group = (skillsConfig.attackSkillGroups || []).find((entry) => entry.id === groupId);
    if (!group) return [];
    if (!Array.isArray(group.skillIds)) group.skillIds = [];
    return group.skillIds;
  }
  const rarity = Number(key.slice('rarity:'.length)) || 0;
  const list = skillsConfig.attackSkillsByRarity[rarity];
  if (Array.isArray(list)) return list;
  return (skillsConfig.attackSkillsByRarity[rarity] = []);
}

function getAttackTargetLabel(targetKey) {
  const key = String(targetKey || '');
  if (key.startsWith('group:')) {
    const groupId = key.slice('group:'.length);
    const group = (skillsConfig?.attackSkillGroups || []).find((entry) => entry.id === groupId);
    return group ? `Group: ${group.name}` : 'Monster group';
  }
  const rarity = Number(key.slice('rarity:'.length)) || 0;
  return monsterTypes.find((type) => type.index === rarity)?.label || 'General (Default)';
}

function createAttackTargetOptions() {
  const options = monsterTypes.map((type) => ({
    value: rarityTargetKey(type.index),
    label: type.label
  }));
  for (const group of skillsConfig?.attackSkillGroups || []) {
    options.push({
      value: groupTargetKey(group.id),
      label: `Group: ${group.name}`
    });
  }
  return options;
}

function attackTargetExists(targetKey) {
  if (String(targetKey).startsWith('group:')) return Boolean(getSelectedAttackGroup());
  return monsterTypes.some((type) => rarityTargetKey(type.index) === targetKey);
}

function createMonsterGroup() {
  if (!skillsConfig) return null;
  if (!Array.isArray(skillsConfig.attackSkillGroups)) skillsConfig.attackSkillGroups = [];
  const existingNames = new Set((skillsConfig.attackSkillGroups || []).map((group) => String(group.name || '').toLowerCase()));
  let index = 1;
  while (existingNames.has(`group ${index}`.toLowerCase())) index += 1;
  const group = {
    id: `group-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`,
    name: `Group ${index}`,
    monsterCodes: [],
    skillIds: []
  };
  skillsConfig.attackSkillGroups.push(group);
  selectedAttackTarget = groupTargetKey(group.id);
  return group;
}

function createSkillIcon(skill) {
  const profile = state.selectedProfile;
  if (!profile || !skill?.id) return createTextElement('span', 'skills-icon-fallback', createInitials(skill?.name));

  const image = document.createElement('img');
  image.className = 'skills-icon';
  image.alt = '';
  image.draggable = false;
  image.loading = 'lazy';
  image.src = `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${skill.id}`;
  image.addEventListener('error', () => {
    if (image.parentNode) image.replaceWith(createTextElement('span', 'skills-icon-fallback', createInitials(skill.name)));
  });
  return image;
}

function getSkillById(skillId) {
  const live = skillsData?.skills?.find((skill) => Number(skill.id) === Number(skillId));
  if (live) return live;
  return skillReferences.find((skill) => Number(skill.id) === Number(skillId)) || null;
}

function getMasteries() {
  return skillsData?.masteries || [];
}

function rowKey(skill) {
  const tab = Number(skill.skillTab);
  const page = Number(skill.skillPage);
  const column = Number(skill.skillColumn);
  if (tab !== 255 && page !== 255 && column !== 255) {
    return `${skill.masteryId}:ui:${tab}:${page}:${column}`;
  }
  if (skill.basicGroup && skill.basicGroup !== 'xxx') {
    const rowFamily = skill.basicGroup.replace(/_[A-Z]$/, '');
    return `${skill.masteryId}:${rowFamily}`;
  }
  if (Number(skill.groupId) > 0) return `${skill.masteryId}:g:${skill.groupId}`;
  return `${skill.masteryId}:i:${skill.id}`;
}

function filterLatestSkills(skills, force = false) {
  if (!force && !skillsConfig?.hideLowerLevelSkills) return skills;

  const groups = new Map();
  for (const skill of skills) {
    const key = rowKey(skill);
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(skill);
  }

  const result = [];
  for (const group of groups.values()) {
    const first = group[0];
    const hasUiLayout = Number(first.skillTab) !== 255 && Number(first.skillPage) !== 255 && Number(first.skillColumn) !== 255;
    let candidates = group;
    if (hasUiLayout) {
      const highestRow = Math.max(...group.map((skill) => Number(skill.skillRow) || 0));
      candidates = group.filter((skill) => (Number(skill.skillRow) || 0) === highestRow);
    }
    const highestLevel = Math.max(...candidates.map((skill) => Number(skill.level) || 0));
    result.push(...candidates.filter((skill) => (Number(skill.level) || 0) === highestLevel));
  }
  return result;
}

function getAvailableSkills() {
  const all = [...(skillsData?.skills || [])];
  const attacks = filterLatestSkills(all.filter((skill) => skill.isAttack && !skill.isImbue));
  const buffs = filterLatestSkills(all.filter((skill) => !skill.isAttack && !skill.isImbue));
  return { attacks, buffs };
}

function createSkillRow(skill, kind, options = {}) {
  const row = document.createElement('div');
  row.className = `skills-row${options.selected ? ' selected' : ''}`;
  row.dataset.skillId = String(skill.id);
  row.title = 'Right-click for actions';

  row.append(createSkillIcon(skill));

  const main = document.createElement('div');
  main.className = 'skills-row-main';
  main.append(createTextElement('div', 'skills-name', skill.name || `Skill #${skill.id}`));
  const metaParts = [`Lv. ${skill.level ?? '?'}`];
  if (skill.masteryName) metaParts.push(skill.masteryName);
  if (options.meta) metaParts.push(options.meta);
  main.append(createTextElement('div', 'skills-meta', metaParts.join(' · ')));
  row.append(main);

  const badges = document.createElement('div');
  badges.className = 'skills-badges';
  if (skill.isAttack && !skill.isImbue && skill.targetRequired) badges.append(createTextElement('span', 'skills-badge', 'Attack'));
  if (!skill.isAttack && !skill.isImbue) badges.append(createTextElement('span', 'skills-badge', 'Buff'));
  if (skill.isLowLevel) badges.append(createTextElement('span', 'skills-badge', 'Low level'));
  if (badges.childElementCount) row.append(badges);

  if (options.onContextMenu) {
    row.addEventListener('contextmenu', options.onContextMenu);
  }
  if (options.dragInfo) {
    row.draggable = true;
    row.classList.add('draggable');
    row.addEventListener('dragstart', (event) => {
      draggedConfiguredSkill = options.dragInfo;
      row.classList.add('dragging');
      if (event.dataTransfer) {
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', String(skill.id));
      }
    });
    row.addEventListener('dragend', () => {
      row.classList.remove('dragging');
      draggedConfiguredSkill = null;
      for (const node of document.querySelectorAll('.skills-row.drag-over')) node.classList.remove('drag-over');
    });
    row.addEventListener('dragover', (event) => {
      if (!draggedConfiguredSkill) return;
      const source = draggedConfiguredSkill;
      const sameList = source.kind === kind && (kind !== 'attack' || String(source.targetKey) === String(options.dragInfo.targetKey));
      if (!sameList || Number(source.skillId) === Number(skill.id)) return;
      event.preventDefault();
      if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
      row.classList.add('drag-over');
    });
    row.addEventListener('dragleave', (event) => {
      if (!row.contains(event.relatedTarget)) row.classList.remove('drag-over');
    });
    row.addEventListener('drop', (event) => {
      event.preventDefault();
      row.classList.remove('drag-over');
      const source = draggedConfiguredSkill;
      if (!source) return;
      const sameList = source.kind === kind && (kind !== 'attack' || String(source.targetKey) === String(options.dragInfo.targetKey));
      if (!sameList || Number(source.skillId) === Number(skill.id)) return;
      const moved = reorderConfiguredSkill(source.skillId, kind, options.dragInfo.targetKey, skill.id);
      draggedConfiguredSkill = null;
      if (moved) {
        renderSkills();
        queueSave();
      }
    });
  }
  attachSkillTooltip(row, skill);
  return row;
}

function renderAvailableList(container, skills, kind, emptyMessage) {
  container.replaceChildren();
  if (!skills.length) {
    container.append(createTextElement('div', 'skills-empty', emptyMessage));
    return;
  }

  const masteryOrder = new Map(getMasteries().map((mastery, index) => [String(mastery.id), index]));
  const groups = new Map();
  for (const skill of skills) {
    const masteryId = String(skill.masteryId ?? 0);
    if (!groups.has(masteryId)) groups.set(masteryId, []);
    groups.get(masteryId).push(skill);
  }

  const sortedGroups = Array.from(groups.entries()).sort((left, right) => {
    const leftOrder = masteryOrder.has(left[0]) ? masteryOrder.get(left[0]) : Number.MAX_SAFE_INTEGER;
    const rightOrder = masteryOrder.has(right[0]) ? masteryOrder.get(right[0]) : Number.MAX_SAFE_INTEGER;
    return leftOrder - rightOrder;
  });

  for (const [masteryId, groupSkills] of sortedGroups) {
    const mastery = getMasteries().find((item) => String(item.id) === masteryId);
    const masteryName = mastery?.name || groupSkills[0]?.masteryName || 'Ability';
    const key = `${kind}:${masteryId}`;
    const details = document.createElement('details');
    details.className = 'skills-mastery';
    details.open = !collapsedMasteries.has(key);
    details.addEventListener('toggle', () => {
      if (details.open) collapsedMasteries.delete(key);
      else collapsedMasteries.add(key);
    });

    const summary = document.createElement('summary');
    summary.className = 'skills-mastery-summary';
    summary.append(createTextElement('span', 'skills-mastery-name', masteryName));
    const summaryActions = document.createElement('span');
    summaryActions.className = 'skills-mastery-actions';
    summaryActions.append(createTextElement('span', 'skills-mastery-meta', `${mastery ? `Lv. ${mastery.level} · ` : ''}${groupSkills.length} skill${groupSkills.length === 1 ? '' : 's'}`));
    const useAllButton = document.createElement('button');
    useAllButton.type = 'button';
    useAllButton.className = 'skills-mastery-use-all';
    useAllButton.textContent = 'Use all latest';
    useAllButton.title = kind === 'attack'
      ? `Add all latest ${masteryName} attack skills to the configured attacks for the selected monster type`
      : `Add all latest ${masteryName} buff skills to configured buffs`;
    useAllButton.addEventListener('click', (event) => {
      event.preventDefault();
      event.stopPropagation();
      useAllLatestMasterySkills(groupSkills, kind);
    });
    summaryActions.append(useAllButton);
    summary.append(summaryActions);
    details.append(summary);

    const list = document.createElement('div');
    list.className = 'skills-mastery-list';
    for (const skill of groupSkills) {
      const row = createSkillRow(skill, kind, {
        onContextMenu: (event) => openAvailableSkillMenu(event, skill, kind)
      });
      list.append(row);
    }
    details.append(list);
    container.append(details);
  }
}

function renderSelectedList(container, skillIds, kind, targetKey, emptyMessage) {
  container.replaceChildren();
  if (!skillIds.length) {
    container.append(createTextElement('div', 'skills-empty', emptyMessage));
    return;
  }

  const label = kind === 'attack' ? getAttackTargetLabel(targetKey) : '';
  for (const skillId of skillIds) {
    const skill = getSkillById(skillId) || {
      id: skillId,
      name: `Unknown skill #${skillId}`,
      level: '?',
      masteryName: ''
    };
    const row = createSkillRow(skill, kind, {
      selected: true,
      meta: kind === 'attack' ? label : '',
      dragInfo: { skillId, kind, targetKey },
      onContextMenu: (event) => openSelectedSkillMenu(event, skillId, kind, targetKey)
    });
    container.append(row);
  }
}

function addOption(select, value, label) {
  const option = document.createElement('option');
  option.value = String(value);
  option.textContent = label;
  select.append(option);
}

function renderMonsterTypeSelect() {
  monsterTypeSelect.replaceChildren();
  const typeGroup = document.createElement('optgroup');
  typeGroup.label = 'Monster types';
  for (const type of monsterTypes) addOption(typeGroup, rarityTargetKey(type.index), type.label);
  monsterTypeSelect.append(typeGroup);
  const groups = skillsConfig?.attackSkillGroups || [];
  if (groups.length) {
    const customGroup = document.createElement('optgroup');
    customGroup.label = 'Custom monster groups';
    for (const group of groups) {
      const count = (group.monsterCodes || []).length;
      addOption(customGroup, groupTargetKey(group.id), `${group.name} (${count} monster${count === 1 ? '' : 's'})`);
    }
    monsterTypeSelect.append(customGroup);
  }
  if (!attackTargetExists(selectedAttackTarget)) selectedAttackTarget = rarityTargetKey(0);
  monsterTypeSelect.value = selectedAttackTarget;
}

function createSkillSelectItem(skill, profile) {
  return {
    value: String(skill.id),
    infoId: String(skill.id),
    label: `${skill.name} lv.${skill.level}`,
    iconUrl: profile ? `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${skill.id}` : '',
    iconText: createInitials(skill.name)
  };
}

function renderSkillSelect(select, selectedId, predicate, emptyLabel) {
  const profile = state.selectedProfile;
  const known = skillsData?.skills || [];
  const latestKnown = filterLatestSkills(known);
  const items = [{ value: '0', label: emptyLabel, iconText: '-' }];
  for (const skill of latestKnown.filter(predicate)) {
    items.push(createSkillSelectItem(skill, profile));
  }
  if (selectedId && !items.some((option) => option.value === String(selectedId))) {
    const fallback = getSkillById(selectedId);
    items.push(fallback ? createSkillSelectItem(fallback, profile) : { value: String(selectedId), label: `Skill #${selectedId}`, iconText: '?' });
  }
  select.setOptions(items, String(selectedId || 0));
}

function renderSpecialSelects() {
  renderSkillSelect(imbueSelect, skillsConfig.imbueSkillId, (skill) => skill.isImbue, 'None');
  renderSkillSelect(teleportSelect, skillsConfig.teleportSkillId, (skill) => skill.isTeleport, 'None');
  renderSkillSelect(resurrectionSelect, skillsConfig.resurrectionSkillId, (skill) => skill.isResurrection, 'None');
}

function getMonsterCatalogEntry(profile) {
  const key = String(profile || '').trim().toLowerCase();
  if (!key) return null;
  let entry = monsterCatalogCache.get(key);
  if (!entry) {
    entry = {
      key,
      items: [],
      lookup: new Map(),
      loaded: false,
      loading: false,
      error: ''
    };
    monsterCatalogCache.set(key, entry);
  }
  return entry;
}

function ensureMonsterCatalog(profile) {
  const entry = getMonsterCatalogEntry(profile);
  if (!entry || entry.loaded || entry.loading || entry.error) return entry;
  entry.loading = true;
  api(`/v1/profiles/${encodeURIComponent(profile)}/monsters`)
    .then((response) => {
      const items = Array.isArray(response?.monsters) ? response.monsters : [];
      entry.items = items
        .map((item) => ({
          id: Number(item.id) || 0,
          codeName: String(item.codeName || '').trim(),
          name: String(item.name || item.codeName || '').trim(),
          level: Number(item.level) || 0
        }))
        .filter((item) => item.codeName);
      entry.lookup = new Map(entry.items.map((item) => [item.codeName.toLowerCase(), item]));
      entry.loaded = true;
      entry.error = response?.error || (!response?.available ? 'Monster data is unavailable.' : '');
    })
    .catch((error) => {
      entry.error = error?.message || 'Could not load monster data.';
    })
    .finally(() => {
      entry.loading = false;
      if ((state.selectedProfile || '').toLowerCase() === entry.key && getSelectedAttackGroup()) {
        renderMonsterGroupEditor();
        refreshIcons();
      }
    });
  return entry;
}

function findMonsterInCatalog(code) {
  const entry = getMonsterCatalogEntry(state.selectedProfile);
  return entry?.lookup?.get(String(code || '').toLowerCase()) || null;
}

function renderMonsterGroupEditor() {
  if (!monsterGroupEditor) return;
  const group = getSelectedAttackGroup();
  if (!group) {
    monsterGroupEditor.hidden = true;
    monsterGroupEditor.replaceChildren();
    return;
  }

  ensureMonsterCatalog(state.selectedProfile);
  monsterGroupEditor.hidden = false;
  monsterGroupEditor.replaceChildren();

  const grid = document.createElement('div');
  grid.className = 'skills-monster-group-grid';

  const nameField = document.createElement('label');
  nameField.className = 'skills-monster-group-field';
  nameField.append(createTextElement('span', '', 'Group name'));
  const nameInput = document.createElement('input');
  nameInput.type = 'text';
  nameInput.maxLength = 128;
  nameInput.value = group.name || '';
  nameInput.placeholder = 'Group name';
  nameInput.setAttribute('aria-label', 'Monster group name');
  nameInput.addEventListener('change', () => {
    group.name = nameInput.value.trim() || 'Monster group';
    renderSkills();
    queueSave();
  });
  nameField.append(nameInput);
  grid.append(nameField);

  const codesField = document.createElement('div');
  codesField.className = 'skills-monster-group-codes';
  const codesHead = document.createElement('div');
  codesHead.className = 'skills-monster-group-codes-head';
  codesHead.append(createTextElement('span', '', 'Monsters'));
  const count = (group.monsterCodes || []).length;
  codesHead.append(createTextElement('span', 'muted', `${count} selected`));
  codesField.append(codesHead);

  const chips = document.createElement('div');
  chips.className = 'skills-monster-group-chips';
  for (const code of group.monsterCodes || []) {
    const info = findMonsterInCatalog(code);
    const chip = document.createElement('span');
    chip.className = 'monster-picker-chip';
    chip.title = info?.name ? `${info.name} · ${code}` : code;
    const label = document.createElement('span');
    label.className = 'monster-picker-chip-name';
    label.textContent = info?.name || code;
    const codeLabel = document.createElement('span');
    codeLabel.className = 'monster-picker-chip-code';
    codeLabel.textContent = code;
    const remove = document.createElement('button');
    remove.type = 'button';
    remove.title = `Remove ${info?.name || code}`;
    remove.setAttribute('aria-label', `Remove ${info?.name || code}`);
    remove.textContent = '×';
    remove.addEventListener('click', () => {
      group.monsterCodes = (group.monsterCodes || []).filter((entry) => entry.toLowerCase() !== code.toLowerCase());
      renderSkills();
      queueSave();
    });
    chip.append(label, codeLabel, remove);
    chips.append(chip);
  }
  if (!chips.childElementCount) {
    codesField.append(createTextElement('p', 'skills-monster-group-empty muted', 'No monsters selected yet. Search below to add specific monsters.'));
  }
  codesField.append(chips);

  const searchWrap = document.createElement('div');
  searchWrap.className = 'monster-picker-search';
  const searchIcon = document.createElement('i');
  searchIcon.setAttribute('data-lucide', 'search');
  searchIcon.setAttribute('aria-hidden', 'true');
  const searchInput = document.createElement('input');
  searchInput.type = 'search';
  searchInput.className = 'monster-picker-input';
  searchInput.placeholder = 'Search monsters to add...';
  searchInput.autocomplete = 'off';
  searchInput.setAttribute('aria-label', 'Search monsters to add to group');
  const menu = document.createElement('div');
  menu.className = 'monster-picker-menu';
  menu.hidden = true;
  searchWrap.append(searchIcon, searchInput, menu);
  codesField.append(searchWrap);
  grid.append(codesField);
  monsterGroupEditor.append(grid);

  let suggestions = [];
  const addMonsterCode = (code) => {
    const normalized = String(code || '').trim();
    if (!normalized) return;
    if (!group.monsterCodes.some((entry) => entry.toLowerCase() === normalized.toLowerCase())) {
      group.monsterCodes.push(normalized);
      queueSave();
    }
    renderSkills();
    refreshIcons();
  };

  const renderSearchMenu = () => {
    const entry = getMonsterCatalogEntry(state.selectedProfile);
    menu.replaceChildren();
    menu.hidden = false;
    suggestions = [];
    const appendEmpty = (text) => menu.append(createTextElement('div', 'monster-picker-empty', text));
    if (!entry?.loaded) {
      appendEmpty(entry?.error || 'Loading monsters...');
      return;
    }
    const tokens = searchInput.value
      .trim()
      .toLowerCase()
      .split(/\s+/)
      .filter(Boolean);
    const selected = new Set((group.monsterCodes || []).map((code) => code.toLowerCase()));
    const matches = [];
    for (const item of entry.items) {
      if (selected.has(item.codeName.toLowerCase())) continue;
      const haystack = `${item.name} ${item.codeName} ${item.level}`.toLowerCase();
      if (tokens.length && !tokens.every((token) => haystack.includes(token))) continue;
      let score = 2;
      if (tokens.length) {
        const first = tokens[0];
        if (item.name.toLowerCase() === first || item.codeName.toLowerCase() === first) score = 0;
        else if (item.name.toLowerCase().startsWith(first) || item.codeName.toLowerCase().startsWith(first)) score = 1;
      }
      matches.push({ item, score });
    }
    matches.sort(
      (left, right) =>
        left.score - right.score ||
        left.item.name.localeCompare(right.item.name, undefined, { sensitivity: 'base' }) ||
        left.item.level - right.item.level ||
        left.item.codeName.localeCompare(right.item.codeName, undefined, { sensitivity: 'base' })
    );
    suggestions = matches.slice(0, 60).map((entryItem) => entryItem.item);
    if (!suggestions.length) {
      appendEmpty(searchInput.value.trim() ? 'No matching monsters. Press Enter to add the typed code.' : 'No more monsters to add.');
      return;
    }
    for (const item of suggestions) {
      const option = document.createElement('button');
      option.type = 'button';
      option.className = 'monster-picker-option';
      option.setAttribute('role', 'option');
      const main = document.createElement('span');
      main.className = 'monster-picker-option-main';
      const name = document.createElement('span');
      name.className = 'monster-picker-option-name';
      name.textContent = item.name || item.codeName;
      const codeLabel = document.createElement('span');
      codeLabel.className = 'monster-picker-option-code';
      codeLabel.textContent = item.codeName;
      main.append(name, codeLabel);
      const level = document.createElement('span');
      level.className = 'monster-picker-option-level';
      level.textContent = item.level ? `Lv.${item.level}` : '—';
      option.append(main, level);
      option.addEventListener('pointerdown', (event) => event.preventDefault());
      option.addEventListener('click', () => addMonsterCode(item.codeName));
      menu.append(option);
    }
  };

  searchInput.addEventListener('focus', renderSearchMenu);
  searchInput.addEventListener('input', renderSearchMenu);
  searchInput.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      const typed = searchInput.value.trim();
      const code = suggestions[0]?.codeName || (/^[A-Za-z0-9_]+$/.test(typed) && typed.includes('_') ? typed.toUpperCase() : '');
      if (code) addMonsterCode(code);
    } else if (event.key === 'Escape') {
      menu.hidden = true;
      searchInput.blur();
    }
  });
  searchInput.addEventListener('blur', () => {
    setTimeout(() => {
      menu.hidden = true;
    }, 150);
  });

  const actions = document.createElement('div');
  actions.className = 'skills-monster-group-actions';
  const hint = createTextElement('span', 'muted', 'Custom groups are checked before rarity attack skills.');
  hint.style.marginRight = 'auto';
  actions.append(hint);
  const deleteButton = document.createElement('button');
  deleteButton.type = 'button';
  deleteButton.className = 'skills-clear-button danger-action';
  deleteButton.textContent = 'Delete group';
  deleteButton.addEventListener('click', () => {
    if (!window.confirm(`Delete monster group "${group.name}"?`)) return;
    skillsConfig.attackSkillGroups = (skillsConfig.attackSkillGroups || []).filter((entry) => entry.id !== group.id);
    selectedAttackTarget = rarityTargetKey(0);
    renderSkills();
    queueSave();
  });
  actions.append(deleteButton);
  monsterGroupEditor.append(actions);
}

function renderConfigControls() {
  showAttacksCheckbox.checked = skillsConfig.showAttacks;
  showBuffsCheckbox.checked = skillsConfig.showBuffs;
  latestOnlyCheckbox.checked = skillsConfig.hideLowerLevelSkills;
  for (const input of optionInputs) {
    input.checked = Boolean(skillsConfig[input.dataset.skillsOption]);
  }
  for (const input of numberInputs) {
    input.value = skillsConfig[input.dataset.skillsNumber] ?? 0;
  }
}

function renderSkillsHeader() {
  if (!state.selectedProfile) return;
  const character = skillsData?.character ? `${skillsData.character} · Level ${skillsData.level}` : 'No character loaded';
  const sessionText = sessionRunning ? 'Worker running' : 'No running worker';
  const errorText = skillsError ? ` · ${skillsError}` : '';
  setViewStatus('skills', `${state.selectedProfile} · ${character} · ${sessionText}${errorText}`);
}

function renderSkills() {
  if (!state.selectedProfile) {
    skillsSection.hidden = true;
    setViewStatus('skills', '');
    skillsData = null;
    skillsConfig = null;
    configProfile = '';
    return;
  }

  skillsSection.hidden = false;
  renderSkillsHeader();
  if (!skillsConfig) {
    attackList.replaceChildren(createTextElement('div', 'skills-empty', 'Loading skills...'));
    buffList.replaceChildren();
    attackSelectedList.replaceChildren();
    buffSelectedList.replaceChildren();
    return;
  }

  renderConfigControls();
  renderMonsterTypeSelect();
  renderMonsterGroupEditor();
  renderSpecialSelects();

  if (!skillsData) {
    const message = sessionRunning ? skillsError || 'Waiting for character skills...' : 'Start a worker and log in to view available skills.';
    renderAvailableList(attackList, [], 'attack', message);
    renderAvailableList(buffList, [], 'buff', message);
  } else {
    if (!skillsConfig.showAttacks) {
      renderAvailableList(attackList, [], 'attack', 'Attack skills are hidden.');
    } else {
      const { attacks } = getAvailableSkills();
      renderAvailableList(attackList, attacks, 'attack', 'No available attack skills.');
    }

    if (!skillsConfig.showBuffs) {
      renderAvailableList(buffList, [], 'buff', 'Buff skills are hidden.');
    } else {
      const { buffs } = getAvailableSkills();
      renderAvailableList(buffList, buffs, 'buff', 'No available buff skills.');
    }
  }

  const attackIds = getAttackSkillsForTarget(selectedAttackTarget);
  renderSelectedList(attackSelectedList, attackIds, 'attack', selectedAttackTarget, 'No attack skills configured for this monster group.');
  renderSelectedList(buffSelectedList, skillsConfig.buffSkills || [], 'buff', selectedAttackTarget, 'No buff skills configured.');
  if (clearAttackButton) clearAttackButton.disabled = attackIds.length === 0;
  if (clearBuffButton) clearBuffButton.disabled = (skillsConfig.buffSkills || []).length === 0;
  refreshIcons();
}

function queueSave() {
  const profile = state.selectedProfile;
  if (!profile || !skillsConfig) return;
  const snapshot = JSON.parse(JSON.stringify(skillsConfig));
  saveQueue = saveQueue.then(async () => {
    try {
      await saveProfileConfig(profile, 'skills', snapshot);
    } catch (error) {
      setMessage(error.message);
    }
  });
}

export async function refreshSkills() {
  const profile = state.selectedProfile;
  if (!profile) {
    skillsData = null;
    skillReferences = [];
    skillsConfig = null;
    configProfile = '';
    skillsError = '';
    sessionRunning = false;
    renderSkills();
    return;
  }

  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/skills`);
    if (profile !== state.selectedProfile) return;
    if (!skillsConfig || configProfile.toLowerCase() !== profile.toLowerCase()) {
      skillsConfig = normalizeConfig(data.config);
      configProfile = profile;
      selectedAttackTarget = rarityTargetKey(0);
      collapsedMasteries.clear();
    }
    sessionRunning = Boolean(data.sessionRunning);
    skillReferences = Array.isArray(data.skillReferences) ? data.skillReferences : [];
    skillsData = data.sessionRunning ? data.skills || null : null;
    skillsError = data.skillsError || '';
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    skillsData = null;
    skillReferences = [];
    skillsError = error.message;
  }
  renderSkills();
}

function addAttackSkill(skillId, targetKey) {
  if (!skillsConfig) return;
  const list = getAttackSkillsForTarget(targetKey);
  if (list.includes(skillId)) return;
  list.push(skillId);
  renderSkills();
  queueSave();
}

function addBuffSkill(skillId) {
  if (!skillsConfig) return;
  if (skillsConfig.buffSkills.includes(skillId)) return;
  skillsConfig.buffSkills.push(skillId);
  renderSkills();
  queueSave();
}

function removeConfiguredSkill(skillId, kind, targetKey) {
  if (!skillsConfig) return;
  if (kind === 'attack') {
    const list = getAttackSkillsForTarget(targetKey);
    const index = list.indexOf(skillId);
    if (index >= 0) list.splice(index, 1);
  } else {
    const index = skillsConfig.buffSkills.indexOf(skillId);
    if (index >= 0) skillsConfig.buffSkills.splice(index, 1);
  }
  renderSkills();
  queueSave();
}

function moveConfiguredSkill(skillId, kind, targetKey, direction) {
  if (!skillsConfig) return;
  const list = kind === 'attack' ? getAttackSkillsForTarget(targetKey) : skillsConfig.buffSkills;
  const index = list.indexOf(skillId);
  const target = index + direction;
  if (index < 0 || target < 0 || target >= list.length) return;
  [list[index], list[target]] = [list[target], list[index]];
  renderSkills();
  queueSave();
}

function reorderConfiguredSkill(skillId, kind, targetKey, targetSkillId) {
  if (!skillsConfig) return false;
  const list = kind === 'attack' ? getAttackSkillsForTarget(targetKey) : skillsConfig.buffSkills;
  const fromIndex = list.indexOf(Number(skillId));
  const targetIndex = list.indexOf(Number(targetSkillId));
  if (fromIndex < 0 || targetIndex < 0 || fromIndex === targetIndex) return false;
  list.splice(fromIndex, 1);
  list.splice(targetIndex, 0, Number(skillId));
  return true;
}

function useAllLatestMasterySkills(groupSkills, kind) {
  if (!skillsConfig) return;
  const latest = filterLatestSkills(groupSkills, true);
  if (!latest.length) return;
  if (kind === 'attack') {
    const list = getAttackSkillsForTarget(selectedAttackTarget);
    for (const skill of latest) {
      const id = Number(skill.id);
      if (id > 0 && !list.includes(id)) list.push(id);
    }
  } else {
    for (const skill of latest) {
      const id = Number(skill.id);
      if (id > 0 && !skillsConfig.buffSkills.includes(id)) skillsConfig.buffSkills.push(id);
    }
  }
  renderSkills();
  queueSave();
}

function clearConfiguredAttackSkills() {
  if (!skillsConfig) return;
  const list = getAttackSkillsForTarget(selectedAttackTarget);
  if (!list.length) return;
  list.length = 0;
  renderSkills();
  queueSave();
}

function clearConfiguredBuffSkills() {
  if (!skillsConfig || !skillsConfig.buffSkills.length) return;
  skillsConfig.buffSkills = [];
  renderSkills();
  queueSave();
}

async function castSkill(skillId) {
  const profile = state.selectedProfile;
  if (!profile) return;
  const targets = getProfileSyncTargets(profile).filter((target) => target.toLowerCase() === profile.toLowerCase() || findSessionForProfile(target));
  const errors = [];
  for (const target of targets) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(target)}/skills/cast`, {
        method: 'POST',
        body: JSON.stringify({ skillId })
      });
    } catch (error) {
      errors.push(`${target}: ${error.message}`);
    }
  }
  if (errors.length) setMessage(`Cast skill failed for ${errors.join('; ')}`);
}

function setSpecialSkill(key, value) {
  if (!skillsConfig) return;
  skillsConfig[key] = Number(value) || 0;
  renderSkills();
  queueSave();
}

function setImbueSkill(skillId) {
  if (!skillsConfig) return;
  skillsConfig.imbueSkillId = Number(skillsConfig.imbueSkillId) === Number(skillId) ? 0 : Number(skillId);
  renderSkills();
  queueSave();
}

function openAvailableSkillMenu(event, skill, kind) {
  event.preventDefault();
  const addItem =
    kind === 'attack'
      ? {
          label: 'Add',
          icon: 'plus',
          action: () => addAttackSkill(skill.id, rarityTargetKey(0)),
          submenu: [
            ...createAttackTargetOptions().map((target) => ({
              label: target.label,
              action: () => addAttackSkill(skill.id, target.value)
            })),
            { separator: true },
            {
              label: 'New monster group...',
              icon: 'plus',
              action: () => {
                const group = createMonsterGroup();
                if (!group) return;
                addAttackSkill(skill.id, groupTargetKey(group.id));
              }
            }
          ]
        }
      : {
          label: 'Add',
          icon: 'plus',
          action: () => addBuffSkill(skill.id)
        };

  const items = [
    addItem,
    {
      label: skill.isAttack ? 'Cast on current target' : 'Cast',
      icon: 'play',
      action: () => castSkill(skill.id)
    }
  ];

  if (skill.isImbue) {
    items.push({
      label: Number(skillsConfig?.imbueSkillId) === Number(skill.id) ? 'Clear imbue' : 'Set as imbue',
      icon: 'sparkles',
      action: () => setImbueSkill(skill.id)
    });
  }

  items.push({
    label: 'Info',
    icon: 'info',
    action: () => showSkillInfo(skill.id)
  });

  contextMenu.show(event.clientX, event.clientY, items);
  refreshIcons();
}

function openSelectedSkillMenu(event, skillId, kind, monsterTypeIndex) {
  event.preventDefault();
  contextMenu.show(event.clientX, event.clientY, [
    {
      label: 'Move up',
      icon: 'chevron-up',
      action: () => moveConfiguredSkill(skillId, kind, monsterTypeIndex, -1)
    },
    {
      label: 'Move down',
      icon: 'chevron-down',
      action: () => moveConfiguredSkill(skillId, kind, monsterTypeIndex, 1)
    },
    { separator: true },
    {
      label: 'Remove',
      icon: 'trash-2',
      danger: true,
      action: () => removeConfiguredSkill(skillId, kind, monsterTypeIndex)
    },
    { separator: true },
    {
      label: 'Info',
      icon: 'info',
      action: () => showSkillInfo(skillId)
    }
  ]);
  refreshIcons();
}

function bindOptionInput(input, key) {
  input.addEventListener('change', () => {
    if (!skillsConfig) return;
    skillsConfig[key] = input.checked;
    renderSkills();
    queueSave();
  });
}

export function initSkills() {
  showAttacksCheckbox.addEventListener('change', () => {
    if (!skillsConfig) return;
    skillsConfig.showAttacks = showAttacksCheckbox.checked;
    renderSkills();
    queueSave();
  });
  showBuffsCheckbox.addEventListener('change', () => {
    if (!skillsConfig) return;
    skillsConfig.showBuffs = showBuffsCheckbox.checked;
    renderSkills();
    queueSave();
  });
  latestOnlyCheckbox.addEventListener('change', () => {
    if (!skillsConfig) return;
    skillsConfig.hideLowerLevelSkills = latestOnlyCheckbox.checked;
    renderSkills();
    queueSave();
  });

  for (const input of optionInputs) {
    bindOptionInput(input, input.dataset.skillsOption);
  }

  for (const input of numberInputs) {
    input.addEventListener('change', () => {
      if (!skillsConfig) return;
      const key = input.dataset.skillsNumber;
      const value = Number(input.value);
      skillsConfig[key] = Number.isFinite(value) ? Math.max(0, Math.trunc(value)) : 0;
      input.value = skillsConfig[key];
      queueSave();
    });
  }

  monsterTypeSelect.addEventListener('change', () => {
    selectedAttackTarget = monsterTypeSelect.value || rarityTargetKey(0);
    renderSkills();
  });
  addMonsterGroupButton?.addEventListener('click', () => {
    if (!skillsConfig) return;
    const group = createMonsterGroup();
    if (!group) return;
    renderSkills();
    queueSave();
  });
  clearAttackButton?.addEventListener('click', clearConfiguredAttackSkills);
  clearBuffButton?.addEventListener('click', clearConfiguredBuffSkills);
}

export async function refreshSkillsIfEmpty() {
  if (!state.selectedProfile) return;
  if (skillsConfig && skillsData?.skills?.length) return;
  await refreshSkills();
}
