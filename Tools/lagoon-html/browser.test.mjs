import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { createRequire } from 'node:module';
import { after, before, test } from 'node:test';
import { address, storage } from './policy.mjs';

const require = createRequire(import.meta.url);
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright-core');
const root = new URL('../../Resources/Camera/', import.meta.url);
const pageHtml = `<!doctype html>
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self'; style-src 'self'; img-src blob:; form-action 'none'">
<script src="/guest-runtime.js" defer></script><div id="game"></div>`;
const files = new Map(await Promise.all(['guest-worker.js', 'guest-runtime.js'].map(async name =>
  ['/' + name, await readFile(new URL(name, root))])));
const requests = [];
const server = createServer((request, response) => {
  requests.push(request.url);
  if (request.url === '/') response.writeHead(200, { 'Content-Type': 'text/html' }).end(pageHtml);
  else if (files.has(request.url)) response.writeHead(200, { 'Content-Type': 'text/javascript' }).end(files.get(request.url));
  else response.writeHead(404).end();
});
let browser;
let origin;

before(async () => {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  origin = 'http://127.0.0.1:' + server.address().port;
  browser = await chromium.launch({ channel: 'msedge', headless: true });
});

after(async () => {
  await browser?.close();
  await new Promise(resolve => server.close(resolve));
});

async function fixture(t, html, save = '{}') {
  const page = await browser.newPage();
  t.after(() => page.close());
  page.setDefaultTimeout(5000);
  await page.addInitScript(() => {
    window.stepCount = 0;
    const post = Worker.prototype.postMessage;
    Worker.prototype.postMessage = function (message) {
      if (message.type === 'step') window.stepCount++;
      return post.call(this, message);
    };
    const attach = Element.prototype.attachShadow;
    Element.prototype.attachShadow = function (options) {
      const shadow = attach.call(this, options);
      if (this.className === 'lagoon-guest') window.testShadow = shadow;
      return shadow;
    };
    window.messages = { errors: [], saves: [], links: [] };
    const handler = message => {
      document.body.removeEventListener('keydown', handler);
      window.lastBodyKey = message.key;
    };
    document.addEventListener('keydown', handler);
  });
  const external = [];
  page.on('request', request => {
    if (!request.url().startsWith(origin) && !request.url().startsWith('blob:')) external.push(request.url());
  });
  t.after(() => assert.deepEqual(external, []));
  await page.goto(origin);
  await page.evaluate(({ html, save }) => {
    window.guest = lagoonGuest.start(document.querySelector('#game'), {
      html, save,
      onSave: value => messages.saves.push(value),
      onLink: value => messages.links.push(value),
      onError: value => messages.errors.push(value),
    });
  }, { html, save });
  return page;
}

const text = (page, selector) => page.evaluate(selector => window.testShadow.querySelector(selector)?.textContent, selector);
const handle = (page, selector) => page.evaluateHandle(selector => window.testShadow.querySelector(selector), selector);
const ready = (page, selector) => page.waitForFunction(selector =>
  window.testShadow.querySelector(selector) || window.messages.errors.length, selector);
const errors = page => page.evaluate(() => messages.errors);

test('validated address and UTF-8 storage policy', () => {
  for (const value of ['tetris.dl', 'a.sites.dl', 'my-site.sites.dl', 't'.repeat(32) + '.sites.dl'])
    assert.equal(address(value), true);
  for (const value of ['https://tetris.dl', 'tetris.dl/', 'tetris.dl\n', '-bad.sites.dl', 't'.repeat(33) + '.sites.dl'])
    assert.equal(address(value), false);
  assert.equal(storage(JSON.stringify({ value: 'я'.repeat(4096) })), null);
  assert.equal(storage('{"__proto__":"user text"}').__proto__, 'user text');
});

test('one-file form, DOM, declarative CSS, real-only links and saving', async t => {
  const html = await readFile(new URL('examples/checklist.html', import.meta.url), 'utf8');
  const page = await fixture(t, html);
  await ready(page, 'input');
  assert.deepEqual(await errors(page), []);
  const field = (await handle(page, 'input')).asElement();
  await field.fill('<b>first task</b>');
  await field.press('Enter');
  await page.waitForFunction(() => window.testShadow.querySelector('li')?.textContent.includes('<b>first task</b>'));
  assert.equal(await page.evaluate(() => window.testShadow.querySelector('li b')), null);
  assert.equal(await page.evaluate(() => getComputedStyle(window.testShadow.querySelector('p')).fontWeight), '600');
  await page.waitForFunction(() => messages.saves.some(entry => entry.includes('first task')));
  const link = (await handle(page, 'a')).asElement();
  await link.evaluate(element => element.click());
  assert.deepEqual(await page.evaluate(() => messages.links), []);
  await link.click();
  assert.deepEqual(await page.evaluate(() => messages.links), ['tetris.dl']);
  const saved = await page.evaluate(() => messages.saves.at(-1));
  assert.deepEqual(JSON.parse(JSON.parse(saved).tasks), ['<b>first task</b>']);
  await page.evaluate(() => guest.dispose());
  assert.equal(await page.evaluate(() => document.querySelector('#game').childElementCount), 0);
  assert.deepEqual(await errors(page), []);
});

