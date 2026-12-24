const size = 256;
export const makeCanvas = () => { const c = document.createElement('canvas'); c.width = c.height = size; return c; };
export const makeLayer = (name = 'Слой') => ({ name, visible: true, opacity: 1, useBase: false, strokes: [], normal: makeCanvas(), glow: makeCanvas() });
// Pixel-mode points are in body coordinates, not in the 256x256 artwork texture.
function bodyPixelCells(stroke) {
  const { grid } = stroke, diameter = Math.max(1, Math.round(stroke.width * size)), offset = Math.floor(diameter / 2), cells = new Set();
  const coordinate = (v, n) => Math.max(0, Math.min(n - 1, Math.floor(v * n)));
  for (let i = 0; i < Math.max(1, stroke.points.length - 1); i++) {
    const a = stroke.points[i], b = stroke.points[Math.min(i + 1, stroke.points.length - 1)];
    let x = coordinate(a[0], grid.width), y = coordinate(a[1], grid.height);
    const bx = coordinate(b[0], grid.width), by = coordinate(b[1], grid.height), dx = Math.abs(bx - x), dy = -Math.abs(by - y), sx = x < bx ? 1 : -1, sy = y < by ? 1 : -1;
    let error = dx + dy;
    while (true) {
      for (let yy = Math.max(0, y - offset); yy < Math.min(grid.height, y - offset + diameter); yy++)
        for (let xx = Math.max(0, x - offset); xx < Math.min(grid.width, x - offset + diameter); xx++) cells.add(yy * grid.width + xx);
      if (x === bx && y === by) break;
      const e = 2 * error; if (e >= dy) { error += dy; x += sx; } if (e <= dx) { error += dx; y += sy; }
    }
  }
  return cells;
}
export function strokeWork(stroke) {
  if (stroke.pixel && stroke.grid) {
    const diameter = Math.max(1, Math.round(stroke.width * size));
    let stamps = 0;
    for (let i = 0; i < Math.max(1, stroke.points.length - 1); i++) {
      const a = stroke.points[i], b = stroke.points[Math.min(i + 1, stroke.points.length - 1)], g = stroke.grid;
      const cell = (v, n) => Math.max(0, Math.min(n - 1, Math.floor(v * n)));
      stamps += Math.max(Math.abs(cell(a[0], g.width) - cell(b[0], g.width)), Math.abs(cell(a[1], g.height) - cell(b[1], g.height))) + 1;
    }
    return size * size + stamps * diameter * diameter;
  }
  if (stroke.pixel) {
    const diameter = Math.max(1, Math.round(stroke.width * size));
    let stamps = 1;
    for (let i = 1; i < stroke.points.length; i++) stamps += Math.max(Math.abs(Math.min(255, Math.floor(stroke.points[i][0] * size)) - Math.min(255, Math.floor(stroke.points[i - 1][0] * size))), Math.abs(Math.min(255, Math.floor(stroke.points[i][1] * size)) - Math.min(255, Math.floor(stroke.points[i - 1][1] * size)))) + 1;
    return stamps * diameter * diameter;
  }
  let work = 0; const radius = Math.max(.5, stroke.width * size / 2);
  const bound = value => Math.max(0, Math.min(size, value));
  for (let i = 0; i < Math.max(1, stroke.points.length - 1); i++) {
    const a = stroke.points[i], b = stroke.points[Math.min(i + 1, stroke.points.length - 1)];
    work += (bound(Math.ceil(Math.max(a[0], b[0]) * size + radius + 1)) - bound(Math.floor(Math.min(a[0], b[0]) * size - radius - 1)))
      * (bound(Math.ceil(Math.max(a[1], b[1]) * size + radius + 1)) - bound(Math.floor(Math.min(a[1], b[1]) * size - radius - 1)));
  }
  return work;
}
export function paint(ctx, stroke, luminous) {
  const points = stroke.points;
  ctx.globalCompositeOperation = stroke.erase || stroke.glow !== luminous ? 'destination-out' : 'source-over';
  ctx.strokeStyle = ctx.fillStyle = stroke.color;
  if (stroke.pixel && stroke.grid) {
    const cells = bodyPixelCells(stroke), g = stroke.grid, angle = g.rotation * Math.PI / 180, cos = Math.cos(angle), sin = Math.sin(angle);
    for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
      const dx = ((x + .5) / size - .5) * (g.mirrored ? -1 : 1), dy = (y + .5) / size - .5;
      const bx = g.x + (dx * cos - dy * sin) * g.scale, by = g.y + (dx * sin + dy * cos) * g.scale;
      if (bx >= 0 && bx < 1 && by >= 0 && by < 1 && cells.has(Math.floor(by * g.height) * g.width + Math.floor(bx * g.width))) ctx.fillRect(x, y, 1, 1);
    }
    ctx.globalCompositeOperation = 'source-over'; return;
  }
  if (stroke.pixel) {
    const diameter = Math.max(1, Math.round(stroke.width * size)), offset = Math.floor(diameter / 2);
    // Same integer Bresenham rasterizer as the authoritative server recipe.
    const coverage = new Set();
    const stamp = (x, y) => {
      for (let yy = Math.max(0, y - offset); yy < Math.min(size, y - offset + diameter); yy++)
        for (let xx = Math.max(0, x - offset); xx < Math.min(size, x - offset + diameter); xx++) coverage.add(yy * size + xx);
    };
    for (let i = 0; i < Math.max(1, points.length - 1); i++) {
      const a = points[i], b = points[Math.min(i + 1, points.length - 1)];
      let x = Math.min(255, Math.floor(a[0] * size)), y = Math.min(255, Math.floor(a[1] * size));
      const bx = Math.min(255, Math.floor(b[0] * size)), by = Math.min(255, Math.floor(b[1] * size)), dx = Math.abs(bx - x), dy = -Math.abs(by - y), sx = x < bx ? 1 : -1, sy = y < by ? 1 : -1;
      let error = dx + dy;
      while (true) { stamp(x, y); if (x === bx && y === by) break; const e = 2 * error; if (e >= dy) { error += dy; x += sx; } if (e <= dx) { error += dx; y += sy; } }
    }
    coverage.forEach(p => ctx.fillRect(p % size, Math.floor(p / size), 1, 1));
    ctx.globalCompositeOperation = 'source-over'; return;
  }
  ctx.lineWidth = stroke.width * size; ctx.lineJoin = ctx.lineCap = 'round';
  ctx.beginPath();
  if (points.length === 1) { ctx.arc(points[0][0] * size, points[0][1] * size, ctx.lineWidth / 2, 0, Math.PI * 2); ctx.fill(); }
  else { points.forEach((p, i) => i ? ctx.lineTo(p[0] * size, p[1] * size) : ctx.moveTo(p[0] * size, p[1] * size)); ctx.stroke(); }
  ctx.globalCompositeOperation = 'source-over';
}
export function flatten(layers, active = -1, draft = null) {
  const result = [makeCanvas(), makeCanvas()];
  layers.forEach((layer, index) => {
    if (!layer.visible) return;
    const channels = [layer.normal, layer.glow];
    const source = draft && index === active ? channels.map((c, i) => {
      const copy = makeCanvas(); const ctx = copy.getContext('2d'); ctx.drawImage(c, 0, 0); paint(ctx, draft, !!i); return copy;
    }) : channels;
    result.forEach((c, i) => {
      const ctx = c.getContext('2d'); ctx.globalAlpha = layer.opacity;
      ctx.globalCompositeOperation = 'destination-out'; ctx.drawImage(source[1 - i], 0, 0);
      ctx.globalCompositeOperation = 'source-over'; ctx.drawImage(source[i], 0, 0); ctx.globalAlpha = 1;
    });
  });
  return result;
}
export const cloneLayers = layers => layers.map(l => {
  const copy = makeLayer(l.name); copy.visible = l.visible; copy.opacity = l.opacity;
  copy.useBase = l.useBase; copy.strokes = l.strokes.map(s => ({ ...s, points: s.points.map(p => [...p]) }));
  copy.normal.getContext('2d').drawImage(l.normal, 0, 0); copy.glow.getContext('2d').drawImage(l.glow, 0, 0); return copy;
});
export async function loadBitmap(canvas, png) {
  if (!png) return;
  const image = new Image(); image.src = 'data:image/png;base64,' + png; await image.decode();
  canvas.getContext('2d').drawImage(image, 0, 0, size, size);
}
export function encodeBitmap(canvas) {
  const bytes = canvas.getContext('2d').getImageData(0, 0, size, size).data;
  if (!bytes.some((v, i) => i % 4 === 3 && v)) return '';
  return canvas.toDataURL('image/png').split(',')[1];
}
