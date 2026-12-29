const MAX_DRAG_DISTANCE = 16;
const CLICK_CORRECTION_WINDOW_MS = 700;
const DRAG_SUPPRESS_WINDOW_MS = 500;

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
let suppressNextClick = false;
let suppressTimer = null;
let activeTouchPointers = new Set();
let multiTouchGesture = false;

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

function resolveDesiredTarget(pending) {
  // Only honour the control that was actually pressed. Searching for nearby
  // controls caused taps on the main area next to the collapsed sidebar to
  // activate profile buttons instead.
  if (pending.downClickable && isUsableClickable(pending.downClickable)) {
    return pending.downClickable;
  }
  return null;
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

function armSuppressNextClick() {
  suppressNextClick = true;
  clearTimeout(suppressTimer);
  suppressTimer = setTimeout(() => {
    suppressNextClick = false;
    suppressTimer = null;
  }, DRAG_SUPPRESS_WINDOW_MS);
}

function clearPending() {
  pointerGesture = null;
  if (pendingClick) {
    clearTimeout(pendingClick.timer);
    pendingClick = null;
  }
}

function clearPendingClickOnly() {
  if (pendingClick) {
    clearTimeout(pendingClick.timer);
    pendingClick = null;
  }
}

function handleClickCapture(event) {
  if (event.button !== 0) return;

  if (suppressNextClick && event.detail !== 0) {
    suppressNextClick = false;
    clearTimeout(suppressTimer);
    suppressTimer = null;
    clearPendingClickOnly();
    event.preventDefault();
    event.stopImmediatePropagation();
    return;
  }

  if (suppressCorrection) return;

  const pending = pendingClick;
  if (!pending) return;

  pendingClick = null;
  clearTimeout(pending.timer);

  if (pending.excluded) return;

  const desired = resolveDesiredTarget(pending);
  if (!desired) return;

  if (desired === event.target || desired.contains(event.target)) return;

  event.preventDefault();
  event.stopImmediatePropagation();
  activateElement(desired, event);
}

function handlePointerDown(event) {
  if (event.pointerType === 'touch') {
    activeTouchPointers.add(event.pointerId);
    if (activeTouchPointers.size > 1) {
      multiTouchGesture = true;
      clearPending();
      return;
    }
  }

  if (multiTouchGesture) return;
  if (event.button !== 0 || !event.isPrimary) return;

  // A fresh touch/click cancels any stale drag-click suppression.
  suppressNextClick = false;
  clearTimeout(suppressTimer);
  suppressTimer = null;

  clearPendingClickOnly();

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
  if (event.pointerType === 'touch') {
    activeTouchPointers.delete(event.pointerId);
    if (multiTouchGesture) {
      if (activeTouchPointers.size === 0) multiTouchGesture = false;
      clearPending();
      return;
    }
  }

  if (event.button !== 0) return;

  const gesture = pointerGesture;
  if (!gesture || gesture.pointerId !== event.pointerId) return;
  pointerGesture = null;

  const distance = Math.max(gesture.maxDistance, Math.hypot(event.clientX - gesture.startX, event.clientY - gesture.startY));
  if (distance > MAX_DRAG_DISTANCE) {
    clearPendingClickOnly();
    armSuppressNextClick();
    return;
  }
  if (gesture.excluded) return;

  // Never activate on a timer: on touch devices the browser's compatibility
  // click can arrive after a 0ms timer, which would toggle controls twice.
  // Keep the gesture pending only so the real click can be re-targeted.
  const pending = {
    ...gesture,
    upX: event.clientX,
    upY: event.clientY,
    timer: 0
  };
  pendingClick = pending;
  pending.timer = setTimeout(() => {
    if (pendingClick === pending) pendingClick = null;
  }, CLICK_CORRECTION_WINDOW_MS);
}

function handlePointerCancel(event) {
  if (event.pointerType === 'touch') {
    activeTouchPointers.delete(event.pointerId);
    if (activeTouchPointers.size === 0) multiTouchGesture = false;
  }
  if (pointerGesture?.pointerId === event.pointerId) pointerGesture = null;
}

export function initClickTolerance() {
  window.addEventListener('pointerdown', handlePointerDown, true);
  window.addEventListener('pointermove', handlePointerMove, { capture: true, passive: true });
  window.addEventListener('pointerup', handlePointerUp, true);
  window.addEventListener('pointercancel', handlePointerCancel, true);
  window.addEventListener('click', handleClickCapture, true);
  window.addEventListener('blur', clearPending);
}
