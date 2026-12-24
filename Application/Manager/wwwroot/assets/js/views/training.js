import { api, saveProfileConfig } from '../api.js';
import { state } from '../state.js';
import { switchView } from './navigation.js';
import { createTextElement, refreshIcons, setMessage } from '../ui/dom.js';

const trainingSection = document.getElementById('training-section');
const trainingStatus = document.getElementById('training-status');
const trainingCharacter = document.getElementById('training-character');
const trainingReportStatus = document.getElementById('training-report-status');
const trainingStats = document.getElementById('training-stats');

const areaList = document.getElementById('training-area-list');
const areaAddButton = document.getElementById('training-area-add');
const areaDeleteButton = document.getElementById('training-area-delete');
const areaEditor = document.getElementById('training-area-editor');
const areaNameInput = document.getElementById('training-area-name');
const areaRadiusInput = document.getElementById('training-area-radius');
const areaXInput = document.getElementById('training-area-x');
const areaYInput = document.getElementById('training-area-y');

const walkbackSelect = document.getElementById('training-walkback-script');
const reverseScrollOptions = document.getElementById('training-reverse-scroll');
const reverseScrollModeSelect = document.getElementById('training-reverse-mode');
const reverseScrollPoint = document.getElementById('training-reverse-point');
const reverseScrollPointIdInput = document.getElementById('training-reverse-point-id');
const berserkMinInput = document.getElementById('training-berserk-min');
const optionInputs = Array.from(document.querySelectorAll('[data-training-option]'));
const movementInputs = Array.from(document.querySelectorAll('input[name="training-movement"]'));
const pickupInputs = Array.from(document.querySelectorAll('[data-training-pickup]'));
const trainingAutoSort = document.getElementById('training-auto-sort');

const avoidMonstersContainer = document.getElementById('training-avoid-monsters');
const preferMonstersContainer = document.getElementById('training-prefer-monsters');
const berserkMonstersContainer = document.getElementById('training-berserk-monsters');

const rarityOptions = [
  ['General', 'General'],
  ['Champion', 'Champion'],
  ['Unique', 'Unique'],
  ['Giant', 'Giant'],
  ['Titan', 'Titan'],
  ['Elite', 'Elite'],
  ['EliteStrong', 'Elite Strong'],
  ['Unique2', 'Unique II'],
  ['GeneralParty', 'General (Party)'],
  ['ChampionParty', 'Champion (Party)'],
  ['UniqueParty', 'Unique (Party)'],
  ['GiantParty', 'Giant (Party)'],
  ['TitanParty', 'Titan (Party)'],
  ['EliteParty', 'Elite (Party)'],
  ['Unique2Party', 'Unique II (Party)'],
  ['Event', 'Event']
];

let draft = null;
let inventoryConfig = null;
let draftProfile = '';
let draftDirty = false;
let draftPlanSignature = '';
let selectedAreaIndex = -1;
let saveTimer = null;
let editVersion = 0;
let savedVersion = 0;
let saveQueue = Promise.resolve();

function numberValue(input, fallback = 0) {
  if (input.value === '') return fallback;
  const value = Number(input.value);
  return Number.isFinite(value) ? value : fallback;
}

