import { api } from '../api.js';
import { state } from '../state.js';
import { refreshIcons, setMessage } from '../ui/dom.js';
import { createContextMenu } from '../ui/context-menu.js';

const workerLogStatus = document.getElementById('worker-log-status');
const workerLogOutput = document.getElementById('worker-log-output');
const workerLogBadge = document.getElementById('worker-log-badge');
const workerLogMeta = document.getElementById('worker-log-meta');
const workerLogRefresh = document.getElementById('worker-log-refresh');
const workerLogCopy = document.getElementById('worker-log-copy');
const workerLogFollow = document.getElementById('worker-log-follow');
const WORKER_LOG_FOLLOW_KEY = 'oasisbot.manager.workerLogFollow';
const contextMenu = createContextMenu();

function getLogOffsetAtPoint(clientX, clientY) {
  if (document.caretPositionFromPoint) {
    const position = document.caretPositionFromPoint(clientX, clientY);
    if (!position || !workerLogOutput.contains(position.offsetNode)) return -1;
    const range = document.createRange();
    range.selectNodeContents(workerLogOutput);
    range.setEnd(position.offsetNode, position.offset);
    return range.toString().length;
  }

  if (document.caretRangeFromPoint) {
    const caret = document.caretRangeFromPoint(clientX, clientY);
    if (!caret || !workerLogOutput.contains(caret.startContainer)) return -1;
    const range = document.createRange();
    range.selectNodeContents(workerLogOutput);
    range.setEnd(caret.startContainer, caret.startOffset);
    return range.toString().length;
  }

  return -1;
}

function getLogLineIndexAtPoint(clientX, clientY) {
  const offset = getLogOffsetAtPoint(clientX, clientY);
  if (offset < 0) return -1;
  const text = workerLogOutput.textContent || '';
  let lineIndex = 0;
  for (let index = 0; index < offset && index < text.length; index++) {
    if (text[index] === '\n') lineIndex++;
  }
  return lineIndex;
}

function classifyLogLine(line) {
  const text = String(line || '');
  if (/\[(error|fatal|exception)\]|\b(error|exception|fatal)\b/i.test(text)) return 'error';
  if (/\[warn(ing)?\]|\bwarn(ing)?\b/i.test(text)) return 'warn';
  if (/\[status\]/i.test(text)) return 'status';
  if (/\[debug\]/i.test(text)) return 'debug';
  if (/\[notify\]/i.test(text)) return 'notify';
  return '';
}

function renderLogLines(lines) {
  workerLogOutput.replaceChildren();
  if (!lines.length) {
    workerLogOutput.textContent = 'No worker log entries yet.';
    return;
  }
  lines.forEach((line, index) => {
    const span = document.createElement('span');
    const severity = classifyLogLine(line);
    span.className = `worker-log-line${severity ? ` ${severity}` : ''}`;
    span.textContent = line + (index < lines.length - 1 ? '\n' : '');
    workerLogOutput.append(span);
  });
}

async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const textarea = document.createElement('textarea');
    textarea.value = text;
    textarea.style.position = 'fixed';
    textarea.style.opacity = '0';
    document.body.append(textarea);
    textarea.select();
    const copied = document.execCommand('copy');
    textarea.remove();
    return copied;
  }
}

