import { api, saveProfileConfig } from '../api.js';
import { state, findClientForProfile, findSessionForProfile } from '../state.js';
import { createContextMenu } from '../ui/context-menu.js';
import { renderSm2Text } from '../ui/sm2.js';
import { attachItemTooltip } from '../ui/item-tooltip.js';
import { attachSkillTooltip } from '../ui/skill-tooltip.js';
import { openItemContextMenu } from '../ui/item-context-menu.js';
import { createItemIconElement } from '../ui/item-icon.js';
import { getItemIconUrl } from '../ui/item-info-service.js';
import { isPageFocused } from '../ui/page-focus.js';

const SVG_NS = 'http://www.w3.org/2000/svg';
const SECTOR_SIZE = 192;
const SECTOR_X_ORIGIN = 135;
const SECTOR_Y_ORIGIN = 92;
const DEFAULT_REGION_ID = 26001;
const BASE_VIEW_WIDTH = 600;
const BASE_VIEW_HEIGHT = 420;
const MIN_ZOOM = 0.35;
const MAX_ZOOM = 10;
const POLL_INTERVAL_MS = 1000;
const MAP_STATE_STORAGE_KEY = 'oasisbot.manager.mapState';

function loadSavedMapState() {
  try {
    const parsed = JSON.parse(localStorage.getItem(MAP_STATE_STORAGE_KEY) || '{}');
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

const savedMapState = loadSavedMapState();
let mapViews =
  savedMapState.views && typeof savedMapState.views === 'object' ? { ...savedMapState.views } : {};

const viewElement = document.getElementById('view-map');
const mapSection = document.getElementById('map-section');
const mapCharacter = document.getElementById('map-character');
const statusElement = document.getElementById('map-status');
const viewport = document.getElementById('map-viewport');
const canvas = document.getElementById('map-canvas');
const terrainGroup = document.getElementById('map-terrain');
const gridGroup = document.getElementById('map-grid');
const overlayGroup = document.getElementById('map-navlinks');
const routeGroup = document.getElementById('map-route');
const entitiesGroup = document.getElementById('map-entities');
const navmeshGroup = document.getElementById('map-navmesh');
const playerGroup = document.getElementById('map-player');
const partyGroup = document.getElementById('map-party');
const localPlayersGroup = document.getElementById('map-local-players');
const regionNameElement = document.getElementById('map-region-name');
const zoomLabel = document.getElementById('map-zoom-label');
const cursorCoords = document.getElementById('map-cursor-coords');
const tooltip = document.getElementById('map-tooltip');
const mapLayout = document.querySelector('.map-layout');
const npcPanel = document.getElementById('map-npc-panel');
const npcPanelTitle = document.getElementById('map-npc-panel-title');
const npcPanelSubtitle = document.getElementById('map-npc-panel-subtitle');
const npcPanelStatus = document.getElementById('map-npc-panel-status');
const npcPanelContent = document.getElementById('map-npc-panel-content');
const npcPanelCloseButton = document.getElementById('map-npc-panel-close');
const inspectorPanel = document.getElementById('map-inspector-panel');
const inspectorTitle = document.getElementById('map-inspector-title');
const inspectorSubtitle = document.getElementById('map-inspector-subtitle');
const inspectorContent = document.getElementById('map-inspector-content');
const inspectorCloseButton = document.getElementById('map-inspector-close');
const inspectorCopyButton = document.getElementById('map-inspector-copy');
const NPC_INTERACT_RANGE = 25;
const ACTIONABLE_NPC_SERVICES = new Set(['shop', 'storage', 'guild-storage']);

const modeButtons = Array.from(document.querySelectorAll('[data-map-mode]'));
const showLabelsToggle = document.getElementById('map-show-labels');
const showGridToggle = document.getElementById('map-show-grid');
const showNavmeshToggle = document.getElementById('map-show-navmesh');
const zoomInButton = document.getElementById('map-zoom-in');
const zoomOutButton = document.getElementById('map-zoom-out');
const centerPlayerCheckbox = document.getElementById('map-center-player');
const stopMoveButton = document.getElementById('map-stop-move');
const mapFilterToggles = {
  monster: document.getElementById('map-filter-monster'),
  npc: document.getElementById('map-filter-npc'),
  teleporter: document.getElementById('map-filter-teleporter'),
  player: document.getElementById('map-filter-player'),
  party: document.getElementById('map-filter-party'),
  local: document.getElementById('map-filter-local'),
  item: document.getElementById('map-filter-item'),
  cos: document.getElementById('map-filter-cos')
};
const monsterTypeFilterInputs = Array.from(document.querySelectorAll('[data-monster-type]'));
const monsterTypeOptions = monsterTypeFilterInputs.map((input) => input.dataset.monsterType || 'Unknown');
const savedMapFilters = savedMapState.filters && typeof savedMapState.filters === 'object' ? savedMapState.filters : {};
const savedMonsterTypes =
  savedMapFilters.monsterTypes && typeof savedMapFilters.monsterTypes === 'object'
    ? savedMapFilters.monsterTypes
    : {};
const mapFilters = {
  monster: savedMapFilters.monster !== false,
  npc: savedMapFilters.npc !== false,
  teleporter: savedMapFilters.teleporter !== false,
  player: savedMapFilters.player !== false,
  party: savedMapFilters.party !== false,
  local: savedMapFilters.local !== false,
  item: savedMapFilters.item !== false,
  cos: savedMapFilters.cos !== false,
  monsterTypes: Object.fromEntries(monsterTypeOptions.map((type) => [type, savedMonsterTypes[type] !== false]))
};

let currentProfile = '';
let liveState = null;
let player = null;
let entities = [];
let partyMembers = [];
let localPlayers = [];
let trainingArea = null;
let scriptRoute = [];
let scriptRunning = false;
let isDungeon = false;
let dungeonName = '';
let floorName = '';
let hasLoadedState = false;
let entityElements = new Map();
let selectedEntity = null;
let movementMode = 'direct';
function defaultMapView() {
  return {
    centerX: sectorCenterX(SECTOR_X_ORIGIN),
    centerY: -sectorCenterY(SECTOR_Y_ORIGIN),
    zoom: 1
  };
}

function normalizeMapView(candidate) {
  if (!candidate || typeof candidate !== 'object') return null;
  const centerX = Number(candidate.centerX);
  const centerY = Number(candidate.centerY);
  const zoom = Number(candidate.zoom);
  if (![centerX, centerY, zoom].every(Number.isFinite)) return null;
  return {
    centerX,
    centerY,
    zoom: clamp(zoom, MIN_ZOOM, MAX_ZOOM)
  };
}

let view = normalizeMapView(savedMapState.lastView) || defaultMapView();
let mapStateSaveTimer = null;
let lastTileKey = '';
let activeRoute = null;
let pollTimer = null;
const mapContextMenu = createContextMenu();
let requestInFlight = false;
let actionStatusUntil = 0;
let lastStatusText = '';
let lastSessionError = '';
let wasNavigationMoving = false;
let dragging = false;
let dragMoved = false;
let dragStart = null;
let suppressClick = false;
let staticPoints = { npcs: [], returnPoints: [], groundTeleports: [] };
let staticPointsPromise = null;
let staticPointsProfile = '';
let navmeshCells = [];
let navmeshKey = '';
let navmeshTimer = null;
let navmeshRequestInFlight = false;
let npcServicesByCode = new Map();
let pendingNpcAction = null;
let activeNpcPanel = null;
let npcPanelRequestId = 0;
let inspectorData = null;
let inspectorRequestId = 0;
let inspectorProfile = '';
let inspectorLoader = null;

function sectorCenterX(sectorX) {
  return (sectorX - SECTOR_X_ORIGIN) * SECTOR_SIZE + SECTOR_SIZE / 2;
}

function sectorCenterY(sectorY) {
  return (sectorY - SECTOR_Y_ORIGIN) * SECTOR_SIZE + SECTOR_SIZE / 2;
}

function getSectorOrigins() {
  return isDungeon ? { x: 128, y: 128 } : { x: SECTOR_X_ORIGIN, y: SECTOR_Y_ORIGIN };
}

function createSvg(tag, attributes = {}, parent = null) {
  const element = document.createElementNS(SVG_NS, tag);
  for (const [key, value] of Object.entries(attributes)) {
    if (value !== undefined && value !== null) element.setAttribute(key, String(value));
  }
  if (parent) parent.append(element);
  return element;
}

function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

function getStoredMapView(profile) {
  if (!profile) return null;
  return normalizeMapView(mapViews[String(profile).toLowerCase()]);
}

function persistMapState() {
  clearTimeout(mapStateSaveTimer);
  mapStateSaveTimer = null;
  try {
    const profile = String(currentProfile || state.selectedProfile || '').toLowerCase();
    const snapshot = normalizeMapView(view);
    if (profile && snapshot) mapViews[profile] = snapshot;
    localStorage.setItem(
      MAP_STATE_STORAGE_KEY,
      JSON.stringify({
        lastView: snapshot,
        views: mapViews,
        center: centerPlayerCheckbox ? centerPlayerCheckbox.checked : true,
        labels: showLabelsToggle ? showLabelsToggle.checked : true,
        grid: showGridToggle ? showGridToggle.checked : true,
        navmesh: showNavmeshToggle ? showNavmeshToggle.checked : false,
        filters: mapFilters
      })
    );
  } catch {
    // Ignore storage failures.
  }
}

function scheduleMapStateSave() {
  if (!currentProfile && !state.selectedProfile) return;
  if (mapStateSaveTimer != null) return;
  mapStateSaveTimer = setTimeout(persistMapState, 150);
}

function toMapPoint(x, y) {
  return { x: Number(x), y: -Number(y) };
}

function toWorldPoint(mapX, mapY) {
  return { x: Number(mapX), y: -Number(mapY) };
}

function distance(a, b) {
  return Math.hypot(a.x - b.x, a.y - b.y);
}

function formatDistance(value) {
  return `${value.toFixed(0)}m`;
}

function formatCoord(value) {
  return Math.round(value);
}

function getEntityTypeLabel(entity) {
  if (!entity) return 'Entity';
  if (entity.category === 'teleporter') return 'Teleporter';
  if (entity.category === 'unique-spawn') return 'Unique spawn';
  if (entity.category === 'return-point') return 'Reverse return point';
  if (entity.category === 'ground-teleport') return 'Ground teleport';
  if (entity.category === 'monster') {
    return `${entity.isUnique ? 'Unique' : entity.rarity || 'Monster'} · Lv.${entity.level}`;
  }
  if (entity.category === 'player') {
    const job = entity.playerInfo?.job ? ` · ${entity.playerInfo.job}` : '';
    return `Player${job} · Lv.${entity.level}`;
  }
  if (entity.category === 'item') return entity.rarity || 'Item';
  if (entity.category === 'cos') return 'COS';
  return entity.role || 'NPC';
}

function createInfoItem(label, icon = 'info') {
  return {
    label,
    icon,
    disabled: true,
    action: () => {}
  };
}

function createEntityInfoItems(entity) {
  const items = [
    createInfoItem(`${entity.name || getEntityTypeLabel(entity)} · ${getEntityTypeLabel(entity)} · UID ${entity.uid}`, 'tag'),
    createInfoItem(`X: ${formatCoord(entity.x)} · Y: ${formatCoord(entity.y)} · ${formatDistance(entity.distance)}`, 'map-pin'),
    createInfoItem(`Region: ${entity.region}`, 'globe')
  ];
  if (entity.category === 'monster' || entity.category === 'player' || entity.category === 'npc' || entity.category === 'teleporter') {
    const hpPercent = entity.maxHp > 0 ? Math.round((entity.hp / entity.maxHp) * 100) : 0;
    items.push(createInfoItem(`HP: ${entity.hp}/${entity.maxHp} (${hpPercent}%)`, 'heart-pulse'));
  }
  if (entity.category === 'player') {
    const job = entity.playerInfo?.job ? `${entity.playerInfo.job} Lv.${entity.playerInfo.jobLevel}` : '—';
    items.push(createInfoItem(`Job: ${job}${entity.guildName ? ` · Guild: ${entity.guildName}` : ''}`, 'users'));
  } else if (entity.category === 'return-point') {
    items.push(createInfoItem(`Return point ID: ${entity.returnPointId}`, 'door-open'));
  } else if (entity.category === 'ground-teleport') {
    items.push(createInfoItem(`Links: ${entity.links?.length || 0}`, 'door-open'));
  } else if (entity.category === 'teleporter') {
    items.push(createInfoItem(`Teleport links: ${entity.links?.length || 0}`, 'door-open'));
  } else if (entity.category === 'item') {
    items.push(createInfoItem(`Amount: ${entity.amount ?? 0}${entity.optLevel ? ` · Opt ${entity.optLevel}` : ''}${entity.ownerName ? ` · Owner: ${entity.ownerName}` : ''}`, 'package'));
    items.push(createInfoItem(`Code: ${entity.servername || '—'}`, 'box'));
  } else if (entity.category === 'cos') {
    items.push(createInfoItem(`Owner: ${entity.ownerName || '—'}${entity.guildName ? ` · Guild: ${entity.guildName}` : ''}`, 'users'));
    items.push(createInfoItem(`Code: ${entity.servername || '—'}`, 'box'));
  } else if (entity.servername) {
    items.push(createInfoItem(`Model: ${entity.servername}`, 'box'));
  }
  const services = getNpcServices(entity);
  if (services.length) {
    items.push(createInfoItem(`Services: ${services.map(getNpcServiceDisplayName).join(', ')}`, 'shield'));
  }
  return items;
}

function formatDumpValue(value) {
  if (value === null || value === undefined || value === '') return '—';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (typeof value === 'number') return Number.isInteger(value) ? String(value) : value.toFixed(2);
  if (Array.isArray(value)) {
    if (!value.length) return 'None';
    const text = value
      .map((item) => (item && typeof item === 'object' ? JSON.stringify(item) : formatDumpValue(item)))
      .join('; ');
    return text.length > 220 ? `${text.slice(0, 217)}...` : text;
  }
  if (typeof value === 'object') {
    const text = JSON.stringify(value);
    return text.length > 220 ? `${text.slice(0, 217)}...` : text;
  }
  const text = String(value);
  return text.length > 220 ? `${text.slice(0, 217)}...` : text;
}

function formatFieldName(value) {
  return String(value || '')
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/^./, (character) => character.toUpperCase());
}

function flattenObjectRows(object, { skip = [] } = {}) {
  const rows = [];
  const skipped = new Set(skip);
  const visit = (value, label, depth) => {
    if (value === null || value === undefined) {
      rows.push([label, '—']);
      return;
    }
    const isObject = typeof value === 'object' && !Array.isArray(value);
    if (!isObject || depth >= 2) {
      rows.push([label, formatDumpValue(value)]);
      return;
    }
    const entries = Object.entries(value);
    if (!entries.length) {
      rows.push([label, '—']);
      return;
    }
    for (const [key, child] of entries) {
      if (skipped.has(key) || child === undefined) continue;
      const childLabel = label ? `${label} ${formatFieldName(key)}` : formatFieldName(key);
      visit(child, childLabel, depth + 1);
    }
  };

  for (const [key, value] of Object.entries(object || {})) {
    if (skipped.has(key) || value === undefined) continue;
    if (key === 'links' && Array.isArray(value)) {
      rows.push(['Links', formatLinksSummary(value)]);
      continue;
    }
    visit(value, formatFieldName(key), 0);
  }
  return rows;
}

function createObjectDetailItems(object, options = {}) {
  return flattenObjectRows(object, options).map(([label, value]) => createInfoItem(`${label}: ${value}`, 'info'));
}

function closeInspector() {
  inspectorRequestId++;
  inspectorData = null;
  inspectorLoader = null;
  if (inspectorPanel) inspectorPanel.hidden = true;
  if (inspectorContent) inspectorContent.replaceChildren();
}

function createInspectorRow(label, value) {
  const row = createElement('div', 'map-inspector-row');
  row.append(createElement('span', 'map-inspector-row-label', label), createElement('span', 'map-inspector-row-value', value));
  return row;
}

function mapInfoSafeGet(object, path) {
  let value = object;
  for (const part of path) {
    if (value == null) return undefined;
    value = value[part];
  }
  return value;
}

function createMapInfoIcon(url, fallbackText = '?', className = '') {
  const wrap = createElement('span', `map-info-icon ${className}`.trim());
  if (!url) {
    wrap.append(createElement('span', 'map-info-icon-fallback', fallbackText));
    return wrap;
  }
  const img = document.createElement('img');
  img.alt = '';
  img.loading = 'lazy';
  img.src = url;
  img.addEventListener('error', () => {
    const fallback = createElement('span', 'map-info-icon-fallback', fallbackText);
    img.replaceWith(fallback);
  });
  wrap.append(img);
  return wrap;
}

function getMapInfoItemIconUrl(itemId, profile = inspectorProfile) {
  return getItemIconUrl(profile, itemId);
}

function getMapInfoSkillIconUrl(skillId, profile = inspectorProfile) {
  if (!skillId || !profile) return '';
  return `/v1/profiles/${encodeURIComponent(profile)}/skills/icon/${encodeURIComponent(skillId)}`;
}

function createMapInfoChip(text, variant = '') {
  return createElement('span', `map-info-chip${variant ? ` ${variant}` : ''}`, String(text ?? ''));
}

function createMapInfoMetric(label, value) {
  const card = createElement('div', 'map-info-metric');
  card.append(createElement('span', 'map-info-metric-label', label), createElement('span', 'map-info-metric-value', String(value ?? '—')));
  return card;
}

function createMapInfoGrid(entries) {
  const grid = createElement('div', 'map-info-grid');
  for (const [label, value] of entries) {
    if (value === undefined || value === null || value === '') continue;
    grid.append(createElement('div', 'map-info-row'));
    grid.lastChild.append(
      createElement('span', 'map-info-row-label', label),
      createElement('span', 'map-info-row-value', formatDumpValue(value))
    );
  }
  return grid;
}

function createMapInfoSection(title, content, className = '') {
  const section = createElement('section', `map-info-section${className ? ` ${className}` : ''}`);
  if (title) section.append(createElement('h4', 'map-info-section-title', title));
  section.append(content);
  return section;
}

function createMapInfoHero(data) {
  const hero = createElement('div', 'map-info-hero');
  const category = String(data?.category || '').toLowerCase();
  const glyph =
    category === 'player' ? 'P' : category === 'monster' ? 'M' : category === 'npc' ? 'N' : category === 'teleporter' ? 'T' : category === 'item' ? 'I' : category === 'cos' ? 'C' : '?';
  const iconWrap = createElement('div', `map-info-hero-icon hero-${category || 'generic'}`);
  iconWrap.textContent = glyph;
  const body = createElement('div', 'map-info-hero-body');
  const title = createElement('div', 'map-info-hero-title', inspectorTitle?.textContent || 'Map info');
  const subtitle = createElement('div', 'map-info-hero-subtitle', inspectorSubtitle?.textContent || data?.category || '');
  const chips = createElement('div', 'map-info-chip-row');
  if (data?.category) chips.append(createMapInfoChip(String(data.category), 'accent'));
  if (data?.servername) chips.append(createMapInfoChip(String(data.servername)));
  const targeted =
    Boolean(data?.targeted) ||
    (Boolean(player?.targetId) && player.targetId === data?.uniqueId) ||
    (Boolean(player?.targetId) && player.targetId === player?.uid);
  if (targeted) chips.append(createMapInfoChip('TARGETED', 'target'));
  if (data?.isUnique) chips.append(createMapInfoChip('UNIQUE', 'unique'));
  if (data?.playerInfo?.wearsJobSuite) chips.append(createMapInfoChip('JOB SUIT', 'party'));
  if (data?.itemInfo?.optLevel) chips.append(createMapInfoChip(`+${data.itemInfo.optLevel}`, 'item'));
  if (data?.itemInfo?.amount) chips.append(createMapInfoChip(`x${data.itemInfo.amount}`, 'item'));
  if (data?.bionicInfo?.lifeState) chips.append(createMapInfoChip(data.bionicInfo.lifeState, data.bionicInfo.lifeState === 'Dead' ? 'danger' : 'ok'));
  if (chips.childElementCount) body.append(title, subtitle, chips);
  else body.append(title, subtitle);
  hero.append(iconWrap, body);
  return hero;
}

function collectInspectorMetrics(data) {
  const metrics = [];
  const add = (label, value) => {
    if (value !== undefined && value !== null && value !== '') metrics.push([label, value]);
  };
  const health = data.health ?? data.hp ?? data.Hp;
  const maxHealth = data.maxHp ?? data.MaxHp ?? mapInfoSafeGet(data, ['recordInfo', 'maxHealth']) ?? mapInfoSafeGet(data, ['stats', 'maximumHealth']);
  add('Health', health !== undefined || maxHealth !== undefined ? `${health ?? '—'} / ${maxHealth ?? '—'}` : undefined);
  add('Mana', data.mana ?? data.Mana ?? data.mp);
  add('Level', data.level ?? data.Level ?? mapInfoSafeGet(data, ['recordInfo', 'level']));
  const job = mapInfoSafeGet(data, ['playerInfo', 'job']) ?? mapInfoSafeGet(data, ['job', 'type']) ?? (typeof data.job === 'string' ? data.job : undefined);
  const jobLevel = mapInfoSafeGet(data, ['playerInfo', 'jobLevel']) ?? mapInfoSafeGet(data, ['job', 'level']);
  add('Job', job ? `${job}${jobLevel ? ` Lv.${jobLevel}` : ''}` : undefined);
  if (data.x !== undefined || data.y !== undefined) add('Position', `X ${formatCoord(data.x)} · Y ${formatCoord(data.y)}${data.z ? ` · Z ${Number(data.z).toFixed(1)}` : ''}`);
  add('Region', data.regionName || (data.region ? `Region ${data.region}` : undefined));
  add('Distance', data.distance !== undefined ? formatDistance(Number(data.distance)) : undefined);
  add('Gold', data.gold !== undefined ? Number(data.gold).toLocaleString() : undefined);
  add('EXP', data.experience !== undefined ? Number(data.experience).toLocaleString() : undefined);
  add('PK', data.totalPK !== undefined ? `${data.dailyPK ?? 0} daily / ${data.totalPK} total` : undefined);
  add('Inventory', data.inventoryCount !== undefined ? `${data.inventoryCount}${data.inventoryCapacity ? ` / ${data.inventoryCapacity}` : ''}` : undefined);
  add('Buff count', Array.isArray(data.buffs) ? data.buffs.length : undefined);
  add('Links', Array.isArray(data.links) ? data.links.length : undefined);
  add('Amount', data.amount ?? mapInfoSafeGet(data, ['itemInfo', 'amount']));
  add('Owner', data.ownerName ?? mapInfoSafeGet(data, ['itemInfo', 'ownerName']) ?? mapInfoSafeGet(data, ['cosInfo', 'ownerName']));
  add('Rarity', data.rarity || mapInfoSafeGet(data, ['monsterInfo', 'rarityName']));
  add('Marker', data.marker ?? mapInfoSafeGet(data, ['monsterInfo', 'marker']));
  return metrics.slice(0, 10);
}

function renderMapInfoItemCard(item, { container = 'inventory' } = {}) {
  const card = createElement('div', 'map-info-item-card');
  const itemId = item.itemId ?? item.ItemId ?? item.id ?? item.Id ?? item.model;
  const icon = createElement('span', 'map-info-icon map-info-item-icon');
  if (itemId) icon.append(createItemIconElement(item, { profile: inspectorProfile, className: '', fallbackClass: 'map-info-icon-fallback', fallbackText: '?' }));
  else icon.append(createElement('span', 'map-info-icon-fallback', '◆'));
  const body = createElement('div', 'map-info-item-body');
  const name = item.name || item.Name || item.codeName || item.CodeName || item.code || item.Code || `Item #${itemId ?? '?'}`;
  const title = createElement('div', 'map-info-item-name', name);
  const code = item.code ?? item.Code ?? item.codeName ?? item.CodeName ?? '';
  const meta = createElement('div', 'map-info-item-chips');
  if (code) meta.append(createMapInfoChip(code));
  if (item.slot !== undefined) meta.append(createMapInfoChip(`Slot ${item.slot}`));
  if (item.optLevel !== undefined || item.plus !== undefined) meta.append(createMapInfoChip(`+${item.optLevel ?? item.plus}`, 'accent'));
  if (item.amount !== undefined && Number(item.amount) !== 1) meta.append(createMapInfoChip(`x${item.amount}`, 'item'));
  if (item.durability !== undefined) meta.append(createMapInfoChip(`Dur ${item.durability}`));
  if (item.state && item.state !== 'Inactive') meta.append(createMapInfoChip(String(item.state), 'party'));
  body.append(title);
  if (meta.childElementCount) body.append(meta);
  card.append(icon, body);

  const details = [];
  if (item.variance !== undefined) details.push(['Variance', item.variance]);
  if (Array.isArray(item.attributes) && item.attributes.length) {
    details.push([
      'Attributes',
      item.attributes
        .filter((entry) => Number(entry.value) !== 0)
        .map((entry) => `Slot ${entry.slot}: ${entry.value} (${entry.percentage}%)`)
        .join(' · ')
    ]);
  }
  if (Array.isArray(item.bindingOptions) && item.bindingOptions.length) {
    details.push([
      'Binding options',
      item.bindingOptions
        .map((option) => `${option.type ?? '?'} slot ${option.slot ?? '?'} #${option.id ?? '?'} = ${option.value ?? '?'}`)
        .join(' · ')
    ]);
  }
  if (item.rental) details.push(['Rental', formatDumpValue(item.rental)]);
  if (details.length) {
    const expand = document.createElement('details');
    expand.className = 'map-info-item-details';
    const summary = document.createElement('summary');
    summary.textContent = `Details (${details.length})`;
    const grid = createMapInfoGrid(details);
    expand.append(summary, grid);
    card.append(expand);
  }
  if (itemId) attachItemTooltip(card, item, () => inspectorProfile);
  card.addEventListener('contextmenu', (event) => {
    openItemContextMenu(event, { item, profile: inspectorProfile, container });
  });
  return card;
}

const mapEquipmentSlotPositions = [6, 7, 0, 2, 1, 3, 4, 5, 9, 10, 11, 12];
const mapEquipmentSlotLabels = {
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
};

const mapAvatarSlotPositions = [0, 1, 2, 3, 4];
const mapAvatarSlotLabels = {
  0: 'Head piece',
  1: 'Chest',
  2: 'Avatar slot 2',
  3: 'Flag',
  4: 'Devil'
};

function createMapInfoSlotElement(item, slot, label, container = 'inventory') {
  const slotElement = createElement('div', `inventory-slot map-info-equipment-slot${!item ? ' empty' : ''}`);
  slotElement.dataset.slot = String(slot);
  const itemLabel = item ? item.name || item.code || `Item #${item.itemId ?? item.id ?? ''}` : '';
  slotElement.title = item
    ? `${label} · Slot ${slot} · ${itemLabel}${Number(item.optLevel || item.plus || 0) > 0 ? ` (+${item.optLevel ?? item.plus})` : ''}`
    : `${label} · Slot ${slot}`;
  slotElement.append(createElement('span', 'inventory-slot-number', String(slot)));
  if (item) {
    const itemId = item.itemId ?? item.ItemId ?? item.id ?? item.Id;
    if (itemId) {
      slotElement.append(
        createItemIconElement(item, {
          profile: inspectorProfile,
          className: 'inventory-icon',
          fallbackClass: 'inventory-icon-fallback',
          fallbackText: '?'
        })
      );
    }
    const optLevel = Number(item.optLevel ?? item.plus ?? 0);
    if (optLevel > 0) slotElement.append(createElement('span', 'inventory-slot-opt', `+${optLevel}`));
    if (Number(item.amount || 0) > 1) {
      slotElement.append(createElement('span', 'inventory-slot-amount', String(item.amount)));
    }
    attachItemTooltip(slotElement, item, () => inspectorProfile);
    slotElement.addEventListener('contextmenu', (event) => {
      openItemContextMenu(event, { item, profile: inspectorProfile, container });
    });
  }
  return slotElement;
}

function createMapInfoGearPanel(title, items, positions, labels, container = 'equipped') {
  const panel = createElement('div', 'map-info-gear-panel');
  panel.append(createElement('div', 'map-info-gear-panel-title', title));
  const grid = createElement('div', 'inventory-grid map-info-equipment-grid');
  grid.style.setProperty('--inventory-columns', '2');
  const bySlot = new Map();
  for (const item of Array.isArray(items) ? items : []) {
    if (item?.slot !== undefined) bySlot.set(Number(item.slot), item);
  }
  positions.forEach((slot) => {
    grid.append(createMapInfoSlotElement(bySlot.get(Number(slot)), slot, labels[slot] || `Slot ${slot}`, container));
  });
  panel.append(grid);
  return panel;
}

function createMapInfoGearLayout(equipment, avatars) {
  const hasEquipment = Array.isArray(equipment);
  const hasAvatars = Array.isArray(avatars);
  const layout = createElement('div', 'map-info-gear-layout');
  if (hasEquipment) {
    layout.append(
      createMapInfoGearPanel('Equipment', equipment, mapEquipmentSlotPositions, mapEquipmentSlotLabels, 'equipped')
    );
  }
  if (hasAvatars) {
    layout.append(
      createMapInfoGearPanel('Avatars', avatars, mapAvatarSlotPositions, mapAvatarSlotLabels, 'avatars')
    );
  }
  return createMapInfoSection('Equipment & Avatars', layout);
}

function createMapInfoInventoryGrid(items) {
  const list = Array.isArray(items) ? items.slice() : [];
  if (!list.length) return createElement('div', 'map-info-empty muted', 'Inventory is empty.');
  const grid = createElement('div', 'inventory-grid map-info-inventory-grid');
  grid.style.setProperty('--inventory-columns', '4');
  const bySlot = new Map();
  for (const item of list) {
    if (item?.slot !== undefined) bySlot.set(Number(item.slot), item);
  }
  const slots = list.map((item) => Number(item.slot)).filter(Number.isFinite);
  const minSlot = Math.min(...slots);
  const maxSlot = Math.max(...slots);
  for (let slot = minSlot; slot <= maxSlot; slot++) {
    grid.append(createMapInfoSlotElement(bySlot.get(slot), slot, `Inventory ${slot}`));
  }
  return grid;
}

function createMapInfoItemGrid(title, items) {
  const list = Array.isArray(items) ? items : [];
  const grid = createElement('div', 'map-info-item-grid');
  if (!list.length) {
    grid.append(createElement('div', 'map-info-empty muted', 'None'));
  } else {
    for (const item of list) grid.append(renderMapInfoItemCard(item || {}, { container: title === 'Inventory' ? 'inventory' : 'inventory' }));
  }
  return createMapInfoSection(title, grid, 'map-info-items-section');
}

function renderMapInfoBuffChips(buffs, profile = inspectorProfile) {
  const wrap = createElement('div', 'map-info-buff-list');
  if (!Array.isArray(buffs) || !buffs.length) {
    wrap.append(createElement('span', 'map-info-empty muted', 'None'));
    return wrap;
  }
  for (const buff of buffs) {
    const chip = createElement('span', 'map-info-buff');
    if (buff?.id) {
      chip.append(createMapInfoIcon(getMapInfoSkillIconUrl(buff.id, profile), 'S', 'map-info-buff-icon'));
    }
    const text = createElement('span', 'map-info-buff-name', buff?.name || `Skill #${buff?.id ?? '?'}`);
    chip.append(text);
    if (buff?.token) chip.append(createElement('span', 'map-info-buff-token', `#${buff.token}`));
    if (buff?.id) attachSkillTooltip(chip, { skillId: buff.id, name: buff.name || '' }, () => profile);
    wrap.append(chip);
  }
  return wrap;
}

function renderMapInfoLinks(links) {
  const wrap = createElement('div', 'map-info-link-list');
  if (!Array.isArray(links) || !links.length) {
    wrap.append(createElement('div', 'map-info-empty muted', 'None'));
    return wrap;
  }
  for (const link of links) {
    const card = createElement('div', 'map-info-link-card');
    const title = link.zone || link.zoneCode || `Target ${link.targetId ?? '?'}`;
    card.append(createElement('div', 'map-info-link-title', String(title)));
    const meta = createElement('div', 'map-info-item-chips');
    if (link.regionName) meta.append(createMapInfoChip(String(link.regionName), 'accent'));
    if (link.region) meta.append(createMapInfoChip(`Region ${link.region}`));
    if (link.fee !== undefined) meta.append(createMapInfoChip(`${link.fee}g`, 'item'));
    if (link.x !== undefined || link.y !== undefined) meta.append(createMapInfoChip(`X ${formatCoord(link.x)} · Y ${formatCoord(link.y)}`));
    card.append(meta);
    wrap.append(card);
  }
  return wrap;
}

function renderMapInfoState(bionic) {
  const chips = createElement('div', 'map-info-chip-row');
  const values = [
    ['Life', bionic?.lifeState],
    ['Motion', bionic?.motionState],
    ['Body', bionic?.bodyState],
    ['Battle', bionic?.battleState],
    ['PvP', bionic?.pvpState],
    ['Scroll', bionic?.scrollState],
    ['Bad effect', bionic?.badEffect && bionic.badEffect !== 'None' ? bionic.badEffect : ''],
    ['Moving', bionic?.moving ? 'Yes' : 'No'],
    ['Destination', bionic?.hasDestination ? 'Yes' : 'No'],
    ['Behind obstacle', bionic?.isBehindObstacle ? 'Yes' : 'No']
  ];
  for (const [label, value] of values) {
    if (!value) continue;
    const variant = /Dead|Bad/.test(String(value)) ? 'danger' : /Battle|Alive|Moving/.test(String(value)) ? 'ok' : '';
    chips.append(createMapInfoChip(`${label}: ${value}`, variant));
  }
  const body = createElement('div', 'map-info-stack');
  if (chips.childElementCount) body.append(chips);
  const gridEntries = [];
  if (bionic?.actualSpeed !== undefined) gridEntries.push(['Speed', `${formatDumpValue(bionic.actualSpeed)} / ${formatDumpValue(bionic.walkSpeed)} walk / ${formatDumpValue(bionic.runSpeed)} run`]);
  if (bionic?.targetId) gridEntries.push(['Target UID', bionic.targetId]);
  if (bionic?.angle !== undefined) gridEntries.push(['Angle', formatDumpValue(bionic.angle)]);
  if (bionic?.movementType) gridEntries.push(['Movement type', bionic.movementType]);
  if (bionic?.source) gridEntries.push(['Source', formatDumpValue(bionic.source)]);
  if (bionic?.destination) gridEntries.push(['Destination', formatDumpValue(bionic.destination)]);
  if (bionic?.attackers?.length) gridEntries.push(['Attackers', bionic.attackers.map((a) => `${a.name || 'Entity'} (${a.uniqueId ?? a.UniqueId ?? '?'})`).join(' · ')]);
  if (gridEntries.length) body.append(createMapInfoGrid(gridEntries));
  return body;
}

function renderMapInfoStats(stats) {
  const grid = createElement('div', 'map-info-stat-grid');
  for (const [key, value] of Object.entries(stats || {})) {
    if (value === undefined || value === null) continue;
    grid.append(createMapInfoMetric(formatFieldName(key), formatDumpValue(value)));
  }
  return grid;
}

function renderInspectorValue(parent, label, value, depth = 0) {
  if (value === null || value === undefined) {
    parent.append(createInspectorRow(label, '—'));
    return;
  }

  if (Array.isArray(value)) {
    if (!value.length) {
      parent.append(createInspectorRow(label, 'None'));
      return;
    }
    if (value.every((item) => item === null || typeof item !== 'object')) {
      parent.append(createInspectorRow(label, value.map(formatDumpValue).join(', ')));
      return;
    }
    const section = createElement('section', 'map-info-section');
    section.append(createElement('h4', 'map-info-section-title', `${formatFieldName(label)} (${value.length})`));
    const grid = createElement('div', 'map-info-item-grid');
    value.forEach((item) => grid.append(renderMapInfoItemCard(item && typeof item === 'object' ? item : { value: item })));
    section.append(grid);
    parent.append(section);
    return;
  }

  if (typeof value === 'object') {
    const entries = Object.entries(value).filter(([, child]) => child !== undefined);
    if (!entries.length) {
      parent.append(createInspectorRow(label, '—'));
      return;
    }
    const section = createElement('section', 'map-info-section');
    if (depth <= 1) section.append(createElement('h4', 'map-info-section-title', formatFieldName(label)));
    else section.append(createElement('div', 'map-info-subsection-title', formatFieldName(label)));
    for (const [key, child] of entries) {
      renderInspectorValue(section, formatFieldName(key), child, depth + 1);
    }
    parent.append(section);
    return;
  }

  parent.append(createInspectorRow(label, formatDumpValue(value)));
}

function renderMapInfoPlayerInfo(info) {
  const wrap = createElement('div', 'map-info-stack');
  const scalarEntries = Object.entries(info || {}).filter(
    ([key, value]) => !['equipment', 'avatars', 'guild', 'stall'].includes(key) && value !== null && typeof value !== 'object'
  );
  if (scalarEntries.length) wrap.append(createMapInfoGrid(scalarEntries.map(([key, value]) => [formatFieldName(key), formatDumpValue(value)])));
  if (info?.guild) {
    const guild = info.guild;
    const guildEntries = Object.entries(guild).filter(([, value]) => value !== null && value !== '');
    if (guildEntries.length) {
      const content = createMapInfoGrid(guildEntries.map(([key, value]) => [formatFieldName(key), formatDumpValue(value)]));
      wrap.append(createMapInfoSection('Guild', content, 'map-info-subsection'));
    }
  }
  if (info?.stall) {
    const stall = info.stall;
    const stallEntries = Object.entries(stall).filter(([, value]) => value !== null && value !== '');
    if (stallEntries.length) {
      const content = createMapInfoGrid(stallEntries.map(([key, value]) => [formatFieldName(key), formatDumpValue(value)]));
      wrap.append(createMapInfoSection('Stall', content, 'map-info-subsection'));
    }
  }
  if (Array.isArray(info?.equipment) || Array.isArray(info?.avatars)) {
    wrap.append(createMapInfoGearLayout(info?.equipment, info?.avatars));
  }
  return createMapInfoSection('Player', wrap);
}

function renderInspector() {
  if (!inspectorContent) return;
  inspectorContent.replaceChildren();
  if (!inspectorData) return;

  const data = inspectorData;
  const container = createElement('div', 'map-info-render');
  container.append(createMapInfoHero(data));

  const metrics = collectInspectorMetrics(data);
  if (metrics.length) {
    const metricGrid = createElement('div', 'map-info-metric-grid');
    for (const [label, value] of metrics) metricGrid.append(createMapInfoMetric(label, formatDumpValue(value)));
    container.append(metricGrid);
  }

  const handled = new Set();
  const scalarEntries = [];
  const equippedSlots = new Set();
  for (const item of [...(Array.isArray(data?.equipment) ? data.equipment : []), ...(Array.isArray(data?.playerInfo?.equipment) ? data.playerInfo.equipment : [])]) {
    if (item?.slot !== undefined) equippedSlots.add(Number(item.slot));
  }
  let topGearRendered = false;
  for (const [key, value] of Object.entries(data)) {
    if (value === undefined) continue;
    const lower = key.toLowerCase();
    if ((key === 'equipment' || key === 'avatars') && Array.isArray(value)) {
      handled.add('equipment');
      handled.add('avatars');
      if (!topGearRendered) {
        topGearRendered = true;
        container.append(createMapInfoGearLayout(data?.equipment, data?.avatars));
      }
      continue;
    }
    if (key === 'inventory' && Array.isArray(value)) {
      handled.add(key);
      const items = value.filter((item) => item?.slot === undefined || !equippedSlots.has(Number(item.slot)));
      container.append(createMapInfoSection('Inventory', createMapInfoInventoryGrid(items)));
      continue;
    }
    if (key === 'buffs' && Array.isArray(value)) {
      handled.add(key);
      container.append(createMapInfoSection('Buffs', renderMapInfoBuffChips(value)));
      continue;
    }
    if (key === 'links' && Array.isArray(value)) {
      handled.add(key);
      container.append(createMapInfoSection('Teleport links', renderMapInfoLinks(value)));
      continue;
    }
    if (key === 'playerInfo' && value && typeof value === 'object') {
      handled.add(key);
      container.append(renderMapInfoPlayerInfo(value));
      continue;
    }
    if ((key === 'bionicInfo' || key === 'state') && value && typeof value === 'object') {
      handled.add(key);
      container.append(createMapInfoSection(key === 'state' ? 'State' : 'Entity state', renderMapInfoState(value)));
      continue;
    }
    if (key === 'stats' && value && typeof value === 'object') {
      handled.add(key);
      container.append(createMapInfoSection('Stats', renderMapInfoStats(value)));
      continue;
    }
    if (key === 'recordInfo' && value && typeof value === 'object') {
      handled.add(key);
      const entries = Object.entries(value).filter(([, child]) => child !== null && child !== undefined && child !== '');
      container.append(createMapInfoSection('Record / Reference', createMapInfoGrid(entries.map(([k, v]) => [formatFieldName(k), formatDumpValue(v)]))));
      continue;
    }
    if (key === 'talkInfo' && value && typeof value === 'object') {
      handled.add(key);
      const entries = Object.entries(value).filter(([k, child]) => !['options', 'optionsRaw'].includes(k) && child !== null && child !== undefined && child !== '' && child !== 0);
      const body = createElement('div', 'map-info-stack');
      if (entries.length) body.append(createMapInfoGrid(entries.map(([k, v]) => [formatFieldName(k), formatDumpValue(v)])));
      if (Array.isArray(value.options) && value.options.length) {
        const chips = createElement('div', 'map-info-chip-row');
        for (const option of value.options) chips.append(createMapInfoChip(`Option ${option}`, 'accent'));
        body.append(chips);
      }
      container.append(createMapInfoSection('NPC talk / spawn', body));
      continue;
    }
    if (['monsterInfo', 'itemInfo', 'cosInfo', 'job'].includes(key) && value && typeof value === 'object') {
      handled.add(key);
      const entries = Object.entries(value).filter(([, child]) => child !== null && child !== undefined && child !== '');
      const body = createElement('div', 'map-info-stack');
      if (key === 'itemInfo') {
        const itemCard = renderMapInfoItemCard(
          {
            itemId: value.itemId ?? data.id ?? data.Id,
            name: data.name || `Item #${value.itemId ?? data.id ?? ''}`,
            optLevel: value.optLevel,
            amount: value.amount,
            ownerName: value.ownerName,
            rarity: value.rarity
          },
          { container: 'reference' }
        );
        body.append(itemCard);
      }
      if (entries.length) body.append(createMapInfoGrid(entries.map(([k, v]) => [formatFieldName(k), formatDumpValue(v)])));
      container.append(createMapInfoSection(formatFieldName(key), body));
      continue;
    }
    if (value && typeof value === 'object') {
      continue;
    }
    scalarEntries.push([formatFieldName(key), formatDumpValue(value)]);
  }

  if (scalarEntries.length) container.append(createMapInfoSection('Overview', createMapInfoGrid(scalarEntries)));

  // Remaining nested objects/arrays not specifically styled above.
  for (const [key, value] of Object.entries(data)) {
    if (handled.has(key) || value === undefined) continue;
    if (value && typeof value === 'object') {
      const temp = createElement('div', 'map-info-stack');
      renderInspectorValue(temp, formatFieldName(key), value, 1);
      container.append(temp);
    }
  }

  inspectorContent.append(container);

  const raw = document.createElement('details');
  raw.className = 'map-inspector-raw';
  const summary = document.createElement('summary');
  summary.textContent = 'Raw JSON';
  const pre = document.createElement('pre');
  pre.textContent = JSON.stringify(data, null, 2);
  raw.append(summary, pre);
  inspectorContent.append(raw);
}

async function refreshInspector() {
  if (!inspectorPanel || inspectorPanel.hidden || !inspectorLoader) return;
  const requestId = ++inspectorRequestId;
  try {
    const result = await inspectorLoader();
    if (requestId !== inspectorRequestId || inspectorPanel.hidden) return;
    inspectorData = result || { Note: 'No data available.' };
    renderInspector();
  } catch (error) {
    if (requestId !== inspectorRequestId || inspectorPanel.hidden) return;
    inspectorData = { Error: error.message || 'Could not load details.' };
    renderInspector();
  }
}

export function openPlayerInspector(title, subtitle, loader, profile = state.selectedProfile) {
  return openInspector(title, subtitle, loader, profile);
}

async function openInspector(title, subtitle, dataOrLoader, profile = state.selectedProfile) {
  if (!inspectorPanel) return;
  closeNpcPanel();
  const requestId = ++inspectorRequestId;
  inspectorProfile = profile || state.selectedProfile || '';
  const loader = typeof dataOrLoader === 'function' ? dataOrLoader : null;
  inspectorLoader = loader;
  inspectorData = loader ? { Loading: true } : dataOrLoader || { Note: 'No data available.' };
  if (inspectorTitle) inspectorTitle.textContent = String(title || 'Entity inspector');
  if (inspectorSubtitle) inspectorSubtitle.textContent = String(subtitle || '');
  inspectorPanel.hidden = false;
  renderInspector();
  if (!loader) return;
  try {
    const result = await loader();
    if (requestId !== inspectorRequestId) return;
    inspectorData = result || { Note: 'No data available.' };
    renderInspector();
  } catch (error) {
    if (requestId !== inspectorRequestId) return;
    inspectorData = { Error: error.message || 'Could not load details.' };
    renderInspector();
  }
}

async function fetchEntityDetails(entity) {
  if (!entity) return null;
  if (!state.selectedProfile || Number(entity.uid) <= 0) return createEntityDump(entity);
  try {
    return await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/entity/${Number(entity.uid)}`);
  } catch {
    return createEntityDump(entity);
  }
}

async function fetchPlayerDetails(profile = state.selectedProfile) {
  if (!profile) return null;
  return await api(`/v1/profiles/${encodeURIComponent(profile)}/map/player-details`);
}

async function copyEntityDetails(entity) {
  const details = await fetchEntityDetails(entity);
  await copyJsonInfo(`${entity.name || entity.category} info`, details);
}

function formatLinksSummary(links) {
  if (!Array.isArray(links) || !links.length) return 'None';
  const text = links
    .map((link) => `${link.zone || link.zoneCode || `Target ${link.targetId}`} -> ${link.regionName || `Region ${link.region}`} (${link.fee ?? 0}g)`)
    .join('; ');
  return text.length > 220 ? `${text.slice(0, 217)}...` : text;
}

function createEntityDump(entity) {
  return {
    ...entity,
    targeted: Boolean(player?.targetId) && Number(player.targetId) === Number(entity.uid)
  };
}

async function copyJsonInfo(label, data) {
  const text = JSON.stringify(data, null, 2);
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
    } else {
      const area = document.createElement('textarea');
      area.value = text;
      area.style.position = 'fixed';
      area.style.opacity = '0';
      document.body.append(area);
      area.select();
      document.execCommand('copy');
      area.remove();
    }
    setStatus(`Copied ${label}.`, true);
  } catch (error) {
    setStatus(error.message || `Could not copy ${label}.`, true);
  }
}

function createLocationInfoItems(x, y, region) {
  return [createInfoItem(`X: ${formatCoord(x)} · Y: ${formatCoord(y)}`, 'map-pin'), createInfoItem(`Region: ${region}`, 'globe')];
}

function loadStaticPoints(profile = state.selectedProfile) {
  if (!profile) return Promise.resolve();
  if (staticPointsPromise && staticPointsProfile === profile) return staticPointsPromise;
  staticPointsProfile = profile;
  staticPointsPromise = api(`/v1/profiles/${encodeURIComponent(profile)}/map/static-points`, {
    cache: 'no-store'
  })
    .then((data) => {
      if (staticPointsProfile !== profile) return;
      staticPoints = {
        npcs: Array.isArray(data?.npcs) ? data.npcs : [],
        returnPoints: Array.isArray(data?.returnPoints) ? data.returnPoints : [],
        groundTeleports: Array.isArray(data?.groundTeleports) ? data.groundTeleports : []
      };
      rebuildNpcServices();
      if (player) void fetchMapState();
    })
    .catch((error) => {
      staticPointsPromise = null;
      console.warn('Could not load static map points:', error);
    });
  return staticPointsPromise;
}

function createStaticEntity(item, index, category, extra = {}) {
  const distanceToPlayer = player ? Math.hypot(Number(item.x) - Number(player.x), Number(item.y) - Number(player.y)) : 0;
  return {
    uid: -(index + 1),
    category,
    name: item.name || item.code || category,
    servername: item.code || '',
    x: Number(item.x) || 0,
    y: Number(item.y) || 0,
    z: Number(item.z) || 0,
    region: Number(item.region) || 0,
    distance: distanceToPlayer,
    static: true,
    dungeon: Boolean(item.dungeon),
    links: [],
    services: Array.isArray(item.services) ? item.services : [],
    ...extra
  };
}

function rebuildNpcServices() {
  const map = new Map();
  for (const npc of staticPoints.npcs) {
    const code = String(npc?.code || '')
      .trim()
      .toUpperCase();
    if (!code) continue;
    const services = Array.isArray(npc.services)
      ? npc.services
          .map((service) =>
            String(service || '')
              .trim()
              .toLowerCase()
          )
          .filter(Boolean)
      : [];
    if (!services.length) continue;
    const existing = map.get(code) || [];
    for (const service of services) {
      if (!existing.includes(service)) existing.push(service);
    }
    map.set(code, existing);
  }
  npcServicesByCode = map;
}

function getNpcServicesForCode(code) {
  const key = String(code || '')
    .trim()
    .toUpperCase();
  return key ? npcServicesByCode.get(key) || [] : [];
}

function getNpcServices(entity) {
  if (!entity) return [];
  const inline = Array.isArray(entity.services) ? entity.services : [];
  const mapped = getNpcServicesForCode(entity.servername);
  const result = [];
  for (const service of [...inline, ...mapped]) {
    const value = String(service || '')
      .trim()
      .toLowerCase();
    if (value && !result.includes(value)) result.push(value);
  }
  return result;
}

function getNpcServiceDisplayName(service) {
  switch (service) {
    case 'shop':
      return 'shop';
    case 'storage':
      return 'storage';
    case 'guild-storage':
      return 'guild storage';
    case 'repair':
      return 'repair';
    case 'stable':
      return 'stable';
    default:
      return String(service || '');
  }
}

function getStaticEntitiesForPlayer() {
  if (!player) return [];
  const isDungeon = Boolean(liveState?.isDungeon);
  const currentRegion = Number(player.region) || 0;
  const result = [];
  const include = (item) => (isDungeon ? Boolean(item.dungeon) && Number(item.region) === currentRegion : !item.dungeon);
  let index = 0;
  for (const npc of staticPoints.npcs) {
    if (!include(npc)) continue;
    result.push(createStaticEntity(npc, index++, npc.teleporter ? 'teleporter' : 'npc', { role: npc.teleporter ? 'Teleporter' : 'NPC' }));
  }
  for (const teleport of staticPoints.groundTeleports || []) {
    if (!include(teleport)) continue;
    result.push(
      createStaticEntity(teleport, index++, 'ground-teleport', {
        links: Array.isArray(teleport.links) ? teleport.links : []
      })
    );
  }
  for (const point of staticPoints.returnPoints) {
    if (!include(point)) continue;
    result.push(createStaticEntity(point, index++, 'return-point', { returnPointId: Number(point.id) || 0 }));
  }
  return result;
}

function mergeStaticEntities(liveEntities) {
  const staticEntities = getStaticEntitiesForPlayer();
  if (!staticEntities.length) return liveEntities;
  const merged = [...liveEntities];
  for (const candidate of staticEntities) {
    const duplicate = liveEntities.some((live) => {
      if (!live || Number(live.region) !== Number(candidate.region)) return false;
      if (candidate.category === 'unique-spawn') {
        return live.category === 'monster' && live.servername === candidate.servername && Math.hypot(live.x - candidate.x, live.y - candidate.y) <= 120;
      }
      if (live.category !== 'npc' && live.category !== 'teleporter') return false;
      if (live.servername !== candidate.servername) return false;
      return Math.hypot(live.x - candidate.x, live.y - candidate.y) <= 25;
    });
    if (!duplicate) merged.push(candidate);
  }
  return merged;
}

function setStatus(text, sticky = false) {
  const value = String(text || '');
  lastStatusText = value;
  if (statusElement) statusElement.textContent = value;
  if (sticky) actionStatusUntil = performance.now() + 4500;
}

function setPassiveStatus(text) {
  if (performance.now() < actionStatusUntil) return;
  if (lastStatusText === text) return;
  setStatus(text);
}

function updateRegionChip(regionName, regionId) {
  if (!regionNameElement) return;
  regionNameElement.textContent = regionName ? `${regionName} · Region ${regionId}` : `Region ${regionId}`;
}

function getViewSize() {
  return {
    width: BASE_VIEW_WIDTH / view.zoom,
    height: BASE_VIEW_HEIGHT / view.zoom
  };
}

function applyViewBox() {
  const { width, height } = getViewSize();
  const x = view.centerX - width / 2;
  const y = view.centerY - height / 2;
  canvas.setAttribute('viewBox', `${x} ${y} ${width} ${height}`);
  zoomLabel.textContent = `${Math.round(view.zoom * 100)}%`;
  renderTiles();
  renderGrid();
  scheduleNavmeshRefresh();
  if (currentProfile) scheduleMapStateSave();
}

function screenToMap(clientX, clientY) {
  const point = canvas.createSVGPoint();
  point.x = clientX;
  point.y = clientY;
  const matrix = canvas.getScreenCTM();
  if (!matrix) {
    const rect = viewport.getBoundingClientRect();
    const { width, height } = getViewSize();
    const x = view.centerX - width / 2 + ((clientX - rect.left) / rect.width) * width;
    const y = view.centerY - height / 2 + ((clientY - rect.top) / rect.height) * height;
    return { x, y };
  }
  const transformed = point.matrixTransform(matrix.inverse());
  return { x: transformed.x, y: transformed.y };
}

function screenToWorldPoint(clientX, clientY) {
  const point = screenToMap(clientX, clientY);
  return toWorldPoint(point.x, point.y);
}

function zoomAt(clientX, clientY, nextZoom) {
  const targetZoom = clamp(nextZoom, MIN_ZOOM, MAX_ZOOM);
  if (Math.abs(targetZoom - view.zoom) < 0.001) return;
  const anchor = screenToMap(clientX, clientY);
  view.zoom = targetZoom;
  const { width, height } = getViewSize();
  const rect = viewport.getBoundingClientRect();
  const offsetX = rect.width > 0 ? ((clientX - rect.left) / rect.width - 0.5) * width : 0;
  const offsetY = rect.height > 0 ? ((clientY - rect.top) / rect.height - 0.5) * height : 0;
  view.centerX = anchor.x - offsetX;
  view.centerY = anchor.y - offsetY;
  applyViewBox();
}

function centerOnPoint(mapX, mapY) {
  view.centerX = mapX;
  view.centerY = mapY;
  applyViewBox();
}

function centerOnPlayer() {
  if (!player) {
    centerOnPoint(sectorCenterX(SECTOR_X_ORIGIN), -sectorCenterY(SECTOR_Y_ORIGIN));
    return;
  }
  const point = toMapPoint(player.x, player.y);
  centerOnPoint(point.x, point.y);
}

function getVisibleWorldBounds() {
  const { width, height } = getViewSize();
  const left = view.centerX - width / 2;
  const right = view.centerX + width / 2;
  const top = view.centerY - height / 2;
  const bottom = view.centerY + height / 2;
  return {
    minX: left,
    maxX: right,
    minY: -bottom,
    maxY: -top
  };
}

function renderTiles() {
  if (!terrainGroup) return;
  const profile = state.selectedProfile;
  if (!profile) {
    terrainGroup.replaceChildren();
    lastTileKey = '';
    return;
  }

  const bounds = getVisibleWorldBounds();
  const origins = getSectorOrigins();
  const sxMin = Math.max(0, Math.floor(bounds.minX / SECTOR_SIZE) + origins.x - 1);
  const sxMax = Math.min(255, Math.floor(bounds.maxX / SECTOR_SIZE) + origins.x + 1);
  const syMin = Math.max(0, Math.floor(bounds.minY / SECTOR_SIZE) + origins.y - 1);
  const syMax = Math.min(255, Math.floor(bounds.maxY / SECTOR_SIZE) + origins.y + 1);
  const key = `${profile}:${isDungeon ? `${dungeonName}:${floorName}` : 'world'}:${sxMin}:${sxMax}:${syMin}:${syMax}`;
  if (key === lastTileKey) return;
  lastTileKey = key;

  terrainGroup.replaceChildren();
  createSvg(
    'rect',
    {
      x: (sxMin - origins.x) * SECTOR_SIZE,
      y: -((syMax - origins.y + 1) * SECTOR_SIZE),
      width: (sxMax - sxMin + 1) * SECTOR_SIZE,
      height: (syMax - syMin + 1) * SECTOR_SIZE,
      fill: 'rgba(12, 23, 19, 0.65)'
    },
    terrainGroup
  );

  for (let sy = syMin; sy <= syMax; sy++) {
    for (let sx = sxMin; sx <= sxMax; sx++) {
      const x = (sx - origins.x) * SECTOR_SIZE;
      const y = -((sy - origins.y) * SECTOR_SIZE + SECTOR_SIZE);
      let href = `/v1/profiles/${encodeURIComponent(profile)}/map/sector/${sx}/${sy}`;
      if (isDungeon && dungeonName && floorName) {
        href += `?dungeon=${encodeURIComponent(dungeonName)}&floor=${encodeURIComponent(floorName)}`;
      }
      const image = createSvg(
        'image',
        {
          x,
          y,
          width: SECTOR_SIZE,
          height: SECTOR_SIZE,
          href,
          preserveAspectRatio: 'none',
          class: 'map-tile'
        },
        terrainGroup
      );
      image.style.pointerEvents = 'none';
      image.addEventListener('error', () => {
        image.style.opacity = '0';
      });
    }
  }
}

function renderGrid() {
  if (!gridGroup) return;
  gridGroup.replaceChildren();
  if (!showGridToggle?.checked) return;
  const bounds = getVisibleWorldBounds();
  const origins = getSectorOrigins();
  const sxMin = Math.floor(bounds.minX / SECTOR_SIZE) + origins.x;
  const sxMax = Math.floor(bounds.maxX / SECTOR_SIZE) + origins.x;
  const syMin = Math.floor(bounds.minY / SECTOR_SIZE) + origins.y;
  const syMax = Math.floor(bounds.maxY / SECTOR_SIZE) + origins.y;
  const topMap = -bounds.maxY;
  const bottomMap = -bounds.minY;
  const leftMap = bounds.minX;
  const rightMap = bounds.maxX;

  for (let sx = sxMin; sx <= sxMax + 1; sx++) {
    const x = (sx - origins.x) * SECTOR_SIZE;
    createSvg('line', { x1: x, y1: topMap, x2: x, y2: bottomMap, class: 'map-grid-line major' }, gridGroup);
  }
  for (let sy = syMin; sy <= syMax + 1; sy++) {
    const worldY = (sy - origins.y) * SECTOR_SIZE;
    const mapY = -worldY;
    createSvg('line', { x1: leftMap, y1: mapY, x2: rightMap, y2: mapY, class: 'map-grid-line major' }, gridGroup);
  }
}

function getEntityKey(entity) {
  return `${entity.category}:${entity.uid}`;
}

function getSelectedEntity() {
  if (!selectedEntity) return null;
  return entities.find((entity) => getEntityKey(entity) === selectedEntity) || null;
}

function normalizeEntities(rawEntities, currentPlayer) {
  const list = Array.isArray(rawEntities) ? rawEntities : [];
  return list
    .filter((entity) => entity && entity.uid)
    .map((entity) => {
      const links = Array.isArray(entity.links) ? entity.links.filter((link) => link && link.targetId !== 0) : [];
      const category =
        entity.category === 'player'
          ? 'player'
          : entity.category === 'item'
            ? 'item'
            : entity.category === 'cos'
              ? 'cos'
              : entity.category === 'teleporter' || links.length > 0
                ? 'teleporter'
                : entity.category === 'monster'
                  ? 'monster'
                  : 'npc';
      const normalized = {
        ...entity,
        uid: Number(entity.uid),
        category,
        name: entity.name || `Entity ${entity.uid}`,
        servername: entity.servername || '',
        model: Number(entity.model || 0),
        x: Number(entity.x || 0),
        y: Number(entity.y || 0),
        z: Number(entity.z || 0),
        region: Number(entity.region || 0),
        sectorX: Number(entity.sectorX || 0),
        sectorY: Number(entity.sectorY || 0),
        level: Number(entity.level || 0),
        hp: Number(entity.hp || 0),
        maxHp: Number(entity.maxHp || 0),
        rarity: entity.rarity || '',
        isUnique: Boolean(entity.isUnique),
        role: entity.role || '',
        targetId: Number(entity.targetId || 0),
        attackingPlayer: Boolean(entity.attackingPlayer),
        lifeState: entity.lifeState || '',
        motionState: entity.motionState || '',
        bodyState: entity.bodyState || '',
        battleState: entity.battleState || '',
        badEffect: entity.badEffect || '',
        actualSpeed: Number(entity.actualSpeed || 0),
        moving: Boolean(entity.moving),
        hasDestination: Boolean(entity.hasDestination),
        race: entity.race || '',
        gender: entity.gender || '',
        guildName: entity.guildName || '',
        links,
        services: getNpcServicesForCode(entity.servername || ''),
        distance: 0
      };
      if (currentPlayer) {
        normalized.distance = Math.hypot(normalized.x - currentPlayer.x, normalized.y - currentPlayer.y);
      }
      return normalized;
    });
}

function normalizeLocalPlayers(rawPlayers) {
  const list = Array.isArray(rawPlayers) ? rawPlayers : [];
  return list
    .filter((item) => item && item.name)
    .map((item) => ({
      ...item,
      profile: item.profile || '',
      sessionId: item.sessionId || '',
      name: item.name || '',
      uniqueId: Number(item.uniqueId || 0),
      level: Number(item.level || 0),
      race: item.race || '',
      serverName: item.serverName || '',
      x: Number(item.x || 0),
      y: Number(item.y || 0),
      z: Number(item.z || 0),
      region: Number(item.region || 0),
      inParty: Boolean(item.inParty),
      details: item.details || null
    }))
    .filter((item) => Number.isFinite(item.x) && Number.isFinite(item.y) && item.region !== 0);
}

function getEntityFilterKey(entity) {
  if (!entity) return 'npc';
  if (entity.category === 'teleporter' || entity.category === 'return-point' || entity.category === 'ground-teleport') return 'teleporter';
  if (entity.category === 'unique-spawn') return 'monster';
  return entity.category === 'monster' || entity.category === 'npc' || entity.category === 'player' || entity.category === 'item' || entity.category === 'cos'
    ? entity.category
    : 'npc';
}

function getMonsterType(entity) {
  const rarity = String(entity?.rarity || 'General');
  return Object.prototype.hasOwnProperty.call(mapFilters.monsterTypes, rarity) ? rarity : 'Unknown';
}

function isEntityFilterEnabled(entity) {
  const filterKey = getEntityFilterKey(entity);
  if (mapFilters[filterKey] === false) return false;
  if (filterKey === 'monster') return mapFilters.monsterTypes[getMonsterType(entity)] !== false;
  return true;
}

function getPartyMemberDetailLoader(member) {
  const name = String(member?.name || '').toLowerCase();
  const local = localPlayers.find((item) => String(item.name || '').toLowerCase() === name);
  if (local?.profile) return () => fetchPlayerDetails(local.profile);
  if (member?.uniqueId) {
    return () =>
      fetchEntityDetails({
        uid: Number(member.uniqueId),
        category: 'player',
        name: member.name
      });
  }
  return () => Promise.resolve(member);
}

function renderMapPlayers() {
  if (partyGroup) partyGroup.replaceChildren();
  if (localPlayersGroup) localPlayersGroup.replaceChildren();
  if (!player) return;

  const invZoom = 1 / view.zoom;
  const currentRegion = Number(player.region) || 0;
  const playerName = String(player.name || '').toLowerCase();
  const partyNames = new Set();

  if (mapFilters.party === false) {
    // party layer hidden
  } else for (const member of partyMembers) {
    if (!member || member.isSelf) continue;
    const name = String(member.name || 'Party member');
    if (playerName && name.toLowerCase() === playerName) continue;
    if (isDungeon && Number(member.region) !== currentRegion) continue;
    partyNames.add(name.toLowerCase());

    const point = toMapPoint(member.x, member.y);
    const targeted =
      Boolean(player.targetId) && Boolean(member.uniqueId) && Number(player.targetId) === Number(member.uniqueId);
    const group = createSvg(
      'g',
      {
        class: `map-party-player${member.isLeader ? ' leader' : ''}${targeted ? ' targeted' : ''}`,
        'data-player-kind': 'party',
        'data-player-name': name,
        transform: `translate(${point.x} ${point.y}) scale(${invZoom})`
      },
      partyGroup
    );
    group.addEventListener('click', (event) => {
      event.stopPropagation();
      void openInspector(
        name,
        member.isLeader ? 'Party member · Leader' : 'Party member',
        getPartyMemberDetailLoader(member),
        localPlayers.find((item) => String(item.name || '').toLowerCase() === name.toLowerCase())?.profile || state.selectedProfile
      );
    });
    createSvg('circle', { r: 9, class: 'map-party-player-ring' }, group);
    createSvg('circle', { r: 5.5, class: 'map-party-player-body' }, group);
    if (showLabelsToggle?.checked) {
      const label = createSvg('text', { x: 0, y: -14, class: 'map-party-player-label' }, group);
      label.textContent = member.isLeader ? `${name} (leader)` : name;
    }
  }

  if (mapFilters.local === false) {
    // local layer hidden
  } else for (const local of localPlayers) {
    if (!local) continue;
    if (isDungeon && Number(local.region) !== currentRegion) continue;
    const name = String(local.name || 'Local player');
    const key = name.toLowerCase();
    if (playerName && key === playerName) continue;
    if (partyNames.has(key)) continue;

    const point = toMapPoint(local.x, local.y);
    const targeted =
      Boolean(player.targetId) && Boolean(local.uniqueId) && Number(player.targetId) === Number(local.uniqueId);
    const group = createSvg(
      'g',
      {
        class: `map-local-player${targeted ? ' targeted' : ''}`,
        'data-player-kind': 'local',
        'data-player-name': name,
        transform: `translate(${point.x} ${point.y}) scale(${invZoom})`
      },
      localPlayersGroup
    );
    group.addEventListener('click', (event) => {
      event.stopPropagation();
      void openInspector(name, 'Local player', () => fetchPlayerDetails(local.profile), local.profile);
    });
    createSvg('circle', { r: 9, class: 'map-local-player-ring' }, group);
    createSvg('circle', { r: 5.5, class: 'map-local-player-body' }, group);
    if (showLabelsToggle?.checked) {
      const label = createSvg('text', { x: 0, y: -14, class: 'map-local-player-label' }, group);
      label.textContent = name;
    }
  }
}

function renderPlayer() {
  if (!playerGroup) return;
  playerGroup.setAttribute('data-player-kind', 'self');
  playerGroup.replaceChildren();
  if (!player) {
    renderMapPlayers();
    return;
  }
  const point = toMapPoint(player.x, player.y);
  const destination = player.destination ? toMapPoint(player.destination.x, player.destination.y) : null;
  let angle = 0;
  if (destination) {
    angle = Math.atan2(destination.y - point.y, destination.x - point.x);
  } else if (Number.isFinite(player.angle)) {
    angle = -Number(player.angle);
  }
  createSvg(
    'circle',
    {
      cx: point.x,
      cy: point.y,
      r: 28 / view.zoom,
      fill: 'url(#map-glow)'
    },
    playerGroup
  );
  createSvg(
    'circle',
    {
      cx: point.x,
      cy: point.y,
      r: 10 / view.zoom,
      fill: 'rgba(88, 166, 255, 0.16)',
      stroke: 'rgba(88, 166, 255, 0.65)',
      'stroke-width': 1.5 / view.zoom
    },
    playerGroup
  );
  const arrow = createSvg(
    'g',
    {
      transform: `translate(${point.x} ${point.y}) rotate(${(angle * 180) / Math.PI}) scale(${1 / view.zoom})`
    },
    playerGroup
  );
  createSvg(
    'path',
    {
      d: 'M 10 0 L -6 7 L -2 0 L -6 -7 Z',
      fill: '#58a6ff',
      stroke: '#e8f4ff',
      'stroke-width': 1.5,
      'stroke-linejoin': 'round'
    },
    arrow
  );
  if (showLabelsToggle?.checked && player.name) {
    const label = createSvg(
      'text',
      {
        x: point.x,
        y: point.y + 22 / view.zoom,
        class: 'map-entity-label',
        style: `font-size:${11 / view.zoom}px`
      },
      playerGroup
    );
    label.textContent = player.name;
  }
  renderMapPlayers();
}

function renderEntities() {
  if (!entitiesGroup) return;
  entitiesGroup.replaceChildren();
  entityElements = new Map();
  if (!player) return;

  const invZoom = 1 / view.zoom;
  const bounds = getVisibleWorldBounds();
  const margin = 80;
  const trackedPlayerNames = new Set(
    [player.name, ...partyMembers.map((member) => member.name), ...localPlayers.map((local) => local.name)]
      .filter(Boolean)
      .map((name) => String(name).toLowerCase())
  );
  for (const entity of entities) {
    if (!isEntityFilterEnabled(entity)) continue;
    if (entity.static && (entity.x < bounds.minX - margin || entity.x > bounds.maxX + margin || entity.y < bounds.minY - margin || entity.y > bounds.maxY + margin)) continue;
    if (entity.category === 'player' && trackedPlayerNames.has(String(entity.name || '').toLowerCase())) continue;
    const key = getEntityKey(entity);
    const selected = selectedEntity === key;
    const targeted = Boolean(player.targetId) && Number(player.targetId) === Number(entity.uid);
    const point = toMapPoint(entity.x, entity.y);
    const group = createSvg(
      'g',
      {
        class: `map-entity${selected ? ' selected' : ''}${targeted ? ' targeted' : ''}${entity.static ? ' static-npc' : ''}`,
        'data-kind': entity.category,
        'data-uid': entity.uid,
        transform: `translate(${point.x} ${point.y}) scale(${invZoom})`
      },
      entitiesGroup
    );
    entityElements.set(key, group);

    const unique = entity.category === 'monster' && entity.isUnique;
    createSvg(
      'circle',
      {
        r: entity.category === 'teleporter' || entity.category === 'unique-spawn' || entity.category === 'return-point' ? 13 : unique ? 13 : 10,
        class: 'map-entity-ring',
        'stroke-width': 2
      },
      group
    );

    if (entity.category === 'ground-teleport') {
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: 11,
          fill: 'none',
          stroke: '#4fd1c5',
          'stroke-width': 1.6,
          opacity: 0.75
        },
        group
      );
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: 7,
          fill: '#4fd1c5',
          stroke: '#0e2524',
          'stroke-width': 1.8,
          class: 'map-entity-body'
        },
        group
      );
      createSvg(
        'path',
        {
          d: 'M -3.5 0 A 3.5 3.5 0 0 1 3.5 0 M -3.5 0 A 3.5 3.5 0 0 0 3.5 0',
          fill: 'none',
          stroke: '#0e2524',
          'stroke-width': 1.4
        },
        group
      );
    } else if (entity.category === 'return-point') {
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: 7,
          fill: '#7ee787',
          stroke: '#102418',
          'stroke-width': 1.8,
          class: 'map-entity-body'
        },
        group
      );
      createSvg(
        'path',
        {
          d: 'M 0 -4 L 4 0 L 0 4 L -4 0 Z',
          fill: '#102418'
        },
        group
      );
    } else if (entity.category === 'unique-spawn') {
      createSvg(
        'path',
        {
          d: 'M 0 -9 L 8 0 L 0 9 L -8 0 Z',
          fill: '#c084fc',
          stroke: '#f3e8ff',
          'stroke-width': 1.8,
          class: 'map-entity-body'
        },
        group
      );
      createSvg('circle', { cx: 0, cy: 0, r: 2.5, fill: '#2a1038' }, group);
    } else if (entity.category === 'teleporter') {
      createSvg(
        'rect',
        {
          x: -6.5,
          y: -6.5,
          width: 13,
          height: 13,
          rx: 2,
          transform: 'rotate(45)',
          fill: '#ffce54',
          stroke: '#1a222c',
          'stroke-width': 1.8,
          class: 'map-entity-body'
        },
        group
      );
      createSvg('circle', { cx: 0, cy: 0, r: 2.2, fill: '#1a222c' }, group);
    } else if (entity.category === 'item') {
      createSvg(
        'rect',
        {
          x: -4.5,
          y: -4.5,
          width: 9,
          height: 9,
          rx: 1.5,
          transform: 'rotate(45)',
          fill: '#ffd166',
          stroke: '#3a2a05',
          'stroke-width': 1.4,
          class: 'map-entity-body'
        },
        group
      );
    } else if (entity.category === 'cos') {
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: 6,
          fill: '#f472b6',
          stroke: '#3a1027',
          'stroke-width': 1.5,
          class: 'map-entity-body'
        },
        group
      );
      const letter = createSvg('text', { x: 0, y: 2.5, 'font-size': 7, 'text-anchor': 'middle', fill: '#3a1027', 'font-weight': 700 }, group);
      letter.textContent = 'C';
    } else if (entity.category === 'player') {
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: 6.5,
          fill: '#7dd3fc',
          stroke: '#0b2533',
          'stroke-width': 1.6,
          class: 'map-entity-body'
        },
        group
      );
      const letter = createSvg('text', { x: 0, y: 2.5, 'font-size': 7, 'text-anchor': 'middle', fill: '#0b2533', 'font-weight': 700 }, group);
      letter.textContent = 'P';
    } else if (entity.category === 'monster') {
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: unique ? 8.5 : 5.5,
          fill: unique ? '#c084fc' : '#ff7b72',
          stroke: unique ? '#f3e8ff' : '#2a1414',
          'stroke-width': unique ? 2 : 1.4,
          class: 'map-entity-body'
        },
        group
      );
      createSvg(
        'path',
        {
          d: 'M 0 -3.4 L 2.4 2 L -2.4 2 Z',
          fill: 'rgba(20, 12, 12, 0.68)',
          transform: unique ? 'scale(1.35)' : ''
        },
        group
      );
    } else {
      createSvg(
        'circle',
        {
          cx: 0,
          cy: 0,
          r: 5.5,
          fill: '#4fd1c5',
          stroke: '#0e2524',
          'stroke-width': 1.6,
          class: 'map-entity-body'
        },
        group
      );
      const letter = createSvg('text', { x: 0, y: 2.5, 'font-size': 7, 'text-anchor': 'middle', fill: '#0e2524', 'font-weight': 700 }, group);
      letter.textContent = 'N';
    }

    if (showLabelsToggle?.checked) {
      const showLabel =
        selected ||
        entity.category === 'return-point' ||
        entity.category === 'unique-spawn' ||
        entity.category === 'ground-teleport' ||
        (!entity.static && (entity.category === 'teleporter' || entity.category === 'player' || entity.category === 'cos' || unique || entity.category === 'npc')) ||
        (entity.static && entity.category === 'teleporter' && entity.distance < 160) ||
        (player && entity.distance < 90);
      if (showLabel) {
        const label = createSvg('text', { x: 0, y: -14, class: 'map-entity-label', style: 'font-size:10px' }, group);
        label.textContent = entity.name;
      }
    }

    group.addEventListener('click', (event) => {
      event.stopPropagation();
      selectEntity(entity.uid, entity.category, { center: false, inspect: true });
    });
    group.addEventListener('pointerenter', (event) => showTooltip(entity, event));
    group.addEventListener('pointermove', (event) => showTooltip(entity, event));
    group.addEventListener('pointerleave', hideTooltip);
  }
}

function showTooltip(entity, event) {
  if (!tooltip) return;
  const rect = viewport.getBoundingClientRect();
  let subtitle;
  if (entity.category === 'monster') {
    subtitle = `${entity.isUnique ? 'Unique' : entity.rarity || 'Monster'} · Lv.${entity.level} · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'player') {
    const job = entity.playerInfo?.job ? ` · ${entity.playerInfo.job}` : '';
    subtitle = `Player${job} · Lv.${entity.level} · ${entity.hp}/${entity.maxHp} HP · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'item') {
    subtitle = `${entity.rarity || 'Item'} · Amount ${entity.amount ?? 0}${entity.optLevel ? ` · Opt ${entity.optLevel}` : ''} · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'cos') {
    subtitle = `COS${entity.ownerName ? ` · Owner ${entity.ownerName}` : ''} · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'return-point') {
    subtitle = `Reverse return point #${entity.returnPointId} · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'ground-teleport') {
    subtitle = `Ground teleport · ${entity.links?.length || 0} link${entity.links?.length === 1 ? '' : 's'} · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'unique-spawn') {
    subtitle = `Unique spawn · ${entity.servername || 'Monster'} · ${formatDistance(entity.distance)}`;
  } else if (entity.category === 'teleporter') {
    const links = entity.static ? 'Static teleporter' : `Teleporter · ${entity.links.length} link${entity.links.length === 1 ? '' : 's'}`;
    subtitle = `${links} · ${formatDistance(entity.distance)}`;
  } else {
    subtitle = `${entity.role || 'NPC'} · ${formatDistance(entity.distance)}`;
  }
  tooltip.textContent = `${entity.name} — ${subtitle}`;
  tooltip.hidden = false;
  const maxLeft = Math.max(8, rect.width - tooltip.offsetWidth - 8);
  const maxTop = Math.max(8, rect.height - tooltip.offsetHeight - 8);
  tooltip.style.left = `${clamp(event.clientX - rect.left + 12, 8, maxLeft)}px`;
  tooltip.style.top = `${clamp(event.clientY - rect.top - 30, 8, maxTop)}px`;
}

function hideTooltip() {
  if (tooltip) tooltip.hidden = true;
}

function selectEntity(uid, category, { center = false, inspect = false } = {}) {
  selectedEntity = `${category}:${uid}`;
  renderEntities();
  const entity = getSelectedEntity();
  if (entity && center) {
    const point = toMapPoint(entity.x, entity.y);
    centerOnPoint(point.x, point.y);
  }
  if (entity && inspect) {
    void openInspector(entity.name || getEntityTypeLabel(entity), getEntityTypeLabel(entity), () => fetchEntityDetails(entity));
  }
}

function findLiveNpcEntity(code, maxDistance = Infinity) {
  const targetCode = String(code || '')
    .trim()
    .toUpperCase();
  if (!targetCode) return null;
  let best = null;
  let bestDistance = Infinity;
  for (const entity of entities) {
    if (!entity || entity.static) continue;
    if (entity.category !== 'npc' && entity.category !== 'teleporter') continue;
    if (
      String(entity.servername || '')
        .trim()
        .toUpperCase() !== targetCode
    )
      continue;
    const value = Number.isFinite(entity.distance) ? entity.distance : Infinity;
    if (value <= maxDistance && value < bestDistance) {
      best = entity;
      bestDistance = value;
    }
  }
  return best;
}

function isNpcInRange(entity) {
  if (!entity) return false;
  if (!entity.static && (entity.category === 'npc' || entity.category === 'teleporter')) {
    return Number.isFinite(entity.distance) && entity.distance <= NPC_INTERACT_RANGE;
  }
  return Boolean(findLiveNpcEntity(entity.servername, NPC_INTERACT_RANGE));
}

function clearSelection() {
  selectedEntity = null;
  closeInspector();
  renderEntities();
}

function createElement(tag, className, text = '') {
  const element = document.createElement(tag);
  if (className) element.className = className;
  if (text) element.textContent = text;
  return element;
}

function setNpcPanelStatus(text) {
  if (npcPanelStatus) npcPanelStatus.textContent = String(text || '');
}

function closeNpcPanel() {
  activeNpcPanel = null;
  npcPanelRequestId++;
  if (npcPanel) npcPanel.hidden = true;
  if (mapLayout) mapLayout.classList.remove('has-npc-panel');
  if (npcPanelContent) npcPanelContent.replaceChildren();
}

function createNpcItemIcon(itemId) {
  const wrap = createElement('span', 'map-npc-item-icon');
  if (!itemId || !state.selectedProfile) {
    wrap.append(createElement('span', 'map-npc-item-icon-fallback', '?'));
    return wrap;
  }
  wrap.append(
    createItemIconElement(itemId, {
      profile: state.selectedProfile,
      className: '',
      fallbackClass: 'map-npc-item-icon-fallback',
      fallbackText: '?'
    })
  );
  return wrap;
}

function showNpcPanel(code, service, name) {
  if (!npcPanel) return;
  closeInspector();
  activeNpcPanel = { code, service, name: name || code };
  npcPanel.hidden = false;
  if (mapLayout) mapLayout.classList.add('has-npc-panel');
  if (npcPanelTitle) npcPanelTitle.textContent = name || code;
  if (npcPanelSubtitle) {
    npcPanelSubtitle.textContent = `${service === 'shop' ? 'Shop' : service === 'guild-storage' ? 'Guild storage' : 'Storage keeper'} · ${code}`;
  }
  if (npcPanelContent) npcPanelContent.replaceChildren();
  setNpcPanelStatus('Loading...');
  const requestId = ++npcPanelRequestId;
  if (service === 'shop') void loadNpcShopPanel(code, requestId);
  else void loadNpcStoragePanel(code, service, requestId);
}

async function openNpcService(code, service, name) {
  if (!state.selectedProfile) return { ok: false, error: 'No profile is selected.' };
  try {
    await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/npc-open`, {
      method: 'POST',
      body: JSON.stringify({ code, service })
    });
  } catch (error) {
    return { ok: false, error: error.message || 'Could not open the NPC.' };
  }
  setStatus(`Opened ${getNpcServiceDisplayName(service)} at ${name || code}.`, true);
  showNpcPanel(code, service, name);
  return { ok: true };
}

