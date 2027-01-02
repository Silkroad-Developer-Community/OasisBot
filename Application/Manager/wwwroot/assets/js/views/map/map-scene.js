import { SECTOR_SIZE, getSectorOrigins, toMapPoint, getVisibleWorldBounds, getViewportRect, getPixelsPerMapUnit } from './map-camera.js';
import { getEntityKey } from './map-data-source.js';

export const SHAPE_CIRCLE = 0;
export const SHAPE_DIAMOND = 1;
export const SHAPE_SQUARE = 2;
export const SHAPE_ARROW = 3;
export const SHAPE_TRIANGLE_UP = 4;
export const SHAPE_RING = 5;

const COLOR = {
  accent: [0.345, 0.651, 1, 1],
  pathLine: [1, 0.65, 0.25, 1],
  pathA: [0.494, 0.906, 0.529, 1],
  pathB: [1, 0.651, 0.341, 1],
  darkStroke: [0.04, 0.09, 0.1, 1],
  entityLabel: [0.91, 0.93, 0.96, 1],
  teleportLine: [0.84, 0.66, 1, 1],
  scriptLine: [0.31, 0.82, 0.77, 0.9],
  trainingFill: [1, 0.81, 0.33, 0.08],
  trainingStroke: [1, 0.81, 0.33, 1],
  destinationFill: [0.345, 0.651, 1, 0.16],
  destinationStroke: [0.345, 0.651, 1, 1],
  selectedRing: [0.345, 0.651, 1, 1],
  targetedRing: [0.753, 0.518, 0.988, 1],
  playerGlow: [0.345, 0.651, 1, 0.12],
  playerRingFill: [0.345, 0.651, 1, 0.16],
  playerRingStroke: [0.345, 0.651, 1, 0.65],
  playerBody: [0.345, 0.651, 1, 1],
  playerStroke: [0.91, 0.957, 1, 1],
  partyFill: [0.494, 0.906, 0.529, 1],
  partyStroke: [0.059, 0.141, 0.094, 1],
  partyRingFill: [0.494, 0.906, 0.529, 0.14],
  partyRingStroke: [0.494, 0.906, 0.529, 0.6],
  localFill: [1, 0.651, 0.341, 1],
  localStroke: [0.165, 0.086, 0.031, 1],
  localRingFill: [1, 0.651, 0.341, 0.14],
  localRingStroke: [1, 0.651, 0.341, 0.65],
  targetedFill: [0.753, 0.518, 0.988, 1],
  targetedStroke: [0.953, 0.91, 1, 1],
  targetedRingFill: [0.753, 0.518, 0.988, 0.16]
};

function rgba(color, alpha = 1) {
  return [color[0], color[1], color[2], color[3] * alpha];
}

export function getEntityFilterKey(entity) {
  if (!entity) return 'npc';
  if (entity.category === 'teleporter' || entity.category === 'return-point' || entity.category === 'ground-teleport') return 'teleporter';
  if (entity.category === 'unique-spawn') return 'monster';
  return entity.category === 'monster' || entity.category === 'npc' || entity.category === 'player' || entity.category === 'item' || entity.category === 'cos' ? entity.category : 'npc';
}

export function getMonsterType(entity, filters) {
  const rarity = String(entity?.rarity || 'General');
  const types = filters?.monsterTypes || {};
  return Object.prototype.hasOwnProperty.call(types, rarity) ? rarity : 'Unknown';
}

export function isEntityFilterEnabled(entity, filters = {}) {
  const filterKey = getEntityFilterKey(entity);
  if (filters[filterKey] === false) return false;
  if (filterKey === 'monster') {
    const type = getMonsterType(entity, filters);
    return filters.monsterTypes?.[type] !== false;
  }
  return true;
}

function isTargeted(player, uid) {
  return Boolean(player?.targetId) && Number(player.targetId) === Number(uid);
}

