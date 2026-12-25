import { state, saveUiState } from '../state.js';
import { refreshIcons } from './dom.js';

const layout = document.getElementById('layout');
const profileSidebar = document.getElementById('profile-sidebar');

const profileToggle = document.getElementById('toggle-profile-sidebar');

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

  profileSidebar.classList.toggle('collapsed', state.profileSidebarCollapsed);

  setToggleState(profileToggle, state.profileSidebarCollapsed, 'Collapse profiles sidebar', 'Expand profiles sidebar', 'panel-left-close', 'panel-left-open');
  refreshIcons();
}

export function initLayout() {
  profileToggle?.addEventListener('click', () => {
    state.profileSidebarCollapsed = !state.profileSidebarCollapsed;
    saveUiState();
    applyLayoutState();
  });
  applyLayoutState();
}