async function requestNpcService(entity, service) {
  if (!state.selectedProfile || !entity) return;
  const code = String(entity.servername || '').trim();
  if (!code) {
    setStatus('This NPC has no service code.', true);
    return;
  }
  const name = entity.name || code;
  if (isNpcInRange(entity)) {
    const result = await openNpcService(code, service, name);
    if (result.ok) return;
    setStatus(result.error, true);
    if (!/range|spawned|selected/i.test(String(result.error || ''))) return;
  }
  startNpcTravel(entity, service);
}

function clearPendingNpcAction() {
  pendingNpcAction = null;
}

function startNpcTravel(entity, service) {
  if (!player) {
    setStatus('Start a worker and connect a character before traveling.', true);
    return;
  }
  const code = String(entity.servername || '').trim();
  if (!code) {
    setStatus('This NPC has no service code.', true);
    return;
  }
  const target = {
    x: Number(entity.x),
    y: Number(entity.y),
    region: Number(entity.region),
    name: entity.name || code
  };
  if (!Number.isFinite(target.x) || !Number.isFinite(target.y)) {
    setStatus('This NPC has no map position.', true);
    return;
  }

  const action = {
    code,
    service,
    name: target.name,
    target,
    startedAt: Date.now(),
    inFlight: false,
    nextAttemptAt: 0
  };
  pendingNpcAction = action;
  setStatus(`Traveling to ${target.name} to open ${getNpcServiceDisplayName(service)}...`, true);
  void beginNpcTravel(action);
}

