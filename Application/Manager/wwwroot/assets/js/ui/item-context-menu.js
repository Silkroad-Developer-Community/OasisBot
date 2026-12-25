import { api, getProfileSyncTargets, saveProfileConfig } from '../api.js';
import { state, findSessionForProfile } from '../state.js';
import { createContextMenu } from './context-menu.js';
import { refreshIcons, setMessage } from './dom.js';
import { showItemInfo } from './item-info.js';
import { getItemId } from './item-info-service.js';
import { switchView } from '../views/navigation.js';

const contextMenu = createContextMenu();

function isSessionRunning(profile) {
  return Boolean(findSessionForProfile(profile));
}

async function runInventoryAction(profile, action, payload = {}) {
  try {
    await api(`/v1/profiles/${encodeURIComponent(profile)}/inventory/action`, {
      method: 'POST',
      body: JSON.stringify({ action, ...payload })
    });
    window.dispatchEvent(new CustomEvent('inventory-changed', { detail: { profile } }));
  } catch (error) {
    setMessage(error.message || 'Inventory action failed.');
  }
}

async function useInventoryItem(profile, itemId) {
  if (!profile || !itemId) return;
  const targets = getProfileSyncTargets(profile).filter(
    (target) => target.toLowerCase() === profile.toLowerCase() || isSessionRunning(target)
  );
  const errors = [];
  let succeeded = 0;
  for (const target of targets) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(target)}/inventory/action`, {
        method: 'POST',
        body: JSON.stringify({ action: 'use-item', container: 'inventory', itemId })
      });
      succeeded += 1;
    } catch (error) {
      errors.push(`${target}: ${error.message}`);
    }
  }
  if (succeeded > 0) window.dispatchEvent(new CustomEvent('inventory-changed', { detail: { profile } }));
  if (errors.length) setMessage(`Item use failed for ${errors.join('; ')}`);
}

async function toggleInventoryConfig(profile, key, codeName) {
  if (!profile || !codeName) return;
  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/inventory`);
    const config = data?.config || {};
    const list = Array.isArray(config[key]) ? [...config[key]] : [];
    const index = list.findIndex((item) => String(item).toLowerCase() === String(codeName).toLowerCase());
    if (index >= 0) list.splice(index, 1);
    else list.push(codeName);
    config[key] = list;
    await saveProfileConfig(profile, 'inventory', config);
  } catch (error) {
    setMessage(error.message || 'Could not update inventory settings.');
  }
}

function canUseItem(item) {
  return item?.canUse ?? item?.CanUse ?? true;
}
function canDropItem(item) {
  return item?.canDrop ?? item?.CanDrop ?? true;
}
function canEquipItem(item) {
  return item?.canEquip ?? item?.CanEquip ?? false;
}
function canSellItem(item) {
  return item?.canSell ?? item?.CanSell ?? !(item?.isGold || item?.IsGold);
}
function isReverseScrollItem(item) {
  return Boolean(item?.isReverseScroll ?? item?.IsReverseScroll);
}

function openReverseScrollPointOnMap(profile) {
  if (!profile || profile.toLowerCase() !== (state.selectedProfile || '').toLowerCase()) return;
  switchView('map');
  window.dispatchEvent(
    new CustomEvent('reverse-scroll-point-selection', {
      detail: { profile }
    })
  );
}

