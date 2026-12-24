export const limits = Object.freeze({
  html: 2 * 1024 * 1024,
  nodes: 512,
  attributes: 48,
  depth: 24,
  text: 64 * 1024,
  storage: 8192,
  draws: 256,
  timers: 32,
  images: 8,
  imagePixels: 1024 * 1024,
  canvases: 4,
  canvasPixels: 1024 * 576,
});
export const elements = new Set((
  'main section article header footer nav div span p h1 h2 h3 h4 ul ol li strong em b i small pre code br hr ' +
  'button label form input textarea select option canvas img a table caption thead tbody tfoot tr th td dl dt dd '
  + 'figure figcaption blockquote mark progress meter'
).split(' '));
export const attributes = new Set([
  'id', 'class', 'style', 'title', 'alt', 'href', 'width', 'height', 'placeholder',
  'type', 'value', 'name', 'disabled', 'checked', 'selected', 'maxlength',
  'hidden', 'scope', 'colspan', 'rowspan', 'min', 'max', 'step', 'aria-label', 'aria-live', 'aria-pressed',
]);
export const guestAttribute = name => typeof name === 'string' &&
  (attributes.has(name) || /^data-[a-z][a-z0-9-]{0,40}$/.test(name));
export const drawArity = Object.freeze({
  fillRect: 4, clearRect: 4, strokeRect: 4, beginPath: 0, closePath: 0, moveTo: 2,
  lineTo: 2, rect: 4, quadraticCurveTo: 4, bezierCurveTo: 6, arc: 6, ellipse: 8, fill: 0, stroke: 0,
  fillText: 3, strokeText: 3,
});
export const address = value => typeof value === 'string' &&
  !/\s/.test(value) &&
  (/^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.dl$/.test(value) ||
   /^[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?\.sites\.dl$/.test(value));
export const color = value => typeof value === 'string' &&
  /^(?:#[\da-f]{3,4}|#[\da-f]{6}|#[\da-f]{8}|black|white|red|green|blue|gray|yellow|orange|purple|transparent|navy|teal)$/i.test(value);
export const font = value => typeof value === 'string' &&
  /^(?:[89]|[1-5]\d|6[0-4])px (?:sans-serif|serif|monospace)$/.test(value);
const styles = new Map([
  ...['color', 'background-color', 'border-color'].map(property => [property, color]),
  ...['width', 'height', 'min-width', 'min-height', 'max-width', 'max-height', 'gap', 'padding',
    'padding-top', 'padding-bottom', 'padding-left', 'padding-right', 'margin', 'margin-top',
    'margin-bottom', 'margin-left', 'margin-right', 'border-width', 'border-radius', 'font-size',
    'line-height'].map(property => [property, value => /^(?:0|(?:\d|[1-9]\d|[1-5]\d\d)px|(?:\d|[1-9]\d|100)%|auto)$/.test(value)]),
  ['display', value => /^(?:block|inline|inline-block|flex|grid|inline-grid|none)$/.test(value)],
  ['flex-direction', value => /^(?:row|column|row-reverse|column-reverse)$/.test(value)],
  ['flex-wrap', value => /^(?:wrap|nowrap)$/.test(value)],
  ['justify-content', value => /^(?:start|end|center|space-between|space-around)$/.test(value)],
  ['align-items', value => /^(?:start|end|center|stretch)$/.test(value)],
  ['text-align', value => /^(?:left|right|center|justify)$/.test(value)],
  ['font-weight', value => /^(?:normal|bold|[1-9]00)$/.test(value)],
  ['font-style', value => /^(?:normal|italic)$/.test(value)],
  ['font-family', value => /^(?:sans-serif|serif|monospace)$/.test(value)],
  ['border-style', value => /^(?:solid|dashed|dotted|none)$/.test(value)],
  ['white-space', value => /^(?:normal|pre|pre-wrap)$/.test(value)],
  ['overflow', value => /^(?:hidden|clip|auto|visible)$/.test(value)],
  ['text-overflow', value => /^(?:ellipsis|clip)$/.test(value)],
  ['overflow-wrap', value => /^(?:anywhere|break-word|normal)$/.test(value)],
  ['box-sizing', value => /^(?:border-box|content-box)$/.test(value)],
  ['object-fit', value => /^(?:contain|cover|fill|scale-down)$/.test(value)],
  ['opacity', value => /^(?:0|1|0?\.\d{1,2}|1\.0{1,2})$/.test(value)],
  ['aspect-ratio', value => /^(?:[1-9]\d?)(?:\s*\/\s*[1-9]\d?)?$/.test(value)],
  ['flex-grow', value => /^[0-6]$/.test(value)],
  ['flex-shrink', value => /^[0-6]$/.test(value)],
  ['align-self', value => /^(?:auto|start|end|center|stretch)$/.test(value)],
  ['row-gap', value => /^(?:0|[1-9]\d?px)$/.test(value)],
  ['column-gap', value => /^(?:0|[1-9]\d?px)$/.test(value)],
  ['grid-template-columns', value => /^(?:(?:[1-6]fr|auto)(?:\s+(?:[1-6]fr|auto)){0,5}|repeat\([1-6],\s*(?:1fr|minmax\(0,\s*1fr\))\))$/.test(value)],
  ['grid-column', value => /^span [1-6]$/.test(value)],
  ['text-decoration', value => /^(?:none|underline|line-through)$/.test(value)],
]);

export function declarations(text) {
  const valid = [];
  if (typeof text !== 'string' || text.length > 4096) return valid;
  for (const declaration of text.split(';')) {
    const colon = declaration.indexOf(':');
    if (colon < 0) continue;
    const property = declaration.slice(0, colon).trim().toLowerCase();
    const value = declaration.slice(colon + 1).trim();
    if (styles.get(property)?.(value)) valid.push([property, value]);
  }
  return valid;
}

export function selectors(value) {
  if (typeof value !== 'string' || value.length > 256) return [];
  const parsed = [];
  const branches = value.split(',');
  if (branches.length > 8) return [];
  for (const branch of branches) {
    const parts = [];
    let direct = false;
    for (const token of branch.replace(/\s*>\s*/g, ' > ').trim().split(/\s+/)) {
      if (token === '>') {
        if (!parts.length || direct) return [];
        direct = true;
        continue;
      }
      const match = /^(\*|[a-z][a-z0-9]*)?((?:[.#][a-z_][\w-]{0,39}){0,4})$/i.exec(token);
      if (!token || !match || parts.length >= 4) return [];
      let id = '';
      const classes = [];
      for (const filter of match[2].match(/[.#][\w-]+/g) || []) {
        if (filter[0] === '.') classes.push(filter.slice(1));
        else if (id) return [];
        else id = filter.slice(1);
      }
      parts.push({ tag: match[1]?.toLowerCase() || '', id, classes, direct });
      direct = false;
    }
    if (direct || !parts.length) return [];
    parsed.push(parts);
  }
  return parsed;
}

export function matchesSelector(path, parts) {
  let candidates = [true];
  for (let partIndex = parts.length - 1; partIndex >= 0; partIndex--) {
    const part = parts[partIndex];
    const previous = candidates;
    candidates = [];
    const starting = partIndex === parts.length - 1;
    let descendant = false;
    let matched = false;
    for (let depth = 0; depth < (starting ? 1 : path.length); depth++) {
      descendant ||= !!previous[depth - 1];
      const linked = starting || (parts[partIndex + 1].direct ? previous[depth - 1] : descendant);
      const node = path[depth];
      const match = !!linked && !!node && (!part.tag || part.tag === '*' || part.tag === node.tag) &&
        (!part.id || part.id === node.id) && part.classes.every(value => node.classes.includes(value));
      candidates.push(match);
      matched ||= match;
    }
    if (!matched) return false;
  }
  return true;
}

export function stylesheet(text) {
  const rules = [];
  if (typeof text !== 'string' || text.length > 8192) return rules;
  const fragments = text.replace(/\/\*[\s\S]*?\*\//g, '').split('}');
  for (const fragment of fragments.slice(0, 64)) {
    const pieces = fragment.split('{');
    if (pieces.length !== 2) continue;
    const [selector, contents] = pieces;
    const properties = declarations(contents);
    if (properties.length) for (const parts of selectors(selector)) rules.push([parts, properties]);
  }
  return rules;
}

export function storage(value) {
  if (typeof value !== 'string' || new TextEncoder().encode(value).length > limits.storage) return null;
  try {
    const parsed = JSON.parse(value);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return null;
    return Object.values(parsed).every(item => typeof item === 'string') ? parsed : null;
  } catch {
    return null;
  }
}


