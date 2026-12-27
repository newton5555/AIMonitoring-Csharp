const {test} = require('node:test');
const assert = require('node:assert/strict');
const {buildInstanceDemoSnapshot, shouldUseInstanceDemo} = require('./stellar-demo-data.js');
const {demoResetTimes} = require('./stellar-events.js');

test('instance demo snapshot fills four agents with mid-window resets and Qoder credits', () => {
  const now = Date.parse('2026-12-06T12:00:00+08:00');
  const snap = buildInstanceDemoSnapshot(now, phase => demoResetTimes(now, phase));
  assert.deepEqual(snap.agentSlots, ['codex','none','none','none']);
  assert.equal(snap.agents.codex.activity, 'working');
  assert.equal(snap.agents.claude.activity, 'waiting');
  assert.equal(snap.agents.antigravity.activity, 'working');
  assert.equal(snap.agents.qoder.activity, 'idle');
  assert.ok(snap.agents.codex.fiveHourResetsAt);
  assert.ok(snap.agents.codex.weeklyResetsAt);
  assert.equal(snap.agents.qoder.fiveHourResetsAt, undefined);
  assert.equal(snap.agents.qoder.weeklyResetsAt, undefined);
  assert.equal(snap.agents.qoder.creditQuotaStatus, 'fresh');
  assert.equal(snap.agents.qoder.creditQuota.edition, 'global');
  const fiveMin = (Date.parse(snap.agents.codex.fiveHourResetsAt) - now) / 60000;
  const fiveProg = 1 - fiveMin / 300;
  assert.ok(fiveProg > 0.2 && fiveProg < 0.8, fiveProg);
});

test('instance demo context allows file, localhost and localPack but not remote https', () => {
  assert.equal(shouldUseInstanceDemo({protocol:'file:', hostname:''}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'http:', hostname:'127.0.0.1'}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'http:', hostname:'localhost'}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'https:', hostname:'abc.localhost'}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'https:', hostname:'example.com'}, {}), false);
  assert.equal(shouldUseInstanceDemo({protocol:'https:', hostname:'example.com'}, {localPack:'true'}), true);
});

test('classic browser scripts can load events and demo data in one realm', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const vm = require('node:vm');
  const dir = __dirname;
  const ctx = { window: {}, console };
  ctx.window = ctx;
  ctx.globalThis = ctx;
  vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(path.join(dir, 'stellar-events.js'), 'utf8'), ctx, { filename: 'stellar-events.js' });
  vm.runInContext(fs.readFileSync(path.join(dir, 'stellar-demo-data.js'), 'utf8'), ctx, { filename: 'stellar-demo-data.js' });
  assert.equal(typeof ctx.STELLAR_EVENTS.demoResetTimes, 'function');
  assert.equal(typeof ctx.STELLAR_DEMO_DATA.buildInstanceDemoSnapshot, 'function');
  assert.equal(ctx.STELLAR_DEMO_DATA.shouldUseInstanceDemo({protocol:'http:', hostname:'127.0.0.1'}, {}), true);
});

test('Qoder plan expiry never produces a demo reset clock', () => {
  const {agents:{qoder}} = buildInstanceDemoSnapshot(Date.parse('2026-12-18T03:15:00Z'));
  assert.ok(qoder.creditQuota.expiresAt);
  assert.equal(qoder.creditQuota.overallUsedPercent,28);
  assert.deepEqual(Object.keys(qoder).filter(k=>/cycle|reset|remainingpct/i.test(k)),[]);
});
