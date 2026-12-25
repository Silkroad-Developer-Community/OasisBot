import { api, getProfileSyncTargets, saveProfileConfig } from '../api.js';
import { state, findSessionForProfile, isViewVisible } from '../state.js';
import { createRareGlow, createTextElement, isRareSoX, refreshIcons, setMessage, setRareEdgeUrl, setViewStatus } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';
import { showItemInfo } from '../ui/item-info.js';
import { attachItemTooltip } from '../ui/item-tooltip.js';
import { openItemContextMenu } from '../ui/item-context-menu.js';
import { createInitials } from '../ui/format.js';
import { createItemIconElement } from '../ui/item-icon.js';
import { renderLazyList } from '../ui/lazy-list.js';

const inventorySection = document.getElementById('inventory-section');
const inventoryTabs = document.getElementById('inventory-tabs');
const inventorySearch = document.getElementById('inventory-search');
const inventoryCapacity = document.getElementById('inventory-capacity');
const inventorySort = document.getElementById('inventory-sort');
const inventoryShopState = document.getElementById('inventory-shop-state');
const inventoryItems = document.getElementById('inventory-items');

const contextMenu = createContextMenu();

let inventoryConfig = null;
let inventoryState = null;
let configProfile = '';
let sessionRunning = false;
let stateError = '';
let selectedContainer = 'inventory';
let selectedKey = '';
let searchText = '';
let draggedItem = null;
let saveQueue = Promise.resolve();
let inventoryLazyList = null;

function normalizeConfig(raw) {
  const source = raw || {};
  return {
    autoSort: source.autoSort !== false,
    itemsAtTrainplace: [...new Set(Array.from(source.itemsAtTrainplace || [], (item) => String(item)).filter(Boolean))],
    autoUseAccordingToPurpose: [...new Set(Array.from(source.autoUseAccordingToPurpose || [], (item) => String(item)).filter(Boolean))]
  };
}

function queueSave() {
  const profile = state.selectedProfile;
  if (!profile || !inventoryConfig) return;
  const snapshot = JSON.parse(JSON.stringify(inventoryConfig));
  saveQueue = saveQueue.then(async () => {
    try {
      await saveProfileConfig(profile, 'inventory', snapshot);
    } catch (error) {
      setMessage(error.message);
    }
  });
}

function getContainers() {
  return Array.isArray(inventoryState?.containers) ? inventoryState.containers : [];
}

function getOpenShop() {
  const shop = inventoryState?.shop || inventoryState?.Shop;
  if (!shop || !(shop.open ?? shop.Open)) return null;
  return {
    code: String(shop.code ?? shop.Code ?? ''),
    name: String(shop.name ?? shop.Name ?? '')
  };
}

function renderShopState() {
  if (!inventoryShopState) return;
  const shop = getOpenShop();
  inventoryShopState.hidden = !shop;
  inventoryShopState.textContent = shop ? `Shop open: ${shop.name || shop.code}` : '';
  inventoryShopState.title = shop ? 'Right-click player inventory items to sell them.' : '';
}

function getSelectedContainer() {
  const containers = getContainers();
  return containers.find((item) => item.id === selectedContainer) || containers[0] || null;
}

function getSelectedItem() {
  if (!selectedKey) return null;
  const [containerId, slotText] = selectedKey.split(':');
  const container = getContainers().find((item) => item.id === containerId);
  if (!container) return null;
  const slot = Number(slotText);
  return (container.items || []).find((item) => Number(item.slot) === slot) || null;
}

function createItemIcon(item) {
  if (!state.selectedProfile || !item?.itemId) return createTextElement('span', 'inventory-icon-fallback', createInitials(item?.name));
  return createItemIconElement(item, {
    className: 'inventory-icon',
    fallbackClass: 'inventory-icon-fallback',
    fallbackText: createInitials(item?.name)
  });
}

