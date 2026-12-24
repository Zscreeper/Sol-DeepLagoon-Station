(() => {
  'use strict';
  const {request,node,line,input,button,select,failure,tr}=window.workshopControls;
  const swatches=Array.from({length:12},(_,i)=>[i,'◆ '+(i+1)]);
  const scenePresets = {
    '': [970, 35, 40, 750, 30, 950],
    bulletin: [35, 35, 50, 695, 80, 935],
    interview: [965, 60, 865, 720, 140, 950],
  };
  const sceneElements = ['logo', 'caption', 'ticker'];
  const elementNames = [tr('Логотип','Logo'), tr('Титр','Caption'), tr('Бегущая строка','Ticker')];

  function positions(scene) {
    if (scene.layout === 'custom') {
      const points = (scene.placement || '').split(',').map(Number);
      if (points.length === 6 && points.every(point => Number.isInteger(point) && point >= 0 && point <= 1000)) return points;
    }
    return [...(scenePresets[scene.layout] || scenePresets[''])];
  }

  function place(element, points, index) {
    element.style.setProperty('--lw-pos-x', points[index * 2] / 10 + '%');
    element.style.setProperty('--lw-pos-y', points[index * 2 + 1] / 10 + '%');
  }

  function renderScene(surface, scene, preview, channelLogo) {
    const points = positions(scene);
    surface.replaceChildren();
    surface.dataset.swatch = scene.color;
    surface.dataset.layout = scene.layout || '';
    surface.classList.toggle('lw-intermission', scene.kind !== 'live');
    if (scene.kind !== 'live') {
      const names = { soon: tr('Скоро начнём','Starting soon'), break: tr('Перерыв','Intermission'), ad: tr('Реклама','Advertising') };
      node(surface,'span','lw-scene-state',names[scene.kind]);
    }
    node(surface,'span','lw-time');
    return sceneElements.map((part, i) => {
      if (!preview && !scene[part] && !(part === 'logo' && scene.logo_channel)) return null;
      const element = node(surface,'div','lw-scene-element lw-scene-'+part);
      place(element, points, i);
      if (part === 'logo' && scene.logo_channel) {
        if (channelLogo) channelLogo(element, scene.logo_channel);
        else node(element,'span','lw-logo-preview','◈').title = tr('Изображение канала','Channel image');
      }
      const text = scene[part] || (preview && !(part === 'logo' && scene.logo_channel) ? elementNames[i] : '');
      if (text) node(element,'span',part==='ticker' && !preview ? 'lw-ticker-text' : '',text);
      return element;
    });
  }
  const edit = async (parent,navigate,category=0,list=0) => {
    const panel=node(parent,'div','lw-studio');
    const info=node(panel,'p','lw-status','…');
    const send=async(a,fields={})=>{
      const response=await request(a,{category,...fields});
      if(!panel.isConnected)return null;
      info.textContent=response.ok?'':failure(response.error);
      return response.ok?response:null;
    };
    const load=async(action,fields={})=>{
      const data=await send(action,fields);if(!data)return;
      if(action==='tube_playlist'&&fields.id)list=0;
      if(action==='tube_item')list=fields.before;
      draw(data);
    };
    const section=(name)=>{
      const s=node(panel,'section','lw-card');node(s,'h3','',name);return s;
    };
    function audience(card) {
      const row = line(card);
      const period = select(row, [[7,tr('7 дней','7 days')],[30,tr('30 дней','30 days')],[90,tr('90 дней','90 days')]],30);
      period.setAttribute('aria-label',tr('Период','Period'));
      const chart = node(card,'div','lw-audience');
      const dayLabel = day => new Date(day*86400000).toISOString().slice(5,10).split('-').reverse().join('.');
      const action = button(row,tr('Динамика канала','Channel trends'),async () => {
        const days = +period.value;
        const result = await send('tube_audience',{period:days});
        if (!chart.isConnected || days !== +period.value) return;
        chart.replaceChildren();
        if (!result) return;
        const counts = new Map(result.days.map(x=>[x.day,x.views]));
        const total = result.days.reduce((sum,x)=>sum+x.views,0);
        const peak = Math.max(1,...counts.values());
        const start = Math.max(result.today-days+1,result.first);
        node(chart,'strong','',tr('Новые просмотры · ','New views · ')+total+
          tr('     Подписчики сейчас · ','     Current subscribers · ')+result.subscribers);
        const label = node(chart,'small','',tr('Первый подтверждённый просмотр каждого ролика за всё время. Дни по UTC.',
          'Only the first confirmed view of each video per viewer counts. Days use UTC.'));
        if (start > result.today-days+1) label.textContent += tr(' Учёт с ',' Tracking since ')+dayLabel(start)+'.';
        if (!total) return;
        const bars = node(chart,'div','lw-audience-bars');
        const detail = node(chart,'small');
        for (let day=start; day<=result.today; day++) {
          const n = counts.get(day)||0;
          const bar = node(bars,'div');
          bar.title = dayLabel(day)+' · '+n+tr(' просм.',' views');
          bar.onmouseenter = () => detail.textContent=bar.title;
          node(bar,'i').style.height = Math.max(2,Math.round(100*n/peak))+'%';
        }
        const range = dayLabel(start)+' – '+dayLabel(result.today)+tr('  ·  Пик за день ','  ·  Daily peak ')+peak;
        detail.textContent=range;
        bars.onmouseleave=()=>detail.textContent=range;
        node(chart,'b','',tr('Лидеры периода','Top videos this period'));
        for (const video of result.leaders) {
          const r = line(chart);
          if (navigate) button(r,video.title,()=>navigate({view:'watch',id:video.id}));
          else node(r,'span','',video.title);
          node(r,'strong','',video.views);
        }
      });
      period.onchange=()=>{chart.replaceChildren();if (!action.disabled) action.click();};
    }

    function draw(d){
      panel.replaceChildren(info);
      const c=section('DeepTube • '+tr('Управление каналом','Channel controls'));
      if(d.channels.length){
        const ch=select(c,[[0,tr('Мой канал','My channel')],...d.channels.filter(x=>x.id!==d.self).map(x=>[x.id,'@'+x.name])],category);
        ch.onchange=()=>{category=+ch.value;load('tube_studio');};
      }
      if(d.level>=1){
        const r=line(c);node(r,'span','',tr('Цвет канала','Channel colour'));
        const color=select(r,swatches,d.style);const sw=node(r,'i','lw-chip');
        color.setAttribute('aria-label',tr('Цвет канала','Channel colour'));
        color.onchange=()=>sw.dataset.swatch=color.value;color.onchange();
        const themeOptions=[['',tr('Основной','Basic')],['frame',tr('Рамка','Framed')],['signal',tr('Сигнал','Signal')]];
        if(d.level>=3)themeOptions.push(['marquee',tr('Витрина','Marquee')]);
        const theme=d.level>=2?select(r,themeOptions,d.design?.theme||''):null;
        theme?.setAttribute('aria-label',tr('Шаблон канала','Channel template'));
        const secondary=d.level>=3?select(r,swatches,d.design?.secondary||0):null;
        secondary?.setAttribute('aria-label',tr('Второй цвет канала','Secondary channel colour'));
        const motion=d.level>=3?node(node(r,'label','',tr('Анимация канала','Channel animation')),'input'):null;
        if(motion){motion.type='checkbox';motion.checked=d.design?.motion??true;}
        button(r,tr('Сохранить','Save'),()=>load('tube_style',{slot:+color.value,...(theme ? {
          target:'design',kind:theme.value,offset:Number(secondary?.value||0),enabled:!!motion?.checked,
        }: {})}));
      }
      if(d.level===4&&d.self===d.id){
        const r=line(c),team=select(r,[[0,tr('Только я','Only me')],...d.teams.map(x=>[x.id,x.name])],d.team);
        button(r,tr('Доверить студию редакторам','Share studio with editors'),()=>load('tube_team',{id:+team.value}));
      }
      if(d.live)node(c,'p','',tr('В эфире · зрителей сейчас ','Live · current viewers ')+d.viewers);
      if(d.level>=2){
        const scene=section(tr('Оформление эфира','Scenes and overlays'));
        const choose=select(scene,Array.from({length:d.sceneLimit},(_,i)=>[i,(i+1)+' · '+(d.scenes.find(s=>s.slot===i)?.name||tr('Новая сцена','New scene'))]),Math.min(d.sceneLimit-1,d.active));
        const title=input(scene,tr('Название сцены','Name'),'',44);
        const row=line(scene);
        const kind=select(row,[['live',tr('В эфире','On air')],['soon',tr('Скоро начнём','Starting soon')],['break',tr('Перерыв','Intermission')],['ad',tr('Реклама','Advertising')]]);
        const color=select(row,swatches);const transition=select(row,[['cut',tr('Срез','Cut')],['fade',tr('Затухание','Fade')],['slide',tr('Сдвиг','Slide')]]);
        const logo=input(scene,tr('Логотип · текст','Text logo'),'',32);
        const avatarLogo=node(node(scene,'label','',tr('Аватар канала в логотипе','Use channel avatar as logo')),'input');
        avatarLogo.type='checkbox';
        avatarLogo.disabled=!d.avatar;
        const caption=input(scene,tr('Титр или имя ведущего','Caption or presenter'),'',90);
        const ticker=input(scene,tr('Бегущая строка','Ticker'),'',160);
        const modes=[['',tr('Основной','Standard')],['bulletin',tr('Бюллетень','Bulletin')],['interview',tr('Интервью','Interview')]];
        if(d.level>=3)modes.push(['custom',tr('Свободное размещение','Free placement')]);
        const layout=select(scene,modes);
        layout.setAttribute('aria-label',tr('Размещение оверлеев','Overlay layout'));
        const preview=node(scene,'div','lw-scene lw-scene-layout');
        const coordinates=node(scene,'div','lw-scene-coordinates');
        const axes = d.level >= 3 ? elementNames.map((name,i) => {
          const controls = line(coordinates);
          node(controls,'span','',name);
          return ['X','Y'].map((axis,j) => {
            const control = node(node(controls,'label','',axis),'input');
            control.type = 'range';
            control.min = '0';
            control.max = '1000';
            control.setAttribute('aria-label',name+' '+axis);
            control.addEventListener('input',()=>{
              customPoints[i*2+j]=Number(control.value);
              const element=preview.querySelector('.lw-scene-'+sceneElements[i]);
              if(element)place(element,customPoints,i);
            });
            return control;
          });
        }):[];
        let customPoints=[...scenePresets['']];
        function alignInputs(i) {
          for(let axis=0;axis<2;axis++)axes[i][axis].value=String(customPoints[i*2+axis]);
        }
        function draggable(element,i) {
          let drag;
          element.addEventListener('pointerdown',event=>{
            if(event.button!==0)return;
            const bounds=element.getBoundingClientRect();
            const frame=preview.getBoundingClientRect();
            drag={id:event.pointerId,x:event.clientX-bounds.left,y:event.clientY-bounds.top,
              frame,width:frame.width-bounds.width,height:frame.height-bounds.height};
            element.setPointerCapture(event.pointerId);
          });
          element.addEventListener('pointermove',event=>{
            if(drag?.id!==event.pointerId)return;
            const normalize=(delta,max)=>Math.round(1000*Math.max(0,Math.min(1,delta/Math.max(1,max))));
            customPoints[i*2]=normalize(event.clientX-drag.frame.left-drag.x,drag.width);
            customPoints[i*2+1]=normalize(event.clientY-drag.frame.top-drag.y,drag.height);
            place(element,customPoints,i);
            alignInputs(i);
          });
          element.addEventListener('lostpointercapture',()=>{drag=undefined;});
        }
        function update(){
          const custom=layout.value==='custom';
          coordinates.hidden=!custom;
          preview.classList.toggle('lw-draggable',custom);
          const elements=renderScene(preview,{logo:logo.value,caption:caption.value,ticker:ticker.value,kind:kind.value,color:color.value,
            layout:layout.value,placement:customPoints.join(','),logo_channel:avatarLogo.checked?d.id:0},true);
          if(custom)elements.forEach((element,i)=>{alignInputs(i);draggable(element,i);});
        }
        choose.onchange=()=>{
          const s=d.scenes.find(s=>s.slot===+choose.value);
          title.value=s?.name||'';kind.value=s?.kind||'live';color.value=s?.color||0;transition.value=s?.transition||'fade';
          logo.value=s?.logo||'';caption.value=s?.caption||'';ticker.value=s?.ticker||'';
          layout.value=s?.layout||'';customPoints=positions(s||{});avatarLogo.checked=!!s?.avatar_logo;update();
        };
        choose.onchange();
        for(const n of [logo,caption,ticker,color,kind,layout,avatarLogo])n.oninput=update;
        const r=line(scene);
        button(r,tr('Сохранить','Save'),()=>load('tube_scene',{slot:+choose.value,title:title.value,kind:kind.value,
          display:logo.value,text:caption.value,bio:ticker.value,offset:+color.value,target:transition.value,
          address:layout.value,query:layout.value==='custom'?customPoints.join(','):'',enabled:avatarLogo.checked}));
        const minutes=input(r,tr('Отсчёт, мин','Countdown, min'),'',2);minutes.type='number';minutes.min='0';minutes.max='60';
        button(r,tr('Включить сохранённую сцену','Activate saved scene'),()=>load('tube_air',{slot:+choose.value,minutes:+minutes.value}),true);
        if(d.live){
          const q=line(scene),question=input(q,tr('Вопрос зрителям','Ask the audience'),'',128);
          button(q,tr('Начать опрос','Ask'),()=>load('tube_poll',{id:d.live,title:question.value}));
          button(q,tr('Завершить','End poll'),()=>load('tube_poll',{id:d.live,title:''}));
        }
        if(d.level===4&&d.id===d.self){
          const cams=section(tr('Источники','Sources'));
          node(cams,'p','',tr('Примените камеру к этому компьютеру, назначьте ей номер, установите на штатив и сохраните кадр. Повторите для каждой камеры перед эфиром.','Use each camera on this computer, assign a slot, mount it and save the frame before going live.'));
          const r=line(cams),slot=select(r,Array.from({length:10},(_,i)=>[i,'CAM '+(i+1)]));
          const msg=node(cams,'p');
          const act=async(action,enabled)=>{
            const res=await send(action,{slot:+slot.value,enabled});if(res)msg.textContent=tr('Подключены · ','Linked · ')+res.slots.map(x=>x+1).join(', ');
          };
          button(r,tr('Назначить','Assign'),()=>act('tube_bind',true));
          button(r,tr('Убрать','Clear'),()=>act('tube_bind',false));
          button(r,tr('Переключить','Switch'),()=>act('tube_switch',true),true);
        }
      }
      const pl=section(tr('Мои плейлисты','My playlists'));
      const r=line(pl),title=input(r,tr('Название плейлиста','Playlist name'),'',60);
      button(r,tr('Создать','Create'),()=>load('tube_playlist',{title:title.value}));
      for(const row of d.lists){
        const x=line(pl);
        button(x,row.title,()=>{list=row.id;load('tube_studio',{before:list});},list===row.id);
        button(x,tr('Удалить','Delete'),()=>load('tube_playlist',{id:row.id}));
      }
      for(const v of d.tracks){
        const x=line(pl);
        if(navigate)button(x,v.title,()=>navigate({view:'watch',id:v.id}));else node(x,'span','',v.title);
        button(x,'−',()=>load('tube_item',{id:v.id,before:list,enabled:false}));
      }
      if(d.stats){
        const chart=section(tr('Аудитория · последние ролики','Audience · recent videos'));
        if (d.level >= 3) audience(chart);
        if (!d.stats.length) node(chart,'small','',tr('Здесь появятся данные опубликованных роликов.','Publish a video to see its statistics.'));
        for(const item of d.stats){
          const r=line(chart);
          if(navigate)button(r,item.title,()=>navigate({view:'watch',id:item.id}));
          else node(r,'span','',item.title);
          node(r,'b','',item.views+tr(' просм.',' views'));
          if (item.likes >= 0) node(r,'small','',tr('За ','Likes ')+item.likes+tr(' · Против ',' · Dislikes ')+item.dislikes+
            tr(' · Комментарии ',' · Comments ')+item.comments);
        }
      }
    }
    await load('tube_studio',{before:list});
  };
  function overlay(frame,video,logged,art){
    const layer=node(frame,'div','lw-overlay lw-scene-layout');layer.hidden=true;
    const discussion=node(frame.parentElement,'aside','lw-poll');let stamp='',deadline=0;
    async function refresh(){
      if(!frame.isConnected)return;
      if(!document.hidden && frame.getClientRects().length){
        const r=await request('tube_view',{id:video.id});if(!frame.isConnected)return;
        if(!r.ok || !r.scene){
          stamp='';layer.hidden=true;layer.replaceChildren();art?.prune();
        }
        if(!r.ok){discussion.replaceChildren();}
        else {
          const s=r.scene;layer.hidden=!s;
          if(s){
            const next=JSON.stringify({...s,countdown:0});
            if(next!==stamp){
              stamp=next;
              renderScene(layer,s,false,art?.logo);art?.prune();
              if(s.transition!=='cut' && layer.animate && !matchMedia('(prefers-reduced-motion: reduce)').matches)
                layer.animate(s.transition==='fade'?[{opacity:0},{opacity:1}]:[{transform:'translateX(-20%)'},{transform:'translateX(0)'}],{duration:380});
            }
            deadline=Date.now()+s.countdown*1000;
          }
          discussion.replaceChildren();
          if(r.poll){
            const q=r.poll;node(discussion,'b','',q.title);
            for(const enabled of [true,false]){
              const option=button(discussion,(enabled?tr('Да','Yes')+' · '+q.yes:tr('Нет','No')+' · '+q.no),async()=>{
                const result=await request('tube_vote',{id:video.id,before:q.id,enabled});
                if(!result.ok)discussion.textContent=failure(result.error);
              });option.disabled=!logged;
            }
          }
        }
      }
      if(video.live&&frame.isConnected)setTimeout(refresh,5000);
    }
    function tick(){
      if(!frame.isConnected)return;
      const left=Math.max(0,Math.ceil((deadline-Date.now())/1000)),t=layer.querySelector('.lw-time');
      if(t)t.textContent=left?Math.floor(left/60)+':'+String(left%60).padStart(2,'0'):'';
      if(video.live)setTimeout(tick,1000);
    }
    setTimeout(refresh,50);if(video.live)setTimeout(tick,750);
  }
  function save(parent,id){
    const lineEl=line(parent);let ready=false;
    const add=button(lineEl,tr('В плейлист','Add to playlist'),async()=>{
      if(ready)return;
      const result=await request('tube_studio');
      if(!result.ok||!result.lists.length){add.textContent=tr('Создайте плейлист в студии','Create a playlist in Studio');return;}
      ready=true;add.remove();
      const sel=select(lineEl,result.lists.map(l=>[l.id,l.title]));
      button(lineEl,tr('Добавить','Add'),async b=>{
        const reply=await request('tube_item',{id,before:+sel.value,enabled:true});
        b.textContent=reply.ok?'✓':failure(reply.error);
      });
    });
  }
  window.lagoonStudio={edit,overlay,save};
})();
