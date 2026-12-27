'use strict';
// node tools/Preview-StellarRecent.cjs <fresh Workshop package> <evidence directory>
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const {chromium} = require('playwright');
const {pathToFileURL} = require('node:url');
const [, , pack, output] = process.argv;
const entry = 'http://127.0.0.1:18765/wallpaper/';
const ids = ['codex','claude','antigravity','qoder'];
const slots = Object.fromEntries(ids.map((value,i)=>['slot'+(i+1),{value}]));
const out = name=>path.resolve(output,name);
fs.mkdirSync(output,{recursive:true});

function fixture(edition='cn',localDate=new Date(Date.now()+8*3600000).toISOString().slice(0,10),now=Date.now()) {
  const generatedAt = new Date(now).toISOString();
  const health = {state:'fresh',observedAt:generatedAt};
  const calendar = {timeZoneId:'China Standard Time',localDate};
  const date = i=>new Date(Date.parse(localDate)+(i-14)*86400000).toISOString().slice(0,10);
  const tokens = [2288100,4719000,null,1398041,5183116,0,1955700,3876000,5928200,3438000,null,7902601,5087100,1375200,null];
  const credits = [12.5,28.3,0,4.8,16.7,9,1.125,18,20.1,0,12,34.25,20.9,27,11.625];
  const history = {}, agents = [], quotas = [];
  for (const [n,provider] of ['codex','claude','antigravity','qoder'].entries()) {
    const agent = {provider,consumption:health,sessions:health,activity:'Idle'};
    const quota = {provider,sourceId:['current-cli','statusline/local','headless','desktop-'+edition][n],
      accountVerified:true,health,windows:[]};
    if (provider === 'qoder') {
      agent.qoderEdition = edition;
      agent.creditUsage = {...calendar,edition,complete:true,today:{billableCredits:credits[14]}};
      quota.creditQuota = {edition,overallUsedPercent:63,included:{unit:'credits',total:1000,remaining:370,used:630,usedPercent:63}};
      history[provider] = credits.map((totalCredits,i)=>({date:date(i),edition,totalCredits}));
    } else {
      history[provider] = tokens.map((v,i)=>({date:date(i),totalTokens:n && i===14 ? 3102541 : v===null ? null : Math.round(v/(n+1))}));
      agent.statistics = {...calendar,today:{totalTokens:history[provider][14].totalTokens}};
      if (!n) quota.accountTokenUsage = {todayTokens:4123456};
      quota.windows = [18000,604800].map((durationSeconds,j)=>({durationSeconds,
        limitId:n===2?'gemini':provider,remainingPercent:j?62: n===2?3:36,
        resetsAt:new Date(now+(j?205000000:6300000)).toISOString()}));
    }
    agents.push(agent);
    quotas.push(quota);
  }
  return {frame:{protocolVersion:1,generatedAt,agents,quotas},history};
}

// Separate review copy. Replace connection.js entirely, including the presence probe.
function makePreview() {
  const dir = out('interactive');
  fs.mkdirSync(dir,{recursive:true});
  for (const name of fs.readdirSync(pack)) {
    if (!/\.(png|js|html)$/.test(name) || name==='connection.js') continue;
    fs.copyFileSync(path.join(pack,name),path.join(dir,name));
  }
  fs.writeFileSync(path.join(dir,'connection.js'), `
    const fixture=${fixture.toString()};
    const edition=location.hash==='#global'?'global':'cn';
    document.body.dataset.autoConnect='true';
    wallpaperPropertyListener.applyUserProperties(${JSON.stringify(slots)});
    STELLAR_BRIDGE.setRecentReader(async id=>fixture(edition).history[id]);
    const refresh=()=>STELLAR_BRIDGE.applyMonitoringFrame(fixture(edition).frame);
    refresh();
    setInterval(refresh,5000);
    const note=document.createElement('div');
    note.className='mode-badge';
    note.textContent='离线合成预览 · 无真实采集';
    document.body.append(note);
    document.querySelector('[data-star=qoder]').click();
    document.getElementById('recentToggle').click();
  `);
}

