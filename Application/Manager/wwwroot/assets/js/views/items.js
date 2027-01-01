import { api, saveProfileConfig } from '../api.js';
import { state } from '../state.js';
import { createRareGlow, createTextElement, isRareSoX, refreshIcons, setMessage, setRareEdgeUrl, setViewStatus } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';
import { showItemInfo } from '../ui/item-info.js';
import { attachItemTooltip } from '../ui/item-tooltip.js';
import { openItemContextMenu } from '../ui/item-context-menu.js';
import { createInitials } from '../ui/format.js';
import { renderLazyList } from '../ui/lazy-list.js';

const itemsSection = document.getElementById('items-section');
const pickupInputs = Array.from(document.querySelectorAll('[data-items-pickup]'));
const shoppingInputs = Array.from(document.querySelectorAll('[data-items-shopping]'));
const shoppingGroupsHost = document.getElementById('items-shopping-groups');
const shopGroupSelect = document.getElementById('items-shop-group');
const shopTabSelect = document.getElementById('items-shop-tab');
const shopSearchInput = document.getElementById('items-shop-search');
const shopStatus = document.getElementById('items-shop-status');
const shopGoodsHost = document.getElementById('items-shop-goods');
const searchQueryInput = document.getElementById('items-search-query');
const genderSelect = document.getElementById('items-filter-gender');
const degreeFromInput = document.getElementById('items-filter-degree-from');
const degreeToInput = document.getElementById('items-filter-degree-to');
const rareOnlyCheckbox = document.getElementById('items-filter-rare');
const categoryInputs = Array.from(document.querySelectorAll('[data-items-category]'));
const levelFromInput = document.getElementById('items-filter-level-from');
const levelToInput = document.getElementById('items-filter-level-to');
const cashSelect = document.getElementById('items-filter-cash');
const weaponTypeInputs = Array.from(document.querySelectorAll('[data-items-weapon-type]'));
const armorRaceInputs = Array.from(document.querySelectorAll('[data-items-armor-race]'));
const armorStyleInputs = Array.from(document.querySelectorAll('[data-items-armor-style]'));
const armorPartInputs = Array.from(document.querySelectorAll('[data-items-armor-part]'));
const shieldRaceInputs = Array.from(document.querySelectorAll('[data-items-shield-race]'));
const accessoryTypeInputs = Array.from(document.querySelectorAll('[data-items-accessory-type]'));
const accessoryRaceInputs = Array.from(document.querySelectorAll('[data-items-accessory-race]'));
const searchButton = document.getElementById('items-search-button');
const filterBody = document.getElementById('items-filter-body');
const filterStatus = document.getElementById('items-filter-status');
const selectAllCheckbox = document.getElementById('items-filter-select-all');
const contextMenu = createContextMenu();

const shoppingGroupDefinitions = [
  ['potionGroup', 'Potions'],
  ['stableGroup', 'Stable keeper'],
  ['protectorGroup', 'Protector'],
  ['weaponGroup', 'Weapon trader'],
  ['accessoryGroup', 'Accessory trader'],
  ['otherGroup', 'Other NPC']
];

let itemsConfig = null;
let configProfile = '';
let sessionRunning = false;
let saveQueue = Promise.resolve();
let shoppingGroups = {};
let shopCatalog = { available: false, error: '', groups: [] };
let selectedShopGroupId = '';
let selectedShopTabId = '';
let shopSearchText = '';
let searchState = { available: false, total: 0, items: [], error: '' };
let selectedCodes = new Set();
let shopCatalogProfile = '';
let shopCatalogLoaded = false;
let shopCatalogRequestId = 0;
let shopCatalogLoadingStarted = false;
let shopCatalogLazyList = null;
let filterLazyList = null;

function normalizeGroupEntries(values) {
  const result = [];
  for (const raw of values || []) {
    if (!raw || typeof raw !== 'object') continue;
    const codeName = String(raw.codeName ?? raw.CodeName ?? '').trim();
    const amount = Math.trunc(Number(raw.amount ?? raw.Amount));
    if (!codeName || !Number.isFinite(amount) || amount <= 0) continue;
    result.push({ codeName, amount });
  }
  return result;
}

function normalizePickupEntries(values) {
  const result = [];
  const seen = new Set();
  for (const raw of values || []) {
    if (!raw || typeof raw !== 'object') continue;
    const codeName = String(raw.codeName ?? raw.CodeName ?? '').trim();
    const key = codeName.toLowerCase();
    if (!codeName || seen.has(key)) continue;
    seen.add(key);
    result.push({ codeName, pickOnlyChar: Boolean(raw.pickOnlyChar ?? raw.PickOnlyChar) });
  }
  return result;
}

