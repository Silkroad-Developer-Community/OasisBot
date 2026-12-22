import { state, findClientForProfile } from './state.js';
import { setMessage } from './ui/dom.js';

export async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) }
  });
  const text = await response.text();
  let data = null;
  try {
    data = text ? JSON.parse(text) : null;
  } catch {}
  if (!response.ok) {
    const error = new Error(data?.error || response.statusText);
    error.code = data?.code;
    throw error;
  }
  return data;
}

export async function repairClientPath(clientName, initialPath) {
  let currentPath = initialPath || '';
  while (true) {
    const nextPath = window.prompt(`Client '${clientName}' path does not exist. Enter a new path before continuing:`, currentPath);
    if (nextPath === null) return false;

    currentPath = nextPath.trim().replace(/^"|"$/g, '');
    if (!currentPath) continue;

    try {
      const updated = await api(`/v1/clients/${encodeURIComponent(clientName)}`, {
        method: 'PUT',
        body: JSON.stringify({ installPath: currentPath })
      });
      const index = state.clients.findIndex((client) => client.name.toLowerCase() === clientName.toLowerCase());
      if (index >= 0) state.clients[index] = updated;
      return true;
    } catch (error) {
      if (error.code === 'client_path_missing') continue;
      setMessage(error.message);
      return false;
    }
  }
}

export async function withPathRepair(operation, clientResolver) {
  while (true) {
    try {
      return await operation();
    } catch (error) {
      if (error.code !== 'client_path_missing') throw error;

      let client = clientResolver ? clientResolver(error) : null;
      if (typeof client === 'string') {
        client = state.clients.find((item) => item.name.toLowerCase() === client.toLowerCase()) || null;
      }
      if (!client) client = findClientForProfile(state.selectedProfile) || state.clients[0] || null;
      if (!client || !(await repairClientPath(client.name, client.installPath))) throw error;
    }
  }
}

function getMirrorProfiles(profile) {
  const client = findClientForProfile(profile);
  if (!client || !(state.selectedProfiles || []).length) return [];

  const active = (profile || '').toLowerCase();
  const selected = new Set((state.selectedProfiles || []).map((item) => String(item).toLowerCase()));
  return (client.profiles || []).filter((item) => {
    const lower = item.toLowerCase();
    return lower !== active && selected.has(lower);
  });
}

export function getProfileSyncTargets(profile) {
  return [profile, ...getMirrorProfiles(profile)];
}

export async function saveProfileConfig(profile, resource, body) {
  const targets = [profile, ...getMirrorProfiles(profile)];
  let primaryResult = null;
  const mirrorErrors = [];

  for (const target of targets) {
    try {
      const result = await api(`/v1/profiles/${encodeURIComponent(target)}/${resource}`, {
        method: 'PUT',
        body: JSON.stringify(body)
      });
      if (target === profile) primaryResult = result;
    } catch (error) {
      if (target === profile) throw error;
      mirrorErrors.push(`${target}: ${error.message}`);
    }
  }

  if (mirrorErrors.length) {
    setMessage(`Synced ${profile}, but failed for ${mirrorErrors.join('; ')}`);
  }
  return primaryResult;
}
