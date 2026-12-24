(() => {
  'use strict';

  const { articles } = window.lagoonHelp;
  const { sites } = window.lagoonSites;
  const siteById = new Map(sites.map(site => [site.id, site]));
  const names = [null, null, 'pc', 'laptop', 'camera', 'tripod', 'gallery', 'broadcast', 'notes', 'calculator', 'system', 'browser'];
  names[20] = 'network';
  names[21] = 'equipment';
  names[22] = 'workshop';
  const addresses = names.map((name, id) => name ? 'help.dl/' + name : id === 0 ? 'search.dl' : 'help.dl');
  for (const site of sites) addresses[site.id] = site.host;
  const addressIds = new Map(addresses.map((address, id) => [address, id]));
  const tabLimit = 8;
  const historyLimit = 100;
  const inputLimit = 240;
  const searchLimit = 160;
  const svgNs = 'http://www.w3.org/2000/svg';
  const icons = {
    back: 'm14 7-5 5 5 5', forward: 'm10 7 5 5-5 5',
    reload: 'M20 7v5h-5m5 0a8 8 0 1 1-2.4-5.7L20 9',
    home: 'm3 11 9-7 9 7M5 10v10h5v-6h4v6h5V10',
    add: 'M12 5v14M5 12h14', close: 'm6 6 12 12M18 6 6 18',
    star: 'm12 3 2.8 5.65 6.2.9-4.5 4.4 1.06 6.2L12 17.2l-5.56 2.95 1.06-6.2L3 9.55l6.2-.9Z',
    bookmarks: 'M6 4h9a2 2 0 0 1 2 2v14l-6-4-6 4V5a1 1 0 0 1 1-1ZM19 6h1v14',
    sun: 'M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z',
    moon: 'M20 15.8A8.2 8.2 0 0 1 8.2 4 8.3 8.3 0 1 0 20 15.8Z',
    monitor: 'M4 5h16v12H4zM12 17v4M8 21h8', laptop: 'M5 5h14v11H5zM5 16l-3 4h20l-3-4',
    search: 'M16.5 10.5a6 6 0 1 1-12 0 6 6 0 0 1 12 0ZM15 15l4.5 4.5',
    globe: 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0ZM16 12c0 5-1.8 9-4 9s-4-4-4-9 1.8-9 4-9 4 4 4 9ZM3 12h18',
    offline: 'M3 8a14 14 0 0 1 18 0M6 12a9.5 9.5 0 0 1 12 0m-9 4a5 5 0 0 1 4-1m-1 5h.01M3 3l18 18',
    book: 'M12 6v14m0 0c-3-2-6-3-9-2V5c3-.9 6 0 9 2 3-2 6-2.9 9-2v13c-3-1-6 0-9 2Z',
    camera: 'M4 8h4l2-3h4l2 3h4v11H4zM15 13a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z',
    tripod: 'M8 4h8v6H8zM12 10v10M11 10 5 21m8-11 6 11',
    gallery: 'M3 5h18v14H3zM3 16l5-4 4 3 4-5 5 5M8 9h.01',
    broadcast: 'M12 12v8m-3 0h6M9 9a4 4 0 0 0 0 6m6-6a4 4 0 0 1 0 6M6 6a8 8 0 0 0 0 12M18 6a8 8 0 0 1 0 12',
    notes: 'M5 4h14v12l-4 4H5zM15 20v-4h4M8 8h8m-8 4h8m-8 4h4',
    calculator: 'M6 3h12v18H6zM9 6h6v3H9zm0 6h1m4 0h1m-6 3h1m4 0h1m-6 3h1m4 0h1',
    device: 'M4 5h16v12H4zM12 17v4M8 21h8M12 12v2m0-5h.01',
    arrow: 'M4 12h15m-5-5 5 5-5 5',
    feather: 'M3 21l8-8m-4 4c-2-4 4-12 13-13 0 8-7 14-13 13zm4-4h5',
    video: 'M3 5h18v14H3zm7 3 6 4-6 4z',
    news: 'M6 4h15v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8h3v10M9 8h9M9 12h4v4H9zM16 12h2m-2 4h2',
    arcade: 'M4 5h16l2 13-4 1-3-4H9l-3 4-4-1L4 5ZM8 8v5m-2.5-2.5h5m5 1h1m1.5-3h1',
    trade: 'M3 3v18h18M6 16l5-6 4 3 6-9M16 4h5v5',
    forum: 'M4 4h16v13H9l-5 4zm4 5h8m-8 4h5',
    message: 'M3 4h14v11H8l-5 4zm9 15h4l5 3V9',
  };
  const labels = {
    ru: {
      browser: 'Браузер Lagoon', help: 'Справка Lagoon OS', search: 'Поиск', address: 'Адрес или поисковый запрос',
      prompt: 'Найти инструкцию или приложение', back: 'Назад', forward: 'Вперёд', reload: 'Обновить', home: 'Домой',
      newTab: 'Новая вкладка', tabLimit: 'Открыто 8 вкладок', closeTab: title => 'Закрыть вкладку «' + title + '»',
      theme: 'Тема', auto: 'Системная', light: 'Светлая', dark: 'Тёмная', bookmarks: 'Закладки',
      save: 'Добавить в закладки', remove: 'Удалить закладку', unavailableBookmark: 'Закладки доступны для главных страниц сайтов и статей справки',
      emptyBookmarks: 'Сохраните страницу звёздочкой в строке адреса.', bookmarkError: 'Не удалось изменить закладку. Повторите попытку.',
      internalOnly: 'В Lagoon OS открываются только встроенные страницы.', unknown: 'Такой страницы в Lagoon OS нет.',
      shortcutTitle: 'Быстрые ссылки', subtitle: 'Справка по устройствам и приложениям Lagoon OS',
      helpIntro: 'Как пользоваться компьютерами, камерой и приложениями Lagoon OS.',
      devices: 'Устройства', apps: 'Приложения', contents: 'В этой статье', related: 'Связанные статьи',
      results: 'Результаты поиска', emptyResults: 'Ничего не найдено',
      tryAgain: 'Попробуйте название устройства, приложения или короткий запрос.',
      offline: 'Нет сети', tab: 'Вкладка', reconnect: 'Приблизьтесь к станции или включите радиомаяк. Страница откроется автоматически.',
      offlineDisabled: 'LagoonNet отключена', reconnectDisabled: 'Включите LagoonNet через значок сети на панели задач.',
    },
    en: {
      browser: 'Lagoon Browser', help: 'Lagoon OS Help', search: 'Search', address: 'Address or search query',
      prompt: 'Find a guide or an app', back: 'Back', forward: 'Forward', reload: 'Reload', home: 'Home',
      newTab: 'New tab', tabLimit: '8 tabs open', closeTab: title => 'Close tab “' + title + '”',
      theme: 'Theme', auto: 'System', light: 'Light', dark: 'Dark', bookmarks: 'Bookmarks',
      save: 'Add bookmark', remove: 'Remove bookmark', unavailableBookmark: 'Bookmarks are available for site homepages and Help articles',
      emptyBookmarks: 'Use the star in the address bar to save a page.', bookmarkError: 'Could not change the bookmark. Try again.',
      internalOnly: 'Lagoon OS opens built-in pages only.', unknown: 'This page does not exist in Lagoon OS.',
      shortcutTitle: 'Quick links', subtitle: 'Guides for Lagoon OS devices and apps',
      helpIntro: 'Learn how to use Lagoon OS computers, the digital camera, and built-in apps.',
      devices: 'Devices', apps: 'Apps', contents: 'In this article', related: 'Related articles',
      results: 'Search results', emptyResults: 'No results',
      tryAgain: 'Try a device name, an app name, or a shorter query.',
      offline: 'No connection', tab: 'Tab', reconnect: 'Move closer to a station or power up a radio beacon. The page will reopen automatically.',
      offlineDisabled: 'LagoonNet is disabled', reconnectDisabled: 'Enable LagoonNet using the network icon on the taskbar.',
    },
  };
  const stopWords = new Set('a an and for how i in is it of on or the to use what with в где для и из или как ли на о по что это'.split(' '));
  let commandQueue = Promise.resolve();
  let queued = 0;
  let networkOnline = false;
  let networkEnabled = true;
  let playerBrowser;
  let adminBrowser;

  function command(name, id, canSend, onSend) {
    // The WebView's res:// scheme supports XMLHttpRequest, with Fetch API disabled.
    // A burst of page reports must leave room for opening and synchronizing bookmarks.
    if (name === 'web-page' && queued >= 16) return Promise.resolve(false);
    queued++;
    const request = commandQueue.then(() => new Promise(resolve => {
      if (!canSend()) return resolve(false);
      const suffix = id === undefined ? '' : '.' + id;
      const bridge = new XMLHttpRequest();
      bridge.open('GET', 'cmd?' + name + suffix);
      bridge.setRequestHeader('Cache-Control', 'no-cache');
      bridge.timeout = 3000;
      bridge.onload = () => resolve(bridge.status === 200);
      bridge.onerror = bridge.ontimeout = bridge.onabort = () => resolve(false);
      bridge.send();
      onSend?.();
    })).catch(() => false).finally(() => { queued--; });
    commandQueue = request;
    return request;
  }

  function node(parent, tag, className = '', value = '') {
    const element = document.createElement(tag);
    element.className = className;
    element.textContent = value;
    parent.append(element);
    return element;
  }

  function vector(parent, name) {
    const svg = document.createElementNS(svgNs, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    const path = document.createElementNS(svgNs, 'path');
    path.setAttribute('d', icons[name]);
    svg.append(path);
    parent.append(svg);
    return svg;
  }

  function describe(element, title) {
    element.title = title;
    element.setAttribute('aria-label', title);
  }

  function button(parent, className, title, action, icon, key) {
    const element = node(parent, 'button', className);
    element.type = 'button';
    if (title) describe(element, title);
    if (icon) vector(element, icon);
    if (key) element.dataset.action = key;
    element.addEventListener('click', action);
    return element;
  }

  function input(parent, title, maxLength) {
    const element = node(parent, 'input');
    element.type = 'text';
    element.setAttribute('aria-label', title);
    element.placeholder = title;
    element.maxLength = maxLength;
    element.autocomplete = 'off';
    element.spellcheck = false;
    element.dir = 'auto';
    return element;
  }

  function route(id = 0, query = '', social = null) {
    return { id, query, social };
  }

  function cleanQuery(value) {
    return Array.from(value.replace(/[\x00-\x1f\x7f-\x9f]/g, ' ').trim())
      .slice(0, searchLimit).join('');
  }

  function parse(value) {
    const text = value.trim();
    if (!text) return route();
    const community = text.match(/^(?:https?:\/\/)?([a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?)\.sites\.dl\/?(?:\?version=([1-9]\d{0,14}))?$/i);
    if (community) return route(19, '', { slug: community[1].toLowerCase(), version: Number(community[2] || 0) });
    const breddit = text.match(/^(?:https?:\/\/)?breddit\.dl(\/[^?#]*)?(?:\?([^#]*))?$/i);
    if (breddit) {
      const social = window.lagoonBreddit.parse(breddit[1] || '', breddit[2] || '');
      return social === null ? 'unknown' : route(14, '', social);
    }
    const dlchat = text.match(/^(?:https?:\/\/)?dlchat\.dl(\/[^?#]*)?(?:\?([^#]*))?$/i);
    if (dlchat) {
      const social = window.lagoonDLChat.parse(dlchat[1] || '', dlchat[2] || '');
      return social === null ? 'unknown' : route(15, '', social);
    }
    const news = text.match(/^(?:https?:\/\/)?news\.dl(\/[^?#]*)?(?:\?([^#]*))?$/i);
    if (news) {
      const social = window.lagoonNews.parse(news[1] || '', news[2] || '');
      return social === null ? 'unknown' : route(16, '', social);
    }
    const twinker = text.match(/^(?:https?:\/\/)?twinker\.dl(\/[^?#]*)?(?:\?([^#]*))?$/i);
    if (twinker) {
      const social = window.lagoonTwinker.parse(twinker[1] || '', twinker[2] || '');
      return social === null ? 'unknown' : route(12, '', social);
    }
    const tube = text.match(/^(?:https?:\/\/)?deeptube\.dl(\/[^?#]*)?(?:\?([^#]*))?$/i);
    if (tube) {
      const social = window.lagoonDeepTube.parse(tube[1] || '', tube[2] || '');
      return social === null ? 'unknown' : route(13, '', social);
    }
    const local = text.match(/^(?:https?:\/\/)?([a-z]+\.dl(?:\/[a-z-]+)?)(?:\/)?(?:\?q=([^&#]*))?$/i);
    if (local) {
      const id = addressIds.get(local[1].toLowerCase());
      if (id === undefined || (id !== 0 && local[2] !== undefined)) return 'unknown';
      return route(id, local[2] === undefined ? '' : cleanQuery(new URLSearchParams('q=' + local[2]).get('q')));
    }
    const host = text.match(/^(?:https?:\/\/)?([a-z]+\.dl)(?=[:/?#]|$)/i)?.[1].toLowerCase();
    if (addressIds.has(host)) return 'unknown';
    if (/^(?:[a-z][a-z\d+.-]*:|[\\/]{2})|^[^\s/\\]+\.[a-z]{2,}(?:[/:?#]|$)|^(?:\d{1,3}\.){3}\d{1,3}(?:[/:?#]|$)/i.test(text)) return 'internalOnly';
    return route(0, cleanQuery(text));
  }

  const normalize = value => value.normalize('NFKC').toLowerCase().replace(/ё/g, 'е');
  const words = value => normalize(value).match(/[\p{L}\p{N}]+/gu) || [];
  const similar = (term, word) => term === word ||
    (term.length >= 4 && word.startsWith(term)) ||
    (word.length >= 4 && term.startsWith(word)) ||
    (term.length >= 6 && word.startsWith(term.slice(0, -2)));

  function score(terms, tokens) {
    return terms.reduce((sum, term) => sum + (tokens.some(word => similar(term, word)) ? 1 : 0), 0);
  }

  // Build once, only when this window first performs a search. Camera and
  // gallery sessions share the document and should not pay the indexing cost.
  const searchIndexes = new Map();
  function buildIndex(lang) {
    return addresses.flatMap((address, id) => {
      const entry = siteById.get(id) || articles[names[id]];
      if (!entry) return [];
      const [title, intro, aliases, sections = []] = entry[lang];
      const [otherTitle, otherIntro, otherAliases, otherSections = []] = entry[lang === 'ru' ? 'en' : 'ru'];
      const snippets = [intro, ...sections.flatMap(([heading, paragraph]) => [heading, ...paragraph.split(/(?<=[.!?])\s+/u)])];
      // Match device names and instructions across both locales. A player
      // using an English item name still gets the localised help article.
      const titles = title + ' ' + otherTitle;
      const keywords = address + ' ' + aliases + ' ' + otherAliases;
      const corpus = normalize([titles, keywords, ...snippets, otherIntro, ...otherSections.flat()].join(' '));
      return [{ id, corpus, tokens: [...new Set(words(corpus))], titles: words(titles), keywords: words(keywords),
        snippets: snippets.map(text => ({ text, tokens: words(text) })) }];
    });
  }

  function index(lang, query) {
    const allTerms = [...new Set(words(query))];
    const meaningful = allTerms.filter(word => !stopWords.has(word));
    const terms = meaningful.length ? meaningful : allTerms;
    if (!terms.length) return [];
    if (!searchIndexes.has(lang)) searchIndexes.set(lang, buildIndex(lang));
    const phrase = normalize(query);
    return searchIndexes.get(lang).flatMap(({ id, corpus, tokens, titles, keywords, snippets }) => {
      const coverage = score(terms, tokens);
      if (!coverage) return [];
      let snippet = snippets[0].text, best = 0;
      for (const part of snippets) {
        const value = score(terms, part.tokens);
        if (value > best) { best = value; snippet = part.text; }
      }
      const rank = 10 * coverage + 6 * score(terms, titles) + 3 * score(terms, keywords) + best +
        (corpus.includes(phrase) ? 4 : 0);
      return [{ id, rank, snippet, terms }];
    }).sort((left, right) => right.rank - left.rank);
  }

  function highlight(element, value, terms) {
    for (const token of value.split(/([\p{L}\p{N}]+)/gu)) {
      if (terms.some(term => similar(term, normalize(token)))) node(element, 'mark', '', token);
      else element.append(document.createTextNode(token));
    }
  }

  function mount(host, language, isAdmin = false) {
    const lang = language === 'en' ? 'en' : 'ru';
    const t = labels[lang];
    const themePreference = window.matchMedia('(prefers-color-scheme: dark)');
    const root = node(host, 'div', 'lagoon-browser');
    root.lang = lang;
    root.setAttribute('aria-label', t.browser);
    const chrome = node(root, 'div', 'lb-chrome');
    const tabBar = node(chrome, 'div', 'lb-tabbar');
    const tabStrip = node(tabBar, 'div', 'lb-tabs');
    tabStrip.setAttribute('role', 'group');
    const toolbar = node(chrome, 'div', 'lb-toolbar');
    const alert = node(chrome, 'div', 'lb-alert');
    alert.setAttribute('role', 'status');
    alert.hidden = true;
    const page = node(root, 'div', 'lb-page');
    page.setAttribute('role', 'region');
    let active = { entries: [route()], position: 0 };
    const tabs = [active];
    let online = isAdmin || networkOnline;
    let enabled = isAdmin || networkEnabled;
    let connection = 0;
    let needsOpen = false;
    let unreportedPage = null;
    let theme = 'auto';
    let bookmarks = [];
    let pending = null;
    let activeSite = null;
    let guestBookmarks = [];
    let guestPending = false;
    let guestSync = 0;
    let suspended = false;
    let opened = false;

    const current = () => active.entries[active.position];
    const title = id => id === 0 ? 'Lagoon Search' : id === 1 ? t.help : (siteById.get(id) || articles[names[id]])[lang][0];
    const icon = id => id === 0 ? 'search' : id === 1 ? 'book' : (siteById.get(id) || articles[names[id]]).icon;
    const routePath = entry => {
      const sites = { 12: window.lagoonTwinker, 13: window.lagoonDeepTube, 14: window.lagoonBreddit, 15: window.lagoonDLChat, 16: window.lagoonNews };
      return sites[entry.id]?.path(entry.social) ?? '';
    };
    const guestAddress = ({slug,alias,version}) => alias ? alias + '.dl' :
      slug + '.sites.dl' + (version ? '/?version=' + version : '');
    const address = entry => entry.id === 19 && (entry.social?.alias || entry.social?.slug)
      ? guestAddress(entry.social)
      : entry.query || addresses[entry.id] + routePath(entry);
    const tabTitle = entry => entry.id === 19 && (entry.social?.alias || entry.social?.slug) ? guestAddress(entry.social) : entry.query || title(entry.id);
    const shortcut = value => {
      if (isAdmin || !window.lagoonPlus) return null;
      const alias = /^(?:https?:\/\/)?([a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?)\.dl\/?$/i.exec(value.trim())?.[1].toLowerCase();
      return alias && !addressIds.has(alias + '.dl') ? route(19, '', { alias }) : null;
    };

    const addTab = button(tabBar, 'lb-icon lb-add-tab', t.newTab, () => {
      newTab(true);
      focusTab();
    }, 'add', 'add-tab');
    const back = button(toolbar, 'lb-icon', t.back, () => step(-1), 'back', 'back');
    const forward = button(toolbar, 'lb-icon', t.forward, () => step(1), 'forward', 'forward');
    const reload = button(toolbar, 'lb-icon', t.reload, () => {
      if (!online || activeSite?.waitForDraft?.(() => load(true))) return;
      window.lagoonGuestSites.drop(current());
      load(true);
    }, 'reload', 'reload');
    const home = button(toolbar, 'lb-icon', t.home, () => navigate(route()), 'home', 'home');
    const addressForm = node(toolbar, 'form', 'lb-address');
    const addressIcon = vector(addressForm, 'globe').querySelector('path');
    const addressInput = input(addressForm, t.address, inputLimit);
    addressInput.addEventListener('focus', () => addressInput.select());
    addressForm.addEventListener('submit', event => {
      event.preventDefault();
      if (!online) return;
      const destination = shortcut(addressInput.value) || parse(addressInput.value);
      if (typeof destination === 'string' || (!isAdmin && (destination.social?.view === 'moderate' || destination.id === 19 && destination.social?.version))) {
        announce(t[typeof destination === 'string' ? destination : 'unknown']);
        addressInput.select();
        return;
      }
      navigate(destination);
    });

    const star = isAdmin ? null : button(addressForm, 'lb-icon lb-star', t.save, () => current().id === 19 && current().social?.slug ? guestMark(current().social.slug) : changeBookmark(current().id), 'star', 'bookmark');
    const bookmarkToggle = isAdmin ? null : button(toolbar, 'lb-icon', t.bookmarks, () => {
      if (online) openPanel(bookmarkPanel, bookmarkToggle);
    }, 'bookmarks', 'bookmarks');
    const themeToggle = button(toolbar, 'lb-icon lb-theme-toggle', t.theme, () => openPanel(themePanel, themeToggle), 'sun', 'theme');
    const bookmarkPanel = isAdmin ? null : node(chrome, 'div', 'lb-popover lb-bookmarks');
    const themePanel = node(chrome, 'div', 'lb-popover lb-themes');
    const panels = isAdmin ? [[themePanel, themeToggle]] : [[bookmarkPanel, bookmarkToggle], [themePanel, themeToggle]];
    themePanel.setAttribute('aria-label', t.theme);
    if (bookmarkPanel) bookmarkPanel.setAttribute('aria-label', t.bookmarks);

    function openPanel(panel, toggle) {
      const open = panel.hidden;
      closePanels();
      panel.hidden = !open;
      toggle.setAttribute('aria-expanded', String(open));
    }

    function closePanels() {
      for (const [panel, toggle] of panels) {
        panel.hidden = true;
        toggle.setAttribute('aria-expanded', 'false');
      }
    }

    function announce(message) {
      alert.textContent = message;
      alert.hidden = !message;
    }

    function setTheme(mode) {
      theme = mode;
      root.dataset.themeMode = mode;
      root.dataset.theme = mode === 'auto' ? (themePreference.matches ? 'dark' : 'light') : mode;
      for (const row of themePanel.querySelectorAll('button')) row.setAttribute('aria-pressed', String(row.dataset.theme === mode));
      themeToggle.replaceChildren();
      vector(themeToggle, root.dataset.theme === 'dark' ? 'moon' : 'sun');
    }

    node(themePanel, 'strong', 'lb-panel-title', t.theme);
    for (const [mode, symbol] of [['auto', 'monitor'], ['light', 'sun'], ['dark', 'moon']]) {
      const choice = button(themePanel, 'lb-panel-button', '', () => {
        clearChrome();
        setTheme(mode);
        closePanels();
        themeToggle.focus();
      }, symbol);
      choice.dataset.theme = mode;
      node(choice, 'span', '', t[mode]);
    }
    let customSlot=-1;
    function clearChrome(){
      customSlot=-1;
      for(const key of ['chrome','tab','toolbar','chrome-line'])root.style.removeProperty('--lb-'+key);
    }
    function applyChrome(row){
      if(!/^#[a-f0-9]{6}$/i.test(row.color))return;
      customSlot=row.slot;
      setTheme(row.mode);
      for(const [key,light] of [['chrome',18],['tab',32],['toolbar',23],['chrome-line',60]]){
        const rgb=[1,3,5].map(i=>Math.round(parseInt(row.color.slice(i,i+2),16)*light/100));
        root.style.setProperty('--lb-'+key,'rgb('+rgb.join(',')+')');
      }
    }
    if(!isAdmin)root.updatePresets=()=>{
      for(const el of themePanel.querySelectorAll('.lb-personal-theme'))el.remove();
      const list=window.lagoonDesign?.themes||[];
      root.dataset.searchStyle=String(window.lagoonDesign?.designs?.find(x=>x.kind==='search')?.slot||0);
      root.dataset.arcadeStyle=String(window.lagoonDesign?.designs?.find(x=>x.kind==='arcade')?.slot||0);
      const selected=list.find(row=>row.slot===customSlot);
      if(selected)applyChrome(selected);else if(customSlot!==-1){clearChrome();setTheme('auto');}
      for(const row of list){
        const b=button(themePanel,'lb-panel-button lb-personal-theme','',()=>{
          applyChrome(row);closePanels();themeToggle.focus();
        },'sun');
        b.style.borderLeft='5px solid '+row.color;node(b,'span','',row.title);
      }
    };
    setTheme(theme);
    root.updatePresets?.();
    themePreference.addEventListener('change', () => { if (theme === 'auto') setTheme('auto'); });
    closePanels();
    root.addEventListener('pointerdown', event => {
      if (!event.target.closest('.lb-popover, [data-action=theme], [data-action=bookmarks]')) closePanels();
    });
    root.addEventListener('keydown', event => {
      if (event.key === 'Escape') {
        const opened = panels.find(([panel]) => !panel.hidden);
        if (opened) {
          closePanels();
          opened[1].focus();
          event.stopPropagation();
        } else if (document.activeElement === addressInput) {
          addressInput.value = address(current());
          announce('');
        }
      }
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'l') {
        event.preventDefault();
        addressInput.focus();
      }
    });

    function pageButton(parent, className, id, label = title(id), withIcon = false) {
      const link = button(parent, className, '', () => navigate(route(id)), withIcon ? icon(id) : null);
      link.dataset.pageId = id;
      node(link, 'span', '', label);
      return link;
    }

    async function guestMark(slug = '') {
      if (isAdmin || !opened || !online || guestPending && slug) return;
      const sync = ++guestSync;
      guestPending = !!slug;
      rerenderBookmarks();
      const result = await window.lagoonGuestSites.request(slug ? 'bookmark' : 'bookmarks',
        slug ? { address: slug, enabled: !guestBookmarks.includes(slug) } : {});
      if (sync !== guestSync) return;
      guestPending = false;
      if (result.ok && Array.isArray(result.rows)) guestBookmarks = result.rows;
      else if (slug) announce(t.bookmarkError);
      rerenderBookmarks();
    }

    function rerenderBookmarks() {
      if (isAdmin) return;
      bookmarkPanel.replaceChildren();
      bookmarkToggle.disabled = !online;
      if (!online) {
        describe(star, t.save);
        star.setAttribute('aria-pressed', 'false');
        star.disabled = true;
        return;
      }
      const entry = current();
      const unavailable = !!entry.query || !!routePath(entry) || (!!entry.social?.alias && !entry.social.slug);
      const saved = entry.id === 19 && entry.social?.slug ? guestBookmarks.includes(entry.social.slug)
        : bookmarks.includes(entry.id) && !unavailable;
      describe(star, unavailable ? t.unavailableBookmark : saved ? t.remove : t.save);
      star.setAttribute('aria-pressed', String(saved));
      star.disabled = unavailable || pending !== null || guestPending;
      node(bookmarkPanel, 'strong', 'lb-panel-title', t.bookmarks);
      for (const slug of guestBookmarks) {
        const row = node(bookmarkPanel, 'div', 'lb-bookmark-row');
        const label = slug + '.sites.dl';
        const link = button(row, 'lb-panel-button', label, () => navigate(route(19, '', { slug })), 'globe');
        node(link, 'span', '', label);
        button(row, 'lb-icon', t.remove + ' · ' + label, () => guestMark(slug), 'close', 'remove-bookmark').disabled = guestPending;
      }
      if (!bookmarks.length && !guestBookmarks.length) node(bookmarkPanel, 'p', 'lb-bookmark-empty', t.emptyBookmarks);
      for (const id of bookmarks) {
        const row = node(bookmarkPanel, 'div', 'lb-bookmark-row');
        pageButton(row, 'lb-panel-button', id, title(id), true);
        const remove = button(row, 'lb-icon', t.remove + ' · ' + title(id), () => changeBookmark(id), 'close', 'remove-bookmark');
        remove.disabled = pending !== null;
      }
    }

    function clearPending() {
      if (!pending) return;
      clearTimeout(pending.timeout);
      pending = null;
    }

    function webCommand(name, id, onSend, stillNeeded = () => true) {
      const currentConnection = connection;
      return command(name, id, () => online && connection === currentConnection && stillNeeded(), onSend);
    }

    function bookmarkFailure(operation, currentConnection) {
      if (pending !== operation || !online || connection !== currentConnection) return;
      clearPending();
      rerenderBookmarks();
      announce(t.bookmarkError);
    }

    function sendBookmark(operation) {
      const currentConnection = connection;
      const fail = () => bookmarkFailure(operation, currentConnection);
      operation.refreshSent = false;
      clearTimeout(operation.timeout);
      webCommand(operation.save ? 'web-add' : 'web-remove', operation.id, () => {
        operation.timeout = setTimeout(fail, 7000);
      }, () => pending === operation).then(ok => { if (!ok) fail(); });
    }

    function changeBookmark(id) {
      if (isAdmin || !online || pending) return;
      pending = { id, save: !bookmarks.includes(id), timeout: null, interrupted: false, refreshSent: false };
      rerenderBookmarks();
      sendBookmark(pending);
    }

    function refreshBookmarks() {
      const operation = pending?.interrupted ? pending : null;
      const currentConnection = connection;
      webCommand(needsOpen ? 'web-open' : 'web-sync', undefined, () => {
        needsOpen = false;
        if (operation !== null && pending === operation) {
          clearTimeout(operation.timeout);
          operation.refreshSent = true;
          operation.timeout = setTimeout(() => bookmarkFailure(operation, currentConnection), 7000);
        }
      }).then(ok => { if (!ok && operation) bookmarkFailure(operation, currentConnection); });
    }

    function renderTabs() {
      tabStrip.replaceChildren();
      for (const tab of tabs) {
        const entry = tab.entries[tab.position];
        const label = online ? tabTitle(entry) : t.tab;
        const wrapper = node(tabStrip, 'div', 'lb-tab');
        wrapper.dataset.active = String(tab === active);
        const select = button(wrapper, 'lb-tab-select', label, () => {
          switchTab(tab);
          focusTab();
        }, online ? icon(entry.id) : 'offline');
        select.disabled = !online;
        select.setAttribute('aria-pressed', String(tab === active));
        node(select, 'span', '', label);
        const close = button(wrapper, 'lb-icon lb-tab-close', t.closeTab(label), () => {
          closeTab(tab);
          focusTab();
        }, 'close', 'close-tab');
        close.disabled = !online;
      }
      addTab.disabled = !online || tabs.length >= tabLimit;
      describe(addTab, tabs.length >= tabLimit ? t.tabLimit : t.newTab);
      const visibleTab = tabStrip.querySelector('[data-active=true]');
      if (visibleTab.offsetLeft < tabStrip.scrollLeft || visibleTab.offsetLeft + visibleTab.offsetWidth > tabStrip.scrollLeft + tabStrip.clientWidth)
        visibleTab.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    }

    function focusTab() {
      tabStrip.querySelector('[data-active=true] .lb-tab-select')?.focus({ preventScroll: true });
    }

    function newTab(report) {
      if (!online || tabs.length >= tabLimit) return;
      if (activeSite?.waitForDraft?.(() => newTab(report))) return;
      active = { entries: [route()], position: 0 };
      tabs.push(active);
      load(report);
    }

    // A round belongs to one game tab on this computer. Revisiting the same
    // site from another tab activates it instead of creating a second controller.
    function activateGameTab(entry) {
      if (isAdmin || entry.id !== 18) return false;
      const game = tabs.find(tab => tab !== active && tab.entries[tab.position].id === 18);
      if (!game) return false;
      switchTab(game);
      return true;
    }

    function leaveGame(tab) {
      window.lagoonGuestSites.drop(tab.entries[tab.position]);
      if (!isAdmin && tab.entries[tab.position].id === 18) {
        window.lagoonArcade?.clearDraft();
        window.lagoonBrowser.arcadeInput(0, 'close');
      }
    }

    function closeTab(tab) {
      if (!online) return;
      if (tab === active && activeSite?.waitForDraft?.(() => closeTab(tab))) return;
      leaveGame(tab);
      const position = tabs.indexOf(tab);
      tabs.splice(position, 1);
      if (!tabs.length) newTab(true);
      else if (tab === active) switchTab(tabs[Math.min(position, tabs.length - 1)]);
      else renderTabs();
    }

    function switchTab(tab) {
      if (!online || active === tab) return;
      if (activeSite?.waitForDraft?.(() => switchTab(tab))) return;
      active = tab;
      load(true);
    }

    function step(delta) {
      if (!online) return;
      if (activeSite?.waitForDraft?.(() => step(delta))) return;
      const index = active.position + delta;
      if (index < 0 || index >= active.entries.length) return;
      if (activateGameTab(active.entries[index])) return;
      if (active.entries[index].id !== 18 || current().id === 19) leaveGame(active);
      active.position = index;
      load(true);
    }

    function navigate(entry) {
      if (!online && entry.id !== 1 && !names[entry.id]) return;
      if (activeSite?.waitForDraft?.(() => navigate(entry))) return;
      if (activateGameTab(entry)) return;
      if (entry.id !== 18 || current().id === 19) leaveGame(active);
      if (entry.id !== current().id || address(entry) !== address(current())) {
        active.entries.splice(active.position + 1);
        active.entries.push(entry);
        if (active.entries.length > historyLimit) active.entries.shift();
        active.position = active.entries.length - 1;
      }
      load(true);
    }

    let viewEpoch=0;
    function load(report) {
      const epoch=++viewEpoch;
      const entry = current();
      const localHelp = entry.id === 1 || !!names[entry.id];
      window.lagoonGuestSites.prioritize(entry);
      activeSite?.dispose();
      activeSite = null;
      closePanels();
      announce('');
      addressInput.value = online || localHelp ? address(entry) : '';
      addressIcon.setAttribute('d', !online && !localHelp ? icons.offline : entry.query ? icons.search : icons.globe);
      addressInput.disabled = reload.disabled = home.disabled = !online;
      back.disabled = !online || active.position === 0;
      forward.disabled = !online || active.position >= active.entries.length - 1;
      renderTabs();
      rerenderBookmarks();
      page.replaceChildren();
      page.scrollTop = 0;
      if (report) unreportedPage = { entry, connection: null };
      if (!online && !localHelp) {
        delete page.dataset.site;
        delete page.dataset.pageId;
        const status = enabled ? t.offline : t.offlineDisabled;
        page.setAttribute('aria-label', status);
        const unavailable = node(page, 'div', 'lb-offline');
        unavailable.setAttribute('role', 'status');
        vector(unavailable, 'offline');
        node(unavailable, 'h1', '', status);
        node(unavailable, 'p', '', enabled ? t.reconnect : t.reconnectDisabled);
        pageButton(unavailable, 'lb-inline', 1);
        return;
      }
      const site = siteById.get(entry.id);
      page.dataset.site = site ? site.host.split('.')[0] : entry.id === 0 ? 'search' : 'help';
      page.dataset.pageId = entry.id;
      page.setAttribute('aria-label', tabTitle(entry));
      if (entry.id === 0) {
        if (entry.query) results(entry.query);
        else searchHome();
      } else if (entry.id === 19) {
        const mountGuest = () => {
          activeSite = window.lagoonGuestSites.mount(page, entry, lang, isAdmin, navigate, target => {
            const next = shortcut(target) || parse(target);
            if (typeof next !== 'string' && !next.query && !next.social?.version && next.social?.view !== 'moderate')
              navigate(next);
          });
        };
        if (opened && !suspended) {
          if (entry.social?.alias) {
            delete entry.social.slug;
            rerenderBookmarks();
            window.lagoonPlus('page_read',{address:entry.social.alias}).then(result => {
              if (!online || !opened || suspended || epoch!==viewEpoch || current()!==entry) return;
              if (!result?.ok || !result.slug) { announce(t.unknown);return; }
              entry.social.slug=result.slug;
              rerenderBookmarks();
              mountGuest();
            });
          } else mountGuest();
        }
      } else if (site) {
        if (opened) activeSite = window.lagoonSites.mount(page, site, lang, isAdmin,
          entry.social, social => navigate(route(site.id, '', social)),
          (host, social) => {
            const id = addressIds.get(host);
            if (siteById.has(id)) navigate(route(id, '', social));
          }, social => {
            if (entry !== current() || !online) return;
            entry.social = social;
            addressInput.value = address(entry);
          });
      } else if (entry.id === 1) helpHome();
      else articlePage(entry.id);
      if (online && unreportedPage?.entry === entry && unreportedPage.connection !== connection) {
        const accepted = unreportedPage;
        const currentConnection = connection;
        accepted.connection = currentConnection;
        webCommand('web-page', entry.id, () => {
          if (unreportedPage === accepted) unreportedPage = null;
        }).then(ok => {
          if (!ok && unreportedPage === accepted && connection === currentConnection) accepted.connection = null;
        });
      }
    }

    function searchForm(parent, query) {
      const form = node(parent, 'form', 'lb-search');
      vector(form, 'search');
      const field = input(form, t.prompt, searchLimit);
      field.value = query;
      const submit = node(form, 'button', 'lb-primary', t.search);
      submit.type = 'submit';
      form.addEventListener('submit', event => {
        event.preventDefault();
        if (!online) return;
        navigate(route(0, cleanQuery(field.value)));
        if (current().query) page.querySelector('.lb-results-title').focus();
      });
    }

    function searchHome() {
      const home = node(page, 'div', 'lb-home');
      const hero = node(home, 'div', 'lb-hero');
      const brand = node(hero, 'div', 'lb-brand');
      const emblem = node(brand, 'span', 'lb-emblem');
      emblem.setAttribute('aria-hidden', 'true');
      node(emblem, 'i', 'lb-sun');
      node(emblem, 'i', 'lb-wave lb-wave-back');
      node(emblem, 'i', 'lb-wave lb-wave-front');
      const wordmark = node(brand, 'h1', '', 'Lagoon ');
      node(wordmark, 'span', '', 'Search');
      node(hero, 'p', 'lb-subtitle', t.subtitle);
      searchForm(hero, '');
      const shortcuts = node(home, 'div', 'lb-quick');
      shortcuts.setAttribute('aria-label', t.shortcutTitle);
      for (const id of [1, 4, 6, 8, ...sites.map(site => site.id)]) {
        const tile = pageButton(shortcuts, 'lb-quick-link', id, title(id), true);
        vector(tile, 'arrow');
      }
    }

    function results(query) {
      const content = node(page, 'div', 'lb-results');
      searchForm(content, query);
      const heading = node(content, 'h1', 'lb-results-title', t.results);
      heading.tabIndex = -1;
      const matches = index(lang, query);
      if (opened && query.length <= 120) window.lagoonGuestSites.search(content, query, lang, navigate);
      if (opened && !isAdmin && query.length <= 120) {
        activeSite = window.lagoonSites.searchNews(content, query, rows => {
          if (!content.isConnected || !rows.length) return;
          content.querySelector('.lb-empty')?.remove();
          const group = node(content, 'div', 'lb-news-results');
          let articles = 0;
          for (const row of rows) {
            const kind = row.kind || 'news';
            if (kind === 'news' && ++articles > 5) continue;
            const entry = {
              news: () => route(16, '', { view: 'article', id: row.id }),
              post: () => route(12, '', { view: 'post', id: row.id }),
              profile: () => route(12, '', { view: 'profile', id: row.id }),
              video: () => route(13, '', { view: 'watch', id: row.id }),
            }[kind]?.();
            if (!entry) continue;
            const result = node(group, 'div', 'lb-result');
            node(result, 'span', 'lb-result-url', address(entry));
            const link = button(result, 'lb-result-title', '', () => navigate(entry));
            node(link, 'span', '', row.title);
            node(result, 'p', '', row.lead);
          }
          if (articles > 5) {
            const all = button(group, 'lb-inline', '', () => navigate(route(16, '', { view: 'search', query })));
            all.textContent = lang === 'ru' ? 'Все результаты в Caelestinus News' : 'All results in Caelestinus News';
          }
        });
      }
      if (!matches.length) {
        const empty = node(content, 'div', 'lb-empty');
        vector(empty, 'search');
        node(empty, 'h2', '', t.emptyResults);
        node(empty, 'p', '', t.tryAgain);
        pageButton(empty, 'lb-inline', 1);
      }
      for (const { id, snippet, terms } of matches) {
        const result = node(content, 'div', 'lb-result');
        node(result, 'span', 'lb-result-url', addresses[id]);
        pageButton(result, 'lb-result-title', id);
        highlight(node(result, 'p'), snippet, terms);
      }
    }

    function helpHome() {
      const content = node(page, 'div', 'lb-help');
      const mast = node(content, 'div', 'lb-help-header');
      const emblem = node(mast, 'span', 'lb-help-icon');
      vector(emblem, 'book');
      const text = node(mast, 'div');
      node(text, 'h1', '', t.help);
      node(text, 'p', '', t.helpIntro);
      for (const group of ['devices', 'apps']) {
        node(content, 'h2', 'lb-group', t[group]);
        const grid = node(content, 'div', 'lb-cards');
        names.forEach((name, id) => {
          if (!name || articles[name].group !== group) return;
          const card = pageButton(grid, 'lb-card', id, title(id), true);
          node(card.querySelector('span'), 'small', '', articles[name][lang][1]);
          vector(card, 'forward');
        });
      }
    }

    function articlePage(id) {
      const name = names[id];
      const [heading, intro, , sections] = articles[name][lang];
      const layout = node(page, 'div', 'lb-article');
      const breadcrumb = node(layout, 'div', 'lb-breadcrumb');
      pageButton(breadcrumb, 'lb-inline', 1);
      vector(breadcrumb, 'forward');
      node(breadcrumb, 'span', '', t[articles[name].group]);
      const mast = node(layout, 'div', 'lb-article-header');
      const badge = node(mast, 'span', 'lb-help-icon');
      vector(badge, icon(id));
      const header = node(mast, 'div');
      node(header, 'h1', '', heading);
      node(header, 'p', '', intro);
      const columns = node(layout, 'div', 'lb-article-columns');
      const content = node(columns, 'article');
      const toc = node(columns, 'div', 'lb-toc');
      node(toc, 'strong', '', t.contents);
      for (const [element, paragraph] of sections) {
        const subheading = node(content, 'h2', '', element);
        subheading.tabIndex = -1;
        const jump = button(toc, 'lb-inline', '', () => {
          subheading.focus({ preventScroll: true });
          subheading.scrollIntoView({ block: 'start' });
        });
        jump.textContent = element;
        node(content, 'p', '', paragraph);
      }
      const related = node(layout, 'div', 'lb-related');
      node(related, 'h2', '', t.related);
      for (const relatedName of articles[name].related) pageButton(related, 'lb-inline', names.indexOf(relatedName));
    }

    load(false);
    return {
      get opened() { return opened; },
      flush() { activeSite?.flush?.(); },
      saved() { return activeSite?.saved?.() ?? true; },
      waitForDraft(move) { return activeSite?.waitForDraft?.(move) ?? false; },
      notifications() {
        navigate(route(12, '', { view: 'notifications' }));
      },
      dlChat(id) {
        navigate(route(15, '', id ? { view: 'chat', id } : { view: 'home' }));
      },
      deepTube(view) {
        navigate(route(13, '', { view }));
      },
      news(id) {
        navigate(route(16, '', { view: 'article', id }));
      },
      twinkerPost(id) { navigate(route(12, '', { view: 'post', id })); },
      open() {
        suspended = false;
        opened = true;
        needsOpen = true;
        if (online) refreshBookmarks();
        load(true);
      },
      close() {
        // Closing the browser must also release a wallet during a network outage.
        if (opened && !isAdmin) command('web-close', undefined, () => true);
        opened = false;
        activeSite?.dispose();
        window.lagoonArcade?.clearDraft();
        window.lagoonGuestSites.close();
        activeSite = null;
        if (siteById.has(current().id)) page.replaceChildren();
        needsOpen = false;
        unreportedPage = null;
      },
      pauseGuest() {
        if (current().id === 19 && current().social?.slug) this.pause();
      },
      pause() {
        suspended = true;
        activeSite?.pause();
      },
      resume() {
        if (!suspended) return;
        suspended = false;
        if (opened && online && current().id === 19) load(false);
      },
      network(next, nextEnabled) {
        if (isAdmin || next === online && nextEnabled === enabled) return;
        enabled = nextEnabled;
        if (next === online) {
          if (!online) load(false);
          return;
        }
        online = next;
        window.lagoonGuestSites.network(next);
        connection++;
        if (!online && pending) {
          clearTimeout(pending.timeout);
          pending.interrupted = true;
          pending.refreshSent = false;
        }
        if (online && (opened || pending)) refreshBookmarks();
        load(false);
      },
      bookmarks(ids, slugs) {
        if (Array.isArray(slugs)) guestBookmarks = slugs;
        if (isAdmin || !Array.isArray(ids)) return;
        bookmarks = [...new Set(ids.filter(id => Number.isInteger(id) && id >= 0 && id < addresses.length))];
        if (pending) {
          if (bookmarks.includes(pending.id) === pending.save) clearPending();
          else if (online && pending.refreshSent) {
            // Reconcile an interrupted change with the refreshed list before retrying it.
            pending.interrupted = false;
            sendBookmark(pending);
          }
        }
        rerenderBookmarks();
      },
      networkHelp() { navigate(route(20)); },
    };
  }

  window.lagoonNetwork = (online, enabled = true, confirmed = false) => {
    const connected = online === true && enabled === true;
    networkEnabled = enabled === true;
    if (networkOnline !== connected) {
      networkOnline = connected;
      window.lagoonRoomMedia?.network(connected);
      if (!connected) {
        window.lagoonSites?.badge(0);
        window.lagoonSites?.deepTubeBadge(0);
        window.lagoonSites?.dlChatBadge(0);
      }
    }
    window.lagoonDesktop?.network(confirmed);
    playerBrowser?.network(networkOnline, networkEnabled);
  };

  window.lagoonBrowser = {
    arcadeInput(round, action) {
      const release = ['leftup', 'rightup', 'downup', 'pause', 'close'].includes(action);
      if (!Number.isSafeInteger(round) || round < 0 || !release && (!networkOnline || queued >= 12)) return;
      const name = 'web-arcade.' + round + '.' + action;
      // Preserve key order on the bridge. Retry releases on a full host queue so
      // an unrelated upload cannot leave a movement key held down.
      const current = networkOnline;
      const send = () => command(name, undefined, () => release || current && networkOnline);
      send().then(ok => { if (!ok && release) return send(); });
    },
    tradeActivity() {
      if (networkOnline) command('web-activity', undefined, () => networkOnline);
    },
    get online() { return networkOnline; },
    get networkEnabled() { return networkEnabled; },
    networkControl(action, current) {
      if (!['enable', 'disable', 'check'].includes(action)) return Promise.resolve(false);
      return command('web-net-' + action, undefined, current);
    },
    networkHelp() { playerBrowser?.networkHelp(); },
    flush() { playerBrowser?.flush(); },
    saved() { return playerBrowser?.saved() ?? true; },
    mount(host, language) {
      playerBrowser = mount(host, language);
      return playerBrowser;
    },
    bookmarks(ids, slugs) {
      playerBrowser?.bookmarks(ids, slugs);
    },
    notifications() {
      playerBrowser?.notifications();
    },
    dlChat(id = 0) {
      playerBrowser?.dlChat(id);
    },
    deepTube(view = 'new') {
      playerBrowser?.deepTube(view);
    },
    news(id) { playerBrowser?.news(id); },
    twinkerPost(id) { playerBrowser?.twinkerPost(id); },
    admin(language) {
      if (adminBrowser) return;
      for (const id of ['desktop', 'camera-header', 'gallery-content', 'gallery-footer'])
        document.getElementById(id).hidden = true;
      const host = node(document.body, 'div', 'lb-admin');
      adminBrowser = mount(host, language, true);
      adminBrowser.open();
    },
  };
})();
