import { api, withPathRepair } from '../api.js';
import { state, findClientForProfile, findSessionForProfile } from '../state.js';
import { bindControls } from '../ui/controls.js';
import { setMessage } from '../ui/dom.js';
import { getCachedPortraitUrl, loadPortraitUrl } from '../ui/portrait-cache.js';

const autologinSection = document.getElementById('autologin-section');
const autologinDetails = document.getElementById('autologin-details');
const characterPortrait = document.getElementById('autologin-character-portrait');
const autologinControls = bindControls(autologinSection, {
  onChange: () => queueAutologinSave()
});

let autologinSaveQueue = Promise.resolve();
let renderedPortraitKey = '';

export function renderCharacterPortrait() {
  const portrait = state.profileState?.characterPortrait;
  const profile = state.selectedProfile;
  if (!portrait || !profile) {
    renderedPortraitKey = '';
    characterPortrait.hidden = true;
    characterPortrait.replaceChildren();
    return;
  }

  const key = `${profile.toLowerCase()}|${portrait.toLowerCase()}`;
  if (renderedPortraitKey === key && !characterPortrait.hidden) return;
  renderedPortraitKey = key;

  const image = document.createElement('img');
  image.alt = state.profileState?.character || 'Current character';
  image.addEventListener('error', () => {
    renderedPortraitKey = '';
    characterPortrait.hidden = true;
    characterPortrait.replaceChildren();
  });
  const cached = getCachedPortraitUrl(profile, portrait);
  if (cached) {
    image.src = cached;
    characterPortrait.replaceChildren(image);
    characterPortrait.hidden = false;
    return;
  }

  characterPortrait.replaceChildren(image);
  characterPortrait.hidden = false;
  void loadPortraitUrl(profile, portrait)
    .then((url) => {
      if (renderedPortraitKey !== key) return;
      if (profile !== state.selectedProfile || state.profileState?.characterPortrait !== portrait) return;
      image.src = url;
    })
    .catch(() => {
      if (renderedPortraitKey !== key) return;
      renderedPortraitKey = '';
      characterPortrait.hidden = true;
      characterPortrait.replaceChildren();
    });
}

function setPlayerOptions(account, selectedCharacter = account?.selectedCharacter || '') {
  const characters = [...(account?.characters || [])];
  if (selectedCharacter && !characters.includes(selectedCharacter)) characters.unshift(selectedCharacter);

  autologinControls.setOptions('player', [{ value: '', label: 'No player selected' }, ...characters.map((character) => ({ value: character, label: character }))]);
  autologinControls.setValue('player', selectedCharacter || '');
}

export function renderAutologin() {
  renderCharacterPortrait();
  const autologin = state.autologin;
  const accounts = autologin?.accounts || [];
  const account = accounts.find((item) => item.username === autologin?.username) || accounts[0] || null;
  setPlayerOptions(account);

  autologinDetails.textContent = account ? `${account.username} · ${account.serverName || 'No server selected'} · Channel ${account.channel || 1}` : 'No account bound to this profile.';

  autologinControls.setValues({
    player: account?.selectedCharacter || '',
    enabled: Boolean(autologin?.enabled),
    hideOnStartClient: Boolean(autologin?.hideOnStartClient),
    trimClientMemory: Boolean(autologin?.trimClientMemory),
    startBot: Boolean(autologin?.startBot),
    enableLoginDelay: Boolean(autologin?.enableLoginDelay),
    loginDelay: autologin?.loginDelay ?? 3,
    enableStaticCaptcha: Boolean(autologin?.enableStaticCaptcha),
    staticCaptcha: autologin?.staticCaptcha || '',
    characterAutoSelect: Boolean(autologin?.characterAutoSelect),
    characterSelectMode: autologin?.characterAutoSelectHigher ? 'higher' : 'first'
  });

  const running = Boolean(findSessionForProfile(state.selectedProfile));
  autologinControls.setDisabled(running);
  autologinControls.setDisabled('player', running || !account);
  autologinControls.setDisabled('enabled', running || !account);
}

function queueAutologinSave() {
  const profile = state.selectedProfile;
  const account = (state.autologin?.accounts || []).find((item) => item.username === state.autologin?.username) || state.autologin?.accounts?.[0];
  if (!profile || !account) {
    setMessage('This profile has no bound account.');
    return Promise.resolve(false);
  }

  const values = autologinControls.values();
  const requestBody = {
    profile,
    username: account.username,
    character: values.player,
    enabled: values.enabled,
    hideOnStartClient: values.hideOnStartClient,
    trimClientMemory: values.trimClientMemory,
    startBot: values.startBot,
    enableLoginDelay: values.enableLoginDelay,
    loginDelay: values.loginDelay ?? 0,
    enableStaticCaptcha: values.enableStaticCaptcha,
    staticCaptcha: values.staticCaptcha,
    characterAutoSelect: values.characterAutoSelect,
    characterAutoSelectFirst: values.characterSelectMode !== 'higher',
    characterAutoSelectHigher: values.characterSelectMode === 'higher'
  };

  autologinSaveQueue = autologinSaveQueue.then(async () => {
    if (profile !== state.selectedProfile) return false;
    try {
      const updated = await withPathRepair(
        () => api('/v1/autologin', { method: 'PUT', body: JSON.stringify(requestBody) }),
        () => findClientForProfile(profile)
      );
      if (profile !== state.selectedProfile) return false;
      state.autologin = updated;
      return true;
    } catch (error) {
      setMessage(error.message);
      return false;
    }
  });
  return autologinSaveQueue;
}

export function initAutologin() {}
