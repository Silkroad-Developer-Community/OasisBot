import { api, getProfileSyncTargets, saveProfileConfig } from '../api.js';
import { state, findSessionForProfile } from '../state.js';
import { createTextElement, refreshIcons, setMessage, setViewStatus } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';
import { createIconSelect } from '../ui/icon-select.js';
import { createInitials } from '../ui/format.js';
import { showSkillInfo } from '../ui/skill-info.js';
import { attachSkillTooltip } from '../ui/skill-tooltip.js';

const levelingSection = document.getElementById('leveling-section');
const calculationsStatus = document.getElementById('leveling-calculations-status');
const calcDropdown = document.querySelector('.leveling-calc-dropdown');
const calcDropdownToggle = document.getElementById('leveling-calc-toggle');
const calcDropdownBody = document.getElementById('leveling-calc-body');
const masteryList = document.getElementById('leveling-mastery-list');
const calcLevel = document.getElementById('leveling-calc-level');
const calcStatPoints = document.getElementById('leveling-calc-stat-points');
const calcStrength = document.getElementById('leveling-calc-strength');
const calcIntelligence = document.getElementById('leveling-calc-intelligence');
const calcBalance = document.getElementById('leveling-calc-balance');
const calcTarget = document.getElementById('leveling-calc-target');
const calcProjected = document.getElementById('leveling-calc-projected');
const calcMaxBalance = document.getElementById('leveling-calc-max-balance');
const treeMasterySelectHost = document.getElementById('leveling-tree-mastery');
const treeMeta = document.getElementById('leveling-tree-meta');
const treeRaiseButton = document.getElementById('leveling-tree-raise');
const treeRaiseLabel = document.getElementById('leveling-tree-raise-label');
const treeStatus = document.getElementById('leveling-tree-status');
const treeGrid = document.getElementById('leveling-tree-grid');
const optionInputs = Array.from(document.querySelectorAll('[data-leveling-option]'));
const numberInputs = Array.from(document.querySelectorAll('[data-leveling-number]'));
const strengthPercentSlider = document.querySelector('[data-leveling-slider="strengthPercent"]');
const strengthPercentInput = document.querySelector('[data-leveling-number="strengthPercent"]');
const intelligencePercentInput = document.querySelector('[data-leveling-number="intelligencePercent"]');

const contextMenu = createContextMenu();

let levelingConfig = null;
let levelingState = null;
let levelingTree = null;
let levelingTreeProfile = '';
let levelingSkillsData = null;
let stateError = '';
let configProfile = '';
let knownMasteries = [];
let sessionRunning = false;
let selectedTreeMasteryId = '';
let treeMasteryUserSelected = false;

function getMasteryKey(mastery) {
  return `${Number(mastery?.id) || 0}:${Number(mastery?.page) || 0}`;
}
let saveQueue = Promise.resolve();

const treeMasterySelect = createIconSelect(treeMasterySelectHost, {
  onChange: (value) => {
    selectedTreeMasteryId = String(value || '');
    treeMasteryUserSelected = true;
    renderSkillTree();
  }
});

function normalizePercentValue(value) {
  const number = Number(value);
  if (!Number.isFinite(number)) return 0;
  return Math.round(Math.min(100, Math.max(0, number)) * 10000) / 10000;
}

function syncStrengthPercentControls() {
  if (!levelingConfig) return;
  const strength = normalizePercentValue(levelingConfig.strengthPercent);
  const intelligence = normalizePercentValue(100 - strength);
  levelingConfig.strengthPercent = strength;
  levelingConfig.intelligencePercent = intelligence;
  if (strengthPercentSlider) strengthPercentSlider.value = String(intelligence);
  if (strengthPercentInput) strengthPercentInput.value = String(strength);
  if (intelligencePercentInput) intelligencePercentInput.value = String(intelligence);
}

const numberDefaults = {
  masteryGap: 0,
  masteryLimitMultiplier: 2,
  masteryLimitExtra: 0
};

