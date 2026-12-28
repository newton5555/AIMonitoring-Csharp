'use strict';
// Use via Preview-Stellar.cjs ... motion. Keep probes out of ordinary benchmarks.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');

function observe() {
  const proto=WebGL2RenderingContext.prototype;
  const names=new WeakMap(), values={};
  const lookup=proto.getUniformLocation, set=proto.uniform1f, draw=proto.drawArrays;
  proto.getUniformLocation=function(program,name) {
    const u=lookup.call(this,program,name);
    if(u) names.set(u,name);
    return u;
  };
  proto.uniform1f=function(u,v) {
    const name=names.get(u);
    if(name) values[name]=v;
    return set.call(this,u,v);
  };
  window.trace=[];
  proto.drawArrays=function(type,first,count) {
    if(type===this.POINTS) {
      const {uTime,uShape,uFiveHProg,uWeeklyProg,uIgnite,uRebirth,uFiveHKnown,uWeeklyKnown}=values;
      window.trace.push({at:performance.now(),id:uShape,time:uTime,five:uFiveHProg,week:uWeeklyProg,
        ignite:uIgnite,rebirth:uRebirth,inner:uFiveHKnown,outer:uWeeklyKnown});
    }
    return draw.apply(this,arguments);
  };
}

async function motion({page,report,output,four,focus,checkFocus}) {
  await four();
  const wait=ms=>page.waitForTimeout(ms);
  const fixture=state=>page.evaluate(state=>{
    const snap=STELLAR_DEMO_DATA.buildInstanceDemoSnapshot(Date.now());
    for(const a of Object.values(snap.agents)) {
      a.activity=state==='limits' ? 'idle' : state;
      a.recentRateNorm=state==='working' ? .72 : 0;
    }
    if(state==='limits') {
      snap.agents.codex.fiveHourRemainingPct=3;
      snap.agents.codex.weeklyRemainingPct=8;
      snap.agents.claude={todayTotalTokens:243000};
      snap.agents.antigravity.fiveHourRemainingPct=0;
    }
    if(!STELLAR_BRIDGE.applySnapshot(snap)) throw Error('fixture rejected');
  },state);
  const data=await page.context().newCDPSession(page);
  const dir=path.join(output,'frames');
  fs.mkdirSync(dir,{recursive:true});
  const times=[];
  data.on('Page.screencastFrame',({data:jpeg,metadata,sessionId})=>{
    data.send('Page.screencastFrameAck',{sessionId}).catch(()=>{});
    fs.writeFileSync(path.join(dir,times.length+'.jpg'),Buffer.from(jpeg,'base64'));
    times.push(metadata.timestamp);
  });
  const chapters={};
  const mark=name=>{chapters[name]=times.length;};
  const pause=value=>page.evaluate(v=>wallpaperPropertyListener.setPaused(v),value);
  await fixture('idle');
  await wait(1800);
  await data.send('Page.startScreencast',{format:'jpeg',quality:96,everyNthFrame:1});
  mark('idle');
  await wait(4200);
  mark('working');
  await fixture('working');
  await wait(4300);
  mark('codex');
  await focus('codex');
  await checkFocus('codex');
  await wait(4200);
  const clickStar=async id=>{
    const pos=await page.locator('[data-star="'+id+'"]').evaluate(tag=>({
      x:tag.getBoundingClientRect().left+tag.offsetWidth/2,
      y:parseFloat(tag.style.top)*innerHeight/100
    }));
    await page.mouse.click(pos.x,pos.y);
    await checkFocus(id);
  };
  for(const id of ['claude','antigravity','qoder']) {
    mark(id);
    await clickStar(id);
    await wait(4100);
  }
  mark('overview');
  await page.keyboard.press('Escape');
  await checkFocus('');
  await wait(1450);
  mark('limits');
  await fixture('limits');
  await wait(3200);
  await data.send('Page.stopScreencast');
  fs.writeFileSync(path.join(output,'timeline.json'),JSON.stringify({chapters,seconds:times.map(t=>t-times[0])}));
  report.capture={frames:times.length,seconds:times.at(-1)-times[0],chapters};
  console.log(report.capture);
  assert(times.length>100);
  const trace=()=>page.evaluate(()=>window.trace);
  const moving=await trace();
  assert(moving.every(s=>!s.ignite&&!s.rebirth),'ambient motion must not fire telemetry events');
  for(let id=0;id<4;id++){
    const star=moving.filter(s=>s.id===id);
    assert(star.length>100);
    for(let i=1;i<star.length;i++) {
      const dt=star[i].time-star[i-1].time;
      assert(dt>0 && dt<.06,'time must advance continuously');
    }
    if(id===3) assert(star.every(s=>s.inner===0 && s.outer===0));
  }
  assert.equal(await page.evaluate(()=>window.tracks.length),6);
  const last=()=>page.evaluate(()=>window.trace.at(-1).time);
  await pause(true);
  const frozen=await last();
  await wait(700);
  assert.equal(await last(),frozen);
  const n=await page.evaluate(()=>trace.length);
  await pause(false);
  await page.waitForFunction(i=>trace.length>=i+4,n);
  const resume=(await trace())[n+3].time-frozen;
  assert(resume>0 && resume<.04);
  // Keep the quota countdown fixed for a pixel equality test, while
  // performance.now and requestAnimationFrame keep advancing normally.
  await page.evaluate(()=>{const now=Date.now(); Date.now=()=>now;});
  await page.emulateMedia({reducedMotion:'reduce'});
  await wait(1250);
  const stopped=await last();
  const a=await page.screenshot({path:path.join(output,'reduced.png')});
  await wait(950);
  assert.equal(await last(),stopped);
  const b=await page.screenshot({path:path.join(output,'still.png')});
  assert(a.equals(b),'reduced motion must settle with fixed data');
  await page.emulateMedia({reducedMotion:'no-preference'});
  await page.waitForFunction(t=>window.trace.at(-1).time>t,stopped,{timeout:3500});
  await page.evaluate(()=>{
    const snap=STELLAR_DEMO_DATA.buildInstanceDemoSnapshot(Date.now());
    snap.agents.codex.fiveHourResetsAt=new Date(Date.now()+4500000).toISOString();
    snap.agents.codex.weeklyResetsAt=new Date(Date.now()+453600000).toISOString();
    if(!STELLAR_BRIDGE.applySnapshot(snap)) throw Error('clock fixture rejected');
    wallpaperPropertyListener.applyUserProperties({animspeed:{value:2}});
  });
  await wait(550);
  const clock=(await trace()).filter(s=>s.id===0).at(-1);
  assert.equal(clock.five,.75);
  assert.equal(clock.week,.25);
  assert.equal(await page.evaluate(()=>window.tracks.length),6);
  report.motion={resume,reducedFramesIdentical:true,observations:moving.length,clock};
  assert.equal(await page.evaluate(()=>document.getElementById('gl').getContext('webgl2').getError()),0);
}