async function beginNpcTravel(action) {
  try {
    const sameRegion = player && Number(player.region) === Number(action.target.region);
    if (sameRegion && distance(player, action.target) <= 120) {
      await moveDirect(action.target);
    } else {
      await moveWithNavlink(action.target, 'navlink');
    }
  } catch (error) {
    if (pendingNpcAction !== action) return;
    if (player && Number(player.region) === Number(action.target.region)) {
      try {
        await moveDirect(action.target);
        return;
      } catch (fallbackError) {
        pendingNpcAction = null;
        setStatus(fallbackError.message || 'Could not travel to the NPC.', true);
        return;
      }
    }
    pendingNpcAction = null;
    setStatus(error.message || 'Could not travel to the NPC.', true);
  }
}

function updatePendingNpcAction() {
  const action = pendingNpcAction;
  if (!action || action.inFlight) return;
  if (Date.now() - action.startedAt > 180000) {
    pendingNpcAction = null;
    setStatus(`Travel to ${action.name} timed out.`, true);
    return;
  }
  if (Date.now() < action.nextAttemptAt) return;
  const live = findLiveNpcEntity(action.code, NPC_INTERACT_RANGE);
  if (!live) return;
  if (player?.inAction || liveState?.navigationMoving || player?.moving) return;

  action.inFlight = true;
  void (async () => {
    const result = await openNpcService(action.code, action.service, action.name);
    if (pendingNpcAction !== action) return;
    if (result.ok) {
      pendingNpcAction = null;
    } else {
      action.inFlight = false;
      action.nextAttemptAt = Date.now() + 1500;
      setStatus(result.error, true);
    }
  })();
}

