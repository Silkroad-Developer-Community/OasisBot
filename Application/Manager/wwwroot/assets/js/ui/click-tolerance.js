const MAX_DRAG_DISTANCE = 16;
const SNAP_RADIUS = 12;

const CLICKABLE_SELECTOR = [
  'button',
  'a[href]',
  'summary',
  'select',
  'textarea',
  'label',
  'input:not([type="hidden"]):not([type="range"])',
  '[role="button"]',
  '[role="link"]',
  '[role="option"]',
  '[role="tab"]',
  '[role="menuitem"]',
  '[tabindex]:not([tabindex="-1"])',
  '.inventory-slot',
  '.leveling-tree-row-head'
].join(',');

let pointerGesture = null;
let pendingClick = null;
let suppressCorrection = false;

function isElement(value) {
  return value instanceof Element;
}

function isDragSensitive(target) {
  if (!isElement(target)) return false;

  const control = target.closest('input, textarea, select, [contenteditable], .modal-backdrop');
  if (!control) return false;

  if (control.matches('textarea, select, [contenteditable], .modal-backdrop')) return true;
  if (!control.matches('input')) return false;

  const type = (control.getAttribute('type') || 'text').toLowerCase();
  return !['checkbox', 'radio', 'button', 'submit', 'reset', 'image'].includes(type);
}

function isUsableClickable(element) {
  if (!isElement(element) || !element.isConnected) return false;
  if (element.closest('[hidden], [inert]')) return false;
  if (element.getAttribute('aria-disabled') === 'true') return false;
  if (element.matches('input[type="hidden"], input[type="range"]')) return false;
  if (element.matches(':disabled')) return false;
  if (element.matches('label') && element.control?.disabled) return false;

  const rect = element.getBoundingClientRect();
  if (rect.width <= 0 || rect.height <= 0) return false;

  return true;
}

function findClickable(target) {
  if (!isElement(target)) return null;

  const candidate = target.closest(CLICKABLE_SELECTOR);
  if (!candidate) return null;

  return isUsableClickable(candidate) ? candidate : null;
}

function distanceToRect(x, y, rect) {
  const dx = x < rect.left ? rect.left - x : x > rect.right ? x - rect.right : 0;
  const dy = y < rect.top ? rect.top - y : y > rect.bottom ? y - rect.bottom : 0;
  return Math.hypot(dx, dy);
}

function isBackdrop(target) {
  return isElement(target) && target.matches('.modal-backdrop');
}

function findNearestClickable(x, y, radius) {
  let best = null;
  let bestDistance = radius + 0.001;
  let bestArea = Number.POSITIVE_INFINITY;

  for (const element of document.querySelectorAll(CLICKABLE_SELECTOR)) {
    if (!isUsableClickable(element)) continue;

    const rect = element.getBoundingClientRect();
    const distance = distanceToRect(x, y, rect);
    if (distance > radius) continue;

    const area = rect.width * rect.height;
    if (distance < bestDistance - 0.001 || (Math.abs(distance - bestDistance) <= 0.001 && area < bestArea)) {
      best = element;
      bestDistance = distance;
      bestArea = area;
    }
  }

  return best;
}

function resolveDesiredTarget(pending, clickEvent) {
  if (pending.downClickable && isUsableClickable(pending.downClickable)) return pending.downClickable;

  if (isBackdrop(pending.downTarget) || (clickEvent && isBackdrop(clickEvent.target))) return null;

  return findNearestClickable(pending.upX, pending.upY, SNAP_RADIUS);
}

function activateElement(element, event) {
  suppressCorrection = true;
  try {
    if (element.matches('input, textarea, [contenteditable]') && !element.matches('input[type="checkbox"], input[type="radio"], input[type="button"], input[type="submit"], input[type="reset"], input[type="image"]')) {
      element.focus({ preventScroll: true });
    }

    if (element instanceof HTMLSelectElement) {
      element.focus({ preventScroll: true });
      if (typeof element.showPicker === 'function') {
        try {
          element.showPicker();
          return;
        } catch {
          // Fall back to a click dispatch below.
        }
      }
    }

    if (typeof element.click === 'function') {
      element.click();
    } else {
      element.dispatchEvent(
        new MouseEvent('click', {
          bubbles: true,
          cancelable: true,
          composed: true,
          view: window,
          detail: 1,
          button: 0,
          buttons: 0,
          clientX: event?.clientX ?? 0,
          clientY: event?.clientY ?? 0,
          ctrlKey: Boolean(event?.ctrlKey),
          shiftKey: Boolean(event?.shiftKey),
          altKey: Boolean(event?.altKey),
          metaKey: Boolean(event?.metaKey)
        })
      );
    }
  } finally {
    suppressCorrection = false;
  }
}

function handleClickCapture(event) {
  if (suppressCorrection || event.button !== 0) return;

  const pending = pendingClick;
  if (!pending) return;

  pendingClick = null;
  clearTimeout(pending.timer);

  if (pending.excluded) return;

  const desired = resolveDesiredTarget(pending, event);
  if (!desired) return;

  if (desired === event.target || desired.contains(event.target)) return;

  event.preventDefault();
  event.stopImmediatePropagation();
  activateElement(desired, event);
}

function handlePointerDown(event) {
  if (event.button !== 0 || !event.isPrimary) return;

  if (pendingClick) clearTimeout(pendingClick.timer);
  pendingClick = null;

  const downTarget = event.target;
  pointerGesture = {
    pointerId: event.pointerId,
    startX: event.clientX,
    startY: event.clientY,
    downTarget,
    downClickable: findClickable(downTarget),
    excluded: isDragSensitive(downTarget),
    maxDistance: 0
  };
}

function handlePointerMove(event) {
  const gesture = pointerGesture;
  if (!gesture || gesture.pointerId !== event.pointerId) return;

  gesture.maxDistance = Math.max(gesture.maxDistance, Math.hypot(event.clientX - gesture.startX, event.clientY - gesture.startY));
}

function handlePointerUp(event) {
  if (event.button !== 0) return;

  const gesture = pointerGesture;
  if (!gesture || gesture.pointerId !== event.pointerId) return;
  pointerGesture = null;

  const distance = Math.max(gesture.maxDistance, Math.hypot(event.clientX - gesture.startX, event.clientY - gesture.startY));
  if (gesture.excluded || distance > MAX_DRAG_DISTANCE) return;

  const pending = {
    ...gesture,
    upX: event.clientX,
    upY: event.clientY,
    timer: 0
  };
  pendingClick = pending;
  pending.timer = setTimeout(() => {
    if (pendingClick !== pending) return;
    pendingClick = null;
    if (pending.excluded) return;

    const desired = resolveDesiredTarget(pending, null);
    if (desired) activateElement(desired, null);
  }, 0);
}

function handlePointerCancel(event) {
  if (pointerGesture?.pointerId === event.pointerId) pointerGesture = null;
}

function clearPending() {
  pointerGesture = null;
  if (pendingClick) {
    clearTimeout(pendingClick.timer);
    pendingClick = null;
  }
}

export function initClickTolerance() {
  window.addEventListener('pointerdown', handlePointerDown, true);
  window.addEventListener('pointermove', handlePointerMove, { capture: true, passive: true });
  window.addEventListener('pointerup', handlePointerUp, true);
  window.addEventListener('pointercancel', handlePointerCancel, true);
  window.addEventListener('click', handleClickCapture, true);
  window.addEventListener('blur', clearPending);
}
