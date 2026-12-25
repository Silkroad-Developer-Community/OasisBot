import { state } from '../state.js';
import { createInitials } from './format.js';
import { getCachedPortraitUrl, loadPortraitUrl } from './portrait-cache.js';

export function getPlayerPortraitUrl(player, profile = state.selectedProfile) {
  if (!profile || !player?.portrait) return '';
  return getCachedPortraitUrl(profile, player.portrait);
}

export function createPlayerAvatar(player, { className = 'party-player-portrait', profile = state.selectedProfile, showRace = true, onContextMenu = null } = {}) {
  const box = document.createElement('span');
  box.className = className;
  const portraitUrl = player?.portrait ? getCachedPortraitUrl(profile, player.portrait) : '';
  if (player?.portrait) {
    const image = document.createElement('img');
    image.src = portraitUrl;
    image.alt = '';
    image.draggable = false;
    image.loading = 'lazy';
    image.addEventListener('error', () => {
      if (image.parentNode) image.replaceWith(document.createTextNode(createInitials(player?.name)));
    });
    box.append(image);
    if (!portraitUrl) {
      void loadPortraitUrl(profile, player.portrait)
        .then((url) => {
          if (image.isConnected) image.src = url;
        })
        .catch(() => {
          if (image.parentNode) image.replaceWith(document.createTextNode(createInitials(player?.name)));
        });
    }
  } else {
    const icon = document.createElement('i');
    icon.setAttribute('data-lucide', 'user-round');
    icon.setAttribute('aria-hidden', 'true');
    box.append(icon);
  }
  if (showRace && player?.race) {
    const race = String(player.race);
    const code = /^ch/i.test(race) ? 'CH' : /^eu/i.test(race) ? 'EU' : '';
    if (code) {
      const badge = document.createElement('span');
      badge.className = 'party-player-race';
      badge.textContent = code;
      box.append(badge);
    }
  }
  if (typeof onContextMenu === 'function') {
    box.addEventListener('contextmenu', (event) => {
      event.preventDefault();
      event.stopPropagation();
      onContextMenu(event, player);
    });
  }
  return box;
}