async function loadNpcShopPanel(code, requestId) {
  let shop;
  try {
    shop = await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/npc-shop/${encodeURIComponent(code)}`);
  } catch (error) {
    if (requestId === npcPanelRequestId) setNpcPanelStatus(error.message);
    return;
  }
  if (requestId !== npcPanelRequestId || !npcPanelContent) return;
  if (!shop?.available) {
    setNpcPanelStatus(shop?.error || 'Shop data is unavailable.');
    return;
  }
  const tabs = Array.isArray(shop.tabs) ? shop.tabs : [];
  if (!tabs.length) {
    setNpcPanelStatus('This NPC has no shop goods.');
    return;
  }
  npcPanelContent.replaceChildren();
  setNpcPanelStatus(`${tabs.reduce((total, tab) => total + (tab.items?.length || 0), 0)} items available`);

  const tabsHost = createElement('div', 'map-npc-tabs');
  const itemsHost = createElement('div', 'map-npc-items');
  const renderTab = (index) => {
    const tab = tabs[index];
    if (!tab) return;
    for (const button of tabsHost.querySelectorAll('.map-npc-tab-button')) {
      button.classList.toggle('active', Number(button.dataset.tabPage) === index);
    }
    itemsHost.replaceChildren();
    const items = Array.isArray(tab.items) ? tab.items : [];
    if (!items.length) {
      itemsHost.append(createElement('div', 'map-npc-empty muted', 'No goods on this tab.'));
      return;
    }
    for (const item of items) {
      const row = createElement('div', 'map-npc-item');
      const info = createElement('div', 'map-npc-item-info');
      info.append(createElement('div', 'map-npc-item-name', item.name || item.codeName || item.packageCodeName), createElement('div', 'map-npc-item-meta', `Slot ${item.slotIndex}${item.maxStack > 1 ? ` · max ${item.maxStack}` : ''}`));
      const actions = createElement('div', 'map-npc-item-actions');
      const quantity = document.createElement('input');
      quantity.type = 'number';
      quantity.min = '1';
      quantity.max = '65535';
      quantity.value = '1';
      quantity.className = 'map-npc-qty';
      quantity.setAttribute('aria-label', `Quantity for ${item.name || item.codeName}`);
      const buyButton = createElement('button', 'map-npc-action-button', 'Buy');
      buyButton.type = 'button';
      buyButton.addEventListener('click', async () => {
        const amount = Math.max(1, Math.min(65535, Math.floor(Number(quantity.value) || 1)));
        quantity.value = String(amount);
        buyButton.disabled = true;
        quantity.disabled = true;
        const itemName = item.name || item.codeName || item.packageCodeName;
        setNpcPanelStatus(`Buying ${itemName} x${amount}...`);
        try {
          await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/npc-buy`, {
            method: 'POST',
            body: JSON.stringify({
              code,
              tab: Number(tab.tabIndex),
              slot: Number(item.slotIndex),
              amount
            })
          });
          setNpcPanelStatus(`Bought ${itemName} x${amount}.`);
          setStatus(`Bought ${itemName} x${amount} from ${activeNpcPanel?.name || code}.`, true);
        } catch (error) {
          setNpcPanelStatus(error.message);
        } finally {
          buyButton.disabled = false;
          quantity.disabled = false;
        }
      });
      actions.append(quantity, buyButton);
      attachItemTooltip(row, { itemId: item.itemId, name: item.name }, () => state.selectedProfile);
      row.append(createNpcItemIcon(item.itemId), info, actions);
      itemsHost.append(row);
    }
  };

  if (tabs.length > 1) {
    tabs.forEach((tab, index) => {
      const button = createElement('button', 'map-npc-tab-button', tab.name || `Tab ${index + 1}`);
      button.type = 'button';
      button.dataset.tabPage = String(index);
      button.addEventListener('click', () => renderTab(index));
      tabsHost.append(button);
    });
    npcPanelContent.append(tabsHost);
  }
  npcPanelContent.append(itemsHost);
  renderTab(0);
}

