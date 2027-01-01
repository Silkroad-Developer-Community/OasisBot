import { api } from '../api.js';

let enabled = false;
let accountIds = [];
let aliasMap = new Map();
let pattern = null;
let observer = null;
let styleElement = null;

function escapeRegExp(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function buildMatcher(ids) {
  accountIds = [...new Set((ids || []).map((item) => String(item || '').trim()).filter((item) => item.length >= 3))];
  accountIds.sort((a, b) => b.length - a.length || a.localeCompare(b));
  aliasMap = new Map(accountIds.map((id, index) => [id.toLowerCase(), `Account ${index + 1}`]));
  pattern = accountIds.length ? new RegExp(accountIds.map(escapeRegExp).join('|'), 'gi') : null;
}

export function maskText(value) {
  if (!enabled || !pattern || typeof value !== 'string') return value;
  return value.replace(pattern, (match) => aliasMap.get(match.toLowerCase()) || 'Account');
}

function maskTextNode(node) {
  if (!node || node.nodeType !== Node.TEXT_NODE) return;
  const original = node.nodeValue;
  if (!original) return;
  const masked = maskText(original);
  if (masked !== original) node.nodeValue = masked;
}

function maskAttributes(element) {
  if (!element || element.nodeType !== Node.ELEMENT_NODE) return;
  for (const name of ['title', 'aria-label', 'placeholder']) {
    if (!element.hasAttribute(name)) continue;
    const value = element.getAttribute(name);
    const masked = maskText(value);
    if (masked !== value) element.setAttribute(name, masked);
  }
}

function maskTree(root) {
  if (!enabled || !root) return;
  if (root.nodeType === Node.TEXT_NODE) {
    maskTextNode(root);
    return;
  }
  if (root.nodeType !== Node.ELEMENT_NODE) return;
  const tag = root.tagName;
  if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'TEXTAREA') return;
  maskAttributes(root);
  for (const element of root.querySelectorAll('*')) {
    const childTag = element.tagName;
    if (childTag === 'SCRIPT' || childTag === 'STYLE' || childTag === 'TEXTAREA') continue;
    maskAttributes(element);
  }
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, {
    acceptNode(node) {
      const parent = node.parentElement;
      if (!parent) return NodeFilter.FILTER_REJECT;
      const parentTag = parent.tagName;
      if (parentTag === 'SCRIPT' || parentTag === 'STYLE' || parentTag === 'TEXTAREA') return NodeFilter.FILTER_REJECT;
      return NodeFilter.FILTER_ACCEPT;
    }
  });
  let node;
  while ((node = walker.nextNode())) maskTextNode(node);
}

function ensureStyleElement() {
  if (styleElement) return;
  styleElement = document.createElement('style');
  styleElement.id = 'streamer-mode-style';
  styleElement.textContent = '.streamer-mode input[name="username"], .streamer-mode input[autocomplete="username"] { -webkit-text-security: disc; }';
  document.head.append(styleElement);
}

function ensureObserver() {
  if (observer || !document.body) return;
  observer = new MutationObserver((mutations) => {
    if (!enabled) return;
    for (const mutation of mutations) {
      if (mutation.type === 'characterData') {
        maskTextNode(mutation.target);
        continue;
      }
      if (mutation.type === 'attributes') {
        maskAttributes(mutation.target);
        continue;
      }
      for (const node of mutation.addedNodes) maskTree(node);
    }
  });
  observer.observe(document.body, {
    subtree: true,
    childList: true,
    characterData: true,
    attributes: true,
    attributeFilter: ['title', 'aria-label', 'placeholder']
  });
}

function applyPayload(payload) {
  enabled = Boolean(payload?.enabled);
  buildMatcher(payload?.accountIds || []);
  document.documentElement.classList.toggle('streamer-mode', enabled);
  document.body?.classList.toggle('streamer-mode', enabled);
  if (!enabled) return;
  ensureStyleElement();
  ensureObserver();
  if (document.body) maskTree(document.body);
}

export function getStreamerModeEnabled() {
  return enabled;
}

export async function initStreamerMode() {
  try {
    const payload = await api('/v1/settings/streamer-mode');
    applyPayload(payload);
  } catch {
    applyPayload({ enabled: false, accountIds: [] });
  }
}

export async function saveStreamerMode(enabledValue) {
  const payload = await api('/v1/settings/streamer-mode', {
    method: 'PUT',
    body: JSON.stringify({ enabled: Boolean(enabledValue) })
  });
  applyPayload(payload);
  return payload;
}
