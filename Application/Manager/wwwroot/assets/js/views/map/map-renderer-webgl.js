import {
  getProjectionMatrix,
  getPixelsPerMapUnit,
  getViewportRect,
  getViewSize,
  getVisibleMapBounds,
  getVisibleWorldBounds,
  getSectorOrigins,
  screenToMap,
  mapToScreen,
  toMapPoint,
  SECTOR_SIZE
} from './map-camera.js';
import {
  buildTileKey,
  buildTileUrl,
  mapAssetCache
} from './map-cache.js';
import {
  buildMapScene,
  getVisibleSectorList,
  getSectorRect,
  querySpatial,
  COLOR
} from './map-scene.js';
import { applyMapDelta } from './map-data-source.js';
import { MapLabelOverlay } from './map-overlay.js';

const MAX_TEXTURES = 1536;
const MAX_CONCURRENT_TILE_LOADS = 16;
const OVERVIEW_SECTORS = 16;
const OVERVIEW_PIXELS_PER_SECTOR = 24;
const OVERVIEW_SIZE = OVERVIEW_SECTORS * OVERVIEW_PIXELS_PER_SECTOR;
const OVERVIEW_BYTES = OVERVIEW_SIZE * OVERVIEW_SIZE * 4;
const OVERVIEW_ZOOM_THRESHOLD = 0.3;
const DETAIL_ZOOM_STEP = 0.8;
const DETAIL_SCALE_LOW = 4;
const DETAIL_SCALE_MID = 2;
const DETAIL_SCALE_FALLBACKS = { 1: [2, 4], 2: [4, 1], 4: [2, 1] };

function getDetailedScale(state) {
  return state.view.zoom > DETAIL_ZOOM_STEP ? DETAIL_SCALE_MID : DETAIL_SCALE_LOW;
}
const MAX_OVERVIEW_TEXTURES = 256;
const MAX_CONCURRENT_OVERVIEW_LOADS = 24;

function rgbaToCss(color) {
  return `rgba(${Math.round((color[0] || 0) * 255)}, ${Math.round((color[1] || 0) * 255)}, ${Math.round((color[2] || 0) * 255)}, ${color[3] ?? 1})`;
}

function compileShader(gl, type, source) {
  const shader = gl.createShader(type);
  gl.shaderSource(shader, source);
  gl.compileShader(shader);
  if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
    const log = gl.getShaderInfoLog(shader);
    gl.deleteShader(shader);
    throw new Error(`Map shader compile failed: ${log}`);
  }
  return shader;
}

function createProgram(gl, vertexSource, fragmentSource) {
  const program = gl.createProgram();
  const vs = compileShader(gl, gl.VERTEX_SHADER, vertexSource);
  const fs = compileShader(gl, gl.FRAGMENT_SHADER, fragmentSource);
  gl.attachShader(program, vs);
  gl.attachShader(program, fs);
  gl.linkProgram(program);
  gl.deleteShader(vs);
  gl.deleteShader(fs);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
    const log = gl.getProgramInfoLog(program);
    gl.deleteProgram(program);
    throw new Error(`Map program link failed: ${log}`);
  }
  return program;
}

const TILE_VS = `#version 300 es
precision highp float;
layout(location=0) in vec2 aUnit;
uniform mat4 uMatrix;
uniform vec4 uRect;
out vec2 vUv;
void main(){
  vec2 p = uRect.xy + aUnit * uRect.zw;
  vUv = aUnit;
  gl_Position = uMatrix * vec4(p, 0.0, 1.0);
}`;

const TILE_FS = `#version 300 es
precision highp float;
uniform sampler2D uTexture;
in vec2 vUv;
out vec4 outColor;
void main(){
  vec4 c = texture(uTexture, vUv);
  if (c.a <= 0.001) discard;
  outColor = c;
}`;

const GRID_VS = `#version 300 es
precision highp float;
layout(location=0) in vec2 aPos;
out vec2 vClip;
void main(){
  vClip = aPos;
  gl_Position = vec4(aPos, 0.0, 1.0);
}`;

const GRID_FS = `#version 300 es
precision highp float;
in vec2 vClip;
uniform vec4 uBounds; // left, right, top, bottom
uniform vec2 uOrigins;
uniform float uSectorSize;
uniform float uPxPerMap;
uniform vec4 uColor;
out vec4 outColor;
void main(){
  vec2 t = vClip * 0.5 + 0.5;
  vec2 mapPos = vec2(mix(uBounds.x, uBounds.y, t.x), mix(uBounds.w, uBounds.z, t.y));
  float gx = abs(fract(mapPos.x / uSectorSize + uOrigins.x + 0.5) - 0.5) * uSectorSize;
  float gy = abs(fract(mapPos.y / uSectorSize + uOrigins.y + 0.5) - 0.5) * uSectorSize;
  float d = min(gx, gy) * uPxPerMap;
  float a = 1.0 - smoothstep(0.35, 1.15, d);
  outColor = vec4(uColor.rgb, uColor.a * a);
}`;

const SOLID_VS = `#version 300 es
precision highp float;
layout(location=0) in vec2 aPos;
layout(location=1) in vec4 aColor;
uniform mat4 uMatrix;
out vec4 vColor;
void main(){
  vColor = aColor;
  gl_Position = uMatrix * vec4(aPos, 0.0, 1.0);
}`;

const SOLID_FS = `#version 300 es
precision highp float;
in vec4 vColor;
out vec4 outColor;
void main(){ outColor = vColor; }`;

const LINE_VS = `#version 300 es
precision highp float;
layout(location=0) in vec2 aPos;
layout(location=1) in vec2 aNormal;
layout(location=2) in float aSide;
layout(location=3) in vec4 aColor;
layout(location=4) in float aWidth;
layout(location=5) in float aDashDist;
layout(location=6) in vec2 aDash;
uniform mat4 uMatrix;
uniform float uPxPerMap;
out vec4 vColor;
out float vDashPx;
out vec2 vDash;
void main(){
  vec2 p = aPos + aNormal * (aSide * (aWidth * 0.5) / max(uPxPerMap, 0.0001));
  gl_Position = uMatrix * vec4(p, 0.0, 1.0);
  vColor = aColor;
  vDashPx = aDashDist * uPxPerMap;
  vDash = aDash;
}`;

const LINE_FS = `#version 300 es
precision highp float;
in vec4 vColor;
in float vDashPx;
in vec2 vDash;
out vec4 outColor;
void main(){
  if (vDash.y > 0.5) {
    if (mod(vDashPx, vDash.y) > vDash.x) discard;
  }
  outColor = vColor;
}`;

