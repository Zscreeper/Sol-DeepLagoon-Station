const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const resources = path.resolve(__dirname, '../../Resources/Camera');
const origin = 'https://workshop-test.invalid';
const home = {
  ok: true, level: 4, months: 3, allowance: 10, season: 'abyss', gifted: 0, giftUntil: 0,
  collection: {theme: -1, wallpaper: -1, slots:20, themes:[], icons:[]}, items: [], looks: [],
  teams: [{id:9,name:'Гильдия',role:3,level:3,official:true,boost:10,color:0}], pages: [],
  prices: { wallpaper: 15, theme: 30, camera: 40, laptop: 60, interior: 100,
    archive: 150, domain: 50, slot: 50, photo: 1, poster: 3 },
};
(async () => {
  const browser = await chromium.launch({channel: 'msedge', headless: true});
  const errors = [], sent = [];
  let saved, aliasActive=true;
  try {
    const page = await browser.newPage({viewport: {width: 860, height: 600}});
    page.setDefaultTimeout(5000);
    page.on('pageerror', e => errors.push(e.message));
    await page.route('**/*', async route => {
      const url = new URL(route.request().url());
      if (url.origin !== origin) { errors.push(url.origin); return route.abort(); }
      if (url.pathname.startsWith('/web-site.')) {
        const cmd = JSON.parse(Buffer.from(url.pathname.slice(10),'base64url').toString('utf8'));
        sent.push(cmd);
        assert.ok(cmd.site===19||cmd.site===20);
        assert.ok(cmd.request > 0);
        let reply = home;
        if(cmd.action==='site_design')home.collection.designs=[{kind:cmd.kind,slot:cmd.slot}];
        if(cmd.action==='browser_theme') home.collection.themes=cmd.enabled?
          [{slot:cmd.slot,mode:cmd.kind,title:cmd.title,color:cmd.target}]:[];
        if(cmd.action==='app_icon') home.collection.icons=cmd.enabled?[{app:cmd.kind,pixels:cmd.text}]:[];
        if (cmd.action === 'page_save') {
          saved = {ok:true,id:21,slug:cmd.address,text:cmd.text,title:cmd.title,rev:1,layout:cmd.slot,
            team:cmd.category,mine:true,layoutCount:13,sectionCount:20,domain:true,editors:['editor'],listed:false};
          reply = saved;
        }
        if (cmd.action === 'page_open') reply = saved;
        if (cmd.action === 'page_read') {
          assert.equal(cmd.address,'shore');
          reply = aliasActive ? {ok:true,slug:'reef'} : {ok:false};
        }
        if (cmd.action === 'open' && cmd.site === 19) {
          assert.equal(cmd.address,'reef');
          reply = {ok:false,error:'not_found'};
        }
        if (cmd.action === 'page_release') {
          assert.equal(cmd.id, 21);
          assert.equal(cmd.version, 1);
          assert.equal(cmd.enabled,false);
          home.pages.push({...saved, published: 1});
          reply = {ok: true};
        }
        if (cmd.action === 'tube_audience') {
          assert.ok([7,30,90].includes(cmd.period));
          reply = {ok:true, today:20100, first:20101-cmd.period, subscribers:17,
            days:[{day:20100,views:4},{day:20099,views:11}], leaders:[{id:7,title:'North',views:15}]};
        }
        if (cmd.action === 'tube_studio') reply = {
          ok: true, id: 1, self: 1, level: 4, active: 0, team: 0, style: 0, live: 0, sceneLimit: 10,
          channels: [], teams: [], scenes: [], lists: [], tracks: [], stats: [],
        };
        await route.fulfill({body:'1'});
        return page.evaluate(([n,result])=>window.lagoonSites.reply(n,result),[cmd.request,reply]);
      }
      if (url.pathname === '/cmd' || url.pathname.startsWith('/web-')) return route.fulfill({body:'1'});
      const file = path.join(resources,path.basename(url.pathname));
      return fs.existsSync(file) ? route.fulfill({path:file}) : route.fulfill({ status:404 });
    });
    await page.goto(origin+'/index.html');
    await page.evaluate(()=>{
      window.camera.state({
        computer:true,laptop:false,online:true,battery:100,capacity:134217728,used:0,paired:false,
        files:[],source:[],capture:0,recording:false,uploading:false,streamLinked:false,streamMounted:false,
        streamReady:false,streamTitle:'',
      });
      window.lagoonNetwork(true);
    });
    await page.locator('#shortcuts [data-open=workshop]').click();
    const root=page.locator('[data-app=workshop] .lw');
    const click=name=>root.getByRole('button',{name,exact:true}).click();
    await click('Оформление');
    await root.getByLabel('Название темы').fill('Лагуна');
    await click('Сохранить тему');
    await root.getByRole('option',{name:'1 · Лагуна'}).waitFor({state:'attached'});
    await root.getByLabel('Приложение',{exact:true}).selectOption('drive');
    await root.locator('.lw-icon-grid').click({position:{x:12,y:12}});
    await click('Сохранить значок');
    const custom=page.locator('#shortcuts .os-icon.drive svg[viewBox="-1 -1 14 14"]');
    await custom.waitFor({state:'attached'});
    assert.match(sent.find(x=>x.action==='app_icon').text,/^10{143}$/);
    await root.getByLabel('Приложение',{exact:true}).selectOption('drive');
    await click('Стандартный значок');
    await custom.waitFor({state:'detached'});
    const notice=root.getByLabel('Звук уведомлений DLChat');
    await notice.selectOption('2');
    await root.locator('.lw-line').filter({has:page.getByLabel('Звук уведомлений DLChat')}).getByRole('button',{name:'Применить'}).click();
    await page.waitForFunction(()=>window.lagoonDesign?.designs?.some(d=>d.kind==='notice'&&d.slot===2));
    const search=root.getByLabel('Lagoon Search',{exact:true});
    await search.selectOption('2');
    await root.locator('.lw-line').filter({has:page.getByLabel('Lagoon Search',{exact:true})}).getByRole('button',{name:'Применить'}).click();
    await page.waitForFunction(()=>window.lagoonDesign?.designs?.[0]?.slot===2);
    await click('Pages');
    await click('Создать страницу');
    const style=root.getByLabel('Шаблон страницы');
    assert.equal(await style.locator('option').count(),11);
    await root.getByLabel('Организация страницы').selectOption('9');
    assert.equal(await style.locator('option').count(),13);
    await style.selectOption('12');
    await click('Заготовка из шаблона');
    assert.match(await root.getByLabel('Текст страницы').inputValue(),/Новости коллектива/);
    await click('Добавить страницу');
    assert.match(await root.getByLabel('Текст страницы').inputValue(),/\n---\n# Заголовок/);
    await root.getByLabel('Адрес в LagoonNet').fill('shore.dl');
    await click('Вставить ссылку');
    assert.match(await root.getByLabel('Текст страницы').inputValue(),/@shore\.dl/);
    await root.getByLabel('address').fill('reef');
    await root.getByLabel('Название',{exact:true}).fill('Проба');
    await root.locator('textarea').fill('<img src=x onerror=alert(1)>\n---\n# Второй');
    assert.equal(await root.locator('.lw-preview img').count(),0);
    await click('Сохранить черновик');
    assert.ok(sent.some(cmd=>cmd.action==='page_save'&&cmd.category===9&&cmd.slot===12));
    await root.getByText('@editor',{exact:true}).waitFor();
    await click('Опубликовать сохранённую версию');
    await root.getByText('reef.sites.dl',{exact:false}).waitFor();
    await click('Каталог');
    await click('1 LC');
    assert.equal(sent.filter(s=>s.action==='buy').length,0);
    await click('Купить');
    await root.getByText('Коллекция месяца').waitFor();
    const buys=sent.filter(s=>s.action==='buy');
    assert.equal(buys.length,1);
    assert.match(buys[0].nonce,/^[a-f0-9]{32}$/);
    await click('DeepTube Studio');
    await root.getByLabel('Название сцены').waitFor();
    await click('Динамика канала');
    await root.getByText(/Новые просмотры · 15/).waitFor();
    assert.equal(await root.locator('.lw-audience-bars>div').count(),30);
    await root.getByLabel('Период',{exact:true}).selectOption('7');
    await root.locator('.lw-audience').getByText('North').waitFor();
    assert.equal(await root.locator('.lw-audience-bars>div').count(),7);
    await page.evaluate(()=>window.lagoonNetwork(false));
    await root.getByText(/Нет сети/).waitFor();
    assert.equal(await root.locator('textarea,input').count(),0);
    await page.evaluate(()=>window.lagoonNetwork(true));
    await root.getByLabel('Название сцены').waitFor();
    await page.locator('[data-app=workshop] .os-close').click();
    await page.locator('#shortcuts [data-open=studio]').click();
    const studio=page.locator('[data-app=studio]');
    await studio.getByLabel('Название сцены').waitFor();
    await page.evaluate(()=>window.lagoonNetwork(false));
    await studio.getByText('Нет сети').waitFor();
    assert.equal(await studio.locator('input').count(),0);
    await page.evaluate(()=>window.lagoonNetwork(true));
    await studio.getByLabel('Название сцены').waitFor();
    await studio.locator('.os-close').click();
    await page.locator('#shortcuts [data-open=browser]').click();
    assert.equal(await page.locator('.lagoon-browser').getAttribute('data-search-style'),'2');
    await page.locator('.lb-theme-toggle').click();
    await page.locator('.lb-personal-theme').getByText('Лагуна').click();
    assert.ok(await page.locator('.lagoon-browser').evaluate(n=>n.style.getPropertyValue('--lb-tab')));
    await page.evaluate(()=>window.lagoonCollection(null));
    assert.equal(await page.locator('.lb-personal-theme').count(),0);
    assert.equal(await page.locator('.lagoon-browser').evaluate(n=>n.style.getPropertyValue('--lb-tab')),'');
    const address=page.locator('.lb-address input');
    await address.fill('https://Shore.dl');
    await address.press('Enter');
    await page.waitForFunction(()=>document.querySelector('.lb-address input')?.value==='shore.dl');
    await page.locator('[data-page-id="19"] .gs-player').getByText(/Сайт недоступен/).waitFor();
    assert.ok(sent.some(cmd=>cmd.action==='page_read'&&cmd.address==='shore'));
    assert.ok(sent.some(cmd=>cmd.site===19&&cmd.address==='reef'));
    const guestOpens=sent.filter(cmd=>cmd.action==='open'&&cmd.site===19).length;
    aliasActive=false;
    await address.press('Enter');
    await page.getByText('Такой страницы в Lagoon OS нет.',{exact:true}).waitFor();
    assert.equal(sent.filter(cmd=>cmd.action==='open'&&cmd.site===19).length,guestOpens);
    assert.deepEqual(errors,[]);
    console.log('PASS Workshop templates, escaped draft, publication, short address, LC confirmation, studio and network recovery');
  } finally { await browser.close(); }
})().catch(error=>{console.error(error);process.exitCode=1;});
