const {test} = require('node:test');
const assert = require('node:assert/strict');
const {
  detectStarEvents, detectResetCrossing, markEvent, activityVisual,
  demoResetTimes, stageViewYaw, pointerAnchorOffset, clockOrbitGeometry, clockOrbitTicks, clockStreamPoint, clockStreamSamples,
  clockStreamHoverPart, clockResetEventKind, quotaProgressValues, resetCountdown, EVENT_COOLDOWN_MS
} = require('./stellar-events.js');

test('first telemetry snapshot never ignites or rebirths', () => {
  const e = detectStarEvents(
    {telemetrySeen:false, fiveHourRemainingPct:0, weeklyRemainingPct:0, activity:'idle'},
    {fiveHourRemainingPct:80, weeklyRemainingPct:90, activity:'working'}
  );
  assert.equal(e.igniteKey, null);
  assert.equal(e.rebirthKey, null);
});

test('quota recovery from zero fires once-keyed ignite/rebirth', () => {
  const e = detectStarEvents(
    {telemetrySeen:true, fiveHourRemainingPct:0, weeklyRemainingPct:0, activity:'idle',
      fiveHourResetsAt:null, weeklyResetsAt:null, creditRemainingPercent:null},
    {fiveHourRemainingPct:66, weeklyRemainingPct:78, activity:'idle',
      fiveHourResetsAt:null, weeklyResetsAt:null, creditRemainingPercent:null}
  );
  assert.equal(e.igniteKey, 'five-recover');
  assert.equal(e.rebirthKey, 'weekly-recover');
});

test('idle or waiting entering working ignites; unknown does not', () => {
  assert.equal(detectStarEvents(
    {telemetrySeen:true, activity:'waiting', fiveHourRemainingPct:50, weeklyRemainingPct:50},
    {activity:'working', fiveHourRemainingPct:50, weeklyRemainingPct:50}
  ).igniteKey, 'work-enter');
  assert.equal(detectStarEvents(
    {telemetrySeen:true, activity:'unknown', fiveHourRemainingPct:50, weeklyRemainingPct:50},
    {activity:'working', fiveHourRemainingPct:50, weeklyRemainingPct:50}
  ).igniteKey, null);
});

test('event guard debounces the same key inside the cooldown window', () => {
  const now = 1_000_000;
  const first = markEvent(null, 'five-recover', now);
  assert.equal(first.fired, true);
  const again = markEvent(first.guard, 'five-recover', now + 1000);
  assert.equal(again.fired, false);
  const later = markEvent(again.guard, 'five-recover', now + EVENT_COOLDOWN_MS + 1);
  assert.equal(later.fired, true);
});

test('reset crossing only when stamp is due', () => {
  const past = new Date(Date.now() - 1000).toISOString();
  const future = new Date(Date.now() + 60_000).toISOString();
  assert.equal(detectResetCrossing(past, Date.now(), 'five'), 'five-cross:' + past);
  assert.equal(detectResetCrossing(future, Date.now(), 'weekly'), null);
  assert.equal(detectResetCrossing(null, Date.now(), 'five'), null);
});

test('activity channels separate working idle waiting from dormant unknown', () => {
  const working = activityVisual('working', 0.1, 0, 0, {});
  const idle = activityVisual('idle', 0.1, 0, 0, {});
  const waiting = activityVisual('waiting', 0.1, 1.0, 0, {});
  const dormant = activityVisual('working', 0.9, 0, 0, {unknown:true});
  assert.ok(working.rate >= 0.32);
  assert.ok(working.flow > idle.flow);
  assert.ok(idle.veil < working.veil);
  assert.ok(waiting.flow < idle.flow);
  assert.ok(waiting.dimPulse !== 1 || waiting.rate !== working.rate);
  assert.equal(dormant.flow, 0.22);
  assert.equal(dormant.rate, 0);
});

test('demo reset stamps stay away from nearReset flash', () => {
  const now = Date.parse('2026-12-06T12:00:00+08:00');
  const t = demoResetTimes(now, 2.3);
  const fiveMin = (Date.parse(t.fiveHourResetsAt) - now) / 60000;
  const weekH = (Date.parse(t.weeklyResetsAt) - now) / 3600000;
  const fiveProg = 1 - fiveMin / 300;
  const weekProg = 1 - weekH / 168;
  assert.ok(fiveProg > 0.2 && fiveProg < 0.8, fiveProg);
  assert.ok(weekProg > 0.2 && weekProg < 0.8, weekProg);
});

test('stage view yaw is additive and does not invent NaN', () => {
  assert.equal(stageViewYaw(-0.22), -0.22);
  assert.equal(stageViewYaw(undefined), 0);
});