async function loadNpcStoragePanel(code, service, requestId) {
  let data;
  try {
    data = await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/inventory`);
  } catch (error) {
    if (requestId === npcPanelRequestId) setNpcPanelStatus(error.message);
    return;
  }
  if (requestId !== npcPanelRequestId || !npcPanelContent) return;
  if (data?.stateError) {
    setNpcPanelStatus(data.stateError);
    return;
  }
  const containers = Array.isArray(data?.state?.containers) ? data.state.containers : [];
  const storageId = service === 'guild-storage' ? 'guild-storage' : 'storage';
  const storageContainer = containers.find((container) => container.id === storageId);
  const inventoryContainer = containers.find((container) => container.id === 'inventory');
  if (!storageContainer || storageContainer.available === false) {
    setNpcPanelStatus('The storage is not open.');
    return;
  }

  npcPanelContent.replaceChildren();
  setNpcPanelStatus('Move items between storage and inventory.');

  const createStorageRow = (item, direction, label) => {
    const row = createElement('div', 'map-npc-item');
    const info = createElement('div', 'map-npc-item-info');
    info.append(createElement('div', 'map-npc-item-name', item.name || item.codeName || `Item #${item.itemId}`), createElement('div', 'map-npc-item-meta', `Slot ${item.slot} · x${item.amount}`));
    const actions = createElement('div', 'map-npc-item-actions');
    const button = createElement('button', 'map-npc-action-button', label);
    button.type = 'button';
    button.addEventListener('click', async () => {
      button.disabled = true;
      setNpcPanelStatus(`${label} ${item.name || item.codeName}...`);
      try {
        await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/npc-storage`, {
          method: 'POST',
          body: JSON.stringify({ code, direction, sourceSlot: Number(item.slot) })
        });
        if (activeNpcPanel?.code === code && activeNpcPanel?.service === service) {
          void loadNpcStoragePanel(code, service, requestId);
        }
      } catch (error) {
        setNpcPanelStatus(error.message);
        button.disabled = false;
      }
    });
    actions.append(button);
    attachItemTooltip(row, { itemId: item.itemId, slot: item.slot, amount: item.amount, optLevel: item.optLevel, name: item.name }, () => state.selectedProfile);
    row.append(createNpcItemIcon(item.itemId), info, actions);
    return row;
  };

  const createStorageSection = (title, container, direction, label, emptyText) => {
    const section = createElement('section', 'map-npc-storage-section');
    const items = Array.isArray(container?.items) ? container.items : [];
    const capacity = Number(container?.capacity) > 0 ? `/${container.capacity}` : '';
    section.append(createElement('div', 'map-npc-section-title', `${title} (${items.length}${capacity})`));
    if (!items.length) {
      section.append(createElement('div', 'map-npc-empty muted', emptyText));
      return section;
    }
    const list = createElement('div', 'map-npc-storage-list');
    for (const item of items) list.append(createStorageRow(item, direction, label));
    section.append(list);
    return section;
  };

  npcPanelContent.append(createStorageSection('Storage', storageContainer, 'withdraw', 'Withdraw', 'Storage is empty.'), createStorageSection('Inventory', inventoryContainer, 'deposit', 'Store', 'Inventory is empty.'));
}

function clearRoute() {
  activeRoute = null;
  redrawActiveRoute();
}

function appendRoutePolyline(points, className = 'map-route-line') {
  if (!routeGroup || points.length < 2) return;
  createSvg(
    'polyline',
    {
      points: points.map((point) => `${point.x},${point.y}`).join(' '),
      class: className,
      'vector-effect': 'non-scaling-stroke'
    },
    routeGroup
  );
}

function appendRouteTeleport(line) {
  if (!routeGroup) return;
  createSvg(
    'line',
    {
      x1: line.from.x,
      y1: line.from.y,
      x2: line.to.x,
      y2: line.to.y,
      class: 'map-route-line teleport',
      'vector-effect': 'non-scaling-stroke'
    },
    routeGroup
  );
}

function appendDestinationMarker(point) {
  if (!routeGroup || !point) return;
  createSvg(
    'circle',
    {
      cx: point.x,
      cy: point.y,
      r: 8 / view.zoom,
      class: 'map-destination-marker',
      'stroke-width': 2 / view.zoom
    },
    routeGroup
  );
}

function redrawActiveRoute() {
  if (!routeGroup) return;
  routeGroup.replaceChildren();
  if (!player) return;
  const playerPoint = toMapPoint(player.x, player.y);

  if (activeRoute?.type === 'navlink') {
    appendRoutePolyline(activeRoute.points);
    for (const line of activeRoute.teleportSegments || []) appendRouteTeleport(line);
    appendDestinationMarker(activeRoute.destination);
  } else {
    const target = activeRoute?.type === 'direct' ? activeRoute.target : player.destination;
    if (target) {
      const destinationPoint = toMapPoint(target.x, target.y);
      appendRoutePolyline([playerPoint, destinationPoint]);
      appendDestinationMarker(destinationPoint);
    }
  }

  if (scriptRunning && scriptRoute.length) {
    const scriptPoints = scriptRoute.map((point) => toMapPoint(point.x, point.y));
    appendRoutePolyline([playerPoint, ...scriptPoints], 'map-route-line script');
    appendDestinationMarker(scriptPoints[scriptPoints.length - 1]);
  }
}

function renderOverlay() {
  if (!overlayGroup) return;
  overlayGroup.replaceChildren();
  if (!trainingArea) return;

  const center = toMapPoint(trainingArea.x, trainingArea.y);
  createSvg(
    'circle',
    {
      cx: center.x,
      cy: center.y,
      r: Math.max(1, trainingArea.radius),
      class: 'map-training-area',
      'vector-effect': 'non-scaling-stroke'
    },
    overlayGroup
  );
  createSvg(
    'circle',
    {
      cx: center.x,
      cy: center.y,
      r: 3 / view.zoom,
      class: 'map-training-center'
    },
    overlayGroup
  );
  if (showLabelsToggle?.checked) {
    const label = createSvg(
      'text',
      {
        x: center.x,
        y: center.y - trainingArea.radius - 6 / view.zoom,
        class: 'map-training-label',
        style: `font-size:${11 / view.zoom}px`
      },
      overlayGroup
    );
    label.textContent = `${trainingArea.name || 'Training area'} · r${trainingArea.radius}`;
  }
}

function renderNavmesh() {
  if (!navmeshGroup) return;
  navmeshGroup.replaceChildren();
  if (!showNavmeshToggle?.checked) return;
  for (const cell of navmeshCells) {
    const x1 = Number(cell.x1);
    const y1 = Number(cell.y1 ?? cell.y0);
    const x2 = Number(cell.x2);
    const y2 = Number(cell.y2 ?? cell.y3);
    if (![x1, y1, x2, y2].every(Number.isFinite)) continue;
    createSvg(
      'rect',
      {
        x: x1,
        y: -y2,
        width: Math.max(0.01, x2 - x1),
        height: Math.max(0.01, y2 - y1),
        class: `map-navmesh-cell${cell.b || cell.blocked ? ' blocked' : ''}`
      },
      navmeshGroup
    );
  }
}

function scheduleNavmeshRefresh() {
  if (!showNavmeshToggle?.checked) return;
  clearTimeout(navmeshTimer);
  navmeshTimer = setTimeout(() => {
    navmeshTimer = null;
    void refreshNavmesh();
  }, 180);
}

async function refreshNavmesh() {
  if (!showNavmeshToggle?.checked || !state.selectedProfile) {
    navmeshCells = [];
    navmeshKey = '';
    renderNavmesh();
    return;
  }
  if (navmeshRequestInFlight) return;
  const size = getViewSize();
  const centerX = view.centerX;
  const centerY = -view.centerY;
  const radius = Math.round(Math.max(60, Math.min(240, Math.max(size.width, size.height) * 0.7)));
  const key = `${Math.round(centerX / 24)}:${Math.round(centerY / 24)}:${radius}`;
  if (key === navmeshKey) return;
  navmeshRequestInFlight = true;
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/navmesh`, {
      method: 'POST',
      body: JSON.stringify({ x: centerX, y: centerY, radius })
    });
    if (!showNavmeshToggle?.checked) return;
    navmeshKey = key;
    navmeshCells = Array.isArray(response?.data?.cells) ? response.data.cells : [];
    renderNavmesh();
  } catch (error) {
    navmeshCells = [];
    renderNavmesh();
    setStatus(error.message, true);
  } finally {
    navmeshRequestInFlight = false;
  }
}

function refreshMapPresentation({ recenter = false } = {}) {
  if (recenter) centerOnPlayer();
  renderPlayer();
  renderEntities();
  renderOverlay();
  redrawActiveRoute();
  renderTiles();
  renderGrid();
}

function setMovementMode(mode) {
  movementMode = mode === 'navlink' ? 'navlink' : 'direct';
  for (const button of modeButtons) {
    const active = button.dataset.mapMode === movementMode;
    button.classList.toggle('active', active);
    button.setAttribute('aria-pressed', String(active));
  }
  setPassiveStatus('');
  setStatus(movementMode === 'navlink' ? 'Navlink mode active. Click the map to route through walk links and teleports.' : 'Move mode active. Click the map to move directly within 150m.', true);
}

function applyState(rawState) {
  if (!rawState || !rawState.player) return;
  const previousPlayer = player;
  const rawPlayer = rawState.player;
  player = {
    ...rawPlayer,
    uid: Number(rawPlayer.uid || 0),
    name: rawPlayer.name || '',
    x: Number(rawPlayer.x || 0),
    y: Number(rawPlayer.y || 0),
    z: Number(rawPlayer.z || 0),
    region: Number(rawPlayer.region || 0),
    regionName: rawPlayer.regionName || `Region ${rawPlayer.region || 0}`,
    sectorX: Number(rawPlayer.sectorX || 0),
    sectorY: Number(rawPlayer.sectorY || 0),
    level: Number(rawPlayer.level || 0),
    hp: Number(rawPlayer.hp || 0),
    maxHp: Number(rawPlayer.maxHp || 0),
    angle: Number(rawPlayer.angle || 0),
    moving: Boolean(rawPlayer.moving),
    inAction: Boolean(rawPlayer.inAction),
    destination: rawPlayer.destination
      ? {
          x: Number(rawPlayer.destination.x || 0),
          y: Number(rawPlayer.destination.y || 0),
          region: Number(rawPlayer.destination.region || 0)
        }
      : null,
    targetId: Number(rawPlayer.targetId || 0),
    details: rawPlayer.details || null
  };

  liveState = rawState;
  entities = mergeStaticEntities(normalizeEntities(rawState.entities, player));
  partyMembers = Array.isArray(rawState.partyMembers)
    ? rawState.partyMembers
        .filter((member) => member && member.name && Number.isFinite(Number(member.x)) && Number.isFinite(Number(member.y)))
        .map((member) => ({
          ...member,
          memberId: Number(member.memberId || 0),
          uniqueId: Number(member.uniqueId || 0),
          name: member.name || '',
          level: Number(member.level || 0),
          x: Number(member.x || 0),
          y: Number(member.y || 0),
          z: Number(member.z || 0),
          region: Number(member.region || 0),
          regionName: member.regionName || '',
          isLeader: Boolean(member.isLeader),
          isSelf: Boolean(member.isSelf),
          hpPercent: Number(member.hpPercent || 0),
          mpPercent: Number(member.mpPercent || 0),
          spawned: Boolean(member.spawned)
        }))
    : [];
  if (selectedEntity && !getSelectedEntity()) selectedEntity = null;

  trainingArea = rawState.trainingArea
    ? {
        name: rawState.trainingArea.name || '',
        x: Number(rawState.trainingArea.x || 0),
        y: Number(rawState.trainingArea.y || 0),
        z: Number(rawState.trainingArea.z || 0),
        region: Number(rawState.trainingArea.region || 0),
        radius: Number(rawState.trainingArea.radius || 0)
      }
    : null;
  scriptRunning = Boolean(rawState.scriptRunning);
  scriptRoute =
    scriptRunning && Array.isArray(rawState.scriptRoute)
      ? rawState.scriptRoute
          .filter((point) => point && Number.isFinite(Number(point.x)) && Number.isFinite(Number(point.y)))
          .map((point) => ({
            x: Number(point.x),
            y: Number(point.y),
            z: Number(point.z || 0),
            region: Number(point.region || 0)
          }))
      : [];

  const nextIsDungeon = Boolean(rawState.isDungeon);
  const nextDungeonName = rawState.dungeonName || '';
  const nextFloorName = rawState.floorName || '';
  const mapContextChanged = isDungeon !== nextIsDungeon || dungeonName !== nextDungeonName || floorName !== nextFloorName;
  isDungeon = nextIsDungeon;
  dungeonName = nextDungeonName;
  floorName = nextFloorName;

  updateRegionChip(isDungeon && floorName ? `${player.regionName} · ${floorName}` : player.regionName, player.region);

  const firstLoad = !hasLoadedState;
  const regionChanged = previousPlayer && previousPlayer.region !== player.region;
  hasLoadedState = true;
  if (firstLoad || regionChanged || mapContextChanged) lastTileKey = '';
  if (centerPlayerCheckbox?.checked) centerOnPlayer();

  const navigationMoving = Boolean(rawState.navigationMoving);
  if (navigationMoving) {
    wasNavigationMoving = true;
  } else if (wasNavigationMoving) {
    wasNavigationMoving = false;
    if (activeRoute?.type === 'navlink') {
      clearRoute();
      setStatus('Navlink movement finished.', true);
    }
  }

  if (activeRoute?.type === 'direct') {
    const target = activeRoute.target;
    const remaining = Math.hypot(target.x - player.x, target.y - player.y);
    if (target.region !== player.region || remaining < 12) {
      clearRoute();
    }
  }

  setPassiveStatus(`Live · ${entities.length} entities within range · ${player.name || state.selectedProfile} @ ${player.regionName}`);
  refreshMapPresentation();
  updatePendingNpcAction();
}

async function fetchMapState() {
  const profile = state.selectedProfile;
  if (!profile || requestInFlight) return;
  requestInFlight = true;
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/map`);
    if (profile !== state.selectedProfile) return;

    localPlayers = normalizeLocalPlayers(response.localPlayers);

    if (!response.sessionRunning) {
      lastSessionError = 'Start a worker for this profile to view the live map.';
      clearPendingNpcAction();
      closeNpcPanel();
      player = null;
      entities = [];
      partyMembers = [];
      localPlayers = [];
      trainingArea = null;
      scriptRunning = false;
      scriptRoute = [];
      isDungeon = false;
      dungeonName = '';
      floorName = '';
      lastTileKey = '';
      hasLoadedState = false;
      clearRoute();
      updateRegionChip('', DEFAULT_REGION_ID);
      setStatus(lastSessionError);
      renderPlayer();
      renderEntities();
      renderOverlay();
      return;
    }

    if (response.state) {
      lastSessionError = '';
      applyState(response.state);
    } else if (response.error) {
      lastSessionError = response.error;
      setStatus(response.error);
    }
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    lastSessionError = error.message;
    setStatus(error.message);
  } finally {
    requestInFlight = false;
  }
}

function updateMapCharacter() {
  if (!mapCharacter) return;
  const profile = state.selectedProfile || '';
  const character = state.profileState?.profile?.toLowerCase() === profile.toLowerCase() ? state.profileState?.character : '';
  mapCharacter.textContent = character ? `${profile} · ${character}` : profile;
}

export async function refreshMap() {
  if (!mapSection) return;
  const profile = state.selectedProfile || '';
  await loadStaticPoints(profile);
  mapSection.hidden = !profile;
  if (!profile) {
    currentProfile = '';
    clearPendingNpcAction();
    closeNpcPanel();
    liveState = null;
    player = null;
    entities = [];
    partyMembers = [];
    localPlayers = [];
    trainingArea = null;
    scriptRunning = false;
    scriptRoute = [];
    isDungeon = false;
    dungeonName = '';
    floorName = '';
    hasLoadedState = false;
    selectedEntity = null;
    lastTileKey = '';
    clearRoute();
    renderTiles();
    renderPlayer();
    renderEntities();
    renderOverlay();
    return;
  }

  updateMapCharacter();
  if (profile !== currentProfile) {
    if (currentProfile) persistMapState();
    const previousView = normalizeMapView(view);
    currentProfile = profile;
    clearPendingNpcAction();
    closeNpcPanel();
    liveState = null;
    player = null;
    entities = [];
    partyMembers = [];
    localPlayers = [];
    trainingArea = null;
    scriptRunning = false;
    scriptRoute = [];
    isDungeon = false;
    dungeonName = '';
    floorName = '';
    hasLoadedState = false;
    selectedEntity = null;
    lastTileKey = '';
    clearRoute();
    view = getStoredMapView(profile) || previousView || defaultMapView();
    if (previousView) view.zoom = previousView.zoom;
    updateRegionChip('', DEFAULT_REGION_ID);
    applyViewBox();
    refreshMapPresentation();
  }

  await fetchMapState();
}

function getMoveProfiles() {
  const active = state.selectedProfile;
  if (!active) return { profiles: [], skipped: 0 };

  const activeLower = active.toLowerCase();
  const client = findClientForProfile(active);
  const selected = new Set(
    [active, ...(state.selectedProfiles || [])]
      .filter(Boolean)
      .map((profile) => String(profile).toLowerCase())
  );
  const candidates = (client?.profiles || [active]).filter((profile) =>
    selected.has(profile.toLowerCase())
  );
  if (!candidates.some((profile) => profile.toLowerCase() === activeLower)) candidates.unshift(active);

  const profiles = candidates.filter(
    (profile) => profile.toLowerCase() === activeLower || findSessionForProfile(profile)
  );
  return { profiles, skipped: candidates.length - profiles.length };
}

async function issueMove(target, requestedMode) {
  if (!state.selectedProfile) return;
  if (!player) {
    setStatus('Start a worker and connect a character before moving.', true);
    return;
  }
  clearPendingNpcAction();
  const region = target.region || player.region;
  const destination = {
    x: Number(target.x),
    y: Number(target.y),
    region,
    name: target.name || ''
  };
  if (!Number.isFinite(destination.x) || !Number.isFinite(destination.y)) return;

  const mode = requestedMode || movementMode;
  const { profiles, skipped } = getMoveProfiles();
  if (!profiles.length) {
    setStatus('Start a worker and connect a character before moving.', true);
    return;
  }

  const applied = [];
  const errors = [];
  let activeSteps = 0;
  for (const profile of profiles) {
    const updateView = profile.toLowerCase() === state.selectedProfile.toLowerCase();
    try {
      let result;
      if (mode === 'navlink' || mode === 'no-teleport') {
        result = await moveWithNavlink(destination, mode, profile, { updateView, notify: false });
      } else {
        result = await moveDirect(destination, profile, { updateView, notify: false });
      }
      applied.push(profile);
      if (updateView) activeSteps = result?.steps || 0;
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
    void fetchMapState();
  }

  const label = destination.name ? `${destination.name} ` : '';
  const modeLabel =
    mode === 'navlink' ? 'navlink' : mode === 'no-teleport' ? 'walk-only navlink' : 'direct';
  if (profiles.length === 1 && applied.length === 1) {
    if (mode === 'navlink' || mode === 'no-teleport') {
      setStatus(
        `Following ${mode === 'no-teleport' ? 'walk-only ' : ''}navlink route to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) · ${activeSteps} step${activeSteps === 1 ? '' : 's'}`,
        true
      );
    } else {
      setStatus(
        `Moving directly to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) in region ${destination.region}`,
        true
      );
    }
    return;
  }

  if (applied.length) {
    const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
    const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
    setStatus(
      `Moving ${applied.length} profile${applied.length === 1 ? '' : 's'} ${modeLabel} to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) in region ${destination.region}${skippedText}${errorText}`,
      true
    );
    return;
  }

  setStatus(errors.join('; ') || 'Movement failed.', true);
}

async function setReverseScrollPoint(point) {
  const profile = state.selectedProfile;
  if (!profile || !point?.returnPointId) return;
  try {
    const response = await api(`/v1/profiles/${encodeURIComponent(profile)}/training`);
    const plan = response?.plan;
    if (!plan?.hasConfig) throw new Error('No character config found for this profile.');
    const request = {
      areas: plan.areas || [],
      options: {
        ...(plan.options || {}),
        useReverseScroll: true,
        reverseScrollMode: 7,
        reverseScrollTeleportId: Number(point.returnPointId)
      },
      avoidance: plan.avoidance || { avoidMonsters: [], preferMonsters: [], berserkMonsters: [], avoidMonsterCodes: [], preferMonsterCodes: [], berserkMonsterCodes: [] },
      pickup: plan.pickup || {}
    };
    const savedPlan = await saveProfileConfig(profile, 'training', request);
    if (profile.toLowerCase() === (state.selectedProfile || '').toLowerCase()) {
      window.dispatchEvent(new CustomEvent('training-plan-changed', { detail: { profile, plan: savedPlan } }));
    }
    setStatus(`Reverse scroll specified point set to '${point.name}' (#${point.returnPointId}).`, true);
  } catch (error) {
    setStatus(error.message || 'Could not set reverse scroll point.', true);
  }
}

