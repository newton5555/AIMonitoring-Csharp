const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const script = fs.readFileSync(path.join(__dirname,'connection.js'),'utf8');
const settle = () => new Promise(resolve=>setImmediate(resolve));

function start({version, compatible=true, managed=true, enabled=true, file=false, lively=false, httpsRemote=false, staticPreview=false, available=true, markerWidth=7, markerHeight=3, panelResult=true, panelStatus=200, quotaResult='offline', quotaStatus=200}={}) {
  const calls=[], applied=[], timers=[];
  const events={};
  let disconnected=0, navigated=null, frames=0, demos=0;
  const body={dataset:{stellarVersion:version,autoConnect:String(enabled)}};
  const panel={hidden:true};
  const drawerClose={disabled:false,addEventListener(type,handler){this.close=handler;}};
  const refreshStatus={textContent:''};
  const quotaActions={hidden:false,addEventListener(type, handler){this.click=handler;},setAttribute(){},removeAttribute(){}};
  const frame={protocolVersion:1,generatedAt:new Date().toISOString()};
  const attemptStartedAt=new Date().toISOString();
  let currentResult=panelResult, currentStatus=panelStatus;
  const bridge={
    setRecentReader:read=>bridge.read=read,
    startOfflineDemo:()=>demos++,
    isManagedWallpaper:()=>managed,
    wallpaperFragment:()=> '#we=1&props=%7B%7D',
    applySettingsPanel:value=>applied.push(value),
    applyMonitoringFrame:()=>frames++,
    disconnect:()=>disconnected++
  };
  const protocol = lively || httpsRemote ? 'https:' : file ? 'file:' : 'http:';
  const hostname = lively ? '3qgnusf1.localhost' : httpsRemote ? 'example.com' : file ? '' : '127.0.0.1';
  const origin = lively ? 'https://3qgnusf1.localhost' : httpsRemote ? 'https://example.com' : file ? 'null' : 'http://127.0.0.1:18765';
  const pathname = lively || httpsRemote || staticPreview ? '/index.html' : '/wallpaper/';
  const context={
    URLSearchParams, AbortController, Date, Error, SyntaxError,
    location:{protocol,hostname,origin,pathname,hash:'',
      replace:value=>navigated=value},
    document:{body,getElementById:id=>id==='drawerClose'?drawerClose:panel,querySelector:selector=>selector==='[data-quota-actions]'?quotaActions:refreshStatus,querySelectorAll:()=>[]},
    window:{STELLAR_BRIDGE:bridge,STELLAR_TELEMETRY:require('./telemetry-adapter.js'),STELLAR_SETTINGS:{maxFrameAgeMs:75000},addEventListener:(type,handler)=>{events[type]=handler;}},
    setTimeout(fn,ms){const timer={fn,ms,cleared:false};timers.push(timer);return timer;},
    clearTimeout(timer){if(timer)timer.cleared=true;},
    fetch:async (url, options)=>{
      calls.push({url,options});
      if(url==='/wallpaper/ui-state' && options.method==='POST') {
        currentResult=false;
        return {ok:true,status:204};
      }
      if(url==='/wallpaper/ui-state') return {ok:currentStatus===200,status:currentStatus,json:async()=>currentResult};
      if(url==='/wallpaper/antigravity-quota/refresh') return {ok:quotaStatus<300,status:quotaStatus,
        json:async()=>({status:quotaResult,startedAt:attemptStartedAt})};
      return {ok:true,status:200,json:async()=>frame};
    },
    Image: class {naturalWidth=markerWidth;naturalHeight=markerHeight;set src(value){if (available && (compatible || value.endsWith("/presence.svg"))) this.onload?.(); else this.onerror?.();}}
  };
  vm.runInNewContext(script,context);
  return {calls,applied,body,hostPanel:panel,frames:()=>frames,demos:()=>demos,disconnected:()=>disconnected,navigated:()=>navigated,
    read:bridge.read, quotaActions, refresh:()=>quotaActions.click({target:{closest:()=>true}}), refreshStatus,
    closeDrawer:()=>drawerClose.close(),
    setManualQuotaAttempt(status, startedAt=attemptStartedAt) {
      frame.antigravityRefresh={status,startedAt};
    },
    setAvailable(){available=true;},
    panel(value,status=200){currentResult=value;currentStatus=status;},
    async tick(ms){const timer=timers.find(t=>!t.cleared&&t.ms===ms);assert.ok(timer,'timer '+ms);timer.cleared=true;timer.fn();await settle();}
  };
}

