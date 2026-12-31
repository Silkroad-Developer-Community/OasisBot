import { state, findClientForProfile } from '../../state.js';

const DB_NAME = 'oasisbot.manager.mapAssets';
const DB_VERSION = 1;
const TILE_STORE = 'tiles';
const MAX_MEMORY_TILES = 1536;
const MAX_MEMORY_BYTES = 256 * 1024 * 1024;
const RAW_TILE_SIZE = 384;
const RAW_TILE_BYTES = RAW_TILE_SIZE * RAW_TILE_SIZE * 4;
const MAX_RAW_TILES = 32;
const MAX_ICONS = 256;
const IDB_ENTRY_LIMIT = 768;

let dbPromise = null;
let activeClientKey = '';

function openDatabase() {
  if (dbPromise) return dbPromise;
  if (typeof indexedDB === 'undefined') {
    dbPromise = Promise.resolve(null);
    return dbPromise;
  }
  dbPromise = new Promise((resolve) => {
    try {
      const request = indexedDB.open(DB_NAME, DB_VERSION);
      request.onupgradeneeded = () => {
        const db = request.result;
        if (!db.objectStoreNames.contains(TILE_STORE)) {
          const store = db.createObjectStore(TILE_STORE);
        }
      };
      request.onsuccess = () => resolve(request.result);
      request.onerror = () => resolve(null);
      request.onblocked = () => resolve(null);
    } catch {
      resolve(null);
    }
  });
  return dbPromise;
}

async function idbGet(key) {
  const db = await openDatabase();
  if (!db) return null;
  return new Promise((resolve) => {
    try {
      const transaction = db.transaction(TILE_STORE, 'readonly');
      const request = transaction.objectStore(TILE_STORE).get(key);
      request.onsuccess = () => {
        const value = request.result;
        resolve(value && value.blob ? value : null);
      };
      request.onerror = () => resolve(null);
    } catch {
      resolve(null);
    }
  });
}

async function idbPut(key, blob) {
  const db = await openDatabase();
  if (!db) return;
  await new Promise((resolve) => {
    try {
      const transaction = db.transaction(TILE_STORE, 'readwrite');
      const store = transaction.objectStore(TILE_STORE);
      store.put({ blob, storedAt: Date.now() }, key);
      transaction.oncomplete = () => resolve();
      transaction.onerror = () => resolve();
      transaction.onabort = () => resolve();
    } catch {
      resolve();
    }
  });
  // Keep the cold cache bounded. This runs best-effort in the background.
  try {
    const transaction = db.transaction(TILE_STORE, 'readwrite');
    const store = transaction.objectStore(TILE_STORE);
    const countRequest = store.count();
    countRequest.onsuccess = () => {
      const count = Number(countRequest.result || 0);
      if (count <= IDB_ENTRY_LIMIT) return;
      const excess = count - IDB_ENTRY_LIMIT;
      const cursorRequest = store.openCursor();
      let removed = 0;
      cursorRequest.onsuccess = () => {
        const cursor = cursorRequest.result;
        if (!cursor || removed >= excess) return;
        cursor.delete();
        removed++;
        cursor.continue();
      };
    };
  } catch {
    // Ignore cache pruning failures.
  }
}

async function idbClear() {
  const db = await openDatabase();
  if (!db) return;
  await new Promise((resolve) => {
    try {
      const transaction = db.transaction(TILE_STORE, 'readwrite');
      transaction.objectStore(TILE_STORE).clear();
      transaction.oncomplete = () => resolve();
      transaction.onerror = () => resolve();
      transaction.onabort = () => resolve();
    } catch {
      resolve();
    }
  });
}

export function resolveMapClientKey(profile = state.selectedProfile) {
  if (!profile) return '';
  let client = null;
  try {
    client = findClientForProfile(profile);
  } catch {
    client = null;
  }
  const install = String(client?.installPath || '')
    .trim()
    .toLowerCase();
  const clientName = String(client?.name || '')
    .trim()
    .toLowerCase();
  // Include the profile so per-profile caches are evicted when switching profiles.
  return `${install || clientName || 'unknown'}::${String(profile).toLowerCase()}`;
}

export const MAP_TILE_SCALE = 4;
export const MAP_TILE_FORMAT_VERSION = 2;

export function buildTileKey(clientKey, { dungeon, dungeonName, floorName, sectorX, sectorY, scale = MAP_TILE_SCALE }) {
  const layer = dungeon && dungeonName && floorName ? `d:${dungeonName}:${floorName}` : 'world';
  return `${clientKey}|v${MAP_TILE_FORMAT_VERSION}|${layer}|${sectorX}x${sectorY}|s${scale}`;
}