function createDraft(plan) {
  const options = plan.options || {};
  const avoidance = plan.avoidance || {};
  return {
    areas: (plan.areas || []).map((area) => ({
      name: area.name || '',
      radius: Number.isFinite(area.radius) ? area.radius : 50,
      region: Number.isFinite(area.region) ? area.region : 0,
      x: Number.isFinite(area.x) ? area.x : 0,
      y: Number.isFinite(area.y) ? area.y : 0,
      z: Number.isFinite(area.z) ? area.z : 0,
      isActive: Boolean(area.isActive)
    })),
    options: {
      attackWeakerFirst: Boolean(options.attackWeakerFirst),
      dontFollowMobs: Boolean(options.dontFollowMobs),
      ignoreDimensionPillar: Boolean(options.ignoreDimensionPillar),
      respectCooldowns: Boolean(options.respectCooldowns),
      walkAround: options.walkAround !== false,
      returnToCenter: Boolean(options.returnToCenter),
      castBuffs: options.castBuffs !== false,
      useMount: options.useMount !== false,
      useReverseScroll: Boolean(options.useReverseScroll),
      reverseScrollMode: [2, 3, 7].includes(Number(options.reverseScrollMode)) ? Number(options.reverseScrollMode) : 3,
      reverseScrollTeleportId: Number.isFinite(Number(options.reverseScrollTeleportId)) ? Math.max(0, Math.trunc(Number(options.reverseScrollTeleportId))) : 0,
      walkbackFile: options.walkbackFile || '',
      berserkWhenFull: Boolean(options.berserkWhenFull),
      berserkOnMonsterRarity: Boolean(options.berserkOnMonsterRarity),
      berserkOnMonsterAmount: Boolean(options.berserkOnMonsterAmount),
      minBerserkMonsterAmount: Number.isFinite(options.minBerserkMonsterAmount) ? options.minBerserkMonsterAmount : 5,
      berserkAvoidance: Boolean(options.berserkAvoidance)
    },
    avoidance: {
      avoidMonsters: [...(avoidance.avoidMonsters || [])],
      preferMonsters: [...(avoidance.preferMonsters || [])],
      berserkMonsters: [...(avoidance.berserkMonsters || [])]
    },
    pickup: normalizePickup(plan.pickup),
    availableScripts: [...(plan.availableScripts || [])]
  };
}

function normalizePickup(raw) {
  const source = raw || {};
  return {
    pickupGold: source.pickupGold !== false,
    pickupRareItems: source.pickupRareItems !== false,
    pickupBlueItems: source.pickupBlueItems !== false,
    pickupQuestItems: source.pickupQuestItems !== false,
    pickupAnyEquips: source.pickupAnyEquips !== false,
    pickupEverything: Boolean(source.pickupEverything),
    pickupWhileBotting: Boolean(source.pickupWhileBotting),
    pickupWhileAttacking: Boolean(source.pickupWhileAttacking),
    pickupInBerzerk: Boolean(source.pickupInBerzerk),
    justPickMyItems: Boolean(source.justPickMyItems),
    useAbilityPet: source.useAbilityPet !== false
  };
}

function getSelectedArea() {
  if (!draft || selectedAreaIndex < 0 || selectedAreaIndex >= draft.areas.length) return null;
  return draft.areas[selectedAreaIndex];
}

function markDirty() {
  editVersion++;
  draftDirty = true;
  updateHeader();
  scheduleTrainingSave();
}

function scheduleTrainingSave(delay = 350) {
  const profile = state.selectedProfile;
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => {
    saveTimer = null;
    if (profile === state.selectedProfile) void saveTraining();
  }, delay);
}

function updateHeader() {
  const training = state.training;
  if (!training) return;
  const plan = training.plan || {};
  const sessionText = training.sessionRunning ? 'Worker running' : 'No running worker';
  const dirtyText = draftDirty ? ' · Saving...' : '';
  trainingStatus.textContent = `${training.profile} · ${plan.character || 'No selected character'} · ${sessionText}${dirtyText}`;
}

function updateEditorAvailability() {
  const training = state.training;
  const plan = training?.plan || {};
  const disabled = !plan.character;
  for (const control of [
    areaAddButton,
    areaDeleteButton,
    areaNameInput,
    areaRadiusInput,
    areaXInput,
    areaYInput,
    walkbackSelect,
    berserkMinInput,
    ...optionInputs,
    ...movementInputs,
    ...pickupInputs,
    ...document.querySelectorAll('.rarity-list input')
  ]) {
    control.disabled = disabled;
  }
  applyReverseScrollOptionsState();
}

function applyReverseScrollOptionsState() {
  const disabled = !state.training?.plan?.character;
  const useReverse = Boolean(draft?.options?.useReverseScroll);
  if (reverseScrollOptions) reverseScrollOptions.hidden = !useReverse;
  if (reverseScrollModeSelect) reverseScrollModeSelect.disabled = disabled || !useReverse;
  const isSpecifiedPoint = useReverse && Number(draft?.options?.reverseScrollMode) === 7;
  if (reverseScrollPoint) reverseScrollPoint.hidden = !isSpecifiedPoint;
  if (reverseScrollPointIdInput) reverseScrollPointIdInput.disabled = disabled || !isSpecifiedPoint;
}

