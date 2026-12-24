(() => {
  'use strict';

  const assets = [
    { id: 'contrib', symbol: 'CTB', color: '#26968e' },
    { id: 'ideas', symbol: 'IDEA', color: '#8c66d8' },
    { id: 'goida', symbol: 'GOI', color: '#be7827' },
  ];
  const periods = [1, 6, 24, 168];
  const strings = {
    ru: {
      market: 'Рынок', materials: 'Материалы и индексы', wallet: 'Кошелёк', refresh: 'Обновить', loading: 'Загрузка рынка…',
      rates: 'Курсы', settlement: 'Расчёт сделки', available: 'Доступно', price: 'Цена', volume: 'Объём', period: 'Период',
      week: '7 дней', hour: 'ч', currency: 'спессо', index: 'Индекс', reference: 'Опорная оценка', estimate: 'Расчётный курс',
      units100: 'за 100 ед.', indexHelp: 'Индекс показывает изменение относительно базовой оценки 100.',
      historyEmpty: 'Для графика нужны две точки.', updated: 'Обновлено', chart: 'График цены и объёма',
      chartIndex: 'График индекса и объёма', change: 'Изменение за период', bank: 'Банковский счёт', liquidity: 'Ликвидность выкупа',
      buy: 'Купить', sell: 'Продать', quantity: 'Количество монет', calculate: 'Рассчитать', fee: 'Комиссия включена в сумму.', feeLabel: 'Комиссия',
      buyCost: 'К покупке', sellProceeds: 'К продаже', reviewBuy: 'Подтверждение покупки', reviewSell: 'Подтверждение продажи',
      recipient: 'Адрес получателя', confirm: 'Подтвердить', cancel: 'Отмена', expired: 'Расчёт устарел. Рассчитайте заново.',
      amountError: 'Укажите от 0,1 до 100 000 монет с шагом 0,1.', addressError: 'Проверьте адрес кошелька.',
      accountNeeded: 'Для покупки нужен банковский счёт.', liquidityError: 'Недостаточно средств для выкупа.',
      unlockNeeded: 'Войдите в кошелёк, чтобы подтвердить операцию.', stale: 'Обновите данные перед следующей операцией.',
      closed: 'Биржа временно закрыта.', offline: 'Нет связи с биржей.', failure: 'Не удалось выполнить операцию.',
      deposit: 'Внести монеты из рук', depositReview: 'Внести всю пачку монет из рук?', depositHelp: 'Зачисляется вся пачка из руки.',
      assets: 'Активы', history: 'История операций', security: 'Безопасность', estimatePortfolio: 'Оценка портфеля',
      address: 'Адрес кошелька', copy: 'Копировать', copied: 'Адрес скопирован.', selectAddress: 'Адрес выделен.',
      hide: 'Скрыть суммы', show: 'Показать суммы', locked: 'Кошелёк закрыт', login: 'Войти', logout: 'Выйти',
      wallets: 'Кошельки', chooseWallet: 'Другой адрес', createWallet: 'Создать кошелёк', changePassword: 'Сменить пароль',
      native: 'Пароль вводится в защищённом окне Lagoon OS.', transfer: 'Перевод', previewTransfer: 'Проверить получателя',
      transferReview: 'Подтверждение перевода', defaultAsset: 'Валюта', emptyHistory: 'За выбранный период операций нет.',
      cash: 'Наличные', payment: 'Получение', funding: 'Списание', account: 'Счёт', public: 'Открытый рынок', lockedActions: 'Кошелёк и сделки доступны с компьютера Lagoon OS.',
      transferred: 'Перевод выполнен.', deposited: 'Монеты зачислены.', cash_paid: 'Наличные выданы.',
      password_changed: 'Пароль изменён.', done: 'Операция выполнена.',
      insufficient_spessos: 'На счёте недостаточно спессо.', insufficient_crypto: 'В кошельке недостаточно монет.',
      price_changed: 'Цена изменилась. Рассчитайте заново.', wallet_locked: 'Сеанс кошелька закрыт.',
      insufficient_liquidity: 'Недостаточно ликвидности.', bad_credentials: 'Адрес или пароль неверны.',
      secure_required: 'Для операции нужен защищённый ввод.', password_length: 'Пароль должен содержать от 6 до 128 символов.', wallet_missing: 'Кошелёк не найден.', self_transfer: 'Укажите другой кошелёк.', hold_coins: 'Возьмите пачку криптомонет в руку.',
      deposit_pending: 'Монеты приняты. Ожидается подтверждение.', cash_pending: 'Продажа обрабатывается. Ожидается выдача.',
      login_wait: 'Повторите вход через две секунды.', cancelled: 'Операция отменена.', busy: 'Дождитесь окончания операции.',
      character_changed: 'Сменился пользователь. Откройте биржу заново.', wallet_limit: 'Достигнут лимит кошельков.',
      timeout: 'Ответ не пришёл. Проверьте состояние операции перед новой попыткой.',
    },
    en: {
      market: 'Market', materials: 'Materials and indices', wallet: 'Wallet', refresh: 'Refresh', loading: 'Loading market…',
      rates: 'Rates', settlement: 'Trade', available: 'Available', price: 'Price', volume: 'Volume', period: 'Range',
      week: '7 days', hour: 'h', currency: 'Spesos', index: 'Index', reference: 'Reference value', estimate: 'Estimated rate',
      units100: 'per 100 units', indexHelp: 'The index tracks changes against a base value of 100.',
      historyEmpty: 'The chart needs two points.', updated: 'Updated', chart: 'Price and volume chart',
      chartIndex: 'Index and volume chart', change: 'Change over period', bank: 'Bank account', liquidity: 'Buyback liquidity',
      buy: 'Buy', sell: 'Sell', quantity: 'Coins', calculate: 'Calculate', fee: 'The total includes the fee.', feeLabel: 'Fee',
      buyCost: 'Buy total', sellProceeds: 'Sell proceeds', reviewBuy: 'Confirm purchase', reviewSell: 'Confirm sale',
      recipient: 'Recipient address', confirm: 'Confirm', cancel: 'Cancel', expired: 'The quote expired. Calculate it again.',
      amountError: 'Enter 0.1 to 100,000 coins in increments of 0.1.', addressError: 'Check the wallet address.',
      accountNeeded: 'Purchases require a bank account.', liquidityError: 'There is insufficient buyback liquidity.',
      unlockNeeded: 'Unlock your wallet to confirm this operation.', stale: 'Refresh before starting another operation.',
      closed: 'The exchange is temporarily closed.', offline: 'The exchange is offline.', failure: 'The operation failed.',
      deposit: 'Deposit held coins', depositReview: 'Deposit the entire held stack?', depositHelp: 'Deposits use the whole stack in your hand.',
      assets: 'Assets', history: 'Transaction history', security: 'Security', estimatePortfolio: 'Portfolio estimate',
      address: 'Wallet address', copy: 'Copy', copied: 'Wallet address copied.', selectAddress: 'Wallet address selected.',
      hide: 'Hide amounts', show: 'Show amounts', locked: 'Wallet locked', login: 'Unlock', logout: 'Sign out',
      wallets: 'Wallets', chooseWallet: 'Other address', createWallet: 'Create wallet', changePassword: 'Change password',
      native: 'Enter the password in the secure Lagoon OS window.', transfer: 'Transfer', previewTransfer: 'Check recipient',
      transferReview: 'Confirm transfer', defaultAsset: 'Currency', emptyHistory: 'No operations in this period.',
      cash: 'Cash', payment: 'Payment destination', funding: 'Payment source', account: 'Account', public: 'Public market', lockedActions: 'Wallet access and trades require a Lagoon OS computer.',
      transferred: 'Transfer completed.', deposited: 'Coins deposited.', cash_paid: 'Cash paid.',
      password_changed: 'Password changed.', done: 'Operation completed.',
      insufficient_spessos: 'The account has insufficient Spesos.', insufficient_crypto: 'The wallet has insufficient coins.',
      price_changed: 'The price changed. Calculate it again.', wallet_locked: 'The wallet session expired.',
      insufficient_liquidity: 'Insufficient liquidity.', bad_credentials: 'The address or password is incorrect.',
      secure_required: 'This operation requires secure input.', password_length: 'Passwords must contain 6 to 128 characters.', wallet_missing: 'Wallet not found.', self_transfer: 'Choose a different wallet.', hold_coins: 'Hold a stack of crypto coins.',
      deposit_pending: 'Coins accepted. Awaiting confirmation.', cash_pending: 'The sale is processing. Awaiting payout.',
      login_wait: 'Wait two seconds before trying again.', cancelled: 'The operation was cancelled.', busy: 'Wait for the current operation to finish.',
      character_changed: 'The user has changed. Reopen the exchange.', wallet_limit: 'The wallet limit has been reached.',
      timeout: 'No reply arrived. Check the operation status before trying again.',
    },
  };
  const labels = {
    Steel: ['Сталь', 'Steel'], Glass: ['Стекло', 'Glass'], Plasteel: ['Пластитан', 'Plasteel'],
    Plastic: ['Пластик', 'Plastic'], Cloth: ['Ткань', 'Cloth'], Durathread: ['Дюроткань', 'Durathread'],
    Copper: ['Медь', 'Copper'], Gold: ['Золото', 'Gold'], Silver: ['Серебро', 'Silver'], Uranium: ['Уран', 'Uranium'],
    Plasma: ['Плазма', 'Plasma'], Titanium: ['Титан', 'Titanium'], Diamond: ['Алмаз', 'Diamond'],
    ConstructionIndex: ['Строительный индекс', 'Construction index'], IndustryIndex: ['Промышленный индекс', 'Industry index'],
    TextileIndex: ['Текстильный индекс', 'Textile index'], AntimatterIndex: ['Индекс топлива ДАМ', 'Antimatter fuel index'],
  };

  function units(value) {
    const parts = /^\s*(\d{0,6})(?:[.,](\d))?\s*$/.exec(value);
    if (!parts || !parts[1] && !parts[2]) return 0;
    const count = Number(parts[1]) * 10 + Number(parts[2] || 0);
    return count >= 1 && count <= 1000000 ? count : 0;
  }

  function create(route, lang, api) {
    const w = strings[lang] || strings.en;
    const graph = lang === 'ru'
      ? { palette: 'Цвета графика', schemes: ['Стандартные', 'Океан', 'Янтарь', 'Контрастные'], save: 'Сохранить график', saved: 'Настройки графика сохранены.', value: 'Стоимость монет в кошельке', history: 'История стоимости за 7 дней', hidden: 'Суммы скрыты.' }
      : { palette: 'Chart colors', schemes: ['Default', 'Ocean', 'Amber', 'High contrast'], save: 'Save chart settings', saved: 'Chart settings saved.', value: 'Wallet market value', history: 'Seven-day market value history', hidden: 'Balances are hidden.' };
    const extra = lang === 'ru'
      ? { watch: 'Наблюдение', add: 'Наблюдать', remove: 'Убрать', compare: 'Сравнить графики', indicator: 'Скользящее среднее', alerts: 'Оповещения', threshold: 'Цена срабатывания', above: 'Не ниже', below: 'Не выше', active: 'Ожидает', pnl: 'P&L', pnlScope: 'Результат сделок за последние 90 дней с оценкой чистого объёма по текущей цене.', partial: 'Индекс ещё строится или операций больше 500. Расчёт использует доступные записи.', operations: 'Сделок', volume: 'Монет', fees: 'Комиссии' }
      : { watch: 'Watchlist', add: 'Watch', remove: 'Remove', compare: 'Compare charts', indicator: 'Moving average', alerts: 'Price alerts', threshold: 'Trigger price', above: 'At or above', below: 'At or below', active: 'Pending', pnl: 'P&L', pnlScope: 'Trading result over the last 90 days with net traded units valued at the current price.', partial: 'Indexing is incomplete or there are over 500 operations. The calculation uses available records.', operations: 'Trades', volume: 'Coins', fees: 'Fees' };
    const { root, node, request, time } = api;
    const display = new Intl.NumberFormat(lang, { maximumFractionDigits: 2 });
    const coin = new Intl.NumberFormat(lang, { maximumFractionDigits: 1 });
    const prices = new Intl.NumberFormat(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    let main, nav, summary, live, themeObserver, sync;
    const chartObservers = [];
    const chartPainters = [];
    const paint = () => chartPainters.forEach(draw => draw());
    let comparison = false;
    let indicator = false;
    let bands = false;
    let portfolioData = null;
    let reportData = null;
    const reportLabels = lang === 'ru'
      ? { title: 'Отчёт по сделкам', range: 'Период отчёта', run: 'Сформировать отчёт', days: 'дней', buy: 'Покупки', sell: 'Продажи', from: 'Период', pnl: 'Результат по текущим ценам' }
      : { title: 'Trading report', range: 'Reporting period', run: 'Generate report', days: 'days', buy: 'Buys', sell: 'Sells', from: 'Period', pnl: 'Result at current prices' };
    let chartColors = '';
    let chartSettingsRestored = false;
    let tab = 'market';
    let walletTab = 'assets';
    let assetId = 'contrib';
    let seriesId = '';
    let hours = 24;
    let walletAsset = 'contrib';
    let quantity = '1';
    let transferAmount = '1';
    let recipient = '';
    let address = '';
    let hidden = false;
    let state, quote, offer, dialog;
    let timer, offerTimer;
    let disposed = false;
    let actionPending = false;
    let refreshing = false;
    let currentTick = 0;
    let visibleBefore = false;

    const value = number => Number.isFinite(number) ? display.format(number) : '—';
    const money = number => Number.isFinite(number) ? prices.format(number) + ' ' + w.currency : '—';
    const amount = number => Number.isFinite(number) ? coin.format(number / 10) : '—';
    const asset = id => assets.find(row => row.id === id) || assets[0];
    const currentAsset = () => state?.assets?.find(row => row.id === assetId);
    const privateOpen = () => !api.admin && !!state?.wallet;
    const marketOpen = () => state?.enabled !== false;
    const subtle = number => hidden ? '••••' : number;
    const materialName = key => labels[key]?.[lang === 'en' ? 1 : 0] || key;

    function control(parent, label, name, click, options = {}) {
      const button = node(parent, 'button', 'dx-button' + (options.main ? ' dx-primary' : ''), label);
      button.type = options.submit ? 'submit' : 'button';
      button.dataset.dxAction = name;
      if (click) button.addEventListener('click', click);
      return button;
    }

    function field(parent, label, current, onInput, type = 'text') {
      const wrap = node(parent, 'label', 'dx-field', label);
      const input = node(wrap, 'input');
      input.type = type;
      input.value = current;
      if (onInput) input.addEventListener('input', () => onInput(input));
      return input;
    }

    function show(text, error = false) {
      if (!live?.isConnected) return;
      live.textContent = text || '';
      live.hidden = !text;
      live.dataset.error = String(error);
    }

    function failure(error) {
      return (typeof error === 'string' ? error : error?.error) || 'unavailable';
    }

    function errorText(error) {
      const key = failure(error);
      if (key === 'quote_expired') return w.expired;
      if (key === 'disabled') return w.closed;
      if (key === 'no_bank') return w.accountNeeded;
      if (key === 'rate_limited') return w.busy;
      if (key === 'unavailable') return w.timeout;
      return w[key] || w.failure;
    }

    function visible() {
      return !disposed && document.visibilityState !== 'hidden' && root.getClientRects().length > 0;
    }

    function setBusy() {
      for (const control of root.querySelectorAll('[data-dx-network]'))
        control.disabled = actionPending || control.dataset.dxUnavailable === 'true';
    }

    function gate(element, allowed) {
      if (!element) return;
      element.dataset.dxNetwork = '';
      element.dataset.dxUnavailable = String(!allowed);
      element.disabled = actionPending || !allowed;
    }

    function invoke(action, fields, success, reading = false, report = show) {
      if (disposed || !visible() || api.busy?.() || actionPending) {
        if (!reading) report(w.busy, true);
        return false;
      }
      if (!reading) actionPending = true;
      setBusy();
      request(action, fields, response => {
        if (disposed) return;
        actionPending = false;
        setBusy();
        success(response);
        setBusy();
      }, error => {
        if (disposed) return;
        actionPending = false;
        setBusy();
        const code = failure(error);
        if (code === 'wallet_locked' || code === 'character_changed' || code === 'offline') concealPrivate();
        report(errorText(error), true);
        if (!reading && ['timeout', 'unavailable', 'price_changed', 'quote_expired'].includes(code)) {
          quote = null;
          sync?.();
        }
      }, reading);
      return true;
    }

    function closeOffer() {
      offer = null;
      clearTimeout(offerTimer);
      if (dialog?.open) dialog.close();
    }

    function concealPrivate() {
      closeOffer();
      if (state) state = { ...state, wallet: null };
      walletList = [];
      historyRows = [];
      historyMore = false;
      portfolioData = null;
      reportData = null;
      if (tab === 'wallet') drawTab();
      else sync?.();
    }

    function accept(response) {
      const wasOpen = privateOpen();
      const hadTools = !!state?.tools?.watch;
      state = { ...response, wallet: api.admin ? null : response.wallet };
      if (Number.isFinite(response.at)) currentTick = response.at - Date.now();
      if (wasOpen && !privateOpen()) {
        closeOffer();
        historyRows = [];
        portfolioData = null;
        reportData = null;
        historyMore = false;
        walletList = [];
        if (tab === 'wallet') drawTab();
      }
      if (!marketOpen()) closeOffer();
      if (state.wallet?.wallets?.length) walletList = state.wallet.wallets;
      if (state.wallet?.address && !address) address = state.wallet.address;
      if (!chartSettingsRestored && state.tools) {
        chartSettingsRestored = true;
        const settings = state.tools.chart_settings;
        if (settings) {
          if (assets.some(item => item.id === settings.asset)) assetId = settings.asset;
          if (state.materials?.some(item => item.id === settings.material)) seriesId = settings.material;
          if (periods.includes(settings.period)) hours = settings.period;
          chartColors = ['', 'ocean', 'ember', 'mono'].includes(settings.colors) ? settings.colors : '';
          indicator = !!(settings.indicators & 1);
          bands = !!(settings.indicators & 2);
          comparison = !!(settings.indicators & 4);
          quote = null;
          drawTab();
        }
      }
      sync?.();
      if (hadTools !== !!state.tools?.watch && tab === 'wallet') drawTab();
      if (tab === 'materials' && !seriesId && state.materials?.length) drawTab();
      timeStatus();
    }

    function market(manual = false) {
      if (!visible() || refreshing || api.busy?.() || actionPending) {
        if (manual) show(w.busy, true);
        return;
      }
      const generation = walletGeneration;
      const fields = { asset: assetId, units: units(quantity) || 10, period: hours, material: tab === 'materials' ? seriesId : '' };
      refreshing = true;
      request('market', fields, response => {
        if (disposed) return;
        refreshing = false;
        if (generation !== walletGeneration || assetId !== fields.asset || hours !== fields.period ||
            (tab === 'materials' ? seriesId : '') !== fields.material) {
          market();
          return;
        }
        quote = response.quote?.units === units(quantity) && response.enabled !== false ? response.quote : null;
        accept(response);
        if (historyRefresh && tab === 'wallet' && walletTab === 'history' && privateOpen()) {
          historyRefresh = false;
          readHistory(true);
        }
        if (manual) show('');
      }, error => {
        if (disposed) return;
        refreshing = false;
        const code = failure(error);
        if (code === 'offline' || code === 'character_changed' || code === 'wallet_locked') concealPrivate();
        if (manual || !state) show(errorText(error), true);
      }, true);
    }

    function updated(action, response) {
      const status = response.status;
      show(w[status] || (action === 'login' || action === 'wallet' ? '' : w.done));
      if (['login', 'first', 'create', 'logout', 'change'].includes(action)) {
        walletGeneration++;
        address = '';
        recipient = '';
        transferAmount = '1';
        concealPrivate();
      }
      quote = null;
      sync?.();
      market();
    }

    function rects(parent, pairs) {
      const table = node(parent, 'dl', 'dx-facts');
      const fields = new Map();
      for (const [key, title] of pairs) {
        const row = node(table, 'div', 'dx-fact');
        node(row, 'dt', '', title);
        fields.set(key, node(row, 'dd', '', '—'));
      }
      return (key, text) => {
        const field = fields.get(key);
        if (field) field.textContent = text;
      };
    }

    function title(parent, text) {
      return node(parent, 'h2', 'dx-title', text);
    }

    function timeStatus() {
      summary.replaceChildren();
      if (!state) node(summary, 'span', 'dx-meta', w.loading);
      else if (!marketOpen()) node(summary, 'span', 'dx-meta', w.closed);
      else {
        node(summary, 'span', 'dx-indicator');
        node(summary, 'span', 'dx-meta', w.updated + ' ');
        if (Number.isFinite(state.at)) time(summary, state.at / 1000);
      }
    }

    function frame(parent) {

      const shell = node(parent, 'div', 'dx-shell');
      const mast = node(shell, 'header', 'dx-mast');
      const heading = node(mast, 'div', 'dx-brand');
      node(heading, 'span', 'dx-mark', '↗');
      node(heading, 'h1', '', 'DeepTrade');
      summary = node(mast, 'div', 'dx-market-status');
      nav = node(shell, 'nav', 'dx-nav');
      nav.setAttribute('aria-label', 'DeepTrade');
      const tools = node(nav, 'div', 'dx-tabs');
      for (const name of api.admin ? ['market', 'materials'] : ['market', 'materials', 'wallet']) {
        const item = control(tools, w[name], 'tab-' + name, () => {
          if (tab === name) return;
          tab = name;
          for (const button of tools.children) button.setAttribute('aria-current',
            button.dataset.dxAction === 'tab-' + tab ? 'page' : 'false');
          drawTab();
        });
        item.setAttribute('aria-current', name === tab ? 'page' : 'false');
      }
      control(nav, w.refresh, 'refresh', () => market(true));
      live = node(shell, 'p', 'dx-feedback');
      live.setAttribute('role', 'status');
      live.hidden = true;
      main = node(shell, 'main', 'dx-main');
      timeStatus();
      drawTab();
    }

    function periodTools(parent) {
      const bar = node(parent, 'div', 'dx-periods');
      bar.setAttribute('aria-label', w.period);
      for (const period of periods) {
        const element = control(bar, period === 168 ? w.week : period + ' ' + w.hour, 'period-' + period, () => {
          hours = period;
          for (const button of bar.children) button.setAttribute('aria-pressed', String(button === element));
          market();
        });
        element.setAttribute('aria-pressed', String(period === hours));
      }
    }

    function pointRows(raw, base) {
      return (Array.isArray(raw) ? raw : []).filter(point => Array.isArray(point) && Number.isFinite(point[0]) &&
        Number.isFinite(point[1])).map(point => [point[0], base > 0 ? point[1] / base * 100 : point[1], point[2] || 0])
        .sort((a, b) => a[0] - b[0]);
    }

    function chart(parent, index, fixed = '', portfolio = false) {
      const panel = node(parent, 'div', 'dx-chart');
      const plot = node(panel, 'canvas', 'dx-canvas');
      plot.setAttribute('role', 'img');
      plot.setAttribute('aria-label', portfolio ? graph.history : index ? w.chartIndex : w.chart);
      const hover = node(panel, 'div', 'dx-hover');
      hover.hidden = true;
      const caption = node(parent, 'div', 'dx-chart-caption');
      const source = () => portfolio ? { history: hidden || !privateOpen() ? [] : portfolioData?.values?.map(item => [item.at, item.value, 0]) } :
        index ? state?.materials?.find(row => row.id === seriesId) : fixed ?
        state?.assets?.find(row => row.id === fixed) : currentAsset();
      let activePoint = null;
      const date = new Intl.DateTimeFormat(lang, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' });

      function draw() {
        if (!plot?.isConnected) return;
        const points = pointRows(source()?.history, index ? source()?.base : 0);
        const box = plot.getBoundingClientRect();
        if (!box.width || !box.height) return;
        const scale = Math.min(window.devicePixelRatio || 1, 2);
        if (plot.width !== Math.round(box.width * scale)) plot.width = Math.round(box.width * scale);
        if (plot.height !== Math.round(box.height * scale)) plot.height = Math.round(box.height * scale);
        const context = plot.getContext('2d');
        if (!context) return;
        context.setTransform(scale, 0, 0, scale, 0, 0);
        context.clearRect(0, 0, box.width, box.height);
        const style = getComputedStyle(root);
        const ink = style.getPropertyValue('--dx-dim').trim();
        const rule = style.getPropertyValue('--dx-line').trim();
        const key = fixed || assetId;
        const palettes = {
          ocean: ['#39b7d5', '#4392f5', '#837ee9'], ember: ['#e38d39', '#d0654a', '#b48b36'],
          mono: ['#777777', '#939393', '#acacac'],
        };
        const line = palettes[chartColors]?.[portfolio ? 1 : index ? 0 : assets.findIndex(item => item.id === key)] ||
          (index || portfolio ? style.getPropertyValue('--dx-green').trim() : asset(key).color);
        const left = box.width < 220 ? 34 : 50, top = 12, right = box.width - 12, bottom = box.height - 44;
        context.font = '11px system-ui';
        context.fillStyle = ink;
        if (points.length < 2) {
          const empty = portfolio && hidden ? graph.hidden : w.historyEmpty;
          caption.textContent = empty;
          context.fillText(empty, 12, 35, box.width - 24);
          return;
        }
        const start = points[0][0], end = points.at(-1)[0];
        const envelopes = !portfolio && bands && state?.tools?.indicators ? points.slice(9).map((point, i) => {
          const sample = points.slice(i, i + 10);
          const mean = sample.reduce((sum, item) => sum + item[1], 0) / sample.length;
          const variance = sample.reduce((sum, item) => sum + (item[1] - mean) ** 2, 0) / sample.length;
          const span = 2 * Math.sqrt(variance);
          return [point[0], Math.max(0, mean - span), mean + span];
        }) : [];
        const high = Math.max(...points.map(point => point[1]), ...envelopes.map(point => point[2]));
        const low = Math.min(...points.map(point => point[1]), ...envelopes.map(point => point[1]));
        const padding = Math.max((high - low) * .1, Math.max(high * .007, .01));
        const max = high + padding, min = Math.max(0, low - padding);
        const span = max - min || 1;
        const volume = Math.max(...points.map(point => point[2]), 1);
        const x = point => left + (point[0] - start) / Math.max(1, end - start) * (right - left);
        const y = point => bottom - (point[1] - min) / span * (bottom - top);
        for (let i = 0; i <= 4; i++) {
          const lineY = top + (bottom - top) * i / 4;
          context.strokeStyle = rule;
          context.beginPath();
          context.moveTo(left, lineY);
          context.lineTo(right, lineY);
          context.stroke();
          context.fillStyle = ink;
          context.textAlign = 'right';
          context.fillText(value(max - i * span / 4), left - 6, lineY + 4, left - 5);
        }
        const gradient = context.createLinearGradient(0, top, 0, bottom);
        gradient.addColorStop(0, line + '46');
        gradient.addColorStop(1, line + '00');
        context.beginPath();
        context.moveTo(x(points[0]), bottom);
        for (const point of points) context.lineTo(x(point), y(point));
        context.lineTo(x(points.at(-1)), bottom);
        context.fillStyle = gradient;
        context.fill();
        context.beginPath();
        points.forEach((point, index) => {
          if (index) context.lineTo(x(point), y(point));
          else context.moveTo(x(point), y(point));
        });
        context.lineWidth = 2;
        context.strokeStyle = line;
        context.stroke();
        if (envelopes.length > 1) {
          context.beginPath();
          envelopes.forEach((point, i) => i ? context.lineTo(x(point), y(point[2])) : context.moveTo(x(point), y(point[2])));
          for (let i = envelopes.length - 1; i >= 0; i--) context.lineTo(x(envelopes[i]), y(envelopes[i][1]));
          context.closePath();
          context.fillStyle = line + '2a';
          context.fill();
        }
        if (!portfolio && indicator && state?.tools?.indicators && points.length >= 5) {
          context.beginPath();
          for (let i = 4; i < points.length; i++) {
            const average = points.slice(i - 4, i + 1).reduce((sum, point) => sum + point[1], 0) / 5;
            if (i === 4) context.moveTo(x(points[i]), y(average));
            else context.lineTo(x(points[i]), y(average));
          }
          context.lineWidth = 1.5;
          context.strokeStyle = ink;
          context.setLineDash([5, 3]);
          context.stroke();
          context.setLineDash([]);
        }
        const barWidth = Math.max(1, Math.min(7, (right - left) / points.length * .62));
        context.fillStyle = line + '7a';
        for (const point of points) {
          const height = Math.max(0, point[2] / volume * 24);
          context.fillRect(x(point) - barWidth / 2, box.height - 8 - height, barWidth, height);
        }
        caption.replaceChildren();
  
        node(caption, 'span', '', date.format(start));
        if (!portfolio) node(caption, 'span', '', w.volume);
        node(caption, 'span', '', date.format(end));
        if (activePoint !== null) {
          const part = Math.max(0, Math.min(1, (activePoint - left) / Math.max(1, right - left)));
          const target = start + (end - start) * part;
          const point = points.reduce((nearest, item) => Math.abs(item[0] - target) < Math.abs(nearest[0] - target) ? item : nearest);
          context.strokeStyle = ink;
          context.beginPath();
          context.moveTo(x(point), top);
          context.lineTo(x(point), bottom);
          context.stroke();
          hover.textContent = date.format(point[0]) + ' · ' + (index ? value(point[1]) : money(point[1])) +
            (portfolio ? '' : ' · ' + w.volume + ' ' + (index ? value(point[2]) : amount(point[2])));
        }
      }

      plot.addEventListener('pointermove', event => {
        activePoint = event.offsetX;
        hover.hidden = pointRows(source()?.history, 0).length < 2;
        draw();
      });
      plot.addEventListener('pointerleave', () => { activePoint = null; hover.hidden = true; draw(); });
      const observer = new ResizeObserver(draw);
      observer.observe(plot);
      chartObservers.push(observer);
      chartPainters.push(draw);
    }

    function drawWatchControls(parent, getInstrument, isMaterial = false) {
      const controls = node(parent, 'div', 'dx-watch');
      const actions = node(controls, 'div', 'dx-actions');
      const watch = control(actions, extra.add, 'watch', () => {
        const instrument = getInstrument();
        if (!instrument) return;
        invoke('watch', { [isMaterial ? 'material' : 'asset']: instrument,
          enabled: !state?.tools?.watchlist?.includes(instrument) }, response => { state.tools = response.tools; sync(); });
      });
      const average = control(actions, extra.indicator, 'moving-average', () => {
        indicator = !indicator;
        average.setAttribute('aria-pressed', String(indicator));
        paint();
      });
      average.setAttribute('aria-pressed', String(indicator));
      const ranges = control(actions, lang === 'ru' ? 'Полосы Боллинджера' : 'Bollinger bands', 'bollinger-bands', () => {
        bands = !bands;
        ranges.setAttribute('aria-pressed', String(bands));
        paint();
      });
      ranges.setAttribute('aria-pressed', String(bands));
      const alerts = control(actions, extra.alerts, 'alerts', () => alertDialog(getInstrument(), isMaterial));
      const list = node(controls, 'div', 'dx-actions');
      const chartToggle = !isMaterial ? control(actions, extra.compare, 'compare', () => {
        comparison = !comparison;
        drawTab();
      }) : null;
      chartToggle?.setAttribute('aria-pressed', String(comparison));
      const palette = node(node(controls, 'label', 'dx-field', graph.palette), 'select');
      ['', 'ocean', 'ember', 'mono'].forEach((key, index) => { node(palette, 'option', '', graph.schemes[index]).value = key; });
      palette.value = chartColors;
      palette.addEventListener('change', () => { chartColors = palette.value; paint(); });
      const currentChart = () => {
        const flags = (indicator ? 1 : 0) | (bands ? 2 : 0) | (comparison && state?.tools?.compare ? 4 : 0);
        return { asset: assetId, material: seriesId, period: hours, kind: chartColors, units: flags };
      };
      control(actions, graph.save, 'save-chart-settings', () => {
        invoke('chart_prefs', currentChart(), response => {
          state.tools = response.tools;
          show(graph.saved);
        });
      });
      const presets = node(controls, 'div', 'dx-chart-presets');
      const chartLabels = lang === 'ru'
        ? { slot: 'Схема графиков', name: 'Название схемы', save: 'Записать схему', open: 'Загрузить', remove: 'Удалить' }
        : { slot: 'Chart preset', name: 'Preset name', save: 'Save preset', open: 'Load', remove: 'Delete' };
      let presetState;
      function presetList(tools) {
        const next = JSON.stringify([tools?.chart_slots, tools?.chart_presets]);
        if (next === presetState) return;
        presetState = next;
        presets.replaceChildren();
        if (!tools?.chart_slots) return;
        const form = node(presets, 'div', 'dx-actions');
        const slot = node(node(form, 'label', 'dx-field', chartLabels.slot), 'select');
        for (let i = 1; i <= tools.chart_slots; i++) node(slot, 'option', '', String(i)).value = i;
        const name = field(form, chartLabels.name, '');
        name.maxLength = 32;
        control(form, chartLabels.save, 'chart-preset-save', () => {
          if (!name.value.trim()) return;
          invoke('chart_save', { ...currentChart(), slot: Number(slot.value), title: name.value.trim() }, response => {
            state.tools = response.tools;
            presetList(state.tools);
          });
        });
        for (const preset of tools.chart_presets || []) {
          const row = node(presets, 'div', 'dx-actions');
          node(row, 'strong', '', preset.title);
          control(row, chartLabels.open, 'chart-preset-load', () => {
            if (assets.some(item => item.id === preset.asset)) assetId = preset.asset;
            if (state.materials?.some(item => item.id === preset.material)) seriesId = preset.material;
            if (periods.includes(preset.period)) hours = preset.period;
            chartColors = ['', 'ocean', 'ember', 'mono'].includes(preset.colors) ? preset.colors : '';
            indicator = !!(preset.indicators & 1);
            bands = !!(preset.indicators & 2);
            comparison = !!(preset.indicators & 4) && !!state.tools?.compare;
            drawTab();
            market(true);
          });
          control(row, chartLabels.remove, 'chart-preset-delete', () => invoke('chart_delete', { slot: preset.slot }, response => {
            state.tools = response.tools;
            presetList(state.tools);
          }));
        }
      }
      presetList(state?.tools);
      return () => {
        const tools = state?.tools;
        presetList(tools);
        controls.hidden = !tools?.watch;
        const instrument = getInstrument();
        watch.textContent = tools?.watchlist?.includes(instrument) ? extra.remove : extra.add;
        watch.disabled = !instrument;
        average.hidden = !tools?.indicators;
        ranges.hidden = !tools?.indicators;
        alerts.hidden = !tools?.alerts;
        const reached = tools?.price_alerts?.filter(entry => entry.reached)?.length || 0;
        alerts.textContent = extra.alerts + (reached ? ` (${reached})` : '');
        if (chartToggle) chartToggle.hidden = !tools?.compare;
        list.replaceChildren();
        for (const id of tools?.watchlist || []) {
          const coin = assets.find(item => item.id === id);
          const row = (coin ? state.assets : state.materials)?.find(item => item.id === id);
          const name = coin?.symbol || materialName(id);
          control(list, name + (row ? ' · ' + value(row.price) : ''), 'watch-' + id, () => {
            if (coin) { tab = 'market'; assetId = id; }
            else { tab = 'materials'; seriesId = id; }
            drawTab();
          });
        }
      };
    }

    function alertDialog(instrument, material) {
      if (!instrument || !state?.tools?.alerts) return;
      const popup = node(root, 'dialog', 'dx-dialog');
      popup.addEventListener('close', () => popup.remove(), { once: true });
      title(popup, extra.alerts);
      control(popup, w.cancel, 'close-alerts', () => popup.close());
      const form = node(popup, 'form', 'dx-form');
      const price = field(form, extra.threshold, '', null, 'number');
      price.min = '.001'; price.step = '.001'; price.max = '1000000000'; price.required = true;
      const mode = node(node(form, 'label', 'dx-field', extra.threshold), 'select');
      node(mode, 'option', '', extra.above).value = 'above';
      node(mode, 'option', '', extra.below).value = 'below';
      const name = material ? materialName(instrument) : asset(instrument).symbol;
      control(form, w.confirm + ' · ' + name, 'save-alert', null, { submit: true });
      form.addEventListener('submit', event => {
        event.preventDefault();
        const from = Math.round(Number(price.value) * 1000);
        if (!Number.isSafeInteger(from) || from <= 0) return;
        invoke('alert_save', { [material ? 'material' : 'asset']: instrument, kind: mode.value, from }, response => {
          state.tools = response.tools;
          popup.close();
          sync?.();
          alertDialog(instrument, material);
        });
      });
      for (const item of state.tools.price_alerts || []) {
        const row = node(popup, 'div', 'dx-actions');
        const mark = item.below ? '≤' : '≥';
        node(row, 'span', '', `${assets.find(coin => coin.id === item.instrument)?.symbol || materialName(item.instrument)} ${mark} ${value(item.target)} · `);
        if (item.reached) time(row, Math.floor(item.reached / 1000));
        else node(row, 'span', 'dx-meta', extra.active);
        control(row, extra.remove, 'delete-alert', () => invoke('alert_delete', { id: item.id }, response => {
          state.tools = response.tools;
          popup.close();
          sync?.();
          alertDialog(instrument, material);
        }));
      }
      popup.showModal();
    }

    function spotlight(parent, index) {
      const area = node(parent, 'section', 'dx-chart-card');
      const header = node(area, 'div', 'dx-chart-head');
      const heading = node(header, 'div');
      const label = title(heading, index ? w.materials : asset(assetId).symbol);
      const valueText = node(heading, 'p', 'dx-big-number', '—');
      const change = node(heading, 'p', 'dx-change');
      periodTools(header);
      chart(area, index);
      return (name, number, changeText, changePositive = null) => {
        label.textContent = name;
        valueText.textContent = number;
        change.textContent = changeText || '';
        change.hidden = !changeText;
        change.dataset.sign = changePositive === null ? '' : changePositive ? 'positive' : 'negative';
        paint?.();
      };
    }

    function walletPrincipal() {
      return state?.wallet;
    }

    function availableCash() {
      return state?.wallet?.hasBank ? money(state.wallet.bank) : w.cash;
    }

    function openOffer(response, reason) {
      if (disposed || !privateOpen() || !response.confirmation?.token) return;
      closeOffer();
      const confirmation = response.confirmation;
      if (Number.isFinite(response.at)) currentTick = response.at - Date.now();
      offer = confirmation;
      const label = ({ buy: w.reviewBuy, sell: w.reviewSell, transfer: w.transferReview, deposit: w.depositReview })[reason];
      const modal = node(root, 'dialog', 'dx-dialog');
      dialog = modal;
      title(modal, label);
      modal.setAttribute('aria-label', label);
      const facts = rects(modal, [['asset', w.defaultAsset], ['units', w.quantity],
        ...(reason === 'buy' || reason === 'sell' ? [['amount', reason === 'buy' ? w.buyCost : w.sellProceeds], ['fee', w.feeLabel]] : []),
        ...(reason === 'transfer' ? [['recipient', w.recipient]] : []),
        ['wallet', w.address],
        ...(reason === 'buy' || reason === 'sell' ? [['payment', reason === 'buy' ? w.funding : w.payment]] : [])]);
      facts('asset', asset(confirmation.asset).symbol);
      facts('units', amount(confirmation.units));
      facts('amount', money(confirmation.amount));
      facts('fee', money(confirmation.fee));
      facts('recipient', [confirmation.address, confirmation.character].filter(Boolean).join(' · '));
      facts('wallet', [state.wallet.address, state.wallet.character].filter(Boolean).join(' · '));
      facts('payment', [confirmation.cash ? w.cash : w.bank, confirmation.character].filter(Boolean).join(' · '));
      const previous = reason === 'buy' ? quote?.buyCost : reason === 'sell' ? quote?.sellProceeds : null;
      if (Number.isFinite(previous) && confirmation.amount !== previous) {
        const warning = node(modal, 'p', 'dx-feedback', lang === 'ru'
          ? 'Курс изменился. Предыдущий расчёт — ' + money(previous) + '. Проверьте новую сумму.'
          : 'Rate changed. Previous estimate was ' + money(previous) + '. Check the new total.');
        warning.dataset.error = 'true';
      }
      const countdown = node(modal, 'p', 'dx-meta');
      countdown.setAttribute('role', 'timer');
      const feedback = node(modal, 'p', 'dx-feedback');
      feedback.setAttribute('role', 'status');
      feedback.hidden = true;
      function report(text, error) {
        feedback.dataset.error = String(error);
        feedback.textContent = text;
        feedback.hidden = false;
      }
      const actions = node(modal, 'div', 'dx-actions');
      // Refreshing market prices must never extend an existing confirmation.
      const until = performance.now() + Math.min(30000, confirmation.expires - response.at);
      const deadline = () => until - performance.now();
      const send = control(actions, w.confirm, 'confirm', () => {
        if (!offer || deadline() <= 0) {
          window.clearTimeout(offerTimer);
          report(w.expired, true);
          send.disabled = true;
          return;
        }
        if (api.busy?.()) { report(w.busy, true); return; }
        const launched = invoke('confirm', { token: confirmation.token }, result => {
          closeOffer();
          updated(reason, result);

        }, false, (text, error) => {
          offer = null;
          gate(send, false);
          report(text, error);
          cancel.disabled = false;
          market();
        });
        if (launched) {
          clearTimeout(offerTimer);
          countdown.hidden = true;
          gate(send, false);
          cancel.disabled = true;
        }
      }, { main: true });
      gate(send, true);
      const cancel = control(actions, w.cancel, 'cancel', () => modal.close());
      modal.addEventListener('cancel', event => { if (cancel.disabled) event.preventDefault(); });
      modal.addEventListener('close', () => {
        if (dialog === modal) {
          dialog = null;
          offer = null;
          clearTimeout(offerTimer);
        }
        modal.remove();
      });
      modal.showModal();
      function check() {
        if (!modal.open || offer !== confirmation) return;
        const left = deadline();
        if (left <= 0) {
          countdown.hidden = true;
          gate(send, false);
          report(w.expired, true);
        } else {
          const seconds = Math.ceil(left / 1000);
          countdown.textContent = lang === 'ru' ? 'На подтверждение осталось ' + seconds + ' с' : seconds + ' s to confirm';
          offerTimer = setTimeout(check, Math.min(left, 1000));
        }
      }
      check();
    }

    function prepare(action, fields) {
      show('');
      invoke(action, fields, response => openOffer(response, action));
    }

    function marketTab() {
      const frame = node(main, 'div', 'dx-board');
      const sidebar = node(frame, 'aside', 'dx-card dx-rates');
      title(sidebar, w.rates);
      const rateButtons = new Map();
      for (const item of assets) {
        const button = control(sidebar, '', 'asset-' + item.id, () => {
          if (assetId === item.id) return;
          assetId = item.id;
          quote = null;
          sync();
          market();
        });
        button.className = 'dx-rate-button';
        const symbol = node(button, 'span', 'dx-symbol', item.symbol.slice(0, 1));
        symbol.dataset.coin = item.id;
        node(button, 'strong', '', item.symbol);
        const price = node(button, 'span', 'dx-rate-price', '—');
        const delta = node(button, 'small', 'dx-rate-change', '');
        rateButtons.set(item.id, { button, price, delta });
      }
      const drawPlot = spotlight(frame, false);
      const drawWatch = drawWatchControls(sidebar, () => assetId);
      if (comparison && state?.tools?.compare) {
        const compare = node(frame, 'section', 'dx-compare');
        for (const item of assets.filter(coin => coin.id !== assetId)) {
          const card = node(compare, 'div', 'dx-card');
          title(card, item.symbol);
          chart(card, false, item.id);
        }
      }
      const trade = node(frame, 'section', 'dx-card dx-deal');
      title(trade, w.settlement);
      const calculation = node(trade, 'form', 'dx-form');
      const quantityField = field(calculation, w.quantity, quantity, input => {
        quantity = input.value;
        input.setCustomValidity('');
        quote = null;
        sync();
      });
      quantityField.inputMode = 'decimal';
      quantityField.maxLength = 12;
      control(calculation, w.calculate, 'calculate', null, { submit: true });
      calculation.addEventListener('submit', event => {
        event.preventDefault();
        if (!units(quantity)) {
          quantityField.setCustomValidity(w.amountError);
          quantityField.reportValidity();
          return;
        }
        quote = null;
        sync();
        market(true);
      });
      const totals = rects(trade, [['buy', w.buyCost], ['sell', w.sellProceeds]]);
      node(trade, 'p', 'dx-meta', w.fee);
      let buy, sell, deposit;
      if (!api.admin) {
        const operations = node(trade, 'div', 'dx-actions');
        buy = control(operations, w.buy, 'buy', () => prepare('buy', { asset: assetId, units: units(quantity) }), { main: true });
        sell = control(operations, w.sell, 'sell', () => prepare('sell', { asset: assetId, units: units(quantity) }));
      }
      const facts = rects(trade, [['liquidity', w.liquidity],
        ...(!api.admin ? [['bank', w.bank], ['balance', w.available]] : [])]);
      if (!api.admin) {
        deposit = control(trade, w.deposit, 'deposit', () => prepare('deposit', { asset: assetId }));
        deposit.title = w.depositHelp;
      }
      const note = node(trade, 'p', 'dx-meta');
      sync = () => {
        drawWatch();
        const unlocked = privateOpen();
        for (const [key, parts] of rateButtons) {
          const row = state?.assets?.find(a => a.id === key);
          const change = changeRate(row);
          parts.button.setAttribute('aria-pressed', String(key === assetId));
          parts.price.textContent = row ? value(row.price) : '—';
          parts.delta.textContent = change === null ? '' : percent(change);
          parts.delta.dataset.sign = change < 0 ? 'negative' : 'positive';
        }
        const row = currentAsset();
        const change = changeRate(row);
        drawPlot(asset(assetId).symbol, money(row?.price), change === null ? '' : percent(change) + ' · ' + w.change, change === null ? null : change >= 0);
        totals('buy', money(quote?.buyCost));
        totals('sell', money(quote?.sellProceeds));
        facts('liquidity', money(row?.liquidity));
        facts('bank', unlocked ? subtle(availableCash()) : '—');
        const balance = state?.wallet?.balances?.[assetId] || 0;
        facts('balance', unlocked ? subtle(amount(balance) + ' ' + asset(assetId).symbol) : '—');
        gate(buy, unlocked && marketOpen() && !!quote && state.wallet.hasBank && quote.buyCost > 0 && quote.buyCost <= state.wallet.bank);
        gate(sell, unlocked && marketOpen() && quote?.canSell && units(quantity) <= balance && units(quantity) > 0);
        gate(deposit, unlocked && marketOpen());
        note.textContent = api.admin ? w.lockedActions : !marketOpen() ? w.closed :
          !unlocked ? w.unlockNeeded : !state.wallet.hasBank ? w.accountNeeded :
            quote?.canSell === false ? w.liquidityError : '';
        note.hidden = !note.textContent;
      };
    }

    function percent(change) {
      return new Intl.NumberFormat(lang, { style: 'percent', signDisplay: 'always', maximumFractionDigits: 2 }).format(change);
    }

    function changeRate(row) {
      const base = row?.history?.[0]?.[1];
      return row?.history?.length > 1 && base > 0 ? row.price / base - 1 : null;
    }

    function materialTab() {
      const layout = node(main, 'div', 'dx-index-board');
      const controls = node(layout, 'section', 'dx-card dx-rate-list');
      title(controls, w.materials);
      const select = node(node(controls, 'label', 'dx-field', w.index), 'select');
      const options = new Set();
      select.addEventListener('change', () => {
        seriesId = select.value;
        sync();
        market();
      });
      const figures = rects(controls, [['base', w.reference], ['rate', w.estimate]]);
      node(controls, 'p', 'dx-meta', w.indexHelp);
      const drawPlot = spotlight(layout, true);
      const drawWatch = drawWatchControls(controls, () => seriesId, true);
      sync = () => {
        drawWatch();
        let added = false;
        for (const row of state?.materials || []) {
          if (options.has(row.id)) continue;
          options.add(row.id);
          const option = node(select, 'option', '', labels[row.id] ? materialName(row.id) : row.name || row.id);
          option.value = row.id;
          if (!seriesId) { seriesId = row.id; added = true; }
        }
        if (seriesId) select.value = seriesId;
        const row = state?.materials?.find(material => material.id === seriesId);
        const isIndex = row?.id?.endsWith('Index');
        const indexValue = row?.base > 0 ? row.price / row.base * 100 : null;
        const title = row && (labels[row.id] ? materialName(row.id) : row.name || row.id);
        drawPlot(title || w.index, value(indexValue), '');
        figures('base', !isIndex && row?.base > 0 ? money(row.base) + ' ' + w.units100 : '—');
        figures('rate', !isIndex && row?.base > 0 ? money(row.price) + ' ' + w.units100 : '—');
        if (added) market();
      };
    }

    let walletList = [];
    let historyRows = [];
    let historyMore = false;
    let historyIndexing = false;
    let historyRefresh = false;
    const historyFilter = { asset: '', kind: '', from: '', to: '' };
    let historyApplied = { ...historyFilter };
    let historyRender;
    let walletGeneration = 0;
    const historyNames = {
      ru: { buy: 'Покупка', sell: 'Продажа', deposit: 'Внесение', transferIn: 'Входящий перевод', transferOut: 'Исходящий перевод',
        mining: 'Добыча', convert: 'Конвертация', terminalIn: 'Зачисление в терминале', terminalOut: 'Списание в терминале', market: 'Рынок',
        filter: 'Тип операции', all: 'Все', from: 'С даты', to: 'По дату', more: 'Показать ещё', indexing: 'История ещё загружается.' },
      en: { buy: 'Purchase', sell: 'Sale', deposit: 'Deposit', transferIn: 'Incoming transfer', transferOut: 'Outgoing transfer',
        mining: 'Mining', convert: 'Conversion', terminalIn: 'Terminal credit', terminalOut: 'Terminal debit', market: 'Market',
        filter: 'Operation', all: 'All', from: 'From', to: 'Through', more: 'Show more', indexing: 'History is still indexing.' },
    };
    const h = historyNames[lang] || historyNames.en;

    function copy(input) {
      if (!input.value) return;
      function fallback() {
        input.focus();
        input.select();
        try {
          if (document.execCommand('copy')) {
            show(w.copied);
            return;
          }
        } catch { }
        show(w.selectAddress);
      }
      if (!navigator.clipboard?.writeText) { fallback(); return; }
      navigator.clipboard.writeText(input.value).then(() => show(w.copied), fallback);
    }

    function walletAction(action, fields = {}) {
      show('');
      invoke(action, fields, response => updated(action, response));
    }

    function walletChooser(select, login, choose, create, change, logout, addressField) {
      const byAddress = new Map(walletList.map(row => [row.address, row]));
      const initial = select.options.length;
      const options = [...select.options].map(option => option.value);
      if (initial !== byAddress.size + 1 || [...byAddress.keys()].some(item => !options.includes(item))) {
        select.replaceChildren();
        node(select, 'option', '', w.chooseWallet).value = '';
        for (const row of walletList) node(select, 'option', '',
          row.name ? row.address + ' · ' + row.name : row.address).value = row.address;
      }
      select.value = byAddress.has(address) ? address : '';
      const stateOpen = marketOpen();
      const native = stateOpen && state?.secure !== false;
      const valid = /^[A-Z0-9]{6}$/.test(address);
      const configure = byAddress.get(address)?.needsPassword;
      login.dataset.dxLogin = configure ? 'first' : 'login';
      gate(choose, stateOpen);
      gate(login, native && valid);
      gate(create, native && privateOpen());
      gate(change, native && privateOpen());
      gate(logout, privateOpen());
      addressField.readOnly = false;
    }

    function walletHistory(parent) {
      const filters = node(parent, 'form', 'dx-history-filters');
      function select(label, key, values) {
        const input = node(node(filters, 'label', 'dx-field', label), 'select');
        node(input, 'option', '', h.all).value = '';
        for (const [value, name] of values) node(input, 'option', '', name).value = value;
        input.value = historyFilter[key];
        input.addEventListener('change', () => { historyFilter[key] = input.value; });
      }
      select(w.defaultAsset, 'asset', assets.map(row => [row.id, row.symbol]));
      select(h.filter, 'kind', ['buy', 'sell', 'deposit', 'transferIn', 'transferOut', 'mining', 'convert', 'terminalIn', 'terminalOut', 'market']
        .map(key => [key, h[key]]));
      for (const key of ['from', 'to']) {
        const input = field(filters, h[key], historyFilter[key], element => {
          historyFilter[key] = element.value;
          input.setCustomValidity('');
        }, 'date');
        input.dataset.dxDate = key;
      }
      control(filters, w.refresh, 'history-filter', null, { submit: true });
      filters.addEventListener('submit', event => {
        event.preventDefault();
        if (historyFilter.from && historyFilter.to && historyFilter.from > historyFilter.to) {
          const until = filters.querySelector('[data-dx-date=to]');
          until.setCustomValidity(w.failure);
          until.reportValidity();
          return;
        }
        readHistory(true);
      });
      const result = node(parent, 'div', 'dx-history');
      historyRender = () => {
        result.replaceChildren();
        if (!privateOpen()) { node(result, 'p', 'dx-meta', w.unlockNeeded); return; }
        if (historyIndexing) node(result, 'p', 'dx-meta', h.indexing);
        if (!historyRows.length && !historyIndexing) node(result, 'p', 'dx-meta', w.emptyHistory);
        for (const item of historyRows) {
          const row = node(result, 'article', 'dx-history-row');
          const line = node(row, 'div');
          node(line, 'strong', '', h[item.kind] || item.kind);
          time(line, item.at / 1000);
          const details = [item.address, item.counterparty, item.character, item.payment === 'cash' ? w.cash : item.payment === 'bank' ? w.bank : '']
            .filter(Boolean).join(' · ');
          if (details) node(line, 'small', 'dx-meta', details);
          const quantities = node(row, 'div', 'dx-history-amount');
          node(quantities, 'strong', '', subtle(amount(item.units) + ' ' + asset(item.asset).symbol));
          if (Number.isFinite(item.amount) && item.amount !== 0) node(quantities, 'small', 'dx-meta', subtle(money(item.amount)));
          if (item.fee > 0) node(quantities, 'small', 'dx-meta', subtle(money(item.fee) + ' · ' + w.feeLabel));
          if (Number.isFinite(item.balance)) node(quantities, 'small', 'dx-meta',
            w.available + ' · ' + subtle(amount(item.balance) + ' ' + asset(item.asset).symbol));
        }
        if (historyMore) control(result, h.more, 'history-more', () => readHistory(false));
      };
      historyRender();
    }

    function readHistory(reset) {
      if (!privateOpen() || disposed) return;
      const generation = walletGeneration;
      const filter = reset ? { ...historyFilter } : historyApplied;
      const fields = {
        asset: filter.asset, kind: filter.kind,
        // Match the player's local dates in the history rows, including DST changes.
        from: filter.from ? Date.parse(filter.from + 'T00:00:00') : 0,
        to: filter.to ? Date.parse(filter.to + 'T23:59:59.999') : 0,
        offset: reset ? 0 : historyRows.length,
      };
      invoke('history', fields, response => {
        if (generation !== walletGeneration || !privateOpen()) return;
        historyApplied = filter;
        historyRows = (reset ? [] : historyRows).concat(response.rows || []);
        historyMore = !!response.more;
        historyIndexing = !!response.indexing;
        historyRender?.();
      }, true);
    }

    function walletDetail(parent) {
      const area = node(parent, 'section', 'dx-card dx-wallet-info');
      title(area, w.wallet);
      const headline = node(area, 'div', 'dx-wallet-lead');
      const name = node(headline, 'p', 'dx-wallet-name', w.locked);
      const total = node(headline, 'p', 'dx-big-number', '—');
      const toggle = control(area, hidden ? w.show : w.hide, 'hide-balances', () => {
        hidden = !hidden;
        toggle.textContent = hidden ? w.show : w.hide;
        toggle.setAttribute('aria-pressed', String(hidden));
        sync?.();
        historyRender?.();
      });
      toggle.setAttribute('aria-pressed', String(hidden));
      const addressLine = node(area, 'div', 'dx-address');
      const shownAddress = field(addressLine, w.address, '', null);
      shownAddress.readOnly = true;
      const copyAddress = control(addressLine, w.copy, 'copy-address', () => copy(shownAddress));
      const facts = rects(area, [['bank', w.bank]]);
      return () => {
        const wallet = walletPrincipal();
        name.textContent = wallet?.character || w.locked;
        total.textContent = wallet ? subtle(money(assets.reduce((sum, item) => {
          const row = state?.assets?.find(a => a.id === item.id);
          return sum + (row?.price || 0) * (wallet.balances?.[item.id] || 0) / 10;
        }, 0))) : '—';
        total.setAttribute('aria-label', w.estimatePortfolio + ' · ' + total.textContent);
        shownAddress.value = wallet?.address || '';
        copyAddress.disabled = !wallet?.address;
        toggle.disabled = !wallet;
        facts('bank', wallet ? subtle(availableCash()) : '—');
      };
    }

    function walletPage() {
      const layout = node(main, 'div', 'dx-wallet-layout');
      const showWallet = walletDetail(layout);
      const right = node(layout, 'section', 'dx-card dx-wallet-panel');
      const tabs = node(right, 'nav', 'dx-tabs');
      tabs.setAttribute('aria-label', w.wallet);
      if (walletTab === 'portfolio' && !state?.tools?.portfolio) walletTab = 'assets';
      for (const key of ['assets', 'transfer', 'history', 'security', ...(state?.tools?.portfolio ? ['portfolio'] : [])]) {
        const item = control(tabs, w[key] || extra.pnl, 'wallet-' + key, () => {
          if (walletTab === key) return;
          walletTab = key;
          drawTab();
        });
        item.setAttribute('aria-current', walletTab === key ? 'page' : 'false');
      }
      let updatePanel = () => {};
      if (walletTab === 'assets') {
        const amounts = rects(right, assets.map(item => [item.id, item.symbol]));
        updatePanel = () => {
          for (const item of assets) amounts(item.id, privateOpen() ?
            subtle(amount(state.wallet.balances?.[item.id]) + ' ' + item.symbol) : '—');
        };
        const chooser = node(right, 'div', 'dx-wallet-choices');
        updatePanel = walletControls(chooser, updatePanel);
      } else if (walletTab === 'history') {
        walletHistory(right);
        if (privateOpen()) {
          if (api.busy?.()) historyRefresh = true;
          else readHistory(true);
        }
      } else if (walletTab === 'security') {
        updatePanel = walletControls(right, updatePanel);
      } else if (walletTab === 'portfolio') {
        node(right, 'p', 'dx-meta', extra.pnlScope);
        const summary = node(right, 'div', 'dx-portfolio');
        const value = node(right, 'section', 'dx-portfolio-curve');
        title(value, graph.history);
        const current = node(value, 'p', 'dx-meta');
        chart(value, false, '', true);
        function readPortfolio() {
          invoke('portfolio', {}, response => { portfolioData = response; updatePanel(); }, true);
        }
        const refresh = control(right, w.refresh, 'refresh-pnl', readPortfolio);
        const report = node(right, 'section', 'dx-trade-report');
        title(report, reportLabels.title);
        const reportPeriod = node(node(report, 'label', 'dx-field', reportLabels.range), 'select');
        for (const days of [7, 30, 90]) node(reportPeriod, 'option', '', `${days} ${reportLabels.days}`).value = days;
        const runReport = control(report, reportLabels.run, 'trade-report', () => {
          invoke('trade_report', { period: Number(reportPeriod.value) }, response => { reportData = response; updatePanel(); }, true);
        });
        const output = node(report, 'div', 'dx-report-data');
        updatePanel = () => {
          refresh.disabled = !privateOpen();
          summary.replaceChildren();
          output.replaceChildren();
          report.hidden = !privateOpen() || !state?.tools?.statistics;
          if (!report.hidden && reportData) {
            node(output, 'p', 'dx-meta', `${reportLabels.from} ${new Date(reportData.from).toLocaleDateString(lang)} – ${new Date(reportData.until).toLocaleDateString(lang)}`);
            node(output, 'strong', '', subtle(`${reportLabels.pnl} ${money(reportData.total)}`));
            if (reportData.partial) node(output, 'p', 'dx-meta', extra.partial);
            for (const item of reportData.assets || []) {
              const row = node(output, 'div', 'dx-card');
              node(row, 'strong', '', asset(item.asset).symbol);
              node(row, 'p', 'dx-meta', subtle(`${reportLabels.buy} ${money(item.buys)} · ${reportLabels.sell} ${money(item.sells)} · ${extra.fees} ${money(item.fees)} · ${extra.operations} ${item.count}`));
            }
          }
          runReport.disabled = !privateOpen();
          value.hidden = !privateOpen() || !portfolioData;
          if (!privateOpen()) { node(summary, 'p', 'dx-meta', w.unlockNeeded); return; }
          if (!portfolioData) return;
          const last = portfolioData.values?.at(-1);
          current.textContent = graph.value + ' · ' + (last ? subtle(money(last.value)) : '—');
          paint();
          node(summary, 'strong', 'dx-big-number', subtle(money(portfolioData.total)));
          if (portfolioData.partial) node(summary, 'p', 'dx-meta', extra.partial);
          for (const item of portfolioData.assets || []) {
            const row = node(summary, 'div', 'dx-card');
            node(row, 'strong', '', asset(item.asset).symbol);
            node(row, 'p', '', subtle(money(item.pnl)));
            if (portfolioData.statistics) node(row, 'p', 'dx-meta', subtle(
              `${extra.operations} ${item.count} · ${extra.volume} ${value(item.volume)} · ${extra.fees} ${money(item.fees)}`));
          }
        };
        if (privateOpen() && !portfolioData) readPortfolio();
      } else {
        const form = node(right, 'form', 'dx-form dx-transfer');
        const addressInput = field(form, w.recipient, recipient, input => {
          recipient = input.value.trim().toUpperCase();
          input.setCustomValidity('');
        });
        addressInput.maxLength = 6;
        addressInput.autocapitalize = 'characters';
        const chosen = node(node(form, 'label', 'dx-field', w.defaultAsset), 'select');
        for (const item of assets) node(chosen, 'option', '', item.symbol).value = item.id;
        chosen.value = walletAsset;
        chosen.addEventListener('change', () => { walletAsset = chosen.value; updatePanel(); });
        const amountInput = field(form, w.quantity, transferAmount, input => {
          transferAmount = input.value;
          input.setCustomValidity('');
        });
        amountInput.inputMode = 'decimal';
        amountInput.maxLength = 12;
        const funds = node(form, 'p', 'dx-meta');
        const send = control(form, w.previewTransfer, 'transfer', null, { submit: true, main: true });
        form.addEventListener('submit', event => {
          event.preventDefault();
          if (!/^[A-Z0-9]{6}$/.test(recipient)) {
            addressInput.setCustomValidity(w.addressError);
            addressInput.reportValidity();
          } else if (!units(transferAmount)) {
            amountInput.setCustomValidity(w.amountError);
            amountInput.reportValidity();
          } else {
            prepare('transfer', { asset: walletAsset, units: units(transferAmount), address: recipient });
          }
        });
        updatePanel = () => {
          gate(send, privateOpen() && marketOpen());
          funds.textContent = privateOpen() ? w.available + ' · ' +
            subtle(amount(state.wallet.balances?.[walletAsset]) + ' ' + asset(walletAsset).symbol) : w.unlockNeeded;
        };
      }
      sync = () => { showWallet(); updatePanel(); };
    }

    function walletControls(parent, previous) {
      const chooseRow = node(parent, 'div', 'dx-actions');
      const choose = control(chooseRow, w.wallets, 'list-wallets', () => invoke('wallet', {}, response => {
        walletList = response.wallets || [];
        if (response.wallet !== undefined) state = { ...state, wallet: response.wallet };
        if (response.wallet === null) closeOffer();
        sync?.();
      }));
      const select = node(node(parent, 'label', 'dx-field', w.wallets), 'select');
      const addressField = field(parent, w.address, address, input => {
        address = input.value.trim().toUpperCase();
        sync?.();
      });
      addressField.maxLength = 6;
      addressField.autocapitalize = 'characters';
      select.addEventListener('change', () => {
        if (select.value) {
          address = select.value;
          addressField.value = address;
        }
        sync?.();
      });
      const actions = node(parent, 'div', 'dx-actions');
      const login = control(actions, w.login, 'login', () => walletAction(login.dataset.dxLogin || 'login', { address }), { main: true });
      const create = control(actions, w.createWallet, 'create-wallet', () => walletAction('create'));
      const change = control(actions, w.changePassword, 'change-password', () => walletAction('change'));
      const logout = control(actions, w.logout, 'logout', () => walletAction('logout'));
      node(parent, 'p', 'dx-meta', w.native);
      return () => { previous(); walletChooser(select, login, choose, create, change, logout, addressField); };
    }

    function drawTab() {
      chartObservers.splice(0).forEach(observer => observer.disconnect());
      chartPainters.length = 0;
      sync = null;
      historyRender = null;
      main.replaceChildren();
      if (tab === 'wallet') walletPage();
      else if (tab === 'materials') materialTab();
      else marketTab();
      sync?.();
      if (tab === 'materials' && seriesId || tab === 'market') market();
    }

    function autoRefresh() {
      const active = visible();
      if (!active && visibleBefore) {
        closeOffer();
        quote = null;
        sync?.();
      }
      if (active) {
        if (historyRefresh && tab === 'wallet' && walletTab === 'history' && !api.busy?.() && privateOpen()) {
          historyRefresh = false;
          readHistory(true);
        } else market();
      }
      visibleBefore = active;
    }

    return {
      start(parent) {
        frame(parent);
        const browser = root.closest('.lagoon-browser');
        if (browser) {
          themeObserver = new MutationObserver(() => { if (visible()) paint?.(); });
          themeObserver.observe(browser, { attributeFilter: ['data-theme'] });
        }
        visibleBefore = visible();
        timer = setInterval(autoRefresh, 5000);
        document.addEventListener('visibilitychange', autoRefresh);
      },
      revoked() {
        walletGeneration++;
        refreshing = false;
        actionPending = false;
        address = '';
        recipient = '';
        transferAmount = '1';
        concealPrivate();
        quote = null;
        sync?.();
        market();
      },
      dispose() {
        disposed = true;
        closeOffer();
        clearInterval(timer);
        chartObservers.splice(0).forEach(observer => observer.disconnect());
        chartPainters.length = 0;
        themeObserver?.disconnect();
        document.removeEventListener('visibilitychange', autoRefresh);
        state = null;
        quote = null;
        walletList = [];
        historyRows = [];
      },
    };
  }

  window.lagoonDeepTrade = { create };
})();