test('history is opt-in, same-origin, GET only and never adds a version or edition query',async()=>{
  for (const source of [{file:true},{lively:true},{staticPreview:true},{httpsRemote:true}])
    assert.equal(start(source).read,undefined);
  const x=start();
  const history=()=>x.calls.filter(c=>c.url.includes('/recent/'));
  assert.equal(history().length,0);
  const {signal}=new AbortController();
  for (const provider of ['codex','claude','antigravity','qoder']) {
    await x.read(provider,signal);
    const {url,options}=history().at(-1);
    assert.equal(url,'/wallpaper/consumption/recent/'+provider);
    assert.equal(options.method??'GET','GET');
    assert.equal(options.credentials,'same-origin');
    assert.equal(options.mode,'same-origin');
    assert.equal(options.redirect,'error');
    assert.equal(options.cache,'no-store');
    assert.equal(options.signal,signal);
    assert.deepEqual({...options.headers},{'X-Stellar-Client':'1'});
  }
  await assert.rejects(x.read('qoder?edition=cn',signal));
  x.body.dataset.autoConnect='false';
  await assert.rejects(x.read('codex',signal));
  assert.equal(history().length,4);
});

test('a hidden refresh action cannot start an AGY query', async () => {
  const x = start();
  x.quotaActions.hidden = true;
  await x.refresh();
  assert.equal(x.calls.some(c => c.url === '/wallpaper/antigravity-quota/refresh'), false);
});

test('AGY quota refresh only posts on click and tracks the Host result in telemetry',async()=>{
  const x=start({quotaResult:'pending',quotaStatus:202});await settle();
  const requests=()=>x.calls.filter(c=>c.url==='/wallpaper/antigravity-quota/refresh');
  assert.equal(requests().length,0);
  await Promise.all([x.refresh(),x.refresh()]);
  assert.equal(requests().length,1);
  assert.equal(requests()[0].options.method,'POST');
  assert.equal(requests()[0].options.referrerPolicy,'same-origin');
  assert.equal(requests()[0].options.headers['X-Stellar-Client'],'1');
  assert.match(x.refreshStatus.textContent,/正在向 Antigravity 查询/);
  await x.refresh();
  x.setManualQuotaAttempt('updated');
  await x.tick(5000);
  assert.equal(x.refreshStatus.textContent,'实时额度已更新');
  x.setManualQuotaAttempt('pending');
  await x.tick(5000);
  assert.equal(x.refreshStatus.textContent,'实时额度已更新');
  assert.equal(requests().length,1);
});

test('a Host query result replaces a failed POST message without sending a second request',async()=>{
  const x=start({quotaStatus:403});await settle();
  await x.refresh();
  assert.match(x.refreshStatus.textContent,/未通过本机校验/);
  x.setManualQuotaAttempt('updated');
  await x.tick(5000);
  assert.equal(x.refreshStatus.textContent,'实时额度已更新');
  assert.equal(x.calls.filter(c=>c.url==='/wallpaper/antigravity-quota/refresh').length,1);
});

test('offline query gives guidance while disabled Host connection does not post',async()=>{
  const x=start();await settle();await x.refresh();
  assert.match(x.refreshStatus.textContent,/联网后再试/);
  x.body.dataset.autoConnect='false';
  const previous=x.calls.length;await x.refresh();
  assert.equal(x.calls.length,previous);
  assert.match(x.refreshStatus.textContent,/连接本机后台/);
});

test('native connected wallpaper reads transient flag and toggles both ways',async()=>{
  const x=start();await settle();
  assert.deepEqual(x.applied,[true]);
  assert.equal(x.frames(),1);
  assert.equal(x.demos(),1);
  assert.equal(x.calls.find(c=>c.url==='/wallpaper/ui-state').options.headers['X-Stellar-Client'],'1');
  x.panel(false);await x.tick(1200);assert.equal(x.applied.at(-1),false);
});