test('tilted orbit time markers close at the reset origin and retain independent elapsed time', () => {
  const params={weeklyEnergy:.78,time:4.1,yaw:.4,pitch:.2,c:Math.cos(-.4),s:Math.sin(-.4)};
  for(const shape of [0,1,2]) {
    for(const weekly of [false,true]) {
      const points=[0,.25,.75,.995,1].map(v=>clockStreamPoint(shape,weekly,v,params));
      assert(points.every(p=>p.every(Number.isFinite)));
      assert(points.every(p=>Math.hypot(...p)<.25),'heads remain near the gas envelope');
      assert(Math.hypot(...points[0].map((v,i)=>v-points[4][i]))<1e-7,'clock returns to its true reset origin');
      assert(Math.hypot(...points[1].map((v,i)=>v-points[2][i]))>.01,'real progress changes position');

      const start=clockStreamSamples(shape,weekly,0,params,950);
      assert.equal(start[2],1);
      for(let i=1;i<6;i++)assert.equal(start[i*3+2],0,'no phantom wrap-around tail at new cycle');
      const trail=clockStreamSamples(shape,weekly,.75,params,950);
      for(let i=1;i<6;i++)assert.equal(trail[i*3+2],0,'one data point, no tail at any phase');
    }
    const five=clockStreamPoint(shape,false,.75,params),week=clockStreamPoint(shape,true,.75,params);
    assert(Math.hypot(...five.map((v,i)=>v-week[i]))>.025,'5h and weekly streams distinct');
  }
  assert.equal(clockStreamPoint(3,false,.25,params),null);
  assert(clockStreamSamples(3,true,.75,params,950).every(x=>x===0),'credit-only Qoder never has a reset stream');
  const slots=new Float32Array(36);
  slots.set(clockStreamSamples(0,false,.75,params,950),0);
  slots.set(clockStreamSamples(0,true,.25,params,950),18);
  const hit=(n,f=1,w=1)=>clockStreamHoverPart(slots[n]*950,-slots[n+1]*950,slots,950,f,w);
  assert.equal(hit(0),5);
  assert.equal(hit(18),6);
  assert.equal(hit(0,0,1),0);
  assert.equal(hit(18,1,0),0);
  assert.equal(clockStreamHoverPart(300,300,slots,950,1,1,0,params),0);
  const middle=clockStreamPoint(0,false,.40,params);
  assert.equal(clockStreamHoverPart(middle[0]*950,-middle[1]*950,slots,950,1,1,0,params),5,'dim track remains hoverable');
});

test('reference stars mark exactly 12 five-hour intervals and 7 weekly days',()=>{
  const params={angle:.2,pitch:.4,radiusScale:.94};
  for(const shape of [0,1,2]) for(const weekly of [false,true]){
    const ticks=clockOrbitTicks(shape,weekly,params),count=weekly?7:12;
    assert.equal(ticks.length,count);
    for(let i=0;i<count;i++)assert.deepEqual(ticks[i],clockStreamPoint(shape,weekly,i/count,params));
    assert.deepEqual(clockOrbitTicks(shape,weekly,{...params,time:44,weeklyEnergy:.2}),ticks);
  }
  assert.deepEqual(clockOrbitTicks(3,true,params),[]);
});

test('spatial orbits use independent disk inclinations and uniform true angular phase',()=>{
  const dot=(a,b)=>a.reduce((s,x,i)=>s+x*b[i],0);
  for(const shape of [0,1,2])for(const pitch of [-.87,0,.87])for(const angle of [-.72,.31]){
    const params={angle,pitch};
    const gi=clockOrbitGeometry(shape,false,params),go=clockOrbitGeometry(shape,true,params);
    assert(Math.abs(dot(gi.normal,gi.diskNormal)-Math.cos(18*Math.PI/180))<1e-9);
    assert(Math.abs(dot(go.normal,go.diskNormal)-Math.cos(28*Math.PI/180))<1e-9);
    assert(Math.acos(dot(gi.normal,go.normal))>40*Math.PI/180);
    assert(Math.abs(gi.axis-go.axis)>.6);
    for(const o of [gi,go]) {
      assert(Math.abs(dot(o.basisU,o.basisV))<1e-9);
      assert(Math.abs(dot(o.normal,o.basisV))<1e-9);
      assert(Math.abs(dot(o.normal,o.basisU))<1e-9);
      assert(o.minor>0 && o.minor<o.major);
    }
    for(let i=0;i<200;i++){
      const p=i/200,t=p*Math.PI*2;
      for(const [weekly,o] of [[false,gi],[true,go]]){
        const [x,y]=clockStreamPoint(shape,weekly,p,params);
        const c=Math.cos(o.axis),s=Math.sin(o.axis);
        assert(Math.abs(((x*c-y*s)/o.major)**2+((x*s+y*c)/o.minor)**2-1)<1e-9);
        assert(Math.abs(x/o.major-o.basisU[0]*Math.sin(t)-o.basisV[0]*Math.cos(t))<1e-9);
        assert(Math.abs(y/o.major-o.basisU[1]*Math.sin(t)-o.basisV[1]*Math.cos(t))<1e-9);
        const scaled=clockStreamPoint(shape,weekly,p,{...params,radiusScale:.50});
        assert(Math.hypot(scaled[0]-x*.5,scaled[1]-y*.5)<1e-10);
      }
    }
  }
});