export function buildTileUrl(profile, { dungeon, dungeonName, floorName, sectorX, sectorY, scale = MAP_TILE_SCALE }) {
  const params = [];
  if (dungeon && dungeonName && floorName) {
    params.push(`dungeon=${encodeURIComponent(dungeonName)}`);
    params.push(`floor=${encodeURIComponent(floorName)}`);
  }
  if (scale > 1) params.push(`scale=${scale}`);
  const query = params.length ? `?${params.join('&')}` : '';
  return `/v1/profiles/${encodeURIComponent(profile)}/map/sector/${sectorX}/${sectorY}${query}`;
}

export function isMissingTileKey(key) {
  return false;
}

export class MapAssetCache {
  constructor() {
    this.bitmaps = new Map();
    this.bitmapBytes = 0;
    this.negative = new Set();
    this.pending = new Map();
    this.rawTiles = new Map();
    this.rawNegative = new Set();
    this.rawPending = new Map();
    this.icons = new Map();
    this.iconPending = new Map();
    this.clientKey = '';
  }

  setClientKey(clientKey) {
    const next = String(clientKey || '');
    if (next === this.clientKey) return false;
    this.clientKey = next;
    this.clearMemory();
    return true;
  }

  clearMemory() {
    for (const entry of this.bitmaps.values()) {
      try {
        entry.bitmap?.close?.();
      } catch {
        // Ignore cleanup failures.
      }
    }
    this.bitmaps.clear();
    this.bitmapBytes = 0;
    this.negative.clear();
    this.pending.clear();
    this.rawTiles.clear();
    this.rawNegative.clear();
    this.rawPending.clear();
    for (const entry of this.icons.values()) {
      try {
        entry.bitmap?.close?.();
      } catch {
        // Ignore cleanup failures.
      }
    }
    this.icons.clear();
    this.iconPending.clear();
  }

  async clearAll() {
    activeClientKey = '';
    this.clearMemory();
    this.clientKey = '';
    await idbClear();
  }

  hasTexture(key) {
    return this.bitmaps.has(key);
  }

  isNegative(key) {
    return this.negative.has(key);
  }

  peekTile(key) {
    const entry = this.bitmaps.get(key);
    if (!entry) return null;
    // Refresh LRU order without re-fetching.
    this.bitmaps.delete(key);
    this.bitmaps.set(key, entry);
    return entry.bitmap;
  }

  trimMemory() {
    while (this.bitmaps.size > MAX_MEMORY_TILES || (this.bitmapBytes > MAX_MEMORY_BYTES && this.bitmaps.size > 1)) {
      const oldest = this.bitmaps.keys().next().value;
      if (oldest === undefined) break;
      this.removeBitmap(oldest);
    }
  }

  removeBitmap(key) {
    const entry = this.bitmaps.get(key);
    if (!entry) return;
    this.bitmaps.delete(key);
    this.bitmapBytes = Math.max(0, this.bitmapBytes - entry.bytes);
    try {
      entry.bitmap?.close?.();
    } catch {
      // Ignore cleanup failures.
    }
  }

  /**
   * Releases a decoded bitmap after a GPU texture has consumed it. The sector
   * stays cached in GPU memory and can be re-decoded from IndexedDB after a
   * context loss without hitting the network again.
   */
  releaseBitmap(key) {
    this.removeBitmap(key);
  }

  addBitmap(key, bitmap) {
    const bytes = Math.max(1, (bitmap.width || 1) * (bitmap.height || 1) * 4);
    const previous = this.bitmaps.get(key);
    if (previous) {
      this.bitmapBytes = Math.max(0, this.bitmapBytes - previous.bytes);
      try {
        previous.bitmap?.close?.();
      } catch {
        // Ignore cleanup failures.
      }
    }
    this.bitmaps.set(key, { bitmap, bytes });
    this.bitmapBytes += bytes;
    this.trimMemory();
  }

  decode(blob) {
    if (typeof createImageBitmap === 'function') {
      return createImageBitmap(blob);
    }
    return new Promise((resolve, reject) => {
      const url = URL.createObjectURL(blob);
      const image = new Image();
      image.onload = () => {
        URL.revokeObjectURL(url);
        resolve(image);
      };
      image.onerror = () => {
        URL.revokeObjectURL(url);
        reject(new Error('Could not decode image.'));
      };
      image.src = url;
    });
  }

