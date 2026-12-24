// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs/promises');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://lagoon-test.invalid';
const photo = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR1cAAAAASUVORK5CYII=', 'base64');
let segments;
const channel = { id: 8, login: 'keel', display: 'Keel Station', bio: 'Broadcasts from the dock',
  followers: 12, following: false, own: false };
const clip = { id: 7, title: 'Dock camera', text: 'Approach to station', thumb: true, author: channel,
  duration_ms: 2000, views: 10, likes: 3, dislikes: 0, reaction: '', version: 37 };
const live = { ...clip, id: 9, title: 'Cargo live', live: true };
const auth = { ok: true, login: 'viewer', account_id: 3, secure: true };
const state = {
  computer: true, laptop: true, online: true, battery: 78, capacity: 134217728,
  used: 0, paired: false, source: [], files: [], capture: 0, recording: false, uploading: false,
  streamLinked: true, streamMounted: true, streamReady: true, streamTitle: 'Cargo live',
};

async function encodeFixtures(browser) {
  const page = await browser.newPage();
  await page.route('**/*', route => route.fulfill({ contentType: 'text/html',
    body: '<!doctype html><canvas id="viewfinder"></canvas>' }));
  await page.goto(origin);
  const script = await fs.readFile(path.join(resources, 'camera-codec.js'), 'utf8');
  // Use the production WebM muxer and encoder options with synthetic pictures and audio.
  await page.addScriptTag({ content: script.replace('  window.cameraCodec =',
    '  window.muxFixture = { makeWebm, videoConfig, audioConfig, fps, width, height, sampleRate };\n  window.cameraCodec =') });
  const fixtures = await page.evaluate(async () => {
    const { makeWebm, videoConfig, audioConfig, fps, width, height, sampleRate } = window.muxFixture;
    const canvas = new OffscreenCanvas(width, height);
    const context = canvas.getContext('2d');
    const files = [];
    for (const color of ['red', 'green', 'blue', 'purple']) {
      const session = { chunks: [], dueMs: 2000 };
      let failed;
      const error = value => { failed = value; };
      function output(track, chunk) {
        const bytes = new Uint8Array(chunk.byteLength);
        chunk.copyTo(bytes);
        session.chunks.push({ track, bytes, key: chunk.type === 'key', ms: Math.round(chunk.timestamp / 1000),
          duration: chunk.duration });
      }
      const video = new VideoEncoder({ output: chunk => output(1, chunk), error });
      const audio = new AudioEncoder({ output(chunk, metadata) {
        if (metadata?.decoderConfig?.description) session.opusHead = new Uint8Array(metadata.decoderConfig.description);
        output(2, chunk);
      }, error });
      video.configure(videoConfig);
      audio.configure(audioConfig);
      context.fillStyle = color;
      context.fillRect(0, 0, width, height);
      for (let i = 0; i < fps * 2; i++) {
        const frame = new VideoFrame(canvas, { timestamp: Math.round(i * 1e6 / fps) });
        video.encode(frame, { keyFrame: i === 0 });
        frame.close();
      }
      const packet = sampleRate / 50;
      for (let i = 0; i < 100; i++) {
        const samples = Float32Array.from({ length: packet }, (_, j) =>
          Math.sin((i * packet + j) * 2 * Math.PI * 440 / sampleRate) / 10);
        const audioData = new AudioData({ format: 'f32-planar', sampleRate, numberOfFrames: packet, numberOfChannels: 1,
          timestamp: i * 20000, data: samples });
        audio.encode(audioData);
        audioData.close();
      }
      await Promise.all([video.flush(), audio.flush()]);
      video.close();
      audio.close();
      if (failed) throw failed;
      files.push(Array.from(new Uint8Array(await makeWebm(session).arrayBuffer())));
    }
    return files;
  });
  await page.close();
  return fixtures.map(bytes => Buffer.from(bytes));
}