function renderAreaList() {
  areaList.replaceChildren();
  if (!draft || draft.areas.length === 0) {
    areaList.append(createTextElement('p', 'muted', 'No training areas configured.'));
    areaDeleteButton.disabled = true;
    return;
  }

  const disabled = !state.training?.plan?.character;
  draft.areas.forEach((area, index) => {
    const item = document.createElement('div');
    item.className = `training-area-item${index === selectedAreaIndex ? ' selected' : ''}`;

    const selectButton = document.createElement('button');
    selectButton.type = 'button';
    selectButton.className = 'training-area-item-select';
    selectButton.append(createTextElement('span', '', area.name || 'Unnamed area'));
    selectButton.addEventListener('click', () => {
      selectedAreaIndex = index;
      renderEditor();
    });
    item.append(selectButton);

    if (index === selectedAreaIndex) {
      const subbuttons = document.createElement('div');
      subbuttons.className = 'training-area-subbuttons';

      const activeButton = document.createElement('button');
      activeButton.type = 'button';
      activeButton.className = `training-area-subbutton${area.isActive ? ' active' : ''}`;
      activeButton.disabled = disabled;
      activeButton.setAttribute('aria-pressed', String(Boolean(area.isActive)));
      activeButton.append(createTextElement('span', '', 'Active training area'));
      activeButton.addEventListener('click', () => {
        if (!draft) return;
        area.isActive = !area.isActive;
        if (area.isActive) {
          for (const other of draft.areas) {
            if (other !== area) other.isActive = false;
          }
        }
        markDirty();
        renderAreaList();
        renderAreaEditor();
        void saveTraining();
      });

      const positionButton = document.createElement('button');
      positionButton.type = 'button';
      positionButton.className = 'training-area-subbutton';
      positionButton.disabled = disabled;
      const crosshair = document.createElement('i');
      crosshair.setAttribute('data-lucide', 'crosshair');
      crosshair.setAttribute('aria-hidden', 'true');
      positionButton.append(crosshair, createTextElement('span', '', 'Use current position'));
      positionButton.addEventListener('click', () => void useCurrentPositionForArea(area));

      subbuttons.append(activeButton, positionButton);
      item.append(subbuttons);
    }

    areaList.append(item);
  });
  areaDeleteButton.disabled = selectedAreaIndex < 0;
  refreshIcons();
}

function renderAreaEditor() {
  const area = getSelectedArea();
  if (!area) {
    areaEditor.hidden = true;
    return;
  }

  areaEditor.hidden = false;
  areaNameInput.value = area.name || '';
  areaRadiusInput.value = area.radius;
  areaXInput.value = area.x;
  areaYInput.value = area.y;
}

function renderOptions() {
  if (!draft) return;
  for (const input of optionInputs) {
    const key = input.dataset.trainingOption;
    input.checked = Boolean(draft.options[key]);
  }
  const movement = draft.options.returnToCenter ? 'returnToCenter' : 'walkAround';
  for (const input of movementInputs) input.checked = input.value === movement;
  for (const input of pickupInputs) {
    input.checked = Boolean(draft.pickup[input.dataset.trainingPickup]);
  }
  berserkMinInput.value = draft.options.minBerserkMonsterAmount;
  if (reverseScrollModeSelect) reverseScrollModeSelect.value = String(draft.options.reverseScrollMode || 3);
  if (reverseScrollPointIdInput) reverseScrollPointIdInput.value = String(draft.options.reverseScrollTeleportId ?? 0);
  applyReverseScrollOptionsState();

  walkbackSelect.replaceChildren();
  const none = document.createElement('option');
  none.value = '';
  none.textContent = 'None (use dynamic path if needed)';
  walkbackSelect.append(none);
  const seen = new Set();
  for (const script of draft.availableScripts) {
    if (!script.path || seen.has(script.path)) continue;
    seen.add(script.path);
    const option = document.createElement('option');
    option.value = script.path;
    option.textContent = script.name || script.path;
    walkbackSelect.append(option);
  }
  if (draft.options.walkbackFile && !seen.has(draft.options.walkbackFile)) {
    const option = document.createElement('option');
    option.value = draft.options.walkbackFile;
    option.textContent = draft.options.walkbackFile;
    walkbackSelect.append(option);
  }
  walkbackSelect.value = draft.options.walkbackFile || '';
}

