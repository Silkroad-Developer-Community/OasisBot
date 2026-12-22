import { api } from './api.js';
import { state, findSessionForProfile } from './state.js';
import { createIcon, createTextElement, refreshIcons, setMessage } from './ui/dom.js';
import { registerViewHandler } from './views/navigation.js';

const viewNav = document.getElementById('view-nav');
const main = document.querySelector('main');
const actions = document.getElementById('actions');
const instances = new Map();

function createContext(view, container) {
  return {
    view: {
      id: view.id,
      pluginId: view.pluginId,
      viewId: view.viewId,
      title: view.title
    },
    container,
    api,
    state,
    helpers: { createIcon, createTextElement, refreshIcons, setMessage },
    get profile() {
      return state.selectedProfile;
    },
    get session() {
      return findSessionForProfile(state.selectedProfile);
    }
  };
}

function injectStyles(view) {
  for (const href of view.styles || []) {
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = href;
    link.dataset.pluginView = view.id;
    document.head.append(link);
  }
}

function createSection(view) {
  const section = document.createElement('section');
  section.className = 'view';
  section.id = `view-${view.id}`;
  section.hidden = true;
  const container = document.createElement('div');
  container.className = 'plugin-view';
  container.dataset.pluginView = view.id;
  section.append(container);
  main.insertBefore(section, actions || null);
  return { section, container };
}

function createNavButton(view) {
  const button = document.createElement('button');
  button.type = 'button';
  button.dataset.view = view.id;
  button.title = view.title || view.id;
  button.setAttribute('aria-label', view.title || view.id);
  button.append(createIcon(view.icon || 'puzzle'));
  viewNav.append(button);
}

async function registerPluginView(view) {
  if (!view?.id || !view?.script) return;
  if (document.getElementById(`view-${view.id}`)) return;

  injectStyles(view);
  createNavButton(view);
  const { section, container } = createSection(view);
  const context = createContext(view, container);
  registerViewHandler(view.id, () => {
    void refreshPluginView(view.id);
  });

  try {
    const module = await import(view.script);
    const mount = (typeof module.mount === 'function' && module.mount) || (typeof module.default === 'function' && module.default) || (typeof module.default?.mount === 'function' && module.default.mount);
    if (typeof mount !== 'function') {
      throw new Error(`Plugin view '${view.id}' does not export mount(context).`);
    }
    const instance = (await mount(context)) || {};
    instances.set(view.id, { view, container, context, instance });
  } catch (error) {
    console.error(`Could not mount plugin view '${view.id}':`, error);
    container.replaceChildren(createTextElement('p', 'muted', `Plugin view '${view.title || view.id}' could not be loaded: ${error.message}`));
    instances.set(view.id, { view, container, context, instance: {} });
  }
}

export async function initManagerPlugins() {
  let response;
  try {
    response = await api('/v1/manager/plugins');
  } catch (error) {
    console.error('Could not load manager plugins:', error);
    return;
  }

  const views = [];
  for (const plugin of response?.plugins || []) {
    for (const view of plugin.views || []) views.push(view);
  }
  views.sort((left, right) => {
    const order = Number(left.order ?? 1000) - Number(right.order ?? 1000);
    if (order !== 0) return order;
    return String(left.title || left.id).localeCompare(String(right.title || right.id));
  });

  for (const view of views) await registerPluginView(view);
  refreshIcons();
}

export async function refreshPluginView(viewId) {
  const entry = instances.get(viewId);
  if (!entry) return;
  try {
    if (typeof entry.instance?.refresh === 'function') await entry.instance.refresh(entry.context);
  } catch (error) {
    console.error(`Could not refresh plugin view '${viewId}':`, error);
    setMessage(error.message || 'Plugin view refresh failed.');
  }
}
