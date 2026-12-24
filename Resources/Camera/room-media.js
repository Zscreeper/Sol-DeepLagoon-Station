(() => {
  'use strict';
  const words = {
    ru: {
      frame: 'Цифровая фоторамка', tv: 'Настенный телевизор', deepTube: 'DeepTube', music: 'Музыкальные подборки',
      refresh: 'Обновить', select: 'Фотография из Lagoon Drive', none: 'Нет доступных фотографий',
      noPhoto: 'В рамке пока нет фотографии.', view: 'Показать снимок', apply: 'Применить', clear: 'Очистить рамку',
      offline: 'Нет связи с LagoonNet.', loading: 'Загрузка…', failure: 'Не удалось выполнить действие.',
      unavailable: 'Материал больше недоступен.', name: 'Название подборки', addList: 'Создать подборку',
      removeList: 'Удалить подборку', clip: 'Ссылка или номер ролика DeepTube', addTrack: 'Добавить ролик', removeTrack: 'Убрать',
      blank: 'Подборок пока нет.', cancel: 'Отмена', confirm: 'Подтвердить', badClip: 'Укажите ссылку или номер ролика DeepTube.',
      ownerOnly: 'Владелец квартиры выбирает фотографии и настраивает подборки.',
    },
    en: {
      frame: 'Digital photo frame', tv: 'Wall television', deepTube: 'DeepTube', music: 'Music collections',
      refresh: 'Refresh', select: 'Photo from Lagoon Drive', none: 'No photos available',
      noPhoto: 'This frame is empty.', view: 'Show photo', apply: 'Apply', clear: 'Clear frame',
      offline: 'LagoonNet is disconnected.', loading: 'Loading…', failure: 'Could not complete the action.',
      unavailable: 'This media is unavailable.', name: 'Collection name', addList: 'Create collection',
      removeList: 'Remove collection', clip: 'DeepTube video link or number', addTrack: 'Add video', removeTrack: 'Remove',
      blank: 'There are no collections yet.', cancel: 'Cancel', confirm: 'Confirm', badClip: 'Enter a DeepTube video link or number.',
      ownerOnly: 'The apartment owner selects photos and manages collections.',
    },
  };
  let t = words.ru;
  let lang, kind, screen, content, status, view, picture, network, revision = 0;
  let pane = 'tube';
  let readingPhoto = false;
  const element = (parent, tag, css = '', text = '') => {
    const node = document.createElement(tag);
    node.className = css;
    node.textContent = text;
    parent.append(node);
    return node;
  };
  const button = (parent, text, action) => {
    const node = element(parent, 'button', '', text);
    node.type = 'button';
    node.onclick = action;
    return node;
  };

  function clearPhoto() {
    if (!picture) return;
    if (picture.node.isConnected) picture.node.remove();
    URL.revokeObjectURL(picture.url);
    picture = null;
  }

  function stopViewing(release = true) {
    if (release && (view || readingPhoto)) window.camera.releaseRoomMedia();
    if (readingPhoto) window.lagoonDrive.cancelRead();
    view?.dispose();
    view = null;
    clearPhoto();
  }

  function clear(release = true) {
    stopViewing(release);
    content.replaceChildren();
    status.textContent = '';
  }

  async function send(action, fields = {}) {
    if (!network) throw new Error('offline');
    const result = await window.lagoonPlus(action, fields);
    if (!result?.ok) throw new Error(result?.error || 'failure');
    return result;
  }

  async function run(task, refresh = true) {
    const attempt = revision;
    status.textContent = t.loading;
    try {
      await task();
      if (attempt !== revision) return;
      status.textContent = '';
      if (refresh) render();
    } catch (error) {
      if (attempt === revision) status.textContent = t[error.message] || window.lagoonDrive.errorText(error);
    }
  }

  function ask(title, label, action, confirm = t.confirm) {
    const dialog = element(document.body, 'dialog', 'drive-form room-form');
    element(dialog, 'h2', '', title);
    const fields = element(dialog, 'div', 'drive-fields');
    let input;
    if (label) {
      const row = element(fields, 'label', '', label);
      input = element(row, 'input');
      input.maxLength = 128;
    }
    const note = element(dialog, 'p', 'drive-status');
    note.setAttribute('role', 'status');
    const row = element(dialog, 'div', 'drive-actions');
    const cancel = button(row, t.cancel, () => dialog.close());
    const apply = button(row, confirm, async () => {
      apply.disabled = cancel.disabled = true;
      try {
        await action(input?.value.trim());
        dialog.close();
        render();
      } catch (error) {
        note.textContent = t[error.message] || window.lagoonDrive.errorText(error);
      } finally {
        apply.disabled = cancel.disabled = false;
      }
    });
    input?.addEventListener('keydown', event => { if (event.key === 'Enter' && !apply.disabled) apply.click(); });
    dialog.addEventListener('cancel', event => { if (apply.disabled) event.preventDefault(); });
    dialog.addEventListener('close', () => dialog.remove(), { once: true });
    dialog.showModal();
  }

  async function showPhoto() {
    const attempt = revision;
    let asset;
    readingPhoto = true;
    try {
      asset = await window.lagoonDrive.readMedia('room_photo', {}, send);
    } finally {
      readingPhoto = false;
    }
    if (attempt !== revision || !network) return;
    clearPhoto();
    const node = element(content, 'figure', 'room-photo');
    const image = element(node, 'img');
    image.alt = asset.entry.Name;
    const url = URL.createObjectURL(new Blob([asset.blob], { type: 'image/jpeg' }));
    image.src = url;
    const names = asset.credits.map(credit => credit.Title + ' — ' + credit.Author);
    element(node, 'figcaption', '', [asset.entry.Name, ...names].join('\n'));
    picture = { url, node, keys: asset.credits.map(credit => credit.key) };
  }

  function frame(state) {
    const controls = element(content, 'div', 'drive-actions');
    if (state.photo) button(controls, t.view, () => run(showPhoto, false));
    else element(controls, 'p', '', t.noPhoto);
    if (!state.owner) return;
    const field = element(controls, 'label', '', t.select);
    const select = element(field, 'select');
    select.add(new Option(t.none, '0'));
    for (const photo of state.choices) select.add(new Option(photo.name, photo.id));
    if (state.photo && Array.from(select.options).some(option => option.value === String(state.photo)))
      select.value = String(state.photo);
    button(controls, t.apply, () => run(() => send('room_set_photo', { id: Number(select.value) })));
    if (state.photo) button(controls, t.clear, () => run(() => send('room_set_photo', { id: 0 })));
  }

  function videoId(value) {
    const match = /^(?:(?:https?:\/\/)?deeptube\.dl\/watch\/)?([1-9]\d*)\/?$/i.exec(value || '');
    const id = Number(match?.[1]);
    if (!Number.isSafeInteger(id) || id <= 0) throw new Error('badClip');
    return id;
  }

  function collections(state) {
    if (!state.lists.length) element(content, 'p', '', t.blank);
    if (state.owner && state.lists.length < 4)
      button(content, t.addList, () => ask(t.addList, t.name, title => send('room_list_add', { title })));
    for (const list of state.lists) {
      const card = element(content, 'section', 'room-collection');
      element(card, 'h2', '', list.name);
      const tools = element(card, 'div', 'drive-actions');
      if (state.owner && list.videos.length < 12)
        button(tools, t.addTrack, () => ask(t.addTrack, t.clip,
          link => send('room_track_add', { title: list.name, id: videoId(link) })));
      if (state.owner) button(tools, t.removeList, () => ask(t.removeList + ' · ' + list.name, '',
        () => send('room_list_remove', { title: list.name })));
      for (const item of list.videos) {
        const row = element(card, 'div', 'drive-actions');
        const track = button(row, item.title || t.unavailable, () => watch({ view: 'watch', id: item.id }));
        track.disabled = !item.available;
        if (state.owner) button(row, t.removeTrack, () => run(
          () => send('room_track_remove', { title: list.name, id: item.id })));
      }
    }
  }

  const allowedViews = new Set(['new', 'live', 'top', 'following', 'search', 'watch', 'channel', 'settings']);
  function watch(route = { view: 'new' }) {
    if (!network || !allowedViews.has(route?.view)) return;
    pane = 'tube';
    revision++;
    clear(false);
    const site = window.lagoonSites.sites.find(entry => entry.id === 13);
    view = window.lagoonSites.mount(content, site, lang, false, route, watch, null, watch);
  }

  async function render() {
    if (!kind || !content) return;
    if (network && kind === 2 && pane === 'tube') {
      watch();
      return;
    }
    const attempt = ++revision;
    clear();
    if (!network) {
      status.textContent = t.offline;
      return;
    }
    status.textContent = t.loading;
    try {
      const state = await send('room_home');
      if (revision !== attempt) return;
      status.textContent = '';
      if (kind === 1) frame(state);
      else collections(state);
    } catch (error) {
      if (revision === attempt) status.textContent = t[error.message] || window.lagoonDrive.errorText(error);
    }
  }

  window.addEventListener('lagoon-art-hidden', ({ detail }) => {
    if (picture?.keys.includes(detail)) {
      clearPhoto();
      status.textContent = t.unavailable;
    }
  });
  window.addEventListener('pagehide', stopViewing);
  document.addEventListener('visibilitychange', () => {
    if (!kind) return;
    if (document.hidden) {
      revision++;
      clear();
    } else render();
  });

  window.lagoonRoomMedia = {
    open(type) {
      if (kind) return;
      kind = type;
      lang = document.documentElement.lang === 'en' ? 'en' : 'ru';
      t = words[lang];
      for (const id of ['desktop', 'camera-header', 'gallery-content', 'gallery-footer'])
        document.getElementById(id).hidden = true;
      screen = element(document.body, 'main', 'lagoon-room-media');
      const header = element(screen, 'header', 'room-title');
      element(header, 'h1', '', kind === 1 ? t.frame : t.tv);
      const actions = element(header, 'nav', 'drive-actions');
      if (kind === 2) {
        button(actions, t.deepTube, () => watch());
        button(actions, t.music, () => { pane = 'music'; render(); });
      }
      button(actions, t.refresh, render);
      status = element(screen, 'p', 'drive-status');
      status.setAttribute('role', 'status');
      content = element(screen, 'div', 'room-content');
      network = window.lagoonBrowser.online;
      render();
    },
    blur() { view?.pause(); },
    network(connected) {
      if (!kind || network === connected) return;
      network = connected;
      render();
    },
  };
})();
