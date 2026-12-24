import { useEffect, useRef, useState } from 'react';
import { useBackend } from '../backend';
import { currentQuote, LagoonSubscriptionShowcase } from './LagoonSubscriptionShowcase';
import { StoreHeader, StoreTabs, StoreDialog, formatCoins, storeOrderId } from './LagoonStore';

const palette = ['#7ABFA5', '#83C7ED', '#A9A0EF', '#E6A0C4', '#EEAD82', '#E6CE83', '#CFDCE3', '#83D9CB'];
const validColor = color => /^#[0-9a-f]{6}$/i.test(color);
const rgbOf = color => [1, 3, 5].map(offset => parseInt(color.slice(offset, offset + 2), 16));
const permittedColor = color => {
  if (!validColor(color)) return false;
  const rgb = rgbOf(color);
  return !(Math.max(...rgb) - Math.min(...rgb) < 16 && (rgb[0] < 55 || rgb[0] > 225));
};
export const LagoonEconomy = () => {
  const { data, act } = useBackend();
  const main = useRef(null);
  const [tab, setTab] = useState(data.invitationVisit ? 'referrals' : 'store');
  useEffect(() => {
    if (data.invitationVisit) setTab('referrals');
  }, [data.invitationVisit]);
  useEffect(() => { if (main.current) main.current.scrollTop = 0; }, [tab, data]);
  const [pending, setPending] = useState(false), [confirm, setConfirm] = useState(null);
  const [color, setColor] = useState(data.color || '#7ABFA5'), [hex, setHex] = useState(data.color || '#7ABFA5');
  const [referral, setReferral] = useState('');
  const [copied, setCopied] = useState(false);
  useEffect(() => setCopied(false), [data.referralCode]);
  useEffect(() => { setPending(false); setConfirm(null); }, [data]);
  useEffect(() => { setColor(data.color || '#7ABFA5'); setHex(data.color || '#7ABFA5'); }, [data.color]);
  const chooseColor = value => { setColor(value); setHex(value); };
  const submit = (action, product) => { setPending(true); act(action, { product: String(product), order: storeOrderId() }); };
  const price = tier => tier.bundle ? tier.price : currentQuote(tier, data);
  const rgb = rgbOf(color);
  const dirty = color.toUpperCase() !== (data.color || '#7ABFA5').toUpperCase();
  const colorAllowed = permittedColor(hex);
  const referrals = data.referrals || [];
  return <div className="LagoonStore LagoonEconomy">
    <StoreHeader title="Lagoon Coin и подписки" balance={data.balance ?? -1} />
    {data.loading || data.error ? <main aria-busy={!!data.loading}><p className="LagoonStore__notice" role={data.error ? 'alert' : 'status'}>{data.loading ? 'Загрузка Lagoon Coin…' : data.error}</p>{data.error && <button onClick={() => act('retry')}>Повторить загрузку</button>}</main> : <>
      <StoreTabs tabs={[["store", 'Подписки'], ["settings", 'Настройки пользователя'], ["referrals", 'Приглашение друзей'], ["collection", 'Коллекция'], ["terms", 'Подарки и сроки']]} selected={tab} onChange={setTab} />
      <main ref={main} inert={confirm ? true : undefined}>
        {data.message && <p className="LagoonStore__notice" role="status">{data.message}</p>}
        {tab === 'store' && <>
          <LagoonSubscriptionShowcase data={data} pending={pending} onConfirm={setConfirm} onBoosty={() => act('boosty')} />
          <details><summary>Как получать Lagoon Coin</summary><p>2 LC за час активной игры без подписки. 5 LC за старт по Ready после 20 минут участия. Ещё 3 LC за 30 минут активности в день.</p></details>
        </>}
        {tab === 'collection' && <Membership data={data} />}
        {tab === 'terms' && <PassBundles data={data} pending={pending} onConfirm={setConfirm} focus={() => act('focus')} />}
        {tab === 'settings' && <div className="LagoonStore__settings">
          <div className="LagoonStore__intro"><h2>Цвет никнейма OOC</h2><p className="muted">Выберите оттенок из палитры или настройте его через RGB и HEX.</p></div>
          {!data.tier && <p className="LagoonStore__notice">Изменение цвета доступно с подпиской «Искра».</p>}
          <fieldset disabled={pending || !data.tier} style={{ border: 0, padding: 0, margin: 0, minWidth: 0, display: 'grid', gap: 18 }}>
            <div className="LagoonStore__swatches" aria-label="Палитра цветов">{palette.map(value => <button key={value} aria-label={`Цвет ${value}`} aria-pressed={color.toUpperCase() === value.toUpperCase()} onClick={() => chooseColor(value)}><span style={{ background: value }} /></button>)}</div>
            <div className="LagoonStore__rgb">{['R', 'G', 'B'].map((channel, index) => <label key={channel}>{channel} · {rgb[index]}<input type="range" min="0" max="255" aria-label={`Канал ${channel}`} value={rgb[index]} onChange={event => { const next = [...rgb]; next[index] = Number(event.target.value); chooseColor('#' + next.map(v => v.toString(16).padStart(2, '0')).join('').toUpperCase()); }} /></label>)}</div>
            <label>HEX · #RRGGBB<input aria-label="Цвет OOC HEX" value={hex} maxLength={7} spellCheck={false} onFocus={() => act('focus')} onChange={event => { const value = event.target.value.toUpperCase(); setHex(value); if (validColor(value)) setColor(value); }} aria-invalid={!colorAllowed} /></label>
          </fieldset>
          <div className="LagoonStore__sample" style={{ background: '#15212b' }}><small>Предпросмотр на тёмном фоне</small><p><strong style={{ color }}>OOC · {data.playerName || 'Ваш никнейм'}</strong>: Всем привет!</p></div>
          <div className="LagoonStore__sample" style={{ background: '#f0f3f5', color: '#26333b' }}><small style={{ color: '#51616a' }}>Предпросмотр на светлом фоне</small><p><strong style={{ color }}>{data.playerName || 'Ваш никнейм'}</strong>: Всем привет!</p></div>
          {!colorAllowed && <p role="alert">{validColor(hex) ? 'Выберите более различимый цвет: почти чёрные и почти белые нейтральные оттенки недоступны.' : 'Введите цвет в формате #RRGGBB.'}</p>}
          <div className="LagoonStore__dialogActions"><button className="primary" disabled={pending || !data.tier || !colorAllowed || !dirty} onClick={() => submit('color', color)}>{pending ? 'Сохранение…' : 'Сохранить цвет'}</button><button disabled={pending || !dirty} onClick={() => chooseColor(data.color || '#7ABFA5')}>Сбросить изменения</button></div>
        </div>}
        {tab === 'referrals' && <div className="LagoonStore__settings">
          <div><h2>Приглашайте друзей</h2><p className="muted">До 100 LC вам и 50 LC другу за активную игру и возвращение в разные дни.</p></div>
          <div className="LagoonStore__refCopy">
            <label>Ваш код приглашения<input className="LagoonStore__refCode" aria-label="Ваш код приглашения" readOnly value={data.referralCode || ''} onFocus={event => { act('focus'); event.target.select(); }} /></label>
            <button disabled={!data.referralCode} onClick={() => { act('copyReferral', { code: data.referralCode }); setCopied(true); }}>{copied ? 'Код скопирован' : 'Копировать код'}</button>
          </div><small role="status">{copied ? 'Код скопирован в буфер обмена. Отправьте его другу.' : 'Скопируйте код и отправьте его другу.'}</small>
          <article className="LagoonStore__card"><h3>Вас пригласил друг?</h3>{data.referrerBound ? <p className="badge active">Код пригласившего уже закреплён за аккаунтом</p> : <><p className="muted">Введите код до 2 часов игры и в первые 7 дней. Пригласившего можно закрепить только один раз.</p><label>Код пригласившего<input aria-label="Код пригласившего" value={referral} maxLength={20} spellCheck={false} onFocus={() => act('focus')} onChange={e => setReferral(e.target.value.toUpperCase())} /></label><button disabled={pending || !/^[A-F0-9]{20}$/.test(referral.trim())} onClick={() => submit('referral', referral.trim())}>Закрепить код</button></>}</article>
          <h3>Приглашённые игроки · {referrals.length}</h3>
          {referrals.length ? <ul className="LagoonStore__refList">{referrals.map((friend, index) => <li key={index}><div><strong>{friend.name}</strong><small>{friend.stage >= 2 ? 'Все этапы пройдены' : friend.stage === 1 ? 'Освоился · ожидаем возвращения' : 'Начинает знакомство со станцией'}</small></div><span className="badge">{friend.reward} LC</span></li>)}</ul> : <p className="empty">Пока никто не закрепил ваш код.</p>}
          <details><summary>Этапы и награды</summary><p>3 часа игры и 2 активных дня: 25 LC вам, 15 LC другу.
12 часов, 5 активных дней и неделя с первого входа: ещё 75 LC вам, 35 LC другу.
Награды пригласившему доступны за первых 5 освоившихся новичков в месяц. В списке показана сумма начисленных вам наград.</p></details>
        </div>}
      </main>
      {confirm && <StoreDialog title="Подтверждение покупки" busy={pending} onCancel={() => setConfirm(null)}>
        <p>{confirm.bundle ? confirm.summary : data.passTier > 0 && data.passTier < confirm.id ? `Повысить уровень до «${confirm.name}» до конца текущего LC-периода?` : `Купить 30 дней «${confirm.name}»?`}</p>
        <div className="price">{formatCoins(price(confirm))} <span>LC</span></div><p className="muted">После покупки останется {formatCoins(data.balance - price(confirm))} LC.</p>
        <div className="LagoonStore__dialogActions"><button className="primary" disabled={pending} onClick={() => confirm.bundle ? submit('bundle', confirm.bundle) : submit('pass', confirm.id)}>{pending ? 'Обработка…' : 'Подтвердить покупку'}</button><button disabled={pending} onClick={() => setConfirm(null)}>Отмена</button></div>
      </StoreDialog>}
    </>}
  </div>;
};

