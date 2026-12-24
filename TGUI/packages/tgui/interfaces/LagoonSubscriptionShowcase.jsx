import { useState } from 'react';
import { EmbeddedSelect } from '../components/EmbeddedSelect';
import { formatCoins } from './LagoonStore';
import portraitHead from '../../../../Resources/_DeepLagoon/Voyages/PortraitParts/Human/female/default/base/head.png?inline';
import portraitJacket from '../../../../Resources/_DeepLagoon/Voyages/PortraitParts/Human/female/common/clothing/jacket.png?inline';
import portraitHair from '../../../../Resources/_DeepLagoon/Voyages/PortraitParts/Human/female/default/hair/short.png?inline';
import portraitBrows from '../../../../Resources/_DeepLagoon/Voyages/PortraitParts/Human/female/default/brows/calm/default.png?inline';
import portraitEyes from '../../../../Resources/_DeepLagoon/Voyages/PortraitParts/Human/female/default/eyes/calm/default.png?inline';
import portraitMouth from '../../../../Resources/_DeepLagoon/Voyages/PortraitParts/Human/female/default/mouth/calm/default.png?inline';
import portableJukebox from '../../../../Resources/Textures/_DeepLagoon/Objects/Fun/portable_jukebox_neon.rsi/idle.png?inline';

const portraitLayers = [portraitHead, portraitJacket, portraitHair, portraitBrows, portraitEyes, portraitMouth];

const accent = ['#A4BAC5', '#55D8C6', '#62AEFF', '#BC94FF', '#F6BB61'];
const legacy = [
  { id: 0, name: 'Без подписки', rate: 2, gift: 0, discount: 0, loadout: 0, activePortraits: 1, libraryPortraits: 1 },
  { gift: 0, discount: 0, loadout: 0, activePortraits: 1, libraryPortraits: 1 },
  { gift: 100, discount: 5, loadout: 6, activePortraits: 2, libraryPortraits: 2 },
  { gift: 250, discount: 10, loadout: 9, activePortraits: 3, libraryPortraits: 5 },
  { gift: 1000, discount: 15, loadout: 12, activePortraits: 4, libraryPortraits: 10 },
];
const tierHighlights = [
  '', 'Цвет ника, обои и акценты Lagoon OS', 'Личный фон и видеокамера',
  'Стили окон и значков, студийная камера, штатив и ноутбук', '5 наборов оформления и живые обои',
];
const wallpapers = [
  ['Прилив', '#173F5C', '#0B5361'], ['Закат', '#512D53', '#A45747'],
  ['Полярная ночь', '#121E40', '#34366D'], ['Риф', '#063A42', '#277265'],
];
const desktopAccents = ['#55D8C6', '#62AEFF', '#BC94FF', '#F6BB61', '#F08FA9'];
const windowStyles = ['Обычные', 'Строгие', 'Скруглённые'];
const iconStyles = ['Фирменные', 'Контур', 'Одноцветные'];
const bubbleColors = { 'Обычная': '#263743', 'Синяя': '#172d46', 'Зелёная': '#153929', 'Янтарная': '#3b2817', 'Фиолетовая': '#322344' };
const number = (input, max) => Math.min(max, Math.max(0, Math.floor(Number(input) || 0)));
const tierStyle = id => ({ '--tier-accent': accent[id] });

export const currentQuote = (tier, data) => {
  if (Number.isSafeInteger(tier.quote) && tier.quote >= 0) return tier.quote;
  const purchased = data.subscriptions?.find(level => level.id === data.passTier);
  return purchased && purchased.id < tier.id
    ? Math.ceil(((tier.price - purchased.price) * data.passDays) / 30)
    : tier.price;
};

