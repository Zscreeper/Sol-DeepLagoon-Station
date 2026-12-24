// Set DEEPLAGOON_CAMERA_MINUTE_DIR to keep the fixtures for DigitalCameraMinuteTests.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage();
    await page.route('http://127.0.0.1/**', route => route.fulfill({ contentType: 'text/html',
      body: '<canvas id="viewfinder" width="640" height="360"></canvas>' }));
    await page.goto('http://127.0.0.1/');
    const source = fs.readFileSync(path.resolve(__dirname, '../../Resources/Camera/camera-codec.js'), 'utf8');
    // Replace GPU readback and the scheduler, keeping the real encoder, mixer and muxer.
    await page.addScriptTag({ content: source
      .replace('await decodeImage(session, slot)', 'await window.readFrame(slot)')
      .replace('  window.cameraCodec =', '  window.recorder = { beginVideo, pump, session: () => current };\n  window.cameraCodec =') });
    for (const [name, duration, tps] of [['short', 10000, 27.3], ['normal', 60000, 30],
      ['hand', 60000, 27.3], ['tripod', 60000, 22.5]]) {
      const encoded = await page.evaluate(async ({ duration, tps }) => {
        const canvas = new OffscreenCanvas(640, 360);
        const ctx = canvas.getContext('2d');
        window.readFrame = slot => {
          // Flash and tone share a game timestamp near the end of the recording.
          ctx.fillStyle = slot === (duration / 1000 - 1) * 15 ? '#ffffff' : '#242a31';
          ctx.fillRect(0, 0, 640, 360);
          ctx.fillStyle = '#ffffff';
          ctx.fillRect(slot % 600, 100, 40, 100);
          return canvas.transferToImageBitmap();
        };
        let wall = 0;
        Object.defineProperty(performance, 'now', { configurable: true, value: () => wall });
        window.createCameraMusic = () => ({ close() {}, mix(samples, start) {
          for (let i = 0; i < samples.length; i++) {
            const phase = start + i - (duration - 1000) * 48;
            if (phase >= 0 && phase < 3200) samples[i] = Math.sin(phase * Math.PI / 48) * 0.1;
          }
        } });
        let error, result;
        window.cameraFailure = message => { error = message; };
        window.cameraStop = () => { error = 'stopped before the server timer'; };
        window.cameraResult = blob => { result = blob; };
        const wait = () => new Promise(resolve => setTimeout(resolve, 0));
        await cameraCodec.start(true);
        const s = recorder.session();
        const frames = duration * 15 / 1000;
        // Skip the final readback and pause game ticks midway through the slow runs.
        for (let slot = 0; slot < frames - 1; slot++) {
          const ms = Math.floor(slot * 1000 / 15);
          wall = ms * 30 / tps + (tps < 30 && slot >= frames / 2 ? 3000 : 0);
          cameraCodec.event({ type: 'frame', slot, ms });
          await Promise.resolve();
          if (!slot) {
            clearTimeout(s.firstFrameTimeout);
            recorder.beginVideo(s);
            clearInterval(s.pulse);
          }
          recorder.pump(s);
          if (error) throw Error(error);
          if (s.nextFrame > slot + 1 || s.nextSample > (ms + 67) * 48) throw Error('encoder outran game ticks');
          for (let tries = 0; s.videoEncoder.encodeQueueSize >= 3 || s.audioEncoder.encodeQueueSize >= 4; tries++) {
            if (tries > 1000 || error) throw Error(error || 'encoder stalled');
            await wait();
          }
        }
        cameraCodec.stop(duration);
        for (let i = 0; i < 2000 && !result && !error; i++) {
          recorder.pump(s);
          await wait();
        }
        if (error || !result) throw Error(error || 'encoder did not finish');
        const reader = new FileReader();
        const data = new Promise(resolve => { reader.onload = () => resolve(reader.result.split(',')[1]); });
        reader.readAsDataURL(result);
        return data;
      }, { duration, tps });
      const file = Buffer.from(encoded, 'base64');
      const probe = JSON.parse(execFileSync('ffprobe', ['-v', 'error', '-count_frames',
        '-show_streams', '-show_format', '-of', 'json', 'pipe:0'], { input: file }));
      assert.equal(Number(probe.format.duration) * 1000, duration);
      assert.deepEqual(probe.streams.map(track => track.codec_name), ['vp8', 'opus']);
      assert.equal(Number(probe.streams[0].nb_read_frames), duration * 15 / 1000);
      const audio = execFileSync('ffmpeg', ['-v', 'error', '-i', 'pipe:0', '-vn', '-f', 's16le', '-'],
        { input: file, maxBuffer: 6000000 });
      assert.equal(audio.length, duration * 48 * 2);
      const video = execFileSync('ffmpeg', ['-v', 'error', '-i', 'pipe:0', '-an', '-vf', 'scale=1:1',
        '-pix_fmt', 'gray', '-f', 'rawvideo', '-'], { input: file });
      const flash = video.findIndex(level => level > 180);
      assert.equal(flash, (duration / 1000 - 1) * 15);
      let tone = 0;
      while (tone < audio.length / 2 && Math.abs(audio.readInt16LE(tone * 2)) < 400) tone++;
      assert.ok(Math.abs(tone / 48 - flash * 1000 / 15) < 20, 'tone and flash must stay synchronized');
      assert.ok(file.length <= 8 * 1024 * 1024);
      const dir = process.env.DEEPLAGOON_CAMERA_MINUTE_DIR;
      if (dir) {
        fs.mkdirSync(dir, { recursive: true });
        fs.writeFileSync(path.join(dir, name + '.webm'), file);
      }
      console.log(name, duration, 'ms', tps, 'TPS', file.length, 'bytes');
    }
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
