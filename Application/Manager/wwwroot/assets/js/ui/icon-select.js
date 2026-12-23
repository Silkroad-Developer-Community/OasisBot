import { refreshIcons } from './dom.js';
import { createContextMenu } from './context-menu.js';
import { attachSkillTooltip } from './skill-tooltip.js';

function createFallbackIcon(option) {
  const fallback = document.createElement('span');
  fallback.className = 'icon-select-icon icon-select-icon-fallback';
  fallback.textContent = option.iconText || '-';
  return fallback;
}

function createOptionContent(option) {
  const content = document.createElement('span');
  content.className = 'icon-select-value';

  if (option.iconUrl) {
    const image = document.createElement('img');
    image.className = 'icon-select-icon';
    image.src = option.iconUrl;
    image.alt = '';
    image.draggable = false;
    image.loading = 'lazy';
    image.addEventListener('error', () => {
      if (image.parentNode) image.replaceWith(createFallbackIcon(option));
    });
    content.append(image);
  } else {
    content.append(createFallbackIcon(option));
  }

  const label = document.createElement('span');
  label.className = 'icon-select-label';
  label.textContent = option.label || '';
  content.append(label);
  return content;
}

export function createIconSelect(container, { onChange, onInfo } = {}) {
  if (!container) throw new Error('createIconSelect requires a container element.');

  container.classList.add('icon-select');
  container.replaceChildren();

  const trigger = document.createElement('button');
  trigger.type = 'button';
  trigger.className = 'icon-select-trigger';
  trigger.setAttribute('aria-haspopup', 'listbox');
  trigger.setAttribute('aria-expanded', 'false');

  const chevron = document.createElement('i');
  chevron.setAttribute('data-lucide', 'chevron-down');
  chevron.setAttribute('aria-hidden', 'true');

  const valueHost = document.createElement('span');
  valueHost.className = 'icon-select-trigger-content';
  trigger.append(valueHost, chevron);

  const menu = document.createElement('div');
  menu.className = 'icon-select-menu';
  menu.hidden = true;
  menu.setAttribute('role', 'listbox');

  container.append(trigger, menu);

  const contextMenu = createContextMenu();
  let options = [];
  let value = '';
  let disabled = false;
  let open = false;

  const closeMenu = () => {
    if (!open) return;
    open = false;
    menu.hidden = true;
    trigger.setAttribute('aria-expanded', 'false');
    container.classList.remove('open');
    window.removeEventListener('pointerdown', handlePointerDown, true);
    window.removeEventListener('keydown', handleKeyDown);
    window.removeEventListener('resize', closeMenu);
    window.removeEventListener('blur', closeMenu);
  };

  const handlePointerDown = (event) => {
    if (!container.contains(event.target)) closeMenu();
  };

  const handleKeyDown = (event) => {
    if (event.key === 'Escape') {
      closeMenu();
      trigger.focus();
    }
  };

  const openMenu = () => {
    if (open || disabled) return;
    open = true;
    menu.hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    container.classList.add('open');
    window.addEventListener('pointerdown', handlePointerDown, true);
    window.addEventListener('keydown', handleKeyDown);
    window.addEventListener('resize', closeMenu);
    window.addEventListener('blur', closeMenu);
  };

  const selectValue = (nextValue) => {
    const normalized = String(nextValue ?? '');
    if (normalized === value) {
      closeMenu();
      return;
    }
    value = normalized;
    closeMenu();
    render();
    onChange?.(value);
  };

  const renderTrigger = () => {
    valueHost.replaceChildren();
    const selected = options.find((option) => String(option.value) === value) || options[0];
    if (selected) valueHost.append(createOptionContent(selected));
    else {
      const empty = document.createElement('span');
      empty.className = 'icon-select-label';
      empty.textContent = '';
      valueHost.append(empty);
    }
    trigger.disabled = disabled;
    trigger.setAttribute('aria-disabled', String(disabled));
  };

  const renderMenu = () => {
    menu.replaceChildren();
    for (const option of options) {
      const row = document.createElement('button');
      row.type = 'button';
      row.className = 'icon-select-option';
      row.setAttribute('role', 'option');
      const selected = String(option.value) === value;
      row.setAttribute('aria-selected', String(selected));
      row.classList.toggle('selected', selected);
      row.append(createOptionContent(option));
      row.addEventListener('click', () => selectValue(option.value));
      if (option.infoId) {
        attachSkillTooltip(row, { skillId: option.infoId, name: option.label, code: option.code || '' });
      }
      if (option.infoId && onInfo) {
        row.addEventListener('contextmenu', (event) => {
          event.preventDefault();
          event.stopPropagation();
          contextMenu.show(event.clientX, event.clientY, [
            {
              label: 'Info',
              icon: 'info',
              action: () => onInfo(option.infoId)
            }
          ]);
          refreshIcons();
        });
      }
      menu.append(row);
    }
  };

  const render = () => {
    renderTrigger();
    renderMenu();
    refreshIcons();
  };

  trigger.addEventListener('click', () => {
    if (open) closeMenu();
    else openMenu();
  });
  attachSkillTooltip(trigger, () => {
    const selected = options.find((option) => String(option.value) === value);
    if (!selected?.infoId) return null;
    return { skillId: selected.infoId, name: selected.label || '' };
  });

  render();

  return {
    getValue: () => value,
    setValue: (nextValue) => {
      value = String(nextValue ?? '');
      render();
    },
    setOptions: (nextOptions, nextValue) => {
      options = (nextOptions || []).map((option) => ({
        value: String(option.value ?? ''),
        label: String(option.label ?? option.value ?? ''),
        iconUrl: option.iconUrl || '',
        iconText: option.iconText || '-',
        infoId: option.infoId != null ? String(option.infoId) : '',
        code: option.code || ''
      }));
      value = String(nextValue ?? value ?? '');
      render();
    },
    setDisabled: (nextDisabled) => {
      disabled = Boolean(nextDisabled);
      if (disabled) closeMenu();
      renderTrigger();
    }
  };
}
