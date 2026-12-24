// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const photo = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=', 'base64');
const categories = [{ id: 2, name: 'Station' }, { id: 4, name: 'Transport' }];
const title = 'First ferry docks at Caelestinus';
const intro = 'The crew brings a replacement relay.';
const card = { id: 10, version: 33, title, lead: intro, cover: 500, category: 4, category_name: 'Transport',
  published: 1797796800, updated: 1797796900, signature: 'Sol', edited: true, pinned: true };
const started = {
  ...card, own: false, post_id: 7, text: '[photo:0] Dock at dawn\n\n## The relay\n\n**Crew** arrived. <script>alert(1)</script>\n\n- One\n- Two\n\n[photo:1] Cargo bay\n\n[video:80]\n\n[video:81]',
  photos: [{ id: 500, slot: 0 }, { id: 501, slot: 1 }], videos: [{ id: 80, available: true }, { id: 81, available: false }],
};
const cards = [
  card, { ...card, id: 11, title: 'Market opens at shift change', cover: 502, pinned: false },
  { ...card, id: 12, title: 'Dispatch updates flight schedules', cover: 503, pinned: false },
  { ...card, id: 13, title: 'Engineering tests the new relay', cover: 0, pinned: false },
];
const deviceState = {
  computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
  used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false,
};
const action = (page, name) => page.locator('[data-site-action="news-' + name + '"]');

async function go(page, address) {
  const field = page.locator('.lb-address input');
  await field.fill(address);
  await field.press('Enter');
}

