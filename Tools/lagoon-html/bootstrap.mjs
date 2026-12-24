export function bootstrap(children, saved, limits, allowedTags, allowedAttributes, drawArity, selectors, matchesSelector) {
  'use strict';
  const global = globalThis;
  const define = Object.defineProperty;
  const stringify = JSON.stringify;
  const parse = JSON.parse;
  const finite = Number.isFinite;
  const integer = Number.isInteger;
  const abs = Math.abs;
  const keys = Object.keys;
  const create = Object.create;
  const bareArray = (...values) => Object.setPrototypeOf(values, null);
  const push = Function.prototype.call.bind(Array.prototype.push);
  const string = String;
  const upper = Function.prototype.call.bind(String.prototype.toUpperCase);
  const lower = Function.prototype.call.bind(String.prototype.toLowerCase);
  const includes = Function.prototype.call.bind(Array.prototype.includes);
  const mapGet = Function.prototype.call.bind(Map.prototype.get);
  const mapSet = Function.prototype.call.bind(Map.prototype.set);
  const mapDelete = Function.prototype.call.bind(Map.prototype.delete);
  const nodes = new Map();
  const records = new WeakMap();
  const record = Function.prototype.call.bind(WeakMap.prototype.get);
  const remember = Function.prototype.call.bind(WeakMap.prototype.set);
  const timers = new Map();
  const storageData = create(null);
  const original = parse(saved);
  for (const key of keys(original)) storageData[key] = original[key];
  let nextNode = 0;
  let nextTimer = 0;
  let time = 0;
  let dirty = true;
  let currentSave = saved;
  let pendingSave = false;
  let draws = bareArray();
  let notes = bareArray();
  let canvasCount = 0;
  const stringValue = (value, limit) => {
    const result = string(value);
    if (result.length > limit) throw RangeError('Value too long');
    return result;
  };

  function canvas(node) {
    const identity = () => bareArray(1, 0, 0, 1, 0, 0);
    const stack = [];
    let state = { fillStyle: '#000000', strokeStyle: '#000000', lineWidth: 1, font: '12px sans-serif',
      alpha: 1, align: 'start', baseline: 'alphabetic', cap: 'butt', join: 'miter', matrix: identity() };
    const ctx = {
      get fillStyle() { return state.fillStyle; },
      set fillStyle(value) { state.fillStyle = stringValue(value, 16); },
      get strokeStyle() { return state.strokeStyle; },
      set strokeStyle(value) { state.strokeStyle = stringValue(value, 16); },
      get lineWidth() { return state.lineWidth; },
      set lineWidth(value) { if (finite(value) && value >= 1 && value <= 32) state.lineWidth = value; },
      get font() { return state.font; },
      set font(value) { state.font = stringValue(value, 24); },
      get globalAlpha() { return state.alpha; },
      set globalAlpha(value) { if (finite(value) && value >= 0 && value <= 1) state.alpha = value; },
      get textAlign() { return state.align; },
      set textAlign(value) { if (includes(['start', 'end', 'left', 'right', 'center'], value)) state.align = value; },
      get textBaseline() { return state.baseline; },
      set textBaseline(value) { if (includes(['top', 'hanging', 'middle', 'alphabetic', 'ideographic', 'bottom'], value)) state.baseline = value; },
      get lineCap() { return state.cap; },
      set lineCap(value) { if (includes(['butt', 'round', 'square'], value)) state.cap = value; },
      get lineJoin() { return state.join; },
      set lineJoin(value) { if (includes(['miter', 'round', 'bevel'], value)) state.join = value; },
      setTransform(a, b, c, d, x, y) {
        if (![a, b, c, d].every(value => finite(value) && abs(value) <= 8) ||
            ![x, y].every(value => finite(value) && abs(value) <= 4096)) throw RangeError('Invalid Canvas transform');
        state.matrix = bareArray(a, b, c, d, x, y);
      },
      resetTransform() { state.matrix = identity(); },
      save() {
        if (stack.length >= 8) throw RangeError('Too many Canvas save levels');
        push(stack, { ...state });
      },
      restore() {
        if (!stack.length) return;
        const index = stack.length - 1;
        state = stack[index];
        stack.length = index;
      },
    };
    for (const method of keys(drawArity)) {
      define(ctx, method, { value(...args) {
        const optional = method === 'arc' || method === 'ellipse';
        if (args.length < drawArity[method] - (optional ? 1 : 0)) return;
        if (draws.length >= limits.draws) throw RangeError('Too many Canvas operations');
        const values = bareArray();
        for (let index = 0; index < drawArity[method]; index++) {
          const argument = args[index];
          if (index === 0 && (method === 'fillText' || method === 'strokeText')) {
            push(values, stringValue(argument, 256));
          } else if (optional && index === drawArity[method] - 1) {
            push(values, !!argument);
          } else {
            const radius = optional && (index === 2 || method === 'ellipse' && index === 3);
            if (!finite(argument) || abs(argument) > 4096 || radius && argument < 0)
              throw RangeError('Invalid Canvas coordinate');
            push(values, argument);
          }
        }
        push(draws, bareArray(node.key, method, state.fillStyle, state.strokeStyle, state.lineWidth, state.font, values,
          bareArray(state.alpha, state.align, state.baseline, state.cap, state.join, state.matrix)));
      } });
    }
    return ctx;
  }

  const dataName = name => /^data-[a-z][a-z0-9-]{0,40}$/.test(name);
  const attrAllowed = name => includes(allowedAttributes, name) || dataName(name);
  const classes = node => (node.attrs.class || '').split(/\s+/).filter(Boolean);
  function path(node) {
    const result = [];
    for (let current = node; current && result.length <= limits.depth; current = current.parent)
      push(result, { tag: current.tag, id: current.attrs.id || '', classes: classes(current) });
    return result;
  }
  const matches = (node, patterns) => node.tag !== '#text' && patterns.some(pattern => matchesSelector(path(node), pattern));
  function select(node, patterns, list, first) {
    if (!patterns.length) return;
    for (const child of node.list) {
      if (matches(child, patterns)) push(list, child.api);
      if (first && list.length) return;
      select(child, patterns, list, first);
      if (first && list.length) return;
    }
  }

  function detach(node) {
    if (!node.parent) return;
    const siblings = node.parent.list;
    siblings.splice(siblings.indexOf(node), 1);
    node.parent = null;
    dirty = true;
  }

  function validateChild(parent, child) {
    if (!child || parent.tag === '#text' || child === body) throw TypeError('Invalid child');
    for (let ancestor = parent; ancestor; ancestor = ancestor.parent) {
      if (ancestor === child) throw TypeError('Circular markup');
    }
    return child;
  }

  function insert(parent, child, before = null) {
    if (child === before) return;
    detach(child);
    const index = before === null ? parent.list.length : parent.list.indexOf(before);
    child.parent = parent;
    parent.list.splice(index, 0, child);
    dirty = true;
  }

  function entryFor(parent, value) {
    if (typeof value !== 'string') return validateChild(parent, record(records, value));
    const entry = nodeFor('#text');
    entry.text = stringValue(value, limits.text);
    return validateChild(parent, entry);
  }

  const handlers = node => node.handlers;
  function nodeFor(tag, pairs = [], asset = -1) {
    if (++nextNode > limits.nodes) throw RangeError('Too many created elements');
    if (tag === 'canvas' && ++canvasCount > limits.canvases) throw RangeError('Too many canvas elements');
    const attrs = create(null);
    for (const [key, value] of pairs) attrs[key] = value;
    const node = {
      key: nextNode, tag, asset, attrs, value: attrs.value || '', valueDirty: false, checked: 'checked' in attrs,
      checkedDirty: false, text: '', list: [], parent: null, handlers: create(null), context: null, api: null,
    };
    const api = {
      get tagName() { return upper(node.tag); },
      get parentNode() { return node.parent?.api ?? null; },
      get children() { return node.list.filter(child => child.tag !== '#text').map(child => child.api); },
      get firstChild() { return node.list[0]?.api ?? null; },
      get lastChild() { return node.list[node.list.length - 1]?.api ?? null; },
      get firstElementChild() { return this.children[0] ?? null; },
      get lastElementChild() { const children = this.children; return children[children.length - 1] ?? null; },
      get childElementCount() { return this.children.length; },
      get nextElementSibling() {
        const siblings = node.parent?.list;
        if (!siblings) return null;
        for (let i = siblings.indexOf(node) + 1; i < siblings.length; i++)
          if (siblings[i].tag !== '#text') return siblings[i].api;
        return null;
      },
      get textContent() {
        return node.tag === '#text' ? node.text : node.text + node.list.map(child => child.api.textContent).join('');
      },
      set textContent(value) {
        const text = stringValue(value, limits.text);
        if (node.tag === '#text') node.text = text;
        else {
          for (const child of node.list) child.parent = null;
          node.list = [];
          // Text content is stored on the element and rendered as an inert text node.
          node.text = text;
        }
        dirty = true;
      },
      get value() { return node.value; },
      set value(value) { node.value = stringValue(value, 2048); node.valueDirty = true; dirty = true; },
      get checked() { return node.checked; },
      set checked(value) { node.checked = !!value; node.checkedDirty = true; dirty = true; },
      get hidden() { return 'hidden' in attrs; },
      set hidden(value) { if (value) api.setAttribute('hidden', ''); else api.removeAttribute('hidden'); },
      get id() { return attrs.id || ''; },
      set id(value) { api.setAttribute('id', value); },
      get className() { return attrs.class || ''; },
      set className(value) { api.setAttribute('class', value); },
      get width() { return Number(attrs.width || 300); },
      set width(value) { api.setAttribute('width', value); },
      get height() { return Number(attrs.height || 150); },
      set height(value) { api.setAttribute('height', value); },
      getAttribute(name) { return attrs[lower(string(name))] ?? null; },
      hasAttribute(name) { return lower(string(name)) in attrs; },
      setAttribute(name, value) {
        const key = lower(string(name));
        if (!attrAllowed(key)) return;
        if (!(key in attrs) && keys(attrs).length >= limits.attributes) throw RangeError('Too many attributes');
        attrs[key] = stringValue(value, 4096);
        if (key === 'value') { node.value = attrs.value; node.valueDirty = true; }
        if (key === 'checked') { node.checked = true; node.checkedDirty = true; }
        dirty = true;
      },
      removeAttribute(name) {
        const key = lower(string(name));
        delete attrs[key];
        if (key === 'checked') { node.checked = false; node.checkedDirty = true; }
        dirty = true;
      },
      appendChild(child) {
        insert(node, validateChild(node, record(records, child)));
        return child;
      },
      insertBefore(child, reference) {
        const before = reference == null ? null : record(records, reference);
        if (reference != null && before?.parent !== node) throw TypeError('Invalid reference child');
        insert(node, validateChild(node, record(records, child)), before);
        return child;
      },
      append(...values) {
        for (const entry of values.map(value => entryFor(node, value))) insert(node, entry);
      },
      prepend(...values) {
        const entries = values.map(value => entryFor(node, value));
        if (entries.length && node.text) {
          const text = entryFor(node, node.text);
          node.text = '';
          insert(node, text, node.list[0] ?? null);
        }
        for (let i = entries.length - 1; i >= 0; i--) insert(node, entries[i], node.list[0] ?? null);
      },
      replaceChildren(...values) {
        const entries = values.map(value => entryFor(node, value));
        api.textContent = '';
        for (const entry of entries) insert(node, entry);
      },
      removeChild(child) {
        const entry = record(records, child);
        if (entry?.parent !== node) throw TypeError('Invalid child');
        detach(entry);
        return child;
      },
      remove() { detach(node); },
      querySelector(value) {
        const list = [];
        select(node, selectors(value), list, true);
        return list[0] ?? null;
      },
      querySelectorAll(value) {
        const list = [];
        select(node, selectors(value), list, false);
        return list;
      },
      matches(value) { return matches(node, selectors(value)); },
      closest(value) {
        const patterns = selectors(value);
        for (let candidate = node; candidate; candidate = candidate.parent)
          if (matches(candidate, patterns)) return candidate.api;
        return null;
      },
      getContext(type) { return tag === 'canvas' && type === '2d' ? (node.context ??= canvas(node)) : null; },
      addEventListener(type, callback) {
        if (typeof callback !== 'function') return;
        const listener = handlers(node)[stringValue(type, 32)] ??= [];
        if (listener.length >= 16) throw RangeError('Too many event listeners');
        if (!includes(listener, callback)) push(listener, callback);
      },
      removeEventListener(type, callback) {
        const listener = handlers(node)[stringValue(type, 32)];
        const index = listener?.indexOf(callback) ?? -1;
        if (index >= 0) listener.splice(index, 1);
      },
    };
    function styleEntries() {
      return (attrs.style || '').split(';').map(item => item.split(':')).filter(pair => pair.length === 2);
    }
    const styleName = name => lower(stringValue(name, 48)).trim();
    function removeStyle(name) {
      const property = styleName(name);
      const kept = [];
      let removed = '';
      for (const pair of styleEntries()) {
        if (lower(pair[0]).trim() === property) removed = pair[1].trim();
        else push(kept, pair.join(':'));
      }
      return [removed, kept];
    }
    define(api, 'style', { value: {
      getPropertyValue(name) { return removeStyle(name)[0]; },
      removeProperty(name) {
        const [removed, kept] = removeStyle(name);
        api.setAttribute('style', kept.join(';'));
        return removed;
      },
      setProperty(name, value) {
        const prop = styleName(name);
        const setting = stringValue(value, 128).trim();
        if (!/^[a-z][a-z-]+$/.test(prop) || /[;{}]/.test(setting)) return;
        const [, kept] = removeStyle(prop);
        if (setting) push(kept, prop + ':' + setting);
        api.setAttribute('style', kept.join(';'));
      },
    } });
    function token(value) {
      const name = stringValue(value, 48);
      if (!name || /\s/.test(name)) throw TypeError('Invalid class token');
      return name;
    }
    define(api, 'classList', { value: {
      contains(value) { return classes(node).includes(token(value)); },
      add(...values) { api.className = [...new Set(classes(node).concat(values.map(token)))].join(' '); },
      remove(...values) {
        const tokens = values.map(token);
        api.className = classes(node).filter(value => !tokens.includes(value)).join(' ');
      },
      toggle(value, forced) {
        const name = token(value);
        const current = classes(node);
        const present = current.includes(name);
        const enabled = forced === undefined ? !present : !!forced;
        if (enabled === present) return enabled;
        api.className = (enabled ? [...current, name] : current.filter(value => value !== name)).join(' ');
        return enabled;
      },
    } });
    node.api = api;
    mapSet(nodes, node.key, node);
    remember(records, api, node);
    return node;
  }

  const body = nodeFor('main');
  function mount(parent, items) {
    for (const [tag, data, nested, asset] of items) {
      const child = nodeFor(tag, tag === '#text' ? [] : data, asset);
      child.parent = parent;
      push(parent.list, child);
      if (tag === '#text') child.text = data;
      else mount(child, nested);
    }
  }
  mount(body, children);
  function find(node, id) {
    if (node.attrs.id === id) return node.api;
    for (const child of node.list) {
      const result = find(child, id);
      if (result) return result;
    }
    return null;
  }

  function utf8Length(value) {
    let bytes = 0;
    for (let index = 0; index < value.length; index++) {
      const unit = value.charCodeAt(index);
      if (unit < 0x80) bytes++;
      else if (unit < 0x800) bytes += 2;
      else if (unit >= 0xd800 && unit <= 0xdbff && value.charCodeAt(index + 1) >= 0xdc00 &&
               value.charCodeAt(index + 1) <= 0xdfff) { bytes += 4; index++; }
      else bytes += 3;
    }
    return bytes;
  }

  function store(key, value) {
    const prior = storageData[key];
    if (value === undefined) delete storageData[key];
    else storageData[key] = value;
    const next = stringify(storageData);
    if (utf8Length(next) > limits.storage) {
      if (prior === undefined) delete storageData[key];
      else storageData[key] = prior;
      throw RangeError('localStorage quota exceeded');
    }
    if (currentSave !== next) { currentSave = next; pendingSave = true; }
  }

  const storage = {
    get length() { return keys(storageData).length; },
    key(index) { return keys(storageData)[index] ?? null; },
    getItem(key) { return storageData[string(key)] ?? null; },
    setItem(key, value) { store(stringValue(key, 1024), stringValue(value, limits.storage)); },
    removeItem(key) { store(string(key), undefined); },
    clear() {
      for (const key of keys(storageData)) delete storageData[key];
      if (currentSave !== '{}') { currentSave = '{}'; pendingSave = true; }
    },
  };
  const dom = {
    body: body.api,
    getElementById(id) { return find(body, string(id)); },
    querySelector(value) { return body.api.matches(value) ? body.api : body.api.querySelector(value); },
    querySelectorAll(value) {
      const result = body.api.querySelectorAll(value);
      if (body.api.matches(value)) result.unshift(body.api);
      return result;
    },
    createElement(tag) {
      tag = lower(string(tag));
      if (!includes(allowedTags, tag)) throw TypeError('Unsupported element');
      return nodeFor(tag).api;
    },
    createTextNode(value) {
      const node = nodeFor('#text');
      node.text = stringValue(value, limits.text);
      return node.api;
    },
    addEventListener: body.api.addEventListener,
    removeEventListener: body.api.removeEventListener,
  };

  function schedule(callback, delay, repeat, animation = false) {
    if (typeof callback !== 'function' || timers.size >= limits.timers) throw RangeError('Invalid timer');
    const interval = finite(delay) && delay > 33 ? Math.min(delay, 60000) : 33;
    const id = ++nextTimer;
    mapSet(timers, id, { callback, next: time + interval, interval, repeat, animation });
    return id;
  }
  const cancel = id => mapDelete(timers, id);
  const api = {
    window: global, document: dom, localStorage: storage,
    setTimeout: (callback, delay) => schedule(callback, delay, false),
    setInterval: (callback, delay) => schedule(callback, delay, true),
    clearTimeout: cancel, clearInterval: cancel,
    requestAnimationFrame: callback => schedule(callback, 33, false, true),
    cancelAnimationFrame: cancel,
    addEventListener: dom.addEventListener, removeEventListener: dom.removeEventListener,
    performance: { now: () => time },
    lagoonSound: {
      play(frequency, seconds = 0.1, volume = 0.15) {
        if (notes.length < 4 && finite(frequency) && frequency >= 80 && frequency <= 1600 &&
          finite(seconds) && seconds >= 0.02 && seconds <= 0.35 && finite(volume) &&
          volume >= 0 && volume <= 1) push(notes, bareArray(frequency, seconds, volume));
      },
    },
  };
  for (const name of keys(api)) define(global, name, { value: api[name] });

  function dispatch(input) {
    const node = mapGet(nodes, input.id) ?? body;
    if (typeof input.value === 'string') node.value = input.value;
    if (typeof input.checked === 'boolean') node.checked = input.checked;
    let stopped = false;
    const event = {
      type: input.type, target: node.api, currentTarget: null,
      key: input.key, code: input.code, repeat: input.repeat,
      offsetX: input.x, offsetY: input.y, button: input.button,
      pointerId: input.pointerId, pointerType: input.pointerType, buttons: input.buttons,
      defaultPrevented: false,
      preventDefault() { this.defaultPrevented = true; },
      stopPropagation() { stopped = true; },
    };
    for (let parent = node; parent && !stopped; parent = parent.parent) {
      event.currentTarget = parent.api;
      const handler = parent.api['on' + input.type];
      if (typeof handler === 'function') handler.call(parent.api, event);
      const listeners = parent.handlers[input.type];
      if (listeners) for (const callback of listeners.slice()) callback.call(parent.api, event);
    }
  }

  function snapshot(node, depth, budget) {
    if (depth > limits.depth) throw RangeError('Markup is too deeply nested');
    budget.used += node.text.length;
    const attrs = bareArray();
    for (const key of keys(node.attrs)) {
      budget.used += node.attrs[key].length;
      push(attrs, bareArray(key, node.attrs[key]));
    }
    if (budget.used > limits.text) throw RangeError('Markup exceeds text budget');
    const nested = bareArray();
    for (const child of node.list) push(nested, snapshot(child, depth + 1, budget));
    return bareArray(node.key, node.tag, attrs, node.text, nested, node.asset,
      node.valueDirty ? node.value : null, node.checkedDirty ? node.checked : null);
  }

  return function step(delta, inputJson) {
    time += delta;
    const input = parse(inputJson);
    for (let index = 0; index < input.length; index++) dispatch(input[index]);
    for (const [id, timer] of [...timers]) {
      if (timer.next > time) continue;
      if (timer.repeat) timer.next = time + timer.interval;
      else mapDelete(timers, id);
      if (timer.animation) timer.callback(time);
      else timer.callback();
    }
    const output = stringify({
      __proto__: null, tree: dirty ? snapshot(body, 0, { used: 0 }) : null,
      draws, notes, active: timers.size > 0, save: pendingSave ? currentSave : null,
    });
    dirty = false;
    pendingSave = false;
    draws = bareArray();
    notes = bareArray();
    return output;
  };
}


