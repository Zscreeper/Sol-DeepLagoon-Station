const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 900, height: 640 } });
    page.setDefaultTimeout(5000);
    const requests = [];
    const errors = [];
    const rows = [11, 14, 12, 13].map(id => ({
      id, own: id === 14, author: { id: id + 100, login: `person${id}`, name_color: 'lagoon' },
      text: `Post ${id}`, created: 1797000000, reactions: {},
    }));
    const reply = (request, response) => page.evaluate(({ id, result }) => {
      window.lagoonSites.reply(id, result);
    }, { id: request.request, result: { ok: true, ...response } });
    page.on('pageerror', error => errors.push(error.message));
    await page.route('**/*', async route => {
      const { pathname } = new URL(route.request().url());
      if (pathname.startsWith('/web-site.')) {
        const request = JSON.parse(Buffer.from(pathname.slice(10), 'base64url').toString('utf8'));
        requests.push(request);
        await route.fulfill({ status: 204 });
        if (request.action === 'page') await reply(request, { rows, login: 'author', capabilities: { analytics: true } });
        if (request.action === 'analytics') await reply(request, { reach: 5, views: 2, audience: { feed: 4, feed_and_opened: 1 } });
        return;
      }
      if (pathname.endsWith('.js')) return route.fulfill({ path: path.join(resources, pathname.slice(1)) });
      return route.fulfill({ contentType: 'text/html', body: `<!doctype html>
        <style>
          .lb-page { height: 310px; width: 700px; overflow: auto }
          .tw-entry { height: 100px; overflow: clip }
          .tw-entry h1, .tw-entry p { margin: 0 }
          svg { width: 14px; height: 14px }
          #cover { position: absolute; inset: 0 }
        </style>
        <div class="os-window"><main class="lb-page"></main></div>
        <script src="twinker.js"></script><script src="sites.js"></script>` });
    });
    await page.goto(origin);
    await page.evaluate(() => {
      const { mount, sites } = window.lagoonSites;
      window.view = mount(document.querySelector('.lb-page'), sites[0], 'en', false, { view: 'all' }, () => {});
    });
    await page.locator('.ls-stream').waitFor();
    assert.equal(await page.locator('.tw-entry [data-name-color="lagoon"]').count(), 4);
    await page.locator('.ls-stream').evaluate(stream => stream.scrollIntoView({ block: 'start' }));
    const reaches = () => requests.filter(request => request.action === 'reach');
    await page.waitForTimeout(1400);
    assert.equal(reaches().length, 0, 'a background window cannot earn reach');

    await page.evaluate(() => {
      document.querySelector('.os-window').classList.add('front');
      const cover = document.createElement('div');
      cover.id = 'cover';
      document.body.append(cover);
    });
    await page.waitForTimeout(1400);
    assert.equal(reaches().length, 0, 'a covered article cannot earn reach');
    const reached = page.waitForResponse(response => {
      const { pathname } = new URL(response.url());
      return pathname.startsWith('/web-site.') &&
        JSON.parse(Buffer.from(pathname.slice(10), 'base64url').toString('utf8')).action === 'reach';
    }, { timeout: 5000 });
    await page.locator('#cover').evaluate(cover => cover.remove());
    await reached;
    const batched = reaches();
    assert.equal(batched.length, 1);
    assert.deepEqual([...batched[0].posts].sort((a, b) => a - b), [11, 12]);

    await page.getByRole('button', { name: 'Analytics' }).click();
    const stats = page.locator('.tw-statistics');
    await stats.waitFor();
    assert.deepEqual(await stats.locator('dt, dd').allTextContents(),
      ['Reach', '5', 'Opens', '2', 'Comments', '0', 'Reactions', '0', 'Reposts', '0',
        'Seen in feed', '4', 'Seen in feed and opened', '1']);
    await reply(batched[0], {});
    await page.evaluate(() => window.view.dispose());
    assert.deepEqual(errors, []);
    console.log('Twinker reported visible cards in one batch and opened analytics during telemetry.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
