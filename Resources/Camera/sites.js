(() => {
  'use strict';

  const sites = [
    { id: 12, host: 'twinker.dl', icon: 'feather',
      ru: ['Twinker', 'Короткие публичные публикации LagoonNet.', 'твинкер лента пост запись микроблог'],
      en: ['Twinker', 'Short public posts on LagoonNet.', 'feed posts microblog'] },
    { id: 13, host: 'deeptube.dl', icon: 'video',
      ru: ['DeepTube', 'Ролики и прямые эфиры LagoonNet.', 'диптуб видео ролики канал подписки прямой эфир'],
      en: ['DeepTube', 'Videos and live streams on LagoonNet.', 'video channel subscribe streaming'] },
    { id: 14, host: 'breddit.dl', icon: 'forum',
      ru: ['Breddit', 'Обсуждения и фотографии на тематических досках.', 'бреддит форум имиджборд доска тред аноним ответ архив фотографии'],
      en: ['Breddit', 'Topic boards with threads, replies and photos.', 'imageboard forum anonymous discussions archive'] },
    { id: 15, host: 'dlchat.dl', icon: 'message',
      ru: ['DLChat', 'Личные сообщения, группы и каналы с фотографиями.', 'длчат чат сообщения переписка каналы группы мессенджер'],
      en: ['DLChat', 'Private messages, groups, channels and photos.', 'chat messages messaging'] },
    { id: 17, host: 'deeptrade.dl', icon: 'trade',
      ru: ['DeepTrade', 'Биржа ПДА, курсы монет, материалы, индексы и история кошелька.', 'диптрейд купить продать перевод финансы криптовалюта графики CTB IDEA GOI'],
      en: ['DeepTrade', 'PDA exchange, live quotes, materials, indices and wallet history.', 'cryptocurrency charts transfer market buy sell CTB IDEA GOI'] },
    { id: 18, host: 'tetris.dl', icon: 'arcade',
      ru: ['Tetris', 'Одиночная аркада и таблица рекордов. Сыграйте за место в топ-100.', 'тетрис блоки игра игры рейтинг рекорды лидерборд очки аркада'],
      en: ['Tetris', 'Play a solo arcade game and compete for a place in the top 100.', 'falling blocks game games arcade leaderboard high scores ranking'] },
    { id: 19, host: 'sites.dl', icon: 'globe',
      ru: ['Сайты сообщества', 'Страницы и мини-игры сообщества LagoonNet.', 'сайт каталог авторы сообщества игры мини-игры'],
      en: ['Community sites', 'Community pages and mini-games in LagoonNet.', 'sites catalogue community games'] },
    { id: 16, host: 'news.dl', icon: 'news',
      ru: ['Caelestinus News', 'Новости и архив редакции Caelestinus News.', 'газета новости редакция статьи выпуски репортаж'],
      en: ['Caelestinus News', 'News and the Caelestinus News archive.', 'newspaper newsroom articles headlines reports'] },
  ];

  const labels = {
    ru: {
      login: 'Войти', register: 'Создать аккаунт', reset: 'Сбросить пароль', logout: 'Выйти на этом устройстве',
      profile: login => 'Вы вошли как ' + login, guest: 'Вы не вошли', guestPost: 'Войдите, чтобы публиковать и отправлять жалобы.',
      unprotected: 'Нет защищённого соединения. Вход, регистрация и сброс пароля временно недоступны.',
      sessions: 'Сеансы', current: 'Это устройство', device: 'Устройство', remembered: 'Сохранённый вход',
      revoke: 'Завершить сеанс', noSessions: 'Активных сеансов нет.', empty: 'Публикаций пока нет.',
      postLabel: 'Новая публикация', post: 'Опубликовать', delete: 'Удалить', deleteTitle: 'Удалить публикацию?',
      report: 'Пожаловаться', reported: 'Жалоба отправлена', sendReport: 'Отправить жалобу', reason: 'Причина',
      more: 'Показать ещё', retry: 'Повторить', loading: 'Загрузка…', working: 'Выполняется…',
      cancel: 'Отмена', limit: 'Введите от 1 до 500 символов.', confirm: 'Подтвердить',
      moderation: 'Модерация Twinker', posts: 'Публикации', profiles: 'Версии профилей', comments: 'Комментарии',
      reports: 'Жалобы на посты', cases: 'Жалобы на профили и комментарии', bans: 'Запреты', journal: 'Журнал',
      noRows: 'Записей пока нет.', unavailable: 'Для этого сайта доступно управление аккаунтом.',
      adminUnavailable: 'События аккаунтов этого сайта доступны в журнале модерации Twinker.',
      hidden: 'Скрыта', deleted: 'Удалена автором', visible: 'Видна', resolved: 'Рассмотрена', unresolved: 'Открыта',
      hide: 'Скрыть публикацию', restore: 'Вернуть публикацию', resolve: 'Закрыть жалобу',
      hide_profile: 'Скрыть версию профиля', restore_profile: 'Вернуть версию профиля', ban_profile: 'Запретить доступ',
      hide_comment: 'Скрыть комментарий', restore_comment: 'Вернуть комментарий', ban_comment: 'Запретить доступ',
      resolve_case: 'Закрыть жалобу', retired: 'Прошлая версия', profileItem: 'Профиль', commentItem: 'Комментарий',
      attachment: 'Снимок', avatar: 'Аватар', cover: 'Обложка', mediaError: 'Не удалось открыть снимок', close: 'Закрыть',
      privateProfile: 'Закрытый профиль',
      ban: 'Запретить доступ', unban: 'Снять запрет', target: 'Кому запретить доступ',
      account: 'Аккаунту сайта', player: 'Игроку SS14', duration: 'Длительность в минутах (0 — бессрочно)', forever: 'Бессрочно',
      durationError: 'Укажите целое число от 0 до 5 256 000.', expired: 'Завершён', active: 'Действует',
      expires: 'До', author: 'Автор', character: 'Персонаж', owner: 'Владелец аккаунта', reporter: 'Заявитель',
      postId: id => 'Публикация №' + id, accountId: id => 'Аккаунт №' + id, itemId: id => 'Запись №' + id,
      failed: 'Действие не выполнено. Повторите попытку.',
      errors: {
        invalid_login: 'Проверьте логин.', invalid_password: 'Проверьте пароль.',
        invalid_credentials: 'Логин или пароль неверен.', login_taken: 'Этот логин уже занят.',
        invalid_reset: 'Код сброса недействителен или уже использован.', account_not_found: 'Аккаунт не найден.',
        rate_limited: 'Слишком много запросов. Подождите и повторите.', busy: 'Предыдущий запрос ещё выполняется.',
        invalid_request: 'Запрос не принят.', invalid_reason: 'Введите причину от 1 до 500 символов.',
        not_found: 'Запись не найдена.', already_done: 'Это действие уже выполнено.', forbidden: 'Доступ закрыт.',
        blocked: 'Доступ ограничен модерацией.', offline: 'Нет связи с LagoonNet.',
        secure_required: 'Для этого действия нужен защищённый ввод.', cancelled: 'Действие отменено.',
        invalid_photo: 'Снимок больше недоступен. Выберите его заново.', photo_quota: 'Хранилище снимков заполнено.',
        timeout: 'Ответ не пришёл. Обновите страницу.',
        limit: 'Достигнут лимит.', promotion_quote: 'Требуется подтверждение оплаты.', insufficient_funds: 'Недостаточно LagoonCoin.',
      },
    },
    en: {
      login: 'Sign in', register: 'Create account', reset: 'Reset password', logout: 'Sign out on this device',
      profile: login => 'Signed in as ' + login, guest: 'You are signed out', guestPost: 'Sign in to post or submit reports.',
      unprotected: 'No secure connection. Sign-in, registration, and password reset are temporarily unavailable.',
      sessions: 'Sessions', current: 'This device', device: 'Device', remembered: 'Remembered sign-in',
      revoke: 'End session', noSessions: 'No active sessions.', empty: 'No posts yet.',
      postLabel: 'New post', post: 'Post', delete: 'Delete', deleteTitle: 'Delete this post?',
      report: 'Report', reported: 'Report submitted', sendReport: 'Send report', reason: 'Reason',
      more: 'Show more', retry: 'Retry', loading: 'Loading…', working: 'Working…',
      cancel: 'Cancel', limit: 'Enter 1 to 500 characters.', confirm: 'Confirm',
      moderation: 'Twinker moderation', posts: 'Posts', profiles: 'Profile versions', comments: 'Comments',
      reports: 'Post reports', cases: 'Profile and comment reports', bans: 'Restrictions', journal: 'Audit log',
      noRows: 'No entries yet.', unavailable: 'Account settings are available for this site.',
      adminUnavailable: 'Account events for this site are listed in Twinker’s moderation audit log.',
      hidden: 'Hidden', deleted: 'Deleted by author', visible: 'Visible', resolved: 'Resolved', unresolved: 'Open',
      hide: 'Hide post', restore: 'Restore post', resolve: 'Resolve report',
      hide_profile: 'Hide profile version', restore_profile: 'Restore profile version', ban_profile: 'Restrict access',
      hide_comment: 'Hide comment', restore_comment: 'Restore comment', ban_comment: 'Restrict access',
      resolve_case: 'Resolve report', retired: 'Past version', profileItem: 'Profile', commentItem: 'Comment',
      attachment: 'Photo', avatar: 'Avatar', cover: 'Cover', mediaError: 'The photo could not be opened', close: 'Close',
      privateProfile: 'Private profile',
      ban: 'Restrict access', unban: 'Lift restriction', target: 'Restrict access for',
      account: 'Site account', player: 'SS14 player', duration: 'Duration in minutes (0 is permanent)', forever: 'Permanent',
      durationError: 'Enter a whole number from 0 to 5,256,000.', expired: 'Ended', active: 'Active',
      expires: 'Until', author: 'Author', character: 'Character', owner: 'Account owner', reporter: 'Reporter',
      postId: id => 'Post #' + id, accountId: id => 'Account #' + id, itemId: id => 'Record #' + id,
      failed: 'The action failed. Try again.',
      errors: {
        invalid_login: 'Check the login.', invalid_password: 'Check the password.',
        invalid_credentials: 'The login or password is incorrect.', login_taken: 'This login is already taken.',
        invalid_reset: 'The reset code is invalid or has already been used.', account_not_found: 'Account not found.',
        rate_limited: 'Too many requests. Wait and try again.', busy: 'The previous request is still in progress.',
        invalid_request: 'The server rejected the request.', invalid_reason: 'Enter a reason of 1 to 500 characters.',
        not_found: 'Entry not found.', already_done: 'This action has already been completed.', forbidden: 'Access denied.',
        blocked: 'Moderators have restricted access.', offline: 'LagoonNet is offline.',
        secure_required: 'This action requires secure input.', cancelled: 'Action cancelled.',
        invalid_photo: 'The photo is no longer available. Choose it again.', photo_quota: 'Photo storage is full.',
        timeout: 'The server did not respond. Reload the page.',
        limit: 'Limit reached.', promotion_quote: 'Confirm payment to continue.', insufficient_funds: 'Insufficient LagoonCoin.',
      },
    },
  };

  const pageSize = 20;
  const textLimit = 500;
  const limitMinutes = 5256000;
  const encoder = new TextEncoder();
  let sequence = 0;
  let nextTwinkerReach = 0;
  let currentView = null;
  let photoLoader = null;
  let unreadCount = 0;

  function encode(payload) {
    let bytes = '';
    for (const byte of encoder.encode(JSON.stringify(payload))) bytes += String.fromCharCode(byte);
    return btoa(bytes).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  }

  function textLength(value) {
    // The Unicode flag keeps valid surrogate pairs together.
    return /[\uD800-\uDFFF]/u.test(value) ? Infinity : Array.from(value).length;
  }

  function node(parent, tag, className = '', value = '') {
    const element = document.createElement(tag);
    element.className = className;
    element.textContent = value;
    parent.append(element);
    return element;
  }

  function mount(host, site, lang, admin, route, navigate, navigateSite, replaceRoute) {
    const t = labels[lang];
    const twinker = site.id === 12;
    const tube = site.id === 13;
    const newspaper = site.id === 16;
    const messenger = site.id === 15;
    const forum = site.id === 14;
    const trading = site.id === 17;
    const playing = site.id === 18;
    const root = node(host, 'div', playing ? 'ls-site arcade-site' : trading ? 'ls-site trade-site' : messenger ? 'ls-site dc-site' : forum ? 'ls-site br-site' : tube ? 'ls-site dt-site' : twinker ? 'ls-site tw-site' : 'ls-site');
    if (!playing && !trading && !messenger && !newspaper && !tube && !forum && (!twinker || admin)) {
      const mast = node(root, 'header', 'ls-mast');
      node(mast, 'small', 'ls-host', site.host);
      node(mast, 'h1', '', site[lang][0]);
      node(mast, 'p', '', site[lang][1]);
    }
    const status = node(root, 'p', 'ls-status');
    status.setAttribute('role', 'status');
    const content = node(root, 'div', twinker && !admin ? 'tw-content' : 'ls-content');
    // The host cancels this navigation before resource dispatch and URL logging.
    const sink = node(root, 'iframe', 'ls-bridge');
    sink.title = 'Lagoon OS';
    sink.hidden = true;
    const dateFormat = new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' });
    const nativeActions = trading ? ['login', 'first', 'create', 'change'] : ['login', 'register', 'reset'];
    const media = twinker || newspaper || forum || messenger
      ? photoLoader ??= window.lagoonTwinker.createMedia(document.body, node, () => ++sequence, encode)
      : null;
    const social = twinker && !admin ? window.lagoonTwinker.create(route, lang, {
      root, t, node, button, time, form, mutate, request: send, sendReach, navigate, navigateSite, media, account: playerAccount, textLength,
      refresh: () => load(),
    }) : null;
    const deepTube = tube ? window.lagoonDeepTube.create(route, lang, {
      root, t, node, button, time, mutate, request: send, navigate, account: playerAccount, textLength,
      refresh: () => load(), nextRequest: () => ++sequence, encode, admin,
    }) : null;
    const news = newspaper ? (admin ? window.lagoonNewsAdmin : window.lagoonNews).create(route, lang, {
      root, t, node, button, time, form, request: send, navigate, navigateSite, replaceRoute, media,
      textLength, encode, refresh: () => load(), busy: () => flight !== null,
    }) : null;
    const breddit = forum ? (admin ? window.lagoonBredditAdmin : window.lagoonBreddit).create(route, lang, {
      root, t, node, button, time, form, mutate, request: send, navigate, navigateSite, replaceRoute, media,
      account: playerAccount, textLength, refresh: () => load(), busy: () => flight !== null,
    }) : null;
    const dlchat = messenger ? (admin ? window.lagoonDLChatAdmin : window.lagoonDLChat).create(route, lang, {
      root, t, node, button, time, form, mutate, request: send, navigate, navigateSite, replaceRoute, media,
      account: playerAccount, textLength, refresh: () => load(), busy: () => flight !== null, encode,
    }) : null;
    const trade = trading ? window.lagoonDeepTrade.create(route, lang, {
      root, admin, t, node, button, time, busy: () => flight !== null, status: statusText,
      request: (action, fields, done, failed, reading) =>
        send(action, fields, done, response => failed?.(response?.error || 'busy'), reading),
    }) : null;
    const arcade = playing ? window.lagoonArcade.create(route, lang, {
      root, admin, t, node, button, time, request: send,
      input(round, action) {
        if (!admin && !disposed) window.lagoonBrowser.arcadeInput(round, action);
      },
    }) : null;
    const panel = route?.view === 'moderate' ? route.category : 'posts';
    let data = null;
    let rows = [];
    let before = 0;
    let flight = null;
    let reachFlight = null;
    let reachBridge = null;
    let refreshTimer = null;
    let refreshQueued = false;
    let postInput = null;
    let savedDraft = null;
    let disposed = false;
    let activeDialog = null;

    function button(parent, text, action, callback, options = {}) {
      const element = node(parent, 'button', options.primary ? 'lb-primary' : 'ls-button', text);
      element.type = options.submit ? 'submit' : 'button';
      element.dataset.siteAction = action;
      if (options.disabled) element.dataset.siteDisabled = 'true';
      element.disabled = options.disabled || flight !== null;
      if (callback) element.addEventListener('click', callback);
      return element;
    }

    function controls() {
      for (const item of root.querySelectorAll('button[data-site-action]'))
        item.disabled = flight !== null || item.dataset.siteDisabled === 'true';
    }

    function clearFlight() {
      clearTimeout(flight?.timer);
      flight = null;
    }

    function statusText(text, error = false) {
      status.textContent = text;
      status.hidden = !text;
      status.classList.toggle('ls-error', error);
      deepTube?.status(text, error);
      news?.status?.(text, error);
      breddit?.status?.(text, error);
      dlchat?.status?.(text, error);
    }

    function send(action, fields, onSuccess, onFailure, reading = false) {
      if (disposed || flight) return;
      const request = ++sequence;
      const timer = setTimeout(() => receive(request, { ok: false, error: 'timeout' }),
        nativeActions.includes(action) ? 5 * 60 * 1000 : action === 'external' ? 180000 : 8000);
      flight = { request, timer, onSuccess, onFailure, reading };
      if (!trading && !playing) statusText(reading ? t.loading : t.working);
      controls();
      sink.src = 'web-site.' + encode({ request, site: site.id, action, ...fields });
    }

    function sendReach(posts, done) {
      const now = performance.now();
      if (disposed || flight || reachFlight || now < nextTwinkerReach) return false;
      nextTwinkerReach = now + 5500;
      if (!reachBridge) {
        reachBridge = node(root, 'iframe', 'ls-bridge');
        reachBridge.title = 'Lagoon OS';
        reachBridge.hidden = true;
      }
      const request = ++sequence;
      const timer = setTimeout(() => receive(request, null), 8000);
      reachFlight = { request, timer, done };
      reachBridge.src = 'web-site.' + encode({ request, site: site.id, action: 'reach', posts });
      return true;
    }

    function receive(request, response) {
      if (!disposed && reachFlight?.request === request) {
        const { timer, done } = reachFlight;
        clearTimeout(timer);
        reachFlight = null;
        done(response?.ok === true);
        return;
      }
      if (disposed || flight?.request !== request) return;
      const { onSuccess, onFailure } = flight;
      clearFlight();
      if (response?.ok === true) {
        statusText('');
        onSuccess(response);
      } else {
        if (!trading && !playing) statusText(dlchat?.error?.(response?.error) || breddit?.error?.(response?.error) || news?.error?.(response?.error) || deepTube?.error(response?.error) || (Object.hasOwn(t.errors, response?.error) ? t.errors[response.error] : t.failed), true);
        onFailure?.(response);
      }
      controls();
      scheduleRefresh();
    }

    function load(older = false) {
      if (flight || disposed) return;
      clearTimeout(refreshTimer);
      refreshTimer = null;
      refreshQueued = false;
      const cursor = older ? before : 0;
      const [action, fields] = (dlchat || breddit || news || deepTube || social)?.request() ?? [admin ? panel : 'page', {}];
      const readFields = cursor ? { ...fields, before: cursor } : fields;
      if (cursor && social && action === 'page' && data?.organic_count) readFields.after = data.organic_count;
      send(action, readFields, response => {
        const page = Array.isArray(response.rows) ? response.rows : [];
        data = older && data ? { ...response, pinned: data.pinned, pins: data.pins, focused: data.focused, banner: data.banner } : response;
        if (social && Number.isInteger(data.unread)) setBadge(data.unread);
        if (deepTube && Number.isInteger(data.unread)) setDeepTubeBadge(data.unread);
        rows = older ? rows.concat(page) : page;
        before = (dlchat || breddit || social) && Number.isSafeInteger(response.next) ? response.next :
          page.length === pageSize ? page.at(-1).cursor ?? page.at(-1).id : 0;
        render();
      }, response => {
        if ((deepTube || news || breddit) && ['not_found', 'forbidden'].includes(response?.error)) {
          data = { unavailable: true };
          rows = [];
          before = 0;
          render();
          return;
        }
        if (!data) {
          render();
          button(content, t.retry, 'retry', () => load());
        }
      }, true);
    }

    function currentSessionId() {
      return data?.sessions?.find(session => session.current)?.id;
    }

    function refresh(preserveDraft = false) {
      if (disposed) return;
      breddit?.invalidate?.(preserveDraft);
      dlchat?.invalidate?.(preserveDraft);
      if (news && preserveDraft && route?.view === 'draft') return;
      if (deepTube && preserveDraft) {
        refreshQueued = true;
        scheduleRefresh();
        return;
      }
      if (!preserveDraft) savedDraft = null;
      else if (postInput && data?.account_id && data.login) {
        const session = currentSessionId();
        if (session) savedDraft = { text: postInput.value, photos: social.photos(),
          login: data.login, account: data.account_id, session };
      }
      social?.close();
      activeDialog?.close();
      media?.reset();
      refreshQueued = true;
      if (flight?.reading) clearFlight();
      if (data) {
        data = null;
        rows = [];
        before = 0;
        render();
      }
      scheduleRefresh();
    }

    function scheduleRefresh() {
      if (!refreshQueued || refreshTimer !== null || flight) return;
      refreshTimer = setTimeout(() => {
        refreshTimer = null;
        if (flight || disposed) return;
        load();
      }, 100);
    }

    function mutate(action, fields, success) {
      send(action, fields, response => {
        if (twinker && action === 'logout') setBadge(0);
        if (deepTube && action === 'logout') setDeepTubeBadge(0);
        if (dlchat && action === 'logout') setDLChatBadge(0);
        if (success) success(response);
        else if (deepTube) load();
        else refresh();
      });
    }

    function time(parent, value) {
      const date = new Date(value * 1000);
      if (!Number.isFinite(date.getTime()) || !value) return;
      node(parent, 'time', 'ls-meta', dateFormat.format(date)).dateTime = date.toISOString();
    }

    function form(parent, label, action, submit, options = {}) {
      parent.querySelector('.ls-form-inline')?.remove();
      const element = node(parent, 'form', options.inline ? 'ls-form ls-form-inline' : 'ls-form');
      if (options.heading) node(element, 'strong', '', options.heading);
      let text, target, minutes;
      if (options.ban) {
        const targetLabel = node(element, 'label', 'ls-field', t.target);
        target = node(targetLabel, 'select');
        node(target, 'option', '', t.account).value = 'account';
        node(target, 'option', '', t.player).value = 'player';
        const duration = node(element, 'label', 'ls-field', t.duration);
        minutes = node(duration, 'input');
        minutes.type = 'number';
        minutes.min = '0';
        minutes.max = String(limitMinutes);
        minutes.value = '0';
      }
      if (label) {
        const field = node(element, 'label', 'ls-field', label);
        text = node(field, 'textarea');
        text.dir = 'auto';
        text.rows = options.inline ? 2 : 3;
        // HTML counts UTF-16 code units, so the scalar limit is checked below.
        text.maxLength = textLimit * 2;
        text.value = options.value ?? '';
        const counter = node(element, 'small', 'ls-counter', '0 / ' + textLimit);
        function updateCounter() {
          const length = textLength(text.value.trim());
          counter.textContent = Number.isFinite(length) ? length + ' / ' + textLimit : t.limit;
          counter.classList.toggle('ls-over-limit', length > textLimit);
        }
        text.addEventListener('input', updateCounter);
        updateCounter();
      }
      const message = node(element, 'p', 'ls-form-error');
      message.setAttribute('role', 'alert');
      const actions = node(element, 'div', 'ls-actions');
      const confirm = button(actions, submit, 'submit-' + action, null, { submit: true, primary: true });
      if (options.inline) button(actions, t.cancel, 'cancel', () => {
        element.remove();
        options.onCancel?.();
      });
      element.addEventListener('submit', event => {
        event.preventDefault();
        if (flight) return;
        const fields = { ...options.fields };
        if (options.id !== undefined) fields.id = options.id;
        if (text) {
          const value = text.value.trim();
          if (!value || textLength(value) > textLimit) {
            message.textContent = t.limit;
            text.focus();
            return;
          }
          fields.text = value;
        }
        if (minutes) {
          const value = minutes.valueAsNumber;
          if (!Number.isInteger(value) || value < 0 || value > limitMinutes) {
            message.textContent = t.durationError;
            minutes.focus();
            return;
          }
          fields.target = target.value;
          fields.minutes = value;
        }
        message.textContent = '';
        mutate(action, fields, options.onSuccess);
      });
      if (options.inline) (text || confirm).focus();
      return text;
    }

    function playerAccount(parent, compact = false) {
      const account = node(parent, 'section', 'ls-account');
      const signedIn = !!data.login;
      node(account, 'h2', '', signedIn ? t.profile(data.login) : t.guest);
      const actions = node(account, 'div', 'ls-actions');
      if (signedIn && compact) {
        button(actions, t.sessions, 'sessions', () => navigate({ view: 'settings' }));
        return;
      }
      if (signedIn) {
        button(actions, t.logout, 'logout', () => mutate('logout', {}));
        node(account, 'h3', '', t.sessions);
        if (!data.sessions?.length) node(account, 'p', '', t.noSessions);
        for (const session of data.sessions || []) {
          const item = node(account, 'div', 'ls-session');
          const name = node(item, 'span', '', session.current ? t.current : session.device || t.device);
          if (session.remember) node(name, 'small', 'ls-meta ls-remember', t.remembered);
          if (!session.current && data.can_revoke === true)
            button(item, t.revoke, 'revoke', () => mutate('revoke', { id: session.id }));
        }
      } else {
        for (const action of nativeActions)
          button(actions, t[action], action, () => mutate(action, {}), { primary: action === 'login', disabled: !data.secure });
        if (!data.secure) node(account, 'p', 'ls-form-error', t.unprotected);
      }
    }

    function entry(list, name, created) {
      const item = node(list, 'article', 'ls-entry');
      const heading = node(item, 'header', 'ls-entry-heading');
      node(heading, 'strong', '', name);
      time(heading, created);
      return { item, heading };
    }

    function entryText(item, text) {
      node(item, 'p', 'ls-entry-text', text).dir = 'auto';
    }

    function adminPhoto(parent, fields, label) {
      const tile = button(parent, label, 'preview-photo', () => {
        activeDialog?.close();
        const dialog = activeDialog = node(root, 'dialog', 'tw-dialog');
        const heading = node(dialog, 'header', 'ls-entry-heading');
        node(heading, 'h2', '', label);
        button(heading, t.close, 'close-media', () => dialog.close());
        const img = node(dialog, 'img', 'tw-admin-full');
        img.alt = label;
        dialog.addEventListener('close', () => {
          dialog.remove();
          if (activeDialog === dialog) activeDialog = null;
        }, { once: true });
        dialog.showModal();
        media.add(dialog, { ...fields, preview: false }, (url, credits) => {
          if (url) window.lagoonPresentArtwork(img, url, credits);
          else node(dialog, 'p', '', t.mediaError);
        }, true);
      });
      tile.className = 'tw-photo';
      tile.setAttribute('aria-label', label);
      const img = node(tile, 'img');
      img.alt = label;
      img.hidden = true;
      media.add(tile, { ...fields, preview: true }, (url, credits) => {
        if (!url) return;
        window.lagoonPresentArtwork(img, url, credits);
        img.hidden = false;
        if (tile.firstChild?.nodeType === Node.TEXT_NODE) tile.firstChild.remove();
      });
    }

    function adminAttachments(item, row) {
      const profile = panel === 'profiles' || panel === 'cases' && row.kind === 'profile';
      const post = panel === 'posts' || panel === 'reports';
      if (profile && (row.avatar || row.cover)) {
        const grid = node(item, 'div', 'tw-photos');
        const id = panel === 'cases' ? row.item_id : row.id;
        for (const target of ['avatar', 'cover']) if (row[target])
          adminPhoto(grid, { target, id }, t[target]);
      } else if (post && row.photos > 0) {
        const grid = node(item, 'div', 'tw-photos');
        for (let slot = 0; slot < Math.min(row.photos, 4); slot++)
          adminPhoto(grid, { target: 'post', id: panel === 'reports' ? row.post_id : row.id, slot },
            t.attachment + ' ' + (slot + 1));
      }
    }

    function adminEntry(list, row) {
      const host = sites.find(site => site.id === row.site)?.host;
      if (panel === 'journal') {
        const { item } = entry(list, row.action + (host ? ' · ' + host : ''), row.at);
        const references = [row.actor, row.account_id ? t.accountId(row.account_id) : '',
          row.item_id ? t.itemId(row.item_id) : ''].filter(Boolean);
        node(item, 'p', 'ls-meta', references.join(' · '));
        if (row.details) entryText(item, row.details);
        return;
      }

      const title = panel === 'bans' ? row.subject : (row.display || row.login);
      const { item, heading } = entry(list, title, row.created);
      const states = {
        posts: row.deleted ? t.deleted : row.hidden ? t.hidden : t.visible,
        profiles: row.hidden ? t.hidden : row.retired ? t.retired : t.visible,
        comments: row.deleted ? t.deleted : row.hidden ? t.hidden : t.visible,
        reports: row.resolved ? t.resolved : t.unresolved,
        cases: row.resolved ? t.resolved : t.unresolved,
        bans: row.active ? t.active : t.expired,
      };
      node(heading, 'span', 'ls-state', states[panel]);
      if (row.private) node(heading, 'span', 'ls-state', t.privateProfile);
      if (['posts', 'profiles', 'comments'].includes(panel)) {
        const actor = [row.actor_name, row.actor_uid].filter(Boolean).join(' · ');
        if (actor) node(item, 'p', 'ls-meta', t.author + ' · ' + actor);
        if (row.display) node(item, 'p', 'ls-meta', '@' + row.login);
        if (row.character) node(item, 'p', 'ls-meta', t.character + ' · ' + row.character);
        if (row.owner_uid) node(item, 'p', 'ls-meta', t.owner + ' · ' + row.owner_uid);
        if (row.post_id) node(item, 'p', 'ls-meta', t.postId(row.post_id));
      } else {
        if (row.post_id) node(item, 'p', 'ls-meta', t.postId(row.post_id));
        if (panel === 'reports' || panel === 'cases') {
          const reporter = [row.actor_name, row.actor_uid].filter(Boolean).join(' · ');
          if (reporter) node(item, 'p', 'ls-meta', t.reporter + ' · ' + reporter);
          if (row.item_id) node(item, 'p', 'ls-meta', [row.kind === 'profile' ? t.profileItem : t.commentItem,
            t.itemId(row.item_id), row.item_login ? '@' + row.item_login : ''].filter(Boolean).join(' · '));
          if (row.post_text || row.item_text) node(item, 'blockquote', '', row.post_text || row.item_text).dir = 'auto';
        } else {
          const target = row.target === 'player' ? t.player : t.account;
          const expires = row.expires ? t.expires + ' ' + dateFormat.format(new Date(row.expires * 1000)) : t.forever;
          node(item, 'p', 'ls-meta', target + ' · ' + expires);
          if (row.item_id) node(item, 'p', 'ls-meta', t.itemId(row.item_id));
        }
      }
      entryText(item, row.bio ?? row.text);
      if (row.resolution) entryText(item, row.resolution);
      adminAttachments(item, row);

      const actions = node(item, 'div', 'ls-actions');
      function moderationAction(action) {
        button(actions, t[action], action, () => form(item, t.reason, action, t.confirm, {
          inline: true, id: row.id, heading: t[action], ban: action.startsWith('ban'),
        }));
      }
      if (panel === 'posts') {
        if (!row.deleted) moderationAction(row.hidden ? 'restore' : 'hide');
        moderationAction('ban');
      }
      if (panel === 'profiles') {
        moderationAction(row.hidden ? 'restore_profile' : 'hide_profile');
        moderationAction('ban_profile');
      }
      if (panel === 'comments') {
        if (!row.deleted) moderationAction(row.hidden ? 'restore_comment' : 'hide_comment');
        moderationAction('ban_comment');
      }
      if (panel === 'reports' && !row.resolved) moderationAction('resolve');
      if (panel === 'cases' && !row.resolved) moderationAction('resolve_case');
      if (panel === 'bans' && row.active) moderationAction('unban');
    }

    function render() {
      postInput = null;
      if (news || breddit || dlchat) {
        if ((breddit || dlchat) && !data) content.replaceChildren();
        (news || breddit || dlchat).render(content, data, rows, before, () => load(true));
        media?.prune();
        return;
      }
      if (deepTube) {
        deepTube.render(content, data, rows, before, () => load(true));
        return;
      }
      content.replaceChildren();
      media?.prune();
      if (social) {
        const draft = data && savedDraft && savedDraft.login === data.login && savedDraft.account === data.account_id &&
          savedDraft.session === currentSessionId() ? savedDraft : null;
        postInput = social.render(content, data, rows, before, draft, unreadCount, () => load(true));
        if (data) savedDraft = null;
        return;
      }
      if (admin) {
        if (!twinker) {
          node(content, 'p', '', t.adminUnavailable);
          return;
        }
        node(content, 'h2', '', t.moderation);
        const panels = node(content, 'nav', 'ls-panels');
        panels.setAttribute('aria-label', t.moderation);
        for (const name of window.lagoonTwinker.moderation) {
          const choice = button(panels, t[name], name, () => navigate({ view: 'moderate', category: name }));
          choice.setAttribute('aria-pressed', String(panel === name));
        }
      }
      if (!data) return;
      if (!admin) playerAccount(content);
      if (!twinker) {
        node(content, 'p', '', t.unavailable);
        return;
      }
      const list = node(content, 'section', 'ls-stream');
      list.setAttribute('aria-label', admin ? t[panel] : t.posts);
      if (!rows.length) node(list, 'p', 'ls-empty', admin ? t.noRows : t.empty);
      for (const row of rows) adminEntry(list, row);
      if (before) button(content, t.more, 'more', () => load(true));
    }

    const view = {
      receive,
      badge: count => social?.badge(count),
      deepTubeBadge: count => deepTube?.badge(count),
      pause() { social?.pause(); deepTube?.pause(); arcade?.pause(); },
      arcadeBlur: () => arcade?.pause(),
      arcadeFrame: frame => arcade?.frame(frame),
      flush: () => news?.flush?.(),
      saved: () => news?.saved?.() ?? true,
      waitForDraft(move) {
        if (news?.saved?.() !== false) return false;
        news.leave(move);
        return true;
      },
      invalidate(event) {
        if (event?.site === site.id) {
          if (trade) {
            clearFlight();
            controls();
            trade.revoked();
            return;
          }
          if (dlchat && !admin && event.content === true) {
            dlchat.updated(event);
            return;
          }
          if (dlchat && event.content !== true) {
            clearFlight();
            setDLChatBadge(0);
          }
          if (breddit && event.content === true && event.thread > 0) {
            breddit.updated?.(event);
            return;
          }
          if (breddit && event.content !== true) clearFlight();
          if (event.content !== true && news) {
            clearFlight();
            news.revoke?.();
          }
          if (twinker && event.content !== true) {
            setBadge(0);
            social?.resetReach();
          }
          if (deepTube && event.content !== true) setDeepTubeBadge(0);
          refresh(event.content === true);
        }
      },
      dispose() {
        news?.flush?.();
        news?.dispose();
        breddit?.dispose?.();
        dlchat?.dispose?.();
        trade?.dispose();
        arcade?.dispose();
        stopActivity?.();
        disposed = true;
        clearFlight();
        clearTimeout(reachFlight?.timer);
        reachFlight = null;
        reachBridge?.remove();
        clearTimeout(refreshTimer);
        activeDialog?.close();
        social?.close();
        social?.dispose();
        deepTube?.dispose();
        media?.reset();
        if (currentView === view) currentView = null;
      },
    };
    currentView = view;
    let stopActivity;
    if (arcade) {
      status.hidden = true;
      arcade.load();
    } else if (trade) {
      // Only actual input on the terminal extends an unlocked session.
      // No keys, form contents or credentials are sent in the activity signal.
      if (!admin) {
        let next = 0;
        const activity = event => {
          if (!event.isTrusted || performance.now() < next) return;
          next = performance.now() + 10000;
          window.lagoonBrowser.tradeActivity();
        };
        const events = ['keydown', 'pointerdown', 'wheel'];
        for (const event of events) root.addEventListener(event, activity, { passive: true });
        stopActivity = () => {
          for (const event of events) root.removeEventListener(event, activity);
        };
      }
      trade.start(content);
    } else {
      render();
      load();
    }
    return view;
  }

  function setBadge(count) {
    unreadCount = Number.isSafeInteger(count) && count > 0 ? count : 0;
    window.lagoonDesktop?.twinkerBadge(unreadCount);
    currentView?.badge(unreadCount);
  }

  function setDeepTubeBadge(count) {
    const value = Number.isSafeInteger(count) && count > 0 ? count : 0;
    window.lagoonDesktop?.deepTubeBadge(value);
    currentView?.deepTubeBadge(value);
  }

  function setDLChatBadge(count, chat = 0, preview = null) {
    const value = Number.isSafeInteger(count) && count > 0 ? count : 0;
    window.lagoonDesktop?.dlChatBadge(value, chat, preview);
  }

  window.lagoonSites = {
    arcadeBlur() { currentView?.arcadeBlur?.(); },
    arcadeFrame(frame) { currentView?.arcadeFrame?.(frame); },
    dlChatBadge: setDLChatBadge,
    guestRequest: () => ++sequence, encode,
    sites, mount, badge: setBadge, deepTubeBadge: setDeepTubeBadge,
    // Use the same cancellable, game-only bridge as article reads. The browser
    // audit records search.dl, never the terms, and stale responses are ignored.
    searchNews(container, query, receive) {
      const request = ++sequence;
      const sink = node(container, 'iframe', 'ls-bridge');
      sink.hidden = true;
      const view = {
        receive(id, result) {
          if (id !== request || currentView !== view) return;
          view.dispose();
          if (result?.ok && Array.isArray(result.rows)) receive(result.rows);
        },
        dispose() {
          clearTimeout(timer);
          sink.remove();
          if (currentView === view) currentView = null;
        },
        invalidate() {}, pause() {}, badge() {}, deepTubeBadge() {},
      };
      const timer = setTimeout(() => view.dispose(), 8000);
      currentView = view;
      sink.src = 'web-site.' + encode({ request, site: 16, action: 'search', target: 'web', query });
      return view;
    },
    image(request, transfer) {
      photoLoader?.receive(request, transfer);
    },
    reply(request, response) {
      if (request === 0 && response?.site === 12) window.lagoonDesktopWidgets?.invalidateTwinker();
      if (request === 0 && response?.drive_desktop) {
        window.lagoonDesktopWidgets?.initial(response.drive_desktop);
        return;
      }
      if (request === 0 && response?.drive_reset) {
        window.lagoonDrive?.reset(true);
        window.lagoonDesktopWidgets?.reset();
        return;
      }
      if (window.lagoonPlus?.receive(request, response)) return;
      if (window.lagoonGuestSites?.receive(request, response)) return;
      if (request === 0) currentView?.invalidate(response);
      else currentView?.receive(request, response);
    },
  };
})();
