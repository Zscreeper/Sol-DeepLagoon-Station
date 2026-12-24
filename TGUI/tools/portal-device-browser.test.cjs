const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const repo = path.resolve(__dirname, '../..');
const resources = path.join(repo, 'Resources/Web/DeepLagoon');
(async () => {
  const server = http.createServer((req, res) => {
    const file = path.resolve(resources, '.' + new URL(req.url, 'http://localhost').pathname);
    if (!file.startsWith(resources + path.sep) || !fs.existsSync(file)) { res.writeHead(404).end(); return; }
    res.setHeader('Content-Type', ({'.html':'text/html','.js':'text/javascript','.css':'text/css','.woff2':'font/woff2'})[path.extname(file)] || 'application/octet-stream');
    res.end(fs.readFileSync(file));
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  let browser;
  try {
    browser = await chromium.launch({channel:'msedge',headless:true});
    const page = await browser.newPage({viewport:{width:540,height:650}});
    const errors=[]; page.on('pageerror', e => errors.push(String(e)));
    await page.addInitScript(() => {
      const NativeImage=window.Image;
      window.Image=class extends NativeImage { set src(value) {
        if (!value.startsWith('res://deeplagoon/Web/DeepLagoon/bridge?')) { super.src=value; return; }
        queueMicrotask(() => this.onload?.(new Event('load')));
      }};
    });
    await page.goto(`http://127.0.0.1:${server.address().port}/interface.html`);
    await page.waitForFunction(() => window.__tguiAppBooted__);
    page.setDefaultTimeout(5000);
    const base = {
      styles:{DLLustWishFishnetBriefs:'Сетчатые трусы'}, disguise:'', worn:false, mounted:false,
      device_name: 'Портальная связь', connection_mode: 'public', is_owner: true,
      telecomms_available: true, connected_devices: [{ref:'one',name:'Астра',mood_color:'pink',mood_text:'Активно'}],
      connected_count: 1, connected: true, connected_name: 'Астра', partner_control_mode: 'partner',
      vibration_intensity: 4, vibration_pattern: 'constant', relay_intensity: 100, mood_color: 'pink',
      mood_text: 'Активно', owner_nickname: 'Маяк', safeword: 'красный', safeword_enabled: true,
      blocked_nicknames: [], allowed_nicknames: [], connection_history: [],
      available_patterns: [{ id:'constant',name:'Постоянно',icon:'wave-square'}], control_mode:'partner',
      quick_messages: Array.from({length:8},(_, i) => 'Сообщение ' + i), in_network:false,
      available_networks:[{name:'Лагуна',ref:'n',has_password:true}], network_members:[],
      max_allowed_intensity:9,min_forced_intensity:2, active_vibrations:[],
      target:'anus',targets:[{id:'anus',label:'Анус'},{id:'mouth',label:'Рот'}],
    };
    for (const device_type of ['panties', 'fleshlight']) {
      await page.reload();
      await page.waitForFunction(() => window.__tguiAppBooted__);
      await page.evaluate(data => window.update(JSON.stringify({type:'update',payload:{
        replaceData:true,config:{interface:'PortalDevice',title:data.device_name,status:2,window:{key:'device',fancy:false}},data,
      }})),{...base, device_type});
      const click = async name => page.getByText(name,{exact:true}).first().click();
      await click('Управление');
      if (device_type === 'panties') {
        await page.getByRole('combobox',{name:'Внешний вид'}).click();
        await page.getByRole('option',{name:'Сетчатые трусы'}).click();
        await click('Носить как бельё');
      }
      await click('Рот');
      await click(device_type === 'panties' ? 'Вибро' : 'Партнёр');
      await page.getByText('Постоянно',{exact:true}).first().waitFor();
      await click('Сеть');
      await page.getByText('Лагуна',{exact:false}).first().waitFor();
      await click('Безопасность');
      await page.getByText('Экстренная остановка',{exact:true}).waitFor();
      if (device_type === 'panties') {
        await page.evaluate(data => window.update(JSON.stringify({type:'update',payload:{
          replaceData:true,config:{interface:'PortalDevice',title:data.device_name,status:2,window:{key:'device',fancy:false}},data,
        }})),{...base, device_type, worn:true, is_passive_mode:true});
        await click('Статус');
        assert.equal(await page.getByText('Управление',{exact:true}).count(),0);
        await click('Безопасность');
        await page.getByText('Экстренная остановка',{exact:true}).waitFor();
      }
      assert.deepEqual(errors,[]);
      assert(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth));
    }
    console.log('PASS PortalDevice: both device types, targets, settings, network and emergency stop');
  } finally {await browser?.close(); await new Promise(resolve=>server.close(resolve));}
})().catch(e=>{console.error(e);process.exitCode=1;});
