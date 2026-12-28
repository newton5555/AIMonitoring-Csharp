'use strict';
// node tools/Preview-Stellar.cjs <Workshop folder> <capture folder> [quick|baseline|motion|anchor]
const {chromium} = require('playwright');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const {pathToFileURL} = require('node:url');
const [, , source, output, mode] = process.argv;
fs.mkdirSync(output, {recursive:true});

async function review(browser) {
  const page = await browser.newPage({viewport:{width:1366,height:768},serviceWorkers:'block'});
  await page.context().setOffline(true);
  const report = {version:browser.version(), quality:'high', sampleMs:8000,
    entry:'file:// Workshop index.html', offline:true, probes:0, errors:[], samples:{}};
  page.on('pageerror', e=>report.errors.push(e.message));
  page.on('console', m=>{if (m.type()==='error') report.errors.push(m.text());});
  page.on('requestfailed', r=>report.errors.push(r.url()));
  await page.context().route(/^https?:/, route=>{
    if (route.request().url()==='http://127.0.0.1:18765/wallpaper/presence.svg') {
      report.probes++;
      return route.fulfill({contentType:'image/svg+xml',body:'<svg xmlns="http://www.w3.org/2000/svg" width="1" height="1"/>'});
    }
    report.errors.push('blocked '+route.request().url());
    return route.abort();
  });
  await page.addInitScript(()=>{
    const proto = WebGL2RenderingContext.prototype;
    const draw = proto.drawArrays, bind = proto.bindFramebuffer;
    let target = null;
    proto.bindFramebuffer = function(type, fb) {
      target = fb;
      return bind.apply(this,arguments);
    };
    // Count only ellipses drawn on the track overlay in the latest pass.
    const canvas = CanvasRenderingContext2D.prototype;
    const clear = canvas.clearRect, ellipse = canvas.ellipse;
    canvas.clearRect = function() {
      if (this.canvas.id==='atlasPlate') window.tracks = [];
      return clear.apply(this,arguments);
    };
    canvas.ellipse = function(x,y,r,h,axis) {
      if (this.canvas.id==='atlasPlate') window.tracks.push({x,y,r,h,axis,alpha:this.globalAlpha});
      return ellipse.apply(this,arguments);
    };
    // Count final composites, not animation callbacks skipped by the FPS limiter.
    window.framesDrawn = [];
    proto.drawArrays = function(...args) {
      if (!target) window.framesDrawn.push(performance.now());
      return draw.apply(this,args);
    };
  });
  if(mode==='motion') await page.addInitScript(require('./Stellar-Motion.cjs').observe);
  if(mode==='anchor') await page.addInitScript(require('./Stellar-Motion.cjs').observeAnchors);
  await page.goto(pathToFileURL(path.resolve(source,'index.html')).href);
  assert.equal(await page.locator('#fallbackNotice').isVisible(),false);
  const tags = page.locator('.star-tag');
  const focus = async id=>{
    const box=await page.locator('[data-star="'+id+'"]').boundingBox();
    await page.mouse.click(box.x+box.width/2,box.y+box.height/2);
  };
  const checkFocus = async id=>assert.equal(await page.locator('body').getAttribute('data-orbit-focus'), id);
  const slots = (...ids)=>page.evaluate(ids=>{
    const props = {quality:{value:'high'},connectlocalhost:{value:false}};
    for(let i=0;i<4;i++) props['slot'+(i+1)]={value:ids[i]||'none'};
    wallpaperPropertyListener.applyUserProperties(props);
  }, ids);
  const shot = async (name, sample=false)=>{
    await page.waitForTimeout(1750);
    if (sample) {
      await page.evaluate(()=>{window.framesDrawn=[];});
      await page.waitForTimeout(report.sampleMs);
      const times = await page.evaluate(()=>window.framesDrawn);
      assert(times.length>=2);
      const ms = times.slice(1).map((t,i)=>t-times[i]).sort((a,b)=>a-b);
      report.samples[name]={frames:times.length,fps:1000*ms.length/(times.at(-1)-times[0]),p95ms:ms[Math.floor(.95*ms.length)]};
    }
    assert.equal(await page.evaluate(()=>document.getElementById('gl').getContext('webgl2').getError()),0);
    if (!await page.locator('#agentContext').isVisible()) {
      const bounds = await tags.evaluateAll(tags=>tags.map(tag=>tag.getBoundingClientRect().toJSON()));
      for (const [i,r] of bounds.entries()) {
        assert(r.left>=0 && r.top>=0 && r.right<=page.viewportSize().width && r.bottom<=page.viewportSize().height,name);
        for (const b of bounds.slice(i+1))
          assert(b.left>=r.right || r.left>=b.right || r.bottom<=b.top || b.bottom<=r.top,name+' label collision');
      }
    }
    await page.screenshot({path:path.join(output,name+'.png')});
    console.log(name,report.samples[name]||'');
  };
  report.gpu=await page.evaluate(()=>{
    const gl=document.getElementById('gl').getContext('webgl2');
    return gl.getParameter(gl.getExtension('WEBGL_debug_renderer_info').UNMASKED_RENDERER_WEBGL);
  });
  console.log(report.gpu);
  const four=()=>slots('codex','claude','antigravity','qoder');
  if(mode==='anchor') {
    await require('./Stellar-Motion.cjs').anchor({page,report,output,slots,four,focus,checkFocus});
    assert(report.probes>0);
    assert.deepEqual(report.errors,[]);
    fs.writeFileSync(path.join(output,'anchor.json'),JSON.stringify(report,null,2));
    return;
  }
  if(mode==='motion') {
    await require('./Stellar-Motion.cjs').motion({page,report,output,four,focus,checkFocus});
    assert(report.probes>0);
    assert.deepEqual(report.errors,[]);
    fs.writeFileSync(path.join(output,'motion.json'),JSON.stringify(report,null,2));
    return;
  }
  await four();
  await shot('four-1366', mode!=='quick');
  if (mode!=='quick') {
    if (mode!=='baseline') {
      const tracks=await page.evaluate(()=>window.tracks);
      // Three clock-capable providers, two dim tracks each.
      assert.equal(tracks.length,6);
      assert(tracks.every(t=>t.alpha<.015 && t.r>t.h));
    }
    await slots('none','codex','none','claude');
    await shot('two-1366');
    assert.deepEqual(await tags.evaluateAll(els=>els.map(el=>el.dataset.star)),['codex','claude']);
    await slots('codex');
    await shot('one-1366');
    if (mode!=='baseline') assert.equal(await page.evaluate(()=>window.tracks.length),2);
    await page.setViewportSize({width:1920,height:1080});
    await slots('none','codex','none','claude');
    await shot('two-1920');
    await four();
    await shot('four-1920',true);
    await focus('codex');
    await checkFocus('codex');
    await shot('focus');
    if (mode!=='baseline') {
      assert.equal(await page.evaluate(()=>window.tracks.length),6);
      assert.match(await page.locator('[data-orbit-legend]').textContent(),/已用.*重置.*5h 内.*周 外/);
    }
    await page.locator('#agentContext button').first().click();
    await shot('return');
    await checkFocus('');
    await page.evaluate(()=>{
      const demo=STELLAR_DEMO_DATA.buildInstanceDemoSnapshot(Date.now()+100);
      demo.agents.claude={todayTotalTokens:243000};
      demo.agents.codex.fiveHourRemainingPct=3;
      demo.agents.codex.weeklyRemainingPct=8;
      demo.agents.antigravity.fiveHourRemainingPct=0;
      if(!STELLAR_BRIDGE.applySnapshot(demo)) throw Error('fixture rejected');
    });
    await shot('limits');
    const metrics=id=>page.locator('[data-star="'+id+'"] .tag-metrics').textContent();
    if(mode==='baseline'){
      assert.match(await metrics('claude'),/暂不可用/);
      assert.match(await metrics('codex'),/8%.*3%/);
      assert.match(await metrics('antigravity'),/5h 余 0%/);
    } else {
      const used=(id,period)=>page.locator('[data-star="'+id+'"] [data-quota-period="'+period+'"] [data-meter-used]').getAttribute('data-meter-used');
      assert.equal(await used('claude','5h'),'unknown');
      assert.equal(await used('codex','5h'),'97.0000');
      assert.equal(await used('codex','周'),'92.0000');
      assert.equal(await used('antigravity','5h'),'100.0000');
    }
    if (mode!=='baseline') {
      assert.equal(await page.evaluate(()=>window.tracks.length),4);
      await focus('qoder');
      await shot('qoder');
      assert.equal(await page.locator('[data-orbit-legend]').isVisible(),false);
      // Click the projected center of a background cluster, then exit with Escape.
      const point=await page.locator('[data-star="claude"]').evaluate(tag=>({
        x:parseFloat(tag.style.left.split(',')[1])*innerWidth/100,
        y:parseFloat(tag.style.top)*innerHeight/100
      }));
      await page.mouse.click(point.x,point.y);
      await checkFocus('claude');
      await shot('switch');
      await page.keyboard.press('Escape');
      await checkFocus('');
      await page.setViewportSize({width:1366,height:768});
      await slots('qoder','claude','codex');
      await shot('three');
      await four();
      await page.emulateMedia({reducedMotion:'reduce'});
      await page.setViewportSize({width:390,height:700});
      await shot('portrait');
      await page.setViewportSize({width:1366,height:768});
      await page.locator('#dataPanelToggle').click();
      await shot('panel');
      await page.locator('#dataPanelClose').click();
      await page.evaluate(()=>wallpaperPropertyListener.setPaused(true));
      const paused=await page.evaluate(()=>framesDrawn.length);
      await page.waitForTimeout(300);
      assert.equal(await page.evaluate(()=>framesDrawn.length),paused);
      await page.evaluate(()=>wallpaperPropertyListener.setPaused(false));
      await page.waitForFunction(n=>framesDrawn.length>n,paused);
      for (const edition of ['global','cn']) {
        await page.evaluate(edition=>{
          const generatedAt=new Date().toISOString();
          const health={state:'fresh',observedAt:generatedAt};
          const agent=provider=>({provider,consumption:health,statistics:{today:{totalTokens:123000}}});
          const quota=(provider,n)=>({provider,sourceId:'current-cli',health,accountVerified:true,
            windows:[{durationSeconds:18000,limitId:provider==='antigravity'?'gemini':provider,
              remainingPercent:n,resetsAt:new Date(Date.now()+3600000).toISOString()}]});
          const frame={protocolVersion:1,generatedAt,
            agents:[agent('codex'),agent('claude'),agent('antigravity'),
              {provider:'qoder',qoderEdition:edition,consumption:health,creditUsage:{edition,complete:true,today:{billableCredits:11}}}],
            quotas:[quota('codex',51),quota('claude',22),quota('antigravity',0),
              {provider:'qoder',health,sourceId:'desktop-'+edition,windows:[],creditQuota:{edition,overallUsedPercent:edition==='cn'?70:60}}]};
          if(!STELLAR_BRIDGE.applyMonitoringFrame(frame)) throw Error('protocol fixture rejected');
        },edition);
        await page.waitForTimeout(250);
        const used=(id,period)=>page.locator('[data-star="'+id+'"] [data-quota-period="'+period+'"] [data-meter-used]').getAttribute('data-meter-used');
        assert.equal(await used('codex','5h'),'49.0000');
        assert.equal(await used('claude','5h'),'78.0000');
        assert.equal(await used('antigravity','5h'),'100.0000');
        for (const id of ['codex','claude','antigravity'])assert.equal(await used(id,'周'),'unknown');
        assert.equal(await metrics('qoder'),edition==='cn'?'积分剩余 30%':'积分剩余 40%');
        assert.equal(await page.evaluate(()=>window.tracks.length),3);
      }
      await slots('none');
      await page.waitForTimeout(150);
      assert.equal(await tags.count(),0);
      assert.equal(await page.evaluate(()=>window.tracks.length),0);
      report.checks='focus, switch, Escape, close, panel, pause, resume, reduced motion, mixed quotas, global/cn, empty slots';
    }
  }
  assert(report.probes>0);
  fs.writeFileSync(path.join(output,'report.json'),JSON.stringify(report,null,2));
  assert.deepEqual(report.errors,[]);
}
(async()=>{
  const browser=await chromium.launch({channel:'msedge',args:['--enable-unsafe-swiftshader']});
  try {await review(browser);} finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
