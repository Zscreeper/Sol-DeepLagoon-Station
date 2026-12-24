// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const fixturePhoto = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=', 'base64');

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const errors = [];
    const commands = [];
    const siteRequests = [];
    const external = [];
    const bookmarks = new Set([1]);

    function pauseCommand(connection, command, applyBeforePause = false) {
      let arrive, release;
      const arrived = new Promise((resolve, reject) => {
        const timeout = setTimeout(() => reject(new Error(`Bridge command did not arrive: ${command}`)), 5000);
        arrive = () => { clearTimeout(timeout); resolve(); };
      });
      const released = new Promise(resolve => { release = resolve; });
      connection.pause = { command, applyBeforePause, arrive, released };
      return { arrived, release };
    }

    async function openFixture(options, connection, isAdmin = false) {
      const page = await browser.newPage(options);
      let nextImage = 0;
      const imageTransfers = new Set();
      page.setDefaultTimeout(5000);
      page.on('pageerror', error => errors.push(error.message));
      page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
      await page.addInitScript(() => {
        // The game's res:// scheme has no Fetch API support.
        window.fetch = () => Promise.reject(new TypeError('Fetch is unavailable in this WebView'));
        const revokeObjectURL = URL.revokeObjectURL.bind(URL);
        window.revokedPhotoUrls = new Set();
        URL.revokeObjectURL = value => {
          window.revokedPhotoUrls.add(value);
          revokeObjectURL(value);
        };
      });
      await page.route('**/*', async route => {
        const url = new URL(route.request().url());
        if (url.origin !== origin) {
          external.push(url.href);
          return route.abort();
        }
        if (url.pathname === '/cmd') {
          const command = url.search.slice(1);
          if (command === 'ready.0.1') return route.fulfill({ body: '1' });
          commands.push(command);
          const [action, id] = command.split('.');
          const apply = () => {
            if (action === 'web-add') bookmarks.add(Number(id));
            if (action === 'web-remove') bookmarks.delete(Number(id));
          };
          const pause = connection.pause?.command === command ? connection.pause : null;
          if (pause) {
            connection.pause = null;
            if (pause.applyBeforePause) apply();
            pause.arrive();
            await pause.released;
          }
          const accepted = isAdmin || connection.online;
          if (accepted && !pause?.applyBeforePause) apply();
          // A successful bridge request can still be rejected by the server, or lose its bookmark update.
          await route.fulfill({ body: '1' });
          if (!isAdmin && accepted && ['web-open', 'web-sync', 'web-add', 'web-remove'].includes(action))
            await page.evaluate(ids => window.lagoonBrowser.bookmarks(ids), [...bookmarks]);
          return;
        }
        if (url.pathname.startsWith('/web-site.')) {
          assert.equal(url.search, '');
          const encoded = url.pathname.slice('/web-site.'.length);
          assert.match(encoded, /^[A-Za-z0-9_-]+$/);
          const request = JSON.parse(Buffer.from(encoded, 'base64url').toString('utf8'));
          assert(Number.isSafeInteger(request.request) && request.request > 0);
          siteRequests.push(request);
          await route.fulfill({ status: 204 });
          if (request.action === 'image') {
            const transfer = connection.onImage?.(request) === false ? 0 : ++nextImage;
            if (transfer) imageTransfers.add(transfer);
            await page.evaluate(({ id, transfer }) => window.lagoonSites.image(id, transfer), {
              id: request.request, transfer,
            });
            return;
          }
          const response = await connection.onSite?.(request);
          if (response) await page.evaluate(({ id, response }) => window.lagoonSites.reply(id, response), {
            id: request.request, response,
          });
          return;
        }
        if (url.pathname === '/site-image') {
          assert(imageTransfers.delete(Number(url.searchParams.get('id'))), 'Image transfer can only be read once');
          return route.fulfill({ contentType: 'image/png', body: fixturePhoto });
        }
        if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname))
          return route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
        return route.abort();
      });
      await page.goto(origin + '/index.html');
      return page;
    }

    const connection = { online: false };
    const page = await openFixture({ viewport: { width: 872, height: 505 }, colorScheme: 'dark' }, connection);
    const state = {
      computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
      used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false,
      streamLinked: false, streamMounted: false, streamReady: false, streamTitle: '',
    };
    await page.evaluate(state => window.camera.state(state), state);
    async function setNetwork(online) {
      connection.online = online;
      await page.evaluate(online => window.lagoonNetwork(online), online);
    }
    const action = key => page.locator(`[data-action=${key}]`);
    const pageId = () => page.locator('.lb-page').getAttribute('data-page-id');
    const theme = () => page.locator('.lagoon-browser').getAttribute('data-theme');
    const waitCommand = cmd => page.waitForResponse(response => new URL(response.url()).search === '?' + cmd);
    const waitBookmark = value => page.waitForFunction(saved =>
      document.querySelector('[data-action=bookmark]').getAttribute('aria-pressed') === String(saved), value);
    const firstResult = () => page.locator('.lb-result').first().locator('button').getAttribute('data-page-id');

    async function enter(selector, text) {
      const field = page.locator(selector);
      await field.fill(text);
      await field.press('Enter');
    }

    const shortcut = page.locator('#shortcuts [data-open=browser]');
    const signal = page.locator('#network-signal');
    assert.equal(await signal.getAttribute('title'), 'Сеть · Нет сети');
    await page.locator('#indicators').click();
    assert.equal(await page.locator('#os-network').textContent(), 'Нет сети');
    assert.equal(await page.locator('#os-media').textContent(), 'Подключён');
    await page.locator('[data-app=system] .os-close').click();
    await shortcut.click();
    assert.equal(await page.locator('.lb-offline h1').textContent(), 'Нет сети');
    assert.equal(await page.locator('.lb-search').count(), 0);
    assert.deepEqual(commands, []);
    await Promise.all([waitCommand('web-page.0'), setNetwork(true)]);
    assert.deepEqual(commands.slice(0, 2), ['web-open', 'web-page.0']);
    assert.equal(await page.locator('#os-network').textContent(), 'В сети');
    assert.equal(await signal.getAttribute('title'), 'Сеть · В сети');
    assert.equal(await theme(), 'dark');
    await action('theme').click();
    await page.locator('.lb-themes [data-theme=light]').click();
    assert.equal(await theme(), 'light');

    await action('bookmarks').click();
    await page.locator('.lb-bookmarks [data-page-id="1"]').click();
    assert.equal(await page.locator('.lb-cards [data-page-id]').count(), 13);
    await page.locator('.lb-cards [data-page-id="3"]').click();
    assert.equal(await pageId(), '3');
    await action('bookmark').click();
    await waitBookmark(true);
    assert(bookmarks.has(3));
    await action('back').click();
    assert.equal(await pageId(), '1');
    await action('forward').click();
    assert.equal(await pageId(), '3');
    await action('bookmarks').click();
    await page.locator('.lb-bookmark-row').filter({ hasText: 'Ноутбук' }).locator('[data-action=remove-bookmark]').click();
    await waitBookmark(false);
    assert(!bookmarks.has(3));
    await Promise.all([waitCommand('web-page.3'), action('reload').click()]);

    await enter('.lb-address input', 'https://example.com/');
    assert.equal(await pageId(), '3');
    assert(await page.locator('.lb-alert').isVisible());
    await enter('.lb-address input', 'help.dl/missing');
    assert.equal(await pageId(), '3');
    await enter('.lb-address input', 'https://HELP.DL/tripod/');
    assert.equal(await pageId(), '5');
    await action('home').click();
    await enter('.lb-search input', 'оцифровать холст');
    assert.equal(await firstResult(), '6');
    await enter('.lb-address input', 'help.dl/gallery');
    assert.equal(await pageId(), '6');
    await page.getByRole('heading', { name: 'Оцифровать картину', exact: true }).waitFor();
    await action('home').click();
    await enter('.lb-search input', 'portable jukebox');
    assert.equal(await firstResult(), '4');
    await enter('.lb-search input', 'laptop');
    assert.equal(await firstResult(), '3');
    await enter('.lb-search input', 'снять видео');
    assert.equal(await firstResult(), '4');
    assert.equal(await page.locator('.lb-address input').inputValue(), 'снять видео');
    assert(await action('bookmark').isDisabled());
    await enter('.lb-address input', 'Калькулятор');
    assert.equal(await firstResult(), '9');
    await enter('.lb-search input', 'Приложение «Камера»');
    assert.equal(await firstResult(), '7');
    await enter('.lb-search input', '<img src=x>');
    assert(await page.locator('.lb-empty').isVisible());
    assert.equal(await page.locator('.lb-page img').count(), 0);
    assert.equal(page.url(), origin + '/index.html');

    await enter('.lb-address input', 'search.dl');
    await action('bookmark').click();
    await waitBookmark(true);
    assert(bookmarks.has(0));
    for (let index = 0; index < 7; index++) await action('add-tab').click();
    assert.equal(await page.locator('.lb-tab').count(), 8);
    assert(await action('add-tab').isDisabled());
    await page.locator('.lb-tab[data-active=true] [data-action=close-tab]').click();
    assert.equal(await page.locator('.lb-tab').count(), 7);
    await enter('.lb-address input', 'help.dl/notes');
    await page.locator('[data-app=browser] .os-close').click();
    assert(!(await page.locator('.lagoon-browser').isVisible()));
    await Promise.all([waitCommand('web-page.8'), shortcut.click()]);
    assert.equal(await page.locator('.lb-tab').count(), 7);

    await Promise.all([waitCommand('web-page.0'), enter('.lb-address input', 'portable jukebox')]);
    assert.equal(await firstResult(), '4');
    await action('bookmarks').click();
    assert(await page.locator('.lb-bookmarks').isVisible());
    const beforeOffline = commands.length;
    await setNetwork(false);
    assert.equal(await pageId(), null);
    assert.equal(await page.locator('.lb-offline h1').textContent(), 'Нет сети');
    assert.equal(await page.locator('.lb-page > :not(.lb-offline), .lb-bookmark-row').count(), 0);
    assert.equal(await page.locator('.lb-address input').inputValue(), '');
    assert(await page.locator('.lb-address input').isDisabled());
    assert(!(await page.locator('.lb-tabs').textContent()).includes('portable jukebox'));
    for (const key of ['back', 'forward', 'reload', 'home', 'add-tab', 'bookmarks', 'bookmark'])
      assert(await action(key).isDisabled(), key);
    assert.equal(await page.locator('.lb-tab-select:enabled, .lb-tab-close:enabled').count(), 0);
    await page.evaluate(() => {
      document.querySelector('.lb-address input').value = 'help.dl/browser';
      document.querySelector('.lb-address').dispatchEvent(new Event('submit', { cancelable: true }));
    });
    await page.locator('#home').click();
    await page.locator('#launcher [data-open=calculator]').click();
    assert(await page.locator('[data-app=calculator] .os-keys').isVisible());
    await page.locator('[data-app=calculator] .os-close').click();
    assert.deepEqual(commands.slice(beforeOffline), []);
    bookmarks.add(5);
    await Promise.all([waitCommand('web-sync'), setNetwork(true)]);
    await setNetwork(true);
    assert.equal(await firstResult(), '4');
    assert.equal(await page.locator('.lb-tab').count(), 7);
    assert.equal(await page.locator('.lb-address input').inputValue(), 'portable jukebox');
    await action('bookmarks').click();
    await page.locator('.lb-bookmarks [data-page-id="5"]').waitFor();
    assert.deepEqual(commands.slice(beforeOffline), ['web-sync']);
    await Promise.all([waitCommand('web-page.8'), action('back').click()]);

    // Keep an unacknowledged add across an outage and retry after reading the authoritative list.
    const lostAdd = pauseCommand(connection, 'web-add.8');
    const beforeAdd = commands.length;
    await action('bookmark').click();
    await lostAdd.arrived;
    await setNetwork(false);
    await Promise.all([waitCommand('web-add.8'), lostAdd.release()]);
    assert(!bookmarks.has(8));
    await Promise.all([waitCommand('web-add.8'), setNetwork(true)]);
    await waitBookmark(true);
    assert.deepEqual(commands.slice(beforeAdd), ['web-add.8', 'web-sync', 'web-add.8']);

    // A mutation applied before the outage needs neither a second edit nor an extra page report.
    const lostRemove = pauseCommand(connection, 'web-remove.8', true);
    const beforeRemove = commands.length;
    await action('bookmark').click();
    await lostRemove.arrived;
    assert(!bookmarks.has(8));
    await setNetwork(false);
    await Promise.all([waitCommand('web-remove.8'), lostRemove.release()]);
    await Promise.all([waitCommand('web-sync'), setNetwork(true)]);
    await waitBookmark(false);
    assert(await action('bookmark').isEnabled());
    assert.deepEqual(commands.slice(beforeRemove), ['web-remove.8', 'web-sync']);

    // Drop a queued page request from the old connection, then report the active page once.
    const slowPage = pauseCommand(connection, 'web-page.8');
    const beforeQueue = commands.length;
    await action('reload').click();
    await slowPage.arrived;
    await enter('.lb-address input', 'help.dl');
    await setNetwork(false);
    const resumedPage = waitCommand('web-page.1');
    await setNetwork(true);
    slowPage.release();
    await resumedPage;
    assert.equal(await pageId(), '1');
    assert.deepEqual(commands.slice(beforeQueue), ['web-page.8', 'web-sync', 'web-page.1']);

    await setNetwork(false);
    await Promise.all([waitCommand('web-close'), page.locator('[data-app=browser] .os-close').click()]);
    const beforeReopen = commands.length;
    await setNetwork(true);
    await Promise.all([waitCommand('web-page.1'), shortcut.click()]);
    assert.deepEqual(commands.slice(beforeReopen), ['web-open', 'web-page.1']);

    const earlyConnection = { online: true };
    const early = await openFixture({ viewport: { width: 412, height: 392 } }, earlyConnection);
    await early.evaluate(state => {
      window.lagoonNetwork(true);
      window.camera.state(state);
    }, state);
    assert.equal(await early.locator('#network-signal').getAttribute('title'), 'Сеть · В сети');
    assert(await early.locator('#network-signal svg').isVisible());
    await early.close();

    const adminConnection = { online: false };
    const admin = await openFixture({ viewport: { width: 412, height: 392 }, colorScheme: 'light' }, adminConnection, true);
    const beforeAdmin = commands.length;
    await admin.evaluate(() => {
      window.lagoonNetwork(false);
      window.lagoonBrowser.admin('en');
      window.lagoonNetwork(true);
      window.lagoonNetwork(false);
    });
    assert(await admin.locator('.lb-admin').isVisible());
    assert(!(await admin.locator('#desktop').isVisible()));
    assert.equal(await admin.locator('.lb-tab').count(), 1);
    assert.equal(await admin.locator('[data-action=bookmark], [data-action=bookmarks]').count(), 0);
    assert.equal(await admin.locator('.lagoon-browser').getAttribute('data-theme'), 'light');
    await admin.emulateMedia({ colorScheme: 'dark' });
    await admin.waitForFunction(() => document.querySelector('.lagoon-browser').dataset.theme === 'dark');
    await admin.locator('.lb-search input').fill('charge laptop');
    await admin.locator('.lb-search input').press('Enter');
    const result = admin.locator('.lb-result').first();
    assert.equal(await result.locator('button').getAttribute('data-page-id'), '3');
    assert.match(await result.locator('p').textContent(), /battery charge/);
    await Promise.all([
      admin.waitForResponse(response => new URL(response.url()).search === '?web-page.3'),
      result.locator('button').click(),
    ]);
    assert.deepEqual(commands.slice(beforeAdmin), ['web-open', 'web-page.0', 'web-page.0', 'web-page.3']);
    assert(commands.every(command => /^web-(?:open|close|sync|(?:page|add|remove)\.(?:[0-9]|1[01]|2[0-2]))$/.test(command)));
    const date = 1790000000;
    let rows = Array.from({ length: 20 }, (_, i) => ({
      id: 21 - i, login: i === 0 ? '<img src=x>' : 'reader', text: 'Post ' + i,
      created: date, own: false, reported: false,
    }));
    let secure = false;
    let account = '';
    const otherAccounts = new Map();
    let canRevoke = true;
    let holdPage = false;
    let reported = false;
    let activeEditor = '';
    let editorialPost = null;
    let sessions = [
      { id: 31, device: 'Аврора', current: true, remember: true },
      { id: 32, device: 'Маяк', current: false, remember: true },
    ];
    const siteAction = (page, action) => page.locator(`[data-site-action=${action}]`);
    const playerAction = name => siteAction(page, name);
    const authorize = async () => {
      await playerAction('login').click();
      await page.getByText('Вы вошли как station_reader').waitFor();
    };
    connection.onSite = request => {
      const { action, site, id, text, before } = request;
      if (action === 'page') {
        if (holdPage) { holdPage = false; return null; }
        return {
          ok: true, secure, login: site === 12 ? account : otherAccounts.get(site) || '',
          account_id: site === 12 && account ? 2 : otherAccounts.has(site) ? site : 0,
          can_revoke: canRevoke, sessions: site === 12 && account ? sessions : [],
          rows: site !== 12 ? [] : before ? [{ id: 1, login: 'earlier', text: 'Earlier', created: date }]
            : rows.slice(0, 20).map(row => row.id === 21 ? { ...row, reported } : row),
        };
      }
      if (site === 15 && action === 'inbox') return { ok: true, rows: [], unread: 2, next: 0 };
      if (site === 15 && action === 'chat') return { ok: false, error: 'not_found' };
      if (action === 'editor_profiles') return { ok: true, login: account, account_id: 2, can_revoke: true,
        rows: [{ id: 30, login: 'news_desk' }], text_limit: 4000, capabilities: { editors: true, editor_management: true } };
      if (action === 'editors') return { ok: true, login: account, account_id: 2, can_revoke: true,
        rows: activeEditor ? [{ id: 31, login: activeEditor }] : [], capabilities: { editors: true, editor_management: true } };
      if (action === 'editor_set') activeEditor = request.enabled ? request.display.replace(/^@/, '') : '';
      if (action === 'editor_post') editorialPost = { id: 23, author: { id: 30, login: 'news_desk' }, text, created: date };
      if (action === 'profile' && id === 30) return { ok: true, account_id: 2, login: account,
        profile: { id: 30, login: 'news_desk', visible: true }, rows: editorialPost ? [editorialPost] : [] };
      if (action === 'login') {
        if (site === 12) account = 'station_reader';
        else otherAccounts.set(site, 'dlchat_reader');
      }
      if (action === 'reset') return { ok: false, error: 'invalid_reset' };
      if (action === 'logout') {
        if (site === 12) account = '';
        else otherAccounts.delete(site);
      }
      if (action === 'post') rows.unshift({ id: 22, login: account, text, created: date, own: true, reported: false });
      if (action === 'delete') rows = rows.filter(row => row.id !== id);
      if (action === 'report') reported = true;
      if (action === 'revoke') sessions = sessions.filter(session => session.id !== id);
      return { ok: true };
    };
    await action('home').click();
    await enter('.lb-search input', 'DeepTube');
    assert.equal(await firstResult(), '13');
    await page.locator('.lb-result').first().locator('button').click();
    assert.equal(await pageId(), '13');
    await page.getByText('Вы не вошли').waitFor();
    await enter('.lb-address input', 'https://TWINKER.DL/');
    await page.locator('.tw-brand').getByText('Twinker').waitFor();
    await page.locator('.ls-entry').first().waitFor();
    assert.deepEqual(siteRequests.slice(-2).map(({ site, action }) => ({ site, action })), [
      { site: 13, action: 'page' }, { site: 12, action: 'page' },
    ]);
    assert.equal(await page.locator('.ls-site img').count(), 0);
    assert.equal(await page.locator('.ls-entry strong').first().textContent(), '<img src=x>');
    assert.equal(await page.locator('input[type=password]').count(), 0);
    for (const name of ['login', 'register', 'reset']) assert(await playerAction(name).isDisabled(), name);
    const accountLayout = await page.locator('.tw-layout aside .ls-account').evaluate(card => {
      const area = card.getBoundingClientRect();
      const buttons = [...card.querySelectorAll('button')].map(button => button.getBoundingClientRect());
      return buttons.length === 3 && buttons.every((button, i) =>
        button.left >= area.left && button.right <= area.right && button.bottom < area.bottom &&
        Math.abs(button.height - buttons[0].height) < 1 && (!i || button.top > buttons[i - 1].bottom));
    });
    assert(accountLayout, 'Twinker guest actions fit inside the account card on separate rows');
    await playerAction('more').click();
    await page.getByText('Earlier', { exact: true }).waitFor();
    assert.equal(siteRequests.at(-1).before, 2);

    await action('bookmark').click();
    await waitBookmark(true);
    assert(bookmarks.has(12));
    secure = true;
    await action('reload').click();
    await playerAction('register').click();
    await page.getByText('Вы не вошли').waitFor();
    assert.deepEqual(Object.keys(siteRequests.find(request => request.action === 'register')).sort(), ['action', 'request', 'site']);
    await playerAction('reset').click();
    await page.getByText('Код сброса недействителен или уже использован.').waitFor();
    assert.deepEqual(Object.keys(siteRequests.at(-1)).sort(), ['action', 'request', 'site']);
    await authorize();
    await playerAction('settings').click();
    await playerAction('revoke').waitFor();
    await playerAction('revoke').click();
    await playerAction('revoke').waitFor({ state: 'detached' });
    await page.getByText('Вы вошли как station_reader').waitFor();
    assert(!sessions.some(session => session.id === 32));
    assert.equal(await playerAction('revoke').count(), 0);
    await playerAction('all').click();

    const postInput = page.getByRole('textbox', { name: /Новая публикация/ });
    const draft = 'Черновик 🫧';
    await postInput.fill(draft);
    let beforeInvalidate = siteRequests.length;
    rows[0].text = 'Updated after moderation';
    await page.evaluate(() => {
      for (let i = 0; i < 10; i++) window.lagoonSites.reply(0, { site: 12, content: true });
    });
    await page.getByText('Updated after moderation', { exact: true }).waitFor();
    assert.equal(await postInput.inputValue(), draft);
    assert.deepEqual(siteRequests.slice(beforeInvalidate).map(({ site, action }) => ({ site, action })), [
      { site: 12, action: 'page' },
    ]);

    // A replacement session using the same account does not inherit the draft.
    sessions[0] = { ...sessions[0], id: 34 };
    rows[0].text = 'Same account, new session';
    await page.evaluate(() => window.lagoonSites.reply(0, { site: 12, content: true }));
    await page.getByText('Same account, new session', { exact: true }).waitFor();
    assert.equal(await postInput.inputValue(), '');

    // Revocation supersedes a pending content refresh even if the reply still carries the old identity.
    await postInput.fill(draft);
    rows[0].text = 'Session revoked';
    await page.evaluate(() => {
      window.lagoonSites.reply(0, { site: 12, content: true });
      window.lagoonSites.reply(0, { site: 12 });
    });
    await page.getByText('Session revoked', { exact: true }).waitFor();
    assert.equal(await postInput.inputValue(), '');

    await postInput.fill('а'.repeat(501));
    const beforeLongPost = siteRequests.length;
    await playerAction('submit-post').click();
    assert.equal(siteRequests.length, beforeLongPost);
    assert(await page.getByText('Введите от 1 до 500 символов.').isVisible());
    const prefix = 'Привет из LagoonNet 🫧 ';
    const postText = prefix + '🌊'.repeat(500 - Array.from(prefix).length);
    await postInput.fill(postText);
    await playerAction('submit-post').click();
    await page.getByText(postText, { exact: true }).waitFor();
    assert.equal(siteRequests.find(request => request.action === 'post').text, postText);
    await playerAction('delete').click();
    await page.locator('.ls-form-inline').getByRole('button', { name: 'Подтвердить' }).click();
    await page.getByText(postText, { exact: true }).waitFor({ state: 'detached' });
    await playerAction('report').first().click();
    const beforeEmptyReport = siteRequests.length;
    await playerAction('submit-report').click();
    assert.equal(siteRequests.length, beforeEmptyReport);
    await page.locator('.ls-form-inline').getByRole('textbox', { name: /Причина/ }).fill('Причина жалобы');
    await playerAction('submit-report').click();
    await page.getByText('Жалоба отправлена').waitFor();

    await playerAction('editorial').click();
    await playerAction('editors').click();
    await page.getByRole('textbox', { name: '@логин редактора' }).fill('@desk_editor');
    await playerAction('editor-grant').click();
    await playerAction('editor-revoke').waitFor();
    assert(siteRequests.some(request => request.action === 'editor_set' && request.display === '@desk_editor' && request.enabled));
    await playerAction('editor-revoke').click();
    await playerAction('editor-revoke').waitFor({ state: 'detached' });
    await playerAction('editorial').click();
    await playerAction('editor-compose').click();
    const edition = page.getByRole('dialog');
    await edition.getByRole('textbox').fill('Рейс прибыл по расписанию');
    assert.equal(await edition.locator('[data-site-action=save-draft]').count(), 0);
    await edition.locator('[data-site-action=submit-post]').click();
    await page.getByText('Рейс прибыл по расписанию', { exact: true }).waitFor();
    assert(siteRequests.some(request => request.action === 'editor_post' && request.id === 30));
    await playerAction('all').click();
    await postInput.waitFor();

    await action('add-tab').click();
    await enter('.lb-address input', 'breddit.dl/settings');
    assert.equal(await pageId(), '14');
    await page.getByText('Вы не вошли').waitFor();
    await enter('.lb-address input', 'dlchat.dl');
    await page.getByText('Вы не вошли').waitFor();
    assert.equal(await pageId(), '15');
    await playerAction('login').click();
    await page.locator('[data-dc-action=dc-settings]').click();
    await page.getByText('Вы вошли как dlchat_reader').waitFor();
    await page.evaluate(() => window.lagoonSites.dlChatBadge(101, 17,
      { title: 'Private chat', text: '<em>Photo description</em>' }));
    assert.equal(await page.locator('#dlchat-notices span').textContent(), '99+');
    assert.equal(await page.locator('#dlchat-preview span').textContent(), '<em>Photo description</em>');
    assert.equal(await page.locator('#dlchat-preview em').count(), 0);
    await page.locator('#dlchat-preview').click();
    await page.waitForFunction(() => document.querySelector('.lb-address input').value === 'dlchat.dl/chat/17');
    assert(await page.locator('#dlchat-preview').isHidden());
    await page.evaluate(() => window.lagoonSites.dlChatBadge(2, 17, { title: 'Test', text: 'Personal text' }));
    await setNetwork(false);
    assert(await page.locator('#dlchat-notices').isHidden());
    assert.equal(await page.locator('#dlchat-preview span').textContent(), '');
    await setNetwork(true);
    await enter('.lb-address input', 'dlchat.dl/settings');
    await page.getByText('Вы вошли как dlchat_reader').waitFor();
    assert(siteRequests.some(request => request.action === 'login' && request.site === 15));
    await playerAction('logout').click();
    await page.getByText('Вы не вошли').waitFor();
    account = '';
    beforeInvalidate = siteRequests.length;
    await page.evaluate(() => window.lagoonSites.reply(0, { site: 12, content: true }));
    await page.waitForTimeout(250);
    assert.equal(siteRequests.length, beforeInvalidate);
    await page.evaluate(() => { for (let i = 0; i < 10; i++) window.lagoonSites.reply(0, { site: 15 }); });
    await page.getByText('Вы не вошли').waitFor();
    assert.deepEqual(siteRequests.slice(beforeInvalidate).map(request => request.site), [15]);
    await page.getByRole('button', { name: 'Twinker', exact: true }).first().click();
    await page.getByText('Вы не вошли').waitFor();
    assert.equal(await page.getByText('Вы вошли как station_reader').count(), 0);
    canRevoke = false;
    sessions.push({ id: 33, device: 'Гостиная', current: false, remember: false });
    await authorize();
    await playerAction('settings').click();
    await playerAction('logout').waitFor();
    assert.equal(await playerAction('revoke').count(), 0);
    await playerAction('all').click();

    holdPage = true;
    const waitSiteResponse = page.waitForResponse(response => new URL(response.url()).pathname.startsWith('/web-site.'));
    await action('reload').click();
    await waitSiteResponse;
    const stale = siteRequests.at(-1).request;
    await setNetwork(false);
    await page.evaluate(stale => window.lagoonSites.reply(stale, { ok: true, secure: true, login: 'stale' }), stale);
    assert.equal(await page.locator('.ls-site').count(), 0);
    await setNetwork(true);
    await page.getByText('Вы вошли как station_reader').waitFor();
    await playerAction('settings').click();
    await playerAction('logout').click();
    await page.getByText('Вы не вошли').waitFor();

    adminConnection.onSite = request => {
      assert.equal(request.site, 12);
      const post = { id: 4, site: 12, login: 'starlight', actor_name: 'Officer', character: 'Janus', text: 'Starboard',
        created: date, hidden: true, deleted: false };
      const list = {
        posts: [post, { ...post, id: 3, text: 'Deleted post', deleted: true },
          { ...post, id: 2, text: 'Visible post', hidden: false }],
        reports: [{ id: 9, site: 12, post_id: 4, login: 'starlight', actor_name: 'Pilot', text: 'Report reason',
          post_text: 'Starboard', created: date, resolved: false }],
        profiles: [{ id: 107, site: 12, login: 'starlight', display: 'Starlight', bio: 'Reviewed biography',
          created: date, cover: true, hidden: false, retired: true }],
        comments: [{ id: 108, site: 12, post_id: 4, login: 'starlight', text: 'A reviewed comment', created: date,
          hidden: true, deleted: false }],
        cases: [{ id: 109, site: 12, kind: 'profile', item_id: 107, login: 'pilot', item_login: 'starlight',
          text: 'Profile report reason', item_text: 'Reviewed biography', created: date, resolved: false }],
        bans: [{ id: 8, site: 12, post_id: 4, target: 'player', subject: 'Starlight', text: 'Restriction reason',
          created: date, expires: 0, active: true }],
        journal: [{ id: 1, at: date, actor: 'Moderator', action: 'account_reset', site: 15,
          account_id: 2, item_id: 4, details: 'Recorded action' }],
      };
      return { ok: true, rows: list[request.action] };
    };
    const adminAction = name => siteAction(admin, name);
    await admin.locator('.lb-address input').fill('twinker.dl');
    await admin.locator('.lb-address input').press('Enter');
    await admin.getByText('Twinker moderation').waitFor();
    await admin.getByText('Hidden', { exact: true }).waitFor();
    assert.equal(await adminAction('login').count(), 0);
    assert.equal(await adminAction('restore').count(), 1);
    assert.equal(await admin.getByText('Deleted by author').count(), 1);
    await adminAction('hide').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Hide this post');
    await admin.locator('.ls-form-inline').getByRole('button', { name: 'Confirm' }).click();
    await adminAction('restore').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Show again');
    await admin.locator('.ls-form-inline').getByRole('button', { name: 'Confirm' }).click();
    await adminAction('ban').first().click();
    const banForm = admin.locator('.ls-form-inline');
    await banForm.getByRole('combobox').selectOption('player');
    await banForm.getByRole('spinbutton').fill('0');
    await banForm.getByRole('textbox', { name: /Reason/ }).fill('Spam');
    await banForm.getByRole('button', { name: 'Confirm' }).click();
    await adminAction('reports').click();
    await admin.getByText('Report reason').waitFor();
    await adminAction('resolve').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Reviewed');
    await admin.locator('.ls-form-inline').getByRole('button', { name: 'Confirm' }).click();
    await adminAction('bans').click();
    await admin.getByText('Restriction reason').waitFor();
    await adminAction('unban').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Appeal approved');
    await admin.locator('.ls-form-inline').getByRole('button', { name: 'Confirm' }).click();
    await adminAction('journal').click();
    await admin.getByText('account_reset · dlchat.dl').waitFor();
    assert.deepEqual(siteRequests.filter(request => ['hide', 'restore', 'ban', 'resolve', 'unban'].includes(request.action))
      .map(({ request, ...command }) => command), [
      { site: 12, action: 'hide', id: 2, text: 'Hide this post' },
      { site: 12, action: 'restore', id: 4, text: 'Show again' },
      { site: 12, action: 'ban', id: 4, text: 'Spam', target: 'player', minutes: 0 },
      { site: 12, action: 'resolve', id: 9, text: 'Reviewed' },
      { site: 12, action: 'unban', id: 8, text: 'Appeal approved' },
    ]);
    await adminAction('profiles').click();
    await admin.getByText('Past version').waitFor();
    await adminAction('preview-photo').click();
    await admin.locator('dialog .tw-admin-full[src^="blob:"]').waitFor();
    await adminAction('close-media').click();
    assert(siteRequests.some(req => req.action === 'image' && req.target === 'cover' && req.id === 107 && !req.preview));
    await adminAction('hide_profile').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Hide this version');
    await adminAction('submit-hide_profile').click();
    await adminAction('comments').click();
    await admin.getByText('A reviewed comment').waitFor();
    await adminAction('restore_comment').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Restore the comment');
    await adminAction('submit-restore_comment').click();
    await adminAction('cases').click();
    await admin.getByText('Profile report reason').waitFor();
    await adminAction('resolve_case').click();
    await admin.locator('.ls-form-inline').getByRole('textbox', { name: /Reason/ }).fill('Resolved after review');
    await adminAction('submit-resolve_case').click();
    await admin.locator('.lb-toolbar [data-action=back]').click();
    await admin.getByText('A reviewed comment').waitFor();
    assert.deepEqual(siteRequests.filter(req => ['hide_profile', 'restore_comment', 'resolve_case'].includes(req.action))
      .map(({ action, id, text }) => ({ action, id, text })), [
      { action: 'hide_profile', id: 107, text: 'Hide this version' },
      { action: 'restore_comment', id: 108, text: 'Restore the comment' },
      { action: 'resolve_case', id: 109, text: 'Resolved after review' },
    ]);

    // A real admin browser mounts the case reader, never the player inbox.
    adminConnection.onSite = request => {
      assert.equal(request.site, 15);
      if (request.action === 'dc_reports') return { ok: true, rows: [
        { id: 76, kind: 'message', item_id: 501, actor_name: 'Writer', text: 'DLChat report', created: date,
          available: true, resolved: false, hidden: false },
      ] };
      assert.equal(request.action, 'dc_evidence');
      assert.equal(request.id, 76);
      return { ok: true, rows: [
        { id: 201, case_id: 76, role: 'target', item_id: 501, text: 'Message at report time',
          actor_name: 'Writer', photo_mask: 1, created: date },
      ], next: 0 };
    };
    await admin.locator('.lb-address input').fill('dlchat.dl');
    await admin.locator('.lb-address input').press('Enter');
    await admin.getByText('DLChat report', { exact: true }).waitFor();
    assert.equal(await adminAction('login').count(), 0);
    await adminAction('dc-open-evidence').click();
    await admin.getByText('Message at report time', { exact: true }).waitFor();
    const evidenceImage = req => req.site === 15 && req.action === 'image' && req.target === 'evidence';
    assert(!siteRequests.some(evidenceImage));
    await adminAction('dc_photo').click();
    await admin.locator('.dc-admin-dialog img[src^="blob:"]').waitFor();
    assert(siteRequests.some(req => evidenceImage(req) && req.id === 76 && req.reply_id === 201 && req.slot === 0));
    await adminAction('close').click();

    let hiddenNews = false;
    adminConnection.onSite = request => {
      assert.equal(request.site, 16);
      if (request.action === 'news_hide') {
        assert.equal(request.id, 13);
        assert.equal(request.text, 'Check report');
        hiddenNews = true;
        return { ok: true };
      }
      if (request.action === 'journal') return {
        ok: true, rows: [{ id: 72, at: date, action: 'news_hide', item_id: 13, actor: 'Admin', details: 'Check report' }],
      };
      assert.equal(request.action, 'news_reports');
      return { ok: true, rows: [{ id: 91, article_id: 13, version_id: 37, title: 'Press office',
        actor_name: 'Witness', actor_uid: 'fixture', text: 'Reported version', created: date,
        photo_mask: 128, hidden: hiddenNews, article_text: 'Original article' }] };
    };
    await admin.locator('.lb-address input').fill('news.dl');
    await admin.locator('.lb-address input').press('Enter');
    await admin.locator('p.news-admin-text').filter({ hasText: 'Reported version' }).waitFor();
    await admin.locator('.news-admin-row time').waitFor();
    await adminAction('news_photo').click();
    await admin.locator('.news-admin-dialog img[src^="blob:"]').waitFor();
    assert(siteRequests.some(x => x.site === 16 && x.action === 'image' && x.id === 37 && x.slot === 7));
    await adminAction('close').click();
    await adminAction('news_hide').click();
    await admin.locator('.news-admin-decision textarea').fill('Check report');
    await admin.locator('.news-admin-dialog [data-site-action=news_hide]').click();
    await adminAction('news_restore').waitFor();
    assert(hiddenNews);
    await adminAction('journal').click();
    await admin.getByText('Check report', { exact: true }).waitFor();
    await admin.locator('.news-admin-row time').waitFor();

    let forumHidden = false;
    adminConnection.onSite = request => {
      assert.equal(request.site, 14);
      if (request.action === 'br_hide') {
        assert.equal(request.id, 13);
        assert.equal(request.text, 'Check thread');
        forumHidden = true;
        return { ok: true };
      }
      if (request.action === 'br_boards')
        return { ok: true, rows: [{ id: 1, title: 'General', board: 'b', hidden: false, threads: 1 }] };
      assert.equal(request.action, 'br_threads');
      assert.equal(request.board, 'b');
      return { ok: true, rows: [{ id: 13, thread_id: 13, board: 'b', title: 'Red light', created: date,
        actor_uid: 'fixture', actor_name: 'Actual author', text: 'Post with photo', photo_mask: 4, hidden: forumHidden }] };
    };
    await admin.locator('.lb-address input').fill('breddit.dl');
    await admin.locator('.lb-address input').press('Enter');
    await adminAction('board-threads').click();
    await admin.getByText('Post with photo', { exact: true }).waitFor();
    await adminAction('br_photo').click();
    await admin.locator('.br-admin-dialog img[src^="blob:"]').waitFor();
    assert(siteRequests.some(x => x.site === 14 && x.action === 'image' && x.id === 13 && x.slot === 2 && !x.preview));
    await adminAction('close').click();
    await adminAction('br_hide').click();
    await admin.locator('.br-admin-dialog textarea').fill('Check thread');
    await admin.locator('.br-admin-dialog [data-site-action=br_hide]').click();
    await adminAction('br_restore').waitFor();
    assert(forumHidden);
    assert.deepEqual(errors, []);

    const self = { id: 101, login: 'navigator', display: 'Navigator', private: false, own: true, version: 410 };
    const other = { id: 102, login: 'lightkeeper', display: 'Lightkeeper', private: true, own: false, version: 411 };
    const ringing = { id: 103, login: 'watcher', display: 'Watcher', private: false, own: false, version: 412 };
    const socialPost = { id: 77, author: self, text: 'The northern beacon is lit.', created: date,
      own: true, reported: false, photos: 1, comments: 1, reactions: { heart: 0 }, reaction: '' };
    let commentRows = [{ id: 88, author: other, text: 'I can see the beacon.', created: date, own: false,
      reported: false, reply_id: 0, reply_login: '', deleted: false, reactions: {}, reaction: '' }];
    let unread = 2;
    let profileBio = 'Signal watch';
    let pinned = false;
    let requestRows = [{ ...ringing, cursor: 610 }];
    let followerRows = [];
    let needsImageRetry = true;
    const firstSocialRequest = siteRequests.length;
    const socialConnection = {
      online: true,
      onImage(request) {
        if (request.target === 'post' && request.id === 77 && !request.preview && needsImageRetry) {
          needsImageRetry = false;
          return false;
        }
        return true;
      },
      onSite(request) {
        const { action, id, text, target } = request;
        const common = { ok: true, secure: true, login: self.login, account_id: self.id, can_revoke: true,
          unread, sessions: [{ id: 685, device: 'Aurora', current: true, remember: true }] };
        if (action === 'page') return { ...common, rows: target === 'following' ? [] : [socialPost] };
        if (action === 'search') return { ...common, rows: [{ ...other }] };
        if (action === 'profile') {
          const user = id === other.id ? other : self;
          return { ...common, profile: { ...user, bio: user.own ? profileBio : 'Private biography', cover: false,
            visible: user.own, followers: followerRows.length, following_count: 0, created: date },
          pinned: user.own && pinned ? socialPost : null, rows: user.own && !pinned ? [socialPost] : [] };
        }
        if (action === 'requests') return { ...common, rows: requestRows };
        if (action === 'followers') return { ...common, rows: followerRows };
        if (action === 'thread') return { ...common, post: socialPost,
          focused: commentRows.find(row => row.id === request.reply_id),
          rows: commentRows.filter(row => row.id !== request.reply_id) };
        if (action === 'reactors') return { ...common, rows: [{ ...self, reaction: 'heart', cursor: 725 }] };
        if (action === 'notifications') return { ...common, rows: [
          { id: 901, kind: 'reply', author: other, post_id: 77, comment_id: 88, created: date, count: 1, read: !unread },
          { id: 900, kind: 'request', author: ringing, post_id: 0, comment_id: 0, created: date, count: 1, read: !unread },
        ] };
        if (action === 'gallery') return { ok: true, rows: Array.from({ length: 5 }, (_, i) =>
          ({ id: i + 501, camera: i > 2, size: 1024 })) };
        if (action === 'mark_read') unread = 0;
        if (action === 'follow') other.pending = true;
        if (action === 'unfollow') other.pending = false;
        if (action === 'approve') {
          followerRows = requestRows;
          requestRows = [];
        }
        if (action === 'remove_follower') followerRows = [];
        if (action === 'privacy') self.private = request.enabled;
        if (action === 'profile_save') {
          self.display = request.display;
          self.avatar = request.avatar > 0;
          profileBio = request.bio;
        }
        if (action === 'pin') pinned = id > 0;
        if (action === 'react' && target === 'post') {
          socialPost.reaction = request.reaction;
          socialPost.reactions.heart = request.reaction ? 1 : 0;
        }
        if (action === 'comment') commentRows = [{ id: 89, author: self, own: true, text, created: date,
          reported: false, reply_id: request.reply_id, reply_login: other.login, reactions: {} }, ...commentRows];
        if (action === 'delete_comment') commentRows = commentRows.filter(row => row.id !== id);
        if (action === 'report_comment') commentRows[0].reported = true;
        if (action === 'report_profile') other.reported = true;
        if (action === 'post') {
          socialPost.photos = request.photos.length;
          socialPost.text = text;
        }
        return { ok: true };
      },
    };
    const socialPage = await openFixture({ viewport: { width: 412, height: 392 }, colorScheme: 'dark' }, socialConnection);
    await socialPage.evaluate(state => {
      window.camera.language('en');
      window.camera.state(state);
      window.lagoonNetwork(true);
      window.lagoonSites.badge(2);
    }, state);
    const sa = name => siteAction(socialPage, name);
    const socialAddress = () => socialPage.locator('.lb-address input').inputValue();
    const socialChrome = name => socialPage.locator(`[data-action=${name}]`);
    const iconBadge = socialPage.locator('#twinker-notices');
    assert.equal(await iconBadge.textContent().then(value => value.trim()), '2');
    await iconBadge.click();
    await socialPage.getByText('replied to your comment').waitFor();
    assert.equal(await socialAddress(), 'twinker.dl/notifications');
    assert.equal(await socialPage.locator('.lagoon-browser').getAttribute('data-theme'), 'dark');
    assert.equal(await socialPage.locator('.tw-notice-unread').count(), 2);
    await sa('mark-read').click();
    await iconBadge.waitFor({ state: 'hidden' });
    await socialPage.getByText('replied to your comment').waitFor();
    assert.equal(await socialPage.locator('.tw-notice-unread').count(), 0);
    await socialPage.getByRole('button', { name: 'Open post', exact: true }).click();
    await socialPage.locator('.tw-focused').waitFor();
    assert(siteRequests.some(req => req.action === 'thread' && req.id === 77 && req.reply_id === 88));
    assert.equal(await socialAddress(), 'twinker.dl/post/77?comment=88');
    await sa('preview-photo').first().scrollIntoViewIfNeeded();
    const singlePhoto = sa('preview-photo').first().locator('img[src^="blob:"]');
    await singlePhoto.waitFor();
    const singleRequests = siteRequests.slice(firstSocialRequest).filter(req => req.action === 'image' && req.id === 77);
    assert(singleRequests.length >= 2 && singleRequests.every(req => req.preview === false));
    assert.equal(await singlePhoto.evaluate(img => getComputedStyle(img).imageRendering), 'pixelated');
    await sa('preview-photo').first().click();
    const fullPhoto = socialPage.locator('dialog .tw-full-photo img[src^="blob:"]');
    assert.equal(await fullPhoto.getAttribute('src'), await singlePhoto.getAttribute('src'));
    assert.equal(await fullPhoto.evaluate(img => getComputedStyle(img).imageRendering), 'pixelated');
    await sa('close-dialog').click();
    await sa('react-heart').first().click();
    await socialPage.locator('.tw-entry [data-site-action=react-heart][aria-pressed=true]').waitFor();
    await sa('reactors').click();
    await socialPage.getByText('❤️ Like').waitFor();
    assert.equal(await socialAddress(), 'twinker.dl/post/77/reactions');
    await socialChrome('back').click();
    await socialPage.getByText('I can see the beacon.').waitFor();
    await sa('react-heart').first().click();
    await socialPage.locator('.tw-entry [data-site-action=react-heart][aria-pressed=false]').waitFor();
    await sa('reply').click();
    await socialPage.getByRole('textbox', { name: 'Comment', exact: true }).fill('Checking in.');
    await sa('submit-comment').click();
    await socialPage.getByText('Checking in.', { exact: true }).waitFor();
    assert.equal(siteRequests.find(req => req.action === 'comment' && req.id === 77).reply_id, 88);
    await sa('delete-comment').click();
    await sa('submit-delete_comment').click();
    await socialPage.getByText('Checking in.', { exact: true }).waitFor({ state: 'detached' });
    await sa('report-comment').click();
    await socialPage.getByRole('textbox', { name: 'Reason', exact: true }).fill('Check the comment.');
    await sa('submit-report_comment').click();
    await socialPage.getByText('Report submitted', { exact: true }).waitFor();
    assert(siteRequests.some(req => req.action === 'report_comment' && req.id === 88));

    await socialPage.locator('.tw-nav [data-site-action=search]').click();
    await socialPage.getByRole('searchbox').fill('Light keeper');
    await sa('submit-search').click();
    await socialPage.getByRole('button', { name: 'Lightkeeper', exact: true }).click();
    await socialPage.getByText('Private profile', { exact: true }).waitFor();
    assert.equal(await socialAddress(), 'twinker.dl/profile/102');
    assert.equal(await socialPage.getByText('Private biography').count(), 0);
    await sa('follow').click();
    await socialPage.getByRole('button', { name: 'Cancel request' }).click();
    await socialPage.getByRole('button', { name: 'Request to follow' }).waitFor();
    await sa('report-profile').click();
    await socialPage.getByRole('textbox', { name: 'Reason', exact: true }).fill('Check this profile version.');
    await sa('submit-report_profile').click();
    await socialPage.getByText('Report submitted', { exact: true }).waitFor();
    assert(siteRequests.some(req => req.action === 'report_profile' && req.id === other.version));
    await socialChrome('back').click();
    await socialPage.getByRole('button', { name: 'Lightkeeper', exact: true }).waitFor();
    assert.equal(await socialAddress(), 'twinker.dl/search?q=Light%20keeper');
    await socialChrome('forward').click();
    await socialPage.getByText('Private profile', { exact: true }).waitFor();

    await socialPage.locator('.tw-nav [data-site-action=profile]').click();
    await sa('privacy').click();
    await socialPage.getByRole('button', { name: 'Make profile public' }).waitFor();
    await sa('requests').click();
    await sa('approve').click();
    await socialPage.getByText('Nothing here yet.').waitFor();
    await socialPage.locator('.tw-nav [data-site-action=profile]').click();
    await socialPage.getByRole('button', { name: 'Followers 1' }).click();
    await sa('remove-follower').click();
    await socialPage.getByText('Nothing here yet.').waitFor();
    await socialPage.locator('.tw-nav [data-site-action=profile]').click();
    await sa('edit').click();
    await socialPage.getByRole('textbox', { name: 'Display name' }).fill('Northwatch');
    await socialPage.getByRole('textbox', { name: 'Bio' }).fill('A revised profile');
    await sa('choose-avatar').click();
    await sa('select-photo').first().click();
    await sa('use-photos').click();
    const avatarZoom = socialPage.locator('.tw-crop').first().getByRole('slider', { name: 'Zoom' });
    await avatarZoom.press('End');
    await sa('save-profile').click();
    await socialPage.getByText('A revised profile', { exact: true }).waitFor();
    const savedProfile = siteRequests.find(req => req.action === 'profile_save');
    assert.equal(savedProfile.avatar, 501);
    assert.equal(savedProfile.avatar_zoom, 400);
    await sa('pin').click();
    await socialPage.getByText('Pinned', { exact: true }).waitFor();
    await sa('pin').click();
    await socialPage.getByText('Pinned', { exact: true }).waitFor({ state: 'detached' });

    await socialPage.locator('.tw-nav [data-site-action=following]').click();
    await socialPage.getByText('No posts from accounts you follow yet.').waitFor();
    assert(siteRequests.some(req => req.action === 'page' && req.target === 'following'));
    await sa('all').click();
    await sa('attach-photos').click();
    const attachments = sa('select-photo');
    await attachments.first().locator('img[src^="blob:"]').waitFor();
    assert(siteRequests.some(req => req.action === 'image' && req.target === 'gallery' && req.id === 501 && req.preview));
    for (let i = 0; i < 5; i++) await attachments.nth(i).click();
    assert.equal(await socialPage.locator('dialog [data-site-action=select-photo][aria-pressed=true]').count(), 4);
    await sa('use-photos').click();
    const gridStart = siteRequests.length;
    await sa('submit-post').click();
    await socialPage.locator('.tw-entry [data-site-action=preview-photo]').nth(3).waitFor();
    const posted = siteRequests.slice(firstSocialRequest).find(req => req.action === 'post');
    assert.deepEqual([posted.text, posted.photos], ['', [501, 502, 503, 504]]);
    await socialPage.locator('.tw-entry [data-site-action=preview-photo]').first().scrollIntoViewIfNeeded();
    // Credits are checked asynchronously after the image element is unhidden.
    // Wait for the actual blob URL before testing its revocation.
    const loadedImage = socialPage.locator('.tw-entry [data-site-action=preview-photo] img:not([hidden])[src^="blob:"]').first();
    const beforeHideImage = await loadedImage.getAttribute('src');
    assert.match(beforeHideImage, /^blob:/);
    const gridRequests = siteRequests.slice(gridStart).filter(req => req.action === 'image' && req.target === 'post' && req.id === 77);
    assert(gridRequests.length > 0 && gridRequests.every(req => req.preview === true));
    await sa('preview-photo').first().click();
    assert.notEqual(await fullPhoto.getAttribute('src'), beforeHideImage);
    assert(siteRequests.slice(gridStart).some(req => req.action === 'image' && req.id === 77 && req.slot === 0 && !req.preview));
    await sa('close-dialog').click();
    assert(await socialPage.evaluate(() => {
      const page = document.querySelector('.lb-page');
      return page.scrollWidth <= page.clientWidth + 1;
    }));
    socialPost.photos = 0;
    await socialPage.evaluate(() => window.lagoonSites.reply(0, { site: 12, content: true }));
    await socialPage.locator('.tw-entry').waitFor();
    assert.equal(await sa('preview-photo').count(), 0);
    assert(await socialPage.evaluate(src => window.revokedPhotoUrls.has(src), beforeHideImage));

    socialPost.photos = 1;
    await socialChrome('reload').click();
    await socialPage.locator('.tw-entry [data-site-action=preview-photo]').first().scrollIntoViewIfNeeded();
    const inPageImage = await loadedImage.getAttribute('src');
    assert.match(inPageImage, /^blob:/);
    await socialChrome('theme').click();
    await socialPage.locator('.lb-themes [data-theme=light]').click();
    assert.equal(await socialPage.locator('.lagoon-browser').getAttribute('data-theme'), 'light');
    await socialPage.evaluate(() => {
      window.lagoonSites.badge(1);
      window.lagoonNetwork(false);
    });
    assert.equal(await socialPage.locator('.tw-entry').count(), 0);
    assert(await iconBadge.isHidden());
    assert(await socialPage.evaluate(src => window.revokedPhotoUrls.has(src), inPageImage),
      'Leaving coverage revokes the active photo URL');
    await socialPage.close();

    assert.deepEqual(external, []);
    assert.deepEqual(errors, []);
    console.log('PASS: Lagoon Browser, Twinker social pages, photo delivery and revocation, notifications, and moderation.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
