import { api, saveProfileConfig } from '../api.js';
import { state, findClientForProfile, findSessionForProfile, isNavMeshEnabledForProfile } from '../state.js';
import { createContextMenu } from '../ui/context-menu.js';
import { renderSm2Text } from '../ui/sm2.js';
import { attachItemTooltip } from '../ui/item-tooltip.js';
import { attachSkillTooltip } from '../ui/skill-tooltip.js';
import { openItemContextMenu } from '../ui/item-context-menu.js';
import { createItemIconElement } from '../ui/item-icon.js';
import { getItemIconUrl } from '../ui/item-info-service.js';
import { isPageFocused } from '../ui/page-focus.js';
import { setViewStatus } from '../ui/dom.js';
import {
  SECTOR_SIZE,
  SECTOR_X_ORIGIN,
  SECTOR_Y_ORIGIN,
  DEFAULT_REGION_ID,
  MIN_ZOOM,
  MAX_ZOOM,
  BASE_VIEW_WIDTH,
  BASE_VIEW_HEIGHT,
  clamp,
  sectorCenterX,
  sectorCenterY,
  getSectorOrigins,
  defaultMapView,
  normalizeMapView,
  toMapPoint,
  toWorldPoint,
  distance,
  getViewSize as getMapViewSize,
  screenToMap as cameraScreenToMap,
  screenToWorldPoint as cameraScreenToWorldPoint,
  zoomAt as cameraZoomAt,
  centerOnPoint as cameraCenterOnPoint,
  getVisibleWorldBounds as cameraVisibleWorldBounds,
  getProjectionMatrix,
  getPixelsPerMapUnit
} from './map/map-camera.js';
import { mapAssetCache, resolveMapClientKey } from './map/map-cache.js';
import { createHttpMapDataSource, normalizeEntities, normalizeLocalPlayers, applyMapDelta, getEntityKey } from './map/map-data-source.js';
import { createMapActions, isReturnPointGate } from './map/map-actions.js';
import { createMapRenderer } from './map/map-renderer-webgl.js';

const POLL_INTERVAL_MS = 1000;
const POLL_RATE_OPTIONS = [1000, 500, 250, 100];
const MAP_STATE_STORAGE_KEY = 'oasisbot.manager.mapState';
const NAVMESH_MIN_ZOOM = 0.3;

