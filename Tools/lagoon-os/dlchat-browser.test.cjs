// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const photo = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=', 'base64');
const device = { computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
  used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false };
const person = { id: 8, login: 'pilot', display: 'Harbor pilot', avatar: 91, bio: 'Navigation' };
const direct = { id: 17, kind: 'direct', title: 'Harbor pilot', login: 'pilot', peer_id: 8, avatar: 91,
  joined: true, unread: 2, read_id: 0, peer_read: 103, pin: 0, status: 'On duty', avatar_animated: true };
const channel = { id: 27, kind: 'channel', title: 'Портовые объявления', joined: true, admin: true, owner_id: 1, public: true };
const room = { id: 28, kind: 'group', title: 'Сигнальная команда', joined: false, public: true };
const initial = [
  { id: 100, account_id: 8, avatar: 91, name: 'Harbor pilot', text: 'Previous shift', photos: 0 },
  { id: 101, account_id: 8, avatar: 91, name: 'Harbor pilot', text: 'Relay status <script>test</script>', photos: 1 },
  { id: 103, account_id: 1, name: 'Sol', text: 'Approach confirmed', own: true, read: true, reply_id: 101, photos: 0 },
].map(row => ({ ...row, chat_id: 17, created: 1797796800, reactions: [] }));
const announcement = { id: 201, chat_id: 27, text: 'Утренний рейс', name: channel.title, comments: 1,
  own: true, photos: 0, reactions: [], created: 1797796800 };
const comment = { id: 202, chat_id: 27, account_id: 8, name: person.display, text: 'Когда вылет?',
  comment_root: 201, photos: 0, reactions: [], created: 1797796800 };
const action = (page, name) => page.locator('[data-site-action="dc-' + name + '"],[data-dc-action="dc-' + name + '"]');

async function go(page, address) {
  const input = page.locator('.lb-address input');
  await input.fill(address);
  await input.press('Enter');
}

