const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-drive-test.invalid';

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 900, height: 600 } });
    page.setDefaultTimeout(5000);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.route('**/*', async route => {
      const url = new URL(route.request().url());
      if (url.origin !== origin) return route.abort();
      if (url.pathname === '/cmd') {
        const [action, file] = url.search.slice(1).split('.');
        await route.fulfill({ body: '1' });
        if (action.startsWith('rename-')) {
          const title = Buffer.from(action.slice(7), 'base64url').toString('utf8');
          await page.evaluate(({ id, title }) => {
            const state = window.driveState;
            state.files = state.files.map(file => file.id === id ? { ...file, title } : file);
            window.camera.state(state);
          }, { id: Number(file), title });
        }
        if (action === 'delete') await page.evaluate(id => {
          const state = window.driveState;
          state.files = state.files.filter(file => file.id !== id);
          window.camera.state(state);
        }, Number(file));
        return;
      }
      if (url.pathname.startsWith('/web-')) return route.fulfill({ body: '1' });
      const file = path.join(resources, path.basename(url.pathname));
      return fs.existsSync(file) ? route.fulfill({ path: file }) :
        route.fulfill({ body: '', contentType: file.endsWith('.css') ? 'text/css' : 'text/javascript' });
    });
    await page.goto(origin + '/index.html');
    await page.evaluate(() => {
      window.fetch = () => Promise.reject(new Error('Fetch is unavailable in this WebView'));
      window.driveCalls = [];
      window.driveState = {
        computer: true, laptop: false, online: true, battery: 100, capacity: 134217728,
        used: 300, paired: false, source: [], files: [{ id: 8, video: false, size: 300 }],
        capture: 0, recording: false, uploading: false, streamLinked: false, streamMounted: false,
        streamReady: false, streamTitle: '',
      };
      let folder;
      let printed = false;
      const photo = { Id: 2, Parent: 0, Name: 'Риф', Kind: 'photo', Size: 100, Owned: true };
      const onlineActions = {
        settings: () => ({ state: { Widgets: 1, Startup: 0, Shutdown: 0, Frame: 0 } }),
        list: fields => ({
          used: 100, limit: 8388608, writable: true, projects: true, up: 0, next: 0,
          folder: fields.id ? folder?.Name : '',
          entries: fields.id ? [] : folder ? [photo, folder] : [photo],
        }),
        folder: fields => {
          folder = { Id: 3, Parent: 0, Name: fields.title, Kind: 'folder', Size: 0, Owned: true };
          return { id: folder.Id };
        },
        print_credits: () => ({ photo: 1, poster: 2 }),
        print: () => {
          if (!printed) {
            printed = true;
            return { ok: false, error: 'drive_print_pending' };
          }
          return { repeated: true };
        },
      };
      window.lagoonPlus = async (action, fields = {}) => {
        window.driveCalls.push({ action, fields });
        return { ok: true, ...onlineActions[action.slice(6)]?.(fields) };
      };
      window.camera.state(window.driveState);
      window.lagoonNetwork(true);
      window.lagoonSites.reply(0, { drive_desktop: { Widgets: 1, Startup: 0, Shutdown: 0, Frame: 0 } });
    });

    await page.locator('#shortcuts [data-open=drive]').click();
    const manager = page.locator('[data-app=drive]');
    await manager.getByText('Риф', { exact: true }).waitFor();
    await manager.getByRole('button', { name: 'Новая папка' }).click();
    const dialog = page.locator('dialog.drive-form[open]');
    await dialog.getByLabel('Название').fill('Архив');
    await dialog.getByRole('button', { name: 'Сохранить', exact: true }).click();
    await manager.getByRole('button', { name: 'Архив', exact: true }).click();
    await manager.getByText('Здесь пока пусто.').waitFor();
    await manager.getByRole('button', { name: 'Вверх' }).click();
    await manager.getByRole('button', { name: 'Риф', exact: true }).waitFor();

    const photo = manager.locator('.drive-row').filter({ hasText: 'Риф' });
    await photo.locator('summary').click();
    await photo.getByRole('button', { name: 'Печать', exact: true }).click();
    const format = dialog.getByLabel('Формат');
    const poster = await format.locator('option[value=poster]').textContent();
    await format.click();
    await page.locator('.lagoon-choice-menu [role=option]').getByText(poster, { exact: true }).click();
    assert.equal(await format.inputValue(), 'poster');
    await dialog.getByRole('button', { name: 'Печать', exact: true }).click();
    await dialog.getByText(/Подтверждение выдачи ещё сохраняется/).waitFor();
    await dialog.getByRole('button', { name: 'Печать', exact: true }).click();
    await manager.getByText('Этот заказ уже выдан.', { exact: true }).waitFor();
    const printCalls = await page.evaluate(() => window.driveCalls.filter(call => call.action === 'drive_print'));
    assert.equal(printCalls.length, 2);
    assert.equal(printCalls[0].fields.id, 2);
    assert.equal(printCalls[0].fields.kind, 'poster');
    assert.match(printCalls[0].fields.nonce, /^[0-9a-f]{32}$/);
    assert.equal(printCalls[1].fields.nonce, printCalls[0].fields.nonce);

    await manager.getByRole('button', { name: 'На устройстве', exact: true }).click();
    const local = manager.locator('.drive-row').filter({ hasText: 'IMG_0008' });
    await local.getByRole('button', { name: 'Переименовать' }).click();
    await dialog.getByLabel('Название').fill('Локальный исходник');
    await dialog.getByRole('button', { name: 'Сохранить', exact: true }).click();
    await manager.getByRole('button', { name: 'Локальный исходник', exact: true }).waitFor();
    await manager.getByRole('button', { name: 'Мои файлы', exact: true }).click();

    await page.evaluate(async () => {
      const source = document.createElement('canvas');
      source.width = 640;
      source.height = 360;
      const paint = source.getContext('2d');
      paint.fillStyle = '#224466';
      paint.fillRect(0, 0, source.width, source.height);
      const image = new Image();
      image.src = URL.createObjectURL(await new Promise(resolve => source.toBlob(resolve)));
      await image.decode();
      window.fixtureEditorHost = {
        label: () => 'Риф', close() {}, save: async (_, blob) => {
          const exported = await createImageBitmap(blob);
          window.fixtureExport = [blob.type, exported.width, exported.height];
          exported.close();
        },
      };
      window.lagoonDrive.saveProject = async (_, id, project) => {
        window.fixtureProject = project;
        return id || 100;
      };
      window.cameraEditor.open(window.driveState.files[0], image, 'Автор',
        window.fixtureEditorHost, window.driveState);
      URL.revokeObjectURL(image.src);
    });
    const canvas = page.locator('#edit-canvas');
    assert.equal(await canvas.getAttribute('width'), '640');
    assert.equal(await canvas.getAttribute('height'), '360');
    await page.locator('#edit-rotate').click();
    assert.equal(await canvas.getAttribute('width'), '360');
    assert.equal(await canvas.getAttribute('height'), '640');
    await page.locator('#edit-rotate-left').click();
    await page.locator('#edit-crop').click();
    const panel = page.locator('#edit-inspector');
    await panel.getByLabel('Слева').fill('10');
    await panel.getByLabel('Сверху').fill('20');
    await panel.getByLabel('Ширина').fill('300');
    await panel.getByLabel('Высота').fill('200');
    await panel.getByRole('button', { name: 'Применить' }).click();
    assert.equal(await canvas.getAttribute('width'), '300');
    assert.equal(await canvas.getAttribute('height'), '200');
    await page.locator('#edit-resize').click();
    await dialog.getByLabel('Ширина').fill('240');
    await dialog.getByLabel('Высота').fill('180');
    await dialog.getByRole('button', { name: 'Применить' }).click();

    const colorBefore = await canvas.evaluate(node => [...node.getContext('2d').getImageData(80, 80, 1, 1).data]);
    await page.locator('#edit-correct').click();
    await dialog.getByLabel('Яркость').fill('145');
    await dialog.getByRole('button', { name: 'Применить' }).click();
    const colorAfter = await canvas.evaluate(node => [...node.getContext('2d').getImageData(80, 80, 1, 1).data]);
    assert.ok(colorAfter[2] > colorBefore[2]);

    await page.locator('#edit-add-text').click();
    await page.locator('#edit-caption').fill('Текст');
    await panel.getByRole('button', { name: 'Применить' }).click();
    await page.locator('#edit-layers').getByRole('button', { name: 'Текст', exact: true }).waitFor();
    await page.locator('#edit-credits').getByText('Автор').waitFor();
    await page.locator('#edit-project').click();
    await dialog.getByRole('button', { name: 'Применить' }).click();
    await page.locator('#edit-status').getByText('Слои сохранены в Lagoon Drive').waitFor();
    const layers = await page.evaluate(() => window.fixtureProject.layers.map(layer => layer.name));
    assert.deepEqual(layers, ['Риф', 'Текст']);
    await page.locator('#edit-close').click();

    await page.evaluate(() => window.cameraEditor.openProject(window.fixtureProject, { Name: 'Риф', Id: 100, Owned: true },
      [{ key: 'original', Title: 'Картина', Author: 'Автор' }], window.fixtureEditorHost, window.driveState));
    assert.equal(await canvas.getAttribute('width'), '240');
    assert.equal(await canvas.getAttribute('height'), '180');
    assert.equal(await page.locator('#edit-layers button[aria-pressed=true]').textContent(), 'Текст');
    await page.locator('#edit-credits').getByText('Картина — Автор').waitFor();
    await page.locator('#edit-save').click();
    await page.waitForFunction(() => window.fixtureExport?.length === 3);
    assert.deepEqual(await page.evaluate(() => window.fixtureExport), ['image/png', 240, 180]);

    await manager.getByRole('button', { name: 'На устройстве', exact: true }).click();
    await manager.locator('.drive-row').getByRole('button', { name: 'Удалить', exact: true }).click();
    await dialog.getByRole('button', { name: 'Подтвердить' }).click();
    await manager.getByText('На устройстве пока нет файлов.').waitFor();
    await manager.getByRole('button', { name: 'Мои файлы', exact: true }).click();
    await page.evaluate(() => window.lagoonNetwork(false));
    await manager.getByText('Нет связи с LagoonNet.', { exact: true }).waitFor();
    assert.deepEqual(errors, []);
    console.log('PASS: Cloud folders, local rename and deletion, print retry, photo transforms and color, text, project restore, credits, and PNG export.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
