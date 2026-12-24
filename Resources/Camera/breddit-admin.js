(() => {
  'use strict';

  const words = {
    ru: {
      title: 'Модерация Breddit', boards: 'Доски', threads: 'Треды', posts: 'Сообщения',
      reports: 'Жалобы', bans: 'Запреты публикаций', journal: 'Журнал', none: 'Записей нет.',
      more: 'Ещё записи', player: 'Игрок SS14', reporter: 'Заявитель', login: 'Логин Breddit',
      guest: 'Гость', character: 'Персонаж', thread: 'Тред', post: 'Запись', report: 'Жалоба',
      boardAddress: 'Адрес доски', boardTitle: 'Название доски', reason: 'Причина', scope: 'Область запрета',
      playerScope: 'UID игрока SS14', accountScope: 'Логин автора', minutes: 'Минуты (0 — бессрочно)',
      permanent: 'Бессрочно', resolution: 'Решение', evidence: 'Материал жалобы',
      active: 'Действует', expired: 'Завершён', disabled: 'Доска отключена', visible: 'Видна',
      hidden: 'Скрыта', removed: 'Удалена', archived: 'В архиве', pinned: 'Закреплён', closed: 'Закрыт',
      reportOpen: 'Открыта', reportClosed: 'Закрыта', cancel: 'Отмена', close: 'Закрыть',
      photo: 'Фото', unavailable: 'Фото недоступно.', invalid: 'Проверьте заполнение полей.',
      retry: 'Проверьте состояние записи и повторите запрос.',
      br_board_add: 'Создать доску', br_board_rename: 'Переименовать доску', br_board_disable: 'Отключить доску',
      br_board_enable: 'Вернуть доску', br_pin: 'Закрепить', br_unpin: 'Снять закрепление',
      br_board_style: 'Оформление доски', theme: 'Тема', accent: 'Цвет', banner: 'Баннер на русском', banner_en: 'Баннер на английском',
      boardStyles: { '': 'По умолчанию', paper: 'Бумага', dusk: 'Сумерки', ocean: 'Океан', amber: 'Янтарь', lagoon: 'Лагуна', violet: 'Фиолетовый', orbit: 'Орбита', market: 'Рынок', studio: 'Мастерская' },
      br_close: 'Закрыть тред', br_reopen: 'Открыть тред', br_hide: 'Скрыть запись', br_restore: 'Вернуть запись',
      br_ban: 'Запретить публикации', br_unban: 'Снять запрет', br_resolve: 'Закрыть жалобу',
      br_report: 'Подана жалоба', invalid_reason: 'Укажите причину длиной от 1 до 500 символов.',
      already_done: 'Действие уже выполнено. Обновите список.', not_found: 'Запись недоступна.',
    },
    en: {
      title: 'Breddit moderation', boards: 'Boards', threads: 'Threads', posts: 'Posts',
      reports: 'Reports', bans: 'Posting restrictions', journal: 'Audit log', none: 'No entries.',
      more: 'More entries', player: 'SS14 player', reporter: 'Reporter', login: 'Breddit login',
      guest: 'Guest', character: 'Character', thread: 'Thread', post: 'Post', report: 'Report',
      boardAddress: 'Board address', boardTitle: 'Board title', reason: 'Reason', scope: 'Restriction scope',
      playerScope: 'SS14 player UID', accountScope: 'Author login', minutes: 'Minutes (0 for permanent)',
      permanent: 'Permanent', resolution: 'Decision', evidence: 'Reported post',
      active: 'Active', expired: 'Ended', disabled: 'Board disabled', visible: 'Visible',
      hidden: 'Hidden', removed: 'Deleted', archived: 'Archived', pinned: 'Pinned', closed: 'Closed',
      reportOpen: 'Open', reportClosed: 'Closed', cancel: 'Cancel', close: 'Close',
      photo: 'Photo', unavailable: 'Photo unavailable.', invalid: 'Check the form fields.',
      retry: 'Check the entry and try again.',
      br_board_add: 'Create board', br_board_rename: 'Rename board', br_board_disable: 'Disable board',
      br_board_enable: 'Restore board', br_pin: 'Pin thread', br_unpin: 'Unpin thread',
      br_board_style: 'Board appearance', theme: 'Theme', accent: 'Color', banner: 'Russian banner', banner_en: 'English banner',
      boardStyles: { '': 'Default', paper: 'Paper', dusk: 'Dusk', ocean: 'Ocean', amber: 'Amber', lagoon: 'Lagoon', violet: 'Violet', orbit: 'Orbit', market: 'Market', studio: 'Workshop' },
      br_close: 'Close thread', br_reopen: 'Reopen thread', br_hide: 'Hide post', br_restore: 'Restore post',
      br_ban: 'Restrict posting', br_unban: 'Lift restriction', br_resolve: 'Close report',
      br_report: 'Report submitted', invalid_reason: 'Enter a reason of 1–500 characters.',
      already_done: 'This action was already completed. Refresh the list.', not_found: 'Entry unavailable.',
    },
  };
  const views = ['boards', 'threads', 'posts', 'reports', 'bans', 'journal'];

  function create(route, lang, ui) {
    const { root, node, button, request, navigate, media, refresh } = ui;
    const t = words[lang] || words.en;
    const dates = new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' });
    const panel = views.includes(route?.category) ? route.category : 'boards';
    let modal = null;

    function time(seconds) {
      return seconds ? dates.format(seconds * 1000) : '';
    }

    function choose(category, fields = {}) {
      navigate({ view: 'moderate', category, ...fields });
    }

    function close() {
      if (!modal) return;
      const entry = modal;
      modal = null;
      entry.close();
      entry.remove();
    }

    function dialog(label) {
      close();
      const entry = node(root, 'dialog', 'br-admin-dialog');
      entry.setAttribute('aria-label', label);
      entry.addEventListener('close', () => {
        entry.remove();
        if (modal === entry) modal = null;
      }, { once: true });
      modal = entry;
      return entry;
    }

    function field(parent, caption, tag) {
      return node(node(parent, 'label', 'br-admin-field', caption), tag);
    }

    function decide(action, fields, label, row = {}) {
      const entry = dialog(label);
      node(entry, 'h3', '', label);
      const form = node(entry, 'form', 'br-admin-form');
      const board = action === 'br_board_add' ? field(form, t.boardAddress, 'input') : null;
      if (board) {
        board.required = true;
        board.maxLength = 16;
        board.pattern = '[a-z0-9_]{1,16}';
      }
      const title = ['br_board_add', 'br_board_rename'].includes(action) ? field(form, t.boardTitle, 'input') : null;
      if (title) {
        title.required = true;
        title.maxLength = 80;
        title.value = row.title || '';
      }
      let theme, accent, banner, english;
      if (action === 'br_board_style') {
        function styleOptions(label, values, active) {
          const input = field(form, label, 'select');
          for (const value of ['', ...values]) node(input, 'option', '', t.boardStyles[value]).value = value;
          input.value = active || '';
          return input;
        }
        theme = styleOptions(t.theme, ['paper', 'dusk', 'ocean', 'orbit', 'market', 'studio'], row.theme);
        accent = styleOptions(t.accent, ['amber', 'lagoon', 'violet'], row.accent);
        banner = field(form, t.banner, 'input');
        english = field(form, t.banner_en, 'input');
        for (const [input, text] of [[banner, row.banner], [english, row.banner_en]]) {
          input.maxLength = 120;
          input.value = text || '';
        }
      }
      const reason = field(form, t.reason, 'textarea');
      reason.required = true;
      reason.maxLength = 1000;
      const scope = action === 'br_ban' ? field(form, t.scope, 'select') : null;
      const expiry = scope ? field(form, t.minutes, 'input') : null;
      if (scope) {
        node(scope, 'option', '', t.playerScope).value = 'player';
        if (row.account_id) node(scope, 'option', '', t.accountScope).value = 'account';
        expiry.type = 'number';
        expiry.min = '0';
        expiry.max = '5256000';
        expiry.step = '1';
        expiry.value = '60';
        expiry.required = true;
      }

      const note = node(form, 'p', 'ls-error');
      note.setAttribute('role', 'status');
      const controls = node(form, 'div', 'br-admin-controls');
      button(controls, t[action], action, null, { primary: true, submit: true });
      button(controls, t.cancel, 'cancel', close);
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = reason.value.trim();
        if (!text || Array.from(reason.value).length > 500) {
          note.textContent = t.invalid_reason;
          return;
        }
        if (title && !title.value.trim() || board && ['search', 'settings', 'moderate'].includes(board.value)) {
          note.textContent = t.invalid;
          return;
        }
        const payload = { ...fields, text };
        if (board) payload.board = board.value;
        if (title) payload.title = title.value.trim();
        if (theme) Object.assign(payload, { target: theme.value, kind: accent.value, title: banner.value.trim(), bio: english.value.trim() });
        if (scope) {
          payload.target = scope.value;
          payload.minutes = Number(expiry.value);
        }
        note.textContent = '';
        request(action, payload, () => {
          close();
          refresh();
        }, response => {
          note.textContent = error(response?.error) || t.retry;
        });
      });
      entry.showModal();
      (board || title || theme || reason).focus();
    }

    function gallery(item, id, mask) {
      if (!mask) return;
      const grid = node(item, 'div', 'br-admin-photos');
      for (let slot = 0; slot < 4; slot++) {
        if (!(mask & (1 << slot))) continue;
        const label = t.photo + ' ' + (slot + 1);
        const fields = { site: 14, target: 'post', id, slot };
        const open = button(grid, label, 'br_photo', () => {
          const entry = dialog(label);
          const image = node(entry, 'img');
          image.alt = label;
          const status = node(entry, 'p', '', label);
          status.setAttribute('role', 'status');
          button(entry, t.close, 'close', close);
          entry.showModal();
          media.add(image, fields, (url, credits) => {
            if (url) window.lagoonPresentArtwork(image, url, credits);
            status.textContent = url ? '' : t.unavailable;
          }, true);
        });
        const image = node(open, 'img');
        image.alt = '';
        image.hidden = true;
        media.add(image, { ...fields, preview: true }, (url, credits) => {
          if (!url) return;
          window.lagoonPresentArtwork(image, url, credits);
          image.hidden = false;
        });
      }
    }

    function controls(item, row, id) {
      const bar = node(item, 'div', 'br-admin-controls');
      if (panel === 'boards') {
        button(bar, t.threads, 'board-threads', () => choose('threads', { board: row.board }));
        const board = { board: row.board };
        for (const action of ['br_board_rename', 'br_board_style', row.hidden ? 'br_board_enable' : 'br_board_disable'])
          button(bar, t[action], action, () => decide(action, board, t[action] + ' /' + row.board + '/', row));
        return;
      }
      if (panel === 'bans') {
        if (row.active) button(bar, t.br_unban, 'br_unban',
          () => decide('br_unban', { id: row.id }, t.br_unban + ' #' + row.id));
        return;
      }

      function postAction(action) {
        button(bar, t[action], action, () => decide(action, { id }, t[action] + ' #' + id, row));
      }
      if (panel === 'threads' || panel === 'reports')
        button(bar, t.posts, 'thread-posts', () => choose('posts', { id: row.thread_id }));
      if (row.hidden || !row.deleted || id === row.thread_id) postAction(row.hidden ? 'br_restore' : 'br_hide');
      if (row.actor_uid) postAction('br_ban');
      if (panel === 'threads') {
        if (row.pinned || !(row.archived || row.hidden || row.deleted)) postAction(row.pinned ? 'br_unpin' : 'br_pin');
        if (!row.archived) postAction(row.closed ? 'br_reopen' : 'br_close');
      }
      if (panel === 'reports' && !row.resolved)
        button(bar, t.br_resolve, 'br_resolve', () => decide('br_resolve', { id: row.id }, t.br_resolve + ' #' + row.id));
    }

    function renderRow(list, row) {
      const item = node(list, 'article', 'br-admin-row');
      if (panel === 'journal') {
        node(item, 'h3', '', t[row.action] || row.action);
        node(item, 'p', 'br-admin-meta', [time(row.at), row.actor, row.item_id ? '#' + row.item_id : ''].filter(Boolean).join(' · '));
        node(item, 'p', 'br-admin-text', row.details);
        return;
      }
      if (panel === 'boards') {
        node(item, 'h3', '', '/' + row.board + '/ · ' + row.title);
        node(item, 'p', 'br-admin-meta', [t.threads + ' ' + row.threads, row.hidden ? t.disabled : t.visible].join(' · '));
        controls(item, row);
        return;
      }
      if (panel === 'bans') {
        node(item, 'h3', '', [t[row.target === 'account' ? 'accountScope' : 'playerScope'], row.subject].join(' · '));
        node(item, 'p', 'br-admin-meta', [t.post + ' #' + row.post_id, row.active ? t.active : t.expired,
          row.expires ? time(row.expires) : t.permanent].join(' · '));
        node(item, 'p', 'br-admin-text', row.text);
        controls(item, row);
        return;
      }

      const isReport = panel === 'reports';
      const id = isReport ? row.post_id : row.id;
      const title = row.title || (isReport ? t.report + ' #' + row.id : t.post + ' #' + id);
      node(item, 'h3', '', title);
      const states = [row.deleted && t.removed, row.hidden && t.hidden, row.archived && t.archived,
        row.pinned && t.pinned, row.closed && t.closed].filter(Boolean);
      node(item, 'p', 'br-admin-meta', ['/' + row.board + '/', t.thread + ' #' + row.thread_id, t.post + ' #' + id,
        time(row.created), ...states].filter(Boolean).join(' · '));
      node(item, 'p', 'br-admin-meta', [t.player, row.actor_name, row.actor_uid, row.login || t.guest, row.character]
        .filter(Boolean).join(' · '));
      if (isReport) {
        node(item, 'p', 'br-admin-meta', [t.report + ' #' + row.id, row.resolved ? t.reportClosed : t.reportOpen,
          t.reporter, row.reporter_name, row.reporter_uid].filter(Boolean).join(' · '));
        node(item, 'p', 'br-admin-text', row.text);
        if (row.resolution) node(item, 'p', 'br-admin-text', t.resolution + ' — ' + row.resolution);
        const evidence = node(item, 'details', 'br-admin-evidence');
        node(evidence, 'summary', '', t.evidence);
        node(evidence, 'p', 'br-admin-text', row.post_text);
      } else {
        node(item, 'p', 'br-admin-text', row.text);
      }
      gallery(item, id, row.photo_mask);
      controls(item, row, id);
    }

    function error(code) {
      return ['invalid_reason', 'already_done', 'not_found'].includes(code) ? t[code] : undefined;
    }

    return {
      request() {
        const fields = {};
        if (panel === 'posts' && route?.id) fields.id = route.id;
        if (panel === 'threads' && route?.board) fields.board = route.board;
        return [panel === 'journal' ? 'journal' : 'br_' + panel, fields];
      },
      render(parent, data, rows, before, loadMore) {
        parent.replaceChildren();
        const section = node(parent, 'section', 'br-admin');
        node(section, 'h2', '', t.title);
        const tabs = node(section, 'nav', 'br-admin-controls');
        tabs.setAttribute('aria-label', t.title);
        for (const view of views) {
          const tab = button(tabs, t[view], view, () => choose(view));
          tab.setAttribute('aria-pressed', String(panel === view));
        }
        if (panel === 'boards')
          button(section, t.br_board_add, 'br_board_add', () => decide('br_board_add', {}, t.br_board_add));
        if (!data) return;
        if (panel === 'posts' && route?.id) node(section, 'p', 'br-admin-meta', t.thread + ' #' + route.id);
        if (panel === 'threads' && route?.board) node(section, 'p', 'br-admin-meta', '/' + route.board + '/');
        const list = node(section, 'div', 'br-admin-list');
        if (!rows.length) node(list, 'p', 'ls-empty', t.none);
        for (const row of rows) renderRow(list, row);
        if (before) button(section, t.more, 'more', loadMore);
      },
      dispose: close,
      error,
    };
  }

  window.lagoonBredditAdmin = { create };
})();