async function fixture(browser, options, lang = 'en', signed = true) {
  const page = await browser.newPage(options);
  const transfers = new Set();
  const requests = [];
  const errors = [];
  let login = signed ? 'sol' : '';
  let nextImage = 0;
  let nextMessage = 301;
  let externalAttempts = 0;
  let galleryAttempts = 0;
  let inboxPause;
  let club = 0;
  let clubStyle = null;
  const messages = initial.map(row => ({ ...row }));
  const comments = [{ ...comment }];
  const chats = [{ ...direct }, { ...channel }];
  page.setDefaultTimeout(7500);
  page.on('pageerror', error => errors.push(error.message));

  function response(fields) {
    const { action, id, after, before, reply_id } = fields;
    const state = { ok: true, secure: true, login, account_id: login ? 1 : 0, can_revoke: true, sessions: [] };
    const chat = chats.find(chat => chat.id === id) || (room.id === id ? { ...room } : null);
    if (action === 'page') return state;
    if (action === 'login') { login = 'sol'; return { ...state, login, account_id: 1 }; }
    if (action === 'inbox') return {
      ...state, rows: chats.map(chat => chat.id === 17 ?
        { ...chat, last_text: messages.some(message => message.id === 101) ? 'Last visible message' : '' } : chat), next: 0, unread: 2,
      profile: { style: { background: 'waves' } }, capabilities: { folders: 2, color: true, background: true },
    };
    if (action === 'chat' || action === 'comments') {
      if (!chat) return { ok: false, error: 'not_found' };
      const list = id === 17 ? messages : id === 27 ? action === 'comments' ? comments : [announcement] : [];
      let visible = list;
      let next = 0;
      let prev = 0;
      if (after) visible = list.filter(message => message.id > after);
      else if (before) visible = list.filter(message => message.id < before);
      else if (reply_id && action === 'chat') {
        visible = list.filter(message => message.id <= reply_id);
        prev = visible.at(-1)?.id < list.at(-1)?.id ? visible.at(-1).id : 0;
      } else if (id === 17 && list[0]?.id === 100) {
        visible = list.slice(1);
        next = visible[0].id;
      }
      const organization = id === channel.id ? {
        id: club, rank: club ? 2 : 0, name: club ? 'Harbor Guild' : '', style: clubStyle,
        options: [{ id: 501, name: 'Harbor Guild' }], can_style: !!club, can_unlink: !!club,
      } : null;
      return { ...state, chat, rows: visible, next, prev, organization };
    }
    if (action === 'profile') return { ...state, profile: id === 8 ? person : { id: 1, login, display: 'Sol', bio: '' } };
    if (action === 'search') return { ...state, rows: fields.kind === 'public' ? [room] : fields.kind === 'messages' ?
      [{ ...messages.find(row => row.id === 101), title: 'Harbor pilot' }] : [person] };
    if (action === 'read') {
      if (chat) chat.read_id = reply_id;
      return { ...state, unread: 0 };
    }
    if (action === 'gallery') return ++galleryAttempts === 1 ? { ok: false, error: 'invalid_request' } :
      { ...state, rows: [{ id: 40, camera: false }, { id: 41, camera: true }], external: true };
    if (action === 'external') return ++externalAttempts === 1 ? { ok: false, error: 'cancelled' } : { ...state, id: 42 };
    if (action === 'send') {
      const row = { id: nextMessage++, chat_id: id, account_id: 1, name: 'Sol', created: 1797796900, own: true,
        text: fields.text, photos: fields.photos.length, reply_id, reactions: [] };
      const list = fields.kind === 'comment' ? comments : messages;
      list.push(row);
      return { ...state, id: row.id };
    }
    if (action === 'edit' || action === 'delete' || action === 'react') {
      const row = messages.find(message => message.id === id);
      if (action === 'edit') { row.text = fields.text; row.edited = 1797797000; }
      if (action === 'delete') messages.splice(messages.indexOf(row), 1);
      if (action === 'react') row.reactions = [{ count: 1, own: true, reaction: fields.reaction }];
      return state;
    }
    if (action === 'pin' || action === 'mute') {
      chat[action === 'pin' ? 'pinned' : 'muted'] = fields.enabled;
      return state;
    }
    if (action === 'report') return state;
    if (action === 'links') return { ...state, rows: [] };
    if (action === 'link') return { ...state, token: 'ExampleInvite123' };
    if (action === 'unlink') return state;
    if (action === 'members') return { ...state, rows: [{ ...person, role: 'member' }] };
    if (action === 'invites') return { ...state, rows: [{ id: 4, chat_id: 28, title: room.title, name: person.display }] };
    if (action === 'accept' || action === 'join') {
      if (!chats.some(chat => chat.id === room.id)) chats.push({ ...room, joined: true });
      return { ...state, id: room.id };
    }
    if (action === 'favorite') return { ...state, id: 70 };
    if (action === 'forward') return state;
    if (action === 'group_link') { club = reply_id || 0; clubStyle = null; return state; }
    if (action === 'org_chat_style') { clubStyle = { color: fields.target, banner: !!fields.photos?.length }; return state; }
    if (action === 'org_stickers') return { ...state, rows: [{ id: 777, label: 'Дельфин' }] };
    throw new Error('Unexpected request ' + action);
  }

  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    if (url.pathname === '/cmd') return route.fulfill({ body: '1' });
    if (url.pathname.startsWith('/web-site.')) {
      const fields = JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url').toString('utf8'));
      requests.push(fields);
      await route.fulfill({ status: 204 });
      if (fields.site === 15 && fields.action === 'image') {
        const transfer = ++nextImage;
        transfers.add(transfer);
        await page.evaluate(args => window.lagoonSites.image(...args), [fields.request, transfer]);
      } else {
        const result = fields.site === 15 ? response(fields) : { ok: false, error: 'not_found' };
        if (fields.action === 'inbox' && inboxPause) {
          const paused = inboxPause;
          inboxPause = undefined;
          paused.arrived();
          await paused.released;
        }
        await page.evaluate(args => window.lagoonSites.reply(...args), [fields.request, result]);
      }
      return;
    }
    if (url.pathname === '/site-image') {
      assert(transfers.delete(Number(url.searchParams.get('id'))));
      return route.fulfill({ body: photo, contentType: 'image/png' });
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
  }, { state: device, lang });
  await page.locator('#shortcuts [data-open=browser]').click();
  function pauseInbox() {
    let arrived, release;
    const pending = new Promise(resolve => { arrived = resolve; });
    const released = new Promise(resolve => { release = resolve; });
    inboxPause = { arrived, released };
    return { pending, release };
  }

  return { page, requests, errors, messages, pauseInbox };
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const guest = await fixture(browser, { viewport: { width: 900, height: 640 } }, 'en', false);
    await go(guest.page, 'dlchat.dl');
    await guest.page.getByText('You are signed out', { exact: true }).waitFor();
    assert(!guest.requests.some(request => request.action === 'inbox'));
    await guest.page.unrouteAll({ behavior: 'wait' });
    await guest.page.close();

    const author = await fixture(browser, { viewport: { width: 900, height: 640 }, colorScheme: 'light' });
    const page = author.page;
    await go(page, 'dlchat.dl');
    await page.getByText('Last visible message', { exact: true }).waitFor();
    await action(page, 'folders').waitFor();
    await page.locator('.dc-conversation').filter({ hasText: person.display }).click();
    await page.getByText(initial[1].text, { exact: true }).waitFor();
    await page.locator('.dc-header').getByText('On duty', { exact: true }).waitFor();
    await page.locator('.dc-header .dc-avatar-animated').waitFor();
    await page.locator('.dc-main[data-background="waves"]').waitFor();
    assert.equal(await page.locator('.dc-message-text script').count(), 0);
    await action(page, 'older').click();
    await page.getByText('Previous shift', { exact: true }).waitFor();
    assert(author.requests.some(request => request.action === 'chat' && request.before === 101));
    const input = page.getByRole('textbox', { name: 'Message', exact: true });
    await input.fill('My local draft');
    const before = await page.locator('.dc-scroll').evaluate(element => element.scrollTop);
    author.messages.push({ id: 109, chat_id: 17, account_id: 8, name: person.display, text: 'Incoming report',
      photos: 0, reactions: [], created: 1797796950 });
    await page.evaluate(() => window.lagoonSites.reply(0, { site: 15, content: true, chat: 17, message: 109, hard: false }));
    await page.getByText('Incoming report', { exact: true }).waitFor();
    assert(author.requests.some(request => request.action === 'chat' && request.after === 103));
    assert.equal(await input.inputValue(), 'My local draft');
    const after = await page.locator('.dc-scroll').evaluate(element => element.scrollTop);
    assert(after >= before, 'The viewport should keep its old position or follow when already at the bottom');

    const first = page.locator('[data-dc-message="101"]');
    await first.getByRole('button', { name: 'Actions 101' }).click();
    await action(page, 'reply').click();
    await action(page, 'gallery').click();
    await page.getByText('The gallery could not be opened. Try again.', { exact: true }).waitFor();
    await action(page, 'retry-gallery').click();
    await page.getByRole('button', { name: 'Camera · 41' }).click();
    await action(page, 'external').click();
    await page.getByText('Photo selection was cancelled.', { exact: true }).waitFor();
    assert.equal(await page.getByRole('button', { name: 'Camera · 41' }).getAttribute('aria-pressed'), 'true');
    await action(page, 'external').click();
    await page.getByRole('button', { name: 'External photo', exact: true }).last().waitFor();
    const paused = author.pauseInbox();
    await page.evaluate(() => window.lagoonSites.reply(0, { site: 15, content: true, chat: 27, message: 211, hard: false }));
    await Promise.race([paused.pending, page.waitForTimeout(5000).then(() => { throw new Error('Inbox request did not start'); })]);
    try {
      assert.equal(await action(page, 'use-photos').isEnabled(), true, 'An inbox read must not disable the local picker');
      await action(page, 'use-photos').click();
      await page.getByRole('dialog', { name: 'Choose photos' }).waitFor({ state: 'detached' });
      assert.equal(await action(page, 'send').isDisabled(), true, 'Send still needs the site transport');
    } finally {
      paused.release();
    }
    await action(page, 'send').click();
    const sent = page.getByText('My local draft', { exact: true });
    await sent.waitFor();
    const request = author.requests.find(request => request.action === 'send');
    assert.deepEqual([request.reply_id, request.photos, request.text], [101, [41, 42], 'My local draft']);
    assert.match(request.nonce, /^[0-9a-f]{24}$/);
    const bubble = sent.locator('xpath=ancestor::article');
    await bubble.getByRole('button', { name: /Actions/ }).click();
    await action(page, 'edit-message').click();
    await input.fill('My revised draft');
    await action(page, 'send').click();
    await page.getByText('My revised draft', { exact: true }).waitFor();
    await page.getByText('edited', { exact: true }).waitFor();

    await first.getByRole('button', { name: 'Actions 101' }).click();
    await action(page, 'react').click();
    await action(page, 'set-reaction').last().click();
    await action(page, 'existing-reaction').waitFor();
    assert.equal(author.requests.find(request => request.action === 'react').reaction, '🔥');
    await first.getByRole('button', { name: 'Actions 101' }).click();
    await action(page, 'report-message').click();
    await page.getByLabel('Reason for reporting').fill('Review this report');
    await action(page, 'send-report').click();
    await page.getByText('Report submitted.', { exact: true }).waitFor();
    const report = author.requests.find(request => request.action === 'report');
    assert.deepEqual([report.id, report.target, report.text], [101, 'message', 'Review this report']);

    await go(page, 'dlchat.dl/chat/17?message=101');
    await page.locator('.dc-focused[data-dc-message="101"]').waitFor();
    assert(author.requests.some(request => request.action === 'chat' && request.reply_id === 101));
    await input.fill('Still typing');
    author.messages.splice(author.messages.findIndex(message => message.id === 101), 1);
    await page.evaluate(() => window.lagoonSites.reply(0, { site: 15, content: true, chat: 17, message: 0, hard: true }));
    await page.locator('[data-dc-message="101"]').waitFor({ state: 'detached' });
    await page.getByText('Last visible message', { exact: true }).waitFor({ state: 'detached' });
    await page.getByText('My revised draft', { exact: true }).waitFor();
    assert.equal(await input.inputValue(), 'Still typing');
    assert.deepEqual(author.errors, []);
    await page.unrouteAll({ behavior: 'wait' });
    await page.close();

    const mobile = await fixture(browser, { viewport: { width: 480, height: 580 }, colorScheme: 'dark' }, 'ru');
    const small = mobile.page;
    await go(small, 'dlchat.dl');
    await small.locator('.dc-conversation').filter({ hasText: channel.title }).click();
    await small.getByText('Утренний рейс', { exact: true }).waitFor();
    assert.equal(await small.locator('.dc-sidebar').isVisible(), false);
    await action(small, 'chat-menu').click();
    await action(small, 'group-organization').click();
    await action(small, 'attach-organization').click();
    await action(small, 'community-stickers').waitFor();
    assert(mobile.requests.some(request => request.action === 'group_link' && request.id === 27 && request.reply_id === 501));
    await action(small, 'community-stickers').click();
    await small.getByRole('button', { name: 'Дельфин' }).waitFor();
    await action(small, 'close').click();
    await action(small, 'chat-menu').click();
    await action(small, 'group-organization').click();
    await small.getByRole('combobox', { name: 'Цвет' }).selectOption('lagoon');
    await action(small, 'save-organization-style').click();
    await small.locator('.dc-main[data-color="lagoon"]').waitFor();
    await action(small, 'chat-menu').click();
    await action(small, 'group-organization').click();
    await action(small, 'detach-organization').click();
    await action(small, 'community-stickers').waitFor({ state: 'detached' });
    assert(mobile.requests.some(request => request.action === 'group_link' && request.id === 27 && !request.reply_id));
    await action(small, 'comments').click();
    await small.getByText('Когда вылет?', { exact: true }).waitFor();
    await small.getByRole('textbox', { name: 'Сообщение', exact: true }).fill('На рассвете');
    await action(small, 'send').click();
    await small.getByText('На рассвете', { exact: true }).waitFor();
    assert(mobile.requests.some(request => request.action === 'send' && request.kind === 'comment' && request.reply_id === 201));

    await go(small, 'dlchat.dl/chat/27/settings');
    await action(small, 'link').click();
    await action(small, 'issue-link').click();
    assert.equal(await small.getByRole('textbox', { name: 'Ссылка-приглашение', exact: true }).inputValue(), 'dlchat.dl/invite/ExampleInvite123');
    await action(small, 'unlink').click();
    await action(small, 'close').click();
    await go(small, 'dlchat.dl/search?q=signals&kind=public');
    await action(small, 'search-open').click();
    await action(small, 'join').click();
    await small.getByRole('textbox', { name: 'Сообщение', exact: true }).waitFor();
    assert(await small.locator('.lb-page').evaluate(element => element.scrollWidth <= element.clientWidth + 1));
    assert.deepEqual(mobile.errors, []);
    await small.unrouteAll({ behavior: 'wait' });
    await small.close();
    console.log('DLChat browser tests passed.');
  } finally {
    await Promise.all(browser.contexts().flatMap(context =>
      context.pages().map(page => page.unrouteAll({ behavior: 'ignoreErrors' }))));
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
