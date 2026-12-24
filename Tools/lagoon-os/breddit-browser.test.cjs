// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const photo = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=', 'base64');
const names = { b: ['Разное', 'General'], news: ['Новости', 'News'], trade: ['Торговля', 'Trade'],
  tech: ['Техника', 'Technology'], art: ['Творчество', 'Art'], sos: ['Помощь', 'Help'], second_hand: ['Барахолка', 'Second hand'] };
const boards = Object.entries(names).map(([id, [name, name_en]]) => ({ id, name, name_en,
  ...(id === 'trade' ? { theme: 'ocean', accent: 'lagoon', banner: 'Портовый обмен', banner_en: 'Harbor exchange' } : {}) }));
const title = 'Relay parts for trade';
const base = { board: 'trade', created: 1797796800, login: '', anon_id: 'a0b924', deleted: false,
  spoiler: false, quotes: [], backlinks: [], photos: 0 };
const initial = { ...base, id: 100, thread_id: 100, title, text: 'Can trade four insulated connectors.', photos: 1, spoiler: true };
const card = { ...initial, cover: true, bumped: 1797796900, pinned: true, replies: 2, archived: false, closed: false };
const older = { ...base, id: 101, thread_id: 100, text: 'Early answer', anon_id: '0feebf' };
const second = { ...base, id: 102, thread_id: 100, text: '> Reply with connector specs\n>>101\n<script>unsafe</script>',
  quotes: [101], anon_id: '0feebf' };
const deviceState = { computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
  used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false };
const action = (page, name) => page.locator('[data-site-action="br-' + name + '"]');

async function go(page, address) {
  const field = page.locator('.lb-address input');
  await field.fill(address);
  await field.press('Enter');
}