function normalizeConfig(raw) {
  const source = raw || {};
  const pickup = source.pickup || {};
  const shopping = source.shopping || {};
  return {
    pickup: {
      pickupGold: pickup.pickupGold !== false,
      pickupRareItems: pickup.pickupRareItems !== false,
      pickupBlueItems: pickup.pickupBlueItems !== false,
      pickupQuestItems: pickup.pickupQuestItems !== false,
      pickupAnyEquips: pickup.pickupAnyEquips !== false,
      pickupEverything: Boolean(pickup.pickupEverything),
      pickupWhileBotting: Boolean(pickup.pickupWhileBotting),
      pickupWhileAttacking: Boolean(pickup.pickupWhileAttacking),
      pickupInBerzerk: Boolean(pickup.pickupInBerzerk),
      justPickMyItems: Boolean(pickup.justPickMyItems),
      useAbilityPet: pickup.useAbilityPet !== false
    },
    shopping: {
      enabled: shopping.enabled !== false,
      repairGear: shopping.repairGear !== false,
      sellPetItems: shopping.sellPetItems !== false,
      storePetItems: shopping.storePetItems !== false,
      retrieveHpPotions: Boolean(shopping.retrieveHpPotions),
      retrieveMpPotions: Boolean(shopping.retrieveMpPotions),
      retrieveGrains: Boolean(shopping.retrieveGrains),
      retrieveArrows: Boolean(shopping.retrieveArrows),
      retrieveBolts: Boolean(shopping.retrieveBolts),
      sellList: [...new Set(Array.from(shopping.sellList || [], (item) => String(item)).filter(Boolean))],
      storeList: [...new Set(Array.from(shopping.storeList || [], (item) => String(item)).filter(Boolean))],
      pickupList: normalizePickupEntries(shopping.pickupList),
      potionGroup: normalizeGroupEntries(shopping.potionGroup),
      stableGroup: normalizeGroupEntries(shopping.stableGroup),
      protectorGroup: normalizeGroupEntries(shopping.protectorGroup),
      weaponGroup: normalizeGroupEntries(shopping.weaponGroup),
      accessoryGroup: normalizeGroupEntries(shopping.accessoryGroup),
      otherGroup: normalizeGroupEntries(shopping.otherGroup)
    }
  };
}

function parseGroupEntries(values) {
  return normalizeGroupEntries(values).map((entry) => ({ ...entry }));
}

function hydrateShoppingGroups() {
  shoppingGroups = {};
  for (const [key] of shoppingGroupDefinitions) {
    shoppingGroups[key] = parseGroupEntries(itemsConfig?.shopping?.[key]);
  }
}

function buildSnapshot() {
  const snapshot = JSON.parse(JSON.stringify(itemsConfig));
  for (const [key] of shoppingGroupDefinitions) {
    const entries = shoppingGroups[key] || [];
    snapshot.shopping[key] = entries.map((entry) => ({ codeName: String(entry.codeName || '').trim(), amount: Math.trunc(Number(entry.amount) || 0) })).filter((entry) => entry.codeName && entry.amount > 0);
  }
  return snapshot;
}

function queueSave() {
  const profile = state.selectedProfile;
  if (!profile || !itemsConfig) return;
  const snapshot = buildSnapshot();
  saveQueue = saveQueue.then(async () => {
    try {
      await saveProfileConfig(profile, 'items', snapshot);
    } catch (error) {
      setMessage(error.message);
    }
  });
}

function openItemInfoMenu(event, itemId) {
  if (!itemId) return;
  openItemContextMenu(event, {
    item: { itemId },
    profile: state.selectedProfile,
    container: 'reference'
  });
}

const categoryToGroupKey = {
  potion: 'potionGroup',
  stable: 'stableGroup',
  protector: 'protectorGroup',
  weapon: 'weaponGroup',
  accessory: 'accessoryGroup',
  other: 'otherGroup'
};

function renderSettings() {
  for (const input of pickupInputs) {
    input.checked = Boolean(itemsConfig?.pickup?.[input.dataset.itemsPickup]);
    input.disabled = !itemsConfig;
  }
  for (const input of shoppingInputs) {
    input.checked = Boolean(itemsConfig?.shopping?.[input.dataset.itemsShopping]);
    input.disabled = !itemsConfig;
  }
  renderShoppingGroups();
  renderShopCatalog();
}

function buildCatalogItemsByPackage() {
  const map = new Map();
  for (const group of shopCatalog?.groups || []) {
    for (const tab of group.tabs || []) {
      for (const item of tab.items || []) {
        if (item.packageCodeName && !map.has(item.packageCodeName)) map.set(item.packageCodeName, item);
      }
    }
  }
  return map;
}

function findShoppingEntry(packageCodeName) {
  const key = String(packageCodeName || '').toLowerCase();
  if (!key) return null;
  for (const [groupKey] of shoppingGroupDefinitions) {
    const entries = shoppingGroups[groupKey] || [];
    const index = entries.findIndex((entry) => String(entry.codeName || '').toLowerCase() === key);
    if (index >= 0) return { key: groupKey, index, entry: entries[index] };
  }
  return null;
}

function getShoppingQuantity(packageCodeName) {
  return findShoppingEntry(packageCodeName)?.entry.amount || 0;
}

function getItemMaxStack(packageCodeName, catalogMap = buildCatalogItemsByPackage()) {
  const maxStack = Math.trunc(Number(catalogMap.get(packageCodeName)?.maxStack) || 1);
  return maxStack > 1 ? maxStack : 1;
}

function splitQuantity(quantity, maxStack) {
  const total = Math.max(0, Math.trunc(Number(quantity) || 0));
  const stackSize = Math.max(1, Math.trunc(Number(maxStack) || 1));
  return {
    stacks: Math.floor(total / stackSize),
    remainder: total % stackSize
  };
}

function setShoppingQuantity(packageCodeName, amount, category) {
  if (!packageCodeName) return;
  const quantity = Math.max(0, Math.trunc(Number(amount) || 0));
  const existing = findShoppingEntry(packageCodeName);
  for (const [groupKey] of shoppingGroupDefinitions) {
    const entries = shoppingGroups[groupKey] || [];
    for (let index = entries.length - 1; index >= 0; index--) {
      if (String(entries[index].codeName || '').toLowerCase() === packageCodeName.toLowerCase()) entries.splice(index, 1);
    }
  }
  if (quantity > 0) {
    let targetKey = categoryToGroupKey[category] || existing?.key || 'potionGroup';
    if (!shoppingGroups[targetKey]) shoppingGroups[targetKey] = [];
    shoppingGroups[targetKey].push({ codeName: packageCodeName, amount: quantity });
  }
  queueSave();
}

