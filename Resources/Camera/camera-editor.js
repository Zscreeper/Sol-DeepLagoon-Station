(() => {
  'use strict';
  const $ = id => document.getElementById('edit-' + id);
  const dialog = document.getElementById('editor');
  const discard = document.getElementById('edit-discard');
  const canvas = $('canvas');
  const context = canvas.getContext('2d');
  let width = canvas.width;
  let height = canvas.height;
  const layerLimit = 12;
  const historyLimit = 20;
  const historyBytes = 96 * 1024 * 1024;
  const maxEditorBytes = 5 * 1024 * 1024;
  const text = {
    ru: {
      flood: 'Заливка', tolerance: 'Допуск', shapes: 'Фигуры', line: 'Линия', arrow: 'Стрелка',
      rectangle: 'Прямоугольник', ellipse: 'Эллипс', triangle: 'Треугольник', star: 'Звезда', solid: 'С заливкой',
      palette: 'Палитра', spectrum: 'Насыщенность и яркость', hue: 'Оттенок', pick: 'Пипетка',
      pickHint: 'Нажмите на снимок, чтобы взять цвет. Esc — отмена.',
      floodHint: 'Нажмите внутри области. Допуск определяет, насколько близки оттенки.',
      shapeHint: 'Протяните мышью, чтобы нарисовать фигуру.',
      frameHint: 'Протяните рамку на снимке. Двигайте её за центр, края и углы.',
      typeHint: 'Выделите место мышью и печатайте. Перемещайте рамку за ✥. Готово — Ctrl+Enter.',
      moreSpace: 'Увеличьте рамку или уменьшите размер текста.',
      project: 'Сохранить проект', projectTitle: 'Название проекта', projectSaved: 'Слои сохранены в Lagoon Drive',
      crop: 'Обрезать', rotate: 'Повернуть 90°', scale: 'Масштаб', apply: 'Применить', addText: 'Текст',
      watermark: 'Водяной знак', correct: 'Цветокоррекция', brightness: 'Яркость', contrast: 'Контраст',
      saturation: 'Насыщенность', editText: 'Введите текст', cancel: 'Отмена', transformSize: 'Укажите размеры от 1 до 1024 пикселей.',
      sizeExact: 'Размер полотна', width: 'Ширина', height: 'Высота', cropX: 'Слева', cropY: 'Сверху',
      cropError: 'Область обрезки должна целиком находиться на полотне.', fontSize: 'Размер текста', textColor: 'Цвет текста',
      rotateLeft: 'Повернуть влево', rotateRight: 'Повернуть вправо', preview: 'Предпросмотр слоя',
      editor: 'Фоторедактор', close: 'Закрыть', save: 'Сохранить JPEG', tools: 'Инструменты',
      brush: 'Кисть', eraser: 'Ластик', select: 'Выделение', move: 'Перемещение', color: 'Цвет кисти',
      size: 'Размер кисти', canvas: 'Полотно редактора', undo: 'Отменить', redo: 'Повторить',
      layers: 'Слои', up: 'Поднять слой', down: 'Опустить слой', remove: 'Удалить', opacity: 'Непрозрачность',
      blank: 'Пустой слой', fromPhoto: 'Фотографии на ПК', add: 'Добавить фото', cut: 'Вырезать',
      copy: 'Копировать', paste: 'Вставить', discard: 'Закрыть редактор?', keep: 'Продолжить правку',
      discardDescription: 'Несохранённые правки будут потеряны.', leave: 'Закрыть без сохранения',
      visibility: 'Показать слой', newLayer: 'Слой', fragment: 'Фрагмент', loading: 'Загрузка фотографии…',
      saving: 'Сохранение JPEG…', failed: 'Не удалось сохранить JPEG', copied: 'Фрагмент скопирован',
      full: 'Недостаточно места для JPEG', photoError: 'Не удалось открыть фотографию',
      none: 'Нет доступных фотографий',
      selectHint: 'Выделите прямоугольник на активном слое.',
      moveHint: 'Перетащите выделение или весь активный слой.',
    },
    en: {
      flood: 'Fill', tolerance: 'Tolerance', shapes: 'Shapes', line: 'Line', arrow: 'Arrow',
      rectangle: 'Rectangle', ellipse: 'Ellipse', triangle: 'Triangle', star: 'Star', solid: 'Filled',
      palette: 'Palette', spectrum: 'Saturation and brightness', hue: 'Hue', pick: 'Eyedropper',
      pickHint: 'Click the image to sample a color. Esc cancels.',
      floodHint: 'Click a connected area. Tolerance controls how similar the colors must be.',
      shapeHint: 'Drag to draw a shape.',
      frameHint: 'Draw a frame or drag its center, edges and corners.',
      typeHint: 'Drag to place text, then type. Move using ✥. Press Ctrl+Enter to apply.',
      moreSpace: 'Enlarge the frame or reduce the text size.',
      project: 'Save project', projectTitle: 'Project name', projectSaved: 'Layers saved to Lagoon Drive',
      crop: 'Crop', rotate: 'Rotate 90°', scale: 'Scale', apply: 'Apply', addText: 'Text',
      watermark: 'Watermark', correct: 'Color correction', brightness: 'Brightness', contrast: 'Contrast',
      saturation: 'Saturation', editText: 'Enter text', cancel: 'Cancel', transformSize: 'Use dimensions between 1 and 1024 pixels.',
      sizeExact: 'Canvas size', width: 'Width', height: 'Height', cropX: 'Left', cropY: 'Top',
      cropError: 'The crop rectangle must fit inside the canvas.', fontSize: 'Text size', textColor: 'Text color',
      rotateLeft: 'Rotate left', rotateRight: 'Rotate right', preview: 'Layer preview',
      editor: 'Photo editor', close: 'Close', save: 'Save JPEG', tools: 'Tools',
      brush: 'Brush', eraser: 'Eraser', select: 'Select', move: 'Move', color: 'Brush color',
      size: 'Brush size', canvas: 'Editor canvas', undo: 'Undo', redo: 'Redo',
      layers: 'Layers', up: 'Raise layer', down: 'Lower layer', remove: 'Delete', opacity: 'Opacity',
      blank: 'Empty layer', fromPhoto: 'Photos on this PC', add: 'Add as layer', cut: 'Cut',
      copy: 'Copy', paste: 'Paste', discard: 'Close the photo editor?', keep: 'Keep editing',
      discardDescription: 'Unsaved edits will be lost.', leave: 'Discard edits',
      visibility: 'Show layer', newLayer: 'Layer', fragment: 'Fragment', loading: 'Loading photo…',
      saving: 'Saving JPEG…', failed: 'Could not save JPEG', copied: 'Fragment copied',
      full: 'There is not enough space for this JPEG', photoError: 'Could not open photo',
      none: 'No photos available',
      selectHint: 'Drag to select a rectangle on the active layer.',
      moveHint: 'Drag the selection or the entire active layer.',
    },
  };
  let t = text.ru;
  let session = null;

  function makeCanvas(w = width, h = height) {
    const result = document.createElement('canvas');
    result.width = w;
    result.height = h;
    return result;
  }

  function bitmap(image) {
    const result = makeCanvas();
    if (image) {
      const sourceWidth = image.naturalWidth || image.width;
      const sourceHeight = image.naturalHeight || image.height;
      const scale = Math.min(width / sourceWidth, height / sourceHeight);
      const w = Math.round(sourceWidth * scale);
      const h = Math.round(sourceHeight * scale);
      result.getContext('2d').drawImage(image, Math.floor((width - w) / 2), Math.floor((height - h) / 2), w, h);
    }
    return result;
  }

  function layer(pixels, name) {
    return { pixels, name, x: 0, y: 0, visible: true, opacity: 1 };
  }

  const model = () => session.current;
  const active = () => model().layers[model().index];
  const locked = () => !!(session.loading || session.saving || session.drag || session.box);
  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));

  function message(value = '', warning = false) {
    $('status').textContent = value;
    $('status').classList.toggle('warn', warning);
  }

  function compose(target, flattened = false) {
    target.save();
    target.globalAlpha = 1;
    target.clearRect(0, 0, width, height);
    if (flattened) {
      target.fillStyle = '#fff';
      target.fillRect(0, 0, width, height);
    } else {
      target.fillStyle = '#364454';
      target.fillRect(0, 0, width, height);
      target.fillStyle = '#253241';
      for (let y = 0; y < height; y += 12)
        for (let x = (y / 12 % 2) * 12; x < width; x += 24)
          target.fillRect(x, y, 12, 12);
    }
    for (const item of model().layers) {
      if (!item.visible) continue;
      target.globalAlpha = item.opacity;
      target.drawImage(item.pixels, item.x, item.y);
      if (item === active() && session.drag?.kind === 'fragment') {
        const { fragment, area } = session.drag;
        target.drawImage(fragment, area.x, area.y);
      }
    }
    target.restore();
  }

  function draw() {
    compose(context);
    if (session.box) {
      const { x, y, w, h } = session.box.area;
      if (session.box.mode === 'crop') {
        context.fillStyle = 'rgba(0, 6, 12, .65)';
        context.fillRect(0, 0, width, y);
        context.fillRect(0, y + h, width, height - y - h);
        context.fillRect(0, y, x, h);
        context.fillRect(x + w, y, width - x - w, h);
      }
      return;
    }
    const r = model().selection;
    if (!r || !r.w || !r.h) return;
    context.save();
    context.lineWidth = 1;
    context.strokeStyle = '#0a1118';
    context.strokeRect(r.x + .5, r.y + .5, r.w - 1, r.h - 1);
    context.strokeStyle = '#fff';
    context.setLineDash([4, 4]);
    context.strokeRect(r.x + .5, r.y + .5, r.w - 1, r.h - 1);
    context.restore();
  }

  function publish() {
    const { layers, index, selection } = model();
    const item = active();
    const disabled = locked();
    const atLimit = layers.length >= layerLimit;
    for (const button of dialog.querySelectorAll('[data-tool]')) {
      button.disabled = disabled;
      button.setAttribute('aria-pressed', String(button.dataset.tool === session.tool));
    }
    canvas.classList.toggle('move', session.tool === 'move');
    $('tolerance-group').hidden = session.tool !== 'fill';
    $('shapes').hidden = session.tool !== 'shape';
    $('size').parentElement.hidden = !['brush', 'eraser', 'shape'].includes(session.tool);
    $('undo').disabled = disabled || !session.undo.length;
    $('redo').disabled = disabled || !session.redo.length;
    $('save').disabled = disabled || !session.online || !session.available;
    $('close').disabled = session.saving;
    $('project').hidden = !window.lagoonDrive?.projects;
    $('project').disabled = disabled;
    for (const id of ['rotate', 'rotate-left', 'resize', 'scale', 'scale-apply', 'correct']) $(id).disabled = disabled;
    for (const id of ['add-text', 'watermark']) $(id).disabled = disabled || atLimit;
    $('crop').disabled = disabled;
    $('blank').disabled = disabled || atLimit;
    $('remove').disabled = disabled || layers.length < 2;
    $('up').disabled = disabled || index >= layers.length - 1;
    $('down').disabled = disabled || !index;
    $('opacity').disabled = disabled;
    $('opacity').value = Math.round(item.opacity * 100);
    $('opacity-value').value = $('opacity').value + '%';
    $('photos').disabled = disabled || !session.online || atLimit || !session.photos.length;
    $('add').disabled = $('photos').disabled;
    $('copy').disabled = $('cut').disabled = disabled || !selection?.w || !selection?.h || !item.visible;
    $('paste').disabled = disabled || !session.clipboard || atLimit;
  }

  function layerList() {
    const rows = document.createDocumentFragment();
    const { layers, index } = model();
    for (let i = layers.length - 1; i >= 0; i--) {
      const row = document.createElement('div');
      const visibility = document.createElement('input');
      visibility.type = 'checkbox';
      visibility.checked = layers[i].visible;
      visibility.setAttribute('aria-label', t.visibility + ' · ' + layers[i].name);
      visibility.onchange = () => {
        if (locked()) return render();
        change();
        model().layers[i] = { ...layers[i], visible: visibility.checked };
        render();
        restoreLayerFocus(i, 'input');
      };
      const select = document.createElement('button');
      const name = document.createElement('span');
      name.textContent = layers[i].name;
      select.append(name);
      select.setAttribute('aria-pressed', String(index === i));
      select.onclick = () => {
        if (locked()) return;
        session.current = { ...model(), index: i, selection: null };
        render();
        restoreLayerFocus(i, 'button');
      };
      row.append(visibility, select);
      rows.append(row);
    }
    $('layers').replaceChildren(rows);
  }

  function restoreLayerFocus(index, selector) {
    $('layers').children[model().layers.length - 1 - index]?.querySelector(selector)?.focus();
  }

  function render() {
    const current = model();
    if (canvas.width !== current.width || canvas.height !== current.height) {
      width = canvas.width = current.width;
      height = canvas.height = current.height;
      canvas.classList.toggle('square', height >= width);
    }
    $('board').style.setProperty('--edit-ratio', String(width / height));
    $('file').textContent = session.title + ' · ' + width + ' × ' + height;
    draw();
    publish();
    layerList();
  }

  function fork() {
    const current = model();
    session.current = { ...current, layers: current.layers.slice() };
    return current;
  }

  function record(previous) {
    model().revision = ++session.revision;
    session.undo.push(previous);
    if (session.undo.length > historyLimit) session.undo.shift();
    session.redo.length = 0;
    trimHistory();
  }

  function trimHistory() {
    const references = new Map();
    let used = 0;
    for (const frame of [...session.undo, model()]) {
      for (const { pixels } of frame.layers) {
        const count = references.get(pixels) || 0;
        if (!count) used += pixels.width * pixels.height * 4;
        references.set(pixels, count + 1);
      }
    }
    while (used > historyBytes && session.undo.length) {
      for (const { pixels } of session.undo.shift().layers) {
        const count = references.get(pixels) - 1;
        references.set(pixels, count);
        if (!count) used -= pixels.width * pixels.height * 4;
      }
    }
  }

  function change() {
    record(fork());
  }

  function undo(redo) {
    if (locked()) return;
    const source = redo ? session.redo : session.undo;
    const destination = redo ? session.undo : session.redo;
    if (!source.length) return;
    destination.push(model());
    session.current = source.pop();
    message();
    render();
  }

  function add(item, selection = null) {
    change();
    model().layers.splice(model().index + 1, 0, item);
    model().index++;
    model().selection = selection;
    render();
  }

  function moveOrder(offset) {
    if (locked()) return;
    const next = model().index + offset;
    if (next < 0 || next >= model().layers.length) return;
    change();
    const [item] = model().layers.splice(model().index, 1);
    model().layers.splice(next, 0, item);
    model().index = next;
    render();
  }

  function setTool(tool) {
    if (locked()) return;
    session.tool = tool;
    message(({ select: t.selectHint, move: t.moveHint, fill: t.floodHint, shape: t.shapeHint })[tool] || '');
    publish();
  }

  function position(event) {
    const bounds = canvas.getBoundingClientRect();
    return {
      x: clamp(Math.round((event.clientX - bounds.left) * width / bounds.width), 0, width),
      y: clamp(Math.round((event.clientY - bounds.top) * height / bounds.height), 0, height),
    };
  }

  function contain(point, x, y, w, h) {
    return point.x >= x && point.y >= y && point.x < x + w && point.y < y + h;
  }

  function extract(item, area) {
    const fragment = makeCanvas(area.w, area.h);
    fragment.getContext('2d').drawImage(item.pixels, item.x - area.x, item.y - area.y);
    return fragment;
  }

  function editPixels() {
    const item = { ...active(), pixels: bitmap(active().pixels) };
    model().layers[model().index] = item;
    return item.pixels.getContext('2d');
  }

  // The embedded browser does not composite native color pickers into the
  // game texture. Both the paint tools and the text inspector use this panel.
  const palette = $('palette'), spectrum = $('spectrum'), hex = $('hex');
  const colors = spectrum.getContext('2d', { willReadFrequently: true });
  let swatch, picking = false;
  const hexColor = bytes => '#' + Array.from(bytes.slice(0, 3), n => n.toString(16).padStart(2, '0')).join('');
  function setSwatch(button, color) {
    button.value = color;
    button.style.setProperty('--swatch', color);
    if (button === $('ink') && session?.box) refreshFrame();
  }
  function chooseColor(color) {
    hex.setAttribute('aria-invalid', 'false');
    hex.value = color;
    setSwatch(swatch, color);
  }
  function closePalette() {
    palette.hidden = true;
    if (picking) message(session?.box ? t.typeHint : '');
    picking = false;
    dialog.classList.remove('picking');
  }
  function paintSpectrum() {
    const w = spectrum.width, h = spectrum.height;
    const hue = colors.createLinearGradient(0, 0, w, 0);
    hue.addColorStop(0, '#fff');
    hue.addColorStop(1, 'hsl(' + $('hue').value + ',100%,50%)');
    const shade = colors.createLinearGradient(0, 0, 0, h);
    shade.addColorStop(0, '#0000');
    shade.addColorStop(1, '#000');
    for (const gradient of [hue, shade]) {
      colors.fillStyle = gradient;
      colors.fillRect(0, 0, w, h);
    }
  }
  function showPalette(button) {
    if (!palette.hidden && swatch === button) return closePalette();
    closePalette();
    swatch = button;
    chooseColor(button.value);
    paintSpectrum();
    palette.hidden = false;
    const bounds = dialog.getBoundingClientRect(), anchor = button.getBoundingClientRect();
    const x = anchor.left - bounds.left, y = anchor.bottom - bounds.top + 5;
    palette.style.left = clamp(x, 4, dialog.clientWidth - palette.offsetWidth - 4) + 'px';
    palette.style.top = clamp(y, 4, dialog.clientHeight - palette.offsetHeight - 4) + 'px';
  }
  for (const color of ['#ffffff', '#bfc6ce', '#68737c', '#000000', '#70412d', '#ff554b', '#fc9d3e', '#f9e367',
    '#a9db55', '#39b574', '#78ebcd', '#49c6ee', '#3261d6', '#915df0', '#db5da4', '#ffb1d1']) {
    const sample = document.createElement('button');
    sample.title = color;
    sample.setAttribute('aria-label', color);
    setSwatch(sample, color);
    sample.onclick = () => { chooseColor(color); closePalette(); };
    $('samples').append(sample);
  }
  $('color').onclick = () => showPalette($('color'));
  $('ink').onclick = () => showPalette($('ink'));
  $('hue').oninput = paintSpectrum;
  hex.oninput = () => {
    const value = hex.value.replace(/^#/, '');
    if (/^[0-9a-f]{6}$/i.test(value)) chooseColor('#' + value);
    else hex.setAttribute('aria-invalid', 'true');
  };
  hex.onkeydown = e => {
    if (e.key === 'Enter') { e.stopPropagation(); e.preventDefault(); closePalette(); }
  };
  function sampleSpectrum(event) {
    const b = spectrum.getBoundingClientRect();
    const x = clamp(Math.floor((event.clientX - b.left) * spectrum.width / b.width), 0, spectrum.width - 1);
    const y = clamp(Math.floor((event.clientY - b.top) * spectrum.height / b.height), 0, spectrum.height - 1);
    chooseColor(hexColor(colors.getImageData(x, y, 1, 1).data));
  }
  spectrum.onpointerdown = e => { spectrum.setPointerCapture(e.pointerId); sampleSpectrum(e); };
  spectrum.onpointermove = e => { if (spectrum.hasPointerCapture(e.pointerId)) sampleSpectrum(e); };
  $('pick').onclick = () => {
    palette.hidden = true;
    picking = true;
    dialog.classList.add('picking');
    message(t.pickHint);
  };
  dialog.addEventListener('pointerdown', e => {
    if (picking && $('board').contains(e.target)) {
      e.preventDefault();
      e.stopPropagation();
      const { x, y } = position(e);
      compose(context);
      chooseColor(hexColor(context.getImageData(Math.min(x, width - 1), Math.min(y, height - 1), 1, 1).data));
      closePalette();
      draw();
    } else if (picking || !palette.hidden && !palette.contains(e.target) && e.target !== swatch) closePalette();
  }, true);
  $('tolerance').oninput = () => { $('tolerance-value').value = $('tolerance').value; };
  $('figure').onchange = () => {
    $('solid').parentElement.hidden = ['line', 'arrow'].includes($('figure').value);
  };
  $('figure').onchange();

  function flood(point) {
    const item = active(), area = model().selection || { x: 0, y: 0, w: width, h: height };
    const left = Math.max(area.x, item.x), top = Math.max(area.y, item.y);
    const w = Math.min(area.x + area.w, item.x + width) - left;
    const h = Math.min(area.y + area.h, item.y + height) - top;
    if (!contain(point, left, top, w, h)) return false;
    const image = item.pixels.getContext('2d').getImageData(left - item.x, top - item.y, w, h);
    const pixels = image.data, start = (point.y - top) * w + point.x - left;
    const [r, g, b, a] = pixels.slice(start * 4, start * 4 + 4);
    const value = parseInt($('color').value.slice(1), 16);
    const red = value >> 16, green = value >> 8 & 255, blue = value & 255;
    const tolerance = Number($('tolerance').value);
    // At most one visit per pixel, including with a high tolerance or a
    // replacement color within the source range. No recursive call stack.
    const seen = new Uint8Array(w * h), queue = new Uint32Array(w * h);
    let tail = 0, changed = false;
    function visit(index) {
      if (seen[index]) return;
      seen[index] = 1;
      const i = index * 4;
      if (Math.abs(pixels[i] - r) > tolerance || Math.abs(pixels[i + 1] - g) > tolerance ||
          Math.abs(pixels[i + 2] - b) > tolerance || Math.abs(pixels[i + 3] - a) > tolerance) return;
      queue[tail++] = index;
      if (pixels[i] === red && pixels[i + 1] === green && pixels[i + 2] === blue && pixels[i + 3] === 255) return;
      changed = true;
      pixels[i] = red; pixels[i + 1] = green; pixels[i + 2] = blue; pixels[i + 3] = 255;
    }
    visit(start);
    for (let head = 0; head < tail; head++) {
      const n = queue[head];
      if (n % w) visit(n - 1);
      if (n % w < w - 1) visit(n + 1);
      if (n >= w) visit(n - w);
      if (n + w < queue.length) visit(n + w);
    }
    if (changed) editPixels().putImageData(image, left - item.x, top - item.y);
    return changed;
  }

  function drawShape(drag, point) {
    const target = drag.target, item = active(), area = model().selection;
    const start = drag.from, dx = point.x - start.x, dy = point.y - start.y;
    const cx = (start.x + point.x) / 2, cy = (start.y + point.y) / 2;
    const rx = Math.abs(dx) / 2, ry = Math.abs(dy) / 2;
    const open = drag.figure === 'line' || drag.figure === 'arrow';
    target.clearRect(0, 0, width, height);
    target.drawImage(drag.previous.layers[drag.previous.index].pixels, 0, 0);
    drag.changed = open ? !!(dx || dy) : !!(dx && dy);
    if (!drag.changed) return;
    target.save();
    target.translate(-item.x, -item.y);
    if (area) {
      target.beginPath();
      target.rect(area.x, area.y, area.w, area.h);
      target.clip();
    }
    target.strokeStyle = target.fillStyle = $('color').value;
    target.lineWidth = Number($('size').value);
    target.lineCap = target.lineJoin = 'round';
    target.beginPath();
    if (open) {
      target.moveTo(start.x, start.y);
      target.lineTo(point.x, point.y);
      if (drag.figure === 'arrow') {
        const angle = Math.atan2(dy, dx);
        const size = Math.min(Math.hypot(dx, dy) * .45, Math.max(12, target.lineWidth * 3));
        for (const offset of [-.55, .55]) {
          target.moveTo(point.x, point.y);
          target.lineTo(point.x - size * Math.cos(angle + offset), point.y - size * Math.sin(angle + offset));
        }
      }
    } else if (drag.figure === 'ellipse') {
      target.ellipse(cx, cy, rx, ry, 0, 0, Math.PI * 2);
    } else if (drag.figure === 'rectangle') {
      target.rect(start.x, start.y, dx, dy);
    } else if (drag.figure === 'triangle') {
      target.moveTo(cx, cy - ry);
      target.lineTo(cx + rx, cy + ry);
      target.lineTo(cx - rx, cy + ry);
      target.closePath();
    } else {
      for (let i = 0; i < 10; i++) {
        const angle = Math.PI * i / 5 - Math.PI / 2;
        const factor = i % 2 ? .42 : 1;
        target.lineTo(cx + rx * factor * Math.cos(angle), cy + ry * factor * Math.sin(angle));
      }
      target.closePath();
    }
    if (!open && drag.solid) target.fill();
    else target.stroke();
    target.restore();
  }

  function stroke(drag, point) {
    const target = drag.target;
    const item = active();
    const diameter = Number($('size').value);
    target.save();
    target.globalCompositeOperation = session.tool === 'eraser' ? 'destination-out' : 'source-over';
    target.fillStyle = target.strokeStyle = $('color').value;
    if (model().selection?.w && model().selection?.h) {
      const area = model().selection;
      target.beginPath();
      target.rect(area.x - item.x, area.y - item.y, area.w, area.h);
      target.clip();
    }
    target.beginPath();
    if (drag.point.x === point.x && drag.point.y === point.y) {
      target.arc(point.x - item.x, point.y - item.y, diameter / 2, 0, Math.PI * 2);
      target.fill();
    } else {
      target.lineWidth = diameter;
      target.lineCap = 'round';
      target.moveTo(drag.point.x - item.x, drag.point.y - item.y);
      target.lineTo(point.x - item.x, point.y - item.y);
      target.stroke();
    }
    target.restore();
    drag.point = point;
  }

  function begin(event) {
    if (!session || locked() || event.button !== 0 || !active().visible) return;
    const point = position(event);
    const item = active();
    const area = model().selection;
    const drag = { from: point, point, id: event.pointerId, previous: fork(), kind: session.tool };
    session.drag = drag;
    canvas.setPointerCapture(event.pointerId);
    if (drag.kind === 'fill') {
      const changed = flood(point);
      if (changed) record(drag.previous);
      else session.current = drag.previous;
      session.drag = null;
    } else if (drag.kind === 'shape') {
      drag.target = editPixels();
      drag.figure = $('figure').value;
      drag.solid = $('solid').checked;
    } else if (drag.kind === 'brush' || drag.kind === 'eraser') {
      drag.target = editPixels();
      stroke(drag, point);
    } else if (drag.kind === 'select') {
      model().selection = null;
    } else if (area?.w && area?.h && contain(point, area.x, area.y, area.w, area.h)) {
      drag.kind = 'fragment';
      drag.area = area;
      drag.fragment = extract(item, area);
      drag.target = editPixels();
      drag.target.clearRect(area.x - item.x, area.y - item.y, area.w, area.h);
    } else {
      drag.origin = item;
      model().selection = null;
    }
    draw();
    publish();
  }

  function dragTo(event) {
    const drag = session?.drag;
    if (!drag || drag.id !== event.pointerId) return;
    const point = position(event);
    if (drag.kind === 'shape') {
      drawShape(drag, point);
    } else if (drag.kind === 'brush' || drag.kind === 'eraser') {
      if (drag.point.x !== point.x || drag.point.y !== point.y) stroke(drag, point);
    } else if (drag.kind === 'select') {
      model().selection = {
        x: Math.min(drag.from.x, point.x), y: Math.min(drag.from.y, point.y),
        w: Math.abs(drag.from.x - point.x), h: Math.abs(drag.from.y - point.y),
      };
    } else {
      const x = point.x - drag.from.x;
      const y = point.y - drag.from.y;
      if (drag.kind === 'fragment') {
        const original = drag.previous.selection;
        const item = active();
        // Keep all selected pixels within the translated layer's drawing surface.
        // Transparent margins in a marquee may fall outside that surface.
        drag.area = {
          ...original,
          x: clamp(original.x + x, Math.min(original.x, Math.max(0, item.x)),
            Math.max(original.x, Math.min(width, item.x + width) - original.w)),
          y: clamp(original.y + y, Math.min(original.y, Math.max(0, item.y)),
            Math.max(original.y, Math.min(height, item.y + height) - original.h)),
        };
        model().selection = drag.area;
      } else {
        const origin = drag.origin;
        model().layers[model().index] = {
          ...origin, x: clamp(origin.x + x, -width + 1, width - 1),
          y: clamp(origin.y + y, -height + 1, height - 1),
        };
      }
    }
    draw();
  }

  function end(event, cancelled = false) {
    const drag = session?.drag;
    if (!drag || drag.id !== event.pointerId) return;
    if (!cancelled) dragTo(event);
    session.drag = null;
    const area = model().selection;
    if (cancelled || drag.kind === 'shape' && !drag.changed) {
      session.current = drag.previous;
    } else if (drag.kind === 'fragment') {
      if (drag.area.x !== drag.previous.selection.x || drag.area.y !== drag.previous.selection.y) {
        const item = active();
        drag.target.drawImage(drag.fragment, drag.area.x - item.x, drag.area.y - item.y);
        record(drag.previous);
      } else {
        session.current = drag.previous;
      }
    } else if (drag.kind === 'move') {
      if (active().x !== drag.origin.x || active().y !== drag.origin.y) record(drag.previous);
    } else if (drag.kind === 'select') {
      if (!area?.w || !area?.h) model().selection = null;
    } else {
      record(drag.previous);
    }
    render();
  }

  function clipboard(cut) {
    const area = model().selection;
    if (locked() || !area?.w || !area?.h || !active().visible) return;
    const item = active();
    session.clipboard = { ...area, pixels: extract(item, area) };
    if (cut) {
      change();
      editPixels().clearRect(area.x - item.x, area.y - item.y, area.w, area.h);
      model().selection = null;
      render();
    } else {
      publish();
      message(t.copied);
    }
  }

  function paste() {
    if (locked() || !session.clipboard || model().layers.length >= layerLimit) return;
    const { pixels, ...area } = session.clipboard;
    const surface = bitmap();
    surface.getContext('2d').drawImage(pixels, area.x, area.y);
    session.tool = 'move';
    message(t.moveHint);
    add(layer(surface, t.fragment), area);
  }

  function updatePhotos(files) {
    const photos = files.filter(file => !file.video && file.id !== session.id);
    const menu = $('photos');
    const chosen = menu.value;
    session.photos = photos;
    menu.replaceChildren(...photos.map(file => new Option(session.host.label(file), file.id)));
    if (!photos.length) menu.add(new Option(t.none, ''));
    if (photos.some(file => String(file.id) === chosen)) menu.value = chosen;
  }

  async function addPhoto() {
    const photo = session.photos.find(file => file.id === Number($('photos').value));
    if (locked() || !photo || model().layers.length >= layerLimit) return;
    const editing = session;
    editing.loading = true;
    message(t.loading);
    publish();
    try {
      const { image, credits } = await editing.host.load(photo.id);
      if (session !== editing) return;
      editing.loading = false;
      editing.sources.add(photo.id);
      for (const credit of credits.split('\n')) {
        if (credit) editing.credits.add(credit);
      }
      showCredits();
      add(layer(bitmap(image), editing.host.label(photo)));
      message();
    } catch {
      if (session !== editing) return;
      editing.loading = false;
      message(t.photoError, true);
      publish();
    }
  }

  function showCredits() {
    const node = $('credits');
    node.textContent = [...session.credits].join('\n');
    node.hidden = session.credits.size === 0;
  }

  async function save() {
    if (locked()) return;
    const editing = session;
    editing.saving = true;
    message(t.saving);
    publish();
    try {
      const flattened = makeCanvas();
      compose(flattened.getContext('2d'), true);
      const blob = await new Promise(resolve => flattened.toBlob(resolve, 'image/png'));
      if (session !== editing) return;
      if (!blob?.size || blob.type !== 'image/png' || blob.size > maxEditorBytes) throw new Error(t.failed);
      await editing.host.save(editing.id, blob);
      if (session === editing) close();
    } catch (reason) {
      if (session !== editing) return;
      editing.saving = false;
      message(reason.message || t.failed, true);
      publish();
    }
  }

  function close() {
    closePalette();
    if (session.box) dismissFrame();
    const host = session.host;
    session = null;
    host.close();
    if (discard.open) discard.close();
    context.clearRect(0, 0, width, height);
    $('credits').textContent = '';
    $('credits').hidden = true;
    $('file').textContent = '';
    $('layers').replaceChildren();
    $('photos').replaceChildren();
    dialog.close();
  }

  function requestClose() {
    if (session.saving) return;
    if (!$('palette').hidden || picking) return closePalette();
    if (session.box) return dismissFrame();
    if (model().revision !== session.savedRevision) {
      discard.showModal();
      $('keep').focus();
    } else {
      close();
    }
  }

  dialog.addEventListener('keydown', event => {
    if (event.key === 'Escape' && !event.isComposing && session) {
      // Repeated native dialog cancel events can be non-cancelable in CEF.
      event.preventDefault();
      event.stopPropagation();
      if (!event.repeat) requestClose();
      return;
    }
    if (session?.box && !event.isComposing && event.key === 'Enter' &&
        (event.target !== $('caption') || event.ctrlKey || event.metaKey) && !event.target.matches('button')) {
      event.preventDefault();
      $('confirm').click();
      return;
    }
    if (!session || !(event.ctrlKey || event.metaKey) || event.altKey || locked() || event.target.matches('input, textarea, select')) return;
    const action = { z: () => undo(event.shiftKey), y: () => undo(true),
      x: () => clipboard(true), c: () => clipboard(false), v: paste }[event.key.toLowerCase()];
    if (!action) return;
    event.preventDefault();
    action();
  });
  dialog.addEventListener('cancel', event => {
    event.preventDefault();
    if (session) requestClose();
  });
  canvas.onpointerdown = begin;
  canvas.onpointermove = dragTo;
  canvas.onpointerup = event => end(event);
  canvas.onpointercancel = canvas.onlostpointercapture = event => end(event, true);
  $('close').onclick = requestClose;
  $('save').onclick = save;
  $('undo').onclick = () => undo(false);
  $('redo').onclick = () => undo(true);
  $('copy').onclick = () => clipboard(false);
  $('cut').onclick = () => clipboard(true);
  $('paste').onclick = paste;
  $('up').onclick = () => moveOrder(1);
  $('down').onclick = () => moveOrder(-1);
  $('keep').onclick = () => discard.close();
  $('leave').onclick = () => { discard.close(); close(); };
  $('blank').onclick = () => {
    if (!locked() && model().layers.length < layerLimit)
      add(layer(bitmap(), t.newLayer + ' ' + (++session.number)));
  };
  $('remove').onclick = () => {
    if (locked() || model().layers.length < 2) return;
    change();
    model().layers.splice(model().index, 1);
    model().index = Math.max(0, model().index - 1);
    model().selection = null;
    render();
  };
  $('size').oninput = () => { $('size-value').value = $('size').value; };
  $('size').oninput();
  $('opacity').oninput = () => {
    if (locked()) return;
    const opacity = Number($('opacity').value) / 100;
    if (active().opacity === opacity) return;
    if (!session.adjusting) change();
    session.adjusting = true;
    model().layers[model().index] = { ...active(), opacity };
    $('opacity-value').value = $('opacity').value + '%';
    draw();
  };
  $('opacity').onchange = $('opacity').onblur = () => {
    if (!session) return;
    session.adjusting = false;
    publish();
  };
  $('add').onclick = addPhoto;

  function transform(w, h, drawLayer) {
    if (locked()) return;
    if (w < 1 || h < 1 || w > 1024 || h > 1024) {
      message(t.transformSize, true);
      return;
    }
    change();
    Object.assign(model(), {
      width: w, height: h, selection: null,
      layers: model().layers.map(item => {
        const pixels = makeCanvas(w, h);
        drawLayer(pixels.getContext('2d'), item);
        return { ...item, pixels, x: 0, y: 0 };
      }),
    });
    trimHistory();
    render();
  }

  const numberField = (label, value, min = 1, max = 1024) =>
    ({ label, options: { type: 'number', min, max, step: 1, value } });

  function crop(x, y, w, h) {
    if (![x, y, w, h].every(Number.isInteger) || x < 0 || y < 0 || w < 1 || h < 1 ||
        x + w > width || y + h > height) throw new Error(t.cropError);
    if (!x && !y && w === width && h === height) return;
    transform(w, h, (target, item) => target.drawImage(item.pixels, item.x - x, item.y - y));
  }

  $('crop').onclick = () => startFrame('crop');

  function rotate(clockwise) {
    transform(height, width, (target, item) => {
      if (clockwise) target.translate(height, 0);
      else target.translate(0, width);
      target.rotate(clockwise ? Math.PI / 2 : -Math.PI / 2);
      target.drawImage(item.pixels, item.x, item.y);
    });
  }

  $('rotate').onclick = () => rotate(true);
  $('rotate-left').onclick = () => rotate(false);

  function resize(w, h) {
    if (![w, h].every(Number.isInteger) || w < 1 || h < 1 || w > 1024 || h > 1024)
      throw new Error(t.transformSize);
    if (w === width && h === height) return;
    transform(w, h, (target, item) => {
      target.imageSmoothingQuality = 'high';
      target.scale(w / width, h / height);
      target.drawImage(item.pixels, item.x, item.y);
    });
  }

  $('resize').onclick = () => operation(t.sizeExact, [numberField(t.width, width), numberField(t.height, height)],
    ([w, h]) => resize(Number(w), Number(h)));
  $('scale-apply').onclick = () => {
    const scale = Number($('scale').value);
    try {
      resize(Math.max(1, Math.round(width * scale)), Math.max(1, Math.round(height * scale)));
      $('scale').value = '1';
    } catch (error) { message(error.message, true); }
  };

  function operation(heading, fields, apply, preview) {
    const popup = document.createElement('dialog');
    popup.className = 'drive-form editor-operation';
    const title = document.createElement('h2');
    title.textContent = heading;
    popup.append(title);
    const controls = document.createElement('div');
    controls.className = 'drive-fields';
    popup.append(controls);
    const inputs = fields.map(field => {
      const row = document.createElement('label');
      row.textContent = field.label;
      const input = document.createElement(field.tag || 'input');
      Object.assign(input, field.options);
      row.append(input);
      controls.append(row);
      return input;
    });
    if (preview) {
      const sample = makeCanvas(Math.min(width, 256), Math.max(1, Math.round(height * Math.min(1, 256 / width))));
      sample.className = 'edit-operation-preview';
      sample.setAttribute('aria-label', t.preview);
      controls.append(sample);
      const drawPreview = () => preview(sample, inputs.map(input => input.value));
      for (const input of inputs) input.addEventListener('input', drawPreview);
      drawPreview();
    }
    const details = document.createElement('p');
    details.setAttribute('role', 'status');
    popup.append(details);
    const cancel = document.createElement('button');
    cancel.textContent = t.cancel;
    cancel.onclick = () => popup.close();
    const confirm = document.createElement('button');
    confirm.textContent = t.apply;
    confirm.onclick = async () => {
      cancel.disabled = confirm.disabled = true;
      try {
        await apply(inputs.map(input => input.value));
        popup.close();
      } catch (error) {
        details.textContent = Object.values(t).includes(error.message) ? error.message : (window.lagoonDrive?.errorText(error) || error.message);
      } finally {
        cancel.disabled = confirm.disabled = false;
      }
    };
    popup.addEventListener('cancel', event => { if (confirm.disabled) event.preventDefault(); });
    popup.addEventListener('close', () => popup.remove(), { once: true });
    popup.append(cancel, confirm);
    document.body.append(popup);
    popup.showModal();
  }

  const frame = $('frame'), caption = $('caption'), board = $('board');
  const axes = ['x', 'y', 'w', 'h'];
  for (const side of ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w']) {
    const handle = document.createElement('span');
    handle.dataset.grab = side;
    handle.style.left = side.includes('w') ? '0' : side.includes('e') ? '100%' : '50%';
    handle.style.top = side.includes('n') ? '0' : side.includes('s') ? '100%' : '50%';
    handle.style.cursor = side + '-resize';
    frame.append(handle);
  }
  const fontSize = () => clamp(Math.round(Number($('font').value)) || 12, 6, 128);
  function defaultTextBox(x, y, mark) {
    const w = Math.min(width, Math.max(100, Math.round(width * .55)));
    const h = Math.min(height, Math.ceil(fontSize() * 2.8));
    return { x: clamp(x ?? (mark ? width - w - 8 : 8), 0, width - w),
      y: clamp(y ?? (mark ? height - h - 8 : 8), 0, height - h), w, h };
  }
  function startFrame(mode) {
    if (!session || locked() || mode !== 'crop' && model().layers.length >= layerLimit) return;
    const isCrop = mode === 'crop';
    $('font').value = Math.max(12, Math.round(Math.min(width, height) / 16));
    setSwatch($('ink'), $('color').value);
    caption.value = '';
    caption.placeholder = t.editText;
    session.box = { mode, area: model().selection ? { ...model().selection } :
      isCrop ? { x: 0, y: 0, w: width, h: height } : defaultTextBox(null, null, mode === 'watermark') };
    $('mode').textContent = t[mode];
    $('tip').textContent = isCrop ? t.frameHint : t.typeHint;
    frame.classList.toggle('crop', isCrop);
    frame.hidden = $('inspector').hidden = false;
    $('type-controls').hidden = isCrop;
    dialog.classList.add('framing');
    message(isCrop ? t.frameHint : t.typeHint);
    publish();
    refreshFrame();
    if (!isCrop) caption.focus();
    else $('confirm').focus();
  }
  function refreshFrame() {
    if (!session?.box) return;
    const { area, mode } = session.box;
    const { x, y, w, h } = area;
    for (const key of axes) {
      const control = $(key);
      control.max = ({ x: width - 1, y: height - 1, w: width - x, h: height - y })[key];
      if (control !== document.activeElement) control.value = area[key];
    }
    Object.assign(frame.style, { left: x / width * 100 + '%', top: y / height * 100 + '%',
      width: w / width * 100 + '%', height: h / height * 100 + '%' });
    if (mode !== 'crop') {
      const size = fontSize(), scale = canvas.getBoundingClientRect().width / width;
      Object.assign(caption.style, { width: w + 'px', height: h + 'px',
        transform: 'scale(' + scale + ')', font: size + 'px/' + Math.ceil(size * 1.2) + 'px sans-serif',
        color: $('ink').value, opacity: mode === 'watermark' ? '.45' : '1',
        textAlign: mode === 'watermark' ? 'right' : 'left' });
    }
    draw();
  }
  new ResizeObserver(refreshFrame).observe(board);
  for (const key of axes) {
    $(key).oninput = () => {
      if (!session?.box || !$(key).value) return;
      const area = session.box.area;
      area[key] = clamp(Math.round(Number($(key).value)), Number($(key).min), Number($(key).max));
      area.w = Math.min(area.w, width - area.x);
      area.h = Math.min(area.h, height - area.y);
      refreshFrame();
    };
    $(key).onblur = () => { if (session?.box) $(key).value = session.box.area[key]; };
  }
  $('font').oninput = $('ink').oninput = refreshFrame;
  board.addEventListener('pointerdown', event => {
    const box = session?.box;
    if (!box || box.drag || event.button || event.target === caption) return;
    event.preventDefault();
    const { x, y, w, h } = box.area;
    const side = event.target.dataset.grab || (box.mode === 'crop' && frame.contains(event.target) &&
      (x || y || w < width || h < height) ? 'move' : 'new');
    box.drag = { side, start: position(event), id: event.pointerId, initial: { ...box.area } };
    board.setPointerCapture(event.pointerId);
  });
  function dragFrame(event) {
    const box = session?.box;
    if (!box?.drag || box.drag.id !== event.pointerId) return;
    const { side, start, initial: r } = box.drag;
    const point = position(event), dx = point.x - start.x, dy = point.y - start.y;
    if (side === 'move') {
      box.area = { ...r, x: clamp(r.x + dx, 0, width - r.w), y: clamp(r.y + dy, 0, height - r.h) };
    } else if (side === 'new') {
      if (Math.abs(dx) < 3 && Math.abs(dy) < 3)
        box.area = box.mode === 'crop' ? r : defaultTextBox(start.x, start.y, false);
      else box.area = { x: Math.min(width - 1, start.x, point.x), y: Math.min(height - 1, start.y, point.y),
        w: Math.max(1, Math.abs(dx)), h: Math.max(1, Math.abs(dy)) };
    } else {
      const left = side.includes('w') ? clamp(r.x + dx, 0, r.x + r.w - 1) : r.x;
      const top = side.includes('n') ? clamp(r.y + dy, 0, r.y + r.h - 1) : r.y;
      const right = side.includes('e') ? clamp(r.x + r.w + dx, left + 1, width) : r.x + r.w;
      const bottom = side.includes('s') ? clamp(r.y + r.h + dy, top + 1, height) : r.y + r.h;
      box.area = { x: left, y: top, w: right - left, h: bottom - top };
    }
    refreshFrame();
  }
  board.onpointermove = dragFrame;
  board.onpointerup = board.onpointercancel = board.onlostpointercapture = event => {
    const box = session?.box;
    if (!box?.drag || box.drag.id !== event.pointerId) return;
    if (event.type === 'pointerup') dragFrame(event);
    else box.area = box.drag.initial;
    box.drag = null;
    refreshFrame();
    if (box.mode !== 'crop') caption.focus();
  };
  function dismissFrame() {
    closePalette();
    session.box = null;
    frame.hidden = $('inspector').hidden = true;
    dialog.classList.remove('framing');
    caption.value = '';
    message();
    render();
  }
  $('cancel').onclick = dismissFrame;
  $('confirm').onclick = () => {
    if (!session?.box || session.box.drag) return;
    const { mode, area: { x, y, w, h } } = session.box;
    if (mode === 'crop') {
      dismissFrame();
      crop(x, y, w, h);
      return;
    }
    if (!caption.value.trim()) { caption.focus(); return; }
    const size = fontSize(), mark = mode === 'watermark';
    const pixels = makeCanvas(), target = pixels.getContext('2d');
    target.font = size + 'px sans-serif';
    target.fontKerning = 'none';
    target.textBaseline = 'middle';
    target.textAlign = mark ? 'right' : 'left';
    target.fillStyle = $('ink').value;
    const lines = [];
    for (const paragraph of caption.value.split('\n')) {
      let line = '';
      for (const ch of paragraph) {
        if (line && target.measureText(line + ch).width > w) {
          lines.push(line);
          line = '';
        }
        line += ch;
      }
      lines.push(line);
    }
    const step = Math.ceil(size * 1.2);
    if (lines.length * step > h || lines.some(line => target.measureText(line).width > w)) {
      message(t.moreSpace, true);
      return;
    }
    target.beginPath();
    target.rect(x, y, w, h);
    target.clip();
    lines.forEach((line, i) => target.fillText(line, mark ? x + w : x, y + (i + .5) * step));
    const item = layer(pixels, t[mode]);
    if (mark) item.opacity = .45;
    dismissFrame();
    add(item);
    setTool('move');
  };
  $('add-text').onclick = () => startFrame('addText');
  $('watermark').onclick = () => startFrame('watermark');
  $('correct').onclick = () => {
    if (locked()) return;
    const source = active().pixels;
    function correct(target, values) {
      const context = target.getContext('2d');
      context.clearRect(0, 0, target.width, target.height);
      context.filter = values.map((value, i) => ['brightness', 'contrast', 'saturate'][i] + '(' + Number(value) + '%)').join(' ');
      context.drawImage(source, 0, 0, target.width, target.height);
      context.filter = 'none';
    }
    operation(t.correct, ['brightness', 'contrast', 'saturation'].map(key =>
      ({ label: t[key], options: { type: 'range', min: 0, max: 200, value: 100 } })), values => {
      if (!session || values.every(value => +value === 100)) return;
      const pixels = makeCanvas();
      correct(pixels, values);
      change();
      model().layers[model().index] = { ...active(), pixels };
      trimHistory();
      render();
    }, correct);
  };
  $('project').onclick = () => {
    if (locked() || !window.lagoonDrive?.projects) return;
    const editing = session;
    operation(t.project, [{ label: t.projectTitle, options: { maxLength: 128, value: editing.projectTitle || editing.title } }],
      async ([title]) => {
        if (editing !== session || !title.trim()) throw new Error('drive_name');
        editing.saving = true;
        publish();
        try {
          const project = {
            version: 1, width, height, activeLayer: model().index,
            layers: model().layers.map(({ pixels, ...item }) => ({
              ...item,
              x: clamp(item.x, -width * 4, width * 4),
              y: clamp(item.y, -height * 4, height * 4),
              png: pixels.toDataURL('image/png').split(',')[1],
            })),
          };
          const id = await window.lagoonDrive.saveProject(title.trim(), editing.projectId || 0, project);
          if (session !== editing) return;
          editing.projectId = id;
          editing.projectTitle = title.trim();
          editing.savedRevision = model().revision;
          message(t.projectSaved);
        } finally {
          if (session === editing) {
            editing.saving = false;
            publish();
          }
        }
      });
  };

  window.addEventListener('lagoon-art-hidden', ({ detail }) => {
    if (session?.creditKeys?.includes(detail)) close();
  });
  for (const button of dialog.querySelectorAll('[data-tool]'))
    button.onclick = () => setTool(button.dataset.tool);

  window.cameraEditor = {
    open(file, image, credits, host, state) {
      if (session) return;
      width = canvas.width = image.naturalWidth;
      height = canvas.height = image.naturalHeight;
      canvas.classList.toggle('square', width === height);
      session = {
        id: file.id, host, title: host.label(file), sources: new Set([file.id]), credits: new Set(credits.split('\n').filter(Boolean)),
        current: { width, height, layers: [layer(bitmap(image), host.label(file))], index: 0, selection: null, revision: 0 },
        undo: [], redo: [], number: 1, revision: 0, savedRevision: 0, tool: 'brush',
      };
      $('file').textContent = host.label(file) + ' · ' + width + ' × ' + height;
      showCredits();
      message();
      this.update(state);
      render();
      dialog.showModal();
      window.lagoonDrive?.checkProjects();
    },
    async openProject(project, entry, credits, host, state) {
      if (session) throw new Error('busy');
      const { version, width: w, height: h, layers, activeLayer } = project;
      if (version !== 1 || !Number.isInteger(w) || !Number.isInteger(h) || w < 1 || h < 1 ||
          w > 1024 || h > 1024 || !Array.isArray(layers) || layers.length < 1 || layers.length > layerLimit)
        throw new Error('drive_project');
      const restored = await Promise.all(layers.map(async ({ png, ...item }) => {
        const image = new Image();
        const data = Uint8Array.from(atob(png), char => char.charCodeAt(0));
        const url = URL.createObjectURL(new Blob([data], { type: 'image/png' }));
        try {
          image.src = url;
          await image.decode();
          if (image.naturalWidth !== w || image.naturalHeight !== h) throw new Error('drive_project');
          const pixels = makeCanvas(w, h);
          pixels.getContext('2d').drawImage(image, 0, 0);
          return { ...item, pixels };
        } finally {
          URL.revokeObjectURL(url);
        }
      }));
      if (!window.lagoonBrowser.online || session) throw new Error('forbidden');
      session = {
        id: 0, host, title: entry.Name, projectTitle: entry.Name, projectId: entry.Owned ? entry.Id : 0,
        project: true, sources: new Set(), credits: new Set(credits.map(item => item.Title + ' — ' + item.Author)),
        creditKeys: credits.map(item => item.key),
        current: { width: w, height: h, layers: restored,
          index: Number.isInteger(activeLayer) ? clamp(activeLayer, 0, restored.length - 1) : restored.length - 1,
          selection: null, revision: 0 },
        undo: [], redo: [], number: restored.length, revision: 0, savedRevision: 0, tool: 'brush',
      };
      showCredits();
      message();
      this.update(state);
      render();
      dialog.showModal();
    },
    driveAccessChanged() { if (session) publish(); },
    closeDriveProject() { if (session?.project) close(); },
    update(state) {
      if (!session) return;
      const available = new Set(state.files.map(file => file.id));
      for (const id of session.sources) {
        if (!available.has(id)) {
          close();
          return false;
        }
      }
      session.online = state.online;
      session.available = Math.max(0, state.capacity - state.used);
      updatePhotos(state.files);
      publish();
    },
    language(lang) {
      t = text[lang] || text.ru;
      for (const node of document.querySelectorAll('[data-e]')) node.textContent = t[node.dataset.e];
      for (const node of document.querySelectorAll('[data-e-label]')) {
        node.setAttribute('aria-label', t[node.dataset.eLabel]);
        if (node.tagName !== 'CANVAS') node.title = t[node.dataset.eLabel];
      }
      if (session) layerList();
    },
  };
})();
