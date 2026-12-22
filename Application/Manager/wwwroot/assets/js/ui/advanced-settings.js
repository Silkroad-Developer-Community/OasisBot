import { api } from '../api.js';

const STYLE_ELEMENT_ID = 'custom-css-style';

const modal = document.getElementById('advanced-settings-modal');
const openButton = document.getElementById('advanced-settings');
const closeButton = document.getElementById('advanced-settings-close');
const input = document.getElementById('custom-css-input');
const applyButton = document.getElementById('custom-css-apply');
const resetButton = document.getElementById('custom-css-reset');
const status = document.getElementById('custom-css-status');

let savedCss = '';
let initialized = false;

function getStyleElement() {
  let style = document.getElementById(STYLE_ELEMENT_ID);
  if (!style) {
    style = document.createElement('style');
    style.id = STYLE_ELEMENT_ID;
    document.head.append(style);
  }
  return style;
}

function applyCss(css) {
  getStyleElement().textContent = css || '';
}

function setStatus(message) {
  status.textContent = message;
}

async function fetchCss() {
  const data = await api('/v1/settings/custom-css');
  return data?.css ?? '';
}

async function saveCss(css) {
  const data = await api('/v1/settings/custom-css', {
    method: 'PUT',
    body: JSON.stringify({ css })
  });
  return data?.css ?? css;
}

async function initializeCss() {
  try {
    savedCss = await fetchCss();
    applyCss(savedCss);
    if (!modal.hidden && !input.value) input.value = savedCss;
  } catch (error) {
    setStatus(`Could not load custom CSS: ${error.message}`);
  } finally {
    initialized = true;
  }
}

function openModal() {
  input.value = savedCss;
  setStatus('');
  modal.hidden = false;
  requestAnimationFrame(() => input.focus());
  if (!initialized) void initializeCss();
}

function closeModal() {
  modal.hidden = true;
}

async function saveAndApply(css, successMessage, restoreOnFailure) {
  applyButton.disabled = true;
  resetButton.disabled = true;
  setStatus('Saving...');
  try {
    const saved = await saveCss(css);
    savedCss = saved;
    input.value = savedCss;
    applyCss(savedCss);
    setStatus(successMessage(savedCss));
  } catch (error) {
    if (restoreOnFailure) input.value = savedCss;
    setStatus(error.message);
  } finally {
    applyButton.disabled = false;
    resetButton.disabled = false;
  }
}

function applyInput() {
  void saveAndApply(input.value, (css) => (css.trim() ? 'Custom CSS saved to Profiles.json and applied.' : 'Custom CSS cleared.'), false);
}

function resetCss() {
  input.value = '';
  void saveAndApply('', () => 'Custom CSS reset.', true);
}

export function initAdvancedSettings() {
  void initializeCss();

  openButton.addEventListener('click', openModal);
  closeButton.addEventListener('click', closeModal);

  modal.addEventListener('click', (event) => {
    if (event.target === modal) closeModal();
  });

  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !modal.hidden) closeModal();
  });

  input.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      applyInput();
    }
  });

  applyButton.addEventListener('click', applyInput);
  resetButton.addEventListener('click', resetCss);
}
