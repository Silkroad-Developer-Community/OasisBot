function clampColor(value) {
  const number = Number(value);
  if (!Number.isFinite(number)) return 0;
  return Math.max(0, Math.min(255, Math.round(number)));
}

export function sm2Color(value) {  const parts = String(value || '')
    .split(',')
    .map((part) => part.trim());
  if (parts.length >= 3 && parts.slice(0, 3).every((part) => part !== '' && Number.isFinite(Number(part)))) {
    return `rgb(${clampColor(parts[0])}, ${clampColor(parts[1])}, ${clampColor(parts[2])})`;
  }
  return String(value || '');
}

export function parseSm2Attributes(text) {
  const attributes = {};
  const regex = /([a-zA-Z0-9_:-]+)\s*=\s*"([^"]*)"/g;
  let match;
  while ((match = regex.exec(String(text || '')))) attributes[match[1].toLowerCase()] = match[2];
  return attributes;
}

function appendPlainSm2Text(parent, text) {
  const normalized = String(text || '').replace(/\\n/g, '\n');
  const lines = normalized.split('\n');
  lines.forEach((line, index) => {
    if (index > 0) parent.append(document.createElement('br'));
    if (line) parent.append(document.createTextNode(line));
  });
}

function createSm2Element(tag, attributes) {
  switch (tag) {
    case 'br':
      return { element: document.createElement('br'), void: true };
    case 'p': {
      const element = document.createElement('p');
      element.className = 'sm2-p';
      const margin = Number(attributes.line_margin);
      if (Number.isFinite(margin) && margin > 0) element.style.marginTop = `${Math.min(margin, 64)}px`;
      if (attributes.align) element.style.textAlign = attributes.align;
      return { element };
    }
    case 'font': {
      const element = document.createElement('span');
      if (attributes.color) element.style.color = sm2Color(attributes.color);
      if (attributes.bgcolor) element.style.backgroundColor = sm2Color(attributes.bgcolor);
      const style = attributes.style || '';
      if (/bold/i.test(style)) element.style.fontWeight = '700';
      if (/italic/i.test(style)) element.style.fontStyle = 'italic';
      return { element };
    }
    case 'strong':
    case 'b':
      return { element: document.createElement('strong') };
    case 'center':
    case 'left':
    case 'right': {
      const element = document.createElement('div');
      element.style.textAlign = tag;
      return { element };
    }
    case 'table': {
      const element = document.createElement('table');
      element.className = 'sm2-table';
      if (attributes.width) element.style.width = attributes.width;
      return { element };
    }
    case 'tr':
      return { element: document.createElement('tr') };
    case 'td': {
      const element = document.createElement('td');
      if (attributes.width) element.style.width = attributes.width;
      if (attributes.align) element.style.textAlign = attributes.align;
      return { element };
    }
    case 'img': {
      const element = document.createElement('span');
      element.className = 'sm2-img-placeholder';
      element.textContent = '[image]';
      return { element, void: true };
    }
    case 'layer': {
      const element = document.createElement('div');
      element.className = 'sm2-layer';
      return { element };
    }
    default: {
      const element = document.createElement('div');
      if (tag === 'sml2') element.className = 'sm2-root';
      return { element };
    }
  }
}

export function renderSm2Text(parent, rawText) {
  const text = String(rawText || '');
  if (!text) return;
  if (!/<sml2[\s>]/i.test(text)) {
    appendPlainSm2Text(parent, text);
    return;
  }

  const stack = [{ tag: null, node: parent }];
  const current = () => stack[stack.length - 1].node;
  const tokenRegex = /<(\/?)([a-zA-Z0-9]+)([^>]*)>/g;
  let lastIndex = 0;
  let match;
  while ((match = tokenRegex.exec(text))) {
    appendPlainSm2Text(current(), text.slice(lastIndex, match.index));
    lastIndex = tokenRegex.lastIndex;
    const closing = match[1] === '/';
    const tag = match[2].toLowerCase();
    const attributeText = match[3] || '';
    if (closing) {
      for (let index = stack.length - 1; index > 0; index--) {
        if (stack[index].tag === tag) {
          stack.length = index;
          break;
        }
      }
      continue;
    }
    const attributes = parseSm2Attributes(attributeText);
    const created = createSm2Element(tag, attributes);
    current().append(created.element);
    const selfClosing = created.void || /\/\s*$/.test(attributeText);
    if (!selfClosing) stack.push({ tag, node: created.element });
  }
  appendPlainSm2Text(current(), text.slice(lastIndex));
}