function Membership({ data }) {
  const b = data.benefits;
  if (!b) return <p>Сведения о коллекции пока недоступны.</p>;
  const plans = ['Для всех', ...data.subscriptions.map(t => t.name)];
  const items = ['Обои рабочего стола', 'Тема окон', 'Корпус камеры', 'Крышка ноутбука', 'Стиль интерьера'];
  return <div className="LagoonStore__settings">
    <article className="LagoonStore__card">
      <small>Коллекция месяца</small><h2>{b.season}</h2>
      {items.map((item, i) => <p key={item} className={i <= data.tier ? 'badge active' : 'muted'}>{i <= data.tier ? '✓ ' : ''}{item} · {plans[i]}</p>)}
      <p>Заберите комплект в Lagoon OS → Мастерская → Коллекции. Полученные предметы останутся у вас.</p>
    </article>
    <article className="LagoonStore__card">
      <h3>Стаж поддержки · {b.days} дн.</h3>
      <p>Boosty подряд · {b.streak ?? 0} мес. · сейчас +{b.currentBonus ?? 0}% · при продлении +{b.nextBonus ?? 0}%</p>
      <progress aria-label="Стаж поддержки" max={Math.max(1, b.days + b.remaining)} value={b.days} />
      <p>{b.remaining ? 'До награды «' + b.nextReward + '» · ' + b.remaining + ' дн.' : 'Все награды за стаж доступны.'}</p>
      {b.milestones.map(m => <p key={m.month}>{m.month * 30 <= b.days ? '✓ ' : ''}{m.month} мес. · {m.item}</p>)}
    </article>
    <article className="LagoonStore__card">
      <h3>За последние 30 дней</h3>
      <p>За активную игру получено {formatCoins(b.earned)} LC. Бонус по ставке подписки ≈ {formatCoins(b.bonus)} LC.</p>
      <p>На декоре сэкономлено {formatCoins(b.saved)} LC.</p>
      <p className="muted">Данные собираются с обновления магазина. Месяц стажа равен 30 дням.</p>
    </article>
  </div>;
}

