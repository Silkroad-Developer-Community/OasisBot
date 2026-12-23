import { api } from '../api.js';
import { state } from '../state.js';

const infoCache = new Map();

export function getItemId(item) {
  return Number(item?.itemId ?? item?.ItemId ?? item?.id ?? item?.Id ?? 0);
}

export function getItemIconUrl(profile, itemId) {
  if (!profile || !itemId) return '';
  return `/v1/profiles/${encodeURIComponent(profile)}/inventory/icon/${encodeURIComponent(itemId)}`;
}

export function buildItemInfoPayload(item) {
  const payload = {};
  if (item?.slot !== undefined) payload.slot = Number(item.slot);
  if (item?.amount !== undefined) payload.amount = Number(item.amount);
  if (item?.optLevel !== undefined) payload.optLevel = Number(item.optLevel);
  else if (item?.plus !== undefined) payload.optLevel = Number(item.plus);
  if (typeof item?.variance !== 'undefined' && item.variance !== null && item.variance !== '') {
    payload.attributes = String(item.variance);
  } else if (typeof item?.attributes === 'string' || typeof item?.attributes === 'number') {
    payload.attributes = String(item.attributes);
  }
  if (item?.durability !== undefined) payload.durability = Number(item.durability);
  if (Array.isArray(item?.magicOptions)) {
    payload.magicOptions = item.magicOptions
      .map((option) => ({
        id: Number(option?.id ?? option?.Id ?? 0),
        value: Number(option?.value ?? option?.Value ?? 0)
      }))
      .filter((option) => option.id !== 0);
  }
  if (Array.isArray(item?.bindingOptions)) {
    payload.bindingOptions = item.bindingOptions
      .map((option) => ({
        type: Number(option?.type ?? option?.Type ?? 0),
        slot: Number(option?.slot ?? option?.Slot ?? 0),
        id: Number(option?.id ?? option?.Id ?? 0),
        value: Number(option?.value ?? option?.Value ?? 0)
      }))
      .filter((option) => option.id !== 0);
  }
  return payload;
}

export async function fetchItemInfo(profile = state.selectedProfile, itemOrId, instance = null) {
  const item = typeof itemOrId === 'object' ? itemOrId : { itemId: itemOrId };
  const itemId = getItemId(item);
  if (!profile || !itemId) throw new Error('A valid item is required.');
  const payload = instance ? { ...buildItemInfoPayload(instance), ...instance } : buildItemInfoPayload(item);
  const key = `${profile}:${itemId}:${JSON.stringify(payload)}`;
  if (infoCache.has(key)) return infoCache.get(key);
  const info = await api(
    `/v1/profiles/${encodeURIComponent(profile)}/items/info/${encodeURIComponent(itemId)}`,
    {
      method: 'POST',
      body: JSON.stringify(payload)
    }
  );
  if (infoCache.size > 300) infoCache.clear();
  infoCache.set(key, info);
  return info;
}