function addSpatial(buckets, bucketSize, candidate) {
  if (!Number.isFinite(candidate.x) || !Number.isFinite(candidate.y)) return;
  const bx = Math.floor(candidate.x / bucketSize);
  const by = Math.floor(candidate.y / bucketSize);
  const key = `${bx}:${by}`;
  let bucket = buckets.get(key);
  if (!bucket) {
    bucket = [];
    buckets.set(key, bucket);
  }
  bucket.push(candidate);
}

export function querySpatial(scene, mapX, mapY, pxPerMap, tolerancePx = 4) {
  if (!scene?.spatial) return null;
  const size = scene.spatial.bucketSize;
  const buckets = scene.spatial.buckets;
  const searchRadiusMap = 20 / Math.max(pxPerMap, 0.0001);
  const minX = Math.floor((mapX - searchRadiusMap) / size);
  const maxX = Math.floor((mapX + searchRadiusMap) / size);
  const minY = Math.floor((mapY - searchRadiusMap) / size);
  const maxY = Math.floor((mapY + searchRadiusMap) / size);
  let best = null;
  let bestDistance = Infinity;
  let bestPriority = Infinity;
  for (let bx = minX; bx <= maxX; bx++) {
    for (let by = minY; by <= maxY; by++) {
      const bucket = buckets.get(`${bx}:${by}`);
      if (!bucket) continue;
      for (const candidate of bucket) {
        const distMap = Math.hypot(candidate.x - mapX, candidate.y - mapY);
        const distPx = distMap * pxPerMap;
        if (distPx > candidate.radius + tolerancePx) continue;
        const priority = candidate.kind === 'player' ? 0 : candidate.priority;
        if (distPx < bestDistance || (distPx === bestDistance && priority < bestPriority)) {
          best = candidate;
          bestDistance = distPx;
          bestPriority = priority;
        }
      }
    }
  }
  return best;
}

function pushShape(shapes, shape) {
  shapes.push(shape);
}

function buildPartyAndLocalShapes(scene, state, shapes, buckets, player) {
  if (!player) return new Set();
  const filters = state.filters || {};
  const isDungeon = Boolean(state.isDungeon);
  const currentRegion = Number(player.region) || 0;
  const playerName = String(player.name || '').toLowerCase();
  const partyNames = new Set();
  const bucketSize = 64;

  if (filters.party !== false) {
    for (const member of state.partyMembers || []) {
      if (!member || member.isSelf) continue;
      const name = String(member.name || 'Party member');
      if (playerName && name.toLowerCase() === playerName) continue;
      if (isDungeon && Number(member.region) !== currentRegion) continue;
      partyNames.add(name.toLowerCase());
      const point = toMapPoint(member.x, member.y);
      const targeted = isTargeted(player, member.uniqueId);
      const ringColor = targeted ? COLOR.targetedRing : COLOR.partyRingStroke;
      const ringFill = targeted ? COLOR.targetedRingFill : COLOR.partyRingFill;
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius: 9,
        shape: SHAPE_CIRCLE,
        rotation: 0,
        fill: ringFill,
        stroke: ringColor,
        strokeWidth: 1.5
      });
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius: 5.5,
        shape: SHAPE_CIRCLE,
        rotation: 0,
        fill: targeted ? COLOR.targetedFill : COLOR.partyFill,
        stroke: targeted ? COLOR.targetedStroke : COLOR.partyStroke,
        strokeWidth: 1.5
      });
      addSpatial(buckets, bucketSize, {
        kind: 'party',
        entity: member,
        x: point.x,
        y: point.y,
        radius: 11,
        priority: 2
      });
    }
  }

  if (filters.local !== false) {
    for (const local of state.localPlayers || []) {
      if (!local) continue;
      if (isDungeon && Number(local.region) !== currentRegion) continue;
      const name = String(local.name || 'Local player');
      const key = name.toLowerCase();
      if (playerName && key === playerName) continue;
      if (partyNames.has(key)) continue;
      const point = toMapPoint(local.x, local.y);
      const targeted = isTargeted(player, local.uniqueId);
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius: 9,
        shape: SHAPE_CIRCLE,
        rotation: 0,
        fill: targeted ? COLOR.targetedRingFill : COLOR.localRingFill,
        stroke: targeted ? COLOR.targetedRing : COLOR.localRingStroke,
        strokeWidth: 1.5
      });
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius: 5.5,
        shape: SHAPE_CIRCLE,
        rotation: 0,
        fill: targeted ? COLOR.targetedFill : COLOR.localFill,
        stroke: targeted ? COLOR.targetedStroke : COLOR.localStroke,
        strokeWidth: 1.5
      });
      addSpatial(buckets, bucketSize, {
        kind: 'local',
        entity: local,
        x: point.x,
        y: point.y,
        radius: 11,
        priority: 3
      });
    }
  }
  return partyNames;
}

