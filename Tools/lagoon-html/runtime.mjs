import { address, color, declarations, drawArity, elements, font, guestAttribute, limits, matchesSelector,
  storage, stylesheet } from './policy.mjs';

const workerUrl = new URL('guest-worker.js', document.currentScript.src).href;
const layout = new CSSStyleSheet();
layout.replaceSync(`
  :host { display: block; min-width: 0; min-height: 0; flex: 1; overflow: auto; contain: layout paint; }
  .surface { min-height: 100%; padding: 12px; box-sizing: border-box; overflow-wrap: anywhere; outline: none; }
  canvas, img { display: block; max-width: 100%; object-fit: contain; }
  canvas { touch-action: none; }
  /* The drawing buffer stays at its authored resolution. Only its CSS box
     changes, so hit testing continues to use the same canvas coordinates. */
  .surface.game { height: 100%; padding: 8px 12px; min-height: 146px; background: #101f30; color: #eef6ff; }
  .surface.game > main { height: 100%; container-type: size; }
  .surface.game > main > main {
    display: grid !important; height: 100%; gap: 5px 12px !important;
    grid-template-columns: minmax(0, 1fr) auto; grid-template-rows: auto auto minmax(0, 1fr);
  }
  .surface.game :is(h1, p) { margin: 0; align-self: center; line-height: 1.3; }
  .surface.game h1 { font-size: 17px; }
  .surface.game p:first-of-type { font-size: 13px; color: #b4cde1; grid-row: 2; }
  .surface.game p:last-of-type { grid-area: 1 / 2; text-align: right; font-size: 13px; }
  .surface.game button {
    grid-area: 2 / 2; justify-self: end; padding: 4px 10px; cursor: pointer;
    color: #b6eaff; background: #193550; border: 1px solid #39678c; border-radius: 5px;
  }
  .surface.game button:hover { color: white; background: #245174; }
  .surface.game canvas {
    grid-area: 3 / 1 / 4 / -1; place-self: center; min-width: 0; min-height: 0;
    width: auto; height: 100%; max-height: calc((100cqw - 2px) / var(--game-aspect));
    box-sizing: border-box;
  }
  @container (max-width: 490px) or (max-height: 290px) {
    .surface.game > main > main { grid-template-rows: auto minmax(0, 1fr); gap: 4px !important; }
    .surface.game :is(h1, p:first-of-type) { display: none; }
    .surface.game p:last-of-type { grid-area: 1 / 1; text-align: left; }
    .surface.game button { grid-area: 1 / 2; font-size: 12px; }
    .surface.game canvas { grid-row: 2; }
  }
  input, textarea, select, button { max-width: 100%; font: inherit; }
  a[role=link] { color: #479fea; text-decoration: underline; cursor: pointer; }
  :focus-visible { outline: 2px solid #479fea; outline-offset: 2px; }
`);
const acceptedInput = new Set([
  'click', 'mousemove', 'mousedown', 'mouseup', 'keydown', 'keyup', 'input', 'change', 'submit', 'focusout',
  'pointerdown', 'pointermove', 'pointerup', 'pointercancel',
]);
const canvasSegments = new Map([
  ['moveTo', 1], ['lineTo', 1], ['arc', 2], ['ellipse', 2], ['rect', 4], ['quadraticCurveTo', 1],
  ['bezierCurveTo', 1], ['closePath', 1],
]);

function bounded(value, max) {
  return typeof value === 'string' ? value.slice(0, max) : '';
}

function dimension(value, fallback, max) {
  return /^\d{1,4}$/.test(value || '') ? Math.max(1, Math.min(Number(value), max)) : fallback;
}

