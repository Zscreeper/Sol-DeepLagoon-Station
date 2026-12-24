(() => {
  'use strict';

  const words = {
    ru: {
      game: 'Играть', board: 'Рейтинг', admin: 'Модерация', score: 'Счёт', level: 'Уровень', next: 'Дальше',
      start: 'Начать игру', restart: 'Новая игра', pause: 'Пауза', resume: 'Продолжить', paused: 'Игра на паузе',
      offline: 'Связь восстановлена. Продолжите игру.', finished: 'Партия завершена', field: 'Игровое поле',
      soundOn: 'Звук включён', soundOff: 'Звук выключен',
      keys: 'Управление', move: 'Движение', rotate: 'Поворот', accelerate: 'Ускорение', drop: 'Сброс', space: 'Пробел',
      alias: 'Псевдоним', aliasHelp: 'От 1 до 32 символов. Подпись нужна только для публикации.',
      publish: 'Опубликовать', published: 'Рекорд опубликован.', notBest: 'Ваш прежний рекорд не побит.',
      leaders: 'Топ-100', personal: 'Ваш результат', empty: 'Пока нет результатов.', noPersonal: 'У вас пока нет опубликованного рекорда.',
      rank: 'Место', character: 'Имя', hidden: 'Скрыт', banned: 'Публикация результатов для вас ограничена.',
      rename: 'Переподписать', renamed: 'Подпись обновлена.', report: 'Пожаловаться', reported: 'Жалоба отправлена.',
      cancel: 'Отмена', confirm: 'Подтвердить', reason: 'Причина', minutes: 'Срок в минутах', forever: 'Бессрочно',
      inactive: 'Заменён', active: 'Активен',
      scores: 'Результаты', reports: 'Жалобы', bans: 'Запреты', journal: 'Журнал',
      hide: 'Скрыть', restore: 'Вернуть', resolve: 'Закрыть жалобу', ban: 'Запретить публикацию', unban: 'Снять запрет',
      search: 'Поиск', searchHint: 'Псевдоним, имя или аккаунт', more: 'Ещё', refresh: 'Обновить', noRows: 'Записей нет.',
      done: 'Действие выполнено.', loading: 'Загрузка…', owner: 'Аккаунт', expires: 'До', lifted: 'Снят',
      resolved: 'Закрыта', pending: 'Открыта', record: 'Запись',
      invalid_alias: 'Введите псевдоним длиной от 1 до 32 символов.', alias_taken: 'Этот псевдоним уже занят.',
      not_found: 'Запись больше недоступна.', already_done: 'Это действие уже выполнено.', forbidden: 'Доступ ограничен.',
      blocked: 'Публикация результатов для вас ограничена.', invalid_reason: 'Проверьте причину.',
      invalid_request: 'Проверьте введённые данные.', invalid_actor: 'Не удалось определить имя участника.',
      timeout: 'Ответ не пришёл. Повторите попытку.', busy: 'Другая партия уже открыта. Повторите попытку позже.',
      failed: 'Действие не выполнено.',
    },
    en: {
      game: 'Play', board: 'Leaderboard', admin: 'Moderation', score: 'Score', level: 'Level', next: 'Next',
      start: 'Start game', restart: 'New game', pause: 'Pause', resume: 'Resume', paused: 'Game paused',
      offline: 'Connection restored. Resume when ready.', finished: 'Game over', field: 'Playfield',
      soundOn: 'Sound on', soundOff: 'Sound off',
      keys: 'Controls', move: 'Move', rotate: 'Rotate', accelerate: 'Accelerate', drop: 'Drop', space: 'Space',
      alias: 'Alias', aliasHelp: '1–32 characters. An alias is required to publish a score.',
      publish: 'Publish', published: 'High score published.', notBest: 'Your previous best still stands.',
      leaders: 'Top 100', personal: 'Your result', empty: 'No scores yet.', noPersonal: 'You have no published high score yet.',
      rank: 'Rank', character: 'Name', hidden: 'Hidden', banned: 'You are restricted from publishing scores.',
      rename: 'Change alias', renamed: 'Alias updated.', report: 'Report', reported: 'Report submitted.',
      cancel: 'Cancel', confirm: 'Confirm', reason: 'Reason', minutes: 'Duration in minutes', forever: 'Indefinite',
      inactive: 'Superseded', active: 'Active',
      scores: 'Scores', reports: 'Reports', bans: 'Restrictions', journal: 'Journal',
      hide: 'Hide', restore: 'Restore', resolve: 'Resolve report', ban: 'Restrict publishing', unban: 'Lift restriction',
      search: 'Search', searchHint: 'Alias, name or account', more: 'More', refresh: 'Refresh', noRows: 'No entries.',
      done: 'Action completed.', loading: 'Loading…', owner: 'Account', expires: 'Until', lifted: 'Lifted',
      resolved: 'Resolved', pending: 'Open', record: 'Entry',
      invalid_alias: 'Use an alias with 1–32 characters.', alias_taken: 'This alias is taken.',
      not_found: 'The entry is no longer available.', already_done: 'This action was already completed.', forbidden: 'Access restricted.',
      blocked: 'You are restricted from publishing scores.', invalid_reason: 'Check the reason.',
      invalid_request: 'Check your input.', invalid_actor: 'Participant name unavailable.',
      timeout: 'No response. Please try again.', busy: 'Another game is already open. Try again later.',
      failed: 'Action failed.',
    },
  };
  const keyActions = {
    ArrowLeft: 'left', KeyA: 'left', ArrowRight: 'right', KeyD: 'right',
    ArrowDown: 'down', KeyS: 'down', ArrowUp: 'rotate', KeyW: 'rotate', Space: 'drop',
  };
  // Some embedded Chromium builds report extended arrows as keypad scan codes.
  // Prefer the physical letter for non-Latin layouts; use the browser key as
  // a fallback when the native host only populated the virtual key.
  const keyFallback = new Map([
    ['ArrowLeft', 'ArrowLeft'], ['ArrowRight', 'ArrowRight'], ['ArrowUp', 'ArrowUp'], ['ArrowDown', 'ArrowDown'],
    [' ', 'Space'], ['a', 'KeyA'], ['ф', 'KeyA'], ['d', 'KeyD'], ['в', 'KeyD'],
    ['w', 'KeyW'], ['ц', 'KeyW'], ['s', 'KeyS'], ['ы', 'KeyS'],
  ]);
  function inputCode(event) {
    if (Object.hasOwn(keyActions, event.code)) return event.code;
    return keyFallback.get(event.key) || keyFallback.get(event.key.toLowerCase());
  }
  const releases = { left: 'leftup', right: 'rightup', down: 'downup' };
  const colors = ['#ff587d', '#ff915e', '#f9df72', '#70ffbb', '#557cff', '#4ce8ff', '#bd79ff'];
  const graphemes = new Intl.Segmenter(undefined, { granularity: 'grapheme' });
  const draftLifetime = 120000;
  let soundEnabled = false;
  let draft;

  function clearDraft() {
    draft = undefined;
  }

  function create(_route, lang, api) {
    const w = words[lang] || words.en;
    const { root, node, request, time } = api;
    const text = (element, value) => {
      if (element.textContent !== value) element.textContent = value;
    };
    const number = new Intl.NumberFormat(lang);
    const format = value => Number.isFinite(value) ? number.format(value) : '—';
    const wrap = node(root.querySelector('.ls-content') || root, 'section', 'la');
    const header = node(wrap, 'header', 'la-header');
    node(header, 'h1', 'la-logo', 'Tetris');
    const nav = node(header, 'nav', 'la-nav');
    const main = node(wrap, 'div', 'la-main');
    const live = node(wrap, 'p', 'la-live');
    live.setAttribute('role', 'status');
    live.hidden = true;

    const tabs = new Map();
    const heldKeys = new Map();
    const listeners = new AbortController();
    const listen = (element, event, callback) =>
      element.addEventListener(event, callback, { signal: listeners.signal });
    const nativeWindow = root.closest('.os-window');
    let disposed = false;
    let pending = false;
    let view;
    let game;
    let board;
    let boardView;
    let moderation;
    let moderationView;
    let current = null;
    let blocked = true;
    let awaitingFocus = false;
    let pauseSent = false;
    let submittedRound = null;
    let drawRequest = 0;
    let sound;
    let modal;

    function announce(value, error = false) {
      text(live, value);
      live.hidden = !value;
      live.classList.toggle('la-error', error);
    }

    function button(parent, label, name, click, primary = false) {
      const element = node(parent, 'button', primary ? 'la-button la-primary' : 'la-button', label);
      element.type = 'button';
      element.dataset.arcadeAction = name;
      element.addEventListener('click', click);
      return element;
    }

    function get(action, fields, accept, reading = false, finish = () => {}) {
      if (pending || disposed || api.busy?.()) return false;
      pending = true;
      syncPending();
      if (reading) announce(w.loading);
      request(action, fields, response => {
        pending = false;
        if (disposed) return;
        syncPending();
        announce('');
        accept(response);
        finish(true);
      }, response => {
        pending = false;
        if (disposed) return;
        syncPending();
        announce(w[response?.error] || w.failed, true);
        finish(false);
      }, reading);
      return true;
    }

    function syncPending() {
      for (const tab of tabs.values()) tab.disabled = pending;
      const start = game?.overlay.querySelector('[data-arcade-action=start]');
      if (start) start.disabled = pending;
    }

    function soundLabel(element) {
      text(element, soundEnabled ? w.soundOn : w.soundOff);
      element.setAttribute('aria-pressed', String(soundEnabled));
    }

    function beep(frequency, duration = .08) {
      if (!soundEnabled || !sound || sound.state !== 'running') return;
      const oscillator = sound.createOscillator();
      const gain = sound.createGain();
      const at = sound.currentTime;
      const tone = window.lagoonDesign?.designs?.find(x=>x.kind==='tone')?.slot || 0;
      oscillator.type = ['triangle','sine','triangle','sine'][tone] || 'triangle';
      oscillator.frequency.value = frequency * ([1, 1.5, .5, 1][tone] || 1);
      if (tone === 3) oscillator.frequency.exponentialRampToValueAtTime(frequency * 1.25, at + duration);
      gain.gain.setValueAtTime(.055, at);
      gain.gain.exponentialRampToValueAtTime(.001, at + duration);
      oscillator.connect(gain).connect(sound.destination);
      oscillator.start(at);
      oscillator.stop(at + duration);
    }

    function enableAudio() {
      if (soundEnabled && window.AudioContext) {
        sound ||= new AudioContext();
        void sound.resume().catch(() => {});
      }
    }

    function visible() {
      return !disposed && !document.hidden && document.hasFocus() && wrap.isConnected &&
        !!wrap.getClientRects().length && (!nativeWindow || nativeWindow.classList.contains('front'));
    }

    function send(action) {
      if (current?.round != null) api.input?.(current.round, action);
    }

    function release() {
      const actions = new Set(heldKeys.values());
      heldKeys.clear();
      for (const action of actions) {
        if (releases[action]) send(releases[action]);
      }
    }

    function pause() {
      release();
      blocked = true;
      awaitingFocus = false;
      if (current?.status === 'running' && !pauseSent) {
        pauseSent = true;
        send('pause');
      }
    }

    function eligible() {
      return view === 'game' && visible() && document.activeElement === game?.field;
    }

    function focusField() {
      if (game && view === 'game' && visible()) game.field.focus({ preventScroll: true });
    }

    function keyDown(event) {
      const code = inputCode(event);
      const action = keyActions[code];
      if (!action || !eligible() || blocked || current?.status !== 'running' ||
          event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
      event.preventDefault();
      event.stopPropagation();
      if (event.repeat || heldKeys.has(code)) return;
      const alreadyHeld = [...heldKeys.values()].includes(action);
      heldKeys.set(code, action);
      if (!releases[action] || !alreadyHeld) send(action);
      if (action === 'drop') beep(164);
    }

    function keyUp(event) {
      const code = inputCode(event);
      const action = heldKeys.get(code);
      if (!action) return;
      event.preventDefault();
      event.stopPropagation();
      heldKeys.delete(code);
      if (releases[action] && ![...heldKeys.values()].includes(action)) send(releases[action]);
    }

    function paint(canvas, blocks, columns, rows, preview = false) {
      const stamp = blocks.map(block => block.join(',')).sort().join(';');
      if (canvas.dataset.frame === stamp) return;
      canvas.dataset.frame = stamp;
      const ctx = canvas.getContext('2d');
      const cell = canvas.width / columns;
      ctx.clearRect(0, 0, canvas.width, canvas.height);
      if (!blocks.length) return;
      const xs = blocks.map(block => block[0]);
      const ys = blocks.map(block => block[1]);
      const offsetX = preview ? (columns - 1 - Math.min(...xs) - Math.max(...xs)) / 2 : 0;
      const offsetY = preview ? (rows - 1 - Math.min(...ys) - Math.max(...ys)) / 2 : 0;
      for (const [x, y, color] of blocks) {
        const px = (x + offsetX) * cell;
        const py = (y + offsetY) * cell;
        const ghost = color >= colors.length;
        ctx.globalAlpha = ghost ? .4 : 1;
        ctx.fillStyle = ctx.strokeStyle = colors[color % colors.length];
        if (ghost) {
          ctx.lineWidth = 2;
          ctx.strokeRect(px + 4, py + 4, cell - 8, cell - 8);
        } else {
          ctx.fillRect(px + 2, py + 2, cell - 4, cell - 4);
          ctx.fillStyle = '#ffffff73';
          ctx.fillRect(px + 5, py + 5, cell - 10, 2);
          ctx.fillStyle = '#00000038';
          ctx.fillRect(px + 5, py + cell - 6, cell - 10, 2);
        }
      }
      ctx.globalAlpha = 1;
    }

    function draw() {
      drawRequest = 0;
      if (!game || view !== 'game' || !visible()) return;
      paint(game.field, current?.field || [], 10, 20);
      paint(game.preview, current?.next || [], 5, 4, true);
      text(game.points, format(current?.points ?? 0));
      text(game.level, format(current?.level ?? 1));
    }

    function scheduleDraw() {
      if (!drawRequest && view === 'game') drawRequest = requestAnimationFrame(draw);
    }

    function labelInput(parent, label, type = 'text') {
      const wrap = node(parent, 'label', 'la-label', label);
      const input = node(wrap, 'input');
      input.type = type;
      return input;
    }

    function aliasInput(parent) {
      const input = labelInput(parent, w.alias);
      input.autocomplete = 'off';
      input.maxLength = 256;
      input.required = true;
      return input;
    }

    function aliasValue(input) {
      const value = input.value.trim().normalize('NFC');
      if (value && [...graphemes.segment(value)].length <= 32) return value;
      announce(w.invalid_alias, true);
      input.focus();
      return null;
    }

    function status() {
      if (!game || view !== 'game') return;
      const phase = current?.status || 'idle';
      const submitted = current?.published === true || submittedRound === current?.round;
      if (phase === game.phase && current?.round === game.round && current?.reason === game.reason &&
          submitted === game.submitted) return;
      game.phase = phase;
      game.round = current?.round;
      game.reason = current?.reason;
      game.submitted = submitted;
      game.scene.dataset.phase = phase;
      game.controls.replaceChildren();
      game.overlay.replaceChildren();
      game.controls.hidden = phase !== 'running' && phase !== 'paused';
      game.overlay.hidden = !game.controls.hidden;
      if (phase === 'running') {
        button(game.controls, w.pause, 'pause', pause);
      } else if (phase === 'paused') {
        node(game.controls, 'p', '', current.reason === 'offline' ? w.offline : w.paused);
        button(game.controls, w.resume, 'resume', () => {
          enableAudio();
          awaitingFocus = true;
          pauseSent = false;
          send('resume');
        }, true);
      } else {
        if (phase === 'finished') {
          node(game.overlay, 'h2', '', w.finished + ' · ' + format(current.points));
          if (!game.submitted) {
            const form = node(game.overlay, 'form', 'la-form');
            const input = aliasInput(form);
            const draftRound = current.round;
            if (draft?.round === draftRound && draft?.expires > Date.now()) input.value = draft.text;
            input.addEventListener('input', () => {
              draft = { round: draftRound, text: input.value, expires: Date.now() + draftLifetime };
            });
            node(form, 'small', 'la-muted', w.aliasHelp);
            const publish = button(form, w.publish, 'publish', () => {}, true);
            publish.type = 'submit';
            form.addEventListener('submit', event => {
              event.preventDefault();
              const value = aliasValue(input);
              const round = current?.round;
              if (value === null || round !== game.round) return;
              if (get('submit', { id: round, text: value }, response => {
                submittedRound = round;
                if (draft?.round === round) clearDraft();
                board = null;
                announce(response.submitted ? w.published : w.notBest);
                status();
              }, false, () => { publish.disabled = false; })) publish.disabled = true;
            });
          }
        }
        const start = button(game.overlay, phase === 'finished' ? w.restart : w.start, 'start', () => {
          enableAudio();
          awaitingFocus = true;
          if (!get('start', {}, response => frame(response.frame), false, () => {
            if (current?.status !== 'running') awaitingFocus = false;
          })) awaitingFocus = false;
        }, phase === 'idle');
        start.disabled = pending;
      }
    }

    function keys(parent) {
      const legend = node(parent, 'div', 'la-legend');
      legend.id = 'la-key-help';
      node(legend, 'h2', '', w.keys);
      const list = node(legend, 'dl');
      const descriptions = [
        [w.move, ['←', '→', 'A', 'D']],
        [w.rotate, ['↑', 'W']],
        [w.accelerate, ['↓', 'S']],
        [w.drop, [w.space]],
      ];
      for (const [label, shortcuts] of descriptions) {
        node(list, 'dt', '', label);
        const group = node(list, 'dd');
        for (const key of shortcuts) node(group, 'kbd', '', key);
      }
    }

    function frame(next) {
      if (disposed) return;
      const previous = current;
      if (previous?.round !== next?.round || next?.status !== 'running') release();
      current = next ?? null;
      if (draft && (draft.expires <= Date.now() || current &&
          (draft.round !== current.round || current.published))) clearDraft();
      if (current?.status === 'running') {
        if (awaitingFocus) {
          awaitingFocus = false;
          pauseSent = false;
          focusField();
          blocked = !eligible();
          if (blocked) pause();
        } else if (previous?.round !== current.round || previous?.status !== 'running') {
          pauseSent = false;
          pause();
        }
      } else {
        blocked = true;
        pauseSent = false;
      }
      if (view === 'game' && visible() && previous && previous.round === next?.round) {
        if (next.status === 'finished' && previous.status !== 'finished') beep(105, .22);
        else if (next.points > previous.points) beep(660, .09);
      }
      status();
      scheduleDraw();
    }

    function buildGame() {
      const scene = node(main, 'section', 'la-scene');
      const left = node(scene, 'div', 'la-rail la-left');
      const stats = node(left, 'dl', 'la-stats');
      node(stats, 'dt', '', w.score);
      const points = node(stats, 'dd');
      node(stats, 'dt', '', w.level);
      const level = node(stats, 'dd');
      keys(left);
      const field = node(scene, 'canvas', 'la-field');
      field.width = 300;
      field.height = 600;
      field.tabIndex = 0;
      field.setAttribute('aria-label', w.field);
      field.setAttribute('aria-describedby', 'la-key-help');
      field.addEventListener('keydown', keyDown);
      field.addEventListener('keyup', keyUp);
      field.addEventListener('blur', pause);
      const right = node(scene, 'div', 'la-rail la-right');
      const next = node(right, 'div', 'la-next');
      node(next, 'b', '', w.next);
      const preview = node(next, 'canvas');
      preview.width = 120;
      preview.height = 96;
      preview.setAttribute('role', 'img');
      preview.setAttribute('aria-label', w.next);
      const controls = node(right, 'div', 'la-controls');
      const overlay = node(scene, 'div', 'la-overlay');
      game = { scene, points, level, field, preview, controls, overlay };
      status();
      scheduleDraw();
    }
    function showDialog(label, fieldLabel, action, options = {}) {
      pause();
      modal?.close();
      const dialog = node(wrap, 'dialog', 'la-dialog');
      modal = dialog;
      node(dialog, 'h2', '', label);
      const form = node(dialog, 'form', 'la-form');
      const input = options.alias ? aliasInput(form) : node(node(form, 'label', 'la-label', fieldLabel), 'textarea');
      input.required = true;
      if (!options.alias) input.maxLength = 1000;
      let minutes;
      if (options.duration) {
        minutes = labelInput(form, w.minutes, 'number');
        minutes.min = '1';
        minutes.max = '5256000';
        minutes.placeholder = w.forever;
      }
      const actions = node(form, 'div', 'la-actions');
      button(actions, w.cancel, 'cancel', () => dialog.close());
      const confirm = button(actions, w.confirm, 'confirm', () => {}, true);
      confirm.type = 'submit';
      const error = node(dialog, 'p', 'la-error');
      error.setAttribute('role', 'status');
      form.addEventListener('submit', event => {
        event.preventDefault();
        const value = options.alias ? aliasValue(input) : input.value.trim();
        if (value === null || !value || (!options.alias && [...value].length > 500)) {
          text(error, options.alias ? w.invalid_alias : w.invalid_reason);
          return;
        }
        const accepted = action(value, minutes?.value ? Number(minutes.value) : 0, () => dialog.close(), ok => {
          if (ok) return;
          confirm.disabled = false;
          text(error, live.textContent);
        });
        if (accepted) confirm.disabled = true;
      });
      dialog.addEventListener('close', () => {
        if (modal === dialog) modal = null;
        dialog.remove();
      });
      dialog.showModal();
      input.focus();
    }

    function ownCard(parent, row) {
      if (!row) {
        node(parent, 'p', 'la-muted', w.noPersonal);
        return;
      }
      const card = node(parent, 'div', 'la-record la-own');
      node(card, 'strong', '', row.alias);
      node(card, 'span', 'la-muted', row.character);
      node(card, 'b', 'la-numeric', format(row.score));
      node(card, 'span', '', row.hidden ? w.hidden : row.rank ? '#' + row.rank : '—');
      if (row.hidden && !board.banned) {
        button(card, w.rename, 'rename', () => showDialog(w.rename, w.alias, (value, _minutes, close, failed) =>
          get('rename', { id: row.id, text: value }, response => {
            close();
            board.mine = response.mine;
            renderBoard();
            announce(w.renamed);
            loadBoard(false, true);
          }, false, failed), { alias: true }));
      }
    }

    function leaderRow(table, row) {
      const tr = node(table, 'tr');
      if (row.rank <= 3) tr.dataset.podium = String(row.rank);
      if (row.id === board.mine?.id) tr.classList.add('la-table-own');
      const rank = node(tr, 'td', 'la-numeric');
      node(rank, 'span', 'la-place', format(row.rank));
      const alias = node(tr, 'th', 'la-player', row.alias);
      alias.scope = 'row';
      if (row.accent) alias.dataset.accent = String(row.accent);
      node(tr, 'td', 'la-character', row.character);
      node(tr, 'td', 'la-numeric la-score-cell', format(row.score));
      const tools = node(tr, 'td', 'la-row-tools');
      if (!api.admin && row.id !== board.mine?.id) {
        button(tools, w.report, 'report', () => showDialog(w.report, w.reason, (value, _minutes, close, failed) =>
          get('report', { id: row.id, text: value }, () => {
            close();
            announce(w.reported);
          }, false, failed)));
      }
    }

    function renderBoard() {
      if (view !== 'board' || !board) return;
      boardView.replaceChildren();
      if (!api.admin) {
        node(boardView, 'h2', '', w.personal);
        if (board.banned) node(boardView, 'p', 'la-muted', w.banned);
        ownCard(boardView, board.mine);
      }
      const leaderboard = node(boardView, 'h2', '', w.leaders);
      leaderboard.id = 'la-leaderboard-heading';
      if (!board.rows?.length) {
        node(boardView, 'p', 'la-muted', w.empty);
        return;
      }
      const table = node(node(boardView, 'div', 'la-table-wrap'), 'table', 'la-table');
      table.setAttribute('aria-labelledby', leaderboard.id);
      const heading = node(node(table, 'thead'), 'tr');
      for (const label of [w.rank, w.alias, w.character, w.score, '']) node(heading, 'th', '', label).scope = 'col';
      const body = node(table, 'tbody');
      for (const row of board.rows) leaderRow(body, row);
    }

    function loadBoard(reading = true, preserveMessage = false) {
      const message = live.textContent;
      get('board', {}, response => {
        board = response;
        renderBoard();
        if (preserveMessage) announce(message);
      }, reading);
    }

    const adminSections = ['scores', 'reports', 'bans', 'journal'];
    let adminSection = 'scores';
    let adminQuery = '';
    let adminCursor = 0;
    let adminRows = [];

    function moderate(container, action, id) {
      button(container, w[action], action, () => {
        showDialog(w[action], w.reason, (value, minutes, close, failed) => {
          const fields = { id, text: value };
          if (action === 'ban') fields.minutes = minutes;
          return get(action, fields, () => {
            close();
            board = null;
            loadAdmin(false, true);
          }, false, failed);
        }, { duration: action === 'ban' });
      });
    }

    function adminRecord(row) {
      const article = node(moderationView, 'article', 'la-record');
      const body = node(article, 'div', 'la-record-main');
      const title = adminSection === 'journal' ? w[row.action] || row.action
        : row.alias || row.owner_name || row.owner_uid || w.record;
      node(body, 'strong', '', title);
      const details = node(body, 'div', 'la-meta');
      for (const value of [row.character, row.actor_name || row.actor, row.owner_name === title ? '' : row.owner_name]) {
        if (value) node(details, 'span', '', value);
      }
      if (row.owner_uid) node(details, 'span', '', row.owner_uid);
      if (Number.isFinite(row.score)) node(details, 'b', 'la-numeric', format(row.score));
      time?.(details, row.created ?? row.at);
      node(details, 'span', '', '#' + row.id);
      if (row.score_id) node(details, 'span', '', w.record + ' #' + row.score_id);
      if (row.item_id) node(details, 'span', '', w.record + ' #' + row.item_id);
      if (row.reason) node(body, 'p', '', row.reason);
      if (row.resolution) node(body, 'p', '', row.resolution);
      if (row.details) node(body, 'p', '', typeof row.details === 'string' ? row.details : JSON.stringify(row.details));
      const actions = node(article, 'div', 'la-actions');
      if (adminSection === 'scores') {
        node(details, 'b', '', row.hidden ? w.hidden : row.active ? w.active : w.inactive);
        if (row.active) moderate(actions, row.hidden ? 'restore' : 'hide', row.id);
        moderate(actions, 'ban', row.id);
      } else if (adminSection === 'reports') {
        node(details, 'b', '', row.resolved ? w.resolved : w.pending);
        if (!row.resolved) moderate(actions, 'resolve', row.id);
        if (row.score_id) {
          moderate(actions, 'hide', row.score_id);
          moderate(actions, 'ban', row.score_id);
        }
      } else if (adminSection === 'bans') {
        if (row.expires) {
          node(details, 'span', '', w.expires);
          time?.(details, row.expires);
        } else node(details, 'span', '', w.forever);
        if (row.lifted) node(details, 'b', '', w.lifted);
        else moderate(actions, 'unban', row.id);
      }
    }

    function loadAdmin(older = false, changed = false) {
      const section = adminSection;
      const fields = { query: adminQuery };
      if (older && adminCursor) fields.before = adminCursor;
      get(section, fields, response => {
        if (view !== 'admin' || adminSection !== section) return;
        adminRows = older ? [...adminRows, ...response.rows] : response.rows;
        adminCursor = response.next;
        moderationView.replaceChildren();
        if (!adminRows.length) node(moderationView, 'p', 'la-muted', w.noRows);
        for (const row of adminRows) adminRecord(row);
        if (adminCursor) button(moderationView, w.more, 'more', () => loadAdmin(true));
        if (changed) announce(w.done);
      }, true);
    }

    function selectAdmin(section) {
      if (pending) return;
      adminSection = section;
      adminCursor = 0;
      adminRows = [];
      for (const item of moderation.querySelectorAll('[data-admin-section]')) {
        item.setAttribute('aria-pressed', String(item.dataset.adminSection === section));
      }
      moderationView.replaceChildren();
      loadAdmin();
    }

    function buildAdmin() {
      moderation = node(main, 'section', 'la-panel');
      const sections = node(moderation, 'div', 'la-actions');
      for (const section of adminSections) {
        const tab = button(sections, w[section], section, () => selectAdmin(section));
        tab.dataset.adminSection = section;
      }
      const form = node(moderation, 'form', 'la-search');
      const query = labelInput(form, w.search, 'search');
      query.value = adminQuery;
      query.placeholder = w.searchHint;
      query.maxLength = 120;
      const filter = button(form, w.search, 'search', () => {});
      filter.type = 'submit';
      form.addEventListener('submit', event => {
        event.preventDefault();
        if (pending) return;
        adminQuery = query.value.trim();
        selectAdmin(adminSection);
      });
      moderationView = node(moderation, 'div', 'la-list');
      selectAdmin(adminSection);
    }

    function select(next) {
      if (pending || next === view) return;
      if (view === 'game') pause();
      view = next;
      wrap.dataset.view = view;
      main.replaceChildren();
      announce('');
      for (const [name, tab] of tabs) tab.setAttribute('aria-pressed', String(name === view));
      if (view === 'game') buildGame();
      else if (view === 'admin') buildAdmin();
      else {
        const outer = node(main, 'section', 'la-panel');
        const bar = node(outer, 'div', 'la-actions la-board-bar');
        button(bar, w.refresh, 'refresh', () => loadBoard());
        boardView = node(outer, 'div');
        renderBoard();
        loadBoard();
      }
    }

    if (!api.admin) tabs.set('game', button(nav, w.game, 'game', () => select('game')));
    tabs.set('board', button(nav, w.board, 'board', () => select('board')));
    if (api.admin) tabs.set('admin', button(nav, w.admin, 'admin', () => select('admin')));
    else {
      const toggle = button(nav, '', 'sound', () => {
        soundEnabled = !soundEnabled;
        soundLabel(toggle);
        enableAudio();
      });
      soundLabel(toggle);
    }

    function visibility() {
      if (!visible()) pause();
      else scheduleDraw();
    }

    listen(window, 'blur', pause);
    listen(window, 'focus', visibility);
    listen(document, 'visibilitychange', visibility);
    listen(window, 'pagehide', pause);
    const observer = new MutationObserver(visibility);
    if (nativeWindow) observer.observe(nativeWindow, { attributeFilter: ['class', 'hidden'] });

    return {
      load() {
        select(api.admin ? 'admin' : 'game');
        if (!api.admin) get('state', {}, response => frame(response.frame), true);
      },
      frame,
      pause,
      dispose() {
        if (disposed) return;
        pause();
        if (draft && draft.round === current?.round) {
          draft.expires = Date.now() + draftLifetime;
        }
        disposed = true;
        cancelAnimationFrame(drawRequest);
        listeners.abort();
        observer.disconnect();
        modal?.close();
        void sound?.close().catch(() => {});
        wrap.remove();
      },
    };
  }

  window.lagoonArcade = { create, clearDraft };
})();
