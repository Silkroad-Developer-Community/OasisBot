import { api } from '../api.js';
import { state } from '../state.js';
import { setMessage } from '../ui/dom.js';

const modal = document.getElementById('client-options-modal');
const title = document.getElementById('client-options-title');
const subtitle = document.getElementById('client-options-subtitle');
const status = document.getElementById('client-options-status');
const content = document.getElementById('client-options-content');
const saveButton = document.getElementById('client-options-save');
const closeButton = document.getElementById('client-options-close');
const closeFooterButton = document.getElementById('client-options-close-footer');

let activeClient = '';
let currentOptions = [];
let saving = false;
let capturingKeyButton = null;

const keyNames = {
  0: 'None',
  8: 'Backspace',
  9: 'Tab',
  12: 'Clear',
  13: 'Enter',
  16: 'Shift',
  17: 'Ctrl',
  18: 'Alt',
  19: 'Pause',
  20: 'CapsLock',
  27: 'Esc',
  32: 'Space',
  33: 'PageUp',
  34: 'PageDown',
  35: 'End',
  36: 'Home',
  37: 'Left',
  38: 'Up',
  39: 'Right',
  40: 'Down',
  44: 'PrintScreen',
  45: 'Insert',
  46: 'Delete',
  91: 'Win',
  92: 'Win',
  93: 'Menu',
  96: 'Num0',
  97: 'Num1',
  98: 'Num2',
  99: 'Num3',
  100: 'Num4',
  101: 'Num5',
  102: 'Num6',
  103: 'Num7',
  104: 'Num8',
  105: 'Num9',
  106: 'Num*',
  107: 'Num+',
  109: 'Num-',
  110: 'Num.',
  111: 'Num/',
  144: 'NumLock',
  145: 'ScrollLock',
  186: ';',
  187: '=',
  188: ',',
  189: '-',
  190: '.',
  191: '/',
  192: '`',
  219: '[',
  220: '\\',
  221: ']',
  222: 'Quote (\'/")',
  162: 'Left Ctrl',
  163: 'Right Ctrl'
};

const codeToVirtualKey = {
  Backquote: 192,
  Minus: 189,
  Equal: 187,
  BracketLeft: 219,
  BracketRight: 221,
  Backslash: 220,
  Semicolon: 186,
  Quote: 222,
  Comma: 188,
  Period: 190,
  Slash: 191,
  IntlBackslash: 226,
  IntlRo: 193,
  IntlYen: 255,
  Escape: 27,
  Tab: 9,
  Enter: 13,
  NumpadEnter: 13,
  Space: 32,
  Backspace: 8,
  Delete: 46,
  Insert: 45,
  Home: 36,
  End: 35,
  PageUp: 33,
  PageDown: 34,
  ArrowLeft: 37,
  ArrowUp: 38,
  ArrowRight: 39,
  ArrowDown: 40,
  CapsLock: 20,
  Pause: 19,
  PrintScreen: 44,
  ScrollLock: 145,
  NumLock: 144,
  ContextMenu: 93,
  ShiftLeft: 16,
  ShiftRight: 16,
  ControlLeft: 17,
  ControlRight: 17,
  AltLeft: 18,
  AltRight: 18,
  MetaLeft: 91,
  MetaRight: 92,
  NumpadMultiply: 106,
  NumpadAdd: 107,
  NumpadSubtract: 109,
  NumpadDecimal: 110,
  NumpadDivide: 111,
  NumpadComma: 194,
  NumpadEqual: 187
};

function getVirtualKey(event) {
  const code = event.code;
  if (code) {
    if (codeToVirtualKey[code]) return codeToVirtualKey[code];
    if (/^Key[A-Z]$/.test(code)) return code.charCodeAt(3);
    if (/^Digit[0-9]$/.test(code)) return 48 + Number(code.slice(5));
    if (/^Numpad[0-9]$/.test(code)) return 96 + Number(code.slice(6));
    if (/^F([1-9]|1[0-9]|2[0-4])$/.test(code)) return 111 + Number(code.slice(1));
  }
  return event.keyCode || event.which;
}

function formatKeyName(code) {
  const value = Number(code) >>> 0;
  if (keyNames[value]) return keyNames[value];
  if (value >= 48 && value <= 57) return String.fromCharCode(value);
  if (value >= 65 && value <= 90) return String.fromCharCode(value);
  if (value >= 112 && value <= 123) return `F${value - 111}`;
  return `Key ${value}`;
}

