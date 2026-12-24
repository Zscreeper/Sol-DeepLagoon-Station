(() => {
  'use strict';

  const views = ['following', 'search', 'notifications', 'requests', 'settings', 'edit', 'drafts', 'scheduled', 'editorial', 'editors'];
  const moderation = ['posts', 'profiles', 'comments', 'reports', 'cases', 'bans', 'journal'];
  const reactions = [
    ['heart', '❤️'], ['laugh', '😄'], ['wow', '😮'], ['sad', '😢'], ['angry', '😠'], ['fire', '🔥'],
  ];
  const icons = {
    feather: 'M3 21l8-8m-4 4c-2-4 4-12 13-13 0 8-7 14-13 13zm4-4h5',
    home: 'm3 11 9-7 9 7M5 10v10h5v-6h4v6h5V10',
    group: 'M3 20v-1a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v1m2-5h1a4 4 0 0 1 4 4v1M6 8a3 3 0 1 0 6 0 3 3 0 0 0-6 0m9 3a3 3 0 1 0 0-6',
    search: 'm16 16 4 4M5 11a6 6 0 1 0 12 0 6 6 0 0 0-12 0',
    bell: 'M5 16h14l-2-3V9a5 5 0 0 0-10 0v4zm5 3a2 2 0 0 0 4 0',
    user: 'M4 20v-1a5 5 0 0 1 5-5h6a5 5 0 0 1 5 5v1M8 7a4 4 0 1 0 8 0 4 4 0 0 0-8 0',
    reply: 'M4 4h16v13H9l-5 4zm4 5h8m-8 4h5',
    photo: 'M3 4h18v16H3zm0 12 5-4 4 4 3-3 6 5M15 8h.01',
  };
  const words = {
    ru: {
      route: { all: 'Лента', following: 'Подписки', search: 'Поиск', notifications: 'Уведомления', profile: 'Профиль',
        settings: 'Аккаунт', requests: 'Заявки', edit: 'Редактировать профиль', followers: 'Подписчики',
        follows: 'Подписки', post: 'Публикация', reactors: 'Реакции' },
      browse: 'Найти профиль', query: 'Имя или логин', noPeople: 'Профили не найдены.', noList: 'Список пуст.',
      noNotices: 'Уведомлений пока нет.', markRead: 'Отметить прочитанными', private: 'Закрытый профиль',
      privateHint: 'Отправьте заявку, чтобы видеть публикации.', follow: 'Подписаться', request: 'Запросить подписку',
      unfollow: 'Отписаться', pending: 'Отменить заявку', approve: 'Принять', decline: 'Отклонить', remove: 'Удалить подписчика',
      edit: 'Редактировать профиль', display: 'Отображаемое имя', bio: 'О себе', save: 'Сохранить профиль',
      privateOn: 'Закрыть профиль', privateOff: 'Открыть профиль', joined: 'Дата регистрации', avatar: 'Аватар', cover: 'Обложка',
      chooseImage: 'Выбрать снимок', removeImage: 'Убрать снимок', holdImage: 'Оставить текущий', images: 'Снимки',
      noImages: 'На устройстве и подключённой камере нет снимков.', galleryDevice: 'Устройство', galleryCamera: 'Камера',
      selection: 'Выбрано', addPhoto: 'Прикрепить снимки', photo: 'Снимок', photoError: 'Не удалось открыть снимок', close: 'Закрыть',
      placeholder: 'Что происходит?', noFollowing: 'В ленте подписок пока нет публикаций.',
      comments: 'Комментарии', comment: 'Комментировать', noComments: 'Комментариев пока нет.',
      commentText: 'Комментарий', reply: 'Ответить', replyTo: login => 'Ответ для @' + login,
      deleted: 'Комментарий удалён', deleteComment: 'Удалить комментарий?', reportComment: 'Пожаловаться на комментарий',
      reportProfile: 'Пожаловаться на профиль', pin: 'Закрепить', unpin: 'Открепить', pinned: 'Закреплено',
      horizontal: 'По горизонтали', vertical: 'По вертикали', zoom: 'Масштаб',
      reactions: ['Нравится', 'Смешно', 'Удивление', 'Грусть', 'Злость', 'Огонь'],
      notice: {
        follow: 'подписался на вас', request: 'запросил подписку', approved: 'принял вашу заявку',
        comment: 'прокомментировал вашу публикацию', reply: 'ответил на ваш комментарий', reaction: 'оставил реакцию',
      },
      also: n => 'и ещё ' + n, goToPost: 'Открыть публикацию',
    },
    en: {
      route: { all: 'Feed', following: 'Following', search: 'Search', notifications: 'Notifications', profile: 'Profile',
        settings: 'Account', requests: 'Requests', edit: 'Edit profile', followers: 'Followers',
        follows: 'Following', post: 'Post', reactors: 'Reactions' },
      browse: 'Find a profile', query: 'Display name or login', noPeople: 'No profiles found.', noList: 'Nothing here yet.',
      noNotices: 'No notifications yet.', markRead: 'Mark as read', private: 'Private profile',
      privateHint: 'Send a follow request to see these posts.', follow: 'Follow', request: 'Request to follow',
      unfollow: 'Unfollow', pending: 'Cancel request', approve: 'Approve', decline: 'Decline', remove: 'Remove follower',
      edit: 'Edit profile', display: 'Display name', bio: 'Bio', save: 'Save profile',
      privateOn: 'Make profile private', privateOff: 'Make profile public', joined: 'Joined', avatar: 'Avatar', cover: 'Cover',
      chooseImage: 'Choose a photo', removeImage: 'Remove photo', holdImage: 'Keep current photo', images: 'Photos',
      noImages: 'There are no photos on this device or the connected camera.', galleryDevice: 'Device', galleryCamera: 'Camera',
      selection: 'Selected', addPhoto: 'Attach photos', photo: 'Photo', photoError: 'The photo could not be opened', close: 'Close',
      placeholder: 'What’s happening?', noFollowing: 'No posts from accounts you follow yet.',
      comments: 'Comments', comment: 'Comment', noComments: 'No comments yet.',
      commentText: 'Comment', reply: 'Reply', replyTo: login => 'Replying to @' + login,
      deleted: 'Comment deleted', deleteComment: 'Delete this comment?', reportComment: 'Report comment',
      reportProfile: 'Report profile', pin: 'Pin', unpin: 'Unpin', pinned: 'Pinned',
      horizontal: 'Horizontal position', vertical: 'Vertical position', zoom: 'Zoom',
      reactions: ['Like', 'Laugh', 'Surprise', 'Sad', 'Angry', 'Fire'],
      notice: {
        follow: 'followed you', request: 'requested to follow you', approved: 'approved your follow request',
        comment: 'commented on your post', reply: 'replied to your comment', reaction: 'reacted',
      },
      also: n => 'and ' + n + ' more', goToPost: 'Open post',
    },
  };

  function parse(pathname, query) {
    const sub = pathname.replace(/^\/|\/$/g, '');
    const params = new URLSearchParams(query);
    if (!sub && !query) return { view: 'all' };
    if (views.includes(sub) && (!query || sub === 'search' && params.size === 1 && params.has('q')))
      return { view: sub, query: (params.get('q') || '').slice(0, 120) };
    if (!query && sub.startsWith('moderation/') && moderation.includes(sub.slice(11)))
      return { view: 'moderate', category: sub.slice(11) };
    const fields = sub.match(/^(profile|post|comment)\/(me|[1-9]\d*)(?:\/(followers|following|reactions))?$/);
    if (!fields) return null;
    const [, type, key, tail] = fields;
    if (key === 'me' && type !== 'profile') return null;
    const id = key === 'me' ? 0 : Number(key);
    if (!Number.isSafeInteger(id)) return null;
    if (type === 'profile' && !query && tail !== 'reactions')
      return { view: tail === 'following' ? 'follows' : tail || 'profile', id };
    if (type !== 'profile' && tail === 'reactions' && !query) return { view: 'reactors', id, target: type };
    if (type === 'post' && !tail && (!query || params.size === 1 && params.has('comment'))) {
      const focus = Number(params.get('comment'));
      return Number.isSafeInteger(focus) && focus >= 0 ? { view: 'post', id, focus } : null;
    }
    return null;
  }

  function path(route) {
    if (!route || route.view === 'all') return '';
    const { view, id, query, target, focus } = route;
    if (view === 'search') return '/search' + (query ? '?q=' + encodeURIComponent(query) : '');
    if (view === 'post') return '/post/' + id + (focus ? '?comment=' + focus : '');
    if (view === 'reactors') return '/' + target + '/' + id + '/reactions';
    if (view === 'moderate') return '/moderation/' + route.category;
    if (view === 'profile' || view === 'followers' || view === 'follows')
      return '/profile/' + (id || 'me') + (view === 'profile' ? '' : view === 'follows' ? '/following' : '/followers');
    return '/' + view;
  }

  function shape(route) {
    switch (route.view) {
      case 'all': case 'following': return ['page', { target: route.view }];
      case 'search': return route.query ? ['search', { query: route.query }] : ['page', {}];
      case 'profile': case 'followers': return [route.view, { id: route.id || 0 }];
      case 'follows': return ['following', { id: route.id || 0 }];
      case 'edit': return ['profile', { id: 0 }];
      case 'drafts': case 'scheduled': return ['work', { target: route.view }];
      case 'editorial': return ['editor_profiles', {}];
      case 'editors': return ['editors', {}];
      case 'post': return ['thread', { id: route.id, reply_id: route.focus || 0 }];
      case 'reactors': return ['reactors', { id: route.id, target: route.target }];
      case 'settings': return ['page', {}];
      default: return [route.view, {}];
    }
  }

  function icon(parent, name) {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    svg.setAttribute('fill', 'none');
    svg.setAttribute('stroke', 'currentColor');
    svg.setAttribute('stroke-width', '1.65');
    svg.setAttribute('stroke-linecap', 'round');
    svg.setAttribute('stroke-linejoin', 'round');
    const line = document.createElementNS(ns, 'path');
    line.setAttribute('d', icons[name]);
    svg.append(line);
    parent.append(svg);
  }

  function createMedia(root, node, nextRequest, encode) {
    const sink = node(root, 'iframe', 'ls-bridge');
    sink.title = 'Twinker';
    sink.hidden = true;
    const waiting = new Map();
    const queue = [];
    const urls = new Map();
    const retries = new Set();
    let flight = null;
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue;
        observer.unobserve(entry.target);
        const job = waiting.get(entry.target);
        waiting.delete(entry.target);
        if (job) queue.push(job);
      }
      pump();
    }, { rootMargin: '100px 0px' });

    function pump() {
      if (flight) return;
      while (queue.length) {
        const job = queue.shift();
        if (!job.element.isConnected) continue;
        const cached = urls.get(job.key);
        if (cached) {
          job.onResult(cached.url, cached.credits);
          continue;
        }
        const request = nextRequest();
        const timer = setTimeout(() => finish(request, null), 12000);
        flight = { ...job, request, timer, xhr: null };
        sink.src = 'web-site.' + encode({ request, site: 12, action: 'image', ...job.fields });
        return;
      }
    }

    function finish(request, blob) {
      if (flight?.request !== request) return;
      const job = flight;
      clearTimeout(job.timer);
      flight = null;
      if (!blob) job.xhr?.abort();
      if (!job.cancelled && job.element.isConnected) {
        if (!blob && job.attempt === 0) {
          const retry = setTimeout(() => {
            retries.delete(retry);
            queue.push({ ...job, attempt: 1 });
            pump();
          }, 450);
          retries.add(retry);
          pump();
          return;
        }
        const credits = blob && window.lagoonReadArtwork(blob);
        const url = blob ? URL.createObjectURL(blob) : '';
        if (url) {
          if (urls.size >= 80) {
            const first = urls.keys().next().value;
            URL.revokeObjectURL(urls.get(first).url);
            urls.delete(first);
          }
          urls.set(job.key, { url, credits });
        }
        job.onResult(url, credits);
      }
      pump();
    }

    return {
      add(element, fields, onResult, eager = false) {
        const job = { element, fields, onResult, key: JSON.stringify(fields), attempt: 0 };
        if (eager) {
          queue.unshift(job);
          pump();
        } else {
          waiting.set(element, job);
          observer.observe(element);
        }
      },
      receive(request, transfer) {
        if (flight?.request !== request || flight.xhr) return;
        if (flight.cancelled || !Number.isSafeInteger(transfer) || transfer <= 0) {
          finish(request, null);
          return;
        }
        const xhr = flight.xhr = new XMLHttpRequest();
        xhr.open('GET', 'site-image?id=' + transfer);
        xhr.responseType = 'blob';
        xhr.onload = () => finish(request, xhr.status === 200 && xhr.response?.size ? xhr.response : null);
        xhr.onerror = () => finish(request, null);
        xhr.send();
      },
      prune() {
        for (const element of waiting.keys()) {
          if (element.isConnected) continue;
          observer.unobserve(element);
          waiting.delete(element);
        }
      },
      reset() {
        observer.disconnect();
        waiting.clear();
        queue.length = 0;
        for (const retry of retries) clearTimeout(retry);
        retries.clear();
        if (flight && !flight.cancelled) {
          flight.cancelled = true;
          if (flight.xhr) finish(flight.request, null);
          else {
            // A transfer already granted by the game can outlive this view.
            // Let its callback release the queue, with a bound for an outage.
            const request = flight.request;
            clearTimeout(flight.timer);
            flight.timer = setTimeout(() => finish(request, null), 1500);
          }
        }
        for (const entry of urls.values()) URL.revokeObjectURL(entry.url);
        urls.clear();
      },
    };
  }

  function watchReach(root, send) {
    const dwell = 1000;
    const interval = 250;
    const maxPending = 64;
    const batchSize = 16;
    const candidates = new Map();
    const pending = new Set();
    const sent = new Set();
    let timer = null;
    let generation = 0;
    let lastSample = 0;
    let flushAt = Infinity;
    const frame = root.closest('.lb-page');
    const windowFrame = root.closest('.os-window');
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        const element = entry.target;
        if (entry.isIntersecting && root.contains(element)) {
          if (!candidates.has(element)) candidates.set(element, 0);
        } else {
          candidates.delete(element);
        }
      }
      schedule();
    });

    function schedule() {
      if (timer === null && (candidates.size || pending.size)) timer = setTimeout(sample, interval);
    }

    function unobscured(element, area) {
      const rect = element.getBoundingClientRect();
      const left = Math.max(0, area.left, rect.left);
      const right = Math.min(innerWidth, area.right, rect.right);
      const top = Math.max(0, area.top, rect.top);
      const bottom = Math.min(innerHeight, area.bottom, rect.bottom);
      return right - left >= Math.min(rect.width, area.width) / 2 &&
        bottom - top >= Math.min(rect.height, area.height) / 2 && right > left && bottom > top &&
        element.contains(document.elementFromPoint((left + right) / 2, (top + bottom) / 2));
    }

    function pause() {
      lastSample = 0;
      for (const element of candidates.keys()) candidates.set(element, 0);
    }

    function sample() {
      timer = null;
      const now = performance.now();
      const front = !windowFrame || windowFrame.classList.contains('front');
      if (!front || document.visibilityState !== 'visible') {
        pause();
        schedule();
        return;
      }
      if (now - lastSample > 2 * interval) pause();
      lastSample = now;
      const area = frame?.getBoundingClientRect() ?? {
        left: 0, right: innerWidth, top: 0, bottom: innerHeight, width: innerWidth, height: innerHeight,
      };
      for (const [element, since] of candidates) {
        const id = Number(element.dataset.twReach);
        if (sent.has(id) || pending.has(id)) {
          observer.unobserve(element);
          candidates.delete(element);
          continue;
        }
        if (!unobscured(element, area)) {
          candidates.set(element, 0);
          continue;
        }
        if (since === 0) candidates.set(element, now);
        else if (now - since >= dwell && pending.size < maxPending) {
          if (!pending.size) flushAt = now + interval;
          pending.add(id);
          observer.unobserve(element);
          candidates.delete(element);
        }
      }
      if (pending.size && now >= flushAt) {
        const ids = [...pending].slice(0, batchSize);
        const current = generation;
        if (send(ids, ok => {
          if (current !== generation || !ok) return;
          for (const id of ids) {
            pending.delete(id);
            sent.add(id);
          }
          while (sent.size > 1024) sent.delete(sent.values().next().value);
        })) flushAt = now + 5500;
      }
      schedule();
    }

    function clear() {
      observer.disconnect();
      observer.takeRecords();
      candidates.clear();
    }

    function reset() {
      generation++;
      clear();
      clearTimeout(timer);
      timer = null;
      pending.clear();
      sent.clear();
      flushAt = Infinity;
    }

    document.addEventListener('visibilitychange', pause);
    return {
      observe(element, id) {
        if (!Number.isSafeInteger(id) || id <= 0 || sent.has(id) || pending.has(id)) return;
        element.dataset.twReach = String(id);
        observer.observe(element);
      },
      clear, pause, reset,
      close() {
        reset();
        document.removeEventListener('visibilitychange', pause);
      },
    };
  }

  function create(route, lang, ui) {
    const r = route || { view: 'all' };
    const w = words[lang];
    const editorial = lang === 'ru'
      ? { editorial: 'Редакции', editors: 'Редакторы', invite: 'Назначить', remove: 'Отозвать доступ', login: '@логин редактора', as: login => 'Публикация от @' + login }
      : { editorial: 'Editorial', editors: 'Editors', invite: 'Add editor', remove: 'Revoke access', login: 'Editor @handle', as: login => 'Post as @' + login };
    const extra = lang === 'ru'
      ? { drafts: 'Черновики', scheduled: 'Отложенные', draft: 'Сохранить черновик', schedule: 'Запланировать', publish: 'Опубликовать сейчас', edit: 'Редактировать', repost: 'Репост', original: 'Оригинал', promote: 'Продвинуть', banner: 'Заказать баннер', quote: (hours, price) => `Размещение на ${hours} ч за ${price} LC.`, ad: 'Реклама', analytics: 'Статистика', stats: ['Охват', 'Открытия', 'Комментарии', 'Реакции', 'Репосты'], style: 'Оформление', color: 'Цвет', frame: 'Рамка', theme: 'Тема', animation: 'Анимация', standard: 'Стандарт', failed: 'Публикация не отправлена' }
      : { drafts: 'Drafts', scheduled: 'Scheduled', draft: 'Save draft', schedule: 'Schedule', publish: 'Post now', edit: 'Edit', repost: 'Repost', original: 'Original post', promote: 'Promote', banner: 'Book a banner', quote: (hours, price) => `${hours} hours of placement for ${price} LC.`, ad: 'Advertisement', analytics: 'Analytics', stats: ['Reach', 'Opens', 'Comments', 'Reactions', 'Reposts'], style: 'Appearance', color: 'Color', frame: 'Frame', theme: 'Theme', animation: 'Animation', standard: 'Default', failed: 'Post could not be published' };
    const { node, button, time, form, mutate, request, navigate, media, root, account, t, textLength } = ui;
    const themeLabel = lang === 'ru' ? 'Свой цвет профиля' : 'Custom profile color';
    const audienceLabels = lang === 'ru'
      ? ['Видели в ленте', 'Видели в ленте и открыли'] : ['Seen in feed', 'Seen in feed and opened'];
    const reach = ui.sendReach && typeof IntersectionObserver === 'function' && ['all', 'following', 'profile'].includes(r.view)
      ? watchReach(root, ui.sendReach) : null;
    let activeDialog = null;
    let photoSelection = [];
    let badgeElement;
    let focusedComment = false;

    function control(parent, label, action, callback, options) {
      const item = button(parent, label, action, callback, options);
      if (!options?.primary) item.className = 'tw-action';
      return item;
    }

    function link(parent, label, dest, action = dest.view) {
      const element = button(parent, label, action, () => navigate(dest));
      element.className = 'tw-link';
      return element;
    }

    function modal(title, nested = false) {
      const previous = nested ? activeDialog : null;
      if (!nested) root.querySelectorAll('.tw-dialog[open]').forEach(item => item.close());
      const dialog = activeDialog = node(root, 'dialog', 'tw-dialog');
      const head = node(dialog, 'header', 'ls-entry-heading');
      node(head, 'h2', '', title);
      control(head, w.close, 'close-dialog', () => dialog.close());
      dialog.addEventListener('close', () => {
        dialog.remove();
        if (activeDialog === dialog) activeDialog = previous?.open ? previous : null;
        media.prune();
      }, { once: true });
      dialog.showModal();
      return dialog;
    }

    function image(host, fields, label, eager = false, callback) {
      const img = node(host, 'img');
      img.alt = label;
      img.hidden = true;
      media.add(host, fields, (url, credits) => {
        if (url) {
          window.lagoonPresentArtwork(img, url, credits);
          img.hidden = false;
        }
        callback?.(img, url);
      }, eager);
      return img;
    }

    function avatar(parent, who) {
      const tile = node(parent, 'span', 'tw-avatar', Array.from(who.display || who.login || '?')[0].toLocaleUpperCase(lang));
      tile.setAttribute('aria-hidden', 'true');
      if (who.avatar && who.version)
        image(tile, { id: who.version, target: 'avatar', preview: true }, '', false, (_, url) => {
          if (url && tile.firstChild?.nodeType === Node.TEXT_NODE) tile.firstChild.remove();
        });
      return tile;
    }

    function person(parent, author, withHandle = true) {
      const line = node(parent, 'div', 'tw-author');
      avatar(line, author);
      const name = node(line, 'div');
      const label = author.id ? link(name, author.display || author.login, { view: 'profile', id: author.id })
        : node(name, 'strong', '', author.display || author.login || '');
      if (author.name_color) label.dataset.nameColor = author.name_color;
      if (withHandle && author.login) node(name, 'small', '', '@' + author.login);
    }

    function badge(count) {
      if (!badgeElement) return;
      badgeElement.hidden = count <= 0;
      badgeElement.textContent = count > 99 ? '99+' : count || '';
    }

    function nav(parent, viewer, unread) {
      const mast = node(parent, 'header', 'tw-mast');
      const brand = node(mast, 'div', 'tw-brand');
      const mark = node(brand, 'span', 'tw-brand-mark');
      icon(mark, 'feather');
      node(brand, 'strong', '', 'Twinker');
      const bar = node(parent, 'nav', 'tw-nav');
      bar.setAttribute('aria-label', 'Twinker');
      function item(view, symbol, id) {
        const pressed = r.view === view && (!id || r.id === id);
        const b = button(bar, '', view, () => navigate({ view, id }));
        b.className = 'tw-nav-button';
        if (pressed) b.setAttribute('aria-current', 'page');
        icon(b, symbol);
        node(b, 'span', '', w.route[view] || editorial[view]);
        if (view === 'notifications') {
          badgeElement = node(b, 'span', 'tw-badge');
          badge(unread);
        }
      }
      badgeElement = null;
      item('all', 'home');
      if (viewer?.login) item('following', 'group');
      item('search', 'search');
      if (viewer?.login) {
        item('notifications', 'bell');
        item('profile', 'user', viewer.account_id);
        if (viewer.can_revoke) item('editorial', 'feather');
      }
      item('settings', 'user');
    }

    function authActions(parent, user) {
      if (!user || user.own) return;
      const label = user.following ? w.unfollow : user.pending ? w.pending : user.private ? w.request : w.follow;
      control(parent, label, user.following || user.pending ? 'unfollow' : 'follow',
        () => mutate(user.following || user.pending ? 'unfollow' : 'follow', { id: user.id }));
    }

    function photoList(parent, post) {
      if (!post.photos) return;
      const grid = node(parent, 'div', 'tw-photos');
      for (let slot = 0; slot < Math.min(4, post.photos); slot++) {
        const label = w.photo + ' ' + (slot + 1);
        const preview = button(grid, '', 'preview-photo', () => {
          const dialog = modal(label);
          const frame = node(dialog, 'div', 'tw-full-photo');
          image(frame, { target: 'post', id: post.id, slot, preview: false }, label, true, (_, url) => {
            if (!url) node(frame, 'p', '', w.photoError);
          });
        });
        preview.className = 'tw-photo';
        preview.setAttribute('aria-label', label);
        const hint = node(preview, 'span');
        icon(hint, 'photo');
        image(preview, { target: 'post', id: post.id, slot, preview: post.photos > 1 }, '', false, (_, url) => {
          if (url) hint.remove();
        });
      }
    }

    function reactionBar(parent, row, viewer, target) {
      const actions = node(parent, 'div', 'tw-actions');
      if (viewer.login) reactions.forEach(([code, glyph], index) => {
        const count = row.reactions?.[code] || 0;
        const b = control(actions, glyph + (count ? ' ' + count : ''), 'react-' + code,
          () => mutate('react', { id: row.id, target, reaction: row.reaction === code ? '' : code }));
        b.setAttribute('aria-label', w.reactions[index] + (count ? ' ' + count : ''));
        b.setAttribute('aria-pressed', String(row.reaction === code));
      });
      if (Object.values(row.reactions || {}).some(count => count > 0))
        link(actions, w.route.reactors, { view: 'reactors', id: row.id, target });
      return actions;
    }

    function post(parent, row, viewer, detail = false, pinned = false) {
      const item = node(parent, 'article', 'ls-entry tw-entry');
      if (!detail && !row.own) reach?.observe(item, row.id);
      const head = node(item, 'header', 'ls-entry-heading');
      const author = row.author || { login: row.login };
      person(head, author);
      time(head, row.created);
      if (pinned) node(head, 'span', 'ls-state', w.pinned);
      if (row.promoted) node(head, 'span', 'tw-ad', extra.ad);
      if (row.text) node(item, 'p', 'ls-entry-text', row.text).dir = 'auto';
      if (row.original_id) {
        const quote = node(item, 'blockquote', 'tw-original');
        link(quote, extra.original + ' · @' + row.original_login, { view: 'post', id: row.original_id });
        if (row.original_text) node(quote, 'p', 'ls-entry-text', row.original_text).dir = 'auto';
      }
      // A server-side association is required. Plain text never becomes a link.
      if (Number.isSafeInteger(row.news_id) && row.news_id > 0) {
        control(item, lang === 'ru' ? 'Читать в Caelestinus News' : 'Read in Caelestinus News', 'news-article',
          () => ui.navigateSite('news.dl', { view: 'article', id: row.news_id }));
      }
      photoList(item, row);
      const actions = reactionBar(item, row, viewer, 'post');
      if (!detail) {
        const comments = control(actions, w.comments + (row.comments ? ' ' + row.comments : ''), 'open-post',
          () => navigate({ view: 'post', id: row.id }));
        icon(comments, 'reply');
      }
      if (!viewer.login) return;
      if (row.shareable && !row.promoted) control(actions, extra.repost, 'repost', () => {
        const dialog = modal(extra.repost);
        const quote = node(dialog, 'textarea');
        quote.rows = 3;
        quote.maxLength = (viewer.capabilities?.text || 500) * 2;
        quote.setAttribute('aria-label', w.placeholder);
        control(dialog, extra.repost, 'submit-repost', () => request('repost', { id: row.id, text: quote.value.trim() }, () => {
          dialog.close();
          ui.refresh();
        }), { primary: true });
      });
      if (row.own) {
        const isPinned = row.pinned || pinned;
        control(actions, isPinned ? w.unpin : w.pin, 'pin', () => mutate(isPinned ? 'unpin' : 'pin', { id: row.id }));
        if (row.shareable && !row.promoted) {
          for (const [kind, label] of [['', extra.promote], ['banner', extra.banner]]) control(actions, label, kind || 'promote', () => {
            const nonce = Array.from(crypto.getRandomValues(new Uint8Array(16)), byte => byte.toString(16).padStart(2, '0')).join('');
            const fields = { id: row.id, nonce, kind };
            request('promote', fields, response => {
              if (!response.price) { ui.refresh(); return; }
              const dialog = modal(label);
              node(dialog, 'p', '', extra.quote(response.hours, response.price));
              control(dialog, t.confirm, 'pay-promotion', () => request('promote', { ...fields, enabled: true }, () => {
                dialog.close();
                ui.refresh();
              }), { primary: true });
            });
          });
        }
        if (viewer.capabilities?.analytics) control(actions, extra.analytics, 'analytics', () =>
          request('analytics', { id: row.id }, response => {
            const dialog = modal(extra.analytics);
            const stats = node(dialog, 'dl', 'tw-statistics');
            for (const [i, key] of ['reach', 'views', 'comments', 'reactions', 'reposts'].entries()) {
              node(stats, 'dt', '', extra.stats[i]);
              node(stats, 'dd', '', String(response[key] || 0));
            }
            if (response.audience) {
              for (const [i, key] of ['feed', 'feed_and_opened'].entries()) {
                node(stats, 'dt', '', audienceLabels[i]);
                node(stats, 'dd', '', String(response.audience[key] || 0));
              }
            }
          }));
        control(actions, t.delete, 'delete', () => form(item, '', 'delete', t.confirm, {
          inline: true, id: row.id, heading: t.deleteTitle,
          onSuccess: detail ? () => navigate({ view: 'all' }) : undefined,
        }));
      }
      if (row.reported) node(actions, 'span', 'ls-meta', t.reported);
      else control(actions, t.report, 'report', () => form(item, t.reason, 'report', t.sendReport, { inline: true, id: row.id }));
    }

    function gallery(selected, limit, onChange) {
      request('gallery', {}, response => {
        const dialog = modal(w.images, true);
        if (!response.rows?.length) {
          node(dialog, 'p', '', w.noImages);
          return;
        }
        let picked = [...selected];
        const status = node(dialog, 'p', 'tw-meta');
        const grid = node(dialog, 'div', 'tw-photos tw-gallery');
        const choices = [];
        function update() {
          status.textContent = w.selection + ' ' + picked.length + ' / ' + limit;
          for (const [id, b] of choices) b.setAttribute('aria-pressed', String(picked.includes(id)));
        }
        for (const row of response.rows) {
          const label = (row.camera ? w.galleryCamera : w.galleryDevice) + ' · ' + row.id;
          const tile = button(grid, '', 'select-photo', () => {
            if (picked.includes(row.id)) picked = picked.filter(id => id !== row.id);
            else if (limit === 1) picked = [row.id];
            else if (picked.length < limit) picked.push(row.id);
            update();
          });
          tile.className = 'tw-photo';
          tile.setAttribute('aria-label', label);
          node(tile, 'span', 'tw-photo-label', label);
          image(tile, { target: 'gallery', id: row.id, preview: true }, '');
          choices.push([row.id, tile]);
        }
        control(dialog, t.confirm, 'use-photos', () => {
          dialog.close();
          onChange(picked);
        }, { primary: true });
        update();
      });
    }

    function composer(parent, draft, capabilities = {}, editorProfile = null) {
      photoSelection = [...(draft?.photos || [])];
      let keepStored = !!draft?.photosCount;
      const element = node(parent, 'form', 'ls-form tw-composer');
      const label = node(element, 'label', 'ls-field', t.postLabel);
      const text = node(label, 'textarea');
      text.rows = 3;
      const limit = capabilities.text || 500;
      text.maxLength = limit * 2;
      text.placeholder = w.placeholder;
      text.dir = 'auto';
      text.value = draft?.text || '';
      const selected = node(element, 'div', 'tw-photos');
      function selection() {
        selected.replaceChildren();
        media.prune();
        if (keepStored && !photoSelection.length) {
          for (let slot = 0; slot < draft.photosCount; slot++) {
            const tile = node(selected, 'div', 'tw-photo');
            image(tile, { target: 'work', id: draft.id, slot, preview: true }, w.photo + ' ' + (slot + 1));
          }
          control(selected, w.removeImage, 'remove-stored-photos', () => { keepStored = false; selection(); });
        }
        photoSelection.forEach((id, index) => {
          const title = w.photo + ' ' + (index + 1);
          const tile = button(selected, '', 'remove-photo', () => {
            photoSelection = photoSelection.filter(value => value !== id);
            selection();
          });
          tile.className = 'tw-photo';
          tile.setAttribute('aria-label', w.removeImage + ' ' + (index + 1));
          node(tile, 'span', 'tw-photo-label', title + ' ×');
          image(tile, { target: 'gallery', id, preview: true }, '');
        });
      }
      const message = node(element, 'p', 'ls-form-error');
      message.setAttribute('role', 'alert');
      const actions = node(element, 'div', 'tw-actions');
      control(actions, w.addPhoto, 'attach-photos', () => gallery(photoSelection, 4, files => {
        photoSelection = files;
        if (files.length) keepStored = false;
        selection();
      }));
      const counter = node(actions, 'small', 'ls-counter');
      const submit = control(actions, t.post, 'submit-post', null, { submit: true, primary: true });
      function content() {
        const value = text.value.trim();
        if (textLength(value) > limit || !value && !photoSelection.length && !keepStored) {
          message.textContent = limit === 500 ? t.limit :
            lang === 'ru' ? `Введите от 1 до ${limit} символов.` : `Enter 1 to ${limit} characters.`;
          text.focus();
          return null;
        }
        message.textContent = '';
        const fields = { text: value };
        if (!draft?.id || !keepStored || photoSelection.length) fields.photos = photoSelection;
        return fields;
      }
      if (!editorProfile) control(actions, extra.draft, 'save-draft', () => {
        const fields = content();
        if (fields) mutate('draft_save', { ...fields, id: draft?.id || 0 }, () => navigate({ view: 'drafts' }));
      });
      if (!editorProfile && capabilities.scheduled > 0) control(actions, extra.schedule, 'schedule', () => {
        const fields = content();
        if (!fields) return;
        const dialog = modal(extra.schedule);
        const picker = node(dialog, 'input');
        picker.type = 'datetime-local';
        picker.setAttribute('aria-label', extra.schedule);
        if (draft?.due) {
          const date = new Date(draft.due * 1000);
          picker.value = new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
        }
        control(dialog, t.confirm, 'confirm-schedule', () => {
          const after = Math.floor(new Date(picker.value).getTime() / 1000);
          if (!Number.isSafeInteger(after) || after <= Date.now() / 1000) {
            picker.focus();
            return;
          }
          mutate('schedule_save', { ...fields, id: draft?.id || 0, after }, () => navigate({ view: 'scheduled' }));
        }, { primary: true });
      });
      function updateCounter() {
        const len = textLength(text.value.trim());
        counter.textContent = Number.isFinite(len) ? len + ' / ' + limit : t.errors.invalid_request;
        counter.classList.toggle('ls-over-limit', len > limit);
      }
      text.addEventListener('input', updateCounter);
      element.addEventListener('submit', event => {
        event.preventDefault();
        if (submit.disabled) return;
        const fields = content();
        if (!fields) return;
        if (editorProfile) mutate('editor_post', { ...fields, id: editorProfile.id }, () => navigate({ view: 'profile', id: editorProfile.id }));
        else if (draft?.id) mutate('work_publish', { ...fields, id: draft.id, enabled: true });
        else mutate('post', fields);
      });
      updateCounter();
      selection();
      return text;
    }

    function search(parent) {
      const element = node(parent, 'form', 'tw-card tw-search');
      const label = node(element, 'label', '', w.query);
      const query = node(label, 'input');
      query.type = 'search';
      query.maxLength = 120;
      query.value = r.query || '';
      control(element, w.browse, 'submit-search', null, { submit: true, primary: true });
      element.addEventListener('submit', event => {
        event.preventDefault();
        navigate({ view: 'search', query: query.value.trim() });
      });
    }

    function people(parent, rows, viewer) {
      if (!rows.length) node(parent, 'p', 'ls-empty', r.view === 'search' ? w.noPeople : w.noList);
      for (const row of rows) {
        const item = node(parent, 'div', 'tw-card tw-person');
        person(item, row);
        const actions = node(item, 'div', 'tw-actions');
        if (r.view === 'requests') {
          control(actions, w.approve, 'approve', () => mutate('approve', { id: row.id }));
          control(actions, w.decline, 'decline', () => mutate('decline', { id: row.id }));
        } else if (r.view === 'reactors') {
          const index = reactions.findIndex(([code]) => code === row.reaction);
          if (index >= 0) node(actions, 'span', 'ls-state', reactions[index][1] + ' ' + w.reactions[index]);
        } else if (r.view === 'followers' && ((r.id || viewer.account_id) === viewer.account_id)) {
          control(actions, w.remove, 'remove-follower', () => mutate('remove_follower', { id: row.id }));
        } else if (viewer.login) authActions(actions, row);
      }
    }

    function crop(parent, target, current, fields) {
      const box = node(parent, 'section', 'tw-card tw-crop');
      node(box, 'h3', '', w[target]);
      const frame = node(box, 'div', 'tw-crop-preview ' + (target === 'avatar' ? 'tw-crop-avatar' : 'tw-crop-cover'));
      const sliders = node(box, 'div', 'tw-adjustments');
      const values = { x: 500, y: 500, zoom: 100 };
      const initial = current[target] ? { target, id: current.version, preview: false } : null;
      fields[target] = 0;
      let photo = null;
      function layout() {
        if (!photo?.naturalWidth || !photo.naturalHeight || !fields[target]) return;
        const { width, height } = frame.getBoundingClientRect();
        const scale = Math.max(width / photo.naturalWidth, height / photo.naturalHeight) * values.zoom / 100;
        const w = photo.naturalWidth * scale;
        const h = photo.naturalHeight * scale;
        photo.style.width = w + 'px';
        photo.style.height = h + 'px';
        photo.style.left = -((w - width) * values.x / 1000) + 'px';
        photo.style.top = -((h - height) * values.y / 1000) + 'px';
      }
      function show(source) {
        frame.replaceChildren();
        media.prune();
        photo = source ? image(frame, source, w[target], true) : null;
        photo?.addEventListener('load', layout, { once: true });
        sliders.hidden = fields[target] <= 0;
      }
      for (const [key, title, min, max] of [
        ['x', w.horizontal, 0, 1000], ['y', w.vertical, 0, 1000], ['zoom', w.zoom, 100, 400],
      ]) {
        const label = node(sliders, 'label', '', title);
        const range = node(label, 'input');
        range.type = 'range';
        range.min = String(min);
        range.max = String(max);
        range.value = String(values[key]);
        range.addEventListener('input', () => {
          values[key] = range.valueAsNumber;
          fields[target + '_' + key] = values[key];
          layout();
        });
      }
      const actions = node(box, 'div', 'tw-actions');
      control(actions, w.chooseImage, 'choose-' + target, () => gallery([], 1, files => {
        if (!files.length) return;
        fields[target] = files[0];
        show({ target: 'gallery', id: files[0], preview: false });
      }));
      control(actions, w.removeImage, 'remove-' + target, () => {
        fields[target] = -1;
        show(null);
      });
      control(actions, w.holdImage, 'keep-' + target, () => {
        fields[target] = 0;
        show(initial);
      });
      show(initial);
    }

    function edit(parent, profile) {
      if (!profile?.own) return;
      const element = node(parent, 'form', 'ls-form tw-profile');
      const fields = {};
      const nameLabel = node(element, 'label', '', w.display);
      const name = node(nameLabel, 'input');
      name.value = profile.display || '';
      name.maxLength = 96;
      const bioLabel = node(element, 'label', '', w.bio);
      const bio = node(bioLabel, 'textarea');
      bio.rows = 3;
      bio.maxLength = 600;
      bio.value = profile.bio || '';
      crop(element, 'avatar', profile, fields);
      crop(element, 'cover', profile, fields);
      const warning = node(element, 'p', 'ls-form-error');
      warning.setAttribute('role', 'alert');
      const submit = control(element, w.save, 'save-profile', null, { submit: true, primary: true });
      element.addEventListener('submit', event => {
        event.preventDefault();
        if (submit.disabled) return;
        if (textLength(name.value.trim()) > 48 || textLength(bio.value.trim()) > 300) {
          warning.textContent = t.errors.invalid_request;
          return;
        }
        mutate('profile_save', { display: name.value.trim(), bio: bio.value.trim(), ...fields },
          () => navigate({ view: 'profile', id: profile.id }));
      });
    }

    function profile(parent, details, viewer) {
      if (!details) return;
      const card = node(parent, 'section', 'tw-card tw-profile');
      if (details.visible && details.cover && details.version)
        image(node(card, 'div', 'tw-cover'), { target: 'cover', id: details.version, preview: false }, '');
      const appearance = details.style || {};
      for (const key of ['frame', 'theme']) if (appearance[key]) card.dataset[key] = appearance[key];
      if (/^#[0-9a-f]{6}$/i.test(appearance.theme_color || '')) {
        card.dataset.theme = 'custom';
        card.style.setProperty('--tw-profile-custom', appearance.theme_color);
      }
      card.classList.toggle('tw-animated', !!appearance.animate);
      person(card, { ...details, name_color: details.name_color || appearance.color });
      const actions = node(card, 'div', 'tw-actions');
      if (viewer.login && !details.own) {
        authActions(actions, details);
        if (details.reported) node(actions, 'span', 'ls-meta', t.reported);
        else if (details.version) control(actions, w.reportProfile, 'report-profile',
          () => form(card, t.reason, 'report_profile', t.sendReport, { inline: true, id: details.version }));
      }
      if (details.own) {
        link(actions, w.edit, { view: 'edit' });
        if (viewer.can_revoke && viewer.capabilities?.editor_management) link(actions, editorial.editors, { view: 'editors' });
        link(actions, w.route.requests, { view: 'requests' });
        control(actions, details.private ? w.privateOff : w.privateOn, 'privacy',
          () => mutate('privacy', { enabled: !details.private }));
        if (viewer.capabilities?.style > 0 || viewer.capabilities?.loyalty_frame) control(actions, extra.style, 'style', () => {
          const dialog = modal(extra.style);
          const tier = viewer.capabilities.style;
          function choices(label, values, active) {
            const field = node(dialog, 'label', 'ls-field', label);
            const select = node(field, 'select');
            const names = lang === 'ru'
              ? { amber: 'Янтарь', lagoon: 'Лагуна', violet: 'Фиолетовый', aurora: 'Сияние', fine: 'Тонкая', bright: 'Светящаяся', dusk: 'Сумерки', dawn: 'Рассвет', ocean: 'Океан', service: 'Почётная', servicefx: 'Почётная с анимацией' }
              : { amber: 'Amber', lagoon: 'Lagoon', violet: 'Violet', aurora: 'Aurora', fine: 'Fine', bright: 'Bright', dusk: 'Dusk', dawn: 'Dawn', ocean: 'Ocean', service: 'Service', servicefx: 'Animated service' };
            for (const value of ['', ...values]) {
              node(select, 'option', '', value === 'custom' ? themeLabel : names[value] || value || extra.standard).value = value;
            }
            select.value = active || '';
            return select;
          }
          const color = tier >= 1 && choices(extra.color, tier >= 3 ? ['amber', 'lagoon', 'violet', 'aurora'] : ['amber', 'lagoon', 'violet'], appearance.color);
          const frameOptions = tier >= 3 ? ['fine', 'bright'] : tier >= 2 ? ['fine'] : [];
          if (viewer.capabilities.loyalty_frame) frameOptions.push('service');
          if (viewer.capabilities.loyalty_motion) frameOptions.push('servicefx');
          const frame = frameOptions.length > 0 && choices(extra.frame, frameOptions, appearance.frame);
          const themes = tier >= 3 ? ['dusk', 'dawn', 'ocean', 'custom'] : ['dusk', 'dawn', 'ocean'];
          const theme = tier >= 2 && choices(extra.theme, themes, appearance.theme_color ? 'custom' : appearance.theme);
          let custom;
          if (tier >= 3) {
            const field = node(dialog, 'label', 'ls-field', themeLabel);
            custom = node(field, 'input');
            custom.type = 'color';
            custom.value = appearance.theme_color || '#298f95';
            const sync = () => { field.hidden = theme.value !== 'custom'; };
            theme.addEventListener('change', sync);
            sync();
          }
          const animation = tier >= 3 ? node(node(dialog, 'label', 'ls-field', extra.animation), 'input') : null;
          if (animation) { animation.type = 'checkbox'; animation.checked = !!appearance.animate; }
          control(dialog, t.confirm, 'save-style', () => mutate('style_save', {
            target: color?.value || '', kind: frame?.value || '',
            display: theme?.value === 'custom' ? custom.value : theme?.value || '', enabled: !!animation?.checked,
          }), { primary: true });
        });
      }
      if (!details.visible) {
        node(card, 'strong', '', w.private);
        node(card, 'p', '', w.privateHint);
        return;
      }
      if (details.private) node(card, 'span', 'ls-state', w.private);
      if (details.bio) node(card, 'p', 'ls-entry-text', details.bio).dir = 'auto';
      const stats = node(card, 'div', 'tw-profile-stats');
      link(stats, w.route.followers + ' ' + (details.followers || 0), { view: 'followers', id: details.id });
      link(stats, w.route.follows + ' ' + (details.following_count || 0), { view: 'follows', id: details.id });
      time(stats, details.created);
    }

    function thread(parent, data, rows) {
      if (!data.post) return;
      post(parent, data.post, data, true);
      const comments = node(parent, 'section', 'ls-stream tw-comments');
      comments.setAttribute('aria-label', w.comments);
      node(comments, 'h2', 'tw-page-title', w.comments);
      const replyForm = node(comments, 'div', 'tw-reply-form');
      function reply(row) {
        replyForm.replaceChildren();
        form(replyForm, w.commentText, 'comment', w.comment, {
          id: data.post.id, fields: { reply_id: row?.id || 0 },
          heading: row ? w.replyTo(row.author?.login || row.login) : undefined,
          inline: !!row,
          onCancel: row ? () => reply() : undefined,
        });
      }
      if (data.login) reply();
      if (data.focused && !rows.some(row => row.id === data.focused.id))
        rows = [data.focused, ...rows];
      if (!rows.length) node(comments, 'p', 'ls-empty', w.noComments);
      for (const row of rows) {
        const item = node(comments, 'article', 'ls-entry tw-comment');
        item.dataset.comment = row.id;
        if (row.deleted) {
          node(item, 'p', 'tw-meta', w.deleted);
          continue;
        }
        const head = node(item, 'header', 'ls-entry-heading');
        person(head, row.author || { login: row.login });
        time(head, row.created);
        if (row.reply_id) node(item, 'p', 'tw-meta', row.reply_login ? w.replyTo(row.reply_login) : w.deleted);
        node(item, 'p', 'ls-entry-text', row.text).dir = 'auto';
        const actions = reactionBar(item, row, data, 'comment');
        if (!data.login) continue;
        control(actions, w.reply, 'reply', () => reply(row));
        if (row.own) control(actions, t.delete, 'delete-comment', () => form(item, '', 'delete_comment', t.confirm, {
          inline: true, id: row.id, heading: w.deleteComment,
        }));
        if (row.reported) node(actions, 'span', 'ls-meta', t.reported);
        else control(actions, w.reportComment, 'report-comment',
          () => form(item, t.reason, 'report_comment', t.sendReport, { inline: true, id: row.id }));
      }
      if (r.focus && !focusedComment) {
        const anchor = [...comments.querySelectorAll('[data-comment]')].find(item => Number(item.dataset.comment) === r.focus);
        if (anchor) {
          focusedComment = true;
          anchor.classList.add('tw-focused');
          requestAnimationFrame(() => { if (anchor.isConnected) anchor.scrollIntoView({ block: 'center' }); });
        }
      }
    }

    function notifications(parent, rows, data) {
      if (!rows.length) node(parent, 'p', 'ls-empty', w.noNotices);
      if (data.unread > 0) control(parent, w.markRead, 'mark-read', () => mutate('mark_read', {}));
      for (const row of rows) {
        const item = node(parent, 'article', 'tw-card tw-notice' + (row.read ? '' : ' tw-notice-unread'));
        avatar(item, row.author || {});
        const content = node(item, 'div', 'tw-notice-copy');
        const author = row.author;
        if (author) {
          const label = link(content, author.display || author.login, { view: 'profile', id: author.id });
          if (author.name_color) label.dataset.nameColor = author.name_color;
        }
        if (row.count > 1) node(content, 'span', '', ' ' + w.also(row.count - 1));
        node(content, 'span', '', ' ' + (w.notice[row.kind] || ''));
        const tools = node(content, 'div', 'tw-actions');
        if (row.post_id) link(tools, w.goToPost, { view: 'post', id: row.post_id, focus: row.comment_id });
        if (row.kind === 'request') link(tools, w.route.requests, { view: 'requests' });
        time(tools, row.created);
      }
    }

    function render(host, data, rows, cursor, draft, unread, more) {
      reach?.clear();
      nav(host, data, unread);
      if (!data) return null;
      const layout = node(host, 'div', r.view === 'all' || r.view === 'following' ? 'tw-layout' : '');
      const main = node(layout, 'div', 'tw-main');
      if (r.view !== 'settings') node(main, 'h1', 'tw-page-title', w.route[r.view] || extra[r.view] || editorial[r.view]);
      let input = null;
      switch (r.view) {
        case 'all': case 'following': {
          if (data.login && r.view === 'all') {
            const work = node(main, 'nav', 'tw-actions');
            link(work, extra.drafts, { view: 'drafts' });
            if (data.capabilities?.scheduled > 0) link(work, extra.scheduled, { view: 'scheduled' });
            input = composer(main, draft, data.capabilities);
          }
          const list = node(main, 'section', 'ls-stream');
          list.setAttribute('aria-label', t.posts);
          if (data.banner) post(node(list, 'div', 'tw-ad-banner'), data.banner, data);
          if (!rows.length) node(list, 'p', 'ls-empty', r.view === 'following' ? w.noFollowing : t.empty);
          for (const row of rows) post(list, row, data);
          const side = node(layout, 'aside');
          account(side, true);
          break;
        }
        case 'settings': account(main, false); break;
        case 'search':
          search(main);
          if (r.query) people(main, rows, data);
          break;
        case 'profile': {
          profile(main, data.profile, data);
          if (!data.profile?.visible) break;
          for (const pin of data.pins || (data.pinned ? [data.pinned] : [])) post(main, pin, data, false, true);
          for (const row of rows) if (row.id !== data.pinned?.id) post(main, row, data);
          break;
        }
        case 'edit': edit(main, data.profile); break;
        case 'post': thread(main, data, rows); break;
        case 'notifications': notifications(main, rows, data); break;
        case 'editorial':
          if (data.can_revoke && data.capabilities?.editor_management) link(main, editorial.editors, { view: 'editors' });
          if (!rows.length) node(main, 'p', 'ls-empty', w.noList);
          for (const profile of rows) {
            const row = node(main, 'div', 'tw-card tw-actions');
            link(row, '@' + profile.login, { view: 'profile', id: profile.id });
            control(row, t.post, 'editor-compose', () => {
              const dialog = modal(editorial.as(profile.login));
              composer(dialog, null, { text: data.text_limit }, profile).focus();
            });
          }
          break;
        case 'editors':
          if (data.can_revoke && data.capabilities?.editors) {
            const assignment = node(main, 'form', 'ls-form');
            const label = node(assignment, 'label', 'ls-field', editorial.login);
            const field = node(label, 'input');
            field.required = true;
            field.maxLength = 33;
            control(assignment, editorial.invite, 'editor-grant', null, { submit: true, primary: true });
            assignment.addEventListener('submit', event => {
              event.preventDefault();
              if (field.value.trim()) mutate('editor_set', { display: field.value.trim(), enabled: true });
            });
          }
          if (!rows.length) node(main, 'p', 'ls-empty', w.noList);
          for (const editor of rows) {
            const row = node(main, 'div', 'tw-card tw-actions');
            link(row, '@' + editor.login, { view: 'profile', id: editor.id });
            control(row, editorial.remove, 'editor-revoke', () => mutate('editor_set', { display: editor.login }));
          }
          break;
        case 'drafts': case 'scheduled':
          if (!rows.length) node(main, 'p', 'ls-empty', w.noList);
          for (const row of rows) {
            const card = node(main, 'article', 'tw-card');
            node(card, 'p', 'ls-entry-text', row.text);
            if (row.photos) node(card, 'span', 'tw-meta', w.images + ' · ' + row.photos);
            if (row.due) time(card, row.due);
            if (row.failed) node(card, 'span', 'tw-meta', extra.failed);
            const actions = node(card, 'div', 'tw-actions');
            control(actions, extra.edit, 'edit-draft', () => request('work_item', { id: row.id }, response => {
              const saved = response.rows?.[0];
              if (!saved) return;
              const dialog = modal(extra.edit);
              composer(dialog, { ...saved, photos: [], photosCount: saved.photos }, data.capabilities);
            }));
            control(actions, extra.publish, 'publish-draft', () => mutate('work_publish', { id: row.id }));
            control(actions, t.delete, 'delete-draft', () => mutate('work_delete', { id: row.id }));
          }
          break;
        default: people(main, rows, data);
      }
      if (cursor && !['edit', 'settings'].includes(r.view) && (r.view !== 'search' || r.query))
        control(main, t.more, 'more', more);
      return input;
    }

    return {
      render, badge, request: () => shape(r), photos: () => [...photoSelection],
      pause: () => reach?.pause(), resetReach: () => reach?.reset(),
      dispose: () => reach?.close(),
      close() { root.querySelectorAll('.tw-dialog[open]').forEach(item => item.close()); },
    };
  }

  window.lagoonTwinker = { parse, path, icon, createMedia, create, moderation };
})();
