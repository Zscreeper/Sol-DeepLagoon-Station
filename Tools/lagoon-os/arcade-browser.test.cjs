// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const resources = path.resolve(__dirname, '../../Resources/Camera');
const screenshots = path.resolve(__dirname, '../../.local/codex/arcade');
const origin = 'https://lagoon-test.invalid';
const at = 1797796800;
const character = 'Марина Волкова';
const device = { computer: true, laptop: true, online: true, battery: 78,
  capacity: 134217728, used: 0, paired: false, source: [], files: [], capture: 0,
  recording: false, uploading: false };
const action = (page, name) => page.locator('[data-arcade-action="' + name + '"]');
const frame = {
  round: 42, status: 'running', reason: '', points: 3420, level: 4,
  field: [[4, 5, 6], [3, 6, 6], [4, 6, 6], [5, 6, 6], [4, 16, 13],
    [3, 17, 13], [4, 17, 13], [5, 17, 13], [1, 19, 3], [2, 19, 5],
    [3, 19, 5], [4, 19, 5], [5, 19, 2], [6, 19, 3], [7, 18, 3], [7, 19, 3]],
  next: [[0, 0, 5], [1, 0, 5], [2, 0, 5], [3, 0, 5]], held: [],
};
const leader = { id: 21, rank: 1, alias: 'Гравитация', character: 'Павел Янтарь', score: 9000, created: at };
const mine = { id: 22, rank: null, alias: 'Сигнал', character, score: 3420, created: at, hidden: true };

async function open(page) {
  const bar = page.locator('.lb-address input');
  await bar.fill('tetris.dl');
  await bar.press('Enter');
}

async function setup(browser, width, height, admin = false) {
  const page = await browser.newPage({ viewport: { width, height } });
  page.setDefaultTimeout(7500);
  const errors = [];
  const input = [];
  const requests = [];
  let current = null;
  let own = null;
  let hidden = false;
  let reported = false;
  let banned = false;
  page.on('pageerror', error => errors.push(error.message));

  function response(fields) {
    switch (fields.action) {
      case 'state': return { ok: true, frame: current };
      case 'start': current = { ...frame }; return { ok: true, frame: current };
      case 'submit':
        assert.equal(fields.id, 42);
        if (fields.text === 'Гравитация') return { ok: false, error: 'alias_taken' };
        own = { ...mine, rank: 2, hidden: false, alias: fields.text };
        current = { ...current, published: true };
        return { ok: true, submitted: true, mine: own };
      case 'board': return { ok: true, rows: [leader, ...(own && !own.hidden ? [own] : [])], mine: own, banned };
      case 'report': reported = true; return { ok: true };
      case 'rename': own = { ...mine, hidden: false, rank: 2, alias: fields.text }; return { ok: true, mine: own };
      case 'scores': return { ok: true, rows: [{ ...leader, active: true, hidden, owner_name: 'Pavel', owner_uid: 'player-1' }], next: 0 };
      case 'reports': return { ok: true, rows: [{ id: 66, score_id: 21, alias: leader.alias, character: leader.character,
        score: leader.score, created: at, reason: 'Проверить псевдоним', actor_name: 'Жалобщик', resolved: reported ? at : 0 }], next: 0 };
      case 'bans': return { ok: true, rows: banned ? [{ id: 78, score_id: 21, owner_name: 'Pavel',
        reason: 'Модерация', created: at, expires: at + 1800, lifted: 0 }] : [], next: 0 };
      case 'journal': return { ok: true, rows: [{ id: 88, at, actor: 'Admin', action: 'ban', item_id: 78, details: 'Модерация' }], next: 0 };
      case 'hide': hidden = true; return { ok: true, id: fields.id };
      case 'restore': hidden = false; return { ok: true, id: fields.id };
      case 'resolve': reported = true; return { ok: true, id: fields.id };
      case 'ban': banned = true; return { ok: true, id: 78 };
      case 'unban': banned = false; return { ok: true, id: 78 };
      default: throw new Error('Unexpected request: ' + fields.action);
    }
  }

  async function push(next) {
    current = next;
    await page.evaluate(value => window.lagoonSites.arcadeFrame(value), current);
  }

  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    if (/^\/(?:admin-)?cmd$/.test(url.pathname)) {
      const match = /^\?web-arcade\.(\d+)\.([a-z]+)$/.exec(url.search);
      await route.fulfill({ body: '1' });
      if (match) {
        const round = Number(match[1]);
        const command = match[2];
        input.push([round, command]);
        if (command === 'pause' && current?.status === 'running') await push({ ...current, status: 'paused', reason: 'manual' });
        if (command === 'resume' && current?.status === 'paused') await push({ ...current, status: 'running', reason: '' });
        if (command === 'close') current = null;
      }
      return;
    }
    if (/^\/(?:admin-)?web-site\./.test(url.pathname)) {
      const fields = JSON.parse(Buffer.from(url.pathname.split('.').slice(1).join('.'), 'base64url').toString('utf8'));
      assert.equal(fields.site, 18);
      requests.push(fields);
      await route.fulfill({ status: 204 });
      await page.evaluate(args => window.lagoonSites.reply(...args), [fields.request, response(fields)]);
      return;
    }
    if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname)) {
      await route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
      return;
    }
    await route.abort();
  });

  await page.goto(origin + '/index.html');
  if (admin) await page.evaluate(() => window.lagoonBrowser.admin('ru'));
  else {
    await page.evaluate(state => {
      document.documentElement.lang = 'ru';
      window.camera.state(state);
      window.lagoonNetwork(true);
    }, device);
    await page.locator('#shortcuts [data-open=browser]').click();
  }
  await open(page);
  return { page, requests, errors, input, push, own: row => { own = row; } };
}