function beginKeyCapture(button) {
  if (!button) return;
  if (capturingKeyButton && capturingKeyButton !== button) finishKeyCapture();
  capturingKeyButton = button;
  button.classList.add('capturing');
  button.textContent = 'Press a key...';
  button.focus();
}

function finishKeyCapture() {
  if (!capturingKeyButton) return;
  capturingKeyButton.classList.remove('capturing');
  capturingKeyButton.textContent = formatKeyName(capturingKeyButton.dataset.value || '0');
  capturingKeyButton = null;
}

function isCustomHookButton(button) {
  return Boolean(button?.classList.contains('client-console-key-button') || button?.classList.contains('client-bind-key-button'));
}

function clearDuplicateKeyBinding(value, exceptButton) {
  if (!value || value === '0') return;
  const selector = isCustomHookButton(exceptButton) ? '.client-console-key-button, .client-bind-key-button' : '.client-keycode-button:not(.client-console-key-button):not(.client-bind-key-button)';
  for (const button of content.querySelectorAll(selector)) {
    if (button === exceptButton || button.dataset.value !== String(value)) continue;
    button.dataset.value = '0';
    button.textContent = formatKeyName(0);
  }
}

function handleCaptureKey(event) {
  if (!capturingKeyButton) return;
  event.preventDefault();
  event.stopPropagation();
  const code = getVirtualKey(event);
  if (!code) return;
  const value = event.key === 'Escape' || code === 27 ? '0' : String(code);
  clearDuplicateKeyBinding(value, capturingKeyButton);
  capturingKeyButton.dataset.value = value;
  finishKeyCapture();
}

function closeModal() {
  finishKeyCapture();
  activeClient = '';
  currentOptions = [];
  if (modal) modal.hidden = true;
  if (status) status.textContent = '';
}

function setStatus(message) {
  if (status) status.textContent = message || '';
}

function createKeyButton(value) {
  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'client-keycode-button';
  button.dataset.value = String(value ?? '0');
  button.textContent = formatKeyName(value ?? '0');
  button.title = 'Click, then press a key to bind it';
  button.addEventListener('click', () => beginKeyCapture(button));
  return button;
}

function createRow(option) {
  const row = document.createElement('div');
  row.className = 'client-options-row';
  row.dataset.optionId = String(option.id);
  row.dataset.optionType = option.type;

  const name = document.createElement('div');
  name.className = 'client-options-name';
  name.textContent = option.name || `Option ${option.id}`;
  if (!option.name) name.textContent = `Unknown option ${option.id}`;

  const scope = document.createElement('div');
  scope.className = 'client-options-scope';
  scope.textContent = option.scope || '';

  const type = document.createElement('div');
  type.className = 'client-options-type';
  type.textContent = option.type || '';

  const inputWrap = document.createElement('div');
  inputWrap.className = 'client-options-input';

  if (option.type === 'bool') {
    const checkbox = document.createElement('input');
    checkbox.type = 'checkbox';
    checkbox.checked = option.value === '1' || option.value.toLowerCase() === 'true';
    inputWrap.append(checkbox);
  } else if (option.type === '2 bytes') {
    const values = String(option.value || '0,0')
      .split(',')
      .map((part) => Number.parseInt(part.trim(), 10) || 0);
    const first = document.createElement('input');
    first.type = 'number';
    first.min = '0';
    first.max = '255';
    first.step = '1';
    first.className = 'client-option-half';
    first.value = String(values[0] ?? 0);
    first.title = 'Current quality';
    const second = document.createElement('input');
    second.type = 'number';
    second.min = '0';
    second.max = '255';
    second.step = '1';
    second.className = 'client-option-half';
    second.value = String(values[1] ?? 0);
    second.title = 'Custom quality';
    inputWrap.append(first, second);
  } else if (option.type === 'uint (KeyCode)') {
    inputWrap.append(createKeyButton(option.value ?? '0'));
  } else {
    const input = document.createElement('input');
    input.type = 'number';
    input.min = '0';
    input.step = '1';
    if (option.type === 'byte') input.max = '255';
    input.value = String(option.value ?? '0');
    inputWrap.append(input);
  }

  row.append(name, scope, type, inputWrap);
  return row;
}

function createCustomRow(nameText, scopeText, typeText, inputElement) {
  const row = document.createElement('div');
  row.className = 'client-options-row';
  row.dataset.customOption = 'true';

  const name = document.createElement('div');
  name.className = 'client-options-name';
  name.textContent = nameText;

  const scope = document.createElement('div');
  scope.className = 'client-options-scope';
  scope.textContent = scopeText;

  const type = document.createElement('div');
  type.className = 'client-options-type';
  type.textContent = typeText;

  const inputWrap = document.createElement('div');
  inputWrap.className = 'client-options-input';
  inputWrap.append(inputElement);

  row.append(name, scope, type, inputWrap);
  return row;
}

