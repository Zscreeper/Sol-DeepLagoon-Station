// Exercise the shipped parking UI and the actual browser-to-game action bridge.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const http = require('node:http');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const resources = path.resolve(__dirname, '../../Resources/Web/DeepLagoon');
(async () => {
  const server = http.createServer((req, res) => {
    const file = path.resolve(resources, '.' + new URL(req.url, 'http://localhost').pathname);
    if (!file.startsWith(resources + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()) return res.writeHead(404).end();
    res.setHeader('Content-Type', ({ '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.woff2': 'font/woff2' })[path.extname(file)] || 'application/octet-stream');
    res.end(fs.readFileSync(file));
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  let browser;
  try {
    browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || 'msedge', headless: true });
    const page = await browser.newPage({ viewport: { width: 720, height: 720 } });
    const errors = []; page.on('pageerror', error => errors.push(String(error)));
    await page.addInitScript(() => {
      window.__sent = []; const Original = window.Image;
      window.Image = class extends Original { set src(value) {
        if (!value.startsWith('res://deeplagoon/Web/DeepLagoon/bridge?')) { super.src = value; return; }
        const [type, payload] = value.split('?')[1].split('&');
        window.__sent.push({ type: decodeURIComponent(type), payload: JSON.parse(decodeURIComponent(payload)) });
        queueMicrotask(() => this.onload?.(new Event('load')));
      } };
    });
    await page.goto(`http://127.0.0.1:${server.address().port}/interface.html`);
    await page.waitForFunction(() => window.__tguiAppBooted__);
    const place = { id: 'slot', name: 'Тестовый шаттл', categoryName: 'Большой', owner: 'Капитан',
      shipCategory: 'Большой', price: 81733, fullPrice: 367799, upgradesAvailable: true,
      paid: false, recovering: false, preserveUpgrades: false, returnWaitSeconds: 0 };
    const data = { id: true, hasShip: false, busy: false, credits: '1000000', coins: '0',
      description: 'Условия выкупа', places: [place], docks: [{ id: 'dock', name: 'Свободный порт' }] };
    const publish = () => page.evaluate(data => window.update(JSON.stringify({ type: 'update', payload: {
      replaceData: true, replaceStaticData: true, resetPartialData: true,
      config: { interface: 'ShuttleParking', title: 'Парковка шаттлов', status: 2,
        window: { key: 'deeplagoon', fancy: false } }, static_data: {}, data,
    } })), data);
    const sent = () => page.evaluate(() => window.__sent.filter(m => m.type === 'act/redeem').map(m => {
      const { _sequence, _page, ...payload } = m.payload; return payload;
    }));
    await publish();
    await page.getByRole('button', { name: 'Долгосрочное хранение', exact: true }).click();
    const ordinary = page.getByRole('button', { name: 'Обычный выкуп · 81733 кр.', exact: true });
    assert.equal(await ordinary.isDisabled(), true, 'A saved ship needs an explicitly selected compatible port.');
    await page.getByRole('button', { name: 'Выбрать порт на карте', exact: true }).click();
    assert.equal((await sent()).length, 0, 'Requesting a station preview must not redeem the ship.');
    assert.equal(await page.evaluate(() => window.__sent.some(m => m.type === 'act/redeemPreview' && m.payload.slot === 'slot')), true);
    const hull = [{ points: [{ x: 0, y: 0 }, { x: 8, y: 0 }, { x: 8, y: 8 }, { x: 0, y: 8 }] }];
    data.storageRecallSlot = 'slot';
    data.storageRecallMap = { x: -8, y: -8, width: 32, height: 24, station: hull, ship: hull,
      ports: [
        { id: 'dock', name: 'Свободный порт', status: 'fits', x: 8, y: 4, hasPose: true, shipX: 9, shipY: 0, shipAngle: 0 },
        { id: 'blocked', name: 'Тесный порт', status: 'blocked', x: 4, y: 0, hasPose: true, shipX: 0, shipY: -4, shipAngle: 0 },
        { id: 'occupied', name: 'Занятый порт', status: 'occupied', x: 0, y: 4, hasPose: true, shipX: -4, shipY: 0, shipAngle: 0 },
      ] };
    await publish();
    for (const [name, status] of [['Тесный порт', 'blocked'], ['Занятый порт', 'occupied'], ['Свободный порт', 'fits']]) {
      await page.getByRole('button', { name: new RegExp(`^${name} ·`) }).click();
      assert.equal(await page.locator(`path.ShuttleParking__ship.ShuttleParking__port--${status}`).count(), 1, 'Selected ports show the saved shuttle at its attempted docking pose.');
      assert.equal(await ordinary.isDisabled(), status !== 'fits');
    }
    for (const [label, preserveUpgrades, price] of [['Обычный выкуп', false, 81733], ['Полный выкуп', true, 367799]]) {
      const before = (await sent()).length;
      await page.getByRole('button', { name: `${label} · ${price} кр.`, exact: true }).click();
      assert.equal((await sent()).length, before, 'Selecting a policy only opens price confirmation.');
      const confirm = page.locator('.ShuttleParking__confirm').filter({ has: page.getByRole('button', { name: `${label} · ${price} кр.`, exact: true }) });
      assert.match(await confirm.innerText(), new RegExp(`Выкупить за ${price} кр`));
      await confirm.getByRole('button', { name: 'Подтвердить', exact: true }).click();
      assert.deepEqual((await sent()).at(-1), { slot: 'slot', dock: 'dock', preserveUpgrades });
    }
    for (const width of [720, 360]) {
      await page.setViewportSize({ width, height: 720 });
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    }
    assert.doesNotMatch(await page.locator('.ShuttleParking').innerText(), /4[.,]5|модификатор|множитель/i);
    Object.assign(place, { price: 0, returnWaitSeconds: 65 });
    await publish();
    assert.equal(await page.getByRole('button', { name: 'Вернуть бесплатно…', exact: true }).isDisabled(), true);
    const sameShiftFull = page.getByRole('button', { name: 'Полный выкуп · 367799 кр.', exact: true });
    assert.equal(await sameShiftFull.isDisabled(), false, 'Full redemption is available during the free return cooldown.');
    await sameShiftFull.click();
    await page.locator('.ShuttleParking__confirm').filter({ has: sameShiftFull })
      .getByRole('button', { name: 'Подтвердить', exact: true }).click();
    assert.deepEqual((await sent()).at(-1), { slot: 'slot', dock: 'dock', preserveUpgrades: true });
    place.returnWaitSeconds = 0;
    await publish();
    assert.equal(await page.getByRole('button', { name: 'Вернуть бесплатно…', exact: true }).isDisabled(), false);
    assert.equal(await sameShiftFull.isDisabled(), false);
    Object.assign(place, { recovering: true, paid: true, preserveUpgrades: true, price: 367799 });
    await publish();
    await page.getByRole('button', { name: 'Получить оплаченный шаттл…', exact: true }).click();
    await page.getByRole('button', { name: 'Подтвердить', exact: true }).click();
    assert.deepEqual((await sent()).at(-1), { slot: 'slot', dock: 'dock', preserveUpgrades: true });
    assert.equal(await page.getByRole('button', { name: /^Обычный выкуп/ }).count(), 0);
    Object.assign(place, { recovering: false, paid: false, preserveUpgrades: false, upgradesAvailable: false, price: 81733 });
    await publish();
    assert.equal(await page.getByRole('button', { name: /^Полный выкуп/ }).count(), 0);
    assert.deepEqual(errors, []);
    console.log('Parking redemption: station preview, compatible port selection, both prices, explicit confirmation, policy bridge, paid retries, legacy snapshots and narrow layout passed.');
  } finally { if (browser) await browser.close(); await new Promise(resolve => server.close(resolve)); }
})().catch(error => { console.error(error); process.exitCode = 1; });
