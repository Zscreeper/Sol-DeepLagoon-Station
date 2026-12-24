// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const at = 1797796800000;
const address = 'ABC123';
const wallet = { address, character: 'Sol', bank: 10000, hasBank: true,
  balances: { contrib: 240, ideas: 50, goida: 15 }, wallets: [{ address, name: 'Sol', needsPassword: false }] };
const prices = ['contrib', 'ideas', 'goida'].map((id, i) => ({
  id, symbol: ['CTB', 'IDEA', 'GOI'][i], price: (i + 1) * 70, liquidity: 80000,
  history: [[at - 300000, (i + 1) * 65, 20], [at - 120000, (i + 1) * 76, 80], [at, (i + 1) * 70, 40]],
}));
const materials = [{ id: 'Steel', name: 'Сталь', base: 50, price: 65,
  history: [[at - 300000, 61, 190], [at, 65, 192]] }, { id: 'IndustryIndex', name: 'Промышленный индекс',
  base: 100, price: 95, history: [[at - 300000, 92, 40], [at, 95, 10]] }];
const device = { computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
  used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false };
const action = (page, name) => page.locator('[data-dx-action="' + name + '"]');

async function go(page, address) {
  const input = page.locator('.lb-address input');
  await input.fill(address);
  await input.press('Enter');
}

