// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const origin = 'https://lagoon-style-test.invalid';
const resources = path.resolve(__dirname, '../../Resources/Camera');
const artifacts = path.resolve(__dirname, '../../.local/codex/camera-models');
const Action = { Open: 0, Save: 1, Import: 2, Image: 3, Delete: 4 };
const photo = { id: 7, size: 865, video: false };
const movie = { id: 8, size: 2048, video: true, ms: 5000 };
const otherPhoto = { id: 9, size: 600, video: false };
const work = { Work: '2a1316bd-a6a7-45e8-8687-ea763160db34', Hash: 'A'.repeat(64), Title: 'Тестовая картина', Author: 'Алиса' };
const artworkKey = work.Work + ':' + work.Hash;
const camera = {
  computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
  used: 3513, paired: false, source: [], files: [photo, movie, otherPhoto], capture: 0,
  recording: false, uploading: false, streamLinked: false, streamMounted: false, streamReady: false, streamTitle: '',
};
const preset = (Slot = 0, Background = 0, Accent = 0, Windows = 0, Icons = 0, Motion = false) =>
  ({ Slot, Background, Accent, Windows, Icons, Motion });
const initialState = () => ({ Version: 0, Active: 0, Shuffle: false, Presets: [preset()] });

async function waitUntil(check, description) {
  const end = Date.now() + 5000;
  while (Date.now() < end) {
    if (await check()) return;
    await new Promise(resolve => setTimeout(resolve, 20));
  }
  throw new Error('Timed out waiting for ' + description);
}

async function fixtures(browser) {
  const page = await browser.newPage();
  try {
    const bytes = await page.evaluate(async () => {
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = 16;
      const context = canvas.getContext('2d');
      context.fillStyle = '#55d8c6';
      context.fillRect(0, 0, 16, 16);
      const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg'));
      return Array.from(new Uint8Array(await blob.arrayBuffer()));
    });
    const jpeg = Buffer.from(bytes);
    const payload = Buffer.from('DLART1' + JSON.stringify([work]));
    const marker = Buffer.from([255, 239, (payload.length + 2) >> 8, (payload.length + 2) & 255]);
    const artwork = Buffer.concat([jpeg.subarray(0, 2), marker, payload, jpeg.subarray(2)]);
    return { jpeg, artwork };
  } finally { await page.close(); }
}

