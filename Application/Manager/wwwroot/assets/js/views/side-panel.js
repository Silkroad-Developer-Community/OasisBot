import { state, saveUiState } from '../state.js';

const sidePanelTabs = document.getElementById('side-panel-tabs');
const logsPane = document.getElementById('side-panel-logs');
const reportPane = document.getElementById('side-panel-report');

export function switchSidePanelTab(tab, onReportActivated) {
  if (tab !== 'logs' && tab !== 'report') return;
  state.sidePanelTab = tab;
  saveUiState();
  logsPane.hidden = tab !== 'logs';
  reportPane.hidden = tab !== 'report';
  for (const button of sidePanelTabs.querySelectorAll('button[data-panel]')) {
    const active = button.dataset.panel === tab;
    button.classList.toggle('active', active);
    if (active) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
  }
  if (tab === 'report' && state.selectedProfile) onReportActivated?.();
}

export function initSidePanel({ onReportActivated }) {
  sidePanelTabs.addEventListener('click', (event) => {
    const button = event.target.closest('button[data-panel]');
    if (button) switchSidePanelTab(button.dataset.panel, onReportActivated);
  });
  switchSidePanelTab(state.sidePanelTab, onReportActivated);
}