function renderTabs() {
  inventoryTabs.replaceChildren();
  const containers = getContainers();
  if (!containers.length) {
    inventoryTabs.append(createTextElement('span', 'muted', 'No container data yet.'));
    return;
  }
  if (!containers.some((item) => item.id === selectedContainer)) selectedContainer = containers[0].id;
  for (const container of containers) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = `inventory-tab${container.id === selectedContainer ? ' active' : ''}${container.available === false ? ' unavailable' : ''}`;
    button.setAttribute('role', 'tab');
    button.setAttribute('aria-selected', String(container.id === selectedContainer));
    button.append(createTextElement('span', '', container.label || container.id));
    const count = (container.items || []).length;
    button.append(createTextElement('span', 'inventory-tab-count', `${count}`));
    button.addEventListener('click', () => {
      selectedContainer = container.id;
      selectedKey = '';
      renderInventory();
    });
    button.addEventListener('dragover', (event) => {
      if (!draggedItem || !canTransferBetweenContainers(draggedItem.containerId, container.id)) return;
      if (container.available === false || !sessionRunning) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = 'move';
      button.classList.add('drop-target');
    });
    button.addEventListener('dragleave', () => button.classList.remove('drop-target'));
    button.addEventListener('drop', (event) => {
      button.classList.remove('drop-target');
      if (!draggedItem || !canTransferBetweenContainers(draggedItem.containerId, container.id)) return;
      if (container.available === false || !sessionRunning) return;
      event.preventDefault();
      const payload = draggedItem;
      draggedItem = null;
      if (payload.containerId === 'inventory' && container.id === 'ability-pet') {
        void runAction('move-to-pet', { slot: payload.slot, destinationSlot: -1 }, 'inventory');
      } else if (payload.containerId === 'ability-pet' && container.id === 'inventory') {
        void runAction('move-from-pet', { slot: payload.slot, destinationSlot: -1 }, 'ability-pet');
      }
    });
    inventoryTabs.append(button);
  }
}

function renderCapacity() {
  const container = getSelectedContainer();
  if (!container || container.available === false) {
    inventoryCapacity.textContent = '';
    return;
  }
  inventoryCapacity.textContent = `${container.freeSlots} free / ${container.capacity} slots`;
}

const equippedSlotPositions = [6, 7, 0, 2, 1, 3, 4, 5, 9, 10, 11, 12];
const avatarSlotPositions = [0, 3, 1, 2, 4, null, null, { containerId: 'equipped', slot: 8 }];

const slotLabels = {
  equipped: {
    0: 'Head',
    1: 'Chest',
    2: 'Shoulder',
    3: 'Hands',
    4: 'Legs',
    5: 'Feet',
    6: 'Weapon',
    7: 'Shield / Ammo',
    8: 'Job suit',
    9: 'Earring',
    10: 'Necklace',
    11: 'Ring 1',
    12: 'Ring 2'
  },
  avatars: {
    0: 'Head piece',
    1: 'Chest',
    2: 'Avatar slot 2',
    3: 'Flag',
    4: 'Devil'
  }
};

function getGridLayout(container) {
  if (container.id === 'inventory') return { columns: 4, rows: 8 };
  if (container.id === 'storage' || container.id === 'guild-storage') {
    return { columns: 6, rows: 5, reversePages: true };
  }
  if (container.id === 'equipped') {
    return { columns: 2, rows: 6, positions: equippedSlotPositions };
  }
  if (container.id === 'avatars') {
    return { columns: 2, rows: 4, positions: avatarSlotPositions };
  }
  if (container.id === 'ability-pet') {
    return { columns: 7, rows: 4 };
  }
  const rows = Math.max(1, Math.ceil((Number(container.capacity) || 32) / 4));
  return { columns: 4, rows: Math.min(rows, 10) };
}

function getSlotLabel(sourceContainer, slot) {
  return slotLabels[sourceContainer?.id]?.[slot] || '';
}

