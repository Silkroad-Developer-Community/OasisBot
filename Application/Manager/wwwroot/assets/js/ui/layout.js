import { state, saveUiState } from '../state.js';
import { refreshIcons } from './dom.js';

const layout = document.getElementById('layout');
const profileSidebar = document.getElementById('profile-sidebar');
const sidePanel = document.getElementById('side-panel');

const profileToggle = document.getElementById('toggle-profile-sidebar');
const sidePanelToggle = document.getElementById('toggle-side-panel');

function setToggleState(button, collapsed, collapseTitle, expandTitle, collapseIcon, expandIcon) {
  if (!button) return;
  const label = collapsed ? expandTitle : collapseTitle;
  button.title = label;
  button.setAttribute('aria-label', label);
  button.setAttribute('aria-expanded', String(!collapsed));
  const icon = button.querySelector('[data-lucide]');
  if (icon) icon.setAttribute('data-lucide', collapsed ? expandIcon : collapseIcon);
}

function applyLayoutState() {
  layout.classList.toggle('profile-sidebar-collapsed', state.profileSidebarCollapsed);
  layout.classList.toggle('side-panel-collapsed', state.sidePanelCollapsed);

  profileSidebar.classList.toggle('collapsed', state.profileSidebarCollapsed);
  sidePanel.classList.toggle('collapsed', state.sidePanelCollapsed);

  setToggleState(profileToggle, state.profileSidebarCollapsed, 'Collapse profiles sidebar', 'Expand profiles sidebar', 'panel-left-close', 'panel-left-open');
  setToggleState(sidePanelToggle, state.sidePanelCollapsed, 'Collapse logs and reports', 'Expand logs and reports', 'panel-right-close', 'panel-right-open');
  refreshIcons();
}

export function initLayout() {
  profileToggle?.addEventListener('click', () => {
    state.profileSidebarCollapsed = !state.profileSidebarCollapsed;
    saveUiState();
    applyLayoutState();
  });
  sidePanelToggle?.addEventListener('click', () => {
    state.sidePanelCollapsed = !state.sidePanelCollapsed;
    saveUiState();
    applyLayoutState();
  });
  applyLayoutState();
}