function findMountOwnerPoint(ownerUid, state, player) {
  if (!ownerUid) return null;
  if (player && Number(player.uid) === Number(ownerUid)) return toMapPoint(player.x, player.y);
  for (const entity of state.entities || []) {
    if (entity && entity.category === 'player' && Number(entity.uid) === Number(ownerUid)) return toMapPoint(entity.x, entity.y);
  }
  for (const member of state.partyMembers || []) {
    if (member && Number(member.uniqueId) === Number(ownerUid)) return toMapPoint(member.x, member.y);
  }
  for (const local of state.localPlayers || []) {
    if (local && Number(local.uniqueId) === Number(ownerUid)) return toMapPoint(local.x, local.y);
  }
  return null;
}

export function getEntityRenderPoint(entity, state, pxPerMap, player = state?.player) {
  const point = toMapPoint(entity.x, entity.y);
  if (!entity?.isMount || !entity.ownerUniqueId) return point;
  const owner = findMountOwnerPoint(entity.ownerUniqueId, state, player);
  if (!owner) return point;
  const offset = 14 / Math.max(pxPerMap || 1, 0.0001);
  return { x: owner.x + offset, y: owner.y };
}

function buildEntityShapes(scene, state, shapes, buckets, player, pxPerMap) {
  const filters = state.filters || {};
  const bucketSize = 64;
  const trackedPlayerNames = new Set([player?.name, ...(state.partyMembers || []).map((member) => member?.name), ...(state.localPlayers || []).map((local) => local?.name)].filter(Boolean).map((name) => String(name).toLowerCase()));

  for (const entity of state.entities || []) {
    if (!isEntityFilterEnabled(entity, filters)) continue;
    if (entity.category === 'player' && trackedPlayerNames.has(String(entity.name || '').toLowerCase())) continue;
    const key = getEntityKey(entity);
    const selected = state.selectedEntity === key;
    const targeted = isTargeted(player, entity.uid);
    const point = getEntityRenderPoint(entity, state, pxPerMap, player);
    const unique = entity.category === 'monster' && entity.isUnique;
    const ringRadius = entity.category === 'teleporter' || entity.category === 'unique-spawn' || entity.category === 'return-point' ? 13 : unique ? 13 : 10;

    if (selected || targeted) {
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius: ringRadius,
        shape: SHAPE_RING,
        rotation: 0,
        fill: [0, 0, 0, 0],
        stroke: targeted ? COLOR.targetedRing : COLOR.selectedRing,
        strokeWidth: 2.5
      });
    }

    const emitBody = (radius, shape, fill, stroke, strokeWidth, rotation = 0) => {
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius,
        shape,
        rotation,
        fill: targeted ? COLOR.targetedFill : fill,
        stroke: targeted ? COLOR.targetedStroke : stroke,
        strokeWidth
      });
    };

    if (entity.category === 'ground-teleport') {
      pushShape(shapes, {
        x: point.x,
        y: point.y,
        radius: 11,
        shape: SHAPE_RING,
        rotation: 0,
        fill: [0, 0, 0, 0],
        stroke: [0.31, 0.82, 0.77, 0.75],
        strokeWidth: 1.6
      });
      emitBody(7, SHAPE_CIRCLE, [0.31, 0.82, 0.77, 1], [0.055, 0.145, 0.141, 1], 1.8);
      emitBody(3.5, SHAPE_RING, [0, 0, 0, 0], [0.055, 0.145, 0.141, 1], 1.2);
    } else if (entity.category === 'return-point') {
      emitBody(7, SHAPE_CIRCLE, [0.494, 0.906, 0.529, 1], [0.063, 0.141, 0.094, 1], 1.8);
      emitBody(3.5, SHAPE_DIAMOND, [0.063, 0.141, 0.094, 1], [0, 0, 0, 0], 0);
    } else if (entity.category === 'unique-spawn') {
      emitBody(9, SHAPE_DIAMOND, [0.753, 0.518, 0.988, 1], [0.953, 0.91, 1, 1], 1.8);
      emitBody(2.5, SHAPE_CIRCLE, [0.165, 0.063, 0.22, 1], [0, 0, 0, 0], 0);
    } else if (entity.category === 'teleporter') {
      emitBody(7, SHAPE_DIAMOND, [1, 0.808, 0.329, 1], [0.102, 0.133, 0.173, 1], 1.8);
      emitBody(2.2, SHAPE_CIRCLE, [0.102, 0.133, 0.173, 1], [0, 0, 0, 0], 0);
    } else if (entity.category === 'item') {
      emitBody(4.5, SHAPE_DIAMOND, [1, 0.82, 0.4, 1], [0.227, 0.165, 0.02, 1], 1.4);
    } else if (entity.category === 'cos') {
      emitBody(6, SHAPE_CIRCLE, [0.957, 0.447, 0.714, 1], [0.227, 0.063, 0.153, 1], 1.5);
    } else if (entity.category === 'player') {
      emitBody(6.5, SHAPE_CIRCLE, [0.49, 0.827, 0.988, 1], [0.043, 0.145, 0.2, 1], 1.6);
    } else if (entity.category === 'monster') {
      emitBody(unique ? 8.5 : 5.5, SHAPE_CIRCLE, unique ? [0.753, 0.518, 0.988, 1] : [1, 0.482, 0.447, 1], unique ? [0.953, 0.91, 1, 1] : [0.165, 0.078, 0.078, 1], unique ? 2 : 1.4);
      emitBody(unique ? 3.4 : 2.4, SHAPE_TRIANGLE_UP, [0.078, 0.047, 0.047, 0.68], [0, 0, 0, 0], 0);
    } else {
      emitBody(5.5, SHAPE_CIRCLE, [0.31, 0.82, 0.77, 1], [0.055, 0.145, 0.141, 1], 1.6);
    }

    addSpatial(buckets, bucketSize, {
      kind: 'entity',
      entity,
      key,
      x: point.x,
      y: point.y,
      radius: Math.max(ringRadius, 10),
      priority: 4
    });
  }
}

