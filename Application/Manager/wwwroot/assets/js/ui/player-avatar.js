import { state } from '../state.js';
import { createInitials } from './format.js';

export function getPlayerPortraitUrl(player, profile = state.selectedProfile) {
  if (!profile || !player?.portrait) return '';
  return `/v1/profiles/${encodeURIComponent(profile)}/character-portrait/${encodeURIComponent(player.portrait)}`;
}

export function createPlayerAvatar(player, { className = 'party-player-portrait', profile = state.selectedProfile, showRace = true, onContextMenu = null } = {}) {
  const box = document.createElement('span');
  box.className = className;
  const url = getPlayerPortraitUrl(player, profile);
  if (url) {
    const image = document.createElement('img');
    image.src = url;
    image.alt = '';
    image.draggable = false;
    image.loading = 'lazy';
    image.addEventListener('error', () => {
      if (image.parentNode) image.replaceWith(document.createTextNode(createInitials(player?.name)));
    });
    box.append(image);
  } else if (player?.portrait) {
    box.textContent = createInitials(player.name);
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