test('guest selectors, grid and dynamic markup stay scoped to the guest', async t => {
  const page = await fixture(t, `
    <style>
      .scores { display: grid; grid-template-columns: repeat(2, 1fr); gap: 4px }
      .scores > li.hit, #legend { font-weight: 700 }
      .dimmed li.hit { opacity: 0.5 }
      div { opacity: 0.6 }
    </style>
    <section class="dimmed">
      <ul class="scores"><li>Original</li><li class="hit">Second</li></ul>
      <p id="legend"></p>
      <progress id="progress" max="10"></progress>
    </section>
    <script>
      const scores = document.querySelector('.scores');
      const second = scores.querySelector('li.hit');
      const first = scores.firstElementChild;
      const item = document.createElement('li');
      item.textContent = 'score';
      item.prepend('<b>literal</b> ');
      item.classList.toggle('hit', true);
      item.setAttribute('data-progress', '3');
      scores.insertBefore(item, second);
      scores.prepend(second);
      first.replaceChildren('Updated');
      first.hidden = true;
      for (let i = 0; i < 250; i++) item.style.setProperty('opacity', i % 2 ? '0.8' : '0.7');
      const removed = item.style.removeProperty('opacity');
      const section = item.closest('section.dimmed');
      document.getElementById('progress').value = '3';
      document.getElementById('legend').textContent = [
        document.querySelectorAll('section .scores > li.hit').length,
        item.matches('section > .scores li.hit'),
        item.hasAttribute('data-progress') && item.getAttribute('data-progress'),
        item.style.getPropertyValue('opacity') === '',
        removed,
        section.childElementCount,
        first.nextElementSibling === item
      ].join(',');
      section.classList.remove('dimmed');
    </script>`);
  await ready(page, 'p');
  assert.deepEqual(await errors(page), []);
  assert.equal(await text(page, 'p'), '2,true,3,true,0.8,3,true');
  assert.equal(await text(page, 'ul'), 'SecondUpdated<b>literal</b> score');
  assert.deepEqual(await page.evaluate(() => {
    const list = window.testShadow.querySelector('ul');
    const item = list.lastElementChild;
    return {
      display: getComputedStyle(list).display,
      columns: getComputedStyle(list).gridTemplateColumns.split(' ').length,
      weight: getComputedStyle(item).fontWeight,
      opacity: getComputedStyle(item).opacity,
      hostOpacity: getComputedStyle(document.querySelector('#game')).opacity,
      hidden: list.children[1].hidden,
      literal: item.querySelector('b') === null,
      progress: window.testShadow.querySelector('progress').value
    };
  }), { display: 'grid', columns: 2, weight: '700', opacity: '1', hostOpacity: '1', hidden: true, literal: true, progress: 3 });
});

test('Canvas restores bounded state and maps genuine pointer input to canvas coordinates', async t => {
  const page = await fixture(t, `
    <style>canvas { width: 80px; height: 80px }</style>
    <canvas width="40" height="40"></canvas><p></p>
    <script>
      const canvas = document.querySelector('canvas');
      const ctx = canvas.getContext('2d');
      const label = document.querySelector('p');
      ctx.fillStyle = '#0000ff';
      ctx.save();
      ctx.setTransform(1, 0, 0, 1, 10, 0);
      ctx.fillStyle = '#ff0000';
      ctx.globalAlpha = 0.5;
      ctx.beginPath();
      ctx.rect(0, 0, 4, 4);
      ctx.fill();
      ctx.restore();
      ctx.fillRect(0, 0, 4, 4);
      ctx.beginPath();
      ctx.ellipse(20, 20, 4, 2, 0, 0, Math.PI * 2);
      ctx.fill();
      let limited = false;
      try { for (let i = 0; i < 9; i++) ctx.save(); }
      catch (error) { limited = error instanceof RangeError; }
      label.textContent = 'limit ' + limited;
      canvas.addEventListener('pointerdown', event => {
        label.textContent += [event.pointerType, event.offsetX, event.offsetY, event.buttons].join(',');
      });
    </script>`);
  await ready(page, 'canvas');
  assert.deepEqual(await errors(page), []);
  assert.equal(await text(page, 'p'), 'limit true');
  const canvas = (await handle(page, 'canvas')).asElement();
  const [untransformed, transformed, ellipse] = await canvas.evaluate(node => {
    const ctx = node.getContext('2d');
    return [[1, 1], [11, 1], [20, 20]].map(([x, y]) => [...ctx.getImageData(x, y, 1, 1).data]);
  });
  assert.deepEqual(untransformed, [0, 0, 255, 255]);
  assert.deepEqual(ellipse, [0, 0, 255, 255]);
  assert.deepEqual(transformed.slice(0, 3), [255, 0, 0]);
  assert.ok([127, 128].includes(transformed[3]));
  await canvas.click({ position: { x: 40, y: 20 } });
  await page.waitForFunction(() => window.testShadow.querySelector('p')?.textContent.endsWith('mouse,20,10,1'));
  assert.deepEqual(await errors(page), []);
});

