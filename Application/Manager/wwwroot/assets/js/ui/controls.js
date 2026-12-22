/**
 * Shared declarative control binder for manager pages.
 *
 * Mark form controls with `data-bind="field"` and let this library handle reading,
 * writing, change notifications, and disabled state. No per-checkbox/listbox JS.
 *
 * Supported markup:
 *   <input type="checkbox" data-bind="enabled">
 *   <input type="number" data-bind="loginDelay" min="0" step="1">
 *   <input type="text" data-bind="staticCaptcha">
 *   <select data-bind="account"></select>
 *   <select multiple size="6" data-bind="selectedValues"></select>
 *   <fieldset data-control="radio" data-bind="mode">
 *     <input type="radio" name="mode" value="a"> ...
 *   </fieldset>
 *   <div data-control="listbox" data-bind="items"
 *        data-placeholder="New item" data-add-label="Add" data-remove-label="Remove">
 *   </div>
 *
 * Usage:
 *   const controls = bindControls(container, { onChange: change => { ... } });
 *   controls.setValues(model);
 *   controls.setOptions('account', [{ value: 'name', label: 'name' }]);
 *   controls.setDisabled('player', true);
 *   const values = controls.values();
 */

function getPath(model, path) {
  let current = model;
  for (const segment of path.split('.')) {
    if (current == null) return undefined;
    current = current[segment];
  }
  return current;
}

function setPath(target, path, value) {
  const segments = path.split('.');
  let current = target;
  for (let index = 0; index < segments.length - 1; index++) {
    const segment = segments[index];
    if (current[segment] == null || typeof current[segment] !== 'object') current[segment] = {};
    current = current[segment];
  }
  current[segments[segments.length - 1]] = value;
}

function normalizeOptions(options) {
  return Array.from(options || [], (option) => {
    if (option && typeof option === 'object' && !Array.isArray(option)) {
      const value = option.value ?? '';
      return { value: String(value), label: option.label ?? String(value) };
    }
    const value = option ?? '';
    return { value: String(value), label: String(value) };
  });
}

function createCheckboxControl(element) {
  return {
    read: () => Boolean(element.checked),
    write: (value) => {
      element.checked = Boolean(value);
    },
    setDisabled: (disabled) => {
      element.disabled = Boolean(disabled);
    },
    listen: (notify) => element.addEventListener('change', () => notify(Boolean(element.checked)))
  };
}

function createTextControl(element) {
  return {
    read: () => element.value,
    write: (value) => {
      element.value = value == null ? '' : String(value);
    },
    setDisabled: (disabled) => {
      element.disabled = Boolean(disabled);
    },
    listen: (notify) => {
      element.addEventListener('change', () => notify(element.value));
      if (element.dataset.live === 'true') element.addEventListener('input', () => notify(element.value));
    }
  };
}

function createNumberControl(element) {
  const read = () => {
    if (element.value === '') return null;
    return Number.isNaN(element.valueAsNumber) ? element.value : element.valueAsNumber;
  };
  return {
    read,
    write: (value) => {
      element.value = value == null ? '' : String(value);
    },
    setDisabled: (disabled) => {
      element.disabled = Boolean(disabled);
    },
    listen: (notify) => {
      element.addEventListener('change', () => notify(read()));
      if (element.dataset.live === 'true') element.addEventListener('input', () => notify(read()));
    }
  };
}

function createSelectControl(element, multiple) {
  const read = () => (multiple ? Array.from(element.selectedOptions, (option) => option.value) : element.value);

  return {
    read,
    write: (value) => {
      if (multiple) {
        const selected = new Set((Array.isArray(value) ? value : value == null ? [] : [value]).map(String));
        for (const option of element.options) option.selected = selected.has(option.value);
      } else {
        element.value = value == null ? '' : String(value);
      }
    },
    setOptions: (options) => {
      const previous = multiple ? null : element.value;
      element.replaceChildren();
      for (const option of normalizeOptions(options)) {
        const node = document.createElement('option');
        node.value = option.value;
        node.textContent = option.label;
        element.append(node);
      }
      if (!multiple && previous && Array.from(element.options).some((option) => option.value === previous)) element.value = previous;
    },
    setDisabled: (disabled) => {
      element.disabled = Boolean(disabled);
    },
    listen: (notify) => element.addEventListener('change', () => notify(read()))
  };
}

function createRadioControl(container) {
  const inputs = Array.from(container.querySelectorAll('input[type="radio"]'));
  if (inputs.length === 0) throw new Error('Radio control containers must contain at least one radio input.');

  return {
    read: () => inputs.find((input) => input.checked)?.value ?? '',
    write: (value) => {
      const selected = value == null ? '' : String(value);
      for (const input of inputs) input.checked = input.value === selected;
    },
    setDisabled: (disabled) => {
      for (const input of inputs) input.disabled = Boolean(disabled);
    },
    listen: (notify) => {
      for (const input of inputs) {
        input.addEventListener('change', () => {
          if (input.checked) notify(input.value);
        });
      }
    }
  };
}