function createGroup(titleText, rows) {
  const group = document.createElement('section');
  group.className = 'client-options-group';

  const toggle = document.createElement('button');
  toggle.type = 'button';
  toggle.className = 'client-options-toggle';
  toggle.setAttribute('aria-expanded', 'false');

  const titleSpan = document.createElement('span');
  titleSpan.textContent = titleText;
  const caret = document.createElement('span');
  caret.className = 'client-options-caret';
  caret.setAttribute('aria-hidden', 'true');
  caret.textContent = '▸';
  toggle.append(titleSpan, caret);

  const body = document.createElement('div');
  body.className = 'client-options-group-body';
  body.hidden = true;

  const list = document.createElement('div');
  list.className = 'client-options-list';
  for (const row of rows) list.append(row);
  body.append(list);

  toggle.addEventListener('click', () => {
    const open = group.classList.toggle('open');
    body.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
  });

  group.append(toggle, body);
  return group;
}

function createConsoleGroup(response) {
  const enabledCheckbox = document.createElement('input');
  enabledCheckbox.type = 'checkbox';
  enabledCheckbox.dataset.consoleOption = 'enabled';
  enabledCheckbox.checked = Boolean(response?.consoleKeyEmulation);

  const keyCode = Number(response?.consoleKeyCode);
  const keyButton = createKeyButton(Number.isFinite(keyCode) && keyCode > 0 ? keyCode : 123);
  keyButton.classList.add('client-console-key-button');
  keyButton.dataset.consoleKeyButton = 'true';

  return createGroup('Console key', [createCustomRow('Emulate ~ on another key', 'Toggle GM console', 'bool', enabledCheckbox), createCustomRow('Console key', 'Emulated key', 'uint (KeyCode)', keyButton)]);
}

function createNavMeshRow(response) {
  const enabledCheckbox = document.createElement('input');
  enabledCheckbox.type = 'checkbox';
  enabledCheckbox.dataset.navmeshOption = 'enabled';
  enabledCheckbox.checked = Boolean(response?.navMeshEnabled);

  const row = createCustomRow('Enable NavMesh generation', 'Client profile setting', 'bool', enabledCheckbox);
  row.classList.add('client-options-standalone-row');
  return row;
}

function createGameBindsGroup(response) {
  const createBindButton = (property, fallback) => {
    const raw = response?.[property];
    const numeric = Number(raw);
    const code = raw !== undefined && raw !== null && Number.isFinite(numeric) ? numeric : fallback;
    const button = createKeyButton(code);
    button.classList.add('client-bind-key-button');
    button.dataset.bindKey = property;
    return button;
  };

  return createGroup('Bot binds', [
    createCustomRow('Select character', 'In-game key bind', 'uint (KeyCode)', createBindButton('selectCharacterKeyCode', 0)),
    createCustomRow('Start bot in current area', 'In-game key bind', 'uint (KeyCode)', createBindButton('startBotCurrentAreaKeyCode', 116)),
    createCustomRow('Start bot', 'In-game key bind', 'uint (KeyCode)', createBindButton('startBotKeyCode', 117)),
    createCustomRow('Stop bot', 'In-game key bind', 'uint (KeyCode)', createBindButton('stopBotKeyCode', 118))
  ]);
}

function renderOptions(response) {
  currentOptions = response?.options || [];
  content.replaceChildren();
  const groupOrder = ['Video', 'Audio', 'Setting', 'KeyMap', 'Other'];
  const grouped = new Map();
  for (const option of currentOptions) {
    const tab = option.tab || 'Other';
    if (!grouped.has(tab)) grouped.set(tab, []);
    grouped.get(tab).push(option);
  }
  const tabs = [...groupOrder.filter((tab) => grouped.has(tab)), ...[...grouped.keys()].filter((tab) => !groupOrder.includes(tab)).sort()];

  const navMeshRow = createNavMeshRow(response);
  content.append(navMeshRow);
  content.append(createConsoleGroup(response));
  content.append(createGameBindsGroup(response));
  for (const tab of tabs) {
    const rows = grouped.get(tab).map((option) => createRow(option));
    content.append(createGroup(tab, rows));
  }
  if (!tabs.length) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.textContent = 'No options were found in SROptionSet.dat.';
    content.append(empty);
  }
}

