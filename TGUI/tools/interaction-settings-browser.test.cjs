const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const repo = path.resolve(__dirname, '../..');
const root = path.join(repo, 'Resources/Web/DeepLagoon');
const labels = Object.fromEntries(['interaction_panel.ftl', 'interaction-settings.ftl', 'lustwish-equipment.ftl', 'lustwish-studio.ftl', 'body-customization.ftl', 'bluemoon-physiology.ftl'].flatMap(file =>
  [...fs.readFileSync(path.join(repo, 'Resources/Locale/ru-RU/_DeepLagoon', file), 'utf8')
    .matchAll(/^dl-interaction-panel-([\w-]+)\s*=\s*(.+)$/gm)].map(m => [m[1], m[2].trim()])));
(async () => {
  const server = http.createServer((request, response) => {
    const file = path.resolve(root, '.' + new URL(request.url, 'http://localhost').pathname);
    if (!file.startsWith(root + path.sep) || !fs.existsSync(file)) return response.writeHead(404).end();
    response.setHeader('Content-Type', ({ '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css' })[path.extname(file)] || 'application/octet-stream');
    response.end(fs.readFileSync(file));
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  let browser;
  try {
    browser = await chromium.launch({ channel: 'msedge', headless: true });
    const page = await browser.newPage({ viewport: { width: 420, height: 560 } });
    const errors = [];
    page.on('pageerror', error => errors.push(String(error)));
    await page.addInitScript(() => {
      window.__sent = [];
      const NativeImage = window.Image;
      window.Image = class extends NativeImage {
        set src(value) {
          if (!value.startsWith('res://deeplagoon/Web/DeepLagoon/bridge?')) { super.src = value; return; }
          const [type, payload] = value.split('?')[1].split('&');
          window.__sent.push({ type: decodeURIComponent(type), payload: JSON.parse(decodeURIComponent(payload)) });
          queueMicrotask(() => this.onload?.(new Event('load')));
        }
      };
    });
    await page.goto(`http://127.0.0.1:${server.address().port}/interface.html`);
    await page.waitForFunction(() => window.__tguiAppBooted__);
    const publish = data => page.evaluate(data => window.update(JSON.stringify({ type: 'update', payload: {
      config: { interface: 'InteractionPanel', status: 2, window: { key: 'settings-test', fancy: false } }, data,
    } })), data);
    const sizes = ['a', 'b', 'c', 'd', 'e'].map((name, i) => ({ id: i + 1, name }));
    await publish({ name: 'Phoebe King', self: false, humanoid: true, interval: 3, status: 'Готово', labels,
      regions: [], categories: [], actions: [], custom: [], sounds: [], libraryLoaded: true, libraryRevision: 0,
      targetDoll: { base: '', parts: {} }, arousalCurrent: 0, arousalMaximum: 100, gear: [], gearColors: [],
      bodyFeatures: [{ part: 'breasts', name: 'Грудь', visibility: 1 }], chemicalSizeChanges: true,
      consents: ['ERP', 'NonCon', 'Vore'].map((name, i) => ({ id: String(i), name, value: 1 })),
      bodySizes: [{ part: 'breasts', name: 'Грудь', enabled: true, minimum: 1, maximum: 5, current: 3, count: 5, sizes },
        { part: 'penis', name: 'Пенис', enabled: false, minimum: 1, maximum: 5, current: 1, count: 5, sizes }],
    });
    const button = key => page.getByRole('button', { name: labels[key], exact: true });
    const back = () => button('back').click();
    await button('tab-settings').click();
    assert.equal(await page.getByRole('button', { name: labels['tab-body'], exact: true }).count(), 0);
    assert.equal(await page.locator('.InteractionPanel__settingsMenu > button').count(), 4);
    assert.equal(await page.locator('.InteractionPanel__settingsStatus').count(), 0);
    assert.equal(await page.getByText('Настройки вашего персонажа, независимо от выбранной цели.', { exact: true }).count(), 0);
    const screenshots = path.join(repo, '.local/codex/interaction-settings');
    fs.mkdirSync(screenshots, { recursive: true });
    await page.screenshot({ path: path.join(screenshots, 'settings-menu.png') });
    await button('settings-visibility').click();
    await page.getByRole('combobox', { name: 'Грудь', exact: true }).click();
    await page.getByRole('option', { name: labels['body-over'], exact: true }).click();
    assert(await page.evaluate(() => window.__sent.some(m => m.type === 'act/body-visibility' && m.payload.id === 'breasts' && m.payload.value === 2)));
    await back();
    await button('settings-consent').click();
    for (const name of ['ERP', 'NonCon', 'Vore']) {
      await page.getByRole('combobox', { name, exact: true }).click();
      await page.screenshot({ path: path.join(screenshots, 'settings-consent-' + name + '.png') });
      for (const option of ['Yes', 'No', 'Ask']) await page.getByRole('option', { name: option, exact: true }).waitFor({ state: 'visible' });
      await page.getByRole('option', { name: 'No', exact: true }).click();
    }
    assert.equal(await page.evaluate(() => window.__sent.filter(m => m.type === 'act/setting' && m.payload.operation === 'consent').length), 3);
    await back();
    await button('settings-sizes').click();
    await page.getByRole('checkbox', { name: labels['settings-chemicals'], exact: true }).click();
    assert(await page.evaluate(() => window.__sent.some(m => m.type === 'act/setting' && m.payload.operation === 'chemical' && m.payload.value === 0)));
    const current = page.getByRole('spinbutton', { name: 'Грудь: ' + labels['size-current'], exact: true });
    await current.fill('999');
    await current.press('Enter');
    assert.equal(await current.inputValue(), '5');
    assert(await page.evaluate(() => window.__sent.some(m => m.type === 'act/setting' && m.payload.operation === 'size' && m.payload.value === 5)));
    assert(await page.getByRole('spinbutton', { name: 'Пенис: ' + labels['size-current'], exact: true }).isDisabled());
    const minimum = page.getByRole('spinbutton', { name: 'Грудь: ' + labels['size-minimum'], exact: true });
    await minimum.fill('2');
    await publish({ arousalCurrent: 40, arousalOnly: true });
    assert.equal(await minimum.inputValue(), '2', 'Live arousal updates must preserve an unfinished size edit');
    await minimum.press('Enter');
    await publish({ settingsSaving: true });
    await page.waitForFunction(() => document.querySelector('.InteractionPanel__bodySettings fieldset').disabled);
    assert(await minimum.isDisabled());
    await publish({ settingsSaving: false });
    await page.waitForFunction(() => !document.querySelector('.InteractionPanel__bodySettings fieldset').disabled);
    for (const width of [420, 360]) {
      await page.setViewportSize({ width, height: 560 });
      assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
      assert(await page.locator('.InteractionPanel__bodySettings').evaluate(e => e.scrollWidth <= e.clientWidth));
    }
    await page.screenshot({ path: path.join(screenshots, 'settings-sizes-360.png') });
    await back();
    await button('settings-body').click();
    assert(await page.getByRole('button', { name: labels['automatic-moans'], exact: true }).isVisible());
    assert.equal(await page.getByRole('combobox', { name: 'Грудь', exact: true }).count(), 0, 'Visibility moved to its own page');
    const briefs = { slot: 'underwearbottom', name: 'Портальные трусы', canUsePortal: true };
    await publish({ gear: [briefs], heldName: 'Массажёр', heldSlot: 'massager', studioHeld: true });
    await button('tab-gear').click();
    await button('gear-portal').click();
    assert(await page.evaluate(() => window.__sent.some(m => m.type === 'act/gear' &&
      m.payload.operation === 'studio-portal' && m.payload.slot === 'underwearbottom')));
    await publish({ gear: [{ ...briefs, canUsePortal: false }], heldName: '', heldSlot: '', studioHeld: false });
    await button('gear-portal').waitFor({ state: 'detached' });
    assert.deepEqual(errors, []);
    console.log('PASS: four settings pages without redundant hint/status, visibility and all consent selectors, chemical disable, numeric limits, absent anatomy, live draft preservation, saving state, 420/360px layout');
  } finally { await browser?.close(); await new Promise(resolve => server.close(resolve)); }
})().catch(error => { console.error(error); process.exitCode = 1; });
