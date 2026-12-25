import { api } from '../api.js';
import { state, findSessionForProfile, saveUiState } from '../state.js';
import { createIcon, refreshIcons, setMessage } from '../ui/dom.js';
import { createInitials } from '../ui/format.js';
import { getCachedPortraitUrl, loadPortraitUrl } from '../ui/portrait-cache.js';

const panel = document.getElementById('console-panel');
const actionsContainer = document.getElementById('actions');
const tabButtons = Array.from(document.querySelectorAll('[data-console-tab]'));
const consoleHeader = panel?.querySelector('.console-header');
const panes = {
  status: document.getElementById('console-status'),
  logs: document.getElementById('console-logs'),
  report: document.getElementById('console-statistics'),
  python: document.getElementById('console-python')
};
const statusContent = document.getElementById('console-status-content');
const pythonEditor = document.getElementById('python-editor');
const pythonHighlight = document.getElementById('python-highlight-code');
const pythonRunButton = document.getElementById('python-run');
const pythonOutput = document.getElementById('python-output');
const pythonTarget = document.getElementById('python-target');
const pythonFunctionsCount = document.getElementById('python-functions-count');
const pythonFunctionsSearch = document.getElementById('python-functions-search');
const pythonFunctionsList = document.getElementById('python-functions-list');
const PYTHON_STORAGE_KEY = 'oasisbot.manager.pythonConsoleCode';
const DEFAULT_PYTHON = `import OasisBot\n\ncharacter = oasisbot.get_character()\nprint("Character:", character.get("name", "unknown"))\n`;

let callbacks = {};
let pythonRunning = false;
let pythonFunctions = [];
let pythonFunctionsLoaded = false;
let pythonFunctionsLoading = null;
let pythonCode = DEFAULT_PYTHON;
try {
  const saved = localStorage.getItem(PYTHON_STORAGE_KEY);
  if (typeof saved === 'string' && saved.trim()) pythonCode = saved;
} catch {
  // Ignore storage errors.
}

