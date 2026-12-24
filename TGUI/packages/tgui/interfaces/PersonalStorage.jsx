import { useEffect, useState } from 'react';
import { useBackend } from '../backend';
import { TintedSprite } from '../components/PlayerTheme';
import { EmbeddedSelect } from '../components/EmbeddedSelect';
import './PersonalStorage.scss';

const Sprite = ({ item }) => <span className="dl-storage__icon" aria-hidden="true">{(item.layers || []).map((layer, index) =>
  (layer.color || '#ffffff').toLowerCase() === '#ffffff'
    ? <img key={index} src={layer.url} alt="" draggable={false} />
    : <TintedSprite key={index} image={layer.url} color={layer.color} />)}</span>;

export const PersonalStorage = () => {
  const { data, act } = useBackend();
  const t = data.labels || {}, items = data.items || [];
  const [layout, setLayout] = useState('list');
  const [query, setQuery] = useState(data.search || '');
  const [filter, setFilter] = useState(data.filter || 'all');
  const [active, setActive] = useState(null);
  const [selection, setSelection] = useState([]);
  const [help, setHelp] = useState(false);
  const [expand, setExpand] = useState(false);
  const [pending, setPending] = useState(false);
  const disabled = !data.available || data.busy || pending;
  const selected = items.find(item => item.id === active) || items[0];
  const checked = selection.filter(id => items.some(item => item.id === id && !item.busy));
  const ids = items.filter(item => !item.busy).map(item => item.id);
  const all = !!ids.length && ids.every(id => checked.includes(id));
  // Search covers the complete server catalog, rather than only the current page.
  useEffect(() => {
    if (query === (data.search || '') && filter === (data.filter || 'all')) return undefined;
    const timer = setTimeout(() => { setSelection([]); act('refresh', { page: 0, search: query, filter }); }, 300);
    return () => clearTimeout(timer);
  }, [query, data.search, filter, data.filter]);
  useEffect(() => { setPending(false); }, [data]);
  const send = (action, payload = {}) => { setPending(true); act(action, payload); };
  const page = value => { setSelection([]); act('refresh', { page: value, search: query, filter }); };
  const toggle = id => setSelection(current => current.includes(id) ? current.filter(value => value !== id) : [...current, id]);
  return <div className="dl-storage">
    <header className="dl-storage__overview"><div className="dl-storage__capacity"><strong>{t.capacity}: {data.count || 0} / {data.capacity || 100}</strong>
      <progress aria-label={t.capacity} value={data.count || 0} max={data.capacity || 100} /></div>
      <button disabled={disabled} onClick={() => setExpand(!expand)}>{t.expand}</button><button aria-expanded={help} onClick={() => setHelp(!help)}>{t.help}</button></header>
    {expand && <div className="dl-storage__notice"><span>{t['expand-confirm']}</span><button disabled={disabled} onClick={() => { setExpand(false); send('expand', { token: data.expandToken }); }}>{t.confirm}</button><button onClick={() => setExpand(false)}>{t.cancel}</button></div>}
    {help && <div className="dl-storage__notice"><p>{t.description}</p><p>{t['deposit-help']}</p></div>}
    <div className="dl-storage__toolbar"><input aria-label={t.search} placeholder={t.search} value={query} maxLength={100} onChange={event => setQuery(event.target.value)} />
      <EmbeddedSelect aria-label={t.category} value={filter} onChange={event => setFilter(event.target.value)}>{['all', 'container', 'gear', 'material', 'equipment'].map(value => <option key={value} value={value}>{t[`category-${value}`]}</option>)}</EmbeddedSelect>
      <div className="dl-storage__switch"><button aria-pressed={layout === 'list'} onClick={() => setLayout('list')}>{t.list}</button><button aria-pressed={layout === 'grid'} onClick={() => setLayout('grid')}>{t.grid}</button></div>
      <button disabled={pending} onClick={() => page(data.page || 0)}>{t.refresh}</button></div>
    {data.magnetAvailable && <div className="dl-storage__magnet"><label><input type="checkbox" checked={!!data.magnetEnabled} disabled={!data.available || pending} onChange={() => send('magnet')} /> {t.magnet}</label><small>{t['magnet-help']}</small></div>}
    <div className="dl-storage__workspace"><section className="dl-storage__inventory">
      <div className="dl-storage__list-heading"><label><input type="checkbox" aria-label={t['select-all']} checked={all} disabled={disabled || !ids.length} onChange={() => setSelection(all ? [] : ids)} /> {t['select-all']}</label><small>{t.matches}: {data.matches || 0}</small></div>
      <div className={`dl-storage__items ${layout === 'grid' ? 'dl-storage__items--grid' : ''}`}>
        {items.map(item => <div key={item.id} className={`dl-storage__item ${selected?.id === item.id ? 'dl-storage__item--active' : ''}`}>
          <input type="checkbox" aria-label={`${t['select-item']}: ${item.name}`} checked={checked.includes(item.id)} disabled={disabled || item.busy} onChange={() => toggle(item.id)} />
          <button className="dl-storage__inspect" aria-pressed={selected?.id === item.id} onClick={() => setActive(item.id)}><Sprite item={item} /><span><strong>{item.name}</strong><small>×{item.quantity}{item.busy ? ` · ${t.working}` : ''}</small></span></button>
        </div>)}
        {!items.length && <p className="dl-storage__empty">{t.empty}</p>}
      </div>
      <nav className="dl-storage__pages"><button disabled={disabled || !data.page} onClick={() => page(data.page - 1)}>{t.previous}</button><span>{(data.page || 0) + 1} / {data.pages || 1}</span><button disabled={disabled || data.page + 1 >= data.pages} onClick={() => page(data.page + 1)}>{t.next}</button></nav>
    </section><aside className="dl-storage__details">{selected ? <>
      <div className="dl-storage__detail-heading"><Sprite item={selected} /><h3>{selected.name}</h3></div>
      <small>×{selected.quantity}</small><h4>{t.contents}</h4>
      {!selected.contentsKnown ? <p className="dl-storage__muted">{t['contents-unknown']}</p> : selected.contents?.length ? <ul>{selected.contents.map((entry, index) => <li key={index}><span>{entry.name}</span><small>×{entry.quantity}</small></li>)}</ul> : <p className="dl-storage__muted">{t['contents-empty']}</p>}
      {!!selected.contents?.length && <p className="dl-storage__notice">{t['whole-container']}</p>}
      <button className="dl-storage__primary" disabled={disabled || selected.busy} onClick={() => send('withdraw', { id: selected.id })}>{t.withdraw}</button>
    </> : <p className="dl-storage__muted">{t['choose-item']}</p>}</aside></div>
    <footer><span>{t.selected}: {checked.length}<small>{t.delivery}</small></span><div className="dl-storage__actions">{!!checked.length && <button onClick={() => setSelection([])}>{t.clear}</button>}<button className="dl-storage__primary" disabled={disabled || !checked.length} onClick={() => { send('withdrawSelected', { ids: checked.join(',') }); setSelection([]); }}>{t['withdraw-selected']}</button></div></footer>
    <div className="dl-storage__status" role="status">{data.busy || pending ? t.working : data.message || t.ready}</div>
  </div>;
};