const SHAPE_VS = `#version 300 es
precision highp float;
layout(location=0) in vec2 aCorner;
layout(location=1) in vec2 aCenter;
layout(location=2) in float aRadius;
layout(location=3) in float aShape;
layout(location=4) in float aRotation;
layout(location=5) in vec4 aFill;
layout(location=6) in vec4 aStroke;
layout(location=7) in float aStrokeWidth;
uniform mat4 uMatrix;
uniform float uPxPerMap;
out vec2 vLocal;
out float vRadius;
out float vShape;
out float vStrokeWidth;
out vec4 vFill;
out vec4 vStroke;
void main(){
  float extent = aRadius + aStrokeWidth + 1.0;
  float c = cos(aRotation);
  float s = sin(aRotation);
  vec2 rotated = vec2(aCorner.x * c - aCorner.y * s, aCorner.x * s + aCorner.y * c) * extent;
  vec2 mapPos = aCenter + rotated / max(uPxPerMap, 0.0001);
  gl_Position = uMatrix * vec4(mapPos, 0.0, 1.0);
  vLocal = aCorner * extent;
  vRadius = aRadius;
  vShape = aShape;
  vStrokeWidth = aStrokeWidth;
  vFill = aFill;
  vStroke = aStroke;
}`;

const SHAPE_FS = `#version 300 es
precision highp float;
in vec2 vLocal;
in float vRadius;
in float vShape;
in float vStrokeWidth;
in vec4 vFill;
in vec4 vStroke;
out vec4 outColor;

float sdTriangle(vec2 p, vec2 p0, vec2 p1, vec2 p2){
  vec2 e0 = p1 - p0;
  vec2 e1 = p2 - p1;
  vec2 e2 = p0 - p2;
  vec2 v0 = p - p0;
  vec2 v1 = p - p1;
  vec2 v2 = p - p2;
  vec2 pq0 = v0 - e0 * clamp(dot(v0, e0) / max(dot(e0, e0), 0.00001), 0.0, 1.0);
  vec2 pq1 = v1 - e1 * clamp(dot(v1, e1) / max(dot(e1, e1), 0.00001), 0.0, 1.0);
  vec2 pq2 = v2 - e2 * clamp(dot(v2, e2) / max(dot(e2, e2), 0.00001), 0.0, 1.0);
  float s = sign(e0.x * e2.y - e0.y * e2.x);
  vec2 d = min(min(
    vec2(dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
    vec2(dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
    vec2(dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));
  return -sqrt(d.x) * sign(d.y);
}

float sdShape(){
  float r = max(vRadius, 0.001);
  if (vShape < 0.5) return length(vLocal) - r;
  if (vShape < 1.5) return (abs(vLocal.x) + abs(vLocal.y) - r) * 0.70710678;
  if (vShape < 2.5) {
    vec2 q = abs(vLocal) - r;
    return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0);
  }
  if (vShape < 3.5) {
    return sdTriangle(vLocal, vec2(r, 0.0), vec2(-r * 0.6, r * 0.8), vec2(-r * 0.6, -r * 0.8));
  }
  if (vShape < 4.5) {
    return sdTriangle(vLocal, vec2(0.0, -r), vec2(r * 0.85, r * 0.7), vec2(-r * 0.85, r * 0.7));
  }
  return abs(length(vLocal) - r) - vStrokeWidth * 0.5;
}

void main(){
  float d = sdShape();
  float aa = max(fwidth(d) * 0.75, 0.0001);
  if (vShape > 4.5) {
    float a = 1.0 - smoothstep(-aa, aa, d);
    outColor = vec4(vStroke.rgb, vStroke.a * a);
    return;
  }
  float fillA = 1.0 - smoothstep(-aa, aa, d);
  vec4 fillCol = vec4(vFill.rgb, vFill.a * fillA);
  vec4 strokeCol = vec4(0.0);
  if (vStrokeWidth > 0.0 && vStroke.a > 0.0) {
    float sw = vStrokeWidth;
    float band = smoothstep(-sw - aa, -sw + aa, d) * (1.0 - smoothstep(-aa, aa, d));
    strokeCol = vec4(vStroke.rgb, vStroke.a * band);
  }
  float outA = strokeCol.a + fillCol.a * (1.0 - strokeCol.a);
  vec3 outRgb = outA > 0.0001
    ? (strokeCol.rgb * strokeCol.a + fillCol.rgb * fillCol.a * (1.0 - strokeCol.a)) / outA
    : vec3(0.0);
  outColor = vec4(outRgb, outA);
}`;

const LINE_STRIDE = 13;
const SHAPE_STRIDE = 14;
const NAVMESH_OPACITY = 0.7;

function navMeshObjectColor(id) {
  const value = Number(id) >>> 0;
  if (value === 0) return [0, 192 / 255, 1, (128 / 255) * NAVMESH_OPACITY];
  const bit = (index) => (value >>> index) & 1;
  const r = Math.min((bit(4) + bit(1) * 2 + 1) * 63, 255) / 255;
  const g = Math.min((bit(3) + bit(2) * 2 + 1) * 63, 255) / 255;
  const b = Math.min((bit(5) + bit(0) * 2 + 1) * 63, 255) / 255;
  return [r, g, b, (128 / 255) * NAVMESH_OPACITY];
}

function navMeshEdgeColor(kind) {
  if (kind === 1) return [1, 0, 0, NAVMESH_OPACITY];
  if (kind === 2) return [0, 0, 1, NAVMESH_OPACITY];
  return [0, 1, 0, NAVMESH_OPACITY];
}

