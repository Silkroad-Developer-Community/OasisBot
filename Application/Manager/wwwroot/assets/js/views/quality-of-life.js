import { api, saveProfileConfig } from '../api.js';
import { state } from '../state.js';

const weaponCheckbox = document.getElementById('quality-of-life-enabled');
const frostWindowToggle = document.getElementById('quality-of-life-frost-window-toggle');
const frostWindowCheckbox = document.getElementById('quality-of-life-hide-frost-window');
const abuseSkillRecoveryCheckbox = document.getElementById('quality-of-life-abuse-skill-recovery');
const wasdTargetReferenceCheckbox = document.getElementById('quality-of-life-wasd-target-reference');
const continueAfterTeleportCheckbox = document.getElementById('quality-of-life-continue-after-teleport');
const teleportDistanceInput = document.getElementById('quality-of-life-teleport-distance');
const autoSelfCastBuffsCheckbox = document.getElementById('quality-of-life-auto-self-cast-buffs');
const abuseShieldEquipCheckbox = document.getElementById('quality-of-life-abuse-shield-equip');
const wasdDistanceInput = document.getElementById('quality-of-life-wasd-distance');

let loadedProfile = '';
let loading = false;
let saving = false;
let savedConfig = {
  weaponSwitching: false,
  hideFrostSecurityUpdateWindow: false,
  abuseSkillRecoveryTimeframe: false,
  wasdTargetReference: false,
  continueMovementAfterTeleport: false,
  teleportMoveDistance: 10,
  autoSelfCastBuffs: false,
  abuseShieldEquipRecoveryTimeframe: false,
  wasdMoveDistance: 5
};

function setControlsDisabled(disabled) {
  if (weaponCheckbox) weaponCheckbox.disabled = disabled;
  if (frostWindowCheckbox) frostWindowCheckbox.disabled = disabled;
  if (abuseSkillRecoveryCheckbox) abuseSkillRecoveryCheckbox.disabled = disabled;
  if (wasdTargetReferenceCheckbox) wasdTargetReferenceCheckbox.disabled = disabled;
  if (continueAfterTeleportCheckbox) continueAfterTeleportCheckbox.disabled = disabled;
  if (teleportDistanceInput) teleportDistanceInput.disabled = disabled;
  if (autoSelfCastBuffsCheckbox) autoSelfCastBuffsCheckbox.disabled = disabled;
  if (abuseShieldEquipCheckbox) abuseShieldEquipCheckbox.disabled = disabled;
  if (wasdDistanceInput) wasdDistanceInput.disabled = disabled;
}

function readWasdDistance() {
  const value = Number(wasdDistanceInput?.value);
  if (!Number.isFinite(value)) return 5;
  return Math.min(100, Math.max(0.5, value));
}

function readTeleportDistance() {
  const value = Number(teleportDistanceInput?.value);
  if (!Number.isFinite(value)) return 10;
  return Math.min(100, Math.max(0.5, value));
}

function applyConfig(config) {
  savedConfig = {
    weaponSwitching: Boolean(config?.weaponSwitching),
    hideFrostSecurityUpdateWindow: Boolean(config?.hideFrostSecurityUpdateWindow),
    abuseSkillRecoveryTimeframe: Boolean(config?.abuseSkillRecoveryTimeframe),
    wasdTargetReference: Boolean(config?.wasdTargetReference),
    continueMovementAfterTeleport: Boolean(config?.continueMovementAfterTeleport),
    teleportMoveDistance: Number.isFinite(Number(config?.teleportMoveDistance)) && Number(config?.teleportMoveDistance) > 0 ? Number(config.teleportMoveDistance) : 10,
    autoSelfCastBuffs: Boolean(config?.autoSelfCastBuffs),
    abuseShieldEquipRecoveryTimeframe: Boolean(config?.abuseShieldEquipRecoveryTimeframe),
    wasdMoveDistance: Number.isFinite(Number(config?.wasdMoveDistance)) && Number(config?.wasdMoveDistance) > 0 ? Number(config.wasdMoveDistance) : 5
  };
  if (weaponCheckbox) weaponCheckbox.checked = savedConfig.weaponSwitching;
  if (frostWindowCheckbox) frostWindowCheckbox.checked = savedConfig.hideFrostSecurityUpdateWindow;
  if (abuseSkillRecoveryCheckbox) abuseSkillRecoveryCheckbox.checked = savedConfig.abuseSkillRecoveryTimeframe;
  if (wasdTargetReferenceCheckbox) wasdTargetReferenceCheckbox.checked = savedConfig.wasdTargetReference;
  if (continueAfterTeleportCheckbox) continueAfterTeleportCheckbox.checked = savedConfig.continueMovementAfterTeleport;
  if (teleportDistanceInput) teleportDistanceInput.value = String(savedConfig.teleportMoveDistance);
  if (autoSelfCastBuffsCheckbox) autoSelfCastBuffsCheckbox.checked = savedConfig.autoSelfCastBuffs;
  if (abuseShieldEquipCheckbox) abuseShieldEquipCheckbox.checked = savedConfig.abuseShieldEquipRecoveryTimeframe;
  if (wasdDistanceInput) wasdDistanceInput.value = String(savedConfig.wasdMoveDistance);
}

