// CEF's windowless popup surface is separate from the page texture. Leave the
// actual controls in their forms, but render the choices in the document.
(() => {
  'use strict';
  let active;
  const single = node => node instanceof HTMLSelectElement && !node.multiple && node.size <= 1;
  function close() {
    if (!active) return;
    const { owner, menu, observer, events } = active;
    active = null;
    events.abort();
    observer.disconnect();
    owner.removeAttribute('aria-expanded');
    menu.remove();
  }

  function open(owner, commit) {
    const wasOpen = active?.owner === owner;
    close();
    if (wasOpen || owner.matches(':disabled')) return;
    owner.focus({ preventScroll: true });
    const options = Array.from(owner.options).filter(o => !o.hidden && !o.closest('optgroup[hidden]'));
    if (!options.length) return;
    const menu = document.createElement('div');
    menu.className = 'lagoon-choice-menu';
    menu.setAttribute('role', 'listbox');
    menu.setAttribute('aria-label', owner.getAttribute('aria-label') || owner.labels?.[0]?.innerText || 'Options');
    const events = new AbortController();
    const capture = { signal: events.signal, capture: true };
    const observer = new MutationObserver(close);
    observer.observe(owner, { childList: true, subtree: true, attributes: true,
      attributeFilter: ['disabled', 'hidden', 'value', 'label'] });
    active = { owner, menu, events, observer };
    owner.setAttribute('aria-expanded', 'true');
    const rows = options.map(option => {
      const row = document.createElement('div');
      row.setAttribute('role', 'option');
      row.setAttribute('aria-selected', String(option.selected));
      row.setAttribute('aria-disabled', String(option.matches(':disabled')));
      row.textContent = option.label;
      menu.append(row);
      return row;
    });
    let index = options.findIndex(o => o.selected && !o.matches(':disabled'));
    if (index < 0) index = options.findIndex(o => !o.matches(':disabled'));
    function highlight(next, scroll = true) {
      if (next < 0 || !options[next] || options[next].matches(':disabled')) return;
      rows[index]?.classList.remove('current');
      index = next;
      rows[index].classList.add('current');
      if (scroll) rows[index].scrollIntoView({ block: 'nearest' });
    }
    function choose(i) {
      const option = options[i];
      if (!option || option.matches(':disabled') || owner.matches(':disabled')) return;
      close();
      if (!owner.isConnected || owner.options[option.index] !== option || option.selected) return;
      owner.selectedIndex = option.index;
      commit(owner);
    }
    const box = owner.getBoundingClientRect();
    const above = box.top - 8, below = innerHeight - box.bottom - 8;
    const up = below < Math.min(256, rows.length * 38 + 10) && above > below;
    menu.style.minWidth = Math.min(innerWidth - 16, Math.max(130, box.width)) + 'px';
    menu.style.maxHeight = Math.max(32, Math.min(320, up ? above : below)) + 'px';
    if (menu.showPopover) menu.popover = 'manual';
    (owner.closest('dialog[open]') || document.body).append(menu);
    if (menu.showPopover) menu.showPopover();
    menu.style.left = Math.max(6, Math.min(box.left, innerWidth - menu.offsetWidth - 6)) + 'px';
    menu.style.top = Math.max(4, up ? box.top - menu.offsetHeight - 3 : box.bottom + 3) + 'px';
    highlight(index);
    menu.onmousedown = e => e.preventDefault();
    menu.onpointermove = e => highlight(rows.indexOf(e.target), false);
    menu.onclick = e => { e.stopPropagation(); choose(rows.indexOf(e.target)); };
    let query = '', lastKey = 0;
    document.addEventListener('keydown', e => {
      if (e.key === 'Tab') { close(); return; }
      e.preventDefault();
      e.stopImmediatePropagation();
      if (e.key === 'Escape') return close();
      if (['Enter', ' ', 'F4'].includes(e.key)) return choose(index);
      if (['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(e.key)) {
        const step = ['ArrowUp', 'End'].includes(e.key) ? -1 : 1;
        let next = e.key === 'Home' ? 0 : e.key === 'End' ? rows.length - 1 : index + step;
        while (options[next]?.matches(':disabled')) next += step;
        highlight(next);
      } else if (e.key.length === 1 && !e.ctrlKey && !e.altKey) {
        query = (e.timeStamp - lastKey < 700 ? query : '') + e.key.toLowerCase();
        lastKey = e.timeStamp;
        highlight(options.findIndex(o => !o.matches(':disabled') && o.label.toLowerCase().startsWith(query)));
      }
    }, capture);
    owner.addEventListener('blur', close, capture);
    window.addEventListener('blur', close, { signal: events.signal });
    window.addEventListener('resize', close, capture);
    document.addEventListener('scroll', e => { if (!menu.contains(e.target)) close(); }, capture);
    owner.closest('dialog')?.addEventListener('close', close, capture);
    // Drop a menu if the application has replaced or hidden its form.
    const check = () => {
      if (active?.menu !== menu) return;
      const now = owner.getBoundingClientRect();
      if (!now.width || !now.height || now.x !== box.x || now.y !== box.y) close();
      else requestAnimationFrame(check);
    };
    requestAnimationFrame(check);
  }

  function install(root, commit) {
    root.addEventListener('mousedown', e => {
      if (e.button !== 0 || !single(e.target)) return;
      e.preventDefault();
      open(e.target, commit);
    }, true);
    root.addEventListener('click', e => {
      if (!single(e.target)) return;
      e.preventDefault();
      if (!e.detail && !active) open(e.target, commit);
    }, true);
    root.addEventListener('keydown', e => {
      if (active || !single(e.target) || !['Enter', ' ', 'F4', 'ArrowUp', 'ArrowDown'].includes(e.key)) return;
      e.preventDefault();
      e.stopPropagation();
      open(e.target, commit);
    }, true);
  }
  document.addEventListener('pointerdown', e => {
    if (active && !active.menu.contains(e.target) && e.target !== active.owner &&
        e.target !== active.owner.getRootNode().host) close();
  }, true);
  install(document, owner => {
    owner.dispatchEvent(new Event('input', { bubbles: true }));
    owner.dispatchEvent(new Event('change', { bubbles: true }));
  });
  window.lagoonSelects = Object.freeze({ install });
})();
