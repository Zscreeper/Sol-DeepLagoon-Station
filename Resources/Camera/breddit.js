(() => {
  'use strict';

  const boards = ['b', 'news', 'trade', 'tech', 'art', 'sos'];
  const reserved = new Set(['search', 'moderate', 'settings']);
  const isBoard = value => /^[a-z0-9_]{1,16}$/.test(value || '') && !reserved.has(value);
  const moderation = ['boards', 'threads', 'posts', 'reports', 'bans', 'journal'];
  const id = value => /^[1-9]\d*$/.test(String(value)) && Number.isSafeInteger(Number(value)) ? Number(value) : 0;
  const words = {
    ru: {
      home: 'Все доски', catalog: 'Каталог', archive: 'Архив', account: 'Аккаунт', guest: 'Вы не вошли',
      search: 'Найти', query: 'Заголовок или текст', results: 'Результаты поиска', empty: 'Тут пока нет тем.',
      noResults: 'Ничего не найдено.', unavailable: 'Тема недоступна.', boardUnavailable: 'Доска недоступна.', missingReply: 'Ответ недоступен.',
      newThread: 'Новая тема', reply: 'Ответить', title: 'Заголовок', message: 'Сообщение', send: 'Отправить',
      signed: 'Подписать как', spoiler: 'Скрыть фото под спойлером', spoilerShort: 'Спойлер', sage: 'Не поднимать тему', pin: 'Закреплена',
      closed: 'Тема закрыта', archived: 'Тема в архиве', deleted: 'Сообщение удалено', anonymous: 'Аноним',
      replies: 'Ответы', backlinks: 'В ответ', viewPhoto: 'Открыть снимок', reveal: 'Показать снимок', photo: 'Снимок',
      attach: 'Прикрепить снимки', gallery: 'Выбор снимков', device: 'Галерея устройства', camera: 'Камера',
      noPhotos: 'На устройстве и подключённой камере нет снимков.', photoError: 'Снимок недоступен.',
      photoQuota: 'Хранилище снимков заполнено.', removePhoto: 'Убрать снимок', usePhotos: 'Прикрепить',
      older: 'Предыдущие ответы', more: 'Показать ещё', continueSearch: 'Продолжить поиск', partialSearch: 'В просмотренном диапазоне совпадений пока нет.', newReplies: 'Новые ответы', toLatest: 'К новым ответам',
      report: 'Пожаловаться', reported: 'Жалоба отправлена.', reportReason: 'Причина жалобы', reportSend: 'Отправить жалобу',
      cancel: 'Отмена', delete: 'Удалить', confirmDelete: 'Удалить это сообщение?', close: 'Закрыть',
      limits: 'До 2 000 символов и 4 снимков. Можно отправить только снимки.',
      emptyPost: 'Добавьте текст или снимок.', titleRequired: 'Введите заголовок темы.',
      tooLong: 'Сообщение должно содержать до 2 000 символов.', cooldownThread: 'Новую тему можно создавать раз в 5 минут.',
      cooldownReply: 'Ответ можно отправить раз в 10 секунд.', cooldownReport: 'Жалобу можно отправить раз в минуту.',
      hidden: 'Сообщение скрыто', archivedLabel: 'В архиве', closedLabel: 'Закрыта', selected: 'Выбрано',
    },
    en: {
      home: 'All boards', catalog: 'Catalog', archive: 'Archive', account: 'Account', guest: 'You are signed out',
      search: 'Search', query: 'Title or text', results: 'Search results', empty: 'No threads here yet.',
      noResults: 'No results found.', unavailable: 'This thread is unavailable.', boardUnavailable: 'This board is unavailable.', missingReply: 'Reply unavailable.',
      newThread: 'New thread', reply: 'Reply', title: 'Title', message: 'Message', send: 'Post',
      signed: 'Post as', spoiler: 'Hide photos behind a spoiler', spoilerShort: 'Spoiler', sage: 'Do not bump this thread', pin: 'Pinned',
      closed: 'This thread is closed', archived: 'This thread is archived', deleted: 'Post deleted', anonymous: 'Anonymous',
      replies: 'Replies', backlinks: 'Replies to this post', viewPhoto: 'Open photo', reveal: 'Reveal photo', photo: 'Photo',
      attach: 'Attach photos', gallery: 'Choose photos', device: 'Device gallery', camera: 'Camera',
      noPhotos: 'No photos on this device or connected camera.', photoError: 'Photo unavailable.',
      photoQuota: 'Photo storage is full.', removePhoto: 'Remove photo', usePhotos: 'Attach',
      older: 'Previous replies', more: 'Show more', continueSearch: 'Continue searching', partialSearch: 'No matches in the range searched so far.', newReplies: 'New replies', toLatest: 'Go to new replies',
      report: 'Report', reported: 'Report submitted.', reportReason: 'Reason for reporting', reportSend: 'Submit report',
      cancel: 'Cancel', delete: 'Delete', confirmDelete: 'Delete this post?', close: 'Close',
      limits: 'Up to 2,000 characters and 4 photos. Photo-only posts are allowed.',
      emptyPost: 'Add text or a photo.', titleRequired: 'Enter a thread title.',
      tooLong: 'Posts may contain up to 2,000 characters.', cooldownThread: 'You can create a thread every 5 minutes.',
      cooldownReply: 'You can post a reply every 10 seconds.', cooldownReport: 'You can submit a report once per minute.',
      hidden: 'Post hidden', archivedLabel: 'Archived', closedLabel: 'Closed', selected: 'Selected',
    },
  };

  function parse(pathname, query) {
    const parts = pathname.toLowerCase().replace(/^\/|\/$/g, '').split('/');
    const [page, key, tail] = parts;
    const params = new URLSearchParams(query);
    if (!page && !query) return { view: 'home' };
    if (['settings', 'collection', 'replies'].includes(page) && parts.length === 1 && !query) return { view: page };
    if (page === 'collection' && id(key) && parts.length === 2 && !query) return { view: page, id: id(key) };
    if (page === 'moderate' && !query && parts.length <= 3 && (!key || moderation.includes(key))) {
      const result = { view: 'moderate', category: key || 'boards' };
      if (!tail) return result;
      if (key === 'posts' && id(tail)) return { ...result, id: id(tail) };
      if (key === 'threads' && isBoard(tail)) return { ...result, board: tail };
      return null;
    }
    if (page === 'search' && parts.length === 1) {
      const board = params.get('board') || '';
      if ([...params.keys()].some(field => !['q', 'board'].includes(field) || params.getAll(field).length > 1) ||
          board && !isBoard(board)) return null;
      return { view: 'search', query: (params.get('q') || '').trim().slice(0, 120), board };
    }
    if (!isBoard(page) || parts.length > 3) return null;
    if (key === 'thread' && id(tail)) {
      if (query && (params.size !== 1 || !id(params.get('reply')))) return null;
      return { view: 'thread', board: page, id: id(tail), focus: id(params.get('reply')) };
    }
    const filter = params.get('filter') || '';
    if (query && (params.size !== 1 || !['images', 'open', 'unanswered', 'signed'].includes(filter)) || parts.length > 2 || key && !['catalog', 'archive'].includes(key)) return null;
    return { view: key || 'board', board: page, filter };
  }

  function path(route) {
    switch (route?.view) {
      case 'board': case 'catalog': case 'archive': return '/' + route.board + '/' + (route.view === 'board' ? '' : route.view) +
        (route.filter ? '?filter=' + route.filter : '');
      case 'thread': return '/' + route.board + '/thread/' + route.id + (route.focus ? '?reply=' + route.focus : '');
      case 'moderate': return '/moderate/' + (route.category || 'boards') + (route.id ? '/' + route.id : route.board ? '/' + route.board : '');
      case 'collection': return '/collection' + (route.id ? '/' + route.id : '');
      case 'settings': case 'replies': return '/' + route.view;
      case 'search': {
        const params = new URLSearchParams();
        if (route.query) params.set('q', route.query);
        if (route.board) params.set('board', route.board);
        return '/search' + (params.size ? '?' + params : '');
      }
      default: return '';
    }
  }

  function shape(route) {
    switch (route.view) {
      case 'board': case 'catalog': case 'archive': return ['board', { board: route.board,
        ...(route.view === 'archive' ? { kind: 'archive' } : {}), ...(route.filter ? { target: route.filter } : {}) }];
      case 'collection': return ['collection', route.id ? { id: route.id } : {}];
      case 'replies': return ['replies', {}];
      case 'thread': return ['thread', { id: route.id, ...(route.focus ? { reply_id: route.focus } : {}) }];
      case 'search': return route.query ? ['search', { query: route.query, ...(route.board ? { board: route.board } : {}) }] : ['page', {}];
      default: return ['page', {}];
    }
  }

  function create(destination, lang, api) {
    let route = destination || { view: 'home' };
    const w = words[lang] || words.en;
    const extra = lang === 'ru'
      ? { collection: 'Подборка', add: 'В подборку', remove: 'Убрать из подборки', replies: 'Ответы вам', unread: 'Новое', markRead: 'Прочитано', theme: 'Тема', accent: 'Цвет подписи', standard: 'Стандарт', filter: 'Фильтр', filters: ['Все ветки', 'Со снимками', 'Открытые'] }
      : { collection: 'Collection', add: 'Add to collection', remove: 'Remove from collection', replies: 'Replies to you', unread: 'New', markRead: 'Mark as read', theme: 'Theme', accent: 'Signature color', standard: 'Default', filter: 'Filter', filters: ['All threads', 'With photos', 'Open'] };
    const saved = lang === 'ru'
      ? { named: 'Подборки', base: 'Сохранённые ветки', create: 'Новая подборка', title: 'Название подборки', edit: 'Переименовать', drop: 'Удалить подборку', unanswered: 'Без ответов', signed: 'С подписью' }
      : { named: 'Collections', base: 'Saved threads', create: 'New collection', title: 'Collection name', edit: 'Rename', drop: 'Delete collection', unanswered: 'Unanswered', signed: 'Signed threads' };
    const { root, node, button, request, navigate, media, time } = api;
    let host, model, section, accountPanel, modal, composer, list, reportForm, activeComposer = false;
    let draft = freshDraft();
    let rows = [];
    let seen = new Map();
    let localBacklinks = new Map();
    let renderedFocus = 0;
    let streamTail = 0;
    let prev = 0;
    let newCount = 0;
    let newNotice;
    let newFirst;
    let timer;
    let queued = false;
    let disposed = false;
    let hardRefresh = false;
    let sending = '';
    const revealed = new Set();
    const reports = new Set();

    function freshDraft() {
      return { title: '', text: '', signed: false, sage: false, spoiler: false, photos: [] };
    }

    function action(parent, label, name, onClick, options = {}) {
      const b = button(parent, label, 'br-' + name, onClick, options);
      b.className = 'br-button' + (options.primary ? ' br-primary' : '');
      return b;
    }

    function labelOf(board) {
      const details = typeof board === 'object' && board || model?.boards?.find(entry => entry.id === board);
      return (lang === 'en' && details?.name_en || details?.name) || '/' + (details?.id || board) + '/';
    }

    function read(name, data, success, failure, reading = true) {
      if (disposed || api.busy?.()) return;
      sending = name;
      request(name, data, response => {
        sending = '';
        if (!disposed) success?.(response);
      }, response => {
        if (name === sending) {
          sending = '';
          if (!disposed) failure?.(response);
        }
      }, reading);
    }

    function nav(parent, text, next) {
      const link = action(parent, text, 'nav', () => navigate(next));
      if (route.view === next.view && (route.board || '') === (next.board || '')) link.setAttribute('aria-current', 'page');
      return link;
    }

    function shell() {
      host.replaceChildren();
      media?.prune();
      const page = node(host, 'div', 'br-shell');
      if (model.capabilities?.style?.theme) page.dataset.theme = model.capabilities.style.theme;
      const currentBoard = ['board', 'catalog', 'archive', 'thread'].includes(route.view) &&
        model.boards?.find(board => board.id === route.board);
      if (currentBoard?.theme) page.dataset.boardTheme = currentBoard.theme;
      if (currentBoard?.accent) page.dataset.boardAccent = currentBoard.accent;
      const mast = node(page, 'header', 'br-mast');
      const title = node(mast, 'h1');
      action(title, 'Breddit', 'home', () => navigate({ view: 'home' })).className = 'br-brand';
      accountPanel = node(mast, 'div', 'br-account');
      const signed = model?.login || '';
      if (route.view !== 'settings') node(accountPanel, 'span', 'br-meta', signed ? '@' + signed : w.guest);
      nav(accountPanel, w.account, { view: 'settings' });
      if (model.capabilities?.collection || model.capabilities?.saved) nav(accountPanel, saved.named, { view: 'collection' });
      if (model.capabilities?.replies) nav(accountPanel, extra.replies, { view: 'replies' });

      const navRow = node(page, 'div', 'br-nav');
      const bar = node(navRow, 'nav', 'br-actions');
      bar.setAttribute('aria-label', w.home);
      const serverBoards = Array.isArray(model.boards) ? model.boards : boards.map(id => ({ id }));
      for (const board of serverBoards) {
        const link = nav(bar, '/' + board.id + '/', { view: 'board', board: board.id });
        link.title = labelOf(board);
        if (route.board === board.id && route.view !== 'search') link.setAttribute('aria-current', 'page');
      }
      const search = node(navRow, 'form', 'br-search');
      const input = node(search, 'input');
      input.type = 'search';
      input.placeholder = w.query;
      input.setAttribute('aria-label', w.query);
      input.maxLength = 120;
      input.value = route.query || '';
      action(search, w.search, 'search', null, { submit: true });
      search.addEventListener('submit', event => {
        event.preventDefault();
        const query = input.value.trim();
        if (query) navigate({ view: 'search', board: route.board || '', query });
      });
      section = node(page, 'main', 'br-main');
      const banner = currentBoard && (lang === 'ru' ? currentBoard.banner || currentBoard.banner_en : currentBoard.banner_en || currentBoard.banner);
      if (banner || currentBoard?.theme) node(section, 'p', 'br-board-banner', banner || labelOf(currentBoard));
    }

    function top(title, controls) {
      const line = node(section, 'div', 'br-section');
      node(line, 'h2', '', title);
      if (controls) controls(node(line, 'div', 'br-actions'));
    }

    function open(label) {
      modal?.close();
      const dialog = node(root, 'dialog', 'br-dialog');
      modal = dialog;
      const title = node(dialog, 'header', 'br-dialog-head');
      node(title, 'h2', '', label);
      action(title, w.close, 'close', () => dialog.close());
      dialog.setAttribute('aria-label', label);
      dialog.addEventListener('close', () => {
        dialog.remove();
        if (modal === dialog) modal = null;
        media?.prune();
      });
      dialog.showModal();
      return dialog;
    }

    function photo(parent, fields, alt, classes = '', onError) {
      const img = node(parent, 'img', 'br-image ' + classes);
      img.alt = alt;
      media?.add(img, { site: 14, ...fields }, (url, credits) => {
        if (url) window.lagoonPresentArtwork(img, url, credits);
        else {
          img.remove();
          onError?.();
        }
      });
      return img;
    }

    function attachments(parent, post) {
      const count = Array.isArray(post.photos) ? post.photos.length : Number(post.photos) || 0;
      if (!count) return;
      const grid = node(parent, 'div', 'br-media');
      for (let slot = 0; slot < count; slot++) {
        const fields = { target: 'post', id: post.id, slot };
        const key = post.id + ':' + slot;
        const showPhoto = () => {
          const preview = open(w.photo);
          photo(preview, fields, w.photo, 'br-full', () => node(preview, 'p', 'br-meta', w.photoError));
        };
        const button = action(grid, '', 'photo', () => {
          if (post.spoiler && !revealed.has(key)) {
            revealed.add(key);
            paint();
          } else showPhoto();
        });
        function paint() {
          button.replaceChildren();
          const hidden = post.spoiler && !revealed.has(key);
          button.setAttribute('aria-label', (hidden ? w.reveal : w.viewPhoto) + ' ' + (slot + 1));
          if (hidden) node(button, 'span', 'br-spoiler', w.reveal);
          else photo(button, { ...fields, preview: true }, w.photo, '', () => node(button, 'span', '', w.photoError));
        }
        paint();
      }
    }

    function threadRoute(post, focus = 0) {
      return { view: 'thread', board: post.board || model.thread?.board || route.board, id: post.thread_id || post.id, focus };
    }

    function focusPost(thread, reply) {
      if (route.view === 'thread' && route.id === thread && seen.has(reply)) {
        const target = list?.querySelector('[data-br-post="' + reply + '"]') ||
          section.querySelector('[data-br-post="' + reply + '"]');
        if (target) {
          api.replaceRoute?.({ ...route, focus: reply === thread ? 0 : reply });
          highlight(target);
          return;
        }
      }
      navigate({ view: 'thread', board: model.thread?.board || route.board, id: thread, focus: reply === thread ? 0 : reply });
    }

    function highlight(target) {
      section.querySelector('.br-focused')?.classList.remove('br-focused');
      target.classList.add('br-focused');
      target.tabIndex = -1;
      target.focus({ preventScroll: true });
      requestAnimationFrame(() => { if (target.isConnected) target.scrollIntoView({ block: 'center' }); });
    }

    function body(parent, post, links = true) {
      const content = node(parent, 'div', 'br-message');
      const text = String(post.text || '');
      for (const line of text.split('\n')) {
        const p = node(content, 'div', line.startsWith('>') && !line.startsWith('>>') ? 'br-quote' : '');
        p.dir = 'auto';
        if (!links) {
          p.textContent = line;
          continue;
        }
        let offset = 0;
        for (const match of line.matchAll(/>>([1-9]\d*)(?![0-9])/g)) {
          const target = id(match[1]);
          if (!target) continue;
          p.append(document.createTextNode(line.slice(offset, match.index)));
          action(p, match[0], 'jump', () => focusPost(post.thread_id || route.id, target)).className = 'br-inline';
          offset = match.index + match[0].length;
        }
        p.append(document.createTextNode(line.slice(offset)));
        if (!line) p.append(document.createElement('br'));
      }
    }

    function badge(parent, label) {
      return node(parent, 'span', 'br-badge', label);
    }

    function postStates(parent, thread) {
      if (thread.pinned) badge(parent, w.pin);
      if (thread.archived) badge(parent, w.archivedLabel);
      if (thread.closed) badge(parent, w.closedLabel);
    }

    function report(post, trigger) {
      reportForm?.remove();
      const form = node(trigger.closest('.br-post'), 'form', 'br-form br-report');
      reportForm = form;
      const label = node(form, 'label', '', w.reportReason);
      const input = node(label, 'textarea');
      input.required = true;
      input.maxLength = 500;
      input.rows = 3;
      const actions = node(form, 'div', 'br-actions');
      action(actions, w.reportSend, 'send-report', null, { submit: true, primary: true });
      action(actions, w.cancel, 'cancel-report', () => { form.remove(); trigger.focus(); });
      function sent() {
        reports.add(post.id);
        form.remove();
        trigger.replaceWith(node(trigger.parentElement, 'span', 'br-meta', w.reported));
      }
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = input.value.trim();
        if (text) read('report', { id: post.id, text }, sent, response => {
          if (response?.error === 'already_done') sent();
        }, false);
      });
      input.focus();
    }

    function post(parent, item, isRoot = false) {
      const panel = node(parent, 'article', 'br-post' + (isRoot ? ' br-root-post' : ''));
      panel.dataset.brPost = item.id;
      if (item.login && item.accent) panel.dataset.accent = item.accent;
      const header = node(panel, 'div', 'br-post-head');
      const author = item.login ? '@' + item.login : w.anonymous + (item.anon_id ? ' #' + item.anon_id : '');
      if (!item.deleted && !item.hidden) node(header, 'strong', 'br-author', author);
      action(header, '№' + item.id, 'post-number',
        () => focusPost(item.thread_id || route.id, item.id)).className = 'br-inline br-index';
      time(header, item.created);
      if (item.sage) badge(header, 'sage');
      if (item.deleted || item.hidden) {
        node(panel, 'p', 'br-meta', item.hidden ? w.hidden : w.deleted);
        return panel;
      }
      if (item.text) body(panel, item);
      attachments(panel, item);
      const controls = node(panel, 'div', 'br-actions br-post-tools');
      if (!model.thread?.closed && !model.thread?.archived)
        action(controls, w.reply, 'quote', () => quote(item.id));
      if (item.own && !model.thread?.archived) action(controls, w.delete, 'delete', () => {
        const dialog = open(w.confirmDelete);
        const actions = node(dialog, 'div', 'br-actions');
        action(actions, w.cancel, 'cancel-delete', () => dialog.close()).focus();
        action(actions, w.delete, 'confirm-delete', () => {
          dialog.close();
          read('delete', { id: item.id }, () => {
            hardRefresh = true;
            if (route.focus === item.id) {
              route = { ...route, focus: 0 };
              api.replaceRoute?.(route);
            }
            api.refresh();
          }, undefined, false);
        }, { primary: true });
      });
      if (item.reported || reports.has(item.id)) node(controls, 'span', 'br-meta', w.reported);
      else {
        const trigger = action(controls, w.report, 'report', () => report(item, trigger));
      }
      const refs = node(controls, 'span', 'br-backlinks');
      refs.setAttribute('aria-label', w.backlinks);
      drawBacklinks(refs, item);
      return panel;
    }

    function remember(row) {
      seen.set(row.id, row);
      if (row.deleted || row.hidden) return;
      for (const quote of row.quotes || []) {
        const target = id(quote?.id ?? quote);
        if (!target) continue;
        if (!localBacklinks.has(target)) localBacklinks.set(target, new Set());
        localBacklinks.get(target).add(row.id);
      }
    }

    function drawBacklinks(element, item) {
      element.replaceChildren();
      const refs = new Set([...(item.backlinks || []).map(value => id(value?.id ?? value)).filter(Boolean),
        ...(localBacklinks.get(item.id) || [])]);
      for (const back of [...refs].sort((a, b) => b - a).slice(0, 60))
        action(element, '>>' + back, 'backlink', () => focusPost(item.thread_id || route.id, back)).className = 'br-inline';
      if (item.backlinks_more || refs.size > 60) node(element, 'span', 'br-meta', '…');
    }
    function boardLinks() {
      const current = route.board || model.thread?.board;
      return controls => {
        if (route.view === 'thread' || route.view === 'archive')
          nav(controls, w.catalog, { view: 'catalog', board: current });
        if (route.view !== 'archive') nav(controls, w.archive, { view: 'archive', board: current });
      };
    }

    function cards() {
      const collections = route.view === 'collection';
      const current = collections && model.collections?.find(list => list.id === route.id);
      top(collections ? current?.title || saved.base : '/' + route.board + '/ · ' + labelOf(model.board || route.board), controls => {
        if (collections) {
          const label = node(controls, 'label', 'br-meta', saved.named);
          const select = node(label, 'select');
          node(select, 'option', '', saved.base).value = '0';
          for (const list of model.collections || []) node(select, 'option', '', list.title).value = String(list.id);
          select.value = String(route.id || 0);
          select.addEventListener('change', () => navigate({ view: 'collection', id: Number(select.value) }));
          if (model.capabilities?.collection) action(controls, saved.create, 'collection-new', () => editCollection());
          if (current) {
            action(controls, saved.edit, 'collection-rename', () => editCollection(current));
            action(controls, saved.drop, 'collection-delete', () => {
              const dialog = open(saved.drop);
              node(dialog, 'p', '', current.title);
              action(dialog, api.t.confirm, 'collection-delete-confirm', () => read('collection_delete', { id: current.id }, () => {
                dialog.close();
                navigate({ view: 'collection' });
              }, undefined, false), { primary: true });
            });
          }
          return;
        }
        if (model.capabilities?.filters) {
          const label = node(controls, 'label', 'br-meta', extra.filter);
          const select = node(label, 'select');
          ['', 'images', 'open'].forEach((value, i) => { node(select, 'option', '', extra.filters[i]).value = value; });
          for (const filter of ['unanswered', 'signed']) node(select, 'option', '', saved[filter]).value = filter;
          select.value = route.filter || '';
          select.addEventListener('change', () => navigate({ ...route, filter: select.value }));
        }
        if (route.view === 'archive') nav(controls, w.catalog, { view: 'catalog', board: route.board });
        else {
          nav(controls, w.archive, { view: 'archive', board: route.board });
          action(controls, w.newThread, 'new', () => {
            activeComposer = !activeComposer;
            composer.hidden = !activeComposer;
            if (activeComposer) composer.querySelector('input').focus();
          }, { primary: true });
        }
      });
      if (!collections && route.view !== 'archive') {
        composer = node(section, 'div', 'br-composer');
        composer.hidden = !activeComposer;
        edit(composer, true);
      }
      const grid = node(section, 'div', 'br-catalog');
      if (!rows.length) node(grid, 'p', 'br-meta', w.empty);
      for (const row of rows) {
        const card = node(grid, 'article', 'br-card');
        const text = node(card, 'div', 'br-card-text');
        const flags = node(text, 'div', 'br-flags');
        postStates(flags, row);
        if (!flags.childNodes.length) flags.remove();
        const title = node(text, 'h3');
        action(title, row.title || w.deleted, 'open-thread', () => navigate(threadRoute(row))).className = 'br-headline';
        if (row.text && !row.deleted) node(text, 'p', 'br-excerpt', row.text);
        const info = node(text, 'div', 'br-card-meta', w.replies + ' ' + (row.replies ?? 0) + ' · ');
        if (collections) action(info, extra.remove, 'uncollect', () =>
          read('collect', { id: row.id, ...(route.id ? { reply_id: route.id } : {}) }, () => api.refresh(), undefined, false));
        time(info, row.bumped || row.created);
        if (row.cover && !row.deleted) {
          const preview = action(card, '', 'open-thumb', () => navigate(threadRoute(row)));
          preview.className = 'br-thumb';
          preview.setAttribute('aria-label', row.title || w.photo);
          if (row.spoiler) node(preview, 'span', 'br-spoiler', w.spoilerShort);
          else photo(preview, { target: 'post', id: row.id, slot: 0, preview: true }, '', '',
            () => node(preview, 'span', 'br-spoiler', w.photoError));
        }
      }
    }

    function editCollection(list = null) {
      const dialog = open(list ? saved.edit : saved.create);
      const field = node(dialog, 'label', 'br-field', saved.title);
      const input = node(field, 'input');
      input.maxLength = 48;
      input.value = list?.title || '';
      action(dialog, api.t.confirm, 'collection-save', () => {
        const title = input.value.trim();
        if (!title) { input.focus(); return; }
        read('collection_save', { title, ...(list ? { id: list.id } : {}) }, () => {
          dialog.close();
          api.refresh();
        }, undefined, false);
      }, { primary: true });
    }

    function home() {
      top(w.home);
      const grid = node(section, 'div', 'br-boards');
      const availableBoards = Array.isArray(model.boards) ? model.boards.map(board => board.id) : boards;
      for (const slug of availableBoards) {
        const link = action(grid, '', 'open-board', () => navigate({ view: 'board', board: slug }));
        link.className = 'br-board';
        const theme = model.boards?.find(board => board.id === slug)?.theme;
        if (theme) link.dataset.boardTheme = theme;
        node(link, 'strong', 'br-board-code', '/' + slug + '/');
        const name = labelOf(slug);
        if (name !== '/' + slug + '/') node(link, 'span', '', name);
      }
    }

    function searchResults() {
      top(w.results);
      if (!route.query || !rows.length) {
        node(section, 'p', 'br-meta', model.next ? w.partialSearch : w.noResults);
        return;
      }
      const results = node(section, 'div', 'br-results');
      for (const result of rows) {
        const row = node(results, 'article', 'br-card');
        const wrap = node(row, 'div', 'br-card-text');
        const title = node(wrap, 'h3');
        action(title, result.title || '№' + result.thread_id, 'search-open', () => navigate(
          threadRoute(result, result.id === result.thread_id ? 0 : result.id))).className = 'br-headline';
        if (result.text) node(wrap, 'p', 'br-excerpt', result.text);
        const info = node(wrap, 'div', 'br-card-meta', '/' + result.board + '/ · ');
        time(info, result.created);
      }
    }

    function pick(onChange) {
      read('gallery', {}, response => {
        const dialog = open(w.gallery);
        if (!response.rows?.length) {
          node(dialog, 'p', 'br-meta', w.noPhotos);
          return;
        }
        let selected = draft.photos.slice();
        const hint = node(dialog, 'p', 'br-meta');
        hint.setAttribute('role', 'status');
        const grid = node(dialog, 'div', 'br-gallery');
        const tiles = new Map();
        function showSelection() {
          hint.textContent = w.selected + ' ' + selected.length + ' / 4';
          for (const [file, tile] of tiles) tile.setAttribute('aria-pressed', String(selected.includes(file)));
        }
        for (const row of response.rows) {
          const label = (row.camera ? w.camera : w.device) + ' · ' + (row.name || row.id);
          const tile = action(grid, '', 'select-photo', () => {
            if (selected.includes(row.id)) selected = selected.filter(file => file !== row.id);
            else if (selected.length < 4) selected.push(row.id);
            showSelection();
          });
          tile.className = 'br-tile';
          tile.setAttribute('aria-label', label);
          photo(tile, { target: 'gallery', id: row.id, preview: true }, '', '', () => node(tile, 'span', '', w.photoError));
          node(tile, 'span', '', label);
          tiles.set(row.id, tile);
        }
        action(dialog, w.usePhotos, 'use-photos', () => {
          dialog.close();
          onChange(selected);
        }, { primary: true });
        showSelection();
      });
    }

    function quote(target) {
      const input = composer?.querySelector('textarea');
      if (!input) return;
      const start = input.selectionStart;
      const text = (input.value[start - 1] && input.value[start - 1] !== '\n' ? '\n' : '') + '>>' + target + '\n';
      if (Array.from(input.value).length + text.length > 2000) return input.focus();
      input.setRangeText(text, start, input.selectionEnd, 'end');
      draft.text = input.value;
      input.focus();
    }

    function edit(parent, newThread) {
      const form = node(parent, 'form', 'br-form');
      const heading = node(form, 'strong', 'br-composer-title', newThread ? w.newThread : w.reply);
      form.setAttribute('aria-label', heading.textContent);
      function field(label, key, multi = false) {
        const wrapper = node(form, 'label', 'br-field', label);
        const input = node(wrapper, multi ? 'textarea' : 'input');
        input.value = draft[key];
        input.maxLength = multi ? 4000 : 128;
        input.dir = 'auto';
        if (multi) input.rows = 3;
        input.addEventListener('input', () => {
          draft[key] = input.value;
          input.setCustomValidity('');
        });
        return input;
      }
      const title = newThread ? field(w.title, 'title') : null;
      const message = field(w.message, 'text', true);
      const choices = node(form, 'div', 'br-actions br-options');
      function option(label, key) {
        const wrapper = node(choices, 'label');
        const input = node(wrapper, 'input');
        input.type = 'checkbox';
        input.checked = draft[key];
        input.addEventListener('change', () => { draft[key] = input.checked; });
        node(wrapper, 'span', '', label);
      }
      if (model.login) option(w.signed + ' @' + model.login, 'signed');
      if (!newThread) option(w.sage, 'sage');
      option(w.spoiler, 'spoiler');
      const gallery = node(form, 'div', 'br-media br-selection');
      function selection() {
        gallery.replaceChildren();
        for (const file of draft.photos) {
          const thumb = action(gallery, '', 'remove-photo', () => {
            draft.photos = draft.photos.filter(other => other !== file);
            selection();
          });
          thumb.setAttribute('aria-label', w.removePhoto + ' ' + file);
          photo(thumb, { target: 'gallery', id: file, preview: true }, w.photo);
        }
        media?.prune();
        message.setCustomValidity('');
      }
      selection();
      const controls = node(form, 'div', 'br-actions');
      action(controls, w.attach, 'gallery', () => pick(selected => {
        draft.photos = selected;
        selection();
      }));
      action(controls, w.send, 'submit', null, { submit: true, primary: true });
      node(form, 'p', 'br-meta', w.limits);
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = draft.text.trim();
        if (newThread && !draft.title.trim()) {
          title.setCustomValidity(w.titleRequired);
          title.reportValidity();
          return;
        }
        const length = api.textLength?.(text) ?? Array.from(text).length;
        if (length > 2000 || !text && !draft.photos.length) {
          message.setCustomValidity(length > 2000 ? w.tooLong : w.emptyPost);
          message.reportValidity();
          return;
        }
        const fields = {
          ...(newThread ? { board: route.board, title: draft.title.trim() } : { id: route.id, sage: draft.sage }),
          text, signed: !!model.login && draft.signed, spoiler: draft.photos.length > 0 && draft.spoiler, photos: draft.photos,
        };
        read(newThread ? 'create' : 'reply', fields, response => {
          draft = freshDraft();
          if (newThread) navigate({ view: 'thread', board: route.board, id: response.id });
          else if (prev && response.id) navigate({ ...route, focus: response.id });
          else {
            parent.replaceChildren();
            edit(parent, false);
            queue();
          }
        }, undefined, false);
      });
    }

    function refreshBacklinks() {
      for (const panel of section.querySelectorAll('[data-br-post]')) {
        const links = panel.querySelector('.br-backlinks');
        const item = seen.get(Number(panel.dataset.brPost));
        if (links && item) drawBacklinks(links, item);
      }
    }

    function scrollport() {
      return root.closest('.lb-page');
    }

    function appendReplies(response, fromPush = false) {
      if (!list?.isConnected) return;
      const scroll = scrollport();
      const added = response.rows?.filter(row => !seen.has(row.id)) || [];
      if (response.thread) model.thread = response.thread;
      for (const update of response.backlink_updates || []) {
        const item = seen.get(update.id);
        if (item) item.backlinks = [...new Set([...(item.backlinks || []), ...update.backlinks])];
      }
      if (!added.length) {
        if (response.backlink_updates?.length) refreshBacklinks();
        return;
      }
      const coordinates = scroll?.scrollTop;
      for (const row of added) {
        remember(row);
        streamTail = Math.max(streamTail, row.id);
        post(list, row);
      }
      refreshBacklinks();
      if (fromPush) {
        if (scroll) scroll.scrollTop = coordinates;
        if (!newCount) newFirst = added[0].id;
        newCount += added.length;
        newNotice.hidden = false;
        newNotice.querySelector('span').textContent = w.newReplies + ' · ' + newCount;
      }
    }

    function queue() {
      if (disposed || route.view !== 'thread') return;
      queued = true;
      clearTimeout(timer);
      timer = setTimeout(pump, 90);
    }

    function pump() {
      if (!queued || disposed || !model?.thread || hardRefresh) return;
      if (api.busy?.()) {
        timer = setTimeout(pump, 120);
        return;
      }
      queued = false;
      if (prev) {
        newNotice.hidden = false;
        newNotice.querySelector('span').textContent = w.newReplies;
        return;
      }
      read('thread', { id: route.id, after: streamTail || route.id }, response => {
        appendReplies(response, true);
        if (response.prev && response.rows?.length || queued) queue();
      }, () => {}, true);
    }

    function advance() {
      if (prev) {
        read('thread', { id: route.id, after: prev }, response => {
          prev = response.prev || 0;
          appendReplies(response);
          const current = response.rows?.[0]?.id;
          if (current) focusPost(route.id, current);
          newNotice.hidden = !prev;
          newNotice.querySelector('button').textContent = prev ? w.more : w.toLatest;
        });
      } else if (newFirst) {
        const target = newFirst;
        newCount = 0;
        newFirst = 0;
        newNotice.hidden = true;
        focusPost(route.id, target);
      }
    }

    function thread(loadMore) {
      const info = model.thread;
      if (!info || !model.root) {
        top(w.unavailable, boardLinks());
        return;
      }
      top(info.title || w.deleted, controls => {
        boardLinks()(controls);
        if (model.capabilities?.collection || model.collected) action(controls, model.collected ? extra.remove : extra.add, 'collect', () =>
          read('collect', { id: info.id, enabled: !model.collected }, () => { hardRefresh = true; api.refresh(); }, undefined, false));
        if (model.collections?.some(list => model.capabilities?.collection || list.collected))
          action(controls, saved.named, 'collection-picker', () => {
            const dialog = open(saved.named);
            for (const list of model.collections) if (model.capabilities?.collection || list.collected) {
              const text = `${list.collected ? extra.remove : extra.add} · ${list.title}`;
              action(dialog, text, 'collect-named', () =>
                read('collect', { id: info.id, reply_id: list.id, enabled: !list.collected }, () => {
                  dialog.close();
                  hardRefresh = true;
                  api.refresh();
                }, undefined, false));
            }
          });
      });
      const flags = node(section, 'div', 'br-flags');
      postStates(flags, info);
      seen = new Map();
      localBacklinks = new Map();
      remember(model.root);
      for (const row of rows) remember(row);
      post(section, model.root, true);
      if (model.next) action(section, w.older, 'older', loadMore);
      list = node(section, 'div', 'br-replies');
      const replies = rows.filter(row => row.id !== model.root.id).sort((a,b) => a.id - b.id);
      streamTail = replies.at(-1)?.id || route.id;
      for (const row of replies) post(list, row);
      newNotice = node(section, 'div', 'br-actions br-arrivals');
      newNotice.hidden = !prev;
      node(newNotice, 'span', 'br-meta', w.newReplies).setAttribute('role', 'status');
      action(newNotice, prev ? w.more : w.toLatest, 'new-replies', advance);
      if (info.closed || info.archived) node(section, 'p', 'br-meta', info.archived ? w.archived : w.closed);
      else {
        composer = node(section, 'div', 'br-composer');
        edit(composer, false);
      }
      const focus = route.focus;
      if (focus && !renderedFocus) {
        const target = list.querySelector('[data-br-post="' + focus + '"]');
        if (target) {
          renderedFocus = focus;
          highlight(target);
        } else node(section, 'p', 'br-meta', w.missingReply);
      }
    }

    function render(content, data, pageRows, before, loadMore) {
      if (!data) return;
      if (model && !hardRefresh && model.thread?.id === data.thread?.id && data.thread?.id && list?.isConnected) {
        const additions = (pageRows || []).filter(row => !seen.has(row.id)).sort((a,b) => a.id - b.id);
        if (!additions.length) return;
        const earlier = additions.filter(row => row.id < streamTail);
        if (earlier.length) {
          const scroll = scrollport();
          const height = scroll?.scrollHeight;
          const previous = scroll?.scrollTop;
          const insert = document.createDocumentFragment();
          for (const row of earlier) remember(row);
          for (const row of earlier) post(insert, row);
          list.prepend(insert);
          if (scroll) scroll.scrollTop = previous + scroll.scrollHeight - height;
          refreshBacklinks();
        }
        appendReplies({ rows: additions, thread: data.thread });
        const older = section.querySelector('[data-site-action=br-older]');
        if (older) older.hidden = !data.next;
        return;
      }
      host = content;
      model = data;
      if (route.view === 'thread' && isBoard(data.thread?.board) && route.board !== data.thread.board) {
        route = { ...route, board: data.thread.board };
        api.replaceRoute?.(route);
      }
      hardRefresh = false;
      rows = pageRows || data.rows || [];
      prev = data.prev || 0;
      shell();
      if (data.unavailable) {
        const unavailable = route.view === 'thread' ? (route.focus ? w.missingReply : w.unavailable) : w.boardUnavailable;
        top(unavailable, route.view === 'thread' ? boardLinks() : undefined);
        if (route.focus) nav(section, w.replies, { ...route, focus: 0 });
      } else if (route.view === 'thread') {
        thread(loadMore);
      } else if (route.view === 'settings') {
        if (api.account) api.account(section);
        if (data.capabilities?.theme) {
          const tools = node(section, 'div', 'br-actions');
          function choices(label, values, active) {
            const field = node(tools, 'label', 'br-meta', label);
            const select = node(field, 'select');
            const names = lang === 'ru'
              ? { paper: 'Бумага', dusk: 'Сумерки', ocean: 'Океан', amber: 'Янтарь', lagoon: 'Лагуна', violet: 'Фиолетовый' }
              : { paper: 'Paper', dusk: 'Dusk', ocean: 'Ocean', amber: 'Amber', lagoon: 'Lagoon', violet: 'Violet' };
            for (const value of ['', ...values]) node(select, 'option', '', names[value] || value || extra.standard).value = value;
            select.value = active || '';
            return select;
          }
          const theme = choices(extra.theme, ['paper', 'dusk', 'ocean'], data.capabilities.style?.theme);
          const accent = choices(extra.accent, ['amber', 'lagoon', 'violet'], data.capabilities.style?.accent);
          action(tools, w.save || api.t.confirm, 'theme-save', () =>
            read('br_theme', { target: theme.value, kind: accent.value }, () => api.refresh(), undefined, false));
        }
      } else if (route.view === 'replies') {
        top(extra.replies, controls => {
          if (rows.some(row => row.unread)) action(controls, extra.markRead, 'replies-read', () =>
            read('replies_read', {}, () => api.refresh(), undefined, false));
        });
        if (!rows.length) node(section, 'p', 'br-meta', w.empty);
        for (const row of rows) {
          const item = node(section, 'article', 'br-post');
          if (row.unread) badge(item, extra.unread);
          action(item, row.title, 'open-reply', () => navigate(threadRoute(row, row.id))).className = 'br-headline';
          node(item, 'p', 'br-excerpt', row.text);
          time(item, row.created);
        }
        if (data.next || before) action(section, w.more, 'more', loadMore);
      } else if (route.view === 'home') {
        home();
      } else {
        if (route.view === 'search') searchResults();
        else cards();
        if (data.next || before) action(section,
          route.view === 'search' && !rows.length ? w.continueSearch : w.more, 'more', loadMore);
      }
      if (queued) queue();
    }

    function error(code) {
      switch (code) {
        case 'rate_limited': return sending === 'create' ? w.cooldownThread : sending === 'reply' ? w.cooldownReply : sending === 'report' ? w.cooldownReport : '';
        case 'archived': return w.archived;
        case 'closed': return w.closed;
        case 'invalid_photo': return w.photoError;
        case 'photo_quota': return w.photoQuota;
        default: return '';
      }
    }

    return {
      request: () => shape(route),
      render, error,
      updated(event) {
        if (route.view === 'thread' && route.id === event.thread) queue();
      },
      invalidate(preserveDraft) {
        hardRefresh = true;
        clearTimeout(timer);
        queued = false;
        if (!preserveDraft) {
          draft = freshDraft();
          activeComposer = false;
        }
        modal?.close();
      },
      dispose() {
        disposed = true;
        clearTimeout(timer);
        modal?.close();
      },
    };
  }

  window.lagoonBreddit = { parse, path, create };
})();