async function setTrainingArea(x, y, region, name = '') {
  if (!state.selectedProfile) return;
  const { profiles, skipped } = getMoveProfiles();
  if (!profiles.length) {
    setStatus('Start a worker before setting a training area.', true);
    return;
  }

  const applied = [];
  const errors = [];
  for (const profile of profiles) {
    try {
      const plan = await api(`/v1/profiles/${encodeURIComponent(profile)}/map/training-area`, {
        method: 'POST',
        body: JSON.stringify({ x, y, region, name })
      });
      applied.push(profile);
      window.dispatchEvent(
        new CustomEvent('training-plan-changed', {
          detail: { profile, plan }
        })
      );
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
    void fetchMapState();
  }

  const target = `X: ${formatCoord(x)} · Y: ${formatCoord(y)} · Region ${region}`;
  if (profiles.length === 1 && applied.length === 1) {
    setStatus(`Training area set to ${target}`, true);
    return;
  }
  if (applied.length) {
    const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
    const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
    setStatus(
      `Training area set on ${applied.length} profile${applied.length === 1 ? '' : 's'} (${target})${skippedText}${errorText}`,
      true
    );
    return;
  }
  setStatus(errors.join('; ') || 'Could not set training area.', true);
}

async function moveDirect(
  target,
  profile = state.selectedProfile,
  { updateView = profile.toLowerCase() === state.selectedProfile.toLowerCase(), notify = updateView } = {}
) {
  const endpoint = `/v1/profiles/${encodeURIComponent(profile)}/map/move`;
  try {
    await api(endpoint, {
      method: 'POST',
      body: JSON.stringify({
        x: target.x,
        y: target.y,
        region: target.region,
        mode: 'direct'
      })
    });
  } catch (error) {
    throw new Error(error.message || 'Direct movement was rejected.');
  }

  if (updateView) {
    activeRoute = {
      type: 'direct',
      target
    };
    redrawActiveRoute();
  }
  if (notify) {
    const label = target.name ? `${target.name} ` : '';
    setStatus(`Moving directly to ${label}(${formatCoord(target.x)}, ${formatCoord(target.y)}) in region ${target.region}`, true);
    void fetchMapState();
  }
  return { steps: 0 };
}

export async function moveToTargetWithRoute(target, profile = state.selectedProfile) {
  if (!profile || !target) {
    throw new Error('A target and profile are required to start movement.');
  }
  const destination = {
    x: Number(target.x),
    y: Number(target.y),
    region: Number(target.region) || 0,
    name: target.name || ''
  };
  if (!Number.isFinite(destination.x) || !Number.isFinite(destination.y) || destination.region <= 0) {
    throw new Error('The target has no valid map position.');
  }

  if (currentProfile.toLowerCase() !== profile.toLowerCase() || !player) {
    await refreshMap();
  }

  const result = await moveWithNavlink(destination, 'navlink', profile, {
    updateView: true,
    notify: false
  });
  const label = destination.name ? `${destination.name} ` : '';
  setStatus(
    `Following navlink route to ${label}(${formatCoord(destination.x)}, ${formatCoord(destination.y)}) · ${result.steps} step${result.steps === 1 ? '' : 's'}`,
    true
  );
  return result;
}

async function moveWithNavlink(
  target,
  mode = 'navlink',
  profile = state.selectedProfile,
  { updateView = profile.toLowerCase() === state.selectedProfile.toLowerCase(), notify = updateView } = {}
) {
  const prefix = `/v1/profiles/${encodeURIComponent(profile)}/map`;
  const noTeleport = mode === 'no-teleport';
  let pathResponse;
  try {
    pathResponse = await api(`${prefix}/path`, {
      method: 'POST',
      body: JSON.stringify({
        x: target.x,
        y: target.y,
        region: target.region,
        noTeleport
      })
    });
  } catch (error) {
    throw new Error(error.message || 'Could not calculate a navlink path.');
  }

  const steps = Array.isArray(pathResponse?.data?.steps) ? pathResponse.data.steps : [];
  const points = [];
  const teleportSegments = [];
  if (updateView && player) points.push(toMapPoint(player.x, player.y));
  let previousPoint = points[0] || null;
  if (updateView) {
    for (const step of steps) {
      const point = toMapPoint(step.x, step.y);
      if (step.type === 'teleport') {
        if (previousPoint) teleportSegments.push({ from: previousPoint, to: point });
      } else {
        points.push(point);
      }
      previousPoint = point;
    }
  }
  const destinationPoint = toMapPoint(target.x, target.y);
  if (updateView && (!points.length || distance(points[points.length - 1], destinationPoint) > 0.5)) {
    points.push(destinationPoint);
  }

  try {
    await api(`${prefix}/move`, {
      method: 'POST',
      body: JSON.stringify({
        x: target.x,
        y: target.y,
        region: target.region,
        mode: noTeleport ? 'no-teleport' : 'navlink'
      })
    });
  } catch (error) {
    if (updateView) clearRoute();
    throw new Error(error.message || 'Navlink movement was rejected.');
  }

  if (updateView) {
    activeRoute = {
      type: 'navlink',
      target,
      points,
      teleportSegments,
      destination: destinationPoint
    };
    wasNavigationMoving = true;
    redrawActiveRoute();
  }
  if (notify) {
    const label = target.name ? `${target.name} ` : '';
    setStatus(`Following ${noTeleport ? 'walk-only ' : ''}navlink route to ${label}(${formatCoord(target.x)}, ${formatCoord(target.y)}) · ${steps.length} step${steps.length === 1 ? '' : 's'}`, true);
    void fetchMapState();
  }
  return { steps: steps.length };
}

async function executeReturnPoint(point) {
  if (!state.selectedProfile || !point?.returnPointId) return;
  clearPendingNpcAction();
  const { profiles, skipped } = getMoveProfiles();
  if (!profiles.length) {
    setStatus('Start a worker before using a return point.', true);
    return;
  }

  const applied = [];
  const errors = [];
  for (const profile of profiles) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/map/return-point`, {
        method: 'POST',
        body: JSON.stringify({ id: point.returnPointId })
      });
      applied.push(profile);
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
    clearRoute();
    void fetchMapState();
  }

  if (profiles.length === 1 && applied.length === 1) {
    setStatus(`Teleport request sent to reverse return point: ${point.name}`, true);
    return;
  }
  if (applied.length) {
    const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
    const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
    setStatus(
      `Return point teleport sent on ${applied.length} profile${applied.length === 1 ? '' : 's'}: ${point.name}${skippedText}${errorText}`,
      true
    );
    return;
  }
  setStatus(errors.join('; ') || 'Return point teleport failed.', true);
}

function isReturnPointGate(entity) {
  if (!entity || Number(entity.uid) <= 0) return false;
  if (entity.category !== 'teleporter' && entity.category !== 'npc') return false;
  const name = String(entity.name || '').toLowerCase();
  const servername = String(entity.servername || '').toLowerCase();
  return name.includes('dimensional gate') || servername.includes('_gate');
}

async function setReturnPoint(entity) {
  if (!state.selectedProfile || !entity || Number(entity.uid) <= 0) return;
  clearPendingNpcAction();
  const { profiles, skipped } = getMoveProfiles();
  if (!profiles.length) {
    setStatus('Start a worker before setting a return point.', true);
    return;
  }

  const uid = Math.trunc(Number(entity.uid));
  const applied = [];
  const errors = [];
  for (const profile of profiles) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/map/set-return-point`, {
        method: 'POST',
        body: JSON.stringify({ npcUid: uid })
      });
      applied.push(profile);
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  const gateName = entity.name || 'Dimensional Gate';
  if (profiles.length === 1 && applied.length === 1) {
    setStatus(`Return point designated at ${gateName} · UID ${uid}`, true);
    return;
  }
  if (applied.length) {
    const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
    const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
    setStatus(
      `Return point designated on ${applied.length} profile${applied.length === 1 ? '' : 's'} at ${gateName} · UID ${uid}${skippedText}${errorText}`,
      true
    );
    return;
  }
  setStatus(errors.join('; ') || 'Could not designate return point.', true);
}