function renderSlot(container, slot, item, sourceContainer, trainplace, purpose, placeholder = false) {
  const slotElement = document.createElement('div');
  const isEmpty = !item;
  slotElement.className = `inventory-slot${isEmpty ? ' empty' : ''}${placeholder ? ' placeholder' : ''}`;
  if (slot !== null && slot !== undefined) slotElement.dataset.slot = String(slot);
  if (sourceContainer?.id) slotElement.dataset.container = sourceContainer.id;
  slotElement.tabIndex = isEmpty || placeholder ? -1 : 0;
  const label = sourceContainer ? getSlotLabel(sourceContainer, slot) : '';
  if (item) {
    const key = `${sourceContainer.id}:${item.slot}`;
    if (key === selectedKey) slotElement.classList.add('selected');
    if (isRareSoX(item.rarityValue)) slotElement.classList.add('rare');
    slotElement.title = `${label ? `${label} · ` : ''}Slot ${item.slot} · ${item.name}${item.optLevel > 0 ? ` (+${item.optLevel})` : ''} · x${item.amount}`;
  } else if (!placeholder) {
    slotElement.title = label ? `Slot ${slot} · ${label}` : `Slot ${slot}`;
  }

  if (slot !== null && slot !== undefined) {
    slotElement.append(createTextElement('span', 'inventory-slot-number', String(slot)));
  }

  if (item) {
    slotElement.append(createItemIcon(item));
    const glow = createRareGlow(item.rarityValue);
    if (glow) slotElement.append(glow);
    if (item.optLevel > 0) {
      slotElement.append(createTextElement('span', 'inventory-slot-opt', `+${item.optLevel}`));
    }
    if (item.amount > 1 || !item.isStackable) {
      slotElement.append(createTextElement('span', 'inventory-slot-amount', `${item.amount}`));
    }
    const badges = document.createElement('div');
    badges.className = 'inventory-slot-badges';
    if (item.canUse && trainplace.has(item.codeName)) badges.append(createTextElement('span', 'inventory-badge', 'T'));
    if (item.canUse && purpose.has(item.codeName)) badges.append(createTextElement('span', 'inventory-badge', 'A'));
    if (badges.childElementCount > 0) slotElement.append(badges);
  }
  return slotElement;
}

function canDragContainer(containerId) {
  return containerId === 'inventory' || containerId === 'equipped' || containerId === 'ability-pet';
}

function canTransferBetweenContainers(sourceId, targetId) {
  return (sourceId === 'inventory' && targetId === 'ability-pet') || (sourceId === 'ability-pet' && targetId === 'inventory');
}

function attachSlotInteractions(slotElement, entry, container) {
  if (entry.placeholder) return;
  const sourceContainer = entry.sourceContainer;
  const slot = entry.slot;

  if (slot !== null && slot !== undefined) {
    slotElement.addEventListener('dragover', (event) => {
      if (!draggedItem) return;
      if (draggedItem.containerId !== sourceContainer.id) return;
      if (!canDragContainer(sourceContainer.id)) return;
      if (Number(draggedItem.slot) === Number(slot)) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = 'move';
      slotElement.classList.add('drag-over');
    });
    slotElement.addEventListener('dragleave', () => slotElement.classList.remove('drag-over'));
    slotElement.addEventListener('drop', (event) => {
      slotElement.classList.remove('drag-over');
      if (!draggedItem) return;
      if (draggedItem.containerId !== sourceContainer.id) return;
      if (!canDragContainer(sourceContainer.id)) return;
      event.preventDefault();
      const payload = draggedItem;
      draggedItem = null;
      if (Number(payload.slot) === Number(slot)) return;
      void runAction('move', {
        slot: payload.slot,
        destinationSlot: Number(slot),
        amount: Number(payload.amount) || 0
      });
    });
  }

  if (!entry.item) {
    slotElement.addEventListener('click', () => {
      if (!selectedKey) return;
      selectedKey = '';
      renderItems();
    });
    return;
  }

  const item = entry.item;
  const key = `${sourceContainer.id}:${item.slot}`;
  attachItemTooltip(slotElement, item);
  const select = () => {
    selectedKey = key;
    renderItems();
  };
  slotElement.addEventListener('click', select);
  slotElement.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      select();
    }
  });
  slotElement.addEventListener('contextmenu', (event) => {
    event.preventDefault();
    event.stopPropagation();
    selectedKey = key;
    renderItems();
    openItemMenu(event, item, sourceContainer);
  });

  if (canDragContainer(sourceContainer.id)) {
    slotElement.draggable = true;
    slotElement.addEventListener('dragstart', (event) => {
      if (!sessionRunning) {
        event.preventDefault();
        return;
      }
      draggedItem = {
        containerId: sourceContainer.id,
        slot: Number(item.slot),
        itemId: item.itemId,
        amount: Number(item.amount) || 0
      };
      if (event.dataTransfer) {
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', JSON.stringify(draggedItem));
      }
      slotElement.classList.add('dragging');
    });
    slotElement.addEventListener('dragend', () => {
      slotElement.classList.remove('dragging');
      draggedItem = null;
      for (const node of document.querySelectorAll('.inventory-slot.drag-over, .inventory-tab.drop-target')) {
        node.classList.remove('drag-over', 'drop-target');
      }
    });
  }
}