function buildPlayerShapes(state, shapes, buckets, player) {
  if (!player) return;
  const point = toMapPoint(player.x, player.y);
  // The map Y axis is inverted, so the real world yaw is negated.
  const angle = Number.isFinite(Number(player.angle)) ? -Number(player.angle) : 0;
  pushShape(shapes, {
    x: point.x,
    y: point.y,
    radius: 21,
    shape: SHAPE_CIRCLE,
    rotation: 0,
    fill: [COLOR.playerBody[0], COLOR.playerBody[1], COLOR.playerBody[2], 0.1],
    stroke: [0, 0, 0, 0],
    strokeWidth: 0
  });
  pushShape(shapes, {
    x: point.x,
    y: point.y,
    radius: 12.5,
    shape: SHAPE_RING,
    rotation: 0,
    fill: [0, 0, 0, 0],
    stroke: [COLOR.playerBody[0], COLOR.playerBody[1], COLOR.playerBody[2], 0.5],
    strokeWidth: 1.25
  });
  pushShape(shapes, {
    x: point.x,
    y: point.y,
    radius: 9,
    shape: SHAPE_CIRCLE,
    rotation: 0,
    fill: [0.043, 0.086, 0.129, 0.94],
    stroke: [COLOR.playerBody[0], COLOR.playerBody[1], COLOR.playerBody[2], 0.85],
    strokeWidth: 1.5
  });
  pushShape(shapes, {
    x: point.x,
    y: point.y,
    radius: 7.5,
    shape: SHAPE_ARROW,
    rotation: angle,
    fill: COLOR.playerBody,
    stroke: COLOR.playerStroke,
    strokeWidth: 1.1
  });
  addSpatial(buckets, 64, {
    kind: 'player',
    entity: player,
    x: point.x,
    y: point.y,
    radius: 13,
    priority: 0
  });
}