function normalizeConfig(raw) {
  const source = raw || {};
  const config = { ...source };
  for (const input of optionInputs) {
    const key = input.dataset.levelingOption;
    config[key] = Boolean(config[key]);
  }
  for (const input of numberInputs) {
    const key = input.dataset.levelingNumber;
    if (key === 'strengthPercent' || key === 'intelligencePercent') continue;
    const rawValue = config[key];
    const value = rawValue === undefined || rawValue === null ? NaN : Number(rawValue);
    config[key] = Number.isFinite(value) ? Math.max(0, Math.trunc(value)) : (numberDefaults[key] ?? 0);
  }
  config.strengthPercent = normalizePercentValue(config.strengthPercent ?? 100);
  config.intelligencePercent = normalizePercentValue(100 - config.strengthPercent);
  config.selectedMasteryIds = [...new Set(Array.from(config.selectedMasteryIds || [], Number).filter((value) => Number.isFinite(value) && value > 0))];
  return config;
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

function readSelectedMasteryIds() {
  return Array.from(masteryList.querySelectorAll('input[type="checkbox"]:checked'), (input) => Number(input.value)).filter((value) => Number.isFinite(value) && value > 0);
}

let loadedCharacterRace = '';

function getCurrentCharacterRace() {
  const profile = state.selectedProfile || '';
  const profileState = state.profileState;
  if (profileState && (!profileState.profile || profileState.profile.toLowerCase() === profile.toLowerCase())) {
    const resolved = String(profileState.characterRace || '').trim();
    if (resolved) return resolved;
  }
  return loadedCharacterRace;
}

function isMasteryVisibleForCurrentRace(mastery) {
  const required = String(mastery?.requiredRace || '')
    .trim()
    .toLowerCase();
  if (!required || required === 'any' || required === 'all') return true;
  const race = getCurrentCharacterRace().toLowerCase();
  if (!race) return true;
  return required === race;
}

function getVisibleTreeMasteries() {
  return (levelingTree?.masteries || []).filter(isMasteryVisibleForCurrentRace);
}

function getDefaultTreeMastery(visibleMasteries) {
  if (!visibleMasteries.length) return null;
  const learnedLevels = new Map((levelingSkillsData?.masteries || []).map((mastery) => [Number(mastery.id), Number(mastery.level) || 0]));
  const learned = visibleMasteries
    .map((mastery) => ({ mastery, level: learnedLevels.get(Number(mastery.id)) || 0 }))
    .filter((entry) => entry.level > 0)
    .sort((left, right) => right.level - left.level || String(left.mastery.name || '').localeCompare(String(right.mastery.name || '')));
  return learned[0]?.mastery || visibleMasteries[0];
}

function renderMasteryOptions() {
  const selectedIds = new Set(levelingConfig?.selectedMasteryIds || []);
  masteryList.replaceChildren();

  if (!knownMasteries.length) {
    const empty = document.createElement('span');
    empty.className = 'muted';
    empty.textContent = 'No masteries available in reference data.';
    masteryList.append(empty);
    return;
  }

  const shownIds = new Set();
  const addMasteryOption = (mastery) => {
    const id = Number(mastery.id);
    if (!Number.isFinite(id) || id <= 0 || shownIds.has(id)) return;
    shownIds.add(id);

    const label = document.createElement('label');
    label.className = 'check-row leveling-mastery-option';
    const profile = state.selectedProfile;
    const iconWrap = document.createElement('span');
    iconWrap.className = 'leveling-mastery-icon-wrap';
    if (profile && id) {
      const image = document.createElement('img');
      image.className = 'leveling-mastery-icon';
      image.alt = '';
      image.loading = 'lazy';
      image.src = `/v1/profiles/${encodeURIComponent(profile)}/leveling/mastery-icon/${id}`;
      image.addEventListener('error', () => {
        if (image.parentNode) image.replaceWith(createTextElement('span', 'leveling-mastery-icon-fallback', createInitials(mastery.name || `Mastery #${id}`)));
      });
      iconWrap.append(image);
    } else {
      iconWrap.append(createTextElement('span', 'leveling-mastery-icon-fallback', createInitials(mastery.name || `Mastery #${id}`)));
    }
    const checkbox = document.createElement('input');
    checkbox.type = 'checkbox';
    checkbox.value = String(id);
    checkbox.checked = selectedIds.has(id);
    const masteryLabel = mastery.name || `Mastery #${id}`;
    checkbox.addEventListener('change', () => {
      if (!levelingConfig) return;
      if (checkbox.checked && !window.confirm(`Enable ${masteryLabel} in masteries to train?`)) {
        checkbox.checked = false;
        return;
      }
      levelingConfig.selectedMasteryIds = readSelectedMasteryIds();
      queueSave();
    });
    const name = document.createElement('span');
    name.className = 'leveling-mastery-name';
    name.textContent = masteryLabel;
    label.append(iconWrap, checkbox, name);
    if (mastery.level !== undefined && mastery.level !== null) {
      const level = document.createElement('span');
      level.className = 'muted';
      level.textContent = `Lv. ${mastery.level}`;
      label.append(level);
    }
    masteryList.append(label);
  };

  for (const mastery of knownMasteries) addMasteryOption(mastery);
}

function renderCalculations() {
  const targetPercent = Number(levelingConfig?.strengthPercent ?? 0);

  if (!levelingState) {
    for (const element of [calcLevel, calcStatPoints, calcStrength, calcIntelligence, calcBalance, calcTarget, calcProjected, calcMaxBalance]) {
      element.textContent = '-';
    }
    calculationsStatus.textContent = sessionRunning ? stateError || 'Waiting for character state...' : 'Start a worker and log in to view calculations.';
    return;
  }

  calculationsStatus.textContent = levelingState.includeEquipment ? 'Current stats include equipped item bonuses.' : 'Current stats exclude equipped item bonuses.';

  calcLevel.textContent = `${levelingState.character || 'Character'} · ${levelingState.level} / ${levelingState.maxLevel}`;
  calcStatPoints.textContent = String(levelingState.statPoints ?? 0);
  calcStrength.textContent = `${levelingState.strength} (base ${levelingState.baseStrength}, gear +${levelingState.equipmentStrength})`;
  calcIntelligence.textContent = `${levelingState.intelligence} (base ${levelingState.baseIntelligence}, gear +${levelingState.equipmentIntelligence})`;
  calcBalance.textContent = `${levelingState.physicalBalance}% / ${levelingState.magicalBalance}%`;
  calcTarget.textContent = `${levelingState.targetStrength} STR / ${levelingState.targetIntelligence} INT`;
  calcProjected.textContent = `${levelingState.projectedStrength} STR / ${levelingState.projectedIntelligence} INT`;
  calcMaxBalance.textContent = `${levelingState.maxPhysicalBalance}% / ${levelingState.maxMagicalBalance}%`;
}

function getTreeLearnedSkill(cell) {
  const known = levelingSkillsData?.knownSkills || levelingSkillsData?.skills || [];
  return known.find((skill) => Number(skill.groupId) === Number(cell.groupId)) || known.find((skill) => cell.levels?.some((level) => Number(level.id) === Number(skill.id))) || null;
}

function getNextTreeLevel(cell, learned) {
  const levels = [...(cell.levels || [])].sort((left, right) => Number(left.level) - Number(right.level));
  if (!levels.length) return null;
  if (!learned) return levels[0];
  return levels.find((level) => Number(level.level) > Number(learned.level)) || null;
}

function getMasteryLevel(masteryId) {
  const mastery = (levelingSkillsData?.masteries || []).find((item) => Number(item.id) === Number(masteryId));
  return mastery ? Number(mastery.level) || 0 : 0;
}

function getMasteryLevelLimit() {
  return Math.min(Math.max(0, Number(levelingState?.level ?? 0) || 0), 120);
}

function getTotalMasteryLevel() {
  return (levelingSkillsData?.masteries || []).reduce((sum, mastery) => sum + (Number(mastery?.level) || 0), 0);
}

function getTotalMasteryLimit() {
  const level = Math.max(0, Number(levelingState?.level ?? 0) || 0);
  const multiplier = Math.max(0, Number(levelingConfig?.masteryLimitMultiplier ?? 2) || 0);
  const extra = Math.max(0, Number(levelingConfig?.masteryLimitExtra ?? 0) || 0);
  return level * multiplier + extra;
}

function getMasteryAllowance() {
  return Math.max(0, getTotalMasteryLimit() - getTotalMasteryLevel());
}

function getKnownSkillByGroup(groupId, knownByGroup = null) {
  const group = Number(groupId);
  if (knownByGroup && knownByGroup.has(group)) return knownByGroup.get(group);
  const known = levelingSkillsData?.knownSkills || levelingSkillsData?.skills || [];
  let best = null;
  for (const skill of known) {
    if (Number(skill.groupId) !== group) continue;
    if (!best || Number(skill.level) > Number(best.level)) best = skill;
  }
  return best;
}

function hasLiveProgressionState() {
  return Boolean(sessionRunning && levelingSkillsData && levelingState);
}

function evaluateLevel(mastery, nextLevel, learnedLevel, availableSkillPoints, knownByGroup = null) {
  if (!nextLevel) {
    return {
      canLearn: false,
      reason: learnedLevel > 0 ? 'Max level reached' : 'No learnable levels',
      masteryLocked: false
    };
  }

  if (!hasLiveProgressionState()) {
    return {
      canLearn: false,
      reason: sessionRunning ? 'Waiting for character state' : 'Start a worker to learn',
      masteryLocked: false
    };
  }

  const currentMasteryLevel = getMasteryLevel(mastery.id);
  if (Number(nextLevel.reqMasteryLevel || 0) > currentMasteryLevel) {
    return {
      canLearn: false,
      reason: `Requires ${mastery.name || 'mastery'} lv.${nextLevel.reqMasteryLevel} (current ${currentMasteryLevel})`,
      masteryLocked: true
    };
  }

  if (Number(nextLevel.reqMastery2 || 0) > 0) {
    const secondMasteryLevel = getMasteryLevel(nextLevel.reqMastery2);
    if (Number(nextLevel.reqMasteryLevel2 || 0) > secondMasteryLevel) {
      return {
        canLearn: false,
        reason: `Requires mastery ${nextLevel.reqMastery2} lv.${nextLevel.reqMasteryLevel2}`,
        masteryLocked: true
      };
    }
  }

  if (Number(nextLevel.reqStrength || 0) > Number(levelingState.strength ?? 0)) {
    return {
      canLearn: false,
      reason: `Requires ${nextLevel.reqStrength} STR`,
      masteryLocked: false
    };
  }

  if (Number(nextLevel.reqIntellect || 0) > Number(levelingState.intelligence ?? 0)) {
    return {
      canLearn: false,
      reason: `Requires ${nextLevel.reqIntellect} INT`,
      masteryLocked: false
    };
  }

  if (Number(nextLevel.level) !== Number(learnedLevel) + 1) {
    return { canLearn: false, reason: 'Previous skill level missing', masteryLocked: false };
  }

  const prerequisites = [
    [nextLevel.reqSkill1, nextLevel.reqSkillLevel1],
    [nextLevel.reqSkill2, nextLevel.reqSkillLevel2],
    [nextLevel.reqSkill3, nextLevel.reqSkillLevel3]
  ];
  for (const [groupId, requiredLevel] of prerequisites) {
    if (!Number(groupId)) continue;
    const required = Number(requiredLevel) || 0;
    const known = getKnownSkillByGroup(groupId, knownByGroup);
    if (!known || Number(known.level || 0) < required) {
      return {
        canLearn: false,
        reason: `Requires skill group ${groupId}${required ? ` lv.${required}` : ''}`,
        masteryLocked: false,
        missingSkillGroup: Number(groupId),
        missingSkillLevel: required
      };
    }
  }

  if (Number(nextLevel.reqLearnSp || 0) > availableSkillPoints) {
    return {
      canLearn: false,
      reason: `Requires ${nextLevel.reqLearnSp} SP (have ${availableSkillPoints})`,
      masteryLocked: false
    };
  }

  return { canLearn: true, reason: '', masteryLocked: false };
}

function evaluateTreeCell(mastery, cell, learned) {
  const nextLevel = getNextTreeLevel(cell, learned);
  return {
    nextLevel,
    ...evaluateLevel(mastery, nextLevel, learned ? Number(learned.level) : 0, Number(levelingState?.skillPoints ?? 0))
  };
}

function getMaxMasteryAllowedLevel(mastery, cell, learned) {
  const currentMasteryLevel = getMasteryLevel(mastery.id);
  let maxLevel = learned ? Number(learned.level) || 0 : 0;
  const levels = [...(cell.levels || [])].sort((left, right) => Number(left.level) - Number(right.level));

  for (const level of levels) {
    const levelNumber = Number(level.level) || 0;
    if (levelNumber <= maxLevel) continue;
    if (Number(level.reqMasteryLevel || 0) > currentMasteryLevel) break;
    if (Number(level.reqMastery2 || 0) > 0 && Number(level.reqMasteryLevel2 || 0) > getMasteryLevel(level.reqMastery2)) break;
    maxLevel = levelNumber;
  }

  return maxLevel;
}

async function learnSkill(skillId) {
  const profile = state.selectedProfile;
  if (!profile) return;
  const targets = getProfileSyncTargets(profile).filter((target) => target.toLowerCase() === profile.toLowerCase() || findSessionForProfile(target));
  const errors = [];
  for (const target of targets) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(target)}/leveling/skills/learn`, {
        method: 'POST',
        body: JSON.stringify({ skillId })
      });
    } catch (error) {
      errors.push(`${target}: ${error.message}`);
    }
  }
  await refreshLeveling();
  if (errors.length) setMessage(`Learn skill failed for ${errors.join('; ')}`);
}

async function mirrorLearnedSkills(profile, skillIds) {
  const ids = [...new Set((skillIds || []).filter(Boolean))];
  if (!ids.length) return;
  const mirrors = getProfileSyncTargets(profile).filter((target) => target.toLowerCase() !== profile.toLowerCase() && findSessionForProfile(target));
  const errors = [];
  for (const target of mirrors) {
    for (const skillId of ids) {
      try {
        await api(`/v1/profiles/${encodeURIComponent(target)}/leveling/skills/learn`, {
          method: 'POST',
          body: JSON.stringify({ skillId })
        });
      } catch (error) {
        errors.push(`${target}: ${error.message}`);
        break;
      }
    }
  }
  if (errors.length) setMessage(`Synced learning failed for ${errors.join('; ')}`);
}

function getMasteryCells(mastery) {
  return (mastery.rows || []).flatMap((row) => row.cells || []);
}

function hasAvailableSkills(mastery, cells) {
  if (!hasLiveProgressionState()) return false;
  return (cells || []).some((cell) => evaluateTreeCell(mastery, cell, getTreeLearnedSkill(cell)).canLearn);
}

async function learnCellsMax(mastery, cells) {
  const profile = state.selectedProfile;
  if (!profile || !hasLiveProgressionState()) return { learnedCount: 0, stoppedReason: 'Start a worker to learn.' };

  const cellList = (cells || []).filter(Boolean);
  if (!cellList.length) return { learnedCount: 0, stoppedReason: '' };

  let totalLearned = 0;
  let stoppedReason = '';
  let availableSkillPoints = Number(levelingState.skillPoints ?? 0);
  const learnedSkillIds = [];

  const learnedLevels = new Map();
  for (const cell of cellList) {
    learnedLevels.set(cell, Number(getTreeLearnedSkill(cell)?.level || 0));
  }

  const knownByGroup = new Map();
  for (const skill of levelingSkillsData?.knownSkills || levelingSkillsData?.skills || []) {
    const groupId = Number(skill?.groupId);
    if (!groupId) continue;
    const existing = knownByGroup.get(groupId);
    if (!existing || Number(skill.level) > Number(existing.level)) {
      knownByGroup.set(groupId, { ...skill, groupId });
    }
  }

  const getLearnedLevel = (cell) => Number(learnedLevels.get(cell) || 0);

  const learnCell = async (cell) => {
    let learnedLevel = getLearnedLevel(cell);
    const levels = [...(cell.levels || [])].filter((level) => Number(level.level) > learnedLevel).sort((left, right) => Number(left.level) - Number(right.level));
    let learnedAny = false;

    for (const level of levels) {
      const evaluation = evaluateLevel(mastery, level, learnedLevel, availableSkillPoints, knownByGroup);
      if (!evaluation.canLearn) {
        if (evaluation.reason && !stoppedReason) stoppedReason = evaluation.reason;
        break;
      }

      try {
        await api(`/v1/profiles/${encodeURIComponent(profile)}/leveling/skills/learn`, {
          method: 'POST',
          body: JSON.stringify({ skillId: level.id })
        });
      } catch (error) {
        return { learnedAny, error: error.message };
      }

      learnedSkillIds.push(level.id);
      learnedLevel = Number(level.level);
      learnedLevels.set(cell, learnedLevel);
      const groupId = Number(cell.groupId);
      if (groupId) {
        knownByGroup.set(groupId, {
          id: level.id,
          level: learnedLevel,
          groupId
        });
      }
      availableSkillPoints = Math.max(0, availableSkillPoints - Number(level.reqLearnSp || 0));
      totalLearned++;
      learnedAny = true;
    }

    return { learnedAny, error: '' };
  };

  const getNeededUntouchedGroups = () => {
    const needed = new Set();
    for (const cell of cellList) {
      const learnedLevel = getLearnedLevel(cell);
      if (learnedLevel <= 0) continue;
      const nextLevel = [...(cell.levels || [])].filter((level) => Number(level.level) > learnedLevel).sort((left, right) => Number(left.level) - Number(right.level))[0];
      if (!nextLevel) continue;
      const evaluation = evaluateLevel(mastery, nextLevel, learnedLevel, availableSkillPoints, knownByGroup);
      if (!evaluation.canLearn && evaluation.missingSkillGroup) {
        needed.add(Number(evaluation.missingSkillGroup));
      }
    }
    return needed;
  };

  try {
    while (true) {
      // 1) Always max cells that already have at least one learned level first.
      let upgradedProgress = true;
      while (upgradedProgress) {
        upgradedProgress = false;
        for (const cell of cellList) {
          if (getLearnedLevel(cell) <= 0) continue;
          const result = await learnCell(cell);
          if (result.error) return { learnedCount: totalLearned, stoppedReason: result.error };
          if (result.learnedAny) upgradedProgress = true;
        }
      }

      // 2) After invested rows stall, include untouched (0/x) cells too.
      //    Prefer prerequisite cells needed by an invested row so SP is not
      //    wasted before a blocked upgraded row is unlocked.
      const neededGroups = getNeededUntouchedGroups();
      const untouched = cellList
        .filter((cell) => getLearnedLevel(cell) <= 0)
        .sort((left, right) => {
          const leftNeeded = neededGroups.has(Number(left.groupId)) ? 0 : 1;
          const rightNeeded = neededGroups.has(Number(right.groupId)) ? 0 : 1;
          return leftNeeded - rightNeeded;
        });

      let untouchedProgress = false;
      for (const cell of untouched) {
        const result = await learnCell(cell);
        if (result.error) return { learnedCount: totalLearned, stoppedReason: result.error };
        if (result.learnedAny) {
          untouchedProgress = true;
          break; // Go back to upgrading invested cells before more untouched rows.
        }
      }

      if (!untouchedProgress) break;
    }
  } finally {
    await mirrorLearnedSkills(profile, learnedSkillIds);
  }

  return { learnedCount: totalLearned, stoppedReason };
}

async function learnSkillMax(mastery, cell, learned) {
  await learnCellsMax(mastery, [cell]);
  await refreshLeveling();
}

async function learnCellsMaxAction(mastery, cells, scopeLabel) {
  await learnCellsMax(mastery, cells);
  await refreshLeveling();
}

async function raiseMasteryMax(masteryId) {
  const profile = state.selectedProfile;
  if (!profile || !hasLiveProgressionState()) return;

  const maxTarget = Math.min(getMasteryLevelLimit(), getMasteryLevel(masteryId) + getMasteryAllowance());
  let currentLevel = getMasteryLevel(masteryId);
  let raisedLevels = 0;

  while (currentLevel < maxTarget) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/leveling/mastery/raise`, {
        method: 'POST',
        body: JSON.stringify({ masteryId, levels: 1 })
      });
    } catch {
      break;
    }
    currentLevel++;
    raisedLevels++;
  }

  if (raisedLevels > 0) {
    const mirrors = getProfileSyncTargets(profile).filter((target) => target.toLowerCase() !== profile.toLowerCase() && findSessionForProfile(target));
    const errors = [];
    for (const target of mirrors) {
      try {
        await api(`/v1/profiles/${encodeURIComponent(target)}/leveling/mastery/raise`, {
          method: 'POST',
          body: JSON.stringify({ masteryId, levels: raisedLevels })
        });
      } catch (error) {
        errors.push(`${target}: ${error.message}`);
      }
    }
    if (errors.length) setMessage(`Synced mastery raise failed for ${errors.join('; ')}`);
  }

  await refreshLeveling();
}