async function open(browser, images, options) {
  const { tier, secure = true, state = initialState(), viewport = { width: 1050, height: 720 } } = options;
  const page = await browser.newPage({ viewport, colorScheme: 'dark', reducedMotion: 'reduce' });
  const commands = [];
  const transfers = new Map();
  const sources = new Map();
  const downloaded = [];
  const errors = [];
  let account = { tier, secure, state: structuredClone(state) };
  let nextTransfer = 0;
  let pause = null;
  page.setDefaultTimeout(5000);
  page.on('pageerror', error => errors.push(error.message));
  page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
  await page.addInitScript(() => {
    // The game provides image transfers over XHR on its resource scheme.
    window.fetch = () => Promise.reject(new TypeError('Fetch is unavailable in this WebView'));
    Math.random = () => 0.91;
  });
  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    if (url.origin !== origin) {
      errors.push('Unexpected request: ' + url.href);
      return route.abort();
    }
    if (url.pathname === '/cmd') {
      const raw = decodeURIComponent(url.search.slice(1));
      if (!raw.startsWith('style.')) return route.fulfill({ body: '1' });
      assert.match(raw, /^style(?:\.-?\d+){11}$/, 'Appearance commands use exactly eleven numeric fields');
      const [request, action, slot, bg, accent, windows, icons, motion, shuffle, file, version] = raw.split('.').slice(1).map(Number);
      assert.ok(request > 0 && action >= Action.Open && action <= Action.Delete, raw);
      assert.equal(commands.some(item => item.request === request), false, 'Request IDs may not be reused');
      const message = { request, action, slot, bg, accent, windows, icons, motion, shuffle, file, version };
      commands.push(message);
      const respond = response => page.evaluate(({ request, response }) => window.lagoonStyle.reply(request, response), { request, response });
      await route.fulfill({ body: '1' });
      const pending = pause?.action === action ? pause : null;
      if (pending) {
        pause = null;
        pending.arrive();
        await pending.release;
      }
      if (action === Action.Image) {
        const id = ++nextTransfer;
        const source = file > 0 ? file : file === -1 ? -1 : sources.get(slot);
        transfers.set(id, source === photo.id ? images.artwork : images.jpeg);
        await page.evaluate(({ request, id }) => window.lagoonStyle.image(request, id), { request, id });
        pending?.delivered();
        return;
      }
      if (action === Action.Import) return respond({ imported: true });
      if (action === Action.Save) {
        assert.equal(version, account.state.Version, 'Save uses the latest server version');
        if (bg === 4) sources.set(slot, file);
        else sources.delete(slot);
        const draft = preset(slot, bg, accent, windows, icons, Boolean(motion));
        account.state = {
          Version: version + 1,
          Active: slot,
          Shuffle: Boolean(shuffle),
          Presets: [...account.state.Presets.filter(item => item.Slot !== slot), draft],
        };
      }
      if (action === Action.Delete) {
        assert.equal(version, account.state.Version, 'Delete uses the latest server version');
        sources.delete(slot);
        account.state = {
          ...account.state, Version: version + 1, Active: slot === account.state.Active ? 0 : account.state.Active,
          Presets: account.state.Presets.filter(item => item.Slot !== slot),
        };
      }
      await respond(account);
      pending?.delivered();
      return;
    }
    if (url.pathname === '/site-image') {
      const id = Number(url.searchParams.get('id'));
      const image = transfers.get(id);
      assert.ok(image, 'An image transfer is one-use and must have been issued first');
      transfers.delete(id);
      downloaded.push(id);
      return route.fulfill({ contentType: 'image/jpeg', body: image });
    }
    if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname))
      return route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
    return route.abort();
  });

  await page.goto(origin + '/index.html');
  await page.evaluate(state => {
    window.camera.state(state);
    window.lagoonStyle.start();
  }, camera);
  await waitUntil(() => commands.some(command => command.action === Action.Open), 'appearance startup');
  assert.equal(await page.locator('#disk').textContent(), '0.0 / 128 Qb');
  const panel = page.locator('.os-window[data-app=appearance]');
  const shortcut = page.locator('#shortcuts [data-open=appearance]');
  const desktop = page.locator('#desktop');
  const image = page.locator('#os-personal-image');
  const button = name => panel.locator(`button[data-action=${name}]`);
  const choice = (name, value) => panel.locator(`[data-${name}="${value}"]`);
  const toggle = name => panel.locator(`[data-action=${name}]`).locator('input[type=checkbox]').or(panel.locator(`input[data-action=${name}]`));
  const change = async (action, trigger) => {
    const previous = commands.length;
    await trigger();
    await waitUntil(() => commands.slice(previous).some(message => message.action === action), 'action ' + action);
    return commands.slice(previous).find(message => message.action === action);
  };
  const waitDesktop = async attrs => page.waitForFunction(attrs =>
    Object.entries(attrs).every(([key, value]) => document.querySelector('#desktop').dataset[key] === String(value)), attrs);
  const waitImage = async () => page.waitForFunction(() => {
    const img = document.querySelector('#os-personal-image');
    return img?.getAttribute('src')?.startsWith('blob:') && img.naturalWidth === 16;
  });
  const close = async () => {
    assert.deepEqual(errors, []);
    await page.close();
  };
  return {
    page, panel, shortcut, desktop, image, button, choice, toggle, change, waitDesktop, waitImage, close,
    commands, downloaded,
    get account() { return account; },
    pause(action) {
      let arrive, release, deliver;
      const arrived = new Promise(resolve => { arrive = resolve; });
      const released = new Promise(resolve => { release = resolve; });
      const delivered = new Promise(resolve => { deliver = resolve; });
      pause = { action, arrive, release: released, delivered: deliver };
      return { arrived, release, delivered };
    },
    async changeTier(tier, secure = true) {
      account = { tier, secure, state: initialState() };
      await page.evaluate(() => window.lagoonStyle.reply(0, { reset: true }));
    },
  };
}

