(() => {
  'use strict';

  const words = {
    ru: {
      title: 'Модерация Caelestinus News', news_articles: 'Статьи', news_reports: 'Жалобы',
      news_versions: 'Версии', journal: 'Журнал', none: 'Записей нет.', article: 'Статья',
      version: 'Версия', previous: 'Предыдущая версия', current: 'Последняя версия', more: 'Ещё записи',
      removed: 'Снята с публикации автором', hidden: 'Скрыта модератором', visible: 'Опубликована',
      pinned: 'Закреплена', open: 'Жалоба открыта', resolved: 'Жалоба закрыта',
      resolution: 'Решение', report: 'Жалоба', articleText: 'Материал жалобы',
      photo: 'Фото', cover: 'Обложка', unavailable: 'Фото недоступно.', close: 'Закрыть', cancel: 'Отмена',
      reason: 'Причина', retry: 'Проверьте состояние записи и повторите запрос.',
      news_report: 'Жалоба подана', news_hide: 'Скрыть статью', news_restore: 'Вернуть статью',
      news_unpin: 'Снять закрепление', news_resolve: 'Закрыть жалобу',
      grant_editor: 'Права редактора выданы', remove_editor: 'Права редактора сняты',
      category: 'Рубрика добавлена', publish: 'Статья опубликована', edit: 'Правка опубликована',
      withdraw: 'Статья снята автором', discard: 'Черновик удалён',
      pin: 'Статья закреплена', unpin: 'Закрепление снято автором',
      invalid_reason: 'Укажите причину длиной от 1 до 500 символов.',
      already_done: 'Действие уже выполнено. Обновите список.', not_found: 'Запись недоступна.',
    },
    en: {
      title: 'Caelestinus News moderation', news_articles: 'Articles', news_reports: 'Reports',
      news_versions: 'Versions', journal: 'Audit log', none: 'No entries.', article: 'Article',
      version: 'Version', previous: 'Previous version', current: 'Latest version', more: 'More entries',
      removed: 'Withdrawn by author', hidden: 'Hidden by moderator', visible: 'Published',
      pinned: 'Pinned', open: 'Open report', resolved: 'Closed report',
      resolution: 'Decision', report: 'Report', articleText: 'Reported version',
      photo: 'Photo', cover: 'Cover', unavailable: 'Photo unavailable.', close: 'Close', cancel: 'Cancel',
      reason: 'Reason', retry: 'Check the entry and try again.',
      news_report: 'Report submitted', news_hide: 'Hide article', news_restore: 'Restore article',
      news_unpin: 'Unpin article', news_resolve: 'Close report',
      grant_editor: 'Editor access granted', remove_editor: 'Editor access revoked',
      category: 'Category added', publish: 'Article published', edit: 'Revision published',
      withdraw: 'Article withdrawn by author', discard: 'Draft discarded',
      pin: 'Article pinned', unpin: 'Article unpinned by author',
      invalid_reason: 'Enter a reason of 1–500 characters.',
      already_done: 'This action was already completed. Refresh the list.', not_found: 'Entry unavailable.',
    },
  };
  const views = ['news_articles', 'news_reports', 'news_versions', 'journal'];

  function create(_route, lang, ui) {
    const { root, node, button, time, request, media, refresh } = ui;
    const t = words[lang] || words.en;
    let panel = 'news_reports';
    let articleFilter = 0;
    let modal = null;
    let container = null;

    function close() {
      modal?.close();
    }

    function dialog(label) {
      close();
      const entry = node(root, 'dialog', 'news-admin-dialog');
      entry.setAttribute('aria-label', label);
      entry.addEventListener('close', () => {
        entry.remove();
        if (modal === entry) modal = null;
      }, { once: true });
      modal = entry;
      return entry;
    }

    function choose(view, id = 0) {
      panel = view;
      articleFilter = id;
      if (container) render(container, null, []);
      refresh();
    }

    function decide(action, id, label) {
      const entry = dialog(label);
      node(entry, 'h3', '', label);
      const form = node(entry, 'form', 'news-admin-decision');
      const caption = node(form, 'label', '', t.reason);
      const reason = node(caption, 'textarea');
      reason.required = true;
      reason.maxLength = 1000;
      const note = node(form, 'p', 'ls-error');
      note.setAttribute('role', 'status');
      const controls = node(form, 'div', 'news-admin-controls');
      button(controls, t[action], action, null, { primary: true, submit: true });
      button(controls, t.cancel, 'cancel', () => entry.close());
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = reason.value.trim();
        if (!text || Array.from(reason.value).length > 500) {
          note.textContent = t.invalid_reason;
          return;
        }
        note.textContent = '';
        request(action, { id, text }, () => {
          entry.close();
          refresh();
        }, response => {
          note.textContent = error(response?.error) || t.retry;
        });
      });
      entry.showModal();
      reason.focus();
    }

    function gallery(item, version, mask) {
      if (!mask) return;
      const grid = node(item, 'div', 'news-admin-photos');
      for (let slot = 0; slot < 8; slot++) {
        if (!(mask & (1 << slot))) continue;
        const label = slot === 0 ? t.cover : t.photo + ' ' + slot;
        const fields = { site: 16, target: 'news_photo', id: version, slot };
        const open = button(grid, label, 'news_photo', () => {
          const entry = dialog(label);
          const image = node(entry, 'img');
          image.alt = label;
          const status = node(entry, 'p', '', label);
          status.setAttribute('role', 'status');
          button(entry, t.close, 'close', () => entry.close());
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

    function details(parent, caption, text) {
      if (!text) return;
      const section = node(parent, 'details', 'news-admin-details');
      node(section, 'summary', '', caption);
      node(section, 'p', '', text);
    }

    function renderRow(list, row) {
      const item = node(list, 'article', 'news-admin-row');
      if (panel === 'journal') {
        node(item, 'h3', '', t[row.action] || row.action);
        const meta = node(item, 'p', 'news-admin-meta', [row.actor, '#' + row.item_id, ''].join(' · '));
        time(meta, row.at);
        node(item, 'p', 'news-admin-text', row.details);
        return;
      }

      const isArticle = panel === 'news_articles';
      const isReport = panel === 'news_reports';
      const article = isArticle ? row.id : row.article_id;
      const version = panel === 'news_versions' ? row.id : row.version_id;
      const status = isReport ? row.resolved ? t.resolved : t.open : isArticle
        ? row.removed ? t.removed : row.hidden ? t.hidden : row.withdrawn ? t.removed : row.pinned ? t.pinned : t.visible
        : row.retired ? t.previous : t.current;
      node(item, 'h3', '', row.title);
      const meta = node(item, 'p', 'news-admin-meta',
        [t.article + ' #' + article, t.version + ' #' + version, status, ''].join(' · '));
      time(meta, row.created);
      if (isArticle)
        node(item, 'p', 'news-admin-meta', [row.signature, row.author_uid].filter(Boolean).join(' · '));
      if (isReport) {
        node(item, 'p', 'news-admin-meta', [t.report + ' #' + row.id, row.actor_name, row.actor_uid].join(' · '));
        node(item, 'p', 'news-admin-text', row.text);
        details(item, t.resolution, row.resolution);
      }
      if (!isArticle)
        details(item, isReport ? t.articleText : t.version + ' #' + version,
          [row.lead, isReport ? row.article_text : row.text].filter(Boolean).join('\n\n'));
      gallery(item, version, row.photo_mask);

      const actions = node(item, 'div', 'news-admin-controls');
      if (isArticle || isReport)
        button(actions, t.news_versions, 'news_versions', () => choose('news_versions', article));
      if ((isArticle || isReport) && !row.removed) {
        const visibility = row.hidden ? 'news_restore' : 'news_hide';
        if (row.hidden || !row.withdrawn)
          button(actions, t[visibility], visibility, () => decide(visibility, article, t[visibility] + ' #' + article));
        if (row.pinned)
          button(actions, t.news_unpin, 'news_unpin', () => decide('news_unpin', article, t.news_unpin + ' #' + article));
      }
      if (isReport && !row.resolved)
        button(actions, t.news_resolve, 'news_resolve', () => decide('news_resolve', row.id, t.news_resolve + ' #' + row.id));
    }

    function error(code) {
      return ['invalid_reason', 'already_done', 'not_found'].includes(code) ? t[code] : undefined;
    }

    function render(parent, data, rows, before, older) {
      container = parent;
      parent.replaceChildren();
      const section = node(parent, 'div', 'news-admin');
      node(section, 'h2', '', t.title);
      const tabs = node(section, 'nav', 'news-admin-controls');
      tabs.setAttribute('aria-label', t.title);
      for (const view of views) {
        const selected = panel === view;
        const title = selected && articleFilter ? t[view] + ' · #' + articleFilter : t[view];
        const tab = button(tabs, title, view, () => choose(view));
        tab.setAttribute('aria-pressed', String(selected));
      }
      if (!data) return;
      const list = node(section, 'div', 'news-admin-list');
      if (!rows.length) node(list, 'p', 'ls-empty', t.none);
      for (const row of rows) renderRow(list, row);
      if (before) button(section, t.more, 'more', older);
    }

    return {
      request: () => [panel, panel === 'news_versions' && articleFilter ? { id: articleFilter } : {}],
      render,
      dispose: close,
      error,
    };
  }

  window.lagoonNewsAdmin = { create };
})();