function buildLineVertices(scene) {
  const values = [];
  const pushSegment = (p0, p1, color, width, dashOn, dashPeriod, dashDistance) => {
    const dx = p1.x - p0.x;
    const dy = p1.y - p0.y;
    const length = Math.hypot(dx, dy);
    if (length < 0.0001) return dashDistance;
    const nx = -dy / length;
    const ny = dx / length;
    const d0 = dashDistance;
    const d1 = dashDistance + length;
    const push = (x, y, side, dash) => {
      values.push(
        x,
        y,
        nx,
        ny,
        side,
        color[0],
        color[1],
        color[2],
        color[3],
        width,
        dash,
        dashOn,
        dashPeriod
      );
    };
    push(p0.x, p0.y, -1, d0);
    push(p0.x, p0.y, 1, d0);
    push(p1.x, p1.y, -1, d1);
    push(p1.x, p1.y, -1, d1);
    push(p0.x, p0.y, 1, d0);
    push(p1.x, p1.y, 1, d1);
    return d1;
  };

  for (const edge of scene.navmeshEdges || []) {
    if (!Array.isArray(edge) || edge.length < 5) continue;
    const x1 = Number(edge[0]);
    const y1 = Number(edge[1]);
    const x2 = Number(edge[2]);
    const y2 = Number(edge[3]);
    const kind = Number(edge[4]) || 0;
    if (![x1, y1, x2, y2].every(Number.isFinite)) continue;
    pushSegment(
      { x: x1, y: -y1 },
      { x: x2, y: -y2 },
      navMeshEdgeColor(kind),
      1,
      0,
      0,
      0
    );
  }

  for (const line of scene.lines || []) {
    const points = line.points;
    if (!Array.isArray(points) || points.length < 2) continue;
    const color = line.color || COLOR.accent;
    const width = line.width || 3;
    const dashOn = line.dashOn || 0;
    const dashPeriod = line.dashPeriod || 0;
    let dashDistance = 0;
    for (let index = 0; index < points.length - 1; index++) {
      const p0 = points[index];
      const p1 = points[index + 1];
      if (!p0 || !p1) continue;
      dashDistance = pushSegment(p0, p1, color, width, dashOn, dashPeriod, dashDistance);
    }
  }
  return new Float32Array(values);
}

function buildSolidVertices(scene) {
  const values = [];
  const pushVertex = (x, y, color) => {
    values.push(x, y, color[0], color[1], color[2], color[3]);
  };
  if (scene.navmeshObjects?.length) {
    for (const object of scene.navmeshObjects) {
      if (!object || !Array.isArray(object.triangles)) continue;
      const color = navMeshObjectColor(object.id);
      const triangles = object.triangles;
      for (let index = 0; index + 5 < triangles.length; index += 6) {
        const x0 = Number(triangles[index]);
        const y0 = Number(triangles[index + 1]);
        const x1 = Number(triangles[index + 2]);
        const y1 = Number(triangles[index + 3]);
        const x2 = Number(triangles[index + 4]);
        const y2 = Number(triangles[index + 5]);
        if (![x0, y0, x1, y1, x2, y2].every(Number.isFinite)) continue;
        pushVertex(x0, -y0, color);
        pushVertex(x1, -y1, color);
        pushVertex(x2, -y2, color);
      }
    }
  }

  if (scene.trainingArea) {
    const center = toMapPoint(scene.trainingArea.x, scene.trainingArea.y);
    const radius = Math.max(1, Number(scene.trainingArea.radius) || 0);
    const segments = 64;
    for (let index = 0; index < segments; index++) {
      const a0 = (index / segments) * Math.PI * 2;
      const a1 = ((index + 1) / segments) * Math.PI * 2;
      pushVertex(center.x, center.y, COLOR.trainingFill);
      pushVertex(center.x + Math.cos(a0) * radius, center.y + Math.sin(a0) * radius, COLOR.trainingFill);
      pushVertex(center.x + Math.cos(a1) * radius, center.y + Math.sin(a1) * radius, COLOR.trainingFill);
    }
  }
  return new Float32Array(values);
}

function buildShapeInstances(shapes) {
  const values = new Float32Array((shapes?.length || 0) * SHAPE_STRIDE);
  let offset = 0;
  for (const shape of shapes || []) {
    values[offset++] = shape.x;
    values[offset++] = shape.y;
    values[offset++] = shape.radius;
    values[offset++] = shape.shape;
    values[offset++] = shape.rotation || 0;
    for (let i = 0; i < 4; i++) values[offset++] = shape.fill?.[i] ?? 0;
    for (let i = 0; i < 4; i++) values[offset++] = shape.stroke?.[i] ?? 0;
    values[offset++] = shape.strokeWidth || 0;
  }
  return values;
}

function sectorEntries(state, viewport) {
  if (!state?.profile || !state.clientKey || state.clientKey.startsWith('unknown::')) return [];
  const scale = getDetailedScale(state);
  const fallbackScales = DETAIL_SCALE_FALLBACKS[scale] || [4, 2, 1];
  return getVisibleSectorList(state, viewport).map((sector) => {
    const params = {
      dungeon: state.isDungeon,
      dungeonName: state.dungeonName,
      floorName: state.floorName,
      sectorX: sector.sx,
      sectorY: sector.sy
    };
    const key = buildTileKey(state.clientKey, { ...params, scale });
    const url = buildTileUrl(state.profile, { ...params, scale });
    const alternateKeys = fallbackScales.map((fallbackScale) =>
      buildTileKey(state.clientKey, { ...params, scale: fallbackScale })
    );
    const betterKeys = [1, 2]
      .filter((betterScale) => betterScale < scale)
      .map((betterScale) => buildTileKey(state.clientKey, { ...params, scale: betterScale }));
    return { ...sector, key, url, scale, alternateKeys, betterKeys };
  });
}

function requestSectorLoads(renderer, state, viewport) {
  const entries = sectorEntries(state, viewport);
  const clientKey = state.clientKey;
  const missing = [];
  for (const entry of entries) {
    if (renderer.hasTileResource?.(entry.key)) continue;
    if (renderer.hasBetterTile?.(entry)) continue;
    if (renderer.cache.isNegative(entry.key)) continue;
    if (renderer.cache.peekTile(entry.key)) continue;
    if (renderer.pendingTiles.has(entry.key)) continue;
    missing.push(entry);
  }
  if (!missing.length) return entries;

  // Load closest-to-center sectors first and limit concurrency so zooming far
  // out does not fire hundreds of simultaneous requests/decodes.
  const centerX = state.view.centerX;
  const centerY = state.view.centerY;
  missing.sort((a, b) => {
    const ar = getSectorRect(a.sx, a.sy, a.origins);
    const br = getSectorRect(b.sx, b.sy, b.origins);
    const ad = Math.hypot(ar.x + SECTOR_SIZE / 2 - centerX, ar.y + SECTOR_SIZE / 2 - centerY);
    const bd = Math.hypot(br.x + SECTOR_SIZE / 2 - centerX, br.y + SECTOR_SIZE / 2 - centerY);
    return ad - bd;
  });

  for (const entry of missing) {
    if (renderer.pendingTiles.size >= MAX_CONCURRENT_TILE_LOADS) break;
    const promise = renderer.cache.requestTile(entry.key, entry.url, { clientKey });
    renderer.pendingTiles.add(entry.key);
    promise
      .then((bitmap) => {
        renderer.pendingTiles.delete(entry.key);
        if (renderer.state?.clientKey !== clientKey) return;
        if (bitmap) {
          renderer.onTileLoaded?.(entry.key, bitmap);
          renderer.scheduleRender();
          return;
        }
        if (renderer.cache.isNegative(entry.key)) renderer.scheduleRender();
      })
      .catch(() => {
        renderer.pendingTiles.delete(entry.key);
      });
  }
  return entries;
}

