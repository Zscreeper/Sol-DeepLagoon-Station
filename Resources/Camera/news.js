(() => {
  'use strict';

  const words = {
    ru: {
      home: 'Главная', archive: 'Архив', editorial: 'Редакция',
      search: 'Найти', query: 'Поиск по статьям', results: 'Результаты поиска', all: 'Все рубрики',
      latest: 'Последние публикации', empty: 'Публикаций пока нет.', noResults: 'Статьи не найдены.',
      pinned: 'Закреплено', edited: 'Обновлено', start: 'С даты', end: 'По дату', apply: 'Показать',
      more: 'Показать ещё', unavailable: 'Материал недоступен.', videoUnavailable: 'Видео недоступно.',
      video: 'Смотреть в DeepTube', discuss: 'Обсудить в Twinker', report: 'Пожаловаться',
      reason: 'Причина жалобы', send: 'Отправить жалобу', reported: 'Жалоба отправлена.',
      cancel: 'Отмена', close: 'Закрыть', newDraft: 'Новый материал', myDrafts: 'Мои материалы',
      draft: 'Черновик', public: 'Опубликовано', hidden: 'Скрыто модерацией', edit: 'Редактировать',
      preview: 'Предпросмотр', write: 'Вернуться к редактированию', title: 'Заголовок', lead: 'Анонс',
      category: 'Рубрика', chooseCategory: 'Выберите рубрику', addCategory: 'Добавить рубрику',
      categoryName: 'Название рубрики', policy: 'Правила публикации', noAccess: 'Редакция доступна назначенным редакторам.',
      addPhoto: 'Вставить фото', chooseCover: 'Выбрать обложку', caption: 'Подпись к фото', cover: 'Обложка',
      gallery: 'Выбор снимка', noPhotos: 'На устройстве и подключённой камере нет снимков.',
      device: 'Галерея устройства', camera: 'Подключённая камера', photo: 'Снимок', photoError: 'Снимок недоступен.', photoQuota: 'Хранилище снимков заполнено.',
      addVideo: 'Вставить видео', videoId: 'ID ролика или адрес deeptube.dl/watch/…',
      invalidVideo: 'Укажите ID ролика DeepTube или адрес страницы просмотра.',
      addBlock: 'Добавить блок', paragraph: 'Абзац', heading: 'Подзаголовок', quote: 'Цитата', list: 'Список',
      numbered: 'Нумерованный список', strong: 'Полужирный', emphasis: 'Курсив', listHint: 'Один пункт на строку',
      up: 'Переместить выше', down: 'Переместить ниже', remove: 'Убрать', save: 'Сохранить черновик',
      saving: 'Сохранение…', saved: 'Черновик сохранён', unsaved: 'Есть несохранённые изменения.', retry: 'Повторить',
      leave: 'Покинуть страницу с несохранёнными изменениями?', publish: 'Опубликовать', publishEdit: 'Выпустить правку',
      withdraw: 'Снять с публикации', withdrawConfirm: 'Снять материал с публикации?', discard: 'Удалить черновик', discardConfirm: 'Удалить этот черновик?',
      pin: 'Закрепить', unpin: 'Открепить', pinHelp: 'У выпуска три места для закреплённых материалов. Новый вытесняет закреплённый раньше всех.',
      validation: 'Заполните заголовок, анонс, рубрику и текст материала.',
      tooLarge: 'Материал превышает допустимый размер. Сократите текст.',
      conflict: 'На сервере уже есть другая версия. Скопируйте изменения перед перезагрузкой.',
      duplicatePhoto: 'Этот снимок уже есть в материале.', mediaLimit: 'Доступно до 8 снимков с обложкой и до 3 роликов.',
      dates: 'Дата начала должна быть раньше даты окончания.',
    },
    en: {
      home: 'Front page', archive: 'Archive', editorial: 'Newsroom',
      search: 'Search', query: 'Search articles', results: 'Search results', all: 'All sections',
      latest: 'Latest stories', empty: 'No stories yet.', noResults: 'No stories found.',
      pinned: 'Pinned', edited: 'Updated', start: 'From', end: 'Through', apply: 'Show',
      more: 'Show more', unavailable: 'This story is unavailable.', videoUnavailable: 'Video unavailable.',
      video: 'Watch on DeepTube', discuss: 'Discuss on Twinker', report: 'Report',
      reason: 'Reason for reporting', send: 'Submit report', reported: 'Report submitted.',
      cancel: 'Cancel', close: 'Close', newDraft: 'New story', myDrafts: 'My stories',
      draft: 'Draft', public: 'Published', hidden: 'Hidden by moderation', edit: 'Edit',
      preview: 'Preview', write: 'Back to editing', title: 'Headline', lead: 'Summary',
      category: 'Section', chooseCategory: 'Choose a section', addCategory: 'Add section',
      categoryName: 'Section name', policy: 'Publication rules', noAccess: 'The newsroom is open to assigned editors.',
      addPhoto: 'Insert photo', chooseCover: 'Choose cover photo', caption: 'Photo caption', cover: 'Cover photo',
      gallery: 'Choose a photo', noPhotos: 'No photos on this device or the connected camera.',
      device: 'Device gallery', camera: 'Connected camera', photo: 'Photo', photoError: 'Photo unavailable.', photoQuota: 'Photo storage is full.',
      addVideo: 'Insert video', videoId: 'Video ID or deeptube.dl/watch/… address',
      invalidVideo: 'Enter a DeepTube video ID or watch page address.',
      addBlock: 'Add block', paragraph: 'Paragraph', heading: 'Subheading', quote: 'Quote', list: 'List',
      numbered: 'Numbered list', strong: 'Bold', emphasis: 'Italic', listHint: 'One item per line',
      up: 'Move up', down: 'Move down', remove: 'Remove', save: 'Save draft',
      saving: 'Saving…', saved: 'Draft saved', unsaved: 'There are unsaved changes.', retry: 'Retry',
      leave: 'Leave this page with unsaved changes?', publish: 'Publish', publishEdit: 'Publish revision',
      withdraw: 'Withdraw', withdrawConfirm: 'Withdraw this story from publication?', discard: 'Delete draft', discardConfirm: 'Delete this draft?',
      pin: 'Pin', unpin: 'Unpin', pinHelp: 'The front page has three pinned slots. Pinning a story replaces the oldest pin when all slots are full.',
      validation: 'Enter a headline, summary, section, and story text.',
      tooLarge: 'The story exceeds the size limit. Shorten its text.',
      conflict: 'A different version has been saved. Copy your changes before reloading.',
      duplicatePhoto: 'This photo is already in the story.', mediaLimit: 'Up to 8 photos including the cover, and up to 3 videos.',
      dates: 'The starting date must precede the ending date.',
    },
  };

  const safeId = value => /^[1-9]\d*$/.test(String(value)) && Number.isSafeInteger(Number(value)) ? Number(value) : 0;
  const day = value => /^\d{4}-\d{2}-\d{2}$/.test(value || '') &&
    Number.isFinite(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value ? value : '';
  const unix = value => Date.parse(value) / 1000;

  function parse(pathname, query) {
    const parts = pathname.replace(/^\/|\/$/g, '').split('/');
    const [view = '', key] = parts;
    const params = new URLSearchParams(query);
    if (parts.length > 2) return null;
    if (view === 'search' && !key && (!query || params.size === 1 && params.has('q')))
      return { view, query: (params.get('q') || '').trim().slice(0, 120) };
    if (view === 'archive' && !key && [...params.keys()].every(p => ['after', 'until', 'category'].includes(p))) {
      const after = day(params.get('after'));
      const until = day(params.get('until'));
      const category = safeId(params.get('category'));
      if (params.get('after') && !after || params.get('until') && !until || params.get('category') && !category ||
          (after && until && after > until)) return null;
      return { view, after, until, category };
    }
    if (query) return null;
    if (['', 'editorial', 'personal', 'bookmarks'].includes(view) && !key) return { view: view || 'home' };
    if (view === 'draft' && key === 'new') return { view, id: 0 };
    if (['article', 'category', 'draft', 'collection'].includes(view) && safeId(key)) return { view, id: safeId(key) };
    return null;
  }

  function path(route) {
    if (!route || route.view === 'home') return '';
    const { view, id } = route;
    if (view === 'search') return '/search' + (route.query ? '?q=' + encodeURIComponent(route.query) : '');
    if (view === 'archive') {
      const params = new URLSearchParams();
      for (const key of ['after', 'until', 'category'])
        if (route[key]) params.set(key, route[key]);
      return '/archive' + (params.size ? '?' + params : '');
    }
    return '/' + view + (view === 'draft' ? '/' + (id || 'new') : id ? '/' + id : '');
  }

  function shape(route) {
    switch (route.view) {
      case 'article': return ['article', { id: route.id }];
      case 'collection': return ['collection', { id: route.id }];
      case 'category': return ['archive', { category: route.id }];
      case 'archive': return ['archive', {
        ...(route.category ? { category: route.category } : {}),
        ...(route.after ? { after: unix(route.after) } : {}),
        ...(route.until ? { until: unix(route.until) + 86400 } : {}),
      }];
      case 'search': return route.query ? ['search', { query: route.query }] : ['state', {}];
      case 'editorial': return ['drafts', {}];
      case 'personal': case 'bookmarks': return [route.view, {}];
      case 'draft': return route.id ? ['draft', { id: route.id }] : ['state', {}];
      default: return ['feed', {}];
    }
  }

  // This subset creates text nodes and a fixed set of elements. Stored text is never interpreted as HTML.
  function bodyBlocks(text) {
    return String(text || '').replace(/\r/g, '').split(/\n(?:[ \t]*\n)+/).filter(Boolean).map(block => {
      const photo = /^\[photo:([0-7])\](?: (.*))?$/.exec(block);
      const video = /^\[video:([1-9]\d*)\]$/.exec(block);
      if (photo) return { type: 'photo', slot: Number(photo[1]), text: photo[2] || '' };
      if (video && safeId(video[1])) return { type: 'video', id: safeId(video[1]) };
      if (block.startsWith('## ')) return { type: 'heading', text: block.slice(3) };
      if (block.split('\n').every(line => line.startsWith('> ')))
        return { type: 'quote', text: block.split('\n').map(line => line.slice(2)).join('\n') };
      if (block.split('\n').every(line => line.startsWith('- ')))
        return { type: 'list', text: block.split('\n').map(line => line.slice(2)).join('\n') };
      if (block.split('\n').every(line => /^\d+\. /.test(line)))
        return { type: 'numbered', text: block.split('\n').map(line => line.replace(/^\d+\. /, '')).join('\n') };
      return { type: 'paragraph', text: block.replace(/^\\(?=\[|## |>|-|\d+\. )/, '') };
    });
  }

  function writeText(block) {
    const value = block.text.trim();
    if (!value) return '';
    if (block.type === 'heading') return '## ' + value.replace(/\s*\n\s*/g, ' ');
    if (block.type === 'quote') return value.split('\n').map(line => '> ' + line).join('\n');
    if (block.type === 'list') return value.split('\n').filter(line => line.trim()).map(line => '- ' + line).join('\n');
    if (block.type === 'numbered')
      return value.split('\n').filter(line => line.trim()).map((line, i) => (i + 1) + '. ' + line).join('\n');
    return value.split(/\n(?:[ \t]*\n)+/).map(line => /^(?:\[|## |>|-|\d+\. )/.test(line) ? '\\' + line : line).join('\n\n');
  }

  function inline(parent, text) {
    const pattern = /\*\*([^*\n]+)\*\*|\*([^*\n]+)\*/g;
    let offset = 0;
    for (const match of text.matchAll(pattern)) {
      parent.append(document.createTextNode(text.slice(offset, match.index)));
      const element = document.createElement(match[1] ? 'strong' : 'em');
      element.textContent = match[1] || match[2];
      parent.append(element);
      offset = match.index + match[0].length;
    }
    parent.append(document.createTextNode(text.slice(offset)));
  }

  function draftFrom(article = {}, categories = []) {
    const parsed = bodyBlocks(article.text);
    const photos = new Map((article.photos || []).filter(photo => photo.slot > 0).map(photo => [photo.slot, photo.id]));
    const videos = new Map((article.videos || []).map(video => [video.id, video.available]));
    const blocks = [];
    let coverText = '';
    for (const block of parsed) {
      if (block.type === 'photo') {
        if (block.slot === 0) coverText = block.text;
        else if (photos.has(block.slot)) {
          blocks.push({ type: 'photo', id: photos.get(block.slot), text: block.text, slot: block.slot });
          photos.delete(block.slot);
        }
      } else if (block.type === 'video') {
        if (videos.has(block.id)) {
          blocks.push({ ...block, available: videos.get(block.id) });
          videos.delete(block.id);
        }
      } else blocks.push(block);
    }
    for (const [slot, id] of photos) blocks.push({ type: 'photo', id, slot, text: '' });
    for (const [id, available] of videos) blocks.push({ type: 'video', id, available });
    if (!blocks.length) blocks.push({ type: 'paragraph', text: '' });
    return {
      id: article.id || 0, version: article.version || 0, published: article.published,
      pinned: article.pinned, hidden: article.hidden, signature: article.signature,
      title: article.title || '', bio: article.lead || '', category: article.category || categories[0]?.id || 0,
      cover: article.cover || 0, coverText, blocks,
    };
  }

  function payloadFor(draft) {
    const photos = [];
    const videos = [];
    const blocks = [];
    if (draft.cover && draft.coverText) blocks.push('[photo:0] ' + draft.coverText.trim());
    for (const block of draft.blocks) {
      if (block.type === 'photo') {
        photos.push(block.id);
        blocks.push('[photo:' + photos.length + ']' + (block.text ? ' ' + block.text.trim() : ''));
      } else if (block.type === 'video') {
        videos.push(block.id);
        blocks.push('[video:' + block.id + ']');
      } else {
        const value = writeText(block);
        if (value) blocks.push(value);
      }
    }
    return {
      id: draft.id, version: draft.version, title: draft.title.trim(), bio: draft.bio.trim(),
      text: blocks.join('\n\n'), category: draft.category, cover: draft.cover, photos, videos,
    };
  }

  function create(destination, lang, api) {
    const route = destination || { view: 'home' };
    const w = words[lang] || words.en;
    const personal = lang === 'ru'
      ? { feed: 'Моя лента', saved: 'Закладки', follow: 'Добавить в мою ленту', unfollow: 'Убрать из моей ленты', save: 'В закладки', remove: 'Убрать из закладок', empty: 'Выберите рубрику, чтобы добавить её в свою ленту.' }
      : { feed: 'My feed', saved: 'Bookmarks', follow: 'Add to my feed', unfollow: 'Remove from my feed', save: 'Bookmark', remove: 'Remove bookmark', empty: 'Choose a section to add to your feed.' };
    const saved = lang === 'ru'
      ? { title: 'Мои подборки', name: 'Название подборки', create: 'Создать подборку', delete: 'Удалить подборку', add: 'Добавить в подборку', remove: 'Убрать из подборки' }
      : { title: 'My collections', name: 'Collection name', create: 'Create collection', delete: 'Delete collection', add: 'Add to collection', remove: 'Remove from collection' };
    const { root, node, button, request, navigate, navigateSite, time, media } = api;
    root.classList.add('cn-paper');
    let host, model, section, notice, editor, dialog;
    let items = [];
    let pending = 0;
    let saving = false;
    let saveTimer;
    let blocked = false;
    let preview = false;
    let afterSave = null;
    let disposed = false;

    function action(parent, label, name, onClick, options = {}) {
      const element = button(parent, label, name, onClick, options);
      element.className = 'cn-button' + (options.primary ? ' cn-primary' : '');
      return element;
    }

    function leave(move) {
      if (!editor || !pending) return move();
      if (blocked || !checkSize(payloadFor(editor))) {
        confirmAction(w.leave, lang === 'ru' ? 'Покинуть страницу' : 'Leave page', () => {
          pending = 0;
          move();
        });
        return;
      }
      flush(move);
    }

    function jump(next) {
      leave(() => navigate(next));
    }

    function heading(parent, value) {
      return node(parent, 'h2', 'cn-section-title', value);
    }

    function currentDate() {
      return Intl.DateTimeFormat(lang, { dateStyle: 'full' }).format(new Date());
    }

    function displayNotice(text, error = false) {
      if (!notice?.isConnected) return;
      notice.textContent = text;
      notice.dataset.error = String(error);
    }

    function showShell() {
      host.replaceChildren();
      media?.prune();
      const page = node(host, 'div', 'cn-shell');
      const mast = node(page, 'header', 'cn-mast');
      const utility = node(mast, 'div', 'cn-utility');
      node(utility, 'span', 'cn-date', currentDate());
      const tools = node(utility, 'div', 'cn-actions');
      if (model.editor) action(tools, w.editorial, 'news-editorial', () => jump({ view: 'editorial' }));
      const title = node(mast, 'h1');
      action(title, 'Caelestinus News', 'news-home', () => jump({ view: 'home' })).className = 'cn-brand';
      const nav = node(mast, 'nav', 'cn-nav');
      nav.setAttribute('aria-label', 'Caelestinus News');
      function tab(label, next) {
        const element = action(nav, label, 'news-nav', () => jump(next));
        if (route.view === next.view && (route.id || 0) === (next.id || 0)) element.setAttribute('aria-current', 'page');
      }
      tab(w.home, { view: 'home' });
      tab(personal.feed, { view: 'personal' });
      tab(personal.saved, { view: 'bookmarks' });
      for (const rubric of model.categories || []) tab(rubric.name, { view: 'category', id: rubric.id });
      tab(w.archive, { view: 'archive' });
      const search = node(nav, 'form', 'cn-search');
      const input = node(search, 'input');
      input.type = 'search';
      input.placeholder = w.query;
      input.setAttribute('aria-label', w.query);
      input.maxLength = 120;
      input.value = route.query || '';
      action(search, w.search, 'news-search', null, { submit: true });
      search.addEventListener('submit', event => {
        event.preventDefault();
        jump({ view: 'search', query: input.value.trim() });
      });
      section = node(page, 'main', 'cn-main');
    }

    function photo(parent, fields, caption, eager = false, alt = '') {
      const figure = node(parent, 'figure', 'cn-photo');
      const img = node(figure, 'img');
      img.alt = alt;
      if (caption) node(figure, 'figcaption', '', caption);
      const attach = (url, credits) => {
        if (url) window.lagoonPresentArtwork(img, url, credits);
        else {
          img.remove();
          figure.prepend(node(figure, 'div', 'cn-photo-error', w.photoError));
        }
      };
      if (media) media.add(img, { site: 16, ...fields }, attach, eager);
      else attach('');
      return figure;
    }

    function stamp(parent, row) {
      const meta = node(parent, 'div', 'cn-meta');
      if (row.signature) node(meta, 'span', '', row.signature + (row.published ? ' · ' : ''));
      time(meta, row.published);
      if (row.edited && row.updated) {
        node(meta, 'span', '', ' · ' + w.edited + ' ');
        time(meta, row.updated);
      }
    }

    function card(parent, row, featured = false, lead = false) {
      const item = node(parent, 'article', 'cn-card' + (lead ? ' cn-lead' : ''));
      if (featured && !lead && row.cover)
        photo(item, artwork(row, 0), '');
      const info = node(item, 'div');
      if (row.category_name) node(info, 'span', 'cn-kicker', row.category_name);
      if (row.pinned) node(info, 'span', 'cn-flag', w.pinned);
      const title = node(item, featured ? 'h2' : 'h3');
      action(title, row.title, 'news-open', () => jump({ view: 'article', id: row.id })).className = 'cn-headline';
      if (row.lead) node(item, 'p', '', row.lead);
      stamp(item, row);
      if (lead && row.cover) photo(item, artwork(row, 0), '', true);
    }

    function categoryField(parent, label, selected, empty) {
      const field = node(parent, 'label', '', label);
      const input = node(field, 'select');
      input.setAttribute('aria-label', label);
      node(input, 'option', '', empty).value = '0';
      for (const rubric of model.categories || []) node(input, 'option', '', rubric.name).value = String(rubric.id);
      input.value = String(selected || 0);
      return input;
    }

    function archiveForm(parent) {
      const form = node(parent, 'form', 'cn-actions cn-filter');
      const category = categoryField(form, w.category, route.category, w.all);
      const inputs = ['after', 'until'].map((key, index) => {
        const label = node(form, 'label', '', index === 0 ? w.start : w.end);
        const input = node(label, 'input');
        input.type = 'date';
        input.value = route[key] || '';
        return input;
      });
      action(form, w.apply, 'news-filter', null, { submit: true });
      form.addEventListener('submit', event => {
        event.preventDefault();
        const [after, until] = inputs.map(el => el.value);
        if (after && until && after > until) {
          inputs[1].setCustomValidity(w.dates);
          inputs[1].reportValidity();
          return;
        }
        jump({ view: 'archive', category: Number(category.value), after, until });
      });
      inputs.forEach(input => input.addEventListener('input', () => inputs[1].setCustomValidity('')));
    }

    function more(parent, callback) {
      if (!model.next) return;
      action(parent, w.more, 'news-more', () => {
        const [name, fields] = shape(route);
        request(name, { ...fields, before: model.next }, response => {
          callback(response);
          show();
        }, undefined, true);
      });
    }

    function listings() {
      const isHome = route.view === 'home';
      const pinned = model.pinned || [];
      const pins = new Set(pinned.map(row => row.id));
      const first = isHome ? [...pinned, ...items.filter(row => !pins.has(row.id))].slice(0, 3) : [];
      if (first.length) {
        const spread = node(section, 'div', 'cn-feature');
        first.forEach((row, i) => card(spread, row, true, i === 0));
      }
      const rubric = model.categories?.find(row => row.id === route.id);
      const personalized = route.view === 'personal';
      const collection = route.view === 'collection' ? model.collections?.find(row => row.id === route.id) : null;
      heading(section, isHome ? w.latest : route.view === 'search' ? w.results : personalized ? personal.feed :
        route.view === 'bookmarks' ? personal.saved : collection?.title || rubric?.name || w.archive);
      if (route.view === 'bookmarks') {
        heading(section, saved.title);
        const collections = node(section, 'div', 'cn-actions');
        for (const folder of model.collections || [])
          action(collections, folder.title, 'news-collection', () => jump({ view: 'collection', id: folder.id }));
        const form = node(section, 'form', 'cn-actions');
        const name = node(form, 'input');
        name.maxLength = 40;
        name.placeholder = saved.name;
        name.setAttribute('aria-label', saved.name);
        action(form, saved.create, 'news-collection-create', null).type = 'submit';
        form.addEventListener('submit', event => {
          event.preventDefault();
          if (name.value.trim()) request('collection_save', { title: name.value.trim() }, () => api.refresh());
        });
      }
      if (collection) {
        action(section, personal.saved, 'news-collection-back', () => jump({ view: 'bookmarks' }));
        action(section, saved.delete, 'news-collection-delete', () => confirmAction(saved.delete, saved.delete,
          () => request('collection_delete', { id: collection.id }, () => jump({ view: 'bookmarks' }))));
      }
      if (rubric && route.view === 'category') {
        const followed = model.followed?.includes(rubric.id);
        action(section, followed ? personal.unfollow : personal.follow, 'news-follow', () =>
          request('follow_category', { id: rubric.id, enabled: !followed }, () => api.refresh()));
      }
      if (route.view === 'archive') archiveForm(section);
      const stream = node(section, 'div', 'cn-stream');
      const featuredIds = new Set(first.map(row => row.id));
      for (const row of items)
        if (!featuredIds.has(row.id)) card(stream, row);
      if (!first.length && !items.length) node(section, 'p', 'cn-notice', isHome ? w.empty :
        personalized && !model.followed?.length ? personal.empty : w.noResults);
      more(section, response => {
        items = items.concat(response.rows || []);
        model.next = response.next;
      });
    }

    function artwork(row, slot) {
      return { id: row.id, version: row.version, slot };
    }

    function videoCard(parent, entry) {
      const block = node(parent, 'div', 'cn-video');
      node(block, 'strong', '', entry.title || 'DeepTube');
      if (entry.available !== false) action(block, w.video, 'news-watch',
        () => leave(() => navigateSite('deeptube.dl', { view: 'watch', id: entry.id })));
      else node(block, 'p', '', w.videoUnavailable);
    }

    function body(parent, row, draftPreview) {
      const copy = node(parent, 'div', 'cn-copy');
      const blocks = draftPreview?.blocks || bodyBlocks(row.text);
      const photos = new Map((row.photos || []).filter(photo => photo.slot > 0).map(photo => [photo.slot, photo]));
      const videos = new Map((row.videos || []).map(video => [video.id, video]));
      const coverCaption = draftPreview?.coverText || blocks.find(b => b.type === 'photo' && b.slot === 0)?.text;
      if (row.cover) photo(copy, draftPreview ? editorImage({ id: row.cover, slot: 0 }) : artwork(row, 0), coverCaption, true, w.cover);
      for (const block of blocks) {
        if (block.type === 'photo') {
          if (!draftPreview && block.slot === 0) continue;
          if (draftPreview) photo(copy, editorImage(block), block.text, false, w.photo);
          else if (photos.delete(block.slot)) photo(copy, artwork(row, block.slot), block.text, false, w.photo);
        } else if (block.type === 'video') {
          if (draftPreview) videoCard(copy, block);
          else if (videos.has(block.id)) {
            videoCard(copy, videos.get(block.id));
            videos.delete(block.id);
          }
        } else if (block.type === 'list' || block.type === 'numbered') {
          const list = node(copy, block.type === 'list' ? 'ul' : 'ol');
          for (const line of block.text.split('\n')) if (line.trim()) inline(node(list, 'li'), line);
        } else if (block.text?.trim()) {
          inline(node(copy, block.type === 'heading' ? 'h3' : block.type === 'quote' ? 'blockquote' : 'p'), block.text);
        }
      }
      if (!draftPreview) {
        for (const slot of photos.keys()) photo(copy, artwork(row, slot), '', false, w.photo);
        for (const video of videos.values()) videoCard(copy, video);
      }
    }

    function report(parent, row, trigger) {
      trigger.hidden = true;
      const form = node(parent, 'form', 'cn-report');
      const label = node(form, 'label', '', w.reason);
      const input = node(label, 'textarea');
      input.rows = 3;
      input.required = true;
      input.maxLength = 500;
      const buttons = node(form, 'div', 'cn-actions');
      action(buttons, w.send, 'news-send-report', null, { submit: true, primary: true });
      action(buttons, w.cancel, 'news-cancel-report', () => {
        form.remove();
        trigger.hidden = false;
        trigger.focus();
      });
      function sent() {
        form.remove();
        trigger.remove();
        node(parent, 'p', 'cn-notice', w.reported).setAttribute('role', 'status');
      }
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = input.value.trim();
        if (text) request('report', { id: row.id, version: row.version, text }, sent, response => {
          if (response?.error === 'already_done') sent();
        });
      });
      input.focus();
    }

    function story(parent, row, draftPreview) {
      const article = node(parent, 'article', 'cn-article');
      if (row.category_name) node(article, 'span', 'cn-kicker', row.category_name);
      if (row.pinned) node(article, 'span', 'cn-flag', w.pinned);
      node(article, 'h2', '', row.title || (draftPreview ? w.draft : ''));
      if (row.lead) node(article, 'p', 'cn-deck', row.lead);
      stamp(article, row);
      body(article, row, draftPreview);
      if (draftPreview) return;
      const buttons = node(article, 'div', 'cn-actions');
      action(buttons, row.bookmarked ? personal.remove : personal.save, 'news-bookmark', () =>
        request('bookmark', { id: row.id, enabled: !row.bookmarked }, () => api.refresh()));
      for (const folder of model.collections || [])
        action(buttons, (folder.saved ? saved.remove : saved.add) + ' · ' + folder.title, 'news-collection-article', () =>
          request('collection_article', { id: row.id, category: folder.id, enabled: !folder.saved }, () => api.refresh()));
      if (row.own && model.editor) {
        action(buttons, w.edit, 'news-edit', () => jump({ view: 'draft', id: row.id }));
        const pin = action(buttons, row.pinned ? w.unpin : w.pin, 'news-pin', () =>
          request('pin', { id: row.id, enabled: !row.pinned }, () => api.refresh()));
        pin.title = w.pinHelp;
      }
      if (safeId(row.post_id)) action(buttons, w.discuss, 'news-discuss',
        () => navigateSite('twinker.dl', { view: 'post', id: row.post_id }));
      if (row.reported) node(buttons, 'span', 'cn-notice', w.reported);
      else {
        const trigger = action(buttons, w.report, 'news-report', () => report(article, row, trigger));
      }
    }

    function editorial() {
      heading(section, w.editorial);
      const main = node(section, 'div', 'cn-editorial');
      action(main, w.newDraft, 'news-new', () => jump({ view: 'draft', id: 0 }), { primary: true });
      const rules = lang === 'en' ? model.rules_en || model.rules : model.rules;
      if (Array.isArray(rules) && rules.length) {
        const details = node(main, 'details');
        node(details, 'summary', '', w.policy);
        const list = node(details, 'ul');
        for (const rule of rules) node(list, 'li', '', rule);
      }
      const form = node(main, 'form', 'cn-actions');
      const field = node(form, 'label', '', w.categoryName + ' ');
      const input = node(field, 'input');
      input.required = true;
      input.maxLength = 128;
      action(form, w.addCategory, 'news-category', null, { submit: true });
      form.addEventListener('submit', event => {
        event.preventDefault();
        const title = input.value.trim();
        if (title) request('category', { title }, response => {
          model.categories = [...(model.categories || []), { id: response.id, name: response.name }];
          show();
        });
      });
      heading(main, w.myDrafts);
      if (!items.length) node(main, 'p', 'cn-notice', w.empty);
      for (const row of items) {
        const item = node(main, 'div', 'cn-entry');
        const text = node(item, 'div');
        node(text, 'strong', '', row.title || w.draft);
        const meta = node(text, 'div', 'cn-meta', (row.hidden ? w.hidden : row.published_version || row.published ? w.public : w.draft) + ' · ');
        time(meta, row.updated);
        action(item, w.edit, 'news-draft', () => jump({ view: 'draft', id: row.id }));
      }
      more(main, response => {
        items = items.concat(response.rows || []);
        model.next = response.next;
      });
    }

    let storedMedia = new Map();
    const encoder = new TextEncoder();
    const delay = 450;
    const types = ['paragraph', 'heading', 'quote', 'list', 'numbered'];

    function editorImage(block) {
      const slot = storedMedia.get(block.id);
      if (slot !== undefined && (block.slot !== 0 || slot === 0)) return artwork(editor, slot);
      return { target: 'upload', id: block.id };
    }

    function checkSize(fields) {
      const envelope = { request: Number.MAX_SAFE_INTEGER, site: 16, action: 'save', ...fields };
      return encoder.encode(fields.text).length <= 12288 &&
        (api.encode ? api.encode(envelope).length : Math.ceil(encoder.encode(JSON.stringify(envelope)).length * 4 / 3)) <= 24576;
    }

    function change() {
      pending += 1;
      displayNotice(w.unsaved);
      clearTimeout(saveTimer);
      if (!blocked) saveTimer = setTimeout(flush, delay);
    }

    function flush(done) {
      if (disposed || !editor) return;
      clearTimeout(saveTimer);
      if (done) afterSave = done;
      if (blocked || saving) return;
      if (api.busy?.()) {
        saveTimer = setTimeout(flush, delay);
        return;
      }
      if (!pending) {
        const callback = afterSave;
        afterSave = null;
        callback?.();
        return;
      }
      const fields = payloadFor(editor);
      if (!checkSize(fields)) {
        afterSave = null;
        displayNotice(w.tooLarge, true);
        return;
      }
      const revision = pending;
      saving = true;
      request('save', fields, response => {
        if (disposed) return;
        const isNew = !editor.id;
        editor.id = response.id;
        if (isNew && editor.id) api.replaceRoute?.({ view: 'draft', id: editor.id });
        editor.version = response.version;
        storedMedia = new Map(fields.photos.map((id, i) => [id, i + 1]));
        if (fields.cover) storedMedia.set(fields.cover, 0);
        saving = false;
        if (revision === pending) {
          pending = 0;
          displayNotice(w.saved);
          flush();
        } else {
          saveTimer = setTimeout(flush, delay);
        }
      }, response => {
        saving = false;
        afterSave = null;
        blocked = ['conflict', 'stale_version', 'version_conflict'].includes(response?.error);
        displayNotice(error(response?.error) || w.unsaved, true);
      });
      displayNotice(w.saving);
    }

    function open(label) {
      dialog?.close();
      const modal = node(root, 'dialog', 'cn-dialog');
      dialog = modal;
      const header = node(modal, 'header');
      node(header, 'h2', '', label);
      action(header, w.close, 'news-close', () => modal.close());
      modal.setAttribute('aria-label', label);
      modal.addEventListener('close', () => {
        modal.remove();
        if (dialog === modal) dialog = null;
        media?.prune();
      });
      modal.showModal();
      return modal;
    }

    // Use the in-game document's dialog, including in WebViews without native JS prompts.
    function confirmAction(question, label, apply) {
      const modal = open(question);
      const controls = node(modal, 'div', 'cn-actions');
      action(controls, w.cancel, 'news-cancel', () => modal.close()).focus();
      action(controls, label, 'news-confirm', () => {
        modal.close();
        apply();
      }, { primary: true });
    }

    function pickPhoto(accept) {
      request('gallery', {}, response => {
        const modal = open(w.gallery);
        if (!response.rows?.length) {
          node(modal, 'p', 'cn-notice', w.noPhotos);
          return;
        }
        const feedback = node(modal, 'p', 'cn-notice');
        feedback.setAttribute('role', 'status');
        const grid = node(modal, 'div', 'cn-gallery');
        for (const row of response.rows) {
          const label = (row.camera ? w.camera : w.device) + ' · ' + (row.name || row.id);
          const tile = action(grid, '', 'news-choose-photo', () => {
            request('photo', { file: row.id }, result => {
              if (Number.isSafeInteger(result.id) && result.id > 0) {
                modal.close();
                accept(result.id);
              }
            }, response => { feedback.textContent = error(response?.error) || w.photoError; });
          });
          tile.setAttribute('aria-label', label);
          photo(tile, { target: 'gallery', id: row.id, preview: true }, '', false);
          node(tile, 'span', '', label);
        }
      }, undefined, true);
    }

    function pickVideo(accept) {
      const modal = open(w.addVideo);
      const form = node(modal, 'form', 'cn-report');
      const label = node(form, 'label', '', w.videoId);
      const input = node(label, 'input');
      input.required = true;
      input.maxLength = 100;
      action(form, w.addVideo, 'news-confirm-video', null, { submit: true, primary: true });
      const feedback = node(form, 'p', 'cn-notice');
      feedback.setAttribute('role', 'status');
      form.addEventListener('submit', event => {
        event.preventDefault();
        const value = input.value.trim();
        const match = /^(?:(?:https?:\/\/)?deeptube\.dl\/watch\/)?([1-9]\d*)\/?$/i.exec(value);
        const id = match && safeId(match[1]);
        if (!id) {
          feedback.textContent = w.invalidVideo;
          return;
        }
        if (editor.blocks.some(block => block.type === 'video' && block.id === id)) {
          modal.close();
          return;
        }
        request('video', { id }, response => {
          if (!response.available) feedback.textContent = w.videoUnavailable;
          else {
            modal.close();
            accept({ type: 'video', id, available: true, title: response.title });
          }
        }, response => { feedback.textContent = error(response?.error) || w.videoUnavailable; }, true);
      });
      input.focus();
    }

    function field(parent, label, value, onInput, limit, multiline = false) {
      const wrapper = node(parent, 'label', '', label);
      const input = node(wrapper, multiline ? 'textarea' : 'input');
      input.value = value || '';
      input.maxLength = limit;
      if (multiline) {
        input.rows = 3;
        // Match Notes: the signed WebView emits an incorrect Char event after Return.
        input.addEventListener('keydown', event => {
          if (event.key !== 'Enter' || event.isComposing || event.ctrlKey || event.altKey || event.metaKey) return;
          event.preventDefault();
          const start = input.selectionStart, end = input.selectionEnd;
          if (input.value.length - (end - start) >= input.maxLength) return;
          if (!document.execCommand('insertText', false, '\n')) {
            input.setRangeText('\n', start, end, 'end');
            input.dispatchEvent(new Event('input'));
          }
        });
      }
      input.dir = 'auto';
      input.addEventListener('input', () => { onInput(input.value); change(); });
      return input;
    }

    function format(input, mark) {
      const start = input.selectionStart;
      const end = input.selectionEnd;
      input.setRangeText(mark + input.value.slice(start, end) + mark, start, end, 'select');
      input.focus();
      input.setSelectionRange(start + mark.length, end + mark.length);
      input.dispatchEvent(new Event('input'));
    }

    function draftEditor() {
      heading(section, w.edit);
      const form = node(section, 'div', 'cn-form');
      field(form, w.title, editor.title, value => { editor.title = value; }, 128);
      field(form, w.lead, editor.bio, value => { editor.bio = value; }, 600, true);
      const rubric = categoryField(form, w.category, editor.category, w.chooseCategory);
      rubric.addEventListener('change', () => { editor.category = Number(rubric.value); change(); });
      const cover = node(form, 'div', 'cn-block');
      function drawCover() {
        cover.replaceChildren();
        const bar = node(cover, 'div', 'cn-actions');
        action(bar, w.chooseCover, 'news-cover', () => pickPhoto(id => {
          if (editor.blocks.some(block => block.type === 'photo' && block.id === id)) {
            displayNotice(w.duplicatePhoto, true);
            return;
          }
          editor.cover = id;
          change();
          drawCover();
        }));
        if (editor.cover) {
          action(bar, w.remove, 'news-remove-cover', () => {
            editor.cover = 0;
            editor.coverText = '';
            change();
            drawCover();
          });
          photo(cover, editorImage({ id: editor.cover, slot: 0 }), '', true, w.cover);
          field(cover, w.caption, editor.coverText, value => { editor.coverText = value; }, 300);
        }
        media?.prune();
      }
      drawCover();
      const blocks = node(form, 'div');
      function drawBlocks(focusIndex) {
        blocks.replaceChildren();
        editor.blocks.forEach((block, index) => {
          const element = node(blocks, 'div', 'cn-block');
          const toolbar = node(element, 'div', 'cn-toolbar');
          if (block.type === 'photo') {
            node(toolbar, 'strong', '', w.photo);
            photo(element, editorImage(block), '', false, w.photo);
            field(element, w.caption, block.text, value => { block.text = value; }, 300);
          } else if (block.type === 'video') {
            node(toolbar, 'strong', '', block.title || 'DeepTube · ' + block.id);
            if (block.available === false) node(element, 'p', 'cn-notice', w.videoUnavailable);
          } else {
            const type = node(toolbar, 'select');
            type.setAttribute('aria-label', w.addBlock);
            for (const item of types) node(type, 'option', '', w[item]).value = item;
            type.value = block.type;
            type.addEventListener('change', () => {
              block.type = type.value;
              change();
              drawBlocks(index);
            });
            const input = field(element, w[block.type], block.text, value => { block.text = value; }, 12288, block.type !== 'heading');
            if (block.type === 'list' || block.type === 'numbered') input.placeholder = w.listHint;
            action(toolbar, w.strong, 'news-bold', () => format(input, '**'));
            action(toolbar, w.emphasis, 'news-italic', () => format(input, '*'));
            if (focusIndex === index) input.focus();
          }
          function move(offset) {
            editor.blocks.splice(index, 1);
            editor.blocks.splice(index + offset, 0, block);
            change();
            drawBlocks(index + offset);
          }
          function arrow(mark, label, offset, disabled) {
            const up = action(toolbar, mark, 'news-move', () => move(offset), { disabled });
            up.setAttribute('aria-label', label);
            up.title = label;
          }
          arrow('↑', w.up, -1, index === 0);
          arrow('↓', w.down, 1, index === editor.blocks.length - 1);
          action(toolbar, w.remove, 'news-remove-block', () => {
            editor.blocks.splice(index, 1);
            change();
            drawBlocks();
          });
        });
        media?.prune();
      }
      drawBlocks();
      const insert = node(form, 'div', 'cn-actions');
      action(insert, w.addBlock, 'news-add-block', () => {
        editor.blocks.push({ type: 'paragraph', text: '' });
        change();
        drawBlocks(editor.blocks.length - 1);
      });
      function addMedia(type, limit, chooser) {
        if (editor.blocks.filter(block => block.type === type).length >= limit) {
          displayNotice(w.mediaLimit, true);
          return;
        }
        chooser();
      }
      action(insert, w.addPhoto, 'news-add-photo', () => addMedia('photo', 7, () => {
        pickPhoto(id => {
          if (editor.cover === id || editor.blocks.some(block => block.type === 'photo' && block.id === id)) {
            displayNotice(w.duplicatePhoto, true);
            return;
          }
          editor.blocks.push({ type: 'photo', id, text: '' });
          change();
          drawBlocks();
        });
      }));
      action(insert, w.addVideo, 'news-add-video', () => addMedia('video', 3, () => {
        pickVideo(block => {
          editor.blocks.push(block);
          change();
          drawBlocks();
        });
      }));
    }

    function editorPanel() {
      if (!editor) {
        const source = model.article || {};
        editor = draftFrom(source, model.categories);
        editor.publishedVersion = source.published_version || 0;
        storedMedia = new Map((source.photos || []).map(photo => [photo.id, photo.slot]));
        if (source.cover) storedMedia.set(source.cover, 0);
      }
      if (preview) {
        const category_name = model.categories?.find(row => row.id === editor.category)?.name;
        heading(section, w.preview);
        story(section, { ...editor, lead: editor.bio, category_name, published: null }, editor);
      } else draftEditor();
      const bar = node(section, 'div', 'cn-actions cn-tools');
      action(bar, preview ? w.write : w.preview, 'news-preview', () => {
        preview = !preview;
        show();
        section.querySelector('.cn-section-title')?.scrollIntoView({ block: 'start' });
      });
      action(bar, w.save, 'news-save', () => {
        if (!editor.id && !pending) pending = 1;
        flush(() => displayNotice(w.saved));
      });
      action(bar, editor.publishedVersion ? w.publishEdit : w.publish, 'news-publish', () => {
        const fields = payloadFor(editor);
        if (!fields.title || !fields.bio || !fields.category || !fields.text) {
          displayNotice(w.validation, true);
          return;
        }
        flush(() => request('publish', { id: editor.id, version: editor.version }, response =>
          navigate({ view: 'article', id: response.id || editor.id })));
      }, { primary: true, disabled: !!editor.hidden });
      if (editor.publishedVersion) {
        const pin = action(bar, editor.pinned ? w.unpin : w.pin, 'news-pin-draft', () => {
          request('pin', { id: editor.id, enabled: !editor.pinned }, () => {
            editor.pinned = !editor.pinned;
            pin.textContent = editor.pinned ? w.unpin : w.pin;
          });
        }, { disabled: !!editor.hidden });
        pin.title = w.pinHelp;
        action(bar, w.withdraw, 'news-withdraw', () => confirmAction(w.withdrawConfirm, w.withdraw, () => {
          flush(() => request('withdraw', { id: editor.id, version: editor.version }, () => navigate({ view: 'editorial' })));
        }));
      }
      if (!editor.publishedVersion) {
        action(bar, w.discard, 'news-discard', () => confirmAction(w.discardConfirm, w.discard, () => {
          clearTimeout(saveTimer);
          function discard() {
            pending = 0;
            navigate({ view: 'editorial' });
          }
          if (editor.id) request('discard', { id: editor.id, version: editor.version }, discard);
          else discard();
        }));
      }
      notice = node(section, 'p', 'cn-notice', blocked ? w.conflict : saving ? w.saving : pending ? w.unsaved : '');
      notice.setAttribute('role', 'status');
    }

    function error(code) {
      if (code === 'photo_quota') return w.photoQuota;
      if (code === 'invalid_photo') return w.photoError;
      if (['not_found', 'forbidden', 'blocked'].includes(code)) return w.unavailable;
      if (['conflict', 'stale_version', 'version_conflict'].includes(code)) return w.conflict;
      if (['invalid_video', 'video_unavailable'].includes(code)) return w.videoUnavailable;
      if (['invalid_article', 'invalid_title', 'invalid_body', 'invalid_category'].includes(code)) return w.validation;
      if (['too_large', 'limit_exceeded'].includes(code)) return w.tooLarge;
      return '';
    }

    function show() {
      showShell();
      if (route.view === 'article') {
        if (model.article && !model.unavailable) story(section, model.article);
        else heading(section, w.unavailable);
      } else if (route.view === 'editorial' || route.view === 'draft') {
        if (model.editor && (route.view !== 'draft' || !route.id || model.article))
          route.view === 'editorial' ? editorial() : editorPanel();
        else heading(section, model.unavailable ? w.unavailable : w.noAccess);
      } else listings();
    }

    return {
      request: () => shape(route),
      render(content, data, rows) {
        if (!data) return;
        host = content;
        model = data;
        items = rows || data.rows || [];
        show();
      },
      flush: () => flush(),
      saved: () => !pending && !saving,
      leave,
      revoke() {
        clearTimeout(saveTimer);
        dialog?.close();
        editor = null;
        pending = 0;
        afterSave = null;
        host?.replaceChildren();
      },
      error,
      status() {},
      dispose() {
        disposed = true;
        clearTimeout(saveTimer);
        dialog?.close();
      },
    };
  }

  window.lagoonNews = { parse, path, create };
})();