function renderItems() {
  inventoryItems.replaceChildren();
  const container = getSelectedContainer();
  if (!container) {
    inventoryItems.append(createTextElement('p', 'muted', sessionRunning ? 'Waiting for inventory data...' : 'Start a worker and log in to view inventory.'));
    return;
  }
  if (container.available === false) {
    inventoryItems.append(createTextElement('p', 'muted', `${container.label || container.id} is not open or not available.`));
    return;
  }

  const layout = getGridLayout(container);
  const pageSize = layout.columns * layout.rows;
  const capacity = Number(container.capacity) || pageSize;
  const pageCount = layout.positions ? 1 : Math.max(1, Math.ceil(capacity / pageSize));
  const firstSlot = Number.isFinite(Number(container.firstSlot)) ? Number(container.firstSlot) : 0;
  const trainplace = new Set(inventoryConfig?.itemsAtTrainplace || []);
  const purpose = new Set(inventoryConfig?.autoUseAccordingToPurpose || []);
  const query = searchText.trim().toLowerCase();
  const matchesQuery = (item) => {
    if (!query) return true;
    return (
      String(item.name || '')
        .toLowerCase()
        .includes(query) ||
      String(item.codeName || '')
        .toLowerCase()
        .includes(query)
    );
  };

  const pageOrder = [];
  if (layout.positions) pageOrder.push(0);
  else if (layout.reversePages) {
    for (let page = pageCount - 1; page >= 0; page--) pageOrder.push(page);
  } else {
    for (let page = 0; page < pageCount; page++) pageOrder.push(page);
  }

  const itemsBySlot = new Map();
  for (const item of container.items || []) itemsBySlot.set(Number(item.slot), item);

  const renderPage = (actualPage) => {
    const pageElement = document.createElement('div');
    pageElement.className = 'inventory-page';
    if (pageCount > 1) {
      pageElement.append(createTextElement('div', 'inventory-page-label', `Page ${actualPage + 1}`));
    }

    const grid = document.createElement('div');
    grid.className = 'inventory-grid';
    grid.style.setProperty('--inventory-columns', String(layout.columns));

    const entries = [];
    if (layout.positions) {
      for (const position of layout.positions) {
        if (position === null) {
          entries.push({ placeholder: true, slot: null, item: null, sourceContainer: container });
          continue;
        }
        const isObject = typeof position === 'object';
        const sourceContainer = isObject && position.containerId ? getContainers().find((item) => item.id === position.containerId) || container : container;
        const slot = isObject ? position.slot : position;
        const item = (sourceContainer.items || []).find((entry) => Number(entry.slot) === slot) || null;
        entries.push({ placeholder: false, slot, item: item && matchesQuery(item) ? item : null, sourceContainer });
      }
    } else {
      const pageStart = actualPage * pageSize;
      for (let index = 0; index < pageSize; index++) {
        const slotIndex = pageStart + index;
        const slot = firstSlot + slotIndex;
        let item = slotIndex < capacity ? itemsBySlot.get(slot) || null : null;
        if (item && !matchesQuery(item)) item = null;
        entries.push({ placeholder: slotIndex >= capacity, slot, item, sourceContainer: container });
      }
    }

    for (const entry of entries) {
      const slotElement = renderSlot(container, entry.slot, entry.item, entry.sourceContainer, trainplace, purpose, entry.placeholder);
      attachSlotInteractions(slotElement, entry, container);
      grid.append(slotElement);
    }

    pageElement.append(grid);
    return pageElement;
  };

  const pagesHost = document.createElement('div');
  pagesHost.className = 'inventory-pages';
  inventoryItems.append(pagesHost);
  inventoryLazyList?.disconnect();
  const sentinel = document.createElement('div');
  sentinel.className = 'lazy-list-sentinel';
  inventoryLazyList = renderLazyList({
    container: pagesHost,
    items: pageOrder,
    batchSize: 1,
    root: null,
    rootMargin: '350px',
    sentinel,
    renderItem: renderPage
  });
}