async function fixture(browser, options, lang = 'en', admin = false, advanced = false) {
  const page = await browser.newPage(options);
  const requests = [];
  const errors = [];
  let unlocked = admin || advanced;
  let settings = advanced ? { asset: 'ideas', material: 'Steel', period: 6, colors: 'ocean', indicators: 1 } : null;
  const tools = () => advanced ? { watch: true, indicators: true, compare: true, portfolio: true,
    watchlist: [], price_alerts: [], chart_settings: settings } : null;
  let delay;
  let nextOffer = 0;
  let lastOffer;
  let offerTtl = 30000;
  let recalc = false;
  page.setDefaultTimeout(7500);
  page.on('pageerror', error => errors.push(error.message));
  await page.clock.install({ time: at });

  function response(fields) {
    const { action, units } = fields;
    if (action === 'market') {
      return { ok: true, enabled: true, secure: true, at, assets: prices, materials, wallet: unlocked ? wallet : null, tools: tools(),
        quote: { units, buyCost: units * 7 + (recalc ? 2 : 1), buyFee: 1, sellProceeds: units * 6 - 1, sellFee: 1, canSell: true } };
    }
    if (action === 'chart_prefs') {
      settings = { asset: fields.asset, material: fields.material, period: fields.period, colors: fields.kind, indicators: units };
      return { ok: true, tools: tools() };
    }
    if (action === 'portfolio') return { ok: true, total: 14, assets: [],
      values: [{ at: at - 3600000, value: 110 }, { at, value: 123 }] };
    if (action === 'wallet') return { ok: true, wallets: wallet.wallets, wallet: unlocked ? wallet : null };
    if (action === 'login' || action === 'first') {
      assert.equal(fields.address, address);
      assert.equal('password' in fields, false);
      unlocked = true;
      return { ok: true };
    }
    if (action === 'change' || action === 'logout') {
      unlocked = false;
      assert.equal('password' in fields, false);
      return { ok: true, status: action === 'change' ? 'password_changed' : '' };
    }
    if (['buy', 'sell', 'deposit', 'transfer'].includes(action)) {
      lastOffer = (++nextOffer).toString(16).padStart(32, '0');
      return { ok: true, at, confirmation: { token: lastOffer, action, asset: fields.asset,
        units: action === 'deposit' ? 100 : units, amount: 125, fee: 1, address: fields.address,
        character: action === 'transfer' ? 'Cadet' : '', cash: false, expires: at + offerTtl } };
    }
    if (action === 'confirm') {
      assert.equal(fields.token, lastOffer);
      assert.deepEqual(Object.keys(fields).sort(), ['action', 'request', 'site', 'token']);
      recalc = true;
      return { ok: true };
    }
    if (action === 'history') return { ok: true, rows: fields.offset ? [] : [
      { at, kind: 'transferIn', asset: 'ideas', units: 12, amount: 0, fee: 0, balance: 50, character: 'Sol', counterparty: 'Cadet' },
    ], more: !fields.offset, indexing: false };
    throw new Error('Unexpected request ' + action);
  }

  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    if (url.pathname === '/cmd' || url.pathname === '/admin-cmd') return route.fulfill({ body: '1' });
    if (/^\/(?:admin-)?web-site\./.test(url.pathname)) {
      const fields = JSON.parse(Buffer.from(url.pathname.split('.').slice(1).join('.'), 'base64url').toString('utf8'));
      assert.equal(fields.site, 17);
      requests.push(fields);
      await route.fulfill({ status: 204 });
      const result = response(fields);
      if (fields.action === 'market' && delay) {
        const current = delay;
        delay = null;
        current.arrive();
        await current.release;
      }
      await page.evaluate(args => window.lagoonSites.reply(...args), [fields.request, result]);
      return;
    }
    if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname))
      return route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
    return route.abort();
  });
  await page.goto(origin + '/index.html');
  if (admin) await page.evaluate(() => window.lagoonBrowser.admin('en'));
  else {
    await page.evaluate(({ state, lang }) => {
      document.documentElement.lang = lang;
      window.camera.state(state);
      window.lagoonNetwork(true);
    }, { state: device, lang });
    await page.locator('#shortcuts [data-open=browser]').click();
  }
  function waitMarket() {
    let arrive, release;
    const pending = new Promise(resolve => { arrive = resolve; });
    delay = { arrive, release: new Promise(resolve => { release = resolve; }) };
    return { pending, release };
  }
  return { page, requests, errors, waitMarket, ttl: value => { offerTtl = value; }, revoke: () => { unlocked = false; } };
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const trader = await fixture(browser, { viewport: { width: 900, height: 640 }, colorScheme: 'light' });
    const page = trader.page;
    await go(page, 'deeptrade.dl');
    await page.locator('.dx-big-number').getByText('70.00 Spesos', { exact: true }).waitFor();
    assert.equal(await action(page, 'buy').isDisabled(), true);
    assert.equal(await page.locator('.dx-canvas').count(), 1);
    const input = page.getByLabel('Coins', { exact: true });
    await input.fill('2.5');
    await action(page, 'calculate').click();
    await page.getByText('176.00 Spesos', { exact: true }).waitFor();
    assert(trader.requests.some(request => request.action === 'market' && request.units === 25));
    assert(!trader.requests.some(request => request.action === 'buy'));

    await action(page, 'tab-wallet').click();
    await action(page, 'list-wallets').click();
    await page.getByRole('combobox', { name: 'Wallets' }).selectOption(address);
    await action(page, 'login').click();
    await page.getByText('Sol', { exact: true }).waitFor();
    await page.evaluate(() => {
      Object.defineProperty(navigator, 'clipboard', { configurable: true, value: {
        writeText: async text => { window.copiedWallet = text; },
      } });
    });
    await action(page, 'copy-address').click();
    assert.equal(await page.evaluate(() => window.copiedWallet), address);
    await action(page, 'hide-balances').click();
    assert.equal(await page.locator('.dx-wallet-info .dx-big-number').textContent(), '••••');
    assert.equal(await page.locator('.dx-wallet-panel .dx-facts dd').first().textContent(), '••••');
    await action(page, 'hide-balances').click();
    await action(page, 'tab-market').click();
    await action(page, 'period-168').click();
    await action(page, 'buy').click();
    const modal = page.getByRole('dialog', { name: 'Confirm purchase' });
    await modal.waitFor();
    assert.equal(await modal.getByText('2.5', { exact: true }).count(), 1);
    assert.match(await modal.getByRole('timer').textContent(), /s to confirm/);
    await modal.getByText(/Rate changed\. Previous estimate/).waitFor();
    assert.match(await modal.textContent(), /Payment source/);
    const offers = trader.requests.filter(item => item.action === 'buy').length;
    const refreshed = page.waitForRequest(request => {
      const url = new URL(request.url());
      if (!url.pathname.startsWith('/web-site.')) return false;
      const fields = JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url').toString());
      return fields.action === 'market' && fields.period === 168;
    });
    await page.clock.fastForward(5050);
    await refreshed;
    await modal.waitFor();
    assert.equal(trader.requests.filter(item => item.action === 'buy').length, offers);
    assert(trader.requests.some(request => request.action === 'market' && request.period === 168));
    await action(page, 'confirm').click();
    await modal.waitFor({ state: 'detached' });
    assert.equal(trader.requests.filter(item => item.action === 'confirm').length, 1);

    trader.ttl(200);
    await action(page, 'sell').click();
    const sale = page.getByRole('dialog', { name: 'Confirm sale' });
    await sale.waitFor();
    await page.clock.fastForward(250);
    await sale.getByText('The quote expired. Calculate it again.', { exact: true }).waitFor();
    assert.equal(await action(page, 'confirm').isDisabled(), true);
    assert.equal(trader.requests.filter(item => item.action === 'confirm').length, 1);
    await action(page, 'cancel').click();
    trader.ttl(30000);

    const materialRequest = page.waitForRequest(request => {
      const url = new URL(request.url());
      if (!url.pathname.startsWith('/web-site.')) return false;
      const fields = JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url').toString());
      return fields.material === 'IndustryIndex';
    });
    await action(page, 'tab-materials').click();
    await page.getByRole('combobox', { name: 'Index' }).selectOption('IndustryIndex');
    await page.getByRole('heading', { name: 'Industry index', exact: true }).waitFor();
    await materialRequest;
    assert.equal(await action(page, 'buy').count(), 0);

    await action(page, 'tab-wallet').click();
    await action(page, 'wallet-transfer').click();
    const recipient = page.getByLabel('Recipient address');
    await recipient.fill('DEF456');
    await page.getByLabel('Coins', { exact: true }).fill('3.2');
    await action(page, 'transfer').click();
    await page.getByText('DEF456 · Cadet', { exact: true }).waitFor();
    await action(page, 'cancel').click();
    assert.deepEqual([await recipient.inputValue(), await page.getByLabel('Coins', { exact: true }).inputValue()], ['DEF456', '3.2']);
    await action(page, 'wallet-history').click();
    await page.locator('.dx-history').getByText('Incoming transfer', { exact: true }).waitFor();
    await action(page, 'history-more').click();
    await action(page, 'history-more').waitFor({ state: 'detached' });
    assert(trader.requests.some(request => request.action === 'history' && request.offset === 1));

    const paused = trader.waitMarket();
    await action(page, 'refresh').click();
    await Promise.race([paused.pending, page.waitForTimeout(5000).then(() => { throw new Error('Market refresh did not start'); })]);
    trader.revoke();
    try {
      await page.evaluate(() => window.lagoonSites.reply(0, { site: 17 }));
      await page.getByText('Wallet locked', { exact: true }).waitFor();
    } finally {
      paused.release();
    }
    await page.getByText('Wallet locked', { exact: true }).waitFor();
    assert.equal(await page.locator('.dx-history').getByText('Incoming transfer', { exact: true }).count(), 0);
    const countBeforeHidden = trader.requests.filter(item => item.action === 'market').length;
    await page.locator('.trade-site').evaluate(element => { element.hidden = true; });
    await page.clock.fastForward(6000);
    assert.equal(trader.requests.filter(item => item.action === 'market').length, countBeforeHidden);
    assert.deepEqual(trader.errors, []);
    await page.unrouteAll({ behavior: 'wait' });
    await page.close();

    const compact = await fixture(browser, { viewport: { width: 470, height: 585 }, colorScheme: 'dark' }, 'ru');
    await go(compact.page, 'deeptrade.dl');
    await action(compact.page, 'asset-ideas').click();
    await compact.page.getByRole('heading', { name: 'IDEA', exact: true }).waitFor();
    assert(await compact.page.locator('.lb-page').evaluate(element => element.scrollWidth <= element.clientWidth + 1));
    assert.deepEqual(compact.errors, []);
    await compact.page.unrouteAll({ behavior: 'wait' });
    await compact.page.close();

    const analyst = await fixture(browser, { viewport: { width: 900, height: 640 } }, 'en', false, true);
    await go(analyst.page, 'deeptrade.dl');
    await analyst.page.getByRole('heading', { name: 'IDEA', exact: true }).waitFor();
    assert.equal(await action(analyst.page, 'period-6').getAttribute('aria-pressed'), 'true');
    const palette = analyst.page.getByRole('combobox', { name: 'Chart colors' });
    assert.equal(await palette.inputValue(), 'ocean');
    await palette.selectOption('ember');
    await action(analyst.page, 'save-chart-settings').click();
    await analyst.page.getByText('Chart settings saved.', { exact: true }).waitFor();
    assert(analyst.requests.some(req => req.action === 'chart_prefs' && req.asset === 'ideas' && req.period === 6 && req.kind === 'ember'));
    await go(analyst.page, 'search.dl');
    await go(analyst.page, 'deeptrade.dl');
    await analyst.page.getByRole('heading', { name: 'IDEA', exact: true }).waitFor();
    assert.equal(await palette.inputValue(), 'ember');
    await action(analyst.page, 'tab-wallet').click();
    await action(analyst.page, 'wallet-portfolio').click();
    await analyst.page.getByText('Wallet market value · 123.00 Spesos', { exact: true }).waitFor();
    await analyst.page.getByRole('img', { name: 'Seven-day market value history' }).waitFor();
    await action(analyst.page, 'hide-balances').click();
    await analyst.page.getByText('Wallet market value · ••••', { exact: true }).waitFor();
    assert(!analyst.requests.some(req => ['buy', 'sell', 'deposit', 'transfer', 'confirm'].includes(req.action)));
    assert.deepEqual(analyst.errors, []);
    await analyst.page.unrouteAll({ behavior: 'wait' });
    await analyst.page.close();

    const moderator = await fixture(browser, { viewport: { width: 900, height: 640 } }, 'en', true);
    await go(moderator.page, 'deeptrade.dl');
    await moderator.page.locator('.dx-big-number').getByText('70.00 Spesos', { exact: true }).waitFor();
    assert.equal(await action(moderator.page, 'tab-wallet').count(), 0);
    assert.equal(await action(moderator.page, 'buy').count(), 0);
    assert.equal(await moderator.page.getByText('Sol', { exact: true }).count(), 0);
    await moderator.page.unrouteAll({ behavior: 'wait' });
    await moderator.page.close();
    console.log('DeepTrade browser tests passed.');
  } finally {
    await Promise.all(browser.contexts().flatMap(context =>
      context.pages().map(page => page.unrouteAll({ behavior: 'ignoreErrors' }))));
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