// Anchor-specific probe: sample the actual WebGL uniform positions and matching
// DOM boxes for the same draw. Keep this out of performance and motion recording.
function observeAnchors() {
  const p=WebGL2RenderingContext.prototype, names=new WeakMap(), programs=new WeakMap();
  let active=null;
  const lookup=p.getUniformLocation,use=p.useProgram,draw=p.drawArrays;
  p.getUniformLocation=function(program,name) {
    const u=lookup.call(this,program,name);
    if (u) names.set(u,name);
    if (!programs.has(program)) programs.set(program,{});
    if (name==='uResetPlane') programs.get(program).role='star';
    if (name==='uPlane') programs.get(program).role='particle';
    return u;
  };
  p.useProgram=function(program) { active=program; return use.call(this,program); };
  for (const method of ['uniform1f','uniform1i','uniform2f','uniform4f','uniform3fv']) {
    const original=p[method];
    p[method]=function(u,...args) {
      const name=names.get(u),v=programs.get(active);
      if(name && v) v[name]=args.length===1?(ArrayBuffer.isView(args[0])?Array.from(args[0]):args[0]):args;
      return original.call(this,u,...args);
    };
  }
  const stars={}, ids=['codex','claude','antigravity','qoder'];
  window.anchorTrace={}; window.atlasCenters=[];window.dustGrains=[];
  const c=CanvasRenderingContext2D.prototype, translate=c.translate,clear=c.clearRect,arc=c.arc,begin=c.beginPath,stroke=c.stroke,fill=c.fill;
  let lastArc=null;
  c.beginPath=function(){if(this.canvas.id==='atlasPlate')lastArc=null;return begin.apply(this,arguments);};
  c.stroke=function(){if(this.canvas.id==='atlasPlate'&&lastArc)lastArc.kind='stroke';return stroke.apply(this,arguments);};
  c.fill=function(){if(this.canvas.id==='atlasPlate'&&lastArc)lastArc.kind='fill';return fill.apply(this,arguments);};
  c.arc=function(x,y,r){
    if(this.canvas.id==='atlasPlate'){lastArc={x,y,r,alpha:this.globalAlpha};window.dustGrains.push(lastArc);}
    return arc.apply(this,arguments);
  };
  c.clearRect=function(...args) {
    if(this.canvas.id==='atlasPlate'){window.atlasCenters=[];window.dustGrains=[];}
    return clear.apply(this,args);
  };
  c.translate=function(x,y) {
    if(this.canvas.id==='atlasPlate')window.atlasCenters.push([x,y]);
    return translate.apply(this,arguments);
  };
  p.drawArrays=function(type,first,count) {
    const v=programs.get(active);
    if(v?.role==='star') stars[v.uShape]={...v};
    if(v?.role==='particle' && stars[v.uShape]) {
      const s=stars[v.uShape],id=v.uShape;
      const emblem=document.querySelectorAll('#brandAnchors .star-emblem')[id];
      const tag=document.querySelector('[data-star="'+ids[id]+'"]');
      if(emblem && tag) {
        const b=emblem.getBoundingClientRect(),r=document.getElementById('gl').getBoundingClientRect();
        const t=tag.getBoundingClientRect();
        const center=[r.left+(s.uStarOffset[0]+1)*r.width/2,r.top+(1-s.uStarOffset[1])*r.height/2];
        window.anchorTrace[id]={center,particle:v.uStarOffset,star:s.uStarOffset,
          emblem:[b.x+b.width/2,b.y+b.height/2],logoOpacity:Number(emblem.style.opacity),
          tag:[t.x+t.width/2,parseFloat(tag.style.top)*innerHeight/100],
          scale:s.uStarScale,res:[r.width,r.height],plane:s.uResetPlane,
          streams:s['uClockPoints[0]'], flash:s.uClockFlash,ends:s.uClockEnds,hover:s.uHoverPart,hoverAmt:s.uHoverAmt,
          five:s.uFiveHProg,week:s.uWeeklyProg,inner:s.uFiveHKnown,outer:s.uWeeklyKnown};
      }
    }
    return draw.apply(this,arguments);
  };
}

