export const SECTOR_SIZE = 192;
export const SECTOR_X_ORIGIN = 135;
export const SECTOR_Y_ORIGIN = 92;
export const DEFAULT_REGION_ID = 26001;
export const BASE_VIEW_WIDTH = 600;
export const BASE_VIEW_HEIGHT = 420;
export const MIN_ZOOM = 0.1;
export const MAX_ZOOM = 40;

export function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

export function sectorCenterX(sectorX) {
  return (sectorX - SECTOR_X_ORIGIN) * SECTOR_SIZE + SECTOR_SIZE / 2;
}

export function sectorCenterY(sectorY) {
  return (sectorY - SECTOR_Y_ORIGIN) * SECTOR_SIZE + SECTOR_SIZE / 2;
}

export function getSectorOrigins(isDungeon) {
  return isDungeon ? { x: 128, y: 128 } : { x: SECTOR_X_ORIGIN, y: SECTOR_Y_ORIGIN };
}

export function toMapPoint(x, y) {
  return { x: Number(x), y: -Number(y) };
}

export function toWorldPoint(mapX, mapY) {
  return { x: Number(mapX), y: -Number(mapY) };
}

export function distance(a, b) {
  return Math.hypot(a.x - b.x, a.y - b.y);
}

export function defaultMapView() {
  return {
    centerX: sectorCenterX(SECTOR_X_ORIGIN),
    centerY: -sectorCenterY(SECTOR_Y_ORIGIN),
    zoom: 1
  };
}

export function normalizeMapView(candidate) {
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

export function getViewportRect(viewport) {
  return viewport?.getBoundingClientRect?.() || { left: 0, top: 0, width: BASE_VIEW_WIDTH, height: BASE_VIEW_HEIGHT };
}

export function getViewportAspectRatio(viewport) {
  const rect = getViewportRect(viewport);
  if (!rect || rect.width <= 0 || rect.height <= 0) return BASE_VIEW_WIDTH / BASE_VIEW_HEIGHT;
  return rect.width / rect.height;
}

export function getViewSize(view, viewport) {
  const height = BASE_VIEW_HEIGHT / view.zoom;
  return {
    width: height * getViewportAspectRatio(viewport),
    height
  };
}

export function getPixelsPerMapUnit(view, viewport) {
  const rect = getViewportRect(viewport);
  const { height } = getViewSize(view, viewport);
  return rect.height > 0 && height > 0 ? rect.height / height : 1;
}

export function getVisibleMapBounds(view, viewport) {
  const { width, height } = getViewSize(view, viewport);
  const left = view.centerX - width / 2;
  const right = view.centerX + width / 2;
  const top = view.centerY - height / 2;
  const bottom = view.centerY + height / 2;
  return { left, right, top, bottom, width, height };
}

export function getVisibleWorldBounds(view, viewport) {
  const bounds = getVisibleMapBounds(view, viewport);
  return {
    minX: bounds.left,
    maxX: bounds.right,
    minY: -bounds.bottom,
    maxY: -bounds.top
  };
}

export function screenToMap(clientX, clientY, view, viewport) {
  const rect = getViewportRect(viewport);
  const { width, height } = getViewSize(view, viewport);
  const x = view.centerX - width / 2 + ((clientX - rect.left) / Math.max(1, rect.width)) * width;
  const y = view.centerY - height / 2 + ((clientY - rect.top) / Math.max(1, rect.height)) * height;
  return { x, y };
}

export function screenToWorldPoint(clientX, clientY, view, viewport) {
  const point = screenToMap(clientX, clientY, view, viewport);
  return toWorldPoint(point.x, point.y);
}

export function mapToScreen(mapX, mapY, view, viewport) {
  const rect = getViewportRect(viewport);
  const { width, height } = getViewSize(view, viewport);
  const sx = rect.left + ((mapX - (view.centerX - width / 2)) / width) * rect.width;
  const sy = rect.top + ((mapY - (view.centerY - height / 2)) / height) * rect.height;
  return { x: sx, y: sy };
}

export function zoomAt(clientX, clientY, nextZoom, view, viewport, onChange) {
  const targetZoom = clamp(nextZoom, MIN_ZOOM, MAX_ZOOM);
  if (Math.abs(targetZoom - view.zoom) < 0.001) return;
  const rect = getViewportRect(viewport);
  const anchor = screenToMap(clientX, clientY, view, viewport);
  const oldOffsetX = rect.width > 0 ? (clientX - rect.left) - rect.width / 2 : 0;
  const oldOffsetY = rect.height > 0 ? (clientY - rect.top) - rect.height / 2 : 0;
  const before = getViewSize(view, viewport);
  const anchorFromCenterX = ((clientX - rect.left) / Math.max(1, rect.width) - 0.5) * before.width;
  const anchorFromCenterY = ((clientY - rect.top) / Math.max(1, rect.height) - 0.5) * before.height;
  view.zoom = targetZoom;
  const after = getViewSize(view, viewport);
  // Keep the map point under the cursor fixed.
  view.centerX = anchor.x - ((anchorFromCenterX / before.width) * after.width);
  view.centerY = anchor.y - ((anchorFromCenterY / before.height) * after.height);
  void oldOffsetX;
  void oldOffsetY;
  onChange?.();
}

export function centerOnPoint(mapX, mapY, view, onChange) {
  view.centerX = mapX;
  view.centerY = mapY;
  onChange?.();
}

/**
 * Column-major orthographic view-projection matrix mapping map coordinates
 * (x right, y down) to WebGL clip space.
 */
export function getProjectionMatrix(view, viewport) {
  const bounds = getVisibleMapBounds(view, viewport);
  const left = bounds.left;
  const right = bounds.right;
  // Map y increases downward while clip space y increases upward.
  const bottom = bounds.bottom;
  const top = bounds.top;
  return new Float32Array([
    2 / (right - left),
    0,
    0,
    0,
    0,
    -2 / (bottom - top),
    0,
    0,
    0,
    0,
    -1,
    0,
    -(right + left) / (right - left),
    (top + bottom) / (bottom - top),
    0,
    1
  ]);
}

export function getVisibleSectorRange(view, viewport, isDungeon) {
  const bounds = getVisibleWorldBounds(view, viewport);
  const origins = getSectorOrigins(isDungeon);
  return {
    sxMin: Math.max(0, Math.floor(bounds.minX / SECTOR_SIZE) + origins.x - 1),
    sxMax: Math.min(255, Math.floor(bounds.maxX / SECTOR_SIZE) + origins.x + 1),
    syMin: Math.max(0, Math.floor(bounds.minY / SECTOR_SIZE) + origins.y - 1),
    syMax: Math.min(255, Math.floor(bounds.maxY / SECTOR_SIZE) + origins.y + 1),
    origins,
    bounds
  };
}
