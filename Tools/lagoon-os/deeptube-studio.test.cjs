const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-studio.invalid';

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 900, height: 900 }, reducedMotion: 'reduce' });
    const calls = [];
    const errors = [];
    const state = {
      ok: true, id: 8, self: 8, level: 2, active: 0, style: 1, avatar: true,
      sceneLimit: 2, channels: [], teams: [], scenes: [], lists: [], tracks: [], stats: [],
    };
    page.setDefaultTimeout(5000);
    page.on('pageerror', error => errors.push(error.message));
    await page.route('**/*', async route => {
      const { pathname } = new URL(route.request().url());
      if (pathname.startsWith('/web-site.')) {
        const command = JSON.parse(Buffer.from(pathname.slice(10), 'base64url').toString('utf8'));
        calls.push(command);
        let response = state;
        if (command.action === 'tube_style') {
          state.style = command.slot;
          state.design = { theme: command.kind, secondary: command.offset, motion: command.enabled };
        }
        if (command.action === 'tube_scene') {
          state.scenes = [{ slot: command.slot, name: command.title, kind: command.kind, color: command.offset,
            layout: command.address, placement: command.query, avatar_logo: command.enabled, logo: command.display }];
        }
        if (command.action === 'tube_view') {
          const scene = state.scenes[0];
          response = { ok: true, scene: { ...scene, logo_channel: scene.avatar_logo ? state.id : 0, countdown: 0, transition: 'cut' } };
        }
        await route.fulfill({ status: 204 });
        return page.evaluate(([id, reply]) => window.lagoonPlus.receive(id, reply), [command.request, response]);
      }
      if (/\.(css|js)$/.test(pathname)) return route.fulfill({ path: path.join(resources, pathname.slice(1)) });
      return route.fulfill({ contentType: 'text/html', body: `<!doctype html><html lang="en">
        <link rel="stylesheet" href="workshop.css"><link rel="stylesheet" href="deeptube.css">
        <div id="studio"></div><div><div id="player" class="dt-player" style="width:640px;height:360px"></div></div>
        <script>
          let seq = 0;
          window.lagoonSites = { guestRequest: () => ++seq, encode: value => btoa(JSON.stringify(value)).replace(/=/g,'').replace(/\\+/g,'-').replace(/\\//g,'_') };
        </script><script src="workshop.js"></script><script src="studio.js"></script></html>` });
    });
    await page.goto(origin);
    const mount = () => page.evaluate(() => {
      const host = document.querySelector('#studio');
      host.replaceChildren();
      return window.lagoonStudio.edit(host);
    });
    await mount();
    const mode = page.getByLabel('Overlay layout', { exact: true });
    const channels = page.locator('.lw-card').filter({ hasText: 'Channel controls' });
    const scenes = page.locator('.lw-card').filter({ hasText: 'Scenes and overlays' });
    async function save(section, action) {
      const received = page.waitForResponse(response => {
        const { pathname } = new URL(response.url());
        return pathname.startsWith('/web-site.') &&
          JSON.parse(Buffer.from(pathname.slice(10), 'base64url').toString('utf8')).action === action;
      });
      await section.getByRole('button', { name: 'Save', exact: true }).click();
      await received;
    }
    assert.deepEqual(await mode.locator('option').allTextContents(), ['Standard', 'Bulletin', 'Interview']);
    assert.equal(await page.getByLabel('Channel animation').count(), 0);
    assert.equal(await page.getByText('Channel trends').count(), 0);
    await mode.selectOption('bulletin');
    await page.getByLabel('Name', { exact: true }).fill('Bulletin');
    await page.getByLabel('Use channel avatar as logo').check();
    await save(scenes, 'tube_scene');
    await page.waitForFunction(() => document.querySelector('.lw-scene').dataset.layout === 'bulletin');
    assert.equal(calls.find(call => call.action === 'tube_scene').address, 'bulletin');

    state.level = 3;
    await mount();
    await page.getByLabel('Channel template').selectOption('marquee');
    await page.getByLabel('Secondary channel colour').selectOption('4');
    await page.getByLabel('Channel animation').uncheck();
    await save(channels, 'tube_style');
    await page.waitForFunction(() => document.querySelector('[aria-label="Channel template"]').value === 'marquee');
    assert.equal(calls.find(call => call.action === 'tube_style').enabled, false);

    await mode.selectOption('custom');
    const start = await page.getByLabel('Logo X').inputValue();
    await page.getByLabel('Logo X').press('Home');
    assert.notEqual(start, await page.getByLabel('Logo X').inputValue());
    const caption = page.locator('.lw-scene .lw-scene-caption');
    await caption.scrollIntoViewIfNeeded();
    const bounds = await caption.boundingBox();
    const x = bounds.x + bounds.width / 2;
    const y = bounds.y + bounds.height / 2;
    await page.mouse.move(x, y);
    await page.mouse.down();
    await page.mouse.move(x + 115, y - 25, { steps: 4 });
    await page.mouse.up();
    const captionX = +await page.getByLabel('Caption X').inputValue();
    assert.ok(captionX > 50);
    await save(scenes, 'tube_scene');
    await page.waitForFunction(() => document.querySelector('.lw-scene').dataset.layout === 'custom');
    const saved = calls.filter(call => call.action === 'tube_scene').at(-1);
    assert.equal(saved.address, 'custom');
    assert.equal(saved.query.split(',')[2], String(captionX));

    await page.evaluate(() => {
      document.querySelector('#studio').remove();
      window.lagoonStudio.overlay(document.querySelector('#player'), { id: 31, live: false }, false, {
        logo: (element, id) => { element.dataset.channel = String(id); }, prune() {},
      });
    });
    await page.locator('#player .lw-scene-logo[data-channel="8"]').waitFor();
    assert.equal(await page.locator('#player .lw-overlay').getAttribute('data-layout'), 'custom');
    assert.equal(await page.locator('#player .lw-scene-logo').evaluate(logo => logo.style.getPropertyValue('--lw-pos-x')), '0%');
    assert.deepEqual(errors, []);
    console.log('DeepTube Studio templates, free placement and viewer logo passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