async function review(browser) {
  makePreview();
  const page = await browser.newPage({viewport:{width:1366,height:768},serviceWorkers:'block',timezoneId:'America/Los_Angeles'});
  page.setDefaultTimeout(6000);
  const report={browser:browser.version(),offline:true,history:[],shots:[],unexpected:[],errors:[]};
  let edition='global', today='2027-01-06', status=200, transform=rows=>rows;
  const offset=Date.parse('2027-01-06T02:00Z')-Date.now();
  const sample=()=>fixture(edition,today,Date.now()+offset);
  page.on('pageerror',e=>{report.errors.push(e.message); console.error(e.message);});
  const ctx=page.context();
  await ctx.setOffline(true);
  await ctx.route(/^https?:/, async route=>{
    const req=route.request(), url=req.url(), name=url.slice(entry.length);
    const block=()=>{report.unexpected.push(url);return route.abort();};
    if (!url.startsWith(entry)||req.method()!=='GET') return block();
    if (/^[\w.-]+\.(js|png)$/.test(name)||!name)
      return route.fulfill({path:path.join(pack,name||'index.html'),headers:{
        'Content-Security-Policy':"default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'"
      }});
    if (req.headers()['x-stellar-client']!=='1') return block();
    if (name==='ui-state') return route.fulfill({json:false});
    if (name==='telemetry') return route.fulfill({json:sample().frame});
    const id=name.split('/').pop();
    if (!ids.includes(id)||name!=='consumption/recent/'+id) return block();
    report.history.push({id,edition,status});
    return route.fulfill({status,json:transform(sample().history[id])});
  });
  await page.addInitScript(offset=>{
    const now=Date.now;
    Date.now=()=>now()+offset;
    window.draws=0;
    const proto=WebGL2RenderingContext.prototype, draw=proto.drawArrays;
    proto.drawArrays=function(...args){window.draws++;return draw.apply(this,args);};
    // Simulate a response whose body has already arrived but whose parse finishes
    // after cancellation. Keep the real request and AbortSignal observable.
    const parse=Response.prototype.json;
    Response.prototype.json=async function(){
      const value=await parse.call(this);
      if(window.hold && this.url.includes('/consumption/recent/')){
        window.hold=false;
        await new Promise(resolve=>window.release=resolve);
      }
      return value;
    };
  },offset);
  const $=s=>page.locator(s);
  const check=async()=>assert.equal(await page.evaluate(()=>document.getElementById('gl').getContext('webgl2').getError()),0);
  const shot=async name=>{
    await page.waitForTimeout(1100);
    await check();
    const bounds=await $('#agentContext').evaluate(el=>[el.scrollWidth-el.clientWidth,el.scrollHeight-el.clientHeight,el.scrollTop]);
    await page.screenshot({path:out(name+'.png')});
    console.log(name,bounds);
    report.shots.push({name,bounds});
    assert.equal(bounds[0],0);
  };
  const focus=async id=>{
    await page.waitForTimeout(850);
    const tag=$('[data-star="'+id+'"]');
    const r=await tag.boundingBox();
    const y=await tag.evaluate(el=>el.classList.contains('is-dim') ? el.offsetTop : null);
    await page.mouse.click(r.x+r.width/2,y??r.y+r.height/2);
    await page.waitForSelector('body[data-orbit-focus="'+id+'"]');
  };
  const toggle=$('#recentToggle'), bars=$('.recent-bars button'), body=$('#recentBody');
  const show=async()=>{await toggle.click();await bars.first().waitFor();assert.equal(await bars.count(),15);};
  const push=()=>page.evaluate(frame=>STELLAR_BRIDGE.applyMonitoringFrame(frame),sample().frame);
  await page.goto(entry);
  await page.waitForSelector('body[data-live=true]');
  await page.evaluate(p=>wallpaperPropertyListener.applyUserProperties(p),slots);
  await page.waitForTimeout(1100);
  await focus('codex');
  await shot('codex-closed');
  assert.equal(report.history.length,0);
  await show();
  assert.match(await $('[data-local-usage]').innerText(),/账号/);
  assert.match(await $('.recent-day').innerText(),/未知/);
  await bars.nth(11).click();
  await shot('codex');
  assert.match(await $('.recent-day').innerText(),/7,902,601 Token/);
  const draws=await page.evaluate(()=>{window.saved=document.querySelector('.recent-bars button');return draws;});
  await push();
  await page.waitForTimeout(1200);
  assert(await page.evaluate(d=>draws>d&&saved===document.querySelector('.recent-bars button'),draws));
  assert.equal(report.history.length,1);
  assert.equal(await bars.nth(11).getAttribute('aria-pressed'),'true');
  await bars.nth(2).hover();
  assert.match(await $('.recent-day').innerText(),/未知/);
  await page.mouse.move(10,10);
  assert.match(await $('.recent-day').innerText(),/7,902,601 Token/);
  await bars.nth(5).click();
  assert.match(await $('.recent-day').innerText(),/\b0 Token/);
  await page.keyboard.press('Home');
  assert.match(await $('.recent-day').innerText(),/2026-12-23/);
  await page.keyboard.press('ArrowRight');
  assert.match(await $('.recent-day').innerText(),/2026-12-24/);
  await page.keyboard.press('End');
  assert.match(await $('.recent-day').innerText(),/2027-01-06 · 截至目前/);
  await page.keyboard.press('Escape');
  assert(await body.isHidden() && await toggle.isVisible());
  await page.keyboard.press('Escape');
  assert(await $('#agentContext').isHidden());
  await page.setViewportSize({width:1920,height:1080});
  await focus('qoder');
  await show();
  await shot('global');
  await page.setViewportSize({width:390,height:844});
  await shot('narrow');
  await $('[data-step="-1"]').click();
  assert.match(await $('.recent-day').innerText(),/27 计费积分/);
  await $('[data-step="1"]').click();
  assert.match(await $('.recent-day').innerText(),/11.625 计费积分/);
  await page.setViewportSize({width:1366,height:768});
  const cleared=async()=>{
    assert(await body.isHidden());
    assert.equal(await bars.count(),0);
    assert.equal(await $('.recent-total strong').textContent(),'');
  };
  const hold=async()=>{
    await page.evaluate(()=>{window.hold=true;window.release=null;});
    await toggle.click();
    await page.waitForFunction(()=>!!window.release);
    assert.match(await body.innerText(),/正在读取/);
  };
  await toggle.click();
  await hold();
  edition='cn';
  await push();
  await cleared();
  await show();
  await page.evaluate(()=>window.release());
  await shot('cn');
  assert.match(await $('[data-source]').innerText(),/国内版/);
  assert.equal(await $('.recent-bars [aria-label*=国际版]').count(),0);
  assert.equal(await $('.recent-bars [aria-label*=国内版]').count(),15);
  await toggle.click();
  transform=rows=>rows.map((d,i)=>i===9?{...d,edition:'global'}:d);
  await toggle.click();
  const message=$('.recent-state [role=status]'), retry=$('[data-retry]');
  await retry.waitFor();
  assert.match(await message.innerText(),/不匹配/);
  assert.equal(await bars.count(),0);
  transform=rows=>rows;
  await retry.click();
  await bars.first().waitFor();
  await focus('antigravity');
  await cleared();
  await show();
  await shot('agy');
  await $('#dataPanelToggle').click();
  await shot('dock');
  await $('[name=dataMode][value=manual]').check();
  await cleared();
  assert(await toggle.isHidden());
  await $('[name=dataMode][value=follow]').check();
  await $('#dataPanelClose').click();
  await focus('claude');
  for(const [code,reason] of [[401,'授权'],[403,'校验'],[404,'未启用'],[503,'暂不可用'],[429,'繁忙']]){
    status=code;
    await toggle.click();
    await retry.waitFor();
    assert((await message.innerText()).includes(reason));
    assert.equal(await bars.count(),0);
    if(code===503) await shot('unavailable');
    if(code===429) assert(await retry.isDisabled());
    else await toggle.click();
  }
  const count=report.history.length;
  status=200;
  await page.waitForTimeout(3200);
  assert.equal(report.history.length,count);
  await retry.click();
  await bars.first().waitFor();
  await shot('claude');
  today='2027-01-07';
  await push();
  await cleared();
  await hold();
  await toggle.click();
  await page.evaluate(()=>window.release());
  await cleared();
  await hold();
  await page.evaluate(()=>wallpaperPropertyListener.setPaused(true));
  await page.evaluate(()=>window.release());
  await cleared();
  await page.evaluate(()=>wallpaperPropertyListener.setPaused(false));
  await show();
  await page.evaluate(()=>{
    Object.defineProperty(document,'hidden',{value:true,configurable:true});
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await cleared();
  await page.evaluate(()=>{
    delete document.hidden;
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await hold();
  await retry.waitFor({timeout:9000});
  assert.match(await message.innerText(),/超时/);
  await page.evaluate(()=>window.release());
  assert.equal(await bars.count(),0);
  await retry.click();
  await bars.first().waitFor();
  await page.evaluate(()=>wallpaperPropertyListener.applyUserProperties({slot2:{value:'none'}}));
  await cleared();
  assert(await $('#agentContext').isHidden());
  await focus('codex');
  await page.setViewportSize({width:320,height:640});
  await shot('small-closed');
  await page.emulateMedia({reducedMotion:'reduce'});
  transform=rows=>rows.map(d=>({...d,totalTokens:null}));
  await show();
  await shot('unknown');
  assert.equal(await $('.recent-total strong').innerText(),'未知');
  assert.equal(await $('.recent-bars .unknown').count(),15);
  await page.evaluate(()=>STELLAR_BRIDGE.disconnect());
  await cleared();
  assert(await toggle.isHidden());
  const before=report.history.length;
  await page.setViewportSize({width:1366,height:768});
  await page.goto(pathToFileURL(out('interactive/index.html')).href);
  await bars.first().waitFor();
  await shot('interactive');
  assert.equal(report.history.length,before);
  report.checks='4 providers, year boundary, account/local, stable DOM + WebGL, hover, keyboard, arrows, Escape, delayed parse, cn/global, malformed row, manual/follow, dock, 401/403/404/429/503, retry, midnight, collapse, pause, simulated visibility, timeout, slot removal, unknown, reduced motion, disconnect, offline review copy';
  assert.deepEqual(report.errors,[]);
  assert.deepEqual(report.unexpected,[]);
  fs.writeFileSync(out('report.json'),JSON.stringify(report,null,2));
}
(async()=>{
  const browser=await chromium.launch({channel:'msedge',args:['--enable-unsafe-swiftshader']});
  try {await review(browser);} finally {await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