async function shot(page, name) {
  await page.screenshot({ path: path.join(screenshots, 'arcade-' + name + '.png') });
}

async function checkStage(page, control) {
  const stage = await page.locator('.la-scene').evaluate((scene, name) => {
    const page = scene.closest('.lb-page');
    const viewport = page.getBoundingClientRect();
    const field = scene.querySelector('.la-field').getBoundingClientRect();
    const button = scene.querySelector('[data-arcade-action="' + name + '"]').getBoundingClientRect();
    const bounds = scene.getBoundingClientRect();
    return {
      overflowX: page.scrollWidth - page.clientWidth,
      overflowY: page.scrollHeight - page.clientHeight,
      visible: field.top >= viewport.top && field.bottom <= viewport.bottom &&
        button.top >= viewport.top && button.bottom <= viewport.bottom,
      width: field.width,
      centerGap: Math.abs((field.left + field.right) / 2 - (bounds.left + bounds.right) / 2),
      layout: Object.fromEntries(['.la-header', '.la-stats', '.la-legend', '.la-right', '.la-scene', '.la-main', '.la'].map(selector =>
        [selector, Math.round(page.querySelector(selector).getBoundingClientRect().height)])),
    };
  }, control);
  assert.equal(stage.overflowX, 0, JSON.stringify(stage));
  assert(stage.overflowY <= 1, JSON.stringify(stage));
  assert(stage.visible, JSON.stringify(stage));
  assert(stage.width >= 95, JSON.stringify(stage));
  assert(stage.centerGap < 3, JSON.stringify(stage));
}

async function expectInputs(session, expected) {
  const deadline = Date.now() + 3000;
  while (session.input.length < expected.length && Date.now() < deadline) await delay(15);
  assert.deepEqual(session.input.map(([, kind]) => kind), expected);
}