function renderAvoidanceGroup(container, key) {
  container.replaceChildren();
  if (!draft) return;
  const selected = new Set(draft.avoidance[key].map((value) => value.toLowerCase()));
  for (const [value, label] of rarityOptions) {
    const row = document.createElement('label');
    row.className = 'check-row';
    const input = document.createElement('input');
    input.type = 'checkbox';
    input.checked = selected.has(value.toLowerCase());
    input.addEventListener('change', () => {
      if (!draft) return;
      const values = draft.avoidance[key];
      const index = values.findIndex((item) => item.toLowerCase() === value.toLowerCase());
      if (input.checked && index < 0) values.push(value);
      else if (!input.checked && index >= 0) values.splice(index, 1);
      markDirty();
      void saveTraining();
    });
    row.append(input, createTextElement('span', '', label));
    container.append(row);
  }
}

function renderAvoidance() {
  renderAvoidanceGroup(avoidMonstersContainer, 'avoidMonsters');
  renderAvoidanceGroup(preferMonstersContainer, 'preferMonsters');
  renderAvoidanceGroup(berserkMonstersContainer, 'berserkMonsters');
}

function renderEditor() {
  if (!draft) return;
  if (selectedAreaIndex < 0 || selectedAreaIndex >= draft.areas.length) {
    selectedAreaIndex = draft.areas.findIndex((area) => area.isActive);
    if (selectedAreaIndex < 0) selectedAreaIndex = draft.areas.length ? 0 : -1;
  }
  renderAreaList();
  renderAreaEditor();
  renderOptions();
  renderAvoidance();
  updateEditorAvailability();
}

function updateSelectedAreaFromInputs() {
  const area = getSelectedArea();
  if (!area) return;
  area.name = areaNameInput.value;
  area.radius = numberValue(areaRadiusInput, 50);
  area.x = numberValue(areaXInput, 0);
  area.y = numberValue(areaYInput, 0);
  markDirty();
  renderAreaList();
}

function planSignature(plan) {
  return JSON.stringify(plan || {});
}

function hydrateDraft(plan) {
  clearTimeout(saveTimer);
  saveTimer = null;
  draft = createDraft(plan);
  draftProfile = state.selectedProfile;
  draftPlanSignature = planSignature(plan);
  draftDirty = false;
  editVersion++;
  savedVersion = editVersion;
  selectedAreaIndex = draft.areas.findIndex((area) => area.isActive);
  if (selectedAreaIndex < 0 && draft.areas.length > 0) selectedAreaIndex = 0;
}

function applyTrainingPlanChanged(plan, profile) {
  if (!plan || !profile) return;
  if (profile.toLowerCase() !== (state.selectedProfile || '').toLowerCase()) return;
  if (state.training && (state.training.profile || '').toLowerCase() === profile.toLowerCase()) {
    state.training.plan = plan;
  }
  if (!draft || draftProfile.toLowerCase() !== profile.toLowerCase()) return;

  if (!draftDirty) {
    hydrateDraft(plan);
    renderTraining();
    return;
  }

  if (plan.options) {
    draft.options.useReverseScroll = Boolean(plan.options.useReverseScroll);
    const reverseMode = Number(plan.options.reverseScrollMode);
    if ([2, 3, 7].includes(reverseMode)) draft.options.reverseScrollMode = reverseMode;
    const teleportId = Number(plan.options.reverseScrollTeleportId);
    if (Number.isFinite(teleportId)) draft.options.reverseScrollTeleportId = Math.max(0, Math.trunc(teleportId));
    if (state.activeView === 'training') renderOptions();
  }

  // Preserve unsaved local edits but keep the selected/active area in sync with the map.
  const serverActive = (plan.areas || []).find((area) => area.isActive);
  if (!serverActive) return;
  const draftActive = draft.areas.find((area) => area.isActive);
  if (!draftActive) {
    hydrateDraft(plan);
    renderTraining();
    return;
  }
  draftActive.name = serverActive.name || draftActive.name;
  draftActive.region = Number(serverActive.region) || 0;
  draftActive.x = Number(serverActive.x) || 0;
  draftActive.y = Number(serverActive.y) || 0;
  draftActive.z = Number(serverActive.z) || 0;
  selectedAreaIndex = draft.areas.indexOf(draftActive);
  renderEditor();
}