test('reset countdown uses duration, hides unknown and expired stamps, and keeps short waits readable',()=>{
  const minute=60000,hour=60*minute;
  for(const invalid of [NaN,Infinity,0,-1,null,undefined])assert.equal(resetCountdown(invalid),null);
  assert.equal(resetCountdown(59999),'不到 1 分钟');
  assert.equal(resetCountdown(minute),'1 分钟');
  assert.equal(resetCountdown(59*minute),'59 分钟');
  assert.equal(resetCountdown(5*hour),'5 小时');
  assert.equal(resetCountdown(60*minute+45*minute),'1 小时 45 分');
  assert.equal(resetCountdown(24*hour-minute),'23 小时 59 分');
  assert.equal(resetCountdown(24*hour),'1 天');
  assert.equal(resetCountdown(54*hour),'2 天 6 小时');
  assert.equal(resetCountdown(42*hour-5000),'1 天 18 小时');
  assert.equal(resetCountdown(42*hour-8*minute),'约 1 天 18 小时');
  assert.equal(resetCountdown(42*hour+6*minute),'约 1 天 18 小时');
  assert.equal(resetCountdown(225*minute-1000),'3 小时 45 分');
  assert.equal(resetCountdown(168*hour),'7 天');
});

test('used quota and elapsed reset duration remain separate, including zero and unknown',()=>{
  const now=Date.UTC(2026,11,28,12),duration=5*3600000;
  const at=new Date(now+duration*.25).toISOString();
  assert.deepEqual(quotaProgressValues(33,at,duration,now),{used:67,time:75});
  assert.deepEqual(quotaProgressValues(100,null,duration,now),{used:0,time:null});
  assert.deepEqual(quotaProgressValues(null,at,duration,now),{used:null,time:75});
  assert.deepEqual(quotaProgressValues(0,new Date(now-1).toISOString(),duration,now),{used:100,time:null});
});
test('clock flash accepts real reset/crossing keys, not quota recovery or work events',()=>{
  assert.equal(clockResetEventKind('five-reset:2026-12-28T02:00:00Z'),5);
  assert.equal(clockResetEventKind('five-cross:2026-12-28T02:00:00Z'),5);
  assert.equal(clockResetEventKind('weekly-reset:2026-12-29T02:00:00Z'),6);
  assert.equal(clockResetEventKind('weekly-cross:2026-12-29T02:00:00Z'),6);
  for(const key of [null,'five-recover','weekly-recover','work-enter','credit-recover','demo'])assert.equal(clockResetEventKind(key),0);
  const now=Date.now(),old=new Date(now-1).toISOString();
  const reset=detectStarEvents({telemetrySeen:true,fiveHourResetsAt:old,weeklyResetsAt:old,
    fiveHourRemainingPct:0,weeklyRemainingPct:0},{
    fiveHourResetsAt:new Date(now+18000000).toISOString(),weeklyResetsAt:new Date(now+604800000).toISOString(),
    fiveHourRemainingPct:99,weeklyRemainingPct:99});
  assert.equal(clockResetEventKind(reset.igniteKey),5);
  assert.equal(clockResetEventKind(reset.rebirthKey),6);
});

test('pointer anchor attraction and repulsion are opposite and use a common screen unit', () => {
  const w=1600,h=900;
  const a=pointerAnchorOffset(0,0,.25,.20,w,h,1,1,1);
  const b=pointerAnchorOffset(0,0,.25,.20,w,h,1,-1,1);
  assert(a[0]>0 && a[1]>0);
  assert.deepEqual(b,a.map(v=>-v));
  const same=pointerAnchorOffset(0,0,.50,.40,w*2,h*2,1,1,1);
  assert(same[0]>0 && same[0]<a[0]); // farther in the normalized scene
  assert.equal(pointerAnchorOffset(0,0,0,0,w,h,1,1,1)[0],0);
  assert(pointerAnchorOffset(0,0,.25,.20,w,h,1,0,1).every(v=>v===0));
  assert(pointerAnchorOffset(0,0,.25,.20,w,h,1,1,0).every(v=>v===0));
  // Equal CSS offsets along the two axes give equal CSS displacement,
  // regardless of portrait/landscape aspect ratio.
  for (const [width,height] of [[1600,900],[900,1600]]) {
    const q=pointerAnchorOffset(0,0,100*2/width,100*2/height,width,height,1,1,1);
    assert(Math.abs(q[0]*width-q[1]*height)<1e-9);
  }
  // The displacement decays at large distance and never exceeds its gentle bound.
  const max=.42*.36/Math.E;
  for(let d=0;d<=4;d+=.02) {
    const q=pointerAnchorOffset(0,0,d*h/w,0,w,h,1,1,1);
    assert(Math.abs(q[0]*w/h)<=max+1e-9);
  }
});