function imageDimensions(bytes, mime) {
  const view = new DataView(bytes.buffer);
  if (mime === 'image/png') {
    if (bytes.length < 33 || view.getUint32(0) !== 0x89504e47 || view.getUint32(4) !== 0x0d0a1a0a ||
        view.getUint32(8) !== 13 || view.getUint32(12) !== 0x49484452) return null;
    // PNG may be animated. Reject APNG chunks and malformed chunk boundaries.
    let index = 8;
    while (index + 12 <= bytes.length) {
      const length = view.getUint32(index);
      const kind = view.getUint32(index + 4);
      if (length > bytes.length - index - 12 || kind === 0x6163544c || kind === 0x6663544c ||
          kind === 0x66644154 || (kind === 0x49484452 && index !== 8)) return null;
      index += length + 12;
      if (kind === 0x49454e44)
        return length === 0 && index === bytes.length ? [view.getUint32(16), view.getUint32(20)] : null;
    }
  } else if (bytes.length > 4 && view.getUint16(0) === 0xffd8) {
    for (let index = 2; index + 4 <= bytes.length;) {
      if (bytes[index++] !== 0xff) return null;
      while (bytes[index] === 0xff) index++;
      if (index + 3 > bytes.length) return null;
      const marker = bytes[index++];
      const length = view.getUint16(index);
      if (length < 2 || index + length > bytes.length) return null;
      if (marker === 0xc0 || marker === 0xc1 || marker === 0xc2)
        return length >= 8 ? [view.getUint16(index + 5), view.getUint16(index + 3)] : null;
      if (marker === 0xda || marker === 0xd9) return null;
      index += length;
    }
  }
  return null;
}

function assetUrl(data, budget) {
  if (typeof data !== 'string' || data.length > 768 * 1024) return null;
  const match = /^data:(image\/(?:png|jpeg));base64,([A-Za-z0-9+/]+={0,2})$/.exec(data);
  if (!match) return null;
  const [_, mime, payload] = match;
  const bytes = Uint8Array.fromBase64 ? Uint8Array.fromBase64(payload) : Uint8Array.from(atob(payload), c => c.charCodeAt(0));
  const size = imageDimensions(bytes, mime);
  if (!size) return null;
  const [width, height] = size;
  if (width < 1 || height < 1 || width > 1024 || height > 1024 || budget.remaining < width * height) return null;
  budget.remaining -= width * height;
  return URL.createObjectURL(new Blob([bytes], { type: mime }));
}