async function fixture(browser, options, admin = false) {
  const page = await browser.newPage(options);
  const errors = [];
  const commands = [];
  const requests = [];
  const transfers = new Map();
  let nextTransfer = 1;
  let framesReceived = 0;
  let reacted = false;
  let liveStatus = 'ok';
  let setupIssue = 'frame';
  page.setDefaultTimeout(7500);
  page.on('pageerror', error => errors.push(error.message));
  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    assert.equal(url.origin, origin);
    if (url.pathname === '/cmd') {
      commands.push(url.search.slice(1));
      await route.fulfill({ body: '1' });
      if (url.search.startsWith('?done.7000.'))
        await page.evaluate(() => window.deepTube.frame(7000, true));
      return;
    }
    if (url.pathname === '/put') {
      const [id, offset, total, encoded] = url.search.slice(1).split('.');
      assert.equal(id, '7000');
      // Node accepts unpadded input; the in-game C# CameraBridge does not.
      assert.equal(encoded.length % 4, 0, 'JPEG chunk must include Base64 padding');
      framesReceived += Buffer.from(encoded, 'base64url').length;
      assert(framesReceived <= Number(total));
      await route.fulfill({ status: 204 });
      await page.evaluate(ack => window.camera.ack(ack), ['ack', id, offset, 1].join('.'));
      return;
    }
    if (url.pathname.startsWith('/web-site.')) {
      const request = JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url').toString('utf8'));
      requests.push(request);
      await route.fulfill({ status: 204 });
      const { action, target, after, id } = request;
      if (action === 'media') {
        let data = photo;
        let status = 'ok';
        let seq = 0;
        if (target === 'segment') {
          seq = after + 1;
          data = segments[after];
          status = liveStatus === 'ok' ? data ? 'ok' : 'wait' : liveStatus;
        } else if (target === 'video' || target === 'gallery' && id === 123) data = segments[0];
        if (target === 'video' && id === 7 && !admin) {
          await page.evaluate(id => window.deepTube.progress(id, 45), request.request);
          const progress = page.locator('.dt-player-status');
          if (await progress.count()) assert.equal(await progress.first().textContent(), '45%');
        }
        const transfer = status === 'ok' ? nextTransfer++ : 0;
        if (transfer) transfers.set(transfer, { data, type: data === photo ? 'image/png' : 'video/webm' });
        await page.evaluate(args => window.deepTube.media(...args), [request.request, transfer, seq, status]);
        return;
      }
      let response = { ...auth };
      if (action === 'watch') response = { ...auth, video: id === 9 ? live : { ...clip, reaction: reacted ? 'like' : '' }, rows: [] };
      if (action === 'page') response = { ...auth, rows: target === 'live' ? [live] : [clip], unread: 2,
        ...(target === 'search' ? { channels: [channel] } : {}) };
      if (action === 'channel') response = { ...auth, channel, rows: [clip] };
      if (action === 'react') reacted = true;
      if (action === 'gallery') response = { ...auth, ready: !setupIssue, issue: setupIssue, active_id: 0,
        stream_title: state.streamTitle,
        rows: [{ id: 123, video: true, size: segments[0].length, ms: 2000, camera: true },
          { id: 124, video: false, size: photo.length, ms: 0, camera: false }] };
      if (action === 'frame') response.grant = 7000;
      if (action === 'start') response.id = 9;
      if (action === 'publish') response.id = 7;
      if (action === 'videos') response.rows = [
        { ...clip, login: 'keel', actor_name: 'Dockhand', actor_uid: 'test-actor' },
        { ...clip, id: 8, deleted: true, available: true, login: 'keel', title: 'Archived evidence' },
      ];
      if (action === 'streams') response.rows = [{ ...live, login: 'keel', actor_name: 'Dockhand' }];
      if (action === 'notifications') response.rows = [{ id: 1, kind: 'video', author: channel, video_id: 7, read: false }];
      await page.evaluate(args => window.lagoonSites.reply(...args), [request.request, response]);
      return;
    }
    if (url.pathname === '/tube-media') {
      const id = Number(url.searchParams.get('id'));
      const payload = transfers.get(id);
      assert(payload && transfers.delete(id));
      return route.fulfill({ contentType: payload.type, body: payload.data });
    }
    if (/^\/[a-z-]+\.(?:html|css|js)$/.test(url.pathname))
      return route.fulfill({ path: path.join(resources, url.pathname.slice(1)) });
    return route.abort();
  });
  await page.goto(origin + '/index.html');
  if (admin) await page.evaluate(() => window.lagoonBrowser.admin('en'));
  else await page.evaluate(state => {
    document.documentElement.lang = 'en';
    window.camera.state(state);
    window.lagoonNetwork(true);
  }, state);
  return { page, errors, requests, commands, setup: issue => { setupIssue = issue; }, signal: value => { liveStatus = value; }, uploaded: () => framesReceived };
}

