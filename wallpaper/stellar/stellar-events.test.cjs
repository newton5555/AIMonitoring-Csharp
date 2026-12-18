const {test} = require('node:test');
const assert = require('node:assert/strict');
const {
  detectStarEvents, detectResetCrossing, markEvent, activityVisual,
  demoResetTimes, stageViewYaw, weeklyOrbitTilt, orbitHoverPartFromPointer, EVENT_COOLDOWN_MS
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

test('reset-orbit picking follows the same tilted and rotated tracks as rendering', () => {
  const angle=-.43, p={c:Math.cos(angle),s:Math.sin(angle),inner:105,outer:132,tilt:.28,weeklyTilt:weeklyOrbitTilt(.28)};
  const hit=(x,y,f=1,w=1)=>orbitHoverPartFromPointer(x*p.c-y*p.s,x*p.s+y*p.c,p,f,w);
  assert.equal(hit(p.inner,0),5);
  assert.equal(hit(0,-p.outer*p.weeklyTilt),6);
  assert.equal(hit(p.inner/Math.SQRT2,p.inner*p.tilt/Math.SQRT2),5);
  assert.equal(hit(p.inner,0,0,1),0);
  assert.equal(hit(0,0),0);
  assert.equal(hit(0,p.outer),0);
});

test('weekly orbit preserves a true 14-degree opening across survey rocking', () => {
  for (const tilt of [.223,.27,.317]) {
    const wt=weeklyOrbitTilt(tilt);
    assert.ok(Math.abs((Math.acos(tilt)-Math.acos(wt))*180/Math.PI-14)<1e-10);
    for (const rot of [-.7,0,.24]) {
      const p={c:Math.cos(rot),s:Math.sin(rot),inner:108,outer:128,tilt,weeklyTilt:wt};
      const hit=(x,y,f,w)=>orbitHoverPartFromPointer(x*p.c-y*p.s,x*p.s+y*p.c,p,f,w);
      assert.equal(hit(0,-p.outer*wt,1,1),6);
      assert.equal(hit(0,-p.outer*tilt,0,1),0); // no stale target on the old plane
      assert.equal(hit(0,-p.outer*wt,1,0),0);
    }
  }
});
