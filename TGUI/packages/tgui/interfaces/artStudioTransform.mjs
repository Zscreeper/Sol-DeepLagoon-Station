import { SIZE, copySurface } from './artStudioModel.mjs';

export const rectSelection = (a, b) => [
  { x: Math.floor(Math.min(a.x, b.x)), y: Math.floor(Math.min(a.y, b.y)) },
  { x: Math.ceil(Math.max(a.x, b.x)), y: Math.floor(Math.min(a.y, b.y)) },
  { x: Math.ceil(Math.max(a.x, b.x)), y: Math.ceil(Math.max(a.y, b.y)) },
  { x: Math.floor(Math.min(a.x, b.x)), y: Math.ceil(Math.max(a.y, b.y)) },
];
export function selectionPath(ctx, points) {
  ctx.beginPath(); points.forEach((p, i) => i ? ctx.lineTo(p.x, p.y) : ctx.moveTo(p.x, p.y)); ctx.closePath();
}
export function boundsOf(points) {
  const x = Math.min(...points.map(p => p.x)), y = Math.min(...points.map(p => p.y));
  return { x, y, width: Math.max(1, Math.max(...points.map(p => p.x)) - x), height: Math.max(1, Math.max(...points.map(p => p.y)) - y) };
}
export function makeTransform(source, selection, cells = 3) {
  const fragment = copySurface(source), cut = copySurface(source);
  if (selection) {
    const ctx = fragment.getContext('2d'); ctx.clearRect(0, 0, SIZE, SIZE);
    selectionPath(ctx, selection); ctx.fillStyle = '#fff'; ctx.fill();
    const coverage = ctx.getImageData(0, 0, SIZE, SIZE), ink = source.getContext('2d').getImageData(0, 0, SIZE, SIZE), remainder = cut.getContext('2d').getImageData(0, 0, SIZE, SIZE);
    // Unfeathered selection: each source pixel belongs to exactly one side.
    for (let i = 0; i < ink.data.length; i += 4) {
      if (coverage.data[i + 3] >= 128) remainder.data.fill(0, i, i + 4);
      else ink.data.fill(0, i, i + 4);
    }
    ctx.putImageData(ink, 0, 0); cut.getContext('2d').putImageData(remainder, 0, 0);
  }
  else cut.getContext('2d').clearRect(0, 0, SIZE, SIZE);
  let bounds;
  if (selection) bounds = boundsOf(selection);
  else {
    const pixels = source.getContext('2d').getImageData(0, 0, SIZE, SIZE).data;
    let left = SIZE, top = SIZE, right = 0, bottom = 0;
    for (let y = 0; y < SIZE; y++) for (let x = 0; x < SIZE; x++) if (pixels[(y * SIZE + x) * 4 + 3]) {
      left = Math.min(left, x); top = Math.min(top, y); right = Math.max(right, x + 1); bottom = Math.max(bottom, y + 1);
    }
    bounds = right > left ? { x: left, y: top, width: right - left, height: bottom - top } : { x: 0, y: 0, width: SIZE, height: SIZE };
  }
  const session = { source, fragment, cut, selection, bounds, dx: 0, dy: 0, sx: 1, sy: 1, angle: 0, cells, nodes: [] };
  resetMesh(session, cells); return session;
}
export function resetMesh(s, cells) {
  s.cells = cells; s.nodes = [];
  for (let y = 0; y <= cells; y++) for (let x = 0; x <= cells; x++) s.nodes.push({
    x: s.bounds.x + s.bounds.width * x / cells, y: s.bounds.y + s.bounds.height * y / cells,
  });
}
export function affinePoint(s, p) {
  const cx = s.bounds.x + s.bounds.width / 2, cy = s.bounds.y + s.bounds.height / 2;
  const x = (p.x - cx) * s.sx, y = (p.y - cy) * s.sy;
  return { x: cx + s.dx + x * Math.cos(s.angle) - y * Math.sin(s.angle), y: cy + s.dy + x * Math.sin(s.angle) + y * Math.cos(s.angle) };
}
export function transformHandles(s) {
  const b = s.bounds;
  return [{ x: b.x, y: b.y }, { x: b.x + b.width, y: b.y }, { x: b.x + b.width, y: b.y + b.height }, { x: b.x, y: b.y + b.height }].map(p => affinePoint(s, p));
}
function triangles(s, visit) {
  const n = s.cells, b = s.bounds;
  const source = (x, y) => ({ x: b.x + b.width * x / n, y: b.y + b.height * y / n });
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    const a = y * (n + 1) + x, c = a + n + 1;
    visit([source(x, y), source(x + 1, y), source(x + 1, y + 1)], [s.nodes[a], s.nodes[a + 1], s.nodes[c + 1]]);
    visit([source(x, y), source(x + 1, y + 1), source(x, y + 1)], [s.nodes[a], s.nodes[c + 1], s.nodes[c]]);
  }
}
function weights(p, a, b, c) {
  const d = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
  if (Math.abs(d) < 1e-8) return null;
  const u = ((b.y - c.y) * (p.x - c.x) + (c.x - b.x) * (p.y - c.y)) / d;
  const v = ((c.y - a.y) * (p.x - c.x) + (a.x - c.x) * (p.y - c.y)) / d;
  return [u, v, 1 - u - v];
}
export function transformedSelection(s, deform) {
  if (!s.selection) return null;
  if (!deform) return s.selection.map(p => affinePoint(s, p));
  const result = [];
  s.selection.forEach((p, i) => {
    const q = s.selection[(i + 1) % s.selection.length], steps = Math.min(Math.max(1, Math.floor(8192 / s.selection.length)), Math.max(1, Math.ceil(Math.hypot(q.x - p.x, q.y - p.y) / 8)));
    for (let j = 0; j < steps; j++) {
      const point = { x: p.x + (q.x - p.x) * j / steps, y: p.y + (q.y - p.y) * j / steps };
      let mapped;
      triangles(s, (src, dst) => {
        if (mapped) return;
        const w = weights(point, ...src);
        if (w && w.every(v => v >= -1e-6)) mapped = { x: w.reduce((v, k, n) => v + k * dst[n].x, 0), y: w.reduce((v, k, n) => v + k * dst[n].y, 0) };
      });
      result.push(mapped || point);
    }
  });
  return result;
}
// Inverse triangle rasterization avoids cracks between Canvas2D clipped triangles.
export function renderTransform(s, deform, pixel) {
  const result = copySurface(s.cut), ctx = result.getContext('2d');
  if (!deform) {
    const cx = s.bounds.x + s.bounds.width / 2, cy = s.bounds.y + s.bounds.height / 2;
    ctx.imageSmoothingEnabled = !pixel; ctx.translate(cx + s.dx, cy + s.dy); ctx.rotate(s.angle); ctx.scale(s.sx, s.sy);
    ctx.drawImage(s.fragment, -cx, -cy); return result;
  }
  const warped = copySurface(s.fragment), wc = warped.getContext('2d');
  const src = s.fragment.getContext('2d').getImageData(0, 0, SIZE, SIZE).data, out = wc.createImageData(SIZE, SIZE);
  triangles(s, (source, dest) => {
    const left = Math.max(0, Math.floor(Math.min(...dest.map(p => p.x)))), right = Math.min(SIZE, Math.ceil(Math.max(...dest.map(p => p.x))));
    const top = Math.max(0, Math.floor(Math.min(...dest.map(p => p.y)))), bottom = Math.min(SIZE, Math.ceil(Math.max(...dest.map(p => p.y))));
    for (let y = top; y < bottom; y++) for (let x = left; x < right; x++) {
      const w = weights({ x: x + .5, y: y + .5 }, ...dest);
      if (!w || w.some(v => v < -1e-7)) continue;
      const sx = w.reduce((v, k, i) => v + k * source[i].x, 0), sy = w.reduce((v, k, i) => v + k * source[i].y, 0), offset = (y * SIZE + x) * 4;
      if (pixel) {
        const i = (Math.min(SIZE - 1, Math.max(0, Math.floor(sy))) * SIZE + Math.min(SIZE - 1, Math.max(0, Math.floor(sx)))) * 4;
        out.data.set(src.subarray(i, i + 4), offset);
      } else {
        const ix = Math.floor(sx - .5), iy = Math.floor(sy - .5), fx = sx - .5 - ix, fy = sy - .5 - iy;
        let alpha = 0; const rgb = [0, 0, 0];
        for (let dy = 0; dy <= 1; dy++) for (let dx = 0; dx <= 1; dx++) {
          const xx = ix + dx, yy = iy + dy;
          if (xx < 0 || yy < 0 || xx >= SIZE || yy >= SIZE) continue;
          const i = (yy * SIZE + xx) * 4, a = src[i + 3] * (dx ? fx : 1 - fx) * (dy ? fy : 1 - fy);
          alpha += a; for (let c = 0; c < 3; c++) rgb[c] += src[i + c] * a;
        }
        for (let c = 0; c < 3; c++) out.data[offset + c] = alpha ? rgb[c] / alpha : 0;
        out.data[offset + 3] = alpha;
      }
    }
  });
  wc.putImageData(out, 0, 0); ctx.drawImage(warped, 0, 0); return result;
}