async function fixture(browser, options, lang = 'en', isEditor = false) {
  const page = await browser.newPage(options);
  const transfers = new Set();
  const requests = [];
  const errors = [];
  let editor = isEditor;
  let issue = '';
  let story = { ...started };
  let draft;
  let nextImage = 0;
  let didReport = false;
  page.setDefaultTimeout(7500);
  page.on('pageerror', error => errors.push(error.message));

  async function news(fields) {
    const { action, version, id, text } = fields;
    const state = { ok: true, editor, categories, rules: ['Verify reports before publication.'] };
    if (action === 'state') return state;
    if (action === 'feed') return { ...state, pinned: [card], rows: cards, next: 0 };
    if (action === 'article') {
      if (id !== story.id) return { ok: false, error: 'not_found' };
      return { ...state, article: { ...story, own: editor && id === draft?.id, reported: didReport } };
    }
    if (action === 'search' && fields.query === 'ferry service')
      return { ...state, rows: [card], next: 0 };
    if (action === 'archive' || action === 'search') return {
      ...state, rows: fields.before ? [cards[2]] : [cards[1]], next: fields.before ? 0 : 11,
    };
    if (action === 'report') {
      assert.deepEqual([id, version, text], [card.id, card.version, 'Incorrect date']);
      didReport = true;
      return state;
    }
    if (action === 'drafts') return { ...state, rows: draft ? [draft] : [], next: 0 };
    if (!editor) return { ok: false, error: 'forbidden' };
    if (action === 'draft') return { ...state, article: draft };
    if (action === 'save') {
      if (issue) return { ok: false, error: issue };
      assert.equal(version, draft?.version || 0);
      draft = { id: 90, version: version + 1, title: fields.title, lead: fields.bio, category: fields.category,
        text, updated: 1797797000, cover: fields.cover, published_version: draft?.published_version || 0,
        photos: [...(fields.cover ? [{ id: fields.cover, slot: 0 }] : []), ...fields.photos.map((id, i) => ({ id, slot: i + 1 }))],
        videos: fields.videos.map(id => ({ id, available: true })), own: true };
      return { ...state, id: draft.id, version: draft.version };
    }
    if (action === 'gallery') return { ...state, rows: [{ id: 42, camera: false }, { id: 43, camera: true }] };
    if (action === 'photo') return { ...state, id: fields.file + 100 };
    if (action === 'video') return { ...state, available: id === 80, title: 'Relay inspection' };
    if (action === 'publish') {
      assert.deepEqual([id, version], [90, draft.version]);
      draft.published_version = version;
      story = { ...draft, published: 1797797100, category_name: 'Station', signature: 'Sol' };
      return { ...state, id, version };
    }
    if (action === 'pin') {
      assert.equal(id, draft.id);
      draft.pinned = story.pinned = fields.enabled;
      return state;
    }
    if (action === 'withdraw') {
      assert.equal(version, draft.version);
      story = { ...started };
      draft.published_version = 0;
      return state;
    }
    throw new Error('Unexpected News request ' + action);
  }

  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    if (url.pathname === '/cmd') return route.fulfill({ body: '1' });
    if (url.pathname.startsWith('/web-site.')) {
      const fields = JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url').toString('utf8'));
      requests.push(fields);
      await route.fulfill({ status: 204 });
      if (fields.site === 16 && fields.action === 'image') {
        const transfer = ++nextImage;
        transfers.add(transfer);
        await page.evaluate(args => window.lagoonSites.image(...args), [fields.request, transfer]);
      } else {
        const response = fields.site === 16 ? await news(fields)
          : fields.site === 12 && fields.action === 'thread' && fields.id === 7
            ? { ok: true, rows: [], login: '', account_id: 0, sessions: [], post: { id: 7, text: title,
                news_id: 10, author: { id: 36, login: 'Caelestinus.News' }, created: card.published } }
            : { ok: false, error: 'not_found' };
        await page.evaluate(args => window.lagoonSites.reply(...args), [fields.request, response]);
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
  return { page, requests, errors, fault: value => { issue = value; }, saved: () => draft };
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const visitor = await fixture(browser, { viewport: { width: 900, height: 640 }, colorScheme: 'light' });
    const page = visitor.page;
    await go(page, 'ferry service');
    await page.locator('.lb-news-results .lb-result-title').click();
    await page.getByText('Dock at dawn', { exact: true }).waitFor();
    assert.equal(await page.locator('.lb-address input').inputValue(), 'news.dl/article/10');
    assert(visitor.requests.some(x => x.site === 16 && x.action === 'search' && x.query === 'ferry service'));
    await go(page, 'https://news.dl.invalid/article/10');
    assert.equal(await page.locator('.cn-article').count(), 1);
    await go(page, 'news.dl/article/41');
    await page.locator('.cn-section-title').first().waitFor();
    assert.equal(await page.locator('.cn-article').count(), 0);
    await go(page, 'news.dl');
    await page.locator('.cn-feature .cn-headline').first().waitFor();
    assert.equal(await page.locator('.cn-feature .cn-headline').count(), 3);
    const paper = page.locator('.lb-page');
    assert(await paper.evaluate(el => el.scrollWidth <= el.clientWidth + 1), 'Front page must not scroll sideways');
    const lead = await page.locator('.cn-lead .cn-headline').boundingBox();
    assert(lead.y + lead.height < 580, 'The leading headline is visible before scrolling');
    const covers = page.locator('.cn-feature .cn-photo img');
    assert.equal(await covers.count(), 3);
    for (let i = 0; i < 3; i++) {
      await covers.nth(i).scrollIntoViewIfNeeded();
      await page.locator('.cn-feature .cn-photo img[src^="blob:"]').nth(i).waitFor();
      assert.equal(await covers.nth(i).evaluate(img => getComputedStyle(img).imageRendering), 'pixelated');
      assert(visitor.requests.some(req => req.site === 16 && req.action === 'image' &&
        req.id === cards[i].id && req.slot === 0 && !req.preview));
    }
    assert.equal(await page.locator('.cn-stream .cn-headline').textContent(), cards[3].title);
    assert.equal(await action(page, 'editorial').count(), 0);
    await page.locator('.cn-feature .cn-headline').first().click();
    await page.getByText('Dock at dawn', { exact: true }).waitFor();
    assert.equal(await page.locator('.cn-copy .cn-photo img').count(), 2);
    assert.equal(await page.locator('.cn-copy strong', { hasText: 'Crew' }).count(), 1);
    assert.equal(await page.locator('.cn-copy li').count(), 2);
    assert.equal(await page.locator('.cn-copy script').count(), 0);
    assert.equal(await page.locator('.cn-copy').getByText('<script>alert(1)</script>', { exact: false }).count(), 1);
    await page.getByText('Video unavailable.', { exact: true }).waitFor();
    await action(page, 'watch').click();
    await page.waitForFunction(() => document.querySelector('.lb-address input').value.includes('deeptube.dl/watch/80'));
    await page.locator('[data-action=back]').click();
    await action(page, 'discuss').click();
    await page.waitForFunction(() => document.querySelector('.lb-address input').value.includes('twinker.dl/post/7'));
    await page.locator('[data-site-action=news-article]').click();
    await action(page, 'report').click();
    await page.getByLabel('Reason for reporting').fill('Incorrect date');
    await action(page, 'send-report').click();
    await page.getByText('Report submitted.', { exact: true }).waitFor();

    await page.getByRole('searchbox', { name: 'Search articles' }).fill('market');
    await action(page, 'search').click();
    await page.getByText(cards[1].title, { exact: true }).waitFor();
    assert(visitor.requests.some(request => request.action === 'search' && request.query === 'market'));
    await action(page, 'more').click();
    await page.getByText(cards[2].title, { exact: true }).waitFor();
    assert(visitor.requests.some(request => request.action === 'search' && request.before === 11));

    await page.getByRole('button', { name: 'Archive', exact: true }).click();
    await page.getByLabel('From', { exact: true }).fill('2026-12-01');
    await page.getByLabel('Through', { exact: true }).fill('2026-12-21');
    await page.getByLabel('Section', { exact: true }).selectOption('2');
    await action(page, 'filter').click();
    await page.waitForFunction(() => document.querySelector('.lb-address input').value.includes('category=2'));
    assert(visitor.requests.some(request => request.action === 'archive' && request.category === 2 &&
      request.after === Date.UTC(2026, 11, 1) / 1000 && request.until === Date.UTC(2026, 11, 22) / 1000));
    assert.deepEqual(visitor.errors, []);
    await page.close();

    const author = await fixture(browser, { viewport: { width: 520, height: 570 }, colorScheme: 'dark' }, 'ru', true);
    const editor = author.page;
    await go(editor, 'news.dl');
    await action(editor, 'editorial').click();
    await action(editor, 'new').click();
    await editor.getByLabel('Заголовок', { exact: true }).fill('Проверка ретранслятора');
    await editor.getByLabel('Анонс', { exact: true }).fill('Команда проверила сигнал');
    await editor.getByLabel('Абзац', { exact: true }).fill('Передача восстановлена.');
    await editor.getByText('Черновик сохранён', { exact: true }).waitFor();
    await editor.waitForFunction(() => document.querySelector('.lb-address input').value.includes('news.dl/draft/90'));
    const paragraph = editor.getByLabel('Абзац', { exact: true });
    await paragraph.fill('Сохранить до');
    await paragraph.press('Enter');
    await paragraph.pressSequentially('смены вкладки.');
    await editor.locator('[data-action=add-tab]').click();
    await editor.waitForFunction(() => document.querySelectorAll('.lb-tab').length === 2);
    assert.equal(author.saved().text, 'Сохранить до\nсмены вкладки.');
    await editor.locator('.lb-tab-select').first().click();
    await editor.getByLabel('Заголовок', { exact: true }).waitFor();
    const readVersion = author.saved().version;
    await go(editor, 'news.dl/editorial');
    await action(editor, 'draft').click();
    assert.equal(await editor.getByLabel('Заголовок', { exact: true }).inputValue(), 'Проверка ретранслятора');

    await action(editor, 'cover').click();
    await editor.getByRole('button', { name: 'Галерея устройства · 42' }).click();
    await editor.getByLabel('Подпись к фото', { exact: true }).fill('Перед открытием');
    await action(editor, 'add-photo').click();
    await editor.getByRole('button', { name: 'Подключённая камера · 43' }).click();
    // The gallery closes only after the staged image has a server ID. Under
    // load, last() can still be the cover caption while this request is pending.
    await editor.getByLabel('Подпись к фото', { exact: true }).nth(1).fill('Монтаж оборудования');
    await action(editor, 'add-video').click();
    await editor.getByLabel('ID ролика или адрес deeptube.dl/watch/…').fill('deeptube.dl/watch/80');
    await action(editor, 'confirm-video').click();
    await editor.getByText('Relay inspection', { exact: true }).waitFor();
    await action(editor, 'preview').click();
    await editor.getByText('Монтаж оборудования', { exact: true }).waitFor();
    assert.equal(await editor.locator('.cn-article .cn-photo img').count(), 2);
    await action(editor, 'watch').waitFor();
    assert(await editor.locator('.lb-page').evaluate(el => el.scrollWidth <= el.clientWidth + 1),
      'Narrow preview must not scroll sideways');
    await editor.getByText('Черновик сохранён', { exact: true }).waitFor();
    assert(author.saved().version > readVersion);
    assert.deepEqual([author.saved().cover, author.saved().photos.find(photo => photo.slot === 1).id, author.saved().videos[0].id], [142, 143, 80]);
    assert.match(author.saved().text, /\[photo:1\] Монтаж оборудования/);

    await action(editor, 'publish').click();
    await editor.locator('.cn-article .cn-meta').getByText('Sol', { exact: false }).waitFor();
    assert.equal(await editor.locator('.cn-shell').evaluate(el => el.scrollWidth <= el.clientWidth + 1), true);

    await action(editor, 'edit').click();
    await action(editor, 'pin-draft').click();
    await editor.getByRole('button', { name: 'Открепить', exact: true }).waitFor();
    await editor.getByLabel('Анонс', { exact: true }).fill('Сигнал подтверждён');
    await action(editor, 'publish').click();
    await editor.locator('.cn-deck').getByText('Сигнал подтверждён', { exact: true }).waitFor();
    await action(editor, 'edit').click();
    await action(editor, 'withdraw').click();
    await action(editor, 'cancel').click();
    assert(author.saved().published_version);
    await action(editor, 'withdraw').click();
    await action(editor, 'confirm').click();
    await action(editor, 'draft').click();
    await editor.getByRole('button', { name: 'Опубликовать', exact: true }).waitFor();
    assert.equal(author.saved().published_version, 0);
    author.fault('conflict');
    await editor.getByLabel('Заголовок', { exact: true }).fill('Коллизия версий');
    await editor.locator('.cn-notice[data-error=true]').getByText('На сервере уже есть другая версия.', { exact: false }).waitFor();
    assert.equal(await editor.getByLabel('Заголовок', { exact: true }).inputValue(), 'Коллизия версий');
    assert.equal(author.saved().title, 'Проверка ретранслятора');
    await editor.locator('[data-action=home]').click();
    await action(editor, 'cancel').click();
    assert.equal(await editor.getByLabel('Заголовок', { exact: true }).inputValue(), 'Коллизия версий');
    await editor.locator('[data-action=home]').click();
    await action(editor, 'confirm').click();
    await editor.locator('.lb-search').waitFor();
    assert.deepEqual(author.errors, []);
    await editor.close();
    console.log('News browser tests passed.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
