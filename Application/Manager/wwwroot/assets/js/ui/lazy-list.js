/**
 * Renders a list in batches, mounting more items only as the sentinel comes near the viewport/scroll root.
 */
export function renderLazyList({
  container,
  items,
  renderItem,
  batchSize = 30,
  root = null,
  rootMargin = '300px',
  sentinel = null
} = {}) {
  const list = Array.isArray(items) ? items : [];
  const sentinelElement = sentinel || document.createElement('div');
  if (!sentinel) sentinelElement.className = 'lazy-list-sentinel';
  let index = 0;
  let observer = null;

  container.append(sentinelElement);

  const finished = () => index >= list.length;
  const loadNext = () => {
    if (finished()) return false;
    const end = Math.min(list.length, index + Math.max(1, batchSize));
    const fragment = document.createDocumentFragment();
    for (; index < end; index++) {
      const node = renderItem(list[index], index);
      if (node) fragment.append(node);
    }
    container.insertBefore(fragment, sentinelElement);
    if (finished()) {
      observer?.disconnect();
      sentinelElement.remove();
    }
    return true;
  };

  const loadAll = () => {
    while (!finished()) loadNext();
  };

  if (typeof IntersectionObserver !== 'undefined') {
    observer = new IntersectionObserver(
      (entries) => {
        if (!entries.some((entry) => entry.isIntersecting)) return;
        const before = index;
        loadNext();
        if (!finished() && index > before) {
          observer.unobserve(sentinelElement);
          observer.observe(sentinelElement);
        }
      },
      { root, rootMargin }
    );
    loadNext();
    if (!finished()) observer.observe(sentinelElement);
  } else {
    loadAll();
  }

  return {
    loadAll,
    disconnect() {
      observer?.disconnect();
      observer = null;
    }
  };
}
