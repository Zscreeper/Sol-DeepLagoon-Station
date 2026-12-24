// Trusted Lagoon OS chrome. No guest program receives this object, a document URL,
// a principal, or a request function. Only validated data crosses the worker boundary.
(() => {
  'use strict';
  const requests = new Map(), pages = new Map();
  const utf8 = new TextEncoder();
  const ru = {
    title: 'Сайты сообщества', warning: 'Независимый сайт · не вводите пароли', preview: 'Предпросмотр · без сохранения',
    search: 'Поиск по названию, описанию или тегам', find: 'Найти', empty: 'Нет доступных сайтов.',
    more: 'Дальше', back: 'Назад', load: 'Открываем страницу…', refresh: 'Обновить', home: 'Каталог',
    list: 'Все сайты', versions: 'Версии', reports: 'Жалобы', journal: 'Журнал', hide: 'Скрыть сайт',
    resolve: 'Закрыть жалобу', reason: 'Причина', cancel: 'Отмена', send: 'Отправить',
    report: 'Пожаловаться', reported: 'Жалоба отправлена', done: 'Готово', view: 'Открыть',
    unavailable: 'Сайт недоступен. Возможно, его сняли с публикации.', changed: 'Страница изменилась или скрыта. Обновите её для проверки.',
    media: 'Медиаканал занят или недоступен. Попробуйте ещё раз.',
    failed: 'Не удалось выполнить действие.', busy: 'Слишком частые запросы. Подождите немного.',
    denied: 'Доступ закрыт.', duplicate: 'Жалоба уже отправлена.',
    runtime: 'Выполнение остановлено. Ошибка страницы или превышен лимит ресурсов.',
    muted: 'Включить звук', sound: 'Отключить звук', temporary: 'Без сохранения',
    idle: 'Автосохранение', saving: 'Сохранение…', saved: 'Сохранено', saveError: 'Не сохранено',
    conflict: 'Сохранение изменилось в другом окне. Обновите страницу.',
    live: 'Опубликован', hidden: 'Скрыт', draft: 'Черновик', retired: 'Снят',
    closed: 'Рассмотрена', active: 'Открыта', archive: 'Просмотр версии', quota: 'Версии',
    emptyList: 'Здесь пока нет записей.', retry: 'Повторить', version: 'Версия',
    section: 'Мини-игры и страницы сообщества', savedBy: 'У каждого пользователя свой прогресс.',
  };
  const en = {
    title: 'Community sites', warning: 'Independent site · never enter passwords', preview: 'Preview · progress is temporary',
    search: 'Search by title, description or tags', find: 'Search', empty: 'No sites available.',
    more: 'Next', back: 'Back', load: 'Opening page…', refresh: 'Refresh', home: 'Directory',
    list: 'All sites', versions: 'Versions', reports: 'Reports', journal: 'Audit log', hide: 'Hide site',
    resolve: 'Resolve report', reason: 'Reason', cancel: 'Cancel', send: 'Send',
    report: 'Report', reported: 'Report submitted', done: 'Done', view: 'Open',
    unavailable: 'This site is unavailable. It may have been unpublished.', changed: 'This page has changed or is hidden. Refresh to check.',
    media: 'The media channel is busy or unavailable. Please try again.',
    failed: 'Could not complete the request.', busy: 'Too many requests. Please wait.',
    denied: 'Access denied.', duplicate: 'Already reported.',
    runtime: 'Page stopped due to an error or resource limit.',
    muted: 'Enable sound', sound: 'Mute', temporary: 'Temporary progress',
    idle: 'Autosave', saving: 'Saving…', saved: 'Saved', saveError: 'Not saved',
    conflict: 'Progress was changed in another window. Refresh the page.',
    live: 'Published', hidden: 'Hidden', draft: 'Draft', retired: 'Offline',
    closed: 'Resolved', active: 'Open', archive: 'Preview version', quota: 'Versions',
    emptyList: 'No entries yet.', retry: 'Retry', version: 'Version',
    section: 'Community games and pages', savedBy: 'Progress is saved separately for each user.',
  };
  const labels = lang => lang === 'ru' ? ru : en;
  const route = (slug, version = 0) => ({ id: 19, query: '', social: slug ? { slug, version } : null });
  const el = (parent, tag, cls, text) => {
    const node = document.createElement(tag);
    if (cls) node.className = cls;
    if (text != null) node.textContent = text;
    parent.append(node);
    return node;
  };
  const button = (parent, text, click, cls = '') => {
    const b = el(parent, 'button', cls, text);
    b.type = 'button';
    b.onclick = click;
    return b;
  };
  const errorText = (t, r) => ({
    busy: t.busy, rate_limited: t.busy, not_found: t.unavailable, forbidden: t.denied,
    already_done: t.duplicate, media_unavailable: t.media, conflict: t.changed,
  })[r.error] || t.failed;
  let online = true, muted = true;
  function request(action, fields = {}) {
    if (!online || requests.size >= 6) return Promise.resolve({ ok: false, error: 'busy' });
    return new Promise(resolve => {
      const id = window.lagoonSites.guestRequest();
      const sink = el(document.body, 'iframe', 'ls-bridge');
      sink.hidden = true;
      const timer = setTimeout(() => receive(id, { ok: false, error: 'timeout' }), action === 'open' ? 35000 : 8000);
      requests.set(id, response => {
        requests.delete(id);
        clearTimeout(timer);
        sink.remove();
        resolve(response);
      });
      sink.src = 'web-site.' + window.lagoonSites.encode({ site: 19, action, request: id, ...fields });
    });
  }

  function receive(id, data) {
    if (id === 0 && data?.site === 19) {
      for (const app of [...pages.values()]) {
        if (app.id === data.id || !app.id) app.revoke();
      }
      return true;
    }
    const finish = requests.get(id);
    if (!finish) return false;
    finish(data);
    return true;
  }

  function read(transfer) {
    return new Promise((resolve, reject) => {
      const xhr = new XMLHttpRequest();
      xhr.open('GET', 'guest-data?id=' + transfer);
      xhr.responseType = 'arraybuffer';
      xhr.timeout = 6000;
      xhr.onload = () => {
        if (xhr.status !== 200 || !xhr.response?.byteLength || xhr.response.byteLength > 2097152) return reject();
        try { resolve(new TextDecoder('utf-8', { fatal: true }).decode(xhr.response)); }
        catch { reject(); }
      };
      xhr.onerror = xhr.onabort = xhr.ontimeout = () => reject();
      xhr.send();
    });
  }

  function explain(parent, t, action, fields, done) {
    if (parent.querySelector('.gs-dialog')) return;
    const form = el(parent, 'form', 'gs-dialog');
    const label = el(form, 'label', '', t[action] || t.report);
    const reason = el(label, 'textarea');
    reason.rows = 3;
    reason.required = true;
    reason.placeholder = t.reason;
    reason.maxLength = 500;
    const row = el(form, 'div', 'gs-row');
    const send = el(row, 'button', 'gs-primary', t.send);
    send.type = 'submit';
    button(row, t.cancel, () => form.remove());
    const status = el(row, 'span', 'gs-status');
    form.onsubmit = async ev => {
      ev.preventDefault();
      if (send.disabled || !reason.value.trim()) return;
      send.disabled = true;
      const result = await request(action, { ...fields, text: reason.value.trim() });
      if (!form.isConnected) return;
      if (!result.ok) {
        send.disabled = false;
        status.textContent = errorText(t, result);
        return;
      }
      form.remove();
      done();
    };
    reason.focus();
  }

  async function search(container, query, lang, navigate) {
    const t = labels(lang);
    const data = await request('search', { query });
    if (!container.isConnected || !data.ok || !Array.isArray(data.rows) || !data.rows.length) return;
    container.querySelector('.lb-empty')?.remove();
    const group = el(container, 'div', 'lb-news-results');
    for (const row of data.rows.slice(0, 5)) {
      const item = el(group, 'div', 'lb-result');
      el(item, 'span', 'lb-result-url', row.slug + '.sites.dl · ' + t.title);
      button(item, row.title, () => navigate(route(row.slug)), 'lb-result-title');
      el(item, 'p', '', row.description);
    }
    if (data.rows.length > 5)
      button(group, t.title, () => navigate({ ...route(), social: { filter: query } }), 'lb-inline');
  }

  function catalogue(parent, entry, lang, admin, navigate) {
    const t = labels(lang);
    const root = el(parent, 'section', 'gs gs-catalogue');
    const heading = el(root, 'header', 'gs-heading');
    el(heading, 'small', '', 'LAGOONNET  /  SITES.DL');
    el(heading, 'h1', '', t.title);
    el(heading, 'p', '', t.section + ' · ' + t.savedBy);
    const nav = el(root, 'div', 'gs-row');
    const form = el(root, 'form', 'gs-query');
    const input = el(form, 'input');
    input.type = 'search';
    input.placeholder = t.search;
    input.maxLength = 120;
    input.value = entry.social?.filter || '';
    el(form, 'button', 'gs-primary', t.find).type = 'submit';
    const note = el(root, 'p', 'gs-status');
    const list = el(root, 'div', 'gs-grid');
    const pager = el(root, 'div', 'gs-row');
    let token = 0;
    let mode = entry.social?.mode || 'search', offset = entry.social?.offset || 0, selected = entry.social?.selected || 0;
    const refresh = () => show(mode, offset, selected);
    const tabs = new Map();
    if (admin) for (const action of ['search', 'list', 'reports', 'journal'])
      tabs.set(action, button(nav, action === 'search' ? t.home : t[action], () => show(action)));
    form.onsubmit = ev => { ev.preventDefault(); show('search'); };
    const stamp = seconds => new Date(seconds * 1000).toLocaleString(lang);
    async function show(action, start = 0, id = 0) {
      const seq = ++token;
      mode = action;
      offset = start;
      selected = id;
      entry.social = { mode, offset, selected, filter: input.value.trim() };
      for (const [name, tab] of tabs) tab.classList.toggle('gs-primary', name === (mode === 'versions' ? 'list' : mode));
      form.hidden = action !== 'search';
      note.textContent = t.load;
      list.replaceChildren();
      pager.replaceChildren();
      const size = mode === 'search' ? 25 : 20;
      const fields = { offset };
      if (action === 'search') fields.query = entry.social.filter;
      if (action === 'versions') fields.id = id;
      const data = await request(action, fields);
      if (seq !== token || !root.isConnected) return;
      if (!data.ok) {
        note.textContent = errorText(t, data);
        button(pager, t.retry, refresh);
        return;
      }
      note.textContent = !data.rows.length ? action === 'search' ? t.empty : t.emptyList
        : data.quotaBytes ? t.quota + ' · ' + (data.usedBytes / 1048576).toFixed(2) + ' / ' + (data.quotaBytes / 1048576) + ' Qb' : '';
      for (const row of data.rows) {
        const card = el(list, 'article', 'gs-card');
        const address = row.slug + '.sites.dl';
        const buttons = el(card, 'div', 'gs-row');
        if (action === 'search') {
          el(card, 'small', '', address);
          el(card, 'h2', '', row.title);
          el(card, 'p', '', row.description);
          el(card, 'small', '', row.tags);
          button(buttons, t.view, () => navigate(route(row.slug)), 'gs-primary');
        } else {
          el(card, 'small', '', address + ' · ' + t.version + ' ' + row.version + ' · ' + stamp(row.created));
          if (action === 'journal') {
            el(card, 'strong', '', row.action + ' · ' + row.actor);
            el(card, 'p', '', row.reason);
          } else if (action === 'reports') {
            el(card, 'strong', '', (row.resolved ? t.closed : t.active) + ' · ' + row.reporter);
            el(card, 'p', '', row.reason);
            if (row.resolved && row.resolution) el(card, 'p', '', row.resolution);
            if (!row.resolved) button(buttons, t.resolve, () => explain(card, t, 'resolve', { id: row.id }, refresh));
          } else {
            el(card, 'strong', '', row.title || address);
            el(card, 'p', '', t[row.status] + (row.current ? ' · ' + t.version + ' #' + row.current : ''));
            if (mode === 'list') button(buttons, t.versions, () => show('versions', 0, row.id));
          }
          if (action !== 'journal' && row.version) {
            button(buttons, t.archive, () => navigate(route(row.slug, row.version)));
            if (row.status === 'live' && row.current && (action === 'list' || row.version === row.current))
              button(buttons, t.hide, () => explain(card, t, 'hide', { id: row.siteId || row.id, version: row.current }, refresh));
          }
        }
        card.append(buttons);
      }
      if (offset > 0) button(pager, t.back, () => show(action, offset - size, id));
      if (data.more) button(pager, t.more, () => show(action, offset + size, id));
      if (admin && mode === 'versions') button(pager, t.list, () => show('list'));
      button(pager, t.refresh, refresh);
    }
    refresh();
    return { pause() {}, dispose() { token++; } };
  }

  // A paused VM has no frame pump or audio. A two-minute lease and the
  // two-entry LRU bound memory even if the player fills every browser tab.
  function trim() {
    const paused = [...pages.values()].filter(app => app.paused);
    while (paused.length > 2) paused.shift().stop();
  }
  function drop(entry) { pages.get(entry)?.stop(); }
  function prioritize(entry) {
    // When switching back to the least recent paused tab it must not be
    // evicted in the brief instant when the outgoing tab is also paused.
    const app = pages.get(entry);
    if (!app) return;
    pages.delete(entry);
    pages.set(entry, app);
  }
  function network(value) {
    online = value;
    if (online) return;
    for (const app of [...pages.values()]) app.pause();
    for (const finish of requests.values()) finish({ ok: false, error: 'offline' });
  }
  function close() {
    for (const app of [...pages.values()]) app.stop();
  }

  function mount(parent, entry, lang, admin, navigate, link) {
    if (!entry.social?.slug) return catalogue(parent, entry, lang, admin, navigate);
    const t = labels(lang);
    const old = pages.get(entry);
    if (old && old.paused && old.until > Date.now()) {
      old.attach(parent);
      return old;
    }
    old?.stop();
    const root = el(parent, 'section', 'gs gs-player');
    const bar = el(root, 'header', 'gs-bar');
    el(bar, 'strong', '', t.warning);
    const notice = el(bar, 'span', 'gs-status', admin ? t.preview : '');
    const sound = button(bar, muted ? t.muted : t.sound, () => {
      muted = !muted;
      for (const page of pages.values()) page.sound();
    });
    const report = !admin && button(bar, t.report, () => {
      if (!app.id) return;
      explain(root, t, 'report', { id: app.id, version: app.version }, () => {
        report.disabled = true;
        report.textContent = t.reported;
      });
    });
    if (report) report.disabled = true;
    if (admin) button(bar, t.home, () => navigate(route()));
    root.setAttribute('aria-label', entry.social.slug + '.sites.dl');
    const host = el(root, 'div', 'gs-surface', t.load);
    let vm, stopped = false, lease, autosave, dirty, saving, conflict = false, serial = 0;
    let expected = 0, persistent = false, committed = '{}';
    const slug = entry.social.slug;
    function flush() {
      if (!persistent || dirty === undefined || !online || saving || conflict) return;
      const snapshot = dirty;
      if (snapshot === committed) {
        dirty = undefined;
        notice.textContent = t.saved;
        return;
      }
      const bytes = utf8.encode(snapshot);
      if (bytes.length > 8192) {
        notice.textContent = t.saveError;
        return;
      }
      notice.textContent = t.saving;
      saving = request('save', { id: app.id, version: app.version, after: expected,
        text: btoa(String.fromCharCode(...bytes)) }).then(r => {
        saving = null;
        if (r.ok) {
          committed = snapshot;
          expected = r.saveVersion;
          if (snapshot === dirty) dirty = undefined;
          notice.textContent = dirty === undefined ? t.saved : t.saving;
          if (dirty !== undefined && (stopped || app.paused)) flush();
        } else {
          conflict = r.error === 'conflict';
          notice.textContent = conflict ? t.conflict : t.saveError;
        }
      });
    }
    function failure(message) {
      app.stop(false);
      if (report && !app.id) report.disabled = true;
      host.replaceChildren();
      const error = el(host, 'div', 'gs-failure');
      el(error, 'strong', '', message);
      button(error, t.refresh, () => navigate(route(slug, entry.social.version)), 'gs-primary');
    }
    const app = {
      id: 0, version: 0, paused: false, until: 0,
      sound() {
        sound.textContent = muted ? t.muted : t.sound;
        vm?.mute(muted);
      },
      flush,
      pause() {
        if (stopped) return;
        if (app.paused) { ++serial; return; }
        if (!vm) { app.stop(); return; }
        ++serial;
        app.paused = true;
        vm.pause();
        flush();
        clearInterval(autosave);
        app.until = Date.now() + 120000;
        lease = setTimeout(() => app.stop(), 120000);
        pages.delete(entry);
        pages.set(entry, app);
        trim();
      },
      dispose() {
        app.pause();
      },
      async attach(container) {
        const generation = ++serial;
        const loading = el(container, 'p', 'gs-loading', t.load);
        const result = admin ? { ok: true, version: app.version } : await request('check', { address: slug });
        if (!loading.isConnected) return;
        if (stopped || generation !== serial) {
          if (stopped) loading.replaceWith(root);
          return;
        }
        loading.replaceWith(root);
        if (!result.ok || result.version !== app.version) {
          failure(result.ok ? t.changed : errorText(t, result));
          return;
        }
        clearTimeout(lease);
        app.paused = false;
        app.sound();
        vm.resume();
        if (persistent) autosave = setInterval(flush, 3000);
        flush();
      },
      revoke() {
        if (!stopped) failure(t.changed);
      },
      stop(save = true) {
        if (stopped) return;
        stopped = true;
        ++serial;
        clearInterval(autosave);
        clearTimeout(lease);
        if (!save) { persistent = false; dirty = undefined; }
        vm?.dispose();
        if (save) flush();
        pages.delete(entry);
      },
    };
    pages.set(entry, app);
    (async () => {
      const result = await request('open', { address: slug, version: entry.social.version || 0 });
      if (stopped) return;
      if (!result.ok) { failure(errorText(t, result)); return; }
      app.id = result.id;
      app.version = result.version;
      if (report) report.disabled = false;
      persistent = !admin && result.persistent;
      expected = result.saveVersion;
      committed = result.save || '{}';
      let html;
      try { html = await read(result.transfer); }
      catch { if (!stopped) failure(t.media); return; }
      if (stopped || !online || !host.isConnected) return;
      notice.textContent = admin ? t.preview : persistent ? t.idle : t.temporary;
      try {
        vm = window.lagoonGuest.start(host, {
          html, save: committed, muted,
          onSave(value) {
            if (persistent && !conflict) dirty = value;
          },
          onLink(target) {
            if (!stopped && online && !app.paused && root.isConnected) link(target);
          },
          onError(reason) {
            if (!stopped) failure(t.runtime + ' (' + String(reason).slice(0, 18) + ')');
          },
        });
        if (persistent) autosave = setInterval(flush, 3000);
      } catch { failure(t.runtime); }
    })();
    return app;
  }

  window.lagoonGuestSites = Object.freeze({ mount, search, receive, request, close, drop, prioritize, network });
})();
