import { api } from '../api.js';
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
  222: "'"
};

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

function clearDuplicateKeyBinding(value, exceptButton) {
  if (!value || value === '0') return;
  for (const button of content.querySelectorAll('.client-keycode-button')) {
    if (button === exceptButton || button.dataset.value !== String(value)) continue;
    button.dataset.value = '0';
    button.textContent = formatKeyName(0);
  }
}

function handleCaptureKey(event) {
  if (!capturingKeyButton) return;
  event.preventDefault();
  event.stopPropagation();
  const code = event.keyCode || event.which;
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
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'client-keycode-button';
    button.dataset.value = String(option.value ?? '0');
    button.textContent = formatKeyName(option.value ?? '0');
    button.title = 'Click, then press a key to bind it';
    button.addEventListener('click', () => beginKeyCapture(button));
    inputWrap.append(button);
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
  const tabs = [
    ...groupOrder.filter((tab) => grouped.has(tab)),
    ...[...grouped.keys()].filter((tab) => !groupOrder.includes(tab)).sort()
  ];

  for (const tab of tabs) {
    const group = document.createElement('section');
    group.className = 'client-options-group';
    const heading = document.createElement('h4');
    heading.textContent = tab;
    const list = document.createElement('div');
    list.className = 'client-options-list';
    for (const option of grouped.get(tab)) list.append(createRow(option));
    group.append(heading, list);
    content.append(group);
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
    const response = await api(`/v1/clients/${encodeURIComponent(activeClient)}/options`, {
      method: 'PUT',
      body: JSON.stringify({ options: collectUpdates() })
    });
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
