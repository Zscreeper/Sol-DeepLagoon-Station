(() => {
  'use strict';
  const $ = id => document.getElementById(id);
  let previewTimer, previewChat = 0;
  function clearPreview() {
    clearTimeout(previewTimer);
    const card = $('dlchat-preview');
    card.hidden = true;
    card.querySelector('strong').textContent = card.querySelector('span').textContent = '';
    previewChat = 0;
  }

  function openDLChat(chat) {
    clearPreview();
    if (!window.lagoonBrowser.online) return;
    launch('browser');
    window.lagoonBrowser.dlChat(chat);
  }

  const labels = {
    ru: {
      drive: 'Файлы', widgets: 'Виджеты', workshop: 'Мастерская',
      gallery: 'Галерея', camera: 'Камера', notes: 'Заметки', calculator: 'Калькулятор', system: 'Устройство', appearance: 'Оформление', browser: 'Браузер', deeptube: 'DeepTube',
      minimize: 'Свернуть', maximize: 'Развернуть', restore: 'Восстановить', close: 'Закрыть',
      apps: 'Приложения', clock: 'Станционное время', storage: 'Память', files: 'Файлов в галерее',
      desktop: 'Стационарный ПК', laptop: 'Ноутбук Aurora', mains: 'От сети', power: 'Питание',
      media: 'Медиаканал', enabled: 'Подключён', disabled: 'Отключён', mb: 'Qb',
      network: 'Сеть', networkOnline: 'В сети', networkOffline: 'Нет сети',
      networkDisabled: 'Отключена пользователем', networkEnable: 'Включить LagoonNet', networkDisable: 'Отключить LagoonNet',
      networkCheck: 'Проверить подключение', networkChecking: 'Проверка…', networkChecked: 'Проверка завершена.', networkFailed: 'Компьютер не подтвердил запрос. Повторите попытку.',
      networkAvailable: 'Покрытие LagoonNet доступно. Сайты и облачные файлы можно открыть.',
      networkMissing: 'LagoonNet не отвечает. Проверьте покрытие и питание сетевого оборудования.',
      networkPaused: 'Подключение отключено для вас на этом устройстве. Локальные приложения доступны.',
      networkHelp: 'Справка по LagoonNet',
      linked: 'Привязка камеры', active: 'Есть', unlinked: 'Нет', import: 'Открыть галерею',
      connect: 'Примените камеру к компьютеру, затем установите её на штатив.',
      mounted: 'Камера на штативе. Для копирования файлов возьмите её в руку и примените к компьютеру.',
      mount: 'Установите привязанную камеру на штатив.',
      connected: 'Камера в руке. Откройте галерею для копирования файлов.',
      lid: 'Чтобы сохранить заряд, закройте крышку через контекстное меню ноутбука.',
      unsaved: 'Не все изменения сохранились. Выйти и потерять последние изменения?',
      stay: 'Вернуться', leave: 'Выйти без сохранения',
    },
    en: {
      drive: 'Files', widgets: 'Widgets', workshop: 'Workshop',
      gallery: 'Gallery', camera: 'Camera', notes: 'Notes', calculator: 'Calculator', system: 'Device', appearance: 'Appearance', browser: 'Browser', deeptube: 'DeepTube',
      minimize: 'Minimize', maximize: 'Maximize', restore: 'Restore', close: 'Close',
      apps: 'Applications', clock: 'Station time', storage: 'Storage', files: 'Gallery files',
      desktop: 'Desktop computer', laptop: 'Aurora laptop', mains: 'AC power', power: 'Power',
      media: 'Media channel', enabled: 'Connected', disabled: 'Disconnected', mb: 'Qb',
      network: 'Network', networkOnline: 'Connected', networkOffline: 'No connection',
      networkDisabled: 'Disabled by you', networkEnable: 'Enable LagoonNet', networkDisable: 'Disable LagoonNet',
      networkCheck: 'Check connection', networkChecking: 'Checking…', networkChecked: 'Connection checked.', networkFailed: 'The computer did not confirm the request. Try again.',
      networkAvailable: 'LagoonNet coverage is available. You can open websites and cloud files.',
      networkMissing: 'LagoonNet is unavailable. Check coverage and power to network equipment.',
      networkPaused: 'Your connection is disabled on this device. Local apps are available.',
      networkHelp: 'LagoonNet Help',
      linked: 'Camera link', active: 'Active', unlinked: 'None', import: 'Open gallery',
      connect: 'Use a camera on the computer, then mount it on a tripod.',
      mounted: 'Camera mounted. To copy files, take it in hand and use it on the computer.',
      mount: 'Mount the linked camera on a tripod.',
      connected: 'Camera in hand. Open the gallery to copy files.',
      lid: 'To save power, close the lid using the laptop’s context menu.',
      unsaved: 'Some changes have not been saved. Exit and lose the latest changes?',
      stay: 'Go back', leave: 'Exit without saving',
    },
  };
  // Only these built-in applications can mount inside the trusted device document.
  labels.ru.studio = labels.en.studio = 'DeepTube Studio';
  const apps = {
    drive: { size: [720, 465], glyph: '<path d="M4 9h9l3 3h12v14H4ZM4 9V6h9l3 3h10v3"/>' },
    widgets: { size: [510, 420], glyph: '<rect x="4" y="4" width="10" height="10" rx="2"/><rect x="18" y="4" width="10" height="10" rx="2"/><rect x="4" y="18" width="10" height="10" rx="2"/><rect x="18" y="18" width="10" height="10" rx="2"/>' },
    workshop: { size: [740, 520], glyph: '<path d="m8 26-3-3L20 8l-1-3 3-2 2 4 4 2-2 3-3-1zM8 5l19 19-3 3L5 8z"/>' },
    gallery: { size: [785, 452], glyph: '<rect x="4" y="5" width="24" height="22" rx="4"/><circle cx="12" cy="12" r="2"/><path d="m5 23 6-5 5 4 6-8 6 6"/>' },
    camera: { size: [420, 374], glyph: '<path d="M5 10h5l2-4h8l2 4h5q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V12q0-2 2-2Z"/><circle cx="16" cy="18" r="5"/><path d="M24 14h1"/>' },
    notes: { size: [615, 382], glyph: '<path d="M7 5h18v17l-5 6H7Z M20 28v-6h5 M11 11h10m-10 5h10m-10 5h5 M12 3v4m8-4v4"/>' },
    calculator: { size: [290, 381], glyph: '<rect x="6" y="3" width="20" height="26" rx="3"/><path d="M10 8h12v4H10zM11 17h1m4 0h1m4 0h1m-11 4h1m4 0h1m4 0v4m-10 0h1m4 0h1"/>' },
    appearance: { size: [712, 480], glyph: '<path d="M26 18c-2 2-4 0-7 2-3 2 3 8-4 8A12 12 0 1 1 28 15q0 2-2 3Z"/><circle cx="10" cy="17" r="1.5"/><circle cx="13" cy="11" r="1.5"/><circle cx="20" cy="11" r="1.5"/>' },
    system: { size: [384, 344], glyph: '<rect x="3" y="5" width="26" height="18" rx="3"/><path d="M16 23v4m-6 0h12M16 18v-5m0-4v.5"/>' },
    network: { size: [420, 286], glyph: '<path d="M5 11a18 18 0 0 1 22 0m-18 5a12 12 0 0 1 14 0m-10 5a5 5 0 0 1 6 0m-3 4h.01"/>' },
    browser: { size: [876, 584], glyph: '<circle cx="16" cy="16" r="11"/><ellipse cx="16" cy="16" rx="5" ry="11"/><path d="M5 16h22M7 10h18M7 22h18"/>' },
    studio: { size: [740, 520], glyph: '<rect x="4" y="6" width="24" height="20" rx="4"/><path d="M9 6v20m14-20v20M4 13h5m14 0h5M4 19h5m14 0h5M14 12l6 4-6 4z"/>' },
    deeptube: { glyph: '<rect x="7" y="7" width="18" height="18" rx="4" transform="rotate(-12 16 16)"/><rect x="12" y="12" width="8" height="8" rx="1" transform="rotate(-12 16 16)"/>' },
  };
  const windows = new Map();
  const workspace = $('workspace');
  let t, language, device;
  let active;
  const make = (parent, tag, cls, text) => {
    const node = document.createElement(tag);
    node.className = cls;
    if (text) node.textContent = text;
    parent.append(node);
    return node;
  };
  function icon(parent, name) {
    const glyph = make(parent, 'span', 'os-icon ' + name);
    glyph.dataset.application=name;
    glyph.innerHTML = '<svg viewBox="0 0 32 32" aria-hidden="true">' + apps[name].glyph + '</svg>';
    window.lagoonGlyph?.(glyph);
  }
  function button(parent, cls, label, action) {
    const node = make(parent, 'button', cls);
    node.title = label;
    node.setAttribute('aria-label', label);
    node.onclick = action;
    return node;
  }
  function menu(show) {
    $('launcher').hidden = !show;
    $('home').setAttribute('aria-expanded', String(show));
  }
  function focus(win) {
    menu(false);
    if (active === win) return;
    if (active) {
      if (active.browser) {
        window.lagoonSites?.arcadeBlur();
        active.browser.pauseGuest?.();
      }
      active.el.classList.remove('front');
      active.task.classList.remove('front');
    }
    active = win;
    if (!win) return;
    // Do not reparent a focused window. It may contain a selection or a playing video.
    let z = 1;
    for (const other of [...windows.values()].sort((a, b) => a.z - b.z)) {
      if (other !== win) other.el.style.zIndex = other.z = z++;
    }
    win.el.style.zIndex = win.z = z;
    win.el.classList.add('front');
    win.task.classList.add('front');
    win.el.dispatchEvent(new Event('os-foreground'));
    win.browser?.resume?.();
  }
  function hide(win, close) {
    if (close && win.browser?.waitForDraft(() => hide(win, true))) return;
    if (win.name === 'gallery') $('video').pause();
    if (win.name === 'notes') window.lagoonNotes.flush();
    if (close && win.name === 'drive') window.lagoonDrive.close();
    if (close && win.name === 'studio') {
      win.host.replaceChildren();
      win.mounted = false;
    }
    if (close && win.name === 'workshop') {
      window.lagoonWorkshop?.dispose();
      win.mounted = false;
    }
    win.browser?.pause();
    if (close) win.browser?.close();
    if (close && win.name === 'appearance') window.lagoonStyle.close();
    win.el.hidden = true;
    win.task.hidden = close;
    if (active === win) {
      const highest = [...windows.values()].filter(w => !w.el.hidden).sort((a, b) => b.z - a.z)[0];
      focus(highest);
    }
  }
  function place(win) {
    const width = Math.min(workspace.clientWidth, win.width);
    const height = Math.min(workspace.clientHeight, win.height);
    win.x = Math.min(Math.max(0, win.x), workspace.clientWidth - width);
    win.y = Math.min(Math.max(0, win.y), workspace.clientHeight - height);
    Object.assign(win.el.style, {
      width: width + 'px', height: height + 'px', left: win.x + 'px', top: win.y + 'px',
    });
  }
  function controls(win, bar) {
    const toggle = () => {
      const full = win.el.classList.toggle('maximized');
      expand.textContent = full ? '❐' : '□';
      expand.title = full ? t.restore : t.maximize;
      expand.setAttribute('aria-label', expand.title);
      if (!full) place(win);
    };
    button(bar, 'os-control', t.minimize, () => hide(win, false)).textContent = '−';
    const expand = button(bar, 'os-control', t.maximize, toggle);
    expand.textContent = '□';
    button(bar, 'os-control os-close', t.close, () => hide(win, true)).textContent = '×';
    bar.ondblclick = e => { if (!e.target.closest('button')) toggle(); };
    bar.onpointerdown = e => {
      if (e.button !== 0 || e.target.closest('button') || win.el.classList.contains('maximized')) return;
      const dx = e.clientX - win.x, dy = e.clientY - win.y;
      bar.setPointerCapture(e.pointerId);
      bar.onpointermove = move => {
        if (!bar.hasPointerCapture(move.pointerId)) return;
        win.x = move.clientX - dx;
        win.y = move.clientY - dy;
        place(win);
      };
      bar.onlostpointercapture = () => { bar.onpointermove = null; };
    };
  }
  function showStudio(win) {
    win.host.replaceChildren();
    win.mounted = true;
    const sheet = make(win.host, 'div', 'lw');
    const body = make(sheet, 'div', 'lw-body');
    if (!window.lagoonBrowser.online) {
      make(body, 'p', 'lw-status', t.networkOffline);
      return;
    }
    window.lagoonStudio.edit(body);
  }
  function launch(name) {
    if (name === 'deeptube') {
      launch('browser');
      window.lagoonBrowser.deepTube();
      return;
    }
    if (!windows.has(name)) {
      const [width, height] = apps[name].size;
      const offset = (windows.size % 4) * 17;
      const el = make(workspace, 'div', 'os-window');
      el.dataset.app = name;
      el.setAttribute('role', 'group');
      el.setAttribute('aria-label', t[name]);
      const bar = make(el, 'div', 'os-title');
      icon(bar, name);
      make(bar, 'strong', 'space', t[name]);
      const host = make(el, 'div', 'os-content');
      const task = button($('tasks'), 'os-task', t[name], () => {
        if (active === win) hide(win, false);
        else launch(name);
      });
      icon(task, name);
      make(task, 'span', 'os-label', t[name]);
      const win = { name, el, task, width, height, z: 0,
        x: Math.round((workspace.clientWidth - width) / 2) + offset,
        y: Math.round((workspace.clientHeight - height) / 2) + offset };
      windows.set(name, win);
      el.addEventListener('pointerdown', () => focus(win), true);
      el.addEventListener('focusin', () => focus(win));
      controls(win, bar);
      place(win);
      switch (name) {
        case 'gallery':
          host.append($('gallery-content'), $('gallery-footer'));
          break;
        case 'camera':
          make(host, 'h2', '', t.camera);
          make(host, 'p', 'os-muted').id = 'camera-hint';
          button(host, 'os-import', t.import, () => launch('gallery')).textContent = t.import;
          host.append($('stream'));
          $('stream').open = true;
          const studio = language === 'en' ? 'Open DeepTube Studio' : 'Открыть студию DeepTube';
          button(host, 'os-import', studio, () => {
            launch('browser');
            window.lagoonBrowser.deepTube('studio');
          }).textContent = studio;
          break;
        case 'system':
          make(host, 'h2', '', device.laptop ? t.laptop : t.desktop);
          for (const key of ['storage', 'files', 'power', 'network', 'media', 'linked']) {
            const row = make(host, 'div', 'os-property');
            make(row, 'span', '', t[key]);
            make(row, 'b', '').id = 'os-' + key;
          }
          if (device.laptop) make(host, 'p', 'os-muted', t.lid);
          button(host, 'os-import', t.network, () => launch('network')).textContent = t.network;
          window.lagoonDesktopWidgets?.diagnostics(host);
          break;
        case 'network': {
          make(host, 'h2', '', 'LagoonNet');
          make(host, 'strong', '').id = 'network-status';
          make(host, 'p', 'os-muted').id = 'network-details';
          const actions = make(host, 'div', 'os-network-actions');
          button(actions, 'os-import', t.networkEnable, () => changeNetwork(window.lagoonBrowser.networkEnabled ? 'disable' : 'enable')).id = 'network-toggle';
          button(actions, 'os-import', t.networkCheck, () => changeNetwork('check')).id = 'network-check';
          button(actions, 'os-import', t.networkHelp, () => {
            launch('browser');
            window.lagoonBrowser.networkHelp();
          }).textContent = t.networkHelp;
          make(host, 'p', 'os-muted').id = 'network-result';
          $('network-result').setAttribute('role', 'status');
          break;
        }
        case 'drive': window.lagoonDrive.mount(host, language); break;
        case 'widgets': window.lagoonDesktopWidgets.mount(host); break;
        case 'studio':
        case 'workshop': win.host = host; break;
        case 'notes': window.lagoonNotes.mount(host, language); break;
        case 'appearance': window.lagoonStyle.mount(host, language); break;
        case 'calculator': window.lagoonCalculator.mount(host, language); break;
        case 'browser': win.browser = window.lagoonBrowser.mount(host, language); break;
      }
      indicators();
    }
    const win = windows.get(name);
    if (win.browser && !win.browser.opened) win.browser.open();
    win.el.hidden = win.task.hidden = false;
    if (name === 'appearance') window.lagoonStyle.show();
    if (name === 'drive' && active !== win) window.lagoonDrive.show();
    if (name === 'studio' && !win.mounted) showStudio(win);
    if (name === 'workshop' && !win.mounted) {
      window.lagoonWorkshop?.mount(win.host, device?.propertyTerminal ? 'property' : 'looks');
      win.mounted = true;
    }
    focus(win);
  }
  function init() {
    language = document.documentElement.lang === 'en' ? 'en' : 'ru';
    t = labels[language];
    $('camera-header').hidden = true;
    $('desktop').hidden = false;
    window.lagoonDesktopWidgets.init(workspace, language);
    // Keep the gallery and the broadcast form alive when switching applications.
    // They share the original camera bridge and a single authenticated session.
    $('desktop').append($('gallery-content'), $('gallery-footer'), $('stream'));
    $('station-time').title = t.clock;
    $('home').title = t.apps;
    $('home').setAttribute('aria-label', t.apps);
    $('home').onclick = () => menu($('launcher').hidden);
    $('indicators').onclick = () => launch('system');
    $('network-signal').onclick = () => launch('network');
    $('station-time').onclick = () => launch('widgets');
    $('dlchat-notices').onclick = () => openDLChat(0);
    $('dlchat-preview').onclick = () => openDLChat(previewChat);
    $('twinker-notices').onclick = () => {
      if (!window.lagoonBrowser.online) return;
      launch('browser');
      window.lagoonBrowser.notifications();
    };
    $('deeptube-notices').onclick = () => {
      if (!window.lagoonBrowser.online) return;
      launch('browser');
      window.lagoonBrowser.deepTube('notifications');
    };
    for (const name of Object.keys(apps)) {
      for (const parent of [$('shortcuts'), $('launcher')]) {
        const shortcut = button(parent, 'os-shortcut', t[name], () => launch(name));
        shortcut.dataset.open = name;
        icon(shortcut, name);
        make(shortcut, 'span', '', t[name]);
      }
    }
    document.addEventListener('pointerdown', e => {
      if (!e.target.closest('#home, #launcher')) menu(false);
    });
    document.addEventListener('keydown', e => {
      if (e.key === 'Escape' && !$('launcher').hidden) {
        e.preventDefault();
        menu(false);
      } else if (active?.name === 'calculator' && !document.querySelector('dialog[open]')) {
        window.lagoonCalculator.key(e);
      }
    });
    window.addEventListener('resize', () => windows.forEach(place));
  }
  function battery(value) {
    if (!device?.laptop) return;
    device.battery = value;
    $('supply').textContent = value + '%';
    $('supply').classList.toggle('warn', value < 15);
    if ($('os-power')) $('os-power').textContent = value + '%';
  }
  let lastNetwork;
  let networkPending, networkTimeout, networkResult;
  function changeNetwork(action) {
    if (networkPending) return;
    const request = { action };
    networkPending = request;
    networkResult = t.networkChecking;
    network();
    const fail = () => {
      if (networkPending !== request) return;
      clearTimeout(networkTimeout);
      networkPending = null;
      networkResult = t.networkFailed;
      network();
    };
    networkTimeout = setTimeout(fail, 4200);
    window.lagoonBrowser.networkControl(action, () => networkPending === request).then(ok => { if (!ok) fail(); });
  }
  function network(confirmed = false) {
    if (!t) return;
    const online = window.lagoonBrowser.online;
    const enabled = window.lagoonBrowser.networkEnabled;
    const status = !enabled ? t.networkDisabled : online ? t.networkOnline : t.networkOffline;
    if (confirmed && networkPending) {
      clearTimeout(networkTimeout);
      networkResult = networkPending.action === 'check' ? t.networkChecked : '';
      networkPending = null;
    }
    if (lastNetwork !== online) {
      lastNetwork = online;
      window.lagoonDrive.network(online);
      window.lagoonWorkshop?.network(online);
      const studio = windows.get('studio');
      if (studio?.mounted) showStudio(studio);
      window.camera.network();
      window.lagoonDesktopWidgets.network(online);
    }
    const signal = $('network-signal');
    signal.dataset.online = String(online);
    signal.dataset.enabled = String(enabled);
    signal.title = t.network + ' · ' + status;
    signal.setAttribute('aria-label', signal.title);
    const title = t.storage + ' · ' + $('disk').textContent;
    $('indicators').title = title;
    $('indicators').setAttribute('aria-label', title);
    if ($('os-network')) $('os-network').textContent = status;
    if ($('network-status')) {
      $('network-status').textContent = status;
      $('network-details').textContent = !enabled ? t.networkPaused : online ? t.networkAvailable : t.networkMissing;
      const toggle = $('network-toggle');
      const action = enabled ? t.networkDisable : t.networkEnable;
      toggle.textContent = toggle.title = action;
      toggle.setAttribute('aria-label', action);
      toggle.disabled = $('network-check').disabled = !!networkPending;
      $('network-check').textContent = t.networkCheck;
      $('network-result').textContent = networkResult || '';
    }
  }
  function indicators() {
    const mb = bytes => (bytes / 1048576).toFixed(1);
    const disk = mb(device.used) + ' / ' + Math.round(device.capacity / 1048576) + ' ' + t.mb;
    $('disk').textContent = disk;
    network();
    if (device.laptop) battery(device.battery);
    else $('supply').textContent = t.mains;
    if ($('os-files')) {
      $('os-storage').textContent = disk;
      $('os-files').textContent = device.files.length;
      $('os-power').textContent = $('supply').textContent;
      $('os-media').textContent = device.online ? t.enabled : t.disabled;
      $('os-linked').textContent = device.streamLinked ? t.active : t.unlinked;
    }
    if ($('camera-hint')) {
      $('camera-hint').textContent = device.paired ? t.connected :
        device.streamMounted ? t.mounted : device.streamLinked ? t.mount : t.connect;
    }
  }
  function requestClose(id) {
    if ($('os-exit')) return;
    const respond = action => {
      $('desktop').inert = false;
      const request = new XMLHttpRequest();
      request.open('GET', 'cmd?desktop-' + action + '.' + id + '.1');
      request.send();
    };
    $('desktop').inert = true;
    window.lagoonNotes.flush();
    window.lagoonBrowser.flush();
    const deadline = performance.now() + 1800;
    function check() {
      if (window.lagoonNotes.saved() && window.lagoonBrowser.saved() && window.lagoonDrive.saved) return respond('close');
      if (performance.now() < deadline) return setTimeout(check, 50);
      const dialog = make(document.body, 'dialog', '');
      dialog.id = 'os-exit';
      make(dialog, 'p', '', t.unsaved);
      const actions = make(dialog, 'div', '');
      const stay = button(actions, '', t.stay, () => dialog.close('stay'));
      stay.textContent = t.stay;
      button(actions, 'danger', t.leave, () => dialog.close('close')).textContent = t.leave;
      respond('prompt');
      dialog.onclose = () => {
        dialog.remove();
        if (dialog.returnValue === 'close') respond('close');
        else {
          respond('stay');
          launch(window.lagoonBrowser.saved() ? 'notes' : 'browser');
        }
      };
      dialog.showModal();
      stay.focus();
    }
    check();
  }
  window.lagoonDesktop = {
    requestClose,
    network,
    launch,
    twinkerBadge(count) {
      const notice = $('twinker-notices');
      const visible = window.lagoonBrowser.online && count > 0;
      notice.hidden = !visible;
      if (!visible) return;
      const value = count > 99 ? '99+' : String(count);
      notice.querySelector('span').textContent = value;
      notice.title = (language === 'en' ? 'Twinker notifications' : 'Уведомления Twinker') + ' · ' + value;
      notice.setAttribute('aria-label', notice.title);
    },
    dlChatBadge(count, chat, preview) {
      const notice = $('dlchat-notices');
      notice.hidden = !window.lagoonBrowser.online || !(count > 0);
      if (notice.hidden) {
        clearPreview();
        return;
      }
      const value = count > 99 ? '99+' : String(count);
      notice.querySelector('span').textContent = value;
      notice.title = (language === 'en' ? 'Unread in DLChat' : 'Непрочитанные в DLChat') + ' · ' + value;
      notice.setAttribute('aria-label', notice.title);
      if (!preview || !(chat > 0)) return;
      clearPreview();
      previewChat = chat;
      const card = $('dlchat-preview');
      card.querySelector('strong').textContent = preview.title || 'DLChat';
      card.querySelector('span').textContent = preview.text || (language === 'en' ? 'Photo' : 'Фотография');
      card.hidden = false;
      previewTimer = setTimeout(clearPreview, 5500);
    },
    deepTubeBadge(count) {
      const notice = $('deeptube-notices');
      notice.hidden = !window.lagoonBrowser.online || !(count > 0);
      if (notice.hidden) return;
      const value = count > 99 ? '99+' : String(count);
      notice.querySelector('span').textContent = value;
      notice.title = (language === 'en' ? 'DeepTube notifications' : 'Уведомления DeepTube') + ' · ' + value;
      notice.setAttribute('aria-label', notice.title);
    },
    update(next, openImport) {
      device = next;
      window.lagoonDrive.update(next);
      window.lagoonDesktopWidgets.update(next);
      window.lagoonStyle.update(next);
      if (!t) {
        init();
        if (next.propertyTerminal) launch('workshop');
      }
      window.lagoonProperty?.desktop(next.propertyTheme, next.propertySplash);
      indicators();
      if (openImport) launch('gallery');
    },
    battery,
    clock(seconds) {
      $('station-time').textContent = [Math.floor(seconds / 3600) % 24, Math.floor(seconds / 60) % 60, seconds % 60]
        .map(n => String(n).padStart(2, '0')).join(':');
      window.lagoonDesktopWidgets?.clock($('station-time').textContent);
    },
  };
})();