function escapeHtml(value) {
  return String(value ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function highlightPython(source) {
  const text = String(source ?? '');
  const pattern =
    /("""[\s\S]*?"""|'''[\s\S]*?'''|#[^\n]*|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'|\b(?:False|None|True|and|as|assert|async|await|break|class|continue|def|del|elif|else|except|finally|for|from|global|if|import|in|is|lambda|nonlocal|not|or|pass|raise|return|try|while|with|yield|match|case)\b|\b(?:print|len|range|str|int|float|bool|list|dict|set|tuple|open|isinstance|enumerate|zip|map|filter|sum|min|max|abs|sorted|any|all|Exception)\b|\b\d+(?:\.\d+)?\b|@\w+(?:\.\w+)*)/g;
  let result = '';
  let lastIndex = 0;
  let match;
  while ((match = pattern.exec(text)) !== null) {
    result += escapeHtml(text.slice(lastIndex, match.index));
    const token = match[0];
    let className = 'py-operator';
    if (token.startsWith('#')) className = 'py-comment';
    else if (token.startsWith('"') || token.startsWith("'")) className = 'py-string';
    else if (/^\d/.test(token)) className = 'py-number';
    else if (token.startsWith('@')) className = 'py-decorator';
    else if (/^(False|None|True)$/.test(token)) className = 'py-constant';
    else if (/^(print|len|range|str|int|float|bool|list|dict|set|tuple|open|isinstance|enumerate|zip|map|filter|sum|min|max|abs|sorted|any|all|Exception)$/.test(token)) className = 'py-builtin';
    else className = 'py-keyword';
    result += `<span class="${className}">${escapeHtml(token)}</span>`;
    lastIndex = pattern.lastIndex;
  }
  result += escapeHtml(text.slice(lastIndex));
  return result;
}

function getSelectedProfiles() {
  const active = state.selectedProfile;
  if (!active) return [];
  const profiles = [active, ...(state.selectedProfiles || [])].filter(Boolean);
  return [...new Map(profiles.map((profile) => [profile.toLowerCase(), profile])).values()];
}

function getPythonTargets() {
  return getSelectedProfiles().map((profile) => ({
    profile,
    session: findSessionForProfile(profile)
  }));
}

function formatNumber(value) {
  const number = Number(value);
  if (!Number.isFinite(number)) return '0';
  return Math.round(number).toLocaleString();
}

function formatPercent(value, max) {
  const current = Number(value) || 0;
  const total = Number(max) || 0;
  if (total <= 0) return 0;
  return Math.max(0, Math.min(100, (current / total) * 100));
}

function formatPosition(value) {
  const number = Number(value);
  if (!Number.isFinite(number)) return '0';
  return number.toFixed(1);
}

function createStatusElement(tag, className, text) {
  const element = document.createElement(tag);
  if (className) element.className = className;
  if (text !== undefined) element.textContent = text;
  return element;
}

function createStatusMetric(label, value, iconName = '') {
  const metric = createStatusElement('div', 'status-metric');
  const top = createStatusElement('div', 'status-metric-label');
  if (iconName) top.append(createIcon(iconName));
  top.append(createStatusElement('span', '', label));
  metric.append(top, createStatusElement('strong', 'status-metric-value', value));
  return metric;
}

function createStatusBar(label, className, current, maximum, suffix = '') {
  const percent = formatPercent(current, maximum);
  const wrapper = createStatusElement('div', `status-bar-row ${className}`);
  const header = createStatusElement('div', 'status-bar-head');
  header.append(
    createStatusElement('span', 'status-bar-label', label),
    createStatusElement('span', 'status-bar-value', `${formatNumber(current)} / ${formatNumber(maximum)}${suffix ? ` · ${formatNumber(suffix)}` : ''} (${percent.toFixed(0)}%)`)
  );
  const track = createStatusElement('div', 'status-bar-track');
  const fill = createStatusElement('div', 'status-bar-fill');
  fill.style.width = `${percent}%`;
  track.append(fill);
  wrapper.append(header, track);
  return wrapper;
}

function renderConsoleStatus() {
  if (!statusContent) return;
  statusContent.replaceChildren();
  const profile = state.selectedProfile;
  if (!profile) {
    statusContent.append(createStatusElement('p', 'status-empty muted', 'Select a profile to view character status.'));
    return;
  }
  const ps = state.profileState && (state.profileState.profile || '').toLowerCase() === profile.toLowerCase() ? state.profileState : null;
  if (!ps) {
    statusContent.append(createStatusElement('p', 'status-empty muted', `Loading status for ${profile}...`));
    return;
  }
  if (!ps.sessionRunning || !ps.playerConnected) {
    const message = !ps.sessionRunning ? `Start a worker for ${profile} to view character status.` : ps.error || 'The worker is not connected to a character.';
    statusContent.append(createStatusElement('p', 'status-empty muted', message));
    return;
  }

  const character = createStatusElement('div', 'status-character');
  const avatar = createStatusElement('div', 'status-avatar');
  const initials = createInitials(ps.character || profile);
  if (ps.characterPortrait) {
    const cachedPortrait = getCachedPortraitUrl(profile, ps.characterPortrait);
    if (cachedPortrait) {
      const image = document.createElement('img');
      image.alt = ps.character || 'Character';
      image.loading = 'lazy';
      image.src = cachedPortrait;
      image.addEventListener('error', () => {
        if (!image.parentNode) return;
        image.replaceWith(createStatusElement('span', 'status-avatar-fallback', initials));
      });
      avatar.append(image);
    } else {
      avatar.append(createStatusElement('span', 'status-avatar-fallback', initials));
      const requestedProfile = profile;
      const requestedPortrait = ps.characterPortrait;
      void loadPortraitUrl(profile, ps.characterPortrait)
        .then((url) => {
          if (!avatar.isConnected || state.selectedProfile !== requestedProfile) return;
          if (state.profileState?.characterPortrait !== requestedPortrait) return;
          avatar.replaceChildren();
          const image = document.createElement('img');
          image.alt = ps.character || 'Character';
          image.src = url;
          avatar.append(image);
        })
        .catch(() => {});
    }
  } else {
    avatar.append(createStatusElement('span', 'status-avatar-fallback', initials));
  }

  const identity = createStatusElement('div', 'status-identity');
  const nameRow = createStatusElement('div', 'status-name-row');
  nameRow.append(createStatusElement('strong', 'status-name', ps.character || profile), createStatusElement('span', 'status-level', `Lv.${ps.characterLevel || 0}`));
  const subtitleParts = [ps.characterRace, ps.serverName, profile].filter(Boolean);
  identity.append(nameRow, createStatusElement('span', 'status-subtitle muted', subtitleParts.join(' · ')));
  const badges = createStatusElement('div', 'status-badges');
  badges.append(createStatusElement('span', 'status-badge online', ps.botRunning ? 'Bot running' : 'Bot stopped'));
  if (ps.clientless) badges.append(createStatusElement('span', 'status-badge', 'Clientless'));
  else if (ps.clientRunning) badges.append(createStatusElement('span', 'status-badge', ps.clientVisible ? 'Client visible' : 'Client hidden'));
  identity.append(badges);
  character.append(avatar, identity);
  statusContent.append(character);

  const bars = createStatusElement('div', 'status-bars');
  bars.append(createStatusBar('HP', 'hp', ps.health, ps.maximumHealth), createStatusBar('MP', 'mp', ps.mana, ps.maximumMana), createStatusBar('EXP', 'exp', ps.experience, ps.maximumExperience));
  statusContent.append(bars);

  const metrics = createStatusElement('div', 'status-metrics');
  metrics.append(
    createStatusMetric('SP', formatNumber(ps.skillPoints), 'sparkles'),
    createStatusMetric('Skill XP', formatNumber(ps.skillExperience), 'book-open'),
    createStatusMetric('Stat points', formatNumber(ps.statPoints), 'plus-circle'),
    createStatusMetric('Berserk', `${formatNumber(ps.berzerkPoints)} / 5`, 'flame'),
    createStatusMetric('Gold', formatNumber(ps.gold), 'coins'),
    createStatusMetric('STR / INT', `${formatNumber(ps.strength)} / ${formatNumber(ps.intelligence)}`, 'dumbbell'),
    createStatusMetric('Position', `${formatPosition(ps.x)}, ${formatPosition(ps.y)} · R${ps.region || '-'}`, 'map-pin'),
    createStatusMetric('Character UID', formatNumber(ps.characterUniqueId), 'fingerprint')
  );
  statusContent.append(metrics);
  refreshIcons();
}

function syncPythonHighlight() {
  if (!pythonEditor || !pythonHighlight) return;
  pythonHighlight.innerHTML = `${highlightPython(pythonEditor.value)}\n`;
  pythonHighlight.parentElement.scrollTop = pythonEditor.scrollTop;
  pythonHighlight.parentElement.scrollLeft = pythonEditor.scrollLeft;
  if (pythonTarget) {
    const targets = getPythonTargets();
    const running = targets.filter((target) => target.session);
    if (!targets.length) {
      pythonTarget.textContent = 'No profile selected';
    } else if (targets.length === 1) {
      const target = targets[0];
      pythonTarget.textContent = target.session ? `${target.profile} · session ${target.session.id.slice(0, 8)}` : `${target.profile} · no running worker`;
    } else {
      pythonTarget.textContent = `${running.length} / ${targets.length} selected profile${targets.length === 1 ? '' : 's'} running`;
    }
  }
}

function updatePythonControls() {
  if (pythonRunButton) pythonRunButton.disabled = pythonRunning;
  syncPythonHighlight();
}

function insertPythonFunction(name) {
  if (!pythonEditor || !name) return;
  const text = `oasisbot.${name}()`;
  const start = pythonEditor.selectionStart ?? pythonEditor.value.length;
  const end = pythonEditor.selectionEnd ?? start;
  pythonEditor.value = `${pythonEditor.value.slice(0, start)}${text}${pythonEditor.value.slice(end)}`;
  const cursor = start + text.length - 1;
  pythonEditor.selectionStart = pythonEditor.selectionEnd = cursor;
  pythonEditor.focus();
  pythonEditor.dispatchEvent(new Event('input'));
}

function renderPythonFunctions() {
  if (!pythonFunctionsList) return;
  const query = (pythonFunctionsSearch?.value || '').trim().toLowerCase();
  const filtered = pythonFunctions.filter((fn) => {
    if (!query) return true;
    return (
      String(fn.name || '')
        .toLowerCase()
        .includes(query) ||
      String(fn.group || '')
        .toLowerCase()
        .includes(query) ||
      String(fn.signature || '')
        .toLowerCase()
        .includes(query)
    );
  });
  if (pythonFunctionsCount) {
    pythonFunctionsCount.textContent = query ? `${filtered.length} / ${pythonFunctions.length}` : String(pythonFunctions.length);
  }
  pythonFunctionsList.replaceChildren();
  if (!pythonFunctionsLoaded) {
    pythonFunctionsList.append(createStatusElement('p', 'python-functions-empty muted', 'Loading functions...'));
    return;
  }
  if (!filtered.length) {
    pythonFunctionsList.append(createStatusElement('p', 'python-functions-empty muted', pythonFunctions.length ? 'No matching functions.' : 'No functions found.'));
    return;
  }
  const groups = new Map();
  for (const fn of filtered) {
    const group = fn.group || 'General';
    if (!groups.has(group)) groups.set(group, []);
    groups.get(group).push(fn);
  }
  for (const [group, functions] of groups) {
    const section = createStatusElement('div', 'python-functions-group');
    section.append(createStatusElement('div', 'python-functions-group-title', group));
    for (const fn of functions) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'python-function-item';
      button.title = fn.signature || fn.name;
      const name = createStatusElement('code', '', fn.name);
      button.append(name);
      button.addEventListener('click', () => insertPythonFunction(fn.name));
      section.append(button);
    }
    pythonFunctionsList.append(section);
  }
}

function loadPythonFunctions() {
  if (pythonFunctionsLoaded) {
    renderPythonFunctions();
    return Promise.resolve();
  }
  if (pythonFunctionsLoading) return pythonFunctionsLoading;
  pythonFunctionsLoading = api('/v1/python/functions')
    .then((data) => {
      pythonFunctions = Array.isArray(data?.functions) ? data.functions : [];
      pythonFunctionsLoaded = true;
      renderPythonFunctions();
    })
    .catch((error) => {
      pythonFunctionsLoaded = true;
      if (pythonFunctionsList) {
        pythonFunctionsList.replaceChildren(createStatusElement('p', 'python-functions-empty muted', error.message || 'Could not load functions.'));
      }
    })
    .finally(() => {
      pythonFunctionsLoading = null;
    });
  renderPythonFunctions();
  return pythonFunctionsLoading;
}

async function runPython() {
  if (pythonRunning || !pythonEditor) return;
  const targets = getPythonTargets();
  if (!targets.length) {
    setMessage('Select a profile before running Python.');
    return;
  }
  const running = targets.filter((target) => target.session);
  const skipped = targets.filter((target) => !target.session);
  if (!running.length) {
    setMessage('Start a worker for the selected profile(s) before running Python.');
    return;
  }
  const source = pythonEditor.value;
  if (!source.trim()) {
    setMessage('Python source cannot be empty.');
    return;
  }
  pythonRunning = true;
  updatePythonControls();
  if (pythonOutput) pythonOutput.textContent = 'Running...';
  try {
    const response = await api('/v1/scripts/execute', {
      method: 'POST',
      body: JSON.stringify({ target: running.map((target) => target.session.id).join(','), source })
    });
    const results = Array.isArray(response?.results) ? response.results : [];
    const profilesBySession = new Map(running.map((target) => [target.session.id, target.profile]));
    const lines = [];
    for (const result of results) {
      const profile = profilesBySession.get(result.sessionId) || result.sessionId?.slice(0, 8) || 'session';
      const prefix = running.length > 1 ? `[${profile}] ` : '';
      if (result.output) lines.push(`${prefix}${String(result.output).trimEnd()}`);
      if (result.error) lines.push(`${prefix}ERROR: ${result.error}`);
      if (!result.output && !result.error) lines.push(`${prefix}${result.success ? 'OK' : 'Failed'}`);
    }
    if (skipped.length) {
      lines.push(`Skipped (no running worker): ${skipped.map((target) => target.profile).join(', ')}`);
    }
    if (pythonOutput) pythonOutput.textContent = lines.join('\n') || (response?.success ? 'OK' : 'Execution failed.');
  } catch (error) {
    if (pythonOutput) pythonOutput.textContent = `ERROR: ${error.message}`;
    setMessage(error.message);
  } finally {
    pythonRunning = false;
    updatePythonControls();
  }
}

function renderConsoleVisibility() {
  if (!panel) return;
  panel.hidden = !state.consoleOpen;
  const activeTab = panes[state.consoleTab] ? state.consoleTab : 'logs';
  state.consoleTab = activeTab;
  for (const [name, pane] of Object.entries(panes)) {
    if (pane) pane.hidden = name !== activeTab;
  }
  for (const button of tabButtons) {
    const active = button.dataset.consoleTab === activeTab;
    button.classList.toggle('active', active);
    if (active) button.setAttribute('aria-selected', 'true');
    else button.setAttribute('aria-selected', 'false');
  }
  for (const button of document.querySelectorAll('[data-console-toggle]')) {
    button.classList.toggle('active', state.consoleOpen);
  }
  if (activeTab === 'status') renderConsoleStatus();
  if (activeTab === 'python') {
    syncPythonHighlight();
    if (state.consoleOpen) void loadPythonFunctions();
  }
}

function notifyTabActivated(tab) {
  if (!state.selectedProfile || !state.consoleOpen) return;
  if (tab === 'status') callbacks.onStatusActivated?.();
  else if (tab === 'logs') callbacks.onLogsActivated?.();
  else if (tab === 'report') callbacks.onReportActivated?.();
  else if (tab === 'python') {
    void loadPythonFunctions();
    callbacks.onPythonActivated?.();
  }
}

export function switchConsoleTab(tab, { persist = true, notify = true } = {}) {
  if (!panes[tab]) return;
  state.consoleTab = tab;
  if (persist) saveUiState();
  renderConsoleVisibility();
  if (notify) notifyTabActivated(tab);
}

export function toggleConsole(open = !state.consoleOpen) {
  state.consoleOpen = Boolean(open);
  saveUiState();
  renderConsoleVisibility();
  if (state.consoleOpen) notifyTabActivated(state.consoleTab);
}

function findScrollableTarget(node) {
  let element = node instanceof Element ? node : null;
  while (element && element !== actionsContainer.parentElement) {
    if (element.scrollHeight > element.clientHeight + 1 || element.scrollWidth > element.clientWidth + 1) {
      const style = window.getComputedStyle(element);
      const vertical = /(auto|scroll|overlay)/.test(style.overflowY);
      const horizontal = /(auto|scroll|overlay)/.test(style.overflowX);
      if (vertical || horizontal) return { element, vertical, horizontal };
    }
    if (element === actionsContainer) break;
    element = element.parentElement;
  }
  return null;
}

function handleActionsWheel(event) {
  const target = findScrollableTarget(event.target);
  event.stopPropagation();
  if (!target) {
    event.preventDefault();
    return;
  }
  const dy = event.deltaY;
  const dx = event.deltaX;
  const canScrollY = target.vertical && ((dy < 0 && target.element.scrollTop > 0) || (dy > 0 && target.element.scrollTop + target.element.clientHeight < target.element.scrollHeight - 1));
  const canScrollX = target.horizontal && ((dx < 0 && target.element.scrollLeft > 0) || (dx > 0 && target.element.scrollLeft + target.element.clientWidth < target.element.scrollWidth - 1));
  if (!canScrollY && !canScrollX) event.preventDefault();
}

export function initConsole(nextCallbacks = {}) {
  callbacks = nextCallbacks || {};
  if (!panel) return;
  if (consoleHeader) consoleHeader.title = 'Click empty header space or the active tab to collapse';

  actionsContainer?.addEventListener('wheel', handleActionsWheel, { passive: false });
  tabButtons.forEach((button) => {
    button.addEventListener('click', (event) => {
      event.stopPropagation();
      const tab = button.dataset.consoleTab;
      if (state.consoleOpen && state.consoleTab === tab) {
        toggleConsole(false);
        return;
      }
      switchConsoleTab(tab);
    });
  });
  consoleHeader?.addEventListener('click', (event) => {
    if (event.target.closest('button')) return;
    event.preventDefault();
    event.stopPropagation();
    toggleConsole(false);
  });
  let pendingHeaderCollapse = false;
  consoleHeader?.addEventListener('pointerdown', (event) => {
    if (event.button !== 0 || event.target.closest('button')) {
      pendingHeaderCollapse = false;
      return;
    }
    pendingHeaderCollapse = true;
  });
  consoleHeader?.addEventListener('pointerup', (event) => {
    if (!pendingHeaderCollapse) return;
    pendingHeaderCollapse = false;
    if (event.target.closest('button')) return;
    setTimeout(() => {
      if (state.consoleOpen) toggleConsole(false);
    }, 0);
  });
  consoleHeader?.addEventListener('pointercancel', () => {
    pendingHeaderCollapse = false;
  });
  consoleHeader?.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' || event.key === ' ') {
      if (event.target.closest('button')) return;
      event.preventDefault();
      toggleConsole(false);
    }
  });
  actionsContainer?.addEventListener('click', (event) => {
    const button = event.target.closest('[data-console-toggle]');
    if (!button) return;
    event.preventDefault();
    event.stopPropagation();
    toggleConsole();
  });

  pythonFunctionsSearch?.addEventListener('input', renderPythonFunctions);
  if (pythonEditor) {
    pythonEditor.value = pythonCode;
    pythonEditor.addEventListener('input', () => {
      pythonCode = pythonEditor.value;
      try {
        localStorage.setItem(PYTHON_STORAGE_KEY, pythonCode);
      } catch {
        // Ignore storage errors.
      }
      syncPythonHighlight();
    });
    pythonEditor.addEventListener('scroll', syncPythonHighlight);
    pythonEditor.addEventListener('keydown', (event) => {
      if (event.key === 'Tab') {
        event.preventDefault();
        const start = pythonEditor.selectionStart;
        const end = pythonEditor.selectionEnd;
        pythonEditor.value = `${pythonEditor.value.slice(0, start)}    ${pythonEditor.value.slice(end)}`;
        pythonEditor.selectionStart = pythonEditor.selectionEnd = start + 4;
        pythonEditor.dispatchEvent(new Event('input'));
      } else if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') {
        event.preventDefault();
        void runPython();
      }
    });
    pythonEditor.addEventListener('keyup', syncPythonHighlight);
    pythonEditor.addEventListener('click', syncPythonHighlight);
  }
  pythonRunButton?.addEventListener('click', () => void runPython());

  window.addEventListener('python-console-refresh', updatePythonControls);
  window.addEventListener('profile-state-changed', renderConsoleStatus);
  renderConsoleVisibility();
  updatePythonControls();
}