function openTreeCellMenu(event, mastery, cell, learned, evaluation = null) {
  event.preventDefault();
  evaluation = evaluation || evaluateTreeCell(mastery, cell, learned);
  const items = [];

  if (evaluation.nextLevel) {
    items.push({
      label: evaluation.canLearn ? `Learn ${cell.name} lv.${evaluation.nextLevel.level} (${evaluation.nextLevel.reqLearnSp || 0} SP)` : `Learn lv.${evaluation.nextLevel.level} — ${evaluation.reason}`,
      icon: 'graduation-cap',
      disabled: !evaluation.canLearn,
      action: () => learnSkill(evaluation.nextLevel.id)
    });

    const currentLearnedLevel = learned ? Number(learned.level) || 0 : 0;
    const maxAllowedLevel = getMaxMasteryAllowedLevel(mastery, cell, learned);
    if (maxAllowedLevel > currentLearnedLevel) {
      items.push({
        label: evaluation.canLearn ? `Learn max (to lv.${maxAllowedLevel})` : `Learn max — ${evaluation.reason}`,
        icon: 'arrow-up',
        disabled: !evaluation.canLearn,
        action: () => learnSkillMax(mastery, cell, learned)
      });
    }
  } else {
    items.push({
      label: evaluation.reason,
      icon: 'check',
      disabled: true
    });
  }

  const infoSkillId = learned?.id || evaluation.nextLevel?.id || cell.iconSkillId || (cell.levels && cell.levels[0]?.id) || 0;
  if (infoSkillId) {
    items.push({ separator: true });
    items.push({
      label: 'Info',
      icon: 'info',
      action: () => showSkillInfo(infoSkillId)
    });
  }

  contextMenu.show(event.clientX, event.clientY, items);
  refreshIcons();
}

