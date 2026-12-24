// Production editor interactions plus raster invariants in a real Canvas2D implementation.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const root = path.resolve(__dirname, '../..'), assets = path.join(root, 'Resources/Web/DeepLagoon');
const models = path.join(root, 'TGUI/packages/tgui/interfaces');
const output = path.join(root, '.local/codex/art-upgrade'); fs.mkdirSync(output, { recursive: true });
const labels = Object.fromEntries([...fs.readFileSync(path.join(root, 'Resources/Locale/ru-RU/_DeepLagoon/art.ftl'), 'utf8').matchAll(/^dl-art-ui-([\w-]+) = (.*)$/gm)].map(m => [m[1], m[2]]));
const server = http.createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost').pathname;
  const model = url.startsWith('/models/'), base = model ? models : assets;
  const file = path.resolve(base, '.' + (model ? url.slice(7) : url));
  if (!file.startsWith(base + path.sep) || !fs.existsSync(file)) return res.writeHead(404).end();
  res.setHeader('Content-Type', /\.m?js$/.test(file) ? 'application/javascript' : file.endsWith('.html') ? 'text/html' : 'text/css');
  fs.createReadStream(file).pipe(res);
});
(async () => {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || 'msedge', headless: true });
  const page = await browser.newPage({ viewport: { width: 1100, height: 800 } });
  const errors = []; page.on('pageerror', e => errors.push(String(e)));
  try {
    await page.addInitScript(() => {
      window.__sent = [];
      const Original = window.Image;
      window.Image = class extends Original {
        set src(url) {
          if (!url.startsWith('res://deeplagoon/Web/DeepLagoon/bridge?')) { super.src = url; return; }
          const [type, payload] = url.split('?')[1].split('&'); window.__sent.push({ type: decodeURIComponent(type), payload: JSON.parse(decodeURIComponent(payload)) });
          queueMicrotask(() => this.onload?.(new Event('load')));
        }
        get src() { return super.src; }
      };
    });
    await page.goto(`http://127.0.0.1:${server.address().port}/interface.html`);
    await page.waitForFunction(() => window.__tguiAppBooted__);
    const raster = await page.evaluate(async () => {
      const m = await import('/models/artStudioModel.mjs'), t = await import('/models/artStudioTransform.mjs');
      const source = m.makeLayer('test').ink, ctx = source.getContext('2d');
      ctx.fillStyle = '#ff0000'; ctx.fillRect(100, 100, 80, 80); ctx.fillStyle = '#0000ff'; ctx.fillRect(300, 100, 80, 80);
      const selection = t.rectSelection({ x: 90, y: 90 }, { x: 190, y: 190 });
      const session = t.makeTransform(source, selection), identity = t.renderTransform(session, false, true).toDataURL() === source.toDataURL();
      const meshIdentity = t.renderTransform(session, true, true).toDataURL() === source.toDataURL();
      session.dx = 100;
      const moved = t.renderTransform(session, false, true).getContext('2d'), at = (c, x, y) => [...c.getImageData(x, y, 1, 1).data];
      const preserveOutside = at(moved, 330, 130), cut = at(moved, 130, 130), destination = at(moved, 230, 130);
      const lasso = [{ x: 110.3, y: 105.7 }, { x: 177.1, y: 115.1 }, { x: 149.4, y: 175.8 }];
      const lassoIdentity = t.renderTransform(t.makeTransform(source, lasso), false, true).toDataURL() === source.toDataURL();
      const brush = m.makeLayer('pressure').ink, bc = brush.getContext('2d');
      const options = { color: '#000000', size: 40, flow: 1, shape: 'round', pressureSize: true, pressureOpacity: true };
      const stroke = m.beginStroke(bc, m.copySurface(brush));
      m.extendStroke(stroke, { x: 100, y: 300 }, { x: 100, y: 300 }, options, .2, .2);
      m.extendStroke(stroke, { x: 300, y: 300 }, { x: 300, y: 300 }, options, 1, 1);
      const weak = at(bc, 100, 300)[3], strong = at(bc, 300, 300)[3], weakEdge = at(bc, 110, 300)[3], strongEdge = at(bc, 310, 300)[3];
      const pixels = m.makeLayer('pixel').ink, pc = pixels.getContext('2d'), ps = m.beginStroke(pc, m.copySurface(pixels));
      const po = { ...options, pixel: true, size: 1, flow: .5, pressureSize: false, pressureOpacity: false };
      m.extendStroke(ps, { x: 20.25, y: 20.25 }, { x: 30.25, y: 20.25 }, po);
      m.extendStroke(ps, { x: 30.25, y: 20.25 }, { x: 20.25, y: 20.25 }, po);
      const pixelAlpha = at(pc, 25, 20)[3], pixelNeighbor = at(pc, 25, 21)[3];
      const clipped = m.makeLayer('clip').ink, cc = clipped.getContext('2d'), cs = m.beginStroke(cc, m.copySurface(clipped), selection);
      m.extendStroke(cs, { x: 50, y: 140 }, { x: 240, y: 140 }, { ...options, pressureSize: false, pressureOpacity: false });
      return { identity, meshIdentity, lassoIdentity, preserveOutside, cut, destination, weak, strong, weakEdge, strongEdge, pixelAlpha, pixelNeighbor, inside: at(cc, 140, 140)[3], outside: at(cc, 200, 140)[3], png: m.encode(source) };
    });
    assert.equal(raster.identity, true); assert.equal(raster.meshIdentity, true); assert.equal(raster.lassoIdentity, true);
    assert.deepEqual(raster.preserveOutside, [0, 0, 255, 255]); assert.equal(raster.cut[3], 0); assert.deepEqual(raster.destination, [255, 0, 0, 255]);
    assert.ok(raster.weak >= 49 && raster.weak <= 53); assert.equal(raster.strong, 255); assert.equal(raster.weakEdge, 0); assert.equal(raster.strongEdge, 255);
    assert.ok(raster.pixelAlpha >= 127 && raster.pixelAlpha <= 128); assert.equal(raster.pixelNeighbor, 0); assert.equal(raster.inside, 255); assert.equal(raster.outside, 0);
    const document = JSON.stringify({ version: 1, title: 'Инструменты', layers: [{ name: 'Слой 1', visible: true, opacity: 1, png: raster.png, mask: '' }] });
    const data = { document, savedDocument: document, revision: 1, result: 0, labels, color: '#ff0000', tool: 'brush', maxDocument: 8388608, chunkSize: 5000 };
    await page.evaluate(data => window.update(JSON.stringify({ type: 'update', payload: { replaceData: true, config: { interface: 'ArtStudio', status: 2, window: { key: 'test', fancy: false } }, data } })), data);
    const button = name => page.getByRole('button', { name: labels[name], exact: true });
    await button('rect').waitFor(); await page.waitForFunction(() => !document.querySelector('.ArtStudio__tools button:nth-child(3)').disabled);
    const settled = () => page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    const image = () => page.locator('.ArtStudio canvas').evaluate(c => c.toDataURL());
    const point = async (x, y) => { const r = await page.locator('.ArtStudio canvas').boundingBox(); return { x: r.x + x / 768 * r.width, y: r.y + y / 768 * r.height }; };
    const drag = async (a, b) => { const p = await point(...a), q = await point(...b); await page.mouse.move(p.x, p.y); await page.mouse.down(); await page.mouse.move(q.x, q.y, { steps: 8 }); await page.mouse.up(); await settled(); };
    await page.getByRole('combobox', { name: labels['pen-pressure'], exact: true }).click();
    assert.equal(await page.getByRole('option', { name: labels['pressure-both'], exact: true }).getAttribute('aria-selected'), 'true'); await page.keyboard.press('Escape');
    const original = await image();
    await button('rect').click(); await drag([90, 90], [190, 190]);
    assert.equal(await page.locator('.ArtStudio__selection').count(), 1);
    await button('move').click(); await drag([140, 140], [240, 140]);
    assert.notEqual(await image(), original); assert.equal(await button('save').isDisabled(), true);
    await page.keyboard.press('Escape'); await settled(); assert.equal(await image(), original, 'Cancel leaves the document intact');
    await drag([140, 140], [240, 140]); await page.keyboard.press('Enter'); await settled();
    const moved = await image(); assert.notEqual(moved, original);
    await page.keyboard.press('Control+z'); await settled(); assert.equal(await image(), original);
    await page.keyboard.press('Control+y'); await settled(); assert.equal(await image(), moved);
    await button('transform').click(); await button('begin-transform').click();
    await button('flip-x').click(); await button('rotate-90').click();
    await page.screenshot({ path: path.join(output, 'transform.png') });
    await page.keyboard.press('Escape'); await settled(); assert.equal(await image(), moved);
    await button('begin-transform').click();
    const corner = await page.locator('.ArtStudio__overlay circle').first().evaluate(n => [+n.getAttribute('cx'), +n.getAttribute('cy')]);
    await drag(corner, [corner[0] - 25, corner[1] - 25]);
    assert.notEqual(await image(), moved, 'Corner handles scale the artwork');
    const rotation = await page.locator('.ArtStudio__rotation').evaluate(n => [+n.getAttribute('cx'), +n.getAttribute('cy')]);
    await drag(rotation, [rotation[0] + 50, rotation[1] + 25]);
    await page.keyboard.press('Enter'); await settled(); assert.notEqual(await image(), moved);
    await page.keyboard.press('Control+z'); await settled(); assert.equal(await image(), moved, 'Scale and rotation are one undo step');
    await button('deform').click(); await button('begin-transform').click();
    assert.equal(await page.locator('.ArtStudio__overlay circle').count(), 16);
    const nodes = await page.locator('.ArtStudio__overlay circle').evaluateAll(ns => ns.map(n => [+n.getAttribute('cx'), +n.getAttribute('cy')]));
    await drag(nodes[5], [nodes[5][0] + 45, nodes[5][1] + 35]);
    assert.notEqual(await image(), moved, 'Mesh node changes the preview');
    await page.screenshot({ path: path.join(output, 'deform.png') });
    await page.keyboard.press('Enter'); await settled(); const deformed = await image();
    await page.keyboard.press('Control+z'); await settled(); assert.equal(await image(), moved);
    await page.keyboard.press('Control+y'); await settled(); assert.equal(await image(), deformed);
    await button('lasso').click(); await drag([95, 95], [195, 195]); await button('deselect').click();
    await page.getByRole('checkbox', { name: labels['pixel-mode'], exact: true }).check();
    await button('brush').click(); await page.getByRole('slider', { name: labels.size, exact: true }).fill('1');
    await drag([450, 450], [470, 450]);
    await button('save').click(); await page.getByRole('dialog').getByRole('button', { name: labels.save, exact: true }).click();
    await page.waitForFunction(() => { const a = window.__sent.filter(m => m.type === 'act/save'); return a.length && a.at(-1).payload.index + 1 === a.at(-1).payload.count; });
    const saved = await page.evaluate(() => JSON.parse(window.__sent.filter(m => m.type === 'act/save').map(m => m.payload.text).join('')));
    assert.equal(saved.version, 1); assert.ok(saved.layers[0].png); assert.deepEqual(errors, []);
    const roundTrip = await page.evaluate(async project => {
      const m = await import('/models/artStudioModel.mjs'), loaded = await m.loadProject(JSON.stringify(project));
      const c = document.createElement('canvas'); c.width = c.height = 768; m.compose(loaded.layers, c.getContext('2d')); return c.toDataURL();
    }, saved);
    assert.equal(roundTrip, await image(), 'The saved document reopens with the same pixels');
    fs.writeFileSync(path.join(output, 'results.json'), JSON.stringify({ passed: true, raster: { ...raster, png: undefined }, errors }, null, 2));
    console.log('PASS: pressure size+opacity, crisp pixel coverage, selection clipping, move, transform controls, mesh preview, apply/cancel, undo/redo, save');
  } catch (e) { await page.screenshot({ path: path.join(output, 'failure.png') }); throw e; }
  finally { await browser.close(); server.close(); }
})().catch(e => { console.error(e); server.close(); process.exitCode = 1; });
