// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const root = path.resolve(__dirname, '../../Resources');
const tracks = ['Audio/Jukebox/constellations.ogg', 'Audio/_Mono/Jukebox/tanc_a_lelek.ogg'];

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage();
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.route('**/*', route => {
      const file = new URL(route.request().url()).pathname.slice(1);
      if (tracks.includes(file)) return route.fulfill({ path: path.join(root, file), contentType: 'audio/ogg' });
      return route.fulfill({ body: '<!doctype html><title>Music</title>', contentType: 'text/html' });
    });
    await page.goto('https://localhost/');
    await page.addScriptTag({ path: path.join(root, 'Camera/camera-music.js') });
    for (const track of tracks) {
      const result = await page.evaluate(async file => {
        const rate = 48000;
        const buffer = await (await fetch(file)).arrayBuffer();
        const reference = await new OfflineAudioContext(1, 1, rate).decodeAudioData(buffer.slice(0));
        const full = reference.getChannelData(0);
        let loads = 0;
        const music = window.createCameraMusic(async () => { loads++; return buffer; }, rate);
        const change = (id, ms, position, gain) => music.change({ id, ms, position, gain });
        const mix = (ms, size = 960) => {
          const samples = new Float32Array(size);
          music.mix(samples, ms * 48);
          return samples;
        };
        const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
        async function compare(ms, source, gain) {
          const start = source * rate;
          const until = performance.now() + 3000;
          let samples;
          do {
            await wait(10);
            samples = mix(ms, 4800);
          } while (!samples.some(x => Math.abs(x) > 0.00001) && performance.now() < until);
          // Independent full-file decode and streaming playback should agree
          // to within one 15 fps video frame, including after a seek.
          let peak = -1, lag;
          for (let shift = -3200; shift <= 3200; shift++) {
            let xx = 0, yy = 0, xy = 0;
            for (let i = 0; i < samples.length; i += 5) {
              const x = samples[i], y = full[start + i + shift] * gain;
              xx += x * x;
              yy += y * y;
              xy += x * y;
            }
            const score = 2 * xy / (xx + yy);
            if (score > peak) { peak = score; lag = shift; }
          }
          return { peak, lag };
        }
        change(1, 0, 27, 0.6);
        const first = await compare(0, 27, 0.6);
        change(1, 500, 27.5, 0.22);
        const gain = await compare(1000, 28, 0.22);
        // Feed packets across the prefetch boundary at an accelerated cadence.
        for (let ms = 1100; ms < 6000; ms += 20) {
          mix(ms);
          if (ms % 200 === 0) await wait(10);
        }
        const continued = await compare(6000, 33, 0.22);
        change(0, 6120, 0, 0);
        const paused = mix(6120).every(x => x === 0);
        change(1, 6500, 52, 0.5);
        const seek = await compare(6500, 52, 0.5);
        music.close();
        return { first, gain, continued, seek, paused, closed: mix(6800).every(x => x === 0), loads };
      }, track);
      console.log(track, result);
      assert.equal(result.loads, 1);
      assert.ok(result.paused && result.closed);
      for (const sample of [result.first, result.gain, result.continued, result.seek])
        assert.ok(sample.peak > 0.93 && Math.abs(sample.lag) < 3200, JSON.stringify(sample));
    }
    assert.deepEqual(errors, []);
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
