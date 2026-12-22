import { api } from '../api.js';
import { state } from '../state.js';
import { createContextMenu } from '../ui/context-menu.js';

const SVG_NS = 'http://www.w3.org/2000/svg';
const SECTOR_SIZE = 192;
const SECTOR_X_ORIGIN = 135;
const SECTOR_Y_ORIGIN = 92;
const DEFAULT_REGION_ID = 26001;
const BASE_VIEW_WIDTH = 600;
const BASE_VIEW_HEIGHT = 420;
const MIN_ZOOM = 0.35;
const MAX_ZOOM = 3.5;
const POLL_INTERVAL_MS = 1000;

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

let currentProfile = '';
let liveState = null;
let player = null;
let entities = [];
let trainingArea = null;
let scriptRoute = [];
let isDungeon = false;
let dungeonName = '';
let floorName = '';
let hasLoadedState = false;
let entityElements = new Map();
let selectedEntity = null;
let movementMode = 'direct';
let view = {
  centerX: sectorCenterX(SECTOR_X_ORIGIN),
  centerY: -sectorCenterY(SECTOR_Y_ORIGIN),
  zoom: 1
};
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
    createInfoItem(`${getEntityTypeLabel(entity)} · UID ${entity.uid}`, 'tag'),
    createInfoItem(`X: ${formatCoord(entity.x)} · Y: ${formatCoord(entity.y)} · ${formatDistance(entity.distance)}`, 'map-pin'),
    createInfoItem(`Region: ${entity.region}`, 'globe')
  ];
  if (entity.category === 'monster') {
    items.push(createInfoItem(`HP: ${entity.hp}/${entity.maxHp}`, 'heart-pulse'));
  } else if (entity.category === 'return-point') {
    items.push(createInfoItem(`Return point ID: ${entity.returnPointId}`, 'door-open'));
  } else if (entity.category === 'ground-teleport') {
    items.push(createInfoItem(`Links: ${entity.links?.length || 0}`, 'door-open'));
  } else if (entity.category === 'teleporter') {
    items.push(createInfoItem(`Teleport links: ${entity.links?.length || 0}`, 'door-open'));
  } else if (entity.servername) {
    items.push(createInfoItem(`Model: ${entity.servername}`, 'box'));
  }
  const services = getNpcServices(entity);
  if (services.length) {
    items.push(createInfoItem(`Services: ${services.map(getNpcServiceDisplayName).join(', ')}`, 'shield'));
  }
  return items;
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
      const category = entity.category === 'teleporter' || links.length > 0 ? 'teleporter' : entity.category === 'monster' ? 'monster' : 'npc';
      const normalized = {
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

function renderPlayer() {
  if (!playerGroup) return;
  playerGroup.replaceChildren();
  if (!player) return;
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
}

function renderEntities() {
  if (!entitiesGroup) return;
  entitiesGroup.replaceChildren();
  entityElements = new Map();
  if (!player) return;

  const invZoom = 1 / view.zoom;
  const bounds = getVisibleWorldBounds();
  const margin = 80;
  for (const entity of entities) {
    if (entity.static && (entity.x < bounds.minX - margin || entity.x > bounds.maxX + margin || entity.y < bounds.minY - margin || entity.y > bounds.maxY + margin)) continue;
    const key = getEntityKey(entity);
    const selected = selectedEntity === key;
    const point = toMapPoint(entity.x, entity.y);
    const group = createSvg(
      'g',
      {
        class: `map-entity${selected ? ' selected' : ''}${entity.static ? ' static-npc' : ''}`,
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
        (!entity.static && (entity.category === 'teleporter' || unique || entity.category === 'npc')) ||
        (entity.static && entity.category === 'teleporter' && entity.distance < 160) ||
        (player && entity.distance < 90);
      if (showLabel) {
        const label = createSvg('text', { x: 0, y: -14, class: 'map-entity-label', style: 'font-size:10px' }, group);
        label.textContent = entity.name;
      }
    }

    group.addEventListener('click', (event) => {
      event.stopPropagation();
      selectEntity(entity.uid, entity.category, { center: false });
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

function selectEntity(uid, category, { center = false } = {}) {
  selectedEntity = `${category}:${uid}`;
  renderEntities();
  const entity = getSelectedEntity();
  if (entity && center) {
    const point = toMapPoint(entity.x, entity.y);
    centerOnPoint(point.x, point.y);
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
  const image = document.createElement('img');
  image.alt = '';
  image.loading = 'lazy';
  image.src = `/v1/profiles/${encodeURIComponent(state.selectedProfile)}/inventory/icon/${itemId}`;
  image.addEventListener('error', () => {
    image.replaceWith(createElement('span', 'map-npc-item-icon-fallback', '?'));
  });
  wrap.append(image);
  return wrap;
}

function showNpcPanel(code, service, name) {
  if (!npcPanel) return;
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

  if (scriptRoute.length) {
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
      : null
  };

  liveState = rawState;
  entities = mergeStaticEntities(normalizeEntities(rawState.entities, player));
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
  scriptRoute = Array.isArray(rawState.scriptRoute)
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

    if (!response.sessionRunning) {
      lastSessionError = 'Start a worker for this profile to view the live map.';
      clearPendingNpcAction();
      closeNpcPanel();
      player = null;
      entities = [];
      trainingArea = null;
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
    trainingArea = null;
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
    currentProfile = profile;
    clearPendingNpcAction();
    closeNpcPanel();
    liveState = null;
    player = null;
    entities = [];
    trainingArea = null;
    scriptRoute = [];
    isDungeon = false;
    dungeonName = '';
    floorName = '';
    hasLoadedState = false;
    selectedEntity = null;
    lastTileKey = '';
    clearRoute();
    view = {
      centerX: sectorCenterX(SECTOR_X_ORIGIN),
      centerY: -sectorCenterY(SECTOR_Y_ORIGIN),
      zoom: 1
    };
    updateRegionChip('', DEFAULT_REGION_ID);
    applyViewBox();
    refreshMapPresentation();
  }

  await fetchMapState();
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
  try {
    if (mode === 'navlink' || mode === 'no-teleport') {
      await moveWithNavlink(destination, mode);
    } else {
      await moveDirect(destination);
    }
  } catch (error) {
    setStatus(error.message, true);
  }
}

async function setTrainingArea(x, y, region, name = '') {
  if (!state.selectedProfile) return;
  const profile = state.selectedProfile;
  try {
    await api(`/v1/profiles/${encodeURIComponent(profile)}/map/training-area`, {
      method: 'POST',
      body: JSON.stringify({ x, y, region, name })
    });
  } catch (error) {
    setStatus(error.message, true);
    return;
  }
  setStatus(`Training area set to X: ${formatCoord(x)} · Y: ${formatCoord(y)} · Region ${region}`, true);
  void fetchMapState();
}

async function moveDirect(target) {
  const profile = state.selectedProfile;
  const endpoint = `/v1/profiles/${encodeURIComponent(profile)}/map/move`;
  const startPoint = player ? toMapPoint(player.x, player.y) : null;
  const destinationPoint = toMapPoint(target.x, target.y);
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

  activeRoute = {
    type: 'direct',
    target
  };
  redrawActiveRoute();
  const label = target.name ? `${target.name} ` : '';
  setStatus(`Moving directly to ${label}(${formatCoord(target.x)}, ${formatCoord(target.y)}) in region ${target.region}`, true);
  void fetchMapState();
}

async function moveWithNavlink(target, mode = 'navlink') {
  const profile = state.selectedProfile;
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
  if (player) points.push(toMapPoint(player.x, player.y));
  let previousPoint = points[0] || null;
  for (const step of steps) {
    const point = toMapPoint(step.x, step.y);
    if (step.type === 'teleport') {
      if (previousPoint) teleportSegments.push({ from: previousPoint, to: point });
    } else {
      points.push(point);
    }
    previousPoint = point;
  }
  const destinationPoint = toMapPoint(target.x, target.y);
  if (!points.length || distance(points[points.length - 1], destinationPoint) > 0.5) {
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
    clearRoute();
    throw new Error(error.message || 'Navlink movement was rejected.');
  }

  activeRoute = {
    type: 'navlink',
    target,
    points,
    teleportSegments,
    destination: destinationPoint
  };
  wasNavigationMoving = true;
  redrawActiveRoute();
  const label = target.name ? `${target.name} ` : '';
  setStatus(`Following ${noTeleport ? 'walk-only ' : ''}navlink route to ${label}(${formatCoord(target.x)}, ${formatCoord(target.y)}) · ${steps.length} step${steps.length === 1 ? '' : 's'}`, true);
  void fetchMapState();
}

async function executeReturnPoint(point) {
  if (!state.selectedProfile || !point?.returnPointId) return;
  clearPendingNpcAction();
  const profile = state.selectedProfile;
  try {
    await api(`/v1/profiles/${encodeURIComponent(profile)}/map/return-point`, {
      method: 'POST',
      body: JSON.stringify({ id: point.returnPointId })
    });
  } catch (error) {
    setStatus(error.message, true);
    return;
  }
  clearRoute();
  setStatus(`Teleport request sent to reverse return point: ${point.name}`, true);
  void fetchMapState();
}

async function executeTeleport(npc, link) {
  if (!state.selectedProfile) return;
  clearPendingNpcAction();
  const profile = state.selectedProfile;
  try {
    await api(`/v1/profiles/${encodeURIComponent(profile)}/map/teleport`, {
      method: 'POST',
      body: JSON.stringify({
        npcUid: npc.uid,
        targetId: link.targetId
      })
    });
  } catch (error) {
    setStatus(error.message, true);
    return;
  }
  clearRoute();
  setStatus(`Teleport request sent via ${npc.name} → ${link.zone || `destination ${link.targetId}`} (${link.regionName || `region ${link.region}`})`, true);
  void fetchMapState();
}

async function stopMovement() {
  if (!state.selectedProfile) return;
  clearPendingNpcAction();
  try {
    await api(`/v1/profiles/${encodeURIComponent(state.selectedProfile)}/map/stop`, {
      method: 'POST',
      body: JSON.stringify({})
    });
  } catch (error) {
    setStatus(error.message, true);
    return;
  }
  clearRoute();
  setStatus('Stopped navlink movement.', true);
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
  for (const button of modeButtons) {
    button.addEventListener('click', () => setMovementMode(button.dataset.mapMode));
  }
  showLabelsToggle?.addEventListener('change', () => {
    renderPlayer();
    renderEntities();
    renderOverlay();
  });
  showGridToggle?.addEventListener('change', renderGrid);
  showNavmeshToggle?.addEventListener('change', () => {
    navmeshKey = '';
    navmeshCells = [];
    renderNavmesh();
    if (showNavmeshToggle.checked) scheduleNavmeshRefresh();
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
  });
  stopMoveButton?.addEventListener('click', () => void stopMovement());
}

export function initMap() {
  if (!mapSection || !canvas) return;
  bindControls();
  if (state.selectedProfile) void loadStaticPoints();
  initViewportInteractions();
  updateRegionChip('', DEFAULT_REGION_ID);
  applyViewBox();
  refreshMapPresentation();
  pollTimer = setInterval(() => {
    if (document.hidden) return;
    if (!viewElement || viewElement.hidden) return;
    if (!state.selectedProfile) return;
    void refreshMap();
  }, POLL_INTERVAL_MS);
}