export function openItemContextMenu(event, { item, profile = state.selectedProfile, container = 'inventory', extraActions = [], shopOpen = false, shopName = '' } = {}) {
  event?.preventDefault?.();
  event?.stopPropagation?.();
  const itemId = getItemId(item);
  const running = isSessionRunning(profile);
  const slot = Number(item?.slot ?? item?.Slot ?? -1);
  const hasSlot = Number.isFinite(slot) && slot >= 0;
  const infoItems = itemId
    ? [
        {
          label: 'Info',
          icon: 'info',
          action: () => showItemInfo(itemId, item, profile)
        }
      ]
    : [];
  const items = [
    ...extraActions,
    ...(extraActions.length && infoItems.length ? [{ separator: true }] : []),
    ...infoItems
  ];

  if (profile && hasSlot) {
    if (items.length) items.push({ separator: true });
    if (container === 'inventory') {
      items.push({
        label: 'Use',
        icon: 'play',
        disabled: !running || !canUseItem(item) || !itemId,
        action: () => void useInventoryItem(profile, itemId)
      });
      if (running && shopOpen && canSellItem(item)) {
        const amount = Math.max(1, Math.trunc(Number(item?.amount ?? item?.Amount ?? 1)));
        if (amount > 1) {
          const sellMenu = [
            {
              label: 'Sell 1',
              icon: 'coins',
              action: () => void runInventoryAction(profile, 'sell', { container: 'inventory', slot, amount: 1 })
            }
          ];
          if (amount > 10) {
            sellMenu.push({
              label: 'Sell 10',
              icon: 'coins',
              action: () => void runInventoryAction(profile, 'sell', { container: 'inventory', slot, amount: 10 })
            });
          }
          sellMenu.push({
            label: `Sell all (x${amount})`,
            icon: 'coins',
            action: () => void runInventoryAction(profile, 'sell', { container: 'inventory', slot, amount })
          });
          items.push({
            label: 'Sell',
            icon: 'coins',
            detail: shopName || `x${amount}`,
            submenu: sellMenu
          });
        } else {
          items.push({
            label: 'Sell',
            icon: 'coins',
            detail: shopName,
            action: () => void runInventoryAction(profile, 'sell', { container: 'inventory', slot, amount: 1 })
          });
        }
      }
      if (isReverseScrollItem(item)) {
        items.push({
          label: 'Use reverse scroll',
          icon: 'map',
          disabled: !running || !canUseItem(item),
          submenu: [
            {
              label: 'Recall point',
              icon: 'map-pin',
              action: () =>
                void runInventoryAction(profile, 'use-reverse-scroll', {
                  container: 'inventory',
                  slot,
                  mode: 2
                })
            },
            {
              label: 'Last death point',
              icon: 'flag',
              action: () =>
                void runInventoryAction(profile, 'use-reverse-scroll', {
                  container: 'inventory',
                  slot,
                  mode: 3
                })
            },
            {
              label: 'Specified point…',
              icon: 'map',
              action: () => openReverseScrollPointOnMap(profile)
            }
          ]
        });
      }
      items.push({
        label: 'Move to pet storage',
        icon: 'move',
        disabled: !running,
        action: () => void runInventoryAction(profile, 'move-to-pet', { container: 'inventory', slot, destinationSlot: -1 })
      });
      items.push({
        label: 'Equip',
        icon: 'shield',
        disabled: !running || !canEquipItem(item),
        action: () => void runInventoryAction(profile, 'equip', { container: 'inventory', slot })
      });
      items.push({
        label: 'Drop',
        icon: 'trash-2',
        danger: true,
        disabled: !running || !canDropItem(item),
        action: () => {
          if (!window.confirm(`Drop "${item.name || itemId}" (x${item.amount || 1})?`)) return;
          void runInventoryAction(profile, 'drop', { container: 'inventory', slot });
        }
      });
      const codeName = item?.codeName || item?.CodeName || '';
      if (codeName) {
        items.push({ separator: true });
        items.push({
          label: 'Use at training place',
          icon: 'pill',
          disabled: !running || !canUseItem(item),
          action: () => void toggleInventoryConfig(profile, 'itemsAtTrainplace', codeName)
        });
        items.push({
          label: 'Auto use according to purpose',
          icon: 'sparkles',
          disabled: !running || !canUseItem(item),
          action: () => void toggleInventoryConfig(profile, 'autoUseAccordingToPurpose', codeName)
        });
      }
    } else if (container === 'equipped') {
      items.push({
        label: 'Unequip',
        icon: 'archive',
        disabled: !running,
        action: () => void runInventoryAction(profile, 'unequip', { container: 'equipped', slot })
      });
    } else if (container === 'ability-pet') {
      items.push({
        label: 'Withdraw',
        icon: 'archive',
        disabled: !running,
        action: () => void runInventoryAction(profile, 'move-from-pet', { container: 'ability-pet', slot, destinationSlot: -1 })
      });
    }
  }

  if (!items.length) {
    items.push({ label: 'No item actions available', icon: 'info', disabled: true, action: () => {} });
  }
  contextMenu.show(event.clientX, event.clientY, items);
  refreshIcons();
}
