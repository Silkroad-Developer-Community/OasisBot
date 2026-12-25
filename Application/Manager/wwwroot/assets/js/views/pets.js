import { api } from '../api.js';
import { state } from '../state.js';
import { createTextElement, refreshIcons, setMessage, setViewStatus } from '../ui/dom.js';
import { createInitials } from '../ui/format.js';
import { renderLazyList } from '../ui/lazy-list.js';

const petSection = document.getElementById('pet-section');
const petTarget = document.getElementById('pet-target');
const petList = document.getElementById('pet-list');

let petsState = null;
let loading = false;
let actionInFlight = false;
let petsLazyList = null;

function formatNumber(value, fallback = 0) {
  const number = Number(value);
  return Number.isFinite(number) ? number : fallback;
}

function createBadge(text, className = '') {
  return createTextElement('span', `pet-badge${className ? ` ${className}` : ''}`, text);
}

function createActionButton(label, action, { danger = false, disabled = false, title = '' } = {}) {
  const button = document.createElement('button');
  button.type = 'button';
  button.className = `pet-action-button${danger ? ' danger' : ''}`;
  button.textContent = label;
  button.disabled = disabled || actionInFlight;
  if (title) button.title = title;
  if (!disabled && !actionInFlight) {
    button.addEventListener('click', () => void action());
  }
  return button;
}

async function runPetAction(action, uid, targetUid = 0) {
  const profile = state.selectedProfile;
  if (!profile || actionInFlight) return;
  actionInFlight = true;
  renderPets();
  try {
    await api(`/v1/profiles/${encodeURIComponent(profile)}/pets/action`, {
      method: 'POST',
      body: JSON.stringify({ action, uid, targetUid })
    });
    setMessage(`Pet action sent: ${action}`);
    await refreshPets();
  } catch (error) {
    setMessage(error.message);
    setViewStatus('pets', error.message);
  } finally {
    actionInFlight = false;
    renderPets();
  }
}

function renderPetCard(pet, selectedTarget) {
  const card = document.createElement('article');
  card.className = 'pet-card';

  const header = document.createElement('div');
  header.className = 'pet-card-header';
  const identity = document.createElement('div');
  identity.className = 'pet-card-identity';
  const iconWrap = document.createElement('span');
  iconWrap.className = 'pet-card-icon';
  if (pet.model && state.selectedProfile) {
    const image = document.createElement('img');
    image.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/pets/icon/${encodeURIComponent(pet.model)}`;
    image.alt = '';
    image.loading = 'lazy';
    image.draggable = false;
    image.addEventListener('error', () => {
      if (!image.parentNode) return;
      image.replaceWith(createTextElement('span', 'pet-card-icon-fallback', createInitials(pet.name || pet.label || '')));
    });
    iconWrap.append(image);
  } else {
    iconWrap.append(createTextElement('span', 'pet-card-icon-fallback', createInitials(pet.name || pet.label || '')));
  }
  const titleWrap = document.createElement('div');
  titleWrap.className = 'pet-card-title-wrap';
  titleWrap.append(
    createTextElement('strong', 'pet-card-name', pet.name || pet.label || `Pet #${pet.uid}`),
    createTextElement('span', 'pet-card-subtitle muted', `${pet.label || pet.kind || 'Pet'} · UID ${pet.uid}${pet.level ? ` · Lv.${pet.level}` : ''}`)
  );
  identity.append(iconWrap, titleWrap);
  header.append(identity);
  card.append(header);

  const stats = document.createElement('div');
  stats.className = 'pet-card-stats';
  stats.append(createTextElement('span', '', `HP: ${formatNumber(pet.hp)} / ${formatNumber(pet.maxHp)}`));
  if (pet.settings !== undefined) stats.append(createTextElement('span', 'muted', `Settings: ${pet.settings}`));
  card.append(stats);

  const badges = document.createElement('div');
  badges.className = 'pet-card-badges';
  if (pet.mounted) badges.append(createBadge('Mounted', 'active'));
  if (pet.attackCapable) {
    badges.append(createBadge(pet.attackMode ? 'Aggressive' : 'Defensive', pet.attackMode ? 'danger' : ''));
  } else {
    badges.append(createBadge('Non-attack pet'));
  }
  card.append(badges);

  const actions = document.createElement('div');
  actions.className = 'pet-card-actions';
  actions.append(
    createActionButton(pet.mounted ? 'Dismount' : 'Mount', () => runPetAction('mount', pet.uid), { disabled: actionInFlight, title: pet.mounted ? 'Dismount pet' : 'Mount pet' }),
    createActionButton('Follow', () => runPetAction('follow', pet.uid), {
      disabled: actionInFlight,
      title: 'Tell this pet to follow you / return to follow mode'
    }),
    createActionButton('Terminate', () => runPetAction('terminate', pet.uid), {
      danger: true,
      disabled: actionInFlight,
      title: 'Terminate / unsummon this pet'
    }),
    createActionButton(pet.attackMode ? 'Toggle Defensive' : 'Toggle Aggressive', () => runPetAction('attack-toggle', pet.uid), {
      disabled: actionInFlight || !pet.attackCapable,
      title: pet.attackCapable ? 'Toggle counter-attack / attack mode' : 'This pet cannot attack'
    }),
    createActionButton(selectedTarget ? `Attack target: ${selectedTarget.name}` : 'Attack selected target', () => runPetAction('attack-target', pet.uid, selectedTarget?.uid || 0), {
      disabled: actionInFlight || !pet.attackCapable || !selectedTarget,
      title: selectedTarget ? 'Command this pet to attack the selected target' : 'Select a target first'
    })
  );
  card.append(actions);
  return card;
}

