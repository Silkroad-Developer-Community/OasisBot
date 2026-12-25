import { refreshIcons } from './dom.js';

/**
 * Shared context menu with optional submenus.
 *
 * Usage:
 *   const menu = createContextMenu();
 *   menu.show(clientX, clientY, [
 *     { label: 'Add', icon: 'plus', action: () => { ... }, submenu: [
 *       { label: 'General', action: () => { ... } },
 *     ] },
 *     { label: 'Remove', danger: true, disabled: true, action: () => { ... } },
 *   ]);
 */
export function createContextMenu() {
  let openMenus = [];
  let openSubmenus = [];
  let lastMenuPosition = null;
  let closeTimer = null;

  const clearCloseTimer = () => {
    if (closeTimer != null) {
      clearTimeout(closeTimer);
      closeTimer = null;
    }
  };

  const scheduleClose = (close) => {
    clearCloseTimer();
    closeTimer = setTimeout(() => {
      close();
      closeTimer = null;
    }, 160);
  };

  const hide = () => {
    clearCloseTimer();
    for (const menu of openMenus) menu.remove();
    openMenus = [];
    openSubmenus = [];
    lastMenuPosition = null;
    window.removeEventListener('pointerdown', handlePointerDown, true);
    window.removeEventListener('keydown', handleKeyDown);
    window.removeEventListener('resize', hide);
    window.removeEventListener('blur', hide);
  };

  const handlePointerDown = (event) => {
    if (!openMenus.some((menu) => menu.contains(event.target))) hide();
  };

  const handleKeyDown = (event) => {
    if (event.key === 'Escape') hide();
  };

  const positionMenu = (element, clientX, clientY, parentRect) => {
    element.hidden = false;
    const rect = element.getBoundingClientRect();
    if (parentRect) {
      let left = parentRect.right + 2;
      if (left + rect.width > window.innerWidth - 8) left = parentRect.left - rect.width - 2;
      const top = Math.max(8, Math.min(parentRect.top, window.innerHeight - rect.height - 8));
      element.style.left = `${Math.max(8, left)}px`;
      element.style.top = `${top}px`;
      return;
    }
    const left = Math.max(8, Math.min(clientX, window.innerWidth - rect.width - 8));
    const top = Math.max(8, Math.min(clientY, window.innerHeight - rect.height - 8));
    element.style.left = `${left}px`;
    element.style.top = `${top}px`;
  };

  const runItemAction = async (item) => {
    const menuPosition = lastMenuPosition;
    if (!item.keepOpen) hide();
    try {
      const result = await item.action?.();
      if (item.keepOpen) {
        const nextItems = typeof item.refresh === 'function' ? item.refresh() : result;
        if (Array.isArray(nextItems) && menuPosition) {
          show(menuPosition.x, menuPosition.y, nextItems);
        }
      }
    } catch (error) {
      console.error(error);
    }
  };

  const buildMenu = (items, clientX, clientY, parentRect) => {
    const element = document.createElement('div');
    element.className = 'context-menu';
    element.hidden = true;
    element.setAttribute('role', 'menu');
    document.body.append(element);
    openMenus.push(element);

    let itemCount = 0;
    for (const item of items || []) {
      if (!item) continue;
      if (item.separator) {
        const separator = document.createElement('div');
        separator.className = 'context-menu-separator';
        element.append(separator);
        continue;
      }

      if (item.type === 'slider') {
        const wrapper = document.createElement('div');
        wrapper.className = 'context-menu-slider';
        const header = document.createElement('div');
        header.className = 'context-menu-slider-header';
        const sliderLabel = document.createElement('span');
        sliderLabel.className = 'context-menu-label';
        sliderLabel.textContent = item.label || '';
        const valueLabel = document.createElement('span');
        valueLabel.className = 'context-menu-slider-value';
        const format = typeof item.format === 'function' ? item.format : (value) => String(value);
        valueLabel.textContent = format(Number(item.value ?? 0));
        const slider = document.createElement('input');
        slider.type = 'range';
        slider.min = String(item.min ?? 0);
        slider.max = String(item.max ?? 100);
        slider.step = String(item.step ?? 1);
        slider.value = String(item.value ?? 0);
        slider.disabled = Boolean(item.disabled);
        slider.setAttribute('aria-label', item.label || 'Slider');
        slider.addEventListener('input', () => {
          valueLabel.textContent = format(Number(slider.value));
          item.onInput?.(Number(slider.value));
        });
        slider.addEventListener('change', () => {
          item.onChange?.(Number(slider.value));
        });
        header.append(sliderLabel, valueLabel);
        wrapper.append(header, slider);
        element.append(wrapper);
        itemCount++;
        continue;
      }

      const button = document.createElement('button');
      button.type = 'button';
      button.setAttribute('role', 'menuitem');
      if (item.iconUrl) {
        const image = document.createElement('img');
        image.className = 'context-menu-icon-image';
        image.src = item.iconUrl;
        image.alt = '';
        image.draggable = false;
        image.loading = 'lazy';
        image.addEventListener('error', () => {
          if (!image.parentNode) return;
          const icon = document.createElement('i');
          icon.setAttribute('data-lucide', item.icon || 'chevron-right');
          icon.setAttribute('aria-hidden', 'true');
          image.replaceWith(icon);
          refreshIcons();
        });
        button.append(image);
      } else if (item.icon) {
        const icon = document.createElement('i');
        icon.setAttribute('data-lucide', item.icon);
        icon.setAttribute('aria-hidden', 'true');
        button.append(icon);
      }
      const label = document.createElement('span');
      label.className = 'context-menu-label';
      label.textContent = item.label;
      button.append(label);
      if (item.checked) {
        const check = document.createElement('span');
        check.className = 'context-menu-check';
        check.textContent = '✓';
        check.setAttribute('aria-hidden', 'true');
        button.append(check);
        button.classList.add('context-menu-checked');
      }
      if (item.detail) {
        const detail = document.createElement('span');
        detail.className = 'context-menu-detail';
        detail.textContent = String(item.detail);
        button.append(detail);
      }
      button.disabled = Boolean(item.disabled);
      if (item.danger) button.classList.add('context-menu-danger');

      const hasSubmenu = Array.isArray(item.submenu) && item.submenu.length > 0;
      if (hasSubmenu) {
        const arrow = document.createElement('span');
        arrow.className = 'context-menu-arrow';
        arrow.textContent = '›';
        button.append(arrow);

        let submenu = null;
        const removeSubmenu = () => {
          if (!submenu) return;
          const menu = submenu;
          submenu = null;
          const nested = openSubmenus.filter((entry) => entry.triggerButton !== button && menu.contains(entry.triggerButton));
          for (const entry of nested) {
            if (openSubmenus.includes(entry)) entry.remove();
          }
          const entryIndex = openSubmenus.findIndex((entry) => entry.triggerButton === button);
          if (entryIndex >= 0) openSubmenus.splice(entryIndex, 1);
          const index = openMenus.indexOf(menu);
          if (index >= 0) openMenus.splice(index, 1);
          menu.remove();
        };
        const scheduleSubmenuClose = () => scheduleClose(removeSubmenu);
        const showSubmenu = () => {
          if (submenu || button.disabled) return;
          clearCloseTimer();
          const siblings = openSubmenus.filter(
            (entry) => entry.triggerButton !== button && !entry.element?.contains(button)
          );
          for (const entry of siblings) {
            if (openSubmenus.includes(entry)) entry.remove();
          }
          const buttonRect = button.getBoundingClientRect();
          const menu = buildMenu(item.submenu, 0, 0, buttonRect);
          if (!menu) return;
          submenu = menu;
          openSubmenus.push({ triggerButton: button, element: menu, remove: removeSubmenu });
          submenu.addEventListener('mouseenter', clearCloseTimer);
          submenu.addEventListener('mouseleave', scheduleSubmenuClose);
        };

        button.addEventListener('mouseenter', showSubmenu);
        button.addEventListener('mouseleave', scheduleSubmenuClose);
        button.addEventListener('click', async (event) => {
          event.stopPropagation();
          if (button.disabled) return;
          if (typeof item.action === 'function') await runItemAction(item);
          else showSubmenu();
        });
      } else {
        button.addEventListener('click', async () => {
          if (button.disabled) return;
          await runItemAction(item);
        });
      }

      element.append(button);
      itemCount++;
    }

    if (itemCount === 0) {
      const index = openMenus.indexOf(element);
      if (index >= 0) openMenus.splice(index, 1);
      element.remove();
      return null;
    }

    refreshIcons();
    positionMenu(element, clientX, clientY, parentRect);
    return element;
  };

  const show = (clientX, clientY, items) => {
    hide();
    const root = buildMenu(items, clientX, clientY, null);
    if (!root) return;
    lastMenuPosition = { x: clientX, y: clientY };

    window.addEventListener('pointerdown', handlePointerDown, true);
    window.addEventListener('keydown', handleKeyDown);
    window.addEventListener('resize', hide);
    window.addEventListener('blur', hide);
  };

  return { show, hide };
}
