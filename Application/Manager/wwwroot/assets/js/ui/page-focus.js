export function isPageFocused() {
  return document.visibilityState === 'visible' && !document.hidden && document.hasFocus();
}
