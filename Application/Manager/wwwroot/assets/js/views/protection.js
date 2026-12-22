import { api, saveProfileConfig } from '../api.js';
import { state } from '../state.js';
import { refreshIcons, setMessage } from '../ui/dom.js';
import { createIconSelect } from '../ui/icon-select.js';
import { showSkillInfo } from '../ui/skill-info.js';

const protectionSection = document.getElementById('protection-section');
const protectionStatus = document.getElementById('protection-status');
const optionInputs = Array.from(document.querySelectorAll('[data-protection-option]'));
const numberInputs = Array.from(document.querySelectorAll('[data-protection-number]'));
const skillSelectHosts = Array.from(document.querySelectorAll('[data-protection-skill]'));
const skillSelects = skillSelectHosts.map((host) => ({
  key: host.dataset.protectionSkill,
  control: createIconSelect(host, {
    onChange: (value) => {
      if (!protectionConfig) return;
      protectionConfig[host.dataset.protectionSkill] = Number(value) || 0;
      queueSave();
    },
    onInfo: (skillId) => showSkillInfo(skillId)
  })
}));

let protectionConfig = null;
let configProfile = '';
let knownSkills = [];
let referenceSkills = [];
let saveQueue = Promise.resolve();

function createInitials(text) {
  const clean = String(text || '?').trim();
  if (!clean) return '?';
  const words = clean.split(/\s+/).filter(Boolean);
  if (words.length >= 2) return (words[0][0] + words[1][0]).toUpperCase();
  return clean.slice(0, 2).toUpperCase();
}

function normaliseConfig(raw) {
  const source = raw || {};
  const config = { ...source };
  for (const input of optionInputs) {
    const key = input.dataset.protectionOption;
    config[key] = Boolean(config[key]);
  }
  for (const input of numberInputs) {
    const key = input.dataset.protectionNumber;
    const value = Number(config[key]);
    config[key] = Number.isFinite(value) ? value : 0;
  }
  for (const { key } of skillSelects) {
    config[key] = Number(config[key]) || 0;
  }
  return config;
}

function renderProtection() {
  if (!state.selectedProfile) {
    protectionSection.hidden = true;
    protectionConfig = null;
    configProfile = '';
    return;
  }

  protectionSection.hidden = false;
  protectionStatus.textContent = `Editing protection settings for ${state.selectedProfile}.`;
  if (!protectionConfig) {
    protectionStatus.textContent = 'Loading protection settings...';
    return;
  }

  for (const input of optionInputs) {
    input.checked = Boolean(protectionConfig[input.dataset.protectionOption]);
  }
  for (const input of numberInputs) {
    input.value = protectionConfig[input.dataset.protectionNumber] ?? 0;
  }

  const profile = state.selectedProfile;
  for (const { key, control } of skillSelects) {
    const selectedId = Number(protectionConfig[key]) || 0;
    const items = [{ value: '0', label: 'None', iconText: '-' }];
    for (const skill of knownSkills) {
      items.push({
        value: String(skill.id),
        infoId: String(skill.id),
        label: `${skill.name} lv.${skill.level}`,
        iconUrl: `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${skill.id}`,
        iconText: createInitials(skill.name)
      });
    }
    if (selectedId && !items.some((option) => option.value === String(selectedId))) {
      const known = knownSkills.find((skill) => Number(skill.id) === selectedId);
      const referenced = referenceSkills.find((skill) => Number(skill.id) === selectedId);
      const resolved = known || referenced;
      items.push({
        value: String(selectedId),
        infoId: String(selectedId),
        label: resolved ? `${resolved.name} lv.${resolved.level}` : `Skill #${selectedId}`,
        iconUrl: state.selectedProfile ? `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/skills/icon/${selectedId}` : '',
        iconText: resolved ? createInitials(resolved.name) : '?'
      });
    }
    control.setOptions(items, String(selectedId));
  }
  refreshIcons();
}

function queueSave() {
  const profile = state.selectedProfile;
  if (!profile || !protectionConfig) return;
  const snapshot = JSON.parse(JSON.stringify(protectionConfig));
  saveQueue = saveQueue.then(async () => {
    try {
      await saveProfileConfig(profile, 'protection', snapshot);
    } catch (error) {
      setMessage(error.message);
    }
  });
}

export async function refreshProtection() {
  const profile = state.selectedProfile;
  if (!profile) {
    protectionConfig = null;
    configProfile = '';
    knownSkills = [];
    renderProtection();
    return;
  }

  try {
    const [config, skillsResponse] = await Promise.all([api(`/v1/profiles/${encodeURIComponent(profile)}/protection`), api(`/v1/profiles/${encodeURIComponent(profile)}/skills`).catch(() => null)]);
    if (profile !== state.selectedProfile) return;
    if (!protectionConfig || configProfile.toLowerCase() !== profile.toLowerCase()) {
      protectionConfig = normaliseConfig(config);
      configProfile = profile;
    }
    knownSkills = (skillsResponse?.skills?.skills || []).filter((skill) => !skill.isPassive).sort((left, right) => String(left.name).localeCompare(String(right.name)));
    const selectedSkillIds = [...new Set(['hpSkillId', 'mpSkillId', 'badStatusSkillId'].map((key) => Number(protectionConfig?.[key]) || 0).filter((id) => id > 0))];
    const knownIds = new Set(knownSkills.map((skill) => Number(skill.id)));
    const missingSelectedIds = selectedSkillIds.filter((id) => !knownIds.has(id));
    try {
      referenceSkills = missingSelectedIds.length
        ? await api(`/v1/profiles/${encodeURIComponent(profile)}/skills/resolve`, {
            method: 'POST',
            body: JSON.stringify({ skillIds: missingSelectedIds })
          })
        : [];
    } catch {
      referenceSkills = [];
    }
    if (!Array.isArray(referenceSkills)) referenceSkills = [];
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    setMessage(error.message);
  }
  renderProtection();
}

export function initProtection() {
  for (const input of optionInputs) {
    input.addEventListener('change', () => {
      if (!protectionConfig) return;
      protectionConfig[input.dataset.protectionOption] = input.checked;
      queueSave();
    });
  }

  for (const input of numberInputs) {
    input.addEventListener('change', () => {
      if (!protectionConfig) return;
      const key = input.dataset.protectionNumber;
      const value = Number(input.value);
      protectionConfig[key] = Number.isFinite(value) ? Math.max(0, Math.trunc(value)) : 0;
      input.value = protectionConfig[key];
      queueSave();
    });
  }
}
