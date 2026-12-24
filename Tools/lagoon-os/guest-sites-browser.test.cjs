// Real browser document and QuickJS WASM, simulated permission-checked message / media transport.
const path = require('node:path');
const fs = require('node:fs');
const assert = require('node:assert/strict');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const root = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const metadata = { id: 61, version: 3, current: 3, status: 'live', slug: 'reef', title: 'Reef <b>HTML</b>',
  tags: 'sea', description: 'Океан без границ', created: 1800000000 };
const files = new Map(), actions = [], errors = [];
let tx = 0, progress = '{}', version = 0;
const documentBytes = Buffer.from('<h1>Reef</h1><script>localStorage.setItem("n", String(1 + Number(localStorage.getItem("n") || 0)))</script>');

async function setup(browser, admin) {
  const page = await browser.newPage({ viewport: { width: 968, height: 630 } });
  page.setDefaultTimeout(10000);
  page.on('pageerror', err => errors.push(err.message));
  page.on('console', msg => { if (msg.type() === 'error') errors.push(msg.text()); });
  await page.addInitScript(() => {
    const attach = Element.prototype.attachShadow;
    Element.prototype.attachShadow = function (options) {
      const shadow = attach.call(this, options);
      if (this.className === 'lagoon-guest') window.testGuest = shadow;
      return shadow;
    };
    window.fetch = () => Promise.reject(new Error('Use XHR with res://'));
    window.vms = { running: 0, max: 0, starts: 0 };
    const RealWorker = Worker;
    window.Worker = class extends RealWorker {
      constructor(url) {
        super(url);
        window.vms.starts++;
        window.vms.max = Math.max(window.vms.max, ++window.vms.running);
      }
      terminate() { window.vms.running--; super.terminate(); }
    };
  });
  const reply = (id, value) => page.evaluate(([i, v]) => window.lagoonSites.reply(i, v), [id, value]);
  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    const file = url.pathname.substring(1);
    if (file === 'cmd') return route.fulfill({ body: '1' });
    if (file.startsWith('web-site.')) {
      const req = JSON.parse(Buffer.from(file.substring(9), 'base64url'));
      if (req.site === 16 && req.action === 'search') {
        await route.fulfill({ status: 204 });
        await reply(req.request, { ok: true, rows: [] });
        return;
      }
      assert.equal(req.site, 19);
      actions.push(req);
      await route.fulfill({ status: 204 });
      let result = { ok: true };
      switch (req.action) {
        case 'search':
        case 'list':
        case 'versions':
          result.rows = [metadata];
          break;
        case 'reports':
          result.rows = [{ ...metadata, siteId: metadata.id, id: 91, reporter: 'ss14-fixture', reason: 'Reason' }];
          break;
        case 'bookmark': result.rows = req.enabled ? [req.address] : []; break;
        case 'open':
          assert(admin || !req.version);
          files.set(++tx, req.address === 'orbit' ?
            fs.readFileSync(path.resolve(__dirname, '../lagoon-html/examples/orbit.html')) : documentBytes);
          result = { ...result, ...metadata, transfer: tx, persistent: !admin, save: admin ? '{}' : progress,
            saveVersion: admin ? 0 : version };
          break;
        case 'check': result.version = 3; break;
        case 'save':
          assert(!admin);
          assert.equal(req.after, version);
          progress = Buffer.from(req.text, 'base64').toString('utf8');
          result.saveVersion = ++version;
          break;
        case 'report': assert(!admin); break;
        case 'hide':
        case 'resolve': assert(admin); break;
        default: assert.fail(req.action);
      }
      if (!page.isClosed()) await reply(req.request, result);
      return;
    }
    if (file === 'guest-data') {
      const key = Number(url.searchParams.get('id'));
      const bytes = files.get(key);
      assert(files.delete(key));
      return route.fulfill({ contentType: 'application/octet-stream', body: bytes });
    }
    assert.match(file, /^[a-z-]+\.(html|css|js)$/);
    return route.fulfill({ path: path.join(root, file) });
  });
  await page.goto(origin + '/index.html');
  if (admin) await page.evaluate(() => window.lagoonBrowser.admin('ru'));
  else {
    await page.evaluate(() => {
      window.camera.state({ computer: true, laptop: true, online: true, battery: 88, capacity: 134217728, used: 0,
        paired: false, source: [], files: [], capture: 0, recording: false, uploading: false, streamLinked: false,
        streamMounted: false, streamReady: false, streamTitle: '' });
      window.lagoonNetwork(true);
    });
    await page.locator('#shortcuts [data-open=browser]').click();
  }
  const go = async text => {
    const input = page.locator('.lb-address input');
    await input.fill(text);
    await input.press('Enter');
  };
  return { page, go, reply };
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const { page, go, reply } = await setup(browser, false);
    const control = key => page.locator('[data-action=' + key + ']');
    const btn = name => page.getByRole('button', { name, exact: true });
    const check = () => page.locator('.gs-bar').getByText('Сохранено').waitFor();
    await go('reef.sites.dl/?version=4');
    assert(!actions.some(r => r.action === 'open'));
    await go('sea');
    await page.locator('.lb-result-title', { hasText: metadata.title }).click();
    await check();
    assert.equal(JSON.parse(progress).n, '1');
    assert.equal(await page.locator('.gs-bar strong').textContent(), 'Независимый сайт · не вводите пароли');
    await control('bookmark').click();
    await page.waitForFunction(() => document.querySelector('[data-action=bookmark]').getAttribute('aria-pressed') === 'true');
    await btn('Пожаловаться').click();
    await page.locator('.gs-dialog textarea').fill('Нарушение');
    await btn('Отправить').click();
    await btn('Жалоба отправлена').waitFor();
    assert.equal(actions.find(r => r.action === 'report').version, 3);
    await control('add-tab').click();
    await control('bookmarks').click();
    await page.locator('.lb-bookmark-row').getByText('reef.sites.dl').waitFor();
    await page.locator('.lb-tab-select').first().click();
    await check();
    await page.evaluate(() => window.lagoonNetwork(false));
    await page.locator('.lb-offline').waitFor();
    await page.evaluate(() => window.lagoonNetwork(true));
    await check();
    assert.equal(await page.evaluate(() => window.vms.starts), 1);
    await reply(0, { site: 19, id: 61 });
    await page.locator('.gs-failure').waitFor();
    assert.equal(await page.evaluate(() => window.vms.running), 0);
    await control('reload').click();
    await check();
    assert.equal(JSON.parse(progress).n, '2');
    for (const slug of ['a','b','c']) {
      await control('add-tab').click();
      await go(slug + '.sites.dl');
      await page.locator('.lagoon-guest').waitFor();
      await page.waitForTimeout(300);
    }
    assert.equal(await page.evaluate(() => window.vms.running), 3);
    assert.equal(await page.evaluate(() => window.vms.max), 3);
    const starts = await page.evaluate(() => window.vms.starts);
    await page.locator('.lb-tab-select', { hasText: 'a.sites.dl' }).click();
    await page.locator('.lagoon-guest').waitFor();
    assert.equal(await page.evaluate(() => window.vms.starts), starts);
    await page.evaluate(() => { const real = Date.now; Date.now = () => real() + 121000; });
    await page.locator('.lb-tab-select', { hasText: 'b.sites.dl' }).click();
    await page.locator('.lagoon-guest').waitFor();
    assert.equal(await page.evaluate(() => window.vms.starts), starts + 1);
    await page.locator('[data-app=browser] .os-close').click();
    assert.equal(await page.evaluate(() => window.vms.running), 0);
    await page.locator('#shortcuts [data-open=browser]').click();
    await go('orbit.sites.dl');
    await page.waitForFunction(() => {
      const field = window.testGuest?.querySelector('canvas');
      return field && field.getContext('2d').getImageData(240, 269, 1, 1).data[2] > 200;
    });
    for (const [width, height] of [[1200, 800], [875, 548]]) {
      await page.setViewportSize({ width, height });
      await page.waitForFunction(() => {
        const guest = window.testGuest, rect = guest.host.parentNode.getBoundingClientRect();
        const field = guest.querySelector('canvas').getBoundingClientRect();
        return guest.host.scrollHeight <= guest.host.clientHeight + 1 && field.height > 100 &&
          field.bottom <= Math.min(innerHeight, rect.bottom) + 1 && field.top >= rect.top;
      });
      if (process.env.LAGOON_TEST_SCREENSHOTS)
        await page.screenshot({ path: path.join(process.env.LAGOON_TEST_SCREENSHOTS, 'orbit-' + width + '.png') });
    }
    await page.unrouteAll({ behavior: 'wait' });
    await page.close();

    const staff = await setup(browser, true);
    await staff.go('sites.dl');
    await staff.page.getByRole('button', { name: 'Все сайты' }).click();
    await staff.page.getByRole('button', { name: 'Версии', exact: true }).click();
    await staff.page.getByRole('button', { name: 'Просмотр версии' }).click();
    await staff.page.locator('.lagoon-guest').waitFor();
    assert.equal(actions.filter(r => r.action === 'open').at(-1).version, 3);
    await staff.page.getByRole('button', { name: 'Каталог', exact: true }).click();
    await staff.page.getByRole('button', { name: 'Жалобы', exact: true }).click();
    await staff.page.getByRole('button', { name: 'Скрыть сайт' }).click();
    await staff.page.locator('.gs-dialog textarea').fill('Проверено');
    await staff.page.locator('.gs-dialog button[type=submit]').click();
    await staff.page.locator('.gs-dialog').waitFor({ state: 'detached' });
    assert.equal(actions.find(r => r.action === 'hide')?.id, metadata.id);
    await staff.page.getByRole('button', { name: 'Скрыть сайт' }).waitFor();
    await staff.page.unrouteAll({ behavior: 'wait' });
    assert.deepEqual(errors, []);
    console.log('PASS guest sites — search, private preview, progress, bookmarks, LRU, reconnect, revocation, reports and moderation');
  } finally { await browser.close(); }
})().catch(err => { console.error(err); process.exitCode = 1; });
