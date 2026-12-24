import { api } from '../api.js';
import { setMessage } from './dom.js';

const modal = document.getElementById('auth-prompt-modal');
const form = document.getElementById('auth-prompt-form');
const title = document.getElementById('auth-prompt-title');
const subtitle = document.getElementById('auth-prompt-subtitle');
const message = document.getElementById('auth-prompt-message');
const email = document.getElementById('auth-prompt-email');
const codeInput = document.getElementById('auth-prompt-code');
const resendButton = document.getElementById('auth-prompt-resend');
const cancelButton = document.getElementById('auth-prompt-cancel');

let activeId = '';
let activeProfile = '';
let dismissedId = '';
let busy = false;

export function initAuthPrompt() {
  if (!modal || !form) return;

  form.addEventListener('submit', async (event) => {
    event.preventDefault();
    const code = codeInput?.value.trim();
    if (!code) return;
    await respond('submit', code);
  });
  resendButton?.addEventListener('click', () => respond('resend', ''));
  cancelButton?.addEventListener('click', () => respond('cancel', ''));
}

async function respond(action, value) {
  if (busy || !activeId || !activeProfile) return;
  busy = true;
  try {
    await api(`/v1/profiles/${encodeURIComponent(activeProfile)}/auth-prompt`, {
      method: 'POST',
      body: JSON.stringify({ id: activeId, action, value })
    });
    hidePrompt(true);
  } catch (error) {
    setMessage(error.message);
  } finally {
    busy = false;
  }
}

function hidePrompt(rememberId = false) {
  if (rememberId && activeId) dismissedId = activeId;
  activeId = '';
  activeProfile = '';
  if (modal) modal.hidden = true;
  if (form) form.reset();
}

export function updateAuthPrompt(profile, prompt) {
  if (!modal || !form) return;
  if (!profile || !prompt?.id || prompt.type !== 'rusro-email-code') {
    if (activeId) hidePrompt();
    return;
  }

  if (activeProfile && activeProfile.toLowerCase() !== profile.toLowerCase()) hidePrompt();
  if (prompt.id === dismissedId) return;
  if (activeId === prompt.id) return;

  dismissedId = '';
  activeId = prompt.id;
  activeProfile = profile;
  if (title) title.textContent = prompt.title || '4game email verification';
  if (subtitle) subtitle.textContent = 'RuSro authentication';
  if (message) message.textContent = prompt.message || 'Enter the confirmation code sent to your email.';
  if (email) email.textContent = prompt.email || '';
  if (codeInput) {
    codeInput.value = '';
    codeInput.focus();
  }
  modal.hidden = false;
}