function createListboxControl(container) {
  const select = document.createElement('select');
  select.multiple = true;
  select.size = Number(container.dataset.size) || 6;
  select.className = 'listbox-items';
  select.setAttribute('aria-label', container.dataset.bind || 'List');

  const actions = document.createElement('div');
  actions.className = 'listbox-actions';

  const input = document.createElement('input');
  input.type = 'text';
  input.className = 'listbox-input';
  input.placeholder = container.dataset.placeholder || 'New item';
  if (container.dataset.maxLength) input.maxLength = Number(container.dataset.maxLength);

  const addButton = document.createElement('button');
  addButton.type = 'button';
  addButton.textContent = container.dataset.addLabel || 'Add';

  const removeButton = document.createElement('button');
  removeButton.type = 'button';
  removeButton.textContent = container.dataset.removeLabel || 'Remove';

  actions.append(input, addButton, removeButton);
  container.replaceChildren(select, actions);

  const unique = container.dataset.allowDuplicates !== 'true';
  let notify = () => {};

  const read = () => Array.from(select.options, (option) => option.value);

  const write = (value) => {
    const values = Array.isArray(value) ? value : value == null ? [] : [value];
    select.replaceChildren();
    for (const item of values) {
      if (item == null) continue;
      const text = String(item);
      const option = document.createElement('option');
      option.value = text;
      option.textContent = text;
      select.append(option);
    }
  };

  const addItem = () => {
    const text = input.value.trim();
    if (!text || (unique && read().includes(text))) {
      if (text) input.value = '';
      return;
    }

    const option = document.createElement('option');
    option.value = text;
    option.textContent = text;
    select.append(option);
    input.value = '';
    notify(read());
  };

  const removeSelected = () => {
    const selected = Array.from(select.selectedOptions);
    if (selected.length === 0) return;
    for (const option of selected) option.remove();
    notify(read());
  };

  addButton.addEventListener('click', addItem);
  removeButton.addEventListener('click', removeSelected);
  input.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      addItem();
    }
  });

  return {
    read,
    write,
    setDisabled: (disabled) => {
      const value = Boolean(disabled);
      select.disabled = value;
      input.disabled = value;
      addButton.disabled = value;
      removeButton.disabled = value;
    },
    listen: (listener) => {
      notify = listener;
    }
  };
}

function createControl(element, root) {
  if (element.dataset.control === 'radio') return createRadioControl(element);

  if (element.dataset.control === 'listbox') return createListboxControl(element);

  const tag = element.tagName.toLowerCase();
  if (tag === 'select') return createSelectControl(element, element.multiple);

  if (tag === 'input') {
    const type = (element.type || 'text').toLowerCase();
    if (type === 'checkbox') return createCheckboxControl(element);
    if (type === 'number' || type === 'range') return createNumberControl(element);
    if (type === 'text' || type === 'password' || type === 'search' || type === 'hidden' || type === 'email' || type === 'url' || type === 'tel') return createTextControl(element);
  }

  if (tag === 'textarea') return createTextControl(element);

  throw new Error(`Unsupported control for data-bind "${element.dataset.bind}". Use data-control="radio" or "listbox" where needed.`);
}

export function bindControls(root, options = {}) {
  if (!root || typeof root.querySelectorAll !== 'function') throw new Error('bindControls requires a root element.');

  const elements = [];
  if (typeof root.matches === 'function' && root.matches('[data-bind]')) elements.push(root);
  elements.push(...root.querySelectorAll('[data-bind]'));

  const bindings = new Map();
  for (const element of elements) {
    const name = (element.dataset.bind || '').trim();
    if (!name) continue;
    if (bindings.has(name)) throw new Error(`Duplicate data-bind "${name}".`);
    bindings.set(name, { name, binding: createControl(element, root) });
  }

  const handlers = new Set();
  if (typeof options.onChange === 'function') handlers.add(options.onChange);

  const values = () => {
    const model = {};
    for (const [name, entry] of bindings) setPath(model, name, entry.binding.read());
    return model;
  };

  const notify = (name, value) => {
    const change = { name, value, values: values() };
    for (const handler of handlers) handler(change);
  };

  for (const [name, entry] of bindings) entry.binding.listen((value) => notify(name, value));

  return {
    values,
    setValues(model) {
      if (model == null) return;
      for (const [name, entry] of bindings) entry.binding.write(getPath(model, name));
    },
    getValue(name) {
      const entry = bindings.get(name);
      if (!entry) throw new Error(`Unknown control binding "${name}".`);
      return entry.binding.read();
    },
    setValue(name, value) {
      const entry = bindings.get(name);
      if (!entry) throw new Error(`Unknown control binding "${name}".`);
      entry.binding.write(value);
    },
    setOptions(name, controlOptions) {
      const entry = bindings.get(name);
      if (!entry) throw new Error(`Unknown control binding "${name}".`);
      if (typeof entry.binding.setOptions !== 'function') throw new Error(`Control binding "${name}" does not support options.`);
      entry.binding.setOptions(controlOptions);
    },
    setDisabled(nameOrDisabled, maybeDisabled) {
      if (typeof nameOrDisabled === 'string') {
        const entry = bindings.get(nameOrDisabled);
        if (!entry) throw new Error(`Unknown control binding "${nameOrDisabled}".`);
        entry.binding.setDisabled(typeof maybeDisabled === 'function' ? maybeDisabled(nameOrDisabled) : maybeDisabled);
        return;
      }

      for (const [name, entry] of bindings) {
        const disabled = typeof nameOrDisabled === 'function' ? nameOrDisabled(name) : nameOrDisabled;
        entry.binding.setDisabled(Boolean(disabled));
      }
    },
    onChange(handler) {
      handlers.add(handler);
      return () => handlers.delete(handler);
    }
  };
}
