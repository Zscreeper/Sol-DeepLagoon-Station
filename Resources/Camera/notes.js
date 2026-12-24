(() => {
  'use strict';

  const texts = {
    ru: {
      newNote: 'Новая заметка', defaultTitle: 'Без названия', list: 'Список заметок',
      title: 'Название заметки', body: 'Текст заметки', bodyHint: 'Напишите заметку…',
      empty: 'Создайте заметку', choose: 'Выберите заметку', remove: 'Удалить',
      confirm: 'Удалить эту заметку?', cancel: 'Отмена', retry: 'Повторить',
      loading: 'Загрузка…', creating: 'Создание…', deleting: 'Удаление…',
      saving: 'Сохранение…', saved: 'Сохранено', invalid: 'Проверьте название и текст',
      invalidTitle: limit => 'Введите название до ' + limit + ' знаков',
      invalidBody: 'Текст содержит недопустимые знаки',
      missing: 'Заметка недоступна', full: 'Достигнут лимит заметок', timeout: 'Нет ответа от компьютера',
    },
    en: {
      newNote: 'New note', defaultTitle: 'Untitled', list: 'Notes list',
      title: 'Note title', body: 'Note text', bodyHint: 'Write a note…',
      empty: 'Create a note', choose: 'Select a note', remove: 'Delete',
      confirm: 'Delete this note?', cancel: 'Cancel', retry: 'Retry',
      loading: 'Loading…', creating: 'Creating…', deleting: 'Deleting…',
      saving: 'Saving…', saved: 'Saved', invalid: 'Check the title and note',
      invalidTitle: limit => 'Enter a title up to ' + limit + ' characters',
      invalidBody: 'The note contains unsupported characters',
      missing: 'Note unavailable', full: 'Notes limit reached', timeout: 'No response from this computer',
    },
  };
  const saveDelay = 450;
  const replyTimeout = 2400;
  const encoder = new TextEncoder();
  let app = null;

  function encode(text) {
    let bytes = '';
    for (const byte of encoder.encode(text)) bytes += String.fromCharCode(byte);
    return btoa(bytes).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  }

  function mount(host, language) {
    if (app) return;
    const text = texts[language] || texts.en;
    host.innerHTML = `
      <div class="lagoon-notes">
        <div class="lagoon-notes-sidebar">
          <div class="lagoon-notes-toolbar">
            <button type="button" class="lagoon-notes-new"></button>
            <span class="lagoon-notes-quota"></span>
          </div>
          <div class="lagoon-notes-list" role="group"></div>
        </div>
        <div class="lagoon-notes-content">
          <div class="lagoon-notes-empty"></div>
          <div class="lagoon-notes-editor" hidden>
            <input class="lagoon-notes-title" type="text" autocomplete="off" spellcheck="false">
            <textarea class="lagoon-notes-body"></textarea>
          </div>
          <div class="lagoon-notes-footer">
            <div class="lagoon-notes-detail">
              <span class="lagoon-notes-status" role="status" aria-live="polite"></span>
              <span class="lagoon-notes-counter" hidden></span>
              <button type="button" class="lagoon-notes-retry" hidden></button>
              <button type="button" class="lagoon-notes-remove" hidden></button>
            </div>
            <div class="lagoon-notes-confirm" role="group" hidden>
              <span class="lagoon-notes-warning"></span>
              <button type="button" class="lagoon-notes-cancel"></button>
              <button type="button" class="lagoon-notes-delete"></button>
            </div>
          </div>
        </div>
        <iframe class="lagoon-notes-sink" title="Lagoon OS" hidden></iframe>
      </div>`;

    const get = name => host.querySelector('.lagoon-notes-' + name);
    const list = get('list'), quota = get('quota'), add = get('new'), empty = get('empty');
    const title = get('title'), body = get('body'), editor = get('editor'), counter = get('counter');
    const status = get('status'), retry = get('retry'), remove = get('remove');
    const confirm = get('confirm'), cancel = get('cancel'), deleteNote = get('delete'), sink = get('sink');

    list.setAttribute('aria-label', text.list);
    title.setAttribute('aria-label', text.title);
    body.setAttribute('aria-label', text.body);
    title.placeholder = text.title;
    body.placeholder = text.bodyHint;
    confirm.setAttribute('aria-label', text.confirm);
    get('warning').textContent = text.confirm;
    add.textContent = text.newNote;
    remove.textContent = deleteNote.textContent = text.remove;
    cancel.textContent = text.cancel;
    retry.textContent = text.retry;

    const catalog = new Map(), drafts = new Map();
    let selected = 0, confirming = false, limits = null, notice = '';
    let nextAction = { action: 'list', id: 0 };
    let inflight = null, sequence = 0, saveTimer = 0, flightTimer = 0;
    const currentDraft = () => drafts.get(selected);
    const dirty = draft => draft.title.trim() !== draft.savedTitle || draft.body !== draft.savedBody;
    const canNavigate = () => limits && !nextAction && (!inflight || inflight.action === 'save');

    function validation(draft) {
      const name = draft.title.trim();
      if (!name || Array.from(name).length > limits.title || /[\u0000-\u001f\u007f-\u009f\u2028\u2029]/.test(name) ||
          Array.from(name).some(character => character.length === 1 && /[\ud800-\udfff]/.test(character)))
        return text.invalidTitle(limits.title);
      if (draft.body.length > limits.body || /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/.test(draft.body) ||
          Array.from(draft.body).some(character => character.length === 1 && /[\ud800-\udfff]/.test(character)))
        return text.invalidBody;
      return '';
    }

    function renderList() {
      const buttons = [];
      for (const [id, name] of [...catalog].sort(([left], [right]) => right - left)) {
        const button = document.createElement('button');
        button.type = 'button';
        button.textContent = button.title = name;
        if (id === selected) button.setAttribute('aria-current', 'true');
        button.addEventListener('click', () => selectNote(id));
        buttons.push(button);
      }
      list.replaceChildren(...buttons);
      quota.textContent = limits ? catalog.size + '/' + limits.count : '';
    }

    function renderEditor() {
      const draft = currentDraft();
      editor.hidden = !draft;
      empty.hidden = !!draft;
      empty.textContent = !limits || selected ? '' : catalog.size ? text.choose : text.empty;
      title.value = draft?.title || '';
      body.value = draft?.body || '';
    }

    function renderStatus() {
      const draft = currentDraft();
      const validationError = draft?.error;
      const failed = inflight?.failed;
      const operation = inflight?.action || nextAction?.action;
      let label = '', error = false;
      if (failed || notice || validationError) {
        label = failed ? text.timeout : notice || validationError;
        error = true;
      } else if (operation === 'list' || operation === 'read') {
        label = text.loading;
      } else if (operation === 'create' || operation === 'delete') {
        label = operation === 'create' ? text.creating : text.deleting;
      } else if (draft) {
        label = dirty(draft) || (operation === 'save' && inflight?.id === selected) ? text.saving : text.saved;
      }

      if (status.textContent !== label) status.textContent = label;
      status.classList.toggle('lagoon-notes-error', error);
      const navigating = canNavigate();
      add.disabled = !navigating || catalog.size >= limits.count || confirming;
      for (const button of list.children) button.disabled = !navigating || confirming;
      counter.hidden = !draft || !!failed;
      counter.textContent = draft ? draft.body.length + '/' + limits.body : '';
      retry.hidden = !failed;
      remove.hidden = !draft;
      remove.disabled = !navigating || confirming;
      confirm.hidden = !confirming;
      title.disabled = body.disabled = confirming || nextAction?.action === 'delete' ||
        operation === 'delete' && inflight?.id === selected;
    }

    function selectNote(id) {
      if (!canNavigate() || confirming || id === selected) return;
      selected = id;
      notice = '';
      if (!drafts.has(id)) nextAction = { action: 'read', id };
      renderList();
      renderEditor();
      pump();
    }

    function send(request) {
      request.attempt++;
      request.failed = false;
      // The WebView host cancels this navigation before resource dispatch. Keep
      // private text out of fetch(), including retries and lifecycle calls.
      sink.src = 'note?' + [request.requestId, request.attempt, request.action,
        request.id, request.title64, request.body64].join('.');
      flightTimer = setTimeout(() => {
        if (inflight !== request) return;
        if (request.attempt % 2 === 1) send(request);
        else {
          request.failed = true;
          renderStatus();
        }
      }, replyTimeout);
      renderStatus();
    }

    function pump() {
      clearTimeout(saveTimer);
      if (inflight) {
        renderStatus();
        return;
      }

      let request = nextAction;
      nextAction = null;
      if (!request) {
        const now = Date.now();
        let nextSave = Infinity;
        for (const [id, draft] of drafts) {
          if (!dirty(draft) || draft.error || confirming && id === selected) continue;
          if (draft.due > now) {
            nextSave = Math.min(nextSave, draft.due);
            continue;
          }
          request = { action: 'save', id, title: draft.title.trim(), body: draft.body };
          break;
        }
        if (!request && Number.isFinite(nextSave)) saveTimer = setTimeout(pump, nextSave - now);
      }

      if (!request) {
        renderStatus();
        return;
      }
      request.requestId = ++sequence;
      request.attempt = 0;
      request.title64 = encode(request.title || '');
      request.body64 = encode(request.body || '');
      inflight = request;
      send(request);
    }

    function storeDraft(id, name, content) {
      drafts.set(id, { title: name, body: content, savedTitle: name, savedBody: content, due: 0, error: '' });
    }

    function forget(id) {
      catalog.delete(id);
      drafts.delete(id);
      if (selected === id) {
        selected = 0;
        confirming = false;
        renderEditor();
      }
      renderList();
    }

    function accept(reply) {
      const request = inflight;
      if (!request || request.requestId !== reply.requestId) return;
      clearTimeout(flightTimer);
      inflight = null;
      if (reply.result !== 'Success') {
        const error = reply.result === 'NotFound' ? text.missing : reply.result === 'Full' ? text.full : text.invalid;
        const draft = drafts.get(request.id);
        if (reply.result === 'NotFound' && request.action !== 'save') forget(request.id);
        if (request.action === 'save' && draft) {
          // Avoid assigning a rejection of an old snapshot to text typed
          // while it was in flight.
          if (draft.title.trim() === request.title && draft.body === request.body || reply.result === 'NotFound')
            draft.error = error;
        } else {
          notice = error;
        }
        pump();
        return;
      }

      switch (request.action) {
        case 'list':
          limits = { count: reply.maxNotes, title: reply.maxTitle, body: reply.maxBody };
          title.maxLength = limits.title * 2;
          body.maxLength = limits.body;
          for (const note of reply.catalog) catalog.set(note.id, note.title);
          renderList();
          renderEditor();
          break;
        case 'create':
          selected = reply.id;
          catalog.set(reply.id, reply.title);
          storeDraft(reply.id, reply.title, request.body || '');
          renderList();
          renderEditor();
          title.focus();
          title.select();
          break;
        case 'read':
          storeDraft(reply.id, reply.title, reply.body);
          renderEditor();
          break;
        case 'save': {
          const draft = drafts.get(reply.id);
          draft.savedTitle = request.title;
          draft.savedBody = request.body;
          if (catalog.get(reply.id) !== reply.title) {
            catalog.set(reply.id, reply.title);
            renderList();
          }
          break;
        }
        case 'delete':
          forget(reply.id);
          break;
      }
      pump();
    }

    function edit(event) {
      const draft = currentDraft();
      if (!draft) return;
      draft.title = title.value;
      draft.body = body.value;
      draft.error = event.isComposing ? '' : validation(draft);
      draft.due = event.isComposing ? Infinity : Date.now() + saveDelay;
      notice = '';
      pump();
    }

    add.addEventListener('click', () => {
      if (!canNavigate() || confirming || catalog.size >= limits.count) return;
      notice = '';
      nextAction = { action: 'create', id: 0, title: text.defaultTitle, body: '' };
      pump();
    });
    remove.addEventListener('click', () => {
      confirming = true;
      pump();
      cancel.focus();
    });
    cancel.addEventListener('click', () => {
      confirming = false;
      pump();
      remove.focus();
    });
    deleteNote.addEventListener('click', () => {
      confirming = false;
      notice = '';
      nextAction = { action: 'delete', id: selected };
      pump();
    });
    retry.addEventListener('click', () => { if (inflight?.failed) send(inflight); });
    title.addEventListener('input', edit);
    title.addEventListener('compositionend', edit);
    body.addEventListener('input', edit);
    body.addEventListener('compositionend', edit);
    const plainEnter = event => event.key === 'Enter' && !event.isComposing &&
      !event.ctrlKey && !event.altKey && !event.metaKey;
    title.addEventListener('keydown', event => { if (plainEnter(event)) event.preventDefault(); });
    body.addEventListener('keydown', event => {
      if (!plainEnter(event)) return;
      // The signed WebView emits an incorrect Char event after Return.
      event.preventDefault();
      const start = body.selectionStart, end = body.selectionEnd;
      if (body.value.length - (end - start) >= limits.body) return;
      if (!document.execCommand('insertText', false, '\n'))
        body.setRangeText('\n', start, end, 'end');
      edit(event);
    });

    app = {
      accept,
      imported(id, title) {
        catalog.set(id, title);
        renderList();
        if (canNavigate()) selectNote(id);
      },
      saved: () => !inflight && !nextAction && ![...drafts.values()].some(dirty),
      flush() {
        for (const draft of drafts.values()) if (draft.due !== Infinity) draft.due = 0;
        pump();
      },
    };
    pump();
  }

  window.lagoonNotes = {
    mount,
    imported: (id, title) => app?.imported(id, title),
    reply: data => app?.accept(data),
    flush: () => app?.flush(),
    saved: () => !app || app.saved(),
  };
})();