async function go(page, address) {
  const field = page.locator('.lb-address input');
  await field.fill(address);
  await field.press('Enter');
}

async function submit(page, action, selector) {
  const command = page.waitForRequest(request => {
    const url = new URL(request.url());
    if (!url.pathname.startsWith('/web-site.')) return false;
    return JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url')).action === action;
  });
  await page.locator(selector).click();
  const url = new URL((await command).url());
  return JSON.parse(Buffer.from(url.pathname.slice('/web-site.'.length), 'base64url'));
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    segments = await encodeFixtures(browser);
    const user = await fixture(browser, { viewport: { width: 860, height: 640 } });
    const { page } = user;
    const encoded = await page.evaluate(() => [1, 2, 3, 98303, 98304].map(n =>
      window.camera.encodeChunk(new Uint8Array(n).fill(255))));
    assert.deepEqual(encoded, [1, 2, 3, 98303, 98304].map(n =>
      Buffer.alloc(n, 255).toString('base64').replaceAll('/', '_')));
    await page.locator('#shortcuts [data-open=deeptube]').click();
    const cover = page.locator('.dt-poster img[src^="blob:"]').first();
    assert.equal(await cover.evaluate(img => getComputedStyle(img).imageRendering), 'pixelated');
    await page.locator('.dt-card-title').filter({ hasText: clip.title }).click();
    const vod = page.locator('.dt-player video');
    await page.waitForFunction(() => document.querySelector('.dt-player video')?.readyState >= 2);
    assert(await vod.evaluate(video => video.duration > 1.8));
    await page.locator('.dt-player video[poster]').waitFor();
    assert.equal(await vod.evaluate(video => getComputedStyle(video).imageRendering), 'pixelated');
    await vod.evaluate(video => { video.muted = true; return video.play(); });
    await page.waitForFunction(() => document.querySelector('.dt-player video').currentTime > 0.4);
    assert.equal(await vod.evaluate(video => getComputedStyle(video).imageRendering), 'auto');
    await vod.evaluate(video => { video.pause(); video.currentTime = 1.2; });
    await page.locator('[data-site-action=tube-like]').click();
    await page.waitForFunction(() => document.querySelector('[data-site-action=tube-like]').getAttribute('aria-pressed') === 'true');
    assert(await vod.evaluate(video => video.currentTime >= 1.19), 'A reaction must not reset playback');
    await page.locator('[data-site-action=tube-expand]').click();
    const expanded = page.locator('.dt-expanded:modal');
    assert.equal(await expanded.count(), 1);
    assert((await expanded.boundingBox()).width > 800);
    await page.keyboard.press('Escape');
    assert.equal(await page.locator('.dt-expanded').count(), 0);
    await vod.evaluate(video => {
      video.currentTime = 0;
      return video.play();
    });
    await page.waitForFunction(() => document.querySelector('.dt-player video').currentTime > 1.5);
    assert(user.requests.some(request => request.action === 'viewed' && request.id === 7));

    await go(page, 'deeptube.dl/search?q=keel');
    await page.locator('.dt-channel').getByText(channel.display).waitFor();
    await page.evaluate(() => window.deepTube.badge(2));
    await page.locator('#deeptube-notices').click();
    await page.locator('.dt-notice').getByText('published a video').waitFor();
    await submit(page, 'mark_read', '[data-site-action=tube-mark-read]');

    await go(page, 'deeptube.dl/studio');
    await page.locator('[data-site-action=tube-video-file]').click();
    await page.locator('[data-site-action=tube-file-123]').click();
    await page.locator('[data-site-action=tube-cover-frame]').click();
    await page.locator('[data-site-action=tube-frame-use]:enabled').click();
    await page.waitForFunction(() => !document.querySelector('.dt-dialog[open]'));
    assert(user.uploaded() > 0, 'JPEG frame must reach the camera upload bridge');
    await page.locator('.dt-studio-card').first().getByLabel('Title').fill('Browser test publication');
    await page.locator('[data-site-action=tube-publish]').click();
    await page.locator('.dt-player video').waitFor();
    assert(user.requests.some(request => request.action === 'publish' && request.file === 123 && request.cover === -2));

    await go(page, 'deeptube.dl/studio');
    const studio = page.locator('.dt-live-setup');
    const start = studio.locator('[data-site-action=tube-start]');
    await studio.getByText(/Frame broadcast/).waitFor();
    assert(await start.isDisabled());
    await studio.getByLabel('Title').fill('My live title');
    await studio.getByLabel('Description').fill('Keep the typed description');
    await studio.locator('[data-site-action=tube-cover-photo]').click();
    await page.locator('[data-site-action=tube-file-124]').click();
    await page.evaluate(state => window.camera.state({ ...state, streamReady: false, streamIssue: 'power' }), state);
    await studio.getByText(/depleted camera battery/).waitFor();
    assert.match(await page.locator('#stream-state').textContent(), /depleted camera battery/);
    user.setup('frame');
    await page.locator('[data-site-action=tube-check-camera]').click();
    await studio.getByText(/Frame broadcast/).waitFor();
    assert(await start.isDisabled());
    user.setup('');
    await page.locator('[data-site-action=tube-check-camera]').click();
    await studio.getByText('The camera is ready to go live.').waitFor();
    assert.equal(await studio.getByLabel('Title').inputValue(), 'My live title');
    assert.equal(await studio.getByLabel('Description').inputValue(), 'Keep the typed description');
    await start.click();
    await page.locator('.dt-player video').waitFor();
    assert(user.requests.some(r => r.action === 'start' && r.cover === 124 &&
      r.title === 'My live title' && r.text === 'Keep the typed description'));
    await page.waitForFunction(() => {
      const video = document.querySelector('.dt-player video');
      return video?.currentTime > 4.2 && video.getVideoPlaybackQuality().totalVideoFrames > 50;
    }, undefined, { timeout: 13000 }).catch(async error => {
      const state = await page.locator('.dt-player video').evaluate(video => ({
        time: video.currentTime, paused: video.paused, ready: video.readyState,
        error: video.error?.message, range: Array.from({ length: video.buffered.length },
          (_, i) => [video.buffered.start(i), video.buffered.end(i)]),
      }));
      throw new Error(JSON.stringify({ state, requests: user.requests.filter(row => row.target === 'segment'),
        errors: user.errors }), { cause: error });
    });
    assert(user.requests.filter(request => request.target === 'segment' && request.after > 0).length >= 3);
    const ranges = await page.locator('.dt-player video').evaluate(video => Array.from(
      { length: video.buffered.length }, (_, i) => [video.buffered.start(i), video.buffered.end(i)]));
    assert.equal(ranges.length, 1, JSON.stringify(ranges));
    assert(ranges[0][1] > 6, JSON.stringify(ranges));
    await page.locator('.dt-composer textarea').fill('Ready on deck');
    const comment = await submit(page, 'comment', '[data-site-action=tube-send-comment]');
    assert.equal(comment.id, 9);
    user.signal('signal');
    await page.locator('.dt-player-status').getByText('No signal').waitFor();
    user.signal('ended');
    await page.locator('.dt-player-status').getByText('Stream ended').waitFor();
    assert.equal(await page.locator('.dt-composer textarea').count(), 0);

    await page.setViewportSize({ width: 400, height: 580 });
    await go(page, 'deeptube.dl');
    await page.locator('.dt-card-title').waitFor();
    assert(await page.locator('.lb-page').evaluate(element => element.scrollWidth <= element.clientWidth + 1));
    assert.deepEqual(user.errors, []);
    await page.unrouteAll({ behavior: 'wait' });
    await page.close();

    const moderator = await fixture(browser, { viewport: { width: 620, height: 580 } }, true);
    await go(moderator.page, 'deeptube.dl/moderate/videos');
    await moderator.page.getByText('Dockhand', { exact: false }).waitFor();
    const previews = moderator.page.locator('[data-site-action=tube-watch-admin]');
    assert.equal(await previews.count(), 2);
    await previews.last().click();
    await moderator.page.waitForFunction(() => document.querySelector('.dt-dialog video')?.readyState >= 2);
    await moderator.page.locator('[data-site-action=tube-close-dialog]').click();
    await moderator.page.locator('[data-site-action=tube-hide-or-restore]').click();
    await moderator.page.getByLabel('Reason').fill('Evidence review');
    const removal = await submit(moderator.page, 'hide', '[data-site-action=tube-confirm]');
    assert.equal(removal.kind, 'video');
    assert.equal(removal.id, 7);
    assert.deepEqual(moderator.errors, []);
    await moderator.page.unrouteAll({ behavior: 'wait' });
    console.log('DeepTube browser playback, live append, publication, notifications, and moderation passed');
  } finally {
    await browser.close();
  }
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
