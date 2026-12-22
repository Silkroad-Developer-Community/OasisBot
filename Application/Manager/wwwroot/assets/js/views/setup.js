import { api, withPathRepair } from '../api.js';
import { state, findClientForProfile } from '../state.js';
import { setMessage } from '../ui/dom.js';

const clientModal = document.getElementById('client-modal');
const profileModal = document.getElementById('profile-modal');
const createClientForm = document.getElementById('create-client');
const createProfileForm = document.getElementById('create-profile');

let refreshCallback = null;
let switchViewCallback = null;
let editingClientName = null;
let editingProfileName = null;

async function saveClientWithPathRetry(method, url, payload) {
  while (true) {
    try {
      return await api(url, {
        method,
        body: JSON.stringify(payload)
      });
    } catch (error) {
      if (error.code !== 'client_path_missing') throw error;
      const nextPath = window.prompt(`${error.message} Enter a new path before continuing:`, payload.installPath);
      if (nextPath === null) return null;
      payload.installPath = nextPath.trim();
      if (!payload.installPath) continue;
      createClientForm.elements.installPath.value = payload.installPath;
    }
  }
}

function populateProfileClientSelect(preferredClientName) {
  const select = createProfileForm.elements.client;
  const preferred = preferredClientName ? state.clients.find((client) => client.name === preferredClientName) : findClientForProfile(state.selectedProfile) || state.clients[0];
  select.replaceChildren();
  for (const client of state.clients) {
    const option = document.createElement('option');
    option.value = client.name;
    option.textContent = client.name;
    option.selected = preferred ? option.value === preferred.name : option.value === state.clients[0]?.name;
    select.append(option);
  }
}

function setModalHeading(modal, title, subtitle) {
  const titleElement = modal.querySelector('.item-info-heading-text h3');
  const subtitleElement = modal.querySelector('.item-info-heading-text code');
  if (titleElement) titleElement.textContent = title;
  if (subtitleElement) subtitleElement.textContent = subtitle;
}

export function showSetupForm(nameOrForm) {
  let form = nameOrForm;
  if (nameOrForm === 'client') {
    openAddClientForm();
    return;
  }
  if (nameOrForm === 'profile') {
    openAddProfileForm();
    return;
  }

  const isClientForm = form === createClientForm;
  const isProfileForm = form === createProfileForm;
  createClientForm.hidden = !isClientForm;
  createProfileForm.hidden = !isProfileForm;
  clientModal.hidden = !isClientForm;
  profileModal.hidden = !isProfileForm;
  if (form) switchViewCallback?.('overview');
  if (isClientForm) {
    setModalHeading(clientModal, editingClientName ? 'Edit client' : 'Add client', editingClientName ? 'Update the game installation details' : 'Register a game installation');
    requestAnimationFrame(() => createClientForm.querySelector('input, select')?.focus());
  } else if (isProfileForm) {
    setModalHeading(profileModal, editingProfileName ? 'Edit profile' : 'Add account', editingProfileName ? 'Update the profile account details' : 'Create a profile with its autologin account');
    requestAnimationFrame(() => createProfileForm.querySelector('select, input')?.focus());
  }
}

function closeSetupForm() {
  editingClientName = null;
  editingProfileName = null;
  showSetupForm(null);
}

export function openAddClientForm() {
  editingClientName = null;
  editingProfileName = null;
  createClientForm.reset();
  createClientForm.elements.executable.value = 'sro_client.exe';
  showSetupForm(createClientForm);
}

export function openEditClientForm(client) {
  if (!client) return;
  editingClientName = client.name;
  editingProfileName = null;
  createClientForm.reset();
  createClientForm.elements.name.value = client.name || '';
  createClientForm.elements.installPath.value = client.installPath || '';
  createClientForm.elements.executable.value = client.executable || 'sro_client.exe';
  if (client.clientType) createClientForm.elements.clientType.value = client.clientType;
  showSetupForm(createClientForm);
}