const statisticIcons = {
  EXPPerHour: 'trending-up',
  EXPGained: 'trending-up',
  SPPerHour: 'zap',
  SPGained: 'zap',
  GoldPerHour: 'coins',
  GoldGained: 'coins',
  ItemsPerHour: 'package',
  ItemsPicked: 'package',
  KillsPerHour: 'swords',
  Kills: 'swords',
  LevelUps: 'arrow-up-circle',
  Deaths: 'skull',
  BottingTime: 'clock'
};

function createStatisticsEmpty(icon, text) {
  const empty = document.createElement('div');
  empty.className = 'statistics-empty';
  const iconElement = document.createElement('i');
  iconElement.setAttribute('data-lucide', icon);
  iconElement.setAttribute('aria-hidden', 'true');
  empty.append(iconElement, createTextElement('span', '', text));
  return empty;
}

function renderReport(training, plan) {
  const report = training.report;
  trainingStats.replaceChildren();
  if (!training.sessionRunning) {
    trainingReportStatus.textContent = 'Start a worker to collect live statistics.';
    trainingStats.append(createStatisticsEmpty('plug', 'No live worker connected.'));
    refreshIcons();
    return;
  }
  if (!report) {
    trainingReportStatus.textContent = training.reportError || 'No report available.';
    trainingStats.append(createStatisticsEmpty('triangle-alert', training.reportError || 'No statistics report is available.'));
    refreshIcons();
    return;
  }

  const captured = report.capturedAt ? new Date(report.capturedAt) : null;
  const capturedText = captured && !Number.isNaN(captured.getTime()) ? captured.toLocaleTimeString() : 'unknown';
  const character = report.character || plan.character || 'No character';
  trainingReportStatus.textContent = `${report.botRunning ? 'Bot running' : 'Bot stopped'} · ${character}${report.level ? ` · Lv. ${report.level}` : ''} · Updated ${capturedText}`;

  const values = Array.isArray(report.values) ? report.values : [];
  if (!values.length) {
    trainingStats.append(createStatisticsEmpty('sliders-horizontal', 'No statistics enabled. Turn on categories in Displayed statistics.'));
    refreshIcons();
    return;
  }

  const groupOrder = ['Player', 'Loot', 'Enemy', 'Bot'];
  const groups = new Map();
  for (const value of values) {
    const group = value.group || 'Other';
    if (!groups.has(group)) groups.set(group, []);
    groups.get(group).push(value);
  }
  const orderedGroups = [...groupOrder.filter((group) => groups.has(group)), ...Array.from(groups.keys()).filter((group) => !groupOrder.includes(group))];

  for (const group of orderedGroups) {
    const groupValues = groups.get(group);
    const block = document.createElement('section');
    block.className = 'statistics-group-block';
    const head = document.createElement('div');
    head.className = 'statistics-group-head';
    head.append(createTextElement('span', '', group), createTextElement('span', 'statistics-group-count', String(groupValues.length)));
    block.append(head);

    const grid = document.createElement('div');
    grid.className = 'statistics-card-grid';
    for (const value of groupValues) {
      const card = document.createElement('div');
      card.className = 'statistics-card';
      card.title = `${value.group || ''} · ${value.updateType || ''}`;
      const icon = document.createElement('span');
      icon.className = 'statistics-card-icon';
      const iconElement = document.createElement('i');
      iconElement.setAttribute('data-lucide', statisticIcons[value.name] || 'activity');
      iconElement.setAttribute('aria-hidden', 'true');
      icon.append(iconElement);

      const body = document.createElement('div');
      body.className = 'statistics-card-body';
      body.append(createTextElement('span', 'statistics-card-label', value.label || value.name || 'Statistic'));
      body.append(createTextElement('strong', 'statistics-card-value', value.value || '0'));
      card.append(icon, body);
      if (value.updateType) card.append(createTextElement('span', 'statistics-card-mode', value.updateType === 'Live' ? 'Live' : 'Run'));
      grid.append(card);
    }
    block.append(grid);
    trainingStats.append(block);
  }
  refreshIcons();
}