function formatRowIconName(iconFile) {
  const fileName = String(iconFile || '')
    .replaceAll('\\', '/')
    .split('/')
    .pop();
  if (!fileName) return '';
  return fileName
    .replace(/^pack_/i, '')
    .replace(/\.ddj$/i, '')
    .split(/[_\s-]+/)
    .filter(Boolean)
    .map((word) => word.charAt(0).toUpperCase() + word.slice(1))
    .join(' ');
}

function getRowLabel(row) {
  const name = String(row?.name || '').trim();
  if (name && !/^Row \d+$/i.test(name)) return name;
  return formatRowIconName(row?.iconFile) || name || `Row ${row?.rowIndex ?? ''}`;
}

function openRowMenu(event, mastery, row) {
  event.preventDefault();
  event.stopPropagation();
  const cells = row.cells || [];
  const allCells = getMasteryCells(mastery);
  const canMaxRow = hasAvailableSkills(mastery, cells);
  const canMaxAll = hasAvailableSkills(mastery, allCells);
  const rowLabel = getRowLabel(row);

  contextMenu.show(event.clientX, event.clientY, [
    {
      label: canMaxRow ? 'Max skills in row' : 'Max skills in row — none available',
      icon: 'chevron-up',
      disabled: !canMaxRow,
      action: () => learnCellsMaxAction(mastery, cells, `${rowLabel} row`)
    },
    {
      label: canMaxAll ? 'Max all skills in this mastery' : 'Max all skills in this mastery — none available',
      icon: 'chevrons-up',
      disabled: !canMaxAll,
      action: () => learnCellsMaxAction(mastery, allCells, `${mastery.name} mastery`)
    }
  ]);
  refreshIcons();
}