async function unavailable(locator) {
  return !(await locator.count()) || !(await locator.isVisible()) || await locator.isDisabled();
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    await fs.mkdir(artifacts, { recursive: true });
    const images = await fixtures(browser);

    for (let tier = 0; tier <= 4; tier++) {
      const ui = await open(browser, images, { tier });
      await ui.shortcut.click();
      await ui.panel.waitFor();
      assert.equal(await unavailable(ui.button('apply')), false, `Tier ${tier}: apply`);
      assert.equal(await ui.panel.locator('button[data-background]').count(), tier === 0 ? 2 : 24);
      assert.equal(await ui.panel.locator('button[data-accent]').count(), [2, 10, 20, 24, 24][tier]);
      assert.equal(await ui.choice('background', 4).count(), 0, 'Private wallpaper keeps a separate upload flow');
      assert.equal(await unavailable(ui.button('external')), tier < 2, `Tier ${tier}: external image`);
      assert.equal(await unavailable(ui.panel.locator('select[data-action=gallery]')), tier < 2, `Tier ${tier}: gallery image`);
      assert.equal(await unavailable(ui.choice('windows', 1)), tier < 3, `Tier ${tier}: window style`);
      assert.equal(await unavailable(ui.choice('icons', 1)), tier < 3, `Tier ${tier}: icon style`);
      assert.equal(await unavailable(ui.choice('slot', 4)), tier < 4, `Tier ${tier}: extra preset`);
      assert.equal(await unavailable(ui.toggle('motion')), tier < 4, `Tier ${tier}: live wallpapers`);
      assert.equal(await unavailable(ui.toggle('shuffle')), tier < 4, `Tier ${tier}: shuffle`);
      const opens = ui.commands.filter(command => command.action === Action.Open).length;
      await ui.page.evaluate(state => {
        window.camera.state({ ...state, battery: 77 });
        window.camera.state({ ...state, battery: 76 });
      }, camera);
      assert.equal(ui.commands.filter(command => command.action === Action.Open).length, opens);
      if (tier === 0 || tier === 4) {
        const backdrop = tier === 0 ? 1 : 24;
        const accent = tier === 0 ? 1 : 23;
        await ui.choice('background', backdrop).click();
        await ui.choice('accent', accent).click();
        await ui.button('apply').click();
        await ui.waitDesktop({ background: backdrop });
        assert(ui.commands.some(command => command.action === Action.Save && command.bg === backdrop && command.accent === accent));
        assert.equal(await ui.panel.locator('.os-style-preview svg').count() > 0, true);
      }
      await ui.close();
    }

    const ui = await open(browser, images, { tier: 4 });
    await ui.shortcut.click();
    await ui.choice('slot', 4).click();
    await ui.choice('background', 1).click();
    await ui.choice('accent', 1).click();
    await ui.choice('windows', 1).click();
    await ui.choice('icons', 1).click();
    await ui.toggle('motion').check();
    const pending = ui.pause(Action.Save);
    const save = await ui.change(Action.Save, () => ui.button('apply').click());
    await pending.arrived;
    await ui.button('apply').dispatchEvent('click');
    assert.deepEqual({ ...save, request: 0 }, {
      request: 0, action: Action.Save, slot: 4, bg: 1, accent: 1, windows: 1, icons: 1, motion: 1, shuffle: 0,
      file: save.file, version: 0,
    });
    pending.release();
    await pending.delivered;
    await ui.waitDesktop({ background: 1, windows: 1, icons: 1, motion: true });
    await waitUntil(() => ui.account.state.Version === 1, 'saved version');
    assert.equal(ui.commands.filter(command => command.action === Action.Save).length, 1);
    await ui.page.emulateMedia({ reducedMotion: 'no-preference' });
    const running = () => ui.page.evaluate(() =>
      getComputedStyle(document.querySelector('#workspace > .os-drift'), '::before').animationPlayState);
    const expand = ui.panel.locator('.os-control').nth(1);
    assert.equal(await running(), 'running');
    await expand.click();
    assert.equal(await running(), 'paused', 'Covered desktop suspends wallpaper animation');
    await expand.click();
    assert.equal(await running(), 'running');
    await ui.page.screenshot({ path: path.join(artifacts, 'appearance-desktop.png') });
    await ui.page.setViewportSize({ width: 520, height: 430 });
    await ui.page.waitForFunction(() => document.querySelector('[data-app=appearance]').clientWidth <= 520);
    assert.ok(await ui.panel.locator('.os-content').evaluate(el => el.scrollWidth <= el.clientWidth),
      'No horizontal clipping at 520 px');
    await ui.page.screenshot({ path: path.join(artifacts, 'appearance-compact.png') });
    await ui.page.setViewportSize({ width: 1050, height: 720 });

    const gallery = ui.panel.locator('select[data-action=gallery]');
    assert.equal(await gallery.locator(`option[value="${movie.id}"]`).count(), 0, 'Videos cannot become wallpapers');
    const fromGallery = await ui.change(Action.Image, () => gallery.selectOption(String(photo.id)));
    assert.equal(fromGallery.file, photo.id);
    const gallerySave = await ui.change(Action.Save, () => ui.button('apply').click());
    assert.equal(gallerySave.bg, 4);
    assert.equal(gallerySave.file, photo.id);
    await ui.waitImage();
    await ui.waitDesktop({ background: 4 });
    await ui.page.evaluate(key => window.lagoonHideArt(key), artworkKey);
    await ui.waitDesktop({ background: 0 });
    assert.equal(await ui.image.getAttribute('src'), null);

    const transfersBeforeImport = ui.downloaded.length;
    await ui.change(Action.Import, () => ui.button('external').click());
    await waitUntil(() => ui.commands.some(command => command.action === Action.Image && command.file === -1), 'import preview');
    const externalSave = await ui.change(Action.Save, () => ui.button('apply').click());
    assert.equal(externalSave.bg, 4);
    assert.equal(externalSave.file, -1);
    await ui.waitImage();
    await ui.waitDesktop({ background: 4 });
    assert.ok(ui.downloaded.length > transfersBeforeImport);

    await ui.button('delete').click();
    assert.equal(ui.commands.filter(item => item.action === Action.Delete).length, 0, 'First click only asks to reset');
    const deleted = await ui.change(Action.Delete, () => ui.button('delete').click());
    assert.equal(deleted.slot, 4);
    await waitUntil(() => ui.account.state.Version === 4, 'deleted preset version');
    await ui.waitDesktop({ background: 0, windows: 0, icons: 0, motion: false });

    const inFlight = ui.pause(Action.Image);
    await ui.change(Action.Image, () => gallery.selectOption(String(otherPhoto.id)));
    await inFlight.arrived;
    await ui.changeTier(0, false);
    inFlight.release();
    await inFlight.delivered;
    await ui.waitDesktop({ background: 0, windows: 0, icons: 0, motion: false });
    await ui.button('apply').waitFor();
    assert.equal(await unavailable(ui.button('apply')), false, 'Free appearance remains editable');
    assert.equal(await unavailable(gallery), true, 'Personal photo selection is locked after downgrade');
    assert.equal(await ui.image.getAttribute('src'), null, 'A stale image may not survive revoked access');
    await ui.close();

    const shuffle = await open(browser, images, { tier: 4, state: {
      Version: 3, Active: 0, Shuffle: true,
      Presets: [preset(0, 1, 1, 1, 1, true), preset(1, 2, 4, 2, 2, false), preset(2, 3, 3, 2, 0, false)],
    } });
    await shuffle.page.waitForFunction(() => document.querySelector('#desktop').dataset.background === '3');
    await shuffle.waitDesktop({ windows: 1, icons: 1, motion: true });
    const appearance = await shuffle.desktop.evaluate(node => ({ ...node.dataset }));
    await shuffle.page.evaluate(state => { window.camera.state(state); window.camera.state(state); }, camera);
    await shuffle.page.waitForFunction(expected => JSON.stringify(document.querySelector('#desktop').dataset) === JSON.stringify(expected), appearance);
    assert.equal(shuffle.commands.filter(command => command.action === Action.Save).length, 0, 'Shuffle never changes stored settings');
    assert.equal(shuffle.commands.filter(command => command.action === Action.Open).length, 1, 'State refresh does not re-open appearance');
    await shuffle.page.screenshot({ path: path.join(artifacts, 'appearance-reef.png') });
    await shuffle.close();

    const many = await open(browser, images, { tier: 4, state: {
      Version: 10, Active: 2, Shuffle: true,
      Presets: Array.from({ length: 5 }, (_, i) => preset(i, 4, i, 1, 2, false)),
    } });
    await many.waitImage();
    await many.page.evaluate(device => {
      for (let i = 0; i < 1000; i++) window.lagoonStyle.update({ ...device, battery: i % 100 });
    }, camera);
    assert.deepEqual(many.commands.map(x => [x.action, x.slot]), [[Action.Open, 0], [Action.Image, 4]],
      'Only the chosen wallpaper is transferred. Device refreshes do not load inactive presets.');
    assert.equal(many.downloaded.length, 1);
    await many.close();

    const offline = await open(browser, images, { tier: 3, secure: false, state: {
      Version: 2, Active: 0, Shuffle: false, Presets: [preset(0, 4, 2, 1, 1)],
    } });
    await offline.shortcut.click();
    await offline.waitDesktop({ background: 0, windows: 1, icons: 1 });
    assert.ok(await unavailable(offline.button('external')));
    assert.ok(await unavailable(offline.panel.locator('select[data-action=gallery]')));
    assert.equal(offline.commands.length, 1, 'No insecure image request or repeated retries');
    await offline.close();
    console.log('PASS: Lagoon OS appearance levels, versioned saves, one-use gallery and imported images, revocation, shuffle, and desktop screenshots.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
