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
  assert.equal(await page.evaluate(()=>window.tracks.length),4);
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
module.exports={observe,motion};