function overviewEntries(state, viewport) {
  if (
    !state?.profile ||
    !state.clientKey ||
    state.clientKey.startsWith('unknown::') ||
    state.isDungeon
  )
    return [];
  const bounds = getVisibleWorldBounds(state.view, viewport);
  const origins = getSectorOrigins(false);
  const sxMin = Math.max(0, Math.floor(bounds.minX / SECTOR_SIZE) + origins.x);
  const sxMax = Math.min(255, Math.floor(bounds.maxX / SECTOR_SIZE) + origins.x);
  const syMin = Math.max(0, Math.floor(bounds.minY / SECTOR_SIZE) + origins.y);
  const syMax = Math.min(255, Math.floor(bounds.maxY / SECTOR_SIZE) + origins.y);
  const gxMin = Math.floor(sxMin / OVERVIEW_SECTORS);
  const gxMax = Math.floor(sxMax / OVERVIEW_SECTORS);
  const gyMin = Math.floor(syMin / OVERVIEW_SECTORS);
  const gyMax = Math.floor(syMax / OVERVIEW_SECTORS);
  const entries = [];
  const span = OVERVIEW_SECTORS * SECTOR_SIZE;
  for (let gy = gyMin; gy <= gyMax; gy++) {
    for (let gx = gxMin; gx <= gxMax; gx++) {
      const key = `${state.clientKey}|overview|${gx}x${gy}`;
      const url = `/v1/profiles/${encodeURIComponent(state.profile)}/map/overview/${gx}/${gy}`;
      entries.push({
        gx,
        gy,
        key,
        url,
        rect: {
          x: (gx * OVERVIEW_SECTORS - origins.x) * SECTOR_SIZE,
          y: -((gy * OVERVIEW_SECTORS + OVERVIEW_SECTORS - origins.y) * SECTOR_SIZE),
          width: span,
          height: span
        }
      });
    }
  }
  return entries;
}

function requestOverviewLoads(renderer, state, viewport) {
  const entries = overviewEntries(state, viewport);
  const clientKey = state.clientKey;
  let active = renderer.pendingOverviews.size;
  for (const entry of entries) {
    if (renderer.hasOverviewResource?.(entry.key)) continue;
    if (renderer.cache.isRawNegative(entry.key)) continue;
    if (renderer.cache.peekRawTile(entry.key)) continue;
    if (renderer.pendingOverviews.has(entry.key)) continue;
    if (active >= MAX_CONCURRENT_OVERVIEW_LOADS) break;
    active++;
    const promise = renderer.cache.requestRawTile(entry.key, entry.url, { clientKey });
    renderer.pendingOverviews.add(entry.key);
    promise
      .then((bytes) => {
        renderer.pendingOverviews.delete(entry.key);
        if (renderer.state?.clientKey !== clientKey) return;
        if (bytes) {
          renderer.onOverviewLoaded?.(entry.key, bytes);
          renderer.scheduleRender();
        } else if (renderer.cache.isRawNegative(entry.key)) {
          renderer.scheduleRender();
        }
      })
      .catch(() => {
        renderer.pendingOverviews.delete(entry.key);
      });
  }
  return entries;
}

class BaseMapRenderer {
  constructor(canvas, overlayCanvas, cache, viewport) {
    this.canvas = canvas;
    this.overlayCanvas = overlayCanvas;
    this.cache = cache || mapAssetCache;
    this.viewport = viewport;
    this.overlay = new MapLabelOverlay(overlayCanvas, viewport);
    this.state = null;
    this.scene = null;
    this.pendingTiles = new Set();
    this.raf = 0;
    this.destroyed = false;
    this.lastClientKey = '';
  }

  setState(state) {
    if (this.destroyed) return;
    const nextClientKey = state?.clientKey || '';
    const clientChanged = nextClientKey !== this.lastClientKey;
    if (clientChanged) {
      this.lastClientKey = nextClientKey;
      this.cache.setClientKey(nextClientKey);
      this.pendingTiles.clear();
      this.onClientChanged?.();
    }
    this.state = state;
    this.scene = buildMapScene(state);
    this.onStateChanged?.();
    this.scheduleRender();
  }

  applyDelta(delta) {
    if (!this.state || !delta) return;
    const next = applyMapDelta(this.state, delta);
    if (next === this.state) return;
    this.setState(next);
  }

  scheduleRender() {
    if (this.destroyed || this.raf) return;
    this.raf = requestAnimationFrame(() => {
      this.raf = 0;
      this.render();
    });
  }

  hitTest(clientX, clientY, tolerancePx = 4) {
    if (!this.state?.view || !this.scene) return null;
    const mapPoint = screenToMap(clientX, clientY, this.state.view, this.viewport);
    const pxPerMap = getPixelsPerMapUnit(this.state.view, this.viewport);
    return querySpatial(this.scene, mapPoint.x, mapPoint.y, pxPerMap, tolerancePx);
  }

  destroy() {
    this.destroyed = true;
    if (this.raf) cancelAnimationFrame(this.raf);
    this.raf = 0;
    this.onDestroy?.();
  }
}

class WebGLMapRenderer extends BaseMapRenderer {
  constructor(canvas, overlayCanvas, cache, viewport) {
    super(canvas, overlayCanvas, cache, viewport);
    this.gl = null;
    this.available = false;
    this.contextLost = false;
    this.textures = new Map();
    this.overviewTextures = new Map();
    this.textureClock = 0;
    this.pendingOverviews = new Set();
    this.visibleOverviewKeys = new Set();
    this.geometryDirty = true;
    this.shapeCount = 0;
    this.lineVertexCount = 0;
    this.solidVertexCount = 0;
    this.canvasSize = { width: 0, height: 0 };
    this.programs = {};
    this.buffers = {};
    this.vaos = {};
    this.boundContextLost = (event) => this.handleContextLost(event);
    this.boundContextRestored = () => this.handleContextRestored();
    canvas.addEventListener('webglcontextlost', this.boundContextLost, false);
    canvas.addEventListener('webglcontextrestored', this.boundContextRestored, false);

    try {
      this.gl = canvas.getContext('webgl2', {
        alpha: false,
        antialias: true,
        depth: false,
        stencil: false,
        premultipliedAlpha: false,
        preserveDrawingBuffer: false
      });
      if (!this.gl) throw new Error('WebGL2 unavailable');
      this.setupGL();
      this.available = true;
    } catch (error) {
      this.available = false;
      this.initError = error;
      if (error?.message !== 'WebGL2 unavailable') {
        console.warn('Map WebGL2 initialization failed:', error?.message || error);
      }
    }
  }