async function fixture(browser, options, lang = 'en', login = '') {
  const page = await browser.newPage(options);
  const transfers = new Set();
  const requests = [];
  const errors = [];
  const replies = new Map([[100, [older, second]]]);
  const roots = new Map([[100, { ...initial }]]);
  const cards = new Map([[100, { ...card }]]);
  let lastId = 210;
  let nextImage = 0;
  let hideOlder = true;
  page.setDefaultTimeout(7500);
  page.on('pageerror', error => errors.push(error.message));

  function response(fields) {
    const { action, id, after, before, reply_id, text } = fields;
    const state = { ok: true, secure: true, login, account_id: login ? 4 : 0, boards };
    if (action === 'page') return state;
    if (action === 'board') {
      const board = fields.board;
      return { ...state, board, rows: fields.kind === 'archive' ?
        [{ ...card, id: 190, thread_id: 190, title: 'Archived antenna request', archived: true, closed: false, cover: false }]
        : [...cards.values()].filter(item => item.board === fields.board) };
    }
    if (action === 'thread') {
      const archived = id === 190;
      const root = archived ? { ...initial, id, thread_id: id, title: 'Archived antenna request', photos: 0 } : roots.get(id);
      const thread = archived ? { ...card, id, thread_id: id, title: root.title, archived: true } : cards.get(id);
      if (!root || reply_id === 777) return { ok: false, error: 'not_found' };
      const all = replies.get(id) || [];
      let visible = all;
      if (reply_id === 101 && !after && !before) visible = [older];
      else if (after) visible = all.filter(post => post.id > after);
      else if (before) visible = all.filter(post => post.id < before);
      else if (hideOlder && id === 100) visible = all.filter(post => post.id !== 101);
      if (after) return { ok: true, rows: visible, prev: 0,
        backlink_updates: after === 102 && visible.length ? [{ id: 100, backlinks: [visible[0].id] }] : [] };
      return { ...state, root, thread, rows: visible, next: hideOlder && id === 100 && !before && !reply_id && !after ? 102 : 0,
        prev: reply_id === 101 && !before ? 101 : 0 };
    }
    if (action === 'gallery') return { ...state, rows: [{ id: 40, camera: false }, { id: 41, camera: true }] };
    if (action === 'search') return fields.query === 'archive relay' && !before ?
      { ...state, rows: [], next: 190 } : { ...state, rows: [{ ...second, title }], next: 0 };
    if (action === 'report') {
      assert.deepEqual([fields.id, text], [102, 'Incorrect specifications']);
      return state;
    }
    if (action === 'create') {
      const id = ++lastId;
      const row = { ...base, id, thread_id: id, board: fields.board, title: fields.title, text, own: true,
        login: fields.signed ? login : '', photos: fields.photos.length, spoiler: fields.spoiler };
      roots.set(id, row);
      cards.set(id, { ...row, cover: !!row.photos, replies: 0 });
      replies.set(id, []);
      return { ...state, id };
    }
    if (action === 'reply') {
      lastId = Math.max(lastId, ...replies.get(id).map(row => row.id));
      const post = { ...base, id: ++lastId, thread_id: id, board: cards.get(id).board, text, own: true,
        login: fields.signed ? login : '', photos: fields.photos.length, spoiler: fields.spoiler };
      replies.get(id).push(post);
      return { ...state, id: post.id };
    }
    if (action === 'delete') {
      const root = roots.get(id);
      root.deleted = true;
      cards.get(id).deleted = true;
      return state;
    }
    throw new Error('Unexpected request ' + action);
  }

  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    if (url.pathname === '/cmd') return route.fulfill({ body: '1' });
    if (url.pathname.startsWith('/web-site.')) {
      const fields = JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url').toString('utf8'));
      assert.equal(fields.site, 14);
      requests.push(fields);
      await route.fulfill({ status: 204 });
      if (fields.action === 'image') {
        const transfer = ++nextImage;
        transfers.add(transfer);
        await page.evaluate(args => window.lagoonSites.image(...args), [fields.request, transfer]);
      } else {
        const result = response(fields);
        await page.evaluate(args => window.lagoonSites.reply(...args), [fields.request, result]);
      }
      return;
    }
    if (url.pathname === '/site-image') {
      assert(transfers.delete(Number(url.searchParams.get('id'))));
      return route.fulfill({ contentType: 'image/png', body: photo });
    }
    if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname))
      return route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
    return route.abort();
  });
  await page.goto(origin + '/index.html');
  await page.evaluate(({ state, lang }) => {
    document.documentElement.lang = lang;
    window.camera.state(state);
    window.lagoonNetwork(true);
  }, { state: deviceState, lang });
  await page.locator('#shortcuts [data-open=browser]').click();
  return { page, requests, errors, replies, hideOlder: value => { hideOlder = value; } };
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const guest = await fixture(browser, { viewport: { width: 900, height: 640 }, colorScheme: 'light' });
    const page = guest.page;
    await go(page, 'breddit.dl');
    await action(page, 'open-board').first().waitFor();
    assert.equal(await action(page, 'open-board').count(), 7);
    await page.getByRole('button', { name: '/second_hand/ Second hand' }).click();
    await page.getByRole('heading', { name: '/second_hand/ · Second hand' }).waitFor();
    assert(guest.requests.some(request => request.action === 'board' && request.board === 'second_hand'));
    await page.locator('[data-action=back]').click();
    await page.getByText('You are signed out', { exact: true }).waitFor();
    await page.getByRole('button', { name: '/trade/ Trade' }).click();
    await action(page, 'open-thread').click();
    await page.getByText(title, { exact: true }).waitFor();
    await page.getByText('> Reply with connector specs', { exact: true }).waitFor();
    await page.locator('.br-shell[data-board-theme=ocean][data-board-accent=lagoon]').waitFor();
    await page.locator('.br-board-banner').getByText('Harbor exchange', { exact: true }).waitFor();
    assert.equal(await page.locator('.br-quote').count(), 1);
    assert.equal(await page.locator('.br-message script').count(), 0);
    assert.equal(guest.requests.filter(request => request.action === 'image').length, 0, 'Spoiler must not fetch before reveal');
    await page.getByRole('button', { name: 'Reveal photo 1' }).click();
    await page.waitForFunction(() => document.querySelector('.br-root-post img')?.src.startsWith('blob:'));
    await page.getByRole('button', { name: 'Open photo 1' }).click();
    await page.getByRole('dialog', { name: 'Photo', exact: true }).waitFor();
    await action(page, 'close').click();

    await action(page, 'jump').click();
    await page.locator('.br-focused[data-br-post="101"]').waitFor();
    assert(guest.requests.some(request => request.reply_id === 101));
    await action(page, 'new-replies').click();
    await page.locator('.br-focused[data-br-post="102"]').waitFor();
    const beforeCount = guest.requests.length;
    const textbox = page.getByLabel('Message', { exact: true });
    await textbox.fill('Local text in progress');
    const beforeScroll = await page.locator('.lb-page').evaluate(element => element.scrollTop);
    guest.replies.get(100).push({ ...base, id: 103, thread_id: 100, text: 'A new answer', quotes: [100] });
    await page.evaluate(() => window.lagoonSites.reply(0, { site: 14, thread: 100, content: true }));
    await page.getByText('A new answer', { exact: true }).waitFor();
    assert(guest.requests.slice(beforeCount).some(request => request.action === 'thread' && request.after === 102));
    assert.equal(await textbox.inputValue(), 'Local text in progress');
    assert.equal(await page.locator('.lb-page').evaluate(element => element.scrollTop), beforeScroll);
    assert.equal(await page.locator('.br-root-post').getByRole('button', { name: '>>103' }).count(), 1);

    const nested = page.locator('[data-br-post="102"]');
    await nested.getByRole('button', { name: 'Report', exact: true }).click();
    await page.getByLabel('Reason for reporting').fill('Incorrect specifications');
    await action(page, 'send-report').click();
    await page.getByText('Report submitted.', { exact: true }).waitFor();

    await page.getByRole('searchbox', { name: 'Title or text' }).fill('archive relay');
    await action(page, 'search').click();
    await page.getByText('No matches in the range searched so far.', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Continue searching' }).click();
    await action(page, 'search-open').click();
    assert(guest.requests.some(request => request.action === 'search' && request.before === 190));
    await page.locator('.br-focused[data-br-post="102"]').waitFor();
    assert(guest.requests.some(request => request.action === 'search' && request.board === 'trade'));
    await go(page, 'breddit.dl/trade/thread/100');
    await page.getByLabel('Message', { exact: true }).fill('Keep during pagination');
    await action(page, 'older').click();
    await page.getByText('Early answer', { exact: true }).waitFor();
    assert(guest.requests.some(request => request.action === 'thread' && request.before === 102));
    assert.equal(await page.getByLabel('Message', { exact: true }).inputValue(), 'Keep during pagination');
    await page.getByRole('button', { name: 'Archive', exact: true }).click();
    await action(page, 'open-thread').click();
    await page.getByText('This thread is archived', { exact: true }).waitFor();
    assert.equal(await action(page, 'submit').count(), 0);
    assert.deepEqual(guest.errors, []);
    await page.close();

    const author = await fixture(browser, { viewport: { width: 490, height: 585 }, colorScheme: 'dark' }, 'ru', 'sol');
    const editor = author.page;
    await go(editor, 'breddit.dl/art/');
    await action(editor, 'new').click();
    await editor.getByLabel('Заголовок', { exact: true }).fill('Снимок шлюза');
    const signature = editor.getByLabel('Подписать как @sol');
    assert.equal(await signature.isChecked(), false);
    await action(editor, 'gallery').click();
    await editor.getByRole('button', { name: 'Камера · 41' }).click();
    await action(editor, 'use-photos').click();
    await editor.getByLabel('Скрыть фото под спойлером').check();
    await action(editor, 'submit').click();
    await editor.getByText('Снимок шлюза', { exact: true }).waitFor();
    const created = author.requests.find(request => request.action === 'create');
    assert.deepEqual([created.text, created.signed, created.spoiler, created.photos], ['', false, true, [41]]);
    await editor.getByText('Аноним #a0b924', { exact: true }).waitFor();

    await action(editor, 'quote').click();
    const answer = editor.getByLabel('Сообщение', { exact: true });
    await answer.fill(await answer.inputValue() + 'Подписанный ответ');
    await editor.getByLabel('Подписать как @sol').check();
    await editor.getByLabel('Не поднимать тему').check();
    const userThread = author.requests.find(request => request.action === 'thread').id;
    author.replies.get(userThread).push({ ...base, id: 212, thread_id: userThread, board: 'art', anon_id: 'fa3794d2', text: 'Чужой ответ' });
    await editor.evaluate(thread => window.lagoonSites.reply(0, { site: 14, thread, content: true }), userThread);
    await editor.getByText('Чужой ответ', { exact: true }).waitFor();
    assert.equal(await editor.getByLabel('Подписать как @sol').isChecked(), true);
    assert.equal(await editor.getByLabel('Не поднимать тему').isChecked(), true);
    await action(editor, 'submit').click();
    await editor.getByText('Подписанный ответ', { exact: true }).waitFor();
    assert(author.requests.some(request => request.action === 'reply' && request.signed && request.sage));
    await editor.locator('.br-replies').getByText('@sol', { exact: true }).waitFor();
    const removeRoot = editor.locator('.br-root-post').getByRole('button', { name: 'Удалить', exact: true });
    await removeRoot.click();
    await action(editor, 'cancel-delete').click();
    assert.equal(author.requests.filter(request => request.action === 'delete').length, 0);
    await removeRoot.click();
    await action(editor, 'confirm-delete').click();
    await editor.locator('.br-root-post').getByText('Сообщение удалено', { exact: true }).waitFor();
    await editor.getByText('Подписанный ответ', { exact: true }).waitFor();
    assert(await editor.locator('.lb-page').evaluate(e => e.scrollWidth <= e.clientWidth + 1));
    assert.deepEqual(author.errors, []);
    await editor.close();
    console.log('Breddit browser tests passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