function openMasteryMenu(event, mastery) {
  event.preventDefault();
  const levelLimit = getMasteryLevelLimit();
  const totalLevel = getTotalMasteryLevel();
  const totalLimit = getTotalMasteryLimit();
  const allowance = getMasteryAllowance();
  const currentLevel = getMasteryLevel(mastery.id);
  const maxTarget = Math.min(levelLimit, currentLevel + allowance);
  const canRaiseMax = hasLiveProgressionState() && currentLevel < levelLimit && allowance > 0;
  const raiseLabel = !hasLiveProgressionState()
    ? 'Start a worker to raise mastery'
    : currentLevel >= levelLimit
      ? `Mastery is already at max level (${currentLevel}/${levelLimit})`
      : allowance <= 0
        ? `Total mastery limit reached (${totalLevel}/${totalLimit})`
        : `Raise mastery to max (lv.${maxTarget})`;
  const allCells = getMasteryCells(mastery);
  const upgradedCells = allCells.filter((cell) => Number(getTreeLearnedSkill(cell)?.level || 0) > 0);
  const canMaxUpgraded = hasAvailableSkills(mastery, upgradedCells);
  const canMaxSkills = hasAvailableSkills(mastery, allCells);

  contextMenu.show(event.clientX, event.clientY, [
    {
      label: raiseLabel,
      icon: 'arrow-up-circle',
      disabled: !canRaiseMax,
      action: () => raiseMasteryMax(mastery.id)
    },
    {
      label: canMaxUpgraded ? 'Upgrade all previously upgraded rows' : 'Upgrade all previously upgraded rows — none available',
      icon: 'chevron-up',
      disabled: !canMaxUpgraded,
      action: () => learnCellsMaxAction(mastery, upgradedCells, `${mastery.name} mastery (upgraded rows)`)
    },
    {
      label: canMaxSkills ? 'Max all skills in this mastery' : 'Max all skills in this mastery — none available',
      icon: 'chevrons-up',
      disabled: !canMaxSkills,
      action: () => learnCellsMaxAction(mastery, allCells, `${mastery.name} mastery`)
    }
  ]);
  refreshIcons();
}

