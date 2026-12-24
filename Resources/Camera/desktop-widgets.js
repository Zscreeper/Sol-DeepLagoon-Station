(() => {
  'use strict';
  const labels = {
    ru: {
      clock: 'Станционные часы', rates: 'Курсы DeepTrade', headlines: 'Новости', frame: 'Фоторамка',
      twinker: 'Публичная лента Twinker', calendar: 'Календарь', notes: 'Облачные заметки', gallery: 'Галерея устройства',
      startup: 'Звук запуска', shutdown: 'Звук выключения', silent: 'Без звука', chime: 'Перезвон',
      double: 'Два сигнала', beep: 'Короткий сигнал', apply: 'Применить', preview: 'Прослушать',
      none: 'Нет доступных файлов', choose: 'Фотография из Lagoon Drive', noFrame: 'Выберите фотографию в настройках виджетов.',
      network: 'Диагностика LagoonNet', ping: 'Проверить связь', checking: 'Проверка…',
      offline: 'Нет покрытия LagoonNet. Перейдите в зону связи или проверьте радиомаяк.',
      partial: 'Сеть доступна. Подключение к хранилищу сейчас недоступно.',
      ready: 'Хранилище отвечает', saved: 'Сохранено', preferences: 'Оформление рабочего стола', idle: 'Ожидание данных…',
      unavailable: 'Данные недоступны', emptyNews: 'Нет опубликованных новостей', emptyTwinker: 'Нет публичных публикаций',
      emptyNotes: 'Нет облачных заметок', emptyGallery: 'В галерее пока нет файлов', add: 'Добавить виджет', remove: 'Убрать',
      type: 'Вид виджета', count: 'Виджеты', refresh: 'Обновить настройки', utc: 'UTC',
      ship: 'Мои шаттлы', weather: 'Обстановка вокруг борта', parked: 'На парковке', active: 'В игре', flight: 'Прыжок',
      noShips: 'У этого персонажа нет доступных сведений о шаттлах.', calm: 'Датчики не отмечают опасных явлений.',
      dust: 'Космическая пыль', plasma: 'Плазменные возмущения', radiation: 'Излучение',
      announcements: 'Объявления о мероприятиях', noEvents: 'Нет опубликованных объявлений.', rotate: 'Менять фотографии из моих файлов',
    },
    en: {
      clock: 'Station clock', rates: 'DeepTrade rates', headlines: 'News', frame: 'Photo frame',
      twinker: 'Public Twinker feed', calendar: 'Calendar', notes: 'Cloud notes', gallery: 'Device gallery',
      startup: 'Startup sound', shutdown: 'Shutdown sound', silent: 'Silent', chime: 'Chime',
      double: 'Double tone', beep: 'Short tone', apply: 'Apply', preview: 'Play',
      none: 'No files available', choose: 'Photo from Lagoon Drive', noFrame: 'Choose a photo in widget settings.',
      network: 'LagoonNet diagnostics', ping: 'Check connection', checking: 'Checking…',
      offline: 'No LagoonNet coverage. Move into range or check the radio beacon.',
      partial: 'The network is available. The file service is currently unavailable.',
      ready: 'File service responding', saved: 'Saved', preferences: 'Desktop appearance', idle: 'Waiting for data…',
      unavailable: 'Data unavailable', emptyNews: 'No published news', emptyTwinker: 'No public posts',
      emptyNotes: 'No cloud notes', emptyGallery: 'The gallery is empty', add: 'Add widget', remove: 'Remove',
      type: 'Widget type', count: 'Widgets', refresh: 'Reload settings', utc: 'UTC',
      ship: 'My shuttles', weather: 'Local space conditions', parked: 'Parked', active: 'Active', flight: 'FTL jump',
      noShips: 'No shuttle information is available for this character.', calm: 'The sensors report quiet conditions.',
      dust: 'Space dust', plasma: 'Plasma disturbances', radiation: 'Radiation',
      announcements: 'Event announcements', noEvents: 'No published announcements.', rotate: 'Rotate photos from my files',
    },
  };
  const make = (parent, tag, cls = '', body = '') => {
    const node = document.createElement(tag);
    node.className = cls;
    node.textContent = body;
    parent.append(node);
    return node;
  };
  const button = (parent, label, action) => {
    const element = make(parent, 'button', '', label);
    element.type = 'button';
    element.onclick = action;
    return element;
  };
  const widgetKeys = ['clock', 'rates', 'headlines', 'frame', 'twinker', 'calendar', 'notes', 'gallery', 'ship', 'weather'];
  const ringtoneKeys = ['silent', 'chime', 'double', 'beep'];
  const sourceWidgetMask = { rates: 2, headlines: 4, twinker: 8, calendar: 16, notes: 32, ship: 64, weather: 128 };
  const empty = () => ({ Layout: [], Startup: 0, Shutdown: 0, Limit: 0, Version: 0 });
  let t = labels.ru;
  let board, controls, widgets = [];
  let data = empty(), stateReady = false, generation = 0, startupPlayed = false;
  let stationTime = '', files = [], refresh, frameObserver, frameQueue = Promise.resolve();
  let online = false, twinkerEpoch = 0, twinkerRefresh;
  let photoList;
  const rotating = [];
  const images = new Map();
  const frames = new Map();
  const req = (name, args) => window.lagoonDrive.request(name, args);

  function play(value) {
    if (value) window.camera.playDesktopTone(value);
  }

  function clearFrames() {
    frameObserver?.disconnect();
    rotating.splice(0).forEach(clearInterval);
    photoList = null;
    for (const { url } of images.values()) URL.revokeObjectURL(url);
    frames.clear();
    images.clear();
  }

  function renderFrame(widget, target, epoch) {
    if (!widget.Source && !widget.Rotate) {
      target.textContent = t.noFrame;
      return;
    }
    const showPhoto = id => {
      frameQueue = frameQueue.catch(() => {}).then(async () => {
        if (generation !== epoch || !target.isConnected) return;
        try {
          let asset = images.get(id);
          if (!asset) {
            const result = await window.lagoonDrive.readMedia('read', { id });
            if (generation !== epoch || !target.isConnected) return;
            asset = {
              url: URL.createObjectURL(new Blob([result.blob], { type: 'image/jpeg' })),
              title: result.entry.Name, credits: result.credits,
            };
            images.set(id, asset);
          }
          target.replaceChildren();
          const image = make(target, 'img');
          image.src = asset.url;
          image.alt = asset.title;
          if (asset.credits.length)
            make(target, 'small', '', asset.credits.map(item => item.Title + ' — ' + item.Author).join(' · '));
        } catch (error) {
          if (generation === epoch && target.isConnected) target.textContent = window.lagoonDrive.errorText(error);
        }
      });
    };
    const show = async () => {
      if (!widget.Rotate) return showPhoto(widget.Source);
      if (widget.Source) showPhoto(widget.Source);
      try {
        photoList ||= req('frames', {});
        const { rows } = await photoList;
        if (generation !== epoch || !target.isConnected) return;
        const candidates = [...new Set([widget.Source, ...(rows || []).map(row => row.id)])].filter(Boolean).slice(0, 8);
        if (!candidates.length) { target.textContent = t.noFrame; return; }
        if (!widget.Source) showPhoto(candidates[0]);
        if (candidates.length < 2) return;
        let current = 0;
        rotating.push(setInterval(() => {
          if (document.hidden || generation !== epoch || !target.isConnected || !target.getClientRects().length) return;
          current = (current + 1) % candidates.length;
          showPhoto(candidates[current]);
        }, 20_000));
      } catch (error) {
        if (!widget.Source && generation === epoch && target.isConnected) target.textContent = window.lagoonDrive.errorText(error);
      }
    };
    frames.set(target, { show });
    frameObserver.observe(target);
  }

  function rows(target, list, emptyText, title, action) {
    target.replaceChildren();
    if (!list.length) make(target, 'span', '', emptyText);
    for (const item of list) button(target, title(item), () => action(item));
  }

  const browser = callback => {
    window.lagoonDesktop.launch('browser');
    callback(window.lagoonBrowser);
  };

  function showGallery(target) {
    rows(target, files.slice(0, 4), t.emptyGallery, file => window.camera.fileLabel(file), file => {
      window.lagoonDesktop.launch('gallery');
      window.camera.preview(file.id);
    });
  }

  async function refreshLive(mask) {
    const epoch = generation;
    const publicFeed = twinkerEpoch;
    try {
      const result = await req('widgets', { offset: mask });
      if (epoch !== generation) return;
      for (const { Kind, target } of widgets) {
        if (!(mask & (sourceWidgetMask[Kind] || 0))) continue;
        switch (Kind) {
          case 'rates': {
            target.replaceChildren();
            const rates = result.market?.assets || [];
            if (!rates.length) make(target, 'span', '', t.unavailable);
            for (const asset of rates) {
              const row = make(target, 'p');
              make(row, 'strong', '', asset.symbol);
              make(row, 'span', '', new Intl.NumberFormat(undefined, { maximumFractionDigits: 6 }).format(asset.price));
            }
            break;
          }
          case 'headlines':
            rows(target, result.headlines || [], t.emptyNews, news => news.title, news => browser(app => app.news(news.id)));
            break;
          case 'twinker':
            if (publicFeed !== twinkerEpoch) break;
            rows(target, result.twinker || [], t.emptyTwinker, post => '@' + post.login + (post.title ? ' · ' + post.title : ''),
              post => browser(app => app.twinkerPost(post.id)));
            break;
          case 'notes':
            rows(target, result.notes || [], t.emptyNotes, note => note.title, note => window.lagoonDrive.openNote(note.id));
            break;
          case 'calendar':
            target.textContent = new Intl.DateTimeFormat(undefined, { dateStyle: 'full', timeZone: 'UTC' })
              .format(new Date(result.date)) + ' · ' + t.utc;
            if (result.events) {
              make(target, 'h4', '', t.announcements);
              rows(make(target, 'div'), result.events, t.noEvents, event =>
                new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' }).format(new Date(event.published * 1000)) + ' · ' + event.title,
              event => browser(app => app.news(event.id)));
            }
            break;
          case 'ship':
            target.replaceChildren();
            if (!result.ships?.length) make(target, 'span', '', t.noShips);
            for (const ship of result.ships || []) make(target, 'p', '', `${ship.name} · ${t[ship.status] || t.unavailable}`);
            break;
          case 'weather': {
            const weather = result.weather;
            const hazards = ['dust', 'plasma', 'radiation'].filter(kind => weather?.[kind]);
            target.textContent = weather ? hazards.length ? hazards.map(kind => t[kind]).join(' · ') : t.calm : t.unavailable;
            break;
          }
        }
      }
    } catch {
      if (epoch === generation) {
        for (const { Kind, target } of widgets)
          if (mask & (sourceWidgetMask[Kind] || 0)) target.textContent = t.unavailable;
      }
    }
  }

  function display() {
    const epoch = ++generation;
    clearInterval(refresh);
    clearTimeout(twinkerRefresh);
    clearFrames();
    board.replaceChildren();
    widgets = [];
    frameObserver = new IntersectionObserver(entries => {
      for (const item of entries) {
        if (!item.isIntersecting) continue;
        frameObserver.unobserve(item.target);
        frames.get(item.target)?.show();
      }
    }, { root: board });
    let mask = 0;
    for (const widget of data.Layout) {
      const card = make(board, 'section', 'os-widget');
      make(card, 'h3', '', t[widget.Kind]);
      const target = make(card, 'div', 'os-widget-content', t.idle);
      widgets.push({ ...widget, target });
      if (widget.Kind === 'clock') target.textContent = stationTime;
      else if (widget.Kind === 'gallery') showGallery(target);
      else if (!online) target.textContent = t.unavailable;
      else if (widget.Kind === 'frame') renderFrame(widget, target, epoch);
      else mask |= sourceWidgetMask[widget.Kind] || 0;
    }
    if (online && mask) {
      void refreshLive(mask);
      refresh = setInterval(() => { if (!document.hidden) void refreshLive(mask); }, 60_000);
    }
  }

  function sectionField(parent, label) {
    const row = make(parent, 'label');
    make(row, 'span', '', label);
    return row;
  }

  function selectType(parent, value) {
    const select = make(sectionField(parent, t.type), 'select');
    for (const key of widgetKeys) select.add(new Option(t[key], key));
    select.value = value;
    return select;
  }

  function settings(success = false) {
    if (!controls) return;
    const epoch = generation;
    controls.replaceChildren();
    const status = make(controls, 'p', 'drive-status', success ? t.saved : '');
    status.setAttribute('role', 'status');
    if (!online || !stateReady) {
      status.textContent = online ? t.idle : t.offline;
      return;
    }

    const layout = data.Layout.map(item => ({ ...item }));
    let nextId = Math.max(0, ...layout.map(widget => widget.Id));
    const list = make(controls, 'div', 'os-widget-list');
    const count = make(controls, 'span', 'drive-detail');
    const options = make(controls, 'div', 'os-widget-option');
    const kind = selectType(options, 'clock');
    const add = button(options, t.add, () => {
      layout.push({ Id: ++nextId, Kind: kind.value, Source: 0 });
      renderLayout();
    });
    let photos = null;
    let loadingPhotos = false;
    function renderLayout() {
      list.replaceChildren();
      count.textContent = t.count + ' · ' + layout.length + '/' + data.Limit;
      const added = layout.filter(widget => !data.Layout.some(saved => saved.Id === widget.Id)).length;
      add.disabled = layout.length >= data.Limit || added > data.Limit;
      for (const [index, widget] of layout.entries()) {
        const row = make(list, 'div', 'os-widget-option');
        const type = selectType(row, widget.Kind);
        type.onchange = () => {
          widget.Kind = type.value;
          widget.Source = 0;
          widget.Rotate = false;
          renderLayout();
        };
        button(row, t.remove, () => { layout.splice(index, 1); renderLayout(); });
        if (widget.Kind !== 'frame') continue;
        const frame = make(sectionField(list, t.choose), 'select');
        frame.add(new Option(t.none, '0'));
        for (const photo of photos || []) frame.add(new Option(photo.name, photo.id));
        if (widget.Source > 0 && !photos?.some(photo => photo.id === widget.Source))
          frame.add(new Option(String(widget.Source), widget.Source));
        frame.value = String(widget.Source);
        frame.onchange = () => { widget.Source = Number(frame.value); };
        const rotate = make(sectionField(list, t.rotate), 'input');
        rotate.type = 'checkbox';
        rotate.checked = !!widget.Rotate;
        rotate.onchange = () => { widget.Rotate = rotate.checked; };
      }
      if (!photos && !loadingPhotos && layout.some(widget => widget.Kind === 'frame')) {
        loadingPhotos = true;
        req('frames', {}).then(result => {
          if (epoch !== generation || !list.isConnected) return;
          photos = result.rows;
          renderLayout();
        }).catch(error => {
          if (epoch === generation && list.isConnected) status.textContent = window.lagoonDrive.errorText(error);
        });
      }
    }
    renderLayout();

    const tones = ['startup', 'shutdown'].map((key, index) => {
      const row = make(controls, 'div', 'os-widget-option');
      const select = make(sectionField(row, t[key]), 'select');
      for (const [id, label] of ringtoneKeys.entries()) select.add(new Option(t[label], id));
      select.value = index ? data.Shutdown : data.Startup;
      button(row, t.preview, () => play(Number(select.value)));
      return select;
    });
    const actions = make(controls, 'div', 'drive-actions');
    const apply = button(actions, t.apply, async () => {
      apply.disabled = true;
      status.textContent = t.checking;
      try {
        const result = await req('settings_save', {
          version: data.Version, text: JSON.stringify(layout), slot: Number(tones[0].value), file: Number(tones[1].value),
        });
        if (generation !== epoch) return;
        data = result.state;
        window.camera.setDesktopShutdown(data.Shutdown);
        display();
        settings(true);
      } catch (error) {
        status.textContent = window.lagoonDrive.errorText(error);
      } finally {
        apply.disabled = false;
      }
    });
    button(actions, t.refresh, async () => {
      try {
        const result = await req('settings', {});
        if (epoch === generation) initial(result.state);
      } catch (error) {
        if (epoch === generation) status.textContent = window.lagoonDrive.errorText(error);
      }
    });
    button(actions, t.preferences, () => window.lagoonDesktop.launch('appearance'));
  }

  function initial(state) {
    if (!online || !board) return;
    const legacy = widgetKeys.slice(0, 4).flatMap((Kind, index) => state.Widgets & (1 << index)
      ? [{ Id: index + 1, Kind, Source: Kind === 'frame' ? state.Frame : 0 }] : []);
    data = { ...empty(), ...state, Layout: state.Layout || legacy };
    window.camera.setDesktopShutdown(data.Shutdown);
    stateReady = true;
    display();
    settings();
    if (!startupPlayed) {
      startupPlayed = true;
      play(data.Startup);
    }
  }

  function network(connected) {
    online = connected;
    if (!online) {
      stateReady = false;
      data = empty();
      display();
      settings();
    }
  }

  window.addEventListener('lagoon-art-hidden', ({ detail }) => {
    for (const [id, image] of images) {
      if (!image.credits.some(credit => credit.key === detail)) continue;
      URL.revokeObjectURL(image.url);
      images.delete(id);
      for (const [target, frame] of frames)
        if (frame.id === id) target.textContent = t.unavailable;
    }
  });

  window.lagoonDesktopWidgets = {
    init(workspace, language) {
      t = labels[language] || labels.ru;
      board = make(workspace, 'aside', 'os-widgets');
      board.setAttribute('aria-label', t.preferences);
    },
    invalidateTwinker() {
      if (!online || !widgets.some(widget => widget.Kind === 'twinker')) return;
      twinkerEpoch++;
      for (const { Kind, target } of widgets)
        if (Kind === 'twinker') target.textContent = t.idle;
      clearTimeout(twinkerRefresh);
      twinkerRefresh = setTimeout(() => void refreshLive(8), 250);
    },
    network, initial,
    update(next) {
      if (files === next.files) return;
      files = next.files || [];
      for (const { Kind, target } of widgets)
        if (Kind === 'gallery') showGallery(target);
    },
    reset() {
      startupPlayed = false;
      window.camera.setDesktopShutdown(0);
      network(false);
      network(window.lagoonBrowser.online);
    },
    mount(host) {
      controls = host;
      controls.classList.add('os-widget-settings');
      settings();
    },
    diagnostics(host) {
      const section = make(host, 'section', 'os-widget-settings');
      make(section, 'h3', '', t.network);
      const status = make(section, 'p', 'drive-status');
      status.setAttribute('role', 'status');
      const ping = button(section, t.ping, async () => {
        ping.disabled = true;
        status.textContent = t.checking;
        const start = performance.now();
        try {
          await req('settings', {});
          status.textContent = t.ready + ' · ' + Math.round(performance.now() - start) + ' ms';
        } catch {
          status.textContent = online ? t.partial : t.offline;
        } finally {
          ping.disabled = false;
        }
      });
    },
    clock(text) {
      stationTime = text;
      for (const { Kind, target } of widgets)
        if (Kind === 'clock') target.textContent = text;
    },
  };
})();
