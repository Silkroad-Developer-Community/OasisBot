import { state } from '../state.js';
import { createInitials } from './format.js';
import { getItemIconUrl } from './item-info-service.js';

export function createItemIconElement(itemOrId, { profile = state.selectedProfile, className = 'item-icon', fallbackClass = 'item-icon-fallback', fallbackText = '', alt = '' } = {}) {
  const itemId = typeof itemOrId === 'object' ? (itemOrId?.itemId ?? itemOrId?.ItemId ?? itemOrId?.id ?? itemOrId?.Id) : itemOrId;
  const url = getItemIconUrl(profile, Number(itemId || 0));
  if (!url) return document.createElement('span');
  const image = document.createElement('img');
  image.className = className;
  image.alt = alt;
  image.draggable = false;
  image.loading = 'lazy';
  image.src = url;
  image.addEventListener('error', () => {
    if (!image.parentNode) return;
    const fallback = document.createElement('span');
    fallback.className = fallbackClass;
    fallback.textContent = fallbackText || createInitials(typeof itemOrId === 'object' ? (itemOrId?.name || itemOrId?.codeName) : '');
    image.replaceWith(fallback);
  });
  return image;
}
