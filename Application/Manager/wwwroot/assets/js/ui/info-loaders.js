import { api } from '../api.js';
import { state, findClientForProfile, findSessionForProfile } from '../state.js';

export async function loadPlayerInfo(profile = state.selectedProfile) {
  if (!profile) return null;
  return await api(`/v1/profiles/${encodeURIComponent(profile)}/map/player-details`);
}

export async function loadEntityInfo(profile, uid) {
  if (!profile || !uid) return null;
  return await api(`/v1/profiles/${encodeURIComponent(profile)}/map/entity/${encodeURIComponent(uid)}`);
}

export async function loadProfileInfo(profile, fallbackState = null) {
  const client = findClientForProfile(profile);
  const session = findSessionForProfile(profile);
  let autologin = null;
  let profileState = fallbackState;
  try {
    autologin = await api(`/v1/profiles/${encodeURIComponent(profile)}/autologin`);
  } catch {
    autologin = null;
  }
  if (!profileState) {
    try {
      profileState = await api(`/v1/profiles/${encodeURIComponent(profile)}/state`);
    } catch {
      profileState = null;
    }
  }
  const account =
    (Array.isArray(autologin?.accounts)
      ? autologin.accounts.find((item) => String(item.username || '').toLowerCase() === String(autologin?.username || '').toLowerCase())
      : null) ||
    (Array.isArray(autologin?.accounts) && autologin.accounts.length === 1 ? autologin.accounts[0] : null);
  return {
    Profile: {
      profile,
      client: client?.name || '',
      installPath: client?.installPath || '',
      executable: client?.executable || '',
      clientType: client?.clientType || '',
    },
    Account: autologin
      ? {
          username: autologin.username || account?.username || '',
          serverName: account?.serverName || '',
          channel: account?.channel,
          selectedCharacter: account?.selectedCharacter || '',
          characters: account?.characters || [],
          automatedLogin: Boolean(autologin.enabled),
          startBot: Boolean(autologin.startBot),
          hideOnStartClient: Boolean(autologin.hideOnStartClient),
          trimClientMemory: Boolean(autologin.trimClientMemory),
          enableLoginDelay: Boolean(autologin.enableLoginDelay),
          loginDelay: autologin.loginDelay,
          enableStaticCaptcha: Boolean(autologin.enableStaticCaptcha),
          characterAutoSelect: Boolean(autologin.characterAutoSelect),
          characterAutoSelectFirst: Boolean(autologin.characterAutoSelectFirst),
          characterAutoSelectHigher: Boolean(autologin.characterAutoSelectHigher),
        }
      : null,
    Session: {
      running: Boolean(session),
      sessionId: session?.id || '',
      processId: session?.processId || 0,
      ...profileState,
    },
  };
}