(async () => {
  await fs.mkdir(screenshots, { recursive: true });
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const game = await setup(browser, 940, 650);
    const page = game.page;
    await page.getByText('Начать игру', { exact: true }).waitFor();
    await checkStage(page, 'start');
    await shot(page, 'start');
    await action(page, 'start').click();
    await page.waitForFunction(() => document.activeElement?.classList.contains('la-field'));
    await page.waitForFunction(() => document.querySelector('.la-field')?.dataset.frame?.length > 0);
    await checkStage(page, 'pause');
    await shot(page, 'wide');
    await page.keyboard.down('ArrowLeft');
    await page.keyboard.down('a');
    await page.keyboard.up('ArrowLeft');
    await page.keyboard.up('a');
    await page.keyboard.press('ArrowUp');
    await page.keyboard.down('s');
    await page.evaluate(() => window.lagoonSites.arcadeBlur());
    await page.keyboard.up('s');
    await action(page, 'resume').waitFor();
    await expectInputs(game, ['left', 'leftup', 'rotate', 'down', 'downup', 'pause']);
    await action(page, 'resume').click();
    await page.waitForFunction(() => document.activeElement?.classList.contains('la-field'));
    await page.keyboard.press('Space');
    await action(page, 'pause').click();
    await action(page, 'resume').waitFor();
    await expectInputs(game, ['left', 'leftup', 'rotate', 'down', 'downup', 'pause', 'resume', 'drop', 'pause']);

    await action(page, 'resume').click();
    await page.waitForFunction(() => document.activeElement?.classList.contains('la-field'));
    await page.keyboard.down('d');
    await page.locator('.lb-add-tab').click();
    await page.keyboard.up('d');
    const switched = ['left', 'leftup', 'rotate', 'down', 'downup', 'pause', 'resume', 'drop', 'pause',
      'resume', 'right', 'rightup', 'pause'];
    await expectInputs(game, switched);
    await page.locator('.lb-tab-select[aria-label="Tetris"]').click();
    await action(page, 'resume').waitFor();
    await page.keyboard.press('Space');
    await expectInputs(game, switched);
    await action(page, 'resume').click();
    await page.waitForFunction(() => document.activeElement?.classList.contains('la-field'));
    await page.keyboard.press('KeyW');
    await expectInputs(game, [...switched, 'resume', 'rotate']);

    await game.push({ ...frame, status: 'paused', reason: 'offline' });
    await page.evaluate(() => window.lagoonNetwork(false));
    await page.getByRole('heading', { name: 'Нет сети' }).waitFor();
    await page.evaluate(() => window.lagoonNetwork(true));
    await page.getByText('Связь восстановлена. Продолжите игру.').waitFor();
    await game.push({ ...frame, status: 'finished' });
    const alias = page.getByLabel('Псевдоним', { exact: true });
    await checkStage(page, 'publish');
    await shot(page, 'finished');
    const before = game.input.length;
    await alias.focus();
    await page.keyboard.type('wasd xy');
    assert.equal(await alias.inputValue(), 'wasd xy');
    assert.equal(game.input.length, before);
    await page.evaluate(() => window.lagoonNetwork(false));
    await page.getByRole('heading', { name: 'Нет сети' }).waitFor();
    await page.evaluate(() => window.lagoonNetwork(true));
    await alias.waitFor();
    assert.equal(await alias.inputValue(), 'wasd xy');
    await alias.fill('Гравитация');
    await action(page, 'publish').click();
    await page.getByText('Этот псевдоним уже занят.').waitFor();
    await alias.fill('Спектр');
    await action(page, 'publish').click();
    await page.getByText('Рекорд опубликован.').waitFor();
    await page.locator('.lb-tab-select[aria-label="Lagoon Search"]').click();
    await page.locator('.lb-tab-select[aria-label="Tetris"]').click();
    await page.getByRole('heading', { name: /Партия завершена · 3\s420/ }).waitFor();
    assert.equal(await action(page, 'publish').count(), 0);
    game.own(mine);
    await action(page, 'board').click();
    await page.getByText('Ваш результат').waitFor();
    await action(page, 'rename').click();
    await page.getByRole('dialog').getByLabel('Псевдоним').fill('Спектр');
    await action(page, 'confirm').click();
    await page.getByText('Спектр', { exact: true }).last().waitFor();
    await action(page, 'report').first().click();
    await page.getByRole('dialog').getByLabel('Причина').fill('Проверить запись');
    await action(page, 'confirm').click();
    await page.getByText('Жалоба отправлена.').waitFor();
    await shot(page, 'ranking');

    // A second visit selects the existing game tab. Closing it disposes the
    // session; returning via the address bar must not restore its last score.
    await page.locator('.lb-tab-select[aria-label="Lagoon Search"]').click();
    await open(page);
    await action(page, 'start').waitFor();
    assert.equal(await page.locator('.lb-tab-select[aria-label="Tetris"]').count(), 1);
    await page.locator('[data-active=true] .lb-tab-close').click();
    for (let i = 0; i < 80 && game.input.at(-1)?.[1] !== 'close'; i++) await delay(20);
    assert.deepEqual(game.input.at(-1), [0, 'close']);
    await open(page);
    await page.getByText('Начать игру', { exact: true }).waitFor();

    const narrow = await setup(browser, 490, 455);
    await action(narrow.page, 'start').waitFor();
    await shot(narrow.page, 'start-narrow');
    await action(narrow.page, 'sound').click();
    assert.equal(await action(narrow.page, 'sound').getAttribute('aria-pressed'), 'true');
    await checkStage(narrow.page, 'start');
    await action(narrow.page, 'start').click();
    await narrow.page.waitForFunction(() => document.querySelector('.la-field')?.dataset.frame?.length > 0);
    await checkStage(narrow.page, 'pause');
    await shot(narrow.page, 'narrow');
    await narrow.page.locator('.la-field').evaluate(field => {
      for (const [key, code] of [['ArrowLeft', 'Numpad4'], ['ц', ''], [' ', '']]) {
        for (const name of ['keydown', 'keyup']) {
          field.dispatchEvent(new KeyboardEvent(name, { key, code, bubbles: true, cancelable: true }));
        }
      }
    });
    await expectInputs(narrow, ['left', 'leftup', 'rotate', 'drop']);
    await action(narrow.page, 'sound').click();
    assert.equal(await action(narrow.page, 'sound').getAttribute('aria-pressed'), 'false');
    await narrow.push({ ...frame, status: 'finished' });
    await checkStage(narrow.page, 'publish');
    await shot(narrow.page, 'finished-narrow');

    const mod = await setup(browser, 640, 500, true);
    await mod.page.getByText('Гравитация', { exact: true }).waitFor();
    await action(mod.page, 'hide').click();
    await mod.page.getByRole('dialog').getByLabel('Причина').fill('Проверка');
    await action(mod.page, 'confirm').click();
    await action(mod.page, 'restore').waitFor();
    await action(mod.page, 'ban').click();
    await mod.page.getByRole('dialog').getByLabel('Причина').fill('Модерация');
    await mod.page.getByRole('dialog').getByLabel('Срок в минутах').fill('30');
    await action(mod.page, 'confirm').click();
    await mod.page.getByText('Действие выполнено.', { exact: true }).waitFor();
    assert(mod.requests.some(request => request.action === 'ban' && request.id === 21 && request.minutes === 30));
    await action(mod.page, 'reports').click();
    await action(mod.page, 'resolve').click();
    await mod.page.getByRole('dialog').getByLabel('Причина').fill('Жалоба рассмотрена');
    await action(mod.page, 'confirm').click();
    await mod.page.getByText('Закрыта', { exact: true }).waitFor();
    await action(mod.page, 'bans').click();
    await action(mod.page, 'unban').click();
    await mod.page.getByRole('dialog').getByLabel('Причина').fill('Ограничение снято');
    await action(mod.page, 'confirm').click();
    await mod.page.getByText('Записей нет.', { exact: true }).waitFor();
    await action(mod.page, 'journal').click();
    await mod.page.getByText('Запретить публикацию', { exact: true }).waitFor();
    await shot(mod.page, 'moderation');
    await action(mod.page, 'board').click();
    await mod.page.getByText('Топ-100', { exact: true }).waitFor();
    assert.equal(await mod.page.getByText('Ваш результат').count(), 0);
    for (const session of [game, narrow, mod]) assert.deepEqual(session.errors, []);
    console.log('Lagoon OS arcade browser tests passed.');
  } finally {
    await browser.close();
  }
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
