const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 872, height: 505 } });
    const errors = [];
    const commands = [];
    let enabled = true, coverage = true;
    page.setDefaultTimeout(5000);
    page.on('pageerror', error => errors.push(error.message));
    await page.route('**/*', async route => {
      const url = new URL(route.request().url());
      assert.equal(url.origin, origin);
      if (url.pathname === '/cmd') {
        const command = url.search.slice(1);
        commands.push(command);
        await route.fulfill({ body: '1' });
        if (command === 'web-net-disable') enabled = false;
        if (command === 'web-net-enable') enabled = true;
        if (/^web-net-(enable|disable|check)$/.test(command))
          await page.evaluate(({ coverage, enabled }) => window.lagoonNetwork(coverage && enabled, enabled, true), { coverage, enabled });
        return;
      }
      if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname))
        return route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
      return route.fulfill({ status: 204 });
    });

    await page.goto(origin + '/index.html');
    await page.evaluate(() => {
      document.documentElement.lang = 'en';
      window.camera.state({ computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
        used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false });
      window.lagoonNetwork(true, true);
    });
    const signal = page.locator('#network-signal');
    await signal.click();
    await page.getByText('LagoonNet coverage is available.', { exact: false }).waitFor();
    await page.getByRole('button', { name: 'Disable LagoonNet' }).click();
    await page.locator('#network-signal[data-online=false][data-enabled=false]').waitFor();
    assert.equal(await signal.getAttribute('aria-label'), 'Network · Disabled by you');
    await page.getByRole('button', { name: 'Check connection' }).click();
    await page.getByText('Connection checked.').waitFor();
    assert(!await page.evaluate(() => window.lagoonBrowser.online));
    const webCommands = commands.filter(command => /^web-(?!net)/.test(command));
    await page.getByRole('button', { name: 'LagoonNet Help' }).click();
    await page.getByRole('heading', { name: 'LagoonNet Network' }).waitFor();
    await page.getByRole('button', { name: 'Buying equipment' }).click();
    await page.getByRole('heading', { name: 'Buying equipment' }).waitFor();
    assert.equal(await page.getByText(/100 LC for a studio camera/).count(), 1);
    assert.deepEqual(commands.filter(command => /^web-(?!net)/.test(command)), webCommands);

    await page.locator('#home').click();
    await page.locator('#launcher [data-open=calculator]').click();
    await page.locator('[data-app=calculator] .os-keys').waitFor();
    coverage = false;
    await signal.click();
    await page.getByRole('button', { name: 'Enable LagoonNet' }).click();
    await page.getByText('LagoonNet is unavailable.', { exact: false }).waitFor();
    assert.equal(await signal.getAttribute('aria-label'), 'Network · No connection');
    coverage = true;
    await page.getByRole('button', { name: 'Check connection' }).click();
    await page.locator('#network-signal[data-online=true][data-enabled=true]').waitFor();
    assert.deepEqual(commands.filter(command => command.startsWith('web-net-')),
      ['web-net-disable', 'web-net-check', 'web-net-enable', 'web-net-check']);
    assert.deepEqual(errors, []);
    console.log('Lagoon OS network controls, diagnostic, local Help and reconnection passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
