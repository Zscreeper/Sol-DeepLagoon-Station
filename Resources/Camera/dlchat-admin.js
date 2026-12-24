(() => {
  'use strict';

  const words = {
    ru: {
      title: 'Модерация DLChat', public: 'Публичные сообщества', profiles: 'Профили', posts: 'Публичные сообщения',
      reports: 'Жалобы', evidence: 'Материалы жалобы', bans: 'Запреты письма', journal: 'Журнал', none: 'Записей нет.',
      more: 'Ещё записи', moreEvidence: 'Следующий материал', case: 'Жалоба', item: 'Запись', chat: 'Сообщество',
      accountScope: 'Логин DLChat', playerScope: 'UID игрока SS14', reporter: 'Заявитель', author: 'Автор',
      reason: 'Причина', scope: 'Область запрета', minutes: 'Минуты (0 — бессрочно)', permanent: 'Бессрочно',
      resolution: 'Решение', before: 'Предыдущее сообщение', after: 'Следующее сообщение', target: 'Объект жалобы',
      channel: 'Канал', group: 'Группа', message: 'Сообщение', profile: 'Профиль', community: 'Сообщество',
      post: 'Сообщение', hidden: 'Скрыто', held: 'Сообщество закрыто', active: 'Действует', expired: 'Завершён',
      reportOpen: 'Открыта', reportClosed: 'Закрыта', close: 'Закрыть', cancel: 'Отмена',
      photo: 'Фото', avatar: 'Аватар', unavailable: 'Фото недоступно.', retry: 'Проверьте запись и повторите запрос.',
      dc_hide: 'Скрыть сообщение', dc_restore: 'Вернуть сообщение', dc_close: 'Закрыть сообщество',
      dc_reopen: 'Вернуть сообщество', dc_hide_style: 'Скрыть оформление', dc_restore_style: 'Вернуть оформление',
      dc_hide_case: 'Скрыть объект жалобы', dc_restore_case: 'Вернуть объект жалобы',
      dc_close_case: 'Закрыть сообщество', dc_reopen_case: 'Вернуть сообщество',
      dc_resolve: 'Закрыть жалобу', dc_ban: 'Запретить писать', dc_unban: 'Снять запрет',
      dc_report: 'Жалоба подана', dc_evidence_read: 'Открыты материалы жалобы', dc_evidence_photo: 'Открыто фото жалобы',
      invalid_reason: 'Укажите причину длиной от 1 до 500 символов.', already_done: 'Действие уже выполнено.',
      not_found: 'Запись недоступна.',
    },
    en: {
      title: 'DLChat moderation', public: 'Public communities', profiles: 'Profiles', posts: 'Public messages',
      reports: 'Reports', evidence: 'Report evidence', bans: 'Writing restrictions', journal: 'Audit log', none: 'No entries.',
      more: 'More entries', moreEvidence: 'Next evidence item', case: 'Report', item: 'Item', chat: 'Community',
      accountScope: 'DLChat login', playerScope: 'SS14 player UID', reporter: 'Reporter', author: 'Author',
      reason: 'Reason', scope: 'Restriction scope', minutes: 'Minutes (0 for permanent)', permanent: 'Permanent',
      resolution: 'Decision', before: 'Previous message', after: 'Following message', target: 'Reported item',
      channel: 'Channel', group: 'Group', message: 'Message', profile: 'Profile', community: 'Community',
      post: 'Message', hidden: 'Hidden', held: 'Community closed', active: 'Active', expired: 'Ended',
      reportOpen: 'Open', reportClosed: 'Closed', close: 'Close', cancel: 'Cancel',
      photo: 'Photo', avatar: 'Avatar', unavailable: 'Photo unavailable.', retry: 'Check the entry and try again.',
      dc_hide: 'Hide message', dc_restore: 'Restore message', dc_close: 'Close community',
      dc_reopen: 'Restore community', dc_hide_style: 'Hide appearance', dc_restore_style: 'Restore appearance',
      dc_hide_case: 'Hide reported item', dc_restore_case: 'Restore reported item',
      dc_close_case: 'Close community', dc_reopen_case: 'Restore community',
      dc_resolve: 'Close report', dc_ban: 'Restrict writing', dc_unban: 'Lift restriction',
      dc_report: 'Report submitted', dc_evidence_read: 'Report evidence opened', dc_evidence_photo: 'Evidence photo opened',
      invalid_reason: 'Enter a reason of 1–500 characters.', already_done: 'This action was already completed.',
      not_found: 'Item unavailable.',
    },
  };
  const views = ['public', 'profiles', 'posts', 'reports', 'bans', 'journal'];
  const banSources = { public: 'community', profiles: 'profile', posts: 'post', reports: 'case' };

  function create(route, lang, ui) {
    const { root, node, button, request, navigate, media, refresh } = ui;
    const t = words[lang] || words.en;
    const dates = new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' });
    const panel = views.includes(route?.category) || route?.category === 'evidence' && route.id ? route.category : 'reports';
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
      const entry = node(root, 'dialog', 'dc-admin-dialog');
      entry.setAttribute('aria-label', label);
      entry.addEventListener('close', () => {
        entry.remove();
        if (modal === entry) modal = null;
      }, { once: true });
      modal = entry;
      return entry;
    }

    function field(parent, caption, tag) {
      return node(node(parent, 'label', 'dc-admin-field', caption), tag);
    }

    function decide(action, fields, row) {
      const label = t[action] + ' #' + row.id;
      const entry = dialog(label);
      node(entry, 'h3', '', label);
      const form = node(entry, 'form', 'dc-admin-form');
      const reason = field(form, t.reason, 'textarea');
      reason.required = true;
      reason.maxLength = 1000;
      const scope = action === 'dc_ban' ? field(form, t.scope, 'select') : null;
      const expiry = scope ? field(form, t.minutes, 'input') : null;
      if (scope) {
        if (row.actor_uid) node(scope, 'option', '', t.playerScope).value = 'player';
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
      const actions = node(form, 'div', 'dc-admin-controls');
      button(actions, t[action], action, null, { primary: true, submit: true });
      button(actions, t.cancel, 'cancel', close);
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = reason.value.trim();
        if (!text || Array.from(reason.value).length > 500) {
          note.textContent = t.invalid_reason;
          return;
        }
        const payload = { id: row.id, ...fields, text };
        if (scope) {
          payload.kind = banSources[panel];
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
      reason.focus();
    }

    function gallery(item, row) {
      if (!row.photo_mask) return;
      const evidence = panel === 'evidence';
      const target = { public: 'avatar', profiles: 'profile', posts: 'post', evidence: 'evidence' }[panel];
      const grid = node(item, 'div', 'dc-admin-controls dc-admin-photos');
      for (let slot = 0; slot < 4; slot++) {
        if (!(row.photo_mask & (1 << slot))) continue;
        const label = target === 'avatar' || target === 'profile' ? t.avatar : t.photo + ' ' + (slot + 1);
        const fields = { site: 15, target, id: evidence ? row.case_id : row.id, slot };
        if (evidence) fields.reply_id = row.id;
        const open = button(grid, label, 'dc_photo', () => {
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
        if (evidence) continue;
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

    function controls(item, row) {
      const bar = node(item, 'div', 'dc-admin-controls');
      const action = (name, fields = {}) => button(bar, t[name], name, () => decide(name, fields, row));
      if (panel === 'bans') {
        if (row.active) action('dc_unban');
        return;
      }
      if (panel === 'public') {
        button(bar, t.posts, 'dc-community-posts', () => choose('posts', { id: row.id }));
        action(row.closed ? 'dc_reopen' : 'dc_close');
      }
      if (panel === 'public' || panel === 'profiles')
        action(row.hidden ? 'dc_restore_style' : 'dc_hide_style', { target: panel === 'public' ? 'community' : 'profile' });
      if (panel === 'posts') action(row.hidden ? 'dc_restore' : 'dc_hide');
      if (panel === 'reports') {
        button(bar, t.evidence, 'dc-open-evidence', () => choose('evidence', { id: row.id }));
        if (row.available) {
          action(row.hidden ? 'dc_restore_case' : 'dc_hide_case');
          if (row.kind === 'community') action(row.closed ? 'dc_reopen_case' : 'dc_close_case');
        }
        if (!row.resolved) action('dc_resolve');
      }
      if (row.account_id || row.actor_uid) action('dc_ban');
    }

    function meta(item, values) {
      node(item, 'p', 'dc-admin-meta', values.filter(Boolean).join(' · '));
    }

    function renderRow(list, row) {
      const item = node(list, 'article', 'dc-admin-row');
      if (panel === 'journal') {
        node(item, 'h3', '', t[row.action] || row.action);
        meta(item, [time(row.at), row.actor, row.item_id ? '#' + row.item_id : '']);
        node(item, 'p', 'dc-admin-text', row.details);
        return;
      }
      if (panel === 'bans') {
        node(item, 'h3', '', [t[row.target === 'account' ? 'accountScope' : 'playerScope'], row.subject].join(' · '));
        meta(item, [t[row.kind], '#' + row.item_id, row.active ? t.active : t.expired, row.expires ? time(row.expires) : t.permanent]);
        node(item, 'p', 'dc-admin-text', row.text);
        controls(item, row);
        return;
      }
      if (panel === 'reports') {
        node(item, 'h3', '', t.case + ' #' + row.id);
        meta(item, [t[row.kind] + ' #' + row.item_id, row.resolved ? t.reportClosed : t.reportOpen, time(row.created)]);
        meta(item, [t.reporter, row.reporter_name, row.reporter_uid]);
        meta(item, row.actor_uid || row.login ? [t.author, row.login, row.actor_name, row.actor_uid] : []);
        node(item, 'p', 'dc-admin-text', row.text);
        if (row.resolution) node(item, 'p', 'dc-admin-text', t.resolution + ' — ' + row.resolution);
        controls(item, row);
        return;
      }

      const evidence = panel === 'evidence';
      node(item, 'h3', '', row.title || (evidence ? t[row.role] : t.item) + ' #' + (evidence ? row.item_id : row.id));
      meta(item, [evidence && t[row.role], evidence && t.item + ' #' + row.item_id, t[row.kind],
        time(row.created), row.closed && t.held, row.hidden && t.hidden]);
      meta(item, [row.login, row.actor_name, row.actor_uid]);
      if (row.text) node(item, 'p', 'dc-admin-text', row.text);
      gallery(item, row);
      if (!evidence) controls(item, row);
    }

    function error(code) {
      return ['invalid_reason', 'already_done', 'not_found'].includes(code) ? t[code] : undefined;
    }

    return {
      request() {
        const fields = {};
        if ((panel === 'posts' || panel === 'evidence') && route?.id) fields.id = route.id;
        return [panel === 'journal' ? 'journal' : 'dc_' + panel, fields];
      },
      render(parent, data, rows, before, loadMore) {
        parent.replaceChildren();
        const section = node(parent, 'section', 'dc-admin');
        node(section, 'h2', '', t.title);
        const tabs = node(section, 'nav', 'dc-admin-controls');
        tabs.setAttribute('aria-label', t.title);
        for (const view of views) {
          const tab = button(tabs, t[view], view, () => choose(view));
          tab.setAttribute('aria-pressed', String(panel === view || panel === 'evidence' && view === 'reports'));
        }
        if (!data) return;
        if (panel === 'evidence') node(section, 'h3', '', t.evidence + ' #' + route.id);
        if (panel === 'posts' && route?.id) node(section, 'p', 'dc-admin-meta', t.chat + ' #' + route.id);
        const list = node(section, 'div', 'dc-admin-list');
        if (!rows.length) node(list, 'p', 'ls-empty', t.none);
        for (const row of rows) renderRow(list, row);
        if (before) button(section, panel === 'evidence' ? t.moreEvidence : t.more, 'more', loadMore);
      },
      dispose: close,
      error,
    };
  }

  window.lagoonDLChatAdmin = { create };
})();