function buildLines(state, lines) {
  const pathfinder = state.pathfinder;
  if (pathfinder) {
    for (const segment of pathfinder.walkSegments || []) {
      if (!Array.isArray(segment) || segment.length < 2) continue;
      lines.push({
        points: segment,
        color: COLOR.pathLine,
        width: 3,
        dashOn: 0,
        dashPeriod: 0
      });
    }
    for (const segment of pathfinder.teleportSegments || []) {
      if (!segment?.from || !segment?.to) continue;
      lines.push({
        points: [segment.from, segment.to],
        color: COLOR.teleportLine,
        width: 3,
        dashOn: 7,
        dashPeriod: 13
      });
    }
  }

  const player = state.player;
  if (!player) return;
  const playerPoint = toMapPoint(player.x, player.y);
  const activeRoute = state.activeRoute;

  if (activeRoute?.type === 'navlink') {
    if (Array.isArray(activeRoute.points) && activeRoute.points.length >= 2) {
      lines.push({
        points: activeRoute.points,
        color: COLOR.accent,
        width: 3,
        dashOn: 0,
        dashPeriod: 0
      });
    }
    for (const segment of activeRoute.teleportSegments || []) {
      if (!segment?.from || !segment?.to) continue;
      lines.push({
        points: [segment.from, segment.to],
        color: COLOR.teleportLine,
        width: 3,
        dashOn: 7,
        dashPeriod: 13
      });
    }
  } else {
    const target = activeRoute?.type === 'direct' ? activeRoute.target : player.destination;
    if (target) {
      const destinationPoint = toMapPoint(target.x, target.y);
      lines.push({
        points: [playerPoint, destinationPoint],
        color: COLOR.accent,
        width: 3,
        dashOn: 0,
        dashPeriod: 0
      });
    }
  }

  if (state.scriptRunning && Array.isArray(state.scriptRoute) && state.scriptRoute.length) {
    const scriptPoints = state.scriptRoute.map((point) => toMapPoint(point.x, point.y));
    lines.push({
      points: [playerPoint, ...scriptPoints],
      color: COLOR.scriptLine,
      width: 3,
      dashOn: 6,
      dashPeriod: 11
    });
  }

  if (state.trainingArea) {
    const center = toMapPoint(state.trainingArea.x, state.trainingArea.y);
    const radius = Math.max(1, Number(state.trainingArea.radius) || 0);
    const circle = [];
    const segments = 64;
    for (let index = 0; index <= segments; index++) {
      const theta = (index / segments) * Math.PI * 2;
      circle.push({
        x: center.x + Math.cos(theta) * radius,
        y: center.y + Math.sin(theta) * radius
      });
    }
    lines.push({
      points: circle,
      color: COLOR.trainingStroke,
      width: 1.5,
      dashOn: 7,
      dashPeriod: 12
    });
  }
}

function destinationMarkers(state) {
  const markers = [];
  const player = state.player;
  if (!player) return markers;
  if (state.activeRoute?.type === 'navlink' && state.activeRoute.destination) {
    markers.push(state.activeRoute.destination);
  } else {
    const target = state.activeRoute?.type === 'direct' ? state.activeRoute.target : player.destination;
    if (target) markers.push(toMapPoint(target.x, target.y));
  }
  if (state.scriptRunning && Array.isArray(state.scriptRoute) && state.scriptRoute.length) {
    markers.push(toMapPoint(state.scriptRoute[state.scriptRoute.length - 1].x, state.scriptRoute[state.scriptRoute.length - 1].y));
  }
  return markers;
}

