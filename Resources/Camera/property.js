(() => {
  'use strict';

  const ru = () => !document.documentElement.lang.startsWith('en');
  const tr = (r, e) => ru() ? r : e;
  const palettes = [
    ['Глубины Европы', 'Europa Deep'], ['Неоновый Гонконг', 'Neon Hong Kong'], ['Полярная станция', 'Polar Station'],
    ['Золотой век', 'Golden Age'], ['Орбита', 'Orbit'], ['Коралловый риф', 'Coral Reef'],
    ['Сумерки', 'Twilight'], ['Мята', 'Mint'], ['Лазурь', 'Azure'], ['Рассвет', 'Sunrise'], ['Льды', 'Ice'], ['Янтарь', 'Amber'],
  ];
  const colors = ['#3699b8', '#d06dfa', '#6cdadb', '#fbd174', '#8572ea', '#f78e81',
    '#b38592', '#56e2aa', '#80aeff', '#fdac67', '#afd6e4', '#fb685b'];
  const splashTitles = [['Силуэт шаттла', 'Shuttle silhouette'], ['Рассвет', 'Sunrise'], ['Навигационные кольца', 'Navigation rings']];
  let splashShown = false;
  let splashText = '';
  const node = (host, tag, text = '', className = '') => {
    const item = document.createElement(tag);
    item.textContent = text;
    item.className = className;
    host.appendChild(item);
    return item;
  };

  function desktop(theme, splash, startup = true) {
    const shell = document.getElementById('desktop');
    if (!shell) return;
    const color = colors[theme];
    shell.classList.toggle('lp-ship-theme', !!color);
    if (color) shell.style.setProperty('--lp-ship-accent', color);
    else shell.style.removeProperty('--lp-ship-accent');
    if (!startup || splashShown || !splashTitles[splash]) return;
    splashShown = true;
    const overlay = node(shell, 'div', '', 'lp-ship-boot');
    overlay.dataset.splash = splash;
    overlay.setAttribute('aria-hidden', 'true');
    node(overlay, 'strong', 'Lagoon OS');
    node(overlay, 'span', splashText || tr(...splashTitles[splash]));
    setTimeout(() => overlay.remove(), 1700);
  }

  function mount(host) {
    const view = node(host, 'section', '', 'lp-property');
    const status = node(view, 'p', '', 'lp-status');
    status.setAttribute('role', 'status');
    const body = node(view, 'div');
    let pending = false;
    let model;

    function errorMessage(reply) {
      const errors = {
        offline: tr('Нет связи с LagoonNet.', 'LagoonNet is offline.'),
        forbidden: tr('Действие недоступно для этого персонажа или уровня подписки.', 'This character or tier cannot do that.'),
        busy: tr('Дождитесь предыдущей операции.', 'Wait for the previous operation.'),
        conflict: tr('Список изменился. Откройте раздел заново.', 'The list has changed. Reopen this section.'),
        not_found: tr('Запись или участник больше недоступны.', 'That entry or person is no longer available.'),
        property_limit: tr('Достигнут лимит записей.', 'The entry limit has been reached.'),
        property_save: tr('Сохранение не подтверждено.', 'The save could not be confirmed.'),
        invalid_request: tr('Проверьте заполненные поля.', 'Check the information you entered.'),
      };
      return reply?.detail || errors[reply?.error] || tr('Не удалось выполнить действие.', 'The action could not be completed.');
    }

    async function request(action, fields = {}) {
      if (pending) return;
      pending = true;
      body.inert = true;
      status.textContent = tr('Загрузка…', 'Loading…');
      try {
        const reply = await window.lagoonPlus(action, fields);
        if (!reply?.ok) {
          status.textContent = errorMessage(reply);
          return;
        }
        model = action === 'property_home' ? reply : await window.lagoonPlus('property_home');
        if (!model?.ok) {
          status.textContent = errorMessage(model);
          return;
        }
        if (view.isConnected) render();
        status.textContent = action === 'property_home' ? '' : tr('Изменения применены.', 'Changes applied.');
      } catch {
        status.textContent = tr('Не удалось связаться с LagoonNet.', 'Could not reach LagoonNet.');
      } finally {
        body.inert = false;
        pending = false;
      }
    }

    function button(parent, text, callback) {
      const item = node(parent, 'button', text);
      item.type = 'button';
      item.addEventListener('click', callback);
      return item;
    }

    function field(parent, title, type = 'input') {
      const label = node(parent, 'label', title, 'lp-field');
      return node(label, type);
    }

    function select(parent, title, options, value) {
      const input = field(parent, title, 'select');
      options.forEach(([key, label]) => {
        const option = node(input, 'option', label);
        option.value = key;
      });
      input.value = String(value);
      if (!input.value) input.selectedIndex = 0;
      return input;
    }

    function panel(title) {
      const box = node(body, 'section', '', 'lp-section');
      node(box, 'h3', title);
      return box;
    }

    function style(ship) {
      const box = panel(ship ? tr('Раскраска шаттла', 'Shuttle finish') : tr('Стены и освещение', 'Walls and lighting'));
      const form = node(box, 'div', '', 'lp-fields');
      const unlocked = model.state.selected_style;
      const design = model.design;
      const colors = [[-1, tr('Штатный', 'Stock')], ...palettes.flatMap(([r, e], index) =>
        model.tier >= 2 || unlocked === index ? [[index, tr(r, e)]] : [])];
      const finish = select(form, ship ? tr('Корпус', 'Hull') : tr('Стены', 'Walls'), colors, design.finish);
      const accent = select(form, tr('Декоративные полосы', 'Accent stripes'), colors, design.accent);
      const console = ship ? select(form, tr('Консоли и навигатор', 'Consoles and navigation'), colors, design.console) : null;
      const patternOptions = [['solid', tr('Однотонная', 'Solid')], ['panels', tr('Чередующиеся панели', 'Alternating panels')],
        ['bands', tr('Горизонтальные полосы', 'Horizontal bands')], ['borders', tr('Рамочные панели', 'Framed panels')],
        ['holiday', tr('Праздничная', 'Festive')]];
      const pattern = select(form, tr('Вариант отделки стен', 'Wall finish pattern'),
        model.tier >= 2 || unlocked >= 0 ? patternOptions : patternOptions.slice(0, 1), design.wall_pattern);
      const desktopTheme = ship ? select(form, tr('Тема бортовых компьютеров', 'Onboard computer theme'), colors, design.desktop_theme) : null;
      const splashOptions = [[-1, tr('Штатная', 'Stock')], ...splashTitles.map(([r, e], index) => [index, tr(r, e)])];
      const splash = ship ? select(form, tr('Заставка при запуске', 'Startup screen'),
        model.tier >= 2 || unlocked >= 0 ? splashOptions : splashOptions.slice(0, 1), design.desktop_splash) : null;
      const caption = ship && (model.tier >= 2 || unlocked >= 0) ? field(form, tr('Подпись на заставке', 'Startup caption')) : null;
      if (caption) {
        caption.maxLength = 24;
        caption.value = design.splash_text || '';
      }
      const scenes = [['standard', tr('Штатное', 'Stock')], ['warm', tr('Тёплое', 'Warm')], ['cool', tr('Холодное', 'Cool')],
        ['dark', tr('Выключено', 'Off')], ['neon', tr('Неон', 'Neon')], ['holiday', tr('Праздничное', 'Festive')]];
      const lighting = select(form, tr('Сценарий света', 'Lighting scene'),
        model.tier >= 2 || unlocked >= 0 ? scenes : scenes.slice(0, 1), design.scene);
      const light = select(form, tr('Цвет неонового света', 'Neon light color'),
        [[-2, tr('Стандартный неон', 'Default neon')], ...colors], design.light_color ?? -1);
      const emblems = [['none', tr('Без эмблемы', 'None')], ['arrow', tr('Стрела', 'Arrow')], ['orbit', tr('Орбита', 'Orbit')]];
      const emblem = ship ? select(form, tr('Эмблема', 'Emblem'), model.tier >= 2 ? emblems : emblems.slice(0, 1), design.emblem) : null;
      button(box, tr('Применить оформление', 'Apply finish'), () => request(ship ? 'property_ship_style' : 'property_apart_style',
        { target: [finish.value, accent.value, console?.value || -1].join(','), kind: lighting?.value || 'standard', asset: emblem?.value || 'none',
          material: pattern.value, offset: Number(desktopTheme?.value ?? -1) + 1, file: Number(splash?.value ?? -1),
          category: Number(light.value) === -2 ? 13 : Number(light.value) + 1, text: caption?.value || '' }));
    }

    function interiorKits() {
      const kits = model.state.kits || [];
      if (!kits.length) return;
      const box = panel(tr('Наборы интерьера', 'Interior collections'));
      const kit = select(box, tr('Набор стен, отделки и света', 'Wall, trim and lighting collection'),
        kits.map(index => [index, tr(...palettes[index])]), kits[0]);
      button(box, tr('Применить набор', 'Apply collection'), () => request('property_interior_kit', { slot: Number(kit.value) }));
    }

    function furnitureGlow() {
      const furniture = (model.furniture || []).filter(item => model.tier >= 2 || item.color >= 0);
      if (!furniture.length) return;
      const box = panel(tr('Подсветка мебели', 'Furniture accent lights'));
      const items = select(box, tr('Мебель в квартире', 'Furniture in the apartment'),
        furniture.map(item => [item.key, item.name]), furniture[0].key);
      const options = [[-1, tr('Выключена', 'Off')]];
      if (model.tier >= 2) palettes.forEach(([r, e], index) => options.push([index, tr(r, e)]));
      const color = select(box, tr('Цвет подсветки', 'Accent color'), options, furniture[0].color);
      items.addEventListener('change', () => {
        color.value = String(furniture.find(item => item.key === items.value)?.color ?? -1);
        if (!color.value) color.selectedIndex = 0;
      });
      button(box, tr('Применить подсветку', 'Apply accent light'), () => request('property_furniture_glow', {
        target: items.value, slot: Number(color.value) + 1,
      }));
    }

    function lightPresets() {
      const entries = model.state.lighting || [];
      const max = model.tier >= 4 ? 8 : model.tier >= 3 ? 3 : 0;
      if (!max && !entries.length) return;
      const box = panel(tr('Сохранённые сценарии света', 'Saved lighting scenes'));
      entries.forEach(entry => {
        const row = node(box, 'div', '', 'lp-row');
        node(row, 'span', entry.title);
        if (entry.slot > max) return;
        button(row, tr('Включить сцену', 'Apply scene'), () => request('property_light_load', { slot: entry.slot }));
        button(row, tr('Удалить сцену', 'Delete scene'), () => request('property_light_del', { slot: entry.slot }));
      });
      if (!max) return;
      const form = node(box, 'div', '', 'lp-fields');
      const slot = select(form, tr('Место сохранения', 'Save slot'), Array.from({ length: max }, (_, i) => [i + 1, i + 1]), 1);
      const title = field(form, tr('Название сцены', 'Scene name'));
      title.maxLength = 40;
      button(box, tr('Записать текущий свет', 'Save current lights'), () => request('property_light_save', {
        slot: Number(slot.value), title: title.value,
      }));
    }

    function presets(ship) {
      const box = panel(ship ? tr('Схемы окраски', 'Paint schemes') : tr('Конфигурации обстановки', 'Furniture layouts'));
      node(box, 'p', ship ? tr('Сохраняются отделка корпуса, оформление консолей, эмблема и тема бортового компьютера.',
        'Saves the hull finish, console appearance, emblem and onboard computer theme.') :
        tr('При переключении переставляется мебель, которая уже стоит в комнате.', 'Switching moves furniture already placed in the room.'));
      const entries = model.state.layouts || [];
      const prefix = ship ? 'property_ship' : 'property_layout';
      const max = model.tier >= 4 ? 8 : model.tier >= 3 ? 3 : 0;
      entries.forEach(entry => {
        const row = node(box, 'div', '', 'lp-row');
        node(row, 'span', entry.title);
        if (entry.slot <= max) {
          button(row, tr('Применить', 'Apply'), () => request(prefix + '_load', { slot: entry.slot }));
          button(row, tr('Удалить', 'Delete'), () => request(prefix + '_delete', { slot: entry.slot }));
        }
      });
      if (!max) {
        node(box, 'p', tr('Сохранение и применение доступны с уровня «Сияние».', 'Save and apply layouts with the Radiance tier.'));
        return;
      }
      const form = node(box, 'div', '', 'lp-fields');
      const slots = Array.from({ length: max }, (_, i) => [i + 1, entries.find(entry => entry.slot === i + 1)?.title || tr('Свободное место', 'Empty slot') + ' ' + (i + 1)]);
      const slot = select(form, tr('Место сохранения', 'Save slot'), slots, 1);
      const title = field(form, tr('Название', 'Name'));
      title.maxLength = 40;
      button(box, tr('Сохранить текущую', 'Save current'), () => request(prefix + '_save', { slot: Number(slot.value), title: title.value }));
    }

    function neon() {
      const current = model.neon || { text: '', color: 1 };
      if (model.tier < 2 && !current.text) return;
      const box = panel(tr('Неоновая вывеска', 'Neon sign'));
      if (model.tier >= 2) {
        const form = node(box, 'div', '', 'lp-fields');
        const text = field(form, tr('Надпись до 24 символов', 'Inscription up to 24 characters'));
        text.maxLength = 24;
        text.value = current.text;
        const color = select(form, tr('Цвет свечения', 'Glow color'), palettes.map(([r, e], index) => [index, tr(r, e)]), current.color);
        button(box, tr('Разместить вывеску', 'Place sign'), () => request('property_neon', { text: text.value, slot: Number(color.value) }));
      }
      if (current.text) button(box, tr('Снять вывеску', 'Remove sign'), () => request('property_neon', { text: '', slot: 1 }));
    }

    function branding() {
      const brands = model.state.brands || [];
      if ((model.tier < 2 || !brands.length) && !model.branding) return;
      const box = panel(tr('Эмблема организации', 'Organization crest'));
      const available = [[0, tr('Без эмблемы', 'No crest')]];
      if (model.tier >= 2) brands.forEach(club => available.push([club.id, club.brand ? `${club.name} · ${club.brand}` : club.name]));
      const choice = select(box, tr('Организация', 'Organization'), available, model.branding);
      button(box, tr('Применить эмблему', 'Apply crest'), () => request('property_ship_brand', { id: Number(choice.value) }));
    }

    function guestbook() {
      const box = panel(tr('Гостевая книга', 'Guestbook'));
      const book = model.state.guestbook;
      if (model.owner && (model.tier >= 2 || book.enabled))
        button(box, book.enabled ? tr('Закрыть книгу', 'Close the guestbook') : tr('Открыть книгу', 'Open the guestbook'),
          () => request('property_guest_enable', { enabled: !book.enabled }));
      if (book.enabled) {
        const message = field(box, tr('Ваша запись', 'Your entry'));
        message.maxLength = 400;
        button(box, tr('Оставить запись', 'Save entry'), () => request('property_guest_write', { text: message.value }));
      } else {
        node(box, 'p', tr('Гостевая книга закрыта.', 'The guestbook is closed.'));
      }
      (book.entries || []).forEach(entry => {
        const row = node(box, 'div', '', 'lp-entry');
        node(row, 'strong', entry.name);
        node(row, 'p', entry.text);
        if (model.owner) button(row, tr('Удалить запись', 'Delete entry'), () => request('property_guest_delete', { id: entry.id }));
      });
    }

    function shipPage(edit) {
      const box = panel(tr('Страница корабля и табличка', 'Ship page and plaque'));
      if (!edit) {
        node(box, 'strong', model.title);
        node(box, 'p', model.text);
      } else {
        const title = field(box, tr('Название на табличке', 'Plaque title'));
        title.value = model.title;
        title.maxLength = 50;
        const text = field(box, tr('Описание корабля', 'Ship description'));
        text.value = model.text;
        text.maxLength = 600;
        button(box, tr('Сохранить страницу', 'Save ship page'), () => request('property_ship_page', { title: title.value, text: text.value }));
      }
      if (model.kind === 'ship' && (model.published || edit && model.title))
        button(box, model.published ? tr('Снять публикацию в LagoonNet', 'Unpublish from LagoonNet') :
          tr('Опубликовать в LagoonNet', 'Publish to LagoonNet'), () => request('property_ship_public', { enabled: !model.published }));
    }

    function vesselDirectory() {
      const box = panel(tr('Корабли в LagoonNet', 'Ships in LagoonNet'));
      const name = field(box, tr('Поиск по названию судна', 'Search by ship name'));
      name.maxLength = 50;
      const results = node(box, 'div');
      button(box, tr('Найти страницу', 'Find ship page'), async event => {
        const query = name.value.trim();
        if (!query) return;
        const trigger = event.currentTarget;
        trigger.disabled = true;
        results.replaceChildren();
        try {
          const reply = await window.lagoonPlus('property_vessel_find', { query });
          if (!box.isConnected) return;
          if (!reply?.ok) {
            node(results, 'p', errorMessage(reply));
            return;
          }
          if (!reply.rows.length) node(results, 'p', tr('Опубликованные страницы не найдены.', 'No published ship pages found.'));
          reply.rows.forEach(ship => {
            node(results, 'h4', ship.title);
            node(results, 'p', ship.text);
          });
        } catch {
          if (box.isConnected) node(results, 'p', errorMessage({ error: 'offline' }));
        } finally {
          trigger.disabled = false;
        }
      });
    }

    function crew() {
      const box = panel(tr('Экипаж', 'Crew'));
      if (model.crew.length) {
        const list = node(box, 'ul');
        model.crew.forEach(member => {
          const row = node(list, 'li', '', 'lp-row');
          node(row, 'span', member.name);
          if (model.tier >= 2) button(row, tr('Убрать из списка', 'Remove from crew'),
            () => request('property_crew_remove', { id: member.id, title: member.name, version: model.crew_revision }));
        });
      }
      if (model.tier >= 2) {
        model.aboard.filter(member => !member.member).forEach(member => {
          const row = node(box, 'div', '', 'lp-row');
          node(row, 'span', member.name);
          button(row, tr('Добавить в экипаж', 'Add to crew'), () => request('property_crew', { id: member.id, enabled: true }));
        });
      }
    }

    function gallery() {
      const box = panel(tr('Фотогалерея экипажа', 'Crew photo gallery'));
      const files = model.gallery || [];
      if (!files.length) node(box, 'p', tr('Общих снимков пока нет.', 'There are no shared photos yet.'));
      files.forEach(photo => {
        const row = node(box, 'div', '', 'lp-row');
        node(row, 'span', `${photo.title} · ${photo.author}`);
        button(row, tr('Посмотреть', 'View'), async () => {
          if (pending) return;
          pending = true;
          status.textContent = tr('Загрузка снимка…', 'Loading photo…');
          try {
            const result = await window.lagoonDrive.readMedia('property_photo_open', { id: photo.id }, window.lagoonPlus);
            if (!view.isConnected) return;
            const dialog = node(document.body, 'dialog', '', 'lp-gallery-photo');
            node(dialog, 'h3', photo.title);
            const image = node(dialog, 'img');
            image.alt = photo.title;
            const url = URL.createObjectURL(result.blob);
            const revoke = event => {
              if (result.credits?.some(credit => credit.key === event.detail)) dialog.close();
            };
            dialog.addEventListener('close', () => {
              window.removeEventListener('lagoon-art-hidden', revoke);
              URL.revokeObjectURL(url);
              dialog.remove();
            }, { once: true });
            window.addEventListener('lagoon-art-hidden', revoke);
            button(dialog, tr('Закрыть', 'Close'), () => dialog.close());
            dialog.showModal();
            await window.lagoonPresentArtwork(image, url, result.credits || []);
            if (!image.hasAttribute('src')) dialog.close();
            status.textContent = '';
          } catch (error) {
            status.textContent = errorMessage({ error: error.message });
          } finally {
            pending = false;
          }
        });
        if (photo.removable) button(row, tr('Убрать снимок', 'Remove photo'), () => request('property_photo_remove', { id: photo.id }));
      });
      if (model.tier < 1) return;
      button(box, tr('Выбрать снимок из Lagoon Drive', 'Choose a photo from Lagoon Drive'), async event => {
        const trigger = event.currentTarget;
        trigger.disabled = true;
        try {
          const result = await window.lagoonPlus('property_photo_pick');
          if (!box.isConnected) return;
          if (!result?.ok) { status.textContent = errorMessage(result); return; }
          trigger.remove();
          if (!result.rows.length) { node(box, 'p', tr('В Lagoon Drive нет снимков.', 'Lagoon Drive has no photos.')); return; }
          const picker = select(box, tr('Ваш снимок', 'Your photo'), result.rows.map(photo => [photo.id, photo.name]), result.rows[0].id);
          button(box, tr('Поделиться с экипажем', 'Share with crew'), () => request('property_photo_add', { id: Number(picker.value) }));
        } catch {
          status.textContent = tr('Не удалось загрузить список снимков.', 'The photo list could not be loaded.');
        } finally {
          trigger.disabled = false;
        }
      });
    }

    function render() {
      body.replaceChildren();
      if (model.kind === 'apartment') {
        if (model.owner) { style(false); interiorKits(); furnitureGlow(); neon(); lightPresets(); presets(false); }
        guestbook();
      } else if (model.kind === 'ship') {
        if (model.fixed_desktop) desktop(model.design.desktop_theme, model.design.desktop_splash, false);
        style(true);
        neon();
        branding();
        presets(true);
        if (model.tier >= 2 || model.title) shipPage(model.tier >= 2);
        crew();
        gallery();
        const journal = panel(tr('Журнал путешествий', 'Travel log'));
        if (!model.travels.length) node(journal, 'p', tr('Прибытия после сверхсветовых перелётов появятся здесь.', 'Arrivals after FTL jumps will appear here.'));
        const log = node(journal, 'ul');
        model.travels.forEach(entry => node(log, 'li', entry));
      } else if (model.kind === 'ship_page') {
        shipPage(false);
      } else if (model.kind === 'ship_crew') {
        if (model.title) shipPage(false);
        gallery();
      } else {
        node(body, 'p', tr('Откройте Мастерскую в квартире или на борту своего шаттла.', 'Open the Workshop from an apartment or aboard your shuttle.'));
        button(body, tr('Проверить местоположение', 'Check location'), () => request('property_home'));
      }
      vesselDirectory();
    }

    request('property_home');
  }

  window.lagoonProperty = { mount, desktop, startupText(text) { splashText = text; } };
})();