  /**
   * Returns a promise resolving to an ImageBitmap, or null for a missing sector.
   * Requests are deduplicated per cache key and memory + IndexedDB backed.
   */
  requestTile(key, url, { clientKey = this.clientKey } = {}) {
    if (!key || !url) return Promise.resolve(null);
    if (clientKey !== this.clientKey) this.setClientKey(clientKey);
    if (this.negative.has(key)) return Promise.resolve(null);
    const cached = this.peekTile(key);
    if (cached) return Promise.resolve(cached);
    if (this.pending.has(key)) return this.pending.get(key);

    const promise = (async () => {
      try {
        const stored = await idbGet(key);
        if (stored?.blob) {
          try {
            const bitmap = await this.decode(stored.blob);
            if ((bitmap.width || 0) <= 1 && (bitmap.height || 0) <= 1) {
              this.negative.add(key);
              return null;
            }
            this.addBitmap(key, bitmap);
            return bitmap;
          } catch {
            // Fall through to network fetch on corrupt cache entries.
          }
        }

        const response = await fetch(url, { cache: 'no-store' });
        if (!response.ok) {
          if (response.status === 404) this.negative.add(key);
          return null;
        }
        const blob = await response.blob();
        if (!blob || blob.size === 0) {
          this.negative.add(key);
          return null;
        }
        let bitmap;
        try {
          bitmap = await this.decode(blob);
        } catch {
          this.negative.add(key);
          return null;
        }
        if ((bitmap.width || 0) <= 1 && (bitmap.height || 0) <= 1) {
          // Manager returns a transparent 1x1 WebP for sectors missing from the PK2 archive.
          try {
            bitmap.close?.();
          } catch {
            // Ignore cleanup failures.
          }
          this.negative.add(key);
          return null;
        }
        this.addBitmap(key, bitmap);
        void idbPut(key, blob);
        return bitmap;
      } catch {
        // Do not permanently classify transient network failures as missing sectors.
        return null;
      } finally {
        this.pending.delete(key);
      }
    })();

    this.pending.set(key, promise);
    return promise;
  }

  isRawNegative(key) {
    return this.rawNegative.has(key);
  }

  peekRawTile(key) {
    const entry = this.rawTiles.get(key);
    if (!entry) return null;
    this.rawTiles.delete(key);
    this.rawTiles.set(key, entry);
    return entry.bytes;
  }

  releaseRawTile(key) {
    this.rawTiles.delete(key);
  }

  requestRawTile(key, url, { clientKey = this.clientKey } = {}) {
    if (!key || !url) return Promise.resolve(null);
    if (clientKey !== this.clientKey) this.setClientKey(clientKey);
    if (this.rawNegative.has(key)) return Promise.resolve(null);
    const cached = this.peekRawTile(key);
    if (cached) return Promise.resolve(cached);
    if (this.rawPending.has(key)) return this.rawPending.get(key);

    const promise = (async () => {
      try {
        const stored = await idbGet(key);
        if (stored?.blob) {
          try {
            const buffer = await stored.blob.arrayBuffer();
            if (buffer.byteLength === RAW_TILE_BYTES) {
              const bytes = new Uint8Array(buffer);
              this.addRawTile(key, bytes);
              return bytes;
            }
          } catch {
            // Fall through to network fetch on corrupt cache entries.
          }
        }

        const response = await fetch(url, { cache: 'no-store' });
        if (!response.ok) {
          if (response.status === 404) this.rawNegative.add(key);
          return null;
        }
        const buffer = await response.arrayBuffer();
        if (!buffer || buffer.byteLength !== RAW_TILE_BYTES) {
          this.rawNegative.add(key);
          return null;
        }
        const bytes = new Uint8Array(buffer);
        this.addRawTile(key, bytes);
        void idbPut(key, new Blob([buffer]));
        return bytes;
      } catch {
        return null;
      } finally {
        this.rawPending.delete(key);
      }
    })();

    this.rawPending.set(key, promise);
    return promise;
  }

  addRawTile(key, bytes) {
    this.rawTiles.set(key, { bytes });
    while (this.rawTiles.size > MAX_RAW_TILES) {
      const oldest = this.rawTiles.keys().next().value;
      if (oldest === undefined) break;
      this.rawTiles.delete(oldest);
    }
  }

  requestIcon(key, url) {
    if (!key || !url) return Promise.resolve(null);
    const cached = this.icons.get(key);
    if (cached) {
      this.icons.delete(key);
      this.icons.set(key, cached);
      return Promise.resolve(cached.bitmap);
    }
    if (this.iconPending.has(key)) return this.iconPending.get(key);

    const promise = (async () => {
      try {
        const response = await fetch(url, { cache: 'no-store' });
        if (!response.ok) return null;
        const blob = await response.blob();
        const bitmap = await this.decode(blob);
        this.icons.set(key, { bitmap });
        while (this.icons.size > MAX_ICONS) {
          const oldestKey = this.icons.keys().next().value;
          const oldest = this.icons.get(oldestKey);
          this.icons.delete(oldestKey);
          try {
            oldest?.bitmap?.close?.();
          } catch {
            // Ignore cleanup failures.
          }
        }
        return bitmap;
      } catch {
        return null;
      } finally {
        this.iconPending.delete(key);
      }
    })();
    this.iconPending.set(key, promise);
    return promise;
  }

  getIcon(key) {
    return this.icons.get(key)?.bitmap || null;
  }
}

export const mapAssetCache = new MapAssetCache();