function buildPathfinderShapes(state, shapes) {
  const pathfinder = state.pathfinder;
  if (!pathfinder) return;
  const addNode = (node, color, active) => {
    if (!node) return;
    const point = toMapPoint(node.x, node.y);
    pushShape(shapes, {
      x: point.x,
      y: point.y,
      radius: active ? 13 : 10,
      shape: SHAPE_RING,
      rotation: 0,
      fill: [0, 0, 0, 0],
      stroke: active ? [1, 0.93, 0.55, 1] : color,
      strokeWidth: active ? 2.4 : 1.6
    });
    pushShape(shapes, {
      x: point.x,
      y: point.y,
      radius: 6.5,
      shape: SHAPE_CIRCLE,
      rotation: 0,
      fill: color,
      stroke: [0.04, 0.07, 0.09, 1],
      strokeWidth: 1.5
    });
  };
  addNode(pathfinder.a, COLOR.pathA, Boolean(pathfinder.enabled) && pathfinder.activeNode === 'a');
  addNode(pathfinder.b, COLOR.pathB, Boolean(pathfinder.enabled) && pathfinder.activeNode === 'b');
}

export function buildMapScene(state, viewport) {
  const shapes = [];
  const lines = [];
  const buckets = new Map();
  const player = state.player;
  const pxPerMap = state.view ? getPixelsPerMapUnit(state.view, viewport) : 1;

  // Route destination markers live below entity markers.
  for (const marker of destinationMarkers(state)) {
    pushShape(shapes, {
      x: marker.x,
      y: marker.y,
      radius: 8,
      shape: SHAPE_CIRCLE,
      rotation: 0,
      fill: COLOR.destinationFill,
      stroke: COLOR.destinationStroke,
      strokeWidth: 2
    });
  }

  if (state.trainingArea) {
    const center = toMapPoint(state.trainingArea.x, state.trainingArea.y);
    pushShape(shapes, {
      x: center.x,
      y: center.y,
      radius: 3,
      shape: SHAPE_CIRCLE,
      rotation: 0,
      fill: [1, 0.808, 0.329, 1],
      stroke: [0.059, 0.094, 0.071, 0.9],
      strokeWidth: 1
    });
  }

  buildPartyAndLocalShapes(null, state, shapes, buckets, player);
  buildEntityShapes(null, state, shapes, buckets, player, pxPerMap);
  buildPlayerShapes(state, shapes, buckets, player);
  buildPathfinderShapes(state, shapes);
  buildLines(state, lines);

  return {
    shapes,
    lines,
    spatial: { bucketSize: 64, buckets },
    navmeshObjects: state.showNavmesh ? state.navmeshObjects || [] : [],
    navmeshEdges: state.showNavmesh ? state.navmeshEdges || [] : [],
    trainingArea: state.trainingArea
  };
}

export function getVisibleSectorList(state, viewport) {
  if (!state?.profile) return [];
  const bounds = getVisibleWorldBounds(state.view, viewport);
  const origins = getSectorOrigins(Boolean(state.isDungeon));
  const sxMin = Math.max(0, Math.floor(bounds.minX / SECTOR_SIZE) + origins.x - 1);
  const sxMax = Math.min(255, Math.floor(bounds.maxX / SECTOR_SIZE) + origins.x + 1);
  const syMin = Math.max(0, Math.floor(bounds.minY / SECTOR_SIZE) + origins.y - 1);
  const syMax = Math.min(255, Math.floor(bounds.maxY / SECTOR_SIZE) + origins.y + 1);
  const list = [];
  for (let sy = syMin; sy <= syMax; sy++) {
    for (let sx = sxMin; sx <= sxMax; sx++) {
      list.push({ sx, sy, origins });
    }
  }
  return list;
}

export function getSectorRect(sx, sy, origins) {
  return {
    x: (sx - origins.x) * SECTOR_SIZE,
    y: -((sy - origins.y) * SECTOR_SIZE + SECTOR_SIZE),
    width: SECTOR_SIZE,
    height: SECTOR_SIZE
  };
}

export { COLOR };