export async function refreshWorkerLogs() {
  const profile = state.selectedProfile;
  if (!profile) {
    workerLogStatus.textContent = 'Select a profile to view its latest worker log.';
    workerLogBadge.textContent = 'No worker';
    workerLogBadge.className = 'worker-log-badge';
    workerLogMeta.textContent = '0 lines';
    workerLogOutput.textContent = 'No worker log loaded.';
    return;
  }

  try {
    const logs = await api(`/v1/profiles/${encodeURIComponent(profile)}/logs`);
    if (profile !== state.selectedProfile) return;
    const lines = Array.isArray(logs.lines) ? logs.lines : [];
    const output = lines.join('\n') || 'No worker log entries yet.';
    const wasAtBottom = workerLogOutput.scrollHeight - workerLogOutput.scrollTop - workerLogOutput.clientHeight < 24;
    const alwaysScroll = Boolean(workerLogFollow?.checked);
    if (workerLogOutput.textContent !== output) {
      if (lines.length) renderLogLines(lines);
      else workerLogOutput.textContent = 'No worker log entries yet.';
      if (alwaysScroll || wasAtBottom) workerLogOutput.scrollTop = workerLogOutput.scrollHeight;
    } else if (alwaysScroll) {
      workerLogOutput.scrollTop = workerLogOutput.scrollHeight;
    }
    const live = Boolean(logs.processId);
    workerLogStatus.textContent = live ? `Live worker ${logs.processId}` : logs.fileName ? 'Showing the latest worker log' : 'No worker log found.';
    workerLogBadge.textContent = live ? 'Live' : logs.fileName ? 'Archived' : 'No worker';
    workerLogBadge.className = `worker-log-badge${live ? ' live' : ''}`;
    workerLogMeta.textContent = `${lines.length} line${lines.length === 1 ? '' : 's'}${logs.fileName ? ` · ${logs.fileName}` : ''}`;
  } catch (error) {
    if (profile !== state.selectedProfile) return;
    workerLogStatus.textContent = 'Could not load worker logs.';
    workerLogBadge.textContent = 'Error';
    workerLogBadge.className = 'worker-log-badge';
    workerLogMeta.textContent = '0 lines';
    workerLogOutput.textContent = error.message;
  }
}

export function initWorkerLogs({ onShutdown }) {
  if (workerLogFollow) {
    try {
      workerLogFollow.checked = localStorage.getItem(WORKER_LOG_FOLLOW_KEY) !== '0';
    } catch {
      // Ignore storage errors.
    }
    workerLogFollow.addEventListener('change', () => {
      try {
        localStorage.setItem(WORKER_LOG_FOLLOW_KEY, workerLogFollow.checked ? '1' : '0');
      } catch {
        // Ignore storage errors.
      }
      if (workerLogFollow.checked) {
        workerLogOutput.scrollTop = workerLogOutput.scrollHeight;
      }
    });
  }
  workerLogRefresh?.addEventListener('click', () => void refreshWorkerLogs());
  workerLogCopy?.addEventListener('click', async () => {
    await copyText(workerLogOutput.textContent || '');
  });
  workerLogOutput.addEventListener('contextmenu', (event) => {
    event.preventDefault();
    const text = workerLogOutput.textContent || '';
    const lines = text.split('\n');
    const lineIndex = getLogLineIndexAtPoint(event.clientX, event.clientY);
    const line = lineIndex >= 0 && lineIndex < lines.length ? lines[lineIndex] : '';
    const surrounding = lineIndex >= 0 && lineIndex < lines.length ? lines.slice(Math.max(0, lineIndex - 5), Math.min(lines.length, lineIndex + 6)).join('\n') : '';

    contextMenu.show(event.clientX, event.clientY, [
      {
        label: 'Copy line',
        icon: 'copy',
        disabled: !line,
        action: async () => {
          await copyText(line);
        }
      },
      {
        label: 'Copy surrounding 10 lines',
        icon: 'list',
        disabled: !surrounding,
        action: async () => {
          await copyText(surrounding);
        }
      },
      {
        label: 'Copy all logs',
        icon: 'clipboard',
        disabled: !text,
        action: async () => {
          await copyText(text);
        }
      }
    ]);
    refreshIcons();
  });

  document.getElementById('shutdown-manager').addEventListener('click', async (event) => {
    const restart = event.ctrlKey;
    const message = restart
      ? 'Restart the manager and stop all workers and game clients?'
      : 'Shut down the manager and stop all workers and game clients?';
    if (!window.confirm(message)) return;

    const button = event.currentTarget;
    button.disabled = true;
    try {
      await api(restart ? '/v1/restart' : '/v1/shutdown', {
        method: 'POST',
        body: JSON.stringify({})
      });
      onShutdown?.();
      workerLogStatus.textContent = restart ? 'Manager restart requested.' : 'Manager shutdown requested.';
      workerLogOutput.textContent = restart
        ? 'The manager and its workers are restarting.'
        : 'The manager and its workers are shutting down.';
    } catch (error) {
      button.disabled = false;
      workerLogStatus.textContent = restart ? 'Manager restart failed.' : 'Manager shutdown failed.';
      workerLogOutput.textContent = error.message;
    }
  });
}