  setupGL() {
    const gl = this.gl;
    this.programs = {
      tile: createProgram(gl, TILE_VS, TILE_FS),
      grid: createProgram(gl, GRID_VS, GRID_FS),
      solid: createProgram(gl, SOLID_VS, SOLID_FS),
      line: createProgram(gl, LINE_VS, LINE_FS),
      shape: createProgram(gl, SHAPE_VS, SHAPE_FS)
    };

    const createBuffer = (data) => {
      const buffer = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(data), gl.STATIC_DRAW);
      return buffer;
    };
    this.buffers = {
      tileQuad: createBuffer([0, 0, 1, 0, 0, 1, 1, 1]),
      fullscreenQuad: createBuffer([-1, -1, 1, -1, -1, 1, 1, 1]),
      shapeCorner: createBuffer([-1, -1, 1, -1, -1, 1, 1, 1]),
      shapeInstances: gl.createBuffer(),
      lines: gl.createBuffer(),
      solid: gl.createBuffer()
    };

    // Tile VAO: unit quad.
    const tileVao = gl.createVertexArray();
    gl.bindVertexArray(tileVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.tileQuad);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindVertexArray(null);

    const gridVao = gl.createVertexArray();
    gl.bindVertexArray(gridVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.fullscreenQuad);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindVertexArray(null);