export function LagoonSubscriptionShowcase({ data, onConfirm, onBoosty, pending }) {
  const tiers = [legacy[0], ...(data.subscriptions || []).map(t => ({ ...legacy[t.id], ...t }))];
  const active = tiers.find(t => t.id === data.tier) || tiers[0];
  const purchased = tiers.find(t => t.id === data.passTier);
  const [selected, setSelected] = useState(active.id || 2);
  const [profile, showProfile] = useState(true);
  const [color, setColor] = useState('#55D8C6');
  const [bubble, setBubble] = useState('Обычная');
  const [hours, setHours] = useState('10');
  const [decor, setDecor] = useState('1000');
  const trial = tiers.find(t => t.id === selected) || active;
  const activeHours = number(hours, 10000);
  const decorPrice = number(decor, 1000000000);
  const saving = decorPrice - Math.ceil(decorPrice * (100 - trial.discount) / 100);
  const features = [
    ['Базовые LC за активный час', t => t.rate],
    ['Скидка на декор', t => t.discount ? t.discount + '%' : '—'],
    ['Доп. очки лодаута', t => t.loadout ? '+' + t.loadout : '—'],
    ['Портреты активные / в библиотеке', t => t.activePortraits + ' / ' + t.libraryPortraits],
    ['Цвет ника в OOC', t => t.id >= 1 ? 'Есть' : '—'],
    ['Стили реплик, свечение отметин, предметы лодаута и фото в мессенджере КПК', t => t.id >= 2 ? 'Есть' : '—'],
    ['GIF-портреты и файлы до 5 МиБ', t => t.id >= 3 ? 'Есть' : '—'],
    ['Импорт рисунков для татуировок', t => t.id >= 4 ? 'Есть' : '—'],
    ['Lagoon OS · обои и акценты', t => t.id >= 1 ? 'Есть' : '—'],
    ['Личный фон · фото, картина, PNG/JPEG', t => t.id >= 2 ? 'Есть' : '—'],
    ['Стили окон и значков', t => t.id >= 3 ? 'Есть' : '—'],
    ['Наборы оформления', t => t.id >= 4 ? '5' : t.id >= 1 ? '1' : '—'],
    ['Случайный фон и живые обои', t => t.id >= 4 ? 'Есть' : '—'],
    ['Камера в лодауте · одна на выбор', t => t.id >= 3 ? 'Видео / студия' : t.id === 2 ? 'Видео' : '—'],
    ['Штатив в лодауте', t => t.id >= 3 ? '0 очков' : '—'],
    ['Ноутбук Aurora в лодауте', t => t.id >= 3 ? '0 очков' : '—'],
    ['Lagoon Drive · Qb', t => ['8', '16', '64', '256', '1 024'][t.id]],
    ['Виджеты рабочего стола', t => ['2', '3', '5', '8', '12'][t.id]],
    ['Сохранённые темы браузера', t => ['—', '2', '5', '10', '20'][t.id]],
    ['Облачные заметки', t => ['5', '10', '30', '100', '250'][t.id]],
    ['Twinker · символов в посте', t => ['500', '500', '1 000', '2 000', '4 000'][t.id]],
    ['Twinker · отложенные посты', t => ['—', '—', '3', '15', '50'][t.id]],
    ['DeepTube · роликов в сутки', t => ['3', '4', '8', '15', '25'][t.id]],
    ['DLChat · папки', t => ['2', '4', '8', '15', '30'][t.id]],
    ['DLChat · наборы стикеров', t => ['—', '—', '2', '5', '15'][t.id]],
    ['DLChat Business', t => ['—', '—', '—', 'Да', 'Да'][t.id]],
    ['Совместное управление каналом', t => ['—', '—', '—', '—', 'Да'][t.id]],
    ['Сайты в Pages', t => ['—', '—', '1', '3', '10'][t.id]],
    ['Сцены DeepTube', t => ['1', '1', '2', '5', '10'][t.id]],
    ['Улучшения сообщества', t => ['—', '1', '2', '4', '10'][t.id]],
    ['Плейлисты DeepTube', t => ['3', '5', '15', '30', '100'][t.id]],
  ];

  for (const feature of data.benefits?.rows || []) {
    features.push([feature.title, t => [feature.free, feature.spark, feature.impulse, feature.shine, feature.nova][t.id]]);
  }
  return <div className="LagoonSubscription">
    <div className="LagoonSubscription__status" style={tierStyle(active.id)}>
      <div><small>Действующий уровень</small><h2>{active.name}</h2></div>
      {purchased?.id > 0 && <p>LC-доступ · <strong>{purchased.name}</strong> · {Number(data.passDays).toLocaleString('ru-RU', { maximumFractionDigits: 1 })} дн.
        {data.paused && <><br /><small>Срок приостановлен, пока действует внешний доступ равного или более высокого уровня.</small></>}
      </p>}
    </div>

    <div className="LagoonSubscription__cards">
      {tiers.slice(1).map(t => {
        const upgrade = data.passTier > 0 && data.passTier < t.id;
        const lower = data.passTier > t.id;
        const cost = currentQuote(t, data);
        return <article className="LagoonStore__card" key={t.id} style={tierStyle(t.id)} data-active={active.id === t.id}>
          <div className="LagoonSubscription__cardTitle"><h3>{t.name}</h3>{active.id === t.id && <small>Действует</small>}</div>
          <div className="price">{formatCoins(cost)} <span>LC</span></div>
          <small>{upgrade ? 'Доплата до конца LC-периода' : 'За 30 дней доступа'}</small>
          <p><strong>{t.rate} LC/ч</strong> активной игры</p><p>{tierHighlights[t.id]}</p>
          <div className="LagoonStore__cardActions"><button className="primary" disabled={pending || lower || data.balance < cost} onClick={() => onConfirm(t)}>
            {lower ? 'Активен старший LC-уровень' : data.passTier === t.id ? 'Продлить на 30 дней' : upgrade ? 'Повысить уровень' : 'Купить за LC'}
          </button></div>
          {!lower && data.balance < cost && <small>Не хватает {formatCoins(cost - data.balance)} LC</small>}
        </article>;
      })}
    </div>

    <section className="LagoonSubscription__section">
      <h2>Сравнение уровней</h2>
      <div className="LagoonSubscription__table" tabIndex={0} role="region" aria-label="Сравнение уровней">
        <table><thead><tr><th scope="col">Возможность</th>{tiers.map(t =>
          <th key={t.id} scope="col" style={tierStyle(t.id)} data-active={t.id === active.id}>
            {t.name}{t.id === active.id && <small>Ваш уровень</small>}
          </th>)}</tr></thead>
          <tbody>{features.map(([label, value]) => <tr key={label}><th scope="row">{label}</th>
            {tiers.map(t => <td key={t.id} data-active={t.id === active.id}>{value(t)}</td>)}</tr>)}</tbody>
        </table>
      </div>
    </section>

    <section className="LagoonSubscription__section" style={tierStyle(trial.id)}>
      <h2>Примерка преимуществ</h2>
      <div className="LagoonSubscription__choices" role="group" aria-label="Уровень для примерки">
        {tiers.map(t => <button key={t.id} aria-pressed={t.id === trial.id} onClick={() => setSelected(t.id)} style={tierStyle(t.id)}>{t.name}</button>)}
      </div>
      <div className="LagoonSubscription__samples">
        <div>
          <h3>OOC и речь</h3>
          <div className="LagoonSubscription__swatches" role="group" aria-label="Пробный цвет ника">
            {accent.slice(1).map(value => <button key={value} aria-label={'Цвет ' + value} aria-pressed={color === value}
              disabled={trial.id < 1} style={{ backgroundColor: value }} onClick={() => setColor(value)} />)}
          </div>
          <p className="LagoonStore__sample"><strong style={{ color: trial.id >= 1 ? color : undefined }}>OOC · {data.playerName || 'Ваш ник'}</strong> говорит: Всем привет!</p>
          <div className="LagoonSubscription__choices" role="group" aria-label="Стиль реплики">
            {Object.keys(bubbleColors).map(style => <button key={style} disabled={trial.id < 2}
              aria-pressed={style === (trial.id < 2 ? 'Обычная' : bubble)}
              onClick={() => setBubble(style)}>{style}</button>)}
          </div>
          <p className="LagoonSubscription__bubble" style={{ backgroundColor: bubbleColors[trial.id < 2 ? 'Обычная' : bubble] }}>Встречаемся в холле.</p>
          <h3>Профиль Twinker</h3>
          <div style={{ display: 'flex', alignItems: 'center', gap: 14, padding: 14, borderRadius: 8,
            background: profile && trial.id >= 2 ? '#292039' : '#183541' }}>
            <div className="LagoonSubscription__portrait" style={{ borderRadius: '50%', overflow: 'hidden',
              boxShadow: !profile || trial.id < 2 ? 'none' : trial.id >= 3 ? '0 0 0 2px #f4a8cc, 0 0 0 4px #a294eb' : '0 0 0 2px #6be4bf' }}>
              {portraitLayers.map(layer => <img key={layer} src={layer} alt="" />)}
            </div>
            <strong style={{ color: profile && trial.id >= 1 ? '#6be4bf' : '#fff' }}>Мира · @mira</strong>
          </div>
          <button type="button" aria-pressed={profile} onClick={() => showProfile(!profile)}>
            {profile ? 'Без оформления' : 'Показать оформление уровня'}</button>
        </div>
        <div>
          <h3>Портреты и лодаут</h3>
          <div className="LagoonSubscription__illustration">
            <div className="LagoonSubscription__portrait" role="img" aria-label="Пример портрета персонажа">
              {portraitLayers.map(layer => <img key={layer} src={layer} alt="" />)}
            </div>
            <div>
              <p>{trial.activePortraits} активно · {trial.libraryPortraits} в библиотеке</p>
              <div className="LagoonSubscription__slots" aria-hidden="true">
                {Array.from({ length: trial.libraryPortraits }, (_, i) => <span key={i} data-active={i < trial.activePortraits} />)}
              </div>
            </div>
          </div>
          <div className="LagoonSubscription__illustration">
            <img className="LagoonSubscription__item" src={portableJukebox} alt="" />
            <div>
              <p>Неоновая ручная колонка <small>с уровня «Импульс»</small></p>
              <p><strong>+{trial.loadout}</strong> очков лодаута</p>
              <meter min="0" max="12" value={trial.loadout} aria-label="Дополнительные очки лодаута" />
            </div>
          </div>
        </div>
        <div>
          <h3>Доход и экономия</h3>
          <small>Без бонусов за фракцию и задания.</small>
          <label>Часов активной игры<input type="number" min="0" max="10000" value={hours} onChange={event => setHours(event.target.value)} /></label>
          <p><strong>{formatCoins(trial.rate * activeHours)} LC</strong> · без подписки {formatCoins(2 * activeHours)} LC</p>
          <label>Цена декора без скидки, LC<input type="number" min="0" max="1000000000" value={decor} onChange={event => setDecor(event.target.value)} /></label>
          <p>К оплате <strong>{formatCoins(decorPrice - saving)} LC</strong> · экономия {formatCoins(saving)} LC</p>
        </div>
      </div>
      <DesktopPreview tier={trial.id} />
    </section>

    <section className="LagoonSubscription__section LagoonSubscription__boosty">
      <div><h2>Поддержка на Boosty</h2><p className="muted">Подарок LC начисляется за подтверждённый оплаченный период Boosty. При покупке доступа за LC подарка нет.</p>
        {data.benefits && <p>Boosty подряд · {data.benefits.streak ?? 0} мес. · сейчас +{data.benefits.currentBonus ?? 0}% · при продлении +{data.benefits.nextBonus ?? 0}%</p>}
        <p>2-й месяц +10%, 3-й +20%, с 4-го +40%. После перерыва серия начинается заново. При повышении бонус действует на разницу подарков.</p></div>
      <dl>{tiers.slice(1).map(t => <div key={t.id} style={tierStyle(t.id)}><dt>{t.name}</dt><dd>{formatCoins(t.gift)} LC</dd>{data.benefits && <dd>При продлении · {formatCoins(t.gift * (100 + (data.benefits.nextBonus ?? 0)) / 100)} LC</dd>}</div>)}</dl>
      <button onClick={onBoosty}>Открыть Boosty</button>
    </section>
  </div>;
}