function start(host, { html, save = '{}', onSave, onLink, onError, muted = true }) {
  const holder = document.createElement('div');
  holder.className = 'lagoon-guest';
  holder.style.minHeight = '100%';
  host.replaceChildren(holder);
  const shadow = holder.attachShadow({ mode: 'closed' });
  shadow.adoptedStyleSheets = [layout];
  const surface = document.createElement('div');
  surface.className = 'surface';
  surface.tabIndex = 0;
  shadow.append(surface);
  const nodes = new Map();
  const views = new WeakMap();
  const paths = new WeakMap();
  const imageUrls = [];
  let rules = [];
  let worker;
  let frameTimer;
  let watchdog;
  let saveTimer;
  let pendingSave;
  let inFlight = false;
  let lastFrame = 0;
  let ready = false;
  let active = true;
  let closed = false;
  let paused = false;
  let audio;
  const playing = new Set();
  const input = [];

  function flush() {
    clearTimeout(saveTimer);
    saveTimer = undefined;
    if (pendingSave === undefined) return;
    const value = pendingSave;
    pendingSave = undefined;
    onSave?.(value);
  }

  function stopSound() {
    for (const oscillator of playing) {
      try { oscillator.stop(); } catch { /* Already stopped. */ }
    }
    playing.clear();
  }

  function dispose() {
    if (closed) return;
    closed = true;
    clearTimeout(watchdog);
    clearTimeout(frameTimer);
    worker?.terminate();
    document.removeEventListener('visibilitychange', visibility);
    stopSound();
    if (audio) void audio.close().catch(() => {});
    for (const url of imageUrls) if (url) URL.revokeObjectURL(url);
    nodes.clear();
    holder.remove();
    flush();
  }

  function fail(reason) {
    if (closed) return;
    dispose();
    onError?.(reason);
  }

  function pause() {
    if (closed || paused) return;
    paused = true;
    shadow.activeElement?.blur();
    input.splice(0, input.length, { id: 0, type: 'blur' });
    clearTimeout(frameTimer);
    stopSound();
    flush();
  }

  function resume() {
    if (closed || !paused) return;
    paused = false;
    lastFrame = performance.now();
    schedule();
  }

  function mute(value) {
    muted = !!value;
    if (muted) stopSound();
  }

  const handle = { dispose, pause, resume, mute };
  function send(message, timeout) {
    inFlight = true;
    watchdog = setTimeout(() => fail('time'), timeout);
    worker.postMessage(message);
  }

  function schedule() {
    clearTimeout(frameTimer);
    if (closed || paused || inFlight || !ready || document.hidden || !active && !input.length) return;
    frameTimer = setTimeout(() => {
      if (document.hidden) return;
      const now = performance.now();
      send({ type: 'step', delta: Math.min(120, now - lastFrame), input: input.splice(0, 24) }, 400);
      lastFrame = now;
    }, Math.max(0, 34 - (performance.now() - lastFrame)));
  }

  function visibility() {
    lastFrame = performance.now();
    if (document.hidden) {
      input.splice(0, input.length, { id: 0, type: 'blur' });
      clearTimeout(frameTimer);
      stopSound();
      flush();
    } else {
      schedule();
    }
  }

  document.addEventListener('visibilitychange', visibility);

  function setAttributes(node, tag, raw, value, checked, ancestors) {
    const attrs = new Map();
    if (!Array.isArray(raw) || raw.length > limits.attributes) throw Error('attributes');
    for (const entry of raw) {
      if (!Array.isArray(entry) || !guestAttribute(entry[0]) || typeof entry[1] !== 'string' ||
          entry[1].length > 4096) throw Error('attribute');
      attrs.set(entry[0], entry[1]);
    }
    const meta = views.get(node);
    meta.guestId = attrs.get('id');
    meta.link = tag === 'a' && address(attrs.get('href')) ? attrs.get('href') : null;
    if (tag === 'a') {
      if (meta.link) { node.role = 'link'; node.tabIndex = 0; }
      else { node.removeAttribute('role'); node.removeAttribute('tabindex'); }
    }
    for (const key of ['title', 'alt', 'placeholder', 'name', 'aria-label']) {
      if (attrs.has(key)) node.setAttribute(key, bounded(attrs.get(key), 256));
      else node.removeAttribute(key);
    }
    for (const key of ['disabled', 'selected', 'hidden']) {
      if (key in node) node[key] = attrs.has(key);
    }
    for (const [key, values] of [['aria-live', ['off', 'polite', 'assertive']], ['aria-pressed', ['true', 'false', 'mixed']]]) {
      if (values.includes(attrs.get(key))) node.setAttribute(key, attrs.get(key));
      else node.removeAttribute(key);
    }
    if (tag === 'th') {
      if (['row', 'col', 'rowgroup', 'colgroup'].includes(attrs.get('scope'))) node.scope = attrs.get('scope');
      else node.removeAttribute('scope');
    }
    if (tag === 'td' || tag === 'th') {
      node.colSpan = dimension(attrs.get('colspan'), 1, 16);
      node.rowSpan = dimension(attrs.get('rowspan'), 1, 16);
    }
    if (tag === 'meter' || tag === 'progress' || tag === 'input') {
      for (const key of ['min', 'max', 'step']) {
        const val = attrs.get(key);
        if (/^-?\d{1,6}(?:\.\d{1,3})?$/.test(val || '') && (key !== 'step' || Number(val) > 0))
          node.setAttribute(key, val);
        else node.removeAttribute(key);
      }
    }
    if (tag === 'button') node.type = attrs.get('type') === 'submit' ? 'submit' : 'button';
    if (tag === 'input') {
      const type = attrs.get('type');
      node.type = ['text', 'number', 'checkbox', 'radio', 'button', 'submit'].includes(type) ? type : 'text';
    }
    if (tag === 'textarea' || tag === 'input') {
      node.maxLength = dimension(attrs.get('maxlength'), 256, 2048);
      if (node.type !== 'radio') node.removeAttribute('name');
    }
    if (tag === 'img' || tag === 'canvas') {
      const width = dimension(attrs.get('width'), tag === 'canvas' ? 300 : 256, 1024);
      const height = dimension(attrs.get('height'), tag === 'canvas' ? 150 : 256, 576);
      if (node.width !== width || node.height !== height) {
        node.width = width;
        node.height = height;
        paths.delete(node);
      }
    }
    const trail = [{ tag, id: attrs.get('id') || '', classes: attrs.get('class')?.split(/\s+/).filter(Boolean) || [] }, ...ancestors];
    const styleKey = JSON.stringify([attrs.get('style'), trail]);
    if (styleKey !== meta.style) {
      meta.style = styleKey;
      node.style.cssText = '';
      for (const [parts, properties] of rules) {
        if (!matchesSelector(trail, parts)) continue;
        for (const [property, setting] of properties) node.style.setProperty(property, setting);
      }
      for (const [property, setting] of declarations(attrs.get('style'))) node.style.setProperty(property, setting);
    }
    if ('checked' in node && (typeof checked === 'boolean' || !meta.initialized))
      node.checked = typeof checked === 'boolean' ? checked : attrs.has('checked');
    if (tag === 'meter' || tag === 'progress') {
      const current = value ?? attrs.get('value');
      if (/^-?\d{1,6}(?:\.\d{1,3})?$/.test(current || '')) node.setAttribute('value', current);
      else node.removeAttribute('value');
    } else if ('value' in node && tag !== 'select' && (typeof value === 'string' || !meta.initialized)) {
      const current = bounded(value ?? attrs.get('value'), 2048);
      if (node.value !== current) node.value = current;
    }
    meta.initialized = true;
    return { attrs, trail };
  }

  function render(tree) {
    const seen = new Set();
    const budget = { canvases: 0, characters: 0 };
    function visit(entry, depth, ancestors) {
      if (!Array.isArray(entry) || entry.length !== 8 || depth > limits.depth || seen.size >= limits.nodes)
        throw Error('node');
      const [id, tag, raw, text, children, asset, value, checked] = entry;
      if (!Number.isInteger(id) || id < 1 || id > limits.nodes || seen.has(id) ||
          typeof text !== 'string' || !Array.isArray(children) || !Array.isArray(raw) ||
          raw.length > limits.attributes || value !== null && (typeof value !== 'string' || value.length > 2048) ||
          checked !== null && typeof checked !== 'boolean') throw Error('node');
      if (tag !== '#text' && !elements.has(tag)) throw Error('tag');
      budget.characters += text.length;
      for (const pair of raw) budget.characters += bounded(pair?.[1], 4097).length;
      if (budget.characters > limits.text) throw Error('text');
      if (tag === 'canvas' && ++budget.canvases > limits.canvases) throw Error('canvas');
      seen.add(id);
      let node = nodes.get(id);
      if (!node) {
        node = tag === '#text' ? document.createTextNode('') : document.createElement(tag);
        nodes.set(id, node);
        views.set(node, { id, tag, link: null, text: null, asset: -1, initialized: false });
      }
      const meta = views.get(node);
      if (tag !== meta.tag) throw Error('tag');
      if (tag === '#text') {
        if (children.length) throw Error('text');
        if (node.data !== text) node.data = text;
        return node;
      }
      const { attrs, trail } = setAttributes(node, tag, raw, value, checked, ancestors);
      if (tag === 'img' && Number.isInteger(asset) && asset >= 0 && asset < imageUrls.length && asset !== meta.asset) {
        meta.asset = asset;
        if (imageUrls[asset]) node.src = imageUrls[asset];
      }
      const desired = [];
      if (text) {
        meta.text ??= document.createTextNode('');
        if (meta.text.data !== text) meta.text.data = text;
        desired.push(meta.text);
      }
      for (const child of children) desired.push(visit(child, depth + 1, trail));
      for (let index = 0; index < desired.length; index++) {
        const child = desired[index];
        if (node.childNodes[index] !== child) node.insertBefore(child, node.childNodes[index] ?? null);
      }
      while (node.childNodes.length > desired.length) node.lastChild.remove();
      if (tag === 'select' && (typeof value === 'string' || attrs.has('value')))
        node.value = bounded(value ?? attrs.get('value'), 2048);
      return node;
    }
    const root = visit(tree, 0, []);
    if (surface.firstChild !== root) surface.replaceChildren(root);
    // Also recognise the already published Orbit file, without replacing
    // the site, reloading its VM, or changing the layout of normal pages.
    const game = root.firstElementChild;
    const field = game?.children[3];
    const fit = root.childElementCount === 1 && game?.tagName === 'MAIN' && game.childElementCount === 5 &&
      field.tagName === 'CANVAS' && views.get(field)?.guestId === 'screen' &&
      views.get(game.children[2])?.guestId === 'score' && views.get(game.children[4])?.guestId === 'restart';
    surface.classList.toggle('game', fit);
    if (fit) surface.style.setProperty('--game-aspect', String(field.width / field.height));
    for (const [id, node] of nodes) {
      if (!seen.has(id)) { node.remove(); nodes.delete(id); }
    }
  }

  function draw(commands) {
    if (!Array.isArray(commands) || commands.length > limits.draws) throw Error('draw');
    for (const entry of commands) {
      if (!Array.isArray(entry) || entry.length !== 8) throw Error('draw');
      const [id, method, fill, stroke, weight, textFont, args, drawing] = entry;
      if (!Object.hasOwn(drawArity, method) || !Array.isArray(args) || args.length !== drawArity[method])
        throw Error('draw');
      if (!Array.isArray(drawing) || drawing.length !== 6) throw Error('draw state');
      const [alpha, align, baseline, cap, join, transform] = drawing;
      if (!Array.isArray(transform) || transform.length !== 6 ||
          !transform.every((value, i) => Number.isFinite(value) && Math.abs(value) <= (i < 4 ? 8 : 4096)))
        throw Error('transform');
      const canvas = nodes.get(id);
      if (canvas?.tagName !== 'CANVAS') continue;
      for (let index = 0; index < args.length; index++) {
        const argument = args[index];
        if (index === 0 && (method === 'fillText' || method === 'strokeText')) {
          if (typeof argument !== 'string' || argument.length > 256) throw Error('draw');
        } else if (method === 'arc' && index === 5 || method === 'ellipse' && index === 7) {
          if (typeof argument !== 'boolean') throw Error('draw');
        } else if (!Number.isFinite(argument) || Math.abs(argument) > 4096 ||
                   (method === 'arc' && index === 2 || method === 'ellipse' && (index === 2 || index === 3)) && argument < 0)
          throw Error('draw');
      }
      const ctx = canvas.getContext('2d');
      if (method === 'beginPath') paths.set(canvas, 0);
      if (canvasSegments.has(method)) {
        const segments = (paths.get(canvas) || 0) + canvasSegments.get(method);
        if (segments > 256) throw Error('path');
        paths.set(canvas, segments);
      }
      ctx.fillStyle = color(fill) ? fill : '#000';
      ctx.strokeStyle = color(stroke) ? stroke : '#000';
      ctx.lineWidth = Number.isFinite(weight) && weight >= 1 && weight <= 32 ? weight : 1;
      ctx.font = font(textFont) ? textFont : '12px sans-serif';
      ctx.globalAlpha = Number.isFinite(alpha) && alpha >= 0 && alpha <= 1 ? alpha : 1;
      ctx.textAlign = ['start', 'end', 'left', 'right', 'center'].includes(align) ? align : 'start';
      ctx.textBaseline = ['top', 'hanging', 'middle', 'alphabetic', 'ideographic', 'bottom'].includes(baseline) ? baseline : 'alphabetic';
      ctx.lineCap = ['butt', 'round', 'square'].includes(cap) ? cap : 'butt';
      ctx.lineJoin = ['miter', 'round', 'bevel'].includes(join) ? join : 'miter';
      ctx.setTransform(...transform);
      ctx[method](...args);
    }
  }

  function sound(notes) {
    if (!Array.isArray(notes) || notes.length > 4) throw Error('sound');
    if (muted || paused || document.hidden || audio?.state !== 'running') return;
    for (const note of notes) {
      if (!Array.isArray(note)) throw Error('sound');
      const [pitch, duration, volume] = note;
      if (!note.every(Number.isFinite) || !(pitch >= 80 && pitch <= 1600 && duration >= 0.02 &&
          duration <= 0.35 && volume >= 0 && volume <= 1) || playing.size >= 8) continue;
      const oscillator = audio.createOscillator();
      const gain = audio.createGain();
      const now = audio.currentTime;
      oscillator.frequency.value = pitch;
      gain.gain.setValueAtTime(0, now);
      gain.gain.linearRampToValueAtTime(volume * 0.06, now + 0.01);
      gain.gain.linearRampToValueAtTime(0, now + duration);
      oscillator.connect(gain).connect(audio.destination);
      playing.add(oscillator);
      oscillator.onended = () => {
        playing.delete(oscillator);
        oscillator.disconnect();
        gain.disconnect();
      };
      oscillator.start(now);
      oscillator.stop(now + duration);
    }
  }

  function receive({ data }) {
    if (closed) return;
    clearTimeout(watchdog);
    inFlight = false;
    if (data.type === 'error') { fail(data.reason); return; }
    try {
      if (data.type !== 'frame' || typeof data.message !== 'string' || data.message.length > 256 * 1024)
        throw Error('frame');
      if (data.presentation && !ready) {
        const { styles, images } = data.presentation;
        if (!Array.isArray(images) || images.length > limits.images || !Array.isArray(styles) || styles.length > 8)
          throw Error('presentation');
        rules = styles.flatMap(stylesheet).slice(0, 64);
        const budget = { remaining: limits.imagePixels };
        for (const image of images) {
          try { imageUrls.push(assetUrl(image, budget)); }
          catch { imageUrls.push(null); }
        }
      }
      const frame = JSON.parse(data.message);
      if (frame.tree !== null) render(frame.tree);
      draw(frame.draws);
      sound(frame.notes);
      if (frame.save !== null) {
        if (!storage(frame.save)) throw Error('storage');
        pendingSave = frame.save;
        if (paused) flush();
        else if (saveTimer === undefined) saveTimer = setTimeout(flush, 150);
      }
      if (!ready) lastFrame = performance.now();
      active = frame.active === true || data.queuedJobs === true;
      ready = true;
      schedule();
    } catch {
      fail('frame');
    }
  }

  function event(event, menuChoice = false) {
    const focused = shadow.activeElement !== null;
    if ((!event.isTrusted && !menuChoice) || closed || paused || !ready || !acceptedInput.has(event.type)) return;
    if (event.type === 'submit') event.preventDefault();
    if (!focused && event.type !== 'focusout') return;
    if (event.ctrlKey || event.metaKey || event.altKey || event.key === 'Tab') return;
    const target = event.target;
    const view = views.get(target);
    const keyboard = event.type === 'keydown' || event.type === 'keyup';
    if ((event.type === 'click' || event.type === 'keydown' && event.key === 'Enter' && !event.repeat)) {
      const link = target.closest('a');
      const href = link && views.get(link)?.link;
      if (href && address(href)) {
        event.preventDefault();
        onLink?.(href);
        return;
      }
    }
    if (keyboard && !['INPUT', 'BUTTON', 'TEXTAREA', 'SELECT'].includes(target.tagName) &&
        [' ', 'ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight'].includes(event.key)) event.preventDefault();
    if (event.type === 'click' || event.type === 'keydown') event.stopPropagation();
    if (!muted && (event.type === 'click' || event.type === 'keydown')) {
      try {
        audio ??= new AudioContext();
        if (audio.state === 'suspended') void audio.resume().catch(() => {});
      } catch { /* Audio availability does not affect the page. */ }
    }
    const bounds = target.getBoundingClientRect();
    const mouse = typeof event.clientX === 'number';
    const scaleX = target.tagName === 'CANVAS' && bounds.width ? target.width / bounds.width : 1;
    const scaleY = target.tagName === 'CANVAS' && bounds.height ? target.height / bounds.height : 1;
    const item = {
      id: view?.id ?? 0, type: event.type === 'focusout' ? 'blur' : event.type,
      key: bounded(event.key, 32), code: bounded(event.code, 32), repeat: !!event.repeat,
      x: mouse ? Math.round((event.clientX - bounds.left) * scaleX) : 0,
      y: mouse ? Math.round((event.clientY - bounds.top) * scaleY) : 0, button: event.button ?? 0,
      value: 'value' in target ? bounded(target.value, 2048) : null,
      checked: 'checked' in target ? target.checked : null,
      pointerId: Number.isSafeInteger(event.pointerId) ? event.pointerId : 0,
      pointerType: ['mouse', 'pen', 'touch'].includes(event.pointerType) ? event.pointerType : '',
      buttons: Number.isInteger(event.buttons) && event.buttons >= 0 && event.buttons <= 31 ? event.buttons : 0,
    };
    if ((event.type === 'mousemove' || event.type === 'pointermove') && input.at(-1)?.type === event.type &&
        input.at(-1).pointerId === item.pointerId) input[input.length - 1] = item;
    else if (input.length < 24) input.push(item);
    schedule();
  }

  window.lagoonSelects?.install(shadow, target => {
    for (const type of ['input', 'change']) event({ target, type }, true);
  });
  surface.addEventListener('pointerdown', event => {
    if (event.isTrusted && !paused && !event.target.closest('input,button,textarea,select,a')) surface.focus();
  });
  // Submit never reaches native navigation, even before the first guest frame.
  surface.addEventListener('submit', event => event.preventDefault());
  for (const type of acceptedInput) surface.addEventListener(type, event);

  queueMicrotask(() => {
    if (closed) return;
    if (typeof html !== 'string' || new TextEncoder().encode(html).length > limits.html || !storage(save)) {
      fail('format');
      return;
    }
    try {
      worker = new Worker(workerUrl);
      worker.addEventListener('message', receive);
      worker.addEventListener('error', () => fail('worker'));
      worker.addEventListener('messageerror', () => fail('worker'));
      send({ type: 'open', html, save }, 4500);
    } catch {
      fail('worker');
    }
  });
  return handle;
}

window.lagoonGuest = Object.freeze({ start });