function renderInventory() {
  if (!state.selectedProfile) {
    inventorySection.hidden = true;
    setViewStatus('inventory', '');
    return;
  }

  inventorySection.hidden = false;
  let statusText;
  if (!inventoryConfig) {
    statusText = 'Loading inventory settings...';
  } else if (!sessionRunning) {
    statusText = `Editing inventory settings for ${state.selectedProfile}. Start a worker to view live containers.`;
  } else if (stateError) {
    statusText = stateError;
  } else {
    const character = inventoryState?.character ? `${inventoryState.character}${inventoryState.level ? ` · Level ${inventoryState.level}` : ''}` : state.selectedProfile;
    statusText = `Live inventory for ${character}.`;
  }
  setViewStatus('inventory', statusText);

  renderTabs();
  renderCapacity();
  renderShopState();
  renderItems();

  const container = getSelectedContainer();
  inventorySort.disabled = selectedContainer !== 'inventory' || !sessionRunning || !container || container.available === false;
  refreshIcons();
}

function toggleConfigItem(key, codeName) {
  if (!inventoryConfig || !codeName) return;
  const values = inventoryConfig[key] || [];
  const index = values.indexOf(codeName);
  if (index >= 0) values.splice(index, 1);
  else values.push(codeName);
  inventoryConfig[key] = values;
  renderInventory();
  queueSave();
}

async function runAction(action, payload = {}, container = selectedContainer) {
  const profile = state.selectedProfile;
  if (!profile) return;
  try {
    await api(`/v1/profiles/${encodeURIComponent(profile)}/inventory/action`, {
      method: 'POST',
      body: JSON.stringify({ action, container, ...payload })
    });
    window.dispatchEvent(new CustomEvent('inventory-changed', { detail: { profile } }));
    await refreshInventory();
  } catch (error) {
    setMessage(error.message);
  }
}

async function sortInventory() {
  const profile = state.selectedProfile;
  if (!profile) return;
  const targets = getProfileSyncTargets(profile).filter((target) => target.toLowerCase() === profile.toLowerCase() || findSessionForProfile(target));
  const errors = [];
  for (const target of targets) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(target)}/inventory/action`, {
        method: 'POST',
        body: JSON.stringify({ action: 'sort', container: 'inventory' })
      });
    } catch (error) {
      errors.push(`${target}: ${error.message}`);
    }
  }
  if (errors.length < targets.length) window.dispatchEvent(new CustomEvent('inventory-changed', { detail: { profile } }));
  await refreshInventory();
  if (errors.length) setMessage(`Inventory sort failed for ${errors.join('; ')}`);
}

function openItemMenu(event, item, container) {
  const shop = getOpenShop();
  openItemContextMenu(event, {
    item,
    profile: state.selectedProfile,
    container: container?.id || 'inventory',
    shopOpen: Boolean(shop),
    shopName: shop?.name || shop?.code || ''
  });
}

export async function refreshInventory() {
  const profile = state.selectedProfile;
  if (!profile) {
    inventoryConfig = null;
    inventoryState = null;
    configProfile = '';
    sessionRunning = false;
    stateError = '';
    renderInventory();
    return;
  }

  setRareEdgeUrl(profile);
  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/inventory`);
    if (profile !== state.selectedProfile) return;
    if (!inventoryConfig || configProfile.toLowerCase() !== profile.toLowerCase()) {
      inventoryConfig = normalizeConfig(data.config);
      configProfile = profile;
      selectedContainer = 'inventory';
      selectedKey = '';
    }
    sessionRunning = Boolean(data.sessionRunning);
    inventoryState = data.state || null;
    stateError = data.stateError || '';
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    sessionRunning = false;
    inventoryState = null;
    stateError = error.message;
  }
  renderInventory();
}

export function initInventory() {
  window.addEventListener('inventory-changed', () => {
    if (isViewVisible('inventory')) void refreshInventory();
  });
  inventorySearch.addEventListener('input', () => {
    searchText = inventorySearch.value;
    renderItems();
  });
  inventorySort.addEventListener('click', () => {
    void sortInventory();
  });
}
