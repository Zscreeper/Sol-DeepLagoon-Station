// Run using the same PLAYWRIGHT_MODULE and Edge as the other Lagoon OS tests.
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage();
    await page.setContent('<html lang="ru"><body><p>Публикация</p></body></html>');
    await page.addStyleTag({ path: path.resolve(__dirname, '../../Resources/Camera/camera.css') });
    await page.addScriptTag({ path: path.resolve(__dirname, '../../Resources/Camera/artwork-credits.js') });
    const details = await page.evaluate(async () => {
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = 768;
      const jpeg = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg'));
      const work = '2a1316bd-a6a7-45e8-8687-ea763160db34';
      const original = { Work: work, Hash: 'A'.repeat(64), Title: 'Море <img src=x>', Author: 'Алиса', Montage: true };
      const other = { Work: work, Hash: 'B'.repeat(64), Title: 'Утро', Author: 'Андрей' };
      function attach(items) {
        const payload = new TextEncoder().encode('DLART1' + JSON.stringify(items));
        const size = payload.length + 2;
        const marker = new Uint8Array([255, 239, size >> 8, size & 255]);
        return new Blob([jpeg.slice(0, 2), marker, payload, jpeg.slice(2)], { type: 'image/jpeg' });
      }

      async function display(css, blob, tag = 'img', pending = window.lagoonReadArtwork(blob)) {
        const host = document.createElement('div');
        host.className = css;
        const image = document.createElement(tag);
        host.append(image);
        document.body.append(host);
        await window.lagoonPresentArtwork(image, URL.createObjectURL(blob), pending);
        if (image.src && tag === 'img') await image.decode();
        return image;
      }

      const picture = attach([original, other]);
      const cached = window.lagoonReadArtwork(picture);
      const full = await display('tw-full-photo', picture, 'img', cached);
      const dimensions = [full.naturalWidth, full.naturalHeight];
      const caption = document.querySelector('.lagoon-art-credit').textContent;
      const label = await window.lagoonArtCredits(picture);
      const plain = await display('cn-photo', jpeg);
      canvas.width = 640;
      canvas.height = 360;
      const camera = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg'));
      const imported = new Blob([camera.slice(0, 2), new Uint8Array([255, 239, 0, 8]), 'DLEXT1', camera.slice(2)],
        { type: 'image/jpeg' });
      const external = await display('dc-site', imported);
      const legacy = await display('os-style-preview', jpeg);
      const rendering = [plain, external, legacy].map(img => getComputedStyle(img).imageRendering);
      await window.lagoonPresentArtwork(external, URL.createObjectURL(camera), window.lagoonReadArtwork(camera));
      await external.decode();
      rendering.push(getComputedStyle(external).imageRendering);
      await window.lagoonPresentArtwork(external, URL.createObjectURL(imported), window.lagoonReadArtwork(imported));
      rendering.push(getComputedStyle(external).imageRendering);
      const next = await display('cn-photo', attach([other]));
      const preview = await display('dc-attachments', picture);
      const avatar = await display('dc-avatar', picture);
      const poster = await display('dt-player', picture, 'video');
      const count = document.querySelectorAll('img[src=x]').length;
      const before = !!poster.poster && !!avatar.src && !!preview.src && !!full.src;
      const key = work + ':' + original.Hash;
      let event = '';
      window.addEventListener('lagoon-art-hidden', ev => { event = ev.detail; });
      window.lagoonHideArt(key);
      const stale = await display('tw-full-photo', picture, 'img', cached);
      const corrupt = await display('br-media', attach([{ Work: work }]));
      return {
        label, caption, dimensions, rendering, before, count, event: event === key,
        retained: !!plain.src && !!next.src && document.body.textContent.includes('Публикация'),
        hidden: !full.src && !poster.poster && !preview.src && !avatar.src && !stale.src && !corrupt.src,
        credits: Array.from(document.querySelectorAll('.lagoon-art-credit'), x => x.textContent),
        plain: await window.lagoonArtCredits(jpeg),
      };
    });
    assert.deepEqual(details.dimensions, [768, 768]);
    assert.deepEqual(details.rendering, ['pixelated', 'auto', 'auto', 'pixelated', 'auto']);
    assert.equal(details.before, true);
    assert.equal(details.count, 0);
    assert.equal(details.plain, '');
    assert.equal(details.label, 'Коллаж · «Море <img src=x>» — Алиса\n«Утро» — Андрей');
    assert.equal(details.caption, details.label);
    assert.deepEqual(details.credits, ['«Утро» — Андрей']);
    assert.ok(details.event && details.retained && details.hidden);
    console.log('PASS: native-size artwork, gallery and site credits, montage, revocation and cached images.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