function renderShoppingGroups() {
  shoppingGroupsHost.replaceChildren();
  if (!itemsConfig) return;
  const catalogMap = buildCatalogItemsByPackage();

  for (const [key, label] of shoppingGroupDefinitions) {
    const group = document.createElement('div');
    group.className = 'items-shopping-group';
    const header = document.createElement('div');
    header.className = 'items-shopping-group-header';
    const entries = shoppingGroups[key] || [];
    header.append(createTextElement('strong', '', `${label} (${entries.length})`));
    group.append(header);

    if (!entries.length) {
      group.append(createTextElement('p', 'muted inventory-empty-list', 'No entries.'));
    }
    entries.forEach((entry, index) => {
      const row = document.createElement('div');
      row.className = 'items-shopping-entry';
      const itemInfo = catalogMap.get(entry.codeName);
      const iconWrap = document.createElement('span');
      iconWrap.className = 'items-shopping-icon-wrap';
      if (itemInfo?.itemId) {
        const icon = document.createElement('img');
        icon.className = 'items-shopping-icon';
        icon.alt = '';
        icon.loading = 'lazy';
        icon.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/inventory/icon/${itemInfo.itemId}`;
        icon.addEventListener('error', () => {
          if (icon.parentNode) {
            icon.replaceWith(createTextElement('span', 'items-shopping-icon-fallback', createInitials(itemInfo.name)));
          }
        });
        iconWrap.append(icon);
      } else {
        iconWrap.append(createTextElement('span', 'items-shopping-icon-fallback', createInitials(itemInfo?.name || entry.codeName)));
      }
      const shoppingGlow = createRareGlow(itemInfo?.rarity);
      if (shoppingGlow) iconWrap.append(shoppingGlow);
      const name = createTextElement('span', 'items-shopping-name', itemInfo?.name || entry.codeName);
      name.title = entry.codeName;
      const maxStack = getItemMaxStack(entry.codeName, catalogMap);
      const remainderMax = maxStack > 1 ? maxStack - 1 : 0;
      const split = splitQuantity(entry.amount, maxStack);
      const amounts = document.createElement('div');
      amounts.className = 'items-shopping-amounts';

      const stackLabel = document.createElement('label');
      stackLabel.className = 'items-shopping-amount';
      stackLabel.title = 'Number of full stacks';
      stackLabel.append(createTextElement('span', 'items-amount-label', 'Stacks'));
      const stackInput = document.createElement('input');
      stackInput.type = 'number';
      stackInput.min = '0';
      stackInput.step = '1';
      stackInput.value = String(split.stacks);
      stackInput.setAttribute('aria-label', `${label} stacks`);
      stackLabel.append(stackInput);

      const amountLabel = document.createElement('label');
      amountLabel.className = 'items-shopping-amount';
      amountLabel.title = maxStack > 1 ? `Quantity below one stack (0-${remainderMax})` : 'Single items cannot have a partial stack quantity';
      amountLabel.append(createTextElement('span', 'items-amount-label', 'Qty'));
      const amountInput = document.createElement('input');
      amountInput.type = 'number';
      amountInput.min = '0';
      amountInput.max = String(remainderMax);
      amountInput.step = '1';
      amountInput.value = String(split.remainder);
      amountInput.disabled = remainderMax === 0;
      amountInput.setAttribute('aria-label', `${label} quantity below one stack`);
      amountLabel.append(amountInput);

      const commitAmount = () => {
        const stacks = Math.max(0, Math.trunc(Number(stackInput.value) || 0));
        const remainder = Math.max(0, Math.min(remainderMax, Math.trunc(Number(amountInput.value) || 0)));
        stackInput.value = String(stacks);
        amountInput.value = String(remainder);
        const quantity = stacks * maxStack + remainder;
        if (quantity <= 0) {
          entry.amount = 1;
          stackInput.value = String(maxStack > 1 ? 0 : 1);
          amountInput.value = String(maxStack > 1 ? 1 : 0);
        } else {
          entry.amount = quantity;
        }
        queueSave();
        renderShopCatalog();
      };
      stackInput.addEventListener('change', commitAmount);
      amountInput.addEventListener('change', commitAmount);
      amounts.append(stackLabel, amountLabel);

      const removeButton = document.createElement('button');
      removeButton.type = 'button';
      removeButton.title = 'Remove entry';
      removeButton.setAttribute('aria-label', 'Remove entry');
      removeButton.textContent = '×';
      removeButton.addEventListener('click', () => {
        shoppingGroups[key].splice(index, 1);
        queueSave();
        renderShoppingGroups();
        renderShopCatalog();
      });
      row.addEventListener('contextmenu', (event) => openItemInfoMenu(event, itemInfo?.itemId));
      if (itemInfo?.itemId) attachItemTooltip(row, { itemId: itemInfo.itemId, amount: entry.amount }, () => state.selectedProfile);
      row.append(iconWrap, name, amounts, removeButton);
      group.append(row);
    });

    shoppingGroupsHost.append(group);
  }
  refreshIcons();
}

function renderShopCatalog() {
  const groups = Array.isArray(shopCatalog?.groups) ? shopCatalog.groups : [];
  shopGroupSelect.replaceChildren();
  shopTabSelect.replaceChildren();
  shopGoodsHost.replaceChildren();

  if (!shopCatalog?.available) {
    shopGroupSelect.disabled = true;
    shopTabSelect.disabled = true;
    shopStatus.textContent = shopCatalog?.error || 'Loading NPC shop catalog...';
    return;
  }
  if (!groups.length) {
    shopGroupSelect.disabled = true;
    shopTabSelect.disabled = true;
    shopStatus.textContent = 'No NPC shops with goods were found in the reference data.';
    return;
  }

  shopGroupSelect.disabled = false;
  shopTabSelect.disabled = false;
  if (!groups.some((group) => group.id === selectedShopGroupId)) {
    selectedShopGroupId = groups[0].id;
    selectedShopTabId = '';
  }
  for (const group of groups) {
    const option = document.createElement('option');
    option.value = group.id;
    option.textContent = group.name;
    shopGroupSelect.append(option);
  }
  shopGroupSelect.value = selectedShopGroupId;

  const selectedGroup = groups.find((group) => group.id === selectedShopGroupId) || groups[0];
  const tabs = Array.isArray(selectedGroup.tabs) ? selectedGroup.tabs : [];
  if (!tabs.some((tab) => tab.id === selectedShopTabId)) selectedShopTabId = tabs[0]?.id || '';
  for (const tab of tabs) {
    const option = document.createElement('option');
    option.value = tab.id;
    option.textContent = `${tab.name} (${(tab.items || []).length})`;
    shopTabSelect.append(option);
  }
  shopTabSelect.value = selectedShopTabId;

  const selectedTab = tabs.find((tab) => tab.id === selectedShopTabId) || tabs[0] || null;
  const query = shopSearchText.trim().toLowerCase();
  const products = Array.from(selectedTab?.items || []).filter((item) => {
    if (!query) return true;
    return (
      String(item.name || '')
        .toLowerCase()
        .includes(query) ||
      String(item.packageCodeName || '')
        .toLowerCase()
        .includes(query) ||
      String(item.itemCodeName || '')
        .toLowerCase()
        .includes(query)
    );
  });

  shopStatus.textContent = `${selectedGroup.name} · ${products.length} goods`;

  if (!products.length) {
    shopGoodsHost.append(createTextElement('p', 'muted', 'No goods match the current view.'));
    return;
  }

  const grid = document.createElement('div');
  grid.className = 'items-shop-grid';
  shopGoodsHost.append(grid);
  shopCatalogLazyList?.disconnect();
  const sentinel = document.createElement('div');
  sentinel.className = 'lazy-list-sentinel';
  shopCatalogLazyList = renderLazyList({
    container: grid,
    items: products,
    batchSize: 24,
    root: shopGoodsHost,
    rootMargin: '250px',
    sentinel,
    renderItem: (item) => createShopProductCard(item, selectedGroup)
  });
  refreshIcons();
}

function createShopProductCard(item, selectedGroup) {
  const card = document.createElement('div');
  card.className = 'items-shop-card';
  const iconWrap = document.createElement('div');
  iconWrap.className = 'items-shop-icon-wrap';
  if (item.itemId) {
    const icon = document.createElement('img');
    icon.className = 'items-shop-icon';
    icon.alt = '';
    icon.loading = 'lazy';
    icon.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/inventory/icon/${item.itemId}`;
    icon.addEventListener('error', () => {
      if (icon.parentNode) icon.replaceWith(createTextElement('span', 'items-shop-icon-fallback', createInitials(item.name)));
    });
    iconWrap.append(icon);
  } else {
    iconWrap.append(createTextElement('span', 'items-shop-icon-fallback', createInitials(item.name)));
  }
  const shopGlow = createRareGlow(item.rarity);
  if (shopGlow) iconWrap.append(shopGlow);

  const info = document.createElement('div');
  info.className = 'items-shop-info';
  info.append(createTextElement('span', 'items-shop-name', item.name || item.packageCodeName));
  const shopCode = item.packageCodeName || item.itemCodeName || '';
  const shopCodeText = item.itemType ? `${shopCode} · ${item.itemType}` : shopCode;
  const shopCodeElement = createTextElement('span', 'items-shop-code', shopCodeText);
  shopCodeElement.title = shopCodeText;
  info.append(shopCodeElement);

  const prices = Array.isArray(item.prices) ? item.prices : [];
  if (prices.length) {
    const priceList = document.createElement('div');
    priceList.className = 'items-shop-prices';
    for (const price of prices) {
      const amount = Number(price.amount) || 0;
      const currency = price.currency || `Currency ${price.paymentType || ''}`.trim();
      const label = `${amount.toLocaleString()} ${currency}`;
      const priceElement = createTextElement('span', 'items-shop-price', label);
      priceElement.title = `Price: ${label}`;
      if (price.paymentType) {
        const priceIcon = document.createElement('img');
        priceIcon.className = 'items-shop-price-icon';
        priceIcon.alt = '';
        priceIcon.loading = 'lazy';
        priceIcon.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/items/currency-icon/${price.paymentType}`;
        priceIcon.addEventListener('error', () => priceIcon.remove());
        priceElement.prepend(priceIcon);
      }
      priceList.append(priceElement);
    }
    info.append(priceList);
  }

  const maxStack = Math.max(1, Math.trunc(Number(item.maxStack) || 1));
  const remainderMax = maxStack > 1 ? maxStack - 1 : 0;
  const split = splitQuantity(getShoppingQuantity(item.packageCodeName), maxStack);
  const qtyControls = document.createElement('div');
  qtyControls.className = 'items-shop-qty-controls';

  const stacksLabel = document.createElement('label');
  stacksLabel.className = 'items-shop-qty';
  stacksLabel.title = `Number of full stacks (${maxStack} per stack)`;
  stacksLabel.append(createTextElement('span', 'muted', 'Stacks'));
  const stacksInput = document.createElement('input');
  stacksInput.type = 'number';
  stacksInput.min = '0';
  stacksInput.step = '1';
  stacksInput.value = String(split.stacks);
  stacksInput.setAttribute('aria-label', `${item.name || item.packageCodeName} stacks`);
  stacksLabel.append(stacksInput);

  const qtyLabel = document.createElement('label');
  qtyLabel.className = 'items-shop-qty';
  qtyLabel.title = maxStack > 1 ? `Quantity below one stack (0-${remainderMax})` : 'Single items cannot have a partial stack quantity';
  qtyLabel.append(createTextElement('span', 'muted', 'Qty'));
  const qtyInput = document.createElement('input');
  qtyInput.type = 'number';
  qtyInput.min = '0';
  qtyInput.max = String(remainderMax);
  qtyInput.step = '1';
  qtyInput.value = String(split.remainder);
  qtyInput.disabled = remainderMax === 0;
  qtyInput.setAttribute('aria-label', `${item.name || item.packageCodeName} quantity below one stack`);
  qtyLabel.append(qtyInput);

  const commitQuantity = () => {
    const stacks = Math.max(0, Math.trunc(Number(stacksInput.value) || 0));
    const remainder = Math.max(0, Math.min(remainderMax, Math.trunc(Number(qtyInput.value) || 0)));
    stacksInput.value = String(stacks);
    qtyInput.value = String(remainder);
    const quantity = stacks * maxStack + remainder;
    setShoppingQuantity(item.packageCodeName, quantity, selectedGroup.category);
    renderShoppingGroups();
  };
  stacksInput.addEventListener('change', commitQuantity);
  qtyInput.addEventListener('change', commitQuantity);
  qtyControls.append(stacksLabel, qtyLabel);

  card.addEventListener('contextmenu', (event) => openItemInfoMenu(event, item.itemId));
  if (item.itemId) attachItemTooltip(card, { itemId: item.itemId }, () => state.selectedProfile);
  card.append(iconWrap, info, qtyControls);
  return card;
}

function pickupLookup() {
  const map = new Map();
  for (const entry of itemsConfig?.shopping?.pickupList || []) {
    if (!entry || typeof entry !== 'object' || !entry.codeName) continue;
    map.set(String(entry.codeName), Boolean(entry.pickOnlyChar));
  }
  return map;
}

function setListValue(list, codeName, enabled) {
  const index = list.findIndex((item) => item.toLowerCase() === codeName.toLowerCase());
  if (enabled && index < 0) list.push(codeName);
  if (!enabled && index >= 0) list.splice(index, 1);
}

function setPickupValue(codeName, mode) {
  const list = itemsConfig.shopping.pickupList;
  for (let index = list.length - 1; index >= 0; index--) {
    const entryCode = String(list[index]?.codeName || '');
    if (entryCode.toLowerCase() === codeName.toLowerCase()) list.splice(index, 1);
  }
  if (mode === 'normal') list.push({ codeName, pickOnlyChar: false });
  else if (mode === 'char') list.push({ codeName, pickOnlyChar: true });
}

function toggleListValue(list, codeName) {
  const has = list.some((item) => String(item).toLowerCase() === codeName.toLowerCase());
  setListValue(list, codeName, !has);
}

function cyclePickupValue(codeName) {
  const current = getPickupState(codeName);
  const next = current === 'none' ? 'normal' : current === 'normal' ? 'char' : 'none';
  setPickupValue(codeName, next);
}

function getPickupState(codeName) {
  const key = String(codeName || '').toLowerCase();
  const entry = (itemsConfig?.shopping?.pickupList || []).find((item) => String(item?.codeName || '').toLowerCase() === key);
  if (!entry) return 'none';
  return entry.pickOnlyChar ? 'char' : 'normal';
}

function getDominantValue(values) {
  const counts = new Map();
  for (const value of values) counts.set(value, (counts.get(value) || 0) + 1);
  let best = null;
  let bestCount = 0;
  let tied = false;
  for (const [value, count] of counts) {
    if (count > bestCount) {
      best = value;
      bestCount = count;
      tied = false;
    } else if (count === bestCount) {
      tied = true;
    }
  }
  return tied ? null : best;
}

function getContextTargetCodes(codeName) {
  if (selectedCodes.has(codeName) && selectedCodes.size > 0) return getSelectedCodes();
  return codeName ? [codeName] : [];
}

function buildFilterContextActions(codes, refresh) {
  if (!itemsConfig || !codes.length) return [];
  const sellSet = new Set((itemsConfig.shopping?.sellList || []).map((item) => item.toLowerCase()));
  const storeSet = new Set((itemsConfig.shopping?.storeList || []).map((item) => item.toLowerCase()));
  const sellDominant = getDominantValue(codes.map((code) => sellSet.has(code.toLowerCase())));
  const storeDominant = getDominantValue(codes.map((code) => storeSet.has(code.toLowerCase())));
  const pickupDominant = getDominantValue(codes.map(getPickupState));
  const sellLabel = sellDominant === true ? 'On' : sellDominant === false ? 'Off' : 'Mixed';
  const storeLabel = storeDominant === true ? 'On' : storeDominant === false ? 'Off' : 'Mixed';
  const pickupLabel = pickupDominant === 'normal' ? 'Normal' : pickupDominant === 'char' ? 'Char only' : pickupDominant === 'none' ? 'Off' : 'Mixed';
  const nextPickupMode = pickupDominant === 'none' || pickupDominant === null ? 'normal' : pickupDominant === 'normal' ? 'char' : 'none';

  return [
    {
      label: 'Sell',
      icon: 'coins',
      detail: sellLabel,
      checked: sellDominant === true,
      keepOpen: true,
      refresh,
      action: () => {
        const next = sellDominant !== true;
        applyCodesChange(codes, (code) => setListValue(itemsConfig.shopping.sellList, code, next));
      },
      submenu: [
        {
          label: 'Set sell',
          icon: 'check',
          checked: sellDominant === true,
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setListValue(itemsConfig.shopping.sellList, code, true))
        },
        {
          label: 'Clear sell',
          icon: 'x',
          checked: sellDominant === false,
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setListValue(itemsConfig.shopping.sellList, code, false))
        }
      ]
    },
    {
      label: 'Store',
      icon: 'archive',
      detail: storeLabel,
      checked: storeDominant === true,
      keepOpen: true,
      refresh,
      action: () => {
        const next = storeDominant !== true;
        applyCodesChange(codes, (code) => setListValue(itemsConfig.shopping.storeList, code, next));
      },
      submenu: [
        {
          label: 'Set store',
          icon: 'check',
          checked: storeDominant === true,
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setListValue(itemsConfig.shopping.storeList, code, true))
        },
        {
          label: 'Clear store',
          icon: 'x',
          checked: storeDominant === false,
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setListValue(itemsConfig.shopping.storeList, code, false))
        }
      ]
    },
    {
      label: 'Pickup',
      icon: 'hand',
      detail: pickupLabel,
      checked: pickupDominant === 'normal' || pickupDominant === 'char',
      keepOpen: true,
      refresh,
      action: () => applyCodesChange(codes, (code) => setPickupValue(code, nextPickupMode)),
      submenu: [
        {
          label: 'Set pickup',
          icon: 'check',
          checked: pickupDominant === 'normal',
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setPickupValue(code, 'normal'))
        },
        {
          label: 'Pickup only char',
          icon: 'user',
          checked: pickupDominant === 'char',
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setPickupValue(code, 'char'))
        },
        {
          label: 'Clear pickup',
          icon: 'x',
          checked: pickupDominant === 'none',
          keepOpen: true,
          refresh,
          action: () => applyCodesChange(codes, (code) => setPickupValue(code, 'none'))
        }
      ]
    }
  ];
}

function buildFilterContextMenu(codeName, item) {
  const codes = getContextTargetCodes(codeName);
  const refresh = () => buildFilterContextMenu(codeName, item);
  const actions = buildFilterContextActions(codes, refresh);
  if (item.id) {
    actions.push(
      { separator: true },
      {
        label: 'Info',
        icon: 'info',
        action: () => showItemInfo(item.id, item, state.selectedProfile)
      }
    );
  }
  return actions;
}

function syncSelectAllState() {
  if (!selectAllCheckbox) return;
  const codes = searchState.items.map((item) => item.codeName).filter(Boolean);
  const selected = codes.filter((code) => selectedCodes.has(code)).length;
  selectAllCheckbox.checked = codes.length > 0 && selected === codes.length;
  selectAllCheckbox.indeterminate = selected > 0 && selected < codes.length;
}

function renderFilterTable() {
  filterBody.replaceChildren();
  if (!searchState.available) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.append(createTextElement('span', 'muted', searchState.error || 'Search to list reference items.'));
    row.append(cell);
    filterBody.append(row);
    selectAllCheckbox.checked = false;
    selectAllCheckbox.indeterminate = false;
    return;
  }
  if (!searchState.items.length) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.append(createTextElement('span', 'muted', 'No items match the current filters.'));
    row.append(cell);
    filterBody.append(row);
    selectAllCheckbox.checked = false;
    selectAllCheckbox.indeterminate = false;
    return;
  }

  const sell = new Set((itemsConfig?.shopping?.sellList || []).map((item) => item.toLowerCase()));
  const store = new Set((itemsConfig?.shopping?.storeList || []).map((item) => item.toLowerCase()));
  const pickup = pickupLookup();
  const renderFilterRow = (item) => {
    const row = document.createElement('tr');
    const codeName = item.codeName || '';
    const codeKey = codeName.toLowerCase();
    if (selectedCodes.has(codeName)) row.classList.add('selected');

    const selectCell = document.createElement('td');
    const checkbox = document.createElement('input');
    checkbox.type = 'checkbox';
    checkbox.checked = selectedCodes.has(codeName);
    checkbox.setAttribute('aria-label', `Select ${item.name || codeName}`);
    const updateSelection = (checked) => {
      if (checked) selectedCodes.add(codeName);
      else selectedCodes.delete(codeName);
      row.classList.toggle('selected', checked);
      syncSelectAllState();
    };
    checkbox.addEventListener('change', () => updateSelection(checkbox.checked));
    selectCell.append(checkbox);
    row.append(selectCell);

    const itemCell = document.createElement('td');
    const itemWrap = document.createElement('div');
    itemWrap.className = 'items-result-item';
    const iconWrap = document.createElement('span');
    iconWrap.className = 'items-result-icon-wrap';
    const icon = document.createElement('img');
    icon.className = 'items-result-icon';
    icon.alt = '';
    icon.loading = 'lazy';
    icon.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/inventory/icon/${item.id}`;
    icon.addEventListener('error', () => {
      if (icon.parentNode) icon.replaceWith(createTextElement('span', 'items-result-icon-fallback', createInitials(item.name)));
    });
    iconWrap.append(icon);
    const resultGlow = createRareGlow(item.rarity);
    if (resultGlow) iconWrap.append(resultGlow);
    const text = document.createElement('div');
    text.className = 'items-result-text';
    const displayName = item.name || codeName || `Item #${item.id}`;
    const nameElement = createTextElement('span', 'items-result-name', displayName);
    nameElement.title = displayName;
    text.append(nameElement);
    text.append(createTextElement('span', 'items-result-code', item.itemType ? `${codeName} · ${item.itemType}` : codeName));
    itemWrap.append(iconWrap, text);
    itemCell.append(itemWrap);
    row.append(itemCell);

    row.append(createTextElement('td', '', `Lv.${item.level ?? 0} · Dg.${item.degree ?? 0}`));
    row.append(createTextElement('td', '', item.gender || 'Neutral'));

    const pickupOnlyChar = pickup.get(codeName);
    const pickupText = pickup.has(codeName) ? (pickupOnlyChar ? '✓ (C)' : '✓') : '•';
    const createFilterActionCell = (text, title, createMutator) => {
      const cell = document.createElement('td');
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'items-filter-cell-action';
      button.textContent = text;
      button.title = title;
      button.setAttribute('aria-label', title);
      button.addEventListener('click', (event) => {
        event.stopPropagation();
        const targets = getContextTargetCodes(codeName);
        if (!targets.length) return;
        const mutator = createMutator(codeName, codeKey);
        if (mutator) applyCodesChange(targets, mutator);
      });
      cell.append(button);
      return cell;
    };
    row.append(
      createFilterActionCell(pickupText, 'Toggle pickup', (clickedCode) => {
        const current = getPickupState(clickedCode);
        const next = current === 'none' ? 'normal' : current === 'normal' ? 'char' : 'none';
        return (code) => setPickupValue(code, next);
      })
    );
    row.append(
      createFilterActionCell(sell.has(codeKey) ? '✓' : '•', 'Toggle sell', () => {
        const next = !sell.has(codeKey);
        return (code) => setListValue(itemsConfig.shopping.sellList, code, next);
      })
    );
    row.append(
      createFilterActionCell(store.has(codeKey) ? '✓' : '•', 'Toggle store', () => {
        const next = !store.has(codeKey);
        return (code) => setListValue(itemsConfig.shopping.storeList, code, next);
      })
    );
    row.addEventListener('click', (event) => {
      if (event.target.closest('input, button, a')) return;
      checkbox.checked = !checkbox.checked;
      updateSelection(checkbox.checked);
    });
    row.addEventListener('contextmenu', (event) => {
      if (!codeName) return;
      event.preventDefault();
      event.stopPropagation();
      contextMenu.show(event.clientX, event.clientY, buildFilterContextMenu(codeName, item));
    });
    if (item.id) attachItemTooltip(row, { itemId: item.id }, () => state.selectedProfile);
    return row;
  };

  filterLazyList?.disconnect();
  const sentinel = document.createElement('tr');
  sentinel.className = 'items-lazy-sentinel';
  const sentinelCell = document.createElement('td');
  sentinelCell.colSpan = 7;
  sentinel.append(sentinelCell);
  filterLazyList = renderLazyList({
    container: filterBody,
    items: searchState.items,
    batchSize: 120,
    root: filterBody.closest('.items-table-wrap'),
    rootMargin: '350px',
    sentinel,
    renderItem: renderFilterRow
  });
  syncSelectAllState();
}

function setFilterStatus(text) {
  filterStatus.textContent = text;
}

function getSelectedCodes() {
  return Array.from(selectedCodes).filter(Boolean);
}

function applyCodesChange(codes, mutator) {
  if (!itemsConfig) return;
  const targets = Array.from(new Set((codes || []).filter(Boolean)));
  if (!targets.length) {
    setFilterStatus('Select one or more results first.');
    return;
  }
  for (const codeName of targets) mutator(codeName);
  queueSave();
  renderFilterTable();
}

async function searchItems() {
  const profile = state.selectedProfile;
  if (!profile) return;
  const checkedValues = (inputs, key) => inputs.filter((input) => input.checked).map((input) => input.dataset[key]);
  const request = {
    query: searchQueryInput.value || '',
    categories: checkedValues(categoryInputs, 'itemsCategory'),
    weaponTypes: checkedValues(weaponTypeInputs, 'itemsWeaponType').map(Number).filter(Boolean),
    armorRaces: checkedValues(armorRaceInputs, 'itemsArmorRace'),
    armorStyles: checkedValues(armorStyleInputs, 'itemsArmorStyle'),
    armorParts: checkedValues(armorPartInputs, 'itemsArmorPart').map(Number).filter(Boolean),
    shieldRaces: checkedValues(shieldRaceInputs, 'itemsShieldRace'),
    accessoryTypes: checkedValues(accessoryTypeInputs, 'itemsAccessoryType'),
    accessoryRaces: checkedValues(accessoryRaceInputs, 'itemsAccessoryRace'),
    gender: genderSelect.value || '',
    degreeFrom: Number(degreeFromInput.value) || 0,
    degreeTo: Number(degreeToInput.value) || 0,
    levelFrom: Number(levelFromInput.value) || 0,
    levelTo: Number(levelToInput.value) || 0,
    cashMode: cashSelect.value || '',
    rareOnly: rareOnlyCheckbox.checked
  };
  searchButton.disabled = true;
  setFilterStatus('Searching reference items...');
  try {
    const result = await api(`/v1/profiles/${encodeURIComponent(profile)}/items/search`, {
      method: 'POST',
      body: JSON.stringify(request)
    });
    if (profile !== state.selectedProfile) return;
    selectedCodes = new Set();
    selectAllCheckbox.checked = false;
    searchState = {
      available: Boolean(result.available),
      total: Number(result.total) || 0,
      items: Array.from(result.items || []),
      error: result.error || ''
    };
    if (!searchState.available) {
      setFilterStatus(searchState.error || 'Reference item search is unavailable.');
    } else {
      const shown = searchState.items.length;
      setFilterStatus(searchState.total > shown ? `${searchState.total} items matched; showing the first ${shown}. Narrow the search to see more.` : `${searchState.total} items matched.`);
    }
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    searchState = { available: false, total: 0, items: [], error: error.message };
    setFilterStatus(error.message);
  } finally {
    searchButton.disabled = false;
    renderFilterTable();
    refreshIcons();
  }
}

function renderItems() {
  if (!state.selectedProfile) {
    itemsSection.hidden = true;
    setViewStatus('items', '');
    return;
  }
  itemsSection.hidden = false;
  if (!itemsConfig) {
    setViewStatus('items', 'Loading items settings...');
    return;
  }
  setViewStatus('items', `Editing items settings for ${state.selectedProfile}.${sessionRunning ? ' Worker running; saved changes are reloaded into it.' : ' Start a worker to apply changes live.'}`);
  renderSettings();
}

function resetShopCatalog(profile = '') {
  shopCatalogProfile = profile;
  shopCatalogLoaded = false;
  shopCatalogLoadingStarted = false;
  shopCatalogRequestId += 1;
  shopCatalogLazyList?.disconnect();
  shopCatalogLazyList = null;
  shopCatalog = { available: false, error: '', groups: [] };
}

function loadShopCatalog(profile) {
  if (!profile) return;
  if (shopCatalogProfile.toLowerCase() === profile.toLowerCase() && shopCatalogLoaded) {
    renderShopCatalog();
    return;
  }
  if (shopCatalogLoadingStarted && shopCatalogProfile.toLowerCase() === profile.toLowerCase()) return;
  shopCatalogProfile = profile;
  shopCatalogLoadingStarted = true;
  const requestId = ++shopCatalogRequestId;
  const start = async () => {
    try {
      const catalog = await api(`/v1/profiles/${encodeURIComponent(profile)}/items/shop-catalog`);
      if (profile !== state.selectedProfile || requestId !== shopCatalogRequestId) return;
      shopCatalog = catalog || { available: false, error: '', groups: [] };
      shopCatalogLoaded = true;
    } catch (error) {
      if (profile !== state.selectedProfile || requestId !== shopCatalogRequestId) return;
      shopCatalog = { available: false, error: error.message, groups: [] };
    }
    if (profile === state.selectedProfile && requestId === shopCatalogRequestId) {
      shopCatalogLoadingStarted = false;
      if (itemsConfig) renderShopCatalog();
    }
  };
  const schedule = window.requestIdleCallback || ((callback) => setTimeout(callback, 0));
  schedule(() => {
    if (profile === state.selectedProfile && requestId === shopCatalogRequestId) void start();
  });
}

export async function refreshItems() {
  const profile = state.selectedProfile;
  if (!profile) {
    itemsConfig = null;
    configProfile = '';
    sessionRunning = false;
    resetShopCatalog('');
    selectedShopGroupId = '';
    selectedShopTabId = '';
    searchState = { available: false, total: 0, items: [], error: '' };
    renderItems();
    return;
  }

  setRareEdgeUrl(profile);
  if (!itemsConfig) renderItems();
  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/items`);
    if (profile !== state.selectedProfile) return;
    if (!itemsConfig || configProfile.toLowerCase() !== profile.toLowerCase()) {
      itemsConfig = normalizeConfig(data.config);
      configProfile = profile;
      hydrateShoppingGroups();
      searchState = { available: false, total: 0, items: [], error: '' };
      selectedCodes = new Set();
      selectedShopGroupId = '';
      selectedShopTabId = '';
      shopSearchText = '';
      shopSearchInput.value = '';
      if (shopCatalogProfile.toLowerCase() !== profile.toLowerCase()) resetShopCatalog(profile);
    }
    sessionRunning = Boolean(data.sessionRunning);
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    sessionRunning = false;
    setMessage(error.message);
  }
  renderItems();
  loadShopCatalog(profile);
}

export function initItems() {
  for (const input of pickupInputs) {
    input.addEventListener('change', () => {
      if (!itemsConfig) return;
      itemsConfig.pickup[input.dataset.itemsPickup] = input.checked;
      queueSave();
    });
  }
  for (const input of shoppingInputs) {
    input.addEventListener('change', () => {
      if (!itemsConfig) return;
      itemsConfig.shopping[input.dataset.itemsShopping] = input.checked;
      queueSave();
    });
  }

  shopGroupSelect.addEventListener('change', () => {
    selectedShopGroupId = shopGroupSelect.value;
    selectedShopTabId = '';
    renderShopCatalog();
  });
  shopTabSelect.addEventListener('change', () => {
    selectedShopTabId = shopTabSelect.value;
    renderShopCatalog();
  });
  shopSearchInput.addEventListener('input', () => {
    shopSearchText = shopSearchInput.value;
    renderShopCatalog();
  });

  searchButton.addEventListener('click', () => void searchItems());
  searchQueryInput.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      void searchItems();
    }
  });
  selectAllCheckbox.addEventListener('change', () => {
    if (selectAllCheckbox.checked) {
      for (const item of searchState.items) if (item.codeName) selectedCodes.add(item.codeName);
    } else {
      selectedCodes = new Set();
    }
    renderFilterTable();
  });
}