export function renderTraining() {
  if (!state.selectedProfile) {
    trainingSection.hidden = true;
    trainingReportStatus.textContent = 'Select a profile to view the training report.';
    trainingStats.replaceChildren();
    draft = null;
    inventoryConfig = null;
    draftProfile = '';
    draftDirty = false;
    return;
  }

  trainingSection.hidden = false;
  const training = state.training;
  if (!training || (training.profile || '').toLowerCase() !== state.selectedProfile.toLowerCase()) {
    trainingStatus.textContent = state.trainingMessage || 'Loading training data...';
    trainingCharacter.textContent = '';
    areaList.replaceChildren();
    areaEditor.hidden = true;
    walkbackSelect.replaceChildren();
    trainingReportStatus.textContent = state.trainingMessage || '';
    trainingStats.replaceChildren();
    return;
  }

  const plan = training.plan || {};
  updateHeader();
  trainingCharacter.textContent = plan.hasConfig ? `${plan.character} · ${plan.configFile}` : plan.character ? `No character config found for ${plan.character}.` : 'No selected character found for this profile.';

  const currentPlanSignature = planSignature(plan);
  if (
    !draft
    || draftProfile.toLowerCase() !== state.selectedProfile.toLowerCase()
    || (!draftDirty && draftPlanSignature && draftPlanSignature !== currentPlanSignature)
  ) {
    hydrateDraft(plan);
    renderEditor();
  } else {
    updateEditorAvailability();
  }
  if (trainingAutoSort) {
    trainingAutoSort.checked = inventoryConfig ? Boolean(inventoryConfig.autoSort) : true;
    trainingAutoSort.disabled = !plan.hasConfig || !inventoryConfig;
  }
  renderReport(training, plan);
}

export async function refreshTraining() {
  const profile = state.selectedProfile;
  if (!profile) {
    state.training = null;
    state.trainingMessage = '';
    renderTraining();
    return;
  }

  try {
    const [data, inventoryData] = await Promise.all([api(`/v1/profiles/${encodeURIComponent(profile)}/training`), api(`/v1/profiles/${encodeURIComponent(profile)}/inventory`).catch(() => null)]);
    if (profile !== state.selectedProfile) return;
    state.training = data;
    inventoryConfig = inventoryData?.config || null;
    state.trainingMessage = '';
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    state.training = null;
    state.trainingMessage = error.message;
  }
  renderTraining();
}

async function saveTraining() {
  clearTimeout(saveTimer);
  saveTimer = null;
  const profile = state.selectedProfile;
  if (!profile || !draft || !state.training?.plan?.hasConfig) return false;

  const version = editVersion;
  const request = {
    areas: draft.areas.map((area) => ({
      name: area.name,
      radius: Math.trunc(Number(area.radius) || 50),
      region: Math.trunc(Number(area.region) || 0),
      x: Number(area.x) || 0,
      y: Number(area.y) || 0,
      z: Number(area.z) || 0,
      isActive: Boolean(area.isActive)
    })),
    options: { ...draft.options, minBerserkMonsterAmount: Math.trunc(Number(draft.options.minBerserkMonsterAmount) || 0) },
    avoidance: {
      avoidMonsters: [...draft.avoidance.avoidMonsters],
      preferMonsters: [...draft.avoidance.preferMonsters],
      berserkMonsters: [...draft.avoidance.berserkMonsters]
    },
    pickup: { ...draft.pickup }
  };

  const task = saveQueue.then(async () => {
    if (profile !== state.selectedProfile) return false;
    try {
      const plan = await saveProfileConfig(profile, 'training', request);
      if (profile !== state.selectedProfile) return false;
      if (state.training?.profile?.toLowerCase() === profile.toLowerCase()) {
        state.training.plan = plan;
        state.training.profile = profile;
      } else {
        state.training = { profile, plan, sessionRunning: false };
      }
      draftPlanSignature = planSignature(plan);
      state.trainingMessage = '';
      if (version >= savedVersion) {
        savedVersion = version;
        if (version === editVersion) {
          draftDirty = false;
          updateHeader();
        }
      }
      return true;
    } catch (error) {
      if (profile === state.selectedProfile) {
        setMessage(error.message);
        updateEditorAvailability();
      }
      return false;
    }
  });
  saveQueue = task.catch(() => false);
  return task;
}