async function anchor({page,report,output,slots,four,focus,checkFocus}) {
  const wait=ms=>page.waitForTimeout(ms);
  const props=values=>page.evaluate(values=>wallpaperPropertyListener.applyUserProperties(
    Object.fromEntries(Object.entries(values).map(([k,value])=>[k,{value}]))),values);
  const sample=async id=>page.evaluate(id=>window.anchorTrace[id],id);
  function aligned(f,tag=true) {
    assert(f.logoOpacity>0,'logo enabled');
    for(let i=0;i<2;i++) {
      assert(Math.abs(f.star[i]-f.particle[i])<1e-6,'star and particle GPU anchor');
      assert(Math.abs(f.center[i]-f.emblem[i])<.6,'DOM emblem and GPU anchor within subpixel tolerance');
      if(tag)assert(Math.abs(f.center[i]-f.tag[i])<.6,'tag anchor follows center');
    }
  }
  const snap=async name=>page.screenshot({path:path.join(output,name+'.png')});
  await slots('codex');
  await props({showicons:true,mousemode:'off'});
  await wait(1500);
  let off=await sample(0);aligned(off);
  await page.mouse.move(off.center[0]+150,off.center[1]);
  await wait(500);
  off=await sample(0);aligned(off);
  await props({mousemode:'attract'});await wait(1300);
  const attract=await sample(0);aligned(attract);
  assert(attract.center[0]>off.center[0]+5,'real pointer attracts the shared center');
  await snap('anchor-attract');
  await props({mousemode:'repel'});await wait(1300);
  const repel=await sample(0);aligned(repel);
  assert(repel.center[0]<off.center[0]-5,'real pointer repels the shared center');
  await snap('anchor-repel');
  await page.mouse.click(repel.center[0],repel.center[1]);await checkFocus('codex');
  await wait(1400);
  aligned(await sample(0));
  await page.setViewportSize({width:1600,height:900});
  await props({starscale:1.25,mousemode:'attract'});
  await wait(1500);
  let focused=await sample(0);aligned(focused);
  await page.mouse.move(focused.center[0]+160,focused.center[1]+60);
  await wait(1000);focused=await sample(0);aligned(focused);
  await snap('anchor-focus-resize');
  await page.emulateMedia({reducedMotion:'reduce'});
  await wait(900);
  const still=await sample(0);aligned(still);
  await page.mouse.move(still.center[0]-170,still.center[1]-50);
  await wait(400);
  const still2=await sample(0);aligned(still2);
  assert(Math.hypot(still.center[0]-still2.center[0],still.center[1]-still2.center[1])<.6,'reduced motion suppresses pointer shift');
  // Fixed wall-clock fixtures cover both streams independently of quota %.
  await props({mousemode:'off',showicons:false});
  await page.mouse.move(5,5);await wait(500);
  const fixture=async (five,week)=>page.evaluate(([five,week])=>{
    const now=(window.clockTestNow??Date.now())+1000;
    window.clockTestNow=now;Date.now=()=>window.clockTestNow;
    const snap=STELLAR_DEMO_DATA.buildInstanceDemoSnapshot(now);
    for(const id of ['codex','claude','antigravity']) {
      const a=snap.agents[id];
      a.fiveHourResetsAt=five==null?null:new Date(now+(1-five)*5*3600000).toISOString();
      a.weeklyResetsAt=week==null?null:new Date(now+(1-week)*168*3600000).toISOString();
      a.fiveHourRemainingPct=33;a.weeklyRemainingPct=88;
    }
    if(!STELLAR_BRIDGE.applySnapshot(snap))throw Error('clock frame rejected');
  },[five,week]);
  const phaseChecks=[];
  for(const phase of [0,.25,.75,.995,null]) {
    await fixture(phase,phase);await wait(350);
    const v=await sample(0);
    assert.equal(await page.evaluate(()=>window.tracks.length),phase==null?0:2);
    const countdown=page.locator('[data-orbit-legend] .reset-countdown');
    if(phase===null)assert.deepEqual(await countdown.allTextContents(),['未知','未知']);
    if(phase===.25){
      assert.deepEqual(await countdown.allTextContents(),['3 小时 45 分','5 天 6 小时']);
      assert.match(await countdown.first().getAttribute('title'),/预计重置.*\d+:\d+/);
    }
    assert(v.flash.every(n=>n===0),'demo / near reset does not cause flashes');
    if(phase==null) {
      assert.equal(v.inner,0);assert.equal(v.outer,0);
      assert(v.streams.every(n=>n===0),'unknown timestamp hides all clock grains');
      assert.equal(await page.locator('[data-orbit-legend] [data-quota-period="5h"] [data-meter-time]').getAttribute('data-meter-time'),'unknown');
      assert.equal(await page.locator('[data-orbit-legend] [data-quota-period="周"] [data-meter-time]').getAttribute('data-meter-time'),'unknown');
    } else {
      assert(Math.abs(v.five-phase)<1e-5 && Math.abs(v.week-phase)<1e-5);
      assert(v.inner>.99 && v.outer>.99);
      assert.equal(v.streams[2],1);assert.equal(v.streams[20],1);
      if(phase===0)for(let offset=5;offset<36;offset+=3)if(offset!==20)assert.equal(v.streams[offset],0,'fresh cycle no wrapped tail');
      assert.match(await page.locator('[data-orbit-legend]').textContent(),/已用.*重置.*5h 内.*周 外/);
      for(const period of ['5h','周'])assert(Math.abs(Number(await page.locator('[data-orbit-legend] [data-quota-period="'+period+'"] [data-meter-time]').getAttribute('data-meter-time'))-phase*100)<.01);
    }
    assert.equal(await page.locator('[data-orbit-legend] [data-quota-period="5h"] [data-meter-used]').getAttribute('data-meter-used'),'67.0000');
    assert.equal(await page.locator('[data-orbit-legend] [data-quota-period="周"] [data-meter-used]').getAttribute('data-meter-used'),'12.0000');
    const dust=await page.evaluate(()=>window.dustGrains);
    const tracks=await page.evaluate(()=>window.tracks);
    if(phase==null)assert.equal(dust.length,0,'unknown time has no markers');
    else {
      assert.equal(dust.length,44,'12+7 fixed reference stars, two layers each, plus two three-layer live stars');
      assert.deepEqual(dust.map((d,i)=>d.kind==='stroke'?i:-1).filter(i=>i>=0),[1,28],'each orbit has exactly one hollow reset tick');
      if(phase===0){assert(Math.hypot(dust[1].x-dust[25].x,dust[1].y-dust[25].y)<.01);assert(Math.hypot(dust[28].x-dust[42].x,dust[28].y-dust[42].y)<.01);}
      const [five,week]=tracks;
      assert(dust.slice(0,24).filter((d,i)=>i%2===1).every(d=>d.alpha>.30),'five-hour guide stars visible');
      assert(dust.slice(27,41).filter((d,i)=>i%2===1).every(d=>d.alpha>.30),'weekly guide stars visible');
      assert(dust.every(d=>d.r<9));
      assert(tracks.every(t=>t.alpha<.015),'default tracks stay dim at every progress');
      assert(Math.abs(tracks[0].axis-tracks[1].axis)>.5);
      assert(tracks[0].h/tracks[0].r<tracks[1].h/tracks[1].r);
    }
    phaseChecks.push({phase,five:v.five,week:v.week,inner:v.inner,outer:v.outer,flash:v.flash,markerDraws:dust.length});
    await snap('clock-phase-'+String(phase));
  }
  await fixture(.75,.25);
  await wait(350);
  const markers=await sample(0);
  const project=(v,weekly)=>{
    const offset=weekly?18:0;
    const unit=Math.min(...v.res)*v.scale;
    return [v.center[0]+v.streams[offset]*unit,v.center[1]-v.streams[offset+1]*unit];
  };
  const clockCenters={};
  const observeHeads=async(id,shape)=>{
    const v=await sample(shape);
    assert(Math.abs(v.five-.75)<1e-5 && Math.abs(v.week-.25)<1e-5);
    assert.equal(await page.evaluate(()=>window.tracks.length),2);
    await page.mouse.move(5,5);await wait(200);
    await snap(id+'-natural-clock-focus');
    const first=project(v,false),second=project(v,true);
    clockCenters[id]={five:first,week:second};
    for(const [name,point] of [['five',first],['week',second]]) {
      await page.mouse.move(...point);
      await wait(180);
      assert.match(await page.locator('#gl').getAttribute('title'),name==='five'?/5h 重置时间进度 75.0%.*剩/:/周 重置时间进度 25.0%.*剩/);
      assert.equal(await page.evaluate(()=>window.tracks.length),2,'hover retains the same two tracks');
      if(id==='codex'&&name==='five')await snap('codex-track-hover');
      await page.screenshot({path:path.join(output,id+'-'+name+'-head.png'),clip:{
        x:Math.round(point[0])-24,y:Math.round(point[1])-24,width:48,height:48}});
      await page.locator('[data-orbit-legend] .clock-'+name).hover();
      await wait(200);
      assert.equal((await sample(shape)).hover,name==='five'?5:6);
      const tracks=await page.evaluate(()=>window.tracks);
      assert(tracks[name==='five'?0:1].alpha>tracks[name==='five'?1:0].alpha+.025,'only hovered track haze brightens');
      const stars=await page.evaluate(()=>window.dustGrains);
      const alpha=(begin,end)=>stars.slice(begin,end).filter((_,i)=>i%2===1).reduce((sum,v)=>sum+v.alpha,0)/((end-begin)/2);
      assert(name==='five'?alpha(0,24)>alpha(27,41)+.18:alpha(27,41)>alpha(0,24)+.18,'only corresponding reference stars brighten');
      assert.equal(await page.evaluate(()=>window.tracks.length),2);
    }
  };
  await observeHeads('codex',0);
  for(const [id,shape] of [['claude',1],['antigravity',2]]) {
    await slots(id);await wait(300);
    await focus(id);await checkFocus(id);await wait(300);
    await observeHeads(id,shape);
  }
  await page.keyboard.press('Escape');await checkFocus('');
  await four();await props({showicons:true,mousemode:'attract',starscale:1.05});
  await page.emulateMedia({reducedMotion:'no-preference'});await wait(1400);
  const claude=await sample(1);
  await page.mouse.move(claude.center[0]+100,claude.center[1]+40);await wait(1000);
  const all=await page.evaluate(()=>({frames:window.anchorTrace,tracks:window.tracks,dust:window.dustGrains.length}));
  for(const id of [0,1,2,3]) aligned(all.frames[id]);
  assert.equal(all.tracks.length,6);
  assert.equal(all.dust,132,'three providers: each has 19 fixed stars plus two live data points');
  assert.equal(all.frames[3].inner,0);assert.equal(all.frames[3].outer,0);
  assert(all.frames[3].streams.every(n=>n===0),'Qoder is credit-only');
  await snap('anchor-four-icons');
  await props({mousemode:'off'});await page.emulateMedia({reducedMotion:'reduce'});
  await page.mouse.move(5,5);await wait(450);
  const vOverview=await sample(0);
  await page.mouse.move(...project(vOverview,false));await wait(450);
  const overviewTracks=await page.evaluate(()=>window.tracks);
  assert(overviewTracks[0].alpha>overviewTracks[1].alpha+.025,'overview data point lights its own ring');
  assert(overviewTracks.slice(1).every(t=>t.alpha<.015),'other rings remain dark');
  await snap('overview-point-hover');
  await page.mouse.move(5,5);
  await page.emulateMedia({reducedMotion:'no-preference'});
  await wait(300);

  // No network: feed a synthetic protocol snapshot to the real live-event
  // path, then advance the controlled wall clock across its actual timestamp.
  await slots('codex');await props({mousemode:'off',showicons:false});await wait(800);
  await page.evaluate(()=>{
    const now=window.clockTestNow+1000;
    window.clockTestNow=now;
    const health={state:'fresh',observedAt:new Date(now).toISOString()};
    const quota=(seconds,t,pct)=>({durationSeconds:seconds,limitId:'codex',remainingPercent:pct,resetsAt:new Date(t).toISOString()});
    const frame={protocolVersion:1,generatedAt:new Date(now).toISOString(),
      agents:[{provider:'codex',activity:'Idle',consumption:health,statistics:{today:{totalTokens:1234000}}}],
      quotas:[{provider:'codex',sourceId:'current-cli',accountVerified:true,health,
        windows:[quota(18000,now+3000,33),quota(604800,now+120*3600000,88)]}]};
    window.clockLiveFrame=frame;
    if(!STELLAR_BRIDGE.applyMonitoringFrame(frame))throw Error('live test clock rejected');
  });
  await wait(600);
  const before=await sample(0);
  assert(before.inner>.9 && before.five>.99 && before.flash[0]===0,'near time is not a flash');
  await page.evaluate(()=>{window.clockTestNow+=4000;});
  await page.waitForFunction(()=>window.anchorTrace[0].flash[0]>.25,{},{timeout:5000});
  const due=await sample(0);
  assert.equal(due.inner,0);assert(due.streams.slice(0,18).every(n=>n===0));assert.deepEqual(due.ends.slice(0,2),[0,0]);
  await snap('confirmed-five-reset-fusion');
  await wait(1500);
  assert.equal((await sample(0)).flash[0],0);
  await page.evaluate(()=>{
    const now=window.clockTestNow+1000;window.clockTestNow=now;
    const f=window.clockLiveFrame;
    f.generatedAt=new Date(now).toISOString();f.agents[0].consumption.observedAt=f.generatedAt;
    f.quotas[0].health.observedAt=f.generatedAt;
    f.quotas[0].windows[0].resetsAt=new Date(now+5*3600000).toISOString();
    f.quotas[0].windows[1].resetsAt=new Date(now+168*3600000).toISOString();
    if(!STELLAR_BRIDGE.applyMonitoringFrame(f))throw Error('changed stamp test rejected');
  });
  await page.waitForFunction(()=>window.anchorTrace[0].flash[1]>.25,{},{timeout:5000});
  const weekChanged=await sample(0);
  assert.deepEqual(weekChanged.ends.slice(2,4),weekChanged.streams.slice(18,20),'reset glow uses the same active star, not a detached anchor');
  await snap('confirmed-week-reset-fusion');
  report.anchor={off:off.center,attract:attract.center,repel:repel.center,
    maxLogoError:Math.max(...[off,attract,repel,focused,still,still2,...Object.values(all.frames)]
      .map(f=>Math.hypot(...f.center.map((v,i)=>v-f.emblem[i])))),
    markerPhases:[markers.five,markers.week],phaseChecks,clockCenters,dimEllipses:all.tracks.length,markerDraws:all.dust,
    liveReset:{five:{before:before.flash,after:due.flash,known:due.inner},weekly:weekChanged.flash},
    checks:'GPU and DOM align, attraction, repulsion, center click/focus, resize, scale, reduced motion, two differently inclined soft tracks, 12/7 reference stars, one active point per track, individual hover highlight, dual independent progress bars, actual timestamps, unknown and credit-only no clocks'};
  assert.equal(await page.evaluate(()=>document.getElementById('gl').getContext('webgl2').getError()),0);
}

module.exports={observe,motion,observeAnchors,anchor};
