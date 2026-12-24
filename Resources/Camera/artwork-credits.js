// Read only the bounded DLART1 and DLEXT1 markers written by Station. No user markup,
// external requests or EXIF data enter the gallery or the site document.
(() => {
  'use strict';
  const hidden = new Set();
  const shown = new WeakMap();
  const labels = new WeakMap();
  // Imported images have no credits. Keep their origin through the existing media cache.
  const imported = Object.freeze([]);

  async function read(blob) {
    if (!blob || blob.size < 13) return [];
    const prefix = new Uint8Array(await blob.slice(0, 12).arrayBuffer());
    if (prefix[0] !== 255 || prefix[1] !== 216 || prefix[2] !== 255 || prefix[3] !== 239) return [];
    const marker = String.fromCharCode(...prefix.slice(6));
    const end = 4 + prefix[4] * 256 + prefix[5];
    if (marker === 'DLEXT1' && end === 12) return imported;
    if (marker !== 'DLART1') return [];
    if (end <= 12 || end >= blob.size) throw new Error('Invalid artwork');
    const data = JSON.parse(await blob.slice(12, end).text());
    if (!Array.isArray(data) || !data.length || data.length > 16) throw new Error('Invalid credits');
    return data.map(item => {
      if (!/^[0-9a-f-]{36}$/i.test(item.Work) || !/^[0-9a-f]{64}$/i.test(item.Hash) ||
          typeof item.Title !== 'string' || typeof item.Author !== 'string') throw new Error('Invalid source');
      return { montage: item.Montage === true, key: item.Work.toLowerCase() + ':' + item.Hash.toUpperCase(),
        label: [item.Title && '«' + item.Title + '»', item.Author].filter(Boolean).join(' — ') };
    });
  }
  const unavailable = items => items.some(item => hidden.has(item.key));
  function signature(items) {
    const label = items.map(item => item.label).join('\n');
    if (!items.some(item => item.montage)) return label;
    return (document.documentElement.lang === 'en' ? 'Collage · ' : 'Коллаж · ') + label;
  }

  function clear(image) {
    labels.get(image)?.remove();
    labels.delete(image);
    shown.delete(image);
    image.removeAttribute('data-artwork');
    image.removeAttribute('title');
    image.removeAttribute(image.tagName === 'VIDEO' ? 'poster' : 'src');
  }

  window.lagoonArtCredits = async blob => {
    const items = await read(blob);
    return unavailable(items) ? '' : signature(items);
  };

  // Cache only the small parsed marker alongside the existing bounded URL cache.
  window.lagoonReadArtwork = blob => read(blob).catch(() => null);
  window.lagoonPresentArtwork = async (image, url, pending) => {
    const ticket = {};
    shown.set(image, ticket);
    const items = await pending;
    if (shown.get(image) !== ticket) return;
    if (items === null || (items && unavailable(items))) {
      clear(image);
      return;
    }
    const poster = image.tagName === 'VIDEO';
    if (poster) image.poster = url;
    else {
      image.classList.toggle('lagoon-game-photo', items !== imported);
      // Older chat uploads and wallpapers lack DLEXT1. Only camera frames and
      // their thumbnails can be uncredited game photos on these surfaces.
      if (items !== imported && !items?.length &&
          image.closest('.dc-site, .dc-admin, .dc-admin-dialog, #os-personal-image, .os-style-preview')) {
        image.addEventListener('load', () => {
          if (shown.get(image) !== ticket) return;
          const { naturalWidth: w, naturalHeight: h } = image;
          image.classList.toggle('lagoon-game-photo', w === 640 && h === 360 || w === 240 && h === 135);
        }, { once: true });
      }
      image.src = url;
    }
    if (!items?.length) return;
    const label = signature(items);
    ticket.items = items;
    image.dataset.artwork = 'true';
    image.title = label;
    // Keep compact controls and cropped avatars intact. Full views, article
    // photos and video detail pages have space for a readable attribution.
    const group = image.closest('.dt-player, .tw-cover, .dt-banner, .dt-channel-full .dt-channel-summary, ' +
      '.tw-profile > .tw-author, .dc-detail > .dc-avatar, .br-media, .dc-attachments, .tw-photos:not(.tw-gallery):not(.tw-composer *)');
    const full = image.closest('.tw-full-photo, .cn-photo') ||
      image.matches('.dc-full-photo, .br-full, .tw-admin-full');
    if (!group && !full) return;
    const caption = document.createElement('small');
    caption.className = 'lagoon-art-credit';
    caption.textContent = label;
    (group || image).after(caption);
    labels.set(image, caption);
  };
  window.lagoonHideArt = key => {
    hidden.add(key);
    for (const image of document.querySelectorAll('[data-artwork]')) {
      const current = shown.get(image)?.items;
      if (current && unavailable(current)) clear(image);
    }
    window.dispatchEvent(new CustomEvent('lagoon-art-hidden', { detail: key }));
  };
})();
