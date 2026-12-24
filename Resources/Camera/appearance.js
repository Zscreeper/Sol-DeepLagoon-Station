// The desktop host starts this once per device UI. The visible page and its gallery
// can change independently of the character's saved appearance.
(() => {
  'use strict';
  const desktop = document.getElementById('desktop');
  const workspace = document.getElementById('workspace');
  const colors = ['#55d8c6', '#62aeff', '#bc94ff', '#f6bb61', '#f08fa9', '#8ddb85', '#dd8dff', '#ffd6a2',
    '#69ddd3', '#ed7f68', '#8ca8ef', '#e3b162', '#81cfa4', '#d2a9ce', '#66c4ed', '#a8d75f',
    '#ffab7b', '#e6d3ff', '#92aeb7', '#efa3d7', '#f5efb5', '#71a2ee', '#ffaa9d', '#bddde9'];
  const words = {
    ru: {
      backgrounds: ['Прилив', 'Закат', 'Полярная ночь', 'Риф', 'Свой фон'],
      accents: ['Бирюза', 'Волна', 'Сирень', 'Янтарь', 'Коралл', 'Листва', 'Орхидея', 'Персик', 'Морская пена', 'Киноварь',
        'Василёк', 'Латунь', 'Шалфей', 'Вереск', 'Лазурь', 'Лайм', 'Мандарин', 'Лаванда', 'Сланец', 'Фуксия', 'Ваниль', 'Кобальт', 'Лосось', 'Серебро'],
      windows: ['Обычные', 'Строгие', 'Скруглённые'], icons: ['Фирменные', 'Контур', 'Одноцветные'],
      background: 'Обои', accent: 'Цвет акцента', frame: 'Окна', iconsTitle: 'Значки', slot: 'Набор',
      default: 'Стандартный рабочий стол', preview: 'Предпросмотр', active: 'Текущий', empty: 'Пусто',
      motion: 'Живые обои', shuffle: 'Случайный фон при входе', apply: 'Применить',
      saved: 'Оформление сохранено', delete: 'Сбросить', confirm: 'Подтвердить сброс',
      gallery: 'Выбрать из галереи', camera: 'Камера', computer: 'Галерея', external: 'Из файла…',
      fileHint: 'PNG или JPEG до 256 КиБ и 1024 × 1024', retained: 'Сохранённое фото',
      personal: 'Оформление доступно на всех ваших устройствах.', loading: 'Загрузка…', retry: 'Повторить',
      quota: 'Хранилище обоев заполнено. Выберите встроенный фон.',
      missing: 'Изображение недоступно.', stale: 'Настройки изменились. Откройте их заново.',
      busy: 'Медиаканал занят. Повторите позже.', offline: 'Медиаканал отключён.',
      invalid_photo: 'Выберите PNG или JPEG до 256 КиБ и 1024 × 1024.',
      error: 'Не удалось загрузить оформление.', forbidden: 'Доступ к оформлению изменился.',
    },
    en: {
      backgrounds: ['Tide', 'Sunset', 'Polar night', 'Reef', 'Custom'],
      accents: ['Turquoise', 'Wave', 'Lilac', 'Amber', 'Coral', 'Leaf', 'Orchid', 'Peach', 'Seafoam', 'Vermilion',
        'Cornflower', 'Brass', 'Sage', 'Heather', 'Azure', 'Lime', 'Tangerine', 'Lavender', 'Slate', 'Fuchsia', 'Vanilla', 'Cobalt', 'Salmon', 'Silver'],
      windows: ['Classic', 'Square', 'Rounded'], icons: ['Original', 'Outline', 'Monochrome'],
      background: 'Wallpaper', accent: 'Accent color', frame: 'Windows', iconsTitle: 'Icons', slot: 'Preset',
      default: 'Standard desktop', preview: 'Preview', active: 'Active', empty: 'Empty',
      motion: 'Live wallpaper', shuffle: 'Random wallpaper on sign-in', apply: 'Apply',
      saved: 'Appearance saved', delete: 'Reset', confirm: 'Confirm reset',
      gallery: 'Choose from gallery', camera: 'Camera', computer: 'Gallery', external: 'From file…',
      fileHint: 'PNG or JPEG up to 256 KiB and 1024 × 1024', retained: 'Saved photo',
      personal: 'Your appearance is available on all your devices.', loading: 'Loading…', retry: 'Retry',
      quota: 'Wallpaper storage is full. Choose a built-in background.',
      missing: 'Image unavailable.', stale: 'Settings have changed. Reopen this panel.',
      busy: 'Media channel busy. Try again later.', offline: 'Media channel offline.',
      invalid_photo: 'Choose a PNG or JPEG up to 256 KiB and 1024 × 1024.',
      error: 'Unable to load appearance.', forbidden: 'Appearance access has changed.',
    },
  };
  const make = (parent, tag, cls, text) => {
    const node = document.createElement(tag);
    if (cls) node.className = cls;
    if (text) node.textContent = text;
    parent.append(node);
    return node;
  };
  const personal = make(workspace, 'img');
  personal.id = 'os-personal-image';
  personal.alt = '';
  personal.draggable = false;
  const scene = make(workspace, 'div', 'os-landscape');
  const shimmer = make(workspace, 'div', 'os-drift');
  shimmer.setAttribute('aria-hidden', 'true');
  const empty = slot => ({ Slot: slot, Background: 0, Accent: 0, Windows: 0, Icons: 0, Motion: false });
  let t = words.ru, host, device, started = false, open = false, tier = 0, secure = false, writable = true;
  let state, draft, shuffle, file, busy = false, message = '', epoch = 0, editor = 0, serial = 0;
  let appearanceOverrides;
  let liveImage, previewImage, visibleSlot, picker, preview;
  const pending = new Map();
  const saved = slot => state?.Presets.find(item => item.Slot === slot);
  const wait = ms => new Promise(resolve => setTimeout(resolve, ms));

  function reply(id, value) {
    if (!id && value.reset) { restart(); return; }
    const job = pending.get(id);
    if (!job) return;
    clearTimeout(job.timer);
    pending.delete(id);
    if (value.error) job.reject(new Error(value.error));
    else job.resolve(value);
  }

  function send(action, preset = empty(0), source = 0, random = false) {
    const id = ++serial;
    const values = [id, action, preset.Slot, preset.Background, preset.Accent, preset.Windows,
      preset.Icons, +preset.Motion, +random, source, state?.Version || 0];
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => reply(id, { error: 'busy' }), action === 2 ? 180000 : 12000);
      pending.set(id, { resolve, reject, timer });
      const xhr = new XMLHttpRequest();
      xhr.open('GET', 'cmd?style.' + values.join('.'));
      xhr.onerror = () => reply(id, { error: 'offline' });
      xhr.send();
    });
  }

  function image(id, transfer) {
    if (!pending.has(id)) return;
    if (transfer <= 0) { reply(id, { error: 'busy' }); return; }
    const xhr = new XMLHttpRequest();
    xhr.open('GET', 'site-image?id=' + transfer);
    xhr.responseType = 'blob';
    xhr.timeout = 8000;
    xhr.onload = () => reply(id, xhr.status === 200 && xhr.response?.size
      ? { blob: xhr.response } : { error: 'busy' });
    xhr.onerror = xhr.ontimeout = () => reply(id, { error: 'busy' });
    xhr.send();
  }

  // At most the current wallpaper and one trial picture are retained. The other
  // presets are metadata only. Site images share this bounded media transport.
  async function picture(slot, source, valid) {
    if (!secure) throw new Error('offline');
    for (let attempt = 0; valid(); attempt++) {
      try {
        const { blob } = await send(3, empty(slot), source);
        const credits = await window.lagoonReadArtwork(blob);
        if (!valid()) break;
        if (!credits) throw new Error('missing');
        return { url: URL.createObjectURL(blob), credits };
      } catch (ex) {
        if (ex.message !== 'busy' || attempt >= 3) throw ex;
        await wait(240 * (attempt + 1));
      }
    }
    throw new Error('cancelled');
  }

  function release(photo) {
    if (photo && photo !== liveImage && photo !== previewImage) URL.revokeObjectURL(photo.url);
  }
  function trial(next) {
    const old = previewImage;
    previewImage = next;
    release(old);
  }
  function background(index, photo, slot) {
    const old = liveImage;
    liveImage = photo;
    visibleSlot = slot;
    personal.removeAttribute('src');
    personal.removeAttribute('data-artwork');
    personal.removeAttribute('title');
    desktop.dataset.background = index;
    trimCollection();
    landscape(scene, index);
    release(old);
    if (!photo) return;
    window.lagoonPresentArtwork(personal, photo.url, photo.credits).then(() => {
      if (liveImage === photo && !personal.hasAttribute('src')) background(0);
    });
  }

  function decorate(el, preset) {
    el.dataset.icons = preset.Icons;
    el.dataset.windows = preset.Windows;
    el.dataset.motion = preset.Motion;
    const accent = colors[preset.Accent] || colors[0];
    el.style.setProperty('--accent', accent);
    el.style.setProperty('--os-appearance-accent', accent);
  }

  const collectionLayer = make(workspace,'div','lw-landscape');
  collectionLayer.hidden = true;
  function trimCollection() {
    const wallpaper = Number(collectionLayer.dataset.swatch ?? -1);
    const theme = Number(desktop.dataset.swatch ?? -1);
    const selected = !!saved(state?.Active);
    collectionLayer.hidden = wallpaper < 0 || selected && wallpaper === appearanceOverrides?.wallpaper;
    desktop.classList.toggle('os-accent-picked', selected && theme === appearanceOverrides?.theme);
  }
  window.lagoonCollection = style => {
    window.lagoonDesign=style||null;
    const notice = style?.designs?.find(item => item.kind === 'notice')?.slot ?? 0;
    window.camera?.setDesktopNotice?.([3,1,2,0,4,5,6][notice] ?? 3);
    for(const glyph of document.querySelectorAll('.os-icon[data-application]'))window.lagoonGlyph?.(glyph);
    for(const browser of document.querySelectorAll('.lagoon-browser'))browser.updatePresets?.();
    const chosen = style?.wallpaper ?? -1, theme = style?.theme ?? -1;
    collectionLayer.dataset.swatch = String(chosen);
    desktop.dataset.swatch = String(theme);
    desktop.classList.toggle('lw-themed', theme >= 0);
    trimCollection();
  };

  async function load(data, signIn, staged) {
    const life = epoch;
    ({ tier, state, secure } = data);
    appearanceOverrides = data.appearanceOverrides;
    writable = data.writable !== false;
    window.lagoonCollection(data.collection);
    const selection = saved(state.Active) || empty(0);
    const wallpaper = signIn && state.Shuffle && state.Presets.length
      ? state.Presets[Math.floor(Math.random() * state.Presets.length)] : selection;
    decorate(desktop, selection);
    if (wallpaper.Background !== 4) background(wallpaper.Background, null, wallpaper.Slot);
    else {
      const valid = () => life === epoch && state === data.state;
      try {
        const photo = staged || await picture(wallpaper.Slot, 0, valid);
        if (!valid()) { release(photo); return; }
        background(4, photo, wallpaper.Slot);
      } catch (ex) {
        if (!valid()) return;
        background(0);
        message = ex.message;
      }
    }
    if (life === epoch) {
      selectSlot(selection.Slot, true);
      // A shuffled sign-in can display a different slot while this panel was
      // already open. Do not fetch a second image until it is actually needed.
      if (open && selection.Background === 4 && wallpaper.Slot !== selection.Slot && secure)
        setTimeout(() => {
          if (open && epoch === life && !busy && draft.Slot === selection.Slot && !previewImage) choosePhoto(0);
        }, 0);
    }
  }

  async function restart() {
    const life = ++epoch;
    editor++;
    for (const id of pending.keys()) reply(id, { error: 'cancelled' });
    busy = true;
    message = '';
    tier = 0;
    secure = false;
    state = draft = null;
    window.lagoonCollection(null);
    desktop.classList.remove('os-accent-picked');
    trial(null);
    background(0);
    decorate(desktop, empty(0));
    render();
    try {
      // A revoked session may still be finishing a cancelled SQLite read.
      // Retry the read only. Writes and file prompts must never be replayed.
      for (let attempt = 0; life === epoch; attempt++) {
        try {
          const data = await send(0);
          if (epoch === life) await load(data, true);
          break;
        } catch (ex) {
          if (ex.message !== 'busy' || attempt >= 2) throw ex;
          await wait((attempt + 1) * 250);
        }
      }
    } catch (ex) {
      if (epoch === life) message = ex.message;
    } finally {
      if (epoch === life) { busy = false; render(); }
    }
  }

  async function operate(action) {
    if (busy) return;
    const life = epoch, view = editor;
    busy = true;
    message = '';
    render();
    try { await action(() => life === epoch && view === editor); }
    catch (ex) {
      if (life === epoch && view === editor && ex.message !== 'cancelled') {
        message = ex.message;
      }
    } finally {
      if (life === epoch) { busy = false; render(); }
    }
  }

  function selectSlot(slot, keepMessage = false) {
    editor++;
    draft = { ...(saved(slot) || empty(slot)) };
    shuffle = state.Shuffle;
    file = 0;
    if (!keepMessage) message = '';
    trial(draft.Background === 4 && slot === visibleSlot ? liveImage : null);
    render();
    if (open && draft.Background === 4 && !previewImage && secure && !busy) choosePhoto(0);
  }

  function choosePhoto(source, fromDisk = false) {
    operate(async valid => {
      if (fromDisk) await send(2);
      if (!valid()) return;
      const photo = source === 0 && visibleSlot === draft.Slot && liveImage
        ? liveImage : await picture(draft.Slot, source, valid);
      if (!valid()) { release(photo); return; }
      trial(photo);
      file = source;
      draft.Background = 4;
    });
  }

  function commit(remove) {
    operate(async valid => {
      const saving = epoch;
      const staged = previewImage;
      const data = await send(remove ? 4 : 1, remove ? empty(draft.Slot) : draft,
        remove ? 0 : file, shuffle);
      if (epoch !== saving) return;
      message = 'saved';
      await load(data, false, !remove && valid() && draft.Background === 4 ? staged : null);
    });
  }

  // Only a bounded, trusted set of built-in scenes can add markup.
  const scenery = [
    '',
    // Three systems under the last light, beyond the broken sea cliffs.
    '<circle cx="689" cy="239" r="115" fill="#ffebae"/><circle cx="450" cy="114" r="19" fill="#ffd0a4"/>' +
      '<path fill="#d26b79" d="M302 345 530 329 385 316 811 301 692 326 895 345Z"/>' +
      '<path fill="#703960" d="M0 308 150 280 317 332 412 305 539 348 610 351 784 343 930 268 1000 261V385H0Z"/>' +
      '<path fill="#2c214a" d="M0 128 113 188 214 259 232 328 277 355 488 367 0 393zm1000 95-81 26-51 88-62 17 194 19Z"/>' +
      '<path fill="#ffc48e" d="m583 365 195 2-97 5zm13 24 158 2-105 4zm55 23 30-4 86 5zm-14 25 46-4 37 4zm45 20 24-2-9 5z"/>',
    // Ice spires and a crescent on the distant side of the lagoon.
    '<path fill="#bbfaff" d="M792 59a81 81 0 1 0 78 132A85 85 0 0 1 792 59Z"/>' +
      '<path fill="#8ff8ee" opacity=".17" d="M0 129Q260-32 413 120T1000 101V0Q520 120 400 52T0 33Z"/>' +
      '<path fill="#8ff8ee" opacity=".22" d="M0 258Q306 14 434 178T1000 92Q718 262 429 149T0 130Z"/>' +
      '<path fill="#3795b3" d="M0 363 225 214 287 318 303 287 377 357 491 243 604 339 692 296 726 313 847 213 964 320 1000 276V368Z"/>' +
      '<path fill="#bae5ef" d="m491 243-66 66 44-21-5 25 23-25 34 8zm356-30-63 52 38-15-6 28 34-38 28 1Z"/>' +
      '<path fill="#122245" d="M0 371V258l93-98 97 128 72-20 139 102zm1000-89-44 12-84 70-241 6 369 42Z"/>',
    // Two rays above a submerged volcanic shelf.
    '<path fill="#94ffde" opacity=".15" d="M466 0H734L140 562H0zm325 0H900L322 562H175z"/>' +
      '<g fill="#093d55"><path d="M580 208q40-57 71-53l94-30q-39 24-32 68l51 26q-70 8-89-3l-85 76 63-89q-19-14-73 5Z"/>' +
      '<path transform="translate(630 216) scale(.46) translate(-480 -100)" d="M580 208q40-57 71-53l94-30q-39 24-32 68l51 26q-70 8-89-3l-85 76 63-89q-19-14-73 5Z"/></g>' +
      '<path fill="#11516a" d="M0 288q78-18 126 86l138 13 32 19 135 16 111 42 204-65 61-81 193-28v272H0Z"/>' +
      '<path fill="#062039" d="M0 270q167 55 236 165l189 31 179 96H0zm1000 6-84 60-33 86-124 14-99 126h340Z"/>' +
      '<g stroke="#e89483" stroke-width="8" fill="none"><path d="m876 456-29-102 5-43m-1 67-36-17-10-24m45 21 29-19 4-25m-13 110 30-30 3-32m-31 72-53-27-5-21"/></g>',
  ];

  // Each scene uses its own silhouettes and four local weather palettes.
  const horizon = (id, sky, haze, ground, level = 62) => `<defs><linearGradient id="sky-${id}" x2="0%" y2="100%"><stop stop-color="${sky}"/><stop offset="${level}%" stop-color="${haze}"/><stop offset="100%" stop-color="${ground}"/></linearGradient></defs><path fill="url(#sky-${id})" d="M0 0h1000v562H0Z"/>`;
  const disk = (x, y, radius, color) => `<circle cx="${x}" cy="${y}" r="${radius}" fill="${color}"/>`;
  const stars = color => `<g fill="${color}" opacity=".62"><path d="M77 88h3v3h-3zm135-59h3v3h-3zm306 53h3v3h-3zm82-52h3v3h-3zm278 25h3v3h-3zm61 61h3v3h-3zm-54 70h2v2h-2zm-314-34h2v2h-2zm-204-43h3v3h-3zm-48 59h2v2h-2z"/></g>`;
  const shore = (id, [sky, haze, sea, far, near, sun], condition) =>
    horizon(id, sky, haze, sea) + (condition === 3 ? stars(sun) : '') + disk(720, 233, 87, sun) +
    `<path fill="${far}" d="M0 311 81 281l106 30 82-21 139 30 158-32 99 23 139-22 196 31v51H0z"/>` +
    `<path fill="${sea}" d="M0 359h1000v203H0z"/><path fill="${sun}" opacity=".26" d="m626 379 187 3-37 3-197 1zm-40 32 249 3-125 7-98-3zm-26 27 272 5-93 8-134-3zm86 30 146 5-81 4z"/>` +
    (condition === 2 ? `<path fill="${haze}" opacity=".63" d="M0 288q211-55 403-11t597 4v71q-316-55-549-19T0 342Z"/>` : '') +
    `<path fill="${near}" d="M0 237 122 281l43 49 74 40 77 192H0zm1000 112-66 16-70 66-29 131h165Z"/><path fill="${far}" opacity=".4" d="M0 243 122 286l47 51 65 34 36 96-90-88L0 339Z"/>`;
  const glacier = (id, [sky, haze, crevasse, ridge, foreground, light], condition) =>
    horizon(id, sky, haze, crevasse, 56) + stars(light) + disk(754, 166, condition === 0 ? 56 : 31, light) +
    (condition === 2 ? `<path fill="${light}" opacity=".35" d="M0 141Q198 39 506 117t494-42v78q-226 144-479 66T0 226z"/>` : '') +
    `<path fill="${ridge}" d="M0 321 137 192l88 67 97-126 109 155 94-55 65 85 147-116 92 105 171-82v337H0z"/>` +
    `<path fill="${light}" opacity=".64" d="m322 133-97 126 80-47 21 21 57 1zm415 69-147 116 116-53 40 20 48-18zM137 192 0 321l69-55 57-21 38-23z"/>` +
    `<path fill="${crevasse}" d="m0 367 231-39 195 62 250-89-151 123-84 138h-86l112-129L0 445Z"/>` +
    `<path fill="${foreground}" d="M0 424 130 386l107 49 150 127H0zm1000-110-155 134-238 114h393Z"/>` +
    (condition === 3 ? `<path fill="${light}" opacity=".34" d="M0 299q336-95 594 0t406-36v59q-174 106-390 13T0 352z"/>` : '');
  const city = (id, [sky, haze, foreground, tower, neon, windows], condition) =>
    horizon(id, sky, haze, foreground, 74) + disk(707, 166, 73, condition === 3 ? haze : neon) +
    `<path fill="${tower}" d="M0 360v-75h76v-60h38v60h55v-88h44v-55h22v55h67v135h35v-74h77v-55h74v96h47V141h14v-33h9v33h40v42h48v129h52v-72h101v-48h72v-54h14v54h74v63h43V480H0z"/>` +
    `<path fill="${foreground}" d="M0 392h85v-58h111v56h90v-84h89v77h149v-58h108v38h107v-52h97v35h164v216H0z"/>` +
    `<path fill="none" stroke="${windows}" stroke-width="5" stroke-dasharray="7 12" d="M15 301h137m24-60h110m43 52h187m39-100h80m70 73h268M90 365h96m120-19h49m181 13h82m132-15h72m54 26h120"/>` +
    `<path fill="none" stroke="${neon}" stroke-width="3" opacity=".68" d="M0 458h113l81-7h224l112 9h470M550 145v58m-24 0h82m-387 21v105m586-87h80"/>` +
    (condition === 1 ? `<path stroke="${windows}" opacity=".35" stroke-width="3" d="M29 70 0 146m120-67-36 93m149-73-33 86m166-93-31 80m138-175-38 103m-36 66-45 128m214-179-47 120m158-201-44 97m224-120-46 118m179-95-58 126"/>` : '');
  const canyon = (id, [sky, haze, ravine, cliffs, dark, sunlight], condition) =>
    horizon(id, sky, haze, ravine, 56) + (condition === 3 ? stars(sunlight) : '') + disk(618, 111, condition === 3 ? 32 : 69, sunlight) +
    `<path fill="${cliffs}" d="M0 298 168 232l141 42 98-57 122 25 88-99 108 70 111-65 164 83v331H0z"/>` +
    `<path fill="${dark}" d="M0 144 114 154l118 81 15 46 163 66-142 32-76-3-69 106L0 524zm1000-32-127 69-132 22-109 94 61 43-107 65 118 32 105-39 191 1Z"/>` +
    `<path fill="${ravine}" d="m564 334-120 36 119 23 56 24-164 18-96 48-102 79h159l81-78 167-34 91-37-151-42z"/>` +
    `<path fill="${sunlight}" opacity=".38" d="m564 341-102 30 106 23 53 24-158 18-101 55 42-11 60-37 180-23-76-31-78-19z"/>` +
    (condition === 2 ? `<path fill="${haze}" opacity=".52" d="M0 303q161-44 348-19t281 1q169-21 371 9v49q-141-27-300 13L0 340z"/>` : '');
  const orbit = (id, [sky, haze, shadow, surface, ring, moon], condition) =>
    horizon(id, sky, haze, shadow, 71) + stars(moon) + disk(806, 131, 47, moon) + disk(322, 311, 171, surface) +
    `<path fill="${shadow}" opacity=".82" d="M175 230q-33 160 147 250-139 12-174-145-12-47 27-105z"/>` +
    (condition !== 1 ? `<ellipse cx="322" cy="311" rx="268" ry="44" fill="none" stroke="${ring}" stroke-width="${condition === 3 ? 12 : 7}" opacity=".54" transform="rotate(-22 322 311)"/>` : '') +
    `<path fill="${shadow}" d="M0 524q296-108 484-72 227 24 516-20v130H0Z"/>` +
    `<path fill="${ring}" opacity=".62" d="m687 298 61-19 48 7-28 14-52 4zm84 20 34-8 71 8-34 11z"/>`;

  const scenes = [
    [shore, [
      ['Рассвет на приливе', 'Tidal dawn', '#182f53', '#f4a887', '#256277', '#5f6e8d', '#122938', '#ffd99e'],
      ['Бухта перед грозой', 'Stormbound cove', '#151b3d', '#646f88', '#284457', '#4e5974', '#102238', '#b5c3d6'],
      ['Туман над протокой', 'Channel mist', '#3a4c63', '#b5c5b2', '#527b79', '#758b81', '#264f51', '#e3e3bb'],
      ['Лунный отлив', 'Moonlit ebb', '#0b1033', '#253464', '#222b58', '#505185', '#0b1838', '#edf5ff'],
    ]],
    [glacier, [
      ['Ледяное солнце', 'Glacier sun', '#244876', '#80cbe3', '#2b768a', '#4a9eb3', '#0c3856', '#e5faff'],
      ['Синяя трещина', 'Blue crevasse', '#141b43', '#496191', '#154564', '#3e5b91', '#162643', '#98b7e9'],
      ['Полярное сияние', 'Polar aurora', '#11152f', '#3d6176', '#20646e', '#387f88', '#0f263e', '#85e9ad'],
      ['Белая мгла', 'Whiteout', '#7896ab', '#bfd5da', '#709cae', '#90b4c6', '#3e6885', '#f0f5eb'],
    ]],
    [city, [
      ['Розовый мегаполис', 'Rose metropolis', '#2c1f46', '#c37293', '#1d213a', '#583656', '#ff9fa4', '#dfb1bd'],
      ['Дождь на станции', 'Station rain', '#111f3d', '#416583', '#0e2843', '#223b5b', '#64cbde', '#a8d7f0'],
      ['Золотой терминал', 'Golden terminal', '#352933', '#b27957', '#2f2530', '#5a4243', '#ffc175', '#e9b377'],
      ['Ночная пересадка', 'Night transfer', '#111536', '#353167', '#17152f', '#31244e', '#af91f8', '#bea8f3'],
    ]],
    [canyon, [
      ['Янтарное ущелье', 'Amber ravine', '#482c4d', '#f5ae70', '#a65950', '#a56360', '#593341', '#fbd184'],
      ['Красная долина', 'Crimson valley', '#442034', '#ce6d6c', '#9d4f50', '#9e5259', '#512638', '#f49a7e'],
      ['Пыль над каньоном', 'Canyon dust', '#57435b', '#c4a384', '#916a5c', '#8e6e62', '#654b52', '#e4bb8e'],
      ['Лиловое ущелье', 'Violet ravine', '#1b1b42', '#654f83', '#5d4b68', '#645079', '#372b55', '#d2bde4'],
    ]],
    [orbit, [
      ['Медные кольца', 'Copper rings', '#1a1b3c', '#745674', '#211b3c', '#a96370', '#efbe9e', '#f6ddbb'],
      ['Затмение', 'Eclipse', '#0e1331', '#333465', '#171536', '#5d4d7d', '#c2bbe9', '#fff1db'],
      ['Бирюзовая орбита', 'Turquoise orbit', '#10283e', '#3c7b86', '#132e45', '#428e94', '#9fe0d1', '#c3e8e1'],
      ['Пыльное кольцо', 'Dust ring', '#25243d', '#78637f', '#2d233e', '#8e7781', '#dec1c9', '#f2dcbc'],
    ]],
  ];
  const illustrations = scenes.flatMap(([draw, variants]) => variants.map(([ru, en, ...palette], weather) => {
    words.ru.backgrounds.push(ru);
    words.en.backgrounds.push(en);
    return id => draw(id, palette, weather);
  }));

  let renderId = 0;
  function landscape(node, index) {
    node.dataset.scene = index;
    const scene = index >= 5 ? illustrations[index - 5]?.(++renderId) : scenery[index];
    node.innerHTML = scene ? '<svg aria-hidden="true" viewBox="0 0 1000 562" preserveAspectRatio="xMidYMid slice">' + scene + '</svg>' : '';
  }
  function button(parent, label, action, fn) {
    const b = make(parent, 'button', '', label);
    b.type = 'button';
    if (action) b.dataset.action = action;
    b.onclick = fn;
    b.disabled = busy;
    return b;
  }

  function choices(parent, field, title, labels, selected, choose, available = [...labels.keys()]) {
    make(parent, 'strong', 'os-style-heading', title);
    const row = make(parent, 'div', 'os-style-choices ' + field);
    available.forEach(index => {
      const label = labels[index];
      const b = button(row, field === 'accent' ? '' : label, '', () => choose(index));
      b.dataset[field] = index;
      b.title = label;
      b.setAttribute('aria-label', label);
      b.setAttribute('aria-pressed', String(selected === index));
      if (field === 'accent') b.style.setProperty('--swatch', colors[index]);
      if (field === 'background') landscape(make(b, 'i'), index);
      if (field === 'slot') {
        b.title += ' · ' + (saved(index) ? t.backgrounds[saved(index).Background] : t.empty);
        b.classList.toggle('filled', !!saved(index));
        if (state.Active === index && saved(index)) b.setAttribute('aria-current', 'true');
      }
    });
  }

  function toggle(parent, name, checked, change) {
    const line = make(parent, 'label', 'os-style-toggle');
    const control = make(line, 'input');
    control.type = 'checkbox';
    control.dataset.action = name;
    control.checked = checked;
    control.disabled = busy;
    control.onchange = () => { change(control.checked); refreshPreview(); };
    make(line, 'span', '', t[name]);
  }

  function refreshGallery() {
    if (!picker || !device) return;
    picker.replaceChildren(new Option(t.gallery, ''));
    for (const [source, files] of [[t.computer, device.files], [t.camera, device.paired && device.source]]) {
      for (const item of files || []) {
        if (item.video) continue;
        picker.add(new Option(source + ' · IMG_' + String(item.id).padStart(4, '0'), String(item.id)));
      }
    }
    picker.disabled = busy || !secure || picker.options.length === 1;
    picker.value = file > 0 ? String(file) : '';
  }

  function refreshPreview() {
    if (!preview || !draft) return;
    const slot = draft.Background;
    preview.replaceChildren();
    decorate(preview, draft);
    landscape(preview, slot);
    if (slot === 4 && previewImage) {
      const thumb = make(preview, 'img');
      thumb.alt = t.personal;
      window.lagoonPresentArtwork(thumb, previewImage.url, previewImage.credits);
    }
    const mini = make(preview, 'div', 'os-mini-window');
    for (const name of ['gallery', 'notes', 'browser']) {
      const icon = document.querySelector('#shortcuts .os-icon.' + name);
      if (icon) mini.append(icon.cloneNode(true));
    }
    make(preview, 'div', 'os-drift');
  }

  function render() {
    if (!host || !open) return;
    const scroll = host.scrollTop;
    host.replaceChildren();
    preview = picker = null;
    if (!draft) {
      make(host, 'p', 'os-style-loading', busy ? t.loading : (t[message] || t.error));
      if (!busy) button(host, t.retry, 'retry', restart);
      return;
    }
    const left = make(host, 'div', 'os-style-side');
    make(left, 'strong', 'os-style-heading', t.preview);
    preview = make(left, 'div', 'os-style-preview');
    refreshPreview();
    if (draft.Background === 4 && previewImage?.credits.length)
      make(left, 'small', 'os-style-credit', previewImage.credits.map(x => x.label).join(' · '));
    if (tier >= 4) {
      choices(left, 'slot', t.slot, ['1', '2', '3', '4', '5'], draft.Slot, selectSlot);
      toggle(left, 'motion', draft.Motion, value => draft.Motion = value);
      toggle(left, 'shuffle', shuffle, value => shuffle = value);
    }
    const right = make(host, 'div', 'os-style-options');
    const change = (field, value) => {
      draft[field] = value;
      message = '';
      render();
    };
    const backgrounds = [...t.backgrounds.keys()].filter(index => index !== 4 && (tier > 0 || index < 2));
    choices(right, 'background', t.background, t.backgrounds, draft.Background, index => {
      file = 0;
      trial(null);
      change('Background', index);
    }, backgrounds);
    if (tier >= 2) {
      const files = make(right, 'div', 'os-style-files');
      picker = make(files, 'select');
      picker.dataset.action = 'gallery';
      picker.setAttribute('aria-label', t.gallery);
      picker.onchange = () => { if (picker.value) choosePhoto(+picker.value); };
      refreshGallery();
      const upload = button(files, t.external, 'external', () => choosePhoto(-1, true));
      upload.title = t.fileHint;
      upload.disabled ||= !secure;
      if (saved(draft.Slot)?.Background === 4 && (file || draft.Background !== 4 || !previewImage) && secure)
        button(right, t.retained, 'retained', () => choosePhoto(0));
      make(right, 'small', '', secure ? t.fileHint : t.offline);
    }
    const accentCount = [2, 10, 20, 24, 24][tier] || 2;
    choices(right, 'accent', t.accent, t.accents.slice(0, accentCount), draft.Accent, value => change('Accent', value));
    if (tier >= 3) {
      choices(right, 'windows', t.frame, t.windows, draft.Windows, value => change('Windows', value));
      choices(right, 'icons', t.iconsTitle, t.icons, draft.Icons, value => change('Icons', value));
    }
    const actions = make(host, 'div', 'os-style-actions');
    const status = make(actions, 'span', '', busy ? t.loading : message ? (t[message] || t.error) : t.personal);
    status.setAttribute('role', 'status');
    if (message && message !== 'saved') status.className = 'warn';
    if (message === 'stale' || message === 'forbidden') button(actions, t.retry, 'retry', restart);
    if (writable && saved(draft.Slot)) {
      const reset = button(actions, t.delete, 'delete', () => {
        if (reset.dataset.confirm) commit(true);
        else { reset.dataset.confirm = 'true'; reset.textContent = t.confirm; }
      });
    }
    button(actions, t.apply, 'apply', () => commit(false)).disabled = busy || !writable;
    host.scrollTop = scroll;
  }

  window.addEventListener('lagoon-art-hidden', ({ detail }) => {
    const revoked = photo => photo?.credits.some(item => item.key === detail);
    if (revoked(liveImage)) background(0);
    if (revoked(previewImage)) {
      trial(null);
      draft.Background = file = 0;
      message = 'missing';
      render();
    }
  });
  document.addEventListener('visibilitychange', () => desktop.classList.toggle('os-inactive', document.hidden));
  window.lagoonStyle = {
    fromDrive(fileId) { if (tier >= 2 && secure && draft) choosePhoto(fileId); },
    start() { if (!started) { started = true; restart(); } },
    update(next) {
      const previous = device;
      device = next;
      if (!open || !picker) return;
      const changed = (a = [], b = []) => a !== b && (a.length !== b.length ||
        a.some((item, index) => item.id !== b[index].id || item.video !== b[index].video));
      if (next.paired !== previous?.paired || changed(next.files, previous?.files) || changed(next.source, previous?.source))
        refreshGallery();
    },
    mount(node, language) { host = node; t = words[language] || words.ru; },
    show() {
      if (open) return;
      open = true;
      if (state && !busy) selectSlot(state.Active, true);
      else render();
    },
    close() {
      open = false;
      editor++;
      host?.replaceChildren();
      trial(null);
      picker = preview = null;
    },
    reply, image,
  };
})();
