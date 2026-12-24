(() => {
  'use strict';
  const operations = {
    '+': (a, b) => a + b, '−': (a, b) => a - b,
    '×': (a, b) => a * b, '÷': (a, b) => a / b,
  };
  const keys = ['AC', '⌫', '%', '÷', '7', '8', '9', '×', '4', '5', '6', '−', '1', '2', '3', '+', '±', '0', '.', '='];
  const shortcuts = { '*': '×', '-': '−', '/': '÷', ',': '.', Enter: '=', Backspace: '⌫', Delete: 'AC' };
  let expression, display, language;
  let left = 0, op = '', input = '0', fresh = true, failed = false;
  const show = value => language === 'ru' ? String(value).replace('.', ',') : String(value);
  function reset() {
    left = 0;
    op = '';
    input = '0';
    fresh = true;
    failed = false;
    expression.textContent = '';
  }
  function result(value) {
    if (!Number.isFinite(value)) {
      reset();
      failed = true;
    } else {
      input = String(Number(value.toPrecision(12)));
    }
  }
  function enter(key) {
    if (failed || key === 'AC') reset();
    if (key === '⌫' && !fresh) {
      input = input.includes('e') ? '0' : input.slice(0, -1);
      if (input === '' || input === '-') input = '0';
    } else if (key === '±') {
      if (Number(input)) input = input.startsWith('-') ? input.slice(1) : '-' + input;
      fresh = false;
    } else if (key === '%') {
      result(Number(input) * ((op === '+' || op === '−') ? left : 1) / 100);
      fresh = false;
    } else if (key === '=' || Object.hasOwn(operations, key)) {
      if (op && (!fresh || key === '=')) {
        expression.textContent = show(left) + ' ' + op + ' ' + show(input) + ' =';
        result(operations[op](left, Number(input)));
      }
      if (!failed) {
        left = Number(input);
        op = key === '=' ? '' : key;
        if (op) expression.textContent = show(left) + ' ' + op;
      }
      fresh = true;
    } else if (/^[0-9.]$/.test(key)) {
      if (fresh || input.includes('e')) {
        input = '0';
        if (!op) expression.textContent = '';
      }
      fresh = false;
      if (key === '.' && !input.includes('.')) input += '.';
      if (key !== '.' && input.replace(/[-.]/g, '').length < 12)
        input = input === '0' ? key : input + key;
    }
    display.textContent = failed ? (language === 'ru' ? 'Ошибка' : 'Error') : show(input);
    display.classList.toggle('long', display.textContent.length > 13);
  }
  window.lagoonCalculator = {
    mount(host, lang) {
      language = lang;
      expression = document.createElement('div');
      expression.className = 'os-expression';
      display = document.createElement('output');
      display.className = 'os-result';
      const pad = document.createElement('div');
      pad.className = 'os-keys';
      host.append(expression, display, pad);
      for (const key of keys) {
        const button = document.createElement('button');
        button.textContent = show(key);
        if (Object.hasOwn(operations, key)) button.className = 'operator';
        if (key === '=') button.className = 'equal';
        button.onclick = () => enter(key);
        pad.append(button);
      }
      enter('AC');
    },
    key(event) {
      if (event.ctrlKey || event.altKey || event.metaKey || event.isComposing) return;
      const key = shortcuts[event.key] || event.key;
      if (!keys.includes(key)) return;
      event.preventDefault();
      enter(key);
    },
  };
})();