    const shapeVao = gl.createVertexArray();
    gl.bindVertexArray(shapeVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.shapeCorner);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.shapeInstances);
    const stride = SHAPE_STRIDE * 4;
    gl.enableVertexAttribArray(1);
    gl.vertexAttribPointer(1, 2, gl.FLOAT, false, stride, 0);
    gl.vertexAttribDivisor(1, 1);
    gl.enableVertexAttribArray(2);
    gl.vertexAttribPointer(2, 1, gl.FLOAT, false, stride, 2 * 4);
    gl.vertexAttribDivisor(2, 1);
    gl.enableVertexAttribArray(3);
    gl.vertexAttribPointer(3, 1, gl.FLOAT, false, stride, 3 * 4);
    gl.vertexAttribDivisor(3, 1);
    gl.enableVertexAttribArray(4);
    gl.vertexAttribPointer(4, 1, gl.FLOAT, false, stride, 4 * 4);
    gl.vertexAttribDivisor(4, 1);
    gl.enableVertexAttribArray(5);
    gl.vertexAttribPointer(5, 4, gl.FLOAT, false, stride, 5 * 4);
    gl.vertexAttribDivisor(5, 1);
    gl.enableVertexAttribArray(6);
    gl.vertexAttribPointer(6, 4, gl.FLOAT, false, stride, 9 * 4);
    gl.vertexAttribDivisor(6, 1);
    gl.enableVertexAttribArray(7);
    gl.vertexAttribPointer(7, 1, gl.FLOAT, false, stride, 13 * 4);
    gl.vertexAttribDivisor(7, 1);
    gl.bindVertexArray(null);

    const lineVao = gl.createVertexArray();
    gl.bindVertexArray(lineVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.lines);
    const lineStride = LINE_STRIDE * 4;
    const lineAttribs = [
      [0, 2, 0],
      [1, 2, 2 * 4],
      [2, 1, 4 * 4],
      [3, 4, 5 * 4],
      [4, 1, 9 * 4],
      [5, 1, 10 * 4],
      [6, 2, 11 * 4]
    ];
    for (const [location, size, offset] of lineAttribs) {
      gl.enableVertexAttribArray(location);
      gl.vertexAttribPointer(location, size, gl.FLOAT, false, lineStride, offset);
    }
    gl.bindVertexArray(null);

    const solidVao = gl.createVertexArray();
    gl.bindVertexArray(solidVao);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.solid);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 6 * 4, 0);
    gl.enableVertexAttribArray(1);
    gl.vertexAttribPointer(1, 4, gl.FLOAT, false, 6 * 4, 2 * 4);
    gl.bindVertexArray(null);

    this.vaos = { tile: tileVao, grid: gridVao, shape: shapeVao, line: lineVao, solid: solidVao };
  }

  handleContextLost(event) {
    event.preventDefault();
    this.contextLost = true;
  }

  handleContextRestored() {
    this.contextLost = false;
    try {
      this.textures.clear();
      this.overviewTextures.clear();
      this.pendingOverviews.clear();
      this.setupGL();
      this.geometryDirty = true;
      this.scheduleRender();
    } catch {
      // Keep waiting until context is usable.
    }
  }

  hasTileResource(key) {
    return this.textures.has(key);
  }

  hasBetterTile(entry) {
    return (entry.betterKeys || []).some((key) => this.textures.has(key));
  }

  hasOverviewResource(key) {
    return this.overviewTextures.has(key);
  }

  onClientChanged() {
    this.clearTextures();
    this.geometryDirty = true;
  }

  onStateChanged() {
    this.geometryDirty = true;
  }

  clearTextures() {
    const gl = this.gl;
    if (gl && !this.contextLost) {
      for (const entry of this.textures.values()) {
        try {
          gl.deleteTexture(entry.texture);
        } catch {
          // Ignore context-loss cleanup failures.
        }
      }
    }
    this.textures.clear();
    if (gl && !this.contextLost) {
      for (const entry of this.overviewTextures.values()) {
        try {
          gl.deleteTexture(entry.texture);
        } catch {
          // Ignore context-loss cleanup failures.
        }
      }
    }
    this.overviewTextures.clear();
    this.pendingOverviews.clear();
    this.visibleKeys = new Set();
    this.visibleOverviewKeys = new Set();
  }

  uploadGeometry() {
    const gl = this.gl;
    if (!gl || !this.scene) return;
    const shapes = buildShapeInstances(this.scene.shapes);
    const lines = buildLineVertices(this.scene);
    const solid = buildSolidVertices(this.scene);

    this.geometryDirty = false;
    this.shapeCount = this.scene.shapes?.length || 0;
    this.lineVertexCount = lines.length / LINE_STRIDE;
    this.solidVertexCount = solid.length / 6;

    if (this.shapeCount) {
      gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.shapeInstances);
      gl.bufferData(gl.ARRAY_BUFFER, shapes, gl.DYNAMIC_DRAW);
    }
    if (this.lineVertexCount) {
      gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.lines);
      gl.bufferData(gl.ARRAY_BUFFER, lines, gl.DYNAMIC_DRAW);
    }
    if (this.solidVertexCount) {
      gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers.solid);
      gl.bufferData(gl.ARRAY_BUFFER, solid, gl.DYNAMIC_DRAW);
    }
  }

  ensureCanvasSize() {
    const rect = getViewportRect(this.viewport);
    if (rect.width <= 0 || rect.height <= 0) return null;
    const dpr = Math.max(1, Math.min(window.devicePixelRatio || 1, 2));
    const width = Math.round(rect.width * dpr);
    const height = Math.round(rect.height * dpr);
    if (this.canvas.width !== width || this.canvas.height !== height) {
      this.canvas.width = width;
      this.canvas.height = height;
    }
    this.canvasSize = { width, height };
    return rect;
  }

  uploadTexture(key, bitmap) {
    const gl = this.gl;
    if (!gl || !bitmap) return null;
    const existing = this.textures.get(key);
    if (existing) {
      existing.lastUsed = ++this.textureClock;
      return existing.texture;
    }
    const texture = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, texture);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    try {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, bitmap);
    } catch {
      gl.deleteTexture(texture);
      return null;
    }
    const entry = { texture, lastUsed: ++this.textureClock };
    this.textures.set(key, entry);
    return texture;
  }

  uploadOverviewTexture(key, bytes) {
    const gl = this.gl;
    if (!gl || !bytes || bytes.byteLength !== OVERVIEW_BYTES) return null;
    const existing = this.overviewTextures.get(key);
    if (existing) {
      existing.lastUsed = ++this.textureClock;
      return existing.texture;
    }
    const texture = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, texture);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    try {
      gl.texImage2D(
        gl.TEXTURE_2D,
        0,
        gl.RGBA,
        OVERVIEW_SIZE,
        OVERVIEW_SIZE,
        0,
        gl.RGBA,
        gl.UNSIGNED_BYTE,
        bytes
      );
    } catch {
      gl.deleteTexture(texture);
      return null;
    }
    this.overviewTextures.set(key, { texture, lastUsed: ++this.textureClock });
    return texture;
  }

  onOverviewLoaded(key, bytes) {
    if (!this.gl || this.contextLost) return;
    const texture = this.uploadOverviewTexture(key, bytes);
    if (texture) this.cache.releaseRawTile(key);
  }

  evictOverviewTextures() {
    const protectedKeys = this.visibleOverviewKeys || new Set();
    const limit = Math.max(MAX_OVERVIEW_TEXTURES, protectedKeys.size);
    if (this.overviewTextures.size <= limit) return;
    const entries = Array.from(this.overviewTextures.entries()).sort(
      (a, b) => a[1].lastUsed - b[1].lastUsed
    );
    let removeCount = this.overviewTextures.size - limit;
    for (const [key, entry] of entries) {
      if (removeCount <= 0) break;
      if (protectedKeys.has(key)) continue;
      this.overviewTextures.delete(key);
      removeCount--;
      try {
        this.gl.deleteTexture(entry.texture);
      } catch {
        // Ignore cleanup failures.
      }
    }
  }

  onTileLoaded(key, bitmap) {
    if (!this.gl || this.contextLost) return;
    const texture = this.uploadTexture(key, bitmap);
    if (texture) this.cache.releaseBitmap(key);
  }

  evictTextures() {
    const protectedKeys = this.visibleKeys || new Set();
    const limit = Math.max(MAX_TEXTURES, protectedKeys.size);
    if (this.textures.size <= limit) return;
    const entries = Array.from(this.textures.entries()).sort(
      (a, b) => a[1].lastUsed - b[1].lastUsed
    );
    let removeCount = this.textures.size - limit;
    for (const [key, entry] of entries) {
      if (removeCount <= 0) break;
      if (protectedKeys.has(key)) continue;
      this.textures.delete(key);
      removeCount--;
      try {
        this.gl.deleteTexture(entry.texture);
      } catch {
        // Ignore cleanup failures.
      }
    }
  }

  render() {
    if (this.destroyed || !this.state || !this.gl) return;
    if (this.contextLost) return;
    const gl = this.gl;
    const rect = this.ensureCanvasSize();
    if (!rect) return;

    const useOverview = !this.state.isDungeon && this.state.view.zoom <= OVERVIEW_ZOOM_THRESHOLD;
    if (useOverview) requestOverviewLoads(this, this.state, this.viewport);
    else requestSectorLoads(this, this.state, this.viewport);
    if (this.geometryDirty) this.uploadGeometry();

    gl.viewport(0, 0, this.canvas.width, this.canvas.height);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
    gl.disable(gl.DEPTH_TEST);
    gl.disable(gl.CULL_FACE);
    gl.clearColor(0.051, 0.09, 0.075, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);

    const state = this.state;
    const view = state.view;
    const matrix = getProjectionMatrix(view, this.viewport);
    const pxPerMap = getPixelsPerMapUnit(view, this.viewport);
    const entries = useOverview ? [] : sectorEntries(state, this.viewport);
    if (!useOverview) this.visibleKeys = new Set(entries.map((entry) => entry.key));

    // 1. Terrain tiles (overview raw tiles at low zoom, detailed sectors otherwise).
    gl.useProgram(this.programs.tile);
    gl.uniformMatrix4fv(gl.getUniformLocation(this.programs.tile, 'uMatrix'), false, matrix);
    gl.uniform1i(gl.getUniformLocation(this.programs.tile, 'uTexture'), 0);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindVertexArray(this.vaos.tile);
    if (useOverview) {
      const overviewList = overviewEntries(state, this.viewport);
      this.visibleOverviewKeys = new Set(overviewList.map((entry) => entry.key));
      for (const entry of overviewList) {
        const cachedTexture = this.overviewTextures.get(entry.key);
        if (!cachedTexture) continue;
        cachedTexture.lastUsed = ++this.textureClock;
        gl.bindTexture(gl.TEXTURE_2D, cachedTexture.texture);
        gl.uniform4f(
          gl.getUniformLocation(this.programs.tile, 'uRect'),
          entry.rect.x,
          entry.rect.y,
          entry.rect.width,
          entry.rect.height
        );
        gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
      }
      this.evictOverviewTextures();
      this.visibleKeys = new Set();
    } else {
      this.visibleOverviewKeys = new Set();
      for (const entry of entries) {
        let drawKey = entry.key;
        let cachedTexture = this.textures.get(drawKey);
        if (!cachedTexture) {
          const bitmap = this.cache.peekTile(entry.key);
          if (bitmap) {
            this.uploadTexture(entry.key, bitmap);
            cachedTexture = this.textures.get(entry.key);
          }
        }
        if (!cachedTexture) {
          for (const alternateKey of entry.alternateKeys || []) {
            const alternate = this.textures.get(alternateKey);
            if (!alternate) continue;
            drawKey = alternateKey;
            cachedTexture = alternate;
            this.visibleKeys.add(alternateKey);
            break;
          }
        }
        if (!cachedTexture) continue;
        cachedTexture.lastUsed = ++this.textureClock;
        gl.bindTexture(gl.TEXTURE_2D, cachedTexture.texture);
        const mapRect = getSectorRect(entry.sx, entry.sy, entry.origins);
        gl.uniform4f(
          gl.getUniformLocation(this.programs.tile, 'uRect'),
          mapRect.x,
          mapRect.y,
          mapRect.width,
          mapRect.height
        );
        gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
      }
      this.evictTextures();
    }
    gl.bindVertexArray(null);

    // 2. Grid.
    if (state.showGrid) {
      const bounds = getVisibleMapBounds(view, this.viewport);
      const origins = getSectorOrigins(Boolean(state.isDungeon));
      gl.useProgram(this.programs.grid);
      gl.uniform4f(
        gl.getUniformLocation(this.programs.grid, 'uBounds'),
        bounds.left,
        bounds.right,
        bounds.top,
        bounds.bottom
      );
      gl.uniform2f(
        gl.getUniformLocation(this.programs.grid, 'uOrigins'),
        origins.x,
        origins.y
      );
      gl.uniform1f(
        gl.getUniformLocation(this.programs.grid, 'uSectorSize'),
        SECTOR_SIZE
      );
      gl.uniform1f(
        gl.getUniformLocation(this.programs.grid, 'uPxPerMap'),
        pxPerMap
      );
      gl.uniform4f(
        gl.getUniformLocation(this.programs.grid, 'uColor'),
        140 / 255,
        174 / 255,
        198 / 255,
        0.24
      );
      gl.bindVertexArray(this.vaos.grid);
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
      gl.bindVertexArray(null);
    }

    // 3. Navmesh object fills + training area fill.
    if (this.solidVertexCount) {
      gl.useProgram(this.programs.solid);
      gl.uniformMatrix4fv(
        gl.getUniformLocation(this.programs.solid, 'uMatrix'),
        false,
        matrix
      );
      gl.bindVertexArray(this.vaos.solid);
      gl.drawArrays(gl.TRIANGLES, 0, this.solidVertexCount);
      gl.bindVertexArray(null);
    }

    // 4. Routes / training outline.
    if (this.lineVertexCount) {
      gl.useProgram(this.programs.line);
      gl.uniformMatrix4fv(
        gl.getUniformLocation(this.programs.line, 'uMatrix'),
        false,
        matrix
      );
      gl.uniform1f(
        gl.getUniformLocation(this.programs.line, 'uPxPerMap'),
        pxPerMap
      );
      gl.bindVertexArray(this.vaos.line);
      gl.drawArrays(gl.TRIANGLES, 0, this.lineVertexCount);
      gl.bindVertexArray(null);
    }

    // 5. Entities, party/local players and player marker.
    if (this.shapeCount) {
      gl.useProgram(this.programs.shape);
      gl.uniformMatrix4fv(
        gl.getUniformLocation(this.programs.shape, 'uMatrix'),
        false,
        matrix
      );
      gl.uniform1f(
        gl.getUniformLocation(this.programs.shape, 'uPxPerMap'),
        pxPerMap
      );
      gl.bindVertexArray(this.vaos.shape);
      gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, this.shapeCount);
      gl.bindVertexArray(null);
    }

    // 6. Canvas2D label overlay.
    this.overlay.draw(state);
  }

  onDestroy() {
    this.canvas.removeEventListener('webglcontextlost', this.boundContextLost, false);
    this.canvas.removeEventListener('webglcontextrestored', this.boundContextRestored, false);
    this.clearTextures();
  }
}

