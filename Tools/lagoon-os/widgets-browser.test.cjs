const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const origin = 'https://lagoon-widget-test.invalid';
const resources = path.resolve(__dirname, '../../Resources/Camera');

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 900, height: 600 } });
    page.setDefaultTimeout(5000);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.route('**/*', route => {
      const url = new URL(route.request().url());
      if (url.origin !== origin) return route.abort();
      if (url.pathname === '/cmd' || url.pathname.startsWith('/web-')) return route.fulfill({ body: '1' });
      const file = path.join(resources, path.basename(url.pathname));
      return fs.existsSync(file) ? route.fulfill({ path: file }) :
        route.fulfill({ body: '', contentType: file.endsWith('.css') ? 'text/css' : 'text/javascript' });
    });
    await page.goto(origin + '/index.html');
    await page.evaluate(() => {
      window.widgetActions = [];
      window.widgetPostVisible = true;
      window.widgetState = {
        Startup: 0, Shutdown: 0, Limit: 2, Version: 4,
        Layout: [
          { Id: 2, Kind: 'clock', Source: 0 },
          { Id: 3, Kind: 'clock', Source: 0 },
          { Id: 4, Kind: 'gallery', Source: 0 },
        ],
      };
      window.lagoonPlus = async (action, fields = {}) => {
        window.widgetActions.push({ action, fields });
        if (action === 'drive_settings_save') {
          window.widgetState = { ...window.widgetState, Version: fields.version + 1, Layout: JSON.parse(fields.text) };
          return { ok: true, state: window.widgetState };
        }
        if (action === 'drive_widgets') return {
          ok: true, date: Date.UTC(2026, 11, 22),
          twinker: window.widgetPostVisible ? [{ id: 8, login: 'news', title: 'Публичный пост' }] : [], notes: [],
          ships: fields.offset & 64 ? [{ name: 'Астерия', status: 'parked' }] : undefined,
          weather: fields.offset & 128 ? { plasma: true } : undefined,
          events: fields.offset & 16 ? [{ id: 12, title: 'Объявление клуба', published: 1797897600 }] : undefined,
        };
        if (action === 'drive_list') return {
          ok: true, limit: 8388608, used: 120, writable: true, entries: [],
          note_limit: 5, notes: 6, can_add_note: false,
        };
        return { ok: true, state: window.widgetState };
      };
      window.lagoonPlus.receive = () => false;
      window.camera.state({
        computer: true, laptop: false, online: true, battery: 100, capacity: 134217728,
        used: 0, paired: false, source: [], files: [],
        capture: 0, recording: false, uploading: false, streamLinked: false, streamTitle: '',
      });
      window.lagoonNetwork(true);
      window.lagoonSites.reply(0, { drive_desktop: window.widgetState });
      window.lagoonDesktop.clock(123);
    });

    assert.equal(await page.locator('.os-widgets h3').getByText('Станционные часы').count(), 2);
    assert.equal(await page.locator('.os-widgets').getByText('00:02:03').count(), 2);
    await page.locator('#shortcuts [data-open=widgets]').click();
    const settings = page.locator('[data-app=widgets]');
    await settings.getByText('Виджеты · 3/2').waitFor();
    assert.equal(await settings.getByRole('button', { name: 'Добавить виджет' }).isDisabled(), true);
    const widgetType = settings.locator('.os-widget-list select').nth(2);
    const twinker = await widgetType.locator('option[value=twinker]').textContent();
    await widgetType.click();
    await page.locator('.lagoon-choice-menu [role=option]').getByText(twinker, { exact: true }).click();
    assert.equal(await widgetType.inputValue(), 'twinker');
    await settings.getByRole('button', { name: 'Применить' }).click();
    await page.locator('.os-widgets').getByRole('button', { name: /Публичный пост/ }).waitFor();
    await page.evaluate(() => {
      window.widgetPostVisible = false;
      window.lagoonSites.reply(0, { site: 12, content: true });
    });
    await page.locator('.os-widgets').getByText('Нет публичных публикаций').waitFor();
    assert.equal(await page.locator('.os-widgets').getByRole('button', { name: /Публичный пост/ }).count(), 0);
    const saved = await page.evaluate(() => window.widgetActions.find(item => item.action === 'drive_settings_save'));
    assert.equal(saved.fields.version, 4);
    assert.deepEqual(JSON.parse(saved.fields.text).map(widget => widget.Id), [2, 3, 4]);

    await settings.locator('.os-widget-list').getByRole('button', { name: 'Убрать' }).first().click();
    await settings.locator('.os-widget-list').getByRole('button', { name: 'Убрать' }).first().click();
    await settings.getByRole('button', { name: 'Добавить виджет' }).click();
    assert.equal(await settings.getByRole('button', { name: 'Добавить виджет' }).isDisabled(), true);

    await page.locator('#shortcuts [data-open=drive]').click();
    const drive = page.locator('[data-app=drive]');
    await drive.getByText(/Облачные заметки 6\/5/).waitFor();
    assert.equal(await drive.getByRole('button', { name: 'Новая облачная заметка' }).isDisabled(), true);
    assert.equal(await drive.getByRole('button', { name: 'Новый документ' }).isEnabled(), true);
    await page.evaluate(() => {
      window.widgetState = { ...window.widgetState, Version: window.widgetState.Version + 1,
        Layout: [{ Id: 2, Kind: 'ship' }, { Id: 3, Kind: 'weather' }, { Id: 4, Kind: 'calendar' }] };
      window.lagoonSites.reply(0, { drive_desktop: window.widgetState });
    });
    const panels = page.locator('.os-widgets');
    await panels.getByText('Астерия · На парковке').waitFor({ state: 'attached' });
    await panels.getByText('Плазменные возмущения').waitFor({ state: 'attached' });
    await panels.getByRole('button', { name: /Объявление клуба/ }).waitFor({ state: 'attached' });
    assert((await page.evaluate(() => window.widgetActions.some(item => item.action === 'drive_widgets' && item.fields.offset === 208))));
    assert.deepEqual(errors, []);
    console.log('PASS: widget limits, public feed, account-scoped ship payload, local conditions and published announcements.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