function initAreaEditing() {
  areaAddButton.addEventListener('click', () => {
    if (!draft) return;
    const hasActive = draft.areas.some((area) => area.isActive);
    draft.areas.push({
      name: `Training Area ${draft.areas.length + 1}`,
      radius: 50,
      region: 0,
      x: 0,
      y: 0,
      z: 0,
      isActive: !hasActive
    });
    selectedAreaIndex = draft.areas.length - 1;
    markDirty();
    renderEditor();
  });

  areaDeleteButton.addEventListener('click', () => {
    if (!draft || selectedAreaIndex < 0 || selectedAreaIndex >= draft.areas.length) return;
    draft.areas.splice(selectedAreaIndex, 1);
    if (selectedAreaIndex >= draft.areas.length) selectedAreaIndex = draft.areas.length - 1;
    if (selectedAreaIndex < 0) selectedAreaIndex = draft.areas.findIndex((area) => area.isActive);
    markDirty();
    renderEditor();
  });

  for (const input of [areaNameInput, areaRadiusInput, areaXInput, areaYInput]) {
    input.addEventListener('input', updateSelectedAreaFromInputs);
  }
}

async function useCurrentPositionForArea(area) {
  const profile = state.selectedProfile;
  if (!profile || !draft || !area) return;
  try {
    const position = await api(`/v1/profiles/${encodeURIComponent(profile)}/training/position`);
    if (profile !== state.selectedProfile || !draft) return;

    area.region = Number(position.region) || 0;
    area.x = Number(position.x) || 0;
    area.y = Number(position.y) || 0;
    area.z = Number(position.z) || 0;
    markDirty();
    renderAreaList();
    renderAreaEditor();
    await saveTraining();
  } catch (error) {
    setMessage(error.message);
  }
}

function initOptionEditing() {
  for (const input of optionInputs) {
    input.addEventListener('change', () => {
      if (!draft) return;
      draft.options[input.dataset.trainingOption] = input.checked;
      if (input.dataset.trainingOption === 'useReverseScroll') applyReverseScrollOptionsState();
      markDirty();
      void saveTraining();
    });
  }

  for (const input of movementInputs) {
    input.addEventListener('change', () => {
      if (!draft || !input.checked) return;
      draft.options.walkAround = input.value === 'walkAround';
      draft.options.returnToCenter = input.value === 'returnToCenter';
      markDirty();
      void saveTraining();
    });
  }

  for (const input of pickupInputs) {
    input.addEventListener('change', () => {
      if (!draft) return;
      draft.pickup[input.dataset.trainingPickup] = input.checked;
      markDirty();
      void saveTraining();
    });
  }

  trainingAutoSort?.addEventListener('change', () => {
    const profile = state.selectedProfile;
    if (!profile || !inventoryConfig) return;
    const nextConfig = {
      ...inventoryConfig,
      autoSort: trainingAutoSort.checked
    };
    inventoryConfig = nextConfig;
    saveProfileConfig(profile, 'inventory', nextConfig).catch((error) => {
      setMessage(error.message);
    });
  });

  walkbackSelect.addEventListener('change', () => {
    if (!draft) return;
    draft.options.walkbackFile = walkbackSelect.value;
    markDirty();
  });

  berserkMinInput.addEventListener('input', () => {
    if (!draft) return;
    draft.options.minBerserkMonsterAmount = numberValue(berserkMinInput, 5);
    markDirty();
  });

  reverseScrollModeSelect?.addEventListener('change', async () => {
    if (!draft) return;
    const value = Number(reverseScrollModeSelect.value);
    draft.options.reverseScrollMode = [2, 3, 7].includes(value) ? value : 3;
    applyReverseScrollOptionsState();
    markDirty();
    await saveTraining();
    if (draft?.options?.reverseScrollMode !== 7 || !state.selectedProfile) return;
    switchView('map');
    window.dispatchEvent(
      new CustomEvent('reverse-scroll-point-selection', {
        detail: {
          profile: state.selectedProfile,
          teleportId: draft.options.reverseScrollTeleportId
        }
      })
    );
  });

  reverseScrollPointIdInput?.addEventListener('change', () => {
    if (!draft) return;
    const value = numberValue(reverseScrollPointIdInput, 0);
    draft.options.reverseScrollTeleportId = Math.max(0, Math.trunc(value));
    reverseScrollPointIdInput.value = String(draft.options.reverseScrollTeleportId);
    markDirty();
    void saveTraining();
  });
}

export function initTraining() {
  window.addEventListener('training-plan-changed', (event) => {
    const detail = event?.detail || {};
    applyTrainingPlanChanged(detail.plan, detail.profile);
  });
  initAreaEditing();
  initOptionEditing();
}