function renderPets() {
  if (!petSection) return;
  petsLazyList?.disconnect();
  petsLazyList = null;
  const profile = state.selectedProfile;
  if (!profile) {
    petSection.hidden = true;
    setViewStatus('pets', '');
    petsState = null;
    if (petList) petList.replaceChildren();
    return;
  }

  petSection.hidden = false;

  if (!petsState) {
    setViewStatus('pets', 'Loading pets...');
    if (petTarget) petTarget.textContent = '';
    if (petList) petList.replaceChildren();
    return;
  }
  if (!petsState.sessionRunning) {
    setViewStatus('pets', `Start a worker for ${profile} to view active pets.`);
    if (petTarget) petTarget.textContent = '';
    if (petList) petList.replaceChildren();
    return;
  }
  if (petsState.error) {
    setViewStatus('pets', petsState.error);
    if (petList) petList.replaceChildren();
    return;
  }

  const snapshot = petsState.state || {};
  const pets = Array.isArray(snapshot.pets) ? snapshot.pets : [];
  const selectedTarget = snapshot.selectedTarget || null;
  setViewStatus('pets', `${petsState?.state?.character || profile} · ${pets.length} active pet${pets.length === 1 ? '' : 's'}.`);
  if (petTarget) {
    petTarget.textContent = selectedTarget ? `Selected target: ${selectedTarget.name} (UID ${selectedTarget.uid})` : 'Selected target: none.';
  }
  if (!petList) return;
  petList.replaceChildren();
  if (!pets.length) {
    petList.append(createTextElement('p', 'muted', 'No active pets. Summon a pet in game or from a script first.'));
    refreshIcons();
    return;
  }
  const sentinel = document.createElement('div');
  sentinel.className = 'lazy-list-sentinel';
  petsLazyList = renderLazyList({
    container: petList,
    items: pets,
    batchSize: 3,
    root: null,
    rootMargin: '250px',
    sentinel,
    renderItem: (pet) => renderPetCard(pet, selectedTarget)
  });
  refreshIcons();
}

export async function refreshPets() {
  const profile = state.selectedProfile;
  if (!profile) {
    petsState = null;
    renderPets();
    return;
  }
  if (loading) return;
  loading = true;
  if (!petsState) renderPets();
  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/pets`);
    if (profile !== state.selectedProfile) return;
    petsState = data;
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    petsState = { profile, sessionRunning: false, error: error.message };
  } finally {
    loading = false;
  }
  renderPets();
}

export function initPets() {
  renderPets();
}
