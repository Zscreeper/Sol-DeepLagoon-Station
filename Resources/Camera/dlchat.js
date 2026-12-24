(() => {
  'use strict';

  const id = value => /^[1-9]\d*$/.test(String(value)) && Number.isSafeInteger(Number(value)) ? Number(value) : 0;
  const token = value => /^[A-Za-z0-9_-]{8,96}$/.test(value || '');
  const moderation = ['public', 'posts', 'profiles', 'reports', 'evidence', 'bans', 'journal'];
  const reactions = ['👍', '❤️', '😂', '😮', '😢', '🔥'];
  const words = {
    ru: {
      inbox: 'Диалоги', search: 'Поиск', settings: 'Аккаунт', profile: 'Профиль', invite: 'Приглашения', back: 'К диалогам',
      newChat: 'Создать', group: 'Группа', channel: 'Канал', direct: 'Личные сообщения', saved: 'Избранное', open: 'Открытый', private: 'Закрытый',
      noChats: 'Диалогов пока нет.', chooseChat: 'Выберите диалог', noMessages: 'Сообщений пока нет.', unavailable: 'Переписка недоступна.',
      query: 'Имя, @логин, сообщение или сообщество', people: 'Люди', messages: 'Сообщения', public: 'Сообщества', noResults: 'Ничего не найдено.', searchMore: 'В просмотренном диапазоне совпадений пока нет.',
      load: 'Загрузка…', more: 'Показать ещё', older: 'Предыдущие сообщения', latest: 'К новым сообщениям', unread: 'Непрочитанные',
      message: 'Сообщение', send: 'Отправить', attach: 'Прикрепить фото', gallery: 'Выбор снимков', device: 'Галерея устройства',
      camera: 'Камера', external: 'Внешний снимок', noPhotos: 'На устройстве и камере нет снимков.', photo: 'Снимок', mediaError: 'Снимок недоступен.',
      selected: 'Выбрано', add: 'Прикрепить', removePhoto: 'Убрать снимок', avatar: 'Аватар', cover: 'Фото сообщества', remove: 'Убрать',
      cancel: 'Отмена', close: 'Закрыть', save: 'Сохранить', title: 'Название', display: 'Имя', bio: 'Описание',
      create: 'Создать', editProfile: 'Редактировать профиль', manage: 'Управление', info: 'Информация', members: 'Участники',
      sendInvite: 'Пригласить по @логину', login: '@логин', inviteSent: 'Приглашение отправлено.', noInvites: 'Приглашений пока нет.',
      accept: 'Принять', decline: 'Отклонить', join: 'Вступить', leave: 'Выйти из сообщества', leaveTitle: 'Выйти из сообщества?',
      createLink: 'Создать ссылку', revokeLink: 'Отозвать ссылку', link: 'Ссылка-приглашение', joinLink: 'Вступить по приглашению',
      owner: 'Владелец', admin: 'Администратор', member: 'Участник', transfer: 'Передать владение', promote: 'Сделать администратором',
      demote: 'Снять права администратора', kick: 'Исключить', ban: 'Заблокировать в сообществе', unban: 'Снять блокировку',
      block: 'Заблокировать', unblock: 'Разблокировать', pinned: 'Закреплено', pin: 'Закрепить', unpin: 'Открепить',
      mute: 'Выключить уведомления', unmute: 'Включить уведомления', favorite: 'Сохранить в Избранное',
      menu: 'Действия', reply: 'Ответить', replying: 'Ответ на сообщение', forward: 'Переслать', forwarded: 'Переслано от',
      edit: 'Редактировать', edited: 'изменено', delete: 'Удалить', self: 'Удалить у себя', everyone: 'Удалить у всех',
      report: 'Пожаловаться', reported: 'Жалоба отправлена.', reason: 'Причина жалобы', sendReport: 'Отправить жалобу',
      react: 'Реакция', comments: 'Комментарии', read: 'Прочитано', delivered: 'Отправлено', unavailableMessage: 'Сообщение недоступно.',
      tooLong: 'Допускается до 4 096 символов.', emptyMessage: 'Добавьте текст или снимок.', nameRequired: 'Введите название.',
      writeBlocked: 'Отправка сообщений недоступна.', readOnly: 'Публикации доступны администраторам.', copy: 'Выделить ссылку',
      publicOn: 'Открытое сообщество', transferRequired: 'Перед выходом передайте владение другому участнику.', chatFull: 'Достигнут лимит сообщества.', invitedBy: 'Приглашение от', rate: 'Слишком много запросов. Повторите позже.', pickerFailed: 'Не удалось открыть галерею. Повторите попытку.', externalFailed: 'Не удалось добавить внешний снимок. Повторите попытку.', retry: 'Повторить', cancelled: 'Выбор снимка отменён.', busy: 'Дождитесь завершения текущего запроса.',
    },
    en: {
      inbox: 'Chats', search: 'Search', settings: 'Account', profile: 'Profile', invite: 'Invitations', back: 'Back to chats',
      newChat: 'New', group: 'Group', channel: 'Channel', direct: 'Direct messages', saved: 'Saved messages', open: 'Public', private: 'Private',
      noChats: 'No chats yet.', chooseChat: 'Choose a chat', noMessages: 'No messages yet.', unavailable: 'This conversation is unavailable.',
      query: 'Name, @handle, message, or community', people: 'People', messages: 'Messages', public: 'Communities', noResults: 'No results found.', searchMore: 'No matches in the range searched so far.',
      load: 'Loading…', more: 'Show more', older: 'Previous messages', latest: 'Go to new messages', unread: 'Unread messages',
      message: 'Message', send: 'Send', attach: 'Attach photos', gallery: 'Choose photos', device: 'Device gallery',
      camera: 'Camera', external: 'External photo', noPhotos: 'No photos on this device or camera.', photo: 'Photo', mediaError: 'Photo unavailable.',
      selected: 'Selected', add: 'Attach', removePhoto: 'Remove photo', avatar: 'Avatar', cover: 'Community photo', remove: 'Remove',
      cancel: 'Cancel', close: 'Close', save: 'Save', title: 'Name', display: 'Display name', bio: 'About',
      create: 'Create', editProfile: 'Edit profile', manage: 'Manage', info: 'Information', members: 'Members',
      sendInvite: 'Invite by @handle', login: '@handle', inviteSent: 'Invitation sent.', noInvites: 'No invitations yet.',
      accept: 'Accept', decline: 'Decline', join: 'Join', leave: 'Leave community', leaveTitle: 'Leave this community?',
      createLink: 'Create link', revokeLink: 'Revoke link', link: 'Invitation link', joinLink: 'Join by invitation',
      owner: 'Owner', admin: 'Admin', member: 'Member', transfer: 'Transfer ownership', promote: 'Make admin',
      demote: 'Remove admin access', kick: 'Remove member', ban: 'Ban from community', unban: 'Lift ban',
      block: 'Block', unblock: 'Unblock', pinned: 'Pinned', pin: 'Pin', unpin: 'Unpin',
      mute: 'Mute notifications', unmute: 'Unmute notifications', favorite: 'Save to Saved messages',
      menu: 'Actions', reply: 'Reply', replying: 'Replying to message', forward: 'Forward', forwarded: 'Forwarded from',
      edit: 'Edit', edited: 'edited', delete: 'Delete', self: 'Delete for me', everyone: 'Delete for everyone',
      report: 'Report', reported: 'Report submitted.', reason: 'Reason for reporting', sendReport: 'Submit report',
      react: 'React', comments: 'Comments', read: 'Read', delivered: 'Sent', unavailableMessage: 'Message unavailable.',
      tooLong: 'Messages may contain up to 4,096 characters.', emptyMessage: 'Add text or a photo.', nameRequired: 'Enter a name.',
      writeBlocked: 'Sending messages is unavailable.', readOnly: 'Only admins can post.', copy: 'Select link',
      publicOn: 'Public community', transferRequired: 'Transfer ownership to another member before leaving.', chatFull: 'The community limit has been reached.', invitedBy: 'Invited by', rate: 'Too many requests. Try again later.', pickerFailed: 'The gallery could not be opened. Try again.', externalFailed: 'The external photo could not be added. Try again.', retry: 'Retry', cancelled: 'Photo selection was cancelled.', busy: 'Wait for the current request to finish.',
    },
  };

  function parse(pathname, query) {
    const [page, first, second, third, extra] = pathname.replace(/^\/|\/$/g, '').split('/');
    const params = new URLSearchParams(query);
    if (extra) return null;
    if (!page && !query && !first) return { view: 'home' };
    if (page === 'search' && !first && [...params.keys()].every(key => ['q', 'kind'].includes(key) && params.getAll(key).length === 1)) {
      const kind = params.get('kind') || 'people';
      return ['people', 'messages', 'public'].includes(kind) ? { view: 'search', query: (params.get('q') || '').trim().slice(0, 120), kind } : null;
    }
    if (page === 'chat' && id(first)) {
      if (!query && second === 'settings' && !third) return { view: 'manage', id: id(first) };
      if (second === 'comments' && id(third) && (!query || params.size === 1 && id(params.get('message'))))
        return { view: 'comments', id: id(first), post: id(third), focus: id(params.get('message')) };
      if (!second && (!query || params.size === 1 && id(params.get('message'))))
        return { view: 'chat', id: id(first), focus: id(params.get('message')) };
    }
    if (query) return null;
    if (['settings', 'invites'].includes(page) && !first) return { view: page };
    if (page === 'profile' && !second && (!first || id(first))) return { view: 'profile', id: id(first) };
    if (page === 'invite' && !second && token(first)) return { view: 'invite', token: first };
    if (page === 'moderate' && (!first || moderation.includes(first)) && !third && (!second || id(second)))
      return { view: 'moderate', category: first || 'reports', id: id(second) };
    return null;
  }

  function path(route) {
    switch (route?.view) {
      case 'chat': return '/chat/' + route.id + (route.focus ? '?message=' + route.focus : '');
      case 'comments': return '/chat/' + route.id + '/comments/' + route.post + (route.focus ? '?message=' + route.focus : '');
      case 'manage': return '/chat/' + route.id + '/settings';
      case 'profile': return '/profile' + (route.id ? '/' + route.id : '');
      case 'search': {
        const params = new URLSearchParams();
        if (route.query) params.set('q', route.query);
        if (route.kind && route.kind !== 'people') params.set('kind', route.kind);
        return '/search' + (params.size ? '?' + params : '');
      }
      case 'invite': return '/invite/' + route.token;
      case 'moderate': return '/moderate/' + (route.category || 'reports') + (route.id ? '/' + route.id : '');
      case 'settings': case 'invites': return '/' + route.view;
      default: return '';
    }
  }

  function create(destination, lang, api) {
    const route = destination || { view: 'home' };
    const w = words[lang] || words.en;
    const extras = lang === 'ru'
      ? { folders: 'Папки', all: 'Все чаты', newFolder: 'Новая папка', inFolder: 'Добавить в папку', outFolder: 'Убрать из папки', notifications: 'Уведомления', modes: ['Все', 'Только значок', 'Без уведомлений'], style: 'Оформление', color: 'Цвет', tone: 'Фон', status: 'Статус', animation: 'Анимация', banner: 'Баннер', packs: 'Стикеры', newPack: 'Новый набор', addSticker: 'Добавить стикер', scheduled: 'Отложенные', schedule: 'Запланировать', failed: 'Сообщение не отправлено', business: 'DLChat Business', auto: 'Автоответ', greeting: 'Приветствие', hours: 'Часы работы', card: 'Визитка', prices: 'Прайс', template: 'Шаблоны', label: 'Название', queue: 'Очередь', newRequest: 'Оставить обращение', subject: 'Тема обращения', take: 'В работу', reopen: 'Открыть', resolve: 'Закрыть', staff: 'Сотрудники', invite: 'Пригласить', default: 'Стандарт' }
      : { folders: 'Folders', all: 'All chats', newFolder: 'New folder', inFolder: 'Add to folder', outFolder: 'Remove from folder', notifications: 'Notifications', modes: ['All', 'Badge only', 'Silent'], style: 'Appearance', color: 'Color', tone: 'Background', status: 'Status', animation: 'Animation', banner: 'Banner', packs: 'Stickers', newPack: 'New pack', addSticker: 'Add sticker', scheduled: 'Scheduled messages', schedule: 'Schedule', failed: 'Message could not be sent', business: 'DLChat Business', auto: 'Auto-reply', greeting: 'Greeting', hours: 'Business hours', card: 'Contact card', prices: 'Prices', template: 'Templates', label: 'Name', queue: 'Queue', newRequest: 'Open a request', subject: 'Request subject', take: 'Take request', reopen: 'Reopen', resolve: 'Close', staff: 'Staff', invite: 'Invite', default: 'Default' };
    const { root, node, button, request, navigate, navigateSite, time, media } = api;
    const orgWords = lang === 'ru'
      ? { title: 'Организация', attach: 'Связать сообщество', detach: 'Отвязать', stickers: 'Стикеры сообщества', effects: 'Эффекты' }
      : { title: 'Organization', attach: 'Link community', detach: 'Unlink', stickers: 'Community stickers', effects: 'Effects' };
    const businessWords = lang === 'ru'
      ? { shift: 'Рабочее время (UTC)', days: ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'], opens: 'Открытие', closes: 'Закрытие', open: 'Открыто', closed: 'Закрыто', tag: 'Метка', catalog: 'Каталог услуг' }
      : { shift: 'Opening hours (UTC)', days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'], opens: 'Opens', closes: 'Closes', open: 'Open now', closed: 'Closed now', tag: 'Tag', catalog: 'Service catalog' };
    const bannerThemeLabel = lang === 'ru' ? 'Тема баннера' : 'Banner theme';
    let host, layout, side, main, inboxNode, inboxMore, chatHeader, stream, composer, scroll, toast, dialog, premiumTools;
    let session, pane, inbox = [], inboxCursor = 0, order = new Map(), listCursor = 0;
    let draft = blankDraft(), editDraft = null;
    let active = true;
    let ready = false;
    let restoredScroll = null;
    let queueTimer, readTimer;
    let focusHandled = false;
    let inboxDirty = false;
    let inboxPending = false;
    let inboxGeneration = 0;
    let loadedPrevious = 0;
    let deltaNeeded = false;
    let hardUpdate = false;
    let metadataDirty = false;
    let leftNotice;
    let readThrough = 0;
    let transientGeneration = 0;
    let activeMenu = null;
    let attempt = null;
    let activeFolder = 0;
    const reported = new Set();

    function blankDraft() {
      return { text: '', photos: [], reply: null };
    }

    function action(parent, label, name, onClick, options = {}) {
      const item = options.local ? node(parent, 'button', '', label) : button(parent, label, 'dc-' + name, onClick, options);
      if (options.local) {
        item.type = 'button';
        item.dataset.dcAction = 'dc-' + name;
        item.addEventListener('click', onClick);
      }
      item.className = 'dc-button' + (options.primary ? ' dc-primary' : '');
      return item;
    }

    function say(text, error = false) {
      if (!toast?.isConnected) return;
      toast.textContent = text || '';
      toast.hidden = !text;
      toast.dataset.error = String(error);
    }

    function call(name, fields, success, failure, reading = true) {
      if (!active || api.busy?.()) return false;
      const generation = transientGeneration;
      request(name, fields, response => {
        if (!active || generation !== transientGeneration) return;
        success?.(response);
        if (inboxDirty || deltaNeeded || hardUpdate || metadataDirty) schedule();
      }, response => {
        if (!active || generation !== transientGeneration) return;
        failure?.(response);
        if (inboxDirty || deltaNeeded || hardUpdate || metadataDirty) schedule();
      }, reading);
      return true;
    }

    function write(name, fields, done) {
      return call(name, fields, done, undefined, false);
    }

    function open(label, nested = false) {
      const previous = nested ? dialog : null;
      if (!nested) root.querySelectorAll('.dc-dialog[open]').forEach(item => item.close());
      const modal = node(root, 'dialog', 'dc-dialog');
      dialog = modal;
      const header = node(modal, 'header', 'dc-dialog-head');
      node(header, 'h2', '', label);
      action(header, w.close, 'close', () => modal.close(), { local: true });
      modal.setAttribute('aria-label', label);
      modal.addEventListener('close', () => {
        modal.remove();
        if (dialog === modal) dialog = previous?.open ? previous : null;
        media?.prune();
      });
      modal.showModal();
      return modal;
    }

    function confirmAction(label, actionLabel, done) {
      const modal = open(label);
      const group = node(modal, 'div', 'dc-actions');
      action(group, actionLabel, 'confirm', () => { modal.close(); done(); }, { primary: true });
      action(group, w.cancel, 'cancel', () => modal.close());
    }

    function nameOf(row) {
      if (!row) return '';
      return row.kind === 'saved' ? w.saved : row.display || row.title || row.name || (row.login ? '@' + row.login : '') || w[row.kind] || '';
    }

    function nav(parent, label, name, next, options) {
      const link = action(parent, label, name, () => navigate(next), { ...options, local: true });
      if (next.view === route.view && (next.id || 0) === (route.id || 0)) link.setAttribute('aria-current', 'page');
      return link;
    }

    function photo(parent, fields, alt, classes = '', onFailure, eager = false) {
      const img = node(parent, 'img', classes);
      img.alt = alt;
      media?.add(img, { site: 15, ...fields }, (url, credits) => {
        if (url) window.lagoonPresentArtwork(img, url, credits);
        else {
          img.remove();
          onFailure?.();
        }
      }, eager);
      return img;
    }

    function avatar(parent, row, kind = 'avatar') {
      const icon = node(parent, 'span', 'dc-avatar');
      const label = nameOf(row);
      icon.setAttribute('aria-hidden', 'true');
      node(icon, 'span', '', Array.from(label.replace(/^@/, '')).slice(0, 2).join('').toUpperCase() || '•');
      if (row?.avatar || row?.photo) {
        const direct = row.kind === 'direct' && id(row.peer_id);
        icon.classList.toggle('dc-avatar-animated', !!(row.avatar_animated || row.style?.animate));
        photo(icon, { target: direct ? 'avatar' : kind, id: direct ? row.peer_id : row.id, slot: 0, preview: true }, '', 'dc-avatar-image');
      }
      return icon;
    }

    function messagePreview(row) {
      const text = row?.text || row?.preview || row?.last_text;
      return text || (row?.photos || row?.photo_count ? w.photo : '');
    }

    function showChat(row, focus = 0) {
      const chatId = row.chat_id || row.chat || row.id;
      if (id(chatId)) navigate({ view: 'chat', id: chatId, focus });
    }

    function field(parent, label, value = '', options = {}) {
      const wrapper = node(parent, 'label', 'dc-field', label);
      const input = node(wrapper, options.multiline ? 'textarea' : 'input');
      input.value = value || '';
      input.maxLength = options.limit || 512;
      if (options.multiline) input.rows = options.rows || 3;
      input.dir = 'auto';
      return input;
    }

    function listRow(parent, row) {
      const entry = action(parent, '', 'open-chat', () => showChat(row));
      entry.className = 'dc-conversation';
      entry.setAttribute('aria-current', route.id === row.id ? 'page' : 'false');
      avatar(entry, row, 'chat');
      const copy = node(entry, 'span', 'dc-conversation-copy');
      const heading = node(copy, 'span', 'dc-conversation-heading');
      const title = node(heading, 'strong', '', nameOf(row));
      if (row.name_color) title.dataset.nameColor = row.name_color;
      if (row.pinned || row.pinned_chat) node(heading, 'span', 'dc-symbol', '•').title = w.pinned;
      const preview = (row.joined !== false ? row.last_text : '') || (row.login ? '@' + row.login : w[row.kind] || '');
      if (preview) node(copy, 'small', 'dc-preview', preview);
      if (row.unread > 0) node(entry, 'span', 'dc-count', row.unread > 99 ? '99+' : String(row.unread));
    }

    function drawInbox() {
      if (!inboxNode?.isConnected) return;
      inboxNode.replaceChildren();
      for (const row of inbox) listRow(inboxNode, row);
      if (!inbox.length) node(inboxNode, 'p', 'dc-empty', inboxPending ? w.load : w.noChats);
      inboxMore.hidden = !inboxCursor;
      media?.prune();
    }

    function drawPremiumTools() {
      if (!premiumTools?.isConnected) return;
      premiumTools.replaceChildren();
      if (!session?.capabilities) return;
      action(premiumTools, extras.folders, 'folders', () => foldersDialog());
      if (session.capabilities.business || session.business_teams)
        action(premiumTools, extras.business, 'business', () => businessDialog(0));
      if (session.capabilities.stickers > 0) action(premiumTools, extras.packs, 'stickers', () => stickerDialog());
      if (session.capabilities.schedule > 0) action(premiumTools, extras.scheduled, 'scheduled', () => scheduledDialog());
    }

    function pageShell(data) {
      host.replaceChildren();
      media?.prune();
      layout = node(host, 'div', 'dc-layout');
      layout.dataset.view = route.view;
      if (!data.login) {
        layout.dataset.view = 'guest';
        const guest = node(layout, 'main', 'dc-guest');
        node(guest, 'h1', 'dc-wordmark', 'DLChat');
        api.account(guest);
        return;
      }
      side = node(layout, 'aside', 'dc-sidebar');
      const header = node(side, 'header', 'dc-mast');
      nav(header, 'DLChat', 'home', { view: 'home' }).className = 'dc-wordmark';
      action(header, w.newChat, 'new', createCommunity, { primary: true });
      const tools = node(side, 'nav', 'dc-nav');
      tools.setAttribute('aria-label', w.inbox);
      nav(tools, w.invite + (data.invites_unread ? ' ' + data.invites_unread : ''), 'invites', { view: 'invites' });
      nav(tools, w.profile, 'profile', { view: 'profile', id: 0 });
      nav(tools, w.settings, 'settings', { view: 'settings' });
      premiumTools = node(tools, 'span', 'dc-premium-tools');
      drawPremiumTools();
      const search = node(side, 'form', 'dc-search');
      const input = node(search, 'input');
      input.type = 'search';
      input.placeholder = lang === 'ru' ? 'Имя, @логин, текст' : 'Name, @handle, text';
      input.setAttribute('aria-label', w.query);
      input.maxLength = 120;
      input.value = route.query || '';
      action(search, w.search, 'search', null, { submit: true });
      search.addEventListener('submit', event => {
        event.preventDefault();
        if (input.value.trim()) navigate({ view: 'search', kind: route.kind || 'people', query: input.value.trim() });
      });
      const inboxStatus = node(side, 'div', 'dc-inbox-status');
      if (data.saved_id && !inbox.some(row => row.id === data.saved_id))
        nav(inboxStatus, w.saved, 'saved', { view: 'chat', id: data.saved_id });
      else if (!inbox.some(row => row.kind === 'saved'))
        action(inboxStatus, w.saved, 'saved', () => write('favorite', { id: 0 }, showChat));
      inboxNode = node(side, 'div', 'dc-inbox');
      inboxMore = action(side, w.more, 'more-chats', () => {
        const generation = inboxGeneration;
        call('inbox', { id: activeFolder, before: inboxCursor }, response => {
          if (generation !== inboxGeneration) return;
          inbox = mergeChats(inbox, response.rows || response.chats || []);
          inboxCursor = response.next || 0;
          drawInbox();
        });
      });
      main = node(layout, 'main', 'dc-main');
      drawInbox();
    }

    function mergeChats(first, second) {
      return [...new Map([...first, ...second].map(item => [item.id, item])).values()];
    }

    function paneHeader(title, subtitle = '', row) {
      const header = node(main, 'header', 'dc-header');
      nav(header, '‹', 'back', { view: 'home' }).setAttribute('aria-label', w.back);
      if (row) avatar(header, row, 'chat');
      const heading = node(header, 'div', 'dc-heading');
      const headingTitle = node(heading, 'h2', '', title);
      if (row?.name_color) headingTitle.dataset.nameColor = row.name_color;
      if (subtitle) node(heading, 'p', 'dc-meta', subtitle);
      return header;
    }

    function paneReset() {
      main.replaceChildren();
      stream = null;
      composer = null;
      scroll = null;
      chatHeader = null;
      main.dataset.color = '';
      main.dataset.background = '';
      main.classList.remove('dc-org-effects');
      activeMenu = null;
      toast = node(main, 'p', 'dc-feedback');
      toast.setAttribute('role', 'status');
      toast.hidden = true;
      media?.prune();
    }

    function gallery(selected, limit, done) {
      let picked = [...selected];
      const modal = open(w.gallery, true);
      const info = node(modal, 'p', 'dc-meta');
      info.setAttribute('role', 'status');
      const feedback = node(modal, 'p', 'dc-picker-error');
      feedback.setAttribute('role', 'status');
      const grid = node(modal, 'div', 'dc-gallery');
      const controls = node(modal, 'div', 'dc-actions');
      const choices = new Map();
      let importing = false;

      function update() {
        info.textContent = w.selected + ' ' + picked.length + ' / ' + limit;
        for (const [file, choice] of choices) choice.setAttribute('aria-pressed', String(picked.includes(file)));
      }

      function addTile(row) {
        const label = row.external ? w.external : (row.camera ? w.camera : w.device) + ' · ' + (row.name || row.id);
        const tile = action(grid, '', 'select-photo', () => {
          if (picked.includes(row.id)) picked = picked.filter(file => file !== row.id);
          else if (limit === 1) picked = [row.id];
          else if (picked.length < limit) picked.push(row.id);
          update();
        }, { local: true });
        tile.className = 'dc-tile';
        tile.setAttribute('aria-label', label);
        photo(tile, { target: 'gallery', id: row.id, preview: true }, '', 'dc-photo',
          () => node(tile, 'span', 'dc-meta', w.mediaError));
        node(tile, 'span', '', label);
        choices.set(row.id, tile);
      }

      function load() {
        controls.replaceChildren();
        feedback.textContent = '';
        info.textContent = w.load;
        function failed(response) {
          if (!modal.open) return;
          info.textContent = '';
          feedback.textContent = response?.error === 'busy' ? w.busy : error(response?.error) || w.pickerFailed;
          action(controls, w.retry, 'retry-gallery', load, { local: true });
        }
        const accepted = call('gallery', {}, response => {
          if (!modal.open) return;
          for (const row of response.rows || []) addTile(row);
          if (!response.rows?.length && !response.external) node(grid, 'p', 'dc-meta', w.noPhotos);
          const apply = action(controls, w.add, 'use-photos', () => {
            modal.close();
            done(picked);
          }, { primary: true, local: true });
          if (response.external) {
            const external = action(controls, w.external, 'external', () => {
              if (importing) return;
              feedback.textContent = '';
              function finish() {
                importing = false;
                external.disabled = false;
                apply.disabled = false;
              }
              function fail(result) {
                if (!modal.open) return;
                finish();
                const reason = result?.error;
                feedback.textContent = reason === 'cancelled' ? w.cancelled :
                  reason === 'busy' ? w.busy : error(reason) || w.externalFailed;
              }
              if (!call('external', {}, result => {
                if (!modal.open) return;
                if (!id(result.id)) {
                  fail();
                  return;
                }
                finish();
                if (!choices.has(result.id)) addTile({ id: result.id, external: true });
                if (limit === 1) picked = [result.id];
                else if (picked.length < limit && !picked.includes(result.id)) picked.push(result.id);
                update();
              }, fail, false)) {
                fail({ error: 'busy' });
                return;
              }
              importing = true;
              external.disabled = true;
              apply.disabled = true;
            }, { local: true });
            controls.prepend(external);
          }
          update();
        }, failed);
        if (!accepted) failed({ error: 'busy' });
      }

      load();
    }
    function attachmentGrid(parent, row) {
      const count = Array.isArray(row.photos) ? row.photos.length : Number(row.photos) || 0;
      if (!count) return;
      const grid = node(parent, 'div', 'dc-attachments');
      for (let slot = 0; slot < count; slot++) {
        const fields = { target: 'message', id: row.id, slot };
        const item = action(grid, '', 'open-photo', () => {
          const modal = open(w.photo);
          photo(modal, fields, w.photo, 'dc-full-photo', () => node(modal, 'p', 'dc-meta', w.mediaError), true);
        });
        item.setAttribute('aria-label', w.photo + ' ' + (slot + 1));
        photo(item, { ...fields, preview: true }, w.photo, 'dc-photo',
          () => node(item, 'span', 'dc-meta', w.mediaError));
      }
    }

    function richText(parent, text) {
      const body = node(parent, 'p', 'dc-message-text');
      body.dir = 'auto';
      let offset = 0;
      const pattern = /(?<![\w.])(?:(?:https?:\/\/)?deeptube\.dl\/watch\/([1-9]\d*)|(?:https?:\/\/)?dlchat\.dl\/invite\/([A-Za-z0-9_-]{8,96}))\b/gi;
      for (const match of String(text).matchAll(pattern)) {
        const video = id(match[1]);
        if (!video && !match[2]) continue;
        body.append(document.createTextNode(text.slice(offset, match.index)));
        action(body, match[0], 'internal-link', () => {
          if (video) navigateSite('deeptube.dl', { view: 'watch', id: video });
          else navigate({ view: 'invite', token: match[2] });
        }).className = 'dc-inline';
        offset = match.index + match[0].length;
      }
      body.append(document.createTextNode(text.slice(offset)));
    }

    function jumpMessage(message) {
      if (!id(message)) return;
      const item = stream?.querySelector('[data-dc-message="' + message + '"]');
      if (item) {
        api.replaceRoute?.({ view: 'chat', id: route.id, focus: message });
        highlight(item);
      } else {
        navigate({ view: 'chat', id: route.id, focus: message });
      }
    }

    function highlight(item) {
      stream?.querySelector('.dc-focused')?.classList.remove('dc-focused');
      item.classList.add('dc-focused');
      item.tabIndex = -1;
      item.focus({ preventScroll: true });
      item.scrollIntoView({ block: 'center' });
    }

    function reactionName(code) {
      return ({ like: '👍', heart: '❤️', laugh: '😂', wow: '😮', sad: '😢', fire: '🔥' })[code] || code;
    }

    function react(row, code) {
      write('react', { id: row.id, reaction: code }, () => reloadChat(true));
    }

    function message(parent, row) {
      const article = node(parent, 'article', 'dc-message' + (row.own ? ' dc-own' : ''));
      article.dataset.dcMessage = row.id;
      const channelPost = pane.chat?.kind === 'channel' && route.view !== 'comments';
      if (!row.own) avatar(article, channelPost ? pane.chat : {
        id: row.account_id, display: row.name, avatar: row.avatar, avatar_animated: row.avatar_animated,
      }, channelPost ? 'chat' : 'avatar');
      const bubble = node(article, 'div', 'dc-bubble');
      const header = node(bubble, 'div', 'dc-message-head');
      if ((pane.chat?.kind !== 'direct' || !row.own) && (row.name || channelPost)) {
        const writer = action(header, channelPost ? nameOf(pane.chat) : row.name, 'message-author', () => {
          if (!channelPost && id(row.account_id)) navigate({ view: 'profile', id: row.account_id });
        }, { disabled: channelPost || !id(row.account_id) });
        writer.className = 'dc-inline dc-author';
        if (!channelPost && row.name_color) writer.dataset.nameColor = row.name_color;
      }
      const menu = action(header, '⋯', 'message-menu', () => messageMenu(header, row));
      menu.setAttribute('aria-label', w.menu + ' ' + row.id);
      article.addEventListener('contextmenu', event => {
        event.preventDefault();
        messageMenu(header, row);
      });
      if (row.reply_id) {
        // Quote only a message already visible in this conversation.
        const original = order.get(row.reply_id);
        const excerpt = original && Array.from(messagePreview(original) || '').slice(0, 100).join('');
        const label = excerpt ? (original.name ? original.name + ' · ' : '') + excerpt : w.replying + ' №' + row.reply_id;
        action(bubble, label, 'jump-reply', () => jumpMessage(row.reply_id)).className = 'dc-reference';
      }
      if (row.forward_name) node(bubble, 'p', 'dc-reference', w.forwarded + ' ' + row.forward_name);
      if (row.text) richText(bubble, row.text);
      attachmentGrid(bubble, row);
      const reactions = Array.isArray(row.reactions) ? row.reactions : [];
      if (reactions.length) {
        const strip = node(bubble, 'div', 'dc-actions dc-reactions');
        for (const reaction of reactions) {
          const code = reaction.reaction || reaction.kind;
          const control = action(strip, reactionName(code) + ' ' + reaction.count, 'existing-reaction',
            () => react(row, reaction.own || reaction.selected || reaction.mine ? '' : code));
          control.setAttribute('aria-pressed', String(!!(reaction.own || reaction.selected || reaction.mine)));
        }
      }
      const foot = node(bubble, 'div', 'dc-message-foot');
      if (channelPost && pane.chat?.joined !== false) nav(foot, w.comments + (row.comments ? ' ' + row.comments : ''), 'comments',
        { view: 'comments', id: route.id, post: row.id });
      if (row.edited) node(foot, 'span', 'dc-meta', w.edited);
      time(foot, row.created);
      if (row.own && pane.chat?.kind === 'direct') {
        const seen = row.read || pane.chat.peer_read >= row.id;
        const stamp = node(foot, 'span', 'dc-read', seen ? '✓✓' : '✓');
        stamp.title = seen ? w.read : w.delivered;
        stamp.setAttribute('aria-label', stamp.title);
      }
      return article;
    }

    function report(target, itemId) {
      if (!itemId || reported.has(target + ':' + itemId)) {
        say(w.reported);
        return;
      }
      const modal = open(w.report);
      const form = node(modal, 'form', 'dc-form');
      const reason = field(form, w.reason, '', { multiline: true, limit: 500 });
      reason.required = true;
      action(form, w.sendReport, 'send-report', null, { submit: true, primary: true });
      form.addEventListener('submit', event => {
        event.preventDefault();
        if (!reason.value.trim()) return;
        function done() {
          reported.add(target + ':' + itemId);
          modal.close();
          say(w.reported);
        }
        call('report', { target, id: itemId, text: reason.value.trim() }, done, response => {
          if (response?.error === 'already_done') done();
        }, false);
      });
      reason.focus();
    }

    function menuAt(parent) {
      const previous = activeMenu;
      previous?.remove();
      if (previous?.parentControl === parent) {
        activeMenu = null;
        return null;
      }
      const menu = node(parent, 'div', 'dc-menu');
      menu.parentControl = parent;
      activeMenu = menu;
      return menu;
    }

    function menuItem(menu, label, name, handler) {
      return action(menu, label, name, () => {
        menu.remove();
        if (activeMenu === menu) activeMenu = null;
        handler();
      });
    }

    function messageMenu(parent, row) {
      const menu = menuAt(parent);
      if (!menu) return;
      if (canSend() && route.view !== 'comments') menuItem(menu, w.reply, 'reply', () => {
        editDraft = null;
        draft.reply = row;
        drawComposer();
        composer?.querySelector('textarea').focus();
      });
      menuItem(menu, w.react, 'react', () => {
        const modal = open(w.react);
        const tools = node(modal, 'div', 'dc-actions');
        const standard = session.capabilities?.reaction || pane?.organization?.rank >= 2 ? [...reactions, '✨', '🎉', '🤝'] : reactions;
        for (const emoji of new Set([...standard,...(pane?.organization?.emoji || [])]))
          action(tools, emoji, 'set-reaction', () => { modal.close(); react(row, emoji); });
      });
      menuItem(menu, w.forward, 'forward', () => forward(row));
      menuItem(menu, w.favorite, 'save-message', () => write('favorite', { id: 0 }, response => {
        const saved = response.chat_id || response.id || response.chat?.id;
        if (saved) write('forward', { id: saved, reply_id: row.id, nonce: nonce() }, () => {
          inboxDirty = true;
          schedule();
          say(w.saved);
        });
      }));
      if (canSend() && row.own) menuItem(menu, w.edit, 'edit-message', () => {
        editDraft = { id: row.id, text: row.text || '', hasPhotos: (Array.isArray(row.photos) ? row.photos.length : row.photos) > 0 };
        drawComposer();
        composer?.querySelector('textarea').focus();
      });
      if (route.view !== 'comments' && pane.chat.admin && ['group', 'channel'].includes(pane.chat.kind)) {
        const pinned = pinId(pane.chat) === row.id;
        menuItem(menu, pinned ? w.unpin : w.pin, 'pin-message', () =>
          write('pin_message', { id: row.id, enabled: !pinned }, () => reloadChat(true)));
      }
      menuItem(menu, w.delete, 'delete', () => {
        const modal = open(w.delete);
        const tools = node(modal, 'div', 'dc-actions');
        function remove(all) {
          return () => write('delete', { id: row.id, enabled: all }, () => {
            modal.close();
            hardClear();
            reloadChat(true);
            inboxDirty = true;
            schedule();
          });
        }
        action(tools, w.self, 'delete-self', remove(false));
        if (row.own || pane.chat.admin) action(tools, w.everyone, 'delete-all', remove(true));
      });
      if (!row.own) menuItem(menu, w.report, 'report-message', () => report('message', row.id));
      if (scroll && parent.closest('.dc-scroll')) {
        const bounds = scroll.getBoundingClientRect();
        const point = parent.getBoundingClientRect();
        if (bounds.bottom - point.bottom < Math.min(180, point.top - bounds.top))
          menu.classList.add('dc-menu-above');
      }
      menu.querySelector('button')?.focus();
    }

    function forward(row) {
      const modal = open(w.forward);
      const list = node(modal, 'div', 'dc-picker');
      function choose(chatId) {
        write('forward', { id: chatId, reply_id: row.id, nonce: nonce() }, () => {
          modal.close();
          inboxDirty = true;
          if (chatId === route.id) deltaNeeded = true;
          schedule();
          say(w.forward);
        });
      }
      for (const chat of inbox.filter(chat => !chat.blocked && (chat.kind !== 'channel' || chat.admin)))
        action(list, nameOf(chat), 'forward-destination', () => choose(chat.id));
      if (!list.childNodes.length) node(list, 'p', 'dc-empty', w.noChats);
    }

    function nonce() {
      const bytes = new Uint8Array(12);
      crypto.getRandomValues(bytes);
      return Array.from(bytes, value => value.toString(16).padStart(2, '0')).join('');
    }

    function canSend() {
      const chat = pane?.chat;
      return !!chat && chat.joined !== false && !chat.blocked &&
        (chat.kind !== 'channel' || route.view === 'comments' || chat.admin);
    }

    function drawComposer() {
      if (!composer?.isConnected) return;
      composer.replaceChildren();
      if (!canSend()) {
        if (pane.chat.blocked) node(composer, 'p', 'dc-meta', w.writeBlocked);
        else if (pane.chat.joined !== false) node(composer, 'p', 'dc-meta', w.readOnly);
        return;
      }
      const form = node(composer, 'form', 'dc-compose-form');
      const activeDraft = editDraft || draft;
      if (draft.reply && !editDraft || editDraft) {
        const bar = node(form, 'div', 'dc-quote-bar');
        node(bar, 'span', 'dc-meta', editDraft ? w.edit : w.replying + ' · ' + (draft.reply.name || '№' + draft.reply.id));
        action(bar, w.cancel, 'cancel-composer', () => {
          if (editDraft) editDraft = null;
          else draft.reply = null;
          drawComposer();
        });
      }
      const attachments = node(form, 'div', 'dc-selection');
      const row = node(form, 'div', 'dc-compose-row');
      if (!editDraft) action(row, '+', 'gallery', () => gallery(draft.photos, 4, files => {
        draft.photos = files;
        drawComposer();
      })).setAttribute('aria-label', w.attach);
      const input = node(row, 'textarea');
      input.placeholder = w.message;
      input.setAttribute('aria-label', w.message);
      input.value = activeDraft.text;
      input.dir = 'auto';
      input.rows = 2;
      input.maxLength = 8192;
      input.addEventListener('input', () => {
        activeDraft.text = input.value;
        input.setCustomValidity('');
      });
      action(row, editDraft ? w.save : w.send, 'send', null, { submit: true, primary: true });
      if (!editDraft && session.capabilities?.schedule > 0) action(attachments, extras.schedule, 'schedule', () => {
        const modal = open(extras.schedule);
        const picker = node(modal, 'input');
        picker.type = 'datetime-local';
        picker.setAttribute('aria-label', extras.schedule);
        action(modal, w.save, 'schedule-send', () => {
          const after = Math.floor(new Date(picker.value).getTime() / 1000);
          if (!Number.isSafeInteger(after) || after <= Date.now() / 1000) { picker.focus(); return; }
          const fields = { id: route.id, text: draft.text.trim(), photos: draft.photos, after,
            reply_id: route.view === 'comments' ? route.post : draft.reply?.id || 0 };
          if (route.view === 'comments') fields.kind = 'comment';
          write('schedule_save', fields, () => { modal.close(); draft = blankDraft(); drawComposer(); });
        }, { primary: true });
      });
      if (!editDraft && session.capabilities?.stickers > 0) action(attachments, extras.packs, 'choose-sticker', () => stickerDialog(route.id));
      if (!editDraft && pane.organization?.rank >= 2)
        action(attachments, orgWords.stickers, 'community-stickers', () => clubStickerDialog());
      if (!editDraft && (session.capabilities?.business || session.business_teams))
        action(attachments, extras.template, 'templates', () => templatePicker());
      for (const file of editDraft ? [] : draft.photos) {
        const tile = action(attachments, '', 'remove-photo', () => {
          draft.photos = draft.photos.filter(other => other !== file);
          drawComposer();
        });
        tile.setAttribute('aria-label', w.removePhoto + ' ' + file);
        photo(tile, { target: 'gallery', id: file, preview: true }, '', 'dc-photo');
      }
      form.addEventListener('submit', event => {
        event.preventDefault();
        const text = activeDraft.text.trim();
        const length = api.textLength?.(text) ?? Array.from(text).length;
        if (length > 4096 || !text && (editDraft ? !editDraft.hasPhotos : !draft.photos.length)) {
          input.setCustomValidity(length > 4096 ? w.tooLong : w.emptyMessage);
          input.reportValidity();
          return;
        }
        if (editDraft) {
          write('edit', { id: editDraft.id, text }, () => {
            editDraft = null;
            drawComposer();
            reloadChat(true);
          });
          return;
        }
        const fields = { id: route.id, text, photos: draft.photos, reply_id: route.view === 'comments' ? route.post : draft.reply?.id || 0 };
        if (route.view === 'comments') fields.kind = 'comment';
        const signature = JSON.stringify(fields);
        if (!attempt || attempt.signature !== signature) attempt = { signature, nonce: nonce() };
        write('send', { ...fields, nonce: attempt.nonce }, response => {
          draft = blankDraft();
          attempt = null;
          drawComposer();
          if (loadedPrevious && response.id && route.view !== 'comments') navigate({ view: 'chat', id: route.id, focus: response.id });
          else {
            deltaNeeded = true;
            inboxDirty = true;
            schedule();
          }
        });
      });
      input.addEventListener('keydown', event => {
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey) && !event.isComposing) {
          event.preventDefault();
          form.requestSubmit();
        }
      });
      media?.prune();
    }

    function pinId(chat) {
      return id(chat?.pin?.id || chat?.pin || chat?.pinned_message);
    }

    function pinBanner(chat) {
      main.querySelector('.dc-pinned')?.remove();
      const pin = pinId(chat);
      if (pin && route.view !== 'comments') {
        const bar = action(main, w.pinned + ' · ' + (messagePreview(chat.pin) || '№' + pin),
          'open-pinned', () => jumpMessage(pin));
        bar.className = 'dc-pinned';
        if (scroll) main.insertBefore(bar, scroll);
      }
    }

    function chatFields() {
      return route.view === 'comments' ? { id: route.id, reply_id: route.post } : { id: route.id };
    }

    function readChat(fields, done, failed) {
      return call(route.view === 'comments' ? 'comments' : 'chat', { ...chatFields(), ...fields }, done, failed);
    }

    function chatMenu(parent, chat) {
      const menu = menuAt(parent);
      if (!menu) return;
      if (chat.kind === 'group' || chat.kind === 'channel')
        menuItem(menu, w.info, 'manage', () => navigate({ view: 'manage', id: chat.id }));
      if (chat.kind === 'direct' && chat.peer_id)
        menuItem(menu, w.profile, 'peer', () => navigate({ view: 'profile', id: chat.peer_id }));
      for (const [name, flag, enabled, disabled] of [
        ['pin', chat.pinned, w.pin, w.unpin], ['mute', chat.muted, w.mute, w.unmute],
      ]) menuItem(menu, flag ? disabled : enabled, name + '-chat', () => write(name, { id: chat.id, enabled: !flag }, () => {
        chat[name === 'pin' ? 'pinned' : 'muted'] = !flag;
        inboxDirty = true;
        schedule();
      }));
      if (chat.kind === 'direct' && id(chat.peer_id) && !chat.blocked) menuItem(menu, w.block, 'block', () =>
        block(chat.peer_id, !chat.blocked, () => reloadChat(true)));
      if (session.folders?.length) menuItem(menu, extras.folders, 'folder-chat', () => foldersDialog(chat.id));
      if (chat.owner_id === session.account_id && ['group', 'channel'].includes(chat.kind) && session.capabilities?.community_color)
        menuItem(menu, extras.style, 'group-style', () => styleDialog(pane.style, chat.id));
      if (pane.organization?.options?.length || pane.organization?.can_unlink)
        menuItem(menu, orgWords.title, 'group-organization', () => groupOrganizationDialog(chat));
      if ((chat.kind === 'group' || chat.kind === 'channel') && chat.joined !== false)
        menuItem(menu, w.leave, 'leave', () => confirmAction(w.leaveTitle, w.leave, () =>
          write('leave', { id: chat.id }, () => navigate({ view: 'home' }))));
      if (scroll && parent.closest('.dc-scroll')) {
        const bounds = scroll.getBoundingClientRect();
        const point = parent.getBoundingClientRect();
        if (bounds.bottom - point.bottom < Math.min(180, point.top - bounds.top))
          menu.classList.add('dc-menu-above');
      }
      menu.querySelector('button')?.focus();
    }

    function drawChat(response, keepScroll = false) {
      if (!response.chat) {
        paneHeader(w.unavailable);
        return;
      }
      const old = keepScroll ? restoredScroll || windowPosition() : null;
      pane = response;
      order = new Map((response.rows || []).map(row => [row.id, row]));
      listCursor = response.next || 0;
      loadedPrevious = response.prev || 0;
      readThrough = response.chat.read_id || readThrough;
      paneReset();
      const chat = response.chat;
      layout.dataset.chatKind = route.view === 'comments' ? 'comments' : chat.kind;
      main.dataset.color = response.organization?.style?.color || response.style?.color || '';
      main.dataset.background = response.style?.background || session.profile?.style?.background || '';
      main.classList.toggle('dc-org-effects', !!(response.organization?.style?.effects || response.style?.effects));
      chatHeader = paneHeader(route.view === 'comments' ? w.comments : nameOf(chat), route.view === 'comments' ? nameOf(chat) :
        chat.kind === 'group' || chat.kind === 'channel' ? w[chat.kind] + ' · ' + (chat.public ? w.open : w.private) : chat.status || '', chat);
      if (response.organization?.style?.banner) photo(main, { target: 'orgbanner', id: chat.id }, '', 'dc-org-banner');
      const brand=response.organization?.branding;
      if(brand){
        const banner=node(main,'div','dc-org-brand');
        if(/^#[a-f0-9]{6}$/i.test(brand.color))banner.style.borderColor=brand.color;
        node(banner,'strong','',brand.name);
        if(brand.text)node(banner,'span','',brand.text);
      }
      else if (response.style?.banner_theme) themedBanner(main, response.style.banner_theme);
      if (route.view === 'comments') nav(chatHeader, w.channel, 'back-channel', { view: 'chat', id: chat.id });
      else {
        const tools = node(chatHeader, 'div', 'dc-chat-actions');
        const menu = action(tools, '⋯', 'chat-menu', () => chatMenu(tools, chat));
        menu.setAttribute('aria-label', w.menu);
      }
      if (chat.joined === false) {
        const join = node(main, 'div', 'dc-empty');
        if (chat.bio) node(join, 'p', '', chat.bio);
        if (chat.public) action(join, w.join, 'join', () => write('join', { id: chat.id }, () => {
          inboxDirty = true;
          reloadChat();
          schedule();
        }), { primary: true });
        return;
      }
      if (!response.style?.background && session.profile?.style?.background_photo)
        photo(main, { target: 'background', id: session.account_id }, '', 'dc-custom-background');
      pinBanner(chat);
      scroll = node(main, 'div', 'dc-scroll');
      scroll.setAttribute('aria-label', w.messages);
      scroll.tabIndex = 0;
      scroll.addEventListener('scroll', scheduleRead, { passive: true });
      const older = action(scroll, w.older, 'older', prependOlder);
      older.hidden = !listCursor;
      stream = node(scroll, 'div', 'dc-stream');
      stream.setAttribute('role', 'log');
      stream.setAttribute('aria-label', w.messages);
      stream.setAttribute('aria-live', 'polite');
      if (!order.size) node(stream, 'p', 'dc-empty', w.noMessages);
      for (const row of sorted()) message(stream, row);
      leftNotice = action(main, loadedPrevious ? w.more : w.latest, 'latest', newer);
      leftNotice.hidden = !loadedPrevious;
      composer = node(main, 'div', 'dc-composer');
      drawComposer();
      const focus = !focusHandled && route.focus &&
        stream.querySelector('[data-dc-message="' + route.focus + '"]');
      requestAnimationFrame(() => {
        if (!scroll?.isConnected) return;
        if (focus?.isConnected) {
          focusHandled = true;
          highlight(focus);
        } else if (old) restore(old);
        else scroll.scrollTop = scroll.scrollHeight;
        restoredScroll = null;
        scheduleRead();
      });
    }

    function sorted() {
      return [...order.values()].sort((a, b) => a.id - b.id);
    }

    function windowPosition() {
      if (!scroll?.isConnected) return null;
      const frame = scroll.getBoundingClientRect();
      const first = [...stream.querySelectorAll('[data-dc-message]')].find(row => row.getBoundingClientRect().bottom > frame.top);
      return { top: scroll.scrollTop, end: scroll.scrollHeight - scroll.clientHeight - scroll.scrollTop < 35,
        id: first?.dataset.dcMessage, offset: first ? first.getBoundingClientRect().top - frame.top : 0 };
    }

    function restore(position) {
      if (position.end) scroll.scrollTop = scroll.scrollHeight;
      else {
        const item = position.id && stream.querySelector('[data-dc-message="' + position.id + '"]');
        if (item) scroll.scrollTop += item.getBoundingClientRect().top - scroll.getBoundingClientRect().top - position.offset;
        else scroll.scrollTop = position.top;
      }
    }

    function prependOlder() {
      if (!listCursor) return;
      const before = listCursor;
      readChat({ before }, response => {
        const position = windowPosition();
        listCursor = response.next || 0;
        const fragment = document.createDocumentFragment();
        for (const row of (response.rows || []).slice().sort((a, b) => a.id - b.id)) {
          if (order.has(row.id)) continue;
          order.set(row.id, row);
          message(fragment, row);
        }
        stream.prepend(fragment);
        scroll.querySelector('[data-site-action=dc-older]').hidden = !listCursor;
        if (position) {
          position.end = false;
          restore(position);
        }
      });
    }

    function append(response, keep, indicate = true) {
      if (!stream?.isConnected) return;
      const position = windowPosition();
      if (response.chat) Object.assign(pane.chat, response.chat);
      const incoming = response.rows || [];
      if (incoming.length) stream.querySelector('.dc-empty')?.remove();
      for (const row of incoming.slice().sort((a, b) => a.id - b.id)) {
        const previous = stream.querySelector('[data-dc-message="' + row.id + '"]');
        order.set(row.id, row);
        if (previous) {
          const fragment = document.createDocumentFragment();
          message(fragment, row);
          previous.replaceWith(fragment);
        } else message(stream, row);
      }
      if (position) {
        if (position.end && !keep) scroll.scrollTop = scroll.scrollHeight;
        else restore({ ...position, end: false });
      }
      if (indicate && incoming.length && (keep || position && !position.end)) leftNotice.hidden = false;
      if (incoming.length) scheduleRead();
    }

    function newer() {
      if (!loadedPrevious) {
        scroll.scrollTop = scroll.scrollHeight;
        leftNotice.hidden = true;
        scheduleRead();
        return;
      }
      const previous = loadedPrevious;
      readChat({ after: previous }, response => {
        loadedPrevious = response.prev || 0;
        append(response, true);
        const first = response.rows?.find(row => row.id > previous);
        if (first) {
          const target = stream.querySelector('[data-dc-message="' + first.id + '"]');
          if (target) highlight(target);
        }
        leftNotice.hidden = !loadedPrevious;
        leftNotice.textContent = loadedPrevious ? w.more : w.latest;
      });
    }

    function scheduleRead() {
      clearTimeout(readTimer);
      if (route.view !== 'chat' || !ready || !active) return;
      readTimer = setTimeout(markRead, 170);
    }

    function markRead() {
      if (!scroll?.isConnected || !pane?.chat || !active || !document.hasFocus() ||
          !root.closest('.os-window.front') || !scroll.getClientRects().length) return;
      if (api.busy?.()) {
        scheduleRead();
        return;
      }
      if (scroll.scrollHeight - scroll.scrollTop - scroll.clientHeight < 16 && !loadedPrevious) leftNotice.hidden = true;
      const bounds = scroll.getBoundingClientRect();
      let last = readThrough;
      for (const item of stream.querySelectorAll('[data-dc-message]')) {
        const rectangle = item.getBoundingClientRect();
        if (rectangle.bottom > bounds.top && rectangle.top < bounds.bottom) last = Math.max(last, Number(item.dataset.dcMessage));
      }
      if (last > readThrough) write('read', { id: route.id, reply_id: last }, response => {
        readThrough = last;
        const current = inbox.find(item => item.id === route.id);
        if (current && !loadedPrevious && last >= (sorted().at(-1)?.id || 0)) {
          current.unread = 0;
          drawInbox();
        }
        if (Number.isSafeInteger(response.unread)) window.lagoonSites?.dlChatBadge?.(response.unread);
      });
    }

    function reloadChat(keepScroll = false) {
      if (route.view !== 'chat' && route.view !== 'comments') return;
      const anchor = keepScroll && !restoredScroll?.end && id(restoredScroll?.id);
      const focus = anchor || (!focusHandled ? route.focus : 0);
      const fields = focus ? (route.view === 'comments' ? { after: focus - 1 } : { reply_id: focus }) : {};
      readChat(fields, response => drawChat(response, keepScroll), () => {
        if (anchor) {
          restoredScroll = null;
          reloadChat(false);
          return;
        }
        paneReset();
        paneHeader(w.unavailable);
      });
    }

    function hardClear() {
      restoredScroll = windowPosition();
      root.querySelectorAll('.dc-dialog[open]').forEach(item => item.close());
      activeMenu?.remove();
      main?.replaceChildren();
      stream = null;
      composer = null;
      scroll = null;
      order.clear();
      media?.reset();
    }

    function pullInbox() {
      const generation = inboxGeneration;
      call('inbox', { id: activeFolder }, response => {
        if (generation !== inboxGeneration) return;
        inboxPending = false;
        inbox = response.rows || response.chats || [];
        inboxCursor = response.next || 0;
        session.folders = response.folders || session.folders;
        session.profile = response.profile || session.profile;
        session.notifications = response.notifications || session.notifications;
        const teamsChanged = typeof response.business_teams === 'boolean' && response.business_teams !== session.business_teams;
        if (typeof response.business_teams === 'boolean') session.business_teams = response.business_teams;
        const capabilitiesChanged = !!response.capabilities && JSON.stringify(response.capabilities) !== JSON.stringify(session.capabilities);
        session.capabilities = response.capabilities || session.capabilities;
        if (capabilitiesChanged || teamsChanged) drawPremiumTools();
        if (capabilitiesChanged && composer?.isConnected) {
          const previous = composer.querySelector('textarea');
          const active = previous === document.activeElement;
          const start = previous?.selectionStart;
          const end = previous?.selectionEnd;
          drawComposer();
          const current = composer.querySelector('textarea');
          if (active && current) { current.focus(); current.setSelectionRange(start, end); }
        }
        if (pane?.chat && main) main.dataset.background = pane.style?.background || session.profile?.style?.background || '';
        const notifications = main?.querySelector('.dc-notification-mode');
        if (notifications && session.notifications) notifications.value = session.notifications;
        if (Number.isSafeInteger(response.unread)) window.lagoonSites?.dlChatBadge?.(response.unread);
        drawInbox();
      });
    }

    function schedule() {
      if (!active) return;
      clearTimeout(queueTimer);
      queueTimer = setTimeout(pump, 90);
    }

    function pump() {
      if (!active || !ready || !session?.login) return;
      if (api.busy?.()) {
        schedule();
        return;
      }
      if (hardUpdate) {
        hardUpdate = false;
        if (route.view === 'chat' || route.view === 'comments') reloadChat(true);
        else loadPane();
        if (inboxDirty) schedule();
        return;
      }
      if (metadataDirty) {
        metadataDirty = false;
        if (stream?.isConnected) {
          readChat({}, response => {
            const previous = pane.chat;
            if (!response.chat || previous.joined !== response.chat.joined || previous.admin !== response.chat.admin ||
                previous.blocked !== response.chat.blocked) {
              drawChat(response, true);
              return;
            }
            const pin = pinId(previous);
            const tail = sorted().at(-1)?.id || 0;
            const visible = (response.rows || []).filter(row => order.has(row.id) || !loadedPrevious && row.id > tail);
            append({ ...response, rows: visible }, true, false);
            if (pin !== pinId(pane.chat)) pinBanner(pane.chat);
          });
          return;
        }
      }
      if (deltaNeeded) {
        deltaNeeded = false;
        if (stream?.isConnected && !loadedPrevious) {
          const after = sorted().at(-1)?.id || 0;
          if (!after) reloadChat(true);
          else readChat({ after }, response => {
            append(response, false);
            if (response.prev && response.rows?.length) {
              deltaNeeded = true;
              schedule();
            }
          });
          return;
        }
        if (loadedPrevious && leftNotice) leftNotice.hidden = false;
      }
      if (inboxDirty) {
        inboxDirty = false;
        pullInbox();
      }
    }

    function withAvatar(parent, current, onPick) {
      const row = node(parent, 'div', 'dc-actions dc-edit-avatar');
      const status = node(row, 'div', 'dc-actions');
      let changed = false;
      function draw(file) {
        status.replaceChildren();
        if (file) photo(status, { target: 'gallery', id: file, preview: true }, w.avatar, 'dc-avatar-edit');
        else if (!changed && current?.avatar) avatar(status, current, current.kind ? 'chat' : 'avatar');
      }
      action(row, w.avatar, 'select-avatar', () => gallery([], 1, files => {
        if (!files.length) return;
        changed = true;
        onPick(files[0], false);
        draw(files[0]);
      }));
      action(row, w.remove, 'remove-avatar', () => {
        changed = true;
        onPick(0, true);
        draw(0);
      });
      draw(0);
    }

    function communityForm(parent, model, actionName, done, kind) {
      const form = node(parent, 'form', 'dc-form');
      const title = field(form, w.title, model.title || '', { limit: 128 });
      title.required = true;
      const bio = field(form, w.bio, model.bio || '', { multiline: true, limit: 600 });
      const publicLabel = node(form, 'label', 'dc-check');
      publicLabel.hidden = actionName === 'settings';
      const published = node(publicLabel, 'input');
      published.type = 'checkbox';
      published.checked = !!model.public;
      node(publicLabel, 'span', '', w.publicOn);
      let file = 0;
      let remove = false;
      withAvatar(form, model, (next, clear) => { file = next; remove = clear; });
      action(form, actionName === 'settings' ? w.save : w.create, 'save-community', null, { submit: true, primary: true });
      form.setAttribute('aria-label', kind ? w[kind] : w.manage);
      form.addEventListener('submit', event => {
        event.preventDefault();
        if (!title.value.trim()) return;
        const fields = { title: title.value.trim(), bio: bio.value.trim(), enabled: published.checked };
        if (model.id) fields.id = model.id;
        if (file) fields.photos = [file];
        else if (remove) fields.target = 'remove';
        write(actionName, fields, done);
      });
    }

    function createCommunity() {
      const modal = open(w.newChat);
      const tools = node(modal, 'div', 'dc-actions');
      function form(kind) {
        tools.remove();
        communityForm(modal, {}, kind, response => {
          modal.close();
          showChat(response);
        }, kind);
      }
      action(tools, w.group, 'new-group', () => form('group'));
      action(tools, w.channel, 'new-channel', () => form('channel'));
      action(tools, w.saved, 'open-saved', () => write('favorite', { id: 0 }, response => {
        modal.close();
        showChat(response);
      }));
      action(tools, w.people, 'find-person', () => navigate({ view: 'search', kind: 'people', query: '' }));
    }

    function block(account, enabled, done) {
      write('block', { id: account, enabled }, done);
    }

    function selectOption(parent, label, values, active) {
      const field = node(parent, 'label', 'dc-meta', label);
      const select = node(field, 'select');
      const palette = lang === 'ru'
        ? { amber: 'Янтарь', lagoon: 'Лагуна', violet: 'Фиолетовый', aurora: 'Сияние', grid: 'Сетка', waves: 'Волны', dusk: 'Сумерки', orbit: 'Орбита', dawn: 'Рассвет' }
        : { amber: 'Amber', lagoon: 'Lagoon', violet: 'Violet', aurora: 'Aurora', grid: 'Grid', waves: 'Waves', dusk: 'Dusk', orbit: 'Orbit', dawn: 'Dawn' };
      for (const value of ['', ...values]) node(select, 'option', '', palette[value] || value || extras.default).value = value;
      select.value = active || '';
      return select;
    }

    function groupOrganizationDialog(chat) {
      const org = pane.organization;
      const modal = open(orgWords.title);
      if (org.name) node(modal, 'p', 'dc-about', org.name);
      if (org.options?.length) {
        const select = node(node(modal, 'label', 'dc-meta', orgWords.title), 'select');
        for (const item of org.options) node(select, 'option', '', item.name).value = String(item.id);
        if (org.id) select.value = String(org.id);
        action(modal, orgWords.attach, 'attach-organization', () => {
          const value = Number(select.value);
          if (value > 0) write('group_link', { id: chat.id, reply_id: value }, () => { modal.close(); reloadChat(); });
        });
      }
      if (org.can_unlink) action(modal, orgWords.detach, 'detach-organization', () =>
        write('group_link', { id: chat.id }, () => { modal.close(); reloadChat(); }));
      if (org.can_style) {
        const color = selectOption(modal, extras.color, ['amber', 'lagoon', 'violet'], org.style?.color);
        let file = 0;
        let cover = 0;
        action(modal, extras.banner, 'club-banner', () => gallery(file ? [file] : [], 1, selected => { file = selected[0] || 0; cover = 0; }));
        if (org.style?.banner) action(modal, w.removePhoto, 'remove-club-banner', () => { file = 0; cover = -1; });
        const effects = org.rank >= 5 ? node(node(modal, 'label', 'dc-meta', orgWords.effects), 'input') : null;
        if (effects) { effects.type = 'checkbox'; effects.checked = !!org.style?.effects; }
        action(modal, w.save, 'save-organization-style', () => write('org_chat_style', {
          id: chat.id, target: color.value, cover, enabled: !!effects?.checked, ...(file ? { photos: [file] } : {}),
        }, () => { modal.close(); reloadChat(); }));
      }
    }

    function clubStickerDialog() {
      const org = pane.organization;
      call('org_stickers', { id: route.id }, data => {
        const modal = open(orgWords.stickers);
        const options = node(modal, 'div', 'dc-actions');
        function reload() { modal.close(); clubStickerDialog(); }
        for (const sticker of data.rows || []) {
          const tile = action(options, sticker.label, 'org-sticker-send', () => {
            const fields = { id: route.id, file: sticker.id, nonce: nonce(), reply_id: route.view === 'comments' ? route.post : draft.reply?.id || 0 };
            if (route.view === 'comments') fields.kind = 'comment';
            write('org_sticker_send', fields, () => { modal.close(); reloadChat(); });
          });
          photo(tile, { target: 'orgsticker', id: sticker.id, preview: true }, '', 'dc-sticker');
          if (org?.can_style) action(options, w.delete, 'org-sticker-delete', () =>
            write('org_sticker_delete', { id: route.id, reply_id: sticker.id }, reload));
        }
        if (org?.can_style) {
          const title = field(modal, extras.label, '', { limit: 48 });
          action(modal, extras.addSticker, 'org-sticker-add', () => {
            if (!title.value.trim()) { title.focus(); return; }
            gallery([], 1, files => {
              if (files.length) write('org_sticker_add', { id: route.id, title: title.value.trim(), photos: files }, reload);
            });
          });
        }
      });
    }

    function styleDialog(style = {}, chat = 0) {
      style ||= {};
      const modal = open(extras.style);
      const caps = session.capabilities;
      const colors = !chat && caps.gradient ? ['amber', 'lagoon', 'violet', 'aurora'] : ['amber', 'lagoon', 'violet'];
      const color = selectOption(modal, extras.color, colors, style.color);
      const themed = chat ? caps.community_theme : caps.banner;
      const background = (chat ? caps.community_theme : caps.background)
        ? selectOption(modal, extras.tone, ['grid', 'waves', 'dusk'], style.background) : null;
      const banner = themed ? selectOption(modal, bannerThemeLabel, ['lagoon', 'orbit', 'dawn'], style.banner_theme) : null;
      const status = !chat ? field(modal, extras.status, style.status || '', { limit: 48 }) : null;
      let file = 0;
      let cover = 0;
      if (!chat && session.capabilities.banner) {
        action(modal, extras.banner, 'banner-photo', () => gallery(file ? [file] : [], 1, files => { file = files[0] || 0; cover = 0; }));
        if (style.banner) action(modal, w.removePhoto, 'remove-banner', () => { file = 0; cover = -1; });
      }
      if (!chat && caps.background) {
        const label = lang === 'ru' ? 'Снимок для фона' : 'Background photo';
        function backgroundChanged() {
          modal.close();
          inboxDirty = true;
          loadPane();
          schedule();
        }
        action(modal, label, 'background-photo', () => gallery([], 1, files => {
          if (files.length) write('chat_background', { photos: files }, backgroundChanged);
        }));
        if (style.background_photo) action(modal, lang === 'ru' ? 'Убрать снимок фона' : 'Remove background photo', 'remove-background',
          () => write('chat_background', {}, backgroundChanged));
      }
      const animate = (chat ? caps.community_effects : caps.animate)
        ? node(node(modal, 'label', 'dc-meta', extras.animation), 'input') : null;
      if (animate) { animate.type = 'checkbox'; animate.checked = !!(chat ? style.effects : style.animate); }
      action(modal, w.save, 'save-style', () => write(chat ? 'group_style' : 'chat_style', {
        id: chat, target: color.value, kind: background?.value || '', display: status?.value || '',
        enabled: !!animate?.checked, cover, material: banner?.value || '', ...(file ? { photos: [file] } : {}),
      }, () => {
        modal.close();
        inboxDirty = true;
        loadPane();
        schedule();
      }), { primary: true });
    }

    function themedBanner(parent, theme) {
      const banner = node(parent, 'div', 'dc-themed-banner');
      banner.dataset.bannerTheme = theme;
      banner.setAttribute('aria-hidden', 'true');
    }

    function templatePicker(account = 0) {
      call('business', { id: account }, data => {
        const modal = open(extras.template);
        for (const template of data.templates || []) action(modal, template.label, 'use-template', () => {
          draft.text = template.text;
          modal.close();
          drawComposer();
          composer?.querySelector('textarea')?.focus();
        });
        for (const team of data.teams || []) if (team.accepted && team.active !== false)
          action(modal, '@' + team.login, 'team-templates', () => { modal.close(); templatePicker(team.id); });
      });
    }

    function foldersDialog(chat = 0) {
      const modal = open(extras.folders);
      function choose(id) {
        call('inbox', { id }, response => {
          activeFolder = id;
          session.folders = response.folders || [];
          inbox = response.rows || [];
          inboxCursor = response.next || 0;
          drawInbox();
          modal.close();
        });
      }
      if (!chat) action(modal, extras.all, 'folder-all', () => choose(0));
      for (const folder of session.folders || []) {
        const row = node(modal, 'div', 'dc-actions');
        if (!chat) {
          action(row, folder.title, 'folder-open', () => choose(folder.id));
          action(row, w.delete, 'folder-delete', () => write('folder_remove', { id: folder.id }, () => choose(0)));
        } else {
          node(row, 'strong', '', folder.title);
          action(row, extras.inFolder, 'folder-add-chat', () => write('folder_chat', { id: folder.id, reply_id: chat, enabled: true }, () => modal.close()));
          action(row, extras.outFolder, 'folder-remove-chat', () => write('folder_chat', { id: folder.id, reply_id: chat }, () => choose(activeFolder)));
        }
      }
      if (!chat) {
        const name = field(modal, extras.newFolder, '', { limit: 48 });
        action(modal, w.save, 'folder-save', () => write('folder_save', { title: name.value.trim() }, data => choose(data.id)));
      }
    }

    function stickerDialog(chat = 0) {
      call('packs', {}, data => {
        const modal = open(extras.packs);
        function reload() { modal.close(); stickerDialog(chat); }
        for (const pack of data.packs || []) {
          node(modal, 'h3', '', pack.title);
          const options = node(modal, 'div', 'dc-actions');
          for (const sticker of (data.stickers || []).filter(item => item.pack === pack.id)) {
            const tile = action(options, sticker.label, 'send-sticker', () => {
              if (!chat) return;
              const fields = { id: chat, file: sticker.id, nonce: nonce(), reply_id: route.view === 'comments' ? route.post : draft.reply?.id || 0 };
              if (route.view === 'comments') fields.kind = 'comment';
              write('sticker_send', fields, () => { modal.close(); reloadChat(); });
            });
            photo(tile, { target: 'sticker', id: sticker.id, preview: true }, '', 'dc-sticker');
          }
          if (!chat) {
            const label = field(options, extras.label, '', { limit: 48 });
            action(options, extras.addSticker, 'add-sticker', () => {
              if (!label.value.trim()) { label.focus(); return; }
              gallery([], 1, files => {
                if (files.length) write('sticker_add', { id: pack.id, title: label.value.trim(), photos: files }, reload);
              });
            });
            action(options, w.delete, 'delete-pack', () => write('pack_delete', { id: pack.id }, reload));
          }
        }
        if (!chat) {
          const title = field(modal, extras.newPack, '', { limit: 48 });
          action(modal, w.save, 'create-pack', () => write('pack_create', { title: title.value.trim() }, reload));
        }
      });
    }

    function scheduledDialog() {
      call('scheduled', {}, data => {
        const modal = open(extras.scheduled);
        if (!data.rows?.length) node(modal, 'p', 'dc-meta', w.noMessages);
        for (const item of data.rows || []) {
          const row = node(modal, 'div', 'dc-detail');
          node(row, 'p', '', item.text);
          time(row, item.due);
          if (item.failed) node(row, 'span', 'dc-meta', extras.failed);
          action(row, w.delete, 'cancel-scheduled', () => write('schedule_delete', { id: item.id }, () => {
            modal.close();
            scheduledDialog();
          }));
        }
      });
    }

    function businessDialog(account) {
      call('business', { id: account }, data => {
        const ours = !account || account === session.account_id;
        const manager = ours && data.can_manage;
        const modal = open(extras.business);
        const card = data.card || {};
        function reload() { modal.close(); businessDialog(account); }
        if (ours && session.capabilities?.auto) {
          const auto = field(modal, extras.auto, card.auto_text || '', { multiline: true, limit: 500 });
          const greeting = manager ? field(modal, extras.greeting, card.greeting || '', { limit: 96 }) : null;
          const hours = manager ? field(modal, extras.hours, card.hours || '', { limit: 128 }) : null;
          const bio = manager ? field(modal, extras.card, card.card || '', { multiline: true, limit: 600 }) : null;
          const prices = manager ? field(modal, extras.prices, card.prices || '', { limit: 120 }) : null;
          const catalog = manager ? field(modal, businessWords.catalog, card.catalog || '', { multiline: true, limit: 600 }) : null;
          let opening, closing;
          const weekdays = [];
          function clock(minutes) {
            return String(Math.floor(minutes / 60)).padStart(2, '0') + ':' + String(minutes % 60).padStart(2, '0');
          }
          if (manager) {
            const shift = node(modal, 'fieldset', 'dc-actions');
            node(shift, 'legend', '', businessWords.shift);
            businessWords.days.forEach((name, i) => {
              const label = node(shift, 'label', 'dc-meta', name);
              const day = node(label, 'input');
              day.type = 'checkbox';
              day.checked = !!(card.shift?.weekdays & 1 << i);
              weekdays.push(day);
            });
            opening = field(shift, businessWords.opens, clock(card.shift?.opens ?? 540));
            opening.type = 'time';
            closing = field(shift, businessWords.closes, clock(card.shift?.closes ?? 1020));
            closing.type = 'time';
          }
          action(modal, w.save, 'business-save', () => {
            const days = weekdays.reduce((result, day, i) => day.checked ? result | 1 << i : result, 0);
            const fields = { text: auto.value.trim(), display: greeting?.value || '', title: hours?.value || '',
              bio: bio?.value || '', query: prices?.value || '', material: catalog?.value || '' };
            if (days) {
              const toMinutes = input => input.value.split(':').reduce((result, part) => result * 60 + Number(part), 0);
              const opens = toMinutes(opening), closes = toMinutes(closing);
              if (!opening.value || !closing.value || opens >= closes) { closing.focus(); return; }
              Object.assign(fields, { kind: 'shift', reply_id: days, after: opens, minutes: closes });
            }
            write('business_save', fields, reload);
          });
        } else {
          for (const [key, label] of [['greeting', extras.greeting], ['hours', extras.hours], ['card', extras.card],
            ['catalog', businessWords.catalog], ['prices', extras.prices]]) if (card[key]) {
            node(modal, 'h3', '', label);
            node(modal, 'p', 'dc-about', card[key]);
          }
          if (card.shift) node(modal, 'p', 'dc-meta', card.open_now ? businessWords.open : businessWords.closed);
          if (data.can_open) {
            const subject = field(modal, extras.subject, '', { limit: 96 });
            action(modal, extras.newRequest, 'request', () => write('queue_open', { id: account, title: subject.value }, reload));
          }
        }
        if (data.queue?.length) node(modal, 'h3', '', extras.queue);
        for (const item of data.queue || []) {
          const row = node(modal, 'div', 'dc-actions');
          node(row, 'span', '', `${item.label} · @${item.login}`);
          time(row, item.created);
          for (const [target, text] of [['active', extras.take], ['open', extras.reopen], ['closed', extras.resolve]]) {
            if (item.status === target || !(target === 'closed' ? item.can_close : item.can_operate)) continue;
            action(row, text, 'queue-' + target, () => write('queue_state', { id: account, reply_id: item.id, target }, reload));
          }
          if ((manager || data.staff_member) && item.requester !== session.account_id)
            action(row, w.direct, 'queue-contact', () => write('direct', { id: item.requester }, data => { modal.close(); showChat(data); }));
          if (item.can_label) {
            const tag = field(row, businessWords.tag, item.tag || '', { limit: 48 });
            action(row, w.save, 'queue-label', () => write('queue_label', { id: account, reply_id: item.id, title: tag.value }, reload));
          }
        }
        if (manager || data.templates?.length) node(modal, 'h3', '', extras.template);
        for (const template of data.templates || []) {
          const row = node(modal, 'div', 'dc-actions');
          node(row, 'span', '', `${template.label} · ${template.text}`);
          if (manager) action(row, w.delete, 'delete-template', () => write('template_delete', { reply_id: template.id }, reload));
        }
        if (manager) {
          const title = field(modal, extras.label, '', { limit: 48 });
          const message = field(modal, w.message, '', { multiline: true, limit: 500 });
          action(modal, w.save, 'save-template', () => write('template_save', { title: title.value, text: message.value }, reload));
          node(modal, 'h3', '', extras.staff);
          for (const staff of data.staff || []) {
            const row = node(modal, 'div', 'dc-actions');
            node(row, 'span', '', '@' + staff.login);
            action(row, w.delete, 'remove-staff', () => write('staff_set', { reply_id: staff.id }, reload));
          }
          const employee = field(modal, w.login, '', { limit: 32 });
          action(modal, extras.invite, 'find-staff', () => call('search', { kind: 'people', query: '@' + employee.value.trim().replace(/^@/, '') }, response => {
            const match = response.rows?.find(item => (item.login || '').toLowerCase() === employee.value.trim().replace(/^@/, '').toLowerCase());
            if (!match) { employee.focus(); return; }
            write('staff_set', { reply_id: match.id, enabled: true }, reload);
          }));
        }
        for (const team of data.teams || []) {
          const row = node(modal, 'div', 'dc-actions');
          if (team.accepted && team.active !== false) action(row, '@' + team.login, 'open-work-queue', () => { modal.close(); businessDialog(team.id); });
          else if (!team.accepted && team.active !== false) action(row, `${extras.invite} · @${team.login}`, 'accept-staff', () => write('staff_accept', { id: team.id, enabled: true }, reload));
          else node(row, 'span', 'dc-meta', '@' + team.login);
          action(row, team.accepted ? w.leave : w.decline, 'leave-staff', () => write('staff_accept', { id: team.id }, reload));
        }
      });
    }

    function profileData(person) {
      if (!person) {
        paneHeader(w.unavailable);
        return;
      }
      paneHeader(w.profile);
      const card = node(main, 'div', 'dc-detail');
      card.classList.toggle('dc-animated', !!person.style?.animate);
      if (person.style?.banner) photo(card, { target: 'banner', id: person.id }, '', 'dc-profile-banner');
      else if (person.style?.banner_theme) themedBanner(card, person.style.banner_theme);
      avatar(card, person);
      const name = node(card, 'h3', '', nameOf(person));
      if (person.style?.color) name.dataset.nameColor = person.style.color;
      if (person.login) node(card, 'p', 'dc-meta', '@' + person.login);
      if (person.bio) node(card, 'p', 'dc-about', person.bio);
      if (person.style?.status) node(card, 'p', 'dc-meta', person.style.status);
      const controls = node(card, 'div', 'dc-actions');
      if (!route.id || person.id === session.account_id || person.own) {
        if (session.capabilities?.color) action(controls, extras.style, 'profile-style', () => styleDialog(person.style));
        action(controls, w.editProfile, 'edit-profile', () => {
          const modal = open(w.editProfile);
          const form = node(modal, 'form', 'dc-form');
          const display = field(form, w.display, person.display, { limit: 96 });
          const bio = field(form, w.bio, person.bio, { multiline: true, limit: 600 });
          let file = 0;
          let remove = false;
          withAvatar(form, person, (next, clear) => { file = next; remove = clear; });
          action(form, w.save, 'save-profile', null, { submit: true, primary: true });
          form.addEventListener('submit', event => {
            event.preventDefault();
            const fields = { display: display.value.trim(), bio: bio.value.trim() };
            if (file) fields.photos = [file];
            else if (remove) fields.target = 'remove';
            write('profile_save', fields, () => {
              modal.close();
              loadPane();
            });
          });
        });
      } else {
        if (person.business) action(controls, extras.business, 'business-card', () => businessDialog(person.id));
        if (!person.blocked) action(controls, w.direct, 'direct', () => write('direct', { id: person.id }, showChat), { primary: true });
        action(controls, person.blocked ? w.unblock : w.block, 'block', () => block(person.id, !person.blocked, loadPane));
        action(controls, w.report, 'report-profile', () => report('profile', person.id));
      }
    }

    function inviteMember(chat) {
      const modal = open(w.sendInvite);
      const form = node(modal, 'form', 'dc-form');
      const login = field(form, w.login, '', { limit: 64 });
      login.required = true;
      action(form, w.search, 'find-invitee', null, { submit: true, primary: true });
      const results = node(modal, 'div', 'dc-picker');
      form.addEventListener('submit', event => {
        event.preventDefault();
        const value = login.value.trim().replace(/^@/, '');
        if (!value) return;
        call('search', { kind: 'handle', query: '@' + value }, response => {
          results.replaceChildren();
          const people = (response.rows || []).filter(person => person.login?.toLowerCase() === value.toLowerCase());
          if (!people.length) node(results, 'p', 'dc-empty', w.noResults);
          for (const person of people) action(results, w.sendInvite + ' @' + person.login, 'send-invite',
            () => write('invite', { id: chat.id, reply_id: person.id }, () => {
              modal.close();
              say(w.inviteSent);
            }));
        });
      });
      login.focus();
    }

    function inviteLink(chat) {
      call('links', { id: chat.id }, response => {
        const modal = open(w.link);
        const list = node(modal, 'div', 'dc-form');
        const entries = response.rows || [];
        function draw() {
          list.replaceChildren();
          for (const [index, entry] of entries.entries()) {
            const value = entry.token;
            if (!token(value)) continue;
            const input = field(list, w.link, 'dlchat.dl/invite/' + value);
            input.readOnly = true;
            const tools = node(list, 'div', 'dc-actions');
            action(tools, w.copy, 'select-link', () => { input.focus(); input.select(); });
            action(tools, w.revokeLink, 'unlink', () => write('unlink', { id: chat.id, token: value }, () => {
              entries.splice(index, 1);
              draw();
            }));
          }
        }
        draw();
        action(modal, w.createLink, 'issue-link', () => write('link', { id: chat.id }, result => {
          if (token(result.token)) {
            entries.push({ token: result.token });
            draw();
          }
        }), { primary: true });
      });
    }

    function members(parent, chat, before = 0) {
      call('members', { id: chat.id, ...(before ? { before } : {}) }, response => {
        parent.querySelector('[data-site-action=dc-more-members]')?.remove();
        for (const person of response.rows || []) {
          const line = node(parent, 'div', 'dc-person');
          avatar(line, person);
          const summary = node(line, 'div');
          nav(summary, nameOf(person), 'member-profile', { view: 'profile', id: person.id });
          node(summary, 'small', 'dc-meta', person.login ? '@' + person.login : '');
          const role = person.owner ? 'owner' : person.role === 1 ? 'admin' : person.role || 'member';
          node(summary, 'span', 'dc-meta', ' · ' + (w[role] || w.member));
          if (person.id === session.account_id || person.owner || role === 'owner' || !chat.admin) continue;
          const controls = node(line, 'div', 'dc-actions');
          const owner = chat.owner_id === session.account_id;
          if (owner) {
            action(controls, role === 'admin' ? w.demote : w.promote, 'set-admin', () =>
              write('admin', { id: chat.id, reply_id: person.id, enabled: role !== 'admin' }, loadPane));
            action(controls, w.transfer, 'transfer', () => confirmAction(w.transfer, w.transfer, () =>
              write('transfer', { id: chat.id, reply_id: person.id }, loadPane)));
          }
          if (role !== 'admin' || owner) {
            if (role !== 'banned') action(controls, w.kick, 'kick', () => confirmAction(w.kick, w.kick, () =>
              write('kick', { id: chat.id, reply_id: person.id }, loadPane)));
            const banned = role === 'banned' || person.banned;
            action(controls, banned ? w.unban : w.ban, banned ? 'unban' : 'ban', () => confirmAction(banned ? w.unban : w.ban,
              banned ? w.unban : w.ban, () => write(banned ? 'unban' : 'ban', { id: chat.id, reply_id: person.id }, loadPane)));
          }
        }
        if (response.next) action(parent, w.more, 'more-members', () => members(parent, chat, response.next));
      });
    }

    function manage(chat) {
      if (!chat) {
        paneHeader(w.unavailable);
        return;
      }
      const header = paneHeader(nameOf(chat), w[chat.kind], chat);
      nav(header, w.inbox, 'back-chat', { view: 'chat', id: chat.id });
      const card = node(main, 'div', 'dc-detail');
      if (chat.bio) node(card, 'p', 'dc-about', chat.bio);
      const tools = node(card, 'div', 'dc-actions');
      if (chat.admin) {
        action(tools, w.manage, 'edit-community', () => {
          const modal = open(w.manage);
          communityForm(modal, chat, 'settings', () => {
            modal.close();
            loadPane();
            inboxDirty = true;
            schedule();
          });
        });
        action(tools, w.sendInvite, 'invite-member', () => inviteMember(chat));
        action(tools, w.createLink, 'link', () => inviteLink(chat));
      }
      if (chat.joined !== false) action(tools, w.leave, 'leave', () => confirmAction(w.leaveTitle, w.leave,
        () => write('leave', { id: chat.id }, () => navigate({ view: 'home' }))));
      else if (chat.public) action(tools, w.join, 'join', () => write('join', { id: chat.id }, showChat));
      action(tools, w.report, 'report-community', () => report('community', chat.id));
      if (chat.joined !== false) {
        node(card, 'h3', '', w.members);
        const list = node(card, 'div', 'dc-member-list');
        members(list, chat);
      }
    }

    function invitations(rows, next) {
      paneHeader(w.invite);
      const list = node(main, 'div', 'dc-detail');
      if (!rows.length) node(list, 'p', 'dc-empty', w.noInvites);
      for (const row of rows) {
        const item = node(list, 'article', 'dc-person');
        const text = node(item, 'div');
        node(text, 'strong', '', row.title || nameOf(row));
        if (row.name) node(text, 'p', 'dc-meta', w.invitedBy + ' ' + row.name);
        time(text, row.created);
        const tools = node(item, 'div', 'dc-actions');
        action(tools, w.accept, 'accept', () => write('accept', { id: row.id }, result => showChat(result.chat_id ? result : { id: row.chat_id })), { primary: true });
        action(tools, w.decline, 'decline', () => write('decline', { id: row.id }, loadPane));
      }
      if (next) action(list, w.more, 'more-invites', () => call('invites', { before: next }, response => {
        paneReset();
        invitations(rows.concat(response.rows || []), response.next);
      }));
    }

    function searchPane(rows, next) {
      paneHeader(w.search);
      const body = node(main, 'div', 'dc-detail');
      const tabs = node(body, 'nav', 'dc-actions');
      for (const kind of ['people', 'messages', 'public']) {
        const button = nav(tabs, w[kind], 'search-kind', { view: 'search', kind, query: route.query });
        button.setAttribute('aria-current', (route.kind || 'people') === kind ? 'page' : 'false');
      }
      const form = node(body, 'form', 'dc-search');
      const query = node(form, 'input');
      query.type = 'search';
      query.value = route.query || '';
      query.placeholder = w.query;
      query.setAttribute('aria-label', w.search);
      query.maxLength = 120;
      action(form, w.search, 'pane-search', null, { submit: true });
      form.addEventListener('submit', event => {
        event.preventDefault();
        navigate({ ...route, query: query.value.trim() });
      });
      if (!rows.length && route.query) node(body, 'p', 'dc-empty', next ? w.searchMore : w.noResults);
      for (const item of rows) {
        const entry = node(body, 'article', 'dc-person');
        if (route.kind !== 'messages') avatar(entry, item, route.kind === 'public' ? 'chat' : 'avatar');
        const info = node(entry, 'div');
        if (route.kind === 'messages') {
          action(info, nameOf(item) || messagePreview(item) || w.message, 'search-open', () => {
            if (item.comment_root) navigate({ view: 'comments', id: item.chat_id, post: item.comment_root, focus: item.id });
            else showChat(item, item.id);
          });
          node(info, 'p', 'dc-about', messagePreview(item));
        } else if (route.kind === 'public') {
          action(info, nameOf(item), 'search-open', () => showChat(item));
          if (item.bio) node(info, 'p', 'dc-about', item.bio);
        } else {
          nav(info, nameOf(item), 'search-open', { view: 'profile', id: item.id });
          if (item.login) node(info, 'p', 'dc-meta', '@' + item.login);
        }
      }
      if (next) action(body, w.more, 'more-results', () => call('search', {
        query: route.query, kind: route.kind || 'people', before: next,
      }, response => {
        paneReset();
        searchPane(rows.concat(response.rows || []), response.next);
      }));
    }

    function loadPane() {
      if (!main?.isConnected || !session.login) return;
      if (route.view === 'chat' || route.view === 'comments') {
        reloadChat(!!restoredScroll);
        return;
      }
      paneReset();
      switch (route.view) {
        case 'profile': call('profile', { id: route.id || 0 }, response => {
          if (response.capabilities && !session.capabilities) {
            session.capabilities = response.capabilities;
            drawPremiumTools();
          }
          profileData(response.profile || response.person);
        }); break;
        case 'manage': call('chat', { id: route.id }, response => manage(response.chat)); break;
        case 'invites': call('invites', {}, response => invitations(response.rows || [], response.next)); break;
        case 'settings':
          paneHeader(w.settings);
          const settings = node(main, 'div', 'dc-detail');
          const label = node(settings, 'label', 'dc-meta', extras.notifications);
          const notifications = node(label, 'select', 'dc-notification-mode');
          ['all', 'badge', 'silent'].forEach((value, i) => { node(notifications, 'option', '', extras.modes[i]).value = value; });
          notifications.value = session.notifications || 'all';
          notifications.addEventListener('change', () => write('notify', { target: notifications.value }, () => {
            session.notifications = notifications.value;
          }));
          api.account(settings);
          break;
        case 'invite': {
          paneHeader(w.joinLink);
          const detail = node(main, 'div', 'dc-detail');
          action(detail, w.join, 'join-link', () => write('join', { token: route.token }, showChat), { primary: true });
          break;
        }
        case 'search':
          if (route.query) call('search', { query: route.query, kind: route.kind || 'people' }, response => searchPane(response.rows || [], response.next));
          else searchPane([], 0);
          break;
        default: {
          paneHeader(w.inbox);
          node(main, 'p', 'dc-empty dc-welcome', w.chooseChat);
          break;
        }
      }
    }

    function invalidate(preserveDraft) {
      transientGeneration++;
      ready = false;
      inboxDirty = false;
      deltaNeeded = false;
      metadataDirty = false;

      clearTimeout(readTimer);
      hardClear();
      host?.replaceChildren();
      if (!preserveDraft) {
        session = null;
        pane = null;
        inbox = [];
        draft = blankDraft();
        editDraft = null;
        attempt = null;
        reported.clear();
        restoredScroll = null;
        readThrough = 0;
      }
    }

    function updated(event) {
      if (!active || !ready || !session?.login) return;
      inboxDirty = true;
      const relevant = !event.chat || route.id === event.chat ||
        (event.hard && (route.view === 'search' || route.view === 'invites'));
      if (event.hard) {
        inboxGeneration++;
        inbox = event.chat ? inbox.filter(row => row.id !== event.chat) : [];
        drawInbox();
      }
      if (event.hard && relevant) {
        transientGeneration++;
        hardClear();
        hardUpdate = true;
      } else if (relevant && (route.view === 'chat' || route.view === 'comments')) {
        if (event.message > 0) deltaNeeded = true;
        else metadataDirty = true;
      }
      schedule();
    }

    function error(code) {
      if (code === 'rate_limited') return w.rate;
      if (code === 'blocked') return w.writeBlocked;
      if (code === 'invalid_photo') return w.mediaError;
      if (code === 'transfer_required') return w.transferRequired;
      if (code === 'chat_full') return w.chatFull;
      return '';
    }

    function closeOutside(event) {
      if (activeMenu && !activeMenu.parentControl.contains(event.target)) {
        activeMenu.remove();
        activeMenu = null;
      }
    }

    function closeMenu(event) {
      if (event.key === 'Escape' && activeMenu) {
        const trigger = activeMenu.parentControl.querySelector('button');
        activeMenu.remove();
        activeMenu = null;
        trigger?.focus();
      }
    }

    root.addEventListener('click', closeOutside);
    root.addEventListener('keydown', closeMenu);
    window.addEventListener('focus', scheduleRead);
    root.closest('.os-window')?.addEventListener('os-foreground', scheduleRead);

    return {
      request: () => ['page', {}],
      render(content, data, rows) {
        if (!data) return;
        host = content;
        if (session?.account_id && session.account_id !== data.account_id) invalidate(false);
        session = data;
        inbox = data.chats || data.inbox || data.rows || rows || [];
        inboxCursor = data.next || 0;
        ready = true;
        inboxPending = !!data.login && !inbox.length;
        pageShell(data);
        if (data.login) {
          inboxDirty = true;
          loadPane();
          schedule();
        }
      },
      error,
      updated,
      invalidate,
      dispose() {
        active = false;
        invalidate(false);
        root.removeEventListener('click', closeOutside);
        root.removeEventListener('keydown', closeMenu);
        window.removeEventListener('focus', scheduleRead);
        root.closest('.os-window')?.removeEventListener('os-foreground', scheduleRead);
      },
    };
  }

  window.lagoonDLChat = { parse, path, create };
})();