async function executeTeleport(npc, link) {
  if (!state.selectedProfile) return;
  clearPendingNpcAction();
  const { profiles, skipped } = getMoveProfiles();
  if (!profiles.length) {
    setStatus('Start a worker before using a teleporter.', true);
    return;
  }

  const applied = [];
  const errors = [];
  for (const profile of profiles) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/map/teleport`, {
        method: 'POST',
        body: JSON.stringify({
          npcUid: npc.uid,
          targetId: link.targetId
        })
      });
      applied.push(profile);
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
    clearRoute();
    void fetchMapState();
  }

  const destination = `${link.zone || `destination ${link.targetId}`} (${link.regionName || `region ${link.region}`})`;
  if (profiles.length === 1 && applied.length === 1) {
    setStatus(`Teleport request sent via ${npc.name} → ${destination}`, true);
    return;
  }
  if (applied.length) {
    const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
    const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
    setStatus(
      `Teleport via ${npc.name} sent on ${applied.length} profile${applied.length === 1 ? '' : 's'} → ${destination}${skippedText}${errorText}`,
      true
    );
    return;
  }
  setStatus(errors.join('; ') || 'Teleport request failed.', true);
}

async function stopMovement() {
  if (!state.selectedProfile) return;
  clearPendingNpcAction();
  const { profiles, skipped } = getMoveProfiles();
  if (!profiles.length) {
    setStatus('Start a worker before stopping movement.', true);
    return;
  }

  const applied = [];
  const errors = [];
  for (const profile of profiles) {
    try {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/map/stop`, {
        method: 'POST',
        body: JSON.stringify({})
      });
      applied.push(profile);
    } catch (error) {
      errors.push(`${profile}: ${error.message}`);
    }
  }

  if (applied.some((profile) => profile.toLowerCase() === state.selectedProfile.toLowerCase())) {
    clearRoute();
    void fetchMapState();
  }

  if (profiles.length === 1 && applied.length === 1) {
    setStatus('Stopped navlink movement.', true);
    return;
  }
  if (applied.length) {
    const skippedText = skipped > 0 ? ` · skipped ${skipped} stopped` : '';
    const errorText = errors.length ? ` · failed: ${errors.join('; ')}` : '';
    setStatus(
      `Stopped movement on ${applied.length} profile${applied.length === 1 ? '' : 's'}${skippedText}${errorText}`,
      true
    );
    return;
  }
  setStatus(errors.join('; ') || 'Stop movement failed.', true);
}

function handleMapClick(event) {
  if (suppressClick) {
    suppressClick = false;
    return;
  }
  const entityTarget = event.target.closest?.('.map-entity');
  if (entityTarget) return;
  clearSelection();
}