function collectUpdates() {
  const updates = [];
  for (const row of content.querySelectorAll('.client-options-row')) {
    if (row.dataset.customOption === 'true') continue;
    const id = Number(row.dataset.optionId);
    const type = row.dataset.optionType;
    if (!Number.isFinite(id)) continue;
    if (type === 'bool') {
      const checkbox = row.querySelector('input[type="checkbox"]');
      updates.push({ id, value: checkbox?.checked ? '1' : '0' });
    } else if (type === '2 bytes') {
      const inputs = row.querySelectorAll('input[type="number"]');
      updates.push({
        id,
        value: `${inputs[0]?.value ?? 0},${inputs[1]?.value ?? 0}`
      });
    } else if (type === 'uint (KeyCode)') {
      const button = row.querySelector('.client-keycode-button');
      updates.push({ id, value: button?.dataset.value ?? '0' });
    } else {
      const input = row.querySelector('input');
      updates.push({ id, value: input?.value ?? '' });
    }
  }
  return updates;
}

function collectConsoleOptions() {
  const checkbox = content.querySelector('[data-console-option="enabled"]');
  const button = content.querySelector('[data-console-key-button]');
  const keyCode = Number(button?.dataset.value ?? 123);
  return {
    consoleKeyEmulation: Boolean(checkbox?.checked),
    consoleKeyCode: Number.isFinite(keyCode) && keyCode > 0 ? keyCode : 123
  };
}

function collectNavMeshOptions() {
  const checkbox = content.querySelector('[data-navmesh-option="enabled"]');
  return { navMeshEnabled: Boolean(checkbox?.checked) };
}

function collectGameBindOptions() {
  const readBind = (property, fallback) => {
    const button = content.querySelector(`[data-bind-key="${property}"]`);
    const keyCode = Number(button?.dataset.value);
    return Number.isFinite(keyCode) && keyCode >= 0 ? keyCode : fallback;
  };
  return {
    selectCharacterKeyCode: readBind('selectCharacterKeyCode', 0),
    startBotCurrentAreaKeyCode: readBind('startBotCurrentAreaKeyCode', 116),
    startBotKeyCode: readBind('startBotKeyCode', 117),
    stopBotKeyCode: readBind('stopBotKeyCode', 118)
  };
}

export async function openClientOptions(clientName) {
  if (!clientName || !modal) return;
  activeClient = clientName;
  title.textContent = `${clientName} options`;
  subtitle.textContent = 'setting/SROptionSet.dat';
  setStatus('Loading...');
  content.replaceChildren();
  modal.hidden = false;
  try {
    const response = await api(`/v1/clients/${encodeURIComponent(clientName)}/options`);
    subtitle.textContent = response?.path || 'setting/SROptionSet.dat';
    renderOptions(response);
    setStatus('');
  } catch (error) {
    setStatus(error.message);
    setMessage(error.message);
  }
}

async function saveOptions() {
  if (saving || !activeClient) return;
  saving = true;
  if (saveButton) saveButton.disabled = true;
  setStatus('Saving...');
  try {
    const consoleOptions = collectConsoleOptions();
    const bindOptions = collectGameBindOptions();
    const navMeshOptions = collectNavMeshOptions();
    const response = await api(`/v1/clients/${encodeURIComponent(activeClient)}/options`, {
      method: 'PUT',
      body: JSON.stringify({
        options: collectUpdates(),
        consoleKeyEmulation: consoleOptions.consoleKeyEmulation,
        consoleKeyCode: consoleOptions.consoleKeyCode,
        ...bindOptions,
        ...navMeshOptions
      })
    });
    const client = state.clients.find(
      (item) => String(item.name || '').toLowerCase() === activeClient.toLowerCase()
    );
    if (client) client.navMeshEnabled = Boolean(response?.navMeshEnabled);
    renderOptions(response);
    setStatus('Saved. Restart the game client to apply the changes.');
  } catch (error) {
    setStatus(error.message);
    setMessage(error.message);
  } finally {
    saving = false;
    if (saveButton) saveButton.disabled = false;
  }
}

export function initClientOptions() {
  if (!modal) return;
  saveButton?.addEventListener('click', () => void saveOptions());
  closeButton?.addEventListener('click', closeModal);
  closeFooterButton?.addEventListener('click', closeModal);
  modal.addEventListener('click', (event) => {
    if (event.target === modal) closeModal();
  });
  window.addEventListener('keydown', handleCaptureKey, true);
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !modal.hidden && !capturingKeyButton) closeModal();
  });
  document.addEventListener('pointerdown', (event) => {
    if (capturingKeyButton && !event.target.closest('.client-keycode-button')) finishKeyCapture();
  });
}