function renderSkillTree() {
  if (!state.selectedProfile) {
    treeMasterySelect.setOptions([], '');
    return;
  }
  const visibleMasteries = getVisibleTreeMasteries();
  if (!levelingTree || !levelingTree.available || !visibleMasteries.length) {
    treeMasterySelect.setOptions([], '');
    treeStatus.textContent = levelingTree?.available ? 'No masteries are available for this character race.' : levelingTree?.error || 'Skill tree data is unavailable.';
    treeMeta.textContent = '';
    treeGrid.replaceChildren();
    treeRaiseButton.disabled = true;
    selectedTreeMasteryId = '';
    return;
  }

  const profile = state.selectedProfile;
  const items = visibleMasteries.map((mastery) => {
    const suffix = mastery.pageName || mastery.tabName;
    const pageName = suffix ? ` · ${suffix}` : '';
    return {
      value: getMasteryKey(mastery),
      label: `${mastery.name}${pageName}`,
      iconUrl: mastery.iconFile ? `/v1/profiles/${encodeURIComponent(profile)}/leveling/mastery-icon/${mastery.id}` : '',
      iconText: createInitials(mastery.name)
    };
  });

  if (!treeMasteryUserSelected || !visibleMasteries.some((mastery) => getMasteryKey(mastery) === String(selectedTreeMasteryId))) {
    const defaultMastery = getDefaultTreeMastery(visibleMasteries);
    selectedTreeMasteryId = defaultMastery ? getMasteryKey(defaultMastery) : '';
  }
  treeMasterySelect.setOptions(items, String(selectedTreeMasteryId));

  const mastery = visibleMasteries.find((item) => getMasteryKey(item) === String(selectedTreeMasteryId));
  if (!mastery) return;

  const currentMastery = (levelingSkillsData?.masteries || []).find((item) => Number(item.id) === Number(mastery.id));
  const currentMasteryLevel = currentMastery ? Number(currentMastery.level) || 0 : 0;
  const masteryTotalText = `Mastery total ${getTotalMasteryLevel()}/${getTotalMasteryLimit()}`;
  treeMeta.textContent = sessionRunning ? (currentMastery ? masteryTotalText : `Not learned · ${masteryTotalText}`) : 'No running worker';
  treeRaiseLabel.textContent = `Mastery Lv. ${currentMasteryLevel}`;
  treeRaiseButton.disabled = false;
  treeStatus.textContent = sessionRunning ? 'Right-click or click a skill cell to learn it or raise its mastery.' : 'Reference skill tree loaded. Start a worker to learn skills or raise masteries.';

  treeGrid.replaceChildren();
  const maxColumn = Math.max(0, ...mastery.rows.flatMap((row) => (row.cells || []).map((cell) => Number(cell.column) || 0)));
  treeGrid.style.setProperty('--tree-columns', String(Math.max(1, maxColumn + 1)));

  for (const row of mastery.rows) {
    const rowElement = document.createElement('div');
    rowElement.className = 'leveling-tree-row';

    const rowHead = document.createElement('div');
    rowHead.className = 'leveling-tree-row-head';
    if (row.iconFile && state.selectedProfile) {
      const rowIcon = document.createElement('img');
      rowIcon.className = 'leveling-tree-row-icon';
      rowIcon.alt = '';
      rowIcon.loading = 'lazy';
      rowIcon.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/leveling/group-icon/${mastery.id}/${Number(mastery.page) || 0}/${row.rowIndex}`;
      rowIcon.addEventListener('error', () => rowIcon.remove());
      rowHead.append(rowIcon);
    }
    rowHead.title = 'Click or right-click for row options';
    rowHead.addEventListener('click', (event) => openRowMenu(event, mastery, row));
    rowHead.addEventListener('contextmenu', (event) => openRowMenu(event, mastery, row));
    rowElement.append(rowHead);

    const cellsElement = document.createElement('div');
    cellsElement.className = 'leveling-tree-cells';
    cellsElement.style.gridTemplateColumns = `repeat(${maxColumn + 1}, minmax(78px, 1fr))`;

    const sortedCells = [...(row.cells || [])].sort((left, right) => Number(left.column) - Number(right.column));
    for (const cell of sortedCells) {
      const learned = getTreeLearnedSkill(cell);
      const evaluation = evaluateTreeCell(mastery, cell, learned);
      const maxLevel = Math.max(0, ...(cell.levels || []).map((level) => Number(level.level) || 0));
      const classes = ['leveling-tree-cell'];
      if (learned) classes.push('learned');
      if (evaluation.masteryLocked) classes.push('locked');
      else if (evaluation.nextLevel && evaluation.canLearn) classes.push('upgradeable');
      else if (evaluation.nextLevel && hasLiveProgressionState()) classes.push('blocked');

      const button = document.createElement('button');
      button.type = 'button';
      button.className = classes.join(' ');
      button.style.gridColumnStart = String((Number(cell.column) || 0) + 1);
      button.title = evaluation.nextLevel
        ? `${cell.name}\nNext: Lv. ${evaluation.nextLevel.level} (${evaluation.nextLevel.reqLearnSp || 0} SP) — ${evaluation.canLearn ? 'Upgradeable' : evaluation.reason}`
        : `${cell.name}\n${evaluation.reason}`;
      button.append(createSkillIcon({ id: learned?.id || cell.iconSkillId, name: cell.name }));
      button.append(createTextElement('span', 'leveling-tree-cell-name', cell.name));
      button.append(createTextElement('span', 'leveling-tree-cell-level', learned ? `Lv. ${learned.level}/${maxLevel}` : `-/${maxLevel}`));
      button.addEventListener('click', (event) => openTreeCellMenu(event, mastery, cell, learned, evaluation));
      button.addEventListener('contextmenu', (event) => openTreeCellMenu(event, mastery, cell, learned, evaluation));
      const hoverSkillId = learned?.id || evaluation.nextLevel?.id || cell.iconSkillId || cell.levels?.[0]?.id || 0;
      if (hoverSkillId) attachSkillTooltip(button, { skillId: hoverSkillId, name: cell.name || '' });
      cellsElement.append(button);
    }

    rowElement.append(cellsElement);
    treeGrid.append(rowElement);
  }

  refreshIcons();
}

function renderLeveling() {
  if (!state.selectedProfile) {
    levelingSection.hidden = true;
    setViewStatus('leveling', '');
    levelingConfig = null;
    levelingState = null;
    levelingTree = null;
    levelingTreeProfile = '';
    levelingSkillsData = null;
    configProfile = '';
    return;
  }

  levelingSection.hidden = false;
  setViewStatus('leveling', sessionRunning ? `Editing leveling settings for ${state.selectedProfile}.` : `Editing leveling settings for ${state.selectedProfile}. Start a worker to load available masteries, tree state and calculations.`);
  if (!levelingConfig) {
    setViewStatus('leveling', 'Loading leveling settings...');
    renderCalculations();
    renderSkillTree();
    return;
  }

  for (const input of optionInputs) {
    input.checked = Boolean(levelingConfig[input.dataset.levelingOption]);
  }
  for (const input of numberInputs) {
    const key = input.dataset.levelingNumber;
    if (key === 'strengthPercent' || key === 'intelligencePercent') continue;
    input.value = levelingConfig[key] ?? 0;
  }
  syncStrengthPercentControls();
  renderMasteryOptions();
  renderCalculations();
  renderSkillTree();
}

function queueSave() {
  const profile = state.selectedProfile;
  if (!profile || !levelingConfig) return;
  const snapshot = JSON.parse(JSON.stringify(levelingConfig));
  saveQueue = saveQueue.then(async () => {
    try {
      await saveProfileConfig(profile, 'leveling', snapshot);
      if (profile === state.selectedProfile) {
        await refreshLeveling();
      }
    } catch (error) {
      setMessage(error.message);
    }
  });
}

export async function refreshLeveling() {
  const profile = state.selectedProfile;
  if (!profile) {
    levelingConfig = null;
    levelingState = null;
    levelingTree = null;
    levelingTreeProfile = '';
    levelingSkillsData = null;
    stateError = '';
    configProfile = '';
    knownMasteries = [];
    sessionRunning = false;
    loadedCharacterRace = '';
    renderLeveling();
    return;
  }

  try {
    const [levelingResponse, skillsResponse] = await Promise.all([api(`/v1/profiles/${encodeURIComponent(profile)}/leveling`), api(`/v1/profiles/${encodeURIComponent(profile)}/skills`).catch(() => null)]);
    if (profile !== state.selectedProfile) return;

    if (!levelingConfig || configProfile.toLowerCase() !== profile.toLowerCase()) {
      levelingConfig = normalizeConfig(levelingResponse?.config || levelingResponse);
      configProfile = profile;
      loadedCharacterRace = '';
    }
    if (state.profileState && (!state.profileState.profile || state.profileState.profile.toLowerCase() === profile.toLowerCase())) {
      loadedCharacterRace = String(state.profileState.characterRace || '').trim();
    }
    sessionRunning = Boolean(levelingResponse?.sessionRunning);
    levelingState = levelingResponse?.state || null;
    stateError = levelingResponse?.stateError || '';
    levelingSkillsData = skillsResponse?.skills || null;

    if (!levelingTree || levelingTreeProfile.toLowerCase() !== profile.toLowerCase()) {
      const treeResponse = await api(`/v1/profiles/${encodeURIComponent(profile)}/leveling/tree`).catch(() => null);
      if (profile !== state.selectedProfile) return;
      levelingTree = treeResponse || null;
      levelingTreeProfile = profile;
    }

    if (!loadedCharacterRace) {
      try {
        const stateResponse = await api(`/v1/profiles/${encodeURIComponent(profile)}/state`);
        if (profile === state.selectedProfile && stateResponse) {
          state.profileState = stateResponse;
          loadedCharacterRace = String(stateResponse.characterRace || '').trim();
        }
      } catch {
        // Keep race filter permissive if character state is unavailable.
      }
    }

    const masteriesById = new Map();
    for (const mastery of levelingTree?.masteries || []) {
      if (!isMasteryVisibleForCurrentRace(mastery)) continue;
      masteriesById.set(Number(mastery.id), {
        id: mastery.id,
        name: mastery.name,
        nameCode: mastery.nameCode,
        requiredRace: mastery.requiredRace || '',
        iconFile: mastery.iconFile || '',
        level: null
      });
    }
    for (const mastery of levelingSkillsData?.masteries || []) {
      const existing = masteriesById.get(Number(mastery.id)) || {};
      masteriesById.set(Number(mastery.id), { ...existing, ...mastery });
    }
    knownMasteries = Array.from(masteriesById.values())
      .filter(isMasteryVisibleForCurrentRace)
      .sort((left, right) => String(left.name || left.id).localeCompare(String(right.name || right.id)));
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    setMessage(error.message);
  }
  renderLeveling();
}

export function initLeveling() {
  if (calcDropdownToggle && calcDropdownBody && calcDropdown) {
    calcDropdownToggle.addEventListener('click', () => {
      const open = calcDropdown.classList.toggle('open');
      calcDropdownBody.hidden = !open;
      calcDropdownToggle.setAttribute('aria-expanded', String(open));
    });
  }

  for (const input of optionInputs) {
    input.addEventListener('change', () => {
      if (!levelingConfig) return;
      levelingConfig[input.dataset.levelingOption] = input.checked;
      renderCalculations();
      queueSave();
    });
  }

  for (const input of numberInputs) {
    input.addEventListener('change', () => {
      if (!levelingConfig) return;
      const key = input.dataset.levelingNumber;
      const min = Number(input.min) || 0;
      const max = Number.isFinite(Number(input.max)) && input.max !== '' ? Number(input.max) : Number.MAX_SAFE_INTEGER;
      const value = Number(input.value);
      if (key === 'strengthPercent') {
        levelingConfig.strengthPercent = normalizePercentValue(Number.isFinite(value) ? value : min);
        syncStrengthPercentControls();
      } else if (key === 'intelligencePercent') {
        levelingConfig.strengthPercent = normalizePercentValue(100 - (Number.isFinite(value) ? value : min));
        syncStrengthPercentControls();
      } else {
        levelingConfig[key] = Number.isFinite(value) ? Math.min(max, Math.max(min, Math.trunc(value))) : min;
        input.value = levelingConfig[key];
      }
      renderCalculations();
      queueSave();
    });
  }

  if (strengthPercentSlider) {
    strengthPercentSlider.addEventListener('input', () => {
      if (!levelingConfig) return;
      const value = Number(strengthPercentSlider.value);
      if (!Number.isFinite(value)) return;
      levelingConfig.strengthPercent = normalizePercentValue(100 - value);
      syncStrengthPercentControls();
      renderCalculations();
    });
    strengthPercentSlider.addEventListener('change', () => {
      if (!levelingConfig) return;
      queueSave();
    });
  }

  const openMasteryButtonMenu = (event) => {
    const mastery = getVisibleTreeMasteries().find((item) => getMasteryKey(item) === String(selectedTreeMasteryId));
    if (!mastery) return;
    openMasteryMenu(event, mastery);
  };
  treeRaiseButton.addEventListener('click', openMasteryButtonMenu);
  treeRaiseButton.addEventListener('contextmenu', openMasteryButtonMenu);
}
