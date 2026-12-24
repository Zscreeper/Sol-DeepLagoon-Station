(() => {
  'use strict';
  const words = {
    ru: {
      print: 'Печать', printPhoto: 'Фотография', printPoster: 'Плакат', copies: 'Доступно экземпляров',
      printed: 'Отпечаток готов. Возьмите его у компьютера, если руки были заняты.',
      printRepeated: 'Этот заказ уже выдан.',
      drive_print_pending: 'Возьмите отпечаток у компьютера. Подтверждение выдачи ещё сохраняется.',
      drive_print_credit: 'Закажите экземпляр в приложении «Мастерская».', prints: 'Формат',
      exhibit: 'Выставка', exhibitMine: 'Мои публикации', exhibitPost: 'Добавить на выставку',
      exhibitRemove: 'Убрать с выставки', drive_exhibit_full: 'Все места на вашей выставке заняты.',
      linkedCamera: 'Подключённая камера', copyToDrive: 'Копировать в Lagoon Drive',
      confirmLocalDelete: 'Удалить файл из галереи этого устройства?', emptyDevice: 'На устройстве пока нет файлов.',
      title: 'Файлы · Lagoon Drive', root: 'Мои файлы', shared: 'Общие папки', openLink: 'Открыть ссылку', local: 'На устройстве',
      gallery: 'Галерея', notes: 'Заметки', up: 'Вверх', reload: 'Обновить', more: 'Ещё', newFolder: 'Новая папка',
      newNote: 'Новая облачная заметка', note: 'Облачная заметка', noteQuota: 'Облачные заметки',
      drive_note_limit: 'Лимит облачных заметок исчерпан.', drive_widget_limit: 'Лимит виджетов исчерпан.',
      drive_stale: 'Настройки уже изменились. Обновите их.',
      newDoc: 'Новый документ', newTemplate: 'Новый шаблон', importMedia: 'Из галереи', importNote: 'Из заметок',
      open: 'Открыть', rename: 'Переименовать', move: 'Переместить', into: 'Переместить сюда', cancelMove: 'Отменить перенос',
      share: 'Доступ организации', createLink: 'Создать ссылку', showLink: 'Показать ссылку', revoke: 'Отозвать ссылку',
      delete: 'Удалить', close: 'Закрыть', cancel: 'Отмена', yes: 'Подтвердить', save: 'Сохранить', titleLabel: 'Название',
      body: 'Текст', toGallery: 'Копировать в галерею', toNotes: 'Копировать в заметки', useTemplate: 'Создать документ по шаблону',
      makeWallpaper: 'Копировать и открыть «Оформление»', editProject: 'Открыть слои', saveProject: 'Сохранить проект в Lagoon Drive',
      confirmDelete: 'Удалить файл из Lagoon Drive?', none: 'Здесь пока пусто.', saved: 'Сохранено', copied: 'Скопировано',
      reading: 'Загрузка…', owner: 'Владелец', view: 'Чтение', edit: 'Чтение и добавление', remove: 'Нет доступа',
      linkHint: 'Передайте адрес получателю. После отзыва адрес перестанет открываться.',
      linkLabel: 'Адрес файла', select: 'Выбрать', noOrg: 'Нет организаций с доступом к общим папкам.',
      folder: 'Папка', document: 'Документ', template: 'Шаблон', photo: 'Фото', video: 'Видео', wallpaper: 'Обои', project: 'Проект',
      drive_profile: 'Для Lagoon Drive нужна личная карточка персонажа.', drive_quota: 'Хранилище переполнено. Освободите место или продлите доступ.',
      drive_full: 'Хранилище Lagoon Drive заполнено.', drive_name: 'Укажите название до 64 символов.',
      drive_not_empty: 'Сначала освободите папку.', drive_depth: 'Слишком много вложенных папок.',
      drive_device_full: 'На устройстве нет места для копии.', drive_project: 'Не удалось сохранить слои. Уменьшите размер проекта.',
      busy: 'Канал занят. Повторите позже.', offline: 'Нет связи с LagoonNet.', forbidden: 'Доступ недоступен.',
      media_unavailable: 'Файл недоступен.', not_found: 'Файл недоступен.', failure: 'Не удалось выполнить действие.',
    },
    en: {
      print: 'Print', printPhoto: 'Photograph', printPoster: 'Poster', copies: 'Copies available',
      printed: 'The print is ready. Pick it up by the computer if your hands were full.',
      printRepeated: 'This print order has already been filled.',
      drive_print_pending: 'Pick up the print by the computer. Its receipt is still being saved.',
      drive_print_credit: 'Order a copy in Workshop.', prints: 'Print size',
      exhibit: 'Exhibition', exhibitMine: 'My posts', exhibitPost: 'Add to exhibition',
      exhibitRemove: 'Remove from exhibition', drive_exhibit_full: 'Every slot in your exhibition is occupied.',
      linkedCamera: 'Connected camera', copyToDrive: 'Copy to Lagoon Drive',
      confirmLocalDelete: 'Delete this file from the gallery on this device?', emptyDevice: 'There are no files on this device.',
      title: 'Files · Lagoon Drive', root: 'My files', shared: 'Shared folders', openLink: 'Open link', local: 'On this device',
      gallery: 'Gallery', notes: 'Notes', up: 'Up', reload: 'Refresh', more: 'More', newFolder: 'New folder',
      newNote: 'New cloud note', note: 'Cloud note', noteQuota: 'Cloud notes',
      drive_note_limit: 'Cloud note limit reached.', drive_widget_limit: 'Widget limit reached.',
      drive_stale: 'Settings have changed. Reload them.',
      newDoc: 'New document', newTemplate: 'New template', importMedia: 'From gallery', importNote: 'From notes',
      open: 'Open', rename: 'Rename', move: 'Move', into: 'Move here', cancelMove: 'Cancel move',
      share: 'Organization access', createLink: 'Create link', showLink: 'Show link', revoke: 'Revoke link',
      delete: 'Delete', close: 'Close', cancel: 'Cancel', yes: 'Confirm', save: 'Save', titleLabel: 'Name',
      body: 'Text', toGallery: 'Copy to gallery', toNotes: 'Copy to notes', useTemplate: 'New document from template',
      makeWallpaper: 'Copy and open Appearance', editProject: 'Open layers', saveProject: 'Save project to Lagoon Drive',
      confirmDelete: 'Delete this file from Lagoon Drive?', none: 'This folder is empty.', saved: 'Saved', copied: 'Copied',
      reading: 'Loading…', owner: 'Owner', view: 'Read', edit: 'Read and add', remove: 'No access',
      linkHint: 'Give the address to the recipient. Revoking the link disables the address.',
      linkLabel: 'File address', select: 'Select', noOrg: 'No organizations with shared-folder access.',
      folder: 'Folder', document: 'Document', template: 'Template', photo: 'Photo', video: 'Video', wallpaper: 'Wallpaper', project: 'Project',
      drive_profile: 'Lagoon Drive requires a permanent character record.', drive_quota: 'Drive is over its limit. Clear space or renew access.',
      drive_full: 'Lagoon Drive storage is full.', drive_name: 'Choose a name of up to 64 characters.',
      drive_not_empty: 'Empty the folder first.', drive_depth: 'Too many nested folders.',
      drive_device_full: 'There is no space on the device for a copy.', drive_project: 'Could not save layers. Reduce the project size.',
      busy: 'The channel is busy. Try again later.', offline: 'LagoonNet is disconnected.', forbidden: 'Access is unavailable.',
      media_unavailable: 'File unavailable.', not_found: 'File unavailable.', failure: 'Could not complete the action.',
    },
  };
  let t = words.ru;
  let ui;
  let device;
  let projects = false;
  let generation = 0;
  let asset;
  let transfer;
  let upload;
  const make = (parent, tag, css = '', text = '') => {
    const node = document.createElement(tag);
    node.className = css;
    node.textContent = text;
    parent.append(node);
    return node;
  };
  const button = (parent, text, action) => {
    const node = make(parent, 'button', '', text);
    node.type = 'button';
    node.onclick = action;
    return node;
  };
  const message = (error) => t[error?.message || error] || t.failure;
  const size = value => new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(value / 1048576) + ' Qb';
  async function request(action, fields) {
    if (!window.lagoonBrowser.online) throw new Error('offline');
    const epoch = generation;
    const value = await window.lagoonPlus('drive_' + action, fields);
    if (generation !== epoch) throw new Error('forbidden');
    if (!value?.ok) throw new Error(value?.error || 'busy');
    return value;
  }

  function form(title, build, install) {
    const dialog = make(document.body, 'dialog', 'drive-form');
    make(dialog, 'h2', '', title);
    const fields = make(dialog, 'div', 'drive-fields');
    const payload = build(fields);
    const status = make(dialog, 'p', 'drive-status');
    status.setAttribute('role', 'status');
    const row = make(dialog, 'div', 'drive-actions');
    const cancel = button(row, install ? t.cancel : t.close, () => dialog.close());
    let apply;
    if (install) {
      apply = button(row, t.save, async () => {
        apply.disabled = cancel.disabled = true;
        try {
          await install(payload);
          dialog.close();
        } catch (error) {
          status.textContent = message(error);
        } finally {
          apply.disabled = cancel.disabled = false;
        }
      });
    }
    dialog.addEventListener('cancel', event => { if (apply?.disabled) event.preventDefault(); });
    dialog.addEventListener('close', () => dialog.remove(), { once: true });
    dialog.showModal();
    return { dialog, apply };
  }

  function field(parent, label, value = '', type = 'input') {
    const group = make(parent, 'label');
    make(group, 'span', '', label);
    const control = make(group, type);
    control.value = value;
    return control;
  }

  function nameDialog(title, initial, save) {
    return form(title, fields => {
      const input = field(fields, t.titleLabel, initial);
      input.maxLength = 128;
      return input;
    }, input => save(input.value.trim()));
  }

  function closeAsset() {
    if (!asset) return;
    if (asset.dialog.open) asset.dialog.close();
    if (asset.url) URL.revokeObjectURL(asset.url);
    asset = null;
  }

  function updateProjects(value) {
    projects = value;
    window.cameraEditor?.driveAccessChanged();
  }

  async function readMedia(action, fields, send = request) {
    if (transfer) throw new Error('busy');
    let waiting;
    const loaded = new Promise((resolve, reject) => {
      waiting = { resolve, reject, id: 0 };
      waiting.timer = setTimeout(() => reject(new Error('busy')), 35000);
    });
    try {
      transfer = waiting;
      loaded.catch(() => {});
      const result = await send(action, fields);
      if (!result?.ok || !result.transfer) throw new Error(result?.error || "media_unavailable");
      waiting.id = result.transfer;
      return await loaded;
    } catch (error) {
      waiting.resolve();
      throw error;
    } finally {
      clearTimeout(waiting.timer);
      if (transfer === waiting) transfer = null;
    }
  }

  async function receive(_, id, status, value) {
    const waiting = transfer;
    if (!waiting || waiting.id && waiting.id !== value.transfer) return;
    if (!id || status !== 'ok') {
      waiting.reject(new Error(status || 'media_unavailable'));
      return;
    }
    try {
      const blob = await new Promise((resolve, reject) => {
        const xhr = new XMLHttpRequest();
        xhr.open('GET', 'tube-media?id=' + id);
        xhr.responseType = 'blob';
        xhr.timeout = 8000;
        xhr.onload = () => xhr.status === 200 ? resolve(xhr.response) : reject(new Error('media_unavailable'));
        xhr.onerror = xhr.ontimeout = () => reject(new Error('media_unavailable'));
        xhr.send();
      });
      if (transfer !== waiting || !blob.size) throw new Error('media_unavailable');
      waiting.resolve({ ...value, blob });
    } catch {
      waiting.reject(new Error('media_unavailable'));
    }
  }

  async function saveProject(title, id, project) {
    const blob = new Blob([JSON.stringify(project)], { type: 'application/json' });
    if (blob.size > 8388608 || upload) throw new Error(upload ? 'busy' : 'drive_project');
    const folder = ui?.mode === 'drive' && ui.writable ? ui.parent : 0;
    const { grant } = await request('save_project', { title, id, before: folder });
    if (!grant) throw new Error('busy');
    let job;
    const done = new Promise((resolve, reject) => {
      job = { grant, resolve, reject };
      job.timer = setTimeout(() => reject(new Error('busy')), 45000);
    });
    upload = job;
    done.catch(() => {});
    const sink = document.getElementById('sink');
    try {
      for (let offset = 0; offset < blob.size; offset += 96 * 1024) {
        const bytes = new Uint8Array(await blob.slice(offset, offset + 96 * 1024).arrayBuffer());
        if (job !== upload) throw new Error('forbidden');
        const accepted = await new Promise(resolve => {
          job.ack = resolve;
          job.key = 'ack.' + grant + '.' + offset + '.';
          job.ackTimer = setTimeout(() => resolve(false), 5000);
          sink.src = 'put?' + grant + '.' + offset + '.' + blob.size + '.' + window.camera.encodeChunk(bytes);
        });
        clearTimeout(job.ackTimer);
        if (!accepted) throw new Error('media_unavailable');
      }
      await window.deepTubeDone(grant);
      return await done;
    } catch (error) {
      job.resolve();
      window.camera.cancelTransfer(grant);
      throw error;
    } finally {
      clearTimeout(job.timer);
      if (upload === job) upload = null;
    }
  }

  async function print(fields, title, feedback) {
    const credits = await request('print_credits', {});
    const nonce = Array.from(crypto.getRandomValues(new Uint8Array(16)), x => x.toString(16).padStart(2, '0')).join('');
    const { apply } = form(t.print + ' · ' + title, container => {
      const selector = field(container, t.prints, '', 'select');
      for (const [kind, name] of [['photo', t.printPhoto], ['poster', t.printPoster]]) {
        const option = new Option(name + ' · ' + t.copies + ' ' + credits[kind], kind);
        option.disabled = credits[kind] <= 0;
        selector.add(option);
      }
      if (!credits.photo && !credits.poster) make(container, 'p', '', t.drive_print_credit);
      else selector.value = credits.photo ? 'photo' : 'poster';
      return selector;
    }, credits.photo || credits.poster ? async selector => {
      const result = await request('print', { ...fields, kind: selector.value, nonce });
      feedback?.(result.repeated ? t.printRepeated : t.printed);
    } : null);
    if (apply) apply.textContent = t.print;
  }

  function mount(host, language) {
    t = words[language] || words.ru;
    host.classList.add('drive-manager');
    const toolbar = make(host, 'nav', 'drive-actions drive-toolbar');
    const local = make(host, 'div', 'drive-actions');
    const top = make(host, 'div', 'drive-header');
    const heading = make(top, 'h2');
    const quota = make(top, 'span');
    const commands = make(host, 'div', 'drive-actions');
    const rows = make(host, 'div', 'drive-list');
    const foot = make(host, 'div', 'drive-actions drive-foot');
    const status = make(host, 'p', 'drive-status');
    status.setAttribute('role', 'status');
    ui = { host, mode: 'drive', parent: 0, writable: false, next: 0, moving: null, opened: false, version: 0 };

    function clear() {
      rows.replaceChildren();
      foot.replaceChildren();
      commands.replaceChildren();
      status.textContent = '';
      quota.textContent = '';
      heading.textContent = ui.mode === 'shared' ? t.shared : ui.mode === 'exhibit' ? t.exhibit : t.root;
    }

    async function run(task, feedback = t.saved, reload = true) {
      status.textContent = t.reading;
      const rev = ui.version;
      try {
        await task();
        if (rev !== ui.version || !ui.opened) return;
        if (reload) await load();
        status.textContent = feedback;
      } catch (error) {
        if (rev === ui.version) status.textContent = message(error);
      }
    }

    function folder(parent) {
      ui.mode = 'drive';
      ui.parent = parent;
      load();
    }

    function openLink() {
      form(t.openLink, fields => field(fields, t.linkLabel), async input => {
        const token = input.value.trim().replace(/^drive\.dl\//i, '');
        const result = await request('lookup', { token });
        void run(() => openEntry(result.entry, token), '', false);
      });
    }

    function textDialog(entry, body = '', token = '') {
      const writable = !entry.Id || entry.Owned && !token;
      const view = form(entry.Name || t[entry.Kind], fields => {
        const title = field(fields, t.titleLabel, entry.Name);
        title.maxLength = 128;
        title.readOnly = !writable;
        const text = field(fields, t.body, body, 'textarea');
        text.maxLength = 4096;
        text.readOnly = !writable;
        return { title, text };
      }, writable ? async controls => {
        await request('text', { id: entry.Id || 0, before: ui.parent, title: controls.title.value, kind: entry.Kind, text: controls.text.value });
        await load();
      } : null);
      if (entry.Kind === 'template' && ui.writable) {
        button(view.dialog, t.useTemplate, () => {
          view.dialog.close();
          textDialog({ Name: entry.Name, Kind: 'document' }, body);
        });
      }
      if (entry.Id) button(view.dialog, t.toNotes, () =>
        run(async () => {
          const note = await request('to_notes', { id: entry.Id, token });
          view.dialog.close();
          window.lagoonDesktop.launch('notes');
          window.lagoonNotes?.imported(note.id, note.title);
        }, t.copied, false));
    }

    function linkDialog(link) {
      form(t.showLink, fields => {
        make(fields, 'p', '', t.linkHint);
        const input = field(fields, t.linkLabel, 'drive.dl/' + link);
        input.readOnly = true;
        input.select();
      });
    }

    async function openEntry(entry, token = '') {
      if (entry.Kind === 'folder') {
        folder(entry.Id);
        return;
      }
      if (entry.Kind === 'project') {
        const result = await readMedia('open_project', { id: entry.Id, token });
        const project = JSON.parse(await result.blob.text());
        await window.camera.openDriveProject(project, result.entry, result.credits);
        return;
      }
      const fields = { id: entry.Id, token };
      if (['document', 'note', 'template'].includes(entry.Kind)) {
        const result = await request('read', fields);
        textDialog(result.entry, result.text, token);
        return;
      }
      const result = await readMedia('read', fields);
      closeAsset();
      const video = entry.Kind === 'video';
      const url = URL.createObjectURL(new Blob([result.blob], { type: video ? 'video/webm' : 'image/jpeg' }));
      const { dialog } = form(entry.Name, fields => {
        const media = make(fields, video ? 'video' : 'img', 'drive-media');
        media.src = url;
        if (video) media.controls = true;
        else media.alt = entry.Name;
        if (result.credits.length)
          make(fields, 'p', 'drive-credit', result.credits.map(item => item.Title + ' — ' + item.Author).join('\n'));
        button(fields, t.toGallery, () => run(() => request('to_gallery', { id: entry.Id, token }), t.copied, false));
        if (entry.Owned && !video) button(fields, t.print, () => run(() => print({ id: entry.Id }, entry.Name,
          value => { closeAsset(); status.textContent = value; }), '', false));
        if (entry.Kind === 'wallpaper') button(fields, t.makeWallpaper, () => run(async () => {
          const copied = await request('to_gallery', { id: entry.Id, token });
          closeAsset();
          window.lagoonDesktop.launch('appearance');
          window.lagoonStyle.fromDrive?.(copied.id);
        }, t.copied, false));
      });
      asset = { dialog, url, keys: result.credits.map(item => item.key) };
      dialog.addEventListener('close', () => {
        URL.revokeObjectURL(url);
        if (asset?.dialog === dialog) asset = null;
      }, { once: true });
    }

    async function sharing(entry) {
      const result = await request('shares', { id: entry.Id });
      form(t.share, fields => {
        if (!result.rows.length) make(fields, 'p', '', t.noOrg);
        return result.rows.map(org => {
          const control = field(fields, org.name || String(org.id), '', 'select');
          control.add(new Option(t.remove, 'remove'));
          control.add(new Option(t.view, 'view'));
          control.add(new Option(t.edit, 'edit'));
          control.value = org.mode;
          return { org, control };
        });
      }, result.rows.length ? async choices => {
        for (const { org, control } of choices)
          if (control.value !== org.mode)
            await request('share', { id: entry.Id, after: org.id, kind: control.value });
      } : null);
    }

    async function importFrom(media) {
      const files = media ? [...device.files, ...(device.source || device.cameraFiles || [])] : (await request('notes')).rows;
      const items = media ? files.map(file => ({ id: file.id, name: window.camera.fileLabel(file), video: file.video })) :
        files.map(note => ({ id: note.Id, name: note.Title, video: false }));
      form(media ? t.importMedia : t.importNote, fields => {
        if (!items.length) make(fields, 'p', '', t.none);
        const select = field(fields, t.select, '', 'select');
        const name = field(fields, t.titleLabel);
        name.maxLength = 128;
        const kind = field(fields, t.wallpaper, '', 'select');
        kind.add(new Option(t.photo, 'photo'));
        kind.add(new Option(t.wallpaper, 'wallpaper'));
        for (const item of items) select.add(new Option(item.name, item.id));
        const sync = () => {
          const selected = items.find(item => item.id === Number(select.value));
          name.value = selected?.name || '';
          kind.parentElement.hidden = !media || selected?.video;
        };
        select.onchange = sync;
        sync();
        name.parentElement.hidden = !media;
        return { select, name, kind };
      }, items.length ? async ({ select, name, kind }) => {
        await request(media ? 'import_media' : 'import_note', {
          file: Number(select.value), before: ui.parent, title: media ? name.value : '', kind: media ? kind.value : '',
        });
        await load();
      } : null);
    }

    function line(entry, ownerName) {
      const line = make(rows, 'article', 'drive-row');
      const title = button(line, entry.Name, () => run(() => openEntry(entry), '', false));
      title.className = 'drive-name';
      make(line, 'span', 'drive-detail', [t[entry.Kind], entry.Kind === 'folder' ? ownerName : size(entry.Size)].filter(Boolean).join(' · '));
      if (!entry.Owned) return;
      const details = make(line, 'details', 'drive-menu');
      make(details, 'summary', '', '⋯').setAttribute('aria-label', entry.Name);
      const actions = make(details, 'div', 'drive-actions');
      button(actions, t.rename, () => nameDialog(t.rename, entry.Name, async title => {
        await request('rename', { id: entry.Id, title });
        await load();
      }));
      button(actions, t.move, () => {
        ui.moving = entry;
        details.open = false;
        load();
      });
      if (entry.Kind === 'photo' || entry.Kind === 'wallpaper')
        button(actions, t.print, () => run(() => print({ id: entry.Id }, entry.Name, value => { status.textContent = value; }), '', false));
      if (entry.Kind === 'folder') button(actions, t.share, () => run(() => sharing(entry), '', false));
      else {
        button(actions, entry.Link ? t.showLink : t.createLink, () => run(async () => {
          const link = entry.Link || (await request('link', { id: entry.Id, enabled: true })).link;
          linkDialog(link);
        }, ''));
        if (entry.Link) button(actions, t.revoke, () => run(() => request('link', { id: entry.Id, enabled: false })));
      }
      const remove = button(actions, t.delete, () => {
        const { apply } = form(t.delete, fields => make(fields, 'p', '', t.confirmDelete), async () => {
          await request('delete', { id: entry.Id });
          await load();
        });
        apply.textContent = t.yes;
      });
      remove.className = 'danger';
    }

    async function exhibition() {
      const rev = ++ui.version;
      clear();
      const result = await request('gallery', { enabled: !!ui.mine });
      if (rev !== ui.version) return;
      if (result.publish) {
        button(commands, ui.mine ? t.exhibit : t.exhibitMine, () => {
          ui.mine = !ui.mine;
          load();
        });
      }
      const visible = result.rows.filter(item => !ui.mine || item.mine || !item.published);
      if (!visible.length) make(rows, 'p', 'drive-empty', t.none);
      for (const item of visible) {
        const row = make(rows, 'article', 'drive-row');
        button(row, item.title || '@' + item.login, () => {
          window.lagoonDesktop.launch('browser');
          window.lagoonBrowser.twinkerPost(item.id);
        });
        make(row, 'span', 'drive-detail', '@' + item.login);
        if (item.mine || ui.mine && !item.published) button(row, item.mine ? t.exhibitRemove : t.exhibitPost, () =>
          run(() => request('exhibit', { id: item.id, enabled: !item.mine })));
      }
    }

    function showDevice(source = false) {
      ui.mode = 'device';
      ui.source = source;
      load();
    }

    function renderDevice() {
      const current = device;
      if (!current) return;
      clear();
      const source = ui.source && current.paired;
      heading.textContent = source ? t.linkedCamera : t.local;
      quota.textContent = source ? size(current.pairedUsed) : size(current.used) + ' / ' + size(current.capacity);
      quota.classList.toggle('warn', !source && current.used >= current.capacity);
      button(commands, t.gallery, () => showDevice(false));
      if (current.paired) button(commands, t.linkedCamera, () => showDevice(true));
      const files = source ? current.source || [] : current.files || [];
      if (!files.length) make(rows, 'p', 'drive-empty', t.emptyDevice);
      for (const file of files) {
        const name = window.camera.fileLabel(file);
        const row = make(rows, 'article', 'drive-row');
        if (source) make(row, 'strong', 'drive-detail', name);
        else {
          const preview = button(row, name, () => {
            window.lagoonDesktop.launch('gallery');
            window.camera.preview(file.id);
          });
          preview.className = 'drive-name';
          preview.disabled = !current.online;
        }
        make(row, 'span', 'drive-detail', (file.video ? t.video : t.photo) + ' · ' + size(file.size));
        const actions = make(row, 'div', 'drive-actions');
        if (source)
          button(actions, t.toGallery, () => run(() => window.camera.localFile('copy', file.id), t.copied, false));
        else {
          button(actions, t.rename, () => nameDialog(t.rename, name,
            title => window.camera.localFile('rename', file.id, title)));
          const remove = button(actions, t.delete, () => {
            const { apply } = form(t.delete, panel => make(panel, 'p', '', t.confirmLocalDelete),
              () => window.camera.localFile('delete', file.id));
            apply.textContent = t.yes;
          });
          remove.className = 'danger';
        }
        const backup = button(actions, t.copyToDrive, () => nameDialog(t.copyToDrive, name, async title => {
          await request('import_media', { file: file.id, title, before: 0 });
          status.textContent = t.copied;
        }));
        backup.disabled = !window.lagoonBrowser.online;
        if (backup.disabled) backup.title = t.offline;
      }
    }

    async function load(append = false) {
      if (!ui.opened) return;
      if (ui.mode === 'device') { renderDevice(); return; }
      if (ui.mode === 'exhibit') {
        ui.writable = false;
        try { await exhibition(); }
        catch (error) { if (ui.mode === 'exhibit') status.textContent = message(error); }
        return;
      }
      const revision = ++ui.version;
      if (!append) clear();
      status.textContent = t.reading;
      try {
        const result = ui.mode === 'shared' ? await request('shared', { before: append ? ui.next : 0 }) :
          await request('list', { id: ui.parent, before: append ? ui.next : 0 });
        if (revision !== ui.version) return;
        ui.writable = ui.mode === 'drive' && result.writable;
        ui.next = result.next;
        status.textContent = '';
        if (!append && ui.mode === 'drive') {
          updateProjects(result.projects);
          heading.textContent = result.folder || t.root;
          quota.textContent = size(result.used) + ' / ' + size(result.limit);
          if (Number.isInteger(result.note_limit))
            quota.textContent += ' · ' + t.noteQuota + ' ' + result.notes + '/' + result.note_limit;
          quota.classList.toggle('warn', result.used >= result.limit);
          if (ui.parent) button(commands, t.up, () => folder(result.up));
          if (ui.writable) {
            button(commands, t.newFolder, () => nameDialog(t.newFolder, '', async title => {
              await request('folder', { before: ui.parent, title });
              await load();
            }));
            button(commands, t.newDoc, () => textDialog({ Kind: 'document', Name: '' }));
            const newNote = button(commands, t.newNote, () => textDialog({ Kind: 'note', Name: '' }));
            newNote.disabled = result.can_add_note === false;
            if (newNote.disabled) newNote.title = t.drive_note_limit;
            button(commands, t.newTemplate, () => textDialog({ Kind: 'template', Name: '' }));
            button(commands, t.importMedia, () => run(() => importFrom(true), '', false));
            button(commands, t.importNote, () => run(() => importFrom(false), '', false));
            if (ui.moving) {
              button(commands, t.into + ' · ' + ui.moving.Name, () => run(async () => {
                await request('move', { id: ui.moving.Id, before: ui.parent });
                ui.moving = null;
              }));
              button(commands, t.cancelMove, () => { ui.moving = null; load(); });
            }
          }
        }
        if (!append && !result.entries.length) make(rows, 'p', 'drive-empty', t.none);
        for (const entry of result.entries) line(entry.folder || entry, entry.name);
        foot.replaceChildren();
        if (ui.next) button(foot, t.more, () => load(true));
      } catch (error) {
        if (revision === ui.version) status.textContent = message(error);
      }
    }

    button(toolbar, t.root, () => folder(0));
    button(toolbar, t.shared, () => { ui.mode = 'shared'; ui.parent = 0; load(); });
    button(toolbar, t.openLink, openLink);
    button(toolbar, t.exhibit, () => { ui.mode = 'exhibit'; ui.mine = false; load(); });
    button(toolbar, t.reload, () => load());
    button(local, t.local, () => showDevice(false));
    button(local, t.gallery, () => window.lagoonDesktop.launch('gallery'));
    button(local, t.notes, () => window.lagoonDesktop.launch('notes'));
    ui.load = load;
    ui.clear = clear;
    ui.renderDevice = renderDevice;
    ui.openNote = id => run(() => openEntry({ Id: id, Kind: 'note' }), '', false);
  }

  async function checkProjects() {
    if (!window.lagoonBrowser.online) return;
    try {
      const state = await request('list', {});
      updateProjects(state.projects);
    } catch {
      updateProjects(false);
    }
  }

  function reset(reload = false) {
    generation++;
    const activeTransfer = transfer;
    transfer = null;
    activeTransfer?.reject(new Error('forbidden'));
    const activeUpload = upload;
    upload = null;
    activeUpload?.ack?.(false);
    activeUpload?.reject(new Error('forbidden'));
    closeAsset();
    for (const dialog of document.querySelectorAll('.drive-form[open]:not(.editor-operation)')) dialog.close();
    window.cameraEditor?.closeDriveProject();
    updateProjects(false);
    if (!ui) return;
    ui.version++;
    ui.moving = null;
    ui.parent = 0;
    ui.mode = 'drive';
    ui.clear();
    if (reload) ui.load();
  }

  window.addEventListener('lagoon-art-hidden', event => {
    if (asset?.keys.includes(event.detail)) closeAsset();
  });

  window.lagoonDrive = {
    mount, receive, saveProject, checkProjects, reset, errorText: message, request, readMedia, print,
    openNote(id) {
      window.lagoonDesktop.launch('drive');
      ui?.openNote(id);
    },
    cancelRead() {
      const reading = transfer;
      transfer = null;
      reading?.reject(new Error('media_unavailable'));
    },
    language(language) { t = words[language] || words.ru; },
    update(next) {
      device = next;
      if (ui?.opened && ui.mode === 'device') ui.renderDevice();
    },
    show() { if (ui) { ui.opened = true; ui.load(); } },
    close() { if (ui) { ui.opened = false; ui.version++; ui.clear(); } },
    get projects() { return projects; },
    get saved() { return !upload; },
    network(online) {
      if (online) { ui?.load(); return; }
      const local = ui?.mode === 'device';
      reset(!local);
      if (local) {
        ui.mode = 'device';
        ui.load();
      }
    },
    uploaded(grant, ok, error, id) {
      if (upload?.grant !== grant) return;
      if (ok) upload.resolve(id);
      else upload.reject(new Error(error));
    },
    ack(value) {
      if (!upload?.key || !value.startsWith(upload.key)) return false;
      upload.ack?.(value === upload.key + '1');
      return true;
    },
  };
})();
