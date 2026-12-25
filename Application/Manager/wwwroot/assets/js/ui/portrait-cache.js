const portraitCache = new Map();
const MAX_CACHE_ENTRIES = 64;

function cacheKey(profile, portrait) {
  return `${String(profile || '').toLowerCase()}|${String(portrait || '').toLowerCase()}`;
}

function evictOldPortraits() {
  while (portraitCache.size > MAX_CACHE_ENTRIES) {
    const oldestKey = portraitCache.keys().next().value;
    const entry = portraitCache.get(oldestKey);
    portraitCache.delete(oldestKey);
    if (entry?.url) URL.revokeObjectURL(entry.url);
  }
}

export function getCachedPortraitUrl(profile, portrait) {
  if (!profile || !portrait) return '';
  return portraitCache.get(cacheKey(profile, portrait))?.url || '';
}

export function loadPortraitUrl(profile, portrait) {
  if (!profile || !portrait) return Promise.resolve('');
  const key = cacheKey(profile, portrait);
  const existing = portraitCache.get(key);
  if (existing) return existing.promise;

  const entry = { url: '', promise: null };
  entry.promise = fetch(`/v1/profiles/${encodeURIComponent(profile)}/character-portrait/${encodeURIComponent(portrait)}`)
    .then((response) => {
      if (!response.ok) throw new Error(`Character portrait request failed (${response.status}).`);
      return response.blob();
    })
    .then((blob) => {
      const url = URL.createObjectURL(blob);
      entry.url = url;
      evictOldPortraits();
      return url;
    })
    .catch((error) => {
      if (portraitCache.get(key) === entry) portraitCache.delete(key);
      throw error;
    });
  portraitCache.set(key, entry);
  return entry.promise;
}