test('Canvas, focus-only keyboard, paused and hidden timer recovery', async t => {
  const html = `<canvas width="40" height="40"></canvas><p></p><script>
    const canvas = document.body.children[0];
    const ctx = canvas.getContext('2d');
    const label = document.body.children[1];
    let ticks = 0, events = 0;
    setInterval(() => {
      ctx.fillStyle = '#ff0000';
      ctx.fillRect(0, 0, 40, 40);
      label.textContent = ticks++ + ',' + events;
    }, 40);
    window.addEventListener('keydown', () => { events++; });
    </script>`;
  const page = await fixture(t, html);
  await ready(page, 'canvas');
  await page.waitForFunction(() => window.testShadow.querySelector('p')?.textContent.includes(','));
  const [, beforeInput] = (await text(page, 'p')).split(',');
  await page.keyboard.press('ArrowRight');
  await page.waitForTimeout(100);
  assert.equal((await text(page, 'p')).split(',')[1], beforeInput);
  const canvas = (await handle(page, 'canvas')).asElement();
  await canvas.click();
  await page.keyboard.press('ArrowRight');
  await page.waitForFunction(() => window.testShadow.querySelector('p').textContent.endsWith(',1'));
  assert.deepEqual(await canvas.evaluate(node => [...node.getContext('2d').getImageData(0, 0, 1, 1).data]), [255, 0, 0, 255]);
  await page.evaluate(() => guest.pause());
  await page.waitForTimeout(100);
  const paused = await text(page, 'p');
  await page.waitForTimeout(180);
  assert.equal(await text(page, 'p'), paused);
  await page.evaluate(() => guest.resume());
  await page.waitForFunction(value => window.testShadow.querySelector('p').textContent !== value, paused);

  // Deterministic visibility transition. Headless tab switching does not guarantee visibility events.
  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { configurable: true, value: true });
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await page.waitForTimeout(100);
  const hidden = await text(page, 'p');
  const count = await page.evaluate(() => stepCount);
  await page.waitForTimeout(180);
  assert.equal(await text(page, 'p'), hidden);
  assert.equal(await page.evaluate(() => stepCount), count);
  await page.evaluate(() => {
    delete document.hidden;
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await page.waitForFunction(value => window.testShadow.querySelector('p').textContent !== value, hidden);
  assert.deepEqual(await errors(page), []);
});

test('external markup, active CSS, DOM injections and unsafe links stay inert', async t => {
  const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=';
  const page = await fixture(t, `
    <iframe src="/outside"></iframe><script src="/outside.js"></script><link href="/outside.css">
    <style>p { background-image:url(/outside); position:fixed; z-index:9999; color:#abcdef }</style>
    <p id="output" onclick="location.href='/outside'"></p>
    <img src="/outside.png"><img src="data:image/png;base64,${png}">
    <a href="javascript:globalThis.pwned=1">Unsafe</a><a href="arena.sites.dl">Safe</a>
    <script>
      const escaped = document.getElementById('output');
      escaped.textContent = [
        typeof fetch, typeof XMLHttpRequest, typeof WebSocket, typeof process, typeof location,
        typeof AudioContext, typeof Worker, typeof lagoonSites, typeof window.top,
      ].join(',');
      escaped.style.setProperty('background-image', 'url(/outside)');
      escaped.setAttribute('onclick', 'globalThis.pwned=1');
      try { localStorage.setItem('oversize', 'я'.repeat(4096)); }
      catch (_) { escaped.textContent += ',rejected'; }
    </script>`);
  await ready(page, 'p');
  assert.deepEqual(await errors(page), []);
  assert.equal(await text(page, 'p'), Array(9).fill('undefined').concat('rejected').join(','));
  assert.equal(await page.evaluate(() => window.testShadow.querySelector('iframe')), null);
  assert.equal(await page.evaluate(() => window.testShadow.querySelector('img').hasAttribute('src')), false);
  await page.waitForFunction(() => window.testShadow.querySelectorAll('img')[1].naturalWidth === 1);
  const styles = await page.evaluate(() => {
    const style = getComputedStyle(window.testShadow.querySelector('p'));
    return [style.backgroundImage, style.position, style.zIndex, style.color];
  });
  assert.deepEqual(styles, ['none', 'static', 'auto', 'rgb(171, 205, 239)']);
  await (await handle(page, 'a')).asElement().click();
  assert.deepEqual(await page.evaluate(() => messages.links), []);
  await (await handle(page, 'a + a')).asElement().click();
  assert.deepEqual(await page.evaluate(() => messages.links), ['arena.sites.dl']);
  assert.ok(requests.every(path => !path.startsWith('/outside')));
});

test('loop and oversized input are stopped, then a different guest still runs', async t => {
  const page = await fixture(t, '<script>for (;;) {}</script>');
  await page.waitForFunction(() => messages.errors.length !== 0);
  assert.deepEqual(await errors(page), ['time']);
  await page.evaluate(() => {
    window.guest = lagoonGuest.start(document.querySelector('#game'), {
      html: '<p>' + 'x'.repeat(2 * 1024 * 1024) + '</p>',
      onError: reason => messages.errors.push(reason),
    });
  });
  await page.waitForFunction(() => messages.errors.length === 2);
  assert.deepEqual(await errors(page), ['time', 'format']);
  await page.evaluate(() => {
    window.guest = lagoonGuest.start(document.querySelector('#game'), {
      html: '<p>healthy</p>', onError: reason => messages.errors.push(reason),
    });
  });
  await page.waitForFunction(() => window.testShadow.querySelector('p')?.textContent === 'healthy');
  assert.deepEqual(await errors(page), ['time', 'format']);
});





test('Orbit fits in the visible site area, including score, restart and the bottom of the field', async t => {
  const orbit = await readFile(new URL('examples/orbit.html', import.meta.url), 'utf8');
  const page = await fixture(t, orbit, '{"record":"4"}');
  await ready(page, 'canvas');
  for (const [w, h] of [[1092, 532], [700, 330], [356, 215], [420, 530]]) {
    const result = await page.evaluate(([w, h]) => {
      const host = document.querySelector('#game');
      Object.assign(host.style, { width: w + 'px', height: h + 'px' });
      const shadow = window.testShadow;
      shadow.host.style.height = '100%';
      const bounds = host.getBoundingClientRect();
      const rect = shadow.querySelector('canvas').getBoundingClientRect();
      return {
        fits: ['canvas', 'p + p', 'button'].every(s => {
          const r = shadow.querySelector(s).getBoundingClientRect();
          return r.width > 0 && r.height > 0 && r.top >= bounds.top && r.bottom <= bounds.bottom + 1 &&
            r.left >= bounds.left && r.right <= bounds.right + 1;
        }),
        scroll: shadow.host.scrollHeight - shadow.host.clientHeight,
        aspect: rect.width / rect.height,
        height: rect.height,
      };
    }, [w, h]);
    assert.ok(result.fits && result.scroll <= 1 && result.height > 120 && Math.abs(result.aspect - 1.6) < .02,
      JSON.stringify({ w, h, result }));
  }
  assert.deepEqual(await errors(page), []);
});

test('orbit example renders under load while two preloaded guests stay paused', async t => {
  const orbit = await readFile(new URL('examples/orbit.html', import.meta.url), 'utf8');
  const page = await fixture(t, orbit, '{"record":"4"}');
  await ready(page, 'canvas');
  assert.match(await text(page, 'p + p'), /Рекорд: 4/);
  const orbitCanvas = (await handle(page, 'canvas')).asElement();
  const elementColor = () => orbitCanvas.evaluate(node => [...node.getContext('2d').getImageData(1, 1, 1, 1).data]);
  await page.evaluate(() => {
    window.pausedGuests = [];
    const elements = '<p class="note">Задача</p>'.repeat(220);
    const rules = '.note { padding:2px; color:#983550 }'.repeat(64);
    for (let index = 0; index < 2; index++) {
      const host = document.createElement('div');
      host.hidden = true;
      document.body.append(host);
      const handle = lagoonGuest.start(host, {
        html: '<style>' + rules + '</style><div>' + elements + '</div>' +
          '<script>setInterval(() => {}, 33)</script>',
        onError: reason => messages.errors.push(reason),
      });
      handle.pause();
      pausedGuests.push(handle);
    }
  });
  await orbitCanvas.click();
  const start = await page.evaluate(() => stepCount);
  await page.waitForTimeout(1300);
  const frames = await page.evaluate(() => stepCount) - start;
  assert.ok(frames >= 20 && frames <= 45, 'active worker delivered ' + frames + ' ticks in 1.3 seconds');
  assert.deepEqual(await elementColor(), [9, 21, 35, 255]);
  assert.deepEqual(await errors(page), []);
  await page.evaluate(() => {
    for (const handle of pausedGuests) handle.dispose();
    guest.dispose();
  });
});