function formatRegion(regionName, region) {
  return regionName ? `${regionName} (${region})` : `Region ${region}`;
}

function showTrackedPlayerMenu(event, kindLabel, data, summaryItems, detailLoader = null) {
  const title = String(data?.name || kindLabel);
  const loader = detailLoader || (() => data);
  const items = [...summaryItems];
  if (Number.isFinite(Number(data?.x)) && Number.isFinite(Number(data?.y))) {
    items.push({
      label: 'Center on player',
      icon: 'crosshair',
      action: () => {
        const point = toMapPoint(data.x, data.y);
        centerOnPoint(point.x, point.y);
      }
    });
  }
  items.push(
    { separator: true },
    {
      label: 'Open info',
      icon: 'info',
      action: () => void openInspector(title, kindLabel, loader, data?.profile || state.selectedProfile)
    },
    {
      label: 'Copy info',
      icon: 'copy',
      action: () =>
        void (async () => {
          try {
            await copyJsonInfo(`${title} info`, await loader());
          } catch (error) {
            setStatus(error.message || `Could not copy ${title} info.`, true);
          }
        })()
    }
  );
  mapContextMenu.show(event.clientX, event.clientY, items);
}

function showMapContextMenu(event) {
  event.preventDefault();
  event.stopPropagation();
  const entityTarget = event.target.closest?.('.map-entity');
  if (entityTarget) {
    const uid = Number(entityTarget.dataset.uid || 0);
    const category = entityTarget.dataset.kind || '';
    const entity = entities.find((item) => item.uid === uid && item.category === category) || entities.find((item) => item.uid === uid);
    if (entity) {
      selectEntity(entity.uid, entity.category, { center: false });
      const items = [...createEntityInfoItems(entity)];
      items.push(
        { separator: true },
        {
          label: 'Open info',
          icon: 'info',
          action: () => void openInspector(entity.name || getEntityTypeLabel(entity), getEntityTypeLabel(entity), () => fetchEntityDetails(entity))
        },
        {
          label: 'Copy info',
          icon: 'copy',
          action: () => void copyEntityDetails(entity)
        }
      );
      if (isReturnPointGate(entity)) {
        items.push({ separator: true });
        items.push({
          label: 'Set as return point',
          icon: 'map-pin',
          action: () => void setReturnPoint(entity)
        });
      }
      const npcServices = getNpcServices(entity).filter((service) => ACTIONABLE_NPC_SERVICES.has(service));
      if (npcServices.length) {
        const inRange = isNpcInRange(entity);
        items.push({ separator: true });
        for (const service of npcServices) {
          items.push({
            label: `${inRange ? 'Open' : 'Travel & open'} ${getNpcServiceDisplayName(service)}`,
            icon: service === 'shop' ? 'shopping-cart' : 'archive',
            action: () => void requestNpcService(entity, service)
          });
        }
      }
      items.push(
        { separator: true },
        {
          label: `Move to ${entity.name}`,
          icon: 'mouse-pointer-click',
          action: () => issueMove({ x: entity.x, y: entity.y, region: entity.region, name: entity.name }, 'direct')
        },
        {
          label: 'Move with navlink',
          icon: 'route',
          action: () => issueMove({ x: entity.x, y: entity.y, region: entity.region, name: entity.name }, 'navlink')
        },
        {
          label: 'Move without teleporting',
          icon: 'footprints',
          action: () => issueMove({ x: entity.x, y: entity.y, region: entity.region, name: entity.name }, 'no-teleport')
        }
      );
      if (entity.category === 'return-point' && entity.returnPointId) {
        items.push({
          label: 'Set as reverse scroll specified point',
          icon: 'map-pin',
          action: () => void setReverseScrollPoint(entity)
        });
        items.push({
          label: 'Teleport to return point',
          icon: 'door-open',
          action: () => void executeReturnPoint(entity)
        });
      }
      items.push({
        label: 'Set training area',
        icon: 'flag',
        action: () => void setTrainingArea(entity.x, entity.y, entity.region, entity.name)
      });

      if (entity.category === 'teleporter' && entity.links.length) {
        items.push({ separator: true });
        items.push({
          label: 'Teleport actions',
          icon: 'door-open',
          submenu: entity.links.map((link) => ({
            label: `${link.zone || `Destination ${link.targetId}`} · ${link.regionName || `Region ${link.region}`} · ${link.fee}g`,
            icon: 'map-pin',
            action: () => executeTeleport(entity, link)
          }))
        });
      }

      items.push({ separator: true });
      items.push({
        label: 'Center on entity',
        icon: 'crosshair',
        action: () => selectEntity(entity.uid, entity.category, { center: true })
      });
      items.push({
        label: 'Clear selection',
        icon: 'x',
        action: clearSelection
      });
      mapContextMenu.show(event.clientX, event.clientY, items);
      return;
    }
  }

  const partyMarker = event.target.closest?.('.map-party-player');
  if (partyMarker) {
    const name = String(partyMarker.getAttribute('data-player-name') || '');
    const member = partyMembers.find((item) => String(item.name || '').toLowerCase() === name.toLowerCase());
    if (member) {
      const partyLocal = localPlayers.find((item) => String(item.name || '').toLowerCase() === String(member.name || '').toLowerCase());
      showTrackedPlayerMenu(
        event,
        'Party member',
        member,
        [
          createInfoItem(`Party member · ${member.name}${member.isLeader ? ' · Leader' : ''}`, 'users'),
          createInfoItem(`Level: ${member.level} · HP: ${member.hpPercent}% · MP: ${member.mpPercent}%`, 'heart-pulse'),
          createInfoItem(`X: ${formatCoord(member.x)} · Y: ${formatCoord(member.y)} · ${formatRegion(member.regionName, member.region)}`, 'map-pin')
        ],
        getPartyMemberDetailLoader(member)
      );
      return;
    }
  }

  const localMarker = event.target.closest?.('.map-local-player');
  if (localMarker) {
    const name = String(localMarker.getAttribute('data-player-name') || '');
    const local = localPlayers.find((item) => String(item.name || '').toLowerCase() === name.toLowerCase());
    if (local) {
      showTrackedPlayerMenu(
        event,
        'Local player',
        local,
        [
          createInfoItem(`Local player · ${local.name}`, 'user-round'),
          createInfoItem(`Profile: ${local.profile || '—'} · Session: ${local.sessionId || '—'}`, 'server'),
          createInfoItem(`Level: ${local.level}${local.race ? ` · ${local.race}` : ''} · In party: ${local.inParty ? 'Yes' : 'No'}`, 'star'),
          createInfoItem(`X: ${formatCoord(local.x)} · Y: ${formatCoord(local.y)} · Region: ${local.region}`, 'map-pin')
        ],
        () => fetchPlayerDetails(local.profile)
      );
      return;
    }
  }

  if (event.target.closest?.('#map-player') && player) {
    showTrackedPlayerMenu(
      event,
      'You',
      player,
      [
        createInfoItem(`You · ${player.name || state.selectedProfile}`, 'user-round'),
        createInfoItem(`Level: ${player.level} · HP: ${player.hp}/${player.maxHp}`, 'heart-pulse'),
        createInfoItem(`X: ${formatCoord(player.x)} · Y: ${formatCoord(player.y)} · ${formatRegion(player.regionName, player.region)}`, 'map-pin')
      ],
      () => fetchPlayerDetails(state.selectedProfile)
    );
    return;
  }

  if (!player) {
    mapContextMenu.show(event.clientX, event.clientY, [
      {
        label: 'Start a worker and connect a character to move',
        icon: 'info',
        disabled: true,
        action: () => {}
      }
    ]);
    return;
  }

  const world = screenToWorldPoint(event.clientX, event.clientY);
  const items = [
    ...createLocationInfoItems(world.x, world.y, player.region),
    { separator: true },
    {
      label: 'Move here',
      icon: 'mouse-pointer-click',
      action: () => issueMove({ x: world.x, y: world.y, region: player.region }, 'direct')
    },
    {
      label: 'Move here with navlink',
      icon: 'route',
      action: () => issueMove({ x: world.x, y: world.y, region: player.region }, 'navlink')
    },
    {
      label: 'Move here without teleporting',
      icon: 'footprints',
      action: () => issueMove({ x: world.x, y: world.y, region: player.region }, 'no-teleport')
    },
    {
      label: 'Set training area',
      icon: 'flag',
      action: () => void setTrainingArea(world.x, world.y, player.region)
    },
    { separator: true },
    {
      label: 'Stop movement',
      icon: 'octagon',
      action: () => void stopMovement()
    }
  ];
  if (selectedEntity) {
    items.push({ separator: true });
    items.push({
      label: 'Clear selection',
      icon: 'x',
      action: clearSelection
    });
  }
  mapContextMenu.show(event.clientX, event.clientY, items);
}

function updateCursorCoordinates(event) {
  if (!cursorCoords) return;
  const world = screenToWorldPoint(event.clientX, event.clientY);
  cursorCoords.textContent = `X: ${formatCoord(world.x)} · Y: ${formatCoord(world.y)}`;
}

function initViewportInteractions() {
  viewport.addEventListener('click', handleMapClick);
  viewport.addEventListener('contextmenu', showMapContextMenu);
  viewport.addEventListener('auxclick', (event) => {
    if (event.button === 1) event.preventDefault();
  });
  viewport.addEventListener('pointerdown', (event) => {
    if (event.button !== 1) return;
    event.preventDefault();
    dragging = true;
    dragMoved = false;
    dragStart = {
      clientX: event.clientX,
      clientY: event.clientY,
      centerX: view.centerX,
      centerY: view.centerY
    };
    viewport.setPointerCapture?.(event.pointerId);
  });
  viewport.addEventListener('pointermove', (event) => {
    updateCursorCoordinates(event);
    if (!dragging || !dragStart) return;
    const rect = viewport.getBoundingClientRect();
    const dx = event.clientX - dragStart.clientX;
    const dy = event.clientY - dragStart.clientY;
    if (Math.abs(dx) > 4 || Math.abs(dy) > 4) dragMoved = true;
    if (dragMoved && centerPlayerCheckbox?.checked) centerPlayerCheckbox.checked = false;
    if (!dragMoved) return;
    const { width, height } = getViewSize();
    view.centerX = dragStart.centerX - (dx / rect.width) * width;
    view.centerY = dragStart.centerY - (dy / rect.height) * height;
    applyViewBox();
    renderPlayer();
    renderEntities();
    redrawActiveRoute();
    viewport.style.cursor = 'grabbing';
  });
  const endDrag = (event) => {
    if (!dragging) return;
    dragging = false;
    if (dragMoved) {
      suppressClick = true;
      setTimeout(() => {
        suppressClick = false;
      }, 0);
    }
    dragStart = null;
    viewport.style.cursor = '';
    viewport.releasePointerCapture?.(event.pointerId);
  };
  viewport.addEventListener('pointerup', endDrag);
  viewport.addEventListener('pointercancel', endDrag);
  viewport.addEventListener(
    'wheel',
    (event) => {
      event.preventDefault();
      const factor = event.deltaY < 0 ? 1.14 : 1 / 1.14;
      zoomAt(event.clientX, event.clientY, view.zoom * factor);
      if (centerPlayerCheckbox?.checked) centerOnPlayer();
      renderPlayer();
      renderEntities();
      renderOverlay();
      redrawActiveRoute();
    },
    { passive: false }
  );
  viewport.addEventListener('keydown', (event) => {
    const step = 80 / view.zoom;
    if (event.key === 'ArrowLeft') view.centerX -= step;
    else if (event.key === 'ArrowRight') view.centerX += step;
    else if (event.key === 'ArrowUp') view.centerY -= step;
    else if (event.key === 'ArrowDown') view.centerY += step;
    else if (event.key === 'Home') {
      centerOnPlayer();
      renderPlayer();
      renderEntities();
      redrawActiveRoute();
      event.preventDefault();
      return;
    } else return;
    event.preventDefault();
    applyViewBox();
    renderPlayer();
    renderEntities();
    redrawActiveRoute();
  });
}

function bindControls() {
  npcPanelCloseButton?.addEventListener('click', closeNpcPanel);
  inspectorCloseButton?.addEventListener('click', closeInspector);
  inspectorPanel?.addEventListener('click', (event) => {
    if (event.target === inspectorPanel) closeInspector();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && inspectorPanel && !inspectorPanel.hidden) {
      closeInspector();
      event.preventDefault();
    }
  });
  inspectorCopyButton?.addEventListener('click', () => {
    if (inspectorData) void copyJsonInfo(`${inspectorTitle?.textContent || 'Map'} info`, inspectorData);
  });
  for (const button of modeButtons) {
    button.addEventListener('click', () => setMovementMode(button.dataset.mapMode));
  }
  showLabelsToggle?.addEventListener('change', () => {
    renderPlayer();
    renderEntities();
    renderOverlay();
    persistMapState();
  });
  showGridToggle?.addEventListener('change', () => {
    renderGrid();
    persistMapState();
  });
  showNavmeshToggle?.addEventListener('change', () => {
    navmeshKey = '';
    navmeshCells = [];
    renderNavmesh();
    if (showNavmeshToggle.checked) scheduleNavmeshRefresh();
    persistMapState();
  });
  zoomInButton?.addEventListener('click', () => {
    const rect = viewport.getBoundingClientRect();
    zoomAt(rect.left + rect.width / 2, rect.top + rect.height / 2, view.zoom * 1.2);
    if (centerPlayerCheckbox?.checked) centerOnPlayer();
    renderPlayer();
    renderEntities();
    renderOverlay();
    redrawActiveRoute();
  });
  zoomOutButton?.addEventListener('click', () => {
    const rect = viewport.getBoundingClientRect();
    zoomAt(rect.left + rect.width / 2, rect.top + rect.height / 2, view.zoom / 1.2);
    if (centerPlayerCheckbox?.checked) centerOnPlayer();
    renderPlayer();
    renderEntities();
    renderOverlay();
    redrawActiveRoute();
  });
  centerPlayerCheckbox?.addEventListener('change', () => {
    if (centerPlayerCheckbox.checked) centerOnPlayer();
    renderPlayer();
    renderEntities();
    renderOverlay();
    redrawActiveRoute();
    persistMapState();
  });
  stopMoveButton?.addEventListener('click', () => void stopMovement());
  for (const [key, checkbox] of Object.entries(mapFilterToggles)) {
    checkbox?.addEventListener('change', () => {
      mapFilters[key] = checkbox.checked;
      persistMapState();
      renderPlayer();
      renderEntities();
    });
  }
  for (const input of monsterTypeFilterInputs) {
    input.addEventListener('change', () => {
      const type = input.dataset.monsterType || 'Unknown';
      mapFilters.monsterTypes[type] = input.checked;
      persistMapState();
      renderPlayer();
      renderEntities();
    });
  }
}

export function initMap() {
  if (!mapSection || !canvas) return;
  if (centerPlayerCheckbox) centerPlayerCheckbox.checked = savedMapState.center !== false;
  if (showLabelsToggle) showLabelsToggle.checked = savedMapState.labels !== false;
  if (showGridToggle) showGridToggle.checked = savedMapState.grid !== false;
  if (showNavmeshToggle) showNavmeshToggle.checked = Boolean(savedMapState.navmesh);
  for (const [key, checkbox] of Object.entries(mapFilterToggles)) {
    if (checkbox) checkbox.checked = mapFilters[key] !== false;
  }
  for (const input of monsterTypeFilterInputs) {
    const type = input.dataset.monsterType || 'Unknown';
    input.checked = mapFilters.monsterTypes[type] !== false;
  }
  bindControls();
  window.addEventListener('inventory-changed', (event) => {
    if (!inspectorPanel || inspectorPanel.hidden || !inspectorLoader) return;
    const changedProfile = String(event?.detail?.profile || state.selectedProfile || '').toLowerCase();
    if (inspectorProfile && changedProfile && changedProfile !== inspectorProfile.toLowerCase()) return;
    void refreshInspector();
  });
  window.addEventListener('reverse-scroll-point-selection', (event) => {
    const detail = event?.detail || {};
    const profile = String(detail.profile || state.selectedProfile || '');
    if (profile && profile.toLowerCase() !== (state.selectedProfile || '').toLowerCase()) return;
    const teleportId = Number(detail.teleportId) || 0;
    setStatus(
      'Select a reverse return point on the map, right-click it and choose "Set as reverse scroll specified point".',
      true
    );
    if (!state.selectedProfile) return;
    void loadStaticPoints().then(() => {
      if (!teleportId || !player) return;
      const point = staticPoints.returnPoints.find((item) => Number(item.id) === teleportId);
      if (!point) return;
      const target = toMapPoint(point.x, point.y);
      centerOnPoint(target.x, target.y);
    });
  });
  playerGroup?.addEventListener('click', (event) => {
    if (!player) return;
    event.stopPropagation();
    void openInspector(player.name || state.selectedProfile || 'You', 'You', () =>
      fetchPlayerDetails(state.selectedProfile)
    );
  });
  if (state.selectedProfile) void loadStaticPoints();
  initViewportInteractions();
  updateRegionChip('', DEFAULT_REGION_ID);
  applyViewBox();
  refreshMapPresentation();
  pollTimer = setInterval(() => {
    if (!isPageFocused()) return;
    if (!viewElement || viewElement.hidden) return;
    if (!state.selectedProfile) return;
    void refreshMap();
  }, POLL_INTERVAL_MS);
}
