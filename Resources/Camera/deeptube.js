(() => {
  'use strict';

  // The device and the Studio must describe the same server-side gate.
  const setupIssues = {
    ru: {
      link: 'Возьмите заряженную камеру в руку и примените её к этому компьютеру.',
      camera: 'Для эфира привяжите студийную камеру. Файлы с этой камеры можно скопировать через Галерею.',
      mount: 'Установите привязанную камеру на закреплённый штатив.',
      frame: 'Кадр ещё не сохранён. На штативе нажмите «Кадр эфира», выберите ракурс и подтвердите его ЛКМ.',
      power: 'Замените разряженный аккумулятор камеры.',
      signal: 'Для эфира компьютер и штатив должны находиться в зоне покрытия LagoonNet.',
      busy: 'Завершите текущую съёмку или дождитесь её сохранения.',
      limit: 'Все места для эфиров заняты. Повторите проверку позже.',
      offline: 'Защищённый канал камеры недоступен.',
      access: 'Вернитесь к работающему компьютеру.',
      active: 'С этой камеры уже идёт эфир.',
    },
    en: {
      link: 'Hold a charged camera and use it on this computer.',
      camera: 'Link a studio camera to broadcast. You can still copy files from this camera in Gallery.',
      mount: 'Mount the linked camera on an anchored tripod.',
      frame: 'No shot saved. Select “Frame broadcast” on the tripod, aim and left-click to save the shot.',
      power: 'Replace the depleted camera battery.',
      signal: 'Both the computer and the tripod need LagoonNet coverage.',
      busy: 'Finish the current capture or wait for it to save.',
      limit: 'All broadcast slots are in use. Check again later.',
      offline: 'The secure camera connection is unavailable.',
      access: 'Return to a powered computer.',
      active: 'This camera is already live.',
    },
  };
  const setupMessage = (language, issue) => (setupIssues[language] || setupIssues.ru)[issue];

  const categories = ['videos', 'streams', 'channels', 'comments', 'cases', 'bans'];
  const editions = ['new', 'live', 'following', 'top'];
  const screens = ['studio', 'notifications', 'settings', 'search', 'watch', 'channel', 'moderate', ...editions];
  const safeId = value => {
    const id = Number(value);
    return /^\d+$/.test(value) && Number.isSafeInteger(id) && id > 0 ? id : 0;
  };
  function parse(pathname, query) {
    const parts = pathname.toLowerCase().split('/').filter(Boolean);
    const [view = 'new', sub] = parts;
    if (parts.length > 2 || !screens.includes(view)) return null;
    const params = new URLSearchParams(query);
    if (view === 'search' && !sub) return { view, query: (params.get('q') || '').trim().slice(0, 120) };
    if (query) return null;
    if (view === 'watch' || view === 'channel') {
      const id = safeId(sub);
      return id || view === 'channel' && !sub ? { view, id } : null;
    }
    if (view === 'moderate') return !sub || categories.includes(sub) ? { view, category: sub || 'videos' } : null;
    return !sub ? { view } : null;
  }

  function path(route) {
    if (!route || route.view === 'new') return '';
    const { view, id, query, category } = route;
    if (view === 'moderate') return '/moderate/' + (category || 'videos');
    if (view === 'search') return '/search?q=' + encodeURIComponent(query);
    return '/' + view + (id ? '/' + id : '');
  }

  const words = {
    ru: {
      new: 'Новые', live: 'В эфире', following: 'Подписки', top: 'Топ-100', studio: 'Студия',
      settings: 'Аккаунт', notifications: 'Уведомления', search: 'Поиск', searchPlaceholder: 'Видео, канал или @логин',
      channel: 'Канал', editChannel: 'Оформление канала', myChannel: 'Мой канал', videos: 'Видео', streams: 'Эфиры',
      channels: 'Каналы', comments: 'Комментарии', chat: 'Чат эфира', chatEmpty: 'В чате пока тихо.',
      cases: 'Жалобы', bans: 'Запреты', moderate: 'Модерация DeepTube', allRead: 'Прочитать всё',
      empty: 'Здесь пока ничего нет.', noResults: 'Ничего не найдено.', load: 'Загрузка…', more: 'Показать ещё',
      follow: 'Подписаться', unfollow: 'Отписаться', followers: 'Подписчики', views: 'Просмотры', open: 'Открыть',
      likes: 'Нравится', dislikes: 'Не нравится', edit: 'Редактировать', remove: 'Удалить', confirm: 'Подтвердить',
      cancel: 'Отмена', publish: 'Опубликовать видео', start: 'Начать эфир', stop: 'Завершить эфир',
      liveSetup: 'Прямой эфир', prepare: 'Привяжите камеру на закреплённом штативе и настройте кадр на штативе.',
      ready: 'Камера готова к эфиру.', active: 'Ваш эфир уже идёт.', checkSetup: 'Проверить камеру', chooseClip: 'Выбрать видео',
      fromComputer: 'Галерея устройства', fromCamera: 'Подключённая камера', galleryEmpty: 'Подходящих файлов нет.',
      title: 'Название', description: 'Описание', name: 'Название канала', bio: 'О канале', save: 'Сохранить',
      avatar: 'Аватар', banner: 'Обложка канала', thumb: 'Обложка видео', photo: 'Выбрать фото', frame: 'Выбрать кадр',
      frameHint: 'Перемотайте видео до нужного кадра и сохраните его.', frameUse: 'Сохранить этот кадр',
      keep: 'Без изменений', selected: 'Файл выбран', drop: 'Убрать', signIn: 'Войдите в DeepTube, чтобы продолжить.',
      reply: 'Ответить', replying: 'Ответ для', send: 'Отправить', comment: 'Написать комментарий',
      message: 'Сообщение в чат', deleted: 'Удалено', report: 'Пожаловаться', reported: 'Жалоба отправлена.',
      reason: 'Причина', close: 'Закрыть', expand: 'Развернуть', collapse: 'Свернуть', onAir: 'В эфире', goLive: 'К эфиру',
      signal: 'Нет сигнала', ended: 'Эфир завершён', unavailable: 'Видео недоступно.', playerError: 'Не удалось воспроизвести видео.',
      hide: 'Скрыть', restore: 'Снять скрытие', ban: 'Запретить публикации', unban: 'Снять запрет',
      resolve: 'Закрыть жалобу', account: 'Аккаунт сайта', player: 'Игрок SS14', duration: 'Минуты (0 — бессрочно)',
      login: 'Логин', character: 'Персонаж', actor: 'Игрок', hidden: 'Скрыто', visible: 'Видно', resolved: 'Рассмотрена',
      pending: 'Открыта', videoNotice: 'опубликовал видео', liveNotice: 'вышел в эфир', followNotice: 'подписался на канал',
      commentNotice: 'оставил комментарий', replyNotice: 'ответил на комментарий', likeNotice: 'поставил отметку «Нравится»',
      galleryFail: 'Не удалось открыть галерею.', frameFail: 'Не удалось сохранить кадр.', validation: 'Проверьте длину полей.',
    },
    en: {
      new: 'New', live: 'Live', following: 'Subscriptions', top: 'Top 100', studio: 'Studio',
      settings: 'Account', notifications: 'Notifications', search: 'Search', searchPlaceholder: 'Video, channel, or @handle',
      channel: 'Channel', editChannel: 'Channel appearance', myChannel: 'My channel', videos: 'Videos', streams: 'Streams',
      channels: 'Channels', comments: 'Comments', chat: 'Live chat', chatEmpty: 'No chat messages yet.',
      cases: 'Reports', bans: 'Restrictions', moderate: 'DeepTube moderation', allRead: 'Mark all as read',
      empty: 'Nothing here yet.', noResults: 'No results found.', load: 'Loading…', more: 'Show more',
      follow: 'Subscribe', unfollow: 'Unsubscribe', followers: 'Subscribers', views: 'Views', open: 'Open',
      likes: 'Like', dislikes: 'Dislike', edit: 'Edit', remove: 'Delete', confirm: 'Confirm',
      cancel: 'Cancel', publish: 'Publish video', start: 'Go live', stop: 'End stream',
      liveSetup: 'Live stream', prepare: 'Link a camera on an anchored tripod and frame the shot at the tripod.',
      ready: 'The camera is ready to go live.', active: 'Your stream is live.', checkSetup: 'Check camera', chooseClip: 'Choose a video',
      fromComputer: 'Device gallery', fromCamera: 'Connected camera', galleryEmpty: 'No matching files.',
      title: 'Title', description: 'Description', name: 'Channel name', bio: 'About the channel', save: 'Save',
      avatar: 'Avatar', banner: 'Channel banner', thumb: 'Video thumbnail', photo: 'Choose photo', frame: 'Choose frame',
      frameHint: 'Seek to the frame and save it as the thumbnail.', frameUse: 'Save this frame',
      keep: 'Keep current', selected: 'File selected', drop: 'Clear', signIn: 'Sign in to DeepTube to continue.',
      reply: 'Reply', replying: 'Reply to', send: 'Send', comment: 'Write a comment',
      message: 'Chat message', deleted: 'Deleted', report: 'Report', reported: 'Report submitted.',
      reason: 'Reason', close: 'Close', expand: 'Expand', collapse: 'Exit expanded view', onAir: 'Live', goLive: 'Go to live edge',
      signal: 'No signal', ended: 'Stream ended', unavailable: 'This video is unavailable.', playerError: 'Unable to play the video.',
      hide: 'Hide', restore: 'Unhide', ban: 'Restrict publishing', unban: 'Lift restriction',
      resolve: 'Resolve report', account: 'Site account', player: 'SS14 player', duration: 'Minutes (0 for permanent)',
      login: 'Login', character: 'Character', actor: 'Player', hidden: 'Hidden', visible: 'Visible', resolved: 'Resolved',
      pending: 'Open', videoNotice: 'published a video', liveNotice: 'went live', followNotice: 'subscribed to the channel',
      commentNotice: 'posted a comment', replyNotice: 'replied to a comment', likeNotice: 'left a like',
      galleryFail: 'Unable to open the gallery.', frameFail: 'Unable to save the frame.', validation: 'Check the field lengths.',
    },
  };

  function localPlayback(video) {
    video.controls = true;
    video.playsInline = true;
    video.disablePictureInPicture = true;
    video.disableRemotePlayback = true;
    video.setAttribute('controlslist', 'nodownload nofullscreen noremoteplayback');
  }

  function livePlayer(video, onError) {
    const source = new MediaSource();
    const url = URL.createObjectURL(source);
    let disposed = false;
    let buffer;
    let playing = false;
    let ending = false;
    video.src = url;
    video.addEventListener('play', () => {
      playing = true;
      if (video.buffered.length && video.currentTime < video.buffered.start(0))
        video.currentTime = video.buffered.start(0);
    });
    function open() {
      if (disposed) return;
      try {
        buffer = source.addSourceBuffer('video/webm; codecs="vp8,opus"');
        buffer.mode = 'sequence';
        buffer.addEventListener('error', onError);
      } catch {
        onError();
      }
    }
    source.addEventListener('sourceopen', open, { once: true });
    function update(operation) {
      return new Promise((resolve, reject) => {
        if (disposed || !buffer || source.readyState !== 'open') return resolve(false);
        function done(event) {
          buffer.removeEventListener('updateend', done);
          buffer.removeEventListener('error', done);
          buffer.removeEventListener('abort', done);
          resolve(event.type === 'updateend' && !disposed);
        }
        buffer.addEventListener('updateend', done, { once: true });
        buffer.addEventListener('error', done, { once: true });
        buffer.addEventListener('abort', done, { once: true });
        try {
          operation();
        } catch (error) {
          buffer.removeEventListener('updateend', done);
          buffer.removeEventListener('error', done);
          buffer.removeEventListener('abort', done);
          reject(error);
        }
      });
    }
    function edge() {
      return video.buffered.length ? video.buffered.end(video.buffered.length - 1) : 0;
    }
    return {
      async append(blob) {
        const bytes = await blob.arrayBuffer();
        if (disposed) return;
        if (!buffer && source.readyState === 'closed') {
          await new Promise(resolve => {
            source.addEventListener('sourceopen', resolve, { once: true });
            setTimeout(resolve, 1500);
          });
        }
        if (disposed || !buffer) return;
        const trim = Math.max(video.currentTime - 20, edge() - 32);
        if (trim > 0 && video.buffered.length && trim - video.buffered.start(0) >= 2)
          await update(() => buffer.remove(0, trim));
        const first = video.buffered.length === 0;
        if (!await update(() => buffer.appendBuffer(bytes))) return;
        if (first && video.buffered.length) video.currentTime = video.buffered.start(0);
        // Start after two camera segments so normal packet jitter does not force a rebuffer.
        if (!playing && !document.hidden && video.getClientRects().length && edge() - video.currentTime >= 3.5)
          video.play().catch(() => {});
        if (ending && source.readyState === 'open' && !buffer.updating) source.endOfStream();
      },
      live() {
        if (edge()) video.currentTime = Math.max(video.buffered.start(video.buffered.length - 1), edge() - 1.4);
        if (!document.hidden) video.play().catch(() => {});
      },
      end() {
        ending = true;
        if (source.readyState === 'open' && buffer && !buffer.updating) source.endOfStream();
      },
      dispose() {
        disposed = true;
        video.pause();
        video.removeAttribute('src');
        video.load();
        URL.revokeObjectURL(url);
      },
    };
  }


  let mediaView;
  let frameReceipt;

  function createMedia(node, root, nextRequest, encode) {
    const sink = node(root, 'iframe', 'ls-bridge');
    sink.title = 'DeepTube media';
    sink.hidden = true;
    const queue = [];
    const lazy = new Map();
    const leases = new Map();
    const retries = new Set();
    let flight;
    let disposed = false;

    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue;
        observer.unobserve(entry.target);
        const job = lazy.get(entry.target);
        lazy.delete(entry.target);
        if (job) queue.push(job);
      }
      pump();
    }, { rootMargin: '100px 0px' });

    function pump() {
      if (disposed || flight) return;
      while (queue.length) {
        const job = queue.shift();
        if (!job.element.isConnected) continue;
        const request = nextRequest();
        const timer = setTimeout(() => finish(request, 'busy'), 12000);
        flight = { ...job, request, timer };
        sink.src = 'web-site.' + encode({ request, site: 13, action: 'media', ...job.fields });
        return;
      }
    }

    function finish(request, status, sequence, blob) {
      if (flight?.request !== request) return;
      const job = flight;
      flight = null;
      clearTimeout(job.timer);
      if (!blob) job.xhr?.abort();
      if (!disposed && job.element.isConnected) {
        if (status === 'busy' && job.fields.target !== 'segment' && job.attempt < 2) {
          const timer = setTimeout(() => {
            retries.delete(timer);
            queue.push({ element: job.element, fields: job.fields, receive: job.receive, attempt: job.attempt + 1 });
            pump();
          }, 300);
          retries.add(timer);
        } else job.receive(status, sequence, blob);
      }
      pump();
    }

    function progress(request, percent) {
      if (flight?.request !== request || flight.xhr || !flight.element.isConnected) return;
      if (!flight.receiving) {
        // The 12-second deadline covers the server offer. A paced 8 Qb
        // recording can take longer. Match CameraMediaProtocol.TotalTimeout.
        flight.receiving = true;
        clearTimeout(flight.timer);
        flight.timer = setTimeout(() => finish(request, 'busy'), 185000);
      }
      if (flight.fields.target === 'video') {
        const label = flight.element.closest('.dt-player')?.querySelector('.dt-player-status');
        if (label) {
          label.hidden = false;
          label.textContent = Math.max(0, Math.min(100, percent)) + '%';
        }
      }
    }

    function offer(request, transfer, sequence, status) {
      if (flight?.request !== request || flight.xhr) return;
      if (status !== 'ok' || !Number.isSafeInteger(transfer) || transfer <= 0) {
        finish(request, status === 'ok' ? 'unavailable' : status, sequence);
        return;
      }
      const xhr = flight.xhr = new XMLHttpRequest();
      xhr.open('GET', 'tube-media?id=' + transfer);
      xhr.responseType = 'blob';
      xhr.onload = () => {
        const blob = xhr.status === 200 && xhr.response?.size ? xhr.response : null;
        finish(request, blob ? 'ok' : 'unavailable', sequence, blob);
      };
      xhr.onerror = () => finish(request, 'busy', sequence);
      xhr.send();
    }

    return {
      offer, progress,
      get(element, fields, receive, immediate = true) {
        const job = { element, fields, receive, attempt: 0 };
        if (immediate) queue.unshift(job);
        else {
          lazy.set(element, job);
          observer.observe(element);
        }
        pump();
      },
      url(element, blob) {
        const prior = leases.get(element);
        if (prior) URL.revokeObjectURL(prior);
        const url = URL.createObjectURL(blob);
        leases.set(element, url);
        return url;
      },
      prune() {
        for (const [element, url] of leases) {
          if (element.isConnected) continue;
          URL.revokeObjectURL(url);
          leases.delete(element);
        }
        for (const element of lazy.keys()) {
          if (element.isConnected) continue;
          observer.unobserve(element);
          lazy.delete(element);
        }
      },
      dispose() {
        disposed = true;
        observer.disconnect();
        if (flight) finish(flight.request, 'unavailable');
        for (const url of leases.values()) URL.revokeObjectURL(url);
        for (const timer of retries) clearTimeout(timer);
        retries.clear();
        leases.clear();
        queue.length = 0;
        lazy.clear();
      },
    };
  }

  function uploadFrame(sink, id, blob) {
    return new Promise((resolve, reject) => {
      if (frameReceipt) return reject(new Error('busy'));
      const clear = result => {
        clearTimeout(timer);
        frameReceipt?.ack?.(false);
        frameReceipt = null;
        if (result) resolve(); else reject(new Error('frame'));
      };
      const timer = setTimeout(() => clear(false), 20000);
      frameReceipt = { id, offset: 0, ack: null, clear };
      async function send() {
        for (let offset = 0; offset < blob.size; offset += 96 * 1024) {
          const bytes = new Uint8Array(await blob.slice(offset, offset + 96 * 1024).arrayBuffer());
          if (frameReceipt?.id !== id) return;
          const encoded = window.camera.encodeChunk(bytes);
          const accepted = await new Promise(done => {
            frameReceipt.offset = offset;
            frameReceipt.ack = done;
            sink.src = 'put?' + id + '.' + offset + '.' + blob.size + '.' + encoded;
          });
          if (!accepted) return;
        }
        if (frameReceipt?.id !== id) return;
        await window.deepTubeDone(id);
      }
      send().catch(() => {
        if (frameReceipt?.id === id) clear(false);
      });
    });
  }

  function create(destination, language, api) {
    const { node, button, time, mutate, request, navigate, account, textLength, refresh, nextRequest, encode, root, admin, t } = api;
    const w = words[language];
    const route = destination || { view: 'new' };
    const mode = route.view;
    const category = route.category || 'videos';
    const watched = mode === 'watch';
    const media = createMedia(node, root, nextRequest, encode);
    const frameSink = node(root, 'iframe', 'ls-bridge');
    frameSink.title = 'DeepTube frame';
    frameSink.hidden = true;
    mediaView = media;
    let unread = 0;
    let noticeButton;
    let data;
    let disposed = false;
    let activeDialog;
    const dialogs = [];
    let player;
    let watchLayout;
    let chatTimer;
    let chosenReply;
    let frameGrant;
    let updateSetup;

    function link(parent, text, view, id, css) {
      const result = node(parent, 'a', css || 'dt-link', text);
      const destination = { view, id };
      result.href = 'deeptube.dl' + path(destination);
      result.onclick = event => {
        event.preventDefault();
        navigate(destination);
      };
      return result;
    }

    const labelChannel = channel => channel?.display || (channel?.login ? '@' + channel.login : '');
    const handle = channel => channel?.login ? '@' + channel.login : '';
    function author(parent, channel) {
      if (channel?.id) link(parent, labelChannel(channel), 'channel', channel.id, 'dt-author');
      else node(parent, 'span', 'dt-author', labelChannel(channel));
    }

    function thumbnail(parent, available, target, id, alt = '') {
      if (!available) return null;
      const image = node(parent, 'img', 'dt-image');
      image.alt = alt;
      media.get(image, { target, id }, (status, _, blob) => {
        if (status === 'ok') {
          const url = media.url(image, blob);
          window.lagoonPresentArtwork(image, url, window.lagoonReadArtwork(blob));
        }
      }, false);
      return image;
    }

    function toolbar(parent) {
      const head = node(parent, 'header', 'dt-header');
      if (admin) {
        node(head, 'strong', 'dt-brand', w.moderate);
        const mod = node(parent, 'nav', 'dt-nav dt-modnav');
        mod.setAttribute('aria-label', w.moderate);
        for (const key of categories) {
          const tab = button(mod, w[key], 'tube-mod-' + key, () => navigate({ view: 'moderate', category: key }));
          tab.setAttribute('aria-pressed', String(category === key));
        }
        return;
      }
      link(head, 'DeepTube', 'new', null, 'dt-brand');
      const search = node(head, 'form', 'dt-search');
      const field = node(search, 'input');
      field.type = 'search';
      field.placeholder = w.searchPlaceholder;
      field.setAttribute('aria-label', w.searchPlaceholder);
      field.maxLength = 120;
      field.value = route.query || '';
      button(search, w.search, 'tube-search', null, { submit: true });
      search.onsubmit = event => {
        event.preventDefault();
        if (field.value.trim()) navigate({ view: 'search', query: field.value.trim() });
      };
      const nav = node(parent, 'nav', 'dt-nav');
      nav.setAttribute('aria-label', 'DeepTube');
      for (const item of [...editions, 'studio', 'notifications', 'settings']) {
        const label = item === 'settings' && data && !admin && !data.login ? t.guest : w[item];
        const control = link(nav, label, item, null, 'dt-chip');
        if (item === mode) control.setAttribute('aria-current', 'page');
        if (item === 'notifications') {
          noticeButton = control;
          badge(unread);
        }
      }
    }

    function badge(count) {
      unread = count;
      if (noticeButton) noticeButton.textContent = w.notifications + (count > 0 ? ' · ' + (count > 99 ? '99+' : count) : '');
    }

    function count(label, value) {
      return label + ' ' + new Intl.NumberFormat(language).format(Number(value) || 0);
    }

    function heading(parent, value) {
      const head = node(parent, 'div', 'dt-section-heading');
      node(head, 'h1', '', value);
      return head;
    }

    function cards(parent, videos) {
      if (!videos.length) {
        node(parent, 'p', 'dt-empty', mode === 'search' ? w.noResults : w.empty);
        return;
      }
      const grid = node(parent, 'div', 'dt-grid');
      for (const row of videos) {
        const card = node(grid, 'article', 'dt-card');
        const cover = link(card, '', 'watch', row.id, 'dt-poster');
        cover.setAttribute('aria-label', row.title);
        thumbnail(cover, row.thumb, 'thumb', row.id);
        if (row.live) node(cover, 'span', 'dt-live', w.onAir);
        else {
          const secs = Math.ceil((row.duration_ms || 0) / 1000);
          node(cover, 'span', 'dt-duration', Math.floor(secs / 60) + ':' + String(secs % 60).padStart(2, '0'));
        }
        link(card, row.title, 'watch', row.id, 'dt-card-title');
        author(card, row.author);
        const meta = node(card, 'div', 'dt-meta', count(w.views, row.views));
        time(meta, row.created);
      }
    }

    function channelCard(parent, channel, full = false) {
      const card = node(parent, 'article', full ? 'dt-channel dt-channel-full' : 'dt-channel');
      if (channel.style != null) {
        card.dataset.swatch = String(channel.style);
        card.classList.add('lw-channel');
        if (channel.motion) card.classList.add('lw-flow');
        if (channel.theme) card.dataset.channelTheme = channel.theme;
        if (channel.secondary != null) {
          const accent = node(card, 'span', 'dt-channel-accent');
          accent.dataset.swatch = String(channel.secondary);
          accent.setAttribute('aria-hidden', 'true');
        }
      }
      if (full && channel.banner) {
        const banner = node(card, 'div', 'dt-banner');
        thumbnail(banner, true, 'banner', channel.id);
      }
      const summary = node(card, 'div', 'dt-channel-summary');
      const avatar = node(summary, 'div', 'dt-avatar', labelChannel(channel).slice(0, 1));
      thumbnail(avatar, channel.avatar, 'avatar', channel.id);
      const bio = node(summary, 'div', 'dt-channel-bio');
      if (full) node(bio, 'h1', '', labelChannel(channel));
      else author(bio, channel);
      node(bio, 'p', 'dt-handle', handle(channel) + ' · ' + count(w.followers, channel.followers));
      if (channel.bio) node(bio, 'p', 'dt-description', channel.bio);
      if (full) {
        const actions = node(card, 'div', 'dt-actions');
        if (!admin && channel.own)
          button(actions, w.editChannel, 'tube-edit-channel', () => channelEditor(channel));
        else if (!admin && data.login)
          button(actions, channel.following ? w.unfollow : w.follow, 'tube-follow', () =>
            mutate(channel.following ? 'unfollow' : 'follow', { id: channel.id }), { primary: !channel.following });
        if (!admin && data.login && !channel.own) reportButton(actions, 'channel', channel.id, channel.version);
      }
    }

    function dialog(label) {
      const sheet = node(root, 'dialog', 'dt-dialog');
      const bar = node(sheet, 'header', 'dt-dialog-heading');
      node(bar, 'h2', '', label);
      button(bar, w.close, 'tube-close-dialog', () => sheet.close());
      const notice = node(sheet, 'p', 'dt-dialog-notice');
      notice.setAttribute('role', 'status');
      notice.hidden = true;
      activeDialog = sheet;
      dialogs.push(sheet);
      sheet.addEventListener('close', () => {
        sheet.remove();
        dialogs.splice(dialogs.indexOf(sheet), 1);
        activeDialog = dialogs.at(-1);
        media.prune();
      }, { once: true });
      sheet.showModal();
      return sheet;
    }

    function field(parent, label, value, limit, multiline = false, required = false) {
      const holder = node(parent, 'label', 'dt-field', label);
      const input = node(holder, multiline ? 'textarea' : 'input');
      input.value = value || '';
      input.maxLength = limit * 2;
      input.required = required;
      return input;
    }

    function valid(input, limit) {
      const length = textLength(input.value.trim());
      const ok = length <= limit && (!input.required || length > 0);
      input.setCustomValidity(ok ? '' : w.validation);
      if (!ok) input.reportValidity();
      input.oninput = () => input.setCustomValidity('');
      return ok;
    }

    function reportButton(parent, target, id, version) {
      return button(parent, w.report, 'tube-report', () => reason(w.report, text =>
        mutate('report', { target, id, text, ...(version ? { reply_id: version } : {}) }, () => {
          activeDialog?.close();
          const status = root.querySelector('.ls-status');
          status.textContent = w.reported;
          status.hidden = false;
        })));
    }

    function reason(label, onSubmit, type) {
      const sheet = dialog(label);
      const form = node(sheet, 'form', 'dt-editor');
      const input = field(form, w.reason, '', 500, true, true);
      let target, minutes;
      if (type === 'ban') {
        const who = node(form, 'label', 'dt-field', w.account + ' / ' + w.player);
        target = node(who, 'select');
        node(target, 'option', '', w.account).value = 'account';
        node(target, 'option', '', w.player).value = 'player';
        minutes = field(form, w.duration, '0', 7);
        minutes.type = 'number';
        minutes.min = '0';
        minutes.max = '5256000';
        minutes.step = '1';
      }
      button(form, w.confirm, 'tube-confirm', null, { submit: true, primary: true });
      form.onsubmit = event => {
        event.preventDefault();
        if (valid(input, 500))
          onSubmit(input.value.trim(), target?.value, Number(minutes?.value || 0));
      };
    }

    function confirm(label, onSubmit) {
      const sheet = dialog(label);
      const actions = node(sheet, 'div', 'dt-actions');
      button(actions, w.cancel, 'tube-cancel', () => sheet.close());
      button(actions, w.confirm, 'tube-confirm', onSubmit, { primary: true });
    }


    function gallery(video, onPick) {
      request('gallery', {}, response => {
        if (disposed) return;
        const sheet = dialog(video ? w.chooseClip : w.photo);
        const files = response.rows.filter(row => row.video === video);
        if (!files.length) node(sheet, 'p', 'dt-empty', w.galleryEmpty);
        const options = node(sheet, 'div', 'dt-gallery');
        for (const row of files) {
          const label = (row.camera ? w.fromCamera : w.fromComputer) + ' · ' + row.id;
          const item = button(options, label, 'tube-file-' + row.id, () => {
            sheet.close();
            onPick(row);
          });
          if (video) {
            node(item, 'small', '', Math.ceil(row.ms / 1000) + ' s');
          } else thumbnail(item, true, 'gallery', row.id, '');
        }
      }, () => {}, true);
    }

    function asset(parent, label, allowFrame, source) {
      const row = node(parent, 'div', 'dt-asset');
      node(row, 'strong', '', label);
      const selected = node(row, 'span', 'dt-handle', w.keep);
      const actions = node(row, 'div', 'dt-actions');
      let value = 0;
      const frameButton = allowFrame ? button(actions, w.frame, 'tube-cover-frame', () => {
        const fields = source();
        if (fields) selectFrame(fields, () => set(-2, w.selected));
      }) : null;
      function set(id, text) {
        value = id;
        selected.textContent = text;
      }
      button(actions, w.photo, 'tube-cover-photo', () => gallery(false, file => set(file.id, w.selected + ' · ' + file.id)));
      button(actions, w.drop, 'tube-cover-clear', () => set(-1, w.deleted));
      button(actions, w.keep, 'tube-cover-keep', () => set(0, w.keep));
      return {
        value: () => value,
        resetSource() {
          if (value === -2) set(0, w.keep);
          if (!frameButton) return;
          frameButton.disabled = !source();
          if (frameButton.disabled) frameButton.dataset.siteDisabled = 'true';
          else delete frameButton.dataset.siteDisabled;
        },
      };
    }

    function selectFrame(fields, onSaved) {
      const sheet = dialog(w.frame);
      node(sheet, 'p', 'dt-handle', w.frameHint);
      const video = node(sheet, 'video', 'dt-frame-video');
      localPlayback(video);
      video.muted = true;
      video.playsInline = true;
      const report = text => {
        error.textContent = text;
        error.hidden = !text;
      };
      const setBusy = busy => {
        if (busy) save.dataset.siteDisabled = 'true';
        else delete save.dataset.siteDisabled;
        save.disabled = busy;
      };
      const save = button(sheet, w.frameUse, 'tube-frame-use', async () => {
        if (video.readyState < 2 || video.seeking || !video.videoWidth || frameGrant) return;
        report('');
        setBusy(true);
        video.pause();
        const canvas = node(sheet, 'canvas');
        canvas.hidden = true;
        canvas.width = 640;
        canvas.height = 360;
        const scale = Math.min(canvas.width / video.videoWidth, canvas.height / video.videoHeight);
        const context = canvas.getContext('2d');
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(video, (640 - video.videoWidth * scale) / 2, (360 - video.videoHeight * scale) / 2,
          video.videoWidth * scale, video.videoHeight * scale);
        const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', 0.83));
        canvas.remove();
        if (!sheet.open) return;
        if (!blob?.size || blob.size > 512 * 1024) {
          report(w.frameFail);
          setBusy(false);
          return;
        }
        request('frame', fields, async response => {
          if (!sheet.open) return;
          if (!Number.isSafeInteger(response.grant) || response.grant <= 0) {
            report(w.frameFail);
            setBusy(false);
            return;
          }
          frameGrant = response.grant;
          try {
            await uploadFrame(frameSink, frameGrant, blob);
            if (!disposed && sheet.open) {
              onSaved();
              sheet.close();
            }
          } catch {
            if (sheet.open) report(w.frameFail);
          } finally {
            frameGrant = null;
            setBusy(false);
          }
        }, () => { report(w.frameFail); setBusy(false); });
      }, { primary: true, disabled: true });
      const error = node(sheet, 'p', 'dt-empty');
      error.hidden = true;
      error.setAttribute('role', 'alert');
      video.addEventListener('loadeddata', () => setBusy(false), { once: true });
      media.get(video, { target: fields.file ? 'gallery' : 'video', id: fields.file || fields.id }, (status, _, blob) => {
        if (status === 'ok') video.src = media.url(video, blob);
        else report(w.unavailable);
      });
    }

    function channelEditor(channel) {
      const sheet = dialog(w.editChannel);
      const form = node(sheet, 'form', 'dt-editor');
      const display = field(form, w.name, channel.display, 48, false, true);
      const bio = field(form, w.bio, channel.bio, 300, true);
      const avatar = asset(form, w.avatar, false);
      const cover = asset(form, w.banner, false);
      button(form, w.save, 'tube-channel-save', null, { submit: true, primary: true });
      form.onsubmit = event => {
        event.preventDefault();
        if (!valid(display, 48) || !valid(bio, 300)) return;
        mutate('channel_save', { display: display.value.trim(), bio: bio.value.trim(),
          avatar: avatar.value(), cover: cover.value() }, () => {
          sheet.close();
          refresh();
        });
      };
    }

    function announcement(parent, action, video, info) {
      const form = node(parent, 'form', 'dt-editor');
      let clip;
      const publish = action === 'publish';
      const live = action === 'start';
      const title = field(form, w.title, video?.title || info?.stream_title, 64, false, true);
      const description = field(form, w.description, video?.text, 500, true);
      if (publish) {
        const file = node(form, 'div', 'dt-asset');
        const name = node(file, 'span', 'dt-handle', w.chooseClip);
        button(file, w.chooseClip, 'tube-video-file', () => gallery(true, row => {
          clip = row;
          name.textContent = (clip.camera ? w.fromCamera : w.fromComputer) + ' · ' + clip.id;
          cover.resetSource();
          delete submit.dataset.siteDisabled;
          submit.disabled = false;
        }));
      }
      const cover = asset(form, w.thumb, !live, () => publish ? clip && { file: clip.id } : { id: video.id });
      cover.resetSource();
      const submit = button(form, live ? w.start : publish ? w.publish : w.save, 'tube-' + action,
        null, { submit: true, primary: true, disabled: publish || live && !info?.ready });
      form.onsubmit = event => {
        event.preventDefault();
        if (publish && !clip || live && !info?.ready) return;
        if (!valid(title, 64) || !valid(description, 500)) return;
        const fields = { title: title.value.trim(), text: description.value.trim(), cover: cover.value() };
        if (publish) fields.file = clip.id;
        if (video) fields.id = video.id;
        mutate(action, fields, response => {
          activeDialog?.close();
          if (response?.id && (publish || live)) navigate({ view: 'watch', id: response.id });
          else refresh();
        });
      };
      // Keep the existing form and asset picker (including their unsent values) on recheck.
      if (live) return next => {
        info = next;
        if (info.ready) delete submit.dataset.siteDisabled;
        else submit.dataset.siteDisabled = 'true';
        submit.disabled = !info.ready;
      };
    }

    function studio(parent) {
      heading(parent, w.studio);
      if (!data.login) {
        node(parent, 'p', 'dt-empty', w.signIn);
        account(parent);
        return;
      }
      const tools = node(parent, 'div', 'dt-actions');
      link(tools, w.myChannel, 'channel');
      if (!admin && window.lagoonStudio) {
        const drawer = node(parent, 'details', 'lw-studio-drawer');
        node(drawer, 'summary', '', language === 'ru' ? 'Плейлисты, оформление и управление студией' : 'Playlists and production studio');
        drawer.ontoggle = () => {
          if (!drawer.open || drawer.childElementCount > 1) return;
          window.lagoonStudio.edit(drawer, navigate);
        };
      }
      const columns = node(parent, 'div', 'dt-studio');
      const upload = node(columns, 'section', 'dt-studio-card');
      node(upload, 'h2', '', w.publish);
      announcement(upload, 'publish');
      const live = node(columns, 'section', 'dt-studio-card');
      node(live, 'h2', '', w.liveSetup);
      const setup = node(live, 'div', 'dt-live-setup');
      const status = node(setup, 'p', 'dt-handle', w.load);
      status.setAttribute('role', 'status');
      const body = node(setup, 'div', 'dt-live-form');
      button(live, w.checkSetup, 'tube-check-camera', read);
      let updateForm;
      function draw(info) {
        if (!setup.isConnected || disposed) return;
        status.textContent = info.active_id ? w.active : info.ready ? w.ready :
          setupMessage(language, info.issue) || w.prepare;
        if (info.active_id) {
          updateForm = null;
          body.replaceChildren();
          const actions = node(body, 'div', 'dt-actions');
          link(actions, w.open, 'watch', info.active_id);
          button(actions, w.stop, 'tube-stop', () => confirm(w.stop, () =>
            mutate('stop', { id: info.active_id }, () => {
              activeDialog?.close();
              read();
            })));
        } else if (updateForm) {
          updateForm(info);
        } else {
          body.replaceChildren();
          updateForm = announcement(body, 'start', null, info);
        }
      }
      function read() {
        request('gallery', {}, draw, () => {
          if (!setup.isConnected) return;
          status.textContent = w.galleryFail;
          updateForm?.({ ready: false });
        }, true);
      }
      // A linked camera can be framed by another player while this page is open.
      updateSetup = event => {
        if (!updateForm || disposed || !setup.isConnected) return;
        const state = event.detail;
        const issue = !state.streamLinked ? 'link' : state.streamIssue || (!state.streamMounted ? 'mount' : '');
        draw({ ready: state.streamReady, issue });
      };
      window.addEventListener('lagoon-camera-setup', updateSetup);
      setTimeout(() => !disposed && setup.isConnected && read(), 0);
    }

    function reactions(parent, kind, item) {
      for (const [reaction, label, n] of [['like', w.likes, item.likes], ['dislike', w.dislikes, item.dislikes]]) {
        const control = button(parent, count(label, n), 'tube-' + reaction, () =>
          mutate('react', { target: kind, id: item.id, reaction: item.reaction === reaction ? '' : reaction }),
          { disabled: admin || !data.login });
        control.setAttribute('aria-pressed', String(item.reaction === reaction));
      }
    }

    function watchPlayer(parent, video, preview = false, onEnded) {
      const frame = node(parent, 'div', 'dt-player');
      const output = node(frame, 'video');
      if (!preview && !admin) window.lagoonStudio?.overlay(frame, video, !!data.login, {
        logo: (layer, id) => thumbnail(layer, true, 'avatar', id, language === 'ru' ? 'Логотип канала' : 'Channel logo'),
        prune: () => media.prune(),
      });
      localPlayback(output);
      output.preload = 'metadata';
      const state = node(frame, 'p', 'dt-player-status', w.load);
      state.setAttribute('role', 'status');
      const controls = node(frame, 'div', 'dt-player-actions');
      const shell = frame.parentElement;
      const inline = shell.classList.contains('dt-stage');
      function toggle(expanded) {
        shell.classList.toggle('dt-expanded', expanded);
        if (inline && expanded) {
          shell.removeAttribute('open');
          shell.showModal();
        } else if (inline) {
          shell.close();
          shell.setAttribute('open', '');
        }
        expand.textContent = expanded ? w.collapse : w.expand;
        expand.setAttribute('aria-expanded', String(expanded));
      }
      const expand = button(controls, w.expand, 'tube-expand', () => toggle(!shell.classList.contains('dt-expanded')));
      const escape = event => {
        if (event.key === 'Escape' && shell.classList.contains('dt-expanded')) {
          event.preventDefault();
          event.stopPropagation();
          toggle(false);
        }
      };
      document.addEventListener('keydown', escape, true);
      const protectHidden = () => {
        if (document.hidden || !output.getClientRects().length) output.pause();
      };
      document.addEventListener('visibilitychange', protectHidden);
      output.addEventListener('play', protectHidden);
      let disposedPlayer = false;
      let timer;
      let live;
      let viewed = false;
      let watchedMs = 0;
      let clock = 0;
      let lastTime = output.currentTime;
      let visible = false;
      const visibility = new IntersectionObserver(entries => {
        visible = entries[0].isIntersecting;
      }, { threshold: 0.1 });
      visibility.observe(output);

      function status(text) {
        state.textContent = text;
        state.hidden = !text;
      }

      output.addEventListener('error', () => {
        if (!disposedPlayer) status(w.playerError);
      });
      if (video.live) {
        output.muted = true;
        live = livePlayer(output, () => status(w.playerError));
        button(controls, w.goLive, 'tube-live-edge', () => live.live());
        let sequence = 0;
        function pull() {
          if (disposedPlayer) return;
          if (document.hidden || !output.getClientRects().length) {
            timer = setTimeout(pull, 500);
            return;
          }
          media.get(output, { target: 'segment', id: video.id, after: sequence }, async (result, seq, blob) => {
            if (disposedPlayer) return;
            if (result === 'ended' || result === 'unavailable') {
              status(result === 'ended' ? w.ended : w.unavailable);
              live.end();
              onEnded?.();
              return;
            }
            if (result === 'signal') status(w.signal);
            if (result === 'ok') {
              sequence = seq;
              try {
                await live.append(blob);
                if (!disposedPlayer) status('');
              } catch {
                status(w.playerError);
              }
            }
            if (!disposedPlayer) timer = setTimeout(pull, result === 'wait' ? 250 : result === 'ok' ? 100 : 1000);
          });
        }
        pull();
      } else {
        if (video.thumb) {
          output.addEventListener('play', () => output.classList.add('dt-started'), { once: true });
          media.get(output, { target: preview && video.version ? 'vthumb' : 'thumb',
            id: preview && video.version ? video.version : video.id }, (result, _, blob) => {
            if (result === 'ok') {
              const url = media.url(frame, blob);
              window.lagoonPresentArtwork(output, url, window.lagoonReadArtwork(blob));
            }
          }, false);
        }
        media.get(output, { target: 'video', id: video.id }, (result, _, blob) => {
          if (result === 'ok') {
            output.src = media.url(output, blob);
            status('');
          } else status(w.unavailable);
        });
        if (!admin && !preview) {
          output.addEventListener('timeupdate', () => {
            const now = performance.now();
            const progressed = (output.currentTime - lastTime) * 1000;
            if (visible && !document.hidden && !output.paused && !output.seeking && progressed > 0 && clock)
              watchedMs += Math.min(progressed, now - clock, 500);
            lastTime = output.currentTime;
            clock = now;
            if (!viewed && watchedMs >= Math.min(10000, video.duration_ms / 2)) {
              request('viewed', { id: video.id }, () => { viewed = true; }, () => {});
            }
          });
        }
      }
      return {
        pause: () => output.pause(),
        dispose() {
          disposedPlayer = true;
          clearTimeout(timer);
          document.removeEventListener('keydown', escape, true);
          document.removeEventListener('visibilitychange', protectHidden);
          visibility.disconnect();
          output.pause();
          live?.dispose();
        },
      };
    }


    function watch(parent, video, rows, cursor, more) {
      if (!watchLayout) {
        heading(parent, video.title);
        const stage = node(parent, 'dialog', 'dt-stage');
        stage.setAttribute('open', '');
        stage.setAttribute('aria-label', video.title);
        player = watchPlayer(stage, video, false, () => {
          if (!watchLayout) return;
          watchLayout.ended = true;
          watchLayout.composer.replaceChildren();
          clearTimeout(chatTimer);
        });
        if (!video.live && !admin && data.login) window.lagoonStudio?.save(parent, video.id);
        const details = node(parent, 'section', 'dt-watch-detail');
        const discussion = node(parent, 'section', 'dt-discussion');
        const bar = node(discussion, 'div', 'dt-section-heading');
        node(bar, 'h2', '', video.live ? w.chat : w.comments);
        const composer = node(discussion, 'div', 'dt-composer');
        const list = node(discussion, 'div', 'dt-comments');
        watchLayout = { heading: parent.querySelector('h1'), details, composer, list, replyText: null };

        if (!admin && data.login) {
          const form = node(composer, 'form', 'dt-editor');
          watchLayout.replyText = node(form, 'button', 'dt-reply-to');
          watchLayout.replyText.hidden = true;
          watchLayout.replyText.type = 'button';
          watchLayout.replyText.onclick = () => {
            chosenReply = null;
            watchLayout.replyText.hidden = true;
          };
          const input = field(form, video.live ? w.message : w.comment, '', 500, true, true);
          watchLayout.input = input;
          button(form, w.send, 'tube-send-comment', null, { submit: true, primary: true });
          form.onsubmit = event => {
            event.preventDefault();
            if (!valid(input, 500)) return;
            mutate('comment', { id: video.id, text: input.value.trim(), ...(chosenReply ? { reply_id: chosenReply.id } : {}) },
              () => {
                input.value = '';
                chosenReply = null;
                watchLayout.replyText.hidden = true;
                refresh();
              });
          };
        } else if (!admin) link(composer, w.signIn, 'settings');
      }
      const { details, list } = watchLayout;
      watchLayout.heading.textContent = video.title;
      details.replaceChildren();
      const meta = node(details, 'div', 'dt-watch-meta');
      author(meta, video.author);
      time(meta, video.created);
      node(meta, 'span', 'dt-meta', count(w.views, video.views));
      if (video.text) node(details, 'p', 'dt-description', video.text);
      const buttons = node(details, 'div', 'dt-actions');
      if (!admin) reactions(buttons, 'video', video);
      if (!admin && data.login && !video.own) reportButton(buttons, 'video', video.id, video.version);
      if (admin && video.live) button(buttons, w.stop, 'tube-stop', () => modAction('stop', video.id));
      if (!admin && video.own) {
        if (video.live) button(buttons, w.stop, 'tube-stop', () => confirm(w.stop, () =>
          mutate('stop', { id: video.id }, () => navigate({ view: 'live' }))));
        else {
          button(buttons, w.edit, 'tube-edit', () => announcement(dialog(w.edit), 'edit', video));
          button(buttons, w.remove, 'tube-delete', () => confirm(w.remove, () =>
            mutate('delete', { id: video.id }, () => navigate({ view: 'new' }))));
        }
      }

      function commentList(localRows, before = 0) {
        const signature = JSON.stringify([localRows, before, !!data.login]);
        if (watchLayout.signature === signature) return;
        watchLayout.signature = signature;
        list.replaceChildren();
        if (!localRows.length) node(list, 'p', 'dt-empty', video.live ? w.chatEmpty : w.empty);
        for (const comment of localRows) {
          const entry = node(list, 'article', 'dt-comment');
          const line = node(entry, 'header', 'dt-comment-heading');
          author(line, comment.author);
          time(line, comment.created);
          if (comment.reply_login) node(entry, 'p', 'dt-reply-label', w.replying + ' @' + comment.reply_login);
          node(entry, 'p', 'dt-description', comment.deleted ? w.deleted : comment.text);
          if (comment.deleted) continue;
          const actions = node(entry, 'div', 'dt-actions');
          if (!admin) reactions(actions, 'comment', comment);
          if (admin || !data.login) continue;
          button(actions, w.reply, 'tube-reply', () => {
            chosenReply = comment;
            watchLayout.replyText.textContent = w.replying + ' ' + handle(comment.author) + ' ×';
            watchLayout.replyText.hidden = false;
            watchLayout.input.focus();
          });
          if (comment.own) button(actions, w.remove, 'tube-delete-comment', () => confirm(w.remove, () =>
            mutate('delete_comment', { id: comment.id }, () => {
              activeDialog?.close();
              refresh();
            })));
          else reportButton(actions, 'comment', comment.id);
        }
        if (before) button(list, w.more, 'tube-more-comments', more);
      }
      commentList(rows, cursor);
      clearTimeout(chatTimer);
      if (video.live && !admin && !watchLayout.ended) {
        function poll() {
          if (disposed || !parent.isConnected) return;
          if (!document.hidden && !activeDialog)
            request('watch', { id: video.id }, response => commentList(response.rows || []), () => {}, true);
          chatTimer = setTimeout(poll, 3000);
        }
        chatTimer = setTimeout(poll, 3000);
      }
    }

    function notifications(parent, rows) {
      const header = heading(parent, w.notifications);
      if (!data.login) {
        node(parent, 'p', 'dt-empty', w.signIn);
        account(parent);
        return;
      }
      if (rows.some(row => !row.read))
        button(header, w.allRead, 'tube-mark-read', () => mutate('mark_read', {}));
      if (!rows.length) node(parent, 'p', 'dt-empty', w.empty);
      for (const row of rows) {
        const entry = node(parent, 'article', 'dt-notice');
        if (!row.read) entry.dataset.unread = 'true';
        author(entry, row.author);
        node(entry, 'p', '', w[row.kind + 'Notice'] || '');
        if (row.video_id) link(entry, w.open, 'watch', row.video_id);
        time(entry, row.created);
      }
    }

    function modAction(action, id, kind) {
      const labels = { hide: w.hide, restore: w.restore, ban: w.ban, unban: w.unban,
        resolve_case: w.resolve, stop: w.stop };
      reason(labels[action], (text, target, minutes) =>
        mutate(action, { id, text, ...(kind ? { kind } : {}), ...(action === 'ban' ? { target, minutes } : {}) }, () => {
          activeDialog?.close();
          if (action === 'stop' && watched) navigate({ view: 'moderate', category: 'streams' });
          else refresh();
        }), action);
    }

    function moderation(parent, rows) {
      heading(parent, w[category]);
      if (!rows.length) node(parent, 'p', 'dt-empty', w.empty);
      for (const row of rows) {
        const list = node(parent, 'article', 'dt-mod-entry');
        const title = row.title || row.item_title || row.subject || row.login || row.item_login;
        const head = node(list, 'header', 'dt-section-heading');
        node(head, 'strong', '', (title ? title + ' · ' : '') + '#' + row.id);
        time(head, row.created);
        const person = [row.login && w.login + ' ' + row.login,
          row.actor_name && w.actor + ' ' + row.actor_name,
          row.actor_uid, row.character && w.character + ' ' + row.character].filter(Boolean).join(' · ');
        if (person) node(list, 'p', 'dt-handle', person);
        if (category === 'comments') node(list, 'p', 'dt-handle', (row.live ? w.chat : w.comments) + ' · #' + row.video_id);
        if (row.text) node(list, 'p', 'dt-description', row.text);
        if (row.item_text) node(list, 'blockquote', '', row.item_text);
        if (row.resolution) node(list, 'blockquote', '', row.resolution);
        const status = category === 'cases' ? row.resolved ? w.resolved : w.pending :
          row.deleted ? w.deleted : row.hidden ? w.hidden : '';
        if (status) node(list, 'p', 'dt-handle', status);
        const isCase = category === 'cases';
        const id = isCase ? row.item_id : row.id;
        const kind = isCase ? row.kind : ({ videos: 'video', streams: 'video', channels: 'channel', comments: 'comment' })[category];
        const visual = node(list, 'div', 'dt-mod-media');
        if (kind === 'channel') {
          thumbnail(visual, row.avatar, isCase ? 'vavatar' : 'avatar', isCase ? row.version : id, w.avatar);
          thumbnail(visual, row.banner, isCase ? 'vbanner' : 'banner', isCase ? row.version : id, w.banner);
        }
        if (kind === 'video' && isCase) thumbnail(visual, row.thumb, 'vthumb', row.version, w.thumb);
        const actions = node(list, 'div', 'dt-actions');
        if (category === 'bans') {
          if (row.active) button(actions, w.unban, 'tube-unban', () => modAction('unban', row.id));
          continue;
        }
        if (kind === 'video' && row.available !== false)
          button(actions, w.open, 'tube-watch-admin', () => {
            player?.dispose();
            const sheet = dialog(title || w.videos);
            player = watchPlayer(sheet, { id, live: category === 'streams' || row.live }, true);
            sheet.addEventListener('close', () => {
              player?.dispose();
              player = null;
            }, { once: true });
          });
        if (category === 'streams')
          button(actions, w.stop, 'tube-stop', () => modAction('stop', id));
        else if (kind && (!row.deleted || row.hidden) && !row.rotated && !isCase)
          button(actions, row.hidden ? w.restore : w.hide, 'tube-hide-or-restore', () =>
            modAction(row.hidden ? 'restore' : 'hide', id, kind));
        if (kind) button(actions, w.ban, 'tube-ban', () => modAction('ban', id, kind));
        if (isCase && !row.resolved) button(actions, w.resolve, 'tube-resolve', () => modAction('resolve_case', row.id));
      }
    }

    return {
      badge,
      status(text, error) {
        const notice = activeDialog?.querySelector('.dt-dialog-notice');
        if (!notice) return;
        notice.hidden = !error || !text;
        notice.textContent = text;
      },
      request() {
        if (admin) return [category, {}];
        if (mode === 'channel' || watched) return [mode, { id: route.id || 0 }];
        if (mode === 'notifications') return ['notifications', {}];
        return ['page', { target: editions.includes(mode) || mode === 'search' ? mode : 'new',
          ...(mode === 'search' ? { query: route.query } : {}) }];
      },
      error(code) {
        return ({
          upload_limit: language === 'en' ? 'Daily video allowance reached. Try again later.' : 'Лимит видео за последние сутки исчерпан. Попробуйте позже.',
          invalid_video: w.unavailable, tube_quota: language === 'en' ? 'DeepTube storage is full.' : 'Хранилище DeepTube заполнено.',
          no_signal: w.signal, stream_unavailable: w.prepare, not_ready: w.prepare,
        })[code];
      },
      render(parent, response, rows, cursor, more) {
        if (updateSetup) {
          window.removeEventListener('lagoon-camera-setup', updateSetup);
          updateSetup = null;
        }
        const ended = response?.unavailable && data?.video?.live;
        data = response;
        if (watched && response?.video && watchLayout) {
          watch(parent, response.video, rows, cursor, more);
          return;
        }
        if (watchLayout) {
          player?.dispose();
          player = null;
          watchLayout = null;
          clearTimeout(chatTimer);
        }
        parent.replaceChildren();
        media.prune();
        toolbar(parent);
        if (!response) {
          node(parent, 'p', 'dt-empty', w.load);
          return;
        }
        if (admin) moderation(parent, rows);
        else if (mode === 'settings') {
          heading(parent, w.settings);
          account(parent);
          if (data.login) link(parent, w.myChannel, 'channel');
        } else if (mode === 'studio') studio(parent);
        else if (mode === 'notifications') notifications(parent, rows);
        else if (watched) {
          if (response.video) watch(parent, response.video, rows, cursor, more);
          else node(parent, 'p', 'dt-empty', ended ? w.ended : w.unavailable);
          return;
        } else if (mode === 'channel') {
          if (response.channel) {
            channelCard(parent, response.channel, true);
            cards(parent, rows);
          } else node(parent, 'p', 'dt-empty', w.empty);
        } else {
          heading(parent, mode === 'search' ? w.search + ' · ' + route.query : w[mode]);
          for (const channel of response.channels || []) channelCard(parent, channel);
          if (rows.length || !response.channels?.length) cards(parent, rows);
        }
        if (cursor) button(parent, w.more, 'tube-more', more);
      },
      pause() {
        player?.pause();
        for (const sheet of dialogs) sheet.querySelector('video')?.pause();
      },
      dispose() {
        disposed = true;
        if (updateSetup) window.removeEventListener('lagoon-camera-setup', updateSetup);
        clearTimeout(chatTimer);
        for (const sheet of [...dialogs].reverse()) sheet.close();
        player?.dispose();
        media.dispose();
        if (mediaView === media) mediaView = null;
        if (frameGrant && frameReceipt?.id === frameGrant) frameReceipt.clear(false);
      },
    };
  }

  window.deepTube = {
    badge: count => window.lagoonSites?.deepTubeBadge(count),
    progress: (...args) => mediaView?.progress(...args),
    media: (...args) => mediaView?.offer(...args),
    ack(value) {
      const receipt = frameReceipt;
      if (!receipt || !value.startsWith('ack.' + receipt.id + '.' + receipt.offset + '.')) return false;
      const ok = value.endsWith('.1');
      receipt.ack?.(ok);
      receipt.ack = null;
      if (!ok) receipt.clear(false);
      return true;
    },
    frame(id, accepted) {
      if (frameReceipt?.id === id) frameReceipt.clear(accepted);
    },
  };
  window.lagoonDeepTube = { parse, path, create, setupMessage };
})();