class Canvas2DMapRenderer extends BaseMapRenderer {
  constructor(canvas, overlayCanvas, cache, viewport) {
    super(canvas, overlayCanvas, cache, viewport);
    this.ctx = canvas.getContext('2d');
    this.canvasSize = { width: 0, height: 0 };
    this.available = Boolean(this.ctx);
  }

  ensureCanvasSize() {
    const rect = getViewportRect(this.viewport);
    if (rect.width <= 0 || rect.height <= 0) return null;
    const dpr = Math.max(1, Math.min(window.devicePixelRatio || 1, 2));
    const width = Math.round(rect.width * dpr);
    const height = Math.round(rect.height * dpr);
    if (this.canvas.width !== width || this.canvas.height !== height) {
      this.canvas.width = width;
      this.canvas.height = height;
    }
    this.canvasSize = { width, height };
    this.ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    return rect;
  }

  render() {
    if (this.destroyed || !this.state || !this.ctx) return;
    const ctx = this.ctx;
    const rect = this.ensureCanvasSize();
    if (!rect) return;
    const state = this.state;
    const view = state.view;
    const scene = this.scene;
    const entries = requestSectorLoads(this, state, this.viewport);
    const toScreen = (mapX, mapY) => {
      const point = mapToScreen(mapX, mapY, view, this.viewport);
      return { x: point.x - rect.left, y: point.y - rect.top };
    };
    const pxPerMap = getPixelsPerMapUnit(view, this.viewport);

    ctx.clearRect(0, 0, rect.width, rect.height);
    ctx.fillStyle = '#0d1713';
    ctx.fillRect(0, 0, rect.width, rect.height);

    // Tiles.
    ctx.imageSmoothingEnabled = true;
    for (const entry of entries) {
      let bitmap = this.cache.peekTile(entry.key);
      if (!bitmap) {
        for (const alternateKey of entry.alternateKeys || []) {
          bitmap = this.cache.peekTile(alternateKey);
          if (bitmap) break;
        }
      }
      if (!bitmap) continue;
      const mapRect = getSectorRect(entry.sx, entry.sy, entry.origins);
      const topLeft = toScreen(mapRect.x, mapRect.y);
      const bottomRight = toScreen(mapRect.x + mapRect.width, mapRect.y + mapRect.height);
      ctx.drawImage(
        bitmap,
        topLeft.x,
        topLeft.y,
        bottomRight.x - topLeft.x,
        bottomRight.y - topLeft.y
      );
    }

    // Grid.
    if (state.showGrid) {
      const bounds = getVisibleWorldBounds(view, this.viewport);
      const origins = getSectorOrigins(Boolean(state.isDungeon));
      const sxMin = Math.floor(bounds.minX / SECTOR_SIZE) + origins.x;
      const sxMax = Math.floor(bounds.maxX / SECTOR_SIZE) + origins.x + 1;
      const syMin = Math.floor(bounds.minY / SECTOR_SIZE) + origins.y;
      const syMax = Math.floor(bounds.maxY / SECTOR_SIZE) + origins.y + 1;
      ctx.strokeStyle = 'rgba(140, 174, 198, 0.2)';
      ctx.lineWidth = 1;
      ctx.beginPath();
      for (let sx = sxMin; sx <= sxMax; sx++) {
        const mapX = (sx - origins.x) * SECTOR_SIZE;
        const p0 = toScreen(mapX, -bounds.maxY);
        const p1 = toScreen(mapX, -bounds.minY);
        ctx.moveTo(p0.x, p0.y);
        ctx.lineTo(p1.x, p1.y);
      }
      for (let sy = syMin; sy <= syMax; sy++) {
        const mapY = -((sy - origins.y) * SECTOR_SIZE);
        const p0 = toScreen(bounds.minX, mapY);
        const p1 = toScreen(bounds.maxX, mapY);
        ctx.moveTo(p0.x, p0.y);
        ctx.lineTo(p1.x, p1.y);
      }
      ctx.stroke();
    }

    // Navmesh object fills.
    for (const object of scene.navmeshObjects || []) {
      if (!object || !Array.isArray(object.triangles)) continue;
      ctx.fillStyle = rgbaToCss(navMeshObjectColor(object.id));
      const triangles = object.triangles;
      for (let index = 0; index + 5 < triangles.length; index += 6) {
        const p0 = toScreen(Number(triangles[index]), -Number(triangles[index + 1]));
        const p1 = toScreen(Number(triangles[index + 2]), -Number(triangles[index + 3]));
        const p2 = toScreen(Number(triangles[index + 4]), -Number(triangles[index + 5]));
        if (![p0.x, p0.y, p1.x, p1.y, p2.x, p2.y].every(Number.isFinite)) continue;
        ctx.beginPath();
        ctx.moveTo(p0.x, p0.y);
        ctx.lineTo(p1.x, p1.y);
        ctx.lineTo(p2.x, p2.y);
        ctx.closePath();
        ctx.fill();
      }
    }

    // Navmesh edges.
    ctx.lineWidth = 1;
    for (const kind of [0, 1, 2]) {
      ctx.strokeStyle = rgbaToCss(navMeshEdgeColor(kind));
      ctx.beginPath();
      for (const edge of scene.navmeshEdges || []) {
        if (!Array.isArray(edge) || edge.length < 5) continue;
        if ((Number(edge[4]) || 0) !== kind) continue;
        const p0 = toScreen(Number(edge[0]), -Number(edge[1]));
        const p1 = toScreen(Number(edge[2]), -Number(edge[3]));
        if (![p0.x, p0.y, p1.x, p1.y].every(Number.isFinite)) continue;
        ctx.moveTo(p0.x, p0.y);
        ctx.lineTo(p1.x, p1.y);
      }
      ctx.stroke();
    }

    // Training area fill.
    if (scene.trainingArea) {
      const center = toScreen(
        ...Object.values(toMapPoint(scene.trainingArea.x, scene.trainingArea.y))
      );
      const radiusPx = Math.max(1, scene.trainingArea.radius) * pxPerMap;
      ctx.beginPath();
      ctx.arc(center.x, center.y, radiusPx, 0, Math.PI * 2);
      ctx.fillStyle = 'rgba(255, 206, 84, 0.08)';
      ctx.fill();
    }

    // Polyline routes + training outline.
    for (const line of scene.lines || []) {
      if (!Array.isArray(line.points) || line.points.length < 2) continue;
      ctx.beginPath();
      ctx.strokeStyle = rgbaToCss(line.color || COLOR.accent);
      ctx.lineWidth = line.width || 3;
      ctx.lineCap = 'round';
      ctx.lineJoin = 'round';
      if (line.dashPeriod > 0) {
        ctx.setLineDash([line.dashOn, Math.max(1, line.dashPeriod - line.dashOn)]);
      } else {
        ctx.setLineDash([]);
      }
      for (let index = 0; index < line.points.length; index++) {
        const point = toScreen(line.points[index].x, line.points[index].y);
        if (index === 0) ctx.moveTo(point.x, point.y);
        else ctx.lineTo(point.x, point.y);
      }
      ctx.stroke();
    }
    ctx.setLineDash([]);

    // Markers.
    for (const shape of scene.shapes || []) {
      const point = toScreen(shape.x, shape.y);
      const radius = shape.radius;
      ctx.save();
      ctx.translate(point.x, point.y);
      ctx.rotate(shape.rotation || 0);
      ctx.beginPath();
      if (shape.shape === 0) {
        ctx.arc(0, 0, radius, 0, Math.PI * 2);
      } else if (shape.shape === 1) {
        ctx.moveTo(radius, 0);
        ctx.lineTo(0, radius);
        ctx.lineTo(-radius, 0);
        ctx.lineTo(0, -radius);
        ctx.closePath();
      } else if (shape.shape === 2) {
        ctx.rect(-radius, -radius, radius * 2, radius * 2);
      } else if (shape.shape === 3) {
        ctx.moveTo(radius, 0);
        ctx.lineTo(-radius * 0.6, radius * 0.8);
        ctx.lineTo(-radius * 0.6, -radius * 0.8);
        ctx.closePath();
      } else if (shape.shape === 4) {
        ctx.moveTo(0, -radius);
        ctx.lineTo(radius * 0.85, radius * 0.7);
        ctx.lineTo(-radius * 0.85, radius * 0.7);
        ctx.closePath();
      } else {
        ctx.arc(0, 0, radius, 0, Math.PI * 2);
      }
      if (shape.shape === 5) {
        ctx.strokeStyle = rgbaToCss(shape.stroke);
        ctx.lineWidth = shape.strokeWidth || 1;
        ctx.stroke();
      } else {
        if ((shape.fill?.[3] ?? 0) > 0) {
          ctx.fillStyle = rgbaToCss(shape.fill);
          ctx.fill();
        }
        if ((shape.stroke?.[3] ?? 0) > 0 && (shape.strokeWidth ?? 0) > 0) {
          ctx.strokeStyle = rgbaToCss(shape.stroke);
          ctx.lineWidth = shape.strokeWidth;
          ctx.stroke();
        }
      }
      ctx.restore();
    }

    this.overlay.draw(state);
  }
}

export function createMapRenderer(canvas, overlayCanvas, cache, viewport) {
  if (!canvas) return null;
  const webglRenderer = new WebGLMapRenderer(canvas, overlayCanvas, cache, viewport);
  if (webglRenderer.available) return webglRenderer;
  webglRenderer.destroy();
  return new Canvas2DMapRenderer(canvas, overlayCanvas, cache, viewport);
}
