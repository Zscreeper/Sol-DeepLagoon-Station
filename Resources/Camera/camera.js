(() => {
  'use strict';
  const $ = id => document.getElementById(id);
  const words = {
    ru: {
      gallery: 'Галерея', camera: 'Камера', photo: 'Снимок', record: 'Запись', stop: 'Завершить',
      print: 'Печать', delete: 'Удалить', confirm: 'Удалить файл?', keep: 'Оставить', copy: 'Скопировать на ПК',
      irreversible: 'Исчезнет с этого устройства. Копии на других устройствах сохранятся.',
      pc: 'ГАЛЕРЕЯ', ready: 'Камера готова', choose: 'Выберите файл', paired: 'Камера подключена',
      pair: 'Примените камеру к компьютеру, чтобы скопировать файлы.',
      framing: 'В кадр попадёт область вокруг камеры. Длительность видео до одной минуты.',
      select: 'Откройте снимок или видео из галереи.', selectSource: 'Выберите запись из памяти камеры для копирования.',
      files: 'Файлов', empty: 'Пока нет записей', full: 'Память заполнена. Удалите ненужные файлы.',
      saving: 'Сохранение', loading: 'Загрузка', saved: 'Запись сохранена', copied: 'Файл скопирован на ПК',
      removed: 'Файл удалён', offline: 'Медиаканал сервера отключён. Съёмка и загрузка недоступны.',
      failed: 'Не удалось прочитать файл', lost: 'Связь с камерой потеряна', wait: 'Подождите…',
      capturing: 'Идёт запись', mb: 'Qb', kb: 'КиБ', free: 'Доступно',
      original: 'Оригинал останется на камере.', video: 'Видео', image: 'Фотография',
      unavailable: 'Изображение больше недоступно.', scanned: 'Картина оцифрована', edit: 'Редактировать', edited: 'Новый JPEG сохранён',
      stream: 'Подготовка эфира', streamTitle: 'Название эфира', streamSave: 'Сохранить',
      streamUnlink: 'Отвязать', streamUnlinked: 'Камера эфира не привязана',
      streamUnmounted: 'Установите привязанную камеру на штатив', streamWaiting: 'Камера установлена. Эфир пока недоступен.',
      streamReady: 'Комплект готов к эфиру',
    },
    en: {
      gallery: 'Gallery', camera: 'Camera', photo: 'Photo', record: 'Record', stop: 'Stop',
      print: 'Print', delete: 'Delete', confirm: 'Delete file?', keep: 'Keep', copy: 'Copy to PC',
      irreversible: 'This will remove the file from this device. Other copies will stay available.',
      pc: 'GALLERY', ready: 'Camera ready', choose: 'Select a file', paired: 'Camera connected',
      pair: 'Use a camera on the computer to copy files.', framing: 'Capture the area around the camera. Video length is limited to one minute.',
      select: 'Open a photo or video in the gallery.', selectSource: 'Select a camera file to copy.',
      files: 'Files', empty: 'No recordings yet', full: 'Memory full. Delete some files to free up space.',
      saving: 'Saving', loading: 'Loading', saved: 'Recording saved', copied: 'Copied to PC', removed: 'File deleted',
      offline: 'Media channel offline. Capture and playback are unavailable.',
      failed: 'Could not read the file', lost: 'Camera disconnected', wait: 'Please wait…',
      capturing: 'Recording', mb: 'Qb', kb: 'KiB', free: 'Free',
      original: 'The original will remain on the camera.', video: 'Video', image: 'Photo',
      unavailable: 'This image is no longer available.', scanned: 'Painting digitized', edit: 'Edit photo', edited: 'New JPEG saved',
      stream: 'Broadcast setup', streamTitle: 'Broadcast title', streamSave: 'Save',
      streamUnlink: 'Unlink', streamUnlinked: 'No broadcast camera linked',
      streamUnmounted: 'Mount the linked camera on a tripod', streamWaiting: 'Camera mounted. Broadcast unavailable.',
      streamReady: 'Broadcast equipment ready',
    },
  };
  let t = words.ru;
  let state = null;
  let external = false;
  let selected = 0;
  let removing = 0;
  let opened = 0;
  let url = '';
  let nonce = 0;
  let pending = '';
  let refreshTimer = 0;
  let receipt = null;
  let lastError = '';
  let viewerBlob = null;
  let editorView = null;
  let editorUpload = null;
  let localMutation = null;
  let edited = 0;
  let streamDraft = false;
  const stamp = ms => [Math.floor(ms / 60000), Math.floor(ms / 1000) % 60]
    .map(x => String(x).padStart(2, '0')).join(':');
  const label = file => file.title || (file.video ? 'VID_' : 'IMG_') + String(file.id).padStart(4, '0');
  const size = bytes => bytes < 1048576 ? Math.ceil(bytes / 1024) + ' ' + t.kb :
    (bytes / 1048576).toFixed(1) + ' ' + t.mb;
  const current = () => external ? state.source : state.files;
  const chosen = () => current().find(file => file.id === selected);
  const busy = () => !!(pending || state?.capture);

  function get(path) {
    return new Promise((resolve, reject) => {
      const request = new XMLHttpRequest();
      request.open('GET', path);
      request.responseType = 'arraybuffer';
      request.timeout = 8000;
      request.onload = () => {
        if (request.status === 200 && request.response?.byteLength) resolve(request.response);
        else reject(new Error(t.failed));
      };
      request.onerror = request.ontimeout = () => reject(new Error(t.failed));
      request.send();
    });
  }

  const send = (name, id = 0) => get('cmd?' + name + '.' + id + '.' + (++nonce));
  window.deepTubeDone = id => send('done', id);

  function say(text, warning = false) {
    $('notice').textContent = text;
    $('notice').classList.toggle('warn', warning);
  }

  function finish() {
    pending = '';
    clearTimeout(refreshTimer);
    $('busy').hidden = true;
    $('progress').removeAttribute('value');
    if (state) buttons();
  }

  function error(text) {
    lastError = text;
    if (localMutation) {
      localMutation.reject(new Error(text));
      localMutation = null;
    }
    if (editorView) {
      editorView.reject(new Error(text));
      editorView = null;
    }
    if (editorUpload) {
      clearTimeout(editorUpload.timer);
      editorUpload.reject(new Error(text));
      editorUpload = null;
    }
    finish();
    say(text, true);
  }

  function command(name, id = 0) {
    if (busy() && name !== 'stop') return;
    lastError = '';
    pending = name;
    buttons();
    if (name === 'view' && !editorView) {
      resetViewer();
      $('operation').textContent = t.loading;
      $('busy').hidden = false;
    }
    say(t.wait);
    clearTimeout(refreshTimer);
    refreshTimer = setTimeout(() => {
      if (!pending) return;
      error(t.failed);
      send('refresh').catch(() => {});
    }, name === 'view' || name === 'editor-layer' ? 60000 : 10000);
    send(name, id).catch(() => {
      if (pending === name) error(t.failed);
    });
  }

  function resetViewer() {
    opened = 0;
    viewerBlob = null;
    $('video').pause();
    $('video').removeAttribute('src');
    $('video').load();
    $('photo').removeAttribute('src');
    $('gallery-art-credits').hidden = true;
    $('gallery-art-credits').textContent = '';
    if (url) URL.revokeObjectURL(url);
    url = '';
    for (const id of ['video', 'photo', 'viewfinder']) $(id).hidden = true;
    $('empty').hidden = false;
  }

  function battery(value) {
    $('charge').textContent = value + '%';
    $('power').classList.toggle('low', value < 15);
    if (state?.laptop) window.lagoonDesktop.battery(value);
  }

  function buttons() {
    const file = chosen();
    const blocked = busy();
    $('stop').hidden = !state.recording;
    $('stop').disabled = !!pending;
    for (const id of ['snap', 'record']) {
      $(id).hidden = state.computer || state.recording || id === 'record' && state.canRecord === false;
      $(id).disabled = blocked || !state.online || state.used >= state.capacity;
    }
    $('remove').hidden = external || !file || !!state.capture;
    $('remove').disabled = blocked;
    $('edit').hidden = !state.computer || external || !file || !!file.video;
    $('edit').disabled = blocked || !state.online || !file || opened !== file.id;
    $('print').hidden = !state.computer || external || !!file?.video || !file;
    $('print').disabled = blocked || !window.lagoonBrowser.online;
    $('source').hidden = !state.paired;
    $('copy').hidden = !external;
    $('copy').disabled = blocked || !file || state.used + file.size > state.capacity;
    $('local').disabled = $('source').disabled = blocked;
    $('local').classList.toggle('active', !external);
    $('source').classList.toggle('active', external);
    $('info').textContent = file ? label(file) + ' · ' + size(file.size) : state.computer ? '' : '640 × 360';
    if (external && file) {
      $('headline').textContent = label(file);
      $('hint').textContent = (file.video ? t.video + ' · ' + stamp(file.ms) : t.image) +
        ' · ' + size(file.size) + '. ' + t.original;
    }
    $('list').inert = blocked;
    $('stream-save').disabled = blocked || !state.online || !streamDraft;
    $('stream-unlink').disabled = blocked || !state.online;
    $('stream-title').disabled = blocked || !state.online;
  }

  function broadcast(previous) {
    $('stream').hidden = !state.computer;
    if (!state.computer) return;
    const linked = !!state.streamLinked;
    $('stream-state').textContent = !state.online ? t.offline : !linked ? t.streamUnlinked :
      !state.streamMounted && state.streamIssue !== 'camera' ? t.streamUnmounted : state.streamReady ? t.streamReady :
      window.lagoonDeepTube.setupMessage(document.documentElement.lang, state.streamIssue) || t.streamWaiting;
    if (previous?.streamLinked !== linked || previous?.streamMounted !== state.streamMounted ||
        previous?.streamReady !== state.streamReady || previous?.streamIssue !== state.streamIssue)
      window.dispatchEvent(new CustomEvent('lagoon-camera-setup', { detail: {
        streamLinked: linked, streamMounted: state.streamMounted, streamReady: state.streamReady, streamIssue: state.streamIssue,
      } }));
    $('stream-form').hidden = !linked;
    if (previous?.streamLinked !== state.streamLinked || previous?.streamTitle !== state.streamTitle) {
      $('stream-title').value = state.streamTitle || '';
      streamDraft = false;
    }
  }

  function list() {
    const root = $('list');
    const fragment = document.createDocumentFragment();
    for (const file of [...current()].sort((a, b) => b.id - a.id)) {
      const row = document.createElement('button');
      row.className = 'file' + (selected === file.id ? ' selected' : '');
      const icon = document.createElement('span');
      icon.className = 'type' + (file.video ? ' movie' : '');
      icon.textContent = file.video ? 'WEBM' : 'JPG';
      const text = document.createElement('span');
      text.textContent = label(file);
      const meta = document.createElement('span');
      meta.className = 'meta';
      meta.textContent = (file.video ? stamp(file.ms) + ' · ' : '') + size(file.size);
      text.append(meta);
      row.append(icon, text);
      row.onclick = () => {
        if (busy()) return;
        selected = file.id;
        root.querySelector('.selected')?.classList.remove('selected');
        row.classList.add('selected');
        buttons();
        if (external) say(state.used + file.size > state.capacity ? t.full : t.free + ' ' + size(state.capacity - state.used));
        else if (state.online) command('view', file.id);
        else say(t.offline, true);
      };
      fragment.append(row);
    }
    if (!current().length) {
      const empty = document.createElement('p');
      empty.textContent = t.empty;
      fragment.append(empty);
    }
    root.replaceChildren(fragment);
    $('count').textContent = t.files + ' · ' + current().length;
    $('headline').textContent = external ? t.paired : state.computer ? t.choose : t.ready;
    $('hint').textContent = external ? t.selectSource : !state.computer ? t.framing :
      state.files.length ? t.select : t.pair;
    buttons();
  }

  function switchTab(source) {
    if (busy() || source && !state.paired) return;
    external = source;
    selected = 0;
    resetViewer();
    list();
    say(source ? t.selectSource : t.select);
  }

  function update(next) {
    const previous = state;
    const action = pending;
    state = next;
    if (localMutation?.changed(next.files)) {
      localMutation.resolve();
      localMutation = null;
    }
    if (next.roomMedia) {
      window.lagoonRoomMedia?.open(next.roomMedia);
      return;
    }
    if (editorView && !next.files.some(file => file.id === editorView.id)) error(t.failed);
    const scanned = next.files.find(file => file.id === next.scannedArtwork &&
      next.scannedArtwork !== previous?.scannedArtwork);
    const openImport = !scanned && next.paired && (next.openImport || !previous?.paired) && !next.capture && !$('editor').open;
    if (next.computer)
      window.lagoonDesktop.update(next, openImport || !!scanned);
    if (!next.paired && external) {
      selected = 0;
      external = false;
      resetViewer();
    }
    if (openImport) {
      selected = 0;
      external = true;
      resetViewer();
    }
    if (!localMutation && action !== 'view' && action !== 'editor-layer' && !(action === 'edit' && editorUpload && !next.capture) &&
        !(action.startsWith('title-') && next.streamTitle === previous?.streamTitle)) finish();
    const viewerUnavailable = !!opened && !chosen();
    if (!chosen()) {
      if (viewerUnavailable) resetViewer();
      selected = 0;
    }
    $('device').textContent = next.computer ? t.pc : next.deviceName || t.camera;
    $('mode').textContent = next.computer ? 'PC · 01' : 'CAM · 01';
    $('power').hidden = next.computer;
    battery(next.battery);
    $('usage').textContent = (next.used / 1048576).toFixed(1) + ' / ' + Math.round(next.capacity / 1048576) + ' ' + t.mb;
    $('memory').value = next.used / next.capacity;
    $('memory').classList.toggle('low', next.used >= next.capacity * .9);
    $('signal').classList.toggle('offline', !next.online);
    if (!next.computer && next.capture && previous?.capture !== next.capture) {
      resetViewer();
      selected = 0;
      $('empty').hidden = true;
      $('viewfinder').hidden = false;
      $('elapsed').textContent = '00:00';
    }
    $('timer').hidden = !next.recording;
    if (next.uploading) {
      $('operation').textContent = t.saving;
      $('busy').hidden = false;
    }
    broadcast(previous);
    const editorUnavailable = window.cameraEditor.update(next) === false;
    list();
    if (next.computer && next.uploading && next.capture > 0) {
      if (editorUpload && !editorUpload.capture) {
        editorUpload.capture = next.capture;
        editorUpload.timer = setTimeout(() => {
          if (state.capture === next.capture) window.cameraFailure(t.failed);
        }, 90000);
        const blob = editorUpload.blob;
        editorUpload.blob = null;
        window.cameraResult(blob);
      } else if (!editorUpload && next.capture !== previous?.capture) {
        send('cancel', next.capture).catch(() => {});
      }
    }
    if (editorUpload?.capture && !next.capture) {
      const saved = next.files.find(file => !editorUpload.files.has(file.id));
      if (!saved) return error(lastError || t.failed);
      const transaction = editorUpload;
      editorUpload = null;
      clearTimeout(transaction.timer);
      transaction.resolve();
      finish();
      selected = saved.id;
      edited = saved.id;
      list();
      command('view', saved.id);
      return;
    }
    if (scanned) {
      if (pending === 'view' && !$('editor').open) finish();
      external = false;
      resetViewer();
      selected = scanned.id;
      list();
      if (next.online && !busy() && !$('editor').open) command('view', scanned.id);
      if (!busy()) say(t.scanned);
      return;
    }
    if (editorUnavailable || viewerUnavailable && action !== 'delete') say(t.unavailable, true);
    else if (!next.online) say(t.offline, true);
    else if (next.recording) say(t.capturing);
    else if (next.uploading) say(t.saving);
    else if (previous?.capture) {
      const saved = next.files.find(file => !previous.files.some(old => old.id === file.id));
      if (saved) {
        selected = opened = saved.id;
        list();
        say(t.saved);
      } else {
        resetViewer();
        say(lastError || t.failed, true);
      }
    } else if (action === 'copy' && next.files.length > previous.files.length) say(t.copied);
    else if (action === 'delete' && next.files.length < previous.files.length) say(t.removed);
    else if (previous?.paired && !next.paired) say(t.lost);
    else if (next.used >= next.capacity) say(t.full, true);
    else if (next.paired) say(t.paired + ' · ' + size(next.pairedUsed));
    else say(next.computer ? (next.files.length ? t.select : t.pair) : t.free + ' ' + size(next.capacity - next.used));
  }

  const readCredits = blob => window.lagoonArtCredits?.(blob).catch(() => '') ?? Promise.resolve('');

  async function play(id, transfer, video) {
    const request = editorView;
    if (request && (request.id !== id || video)) return;
    try {
      const bytes = await get('media?id=' + transfer);
      if (request) {
        if (editorView !== request) return;
        const image = new Image();
        const blob = new Blob([bytes], { type: 'image/jpeg' });
        const source = URL.createObjectURL(blob);
        const credits = readCredits(blob);
        try {
          image.src = source;
          await image.decode();
        } finally {
          URL.revokeObjectURL(source);
        }
        const artworkCredits = await credits;
        if (editorView !== request) return;
        if (!state.files.some(file => file.id === id)) {
          error(t.failed);
          return;
        }
        editorView = null;
        finish();
        request.resolve({ image, credits: artworkCredits });
        return;
      }
      if (selected !== id || external || !chosen()) return;
      resetViewer();
      opened = id;
      const element = video ? $('video') : $('photo');
      const blob = new Blob([bytes], { type: video ? 'video/webm' : 'image/jpeg' });
      viewerBlob = video ? null : blob;
      url = URL.createObjectURL(blob);
      const playbackUrl = url;
      element.onerror = () => {
        if (opened !== id) return;
        resetViewer();
        error(t.failed);
      };
      element.src = url;
      element.hidden = false;
      $('empty').hidden = true;
      finish();
      say(id === edited ? t.edited + ' · ' + label(chosen()) : label(chosen()));
      if (id === state.scannedArtwork) say(t.scanned + ' · ' + label(chosen()));
      edited = 0;
      if (!video) {
        const credits = await readCredits(blob);
        if (opened === id && url === playbackUrl) {
          $('gallery-art-credits').textContent = credits;
          $('gallery-art-credits').hidden = !credits;
        }
      }
    } catch {
      if (!request || editorView === request) error(t.failed);
    }
  }

  const editorHost = {
    label,
    close() {
      send('editor-close').catch(() => {});
    },
    load(id) {
      if (busy() || !state?.computer || !state.online || !state.files.some(file => file.id === id && !file.video))
        return Promise.reject(new Error(t.failed));
      return new Promise((resolve, reject) => {
        editorView = { id, resolve, reject };
        command('editor-layer', id);
      });
    },
    save(id, blob) {
      if (busy() || !state?.computer || !state.online || state.used >= state.capacity)
        return Promise.reject(new Error(t.failed));
      return new Promise((resolve, reject) => {
        editorUpload = { blob, resolve, reject, files: new Set(state.files.map(file => file.id)) };
        command('edit', id);
      });
    },
  };

  window.cameraFailure = (message, reason) => {
    const id = state?.capture;
    if (id) send(reason ? 'cancel-' + reason : 'cancel', id).catch(() => {});
    error(message);
  };
  window.cameraStop = () => {
    if (state?.recording && !pending) command('stop', state.capture);
  };

  // The host cancels this navigation before WebView logs a resource URL. Only
  // one chunk is in flight, and the next is released by a matching receipt.
  function put(id, offset, total, encoded) {
    return new Promise((resolve, reject) => {
      const key = 'ack.' + id + '.' + offset + '.';
      const timer = setTimeout(() => {
        if (receipt?.key === key) receipt = null;
        reject(new Error(t.failed));
      }, 5000);
      receipt = { key, done: ok => {
        clearTimeout(timer);
        receipt = null;
        if (ok) resolve(); else reject(new Error(t.failed));
      }};
      $('sink').src = 'put?' + id + '.' + offset + '.' + total + '.' + encoded;
    });
  }
  // CameraBridge uses Convert.FromBase64String. URL-safe characters are
  // translated back by the bridge, but padding on the final chunk is required.
  function encodeChunk(bytes) {
    let binary = '';
    for (let i = 0; i < bytes.length; i += 8192)
      binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
    return btoa(binary).replaceAll('+', '-').replaceAll('/', '_');
  }
  window.cameraResult = async blob => {
    const id = state?.capture;
    if (!id || !state.uploading) return;
    try {
      const editorPixels = state.computer && blob.type === 'image/png';
      const max = editorPixels ? 5 * 1024 * 1024 : blob.type.startsWith('video/') ? 8388608 : 524288;
      if (!blob.size || blob.size > max)
        throw new Error(t.failed);
      const block = 96 * 1024;
      for (let offset = 0; offset < blob.size; offset += block) {
        if (state?.capture !== id) return;
        const bytes = new Uint8Array(await blob.slice(offset, offset + block).arrayBuffer());
        if (state?.capture !== id) return;
        await put(id, offset, blob.size, encodeChunk(bytes));
      }
      await send('done', id);
    } catch {
      if (state?.capture === id) window.cameraFailure(t.failed, blob.type.startsWith('video/') ? 'bridge' : null);
    }
  };

  window.camera = {
    state: update, play, battery, error, encodeChunk,
    elapsed: ms => {
      if (state?.recording) $('elapsed').textContent = stamp(ms);
    },
    fileLabel: label,
    network: () => { if (state) buttons(); },
    playDesktopTone: id => send('desktop-tone', id).catch(() => {}),
    setDesktopNotice: id => send('desktop-notice', id).catch(() => {}),
    setDesktopShutdown: id => send('desktop-shutdown', id).catch(() => {}),
    cancelTransfer: id => send('cancel', id).catch(() => {}),
    releaseRoomMedia: () => send('room-stop').catch(() => {}),
    localFile(action, id, title = '') {
      if (!state?.computer || busy() || localMutation) throw new Error('busy');
      const files = action === 'copy' ? state.source : state.files;
      const file = files.find(item => item.id === id);
      if (!file) throw new Error('not_found');
      let name = action;
      let changed;
      switch (action) {
        case 'rename': {
          const value = title.trim();
          if (!value || Array.from(value).length > 64 || /[\u0000-\u001f\u007f-\u009f\u2028\u2029]/.test(value))
            throw new Error('drive_name');
          if (file.title === value) return Promise.resolve();
          const bytes = new TextEncoder().encode(value);
          name = 'rename-' + encodeChunk(bytes).replace(/=+$/, '');
          changed = items => items.some(item => item.id === id && item.title === value);
          break;
        }
        case 'copy': {
          const before = new Set(state.files.map(item => item.id));
          changed = items => items.some(item => !before.has(item.id));
          break;
        }
        case 'delete':
          changed = items => !items.some(item => item.id === id);
          break;
        default: throw new Error('not_found');
      }
      return new Promise((resolve, reject) => {
        localMutation = { changed, resolve, reject };
        command(name, id);
      });
    },
    openDriveProject(project, entry, credits) {
      if (!state?.computer || busy() || $('editor').open) throw new Error('busy');
      return window.cameraEditor.openProject(project, entry, credits, editorHost, state);
    },
    preview(id) {
      if (!state?.computer || busy() || !state.files.some(file => file.id === id)) return;
      external = false;
      selected = id;
      list();
      command('view', id);
    },
    aim: () => {
      resetViewer();
      finish();
      say('');
    },
    cancelAim: () => {
      resetViewer();
      if (state) state = { ...state, capture: 0, recording: false, uploading: false };
      finish();
      say('');
    },
    ack: value => {
      if (window.lagoonDrive?.ack(value) || window.deepTube?.ack(value)) return;
      if (receipt && value.startsWith(receipt.key)) receipt.done(value === receipt.key + '1');
    },
    progress: value => { $('progress').value = value; },
    language: lang => {
      t = words[lang] || words.ru;
      document.documentElement.lang = lang;
      for (const node of document.querySelectorAll('[data-i]')) node.textContent = t[node.dataset.i];
      window.cameraEditor.language(lang);
      window.lagoonDrive?.language(lang);
      if (state) {
        broadcast(state);
        list();
      }
    },
  };
  $('snap').onclick = () => command('photo');
  $('record').onclick = () => { if (state?.canRecord !== false) command('record'); };
  $('stop').onclick = window.cameraStop;
  $('local').onclick = () => switchTab(false);
  $('source').onclick = () => switchTab(true);
  $('copy').onclick = () => { if (external && chosen()) command('copy', selected); };
  $('edit').onclick = async () => {
    const file = chosen();
    const image = $('photo');
    const blob = viewerBlob;
    if (!state.computer || !state.online || external || busy() || !file || !blob || opened !== file.id) return;
    try {
      const [, credits] = await Promise.all([image.decode(), readCredits(blob)]);
      if (busy() || external || opened !== file.id || selected !== file.id || $('editor').open) return;
      await send('editor-open', file.id);
      if (!busy() && !external && opened === file.id && selected === file.id && !$('editor').open)
        window.cameraEditor.open(file, image, credits, editorHost, state);
    } catch {
      error(t.failed);
    }
  };
  $('stream-title').oninput = () => {
    const input = $('stream-title');
    const chars = Array.from(input.value);
    if (chars.length > 64) input.value = chars.slice(0, 64).join('');
    streamDraft = input.value.trim() !== (state.streamTitle || '');
    buttons();
  };
  $('stream-form').onsubmit = event => {
    event.preventDefault();
    if (busy() || !state?.computer || !state.online || !state.streamLinked || !streamDraft) return;
    const bytes = new TextEncoder().encode($('stream-title').value.trim());
    const title = btoa(String.fromCharCode(...bytes)).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
    command('title-' + title);
  };
  $('stream-unlink').onclick = () => {
    if (state?.computer && state.online && state.streamLinked) command('unlink');
  };
  $('print').onclick = async () => {
    const file = chosen();
    if (!state?.computer || external || busy() || !file || file.video) return;
    try {
      await window.lagoonDrive.print({ file: file.id }, label(file), text => say(text));
    } catch (reason) { error(window.lagoonDrive.errorText(reason)); }
  };
  $('remove').onclick = () => {
    if (external || !chosen() || busy()) return;
    removing = selected;
    $('warning').textContent = label(chosen()) + ' · ' + t.irreversible;
    $('confirm').showModal();
    $('keep').focus();
  };
  $('keep').onclick = () => $('confirm').close();
  $('erase').onclick = () => {
    $('confirm').close();
    if (!external && selected === removing && chosen()) command('delete', selected);
  };
  document.addEventListener('contextmenu', event => event.preventDefault());
  window.addEventListener('pagehide', () => { window.cameraCodec.cancel(); resetViewer(); });
  window.camera.language('ru');
  $('snap').disabled = $('record').disabled = true;
  send('ready').catch(() => error(t.offline));
})();
