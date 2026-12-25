import { api } from '../api.js';
import { state } from '../state.js';
import { createTextElement, refreshIcons, setMessage, setViewStatus } from '../ui/dom.js';

const chatSection = document.getElementById('chat-section');
const messageList = document.getElementById('chat-messages');
const chatForm = document.getElementById('chat-form');
const chatTypeSelect = document.getElementById('chat-type');
const chatReceiverField = document.getElementById('chat-receiver-field');
const chatReceiverInput = document.getElementById('chat-receiver');
const chatMessageInput = document.getElementById('chat-message');
const chatSendButton = document.getElementById('chat-send');

let sessionRunning = false;
let lastRenderKey = '';
let sending = false;
let lazyChatObserver = null;
const CHAT_BATCH_SIZE = 60;

function formatTime(value) {
  if (!value) return '';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  return date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
}

function updateComposerState() {
  const isPrivate = chatTypeSelect.value === 'Private';
  chatReceiverField.hidden = !isPrivate;
  const disabled = !state.selectedProfile || !chatSection || chatSection.hidden;
  chatTypeSelect.disabled = disabled && !state.selectedProfile;
  chatReceiverInput.disabled = !isPrivate;
  chatMessageInput.disabled = !state.selectedProfile;
  chatSendButton.disabled = sending || !state.selectedProfile;
  chatReceiverInput.placeholder = 'Character name';
  chatMessageInput.placeholder = isPrivate ? 'Whisper message...' : 'Message...';
}

function createChatMessageRow(entry) {
  const row = document.createElement('div');
  row.className = `chat-message${entry.isOutgoing ? ' outgoing' : ''}`;
  const meta = document.createElement('div');
  meta.className = 'chat-message-meta';
  meta.append(createTextElement('span', 'chat-message-type', entry.type || 'All'));
  const sender = entry.receiver ? `${entry.sender || 'Me'} → ${entry.receiver}` : entry.sender || 'Unknown';
  meta.append(createTextElement('strong', 'chat-message-sender', sender));
  meta.append(createTextElement('time', 'chat-message-time', formatTime(entry.timestamp)));
  const text = createTextElement('div', 'chat-message-text', entry.message || '');
  row.append(meta, text);
  return row;
}

function renderMessages(messages) {
  const list = Array.isArray(messages) ? messages : [];
  const last = list[list.length - 1];
  const key = `${list.length}:${last?.id ?? ''}:${last?.message ?? ''}`;
  if (key === lastRenderKey) return;
  lastRenderKey = key;
  lazyChatObserver?.disconnect();
  lazyChatObserver = null;

  const wasAtBottom = messageList.scrollHeight - messageList.scrollTop - messageList.clientHeight < 30;
  messageList.replaceChildren();
  if (list.length === 0) {
    messageList.append(createTextElement('p', 'muted chat-empty', sessionRunning ? 'No chat messages yet.' : 'Start a worker and log in to see chat.'));
    return;
  }

  let renderedStart = Math.max(0, list.length - CHAT_BATCH_SIZE);
  let sentinel = null;
  if (renderedStart > 0) {
    sentinel = document.createElement('div');
    sentinel.className = 'chat-history-sentinel';
    sentinel.textContent = 'Scroll up to load earlier messages';
    messageList.append(sentinel);
  }

  const fragment = document.createDocumentFragment();
  for (let index = renderedStart; index < list.length; index++) fragment.append(createChatMessageRow(list[index]));
  messageList.append(fragment);
  if (wasAtBottom) messageList.scrollTop = messageList.scrollHeight;

  if (!sentinel || typeof IntersectionObserver === 'undefined') {
    sentinel?.remove();
    return;
  }

  const loadEarlier = () => {
    if (renderedStart <= 0) return;
    const atBottom = messageList.scrollHeight - messageList.scrollTop - messageList.clientHeight < 30;
    const previousHeight = messageList.scrollHeight;
    const previousStart = Math.max(0, renderedStart - CHAT_BATCH_SIZE);
    const earlier = document.createDocumentFragment();
    for (let index = previousStart; index < renderedStart; index++) earlier.append(createChatMessageRow(list[index]));
    sentinel.after(earlier);
    renderedStart = previousStart;
    if (atBottom) messageList.scrollTop = messageList.scrollHeight;
    else messageList.scrollTop += messageList.scrollHeight - previousHeight;
    if (renderedStart <= 0) {
      lazyChatObserver?.disconnect();
      lazyChatObserver = null;
      sentinel.remove();
    } else {
      lazyChatObserver?.unobserve(sentinel);
      lazyChatObserver?.observe(sentinel);
    }
  };

  lazyChatObserver = new IntersectionObserver(
    (entries) => {
      if (entries.some((entry) => entry.isIntersecting)) loadEarlier();
    },
    { root: messageList, rootMargin: '120px' }
  );
  lazyChatObserver.observe(sentinel);
}
function renderChatView(stateData, error) {
  if (!state.selectedProfile) {
    setViewStatus('chat', 'Select a profile to view chat.');
    sessionRunning = false;
    renderMessages([]);
    updateComposerState();
    return;
  }
  if (!sessionRunning) {
    setViewStatus('chat', 'Start a worker and log in to view or send chat messages.');
  } else if (error) {
    setViewStatus('chat', error);
  } else {
    setViewStatus('chat', `Live chat for ${stateData?.character || state.selectedProfile}.`);
  }
  const lastWhisper = stateData?.lastWhisper || '';
  if (lastWhisper && !chatReceiverInput.value) chatReceiverInput.value = lastWhisper;
  renderMessages(stateData?.messages || []);
  updateComposerState();
}

export async function refreshChat() {
  const profile = state.selectedProfile;
  if (!profile) {
    chatSection.hidden = true;
    sessionRunning = false;
    setViewStatus('chat', '');
    renderChatView(null, '');
    return;
  }

  chatSection.hidden = false;
  setViewStatus('chat', 'Loading chat...');
  try {
    const data = await api(`/v1/profiles/${encodeURIComponent(profile)}/chat`);
    if (profile !== state.selectedProfile) return;
    sessionRunning = Boolean(data.sessionRunning);
    renderChatView(data.state || null, data.error || '');
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    sessionRunning = false;
    renderChatView(null, error.message);
  }
}

export function initChat() {
  chatTypeSelect.addEventListener('change', () => {
    updateComposerState();
    if (chatTypeSelect.value === 'Private') chatReceiverInput.focus();
    else chatMessageInput.focus();
  });

  chatForm.addEventListener('submit', async (event) => {
    event.preventDefault();
    const profile = state.selectedProfile;
    if (!profile || sending) return;

    const type = chatTypeSelect.value;
    const message = chatMessageInput.value.trim();
    const receiver = type === 'Private' ? chatReceiverInput.value.trim() : '';
    if (!message) {
      chatMessageInput.focus();
      return;
    }
    if (type === 'Private' && !receiver) {
      chatReceiverInput.focus();
      setMessage('Enter a receiver for private messages.');
      return;
    }

    sending = true;
    updateComposerState();
    try {
      await api(`/v1/profiles/${encodeURIComponent(profile)}/chat/send`, {
        method: 'POST',
        body: JSON.stringify({ type, message, receiver })
      });
      chatMessageInput.value = '';
      await refreshChat();
      chatMessageInput.focus();
    } catch (error) {
      setMessage(error.message);
      setViewStatus('chat', error.message);
    } finally {
      sending = false;
      updateComposerState();
    }
  });

  updateComposerState();
}