function DesktopPreview({ tier }) {
  const [wallpaper, setWallpaper] = useState(0);
  const [accent, setAccent] = useState(0);
  const [windowStyle, setWindowStyle] = useState(0);
  const [iconStyle, setIconStyle] = useState(0);
  const [live, setLive] = useState(false);
  const [wallpaperName, sky, water] = wallpapers[tier >= 1 ? wallpaper : 0];
  const style = tier >= 3 ? windowStyle : 0;
  const icons = tier >= 3 ? iconStyle : 0;
  const glyphs = [['◈', '▤', '◉'], ['◇', '▱', '○'], ['■', '■', '■']][icons];

  const choice = (label, options, value, update, unlocked) =>
    <label>{label}<EmbeddedSelect aria-label={label} value={unlocked ? value : 0} disabled={!unlocked} onChange={event => update(Number(event.target.value))}>
      {options.map((name, index) => <option key={name} value={index}>{name}</option>)}
    </EmbeddedSelect></label>;

  return <section className="LagoonSubscription__desktopPreview">
    <h3>Рабочий стол Lagoon OS</h3>
    <div className="LagoonSubscription__desktopControls">
      {choice('Обои', wallpapers.map(([name]) => name), wallpaper, setWallpaper, tier >= 1)}
      {choice('Акцент', desktopAccents, accent, setAccent, tier >= 1)}
      {choice('Окна', windowStyles, windowStyle, setWindowStyle, tier >= 3)}
      {choice('Значки', iconStyles, iconStyle, setIconStyle, tier >= 3)}
    </div>
    <div className="LagoonSubscription__desktop" aria-label={'Рабочий стол · ' + wallpaperName}
      data-live={tier >= 4 && live} data-window={style} data-icons={icons}
      style={{ '--desktop-sky': sky, '--desktop-water': water, '--desktop-accent': desktopAccents[tier >= 1 ? accent : 0] }}>
      <div className="LagoonSubscription__desktopIcons">{['Галерея', 'Заметки', 'Браузер'].map((app, index) =>
        <span key={app}><b aria-hidden="true">{glyphs[index]}</b> {app}</span>)}</div>
      <div className="LagoonSubscription__desktopWindow">▣ Галерея</div>
      <div className="LagoonSubscription__desktopBar"><span>Lagoon OS</span><span>14:32</span></div>
    </div>
    {tier >= 4 && <div className="LagoonSubscription__desktopControls">
      <label className="LagoonSubscription__desktopToggle"><input type="checkbox" checked={live} onChange={event => setLive(event.target.checked)} /> Живые обои</label>
      <button onClick={() => setWallpaper(value => (value + 1 + Math.floor(Math.random() * (wallpapers.length - 1))) % wallpapers.length)}>Показать случайный фон</button>
    </div>}
    <p>{tier < 1 ? 'Обои и акценты · с «Искры».' : tier >= 4 ? '5 наборов · случайный фон при входе · живые обои можно отключить.' : '1 набор оформления.'}</p>
    {tier >= 2 && <p>Личный фон · фото, картина, PNG или JPEG по правилам КПК.</p>}
    {tier === 2 && <p>Лодаут · видеокамера для фото и видео за 0 очков.</p>}
    {tier >= 3 && <p>Лодаут · одна камера за 0 очков. Видеокамера снимает фото и видео, студийная также ведёт эфиры. Штатив и ноутбук Aurora можно взять вместе с камерой за 0 очков.</p>}
  </section>;
}
