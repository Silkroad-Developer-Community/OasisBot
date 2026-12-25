import { api } from '../api.js';
import { state } from '../state.js';

const weaponCheckbox = document.getElementById('quality-of-life-enabled');
const frostWindowToggle = document.getElementById('quality-of-life-frost-window-toggle');
const frostWindowCheckbox = document.getElementById('quality-of-life-hide-frost-window');

let loadedProfile = '';
let loading = false;
let saving = false;

function setControlsDisabled(disabled) {
  if (weaponCheckbox) weaponCheckbox.disabled = disabled;
  if (frostWindowCheckbox) frostWindowCheckbox.disabled = disabled;
}

async function loadConfig(profile) {
  if (!weaponCheckbox || loading || saving) return;
  loading = true;
  loadedProfile = profile;
  setControlsDisabled(true);
  try {
    const config = await api(`/v1/profiles/${encodeURIComponent(profile)}/quality-of-life`);
    if (profile.toLowerCase() !== (state.selectedProfile || '').toLowerCase()) return;
    weaponCheckbox.checked = Boolean(config?.weaponSwitching);
    if (frostWindowCheckbox) {
      frostWindowCheckbox.checked = Boolean(config?.hideFrostSecurityUpdateWindow);
    }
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

async function saveConfig(previousWeapon, previousFrost) {
  const profile = state.selectedProfile;
  if (!profile || saving) return;
  saving = true;
  setControlsDisabled(true);
  try {
    const config = await api(`/v1/profiles/${encodeURIComponent(profile)}/quality-of-life`, {
      method: 'PUT',
      body: JSON.stringify({
        weaponSwitching: weaponCheckbox.checked,
        hideFrostSecurityUpdateWindow: Boolean(frostWindowCheckbox?.checked)
      })
    });
    if (profile.toLowerCase() === (state.selectedProfile || '').toLowerCase()) {
      weaponCheckbox.checked = Boolean(config?.weaponSwitching);
      if (frostWindowCheckbox) {
        frostWindowCheckbox.checked = Boolean(config?.hideFrostSecurityUpdateWindow);
      }
      if (frostWindowToggle) {
        frostWindowToggle.hidden = !config?.isRuSro;
      }
    }
  } catch {
    weaponCheckbox.checked = previousWeapon;
    if (frostWindowCheckbox) frostWindowCheckbox.checked = previousFrost;
  } finally {
    saving = false;
    setControlsDisabled(!state.selectedProfile);
  }
}

export function initQualityOfLife() {
  weaponCheckbox?.addEventListener('change', () => {
    const previousFrost = Boolean(frostWindowCheckbox?.checked);
    void saveConfig(!weaponCheckbox.checked, previousFrost);
  });
  frostWindowCheckbox?.addEventListener('change', () => {
    const previousWeapon = Boolean(weaponCheckbox?.checked);
    void saveConfig(previousWeapon, !frostWindowCheckbox.checked);
  });
  refreshQualityOfLife();
}

export function refreshQualityOfLife() {
  const profile = state.selectedProfile;
  if (!weaponCheckbox) return;
  if (!profile) {
    loadedProfile = '';
    weaponCheckbox.checked = false;
    if (frostWindowCheckbox) frostWindowCheckbox.checked = false;
    if (frostWindowToggle) frostWindowToggle.hidden = true;
    setControlsDisabled(true);
    return;
  }
  setControlsDisabled(loading || saving);
  if (profile.toLowerCase() !== loadedProfile.toLowerCase()) void loadConfig(profile);
}
