// Run with PLAYWRIGHT_MODULE pointing at playwright or playwright-core.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

const root = path.resolve(__dirname, '../../Resources/Camera');
const width = 640;
const height = 360;
const fps = 15;
const longRun = process.env.TUBE_LONG_RUN === '1';

function bmp(level) {
  const bytes = Buffer.alloc(54 + width * height * 3, level);
  bytes.fill(0, 0, 54);
  bytes.write('BM');
  bytes.writeUInt32LE(bytes.length, 2);
  bytes.writeUInt32LE(54, 10);
  bytes.writeUInt32LE(40, 14);
  bytes.writeUInt32LE(width, 18);
  bytes.writeUInt32LE(height, 22);
  bytes.writeUInt16LE(1, 26);
  bytes.writeUInt16LE(24, 28);
  bytes.writeUInt32LE(width * height * 3, 34);
  return bytes;
}

function checkCaptions(file) {
  // Inspect the encoded WebM, including the cut back to the clean fast path.
  const plane = width * height;
  const pixels = execFileSync('ffmpeg', ['-v', 'error', '-i', file, '-an', '-pix_fmt', 'gray',
    '-f', 'rawvideo', '-'], { maxBuffer: plane * 32 });
  const contrast = (frame, left, right) => {
    let count = 0;
    for (let y = 121; y < 143; y++) {
      const start = frame * plane + y * width;
      for (let x = left; x < right; x++)
        if (Math.abs(pixels[start + x] - pixels[start + 32]) > 50) count++;
    }
    return count;
  };
  assert.ok(contrast(2, 100, 530) < 20, 'clean frame before speech');
  assert.ok(contrast(8, 345, 460) > 60, 'speech over the first position');
  assert.ok(contrast(21, 145, 260) > 60, 'speech followed the speaker across the recording');
  assert.ok(contrast(21, 345, 460) < 20, 'no static copy at the old position');
  assert.ok(contrast(29, 100, 530) < 20, 'clean frame after speech');
}