function collectConfig() {
  return {
    weaponSwitching: Boolean(weaponCheckbox?.checked),
    hideFrostSecurityUpdateWindow: Boolean(frostWindowCheckbox?.checked),
    abuseSkillRecoveryTimeframe: Boolean(abuseSkillRecoveryCheckbox?.checked),
    wasdTargetReference: Boolean(wasdTargetReferenceCheckbox?.checked),
    continueMovementAfterTeleport: Boolean(continueAfterTeleportCheckbox?.checked),
    teleportMoveDistance: readTeleportDistance(),
    autoSelfCastBuffs: Boolean(autoSelfCastBuffsCheckbox?.checked),
    abuseShieldEquipRecoveryTimeframe: Boolean(abuseShieldEquipCheckbox?.checked),
    wasdMoveDistance: readWasdDistance()
  };
}

async function loadConfig(profile) {
  if (!weaponCheckbox || loading || saving) return;
  loading = true;
  loadedProfile = profile;
  setControlsDisabled(true);
  try {
    const config = await api(`/v1/profiles/${encodeURIComponent(profile)}/quality-of-life`);
    if (profile.toLowerCase() !== (state.selectedProfile || '').toLowerCase()) return;
    applyConfig(config);
    if (frostWindowToggle) {
      frostWindowToggle.hidden = !config?.isRuSro;
    }
  } catch {
    if (profile.toLowerCase() === (state.selectedProfile || '').toLowerCase()) loadedProfile = '';
  } finally {
    loading = false;
    setControlsDisabled(!state.selectedProfile);
  }
}

async function saveConfig() {
  const profile = state.selectedProfile;
  if (!profile || saving) return;
  const previous = { ...savedConfig };
  const requested = collectConfig();
  saving = true;
  setControlsDisabled(true);
  try {
    const config = await saveProfileConfig(profile, 'quality-of-life', requested);
    if (profile.toLowerCase() === (state.selectedProfile || '').toLowerCase()) {
      applyConfig(config);
      if (frostWindowToggle) {
        frostWindowToggle.hidden = !config?.isRuSro;
      }
    }
  } catch {
    applyConfig(previous);
  } finally {
    saving = false;
    setControlsDisabled(!state.selectedProfile);
  }
}

export function initQualityOfLife() {
  for (const control of [
    weaponCheckbox,
    frostWindowCheckbox,
    abuseSkillRecoveryCheckbox,
    wasdTargetReferenceCheckbox,
    continueAfterTeleportCheckbox,
    teleportDistanceInput,
    autoSelfCastBuffsCheckbox,
    abuseShieldEquipCheckbox,
    wasdDistanceInput
  ]) {
    control?.addEventListener('change', () => void saveConfig());
  }
  refreshQualityOfLife();
}

export function refreshQualityOfLife() {
  const profile = state.selectedProfile;
  if (!weaponCheckbox) return;
  if (!profile) {
    loadedProfile = '';
    applyConfig(null);
    if (frostWindowToggle) frostWindowToggle.hidden = true;
    setControlsDisabled(true);
    return;
  }
  setControlsDisabled(loading || saving);
  if (profile.toLowerCase() !== loadedProfile.toLowerCase()) void loadConfig(profile);
}