export function openAddProfileForm(preferredClientName) {
  if (state.clients.length === 0) {
    setMessage('Add a client before adding a profile.');
    return;
  }
  editingProfileName = null;
  editingClientName = null;
  createProfileForm.reset();
  createProfileForm.elements.channel.value = '1';
  createProfileForm.elements.password.required = true;
  createProfileForm.elements.password.placeholder = '';
  createProfileForm.elements.secondaryPassword.placeholder = '';
  populateProfileClientSelect(preferredClientName);
  showSetupForm(createProfileForm);
}

export async function openEditProfileForm(profile) {
  if (!profile) return;
  const client = findClientForProfile(profile);
  let autologin = null;
  try {
    autologin = await withPathRepair(
      () => api(`/v1/profiles/${encodeURIComponent(profile)}/autologin`),
      () => findClientForProfile(profile)
    );
  } catch (error) {
    setMessage(error.message);
    return;
  }

  const accounts = autologin?.accounts || [];
  const account = accounts.find((item) => item.username === autologin?.username) || accounts[0] || null;
  editingProfileName = profile;
  editingClientName = null;
  createProfileForm.reset();
  populateProfileClientSelect(client?.name);
  createProfileForm.elements.username.value = account?.username || profile;
  createProfileForm.elements.password.value = '';
  createProfileForm.elements.password.required = false;
  createProfileForm.elements.password.placeholder = 'Leave blank to keep current password';
  createProfileForm.elements.secondaryPassword.value = '';
  createProfileForm.elements.secondaryPassword.placeholder = 'Leave blank to keep current secondary password';
  createProfileForm.elements.serverName.value = account?.serverName || '';
  createProfileForm.elements.channel.value = String(account?.channel || 1);
  createProfileForm.elements.character.value = account?.selectedCharacter || '';
  showSetupForm(createProfileForm);
}

export function initSetup({ refresh, switchView }) {
  refreshCallback = refresh;
  switchViewCallback = switchView;

  for (const button of document.querySelectorAll('[data-cancel-setup]')) {
    button.addEventListener('click', () => closeSetupForm());
  }

  for (const modal of [clientModal, profileModal]) {
    modal.addEventListener('click', (event) => {
      if (event.target === modal) closeSetupForm();
    });
  }
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && (!clientModal.hidden || !profileModal.hidden)) closeSetupForm();
  });

  createClientForm.addEventListener('submit', async (event) => {
    event.preventDefault();
    const fields = new FormData(createClientForm);
    const payload = {
      name: fields.get('name'),
      installPath: fields.get('installPath'),
      executable: fields.get('executable'),
      clientType: fields.get('clientType')
    };
    const originalName = editingClientName;
    try {
      const url = originalName ? `/v1/clients/${encodeURIComponent(originalName)}` : '/v1/clients';
      const client = await saveClientWithPathRetry(originalName ? 'PUT' : 'POST', url, payload);
      if (!client) return;
      createClientForm.reset();
      createClientForm.elements.executable.value = 'sro_client.exe';
      closeSetupForm();
      await refreshCallback();
    } catch (error) {
      setMessage(error.message);
    }
  });

  createProfileForm.addEventListener('submit', async (event) => {
    event.preventDefault();
    const fields = new FormData(createProfileForm);
    const clientName = fields.get('client');
    const payload = {
      client: clientName,
      username: fields.get('username'),
      password: fields.get('password'),
      secondaryPassword: fields.get('secondaryPassword'),
      serverName: fields.get('serverName'),
      channel: Number(fields.get('channel')),
      character: fields.get('character')
    };
    const originalProfile = editingProfileName;
    try {
      const url = originalProfile ? `/v1/profiles/${encodeURIComponent(originalProfile)}` : '/v1/profiles';
      const result = await withPathRepair(
        () =>
          api(url, {
            method: originalProfile ? 'PUT' : 'POST',
            body: JSON.stringify(payload)
          }),
        () => clientName
      );
      state.selectedProfile = result?.profile || originalProfile || payload.username;
      createProfileForm.reset();
      createProfileForm.elements.channel.value = '1';
      createProfileForm.elements.password.required = true;
      createProfileForm.elements.password.placeholder = '';
      createProfileForm.elements.secondaryPassword.placeholder = '';
      closeSetupForm();
      await refreshCallback();
    } catch (error) {
      setMessage(error.message);
    }
  });
}
