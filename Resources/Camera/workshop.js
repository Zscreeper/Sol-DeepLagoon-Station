(() => {
  'use strict';
  // This bridge is private to the trusted OS. Guest code runs in the isolated QuickJS worker.
  const pending = new Map();
  function request(action, fields = {}) {
    if (window.lagoonBrowser?.online === false) return Promise.resolve({ok:false,error:'offline'});
    if (pending.size >= 3) return Promise.resolve({ok:false,error:'busy'});
    const sites = window.lagoonSites;
    const id = sites.guestRequest();
    const sink = document.createElement('iframe');
    sink.hidden = true;
    sink.className = 'ls-bridge';
    document.body.appendChild(sink);
    return new Promise(resolve => {
      const timer = setTimeout(() => request.receive(id,{ok:false,error:'offline'}),15000);
      pending.set(id, response => { clearTimeout(timer); sink.remove(); resolve(response); });
      sink.src = 'web-site.' + sites.encode({...fields,request:id,site:20,action});
    });
  }
  request.receive = (id,result) => {
    const complete = pending.get(id);
    if (!complete) return false;
    pending.delete(id);
    complete(result);
    return true;
  };
  window.lagoonPlus = request;
  const ru = () => !document.documentElement.lang.startsWith('en');
  const tr = (r,e) => ru()?r:e;
  const names = ['abyss','neon','polar','gold','orbit','coral','dusk','mint','azure','dawn','ice','ember'];
  const colors = ['#3699b8','#d06dfa','#6cdadb','#fbd174','#8572ea','#f78e81','#b38592','#56e2aa','#80aeff','#fdac67','#afd6e4','#fb685b'];
  const titles = ['Глубины Европы','Неоновый Гонконг','Полярная станция','Золотой век','Орбита','Коралловый риф','Сумерки','Мята','Лазурь','Рассвет','Льды','Янтарь'];
  const themeName = value => ru() ? titles[names.indexOf(value)] || value : value;
  const pageTemplates = [
    ['Визитка','Profile','Обо мне|Контакты','About me|Contact','#71e7d8','#10232e'],
    ['Меню','Menu','Основные блюда|Напитки|Заказы','Main courses|Drinks|Orders','#f3bd72','#322415'],
    ['Портфолио','Portfolio','Работы|О фотографе|Запись на съёмку','Selected work|About the photographer|Book a session','#a4baff','#101833'],
    ['Компания','Company','О компании|Услуги|Контакты','About the company|Services|Contact','#f588ab','#281d32'],
    ['Афиша','Poster','Программа|Дата и место|Участие','Program|When and where|Attendance','#95df77','#132e29'],
    ['Выставка','Exhibit','Экспозиция|Участники|Для посетителей','Exhibition|Artists|Visitor information','#fef4bd','#282522'],
    ['Фракция','Faction','Цели|Состав|Вступление','Goals|Members|Joining','#70d4ee','#102c36'],
    ['Биография','Biography','Происхождение|Биография|Достижения','Origins|Biography|Achievements','#ffc2a3','#3a242c'],
    ['Музыкальная группа','Band','Музыка|Выступления|Состав','Music|Performances|Line-up','#ffc0ec','#311d37'],
    ['Свадьба','Wedding','Приглашение|Дата и место|Подтверждение участия','Invitation|When and where|RSVP','#e2c9ff','#2c2440'],
    ['Каталог','Catalog','Товары|Цены|Заказ','Items|Prices|How to order','#fbcf81','#342b20'],
    ['Портал сообщества','Community hub','О сообществе|Каналы|Проекты|Присоединиться','About|Channels|Projects|Join us','#87e6bf','#15332b'],
    ['Доска объявлений','Community notices','Новости коллектива|Объявления|Связаться с редакцией','Community news|Notices|Contact the editors','#c5caff','#202547'],
  ];
  const skuName = key => ru() ? ({photo:'Печать снимка', poster:'Постер', wallpaper:'Обои',theme:'Тема',camera:'Корпус камеры',laptop:'Крышка ноутбука',interior:'Интерьер',archive:'Вся коллекция',domain:'Короткий адрес · 30 дней',slot:'Ещё один сайт · 30 дней',shuttle:'Шаттл',pda:'КПК'})[key] || key : key;
  const node=(p,t,c='',val='')=>{const n=document.createElement(t);if(c)n.className=c;n.textContent=val;p.appendChild(n);return n;};
  const line = p=>node(p,'div','lw-line');
  const button=(p,label,fn,primary=false)=>{
    const b=node(p,'button',primary?'lw-primary':'',label); b.type='button';
    b.onclick=async()=>{if(b.disabled)return;b.disabled=true;try{await fn(b);}finally{b.disabled=false;}};return b;
  };
  const input=(p,placeholder,value='',limit=64)=>{
    const n=node(p,'input');n.placeholder=placeholder;n.setAttribute('aria-label',placeholder);n.value=value;n.maxLength=limit;return n;
  };
  const select=(p,items,selected)=>{
    const n=node(p,'select');
    for(const [key,value] of items){const option=node(n,'option','',value);option.value=key;}
    if(selected!=null)n.value=selected;return n;
  };
  const uid=()=>Array.from(crypto.getRandomValues(new Uint8Array(16)),v=>v.toString(16).padStart(2,'0')).join('');
  const failure=err=>({
    not_ready:tr('Держите устройство в активной руке или проверьте подключение.','Hold the device in your active hand or check its connection.'),
    conflict:tr('Данные изменились или это имя уже занято.','Data changed or name already in use.'),
    forbidden:tr('Недоступно для этого профиля.','Unavailable for this profile.'),
    account_not_found:tr('Адресат не найден.','Recipient not found.'),
    offline:tr('Нет сети. Проверьте подключение.','Offline. Check your connection.'),
    balance:tr('Недостаточно LC.','Not enough LC.'),
    blocked:tr('Доступ ограничен модератором.','Restricted by moderation.'),
    extra_quota:tr('Хранилище заполнено. Освободите место.','Storage full. Free up some space.'),
    guest_quota:tr('Нет места для новой версии.','Storage is full.'),
    busy:tr('Система занята. Повторите позже.','Busy, try again later.')
  })[err] || tr('Проверьте поля и доступные лимиты.','Check your entries and limits.');
  const standardGlyphs = new WeakMap();
  window.lagoonGlyph = glyph => {
    const rows = window.lagoonDesign?.icons || [];
    const pixels = rows.find(row=>row.app===glyph.dataset.application)?.pixels;
    if (!/^[01]{144}$/.test(pixels || '')) {
      if (standardGlyphs.has(glyph)) {
        glyph.replaceChildren(standardGlyphs.get(glyph));
        standardGlyphs.delete(glyph);
      }
      return;
    }
    if (!standardGlyphs.has(glyph)) standardGlyphs.set(glyph,glyph.firstElementChild);
    const svg = document.createElementNS('http://www.w3.org/2000/svg','svg');
    svg.setAttribute('viewBox','-1 -1 14 14');
    svg.setAttribute('aria-hidden','true');
    const ink=document.createElementNS(svg.namespaceURI,'path');
    ink.style.fill='currentColor';
    ink.style.stroke='none';
    ink.setAttribute('d',Array.from(pixels,(v,i)=>v==='1'?'M'+(i%12)+' '+Math.floor(i/12)+'h1v1h-1Z':'').join(''));
    svg.append(ink);
    glyph.replaceChildren(svg);
  };
  let current;
  function mount(host, initial = 'looks') {
    const root=node(host,'section','lw');
    const header=node(root,'header','lw-head');
    node(header,'strong','','Lagoon • Workshop');
    const status=node(header,'span','lw-status');status.setAttribute('role','status');
    const nav=node(root,'nav','lw-nav');
    const body=node(root,'div','lw-body');
    let active=initial==='property'?'property':'looks',data,seq=0,dead=false;
    const tabs=[['looks',tr('Коллекции','Collections')],['design',tr('Оформление','Design')],['pages','Pages'],['clubs',tr('Организации','Organizations')],['shop',tr('Каталог','Store')],['studio','DeepTube Studio'],['property',tr('Имущество','Property')]];
    const dispose=()=>{dead=true;seq++;root.remove();};
    current={dispose,network(online){
      if(dead)return;
      ++seq;
      if(online){load(active);return;}
      nav.replaceChildren();body.replaceChildren();
      status.textContent=failure('offline');
    }};
    async function send(action,fields={}){
      status.textContent='…';
      const result=await request(action,fields);
      if(dead)return null;
      status.textContent=result.ok?'':failure(result.error);
      return result.ok?result:null;
    }
    const change=async(action,fields={})=>{const res=await send(action,fields);if(res){data=res;draw(active);}};
    const card=(title,parent=body)=>{const box=node(parent,'article','lw-card');node(box,'h3','',title);return box;};
    const art=(parent,style)=>{
      const tile=node(parent,'div','lw-art');tile.dataset.swatch=String(names.indexOf(style));
      node(tile,'b','',themeName(style));return tile;
    };
    const field=(p,v)=>input(p,'@DLChat',v,33);
    const looks=()=>{
      const overview=card(tr('Коллекция месяца','Monthly collection'));
      art(overview,data.season);
      button(overview,tr('Получить коллекцию','Collect'),()=>change('collect',{target:data.season}),true);
      const months=card(tr('Стаж · ','Membership · ')+data.months+tr(' мес.',' months'));
      const milestones=[[1,'wallpaper'],[2,'frame'],[3,'theme'],[6,'laptop'],[9,'motion'],[12,'interior'],[18,'camera'],[24,'archive']];
      for(const [i,[m,key]] of milestones.entries()){
        const row=line(months);
        node(row,'span');
        row.firstChild.textContent=m+' · '+({frame:tr('Рамка','Frame'),motion:tr('Живая рамка','Motion frame')}[key]||skuName(key));
        if(m<=data.months && !['frame','motion','archive'].includes(key))button(row,tr('Применить','Apply'),()=>change('style',{kind:key,target:names[i]}));
        else node(row,'small','',m<=data.months?'✓':'—');
      }
      const items=card(tr('Мои предметы','My items'));
      node(items,'small','',tr('Для окраски возьмите устройство в активную руку. Крышку можно изменить прямо на открытом ноутбуке.','Hold the device in your active hand to colour it. You can also style the open laptop.'));
      const options=new Set();
      for(const item of data.items){
        if(!item.style){node(items,'p','',skuName(item.kind)+' · '+(item.until?new Date(item.until*1000).toLocaleDateString():item.qty));continue;}
        for(const k of item.kind==='archive'?['theme','wallpaper','camera','laptop','interior','shuttle','pda']:[item.kind])options.add(k+':'+item.style);
      }
      if(data.level>=2)for(const item of names)for(const k of ['pda','shuttle'])options.add(k+':'+item);
      if(data.gifted || data.months>=24)for(const item of names)for(const k of ['theme','wallpaper'])options.add(k+':'+item);
      for(const kind of new Set([...options].map(x=>x.split(':')[0]).concat(data.looks.map(x=>x.kind)))){
        const row=line(items);node(row,'span','',skuName(kind));
        const values=[...options].filter(x=>x.startsWith(kind+':')).map(x=>x.split(':')[1]);
        const sel=select(row,[['',tr('По умолчанию','Default')],...values.map(v=>[v,themeName(v)])],data.looks.find(x=>x.kind===kind)?.style || '');
        button(row,tr('Применить','Apply'),()=>change('style',{kind,target:sel.value}));
      }
      if(!options.size)node(items,'span','',tr('Здесь появятся полученные предметы.','Collected items will appear here.'));
      if(data.level===4){
        const gift=card(tr('Подарить оформление на 7 дней','Give 7 days of themes'));
        const row=line(gift),recipient=field(row);
        button(row,tr('Подарить','Send gift'),()=>change('gift',{target:recipient.value})).disabled=data.giftUntil>Date.now()/1000;
      }
    };
    function design(){
      const settings=data.collection||{};
      if(settings.slots){
        const themes=card(tr('Темы браузера','Browser themes'));
        const rows=settings.themes||[];
        const row=line(themes);
        const slot=select(row,Array.from({length:settings.slots},(_,i)=>[i,(i+1)+' · '+(rows.find(x=>x.slot===i)?.title||tr('Свободно','Unused'))]));
        slot.setAttribute('aria-label',tr('Набор','Slot'));
        const title=input(row,tr('Название темы','Theme name'),'',32);
        const mode=select(row,[['auto',tr('Авто','Auto')],['light',tr('Светлая','Light')],['dark',tr('Тёмная','Dark')]]);
        mode.setAttribute('aria-label',tr('Режим','Mode'));
        const color=input(row,tr('Оттенок','Tint'));
        color.type='color';
        const actions=line(themes);
        button(actions,tr('Сохранить тему','Save theme'),()=>change('browser_theme',{
          slot:+slot.value,kind:mode.value,enabled:true,title:title.value,target:color.value
        }),true);
        const remove=button(actions,tr('Удалить тему','Delete theme'),()=>change('browser_theme',{slot:+slot.value,enabled:false}));
        slot.onchange=()=>{
          const found=rows.find(x=>x.slot===+slot.value);
          title.value=found?.title||'';mode.value=found?.mode||'auto';color.value=found?.color||'#45abbf';
          remove.disabled=!found;
        };
        slot.onchange();
        node(themes,'small','',tr('Выберите сохранённую тему в меню оформления браузера.','Apply a saved theme from the browser theme menu.'));
      }
      if(data.level>=1){
        const themes=card(tr('Сайты LagoonNet','LagoonNet sites'));
        const visual=[tr('Стандарт','Standard'),tr('Северное сияние','Aurora'),tr('Закат','Sunset'),tr('Сирень','Lilac')];
        for(const [kind,label] of [['search','Lagoon Search'],['arcade',tr('Аркада','Arcade')],
            ['notice',tr('Звук уведомлений DLChat','DLChat notification sound')],
            ['tone',tr('Звуки аркады','Arcade sounds')],['rank',tr('Место в рейтинге','Leaderboard entry')]]){
          const row=line(themes);
          node(row,'span','',label);
          const choices=kind==='notice'?[visual[0],tr('Колокольчик','Chime'),tr('Двойной сигнал','Double beep'),tr('Без звука','Silent'),
            ...(data.level>=2?[tr('Сонар','Sonar'),tr('Подтверждение','Confirmation'),tr('Звонок','Bell')]:[])]:
            kind==='tone'?[visual[0],tr('Стекло','Glass'),tr('Бас','Bass'),tr('Синтезатор','Synth')]:visual;
          const slot=settings.designs?.find(d=>d.kind===kind)?.slot||0;
          const mode=select(row,choices.map((title,i)=>[i,title]),slot);
          mode.setAttribute('aria-label',label);
          if(kind==='notice')mode.addEventListener('change',()=>window.camera.playDesktopTone([3,1,2,0,4,5,6][+mode.value]));
          button(row,tr('Применить','Apply'),()=>change('site_design',{kind,slot:+mode.value}));
        }
        node(themes,'small','',tr('Цвет места виден всем в таблице рекордов.','Everyone can see your leaderboard colour.'));
      }
      if(data.level<3)return;
      const edit=card(tr('Значки приложений','Application icons'));
      const editor=line(edit);
      const canvas=node(editor,'canvas','lw-icon-grid');
      canvas.width=canvas.height=12;
      const controls=node(editor,'div','lw-icon-controls');
      const app=select(controls,Array.from(document.querySelectorAll('#shortcuts [data-open]'),b=>[b.dataset.open,b.title||b.textContent]));
      app.setAttribute('aria-label',tr('Приложение','Application'));
      const ctx=canvas.getContext('2d');
      let bits,ink;
      function paint(){
        ctx.clearRect(0,0,12,12);
        ctx.fillStyle='#92efe2';
        bits.forEach((v,i)=>{if(v==='1')ctx.fillRect(i%12,Math.floor(i/12),1,1);});
      }
      app.onchange=()=>{
        bits=Array.from(settings.icons?.find(x=>x.app===app.value)?.pixels||'0'.repeat(144));paint();
      };
      app.onchange();
      function pixel(e){
        const box=canvas.getBoundingClientRect();
        const x=Math.floor((e.clientX-box.left)*12/box.width),y=Math.floor((e.clientY-box.top)*12/box.height);
        if(x<0||x>=12||y<0||y>=12)return;
        if(e.type==='pointerdown')ink=bits[12*y+x]==='1'?'0':'1';
        bits[12*y+x]=ink;
        paint();
      }
      canvas.onpointerdown=e=>{canvas.setPointerCapture(e.pointerId);pixel(e);};
      canvas.onpointermove=e=>{if(canvas.hasPointerCapture(e.pointerId))pixel(e);};
      button(controls,tr('Сохранить значок','Save icon'),()=>change('app_icon',{kind:app.value,enabled:true,text:bits.join('')}),true);
      button(controls,tr('Очистить поле','Clear grid'),()=>{bits.fill('0');paint();});
      button(controls,tr('Стандартный значок','Reset icon'),()=>change('app_icon',{enabled:false,kind:app.value}));
      node(edit,'small','',tr('Ведите по полю, чтобы рисовать. Начните на закрашенной клетке, чтобы стирать.','Drag to draw. Start on a filled cell to erase.'));
    }
    function shop(){
      const catalog=card(tr('Мастерская оформления','Design catalogue'));
      const preview=art(catalog,data.season);
      const sel=select(catalog,names.map(k=>[k,themeName(k)]),data.season);
      sel.onchange=()=>{preview.dataset.swatch=String(names.indexOf(sel.value));preview.firstChild.textContent=themeName(sel.value);};
      for(const kind of ['wallpaper','theme','camera','laptop','interior','archive','domain','slot','photo','poster']){
        if((kind==='domain'&&data.level<4)||(kind==='slot'&&data.level<2))continue;
        const row=line(catalog),price=data.prices[kind];
        node(row,'span','',skuName(kind));
        button(row,price+' LC',async()=>{
          const target=['photo','poster','domain','slot'].includes(kind)?'':sel.value;
          const previous=data.items.find(x=>x.style===target && x.kind===kind);
          if(previous&&target){status.textContent=tr('Уже получено.','Already owned.');return;}
          const nonce=uid();
          const confirm=node(row,'span','lw-confirm');
          node(confirm,'span','',tr('Списать ','Spend ')+price+' LC?');
          const no=button(confirm,tr('Нет','No'),()=>confirm.remove());
          const yes=button(confirm,tr('Купить','Buy'),async()=>{
            no.disabled=true;
            const result=await send('buy',{kind,target,nonce,units:price});
            if(result){data=result;draw('looks');}
            else {no.disabled=false;yes.textContent=tr('Повторить','Retry');}
          },true);
          for(const old of catalog.querySelectorAll('.lw-confirm')) if(old!==confirm)old.remove();
        });
      }
    }
    const clubs=()=>{
      if(data.level===4&&!data.teams.some(x=>x.role===3)){
        const box=card(tr('Новая организация','New organization')),row=line(box),title=input(row,tr('Название','Name'),'',48);
        button(row,tr('Создать','Create'),()=>change('org_create',{title:title.value}),true);
      }
      const label=card(tr('Совместные улучшения','Community support'));
      const allocated=data.allocated??data.teams.reduce((total,org)=>total+org.boost,0);
      node(label,'p','',tr('Выделено ','Allocated ')+allocated+' / '+data.allowance+tr('. При снижении уровня действует отсрочка 7 дней.','. A downgrade has a seven-day grace period.'));
      const perks=tr(
        '2 · Цвет и баннер|5 · Реакции и стикеры|10 · Фирменные страницы и шаблоны|20 · Медиатека и расширенное оформление|30 · Эффекты и расширенная студия',
        '2 · Colour and banner|5 · Reactions and stickers|10 · Branded pages and templates|20 · Shared media library and advanced design|30 · Effects and expanded studio');
      const steps=node(label,'ul','lw-club-perks');
      for(const benefit of perks.split('|'))node(steps,'li','',benefit);
      for(const org of data.teams){
        const id=org.id,box=card(org.name+' · '+org.level);
        if(!org.role){const row=line(box);button(row,tr('Принять приглашение','Accept'),()=>change('org_accept',{id}),true);button(row,tr('Отклонить','Decline'),()=>change('org_leave',{id}));continue;}
        if(org.level)art(box,names[org.color]).firstChild.textContent=org.brand||org.name;
        const total=(data.clubSupport||[]).find(entry=>entry.club===id)?.total;
        if(total!=null)node(box,'small','',tr('Активные улучшения · ','Active boosts · ')+total);
        if(org.grace)node(box,'p','',tr('Сохранение уровня до ','Level preserved until ')+new Date(org.grace*1000).toLocaleDateString());
        const maximum=Math.max(org.boost,data.allowance-allocated+org.boost);
        const row=line(box),boost=select(row,Array.from({length:maximum+1},(_,i)=>[i,'+ '+i]),org.boost);
        boost.setAttribute('aria-label',tr('Улучшения организации','Organization boosts'));
        button(row,tr('Выделить','Allocate'),()=>change('org_boost',{id,slot:+boost.value}));
        button(row,tr('Участники','Members'),async b=>{
          const result=await send('org_members',{id});if(!result)return;
          b.remove();for(const m of result.rows)node(box,'p','',m.name+' · '+[tr('Приглашение','Invited'),tr('Участник','Member'),tr('Редактор','Editor'),tr('Владелец','Owner')][m.role]);
        });
        if(org.role>=2&&org.official!==false){
          const actions=line(box),target=field(actions);
          button(actions,tr('Пригласить','Invite'),()=>change('org_invite',{id,target:target.value}));
          if(org.role===3){
            for(const [title,action,enabled] of [[tr('В редакторы','Make editor'),'org_brand',true],[tr('В участники','Revoke editor'),'org_brand',false],[tr('Исключить','Remove'),'org_remove',false]])
              button(actions,title,()=>change(action,{id,target:target.value,enabled}));
          }
          if(org.level){
            const r=line(box),title=input(r,tr('Девиз','Tagline'),org.brand,80),color=select(r,names.map((k,i)=>[i,themeName(k)]),org.color);
            button(r,tr('Оформить','Brand'),()=>change('org_design',{id,title:title.value,slot:+color.value}));
          }
          if(org.level>=2){
            const r=line(box),emoji=input(r,tr('Эмодзи организации','Organization emoji'),'',12);
            button(r,tr('Добавить эмодзи','Add emoji'),()=>change('org_emoji',{id,title:emoji.value,enabled:true}));
          }
        }
        const emoji=(data.emoji||[]).filter(entry=>entry.club===id);
        if(emoji.length){
          const r=line(box);
          for(const {emoji:mark} of emoji){
            if(org.role>=2&&org.official!==false)
              button(r,mark+' · '+tr('Убрать','Remove'),()=>change('org_emoji',{id,title:mark,enabled:false}));
            else node(r,'span','',mark);
          }
        }
        if(org.role<3)button(box,tr('Выйти из организации','Leave organization'),()=>change('org_leave',{id}));
      }
    };
    async function pageEditor(id=0){
      const epoch=++seq;
      const saved=id?await send('page_open',{id}):{id:0,rev:0,layout:0};
      if(!saved||seq!==epoch)return;
      body.replaceChildren();
      const p=card(tr('Конструктор страниц','Page builder')),head=line(p);
      const slug=input(head,'address',saved.slug,32);slug.disabled=!!id;node(head,'small','','.sites.dl');
      const title=input(p,tr('Название','Name'),saved.title,80);
      const level=saved.ownerTier??data.level;
      const mine=saved.mine??true;
      const teams=data.teams.filter(x=>x.role>=2&&x.level>=3);
      const affiliations=[[0,tr('Личная страница','Personal page')],...teams.map(x=>[x.id,x.name])];
      if(saved.team&&!teams.some(x=>x.id===saved.team))affiliations.push([saved.team,tr('Связь приостановлена','Link suspended')]);
      const club=select(p,affiliations,saved.team??0);
      club.hidden=!!id&&!mine;
      club.setAttribute('aria-label',tr('Организация страницы','Page organization'));
      const style=select(p,[]);
      style.setAttribute('aria-label',tr('Шаблон страницы','Page template'));
      const personalLayouts=saved.layoutCount??data.pageLayouts??(level>=3?11:2);
      const sectionCount=saved.sectionCount??data.pageSections??(level>=4?20:level>=3?5:1);
      const organization=()=>teams.find(x=>x.id===Number(club.value));
      const layoutCount=()=>!id&&organization()?pageTemplates.length:personalLayouts;
      const setLayouts=selected=>{
        const allowed=layoutCount();
        style.replaceChildren();
        for(const [index,[r,e]] of pageTemplates.slice(0,allowed).entries())
          node(style,'option','',tr(r,e)).value=index;
        style.value=selected<allowed?selected:0;
      };
      setLayouts(saved.layout);
      let ink,paper,custom;
      let designer;
      if(!id?level>=3||teams.some(x=>x.level>=4):saved.custom??level>=3){
        const row=line(p),label=node(row,'label');
        designer=row;
        custom=node(label,'input');custom.type='checkbox';custom.checked=!!(saved.ink||saved.paper);
        label.append(tr(' Свои цвета',' Custom colours'));
        ink=input(row,tr('Заголовки','Headings'),saved.ink||'#71e7d8');ink.type='color';
        paper=input(row,tr('Фон','Background'),saved.paper||'#10232e');paper.type='color';
      }
      const text=node(p,'textarea');text.maxLength=8000;text.rows=9;text.value=saved.text||'';
      text.setAttribute('aria-label',tr('Текст страницы','Page text'));
      text.placeholder=tr('Текст страницы','Page text');
      const build=line(p);
      const put=value=>{
        text.setRangeText(value,text.selectionStart,text.selectionEnd,'end');
        text.focus();
        render();
      };
      button(build,tr('Заготовка из шаблона','Insert template outline'),()=>{
        const template=pageTemplates[Number(style.value)];
        const outline=tr(template[2],template[3]).split('|').map(heading=>'# '+heading+'\n').join('\n');
        if(text.value.trim())put((text.selectionStart>0?'\n':'')+outline);
        else {text.value=outline;text.focus();render();}
      });
      button(build,tr('Вставить заголовок','Insert heading'),()=>put((text.selectionStart>0?'\n':'')+'# '+tr('Заголовок','Heading')+'\n'));
      if(sectionCount>1)button(build,tr('Добавить страницу','Add section'),()=>{
        if(text.value.split('\n---\n').length>=sectionCount){status.textContent=tr('Достигнут лимит страниц.','Page limit reached.');return;}
        text.setSelectionRange(text.value.length,text.value.length);
        put('\n---\n# '+tr('Заголовок','Heading')+'\n');
      });
      const link=input(build,tr('Адрес в LagoonNet','LagoonNet address'),'',35);
      button(build,tr('Вставить ссылку','Insert link'),()=>{
        const address=link.value.trim().toLowerCase().replace(/\.sites\.dl$/,'');
        if(!/^[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?(?:\.dl)?$/.test(address)){
          status.textContent=failure('invalid');return;
        }
        put((text.selectionStart>0?'\n':'')+'@'+address+'\n');
      });
      const preview=node(p,'section','lw-preview');
      const update=()=>{preview.replaceChildren();preview.dataset.swatch=String(style.value);
        node(preview,'h2','',title.value);for(const s of text.value.split('\n'))node(preview,s.startsWith('# ')?'h3':s==='---'?'hr':'p','',s.replace(/^# /,''));};
      const render=()=>{
        update();
        const template=pageTemplates[Number(style.value)];
        const customActive=custom?.checked&&designer&&!designer.hidden;
        preview.style.backgroundColor=customActive?paper.value:template[5];
        const background=parseInt((customActive?paper.value:template[5]).slice(1),16);
        preview.style.color=((background>>16)*299+((background>>8)&255)*587+(background&255)*114)>150000?'#12222d':'#edf6f5';
        for(const h of preview.querySelectorAll('h2,h3'))h.style.color=customActive?ink.value:template[4];
        if(custom)ink.disabled=paper.disabled=!custom.checked;
      };
      const updateOrganization=()=>{
        if(designer&&!id)designer.hidden=level<3&&(organization()?.level||0)<4;
        if(!id)setLayouts(Number(style.value));
        render();
      };
      if(custom)custom.onchange=ink.oninput=paper.oninput=render;
      title.oninput=text.oninput=style.onchange=render;
      club.onchange=updateOrganization;updateOrganization();
      const row=line(p);
      button(row,tr('Сохранить черновик','Save draft'),async()=>{
        if(text.value.length>8000||new TextEncoder().encode(text.value).length>12288){status.textContent=failure('invalid');return;}
        const customActive=custom?.checked&&designer&&!designer.hidden;
        const result=await send('page_save',{id,version:saved.rev,address:slug.value,title:title.value,slot:+style.value,text:text.value,query:customActive?ink.value:'',target:customActive?paper.value:'',category:id?0:+club.value});
        if(result)await pageEditor(result.id);
      },true).disabled=saved.editable===false;
      button(row,tr('Назад','Back'),()=>load('pages'));
      if(!id)return;
      const listed=node(p,'label');const show=node(listed,'input');show.type='checkbox';show.checked=saved.listed??true;
      listed.append(tr(' Показывать в поиске',' List in search'));
      const action=async(name,extra)=>{if(await send(name,{id,version:saved.rev,...extra}))await load('pages');};
      button(p,tr('Опубликовать сохранённую версию','Publish saved version'),()=>action('page_release',{enabled:show.checked}),true).disabled=saved.editable===false;
      if(mine&&saved.published)button(p,tr('Снять публикацию','Unpublish'),()=>action('page_remove',{}));
      if(mine&&(teams.length||saved.team))button(p,tr('Сохранить привязку','Save organization link'),async()=>{
        if(await send('page_team',{id,version:saved.rev,category:+club.value})){
          await pageEditor(id);
          if(Number(club.value)>0)
            status.textContent=tr('Опубликуйте страницу, чтобы применить оформление организации.','Publish the page to apply organization branding.');
        }
      });
      if(mine&&(saved.domain||saved.alias)){
        const a=line(p),alias=input(a,'name.dl',saved.alias,32);
        alias.disabled=!saved.domain;
        if(saved.domain)button(a,tr('Назначить короткий адрес','Set short address'),()=>action('page_link',{address:alias.value.trim().replace(/\.dl$/i,'')}));
        if(saved.alias)button(a,tr('Снять короткий адрес','Release short address'),()=>action('page_link',{address:''}));
      }
      if(mine&&level>=4){
        const b=line(p),login=input(b,'@login');
        button(b,tr('Добавить редактора','Add editor'),()=>action('page_member',{target:login.value,enabled:true}));
      }
      if(mine)for(const editor of saved.editors||[]){
        const editorRow=line(p);node(editorRow,'span','','@'+editor);
        button(editorRow,tr('Отозвать доступ','Revoke access'),()=>action('page_member',{target:editor,enabled:false}));
      }
    }
    function pages(){
      const box=card(tr('Мои сайты','My sites'));
      if(data.level>=2)button(box,tr('Создать страницу','New page'),()=>pageEditor(),true);
      if(!data.pages.length)node(box,'p','',tr('Сохранённые страницы появятся здесь.','Saved pages will appear here.'));
      for(const site of data.pages){
        const row=line(box);node(row,'span','',site.title);node(row,'small','',site.slug+'.sites.dl · '+(site.published?'v'+site.published:tr('Черновик','Draft')));
        if(site.alias&&site.mine&&data.level>=4)node(row,'small','',site.alias+'.dl');
        button(row,tr('Открыть','Open'),()=>pageEditor(site.id));
      }
    }
    function draw(key){
      active=key;seq++;nav.replaceChildren();body.replaceChildren();body.scrollTop=0;
      window.lagoonCollection?.(data.collection);
      for(const [k,title] of tabs){
        if(k==='design'&&!data.collection?.slots&&data.level<3)continue;
        button(nav,title,()=>load(k),k===key);
      }
      if(key==='property'){window.lagoonProperty?.mount(body);return;}
      if(key==='studio'){window.lagoonStudio?.edit(body);return;}
      ({looks,design,shop,pages,clubs})[key]();
    }
    async function load(key){
      const epoch=++seq;
      const next=await send('home');if(!next||epoch!==seq)return;
      data=next;draw(key);
    }
    button(header,'↻',()=>load(active));
    load(active);
    return current;
  }
  window.lagoonWorkshop={mount,network(online) {
    if(!online)for(const id of Array.from(pending.keys()))request.receive(id,{ok:false,error:'offline'});
    current?.network(online);
  },dispose(){current?.dispose();current=null;}};
  window.workshopControls={request,node,line,input,button,select,failure,tr,uid};
})();
