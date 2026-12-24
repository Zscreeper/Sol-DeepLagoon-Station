const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const origin = 'https://lagoon-room-test.invalid';
const resources = path.resolve(__dirname, '../../Resources/Camera');
const photo = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=', 'base64');

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const errors = [];
  try {
    async function openFixture(kind, owner) {
      const page = await browser.newPage({ viewport: { width: 900, height: 600 } });
      page.setDefaultTimeout(5000);
      page.on('pageerror', error => errors.push(error.message));
      await page.route('**/*', route => {
        const url = new URL(route.request().url());
        if (url.origin !== origin) return route.abort();
        if (url.pathname === '/tube-media') return route.fulfill({ contentType: 'application/octet-stream', body: photo });
        if (url.pathname === '/cmd' || url.pathname.startsWith('/web-')) return route.fulfill({ body: '1' });
        const file = path.join(resources, path.basename(url.pathname));
        return fs.existsSync(file) ? route.fulfill({ path: file }) :
          route.fulfill({ body: '', contentType: file.endsWith('.css') ? 'text/css' : 'text/javascript' });
      });
      await page.goto(origin + '/index.html');
      if (!await page.evaluate(() => !!window.lagoonRoomMedia))
        await page.addScriptTag({ url: origin + '/room-media.js' });
      await page.evaluate(({ kind, owner }) => {
        window.driveRoomActions = [];
        window.playback = [];
        let photo = 7;
        let lists = [{ name: 'Вечер', videos: [{ id: 33, title: 'Волны', available: true }] }];
        window.lagoonSites.mount = (_, site, __, ___, route) => {
          window.playback.push({ site: site.id, route });
          return { dispose() { window.playback.push('stopped'); } };
        };
        window.lagoonPlus = async (action, fields = {}) => {
          window.driveRoomActions.push({ action, fields });
          if (action === 'room_home') return {
            ok: true, owner, photo, lists, choices: [{ id: 7, name: 'Риф' }, { id: 8, name: 'Океан' }],
          };
          if (action === 'room_set_photo') {
            photo = fields.id;
            return { ok: true };
          }
          if (action === 'room_photo') {
            const result = {
              ok: true, transfer: 1, entry: { Name: 'Риф' },
              credits: [{ key: 'withdraw', Title: 'Картина', Author: 'Мира' }],
            };
            setTimeout(() => window.lagoonDrive.receive(1, 1, 'ok', result), 0);
            return result;
          }
          if (action === 'room_list_add') {
            lists = [...lists, { name: fields.title, videos: [] }];
            return { ok: true };
          }
          if (action === 'room_track_add') {
            lists.find(list => list.name === fields.title).videos.push({ id: fields.id, title: 'Новый трек', available: true });
            return { ok: true };
          }
          return { ok: false, error: 'invalid_request' };
        };
        window.camera.state({
          roomMedia: kind, computer: true, laptop: false, online: true, files: [], source: [], capture: 0,
        });
        window.lagoonNetwork(true);
      }, { kind, owner });
      return page;
    }

    const frame = await openFixture(1, true);
    await frame.getByRole('heading', { name: 'Цифровая фоторамка' }).waitFor();
    await frame.getByRole('button', { name: 'Показать снимок' }).click();
    await frame.getByText('Картина — Мира', { exact: false }).waitFor();
    await frame.evaluate(() => window.dispatchEvent(new CustomEvent('lagoon-art-hidden', { detail: 'withdraw' })));
    assert.equal(await frame.locator('.room-photo').count(), 0);
    await frame.getByLabel('Фотография из Lagoon Drive').selectOption('8');
    await frame.getByRole('button', { name: 'Применить' }).click();
    await frame.waitForFunction(() => window.driveRoomActions.some(item => item.action === 'room_set_photo' && item.fields.id === 8));

    const tv = await openFixture(2, true);
    await tv.getByRole('button', { name: 'Музыкальные подборки' }).click();
    await tv.getByRole('heading', { name: 'Вечер' }).waitFor();
    assert.equal(await tv.evaluate(() => window.playback.includes('stopped')), true);
    await tv.getByRole('button', { name: 'Волны' }).click();
    assert.deepEqual(await tv.evaluate(() => window.playback.at(-1)), { site: 13, route: { view: 'watch', id: 33 } });
    await tv.getByRole('button', { name: 'Музыкальные подборки' }).click();
    await tv.getByRole('button', { name: 'Создать подборку' }).click();
    await tv.getByLabel('Название подборки').fill('Ночь');
    await tv.getByRole('button', { name: 'Подтвердить' }).click();
    const night = tv.locator('.room-collection').filter({ hasText: 'Ночь' });
    await night.getByRole('button', { name: 'Добавить ролик' }).click();
    await tv.getByLabel('Ссылка или номер ролика DeepTube').fill('deeptube.dl/watch/55');
    await tv.getByRole('button', { name: 'Подтвердить' }).click();
    await night.getByRole('button', { name: 'Новый трек' }).waitFor();
    await tv.evaluate(() => window.lagoonNetwork(false));
    await tv.getByText('Нет связи с LagoonNet.', { exact: true }).waitFor();

    const guest = await openFixture(2, false);
    await guest.getByRole('button', { name: 'Музыкальные подборки' }).click();
    await guest.getByRole('button', { name: 'Волны' }).waitFor();
    assert.equal(await guest.getByRole('button', { name: 'Создать подборку' }).count(), 0);
    assert.deepEqual(errors, []);
    console.log('PASS: Drive frame selection, photo attribution and recall, TV playback teardown, collections and guest permissions.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