test('front-end close hides the shared settings drawer without reopening on the next poll',async()=>{
  const x=start();await settle();
  assert.deepEqual(x.applied,[true]);
  await x.closeDrawer();
  assert.deepEqual(x.applied,[true,false]);
  assert.equal(x.calls.filter(c=>c.url==='/wallpaper/ui-state'&&c.options.method==='POST').length,1);
  await x.tick(1200);
  assert.deepEqual(x.applied,[true,false]);
  x.panel(true);await x.tick(1200);
  assert.deepEqual(x.applied,[true,false,true]);
});

test('unauthorized or malformed UI state closes the drawer',async()=>{
  const x=start();await settle();
  x.panel(true,401);await x.tick(1200);assert.deepEqual(x.applied,[true,false]);
  x.panel('true');await x.tick(1200);assert.deepEqual(x.applied,[true,false]);
});

test('disabling local connection stops both polling paths and clears display',async()=>{
  const x=start({enabled:false});await settle();
  assert.equal(x.calls.length,0);assert.ok(x.disconnected()>0);assert.deepEqual(x.applied,[]);
  const connected=start();await settle();connected.body.dataset.autoConnect='false';
  const n=connected.calls.length;await connected.tick(1200);await connected.tick(5000);
  assert.equal(connected.calls.length,n);assert.equal(connected.applied.at(-1),false);assert.ok(connected.disconnected()>0);
});

test('browser preview follows changes to the shared UI state',async()=>{
  const x=start({managed:false});await settle();
  assert.deepEqual(x.applied,[true]);
  await x.tick(1200);assert.deepEqual(x.applied,[true]);
  x.panel(false);await x.tick(1200);assert.deepEqual(x.applied,[true,false]);
  await x.tick(1200);assert.deepEqual(x.applied,[true,false]);
  x.panel(true);await x.tick(1200);assert.deepEqual(x.applied,[true,false,true]);
  assert.equal(x.frames(),1);
});

test('file entry preserves native context when navigating to Host',async()=>{
  const x=start({file:true,available:false});await settle();
  assert.equal(x.demos(),1);
  assert.equal(x.navigated(),null);
  x.setAvailable();await x.tick(5000);
  assert.equal(x.navigated(),'http://127.0.0.1:18765/wallpaper/#we=1&props=%7B%7D');
  const disabled=start({file:true,enabled:false});await settle();assert.equal(disabled.navigated(),null);
});

test('Lively virtual host pack starts the offline demo and navigates to Host',async()=>{
  const x=start({lively:true,available:false});await settle();
  assert.equal(x.demos(),1);
  assert.equal(x.navigated(),null);
  x.setAvailable();await x.tick(5000);
  assert.equal(x.navigated(),'http://127.0.0.1:18765/wallpaper/#we=1&props=%7B%7D');
  const disabled=start({lively:true,enabled:false});await settle();assert.equal(disabled.navigated(),null);
});

test('Lively Host probe requires the 7x3 presence marker',async()=>{
  const x=start({lively:true,markerWidth:8,markerHeight:3});await settle();
  assert.equal(x.demos(),1);
  assert.equal(x.navigated(),null);
});

test('packaged entries stay offline on a legacy Host and connect to matching builds',async()=>{
  for (const entry of [{file:true},{lively:true}]) {
    const older=start({...entry, version:'0.0.4', compatible:false});await settle();
    await older.tick(5000);
    assert.equal(older.navigated(),null);
    assert.equal(older.hostPanel.hidden,false);
    assert.equal(older.calls.length,0);
    const current=start({...entry, version:'0.0.4'});await settle();
    assert.ok(current.navigated()?.startsWith('http://127.0.0.1:18765/wallpaper/'));
    await current.tick(4000);
    assert.equal(current.hostPanel.hidden,false);
  }
});

test('ordinary https pages are not treated as a local wallpaper pack',async()=>{
  const x=start({httpsRemote:true,available:true});await settle();
  assert.equal(x.demos(),0);
  assert.equal(x.navigated(),null);
});

test('Host page fills instance demo before live telemetry',async()=>{
  const x=start({available:false});await settle();
  assert.equal(x.demos(),1);
});

test('localhost static preview fills instance demo without Host routes',async()=>{
  const x=start({managed:false, staticPreview:true});await settle();
  assert.equal(x.demos(),1);
  assert.equal(x.calls.length,0);
});