function checkSegment(file, pressure) {
  const metadata = JSON.parse(execFileSync('ffprobe', [
    '-v', 'error', '-show_format', '-show_streams', '-show_frames', '-of', 'json', file,
  ], { encoding: 'utf8' }));
  assert.equal(Number(metadata.format.duration), 2);
  assert.deepEqual(metadata.streams.map(track => track.codec_name), ['vp8', 'opus']);
  const frames = metadata.frames.filter(frame => frame.media_type === 'video');
  assert.equal(frames.length, 30);
  assert.equal(frames[0].key_frame, 1);
  assert.equal(frames[0].width, width);
  assert.equal(frames[0].height, height);
  const pcm = execFileSync('ffmpeg', ['-v', 'error', '-i', file, '-vn', '-f', 's16le', '-']);
  let peak = 0;
  let alternatePeak = 0;
  let musicPeak = 0;
  let first = -1;
  for (let sample = 0; sample < pcm.length / 2; sample++) {
    const value = Math.abs(pcm.readInt16LE(2 * sample));
    if (value > 400 && first === -1) first = sample;
    if (sample >= 39000 && sample < 43000) alternatePeak = Math.max(alternatePeak, value);
    if (sample >= 55000 && sample < 76000) musicPeak = Math.max(musicPeak, value);
    peak = Math.max(peak, value);
  }
  assert.ok(peak > 1000, 'contains the speech cue');
  if (pressure) {
    assert.ok(alternatePeak > 1000, 'contains the second speech cue');
    assert.ok(musicPeak > 300, 'contains the jukebox audio');
  }
  assert.ok(first > 22000 && first < 26000, `speech cue at ${first / 48} ms`);
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'deep-tube-source-'));
  try {
    const page = await browser.newPage();
    const errors = [];
    const segments = [];
    page.on('pageerror', error => errors.push(error.message));
    const bright = bmp(200);
    const dark = bmp(20);
    const source = fs.readFileSync(path.join(root, 'camera-codec.js'), 'utf8');
    const audio = execFileSync('ffmpeg', ['-v', 'error', '-f', 'lavfi', '-i',
      'sine=frequency=1060:sample_rate=48000:duration=0.135', '-c:a', 'libvorbis', '-f', 'ogg', '-']);
    const alternate = execFileSync('ffmpeg', ['-v', 'error', '-f', 'lavfi', '-i',
      'sine=frequency=550:sample_rate=48000:duration=0.135', '-c:a', 'libvorbis', '-f', 'ogg', '-']);
    const music = fs.readFileSync(path.resolve(root, '../Audio/Jukebox/constellations.ogg'));
    await page.route('http://127.0.0.1/**', async route => {
      const url = new URL(route.request().url());
      if (url.pathname === '/frame.bmp') {
        const frame = Number(url.searchParams.get('t').split('.')[0]);
        if (longRun && (frame % 181 === 11 || frame % 181 === 12))
          await new Promise(resolve => setTimeout(resolve, 780));
        return route.fulfill({ contentType: 'image/bmp', body: frame % 2 ? bright : dark }).catch(() => {});
      }
      if (url.pathname === '/sound.ogg') {
        const id = Number(url.searchParams.get('id'));
        return route.fulfill({ contentType: 'audio/ogg', body: id === 1000 ? music : id === 2 ? alternate : audio });
      }
      return route.fulfill({ contentType: 'text/html',
        body: '<!doctype html><canvas id="viewfinder" width="640" height="360"></canvas>' });
    });
    await page.goto('http://127.0.0.1/');
    await page.addScriptTag({ path: path.join(root, 'camera-music.js') });
    const monitored = source
      .replace('    current = null;', '    current = null; window.tubeStats.closed++;')
      .replace('      session.assets.delete(id);', '      session.assets.delete(id); window.tubeStats.evicted++;')
      .replace('    if (session.sealing) return;', `
        const values = {
          frames: session.frames.length, fetchingFrames: session.frameLoads, completed: session.consumed.length,
          assets: session.assets.size, pcm: session.pcmSamples, notes: session.notes.length,
          fetchingAudio: session.audioLoads, soundRequests: session.soundRequests, popups: session.captions.length,
          videoQueue: session.videoEncoder.encodeQueueSize, audioQueue: session.audioEncoder.encodeQueueSize,
          bytes: session.bytes, chunks: session.chunks.length, timestamp: session.newestAnnouncedMs,
        };
        for (const [key, count] of Object.entries(values))
          window.tubeStats.peaks[key] = Math.max(window.tubeStats.peaks[key] || 0, count);
        if (session.sealing) return;
      `);
    await page.addScriptTag({ content: longRun ? monitored : source });
    await page.exposeFunction('saveSegment', bytes => {
      const file = path.join(dir, `part-${segments.length}.webm`);
      fs.writeFileSync(file, Buffer.from(bytes));
      segments.push(file);
    });
    const stats = await page.evaluate(async ({ fps, longRun }) => {
      const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
      window.tubeStats = { peaks: {}, closed: 0, evicted: 0 };
      const makeBitmap = window.createImageBitmap.bind(window);
      const closeBitmap = ImageBitmap.prototype.close;
      const liveBitmaps = new Set();
      window.createImageBitmap = async (...args) => {
        const picture = await makeBitmap(...args);
        liveBitmaps.add(picture);
        return picture;
      };
      ImageBitmap.prototype.close = function () {
        liveBitmaps.delete(this);
        closeBitmap.call(this);
      };
      window.cameraFailure = message => { throw Error(message); };
      window.cameraResult = async blob => window.saveSegment([...new Uint8Array(await blob.arrayBuffer())]);

      async function run(frames, pressure) {
        window.cameraCodec.start(true, true);
        const start = performance.now();
        for (let slot = 0; slot < frames; slot++) {
          const ms = slot * 1000 / fps;
          const base = 2000 * Math.floor(slot / 30);
          await delay(Math.max(0, start + ms - performance.now()));
          const captions = (pressure && slot % 15 >= 5 || !longRun && slot >= 35 && slot < 58)
            ? [{ text: 'Camera event', emote: true, x: 120 + slot % 45 * 6, y: 120, w: 132, h: 24, until: ms + 2500 }] : [];
          window.cameraCodec.event({ type: 'frame', slot: slot + 1, ms, captions });
          if (slot % 30 === 7)
            window.cameraCodec.event({ type: 'sound', id: 1, gain: 1,
              notes: [{ ms: base + 500, pitch: 1 }] });
          if (pressure && slot % 30 === 11)
            window.cameraCodec.event({ type: 'sound', id: 2, gain: 1,
              notes: [{ ms: base + 800, pitch: 1 }] });
          if (pressure && slot % 3 === 0)
            window.cameraCodec.event({ type: 'sound', id: 10 + slot / 3, gain: .5, notes: [] });
          if (pressure && slot % 30 === 15)
            window.cameraCodec.event({ type: 'music', id: 1000, gain: .2, ms: base + 1100, position: 27 });
          if (pressure && slot % 30 === 23)
            window.cameraCodec.event({ type: 'music', id: 0, gain: 0, ms: base + 1600, position: 0 });
        }
        await delay(350);
        window.cameraCodec.cancel();
        await delay(50);
        if (liveBitmaps.size) throw Error('Camera frames retained after stopping capture.');
      }

      await run(longRun ? 69 * fps : 100, longRun);
      if (longRun) {
        const before = window.tubeStats.closed;
        // A fresh generation starts at timestamp zero after an interrupted source.
        await run(43, false);
        if (window.tubeStats.closed !== before + 1) throw Error('New codec did not close');
      }
      return window.tubeStats;
    }, { fps, longRun });
    assert.deepEqual(errors, []);
    assert.equal(segments.length, longRun ? 35 : 3);
    segments.forEach((segment, index) => checkSegment(segment, longRun && index < 34));
    if (!longRun) checkCaptions(segments[1]);
    if (longRun) {
      const limits = { frames: 10, fetchingFrames: 8, completed: 8, assets: 128, pcm: 2 * 1024 * 1024,
        notes: 512, fetchingAudio: 3, soundRequests: 64, popups: 48, videoQueue: 3, audioQueue: 4,
        bytes: 512 * 1024, chunks: 131 };
      for (const [key, limit] of Object.entries(limits))
        assert.ok(stats.peaks[key] <= limit, `${key}: ${stats.peaks[key]} > ${limit}`);
      assert.ok(stats.peaks.timestamp > 68000);
      assert.ok(stats.evicted > 0, 'old sound entries must be reclaimed');
      assert.equal(stats.closed, 2);
      console.log('69-second capture and fresh generation:', stats);
    }
    console.log(`${segments.length} standalone two-second VP8/Opus segments passed decode and audio timing checks.`);
  } finally {
    await browser.close();
    fs.rmSync(dir, { recursive: true, force: true });
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