function loadSavedMapState() {
  try {
    const parsed = JSON.parse(localStorage.getItem(MAP_STATE_STORAGE_KEY) || '{}');
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

const savedMapState = loadSavedMapState();
let mapViews = savedMapState.views && typeof savedMapState.views === 'object' ? { ...savedMapState.views } : {};

const viewElement = document.getElementById('view-map');
const mapSection = document.getElementById('map-section');
const viewport = document.getElementById('map-viewport');
const canvas = document.getElementById('map-canvas');
const labelCanvas = document.getElementById('map-label-overlay');
const regionNameElement = document.getElementById('map-region-name');
const zoomLabel = document.getElementById('map-zoom-label');
const cursorCoords = document.getElementById('map-cursor-coords');
const tooltip = document.getElementById('map-tooltip');
const mapLayout = document.querySelector('.map-layout');
const mapLegend = document.getElementById('map-legend');
const npcPanel = document.getElementById('map-npc-panel');
const npcPanelTitle = document.getElementById('map-npc-panel-title');
const npcPanelSubtitle = document.getElementById('map-npc-panel-subtitle');
const npcPanelStatus = document.getElementById('map-npc-panel-status');
const npcPanelContent = document.getElementById('map-npc-panel-content');
const npcPanelCloseButton = document.getElementById('map-npc-panel-close');
const pathPanel = document.getElementById('map-path-panel');
const pathPanelTitle = document.getElementById('map-path-panel-title');
const pathPanelSubtitle = document.getElementById('map-path-panel-subtitle');
const pathPanelStatus = document.getElementById('map-path-panel-status');
const pathPanelContent = document.getElementById('map-path-panel-content');
const pathPanelCloseButton = document.getElementById('map-path-panel-close');
const inspectorPanel = document.getElementById('map-inspector-panel');
const inspectorTitle = document.getElementById('map-inspector-title');
const inspectorSubtitle = document.getElementById('map-inspector-subtitle');
const inspectorContent = document.getElementById('map-inspector-content');
const inspectorCloseButton = document.getElementById('map-inspector-close');
const inspectorCopyButton = document.getElementById('map-inspector-copy');
const NPC_INTERACT_RANGE = 25;
const ACTIONABLE_NPC_SERVICES = new Set(['shop', 'storage', 'guild-storage', 'supplies']);

const modeButtons = Array.from(document.querySelectorAll('[data-map-mode]'));
const showLabelsToggle = document.getElementById('map-show-labels');
const showGridToggle = document.getElementById('map-show-grid');
const mapLayerSelect = document.getElementById('map-layer-select');
const pollRateSelect = document.getElementById('map-poll-rate');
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
const savedMonsterTypes = savedMapFilters.monsterTypes && typeof savedMapFilters.monsterTypes === 'object' ? savedMapFilters.monsterTypes : {};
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
let liveEntities = [];
let partyMembers = [];
let localPlayers = [];
let trainingArea = null;
let scriptRoute = [];
let scriptRunning = false;
let isDungeon = false;
let dungeonName = '';
let floorName = '';
let mapDungeonLayers = [];
let mapDungeonLayersPromise = null;
let mapDungeonLayersProfile = '';
let mapLayer = { type: 'world', key: 'world', label: 'World', dungeonName: '', floorName: '', region: 0 };
let lastLiveLayerKey = '';
let hasLoadedState = false;
let entityElements = new Map();
let selectedEntity = null;
let movementMode = 'direct';
let view = normalizeMapView(savedMapState.lastView) || defaultMapView();
let mapStateSaveTimer = null;
let lastTileKey = '';
let activeRoute = null;
let pollTimer = null;
const savedPollMs = Number(savedMapState.pollMs);
let pollIntervalMs = POLL_RATE_OPTIONS.includes(savedPollMs) ? savedPollMs : POLL_INTERVAL_MS;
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
let navmeshObjects = [];
let navmeshEdges = [];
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
let pathfinderEnabled = false;
let pathfinderActiveNode = 'a';
let pathfinderNodes = { a: null, b: null };
let pathfinderMode = 'navmesh';
let pathfinderResult = null;
let pathfinderError = '';
let pathfinderLoading = false;
let pathfinderRequestId = 0;

let renderer = null;
let dataSource = createHttpMapDataSource();
let actions = null;
const mapContextMenu = createContextMenu();

const actionContext = {
  setStatus: (text, sticky) => setStatus(text, sticky),
  getPlayer: () => player,
  getMovementMode: () => movementMode,
  getCurrentProfile: () => currentProfile,
  setActiveRoute: (route) => {
    activeRoute = route;
    if (route?.type === 'navlink') wasNavigationMoving = true;
    refreshRendererState();
  },
  clearRoute: () => clearRoute(),
  fetchMapState: () => fetchMapState(),
  clearPendingNpcAction: () => clearPendingNpcAction(),
  refreshMap: () => refreshMap()
};
actions = createMapActions({ dataSource, ctx: actionContext });

function formatDistance(value) {
  return `${Number(value || 0).toFixed(0)}m`;
}

function formatCoord(value) {
  return Math.round(Number(value || 0));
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
        legendOpen: mapLegend ? mapLegend.open : true,
        pollMs: pollIntervalMs,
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
    const text = value.map((item) => (item && typeof item === 'object' ? JSON.stringify(item) : formatDumpValue(item))).join('; ');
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
    grid.lastChild.append(createElement('span', 'map-info-row-label', label), createElement('span', 'map-info-row-value', formatDumpValue(value)));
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
  const glyph = category === 'player' ? 'P' : category === 'monster' ? 'M' : category === 'npc' ? 'N' : category === 'teleporter' ? 'T' : category === 'item' ? 'I' : category === 'cos' ? 'C' : '?';
  const iconWrap = createElement('div', `map-info-hero-icon hero-${category || 'generic'}`);
  iconWrap.textContent = glyph;
  const body = createElement('div', 'map-info-hero-body');
  const title = createElement('div', 'map-info-hero-title', inspectorTitle?.textContent || 'Map info');
  const subtitle = createElement('div', 'map-info-hero-subtitle', inspectorSubtitle?.textContent || data?.category || '');
  const chips = createElement('div', 'map-info-chip-row');
  if (data?.category) chips.append(createMapInfoChip(String(data.category), 'accent'));
  if (data?.servername) chips.append(createMapInfoChip(String(data.servername)));
  const targeted = Boolean(data?.targeted) || (Boolean(player?.targetId) && player.targetId === data?.uniqueId) || (Boolean(player?.targetId) && player.targetId === player?.uid);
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
    details.push(['Binding options', item.bindingOptions.map((option) => `${option.type ?? '?'} slot ${option.slot ?? '?'} #${option.id ?? '?'} = ${option.value ?? '?'}`).join(' · ')]);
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
  slotElement.title = item ? `${label} · Slot ${slot} · ${itemLabel}${Number(item.optLevel || item.plus || 0) > 0 ? ` (+${item.optLevel ?? item.plus})` : ''}` : `${label} · Slot ${slot}`;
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
    layout.append(createMapInfoGearPanel('Equipment', equipment, mapEquipmentSlotPositions, mapEquipmentSlotLabels, 'equipped'));
  }
  if (hasAvatars) {
    layout.append(createMapInfoGearPanel('Avatars', avatars, mapAvatarSlotPositions, mapAvatarSlotLabels, 'avatars'));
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
  const scalarEntries = Object.entries(info || {}).filter(([key, value]) => !['equipment', 'avatars', 'guild', 'stall'].includes(key) && value !== null && typeof value !== 'object');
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
  closePathPanel();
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
  const text = links.map((link) => `${link.zone || link.zoneCode || `Target ${link.targetId}`} -> ${link.regionName || `Region ${link.region}`} (${link.fee ?? 0}g)`).join('; ');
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
  staticPointsPromise = dataSource
    .requestStaticPoints(profile)
    .then((data) => {
      if (staticPointsProfile !== profile) return;
      staticPoints = {
        npcs: Array.isArray(data?.npcs) ? data.npcs : [],
        returnPoints: Array.isArray(data?.returnPoints) ? data.returnPoints : [],
        groundTeleports: Array.isArray(data?.groundTeleports) ? data.groundTeleports : []
      };
      rebuildNpcServices();
      rebuildDisplayedEntities();
      refreshRendererState();
      if (player) void fetchMapState();
    })
    .catch((error) => {
      staticPointsPromise = null;
      console.warn('Could not load static map points:', error);
    });
  return staticPointsPromise;
}

function mapDungeonLayerKey(entry) {
  return `dungeon:${Number(entry?.region) || 0}:${entry?.floorName || ''}`;
}

function makeWorldMapLayer() {
  return { type: 'world', key: 'world', label: 'World', dungeonName: '', floorName: '', region: 0 };
}

function makeDungeonMapLayer(entry) {
  const region = Number(entry?.region) || 0;
  const dungeon = entry?.dungeonName || '';
  const floor = entry?.floorName || '';
  const floorLabel = entry?.label || floor;
  return {
    type: 'dungeon',
    key: mapDungeonLayerKey({ region, floorName: floor }),
    label: [dungeon, floorLabel].filter(Boolean).join(' · ') || `Dungeon ${region}`,
    dungeonName: dungeon,
    floorName: floor,
    region,
    minX: Number.isFinite(Number(entry?.minX)) ? Number(entry.minX) : NaN,
    minY: Number.isFinite(Number(entry?.minY)) ? Number(entry.minY) : NaN,
    maxX: Number.isFinite(Number(entry?.maxX)) ? Number(entry.maxX) : NaN,
    maxY: Number.isFinite(Number(entry?.maxY)) ? Number(entry.maxY) : NaN
  };
}

function getEffectiveMapContext() {
  if (mapLayer.type === 'dungeon') {
    return {
      isDungeon: true,
      dungeonName: mapLayer.dungeonName,
      floorName: mapLayer.floorName,
      region: mapLayer.region
    };
  }
  return { isDungeon: false, dungeonName: '', floorName: '', region: DEFAULT_REGION_ID };
}

function getLiveLayerKey() {
  if (!player || !isDungeon) return 'world';
  return `dungeon:${Number(player.region) || 0}:${floorName || ''}`;
}

function isLiveLayerSelected() {
  if (mapLayer.type === 'world') return Boolean(player) && !isDungeon;
  if (!player || !isDungeon) return false;
  return Number(mapLayer.region) === Number(player.region) && mapLayer.dungeonName === dungeonName && mapLayer.floorName === floorName;
}

function populateMapLayerSelect() {
  if (!mapLayerSelect) return;
  mapLayerSelect.replaceChildren();
  const worldOption = document.createElement('option');
  worldOption.value = 'world';
  worldOption.textContent = 'World';
  mapLayerSelect.append(worldOption);

  const groups = new Map();
  for (const entry of mapDungeonLayers) {
    if (!entry?.dungeonName || !entry?.floorName) continue;
    const key = entry.dungeonName;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(entry);
  }
  for (const [dungeonNameValue, entries] of groups) {
    const group = document.createElement('optgroup');
    group.label = dungeonNameValue;
    for (const entry of entries) {
      const option = document.createElement('option');
      option.value = mapDungeonLayerKey(entry);
      option.textContent = entry.label || entry.floorName;
      group.append(option);
    }
    mapLayerSelect.append(group);
  }
  if (mapLayer.type === 'dungeon' && !Array.from(mapLayerSelect.options).some((option) => option.value === mapLayer.key)) {
    const option = document.createElement('option');
    option.value = mapLayer.key;
    option.textContent = mapLayer.label;
    mapLayerSelect.append(option);
  }
  mapLayerSelect.value = mapLayer.type === 'dungeon' ? mapLayer.key : 'world';
}

function loadDungeonLayers(profile = state.selectedProfile) {
  if (!profile) return Promise.resolve();
  if (mapDungeonLayersPromise && mapDungeonLayersProfile === profile) return mapDungeonLayersPromise;
  mapDungeonLayersProfile = profile;
  mapDungeonLayersPromise = dataSource
    .requestDungeonLayers(profile)
    .then((data) => {
      if (mapDungeonLayersProfile !== profile) return;
      mapDungeonLayers = Array.isArray(data?.layers) ? data.layers : [];
      populateMapLayerSelect();
    })
    .catch((error) => {
      mapDungeonLayersPromise = null;
      console.warn('Could not load dungeon layers:', error);
    });
  return mapDungeonLayersPromise;
}

function updateMapLayerChip() {
  if (mapLayer.type === 'dungeon') {
    updateRegionChip(mapLayer.label, mapLayer.region);
  } else if (player) {
    updateRegionChip(player.regionName, player.region);
  } else {
    updateRegionChip('World', DEFAULT_REGION_ID);
  }
}

function centerOnSelectedLayer() {
  if (mapLayer.type !== 'dungeon') {
    if (player && isLiveLayerSelected()) {
      const point = toMapPoint(player.x, player.y);
      centerOnPoint(point.x, point.y);
    } else {
      centerOnPoint(sectorCenterX(SECTOR_X_ORIGIN), -sectorCenterY(SECTOR_Y_ORIGIN));
    }
    return;
  }
  const hasBounds = [mapLayer.minX, mapLayer.minY, mapLayer.maxX, mapLayer.maxY].every(Number.isFinite);
  if (!hasBounds) {
    centerOnPoint(0, 0);
    return;
  }
  const spanX = Math.max(80, mapLayer.maxX - mapLayer.minX);
  const spanY = Math.max(80, mapLayer.maxY - mapLayer.minY);
  const rect = viewport?.getBoundingClientRect?.();
  const aspect = rect && rect.width > 0 && rect.height > 0 ? rect.width / rect.height : 1.4;
  view.zoom = clamp(BASE_VIEW_HEIGHT / (Math.max(spanY, spanX / aspect) * 1.15), MIN_ZOOM, 3);
  view.centerX = (mapLayer.minX + mapLayer.maxX) / 2;
  view.centerY = -(mapLayer.minY + mapLayer.maxY) / 2;
  applyViewBox();
}

function applyMapLayer(layer, { center = false } = {}) {
  const next = layer?.type === 'dungeon' ? layer : makeWorldMapLayer();
  const changed = mapLayer.key !== next.key || mapLayer.type !== next.type;
  mapLayer = next;
  if (mapLayerSelect) mapLayerSelect.value = mapLayer.type === 'dungeon' ? mapLayer.key : 'world';
  rebuildDisplayedEntities();
  updateMapLayerChip();
  if (changed) {
    clearNavmesh();
    if (showNavmeshToggle?.checked) scheduleNavmeshRefresh();
  }
  if (center) centerOnSelectedLayer();
  refreshRendererState();
  applyViewBox();
}

function selectMapLayerByKey(key, options = {}) {
  if (key === 'world') {
    applyMapLayer(makeWorldMapLayer(), options);
    return;
  }
  const entry = mapDungeonLayers.find((item) => mapDungeonLayerKey(item) === key);
  if (entry) applyMapLayer(makeDungeonMapLayer(entry), options);
}

function getDungeonLayerMenuItemsForLink(link) {
  if (!link) return [];
  const region = Number(link.region) || 0;
  const isDungeon = Boolean(link.dungeon) || (region & 0x8000) !== 0;
  if (!isDungeon) return [];
  const name = link.name || link.code || `Region ${region}`;
  const layers = mapDungeonLayers.filter((entry) => Number(entry?.region) === region);
  if (!layers.length) {
    return [{ label: `${name} (map unavailable)`, icon: 'map', disabled: true, action: () => {} }];
  }
  if (layers.length === 1) {
    return [
      {
        label: name,
        icon: 'map',
        action: () => selectMapLayerByKey(mapDungeonLayerKey(layers[0]), { center: true })
      }
    ];
  }
  return [
    {
      label: name,
      icon: 'map',
      submenu: layers.map((layer) => ({
        label: layer.label || layer.floorName || `Floor ${layer.region}`,
        icon: 'layers',
        action: () => selectMapLayerByKey(mapDungeonLayerKey(layer), { center: true })
      }))
    }
  ];
}

function syncMapLayerToLive() {
  const liveKey = getLiveLayerKey();
  if (liveKey === lastLiveLayerKey) return;
  lastLiveLayerKey = liveKey;
  if (liveKey === 'world') {
    if (mapLayer.type !== 'world') {
      applyMapLayer(makeWorldMapLayer(), { center: Boolean(centerPlayerCheckbox?.checked) });
    }
    return;
  }
  const entry = mapDungeonLayers.find((item) => mapDungeonLayerKey(item) === liveKey);
  const next = entry ? makeDungeonMapLayer(entry) : makeDungeonMapLayer({ region: player?.region, dungeonName, floorName });
  if (mapLayer.key !== next.key) {
    applyMapLayer(next, { center: Boolean(centerPlayerCheckbox?.checked) });
  }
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
    case 'supplies':
      return 'supplies';
    default:
      return String(service || '');
  }
}

function getStaticEntitiesForLayer() {
  const layer = getEffectiveMapContext();
  const isDungeonLayer = layer.isDungeon;
  const currentRegion = Number(layer.region) || 0;
  const result = [];
  const include = (item) => (isDungeonLayer ? Boolean(item.dungeon) && Number(item.region) === currentRegion : !item.dungeon);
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

function mergeStaticEntities(liveList = [], staticEntities = getStaticEntitiesForLayer()) {
  if (!staticEntities.length) return liveList;
  const merged = [...liveList];
  for (const candidate of staticEntities) {
    const duplicate = liveList.some((live) => {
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

function rebuildDisplayedEntities() {
  const liveList = isLiveLayerSelected() ? liveEntities : [];
  entities = mergeStaticEntities(liveList);
  if (selectedEntity && !entities.some((entity) => getEntityKey(entity) === selectedEntity)) {
    selectedEntity = null;
  }
}

function setStatus(text, sticky = false) {
  const value = String(text || '');
  lastStatusText = value;
  setViewStatus('map', value);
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
  closePathPanel();
  activeNpcPanel = { code, service, name: name || code };
  npcPanel.hidden = false;
  if (mapLayout) mapLayout.classList.add('has-npc-panel');
  if (npcPanelTitle) npcPanelTitle.textContent = name || code;
  if (npcPanelSubtitle) {
    npcPanelSubtitle.textContent = `${service === 'shop' ? 'Shop' : service === 'supplies' ? 'Supplies' : service === 'guild-storage' ? 'Guild storage' : 'Storage keeper'} · ${code}`;
  }
  if (npcPanelContent) npcPanelContent.replaceChildren();
  setNpcPanelStatus('Loading...');
  const requestId = ++npcPanelRequestId;
  if (service === 'shop') void loadNpcShopPanel(code, requestId);
  else if (service === 'supplies') void loadNpcSuppliesPanel(code, requestId);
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
  window.dispatchEvent(new CustomEvent('inventory-changed', { detail: { profile: state.selectedProfile } }));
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

async function loadNpcSuppliesPanel(code, requestId) {
  let data;
  try {
    data = await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/npc-supplies/${encodeURIComponent(code)}`);
  } catch (error) {
    if (requestId === npcPanelRequestId) setNpcPanelStatus(error.message);
    return;
  }
  if (requestId !== npcPanelRequestId || !npcPanelContent) return;
  const rewards = Array.isArray(data?.rewards) ? data.rewards : [];
  if (!rewards.length) {
    setNpcPanelStatus('No supply rewards are available for this character.');
    return;
  }

  npcPanelContent.replaceChildren();
  setNpcPanelStatus(`${rewards.length} supplies available · level ${data?.level ?? player?.level ?? 0}`);

  const list = createElement('div', 'map-npc-items');
  for (const reward of rewards) {
    const row = createElement('div', 'map-npc-item');
    const info = createElement('div', 'map-npc-item-info');
    const name = reward.name || reward.codeName || `Item #${reward.rewardId}`;
    const amount = Math.max(1, Math.trunc(Number(reward.amount) || 1));
    info.append(createElement('div', 'map-npc-item-name', name), createElement('div', 'map-npc-item-meta', `x${amount} · Lv ${reward.minLevel ?? 1}-${reward.maxLevel ?? 70}${reward.codeName ? ` · ${reward.codeName}` : ''}`));
    const actions = createElement('div', 'map-npc-item-actions');
    const claimButton = createElement('button', 'map-npc-action-button', 'Claim');
    claimButton.type = 'button';
    claimButton.addEventListener('click', async () => {
      for (const button of list.querySelectorAll('button')) button.disabled = true;
      setNpcPanelStatus(`Claiming ${name} x${amount}...`);
      try {
        await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/npc-supplies/claim`, {
          method: 'POST',
          body: JSON.stringify({ code, rewardId: Number(reward.rewardId) })
        });
        setStatus(`Claimed ${name} x${amount} from ${activeNpcPanel?.name || code}.`, true);
        window.dispatchEvent(new CustomEvent('inventory-changed', { detail: { profile: state.selectedProfile } }));
        if (activeNpcPanel?.code === code && activeNpcPanel?.service === 'supplies') {
          const nextRequestId = ++npcPanelRequestId;
          void loadNpcSuppliesPanel(code, nextRequestId);
        }
      } catch (error) {
        setNpcPanelStatus(error.message);
        for (const button of list.querySelectorAll('button')) button.disabled = false;
      }
    });
    actions.append(claimButton);
    attachItemTooltip(row, { itemId: reward.rewardId, name }, () => state.selectedProfile);
    row.append(createNpcItemIcon(reward.rewardId), info, actions);
    list.append(row);
  }
  npcPanelContent.append(list);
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
    activity: rawPlayer.activity || '',
    activityId: Number(rawPlayer.activityId || 0),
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
    mp: Number(rawPlayer.mp || 0),
    maxMp: Number(rawPlayer.maxMp || 0),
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
  liveEntities = normalizeEntities(rawState.entities, player, getNpcServicesForCode);
  rebuildDisplayedEntities();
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
          activity: member.activity || '',
          activityId: Number(member.activityId || 0),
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
  isDungeon = nextIsDungeon;
  dungeonName = nextDungeonName;
  floorName = nextFloorName;
  syncMapLayerToLive();
  updateMapLayerChip();

  const firstLoad = !hasLoadedState;
  const regionChanged = previousPlayer && previousPlayer.region !== player.region;
  hasLoadedState = true;
  void firstLoad;
  void regionChanged;
  if (centerPlayerCheckbox?.checked && isLiveLayerSelected()) centerOnPlayer();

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
    const response = await dataSource.requestState(profile);
    if (profile !== state.selectedProfile) return;

    localPlayers = normalizeLocalPlayers(response.localPlayers);

    if (!response.sessionRunning) {
      lastSessionError = 'Start a worker for this profile to view the live map.';
      clearPendingNpcAction();
      closeNpcPanel();
      player = null;
      liveEntities = [];
      rebuildDisplayedEntities();
      partyMembers = [];
      localPlayers = [];
      trainingArea = null;
      scriptRunning = false;
      scriptRoute = [];
      isDungeon = false;
      dungeonName = '';
      floorName = '';
      hasLoadedState = false;
      clearRoute();
      updateMapLayerChip();
      setStatus(lastSessionError);
      refreshRendererState();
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

export async function refreshMap() {
  if (!mapSection) return;
  syncNavmeshControls();
  const profile = state.selectedProfile || '';
  void loadStaticPoints(profile);
  void loadDungeonLayers(profile);
  mapSection.hidden = !profile;
  if (!profile) {
    dataSource.disconnect();
    currentProfile = '';
    setViewStatus('map', '');
    clearPendingNpcAction();
    closeNpcPanel();
    liveState = null;
    player = null;
    liveEntities = [];
    entities = [];
    partyMembers = [];
    localPlayers = [];
    trainingArea = null;
    scriptRunning = false;
    scriptRoute = [];
    isDungeon = false;
    dungeonName = '';
    floorName = '';
    mapDungeonLayers = [];
    mapDungeonLayersPromise = null;
    mapDungeonLayersProfile = '';
    lastLiveLayerKey = '';
    mapLayer = makeWorldMapLayer();
    populateMapLayerSelect();
    hasLoadedState = false;
    selectedEntity = null;
    clearRoute();
    resetPathfinderState();
    refreshRendererState();
    return;
  }

  if (profile !== currentProfile) {
    dataSource.connect(profile);
    if (currentProfile) persistMapState();
    const previousView = normalizeMapView(view);
    currentProfile = profile;
    clearPendingNpcAction();
    closeNpcPanel();
    liveState = null;
    player = null;
    liveEntities = [];
    entities = [];
    partyMembers = [];
    localPlayers = [];
    trainingArea = null;
    scriptRunning = false;
    scriptRoute = [];
    isDungeon = false;
    dungeonName = '';
    floorName = '';
    mapDungeonLayers = [];
    mapDungeonLayersPromise = null;
    mapDungeonLayersProfile = '';
    lastLiveLayerKey = '';
    mapLayer = makeWorldMapLayer();
    populateMapLayerSelect();
    void loadDungeonLayers(profile);
    hasLoadedState = false;
    selectedEntity = null;
    clearRoute();
    resetPathfinderState();
    view = getStoredMapView(profile) || previousView || defaultMapView();
    if (previousView) view.zoom = previousView.zoom;
    updateMapLayerChip();
    applyViewBox();
    refreshMapPresentation();
  }

  await fetchMapState();
}

function screenToMap(clientX, clientY) {
  return cameraScreenToMap(clientX, clientY, view, viewport);
}

function screenToWorldPoint(clientX, clientY) {
  return cameraScreenToWorldPoint(clientX, clientY, view, viewport);
}

function zoomAt(clientX, clientY, nextZoom) {
  cameraZoomAt(clientX, clientY, nextZoom, view, viewport, applyViewBox);
}

function centerOnPoint(mapX, mapY) {
  cameraCenterOnPoint(mapX, mapY, view, applyViewBox);
}

function centerOnPlayer() {
  if (!player || !isLiveLayerSelected()) {
    centerOnSelectedLayer();
    return;
  }
  const point = toMapPoint(player.x, player.y);
  centerOnPoint(point.x, point.y);
}

function getViewSize() {
  return getMapViewSize(view, viewport);
}

function getVisibleWorldBounds() {
  return cameraVisibleWorldBounds(view, viewport);
}

function buildRendererState() {
  const layer = getEffectiveMapContext();
  const liveMatches = isLiveLayerSelected();
  return {
    view,
    profile: state.selectedProfile || '',
    clientKey: resolveMapClientKey(state.selectedProfile || ''),
    isDungeon: layer.isDungeon,
    dungeonName: layer.dungeonName,
    floorName: layer.floorName,
    player: liveMatches ? player : null,
    entities,
    partyMembers: liveMatches ? partyMembers : [],
    localPlayers: liveMatches ? localPlayers : [],
    trainingArea: liveMatches ? trainingArea : null,
    scriptRoute: liveMatches ? scriptRoute : [],
    scriptRunning: liveMatches && scriptRunning,
    activeRoute: liveMatches ? activeRoute : null,
    navmeshObjects,
    navmeshEdges,
    pathfinder: buildPathfinderRenderState(),
    showLabels: showLabelsToggle ? showLabelsToggle.checked : true,
    showGrid: showGridToggle ? showGridToggle.checked : true,
    showNavmesh: Boolean(showNavmeshToggle?.checked),
    filters: mapFilters,
    selectedEntity,
    sequence: liveState?.sequence,
    timestamp: Date.now()
  };
}

function refreshRendererState() {
  if (!renderer) return;
  renderer.setState(buildRendererState());
}

function applyViewBox() {
  if (zoomLabel) zoomLabel.textContent = `${Math.round(view.zoom * 100)}%`;
  renderer?.scheduleRender();
  scheduleNavmeshRefresh();
  if (currentProfile) scheduleMapStateSave();
}

function getSelectedEntity() {
  if (!selectedEntity) return null;
  return entities.find((entity) => getEntityKey(entity) === selectedEntity) || null;
}

function clearRoute() {
  activeRoute = null;
  refreshRendererState();
}

function clearNavmesh() {
  navmeshObjects = [];
  navmeshEdges = [];
  navmeshKey = '';
  refreshRendererState();
}

function syncNavmeshControls() {
  const enabled = Boolean(state.selectedProfile) && isNavMeshEnabledForProfile(state.selectedProfile);
  if (showNavmeshToggle) {
    showNavmeshToggle.disabled = !enabled;
    showNavmeshToggle.title = enabled ? '' : 'Enable NavMesh generation for this client in client settings';
    if (!enabled) showNavmeshToggle.checked = false;
  }
  if (!enabled) {
    clearTimeout(navmeshTimer);
    navmeshTimer = null;
    if (navmeshObjects.length || navmeshEdges.length || navmeshKey) clearNavmesh();
  }
}

function scheduleNavmeshRefresh() {
  if (!showNavmeshToggle?.checked || !isNavMeshEnabledForProfile(state.selectedProfile)) return;
  clearTimeout(navmeshTimer);
  if (view.zoom < NAVMESH_MIN_ZOOM) {
    if (navmeshObjects.length || navmeshEdges.length || navmeshKey) clearNavmesh();
    return;
  }
  navmeshTimer = setTimeout(() => {
    navmeshTimer = null;
    void refreshNavmesh();
  }, 180);
}

async function refreshNavmesh() {
  if (
    !showNavmeshToggle?.checked ||
    !state.selectedProfile ||
    !isNavMeshEnabledForProfile(state.selectedProfile) ||
    view.zoom < NAVMESH_MIN_ZOOM
  ) {
    clearNavmesh();
    return;
  }
  if (navmeshRequestInFlight) return;
  const size = getViewSize();
  const centerX = view.centerX;
  const centerY = -view.centerY;
  const radius = Math.round(Math.max(60, Math.min(1400, Math.hypot(size.width, size.height) / 2 + 16)));
  const layer = getEffectiveMapContext();
  const context = {
    isDungeon: layer.isDungeon,
    region: layer.isDungeon ? layer.region : 0,
    floorName: layer.floorName
  };
  const key = `${Math.round(centerX / 24)}:${Math.round(centerY / 24)}:${radius}:${context.isDungeon ? context.region : 0}:${context.floorName || ''}`;
  if (key === navmeshKey) return;
  navmeshRequestInFlight = true;
  try {
    const response = await dataSource.requestNavmesh(centerX, centerY, radius, state.selectedProfile, context);
    if (!showNavmeshToggle?.checked || view.zoom < NAVMESH_MIN_ZOOM) return;
    navmeshKey = key;
    const payload = response?.objects !== undefined ? response : response?.data || {};
    navmeshObjects = Array.isArray(payload.objects) ? payload.objects : [];
    navmeshEdges = Array.isArray(payload.edges) ? payload.edges : [];
    refreshRendererState();
  } catch (error) {
    clearNavmesh();
    setStatus(error.message, true);
  } finally {
    navmeshRequestInFlight = false;
  }
}

function refreshMapPresentation({ recenter = false } = {}) {
  if (recenter) centerOnPlayer();
  refreshRendererState();
}

function selectEntity(uid, category, { center = false, inspect = false } = {}) {
  selectedEntity = `${category}:${uid}`;
  refreshRendererState();
  const entity = getSelectedEntity();
  if (entity && center) {
    const point = toMapPoint(entity.x, entity.y);
    centerOnPoint(point.x, point.y);
  }
  if (entity && inspect) {
    void openInspector(entity.name || getEntityTypeLabel(entity), getEntityTypeLabel(entity), () => fetchEntityDetails(entity));
  }
}

function clearSelection() {
  selectedEntity = null;
  closeInspector();
  refreshRendererState();
}

function closePathPanel() {
  if (pathPanel) pathPanel.hidden = true;
  if (mapLayout) mapLayout.classList.remove('has-path-panel');
}

function describePathNode(point) {
  return point ? `(${formatCoord(point.x)}, ${formatCoord(point.y)} · R${point.region})` : 'not set';
}

function getPathfinderSubtitle() {
  return `A ${describePathNode(pathfinderNodes.a)} → B ${describePathNode(pathfinderNodes.b)}`;
}

function getPathfinderModeLabel(mode = pathfinderMode) {
  return mode === 'navlink' ? 'NavLink' : 'NavMesh';
}

function renderPathPanel() {
  if (!pathPanel || pathPanel.hidden) return;
  const modeLabel = getPathfinderModeLabel();
  if (pathPanelTitle) pathPanelTitle.textContent = `Pathfinder · ${modeLabel}`;
  if (pathPanelSubtitle) pathPanelSubtitle.textContent = getPathfinderSubtitle();

  const steps = Array.isArray(pathfinderResult?.steps) ? pathfinderResult.steps : [];
  const commands = Array.isArray(pathfinderResult?.commands) ? pathfinderResult.commands : [];
  const distance = Number(pathfinderResult?.distance || 0);
  const bothNodes = Boolean(pathfinderNodes.a && pathfinderNodes.b);

  let statusText = '';
  if (pathfinderError) statusText = pathfinderError;
  else if (pathfinderLoading) statusText = `Calculating ${modeLabel} path...`;
  else if (!bothNodes) statusText = `Select node ${!pathfinderNodes.a ? 'A' : 'B'} (press ${!pathfinderNodes.a ? 'A' : 'B'}, then click the map)`;
  else statusText = `${commands.length} navigation command${commands.length === 1 ? '' : 's'}${distance > 0 ? ` · ${Math.round(distance / 10)} m` : ''}`;
  if (pathPanelStatus) pathPanelStatus.textContent = statusText;

  if (!pathPanelContent) return;
  pathPanelContent.replaceChildren();

  const summary = createElement('div', 'map-path-summary');
  const addSummaryRow = (label, value) => {
    const row = createElement('div', 'map-path-summary-row');
    row.append(createElement('span', 'map-path-summary-label', label), createElement('span', '', value));
    summary.append(row);
  };
  addSummaryRow('Routing', modeLabel);
  addSummaryRow('Node A', describePathNode(pathfinderNodes.a));
  addSummaryRow('Node B', describePathNode(pathfinderNodes.b));
  if (pathfinderResult) {
    addSummaryRow('Points', String(steps.length));
    addSummaryRow('Commands', String(commands.length));
  }
  pathPanelContent.append(summary);

  if (pathfinderError) {
    pathPanelContent.append(createElement('div', 'map-path-empty', pathfinderError));
    return;
  }
  if (!bothNodes) {
    pathPanelContent.append(createElement('div', 'map-path-empty', 'Press A to select node A or B to select node B, then click the map to place it. Press C to clear both nodes. Press V to switch routing mode.'));
    return;
  }
  if (pathfinderLoading && !pathfinderResult) {
    pathPanelContent.append(createElement('div', 'map-path-empty', `Calculating ${modeLabel} path...`));
    return;
  }

  pathPanelContent.append(createElement('div', 'map-path-section-title', `Navigation commands (${commands.length})`));
  if (!commands.length) {
    pathPanelContent.append(createElement('div', 'map-path-empty', 'No navigation commands were returned for this path.'));
  } else {
    const list = createElement('div', 'map-path-list');
    commands.forEach((command, index) => {
      const text = String(command || '');
      const isTeleport = text.toLowerCase().startsWith('teleport ');
      const row = createElement('div', `map-path-step map-path-command${isTeleport ? ' is-teleport' : ''}`);
      row.append(createElement('span', 'map-path-step-index', String(index + 1)), createElement('span', 'map-path-step-coords map-path-step-code', text), createElement('span', 'map-path-step-meta', isTeleport ? 'teleport' : 'move'));
      list.append(row);
    });
    pathPanelContent.append(list);
  }

  if (steps.length) {
    const details = document.createElement('details');
    details.className = 'map-path-points';
    const summaryElement = document.createElement('summary');
    summaryElement.textContent = `Route points (${steps.length})`;
    details.append(summaryElement);
    const list = createElement('div', 'map-path-list');
    steps.forEach((step, index) => {
      if (!step) return;
      const x = Number(step.x);
      const y = Number(step.y);
      const z = Number(step.z || 0);
      const region = Number(step.region || 0);
      if (!Number.isFinite(x) || !Number.isFinite(y)) return;
      const isTeleport = String(step.type || '').toLowerCase() === 'teleport';
      const row = document.createElement('button');
      row.type = 'button';
      row.className = `map-path-step${isTeleport ? ' is-teleport' : ''}`;
      row.title = 'Center map on this point';
      row.addEventListener('click', () => {
        const point = toMapPoint(x, y);
        centerOnPoint(point.x, point.y);
      });
      const badge = createElement('span', 'map-path-step-index', isTeleport ? 'TP' : index === 0 ? 'A' : index === steps.length - 1 ? 'B' : String(index));
      const coords = createElement('span', 'map-path-step-coords');
      coords.append(
        createElement('div', '', `${formatCoord(x)}, ${formatCoord(y)} · ${formatCoord(z)}`),
        createElement('div', 'map-path-step-meta', `Region ${region}${isTeleport && step.npc ? ` · ${step.npc}${step.dest ? ` → ${step.dest}` : ''}` : ''}`)
      );
      row.append(badge, coords, createElement('span', 'map-path-step-meta', isTeleport ? 'teleport' : ''));
      list.append(row);
    });
    details.append(list);
    pathPanelContent.append(details);
  }
}

function showPathPanel() {
  if (!pathPanel) return;
  closeNpcPanel();
  closeInspector();
  pathPanel.hidden = false;
  if (mapLayout) mapLayout.classList.add('has-path-panel');
  renderPathPanel();
}

function updatePathfinderStatus() {
  if (!pathfinderEnabled) return;
  const activeLabel = pathfinderActiveNode === 'a' ? 'A' : 'B';
  const aSet = pathfinderNodes.a ? 'set' : 'empty';
  const bSet = pathfinderNodes.b ? 'set' : 'empty';
  let info = '';
  const modeLabel = getPathfinderModeLabel();
  if (pathfinderLoading) info = ' · calculating...';
  else if (pathfinderError) info = ` · ${pathfinderError}`;
  else if (pathfinderResult) {
    const count = Array.isArray(pathfinderResult.commands) ? pathfinderResult.commands.length : 0;
    const distance = Number(pathfinderResult.distance || 0);
    info = ` · ${count} command${count === 1 ? '' : 's'}${distance > 0 ? ` · ${Math.round(distance / 10)} m` : ''}`;
  }
  setStatus(`Pathfinder (${modeLabel}) · node ${activeLabel} selected · A:${aSet} B:${bSet}${info} · click map to place · A/B select · C clear · V switch mode`, true);
}

function getPathfinderRenderGeometry() {
  const geometry = { walkSegments: [], teleportSegments: [] };
  const steps = Array.isArray(pathfinderResult?.steps) ? pathfinderResult.steps : [];
  let current = [];
  let lastPoint = null;
  const flush = () => {
    if (current.length >= 2) geometry.walkSegments.push(current);
    current = [];
  };
  for (const step of steps) {
    if (!step) continue;
    const x = Number(step.x);
    const y = Number(step.y);
    if (!Number.isFinite(x) || !Number.isFinite(y)) continue;
    const point = toMapPoint(x, y);
    const isTeleport = String(step.type || '').toLowerCase() === 'teleport';
    if (isTeleport) {
      flush();
      const hasSource = step.sourceX !== undefined && step.sourceX !== null && step.sourceY !== undefined && step.sourceY !== null;
      const from = hasSource ? toMapPoint(Number(step.sourceX), Number(step.sourceY)) : lastPoint;
      if (from && Number.isFinite(from.x) && Number.isFinite(from.y)) {
        geometry.teleportSegments.push({ from, to: point });
      }
      lastPoint = point;
      continue;
    }
    if (current.length) {
      const previous = current[current.length - 1];
      if (Math.hypot(previous.x - point.x, previous.y - point.y) < 0.01) {
        lastPoint = point;
        continue;
      }
    }
    current.push(point);
    lastPoint = point;
  }
  flush();

  if (!geometry.walkSegments.length && !geometry.teleportSegments.length && Array.isArray(pathfinderResult?.points)) {
    const points = pathfinderResult.points
      .map((point) => ({ x: Number(point?.x), y: Number(point?.y) }))
      .filter((point) => Number.isFinite(point.x) && Number.isFinite(point.y))
      .map((point) => toMapPoint(point.x, point.y));
    if (points.length >= 2) geometry.walkSegments.push(points);
  }
  return geometry;
}

function buildPathfinderRenderState() {
  return {
    enabled: pathfinderEnabled,
    activeNode: pathfinderActiveNode,
    a: pathfinderNodes.a,
    b: pathfinderNodes.b,
    ...getPathfinderRenderGeometry()
  };
}

function resetPathfinderState() {
  pathfinderEnabled = false;
  pathfinderActiveNode = 'a';
  pathfinderNodes = { a: null, b: null };
  pathfinderResult = null;
  pathfinderError = '';
  pathfinderLoading = false;
  pathfinderRequestId++;
  closePathPanel();
}

function normalizeNavLinkSteps(rawSteps) {
  return (Array.isArray(rawSteps) ? rawSteps : [])
    .map((step) => ({
      ...step,
      type: String(step?.type || step?.edgeType || 'walk').toLowerCase(),
      x: Number(step?.x),
      y: Number(step?.y),
      z: Number(step?.z || 0),
      region: Number(step?.region || 0),
      npc: step?.npc || '',
      dest: Number(step?.dest || 0)
    }))
    .filter((step) => Number.isFinite(step.x) && Number.isFinite(step.y));
}

function buildNavLinkCommands(steps, start, target) {
  const commands = [];
  let last = start
    ? {
        x: Number(start.x) || 0,
        y: Number(start.y) || 0,
        z: Number(start.z) || 0,
        region: Number(start.region) || 0
      }
    : null;
  let distance = 0;
  const addMove = (point) => {
    if (!last) {
      last = point;
      return;
    }
    const segment = Math.hypot(point.x - last.x, point.y - last.y);
    distance += segment;
    if (segment >= 1) {
      const regionX = point.region & 0xff;
      const regionY = (point.region >> 8) & 0xff;
      commands.push(`move ${point.x} ${point.y} ${point.z || 0} ${regionX} ${regionY}`);
    }
    last = point;
  };

  for (const step of steps) {
    if (step.type === 'teleport') {
      if (step.dest > 0 && step.npc) commands.push(`teleport ${step.npc} ${step.dest}`);
      last = { x: step.x, y: step.y, z: step.z, region: step.region };
      continue;
    }
    addMove(step);
  }
  if (target) {
    addMove({
      x: Number(target.x) || 0,
      y: Number(target.y) || 0,
      z: Number(target.z) || 0,
      region: Number(target.region) || 0
    });
  }
  return { commands, distance };
}

function setPathfinderNode(slot, point) {
  pathfinderNodes[slot] = {
    x: Number(point.x),
    y: Number(point.y),
    region: Number(point.region) || 0
  };
  pathfinderResult = null;
  pathfinderError = '';
  pathfinderLoading = false;
  pathfinderRequestId++;
  refreshRendererState();
  showPathPanel();
  updatePathfinderStatus();
  if (pathfinderNodes.a && pathfinderNodes.b) void calculatePathfinderPath();
}

async function calculatePathfinderPath() {
  if (!pathfinderNodes.a || !pathfinderNodes.b || !state.selectedProfile) return;
  if (pathfinderMode === 'navmesh' && !isNavMeshEnabledForProfile(state.selectedProfile)) {
    pathfinderResult = null;
    pathfinderError = 'NavMesh is disabled for this client. Press V to switch to NavLink pathing.';
    pathfinderLoading = false;
    refreshRendererState();
    renderPathPanel();
    updatePathfinderStatus();
    return;
  }
  const requestId = ++pathfinderRequestId;
  pathfinderLoading = true;
  pathfinderError = '';
  pathfinderResult = null;
  renderPathPanel();
  updatePathfinderStatus();
  refreshRendererState();
  try {
    if (pathfinderMode === 'navlink') {
      const response = await dataSource.requestNavigationPath(
        pathfinderNodes.a,
        pathfinderNodes.b,
        state.selectedProfile
      );
      if (requestId !== pathfinderRequestId) return;
      const data = response?.data ?? response;
      if (data?.success === false) {
        throw new Error(data.error || 'No NavLink path was found between A and B.');
      }
      const steps = normalizeNavLinkSteps(data?.steps);
      if (!steps.length) {
        pathfinderResult = null;
        pathfinderError = 'No NavLink path was found between A and B.';
      } else {
        const start = {
          x: Number(pathfinderNodes.a.x) || 0,
          y: Number(pathfinderNodes.a.y) || 0,
          z: Number(pathfinderNodes.a.z) || 0,
          region: Number(pathfinderNodes.a.region) || 0
        };
        const first = steps[0];
        if (!first || Math.hypot(first.x - start.x, first.y - start.y) >= 1) {
          steps.unshift({
            type: 'walk',
            x: start.x,
            y: start.y,
            z: start.z,
            region: start.region,
            npc: '',
            dest: 0
          });
        }
        const target = {
          x: Number(pathfinderNodes.b.x) || 0,
          y: Number(pathfinderNodes.b.y) || 0,
          z: Number(pathfinderNodes.b.z) || 0,
          region: Number(pathfinderNodes.b.region) || 0
        };
        const last = steps[steps.length - 1];
        if (!last || Math.hypot(last.x - target.x, last.y - target.y) >= 1) {
          steps.push({
            type: 'walk',
            x: target.x,
            y: target.y,
            z: target.z,
            region: target.region,
            npc: '',
            dest: 0
          });
        }
        const { commands, distance } = buildNavLinkCommands(
          steps,
          pathfinderNodes.a,
          pathfinderNodes.b
        );
        pathfinderResult = { points: steps, steps, commands, distance };
      }
    } else {
      const response = await dataSource.requestNavPath(
        pathfinderNodes.b,
        state.selectedProfile,
        pathfinderNodes.a
      );
      if (requestId !== pathfinderRequestId) return;
      const data = response?.data ?? response;
      const steps = Array.isArray(data?.steps) ? data.steps : [];
      const points = Array.isArray(data?.points) ? data.points : steps;
      const commands = Array.isArray(data?.commands) ? data.commands : [];
      const distance = Number(data?.distance || 0);
      if (!points.length && !steps.length) {
        pathfinderResult = null;
        pathfinderError = 'No NavMesh path was found between A and B.';
      } else {
        pathfinderResult = { points, steps, commands, distance };
      }
    }
  } catch (error) {
    if (requestId !== pathfinderRequestId) return;
    pathfinderResult = null;
    pathfinderError =
      error.message ||
      (pathfinderMode === 'navlink'
        ? 'Could not calculate a NavLink path.'
        : 'Could not calculate a NavMesh path.');
  } finally {
    if (requestId === pathfinderRequestId) {
      pathfinderLoading = false;
      refreshRendererState();
      renderPathPanel();
      updatePathfinderStatus();
    }
  }
}

function handlePathfinderKey(event) {
  if (event.ctrlKey || event.metaKey || event.altKey || event.repeat) return false;
  const target = event.target;
  const tagName = target?.tagName?.toLowerCase();
  if (tagName === 'input' || tagName === 'textarea' || tagName === 'select' || target?.isContentEditable) return false;
  if (!viewElement || viewElement.hidden) return false;

  const key = String(event.key || '').toLowerCase();
  if (key === 'a') {
    pathfinderEnabled = true;
    pathfinderActiveNode = 'a';
    showPathPanel();
    updatePathfinderStatus();
    refreshRendererState();
    event.preventDefault();
    return true;
  }
  if (key === 'b') {
    pathfinderEnabled = true;
    pathfinderActiveNode = 'b';
    showPathPanel();
    updatePathfinderStatus();
    refreshRendererState();
    event.preventDefault();
    return true;
  }
  if (key === 'v') {
    pathfinderEnabled = true;
    pathfinderMode = pathfinderMode === 'navmesh' ? 'navlink' : 'navmesh';
    pathfinderResult = null;
    pathfinderError = '';
    pathfinderLoading = false;
    pathfinderRequestId++;
    showPathPanel();
    updatePathfinderStatus();
    refreshRendererState();
    if (pathfinderNodes.a && pathfinderNodes.b) void calculatePathfinderPath();
    event.preventDefault();
    return true;
  }
  if (key === 'c') {
    resetPathfinderState();
    refreshRendererState();
    setStatus('Pathfinder nodes cleared.', true);
    event.preventDefault();
    return true;
  }
  return false;
}

function issueMove(target, requestedMode) {
  return actions.issueMove(target, requestedMode);
}

function setReverseScrollPoint(point) {
  return actions.setReverseScrollPoint(point);
}

function setTrainingArea(x, y, region, name = '') {
  return actions.setTrainingArea(x, y, region, name);
}

function moveDirect(target, profile, options) {
  return actions.moveDirect(target, profile, options);
}

function moveWithNavlink(target, mode, profile, options) {
  return actions.moveWithNavlink(target, mode, profile, options);
}

function executeReturnPoint(point) {
  return actions.executeReturnPoint(point);
}

function setReturnPoint(entity) {
  return actions.setReturnPoint(entity);
}

function executeTeleport(npc, link) {
  return actions.executeTeleport(npc, link);
}

function stopMovement() {
  return actions.stopMovement();
}

export async function moveToTargetWithRoute(target, profile = state.selectedProfile) {
  return actions.moveToTargetWithRoute(target, profile);
}

function updateTooltipFromPointer(event) {
  if (!renderer) {
    hideTooltip();
    return;
  }
  const hit = renderer.hitTest(event.clientX, event.clientY, 4);
  if (hit?.kind === 'entity') showTooltip(hit.entity, event);
  else hideTooltip();
}

function handleMapClick(event) {
  if (suppressClick) {
    suppressClick = false;
    return;
  }
  if (pathfinderEnabled) {
    const world = screenToWorldPoint(event.clientX, event.clientY);
    const layer = getEffectiveMapContext();
    const region = layer.isDungeon ? layer.region : player?.region || 0;
    setPathfinderNode(pathfinderActiveNode, { x: world.x, y: world.y, region });
    return;
  }
  const hit = renderer?.hitTest(event.clientX, event.clientY, 4);
  if (!hit) {
    clearSelection();
    return;
  }
  if (hit.kind === 'player' || hit.kind === 'party' || hit.kind === 'local') {
    return;
  }
  if (hit.kind === 'entity') {
    selectEntity(hit.entity.uid, hit.entity.category, { center: false, inspect: false });
  }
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
  const liveActive = isLiveLayerSelected();
  const hit = renderer?.hitTest(event.clientX, event.clientY, 4);
  if (hit?.kind === 'entity' && hit.entity) {
    const entity = hit.entity;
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
    if (liveActive) {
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
            icon: service === 'shop' ? 'shopping-cart' : service === 'supplies' ? 'package' : 'archive',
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
    }

    if (entity.category === 'ground-teleport' && entity.links.length) {
      const dungeonItems = entity.links.flatMap((link) => getDungeonLayerMenuItemsForLink(link));
      if (dungeonItems.length) {
        items.push({ separator: true });
        items.push({
          label: 'View dungeon map',
          icon: 'map',
          submenu: dungeonItems
        });
      }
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

  if (hit?.kind === 'party' && hit.entity) {
    const member = hit.entity;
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

  if (hit?.kind === 'local' && hit.entity) {
    const local = hit.entity;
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

  if (hit?.kind === 'player' && player) {
    showTrackedPlayerMenu(
      event,
      'You',
      player,
      [
        createInfoItem(`You · ${player.name || state.selectedProfile}`, 'user-round'),
        createInfoItem(`Level: ${player.level} · HP: ${player.hp}/${player.maxHp} · MP: ${player.mp}/${player.maxMp}`, 'heart-pulse'),
        createInfoItem(`X: ${formatCoord(player.x)} · Y: ${formatCoord(player.y)} · ${formatRegion(player.regionName, player.region)}`, 'map-pin')
      ],
      () => fetchPlayerDetails(state.selectedProfile)
    );
    return;
  }

  const world = screenToWorldPoint(event.clientX, event.clientY);
  if (!liveActive) {
    const layer = getEffectiveMapContext();
    mapContextMenu.show(event.clientX, event.clientY, [
      ...createLocationInfoItems(world.x, world.y, layer.isDungeon ? layer.region : player?.region || DEFAULT_REGION_ID),
      { separator: true },
      {
        label: player ? 'Viewing another layer — switch to the live layer to move' : 'Start a worker and connect a character to move',
        icon: 'info',
        disabled: true,
        action: () => {}
      }
    ]);
    return;
  }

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
  const activePointers = new Map();
  let pinchState = null;
  let longPressTimer = null;
  let suppressClickTimer = null;

  const distanceBetween = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
  const midpoint = (a, b) => ({ x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });

  const cancelLongPress = () => {
    if (longPressTimer != null) {
      clearTimeout(longPressTimer);
      longPressTimer = null;
    }
  };

  const armSuppressClick = () => {
    suppressClick = true;
    clearTimeout(suppressClickTimer);
    suppressClickTimer = setTimeout(() => {
      suppressClick = false;
      suppressClickTimer = null;
    }, 700);
  };

  const beginPan = (event) => {
    dragging = true;
    dragMoved = false;
    dragStart = {
      clientX: event.clientX,
      clientY: event.clientY,
      centerX: view.centerX,
      centerY: view.centerY
    };
  };

  const resetDrag = () => {
    dragging = false;
    dragMoved = false;
    dragStart = null;
    pinchState = null;
    viewport.style.cursor = '';
  };

  viewport.addEventListener('click', handleMapClick);
  viewport.addEventListener('contextmenu', showMapContextMenu);
  viewport.addEventListener('pointerleave', hideTooltip);
  viewport.addEventListener('auxclick', (event) => {
    if (event.button === 1) event.preventDefault();
  });
  viewport.addEventListener('pointerdown', (event) => {
    if (event.pointerType === 'mouse' && event.button !== 0 && event.button !== 1) return;

    // Left/middle mouse, pen and touch all pan the map. A tap without movement
    // still selects entities or opens the context menu as before.
    activePointers.set(event.pointerId, {
      id: event.pointerId,
      x: event.clientX,
      y: event.clientY
    });

    if (activePointers.size === 1) {
      cancelLongPress();
      beginPan(event);
      if (event.pointerType === 'touch') {
        longPressTimer = setTimeout(() => {
          longPressTimer = null;
          if (activePointers.size !== 1 || dragMoved || !dragging) return;
          dragMoved = true;
          armSuppressClick();
          viewport.dispatchEvent(
            new MouseEvent('contextmenu', {
              bubbles: true,
              cancelable: true,
              clientX: event.clientX,
              clientY: event.clientY,
              button: 2
            })
          );
        }, 550);
      }
    } else if (activePointers.size === 2) {
      cancelLongPress();
      const [first, second] = [...activePointers.values()];
      pinchState = {
        distance: Math.max(1, distanceBetween(first, second)),
        mid: midpoint(first, second)
      };
      dragging = false;
      dragStart = null;
      dragMoved = true;
      if (centerPlayerCheckbox?.checked) centerPlayerCheckbox.checked = false;
    }

    if (event.pointerType === 'mouse' && event.button === 1) event.preventDefault();
    try {
      viewport.setPointerCapture?.(event.pointerId);
    } catch {
      // Ignore synthetic/ended pointer captures.
    }
  });
  viewport.addEventListener('pointermove', (event) => {
    const tracked = activePointers.get(event.pointerId);
    if (tracked) {
      tracked.x = event.clientX;
      tracked.y = event.clientY;
    }
    updateCursorCoordinates(event);

    if (activePointers.size >= 2) {
      hideTooltip();
      const [first, second] = [...activePointers.values()];
      const distance = Math.max(1, distanceBetween(first, second));
      const mid = midpoint(first, second);
      if (pinchState) {
        const rect = viewport.getBoundingClientRect();
        const { width, height } = getViewSize();
        if (rect.width > 0 && rect.height > 0) {
          view.centerX -= ((mid.x - pinchState.mid.x) / rect.width) * width;
          view.centerY -= ((mid.y - pinchState.mid.y) / rect.height) * height;
        }
        const factor = distance / pinchState.distance;
        if (Math.abs(factor - 1) > 0.001) {
          zoomAt(mid.x, mid.y, view.zoom * factor);
        } else {
          applyViewBox();
        }
        pinchState = { distance, mid };
      }
      if (centerPlayerCheckbox?.checked) centerPlayerCheckbox.checked = false;
      return;
    }

    if (!dragging || !dragStart) {
      updateTooltipFromPointer(event);
      return;
    }
    hideTooltip();
    const rect = viewport.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) return;
    const dx = event.clientX - dragStart.clientX;
    const dy = event.clientY - dragStart.clientY;
    if (!dragMoved && Math.hypot(dx, dy) > 6) {
      dragMoved = true;
      cancelLongPress();
    }
    if (dragMoved && centerPlayerCheckbox?.checked) centerPlayerCheckbox.checked = false;
    if (!dragMoved) return;
    const { width, height } = getViewSize();
    view.centerX = dragStart.centerX - (dx / rect.width) * width;
    view.centerY = dragStart.centerY - (dy / rect.height) * height;
    applyViewBox();
    viewport.style.cursor = 'grabbing';
  });
  const endPointer = (event) => {
    const tracked = activePointers.get(event.pointerId);
    if (!tracked) return;
    activePointers.delete(event.pointerId);
    if (activePointers.size === 0) {
      cancelLongPress();
      if (dragMoved) armSuppressClick();
      resetDrag();
    } else if (activePointers.size === 1 && pinchState) {
      const [remaining] = [...activePointers.values()];
      armSuppressClick();
      pinchState = null;
      dragging = true;
      dragMoved = false;
      dragStart = {
        clientX: remaining.x,
        clientY: remaining.y,
        centerX: view.centerX,
        centerY: view.centerY
      };
    }
    try {
      viewport.releasePointerCapture?.(event.pointerId);
    } catch {
      // Ignore already-released captures.
    }
  };
  viewport.addEventListener('pointerup', endPointer);
  viewport.addEventListener('pointercancel', (event) => {
    activePointers.delete(event.pointerId);
    cancelLongPress();
    if (activePointers.size === 0) resetDrag();
    else if (activePointers.size === 1 && pinchState) pinchState = null;
    try {
      viewport.releasePointerCapture?.(event.pointerId);
    } catch {
      // Ignore already-released captures.
    }
  });
  viewport.addEventListener(
    'wheel',
    (event) => {
      event.preventDefault();
      const factor = event.deltaY < 0 ? 1.14 : 1 / 1.14;
      zoomAt(event.clientX, event.clientY, view.zoom * factor);
      if (centerPlayerCheckbox?.checked) centerOnPlayer();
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
      event.preventDefault();
      return;
    } else return;
    event.preventDefault();
    applyViewBox();
  });
}

function bindControls() {
  npcPanelCloseButton?.addEventListener('click', closeNpcPanel);
  pathPanelCloseButton?.addEventListener('click', closePathPanel);
  inspectorCloseButton?.addEventListener('click', closeInspector);
  inspectorPanel?.addEventListener('click', (event) => {
    if (event.target === inspectorPanel) closeInspector();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && inspectorPanel && !inspectorPanel.hidden) {
      closeInspector();
      event.preventDefault();
      return;
    }
    handlePathfinderKey(event);
  });
  inspectorCopyButton?.addEventListener('click', () => {
    if (inspectorData) void copyJsonInfo(`${inspectorTitle?.textContent || 'Map'} info`, inspectorData);
  });
  for (const button of modeButtons) {
    button.addEventListener('click', () => setMovementMode(button.dataset.mapMode));
  }
  showLabelsToggle?.addEventListener('change', () => {
    refreshRendererState();
    persistMapState();
  });
  showGridToggle?.addEventListener('change', () => {
    refreshRendererState();
    persistMapState();
  });
  showNavmeshToggle?.addEventListener('change', () => {
    clearNavmesh();
    if (showNavmeshToggle.checked) scheduleNavmeshRefresh();
    persistMapState();
  });
  mapLegend?.addEventListener('toggle', () => persistMapState());
  zoomInButton?.addEventListener('click', () => {
    const rect = viewport.getBoundingClientRect();
    zoomAt(rect.left + rect.width / 2, rect.top + rect.height / 2, view.zoom * 1.2);
    if (centerPlayerCheckbox?.checked) centerOnPlayer();
  });
  zoomOutButton?.addEventListener('click', () => {
    const rect = viewport.getBoundingClientRect();
    zoomAt(rect.left + rect.width / 2, rect.top + rect.height / 2, view.zoom / 1.2);
    if (centerPlayerCheckbox?.checked) centerOnPlayer();
  });
  mapLayerSelect?.addEventListener('change', () => {
    selectMapLayerByKey(mapLayerSelect.value, { center: true });
  });
  pollRateSelect?.addEventListener('change', () => {
    const next = Number(pollRateSelect.value);
    if (!POLL_RATE_OPTIONS.includes(next)) return;
    pollIntervalMs = next;
    restartPollTimer();
    persistMapState();
  });
  centerPlayerCheckbox?.addEventListener('change', () => {
    if (centerPlayerCheckbox.checked) centerOnPlayer();
    persistMapState();
  });
  stopMoveButton?.addEventListener('click', () => void stopMovement());
  for (const [key, checkbox] of Object.entries(mapFilterToggles)) {
    checkbox?.addEventListener('change', () => {
      mapFilters[key] = checkbox.checked;
      persistMapState();
      refreshRendererState();
    });
  }
  for (const input of monsterTypeFilterInputs) {
    input.addEventListener('change', () => {
      const type = input.dataset.monsterType || 'Unknown';
      mapFilters.monsterTypes[type] = input.checked;
      persistMapState();
      refreshRendererState();
    });
  }
}

export function initMap() {
  if (!mapSection || !canvas) return;
  if (centerPlayerCheckbox) centerPlayerCheckbox.checked = savedMapState.center !== false;
  if (showLabelsToggle) showLabelsToggle.checked = savedMapState.labels !== false;
  if (showGridToggle) showGridToggle.checked = savedMapState.grid !== false;
  if (showNavmeshToggle) showNavmeshToggle.checked = Boolean(savedMapState.navmesh);
  if (pollRateSelect) pollRateSelect.value = String(pollIntervalMs);
  if (mapLegend) mapLegend.open = savedMapState.legendOpen !== false;
  for (const [key, checkbox] of Object.entries(mapFilterToggles)) {
    if (checkbox) checkbox.checked = mapFilters[key] !== false;
  }
  for (const input of monsterTypeFilterInputs) {
    const type = input.dataset.monsterType || 'Unknown';
    input.checked = mapFilters.monsterTypes[type] !== false;
  }
  renderer = createMapRenderer(canvas, labelCanvas, mapAssetCache, viewport);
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
    setStatus('Select a reverse return point on the map, right-click it and choose "Set as reverse scroll specified point".', true);
    if (!state.selectedProfile) return;
    void loadStaticPoints().then(() => {
      if (!teleportId || !player) return;
      const point = staticPoints.returnPoints.find((item) => Number(item.id) === teleportId);
      if (!point) return;
      const target = toMapPoint(point.x, point.y);
      centerOnPoint(target.x, target.y);
    });
  });
  if (state.selectedProfile) {
    void loadStaticPoints();
    void loadDungeonLayers();
  }
  initViewportInteractions();
  if (typeof ResizeObserver !== 'undefined') {
    new ResizeObserver(() => {
      if (viewElement?.hidden) return;
      applyViewBox();
    }).observe(viewport);
  }
  window.addEventListener('resize', () => {
    if (viewElement?.hidden) return;
    applyViewBox();
  });
  updateRegionChip('', DEFAULT_REGION_ID);
  applyViewBox();
  restartPollTimer();
}

function restartPollTimer() {
  if (pollTimer) clearInterval(pollTimer);
  pollTimer = setInterval(() => {
    if (!isPageFocused()) return;
    if (!viewElement || viewElement.hidden) return;
    if (!state.selectedProfile) return;
    void refreshMap();
  }, pollIntervalMs);
}