function PassBundles({ data, onConfirm, pending, focus }) {
  const [tier, choose] = useState(data.passTier || 1);
  const [gift, setGift] = useState(false);
  const [code, setCode] = useState('');
  const chosen = data.subscriptions?.find(s => s.id === tier);
  if (!data.benefits || !chosen) return <p>Предложения пока недоступны.</p>;
  const address = gift ? code.trim().toUpperCase() : 'self';
  const valid = !gift || (/^[A-F0-9]{20}$/.test(address) && address !== data.referralCode);
  const incompatible = !gift && data.passTier && data.passTier !== tier;
  return <div className="LagoonSubscription">
    <section className="LagoonSubscription__section">
      <h2>Доступ за LC</h2>
      <div className="LagoonSubscription__choices">
        <button aria-pressed={!gift} onClick={() => setGift(false)}>Себе</button>
        <button aria-pressed={gift} onClick={() => setGift(true)}>Подарить другу</button>
      </div>
      {gift && <><p>Попросите у друга код из «Приглашения друзей». Привязка приглашения не изменится.</p>
        <input aria-label="Код получателя" placeholder="Код друга" maxLength={20} value={code}
          spellCheck={false} onFocus={focus} onChange={e => setCode(e.target.value.toUpperCase())} /></>}
      <div className="LagoonSubscription__choices">
        {data.subscriptions.map(t => <button key={t.id} aria-pressed={t.id === tier} onClick={() => choose(t.id)}>{t.name}</button>)}
      </div>
      {!valid && <p>Введите код друга. Свой код использовать нельзя.</p>}
      {incompatible ? <p>Выберите текущий LC-уровень или сначала повысьте его на вкладке «Подписки».</p> :
        <div className="LagoonSubscription__cards">{data.benefits.terms.filter(x => x.tier === tier && (gift || x.months > 1)).map(x => {
          const saved = chosen.price * x.months - x.price;
          const summary = (gift ? 'Подарить другу ' : 'Купить ') + '«' + chosen.name + '» на ' + x.months * 30 + ' дней?' +
            (gift ? ' Код получателя · ' + address : '');
          return <article className="LagoonStore__card" key={x.months}>
            <h3>{x.months * 30} дней</h3><p>{formatCoins(x.price)} LC</p>
            {saved > 0 && <p>Экономия {formatCoins(saved)} LC</p>}
            <button disabled={pending || !valid || x.price > data.balance} onClick={() => onConfirm({
              summary, price: x.price, bundle: [tier, x.months, x.price, address].join(':'),
            })}>{gift ? 'Подарить' : 'Выбрать срок'}</button>
          </article>;
        })}</div>}
      <p>Продлить можно только действующий LC-уровень. Подарки Boosty за LC не начисляются.</p>
    </section>
  </div>;
}
